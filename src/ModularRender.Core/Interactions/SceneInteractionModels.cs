using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Interactions;

/// <summary>
/// Built-in studio prop presets (plus custom glTF mesh support) that host spatial <see cref="PropAnchor"/>s.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ScenePropKind
{
    [JsonStringEnumMemberName("chair")]
    Chair,

    [JsonStringEnumMemberName("stool")]
    Stool,

    [JsonStringEnumMemberName("table")]
    Table,

    [JsonStringEnumMemberName("door")]
    Door,

    [JsonStringEnumMemberName("couch")]
    Couch,

    [JsonStringEnumMemberName("bed")]
    Bed,

    [JsonStringEnumMemberName("cushion")]
    Cushion,

    [JsonStringEnumMemberName("custom_mesh")]
    CustomMesh,

    [JsonStringEnumMemberName("liquid_surface")]
    LiquidSurface,

    [JsonStringEnumMemberName("liquid_cache")]
    LiquidCache,

    [JsonStringEnumMemberName("particle_emitter")]
    ParticleEmitter,

    [JsonStringEnumMemberName("sph_liquid_volume")]
    SphLiquidVolume
}

/// <summary>
/// Spatial interaction marker attached to a <see cref="SceneProp"/> (position + facing yaw + optional seat/contact height)
/// used for "Walk to Chair &amp; Sit" approach steering and deterministic Contact IK height adjustments.
/// </summary>
public sealed record PropAnchor
{
    [JsonPropertyName("anchor_id")]
    public required string AnchorId { get; init; }

    [JsonPropertyName("label")]
    public required string Label { get; init; }

    [JsonPropertyName("local_position")]
    public SceneVec3 LocalPosition { get; init; } = SceneVec3.Zero;

    [JsonPropertyName("local_yaw_degrees")]
    public float LocalYawDegrees { get; init; }

    /// <summary>
    /// Optional physical seat/surface height in local prop meters (scaled by prop scale) for hips Contact IK.
    /// </summary>
    [JsonPropertyName("seat_height_meters")]
    public float? SeatHeightMeters { get; init; }

    /// <summary>
    /// Optional forward clearance distance (in local prop meters along the anchor's facing direction)
    /// used when approaching before sitting down and stepping clear when standing up.
    /// When omitted, seated anchors (<see cref="SeatHeightMeters"/> set) default to <c>0.45</c>m.
    /// </summary>
    [JsonPropertyName("exit_clearance_meters")]
    public float? ExitClearanceMeters { get; init; }

    public WorldPropAnchor TransformToWorld(string propId, SceneTransform propTransform)
    {
        var scale = float.IsFinite(propTransform.Scale) && propTransform.Scale > 0f ? propTransform.Scale : 1f;
        var rad = propTransform.YawDegrees * (MathF.PI / 180f);
        var cos = MathF.Cos(rad);
        var sin = MathF.Sin(rad);

        var lx = LocalPosition.X * scale;
        var ly = LocalPosition.Y * scale;
        var lz = LocalPosition.Z * scale;

        // Right-handed Y-up rotation matching Godot Basis.FromEuler(0, yaw, 0):
        // x' = x*cos + z*sin, z' = -x*sin + z*cos
        var wx = propTransform.Position.X + (lx * cos) + (lz * sin);
        var wy = propTransform.Position.Y + ly;
        var wz = propTransform.Position.Z - (lx * sin) + (lz * cos);

        var worldYaw = NormalizeDegrees(propTransform.YawDegrees + LocalYawDegrees);
        float? worldSeatHeight = SeatHeightMeters is float sh
            ? propTransform.Position.Y + (sh * scale)
            : null;

        var baseClearance = ExitClearanceMeters ?? (SeatHeightMeters.HasValue ? 0.45f : 0f);
        var worldClearance = MathF.Max(0f, baseClearance) * scale;

        return new WorldPropAnchor(
            PropId: propId,
            AnchorId: AnchorId,
            WorldPosition: new SceneVec3(wx, wy, wz),
            WorldYawDegrees: worldYaw,
            SeatHeightMeters: worldSeatHeight,
            ExitClearanceMeters: worldClearance);
    }

