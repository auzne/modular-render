using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json.Serialization;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Physics;

/// <summary>
/// Collider primitive supported by the unified secondary-motion (SpringBone) solver.
/// Compatible with VRM 0.x, VRM 1.0 (<c>VRMC_springBone</c>), and MMD rigid-body colliders.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SpringColliderShape
{
    [JsonStringEnumMemberName("sphere")]
    Sphere,

    [JsonStringEnumMemberName("capsule")]
    Capsule
}

/// <summary>
/// A sphere or capsule collider attached to a character bone in local bone space.
/// </summary>
public sealed record SpringColliderDefinition
{
    public required string GroupId { get; init; }
    public required string BoneName { get; init; }
    public SpringColliderShape Shape { get; init; } = SpringColliderShape.Sphere;
    public Vector3 LocalOffset { get; init; } = Vector3.Zero;
    public Vector3 LocalTailOffset { get; init; } = Vector3.Zero;
    public float Radius { get; init; } = 0.05f;
}

/// <summary>
/// Per-joint simulation parameters inside a <see cref="SpringBoneChainDefinition"/>.
/// Defaults align with VRM 1.0 <c>VRMC_springBone</c> recommendations.
/// </summary>
public sealed record SpringBoneJointDefinition
{
    public required string BoneName { get; init; }
    public float HitRadius { get; init; } = 0.02f;
    public float Stiffness { get; init; } = 1.0f;
    public float DragForce { get; init; } = 0.4f;
    public float GravityPower { get; init; } = 0.0f;
    public Vector3 GravityDirection { get; init; } = new(0f, -1f, 0f);

    /// <summary>
    /// Optional maximum angular deflection (radians) from the bone's animated rest direction.
    /// <c>null</c> = unconstrained (VRM default); <c>0</c> = rotationally locked; <c>&gt; 0</c> = swing cone limit.
    /// </summary>
    public float? MaxAngleRadians { get; init; }

    /// <summary>
    /// Optional per-joint collider group IDs overriding <see cref="SpringBoneChainDefinition.ColliderGroupIds"/>.
    /// </summary>
    public IReadOnlyList<string>? ColliderGroupIds { get; init; }
}

/// <summary>
/// Ordered root-to-tip spring bone chain (hair strand, skirt panel, ribbon, cape, ears, tail)
/// referencing zero or more collider groups.
/// </summary>
public sealed record SpringBoneChainDefinition
{
    public required string Name { get; init; }
    public string? Category { get; init; }
    public string? CenterBoneName { get; init; }
    public IReadOnlyList<SpringBoneJointDefinition> Joints { get; init; } = [];
    public IReadOnlyList<string> ColliderGroupIds { get; init; } = [];

    /// <summary>
    /// Returns the explicit <see cref="Category"/> if set, or infers a clean UI category from <see cref="Name"/>.
    /// </summary>
    public string EffectiveCategory => !string.IsNullOrWhiteSpace(Category)
        ? Category!
        : SecondaryMotionCategorizer.CategorizeChainName(Name);
}

/// <summary>
/// Deterministic name-based categorizer grouping VRM and MMD spring chains into logical body/costume parts
/// for per-group and per-chain physics toggling in the Inspector.
/// </summary>
public static class SecondaryMotionCategorizer
{
    public const string CategoryHair = "Hair";
    public const string CategoryEarsAndTail = "Ears & Tail";
    public const string CategoryClothAndSkirt = "Cloth & Skirt";
    public const string CategoryChest = "Chest";
    public const string CategoryAccessories = "Accessories & Other";

    public static readonly IReadOnlyList<string> CategoryOrder =
    [
        CategoryHair,
        CategoryEarsAndTail,
        CategoryClothAndSkirt,
        CategoryChest,
        CategoryAccessories
    ];

    public static string CategorizeChainName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return CategoryAccessories;

        var lower = name.ToLowerInvariant();

        if (ContainsAny(lower, "hair", "bang", "ahoge", "pony", "twin", "braid", "fringe", "髪", "前髪", "後髪", "横髪", "もみあげ", "おさげ", "ツインテ", "ポニテ"))
            return CategoryHair;

        if (ContainsAny(lower, "ear", "tail", "wing", "horn", "耳", "尻尾", "しっぽ", "尾", "羽", "翼"))
            return CategoryEarsAndTail;

        if (ContainsAny(lower, "chest", "bust", "breast", "oppai", "boob", "胸", "乳", "おっぱい", "バスト"))
            return CategoryChest;

        if (ContainsAny(lower, "skirt", "shirt", "coat", "cape", "cloak", "dress", "sleeve", "ribbon", "bow", "tie", "scarf", "collar", "tape", "cloth", "mantle", "frill", "apron", "sash", "belt", "hem", "hood", "jacket", "スカート", "服", "袖", "マント", "リボン", "ネクタイ", "マフラー", "襟", "布", "フリル", "エプロン", "帯", "コート"))
            return CategoryClothAndSkirt;

