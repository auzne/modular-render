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

    [Fact]
    public void ModularRenderToolkit_ExpandedAuthoringPhysicsShadersAudioReactiveAndRepair()
    {
        var env = CreateTestEnvironment();
        var toolkit = new ModularRenderToolkit(env);

        // 1. Catalogs & ecosystem inspection
        var shadersCatalog = ToJsonElement(toolkit.ListShaderTemplates());
        Assert.True(shadersCatalog.GetProperty("template_count").GetInt32() >= 7);
        var themesCatalog = ToJsonElement(toolkit.ListThemes());
        Assert.True(themesCatalog.GetProperty("theme_count").GetInt32() >= 3);
        _ = ToJsonElement(toolkit.ListInstalledPlugins());
        _ = ToJsonElement(toolkit.ListMarketplaceState());

        // 2. Create project & update settings
        toolkit.CreateProject("full_scene.mrender", "Initial", 30, "soft_studio_pbr");
        var updatedSettings = ToJsonElement(toolkit.UpdateProjectSettings(
            "full_scene.mrender",
            name: "Music Stage",
            frameRate: 60,
            durationOverrideSeconds: 8.0f));
        Assert.Equal("Music Stage", updatedSettings.GetProperty("name").GetString());
        Assert.Equal(60, updatedSettings.GetProperty("frame_rate").GetInt32());

        // 3. Character + layer + Foot-Locking IK + physics + ragdoll + expressions + state cue + path spline
        toolkit.AddCharacter("full_scene.mrender", "Dancer", trackId: "dancer_1", footLockingEnabled: true, groundHeight: 0.02f, weightKg: 65f);
        var layerRes = ToJsonElement(toolkit.AddCharacterLayer("full_scene.mrender", "dancer_1", "Upper Overlay", startOffsetSeconds: 0.5f));
        Assert.Equal(2, layerRes.GetProperty("layer_count").GetInt32());

        var footRes = ToJsonElement(toolkit.ConfigureCharacterFootLocking("full_scene.mrender", "dancer_1", enabled: true, groundHeight: 0.0f, liftHeightThreshold: 0.1f));
        Assert.True(footRes.GetProperty("foot_locking").GetProperty("enabled").GetBoolean());

        var physRes = ToJsonElement(toolkit.ConfigureCharacterPhysics(
            "full_scene.mrender",
            "dancer_1",
            springBoneEnabled: true,
            contactPhysicsEnabled: true,
            contactReactionMode: "active_recoil_only",
            massKg: 68f,
            softTissueEnabled: true,
            softTissuePreset: "subtle",
            softTissueFallbackMode: "auto"));
        Assert.True(physRes.GetProperty("contact_physics").GetProperty("enabled").GetBoolean());
        Assert.True(physRes.GetProperty("soft_tissue").GetProperty("enabled").GetBoolean());

        var ragdollRes = ToJsonElement(toolkit.AddRagdollSpan("full_scene.mrender", "dancer_1", startTime: 5.0f, durationSeconds: 2.0f, impulseZ: -3.5f));
        Assert.Equal(5.0f, ragdollRes.GetProperty("start_time").GetSingle());

        var exprBase = ToJsonElement(toolkit.AddExpressionCue("full_scene.mrender", "dancer_1", expression: "happy", autoBlinkEnabled: true, lookAtMode: "camera"));
        Assert.True(exprBase.GetProperty("updated_baseline").GetBoolean());
        var exprCue = ToJsonElement(toolkit.AddExpressionCue("full_scene.mrender", "dancer_1", startTime: 2.0f, expression: "surprised", intensity: 0.85f));
        Assert.Equal(2.0f, exprCue.GetProperty("start_time").GetSingle());

        var stateCue = ToJsonElement(toolkit.AddCharacterStateCue("full_scene.mrender", "dancer_1", startTime: 3.0f, hideMeshParts: ["Jacket"]));
        Assert.Equal(3.0f, stateCue.GetProperty("start_time").GetSingle());

        var splineRes = ToJsonElement(toolkit.AddPathSpline(
            "full_scene.mrender",
            "character",
            "dancer_1",
            [new Timeline.SceneVec3(0f, 0f, 0f), new Timeline.SceneVec3(2f, 0f, 1.5f), new Timeline.SceneVec3(4f, 0f, 0f)],
            startTime: 0f,
            durationSeconds: 4f));
        Assert.Equal(3, splineRes.GetProperty("waypoint_count").GetInt32());

        // 4. Synthetic WAV file -> analyze_audio_wav -> add_audio_track
        var wavPath = Path.Combine(_tempWorkspace, "beat.wav");
        WriteSyntheticPulseWav(wavPath, durationSeconds: 2.0f);
        var audioAnalysis = ToJsonElement(toolkit.AnalyzeAudioWav("beat.wav"));
        Assert.True(audioAnalysis.GetProperty("duration_seconds").GetDouble() >= 1.9);
        Assert.True(audioAnalysis.GetProperty("beat_count").GetInt32() >= 1);

        var audioTrackRes = ToJsonElement(toolkit.AddAudioTrack("full_scene.mrender", "Main Beat", role: "music", audioFilePath: "beat.wav", trackId: "music_1"));
        Assert.Equal("music_1", audioTrackRes.GetProperty("track_id").GetString());

        // 5. Camera shot, props (particle + SPH liquid), light + cue, Post-FX + keyframe, custom shaders, audio-reactive bindings
        var shotRes = ToJsonElement(toolkit.AddCameraShot("full_scene.mrender", 0f, 4f, "hero_orbit", "dancer_1", framing: "left_third", depthOfFieldEnabled: true));
        var shotId = shotRes.GetProperty("shot_id").GetString()!;

        toolkit.AddProp("full_scene.mrender", "Rain", "particle_emitter", particlePreset: "rain");
        toolkit.AddProp("full_scene.mrender", "Splash Tank", "sph_liquid_volume", liquidPreset: "interactive_pool");

        var lightRes = ToJsonElement(toolkit.AddLight("full_scene.mrender", "Key Spot", "spot", colorHex: "#ffbb88", energy: 5f, spotAngleDegrees: 40f));
        var lightId = lightRes.GetProperty("light_id").GetString()!;
        toolkit.AddLightCue("full_scene.mrender", lightId, startTime: 2f, energy: 8f, colorHex: "#66ccff");

        toolkit.ConfigurePostFx("full_scene.mrender", lutPreset: "cyberpunk_neon", lutIntensity: 0.7f, exposure: 1.15f, bloomIntensity: 0.6f, vignetteIntensity: 0.25f);
        toolkit.ConfigurePostFx("full_scene.mrender", bloomIntensity: 1.4f, addKeyframeAtTimeSeconds: 1.5f, keyframeLabel: "Drop");

        var shaderRes = ToJsonElement(toolkit.AddCustomShader(
            "full_scene.mrender",
            "character",
            targetId: "dancer_1",
            templateId: "fresnel_rim",
            floatUniforms: new System.Collections.Generic.Dictionary<string, float> { ["rim_intensity"] = 1.5f },
            colorUniforms: new System.Collections.Generic.Dictionary<string, string> { ["rim_color"] = "#00e5ff" }));
        var shaderId = shaderRes.GetProperty("shader_id").GetString()!;

        toolkit.ConfigureAudioReactive("full_scene.mrender", "light", targetId: lightId, mode: "beat_pulse", audioTrackId: "music_1", maxOutput: 4f);
        toolkit.ConfigureAudioReactive("full_scene.mrender", "post_fx_bloom", mode: "rms_envelope", audioTrackId: "music_1", maxOutput: 0.8f);
        toolkit.ConfigureAudioReactive("full_scene.mrender", "post_fx_exposure", mode: "peak_amplitude", audioTrackId: "music_1", maxOutput: 0.3f);
        toolkit.ConfigureAudioReactive("full_scene.mrender", "camera_shot_fov", targetId: shotId, mode: "beat_pulse", maxOutput: -6f);
        toolkit.ConfigureAudioReactive("full_scene.mrender", "camera_track_fov", mode: "beat_pulse", maxOutput: -4f);
        toolkit.ConfigureAudioReactive("full_scene.mrender", "shader_uniform", targetId: shaderId, uniformName: "rim_intensity", mode: "beat_pulse", maxOutput: 2.5f);

        // 6. Inspect rich project state, file inventory, and health
        var inspected = ToJsonElement(toolkit.InspectProject("full_scene.mrender"));
        Assert.Equal(1, inspected.GetProperty("custom_shaders").GetArrayLength());
        Assert.Equal("CyberpunkNeon", inspected.GetProperty("post_fx").GetProperty("lut_preset").GetString());
        Assert.Equal(1, inspected.GetProperty("post_fx").GetProperty("keyframe_count").GetInt32());
        Assert.Equal(JsonValueKind.Object, inspected.GetProperty("camera_track_fov_audio_reactive").ValueKind);

        var filesInv = ToJsonElement(toolkit.InspectProjectFiles("full_scene.mrender"));
        Assert.True(filesInv.GetProperty("total_count").GetInt32() >= 1);

        // 7. Relink broken scenery path via Project Doctor quick-fix
        var dummyReplacement = Path.Combine(_tempWorkspace, "stage_fixed.glb");
        File.WriteAllBytes(dummyReplacement, [0x67, 0x6C, 0x54, 0x46]);
        var sceneryRes = ToJsonElement(toolkit.AddScenery("full_scene.mrender", "missing_stage.glb", "Stage"));
        var sceneryId = sceneryRes.GetProperty("scenery_id").GetString()!;

        var healthBefore = ToJsonElement(toolkit.CheckProjectHealth("full_scene.mrender"));
        Assert.False(healthBefore.GetProperty("is_healthy").GetBoolean());

        var relinked = ToJsonElement(toolkit.RelinkProjectAsset(
            "full_scene.mrender",
            Path.Combine(_tempWorkspace, "missing_stage.glb"),
            "stage_fixed.glb"));
        Assert.True(relinked.GetProperty("relinked").GetBoolean());
        Assert.Equal(1, relinked.GetProperty("updated_reference_count").GetInt32());

        // 8. Remove scene object
        var removed = ToJsonElement(toolkit.RemoveSceneObject("full_scene.mrender", "scenery", sceneryId));
        Assert.Equal(sceneryId, removed.GetProperty("removed_id").GetString());

        // 9. Batch render queue creation & dry-run + chunked --frame-range / --no-vsync render dry-run
        var queueRes = ToJsonElement(toolkit.CreateBatchRenderQueue(
            "queues/variants.mrbatch.json",
            mode: "lookbooks",
            outputDirectory: "renders",
            projectPath: "full_scene.mrender",
            format: "png"));
        Assert.True(queueRes.GetProperty("job_count").GetInt32() >= 5);

        var batchDry = toolkit.InvokeBatchRender("queues/variants.mrbatch.json", stopOnError: true, dryRun: true);
        Assert.True(batchDry.Succeeded);
        Assert.Contains("--render-batch", batchDry.CommandLinePreview);
        Assert.Contains("--stop-on-error", batchDry.CommandLinePreview);

        var chunkedDry = toolkit.InvokeRender(
            "full_scene.mrender",
            "renders/chunk.png",
            format: "png",
            width: 320,
            height: 180,
            frameRange: "1:10",
            noVsync: true,
            dryRun: true);
        Assert.True(chunkedDry.Succeeded);
        Assert.Contains("--frame-range 1:10", chunkedDry.CommandLinePreview);
        Assert.Contains("--no-vsync", chunkedDry.CommandLinePreview);
    }

    [Fact]
    public void McpServer_ExposesAllToolsResourcesAndPromptsAndCompareImages()
    {
        var env = CreateTestEnvironment();
        var toolkit = new ModularRenderToolkit(env);

        // Copy committed golden PNG into temp workspace to test compare_images MCP tool
        var repoGolden = Path.Combine(
            Path.GetDirectoryName(typeof(McpToolkitTests).Assembly.Location)!,
            "Fixtures", "Golden", "golden_frame_000001.png");
        if (!File.Exists(repoGolden))
        {
            // Fallback relative to test source tree
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ModularRender.sln")))
                dir = dir.Parent;
            repoGolden = Path.Combine(dir!.FullName, "src", "ModularRender.Core.Tests", "Fixtures", "Golden", "golden_frame_000001.png");
        }

        File.Copy(repoGolden, Path.Combine(_tempWorkspace, "a.png"));
        File.Copy(repoGolden, Path.Combine(_tempWorkspace, "b.png"));

        var requests = string.Join('\n',
        [
            """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""",
            """{"jsonrpc":"2.0","id":2,"method":"resources/list"}""",
            """{"jsonrpc":"2.0","id":3,"method":"resources/read","params":{"uri":"mrender://shaders"}}""",
            """{"jsonrpc":"2.0","id":4,"method":"resources/read","params":{"uri":"mrender://themes"}}""",
            """{"jsonrpc":"2.0","id":5,"method":"prompts/list"}""",
            """{"jsonrpc":"2.0","id":6,"method":"prompts/get","params":{"name":"music-video-scene","arguments":{"wav_file_path":"song.wav"}}}""",
            """{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"compare_images","arguments":{"expected_png_path":"a.png","actual_png_path":"b.png"}}}"""
        ]);

        using var input = new StringReader(requests);
        using var output = new StringWriter();
        using var errLog = new StringWriter();

        var server = new McpServer(toolkit, input, output, errLog);
        Assert.Equal(0, server.Run());

        var lines = output.ToString()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(7, lines.Length);

        using (var toolsDoc = JsonDocument.Parse(lines[0]))
            Assert.True(toolsDoc.RootElement.GetProperty("result").GetProperty("tools").GetArrayLength() >= 40);

        using (var resListDoc = JsonDocument.Parse(lines[1]))
            Assert.Equal(7, resListDoc.RootElement.GetProperty("result").GetProperty("resources").GetArrayLength());

        using (var shadersDoc = JsonDocument.Parse(lines[2]))
            Assert.Contains("fresnel_rim", shadersDoc.RootElement.GetProperty("result").GetProperty("contents")[0].GetProperty("text").GetString() ?? string.Empty);

        using (var promptsDoc = JsonDocument.Parse(lines[4]))
            Assert.Equal(5, promptsDoc.RootElement.GetProperty("result").GetProperty("prompts").GetArrayLength());

        using (var cmpDoc = JsonDocument.Parse(lines[6]))
        {
            var res = cmpDoc.RootElement.GetProperty("result");
            Assert.False(res.GetProperty("isError").GetBoolean());
            var payload = JsonDocument.Parse(res.GetProperty("content")[0].GetProperty("text").GetString()!);
            Assert.True(payload.RootElement.GetProperty("passed").GetBoolean());
        }
    }

    private static void WriteSyntheticPulseWav(string path, float durationSeconds, int sampleRate = 16000)
    {
        var numSamples = (int)(durationSeconds * sampleRate);
        var dataBytes = numSamples * 2;
        using var fs = File.Create(path);
        using var bw = new BinaryWriter(fs);
        bw.Write("RIFF"u8);
        bw.Write(36 + dataBytes);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1); // PCM
        bw.Write((short)1); // mono
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write("data"u8);
        bw.Write(dataBytes);

        for (var i = 0; i < numSamples; i++)
        {
            var t = i / (float)sampleRate;
            var beatPhase = t % 0.5f;
            var env = beatPhase < 0.08f ? MathF.Exp(-beatPhase * 35f) : 0.02f;
            var sample = MathF.Sin(2f * MathF.PI * 180f * t) * env;
            bw.Write((short)Math.Clamp(sample * 32000f, short.MinValue, short.MaxValue));
        }
    }

    private static JsonElement ToJsonElement(object obj)
    {
        var json = JsonSerializer.Serialize(obj);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static string FindRepoBuiltinPacksDirectory() => TestStarterAssetsFixture.BuiltinPacksRoot;
}
