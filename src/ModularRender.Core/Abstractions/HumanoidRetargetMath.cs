using System;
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
}
