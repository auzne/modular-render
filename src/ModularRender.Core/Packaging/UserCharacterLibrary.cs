using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Rigging;

namespace ModularRender.Core.Packaging;

/// <summary>
/// Persisted user-workspace record for a custom character model (<c>.glb</c>, <c>.gltf</c>,
/// <c>.vrm</c>, <c>.fbx</c>, <c>.pmx</c>, <c>.pmd</c>) imported into the Asset Browser.
/// </summary>
public sealed record ImportedCharacterRecord
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public required string FilePath { get; init; }
    public float Scale { get; init; } = 1.0f;
    public IReadOnlyList<string> BodyTypes { get; init; } = [];
    public string? FormatLabel { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<HumanoidBone, string>? BoneMappingOverrides { get; init; }

    public DateTime ImportedUtc { get; init; }
}

/// <summary>
/// Pure-C# JSON store persisting user-imported character models across sessions
/// (e.g. <c>user://imported_characters.json</c>) so they appear directly in the Asset Browser
/// with 1-click Apply, Spawn, 3D Preview, and Remove actions.
/// </summary>
public sealed class UserCharacterLibrary
{
    private const int MaxEntries = 512;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _filePath;
    private readonly List<ImportedCharacterRecord> _entries = [];

    public UserCharacterLibrary(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
        Load();
    }

    public IReadOnlyList<ImportedCharacterRecord> Entries => _entries;

    public ImportedCharacterRecord Upsert(
        string filePath,
        string displayName,
        float scale = 1.0f,
        IReadOnlyList<string>? bodyTypes = null,
        string? formatLabel = null,
        IReadOnlyDictionary<HumanoidBone, string>? boneMappingOverrides = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var fullPath = Path.GetFullPath(filePath);
        var cleanName = string.IsNullOrWhiteSpace(displayName)
            ? Path.GetFileNameWithoutExtension(fullPath)
            : displayName.Trim();
        var clampedScale = float.IsFinite(scale) ? Math.Clamp(scale, 0.05f, 10.0f) : 1.0f;
        var cleanBodyTypes = bodyTypes is { Count: > 0 }
            ? bodyTypes.Where(b => !string.IsNullOrWhiteSpace(b)).Select(b => b.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
            : Array.Empty<string>();

        var existingIdx = _entries.FindIndex(e => string.Equals(e.FilePath, fullPath, StringComparison.OrdinalIgnoreCase));
        var stableId = existingIdx >= 0
            ? _entries[existingIdx].Id
            : $"imported_char_{Guid.NewGuid():N}";
        var resolvedOverrides = boneMappingOverrides is not null
            ? BoneRemapperAnalyzer.NormalizeOverrides(boneMappingOverrides)
            : (existingIdx >= 0 ? _entries[existingIdx].BoneMappingOverrides : null);

        if (existingIdx >= 0)
            _entries.RemoveAt(existingIdx);

        var record = new ImportedCharacterRecord
        {
            Id = stableId,
            DisplayName = cleanName,
            FilePath = fullPath,
            Scale = clampedScale,
            BodyTypes = cleanBodyTypes,
            FormatLabel = string.IsNullOrWhiteSpace(formatLabel) ? null : formatLabel.Trim(),
            BoneMappingOverrides = resolvedOverrides,
            ImportedUtc = DateTime.UtcNow
        };

        _entries.Insert(0, record);
        if (_entries.Count > MaxEntries)
            _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);

        Save();
        return record;
    }

    public ImportedCharacterRecord? UpdateBoneMappingOverrides(
        string idOrPath,
        IReadOnlyDictionary<HumanoidBone, string>? boneMappingOverrides)
    {
        if (string.IsNullOrWhiteSpace(idOrPath))
            return null;

        string? fullPath = null;
        try
        {
            fullPath = Path.GetFullPath(idOrPath);
        }
        catch (Exception)
        {
            // Match by ID only when not a valid path.
        }

        var idx = _entries.FindIndex(e =>
            string.Equals(e.Id, idOrPath, StringComparison.Ordinal) ||
            string.Equals(e.FilePath, idOrPath, StringComparison.OrdinalIgnoreCase) ||
            (fullPath is not null && string.Equals(e.FilePath, fullPath, StringComparison.OrdinalIgnoreCase)));
        if (idx < 0)
            return null;

        var updated = _entries[idx] with
        {
            BoneMappingOverrides = BoneRemapperAnalyzer.NormalizeOverrides(boneMappingOverrides)
        };
        _entries[idx] = updated;
        Save();
        return updated;
    }

