using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Physics;

/// <summary>
/// Built-in physical response presets for deterministic deformable props/furniture (Step 5.2).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ObjectDeformationPreset
{
    [JsonStringEnumMemberName("plush_couch")]
    PlushCouch = 0,

    [JsonStringEnumMemberName("soft_mattress")]
    SoftMattress = 1,

    [JsonStringEnumMemberName("memory_foam_cushion")]
    MemoryFoamCushion = 2,

    [JsonStringEnumMemberName("firm_upholstery")]
    FirmUpholstery = 3,

    [JsonStringEnumMemberName("custom")]
    Custom = 4
}

/// <summary>
/// Controls how deterministic object deformation is realized on a prop's meshes.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ObjectDeformationMode
{
    /// <summary>
    /// Automatically drives matching contact-zone BlendShapes when present on the prop mesh,
    /// otherwise applies the deterministic vertex-displacement <c>.gdshader</c> surface.
    /// </summary>
    [JsonStringEnumMemberName("auto")]
    Auto = 0,

    /// <summary>
    /// Always applies the deterministic vertex-displacement <c>.gdshader</c> surface.
    /// </summary>
    [JsonStringEnumMemberName("shader")]
    VertexDisplacementShader = 1,

    /// <summary>
    /// Drives contact-zone BlendShapes only (leaves mesh materials untouched).
    /// </summary>
    [JsonStringEnumMemberName("blendshapes")]
    BlendShapesOnly = 2,

    /// <summary>
    /// Drives both matching contact-zone BlendShapes and the vertex-displacement shader.
    /// </summary>
    [JsonStringEnumMemberName("both")]
    Both = 3
}

/// <summary>
/// Optional explicit contact zone on a deformable prop (in prop local space) that can map
/// character proximity &amp; weight directly to a named BlendShape morph target or local depth override.
/// </summary>
public sealed record ObjectDeformationZone
{
    [JsonPropertyName("zone_id")]
    public required string ZoneId { get; init; }

    [JsonPropertyName("label")]
    public string Label { get; init; } = "Contact Zone";

    [JsonPropertyName("local_center")]
    public SceneVec3 LocalCenter { get; init; } = SceneVec3.Zero;

    [JsonPropertyName("radius_meters")]
    public float RadiusMeters { get; init; } = 0.42f;

    [JsonPropertyName("max_depth_meters")]
    public float? MaxDepthMeters { get; init; }

    /// <summary>
    /// Optional BlendShape / morph target name on the prop mesh driven deterministically (<c>0..1</c>)
    /// by character contact &amp; weight inside this zone.
    /// </summary>
    [JsonPropertyName("blend_shape_name")]
    public string? BlendShapeName { get; init; }

    public IReadOnlyList<string> Validate(string propId)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(ZoneId))
            errors.Add($"SceneProp '{propId}' deformation zone_id must not be empty.");
        if (!float.IsFinite(RadiusMeters) || RadiusMeters < 0.05f || RadiusMeters > 5.0f)
            errors.Add($"SceneProp '{propId}' deformation zone '{ZoneId}' radius_meters must be in [0.05, 5.0].");
        if (MaxDepthMeters is float md && (!float.IsFinite(md) || md < 0f || md > 1.0f))
            errors.Add($"SceneProp '{propId}' deformation zone '{ZoneId}' max_depth_meters must be in [0, 1.0].");
        return errors;
    }
}

/// <summary>
/// Deterministic object deformation settings persisted on <see cref="Interactions.SceneProp"/> (Step 5.2).
/// Evaluates purely from the prop's evaluated transform, explicit settings, and posed character contact
/// points + weight metadata — guaranteeing scrub-exact playback, 3D export, and Cycles parity.
/// </summary>
public sealed record ObjectDeformationSettings
{
    public const int MaxShaderContactPoints = 8;

    [JsonPropertyName("enabled")]
    public bool Enabled { get; init; }

    [JsonPropertyName("preset")]
    public ObjectDeformationPreset Preset { get; init; } = ObjectDeformationPreset.PlushCouch;

    [JsonPropertyName("mode")]
    public ObjectDeformationMode Mode { get; init; } = ObjectDeformationMode.Auto;

    /// <summary>
    /// Reference character weight (kg) corresponding to a <c>1.0x</c> nominal indentation factor.
    /// </summary>
    [JsonPropertyName("reference_weight_kg")]
    public float ReferenceWeightKg { get; init; } = 70.0f;

    /// <summary>
    /// Maximum vertical indentation depth (in prop local meters) at nominal reference weight.
    /// </summary>
    [JsonPropertyName("max_indent_depth_meters")]
    public float MaxIndentDepthMeters { get; init; } = 0.085f;

