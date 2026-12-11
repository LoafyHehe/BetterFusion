using System;
using System.Collections.Generic;
using BetterFusion.Core;
using HarmonyLib;
using Il2CppInterop.Runtime.Attributes;
using Il2CppSLZ.Marrow;
using Il2CppSLZ.Marrow.Interaction;
using Il2CppSLZ.VRMK;
using LabFusion.Data;
using LabFusion.Entities;
using LabFusion.Marrow.Rig;
using LabFusion.Utilities;
using MelonLoader;
using UnityEngine;
using Avatar = Il2CppSLZ.VRMK.Avatar;

namespace BetterFusion.Gameplay;

public class FingerBitsAndBobs
{
    public bool inRangeOfPlayer = true;
    public Avatar lastSetAvatar;
    public PhysicalFingersController leftHandFingers;
    public PhysicalFingersController rightHandFingers;
    public RigManager rigManager;
}

[RegisterTypeInIl2Cpp]
public class PhysicalFinger : MonoBehaviour
{
    public PhysicalFinger(IntPtr intPtr) : base(intPtr) { }

    public const float RealisticSectionMass = 0.02f; // Realistic 20g phalanx mass

    private PhysicalFingersController _controller;

    public Rigidbody handBodyReference;
    public bool isThumb;

    public Transform proximalTarget;
    public Rigidbody proximalBody;
    public CapsuleCollider proximalCol;
    public ConfigurableJoint proximalJoint;
    public Transform proximalArtOffset;

    public Transform intermediateTarget;
    public Rigidbody intermediateBody;
    public CapsuleCollider intermediateCol;
    public ConfigurableJoint intermediateJoint;
    public Transform intermediateArtOffset;

    public Transform distalTarget;
    public Rigidbody distalBody;
    public CapsuleCollider distalCol;
    public ConfigurableJoint distalJoint;
    public Transform distalArtOffset;

    public PhysicalFingersController controllerReference
    {
        get
        {
            if (_controller == null)
            {
                _controller = GetComponentInParent<PhysicalFingersController>();
            }
            return _controller;
        }
    }

    private Quaternion HandChildOffsetRotation
    {
        get
        {
            return controllerReference.handedness == Handedness.LEFT
                ? Quaternion.Euler(270f, 90f, 0f)
                : Quaternion.Euler(90f, 270f, 0f);
        }
    }

