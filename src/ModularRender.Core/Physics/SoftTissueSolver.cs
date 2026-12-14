using System;
using System.Collections.Generic;
using System.Numerics;
using ModularRender.Core.Abstractions;

namespace ModularRender.Core.Physics;

/// <summary>
/// Engine-agnostic skeleton query &amp; pose interface allowing <see cref="SoftTissueSolver"/>
/// to bake deterministic soft-tissue jiggle, squash-and-stretch, and collider compression
/// both inside Godot 4 (<c>Skeleton3D</c>) and inside pure-C# xUnit tests.
/// </summary>
public interface ISoftTissueSkeletonAdapter
{
    int BoneCount { get; }
    int FindCanonicalBone(HumanoidBone bone);
    string GetBoneName(int boneIndex);
    int GetBoneParent(int boneIndex);
    IReadOnlyList<int> GetBoneChildren(int boneIndex);
    Vector3 GetBoneLocalRestPosition(int boneIndex);
    Quaternion GetBoneLocalRestRotation(int boneIndex);
    Vector3 GetBoneLocalPosePosition(int boneIndex);
    Quaternion GetBoneLocalPoseRotation(int boneIndex);
    Vector3 GetBoneLocalPoseScale(int boneIndex);
    Vector3 GetBoneWorldPosition(int boneIndex);
    Quaternion GetBoneWorldRotation(int boneIndex);
    Vector3 GetRootWorldPosition();
    Quaternion GetRootWorldRotation();
    float GetWorldScale();
    void SetBoneLocalPose(int boneIndex, Vector3 localPosition, Quaternion localRotation, Vector3 localScale);
}

/// <summary>
/// Pure-C# deterministic spring-mass soft-tissue / flesh physics solver baking rotational,
/// translational, and volume-preserving squash-and-stretch dynamics into <see cref="BakedBonePoseCache"/>,
/// with elliptical anatomical limits, gravity sag, self-arm / prop / inter-character collider compression,
/// and deterministic virtual-zone fallback baking (<see cref="SoftTissueFallbackBakeCache"/>) for boneless meshes.
/// </summary>
public sealed class SoftTissueSolver
{
    private const float StandardGravity = 9.81f;
    private const int SubStepsPerFrame = 4;
    private const float MaxInertialAcceleration = 48.0f;
    private const float TeleportThresholdMeters = 0.65f;

    /// <summary>
    /// Deterministically simulates and bakes soft-tissue bones and/or boneless virtual zones over
    /// <c>[0, durationSeconds]</c> (including warmup settle steps at <c>t = 0</c>).
    /// </summary>
    public SoftTissueBakeResult BakeTimeline(
        string cacheKey,
        SoftTissueRigProfile rigProfile,
        ISoftTissueSkeletonAdapter skeleton,
        CharacterSoftTissueSettings settings,
        RagdollWorldColliderSet worldColliders,
        float durationSeconds,
        Action<float> applyBasePoseAtTime,
        Func<float, IReadOnlyList<SoftTissueCapsuleCollider>>? externalCharacterCollidersAtTime = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);
        ArgumentNullException.ThrowIfNull(rigProfile);
        ArgumentNullException.ThrowIfNull(skeleton);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(worldColliders);
        ArgumentNullException.ThrowIfNull(applyBasePoseAtTime);

        if (!settings.Enabled || settings.GlobalIntensity <= 1e-4f)
            return SoftTissueBakeResult.Empty;

        var simFps = Math.Clamp(settings.SimulationFps, 24, 120);
        var frameDt = 1f / simFps;
        var subDt = frameDt / SubStepsPerFrame;
        var clampedDuration = MathF.Max(0f, float.IsFinite(durationSeconds) ? durationSeconds : 0f);
        var frameCount = Math.Max(1, (int)MathF.Ceiling(clampedDuration * simFps) + 1);

        // Pose at t = 0 to measure rest anatomical basis & build runtime oscillators.
        applyBasePoseAtTime(0f);

        var (charLeft, charUp, charForward) = ComputeCharacterAnatomicalFrame(skeleton);

        // 1. Build active bone oscillators.
        var activeBoneNodes = BuildRuntimeBoneNodes(rigProfile, skeleton, settings, charLeft, charUp, charForward);

        // 2. Build active virtual fallback zones (for boneless meshes or regions lacking jiggle bones).
        var activeVirtualZones = BuildRuntimeVirtualZones(rigProfile, skeleton, settings, charLeft, charUp, charForward);

        if (activeBoneNodes.Count == 0 && activeVirtualZones.Count == 0)
            return SoftTissueBakeResult.Empty;

        var boneNames = new string[activeBoneNodes.Count];
        for (var i = 0; i < activeBoneNodes.Count; i++)
            boneNames[i] = activeBoneNodes[i].Definition.BoneName;

        var boneCacheBuilder = activeBoneNodes.Count > 0
            ? new BakedBonePoseCacheBuilder(
                cacheKey,
                simFps,
                startTimeSeconds: 0f,
                frameCount,
                boneNames,
                includePositions: true,
                includeScales: true)
            : null;

        var virtualZoneDefs = new SoftTissueVirtualZoneDefinition[activeVirtualZones.Count];
        for (var i = 0; i < activeVirtualZones.Count; i++)
            virtualZoneDefs[i] = activeVirtualZones[i].Definition;

        var fallbackDisplacements = activeVirtualZones.Count > 0
            ? new Vector3[frameCount * activeVirtualZones.Count]
            : [];
        var fallbackCompressions = activeVirtualZones.Count > 0
            ? new float[frameCount * activeVirtualZones.Count]
            : [];

        var propBoxes = settings.CollideWithProps ? worldColliders.PropBoxes : [];
        var selfCapsules = new List<SoftTissueCapsuleCollider>(12);

        // Initialize rest mass centers at t = 0.
        InitializeRestAnchors(activeBoneNodes, activeVirtualZones, skeleton);

        var contactCount = 0;

        // Deterministic warmup at t = 0 so gravity sag & initial seating/arm contact settle cleanly before frame 0.
        var warmupSteps = Math.Clamp((int)MathF.Round(MathF.Max(0f, settings.WarmupSeconds) * simFps), 0, 180);
        for (var w = 0; w < warmupSteps; w++)
        {
            applyBasePoseAtTime(0f);
            selfCapsules.Clear();
            if (settings.CollideWithSelfArms)
                ExtractSelfBodyCapsules(skeleton, selfCapsules);

            var externalCapsules = settings.CollideWithOtherCharacters && externalCharacterCollidersAtTime is not null
                ? externalCharacterCollidersAtTime(0f)
                : [];

            StepAll(
                activeBoneNodes,
                activeVirtualZones,
                skeleton,
                settings,
                selfCapsules,
                externalCapsules,
                propBoxes,
                frameDt,
                subDt,
                isWarmup: true,
                ref contactCount);
        }

        // Reset contact counter after warmup so reported contacts reflect timeline playback.
        contactCount = 0;

