using System;
using System.Collections.Generic;
using System.Linq;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;
using ModularRender.Core.Audio;
using ModularRender.Core.Compiler;
using ModularRender.Core.Export;
using ModularRender.Core.Graph;
using ModularRender.Core.Interactions;
using ModularRender.Core.Packs;
using ModularRender.Core.Shaders;

namespace ModularRender.Core.Timeline;

/// <summary>
/// Compile-time report of an overlapping time window where two non-muted timelines on the same character
/// target intersecting <see cref="BodyPartMask"/> flags. The higher-priority timeline (smaller index) wins
/// the contested bones during playback and deterministic export.
/// </summary>
public sealed record BodyPartConflict(
    string CharacterTrackId,
    int HigherPriorityIndex,
    string HigherLayerId,
    string HigherLayerName,
    int LowerPriorityIndex,
    string LowerLayerId,
    string LowerLayerName,
    float StartTime,
    float EndTime,
    BodyPartMask ConflictingParts,
    string? HigherNodeId = null,
    string? LowerNodeId = null);

/// <summary>
/// Compiled representation of one ordered animation timeline layer owned by a <see cref="CharacterTrack"/>.
/// Priority is ascending by <see cref="PriorityIndex"/> (<c>0</c> = highest priority).
/// </summary>
public sealed record CompiledCharacterTimelineLayer
{
    public required CharacterTimelineLayer Layer { get; init; }
    public required int PriorityIndex { get; init; }
    public required CompiledTrack CompiledGraphTrack { get; init; }

    public float StartTime => Layer.StartOffsetSeconds;
    public float EndTime => Layer.StartOffsetSeconds + CompiledGraphTrack.TotalDuration;

    public EvaluatedCharacterLayerState Evaluate(float sceneTimeSeconds, bool defaultHoldOutsideWindow)
    {
        if (Layer.Muted || CompiledGraphTrack.HasErrors || CompiledGraphTrack.TotalDuration <= 0f || CompiledGraphTrack.Segments.Count == 0)
        {
            return new EvaluatedCharacterLayerState
            {
                LayerId = Layer.LayerId,
                LayerName = Layer.Name,
                PriorityIndex = PriorityIndex,
                IsMuted = Layer.Muted,
                IsWithinClipWindow = false,
                IsContributing = false,
                LocalTrackTimeSeconds = 0f,
                CompletedLoops = 0,
                PoseSample = null
            };
        }

        var duration = CompiledGraphTrack.TotalDuration;
        var elapsed = sceneTimeSeconds - Layer.StartOffsetSeconds;
        var holdOutside = Layer.HoldOutsideWindow ?? defaultHoldOutsideWindow;

        float localTime;
        var completedLoops = 0;
        bool withinWindow;

        if (elapsed < 0f)
        {
            localTime = 0f;
            withinWindow = false;
        }
        else if (Layer.LoopLayer && elapsed > duration)
        {
            completedLoops = (int)MathF.Floor(elapsed / duration);
            localTime = elapsed - (completedLoops * duration);
            withinWindow = true;
        }
        else
        {
            localTime = Math.Clamp(elapsed, 0f, duration);
            withinWindow = elapsed <= duration;
        }

        var isContributing = withinWindow || holdOutside;
        var poseSample = isContributing ? CompiledGraphTrack.Evaluate(localTime) : null;

        return new EvaluatedCharacterLayerState
        {
            LayerId = Layer.LayerId,
            LayerName = Layer.Name,
            PriorityIndex = PriorityIndex,
            IsMuted = false,
            IsWithinClipWindow = withinWindow,
            IsContributing = isContributing,
            LocalTrackTimeSeconds = localTime,
            CompletedLoops = completedLoops,
            PoseSample = poseSample
        };
    }
}

/// <summary>
/// Deterministic evaluation result for a single timeline layer on a character at timestamp <c>t</c>.
/// </summary>
public sealed record EvaluatedCharacterLayerState
{
    public required string LayerId { get; init; }
    public required string LayerName { get; init; }
    public required int PriorityIndex { get; init; }
    public required bool IsMuted { get; init; }
    public required bool IsWithinClipWindow { get; init; }
    public required bool IsContributing { get; init; }
    public required float LocalTrackTimeSeconds { get; init; }
    public int CompletedLoops { get; init; }
    public TrackSample? PoseSample { get; init; }
}

/// <summary>
/// Compiled representation of a single character track (and all its ordered timeline layers) on a <see cref="CompiledTimeline"/>.
/// </summary>
public sealed record CompiledCharacterTrack
{
    private readonly IReadOnlyList<CompiledCharacterTimelineLayer>? _layers;

    public required CharacterTrack Track { get; init; }
    public required CompiledTrack CompiledGraphTrack { get; init; }

    /// <summary>
    /// Ordered compiled timeline layers for this character (index <c>0</c> = highest priority).
    /// </summary>
    public IReadOnlyList<CompiledCharacterTimelineLayer> Layers
    {
        get => _layers is { Count: > 0 }
            ? _layers
            :
            [
                new CompiledCharacterTimelineLayer
                {
                    Layer = Track.EffectiveTimelines[0],
                    PriorityIndex = 0,
                    CompiledGraphTrack = CompiledGraphTrack
                }
            ];
        init => _layers = value;
    }

    public IReadOnlyList<BodyPartConflict> BodyPartConflicts { get; init; } = [];

    public float StartTime
    {
        get
        {
            var layers = Layers;
            var min = layers[0].StartTime;
            for (var i = 1; i < layers.Count; i++)
            {
                if (layers[i].StartTime < min)
                    min = layers[i].StartTime;
            }

            return min;
        }
    }

    public float EndTime
    {
        get
        {
            var layers = Layers;
            var max = layers[0].EndTime;
            for (var i = 1; i < layers.Count; i++)
            {
                if (layers[i].EndTime > max)
                    max = layers[i].EndTime;
            }

            return max;
        }
    }

    public CompiledCharacterTimelineLayer? TryGetLayer(string? layerId)
    {
        if (string.IsNullOrWhiteSpace(layerId))
            return Layers[0];

        var layers = Layers;
        for (var i = 0; i < layers.Count; i++)
        {
            if (string.Equals(layers[i].Layer.LayerId, layerId, StringComparison.Ordinal))
                return layers[i];
        }

        return null;
    }

    /// <summary>
    /// Deterministically evaluates all ordered timeline layers, pose samples, prop-steered 3D world root transform,
    /// and Contact IK targets at explicit scene timestamp <paramref name="sceneTimeSeconds"/>.
    /// </summary>
    public EvaluatedCharacterState Evaluate(
        float sceneTimeSeconds,
        IReadOnlyDictionary<string, SceneProp>? propsById = null)
    {
        if (!Track.Visible || Track.Muted)
        {
            return new EvaluatedCharacterState
            {
                TrackId = Track.TrackId,
                DisplayName = Track.DisplayName,
                IsVisible = Track.Visible,
                IsMuted = Track.Muted,
                IsWithinClipWindow = false,
                LocalTrackTimeSeconds = 0f,
                WorldTransform = Track.InitialTransform,
                DefaultAnchors = CharacterBoneAnchors.FromRootTransform(Track.InitialTransform),
                PoseSample = null,
                LayerStates = []
            };
        }

        var layers = Layers;
        var layerStates = new EvaluatedCharacterLayerState[layers.Count];
        var anyWithinWindow = false;

        // Lowest-priority (base) non-muted layer holds boundary pose outside its window by default,
        // while higher-priority overlay layers contribute only while active so overlays don't freeze limbs.
        var baseLayerIndex = layers.Count - 1;
        for (var i = layers.Count - 1; i >= 0; i--)
        {
            if (!layers[i].Layer.Muted && layers[i].CompiledGraphTrack.Segments.Count > 0)
            {
                baseLayerIndex = i;
                break;
            }
        }

        EvaluatedCharacterLayerState? primaryContributing = null;

        for (var i = 0; i < layers.Count; i++)
        {
            var state = layers[i].Evaluate(sceneTimeSeconds, defaultHoldOutsideWindow: i == baseLayerIndex);
            layerStates[i] = state;

            if (state.IsWithinClipWindow)
                anyWithinWindow = true;

            if (primaryContributing is null && state.IsContributing && state.PoseSample?.Primary is not null)
                primaryContributing = state;
        }

        // Root motion and prop-anchor approach steering are driven by the highest-priority non-muted
        // layer whose segments include BodyPartMask.HipsRoot (preferring a layer with root motion or prop targets).
        var rootLayerIdx = SelectRootControlLayerIndex(layers);
        var scale = float.IsFinite(Track.InitialTransform.Scale) && Track.InitialTransform.Scale > 0f
            ? Track.InitialTransform.Scale
            : 1f;

        SceneTransform worldTransform;
        IReadOnlyList<ContactIkTarget> contactIkTargets = [];
        string? activeAnchorSummary = null;

        if (rootLayerIdx >= 0)
        {
            var rootLayer = layers[rootLayerIdx];
            var rootState = layerStates[rootLayerIdx];
            var elapsed = sceneTimeSeconds - rootLayer.Layer.StartOffsetSeconds;
            var evalLocalTime = elapsed > 0f ? rootState.LocalTrackTimeSeconds : 0f;
            var steered = PropSteeringSolver.EvaluateCharacterRoot(
                rootLayer.CompiledGraphTrack,
                evalLocalTime,
                elapsed > 0f ? rootState.CompletedLoops : 0,
                Track.InitialTransform,
                Track.EnableRootMotion,
                propsById,
                Track.ScaleRootMotionWithCharacterScale,
                Track.TransformCues,
                sceneTimeSeconds,
                rootLayer.Layer.StartOffsetSeconds,
                rootLayer.Layer.LoopLayer);

            worldTransform = steered.WorldTransform;
            contactIkTargets = steered.ContactIkTargets;
            if (steered.ActivePropId is not null && steered.ActiveAnchorId is not null)
                activeAnchorSummary = $"{steered.ActivePropId}:{steered.ActiveAnchorId}";
        }
        else
        {
            worldTransform = TransformCueEvaluator.EvaluateStaticTransform(
                Track.InitialTransform with { Scale = scale },
                Track.TransformCues,
                sceneTimeSeconds);
        }

        if (PathSplineEvaluator.TryEvaluateTrackPaths(
                Track.PathSplines,
                worldTransform,
                sceneTimeSeconds,
                out var pathTransform,
                out var govSpline,
                out _))
        {
            worldTransform = CompiledTimeline.ApplyPostPathTransformCues(
                pathTransform,
                Track.TransformCues,
                govSpline!,
                sceneTimeSeconds);
        }

        return new EvaluatedCharacterState
        {
            TrackId = Track.TrackId,
            DisplayName = Track.DisplayName,
            IsVisible = true,
            IsMuted = false,
            IsWithinClipWindow = anyWithinWindow,
            LocalTrackTimeSeconds = primaryContributing?.LocalTrackTimeSeconds ?? layerStates[0].LocalTrackTimeSeconds,
            WorldTransform = worldTransform,
            DefaultAnchors = CharacterBoneAnchors.FromRootTransform(worldTransform),
            PoseSample = primaryContributing?.PoseSample,
            LayerStates = layerStates,
            FacialExpression = FacialExpressionEvaluator.EvaluateAtTime(Track, sceneTimeSeconds),
            ContactIkTargets = contactIkTargets,
            ActivePropAnchorSummary = activeAnchorSummary
        };
    }