    public static PhysicalFinger CreateFinger(PhysHand handBody, Transform proxTarget, Transform intTarget, Transform distTarget, string name, Transform parent, bool thumb)
    {
        GameObject fingerGo = new(name);
        PhysicalFinger physicalFinger = fingerGo.AddComponent<PhysicalFinger>();
        fingerGo.transform.SetParent(parent);

        physicalFinger.isThumb = thumb;
        physicalFinger.proximalTarget = proxTarget;
        physicalFinger.intermediateTarget = intTarget;
        physicalFinger.distalTarget = distTarget;
        physicalFinger.handBodyReference = handBody.rbHand;

        Rigidbody rbHand = handBody.rbHand;
        Vector3 proxToInt = intTarget.localPosition;
        float proxLength = proxToInt.magnitude;
        Vector3 intToDist = distTarget.localPosition;
        float intLength = intToDist.magnitude;

        // 1. Proximal Bone (Knuckle)
        var (proxGo, proxRb, proxCol, proxJoint, proxArt) = CreateFingerBone(
            "Proximal",
            rbHand,
            proxTarget,
            proxLength,
            0.009f,
            intTarget.localPosition * 0.5f,
            handBody,
            handBody.rbHand.rotation * physicalFinger.HandChildOffsetRotation);

        physicalFinger.proximalBody = proxRb;
        physicalFinger.proximalCol = proxCol;
        physicalFinger.proximalJoint = proxJoint;
        physicalFinger.proximalArtOffset = proxArt;

        proxJoint.axis = Vector3.right;

        // Anatomically realistic knuckle limits to prevent backwards hyperextension
        proxJoint.angularXMotion = ConfigurableJointMotion.Limited;
        proxJoint.angularYMotion = ConfigurableJointMotion.Limited;
        proxJoint.angularZMotion = ConfigurableJointMotion.Limited;

        SoftJointLimit proxHighX = default;
        proxHighX.limit = thumb ? 45f : 85f;
        proxHighX.bounciness = 0f;
        proxJoint.highAngularXLimit = proxHighX;

        SoftJointLimit proxLowX = default;
        // Strict stop at 0 to -4 degrees max: Knuckles CANNOT bend backwards
        proxLowX.limit = thumb ? -8f : 0f;
        proxLowX.bounciness = 0f;
        proxJoint.lowAngularXLimit = proxLowX;

        SoftJointLimit proxY = default;
        proxY.limit = thumb ? 35f : 10f;
        proxJoint.angularYLimit = proxY;

        SoftJointLimit proxZ = default;
        proxZ.limit = thumb ? 25f : 6f;
        proxJoint.angularZLimit = proxZ;

        JointDrive proxDrive = default;
        proxDrive.positionSpring = thumb ? 550f : 450f;
        proxDrive.positionDamper = 30f;
        proxDrive.maximumForce = float.PositiveInfinity;
        proxJoint.slerpDrive = proxDrive;

        // 2. Intermediate Bone (PIP)
        var (intGo, intRb, intCol, intJoint, intArt) = CreateFingerBone(
            "Intermediate",
            proxRb,
            intTarget,
            intLength,
            0.0085f,
            distTarget.localPosition * 0.5f,
            handBody,
            handBody.rbHand.rotation * physicalFinger.HandChildOffsetRotation);

        physicalFinger.intermediateBody = intRb;
        physicalFinger.intermediateCol = intCol;
        physicalFinger.intermediateJoint = intJoint;
        physicalFinger.intermediateArtOffset = intArt;

        intJoint.axis = Vector3.right;
        intJoint.angularXMotion = ConfigurableJointMotion.Limited;
        intJoint.angularYMotion = ConfigurableJointMotion.Locked;
        intJoint.angularZMotion = ConfigurableJointMotion.Locked;

        SoftJointLimit intHighX = default;
        intHighX.limit = thumb ? 75f : 85f;
        intJoint.highAngularXLimit = intHighX;

        SoftJointLimit intLowX = default;
        intLowX.limit = 0f; // Pure natural flexion only: ZERO backward hyperextension
        intJoint.lowAngularXLimit = intLowX;

        JointDrive intDrive = default;
        intDrive.positionSpring = 420f;
        intDrive.positionDamper = 25f;
        intDrive.maximumForce = float.PositiveInfinity;
        intJoint.slerpDrive = intDrive;

        // 3. Distal Bone (DIP / Fingertip)
        var (distGo, distRb, distCol, distJoint, distArt) = CreateFingerBone(
            "Distal",
            intRb,
            distTarget,
            intLength * 0.85f,
            0.008f,
            distTarget.localPosition * 0.5f,
            handBody,
            handBody.rbHand.rotation * physicalFinger.HandChildOffsetRotation);

        physicalFinger.distalBody = distRb;
        physicalFinger.distalCol = distCol;
        physicalFinger.distalJoint = distJoint;
        physicalFinger.distalArtOffset = distArt;

        distJoint.axis = Vector3.right;
        distJoint.angularXMotion = ConfigurableJointMotion.Limited;
        distJoint.angularYMotion = ConfigurableJointMotion.Locked;
        distJoint.angularZMotion = ConfigurableJointMotion.Locked;

        SoftJointLimit distHighX = default;
        distHighX.limit = thumb ? 70f : 80f;
        distJoint.highAngularXLimit = distHighX;

        SoftJointLimit distLowX = default;
        distLowX.limit = 0f; // Strict 0 degree extension stop: fingertips NEVER fold backwards
        distJoint.lowAngularXLimit = distLowX;

        JointDrive distDrive = default;
        distDrive.positionSpring = 380f;
        distDrive.positionDamper = 22f;
        distDrive.maximumForce = float.PositiveInfinity;
        distJoint.slerpDrive = distDrive;

        // Ignore collisions between adjacent phalanges on the same finger
        Physics.IgnoreCollision(proxCol, intCol, true);
        Physics.IgnoreCollision(intCol, distCol, true);
        Physics.IgnoreCollision(proxCol, distCol, true);

        physicalFinger.UpdateFingerAnchors();
        return physicalFinger;

        (GameObject, Rigidbody, CapsuleCollider, ConfigurableJoint, Transform) CreateFingerBone(
            string extraName,
            Rigidbody connectedBody,
            Transform targetTransform,
            float boneLength,
            float boneRadius,
            Vector3 boneColliderCenter,
            PhysHand hand,
            Quaternion overrideQ)
        {
            GameObject boneGo = new($"{name} {extraName}");
            boneGo.transform.SetParent(parent);
            boneGo.transform.position = targetTransform.position;
            boneGo.transform.rotation = overrideQ;
            boneGo.layer = 8; // Player/Physics layer

            Rigidbody rb = boneGo.AddComponent<Rigidbody>();
            rb.mass = RealisticSectionMass;
            rb.drag = 0.5f;
            rb.angularDrag = 1.0f;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            CapsuleCollider col = boneGo.AddComponent<CapsuleCollider>();
            col.direction = 0; // X axis
            col.radius = boneRadius;
            col.height = boneLength + (boneRadius * 2f);
            col.center = boneColliderCenter;

            // Ignore collision with the player's own palm, fingers trigger and arm
            if (hand.fingersCol != null)
            {
                Physics.IgnoreCollision(col, hand.fingersCol, true);
            }
            if (hand.handCol != null)
            {
                Physics.IgnoreCollision(col, hand.handCol, true);
            }

            ConfigurableJoint joint = boneGo.AddComponent<ConfigurableJoint>();
            joint.connectedBody = connectedBody;
            joint.xMotion = ConfigurableJointMotion.Locked;
            joint.yMotion = ConfigurableJointMotion.Locked;
            joint.zMotion = ConfigurableJointMotion.Locked;
            joint.anchor = Vector3.zero;
            joint.autoConfigureConnectedAnchor = false;
            joint.axis = Vector3.back;
            joint.rotationDriveMode = RotationDriveMode.Slerp;

            // Stable projection mode: prevents joints from breaking through walls
            joint.projectionMode = JointProjectionMode.PositionAndRotation;
            joint.projectionDistance = 0.02f; // 2cm tolerance prevents violent snapping
            joint.projectionAngle = 5f;

            GameObject artOffset = new("artOffset");
            artOffset.transform.SetParent(boneGo.transform);
            artOffset.transform.localPosition = Vector3.zero;
            artOffset.transform.localRotation = Quaternion.identity;

            return (boneGo, rb, col, joint, artOffset.transform);
        }
    }

