using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using ModularRender.Mcp;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class McpToolkitTests : IDisposable
{
    private readonly string _tempWorkspace;
    private readonly string _builtinPacksDir;

    public McpToolkitTests()
    {
        _tempWorkspace = Path.Combine(Path.GetTempPath(), $"mr_mcp_tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempWorkspace);
        _builtinPacksDir = FindRepoBuiltinPacksDirectory();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempWorkspace))
                Directory.Delete(_tempWorkspace, recursive: true);
        }
        catch (Exception)
        {
            // Ignore temp cleanup races.
        }
    }

    private ToolkitEnvironment CreateTestEnvironment(bool allowAnyPath = false) =>
        new(new ToolkitOptions
        {
            WorkspaceRoot = _tempWorkspace,
            AllowAnyPath = allowAnyPath,
            BuiltinPacksDirectory = _builtinPacksDir,
            IncludeUserImportedPacks = false
        });

    [Fact]
    public void ToolkitEnvironment_EnforcesWorkspaceBoundaryByDefault()
    {
        var restricted = CreateTestEnvironment(allowAnyPath: false);
        var inside = restricted.ResolveWorkspacePath("shots/scene1.mrender");
        Assert.StartsWith(restricted.WorkspaceRootFull, inside, StringComparison.Ordinal);

        Assert.Throws<UnauthorizedAccessException>(() => restricted.ResolveWorkspacePath("../outside.mrender"));

        var unrestricted = CreateTestEnvironment(allowAnyPath: true);
        var outside = unrestricted.ResolveWorkspacePath("../outside.mrender");
        Assert.EndsWith("outside.mrender", outside, StringComparison.Ordinal);
    }

    [Fact]
    public void ModularRenderToolkit_AuthorsAndCompilesSceneEndToEnd()
    {
        var env = CreateTestEnvironment();
        var toolkit = new ModularRenderToolkit(env);

        // 1. Discover built-in packs
        var packsJson = ToJsonElement(toolkit.ListPacks());
        Assert.True(packsJson.GetProperty("pack_count").GetInt32() >= 1);
        Assert.True(packsJson.GetProperty("total_animations").GetInt32() >= 2);

        var loaded = env.LoadPacks();
        var animIds = loaded.Library.Animations.Keys.OrderBy(k => k, StringComparer.Ordinal).Take(2).ToArray();
        Assert.Equal(2, animIds.Length);

        // 2. Create .mrender project
        var created = ToJsonElement(toolkit.CreateProject("demo_ai.mrender", "AI Authored Scene", 30, "golden_hour_rim"));
        Assert.Equal("AI Authored Scene", created.GetProperty("name").GetString());
        Assert.True(File.Exists(Path.Combine(_tempWorkspace, "demo_ai.mrender")));

        // 3. Add character, animation sequence (auto-bridge), camera, prop, light, marker, lookbook cue
        var charRes = ToJsonElement(toolkit.AddCharacter("demo_ai.mrender", "Hero", trackId: "hero_1"));
        Assert.Equal("hero_1", charRes.GetProperty("track_id").GetString());

        var seqRes = ToJsonElement(toolkit.AddAnimationSequence("demo_ai.mrender", "hero_1", animIds, autoBridge: true));
        Assert.True(seqRes.GetProperty("added_node_ids").GetArrayLength() >= 2);
        Assert.Equal(0, seqRes.GetProperty("error_count").GetInt32());

        toolkit.AddCameraShot("demo_ai.mrender", 0f, 3f, "medium_tracking", "hero_1", "Hero Intro");
        toolkit.AddProp("demo_ai.mrender", "Cafe Chair", "chair", 1.5f, 0f, 0f);
        toolkit.AddLight("demo_ai.mrender", "Warm Rim", "spot", -2f, 2.5f, -1.5f, energy: 4.0f);
        toolkit.SetLookbook("demo_ai.mrender", "anime_cel", addCueAtTimeSeconds: 1.5f);
        toolkit.AddMarker("demo_ai.mrender", 1.0f, "Beat 1", "Key transition");

        // 4. Inspect project reflects all authored elements
        var inspected = ToJsonElement(toolkit.InspectProject("demo_ai.mrender"));
        Assert.Equal(1, inspected.GetProperty("characters").GetArrayLength());
        Assert.Equal(1, inspected.GetProperty("camera_shots").GetArrayLength());
        Assert.Equal(1, inspected.GetProperty("props").GetArrayLength());
        Assert.Equal(1, inspected.GetProperty("lights").GetArrayLength());
        Assert.Equal(1, inspected.GetProperty("timeline_markers").GetArrayLength());
        Assert.Equal(1, inspected.GetProperty("environment_cues").GetArrayLength());

        // 5. Compile & sample deterministically
        var compiled = ToJsonElement(toolkit.CompileProject("demo_ai.mrender", evaluateAtSeconds: 0.5f));
        Assert.True(compiled.GetProperty("is_valid").GetBoolean());
        Assert.True(compiled.GetProperty("total_duration_seconds").GetSingle() > 0f);
        Assert.Equal(JsonValueKind.Object, compiled.GetProperty("evaluation_sample").ValueKind);
    }

    [Fact]
    public void HeadlessTools_ValidateArgumentsAndSupportDryRun()
    {
        var env = CreateTestEnvironment();
        var toolkit = new ModularRenderToolkit(env);
        toolkit.CreateProject("render_test.mrender", "Render Test");

        // Valid dry-run render
        var dryRender = toolkit.InvokeRender(
            "render_test.mrender",
            "out/preview.mp4",
            width: 1280,
            height: 720,
            fps: 30,
            engine: "godot",
            dryRun: true);
        Assert.True(dryRender.Succeeded);
        Assert.True(dryRender.DryRun);
        Assert.Contains("--render", dryRender.CommandLinePreview);
        Assert.Contains("--out", dryRender.CommandLinePreview);

        // Invalid render format fails validation cleanly
        var badRender = toolkit.InvokeRender(
            "render_test.mrender",
            "out/bad.xyz",
            format: "invalid_fmt",
            dryRun: true);
        Assert.False(badRender.Succeeded);
        Assert.NotEmpty(badRender.ValidationErrors);

        // Valid dry-run 3D export
        var dryExport = toolkit.InvokeExport3D(
            "render_test.mrender",
            "out/scene.usda",
            preset: "blender",
            writeSidecar: true,
            dryRun: true);
        Assert.True(dryExport.Succeeded);
        Assert.True(dryExport.DryRun);
        Assert.Contains("--export-3d", dryExport.CommandLinePreview);
        Assert.Contains("--sidecar", dryExport.CommandLinePreview);
    }

    [Fact]
    public void McpServer_HandlesFullJsonRpcStdioSession()
    {
        var env = CreateTestEnvironment();
        var toolkit = new ModularRenderToolkit(env);

        var requests = string.Join('\n',
        [
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"test-client","version":"1.0"}}}""",
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""",
            """{"jsonrpc":"2.0","id":2,"method":"ping"}""",
            """{"jsonrpc":"2.0","id":3,"method":"tools/list"}""",
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"create_project","arguments":{"output_path":"mcp_scene.mrender","name":"MCP Created"}}}""",
            """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"compile_project","arguments":{"project_path":"mcp_scene.mrender"}}}""",
            """{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"nonexistent_tool","arguments":{}}}""",
            """{"jsonrpc":"2.0","id":7,"method":"resources/list"}""",
            """{"jsonrpc":"2.0","id":8,"method":"resources/read","params":{"uri":"mrender://workspace/projects"}}""",
            """{"jsonrpc":"2.0","id":9,"method":"prompts/list"}""",
            """{"jsonrpc":"2.0","id":10,"method":"prompts/get","params":{"name":"author-scene","arguments":{"output_path":"new.mrender"}}}""",
            """{"jsonrpc":"2.0","id":11,"method":"unknown/method"}""",
            """not valid json"""
        ]);

        using var input = new StringReader(requests);
        using var output = new StringWriter();
        using var errLog = new StringWriter();

        var server = new McpServer(toolkit, input, output, errLog);
        var exitCode = server.Run();
        Assert.Equal(0, exitCode);

        var lines = output.ToString()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        // 13 lines in, 1 notification produces no output => 12 JSON-RPC responses
        Assert.Equal(12, lines.Length);

        // 1: initialize
        using (var initDoc = JsonDocument.Parse(lines[0]))
        {
            Assert.Equal(1, initDoc.RootElement.GetProperty("id").GetInt32());
            Assert.Equal("2025-03-26", initDoc.RootElement.GetProperty("result").GetProperty("protocolVersion").GetString());
            Assert.Equal("modular-render-mcp", initDoc.RootElement.GetProperty("result").GetProperty("serverInfo").GetProperty("name").GetString());
        }

        // 2: ping
        using (var pingDoc = JsonDocument.Parse(lines[1]))
            Assert.Equal(2, pingDoc.RootElement.GetProperty("id").GetInt32());

        // 3: tools/list
        using (var toolsDoc = JsonDocument.Parse(lines[2]))
        {
            var tools = toolsDoc.RootElement.GetProperty("result").GetProperty("tools");
            Assert.True(tools.GetArrayLength() >= 15);
        }

        // 4: tools/call create_project
        using (var createDoc = JsonDocument.Parse(lines[3]))
        {
            var res = createDoc.RootElement.GetProperty("result");
            Assert.False(res.GetProperty("isError").GetBoolean());
            Assert.True(File.Exists(Path.Combine(_tempWorkspace, "mcp_scene.mrender")));
        }

        // 5: tools/call compile_project
        using (var compileDoc = JsonDocument.Parse(lines[4]))
        {
            var res = compileDoc.RootElement.GetProperty("result");
            Assert.False(res.GetProperty("isError").GetBoolean());
        }

        // 6: unknown tool returns isError = true
        using (var badToolDoc = JsonDocument.Parse(lines[5]))
        {
            var res = badToolDoc.RootElement.GetProperty("result");
            Assert.True(res.GetProperty("isError").GetBoolean());
        }

        // 8: resources/read workspace projects includes mcp_scene.mrender
        using (var resReadDoc = JsonDocument.Parse(lines[7]))
        {
            var text = resReadDoc.RootElement.GetProperty("result").GetProperty("contents")[0].GetProperty("text").GetString();
            Assert.Contains("mcp_scene.mrender", text ?? string.Empty);
        }

        // 10: prompts/get
        using (var promptDoc = JsonDocument.Parse(lines[9]))
        {
            var msgs = promptDoc.RootElement.GetProperty("result").GetProperty("messages");
            Assert.Equal(1, msgs.GetArrayLength());
        }

        // 11: unknown method => -32601
        using (var unknownDoc = JsonDocument.Parse(lines[10]))
            Assert.Equal(-32601, unknownDoc.RootElement.GetProperty("error").GetProperty("code").GetInt32());

        // 12: parse error => -32700
        using (var parseErrDoc = JsonDocument.Parse(lines[11]))
            Assert.Equal(-32700, parseErrDoc.RootElement.GetProperty("error").GetProperty("code").GetInt32());
    }

    private static JsonElement ToJsonElement(object obj)
    {
        var json = JsonSerializer.Serialize(obj);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static string FindRepoBuiltinPacksDirectory()
    {
        var dir = AppContext.BaseDirectory;
        for (var i = 0; i < 8; i++)
        {
            var candidate = Path.Combine(dir, "assets", "builtin-packs");
            if (Directory.Exists(candidate))
                return candidate;

            var parent = Directory.GetParent(dir);
            if (parent is null)
                break;
            dir = parent.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate assets/builtin-packs for McpToolkitTests.");
    }
}
