using BetterFusion.Core;
using BetterFusion.Network;
using Il2CppSLZ.Marrow.SceneStreaming;
using Il2CppSLZ.Marrow.Warehouse;
using LabFusion.Data;
using LabFusion.Network;
using LabFusion.Network.Serialization;
using LabFusion.Player;
using LabFusion.UI.Popups;
using LabFusion.Utilities;

namespace BetterFusion.Security;

public enum VoteKind : byte
{
    None = 0,
    Kick = 1,
    Map = 2
}

public sealed class ActivePollInfo
{
    public bool IsActive { get; set; }
    public VoteKind Kind { get; set; }
    public string TargetId { get; set; } = string.Empty;
    public string TargetLabel { get; set; } = string.Empty;
    public string InitiatorName { get; set; } = string.Empty;
    public int YesVotes { get; set; }
    public int NoVotes { get; set; }
    public int NeededVotes { get; set; } = 1;
    public DateTime ExpiresAtUtc { get; set; } = DateTime.UtcNow;
}

public static class LobbyGovernanceSuite
{
    private const int PollDurationSeconds = 30;

    private static readonly Dictionary<byte, bool> HostVotes = new();
    private static bool _initialized;
    private static bool _rulesShownThisSession;
    private static string _activeServerRules = string.Empty;
    private static string _activeServerName = string.Empty;
    private static ActivePollInfo _poll = new();

    public static ActivePollInfo CurrentPoll => _poll;
    public static string ActiveServerRules => string.IsNullOrWhiteSpace(_activeServerRules)
        ? BetterFusionConfig.Instance.ServerRulesText
        : _activeServerRules;

    public static event Action? OnGovernanceChanged;