    private static int SelectRootControlLayerIndex(IReadOnlyList<CompiledCharacterTimelineLayer> layers)
    {
        var fallbackHipsIdx = -1;
        for (var i = 0; i < layers.Count; i++)
        {
            var compiledLayer = layers[i];
            if (compiledLayer.Layer.Muted || compiledLayer.CompiledGraphTrack.HasErrors || compiledLayer.CompiledGraphTrack.Segments.Count == 0)
                continue;

            var segments = compiledLayer.CompiledGraphTrack.Segments;
            var hasHips = false;
            var hasMotionOrProp = false;
            for (var s = 0; s < segments.Count; s++)
            {
                var seg = segments[s];
                if (seg.AffectedBodyParts.HasFlag(BodyPartMask.HipsRoot))
                {
                    hasHips = true;
                    if (seg.PropAnchorTarget is not null ||
                        (seg.MotionMode == MotionMode.RootMotion && (seg.RootVelocityMetersPerSecond ?? 0f) > 0f))
                    {
                        hasMotionOrProp = true;
                        break;
                    }
                }
            }

            if (hasMotionOrProp)
                return i;
            if (hasHips && fallbackHipsIdx < 0)
                fallbackHipsIdx = i;
        }

        return fallbackHipsIdx;
    }

    public static float IntegrateRootDisplacement(CompiledTrack track, float clampedLocalTime)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (clampedLocalTime <= 0f)
            return 0f;

        var forwardMeters = 0f;
        var segments = track.Segments;
        for (var i = 0; i < segments.Count; i++)
        {
            var seg = segments[i];
            if (seg.StartTime >= clampedLocalTime)
                break;

            if (seg.MotionMode != MotionMode.RootMotion || !seg.AffectedBodyParts.HasFlag(BodyPartMask.HipsRoot))
                continue;

            var baseVelocity = seg.RootVelocityMetersPerSecond ?? 0f;
            if (baseVelocity <= 0f)
                continue;

            var overlapEnd = MathF.Min(clampedLocalTime, seg.EndTime);
            var segElapsed = MathF.Max(0f, overlapEnd - seg.StartTime);
            if (segElapsed <= 0f)
                continue;

            var roleFactor = seg.Role == ClipRole.Main ? 1.0f : 0.5f;
            forwardMeters += baseVelocity * roleFactor * seg.Speed * segElapsed;
        }

        return forwardMeters;
    }

    /// <summary>
    /// Deterministically integrates 3D world-space root-motion displacement over <c>[0, clampedLocalTime]</c>,
    /// honoring each segment's directional locomotion settings (<see cref="CompiledSegment.TravelPitchDegrees"/>
    /// and <see cref="CompiledSegment.TravelYawOffsetDegrees"/>).
    /// </summary>
    public static SceneVec3 IntegrateRootDisplacementVector(CompiledTrack track, float clampedLocalTime, float yawDegrees)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (clampedLocalTime <= 0f)
            return SceneVec3.Zero;

        return IntegrateRootDisplacementVectorRange(track.Segments, 0f, clampedLocalTime, yawDegrees);
    }

    /// <summary>
    /// Deterministically integrates 3D world-space root-motion displacement over <c>[fromTime, toTime]</c>.
    /// </summary>
    public static SceneVec3 IntegrateRootDisplacementVectorRange(
        IReadOnlyList<CompiledSegment> segments,
        float fromTime,
        float toTime,
        float yawDegrees)
    {
        ArgumentNullException.ThrowIfNull(segments);
        if (toTime <= fromTime)
            return SceneVec3.Zero;

        var total = SceneVec3.Zero;
        for (var i = 0; i < segments.Count; i++)
        {
            var seg = segments[i];
            if (seg.StartTime >= toTime)
                break;
            if (seg.EndTime <= fromTime)
                continue;

            if (seg.MotionMode != MotionMode.RootMotion || !seg.AffectedBodyParts.HasFlag(BodyPartMask.HipsRoot))
                continue;

            var baseVelocity = seg.RootVelocityMetersPerSecond ?? 0f;
            if (baseVelocity <= 0f)
                continue;

            var ovStart = MathF.Max(fromTime, seg.StartTime);
            var ovEnd = MathF.Min(toTime, seg.EndTime);
            var segElapsed = MathF.Max(0f, ovEnd - ovStart);
            if (segElapsed <= 0f)
                continue;

            var roleFactor = seg.Role == ClipRole.Main ? 1.0f : 0.5f;
            var distance = baseVelocity * roleFactor * seg.Speed * segElapsed;
            var dir = LocomotionTravelHelper.ComputeWorldTravelDirection(
                yawDegrees,
                seg.TravelPitchDegrees,
                seg.TravelYawOffsetDegrees);
            total += dir * distance;
        }

        return total;
    }

    /// <summary>
    /// Evaluates the active body pitch tilt delta (in degrees) for segments that have
    /// <see cref="CompiledSegment.AlignPitchToTravel"/> enabled, smoothly crossfading across seams.
    /// </summary>
    public static float EvaluateActiveTravelBodyPitchDelta(CompiledTrack track, float clampedLocalTime)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (track.Segments.Count == 0)
            return 0f;

        var sample = track.Evaluate(clampedLocalTime);
        if (sample.Primary is null)
            return 0f;

        var segA = sample.Primary.Segment;
        var pitchA = segA.MotionMode == MotionMode.RootMotion
            ? LocomotionTravelHelper.ComputeSlopeBodyPitchDeltaDegrees(segA.TravelPitchDegrees, segA.AlignPitchToTravel)
            : 0f;

        if (sample.Secondary is null || sample.BlendWeight <= 0f)
            return pitchA;

        var segB = sample.Secondary.Segment;
        var pitchB = segB.MotionMode == MotionMode.RootMotion
            ? LocomotionTravelHelper.ComputeSlopeBodyPitchDeltaDegrees(segB.TravelPitchDegrees, segB.AlignPitchToTravel)
            : 0f;

        return pitchA + ((pitchB - pitchA) * Math.Clamp(sample.BlendWeight, 0f, 1f));
    }
}

/// <summary>
/// Deterministic per-character state at an explicit timeline timestamp, including all ordered
/// animation layer states and audio-driven lip-sync pose weights.
/// </summary>
public sealed record EvaluatedCharacterState
{
    public required string TrackId { get; init; }
    public required string DisplayName { get; init; }
    public required bool IsVisible { get; init; }
    public required bool IsMuted { get; init; }
    public required bool IsWithinClipWindow { get; init; }
    public required float LocalTrackTimeSeconds { get; init; }
    public required SceneTransform WorldTransform { get; init; }
    public required CharacterBoneAnchors DefaultAnchors { get; init; }
    public TrackSample? PoseSample { get; init; }
    public IReadOnlyList<EvaluatedCharacterLayerState> LayerStates { get; init; } = [];
    public LipSyncPoseSample? LipSyncPose { get; init; }
    public EvaluatedFacialExpressionState? FacialExpression { get; init; }
    public IReadOnlyList<ContactIkTarget> ContactIkTargets { get; init; } = [];
    public string? ActivePropAnchorSummary { get; init; }
}

/// <summary>
/// Deterministic Lookbook lighting, sky, floor, shading, and post-processing state at an explicit timestamp.
/// </summary>
public sealed record EvaluatedEnvironmentState
{
    public required LookbookPresetId ActivePreset { get; init; }
    public required RenderTier ActiveTier { get; init; }
    public string? ActiveCueId { get; init; }

    public required float SunAzimuthDegrees { get; init; }
    public required float SunElevationDegrees { get; init; }
    public required SceneColor KeyLightColor { get; init; }
    public required float KeyLightEnergy { get; init; }
    public required SceneColor FillLightColor { get; init; }
    public required float FillLightEnergy { get; init; }
    public required SceneColor RimLightColor { get; init; }
    public required float RimLightEnergy { get; init; }
    public required bool ShadowsEnabled { get; init; }

    public required SceneColor SkyTopColor { get; init; }
    public required SceneColor SkyHorizonColor { get; init; }
    public required SceneColor GroundColor { get; init; }
    public required float AmbientEnergy { get; init; }

    public required SceneColor FloorColor { get; init; }
    public required float FloorRoughness { get; init; }
    public required float FloorMetallic { get; init; }

    public required SceneColor CharacterBaseColor { get; init; }
    public required float CharacterRoughness { get; init; }
    public required float CharacterMetallic { get; init; }
    public required bool UseToonShading { get; init; }
    public required float OutlineThickness { get; init; }
    public required SceneColor OutlineColor { get; init; }

    public required float Exposure { get; init; }
    public required float Saturation { get; init; }
    public required float Contrast { get; init; }
    public required float GlowIntensity { get; init; }
    public required bool AmbientOcclusionEnabled { get; init; }
    public string? CustomSkyboxPath { get; init; }
    public float CustomSkyboxRotationDegrees { get; init; }
    public float CustomSkyboxEnergy { get; init; } = 1.0f;

    // --- Step 6.9 Color Grading LUT & Post-FX Curves ---
    public float BloomThreshold { get; init; } = 0.95f;
    public float VignetteIntensity { get; init; }
    public float VignetteSoftness { get; init; } = 0.48f;
    public SceneColor VignetteColor { get; init; } = new(0.02f, 0.02f, 0.04f, 1.0f);
    public bool? DofEnabledOverride { get; init; }
    public float DofBlurAmount { get; init; } = 0.08f;
    public float? DofFocusDistanceOverride { get; init; }
    public float DofTransitionMeters { get; init; } = 2.5f;
    public BuiltInLutPresetId LutPreset { get; init; } = BuiltInLutPresetId.None;
    public string? LutFilePath { get; init; }
    public float LutIntensity { get; init; } = 1.0f;

