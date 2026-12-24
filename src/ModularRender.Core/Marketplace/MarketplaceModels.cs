using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Serialization;

namespace ModularRender.Core.Marketplace;

/// <summary>
/// Supported community marketplace asset categories matching <c>modular-render-community</c>.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MarketplaceCategory
{
    Pack = 0,
    Model = 1,
    Scene = 2,
    Animation = 3,
    Prop = 4,
    Prefab = 5,
    Shader = 6,
    Lut = 7,
    Theme = 8,
    Skybox = 9,
    Audio = 10
}

/// <summary>
/// Install / update status of a marketplace catalog item relative to the local machine.
/// </summary>
public enum MarketplaceItemState
{
    NotInstalled = 0,
    Installed = 1,
    UpdateAvailable = 2
}

/// <summary>
/// Sort order options for displaying marketplace catalog results.
/// </summary>
public enum MarketplaceSortOrder
{
    NameAsc = 0,
    RecentlyUpdated = 1,
    SmallestFirst = 2,
    LargestFirst = 3
}

/// <summary>
/// Persisted configuration for a single community or third-party marketplace feed (<c>index.json</c>).
/// </summary>
public sealed record MarketplaceFeedConfig
{
    public const string OfficialFeedId = "modular_render_official";
    public const string OfficialFeedName = "Modular Render Community";
    public const string OfficialIndexUrl = "https://raw.githubusercontent.com/auzne/modular-render-community/master/index.json";

    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("index_url")]
    public required string IndexUrl { get; init; }

    [JsonPropertyName("enabled")]
    public bool Enabled { get; init; } = true;

    [JsonPropertyName("is_official")]
    public bool IsOfficial { get; init; }

    [JsonPropertyName("added_utc")]
    public DateTime AddedUtc { get; init; } = DateTime.UtcNow;

    public static MarketplaceFeedConfig CreateOfficialDefault() => new()
    {
        Id = OfficialFeedId,
        Name = OfficialFeedName,
        IndexUrl = OfficialIndexUrl,
        Enabled = true,
        IsOfficial = true,
        AddedUtc = DateTime.UtcNow
    };
}

/// <summary>
/// Optional author directory entry inside a marketplace <c>index.json</c> feed.
/// </summary>
public sealed record MarketplaceAuthorSummary
{
    [JsonPropertyName("author")]
    public required string Author { get; init; }

    [JsonPropertyName("display_name")]
    public string? DisplayName { get; init; }

    [JsonPropertyName("bio")]
    public string? Bio { get; init; }

    [JsonPropertyName("homepage_url")]
    public string? HomepageUrl { get; init; }

    [JsonPropertyName("avatar_url")]
    public string? AvatarUrl { get; init; }

    [JsonPropertyName("item_count")]
    public int ItemCount { get; init; }

    [JsonPropertyName("nsfw_count")]
    public int NsfwCount { get; init; }

    [JsonPropertyName("categories")]
    public IReadOnlyDictionary<string, int>? Categories { get; init; }

    [JsonPropertyName("total_size_bytes")]
    public long TotalSizeBytes { get; init; }

    [JsonPropertyName("updated_utc")]
    public string? UpdatedUtc { get; init; }

    [JsonPropertyName("shard_url")]
    public string? ShardUrl { get; init; }
}

/// <summary>
/// Aggregate catalog statistics embedded in <c>schema_version: 2</c> marketplace feeds.
/// </summary>
public sealed record MarketplaceIndexStats
{
    [JsonPropertyName("total_items")]
    public int TotalItems { get; init; }

    [JsonPropertyName("total_authors")]
    public int TotalAuthors { get; init; }

    [JsonPropertyName("nsfw_items")]
    public int NsfwItems { get; init; }

    [JsonPropertyName("total_size_bytes")]
    public long TotalSizeBytes { get; init; }
}

/// <summary>
/// Live aggregated author group computed across enabled feeds for the left author sidebar.
/// </summary>
public sealed record MarketplaceAuthorGroup
{
    public required string Author { get; init; }
    public required string DisplayName { get; init; }
    public string? Bio { get; init; }
    public string? HomepageUrl { get; init; }
    public int ItemCount { get; init; }
    public int NsfwCount { get; init; }
    public int InstalledCount { get; init; }
    public int UpdateCount { get; init; }
    public IReadOnlyDictionary<MarketplaceCategory, int> CategoryCounts { get; init; } = new Dictionary<MarketplaceCategory, int>();
}

/// <summary>
/// Root document schema (<c>schema_version: 2</c>, backward-compatible with <c>1</c>) of a marketplace <c>index.json</c> feed.
/// </summary>
public sealed record MarketplaceIndex
{
    public const int CurrentSchemaVersion = 2;

    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    [JsonPropertyName("feed_id")]
    public string? FeedId { get; init; }

    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("homepage_url")]
    public string? HomepageUrl { get; init; }

    [JsonPropertyName("guidelines_url")]
    public string? GuidelinesUrl { get; init; }

    [JsonPropertyName("updated_utc")]
    public string? UpdatedUtc { get; init; }

    [JsonPropertyName("stats")]
    public MarketplaceIndexStats? Stats { get; init; }

    [JsonPropertyName("categories")]
    public IReadOnlyDictionary<string, int>? Categories { get; init; }

    [JsonPropertyName("authors")]
    public IReadOnlyList<MarketplaceAuthorSummary>? Authors { get; init; }

    [JsonPropertyName("items")]
    public IReadOnlyList<MarketplaceItem> Items { get; init; } = [];
}

