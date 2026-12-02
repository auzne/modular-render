using System;
using Godot;
using ModularRender.App.Rigging;
using ModularRender.Core.Animations;
using ModularRender.Core.Compiler;
using ModularRender.Core.Graph;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;

using CoreAnimationLibrary = ModularRender.Core.Packs.AnimationLibrary;

namespace ModularRender.App;

public partial class MainWorkspace : Control
{
    private readonly GltfHumanoidRigAdapter _rigAdapter = new();
    private readonly CoreAnimationLibrary _animationLibrary = new();
    private CompiledTrackPlayer? _trackPlayer;
    private float _playbackTime;

    public override void _Ready()
    {
        GD.Print($"Modular Render initialized (ModularAnimation schema v{ModularAnimation.CurrentSchemaVersion}).");
        InitializeStarterHumanoidPreview();
    }

    public override void _Process(double delta)
    {
        if (_trackPlayer?.CurrentTrack is not { TotalDuration: > 0f } track)
            return;

        _playbackTime += (float)delta;
        if (_playbackTime > track.TotalDuration)
            _playbackTime %= track.TotalDuration;

        _trackPlayer.ApplyTime(_playbackTime);
    }

    private void InitializeStarterHumanoidPreview()
    {
        var starterPackDir = BuiltinPackLocator.FindStarterPackDirectory();
        var humanoidPath = BuiltinPackLocator.FindStarterHumanoidPath();
        if (starterPackDir is null || humanoidPath is null)
        {
            GD.PushWarning("Starter humanoid pack not found; skipping default character preview.");
            return;
        }

        var loadResult = AnimationPackLoader.LoadFromDirectory(starterPackDir);
        if (!loadResult.IsSuccess || loadResult.Manifest is null)
        {
            GD.PushError($"Failed to load starter pack: {string.Join("; ", loadResult.Errors)}");
            return;
        }

        _animationLibrary.RegisterPack(loadResult.Manifest);
        var compatibilityGraph = CompatibilityGraph.Build(_animationLibrary);

        var loadedRig = _rigAdapter.LoadCharacter(humanoidPath);
        var viewport = GetNodeOrNull<SubViewport>("RootVBox/MainVSplit/TopHSplit/ViewportPanel/ViewportContainer/SceneViewport");
        if (viewport is not null)
            viewport.AddChild(loadedRig.RootNode);

        GD.Print(
            $"Loaded character '{loadedRig.BoneMapping.CharacterName}' via {_rigAdapter.FormatName}: " +
            $"{loadedRig.BoneMapping.MappedBones.Count}/{loadedRig.BoneMapping.AllSkeletonBones.Count} bones mapped " +
            $"(valid humanoid: {loadedRig.BoneMapping.IsValidHumanoid}).");

        // Build a starter chain demonstrating cross-group enter, intra-group neutral-point switch,
        // reversed-enter exit, and automatic shortest-path bridging into sit_idle.
        var demoGraph = new SceneFlowGraph("starter_demo");
        demoGraph.AddNode(new SceneFlowNode
        {
            NodeId = "n_stand",
            AnimationId = "builtin_starter/idle:stand_relaxed",
            Position = new GraphPosition(40, 120),
            Parameters = new NodeParameters { DurationSeconds = 1.2f }
        });
        demoGraph.AddNode(new SceneFlowNode
        {
            NodeId = "n_walk",
            AnimationId = "builtin_starter/locomotion:walk_casual",
            Position = new GraphPosition(300, 120),
            Parameters = new NodeParameters { LoopCount = 1 }
        });
        demoGraph.AddNode(new SceneFlowNode
        {
            NodeId = "n_run",
            AnimationId = "builtin_starter/locomotion:run_energetic",
            Position = new GraphPosition(560, 120),
            Parameters = new NodeParameters { LoopCount = 2 }
        });
        demoGraph.AddNode(new SceneFlowNode
        {
            NodeId = "n_sit",
            AnimationId = "builtin_starter/chair_sit:sit_idle",
            Position = new GraphPosition(820, 120),
            Parameters = new NodeParameters { DurationSeconds = 1.5f }
        });
        demoGraph.AddLink(new SceneFlowLink { LinkId = "l1", FromNodeId = "n_stand", ToNodeId = "n_walk" });
        demoGraph.AddLink(new SceneFlowLink { LinkId = "l2", FromNodeId = "n_walk", ToNodeId = "n_run" });
        demoGraph.AddLink(new SceneFlowLink { LinkId = "l3", FromNodeId = "n_run", ToNodeId = "n_sit" });
        demoGraph.SetEntryNode("n_stand");

        var clipProvider = new GltfClipMetadataProvider(_rigAdapter, starterPackDir);
        var compiledTrack = SceneGraphCompiler.Compile(
            demoGraph,
            _animationLibrary,
            compatibilityGraph,
            clipProvider);

        if (compiledTrack.HasErrors)
        {
            foreach (var diag in compiledTrack.Diagnostics)
                GD.PushError($"[{diag.Code}] {diag.Message}");
            return;
        }

        _trackPlayer = new CompiledTrackPlayer(loadedRig, _rigAdapter, starterPackDir);
        _trackPlayer.SetTrack(compiledTrack);

        // Verify deterministic sampling across multiple timestamps (start, mid-crossfade, bridged segment).
        _trackPlayer.ApplyTime(0f);
        var midSample = _trackPlayer.ApplyTime(compiledTrack.TotalDuration * 0.5f);
        var midBones = _trackPlayer.LastAppliedBoneCount;
        var sitSample = _trackPlayer.ApplyTime(compiledTrack.TotalDuration - 0.1f);
        var hipsIdx = loadedRig.Skeleton.FindBone("Hips");
        var sitHipsY = hipsIdx >= 0 ? loadedRig.Skeleton.GetBonePosePosition(hipsIdx).Y : 0f;

        GD.Print(
            $"Starter chain compiled cleanly: {compiledTrack.Segments.Count} segments, " +
            $"{compiledTrack.Crossfades.Count} crossfades, {compiledTrack.ResolvedBridges.Count} auto-bridge(s), " +
            $"duration={compiledTrack.TotalDuration:0.00}s (mid: {midSample?.Primary?.Segment.AnimationId ?? "none"} [{midBones} bones posed], " +
            $"end: {sitSample?.Primary?.Segment.AnimationId ?? "none"} hips.Y={sitHipsY:0.00}m).");

        _trackPlayer.ApplyTime(0f);
    }
}
