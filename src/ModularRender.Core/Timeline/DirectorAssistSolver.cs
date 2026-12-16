using System;
using System.Collections.Generic;
using System.Linq;
using ModularRender.Core.Abstractions;

namespace ModularRender.Core.Timeline;

/// <summary>
/// World-space character root and canonical humanoid bone positions used by
/// <see cref="DirectorAssistSolver"/> to frame `Head`/`Chest`-targeted camera presets.
/// </summary>
public readonly record struct CharacterBoneAnchors(
    SceneVec3 WorldRootPosition,
    float WorldYawDegrees,
    SceneVec3 WorldChestPosition,
    SceneVec3 WorldHeadPosition,
    float Scale = 1f)
{
    public const float DefaultChestHeightMeters = 1.32f;
    public const float DefaultHeadHeightMeters = 1.62f;
    public const float DefaultHipsHeightMeters = 0.95f;

    public static CharacterBoneAnchors FromRootTransform(SceneTransform root)
    {
        var safeScale = float.IsFinite(root.Scale) && root.Scale > 0f ? root.Scale : 1f;
        return new CharacterBoneAnchors(
            WorldRootPosition: root.Position,
            WorldYawDegrees: root.YawDegrees,
            WorldChestPosition: root.Position + new SceneVec3(0f, DefaultChestHeightMeters * safeScale, 0f),
            WorldHeadPosition: root.Position + new SceneVec3(0f, DefaultHeadHeightMeters * safeScale, 0f),
            Scale: safeScale);
    }

    public SceneVec3 GetBoneWorldPosition(HumanoidBone bone)
    {
        var safeScale = float.IsFinite(Scale) && Scale > 0f ? Scale : 1f;
        return bone switch
        {
            HumanoidBone.Head or HumanoidBone.Neck => WorldHeadPosition,
            HumanoidBone.Chest or HumanoidBone.Spine => WorldChestPosition,
            HumanoidBone.UpperChest => SceneVec3.Lerp(WorldChestPosition, WorldHeadPosition, 0.45f),
            HumanoidBone.Hips => WorldRootPosition + new SceneVec3(0f, DefaultHipsHeightMeters * safeScale, 0f),
            HumanoidBone.Root => WorldRootPosition,
            _ => WorldChestPosition
        };
    }

    public static CharacterBoneAnchors Lerp(CharacterBoneAnchors a, CharacterBoneAnchors b, float t) => new(
        WorldRootPosition: SceneVec3.Lerp(a.WorldRootPosition, b.WorldRootPosition, t),
        WorldYawDegrees: TimelineMath.LerpAngleDegrees(a.WorldYawDegrees, b.WorldYawDegrees, t),
        WorldChestPosition: SceneVec3.Lerp(a.WorldChestPosition, b.WorldChestPosition, t),
        WorldHeadPosition: SceneVec3.Lerp(a.WorldHeadPosition, b.WorldHeadPosition, t),
        Scale: TimelineMath.LerpScalar(a.Scale, b.Scale, t));
}

/// <summary>
/// Deterministic camera state evaluated from a <see cref="CameraTrack"/> at explicit time <c>t</c>.
/// </summary>
public sealed record EvaluatedCameraState
{
    public required bool IsTrackEnabled { get; init; }
    public required bool HasActiveShot { get; init; }
    public string? ActiveShotId { get; init; }
    public DirectorShotPreset? Preset { get; init; }
    public string? TargetCharacterTrackId { get; init; }
    public HumanoidBone? TargetBone { get; init; }
    public required SceneVec3 Position { get; init; }
    public required SceneVec3 LookAtTarget { get; init; }
    public SceneVec3 Up { get; init; } = SceneVec3.Up;
    public required float FovDegrees { get; init; }
    public float RollDegrees { get; init; }
    public bool DepthOfFieldEnabled { get; init; }
    public float FocusDistance { get; init; } = 3.5f;
}

/// <summary>
/// Pure-C# deterministic evaluator for keyframed cameras and "Director Assist" smart camera presets
/// (auto-targeting character `Head`/`Chest` bones with Rule-of-Thirds composition and intra-shot follow damping).
/// </summary>
public static class DirectorAssistSolver
{
    private const float ReferenceAspectRatio = 16f / 9f;

