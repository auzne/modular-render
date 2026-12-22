using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using ModularRender.Core.Commands;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Plugins;

/// <summary>
/// Advisory risk classification for declared plugin capabilities shown during opt-in trust review.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PluginCapabilityRisk
{
    Low = 0,
    Medium = 1,
    High = 2
}

/// <summary>
/// Well-known capability identifiers declared in <c>plugin.json</c>.
/// </summary>
public static class PluginCapabilityIds
{
    public const string UiDock = "ui.dock";
    public const string UiWindow = "ui.window";
    public const string InspectorProperties = "inspector.properties";
    public const string ActionsCommandPalette = "actions.command_palette";
    public const string SceneRead = "scene.read";
    public const string SceneWrite = "scene.write";
    public const string Filesystem = "filesystem";
    public const string Network = "network";
    public const string Process = "process";

    public static readonly IReadOnlyList<PluginCapabilityDescriptor> All =
    [
        new(UiDock, PluginCapabilityRisk.Low),
        new(UiWindow, PluginCapabilityRisk.Low),
        new(InspectorProperties, PluginCapabilityRisk.Low),
        new(ActionsCommandPalette, PluginCapabilityRisk.Low),
        new(SceneRead, PluginCapabilityRisk.Low),
        new(SceneWrite, PluginCapabilityRisk.Medium),
        new(Filesystem, PluginCapabilityRisk.High),
        new(Network, PluginCapabilityRisk.High),
        new(Process, PluginCapabilityRisk.High)
    ];

    private static readonly Dictionary<string, PluginCapabilityDescriptor> ById =
        All.ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);

    public static bool IsKnown(string? capabilityId) =>
        !string.IsNullOrWhiteSpace(capabilityId) && ById.ContainsKey(capabilityId.Trim());

    public static PluginCapabilityRisk GetRisk(string? capabilityId)
    {
        if (string.IsNullOrWhiteSpace(capabilityId))
            return PluginCapabilityRisk.Medium;

        return ById.TryGetValue(capabilityId.Trim(), out var desc)
            ? desc.Risk
            : PluginCapabilityRisk.High;
    }
}

public sealed record PluginCapabilityDescriptor(
    string Id,
    PluginCapabilityRisk Risk);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PluginPanelKind
{
    DockPanel = 0,
    FloatingWindow = 1
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PluginDockZonePreference
{
    Left = 0,
    Right = 1,
    Bottom = 2
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PluginWidgetKind
{
    Heading = 0,
    Label = 1,
    Separator = 2,
    TextInput = 3,
    MultilineText = 4,
    Number = 5,
    Slider = 6,
    Checkbox = 7,
    Dropdown = 8,
    Color = 9,
    Button = 10,
    StatusBadge = 11,
    LogView = 12
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PluginInspectorTargetKind
{
    Project = 0,
    Character = 1,
    Prop = 2,
    Scenery = 3,
    Light = 4,
    Camera = 5,
    Environment = 6,
    Audio = 7,
    Marker = 8
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PluginPropertyType
{
    String = 0,
    Float = 1,
    Int = 2,
    Bool = 3,
    Color = 4,
    Enum = 5
}

/// <summary>
/// Built-in declarative operation kind supported by manifest-only (no-DLL) plugins.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PluginDeclarativeOperationKind
{
    None = 0,
    Notify = 1,
    OpenPanel = 2,
    AddMarker = 3,
    SetProperty = 4,
    ResetPluginProperties = 5
}

/// <summary>
/// Declarative UI widget descriptor rendered natively by the host using the active workspace theme.
/// </summary>
public sealed record PluginWidgetDefinition
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("kind")]
    public PluginWidgetKind Kind { get; init; } = PluginWidgetKind.Label;

    [JsonPropertyName("label")]
    public string Label { get; init; } = string.Empty;

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("value")]
    public string? Value { get; init; }

    [JsonPropertyName("min")]
    public float Min { get; init; } = 0f;

    [JsonPropertyName("max")]
    public float Max { get; init; } = 100f;

    [JsonPropertyName("step")]
    public float Step { get; init; } = 1f;

    [JsonPropertyName("options")]
    public IReadOnlyList<string> Options { get; init; } = [];

    [JsonPropertyName("action_id")]
    public string? ActionId { get; init; }

    [JsonPropertyName("read_only")]
    public bool ReadOnly { get; init; }

    /// <summary>
    /// Optional visual tone for badges or labels (<c>neutral</c>, <c>accent</c>, <c>success</c>, <c>warning</c>, <c>danger</c>).
    /// </summary>
    [JsonPropertyName("tone")]
    public string? Tone { get; init; }
}

/// <summary>
/// Definition of a custom workspace dock panel or floating tool window contributed by a plugin.
/// </summary>
public sealed record PluginPanelDefinition
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("title")]
    public required string Title { get; init; }

    [JsonPropertyName("short_tab_label")]
    public string? ShortTabLabel { get; init; }

    [JsonPropertyName("kind")]
    public PluginPanelKind Kind { get; init; } = PluginPanelKind.DockPanel;

    [JsonPropertyName("default_zone")]
    public PluginDockZonePreference DefaultZone { get; init; } = PluginDockZonePreference.Right;

    [JsonPropertyName("default_width")]
    public float DefaultWidth { get; init; } = 360f;

    [JsonPropertyName("default_height")]
    public float DefaultHeight { get; init; } = 420f;

    [JsonPropertyName("widgets")]
    public IReadOnlyList<PluginWidgetDefinition> Widgets { get; init; } = [];
}