    public static EvaluatedEnvironmentState FromPreset(
        LookbookPresetId presetId,
        EnvironmentCue? cue = null,
        EnvironmentTrack? track = null)
    {
        var def = LookbookPresetCatalog.Get(presetId);
        var baseSkyboxPath = track is { CustomSkyboxEnabled: true } && !string.IsNullOrWhiteSpace(track.CustomSkyboxPath)
            ? track.CustomSkyboxPath
            : null;
        var resolvedSkyboxPath = !string.IsNullOrWhiteSpace(cue?.CustomSkyboxPathOverride)
            ? cue!.CustomSkyboxPathOverride
            : baseSkyboxPath;
        var resolvedSkyboxRot = cue?.CustomSkyboxRotationOverride ?? track?.CustomSkyboxRotationDegrees ?? 0f;
        var resolvedSkyboxEnergy = cue?.CustomSkyboxEnergyOverride ?? track?.CustomSkyboxEnergy ?? 1.0f;
        var postFx = track?.PostFx;
        var resolvedExposure = cue?.ExposureOverride ?? postFx?.ExposureOverride ?? def.Exposure;
        var resolvedBloom = cue?.BloomIntensityOverride ?? postFx?.BloomIntensityOverride ?? def.GlowIntensity;
        var resolvedBloomThreshold = cue?.BloomThresholdOverride ?? postFx?.BloomThreshold ?? 0.95f;
        var resolvedVigIntensity = cue?.VignetteIntensityOverride ?? postFx?.VignetteIntensity ?? 0f;
        var resolvedVigSoftness = cue?.VignetteSoftnessOverride ?? postFx?.VignetteSoftness ?? 0.48f;
        var resolvedVigColor = postFx?.VignetteColor ?? new SceneColor(0.02f, 0.02f, 0.04f, 1.0f);
        var resolvedDofEnabled = cue?.DofEnabledOverride ?? postFx?.DofEnabledOverride;
        var resolvedDofBlur = cue?.DofBlurAmountOverride ?? postFx?.DofBlurAmount ?? 0.08f;
        var resolvedDofFocus = cue?.DofFocusDistanceOverride ?? postFx?.DofFocusDistanceOverride;
        var resolvedDofTrans = postFx?.DofTransitionMeters ?? 2.5f;
        var resolvedLutPreset = cue?.LutPresetOverride ?? postFx?.LutPreset ?? BuiltInLutPresetId.None;
        var resolvedLutPath = !string.IsNullOrWhiteSpace(cue?.LutFilePathOverride)
            ? cue!.LutFilePathOverride
            : postFx?.LutFilePath;
        if (cue?.LutPresetOverride is BuiltInLutPresetId cueLutPreset && cueLutPreset != BuiltInLutPresetId.CustomCubeFile)
            resolvedLutPath = null;
        var resolvedLutIntensity = cue?.LutIntensityOverride ?? postFx?.LutIntensity ?? 1.0f;

        return new EvaluatedEnvironmentState
        {
            ActivePreset = def.Id,
            ActiveTier = def.Tier,
            ActiveCueId = cue?.CueId,
            SunAzimuthDegrees = cue?.SunAzimuthDegreesOverride ?? def.SunAzimuthDegrees,
            SunElevationDegrees = cue?.SunElevationDegreesOverride ?? def.SunElevationDegrees,
            KeyLightColor = def.KeyLightColor,
            KeyLightEnergy = cue?.KeyLightEnergyOverride ?? def.KeyLightEnergy,
            FillLightColor = def.FillLightColor,
            FillLightEnergy = def.FillLightEnergy,
            RimLightColor = def.RimLightColor,
            RimLightEnergy = def.RimLightEnergy,
            ShadowsEnabled = def.ShadowsEnabled,
            SkyTopColor = def.SkyTopColor,
            SkyHorizonColor = def.SkyHorizonColor,
            GroundColor = def.GroundColor,
            AmbientEnergy = def.AmbientEnergy,
            FloorColor = def.FloorColor,
            FloorRoughness = def.FloorRoughness,
            FloorMetallic = def.FloorMetallic,
            CharacterBaseColor = def.CharacterBaseColor,
            CharacterRoughness = def.CharacterRoughness,
            CharacterMetallic = def.CharacterMetallic,
            UseToonShading = def.UseToonShading,
            OutlineThickness = def.OutlineThickness,
            OutlineColor = def.OutlineColor,
            Exposure = resolvedExposure,
            Saturation = def.Saturation,
            Contrast = def.Contrast,
            GlowIntensity = resolvedBloom,
            AmbientOcclusionEnabled = def.AmbientOcclusionEnabled,
            CustomSkyboxPath = resolvedSkyboxPath,
            CustomSkyboxRotationDegrees = resolvedSkyboxRot,
            CustomSkyboxEnergy = resolvedSkyboxEnergy,
            BloomThreshold = resolvedBloomThreshold,
            VignetteIntensity = resolvedVigIntensity,
            VignetteSoftness = resolvedVigSoftness,
            VignetteColor = resolvedVigColor,
            DofEnabledOverride = resolvedDofEnabled,
            DofBlurAmount = resolvedDofBlur,
            DofFocusDistanceOverride = resolvedDofFocus,
            DofTransitionMeters = resolvedDofTrans,
            LutPreset = resolvedLutPreset,
            LutFilePath = resolvedLutPath,
            LutIntensity = resolvedLutIntensity
        };
    }

    public static EvaluatedEnvironmentState Blend(EvaluatedEnvironmentState from, EvaluatedEnvironmentState to, float t)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);

        var alpha = Math.Clamp(t, 0f, 1f);
        var snapToTarget = alpha >= 0.5f;
        var dominant = snapToTarget ? to : from;

        return new EvaluatedEnvironmentState
        {
            ActivePreset = dominant.ActivePreset,
            ActiveTier = dominant.ActiveTier,
            ActiveCueId = to.ActiveCueId ?? from.ActiveCueId,
            SunAzimuthDegrees = TimelineMath.LerpAngleDegrees(from.SunAzimuthDegrees, to.SunAzimuthDegrees, alpha),
            SunElevationDegrees = TimelineMath.LerpScalar(from.SunElevationDegrees, to.SunElevationDegrees, alpha),
            KeyLightColor = SceneColor.Lerp(from.KeyLightColor, to.KeyLightColor, alpha),
            KeyLightEnergy = TimelineMath.LerpScalar(from.KeyLightEnergy, to.KeyLightEnergy, alpha),
            FillLightColor = SceneColor.Lerp(from.FillLightColor, to.FillLightColor, alpha),
            FillLightEnergy = TimelineMath.LerpScalar(from.FillLightEnergy, to.FillLightEnergy, alpha),
            RimLightColor = SceneColor.Lerp(from.RimLightColor, to.RimLightColor, alpha),
            RimLightEnergy = TimelineMath.LerpScalar(from.RimLightEnergy, to.RimLightEnergy, alpha),
            ShadowsEnabled = dominant.ShadowsEnabled,
            SkyTopColor = SceneColor.Lerp(from.SkyTopColor, to.SkyTopColor, alpha),
            SkyHorizonColor = SceneColor.Lerp(from.SkyHorizonColor, to.SkyHorizonColor, alpha),
            GroundColor = SceneColor.Lerp(from.GroundColor, to.GroundColor, alpha),
            AmbientEnergy = TimelineMath.LerpScalar(from.AmbientEnergy, to.AmbientEnergy, alpha),
            FloorColor = SceneColor.Lerp(from.FloorColor, to.FloorColor, alpha),
            FloorRoughness = TimelineMath.LerpScalar(from.FloorRoughness, to.FloorRoughness, alpha),
            FloorMetallic = TimelineMath.LerpScalar(from.FloorMetallic, to.FloorMetallic, alpha),
            CharacterBaseColor = SceneColor.Lerp(from.CharacterBaseColor, to.CharacterBaseColor, alpha),
            CharacterRoughness = TimelineMath.LerpScalar(from.CharacterRoughness, to.CharacterRoughness, alpha),
            CharacterMetallic = TimelineMath.LerpScalar(from.CharacterMetallic, to.CharacterMetallic, alpha),
            UseToonShading = dominant.UseToonShading,
            OutlineThickness = dominant.UseToonShading
                ? TimelineMath.LerpScalar(from.OutlineThickness, to.OutlineThickness, alpha)
                : 0f,
            OutlineColor = SceneColor.Lerp(from.OutlineColor, to.OutlineColor, alpha),
            Exposure = TimelineMath.LerpScalar(from.Exposure, to.Exposure, alpha),
            Saturation = TimelineMath.LerpScalar(from.Saturation, to.Saturation, alpha),
            Contrast = TimelineMath.LerpScalar(from.Contrast, to.Contrast, alpha),
            GlowIntensity = TimelineMath.LerpScalar(from.GlowIntensity, to.GlowIntensity, alpha),
            AmbientOcclusionEnabled = dominant.AmbientOcclusionEnabled,
            CustomSkyboxPath = dominant.CustomSkyboxPath,
            CustomSkyboxRotationDegrees = TimelineMath.LerpAngleDegrees(from.CustomSkyboxRotationDegrees, to.CustomSkyboxRotationDegrees, alpha),
            CustomSkyboxEnergy = TimelineMath.LerpScalar(from.CustomSkyboxEnergy, to.CustomSkyboxEnergy, alpha),
            BloomThreshold = TimelineMath.LerpScalar(from.BloomThreshold, to.BloomThreshold, alpha),
            VignetteIntensity = TimelineMath.LerpScalar(from.VignetteIntensity, to.VignetteIntensity, alpha),
            VignetteSoftness = TimelineMath.LerpScalar(from.VignetteSoftness, to.VignetteSoftness, alpha),
            VignetteColor = SceneColor.Lerp(from.VignetteColor, to.VignetteColor, alpha),
            DofEnabledOverride = dominant.DofEnabledOverride,
            DofBlurAmount = TimelineMath.LerpScalar(from.DofBlurAmount, to.DofBlurAmount, alpha),
            DofFocusDistanceOverride = (from.DofFocusDistanceOverride, to.DofFocusDistanceOverride) switch
            {
                (float a, float b) => TimelineMath.LerpScalar(a, b, alpha),
                (float a, null) => snapToTarget ? null : a,
                (null, float b) => snapToTarget ? b : null,
                _ => null
            },
            DofTransitionMeters = TimelineMath.LerpScalar(from.DofTransitionMeters, to.DofTransitionMeters, alpha),
            LutPreset = dominant.LutPreset,
            LutFilePath = dominant.LutFilePath,
            LutIntensity = TimelineMath.LerpScalar(from.LutIntensity, to.LutIntensity, alpha)
        };
    }
}

/// <summary>
/// Active audio clip evaluation result at an explicit timestamp <c>t</c>.
/// </summary>
public sealed record EvaluatedAudioClipSample(
    string AudioTrackId,
    string ClipId,
    string Label,
    string AssetPath,
    AudioBusRole Role,
    float SourceTimeSeconds,
    float EffectiveGain,
    string? TargetCharacterTrackId,
    LipSyncMode LipSyncMode = LipSyncMode.Auto,
    string? LipSyncDataPath = null,
    float LipSyncGain = 1.0f);

