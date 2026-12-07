using System;
using System.Collections.Generic;
using System.Numerics;

namespace ModularRender.Core.Physics;

/// <summary>
/// Engine-agnostic skeleton query &amp; pose interface allowing <see cref="SpringBoneSolver"/>
/// to run deterministically both inside Godot 4 (<c>Skeleton3D</c>) and inside pure-C# xUnit tests.
/// </summary>
public interface ISpringBoneSkeletonAdapter
{
    int FindBone(string boneName);
    int GetBoneParent(int boneIndex);
    IReadOnlyList<int> GetBoneChildren(int boneIndex);
    Vector3 GetBoneLocalRestPosition(int boneIndex);
    Quaternion GetBoneLocalRestRotation(int boneIndex);
    Quaternion GetBoneLocalPoseRotation(int boneIndex);
    Vector3 GetBoneWorldPosition(int boneIndex);
    Quaternion GetBoneWorldRotation(int boneIndex);
    Vector3 GetRootWorldPosition();
    Quaternion GetRootWorldRotation();
    float GetWorldScale();
    void SetBoneLocalPoseRotation(int boneIndex, Quaternion localRotation);
}

/// <summary>
/// Pure-C# deterministic Verlet SpringBone solver aligned with the VRM 1.0 (<c>VRMC_springBone</c>)
/// specification, supporting sphere &amp; capsule colliders, center-space inertia, deterministic wind,
/// and direct frame baking into <see cref="BakedBonePoseCache"/>.
/// </summary>
public sealed class SpringBoneSolver
{
    private const float DefaultVirtualTailLength = 0.07f;

    private readonly List<RuntimeChain> _chains = [];
    private readonly List<RuntimeCollider> _colliders = [];
    private readonly List<string> _simulatedBoneNames = [];
    private readonly Dictionary<int, int> _boneIndexToSlot = [];

    public IReadOnlyList<string> SimulatedBoneNames => _simulatedBoneNames;
    public int ChainCount => _chains.Count;
    public int ColliderCount => _colliders.Count;
    public bool HasActiveJoints => _simulatedBoneNames.Count > 0;

    /// <summary>
    /// Binds a <see cref="SecondaryMotionRigDefinition"/> to <paramref name="skeleton"/> using the
    /// skeleton's current pose as initial tail positions.
    /// </summary>
    public void Initialize(
        SecondaryMotionRigDefinition rig,
        ISpringBoneSkeletonAdapter skeleton,
        IReadOnlyCollection<string>? disabledChains = null)
    {
        ArgumentNullException.ThrowIfNull(rig);
        ArgumentNullException.ThrowIfNull(skeleton);

        _chains.Clear();
        _colliders.Clear();
        _simulatedBoneNames.Clear();
        _boneIndexToSlot.Clear();

        if (!rig.HasSimulationData)
            return;

        HashSet<string>? disabledSet = null;
        if (disabledChains is { Count: > 0 })
        {
            disabledSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in disabledChains)
            {
                if (!string.IsNullOrWhiteSpace(name))
                    disabledSet.Add(name.Trim());
            }
        }

        // 1. Bind colliders grouped by GroupId
        var colliderIndicesByGroup = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        foreach (var colDef in rig.Colliders)
        {
            var boneIdx = skeleton.FindBone(colDef.BoneName);
            if (boneIdx < 0 || colDef.Radius <= 0f)
                continue;

            var colIndex = _colliders.Count;
            _colliders.Add(new RuntimeCollider(
                boneIdx,
                colDef.Shape,
                colDef.LocalOffset,
                colDef.LocalTailOffset,
                colDef.Radius));

            if (!colliderIndicesByGroup.TryGetValue(colDef.GroupId, out var list))
            {
                list = [];
                colliderIndicesByGroup[colDef.GroupId] = list;
            }

            list.Add(colIndex);
        }

        // 2. Bind spring chains and compute local tail vectors + lengths from rest hierarchy
        var worldScale = MathF.Max(1e-3f, skeleton.GetWorldScale());