/// <summary>
/// Single downloadable asset entry inside a marketplace <c>index.json</c> feed.
/// </summary>
public sealed record MarketplaceItem
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("author")]
    public string Author { get; init; } = string.Empty;

    [JsonPropertyName("category")]
    public string Category { get; init; } = "pack";

    [JsonPropertyName("subcategory")]
    public string? Subcategory { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("description")]
    public string Description { get; init; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; init; } = "1.0.0";

    /// <summary>
    /// Optional free-form license string declared by the contributor (<c>null</c> or empty means unspecified).
    /// </summary>
    [JsonPropertyName("license")]
    public string? License { get; init; }

    [JsonPropertyName("format")]
    public string Format { get; init; } = string.Empty;

    [JsonPropertyName("tags")]
    public IReadOnlyList<string> Tags { get; init; } = [];

    [JsonPropertyName("body_types")]
    public IReadOnlyList<string> BodyTypes { get; init; } = [];

    [JsonPropertyName("dependencies")]
    public IReadOnlyList<string> Dependencies { get; init; } = [];

    [JsonPropertyName("nsfw")]
    public bool Nsfw { get; init; }

    [JsonPropertyName("content_warnings")]
    public IReadOnlyList<string> ContentWarnings { get; init; } = [];

    [JsonPropertyName("download_url")]
    public required string DownloadUrl { get; init; }

    [JsonPropertyName("sha256")]
    public required string Sha256 { get; init; }

    [JsonPropertyName("size_bytes")]
    public long SizeBytes { get; init; }

    [JsonPropertyName("thumbnail_url")]
    public string? ThumbnailUrl { get; init; }

    [JsonPropertyName("updated_utc")]
    public string? UpdatedUtc { get; init; }

    [JsonPropertyName("min_app_version")]
    public string? MinAppVersion { get; init; }

    public bool TryGetCategory(out MarketplaceCategory category)
    {
        switch ((Category ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "pack":
            case "packs":
                category = MarketplaceCategory.Pack;
                return true;
            case "model":
            case "models":
            case "character":
            case "characters":
                category = MarketplaceCategory.Model;
                return true;
            case "prop":
            case "props":
                category = MarketplaceCategory.Prop;
                return true;
            case "scene":
            case "scenes":
                category = MarketplaceCategory.Scene;
                return true;
            case "prefab":
            case "prefabs":
                category = MarketplaceCategory.Prefab;
                return true;
            case "animation":
            case "animations":
                category = MarketplaceCategory.Animation;
                return true;
            case "shader":
            case "shaders":
                category = MarketplaceCategory.Shader;
                return true;
            case "lut":
            case "luts":
                category = MarketplaceCategory.Lut;
                return true;
            case "theme":
            case "themes":
                category = MarketplaceCategory.Theme;
                return true;
            case "skybox":
            case "skyboxes":
                category = MarketplaceCategory.Skybox;
                return true;
            case "audio":
                category = MarketplaceCategory.Audio;
                return true;
            default:
                category = MarketplaceCategory.Pack;
                return false;
        }
    }
}

/// <summary>
/// Persisted local installation record for a downloaded marketplace asset.
/// </summary>
public sealed record InstalledMarketplaceItemRecord
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("feed_id")]
    public required string FeedId { get; init; }

    [JsonPropertyName("author")]
    public string Author { get; init; } = string.Empty;

    [JsonPropertyName("category")]
    public MarketplaceCategory Category { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("installed_version")]
    public string InstalledVersion { get; init; } = "1.0.0";

    [JsonPropertyName("sha256")]
    public required string Sha256 { get; init; }

    [JsonPropertyName("local_path")]
    public required string LocalPath { get; init; }

    [JsonPropertyName("installed_utc")]
    public DateTime InstalledUtc { get; init; } = DateTime.UtcNow;

    [JsonPropertyName("source_url")]
    public string? SourceUrl { get; init; }
}

/// <summary>
/// Combined catalog entry pairing a feed configuration, index item, resolved URLs, and local install status.
/// </summary>
public sealed record MarketplaceCatalogEntry
{
    public required MarketplaceFeedConfig Feed { get; init; }
    public required MarketplaceItem Item { get; init; }
    public required MarketplaceCategory Category { get; init; }
    public required string ResolvedDownloadUrl { get; init; }
    public string? ResolvedThumbnailUrl { get; init; }
    public InstalledMarketplaceItemRecord? Installed { get; init; }
    public MarketplaceItemState State { get; init; }
}