    public static void IgnoreFingers(PhysicalFinger finger1, PhysicalFinger finger2)
    {
        if (finger1 == null || finger2 == null)
        {
            return;
        }

        Physics.IgnoreCollision(finger1.proximalCol, finger2.proximalCol, true);
        Physics.IgnoreCollision(finger1.proximalCol, finger2.intermediateCol, true);
        Physics.IgnoreCollision(finger1.proximalCol, finger2.distalCol, true);

        Physics.IgnoreCollision(finger1.intermediateCol, finger2.proximalCol, true);
        Physics.IgnoreCollision(finger1.intermediateCol, finger2.intermediateCol, true);
        Physics.IgnoreCollision(finger1.intermediateCol, finger2.distalCol, true);

        Physics.IgnoreCollision(finger1.distalCol, finger2.proximalCol, true);
        Physics.IgnoreCollision(finger1.distalCol, finger2.intermediateCol, true);
        Physics.IgnoreCollision(finger1.distalCol, finger2.distalCol, true);
    }

    public void SetCollisions(bool enabled)
    {
        if (proximalBody != null) proximalBody.detectCollisions = enabled;
        if (intermediateBody != null) intermediateBody.detectCollisions = enabled;
        if (distalBody != null) distalBody.detectCollisions = enabled;
    }

