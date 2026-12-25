using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Audio;
using ModularRender.Core.Physics;
using ModularRender.Core.Rigging;

namespace ModularRender.Core.Timeline;

/// <summary>
/// Built-in "Director Assist" smart camera presets plus manual keyframed camera mode.
/// </summary>
public enum DirectorShotPreset
{
    ManualKeyframes,
    EstablishingWide,
    MediumTracking,
    OverTheShoulder,
    CloseUpPortrait,
    HeroOrbit,
    DollyPath
}

/// <summary>
/// Audio track role for mixing and future Phase 3 Audio-Driven Auto Lip-Sync routing.
/// </summary>
public enum AudioBusRole
{
    Dialogue,
    Music,
    Sfx,
    Ambience
}

/// <summary>
/// A single ordered animation timeline layer owned by a <see cref="CharacterTrack"/>.
/// Priority is ascending by index: Timeline <c>0</c> has the highest priority (<c>0</c> overrides <c>1</c>, etc.).
/// </summary>
public sealed record CharacterTimelineLayer
{
    [JsonPropertyName("layer_id")]
    public required string LayerId { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("graph_id")]
    public required string GraphId { get; init; }

    [JsonPropertyName("start_offset_seconds")]
    public float StartOffsetSeconds { get; init; }

    [JsonPropertyName("loop_layer")]
    public bool LoopLayer { get; init; }

    [JsonPropertyName("muted")]
    public bool Muted { get; init; }

    /// <summary>
    /// Optional explicit override controlling whether this layer holds its boundary pose outside
    /// its active <c>[start_offset_seconds, end_time]</c> window. When <c>null</c>, the lowest-priority
    /// (base) layer holds its boundary pose while higher-priority overlay layers contribute only while active.
    /// </summary>
    [JsonPropertyName("hold_outside_window")]
    public bool? HoldOutsideWindow { get; init; }

    public IReadOnlyList<string> Validate(string characterTrackId)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(LayerId))
            errors.Add($"CharacterTrack '{characterTrackId}' timeline layer_id must not be empty.");
        if (string.IsNullOrWhiteSpace(Name))
            errors.Add($"CharacterTrack '{characterTrackId}' timeline '{LayerId}' name must not be empty.");
        if (string.IsNullOrWhiteSpace(GraphId))
            errors.Add($"CharacterTrack '{characterTrackId}' timeline '{LayerId}' graph_id must not be empty.");
        if (!float.IsFinite(StartOffsetSeconds) || StartOffsetSeconds < 0f)
            errors.Add($"CharacterTrack '{characterTrackId}' timeline '{LayerId}' start_offset_seconds must be >= 0.");
        return errors;
    }
}

/// <summary>
/// Timestamped character state override cue toggling costume/mesh part visibility and/or
/// secondary-motion (SpringBone) physics chains deterministically from <see cref="StartTime"/> onward.
/// Unspecified fields inherit the active state from the baseline track or earlier cues.
/// </summary>
public sealed record CharacterStateCue
{
    [JsonPropertyName("cue_id")]
    public required string CueId { get; init; }

    [JsonPropertyName("start_time")]
    public float StartTime { get; init; }

    [JsonPropertyName("label")]
    public string Label { get; init; } = "Part / Physics Cue";

    [JsonPropertyName("show_mesh_parts")]
    public IReadOnlyList<string> ShowMeshParts { get; init; } = [];

    [JsonPropertyName("hide_mesh_parts")]
    public IReadOnlyList<string> HideMeshParts { get; init; } = [];

    [JsonPropertyName("physics_enabled")]
    public bool? PhysicsEnabled { get; init; }

    [JsonPropertyName("enable_physics_chains")]
    public IReadOnlyList<string> EnablePhysicsChains { get; init; } = [];

    [JsonPropertyName("disable_physics_chains")]
    public IReadOnlyList<string> DisablePhysicsChains { get; init; } = [];

    [JsonIgnore]
    public bool HasMeshOverrides => ShowMeshParts.Count > 0 || HideMeshParts.Count > 0;

    [JsonIgnore]
    public bool HasPhysicsOverrides => PhysicsEnabled.HasValue || EnablePhysicsChains.Count > 0 || DisablePhysicsChains.Count > 0;

    [JsonIgnore]
    public string EffectiveLabel => string.IsNullOrWhiteSpace(Label) ? "State Cue" : Label;

    public IReadOnlyList<string> Validate(string characterTrackId)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(CueId))
            errors.Add($"CharacterTrack '{characterTrackId}' state cue cue_id must not be empty.");
        if (!float.IsFinite(StartTime) || StartTime < 0f)
            errors.Add($"CharacterTrack '{characterTrackId}' state cue '{CueId}' start_time must be >= 0.");
        return errors;
    }
}

/// <summary>
/// Evaluated deterministic mesh visibility and secondary-motion active state for a
/// <see cref="CharacterTrack"/> at a specific timeline timestamp.
/// </summary>
public sealed record EvaluatedCharacterStateSnapshot(
    IReadOnlySet<string> HiddenMeshParts,
    bool PhysicsEnabled,
    IReadOnlySet<string> DisabledPhysicsChains)
{
    public bool IsMeshPartHidden(string partName) => HiddenMeshParts.Contains(partName);

    public bool IsPhysicsChainActive(string chainName) =>
        PhysicsEnabled && !DisabledPhysicsChains.Contains(chainName);
}

