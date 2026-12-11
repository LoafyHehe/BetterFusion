using System.Collections.Concurrent;
using BetterFusion.Core;
using BetterFusion.Security;
using LabFusion.Extensions;
using LabFusion.Network;
using LabFusion.Network.Serialization;
using LabFusion.Player;
using LabFusion.UI.Popups;
using LabFusion.Utilities;

namespace BetterFusion.Social;

public class BetterFusionSocialMessage : NativeMessageHandler
{
    public const byte BetterFusionSocialTag = 250;

    public override byte Tag => BetterFusionSocialTag;

    protected override void OnHandleMessage(ReceivedMessage received)
    {
        SocialNetworkTransport.HandleIncomingPacket(received);
    }
}

public static class SocialNetworkTransport
{
    private static readonly ConcurrentDictionary<string, LivePeerPresence> LivePeers =
        new(StringComparer.Ordinal);

    private static bool _initialized;
    private static DateTime _nextPresenceBroadcastUtc = DateTime.MinValue;

    public static event Action? OnPresenceUpdated;
    public static event Action<string, string, string>? OnLobbyInviteReceived; // fromId, fromName, lobbyCode
    public static event Action<string, string, SocialPacketType>? OnCallSignalReceived; // fromId, fromName, signal
    public static event Action<string, byte[]>? OnVoiceAudioReceived; // fromId, pcm16
    public static event Action<string, byte[], int, int>? OnVideoFrameReceived; // fromId, jpegBytes, w, h

