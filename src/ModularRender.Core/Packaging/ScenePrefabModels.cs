using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Packaging;

/// <summary>
/// High-level category of a reusable <see cref="ScenePrefabDocument"/> stored in the Asset Browser
/// or exchanged as a portable <c>.mrprefab.json</c> file.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ScenePrefabKind
{
    [JsonStringEnumMemberName("scene_layout")]
    SceneLayout = 0,

    [JsonStringEnumMemberName("shot_preset")]
    ShotPreset = 1,

    [JsonStringEnumMemberName("character_pose_preset")]
    CharacterPosePreset = 2
}

/// <summary>
/// Controls how a <see cref="ScenePrefabDocument"/> is applied into an active <see cref="SceneProject"/>.
/// </summary>
public enum ScenePrefabApplyMode
{
    /// <summary>
    /// Appends prefab lights, props, sceneries, and shots with collision-free IDs (updates Environment if included).
    /// </summary>
    Merge = 0,

    /// <summary>
    /// Replaces each matching scene section included in the prefab (e.g. lights, props, camera shots, environment)
    /// while preserving characters, audio, and sections not included in the prefab.
    /// </summary>
    ReplaceMatchingSections = 1,

    /// <summary>
    /// Inserts a <see cref="ScenePrefabKind.ShotPreset"/> at the current playhead timestamp.
    /// </summary>
    InsertAtPlayhead = 2,

    /// <summary>
    /// Replaces existing camera shots with the <see cref="ScenePrefabKind.ShotPreset"/> starting at <c>0.0s</c>.
    /// </summary>
    ReplaceCameraTrack = 3,

    /// <summary>
    /// Applies a <see cref="ScenePrefabKind.CharacterPosePreset"/> onto the currently active character track.
    /// </summary>
    ApplyToActiveCharacter = 4,

    /// <summary>
    /// Spawns a new character track initialized with the <see cref="ScenePrefabKind.CharacterPosePreset"/>.
    /// </summary>
    SpawnNewCharacter = 5
}

/// <summary>
/// Reusable bundle of lighting, environment/Lookbook/HDRI skybox, camera shots, props, sceneries,
/// and environment post-process shaders.
/// </summary>
public sealed record SceneLayoutPrefabPayload
{
    [JsonPropertyName("include_environment")]
    public bool IncludeEnvironment { get; init; }

    [JsonPropertyName("environment_track")]
    public EnvironmentTrack? EnvironmentTrack { get; init; }

    [JsonPropertyName("include_lights")]
    public bool IncludeLights { get; init; }

    [JsonPropertyName("lights")]
    public IReadOnlyList<SceneLight> Lights { get; init; } = [];

    [JsonPropertyName("include_camera")]
    public bool IncludeCamera { get; init; }

    [JsonPropertyName("camera_shots")]
    public IReadOnlyList<CameraShot> CameraShots { get; init; } = [];

    [JsonPropertyName("include_props")]
    public bool IncludeProps { get; init; }

    [JsonPropertyName("props")]
    public IReadOnlyList<SceneProp> Props { get; init; } = [];

    [JsonPropertyName("include_sceneries")]
    public bool IncludeSceneries { get; init; }

    [JsonPropertyName("sceneries")]
    public IReadOnlyList<SceneScenery> Sceneries { get; init; } = [];

    [JsonPropertyName("include_environment_shaders")]
    public bool IncludeEnvironmentShaders { get; init; }

    [JsonPropertyName("environment_shaders")]
    public IReadOnlyList<CustomShaderAttachment> EnvironmentShaders { get; init; } = [];

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!IncludeEnvironment && !IncludeLights && !IncludeCamera &&
            !IncludeProps && !IncludeSceneries && !IncludeEnvironmentShaders)
        {
            errors.Add("SceneLayoutPrefabPayload must include at least one scene section.");
        }

        if (IncludeEnvironment && EnvironmentTrack is not null)
        {
            errors.AddRange(EnvironmentTrack.Validate());
            foreach (var cue in EnvironmentTrack.Cues)
                errors.AddRange(cue.Validate());
        }

        if (IncludeLights)
        {
            foreach (var light in Lights)
                errors.AddRange(light.Validate());
        }

        if (IncludeCamera)
        {
            foreach (var shot in CameraShots)
                errors.AddRange(shot.Validate());
        }

        if (IncludeProps)
        {
            foreach (var prop in Props)
                errors.AddRange(prop.Validate());
        }

        if (IncludeSceneries)
        {
            foreach (var scenery in Sceneries)
                errors.AddRange(scenery.Validate());
        }

        if (IncludeEnvironmentShaders)
        {
            foreach (var shader in EnvironmentShaders)
                errors.AddRange(shader.Validate());
        }

        return errors;
    }
}

