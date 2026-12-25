using System;
using System.IO;
using System.Linq;
using ModularRender.Core.Animations;
using ModularRender.Core.Graph;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;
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
        Assert.Contains(report.Issues, i => i.Code == "MISSING_PACK");
        Assert.Contains(report.Issues, i => i.Code == "MISSING_SKYBOX");
        Assert.Contains(report.Issues, i => i.Code == "MISSING_ASSET");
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
