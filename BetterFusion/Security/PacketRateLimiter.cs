using System.Collections.Concurrent;
using BetterFusion.Core;

namespace BetterFusion.Security;

public static class PacketRateLimiter
{
    private sealed class PeerCounters
    {
        public readonly object Sync = new();
        public long WindowStartTicks;
        public int PacketCount;
        public long SpawnWindowStartTicks;
        public int SpawnCount;
        public long AvatarWindowStartTicks;
        public int AvatarCount;
        public long LastWarnTicks;
        public int DroppedCount;
    }

    private static readonly ConcurrentDictionary<string, PeerCounters> Peers = new(StringComparer.Ordinal);
    private static long _lastPruneTicks = DateTime.UtcNow.Ticks;

    public static bool AllowPacket(string senderKey, out string reason)
    {
        reason = string.Empty;

        var cfg = BetterFusionConfig.Instance;
        if (!cfg.EnableSecurityHardening || string.IsNullOrEmpty(senderKey))
        {
            return true;
        }

        long now = DateTime.UtcNow.Ticks;
        MaybePrune(now);

        var peer = Peers.GetOrAdd(senderKey, _ => new PeerCounters { WindowStartTicks = now });

        lock (peer.Sync)
        {
            if (now - peer.WindowStartTicks >= TimeSpan.TicksPerSecond)
            {
                peer.WindowStartTicks = now;
                peer.PacketCount = 0;
            }

            peer.PacketCount++;
            if (peer.PacketCount > cfg.MaxPacketsPerSecondPerPeer)
            {
                peer.DroppedCount++;
                if (now - peer.LastWarnTicks >= TimeSpan.TicksPerSecond * 5)
                {
                    peer.LastWarnTicks = now;
                    BetterFusionLogger.Warn($"Rate-limiting packet flood from {senderKey} ({peer.PacketCount}/s).");
                }

                reason = "RateLimitPacketsPerSecond";
                return false;
            }
        }

        return true;
    }

    public static bool AllowSpawnRequest(string senderKey)
    {
        var cfg = BetterFusionConfig.Instance;
        if (!cfg.EnableSecurityHardening || string.IsNullOrEmpty(senderKey))
        {
            return true;
        }

        long now = DateTime.UtcNow.Ticks;
        var peer = Peers.GetOrAdd(senderKey, _ => new PeerCounters { SpawnWindowStartTicks = now });

        lock (peer.Sync)
        {
            if (now - peer.SpawnWindowStartTicks >= TimeSpan.TicksPerSecond * 5)
            {
                peer.SpawnWindowStartTicks = now;
                peer.SpawnCount = 0;
            }

            peer.SpawnCount++;
            if (peer.SpawnCount > cfg.MaxSpawnsPer5Seconds)
            {
                BetterFusionLogger.Warn($"Throttling excessive spawn requests from {senderKey} ({peer.SpawnCount} in 5s).");
                return false;
            }
        }

        return true;
    }

    public static bool AllowAvatarSwap(string senderKey)
    {
        var cfg = BetterFusionConfig.Instance;
        if (!cfg.EnableSecurityHardening || string.IsNullOrEmpty(senderKey))
        {
            return true;
        }

        long now = DateTime.UtcNow.Ticks;
        var peer = Peers.GetOrAdd(senderKey, _ => new PeerCounters { AvatarWindowStartTicks = now });

        lock (peer.Sync)
        {
            if (now - peer.AvatarWindowStartTicks >= TimeSpan.TicksPerSecond * 10)
            {
                peer.AvatarWindowStartTicks = now;
                peer.AvatarCount = 0;
            }

            peer.AvatarCount++;
            if (peer.AvatarCount > cfg.MaxAvatarChangesPer10Seconds)
            {
                BetterFusionLogger.Warn($"Throttling rapid avatar switching from {senderKey}.");
                return false;
            }
        }

        return true;
    }

    public static void ResetPeer(string senderKey)
    {
        if (!string.IsNullOrEmpty(senderKey))
        {
            Peers.TryRemove(senderKey, out _);
        }
    }

    public static void ClearAll()
    {
        Peers.Clear();
    }

    private static void MaybePrune(long now)
    {
        if (now - _lastPruneTicks < TimeSpan.TicksPerMinute)
        {
            return;
        }

        _lastPruneTicks = now;
        long staleCutoff = now - TimeSpan.TicksPerMinute * 5;
        foreach (var kv in Peers)
        {
            if (kv.Value.WindowStartTicks < staleCutoff && kv.Value.SpawnWindowStartTicks < staleCutoff)
            {
                Peers.TryRemove(kv.Key, out _);
            }
        }
    }
}