        // Fixed-timestep deterministic timeline bake.
        for (var frame = 0; frame < frameCount; frame++)
        {
            var t = MathF.Min(clampedDuration, frame * frameDt);
            applyBasePoseAtTime(t);

            selfCapsules.Clear();
            if (settings.CollideWithSelfArms)
                ExtractSelfBodyCapsules(skeleton, selfCapsules);

            var externalCapsules = settings.CollideWithOtherCharacters && externalCharacterCollidersAtTime is not null
                ? externalCharacterCollidersAtTime(t)
                : [];

            StepAll(
                activeBoneNodes,
                activeVirtualZones,
                skeleton,
                settings,
                selfCapsules,
                externalCapsules,
                propBoxes,
                frameDt,
                subDt,
                isWarmup: false,
                ref contactCount);

            if (boneCacheBuilder is not null)
            {
                for (var i = 0; i < activeBoneNodes.Count; i++)
                {
                    var node = activeBoneNodes[i];
                    boneCacheBuilder.SetBoneRotation(frame, i, node.LastSolvedLocalRotation);
                    boneCacheBuilder.SetBonePosition(frame, i, node.LastSolvedLocalPosition);
                    boneCacheBuilder.SetBoneScale(frame, i, node.LastSolvedLocalScale);
                }
            }

            if (activeVirtualZones.Count > 0)
            {
                var rowOffset = frame * activeVirtualZones.Count;
                for (var z = 0; z < activeVirtualZones.Count; z++)
                {
                    var zone = activeVirtualZones[z];
                    fallbackDisplacements[rowOffset + z] = zone.DisplacementLocal * settings.BonelessFallbackIntensity;
                    fallbackCompressions[rowOffset + z] = Math.Clamp(zone.Compression * settings.BonelessFallbackIntensity, 0f, 1f);
                }
            }
        }

        var bakedBones = boneCacheBuilder?.Build();
        var bakedFallback = activeVirtualZones.Count > 0
            ? new SoftTissueFallbackBakeCache(
                cacheKey,
                simFps,
                frameCount,
                virtualZoneDefs,
                fallbackDisplacements,
                fallbackCompressions)
            : SoftTissueFallbackBakeCache.Empty;