/// <summary>
/// Reusable Camera Shot Preset capturing a <see cref="CameraShot"/> (Director Assist, Manual Keyframes,
/// or 3D Dolly/Crane Path), optionally paired with a matching Lookbook mood cue and accent lights.
/// </summary>
public sealed record ShotPresetPrefabPayload
{
    [JsonPropertyName("shot")]
    public required CameraShot Shot { get; init; }

    [JsonPropertyName("include_environment_cue")]
    public bool IncludeEnvironmentCue { get; init; }

    [JsonPropertyName("environment_cue")]
    public EnvironmentCue? EnvironmentCue { get; init; }

    [JsonPropertyName("include_lights")]
    public bool IncludeLights { get; init; }

    [JsonPropertyName("lights")]
    public IReadOnlyList<SceneLight> Lights { get; init; } = [];

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Shot is null)
            errors.Add("ShotPresetPrefabPayload shot must not be null.");
        else
            errors.AddRange(Shot.Validate());

        if (IncludeEnvironmentCue && EnvironmentCue is not null)
            errors.AddRange(EnvironmentCue.Validate());

        if (IncludeLights)
        {
            foreach (var light in Lights)
                errors.AddRange(light.Validate());
        }

        return errors;
    }
}

/// <summary>
/// Reusable Character Pose / Setup Preset capturing a character's primary animation or Scene Flow Graph,
/// facial expression &amp; auto-blink/look-at settings, optional transform, hidden mesh parts, and physics settings.
/// </summary>
public sealed record CharacterPosePrefabPayload
{
    [JsonPropertyName("include_graph")]
    public bool IncludeGraph { get; init; } = true;

    [JsonPropertyName("animation_id")]
    public string? AnimationId { get; init; }

    [JsonPropertyName("node_parameters")]
    public NodeParameters? NodeParameters { get; init; }

    [JsonPropertyName("graph_snapshot")]
    public SceneFlowGraphSnapshot? GraphSnapshot { get; init; }

    [JsonPropertyName("include_transform")]
    public bool IncludeTransform { get; init; }

    [JsonPropertyName("transform")]
    public SceneTransform? Transform { get; init; }

    [JsonPropertyName("include_expression")]
    public bool IncludeExpression { get; init; } = true;

    [JsonPropertyName("expression_settings")]
    public CharacterExpressionSettings? ExpressionSettings { get; init; }

    [JsonPropertyName("include_hidden_mesh_parts")]
    public bool IncludeHiddenMeshParts { get; init; }

    [JsonPropertyName("hidden_mesh_parts")]
    public IReadOnlyList<string> HiddenMeshParts { get; init; } = [];

    [JsonPropertyName("include_physics_settings")]
    public bool IncludePhysicsSettings { get; init; }

    [JsonPropertyName("secondary_motion")]
    public SecondaryMotionSettings? SecondaryMotion { get; init; }

    [JsonPropertyName("soft_tissue")]
    public CharacterSoftTissueSettings? SoftTissue { get; init; }

    [JsonPropertyName("contact_physics")]
    public CharacterContactPhysicsSettings? ContactPhysics { get; init; }

    [JsonPropertyName("weight_kg")]
    public float? WeightKg { get; init; }

