using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using ModularRender.Core.Commands;
using ModularRender.Core.Plugins;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

/// <summary>
/// Public test C# plugin class loaded dynamically via <see cref="PluginHostRuntime"/>'s collectible ALC.
/// </summary>
public sealed class TestDynamicCSharpPlugin : ModularRenderPluginBase
{
    public bool WasInitialized { get; private set; }
    public bool WasShutDown { get; private set; }

    public override void Initialize(IPluginHostContext host)
    {
        base.Initialize(host);
        WasInitialized = true;
    }

    public override void Shutdown()
    {
        WasShutDown = true;
        base.Shutdown();
    }

    public override IReadOnlyList<PluginActionDefinition> GetActions() =>
    [
        new PluginActionDefinition
        {
            Id = "ping",
            Title = "Ping C# Plugin",
            Description = "Returns a greeting from compiled C# code."
        },
        new PluginActionDefinition
        {
            Id = "throw_error",
            Title = "Trigger Fault",
            Description = "Throws an exception to verify host isolation."
        }
    ];

    public override IReadOnlyList<PluginPanelDefinition> GetPanels() =>
    [
        new PluginPanelDefinition
        {
            Id = "csharp_win",
            Title = "C# Tool Window",
            Kind = PluginPanelKind.FloatingWindow
        }
    ];

    public override PluginActionResult ExecuteAction(string actionId, PluginActionContext context)
    {
        if (actionId == "ping")
            return PluginActionResult.Ok($"pong:{context.PluginId}:{context.Project?.Name ?? "none"}");

        if (actionId == "throw_error")
            throw new InvalidOperationException("Simulated plugin fault.");

        return base.ExecuteAction(actionId, context);
    }

    public override PluginPanelViewModel? BuildPanelView(string panelId, PluginPanelContext context)
    {
        if (panelId != "csharp_win")
            return null;

        return new PluginPanelViewModel(
            panelId,
            "C# Tool Window",
            [
                new PluginWidgetDefinition
                {
                    Id = "lbl",
                    Kind = PluginWidgetKind.Label,
                    Label = "Hello from C#"
                }
            ],
            statusText: "Ready");
    }
}