    public IReadOnlyList<string> Validate(string propId)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(AnchorId))
            errors.Add($"SceneProp '{propId}' anchor_id must not be empty.");
        if (string.IsNullOrWhiteSpace(Label))
            errors.Add($"SceneProp '{propId}' anchor '{AnchorId}' label must not be empty.");
        if (!float.IsFinite(LocalYawDegrees))
            errors.Add($"SceneProp '{propId}' anchor '{AnchorId}' local_yaw_degrees must be finite.");
        if (SeatHeightMeters is float sh && (!float.IsFinite(sh) || sh < 0f || sh > 4f))
            errors.Add($"SceneProp '{propId}' anchor '{AnchorId}' seat_height_meters must be in [0, 4].");
        return errors;
    }

    private static float NormalizeDegrees(float deg)
    {
        var wrapped = ((deg % 360f) + 540f) % 360f - 180f;
        return wrapped;
    }
}

/// <summary>
/// Resolved world-space coordinates of a <see cref="PropAnchor"/>.
/// </summary>
public readonly record struct WorldPropAnchor(
    string PropId,
    string AnchorId,
    SceneVec3 WorldPosition,
    float WorldYawDegrees,
    float? SeatHeightMeters,
    float ExitClearanceMeters = 0f);

/// <summary>
/// Interactive 3D prop placed in a <see cref="SceneProject"/> exposing one or more <see cref="PropAnchor"/>s.
/// </summary>
public sealed record SceneProp
{
    [JsonPropertyName("prop_id")]
    public required string PropId { get; init; }

    [JsonPropertyName("display_name")]
    public required string DisplayName { get; init; }

    [JsonPropertyName("kind")]
    public ScenePropKind Kind { get; init; } = ScenePropKind.Chair;

    [JsonPropertyName("transform")]
    public SceneTransform Transform { get; init; } = SceneTransform.Identity;

    [JsonPropertyName("color")]
    public SceneColor Color { get; init; } = new(0.62f, 0.45f, 0.30f, 1.0f);

    [JsonPropertyName("visible")]
    public bool Visible { get; init; } = true;

    [JsonPropertyName("custom_asset_path")]
    public string? CustomAssetPath { get; init; }

    /// <summary>
    /// Deterministic shader-driven water / liquid surface settings when <see cref="Kind"/> is <see cref="ScenePropKind.LiquidSurface"/>.
    /// </summary>
    [JsonPropertyName("liquid_surface")]
    public LiquidSurfaceSettings? LiquidSurface { get; init; }

    /// <summary>
    /// Imported baked liquid cache settings (<c>.glb</c>/<c>.gltf</c> frame sequence, animated <c>.glb</c>, or Alembic <c>.abc</c>)
    /// when <see cref="Kind"/> is <see cref="ScenePropKind.LiquidCache"/>.
    /// </summary>
    [JsonPropertyName("liquid_cache")]
    public LiquidCacheSettings? LiquidCache { get; init; }

    /// <summary>
    /// Deterministic timeline-driven particle / VFX emitter settings (Step 6.11: rain, snow, dust motes,
    /// sparks, fog/smoke cards) when <see cref="Kind"/> is <see cref="ScenePropKind.ParticleEmitter"/>.
    /// </summary>
    [JsonPropertyName("particle_emitter")]
    public ParticleEmitterSettings? ParticleEmitter { get; init; }

    /// <summary>
    /// Deterministic 3D SPH liquid volume settings (backed by the native C++ GDExtension solver with
    /// a pure-C# fallback) when <see cref="Kind"/> is <see cref="ScenePropKind.SphLiquidVolume"/>.
    /// </summary>
    [JsonPropertyName("sph_liquid")]
    public SphLiquidSettings? SphLiquid { get; init; }