/// <summary>
/// Deterministic pure-C# evaluator for <see cref="CharacterTrack.StateCues"/> at any explicit timestamp.
/// </summary>
public static class CharacterStateCueEvaluator
{
    public static EvaluatedCharacterStateSnapshot EvaluateAtTime(CharacterTrack track, float timeSeconds)
    {
        ArgumentNullException.ThrowIfNull(track);

        var hiddenParts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (track.HiddenMeshParts is { Count: > 0 })
        {
            foreach (var p in track.HiddenMeshParts)
            {
                if (!string.IsNullOrWhiteSpace(p))
                    hiddenParts.Add(p);
            }
        }

        var sm = track.SecondaryMotion ?? new SecondaryMotionSettings();
        var physicsEnabled = sm.Enabled;
        var disabledChains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (sm.DisabledChains is { Count: > 0 })
        {
            foreach (var c in sm.DisabledChains)
            {
                if (!string.IsNullOrWhiteSpace(c))
                    disabledChains.Add(c);
            }
        }

        if (track.StateCues is { Count: > 0 })
        {
            var orderedCues = track.StateCues
                .OrderBy(c => c.StartTime)
                .ThenBy(c => c.CueId, StringComparer.Ordinal);

            foreach (var cue in orderedCues)
            {
                if (cue.StartTime > timeSeconds + 1e-5f)
                    break;

                if (cue.ShowMeshParts is { Count: > 0 })
                {
                    foreach (var p in cue.ShowMeshParts)
                        hiddenParts.Remove(p);
                }

                if (cue.HideMeshParts is { Count: > 0 })
                {
                    foreach (var p in cue.HideMeshParts)
                    {
                        if (!string.IsNullOrWhiteSpace(p))
                            hiddenParts.Add(p);
                    }
                }

                if (cue.PhysicsEnabled.HasValue)
                    physicsEnabled = cue.PhysicsEnabled.Value;

                if (cue.EnablePhysicsChains is { Count: > 0 })
                {
                    foreach (var c in cue.EnablePhysicsChains)
                        disabledChains.Remove(c);
                }

                if (cue.DisablePhysicsChains is { Count: > 0 })
                {
                    foreach (var c in cue.DisablePhysicsChains)
                    {
                        if (!string.IsNullOrWhiteSpace(c))
                            disabledChains.Add(c);
                    }
                }
            }
        }

        return new EvaluatedCharacterStateSnapshot(hiddenParts, physicsEnabled, disabledChains);
    }

    public static bool HasAnyActivePhysicsAcrossTimeline(CharacterTrack track, IReadOnlyList<string> allChainNames)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (allChainNames.Count == 0)
            return false;

        var baseline = EvaluateAtTime(track, -1f);
        if (baseline.PhysicsEnabled && allChainNames.Any(c => !baseline.DisabledPhysicsChains.Contains(c)))
            return true;

        if (track.StateCues is { Count: > 0 })
        {
            foreach (var cue in track.StateCues)
            {
                var snap = EvaluateAtTime(track, cue.StartTime);
                if (snap.PhysicsEnabled && allChainNames.Any(c => !snap.DisabledPhysicsChains.Contains(c)))
                    return true;
            }
        }

        return false;
    }

    public static string ComputePhysicsCuesFingerprint(CharacterTrack track)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (track.StateCues is null || track.StateCues.Count == 0)
            return string.Empty;

        var sb = new StringBuilder();
        foreach (var cue in track.StateCues.OrderBy(c => c.StartTime).ThenBy(c => c.CueId, StringComparer.Ordinal))
        {
            if (!cue.HasPhysicsOverrides)
                continue;

            sb.Append(cue.StartTime.ToString("F3", CultureInfo.InvariantCulture))
              .Append(':')
              .Append(cue.PhysicsEnabled.HasValue ? (cue.PhysicsEnabled.Value ? "1" : "0") : "_")
              .Append(":+")
              .Append(string.Join(",", cue.EnablePhysicsChains.OrderBy(s => s, StringComparer.OrdinalIgnoreCase)))
              .Append(":-")
              .Append(string.Join(",", cue.DisablePhysicsChains.OrderBy(s => s, StringComparer.OrdinalIgnoreCase)))
              .Append(';');
        }

        return sb.ToString();
    }
}

/// <summary>
/// Per-character timeline track referencing one or more ordered <see cref="SceneGraph.SceneFlowGraph"/>
/// animation timelines (layers), along with initial 3D studio transform and playback policy.
/// </summary>
public sealed record CharacterTrack
{
    [JsonPropertyName("track_id")]
    public required string TrackId { get; init; }

    [JsonPropertyName("display_name")]
    public required string DisplayName { get; init; }

    [JsonPropertyName("graph_id")]
    public required string GraphId { get; init; }

    /// <summary>
    /// Optional ordered list of animation timelines owned by this character.
    /// Index <c>0</c> is the highest priority (<c>0</c> overrides <c>1</c>, <c>1</c> overrides <c>2</c>, etc.).
    /// When omitted or empty (legacy projects), a single Timeline 0 is synthesized from
    /// <see cref="GraphId"/>, <see cref="StartOffsetSeconds"/>, and <see cref="LoopTrack"/>.
    /// </summary>
    [JsonPropertyName("timelines")]
    public IReadOnlyList<CharacterTimelineLayer>? Timelines { get; init; }

    [JsonPropertyName("character_asset_path")]
    public string CharacterAssetPath { get; init; } = "characters/humanoid_mannequin.glb";