    public void UpdateFingerAnchors()
    {
        if (controllerReference == null || proximalTarget == null || intermediateTarget == null || distalTarget == null)
        {
            return;
        }

        Quaternion offsetRot = controllerReference.handedness == Handedness.LEFT
            ? Quaternion.Euler(270f, 90f, 0f)
            : Quaternion.Euler(90f, 270f, 0f);

        proximalJoint.connectedAnchor = offsetRot * proximalTarget.localPosition;
        proximalCol.center = intermediateTarget.localPosition * 0.5f;
        proximalCol.height = intermediateTarget.localPosition.magnitude + 0.018f;

        intermediateJoint.connectedAnchor = intermediateTarget.localPosition;
        intermediateCol.center = distalTarget.localPosition * 0.5f;
        intermediateCol.height = distalTarget.localPosition.magnitude + 0.016f;

        distalJoint.connectedAnchor = distalTarget.localPosition;
        distalCol.center = distalTarget.localPosition * 0.5f;
        distalCol.height = distalTarget.localPosition.magnitude + 0.015f;
    }

    public void UpdateArtTransforms(Transform proximal, Transform intermediate, Transform distal)
    {
        if (proximal != null && proximalArtOffset != null)
        {
            proximalArtOffset.localPosition = proximal.localPosition;
            proximalArtOffset.localRotation = proximal.localRotation;
        }

        if (intermediate != null && intermediateArtOffset != null)
        {
            intermediateArtOffset.localPosition = intermediate.localPosition;
            intermediateArtOffset.localRotation = intermediate.localRotation;
        }

        if (distal != null && distalArtOffset != null)
        {
            distalArtOffset.localPosition = distal.localPosition;
            distalArtOffset.localRotation = distal.localRotation;
        }
    }

    public void UpdateJointTargets()
    {
        if (proximalJoint == null || intermediateJoint == null || distalJoint == null)
        {
            return;
        }

        proximalJoint.targetRotation = Quaternion.Inverse(proximalTarget.localRotation);
        intermediateJoint.targetRotation = Quaternion.AngleAxis(Quaternion.Angle(Quaternion.identity, intermediateTarget.localRotation), Vector3.right);
        distalJoint.targetRotation = Quaternion.AngleAxis(Quaternion.Angle(Quaternion.identity, distalTarget.localRotation), Vector3.right);
    }
}

[RegisterTypeInIl2Cpp]
public class PhysicalFingersController : MonoBehaviour
{
    public PhysicalFingersController(IntPtr intPtr) : base(intPtr) { }

    public PhysHand targetPhysHand;
    public ArtRig artOutputRig;
    public HandPoseAnimator targetHandAnimator;

    public PhysicalFinger thumb;
    public PhysicalFinger index;
    public PhysicalFinger middle;
    public PhysicalFinger ring;
    public PhysicalFinger pinky;

    private bool _previousAttachedState = false;
    private float _timeSinceLastRelease = 0f;
    private bool _waitingToEnableCollisions = false;

    public Handedness handedness
    {
        get
        {
            if (targetHandAnimator != null)
            {
                return targetHandAnimator.handedness;
            }

            if (targetPhysHand != null && targetPhysHand.hand != null)
            {
                return targetPhysHand.hand.handedness;
            }

            return Handedness.RIGHT;
        }
    }

    private void Update()
    {
        _timeSinceLastRelease += Time.unscaledDeltaTime;
        if (_timeSinceLastRelease > 0.45f && _waitingToEnableCollisions)
        {
            SetCollisions(true);
            _waitingToEnableCollisions = false;
        }
    }

