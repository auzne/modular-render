using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ModularRender.Core.Marketplace;

/// <summary>
/// Pure-C# client for fetching, caching, searching, downloading, SHA-256 verifying,
/// installing, updating, and uninstalling assets across one or more marketplace feeds.
/// Supports both HTTPS feeds and local <c>file://</c> feeds for offline testing or mirrors.
/// </summary>
public sealed class MarketplaceCatalogClient : IDisposable
{
    public const long MaxIndexBytes = 10L * 1024 * 1024; // 10 MB

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly MarketplaceFeedStore _feedStore;
    private readonly MarketplaceInstalledStore _installedStore;
    private readonly string _cacheDirectory;
    private readonly string _assetsDirectory;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;

    private readonly object _indexLock = new();
    private readonly Dictionary<string, MarketplaceIndex> _loadedIndexes = new(StringComparer.OrdinalIgnoreCase);

    public MarketplaceCatalogClient(
        MarketplaceFeedStore feedStore,
        MarketplaceInstalledStore installedStore,
        string cacheDirectory,
        string assetsDirectory,
        HttpClient? httpClient = null)
    {
        _feedStore = feedStore ?? throw new ArgumentNullException(nameof(feedStore));
        _installedStore = installedStore ?? throw new ArgumentNullException(nameof(installedStore));
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(assetsDirectory);

        _cacheDirectory = Path.GetFullPath(cacheDirectory);
        _assetsDirectory = Path.GetFullPath(assetsDirectory);

        if (httpClient is not null)
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false
            };
            _httpClient = new HttpClient(handler, disposeHandler: true)
            {
                Timeout = TimeSpan.FromSeconds(25)
            };
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("ModularRender-Marketplace/1.0");
            _ownsHttpClient = true;
        }
    }

    public MarketplaceFeedStore FeedStore => _feedStore;
    public MarketplaceInstalledStore InstalledStore => _installedStore;
    public string CacheDirectory => _cacheDirectory;
    public string AssetsDirectory => _assetsDirectory;

    /// <summary>
    /// Refreshes all enabled feeds (falling back to cached copies when a feed cannot be reached).
    /// </summary>
    public async Task<IReadOnlyList<MarketplaceFeedRefreshResult>> RefreshAllEnabledFeedsAsync(
        CancellationToken cancellationToken = default)
    {
        var results = new List<MarketplaceFeedRefreshResult>();
        var enabledIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var feed in _feedStore.Feeds)
        {
            if (!feed.Enabled)
                continue;

            enabledIds.Add(feed.Id);
            var res = await RefreshFeedAsync(feed, cancellationToken).ConfigureAwait(false);
            results.Add(res);
        }

        lock (_indexLock)
        {
            foreach (var key in _loadedIndexes.Keys.ToList())
            {
                if (!enabledIds.Contains(key))
                    _loadedIndexes.Remove(key);
            }
        }

        return results;
    }

    public async Task<MarketplaceFeedRefreshResult> RefreshFeedAsync(
        MarketplaceFeedConfig feed,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(feed);

        if (!MarketplaceFeedStore.TryValidateFeedUrl(feed.IndexUrl, out var uri, out var urlError) || uri is null)
        {
            return new MarketplaceFeedRefreshResult
            {
                Feed = feed,
                Success = false,
                ErrorMessage = urlError ?? "Invalid feed URL."
            };
        }

        try
        {
            var cachedEtag = ReadCachedEtag(feed.Id);
            var fetch = await ReadTextFromUriAsync(uri, MaxIndexBytes, cachedEtag, cancellationToken).ConfigureAwait(false);
            if (fetch.NotModified)
            {
                if (TryReadCachedIndex(feed.Id, out var cachedIndex) && cachedIndex is not null)
                {
                    lock (_indexLock)
                        _loadedIndexes[feed.Id] = cachedIndex;
                    return new MarketplaceFeedRefreshResult
                    {
                        Feed = feed,
                        Success = true,
                        FromCache = true,
                        Index = cachedIndex
                    };
                }

                // Cached index file is missing/unreadable despite a stale ETag; refetch unconditionally.
                fetch = await ReadTextFromUriAsync(uri, MaxIndexBytes, null, cancellationToken).ConfigureAwait(false);
            }

            var index = ParseIndex(fetch.Content ?? string.Empty);
            lock (_indexLock)
                _loadedIndexes[feed.Id] = index;
            WriteCachedIndex(feed.Id, fetch.Content ?? string.Empty, fetch.ETag);

            return new MarketplaceFeedRefreshResult
            {
                Feed = feed,
                Success = true,
                FromCache = false,
                Index = index
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fall back to cached index if available so offline browsing still works.
            if (TryReadCachedIndex(feed.Id, out var cached) && cached is not null)
            {
                lock (_indexLock)
                    _loadedIndexes[feed.Id] = cached;
                return new MarketplaceFeedRefreshResult
                {
                    Feed = feed,
                    Success = false,
                    FromCache = true,
                    Index = cached,
                    ErrorMessage = $"Loaded cached catalog ({ex.Message})."
                };
            }

            return new MarketplaceFeedRefreshResult
            {
                Feed = feed,
                Success = false,
                FromCache = false,
                ErrorMessage = ex.Message
            };
        }
    }

    /// <summary>
    /// Loads any previously cached feed indexes from disk without touching the network.
    /// </summary>
    public void LoadCachedFeeds()
    {
        lock (_indexLock)
        {
            _loadedIndexes.Clear();
            foreach (var feed in _feedStore.Feeds)
            {
                if (!feed.Enabled)
                    continue;
                if (TryReadCachedIndex(feed.Id, out var cached) && cached is not null)
                    _loadedIndexes[feed.Id] = cached;
            }
        }
    }

    public void ClearCache()
    {
        lock (_indexLock)
            _loadedIndexes.Clear();
        try
        {
            if (Directory.Exists(_cacheDirectory))
            {
                foreach (var file in Directory.GetFiles(_cacheDirectory, "*.json"))
                    File.Delete(file);
                foreach (var file in Directory.GetFiles(_cacheDirectory, "*.etag"))
                    File.Delete(file);
            }
        }
        catch (Exception)
        {
            // Ignore cache cleanup errors.
        }
    }

    /// <summary>
    /// Searches across all loaded enabled feeds with optional category, feed, state, and free-text filters.
    /// </summary>
    public IReadOnlyList<MarketplaceCatalogEntry> Search(MarketplaceSearchQuery? query = null)
    {
        var results = new List<MarketplaceCatalogEntry>();
        var terms = string.IsNullOrWhiteSpace(query?.Text)
            ? []
            : query.Text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);

        foreach (var feed in _feedStore.Feeds)
        {
            if (!feed.Enabled)
                continue;

            if (!string.IsNullOrWhiteSpace(query?.FeedId) &&
                !string.Equals(feed.Id, query.FeedId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            MarketplaceIndex? index;
            lock (_indexLock)
            {
                _loadedIndexes.TryGetValue(feed.Id, out index);
            }

            if (index?.Items is null)
                continue;

            if (!Uri.TryCreate(feed.IndexUrl, UriKind.Absolute, out var feedUri))
                continue;

            foreach (var item in index.Items)
            {
                if (item is null || string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.DownloadUrl))
                    continue;
                if (item.Nsfw && query?.IncludeNsfw != true)
                    continue;
                if (!item.TryGetCategory(out var category))
                    continue;

                if (query?.Category is MarketplaceCategory catFilter && category != catFilter)
                    continue;

                if (!string.IsNullOrWhiteSpace(query?.Author) &&
                    !string.Equals(item.Author?.Trim(), query.Author.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!TryResolveAssetUri(feedUri, item.DownloadUrl, out var downloadUri) || downloadUri is null)
                    continue;

                string? thumbUrl = null;
                if (!string.IsNullOrWhiteSpace(item.ThumbnailUrl) &&
                    TryResolveAssetUri(feedUri, item.ThumbnailUrl, out var thumbUri) &&
                    thumbUri is not null)
                {
                    thumbUrl = thumbUri.AbsoluteUri;
                }

                var state = _installedStore.GetItemState(feed.Id, item, out var installed);
                if (query?.StateFilter is MarketplaceItemState stateFilter && state != stateFilter)
                    continue;

                if (terms.Length > 0 && !MatchesSearchTerms(item, feed, terms))
                    continue;

                results.Add(new MarketplaceCatalogEntry
                {
                    Feed = feed,
                    Item = item,
                    Category = category,
                    ResolvedDownloadUrl = downloadUri.AbsoluteUri,
                    ResolvedThumbnailUrl = thumbUrl,
                    Installed = installed,
                    State = state
                });
            }
        }

        var sortOrder = query?.SortOrder ?? MarketplaceSortOrder.NameAsc;
        results.Sort((a, b) =>
        {
            int cmp = sortOrder switch
            {
                MarketplaceSortOrder.RecentlyUpdated => string.Compare(
                    b.Item.UpdatedUtc ?? string.Empty,
                    a.Item.UpdatedUtc ?? string.Empty,
                    StringComparison.Ordinal),
                MarketplaceSortOrder.SmallestFirst => a.Item.SizeBytes.CompareTo(b.Item.SizeBytes),
                MarketplaceSortOrder.LargestFirst => b.Item.SizeBytes.CompareTo(a.Item.SizeBytes),
                _ => string.Compare(a.Item.Name, b.Item.Name, StringComparison.OrdinalIgnoreCase)
            };
            if (cmp != 0)
                return cmp;

            cmp = string.Compare(a.Item.Name, b.Item.Name, StringComparison.OrdinalIgnoreCase);
            return cmp != 0 ? cmp : string.Compare(a.Item.Id, b.Item.Id, StringComparison.OrdinalIgnoreCase);
        });
        return results;
    }

    /// <summary>
    /// Groups all loaded items across enabled feeds by contributor author, enriching with
    /// optional <see cref="MarketplaceIndex.Authors"/> profile metadata and live install/update counts.
    /// </summary>
    public IReadOnlyList<MarketplaceAuthorGroup> GetAuthors(
        string? feedId = null,
        string? authorNameFilter = null,
        bool includeNsfw = false)
    {
        var allEntries = Search(new MarketplaceSearchQuery { FeedId = feedId, IncludeNsfw = includeNsfw });

        var profileLookup = new Dictionary<string, MarketplaceAuthorSummary>(StringComparer.OrdinalIgnoreCase);
        foreach (var feed in _feedStore.Feeds)
        {
            if (!feed.Enabled)
                continue;
            if (!string.IsNullOrWhiteSpace(feedId) &&
                !string.Equals(feed.Id, feedId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (_loadedIndexes.TryGetValue(feed.Id, out var idx) && idx.Authors is not null)
            {
                foreach (var authorSummary in idx.Authors)
                {
                    if (!string.IsNullOrWhiteSpace(authorSummary.Author))
                        profileLookup.TryAdd(authorSummary.Author.Trim(), authorSummary);
                }
            }
        }

        var grouped = new Dictionary<string, (string RawAuthor, int Total, int Nsfw, int Installed, int Updates, Dictionary<MarketplaceCategory, int> Cats)>(
            StringComparer.OrdinalIgnoreCase);

        foreach (var entry in allEntries)
        {
            var authorKey = string.IsNullOrWhiteSpace(entry.Item.Author) ? "unknown" : entry.Item.Author.Trim();
            if (!grouped.TryGetValue(authorKey, out var agg))
                agg = (authorKey, 0, 0, 0, 0, new Dictionary<MarketplaceCategory, int>());

            agg.Total++;
            if (entry.Item.Nsfw)
                agg.Nsfw++;
            if (entry.Installed is not null)
                agg.Installed++;
            if (entry.State == MarketplaceItemState.UpdateAvailable)
                agg.Updates++;
            agg.Cats[entry.Category] = agg.Cats.TryGetValue(entry.Category, out var c) ? c + 1 : 1;
            grouped[authorKey] = agg;
        }

        var trimmedFilter = authorNameFilter?.Trim();
        var list = new List<MarketplaceAuthorGroup>(grouped.Count);
        foreach (var (_, agg) in grouped)
        {
            profileLookup.TryGetValue(agg.RawAuthor, out var profile);
            var displayName = !string.IsNullOrWhiteSpace(profile?.DisplayName)
                ? profile.DisplayName.Trim()
                : agg.RawAuthor;

            if (!string.IsNullOrEmpty(trimmedFilter) &&
                !agg.RawAuthor.Contains(trimmedFilter, StringComparison.OrdinalIgnoreCase) &&
                !displayName.Contains(trimmedFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            list.Add(new MarketplaceAuthorGroup
            {
                Author = agg.RawAuthor,
                DisplayName = displayName,
                Bio = profile?.Bio,
                HomepageUrl = profile?.HomepageUrl,
                ItemCount = agg.Total,
                NsfwCount = agg.Nsfw,
                InstalledCount = agg.Installed,
                UpdateCount = agg.Updates,
                CategoryCounts = agg.Cats
            });
        }

        list.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
        return list;
    }

    /// <summary>
    /// Computes per-category item counts for the supplied query (ignoring <see cref="MarketplaceSearchQuery.Category"/>).
    /// </summary>
    public IReadOnlyDictionary<MarketplaceCategory, int> GetCategoryCounts(MarketplaceSearchQuery? query = null)
    {
        var baseQuery = (query ?? new MarketplaceSearchQuery()) with { Category = null };
        var matches = Search(baseQuery);
        var counts = new Dictionary<MarketplaceCategory, int>();
        foreach (var entry in matches)
            counts[entry.Category] = counts.TryGetValue(entry.Category, out var c) ? c + 1 : 1;
        return counts;
    }

    public async Task<MarketplaceInstallResult> DownloadAndInstallAsync(
        MarketplaceCatalogEntry entry,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (!MarketplaceFeedStore.TryValidateFeedUrl(entry.ResolvedDownloadUrl, out var downloadUri, out var urlError) ||
            downloadUri is null)
        {
            return MarketplaceInstallResult.Fail(urlError ?? "Invalid download URL.");
        }

        var originalFileName = ExtractFileName(downloadUri, entry.Item);
        if (string.IsNullOrWhiteSpace(originalFileName))
            return MarketplaceInstallResult.Fail("Could not determine asset filename from download URL.");

        Directory.CreateDirectory(_assetsDirectory);
        var tempFile = Path.Combine(_assetsDirectory, $".download_{Guid.NewGuid():N}.tmp");

        try
        {
            await DownloadToFileAsync(
                downloadUri,
                tempFile,
                MarketplaceArchiveValidator.MaxDownloadBytes,
                progress,
                cancellationToken).ConfigureAwait(false);

            var validationErrors = MarketplaceArchiveValidator.ValidateDownloadedFile(
                tempFile,
                originalFileName,
                entry.Category,
                entry.Item.Sha256);

            if (validationErrors.Count > 0)
            {
                SafeDeleteFile(tempFile);
                return MarketplaceInstallResult.Fail(string.Join(" ", validationErrors));
            }

            var targetDir = Path.Combine(
                _assetsDirectory,
                SanitizePathSegment(entry.Feed.Id),
                CategoryFolderName(entry.Category));
            Directory.CreateDirectory(targetDir);

            var ext = MarketplaceArchiveValidator.GetEffectiveExtension(originalFileName);
            var safeStem = SanitizePathSegment(entry.Item.Id.Replace('/', '_'));
            var targetFile = Path.Combine(targetDir, $"{safeStem}{ext}");

            // Remove old file if updating to a different extension/path.
            if (entry.Installed is not null &&
                !string.Equals(entry.Installed.LocalPath, targetFile, StringComparison.OrdinalIgnoreCase))
            {
                SafeDeleteFile(entry.Installed.LocalPath);
            }

            File.Move(tempFile, targetFile, overwrite: true);

            var record = _installedStore.Upsert(new InstalledMarketplaceItemRecord
            {
                Id = entry.Item.Id,
                FeedId = entry.Feed.Id,
                Author = entry.Item.Author,
                Category = entry.Category,
                Name = entry.Item.Name,
                InstalledVersion = entry.Item.Version,
                Sha256 = entry.Item.Sha256,
                LocalPath = targetFile,
                SourceUrl = entry.ResolvedDownloadUrl
            });

            progress?.Report(1.0);
            return MarketplaceInstallResult.Ok(record);
        }
        catch (OperationCanceledException)
        {
            SafeDeleteFile(tempFile);
            return MarketplaceInstallResult.Fail("Download cancelled.");
        }
        catch (Exception ex)
        {
            SafeDeleteFile(tempFile);
            return MarketplaceInstallResult.Fail($"Download failed: {ex.Message}");
        }
    }

    public bool Uninstall(string feedId, string itemId, out InstalledMarketplaceItemRecord? removedRecord)
    {
        removedRecord = _installedStore.Find(feedId, itemId);
        if (removedRecord is null)
            return false;

        SafeDeleteFile(removedRecord.LocalPath);
        _installedStore.Remove(feedId, itemId);
        return true;
    }

    /// <summary>
    /// Recursively resolves missing dependencies for <paramref name="target"/> across all loaded
    /// enabled feeds (cycle-safe, ordered prerequisites-first).
    /// </summary>
    public MarketplaceDependencyPlan ResolveDependencies(MarketplaceCatalogEntry target, bool includeNsfw = false)
    {
        ArgumentNullException.ThrowIfNull(target);

        var allEntries = Search(new MarketplaceSearchQuery { IncludeNsfw = includeNsfw });
        var lookup = new Dictionary<string, MarketplaceCatalogEntry>(StringComparer.OrdinalIgnoreCase);
        // Prefer same-feed items first when multiple feeds share an ID.
        foreach (var e in allEntries)
        {
            if (string.Equals(e.Feed.Id, target.Feed.Id, StringComparison.OrdinalIgnoreCase))
                lookup.TryAdd(e.Item.Id, e);
        }
        foreach (var e in allEntries)
            lookup.TryAdd(e.Item.Id, e);

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { target.Item.Id };
        var missingOrdered = new List<MarketplaceCatalogEntry>();
        var unresolved = new List<string>();
        var unresolvedSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Visit(MarketplaceCatalogEntry current)
        {
            if (current.Item.Dependencies is null || current.Item.Dependencies.Count == 0)
                return;

            foreach (var rawDepId in current.Item.Dependencies)
            {
                if (string.IsNullOrWhiteSpace(rawDepId))
                    continue;
                var depId = rawDepId.Trim();
                if (!visited.Add(depId))
                    continue;

                if (!lookup.TryGetValue(depId, out var depEntry))
                {
                    if (unresolvedSeen.Add(depId))
                        unresolved.Add(depId);
                    continue;
                }

                // Recurse first so transitive prerequisites are installed before dependents.
                Visit(depEntry);

                if (depEntry.State != MarketplaceItemState.Installed)
                    missingOrdered.Add(depEntry);
            }
        }

        Visit(target);

        long totalMissingBytes = 0;
        foreach (var dep in missingOrdered)
            totalMissingBytes += Math.Max(0L, dep.Item.SizeBytes);

        return new MarketplaceDependencyPlan
        {
            TargetEntry = target,
            MissingDependencies = missingOrdered,
            UnresolvedDependencyIds = unresolved,
            TotalMissingBytes = totalMissingBytes
        };
    }

    /// <summary>
    /// Downloads, SHA-256 verifies, and installs a sequence of items in order (e.g. dependencies then target).
    /// Stops on the first failure and returns all records that succeeded prior to failure.
    /// </summary>
    public async Task<MarketplaceBatchInstallResult> DownloadAndInstallBatchAsync(
        IReadOnlyList<MarketplaceCatalogEntry> entries,
        IProgress<(int Index, int Total, string Name, double ItemProgress)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var installed = new List<InstalledMarketplaceItemRecord>(entries.Count);

        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var idx = i;
            var itemProgress = new Progress<double>(pct =>
                progress?.Report((idx, entries.Count, entry.Item.Name, pct)));

            var res = await DownloadAndInstallAsync(entry, itemProgress, cancellationToken).ConfigureAwait(false);
            if (!res.Success || res.Record is null)
            {
                return new MarketplaceBatchInstallResult
                {
                    Success = false,
                    InstalledRecords = installed,
                    FailedItemName = entry.Item.Name,
                    ErrorMessage = res.ErrorMessage ?? "Install failed."
                };
            }

            installed.Add(res.Record);
        }

        return new MarketplaceBatchInstallResult
        {
            Success = true,
            InstalledRecords = installed
        };
    }

    public static bool TryResolveAssetUri(Uri feedIndexUri, string rawAssetUrl, out Uri? resolvedUri)
    {
        resolvedUri = null;
        if (string.IsNullOrWhiteSpace(rawAssetUrl))
            return false;

        var trimmed = rawAssetUrl.Trim();
        Uri? candidate = null;
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var absUri))
        {
            if (MarketplaceFeedStore.TryValidateFeedUrl(absUri.AbsoluteUri, out var validated, out _))
                candidate = validated;
        }
        else if (Uri.TryCreate(feedIndexUri, trimmed, out var combined) &&
                 MarketplaceFeedStore.TryValidateFeedUrl(combined.AbsoluteUri, out var validatedCombined, out _))
        {
            candidate = validatedCombined;
        }

        if (candidate is null || !IsAllowedAssetTarget(feedIndexUri, candidate))
            return false;

        resolvedUri = candidate;
        return true;
    }

    private static bool IsAllowedAssetTarget(Uri sourceUri, Uri targetUri)
    {
        var sourceIsLocal = sourceUri.IsFile || IsLoopbackUri(sourceUri);
        if (!sourceIsLocal)
        {
            // Never allow remote HTTPS feeds to reference local files or loopback services.
            if (targetUri.IsFile || IsLoopbackUri(targetUri))
                return false;

            if (string.Equals(sourceUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(targetUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsLoopbackUri(Uri uri)
    {
        if (uri.IsLoopback)
            return true;

        var host = uri.Host;
        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(host, "::1", StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesSearchTerms(MarketplaceItem item, MarketplaceFeedConfig feed, string[] terms)
    {
        foreach (var term in terms)
        {
            var hit =
                (item.Name?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (item.Author?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (item.Description?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (item.License?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (item.Format?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (item.Subcategory?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (feed.Name?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (item.Tags is not null && item.Tags.Any(t => t.Contains(term, StringComparison.OrdinalIgnoreCase))) ||
                (item.BodyTypes is not null && item.BodyTypes.Any(b => b.Contains(term, StringComparison.OrdinalIgnoreCase)));
            if (!hit)
                return false;
        }

        return true;
    }

    private static MarketplaceIndex ParseIndex(string json)
    {
        var parsed = JsonSerializer.Deserialize<MarketplaceIndex>(json, JsonOptions)
            ?? throw new InvalidDataException("Feed index JSON was empty.");
        if (parsed.SchemaVersion < 1)
            throw new InvalidDataException($"Unsupported feed schema_version '{parsed.SchemaVersion}'.");
        return parsed;
    }

    private readonly record struct FetchTextResult(bool NotModified, string? Content, string? ETag);

    private async Task<FetchTextResult> ReadTextFromUriAsync(
        Uri uri,
        long maxBytes,
        string? cachedEtag,
        CancellationToken ct)
    {
        if (uri.IsFile)
        {
            var localPath = uri.LocalPath;
            if (!File.Exists(localPath))
                throw new FileNotFoundException($"Local feed file not found: {localPath}");
            var info = new FileInfo(localPath);
            if (info.Length > maxBytes)
                throw new InvalidDataException($"Feed file exceeds {maxBytes / (1024 * 1024)} MB size limit.");
            var text = await File.ReadAllTextAsync(localPath, Encoding.UTF8, ct).ConfigureAwait(false);
            return new FetchTextResult(false, text, null);
        }

        using var response = await SendGetWithSafeRedirectsAsync(uri, cachedEtag, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotModified)
            return new FetchTextResult(true, null, cachedEtag);

        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength is long contentLen && contentLen > maxBytes)
            throw new InvalidDataException($"Feed index exceeds {maxBytes / (1024 * 1024)} MB size limit.");

        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[16384];
        long total = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > maxBytes)
                throw new InvalidDataException($"Feed index exceeds {maxBytes / (1024 * 1024)} MB size limit.");
            ms.Write(buffer, 0, read);
        }

        var responseEtag = response.Headers.ETag?.ToString();
        return new FetchTextResult(false, Encoding.UTF8.GetString(ms.ToArray()), responseEtag);
    }

    private async Task DownloadToFileAsync(
        Uri uri,
        string destinationFile,
        long maxBytes,
        IProgress<double>? progress,
        CancellationToken ct)
    {
        if (uri.IsFile)
        {
            var localPath = uri.LocalPath;
            if (!File.Exists(localPath))
                throw new FileNotFoundException($"Local asset file not found: {localPath}");

            var info = new FileInfo(localPath);
            if (info.Length > maxBytes)
                throw new InvalidDataException($"Asset exceeds {maxBytes / (1024 * 1024)} MB size limit.");

            await using var src = File.OpenRead(localPath);
            await using var dst = File.Create(destinationFile);
            await CopyWithLimitAsync(src, dst, info.Length, maxBytes, progress, ct).ConfigureAwait(false);
            return;
        }

        using var response = await SendGetWithSafeRedirectsAsync(uri, null, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var expectedLength = response.Content.Headers.ContentLength;
        if (expectedLength is long len && len > maxBytes)
            throw new InvalidDataException($"Asset exceeds {maxBytes / (1024 * 1024)} MB size limit.");

        await using var netStream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var outStream = File.Create(destinationFile);
        await CopyWithLimitAsync(netStream, outStream, expectedLength, maxBytes, progress, ct).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> SendGetWithSafeRedirectsAsync(
        Uri initialUri,
        string? cachedEtag,
        CancellationToken ct)
    {
        const int maxRedirects = 5;
        var currentUri = initialUri;

        for (var hop = 0; hop <= maxRedirects; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
            if (hop == 0 &&
                !string.IsNullOrWhiteSpace(cachedEtag) &&
                EntityTagHeaderValue.TryParse(cachedEtag.Trim(), out var etagHeader))
            {
                request.Headers.IfNoneMatch.Add(etagHeader);
            }

            var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var code = (int)response.StatusCode;
            if (code is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is Uri location)
            {
                var nextUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
                response.Dispose();

                if (!MarketplaceFeedStore.TryValidateFeedUrl(nextUri.AbsoluteUri, out var validatedNext, out var err) ||
                    validatedNext is null ||
                    !IsAllowedAssetTarget(initialUri, validatedNext))
                {
                    throw new InvalidOperationException($"Blocked unsafe HTTP redirect to '{nextUri}': {err ?? "disallowed scheme or host"}.");
                }

                currentUri = validatedNext;
                continue;
            }

            return response;
        }

        throw new InvalidOperationException($"Too many HTTP redirects while fetching '{initialUri}'.");
    }

    private static async Task CopyWithLimitAsync(
        Stream source,
        Stream destination,
        long? expectedLength,
        long maxBytes,
        IProgress<double>? progress,
        CancellationToken ct)
    {
        var buffer = new byte[65536];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > maxBytes)
                throw new InvalidDataException($"Asset download exceeded {maxBytes / (1024 * 1024)} MB size limit.");

            await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            if (expectedLength is long len && len > 0)
                progress?.Report(Math.Clamp((double)total / len, 0.0, 0.99));
        }
    }

    private string GetCacheFilePath(string feedId)
        => Path.Combine(_cacheDirectory, $"{SanitizePathSegment(feedId)}.index.json");

    private string GetEtagFilePath(string feedId)
        => Path.Combine(_cacheDirectory, $"{SanitizePathSegment(feedId)}.etag");

    private string? ReadCachedEtag(string feedId)
    {
        try
        {
            var path = GetEtagFilePath(feedId);
            return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8).Trim() : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void WriteCachedIndex(string feedId, string json, string? etag)
    {
        try
        {
            Directory.CreateDirectory(_cacheDirectory);
            File.WriteAllText(GetCacheFilePath(feedId), json, Encoding.UTF8);
            var etagPath = GetEtagFilePath(feedId);
            if (!string.IsNullOrWhiteSpace(etag))
                File.WriteAllText(etagPath, etag.Trim(), Encoding.UTF8);
            else if (File.Exists(etagPath))
                File.Delete(etagPath);
        }
        catch (Exception)
        {
            // Ignore cache write errors.
        }
    }

    private bool TryReadCachedIndex(string feedId, out MarketplaceIndex? index)
    {
        index = null;
        try
        {
            var path = GetCacheFilePath(feedId);
            if (!File.Exists(path))
                return false;
            var json = File.ReadAllText(path, Encoding.UTF8);
            index = ParseIndex(json);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string ExtractFileName(Uri uri, MarketplaceItem item)
    {
        var fromUri = uri.IsFile
            ? Path.GetFileName(uri.LocalPath)
            : Path.GetFileName(Uri.UnescapeDataString(uri.AbsolutePath));

        if (!string.IsNullOrWhiteSpace(fromUri) && fromUri.Contains('.'))
            return fromUri;

        if (!string.IsNullOrWhiteSpace(item.Format))
            return $"asset.{item.Format.Trim().TrimStart('.')}";

        return fromUri;
    }

    private static string CategoryFolderName(MarketplaceCategory category) => category switch
    {
        MarketplaceCategory.Pack => "packs",
        MarketplaceCategory.Model => "models",
        MarketplaceCategory.Prop => "props",
        MarketplaceCategory.Scene => "scenes",
        MarketplaceCategory.Prefab => "prefabs",
        MarketplaceCategory.Animation => "animations",
        MarketplaceCategory.Shader => "shaders",
        MarketplaceCategory.Lut => "luts",
        MarketplaceCategory.Theme => "themes",
        MarketplaceCategory.Skybox => "skyboxes",
        MarketplaceCategory.Audio => "audio",
        _ => "packs"
    };

    private static string SanitizePathSegment(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.')
                sb.Append(ch);
            else
                sb.Append('_');
        }

        var cleaned = sb.ToString().Trim('.', '_');
        return string.IsNullOrEmpty(cleaned) ? "item" : cleaned;
    }

    private static void SafeDeleteFile(string path)
    {
        try
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
                File.Delete(path);
        }
        catch (Exception)
        {
            // Ignore cleanup failures.
        }
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
            _httpClient.Dispose();
    }
}