    /// <summary>
    /// Horizontal Gaussian contact radius (in prop local meters) around each character contact point.
    /// </summary>
    [JsonPropertyName("contact_radius_meters")]
    public float ContactRadiusMeters { get; init; } = 0.42f;

    /// <summary>
    /// Vertical contact activation band (in prop local meters) above the deformable surface top.
    /// </summary>
    [JsonPropertyName("vertical_contact_range_meters")]
    public float VerticalContactRangeMeters { get; init; } = 0.55f;

    /// <summary>
    /// Optional explicit top surface height in prop local Y meters. When omitted (<see langword="null"/>),
    /// auto-inferred from the prop's primary seat anchor or mesh local bounding box top.
    /// </summary>
    [JsonPropertyName("surface_top_local_y")]
    public float? SurfaceTopLocalY { get; init; }

    /// <summary>
    /// Cushion firmness (<c>0</c> = very soft/deep sink, <c>1</c> = very firm/subtle dent).
    /// </summary>
    [JsonPropertyName("firmness")]
    public float Firmness { get; init; } = 0.42f;

    /// <summary>
    /// Volume-preserving surrounding rim lift (<c>0..1</c>) around each depression crater.
    /// </summary>
    [JsonPropertyName("edge_bulge")]
    public float EdgeBulge { get; init; } = 0.28f;

    /// <summary>
    /// Controls how strongly character <c>weight_kg</c> scales indentation relative to <see cref="ReferenceWeightKg"/>
    /// (<c>0</c> = ignore weight differences, <c>1</c> = proportional, <c>2</c> = exaggerated).
    /// </summary>
    [JsonPropertyName("weight_influence")]
    public float WeightInfluence { get; init; } = 1.0f;

    /// <summary>
    /// Local indentation direction vector in prop space (defaults to straight down <c>(0, -1, 0)</c>).
    /// </summary>
    [JsonPropertyName("deform_direction_local")]
    public SceneVec3 DeformDirectionLocal { get; init; } = new(0f, -1f, 0f);

    /// <summary>
    /// Optional explicit contact zones for BlendShape targeting or per-region indentation tuning.
    /// </summary>
    [JsonPropertyName("contact_zones")]
    public IReadOnlyList<ObjectDeformationZone> ContactZones { get; init; } = [];

    public static ObjectDeformationSettings FromPreset(ObjectDeformationPreset preset, bool enabled = true) => preset switch
    {
        ObjectDeformationPreset.SoftMattress => new ObjectDeformationSettings
        {
            Enabled = enabled,
            Preset = ObjectDeformationPreset.SoftMattress,
            Mode = ObjectDeformationMode.Auto,
            ReferenceWeightKg = 70.0f,
            MaxIndentDepthMeters = 0.115f,
            ContactRadiusMeters = 0.52f,
            VerticalContactRangeMeters = 0.62f,
            Firmness = 0.34f,
            EdgeBulge = 0.24f,
            WeightInfluence = 1.0f
        },
        ObjectDeformationPreset.MemoryFoamCushion => new ObjectDeformationSettings
        {
            Enabled = enabled,
            Preset = ObjectDeformationPreset.MemoryFoamCushion,
            Mode = ObjectDeformationMode.Auto,
            ReferenceWeightKg = 70.0f,
            MaxIndentDepthMeters = 0.080f,
            ContactRadiusMeters = 0.34f,
            VerticalContactRangeMeters = 0.48f,
            Firmness = 0.28f,
            EdgeBulge = 0.36f,
            WeightInfluence = 1.0f
        },
        ObjectDeformationPreset.FirmUpholstery => new ObjectDeformationSettings
        {
            Enabled = enabled,
            Preset = ObjectDeformationPreset.FirmUpholstery,
            Mode = ObjectDeformationMode.Auto,
            ReferenceWeightKg = 70.0f,
            MaxIndentDepthMeters = 0.042f,
            ContactRadiusMeters = 0.30f,
            VerticalContactRangeMeters = 0.42f,
            Firmness = 0.72f,
            EdgeBulge = 0.14f,
            WeightInfluence = 0.85f
        },
        _ => new ObjectDeformationSettings
        {
            Enabled = enabled,
            Preset = ObjectDeformationPreset.PlushCouch,
            Mode = ObjectDeformationMode.Auto,
            ReferenceWeightKg = 70.0f,
            MaxIndentDepthMeters = 0.090f,
            ContactRadiusMeters = 0.42f,
            VerticalContactRangeMeters = 0.55f,
            Firmness = 0.42f,
            EdgeBulge = 0.28f,
            WeightInfluence = 1.0f
        }
    };

