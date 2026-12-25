using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModularRender.Core.Animations;

namespace ModularRender.Core.Packaging;

/// <summary>
/// Persisted user-workspace record for a standalone imported motion or pose file
/// (<c>.glb</c>, <c>.gltf</c>, <c>.fbx</c>, <c>.vmd</c>, <c>.vpd</c>) registered directly
/// into the workspace animation library across sessions, with optional clip trim range and
/// auto-detected/user-authored neutral points.
/// </summary>
public sealed record ImportedMotionRecord
{
    public required string Id { get; init; }
    public required string AnimationId { get; init; }
    public required string DisplayName { get; init; }
    public required string FilePath { get; init; }
    public required string FormatLabel { get; init; }
    public bool IsPose { get; init; }
    public float DurationSeconds { get; init; } = 1.0f;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ClipName { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? SourceDurationSeconds { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? TrimStartSeconds { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? TrimEndSeconds { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Loop { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<float>? NeutralPoints { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GroupId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MotionMode? MotionMode { get; init; }

    public DateTime ImportedUtc { get; init; }
}

/// <summary>
/// Pure-C# JSON store persisting standalone user-imported <c>.vpd</c> pose and <c>.vmd</c> motion files
/// across sessions (e.g. <c>imported_motions.json</c>) so they appear directly in the Asset Browser
/// with 3D preview, drag-to-Timeline/Graph, Rename, Locate/Relink, and Remove support.
/// </summary>
public sealed class UserMotionLibrary
{
    private const int MaxEntries = 512;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _filePath;
    private readonly List<ImportedMotionRecord> _entries = [];

    public UserMotionLibrary(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
        Load();
    }

    public IReadOnlyList<ImportedMotionRecord> Entries => _entries;

    public ImportedMotionRecord Upsert(
        string filePath,
        string displayName,
        bool isPose,
        float durationSeconds = 1.0f,
        string? formatLabel = null,
        string? clipName = null,
        float? sourceDurationSeconds = null,
        float? trimStartSeconds = null,
        float? trimEndSeconds = null,
        bool? loop = null,
        IReadOnlyList<float>? neutralPoints = null,
        string? groupId = null,
        MotionMode? motionMode = null,
        string? existingRecordId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var fullPath = Path.GetFullPath(filePath);
        var cleanName = string.IsNullOrWhiteSpace(displayName)
            ? Path.GetFileNameWithoutExtension(fullPath)
            : displayName.Trim();
        var resolvedFormat = string.IsNullOrWhiteSpace(formatLabel)
            ? Path.GetExtension(fullPath).TrimStart('.').ToUpperInvariant()
            : formatLabel.Trim();
        var cleanClipName = string.IsNullOrWhiteSpace(clipName) ? null : clipName.Trim();
        var cleanTrimStart = trimStartSeconds is float ts && float.IsFinite(ts) && ts > 1e-4f ? ts : (float?)null;
        var cleanTrimEnd = trimEndSeconds is float te && float.IsFinite(te) && te > (cleanTrimStart ?? 0f) + 1e-4f ? te : (float?)null;
        var cleanSourceDur = sourceDurationSeconds is float sd && float.IsFinite(sd) && sd > 0.05f ? sd : (float?)null;
        var safeDuration = cleanTrimEnd.HasValue
            ? MathF.Max(0.05f, cleanTrimEnd.Value - (cleanTrimStart ?? 0f))
            : (float.IsFinite(durationSeconds) && durationSeconds > 0.05f ? durationSeconds : 1.0f);
        var cleanNeutrals = NormalizeNeutralPoints(neutralPoints);
        var cleanGroupId = SanitizeGroupId(groupId);

        var existingIdx = !string.IsNullOrWhiteSpace(existingRecordId)
            ? _entries.FindIndex(e => string.Equals(e.Id, existingRecordId, StringComparison.Ordinal))
            : _entries.FindIndex(e =>
                string.Equals(e.FilePath, fullPath, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(e.ClipName ?? string.Empty, cleanClipName ?? string.Empty, StringComparison.OrdinalIgnoreCase));

        var stableId = existingIdx >= 0
            ? _entries[existingIdx].Id
            : $"imported_motion_{Guid.NewGuid():N}";
        var stableAnimId = existingIdx >= 0
            ? _entries[existingIdx].AnimationId
            : BuildSafeAnimationId(cleanName, stableId);

        if (existingIdx >= 0)
            _entries.RemoveAt(existingIdx);

        var record = new ImportedMotionRecord
        {
            Id = stableId,
            AnimationId = stableAnimId,
            DisplayName = cleanName,
            FilePath = fullPath,
            FormatLabel = string.IsNullOrWhiteSpace(resolvedFormat) ? (isPose ? "VPD" : "VMD") : resolvedFormat,
            IsPose = isPose,
            DurationSeconds = safeDuration,
            ClipName = cleanClipName,
            SourceDurationSeconds = cleanSourceDur,
            TrimStartSeconds = cleanTrimStart,
            TrimEndSeconds = cleanTrimEnd,
            Loop = loop,
            NeutralPoints = cleanNeutrals,
            GroupId = cleanGroupId,
            MotionMode = motionMode,
            ImportedUtc = DateTime.UtcNow
        };

        _entries.Insert(0, record);
        if (_entries.Count > MaxEntries)
            _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);

        Save();
        return record;
    }

    private static IReadOnlyList<float>? NormalizeNeutralPoints(IReadOnlyList<float>? points)
    {
        if (points is null || points.Count == 0)
            return null;

        var clean = points
            .Where(float.IsFinite)
            .Select(p => MathF.Round(Math.Clamp(p, 0f, 1f), 3))
            .Distinct()
            .OrderBy(p => p)
            .ToArray();

        return clean.Length == 0 ? null : clean;
    }

    private static string? SanitizeGroupId(string? groupId)
    {
        if (string.IsNullOrWhiteSpace(groupId))
            return null;

        var trimmed = groupId.Trim().ToLowerInvariant();
        var chars = new List<char>(trimmed.Length);
        foreach (var ch in trimmed)
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_' || ch == '-')
                chars.Add(ch);
            else if (chars.Count > 0 && chars[^1] != '_')
                chars.Add('_');
        }

        var clean = new string(chars.ToArray()).Trim('_');
        return string.IsNullOrWhiteSpace(clean) ? null : clean;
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

    public ImportedMotionRecord? Relink(
        string id,
        string newFilePath,
        bool isPose,
        float durationSeconds,
        string? formatLabel = null)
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
        var safeDuration = float.IsFinite(durationSeconds) && durationSeconds > 0.05f ? durationSeconds : 1.0f;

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
            IsPose = isPose,
            DurationSeconds = safeDuration,
            FormatLabel = string.IsNullOrWhiteSpace(resolvedFormat) ? _entries[idx].FormatLabel : resolvedFormat
        };
        _entries[idx] = updated;
        Save();
        return updated;
    }

    public bool Remove(string idOrPath)
    {
        if (string.IsNullOrWhiteSpace(idOrPath))
            return false;

        string? fullPath = null;
        try
        {
            fullPath = Path.GetFullPath(idOrPath);
        }
        catch (Exception)
        {
            // Ignore invalid path characters when matching by Id.
        }

        var removed = _entries.RemoveAll(e =>
            string.Equals(e.Id, idOrPath, StringComparison.Ordinal) ||
            string.Equals(e.FilePath, idOrPath, StringComparison.OrdinalIgnoreCase) ||
            (fullPath is not null && string.Equals(e.FilePath, fullPath, StringComparison.OrdinalIgnoreCase)));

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

    private static string BuildSafeAnimationId(string displayName, string stableId)
    {
        var chars = new List<char>(displayName.Length);
        foreach (var ch in displayName.ToLowerInvariant())
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
                chars.Add(ch);
            else if (chars.Count > 0 && chars[^1] != '_')
                chars.Add('_');
        }

        var stem = new string(chars.ToArray()).Trim('_');
        if (stem.Length > 32)
            stem = stem[..32].TrimEnd('_');
        if (string.IsNullOrWhiteSpace(stem))
            stem = "mmd_clip";

        var suffix = stableId.Length >= 6 ? stableId[^6..] : stableId;
        return $"{stem}_{suffix}";
    }

    private void Load()
    {
        _entries.Clear();
        try
        {
            if (!File.Exists(_filePath))
                return;

            var json = File.ReadAllText(_filePath);
            var parsed = JsonSerializer.Deserialize<List<ImportedMotionRecord>>(json, JsonOptions);
            if (parsed is null)
                return;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in parsed)
            {
                if (string.IsNullOrWhiteSpace(entry.FilePath))
                    continue;
                var dedupKey = $"{entry.FilePath}|{entry.ClipName ?? string.Empty}";
                if (!seen.Add(dedupKey))
                    continue;

                var id = string.IsNullOrWhiteSpace(entry.Id) ? $"imported_motion_{Guid.NewGuid():N}" : entry.Id;
                var displayName = string.IsNullOrWhiteSpace(entry.DisplayName)
                    ? Path.GetFileNameWithoutExtension(entry.FilePath)
                    : entry.DisplayName.Trim();
                var animId = string.IsNullOrWhiteSpace(entry.AnimationId)
                    ? BuildSafeAnimationId(displayName, id)
                    : entry.AnimationId.Trim();

                _entries.Add(entry with
                {
                    Id = id,
                    AnimationId = animId,
                    DisplayName = displayName,
                    DurationSeconds = float.IsFinite(entry.DurationSeconds) && entry.DurationSeconds > 0.05f
                        ? entry.DurationSeconds
                        : 1.0f
                });

                if (_entries.Count >= MaxEntries)
                    break;
            }
        }
        catch (Exception)
        {
            // Ignore unreadable or corrupt motion store files.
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