    /// <summary>
    /// Optional deterministic contact-zone / vertex-displacement deformation settings (Step 5.2)
    /// enabling couches, beds, cushions, chairs, or custom props to deform under character contact &amp; weight.
    /// </summary>
    [JsonPropertyName("deformation")]
    public ObjectDeformationSettings? Deformation { get; init; }

    [JsonPropertyName("anchors")]
    public IReadOnlyList<PropAnchor> Anchors { get; init; } = [];

    /// <summary>
    /// Optional instantaneous world-transform cues (Move / Rotate / Scale) applied at explicit timestamps along the timeline.
    /// </summary>
    [JsonPropertyName("transform_cues")]
    public IReadOnlyList<SceneTransformCue> TransformCues { get; init; } = [];

    /// <summary>
    /// Optional 3D viewport Bezier/Catmull-Rom motion path splines driving smooth moving-prop trajectories.
    /// </summary>
    [JsonPropertyName("path_splines")]
    public IReadOnlyList<MotionPathSpline> PathSplines { get; init; } = [];

    public PropAnchor? TryGetAnchor(string? anchorId)
    {
        if (Anchors.Count == 0)
            return null;
        if (string.IsNullOrWhiteSpace(anchorId))
            return Anchors[0];

        return Anchors.FirstOrDefault(a => string.Equals(a.AnchorId, anchorId, StringComparison.Ordinal));
    }