    public IReadOnlyList<string> Validate(string propId)
    {
        var errors = new List<string>();
        if (!Enum.IsDefined(Preset))
            errors.Add($"SceneProp '{propId}' deformation preset '{Preset}' is not supported.");
        if (!Enum.IsDefined(Mode))
            errors.Add($"SceneProp '{propId}' deformation mode '{Mode}' is not supported.");
        if (!float.IsFinite(ReferenceWeightKg) || ReferenceWeightKg < 5f || ReferenceWeightKg > 2000f)
            errors.Add($"SceneProp '{propId}' deformation reference_weight_kg must be in [5, 2000].");
        if (!float.IsFinite(MaxIndentDepthMeters) || MaxIndentDepthMeters < 0f || MaxIndentDepthMeters > 0.6f)
            errors.Add($"SceneProp '{propId}' deformation max_indent_depth_meters must be in [0, 0.6].");
        if (!float.IsFinite(ContactRadiusMeters) || ContactRadiusMeters < 0.05f || ContactRadiusMeters > 3.0f)
            errors.Add($"SceneProp '{propId}' deformation contact_radius_meters must be in [0.05, 3.0].");
        if (!float.IsFinite(VerticalContactRangeMeters) || VerticalContactRangeMeters < 0.05f || VerticalContactRangeMeters > 2.5f)
            errors.Add($"SceneProp '{propId}' deformation vertical_contact_range_meters must be in [0.05, 2.5].");
        if (SurfaceTopLocalY is float sy && (!float.IsFinite(sy) || sy < -5f || sy > 10f))
            errors.Add($"SceneProp '{propId}' deformation surface_top_local_y must be in [-5, 10].");
        if (!float.IsFinite(Firmness) || Firmness < 0f || Firmness > 1f)
            errors.Add($"SceneProp '{propId}' deformation firmness must be in [0, 1].");
        if (!float.IsFinite(EdgeBulge) || EdgeBulge < 0f || EdgeBulge > 1f)
            errors.Add($"SceneProp '{propId}' deformation edge_bulge must be in [0, 1].");
        if (!float.IsFinite(WeightInfluence) || WeightInfluence < 0f || WeightInfluence > 2.5f)
            errors.Add($"SceneProp '{propId}' deformation weight_influence must be in [0, 2.5].");

        var seenZones = new HashSet<string>(StringComparer.Ordinal);
        if (ContactZones is { Count: > 0 })
        {
            foreach (var zone in ContactZones)
            {
                if (!string.IsNullOrWhiteSpace(zone.ZoneId) && !seenZones.Add(zone.ZoneId))
                    errors.Add($"SceneProp '{propId}' deformation contains duplicate zone_id '{zone.ZoneId}'.");
                errors.AddRange(zone.Validate(propId));
            }
        }

        return errors;
    }
}

/// <summary>
/// World-space contact probe emitted from a posed character's body parts (hips, chest, feet, hands, head)
/// carrying the character's weight metadata for deterministic prop deformation evaluation.
/// </summary>
public readonly record struct DeformationContactPoint(
    string CharacterTrackId,
    SceneVec3 WorldPosition,
    float RadiusMeters,
    float WeightKg,
    float LoadFraction);

/// <summary>
/// Single evaluated local-space contact depression impulse driving both the GPU vertex-displacement
/// shader and CPU 3D-export / Cycles deformation parity.
/// </summary>
public readonly record struct EvaluatedDeformationImpulse(
    SceneVec3 LocalPosition,
    float RadiusMeters,
    float DepthMeters,
    float EdgeBulge);

/// <summary>
/// Complete deterministic deformation evaluation snapshot for one <see cref="Interactions.SceneProp"/>
/// at an explicit timeline timestamp.
/// </summary>
public sealed record EvaluatedPropDeformation(
    bool IsActive,
    SceneVec3 LocalDeformDirection,
    float MinDeformHeight,
    float MaxDeformHeight,
    float MaxActiveDepthMeters,
    IReadOnlyList<EvaluatedDeformationImpulse> Impulses,
    IReadOnlyDictionary<string, float> BlendShapeWeights)
{
    public static EvaluatedPropDeformation Inactive { get; } = new(
        IsActive: false,
        LocalDeformDirection: new SceneVec3(0f, -1f, 0f),
        MinDeformHeight: 0f,
        MaxDeformHeight: 1f,
        MaxActiveDepthMeters: 0f,
        Impulses: [],
        BlendShapeWeights: new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase));
}
