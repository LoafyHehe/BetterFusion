using System;
using System.Collections.Generic;
using UnityEngine;

using Il2CppSLZ.Marrow;

using LabFusion.Entities;
using LabFusion.Extensions;
using LabFusion.Marrow.Extenders;
using LabFusion.Marrow.Rig;
using LabFusion.Network;
using LabFusion.Player;
using LabFusion.Scene;
using LabFusion.Utilities;

using BetterFusion.Core;

namespace BetterFusion.Gameplay
{
    /// <summary>
    /// Adds dynamic, synchronized leg grips to all player physics rigs (local and puppet) in BONELAB multiplayer.
    /// Allows players to grab, lift, drag, and swing other players by their legs with full physics interaction.
    /// </summary>
    public static class PlayerLegGripSuite
    {
        private static readonly Dictionary<RigManager, List<GenericGrip>> _rigLegGrips = new();
        private static readonly Dictionary<RigManager, int> _rigLegGrabCounts = new();
        private static bool _initialized = false;

        public static void Initialize()
        {
            if (_initialized)
                return;

            _initialized = true;

            RigAdditions.OnApplyRigAdditions += OnApplyRigAdditions;
            RigAdditions.OnRemoveRigAdditions += OnRemoveRigAdditions;

            BetterFusionLogger.Info("PlayerLegGripSuite initialized with full networked leg physics.");
        }

        private static void OnApplyRigAdditions(RigManager rigManager)
        {
            if (rigManager == null || rigManager.physicsRig == null)
                return;

            if (!BetterFusionConfig.Instance.EnableGrabbableLegs)
                return;

            if (_rigLegGrips.ContainsKey(rigManager))
                return;

            var physRig = rigManager.physicsRig;
            var legRoots = new List<Transform>();

            if (physRig.legLf != null)
                legRoots.Add(physRig.legLf.transform);
            if (physRig.legRt != null)
                legRoots.Add(physRig.legRt.transform);
            if (physRig.feet != null)
                legRoots.Add(physRig.feet.transform);
            if (physRig.knee != null)
                legRoots.Add(physRig.knee.transform);

            PersistentAssetCreator.HookOnSoftGrabLoaded((handPose) =>
            {
                AttachGripsToRig(rigManager, legRoots, handPose);
            });
        }

        private static void AttachGripsToRig(RigManager rigManager, List<Transform> legRoots, HandPose handPose)
        {
            if (rigManager == null || rigManager.physicsRig == null)
                return;

            if (_rigLegGrips.ContainsKey(rigManager))
                return;

            var createdGrips = new List<GenericGrip>();

            foreach (var root in legRoots)
            {
                if (root == null)
                    continue;

                var colliders = root.GetComponentsInChildren<Collider>(true);
                foreach (var col in colliders)
                {
                    if (col == null || col.isTrigger)
                        continue;

                    // Skip if collider already has a grip
                    if (col.GetComponent<Grip>() != null)
                        continue;

                    var rb = col.attachedRigidbody;
                    if (rb == null)
                        continue;

                    var genericGrip = col.gameObject.AddComponent<GenericGrip>();
                    genericGrip.isThrowable = true;
                    genericGrip.ignoreGripTargetOnAttach = false;
                    genericGrip.additionalGripColliders = new Collider[0];
                    genericGrip.handleAmplifyCurve = AnimationCurve.Linear(0f, 1f, 0f, 1f);
                    genericGrip.gripOptions = InteractionOptions.MultipleHands;
                    genericGrip.priority = 1.3f;
                    genericGrip.handPose = handPose ?? rigManager.worldGripHandPose;
                    genericGrip.minBreakForce = float.PositiveInfinity;
                    genericGrip.maxBreakForce = float.PositiveInfinity;
                    genericGrip.defaultGripDistance = float.PositiveInfinity;
                    genericGrip.radius = 0.22f;

                    // Hook attach / detach callbacks
                    genericGrip.attachedHandDelegate += (Grip.HandDelegate)((hand) => OnLegGripAttached(rigManager, hand, genericGrip));
                    genericGrip.detachedHandDelegate += (Grip.HandDelegate)((hand) => OnLegGripDetached(rigManager, hand, genericGrip));

                    createdGrips.Add(genericGrip);

                    // If network entity is already active, register into GripExtender cache
                    if (NetworkPlayerManager.TryGetPlayer(rigManager, out var player) && player.NetworkEntity != null)
                    {
                        GripExtender.Cache.Add(genericGrip, player.NetworkEntity);
                    }
                }
            }

            if (createdGrips.Count > 0)
            {
                _rigLegGrips[rigManager] = createdGrips;
            }
        }

        private static void OnLegGripAttached(RigManager targetRig, Hand hand, GenericGrip grip)
        {
            if (targetRig == null || hand == null)
                return;

            if (!_rigLegGrabCounts.TryGetValue(targetRig, out int count))
                count = 0;
            count++;
            _rigLegGrabCounts[targetRig] = count;

            if (BetterFusionConfig.Instance.EnablePhysicalLegInteractions)
            {
                var physRig = targetRig.physicsRig;
                if (physRig != null)
                {
                    physRig.PhysicalLegs();

                    // If local player was grabbed, broadcast physical leg state across the server
                    if (targetRig.IsLocalPlayer() && NetworkSceneManager.IsLevelNetworked)
                    {
                        var data = PhysicsRigStateData.Create(PhysicsRigStateType.PHYSICAL_LEGS, true);
                        MessageRelay.RelayNative(data, NativeMessageTag.PhysicsRigState, CommonMessageRoutes.ReliableToOtherClients);
                    }
                }
            }
        }

        private static void OnLegGripDetached(RigManager targetRig, Hand hand, GenericGrip grip)
        {
            if (targetRig == null)
                return;

            if (!_rigLegGrabCounts.TryGetValue(targetRig, out int count))
                count = 1;
            count = Mathf.Max(0, count - 1);
            _rigLegGrabCounts[targetRig] = count;

            if (count == 0 && BetterFusionConfig.Instance.EnablePhysicalLegInteractions)
            {
                var physRig = targetRig.physicsRig;
                if (physRig != null)
                {
                    physRig.KinematicLegs();

                    // If local player, broadcast kinematic leg restoration
                    if (targetRig.IsLocalPlayer() && NetworkSceneManager.IsLevelNetworked)
                    {
                        var data = PhysicsRigStateData.Create(PhysicsRigStateType.PHYSICAL_LEGS, false);
                        MessageRelay.RelayNative(data, NativeMessageTag.PhysicsRigState, CommonMessageRoutes.ReliableToOtherClients);
                    }
                }
            }
        }

        private static void OnRemoveRigAdditions(RigManager rigManager)
        {
            if (rigManager == null)
                return;

            _rigLegGrabCounts.Remove(rigManager);

            if (_rigLegGrips.TryGetValue(rigManager, out var grips))
            {
                foreach (var grip in grips)
                {
                    if (grip != null)
                    {
                        GripExtender.Cache.Remove(grip);
                        GameObject.Destroy(grip);
                    }
                }
                _rigLegGrips.Remove(rigManager);
            }
        }
    }
}
