using System;
using System.Collections.Generic;
using System.Linq;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;
using ModularRender.Core.Compiler;
using ModularRender.Core.Graph;
using ModularRender.Core.Packs;

namespace ModularRender.Core.Timeline;

/// <summary>
/// Compiled representation of a single character track on a <see cref="CompiledTimeline"/>.
/// </summary>
public sealed record CompiledCharacterTrack
{
    public required CharacterTrack Track { get; init; }
    public required CompiledTrack CompiledGraphTrack { get; init; }

    public float StartTime => Track.StartOffsetSeconds;
    public float EndTime => Track.StartOffsetSeconds + CompiledGraphTrack.TotalDuration;

    /// <summary>
    /// Deterministically evaluates the character's local animation time, pose sample, and 3D world root transform
    /// at explicit scene timestamp <paramref name="sceneTimeSeconds"/>.
    /// </summary>
    public EvaluatedCharacterState Evaluate(float sceneTimeSeconds)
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
                PoseSample = null
            };
        }

        var duration = CompiledGraphTrack.TotalDuration;
        var elapsed = sceneTimeSeconds - Track.StartOffsetSeconds;

        if (duration <= 0f || CompiledGraphTrack.Segments.Count == 0)
        {
            return new EvaluatedCharacterState
            {
                TrackId = Track.TrackId,
                DisplayName = Track.DisplayName,
                IsVisible = true,
                IsMuted = false,
                IsWithinClipWindow = false,
                LocalTrackTimeSeconds = 0f,
                WorldTransform = Track.InitialTransform,
                DefaultAnchors = CharacterBoneAnchors.FromRootTransform(Track.InitialTransform),
                PoseSample = null
            };
        }

        float localTime;
        int completedLoops = 0;
        bool withinWindow;

        if (elapsed < 0f)
        {
            localTime = 0f;
            withinWindow = false;
        }
        else if (Track.LoopTrack && elapsed > duration)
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

        var poseSample = CompiledGraphTrack.Evaluate(localTime);
        var forwardMeters = Track.EnableRootMotion && elapsed > 0f
            ? (completedLoops * IntegrateRootDisplacement(CompiledGraphTrack, duration)) +
              IntegrateRootDisplacement(CompiledGraphTrack, localTime)
            : 0f;

        var scale = float.IsFinite(Track.InitialTransform.Scale) && Track.InitialTransform.Scale > 0f
            ? Track.InitialTransform.Scale
            : 1f;
        var worldPos = Track.InitialTransform.Position + (Track.InitialTransform.GetForwardVector() * (forwardMeters * scale));
        var worldTransform = new SceneTransform(worldPos, Track.InitialTransform.YawDegrees, scale);

        return new EvaluatedCharacterState
        {
            TrackId = Track.TrackId,
            DisplayName = Track.DisplayName,
            IsVisible = true,
            IsMuted = false,
            IsWithinClipWindow = withinWindow,
            LocalTrackTimeSeconds = localTime,
            WorldTransform = worldTransform,
            DefaultAnchors = CharacterBoneAnchors.FromRootTransform(worldTransform),
            PoseSample = poseSample
        };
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

            if (seg.MotionMode != MotionMode.RootMotion)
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
}