/// <summary>
/// Live UI view model returned by a plugin for declarative panel rendering.
/// </summary>
public sealed class PluginPanelViewModel
{
    public PluginPanelViewModel(
        string panelId,
        string title,
        IReadOnlyList<PluginWidgetDefinition> widgets,
        string? statusText = null,
        IReadOnlyList<string>? logLines = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(panelId);
        PanelId = panelId;
        Title = string.IsNullOrWhiteSpace(title) ? panelId : title;
        Widgets = widgets ?? [];
        StatusText = statusText;
        LogLines = logLines ?? [];
    }

    public string PanelId { get; }
    public string Title { get; }
    public IReadOnlyList<PluginWidgetDefinition> Widgets { get; }
    public string? StatusText { get; }
    public IReadOnlyList<string> LogLines { get; }
}

/// <summary>
/// Definition of a custom inspector property contributed by a plugin.
/// Values persist inside <c>.mrender</c> <c>project.json</c> under <c>plugin_properties</c>.
/// </summary>
public sealed record PluginInspectorPropertyDefinition
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("label")]
    public required string Label { get; init; }

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("category")]
    public string? Category { get; init; }

    [JsonPropertyName("targets")]
    public IReadOnlyList<PluginInspectorTargetKind> Targets { get; init; } = [PluginInspectorTargetKind.Project];

    [JsonPropertyName("type")]
    public PluginPropertyType Type { get; init; } = PluginPropertyType.String;

    [JsonPropertyName("default_value")]
    public string DefaultValue { get; init; } = string.Empty;

    [JsonPropertyName("min")]
    public float Min { get; init; } = -10000f;

    [JsonPropertyName("max")]
    public float Max { get; init; } = 10000f;

    [JsonPropertyName("step")]
    public float Step { get; init; } = 0.1f;

    [JsonPropertyName("enum_options")]
    public IReadOnlyList<string> EnumOptions { get; init; } = [];

    [JsonPropertyName("read_only")]
    public bool ReadOnly { get; init; }
}

/// <summary>
/// Definition of an executable command/action contributed by a plugin (surfaced in Command Palette and panel buttons).
/// </summary>
public sealed record PluginActionDefinition
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("title")]
    public required string Title { get; init; }

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("category")]
    public string? Category { get; init; }

    [JsonPropertyName("keywords")]
    public string? Keywords { get; init; }

    [JsonPropertyName("requires_project")]
    public bool RequiresProject { get; init; }

    [JsonPropertyName("operation")]
    public PluginDeclarativeOperationKind Operation { get; init; } = PluginDeclarativeOperationKind.None;

    [JsonPropertyName("parameters")]
    public Dictionary<string, string>? Parameters { get; init; }
}

/// <summary>
/// Manifest schema stored in <c>plugin.json</c> at the root of each plugin directory or <c>.mrplugin</c> archive.
/// </summary>
public sealed record PluginManifest
{
    public const int CurrentSchemaVersion = 1;

    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("version")]
    public string Version { get; init; } = "1.0.0";

    [JsonPropertyName("author")]
    public string Author { get; init; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; init; } = string.Empty;

    [JsonPropertyName("homepage")]
    public string? Homepage { get; init; }

    [JsonPropertyName("min_app_version")]
    public string? MinAppVersion { get; init; }

    /// <summary>
    /// Optional relative path to a compiled .NET plugin assembly (e.g. <c>MyPlugin.dll</c>).
    /// When omitted, the plugin runs as a declarative manifest-only plugin.
    /// </summary>
    [JsonPropertyName("entry_assembly")]
    public string? EntryAssembly { get; init; }

    /// <summary>
    /// Optional full type name implementing <see cref="IModularRenderPlugin"/> inside <see cref="EntryAssembly"/>.
    /// When omitted for an assembly plugin, the first public non-abstract <see cref="IModularRenderPlugin"/> type is selected.
    /// </summary>
    [JsonPropertyName("entry_type")]
    public string? EntryType { get; init; }

    [JsonPropertyName("capabilities")]
    public IReadOnlyList<string> Capabilities { get; init; } = [];

    [JsonPropertyName("actions")]
    public IReadOnlyList<PluginActionDefinition> Actions { get; init; } = [];

    [JsonPropertyName("panels")]
    public IReadOnlyList<PluginPanelDefinition> Panels { get; init; } = [];

    [JsonPropertyName("inspector_properties")]
    public IReadOnlyList<PluginInspectorPropertyDefinition> InspectorProperties { get; init; } = [];

    [JsonPropertyName("tags")]
    public IReadOnlyList<string> Tags { get; init; } = [];

    [JsonIgnore]
    public bool IsAssemblyPlugin => !string.IsNullOrWhiteSpace(EntryAssembly);
}

