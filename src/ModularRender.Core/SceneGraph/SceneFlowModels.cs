using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using ModularRender.Core.Animations;
using ModularRender.Core.Graph;
using ModularRender.Core.Interactions;

namespace ModularRender.Core.SceneGraph;

/// <summary>
/// Engine-agnostic 2D node position in the visual Scene Flow Graph editor.
/// </summary>
public readonly record struct GraphPosition(
    [property: JsonPropertyName("x")] float X,
    [property: JsonPropertyName("y")] float Y);

/// <summary>
/// Built-in universal and creator-defined per-node parameters on an animation node in a Scene Flow Graph.
/// Implements value-based dictionary equality on <see cref="CustomParameters"/> for Undo/Redo and UI diffing.
/// </summary>
public sealed record NodeParameters
{
    [JsonPropertyName("speed")]
    public float Speed { get; init; } = 1.0f;

    [JsonPropertyName("loop_count")]
    public int? LoopCount { get; init; }

    [JsonPropertyName("duration_seconds")]
    public float? DurationSeconds { get; init; }

    [JsonPropertyName("neutral_point_override")]
    public float? NeutralPointOverride { get; init; }

    [JsonPropertyName("blend_seconds_override")]
    public float? BlendSecondsOverride { get; init; }

    [JsonPropertyName("mirror")]
    public bool Mirror { get; init; }

    [JsonPropertyName("motion_mode_override")]
    public MotionMode? MotionModeOverride { get; init; }