/// <summary>
/// Deterministic per-character state at an explicit timeline timestamp.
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

    public static EvaluatedEnvironmentState FromPreset(LookbookPresetId presetId, EnvironmentCue? cue = null)
    {
        var def = LookbookPresetCatalog.Get(presetId);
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
            Exposure = cue?.ExposureOverride ?? def.Exposure,
            Saturation = def.Saturation,
            Contrast = def.Contrast,
            GlowIntensity = def.GlowIntensity,
            AmbientOcclusionEnabled = def.AmbientOcclusionEnabled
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
            AmbientOcclusionEnabled = dominant.AmbientOcclusionEnabled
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
    string? TargetCharacterTrackId);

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

    public bool HasErrors => Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);

    /// <summary>
    /// Deterministically evaluates all characters, camera shots (including Director Assist presets and cuts),
    /// Lookbook environment cues, and audio clips at explicit timestamp <paramref name="timeSeconds"/>.
    /// </summary>
    public TimelineEvaluationSample Evaluate(
        float timeSeconds,
        IReadOnlyDictionary<string, CharacterBoneAnchors>? liveBoneAnchors = null)
    {
        var clampedTime = TotalDuration > 0f ? Math.Clamp(timeSeconds, 0f, TotalDuration) : 0f;
        var frameIndex = (int)MathF.Floor((clampedTime * FrameRate) + 1e-4f);

        var charList = new List<EvaluatedCharacterState>(CharacterTracks.Count);
        var charById = new Dictionary<string, EvaluatedCharacterState>(CharacterTracks.Count, StringComparer.Ordinal);
        for (var i = 0; i < CharacterTracks.Count; i++)
        {
            var eval = CharacterTracks[i].Evaluate(clampedTime);
            charList.Add(eval);
            charById[eval.TrackId] = eval;
        }

        var camera = EvaluateCameraAt(clampedTime, charList, charById, liveBoneAnchors);
        var environment = EvaluateEnvironmentAt(clampedTime);
        var activeAudio = EvaluateAudioAt(clampedTime);

        return new TimelineEvaluationSample
        {
            TimeSeconds = clampedTime,
            FrameIndex = frameIndex,
            CharacterStates = charList,
            CharactersByTrackId = charById,
            Camera = camera,
            Environment = environment,
            ActiveAudioClips = activeAudio
        };
    }

    private EvaluatedCameraState EvaluateCameraAt(
        float timeSeconds,
        List<EvaluatedCharacterState> charList,
        Dictionary<string, EvaluatedCharacterState> charById,
        IReadOnlyDictionary<string, CharacterBoneAnchors>? liveBoneAnchors)
    {
        var activeShot = SelectActiveCameraShot(timeSeconds);
        if (activeShot is null)
        {
            return new EvaluatedCameraState
            {
                IsTrackEnabled = CameraTrack.Enabled,
                HasActiveShot = false,
                Position = new SceneVec3(0f, 1.8f, 4.2f),
                LookAtTarget = new SceneVec3(0f, 1.0f, 0f),
                FovDegrees = 50f
            };
        }

        var resolvedTrackId = ResolveTargetCharacterTrackId(activeShot.TargetCharacterTrackId, charList, charById);
        var targetAnchors = ResolveCharacterAnchors(resolvedTrackId, charById, liveBoneAnchors);

        Func<float, CharacterBoneAnchors>? historicalSampler = null;
        if (resolvedTrackId is not null)
        {
            var compiledChar = CharacterTracks.FirstOrDefault(
                ct => string.Equals(ct.Track.TrackId, resolvedTrackId, StringComparison.Ordinal));
            if (compiledChar is not null)
                historicalSampler = sampleTime => compiledChar.Evaluate(sampleTime).DefaultAnchors;
        }

        return DirectorAssistSolver.EvaluateShot(
            activeShot,
            timeSeconds,
            targetAnchors,
            historicalSampler,
            isTrackEnabled: CameraTrack.Enabled);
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

    private EvaluatedEnvironmentState EvaluateEnvironmentAt(float timeSeconds)
    {
        var baseState = EvaluatedEnvironmentState.FromPreset(EnvironmentTrack.DefaultPreset);
        var cues = EnvironmentTrack.Cues;
        if (cues.Count == 0)
            return baseState;

        var current = baseState;
        for (var i = 0; i < cues.Count; i++)
        {
            var cue = cues[i];
            if (timeSeconds < cue.StartTime)
                break;

            var target = EvaluatedEnvironmentState.FromPreset(cue.Preset, cue);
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

        return current;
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
                    TargetCharacterTrackId: clip.TargetCharacterTrackId));
            }
        }

        return active;
    }
}

/// <summary>
/// Compiles a <see cref="SceneProject"/> and all referenced per-character <see cref="SceneGraph.SceneFlowGraph"/>s
/// into a deterministic <see cref="CompiledTimeline"/>.
/// </summary>
public static class TimelineCompiler
{
    public static CompiledTimeline Compile(
        SceneProject project,
        AnimationLibrary library,
        CompatibilityGraph? compatibilityGraph = null,
        IClipMetadataProvider? clipMetadataProvider = null,
        CompileOptions? options = null)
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
            if (!project.CharacterGraphs.TryGetValue(charTrack.GraphId, out var graph))
            {
                diagnostics.Add(new CompileDiagnostic(
                    DiagnosticSeverity.Error,
                    "MISSING_CHARACTER_GRAPH",
                    $"CharacterTrack '{charTrack.TrackId}' references missing graph '{charTrack.GraphId}'."));
                continue;
            }

            var compiledGraph = SceneGraphCompiler.Compile(
                graph,
                library,
                compatibilityGraph,
                clipMetadataProvider,
                options);

            foreach (var diag in compiledGraph.Diagnostics)
            {
                diagnostics.Add(diag with
                {
                    Message = $"[{charTrack.DisplayName}] {diag.Message}"
                });
            }

            var compiledChar = new CompiledCharacterTrack
            {
                Track = charTrack,
                CompiledGraphTrack = compiledGraph
            };
            compiledCharacters.Add(compiledChar);

            if (compiledGraph.Segments.Count > 0 && compiledChar.EndTime > maxEndTime)
                maxEndTime = compiledChar.EndTime;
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

        foreach (var audioTrack in project.AudioTracks)
        {
            foreach (var clip in audioTrack.Clips)
            {
                if (clip.EndTime > maxEndTime)
                    maxEndTime = clip.EndTime;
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
            Diagnostics = diagnostics
        };
    }
}