    public static EvaluatedCameraState EvaluateShot(
        CameraShot shot,
        float sceneTimeSeconds,
        CharacterBoneAnchors targetAnchors,
        Func<float, CharacterBoneAnchors>? historicalAnchorSampler = null,
        bool isTrackEnabled = true,
        float? discontinuityBoundaryTime = null)
    {
        ArgumentNullException.ThrowIfNull(shot);

        if (shot.Preset == DirectorShotPreset.ManualKeyframes)
            return EvaluateManualKeyframes(shot, sceneTimeSeconds, isTrackEnabled);

        if (shot.Preset == DirectorShotPreset.DollyPath)
            return EvaluateDollyPathShot(shot, sceneTimeSeconds, targetAnchors, historicalAnchorSampler, isTrackEnabled, discontinuityBoundaryTime);

        var dampedAnchors = ComputeIntraShotSmoothedAnchors(
            shot,
            sceneTimeSeconds,
            targetAnchors,
            historicalAnchorSampler,
            discontinuityBoundaryTime);

        var scale = float.IsFinite(dampedAnchors.Scale) && dampedAnchors.Scale > 0f ? dampedAnchors.Scale : 1f;
        var boneTarget = dampedAnchors.GetBoneWorldPosition(shot.TargetBone);
        var yawRad = dampedAnchors.WorldYawDegrees * (MathF.PI / 180f);

        SceneVec3 cameraPos;
        SceneVec3 baseLookAt;
        float defaultFov;
        bool defaultDof = false;

        switch (shot.Preset)
        {
            case DirectorShotPreset.EstablishingWide:
            {
                var distance = shot.DistanceOverride ?? (5.0f * scale);
                var heightOffset = shot.HeightOffsetOverride ?? (0.85f * scale);
                defaultFov = 52f;
                var angle = yawRad + (28f * (MathF.PI / 180f));
                cameraPos = boneTarget + new SceneVec3(
                    MathF.Sin(angle) * distance,
                    heightOffset,
                    MathF.Cos(angle) * distance);
                baseLookAt = boneTarget;
                break;
            }

            case DirectorShotPreset.MediumTracking:
            {
                var distance = shot.DistanceOverride ?? (2.65f * scale);
                var heightOffset = shot.HeightOffsetOverride ?? (0.18f * scale);
                defaultFov = 45f;
                var angle = yawRad + (18f * (MathF.PI / 180f));
                cameraPos = boneTarget + new SceneVec3(
                    MathF.Sin(angle) * distance,
                    heightOffset,
                    MathF.Cos(angle) * distance);
                baseLookAt = boneTarget;
                break;
            }

            case DirectorShotPreset.OverTheShoulder:
            {
                var distance = shot.DistanceOverride ?? (1.28f * scale);
                var heightOffset = shot.HeightOffsetOverride ?? (0.08f * scale);
                defaultFov = 42f;

                var forward = new SceneVec3(MathF.Sin(yawRad), 0f, MathF.Cos(yawRad));
                // Right side relative to character's forward gaze (Cross(forward, Up)):
                var charRight = SceneVec3.Cross(forward, SceneVec3.Up).Normalized();
                var shoulderSide = shot.Framing == FramingRuleOfThirds.RightThird ? -1f : 1f;

                cameraPos = boneTarget
                    - (forward * distance)
                    + (charRight * (0.42f * scale * shoulderSide))
                    + new SceneVec3(0f, heightOffset, 0f);

                baseLookAt = boneTarget + (forward * (2.2f * scale)) - new SceneVec3(0f, 0.06f * scale, 0f);
                break;
            }

            case DirectorShotPreset.CloseUpPortrait:
            {
                var distance = shot.DistanceOverride ?? (1.15f * scale);
                var heightOffset = shot.HeightOffsetOverride ?? (0.04f * scale);
                defaultFov = 32f;
                defaultDof = true;
                var angle = yawRad - (12f * (MathF.PI / 180f));
                cameraPos = boneTarget + new SceneVec3(
                    MathF.Sin(angle) * distance,
                    heightOffset,
                    MathF.Cos(angle) * distance);
                baseLookAt = boneTarget;
                break;
            }

            case DirectorShotPreset.HeroOrbit:
            default:
            {
                var distance = shot.DistanceOverride ?? (3.10f * scale);
                var heightOffset = shot.HeightOffsetOverride ?? (-0.12f * scale);
                defaultFov = 46f;
                var localElapsed = MathF.Max(0f, sceneTimeSeconds - shot.StartTime);
                var orbitAngleRad = yawRad + ((15f + (localElapsed * shot.OrbitSpeedDegreesPerSecond)) * (MathF.PI / 180f));
                cameraPos = boneTarget + new SceneVec3(
                    MathF.Sin(orbitAngleRad) * distance,
                    heightOffset,
                    MathF.Cos(orbitAngleRad) * distance);
                baseLookAt = boneTarget + new SceneVec3(0f, 0.08f * scale, 0f);
                break;
            }
        }

        var fov = shot.FovDegreesOverride ?? defaultFov;
        var subjectDist = MathF.Max(0.25f, SceneVec3.Distance(cameraPos, boneTarget));

        // Apply exact perspective Rule-of-Thirds composition shift (except OverTheShoulder which already frames over shoulder,
        // unless user explicitly overrides framing on non-OTS presets).
        var framedLookAt = shot.Preset == DirectorShotPreset.OverTheShoulder
            ? baseLookAt
            : ApplyRuleOfThirdsFraming(cameraPos, baseLookAt, subjectDist, fov, shot.Framing);

        return new EvaluatedCameraState
        {
            IsTrackEnabled = isTrackEnabled,
            HasActiveShot = true,
            ActiveShotId = shot.ShotId,
            Preset = shot.Preset,
            TargetCharacterTrackId = shot.TargetCharacterTrackId,
            TargetBone = shot.TargetBone,
            Position = cameraPos,
            LookAtTarget = framedLookAt,
            FovDegrees = fov,
            RollDegrees = 0f,
            DepthOfFieldEnabled = shot.DepthOfFieldEnabled || defaultDof,
            FocusDistance = subjectDist
        };
    }