    public static SceneProp CreatePreset(string propId, ScenePropKind kind, SceneTransform transform, string? displayName = null)
    {
        return kind switch
        {
            ScenePropKind.Chair => new SceneProp
            {
                PropId = propId,
                DisplayName = displayName ?? "Studio Chair",
                Kind = ScenePropKind.Chair,
                Transform = transform,
                Color = new SceneColor(0.58f, 0.40f, 0.26f, 1.0f),
                Anchors =
                [
                    new PropAnchor
                    {
                        AnchorId = "seat",
                        Label = "Seat",
                        LocalPosition = new SceneVec3(0f, 0f, 0.04f),
                        LocalYawDegrees = 0f,
                        SeatHeightMeters = 0.46f
                    }
                ]
            },
            ScenePropKind.Stool => new SceneProp
            {
                PropId = propId,
                DisplayName = displayName ?? "Bar Stool",
                Kind = ScenePropKind.Stool,
                Transform = transform,
                Color = new SceneColor(0.42f, 0.46f, 0.52f, 1.0f),
                Anchors =
                [
                    new PropAnchor
                    {
                        AnchorId = "seat",
                        Label = "High Seat",
                        LocalPosition = new SceneVec3(0f, 0f, 0.0f),
                        LocalYawDegrees = 0f,
                        SeatHeightMeters = 0.66f
                    }
                ]
            },
            ScenePropKind.Table => new SceneProp
            {
                PropId = propId,
                DisplayName = displayName ?? "Studio Table",
                Kind = ScenePropKind.Table,
                Transform = transform,
                Color = new SceneColor(0.52f, 0.42f, 0.34f, 1.0f),
                Anchors =
                [
                    new PropAnchor
                    {
                        AnchorId = "front",
                        Label = "Table Front",
                        LocalPosition = new SceneVec3(0f, 0f, 0.62f),
                        LocalYawDegrees = 180f,
                        SeatHeightMeters = null
                    }
                ]
            },
            ScenePropKind.Door => new SceneProp
            {
                PropId = propId,
                DisplayName = displayName ?? "Doorway",
                Kind = ScenePropKind.Door,
                Transform = transform,
                Color = new SceneColor(0.46f, 0.36f, 0.28f, 1.0f),
                Anchors =
                [
                    new PropAnchor
                    {
                        AnchorId = "handle_front",
                        Label = "Door Front",
                        LocalPosition = new SceneVec3(0f, 0f, 0.55f),
                        LocalYawDegrees = 180f,
                        SeatHeightMeters = null
                    }
                ]
            },
            ScenePropKind.Couch => new SceneProp
            {
                PropId = propId,
                DisplayName = displayName ?? "Studio Couch",
                Kind = ScenePropKind.Couch,
                Transform = transform,
                Color = new SceneColor(0.32f, 0.38f, 0.48f, 1.0f),
                Deformation = ObjectDeformationSettings.FromPreset(ObjectDeformationPreset.PlushCouch, enabled: true),
                Anchors =
                [
                    new PropAnchor
                    {
                        AnchorId = "seat_left",
                        Label = "Left Seat",
                        LocalPosition = new SceneVec3(-0.42f, 0f, 0.08f),
                        LocalYawDegrees = 0f,
                        SeatHeightMeters = 0.44f
                    },
                    new PropAnchor
                    {
                        AnchorId = "seat_right",
                        Label = "Right Seat",
                        LocalPosition = new SceneVec3(0.42f, 0f, 0.08f),
                        LocalYawDegrees = 0f,
                        SeatHeightMeters = 0.44f
                    }
                ]
            },
            ScenePropKind.Bed => new SceneProp
            {
                PropId = propId,
                DisplayName = displayName ?? "Studio Bed",
                Kind = ScenePropKind.Bed,
                Transform = transform,
                Color = new SceneColor(0.76f, 0.74f, 0.70f, 1.0f),
                Deformation = ObjectDeformationSettings.FromPreset(ObjectDeformationPreset.SoftMattress, enabled: true),
                Anchors =
                [
                    new PropAnchor
                    {
                        AnchorId = "bed_edge",
                        Label = "Bed Edge",
                        LocalPosition = new SceneVec3(0f, 0f, 0.85f),
                        LocalYawDegrees = 0f,
                        SeatHeightMeters = 0.50f
                    },
                    new PropAnchor
                    {
                        AnchorId = "bed_center",
                        Label = "Mattress Center",
                        LocalPosition = new SceneVec3(0f, 0f, 0.0f),
                        LocalYawDegrees = 0f,
                        SeatHeightMeters = 0.50f
                    }
                ]
            },
            ScenePropKind.Cushion => new SceneProp
            {
                PropId = propId,
                DisplayName = displayName ?? "Floor Cushion",
                Kind = ScenePropKind.Cushion,
                Transform = transform,
                Color = new SceneColor(0.66f, 0.42f, 0.34f, 1.0f),
                Deformation = ObjectDeformationSettings.FromPreset(ObjectDeformationPreset.MemoryFoamCushion, enabled: true),
                Anchors =
                [
                    new PropAnchor
                    {
                        AnchorId = "seat",
                        Label = "Cushion Top",
                        LocalPosition = new SceneVec3(0f, 0f, 0.0f),
                        LocalYawDegrees = 0f,
                        SeatHeightMeters = 0.24f
                    }
                ]
            },
            ScenePropKind.LiquidSurface => CreateLiquidSurface(propId, LiquidSurfacePreset.ClearPool, transform, displayName),
            ScenePropKind.LiquidCache => CreateLiquidCache(propId, string.Empty, transform, displayName),
            ScenePropKind.ParticleEmitter => CreateParticleEmitter(propId, ParticleVfxPreset.DustMotes, transform, displayName),
            ScenePropKind.SphLiquidVolume => CreateSphLiquidVolume(propId, SphLiquidPreset.DamBreakSplash, transform, displayName),
            _ => new SceneProp
            {
                PropId = propId,
                DisplayName = displayName ?? "Custom Prop",
                Kind = ScenePropKind.CustomMesh,
                Transform = transform,
                Color = new SceneColor(0.60f, 0.64f, 0.70f, 1.0f),
                Anchors =
                [
                    new PropAnchor
                    {
                        AnchorId = "default",
                        Label = "Anchor",
                        LocalPosition = SceneVec3.Zero,
                        LocalYawDegrees = 0f
                    }
                ]
            }
        };
    }