    [JsonPropertyName("pack_id")]
    public string? PackId { get; init; } = "builtin_starter";

    /// <summary>
    /// Optional user-defined body types / races for this character (e.g., <c>["humanoid"]</c>,
    /// <c>["bird"]</c>, <c>["cat"]</c>). Used for non-blocking animation compatibility suggestions.
    /// </summary>
    [JsonPropertyName("body_types")]
    public IReadOnlyList<string> BodyTypes { get; init; } = [];

    /// <summary>
    /// Optional user-defined humanoid bone-mapping overrides (canonical <see cref="HumanoidBone"/> -&gt;
    /// raw skeleton bone name, or empty string to explicitly unmap) for non-standard glTF/FBX/VRM/PMX rigs.
    /// </summary>
    [JsonPropertyName("bone_mapping_overrides")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<HumanoidBone, string>? BoneMappingOverrides { get; init; }

    /// <summary>
    /// Optional explicit physical character weight in kilograms (used by Step 5.2 Deterministic Object
    /// Deformation to scale couch/bed/cushion indentation depth). When omitted, falls back to
    /// <see cref="ContactPhysics"/> <c>MassKg</c> (default <c>70</c> kg).
    /// </summary>
    [JsonPropertyName("weight_kg")]
    public float? WeightKg { get; init; }

    public float GetEffectiveWeightKg()
    {
        if (WeightKg is float w && float.IsFinite(w) && w > 0f)
            return w;
        if (ContactPhysics is not null && float.IsFinite(ContactPhysics.MassKg) && ContactPhysics.MassKg > 0f)
            return ContactPhysics.MassKg;
        return 70.0f;
    }

    [JsonPropertyName("start_offset_seconds")]
    public float StartOffsetSeconds { get; init; }

    [JsonPropertyName("loop_track")]
    public bool LoopTrack { get; init; }

    [JsonPropertyName("enable_root_motion")]
    public bool EnableRootMotion { get; init; } = true;

    /// <summary>
    /// When <see langword="true"/> (default), root-motion travel distance scales proportionally with
    /// <see cref="InitialTransform"/> scale (so miniature/giant characters match their stride length).
    /// When <see langword="false"/>, root-motion animations cover their full authored world distance regardless of scale.
    /// </summary>
    [JsonPropertyName("scale_root_motion_with_character")]
    public bool ScaleRootMotionWithCharacterScale { get; init; } = true;

    [JsonPropertyName("initial_transform")]
    public SceneTransform InitialTransform { get; init; } = SceneTransform.Identity;

    [JsonPropertyName("tint_color")]
    public SceneColor? TintColor { get; init; }

    [JsonPropertyName("visible")]
    public bool Visible { get; init; } = true;

    [JsonPropertyName("muted")]
    public bool Muted { get; init; }

    /// <summary>
    /// Deterministic secondary-motion (SpringBone hair/cloth) simulation parameters for this character.
    /// </summary>
    [JsonPropertyName("secondary_motion")]
    public SecondaryMotionSettings SecondaryMotion { get; init; } = new();

    /// <summary>
    /// Baseline mesh / material part names hidden on this character starting at <c>t = 0</c>.
    /// </summary>
    [JsonPropertyName("hidden_mesh_parts")]
    public IReadOnlyList<string> HiddenMeshParts { get; init; } = [];

    /// <summary>
    /// Optional timestamped cues overriding mesh part visibility and/or SpringBone physics chains along the timeline.
    /// </summary>
    [JsonPropertyName("state_cues")]
    public IReadOnlyList<CharacterStateCue> StateCues { get; init; } = [];

    /// <summary>
    /// Optional instantaneous world-transform cues (Move / Rotate / Scale) applied at explicit timestamps along the timeline.
    /// </summary>
    [JsonPropertyName("transform_cues")]
    public IReadOnlyList<SceneTransformCue> TransformCues { get; init; } = [];

    /// <summary>
    /// Optional deterministic ragdoll physics spans transitioning this character from animation
    /// into simulated articulated ragdoll physics with inherited velocities and environment collisions.
    /// </summary>
    [JsonPropertyName("ragdoll_spans")]
    public IReadOnlyList<CharacterRagdollSpan> RagdollSpans { get; init; } = [];

    /// <summary>
    /// Deterministic character-to-character contact physics settings (punches, shoves, bumps,
    /// localized active-ragdoll recoil, and automatic knockdown into XPBD ragdoll).
    /// </summary>
    [JsonPropertyName("contact_physics")]
    public CharacterContactPhysicsSettings ContactPhysics { get; init; } = new();

    /// <summary>
    /// Deterministic soft-tissue / flesh physics settings (breasts, glutes, belly, thighs jiggle bones
    /// with collider compression and optional boneless blendshape/shader fallback).
    /// </summary>
    [JsonPropertyName("soft_tissue")]
    public CharacterSoftTissueSettings SoftTissue { get; init; } = new();

    /// <summary>
    /// Baseline facial expression, deterministic auto-blink, and eye/head look-at settings.
    /// </summary>
    [JsonPropertyName("expression_settings")]
    public CharacterExpressionSettings ExpressionSettings { get; init; } = new();

    /// <summary>
    /// Optional timestamped facial expression, blink, and eye look-at cues layered cleanly over audio lip-sync.
    /// </summary>
    [JsonPropertyName("expression_cues")]
    public IReadOnlyList<CharacterExpressionCue> ExpressionCues { get; init; } = [];

    /// <summary>
    /// Optional 3D viewport Bezier/Catmull-Rom motion path splines driving character movement along custom
    /// curves with ease-in/out speed curves (ideal for <c>in_place</c> locomotion).
    /// </summary>
    [JsonPropertyName("path_splines")]
    public IReadOnlyList<MotionPathSpline> PathSplines { get; init; } = [];

    /// <summary>
    /// Optional deterministic foot-locking and ground-contact post-pass settings for eliminating foot slide
    /// and floor penetration on retargeted clips and modular transitions.
    /// </summary>
    [JsonPropertyName("foot_locking")]
    public FootLockingSettings? FootLocking { get; init; }

    /// <summary>
    /// Returns the ordered timelines for this character (index <c>0</c> = highest priority).
    /// Synthesizes a single Timeline 0 from the legacy scalar fields when <see cref="Timelines"/> is empty.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<CharacterTimelineLayer> EffectiveTimelines =>
        Timelines is { Count: > 0 }
            ? Timelines
            :
            [
                new CharacterTimelineLayer
                {
                    LayerId = GetDefaultLayerId(TrackId),
                    Name = "Timeline 0",
                    GraphId = GraphId,
                    StartOffsetSeconds = StartOffsetSeconds,
                    LoopLayer = LoopTrack,
                    Muted = false
                }
            ];

    public static string GetDefaultLayerId(string trackId) => $"{trackId}_tl0";

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(TrackId))
            errors.Add("CharacterTrack track_id must not be empty.");
        if (string.IsNullOrWhiteSpace(DisplayName))
            errors.Add($"CharacterTrack '{TrackId}' display_name must not be empty.");
        if (string.IsNullOrWhiteSpace(GraphId))
            errors.Add($"CharacterTrack '{TrackId}' graph_id must not be empty.");
        if (!float.IsFinite(StartOffsetSeconds) || StartOffsetSeconds < 0f)
            errors.Add($"CharacterTrack '{TrackId}' start_offset_seconds must be >= 0.");
        if (!float.IsFinite(InitialTransform.Scale) || InitialTransform.Scale <= 0f)
            errors.Add($"CharacterTrack '{TrackId}' initial_transform.scale must be > 0.");
        if (WeightKg is float weightKg && (!float.IsFinite(weightKg) || weightKg < 5f || weightKg > 2000f))
            errors.Add($"CharacterTrack '{TrackId}' weight_kg must be in [5, 2000] when specified.");

