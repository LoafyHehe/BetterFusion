using BetterFusion.Core;
using LabFusion.Network;
using LabFusion.Network.Serialization;
using LabFusion.Player;

namespace BetterFusion.Network;

public enum ControlPacketType : byte
{
    ServerVoicePolicy = 1,
    ServerRulesBroadcast = 2,
    VoteStart = 3,
    VoteCast = 4,
    VoteUpdate = 5,
    VoteEnded = 6
}

public sealed class BetterFusionControlMessage : NativeMessageHandler
{
    public const byte BetterFusionControlTag = 251;

    public override byte Tag => BetterFusionControlTag;

    protected override void OnHandleMessage(ReceivedMessage received)
    {
        BetterFusionControlTransport.HandleIncomingPacket(received);
    }
}

public static class BetterFusionControlTransport
{
    public static event Action<byte, ControlPacketType, NetReader>? OnClientControlPacket;
    public static event Action<byte, ControlPacketType, NetReader>? OnServerControlPacket;

    public static void SendToServer(ControlPacketType packetType, Action<NetWriter> writeBody)
    {
        if (!NetworkInfo.HasServer || NetworkLayerManager.Layer == null)
        {
            return;
        }

        try
        {
            using var writer = NetWriter.Create();
            writer.Write((byte)packetType);
            writeBody(writer);

            if (NetworkInfo.IsHost)
            {
                // Host invokes server handler locally via round-trip bytes
                byte[] all = writer.Buffer.ToArray();
                using var reader = NetReader.Create(all);
                _ = reader.ReadByte(); // packetType
                OnServerControlPacket?.Invoke(PlayerIDManager.LocalSmallID, packetType, reader);
                return;
            }

            using var message = NetMessage.Create(BetterFusionControlMessage.BetterFusionControlTag, writer, CommonMessageRoutes.ReliableToServer);
            MessageSender.SendToServer(NetworkChannel.Reliable, message);
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"SendToServer({packetType}) error: {ex.Message}");
        }
    }

    public static void BroadcastToClients(ControlPacketType packetType, Action<NetWriter> writeBody, bool includeHostLocal = false)
    {
        if (!NetworkInfo.HasServer || !NetworkInfo.IsHost || NetworkLayerManager.Layer == null)
        {
            return;
        }

        try
        {
            using var writer = NetWriter.Create();
            writer.Write((byte)packetType);
            writeBody(writer);

            using var message = NetMessage.Create(BetterFusionControlMessage.BetterFusionControlTag, writer, CommonMessageRoutes.None);
            MessageSender.BroadcastMessageExcept(PlayerIDManager.LocalSmallID, NetworkChannel.Reliable, message, false);

            if (includeHostLocal)
            {
                byte[] all = writer.Buffer.ToArray();
                using var reader = NetReader.Create(all);
                _ = reader.ReadByte();
                OnClientControlPacket?.Invoke(PlayerIDManager.LocalSmallID, packetType, reader);
            }
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"BroadcastToClients({packetType}) error: {ex.Message}");
        }
    }

    public static void SendToClient(byte targetSmallId, ControlPacketType packetType, Action<NetWriter> writeBody)
    {
        if (!NetworkInfo.HasServer || !NetworkInfo.IsHost || NetworkLayerManager.Layer == null)
        {
            return;
        }

        try
        {
            using var writer = NetWriter.Create();
            writer.Write((byte)packetType);
            writeBody(writer);

            using var message = NetMessage.Create(BetterFusionControlMessage.BetterFusionControlTag, writer, CommonMessageRoutes.None);
            MessageSender.SendFromServer(targetSmallId, NetworkChannel.Reliable, message);
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"SendToClient({targetSmallId}, {packetType}) error: {ex.Message}");
        }
    }

    internal static void HandleIncomingPacket(ReceivedMessage received)
    {
        if (!received.Sender.HasValue || received.Bytes == null || received.Bytes.Length == 0)
        {
            return;
        }

        try
        {
            using var reader = NetReader.Create(received.Bytes);
            var type = (ControlPacketType)reader.ReadByte();

            if (received.IsServerHandled && NetworkInfo.IsHost)
            {
                OnServerControlPacket?.Invoke(received.Sender.Value, type, reader);
            }
            else
            {
                OnClientControlPacket?.Invoke(received.Sender.Value, type, reader);
            }
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Control packet parse error: {ex.Message}");
        }
    }
}
