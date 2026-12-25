using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModularRender.Core.Packaging;

/// <summary>
/// Intended default role for a remembered custom 3D prop / scenery model.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ImportedPropRole
{
    Prop,
    Scenery
}

/// <summary>
/// Persisted user-workspace record for a custom 3D prop or scenery model (<c>.glb</c> / <c>.gltf</c>)
/// imported into the Asset Browser.
/// </summary>
public sealed record ImportedPropRecord
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public required string FilePath { get; init; }
    public ImportedPropRole Role { get; init; } = ImportedPropRole.Prop;
    public float Scale { get; init; } = 1.0f;
    public string? FormatLabel { get; init; }
    public DateTime ImportedUtc { get; init; }
}

/// <summary>
/// Pure-C# JSON store persisting user-imported 3D props and sceneries across sessions
/// (e.g. <c>imported_props.json</c>) so they appear directly in the Asset Browser
/// with 1-click Spawn as Prop, Spawn as Scenery, 3D Preview, and Remove actions.
/// </summary>
public sealed class UserPropLibrary
{
    private const int MaxEntries = 512;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _filePath;
    private readonly List<ImportedPropRecord> _entries = [];

    public UserPropLibrary(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
        Load();
    }

    public IReadOnlyList<ImportedPropRecord> Entries => _entries;

    public ImportedPropRecord Upsert(
        string filePath,
        string displayName,
        ImportedPropRole role = ImportedPropRole.Prop,
        float scale = 1.0f,
        string? formatLabel = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var fullPath = Path.GetFullPath(filePath);
        var cleanName = string.IsNullOrWhiteSpace(displayName)
            ? Path.GetFileNameWithoutExtension(fullPath)
            : displayName.Trim();
        var clampedScale = float.IsFinite(scale) ? Math.Clamp(scale, 0.05f, 100.0f) : 1.0f;
        var resolvedFormat = string.IsNullOrWhiteSpace(formatLabel)
            ? Path.GetExtension(fullPath).TrimStart('.').ToUpperInvariant()
            : formatLabel.Trim();

        var existingIdx = _entries.FindIndex(e => string.Equals(e.FilePath, fullPath, StringComparison.OrdinalIgnoreCase));
        var stableId = existingIdx >= 0
            ? _entries[existingIdx].Id
            : $"imported_prop_{Guid.NewGuid():N}";

        if (existingIdx >= 0)
            _entries.RemoveAt(existingIdx);

        var record = new ImportedPropRecord
        {
            Id = stableId,
            DisplayName = cleanName,
            FilePath = fullPath,
            Role = role,
            Scale = clampedScale,
            FormatLabel = string.IsNullOrWhiteSpace(resolvedFormat) ? null : resolvedFormat,
            ImportedUtc = DateTime.UtcNow
        };

        _entries.Insert(0, record);
        if (_entries.Count > MaxEntries)
            _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);

        Save();
        return record;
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

    public ImportedPropRecord? Relink(string id, string newFilePath, string? formatLabel = null)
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
            var parsed = JsonSerializer.Deserialize<List<ImportedPropRecord>>(json, JsonOptions);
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
                    Id = string.IsNullOrWhiteSpace(entry.Id) ? $"imported_prop_{Guid.NewGuid():N}" : entry.Id,
                    DisplayName = string.IsNullOrWhiteSpace(entry.DisplayName)
                        ? Path.GetFileNameWithoutExtension(entry.FilePath)
                        : entry.DisplayName.Trim(),
                    Scale = float.IsFinite(entry.Scale) ? Math.Clamp(entry.Scale, 0.05f, 100.0f) : 1.0f
                });

                if (_entries.Count >= MaxEntries)
                    break;
            }
        }
        catch (Exception)
        {
            // Ignore unreadable or corrupt imported-prop store files.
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