    public static SceneVec3 ApplyRuleOfThirdsFraming(
        SceneVec3 cameraPosition,
        SceneVec3 targetPoint,
        float subjectDistance,
        float verticalFovDegrees,
        FramingRuleOfThirds framing,
        float aspectRatio = ReferenceAspectRatio)
    {
        if (framing == FramingRuleOfThirds.Center)
            return targetPoint;

        var viewForward = (targetPoint - cameraPosition).Normalized();
        if (viewForward.Length < 1e-4f)
            return targetPoint;

        var viewRight = SceneVec3.Cross(viewForward, SceneVec3.Up).Normalized();
        if (viewRight.Length < 1e-4f)
            return targetPoint;

        var halfVertRad = verticalFovDegrees * 0.5f * (MathF.PI / 180f);
        var halfHorizExtent = subjectDistance * MathF.Tan(halfVertRad) * aspectRatio;

        // Shifting lookAt by +1/3 of half-width along viewRight places targetPoint at x_NDC = -1/3 (LeftThird).
        var shiftMagnitude = halfHorizExtent / 3f;
        var direction = framing == FramingRuleOfThirds.LeftThird ? 1f : -1f;
        return targetPoint + (viewRight * (shiftMagnitude * direction));
    }

    private static CharacterBoneAnchors ComputeIntraShotSmoothedAnchors(
        CameraShot shot,
        float sceneTimeSeconds,
        CharacterBoneAnchors currentAnchors,
        Func<float, CharacterBoneAnchors>? historicalSampler,
        float? discontinuityBoundaryTime = null)
    {
        if (historicalSampler is null || shot.SmoothingSeconds <= 1e-4f)
            return currentAnchors;

        var effectiveWindowStart = shot.StartTime;
        if (discontinuityBoundaryTime is float boundary &&
            float.IsFinite(boundary) &&
            boundary <= sceneTimeSeconds + 1e-5f &&
            boundary > effectiveWindowStart)
        {
            effectiveWindowStart = boundary;
        }

        var elapsedSinceBoundary = sceneTimeSeconds - effectiveWindowStart;
        if (elapsedSinceBoundary <= 1e-4f)
            return currentAnchors;

        // Deterministic 5-tap causal exponential kernel strictly clamped to [effectiveWindowStart, sceneTimeSeconds]
        // so shot entries AND instantaneous character Transform Cues behave as crisp camera teleports with zero
        // pre-teleport glide, while continuous motion afterwards damps smoothly.
        const int taps = 5;
        var window = MathF.Min(shot.SmoothingSeconds, elapsedSinceBoundary);
        var baselineNow = historicalSampler(sceneTimeSeconds);

        // Preserve any live skeleton bone delta (e.g. crouching/sitting Head/Chest offsets) relative to root trajectory.
        var liveChestDelta = currentAnchors.WorldChestPosition - baselineNow.WorldChestPosition;
        var liveHeadDelta = currentAnchors.WorldHeadPosition - baselineNow.WorldHeadPosition;

        var accumRoot = SceneVec3.Zero;
        var accumChest = SceneVec3.Zero;
        var accumHead = SceneVec3.Zero;
        var sinYaw = 0f;
        var cosYaw = 0f;
        var totalWeight = 0f;

        for (var i = 0; i < taps; i++)
        {
            var u = i / (float)(taps - 1);
            var sampleTime = MathF.Max(effectiveWindowStart, sceneTimeSeconds - (u * window));
            var weight = MathF.Exp(-2.2f * u);
            var sample = i == 0 ? baselineNow : historicalSampler(sampleTime);

            accumRoot += sample.WorldRootPosition * weight;
            accumChest += sample.WorldChestPosition * weight;
            accumHead += sample.WorldHeadPosition * weight;

            var rad = sample.WorldYawDegrees * (MathF.PI / 180f);
            sinYaw += MathF.Sin(rad) * weight;
            cosYaw += MathF.Cos(rad) * weight;
            totalWeight += weight;
        }

        var invWeight = 1f / totalWeight;
        var smoothedYaw = MathF.Atan2(sinYaw * invWeight, cosYaw * invWeight) * (180f / MathF.PI);

        return new CharacterBoneAnchors(
            WorldRootPosition: accumRoot * invWeight,
            WorldYawDegrees: smoothedYaw,
            WorldChestPosition: (accumChest * invWeight) + liveChestDelta,
            WorldHeadPosition: (accumHead * invWeight) + liveHeadDelta,
            Scale: currentAnchors.Scale);
    }