    public void OnGrabbedInteractable()
    {
        SetCollisions(false);
        _waitingToEnableCollisions = false;
    }

    public void OnReleasedInteractable()
    {
        _timeSinceLastRelease = 0f;
        _waitingToEnableCollisions = true;
    }

    public void SetCollisions(bool collide)
    {
        if (thumb != null) thumb.SetCollisions(collide);
        if (index != null) index.SetCollisions(collide);
        if (middle != null) middle.SetCollisions(collide);
        if (ring != null) ring.SetCollisions(collide);
        if (pinky != null) pinky.SetCollisions(collide);
    }

    public void OnAvatarSwapped(Avatar avatar)
    {
        if (avatar == null || artOutputRig == null)
        {
            return;
        }

        thumb?.UpdateFingerAnchors();
        index?.UpdateFingerAnchors();
        middle?.UpdateFingerAnchors();
        ring?.UpdateFingerAnchors();
        pinky?.UpdateFingerAnchors();

        if (handedness == Handedness.LEFT)
        {
            thumb?.UpdateArtTransforms(artOutputRig.artThumbLf1, artOutputRig.artThumbLf2, artOutputRig.artThumbLf3);
            index?.UpdateArtTransforms(artOutputRig.artFingerLf11, artOutputRig.artFingerLf12, artOutputRig.artFingerLf13);
            middle?.UpdateArtTransforms(artOutputRig.artFingerLf21, artOutputRig.artFingerLf22, artOutputRig.artFingerLf23);
            ring?.UpdateArtTransforms(artOutputRig.artFingerLf31, artOutputRig.artFingerLf32, artOutputRig.artFingerLf33);
            pinky?.UpdateArtTransforms(artOutputRig.artFingerLf41, artOutputRig.artFingerLf42, artOutputRig.artFingerLf43);
        }
        else
        {
            thumb?.UpdateArtTransforms(artOutputRig.artThumbRt1, artOutputRig.artThumbRt2, artOutputRig.artThumbRt3);
            index?.UpdateArtTransforms(artOutputRig.artFingerRt11, artOutputRig.artFingerRt12, artOutputRig.artFingerRt13);
            middle?.UpdateArtTransforms(artOutputRig.artFingerRt21, artOutputRig.artFingerRt22, artOutputRig.artFingerRt23);
            ring?.UpdateArtTransforms(artOutputRig.artFingerRt31, artOutputRig.artFingerRt32, artOutputRig.artFingerRt33);
            pinky?.UpdateArtTransforms(artOutputRig.artFingerRt41, artOutputRig.artFingerRt42, artOutputRig.artFingerRt43);
        }
    }

    public void OnApplyPoseToTransforms()
    {
        thumb?.UpdateJointTargets();
        index?.UpdateJointTargets();
        middle?.UpdateJointTargets();
        ring?.UpdateJointTargets();
        pinky?.UpdateJointTargets();

        if (targetPhysHand == null || targetPhysHand.hand == null)
        {
            return;
        }

        bool attached = targetPhysHand.hand.HasAttachedObject();
        if (_previousAttachedState != attached)
        {
            _previousAttachedState = attached;
            if (_previousAttachedState)
            {
                OnGrabbedInteractable();
            }
            else
            {
                OnReleasedInteractable();
            }
        }
    }