        if (Timelines is { Count: > 0 })
        {
            var seenLayerIds = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < Timelines.Count; i++)
            {
                var layer = Timelines[i];
                if (!string.IsNullOrWhiteSpace(layer.LayerId) && !seenLayerIds.Add(layer.LayerId))
                    errors.Add($"CharacterTrack '{TrackId}' contains duplicate timeline layer_id '{layer.LayerId}'.");
                errors.AddRange(layer.Validate(TrackId));
            }
        }

        if (SecondaryMotion is not null)
            errors.AddRange(SecondaryMotion.Validate(TrackId));

        if (StateCues is { Count: > 0 })
        {
            var seenCueIds = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < StateCues.Count; i++)
            {
                var cue = StateCues[i];
                if (!string.IsNullOrWhiteSpace(cue.CueId) && !seenCueIds.Add(cue.CueId))
                    errors.Add($"CharacterTrack '{TrackId}' contains duplicate state cue_id '{cue.CueId}'.");
                errors.AddRange(cue.Validate(TrackId));
            }
        }

        if (RagdollSpans is { Count: > 0 })
        {
            var seenSpanIds = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < RagdollSpans.Count; i++)
            {
                var span = RagdollSpans[i];
                if (!string.IsNullOrWhiteSpace(span.SpanId) && !seenSpanIds.Add(span.SpanId))
                    errors.Add($"CharacterTrack '{TrackId}' contains duplicate ragdoll span_id '{span.SpanId}'.");
                errors.AddRange(span.Validate(TrackId));
            }
        }

        if (ContactPhysics is not null)
            errors.AddRange(ContactPhysics.Validate(TrackId));

        if (SoftTissue is not null)
            errors.AddRange(SoftTissue.Validate(TrackId));

        if (ExpressionSettings is not null)
            errors.AddRange(ExpressionSettings.Validate(TrackId));

        if (ExpressionCues is { Count: > 0 })
        {
            var seenExprCueIds = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < ExpressionCues.Count; i++)
            {
                var cue = ExpressionCues[i];
                if (!string.IsNullOrWhiteSpace(cue.CueId) && !seenExprCueIds.Add(cue.CueId))
                    errors.Add($"CharacterTrack '{TrackId}' contains duplicate expression cue_id '{cue.CueId}'.");
                errors.AddRange(cue.Validate());
            }
        }

        if (PathSplines is { Count: > 0 })
        {
            var seenPathIds = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < PathSplines.Count; i++)
            {
                var path = PathSplines[i];
                if (!string.IsNullOrWhiteSpace(path.PathId) && !seenPathIds.Add(path.PathId))
                    errors.Add($"CharacterTrack '{TrackId}' contains duplicate path_id '{path.PathId}'.");
                errors.AddRange(path.Validate($"CharacterTrack '{TrackId}'"));
            }
        }

        return errors;
    }
}

/// <summary>
/// Explicit camera keyframe inside a <see cref="CameraShot"/> when <see cref="CameraShot.Preset"/>
/// is <see cref="DirectorShotPreset.ManualKeyframes"/>.
/// </summary>
public sealed record CameraKeyframe
{
    [JsonPropertyName("local_time_seconds")]
    public float LocalTimeSeconds { get; init; }