    [JsonIgnore]
    public string? PrimaryAnimationId
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(AnimationId))
                return AnimationId;

            if (GraphSnapshot is { Nodes.Count: > 0 } snap)
            {
                if (!string.IsNullOrWhiteSpace(snap.EntryNodeId))
                {
                    var entry = snap.Nodes.FirstOrDefault(n =>
                        string.Equals(n.NodeId, snap.EntryNodeId, StringComparison.Ordinal));
                    if (entry is not null)
                        return entry.AnimationId;
                }

                return snap.Nodes[0].AnimationId;
            }

            return null;
        }
    }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!IncludeGraph && !IncludeTransform && !IncludeExpression &&
            !IncludeHiddenMeshParts && !IncludePhysicsSettings)
        {
            errors.Add("CharacterPosePrefabPayload must include at least one character setting.");
        }

        if (IncludeGraph &&
            string.IsNullOrWhiteSpace(AnimationId) &&
            (GraphSnapshot is null || GraphSnapshot.Nodes.Count == 0))
        {
            errors.Add("CharacterPosePrefabPayload with include_graph=true requires animation_id or a non-empty graph_snapshot.");
        }

        if (IncludeTransform && Transform is SceneTransform tr && (!float.IsFinite(tr.Scale) || tr.Scale <= 0f))
            errors.Add("CharacterPosePrefabPayload transform.scale must be > 0.");

        if (IncludeExpression && ExpressionSettings is not null)
            errors.AddRange(ExpressionSettings.Validate("prefab_character"));

        if (WeightKg is float w && (!float.IsFinite(w) || w < 5f || w > 2000f))
            errors.Add("CharacterPosePrefabPayload weight_kg must be in [5, 2000].");

        return errors;
    }
}