public sealed class PluginSystemTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _pluginsDir;
    private readonly string _trustFile;

    public PluginSystemTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"mr_plugin_tests_{Guid.NewGuid():N}");
        _pluginsDir = Path.Combine(_tempRoot, "plugins");
        _trustFile = Path.Combine(_tempRoot, "plugin_trust.json");
        Directory.CreateDirectory(_pluginsDir);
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
            // Ignore temp cleanup races.
        }
    }

    [Fact]
    public void ManifestValidation_RejectsInvalidIdsDuplicatesAndPathTraversal()
    {
        var invalidIdJson = """
            {
              "schema_version": 1,
              "id": "../escape",
              "name": "Bad Plugin",
              "version": "1.0.0"
            }
            """;
        var res1 = PluginCatalogManager.ParseManifest(invalidIdJson);
        Assert.False(res1.IsValid);
        Assert.NotEmpty(res1.Errors);

        var traversalAssemblyJson = """
            {
              "schema_version": 1,
              "id": "safe-id",
              "name": "Bad Assembly Path",
              "version": "1.0.0",
              "entry_assembly": "../../evil.dll"
            }
            """;
        var res2 = PluginCatalogManager.ParseManifest(traversalAssemblyJson);
        Assert.False(res2.IsValid);
        Assert.Contains(res2.Errors, e => e.Contains("entry_assembly", StringComparison.OrdinalIgnoreCase));

        var duplicateActionJson = """
            {
              "schema_version": 1,
              "id": "dup-actions",
              "name": "Duplicate Actions",
              "version": "1.0.0",
              "actions": [
                { "id": "a1", "title": "First" },
                { "id": "a1", "title": "Second" }
              ]
            }
            """;
        var res3 = PluginCatalogManager.ParseManifest(duplicateActionJson);
        Assert.False(res3.IsValid);
        Assert.Contains(res3.Errors, e => e.Contains("Duplicate action id", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void OptInTrustModel_NewPluginStartsUntrustedAndAutoDisablesWhenModifiedOnDisk()
    {
        var trustStore = new PluginTrustStore(_trustFile);
        var catalog = new PluginCatalogManager(_pluginsDir, trustStore);
        var runtime = new PluginHostRuntime(catalog, CreateHostContext);

        // 1. Create sample plugin -> must start Untrusted & NOT loaded
        var created = catalog.CreateSamplePlugin("director-notes");
        Assert.True(created.Succeeded);
        Assert.NotNull(created.Plugin);
        Assert.Equal(PluginTrustState.Untrusted, created.Plugin!.TrustState);
        Assert.False(created.Plugin.CanLoad);

        runtime.ReloadAll();
        Assert.Empty(runtime.LoadedPlugins);

        // 2. Enabling without trusting must fail
        Assert.False(trustStore.TrySetEnabled("director-notes", created.Plugin.Fingerprint, enabled: true));
        runtime.ReloadAll();
        Assert.Empty(runtime.LoadedPlugins);

        // 3. Explicitly trust & enable -> now loads cleanly
        trustStore.TrustPlugin(created.Plugin.Manifest!, created.Plugin.Fingerprint, enableImmediately: true);
        runtime.ReloadAll();
        Assert.Single(runtime.LoadedPlugins);
        Assert.NotEmpty(runtime.GetActiveActions());
        Assert.NotEmpty(runtime.GetActivePanels());
        Assert.NotEmpty(runtime.GetInspectorPropertiesForTarget(PluginInspectorTargetKind.Character));

        // 4. Modify a file inside the plugin directory -> SHA-256 changes -> auto-disabled!
        File.WriteAllText(Path.Combine(created.Plugin.DirectoryPath, "tampered.txt"), "injected");
        var afterTamper = runtime.ReloadAll();
        Assert.Empty(runtime.LoadedPlugins);
        var tamperedPlugin = Assert.Single(afterTamper);
        Assert.Equal(PluginTrustState.FingerprintChanged, tamperedPlugin.TrustState);
        Assert.False(trustStore.TrySetEnabled("director-notes", tamperedPlugin.Fingerprint, enabled: true));

        // 5. Re-review & re-trust updated fingerprint -> loads again
        trustStore.TrustPlugin(tamperedPlugin.Manifest!, tamperedPlugin.Fingerprint, enableImmediately: true);
        runtime.ReloadAll();
        Assert.Single(runtime.LoadedPlugins);

        // 6. Revoke trust -> disabled and unloaded
        Assert.True(trustStore.RevokeTrust("director-notes"));
        var afterRevoke = runtime.ReloadAll();
        Assert.Empty(runtime.LoadedPlugins);
        Assert.Equal(PluginTrustState.Untrusted, Assert.Single(afterRevoke).TrustState);
    }

    [Fact]
    public void DeclarativePlugin_ExecutesActionsUpdatesPanelAndRespectsUndoRedo()
    {
        var trustStore = new PluginTrustStore(_trustFile);
        var catalog = new PluginCatalogManager(_pluginsDir, trustStore);
        var runtime = new PluginHostRuntime(catalog, CreateHostContext);

        var created = catalog.CreateSamplePlugin("sample-director-notes");
        Assert.True(created.Succeeded);
        trustStore.TrustPlugin(created.Plugin!.Manifest!, created.Plugin.Fingerprint, enableImmediately: true);
        runtime.ReloadAll();

        var project = new SceneProject("proj_1", "Test Scene");
        var history = new CommandHistory();

        var panelCtx = new PluginPanelContext
        {
            PluginId = "sample-director-notes",
            PanelId = "director_notes_dock",
            Project = project,
            CommandHistory = history,
            PlayheadTimeSeconds = 2.5f
        };
        runtime.NotifyPanelWidgetChanged("sample-director-notes", "director_notes_dock", "note_text", "Hero close-up", panelCtx);

        var vm = runtime.BuildPanelView("sample-director-notes", "director_notes_dock", panelCtx);
        Assert.NotNull(vm);
        Assert.Contains(vm!.Widgets, w => w.Id == "note_text" && w.Value == "Hero close-up");

        var actionCtx = new PluginActionContext
        {
            PluginId = "sample-director-notes",
            Project = project,
            CommandHistory = history,
            PlayheadTimeSeconds = 2.5f,
            WidgetValues = new Dictionary<string, string> { ["note_text"] = "Hero close-up" }
        };
        var result = runtime.ExecuteAction("sample-director-notes", "add_director_note_marker", actionCtx);
        Assert.True(result.Succeeded);
        Assert.True(result.RequestWorkspaceRefresh);
        Assert.Single(project.TimelineMarkers);
        Assert.Equal("Note: Hero close-up", project.TimelineMarkers[0].Label);
        Assert.Equal(2.5f, project.TimelineMarkers[0].TimeSeconds, precision: 3);

        // Undo removes the marker added by the plugin
        history.Undo();
        Assert.Empty(project.TimelineMarkers);
        history.Redo();
        Assert.Single(project.TimelineMarkers);
    }

    [Fact]
    public void ArchiveInstall_RejectsZipSlipAndInstallsValidArchiveUntrusted()
    {
        var trustStore = new PluginTrustStore(_trustFile);
        var catalog = new PluginCatalogManager(_pluginsDir, trustStore);

        // 1. Zip-slip malicious archive must be rejected
        var maliciousZip = Path.Combine(_tempRoot, "evil.mrplugin");
        using (var zip = ZipFile.Open(maliciousZip, ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("../escape.txt");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("evil");
        }

        var badResult = catalog.InstallFromArchive(maliciousZip);
        Assert.False(badResult.Succeeded);
        Assert.Contains(badResult.Errors, e => e.Contains("path traversal", StringComparison.OrdinalIgnoreCase));

        // 2. Valid archive installs cleanly, strictly Untrusted
        var validZip = Path.Combine(_tempRoot, "valid.mrplugin");
        using (var zip = ZipFile.Open(validZip, ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("my-plugin/plugin.json");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("""
                {
                  "schema_version": 1,
                  "id": "my-zip-plugin",
                  "name": "Zip Plugin",
                  "version": "1.2.0",
                  "capabilities": ["actions.command_palette"]
                }
                """);
        }

        var okResult = catalog.InstallFromArchive(validZip);
        Assert.True(okResult.Succeeded);
        Assert.NotNull(okResult.Plugin);
        Assert.Equal("my-zip-plugin", okResult.Plugin!.PluginId);
        Assert.Equal(PluginTrustState.Untrusted, okResult.Plugin.TrustState);
        Assert.True(catalog.UninstallPlugin("my-zip-plugin"));
        Assert.Empty(catalog.DiscoverPlugins());
    }

    [Fact]
    public void CSharpAssemblyPlugin_LoadsInCollectibleAlcIsolatesExceptionsAndUnloads()
    {
        var trustStore = new PluginTrustStore(_trustFile);
        var catalog = new PluginCatalogManager(_pluginsDir, trustStore);
        var runtime = new PluginHostRuntime(catalog, CreateHostContext);

        // Package the test assembly itself as a plugin DLL with explicit entry_type
        var testDllPath = typeof(TestDynamicCSharpPlugin).Assembly.Location;
        var dllFileName = Path.GetFileName(testDllPath);
        var pluginDir = Path.Combine(_pluginsDir, "csharp-demo");
        Directory.CreateDirectory(pluginDir);
        File.Copy(testDllPath, Path.Combine(pluginDir, dllFileName), overwrite: true);

        var manifestJson = $$"""
            {
              "schema_version": 1,
              "id": "csharp-demo",
              "name": "C# Demo Plugin",
              "version": "0.1.0",
              "entry_assembly": "{{dllFileName}}",
              "entry_type": "{{typeof(TestDynamicCSharpPlugin).FullName}}",
              "capabilities": ["ui.window", "actions.command_palette", "scene.read"]
            }
            """;
        File.WriteAllText(Path.Combine(pluginDir, "plugin.json"), manifestJson);

        // Discovered untrusted first
        var discovered = Assert.Single(catalog.DiscoverPlugins());
        Assert.Equal(PluginTrustState.Untrusted, discovered.TrustState);
        Assert.True(discovered.HasHighRiskCapabilities);

        // Trust & enable
        trustStore.TrustPlugin(discovered.Manifest!, discovered.Fingerprint, enableImmediately: true);
        runtime.ReloadAll();

        var loaded = runtime.TryGetLoadedPlugin("csharp-demo");
        Assert.NotNull(loaded);
        Assert.Contains(runtime.GetActivePanels(), p => p.Definition.Id == "csharp_win" && p.Definition.Kind == PluginPanelKind.FloatingWindow);

        var project = new SceneProject("proj_cs", "CSharp Scene");
        var ctx = new PluginActionContext { PluginId = "csharp-demo", Project = project };

        var ok = runtime.ExecuteAction("csharp-demo", "ping", ctx);
        Assert.True(ok.Succeeded);
        Assert.Equal("pong:csharp-demo:CSharp Scene", ok.Message);

        // Faulting action is isolated and returns Failed result instead of throwing
        var fault = runtime.ExecuteAction("csharp-demo", "throw_error", ctx);
        Assert.False(fault.Succeeded);
        Assert.Contains("Simulated plugin fault", fault.Message ?? string.Empty);

        // Panel view builds cleanly
        var vm = runtime.BuildPanelView("csharp-demo", "csharp_win", new PluginPanelContext
        {
            PluginId = "csharp-demo",
            PanelId = "csharp_win",
            Project = project
        });
        Assert.NotNull(vm);
        Assert.Equal("Ready", vm!.StatusText);

        // Clean unload
        runtime.UnloadAll();
        Assert.Empty(runtime.LoadedPlugins);
    }

    [Fact]
    public void SceneProjectPluginProperties_PersistBackwardCompatiblyAndSupportUndoRedoMerge()
    {
        var project = new SceneProject("proj_props", "Props Test");

        // Backward compatibility: empty plugin_properties is omitted from serialized JSON
        var emptyJson = project.ToJson();
        Assert.DoesNotContain("plugin_properties", emptyJson, StringComparison.Ordinal);

        var history = new CommandHistory();
        history.Execute(new SetPluginPropertyCommand(
            project,
            "sample-director-notes",
            PluginInspectorTargetKind.Character,
            "char_1",
            "production_status",
            "Blocking"));
        Assert.Equal("Blocking", project.GetPluginProperty("sample-director-notes", PluginInspectorTargetKind.Character, "char_1", "production_status"));

        // Consecutive updates to the same property merge cleanly
        history.Execute(new SetPluginPropertyCommand(
            project,
            "sample-director-notes",
            PluginInspectorTargetKind.Character,
            "char_1",
            "production_status",
            "Approved"));
        Assert.Equal("Approved", project.GetPluginProperty("sample-director-notes", PluginInspectorTargetKind.Character, "char_1", "production_status"));

        // Round-trip through JSON preserves values even without any plugin loaded
        var roundTripped = SceneProject.FromJson(project.ToJson());
        Assert.Equal("Approved", roundTripped.GetPluginProperty("sample-director-notes", PluginInspectorTargetKind.Character, "char_1", "production_status"));

        // Undo reverts merged edit cleanly back to absent
        history.Undo();
        Assert.Null(project.GetPluginProperty("sample-director-notes", PluginInspectorTargetKind.Character, "char_1", "production_status"));
        history.Redo();
        Assert.Equal("Approved", project.GetPluginProperty("sample-director-notes", PluginInspectorTargetKind.Character, "char_1", "production_status"));

        // Remove command supports Undo/Redo
        history.Execute(new RemovePluginPropertyCommand(
            project,
            "sample-director-notes",
            PluginInspectorTargetKind.Character,
            "char_1",
            "production_status"));
        Assert.Null(project.GetPluginProperty("sample-director-notes", PluginInspectorTargetKind.Character, "char_1", "production_status"));
        history.Undo();
        Assert.Equal("Approved", project.GetPluginProperty("sample-director-notes", PluginInspectorTargetKind.Character, "char_1", "production_status"));
    }

    private static IPluginHostContext CreateHostContext(DiscoveredPlugin plugin) =>
        new StubHostContext(plugin.PluginId, plugin.DirectoryPath);

    private sealed class StubHostContext(string pluginId, string pluginDir) : IPluginHostContext
    {
        public string PluginId { get; } = pluginId;
        public string PluginDirectory { get; } = pluginDir;
        public string AppVersion => "1.7.0";
        public SceneProject? CurrentProject => null;
        public float PlayheadTimeSeconds => 0f;

        public void Log(string message, bool isWarning = false) { }
        public void ShowNotification(string message, bool isError = false) { }
        public void OpenPanel(string panelId) { }
        public void RequestPanelRefresh(string panelId) { }
        public void RequestWorkspaceRefresh() { }
    }
}