    [JsonPropertyName("position")]
    public SceneVec3 Position { get; init; } = new(0f, 1.6f, 4.0f);

    [JsonPropertyName("look_at_target")]
    public SceneVec3 LookAtTarget { get; init; } = new(0f, 1.1f, 0f);

    [JsonPropertyName("fov_degrees")]
    public float FovDegrees { get; init; } = 50f;

    [JsonPropertyName("focus_distance")]
    public float? FocusDistance { get; init; }

    [JsonPropertyName("roll_degrees")]
    public float RollDegrees { get; init; }

    [JsonPropertyName("interpolation")]
    public KeyframeInterpolation Interpolation { get; init; } = KeyframeInterpolation.SmoothStep;

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!float.IsFinite(LocalTimeSeconds) || LocalTimeSeconds < 0f)
            errors.Add("CameraKeyframe local_time_seconds must be >= 0.");
        if (!float.IsFinite(FovDegrees) || FovDegrees < 5f || FovDegrees > 150f)
            errors.Add("CameraKeyframe fov_degrees must be in [5, 150].");
        if (FocusDistance is float fd && (!float.IsFinite(fd) || fd <= 0f))
            errors.Add("CameraKeyframe focus_distance must be > 0 when specified.");
        return errors;
    }
}

/// <summary>
/// A camera shot segment on the <see cref="CameraTrack"/> supporting either a "Director Assist"
/// bone-targeted smart preset or keyframed camera interpolation.
/// </summary>
public sealed record CameraShot
{
    [JsonPropertyName("shot_id")]
    public required string ShotId { get; init; }

    [JsonPropertyName("label")]
    public string? Label { get; init; }

    [JsonPropertyName("start_time")]
    public float StartTime { get; init; }

    [JsonPropertyName("duration_seconds")]
    public float DurationSeconds { get; init; } = 2.5f;

    [JsonPropertyName("preset")]
    public DirectorShotPreset Preset { get; init; } = DirectorShotPreset.EstablishingWide;

    [JsonPropertyName("target_character_track_id")]
    public string? TargetCharacterTrackId { get; init; }

    [JsonPropertyName("target_bone")]
    public HumanoidBone TargetBone { get; init; } = HumanoidBone.Chest;

    [JsonPropertyName("framing")]
    public FramingRuleOfThirds Framing { get; init; } = FramingRuleOfThirds.Center;

    [JsonPropertyName("distance_override")]
    public float? DistanceOverride { get; init; }

    [JsonPropertyName("height_offset_override")]
    public float? HeightOffsetOverride { get; init; }

    [JsonPropertyName("fov_degrees_override")]
    public float? FovDegreesOverride { get; init; }

    [JsonPropertyName("orbit_speed_degrees_per_second")]
    public float OrbitSpeedDegreesPerSecond { get; init; } = 28f;

    [JsonPropertyName("smoothing_seconds")]
    public float SmoothingSeconds { get; init; } = 0.22f;

    [JsonPropertyName("depth_of_field_enabled")]
    public bool DepthOfFieldEnabled { get; init; }

    [JsonPropertyName("keyframes")]
    public IReadOnlyList<CameraKeyframe> Keyframes { get; init; } = [];

    /// <summary>
    /// Optional 3D Bezier/Catmull-Rom dolly/crane camera path evaluated when <see cref="Preset"/> is
    /// <see cref="DirectorShotPreset.DollyPath"/>. Timing follows this shot's <see cref="StartTime"/> and <see cref="DurationSeconds"/>.
    /// </summary>
    [JsonPropertyName("dolly_path")]
    public MotionPathSpline? DollyPath { get; init; }

    /// <summary>
    /// Look-at target policy used when <see cref="Preset"/> is <see cref="DirectorShotPreset.DollyPath"/>.
    /// </summary>
    [JsonPropertyName("dolly_look_at_mode")]
    public CameraDollyLookAtMode DollyLookAtMode { get; init; } = CameraDollyLookAtMode.TargetActor;

    /// <summary>
    /// World-space target point used when <see cref="Preset"/> is <see cref="DirectorShotPreset.DollyPath"/>
    /// and <see cref="DollyLookAtMode"/> is <see cref="CameraDollyLookAtMode.FixedPoint"/>.
    /// </summary>
    [JsonPropertyName("dolly_look_at_point")]
    public SceneVec3? DollyLookAtPoint { get; init; }

    /// <summary>
    /// Optional audio-reactive modulation binding pulsing this shot's camera FOV in degrees
    /// (negative values punch/zoom in on beat; positive values widen FOV).
    /// </summary>
    [JsonPropertyName("fov_audio_reactive")]
    public AudioReactiveBinding? FovAudioReactive { get; init; }

    [JsonIgnore]
    public float EndTime => StartTime + DurationSeconds;

    [JsonIgnore]
    public string EffectiveLabel => string.IsNullOrWhiteSpace(Label)
        ? GetPresetDisplayName(Preset)
        : Label;

    public static HumanoidBone GetDefaultTargetBone(DirectorShotPreset preset) => preset switch
    {
        DirectorShotPreset.CloseUpPortrait => HumanoidBone.Head,
        DirectorShotPreset.OverTheShoulder => HumanoidBone.Head,
        _ => HumanoidBone.Chest
    };