    public static PhysicalFingersController CreatePhysicalFingers(PhysHand physHand)
    {
        if (physHand == null || physHand.hand == null || physHand.physBody == null)
        {
            return null;
        }

        string handedName = physHand.hand.handedness == Handedness.LEFT ? "Left" : "Right";
        GameObject ctrlGo = new($"PhysicalFingers Controller ({handedName})");
        PhysicalFingersController controller = ctrlGo.AddComponent<PhysicalFingersController>();
        ctrlGo.transform.SetParent(physHand.physBody.transform);

        controller.targetPhysHand = physHand;
        HandPoseAnimator animator = physHand.hand.Animator;
        controller.targetHandAnimator = animator;
        controller.artOutputRig = physHand.physBody.artOutput;

        Transform root = controller.transform;
        controller.thumb = PhysicalFinger.CreateFinger(physHand, animator.thumb1, animator.thumb2, animator.thumb3, "Thumb", root, true);
        controller.index = PhysicalFinger.CreateFinger(physHand, animator.index1, animator.index2, animator.index3, "Index", root, false);
        controller.middle = PhysicalFinger.CreateFinger(physHand, animator.middle1, animator.middle2, animator.middle3, "Middle", root, false);
        controller.ring = PhysicalFinger.CreateFinger(physHand, animator.ring1, animator.ring2, animator.ring3, "Ring", root, false);
        controller.pinky = PhysicalFinger.CreateFinger(physHand, animator.pinky1, animator.pinky2, animator.pinky3, "Pinky", root, false);

        // Ignore inter-finger collisions on same hand
        PhysicalFinger.IgnoreFingers(controller.index, controller.middle);
        PhysicalFinger.IgnoreFingers(controller.index, controller.ring);
        PhysicalFinger.IgnoreFingers(controller.index, controller.pinky);
        PhysicalFinger.IgnoreFingers(controller.index, controller.thumb);
        PhysicalFinger.IgnoreFingers(controller.middle, controller.ring);
        PhysicalFinger.IgnoreFingers(controller.middle, controller.pinky);
        PhysicalFinger.IgnoreFingers(controller.middle, controller.thumb);
        PhysicalFinger.IgnoreFingers(controller.ring, controller.pinky);
        PhysicalFinger.IgnoreFingers(controller.ring, controller.thumb);
        PhysicalFinger.IgnoreFingers(controller.pinky, controller.thumb);

        return controller;
    }

    public void OnPlayerRangeChanged(bool inRange)
    {
    }
}

public static class PhysicalFingersSuite
{
    private static bool _installed;
    public static readonly Dictionary<int, FingerBitsAndBobs> ArtRigToReferences = new();

    public static void Initialize(HarmonyLib.Harmony harmony)
    {
        if (_installed)
        {
            return;
        }

        _installed = true;

        try
        {
            // Register IL2CPP types safely
            Il2CppInterop.Runtime.Injection.ClassInjector.RegisterTypeInIl2Cpp<PhysicalFinger>();
            Il2CppInterop.Runtime.Injection.ClassInjector.RegisterTypeInIl2Cpp<PhysicalFingersController>();

            // Hook ArtRig methods using exact IL2CPP signatures
            var lateUpdateMethod = AccessTools.Method(typeof(ArtRig), nameof(ArtRig.ArtOutputLateUpdate));
            if (lateUpdateMethod != null)
            {
                harmony.Patch(lateUpdateMethod, postfix: new HarmonyMethod(typeof(PhysicalFingersSuite), nameof(ArtOutputLateUpdatePostfix)));
            }

            var setAvatarMethod = AccessTools.Method(typeof(ArtRig), nameof(ArtRig.SetArtOutputAvatar));
            if (setAvatarMethod != null)
            {
                harmony.Patch(setAvatarMethod, postfix: new HarmonyMethod(typeof(PhysicalFingersSuite), nameof(SetArtOutputAvatarPostfix)));
            }

            // Hook FlyingGun (Nimbus Gun) no-clip to disable finger physics when flying
            var enableNoClip = AccessTools.Method(typeof(FlyingGun), "EnableNoClip");
            if (enableNoClip != null)
            {
                harmony.Patch(enableNoClip, postfix: new HarmonyMethod(typeof(PhysicalFingersSuite), nameof(FlyingGunEnableNoClipPostfix)));
            }

            var disableNoClip = AccessTools.Method(typeof(FlyingGun), "DisableNoClip");
            if (disableNoClip != null)
            {
                harmony.Patch(disableNoClip, postfix: new HarmonyMethod(typeof(PhysicalFingersSuite), nameof(FlyingGunDisableNoClipPostfix)));
            }

            // Hook RigAdditions to spawn improved physical fingers on rigs
            RigAdditions.OnApplyRigAdditions += OnApplyRigAdditions;
            RigAdditions.OnRemoveRigAdditions += OnRemoveRigAdditions;

            BetterFusionLogger.Info("PhysicalFingersSuite initialized with realistic joint limits & anti-break constraints.");
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Error("Failed initializing PhysicalFingersSuite", ex);
        }
    }

