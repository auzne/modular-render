using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;
using ModularRender.Core.Commands;
using ModularRender.Core.Compiler;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class HardeningAndRetargetingTests
{
    [Fact]
    public void MultiPackAssetResolver_ResolvesSameRelativePathAcrossDirectoryAndArchivePacks()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"mr_resolver_test_{Guid.NewGuid():N}");
        var dirPackRoot = Path.Combine(tempRoot, "dir_pack");
        var archivePath = Path.Combine(tempRoot, "zip_pack.mrpack");
        var cacheRoot = Path.Combine(tempRoot, "cache");
        Directory.CreateDirectory(Path.Combine(dirPackRoot, "clips"));

        try
        {
            byte[] dirPayload = [1, 2, 3, 4];
            byte[] zipPayload = [9, 8, 7, 6, 5];
            File.WriteAllBytes(Path.Combine(dirPackRoot, "clips", "walk.glb"), dirPayload);

            var zipManifest = new AnimationPackManifest
            {
                PackId = "zip_pack",
                Name = "Zip Pack",
                Animations =
                [
                    new ModularAnimation
                    {
                        GroupId = "locomotion",
                        AnimationId = "walk",
                        Main = new AnimationClipRef("clips/walk.glb", "Walk", 1.0f)
                    }
                ]
            };
            AnimationPackLoader.SaveToArchive(
                zipManifest,
                archivePath,
                new Dictionary<string, byte[]> { ["clips/walk.glb"] = zipPayload });

            var resolver = new MultiPackAssetResolver(cacheRoot);
            resolver.RegisterDirectoryPack("dir_pack", dirPackRoot);
            resolver.RegisterArchivePack("zip_pack", archivePath);

            Assert.True(resolver.TryReadBytes("dir_pack", "clips/walk.glb", out var readDir));
            Assert.Equal(dirPayload, readDir);

            Assert.True(resolver.TryReadBytes("zip_pack", "clips/walk.glb", out var readZip));
            Assert.Equal(zipPayload, readZip);

            Assert.True(resolver.TryResolveFilePath("zip_pack", "clips/walk.glb", out var extractedPath));
            Assert.True(File.Exists(extractedPath));
            Assert.Equal(zipPayload, File.ReadAllBytes(extractedPath));

            // Path traversal must be rejected.
            Assert.False(resolver.TryResolveFilePath("dir_pack", "../escape.glb", out _));
            Assert.False(resolver.TryReadBytes("zip_pack", "../escape.glb", out _));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void SceneGraphCompiler_PreventsOverlappingCrossfadesAndWarnsOnUnreachableNodes()
    {
        var library = new AnimationLibrary();
        library.RegisterAnimation(new ModularAnimation
        {
            PackId = "p",
            GroupId = "locomotion",
            AnimationId = "a",
            Main = new AnimationClipRef("a.glb", "A", 1.0f),
            DefaultBlendSeconds = 0.25f,
            RootVelocityMetersPerSecond = 1.2f
        });
        library.RegisterAnimation(new ModularAnimation
        {
            PackId = "p",
            GroupId = "locomotion",
            AnimationId = "short_mid",
            Loop = false,
            Main = new AnimationClipRef("m.glb", "M", 0.30f),
            DefaultBlendSeconds = 0.20f
        });
        library.RegisterAnimation(new ModularAnimation
        {
            PackId = "p",
            GroupId = "locomotion",
            AnimationId = "b",
            Main = new AnimationClipRef("b.glb", "B", 1.0f),
            DefaultBlendSeconds = 0.25f
        });

        var graph = new SceneFlowGraph("disjoint_fades");
        graph.AddNode(new SceneFlowNode { NodeId = "n1", AnimationId = "p/locomotion:a" });
        graph.AddNode(new SceneFlowNode { NodeId = "n2", AnimationId = "p/locomotion:short_mid" });
        graph.AddNode(new SceneFlowNode { NodeId = "n3", AnimationId = "p/locomotion:b" });
        graph.AddNode(new SceneFlowNode { NodeId = "n_orphan", AnimationId = "p/locomotion:a" });
        graph.AddLink(new SceneFlowLink { LinkId = "l1", FromNodeId = "n1", ToNodeId = "n2" });
        graph.AddLink(new SceneFlowLink { LinkId = "l2", FromNodeId = "n2", ToNodeId = "n3" });
        graph.SetEntryNode("n1");

        var track = SceneGraphCompiler.Compile(graph, library);

        Assert.False(track.HasErrors);
        Assert.Equal(2, track.Crossfades.Count);
        // Crossfade 0 is [0.80, 1.00]; short_mid ends at 1.10, leaving only 0.10s unblended tail -> Crossfade 1 must clamp to [1.00, 1.10]!
        Assert.True(track.Crossfades[1].StartTime >= track.Crossfades[0].EndTime - 1e-4f);
        Assert.Equal(0.10f, track.Crossfades[1].Duration, precision: 4);
        Assert.Contains(track.Diagnostics, d => d.Code == "BLEND_CLAMPED" && d.Severity == DiagnosticSeverity.Warning);
        Assert.Contains(track.Diagnostics, d => d.Code == "UNREACHABLE_NODE" && d.NodeId == "n_orphan");
        Assert.Equal("p", track.Segments[0].PackId);
        Assert.Equal(1.2f, track.Segments[0].RootVelocityMetersPerSecond);
    }

    [Fact]
    public void CommandHistory_CoalescesConsecutiveParameterAndMoveEditsOnSameNode()
    {
        var graph = new SceneFlowGraph("coalesce");
        var history = new CommandHistory();

        history.Execute(new AddNodeCommand(graph, new SceneFlowNode
        {
            NodeId = "n1",
            AnimationId = "p/idle:stand",
            Position = new GraphPosition(0, 0),
            Parameters = new NodeParameters { Speed = 1.0f }
        }));

        // Simulate 4 rapid SpinBox nudges on the same node.
        history.Execute(new UpdateNodeParametersCommand(graph, "n1", new NodeParameters { Speed = 1.1f }));
        history.Execute(new UpdateNodeParametersCommand(graph, "n1", new NodeParameters { Speed = 1.2f }));
        history.Execute(new UpdateNodeParametersCommand(graph, "n1", new NodeParameters { Speed = 1.3f }));
        history.Execute(new UpdateNodeParametersCommand(graph, "n1", new NodeParameters { Speed = 1.4f }));

        // AddNode + 1 coalesced UpdateNodeParameters = 2 undo steps total!
        Assert.Equal(2, history.UndoCount);
        Assert.Equal(1.4f, graph.Nodes["n1"].Parameters.Speed);

        Assert.True(history.Undo());
        Assert.Equal(1.0f, graph.Nodes["n1"].Parameters.Speed);

        Assert.True(history.Redo());
        Assert.Equal(1.4f, graph.Nodes["n1"].Parameters.Speed);

        // Consecutive MoveNodeCommands also coalesce unless allowMerge: false.
        history.Execute(new MoveNodeCommand(graph, "n1", new GraphPosition(10, 20)));
        history.Execute(new MoveNodeCommand(graph, "n1", new GraphPosition(50, 80)));
        Assert.Equal(3, history.UndoCount);
        Assert.True(history.Undo());
        Assert.Equal(new GraphPosition(0, 0), graph.Nodes["n1"].Position);
    }

    [Fact]
    public void SceneFlowGraph_UpdateLinkRejectsDuplicateEndpoints()
    {
        var graph = new SceneFlowGraph("dup_check");
        graph.AddNode(new SceneFlowNode { NodeId = "a", AnimationId = "p/g:1" });
        graph.AddNode(new SceneFlowNode { NodeId = "b", AnimationId = "p/g:2" });
        graph.AddNode(new SceneFlowNode { NodeId = "c", AnimationId = "p/g:3" });
        graph.AddLink(new SceneFlowLink { LinkId = "l1", FromNodeId = "a", ToNodeId = "b" });
        graph.AddLink(new SceneFlowLink { LinkId = "l2", FromNodeId = "a", ToNodeId = "c" });

        Assert.Throws<InvalidOperationException>(() =>
            graph.UpdateLink(graph.Links["l2"] with { ToNodeId = "b" }));
    }

    [Fact]
    public void HumanoidRetargetMath_PreservesRestPoseTransfersWorldDeltaAndScalesHipHeight()
    {
        // Source bone has 90 deg Z roll in rest pose; target bone has identity rest pose.
        var srcParentWorld = Quaternion.Identity;
        var srcBoneWorld = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI * 0.5f);
        var srcLocalRest = Quaternion.Inverse(srcParentWorld) * srcBoneWorld;

        var tgtParentWorld = Quaternion.Identity;
        var tgtBoneWorld = Quaternion.Identity;

        // 1. Source at rest -> target must remain at exact target rest (Identity).
        var retargetedRest = HumanoidRetargetMath.RetargetLocalRotation(
            srcLocalRest, srcParentWorld, srcBoneWorld, tgtParentWorld, tgtBoneWorld);
        Assert.True(MathF.Abs(Quaternion.Dot(retargetedRest, Quaternion.Identity)) > 0.9999f);

        // 2. Apply +45 deg world X rotation to source bone -> target bone must receive +45 deg around world X!
        var worldDeltaX = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI * 0.25f);
        var srcAnimatedLocal = Quaternion.Inverse(srcParentWorld) * worldDeltaX * srcBoneWorld;
        var retargetedAnimated = HumanoidRetargetMath.RetargetLocalRotation(
            srcAnimatedLocal, srcParentWorld, srcBoneWorld, tgtParentWorld, tgtBoneWorld);
        Assert.True(MathF.Abs(Quaternion.Dot(retargetedAnimated, worldDeltaX)) > 0.9999f);

        // 3. Hip position retargeting scales delta proportionally and mirrors X when requested.
        var heightScale = HumanoidRetargetMath.ComputeHeightScale(sourceHipHeight: 1.0f, targetHipHeight: 1.5f);
        Assert.Equal(1.5f, heightScale, precision: 4);

        var retargetedPos = HumanoidRetargetMath.RetargetLocalPosition(
            sourceLocalPosition: new Vector3(0.1f, 0.8f, 0.0f),
            sourceLocalRestPosition: new Vector3(0.0f, 1.0f, 0.0f),
            sourceParentWorldRest: Quaternion.Identity,
            targetLocalRestPosition: new Vector3(0.0f, 1.5f, 0.0f),
            targetParentWorldRest: Quaternion.Identity,
            heightScale: heightScale,
            mirror: true);

        Assert.Equal(-0.15f, retargetedPos.X, precision: 4);
        Assert.Equal(1.20f, retargetedPos.Y, precision: 4);
        Assert.Equal(0.0f, retargetedPos.Z, precision: 4);
    }

    [Fact]
    public void ComputeLimbBindPoseAlignments_AlignsMmdAPoseArmsToArmsDownSource_AndMirrorsCleanly()
    {
        // Source rig (e.g. Starter Mannequin): arms hanging straight down (-Y).
        var sourcePos = new Dictionary<HumanoidBone, Vector3>
        {
            [HumanoidBone.LeftUpperArm] = new(0.19f, 1.44f, 0f),
            [HumanoidBone.LeftLowerArm] = new(0.19f, 1.16f, 0f),
            [HumanoidBone.LeftHand] = new(0.19f, 0.91f, 0f),
            [HumanoidBone.RightUpperArm] = new(-0.19f, 1.44f, 0f),
            [HumanoidBone.RightLowerArm] = new(-0.19f, 1.16f, 0f),
            [HumanoidBone.RightHand] = new(-0.19f, 0.91f, 0f)
        };

        // Target rig (e.g. MMD PMX): arms resting in ~53 deg A-pose outward.
        var targetPos = new Dictionary<HumanoidBone, Vector3>
        {
            [HumanoidBone.LeftUpperArm] = new(0.10f, 1.40f, 0f),
            [HumanoidBone.LeftLowerArm] = new(0.30f, 1.25f, 0f),
            [HumanoidBone.LeftHand] = new(0.50f, 1.10f, 0f),
            [HumanoidBone.RightUpperArm] = new(-0.10f, 1.40f, 0f),
            [HumanoidBone.RightLowerArm] = new(-0.30f, 1.25f, 0f),
            [HumanoidBone.RightHand] = new(-0.50f, 1.10f, 0f)
        };

        // 1. Identical bind poses produce identity alignments.
        var sameAlign = HumanoidRetargetMath.ComputeLimbBindPoseAlignments(sourcePos, sourcePos, mirror: false);
        Assert.True(MathF.Abs(Quaternion.Dot(sameAlign[HumanoidBone.LeftUpperArm], Quaternion.Identity)) > 0.9999f);

        // 2. A-pose target aligns onto arms-down source at rest pose.
        var alignments = HumanoidRetargetMath.ComputeLimbBindPoseAlignments(sourcePos, targetPos, mirror: false);
        var qUpper = alignments[HumanoidBone.LeftUpperArm];
        var qLower = alignments[HumanoidBone.LeftLowerArm];
        var qHand = alignments[HumanoidBone.LeftHand];

        var tgtUpperDir = Vector3.Normalize(targetPos[HumanoidBone.LeftLowerArm] - targetPos[HumanoidBone.LeftUpperArm]);
        var rotatedUpperDir = Vector3.Transform(tgtUpperDir, qUpper);
        Assert.Equal(0f, rotatedUpperDir.X, precision: 3);
        Assert.Equal(-1f, rotatedUpperDir.Y, precision: 3);
        Assert.Equal(0f, rotatedUpperDir.Z, precision: 3);

        // Forearm inherits upper-arm alignment with zero double-rotation when rest arm is straight.
        var retargetedLowerLocal = HumanoidRetargetMath.RetargetLocalRotation(
            sourceLocalRotation: Quaternion.Identity,
            sourceParentWorldRest: Quaternion.Identity,
            sourceBoneWorldRest: Quaternion.Identity,
            targetParentWorldRest: qUpper,
            targetBoneWorldRest: qLower);
        Assert.True(MathF.Abs(Quaternion.Dot(retargetedLowerLocal, Quaternion.Identity)) > 0.9999f);

        // Hand propagates forearm alignment cleanly.
        Assert.True(MathF.Abs(Quaternion.Dot(qHand, qLower)) > 0.9999f);

        // 3. Mirror mode aligns right target arm symmetrically onto mirrored left source arm.
        var mirrorAlignments = HumanoidRetargetMath.ComputeLimbBindPoseAlignments(sourcePos, targetPos, mirror: true);
        var tgtRightDir = Vector3.Normalize(targetPos[HumanoidBone.RightLowerArm] - targetPos[HumanoidBone.RightUpperArm]);
        var rotatedRightDir = Vector3.Transform(tgtRightDir, mirrorAlignments[HumanoidBone.RightUpperArm]);
        Assert.Equal(0f, rotatedRightDir.X, precision: 3);
        Assert.Equal(-1f, rotatedRightDir.Y, precision: 3);
        Assert.Equal(0f, rotatedRightDir.Z, precision: 3);
    }
}