    public static void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        try
        {
            BetterFusionControlTransport.OnServerControlPacket += HandleServerPacket;
            BetterFusionControlTransport.OnClientControlPacket += HandleClientPacket;
            MultiplayerHooking.OnStartedServer += OnStartedServer;
            MultiplayerHooking.OnJoinedServer += OnJoinedServer;
            MultiplayerHooking.OnPlayerJoined += OnPlayerJoined;
            MultiplayerHooking.OnDisconnected += OnDisconnected;
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"LobbyGovernanceSuite init warning: {ex.Message}");
        }
    }

    public static void Tick()
    {
        if (!_poll.IsActive || !NetworkInfo.HasServer || !NetworkInfo.IsHost)
        {
            return;
        }

        if (DateTime.UtcNow >= _poll.ExpiresAtUtc)
        {
            bool passed = _poll.YesVotes >= _poll.NeededVotes && _poll.YesVotes > _poll.NoVotes;
            FinishHostPoll(passed, passed ? "Vote passed on timer." : "Vote timed out.");
        }
    }

    public static void BroadcastServerRulesNow()
    {
        if (!NetworkInfo.IsHost || !NetworkInfo.HasServer)
        {
            return;
        }

        string rules = NetworkSecurityValidator.SanitizeDisplayText(BetterFusionConfig.Instance.ServerRulesText, 240);
        if (string.IsNullOrWhiteSpace(rules))
        {
            return;
        }

        string serverName = GetCurrentServerDisplayName();
        _activeServerRules = rules;
        _activeServerName = serverName;

        BetterFusionControlTransport.BroadcastToClients(ControlPacketType.ServerRulesBroadcast, writer =>
        {
            writer.Write(serverName);
            writer.Write(rules);
        });
    }

    public static void ShowRulesPopupNow()
    {
        string rules = ActiveServerRules;
        if (string.IsNullOrWhiteSpace(rules))
        {
            rules = "No custom rules set for this lobby.";
        }

        string title = string.IsNullOrWhiteSpace(_activeServerName)
            ? "Server Rules"
            : $"{_activeServerName} - Rules";

        Notifier.Send(new Notification
        {
            Title = title,
            Message = rules,
            Type = NotificationType.INFORMATION,
            SaveToMenu = true,
            ShowPopup = true,
            PopupLength = 8f
        });
    }

    public static void StartVoteKick(PlayerID target)
    {
        if (!NetworkInfo.HasServer || target == null || !target.IsValid || target.IsHost || target.IsMe)
        {
            return;
        }

        target.TryGetDisplayName(out var name);
        string label = NetworkSecurityValidator.SanitizeDisplayText(name ?? target.PlatformID, 32);

        BetterFusionControlTransport.SendToServer(ControlPacketType.VoteStart, writer =>
        {
            writer.Write((byte)VoteKind.Kick);
            writer.Write(target.PlatformID ?? string.Empty);
            writer.Write(label);
        });
    }

    public static void StartVoteMap(string barcode, string levelTitle)
    {
        if (!NetworkInfo.HasServer || string.IsNullOrWhiteSpace(barcode))
        {
            return;
        }

        string cleanTitle = NetworkSecurityValidator.SanitizeDisplayText(levelTitle, 40);
        BetterFusionControlTransport.SendToServer(ControlPacketType.VoteStart, writer =>
        {
            writer.Write((byte)VoteKind.Map);
            writer.Write(barcode);
            writer.Write(cleanTitle);
        });
    }

    public static void CastVote(bool approve)
    {
        if (!NetworkInfo.HasServer || !_poll.IsActive)
        {
            return;
        }

        BetterFusionControlTransport.SendToServer(ControlPacketType.VoteCast, writer =>
        {
            writer.Write(approve);
        });
    }

    public static void HostCancelPoll()
    {
        if (!NetworkInfo.IsHost || !_poll.IsActive)
        {
            return;
        }

        FinishHostPoll(false, "Cancelled by host.");
    }

    public static void HostPassPoll()
    {
        if (!NetworkInfo.IsHost || !_poll.IsActive)
        {
            return;
        }

        FinishHostPoll(true, "Approved by host.");
    }

    public static IReadOnlyList<(string Barcode, string Title)> GetInstalledLevels(int max = 10)
    {
        var levels = new List<(string Barcode, string Title)>();
        try
        {
            if (!AssetWarehouse.ready || AssetWarehouse.Instance == null)
            {
                return levels;
            }

            foreach (var crate in AssetWarehouse.Instance.GetCrates<LevelCrate>())
            {
                if (crate == null || crate.Barcode == null || string.IsNullOrWhiteSpace(crate.Barcode.ID))
                {
                    continue;
                }

                levels.Add((crate.Barcode.ID, string.IsNullOrWhiteSpace(crate.Title) ? crate.Barcode.ID : crate.Title));
            }
        }
        catch
        {
            // Ignore AssetWarehouse transient read state
        }

        return levels.OrderBy(l => l.Title).Take(max).ToList();
    }

    private static void HandleServerPacket(byte senderSmallId, ControlPacketType type, NetReader reader)
    {
        if (!NetworkInfo.IsHost)
        {
            return;
        }

        var senderId = PlayerIDManager.GetPlayerID(senderSmallId);
        bool isHostSender = senderId != null && senderId.IsHost;
        string senderName = GetPlayerName(senderId, "Player");

        switch (type)
        {
            case ControlPacketType.VoteStart:
            {
                if (_poll.IsActive)
                {
                    return;
                }

                if (!isHostSender && !BetterFusionConfig.Instance.AllowPlayerVotes)
                {
                    return;
                }

                var kind = (VoteKind)reader.ReadByte();
                string targetId = NetworkSecurityValidator.SanitizeDisplayText(reader.ReadString(), 96);
                string targetLabel = NetworkSecurityValidator.SanitizeDisplayText(reader.ReadString(), 48);

                if (kind == VoteKind.Kick)
                {
                    var targetPlayer = PlayerIDManager.GetPlayerID(targetId);
                    if (targetPlayer == null || targetPlayer.IsHost)
                    {
                        return;
                    }
                }
                else if (kind != VoteKind.Map || string.IsNullOrWhiteSpace(targetId))
                {
                    return;
                }

                HostVotes.Clear();
                HostVotes[senderSmallId] = true;

                int playerCount = Math.Max(1, PlayerIDManager.PlayerCount);
                int needed = playerCount <= 2 ? playerCount : (playerCount / 2) + 1;

                _poll = new ActivePollInfo
                {
                    IsActive = true,
                    Kind = kind,
                    TargetId = targetId,
                    TargetLabel = targetLabel,
                    InitiatorName = senderName,
                    YesVotes = 1,
                    NoVotes = 0,
                    NeededVotes = needed,
                    ExpiresAtUtc = DateTime.UtcNow.AddSeconds(PollDurationSeconds)
                };

                BetterFusionControlTransport.BroadcastToClients(ControlPacketType.VoteStart, w =>
                {
                    w.Write((byte)kind);
                    w.Write(targetId);
                    w.Write(targetLabel);
                    w.Write(senderName);
                    w.Write(needed);
                }, includeHostLocal: true);

                CheckPollCompletion();
                break;
            }

            case ControlPacketType.VoteCast:
            {
                if (!_poll.IsActive)
                {
                    return;
                }

                bool approve = reader.ReadBoolean();
                HostVotes[senderSmallId] = approve;
                RecalculateHostVotes();
                break;
            }
        }
    }

    private static void HandleClientPacket(byte senderSmallId, ControlPacketType type, NetReader reader)
    {
        switch (type)
        {
            case ControlPacketType.ServerRulesBroadcast:
            {
                string serverName = NetworkSecurityValidator.SanitizeDisplayText(reader.ReadString(), 48);
                string rules = NetworkSecurityValidator.SanitizeDisplayText(reader.ReadString(), 240);
                _activeServerName = serverName;
                _activeServerRules = rules;

                if (BetterFusionConfig.Instance.ShowServerRulesOnJoin && !_rulesShownThisSession && !string.IsNullOrWhiteSpace(rules))
                {
                    _rulesShownThisSession = true;
                    ShowRulesPopupNow();
                }

                OnGovernanceChanged?.Invoke();
                break;
            }

            case ControlPacketType.VoteStart:
            {
                var kind = (VoteKind)reader.ReadByte();
                string targetId = reader.ReadString();
                string targetLabel = reader.ReadString();
                string initiator = reader.ReadString();
                int needed = reader.ReadInt32();

                _poll = new ActivePollInfo
                {
                    IsActive = true,
                    Kind = kind,
                    TargetId = targetId,
                    TargetLabel = targetLabel,
                    InitiatorName = initiator,
                    YesVotes = 1,
                    NoVotes = 0,
                    NeededVotes = needed,
                    ExpiresAtUtc = DateTime.UtcNow.AddSeconds(PollDurationSeconds)
                };

                string desc = kind == VoteKind.Kick
                    ? $"{initiator} started Vote-Kick: {targetLabel}"
                    : $"{initiator} started Vote-Map: {targetLabel}";

                Notifier.Send(new Notification
                {
                    Title = "Server Vote Started",
                    Message = $"{desc} (Accept = Vote YES, {needed} needed)",
                    Type = NotificationType.WARNING,
                    SaveToMenu = true,
                    ShowPopup = true,
                    PopupLength = 8f,
                    OnAccepted = () => CastVote(true)
                });

                OnGovernanceChanged?.Invoke();
                break;
            }

            case ControlPacketType.VoteUpdate:
            {
                _poll.YesVotes = reader.ReadInt32();
                _poll.NoVotes = reader.ReadInt32();
                _poll.NeededVotes = reader.ReadInt32();
                OnGovernanceChanged?.Invoke();
                break;
            }

            case ControlPacketType.VoteEnded:
            {
                bool passed = reader.ReadBoolean();
                string summary = reader.ReadString();
                _poll = new ActivePollInfo();

                Notifier.Send(new Notification
                {
                    Title = passed ? "Vote Passed" : "Vote Failed",
                    Message = summary,
                    Type = passed ? NotificationType.SUCCESS : NotificationType.INFORMATION,
                    SaveToMenu = false,
                    ShowPopup = true,
                    PopupLength = 4f
                });

                OnGovernanceChanged?.Invoke();
                break;
            }
        }
    }

    private static void RecalculateHostVotes()
    {
        int yes = 0;
        int no = 0;
        foreach (var kv in HostVotes)
        {
            if (kv.Value)
            {
                yes++;
            }
            else
            {
                no++;
            }
        }

        _poll.YesVotes = yes;
        _poll.NoVotes = no;

        BetterFusionControlTransport.BroadcastToClients(ControlPacketType.VoteUpdate, w =>
        {
            w.Write(yes);
            w.Write(no);
            w.Write(_poll.NeededVotes);
        }, includeHostLocal: true);

        CheckPollCompletion();
    }

    private static void CheckPollCompletion()
    {
        if (!_poll.IsActive || !NetworkInfo.IsHost)
        {
            return;
        }

        if (_poll.YesVotes >= _poll.NeededVotes)
        {
            FinishHostPoll(true, $"{_poll.Kind} '{_poll.TargetLabel}' passed ({_poll.YesVotes}/{_poll.NeededVotes}).");
            return;
        }

        int totalPlayers = Math.Max(1, PlayerIDManager.PlayerCount);
        int maxPossibleYes = totalPlayers - _poll.NoVotes;
        if (maxPossibleYes < _poll.NeededVotes)
        {
            FinishHostPoll(false, $"{_poll.Kind} '{_poll.TargetLabel}' failed (not enough YES votes).");
        }
    }

    private static void FinishHostPoll(bool passed, string summary)
    {
        var finishedKind = _poll.Kind;
        string targetId = _poll.TargetId;
        string targetLabel = _poll.TargetLabel;

        HostVotes.Clear();
        _poll = new ActivePollInfo();

        BetterFusionControlTransport.BroadcastToClients(ControlPacketType.VoteEnded, w =>
        {
            w.Write(passed);
            w.Write(summary);
        }, includeHostLocal: true);

        if (!passed)
        {
            return;
        }

        try
        {
            if (finishedKind == VoteKind.Kick)
            {
                var targetPlayer = PlayerIDManager.GetPlayerID(targetId);
                if (targetPlayer != null && !targetPlayer.IsHost)
                {
                    NetworkHelper.KickUser(targetPlayer);
                }
            }
            else if (finishedKind == VoteKind.Map && !string.IsNullOrWhiteSpace(targetId))
            {
                SceneStreamer.Load(new Barcode(targetId));
            }
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Error executing passed vote ({finishedKind} -> {targetLabel}): {ex.Message}");
        }
    }

    private static void OnStartedServer()
    {
        _rulesShownThisSession = true;
        _activeServerRules = BetterFusionConfig.Instance.ServerRulesText;
        _activeServerName = GetCurrentServerDisplayName();
    }

    private static void OnJoinedServer()
    {
        _rulesShownThisSession = false;
        _activeServerRules = string.Empty;
    }

    private static void OnPlayerJoined(PlayerID id)
    {
        if (!NetworkInfo.IsHost || id == null || id.IsMe)
        {
            return;
        }

        string rules = NetworkSecurityValidator.SanitizeDisplayText(BetterFusionConfig.Instance.ServerRulesText, 240);
        if (!string.IsNullOrWhiteSpace(rules))
        {
            string serverName = GetCurrentServerDisplayName();
            BetterFusionControlTransport.SendToClient(id.SmallID, ControlPacketType.ServerRulesBroadcast, w =>
            {
                w.Write(serverName);
                w.Write(rules);
            });
        }
    }

    private static void OnDisconnected()
    {
        HostVotes.Clear();
        _poll = new ActivePollInfo();
        _rulesShownThisSession = false;
        _activeServerRules = string.Empty;
        _activeServerName = string.Empty;
        OnGovernanceChanged?.Invoke();
    }

    private static string GetCurrentServerDisplayName()
    {
        string? name = LobbyInfoManager.LobbyInfo?.LobbyName;
        if (string.IsNullOrWhiteSpace(name))
        {
            name = LobbyInfoManager.LobbyInfo?.LobbyHostName;
        }
        return NetworkSecurityValidator.SanitizeDisplayText(string.IsNullOrWhiteSpace(name) ? "BetterFusion Server" : name, 48);
    }

    private static string GetPlayerName(PlayerID? id, string fallback)
    {
        if (id != null && id.TryGetDisplayName(out var name) && !string.IsNullOrWhiteSpace(name))
        {
            return NetworkSecurityValidator.SanitizeDisplayText(name, 32);
        }
        return fallback;
    }
}