    public static SceneProp CreateParticleEmitter(
        string propId,
        ParticleVfxPreset preset,
        SceneTransform transform,
        string? displayName = null)
    {
        var settings = ParticleEmitterSettings.FromPreset(preset);
        var defaultName = preset switch
        {
            ParticleVfxPreset.Rain => "Rain VFX",
            ParticleVfxPreset.Snow => "Snow VFX",
            ParticleVfxPreset.Sparks => "Sparks VFX",
            ParticleVfxPreset.FogSmokeCards => "Fog / Smoke VFX",
            _ => "Dust Motes VFX"
        };

        return new SceneProp
        {
            PropId = propId,
            DisplayName = displayName ?? defaultName,
            Kind = ScenePropKind.ParticleEmitter,
            Transform = transform,
            Color = settings.StartColor,
            ParticleEmitter = settings
        };
    }

    public static SceneProp CreateLiquidSurface(
        string propId,
        LiquidSurfacePreset preset,
        SceneTransform transform,
        string? displayName = null)
    {
        var settings = LiquidSurfaceSettings.FromPreset(preset);
        var defaultName = preset switch
        {
            LiquidSurfacePreset.OceanWaves => "Ocean Waves",
            LiquidSurfacePreset.CalmPond => "Calm Pond",
            LiquidSurfacePreset.StylizedAnimeWater => "Stylized Water",
            LiquidSurfacePreset.LavaMagma => "Molten Lava",
            _ => "Water Surface"
        };

        return new SceneProp
        {
            PropId = propId,
            DisplayName = displayName ?? defaultName,
            Kind = ScenePropKind.LiquidSurface,
            Transform = transform,
            Color = settings.ShallowColor,
            LiquidSurface = settings
        };
    }

    public static SceneProp CreateSphLiquidVolume(
        string propId,
        SphLiquidPreset preset,
        SceneTransform transform,
        string? displayName = null)
    {
        var settings = SphLiquidSettings.FromPreset(preset);
        var defaultName = preset switch
        {
            SphLiquidPreset.InteractivePool => "SPH Interactive Pool",
            SphLiquidPreset.FountainStream => "SPH Fountain Stream",
            SphLiquidPreset.MoltenMagma => "SPH Molten Magma",
            _ => "SPH Liquid Splash"
        };

        return new SceneProp
        {
            PropId = propId,
            DisplayName = displayName ?? defaultName,
            Kind = ScenePropKind.SphLiquidVolume,
            Transform = transform,
            Color = settings.FluidColor,
            SphLiquid = settings
        };
    }

