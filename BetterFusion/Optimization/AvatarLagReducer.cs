using BetterFusion.Core;
using HarmonyLib;
using Il2CppSLZ.VRMK;
using LabFusion.Entities;
using LabFusion.Network;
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
        var particles = avatarGo.GetComponentsInChildren<ParticleSystem>(true);
        if (particles.Length > 0)
        {
            foreach (var ps in particles)
            {
                if (ps != null && ps.emission.enabled)
                {
                    var emission = ps.emission;
                    emission.enabled = false;
                }
            }
        }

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
            var cloths = avatarGo.GetComponentsInChildren<Cloth>(true);
            foreach (var cloth in cloths)
            {
                if (cloth != null && cloth.enabled)
                {
                    cloth.enabled = false;
                }
            }
        }
    }
}
