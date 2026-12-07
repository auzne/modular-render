using System;
using System.IO;
using System.Linq;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;
using ModularRender.Core.Commands;
using ModularRender.Core.Compiler;
using ModularRender.Core.Interactions;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class Batch2FeaturesTests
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

        throw new DirectoryNotFoundException("Could not locate ModularRender.sln.");
    }

    private static AnimationLibrary LoadStarterLibrary(out string starterDir)
    {
        starterDir = Path.Combine(FindRepoRoot(), "assets", "builtin-packs", "starter-humanoid");
        var res = AnimationPackLoader.LoadFromDirectory(starterDir, verifyReferencedFiles: true);
        Assert.True(res.IsSuccess, string.Join("; ", res.Errors));
        var lib = new AnimationLibrary();
        lib.RegisterPack(res.Manifest!);
        return lib;
    }

    [Fact]
    public void HumanoidBoneMap_MatchesAll30FingersAndToesAcrossGodotMixamoRigifyAndMirrorsCleanly()
    {
        // Godot / VRM canonical names
        Assert.True(HumanoidBoneMap.TryMatchBoneName("LeftThumbMetacarpal", out var ltm));
        Assert.Equal(HumanoidBone.LeftThumbMetacarpal, ltm);
        Assert.True(HumanoidBoneMap.TryMatchBoneName("rightRingIntermediate", out var rri));
        Assert.Equal(HumanoidBone.RightRingIntermediate, rri);
        Assert.True(HumanoidBoneMap.TryMatchBoneName("LeftToes", out var lt));
        Assert.Equal(HumanoidBone.LeftToes, lt);

        // Mixamo finger aliases
        Assert.True(HumanoidBoneMap.TryMatchBoneName("mixamorig:LeftHandIndex1", out var mixLIdx1));
        Assert.Equal(HumanoidBone.LeftIndexProximal, mixLIdx1);
        Assert.True(HumanoidBoneMap.TryMatchBoneName("mixamorig:RightHandPinky3", out var mixRPinky3));
        Assert.Equal(HumanoidBone.RightLittleDistal, mixRPinky3);

        // Blender Rigify finger aliases
        Assert.True(HumanoidBoneMap.TryMatchBoneName("DEF-f_middle.02.L", out var rigMid2));
        Assert.Equal(HumanoidBone.LeftMiddleIntermediate, rigMid2);
        Assert.True(HumanoidBoneMap.TryMatchBoneName("thumb.03.R", out var rigThumb3));
        Assert.Equal(HumanoidBone.RightThumbDistal, rigThumb3);

        // Mirroring & BodyPartMask classification
        Assert.Equal(HumanoidBone.RightIndexProximal, HumanoidBoneMap.GetMirroredBone(HumanoidBone.LeftIndexProximal));
        Assert.Equal(HumanoidBone.LeftLittleDistal, HumanoidBoneMap.GetMirroredBone(HumanoidBone.RightLittleDistal));
        Assert.Equal(BodyPartMask.LeftHand, BodyPartMaskUtility.GetMaskForBone(HumanoidBone.LeftThumbProximal));
        Assert.Equal(BodyPartMask.RightHand, BodyPartMaskUtility.GetMaskForBone(HumanoidBone.RightRingDistal));

        // Unmapped extra toe & accessory bone classification and mirroring
        Assert.Equal(BodyPartMask.LeftLeg, BodyPartMaskUtility.ClassifyUnmappedBoneName("ToeBig.L"));
        Assert.Equal(BodyPartMask.RightLeg, BodyPartMaskUtility.ClassifyUnmappedBoneName("RightToe2"));
        Assert.True(HumanoidBoneMap.TryMirrorRawBoneName("ToeBig.L", out var mirToe));
        Assert.Equal("ToeBig.R", mirToe);
        Assert.True(HumanoidBoneMap.TryMirrorRawBoneName("Wing_R", out var mirWing));
        Assert.Equal("Wing_L", mirWing);

        // Japanese MMD bone names (including full-width digits ０１２３)
        Assert.True(HumanoidBoneMap.TryMatchBoneName("全ての親", out var mmdRoot));
        Assert.Equal(HumanoidBone.Root, mmdRoot);
        Assert.True(HumanoidBoneMap.TryMatchBoneName("センター", out var mmdHips));
        Assert.Equal(HumanoidBone.Hips, mmdHips);
        Assert.True(HumanoidBoneMap.TryMatchBoneName("上半身2", out var mmdChest));
        Assert.Equal(HumanoidBone.Chest, mmdChest);
        Assert.True(HumanoidBoneMap.TryMatchBoneName("左ひじ", out var mmdLElbow));
        Assert.Equal(HumanoidBone.LeftLowerArm, mmdLElbow);
        Assert.True(HumanoidBoneMap.TryMatchBoneName("右足首", out var mmdRFoot));
        Assert.Equal(HumanoidBone.RightFoot, mmdRFoot);
        Assert.True(HumanoidBoneMap.TryMatchBoneName("左親指０", out var mmdLThumb0));
        Assert.Equal(HumanoidBone.LeftThumbMetacarpal, mmdLThumb0);
        Assert.True(HumanoidBoneMap.TryMatchBoneName("左人指１", out var mmdLIndex1));
        Assert.Equal(HumanoidBone.LeftIndexProximal, mmdLIndex1);
        Assert.True(HumanoidBoneMap.TryMatchBoneName("右小指３", out var mmdRLittle3));
        Assert.Equal(HumanoidBone.RightLittleDistal, mmdRLittle3);
    }

    [Fact]
    public void BodyTypeCompatibility_IsAdvisoryNonBlockingAndRoundTripsJson()
    {
        // Empty on either side -> Unspecified (never blocks, no suggestion warning)
        Assert.Equal(BodyTypeMatchStatus.Unspecified, BodyTypeCompatibility.Evaluate([], ["humanoid"]));
        Assert.Equal(BodyTypeMatchStatus.Unspecified, BodyTypeCompatibility.Evaluate(["bird"], []));

        // Case-insensitive overlap -> Matched
        Assert.Equal(BodyTypeMatchStatus.Matched, BodyTypeCompatibility.Evaluate(["Bird", "Avian"], ["avian"]));

        // Non-overlapping -> SuggestionMismatch
        Assert.Equal(BodyTypeMatchStatus.SuggestionMismatch, BodyTypeCompatibility.Evaluate(["dog", "quadruped"], ["humanoid"]));

        // Full TimelineCompiler integration: emits Info BODY_TYPE_SUGGESTION without blocking compilation!
        var lib = new AnimationLibrary();
        var pack = new AnimationPackManifest
        {
            PackId = "test_creatures",
            Name = "Creature Pack",
            Animations =
            [
                new ModularAnimation
                {
                    PackId = "test_creatures",
                    GroupId = "locomotion",
                    AnimationId = "fly_glide",
                    DisplayName = "Wing Glide",
                    Main = new AnimationClipRef("clips/fly.glb", "Fly", 1.5f),
                    CompatibleBodyTypes = ["bird", "dragon"]
                }
            ]
        };
        lib.RegisterPack(pack);

        var project = new SceneProject("proj_body_types", "Body Types Demo");
        var graph = new SceneFlowGraph("g_dog");
        graph.AddNode(new SceneFlowNode { NodeId = "n0", AnimationId = "test_creatures/locomotion:fly_glide" });
        graph.SetEntryNode("n0");

        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "char_dog",
            DisplayName = "Studio Dog",
            GraphId = "g_dog",
            BodyTypes = ["dog", "canine"]
        }, graph);

        var compiled = TimelineCompiler.Compile(project, lib);
        Assert.False(compiled.HasErrors);
        var infoDiag = Assert.Single(compiled.Diagnostics, d => d.Code == "BODY_TYPE_SUGGESTION");
        Assert.Equal(DiagnosticSeverity.Info, infoDiag.Severity);

        // JSON round-trip preserves BodyTypes
        var rt = SceneProject.FromJson(project.ToJson());
        Assert.Equal(["dog", "canine"], rt.CharacterTracks[0].BodyTypes);
    }

    [Fact]
    public void SceneScenery_SupportsUndoRedoJsonRoundTripAndMrenderBundling()
    {
        var lib = LoadStarterLibrary(out var starterDir);
        var resolver = new MultiPackAssetResolver();
        resolver.RegisterDirectoryPack("builtin_starter", starterDir);

        var tempDir = Path.Combine(Path.GetTempPath(), $"mr_scenery_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var fakeSceneryPath = Path.Combine(tempDir, "blender_room.glb");
            File.WriteAllBytes(fakeSceneryPath, [0x67, 0x6C, 0x54, 0x46, 0x02, 0x00, 0x00, 0x00]); // glTF header bytes

            var project = new SceneProject("proj_scenery", "Scenery Project");
            var history = new CommandHistory();

            var scenery = new SceneScenery
            {
                SceneryId = "scenery_1",
                DisplayName = "Blender Room",
                AssetPath = fakeSceneryPath,
                Transform = new SceneTransform(new SceneVec3(1.5f, 0f, -2.0f), yawDegrees: 90f, scale: 1.25f),
                Visible = true,
                HideReferenceFloor = true
            };

            // Add, update (with merge), remove, Undo, Redo
            history.Execute(new AddSceneSceneryCommand(project, scenery));
            Assert.Single(project.Sceneries);

            history.Execute(new UpdateSceneSceneryCommand(project, scenery with { DisplayName = "Main Hall" }));
            history.Execute(new UpdateSceneSceneryCommand(project, scenery with { DisplayName = "Main Hall v2" }));
            Assert.Equal("Main Hall v2", project.Sceneries[0].DisplayName);

            history.Undo();
            Assert.Equal("Blender Room", project.Sceneries[0].DisplayName);
            history.Redo();
            Assert.Equal("Main Hall v2", project.Sceneries[0].DisplayName);

            // JSON round-trip
            var rt = SceneProject.FromJson(project.ToJson());
            Assert.Single(rt.Sceneries);
            Assert.True(rt.Sceneries[0].HideReferenceFloor);
            Assert.Equal(90f, rt.Sceneries[0].Transform.YawDegrees, 2);

            // .mrender archive embeds external scenery & remaps cleanly if original file disappears!
            var archivePath = Path.Combine(tempDir, "scene_with_scenery.mrender");
            var saveRes = ProjectPackager.SaveToArchive(project, archivePath, lib, resolver);
            Assert.Contains(saveRes.PackageManifest.EmbeddedAssets, a => a.AssetKind == "scenery");

            File.Delete(fakeSceneryPath);
            var extractCache = Path.Combine(tempDir, "extract_cache");
            var loadRes = ProjectPackager.LoadFromArchive(archivePath, lib, resolver, extractCache);
            Assert.True(loadRes.IsSuccess, string.Join("; ", loadRes.Errors));
            Assert.Single(loadRes.Project!.Sceneries);
            Assert.True(File.Exists(loadRes.Project.Sceneries[0].AssetPath));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