    public static SceneProp CreateLiquidCache(
        string propId,
        string sourcePath,
        SceneTransform transform,
        string? displayName = null)
    {
        var derivedName = displayName;
        if (string.IsNullOrWhiteSpace(derivedName))
        {
            derivedName = !string.IsNullOrWhiteSpace(sourcePath)
                ? System.IO.Path.GetFileNameWithoutExtension(sourcePath)
                : "Liquid Cache";
            if (string.IsNullOrWhiteSpace(derivedName))
                derivedName = "Liquid Cache";
        }

        return new SceneProp
        {
            PropId = propId,
            DisplayName = derivedName,
            Kind = ScenePropKind.LiquidCache,
            Transform = transform,
            Color = new SceneColor(0.24f, 0.74f, 0.90f, 0.85f),
            LiquidCache = new LiquidCacheSettings
            {
                SourcePath = sourcePath ?? string.Empty
            }
        };
    }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(PropId))
            errors.Add("SceneProp prop_id must not be empty.");
        if (string.IsNullOrWhiteSpace(DisplayName))
            errors.Add($"SceneProp '{PropId}' display_name must not be empty.");
        if (!float.IsFinite(Transform.Scale) || Transform.Scale <= 0f)
            errors.Add($"SceneProp '{PropId}' transform.scale must be > 0.");

        if (Kind == ScenePropKind.LiquidSurface && LiquidSurface is not null)
            errors.AddRange(LiquidSurface.Validate());
        if (Kind == ScenePropKind.LiquidCache && LiquidCache is not null)
            errors.AddRange(LiquidCache.Validate());
        if (Kind == ScenePropKind.ParticleEmitter && ParticleEmitter is not null)
            errors.AddRange(ParticleEmitter.Validate(PropId));
        if (Kind == ScenePropKind.SphLiquidVolume && SphLiquid is not null)
            errors.AddRange(SphLiquid.Validate());
        if (Deformation is not null)
            errors.AddRange(Deformation.Validate(PropId));

        var seenAnchors = new HashSet<string>(StringComparer.Ordinal);
        foreach (var anchor in Anchors)
        {
            if (!string.IsNullOrWhiteSpace(anchor.AnchorId) && !seenAnchors.Add(anchor.AnchorId))
                errors.Add($"SceneProp '{PropId}' contains duplicate anchor_id '{anchor.AnchorId}'.");
            errors.AddRange(anchor.Validate(PropId));
        }

        if (PathSplines is { Count: > 0 })
        {
            var seenPaths = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < PathSplines.Count; i++)
            {
                var path = PathSplines[i];
                if (!string.IsNullOrWhiteSpace(path.PathId) && !seenPaths.Add(path.PathId))
                    errors.Add($"SceneProp '{PropId}' contains duplicate path_id '{path.PathId}'.");
                errors.AddRange(path.Validate($"SceneProp '{PropId}'"));
            }
        }

        return errors;
    }
}

/// <summary>
/// Reference placed on a <see cref="SceneGraph.NodeParameters"/> linking an animation node to a
/// spatial <see cref="PropAnchor"/> for automatic approach steering, yaw alignment, and Contact IK.
/// </summary>
public sealed record PropAnchorTarget
{
    [JsonPropertyName("prop_id")]
    public required string PropId { get; init; }

    [JsonPropertyName("anchor_id")]
    public required string AnchorId { get; init; }

    [JsonPropertyName("align_yaw")]
    public bool AlignYaw { get; init; } = true;

    [JsonPropertyName("enable_contact_ik")]
    public bool EnableContactIk { get; init; } = true;
}

/// <summary>
/// Timeline-level synchronization lock coordinating two characters (leader + follower) over a
/// time window with relative spatial alignment and optional Contact IK hand-clasp height matching.
/// </summary>
public sealed record MultiCharacterSyncGroup
{
    [JsonPropertyName("sync_id")]
    public required string SyncId { get; init; }

    [JsonPropertyName("label")]
    public required string Label { get; init; }

    [JsonPropertyName("animation_id")]
    public string? AnimationId { get; init; }

    [JsonPropertyName("start_time")]
    public float StartTime { get; init; }

    [JsonPropertyName("duration_seconds")]
    public float DurationSeconds { get; init; } = 2.0f;

    [JsonPropertyName("blend_seconds")]
    public float BlendSeconds { get; init; } = 0.25f;

    [JsonPropertyName("leader_character_track_id")]
    public required string LeaderCharacterTrackId { get; init; }

    [JsonPropertyName("follower_character_track_id")]
    public required string FollowerCharacterTrackId { get; init; }

    /// <summary>
    /// Desired local offset of the follower relative to the leader's world transform (+X right, +Z forward).
    /// </summary>
    [JsonPropertyName("relative_offset")]
    public SceneVec3 RelativeOffset { get; init; } = new(0.68f, 0f, 0f);

    [JsonPropertyName("relative_yaw_degrees")]
    public float RelativeYawDegrees { get; init; }

    [JsonPropertyName("enable_hand_contact_ik")]
    public bool EnableHandContactIk { get; init; } = true;

    [JsonPropertyName("leader_contact_limb")]
    public ContactIkLimb LeaderContactLimb { get; init; } = ContactIkLimb.RightHand;