/// <summary>
/// Portable JSON document (<c>.mrprefab.json</c>) representing a reusable Scene Layout, Shot Preset,
/// or Character Pose Preset in the Asset Browser.
/// </summary>
public sealed record ScenePrefabDocument
{
    public const int CurrentSchemaVersion = 1;
    public const string FileExtension = ".mrprefab.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) }
    };

    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    [JsonPropertyName("prefab_id")]
    public required string PrefabId { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("kind")]
    public ScenePrefabKind Kind { get; init; } = ScenePrefabKind.SceneLayout;

    [JsonPropertyName("category")]
    public string? Category { get; init; }

    [JsonPropertyName("tags")]
    public IReadOnlyList<string> Tags { get; init; } = [];

    [JsonPropertyName("created_utc")]
    public DateTime CreatedUtc { get; init; } = DateTime.UtcNow;

    [JsonPropertyName("scene_layout")]
    public SceneLayoutPrefabPayload? SceneLayout { get; init; }

    [JsonPropertyName("shot_preset")]
    public ShotPresetPrefabPayload? ShotPreset { get; init; }

    [JsonPropertyName("character_pose")]
    public CharacterPosePrefabPayload? CharacterPose { get; init; }

    [JsonIgnore]
    public bool IsBuiltIn { get; init; }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (SchemaVersion < 1 || SchemaVersion > CurrentSchemaVersion)
            errors.Add($"Unsupported prefab schema_version '{SchemaVersion}'.");
        if (string.IsNullOrWhiteSpace(PrefabId))
            errors.Add("ScenePrefabDocument prefab_id must not be empty.");
        if (string.IsNullOrWhiteSpace(Name))
            errors.Add($"ScenePrefabDocument '{PrefabId}' name must not be empty.");

        switch (Kind)
        {
            case ScenePrefabKind.SceneLayout:
                if (SceneLayout is null)
                    errors.Add($"SceneLayout prefab '{PrefabId}' is missing scene_layout payload.");
                else
                    errors.AddRange(SceneLayout.Validate());
                break;

            case ScenePrefabKind.ShotPreset:
                if (ShotPreset is null)
                    errors.Add($"ShotPreset prefab '{PrefabId}' is missing shot_preset payload.");
                else
                    errors.AddRange(ShotPreset.Validate());
                break;

            case ScenePrefabKind.CharacterPosePreset:
                if (CharacterPose is null)
                    errors.Add($"CharacterPosePreset prefab '{PrefabId}' is missing character_pose payload.");
                else
                    errors.AddRange(CharacterPose.Validate());
                break;

            default:
                errors.Add($"Unknown prefab kind '{Kind}'.");
                break;
        }

        return errors;
    }

    public string BuildContentsSummary()
    {
        var parts = new List<string>();
        switch (Kind)
        {
            case ScenePrefabKind.SceneLayout when SceneLayout is not null:
                if (SceneLayout.IncludeEnvironment && SceneLayout.EnvironmentTrack is not null)
                {
                    var look = LookbookPresetCatalog.Get(SceneLayout.EnvironmentTrack.DefaultPreset).DisplayName;
                    parts.Add(look);
                }

                if (SceneLayout.IncludeLights && SceneLayout.Lights.Count > 0)
                    parts.Add(SceneLayout.Lights.Count == 1 ? "1 Light" : $"{SceneLayout.Lights.Count} Lights");
                if (SceneLayout.IncludeCamera && SceneLayout.CameraShots.Count > 0)
                    parts.Add(SceneLayout.CameraShots.Count == 1 ? "1 Shot" : $"{SceneLayout.CameraShots.Count} Shots");
                if (SceneLayout.IncludeProps && SceneLayout.Props.Count > 0)
                    parts.Add(SceneLayout.Props.Count == 1 ? "1 Prop" : $"{SceneLayout.Props.Count} Props");
                if (SceneLayout.IncludeSceneries && SceneLayout.Sceneries.Count > 0)
                    parts.Add(SceneLayout.Sceneries.Count == 1 ? "1 Scenery" : $"{SceneLayout.Sceneries.Count} Sceneries");
                if (SceneLayout.IncludeEnvironmentShaders && SceneLayout.EnvironmentShaders.Count > 0)
                    parts.Add(SceneLayout.EnvironmentShaders.Count == 1 ? "1 Shader" : $"{SceneLayout.EnvironmentShaders.Count} Shaders");
                break;

            case ScenePrefabKind.ShotPreset when ShotPreset is not null:
                parts.Add(CameraShot.GetPresetDisplayName(ShotPreset.Shot.Preset));
                parts.Add($"{ShotPreset.Shot.DurationSeconds:0.0}s");
                if (ShotPreset.Shot.FovDegreesOverride is float fov)
                    parts.Add($"{fov:0}° FOV");
                if (ShotPreset.Shot.DepthOfFieldEnabled)
                    parts.Add("DOF");
                if (ShotPreset.IncludeEnvironmentCue && ShotPreset.EnvironmentCue is not null)
                    parts.Add(LookbookPresetCatalog.Get(ShotPreset.EnvironmentCue.Preset).DisplayName);
                if (ShotPreset.IncludeLights && ShotPreset.Lights.Count > 0)
                    parts.Add(ShotPreset.Lights.Count == 1 ? "1 Light" : $"{ShotPreset.Lights.Count} Lights");
                break;

            case ScenePrefabKind.CharacterPosePreset when CharacterPose is not null:
                if (CharacterPose.IncludeGraph && CharacterPose.PrimaryAnimationId is string animId)
                {
                    var shortName = animId.Contains(':') ? animId[(animId.LastIndexOf(':') + 1)..] : animId;
                    var nodeCount = CharacterPose.GraphSnapshot?.Nodes.Count ?? 1;
                    parts.Add(nodeCount > 1 ? $"{shortName} (+{nodeCount - 1})" : shortName);
                }

                if (CharacterPose.IncludeExpression && CharacterPose.ExpressionSettings is not null)
                {
                    var expr = CharacterPose.ExpressionSettings;
                    parts.Add(CharacterExpressionCue.FormatPresetName(expr.DefaultExpression));
                    if (expr.DefaultLookAtMode != EyeLookAtTargetKind.None)
                        parts.Add($"Look: {CharacterExpressionCue.FormatLookAtKind(expr.DefaultLookAtMode)}");
                }

                if (CharacterPose.IncludeTransform)
                    parts.Add("Transform");
                if (CharacterPose.IncludeHiddenMeshParts && CharacterPose.HiddenMeshParts.Count > 0)
                    parts.Add($"{CharacterPose.HiddenMeshParts.Count} Hidden Parts");
                if (CharacterPose.IncludePhysicsSettings)
                    parts.Add("Physics");
                break;
        }

        return parts.Count > 0 ? string.Join(" · ", parts) : Kind.ToString();
    }

    public static bool IsPrefabFilePath(string? filePath) =>
        !string.IsNullOrWhiteSpace(filePath) &&
        filePath.EndsWith(FileExtension, StringComparison.OrdinalIgnoreCase);

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static ScenePrefabDocument FromJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        var doc = JsonSerializer.Deserialize<ScenePrefabDocument>(json, JsonOptions)
            ?? throw new InvalidDataException("ScenePrefabDocument JSON deserialized to null.");

        var errors = doc.Validate();
        if (errors.Count > 0)
            throw new InvalidDataException($"Invalid scene prefab: {string.Join("; ", errors)}");

        return doc;
    }

    public void SaveToFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        File.WriteAllText(filePath, ToJson());
    }

    public static ScenePrefabDocument LoadFromFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!File.Exists(filePath))
            throw new FileNotFoundException($"Scene prefab file not found: '{filePath}'.", filePath);

        return FromJson(File.ReadAllText(filePath));
    }
}