/// <summary>
/// Complete deterministic scene snapshot evaluated at an explicit timestamp <see cref="TimeSeconds"/>.
/// </summary>
public sealed record TimelineEvaluationSample
{
    public required float TimeSeconds { get; init; }
    public required int FrameIndex { get; init; }
    public required IReadOnlyList<EvaluatedCharacterState> CharacterStates { get; init; }
    public required IReadOnlyDictionary<string, EvaluatedCharacterState> CharactersByTrackId { get; init; }
    public required EvaluatedCameraState Camera { get; init; }
    public required EvaluatedEnvironmentState Environment { get; init; }
    public required IReadOnlyList<EvaluatedAudioClipSample> ActiveAudioClips { get; init; }
    public IReadOnlyList<ActiveSyncPairSample> ActiveSyncPairs { get; init; } = [];
    public IReadOnlyDictionary<string, SceneTransform> PropTransformsById { get; init; } = new Dictionary<string, SceneTransform>(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, SceneTransform> SceneryTransformsById { get; init; } = new Dictionary<string, SceneTransform>(StringComparer.Ordinal);
    public IReadOnlyList<EvaluatedSceneLightState> Lights { get; init; } = [];
    public IReadOnlyDictionary<string, EvaluatedSceneLightState> LightsById { get; init; } = new Dictionary<string, EvaluatedSceneLightState>(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, float>> ShaderUniformAudioDeltas { get; init; } = new Dictionary<string, IReadOnlyDictionary<string, float>>(StringComparer.Ordinal);
    public EvaluatedAudioLevels AudioLevels { get; init; }
}

/// <summary>
/// Deterministic compiled multi-track timeline produced from a <see cref="SceneProject"/>.
/// </summary>
public sealed record CompiledTimeline
{
    public required string ProjectId { get; init; }
    public required int FrameRate { get; init; }
    public required float TotalDuration { get; init; }
    public required IReadOnlyList<CompiledCharacterTrack> CharacterTracks { get; init; }
    public required CameraTrack CameraTrack { get; init; }
    public required EnvironmentTrack EnvironmentTrack { get; init; }
    public required IReadOnlyList<AudioTrack> AudioTracks { get; init; }
    public required IReadOnlyList<CompileDiagnostic> Diagnostics { get; init; }
    public IReadOnlyList<SceneProp> Props { get; init; } = [];
    public IReadOnlyList<SceneScenery> Sceneries { get; init; } = [];
    public IReadOnlyList<MultiCharacterSyncGroup> SyncGroups { get; init; } = [];
    public IReadOnlyList<SceneLight> Lights { get; init; } = [];
    public IReadOnlyList<CustomShaderAttachment> CustomShaders { get; init; } = [];
    public IReadOnlyList<float> TimelineBeatTimes { get; init; } = [];
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, AudioWaveformData?> _audioWaveformCache = new(StringComparer.OrdinalIgnoreCase);
    public ILipSyncDataProvider? DefaultLipSyncProvider { get; init; }
    public Func<string, AudioWaveformData?>? AudioWaveformProvider { get; init; }

    public bool HasErrors => Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);

    /// <summary>
    /// Deterministically evaluates all characters (including multi-timeline layers, prop steering, Contact IK,
    /// multi-character sync locks, and audio-driven lip-sync), camera shots, Lookbook environment cues,
    /// and audio clips at explicit timestamp <paramref name="timeSeconds"/>.
    /// </summary>
    public TimelineEvaluationSample Evaluate(
        float timeSeconds,
        IReadOnlyDictionary<string, CharacterBoneAnchors>? liveBoneAnchors = null,
        ILipSyncDataProvider? lipSyncProvider = null,
        CameraRenderOverride? cameraOverride = null)
    {
        var clampedTime = TotalDuration > 0f ? Math.Clamp(timeSeconds, 0f, TotalDuration) : 0f;
        var frameIndex = (int)MathF.Floor((clampedTime * FrameRate) + 1e-4f);

        var activeAudio = EvaluateAudioAt(clampedTime);
        var provider = lipSyncProvider ?? DefaultLipSyncProvider;
        var lipSyncByChar = EvaluateLipSyncByCharacter(activeAudio, provider);

        Dictionary<string, SceneProp>? propsById = null;
        var propTransformsById = new Dictionary<string, SceneTransform>(Props.Count, StringComparer.Ordinal);
        if (Props.Count > 0)
        {
            propsById = new Dictionary<string, SceneProp>(Props.Count, StringComparer.Ordinal);
            for (var p = 0; p < Props.Count; p++)
            {
                var prop = Props[p];
                var evalT = TransformCueEvaluator.EvaluateStaticTransform(prop.Transform, prop.TransformCues, clampedTime);
                var mutated = prop.TransformCues is { Count: > 0 };
                if (PathSplineEvaluator.TryEvaluateTrackPaths(
                        prop.PathSplines,
                        evalT,
                        clampedTime,
                        out var propPathT,
                        out var propGovSpline,
                        out _))
                {
                    evalT = ApplyPostPathTransformCues(propPathT, prop.TransformCues, propGovSpline!, clampedTime);
                    mutated = true;
                }

                propTransformsById[prop.PropId] = evalT;
                propsById[prop.PropId] = mutated ? prop with { Transform = evalT } : prop;
            }
        }

        var sceneryTransformsById = new Dictionary<string, SceneTransform>(Sceneries.Count, StringComparer.Ordinal);
        for (var s = 0; s < Sceneries.Count; s++)
        {
            var sc = Sceneries[s];
            sceneryTransformsById[sc.SceneryId] = TransformCueEvaluator.EvaluateStaticTransform(sc.Transform, sc.TransformCues, clampedTime);
        }

        var charList = new List<EvaluatedCharacterState>(CharacterTracks.Count);
        var charById = new Dictionary<string, EvaluatedCharacterState>(CharacterTracks.Count, StringComparer.Ordinal);
        for (var i = 0; i < CharacterTracks.Count; i++)
        {
            var eval = CharacterTracks[i].Evaluate(clampedTime, propsById);
            if (eval.IsVisible && !eval.IsMuted &&
                lipSyncByChar is not null &&
                lipSyncByChar.TryGetValue(eval.TrackId, out var lipPose) &&
                lipPose.IsActive)
            {
                eval = eval with { LipSyncPose = lipPose };
            }

            charList.Add(eval);
            charById[eval.TrackId] = eval;
        }

        // Apply active multi-character synchronization locks (approach steering, spatial alignment,
        // post-sync world continuity, and hand Contact IK handoff).
        var activeSyncPairs = ApplyMultiCharacterSyncAt(clampedTime, charList, charById, propsById);

        var camera = EvaluateCameraAt(clampedTime, charList, charById, liveBoneAnchors, propsById, activeAudio, cameraOverride);
        var environment = EvaluateEnvironmentAt(clampedTime, activeAudio);

        var evaluatedLights = new List<EvaluatedSceneLightState>(Lights.Count);
        var lightsById = new Dictionary<string, EvaluatedSceneLightState>(Lights.Count, StringComparer.Ordinal);
        for (var l = 0; l < Lights.Count; l++)
        {
            var light = Lights[l];
            EvaluatedSceneLightState evalLight;
            if (light.AudioReactive is { Enabled: true } reactive)
            {
                var baseLight = SceneLightEvaluator.EvaluateAtTime(light, clampedTime);
                if (TryEvaluateAudioReactiveOutput(reactive, clampedTime, activeAudio, out var boost))
                {
                    var combinedEnergy = MathF.Max(0f, baseLight.Energy + boost);
                    evalLight = baseLight with
                    {
                        Energy = combinedEnergy,
                        Enabled = (baseLight.Enabled || light.Enabled) && combinedEnergy > 1e-5f
                    };
                }
                else
                {
                    evalLight = baseLight;
                }
            }
            else
            {
                evalLight = SceneLightEvaluator.EvaluateAtTime(light, clampedTime);
            }

            evaluatedLights.Add(evalLight);
            lightsById[evalLight.LightId] = evalLight;
        }

        var (shaderAudioDeltas, audioLevels) = EvaluateShaderAudioAt(clampedTime, activeAudio);

        return new TimelineEvaluationSample
        {
            TimeSeconds = clampedTime,
            FrameIndex = frameIndex,
            CharacterStates = charList,
            CharactersByTrackId = charById,
            Camera = camera,
            Environment = environment,
            ActiveAudioClips = activeAudio,
            ActiveSyncPairs = activeSyncPairs,
            PropTransformsById = propTransformsById,
            SceneryTransformsById = sceneryTransformsById,
            Lights = evaluatedLights,
            LightsById = lightsById,
            ShaderUniformAudioDeltas = shaderAudioDeltas,
            AudioLevels = audioLevels
        };
    }

    private static readonly AudioReactiveBinding DefaultRmsLevelBinding = new()
    {
        Mode = AudioReactiveMode.RmsEnvelope,
        Threshold = 0f,
        Gain = 1f,
        WindowSeconds = 0.06f,
        Enabled = true
    };

    private static readonly AudioReactiveBinding DefaultPeakLevelBinding = new()
    {
        Mode = AudioReactiveMode.PeakAmplitude,
        Threshold = 0f,
        Gain = 1f,
        WindowSeconds = 0.06f,
        Enabled = true
    };

    private static readonly AudioReactiveBinding DefaultBeatLevelBinding = new()
    {
        Mode = AudioReactiveMode.BeatPulse,
        Threshold = 0f,
        Gain = 1f,
        BeatDecaySeconds = 0.18f,
        Enabled = true
    };

    private (AudioWaveformData? Waveform, float EvalTimeSeconds) ResolveAudioReactiveSource(
        AudioReactiveBinding binding,
        float sceneTimeSeconds,
        List<EvaluatedAudioClipSample> activeAudio)
    {
        if (binding.Mode == AudioReactiveMode.BeatPulse || activeAudio.Count == 0)
            return (null, sceneTimeSeconds);

        EvaluatedAudioClipSample? matchedClip = null;
        if (!string.IsNullOrWhiteSpace(binding.AudioTrackId))
        {
            for (var i = 0; i < activeAudio.Count; i++)
            {
                if (string.Equals(activeAudio[i].AudioTrackId, binding.AudioTrackId, StringComparison.Ordinal))
                {
                    matchedClip = activeAudio[i];
                    break;
                }
            }
        }
        else
        {
            matchedClip = activeAudio[0];
        }

        if (matchedClip is null || string.IsNullOrWhiteSpace(matchedClip.AssetPath))
            return (null, sceneTimeSeconds);

        var wf = ResolveCachedWaveform(matchedClip.AssetPath);
        return (wf, matchedClip.SourceTimeSeconds);
    }

    private bool TryEvaluateAudioReactiveOutput(
        AudioReactiveBinding binding,
        float sceneTimeSeconds,
        List<EvaluatedAudioClipSample> activeAudio,
        out float value)
    {
        value = 0f;
        if (!binding.Enabled)
            return false;

        var (wf, evalTime) = ResolveAudioReactiveSource(binding, sceneTimeSeconds, activeAudio);
        var hasSource = binding.Mode == AudioReactiveMode.BeatPulse
            ? TimelineBeatTimes.Count > 0
            : wf is not null;
        if (!hasSource)
            return false;

        value = AudioReactiveEvaluator.EvaluateOutput(wf, evalTime, binding, TimelineBeatTimes);
        return float.IsFinite(value);
    }

    private (IReadOnlyDictionary<string, IReadOnlyDictionary<string, float>> Deltas, EvaluatedAudioLevels Levels) EvaluateShaderAudioAt(
        float sceneTimeSeconds,
        List<EvaluatedAudioClipSample> activeAudio)
    {
        if (CustomShaders.Count == 0)
            return (new Dictionary<string, IReadOnlyDictionary<string, float>>(StringComparer.Ordinal), default);

        var anyEnabled = false;
        Dictionary<string, IReadOnlyDictionary<string, float>>? deltasByShader = null;

        for (var i = 0; i < CustomShaders.Count; i++)
        {
            var shader = CustomShaders[i];
            if (!shader.Enabled)
                continue;

            anyEnabled = true;
            if (shader.AudioReactiveUniforms is not { Count: > 0 })
                continue;

            Dictionary<string, float>? perUniform = null;
            foreach (var (uName, binding) in shader.AudioReactiveUniforms)
            {
                if (string.IsNullOrWhiteSpace(uName) || binding is not { Enabled: true })
                    continue;

                if (TryEvaluateAudioReactiveOutput(binding, sceneTimeSeconds, activeAudio, out var delta))
                {
                    perUniform ??= new Dictionary<string, float>(StringComparer.Ordinal);
                    perUniform[uName] = delta;
                }
            }

            if (perUniform is not null)
            {
                deltasByShader ??= new Dictionary<string, IReadOnlyDictionary<string, float>>(StringComparer.Ordinal);
                deltasByShader[shader.ShaderId] = perUniform;
            }
        }

        EvaluatedAudioLevels levels = default;
        if (anyEnabled && (activeAudio.Count > 0 || TimelineBeatTimes.Count > 0))
        {
            AudioWaveformData? primaryWf = null;
            var primaryTime = sceneTimeSeconds;
            if (activeAudio.Count > 0 && !string.IsNullOrWhiteSpace(activeAudio[0].AssetPath))
            {
                primaryWf = ResolveCachedWaveform(activeAudio[0].AssetPath);
                primaryTime = activeAudio[0].SourceTimeSeconds;
            }

            var rms = primaryWf is not null
                ? AudioReactiveEvaluator.EvaluateNormalized(primaryWf, primaryTime, DefaultRmsLevelBinding)
                : 0f;
            var peak = primaryWf is not null
                ? AudioReactiveEvaluator.EvaluateNormalized(primaryWf, primaryTime, DefaultPeakLevelBinding)
                : 0f;
            var beat = TimelineBeatTimes.Count > 0
                ? AudioReactiveEvaluator.EvaluateNormalized(null, sceneTimeSeconds, DefaultBeatLevelBinding, TimelineBeatTimes)
                : 0f;
            levels = new EvaluatedAudioLevels(rms, peak, beat);
        }

        return (deltasByShader ?? new Dictionary<string, IReadOnlyDictionary<string, float>>(StringComparer.Ordinal), levels);
    }

    private AudioWaveformData? ResolveCachedWaveform(string filePath)
    {
        return _audioWaveformCache.GetOrAdd(filePath, path =>
        {
            if (AudioWaveformProvider is not null)
                return AudioWaveformProvider(path);

            if (AudioWaveformExtractor.TryExtractFromWavFile(path, out var wf, out _))
                return wf;
            return null;
        });
    }

    private List<ActiveSyncPairSample> ApplyMultiCharacterSyncAt(
        float timeSeconds,
        List<EvaluatedCharacterState> charList,
        Dictionary<string, EvaluatedCharacterState> charById,
        IReadOnlyDictionary<string, SceneProp>? propsById)
    {
        var active = new List<ActiveSyncPairSample>();
        if (SyncGroups.Count == 0)
            return active;

        var tracksById = new Dictionary<string, CompiledCharacterTrack>(CharacterTracks.Count, StringComparer.Ordinal);
        for (var i = 0; i < CharacterTracks.Count; i++)
            tracksById[CharacterTracks[i].Track.TrackId] = CharacterTracks[i];

        // Process sync groups chronologically so multiple sequential syncs compose deterministically.
        var orderedSyncs = SyncGroups.Count == 1
            ? SyncGroups
            : SyncGroups.OrderBy(s => s.StartTime).ThenBy(s => s.SyncId, StringComparer.Ordinal).ToArray();

        for (var i = 0; i < orderedSyncs.Count; i++)
        {
            var sync = orderedSyncs[i];
            if (sync.DurationSeconds <= 0f)
                continue;

            if (!charById.TryGetValue(sync.LeaderCharacterTrackId, out var leader) ||
                !charById.TryGetValue(sync.FollowerCharacterTrackId, out var follower) ||
                !leader.IsVisible || !follower.IsVisible)
            {
                continue;
            }

            if (!tracksById.TryGetValue(sync.LeaderCharacterTrackId, out var leaderTrack) ||
                !tracksById.TryGetValue(sync.FollowerCharacterTrackId, out var followerTrack))
            {
                continue;
            }

            // 1. Pre-sync approach steering: if the follower has contiguous RootMotion locomotion leading
            // directly into sync.StartTime, smoothly steer that walk toward the sync meeting transform.
            if (timeSeconds < sync.StartTime)
            {
                var prevSyncEnd = i > 0 ? orderedSyncs[i - 1].EndTime : 0f;
                if (TryFindPreSyncLocomotionWindow(followerTrack, sync.StartTime, prevSyncEnd, out var steerStart) &&
                    timeSeconds >= steerStart && sync.StartTime > steerStart + 1e-4f)
                {
                    var leaderAtStart = leaderTrack.Evaluate(sync.StartTime, propsById).WorldTransform;
                    var targetAtStart = sync.ComputeFollowerTargetTransform(leaderAtStart, follower.WorldTransform.Scale);
                    var followerAtStart = followerTrack.Evaluate(sync.StartTime, propsById).WorldTransform;
                    var progress = Math.Clamp((timeSeconds - steerStart) / (sync.StartTime - steerStart), 0f, 1f);
                    var smooth = TimelineMath.EvaluateCurve(KeyframeInterpolation.SmoothStep, progress);

                    var posDelta = targetAtStart.Position - followerAtStart.Position;
                    var yawDelta = ShortestAngleDeltaDegrees(followerAtStart.YawDegrees, targetAtStart.YawDegrees);
                    var steeredTransform = follower.WorldTransform with
                    {
                        Position = follower.WorldTransform.Position + (posDelta * smooth),
                        YawDegrees = NormalizeDegrees(follower.WorldTransform.YawDegrees + (yawDelta * smooth))
                    };

                    UpdateEvaluatedCharacterTransform(follower.TrackId, steeredTransform, charList, charById);
                }

                continue;
            }

            // 2. Active sync window [sync.StartTime .. sync.EndTime].
            if (timeSeconds <= sync.EndTime)
            {
                var ikWeight = sync.EvaluateWeight(timeSeconds);
                var posWeight = sync.ReturnToTrackAfterSync
                    ? ikWeight
                    : sync.EvaluateEntryWeight(timeSeconds);

                if (posWeight > 1e-4f)
                {
                    var (cuedPosInSync, cuedYawInSync) = HasTransformCueChannelInWindow(
                        followerTrack.Track.TransformCues,
                        sync.StartTime,
                        timeSeconds);
                    var targetFollowerTransform = sync.ComputeFollowerTargetTransform(
                        leader.WorldTransform,
                        follower.WorldTransform.Scale);

                    var blendedPos = cuedPosInSync
                        ? follower.WorldTransform.Position
                        : SceneVec3.Lerp(follower.WorldTransform.Position, targetFollowerTransform.Position, posWeight);
                    var blendedYaw = cuedYawInSync
                        ? follower.WorldTransform.YawDegrees
                        : TimelineMath.LerpAngleDegrees(follower.WorldTransform.YawDegrees, targetFollowerTransform.YawDegrees, posWeight);
                    var syncedTransform = follower.WorldTransform with
                    {
                        Position = blendedPos,
                        YawDegrees = blendedYaw
                    };
                    UpdateEvaluatedCharacterTransform(follower.TrackId, syncedTransform, charList, charById);
                }

                if (ikWeight > 1e-4f)
                {
                    active.Add(new ActiveSyncPairSample(
                        SyncId: sync.SyncId,
                        Label: sync.Label,
                        LeaderCharacterTrackId: sync.LeaderCharacterTrackId,
                        FollowerCharacterTrackId: sync.FollowerCharacterTrackId,
                        Weight: ikWeight,
                        EnableHandContactIk: sync.EnableHandContactIk,
                        LeaderContactLimb: sync.LeaderContactLimb,
                        FollowerContactLimb: sync.FollowerContactLimb,
                        ContactHeightRatio: sync.ContactHeightRatio));
                }

                continue;
            }

            // 3. Post-sync spatial continuity (timeSeconds > sync.EndTime):
            // Keep the follower continuing smoothly from its sync-end position & heading rather than teleporting back,
            // unless the user placed an explicit post-sync transform cue on that channel.
            if (!sync.ReturnToTrackAfterSync)
            {
                var (cuedPosAfterSync, cuedYawAfterSync) = HasTransformCueChannelInWindow(
                    followerTrack.Track.TransformCues,
                    sync.EndTime,
                    timeSeconds);
                if (cuedPosAfterSync && cuedYawAfterSync)
                    continue;

                var leaderAtEnd = leaderTrack.Evaluate(sync.EndTime, propsById).WorldTransform;
                var syncEndTransform = sync.ComputeFollowerTargetTransform(leaderAtEnd, follower.WorldTransform.Scale);
                var baseAtEnd = followerTrack.Evaluate(sync.EndTime, propsById).WorldTransform;
                var baseAtNow = followerTrack.Evaluate(timeSeconds, propsById).WorldTransform;

                var rawDeltaPos = baseAtNow.Position - baseAtEnd.Position;
                var rawDeltaYaw = ShortestAngleDeltaDegrees(baseAtEnd.YawDegrees, baseAtNow.YawDegrees);
                var headingOffset = ShortestAngleDeltaDegrees(baseAtEnd.YawDegrees, syncEndTransform.YawDegrees);
                var rotatedDelta = RotateXZDegrees(rawDeltaPos, headingOffset);

                var continuedTransform = follower.WorldTransform with
                {
                    Position = cuedPosAfterSync ? follower.WorldTransform.Position : syncEndTransform.Position + rotatedDelta,
                    YawDegrees = cuedYawAfterSync ? follower.WorldTransform.YawDegrees : NormalizeDegrees(syncEndTransform.YawDegrees + rawDeltaYaw)
                };

                UpdateEvaluatedCharacterTransform(follower.TrackId, continuedTransform, charList, charById);
            }
        }

        return active;
    }

    internal static SceneTransform ApplyPostPathTransformCues(
        SceneTransform pathTransform,
        IReadOnlyList<SceneTransformCue>? cues,
        MotionPathSpline govSpline,
        float sceneTimeSeconds)
    {
        if (cues is null || cues.Count == 0 ||
            govSpline.LoopMode != PathLoopMode.HoldEnd ||
            sceneTimeSeconds <= govSpline.EndTime + 1e-5f)
        {
            return pathTransform;
        }

        var pos = pathTransform.Position;
        var pitch = pathTransform.PitchDegrees;
        var yaw = pathTransform.YawDegrees;
        var roll = pathTransform.RollDegrees;
        var scale = pathTransform.Scale;

        var ordered = TransformCueEvaluator.OrderCues(cues);
        for (var i = 0; i < ordered.Count; i++)
        {
            var cue = ordered[i];
            if (cue.StartTime <= govSpline.EndTime + 1e-5f)
                continue;
            if (cue.StartTime > sceneTimeSeconds + 1e-5f)
                break;

            if (cue.Position is SceneVec3 p)
                pos = p;
            if (cue.PitchDegrees is float px && float.IsFinite(px))
                pitch = px;
            if (cue.YawDegrees is float y && float.IsFinite(y))
                yaw = y;
            if (cue.RollDegrees is float rz && float.IsFinite(rz))
                roll = rz;
            if (cue.Scale is float s && float.IsFinite(s) && s > 0f)
                scale = s;
        }

        return new SceneTransform(pos, yaw, scale, pitch, roll);
    }

    private static (bool HasMove, bool HasYaw) HasTransformCueChannelInWindow(
        IReadOnlyList<SceneTransformCue>? cues,
        float windowStartSeconds,
        float windowEndSeconds)
    {
        if (cues is null || cues.Count == 0)
            return (false, false);

        var hasMove = false;
        var hasYaw = false;
        for (var i = 0; i < cues.Count; i++)
        {
            var cue = cues[i];
            if (cue.StartTime < windowStartSeconds - 1e-5f || cue.StartTime > windowEndSeconds + 1e-5f)
                continue;

            if (cue.Position.HasValue)
                hasMove = true;
            if (cue.YawDegrees.HasValue)
                hasYaw = true;
        }

        return (hasMove, hasYaw);
    }

    internal static bool TryFindPreSyncLocomotionWindow(
        CompiledCharacterTrack followerTrack,
        float syncStartSceneTime,
        float minSceneTime,
        out float steerStartSceneTime)
    {
        steerStartSceneTime = syncStartSceneTime;
        if (!followerTrack.Track.EnableRootMotion || followerTrack.Layers.Count == 0)
            return false;

        // Inspect the root-driving layer for contiguous RootMotion segments ending at or spanning syncStartSceneTime.
        CompiledCharacterTimelineLayer? rootLayer = null;
        for (var i = 0; i < followerTrack.Layers.Count; i++)
        {
            var layer = followerTrack.Layers[i];
            if (!layer.Layer.Muted && !layer.CompiledGraphTrack.HasErrors && layer.CompiledGraphTrack.Segments.Count > 0)
            {
                rootLayer = layer;
                break;
            }
        }

        if (rootLayer is null)
            return false;

        var localSyncStart = syncStartSceneTime - rootLayer.Layer.StartOffsetSeconds;
        if (localSyncStart <= 1e-4f)
            return false;

        var segments = rootLayer.CompiledGraphTrack.Segments;
        var scan = -1;
        for (var s = segments.Count - 1; s >= 0; s--)
        {
            var seg = segments[s];
            if (seg.StartTime <= localSyncStart + 1e-3f && seg.EndTime >= localSyncStart - 0.15f)
            {
                scan = s;
                break;
            }
        }

        if (scan < 0)
            return false;

        var minLocal = MathF.Max(0f, minSceneTime - rootLayer.Layer.StartOffsetSeconds);
        var found = false;
        var localSteerStart = localSyncStart;

        while (scan >= 0 && segments[scan].EndTime > minLocal)
        {
            var seg = segments[scan];
            if (seg.MotionMode == MotionMode.RootMotion &&
                seg.AffectedBodyParts.HasFlag(BodyPartMask.HipsRoot) &&
                (seg.RootVelocityMetersPerSecond ?? 0f) > 0f)
            {
                localSteerStart = MathF.Max(minLocal, seg.StartTime);
                found = true;
                scan--;
            }
            else
            {
                break;
            }
        }

        if (!found || localSyncStart - localSteerStart < 0.15f)
            return false;

        steerStartSceneTime = rootLayer.Layer.StartOffsetSeconds + localSteerStart;
        return true;
    }

    private static void UpdateEvaluatedCharacterTransform(
        string trackId,
        SceneTransform newTransform,
        List<EvaluatedCharacterState> charList,
        Dictionary<string, EvaluatedCharacterState> charById)
    {
        if (!charById.TryGetValue(trackId, out var existing))
            return;

        var updated = existing with
        {
            WorldTransform = newTransform,
            DefaultAnchors = CharacterBoneAnchors.FromRootTransform(newTransform)
        };

        charById[trackId] = updated;
        for (var c = 0; c < charList.Count; c++)
        {
            if (string.Equals(charList[c].TrackId, trackId, StringComparison.Ordinal))
            {
                charList[c] = updated;
                break;
            }
        }
    }

    private static float ShortestAngleDeltaDegrees(float fromDeg, float toDeg)
    {
        return ((toDeg - fromDeg) % 360f + 540f) % 360f - 180f;
    }

    private static float NormalizeDegrees(float deg)
    {
        return ((deg % 360f) + 540f) % 360f - 180f;
    }

    private static SceneVec3 RotateXZDegrees(SceneVec3 vec, float yawDegrees)
    {
        var rad = yawDegrees * (MathF.PI / 180f);
        var cos = MathF.Cos(rad);
        var sin = MathF.Sin(rad);
        return new SceneVec3(
            (vec.X * cos) + (vec.Z * sin),
            vec.Y,
            -(vec.X * sin) + (vec.Z * cos));
    }

    private static Dictionary<string, LipSyncPoseSample>? EvaluateLipSyncByCharacter(
        List<EvaluatedAudioClipSample> activeAudio,
        ILipSyncDataProvider? provider)
    {
        if (activeAudio.Count == 0 || provider is null)
            return null;

        Dictionary<string, LipSyncPoseSample>? map = null;
        for (var i = 0; i < activeAudio.Count; i++)
        {
            var clip = activeAudio[i];
            if (string.IsNullOrWhiteSpace(clip.TargetCharacterTrackId) ||
                clip.LipSyncMode == LipSyncMode.Off ||
                clip.EffectiveGain <= 1e-4f ||
                clip.LipSyncGain <= 1e-4f)
            {
                continue;
            }

            var gain = Math.Clamp(clip.EffectiveGain * clip.LipSyncGain, 0f, 2f);
            LipSyncPoseSample? sample = null;

            switch (clip.LipSyncMode)
            {
                case LipSyncMode.RhubarbJson:
                    if (!string.IsNullOrWhiteSpace(clip.LipSyncDataPath) &&
                        provider.TryGetRhubarbTrack(clip.LipSyncDataPath, out var rTrack) &&
                        rTrack is not null)
                    {
                        sample = rTrack.Evaluate(clip.SourceTimeSeconds, gain);
                    }
                    break;

                case LipSyncMode.AudioEnvelope:
                    if (provider.TryGetAudioEnvelope(clip.AssetPath, out var env) && env is not null)
                        sample = env.Evaluate(clip.SourceTimeSeconds, gain);
                    break;

                case LipSyncMode.Auto:
                    if (!string.IsNullOrWhiteSpace(clip.LipSyncDataPath) &&
                        provider.TryGetRhubarbTrack(clip.LipSyncDataPath, out var autoRhubarb) &&
                        autoRhubarb is not null)
                    {
                        sample = autoRhubarb.Evaluate(clip.SourceTimeSeconds, gain);
                    }
                    else if (provider.TryGetAudioEnvelope(clip.AssetPath, out var autoEnv) && autoEnv is not null)
                    {
                        sample = autoEnv.Evaluate(clip.SourceTimeSeconds, gain);
                    }
                    break;
            }

            if (sample is null || !sample.IsActive)
                continue;

            map ??= new Dictionary<string, LipSyncPoseSample>(StringComparer.Ordinal);
            map[clip.TargetCharacterTrackId] = map.TryGetValue(clip.TargetCharacterTrackId, out var existing)
                ? LipSyncPoseSample.Combine(existing, sample)
                : sample;
        }

        return map;
    }

    private EvaluatedCameraState EvaluateCameraAt(
        float timeSeconds,
        List<EvaluatedCharacterState> charList,
        Dictionary<string, EvaluatedCharacterState> charById,
        IReadOnlyDictionary<string, CharacterBoneAnchors>? liveBoneAnchors,
        IReadOnlyDictionary<string, SceneProp>? propsById,
        List<EvaluatedAudioClipSample> activeAudio,
        CameraRenderOverride? cameraOverride = null)
    {
        if (cameraOverride is { HasOverride: true })
        {
            if (cameraOverride.FixedPosition is SceneVec3 fixedPos && cameraOverride.FixedTarget is SceneVec3 fixedTarget)
            {
                return new EvaluatedCameraState
                {
                    IsTrackEnabled = true,
                    HasActiveShot = true,
                    ActiveShotId = "override_fixed_camera",
                    Preset = DirectorShotPreset.ManualKeyframes,
                    Position = fixedPos,
                    LookAtTarget = fixedTarget,
                    FovDegrees = cameraOverride.FixedFovDegrees ?? 50f
                };
            }
        }

        CameraShot? activeShot = null;
        var forceTrackEnabled = false;
        if (cameraOverride is { HasOverride: true })
        {
            if (!string.IsNullOrWhiteSpace(cameraOverride.ShotId))
            {
                activeShot = CameraTrack.Shots.FirstOrDefault(
                    s => string.Equals(s.ShotId, cameraOverride.ShotId, StringComparison.Ordinal));
                if (activeShot is not null)
                    forceTrackEnabled = true;
            }
            else if (cameraOverride.DirectorPreset is DirectorShotPreset preset)
            {
                activeShot = new CameraShot
                {
                    ShotId = $"override_{preset}",
                    Label = CameraShot.GetPresetDisplayName(preset),
                    StartTime = 0f,
                    DurationSeconds = MathF.Max(0.1f, TotalDuration),
                    Preset = preset,
                    TargetCharacterTrackId = cameraOverride.TargetCharacterTrackId
                };
                forceTrackEnabled = true;
            }
        }

        activeShot ??= SelectActiveCameraShot(timeSeconds);
        if (activeShot is null)
        {
            var defaultFov = 50f;
            if (CameraTrack.FovAudioReactive is { Enabled: true } trackFovAr &&
                TryEvaluateAudioReactiveOutput(trackFovAr, timeSeconds, activeAudio, out var defaultFovDelta))
            {
                defaultFov = Math.Clamp(defaultFov + defaultFovDelta, 10f, 140f);
            }

            return new EvaluatedCameraState
            {
                IsTrackEnabled = CameraTrack.Enabled,
                HasActiveShot = false,
                Position = new SceneVec3(0f, 1.8f, 4.2f),
                LookAtTarget = new SceneVec3(0f, 1.0f, 0f),
                FovDegrees = defaultFov
            };
        }

        var resolvedTrackId = ResolveTargetCharacterTrackId(activeShot.TargetCharacterTrackId, charList, charById);
        var targetAnchors = ResolveCharacterAnchors(resolvedTrackId, charById, liveBoneAnchors);

        Func<float, CharacterBoneAnchors>? historicalSampler = null;
        float? discontinuityBoundaryTime = null;
        if (resolvedTrackId is not null)
        {
            var compiledChar = CharacterTracks.FirstOrDefault(
                ct => string.Equals(ct.Track.TrackId, resolvedTrackId, StringComparison.Ordinal));
            if (compiledChar is not null)
            {
                historicalSampler = sampleTime => compiledChar.Evaluate(sampleTime, propsById).DefaultAnchors;
                discontinuityBoundaryTime = FindLatestTransformDiscontinuityTime(compiledChar, timeSeconds);
            }
        }

        var camState = DirectorAssistSolver.EvaluateShot(
            activeShot,
            timeSeconds,
            targetAnchors,
            historicalSampler,
            isTrackEnabled: forceTrackEnabled || CameraTrack.Enabled,
            discontinuityBoundaryTime: discontinuityBoundaryTime);

        var fovReactive = activeShot.FovAudioReactive ?? CameraTrack.FovAudioReactive;
        if (fovReactive is { Enabled: true } &&
            TryEvaluateAudioReactiveOutput(fovReactive, timeSeconds, activeAudio, out var fovDelta))
        {
            camState = camState with { FovDegrees = Math.Clamp(camState.FovDegrees + fovDelta, 10f, 140f) };
        }

        return camState;
    }

    private float? FindLatestTransformDiscontinuityTime(CompiledCharacterTrack targetChar, float timeSeconds)
    {
        float? latest = null;
        AccumulateLatestCueTime(targetChar.Track.TransformCues, timeSeconds, ref latest);

        // If the target character is a follower of an active sync group, an instantaneous transform cue
        // on the sync leader also teleports the follower and should snap Director Assist cameras cleanly.
        for (var i = 0; i < SyncGroups.Count; i++)
        {
            var sync = SyncGroups[i];
            if (!string.Equals(sync.FollowerCharacterTrackId, targetChar.Track.TrackId, StringComparison.Ordinal))
                continue;
            if (timeSeconds < sync.StartTime - 1e-5f)
                continue;
            if (timeSeconds > sync.EndTime + 1e-5f && sync.ReturnToTrackAfterSync)
                continue;

            var leaderTrack = CharacterTracks.FirstOrDefault(
                ct => string.Equals(ct.Track.TrackId, sync.LeaderCharacterTrackId, StringComparison.Ordinal));
            if (leaderTrack is not null)
                AccumulateLatestCueTime(leaderTrack.Track.TransformCues, timeSeconds, ref latest);
        }

        return latest;
    }

    private static void AccumulateLatestCueTime(
        IReadOnlyList<SceneTransformCue>? cues,
        float timeSeconds,
        ref float? latest)
    {
        if (cues is null || cues.Count == 0)
            return;

        for (var i = 0; i < cues.Count; i++)
        {
            var cue = cues[i];
            if (!cue.HasAnyChannel || cue.StartTime > timeSeconds + 1e-5f)
                continue;

            if (latest is null || cue.StartTime > latest.Value)
                latest = cue.StartTime;
        }
    }

    private CameraShot? SelectActiveCameraShot(float timeSeconds)
    {
        var shots = CameraTrack.Shots;
        if (shots.Count == 0)
            return null;

        // Cut-on-entry semantics: prefer the latest-starting shot covering [StartTime, EndTime).
        for (var i = shots.Count - 1; i >= 0; i--)
        {
            var shot = shots[i];
            if (timeSeconds >= shot.StartTime && timeSeconds < shot.EndTime)
                return shot;
        }

        // At exact end of the final shot, hold its ending frame rather than dropping camera.
        var last = shots[^1];
        if (timeSeconds >= last.EndTime && MathF.Abs(timeSeconds - TotalDuration) <= 1e-4f)
            return last;

        return null;
    }

    private static string? ResolveTargetCharacterTrackId(
        string? requestedTrackId,
        List<EvaluatedCharacterState> charList,
        Dictionary<string, EvaluatedCharacterState> charById)
    {
        if (!string.IsNullOrWhiteSpace(requestedTrackId) && charById.ContainsKey(requestedTrackId))
            return requestedTrackId;

        var firstVisible = charList.FirstOrDefault(c => c.IsVisible && !c.IsMuted);
        return firstVisible?.TrackId ?? (charList.Count > 0 ? charList[0].TrackId : null);
    }

    private static CharacterBoneAnchors ResolveCharacterAnchors(
        string? trackId,
        Dictionary<string, EvaluatedCharacterState> charById,
        IReadOnlyDictionary<string, CharacterBoneAnchors>? liveBoneAnchors)
    {
        if (trackId is not null)
        {
            if (liveBoneAnchors is not null && liveBoneAnchors.TryGetValue(trackId, out var live))
                return live;

            if (charById.TryGetValue(trackId, out var evaluated))
                return evaluated.DefaultAnchors;
        }

        return CharacterBoneAnchors.FromRootTransform(SceneTransform.Identity);
    }

    private EvaluatedEnvironmentState EvaluateEnvironmentAt(
        float timeSeconds,
        List<EvaluatedAudioClipSample> activeAudio)
    {
        var baseState = EvaluatedEnvironmentState.FromPreset(EnvironmentTrack.DefaultPreset, cue: null, track: EnvironmentTrack);
        var cues = EnvironmentTrack.Cues;
        var current = baseState;

        if (cues.Count > 0)
        {
            for (var i = 0; i < cues.Count; i++)
            {
                var cue = cues[i];
                if (timeSeconds < cue.StartTime)
                    break;

                var target = EvaluatedEnvironmentState.FromPreset(cue.Preset, cue, EnvironmentTrack);
                if (cue.TransitionDurationSeconds <= 1e-5f)
                {
                    current = target;
                }
                else
                {
                    var blendProgress = Math.Clamp((timeSeconds - cue.StartTime) / cue.TransitionDurationSeconds, 0f, 1f);
                    current = blendProgress >= 1f
                        ? target
                        : EvaluatedEnvironmentState.Blend(current, target, TimelineMath.EvaluateCurve(KeyframeInterpolation.SmoothStep, blendProgress));
                }
            }
        }

        var evaluated = PostFxCurveEvaluator.ApplyCurves(EnvironmentTrack, current, timeSeconds);

        var postFx = EnvironmentTrack.PostFx;
        if (postFx is not null)
        {
            var glow = evaluated.GlowIntensity;
            var exposure = evaluated.Exposure;
            var modified = false;

            if (postFx.BloomAudioReactive is { Enabled: true } bloomAr &&
                TryEvaluateAudioReactiveOutput(bloomAr, timeSeconds, activeAudio, out var bloomBoost))
            {
                glow = Math.Clamp(glow + bloomBoost, 0f, 4f);
                modified = true;
            }

            if (postFx.ExposureAudioReactive is { Enabled: true } expAr &&
                TryEvaluateAudioReactiveOutput(expAr, timeSeconds, activeAudio, out var expDelta))
            {
                exposure = Math.Clamp(exposure + expDelta, 0.05f, 8f);
                modified = true;
            }

            if (modified)
            {
                evaluated = evaluated with
                {
                    GlowIntensity = glow,
                    Exposure = exposure
                };
            }
        }

        return evaluated;
    }

    private List<EvaluatedAudioClipSample> EvaluateAudioAt(float timeSeconds)
    {
        var active = new List<EvaluatedAudioClipSample>();
        if (AudioTracks.Count == 0)
            return active;

        var anySolo = AudioTracks.Any(t => t.Solo);
        for (var tIdx = 0; tIdx < AudioTracks.Count; tIdx++)
        {
            var track = AudioTracks[tIdx];
            if (track.Muted || (anySolo && !track.Solo) || track.Volume <= 0f)
                continue;

            for (var cIdx = 0; cIdx < track.Clips.Count; cIdx++)
            {
                var clip = track.Clips[cIdx];
                if (timeSeconds < clip.StartTime || timeSeconds >= clip.EndTime)
                    continue;

                var localElapsed = timeSeconds - clip.StartTime;
                var remaining = clip.EndTime - timeSeconds;

                var fadeInGain = clip.FadeInSeconds > 1e-5f
                    ? Math.Clamp(localElapsed / clip.FadeInSeconds, 0f, 1f)
                    : 1f;
                var fadeOutGain = clip.FadeOutSeconds > 1e-5f
                    ? Math.Clamp(remaining / clip.FadeOutSeconds, 0f, 1f)
                    : 1f;

                var effectiveGain = track.Volume * clip.Volume * fadeInGain * fadeOutGain;
                active.Add(new EvaluatedAudioClipSample(
                    AudioTrackId: track.TrackId,
                    ClipId: clip.ClipId,
                    Label: clip.Label,
                    AssetPath: clip.AssetPath,
                    Role: track.Role,
                    SourceTimeSeconds: clip.TrimStartSeconds + localElapsed,
                    EffectiveGain: effectiveGain,
                    TargetCharacterTrackId: clip.TargetCharacterTrackId,
                    LipSyncMode: clip.LipSyncMode,
                    LipSyncDataPath: clip.LipSyncDataPath,
                    LipSyncGain: clip.LipSyncGain));
            }
        }

        return active;
    }
}

/// <summary>
/// Compiles a <see cref="SceneProject"/> and all referenced per-character <see cref="SceneGraph.SceneFlowGraph"/>s
/// (including multiple ordered timeline layers and compile-time <c>BODY_PART_CONFLICT</c> warnings)
/// into a deterministic <see cref="CompiledTimeline"/>.
/// </summary>
public static class TimelineCompiler
{
    public static CompiledTimeline Compile(
        SceneProject project,
        AnimationLibrary library,
        CompatibilityGraph? compatibilityGraph = null,
        IClipMetadataProvider? clipMetadataProvider = null,
        CompileOptions? options = null,
        ILipSyncDataProvider? lipSyncDataProvider = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(library);

        compatibilityGraph ??= CompatibilityGraph.Build(library);
        var diagnostics = new List<CompileDiagnostic>();

        foreach (var err in project.Validate())
        {
            diagnostics.Add(new CompileDiagnostic(
                DiagnosticSeverity.Error,
                "INVALID_PROJECT",
                err));
        }

        var compiledCharacters = new List<CompiledCharacterTrack>(project.CharacterTracks.Count);
        var maxEndTime = 0f;

        foreach (var charTrack in project.CharacterTracks)
        {
            var effectiveLayers = charTrack.EffectiveTimelines;
            var compiledLayers = new List<CompiledCharacterTimelineLayer>(effectiveLayers.Count);

            for (var layerIdx = 0; layerIdx < effectiveLayers.Count; layerIdx++)
            {
                var layer = effectiveLayers[layerIdx];
                if (!project.CharacterGraphs.TryGetValue(layer.GraphId, out var graph))
                {
                    diagnostics.Add(new CompileDiagnostic(
                        DiagnosticSeverity.Error,
                        "MISSING_CHARACTER_GRAPH",
                        $"CharacterTrack '{charTrack.TrackId}' timeline '{layer.LayerId}' references missing graph '{layer.GraphId}'."));
                    continue;
                }

                var compiledGraph = SceneGraphCompiler.Compile(
                    graph,
                    library,
                    compatibilityGraph,
                    clipMetadataProvider,
                    options);

                var layerPrefix = effectiveLayers.Count > 1
                    ? $"[{charTrack.DisplayName} / T{layerIdx} {layer.Name}]"
                    : $"[{charTrack.DisplayName}]";

                foreach (var diag in compiledGraph.Diagnostics)
                {
                    diagnostics.Add(diag with
                    {
                        Message = $"{layerPrefix} {diag.Message}"
                    });
                }

                var compiledLayer = new CompiledCharacterTimelineLayer
                {
                    Layer = layer,
                    PriorityIndex = layerIdx,
                    CompiledGraphTrack = compiledGraph
                };
                compiledLayers.Add(compiledLayer);

                if (compiledGraph.Segments.Count > 0 && compiledLayer.EndTime > maxEndTime)
                    maxEndTime = compiledLayer.EndTime;
            }

            if (compiledLayers.Count == 0)
                continue;

            var charHorizon = compiledLayers.Max(l => l.EndTime);
            var conflicts = DetectBodyPartConflicts(charTrack, compiledLayers, MathF.Max(charHorizon, project.DurationOverrideSeconds ?? 0f), diagnostics);

            var compiledChar = new CompiledCharacterTrack
            {
                Track = charTrack,
                CompiledGraphTrack = compiledLayers[0].CompiledGraphTrack,
                Layers = compiledLayers,
                BodyPartConflicts = conflicts
            };
            compiledCharacters.Add(compiledChar);

            // Advisory non-blocking body-type / race suggestion check (never prevents playback).
            if (charTrack.BodyTypes is { Count: > 0 })
            {
                var seenMismatchKey = new HashSet<string>(StringComparer.Ordinal);
                foreach (var layer in compiledLayers)
                {
                    foreach (var seg in layer.CompiledGraphTrack.Segments)
                    {
                        if (seg.IsBridgeSegment)
                            continue;
                        if (!library.TryGetAnimation(seg.AnimationId, out var anim) || anim is null)
                            continue;
                        if (BodyTypeCompatibility.Evaluate(charTrack.BodyTypes, anim.CompatibleBodyTypes) != BodyTypeMatchStatus.SuggestionMismatch)
                            continue;

                        var key = $"{seg.SourceNodeId}|{anim.Id}";
                        if (!seenMismatchKey.Add(key))
                            continue;

                        diagnostics.Add(new CompileDiagnostic(
                            DiagnosticSeverity.Info,
                            "BODY_TYPE_SUGGESTION",
                            $"[{charTrack.DisplayName}] Animation '{anim.EffectiveDisplayName}' suggests body type(s) [{BodyTypeCompatibility.FormatCsv(anim.CompatibleBodyTypes)}], while character has [{BodyTypeCompatibility.FormatCsv(charTrack.BodyTypes)}] (suggestion only).",
                            NodeId: seg.SourceNodeId));
                    }
                }
            }
        }

        foreach (var shot in project.CameraTrack.Shots)
        {
            if (shot.EndTime > maxEndTime)
                maxEndTime = shot.EndTime;
        }

        foreach (var cue in project.EnvironmentTrack.Cues)
        {
            var cueEnd = cue.StartTime + cue.TransitionDurationSeconds;
            if (cueEnd > maxEndTime)
                maxEndTime = cueEnd;
        }

        foreach (var ct in project.CharacterTracks)
        {
            foreach (var cue in ct.StateCues)
            {
                if (cue.StartTime > maxEndTime)
                    maxEndTime = cue.StartTime;
            }

            foreach (var span in ct.RagdollSpans)
            {
                if (!span.Enabled)
                    continue;

                var spanEnd = span.HoldUntilEnd ? span.StartTime + MathF.Max(1.0f, span.DurationSeconds) : span.EndTime;
                if (spanEnd > maxEndTime)
                    maxEndTime = spanEnd;
            }
        }

        foreach (var audioTrack in project.AudioTracks)
        {
            foreach (var clip in audioTrack.Clips)
            {
                if (clip.EndTime > maxEndTime)
                    maxEndTime = clip.EndTime;
            }
        }

        var propsById = project.Props.ToDictionary(p => p.PropId, p => p, StringComparer.Ordinal);
        foreach (var compiledChar in compiledCharacters)
        {
            foreach (var layer in compiledChar.Layers)
            {
                foreach (var seg in layer.CompiledGraphTrack.Segments)
                {
                    if (seg.PropAnchorTarget is PropAnchorTarget target)
                    {
                        if (!propsById.TryGetValue(target.PropId, out var prop) || prop.TryGetAnchor(target.AnchorId) is null)
                        {
                            diagnostics.Add(new CompileDiagnostic(
                                DiagnosticSeverity.Warning,
                                "MISSING_PROP_ANCHOR",
                                $"[{compiledChar.Track.DisplayName}] Node '{seg.SourceNodeId}' targets missing prop anchor '{target.PropId}:{target.AnchorId}'.",
                                NodeId: seg.IsBridgeSegment ? null : seg.SourceNodeId));
                        }
                    }
                }
            }
        }

        var compiledCharById = compiledCharacters.ToDictionary(c => c.Track.TrackId, c => c, StringComparer.Ordinal);
        foreach (var sync in project.SyncGroups)
        {
            if (sync.EndTime > maxEndTime)
                maxEndTime = sync.EndTime;

            if (!compiledCharById.TryGetValue(sync.LeaderCharacterTrackId, out var leaderChar) ||
                !compiledCharById.TryGetValue(sync.FollowerCharacterTrackId, out var followerChar))
            {
                diagnostics.Add(new CompileDiagnostic(
                    DiagnosticSeverity.Warning,
                    "MISSING_SYNC_CHARACTER",
                    $"Sync lock '{sync.Label}' references missing character track ('{sync.LeaderCharacterTrackId}' -> '{sync.FollowerCharacterTrackId}')."));
                continue;
            }

            // Warn when a sync lock would force a large spatial jump without preceding approach locomotion.
            var hasApproachWalk = CompiledTimeline.TryFindPreSyncLocomotionWindow(followerChar, sync.StartTime, 0f, out _);
            if (!hasApproachWalk)
            {
                var leaderAtStart = leaderChar.Evaluate(sync.StartTime, propsById);
                var followerAtStart = followerChar.Evaluate(sync.StartTime, propsById);
                var targetTransform = sync.ComputeFollowerTargetTransform(leaderAtStart.WorldTransform, followerAtStart.WorldTransform.Scale);
                var dx = targetTransform.Position.X - followerAtStart.WorldTransform.Position.X;
                var dz = targetTransform.Position.Z - followerAtStart.WorldTransform.Position.Z;
                var dist = MathF.Sqrt((dx * dx) + (dz * dz));
                if (dist > 1.2f)
                {
                    diagnostics.Add(new CompileDiagnostic(
                        DiagnosticSeverity.Warning,
                        "SYNC_DISTANCE_JUMP",
                        $"Sync lock '{sync.Label}' at {sync.StartTime:0.00}s pulls '{followerChar.Track.DisplayName}' {dist:0.00}m to meet '{leaderChar.Track.DisplayName}' with no preceding approach walk. Add a walk segment before {sync.StartTime:0.00}s or reposition the follower."));
                }
            }

            // Warn when leader and follower are in conflicting concrete stances (e.g., sitting vs standing) at sync midpoint.
            var midTime = sync.StartTime + (sync.DurationSeconds * 0.5f);
            var leaderStance = ResolveConcreteStanceAt(leaderChar, midTime, propsById);
            var followerStance = ResolveConcreteStanceAt(followerChar, midTime, propsById);
            if (ModularAnimation.AreStancesConflicting(leaderStance, followerStance))
            {
                diagnostics.Add(new CompileDiagnostic(
                    DiagnosticSeverity.Warning,
                    "SYNC_STANCE_MISMATCH",
                    $"Sync lock '{sync.Label}' at {sync.StartTime:0.00}s pairs '{leaderChar.Track.DisplayName}' ({leaderStance}) with '{followerChar.Track.DisplayName}' ({followerStance})."));
            }
        }

        foreach (var ct in project.CharacterTracks)
        {
            if (ct.TransformCues is { Count: > 0 })
            {
                foreach (var tc in ct.TransformCues)
                    maxEndTime = MathF.Max(maxEndTime, tc.StartTime + 0.25f);
            }

            if (ct.PathSplines is { Count: > 0 })
            {
                foreach (var sp in ct.PathSplines)
                {
                    if (sp.Enabled)
                        maxEndTime = MathF.Max(maxEndTime, sp.EndTime);
                }
            }
        }

        foreach (var prop in project.Props)
        {
            if (prop.TransformCues is { Count: > 0 })
            {
                foreach (var tc in prop.TransformCues)
                    maxEndTime = MathF.Max(maxEndTime, tc.StartTime + 0.25f);
            }

            if (prop.PathSplines is { Count: > 0 })
            {
                foreach (var sp in prop.PathSplines)
                {
                    if (sp.Enabled)
                        maxEndTime = MathF.Max(maxEndTime, sp.EndTime);
                }
            }
        }

        foreach (var sc in project.Sceneries)
        {
            if (sc.TransformCues is { Count: > 0 })
            {
                foreach (var tc in sc.TransformCues)
                    maxEndTime = MathF.Max(maxEndTime, tc.StartTime + 0.25f);
            }
        }

        foreach (var light in project.Lights)
        {
            if (light.TransformCues is { Count: > 0 })
            {
                foreach (var tc in light.TransformCues)
                    maxEndTime = MathF.Max(maxEndTime, tc.StartTime + 0.25f);
            }

            if (light.Cues is { Count: > 0 })
            {
                foreach (var lc in light.Cues)
                    maxEndTime = MathF.Max(maxEndTime, lc.StartTime + MathF.Max(0.25f, lc.TransitionSeconds));
            }
        }

        var totalDuration = project.DurationOverrideSeconds ?? maxEndTime;

        return new CompiledTimeline
        {
            ProjectId = project.ProjectId,
            FrameRate = project.FrameRate,
            TotalDuration = totalDuration,
            CharacterTracks = compiledCharacters,
            CameraTrack = project.CameraTrack,
            EnvironmentTrack = project.EnvironmentTrack,
            AudioTracks = project.AudioTracks.ToArray(),
            Diagnostics = diagnostics,
            Props = project.Props.ToArray(),
            Sceneries = project.Sceneries.ToArray(),
            SyncGroups = project.SyncGroups.ToArray(),
            Lights = project.Lights.ToArray(),
            CustomShaders = project.CustomShaders.ToArray(),
            TimelineBeatTimes = project.TimelineMarkers
                .Select(m => m.TimeSeconds)
                .OrderBy(t => t)
                .ToArray(),
            DefaultLipSyncProvider = lipSyncDataProvider
        };
    }

