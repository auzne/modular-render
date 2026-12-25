using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularRender.Core.Animations;
using ModularRender.Core.Commands;
using ModularRender.Core.Graph;
using ModularRender.Core.Interactions;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;
using ModularRender.Mcp;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class ProjectHealthCheckerTests : IDisposable
{
    private readonly string _tempRoot;

    public ProjectHealthCheckerTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"mrender_health_test_{Guid.NewGuid():N}");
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
    public void Inspect_HealthyProject_ReportsHealthy()
    {
        var library = new AnimationLibrary();
        var resolver = new MultiPackAssetResolver();
        var modelPath = Path.Combine(_tempRoot, "hero.glb");
        File.WriteAllText(modelPath, "glb");

        var project = new SceneProject("proj_ok", "Healthy Scene", frameRate: 30);
        var graph = new SceneFlowGraph("g1");
        var anim = new ModularAnimation
        {
            PackId = "test_pack",
            GroupId = "idle",
            AnimationId = "stand",
            Main = new AnimationClipRef("clips/stand.glb", "Stand", 2.0f)
        };
        var pack = new AnimationPackManifest
        {
            PackId = "test_pack",
            Name = "Test Pack",
            Version = "1.0.0",
            Author = "Tester",
            Animations = [anim]
        };
        var packRoot = Path.Combine(_tempRoot, "pack_root");
        var clipDir = Path.Combine(packRoot, "clips");
        Directory.CreateDirectory(clipDir);
        File.WriteAllText(Path.Combine(packRoot, "manifest.json"), "{}");
        File.WriteAllText(Path.Combine(clipDir, "stand.glb"), "clip");
        library.RegisterOrReplacePack(pack);
        resolver.RegisterDirectoryPack("test_pack", packRoot);

        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n1",
            AnimationId = anim.Id,
            Label = "Stand",
            Parameters = new NodeParameters { DurationSeconds = 2.0f }
        });
        graph.SetEntryNode("n1");
        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "char_1",
            DisplayName = "Hero",
            GraphId = "g1",
            PackId = "test_pack",
            CharacterAssetPath = modelPath
        }, graph);

        var report = ProjectHealthChecker.Inspect(project, library, resolver);
        Assert.True(report.IsHealthy, string.Join(" | ", report.Issues.Select(i => $"{i.Code}: {i.Message}")));
        Assert.Equal(0, report.ErrorCount);
        Assert.Equal(0, report.MissingFileCount);
        Assert.Empty(report.MissingPackIds);
        Assert.True(report.TotalDurationSeconds >= 2.0f);
    }

    [Fact]
    public void Inspect_MissingPackAndSkybox_ReportsActionableIssues()
    {
        var library = new AnimationLibrary();
        var resolver = new MultiPackAssetResolver();

        var project = new SceneProject("proj_broken", "Broken Scene", frameRate: 30);
        var graph = new SceneFlowGraph("g1");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n1",
            AnimationId = "uninstalled_pack/walk:fwd",
            Label = "Walk"
        });
        graph.SetEntryNode("n1");
        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "char_1",
            DisplayName = "Actor",
            GraphId = "g1",
            PackId = "uninstalled_pack",
            CharacterAssetPath = Path.Combine(_tempRoot, "missing_actor.glb")
        }, graph);
        project.SetEnvironmentTrack(project.EnvironmentTrack with
        {
            CustomSkyboxPath = Path.Combine(_tempRoot, "missing_sky.hdr")
        });

        var report = ProjectHealthChecker.Inspect(project, library, resolver);
        Assert.False(report.IsHealthy);
        Assert.Contains("uninstalled_pack", report.MissingPackIds);
        Assert.Contains(report.Issues, i => i.Code == "MISSING_PACK" &&
                                            i.QuickFixKind == ProjectHealthQuickFixKind.InstallMissingPack &&
                                            i.QuickFixTargetId == "uninstalled_pack");
        Assert.Contains(report.Issues, i => i.Code == "MISSING_SKYBOX" &&
                                            i.QuickFixKind == ProjectHealthQuickFixKind.RelinkFile);
        Assert.Contains(report.Issues, i => i.Code == "MISSING_ASSET");
    }

    [Fact]
    public void Inspect_GraphNodeFromUninstalledPack_SurfacesInstallMissingPackQuickFix()
    {
        var library = new AnimationLibrary();
        var resolver = new MultiPackAssetResolver();
        var project = new SceneProject("proj_graph_pack", "Graph Pack Scene", frameRate: 30);
        var graph = new SceneFlowGraph("g1");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n1",
            AnimationId = "community_dance_pack/dance:spin",
            Label = "Spin Dance"
        });
        graph.SetEntryNode("n1");
        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "char_1",
            DisplayName = "Dancer",
            GraphId = "g1"
        }, graph);

        var report = ProjectHealthChecker.Inspect(project, library, resolver);
        Assert.Contains("community_dance_pack", report.MissingPackIds);
        Assert.Contains(report.Issues, i =>
            i.Code == "MISSING_PACK" &&
            i.QuickFixKind == ProjectHealthQuickFixKind.InstallMissingPack &&
            i.QuickFixTargetId == "community_dance_pack");
    }

    [Fact]
    public void ProjectAssetRelinker_RelinksAllReferenceTypesWithUndoRedoAndClearsHealthIssues()
    {
        var library = new AnimationLibrary();
        var resolver = new MultiPackAssetResolver();
        var history = new CommandHistory();

        var missingChar = Path.Combine(_tempRoot, "missing_hero.glb");
        var missingProp = Path.Combine(_tempRoot, "missing_prop.glb");
        var missingSky = Path.Combine(_tempRoot, "missing_sky.hdr");
        var missingLut = Path.Combine(_tempRoot, "missing_grade.cube");
        var missingShader = Path.Combine(_tempRoot, "missing_fx.gdshader");
        var missingTex = Path.Combine(_tempRoot, "missing_tex.png");
        var missingAudio = Path.Combine(_tempRoot, "missing_voice.wav");

        var fixedChar = Path.Combine(_tempRoot, "fixed_hero.glb");
        var fixedProp = Path.Combine(_tempRoot, "fixed_prop.glb");
        var fixedSky = Path.Combine(_tempRoot, "fixed_sky.hdr");
        var fixedLut = Path.Combine(_tempRoot, "fixed_grade.cube");
        var fixedShader = Path.Combine(_tempRoot, "fixed_fx.gdshader");
        var fixedTex = Path.Combine(_tempRoot, "fixed_tex.png");
        var fixedAudio = Path.Combine(_tempRoot, "fixed_voice.wav");
        foreach (var f in new[] { fixedChar, fixedProp, fixedSky, fixedLut, fixedShader, fixedTex, fixedAudio })
            File.WriteAllText(f, "ok");

        var project = new SceneProject("proj_relink", "Relink Scene", frameRate: 30);
        var graph = new SceneFlowGraph("g1");
        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "char_1",
            DisplayName = "Hero",
            GraphId = "g1",
            CharacterAssetPath = missingChar
        }, graph);
        project.AddProp(new SceneProp
        {
            PropId = "prop_1",
            DisplayName = "Sword",
            Kind = ScenePropKind.CustomMesh,
            CustomAssetPath = missingProp
        });
        project.SetEnvironmentTrack(project.EnvironmentTrack with
        {
            CustomSkyboxPath = missingSky,
            PostFx = new EnvironmentPostFxSettings
            {
                LutPreset = BuiltInLutPresetId.CustomCubeFile,
                LutFilePath = missingLut
            }
        });
        project.AddCustomShader(new CustomShaderAttachment
        {
            ShaderId = "sh_1",
            DisplayName = "Custom FX",
            TargetKind = CustomShaderTargetKind.Environment,
            TargetId = "environment",
            PassMode = CustomShaderPassMode.PostProcessScreen,
            ShaderFilePath = missingShader,
            UniformValues = new Dictionary<string, ShaderUniformValue>
            {
                ["noise_tex"] = ShaderUniformValue.FromTexture(missingTex)
            }
        });
        project.AddAudioTrack(new AudioTrack
        {
            TrackId = "aud_1",
            Name = "Voice",
            Clips =
            [
                new AudioTrackClip
                {
                    ClipId = "clip_1",
                    Label = "Line 1",
                    AssetPath = missingAudio,
                    StartTime = 0f,
                    DurationSeconds = 2f
                }
            ]
        });

        var before = ProjectHealthChecker.Inspect(project, library, resolver);
        Assert.True(before.MissingFileCount >= 7);

        // Relink each missing file via undoable ProjectAssetRelinker commands.
        (string Broken, string Fixed)[] pairs =
        [
            (missingChar, fixedChar),
            (missingProp, fixedProp),
            (missingSky, fixedSky),
            (missingLut, fixedLut),
            (missingShader, fixedShader),
            (missingTex, fixedTex),
            (missingAudio, fixedAudio)
        ];

        foreach (var (broken, replacement) in pairs)
        {
            var cmd = ProjectAssetRelinker.BuildRelinkCommand(project, broken, replacement, out var count, resolver);
            Assert.NotNull(cmd);
            Assert.Equal(1, count);
            history.Execute(cmd!, allowMerge: false);
        }

        var after = ProjectHealthChecker.Inspect(project, library, resolver);
        Assert.Equal(0, after.MissingFileCount);
        Assert.DoesNotContain(after.Issues, i => i.Code is "MISSING_ASSET" or "MISSING_SKYBOX" or "MISSING_LUT");

        // Undo the last relink (audio) and verify the broken path returns, then Redo cleanly.
        Assert.True(history.Undo());
        Assert.Equal(missingAudio, project.AudioTracks[0].Clips[0].AssetPath);
        Assert.True(history.Redo());
        Assert.Equal(Path.GetFullPath(fixedAudio), project.AudioTracks[0].Clips[0].AssetPath);

        // Verify suggested file filters for key issue types.
        var skyFilters = ProjectAssetRelinker.GetSuggestedFileFilters(new ProjectHealthIssue
        {
            Severity = ProjectHealthSeverity.Warning,
            Code = "MISSING_SKYBOX",
            Category = "Environment",
            Message = "Missing skybox",
            QuickFixKind = ProjectHealthQuickFixKind.RelinkFile,
            QuickFixTargetId = missingSky
        });
        Assert.Contains(skyFilters, f => f.Contains("*.hdr"));

        var lutFilters = ProjectAssetRelinker.GetSuggestedFileFilters(new ProjectHealthIssue
        {
            Severity = ProjectHealthSeverity.Warning,
            Code = "MISSING_LUT",
            Category = "Environment",
            Message = "Missing LUT",
            QuickFixKind = ProjectHealthQuickFixKind.RelinkFile,
            QuickFixTargetId = missingLut
        });
        Assert.Contains(lutFilters, f => f.Contains("*.cube"));
    }

    [Fact]
    public void McpToolkit_CheckProjectHealth_ReturnsStructuredReport()
    {
        var projectPath = Path.Combine(_tempRoot, "sample.json");
        var project = new SceneProject("proj_mcp", "MCP Check", frameRate: 30);
        File.WriteAllText(projectPath, project.ToJson());

        var env = new ToolkitEnvironment(new ToolkitOptions
        {
            WorkspaceRoot = _tempRoot,
            IncludeUserImportedPacks = false
        });
        var toolkit = new ModularRenderToolkit(env);
        var res = toolkit.CheckProjectHealth(projectPath);
        Assert.NotNull(res);
    }
}
