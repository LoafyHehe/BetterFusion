using BetterFusion.Core;
using BetterFusion.Security;
using Newtonsoft.Json;

namespace BetterFusion.Social;

public static class FriendsStorage
{
    private static readonly object Sync = new();
    private static readonly List<FriendRecord> Friends = new();
    private static readonly Dictionary<string, List<ChatMessageRecord>> Conversations =
        new(StringComparer.Ordinal);

    private static string FriendsFilePath => Path.Combine(BetterFusionConfig.DataDirectory, "friends.json");
    private static string ChatFilePath => Path.Combine(BetterFusionConfig.DataDirectory, "chat_history.json");

    public static event Action? OnFriendsChanged;
    public static event Action<string>? OnChatUpdated;

    public static void LoadAll()
    {
        lock (Sync)
        {
            Directory.CreateDirectory(BetterFusionConfig.DataDirectory);

            Friends.Clear();
            Conversations.Clear();

            try
            {
                if (File.Exists(FriendsFilePath))
                {
                    var raw = File.ReadAllText(FriendsFilePath);
                    var env = JsonConvert.DeserializeObject<FriendsSaveEnvelope>(raw);
                    if (env?.Friends != null)
                    {
                        foreach (var friend in env.Friends)
                        {
                            if (!string.IsNullOrWhiteSpace(friend.PlatformId))
                            {
                                friend.PlatformId = friend.PlatformId.Trim();
                                friend.DisplayName = NetworkSecurityValidator.SanitizeDisplayText(friend.DisplayName, 40);
                                Friends.Add(friend);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                BetterFusionLogger.Warn($"Failed loading friends list: {ex.Message}");
            }

            try
            {
                if (File.Exists(ChatFilePath))
                {
                    var raw = File.ReadAllText(ChatFilePath);
                    var env = JsonConvert.DeserializeObject<ChatHistorySaveEnvelope>(raw);
                    if (env?.Conversations != null)
                    {
                        foreach (var kv in env.Conversations)
                        {
                            if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value != null)
                            {
                                Conversations[kv.Key] = kv.Value;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                BetterFusionLogger.Warn($"Failed loading chat history: {ex.Message}");
            }
        }
    }

    public static void SaveAll()
    {
        lock (Sync)
        {
            SaveFriendsInternal();
            SaveChatInternal();
        }
    }

    public static IReadOnlyList<FriendRecord> GetFriendsSnapshot()
    {
        lock (Sync)
        {
            return Friends
                .OrderByDescending(f => f.IsFavorite)
                .ThenBy(f => f.DisplayName, StringComparer.OrdinalIgnoreCase)
                .Select(f => new FriendRecord
                {
                    PlatformId = f.PlatformId,
                    DisplayName = f.DisplayName,
                    Note = f.Note,
                    AddedAtUnixMs = f.AddedAtUnixMs,
                    LastSeenUnixMs = f.LastSeenUnixMs,
                    LastKnownLobbyCode = f.LastKnownLobbyCode,
                    LastKnownLobbyId = f.LastKnownLobbyId,
                    IsFavorite = f.IsFavorite
                })
                .ToList();
        }
    }

    public static bool IsFriend(string? platformId)
    {
        if (string.IsNullOrWhiteSpace(platformId))
        {
            return false;
        }

        lock (Sync)
        {
            return Friends.Any(f => string.Equals(f.PlatformId, platformId, StringComparison.Ordinal));
        }
    }

    public static FriendRecord? GetFriend(string? platformId)
    {
        if (string.IsNullOrWhiteSpace(platformId))
        {
            return null;
        }

        lock (Sync)
        {
            return Friends.FirstOrDefault(f => string.Equals(f.PlatformId, platformId, StringComparison.Ordinal));
        }
    }

    public static bool AddOrUpdateFriend(string platformId, string displayName, string? lobbyCode = null, string? lobbyId = null)
    {
        if (string.IsNullOrWhiteSpace(platformId))
        {
            return false;
        }

        platformId = platformId.Trim();
        string safeName = NetworkSecurityValidator.SanitizeDisplayText(displayName, 40);
        if (string.IsNullOrEmpty(safeName))
        {
            safeName = "FusionPlayer";
        }

        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        lock (Sync)
        {
            var existing = Friends.FirstOrDefault(f => string.Equals(f.PlatformId, platformId, StringComparison.Ordinal));
            if (existing != null)
            {
                existing.DisplayName = safeName;
                existing.LastSeenUnixMs = now;
                if (!string.IsNullOrWhiteSpace(lobbyCode))
                {
                    existing.LastKnownLobbyCode = NetworkSecurityValidator.SanitizeDisplayText(lobbyCode, 24);
                }

                if (!string.IsNullOrWhiteSpace(lobbyId))
                {
                    existing.LastKnownLobbyId = NetworkSecurityValidator.SanitizeDisplayText(lobbyId, 64);
                }
            }
            else
            {
                Friends.Add(new FriendRecord
                {
                    PlatformId = platformId,
                    DisplayName = safeName,
                    AddedAtUnixMs = now,
                    LastSeenUnixMs = now,
                    LastKnownLobbyCode = NetworkSecurityValidator.SanitizeDisplayText(lobbyCode, 24),
                    LastKnownLobbyId = NetworkSecurityValidator.SanitizeDisplayText(lobbyId, 64)
                });
            }

            SaveFriendsInternal();
        }

        OnFriendsChanged?.Invoke();
        return true;
    }

    public static bool RemoveFriend(string platformId)
    {
        if (string.IsNullOrWhiteSpace(platformId))
        {
            return false;
        }

        bool removed;
        lock (Sync)
        {
            removed = Friends.RemoveAll(f => string.Equals(f.PlatformId, platformId, StringComparison.Ordinal)) > 0;
            if (removed)
            {
                SaveFriendsInternal();
            }
        }

        if (removed)
        {
            OnFriendsChanged?.Invoke();
        }

        return removed;
    }

    public static IReadOnlyList<ChatMessageRecord> GetMessages(string? peerPlatformId)
    {
        if (string.IsNullOrWhiteSpace(peerPlatformId))
        {
            return Array.Empty<ChatMessageRecord>();
        }

        lock (Sync)
        {
            if (!Conversations.TryGetValue(peerPlatformId, out var list))
            {
                return Array.Empty<ChatMessageRecord>();
            }

            return list.ToList();
        }
    }

    public static void AppendChatMessage(
        string peerPlatformId,
        string senderPlatformId,
        string senderName,
        string text,
        bool isOutgoing)
    {
        if (string.IsNullOrWhiteSpace(peerPlatformId) || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        string safeText = NetworkSecurityValidator.SanitizeDisplayText(text, 220);
        if (string.IsNullOrEmpty(safeText))
        {
            return;
        }

        string safeSender = NetworkSecurityValidator.SanitizeDisplayText(senderName, 40);
        if (string.IsNullOrEmpty(safeSender))
        {
            safeSender = "Player";
        }

        lock (Sync)
        {
            if (!Conversations.TryGetValue(peerPlatformId, out var list))
            {
                list = new List<ChatMessageRecord>();
                Conversations[peerPlatformId] = list;
            }

            list.Add(new ChatMessageRecord
            {
                PeerPlatformId = peerPlatformId,
                SenderPlatformId = senderPlatformId,
                SenderName = safeSender,
                Text = safeText,
                TimestampUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                IsOutgoing = isOutgoing
            });

            int max = BetterFusionConfig.Instance.MaxChatHistoryPerFriend;
            while (list.Count > max)
            {
                list.RemoveAt(0);
            }

            SaveChatInternal();
        }

        OnChatUpdated?.Invoke(peerPlatformId);
    }

    private static void SaveFriendsInternal()
    {
        try
        {
            Directory.CreateDirectory(BetterFusionConfig.DataDirectory);
            var env = new FriendsSaveEnvelope { Friends = Friends };
            File.WriteAllText(FriendsFilePath, JsonConvert.SerializeObject(env, Formatting.Indented));
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Failed writing friends.json: {ex.Message}");
        }
    }

    private static void SaveChatInternal()
    {
        try
        {
            Directory.CreateDirectory(BetterFusionConfig.DataDirectory);
            var env = new ChatHistorySaveEnvelope { Conversations = Conversations };
            File.WriteAllText(ChatFilePath, JsonConvert.SerializeObject(env, Formatting.Indented));
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Failed writing chat_history.json: {ex.Message}");
        }
    }
}
