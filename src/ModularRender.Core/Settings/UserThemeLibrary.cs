using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace ModularRender.Core.Settings;

/// <summary>
/// Result of parsing and validating a custom JSON theme document.
/// </summary>
public sealed record ThemeParseResult(
    WorkspaceThemeDefinition? Definition,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings)
{
    public bool IsValid => Definition is not null && Errors.Count == 0;
}

/// <summary>
/// Result of scanning built-in + external user themes from the themes directory.
/// </summary>
public sealed record ThemeLibraryLoadResult(
    IReadOnlyList<WorkspaceThemeDefinition> Themes,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Result of importing an external JSON theme file into the user themes directory.
/// </summary>
public sealed record ThemeImportResult(
    WorkspaceThemeDefinition? Theme,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings)
{
    public bool Succeeded => Theme is not null && Errors.Count == 0;
}

/// <summary>
/// Manages external user-defined JSON themes (<c>*.mrtheme.json</c> / <c>*.json</c>) stored in
/// <see cref="AppPaths.GetUserThemesDirectory"/> with validation, import/export, duplication, and deletion.
/// </summary>
public sealed class UserThemeLibrary
{
    public const string ThemeFileExtension = ".mrtheme.json";
    public const int MaxThemeIdLength = 64;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public UserThemeLibrary(string themesDirectory)
    {
        if (string.IsNullOrWhiteSpace(themesDirectory))
            throw new ArgumentException("Themes directory is required.", nameof(themesDirectory));

        ThemesDirectory = themesDirectory;
    }

    public string ThemesDirectory { get; }

    public static string SanitizeThemeId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        var trimmed = raw.Trim().ToLowerInvariant();
        var sb = new StringBuilder(Math.Min(trimmed.Length, MaxThemeIdLength));
        var lastWasSeparator = false;

        foreach (var ch in trimmed)
        {
            if (sb.Length >= MaxThemeIdLength)
                break;

            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
            {
                sb.Append(ch);
                lastWasSeparator = false;
            }
            else if (ch is '-' or '_' or ' ' or '.')
            {
                var sep = ch == '_' ? '_' : '-';
                if (sb.Length > 0 && !lastWasSeparator)
                {
                    sb.Append(sep);
                    lastWasSeparator = true;
                }
            }
        }

        return sb.ToString().Trim('-', '_');
    }

    public static bool IsValidThemeId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return false;

        var trimmed = id.Trim();
        if (trimmed.Length == 0 || trimmed.Length > MaxThemeIdLength)
            return false;

        foreach (var ch in trimmed)
        {
            var isLowerAscii = ch is >= 'a' and <= 'z';
            var isDigit = ch is >= '0' and <= '9';
            var isSep = ch is '-' or '_';
            if (!isLowerAscii && !isDigit && !isSep)
                return false;
        }

        return trimmed[0] is not ('-' or '_') && trimmed[^1] is not ('-' or '_');
    }

    public static string GenerateUniqueId(string? desiredNameOrId, IEnumerable<string> existingIds)
    {
        var used = new HashSet<string>(existingIds, StringComparer.OrdinalIgnoreCase);
        foreach (var builtIn in BuiltInWorkspaceThemes.All)
            used.Add(builtIn.Id);

        var baseId = SanitizeThemeId(desiredNameOrId);
        if (string.IsNullOrEmpty(baseId))
            baseId = "custom-theme";

        if (!used.Contains(baseId))
            return baseId;

        for (var suffix = 2; suffix < 10_000; suffix++)
        {
            var suffixText = $"-{suffix}";
            var maxBaseLen = Math.Max(1, MaxThemeIdLength - suffixText.Length);
            var trimmedBase = baseId.Length > maxBaseLen
                ? baseId[..maxBaseLen].TrimEnd('-', '_')
                : baseId;
            if (string.IsNullOrEmpty(trimmedBase))
                trimmedBase = "theme";

            var candidate = $"{trimmedBase}{suffixText}";
            if (!used.Contains(candidate))
                return candidate;
        }

        return $"custom-{Guid.NewGuid().ToString("N")[..8]}";
    }

    public static ThemeParseResult ParseJson(string json, string? sourceFilePath = null, string? fallbackId = null)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        if (string.IsNullOrWhiteSpace(json))
        {
            errors.Add("Theme JSON content is empty.");
            return new ThemeParseResult(null, errors, warnings);
        }

        CustomThemeJsonDocument? doc;
        try
        {
            doc = JsonSerializer.Deserialize<CustomThemeJsonDocument>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            errors.Add($"Invalid JSON syntax: {ex.Message}");
            return new ThemeParseResult(null, errors, warnings);
        }

        if (doc is null)
        {
            errors.Add("Theme JSON did not contain a root object.");
            return new ThemeParseResult(null, errors, warnings);
        }

        if (doc.SchemaVersion > WorkspaceThemeDefinition.CurrentSchemaVersion)
        {
            warnings.Add(
                $"Theme uses newer schema version {doc.SchemaVersion} (supported: {WorkspaceThemeDefinition.CurrentSchemaVersion}); unknown fields will be ignored.");
        }

        var rawId = !string.IsNullOrWhiteSpace(doc.Id)
            ? doc.Id
            : !string.IsNullOrWhiteSpace(fallbackId)
                ? fallbackId
                : !string.IsNullOrWhiteSpace(doc.Name)
                    ? doc.Name
                    : ExtractIdFromFilePath(sourceFilePath);

        var id = SanitizeThemeId(rawId);
        if (string.IsNullOrEmpty(id))
            errors.Add("Theme must specify a valid 'id' or 'name'.");

        var baseTheme = BuiltInWorkspaceThemes.Dark;
        var baseThemeId = BuiltInWorkspaceThemes.DarkId;
        if (!string.IsNullOrWhiteSpace(doc.BaseTheme))
        {
            if (BuiltInWorkspaceThemes.TryGet(doc.BaseTheme, out var resolvedBase))
            {
                baseTheme = resolvedBase;
                baseThemeId = resolvedBase.Id;
            }
            else
            {
                warnings.Add($"Unknown base_theme '{doc.BaseTheme}'; falling back to '{BuiltInWorkspaceThemes.DarkId}'.");
            }
        }

        var overrides = new Dictionary<string, ThemeRgbaColor>(StringComparer.Ordinal);
        if (doc.Colors is not null)
        {
            foreach (var (rawKey, rawHex) in doc.Colors)
            {
                if (!WorkspaceThemeTokenCatalog.TryGet(rawKey, out var descriptor))
                {
                    warnings.Add($"Unknown color token '{rawKey}' ignored.");
                    continue;
                }

                if (!ThemeRgbaColor.TryParseHex(rawHex, out var parsedColor))
                {
                    warnings.Add($"Invalid hex color '{rawHex}' for token '{descriptor.Key}'; using base theme value.");
                    continue;
                }

                overrides[descriptor.Key] = parsedColor;
            }
        }

        if (errors.Count > 0)
            return new ThemeParseResult(null, errors, warnings);

        var palette = WorkspaceThemeTokenCatalog.ApplyOverrides(baseTheme.Palette, overrides);
        var name = !string.IsNullOrWhiteSpace(doc.Name) ? doc.Name.Trim() : FormatDisplayNameFromId(id);

        var definition = new WorkspaceThemeDefinition
        {
            Id = id,
            Name = name,
            DisplayNameKey = string.Empty,
            Author = doc.Author?.Trim() ?? string.Empty,
            Description = doc.Description?.Trim() ?? string.Empty,
            BaseThemeId = baseThemeId,
            IsBuiltIn = false,
            IsLight = doc.IsLight ?? baseTheme.IsLight,
            IsHighContrast = doc.IsHighContrast ?? baseTheme.IsHighContrast,
            SourceFilePath = sourceFilePath,
            Palette = palette
        };

        return new ThemeParseResult(definition, errors, warnings);
    }

    public static string SerializeToJson(WorkspaceThemeDefinition definition, bool includeAllTokens = false)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var baseTheme = BuiltInWorkspaceThemes.GetOrDefault(definition.BaseThemeId);
        var colors = includeAllTokens
            ? WorkspaceThemeTokenCatalog.ToHexDictionary(definition.Palette)
            : WorkspaceThemeTokenCatalog.ComputeDiff(baseTheme.Palette, definition.Palette);

        var doc = new CustomThemeJsonDocument
        {
            SchemaVersion = WorkspaceThemeDefinition.CurrentSchemaVersion,
            Id = definition.Id,
            Name = definition.Name,
            Author = string.IsNullOrWhiteSpace(definition.Author) ? null : definition.Author.Trim(),
            Description = string.IsNullOrWhiteSpace(definition.Description) ? null : definition.Description.Trim(),
            BaseTheme = baseTheme.Id,
            IsLight = definition.IsLight,
            IsHighContrast = definition.IsHighContrast,
            Colors = colors
        };

        return JsonSerializer.Serialize(doc, JsonOptions);
    }

    public ThemeLibraryLoadResult LoadAll()
    {
        var resultThemes = new List<WorkspaceThemeDefinition>(BuiltInWorkspaceThemes.All);
        var warnings = new List<string>();

        if (!Directory.Exists(ThemesDirectory))
            return new ThemeLibraryLoadResult(resultThemes, warnings);

        var customThemes = new Dictionary<string, WorkspaceThemeDefinition>(StringComparer.OrdinalIgnoreCase);

        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(ThemesDirectory, "*.json", SearchOption.TopDirectoryOnly)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            warnings.Add($"Failed to enumerate user themes directory '{ThemesDirectory}': {ex.Message}");
            return new ThemeLibraryLoadResult(resultThemes, warnings);
        }

        foreach (var filePath in files)
        {
            string json;
            try
            {
                json = File.ReadAllText(filePath, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                warnings.Add($"Failed to read theme file '{Path.GetFileName(filePath)}': {ex.Message}");
                continue;
            }

            var parsed = ParseJson(json, filePath, fallbackId: ExtractIdFromFilePath(filePath));
            foreach (var w in parsed.Warnings)
                warnings.Add($"{Path.GetFileName(filePath)}: {w}");

            if (!parsed.IsValid || parsed.Definition is null)
            {
                warnings.Add($"{Path.GetFileName(filePath)}: {string.Join(" ", parsed.Errors)}");
                continue;
            }

            if (BuiltInWorkspaceThemes.IsBuiltIn(parsed.Definition.Id))
            {
                warnings.Add(
                    $"{Path.GetFileName(filePath)}: Theme id '{parsed.Definition.Id}' conflicts with a built-in preset and was skipped.");
                continue;
            }

            if (customThemes.ContainsKey(parsed.Definition.Id))
            {
                warnings.Add(
                    $"{Path.GetFileName(filePath)}: Duplicate custom theme id '{parsed.Definition.Id}' ignored.");
                continue;
            }

            customThemes[parsed.Definition.Id] = parsed.Definition;
        }

        resultThemes.AddRange(
            customThemes.Values
                .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(t => t.Id, StringComparer.OrdinalIgnoreCase));

        return new ThemeLibraryLoadResult(resultThemes, warnings);
    }

    public WorkspaceThemeDefinition SaveCustomTheme(WorkspaceThemeDefinition definition, bool includeAllTokens = false)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var cleanId = SanitizeThemeId(definition.Id);
        if (string.IsNullOrEmpty(cleanId))
            throw new ArgumentException("Custom theme ID must contain at least one letter or digit.", nameof(definition));

        if (BuiltInWorkspaceThemes.IsBuiltIn(cleanId))
            throw new InvalidOperationException($"Cannot overwrite built-in theme '{cleanId}'. Save under a new custom ID instead.");

        Directory.CreateDirectory(ThemesDirectory);
        var filePath = GetThemeFilePath(cleanId);

        // If the theme was previously stored under a non-standard filename (e.g. foo.json), update that file or replace cleanly.
        if (!string.IsNullOrWhiteSpace(definition.SourceFilePath) &&
            !string.Equals(Path.GetFullPath(definition.SourceFilePath), Path.GetFullPath(filePath), StringComparison.OrdinalIgnoreCase) &&
            File.Exists(definition.SourceFilePath) &&
            IsInsideThemesDirectory(definition.SourceFilePath))
        {
            try
            {
                File.Delete(definition.SourceFilePath);
            }
            catch (Exception)
            {
                // Non-fatal; canonical file is written below.
            }
        }

        var normalized = definition with
        {
            Id = cleanId,
            Name = string.IsNullOrWhiteSpace(definition.Name) ? FormatDisplayNameFromId(cleanId) : definition.Name.Trim(),
            DisplayNameKey = string.Empty,
            Author = definition.Author?.Trim() ?? string.Empty,
            Description = definition.Description?.Trim() ?? string.Empty,
            BaseThemeId = BuiltInWorkspaceThemes.GetOrDefault(definition.BaseThemeId).Id,
            IsBuiltIn = false,
            SourceFilePath = filePath
        };

        var json = SerializeToJson(normalized, includeAllTokens);
        WriteFileAtomically(filePath, json);
        return normalized;
    }

    public WorkspaceThemeDefinition DuplicateTheme(
        WorkspaceThemeDefinition source,
        string? newName = null,
        IEnumerable<string>? existingIds = null)
    {
        ArgumentNullException.ThrowIfNull(source);

        var ids = existingIds ?? LoadAll().Themes.Select(t => t.Id);
        var desiredName = string.IsNullOrWhiteSpace(newName)
            ? $"{source.Name} (Custom)"
            : newName.Trim();
        var newId = GenerateUniqueId(desiredName, ids);
        var baseId = source.IsBuiltIn ? source.Id : BuiltInWorkspaceThemes.GetOrDefault(source.BaseThemeId).Id;

        var clone = source with
        {
            Id = newId,
            Name = desiredName,
            DisplayNameKey = string.Empty,
            BaseThemeId = baseId,
            IsBuiltIn = false,
            SourceFilePath = null
        };

        return SaveCustomTheme(clone);
    }

    public ThemeImportResult ImportThemeFile(string sourceFilePath, bool overwriteExisting = false)
    {
        if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
            return new ThemeImportResult(null, [$"Theme file not found: '{sourceFilePath}'."], []);

        string json;
        try
        {
            json = File.ReadAllText(sourceFilePath, Encoding.UTF8);
        }
        catch (Exception ex)
        {
            return new ThemeImportResult(null, [$"Unable to read theme file: {ex.Message}"], []);
        }

        var parsed = ParseJson(json, sourceFilePath, fallbackId: ExtractIdFromFilePath(sourceFilePath));
        if (!parsed.IsValid || parsed.Definition is null)
            return new ThemeImportResult(null, parsed.Errors, parsed.Warnings);

        var loaded = LoadAll().Themes;
        var existingIds = loaded.Select(t => t.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var targetId = parsed.Definition.Id;
        var targetName = parsed.Definition.Name;
        var warnings = new List<string>(parsed.Warnings);

        if (BuiltInWorkspaceThemes.IsBuiltIn(targetId) || (!overwriteExisting && existingIds.Contains(targetId)))
        {
            targetId = GenerateUniqueId(targetId, existingIds);
            warnings.Add($"Adjusted imported theme ID to '{targetId}' to avoid overwriting an existing theme.");
        }

        var toSave = parsed.Definition with
        {
            Id = targetId,
            Name = targetName,
            SourceFilePath = null
        };

        try
        {
            var saved = SaveCustomTheme(toSave);
            return new ThemeImportResult(saved, [], warnings);
        }
        catch (Exception ex)
        {
            return new ThemeImportResult(null, [$"Failed to save imported theme: {ex.Message}"], warnings);
        }
    }

    public static void ExportThemeFile(
        WorkspaceThemeDefinition definition,
        string destinationPath,
        bool includeAllTokens = false)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (string.IsNullOrWhiteSpace(destinationPath))
            throw new ArgumentException("Destination path is required.", nameof(destinationPath));

        var dir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var json = SerializeToJson(definition, includeAllTokens);
        File.WriteAllText(destinationPath, json, Encoding.UTF8);
    }

    public bool DeleteCustomTheme(string themeId)
    {
        if (string.IsNullOrWhiteSpace(themeId) || BuiltInWorkspaceThemes.IsBuiltIn(themeId))
            return false;

        var deleted = false;
        var loaded = LoadAll().Themes.FirstOrDefault(
            t => !t.IsBuiltIn && string.Equals(t.Id, themeId.Trim(), StringComparison.OrdinalIgnoreCase));

        if (loaded?.SourceFilePath is string path && File.Exists(path) && IsInsideThemesDirectory(path))
        {
            File.Delete(path);
            deleted = true;
        }

        var canonicalPath = GetThemeFilePath(SanitizeThemeId(themeId));
        if (File.Exists(canonicalPath))
        {
            File.Delete(canonicalPath);
            deleted = true;
        }

        return deleted;
    }

    public string GetThemeFilePath(string themeId) =>
        Path.Combine(ThemesDirectory, $"{SanitizeThemeId(themeId)}{ThemeFileExtension}");

    private bool IsInsideThemesDirectory(string filePath)
    {
        var fullRoot = Path.GetFullPath(ThemesDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var fullFile = Path.GetFullPath(filePath);
        return fullFile.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static string ExtractIdFromFilePath(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return string.Empty;

        var fileName = Path.GetFileName(filePath);
        if (fileName.EndsWith(ThemeFileExtension, StringComparison.OrdinalIgnoreCase))
            return fileName[..^ThemeFileExtension.Length];

        return Path.GetFileNameWithoutExtension(fileName);
    }

    private static string FormatDisplayNameFromId(string id)
    {
        var parts = id.Split(['-', '_'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return "Custom Theme";

        return string.Join(' ', parts.Select(p =>
            p.Length == 1
                ? p.ToUpperInvariant()
                : char.ToUpperInvariant(p[0]) + p[1..]));
    }

    private static void WriteFileAtomically(string targetPath, string content)
    {
        var tmpPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmpPath, content, Encoding.UTF8);
            File.Move(tmpPath, targetPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmpPath))
            {
                try { File.Delete(tmpPath); } catch { /* ignore cleanup errors */ }
            }
        }
    }
}
