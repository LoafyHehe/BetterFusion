using System.Collections.Concurrent;
using System.Net.Http;
using System.Text;
using BetterFusion.Core;
using BetterFusion.Security;
using BetterFusion.Social;
using HarmonyLib;
using LabFusion;
using LabFusion.Data;
using LabFusion.Menu;
using LabFusion.Network;
using LabFusion.UI.Popups;
using LabFusion.Utilities;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterFusion.Matchmaking;

public sealed class RelayLobbyEntry
{
    public string ServerCode { get; set; } = string.Empty;
    public string ServerName { get; set; } = string.Empty;
    public string HostName { get; set; } = string.Empty;
    public string LevelTitle { get; set; } = string.Empty;
    public string LevelBarcode { get; set; } = string.Empty;
    public int PlayerCount { get; set; } = 1;
    public int MaxPlayers { get; set; } = 10;
    public string Source { get; set; } = "Relay";
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

internal sealed class RelayNetworkLobby : NetworkLobby
{
    private readonly RelayLobbyEntry _entry;

    public RelayNetworkLobby(RelayLobbyEntry entry)
    {
        _entry = entry;
    }

    public override string GetMetadata(string key) => string.Empty;
    public override void SetMetadata(string key, string value) { }
    public override bool TryGetMetadata(string key, out string value)
    {
        value = string.Empty;
        return false;
    }

    public override Action CreateJoinDelegate(string lobbyId)
    {
        string code = _entry.ServerCode;
        return () => ConnectionStabilityMonitor.TryJoinLobbyByCode(code);
    }
}

public static class PublicLobbyRelay
{
    private static readonly object Sync = new();
    private static readonly List<RelayLobbyEntry> Discovered = new();
    private static readonly ConcurrentQueue<Action> MainThreadActions = new();
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    private static bool _initialized;
    private static bool _isRefreshing;
    private static bool _fallbackQueryInFlight;
    private static DateTime _nextPublishUtc = DateTime.MinValue;
    private static string _lastPublishedCode = string.Empty;

    public static event Action? OnRelayUpdated;

