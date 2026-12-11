using BetterFusion.Core;
using HarmonyLib;
using LabFusion.Network;
using LabFusion.Player;
using LabFusion.SDK.Metadata;

namespace BetterFusion.Security;

public static class FusionNetworkGuardPatches
{
    private static bool _installed;

    public static void Install(HarmonyLib.Harmony harmony)
    {
        if (_installed)
        {
            return;
        }

        _installed = true;

        try
        {
            // 1. Intercept all MessageHandler pipelines safely (StartHandlingMessage + FinishHandlingMessage use plain struct ReceivedMessage, no ref struct)
            var startHandling = AccessTools.Method(typeof(MessageHandler), "StartHandlingMessage", new[] { typeof(ReceivedMessage) });
            if (startHandling != null)
            {
                harmony.Patch(
                    startHandling,
                    prefix: new HarmonyMethod(typeof(FusionNetworkGuardPatches), nameof(StartHandlingMessagePrefix)),
                    finalizer: new HarmonyMethod(typeof(FusionNetworkGuardPatches), nameof(HandlerExceptionFinalizer)));
            }

            var finishHandling = AccessTools.Method(typeof(MessageHandler), "FinishHandlingMessage", new[] { typeof(ReceivedMessage) });
            if (finishHandling != null)
            {
                harmony.Patch(
                    finishHandling,
                    prefix: new HarmonyMethod(typeof(FusionNetworkGuardPatches), nameof(FinishHandlingMessagePrefix)),
                    finalizer: new HarmonyMethod(typeof(FusionNetworkGuardPatches), nameof(HandlerExceptionFinalizer)));
            }

            // 2. Sanitize incoming/applied metadata strings to neutralize TMP RichText & Zalgo bombs
            var forceSetMeta = AccessTools.Method(typeof(NetworkMetadata), nameof(NetworkMetadata.ForceSetLocalMetadata), new[] { typeof(string), typeof(string) });
            if (forceSetMeta != null)
            {
                harmony.Patch(
                    forceSetMeta,
                    prefix: new HarmonyMethod(typeof(FusionNetworkGuardPatches), nameof(ForceSetLocalMetadataPrefix)));
            }

            BetterFusionLogger.Info("Network security guards installed on MessageHandler & NetworkMetadata.");
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Error("Failed installing FusionNetworkGuardPatches", ex);
        }
    }

    private static bool StartHandlingMessagePrefix(MessageHandler __instance, ReceivedMessage received)
    {
        if (!BetterFusionConfig.Instance.EnableSecurityHardening)
        {
            return true;
        }

        // Payload bounds guard
        int maxBytes = BetterFusionConfig.Instance.MaxPayloadBytes;
        if (received.Bytes == null || received.Bytes.Length > maxBytes)
        {
            BetterFusionLogger.Warn(
                $"Dropped oversized or null packet on {__instance.GetType().Name} (bytes={received.Bytes?.Length ?? 0}, limit={maxBytes}).");
            return false;
        }

        // Build stable sender key (PlatformID string or small:<byte>)
        string senderKey = ResolveSenderKey(received);

        // Exempt local self loopback on host-client boundary from flood throttling
        bool isLocalSender = IsLocalSender(received);

        if (!isLocalSender && !string.IsNullOrEmpty(senderKey))
        {
            // Skip rate limiting on high-frequency pose/voice channels when threshold is normal,
            // or enforce per-peer PPS ceiling across all packets
            if (!PacketRateLimiter.AllowPacket(senderKey, out _))
            {
                return false;
            }
        }

        return true;
    }

    private static bool FinishHandlingMessagePrefix(MessageHandler __instance, ReceivedMessage received)
    {
        if (!BetterFusionConfig.Instance.EnableSecurityHardening)
        {
            return true;
        }

        bool isLocal = IsLocalSender(received);
        string senderKey = ResolveSenderKey(received);

        // Enforce expected receiver invariants proactively so bad handlers never even run
        if (__instance.ExpectedReceiver == ExpectedReceiverType.ServerOnly && !received.IsServerHandled)
        {
            return false;
        }

        if (__instance.ExpectedReceiver == ExpectedReceiverType.ClientsOnly && received.IsServerHandled)
        {
            return false;
        }

        // Reject spoofed/unvalidated TargetRelay routes if Target is invalid or missing sender on relay types that require it
        if (!isLocal && received.IsServerHandled)
        {
            if ((__instance is SpawnRequestMessage || __instance is NetworkPropCreateMessage) &&
                !PacketRateLimiter.AllowSpawnRequest(senderKey))
            {
                return false;
            }

            if (__instance is PlayerRepAvatarMessage &&
                !PacketRateLimiter.AllowAvatarSwap(senderKey))
            {
                return false;
            }
        }

        // Also protect client-side against an abusive peer spamming avatar swaps
        if (!isLocal && !received.IsServerHandled && __instance is PlayerRepAvatarMessage)
        {
            if (!PacketRateLimiter.AllowAvatarSwap(senderKey))
            {
                return false;
            }
        }

        return true;
    }

    private static Exception? HandlerExceptionFinalizer(MessageHandler __instance, Exception? __exception)
    {
        if (__exception != null)
        {
            BetterFusionLogger.Warn(
                $"Isolated exception in message handler '{__instance?.GetType().Name}': {__exception.GetType().Name} - {__exception.Message}");
        }

        // Absorb so a malformed remote packet never drops the session or freezes the main thread
        return null;
    }

    private static void ForceSetLocalMetadataPrefix(string key, ref string value)
    {
        if (!BetterFusionConfig.Instance.EnableSecurityHardening || string.IsNullOrEmpty(value))
        {
            return;
        }

        value = NetworkSecurityValidator.SanitizeMetadataValue(key, value);
    }

    private static string ResolveSenderKey(ReceivedMessage received)
    {
        if (!string.IsNullOrEmpty(received.PlatformID))
        {
            return received.PlatformID;
        }

        if (received.Sender.HasValue)
        {
            var pid = PlayerIDManager.GetPlayerID(received.Sender.Value);
            if (pid != null && !string.IsNullOrEmpty(pid.PlatformID))
            {
                return pid.PlatformID;
            }

            return $"small:{received.Sender.Value}";
        }

        return string.Empty;
    }

    private static bool IsLocalSender(ReceivedMessage received)
    {
        if (!string.IsNullOrEmpty(received.PlatformID) &&
            string.Equals(received.PlatformID, PlayerIDManager.LocalPlatformID, StringComparison.Ordinal))
        {
            return true;
        }

        if (received.Sender.HasValue && PlayerIDManager.LocalID != null &&
            received.Sender.Value == PlayerIDManager.LocalSmallID)
        {
            return true;
        }

        return false;
    }
}
