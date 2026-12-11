using System;
using System.Reflection;
using BetterFusion.Core;
using Il2CppSLZ.Marrow;
using Il2CppSLZ.Marrow.Pool;
using LabFusion.Data;
using LabFusion.Entities;
using LabFusion.Network;
using LabFusion.Preferences.Server;
using LabFusion.UI.Popups;
using LabFusion.Utilities;
using UnityEngine;

namespace BetterFusion.Security;

public static class HostControlSuite
{
    private static bool _propsFrozen;

    public static bool PropsFrozen => _propsFrozen;

    public static void ToggleFreezeAllProps()
    {
        if (!NetworkInfo.IsHost && NetworkInfo.HasServer)
        {
            SendAlert("Host Only", "Only the server host can freeze scene props.");
            return;
        }

        _propsFrozen = !_propsFrozen;
        ApplyPhysicsFreezeState(_propsFrozen);

        SendAlert(_propsFrozen ? "Physics Frozen" : "Physics Unfrozen",
            _propsFrozen ? "Host locked all world props in place." : "Host resumed normal world physics.");
    }

    public static void PurgeUnheldProps()
    {
        if (!NetworkInfo.IsHost && NetworkInfo.HasServer)
        {
            SendAlert("Host Only", "Only the server host can purge spawned props.");
            return;
        }

        try
        {
            PooleeUtilities.DespawnAll();
            SendAlert("Props Purged", "Cleaned up loose spawned objects.");
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Failed to purge props: {ex.Message}");
        }
    }

    public static void ToggleDevToolsGuestBlacklist()
    {
        if (!NetworkInfo.IsHost && NetworkInfo.HasServer)
        {
            return;
        }

        bool active = !BetterFusionConfig.Instance.BlacklistDevToolsForGuests;
        BetterFusionConfig.Instance.BlacklistDevToolsForGuests = active;
        BetterFusionConfig.Save();

        // Enforce in server settings
        TrySetPermission(SavedServerSettings.DevTools, active);
        TrySetPermission(SavedServerSettings.Constrainer, active);

        SendAlert(active ? "Dev Tools Restricted" : "Dev Tools Allowed",
            active ? "Constrainers and Dev Tools are locked to Host only." : "Dev Tools permissions restored.");
    }

    private static void TrySetPermission(object? settingObj, bool hostOnly)
    {
        if (settingObj == null)
        {
            return;
        }

        try
        {
            var valueProp = settingObj.GetType().GetProperty("Value", BindingFlags.Instance | BindingFlags.Public);
            if (valueProp == null || !valueProp.CanWrite)
            {
                return;
            }

            var enumType = valueProp.PropertyType;
            if (!enumType.IsEnum)
            {
                return;
            }

            string desiredName = hostOnly ? "HOST" : "DEFAULT";
            if (!Enum.IsDefined(enumType, desiredName))
            {
                desiredName = hostOnly ? "Host" : "Default";
            }

            if (Enum.IsDefined(enumType, desiredName))
            {
                valueProp.SetValue(settingObj, Enum.Parse(enumType, desiredName));
            }
        }
        catch
        {
            // Ignore permission setting update error
        }
    }

    private static void ApplyPhysicsFreezeState(bool freeze)
    {
        try
        {
            var rbs = UnityEngine.Object.FindObjectsOfType<Rigidbody>();
            foreach (var rb in rbs)
            {
                if (rb == null)
                {
                    continue;
                }

                // Never freeze player rigs or avatar limbs
                if (rb.transform.root.GetComponent<RigManager>() != null)
                {
                    continue;
                }

                rb.isKinematic = freeze;
                if (freeze)
                {
                    rb.velocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
            }
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Error applying physics freeze: {ex.Message}");
        }
    }

    private static void SendAlert(string title, string message)
    {
        Notifier.Send(new Notification
        {
            Title = title,
            Message = message,
            ShowPopup = true,
            SaveToMenu = false,
            PopupLength = 3.5f,
            Type = NotificationType.WARNING
        });
    }
}