    public bool Rename(string id, string newDisplayName)
    {
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(newDisplayName))
            return false;

        var idx = _entries.FindIndex(e => string.Equals(e.Id, id, StringComparison.Ordinal));
        if (idx < 0)
            return false;

        var cleanName = newDisplayName.Trim();
        if (string.Equals(_entries[idx].DisplayName, cleanName, StringComparison.Ordinal))
            return false;

        _entries[idx] = _entries[idx] with { DisplayName = cleanName };
        Save();
        return true;
    }

    public ImportedCharacterRecord? Relink(string id, string newFilePath, string? formatLabel = null)
    {
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(newFilePath))
            return null;

        var idx = _entries.FindIndex(e => string.Equals(e.Id, id, StringComparison.Ordinal));
        if (idx < 0)
            return null;

        var fullPath = Path.GetFullPath(newFilePath);
        var resolvedFormat = string.IsNullOrWhiteSpace(formatLabel)
            ? Path.GetExtension(fullPath).TrimStart('.').ToUpperInvariant()
            : formatLabel.Trim();

        // Remove any other duplicate entry already pointing at the target path.
        for (var i = _entries.Count - 1; i >= 0; i--)
        {
            if (i != idx && string.Equals(_entries[i].FilePath, fullPath, StringComparison.OrdinalIgnoreCase))
            {
                _entries.RemoveAt(i);
                if (i < idx)
                    idx--;
            }
        }

        var updated = _entries[idx] with
        {
            FilePath = fullPath,
            FormatLabel = string.IsNullOrWhiteSpace(resolvedFormat) ? _entries[idx].FormatLabel : resolvedFormat
        };
        _entries[idx] = updated;
        Save();
        return updated;
    }

    public bool Remove(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return false;

        var fullPath = Path.GetFullPath(filePath);
        var removed = _entries.RemoveAll(e =>
            string.Equals(e.FilePath, fullPath, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(e.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
        if (removed > 0)
        {
            Save();
            return true;
        }

        return false;
    }

    public void Clear()
    {
        if (_entries.Count == 0)
            return;

        _entries.Clear();
        Save();
    }

    private void Load()
    {
        _entries.Clear();
        try
        {
            if (!File.Exists(_filePath))
                return;

            var json = File.ReadAllText(_filePath);
            var parsed = JsonSerializer.Deserialize<List<ImportedCharacterRecord>>(json, JsonOptions);
            if (parsed is null)
                return;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in parsed)
            {
                if (string.IsNullOrWhiteSpace(entry.FilePath))
                    continue;
                if (!seen.Add(entry.FilePath))
                    continue;

                _entries.Add(entry with
                {
                    Id = string.IsNullOrWhiteSpace(entry.Id) ? $"imported_char_{Guid.NewGuid():N}" : entry.Id,
                    DisplayName = string.IsNullOrWhiteSpace(entry.DisplayName)
                        ? Path.GetFileNameWithoutExtension(entry.FilePath)
                        : entry.DisplayName,
                    Scale = float.IsFinite(entry.Scale) ? Math.Clamp(entry.Scale, 0.05f, 10.0f) : 1.0f,
                    BodyTypes = entry.BodyTypes ?? []
                });

                if (_entries.Count >= MaxEntries)
                    break;
            }
        }
        catch (Exception)
        {
            // Ignore unreadable or corrupt imported-character store files.
        }
    }

    private void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            AtomicFileWriter.WriteAllText(_filePath, JsonSerializer.Serialize(_entries, JsonOptions));
        }
        catch (Exception)
        {
            // Ignore persistence errors in read-only or headless environments.
        }
    }
}
