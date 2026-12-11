using System;
using System.Collections.Generic;
using System.Linq;
using BetterFusion.Core;
using HarmonyLib;
using Il2CppSLZ.Marrow;
using Il2CppSLZ.Marrow.Interaction;
using Il2CppSLZ.Marrow.Pool;
using Il2CppSLZ.Marrow.Warehouse;
using LabFusion.Data;
using LabFusion.Entities;
using LabFusion.Marrow.Extenders;
using LabFusion.Network;
using LabFusion.Scene;
using LabFusion.UI.Popups;
using LabFusion.Utilities;
using UnityEngine;

namespace BetterFusion.Optimization;

public static class StoryModeOptimizer
{
    private static bool _installed;
    private static float _lagReducerTimer = 0f;
    private const float LagReductionIntervalSeconds = 1.5f;

    // Known Stress Level Zero BONELAB Campaign level barcodes
    private static readonly HashSet<string> CampaignBarcodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "c2534c5a-4197-4879-8cd3-4a695363656e", // 01 - Descent
        "c2534c5a-6b79-40ec-8e98-e58c5363656e", // 02 - BONELAB Hub
        "c2534c5a-56a6-40ab-a8ce-23074c657665", // 03 - Long Run
        "c2534c5a-54df-470b-baaf-741f4c657665", // 04 - Mine Dive
        "c2534c5a-7601-4443-bdfe-7f235363656e", // 05 - Big Anomaly
        "SLZ.BONELAB.Content.Level.LevelStreetPunch", // 06 - Street Puncher
        "SLZ.BONELAB.Content.Level.SprintBridge04", // 07 - Sprint Bridge
        "SLZ.BONELAB.Content.Level.SceneMagmaGate", // 08 - Magma Gate
        "SLZ.BONELAB.Content.Level.MoonBase", // 09 - MoonBase
        "SLZ.BONELAB.Content.Level.LevelKartRace", // 10 - Monogon Motorway
        "c2534c5a-c056-4883-ac79-e051426f6964", // 11 - Pillar Climb
        "SLZ.BONELAB.Content.Level.LevelBigAnomalyB", // 12 - Big Anomaly B
        "c2534c5a-db71-49cf-b694-24584c657665", // 13 - Ascent
        "SLZ.BONELAB.Content.Level.LevelOutro", // 14 - Home
        "fa534c5a868247138f50c62e424c4144.Level.VoidG114", // Void G114
    };

    public static void Install(HarmonyLib.Harmony harmony)
    {
        if (_installed)
        {
            return;
        }

        _installed = true;

        try
        {
            var despawnAllMethod = AccessTools.Method(typeof(PooleeUtilities), nameof(PooleeUtilities.DespawnAll));
            if (despawnAllMethod != null)
            {
                harmony.Patch(despawnAllMethod, prefix: new HarmonyMethod(typeof(StoryModeOptimizer), nameof(DespawnAllPrefix)));
            }

            BetterFusionLogger.Info("StoryModeOptimizer installed (Story Safe Despawn & Campaign Lag Reducer).");
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Error("Failed installing StoryModeOptimizer", ex);
        }
    }

    public static bool IsStoryOrCampaignLevel()
    {
        string currentBarcode = FusionSceneManager.Barcode;
        if (!string.IsNullOrEmpty(currentBarcode) && CampaignBarcodes.Contains(currentBarcode))
        {
            return true;
        }

        var level = FusionSceneManager.Level;
        if (level == null)
        {
            return false;
        }

        string title = level.Title ?? string.Empty;
        if (title.Contains("Descent", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("Long Run", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("Mine Dive", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("Big Anomaly", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("Street Puncher", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("Sprint Bridge", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("Magma Gate", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("Moon Base", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("Monogon Motorway", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("Pillar Climb", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("Ascent", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("Home", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("Campaign", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("Story", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Intercepts PooleeUtilities.DespawnAll() to prevent breaking Story/Campaign maps.
    /// When in Story Mode (or when safe despawn is enabled), only props spawned by players
    /// (via Spawn Gun or menu) are despawned. Level-loaded NPCs, enemies, keys, and story props are protected.
    /// </summary>
    public static bool DespawnAllPrefix()
    {
        if (!NetworkInfo.IsHost)
        {
            return false;
        }

        bool inStory = IsStoryOrCampaignLevel();
        bool enforceSafe = BetterFusionConfig.Instance.StoryModeSafeDespawn || inStory;

        if (!enforceSafe)
        {
            // Allow default unrestricted despawn in sandbox when safe mode is toggled off
            return true;
        }

        int despawnedCount = 0;
        int protectedCount = 0;

        try
        {
            var entities = NetworkEntityManager.IDManager.RegisteredEntities.EntityIDLookup.Values.ToArray();
            foreach (var networkEntity in entities)
            {
                if (networkEntity == null || networkEntity.IsDestroyed)
                {
                    continue;
                }

                var prop = networkEntity.GetExtender<NetworkProp>();
                if (prop == null)
                {
                    continue;
                }

                var poolee = networkEntity.GetExtender<PooleeExtender>();
                if (poolee == null || poolee.Component == null)
                {
                    continue;
                }

                // Never despawn players or avatars
                if (networkEntity.GetExtender<NetworkPlayer>() != null)
                {
                    continue;
                }

                // Never despawn circuit fixtures/sockets
                if (networkEntity.GetExtender<CircuitSocketExtender>() != null)
                {
                    continue;
                }

                // In Story Mode: ONLY despawn items with Source == EntitySource.Player (Spawn Gun / Spawn Menu)
                // NEVER despawn Scene props (CrateSpawner, campaign enemies, keys, doors, NPCs)
                if (networkEntity.Source == EntitySource.Scene || networkEntity.Source == EntitySource.None)
                {
                    protectedCount++;
                    continue;
                }

                // Check if this entity has a PuppetMaster (NPC) that originated from the scene
                if (networkEntity.GetExtender<PuppetMasterExtender>() != null && networkEntity.Source != EntitySource.Player)
                {
                    protectedCount++;
                    continue;
                }

                // Player-spawned item: safe to despawn
                poolee.Component.Despawn();
                despawnedCount++;
            }

            string modeLabel = inStory ? "Story Mode" : "Safe Mode";
            Notifier.Send(new Notification
            {
                Title = $"{modeLabel} Cleanup",
                Message = $"Despawned {despawnedCount} spawn-gun prop{(despawnedCount == 1 ? "" : "s")}. Protected {protectedCount} level/story entities.",
                ShowPopup = true,
                SaveToMenu = false,
                PopupLength = 3.5f,
                Type = NotificationType.INFORMATION
            });

            BetterFusionLogger.Info($"[StoryModeOptimizer] Despawn All executed: {despawnedCount} spawned props cleaned, {protectedCount} story entities protected.");
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Error("Error during safe story mode DespawnAll", ex);
        }

        // Return false to skip the original un-safe PooleeUtilities.DespawnAll() loop
        return false;
    }

    /// <summary>
    /// Explicitly triggers a safe despawn of player spawn-gun props while safeguarding story entities.
    /// </summary>
    public static void ExecuteSafeDespawnNow()
    {
        DespawnAllPrefix();
    }

    /// <summary>
    /// Periodic tick to reduce multiplayer lag during campaign scenes by putting distant idle scene props
    /// and unheld physics bodies to sleep so they don't consume CPU in SPD force calculation loops.
    /// </summary>
    public static void Tick()
    {
        if (!BetterFusionConfig.Instance.EnableStoryModeLagReducer || !NetworkSceneManager.IsLevelNetworked)
        {
            return;
        }

        _lagReducerTimer += Time.unscaledDeltaTime;
        if (_lagReducerTimer < LagReductionIntervalSeconds)
        {
            return;
        }

        _lagReducerTimer = 0f;

        bool inStory = IsStoryOrCampaignLevel();
        if (!inStory)
        {
            return;
        }

        try
        {
            ThrottleDistantSceneProps();
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"[StoryModeOptimizer] Lag reducer tick warning: {ex.Message}");
        }
    }

    private static void ThrottleDistantSceneProps()
    {
        if (!RigData.HasPlayer)
        {
            return;
        }

        var localHeadPos = RigData.Refs.Head.position;
        var playerPositions = new List<Vector3> { localHeadPos };

        foreach (var player in NetworkPlayer.Players)
        {
            if (player != null && player.HasRig && player.RigRefs?.Head != null)
            {
                playerPositions.Add(player.RigRefs.Head.position);
            }
        }

        const float hibernateDistanceSqr = 30f * 30f; // 30 meters
        const float wakeDistanceSqr = 18f * 18f; // 18 meters
        const float minSleepVelocitySqr = 0.08f; // nearly stationary

        var entities = NetworkEntityManager.IDManager.RegisteredEntities.EntityIDLookup.Values;
        foreach (var networkEntity in entities)
        {
            if (networkEntity == null || networkEntity.IsDestroyed)
            {
                continue;
            }

            // Only throttle scene-placed props, not player avatars or player dev tools
            if (networkEntity.Source != EntitySource.Scene)
            {
                continue;
            }

            var prop = networkEntity.GetExtender<NetworkProp>();
            if (prop == null || prop.MarrowEntity == null || prop.MarrowEntity.IsDestroyed)
            {
                continue;
            }

            // Never freeze objects currently held by players
            var gripExtender = networkEntity.GetExtender<GripExtender>();
            if (gripExtender != null && gripExtender.CheckHeld())
            {
                if (prop.IsFrozen)
                {
                    prop.Unfreeze();
                }
                continue;
            }

            Vector3 propPos = prop.MarrowEntity.transform.position;
            float closestDistSqr = float.MaxValue;
            for (int i = 0; i < playerPositions.Count; i++)
            {
                float dSqr = (propPos - playerPositions[i]).sqrMagnitude;
                if (dSqr < closestDistSqr)
                {
                    closestDistSqr = dSqr;
                }
            }

            // If distant from all players
            if (closestDistSqr > hibernateDistanceSqr)
            {
                if (!prop.IsFrozen && !prop.IsSleeping)
                {
                    // Check if almost stationary before freezing
                    bool isMoving = false;
                    var marrowEntity = prop.MarrowEntity;
                    if (marrowEntity != null && marrowEntity.Bodies != null)
                    {
                        foreach (var body in marrowEntity.Bodies)
                        {
                            if (body != null && body.HasRigidbody && !body._rigidbody.isKinematic)
                            {
                                if (body._rigidbody.velocity.sqrMagnitude > minSleepVelocitySqr)
                                {
                                    isMoving = true;
                                    break;
                                }
                            }
                        }
                    }

                    if (!isMoving)
                    {
                        prop.Freeze();
                    }
                }
            }
            // If any player comes close, wake it up smoothly
            else if (closestDistSqr < wakeDistanceSqr)
            {
                if (prop.IsFrozen)
                {
                    prop.Unfreeze();
                }
            }
        }
    }
}