    [JsonPropertyName("follower_contact_limb")]
    public ContactIkLimb FollowerContactLimb { get; init; } = ContactIkLimb.LeftHand;

    /// <summary>
    /// Blend ratio between leader (0.0) and follower (1.0) natural hand height when meeting via Contact IK.
    /// </summary>
    [JsonPropertyName("contact_height_ratio")]
    public float ContactHeightRatio { get; init; } = 0.5f;

    /// <summary>
    /// When <see langword="false"/> (default), the follower retains its post-sync world position and heading
    /// after the sync window ends instead of snapping back to its pre-sync unaligned track trajectory.
    /// </summary>
    [JsonPropertyName("return_to_track_after_sync")]
    public bool ReturnToTrackAfterSync { get; init; } = false;

    [JsonIgnore]
    public float EndTime => StartTime + DurationSeconds;

    /// <summary>
    /// Evaluates the entry-only spatial blend weight (ramps 0→1 over <see cref="BlendSeconds"/> at
    /// <see cref="StartTime"/> and holds 1.0 through <see cref="EndTime"/> so characters do not snap back on exit).
    /// </summary>
    public float EvaluateEntryWeight(float sceneTimeSeconds)
    {
        if (sceneTimeSeconds < StartTime || DurationSeconds <= 0f)
            return 0f;
        if (sceneTimeSeconds > EndTime)
            return 1f;

        if (BlendSeconds <= 1e-4f)
            return 1f;

        var effBlend = MathF.Min(BlendSeconds, DurationSeconds * 0.5f);
        var into = sceneTimeSeconds - StartTime;
        return into < effBlend
            ? Math.Clamp(TimelineMath.EvaluateCurve(KeyframeInterpolation.SmoothStep, into / effBlend), 0f, 1f)
            : 1f;
    }

    public float EvaluateWeight(float sceneTimeSeconds)
    {
        if (sceneTimeSeconds < StartTime || sceneTimeSeconds > EndTime || DurationSeconds <= 0f)
            return 0f;

        if (BlendSeconds <= 1e-4f)
            return 1f;

        var halfDur = DurationSeconds * 0.5f;
        var effBlend = MathF.Min(BlendSeconds, halfDur);
        var into = sceneTimeSeconds - StartTime;
        var remain = EndTime - sceneTimeSeconds;

        var inW = into < effBlend ? TimelineMath.EvaluateCurve(KeyframeInterpolation.SmoothStep, into / effBlend) : 1f;
        var outW = remain < effBlend ? TimelineMath.EvaluateCurve(KeyframeInterpolation.SmoothStep, remain / effBlend) : 1f;
        return Math.Clamp(MathF.Min(inW, outW), 0f, 1f);
    }