    public static void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        try
        {
            MultiplayerHooking.OnStartedServer += BroadcastLocalPresenceNow;
            MultiplayerHooking.OnJoinedServer += BroadcastLocalPresenceNow;
            MultiplayerHooking.OnPlayerJoined += OnPlayerJoined;
            MultiplayerHooking.OnPlayerLeft += OnPlayerLeft;
            MultiplayerHooking.OnDisconnected += OnDisconnected;
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"SocialNetworkTransport hook warning: {ex.Message}");
        }
    }

    public static void Tick()
    {
        if (!BetterFusionConfig.Instance.EnableSocialSuite || !NetworkInfo.HasServer)
        {
            return;
        }

        if (DateTime.UtcNow >= _nextPresenceBroadcastUtc)
        {
            _nextPresenceBroadcastUtc = DateTime.UtcNow.AddSeconds(8);
            BroadcastLocalPresenceNow();
        }
    }

    public static IReadOnlyList<LivePeerPresence> GetLivePeersSnapshot()
    {
        var result = new List<LivePeerPresence>();
        foreach (var kv in LivePeers)
        {
            result.Add(kv.Value);
        }

        // Also seed from active Fusion PlayerIDManager so players without BetterFusion still appear for quick-add
        foreach (var pid in PlayerIDManager.PlayerIDs)
        {
            if (pid == null || !pid.IsValid || pid.IsMe || string.IsNullOrEmpty(pid.PlatformID))
            {
                continue;
            }

            if (!LivePeers.ContainsKey(pid.PlatformID))
            {
                pid.TryGetDisplayName(out var name);
                result.Add(new LivePeerPresence
                {
                    PlatformId = pid.PlatformID,
                    SmallId = pid.SmallID,
                    DisplayName = NetworkSecurityValidator.SanitizeDisplayText(name ?? pid.PlatformID, 40),
                    LobbyCode = NetworkHelper.GetServerCode() ?? string.Empty,
                    LobbyId = NetworkHelper.GetSeverID() ?? string.Empty,
                    LastUpdatedUtc = DateTime.UtcNow
                });
            }
        }

        return result;
    }

    public static bool TryGetSmallIdForPeer(string platformId, out byte smallId)
    {
        smallId = 0;
        if (string.IsNullOrWhiteSpace(platformId))
        {
            return false;
        }

        var pid = PlayerIDManager.GetPlayerID(platformId);
        if (pid != null && pid.IsValid)
        {
            smallId = pid.SmallID;
            return true;
        }

        if (LivePeers.TryGetValue(platformId, out var presence))
        {
            var fallback = PlayerIDManager.GetPlayerID(presence.SmallId);
            if (fallback != null && string.Equals(fallback.PlatformID, platformId, StringComparison.Ordinal))
            {
                smallId = presence.SmallId;
                return true;
            }
        }

        return false;
    }

    public static void BroadcastLocalPresenceNow()
    {
        if (!NetworkInfo.HasServer || PlayerIDManager.LocalID == null)
        {
            return;
        }

        string name = GetLocalDisplayName();
        string code = NetworkHelper.GetServerCode() ?? string.Empty;
        string serverId = NetworkHelper.GetSeverID() ?? string.Empty;

        SendSocialPayload(
            targetSmallId: null,
            reliable: true,
            SocialPacketType.Presence,
            writer =>
            {
                writer.Write(name);
                writer.Write(code);
                writer.Write(serverId);
                writer.Write(PlatformHelper.GetPlatformName());
            });
    }

    public static bool SendChatText(string targetPlatformId, string messageText)
    {
        string cleaned = NetworkSecurityValidator.SanitizeDisplayText(messageText, 220);
        if (string.IsNullOrWhiteSpace(cleaned) || string.IsNullOrWhiteSpace(targetPlatformId))
        {
            return false;
        }

        string localId = PlayerIDManager.LocalPlatformID ?? "local";
        string localName = GetLocalDisplayName();

        FriendsStorage.AppendChatMessage(targetPlatformId, localId, localName, cleaned, isOutgoing: true);

        if (!TryGetSmallIdForPeer(targetPlatformId, out byte targetSmallId))
        {
            return true; // Saved locally even if peer is currently offline
        }

        SendSocialPayload(
            targetSmallId,
            reliable: true,
            SocialPacketType.ChatText,
            writer =>
            {
                writer.Write(localName);
                writer.Write(cleaned);
            });

        return true;
    }

    public static bool SendLobbyInvite(string targetPlatformId)
    {
        if (!NetworkInfo.HasServer || !TryGetSmallIdForPeer(targetPlatformId, out byte targetSmallId))
        {
            return false;
        }

        string code = NetworkHelper.GetServerCode() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(code))
        {
            return false;
        }

        string localName = GetLocalDisplayName();
        SendSocialPayload(
            targetSmallId,
            reliable: true,
            SocialPacketType.LobbyInvite,
            writer =>
            {
                writer.Write(localName);
                writer.Write(code);
            });

        return true;
    }

    public static bool SendCallSignal(string targetPlatformId, SocialPacketType signalType)
    {
        if (!TryGetSmallIdForPeer(targetPlatformId, out byte targetSmallId))
        {
            return false;
        }

        string localName = GetLocalDisplayName();
        SendSocialPayload(
            targetSmallId,
            reliable: true,
            signalType,
            writer => { writer.Write(localName); });

        return true;
    }

    public static void SendVoiceAudio(string targetPlatformId, byte[] pcmBytes)
    {
        if (pcmBytes == null || pcmBytes.Length == 0 || !TryGetSmallIdForPeer(targetPlatformId, out byte targetSmallId))
        {
            return;
        }

        SendSocialPayload(
            targetSmallId,
            reliable: false,
            SocialPacketType.VoiceAudio,
            writer => { writer.Write(pcmBytes); });
    }

    public static void SendVideoFrame(string targetPlatformId, byte[] jpegBytes, int width, int height)
    {
        if (jpegBytes == null || jpegBytes.Length == 0 || jpegBytes.Length > 48000 ||
            !TryGetSmallIdForPeer(targetPlatformId, out byte targetSmallId))
        {
            return;
        }

        int requiredCapacity = jpegBytes.Length + 64;
        SendSocialPayload(
            targetSmallId,
            reliable: false,
            SocialPacketType.VideoFrame,
            writer =>
            {
                writer.Write((ushort)width);
                writer.Write((ushort)height);
                writer.Write(jpegBytes);
            },
            requiredCapacity);
    }

    private static void SendSocialPayload(
        byte? targetSmallId,
        bool reliable,
        SocialPacketType packetType,
        Action<NetWriter> writeBody,
        int capacity = NetWriter.DefaultCapacity)
    {
        if (!NetworkInfo.HasServer || NetworkLayerManager.Layer == null)
        {
            return;
        }

        var channel = reliable ? NetworkChannel.Reliable : NetworkChannel.Unreliable;

        try
        {
            using var writer = NetWriter.Create(Math.Max(NetWriter.DefaultCapacity, capacity));
            writer.Write((byte)packetType);
            writeBody(writer);

            if (targetSmallId.HasValue)
            {
                if (NetworkInfo.IsHost)
                {
                    using var message = NetMessage.Create(BetterFusionSocialMessage.BetterFusionSocialTag, writer, CommonMessageRoutes.None);
                    MessageSender.SendFromServer(targetSmallId.Value, channel, message);
                }
                else
                {
                    var route = new MessageRoute(targetSmallId.Value, channel);
                    using var message = NetMessage.Create(BetterFusionSocialMessage.BetterFusionSocialTag, writer, route);
                    MessageSender.SendToServer(channel, message);
                }
            }
            else
            {
                var route = reliable
                    ? CommonMessageRoutes.ReliableToOtherClients
                    : CommonMessageRoutes.UnreliableToOtherClients;
                using var message = NetMessage.Create(BetterFusionSocialMessage.BetterFusionSocialTag, writer, route);
                MessageSender.BroadcastMessage(channel, message);
            }
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"SendSocialPayload({packetType}) error: {ex.Message}");
        }
    }

    internal static void HandleIncomingPacket(ReceivedMessage received)
    {
        if (!BetterFusionConfig.Instance.EnableSocialSuite || !received.Sender.HasValue)
        {
            return;
        }

        var senderPlayer = PlayerIDManager.GetPlayerID(received.Sender.Value);
        string senderPlatformId = senderPlayer?.PlatformID ?? received.PlatformID ?? string.Empty;
        if (string.IsNullOrEmpty(senderPlatformId) ||
            string.Equals(senderPlatformId, PlayerIDManager.LocalPlatformID, StringComparison.Ordinal))
        {
            return;
        }

        string fallbackName = senderPlatformId;
        if (senderPlayer != null && senderPlayer.TryGetDisplayName(out var dn))
        {
            fallbackName = dn;
        }

        try
        {
            using var reader = NetReader.Create(received.Bytes);
            var type = (SocialPacketType)reader.ReadByte();

            switch (type)
            {
                case SocialPacketType.Presence:
                {
                    string name = NetworkSecurityValidator.SanitizeDisplayText(reader.ReadString(), 40);
                    string code = NetworkSecurityValidator.SanitizeDisplayText(reader.ReadString(), 24);
                    string serverId = NetworkSecurityValidator.SanitizeDisplayText(reader.ReadString(), 64);
                    string platformName = NetworkSecurityValidator.SanitizeDisplayText(reader.ReadString(), 16);

                    LivePeers[senderPlatformId] = new LivePeerPresence
                    {
                        PlatformId = senderPlatformId,
                        SmallId = received.Sender.Value,
                        DisplayName = string.IsNullOrEmpty(name) ? fallbackName : name,
                        LobbyCode = code,
                        LobbyId = serverId,
                        PlatformName = platformName,
                        LastUpdatedUtc = DateTime.UtcNow
                    };

                    if (FriendsStorage.IsFriend(senderPlatformId))
                    {
                        FriendsStorage.AddOrUpdateFriend(senderPlatformId, name, code, serverId);
                    }

                    OnPresenceUpdated?.Invoke();
                    break;
                }

                case SocialPacketType.ChatText:
                {
                    string name = NetworkSecurityValidator.SanitizeDisplayText(reader.ReadString(), 40);
                    string text = NetworkSecurityValidator.SanitizeDisplayText(reader.ReadString(), 220);
                    string display = string.IsNullOrEmpty(name) ? fallbackName : name;

                    FriendsStorage.AppendChatMessage(senderPlatformId, senderPlatformId, display, text, isOutgoing: false);

                    Notifier.Send(new Notification
                    {
                        Title = $"{display}",
                        Message = text,
                        Type = NotificationType.INFORMATION,
                        SaveToMenu = false,
                        ShowPopup = true,
                        PopupLength = 3.5f
                    });
                    break;
                }

                case SocialPacketType.LobbyInvite:
                {
                    string name = NetworkSecurityValidator.SanitizeDisplayText(reader.ReadString(), 40);
                    string code = NetworkSecurityValidator.SanitizeDisplayText(reader.ReadString(), 24);
                    string display = string.IsNullOrEmpty(name) ? fallbackName : name;

                    OnLobbyInviteReceived?.Invoke(senderPlatformId, display, code);

                    Notifier.Send(new Notification
                    {
                        Title = $"Invite from {display}",
                        Message = $"Lobby Code: {code}",
                        Type = NotificationType.INFORMATION,
                        SaveToMenu = true,
                        ShowPopup = true,
                        PopupLength = 5f,
                        OnAccepted = () => ConnectionStabilityMonitor.TryJoinLobbyByCode(code)
                    });
                    break;
                }

                case SocialPacketType.CallOffer:
                case SocialPacketType.CallAccept:
                case SocialPacketType.CallDecline:
                case SocialPacketType.CallHangup:
                {
                    string name = NetworkSecurityValidator.SanitizeDisplayText(reader.ReadString(), 40);
                    string display = string.IsNullOrEmpty(name) ? fallbackName : name;
                    OnCallSignalReceived?.Invoke(senderPlatformId, display, type);
                    break;
                }

                case SocialPacketType.VoiceAudio:
                {
                    byte[]? audio = reader.ReadBytes();
                    if (audio != null && audio.Length > 0 && audio.Length <= 8192)
                    {
                        OnVoiceAudioReceived?.Invoke(senderPlatformId, audio);
                    }
                    break;
                }

                case SocialPacketType.VideoFrame:
                {
                    int w = reader.ReadUInt16();
                    int h = reader.ReadUInt16();
                    byte[]? jpg = reader.ReadBytes();
                    if (jpg != null && jpg.Length > 0 && jpg.Length <= 48000)
                    {
                        OnVideoFrameReceived?.Invoke(senderPlatformId, jpg, w, h);
                    }
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Social packet parse error: {ex.Message}");
        }
    }

    private static string GetLocalDisplayName()
    {
        if (!string.IsNullOrWhiteSpace(LocalPlayer.Username))
        {
            return NetworkSecurityValidator.SanitizeDisplayText(LocalPlayer.Username, 40);
        }

        return "FusionPlayer";
    }

    private static void OnPlayerJoined(PlayerID id)
    {
        BroadcastLocalPresenceNow();
    }

    private static void OnPlayerLeft(PlayerID id)
    {
        if (id != null && !string.IsNullOrEmpty(id.PlatformID))
        {
            LivePeers.TryRemove(id.PlatformID, out _);
            OnPresenceUpdated?.Invoke();
        }
    }

    private static void OnDisconnected()
    {
        LivePeers.Clear();
        OnPresenceUpdated?.Invoke();
    }
}
