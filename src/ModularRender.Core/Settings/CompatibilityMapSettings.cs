using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModularRender.Core.Settings;

/// <summary>
/// Active view layout of the Compatibility Map dock panel.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CompatibilityMapViewMode
{
    Split = 0,
    Graph = 1,
    List = 2
}

/// <summary>
/// Persisted user layout and view preferences for the Compatibility Map dock panel
/// (<c>compatibility_map_settings.json</c>).
/// </summary>
public sealed record CompatibilityMapSettings
{
    public const int CurrentSchemaVersion = 1;
    public const int DefaultSplitOffset = 215;
    public const float DefaultPanX = 14f;
    public const float DefaultPanY = 18f;
    public const float DefaultZoomCompact = 0.88f;
    public const float DefaultZoomExpanded = 0.72f;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public CompatibilityMapViewMode ViewMode { get; init; } = CompatibilityMapViewMode.Split;
    public bool GroupsExpanded { get; init; } = false;

    /// <summary>
    /// When <see langword="true"/>, the visual compatibility graph automatically fits its content
    /// into the visible canvas (matching the <c>Fit</c> action). Set to <see langword="false"/>
    /// when the user manually pans or zooms the graph.
    /// </summary>
    public bool FitToView { get; init; } = true;

    /// <summary>
    /// Remembered <c>VSplitContainer</c> split offset allocating space between the Graph and List panes
    /// when <see cref="ViewMode"/> is <see cref="CompatibilityMapViewMode.Split"/>.
    /// </summary>
    public int SplitOffset { get; init; } = DefaultSplitOffset;

    public float GraphPanX { get; init; } = DefaultPanX;
    public float GraphPanY { get; init; } = DefaultPanY;
    public float GraphZoom { get; init; } = DefaultZoomCompact;

    public static CompatibilityMapSettings Defaults => new();

    public CompatibilityMapSettings Normalize()
    {
        var mode = Enum.IsDefined(ViewMode) ? ViewMode : CompatibilityMapViewMode.Split;
        var splitOffset = Math.Clamp(SplitOffset, -2000, 2000);
        var panX = float.IsFinite(GraphPanX) ? Math.Clamp(GraphPanX, -10000f, 10000f) : DefaultPanX;
        var panY = float.IsFinite(GraphPanY) ? Math.Clamp(GraphPanY, -10000f, 10000f) : DefaultPanY;
        var zoom = float.IsFinite(GraphZoom)
            ? Math.Clamp(GraphZoom, 0.35f, 1.8f)
            : (GroupsExpanded ? DefaultZoomExpanded : DefaultZoomCompact);

        return this with
        {
            SchemaVersion = CurrentSchemaVersion,
            ViewMode = mode,
            SplitOffset = splitOffset,
            GraphPanX = panX,
            GraphPanY = panY,
            GraphZoom = zoom
        };
    }
}

/// <summary>
/// Persists <see cref="CompatibilityMapSettings"/> to JSON in the standalone config directory.
/// </summary>
public sealed class CompatibilityMapSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _settingsFilePath;

    public CompatibilityMapSettingsStore(string settingsFilePath)
    {
        if (string.IsNullOrWhiteSpace(settingsFilePath))
            throw new ArgumentException("Compatibility map settings path is required.", nameof(settingsFilePath));

        _settingsFilePath = settingsFilePath;
        Current = CompatibilityMapSettings.Defaults;
    }

    public string SettingsFilePath => _settingsFilePath;
    public CompatibilityMapSettings Current { get; private set; }

    public CompatibilityMapSettings Load()
    {
        if (!File.Exists(_settingsFilePath))
        {
            Current = CompatibilityMapSettings.Defaults;
            return Current;
        }

        try
        {
            var json = File.ReadAllText(_settingsFilePath);
            var deserialized = JsonSerializer.Deserialize<CompatibilityMapSettings>(json, JsonOptions);
            Current = (deserialized ?? CompatibilityMapSettings.Defaults).Normalize();
        }
        catch (Exception)
        {
            Current = CompatibilityMapSettings.Defaults;
        }

        return Current;
    }

    public CompatibilityMapSettings Save(CompatibilityMapSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Current = settings.Normalize();

        try
        {
            var dir = Path.GetDirectoryName(_settingsFilePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            ModularRender.Core.Packaging.AtomicFileWriter.WriteAllText(_settingsFilePath, JsonSerializer.Serialize(Current, JsonOptions));
        }
        catch (Exception)
        {
            // Never fail UI interactions if config disk write fails.
        }

        return Current;
    }
}
