using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace ModularRender.Core.Marketplace;

/// <summary>
/// Pure-C# JSON store tracking downloaded and installed community marketplace assets
/// (feed origin, installed version, verified SHA-256 digest, and local file path).
/// </summary>
public sealed class MarketplaceInstalledStore
{
    private const int MaxEntries = 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _filePath;
    private readonly List<InstalledMarketplaceItemRecord> _entries = [];

    public MarketplaceInstalledStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
        Load();
    }

    public IReadOnlyList<InstalledMarketplaceItemRecord> Entries => _entries;

    public InstalledMarketplaceItemRecord? Find(string feedId, string itemId)
    {
        if (string.IsNullOrWhiteSpace(feedId) || string.IsNullOrWhiteSpace(itemId))
            return null;

        foreach (var entry in _entries)
        {
            if (string.Equals(entry.FeedId, feedId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(entry.Id, itemId, StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }
        }

        return null;
    }

    public InstalledMarketplaceItemRecord? FindByLocalPath(string? localPath)
    {
        if (string.IsNullOrWhiteSpace(localPath))
            return null;

        var full = Path.GetFullPath(localPath);
        foreach (var entry in _entries)
        {
            if (string.Equals(entry.LocalPath, full, StringComparison.OrdinalIgnoreCase))
                return entry;
        }

        return null;
    }

    public InstalledMarketplaceItemRecord Upsert(InstalledMarketplaceItemRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        var normalized = record with
        {
            Id = record.Id.Trim(),
            FeedId = record.FeedId.Trim(),
            Name = record.Name.Trim(),
            LocalPath = Path.GetFullPath(record.LocalPath),
            Sha256 = record.Sha256.Trim().ToLowerInvariant(),
            InstalledUtc = DateTime.UtcNow
        };

        _entries.RemoveAll(e =>
            string.Equals(e.FeedId, normalized.FeedId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(e.Id, normalized.Id, StringComparison.OrdinalIgnoreCase));

        _entries.Insert(0, normalized);
        if (_entries.Count > MaxEntries)
            _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);

        Save();
        return normalized;
    }

    public bool Remove(string feedId, string itemId)
    {
        var removed = _entries.RemoveAll(e =>
            string.Equals(e.FeedId, feedId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(e.Id, itemId, StringComparison.OrdinalIgnoreCase));
        if (removed > 0)
        {
            Save();
            return true;
        }

        return false;
    }

    public MarketplaceItemState GetItemState(string feedId, MarketplaceItem item, out InstalledMarketplaceItemRecord? installed)
    {
        installed = Find(feedId, item.Id);
        if (installed is null || !File.Exists(installed.LocalPath))
        {
            installed = null;
            return MarketplaceItemState.NotInstalled;
        }

        return MarketplaceVersionHelper.IsUpdateAvailable(
            installed.InstalledVersion,
            installed.Sha256,
            item.Version,
            item.Sha256)
            ? MarketplaceItemState.UpdateAvailable
            : MarketplaceItemState.Installed;
    }

    private void Load()
    {
        _entries.Clear();
        try
        {
            if (!File.Exists(_filePath))
                return;

            var json = File.ReadAllText(_filePath);
            var parsed = JsonSerializer.Deserialize<List<InstalledMarketplaceItemRecord>>(json, JsonOptions);
            if (parsed is null)
                return;

            foreach (var entry in parsed)
            {
                if (string.IsNullOrWhiteSpace(entry.Id) ||
                    string.IsNullOrWhiteSpace(entry.FeedId) ||
                    string.IsNullOrWhiteSpace(entry.LocalPath))
                {
                    continue;
                }

                _entries.Add(entry);
                if (_entries.Count >= MaxEntries)
                    break;
            }
        }
        catch (Exception)
        {
            // Ignore corrupt store files.
        }
    }

    private void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            ModularRender.Core.Packaging.AtomicFileWriter.WriteAllText(_filePath, JsonSerializer.Serialize(_entries, JsonOptions));
        }
        catch (Exception)
        {
            // Ignore persistence errors in read-only environments.
        }
    }
}
