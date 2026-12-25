using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace ModularRender.Core.Marketplace;

/// <summary>
/// Pure-C# JSON store persisting configured marketplace feeds (official + custom user feeds).
/// </summary>
public sealed class MarketplaceFeedStore
{
    private const int MaxFeeds = 64;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _filePath;
    private readonly List<MarketplaceFeedConfig> _feeds = [];

    public MarketplaceFeedStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
        Load();
        EnsureOfficialFeedPresent();
    }

    public IReadOnlyList<MarketplaceFeedConfig> Feeds => _feeds;

    public MarketplaceFeedConfig? FindById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;

        foreach (var feed in _feeds)
        {
            if (string.Equals(feed.Id, id.Trim(), StringComparison.OrdinalIgnoreCase))
                return feed;
        }

        return null;
    }

    /// <summary>
    /// Validates a feed URL. Allows <c>https://</c>, <c>file://</c>, and <c>http://localhost</c> / <c>http://127.0.0.1</c>.
    /// </summary>
    public static bool TryValidateFeedUrl(string? rawUrl, out Uri? parsedUri, out string? error)
    {
        parsedUri = null;
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            error = "Feed URL must not be empty.";
            return false;
        }

        var trimmed = rawUrl.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            error = "Feed URL must be a valid absolute URL (https:// or file://).";
            return false;
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            parsedUri = uri;
            error = null;
            return true;
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeFile, StringComparison.OrdinalIgnoreCase))
        {
            parsedUri = uri;
            error = null;
            return true;
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(uri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(uri.Host, "::1", StringComparison.OrdinalIgnoreCase)))
        {
            parsedUri = uri;
            error = null;
            return true;
        }

        error = "Only HTTPS URLs (or file:// / http://localhost for local testing) are allowed.";
        return false;
    }

    public bool TryAddCustomFeed(string name, string indexUrl, out MarketplaceFeedConfig? added, out string? error)
    {
        added = null;
        if (string.IsNullOrWhiteSpace(name))
        {
            error = "Feed name must not be empty.";
            return false;
        }

        if (!TryValidateFeedUrl(indexUrl, out var uri, out error) || uri is null)
            return false;

        var normalizedUrl = uri.AbsoluteUri;
        foreach (var existing in _feeds)
        {
            if (string.Equals(existing.IndexUrl, normalizedUrl, StringComparison.OrdinalIgnoreCase))
            {
                error = $"A feed with URL '{normalizedUrl}' already exists.";
                return false;
            }
        }

        if (_feeds.Count >= MaxFeeds)
        {
            error = $"Maximum of {MaxFeeds} configured feeds reached.";
            return false;
        }

        var cleanName = name.Trim();
        var id = BuildUniqueFeedId(cleanName);
        var config = new MarketplaceFeedConfig
        {
            Id = id,
            Name = cleanName,
            IndexUrl = normalizedUrl,
            Enabled = true,
            IsOfficial = false,
            AddedUtc = DateTime.UtcNow
        };

        _feeds.Add(config);
        Save();
        added = config;
        error = null;
        return true;
    }

    public bool TryUpdateCustomFeed(string id, string newName, string newIndexUrl, out string? error)
    {
        var idx = _feeds.FindIndex(f => string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase));
        if (idx < 0)
        {
            error = "Feed not found.";
            return false;
        }

        if (_feeds[idx].IsOfficial)
        {
            error = "The official feed URL cannot be modified (disable it instead).";
            return false;
        }

        if (string.IsNullOrWhiteSpace(newName))
        {
            error = "Feed name must not be empty.";
            return false;
        }

        if (!TryValidateFeedUrl(newIndexUrl, out var uri, out error) || uri is null)
            return false;

        var normalizedUrl = uri.AbsoluteUri;
        for (var i = 0; i < _feeds.Count; i++)
        {
            if (i != idx && string.Equals(_feeds[i].IndexUrl, normalizedUrl, StringComparison.OrdinalIgnoreCase))
            {
                error = $"Another feed already uses '{normalizedUrl}'.";
                return false;
            }
        }

        _feeds[idx] = _feeds[idx] with
        {
            Name = newName.Trim(),
            IndexUrl = normalizedUrl
        };
        Save();
        error = null;
        return true;
    }

    public bool SetEnabled(string id, bool enabled)
    {
        var idx = _feeds.FindIndex(f => string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase));
        if (idx < 0)
            return false;

        if (_feeds[idx].Enabled == enabled)
            return false;

        _feeds[idx] = _feeds[idx] with { Enabled = enabled };
        Save();
        return true;
    }

    public bool Remove(string id)
    {
        var idx = _feeds.FindIndex(f => string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase));
        if (idx < 0 || _feeds[idx].IsOfficial)
            return false;

        _feeds.RemoveAt(idx);
        Save();
        return true;
    }

    private string BuildUniqueFeedId(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch))
                sb.Append(ch);
            else if (sb.Length > 0 && sb[^1] != '_')
                sb.Append('_');
        }

        var baseId = sb.ToString().Trim('_');
        if (string.IsNullOrEmpty(baseId))
            baseId = "custom_feed";

        var candidate = baseId;
        var suffix = 2;
        while (FindById(candidate) is not null)
            candidate = $"{baseId}_{suffix++}";

        return candidate;
    }

    private void EnsureOfficialFeedPresent()
    {
        var officialIdx = _feeds.FindIndex(f =>
            f.IsOfficial ||
            string.Equals(f.Id, MarketplaceFeedConfig.OfficialFeedId, StringComparison.OrdinalIgnoreCase));

        if (officialIdx < 0)
        {
            _feeds.Insert(0, MarketplaceFeedConfig.CreateOfficialDefault());
            Save();
        }
        else if (officialIdx > 0)
        {
            var official = _feeds[officialIdx] with
            {
                Id = MarketplaceFeedConfig.OfficialFeedId,
                IsOfficial = true
            };
            _feeds.RemoveAt(officialIdx);
            _feeds.Insert(0, official);
        }
    }

    private void Load()
    {
        _feeds.Clear();
        try
        {
            if (!File.Exists(_filePath))
                return;

            var json = File.ReadAllText(_filePath);
            var parsed = JsonSerializer.Deserialize<List<MarketplaceFeedConfig>>(json, JsonOptions);
            if (parsed is null)
                return;

            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var feed in parsed)
            {
                if (string.IsNullOrWhiteSpace(feed.Id) || string.IsNullOrWhiteSpace(feed.IndexUrl))
                    continue;
                if (!TryValidateFeedUrl(feed.IndexUrl, out _, out _))
                    continue;
                if (!seenIds.Add(feed.Id.Trim()))
                    continue;

                _feeds.Add(feed with
                {
                    Id = feed.Id.Trim(),
                    Name = string.IsNullOrWhiteSpace(feed.Name) ? feed.Id.Trim() : feed.Name.Trim(),
                    IndexUrl = feed.IndexUrl.Trim()
                });
                if (_feeds.Count >= MaxFeeds)
                    break;
            }
        }
        catch (Exception)
        {
            // Ignore unreadable or corrupt feed stores; official default will be seeded.
        }
    }

    private void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            ModularRender.Core.Packaging.AtomicFileWriter.WriteAllText(_filePath, JsonSerializer.Serialize(_feeds, JsonOptions));
        }
        catch (Exception)
        {
            // Ignore persistence failures in read-only or headless environments.
        }
    }
}
