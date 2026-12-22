using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ModularRender.Core.Marketplace;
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