/// <summary>
/// Result of refreshing one marketplace feed.
/// </summary>
public sealed record MarketplaceFeedRefreshResult
{
    public required MarketplaceFeedConfig Feed { get; init; }
    public bool Success { get; init; }
    public bool FromCache { get; init; }
    public MarketplaceIndex? Index { get; init; }
    public string? ErrorMessage { get; init; }
}

/// <summary>
/// Search &amp; filter query for browsing loaded marketplace items.
/// </summary>
public sealed record MarketplaceSearchQuery
{
    public string? Text { get; init; }
    public string? Author { get; init; }
    public MarketplaceCategory? Category { get; init; }
    public string? FeedId { get; init; }
    public MarketplaceItemState? StateFilter { get; init; }
    public bool IncludeNsfw { get; init; } = false;
    public MarketplaceSortOrder SortOrder { get; init; } = MarketplaceSortOrder.NameAsc;
}

/// <summary>
/// Resolved dependency plan for installing a marketplace item.
/// </summary>
public sealed record MarketplaceDependencyPlan
{
    public required MarketplaceCatalogEntry TargetEntry { get; init; }

    /// <summary>
    /// Missing or outdated dependencies ordered so prerequisites are installed first.
    /// </summary>
    public IReadOnlyList<MarketplaceCatalogEntry> MissingDependencies { get; init; } = [];

    /// <summary>
    /// Declared dependency IDs that could not be found in any enabled feed.
    /// </summary>
    public IReadOnlyList<string> UnresolvedDependencyIds { get; init; } = [];

    public long TotalMissingBytes { get; init; }

    public bool HasWarnings => MissingDependencies.Count > 0 || UnresolvedDependencyIds.Count > 0;
}

/// <summary>
/// Result of downloading, verifying, and installing a batch of marketplace items (e.g. dependencies + target).
/// </summary>
public sealed record MarketplaceBatchInstallResult
{
    public bool Success { get; init; }
    public IReadOnlyList<InstalledMarketplaceItemRecord> InstalledRecords { get; init; } = [];
    public string? FailedItemName { get; init; }
    public string? ErrorMessage { get; init; }
}

/// <summary>
/// Result of downloading, verifying, and installing a marketplace item.
/// </summary>
public sealed record MarketplaceInstallResult
{
    public bool Success { get; init; }
    public InstalledMarketplaceItemRecord? Record { get; init; }
    public string? ErrorMessage { get; init; }

    public static MarketplaceInstallResult Ok(InstalledMarketplaceItemRecord record) => new()
    {
        Success = true,
        Record = record
    };

    public static MarketplaceInstallResult Fail(string message) => new()
    {
        Success = false,
        ErrorMessage = message
    };
}

/// <summary>
/// SemVer and size formatting helpers for marketplace items.
/// </summary>
public static class MarketplaceVersionHelper
{
    /// <summary>
    /// Returns <c>true</c> when <paramref name="availableVersion"/> is newer than <paramref name="installedVersion"/>,
    /// or when versions match textually but SHA-256 checksums differ.
    /// </summary>
    public static bool IsUpdateAvailable(
        string? installedVersion,
        string? installedSha256,
        string? availableVersion,
        string? availableSha256)
    {
        var cmp = CompareVersions(availableVersion, installedVersion);
        if (cmp > 0)
            return true;
        if (cmp < 0)
            return false;

        if (!string.IsNullOrWhiteSpace(installedSha256) &&
            !string.IsNullOrWhiteSpace(availableSha256) &&
            !string.Equals(installedSha256.Trim(), availableSha256.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    public static int CompareVersions(string? left, string? right)
    {
        var a = ParseSemVerParts(left);
        var b = ParseSemVerParts(right);
        var count = Math.Max(a.Length, b.Length);
        for (var i = 0; i < count; i++)
        {
            var va = i < a.Length ? a[i] : 0;
            var vb = i < b.Length ? b[i] : 0;
            if (va != vb)
                return va.CompareTo(vb);
        }

        return string.Compare(
            (left ?? string.Empty).Trim(),
            (right ?? string.Empty).Trim(),
            StringComparison.OrdinalIgnoreCase);
    }

    private static int[] ParseSemVerParts(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
            return [0];

        var clean = version.Trim();
        if (clean.StartsWith('v') || clean.StartsWith('V'))
            clean = clean[1..];

        var dashIdx = clean.IndexOfAny(['-', '+']);
        if (dashIdx >= 0)
            clean = clean[..dashIdx];

        var rawParts = clean.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var parsed = new int[rawParts.Length];
        for (var i = 0; i < rawParts.Length; i++)
        {
            if (int.TryParse(rawParts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var num))
                parsed[i] = num;
        }

        return parsed.Length > 0 ? parsed : [0];
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 0)
            return "0 B";
        if (bytes < 1024)
            return $"{bytes} B";
        if (bytes < 1024 * 1024)
            return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024L * 1024L)
            return $"{bytes / (1024.0 * 1024.0):F2} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
    }
}
