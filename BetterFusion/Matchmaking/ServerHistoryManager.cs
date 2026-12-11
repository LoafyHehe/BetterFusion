using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BetterFusion.Core;
using LabFusion.Data;
using LabFusion.Network;
using LabFusion.Utilities;
using Newtonsoft.Json;

namespace BetterFusion.Matchmaking;

public sealed class ServerEntry
{
    public string ServerName { get; set; } = string.Empty;
    public string HostName { get; set; } = string.Empty;
    public string ServerCode { get; set; } = string.Empty;
    public string LevelTitle { get; set; } = string.Empty;
    public string LobbyId { get; set; } = string.Empty;
    public DateTime LastJoinedUtc { get; set; } = DateTime.UtcNow;
    public bool IsFavorite { get; set; }
}

public static class ServerHistoryManager
{
    private static readonly object Sync = new();
    private static readonly List<ServerEntry> Entries = new();
    private static bool _loaded;

    private static string FilePath => Path.Combine(BetterFusionConfig.DataDirectory, "server_history.json");

    public static void Initialize()
    {
        Load();
        try
        {
            MultiplayerHooking.OnJoinedServer += OnJoinedServer;
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"ServerHistoryManager hook warning: {ex.Message}");
        }
    }

    private static string GetCurrentLevelTitle()
    {
        try
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var sceneMgrType = asm.GetType("LabFusion.Utilities.FusionSceneManager")
                    ?? asm.GetType("LabFusion.SDK.Levels.FusionSceneManager");
                if (sceneMgrType == null)
                {
                    continue;
                }

                var titleProp = sceneMgrType.GetProperty("Title", BindingFlags.Static | BindingFlags.Public)
                    ?? sceneMgrType.GetProperty("LevelTitle", BindingFlags.Static | BindingFlags.Public);
                if (titleProp?.GetValue(null) is string title && !string.IsNullOrWhiteSpace(title))
                {
                    return title;
                }
            }
        }
        catch
        {
            // Ignore scene title lookup failure
        }

        return "Unknown Level";
    }

    private static void OnJoinedServer()
    {
        try
        {
            var info = LobbyInfoManager.LobbyInfo;
            string code = NetworkHelper.GetServerCode() ?? string.Empty;
            string name = info.LobbyName ?? "Public Server";
            string host = info.LobbyHostName ?? "Host";
            string level = GetCurrentLevelTitle();

            RecordServer(name, host, code, level, code);
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Failed recording joined server: {ex.Message}");
        }
    }

    public static void RecordServer(string serverName, string hostName, string code, string level, string lobbyId)
    {
        if (string.IsNullOrWhiteSpace(serverName) && string.IsNullOrWhiteSpace(code))
        {
            return;
        }

        lock (Sync)
        {
            EnsureLoaded();

            var existing = Entries.FirstOrDefault(e =>
                (!string.IsNullOrEmpty(code) && e.ServerCode.Equals(code, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(lobbyId) && e.LobbyId.Equals(lobbyId, StringComparison.OrdinalIgnoreCase)));

            if (existing != null)
            {
                existing.ServerName = serverName;
                existing.HostName = hostName;
                existing.LevelTitle = level;
                existing.LastJoinedUtc = DateTime.UtcNow;
                if (!string.IsNullOrEmpty(code))
                {
                    existing.ServerCode = code;
                }
            }
            else
            {
                Entries.Insert(0, new ServerEntry
                {
                    ServerName = serverName,
                    HostName = hostName,
                    ServerCode = code,
                    LevelTitle = level,
                    LobbyId = lobbyId,
                    LastJoinedUtc = DateTime.UtcNow,
                    IsFavorite = false
                });
            }

            // Cap history
            if (Entries.Count > 40)
            {
                var nonFav = Entries.Where(e => !e.IsFavorite).OrderBy(e => e.LastJoinedUtc).FirstOrDefault();
                if (nonFav != null)
                {
                    Entries.Remove(nonFav);
                }
            }

            Save();
        }
    }

    public static void ToggleFavorite(ServerEntry entry)
    {
        lock (Sync)
        {
            entry.IsFavorite = !entry.IsFavorite;
            Save();
        }
    }

    public static IReadOnlyList<ServerEntry> GetFavorites()
    {
        lock (Sync)
        {
            EnsureLoaded();
            return Entries.Where(e => e.IsFavorite).OrderByDescending(e => e.LastJoinedUtc).ToList();
        }
    }

    public static IReadOnlyList<ServerEntry> GetRecentHistory(int max = 15)
    {
        lock (Sync)
        {
            EnsureLoaded();
            return Entries.OrderByDescending(e => e.LastJoinedUtc).Take(max).ToList();
        }
    }

    private static void EnsureLoaded()
    {
        if (!_loaded)
        {
            Load();
        }
    }

    private static void Load()
    {
        lock (Sync)
        {
            try
            {
                Directory.CreateDirectory(BetterFusionConfig.DataDirectory);
                if (File.Exists(FilePath))
                {
                    var json = File.ReadAllText(FilePath);
                    var data = JsonConvert.DeserializeObject<List<ServerEntry>>(json);
                    if (data != null)
                    {
                        Entries.Clear();
                        Entries.AddRange(data);
                    }
                }
            }
            catch (Exception ex)
            {
                BetterFusionLogger.Warn($"Failed loading server history: {ex.Message}");
            }
            finally
            {
                _loaded = true;
            }
        }
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(BetterFusionConfig.DataDirectory);
            var json = JsonConvert.SerializeObject(Entries, Formatting.Indented);
            File.WriteAllText(FilePath, json);
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Failed saving server history: {ex.Message}");
        }
    }
}