    public static string GetPresetDisplayName(DirectorShotPreset preset) => preset switch
    {
        DirectorShotPreset.EstablishingWide => "Establishing Wide",
        DirectorShotPreset.MediumTracking => "Medium Tracking",
        DirectorShotPreset.OverTheShoulder => "Over-the-Shoulder",
        DirectorShotPreset.CloseUpPortrait => "Close-Up Portrait",
        DirectorShotPreset.HeroOrbit => "Hero Orbit",
        DirectorShotPreset.DollyPath => "Dolly / Crane Path",
        _ => "Manual Keyframes"
    };

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(ShotId))
            errors.Add("CameraShot shot_id must not be empty.");
        if (!float.IsFinite(StartTime) || StartTime < 0f)
            errors.Add($"CameraShot '{ShotId}' start_time must be >= 0.");
        if (!float.IsFinite(DurationSeconds) || DurationSeconds <= 0f)
            errors.Add($"CameraShot '{ShotId}' duration_seconds must be > 0.");
        if (DistanceOverride is float dist && (!float.IsFinite(dist) || dist <= 0.1f))
            errors.Add($"CameraShot '{ShotId}' distance_override must be > 0.1 when specified.");
        if (FovDegreesOverride is float fov && (!float.IsFinite(fov) || fov < 5f || fov > 150f))
            errors.Add($"CameraShot '{ShotId}' fov_degrees_override must be in [5, 150] when specified.");
        if (!float.IsFinite(SmoothingSeconds) || SmoothingSeconds < 0f)
            errors.Add($"CameraShot '{ShotId}' smoothing_seconds must be >= 0.");

        for (var i = 0; i < Keyframes.Count; i++)
        {
            foreach (var kfErr in Keyframes[i].Validate())
                errors.Add($"CameraShot '{ShotId}' keyframe[{i}]: {kfErr}");
        }

        if (DollyPath is not null)
            errors.AddRange(DollyPath.Validate($"CameraShot '{ShotId}'"));
        if (FovAudioReactive is not null)
            errors.AddRange(FovAudioReactive.Validate($"CameraShot '{ShotId}' fov_audio_reactive"));

        return errors;
    }
}

/// <summary>
/// Scene-level camera choreography track containing ordered cuts, Director Assist smart shots,
/// and keyframed camera sequences.
/// </summary>
public sealed record CameraTrack
{
    [JsonPropertyName("track_id")]
    public string TrackId { get; init; } = "camera_main";

    [JsonPropertyName("enabled")]
    public bool Enabled { get; init; } = true;

    [JsonPropertyName("shots")]
    public IReadOnlyList<CameraShot> Shots { get; init; } = [];

    /// <summary>
    /// Optional track-wide audio-reactive FOV pulse binding used when an active shot does not
    /// define its own <see cref="CameraShot.FovAudioReactive"/> binding.
    /// </summary>
    [JsonPropertyName("fov_audio_reactive")]
    public AudioReactiveBinding? FovAudioReactive { get; init; }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (FovAudioReactive is not null)
            errors.AddRange(FovAudioReactive.Validate("CameraTrack fov_audio_reactive"));
        return errors;
    }
}

/// <summary>
/// Timed Lookbook / lighting cue on the <see cref="EnvironmentTrack"/> supporting either
/// instant cuts (<c>TransitionDurationSeconds == 0</c>) or smooth lighting blends.
/// </summary>
public sealed record EnvironmentCue
{
    [JsonPropertyName("cue_id")]
    public required string CueId { get; init; }

    [JsonPropertyName("label")]
    public string? Label { get; init; }

    [JsonPropertyName("start_time")]
    public float StartTime { get; init; }

    [JsonPropertyName("transition_duration_seconds")]
    public float TransitionDurationSeconds { get; init; }

    [JsonPropertyName("preset")]
    public LookbookPresetId Preset { get; init; } = LookbookPresetId.SoftStudioPbr;

    [JsonPropertyName("sun_azimuth_degrees_override")]
    public float? SunAzimuthDegreesOverride { get; init; }

    [JsonPropertyName("sun_elevation_degrees_override")]
    public float? SunElevationDegreesOverride { get; init; }

    [JsonPropertyName("key_light_energy_override")]
    public float? KeyLightEnergyOverride { get; init; }

    [JsonPropertyName("exposure_override")]
    public float? ExposureOverride { get; init; }

    /// <summary>
    /// Optional custom <c>.hdr</c>/<c>.exr</c> (or equirectangular image) skybox override activated at this cue.
    /// </summary>
    [JsonPropertyName("custom_skybox_path_override")]
    public string? CustomSkyboxPathOverride { get; init; }

    [JsonPropertyName("custom_skybox_rotation_override")]
    public float? CustomSkyboxRotationOverride { get; init; }

    [JsonPropertyName("custom_skybox_energy_override")]
    public float? CustomSkyboxEnergyOverride { get; init; }

    // --- Step 6.9 Color Grading LUT & Post-FX Overrides ---

    [JsonPropertyName("bloom_intensity_override")]
    public float? BloomIntensityOverride { get; init; }

    [JsonPropertyName("bloom_threshold_override")]
    public float? BloomThresholdOverride { get; init; }

    [JsonPropertyName("vignette_intensity_override")]
    public float? VignetteIntensityOverride { get; init; }

    [JsonPropertyName("vignette_softness_override")]
    public float? VignetteSoftnessOverride { get; init; }

    [JsonPropertyName("dof_enabled_override")]
    public bool? DofEnabledOverride { get; init; }