    public SceneTransform ComputeFollowerTargetTransform(SceneTransform leaderTransform, float followerScale)
    {
        var rad = leaderTransform.YawDegrees * (MathF.PI / 180f);
        var cos = MathF.Cos(rad);
        var sin = MathF.Sin(rad);

        var wx = leaderTransform.Position.X + (RelativeOffset.X * cos) + (RelativeOffset.Z * sin);
        var wy = leaderTransform.Position.Y + RelativeOffset.Y;
        var wz = leaderTransform.Position.Z - (RelativeOffset.X * sin) + (RelativeOffset.Z * cos);

        var yaw = ((leaderTransform.YawDegrees + RelativeYawDegrees) % 360f + 540f) % 360f - 180f;
        return new SceneTransform(new SceneVec3(wx, wy, wz), yaw, followerScale);
    }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(SyncId))
            errors.Add("MultiCharacterSyncGroup sync_id must not be empty.");
        if (string.IsNullOrWhiteSpace(Label))
            errors.Add($"MultiCharacterSyncGroup '{SyncId}' label must not be empty.");
        if (!float.IsFinite(StartTime) || StartTime < 0f)
            errors.Add($"MultiCharacterSyncGroup '{SyncId}' start_time must be >= 0.");
        if (!float.IsFinite(DurationSeconds) || DurationSeconds <= 0f)
            errors.Add($"MultiCharacterSyncGroup '{SyncId}' duration_seconds must be > 0.");
        if (!float.IsFinite(BlendSeconds) || BlendSeconds < 0f)
            errors.Add($"MultiCharacterSyncGroup '{SyncId}' blend_seconds must be >= 0.");
        if (string.IsNullOrWhiteSpace(LeaderCharacterTrackId))
            errors.Add($"MultiCharacterSyncGroup '{SyncId}' leader_character_track_id must not be empty.");
        if (string.IsNullOrWhiteSpace(FollowerCharacterTrackId))
            errors.Add($"MultiCharacterSyncGroup '{SyncId}' follower_character_track_id must not be empty.");
        if (string.Equals(LeaderCharacterTrackId, FollowerCharacterTrackId, StringComparison.Ordinal))
            errors.Add($"MultiCharacterSyncGroup '{SyncId}' leader and follower must be distinct characters.");
        if (!float.IsFinite(ContactHeightRatio) || ContactHeightRatio < 0f || ContactHeightRatio > 1f)
            errors.Add($"MultiCharacterSyncGroup '{SyncId}' contact_height_ratio must be in [0, 1].");
        return errors;
    }
}

/// <summary>
/// Active synchronized character pair evaluated at timestamp <c>t</c>, ready for runtime hand/limb Contact IK.
/// </summary>
public sealed record ActiveSyncPairSample(
    string SyncId,
    string Label,
    string LeaderCharacterTrackId,
    string FollowerCharacterTrackId,
    float Weight,
    bool EnableHandContactIk,
    ContactIkLimb LeaderContactLimb,
    ContactIkLimb FollowerContactLimb,
    float ContactHeightRatio);

/// <summary>
/// Imported 3D scenery / environment mesh (<c>.glb</c>/<c>.gltf</c>, e.g., exported from Blender or a scenery pack)
/// placed in a <see cref="SceneProject"/>.
/// </summary>
public sealed record SceneScenery
{
    [JsonPropertyName("scenery_id")]
    public required string SceneryId { get; init; }

    [JsonPropertyName("display_name")]
    public required string DisplayName { get; init; }

    [JsonPropertyName("asset_path")]
    public required string AssetPath { get; init; }

    [JsonPropertyName("pack_id")]
    public string? PackId { get; init; }

    [JsonPropertyName("transform")]
    public SceneTransform Transform { get; init; } = SceneTransform.Identity;

    [JsonPropertyName("visible")]
    public bool Visible { get; init; } = true;

    [JsonPropertyName("hide_reference_floor")]
    public bool HideReferenceFloor { get; init; } = true;

    /// <summary>
    /// Optional instantaneous world-transform cues (Move / Rotate / Scale) applied at explicit timestamps along the timeline.
    /// </summary>
    [JsonPropertyName("transform_cues")]
    public IReadOnlyList<SceneTransformCue> TransformCues { get; init; } = [];

    /// <summary>
    /// Optional 3D viewport Bezier/Catmull-Rom motion path splines driving smooth moving-prop trajectories.
    /// </summary>
    [JsonPropertyName("path_splines")]
    public IReadOnlyList<MotionPathSpline> PathSplines { get; init; } = [];

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(SceneryId))
            errors.Add("SceneScenery scenery_id must not be empty.");
        if (string.IsNullOrWhiteSpace(DisplayName))
            errors.Add($"SceneScenery '{SceneryId}' display_name must not be empty.");
        if (string.IsNullOrWhiteSpace(AssetPath))
            errors.Add($"SceneScenery '{SceneryId}' asset_path must not be empty.");
        if (!float.IsFinite(Transform.Scale) || Transform.Scale <= 0f)
            errors.Add($"SceneScenery '{SceneryId}' transform.scale must be > 0.");
        return errors;
    }
}
