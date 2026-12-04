using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ModularRender.App.UI;

public sealed record RecentProjectEntry
{
    public required string ProjectName { get; init; }
    public required string FilePath { get; init; }
    public required DateTime LastOpenedUtc { get; init; }
}

/// <summary>
/// Persists recently opened or saved <c>.mrender</c> projects into a lightweight JSON store
/// under <c>user://recent_projects.json</c> for quick access in the startup Project Launcher.
/// </summary>
public sealed class RecentProjectsStore
{
    private const int MaxEntries = 12;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _filePath;
    private readonly List<RecentProjectEntry> _entries = [];

    public RecentProjectsStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
        Load();
    }

    public IReadOnlyList<RecentProjectEntry> Entries => _entries;

    public void Record(string projectName, string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return;

        var fullPath = Path.GetFullPath(filePath);
        var displayName = string.IsNullOrWhiteSpace(projectName)
            ? Path.GetFileNameWithoutExtension(fullPath)
            : projectName.Trim();

        _entries.RemoveAll(e => string.Equals(e.FilePath, fullPath, StringComparison.OrdinalIgnoreCase));
        _entries.Insert(0, new RecentProjectEntry
        {
            ProjectName = displayName,
            FilePath = fullPath,
            LastOpenedUtc = DateTime.UtcNow
        });

        if (_entries.Count > MaxEntries)
            _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);

        Save();
    }

    public void Remove(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return;

        if (_entries.RemoveAll(e => string.Equals(e.FilePath, filePath, StringComparison.OrdinalIgnoreCase)) > 0)
            Save();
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
            var parsed = JsonSerializer.Deserialize<List<RecentProjectEntry>>(json, JsonOptions);
            if (parsed is not null)
                _entries.AddRange(parsed.Where(e => !string.IsNullOrWhiteSpace(e.FilePath)).Take(MaxEntries));
        }
        catch (Exception)
        {
            // Ignore unreadable or corrupt recent-project metadata.
        }
    }

    private void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            File.WriteAllText(_filePath, JsonSerializer.Serialize(_entries, JsonOptions));
        }
        catch (Exception)
        {
            // Ignore persistence errors in read-only or headless environments.
        }
    }
}
