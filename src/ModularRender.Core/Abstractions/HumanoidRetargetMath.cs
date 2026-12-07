using System;
using System.Collections.Generic;
using System.Numerics;

namespace ModularRender.Core.Abstractions;

/// <summary>
/// Pure-C# humanoid skeletal retargeting math converting local bone transforms across
/// arbitrary rest-pose orientations (e.g., Mixamo, Rigify, Starter Mannequin, VRM) via
/// world-space rest-pose deltas, hip-height scaling, and X-plane mirroring.
/// </summary>
public static class HumanoidRetargetMath
{
    /// <summary>
    /// Retargets a local bone rotation from a source skeleton's rest frame into a target skeleton's rest frame.
    /// When source and target rest frames match, returns <paramref name="sourceLocalRotation"/> (or its X-plane mirror).
    /// </summary>
    public static Quaternion RetargetLocalRotation(
        Quaternion sourceLocalRotation,
        Quaternion sourceParentWorldRest,
        Quaternion sourceBoneWorldRest,
        Quaternion targetParentWorldRest,
        Quaternion targetBoneWorldRest,
        bool mirror = false)
    {
        var qSrc = Quaternion.Normalize(sourceLocalRotation);
        var pSrc = Quaternion.Normalize(sourceParentWorldRest);
        var wSrc = Quaternion.Normalize(sourceBoneWorldRest);
        var pTgt = Quaternion.Normalize(targetParentWorldRest);
        var wTgt = Quaternion.Normalize(targetBoneWorldRest);

        // World-space pose delta relative to the source bone's rest orientation.
        var deltaWorld = Quaternion.Normalize(pSrc * qSrc * Quaternion.Inverse(wSrc));
        if (mirror)
            deltaWorld = MirrorWorldQuaternionX(deltaWorld);

        // Re-express world-space delta in the target bone's local rest coordinate frame.
        var targetLocal = Quaternion.Inverse(pTgt) * deltaWorld * wTgt;
        return Quaternion.Normalize(targetLocal);
    }

    /// <summary>
    /// Retargets a local bone position (typically <see cref="HumanoidBone.Hips"/>) by transforming
    /// its offset from rest into world space, applying optional X-plane mirroring and proportional
    /// height scaling, and projecting back into the target parent's rest frame.
    /// </summary>
    public static Vector3 RetargetLocalPosition(
        Vector3 sourceLocalPosition,
        Vector3 sourceLocalRestPosition,
        Quaternion sourceParentWorldRest,
        Vector3 targetLocalRestPosition,
        Quaternion targetParentWorldRest,
        float heightScale = 1f,
        bool mirror = false)
    {
        var safeScale = float.IsFinite(heightScale) && heightScale > 0f ? heightScale : 1f;
        var pSrc = Quaternion.Normalize(sourceParentWorldRest);
        var pTgt = Quaternion.Normalize(targetParentWorldRest);

        var deltaLocal = sourceLocalPosition - sourceLocalRestPosition;
        var deltaWorld = Vector3.Transform(deltaLocal, pSrc);
        if (mirror)
            deltaWorld = new Vector3(-deltaWorld.X, deltaWorld.Y, deltaWorld.Z);

        var scaledWorld = deltaWorld * safeScale;
        var targetDeltaLocal = Vector3.Transform(scaledWorld, Quaternion.Inverse(pTgt));
        return targetLocalRestPosition + targetDeltaLocal;
    }

    /// <summary>
    /// Computes safe hip-height scale ratio between target and source skeletons.
    /// </summary>
    public static float ComputeHeightScale(float sourceHipHeight, float targetHipHeight)
    {
        if (!float.IsFinite(sourceHipHeight) || !float.IsFinite(targetHipHeight) ||
            sourceHipHeight <= 0.05f || targetHipHeight <= 0.05f)
        {
            return 1f;
        }

        return Math.Clamp(targetHipHeight / sourceHipHeight, 0.25f, 4.0f);
    }

    /// <summary>
    /// Mirrors a world-space rotation quaternion across the YZ plane (X-axis reflection).
    /// </summary>
    public static Quaternion MirrorWorldQuaternionX(Quaternion q)
    {
        return Quaternion.Normalize(new Quaternion(q.X, -q.Y, -q.Z, q.W));
    }