/// <summary>
/// Identifies the scene target an inspector property belongs to.
/// </summary>
public readonly record struct PluginPropertyTarget(
    PluginInspectorTargetKind TargetKind,
    string TargetId)
{
    public static PluginPropertyTarget Project { get; } = new(PluginInspectorTargetKind.Project, "__project__");
}

/// <summary>
/// Serializable inspector property value persisted inside <see cref="SceneProjectSnapshot.PluginProperties"/>.
/// </summary>
public sealed record PluginPropertyValueEntry
{
    [JsonPropertyName("plugin_id")]
    public required string PluginId { get; init; }

    [JsonPropertyName("target_kind")]
    public PluginInspectorTargetKind TargetKind { get; init; } = PluginInspectorTargetKind.Project;

    [JsonPropertyName("target_id")]
    public required string TargetId { get; init; }

    [JsonPropertyName("property_id")]
    public required string PropertyId { get; init; }

    [JsonPropertyName("value")]
    public string Value { get; init; } = string.Empty;
}

/// <summary>
/// Result returned when invoking a plugin action.
/// </summary>
public sealed record PluginActionResult(
    bool Succeeded,
    string? Message = null,
    bool RequestWorkspaceRefresh = false)
{
    public static PluginActionResult Ok(string? message = null, bool requestRefresh = false) =>
        new(true, message, requestRefresh);

    public static PluginActionResult Fail(string message) =>
        new(false, message, false);
}

/// <summary>
/// Execution context passed to plugin actions and inspector property callbacks.
/// </summary>
public sealed class PluginActionContext
{
    public required string PluginId { get; init; }
    public SceneProject? Project { get; init; }
    public CommandHistory? CommandHistory { get; init; }
    public PluginPropertyTarget SelectedTarget { get; init; } = PluginPropertyTarget.Project;
    public float PlayheadTimeSeconds { get; init; }
    public IReadOnlyDictionary<string, string> WidgetValues { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);
    public Action<string, bool>? Notify { get; init; }
    public Action<string>? OpenPanel { get; init; }
    public Action<string>? RefreshPanel { get; init; }
    public Action? RequestWorkspaceRefresh { get; init; }

    public string? GetPluginProperty(PluginPropertyTarget target, string propertyId) =>
        Project?.GetPluginProperty(PluginId, target.TargetKind, target.TargetId, propertyId);

    public bool SetPluginProperty(PluginPropertyTarget target, string propertyId, string value)
    {
        if (Project is null)
            return false;

        if (CommandHistory is not null)
        {
            CommandHistory.Execute(new SetPluginPropertyCommand(
                Project,
                PluginId,
                target.TargetKind,
                target.TargetId,
                propertyId,
                value));
        }
        else
        {
            Project.SetPluginProperty(PluginId, target.TargetKind, target.TargetId, propertyId, value);
        }

        RequestWorkspaceRefresh?.Invoke();
        return true;
    }
}

/// <summary>
/// Context passed when building or handling input on a plugin's declarative UI panel.
/// </summary>
public sealed class PluginPanelContext
{
    public required string PluginId { get; init; }
    public required string PanelId { get; init; }
    public SceneProject? Project { get; init; }
    public CommandHistory? CommandHistory { get; init; }
    public PluginPropertyTarget SelectedTarget { get; init; } = PluginPropertyTarget.Project;
    public float PlayheadTimeSeconds { get; init; }
    public IReadOnlyDictionary<string, string> WidgetValues { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);
    public Action<string, bool>? Notify { get; init; }
    public Action<string>? OpenPanel { get; init; }
    public Action<string>? RefreshPanel { get; init; }
    public Action? RequestWorkspaceRefresh { get; init; }
}