    private static EvaluatedCameraState EvaluateManualKeyframes(
        CameraShot shot,
        float sceneTimeSeconds,
        bool isTrackEnabled)
    {
        var localTime = Math.Clamp(sceneTimeSeconds - shot.StartTime, 0f, shot.DurationSeconds);
        if (shot.Keyframes.Count == 0)
        {
            var defaultPos = new SceneVec3(0f, 1.65f, 4.0f);
            var defaultTarget = new SceneVec3(0f, 1.10f, 0f);
            return new EvaluatedCameraState
            {
                IsTrackEnabled = isTrackEnabled,
                HasActiveShot = true,
                ActiveShotId = shot.ShotId,
                Preset = DirectorShotPreset.ManualKeyframes,
                Position = defaultPos,
                LookAtTarget = defaultTarget,
                FovDegrees = shot.FovDegreesOverride ?? 50f,
                DepthOfFieldEnabled = shot.DepthOfFieldEnabled,
                FocusDistance = SceneVec3.Distance(defaultPos, defaultTarget)
            };
        }

        var ordered = shot.Keyframes
            .OrderBy(k => k.LocalTimeSeconds)
            .ToArray();

        if (ordered.Length == 1 || localTime <= ordered[0].LocalTimeSeconds)
            return BuildFromSingleKeyframe(shot, ordered[0], isTrackEnabled);

        if (localTime >= ordered[^1].LocalTimeSeconds)
            return BuildFromSingleKeyframe(shot, ordered[^1], isTrackEnabled);

        var k0 = ordered[0];
        var k1 = ordered[^1];
        for (var i = 0; i < ordered.Length - 1; i++)
        {
            if (localTime >= ordered[i].LocalTimeSeconds && localTime < ordered[i + 1].LocalTimeSeconds)
            {
                k0 = ordered[i];
                k1 = ordered[i + 1];
                break;
            }
        }

        var span = k1.LocalTimeSeconds - k0.LocalTimeSeconds;
        var rawT = span > 1e-5f ? (localTime - k0.LocalTimeSeconds) / span : 0f;
        var curvedT = TimelineMath.EvaluateCurve(k0.Interpolation, rawT);

        var pos = SceneVec3.Lerp(k0.Position, k1.Position, curvedT);
        var lookAt = SceneVec3.Lerp(k0.LookAtTarget, k1.LookAtTarget, curvedT);
        var fov = shot.FovDegreesOverride ?? TimelineMath.LerpScalar(k0.FovDegrees, k1.FovDegrees, curvedT);
        var roll = TimelineMath.LerpScalar(k0.RollDegrees, k1.RollDegrees, curvedT);
        var d0 = k0.FocusDistance ?? SceneVec3.Distance(k0.Position, k0.LookAtTarget);
        var d1 = k1.FocusDistance ?? SceneVec3.Distance(k1.Position, k1.LookAtTarget);
        var focusDist = MathF.Max(0.15f, TimelineMath.LerpScalar(d0, d1, curvedT));

        return new EvaluatedCameraState
        {
            IsTrackEnabled = isTrackEnabled,
            HasActiveShot = true,
            ActiveShotId = shot.ShotId,
            Preset = DirectorShotPreset.ManualKeyframes,
            Position = pos,
            LookAtTarget = lookAt,
            FovDegrees = fov,
            RollDegrees = roll,
            DepthOfFieldEnabled = shot.DepthOfFieldEnabled,
            FocusDistance = focusDist
        };
    }