    public static void Initialize(HarmonyLib.Harmony harmony)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        try
        {
            var onLobbiesRequested = AccessTools.Method(typeof(MenuMatchmaking), "OnLobbiesRequested");
            if (onLobbiesRequested != null)
            {
                harmony.Patch(onLobbiesRequested, postfix: new HarmonyMethod(typeof(PublicLobbyRelay), nameof(OnMatchmakingLobbiesPostfix)));
            }

            MultiplayerHooking.OnStartedServer += OnStartedServer;
            MultiplayerHooking.OnDisconnected += OnDisconnected;
            NetworkLayer.OnLoggedInEvent += (_) => RefreshRelayServers();

            BetterFusionLogger.Info("PublicLobbyRelay initialized.");
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"PublicLobbyRelay init warning: {ex.Message}");
        }
    }

    public static void Tick()
    {
        while (MainThreadActions.TryDequeue(out var act))
        {
            try
            {
                act();
            }
            catch
            {
                // Keep frame loop resilient
            }
        }

        if (!BetterFusionConfig.Instance.EnablePublicLobbyRelay)
        {
            return;
        }

        if (NetworkInfo.IsHost && NetworkInfo.HasServer && DateTime.UtcNow >= _nextPublishUtc)
        {
            _nextPublishUtc = DateTime.UtcNow.AddSeconds(25);
            PublishHostedServerAsync();
        }
    }

    public static IReadOnlyList<RelayLobbyEntry> GetDiscoveredLobbies()
    {
        var list = new List<RelayLobbyEntry>();

        lock (Sync)
        {
            var cutoff = DateTime.UtcNow.AddMinutes(-8);
            Discovered.RemoveAll(e => e.UpdatedAtUtc < cutoff);
            list.AddRange(Discovered);
        }

        // Merge online BetterFusion friends & live peers who are currently in a joinable lobby
        foreach (var peer in SocialNetworkTransport.GetLivePeersSnapshot())
        {
            MergeIfMissing(list, new RelayLobbyEntry
            {
                ServerCode = peer.LobbyCode,
                ServerName = $"{peer.DisplayName}'s Session",
                HostName = peer.DisplayName,
                LevelTitle = "Peer Lobby",
                Source = "Peer",
                UpdatedAtUtc = peer.LastUpdatedUtc
            });
        }

        foreach (var friend in FriendsStorage.GetFriendsSnapshot())
        {
            if (!string.IsNullOrWhiteSpace(friend.LastKnownLobbyCode) &&
                DateTimeOffset.FromUnixTimeMilliseconds(friend.LastSeenUnixMs).UtcDateTime > DateTime.UtcNow.AddMinutes(-15))
            {
                MergeIfMissing(list, new RelayLobbyEntry
                {
                    ServerCode = friend.LastKnownLobbyCode,
                    ServerName = $"{friend.DisplayName}'s Game",
                    HostName = friend.DisplayName,
                    LevelTitle = "Friend Lobby",
                    Source = "Friend",
                    UpdatedAtUtc = DateTimeOffset.FromUnixTimeMilliseconds(friend.LastSeenUnixMs).UtcDateTime
                });
            }
        }

        string? currentCode = NetworkInfo.HasServer ? NetworkHelper.GetServerCode() : null;

        return list
            .Where(e => !string.IsNullOrWhiteSpace(e.ServerCode) &&
                        (string.IsNullOrWhiteSpace(currentCode) || !e.ServerCode.Equals(currentCode, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(e => e.UpdatedAtUtc)
            .Take(25)
            .ToList();
    }

    public static void RefreshRelayServers()
    {
        if (!BetterFusionConfig.Instance.EnablePublicLobbyRelay || _isRefreshing)
        {
            return;
        }

        _isRefreshing = true;

        // 1. Run relaxed matchmaker sweep on active layer (Epic / Steam) without version/full blockers
        var matchmaker = NetworkLayerManager.Layer?.Matchmaker;
        if (matchmaker != null && NetworkLayerManager.LoggedIn)
        {
            try
            {
                _fallbackQueryInFlight = true;
                matchmaker.RequestLobbies(MatchmakerFilters.Empty, info =>
                {
                    _fallbackQueryInFlight = false;
                    IngestMatchmakerLobbies(info.Lobbies, "Cross-Filter");
                });
            }
            catch
            {
                _fallbackQueryInFlight = false;
            }
        }

        // 2. Poll external HTTP/HTTPS JSON relay endpoint if configured
        string url = BetterFusionConfig.Instance.PublicLobbyRelayUrl?.Trim() ?? string.Empty;
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    using var resp = await Http.GetAsync(uri).ConfigureAwait(false);
                    if (resp.IsSuccessStatusCode)
                    {
                        string json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                        var parsed = ParseRelayJson(json);
                        lock (Sync)
                        {
                            foreach (var entry in parsed)
                            {
                                UpsertEntryLocked(entry);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    BetterFusionLogger.Warn($"PublicLobbyRelay fetch warning: {ex.Message}");
                }
                finally
                {
                    _isRefreshing = false;
                    MainThreadActions.Enqueue(() => OnRelayUpdated?.Invoke());
                }
            });
        }
        else
        {
            _isRefreshing = false;
            OnRelayUpdated?.Invoke();
        }
    }

    private static void OnStartedServer()
    {
        _nextPublishUtc = DateTime.UtcNow.AddSeconds(2);
    }

    private static void OnDisconnected()
    {
        if (!string.IsNullOrWhiteSpace(_lastPublishedCode))
        {
            RemovePublishedServerAsync(_lastPublishedCode);
            _lastPublishedCode = string.Empty;
        }
    }

    private static void PublishHostedServerAsync()
    {
        string url = BetterFusionConfig.Instance.PublicLobbyRelayUrl?.Trim() ?? string.Empty;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var baseUri) ||
            (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
        {
            return;
        }

        var lobbyInfo = LobbyInfoManager.LobbyInfo;
        if (lobbyInfo == null || lobbyInfo.Privacy != ServerPrivacy.PUBLIC)
        {
            return;
        }

        string code = NetworkHelper.GetServerCode() ?? lobbyInfo.LobbyCode ?? string.Empty;
        if (string.IsNullOrWhiteSpace(code))
        {
            return;
        }

        _lastPublishedCode = code;
        var entry = new RelayLobbyEntry
        {
            ServerCode = code,
            ServerName = string.IsNullOrWhiteSpace(lobbyInfo.LobbyName) ? $"{lobbyInfo.LobbyHostName}'s Server" : lobbyInfo.LobbyName,
            HostName = lobbyInfo.LobbyHostName ?? "Host",
            LevelTitle = lobbyInfo.LevelTitle ?? "Unknown Level",
            LevelBarcode = lobbyInfo.LevelBarcode ?? string.Empty,
            PlayerCount = Math.Max(1, lobbyInfo.PlayerCount),
            MaxPlayers = Math.Max(1, lobbyInfo.MaxPlayers),
            Source = "Relay",
            UpdatedAtUtc = DateTime.UtcNow
        };

        _ = Task.Run(async () =>
        {
            try
            {
                string payload = JsonConvert.SerializeObject(entry);
                using var content = new StringContent(payload, Encoding.UTF8, "application/json");

                if (url.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    // Firebase RTDB style REST upsert: .../lobbies.json -> .../lobbies/{code}.json
                    string entryUrl = url.Substring(0, url.Length - 5).TrimEnd('/') + $"/{Uri.EscapeDataString(code)}.json";
                    await Http.PutAsync(entryUrl, content).ConfigureAwait(false);
                }
                else
                {
                    await Http.PostAsync(baseUri, content).ConfigureAwait(false);
                }
            }
            catch
            {
                // Best-effort relay publish
            }
        });
    }

    private static void RemovePublishedServerAsync(string code)
    {
        string url = BetterFusionConfig.Instance.PublicLobbyRelayUrl?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(code) || !url.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        string entryUrl = url.Substring(0, url.Length - 5).TrimEnd('/') + $"/{Uri.EscapeDataString(code)}.json";
        _ = Task.Run(async () =>
        {
            try
            {
                await Http.DeleteAsync(entryUrl).ConfigureAwait(false);
            }
            catch
            {
                // Ignore cleanup failure
            }
        });
    }

    private static void OnMatchmakingLobbiesPostfix(IMatchmaker.MatchmakerCallbackInfo info)
    {
        IngestMatchmakerLobbies(info.Lobbies, NetworkLayerManager.Layer?.Title ?? "Native");

        if (!BetterFusionConfig.Instance.EnablePublicLobbyRelay)
        {
            return;
        }

        // If native matchmaking returned zero servers, try injecting BetterFusion relay/friend/relaxed servers
        if ((info.Lobbies == null || info.Lobbies.Length == 0) && !_fallbackQueryInFlight)
        {
            var relayLobbies = GetDiscoveredLobbies();
            if (relayLobbies.Count > 0)
            {
                var adapted = new List<IMatchmaker.LobbyInfo>(relayLobbies.Count);
                foreach (var entry in relayLobbies)
                {
                    var meta = new LobbyMetadataInfo
                    {
                        HasLobbyOpen = true,
                        ClientHasLevel = true,
                        LobbyInfo = new LobbyInfo
                        {
                            LobbyCode = entry.ServerCode,
                            LobbyID = entry.ServerCode,
                            LobbyName = $"[{entry.Source}] {entry.ServerName}",
                            LobbyHostName = entry.HostName,
                            LevelTitle = entry.LevelTitle,
                            LevelBarcode = entry.LevelBarcode,
                            PlayerCount = entry.PlayerCount,
                            MaxPlayers = entry.MaxPlayers,
                            Privacy = ServerPrivacy.PUBLIC,
                            LobbyVersion = FusionMod.Version
                        }
                    };
                    adapted.Add(new IMatchmaker.LobbyInfo
                    {
                        Lobby = new RelayNetworkLobby(entry),
                        Metadata = meta
                    });
                }

                MenuMatchmaking.LoadLobbiesIntoBrowser(adapted);
            }
        }
    }

    private static void IngestMatchmakerLobbies(IMatchmaker.LobbyInfo[]? lobbies, string source)
    {
        if (lobbies == null || lobbies.Length == 0)
        {
            return;
        }

        lock (Sync)
        {
            foreach (var item in lobbies)
            {
                var li = item.Metadata.LobbyInfo;
                if (li == null || string.IsNullOrWhiteSpace(li.LobbyCode) || li.Privacy != ServerPrivacy.PUBLIC)
                {
                    continue;
                }

                UpsertEntryLocked(new RelayLobbyEntry
                {
                    ServerCode = li.LobbyCode,
                    ServerName = string.IsNullOrWhiteSpace(li.LobbyName) ? $"{li.LobbyHostName}'s Server" : li.LobbyName,
                    HostName = li.LobbyHostName ?? "Host",
                    LevelTitle = li.LevelTitle ?? "Unknown Level",
                    LevelBarcode = li.LevelBarcode ?? string.Empty,
                    PlayerCount = li.PlayerCount,
                    MaxPlayers = Math.Max(1, li.MaxPlayers),
                    Source = source,
                    UpdatedAtUtc = DateTime.UtcNow
                });
            }
        }

        MainThreadActions.Enqueue(() => OnRelayUpdated?.Invoke());
    }

    private static List<RelayLobbyEntry> ParseRelayJson(string json)
    {
        var result = new List<RelayLobbyEntry>();
        if (string.IsNullOrWhiteSpace(json) || json == "null")
        {
            return result;
        }

        var token = JToken.Parse(json);
        if (token is JArray arr)
        {
            foreach (var item in arr)
            {
                TryAddToken(item, result);
            }
        }
        else if (token is JObject obj)
        {
            if (obj["ServerCode"] != null || obj["serverCode"] != null)
            {
                TryAddToken(obj, result);
            }
            else
            {
                foreach (var prop in obj.Properties())
                {
                    TryAddToken(prop.Value, result);
                }
            }
        }

        return result;
    }

    private static void TryAddToken(JToken? tok, List<RelayLobbyEntry> target)
    {
        if (tok is not JObject obj)
        {
            return;
        }

        string code = obj.Value<string>("ServerCode") ?? obj.Value<string>("serverCode") ?? string.Empty;
        if (string.IsNullOrWhiteSpace(code))
        {
            return;
        }

        var updated = obj.Value<DateTime?>("UpdatedAtUtc") ?? obj.Value<DateTime?>("updatedAtUtc") ?? DateTime.UtcNow;
        if (updated < DateTime.UtcNow.AddMinutes(-10))
        {
            return;
        }

        target.Add(new RelayLobbyEntry
        {
            ServerCode = NetworkSecurityValidator.SanitizeDisplayText(code, 24),
            ServerName = NetworkSecurityValidator.SanitizeDisplayText(obj.Value<string>("ServerName") ?? obj.Value<string>("serverName") ?? "Relay Server", 48),
            HostName = NetworkSecurityValidator.SanitizeDisplayText(obj.Value<string>("HostName") ?? obj.Value<string>("hostName") ?? "Host", 32),
            LevelTitle = NetworkSecurityValidator.SanitizeDisplayText(obj.Value<string>("LevelTitle") ?? obj.Value<string>("levelTitle") ?? "BONELAB", 40),
            LevelBarcode = obj.Value<string>("LevelBarcode") ?? obj.Value<string>("levelBarcode") ?? string.Empty,
            PlayerCount = obj.Value<int?>("PlayerCount") ?? obj.Value<int?>("playerCount") ?? 1,
            MaxPlayers = Math.Max(1, obj.Value<int?>("MaxPlayers") ?? obj.Value<int?>("maxPlayers") ?? 10),
            Source = "Relay",
            UpdatedAtUtc = updated
        });
    }

    private static void UpsertEntryLocked(RelayLobbyEntry entry)
    {
        var existing = Discovered.FirstOrDefault(e => e.ServerCode.Equals(entry.ServerCode, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            existing.ServerName = entry.ServerName;
            existing.HostName = entry.HostName;
            existing.LevelTitle = entry.LevelTitle;
            existing.LevelBarcode = entry.LevelBarcode;
            existing.PlayerCount = entry.PlayerCount;
            existing.MaxPlayers = entry.MaxPlayers;
            existing.Source = entry.Source;
            existing.UpdatedAtUtc = entry.UpdatedAtUtc;
        }
        else
        {
            Discovered.Add(entry);
        }
    }

    private static void MergeIfMissing(List<RelayLobbyEntry> list, RelayLobbyEntry candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate.ServerCode))
        {
            return;
        }

        if (!list.Any(e => e.ServerCode.Equals(candidate.ServerCode, StringComparison.OrdinalIgnoreCase)))
        {
            list.Add(candidate);
        }
    }
}
