using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace ModularRender.Core.Packaging;

/// <summary>
/// Persisted user-workspace record for an imported animation pack or single animation clip
/// (<c>.mrpack</c> / <c>.mranim</c>) so imported animations remain loaded across sessions.
/// </summary>
public sealed record ImportedPackRecord
{
    public required string Id { get; init; }
    public required string PackId { get; init; }
    public required string DisplayName { get; init; }
    public required string FilePath { get; init; }
    public string? Version { get; init; }
    public int AnimationCount { get; init; }
    public int CharacterCount { get; init; }
    public bool Enabled { get; init; } = true;
    public DateTime ImportedUtc { get; init; }
}

/// <summary>
/// Pure-C# JSON store persisting user-imported <c>.mrpack</c> / <c>.mranim</c> animation bundles
/// across sessions (e.g. <c>imported_packs.json</c>) so imported animations automatically reload
/// on startup into the Asset Browser and Compatibility Map.
/// </summary>
public sealed class UserPackLibrary
{
    private const int MaxEntries = 512;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _filePath;
    private readonly List<ImportedPackRecord> _entries = [];

    public UserPackLibrary(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
        Load();
    }

    public IReadOnlyList<ImportedPackRecord> Entries => _entries;

    public ImportedPackRecord Upsert(
        string filePath,
        string packId,
        string displayName,
        string? version = null,
        int animationCount = 0,
        int characterCount = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(packId);

        var fullPath = Path.GetFullPath(filePath);
        var cleanPackId = packId.Trim();
        var cleanName = string.IsNullOrWhiteSpace(displayName)
            ? Path.GetFileNameWithoutExtension(fullPath)
            : displayName.Trim();

        var existingIdx = _entries.FindIndex(e =>
            string.Equals(e.FilePath, fullPath, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(e.PackId, cleanPackId, StringComparison.Ordinal));
        var stableId = existingIdx >= 0
            ? _entries[existingIdx].Id
            : $"imported_pack_{Guid.NewGuid():N}";

        _entries.RemoveAll(e =>
            string.Equals(e.FilePath, fullPath, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(e.PackId, cleanPackId, StringComparison.Ordinal));

        var record = new ImportedPackRecord
        {
            Id = stableId,
            PackId = cleanPackId,
            DisplayName = cleanName,
            FilePath = fullPath,
            Version = string.IsNullOrWhiteSpace(version) ? null : version.Trim(),
            AnimationCount = Math.Max(0, animationCount),
            CharacterCount = Math.Max(0, characterCount),
            Enabled = true,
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

    public bool SetEnabled(string idOrPackId, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(idOrPackId))
            return false;

        var idx = _entries.FindIndex(e =>
            string.Equals(e.Id, idOrPackId, StringComparison.Ordinal) ||
            string.Equals(e.PackId, idOrPackId, StringComparison.Ordinal));
        if (idx < 0 || _entries[idx].Enabled == enabled)
            return false;

        _entries[idx] = _entries[idx] with { Enabled = enabled };
        Save();
        return true;
    }

    public ImportedPackRecord? Relink(
        string id,
        string newFilePath,
        string? newPackId = null,
        string? newVersion = null,
        int? animationCount = null,
        int? characterCount = null)
    {
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(newFilePath))
            return null;

        var idx = _entries.FindIndex(e => string.Equals(e.Id, id, StringComparison.Ordinal));
        if (idx < 0)
            return null;

        var fullPath = Path.GetFullPath(newFilePath);
        var resolvedPackId = string.IsNullOrWhiteSpace(newPackId) ? _entries[idx].PackId : newPackId.Trim();

        for (var i = _entries.Count - 1; i >= 0; i--)
        {
            if (i != idx &&
                (string.Equals(_entries[i].FilePath, fullPath, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(_entries[i].PackId, resolvedPackId, StringComparison.Ordinal)))
            {
                _entries.RemoveAt(i);
                if (i < idx)
                    idx--;
            }
        }

        var updated = _entries[idx] with
        {
            FilePath = fullPath,
            PackId = resolvedPackId,
            Version = newVersion ?? _entries[idx].Version,
            AnimationCount = animationCount ?? _entries[idx].AnimationCount,
            CharacterCount = characterCount ?? _entries[idx].CharacterCount
        };
        _entries[idx] = updated;
        Save();
        return updated;
    }

    public bool Remove(string filePathOrPackId)
    {
        if (string.IsNullOrWhiteSpace(filePathOrPackId))
            return false;

        string? fullPath = null;
        try
        {
            fullPath = Path.GetFullPath(filePathOrPackId);
        }
        catch (Exception)
        {
            // Value may be a pack_id rather than a filesystem path.
        }

        var removed = _entries.RemoveAll(e =>
            string.Equals(e.PackId, filePathOrPackId, StringComparison.Ordinal) ||
            string.Equals(e.FilePath, filePathOrPackId, StringComparison.OrdinalIgnoreCase) ||
            (fullPath is not null && string.Equals(e.FilePath, fullPath, StringComparison.OrdinalIgnoreCase)));

        if (removed > 0)
        {
            Save();
            return true;
        }

        return false;
    }

    public bool ContainsPackId(string packId)
    {
        if (string.IsNullOrWhiteSpace(packId))
            return false;

        foreach (var entry in _entries)
        {
            if (string.Equals(entry.PackId, packId, StringComparison.Ordinal))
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
            var parsed = JsonSerializer.Deserialize<List<ImportedPackRecord>>(json, JsonOptions);
            if (parsed is null)
                return;

            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenPackIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in parsed)
            {
                if (string.IsNullOrWhiteSpace(entry.FilePath) || string.IsNullOrWhiteSpace(entry.PackId))
                    continue;
                if (!seenPaths.Add(entry.FilePath) || !seenPackIds.Add(entry.PackId))
                    continue;

                _entries.Add(entry with
                {
                    Id = string.IsNullOrWhiteSpace(entry.Id) ? $"imported_pack_{Guid.NewGuid():N}" : entry.Id,
                    PackId = entry.PackId.Trim(),
                    DisplayName = string.IsNullOrWhiteSpace(entry.DisplayName)
                        ? Path.GetFileNameWithoutExtension(entry.FilePath)
                        : entry.DisplayName.Trim(),
                    AnimationCount = Math.Max(0, entry.AnimationCount),
                    CharacterCount = Math.Max(0, entry.CharacterCount)
                });

                if (_entries.Count >= MaxEntries)
                    break;
            }
        }
        catch (Exception)
        {
            // Ignore unreadable or corrupt imported-pack store files.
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
