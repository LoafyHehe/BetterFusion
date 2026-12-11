using BetterFusion.Core;
using Il2CppSLZ.Marrow;
using LabFusion.Data;
using LabFusion.UI.Popups;
using LabFusion.Utilities;
using UnityEngine;

namespace BetterFusion.Gameplay;

public static class SpectatorGhostMode
{
    private static bool _ghostActive;
    private static Vector3 _storedVelocity;

    public static bool IsGhostActive => _ghostActive;

    public static void ToggleGhostMode()
    {
        SetGhostMode(!_ghostActive);
    }

    public static void SetGhostMode(bool active)
    {
        if (_ghostActive == active || !RigData.HasPlayer)
        {
            return;
        }

        _ghostActive = active;
        BetterFusionConfig.Instance.EnableGhostSpectator = active;
        BetterFusionConfig.Save();

        var rig = RigData.Refs.RigManager;
        if (rig == null || rig.physicsRig == null)
        {
            return;
        }

        try
        {
            var pelvis = rig.physicsRig.torso?._pelvisRb;
            if (pelvis != null)
            {
                pelvis.isKinematic = active;
                pelvis.useGravity = !active;
                if (active)
                {
                    pelvis.velocity = Vector3.zero;
                    pelvis.angularVelocity = Vector3.zero;
                }
            }

            // Mute collisions on main limbs
            var colliders = rig.physicsRig.GetComponentsInChildren<Collider>(true);
            foreach (var col in colliders)
            {
                if (col != null)
                {
                    col.isTrigger = active;
                }
            }

            Notifier.Send(new Notification
            {
                Title = active ? "Spectator Ghost: ON" : "Spectator Ghost: OFF",
                Message = active ? "Noclip enabled. Smooth flight active." : "Normal physical presence restored.",
                ShowPopup = true,
                SaveToMenu = false,
                PopupLength = 2.5f,
                Type = NotificationType.INFORMATION
            });

            BetterFusionLogger.Info($"SpectatorGhostMode set to: {active}");
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Error toggling SpectatorGhostMode: {ex.Message}");
        }
    }

    public static void Tick()
    {
        if (!_ghostActive || !RigData.HasPlayer)
        {
            return;
        }

        try
        {
            var rig = RigData.Refs.RigManager;
            if (rig == null || rig.physicsRig == null)
            {
                return;
            }

            var head = RigData.Refs.Head;
            var pelvis = rig.physicsRig.torso?._pelvisRb;
            if (head == null || pelvis == null)
            {
                return;
            }

            // Gentle flight stabilization
            pelvis.velocity = Vector3.zero;
            pelvis.angularVelocity = Vector3.zero;
        }
        catch
        {
            // Suppress frame loop tick errors
        }
    }
}