        static int[] ResolveColliderIndices(
            IReadOnlyList<string> groupIds,
            Dictionary<string, List<int>> map)
        {
            if (groupIds.Count == 0)
                return [];

            var resolved = new List<int>();
            var seen = new HashSet<int>();
            for (var g = 0; g < groupIds.Count; g++)
            {
                if (map.TryGetValue(groupIds[g], out var indices))
                {
                    for (var k = 0; k < indices.Count; k++)
                    {
                        if (seen.Add(indices[k]))
                            resolved.Add(indices[k]);
                    }
                }
            }

            return resolved.ToArray();
        }

        foreach (var chainDef in rig.Chains)
        {
            if (chainDef.Joints.Count == 0)
                continue;
            if (disabledSet is not null && disabledSet.Contains(chainDef.Name))
                continue;

            var centerBoneIdx = !string.IsNullOrWhiteSpace(chainDef.CenterBoneName)
                ? skeleton.FindBone(chainDef.CenterBoneName)
                : -1;

            var chainColliderIndices = ResolveColliderIndices(chainDef.ColliderGroupIds, colliderIndicesByGroup);

            var runtimeJoints = new List<RuntimeJoint>(chainDef.Joints.Count);
            for (var j = 0; j < chainDef.Joints.Count; j++)
            {
                var jointDef = chainDef.Joints[j];
                var boneIdx = skeleton.FindBone(jointDef.BoneName);
                if (boneIdx < 0)
                    continue;

                var parentIdx = skeleton.GetBoneParent(boneIdx);
                var (tailDirLocal, tailLenLocal) = ComputeLocalTailAxis(chainDef.Joints, j, boneIdx, skeleton);

                var headWorld = skeleton.GetBoneWorldPosition(boneIdx);
                var boneWorldRot = skeleton.GetBoneWorldRotation(boneIdx);
                var worldLen = MathF.Max(1e-4f, tailLenLocal * worldScale);
                var initialTailWorld = headWorld + (Vector3.Transform(tailDirLocal, boneWorldRot) * worldLen);

                var storedTail = WorldToCenterSpace(initialTailWorld, centerBoneIdx, skeleton);

                if (!_boneIndexToSlot.TryGetValue(boneIdx, out var slot))
                {
                    slot = _simulatedBoneNames.Count;
                    _boneIndexToSlot[boneIdx] = slot;
                    _simulatedBoneNames.Add(jointDef.BoneName);
                }

                var jointColliders = jointDef.ColliderGroupIds is not null
                    ? ResolveColliderIndices(jointDef.ColliderGroupIds, colliderIndicesByGroup)
                    : chainColliderIndices;

                runtimeJoints.Add(new RuntimeJoint(
                    boneIdx,
                    parentIdx,
                    slot,
                    tailDirLocal,
                    tailLenLocal,
                    jointDef.HitRadius,
                    jointDef.Stiffness,
                    jointDef.DragForce,
                    jointDef.GravityPower,
                    jointDef.GravityDirection,
                    jointDef.MaxAngleRadians,
                    jointColliders)
                {
                    CurrentTail = storedTail,
                    PrevTail = storedTail
                });
            }

            if (runtimeJoints.Count > 0)
            {
                _chains.Add(new RuntimeChain(
                    chainDef.Name,
                    centerBoneIdx,
                    runtimeJoints.ToArray()));
            }
        }
    }

    /// <summary>
    /// Resets all joint tails cleanly to match the skeleton's current posed configuration.
    /// </summary>
    public void ResetStateToCurrentPose(ISpringBoneSkeletonAdapter skeleton)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        var worldScale = MathF.Max(1e-3f, skeleton.GetWorldScale());

        for (var c = 0; c < _chains.Count; c++)
        {
            var chain = _chains[c];
            for (var j = 0; j < chain.Joints.Length; j++)
            {
                var joint = chain.Joints[j];
                var headWorld = skeleton.GetBoneWorldPosition(joint.BoneIndex);
                var boneWorldRot = skeleton.GetBoneWorldRotation(joint.BoneIndex);
                var worldLen = MathF.Max(1e-4f, joint.LocalBoneLength * worldScale);
                var tailWorld = headWorld + (Vector3.Transform(joint.LocalTailDirection, boneWorldRot) * worldLen);
                var stored = WorldToCenterSpace(tailWorld, chain.CenterBoneIndex, skeleton);
                joint.CurrentTail = stored;
                joint.PrevTail = stored;
            }
        }
    }

    /// <summary>
    /// Advances all spring chains by a single deterministic fixed timestep <paramref name="deltaTime"/>,
    /// mutates <paramref name="skeleton"/> with the solved local bone rotations, and optionally writes
    /// the solved rotations into <paramref name="outSlotRotations"/>.
    /// </summary>
    public void Step(
        ISpringBoneSkeletonAdapter skeleton,
        SecondaryMotionSettings settings,
        float deltaTime,
        float timeSeconds,
        Span<Quaternion> outSlotRotations = default,
        Func<string, bool>? isChainActive = null)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        ArgumentNullException.ThrowIfNull(settings);

        if (_chains.Count == 0 || !float.IsFinite(deltaTime) || deltaTime <= 1e-6f)
            return;

        var dt = Math.Clamp(deltaTime, 1e-5f, 0.05f);
        var worldScale = MathF.Max(1e-3f, skeleton.GetWorldScale());
        var stiffnessScale = Math.Clamp(settings.StiffnessScale, 0f, 5f);
        var gravityScale = Math.Clamp(settings.GravityScale, 0f, 5f);
        var dragScale = Math.Clamp(settings.DragScale, 0.05f, 5f);
        var baseWind = new Vector3(settings.WindVelocity.X, settings.WindVelocity.Y, settings.WindVelocity.Z);
        var turbulence = Math.Clamp(settings.WindTurbulence, 0f, 5f);

        // Precompute collider world positions once per substep.
        var colCount = _colliders.Count;
        Span<Vector3> colHeadWorld = colCount <= 128 ? stackalloc Vector3[colCount] : new Vector3[colCount];
        Span<Vector3> colTailWorld = colCount <= 128 ? stackalloc Vector3[colCount] : new Vector3[colCount];
        Span<float> colRadiusWorld = colCount <= 128 ? stackalloc float[colCount] : new float[colCount];

        for (var i = 0; i < colCount; i++)
        {
            var col = _colliders[i];
            var bonePos = skeleton.GetBoneWorldPosition(col.BoneIndex);
            var boneRot = skeleton.GetBoneWorldRotation(col.BoneIndex);
            colHeadWorld[i] = bonePos + Vector3.Transform(col.LocalOffset * worldScale, boneRot);
            colTailWorld[i] = col.Shape == SpringColliderShape.Capsule
                ? bonePos + Vector3.Transform(col.LocalTailOffset * worldScale, boneRot)
                : colHeadWorld[i];
            colRadiusWorld[i] = col.Radius * worldScale;
        }

        for (var c = 0; c < _chains.Count; c++)
        {
            var chain = _chains[c];
            var centerIdx = chain.CenterBoneIndex;
            var joints = chain.Joints;

            if (isChainActive is not null && !isChainActive(chain.Name))
            {
                // Chain is disabled at this timestamp: keep exact animated pose and track rest tails
                // so re-enabling it at a later cue starts smoothly with zero pop.
                for (var j = 0; j < joints.Length; j++)
                {
                    var joint = joints[j];
                    var animLocalRot = skeleton.GetBoneLocalPoseRotation(joint.BoneIndex);
                    var parentWorldRot = joint.ParentBoneIndex >= 0
                        ? skeleton.GetBoneWorldRotation(joint.ParentBoneIndex)
                        : skeleton.GetRootWorldRotation();
                    var headWorld = skeleton.GetBoneWorldPosition(joint.BoneIndex);
                    var worldLen = MathF.Max(1e-4f, joint.LocalBoneLength * worldScale);
                    var targetWorldRot = Quaternion.Normalize(parentWorldRot * animLocalRot);
                    var targetDirWorld = SafeNormalize(Vector3.Transform(joint.LocalTailDirection, targetWorldRot), Vector3.UnitY * -1f);

                    skeleton.SetBoneLocalPoseRotation(joint.BoneIndex, animLocalRot);
                    if (outSlotRotations.Length > joint.SlotIndex)
                        outSlotRotations[joint.SlotIndex] = animLocalRot;

                    var restTailStored = WorldToCenterSpace(headWorld + (targetDirWorld * worldLen), centerIdx, skeleton);
                    joint.PrevTail = restTailStored;
                    joint.CurrentTail = restTailStored;
                }

                continue;
            }

            for (var j = 0; j < joints.Length; j++)
            {
                var joint = joints[j];

                // Capture animated local rotation BEFORE applying spring override.
                var animLocalRot = skeleton.GetBoneLocalPoseRotation(joint.BoneIndex);
                var parentWorldRot = joint.ParentBoneIndex >= 0
                    ? skeleton.GetBoneWorldRotation(joint.ParentBoneIndex)
                    : skeleton.GetRootWorldRotation();
                var headWorld = skeleton.GetBoneWorldPosition(joint.BoneIndex);
                var worldLen = MathF.Max(1e-4f, joint.LocalBoneLength * worldScale);

                var currentTailWorld = CenterSpaceToWorld(joint.CurrentTail, centerIdx, skeleton);
                var prevTailWorld = CenterSpaceToWorld(joint.PrevTail, centerIdx, skeleton);

                var targetWorldRot = Quaternion.Normalize(parentWorldRot * animLocalRot);
                var targetDirWorld = SafeNormalize(Vector3.Transform(joint.LocalTailDirection, targetWorldRot), Vector3.UnitY * -1f);

                // Rotationally locked joint (e.g. MMD 0-deg angular limit on ear base, collar, or rigid anchor)
                if (joint.MaxAngleRadians is float lockedLimit && lockedLimit <= 1e-4f)
                {
                    var lockedTailWorld = headWorld + (targetDirWorld * worldLen);
                    skeleton.SetBoneLocalPoseRotation(joint.BoneIndex, animLocalRot);
                    if (outSlotRotations.Length > joint.SlotIndex)
                        outSlotRotations[joint.SlotIndex] = animLocalRot;

                    var lockedStored = WorldToCenterSpace(lockedTailWorld, centerIdx, skeleton);
                    joint.PrevTail = lockedStored;
                    joint.CurrentTail = lockedStored;
                    continue;
                }

                // Verlet integration: inertia + stiffness restoration + gravity + deterministic wind
                var drag = Math.Clamp(joint.DragForce * dragScale, 0.01f, 0.99f);
                var inertia = (currentTailWorld - prevTailWorld) * (1f - drag);
                var stiffnessForce = targetDirWorld * (joint.Stiffness * stiffnessScale * dt * worldScale);

                var wind = baseWind;
                if (turbulence > 1e-4f)
                {
                    var phase = (timeSeconds * 3.1f) + (c * 1.37f) + (j * 0.79f);
                    wind += new Vector3(
                        MathF.Sin(phase) * 0.65f + MathF.Cos(phase * 1.73f) * 0.35f,
                        MathF.Sin(phase * 0.87f + 0.5f) * 0.25f,
                        MathF.Cos(phase * 1.19f) * 0.65f + MathF.Sin(phase * 2.11f) * 0.35f) * turbulence;
                }

                var gravityForce = joint.GravityDirection * (joint.GravityPower * gravityScale);
                var externalForce = (gravityForce + wind) * (dt * worldScale);

                var nextTailWorld = currentTailWorld + inertia + stiffnessForce + externalForce;

                // Enforce constant bone length
                var rawDir = nextTailWorld - headWorld;
                nextTailWorld = headWorld + (SafeNormalize(rawDir, targetDirWorld) * worldLen);

                // Resolve sphere & capsule colliders linked to this joint
                var hitRadiusWorld = joint.HitRadius * worldScale;
                var jointCols = joint.ColliderIndices;
                for (var ci = 0; ci < jointCols.Length; ci++)
                {
                    var colIdx = jointCols[ci];
                    var col = _colliders[colIdx];
                    var combinedRadius = colRadiusWorld[colIdx] + hitRadiusWorld;
                    var combinedRadiusSq = combinedRadius * combinedRadius;

                    Vector3 closestCenter;
                    if (col.Shape == SpringColliderShape.Capsule)
                    {
                        closestCenter = ClosestPointOnSegment(nextTailWorld, colHeadWorld[colIdx], colTailWorld[colIdx]);
                    }
                    else
                    {
                        closestCenter = colHeadWorld[colIdx];
                    }

                    var fromCol = nextTailWorld - closestCenter;
                    var distSq = fromCol.LengthSquared();
                    if (distSq < combinedRadiusSq)
                    {
                        var pushDir = distSq > 1e-10f
                            ? Vector3.Normalize(fromCol)
                            : SafeNormalize(nextTailWorld - headWorld, Vector3.UnitY);
                        nextTailWorld = closestCenter + (pushDir * combinedRadius);
                        nextTailWorld = headWorld + (SafeNormalize(nextTailWorld - headWorld, targetDirWorld) * worldLen);
                    }
                }

                // Compute minimal swing rotation aligning targetDirWorld -> solvedDirWorld,
                // clamping strictly inside MaxAngleRadians (when specified) so joints never flip or explode.
                var solvedDirWorld = SafeNormalize(nextTailWorld - headWorld, targetDirWorld);
                if (joint.MaxAngleRadians is float maxAngle && maxAngle > 0f && maxAngle < MathF.PI)
                {
                    var cosLimit = MathF.Cos(maxAngle);
                    var dot = Math.Clamp(Vector3.Dot(targetDirWorld, solvedDirWorld), -1f, 1f);
                    if (dot < cosLimit)
                    {
                        var perp = solvedDirWorld - (targetDirWorld * dot);
                        var perpLenSq = perp.LengthSquared();
                        solvedDirWorld = perpLenSq > 1e-10f
                            ? Vector3.Normalize((targetDirWorld * cosLimit) + ((perp / MathF.Sqrt(perpLenSq)) * MathF.Sin(maxAngle)))
                            : targetDirWorld;
                        nextTailWorld = headWorld + (solvedDirWorld * worldLen);
                    }
                }

                var worldDelta = FromToRotation(targetDirWorld, solvedDirWorld);
                var solvedWorldRot = Quaternion.Normalize(worldDelta * targetWorldRot);
                var solvedLocalRot = Quaternion.Normalize(Quaternion.Inverse(parentWorldRot) * solvedWorldRot);

                // Commit to skeleton immediately so child joints inherit updated parent transform
                skeleton.SetBoneLocalPoseRotation(joint.BoneIndex, solvedLocalRot);

                if (outSlotRotations.Length > joint.SlotIndex)
                    outSlotRotations[joint.SlotIndex] = solvedLocalRot;

                joint.PrevTail = WorldToCenterSpace(currentTailWorld, centerIdx, skeleton);
                joint.CurrentTail = WorldToCenterSpace(nextTailWorld, centerIdx, skeleton);
            }
        }
    }

    /// <summary>
    /// Deterministically bakes secondary motion over <c>[0, durationSeconds]</c> (including warmup
    /// settle steps at <c>t = 0</c>) into a reusable <see cref="BakedBonePoseCache"/>.
    /// </summary>
    public BakedBonePoseCache BakeTimeline(
        string cacheKey,
        SecondaryMotionRigDefinition rig,
        ISpringBoneSkeletonAdapter skeleton,
        SecondaryMotionSettings settings,
        float durationSeconds,
        Action<float> applyAnimatedPoseAtTime,
        Func<float, string, bool>? isChainActiveAtTime = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);
        ArgumentNullException.ThrowIfNull(rig);
        ArgumentNullException.ThrowIfNull(skeleton);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(applyAnimatedPoseAtTime);

        var simFps = Math.Clamp(settings.SimulationFps, 15, 240);
        var dt = 1f / simFps;
        var clampedDuration = MathF.Max(0f, float.IsFinite(durationSeconds) ? durationSeconds : 0f);
        var frameCount = Math.Max(1, (int)MathF.Ceiling(clampedDuration * simFps) + 1);

        // Pose at t=0 and initialize rest tails.
        // When timed cues control per-chain activity, initialize all chains so chains enabled mid-timeline bake smoothly.
        applyAnimatedPoseAtTime(0f);
        Initialize(rig, skeleton, isChainActiveAtTime is null ? settings.DisabledChains : null);

        if (!HasActiveJoints)
        {
            return new BakedBonePoseCache(cacheKey, simFps, 0f, 0, [], []);
        }

        var slotCount = _simulatedBoneNames.Count;
        var slotBuffer = new Quaternion[slotCount];
        for (var i = 0; i < slotCount; i++)
            slotBuffer[i] = Quaternion.Identity;

        // Deterministic warmup at t=0 so hair/cloth naturally drapes under gravity/wind before frame 0
        var warmupSteps = Math.Clamp((int)MathF.Round(MathF.Max(0f, settings.WarmupSeconds) * simFps), 0, 300);
        Func<string, bool>? warmupPredicate = isChainActiveAtTime is not null
            ? chainName => isChainActiveAtTime(0f, chainName)
            : null;
        for (var w = 0; w < warmupSteps; w++)
        {
            applyAnimatedPoseAtTime(0f);
            Step(skeleton, settings, dt, -((warmupSteps - w) * dt), slotBuffer, warmupPredicate);
        }

        var builder = new BakedBonePoseCacheBuilder(
            cacheKey,
            simFps,
            startTimeSeconds: 0f,
            frameCount,
            _simulatedBoneNames,
            includePositions: false);

        for (var frame = 0; frame < frameCount; frame++)
        {
            var t = MathF.Min(clampedDuration, frame * dt);
            applyAnimatedPoseAtTime(t);
            Func<string, bool>? framePredicate = isChainActiveAtTime is not null
                ? chainName => isChainActiveAtTime(t, chainName)
                : null;
            Step(skeleton, settings, dt, t, slotBuffer, framePredicate);

            for (var s = 0; s < slotCount; s++)
                builder.SetBoneRotation(frame, s, slotBuffer[s]);
        }

        return builder.Build();
    }

    private static (Vector3 LocalDir, float LocalLen) ComputeLocalTailAxis(
        IReadOnlyList<SpringBoneJointDefinition> chainJoints,
        int jointIdx,
        int boneIdx,
        ISpringBoneSkeletonAdapter skeleton)
    {
        // Prefer the next joint in the spring chain if it is a direct child of boneIdx.
        if (jointIdx + 1 < chainJoints.Count)
        {
            var nextBoneIdx = skeleton.FindBone(chainJoints[jointIdx + 1].BoneName);
            if (nextBoneIdx >= 0 && skeleton.GetBoneParent(nextBoneIdx) == boneIdx)
            {
                var childRestPos = skeleton.GetBoneLocalRestPosition(nextBoneIdx);
                var len = childRestPos.Length();
                if (len > 1e-4f)
                    return (childRestPos / len, len);
            }
        }

        // Otherwise check any direct skeleton child bone (e.g., tip/end bone).
        var children = skeleton.GetBoneChildren(boneIdx);
        if (children.Count > 0)
        {
            var childRestPos = skeleton.GetBoneLocalRestPosition(children[0]);
            var len = childRestPos.Length();
            if (len > 1e-4f)
                return (childRestPos / len, len);
        }

        // Leaf bone with no children: extrapolate a virtual tip along the bone's own rest offset or -Y.
        var ownRestPos = skeleton.GetBoneLocalRestPosition(boneIdx);
        if (ownRestPos.LengthSquared() > 1e-6f)
            return (Vector3.Normalize(ownRestPos), DefaultVirtualTailLength);

        return (new Vector3(0f, -1f, 0f), DefaultVirtualTailLength);
    }

    private static Vector3 WorldToCenterSpace(Vector3 worldPos, int centerBoneIdx, ISpringBoneSkeletonAdapter skeleton)
    {
        if (centerBoneIdx < 0)
            return worldPos;

        var centerPos = skeleton.GetBoneWorldPosition(centerBoneIdx);
        var centerRot = skeleton.GetBoneWorldRotation(centerBoneIdx);
        return Vector3.Transform(worldPos - centerPos, Quaternion.Inverse(centerRot));
    }

    private static Vector3 CenterSpaceToWorld(Vector3 localPos, int centerBoneIdx, ISpringBoneSkeletonAdapter skeleton)
    {
        if (centerBoneIdx < 0)
            return localPos;

        var centerPos = skeleton.GetBoneWorldPosition(centerBoneIdx);
        var centerRot = skeleton.GetBoneWorldRotation(centerBoneIdx);
        return centerPos + Vector3.Transform(localPos, centerRot);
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

    public static Quaternion FromToRotation(Vector3 fromUnit, Vector3 toUnit)
    {
        var dot = Math.Clamp(Vector3.Dot(fromUnit, toUnit), -1f, 1f);
        if (dot >= 0.999999f)
            return Quaternion.Identity;

        if (dot <= -0.999999f)
        {
            var ortho = Vector3.Cross(Vector3.UnitX, fromUnit);
            if (ortho.LengthSquared() < 1e-6f)
                ortho = Vector3.Cross(Vector3.UnitY, fromUnit);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(ortho), MathF.PI);
        }

        var axis = Vector3.Cross(fromUnit, toUnit);
        var w = MathF.Sqrt(fromUnit.LengthSquared() * toUnit.LengthSquared()) + dot;
        return Quaternion.Normalize(new Quaternion(axis.X, axis.Y, axis.Z, w));
    }

    private sealed record RuntimeCollider(
        int BoneIndex,
        SpringColliderShape Shape,
        Vector3 LocalOffset,
        Vector3 LocalTailOffset,
        float Radius);

    private sealed class RuntimeJoint(
        int boneIndex,
        int parentBoneIndex,
        int slotIndex,
        Vector3 localTailDirection,
        float localBoneLength,
        float hitRadius,
        float stiffness,
        float dragForce,
        float gravityPower,
        Vector3 gravityDirection,
        float? maxAngleRadians,
        int[] colliderIndices)
    {
        public int BoneIndex { get; } = boneIndex;
        public int ParentBoneIndex { get; } = parentBoneIndex;
        public int SlotIndex { get; } = slotIndex;
        public Vector3 LocalTailDirection { get; } = localTailDirection;
        public float LocalBoneLength { get; } = localBoneLength;
        public float HitRadius { get; } = hitRadius;
        public float Stiffness { get; } = stiffness;
        public float DragForce { get; } = dragForce;
        public float GravityPower { get; } = gravityPower;
        public Vector3 GravityDirection { get; } = gravityDirection;
        public float? MaxAngleRadians { get; } = maxAngleRadians;
        public int[] ColliderIndices { get; } = colliderIndices;
        public Vector3 CurrentTail { get; set; }
        public Vector3 PrevTail { get; set; }
    }

    private sealed record RuntimeChain(
        string Name,
        int CenterBoneIndex,
        RuntimeJoint[] Joints);
}