    /// <summary>
    /// Computes the shortest-arc unit quaternion rotating <paramref name="fromDirection"/> onto
    /// <paramref name="toDirection"/>. Returns <see cref="Quaternion.Identity"/> for degenerate or
    /// already-aligned vectors.
    /// </summary>
    public static Quaternion ComputeFromToRotation(Vector3 fromDirection, Vector3 toDirection)
    {
        var fromLenSq = fromDirection.LengthSquared();
        var toLenSq = toDirection.LengthSquared();
        if (fromLenSq < 1e-8f || toLenSq < 1e-8f)
            return Quaternion.Identity;

        var f = fromDirection / MathF.Sqrt(fromLenSq);
        var t = toDirection / MathF.Sqrt(toLenSq);
        var dot = Math.Clamp(Vector3.Dot(f, t), -1f, 1f);

        if (dot >= 0.99999f)
            return Quaternion.Identity;

        if (dot <= -0.99999f)
        {
            var ortho = MathF.Abs(f.X) < 0.9f
                ? Vector3.Cross(f, Vector3.UnitX)
                : Vector3.Cross(f, Vector3.UnitY);
            ortho = Vector3.Normalize(ortho);
            return Quaternion.CreateFromAxisAngle(ortho, MathF.PI);
        }

        var cross = Vector3.Cross(f, t);
        var q = new Quaternion(cross.X, cross.Y, cross.Z, 1f + dot);
        return Quaternion.Normalize(q);
    }

    private static readonly (HumanoidBone Parent, HumanoidBone Child)[] LimbDirectionPairs =
    [
        (HumanoidBone.LeftUpperArm, HumanoidBone.LeftLowerArm),
        (HumanoidBone.LeftLowerArm, HumanoidBone.LeftHand),
        (HumanoidBone.RightUpperArm, HumanoidBone.RightLowerArm),
        (HumanoidBone.RightLowerArm, HumanoidBone.RightHand),
        (HumanoidBone.LeftUpperLeg, HumanoidBone.LeftLowerLeg),
        (HumanoidBone.LeftLowerLeg, HumanoidBone.LeftFoot),
        (HumanoidBone.RightUpperLeg, HumanoidBone.RightLowerLeg),
        (HumanoidBone.RightLowerLeg, HumanoidBone.RightFoot)
    ];

    private static readonly (HumanoidBone Bone, HumanoidBone SourceLimb)[] PropagatedExtremityAlignments =
    [
        (HumanoidBone.LeftHand, HumanoidBone.LeftLowerArm),
        (HumanoidBone.LeftThumbMetacarpal, HumanoidBone.LeftLowerArm),
        (HumanoidBone.LeftThumbProximal, HumanoidBone.LeftLowerArm),
        (HumanoidBone.LeftThumbDistal, HumanoidBone.LeftLowerArm),
        (HumanoidBone.LeftIndexProximal, HumanoidBone.LeftLowerArm),
        (HumanoidBone.LeftIndexIntermediate, HumanoidBone.LeftLowerArm),
        (HumanoidBone.LeftIndexDistal, HumanoidBone.LeftLowerArm),
        (HumanoidBone.LeftMiddleProximal, HumanoidBone.LeftLowerArm),
        (HumanoidBone.LeftMiddleIntermediate, HumanoidBone.LeftLowerArm),
        (HumanoidBone.LeftMiddleDistal, HumanoidBone.LeftLowerArm),
        (HumanoidBone.LeftRingProximal, HumanoidBone.LeftLowerArm),
        (HumanoidBone.LeftRingIntermediate, HumanoidBone.LeftLowerArm),
        (HumanoidBone.LeftRingDistal, HumanoidBone.LeftLowerArm),
        (HumanoidBone.LeftLittleProximal, HumanoidBone.LeftLowerArm),
        (HumanoidBone.LeftLittleIntermediate, HumanoidBone.LeftLowerArm),
        (HumanoidBone.LeftLittleDistal, HumanoidBone.LeftLowerArm),
        (HumanoidBone.RightHand, HumanoidBone.RightLowerArm),
        (HumanoidBone.RightThumbMetacarpal, HumanoidBone.RightLowerArm),
        (HumanoidBone.RightThumbProximal, HumanoidBone.RightLowerArm),
        (HumanoidBone.RightThumbDistal, HumanoidBone.RightLowerArm),
        (HumanoidBone.RightIndexProximal, HumanoidBone.RightLowerArm),
        (HumanoidBone.RightIndexIntermediate, HumanoidBone.RightLowerArm),
        (HumanoidBone.RightIndexDistal, HumanoidBone.RightLowerArm),
        (HumanoidBone.RightMiddleProximal, HumanoidBone.RightLowerArm),
        (HumanoidBone.RightMiddleIntermediate, HumanoidBone.RightLowerArm),
        (HumanoidBone.RightMiddleDistal, HumanoidBone.RightLowerArm),
        (HumanoidBone.RightRingProximal, HumanoidBone.RightLowerArm),
        (HumanoidBone.RightRingIntermediate, HumanoidBone.RightLowerArm),
        (HumanoidBone.RightRingDistal, HumanoidBone.RightLowerArm),
        (HumanoidBone.RightLittleProximal, HumanoidBone.RightLowerArm),
        (HumanoidBone.RightLittleIntermediate, HumanoidBone.RightLowerArm),
        (HumanoidBone.RightLittleDistal, HumanoidBone.RightLowerArm),
        (HumanoidBone.LeftFoot, HumanoidBone.LeftLowerLeg),
        (HumanoidBone.LeftToes, HumanoidBone.LeftLowerLeg),
        (HumanoidBone.RightFoot, HumanoidBone.RightLowerLeg),
        (HumanoidBone.RightToes, HumanoidBone.RightLowerLeg)
    ];

