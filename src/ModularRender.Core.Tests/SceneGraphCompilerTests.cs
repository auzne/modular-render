using System.Collections.Generic;
using System.Linq;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;
using ModularRender.Core.Compiler;
using ModularRender.Core.Graph;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class SceneGraphCompilerTests
{
    private sealed class DictionaryClipMetadataProvider(Dictionary<string, float> durations) : IClipMetadataProvider
    {
        public bool TryGetDurationSeconds(AnimationClipRef clipRef, out float durationSeconds)
            => durations.TryGetValue(clipRef.Clip, out durationSeconds);
    }

    private static AnimationLibrary CreateStandardLibrary()
    {
        var library = new AnimationLibrary();
        library.RegisterPack(new AnimationPackManifest
        {
            PackId = "builtin",
            Name = "Builtin Test Pack",
            Animations =
            [
                new ModularAnimation
                {
                    GroupId = "idle",
                    AnimationId = "stand",
                    Loop = true,
                    Main = new AnimationClipRef("clips/stand.glb", "Stand", 2.0f),
                    NeutralPoints = [0.0f],
                    DefaultBlendSeconds = 0.2f,
                    EntryStance = "standing",
                    ExitStance = "standing"
                },
                new ModularAnimation
                {
                    GroupId = "locomotion",
                    AnimationId = "walk",
                    Loop = true,
                    Main = new AnimationClipRef("clips/walk.glb", "Walk", 1.0f),
                    Enter = new AnimationClipRef("clips/walk_start.glb", "WalkStart", 0.4f),
                    Exit = new AnimationClipRef("clips/walk_stop.glb", "WalkStop", 0.5f),
                    NeutralPoints = [0.0f, 0.5f],
                    DefaultBlendSeconds = 0.15f,
                    ParentGroups = ["idle"],
                    EntryStance = "standing",
                    ExitStance = "standing"
                },
                new ModularAnimation
                {
                    GroupId = "locomotion",
                    AnimationId = "run",
                    Loop = true,
                    Main = new AnimationClipRef("clips/run.glb", "Run", 0.8f),
                    Enter = new AnimationClipRef("clips/run_start.glb", "RunStart", 0.3f),
                    // No explicit Exit -> should reverse Enter on cross-group exit!
                    NeutralPoints = [0.0f, 0.5f],
                    DefaultBlendSeconds = 0.15f,
                    ParentGroups = ["idle"],
                    EntryStance = "standing",
                    ExitStance = "standing"
                },
                new ModularAnimation
                {
                    GroupId = "bridge_sit",
                    AnimationId = "stand_to_sit",
                    Loop = false,
                    Main = new AnimationClipRef("clips/stand_to_sit.glb", "StandToSit", 0.6f),
                    NeutralPoints = [0.0f],
                    DefaultBlendSeconds = 0.1f,
                    EntryStance = "standing",
                    ExitStance = "sitting"
                },
                new ModularAnimation
                {
                    GroupId = "chair_sit",
                    AnimationId = "sit_idle",
                    Loop = true,
                    Main = new AnimationClipRef("clips/sit.glb", "SitIdle", 2.0f),
                    Enter = new AnimationClipRef("clips/sit_settle.glb", "SitSettle", 0.3f),
                    NeutralPoints = [0.0f],
                    DefaultBlendSeconds = 0.1f,
                    EntryStance = "sitting",
                    ExitStance = "sitting"
                }
            ]
        });

        return library;
    }

    [Fact]
    public void Compile_IntraGroupSwitch_SkipsEnterExitAlignsNeutralPointAndCrossfades()
    {
        var library = CreateStandardLibrary();
        var graph = new SceneFlowGraph("intra_group");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_walk",
            AnimationId = "builtin/locomotion:walk",
            // 1.2s on a 1.0s clip with neutral_points [0.0, 0.5] should advance to 1.5s (phase 0.5)!
            Parameters = new NodeParameters { DurationSeconds = 1.2f }
        });
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_run",
            AnimationId = "builtin/locomotion:run",
            Parameters = new NodeParameters { LoopCount = 1, Mirror = true }
        });
        graph.AddLink(new SceneFlowLink
        {
            LinkId = "l1",
            FromNodeId = "n_walk",
            ToNodeId = "n_run"
        });
        graph.SetEntryNode("n_walk");

        var track = SceneGraphCompiler.Compile(graph, library);

        Assert.False(track.HasErrors);
        // Intra-group switch skips walk.exit and run.enter -> only 2 Main segments.
        Assert.Equal(2, track.Segments.Count);
        Assert.All(track.Segments, s => Assert.Equal(ClipRole.Main, s.Role));

        var walkSeg = track.Segments[0];
        var runSeg = track.Segments[1];

        Assert.Equal(0.0f, walkSeg.StartTime, precision: 4);
        Assert.Equal(1.5f, walkSeg.EndTime, precision: 4);
        Assert.Equal(0.5f, walkSeg.ExitNormalizedPhase, precision: 4);

        // Run enters at matching neutral point 0.5, overlapping by default 0.15s crossfade.
        Assert.Equal(0.5f, runSeg.StartNormalizedTime, precision: 4);
        Assert.Equal(1.35f, runSeg.StartTime, precision: 4);
        Assert.Equal(2.15f, runSeg.EndTime, precision: 4);
        Assert.True(runSeg.Mirror);

        Assert.Single(track.Crossfades);
        var fade = track.Crossfades[0];
        Assert.Equal(TransitionKind.IntraGroupSwitch, fade.TransitionKind);
        Assert.Equal(1.35f, fade.StartTime, precision: 4);
        Assert.Equal(1.50f, fade.EndTime, precision: 4);

        // Deterministic evaluation mid-crossfade (t = 1.425 -> alpha = 0.5).
        var midSample = track.Evaluate(1.425f);
        Assert.NotNull(midSample.Primary);
        Assert.NotNull(midSample.Secondary);
        Assert.Equal(0.5f, midSample.BlendWeight, precision: 4);
        Assert.Equal(0.5f, midSample.Primary.Weight, precision: 4);
        Assert.Equal(0.5f, midSample.Secondary.Weight, precision: 4);
        Assert.Equal(0.425f, midSample.Primary.LocalClipTimeSeconds, precision: 4);
        // Run starts at phase 0.5 * 0.8s = 0.4s, plus 0.075s elapsed = 0.475s.
        Assert.Equal(0.475f, midSample.Secondary.LocalClipTimeSeconds, precision: 4);
    }

    [Fact]
    public void Compile_CrossGroupTransition_PlaysEnterExitAndReversesEnterWhenExitMissing()
    {
        var library = CreateStandardLibrary();
        var graph = new SceneFlowGraph("cross_group");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_idle1",
            AnimationId = "builtin/idle:stand",
            Parameters = new NodeParameters { LoopCount = 1 } // 2.0s
        });
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_run",
            AnimationId = "builtin/locomotion:run",
            Parameters = new NodeParameters { LoopCount = 1 } // enter 0.3s, main 0.8s, reversed enter exit 0.3s
        });
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_idle2",
            AnimationId = "builtin/idle:stand",
            Parameters = new NodeParameters { LoopCount = 1 } // 2.0s
        });
        graph.AddLink(new SceneFlowLink { LinkId = "l1", FromNodeId = "n_idle1", ToNodeId = "n_run" });
        graph.AddLink(new SceneFlowLink { LinkId = "l2", FromNodeId = "n_run", ToNodeId = "n_idle2" });
        graph.SetEntryNode("n_idle1");

        var track = SceneGraphCompiler.Compile(graph, library);

        Assert.False(track.HasErrors);
        Assert.Equal(5, track.Segments.Count);
        Assert.Equal(ClipRole.Main, track.Segments[0].Role);              // idle1 main
        Assert.Equal(ClipRole.Enter, track.Segments[1].Role);             // run enter
        Assert.Equal(ClipRole.Main, track.Segments[2].Role);              // run main
        Assert.Equal(ClipRole.ReversedEnterExit, track.Segments[3].Role); // run reversed enter as exit
        Assert.Equal(ClipRole.Main, track.Segments[4].Role);              // idle2 main

        var reversedExit = track.Segments[3];
        Assert.True(reversedExit.Reversed);
        Assert.Equal("RunStart", reversedExit.Clip.Clip);
        Assert.Equal(1.0f, reversedExit.StartNormalizedTime);

        // Verify reversed clip evaluation runs backward from 0.3s -> 0.0s.
        var midReverseTime = reversedExit.StartTime + (reversedExit.Duration * 0.5f);
        Assert.Equal(0.15f, reversedExit.EvaluateClipTime(midReverseTime), precision: 4);
        Assert.Equal(0.0f, reversedExit.EvaluateClipTime(reversedExit.EndTime), precision: 4);

        // Crossfade 0: idle1.Main -> run.Enter (0.15s); Crossfade 1: run.ReversedExit -> idle2.Main (0.2s).
        Assert.Equal(2, track.Crossfades.Count);
        Assert.Equal(0.15f, track.Crossfades[0].Duration, precision: 4);
        Assert.Equal(0.20f, track.Crossfades[1].Duration, precision: 4);
    }

    [Fact]
    public void Compile_AutoBridgesIncompatibleLinkAndReportsResolvedBridge()
    {
        var library = CreateStandardLibrary();
        var graph = new SceneFlowGraph("auto_bridge");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_walk",
            AnimationId = "builtin/locomotion:walk",
            Parameters = new NodeParameters { LoopCount = 1 }
        });
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_sit",
            AnimationId = "builtin/chair_sit:sit_idle",
            Parameters = new NodeParameters { LoopCount = 1 }
        });
        graph.AddLink(new SceneFlowLink
        {
            LinkId = "l_walk_to_sit",
            FromNodeId = "n_walk",
            ToNodeId = "n_sit"
        });
        graph.SetEntryNode("n_walk");

        var track = SceneGraphCompiler.Compile(graph, library);

        Assert.False(track.HasErrors);
        Assert.Single(track.ResolvedBridges);
        Assert.Equal(["builtin/bridge_sit:stand_to_sit"], track.ResolvedBridges[0].IntermediateAnimationIds);
        Assert.Contains(track.Diagnostics, d => d.Code == "AUTO_BRIDGED" && d.Severity == DiagnosticSeverity.Info);

        // Segments: walk.Main, walk.Exit, stand_to_sit.Main (bridge), sit_idle.Enter, sit_idle.Main.
        Assert.Equal(5, track.Segments.Count);
        Assert.True(track.Segments[2].IsBridgeSegment);
        Assert.Equal("builtin/bridge_sit:stand_to_sit", track.Segments[2].AnimationId);

        // Expanding the bridge into explicit nodes yields the exact same total duration and segment sequence.
        var expand = new ExpandBridgeCommand(graph, "l_walk_to_sit", track.ResolvedBridges[0].IntermediateAnimationIds);
        expand.Execute();
        var expandedTrack = SceneGraphCompiler.Compile(graph, library);

        Assert.False(expandedTrack.HasErrors);
        Assert.Empty(expandedTrack.ResolvedBridges);
        Assert.Equal(track.TotalDuration, expandedTrack.TotalDuration, precision: 4);
        Assert.Equal(track.Segments.Select(s => (s.AnimationId, s.Role)), expandedTrack.Segments.Select(s => (s.AnimationId, s.Role)));
    }

    [Fact]
    public void Compile_UsesClipMetadataProviderFallbackAndErrorsWhenDurationMissing()
    {
        var library = new AnimationLibrary();
        library.RegisterAnimation(new ModularAnimation
        {
            PackId = "p",
            GroupId = "idle",
            AnimationId = "uncached",
            Main = new AnimationClipRef("clips/uncached.glb", "UncachedClip")
        });

        var graph = new SceneFlowGraph("fallback");
        graph.AddNode(new SceneFlowNode { NodeId = "n1", AnimationId = "p/idle:uncached" });
        graph.SetEntryNode("n1");

        var failed = SceneGraphCompiler.Compile(graph, library);
        Assert.True(failed.HasErrors);
        Assert.Contains(failed.Diagnostics, d => d.Code == "MISSING_CLIP_DURATION");

        var provider = new DictionaryClipMetadataProvider(new Dictionary<string, float>
        {
            ["UncachedClip"] = 3.0f
        });
        var succeeded = SceneGraphCompiler.Compile(graph, library, clipMetadataProvider: provider);
        Assert.False(succeeded.HasErrors);
        Assert.Equal(3.0f, succeeded.TotalDuration, precision: 4);
    }

    [Fact]
    public void Compile_ReportsGraphErrorsForCyclesBranchesAndDisabledAutoBridge()
    {
        var library = CreateStandardLibrary();

        // Cycle test
        var cycleGraph = new SceneFlowGraph("cycle");
        cycleGraph.AddNode(new SceneFlowNode { NodeId = "a", AnimationId = "builtin/idle:stand" });
        cycleGraph.AddNode(new SceneFlowNode { NodeId = "b", AnimationId = "builtin/locomotion:walk" });
        cycleGraph.AddLink(new SceneFlowLink { LinkId = "l1", FromNodeId = "a", ToNodeId = "b" });
        cycleGraph.AddLink(new SceneFlowLink { LinkId = "l2", FromNodeId = "b", ToNodeId = "a" });
        cycleGraph.SetEntryNode("a");

        var cycleTrack = SceneGraphCompiler.Compile(cycleGraph, library);
        Assert.True(cycleTrack.HasErrors);
        Assert.Contains(cycleTrack.Diagnostics, d => d.Code == "GRAPH_CYCLE");

        // Soft override vs disabled bridge on incompatible link
        var incompatGraph = new SceneFlowGraph("incompat");
        incompatGraph.AddNode(new SceneFlowNode { NodeId = "w", AnimationId = "builtin/locomotion:walk" });
        incompatGraph.AddNode(new SceneFlowNode { NodeId = "s", AnimationId = "builtin/chair_sit:sit_idle" });
        incompatGraph.AddLink(new SceneFlowLink
        {
            LinkId = "l_no_bridge",
            FromNodeId = "w",
            ToNodeId = "s",
            BridgeConfig = new SmartBridgeConfig { Enabled = false }
        });
        incompatGraph.SetEntryNode("w");

        var blocked = SceneGraphCompiler.Compile(incompatGraph, library);
        Assert.True(blocked.HasErrors);
        Assert.Contains(blocked.Diagnostics, d => d.Code == "INCOMPATIBLE_LINK");

        incompatGraph.UpdateLink(incompatGraph.Links["l_no_bridge"] with { AllowSoftOverride = true });
        var overridden = SceneGraphCompiler.Compile(incompatGraph, library);
        Assert.False(overridden.HasErrors);
        Assert.Contains(overridden.Diagnostics, d => d.Code == "SOFT_OVERRIDE_TRANSITION" && d.Severity == DiagnosticSeverity.Warning);
    }

    [Fact]
    public void Compile_HonorsSpeedNeutralOverrideBlendClampAndInitialFinalClips()
    {
        var library = CreateStandardLibrary();
        var graph = new SceneFlowGraph("params_test");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n1",
            AnimationId = "builtin/locomotion:walk",
            // Speed 2.0 -> enter 0.2s, main 1.0s/2 = 0.5s, exit 0.25s; NeutralPointOverride 0.75 on 0.2s duration -> plays 0.75 * 0.5s = 0.375s
            Parameters = new NodeParameters
            {
                Speed = 2.0f,
                DurationSeconds = 0.2f,
                NeutralPointOverride = 0.75f
            }
        });
        graph.SetEntryNode("n1");

        var track = SceneGraphCompiler.Compile(graph, library, options: new CompileOptions
        {
            PlayInitialEnterClip = true,
            PlayFinalExitClip = true
        });

        Assert.False(track.HasErrors);
        Assert.Equal(3, track.Segments.Count);
        Assert.Equal(ClipRole.Enter, track.Segments[0].Role);
        Assert.Equal(0.2f, track.Segments[0].Duration, precision: 4);

        Assert.Equal(ClipRole.Main, track.Segments[1].Role);
        Assert.Equal(0.375f, track.Segments[1].Duration, precision: 4);
        Assert.Equal(0.75f, track.Segments[1].ExitNormalizedPhase, precision: 4);

        Assert.Equal(ClipRole.Exit, track.Segments[2].Role);
        Assert.Equal(0.25f, track.Segments[2].Duration, precision: 4);
        Assert.Equal(0.825f, track.TotalDuration, precision: 4);

        // Verify Evaluate() at 0.1s inside Enter (speed 2.0 -> 0.2s local clip time).
        var sample = track.Evaluate(0.1f);
        Assert.NotNull(sample.Primary);
        Assert.Equal(0.2f, sample.Primary.LocalClipTimeSeconds, precision: 4);
    }

    [Fact]
    public void Compile_EmitsStanceMismatchBlendClampAndAmbiguousGraphDiagnostics()
    {
        var library = CreateStandardLibrary();
        library.RegisterAnimation(new ModularAnimation
        {
            PackId = "extra",
            GroupId = "locomotion",
            AnimationId = "crouch_walk",
            Main = new AnimationClipRef("clips/crouch_walk.glb", "CrouchWalk", 0.5f),
            EntryStance = "crouching",
            ExitStance = "crouching"
        });

        var graph = new SceneFlowGraph("warnings");
        graph.AddNode(new SceneFlowNode { NodeId = "w1", AnimationId = "builtin/locomotion:walk" });
        graph.AddNode(new SceneFlowNode { NodeId = "w2", AnimationId = "extra/locomotion:crouch_walk" });
        graph.AddLink(new SceneFlowLink
        {
            LinkId = "l_warn",
            FromNodeId = "w1",
            ToNodeId = "w2",
            BlendSecondsOverride = 5.0f // exceeds 0.5s segment -> must clamp with warning
        });
        graph.SetEntryNode("w1");

        var track = SceneGraphCompiler.Compile(graph, library);
        Assert.False(track.HasErrors);
        Assert.Contains(track.Diagnostics, d => d.Code == "STANCE_MISMATCH" && d.Severity == DiagnosticSeverity.Warning);
        Assert.Contains(track.Diagnostics, d => d.Code == "BLEND_CLAMPED" && d.Severity == DiagnosticSeverity.Warning);
        Assert.Single(track.Crossfades);
        Assert.Equal(0.5f, track.Crossfades[0].Duration, precision: 4);

        // Ambiguous branching diagnostic
        graph.AddNode(new SceneFlowNode { NodeId = "w3", AnimationId = "builtin/locomotion:run" });
        graph.AddLink(new SceneFlowLink { LinkId = "l_branch", FromNodeId = "w1", ToNodeId = "w3" });
        var branched = SceneGraphCompiler.Compile(graph, library);
        Assert.True(branched.HasErrors);
        Assert.Contains(branched.Diagnostics, d => d.Code == "AMBIGUOUS_BRANCH");

        // Ambiguous entry node when EntryNodeId is unset and two roots exist
        var multiRoot = new SceneFlowGraph("multi_root");
        multiRoot.AddNode(new SceneFlowNode { NodeId = "r1", AnimationId = "builtin/idle:stand" });
        multiRoot.AddNode(new SceneFlowNode { NodeId = "r2", AnimationId = "builtin/idle:stand" });
        var multiRootTrack = SceneGraphCompiler.Compile(multiRoot, library);
        Assert.True(multiRootTrack.HasErrors);
        Assert.Contains(multiRootTrack.Diagnostics, d => d.Code == "AMBIGUOUS_ENTRY_NODE");
    }
}