    public static bool TryGetReferences(ArtRig artRig, out FingerBitsAndBobs references)
    {
        if (artRig == null)
        {
            references = null;
            return false;
        }

        return ArtRigToReferences.TryGetValue(artRig.GetInstanceID(), out references);
    }

    private static void OnApplyRigAdditions(RigManager rigManager)
    {
        if (!BetterFusionConfig.Instance.EnablePhysicalFingers || rigManager == null || rigManager.physicsRig == null)
        {
            return;
        }

        try
        {
            var physRig = rigManager.physicsRig;
            var artRig = physRig.artOutput;
            if (artRig == null)
            {
                return;
            }

            int id = artRig.GetInstanceID();
            if (ArtRigToReferences.ContainsKey(id))
            {
                return;
            }

            FingerBitsAndBobs bitsAndBobs = new()
            {
                rigManager = rigManager,
                leftHandFingers = PhysicalFingersController.CreatePhysicalFingers(physRig.leftHand.physHand),
                rightHandFingers = PhysicalFingersController.CreatePhysicalFingers(physRig.rightHand.physHand),
                lastSetAvatar = rigManager._avatar
            };

            ArtRigToReferences[id] = bitsAndBobs;

            if (bitsAndBobs.lastSetAvatar != null)
            {
                bitsAndBobs.leftHandFingers?.OnAvatarSwapped(bitsAndBobs.lastSetAvatar);
                bitsAndBobs.rightHandFingers?.OnAvatarSwapped(bitsAndBobs.lastSetAvatar);
            }
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Failed applying physical fingers to rig: {ex.Message}");
        }
    }

    private static void OnRemoveRigAdditions(RigManager rigManager)
    {
        if (rigManager == null || rigManager.physicsRig == null || rigManager.physicsRig.artOutput == null)
        {
            return;
        }

        int id = rigManager.physicsRig.artOutput.GetInstanceID();
        ArtRigToReferences.Remove(id);
    }

    public static void SetGlobalCollisions(bool collide)
    {
        foreach (var pair in ArtRigToReferences.Values)
        {
            pair.leftHandFingers?.SetCollisions(collide);
            pair.rightHandFingers?.SetCollisions(collide);
        }
    }

    private static void FlyingGunEnableNoClipPostfix(FlyingGun __instance)
    {
        if (__instance == null || __instance.triggerGrip == null)
        {
            return;
        }

        Hand hand = __instance.triggerGrip.GetHand();
        if (hand != null && hand.manager != null && hand.manager.physicsRig != null)
        {
            ArtRig artOutput = hand.manager.physicsRig.artOutput;
            if (TryGetReferences(artOutput, out var references))
            {
                references.leftHandFingers?.SetCollisions(false);
                references.rightHandFingers?.SetCollisions(false);
            }
        }
    }

    private static void FlyingGunDisableNoClipPostfix(FlyingGun __instance)
    {
        if (__instance == null || __instance.triggerGrip == null)
        {
            return;
        }

        Hand hand = __instance.triggerGrip.GetHand();
        if (hand != null && hand.manager != null && hand.manager.physicsRig != null)
        {
            ArtRig artOutput = hand.manager.physicsRig.artOutput;
            if (TryGetReferences(artOutput, out var references))
            {
                references.leftHandFingers?.SetCollisions(true);
                references.rightHandFingers?.SetCollisions(true);
            }
        }
    }

