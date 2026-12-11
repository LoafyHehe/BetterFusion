using BetterFusion.Core;
using LabFusion.Data;
using LabFusion.Entities;
using LabFusion.Network;
using LabFusion.Player;
using LabFusion.Scene;
using LabFusion.Senders;
using LabFusion.UI.Popups;
using LabFusion.Utilities;
using UnityEngine;

namespace BetterFusion.Gameplay;

public static class HostTeleportSuite
{
    private sealed class PendingSpawnTp
    {
        public byte SmallId;
        public DateTime ReadyAfterUtc;
        public int Attempts;
    }

    private static readonly List<PendingSpawnTp> PendingJoinTeleports = new();

    private static bool _initialized;
    private static bool _spawnLocked;
    private static Vector3 _lockedSpawnPos;
    private static string _lockedSpawnBarcode = string.Empty;

    public static bool IsSpawnLocked => _spawnLocked;
    public static string LockedSpawnBarcode => _lockedSpawnBarcode;

    public static void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        try
        {
            MultiplayerHooking.OnPlayerJoined += OnPlayerJoined;
            MultiplayerHooking.OnPlayerAction += OnPlayerAction;
            MultiplayerHooking.OnMainSceneInitialized += OnMainSceneInitialized;
            MultiplayerHooking.OnDisconnected += OnDisconnected;
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"HostTeleportSuite init warning: {ex.Message}");
        }
    }

    public static void Tick()
    {
        if (!NetworkInfo.IsHost || !NetworkInfo.HasServer || !_spawnLocked || PendingJoinTeleports.Count == 0)
        {
            return;
        }

        if (!string.Equals(FusionSceneManager.Barcode, _lockedSpawnBarcode, StringComparison.Ordinal))
        {
            return;
        }

        DateTime now = DateTime.UtcNow;
        for (int i = PendingJoinTeleports.Count - 1; i >= 0; i--)
        {
            var pending = PendingJoinTeleports[i];
            if (now < pending.ReadyAfterUtc)
            {
                continue;
            }

            var pid = PlayerIDManager.GetPlayerID(pending.SmallId);
            if (pid == null || !pid.IsValid)
            {
                PendingJoinTeleports.RemoveAt(i);
                continue;
            }

            if (NetworkPlayerManager.TryGetPlayer(pid.SmallID, out var np) && np.HasRig)
            {
                PlayerSender.SendPlayerTeleport(pid, _lockedSpawnPos);
                PendingJoinTeleports.RemoveAt(i);
            }
            else if (++pending.Attempts > 20)
            {
                PendingJoinTeleports.RemoveAt(i);
            }
            else
            {
                pending.ReadyAfterUtc = now.AddSeconds(0.5);
            }
        }
    }

    public static bool TeleportToPlayer(PlayerID target)
    {
        if (!EnsureHostOnly("Teleport To Player"))
        {
            return false;
        }

        if (target == null || !target.IsValid || target.IsMe)
        {
            return false;
        }

        if (!NetworkPlayerManager.TryGetPlayer(target, out var np) || !np.HasRig || np.RigRefs.RigManager == null)
        {
            Notify("Teleport Failed", "Player rig is not loaded yet.", NotificationType.WARNING);
            return false;
        }

        Vector3 targetPos = np.RigRefs.RigManager.physicsRig.feet.transform.position + new Vector3(0.75f, 0.1f, 0f);
        LocalPlayer.TeleportToPosition(targetPos, Vector3.forward);
        return true;
    }

    public static bool BringPlayerToHost(PlayerID target)
    {
        if (!EnsureHostOnly("Bring Player"))
        {
            return false;
        }

        if (target == null || !target.IsValid || target.IsMe || !RigData.HasPlayer || RigData.Refs.RigManager == null)
        {
            return false;
        }

        Vector3 hostPos = RigData.Refs.RigManager.physicsRig.feet.transform.position + Vector3.forward * 1.1f;
        PlayerSender.SendPlayerTeleport(target, hostPos);
        return true;
    }

    public static int BringAllPlayersToHost()
    {
        if (!EnsureHostOnly("Bring All Players"))
        {
            return 0;
        }

        if (!RigData.HasPlayer || RigData.Refs.RigManager == null)
        {
            return 0;
        }

        Vector3 center = RigData.Refs.RigManager.physicsRig.feet.transform.position;
        int moved = 0;
        var remotePlayers = PlayerIDManager.PlayerIDs.Where(p => p != null && p.IsValid && !p.IsMe).ToList();
        int count = remotePlayers.Count;

        for (int i = 0; i < count; i++)
        {
            float angle = (Mathf.PI * 2f * i) / Math.Max(1, count);
            Vector3 offset = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 1.6f;
            PlayerSender.SendPlayerTeleport(remotePlayers[i], center + offset);
            moved++;
        }

        Notify("Brought Players", $"Teleported {moved} player(s) to you.", NotificationType.SUCCESS);
        return moved;
    }

    public static void SetSafeSpawnHere()
    {
        if (!EnsureHostOnly("Set Safe Spawn"))
        {
            return;
        }

        if (!RigData.HasPlayer || RigData.Refs.RigManager == null)
        {
            return;
        }

        _lockedSpawnPos = RigData.Refs.RigManager.physicsRig.feet.transform.position;
        _lockedSpawnBarcode = FusionSceneManager.Barcode ?? string.Empty;
        _spawnLocked = true;

        Notify("Safe Spawn Locked", "Joining players will automatically spawn at your position.", NotificationType.SUCCESS);
    }

    public static void ToggleSpawnLock()
    {
        if (!EnsureHostOnly("Lock Spawn Point"))
        {
            return;
        }

        if (!_spawnLocked)
        {
            SetSafeSpawnHere();
        }
        else
        {
            _spawnLocked = false;
            PendingJoinTeleports.Clear();
            Notify("Safe Spawn Unlocked", "Default map spawns restored.", NotificationType.INFORMATION);
        }
    }

    private static void OnPlayerJoined(PlayerID id)
    {
        if (!NetworkInfo.IsHost || !_spawnLocked || id == null || id.IsMe)
        {
            return;
        }

        PendingJoinTeleports.Add(new PendingSpawnTp
        {
            SmallId = id.SmallID,
            ReadyAfterUtc = DateTime.UtcNow.AddSeconds(2.0),
            Attempts = 0
        });
    }

    private static void OnPlayerAction(PlayerID player, PlayerActionType type, PlayerID? otherPlayer = null)
    {
        if (type != PlayerActionType.RESPAWN || !NetworkInfo.IsHost || !_spawnLocked || player == null || player.IsMe)
        {
            return;
        }

        PendingJoinTeleports.Add(new PendingSpawnTp
        {
            SmallId = player.SmallID,
            ReadyAfterUtc = DateTime.UtcNow.AddSeconds(0.4),
            Attempts = 0
        });
    }

    private static void OnMainSceneInitialized()
    {
        if (!string.Equals(FusionSceneManager.Barcode, _lockedSpawnBarcode, StringComparison.Ordinal))
        {
            _spawnLocked = false;
            PendingJoinTeleports.Clear();
        }
    }

    private static void OnDisconnected()
    {
        _spawnLocked = false;
        _lockedSpawnBarcode = string.Empty;
        PendingJoinTeleports.Clear();
    }

    private static bool EnsureHostOnly(string actionName)
    {
        if (NetworkInfo.HasServer && !NetworkInfo.IsHost)
        {
            Notify("Host Only", $"Only the host can use {actionName}.", NotificationType.WARNING);
            return false;
        }

        return NetworkInfo.HasServer;
    }

    private static void Notify(string title, string message, NotificationType type)
    {
        Notifier.Send(new Notification
        {
            Title = title,
            Message = message,
            Type = type,
            SaveToMenu = false,
            ShowPopup = true,
            PopupLength = 3f
        });
    }
}
