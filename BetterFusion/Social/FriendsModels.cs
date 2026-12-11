namespace BetterFusion.Social;

public enum SocialPacketType : byte
{
    Presence = 1,
    LobbyInvite = 2,
    ChatText = 3,
    CallOffer = 4,
    CallAccept = 5,
    CallDecline = 6,
    CallHangup = 7,
    VoiceAudio = 8,
    VideoFrame = 9
}

public enum SocialCallState
{
    Idle = 0,
    OutgoingRinging = 1,
    IncomingRinging = 2,
    Connected = 3
}

public sealed class FriendRecord
{
    public string PlatformId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = "FusionPlayer";
    public string Note { get; set; } = string.Empty;
    public long AddedAtUnixMs { get; set; }
    public long LastSeenUnixMs { get; set; }
    public string LastKnownLobbyCode { get; set; } = string.Empty;
    public string LastKnownLobbyId { get; set; } = string.Empty;
    public bool IsFavorite { get; set; }
}

public sealed class ChatMessageRecord
{
    public string PeerPlatformId { get; set; } = string.Empty;
    public string SenderPlatformId { get; set; } = string.Empty;
    public string SenderName { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public long TimestampUnixMs { get; set; }
    public bool IsOutgoing { get; set; }
}

public sealed class LivePeerPresence
{
    public string PlatformId { get; set; } = string.Empty;
    public byte SmallId { get; set; }
    public string DisplayName { get; set; } = "FusionPlayer";
    public string LobbyCode { get; set; } = string.Empty;
    public string LobbyId { get; set; } = string.Empty;
    public string PlatformName { get; set; } = string.Empty;
    public DateTime LastUpdatedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class FriendsSaveEnvelope
{
    public List<FriendRecord> Friends { get; set; } = new();
}

public sealed class ChatHistorySaveEnvelope
{
    public Dictionary<string, List<ChatMessageRecord>> Conversations { get; set; } =
        new(StringComparer.Ordinal);
}
