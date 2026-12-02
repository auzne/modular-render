using System.Collections.Generic;
using System.Text.Json.Serialization;
using ModularRender.Core.Animations;
using ModularRender.Core.Graph;

namespace ModularRender.Core.SceneGraph;

/// <summary>
/// Engine-agnostic 2D node position in the visual Scene Flow Graph editor.
/// </summary>
public readonly record struct GraphPosition(
    [property: JsonPropertyName("x")] float X,
    [property: JsonPropertyName("y")] float Y);

/// <summary>
/// Built-in universal per-node parameters available on every animation node in a Scene Flow Graph.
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

        return errors;
    }
}

/// <summary>
/// Per-link auto-connector settings controlling live bridging between incompatible animations.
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