    private static EvaluatedCameraState BuildFromSingleKeyframe(
        CameraShot shot,
        CameraKeyframe kf,
        bool isTrackEnabled)
    {
        var focusDist = kf.FocusDistance ?? MathF.Max(0.15f, SceneVec3.Distance(kf.Position, kf.LookAtTarget));
        return new EvaluatedCameraState
        {
            IsTrackEnabled = isTrackEnabled,
            HasActiveShot = true,
            ActiveShotId = shot.ShotId,
            Preset = DirectorShotPreset.ManualKeyframes,
            Position = kf.Position,
            LookAtTarget = kf.LookAtTarget,
            FovDegrees = shot.FovDegreesOverride ?? kf.FovDegrees,
            RollDegrees = kf.RollDegrees,
            DepthOfFieldEnabled = shot.DepthOfFieldEnabled,
            FocusDistance = focusDist
        };
    }

    private static EvaluatedCameraState EvaluateDollyPathShot(
        CameraShot shot,
        float sceneTimeSeconds,
        CharacterBoneAnchors targetAnchors,
        Func<float, CharacterBoneAnchors>? historicalAnchorSampler,
        bool isTrackEnabled,
        float? discontinuityBoundaryTime)
    {
        var dampedAnchors = ComputeIntraShotSmoothedAnchors(
            shot,
            sceneTimeSeconds,
            targetAnchors,
            historicalAnchorSampler,
            discontinuityBoundaryTime);

        var boneTarget = dampedAnchors.GetBoneWorldPosition(shot.TargetBone);
        var spline = shot.DollyPath is { Waypoints.Count: >= 2 } existing
            ? existing
            : MotionPathSpline.CreateDefaultCameraDollyPath(
                $"{shot.ShotId}_dolly",
                boneTarget,
                shot.StartTime,
                shot.DurationSeconds);

        var sample = PathSplineEvaluator.EvaluateAtTime(
            spline,
            sceneTimeSeconds,
            overrideStartTime: shot.StartTime,
            overrideDuration: shot.DurationSeconds);

        var cameraPos = sample.Position;
        var fov = shot.FovDegreesOverride ?? 45f;

        SceneVec3 rawLookAt;
        switch (shot.DollyLookAtMode)
        {
            case CameraDollyLookAtMode.PathTangent:
                rawLookAt = cameraPos + (sample.Tangent.Length > 1e-4f
                    ? sample.Tangent.Normalized() * 3.0f
                    : new SceneVec3(0f, 0f, -3.0f));
                break;

            case CameraDollyLookAtMode.FixedPoint:
                rawLookAt = shot.DollyLookAtPoint ?? new SceneVec3(0f, 1.15f, 0f);
                break;

            default: // TargetActor
                rawLookAt = boneTarget;
                break;
        }

        var subjectDist = MathF.Max(0.25f, SceneVec3.Distance(cameraPos, rawLookAt));
        var framedLookAt = shot.DollyLookAtMode == CameraDollyLookAtMode.PathTangent
            ? rawLookAt
            : ApplyRuleOfThirdsFraming(cameraPos, rawLookAt, subjectDist, fov, shot.Framing);

        return new EvaluatedCameraState
        {
            IsTrackEnabled = isTrackEnabled,
            HasActiveShot = true,
            ActiveShotId = shot.ShotId,
            Preset = DirectorShotPreset.DollyPath,
            TargetCharacterTrackId = shot.TargetCharacterTrackId,
            TargetBone = shot.TargetBone,
            Position = cameraPos,
            LookAtTarget = framedLookAt,
            FovDegrees = fov,
            RollDegrees = sample.RollDegrees,
            DepthOfFieldEnabled = shot.DepthOfFieldEnabled,
            FocusDistance = subjectDist
        };
    }
}
