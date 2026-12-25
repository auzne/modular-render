using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ModularRender.Core.Marketplace;
using ModularRender.Core.Native;
using ModularRender.Core.Physics;
using ModularRender.Core.Plugins;
using ModularRender.Mcp;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class SecurityHardeningTests : IDisposable
{
    private readonly string _tempRoot;

    public SecurityHardeningTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"mrender_sec_test_{Guid.NewGuid():N}");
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
    public void PluginCatalogManager_UninstallPlugin_RejectsPathTraversal()
    {
        var pluginsDir = Path.Combine(_tempRoot, "plugins");
        var victimDir = Path.Combine(_tempRoot, "victim");
        Directory.CreateDirectory(pluginsDir);
        Directory.CreateDirectory(victimDir);
        File.WriteAllText(Path.Combine(victimDir, "keep.txt"), "safe");

        var trustStore = new PluginTrustStore(Path.Combine(_tempRoot, "trust.json"));
        var catalog = new PluginCatalogManager(pluginsDir, trustStore);

        Assert.False(catalog.UninstallPlugin("../victim"));
        Assert.False(catalog.UninstallPlugin(victimDir));
        Assert.True(Directory.Exists(victimDir));
        Assert.True(File.Exists(Path.Combine(victimDir, "keep.txt")));
    }

    [Fact]
    public void PluginTrustStore_TrySetEnabled_RejectsNullOrWhitespaceId()
    {
        var trustStore = new PluginTrustStore(Path.Combine(_tempRoot, "trust.json"));
        var fp = new PluginFingerprint("abc", []);
        Assert.False(trustStore.TrySetEnabled("   ", fp, true));
    }

    [Fact]
    public void MarketplaceCatalogClient_TryResolveAssetUri_BlocksCrossSchemeLocalAndLoopback()
    {
        var remoteFeed = new Uri("https://example.org/community/index.json");

        Assert.False(MarketplaceCatalogClient.TryResolveAssetUri(remoteFeed, "file:///etc/passwd", out _));
        Assert.False(MarketplaceCatalogClient.TryResolveAssetUri(remoteFeed, "http://127.0.0.1:8080/secret", out _));
        Assert.False(MarketplaceCatalogClient.TryResolveAssetUri(remoteFeed, "http://localhost/secret", out _));
        Assert.False(MarketplaceCatalogClient.TryResolveAssetUri(remoteFeed, "http://example.org/downgrade.mrpack", out _));
        Assert.True(MarketplaceCatalogClient.TryResolveAssetUri(remoteFeed, "https://example.org/packs/demo.mrpack", out var ok));
        Assert.Equal("https://example.org/packs/demo.mrpack", ok?.AbsoluteUri);

        // Local file feeds may still resolve sibling local file assets.
        var localFeed = new Uri(Path.Combine(_tempRoot, "index.json"));
        Assert.True(MarketplaceCatalogClient.TryResolveAssetUri(localFeed, "packs/demo.mrpack", out var localAsset));
        Assert.True(localAsset?.IsFile);
    }

    [Fact]
    public async Task MarketplaceCatalogClient_NotModifiedWithMissingCache_RefetchesUnconditionally()
    {
        var feedStore = new MarketplaceFeedStore(Path.Combine(_tempRoot, "feeds.json"));
        var installedStore = new MarketplaceInstalledStore(Path.Combine(_tempRoot, "installed.json"));
        var cacheDir = Path.Combine(_tempRoot, "cache");
        var assetsDir = Path.Combine(_tempRoot, "assets");
        Directory.CreateDirectory(cacheDir);
        Directory.CreateDirectory(assetsDir);

        var feed = new MarketplaceFeedConfig
        {
            Id = "test-feed",
            Name = "Test Feed",
            IndexUrl = "https://example.org/index.json",
            Enabled = true
        };
        File.WriteAllText(Path.Combine(cacheDir, "test-feed.etag"), "\"v1\"");

        var calls = 0;
        using var handler = new StubHttpHandler(req =>
        {
            calls++;
            if (req.Headers.IfNoneMatch.Count > 0)
                return new HttpResponseMessage(HttpStatusCode.NotModified);

            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"schema_version\":2,\"items\":[]}", Encoding.UTF8, "application/json")
            };
            resp.Headers.ETag = new EntityTagHeaderValue("\"v2\"");
            return resp;
        });
        using var http = new HttpClient(handler);
        using var client = new MarketplaceCatalogClient(feedStore, installedStore, cacheDir, assetsDir, http);

        var result = await client.RefreshFeedAsync(feed);
        Assert.True(result.Success);
        Assert.False(result.FromCache);
        Assert.Equal(2, calls);
    }

    [Fact]
    public void BlenderAlembicBridge_BuildScript_DoesNotInterpolatePrefixInsideFString()
    {
        const string hostilePrefix = "{__import__('os').system('id')}_";
        var config = BlenderAlembicBridge.BuildAlembicConfig(10, hostilePrefix);
        var configJson = BlenderAlembicBridge.SerializeAlembicConfig(config);
        Assert.Equal(hostilePrefix, config.FilePrefix);
        Assert.DoesNotContain(hostilePrefix, BlenderAlembicBridge.GetAlembicToGlbSequenceScriptSource(), StringComparison.Ordinal);

        var script = BlenderAlembicBridge.BuildAlembicToGlbSequenceScript(10, hostilePrefix);
        Assert.Contains("f\"{file_prefix}{offset:06d}.glb\"", script, StringComparison.Ordinal);
        Assert.Contains("DEFAULT_CONFIG_JSON = ", script, StringComparison.Ordinal);
        Assert.Contains("file_prefix", configJson, StringComparison.Ordinal);
    }

    [Fact]
    public void McpToolkit_ApplyPrefab_EnforcesWorkspaceSandbox()
    {
        var workspace = Path.Combine(_tempRoot, "workspace");
        var outside = Path.Combine(_tempRoot, "outside");
        Directory.CreateDirectory(workspace);
        Directory.CreateDirectory(outside);

        var outsidePrefab = Path.Combine(outside, "escape.mrprefab.json");
        File.WriteAllText(outsidePrefab, "{}");

        var env = new ToolkitEnvironment(new ToolkitOptions { WorkspaceRoot = workspace, IncludeUserImportedPacks = false });
        var toolkit = new ModularRenderToolkit(env);

        Assert.Throws<UnauthorizedAccessException>(() =>
            toolkit.ApplyPrefab("demo.mrender", outsidePrefab));
    }

    [Fact]
    public void NativeModuleRuntime_RejectsOutOfBoundsBuffers()
    {
        Assert.False(NativeModuleRuntime.SphStep(IntPtr.Zero, null, 5));
        Assert.False(NativeModuleRuntime.LibavEncoderWriteRgba8(IntPtr.Zero, new byte[4], 100, out _));
        Assert.Equal(0, NativeModuleRuntime.SphCopyParticles(IntPtr.Zero, new float[2], 10));
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
