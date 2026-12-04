using System;
using System.IO;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Compiler;
using ModularRender.Core.Graph;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class HumanoidRigAndStarterPackTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ModularRender.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate ModularRender.sln above test output directory.");
    }

    [Fact]
    public void HumanoidBoneMap_MatchesCanonicalMixamoAndRigifyConventions()
    {
        string[] mixamoBones =
        [
            "mixamorig:Hips", "mixamorig:Spine", "mixamorig:Spine1", "mixamorig:Neck", "mixamorig:Head",
            "mixamorig:LeftShoulder", "mixamorig:LeftArm", "mixamorig:LeftForeArm", "mixamorig:LeftHand",
            "mixamorig:RightShoulder", "mixamorig:RightArm", "mixamorig:RightForeArm", "mixamorig:RightHand",
            "mixamorig:LeftUpLeg", "mixamorig:LeftLeg", "mixamorig:LeftFoot",
            "mixamorig:RightUpLeg", "mixamorig:RightLeg", "mixamorig:RightFoot"
        ];

        var mixamoMap = HumanoidBoneMap.BuildMapping("MixamoHero", "hero.glb", "glTF 2.0", mixamoBones);
        Assert.True(mixamoMap.IsValidHumanoid);
        Assert.Empty(mixamoMap.UnmappedRequiredBones);
        Assert.Equal("mixamorig:LeftArm", mixamoMap.MappedBones[HumanoidBone.LeftUpperArm]);
        Assert.Equal("mixamorig:RightLeg", mixamoMap.MappedBones[HumanoidBone.RightLowerLeg]);

        string[] rigifyBones =
        [
            "DEF-pelvis", "DEF-spine", "DEF-head",
            "DEF-upper_arm.L", "DEF-forearm.L", "DEF-hand.L",
            "DEF-upper_arm.R", "DEF-forearm.R", "DEF-hand.R",
            "DEF-thigh.L", "DEF-shin.L", "DEF-foot.L",
            "DEF-thigh.R", "DEF-shin.R", "DEF-foot.R"
        ];

        var rigifyMap = HumanoidBoneMap.BuildMapping("RigifyHero", "rigify.glb", "glTF 2.0", rigifyBones);
        Assert.True(rigifyMap.IsValidHumanoid);
        Assert.Equal("DEF-upper_arm.L", rigifyMap.MappedBones[HumanoidBone.LeftUpperArm]);
        Assert.Equal("DEF-shin.R", rigifyMap.MappedBones[HumanoidBone.RightLowerLeg]);
    }

    [Fact]
    public void HumanoidBoneMap_ReportsMissingRequiredBonesAndMirrorsSymmetrically()
    {
        var incomplete = HumanoidBoneMap.BuildMapping("Broken", "broken.glb", "glTF 2.0", ["Hips", "Spine"]);
        Assert.False(incomplete.IsValidHumanoid);
        Assert.Contains(HumanoidBone.Head, incomplete.UnmappedRequiredBones);
        Assert.Contains(HumanoidBone.LeftUpperArm, incomplete.UnmappedRequiredBones);

        Assert.Equal(HumanoidBone.RightUpperArm, HumanoidBoneMap.GetMirroredBone(HumanoidBone.LeftUpperArm));
        Assert.Equal(HumanoidBone.LeftFoot, HumanoidBoneMap.GetMirroredBone(HumanoidBone.RightFoot));
        Assert.Equal(HumanoidBone.Hips, HumanoidBoneMap.GetMirroredBone(HumanoidBone.Hips));
    }

    [Fact]
    public void BuiltinStarterHumanoidPack_LoadsCleanlyAndCompilesAutoBridgedChains()
    {
        var repoRoot = FindRepoRoot();
        var starterDir = Path.Combine(repoRoot, "assets", "builtin-packs", "starter-humanoid");
        var mannequinPath = Path.Combine(starterDir, "characters", "humanoid_mannequin.glb");

        Assert.True(File.Exists(mannequinPath), $"Missing starter mannequin at '{mannequinPath}'.");

        // Verify valid binary glTF 2.0 header ("glTF" magic + version 2).
        var header = new byte[8];
        using (var fs = File.OpenRead(mannequinPath))
        {
            Assert.Equal(8, fs.Read(header, 0, 8));
        }

        Assert.Equal(0x46546C67u, BitConverter.ToUInt32(header, 0));
        Assert.Equal(2u, BitConverter.ToUInt32(header, 4));

        var loadResult = AnimationPackLoader.LoadFromDirectory(starterDir, verifyReferencedFiles: true);
        Assert.True(loadResult.IsSuccess, string.Join("; ", loadResult.Errors));
        Assert.Empty(loadResult.Warnings);
        Assert.NotNull(loadResult.Manifest);
        Assert.Equal("builtin_starter", loadResult.Manifest.PackId);
        Assert.Equal(8, loadResult.NormalizedAnimations.Count);

        var library = new AnimationLibrary();
        library.RegisterPack(loadResult.Manifest);
        var compat = CompatibilityGraph.Build(library);

        // Verify round-trip stance auto-bridging: walk -> sit AND sit -> walk.
        var walkToSit = AutoConnector.FindPath(
            compat,
            "builtin_starter/locomotion:walk_casual",
            "builtin_starter/chair_sit:sit_idle");
        Assert.True(walkToSit.IsSuccess);
        Assert.Equal(["builtin_starter/bridge.stand_to_sit:stand_to_sit"], walkToSit.IntermediateAnimationIds);

        var sitToWalk = AutoConnector.FindPath(
            compat,
            "builtin_starter/chair_sit:sit_idle",
            "builtin_starter/locomotion:walk_casual");
        Assert.True(sitToWalk.IsSuccess);
        Assert.Equal(["builtin_starter/bridge.sit_to_stand:sit_to_stand"], sitToWalk.IntermediateAnimationIds);

        // Compile full chain: stand -> walk -> run -> sit.
        var graph = new SceneFlowGraph("starter_chain");
        graph.AddNode(new SceneFlowNode { NodeId = "n1", AnimationId = "builtin_starter/idle:stand_relaxed" });
        graph.AddNode(new SceneFlowNode { NodeId = "n2", AnimationId = "builtin_starter/locomotion:walk_casual" });
        graph.AddNode(new SceneFlowNode { NodeId = "n3", AnimationId = "builtin_starter/locomotion:run_energetic" });
        graph.AddNode(new SceneFlowNode { NodeId = "n4", AnimationId = "builtin_starter/chair_sit:sit_idle" });
        graph.AddLink(new SceneFlowLink { LinkId = "l1", FromNodeId = "n1", ToNodeId = "n2" });
        graph.AddLink(new SceneFlowLink { LinkId = "l2", FromNodeId = "n2", ToNodeId = "n3" });
        graph.AddLink(new SceneFlowLink { LinkId = "l3", FromNodeId = "n3", ToNodeId = "n4" });
        graph.SetEntryNode("n1");

        var track = SceneGraphCompiler.Compile(graph, library, compat);
        Assert.False(track.HasErrors);
        Assert.Equal(8, track.Segments.Count);
        Assert.Single(track.ResolvedBridges);
        Assert.Contains(track.Segments, s => s.Role == ClipRole.ReversedEnterExit && s.AnimationId == "builtin_starter/locomotion:run_energetic");
        Assert.Contains(track.Segments, s => s.IsBridgeSegment && s.AnimationId == "builtin_starter/bridge.stand_to_sit:stand_to_sit");
    }

    [Fact]
    public void AllBuiltinLibraryPacks_LoadCleanlyWithCharactersAndCrossPackCompatibility()
    {
        var repoRoot = FindRepoRoot();
        var starterDir = Path.Combine(repoRoot, "assets", "builtin-packs", "starter-humanoid");
        var expressiveDir = Path.Combine(repoRoot, "assets", "builtin-packs", "studio-expressive");

        var starter = AnimationPackLoader.LoadFromDirectory(starterDir, verifyReferencedFiles: true);
        Assert.True(starter.IsSuccess, string.Join("; ", starter.Errors));
        Assert.Empty(starter.Warnings);
        Assert.NotNull(starter.Manifest);
        Assert.Equal(4, starter.Manifest.Characters.Count);

        var expressive = AnimationPackLoader.LoadFromDirectory(expressiveDir, verifyReferencedFiles: true);
        Assert.True(expressive.IsSuccess, string.Join("; ", expressive.Errors));
        Assert.Empty(expressive.Warnings);
        Assert.NotNull(expressive.Manifest);
        Assert.Equal("builtin_expressive", expressive.Manifest.PackId);
        Assert.Equal(8, expressive.NormalizedAnimations.Count);

        var library = new AnimationLibrary();
        library.RegisterPack(starter.Manifest);
        library.RegisterPack(expressive.Manifest);
        Assert.Equal(4, library.GetAllCharacters().Count);
        Assert.Equal(16, library.Animations.Count);

        var compat = CompatibilityGraph.Build(library);
        var jogToSitTalk = AutoConnector.FindPath(
            compat,
            "builtin_expressive/locomotion:jog_relaxed",
            "builtin_expressive/chair_sit:sit_talk");
        Assert.True(jogToSitTalk.IsSuccess);
        Assert.Equal(["builtin_starter/bridge.stand_to_sit:stand_to_sit"], jogToSitTalk.IntermediateAnimationIds);
    }
}