    [JsonPropertyName("dof_blur_amount_override")]
    public float? DofBlurAmountOverride { get; init; }

    [JsonPropertyName("dof_focus_distance_override")]
    public float? DofFocusDistanceOverride { get; init; }

    [JsonPropertyName("lut_preset_override")]
    public BuiltInLutPresetId? LutPresetOverride { get; init; }

    [JsonPropertyName("lut_file_path_override")]
    public string? LutFilePathOverride { get; init; }

    [JsonPropertyName("lut_intensity_override")]
    public float? LutIntensityOverride { get; init; }

    [JsonIgnore]
    public string EffectiveLabel => string.IsNullOrWhiteSpace(Label)
        ? LookbookPresetCatalog.Get(Preset).DisplayName
        : Label;

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(CueId))
            errors.Add("EnvironmentCue cue_id must not be empty.");
        if (!float.IsFinite(StartTime) || StartTime < 0f)
            errors.Add($"EnvironmentCue '{CueId}' start_time must be >= 0.");
        if (!float.IsFinite(TransitionDurationSeconds) || TransitionDurationSeconds < 0f)
            errors.Add($"EnvironmentCue '{CueId}' transition_duration_seconds must be >= 0.");
        if (KeyLightEnergyOverride is float energy && (!float.IsFinite(energy) || energy < 0f))
            errors.Add($"EnvironmentCue '{CueId}' key_light_energy_override must be >= 0 when specified.");
        if (ExposureOverride is float exp && (!float.IsFinite(exp) || exp <= 0f))
            errors.Add($"EnvironmentCue '{CueId}' exposure_override must be > 0 when specified.");
        if (CustomSkyboxRotationOverride is float skyRot && !float.IsFinite(skyRot))
            errors.Add($"EnvironmentCue '{CueId}' custom_skybox_rotation_override must be finite.");
        if (CustomSkyboxEnergyOverride is float skyEn && (!float.IsFinite(skyEn) || skyEn < 0f || skyEn > 20f))
            errors.Add($"EnvironmentCue '{CueId}' custom_skybox_energy_override must be in [0, 20].");
        if (BloomIntensityOverride is float bl && (!float.IsFinite(bl) || bl < 0f || bl > 4f))
            errors.Add($"EnvironmentCue '{CueId}' bloom_intensity_override must be in [0, 4].");
        if (BloomThresholdOverride is float bt && (!float.IsFinite(bt) || bt < 0f || bt > 6f))
            errors.Add($"EnvironmentCue '{CueId}' bloom_threshold_override must be in [0, 6].");
        if (VignetteIntensityOverride is float vi && (!float.IsFinite(vi) || vi < 0f || vi > 1f))
            errors.Add($"EnvironmentCue '{CueId}' vignette_intensity_override must be in [0, 1].");
        if (VignetteSoftnessOverride is float vs && (!float.IsFinite(vs) || vs < 0.05f || vs > 1f))
            errors.Add($"EnvironmentCue '{CueId}' vignette_softness_override must be in [0.05, 1].");
        if (DofBlurAmountOverride is float db && (!float.IsFinite(db) || db < 0f || db > 0.5f))
            errors.Add($"EnvironmentCue '{CueId}' dof_blur_amount_override must be in [0, 0.5].");
        if (DofFocusDistanceOverride is float df && (!float.IsFinite(df) || df < 0.2f || df > 200f))
            errors.Add($"EnvironmentCue '{CueId}' dof_focus_distance_override must be in [0.2, 200].");
        if (LutIntensityOverride is float li && (!float.IsFinite(li) || li < 0f || li > 1f))
            errors.Add($"EnvironmentCue '{CueId}' lut_intensity_override must be in [0, 1].");
        return errors;
    }
}

/// <summary>
/// Scene-level lighting and environment track holding the active Lookbook Studio Preset
/// and optional timed lighting/environment cues.
/// </summary>
public sealed record EnvironmentTrack
{
    [JsonPropertyName("track_id")]
    public string TrackId { get; init; } = "environment_main";

    [JsonPropertyName("default_preset")]
    public LookbookPresetId DefaultPreset { get; init; } = LookbookPresetId.SoftStudioPbr;

    /// <summary>
    /// Optional custom <c>.hdr</c>/<c>.exr</c> equirectangular HDRI skybox replacing the procedural Lookbook sky
    /// across both Godot real-time viewport and headless Blender Cycles renders.
    /// </summary>
    [JsonPropertyName("custom_skybox_path")]
    public string? CustomSkyboxPath { get; init; }

    [JsonPropertyName("custom_skybox_enabled")]
    public bool CustomSkyboxEnabled { get; init; } = true;

    [JsonPropertyName("custom_skybox_rotation_degrees")]
    public float CustomSkyboxRotationDegrees { get; init; }

    [JsonPropertyName("custom_skybox_energy")]
    public float CustomSkyboxEnergy { get; init; } = 1.0f;

    [JsonPropertyName("cues")]
    public IReadOnlyList<EnvironmentCue> Cues { get; init; } = [];

