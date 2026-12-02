using System;
using System.Collections.Generic;
using ModularRender.Core.Animations;
using ModularRender.Core.Graph;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class CompatibilityGraphAndAutoConnectorTests
{
    private static ModularAnimation Anim(
        string packId,
        string groupId,
        string animationId,
        bool loop = true,
        string[]? parentGroups = null,
        string? entryStance = null,
        string? exitStance = null,
        AnimationClipRef? enter = null,
        AnimationClipRef? exit = null,
        string[]? tags = null) => new()
    {
        PackId = packId,
        GroupId = groupId,
        AnimationId = animationId,
        Loop = loop,
        Main = new AnimationClipRef($"clips/{animationId}.glb", animationId, 1.0f),
        Enter = enter,
        Exit = exit,
        ParentGroups = parentGroups ?? [],
        EntryStance = entryStance,
        ExitStance = exitStance,
        Tags = tags ?? []
    };

    [Fact]
    public void CompatibilityGraph_IndexesSameGroupParentGroupAndStanceRules()
    {
        var idle = Anim("builtin", "idle", "stand", entryStance: "standing");
        var walk = Anim("builtin", "locomotion", "walk", parentGroups: ["idle"], entryStance: "standing");
        var crouchWalk = Anim("custom", "locomotion", "crouch_walk", entryStance: "crouching");
        var sit = Anim("builtin", "chair_sit", "sit_idle", entryStance: "sitting");

        var graph = CompatibilityGraph.Build([idle, walk, crouchWalk, sit]);

        Assert.True(graph.TryGetDirectEdge(idle.Id, walk.Id, out var idleToWalk));
        Assert.NotNull(idleToWalk);
        Assert.Equal(CompatibilityReason.ParentGroupAndStanceMatch, idleToWalk.Reason);
        Assert.False(idleToWalk.IsIntraGroup);

        // Shared global group across packs with stance mismatch emits warning flag.
        Assert.True(graph.TryGetDirectEdge(walk.Id, crouchWalk.Id, out var walkToCrouch));
        Assert.NotNull(walkToCrouch);
        Assert.Equal(CompatibilityReason.SameGroup, walkToCrouch.Reason);
        Assert.True(walkToCrouch.HasStanceMismatchWarning);

        // Self-transition on same animation ID is directly compatible.
        Assert.True(graph.TryGetDirectEdge(walk.Id, walk.Id, out var selfEdge));
        Assert.NotNull(selfEdge);
        Assert.True(selfEdge.IsIntraGroup);

        // Standing walk cannot go straight to sitting sit_idle.
        Assert.False(graph.TryGetDirectEdge(walk.Id, sit.Id, out _));

        // Group edges summarize compatibility map.
        var groupEdges = graph.GetGroupEdges(includeIntraGroup: true);
        Assert.Contains(groupEdges, e => e.SourceGroupId == "idle" && e.TargetGroupId == "locomotion");
        Assert.Contains(groupEdges, e => e.SourceGroupId == "locomotion" && e.TargetGroupId == "locomotion" && e.HasStanceMismatchWarning);
    }

    [Fact]
    public void AutoConnector_ShortestPathBridgesThroughDedicatedBridgeAndRespectsMaxHops()
    {
        // walk (moving) -> stop (moving -> standing) -> stand_to_sit (standing -> sitting, bridge) -> sit (sitting)
        var walk = Anim("builtin", "locomotion", "walk", entryStance: "moving", exitStance: "moving");
        var stop = Anim("builtin", "locomotion", "stop", loop: false, entryStance: "moving", exitStance: "standing");
        var standToSit = Anim("builtin", "bridge_sit", "stand_to_sit", loop: false, entryStance: "standing", exitStance: "sitting");
        var longIdleDetour = Anim("builtin", "idle", "stand_idle", loop: true, entryStance: "standing", exitStance: "standing");
        var sit = Anim("builtin", "chair_sit", "sit", entryStance: "sitting", exitStance: "sitting");

        Assert.True(CompatibilityGraph.IsBridgeAnimation(standToSit));
        Assert.False(CompatibilityGraph.IsBridgeAnimation(longIdleDetour));

        var graph = CompatibilityGraph.Build([walk, stop, standToSit, longIdleDetour, sit]);

        // Requires 2 intermediate hops: stop -> stand_to_sit.
        var tooTight = AutoConnector.FindPath(graph, walk.Id, sit.Id, new AutoConnectOptions { MaxHops = 1 });
        Assert.False(tooTight.IsSuccess);

        var solved = AutoConnector.FindPath(graph, walk.Id, sit.Id, new AutoConnectOptions { MaxHops = 3 });
        Assert.True(solved.IsSuccess);
        Assert.False(solved.IsDirect);
        Assert.Equal([stop.Id, standToSit.Id], solved.IntermediateAnimationIds);
        Assert.Equal([walk.Id, stop.Id, standToSit.Id, sit.Id], solved.PathAnimationIds);
    }

    [Fact]
    public void AutoConnector_PreventsCyclesAndConsecutiveIntraGroupMeandering()
    {
        // Graph with cycle A <-> B and intra-group chain walk -> jog -> stop -> sit.
        var walk = Anim("b", "locomotion", "walk", entryStance: "moving", exitStance: "moving");
        var jog = Anim("b", "locomotion", "jog", entryStance: "moving", exitStance: "moving");
        var stop = Anim("b", "locomotion", "stop", loop: false, entryStance: "moving", exitStance: "standing");
        var sit = Anim("b", "chair_sit", "sit", entryStance: "standing", exitStance: "sitting");

        var graph = CompatibilityGraph.Build([walk, jog, stop, sit]);

        // Collect all random bridge candidates with high max hops; none should bounce walk -> jog -> stop -> sit.
        for (var seed = 0; seed < 10; seed++)
        {
            var res = AutoConnector.FindPath(graph, walk.Id, sit.Id, new AutoConnectOptions
            {
                Mode = AutoConnectMode.RandomBridge,
                MaxHops = 5,
                Seed = seed
            });

            Assert.True(res.IsSuccess);
            Assert.Equal([stop.Id], res.IntermediateAnimationIds);
        }
    }

    [Fact]
    public void AutoConnector_AppliesTagFiltersAndDeterministicRandomBridgeSeeds()
    {
        var start = Anim("b", "start_grp", "start", entryStance: "a", exitStance: "a");
        var casualBridge = Anim("b", "bridge_casual", "casual_step", loop: false, entryStance: "a", exitStance: "b", tags: ["casual"]);
        var dramaticBridge = Anim("b", "bridge_dramatic", "dramatic_spin", loop: false, entryStance: "a", exitStance: "b", tags: ["dramatic"]);
        var goal = Anim("b", "goal_grp", "goal", entryStance: "b", exitStance: "b");

        var graph = CompatibilityGraph.Build([start, casualBridge, dramaticBridge, goal]);

        // Tag filter forces dramatic bridge.
        var dramaticOnly = AutoConnector.FindPath(graph, start.Id, goal.Id, new AutoConnectOptions
        {
            RequiredTags = ["dramatic"]
        });
        Assert.True(dramaticOnly.IsSuccess);
        Assert.Equal([dramaticBridge.Id], dramaticOnly.IntermediateAnimationIds);

        // Excluded tag filters out dramatic bridge.
        var noDramatic = AutoConnector.FindPath(graph, start.Id, goal.Id, new AutoConnectOptions
        {
            ExcludedTags = ["dramatic"]
        });
        Assert.True(noDramatic.IsSuccess);
        Assert.Equal([casualBridge.Id], noDramatic.IntermediateAnimationIds);

        // Random bridge is 100% deterministic for identical seed and explores both candidates across seeds.
        var chosenBySeed = new HashSet<string>(StringComparer.Ordinal);
        for (var seed = 0; seed < 20; seed++)
        {
            var run1 = AutoConnector.FindPath(graph, start.Id, goal.Id, new AutoConnectOptions
            {
                Mode = AutoConnectMode.RandomBridge,
                Seed = seed
            });
            var run2 = AutoConnector.FindPath(graph, start.Id, goal.Id, new AutoConnectOptions
            {
                Mode = AutoConnectMode.RandomBridge,
                Seed = seed
            });

            Assert.True(run1.IsSuccess);
            Assert.Equal(run1.IntermediateAnimationIds, run2.IntermediateAnimationIds);
            chosenBySeed.Add(run1.IntermediateAnimationIds[0]);
        }

        Assert.Contains(casualBridge.Id, chosenBySeed);
        Assert.Contains(dramaticBridge.Id, chosenBySeed);
    }
}