        return new SoftTissueBakeResult(
            cacheKey,
            bakedBones,
            bakedFallback,
            activeBoneNodes.Count,
            activeVirtualZones.Count,
            contactCount);
    }

    /// <summary>
    /// Extracts world-space limb and torso capsule colliders from a posed character skeleton
    /// for use in inter-character soft-tissue compression (e.g., hugs, punches, shoves from Step 4.1).
    /// </summary>
    public static void ExtractCharacterBodyCapsules(
        ISoftTissueSkeletonAdapter skeleton,
        List<SoftTissueCapsuleCollider> output,
        bool isSelfBody = false)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        ArgumentNullException.ThrowIfNull(output);

        var scale = MathF.Max(1e-3f, skeleton.GetWorldScale());
        AddLimbCapsule(skeleton, HumanoidBone.LeftUpperArm, HumanoidBone.LeftLowerArm, 0.055f * scale, isSelfBody, output);
        AddLimbCapsule(skeleton, HumanoidBone.LeftLowerArm, HumanoidBone.LeftHand, 0.048f * scale, isSelfBody, output);
        AddLimbCapsule(skeleton, HumanoidBone.RightUpperArm, HumanoidBone.RightLowerArm, 0.055f * scale, isSelfBody, output);
        AddLimbCapsule(skeleton, HumanoidBone.RightLowerArm, HumanoidBone.RightHand, 0.048f * scale, isSelfBody, output);
        AddHandSphere(skeleton, HumanoidBone.LeftHand, HumanoidBone.LeftLowerArm, 0.055f * scale, isSelfBody, output);
        AddHandSphere(skeleton, HumanoidBone.RightHand, HumanoidBone.RightLowerArm, 0.055f * scale, isSelfBody, output);

        if (!isSelfBody)
        {
            AddLimbCapsule(skeleton, HumanoidBone.Hips, HumanoidBone.Chest, 0.145f * scale, false, output);
            AddLimbCapsule(skeleton, HumanoidBone.Neck, HumanoidBone.Head, 0.105f * scale, false, output);
            AddLimbCapsule(skeleton, HumanoidBone.LeftUpperLeg, HumanoidBone.LeftLowerLeg, 0.075f * scale, false, output);
            AddLimbCapsule(skeleton, HumanoidBone.RightUpperLeg, HumanoidBone.RightLowerLeg, 0.075f * scale, false, output);
            AddLimbCapsule(skeleton, HumanoidBone.LeftLowerLeg, HumanoidBone.LeftFoot, 0.058f * scale, false, output);
            AddLimbCapsule(skeleton, HumanoidBone.RightLowerLeg, HumanoidBone.RightFoot, 0.058f * scale, false, output);
        }
    }

    private static void ExtractSelfBodyCapsules(
        ISoftTissueSkeletonAdapter skeleton,
        List<SoftTissueCapsuleCollider> output)
    {
        ExtractCharacterBodyCapsules(skeleton, output, isSelfBody: true);
    }

    private static void AddLimbCapsule(
        ISoftTissueSkeletonAdapter skeleton,
        HumanoidBone boneA,
        HumanoidBone boneB,
        float radius,
        bool isSelfBody,
        List<SoftTissueCapsuleCollider> output)
    {
        var idxA = skeleton.FindCanonicalBone(boneA);
        var idxB = skeleton.FindCanonicalBone(boneB);
        if (idxA < 0 || idxB < 0)
            return;

        var pA = skeleton.GetBoneWorldPosition(idxA);
        var pB = skeleton.GetBoneWorldPosition(idxB);
        if (!IsFinite(pA) || !IsFinite(pB))
            return;

        output.Add(new SoftTissueCapsuleCollider(pA, pB, radius, isSelfBody));
    }

    private static void AddHandSphere(
        ISoftTissueSkeletonAdapter skeleton,
        HumanoidBone handBone,
        HumanoidBone forearmBone,
        float radius,
        bool isSelfBody,
        List<SoftTissueCapsuleCollider> output)
    {
        var handIdx = skeleton.FindCanonicalBone(handBone);
        if (handIdx < 0)
            return;

        var pHand = skeleton.GetBoneWorldPosition(handIdx);
        if (!IsFinite(pHand))
            return;

        var forearmIdx = skeleton.FindCanonicalBone(forearmBone);
        var pTip = pHand;
        if (forearmIdx >= 0)
        {
            var pForearm = skeleton.GetBoneWorldPosition(forearmIdx);
            var dir = SafeNormalize(pHand - pForearm, Vector3.Zero);
            pTip = pHand + (dir * (radius * 1.15f));
        }

        output.Add(new SoftTissueCapsuleCollider(pHand, pTip, radius, isSelfBody));
    }

    private static (Vector3 Left, Vector3 Up, Vector3 Forward) ComputeCharacterAnatomicalFrame(ISoftTissueSkeletonAdapter skeleton)
    {
        var hipsIdx = skeleton.FindCanonicalBone(HumanoidBone.Hips);
        var headIdx = skeleton.FindCanonicalBone(HumanoidBone.Head);
        if (headIdx < 0)
            headIdx = skeleton.FindCanonicalBone(HumanoidBone.Chest);

        var leftArmIdx = skeleton.FindCanonicalBone(HumanoidBone.LeftUpperArm);
        if (leftArmIdx < 0)
            leftArmIdx = skeleton.FindCanonicalBone(HumanoidBone.LeftShoulder);
        var rightArmIdx = skeleton.FindCanonicalBone(HumanoidBone.RightUpperArm);
        if (rightArmIdx < 0)
            rightArmIdx = skeleton.FindCanonicalBone(HumanoidBone.RightShoulder);

        var up = Vector3.UnitY;
        if (hipsIdx >= 0 && headIdx >= 0)
            up = SafeNormalize(skeleton.GetBoneWorldPosition(headIdx) - skeleton.GetBoneWorldPosition(hipsIdx), Vector3.UnitY);

        var left = Vector3.UnitX;
        if (leftArmIdx >= 0 && rightArmIdx >= 0)
        {
            var rawLeft = skeleton.GetBoneWorldPosition(leftArmIdx) - skeleton.GetBoneWorldPosition(rightArmIdx);
            rawLeft -= up * Vector3.Dot(rawLeft, up);
            left = SafeNormalize(rawLeft, Vector3.UnitX);
        }
        else
        {
            var rootRot = skeleton.GetRootWorldRotation();
            left = SafeNormalize(Vector3.Transform(Vector3.UnitX, rootRot), Vector3.UnitX);
        }

        // Right-handed anatomical invariant: Cross(Left, Up) always points forward for both +Z and -Z facing rigs.
        var forward = SafeNormalize(Vector3.Cross(left, up), Vector3.UnitZ);
        left = SafeNormalize(Vector3.Cross(up, forward), Vector3.UnitX);
        return (left, up, forward);
    }

    private static List<RuntimeBoneNode> BuildRuntimeBoneNodes(
        SoftTissueRigProfile rigProfile,
        ISoftTissueSkeletonAdapter skeleton,
        CharacterSoftTissueSettings settings,
        Vector3 charLeft,
        Vector3 charUp,
        Vector3 charForward)
    {
        var result = new List<RuntimeBoneNode>(rigProfile.BoneNodes.Count);
        var worldScale = MathF.Max(1e-3f, skeleton.GetWorldScale());

        for (var i = 0; i < rigProfile.BoneNodes.Count; i++)
        {
            var def = rigProfile.BoneNodes[i];
            if (def.BoneIndex < 0 || def.BoneIndex >= skeleton.BoneCount)
                continue;
            if (settings.IsBoneDisabled(def.BoneName))
                continue;

            var regionCfg = settings.GetRegionSettings(def.Region);
            if (!regionCfg.Enabled)
                continue;

            var parentIdx = def.ParentBoneIndex;
            var parentWorldRot = parentIdx >= 0
                ? skeleton.GetBoneWorldRotation(parentIdx)
                : skeleton.GetRootWorldRotation();
            var invParentWorldRot = Quaternion.Conjugate(Quaternion.Normalize(parentWorldRot));

            var boneWorldPos = skeleton.GetBoneWorldPosition(def.BoneIndex);
            var boneWorldRot = skeleton.GetBoneWorldRotation(def.BoneIndex);

            // Compute rest outward lever vector in parent-local space.
            var leverWorld = Vector3.Zero;
            var children = skeleton.GetBoneChildren(def.BoneIndex);
            if (children.Count > 0)
            {
                var childWorldPos = skeleton.GetBoneWorldPosition(children[0]);
                var delta = (childWorldPos - boneWorldPos) / worldScale;
                if (delta.LengthSquared() > 1e-4f)
                    leverWorld = delta;
            }

            var defaultOutWorld = GetDefaultOutwardDirectionWorld(def.Region, def.Side, charLeft, charUp, charForward);
            if (leverWorld.LengthSquared() <= 1e-4f)
            {
                if (parentIdx >= 0)
                {
                    var fromParent = (boneWorldPos - skeleton.GetBoneWorldPosition(parentIdx)) / worldScale;
                    if (Vector3.Dot(fromParent, defaultOutWorld) > 0.015f)
                        leverWorld = SafeNormalize(fromParent, defaultOutWorld) * (def.EstimatedRadiusMeters * 1.15f);
                }

                if (leverWorld.LengthSquared() <= 1e-4f)
                    leverWorld = defaultOutWorld * (def.EstimatedRadiusMeters * 1.15f);
            }

            var leverLen = Math.Clamp(leverWorld.Length(), 0.035f, 0.22f);
            var outwardWorld = SafeNormalize(leverWorld, defaultOutWorld);
            var upWorld = SafeNormalize(charUp - (outwardWorld * Vector3.Dot(charUp, outwardWorld)), Vector3.UnitY);
            var lateralWorld = SafeNormalize(Vector3.Cross(upWorld, outwardWorld), charLeft);
            upWorld = SafeNormalize(Vector3.Cross(outwardWorld, lateralWorld), charUp);

            var outwardLocal = SafeNormalize(Vector3.Transform(outwardWorld, invParentWorldRot), Vector3.UnitZ);
            var upLocal = SafeNormalize(Vector3.Transform(upWorld, invParentWorldRot), Vector3.UnitY);
            var lateralLocal = SafeNormalize(Vector3.Cross(upLocal, outwardLocal), Vector3.UnitX);

            var boneLocalOutward = SafeNormalize(Vector3.Transform(outwardWorld, Quaternion.Conjugate(Quaternion.Normalize(boneWorldRot))), Vector3.UnitZ);

            var (baseOmega, baseZeta) = GetBaseOscillatorConstants(def.Region, def.ChainDepth);
            var restLocalPos = skeleton.GetBoneLocalPosePosition(def.BoneIndex);
            var restLocalRot = skeleton.GetBoneLocalPoseRotation(def.BoneIndex);
            var restLocalScale = skeleton.GetBoneLocalPoseScale(def.BoneIndex);

            result.Add(new RuntimeBoneNode(
                def,
                outwardLocal * leverLen,
                outwardLocal,
                upLocal,
                lateralLocal,
                boneLocalOutward,
                baseOmega,
                baseZeta)
            {
                LastSolvedLocalPosition = restLocalPos,
                LastSolvedLocalRotation = restLocalRot,
                LastSolvedLocalScale = restLocalScale
            });
        }

        return result;
    }

    private static List<RuntimeVirtualZone> BuildRuntimeVirtualZones(
        SoftTissueRigProfile rigProfile,
        ISoftTissueSkeletonAdapter skeleton,
        CharacterSoftTissueSettings settings,
        Vector3 charLeft,
        Vector3 charUp,
        Vector3 charForward)
    {
        if (settings.BonelessFallbackMode == SoftTissueFallbackMode.Off ||
            settings.BonelessFallbackIntensity <= 1e-4f)
        {
            return [];
        }

        var result = new List<RuntimeVirtualZone>(SoftTissueFallbackBakeCache.MaxShaderZones);
        var hipsIdx = skeleton.FindCanonicalBone(HumanoidBone.Hips);
        var spineIdx = skeleton.FindCanonicalBone(HumanoidBone.Spine);
        var chestIdx = skeleton.FindCanonicalBone(HumanoidBone.UpperChest);
        if (chestIdx < 0)
            chestIdx = skeleton.FindCanonicalBone(HumanoidBone.Chest);
        if (chestIdx < 0)
            chestIdx = spineIdx;

        var force = settings.BonelessFallbackMode == SoftTissueFallbackMode.Force;

        void TryAddZone(
            SoftTissueRegion region,
            SoftTissueSide side,
            HumanoidBone anchorBone,
            int anchorIdx,
            Vector3 worldOffsetMeters,
            Vector3 outwardWorld,
            float radiusMeters)
        {
            if (anchorIdx < 0 || result.Count >= SoftTissueFallbackBakeCache.MaxShaderZones)
                return;

            var regionCfg = settings.GetRegionSettings(region);
            if (!regionCfg.Enabled)
                return;

            if (!force && rigProfile.HasBonesInRegion(region))
                return;

            var anchorRot = Quaternion.Normalize(skeleton.GetBoneWorldRotation(anchorIdx));
            var invAnchorRot = Quaternion.Conjugate(anchorRot);
            var localOffset = Vector3.Transform(worldOffsetMeters, invAnchorRot);
            var outwardLocal = SafeNormalize(Vector3.Transform(outwardWorld, invAnchorRot), Vector3.UnitZ);
            var upWorld = SafeNormalize(charUp - (outwardWorld * Vector3.Dot(charUp, outwardWorld)), Vector3.UnitY);
            var upLocal = SafeNormalize(Vector3.Transform(upWorld, invAnchorRot), Vector3.UnitY);
            var lateralLocal = SafeNormalize(Vector3.Cross(upLocal, outwardLocal), Vector3.UnitX);
            upLocal = SafeNormalize(Vector3.Cross(outwardLocal, lateralLocal), Vector3.UnitY);

            var def = new SoftTissueVirtualZoneDefinition(
                region,
                side,
                anchorBone,
                anchorIdx,
                localOffset,
                outwardLocal,
                radiusMeters);

            var (baseOmega, baseZeta) = GetBaseOscillatorConstants(region, chainDepth: 0);
            result.Add(new RuntimeVirtualZone(def, outwardLocal, upLocal, lateralLocal, baseOmega, baseZeta));
        }

        // Estimate anatomical shoulder/hip width so virtual zones scale proportionally across stylized/compact characters.
        var torsoScale = EstimateTorsoScale(skeleton);

        if (chestIdx >= 0)
        {
            var chestAnchorBone = skeleton.FindCanonicalBone(HumanoidBone.UpperChest) == chestIdx
                ? HumanoidBone.UpperChest
                : HumanoidBone.Chest;

            var breastOutL = SafeNormalize(charForward + (charLeft * 0.16f), charForward);
            var breastOutR = SafeNormalize(charForward - (charLeft * 0.16f), charForward);

            TryAddZone(
                SoftTissueRegion.Breasts,
                SoftTissueSide.Left,
                chestAnchorBone,
                chestIdx,
                ((charLeft * 0.095f) + (charUp * -0.02f) + (charForward * 0.115f)) * torsoScale,
                breastOutL,
                0.095f * torsoScale);

            TryAddZone(
                SoftTissueRegion.Breasts,
                SoftTissueSide.Right,
                chestAnchorBone,
                chestIdx,
                ((charLeft * -0.095f) + (charUp * -0.02f) + (charForward * 0.115f)) * torsoScale,
                breastOutR,
                0.095f * torsoScale);
        }

        if (hipsIdx >= 0)
        {
            var gluteOutL = SafeNormalize(-charForward + (charLeft * 0.14f), -charForward);
            var gluteOutR = SafeNormalize(-charForward - (charLeft * 0.14f), -charForward);

            TryAddZone(
                SoftTissueRegion.Glutes,
                SoftTissueSide.Left,
                HumanoidBone.Hips,
                hipsIdx,
                ((charLeft * 0.088f) + (charUp * -0.055f) + (charForward * -0.105f)) * torsoScale,
                gluteOutL,
                0.105f * torsoScale);

            TryAddZone(
                SoftTissueRegion.Glutes,
                SoftTissueSide.Right,
                HumanoidBone.Hips,
                hipsIdx,
                ((charLeft * -0.088f) + (charUp * -0.055f) + (charForward * -0.105f)) * torsoScale,
                gluteOutR,
                0.105f * torsoScale);
        }

        var bellyAnchorIdx = spineIdx >= 0 ? spineIdx : hipsIdx;
        if (bellyAnchorIdx >= 0)
        {
            TryAddZone(
                SoftTissueRegion.Belly,
                SoftTissueSide.Center,
                spineIdx >= 0 ? HumanoidBone.Spine : HumanoidBone.Hips,
                bellyAnchorIdx,
                ((charUp * 0.02f) + (charForward * 0.115f)) * torsoScale,
                charForward,
                0.105f * torsoScale);
        }

        return result;
    }

    private static float EstimateTorsoScale(ISoftTissueSkeletonAdapter skeleton)
    {
        var worldScale = MathF.Max(1e-3f, skeleton.GetWorldScale());
        var hipsIdx = skeleton.FindCanonicalBone(HumanoidBone.Hips);
        var headIdx = skeleton.FindCanonicalBone(HumanoidBone.Head);
        if (hipsIdx >= 0 && headIdx >= 0)
        {
            var dist = Vector3.Distance(skeleton.GetBoneWorldPosition(hipsIdx), skeleton.GetBoneWorldPosition(headIdx)) / worldScale;
            if (dist > 0.15f && dist < 2.5f)
                return Math.Clamp(dist / 0.62f, 0.55f, 1.85f);
        }

        return 1.0f;
    }

    private static void InitializeRestAnchors(
        List<RuntimeBoneNode> boneNodes,
        List<RuntimeVirtualZone> virtualZones,
        ISoftTissueSkeletonAdapter skeleton)
    {
        var worldScale = MathF.Max(1e-3f, skeleton.GetWorldScale());

        for (var i = 0; i < boneNodes.Count; i++)
        {
            var node = boneNodes[i];
            var parentRot = node.Definition.ParentBoneIndex >= 0
                ? skeleton.GetBoneWorldRotation(node.Definition.ParentBoneIndex)
                : skeleton.GetRootWorldRotation();
            var boneWorldPos = skeleton.GetBoneWorldPosition(node.Definition.BoneIndex);
            var massCenter = boneWorldPos + Vector3.Transform(node.RestLeverLocal * (0.55f * worldScale), parentRot);
            node.PrevRestMassWorld = massCenter;
            node.PrevRestVelocityWorld = Vector3.Zero;
            node.DisplacementLocal = Vector3.Zero;
            node.VelocityLocal = Vector3.Zero;
            node.Compression = 0f;
        }

        for (var z = 0; z < virtualZones.Count; z++)
        {
            var zone = virtualZones[z];
            var anchorPos = skeleton.GetBoneWorldPosition(zone.Definition.AnchorBoneIndex);
            var anchorRot = skeleton.GetBoneWorldRotation(zone.Definition.AnchorBoneIndex);
            var massCenter = anchorPos + Vector3.Transform(zone.Definition.AnchorLocalOffset * worldScale, anchorRot);
            zone.PrevRestMassWorld = massCenter;
            zone.PrevRestVelocityWorld = Vector3.Zero;
            zone.DisplacementLocal = Vector3.Zero;
            zone.VelocityLocal = Vector3.Zero;
            zone.Compression = 0f;
        }
    }

    private static void StepAll(
        List<RuntimeBoneNode> boneNodes,
        List<RuntimeVirtualZone> virtualZones,
        ISoftTissueSkeletonAdapter skeleton,
        CharacterSoftTissueSettings settings,
        IReadOnlyList<SoftTissueCapsuleCollider> selfCapsules,
        IReadOnlyList<SoftTissueCapsuleCollider> externalCapsules,
        IReadOnlyList<RagdollOrientedBoxCollider> propBoxes,
        float frameDt,
        float subDt,
        bool isWarmup,
        ref int contactCount)
    {
        var worldScale = MathF.Max(1e-3f, skeleton.GetWorldScale());
        var globalIntensity = Math.Clamp(settings.GlobalIntensity, 0f, 2.5f);
        var compressionStrength = Math.Clamp(settings.CompressionStrength, 0f, 2f);

        // 1. Step bone-driven soft-tissue oscillators in topological order (roots before child tip bones).
        for (var i = 0; i < boneNodes.Count; i++)
        {
            var node = boneNodes[i];
            var regionCfg = settings.GetRegionSettings(node.Definition.Region);

            // Capture underlying animated/ragdolled local pose BEFORE applying soft-tissue delta.
            var animLocalPos = skeleton.GetBoneLocalPosePosition(node.Definition.BoneIndex);
            var animLocalRot = Quaternion.Normalize(skeleton.GetBoneLocalPoseRotation(node.Definition.BoneIndex));
            var animLocalScale = skeleton.GetBoneLocalPoseScale(node.Definition.BoneIndex);

            var parentRot = Quaternion.Normalize(node.Definition.ParentBoneIndex >= 0
                ? skeleton.GetBoneWorldRotation(node.Definition.ParentBoneIndex)
                : skeleton.GetRootWorldRotation());
            var invParentRot = Quaternion.Conjugate(parentRot);

            var boneWorldPos = skeleton.GetBoneWorldPosition(node.Definition.BoneIndex);
            var restMassWorld = boneWorldPos + Vector3.Transform(node.RestLeverLocal * (0.55f * worldScale), parentRot);

            var inertialAccelWorld = ComputeInertialAcceleration(
                restMassWorld,
                ref node.PrevRestMassWorld,
                ref node.PrevRestVelocityWorld,
                frameDt,
                worldScale,
                isWarmup);

            var (dLocal, vLocal, compression, hadContact) = IntegrateOscillator(
                node.DisplacementLocal,
                node.VelocityLocal,
                restMassWorld,
                parentRot,
                invParentRot,
                node.OutwardLocal,
                node.UpLocal,
                node.LateralLocal,
                node.BaseOmega,
                node.BaseZeta,
                node.Definition.EstimatedRadiusMeters * worldScale,
                node.Definition.Region,
                regionCfg,
                inertialAccelWorld,
                globalIntensity,
                compressionStrength,
                worldScale,
                subDt,
                selfCapsules,
                externalCapsules,
                propBoxes);

            node.DisplacementLocal = dLocal;
            node.VelocityLocal = vLocal;
            node.Compression = compression;
            if (hadContact)
                contactCount++;

            // Convert local spring-mass displacement + compression -> rotation, subtle translation, squash-and-stretch scale.
            var (solvedPos, solvedRot, solvedScale) = ComputeBonePoseFromDisplacement(
                node,
                regionCfg,
                animLocalPos,
                animLocalRot,
                animLocalScale,
                dLocal,
                compression,
                globalIntensity);

            node.LastSolvedLocalPosition = solvedPos;
            node.LastSolvedLocalRotation = solvedRot;
            node.LastSolvedLocalScale = solvedScale;

            // Commit immediately so child soft-tissue bones inherit updated parent transforms cleanly.
            skeleton.SetBoneLocalPose(node.Definition.BoneIndex, solvedPos, solvedRot, solvedScale);
        }

        // 2. Step boneless virtual anatomical zones.
        for (var z = 0; z < virtualZones.Count; z++)
        {
            var zone = virtualZones[z];
            var regionCfg = settings.GetRegionSettings(zone.Definition.Region);

            var anchorPos = skeleton.GetBoneWorldPosition(zone.Definition.AnchorBoneIndex);
            var anchorRot = Quaternion.Normalize(skeleton.GetBoneWorldRotation(zone.Definition.AnchorBoneIndex));
            var invAnchorRot = Quaternion.Conjugate(anchorRot);
            var restMassWorld = anchorPos + Vector3.Transform(zone.Definition.AnchorLocalOffset * worldScale, anchorRot);

            var inertialAccelWorld = ComputeInertialAcceleration(
                restMassWorld,
                ref zone.PrevRestMassWorld,
                ref zone.PrevRestVelocityWorld,
                frameDt,
                worldScale,
                isWarmup);

            var (dLocal, vLocal, compression, hadContact) = IntegrateOscillator(
                zone.DisplacementLocal,
                zone.VelocityLocal,
                restMassWorld,
                anchorRot,
                invAnchorRot,
                zone.OutwardLocal,
                zone.UpLocal,
                zone.LateralLocal,
                zone.BaseOmega,
                zone.BaseZeta,
                zone.Definition.RadiusMeters * worldScale,
                zone.Definition.Region,
                regionCfg,
                inertialAccelWorld,
                globalIntensity,
                compressionStrength,
                worldScale,
                subDt,
                selfCapsules,
                externalCapsules,
                propBoxes);

            zone.DisplacementLocal = dLocal;
            zone.VelocityLocal = vLocal;
            zone.Compression = compression;
            if (hadContact)
                contactCount++;
        }
    }

    private static Vector3 ComputeInertialAcceleration(
        Vector3 currentRestMassWorld,
        ref Vector3 prevRestMassWorld,
        ref Vector3 prevVelocityWorld,
        float frameDt,
        float worldScale,
        bool isWarmup)
    {
        if (isWarmup || frameDt <= 1e-6f)
        {
            prevRestMassWorld = currentRestMassWorld;
            prevVelocityWorld = Vector3.Zero;
            return Vector3.Zero;
        }

        var stepDelta = currentRestMassWorld - prevRestMassWorld;
        var teleportLimit = TeleportThresholdMeters * MathF.Max(0.25f, worldScale);
        if (stepDelta.LengthSquared() > teleportLimit * teleportLimit)
        {
            // Instantaneous Transform Cue teleport: do not inject artificial impulse spike.
            prevRestMassWorld = currentRestMassWorld;
            prevVelocityWorld = Vector3.Zero;
            return Vector3.Zero;
        }

        var curVel = stepDelta / frameDt;
        var accel = (curVel - prevVelocityWorld) / frameDt;
        var accelLenSq = accel.LengthSquared();
        if (accelLenSq > MaxInertialAcceleration * MaxInertialAcceleration)
            accel = Vector3.Normalize(accel) * MaxInertialAcceleration;

        prevRestMassWorld = currentRestMassWorld;
        prevVelocityWorld = curVel;
        return accel;
    }

    private static (Vector3 DisplacementLocal, Vector3 VelocityLocal, float Compression, bool HadContact) IntegrateOscillator(
        Vector3 dLocal,
        Vector3 vLocal,
        Vector3 restMassWorld,
        Quaternion parentWorldRot,
        Quaternion invParentWorldRot,
        Vector3 outwardLocal,
        Vector3 upLocal,
        Vector3 lateralLocal,
        float baseOmega,
        float baseZeta,
        float tissueRadiusWorld,
        SoftTissueRegion region,
        SoftTissueRegionSettings regionCfg,
        Vector3 inertialAccelWorld,
        float globalIntensity,
        float compressionStrength,
        float worldScale,
        float subDt,
        IReadOnlyList<SoftTissueCapsuleCollider> selfCapsules,
        IReadOnlyList<SoftTissueCapsuleCollider> externalCapsules,
        IReadOnlyList<RagdollOrientedBoxCollider> propBoxes)
    {
        var stiffness = Math.Clamp(regionCfg.Stiffness, 0.1f, 5f);
        var damping = Math.Clamp(regionCfg.Damping, 0.05f, 3f);
        var bounce = Math.Clamp(regionCfg.Bounce, 0f, 2.5f);
        var gravitySag = Math.Clamp(regionCfg.GravitySag, 0f, 2.5f);
        var maxTrans = Math.Clamp(regionCfg.MaxTranslationMeters, 0f, 0.12f) * MathF.Min(1.5f, globalIntensity);

        var omega = baseOmega * MathF.Sqrt(stiffness);
        var omegaSq = omega * omega;
        var zeta = Math.Clamp(baseZeta * damping, 0.08f, 2.5f);
        var twoZetaOmega = 2f * zeta * omega;

        // Inertial force (-a_anchor) + gravity sag force transformed into parent-local frame.
        // Scale inertial response gently by 1/worldScale so displacement stays proportional in local rest meters.
        var invScale = 1f / MathF.Max(1e-3f, worldScale);
        var fInertialLocal = -Vector3.Transform(inertialAccelWorld, invParentWorldRot) * (bounce * globalIntensity * 0.85f * invScale);
        var fGravityLocal = Vector3.Transform(new Vector3(0f, -StandardGravity, 0f), invParentWorldRot) * (gravitySag * globalIntensity * 0.28f);

        // Elliptical anatomical semi-axes (local meters): asymmetric sag/compression & tighter lateral bounds.
        var rOut = MathF.Max(0.002f, maxTrans * 0.65f);
        var rIn = MathF.Max(0.003f, maxTrans * 1.18f);
        var rUp = MathF.Max(0.002f, maxTrans * 0.85f);
        var rDown = MathF.Max(0.003f, maxTrans * 1.12f);
        var rLat = MathF.Max(0.002f, maxTrans * GetLateralRatio(region));

        var maxCompression = 0f;
        var hadContact = false;
        var safeRadius = MathF.Max(0.02f, tissueRadiusWorld);

        for (var sub = 0; sub < SubStepsPerFrame; sub++)
        {
            var springAccel = (-omegaSq * dLocal) - (twoZetaOmega * vLocal);
            vLocal += (springAccel + fInertialLocal + fGravityLocal) * subDt;
            dLocal += vLocal * subDt;

            // Collider compression (self arms, scene props/chairs, and other characters' limbs/bodies).
            if (compressionStrength > 1e-4f)
            {
                var subCompression = ResolveColliderCompression(
                    ref dLocal,
                    ref vLocal,
                    restMassWorld,
                    parentWorldRot,
                    invParentWorldRot,
                    safeRadius,
                    worldScale,
                    compressionStrength,
                    bounce,
                    selfCapsules,
                    externalCapsules,
                    propBoxes,
                    out var touched);

                if (touched)
                    hadContact = true;
                if (subCompression > maxCompression)
                    maxCompression = subCompression;
            }

            // Clamp smoothly inside anatomical ellipsoid so soft-tissue never detaches or clips wildly.
            EnforceEllipticalBounds(ref dLocal, ref vLocal, outwardLocal, upLocal, lateralLocal, rOut, rIn, rUp, rDown, rLat);
        }

        return (dLocal, vLocal, Math.Clamp(maxCompression, 0f, 1f), hadContact);
    }

    private static float ResolveColliderCompression(
        ref Vector3 dLocal,
        ref Vector3 vLocal,
        Vector3 restMassWorld,
        Quaternion parentWorldRot,
        Quaternion invParentWorldRot,
        float tissueRadiusWorld,
        float worldScale,
        float compressionStrength,
        float bounce,
        IReadOnlyList<SoftTissueCapsuleCollider> selfCapsules,
        IReadOnlyList<SoftTissueCapsuleCollider> externalCapsules,
        IReadOnlyList<RagdollOrientedBoxCollider> propBoxes,
        out bool touched)
    {
        var localTouched = false;
        var totalCompression = 0f;
        var invScale = 1f / MathF.Max(1e-3f, worldScale);
        var pushFactor = Math.Clamp(0.65f * compressionStrength, 0.1f, 1.0f);

        static void ApplyContactPush(
            Vector3 pushNormalWorld,
            float penetrationWorld,
            Quaternion invParentRot,
            float invScl,
            float pFactor,
            float bnc,
            float radiusW,
            float compStr,
            ref Vector3 dispLocal,
            ref Vector3 velLocal,
            ref bool didTouch,
            ref float accumCompression)
        {
            if (penetrationWorld <= 1e-5f)
                return;

            didTouch = true;
            var normalLocal = SafeNormalize(Vector3.Transform(pushNormalWorld, invParentRot), Vector3.UnitZ);
            var pushLocal = (penetrationWorld * invScl) * pFactor;
            dispLocal += normalLocal * pushLocal;

            // Damp inward velocity and add subtle elastic rebound.
            var vn = Vector3.Dot(velLocal, normalLocal);
            if (vn < 0f)
            {
                var restitution = Math.Clamp(0.18f * bnc, 0f, 0.45f);
                velLocal -= normalLocal * ((1f + restitution) * vn);
            }

            accumCompression += (penetrationWorld / radiusW) * compStr;
        }

        // 1. Self-body arm/hand capsules.
        for (var i = 0; i < selfCapsules.Count; i++)
        {
            var cap = selfCapsules[i];
            var curWorld = restMassWorld + Vector3.Transform(dLocal * worldScale, parentWorldRot);
            var closest = ClosestPointOnSegment(curWorld, cap.PointA, cap.PointB);
            var diff = curWorld - closest;
            var distSq = diff.LengthSquared();
            var minDist = tissueRadiusWorld + cap.Radius;
            if (distSq < minDist * minDist)
            {
                var dist = MathF.Sqrt(MathF.Max(1e-10f, distSq));
                var normal = dist > 1e-5f ? diff / dist : Vector3.UnitY;
                ApplyContactPush(normal, minDist - dist, invParentWorldRot, invScale, pushFactor, bounce, tissueRadiusWorld, compressionStrength, ref dLocal, ref vLocal, ref localTouched, ref totalCompression);
            }
        }

        // 2. Other characters' body/limb capsules (Step 4.1 contacts, hugs, shoves).
        for (var i = 0; i < externalCapsules.Count; i++)
        {
            var cap = externalCapsules[i];
            var curWorld = restMassWorld + Vector3.Transform(dLocal * worldScale, parentWorldRot);
            var closest = ClosestPointOnSegment(curWorld, cap.PointA, cap.PointB);
            var diff = curWorld - closest;
            var distSq = diff.LengthSquared();
            var minDist = tissueRadiusWorld + cap.Radius;
            if (distSq < minDist * minDist)
            {
                var dist = MathF.Sqrt(MathF.Max(1e-10f, distSq));
                var normal = dist > 1e-5f ? diff / dist : Vector3.UnitY;
                ApplyContactPush(normal, minDist - dist, invParentWorldRot, invScale, pushFactor, bounce, tissueRadiusWorld, compressionStrength, ref dLocal, ref vLocal, ref localTouched, ref totalCompression);
            }
        }

        // 3. Scene props / chairs / tables oriented boxes.
        for (var i = 0; i < propBoxes.Count; i++)
        {
            var box = propBoxes[i];
            var curWorld = restMassWorld + Vector3.Transform(dLocal * worldScale, parentWorldRot);
            var invBoxRot = Quaternion.Conjugate(box.Rotation);
            var rel = Vector3.Transform(curWorld - box.Center, invBoxRot);
            var clamped = new Vector3(
                Math.Clamp(rel.X, -box.HalfExtents.X, box.HalfExtents.X),
                Math.Clamp(rel.Y, -box.HalfExtents.Y, box.HalfExtents.Y),
                Math.Clamp(rel.Z, -box.HalfExtents.Z, box.HalfExtents.Z));

            var delta = rel - clamped;
            var distSq = delta.LengthSquared();
            if (distSq < tissueRadiusWorld * tissueRadiusWorld)
            {
                Vector3 localNormal;
                float penetration;
                if (distSq > 1e-10f)
                {
                    var dist = MathF.Sqrt(distSq);
                    localNormal = delta / dist;
                    penetration = tissueRadiusWorld - dist;
                }
                else
                {
                    // Center is inside box: push out along nearest face.
                    var dx = box.HalfExtents.X - MathF.Abs(rel.X);
                    var dy = box.HalfExtents.Y - MathF.Abs(rel.Y);
                    var dz = box.HalfExtents.Z - MathF.Abs(rel.Z);
                    if (dy <= dx && dy <= dz)
                    {
                        localNormal = new Vector3(0f, rel.Y >= 0f ? 1f : -1f, 0f);
                        penetration = dy + tissueRadiusWorld;
                    }
                    else if (dx <= dz)
                    {
                        localNormal = new Vector3(rel.X >= 0f ? 1f : -1f, 0f, 0f);
                        penetration = dx + tissueRadiusWorld;
                    }
                    else
                    {
                        localNormal = new Vector3(0f, 0f, rel.Z >= 0f ? 1f : -1f);
                        penetration = dz + tissueRadiusWorld;
                    }
                }

                var worldNormal = SafeNormalize(Vector3.Transform(localNormal, box.Rotation), Vector3.UnitY);
                ApplyContactPush(worldNormal, penetration, invParentWorldRot, invScale, pushFactor, bounce, tissueRadiusWorld, compressionStrength, ref dLocal, ref vLocal, ref localTouched, ref totalCompression);
            }
        }

        touched = localTouched;
        return Math.Clamp(totalCompression, 0f, 1f);
    }

    private static void EnforceEllipticalBounds(
        ref Vector3 dLocal,
        ref Vector3 vLocal,
        Vector3 outward,
        Vector3 up,
        Vector3 lateral,
        float rOut,
        float rIn,
        float rUp,
        float rDown,
        float rLat)
    {
        var cOut = Vector3.Dot(dLocal, outward);
        var cUp = Vector3.Dot(dLocal, up);
        var cLat = Vector3.Dot(dLocal, lateral);

        var limOut = cOut >= 0f ? rOut : rIn;
        var limUp = cUp >= 0f ? rUp : rDown;
        var limLat = rLat;

        var nx = cOut / limOut;
        var ny = cUp / limUp;
        var nz = cLat / limLat;
        var normSq = (nx * nx) + (ny * ny) + (nz * nz);
        if (normSq <= 1f)
            return;

        var invNorm = 1f / MathF.Sqrt(normSq);
        cOut *= invNorm;
        cUp *= invNorm;
        cLat *= invNorm;
        dLocal = (outward * cOut) + (up * cUp) + (lateral * cLat);

        // Remove outward velocity component along the ellipsoid normal to prevent boundary chatter.
        var grad = (outward * (cOut / (limOut * limOut))) +
                   (up * (cUp / (limUp * limUp))) +
                   (lateral * (cLat / (limLat * limLat)));
        var gradUnit = SafeNormalize(grad, outward);
        var vOutward = Vector3.Dot(vLocal, gradUnit);
        if (vOutward > 0f)
            vLocal -= gradUnit * (vOutward * 1.15f);
    }

    private static (Vector3 LocalPos, Quaternion LocalRot, Vector3 LocalScale) ComputeBonePoseFromDisplacement(
        RuntimeBoneNode node,
        SoftTissueRegionSettings regionCfg,
        Vector3 animLocalPos,
        Quaternion animLocalRot,
        Vector3 animLocalScale,
        Vector3 dLocal,
        float compression,
        float globalIntensity)
    {
        var lever = node.RestLeverLocal;
        var leverLen = MathF.Max(0.035f, lever.Length());
        var restDir = lever / leverLen;

        // 1. Rotational deflection with elliptical angular limit cone.
        var maxVertRad = Math.Clamp(regionCfg.MaxAngleDegrees, 0f, 45f) * (MathF.PI / 180f) * MathF.Min(1.35f, globalIntensity);
        var maxHorizRad = maxVertRad * GetLateralRatio(node.Definition.Region);

        var cUp = Vector3.Dot(dLocal, node.UpLocal);
        var cLat = Vector3.Dot(dLocal, node.LateralLocal);
        var cOut = Vector3.Dot(dLocal, node.OutwardLocal);

        var rawAngUp = MathF.Atan2(cUp, MathF.Max(0.025f, leverLen + (cOut * 0.4f)));
        var rawAngLat = MathF.Atan2(cLat, MathF.Max(0.025f, leverLen + (cOut * 0.4f)));

        if (maxVertRad > 1e-4f && maxHorizRad > 1e-4f)
        {
            var eAngSq = ((rawAngUp / maxVertRad) * (rawAngUp / maxVertRad)) +
                         ((rawAngLat / maxHorizRad) * (rawAngLat / maxHorizRad));
            if (eAngSq > 1f)
            {
                var invE = 1f / MathF.Sqrt(eAngSq);
                rawAngUp *= invE;
                rawAngLat *= invE;
            }
        }
        else
        {
            rawAngUp = 0f;
            rawAngLat = 0f;
        }

        var targetDir = SafeNormalize(
            (restDir * MathF.Cos(MathF.Sqrt((rawAngUp * rawAngUp) + (rawAngLat * rawAngLat)))) +
            (node.UpLocal * MathF.Sin(rawAngUp)) +
            (node.LateralLocal * MathF.Sin(rawAngLat)),
            restDir);

        var deltaRot = SpringBoneSolver.FromToRotation(restDir, targetDir);
        var solvedLocalRot = Quaternion.Normalize(deltaRot * animLocalRot);

        // 2. Subtle translational shift (inward compression + gentle jiggle translation).
        var maxTrans = Math.Clamp(regionCfg.MaxTranslationMeters, 0f, 0.12f) * MathF.Min(1.35f, globalIntensity);
        var transVec = (node.OutwardLocal * (cOut * 0.65f)) +
                       (node.UpLocal * (cUp * 0.35f)) +
                       (node.LateralLocal * (cLat * 0.30f));
        var transLenSq = transVec.LengthSquared();
        if (transLenSq > maxTrans * maxTrans && maxTrans > 1e-6f)
            transVec = Vector3.Normalize(transVec) * maxTrans;
        var solvedLocalPos = animLocalPos + transVec;

        // 3. Volume-preserving squash-and-stretch scale.
        var squashStrength = Math.Clamp(regionCfg.SquashStretch, 0f, 2f) * globalIntensity;
        var solvedLocalScale = animLocalScale;
        if (squashStrength > 1e-4f)
        {
            var radius = MathF.Max(0.03f, node.Definition.EstimatedRadiusMeters);
            var stretchStrain = ((cOut / radius) * 0.24f) - (compression * 0.28f) - (MathF.Abs(cUp / radius) * 0.06f);
            var primaryDelta = Math.Clamp(stretchStrain * squashStrength, -0.22f, 0.18f);
            var sPrimary = Math.Clamp(1.0f + primaryDelta, 0.78f, 1.22f);
            var sOrtho = Math.Clamp(1.0f / MathF.Sqrt(sPrimary), 0.82f, 1.22f);

            // Distribute primary vs orthogonal scale along bone's local outward axis cleanly.
            var ax = node.BoneLocalOutward;
            var wx = ax.X * ax.X;
            var wy = ax.Y * ax.Y;
            var wz = ax.Z * ax.Z;
            var scaleMod = new Vector3(
                (sPrimary * wx) + (sOrtho * (1f - wx)),
                (sPrimary * wy) + (sOrtho * (1f - wy)),
                (sPrimary * wz) + (sOrtho * (1f - wz)));

            solvedLocalScale = new Vector3(
                animLocalScale.X * scaleMod.X,
                animLocalScale.Y * scaleMod.Y,
                animLocalScale.Z * scaleMod.Z);
        }

        return (solvedLocalPos, solvedLocalRot, solvedLocalScale);
    }

    private static (float Omega, float Zeta) GetBaseOscillatorConstants(SoftTissueRegion region, int chainDepth)
    {
        var (freqHz, zeta) = region switch
        {
            SoftTissueRegion.Breasts => (3.15f, 0.28f),
            SoftTissueRegion.Glutes => (3.95f, 0.36f),
            SoftTissueRegion.Belly => (3.45f, 0.34f),
            SoftTissueRegion.Thighs => (4.40f, 0.42f),
            _ => (3.60f, 0.34f)
        };

        // Deeper chain joints (e.g., Bust2) oscillate slightly looser for natural wave lag.
        if (chainDepth > 0)
        {
            freqHz *= MathF.Pow(0.90f, chainDepth);
            zeta *= MathF.Pow(0.92f, chainDepth);
        }

        return (2f * MathF.PI * freqHz, zeta);
    }

    private static float GetLateralRatio(SoftTissueRegion region) => region switch
    {
        SoftTissueRegion.Breasts => 0.72f,
        SoftTissueRegion.Glutes => 0.80f,
        SoftTissueRegion.Belly => 0.65f,
        SoftTissueRegion.Thighs => 0.75f,
        _ => 0.75f
    };

    private static Vector3 GetDefaultOutwardDirectionWorld(
        SoftTissueRegion region,
        SoftTissueSide side,
        Vector3 charLeft,
        Vector3 charUp,
        Vector3 charForward)
    {
        var sideSign = side switch
        {
            SoftTissueSide.Left => 1f,
            SoftTissueSide.Right => -1f,
            _ => 0f
        };

        return region switch
        {
            SoftTissueRegion.Breasts => SafeNormalize(charForward + (charLeft * (0.16f * sideSign)) - (charUp * 0.08f), charForward),
            SoftTissueRegion.Glutes => SafeNormalize(-charForward + (charLeft * (0.18f * sideSign)) - (charUp * 0.06f), -charForward),
            SoftTissueRegion.Belly => SafeNormalize(charForward - (charUp * 0.05f), charForward),
            SoftTissueRegion.Thighs => SafeNormalize((charLeft * (0.65f * sideSign)) + (charForward * 0.55f), charForward),
            _ => charForward
        };
    }

    private static Vector3 ClosestPointOnSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        var ab = b - a;
        var lenSq = ab.LengthSquared();
        if (lenSq <= 1e-10f)
            return a;

        var t = Math.Clamp(Vector3.Dot(p - a, ab) / lenSq, 0f, 1f);
        return a + (ab * t);
    }

    private static Vector3 SafeNormalize(Vector3 v, Vector3 fallback)
    {
        var lenSq = v.LengthSquared();
        if (!float.IsFinite(lenSq) || lenSq <= 1e-10f)
            return fallback;

        return v / MathF.Sqrt(lenSq);
    }

    private static bool IsFinite(Vector3 v) =>
        float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    private sealed class RuntimeBoneNode(
        SoftTissueBoneNodeDefinition definition,
        Vector3 restLeverLocal,
        Vector3 outwardLocal,
        Vector3 upLocal,
        Vector3 lateralLocal,
        Vector3 boneLocalOutward,
        float baseOmega,
        float baseZeta)
    {
        public SoftTissueBoneNodeDefinition Definition { get; } = definition;
        public Vector3 RestLeverLocal { get; } = restLeverLocal;
        public Vector3 OutwardLocal { get; } = outwardLocal;
        public Vector3 UpLocal { get; } = upLocal;
        public Vector3 LateralLocal { get; } = lateralLocal;
        public Vector3 BoneLocalOutward { get; } = boneLocalOutward;
        public float BaseOmega { get; } = baseOmega;
        public float BaseZeta { get; } = baseZeta;

        public Vector3 PrevRestMassWorld;
        public Vector3 PrevRestVelocityWorld;
        public Vector3 DisplacementLocal;
        public Vector3 VelocityLocal;
        public float Compression;

        public Vector3 LastSolvedLocalPosition;
        public Quaternion LastSolvedLocalRotation;
        public Vector3 LastSolvedLocalScale;
    }

    private sealed class RuntimeVirtualZone(
        SoftTissueVirtualZoneDefinition definition,
        Vector3 outwardLocal,
        Vector3 upLocal,
        Vector3 lateralLocal,
        float baseOmega,
        float baseZeta)
    {
        public SoftTissueVirtualZoneDefinition Definition { get; } = definition;
        public Vector3 OutwardLocal { get; } = outwardLocal;
        public Vector3 UpLocal { get; } = upLocal;
        public Vector3 LateralLocal { get; } = lateralLocal;
        public float BaseOmega { get; } = baseOmega;
        public float BaseZeta { get; } = baseZeta;

        public Vector3 PrevRestMassWorld;
        public Vector3 PrevRestVelocityWorld;
        public Vector3 DisplacementLocal;
        public Vector3 VelocityLocal;
        public float Compression;
    }
}
