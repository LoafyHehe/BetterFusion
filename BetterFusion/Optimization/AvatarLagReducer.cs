using System;
using System.Reflection;
using BetterFusion.Core;
using HarmonyLib;
using Il2CppSLZ.VRMK;
using LabFusion.Entities;
using LabFusion.Network;
using LabFusion.Utilities;
using UnityEngine;

namespace BetterFusion.Optimization;

public static class AvatarLagReducer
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
            var onAvatarSwapped = AccessTools.Method(typeof(NetworkPlayer), "OnAvatarSwapped");
            if (onAvatarSwapped != null)
            {
                harmony.Patch(onAvatarSwapped, postfix: new HarmonyMethod(typeof(AvatarLagReducer), nameof(OnAvatarSwappedPostfix)));
            }

            BetterFusionLogger.Info("AvatarLagReducer hooks installed.");
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"AvatarLagReducer install error: {ex.Message}");
        }
    }

    private static void OnAvatarSwappedPostfix(NetworkPlayer __instance)
    {
        if (!BetterFusionConfig.Instance.EnableAvatarLagReducer || __instance == null || !__instance.HasRig)
        {
            return;
        }

        try
        {
            OptimizeRemoteAvatar(__instance);
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Error optimizing remote avatar: {ex.Message}");
        }
    }

    public static void OptimizeRemoteAvatar(NetworkPlayer player)
    {
        var rigManager = player.RigRefs?.RigManager;
        if (rigManager == null)
        {
            return;
        }

        var avatarGo = rigManager._avatar != null ? rigManager._avatar.gameObject : rigManager.gameObject;
        if (avatarGo == null)
        {
            return;
        }

        // 1. Cull particle systems on remote players (major source of Quest frame drops)
        DisableComponentsByTypeName(avatarGo, "ParticleSystem", "emission", "enabled", false);

        // 2. Budget SkinnedMeshRenderers
        int maxMeshes = BetterFusionConfig.Instance.MaxAvatarSkinnedMeshes;
        var renderers = avatarGo.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        if (renderers.Length > maxMeshes)
        {
            int culled = 0;
            for (int i = maxMeshes; i < renderers.Length; i++)
            {
                if (renderers[i] != null && renderers[i].enabled)
                {
                    // Disable excessive secondary cloth/accessory meshes
                    renderers[i].enabled = false;
                    culled++;
                }
            }

            if (culled > 0)
            {
                BetterFusionLogger.Info($"[AvatarLagReducer] Culled {culled} heavy secondary mesh layers on remote avatar.");
            }
        }

        // 3. Disable excessive dynamic spring physics/cloth on Quest
        if (PlatformHelper.IsAndroid || BetterFusionConfig.Instance.StripExcessiveClothAndSpringsOnQuest)
        {
            DisableComponentsByTypeName(avatarGo, "Cloth", null, "enabled", false);
        }
    }

    private static void DisableComponentsByTypeName(GameObject root, string typeName, string? subMember, string targetMember, object value)
    {
        try
        {
            var components = root.GetComponentsInChildren<Component>(true);
            foreach (var comp in components)
            {
                if (comp == null || !string.Equals(comp.GetType().Name, typeName, StringComparison.Ordinal))
                {
                    continue;
                }

                object? targetObj = comp;
                if (!string.IsNullOrEmpty(subMember))
                {
                    var subProp = comp.GetType().GetProperty(subMember, BindingFlags.Instance | BindingFlags.Public);
                    targetObj = subProp?.GetValue(comp);
                }

                if (targetObj == null)
                {
                    continue;
                }

                var prop = targetObj.GetType().GetProperty(targetMember, BindingFlags.Instance | BindingFlags.Public);
                if (prop != null && prop.CanWrite)
                {
                    prop.SetValue(targetObj, value);
                }
            }
        }
        catch
        {
            // Ignore optional module component failure
        }
    }
}
