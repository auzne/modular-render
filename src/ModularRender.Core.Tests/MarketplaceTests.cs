using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ModularRender.Core.Marketplace;
using ModularRender.Core.Packaging;
using ModularRender.Core.Settings;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class MarketplaceTests : IDisposable
{
    private readonly string _tempRoot;

    public MarketplaceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"mrender_marketplace_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
                Directory.Delete(_tempRoot, recursive: true);
        }
        catch (Exception)
        {
            // Ignore temp cleanup errors.
        }
    }

    [Fact]
    public void FeedStore_SeedsOfficialFeed_AndManagesCustomFeeds()
    {
        var storePath = Path.Combine(_tempRoot, "marketplace_feeds.json");
        var store = new MarketplaceFeedStore(storePath);

        Assert.Single(store.Feeds);
        Assert.Equal(MarketplaceFeedConfig.OfficialFeedId, store.Feeds[0].Id);
        Assert.True(store.Feeds[0].IsOfficial);
        Assert.True(store.Feeds[0].Enabled);

        // Cannot remove official feed, only disable it.
        Assert.False(store.Remove(MarketplaceFeedConfig.OfficialFeedId));
        Assert.True(store.SetEnabled(MarketplaceFeedConfig.OfficialFeedId, false));
        Assert.False(store.Feeds[0].Enabled);

        // Reject plain HTTP (non-localhost) URLs.
        Assert.False(store.TryAddCustomFeed("Insecure", "http://example.com/index.json", out _, out var err));
        Assert.NotNull(err);

        // Allow HTTPS and file:// URLs.
        Assert.True(store.TryAddCustomFeed("Studio Mirror", "https://assets.example.org/index.json", out var added, out _));
        Assert.NotNull(added);
        Assert.Equal(2, store.Feeds.Count);

        // Duplicate URL rejected.
        Assert.False(store.TryAddCustomFeed("Duplicate", "https://assets.example.org/index.json", out _, out _));

        // Persistence round-trip.
        var reloaded = new MarketplaceFeedStore(storePath);
        Assert.Equal(2, reloaded.Feeds.Count);
        Assert.False(reloaded.FindById(MarketplaceFeedConfig.OfficialFeedId)!.Enabled);
        Assert.NotNull(reloaded.FindById(added!.Id));

        // Remove custom feed succeeds.
        Assert.True(reloaded.Remove(added.Id));
        Assert.Single(reloaded.Feeds);
    }

    [Fact]
    public void ArchiveValidator_RejectsBadChecksum_ExecutableHeaders_AndZipTraversal()
    {
        // 1. Valid glb passes.
        var validGlb = Path.Combine(_tempRoot, "hero.glb");
        File.WriteAllBytes(validGlb, [0x67, 0x6C, 0x54, 0x46, 0x02, 0x00, 0x00, 0x00, 0x0C, 0x00, 0x00, 0x00]);
        var validSha = MarketplaceArchiveValidator.ComputeFileSha256(validGlb);

        Assert.Empty(MarketplaceArchiveValidator.ValidateDownloadedFile(validGlb, "hero.glb", MarketplaceCategory.Model, validSha));

        // 2. Checksum mismatch rejected.
        var mismatchErrors = MarketplaceArchiveValidator.ValidateDownloadedFile(
            validGlb,
            "hero.glb",
            MarketplaceCategory.Model,
            new string('0', 64));
        Assert.Contains(mismatchErrors, e => e.Contains("SHA-256", StringComparison.OrdinalIgnoreCase));

        // 3. Disguised ELF binary rejected.
        var fakeGlb = Path.Combine(_tempRoot, "elf.glb");
        File.WriteAllBytes(fakeGlb, [0x7F, (byte)'E', (byte)'L', (byte)'F', 0x02, 0x01, 0x01, 0x00]);
        var fakeSha = MarketplaceArchiveValidator.ComputeFileSha256(fakeGlb);
        var elfErrors = MarketplaceArchiveValidator.ValidateDownloadedFile(fakeGlb, "elf.glb", MarketplaceCategory.Model, fakeSha);
        Assert.Contains(elfErrors, e => e.Contains("ELF", StringComparison.OrdinalIgnoreCase));

        // 4. Executable extension rejected.
        var exeErrors = MarketplaceArchiveValidator.ValidateDownloadedFile(validGlb, "tool.exe", MarketplaceCategory.Pack, validSha);
        Assert.Contains(exeErrors, e => e.Contains("Blocked executable", StringComparison.OrdinalIgnoreCase));

        // 5. ZIP path traversal rejected.
        var badZip = Path.Combine(_tempRoot, "bad.mrpack");
        using (var zf = ZipFile.Open(badZip, ZipArchiveMode.Create))
        {
            var m = zf.CreateEntry("manifest.json");
            using (var w = new StreamWriter(m.Open()))
                w.Write("{\"pack_id\":\"x\",\"name\":\"X\",\"animations\":[{}]}");
            var evil = zf.CreateEntry("../escape.glb");
            using (var s = evil.Open())
                s.Write([0x67, 0x6C, 0x54, 0x46, 0x02, 0x00, 0x00, 0x00]);
        }
        var badZipSha = MarketplaceArchiveValidator.ComputeFileSha256(badZip);
        var zipErrors = MarketplaceArchiveValidator.ValidateDownloadedFile(badZip, "bad.mrpack", MarketplaceCategory.Pack, badZipSha);
        Assert.Contains(zipErrors, e => e.Contains("traversal", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task CatalogClient_LocalFileFeed_SearchInstallUpdateAndUninstall()
    {
        var feedDir = Path.Combine(_tempRoot, "local_feed");
        Directory.CreateDirectory(feedDir);

        // Create v1.0.0 .mrpack
        var packPath = Path.Combine(feedDir, "dance_pack.mrpack");
        CreateValidMrpack(packPath, "alice_dance", "Dance Pack", "1.0.0");
        var shaV1 = MarketplaceArchiveValidator.ComputeFileSha256(packPath);
        var sizeV1 = new FileInfo(packPath).Length;

        var indexPath = Path.Combine(feedDir, "index.json");
        WriteFeedIndex(indexPath, "alice/packs/dance", "Dance Pack", "1.0.0", "dance_pack.mrpack", shaV1, sizeV1, license: null);

        var feedStore = new MarketplaceFeedStore(Path.Combine(_tempRoot, "feeds.json"));
        feedStore.SetEnabled(MarketplaceFeedConfig.OfficialFeedId, false);
        Assert.True(feedStore.TryAddCustomFeed("Local Test Feed", new Uri(indexPath).AbsoluteUri, out var customFeed, out _));

        var installedStore = new MarketplaceInstalledStore(Path.Combine(_tempRoot, "installed.json"));
        using var client = new MarketplaceCatalogClient(
            feedStore,
            installedStore,
            Path.Combine(_tempRoot, "cache"),
            Path.Combine(_tempRoot, "assets"));

        var refreshResults = await client.RefreshAllEnabledFeedsAsync();
        Assert.Single(refreshResults);
        Assert.True(refreshResults[0].Success);

        var found = client.Search(new MarketplaceSearchQuery { Text = "dance", Category = MarketplaceCategory.Pack });
        Assert.Single(found);
        Assert.Equal(MarketplaceItemState.NotInstalled, found[0].State);
        Assert.Null(found[0].Item.License); // Unspecified license is valid

        // Install v1.0.0
        var installRes = await client.DownloadAndInstallAsync(found[0]);
        Assert.True(installRes.Success, installRes.ErrorMessage);
        Assert.NotNull(installRes.Record);
        Assert.True(File.Exists(installRes.Record!.LocalPath));

        var afterInstall = client.Search();
        Assert.Single(afterInstall);
        Assert.Equal(MarketplaceItemState.Installed, afterInstall[0].State);

        // Publish v1.1.0 in feed and verify update detection
        CreateValidMrpack(packPath, "alice_dance", "Dance Pack", "1.1.0");
        var shaV2 = MarketplaceArchiveValidator.ComputeFileSha256(packPath);
        var sizeV2 = new FileInfo(packPath).Length;
        WriteFeedIndex(indexPath, "alice/packs/dance", "Dance Pack", "1.1.0", "dance_pack.mrpack", shaV2, sizeV2, license: "CC-BY-4.0");

        await client.RefreshAllEnabledFeedsAsync();
        var updates = client.Search(new MarketplaceSearchQuery { StateFilter = MarketplaceItemState.UpdateAvailable });
        Assert.Single(updates);
        Assert.Equal("1.1.0", updates[0].Item.Version);

        // Apply update
        var updateRes = await client.DownloadAndInstallAsync(updates[0]);
        Assert.True(updateRes.Success, updateRes.ErrorMessage);
        Assert.Equal("1.1.0", updateRes.Record!.InstalledVersion);
        Assert.Equal(MarketplaceItemState.Installed, client.Search().Single().State);

        // Uninstall
        var localPath = updateRes.Record.LocalPath;
        Assert.True(client.Uninstall(customFeed!.Id, "alice/packs/dance", out var removed));
        Assert.NotNull(removed);
        Assert.False(File.Exists(localPath));
        Assert.Equal(MarketplaceItemState.NotInstalled, client.Search().Single().State);
    }

    [Fact]
    public async Task CatalogClient_GroupsAuthorsComputesCategoryCountsAndValidatesExpandedFormats()
    {
        var feedDir = Path.Combine(_tempRoot, "multi_author_feed");
        Directory.CreateDirectory(feedDir);

        var shaderPath = Path.Combine(feedDir, "rim.gdshader");
        File.WriteAllText(shaderPath, "shader_type spatial;\nvoid fragment() {}\n");
        var shaderSha = MarketplaceArchiveValidator.ComputeFileSha256(shaderPath);

        var lutPath = Path.Combine(feedDir, "warm.cube");
        File.WriteAllText(lutPath, "LUT_1D_SIZE 2\n0 0 0\n1 1 1\n");
        var lutSha = MarketplaceArchiveValidator.ComputeFileSha256(lutPath);

        var prefabPath = Path.Combine(feedDir, "chair.mrprefab.json");
        File.WriteAllText(prefabPath, "{\"prefab_id\":\"chair\",\"name\":\"Chair\"}");
        var prefabSha = MarketplaceArchiveValidator.ComputeFileSha256(prefabPath);

        var indexPath = Path.Combine(feedDir, "index.json");
        var doc = new
        {
            schema_version = 1,
            feed_id = "multi_feed",
            name = "Multi Author Feed",
            updated_utc = "2026-12-23T12:00:00Z",
            authors = new[]
            {
                new { author = "alice", display_name = "Alice Studio", bio = "Shaders & LUTs", item_count = 2 },
                new { author = "bob", display_name = "Bob Props", bio = "Furniture", item_count = 1 }
            },
            items = new object[]
            {
                new
                {
                    id = "alice/shaders/rim",
                    author = "alice",
                    category = "shader",
                    name = "Rim Glow Shader",
                    version = "1.0.0",
                    format = "gdshader",
                    download_url = "rim.gdshader",
                    sha256 = shaderSha,
                    size_bytes = new FileInfo(shaderPath).Length
                },
                new
                {
                    id = "alice/luts/warm",
                    author = "alice",
                    category = "lut",
                    name = "Warm Cinema LUT",
                    version = "1.0.0",
                    format = "cube",
                    download_url = "warm.cube",
                    sha256 = lutSha,
                    size_bytes = new FileInfo(lutPath).Length
                },
                new
                {
                    id = "bob/props/chair",
                    author = "bob",
                    category = "prop",
                    subcategory = "furniture",
                    name = "Studio Chair",
                    version = "1.0.0",
                    format = "mrprefab.json",
                    download_url = "chair.mrprefab.json",
                    sha256 = prefabSha,
                    size_bytes = new FileInfo(prefabPath).Length
                }
            }
        };
        File.WriteAllText(indexPath, JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true }));

        var feedStore = new MarketplaceFeedStore(Path.Combine(_tempRoot, "feeds_multi.json"));
        feedStore.SetEnabled(MarketplaceFeedConfig.OfficialFeedId, false);
        Assert.True(feedStore.TryAddCustomFeed("Multi", new Uri(indexPath).AbsoluteUri, out _, out _));

        using var client = new MarketplaceCatalogClient(
            feedStore,
            new MarketplaceInstalledStore(Path.Combine(_tempRoot, "installed_multi.json")),
            Path.Combine(_tempRoot, "cache_multi"),
            Path.Combine(_tempRoot, "assets_multi"));

        await client.RefreshAllEnabledFeedsAsync();

        // Author grouping & Orange author-only filter
        var allAuthors = client.GetAuthors();
        Assert.Equal(2, allAuthors.Count);
        Assert.Equal("Alice Studio", allAuthors[0].DisplayName);
        Assert.Equal(2, allAuthors[0].ItemCount);
        Assert.Equal("Bob Props", allAuthors[1].DisplayName);
        Assert.Equal(1, allAuthors[1].ItemCount);

        var filteredAuthors = client.GetAuthors(authorNameFilter: "bob");
        Assert.Single(filteredAuthors);
        Assert.Equal("bob", filteredAuthors[0].Author);

        // Per-author category counts (Green bar)
        var aliceCounts = client.GetCategoryCounts(new MarketplaceSearchQuery { Author = "alice" });
        Assert.Equal(2, aliceCounts.Count);
        Assert.Equal(1, aliceCounts[MarketplaceCategory.Shader]);
        Assert.Equal(1, aliceCounts[MarketplaceCategory.Lut]);
        Assert.False(aliceCounts.ContainsKey(MarketplaceCategory.Prop));

        // Author-filtered search vs Global search across all authors
        var bobItems = client.Search(new MarketplaceSearchQuery { Author = "bob" });
        Assert.Single(bobItems);
        Assert.Equal(MarketplaceCategory.Prop, bobItems[0].Category);
        Assert.Equal("furniture", bobItems[0].Item.Subcategory);

        var globalChair = client.Search(new MarketplaceSearchQuery { Text = "furniture" });
        Assert.Single(globalChair);
        Assert.Equal("bob/props/chair", globalChair[0].Item.Id);

        // Install a shader and verify installed count updates per author
        var shaderEntry = client.Search(new MarketplaceSearchQuery { Category = MarketplaceCategory.Shader }).Single();
        var installRes = await client.DownloadAndInstallAsync(shaderEntry);
        Assert.True(installRes.Success, installRes.ErrorMessage);

        var updatedAlice = client.GetAuthors(authorNameFilter: "alice").Single();
        Assert.Equal(1, updatedAlice.InstalledCount);
    }

    [Fact]
    public async Task CatalogClient_ResolvesTransitiveDependenciesHandlesCyclesAndBatchInstalls()
    {
        var feedDir = Path.Combine(_tempRoot, "deps_feed");
        Directory.CreateDirectory(feedDir);

        var packA = Path.Combine(feedDir, "base.mrpack");
        CreateValidMrpack(packA, "base_pack", "Base Pack", "1.0.0");
        var shaA = MarketplaceArchiveValidator.ComputeFileSha256(packA);

        var packB = Path.Combine(feedDir, "addon.mrpack");
        CreateValidMrpack(packB, "addon_pack", "Addon Pack", "1.0.0");
        var shaB = MarketplaceArchiveValidator.ComputeFileSha256(packB);

        var prefabPath = Path.Combine(feedDir, "scene.mrprefab.json");
        File.WriteAllText(prefabPath, "{\"prefab_id\":\"s\",\"name\":\"Demo Prefab\"}");
        var shaPrefab = MarketplaceArchiveValidator.ComputeFileSha256(prefabPath);

        var indexPath = Path.Combine(feedDir, "index.json");
        var doc = new
        {
            schema_version = 1,
            feed_id = "deps_test",
            name = "Deps Feed",
            items = new object[]
            {
                new
                {
                    id = "alice/packs/base",
                    author = "alice",
                    category = "pack",
                    name = "Base Pack",
                    version = "1.0.0",
                    format = "mrpack",
                    dependencies = new[] { "alice/packs/addon" }, // intentional cycle with addon -> base
                    download_url = "base.mrpack",
                    sha256 = shaA,
                    size_bytes = new FileInfo(packA).Length
                },
                new
                {
                    id = "alice/packs/addon",
                    author = "alice",
                    category = "pack",
                    name = "Addon Pack",
                    version = "1.0.0",
                    format = "mrpack",
                    dependencies = new[] { "alice/packs/base" },
                    download_url = "addon.mrpack",
                    sha256 = shaB,
                    size_bytes = new FileInfo(packB).Length
                },
                new
                {
                    id = "alice/prefabs/demo",
                    author = "alice",
                    category = "prefab",
                    name = "Demo Prefab",
                    version = "1.0.0",
                    format = "mrprefab.json",
                    dependencies = new[] { "alice/packs/addon", "unknown/packs/missing" },
                    download_url = "scene.mrprefab.json",
                    sha256 = shaPrefab,
                    size_bytes = new FileInfo(prefabPath).Length
                }
            }
        };
        File.WriteAllText(indexPath, JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true }));

        var feedStore = new MarketplaceFeedStore(Path.Combine(_tempRoot, "feeds_deps.json"));
        feedStore.SetEnabled(MarketplaceFeedConfig.OfficialFeedId, false);
        Assert.True(feedStore.TryAddCustomFeed("Deps", new Uri(indexPath).AbsoluteUri, out _, out _));

        using var client = new MarketplaceCatalogClient(
            feedStore,
            new MarketplaceInstalledStore(Path.Combine(_tempRoot, "installed_deps.json")),
            Path.Combine(_tempRoot, "cache_deps"),
            Path.Combine(_tempRoot, "assets_deps"));

        await client.RefreshAllEnabledFeedsAsync();

        var demoEntry = client.Search(new MarketplaceSearchQuery { Category = MarketplaceCategory.Prefab }).Single();
        var plan = client.ResolveDependencies(demoEntry);

        Assert.True(plan.HasWarnings);
        Assert.Equal(2, plan.MissingDependencies.Count);
        // Base is a prerequisite of Addon, so Base comes first.
        Assert.Equal("alice/packs/base", plan.MissingDependencies[0].Item.Id);
        Assert.Equal("alice/packs/addon", plan.MissingDependencies[1].Item.Id);
        Assert.Single(plan.UnresolvedDependencyIds);
        Assert.Equal("unknown/packs/missing", plan.UnresolvedDependencyIds[0]);

        // Batch install prerequisites + target
        var batch = plan.MissingDependencies.Append(demoEntry).ToList();
        var batchRes = await client.DownloadAndInstallBatchAsync(batch);
        Assert.True(batchRes.Success, batchRes.ErrorMessage);
        Assert.Equal(3, batchRes.InstalledRecords.Count);

        // Once base & addon are installed, MissingDependencies is empty (only unresolved remains).
        var afterPlan = client.ResolveDependencies(client.Search(new MarketplaceSearchQuery { Category = MarketplaceCategory.Prefab }).Single());
        Assert.Empty(afterPlan.MissingDependencies);
        Assert.Single(afterPlan.UnresolvedDependencyIds);
    }

    [Fact]
    public async Task CatalogClient_FiltersNsfwByDefaultSupportsSortingAndUserPackTogglePersists()
    {
        // AppSettings disables NSFW community content by default.
        Assert.False(AppSettings.Defaults.ShowNsfwCommunityContent);

        // UserPackLibrary persists Enabled toggle cleanly.
        var packStorePath = Path.Combine(_tempRoot, "imported_packs.json");
        var packLib = new UserPackLibrary(packStorePath);
        var rec = packLib.Upsert(Path.Combine(_tempRoot, "demo.mrpack"), "demo_pack", "Demo Pack");
        Assert.True(rec.Enabled);
        Assert.True(packLib.SetEnabled(rec.Id, false));
        var reloadedPacks = new UserPackLibrary(packStorePath);
        Assert.False(reloadedPacks.Entries[0].Enabled);
        Assert.True(reloadedPacks.SetEnabled(rec.Id, true));
        Assert.True(new UserPackLibrary(packStorePath).Entries[0].Enabled);

        // Marketplace NSFW filtering + schema_version 2 + sort orders.
        var feedDir = Path.Combine(_tempRoot, "nsfw_sort_feed");
        Directory.CreateDirectory(feedDir);
        var glb = Path.Combine(feedDir, "a.glb");
        File.WriteAllBytes(glb, [0x67, 0x6C, 0x54, 0x46, 0x02, 0x00, 0x00, 0x00, 0x0C, 0x00, 0x00, 0x00]);
        var sha = MarketplaceArchiveValidator.ComputeFileSha256(glb);

        var indexPath = Path.Combine(feedDir, "index.json");
        var doc = new
        {
            schema_version = 2,
            feed_id = "v2_test",
            name = "V2 Feed",
            stats = new { total_items = 3, total_authors = 2, nsfw_items = 1, total_size_bytes = 3500L },
            items = new object[]
            {
                new
                {
                    id = "alice/models/alpha",
                    author = "alice",
                    category = "model",
                    name = "Alpha SFW",
                    version = "1.0.0",
                    format = "glb",
                    nsfw = false,
                    download_url = "a.glb",
                    sha256 = sha,
                    size_bytes = 1000L,
                    updated_utc = "2026-12-20T00:00:00Z"
                },
                new
                {
                    id = "alice/models/zeta",
                    author = "alice",
                    category = "model",
                    name = "Zeta SFW",
                    version = "1.0.0",
                    format = "glb",
                    nsfw = false,
                    download_url = "a.glb",
                    sha256 = sha,
                    size_bytes = 500L,
                    updated_utc = "2026-12-24T12:00:00Z"
                },
                new
                {
                    id = "bob/models/mature",
                    author = "bob",
                    category = "model",
                    name = "Mature Asset",
                    version = "1.0.0",
                    format = "glb",
                    nsfw = true,
                    content_warnings = new[] { "nudity" },
                    download_url = "a.glb",
                    sha256 = sha,
                    size_bytes = 2000L,
                    updated_utc = "2026-12-23T00:00:00Z"
                }
            }
        };
        File.WriteAllText(indexPath, JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true }));

        var feedStore = new MarketplaceFeedStore(Path.Combine(_tempRoot, "feeds_nsfw.json"));
        feedStore.SetEnabled(MarketplaceFeedConfig.OfficialFeedId, false);
        Assert.True(feedStore.TryAddCustomFeed("V2", new Uri(indexPath).AbsoluteUri, out _, out _));

        using var client = new MarketplaceCatalogClient(
            feedStore,
            new MarketplaceInstalledStore(Path.Combine(_tempRoot, "installed_nsfw.json")),
            Path.Combine(_tempRoot, "cache_nsfw"),
            Path.Combine(_tempRoot, "assets_nsfw"));

        await client.RefreshAllEnabledFeedsAsync();

        // Default (IncludeNsfw = false): Bob (NSFW-only author) and Mature Asset are hidden.
        var sfwItems = client.Search();
        Assert.Equal(2, sfwItems.Count);
        Assert.DoesNotContain(sfwItems, e => e.Item.Nsfw);
        var sfwAuthors = client.GetAuthors(includeNsfw: false);
        Assert.Single(sfwAuthors);
        Assert.Equal("alice", sfwAuthors[0].Author);

        // Opt-in (IncludeNsfw = true): all 3 items and both authors visible.
        var allItems = client.Search(new MarketplaceSearchQuery { IncludeNsfw = true });
        Assert.Equal(3, allItems.Count);
        Assert.Equal(2, client.GetAuthors(includeNsfw: true).Count);
        var nsfwItem = Assert.Single(allItems, e => e.Item.Nsfw);
        Assert.Equal(["nudity"], nsfwItem.Item.ContentWarnings);

        // Sort orders: RecentlyUpdated, SmallestFirst, LargestFirst
        var byRecent = client.Search(new MarketplaceSearchQuery { IncludeNsfw = true, SortOrder = MarketplaceSortOrder.RecentlyUpdated });
        Assert.Equal("alice/models/zeta", byRecent[0].Item.Id);
        Assert.Equal("bob/models/mature", byRecent[1].Item.Id);

        var bySmall = client.Search(new MarketplaceSearchQuery { IncludeNsfw = true, SortOrder = MarketplaceSortOrder.SmallestFirst });
        Assert.Equal("alice/models/zeta", bySmall[0].Item.Id);

        var byLarge = client.Search(new MarketplaceSearchQuery { IncludeNsfw = true, SortOrder = MarketplaceSortOrder.LargestFirst });
        Assert.Equal("bob/models/mature", byLarge[0].Item.Id);
    }

    private static void CreateValidMrpack(string outputPath, string packId, string name, string version)
    {
        if (File.Exists(outputPath))
            File.Delete(outputPath);

        var manifest = JsonSerializer.Serialize(new
        {
            schema_version = 1,
            pack_id = packId,
            name,
            version,
            animations = new[]
            {
                new { group_id = "dance", animation_id = "spin", display_name = "Spin" }
            }
        });

        using var zf = ZipFile.Open(outputPath, ZipArchiveMode.Create);
        var m = zf.CreateEntry("manifest.json");
        using (var w = new StreamWriter(m.Open()))
            w.Write(manifest);
        var clip = zf.CreateEntry("clips/spin.glb");
        using (var s = clip.Open())
            s.Write([0x67, 0x6C, 0x54, 0x46, 0x02, 0x00, 0x00, 0x00, 0x0C, 0x00, 0x00, 0x00]);
    }

    private static void WriteFeedIndex(
        string indexPath,
        string id,
        string name,
        string version,
        string relativeDownloadUrl,
        string sha256,
        long sizeBytes,
        string? license)
    {
        var doc = new
        {
            schema_version = 1,
            feed_id = "local_test",
            name = "Local Test Feed",
            updated_utc = "2026-12-22T22:00:00Z",
            items = new[]
            {
                new
                {
                    id,
                    author = "alice",
                    category = "pack",
                    name,
                    description = "Synthetic test pack",
                    version,
                    license,
                    format = "mrpack",
                    tags = new[] { "dance", "test" },
                    body_types = new[] { "humanoid" },
                    download_url = relativeDownloadUrl,
                    sha256,
                    size_bytes = sizeBytes
                }
            }
        };

        File.WriteAllText(indexPath, JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true }));
    }
}
