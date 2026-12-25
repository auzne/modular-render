using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModularRender.Core.Plugins;

/// <summary>
/// Result of parsing and validating a <c>plugin.json</c> manifest.
/// </summary>
public sealed record PluginManifestParseResult(
    PluginManifest? Manifest,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings)
{
    public bool IsValid => Manifest is not null && Errors.Count == 0;
}

/// <summary>
/// Result of installing a plugin from a <c>.mrplugin</c> ZIP archive or directory.
/// Installed plugins are always untrusted and disabled by default.
/// </summary>
public sealed record PluginInstallResult(
    DiscoveredPlugin? Plugin,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings)
{
    public bool Succeeded => Plugin is not null && Errors.Count == 0;
}

/// <summary>
/// Discovers, validates, installs, and uninstalls user-created plugins inside <see cref="PluginsDirectory"/>.
/// </summary>
public sealed class PluginCatalogManager
{
    public const string ManifestFileName = "plugin.json";
    public const string PluginArchiveExtension = ".mrplugin";
    public const int MaxPluginIdLength = 64;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) }
    };

    private readonly PluginTrustStore _trustStore;

    public PluginCatalogManager(string pluginsDirectory, PluginTrustStore trustStore)
    {
        if (string.IsNullOrWhiteSpace(pluginsDirectory))
            throw new ArgumentException("Plugins directory is required.", nameof(pluginsDirectory));

        PluginsDirectory = pluginsDirectory;
        _trustStore = trustStore ?? throw new ArgumentNullException(nameof(trustStore));
    }

    public string PluginsDirectory { get; }
    public PluginTrustStore TrustStore => _trustStore;

    public static bool IsValidPluginId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return false;

        var trimmed = id.Trim();
        if (trimmed.Length == 0 || trimmed.Length > MaxPluginIdLength)
            return false;

        foreach (var ch in trimmed)
        {
            var isLowerAscii = ch is >= 'a' and <= 'z';
            var isDigit = ch is >= '0' and <= '9';
            var isSep = ch is '-' or '_' or '.';
            if (!isLowerAscii && !isDigit && !isSep)
                return false;
        }

        if (trimmed.Contains("..", StringComparison.Ordinal))
            return false;

        return trimmed[0] is not ('-' or '_' or '.') &&
               trimmed[^1] is not ('-' or '_' or '.');
    }

    public static string SanitizePluginId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        var lowered = raw.Trim().ToLowerInvariant();
        var sb = new StringBuilder(Math.Min(lowered.Length, MaxPluginIdLength));
        var lastWasSep = false;

        foreach (var ch in lowered)
        {
            if (sb.Length >= MaxPluginIdLength)
                break;

            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
            {
                sb.Append(ch);
                lastWasSep = false;
            }
            else if (ch is '-' or '_' or '.' or ' ')
            {
                var sep = ch == '_' ? '_' : ch == '.' ? '.' : '-';
                if (sb.Length > 0 && !lastWasSep)
                {
                    sb.Append(sep);
                    lastWasSep = true;
                }
            }
        }

        return sb.ToString().Trim('-', '_', '.');
    }

    /// <summary>
    /// Parses and validates a <c>plugin.json</c> document.
    /// </summary>
    public static PluginManifestParseResult ParseManifest(string json, string? pluginDirectory = null)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        if (string.IsNullOrWhiteSpace(json))
        {
            errors.Add("plugin.json is empty.");
            return new PluginManifestParseResult(null, errors, warnings);
        }

        PluginManifest? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<PluginManifest>(json, JsonOptions);
        }
        catch (Exception ex)
        {
            errors.Add($"Invalid JSON in plugin.json: {ex.Message}");
            return new PluginManifestParseResult(null, errors, warnings);
        }

        if (parsed is null)
        {
            errors.Add("plugin.json deserialized to null.");
            return new PluginManifestParseResult(null, errors, warnings);
        }

        if (parsed.SchemaVersion != PluginManifest.CurrentSchemaVersion)
            warnings.Add($"Unsupported schema_version '{parsed.SchemaVersion}'; expected {PluginManifest.CurrentSchemaVersion}.");

        var normalizedId = parsed.Id?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!IsValidPluginId(normalizedId))
            errors.Add($"Invalid plugin id '{parsed.Id}'. Use lowercase letters, digits, '-', '_', or '.' (no '..').");

        if (string.IsNullOrWhiteSpace(parsed.Name))
            errors.Add("Plugin manifest requires a non-empty 'name'.");

        if (string.IsNullOrWhiteSpace(parsed.Version))
            errors.Add("Plugin manifest requires a non-empty 'version'.");

        var normalizedCapabilities = new List<string>();
        foreach (var cap in parsed.Capabilities ?? [])
        {
            if (string.IsNullOrWhiteSpace(cap))
                continue;

            var trimmed = cap.Trim().ToLowerInvariant();
            if (!normalizedCapabilities.Contains(trimmed, StringComparer.Ordinal))
                normalizedCapabilities.Add(trimmed);

            if (!PluginCapabilityIds.IsKnown(trimmed))
                warnings.Add($"Unrecognized capability '{trimmed}' will be treated as high-risk during trust review.");
        }

        if (!string.IsNullOrWhiteSpace(parsed.EntryAssembly))
        {
            var relAssembly = parsed.EntryAssembly.Trim();
            if (Path.IsPathRooted(relAssembly) ||
                relAssembly.Contains("..", StringComparison.Ordinal) ||
                !relAssembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                errors.Add($"Invalid entry_assembly '{relAssembly}': must be a relative path to a .dll inside the plugin folder.");
            }
            else if (!string.IsNullOrWhiteSpace(pluginDirectory))
            {
                var fullRoot = Path.GetFullPath(pluginDirectory);
                var fullAssembly = Path.GetFullPath(Path.Combine(fullRoot, relAssembly));
                if (!IsSubPathOf(fullRoot, fullAssembly))
                    errors.Add($"entry_assembly '{relAssembly}' resolves outside the plugin directory.");
                else if (!File.Exists(fullAssembly))
                    errors.Add($"entry_assembly '{relAssembly}' was not found in the plugin directory.");
            }
        }

        var actionIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var action in parsed.Actions ?? [])
        {
            if (string.IsNullOrWhiteSpace(action.Id) || string.IsNullOrWhiteSpace(action.Title))
                errors.Add("Each declared action must specify non-empty 'id' and 'title'.");
            else if (!actionIds.Add(action.Id))
                errors.Add($"Duplicate action id '{action.Id}'.");
        }

        var panelIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var panel in parsed.Panels ?? [])
        {
            if (string.IsNullOrWhiteSpace(panel.Id) || string.IsNullOrWhiteSpace(panel.Title))
                errors.Add("Each declared panel must specify non-empty 'id' and 'title'.");
            else if (!panelIds.Add(panel.Id))
                errors.Add($"Duplicate panel id '{panel.Id}'.");
        }

        var propIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var prop in parsed.InspectorProperties ?? [])
        {
            if (string.IsNullOrWhiteSpace(prop.Id) || string.IsNullOrWhiteSpace(prop.Label))
                errors.Add("Each declared inspector property must specify non-empty 'id' and 'label'.");
            else if (!propIds.Add(prop.Id))
                errors.Add($"Duplicate inspector property id '{prop.Id}'.");
        }

        if (errors.Count > 0)
            return new PluginManifestParseResult(null, errors, warnings);

        var normalized = parsed with
        {
            Id = normalizedId,
            Name = parsed.Name.Trim(),
            Version = parsed.Version.Trim(),
            Author = parsed.Author?.Trim() ?? string.Empty,
            Description = parsed.Description?.Trim() ?? string.Empty,
            Capabilities = normalizedCapabilities
        };

        return new PluginManifestParseResult(normalized, errors, warnings);
    }

    /// <summary>
    /// Scans <see cref="PluginsDirectory"/> for all plugin subdirectories and evaluates their trust state.
    /// </summary>
    public IReadOnlyList<DiscoveredPlugin> DiscoverPlugins()
    {
        if (!Directory.Exists(PluginsDirectory))
            return [];

        var results = new List<DiscoveredPlugin>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var dir in Directory.GetDirectories(PluginsDirectory).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var discovered = InspectPluginDirectory(dir);
            if (discovered is null)
                continue;

            if (!seenIds.Add(discovered.PluginId))
            {
                var dupErrors = discovered.ValidationErrors
                    .Append($"Duplicate plugin id '{discovered.PluginId}' found in '{dir}'.")
                    .ToArray();
                discovered = discovered with
                {
                    TrustState = PluginTrustState.InvalidManifest,
                    ValidationErrors = dupErrors
                };
            }

            results.Add(discovered);
        }

        return results.OrderBy(p => p.Manifest?.Name ?? p.PluginId, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public DiscoveredPlugin? InspectPluginDirectory(string pluginDirectory)
    {
        if (string.IsNullOrWhiteSpace(pluginDirectory) || !Directory.Exists(pluginDirectory))
            return null;

        var manifestPath = Path.Combine(pluginDirectory, ManifestFileName);
        if (!File.Exists(manifestPath))
            return null;

        var fingerprint = PluginTrustStore.ComputeDirectoryFingerprint(pluginDirectory);
        string json;
        try
        {
            json = File.ReadAllText(manifestPath);
        }
        catch (Exception ex)
        {
            var fallbackId = SanitizePluginId(Path.GetFileName(pluginDirectory));
            return new DiscoveredPlugin(
                string.IsNullOrEmpty(fallbackId) ? Path.GetFileName(pluginDirectory) : fallbackId,
                pluginDirectory,
                manifestPath,
                null,
                fingerprint,
                PluginTrustState.InvalidManifest,
                null,
                [$"Failed to read plugin.json: {ex.Message}"],
                []);
        }

        var parse = ParseManifest(json, pluginDirectory);
        var pluginId = parse.Manifest?.Id ?? SanitizePluginId(Path.GetFileName(pluginDirectory));
        if (string.IsNullOrEmpty(pluginId))
            pluginId = Path.GetFileName(pluginDirectory);

        var trustRecord = _trustStore.TryGetRecord(pluginId);
        var trustState = _trustStore.EvaluateTrustState(pluginId, fingerprint, parse.IsValid);

        return new DiscoveredPlugin(
            pluginId,
            pluginDirectory,
            manifestPath,
            parse.Manifest,
            fingerprint,
            trustState,
            trustRecord,
            parse.Errors,
            parse.Warnings);
    }

    /// <summary>
    /// Installs a plugin from a <c>.mrplugin</c> / <c>.zip</c> archive or directory into <see cref="PluginsDirectory"/>.
    /// Newly installed (or updated) plugins are always untrusted/disabled until reviewed.
    /// </summary>
    public PluginInstallResult InstallFromPath(string sourcePath, bool overwriteExisting = true)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            return new PluginInstallResult(null, ["Source path is required."], []);

        if (Directory.Exists(sourcePath))
            return InstallFromDirectory(sourcePath, overwriteExisting);

        if (File.Exists(sourcePath))
            return InstallFromArchive(sourcePath, overwriteExisting);

        return new PluginInstallResult(null, [$"Path not found: '{sourcePath}'."], []);
    }

    public PluginInstallResult InstallFromArchive(string archivePath, bool overwriteExisting = true)
    {
        if (!File.Exists(archivePath))
            return new PluginInstallResult(null, [$"Archive not found: '{archivePath}'."], []);

        var stagingDir = Path.Combine(Path.GetTempPath(), $"mr_plugin_stage_{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingDir);

        try
        {
            const int maxPluginEntries = 2048;
            const long maxPluginUncompressedBytes = 256L * 1024 * 1024;
            long totalExtractedBytes = 0;
            var entryCount = 0;
            var copyBuffer = new byte[65536];

            var stagingFull = Path.GetFullPath(stagingDir);
            using (var archive = ZipFile.OpenRead(archivePath))
            {
                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name) &&
                        (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')))
                    {
                        continue;
                    }

                    entryCount++;
                    if (entryCount > maxPluginEntries)
                        return new PluginInstallResult(null, [$"Archive exceeds maximum entry count ({maxPluginEntries})."], []);

                    var unixMode = (entry.ExternalAttributes >> 16) & 0xF000;
                    if (unixMode == 0xA000)
                        return new PluginInstallResult(null, [$"Archive contains disallowed symbolic link '{entry.FullName}'."], []);

                    var destination = Path.GetFullPath(Path.Combine(stagingFull, entry.FullName));
                    if (!IsSubPathOf(stagingFull, destination))
                        return new PluginInstallResult(null, [$"Archive contains unsafe path traversal entry '{entry.FullName}'."], []);

                    var parentDir = Path.GetDirectoryName(destination);
                    if (!string.IsNullOrEmpty(parentDir))
                        Directory.CreateDirectory(parentDir);

                    using var srcStream = entry.Open();
                    using var dstStream = File.Create(destination);
                    int bytesRead;
                    while ((bytesRead = srcStream.Read(copyBuffer, 0, copyBuffer.Length)) > 0)
                    {
                        totalExtractedBytes += bytesRead;
                        if (totalExtractedBytes > maxPluginUncompressedBytes)
                            return new PluginInstallResult(null, [$"Archive exceeds maximum uncompressed size ({maxPluginUncompressedBytes / (1024 * 1024)} MB)."], []);

                        dstStream.Write(copyBuffer, 0, bytesRead);
                    }
                }
            }

            // Support both root-level plugin.json and a single top-level wrapper folder.
            var pluginRoot = FindPluginRootInStaging(stagingDir);
            if (pluginRoot is null)
                return new PluginInstallResult(null, ["Archive does not contain a valid plugin.json at its root."], []);

            return InstallFromDirectory(pluginRoot, overwriteExisting);
        }
        catch (Exception ex)
        {
            return new PluginInstallResult(null, [$"Failed to extract plugin archive: {ex.Message}"], []);
        }
        finally
        {
            TryDeleteDirectory(stagingDir);
        }
    }

    public PluginInstallResult InstallFromDirectory(string sourceDirectory, bool overwriteExisting = true)
    {
        if (!Directory.Exists(sourceDirectory))
            return new PluginInstallResult(null, [$"Directory not found: '{sourceDirectory}'."], []);

        var manifestPath = Path.Combine(sourceDirectory, ManifestFileName);
        if (!File.Exists(manifestPath))
            return new PluginInstallResult(null, [$"No '{ManifestFileName}' found in '{sourceDirectory}'."], []);

        var parse = ParseManifest(File.ReadAllText(manifestPath), sourceDirectory);
        if (!parse.IsValid || parse.Manifest is null)
            return new PluginInstallResult(null, parse.Errors, parse.Warnings);

        Directory.CreateDirectory(PluginsDirectory);
        var destDir = Path.Combine(PluginsDirectory, parse.Manifest.Id);
        var srcFull = Path.GetFullPath(sourceDirectory);
        var dstFull = Path.GetFullPath(destDir);

        if (!string.Equals(srcFull, dstFull, StringComparison.OrdinalIgnoreCase))
        {
            if (Directory.Exists(destDir) && !overwriteExisting)
                return new PluginInstallResult(null, [$"Plugin '{parse.Manifest.Id}' is already installed."], parse.Warnings);

            var tempDestDir = Path.Combine(PluginsDirectory, $".{parse.Manifest.Id}.tmp_{Guid.NewGuid():N}");
            string? backupDir = null;
            try
            {
                CopyDirectory(sourceDirectory, tempDestDir);

                if (Directory.Exists(destDir))
                {
                    backupDir = Path.Combine(PluginsDirectory, $".{parse.Manifest.Id}.bak_{Guid.NewGuid():N}");
                    Directory.Move(destDir, backupDir);
                }

                Directory.Move(tempDestDir, destDir);
                if (backupDir is not null)
                    TryDeleteDirectory(backupDir);
            }
            catch (Exception ex)
            {
                TryDeleteDirectory(tempDestDir);
                if (backupDir is not null && Directory.Exists(backupDir) && !Directory.Exists(destDir))
                {
                    try { Directory.Move(backupDir, destDir); }
                    catch (Exception) { /* Best-effort rollback. */ }
                }

                return new PluginInstallResult(null, [$"Failed to install plugin '{parse.Manifest.Id}': {ex.Message}"], parse.Warnings);
            }
        }

        // Security invariant: never auto-trust on install; if a previous version was trusted, its hash
        // will now mismatch (FingerprintChanged) or remain Untrusted until explicitly reviewed.
        var discovered = InspectPluginDirectory(destDir);
        return new PluginInstallResult(discovered, [], parse.Warnings);
    }

    public bool UninstallPlugin(string pluginId)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
            return false;

        var normalized = pluginId.Trim().ToLowerInvariant();
        if (normalized.Contains('/') || normalized.Contains('\\') || normalized.Contains("..", StringComparison.Ordinal))
            return false;

        var pluginsRoot = Path.GetFullPath(PluginsDirectory);
        var dir = Path.GetFullPath(Path.Combine(pluginsRoot, normalized));
        if (!IsSubPathOf(pluginsRoot, dir))
            return false;

        _trustStore.RevokeTrust(normalized);

        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
            return true;
        }

        // Also scan in case folder name differed from plugin id.
        foreach (var plugin in DiscoverPlugins())
        {
            if (string.Equals(plugin.PluginId, normalized, StringComparison.Ordinal) &&
                Directory.Exists(plugin.DirectoryPath))
            {
                var candidateFull = Path.GetFullPath(plugin.DirectoryPath);
                if (IsSubPathOf(pluginsRoot, candidateFull))
                {
                    Directory.Delete(candidateFull, recursive: true);
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Creates a ready-to-review declarative sample plugin inside <see cref="PluginsDirectory"/> so users
    /// can test the opt-in trust workflow, custom dock panel, inspector properties, and Command Palette actions immediately.
    /// </summary>
    public PluginInstallResult CreateSamplePlugin(string pluginId = "sample-director-notes")
    {
        var sanitized = SanitizePluginId(pluginId);
        if (!IsValidPluginId(sanitized))
            sanitized = "sample-director-notes";

        Directory.CreateDirectory(PluginsDirectory);
        var destDir = Path.Combine(PluginsDirectory, sanitized);
        Directory.CreateDirectory(destDir);

        var sampleManifest = new PluginManifest
        {
            SchemaVersion = PluginManifest.CurrentSchemaVersion,
            Id = sanitized,
            Name = "Director Notes (Sample Plugin)",
            Version = "1.0.0",
            Author = "Modular Render Examples",
            Description = "Sample declarative plugin demonstrating a custom dock panel, per-object inspector notes, and Command Palette actions.",
            Capabilities =
            [
                PluginCapabilityIds.UiDock,
                PluginCapabilityIds.InspectorProperties,
                PluginCapabilityIds.ActionsCommandPalette,
                PluginCapabilityIds.SceneRead,
                PluginCapabilityIds.SceneWrite
            ],
            Actions =
            [
                new PluginActionDefinition
                {
                    Id = "add_director_note_marker",
                    Title = "Add Director Note Marker at Playhead",
                    Description = "Creates a timeline marker at the current playhead using the note text from the plugin panel.",
                    Category = "Director Notes",
                    Keywords = "plugin marker note director",
                    RequiresProject = true,
                    Operation = PluginDeclarativeOperationKind.AddMarker,
                    Parameters = new Dictionary<string, string>
                    {
                        ["label"] = "Note: {widget:note_text}",
                        ["notes"] = "Added by Director Notes sample plugin at {time}s"
                    }
                },
                new PluginActionDefinition
                {
                    Id = "open_notes_panel",
                    Title = "Open Director Notes Panel",
                    Description = "Opens the Director Notes dock panel.",
                    Category = "Director Notes",
                    Keywords = "plugin panel dock notes",
                    RequiresProject = false,
                    Operation = PluginDeclarativeOperationKind.OpenPanel,
                    Parameters = new Dictionary<string, string>
                    {
                        ["panel_id"] = "director_notes_dock"
                    }
                },
                new PluginActionDefinition
                {
                    Id = "reset_notes_properties",
                    Title = "Clear All Director Notes Properties",
                    Description = "Removes all custom properties saved by this plugin in the current project.",
                    Category = "Director Notes",
                    Keywords = "plugin reset clear notes",
                    RequiresProject = true,
                    Operation = PluginDeclarativeOperationKind.ResetPluginProperties
                }
            ],
            Panels =
            [
                new PluginPanelDefinition
                {
                    Id = "director_notes_dock",
                    Title = "Director Notes",
                    ShortTabLabel = "Notes",
                    Kind = PluginPanelKind.DockPanel,
                    DefaultZone = PluginDockZonePreference.Right,
                    DefaultWidth = 320f,
                    Widgets =
                    [
                        new PluginWidgetDefinition
                        {
                            Id = "heading",
                            Kind = PluginWidgetKind.Heading,
                            Label = "Quick Shot & Scene Notes"
                        },
                        new PluginWidgetDefinition
                        {
                            Id = "intro",
                            Kind = PluginWidgetKind.Label,
                            Label = "Type a note below and drop a timeline marker directly at the playhead."
                        },
                        new PluginWidgetDefinition
                        {
                            Id = "note_text",
                            Kind = PluginWidgetKind.TextInput,
                            Label = "Marker Note",
                            Value = "Check framing & lighting"
                        },
                        new PluginWidgetDefinition
                        {
                            Id = "drop_marker_btn",
                            Kind = PluginWidgetKind.Button,
                            Label = "Add Marker at Playhead",
                            ActionId = "add_director_note_marker"
                        },
                        new PluginWidgetDefinition
                        {
                            Id = "sep",
                            Kind = PluginWidgetKind.Separator
                        },
                        new PluginWidgetDefinition
                        {
                            Id = "activity_log",
                            Kind = PluginWidgetKind.LogView,
                            Label = "Plugin Log"
                        }
                    ]
                }
            ],
            InspectorProperties =
            [
                new PluginInspectorPropertyDefinition
                {
                    Id = "production_status",
                    Label = "Shot Status",
                    Description = "Production review state tracked by the Director Notes plugin.",
                    Category = "Director Notes",
                    Targets =
                    [
                        PluginInspectorTargetKind.Project,
                        PluginInspectorTargetKind.Character,
                        PluginInspectorTargetKind.Prop,
                        PluginInspectorTargetKind.Camera
                    ],
                    Type = PluginPropertyType.Enum,
                    DefaultValue = "Draft",
                    EnumOptions = ["Draft", "Blocking", "Lighting", "Approved"]
                },
                new PluginInspectorPropertyDefinition
                {
                    Id = "director_note",
                    Label = "Director Note",
                    Description = "Custom note stored inside the .mrender project file.",
                    Category = "Director Notes",
                    Targets =
                    [
                        PluginInspectorTargetKind.Project,
                        PluginInspectorTargetKind.Character,
                        PluginInspectorTargetKind.Prop,
                        PluginInspectorTargetKind.Scenery,
                        PluginInspectorTargetKind.Light,
                        PluginInspectorTargetKind.Camera
                    ],
                    Type = PluginPropertyType.String,
                    DefaultValue = ""
                },
                new PluginInspectorPropertyDefinition
                {
                    Id = "review_priority",
                    Label = "Review Priority",
                    Category = "Director Notes",
                    Targets = [PluginInspectorTargetKind.Project, PluginInspectorTargetKind.Character],
                    Type = PluginPropertyType.Int,
                    DefaultValue = "1",
                    Min = 1f,
                    Max = 5f,
                    Step = 1f
                }
            ],
            Tags = ["sample", "notes", "declarative"]
        };

        var manifestJson = JsonSerializer.Serialize(sampleManifest, JsonOptions);
        File.WriteAllText(Path.Combine(destDir, ManifestFileName), manifestJson);

        var discovered = InspectPluginDirectory(destDir);
        return new PluginInstallResult(discovered, [], []);
    }

    private static string? FindPluginRootInStaging(string stagingDir)
    {
        if (File.Exists(Path.Combine(stagingDir, ManifestFileName)))
            return stagingDir;

        var subDirs = Directory.GetDirectories(stagingDir)
            .Where(d => !string.Equals(Path.GetFileName(d), "__MACOSX", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (subDirs.Length == 1 && File.Exists(Path.Combine(subDirs[0], ManifestFileName)))
            return subDirs[0];

        return null;
    }

    private static void CopyDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            var destFile = Path.Combine(destDir, Path.GetFileName(file));
            File.Copy(file, destFile, overwrite: true);
        }

        foreach (var subDir in Directory.GetDirectories(sourceDir))
        {
            var name = Path.GetFileName(subDir);
            if (name.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase) ||
                name.Equals(".git", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            CopyDirectory(subDir, Path.Combine(destDir, name));
        }
    }

    private static bool IsSubPathOf(string rootFullPath, string candidateFullPath)
    {
        var normalizedRoot = rootFullPath.EndsWith(Path.DirectorySeparatorChar)
            ? rootFullPath
            : rootFullPath + Path.DirectorySeparatorChar;

        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        return candidateFullPath.StartsWith(normalizedRoot, comparison);
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (Exception)
        {
            // Ignore cleanup failures in temp storage.
        }
    }
}
