using BetterFusion.Core;
using Il2CppSLZ.Marrow;
using LabFusion.Data;
using LabFusion.Extensions;
using LabFusion.UI.Popups;
using LabFusion.Utilities;
using UnityEngine;

namespace BetterFusion.Gameplay;

public static class SpectatorGhostMode
{
    private static bool _initialized;
    private static bool _ghostActive;
    private static readonly List<(Collider Col, bool WasTrigger)> SavedColliders = new();
    private static readonly List<(Rigidbody Rb, bool WasGravity)> SavedRigidbodies = new();

    public static bool IsGhostActive => _ghostActive;

    public static void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        MultiplayerHooking.OnMainSceneInitialized += OnSceneChanged;
        MultiplayerHooking.OnDisconnected += OnDisconnected;
    }

    private static void OnSceneChanged()
    {
        if (_ghostActive)
        {
            RestoreRigPhysics();
            _ghostActive = false;
            BetterFusionConfig.Instance.EnableGhostSpectator = false;
            BetterFusionConfig.Save();
        }

        SavedColliders.Clear();
        SavedRigidbodies.Clear();
    }

    private static void OnDisconnected()
    {
        if (_ghostActive)
        {
            SetGhostMode(false);
        }
    }

    public static void ToggleGhostMode()
    {
        SetGhostMode(!_ghostActive);
    }

    public static void SetGhostMode(bool active)
    {
        if (_ghostActive == active)
        {
            return;
        }

        if (active && !RigData.HasPlayer)
        {
            BetterFusionConfig.Instance.EnableGhostSpectator = false;
            BetterFusionConfig.Save();
            return;
        }

        _ghostActive = active;
        BetterFusionConfig.Instance.EnableGhostSpectator = active;
        BetterFusionConfig.Save();

        try
        {
            if (active)
            {
                EnableGhostPhysics();
                PhysicalFingersSuite.SetGlobalCollisions(false);
            }
            else
            {
                RestoreRigPhysics();
                PhysicalFingersSuite.SetGlobalCollisions(true);
            }

            Notifier.Send(new Notification
            {
                Title = active ? "Spectator Ghost: ON" : "Spectator Ghost: OFF",
                Message = active ? "Noclip flight active (Left stick move, Right stick up/down)." : "Normal physics and holsters restored.",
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

    private static void EnableGhostPhysics()
    {
        SavedColliders.Clear();
        SavedRigidbodies.Clear();

        var rig = RigData.Refs.RigManager;
        if (rig == null || rig.physicsRig == null)
        {
            return;
        }

        var physRig = rig.physicsRig;

        if (physRig.selfRbs != null)
        {
            foreach (var rb in physRig.selfRbs)
            {
                if (rb == null)
                {
                    continue;
                }

                SavedRigidbodies.Add((rb, rb.useGravity));
                rb.useGravity = false;
                rb.velocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
        }

        var colliders = physRig.GetComponentsInChildren<Collider>(true);
        foreach (var col in colliders)
        {
            if (IsExcludedCollider(col, physRig.transform))
            {
                continue;
            }

            SavedColliders.Add((col, col.isTrigger));
            col.isTrigger = true;
        }
    }

    private static void RestoreRigPhysics()
    {
        foreach (var (col, wasTrigger) in SavedColliders)
        {
            if (col != null)
            {
                col.isTrigger = wasTrigger;
            }
        }
        SavedColliders.Clear();

        foreach (var (rb, wasGravity) in SavedRigidbodies)
        {
            if (rb != null)
            {
                rb.useGravity = wasGravity;
                rb.velocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
        }
        SavedRigidbodies.Clear();
    }

    private static bool IsExcludedCollider(Collider col, Transform physicsRigRoot)
    {
        if (col == null)
        {
            return true;
        }

        // Never touch triggers (holsters, hand receivers, sockets, grips, UI colliders)
        if (col.isTrigger)
        {
            return true;
        }

        // Preserve hands, grips, inventory slots/holsters, and held/mounted equipment
        Transform? current = col.transform;
        while (current != null)
        {
            if (current.GetComponent<Hand>() != null ||
                current.GetComponent<Grip>() != null ||
                current.GetComponent<InventorySlotReceiver>() != null ||
                current.GetComponent<InventoryAmmoReceiver>() != null)
            {
                return true;
            }

            string name = current.name;
            if (name.Contains("Hand", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Grip", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Slot", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Holster", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Inventory", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Socket", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Ammo", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Mag", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Weapon", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (current == physicsRigRoot)
            {
                break;
            }

            current = current.parent;
        }

        return false;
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

            // Hold rigidbodies weightless without setting isKinematic (prevents locking Marrow joints)
            if (rig.physicsRig.selfRbs != null)
            {
                foreach (var rb in rig.physicsRig.selfRbs)
                {
                    if (rb != null)
                    {
                        rb.useGravity = false;
                        rb.velocity = Vector3.zero;
                        rb.angularVelocity = Vector3.zero;
                    }
                }
            }

            var controllerRig = rig.ControllerRig != null ? rig.ControllerRig.TryCast<OpenControllerRig>() : null;
            if (controllerRig == null)
            {
                return;
            }

            var moveAxis = controllerRig.GetPrimaryAxis();
            var secondaryAxis = controllerRig.rightController != null
                ? controllerRig.rightController._thumbstickAxis
                : Vector2.zero;

            Vector2 horizontalInput = moveAxis.sqrMagnitude > 0.02f ? moveAxis : Vector2.zero;
            float verticalInput = Mathf.Abs(secondaryAxis.y) > 0.15f ? secondaryAxis.y : 0f;

            if (horizontalInput.sqrMagnitude <= 0.001f && Mathf.Abs(verticalInput) <= 0.01f)
            {
                return;
            }

            Transform? headTransform = controllerRig.m_head != null ? controllerRig.m_head : RigData.Refs.Head;
            Quaternion lookRot = headTransform != null ? headTransform.rotation : Quaternion.identity;

            Vector3 flyDir = lookRot * new Vector3(horizontalInput.x, 0f, horizontalInput.y);
            flyDir.y += verticalInput;

            float dt = Time.unscaledDeltaTime;
            if (dt <= 0f || dt > 0.1f)
            {
                dt = 0.016f;
            }

            const float flySpeedMetersPerSec = 7.5f;
            Vector3 offset = flyDir * (flySpeedMetersPerSec * dt);

            // Teleport the full Marrow rig hierarchy atomically so ControllerRig/RemapRig stay synchronized
            rig.TeleportWithOffset(offset, Vector3.zero);
        }
        catch
        {
            // Suppress frame loop tick errors
        }
    }
}