    /// <summary>
    /// Travel direction preset for <see cref="MotionMode.RootMotion"/> locomotion clips
    /// (e.g., walking up/down slopes, straight up/down, or backward). Defaults to flat forward.
    /// </summary>
    [JsonPropertyName("travel_direction")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public LocomotionTravelDirection TravelDirection { get; init; } = LocomotionTravelDirection.Forward;

    /// <summary>
    /// Optional explicit elevation/slope angle in degrees (<c>[-90, +90]</c>; positive = up, negative = down).
    /// Overrides the preset's default slope angle when specified.
    /// </summary>
    [JsonPropertyName("travel_pitch_degrees")]
    public float? TravelPitchDegrees { get; init; }

    /// <summary>
    /// Optional horizontal travel heading offset in degrees (<c>[-180, +180]</c>) relative to character facing yaw.
    /// </summary>
    [JsonPropertyName("travel_yaw_offset_degrees")]
    public float? TravelYawOffsetDegrees { get; init; }

    /// <summary>
    /// When <see langword="true"/>, tilts the character's body pitch along the travel slope angle.
    /// When <see langword="false"/> (default), the character stays upright while climbing/descending.
    /// </summary>
    [JsonPropertyName("align_pitch_to_travel")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AlignPitchToTravel { get; init; }

    [JsonPropertyName("custom_parameters")]
    public IReadOnlyDictionary<string, ParameterValue>? CustomParameters { get; init; }

    /// <summary>
    /// Optional spatial prop anchor linked to this animation node for "Walk to Chair &amp; Sit"
    /// automatic approach steering, yaw alignment, and Contact IK height matching.
    /// </summary>
    [JsonPropertyName("prop_anchor_target")]
    public PropAnchorTarget? PropAnchorTarget { get; init; }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (!float.IsFinite(Speed) || Speed <= 0f)
            errors.Add("speed must be a finite value > 0.");

        if (LoopCount is int loops && loops < 1)
            errors.Add("loop_count must be >= 1 when specified.");

        if (DurationSeconds is float duration && (!float.IsFinite(duration) || duration <= 0f))
            errors.Add("duration_seconds must be a finite value > 0 when specified.");

        if (NeutralPointOverride is float np && (!float.IsFinite(np) || np < 0f || np > 1f))
            errors.Add("neutral_point_override must be in [0.0, 1.0] when specified.");

        if (BlendSecondsOverride is float blend && (!float.IsFinite(blend) || blend < 0f))
            errors.Add("blend_seconds_override must be a finite value >= 0 when specified.");

        if (TravelPitchDegrees is float travelPitch && (!float.IsFinite(travelPitch) || travelPitch < -90f || travelPitch > 90f))
            errors.Add("travel_pitch_degrees must be in [-90, 90] when specified.");

        if (TravelYawOffsetDegrees is float travelYaw && (!float.IsFinite(travelYaw) || travelYaw < -180f || travelYaw > 180f))
            errors.Add("travel_yaw_offset_degrees must be in [-180, 180] when specified.");

        if (CustomParameters is not null)
        {
            foreach (var (key, val) in CustomParameters)
            {
                if (string.IsNullOrWhiteSpace(key))
                    errors.Add("custom_parameters keys must not be empty.");
                if (val.Type == AnimationParameterType.Float && !float.IsFinite(val.FloatValue))
                    errors.Add($"custom_parameters['{key}'] float value must be finite.");
            }
        }

        return errors;
    }

    public bool Equals(NodeParameters? other)
    {
        if (other is null)
            return false;
        if (ReferenceEquals(this, other))
            return true;

        return Speed.Equals(other.Speed) &&
               LoopCount == other.LoopCount &&
               Nullable.Equals(DurationSeconds, other.DurationSeconds) &&
               Nullable.Equals(NeutralPointOverride, other.NeutralPointOverride) &&
               Nullable.Equals(BlendSecondsOverride, other.BlendSecondsOverride) &&
               Mirror == other.Mirror &&
               MotionModeOverride == other.MotionModeOverride &&
               TravelDirection == other.TravelDirection &&
               Nullable.Equals(TravelPitchDegrees, other.TravelPitchDegrees) &&
               Nullable.Equals(TravelYawOffsetDegrees, other.TravelYawOffsetDegrees) &&
               AlignPitchToTravel == other.AlignPitchToTravel &&
               Equals(PropAnchorTarget, other.PropAnchorTarget) &&
               CustomDictionariesEqual(CustomParameters, other.CustomParameters);
    }

    public override int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(Speed);
        hc.Add(LoopCount);
        hc.Add(DurationSeconds);
        hc.Add(NeutralPointOverride);
        hc.Add(BlendSecondsOverride);
        hc.Add(Mirror);
        hc.Add(MotionModeOverride);
        hc.Add(TravelDirection);
        hc.Add(TravelPitchDegrees);
        hc.Add(TravelYawOffsetDegrees);
        hc.Add(AlignPitchToTravel);
        hc.Add(PropAnchorTarget);
        if (CustomParameters is { Count: > 0 })
        {
            foreach (var kvp in CustomParameters.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                hc.Add(kvp.Key, StringComparer.Ordinal);
                hc.Add(kvp.Value);
            }
        }

        return hc.ToHashCode();
    }

    private static bool CustomDictionariesEqual(
        IReadOnlyDictionary<string, ParameterValue>? a,
        IReadOnlyDictionary<string, ParameterValue>? b)
    {
        var countA = a?.Count ?? 0;
        var countB = b?.Count ?? 0;
        if (countA != countB)
            return false;
        if (countA == 0)
            return true;

        foreach (var (key, valA) in a!)
        {
            if (!b!.TryGetValue(key, out var valB) || valA != valB)
                return false;
        }

        return true;
    }
}