    public static void ArtOutputLateUpdatePostfix(ArtRig __instance, PhysicsRig inRig)
    {
        if (!BetterFusionConfig.Instance.EnablePhysicalFingers || !TryGetReferences(__instance, out var references))
        {
            return;
        }

        bool isLocal = inRig != null && inRig.manager != null && inRig.manager.IsLocalPlayer();
        bool inRange = true;

        if (!isLocal && RigData.HasPlayer)
        {
            float distSqr = (__instance.artHead.position - RigData.Refs.Head.position).sqrMagnitude;
            inRange = distSqr < 144f; // 12 meters
        }

        if (references.inRangeOfPlayer != inRange)
        {
            references.inRangeOfPlayer = inRange;
            references.leftHandFingers?.OnPlayerRangeChanged(inRange);
            references.rightHandFingers?.OnPlayerRangeChanged(inRange);
        }

        if (references.inRangeOfPlayer)
        {
            references.leftHandFingers?.OnApplyPoseToTransforms();
            references.rightHandFingers?.OnApplyPoseToTransforms();

            Avatar avatar = references.lastSetAvatar;
            if (avatar != null && avatar.artTransforms != null)
            {
                var art = avatar.artTransforms;
                if (references.leftHandFingers != null)
                {
                    CopyFingerToTransforms(references.leftHandFingers.index, art.leftIndexProximal, art.leftIndexIntermediate, art.leftIndexDistal);
                    CopyFingerToTransforms(references.leftHandFingers.middle, art.leftMiddleProximal, art.leftMiddleIntermediate, art.leftMiddleDistal);
                    CopyFingerToTransforms(references.leftHandFingers.ring, art.leftRingProximal, art.leftRingIntermediate, art.leftRingDistal);
                    CopyFingerToTransforms(references.leftHandFingers.pinky, art.leftLittleProximal, art.leftLittleIntermediate, art.leftLittleDistal);
                    CopyFingerToTransforms(references.leftHandFingers.thumb, art.leftThumbProximal, art.leftThumbIntermediate, art.leftThumbDistal);
                }

                if (references.rightHandFingers != null)
                {
                    CopyFingerToTransforms(references.rightHandFingers.index, art.rightIndexProximal, art.rightIndexIntermediate, art.rightIndexDistal);
                    CopyFingerToTransforms(references.rightHandFingers.middle, art.rightMiddleProximal, art.rightMiddleIntermediate, art.rightMiddleDistal);
                    CopyFingerToTransforms(references.rightHandFingers.ring, art.rightRingProximal, art.rightRingIntermediate, art.rightRingDistal);
                    CopyFingerToTransforms(references.rightHandFingers.pinky, art.rightLittleProximal, art.rightLittleIntermediate, art.rightLittleDistal);
                    CopyFingerToTransforms(references.rightHandFingers.thumb, art.rightThumbProximal, art.rightThumbIntermediate, art.rightThumbDistal);
                }
            }
        }
    }

    public static void CopyFingerToTransforms(PhysicalFinger finger, Transform proximal, Transform intermediate, Transform distal)
    {
        if (finger == null)
        {
            return;
        }

        if (proximal != null && finger.proximalArtOffset != null)
        {
            proximal.SetPositionAndRotation(finger.proximalArtOffset.position, finger.proximalArtOffset.rotation);
        }

        if (intermediate != null && finger.intermediateArtOffset != null)
        {
            intermediate.SetPositionAndRotation(finger.intermediateArtOffset.position, finger.intermediateArtOffset.rotation);
        }

        if (distal != null && finger.distalArtOffset != null)
        {
            distal.SetPositionAndRotation(finger.distalArtOffset.position, finger.distalArtOffset.rotation);
        }
    }

    public static void SetArtOutputAvatarPostfix(ArtRig __instance, PhysicsRig inRig, Avatar avatar)
    {
        if (TryGetReferences(__instance, out var references))
        {
            references.lastSetAvatar = avatar;
            references.leftHandFingers?.OnAvatarSwapped(avatar);
            references.rightHandFingers?.OnAvatarSwapped(avatar);
        }
    }
}