        return CategoryAccessories;
    }

    private static bool ContainsAny(string haystack, params string[] needles)
    {
        for (var i = 0; i < needles.Length; i++)
        {
            if (haystack.Contains(needles[i], StringComparison.Ordinal))
                return true;
        }

        return false;
    }
}

/// <summary>
/// Engine-agnostic secondary-motion rig definition extracted from VRM 0.x, VRM 1.0,
/// MMD (<c>.pmx</c>/<c>.pmd</c>), or custom character metadata.
/// </summary>
public sealed record SecondaryMotionRigDefinition
{
    public static SecondaryMotionRigDefinition Empty { get; } = new()
    {
        SourceFormat = "None",
        Chains = [],
        Colliders = []
    };

    public required string SourceFormat { get; init; }
    public IReadOnlyList<SpringBoneChainDefinition> Chains { get; init; } = [];
    public IReadOnlyList<SpringColliderDefinition> Colliders { get; init; } = [];

    public bool HasSimulationData => Chains.Count > 0;

    public int TotalJointCount
    {
        get
        {
            var total = 0;
            for (var i = 0; i < Chains.Count; i++)
                total += Chains[i].Joints.Count;
            return total;
        }
    }
}

/// <summary>
/// Per-character deterministic secondary-motion (SpringBone) settings stored in <see cref="CharacterTrack"/>.
/// </summary>
public sealed record SecondaryMotionSettings
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; init; } = true;

    [JsonPropertyName("stiffness_scale")]
    public float StiffnessScale { get; init; } = 1.0f;

    [JsonPropertyName("gravity_scale")]
    public float GravityScale { get; init; } = 1.0f;

    [JsonPropertyName("drag_scale")]
    public float DragScale { get; init; } = 1.0f;

    [JsonPropertyName("wind_velocity")]
    public SceneVec3 WindVelocity { get; init; } = SceneVec3.Zero;

    [JsonPropertyName("wind_turbulence")]
    public float WindTurbulence { get; init; } = 0.0f;

    [JsonPropertyName("simulation_fps")]
    public int SimulationFps { get; init; } = 60;

    [JsonPropertyName("warmup_seconds")]
    public float WarmupSeconds { get; init; } = 0.35f;

    [JsonPropertyName("disabled_chains")]
    public IReadOnlyList<string> DisabledChains { get; init; } = [];

    public bool IsChainDisabled(string chainName)
    {
        if (string.IsNullOrWhiteSpace(chainName) || DisabledChains is null || DisabledChains.Count == 0)
            return false;

        for (var i = 0; i < DisabledChains.Count; i++)
        {
            if (string.Equals(DisabledChains[i], chainName, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public IReadOnlyList<string> Validate(string characterTrackId)
    {
        var errors = new List<string>();
        if (!float.IsFinite(StiffnessScale) || StiffnessScale < 0f || StiffnessScale > 5f)
            errors.Add($"CharacterTrack '{characterTrackId}' secondary_motion.stiffness_scale must be in [0, 5].");
        if (!float.IsFinite(GravityScale) || GravityScale < 0f || GravityScale > 5f)
            errors.Add($"CharacterTrack '{characterTrackId}' secondary_motion.gravity_scale must be in [0, 5].");
        if (!float.IsFinite(DragScale) || DragScale < 0.05f || DragScale > 5f)
            errors.Add($"CharacterTrack '{characterTrackId}' secondary_motion.drag_scale must be in [0.05, 5].");
        if (!float.IsFinite(WindTurbulence) || WindTurbulence < 0f || WindTurbulence > 5f)
            errors.Add($"CharacterTrack '{characterTrackId}' secondary_motion.wind_turbulence must be in [0, 5].");
        if (SimulationFps < 15 || SimulationFps > 240)
            errors.Add($"CharacterTrack '{characterTrackId}' secondary_motion.simulation_fps must be in [15, 240].");
        if (!float.IsFinite(WarmupSeconds) || WarmupSeconds < 0f || WarmupSeconds > 5f)
            errors.Add($"CharacterTrack '{characterTrackId}' secondary_motion.warmup_seconds must be in [0, 5].");
        return errors;
    }

    public string ComputeFingerprint()
    {
        var disabledPart = DisabledChains is { Count: > 0 }
            ? string.Join(",", DisabledChains
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Select(c => c.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase))
            : string.Empty;

        return string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "en={0};st={1:F3};gr={2:F3};dr={3:F3};w={4:F3},{5:F3},{6:F3};tb={7:F3};fps={8};wu={9:F3};off={10}",
            Enabled ? 1 : 0,
            StiffnessScale,
            GravityScale,
            DragScale,
            WindVelocity.X,
            WindVelocity.Y,
            WindVelocity.Z,
            WindTurbulence,
            SimulationFps,
            WarmupSeconds,
            disabledPart);
    }
}