/// <summary>
/// Per-link auto-connector settings controlling live bridging between incompatible animations.
/// Defaults in Phase 2 to deterministic seeded <see cref="AutoConnectMode.RandomBridge"/> over simple paths.
/// </summary>
public sealed record SmartBridgeConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; init; } = true;

    [JsonPropertyName("mode")]
    public AutoConnectMode Mode { get; init; } = AutoConnectMode.ShortestPath;

    [JsonPropertyName("max_hops")]
    public int MaxHops { get; init; } = AutoConnectOptions.DefaultMaxHops;

    [JsonPropertyName("seed")]
    public int Seed { get; init; }

    [JsonPropertyName("required_tags")]
    public IReadOnlyList<string>? RequiredTags { get; init; }

    [JsonPropertyName("excluded_tags")]
    public IReadOnlyList<string>? ExcludedTags { get; init; }

    [JsonPropertyName("allow_stance_only_edges")]
    public bool AllowStanceOnlyEdges { get; init; } = true;

    public AutoConnectOptions ToAutoConnectOptions() => new()
    {
        Mode = Mode,
        MaxHops = MaxHops,
        Seed = Seed,
        RequiredTags = RequiredTags,
        ExcludedTags = ExcludedTags,
        AllowStanceOnlyEdges = AllowStanceOnlyEdges
    };

    public bool Equals(SmartBridgeConfig? other)
    {
        if (other is null)
            return false;
        if (ReferenceEquals(this, other))
            return true;

        return Enabled == other.Enabled &&
               Mode == other.Mode &&
               MaxHops == other.MaxHops &&
               Seed == other.Seed &&
               AllowStanceOnlyEdges == other.AllowStanceOnlyEdges &&
               TagListsEqual(RequiredTags, other.RequiredTags) &&
               TagListsEqual(ExcludedTags, other.ExcludedTags);
    }

    public override int GetHashCode()
    {
        var hc = new HashCode();
        hc.Add(Enabled);
        hc.Add(Mode);
        hc.Add(MaxHops);
        hc.Add(Seed);
        hc.Add(AllowStanceOnlyEdges);
        if (RequiredTags is not null)
        {
            foreach (var t in RequiredTags)
                hc.Add(t, StringComparer.OrdinalIgnoreCase);
        }

        if (ExcludedTags is not null)
        {
            foreach (var t in ExcludedTags)
                hc.Add(t, StringComparer.OrdinalIgnoreCase);
        }

        return hc.ToHashCode();
    }

    private static bool TagListsEqual(IReadOnlyList<string>? a, IReadOnlyList<string>? b)
    {
        var countA = a?.Count ?? 0;
        var countB = b?.Count ?? 0;
        if (countA != countB)
            return false;
        if (countA == 0)
            return true;

        for (var i = 0; i < countA; i++)
        {
            if (!string.Equals(a![i], b![i], StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }
}

/// <summary>
/// A modular animation instance placed inside a character's <see cref="SceneFlowGraph"/>.
/// </summary>
public sealed record SceneFlowNode
{
    [JsonPropertyName("node_id")]
    public required string NodeId { get; init; }

    [JsonPropertyName("animation_id")]
    public required string AnimationId { get; init; }

    [JsonPropertyName("label")]
    public string? Label { get; init; }

    [JsonPropertyName("position")]
    public GraphPosition Position { get; init; }

    [JsonPropertyName("parameters")]
    public NodeParameters Parameters { get; init; } = new();
}

/// <summary>
/// Directed transition link connecting two nodes in a <see cref="SceneFlowGraph"/>.
/// </summary>
public sealed record SceneFlowLink
{
    [JsonPropertyName("link_id")]
    public required string LinkId { get; init; }

    [JsonPropertyName("from_node_id")]
    public required string FromNodeId { get; init; }

    [JsonPropertyName("to_node_id")]
    public required string ToNodeId { get; init; }

    [JsonPropertyName("blend_seconds_override")]
    public float? BlendSecondsOverride { get; init; }

    [JsonPropertyName("allow_soft_override")]
    public bool AllowSoftOverride { get; init; }

    [JsonPropertyName("bridge_config")]
    public SmartBridgeConfig? BridgeConfig { get; init; }
}

/// <summary>
/// Serializable snapshot representation of a <see cref="SceneFlowGraph"/>.
/// </summary>
public sealed record SceneFlowGraphSnapshot
{
    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; init; } = 1;

    [JsonPropertyName("graph_id")]
    public required string GraphId { get; init; }

    [JsonPropertyName("entry_node_id")]
    public string? EntryNodeId { get; init; }

    [JsonPropertyName("nodes")]
    public IReadOnlyList<SceneFlowNode> Nodes { get; init; } = [];

    [JsonPropertyName("links")]
    public IReadOnlyList<SceneFlowLink> Links { get; init; } = [];
}