    /// <summary>
    /// Computes per-bone world-space bind-pose alignment rotations (<c>Q_align</c>) that rotate each target
    /// humanoid limb's rest direction onto the corresponding source limb's rest direction (e.g., aligning an
    /// MMD A-pose or VRM T-pose target rig with an arms-down source clip rig).
    /// Returns identity alignments when source and target share the same bind pose.
    /// </summary>
    public static Dictionary<HumanoidBone, Quaternion> ComputeLimbBindPoseAlignments(
        IReadOnlyDictionary<HumanoidBone, Vector3> sourceWorldPositions,
        IReadOnlyDictionary<HumanoidBone, Vector3> targetWorldPositions,
        bool mirror = false)
    {
        var alignments = new Dictionary<HumanoidBone, Quaternion>();

        foreach (var (targetBone, targetChild) in LimbDirectionPairs)
        {
            if (!targetWorldPositions.TryGetValue(targetBone, out var tgtPos) ||
                !targetWorldPositions.TryGetValue(targetChild, out var tgtChildPos))
            {
                continue;
            }

            var targetDir = tgtChildPos - tgtPos;
            if (targetDir.LengthSquared() < 1e-6f)
                continue;

            var srcBone = mirror ? HumanoidBoneMap.GetMirroredBone(targetBone) : targetBone;
            var srcChild = mirror ? HumanoidBoneMap.GetMirroredBone(targetChild) : targetChild;

            Vector3 sourceDir;
            if (sourceWorldPositions.TryGetValue(srcBone, out var srcPos) &&
                sourceWorldPositions.TryGetValue(srcChild, out var srcChildPos))
            {
                sourceDir = srcChildPos - srcPos;
                if (mirror)
                    sourceDir = new Vector3(-sourceDir.X, sourceDir.Y, sourceDir.Z);
            }
            else if (mirror &&
                     sourceWorldPositions.TryGetValue(targetBone, out var fallbackPos) &&
                     sourceWorldPositions.TryGetValue(targetChild, out var fallbackChildPos))
            {
                sourceDir = fallbackChildPos - fallbackPos;
            }
            else
            {
                continue;
            }

            if (sourceDir.LengthSquared() < 1e-6f)
                continue;

            var align = ComputeFromToRotation(targetDir, sourceDir);
            alignments[targetBone] = align;
        }

        // Propagate forearm/shin alignment to hands, fingers, feet, and toes so extremity rest frames
        // stay naturally aligned with their parent limb without spurious twist.
        foreach (var (bone, sourceLimb) in PropagatedExtremityAlignments)
        {
            if (!alignments.ContainsKey(bone) && alignments.TryGetValue(sourceLimb, out var limbAlign))
                alignments[bone] = limbAlign;
        }

        return alignments;
    }
}