    /// <summary>
    /// Optional Color Grading LUT (<c>.cube</c> / built-in film LUTs) and keyframed Post-FX curve settings
    /// (exposure, bloom, vignette, and depth-of-field across shots).
    /// </summary>
    [JsonPropertyName("post_fx")]
    public EnvironmentPostFxSettings PostFx { get; init; } = new();

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!float.IsFinite(CustomSkyboxRotationDegrees))
            errors.Add("EnvironmentTrack custom_skybox_rotation_degrees must be finite.");
        if (!float.IsFinite(CustomSkyboxEnergy) || CustomSkyboxEnergy < 0f || CustomSkyboxEnergy > 20f)
            errors.Add("EnvironmentTrack custom_skybox_energy must be in [0, 20].");
        if (PostFx is not null)
            errors.AddRange(PostFx.Validate());
        return errors;
    }
}

/// <summary>
/// Audio clip metadata placement on an <see cref="AudioTrack"/>.
/// </summary>
public sealed record AudioTrackClip
{
    [JsonPropertyName("clip_id")]
    public required string ClipId { get; init; }

    [JsonPropertyName("label")]
    public required string Label { get; init; }

    [JsonPropertyName("asset_path")]
    public required string AssetPath { get; init; }

    [JsonPropertyName("start_time")]
    public float StartTime { get; init; }

    [JsonPropertyName("duration_seconds")]
    public float DurationSeconds { get; init; } = 2.0f;

    [JsonPropertyName("trim_start_seconds")]
    public float TrimStartSeconds { get; init; }

    [JsonPropertyName("volume")]
    public float Volume { get; init; } = 1.0f;

    [JsonPropertyName("fade_in_seconds")]
    public float FadeInSeconds { get; init; }

    [JsonPropertyName("fade_out_seconds")]
    public float FadeOutSeconds { get; init; }

    [JsonPropertyName("target_character_track_id")]
    public string? TargetCharacterTrackId { get; init; }

    [JsonPropertyName("lip_sync_mode")]
    public LipSyncMode LipSyncMode { get; init; } = LipSyncMode.Auto;

    /// <summary>
    /// Optional path to a Rhubarb Lip Sync JSON cue file (<c>mouthCues</c>) driving deterministic visemes.
    /// </summary>
    [JsonPropertyName("lip_sync_data_path")]
    public string? LipSyncDataPath { get; init; }

    [JsonPropertyName("lip_sync_gain")]
    public float LipSyncGain { get; init; } = 1.0f;

    [JsonIgnore]
    public float EndTime => StartTime + DurationSeconds;

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(ClipId))
            errors.Add("AudioTrackClip clip_id must not be empty.");
        if (string.IsNullOrWhiteSpace(Label))
            errors.Add($"AudioTrackClip '{ClipId}' label must not be empty.");
        if (string.IsNullOrWhiteSpace(AssetPath))
            errors.Add($"AudioTrackClip '{ClipId}' asset_path must not be empty.");
        if (!float.IsFinite(StartTime) || StartTime < 0f)
            errors.Add($"AudioTrackClip '{ClipId}' start_time must be >= 0.");
        if (!float.IsFinite(DurationSeconds) || DurationSeconds <= 0f)
            errors.Add($"AudioTrackClip '{ClipId}' duration_seconds must be > 0.");
        if (!float.IsFinite(TrimStartSeconds) || TrimStartSeconds < 0f)
            errors.Add($"AudioTrackClip '{ClipId}' trim_start_seconds must be >= 0.");
        if (!float.IsFinite(Volume) || Volume < 0f || Volume > 4f)
            errors.Add($"AudioTrackClip '{ClipId}' volume must be in [0, 4].");
        if (!float.IsFinite(FadeInSeconds) || FadeInSeconds < 0f)
            errors.Add($"AudioTrackClip '{ClipId}' fade_in_seconds must be >= 0.");
        if (!float.IsFinite(FadeOutSeconds) || FadeOutSeconds < 0f)
            errors.Add($"AudioTrackClip '{ClipId}' fade_out_seconds must be >= 0.");
        if (!float.IsFinite(LipSyncGain) || LipSyncGain < 0f || LipSyncGain > 2f)
            errors.Add($"AudioTrackClip '{ClipId}' lip_sync_gain must be in [0, 2].");
        return errors;
    }
}

/// <summary>
/// Multi-clip audio track for dialogue, music, SFX, or ambience.
/// </summary>
public sealed record AudioTrack
{
    [JsonPropertyName("track_id")]
    public required string TrackId { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("role")]
    public AudioBusRole Role { get; init; } = AudioBusRole.Music;

    [JsonPropertyName("volume")]
    public float Volume { get; init; } = 1.0f;

    [JsonPropertyName("muted")]
    public bool Muted { get; init; }

    [JsonPropertyName("solo")]
    public bool Solo { get; init; }

    [JsonPropertyName("clips")]
    public IReadOnlyList<AudioTrackClip> Clips { get; init; } = [];

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(TrackId))
            errors.Add("AudioTrack track_id must not be empty.");
        if (string.IsNullOrWhiteSpace(Name))
            errors.Add($"AudioTrack '{TrackId}' name must not be empty.");
        if (!float.IsFinite(Volume) || Volume < 0f || Volume > 4f)
            errors.Add($"AudioTrack '{TrackId}' volume must be in [0, 4].");

        var seenClipIds = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < Clips.Count; i++)
        {
            var clip = Clips[i];
            if (!string.IsNullOrWhiteSpace(clip.ClipId) && !seenClipIds.Add(clip.ClipId))
                errors.Add($"AudioTrack '{TrackId}' contains duplicate clip_id '{clip.ClipId}'.");

            foreach (var err in clip.Validate())
                errors.Add($"AudioTrack '{TrackId}' clip[{i}]: {err}");
        }

        return errors;
    }
}