    private static string? ResolveConcreteStanceAt(
        CompiledCharacterTrack character,
        float sceneTimeSeconds,
        IReadOnlyDictionary<string, SceneProp> propsById)
    {
        var eval = character.Evaluate(sceneTimeSeconds, propsById);
        var seg = eval.PoseSample?.Primary?.Segment;
        if (seg is null)
            return null;

        if (ModularAnimation.IsConcreteStance(seg.ExitStance))
            return seg.ExitStance;
        if (ModularAnimation.IsConcreteStance(seg.EntryStance))
            return seg.EntryStance;

        return null;
    }

    private readonly record struct WorldSegmentSpan(
        float StartTime,
        float EndTime,
        BodyPartMask Mask,
        string? NodeId);

    private static IReadOnlyList<BodyPartConflict> DetectBodyPartConflicts(
        CharacterTrack character,
        List<CompiledCharacterTimelineLayer> layers,
        float horizonSeconds,
        List<CompileDiagnostic> diagnostics)
    {
        if (layers.Count < 2 || character.Muted)
            return [];

        var spansByLayer = new List<WorldSegmentSpan>[layers.Count];
        for (var i = 0; i < layers.Count; i++)
        {
            spansByLayer[i] = BuildWorldSpans(layers[i], horizonSeconds);
        }

        var conflicts = new List<BodyPartConflict>();

        for (var hi = 0; hi < layers.Count; hi++)
        {
            var hiLayer = layers[hi];
            if (hiLayer.Layer.Muted || hiLayer.CompiledGraphTrack.HasErrors || spansByLayer[hi].Count == 0)
                continue;

            for (var lo = hi + 1; lo < layers.Count; lo++)
            {
                var loLayer = layers[lo];
                if (loLayer.Layer.Muted || loLayer.CompiledGraphTrack.HasErrors || spansByLayer[lo].Count == 0)
                    continue;

                var pairRaw = new List<BodyPartConflict>();
                var hiSpans = spansByLayer[hi];
                var loSpans = spansByLayer[lo];

                for (var a = 0; a < hiSpans.Count; a++)
                {
                    var sHi = hiSpans[a];
                    for (var b = 0; b < loSpans.Count; b++)
                    {
                        var sLo = loSpans[b];
                        var ovStart = MathF.Max(sHi.StartTime, sLo.StartTime);
                        var ovEnd = MathF.Min(sHi.EndTime, sLo.EndTime);
                        if (ovEnd - ovStart <= 1e-4f)
                            continue;

                        var contested = sHi.Mask & sLo.Mask;
                        if (contested == BodyPartMask.None)
                            continue;

                        pairRaw.Add(new BodyPartConflict(
                            CharacterTrackId: character.TrackId,
                            HigherPriorityIndex: hi,
                            HigherLayerId: hiLayer.Layer.LayerId,
                            HigherLayerName: hiLayer.Layer.Name,
                            LowerPriorityIndex: lo,
                            LowerLayerId: loLayer.Layer.LayerId,
                            LowerLayerName: loLayer.Layer.Name,
                            StartTime: ovStart,
                            EndTime: ovEnd,
                            ConflictingParts: contested,
                            HigherNodeId: sHi.NodeId,
                            LowerNodeId: sLo.NodeId));
                    }
                }

                // Coalesce contiguous windows with identical contested masks so transitions emit clean warnings.
                pairRaw.Sort((x, y) => x.StartTime.CompareTo(y.StartTime));
                for (var c = 0; c < pairRaw.Count; c++)
                {
                    var item = pairRaw[c];
                    if (conflicts.Count > 0)
                    {
                        var prev = conflicts[^1];
                        if (prev.HigherPriorityIndex == item.HigherPriorityIndex &&
                            prev.LowerPriorityIndex == item.LowerPriorityIndex &&
                            prev.ConflictingParts == item.ConflictingParts &&
                            item.StartTime <= prev.EndTime + 1e-3f)
                        {
                            conflicts[^1] = prev with { EndTime = MathF.Max(prev.EndTime, item.EndTime) };
                            continue;
                        }
                    }

                    conflicts.Add(item);
                }
            }
        }

        for (var i = 0; i < conflicts.Count; i++)
        {
            var c = conflicts[i];
            var partsText = BodyPartMaskUtility.FormatDisplay(c.ConflictingParts);
            diagnostics.Add(new CompileDiagnostic(
                DiagnosticSeverity.Warning,
                "BODY_PART_CONFLICT",
                $"[{character.DisplayName}] Timeline {c.HigherPriorityIndex} ('{c.HigherLayerName}') overlaps Timeline {c.LowerPriorityIndex} ('{c.LowerLayerName}') on [{c.StartTime:0.00}s..{c.EndTime:0.00}s] for {partsText}. Timeline {c.HigherPriorityIndex} overrides contested bones.",
                NodeId: c.HigherNodeId));
        }

        return conflicts;
    }

