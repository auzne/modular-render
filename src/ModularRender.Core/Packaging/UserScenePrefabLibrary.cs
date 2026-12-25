using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModularRender.Core.Packaging;

/// <summary>
/// Pure-C# JSON store persisting user-saved Scene Prefabs, Shot Presets, and Character Pose Presets
/// across sessions (e.g. <c>scene_prefabs.json</c>) so they appear directly in the Asset Browser
/// with 1-click Apply, Replace, Spawn, Rename, Export <c>.mrprefab.json</c>, Import, and Remove actions.
/// </summary>
public sealed class UserScenePrefabLibrary
{
    private const int MaxEntries = 512;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) }
    };

    private readonly string _filePath;
    private readonly List<ScenePrefabDocument> _entries = [];

    public UserScenePrefabLibrary(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
        Load();
    }

    public IReadOnlyList<ScenePrefabDocument> Entries => _entries;

    public ScenePrefabDocument? TryGetById(string? prefabId)
    {
        if (string.IsNullOrWhiteSpace(prefabId))
            return null;

        return _entries.FirstOrDefault(e => string.Equals(e.PrefabId, prefabId, StringComparison.Ordinal));
    }

    public ScenePrefabDocument Upsert(ScenePrefabDocument prefab)
    {
        ArgumentNullException.ThrowIfNull(prefab);

        var errors = prefab.Validate();
        if (errors.Count > 0)
            throw new ArgumentException($"Invalid prefab: {string.Join("; ", errors)}", nameof(prefab));

        var stableId = string.IsNullOrWhiteSpace(prefab.PrefabId)
            ? $"user_prefab_{Guid.NewGuid():N}"
            : prefab.PrefabId.Trim();

        var clean = prefab with
        {
            PrefabId = stableId,
            Name = prefab.Name.Trim(),
            Description = string.IsNullOrWhiteSpace(prefab.Description) ? null : prefab.Description.Trim(),
            Category = string.IsNullOrWhiteSpace(prefab.Category) ? null : prefab.Category.Trim(),
            Tags = prefab.Tags
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Select(t => t.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            CreatedUtc = prefab.CreatedUtc == default ? DateTime.UtcNow : prefab.CreatedUtc,
            IsBuiltIn = false
        };

        var existingIdx = _entries.FindIndex(e => string.Equals(e.PrefabId, stableId, StringComparison.Ordinal));
        if (existingIdx >= 0)
            _entries.RemoveAt(existingIdx);

        _entries.Insert(0, clean);
        if (_entries.Count > MaxEntries)
            _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);

        Save();
        return clean;
    }

    public ScenePrefabDocument ImportFromFile(string filePath)
    {
        var loaded = ScenePrefabDocument.LoadFromFile(filePath);
        // Assign a fresh user prefab ID if the imported file collided with a built-in ID.
        var prefabId = BuiltInScenePrefabs.TryGetById(loaded.PrefabId) is not null
            ? $"user_prefab_{Guid.NewGuid():N}"
            : loaded.PrefabId;

        return Upsert(loaded with { PrefabId = prefabId, IsBuiltIn = false });
    }

    public void ExportToFile(string prefabId, string outputFilePath)
    {
        var entry = TryGetById(prefabId) ?? BuiltInScenePrefabs.TryGetById(prefabId)
            ?? throw new KeyNotFoundException($"Scene prefab '{prefabId}' was not found.");

        entry.SaveToFile(outputFilePath);
    }

    public ScenePrefabDocument? Duplicate(string prefabId, string? newName = null)
    {
        var existing = TryGetById(prefabId) ?? BuiltInScenePrefabs.TryGetById(prefabId);
        if (existing is null)
            return null;

        var copyName = string.IsNullOrWhiteSpace(newName) ? $"{existing.Name} (Copy)" : newName.Trim();
        return Upsert(existing with
        {
            PrefabId = $"user_prefab_{Guid.NewGuid():N}",
            Name = copyName,
            CreatedUtc = DateTime.UtcNow,
            IsBuiltIn = false
        });
    }

    public bool Rename(string prefabId, string newName)
    {
        if (string.IsNullOrWhiteSpace(prefabId) || string.IsNullOrWhiteSpace(newName))
            return false;

        var idx = _entries.FindIndex(e => string.Equals(e.PrefabId, prefabId, StringComparison.Ordinal));
        if (idx < 0)
            return false;

        var cleanName = newName.Trim();
        if (string.Equals(_entries[idx].Name, cleanName, StringComparison.Ordinal))
            return false;

        _entries[idx] = _entries[idx] with { Name = cleanName };
        Save();
        return true;
    }

    public bool Remove(string prefabId)
    {
        if (string.IsNullOrWhiteSpace(prefabId))
            return false;

        var removed = _entries.RemoveAll(e => string.Equals(e.PrefabId, prefabId, StringComparison.Ordinal));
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
            var parsed = JsonSerializer.Deserialize<List<ScenePrefabDocument>>(json, JsonOptions);
            if (parsed is null)
                return;

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in parsed)
            {
                if (entry is null || string.IsNullOrWhiteSpace(entry.PrefabId))
                    continue;
                if (entry.Validate().Count > 0)
                    continue;
                if (!seen.Add(entry.PrefabId))
                    continue;

                _entries.Add(entry with { IsBuiltIn = false });
                if (_entries.Count >= MaxEntries)
                    break;
            }
        }
        catch (Exception)
        {
            // Ignore unreadable or corrupt prefab library files.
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