    private static List<WorldSegmentSpan> BuildWorldSpans(CompiledCharacterTimelineLayer compiledLayer, float horizonSeconds)
    {
        var result = new List<WorldSegmentSpan>();
        var track = compiledLayer.CompiledGraphTrack;
        if (compiledLayer.Layer.Muted || track.HasErrors || track.TotalDuration <= 0f || track.Segments.Count == 0)
            return result;

        var offset = compiledLayer.Layer.StartOffsetSeconds;
        var loopCount = 1;
        if (compiledLayer.Layer.LoopLayer && horizonSeconds > offset + track.TotalDuration + 1e-4f)
        {
            loopCount = Math.Clamp((int)MathF.Ceiling((horizonSeconds - offset) / track.TotalDuration), 1, 64);
        }

        for (var loop = 0; loop < loopCount; loop++)
        {
            var loopBase = offset + (loop * track.TotalDuration);
            for (var s = 0; s < track.Segments.Count; s++)
            {
                var seg = track.Segments[s];
                var segStart = loopBase + seg.StartTime;
                var segEnd = loopBase + seg.EndTime;
                if (loop > 0 && horizonSeconds > 0f && segStart >= horizonSeconds)
                    break;
                if (loop > 0 && horizonSeconds > 0f && segEnd > horizonSeconds)
                    segEnd = horizonSeconds;

                if (segEnd - segStart > 1e-4f)
                {
                    result.Add(new WorldSegmentSpan(
                        segStart,
                        segEnd,
                        seg.AffectedBodyParts,
                        seg.IsBridgeSegment ? null : seg.SourceNodeId));
                }
            }
        }

        return result;
    }
}
