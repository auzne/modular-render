using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using ModularRender.Core.Animations;
using ModularRender.Core.Commands;
using ModularRender.Core.Compiler;
using ModularRender.Core.Graph;
using ModularRender.Core.Interactions;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.Rigging;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class WorkspaceEnhancementsTests
{
    [Fact]
    public void ScaleRootMotionToggle_DefaultsOn_AndCanDisableToPreserveWorldWalkDistance()
    {
        var lib = new AnimationLibrary();
        lib.RegisterPack(new AnimationPackManifest
        {
            SchemaVersion = 1,
            PackId = "test_pack",
            Name = "Test Pack",
            Version = "1.0.0",
            Animations =
            [
                new ModularAnimation
                {
                    SchemaVersion = 1,
                    PackId = "test_pack",
                    GroupId = "locomotion",
                    AnimationId = "walk",
                    Loop = true,
                    MotionMode = MotionMode.RootMotion,
                    RootVelocityMetersPerSecond = 2.0f,
                    Main = new AnimationClipRef("walk.glb", "Walk", 1.0f)
                }
            ]
        });

        var graph = new SceneFlowGraph("g1");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n1",
            AnimationId = "test_pack/locomotion:walk",
            Parameters = new NodeParameters { LoopCount = 2 }
        });
        graph.SetEntryNode("n1");

        var project = new SceneProject("p1", "Scale Walk Test");
        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "char_small",
            DisplayName = "Small Rig",
            GraphId = "g1",
            EnableRootMotion = true,
            InitialTransform = new SceneTransform(new SceneVec3(0f, 0f, 0f), yawDegrees: 0f, scale: 0.25f)
        }, graph);

        var compat = CompatibilityGraph.Build(lib);

        // Default (ScaleRootMotionWithCharacterScale == true): scales 2.0 m/s * 1.5 s by 0.25x -> 0.75 m.
        var compiledDefault = TimelineCompiler.Compile(project, lib, compat);
        var sampleDefault = compiledDefault.Evaluate(1.5f);
        var zDefault = sampleDefault.CharactersByTrackId["char_small"].WorldTransform.Position.Z;
        Assert.Equal(0.75f, zDefault, precision: 3);

        // Toggle OFF (ScaleRootMotionWithCharacterScale == false): travels full authored 3.0 m regardless of scale.
        var track = project.TryGetCharacterTrack("char_small")!;
        project.UpdateCharacterTrack(track with { ScaleRootMotionWithCharacterScale = false });
        var compiledUnscaled = TimelineCompiler.Compile(project, lib, compat);
        var sampleUnscaled = compiledUnscaled.Evaluate(1.5f);
        var zUnscaled = sampleUnscaled.CharactersByTrackId["char_small"].WorldTransform.Position.Z;
        Assert.Equal(3.0f, zUnscaled, precision: 3);

        // Verify JSON persistence round-trip.
        var json = project.ToJson();
        var reloaded = SceneProject.FromJson(json);
        Assert.False(reloaded.TryGetCharacterTrack("char_small")!.ScaleRootMotionWithCharacterScale);
    }

    [Fact]
    public void MmdMotionParser_ParsesVpdPoseWithBonesAndMorphs()
    {
        const string vpdText = """
            Vocaloid Pose Data file

            Miku.osm;   // model name
            2;          // total bones

            Bone0{センター
              0.000000,1.250000,-0.500000;      // trans x,y,z
              0.000000,0.000000,0.000000,1.000000; // Quaternion x,y,z,w
            }

            Bone1{左腕
              0.000000,0.000000,0.000000;
              0.000000,0.000000,-0.382683,0.923880;
            }

            Morph0{あ
              0.850000;
            }
            """;

        var doc = MmdMotionParser.ParseVpdText(vpdText, "WavePose");
        Assert.Equal(MmdMotionFormat.Vpd, doc.Format);
        Assert.True(doc.IsPose);
        Assert.Equal("Miku.osm", doc.ModelName);
        Assert.Equal(2, doc.BoneTracks.Count);
        Assert.Single(doc.MorphTracks);

        var center = doc.BoneTracks["センター"][0];
        Assert.Equal(1.25f, center.Translation.Y, precision: 4);
        Assert.Equal(-0.5f, center.Translation.Z, precision: 4);

        var leftArm = doc.BoneTracks["左腕"][0];
        Assert.Equal(-0.382683f, leftArm.Rotation.Z, precision: 4);

        var mouth = doc.MorphTracks["あ"][0];
        Assert.Equal(0.85f, mouth.Weight, precision: 4);

        // Verify MMD -> Godot quaternion coordinate reflection (-x, -y, z, w).
        var godotQ = MmdModelDocument.ToGodotQuaternion(new Quaternion(0.1f, 0.2f, -0.3f, 0.9f));
        var expected = Quaternion.Normalize(new Quaternion(-0.1f, -0.2f, -0.3f, 0.9f));
        Assert.Equal(expected.X, godotQ.X, precision: 4);
        Assert.Equal(expected.Y, godotQ.Y, precision: 4);
        Assert.Equal(expected.Z, godotQ.Z, precision: 4);
        Assert.Equal(expected.W, godotQ.W, precision: 4);
    }

    [Fact]
    public void MmdMotionParser_ParsesBinaryVmdWithBezierAndMorphFrames()
    {
        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true))
        {
            // 30-byte v2 header
            var magic = new byte[30];
            Encoding.ASCII.GetBytes("Vocaloid Motion Data 0002").CopyTo(magic, 0);
            bw.Write(magic);

            // 20-byte model name
            var modelBytes = new byte[20];
            Encoding.ASCII.GetBytes("TestModel").CopyTo(modelBytes, 0);
            bw.Write(modelBytes);

            // 2 bone frames (intentionally out of chronological order to test sorting)
            bw.Write(2u);
            WriteVmdBoneFrame(bw, "Head", frame: 30, trans: new Vector3(0, 2, -1), rot: new Quaternion(0, 0.382683f, 0, 0.92388f), x1: 60, y1: 10, x2: 70, y2: 120);
            WriteVmdBoneFrame(bw, "Head", frame: 0, trans: Vector3.Zero, rot: Quaternion.Identity, x1: 20, y1: 20, x2: 107, y2: 107);

            // 2 morph frames
            bw.Write(2u);
            WriteVmdMorphFrame(bw, "blink", frame: 0, weight: 0.0f);
            WriteVmdMorphFrame(bw, "blink", frame: 15, weight: 1.0f);
        }

        var doc = MmdMotionParser.ParseVmdBytes(ms.ToArray(), "NodBlink");
        Assert.Equal(MmdMotionFormat.Vmd, doc.Format);
        Assert.False(doc.IsPose);
        Assert.Equal("TestModel", doc.ModelName);
        Assert.Equal(30u, doc.MaxFrameNumber);
        Assert.Equal(1.0f, doc.DurationSeconds, precision: 3);

        var headFrames = doc.BoneTracks["Head"];
        Assert.Equal(2, headFrames.Count);
        Assert.Equal(0u, headFrames[0].FrameNumber);
        Assert.Equal(30u, headFrames[1].FrameNumber);
        Assert.False(headFrames[1].InterpRot.IsLinear);
        Assert.Equal(0f, headFrames[1].InterpRot.Evaluate(0f), precision: 4);
        Assert.Equal(1f, headFrames[1].InterpRot.Evaluate(1f), precision: 4);
        Assert.InRange(headFrames[1].InterpRot.Evaluate(0.5f), 0.05f, 0.95f);

        var blinkFrames = doc.MorphTracks["blink"];
        Assert.Equal(2, blinkFrames.Count);
        Assert.Equal(1.0f, blinkFrames[1].Weight, precision: 4);
    }

    [Fact]
    public void ImportedLibraries_SupportRenameAndRelinkAcrossReload()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mr_lib_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var oldCharPath = Path.Combine(tempDir, "old_hero.vrm");
            var newCharPath = Path.Combine(tempDir, "moved_hero.vrm");
            File.WriteAllText(oldCharPath, "a");
            File.WriteAllText(newCharPath, "b");

            var charStorePath = Path.Combine(tempDir, "imported_characters.json");
            var charLib = new UserCharacterLibrary(charStorePath);
            var rec = charLib.Upsert(oldCharPath, "Hero", scale: 0.9f, bodyTypes: ["humanoid"], formatLabel: "VRM 1.0");
            Assert.True(charLib.Rename(rec.Id, "Renamed Hero"));
            var relinked = charLib.Relink(rec.Id, newCharPath, "VRM 1.0");
            Assert.NotNull(relinked);
            Assert.Equal("Renamed Hero", relinked!.DisplayName);
            Assert.Equal(Path.GetFullPath(newCharPath), relinked.FilePath);

            var reloadedCharLib = new UserCharacterLibrary(charStorePath);
            Assert.Single(reloadedCharLib.Entries);
            Assert.Equal(rec.Id, reloadedCharLib.Entries[0].Id);
            Assert.Equal("Renamed Hero", reloadedCharLib.Entries[0].DisplayName);
            Assert.Equal(Path.GetFullPath(newCharPath), reloadedCharLib.Entries[0].FilePath);

            // Prop library rename & relink
            var propStorePath = Path.Combine(tempDir, "imported_props.json");
            var propLib = new UserPropLibrary(propStorePath);
            var propRec = propLib.Upsert(oldCharPath, "Chair", ImportedPropRole.Prop);
            Assert.True(propLib.Rename(propRec.Id, "Cozy Chair"));
            Assert.NotNull(propLib.Relink(propRec.Id, newCharPath));
            var reloadedPropLib = new UserPropLibrary(propStorePath);
            Assert.Equal("Cozy Chair", reloadedPropLib.Entries[0].DisplayName);
            Assert.Equal(Path.GetFullPath(newCharPath), reloadedPropLib.Entries[0].FilePath);

            // Pack library rename & relink
            var packStorePath = Path.Combine(tempDir, "imported_packs.json");
            var packLib = new UserPackLibrary(packStorePath);
            var packRec = packLib.Upsert(oldCharPath, "custom_pack", "My Pack", "1.0.0", 3, 1);
            Assert.True(packLib.Rename(packRec.Id, "Renamed Pack"));
            Assert.NotNull(packLib.Relink(packRec.Id, newCharPath, "custom_pack_v2", "2.0.0", 5, 2));
            var reloadedPackLib = new UserPackLibrary(packStorePath);
            Assert.Equal("Renamed Pack", reloadedPackLib.Entries[0].DisplayName);
            Assert.Equal("custom_pack_v2", reloadedPackLib.Entries[0].PackId);
            Assert.Equal(Path.GetFullPath(newCharPath), reloadedPackLib.Entries[0].FilePath);

            // Motion library upsert, rename, relink, remove
            var motionStorePath = Path.Combine(tempDir, "imported_motions.json");
            var motionLib = new UserMotionLibrary(motionStorePath);
            var motionRec = motionLib.Upsert(oldCharPath, "Pose 1", isPose: true, durationSeconds: 1.0f, formatLabel: "VPD");
            Assert.True(motionLib.Rename(motionRec.Id, "Hero Stance"));
            Assert.NotNull(motionLib.Relink(motionRec.Id, newCharPath, isPose: false, durationSeconds: 4.5f, formatLabel: "VMD"));
            var reloadedMotionLib = new UserMotionLibrary(motionStorePath);
            Assert.Equal("Hero Stance", reloadedMotionLib.Entries[0].DisplayName);
            Assert.False(reloadedMotionLib.Entries[0].IsPose);
            Assert.Equal(4.5f, reloadedMotionLib.Entries[0].DurationSeconds, precision: 3);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void AssetDirectoryScanner_RecursivelyFindsCompatibleFilesAndNamesGenericFolders()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mr_scan_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tempDir, "model_1"));
        Directory.CreateDirectory(Path.Combine(tempDir, "model_2", "source"));
        Directory.CreateDirectory(Path.Combine(tempDir, "poses"));
        Directory.CreateDirectory(Path.Combine(tempDir, ".git"));
        Directory.CreateDirectory(Path.Combine(tempDir, "__MACOSX"));

        try
        {
            File.WriteAllText(Path.Combine(tempDir, "model_1", "model.glb"), "x");
            File.WriteAllText(Path.Combine(tempDir, "model_2", "source", "scene.fbx"), "x");
            File.WriteAllText(Path.Combine(tempDir, "plaza_stage.glb"), "x");
            File.WriteAllText(Path.Combine(tempDir, "poses", "peace.vpd"), "x");
            File.WriteAllText(Path.Combine(tempDir, "poses", "dance.vmd"), "x");
            File.WriteAllText(Path.Combine(tempDir, "notes.txt"), "ignored");
            File.WriteAllText(Path.Combine(tempDir, ".git", "hidden.glb"), "ignored");
            File.WriteAllText(Path.Combine(tempDir, "__MACOSX", "ghost.glb"), "ignored");

            var found = AssetDirectoryScanner.ScanDirectory(tempDir);
            Assert.Equal(5, found.Count);

            var model1 = found.Single(f => f.RelativePath == "model_1/model.glb");
            Assert.Equal("model_1", model1.SuggestedDisplayName);
            Assert.Equal(ScannedAssetKind.Scene3DModel, model1.Kind);

            var model2 = found.Single(f => f.RelativePath == "model_2/source/scene.fbx");
            Assert.Equal("model_2", model2.SuggestedDisplayName);

            var plaza = found.Single(f => f.RelativePath == "plaza_stage.glb");
            Assert.Equal("plaza_stage", plaza.SuggestedDisplayName);

            Assert.Contains(found, f => f.RelativePath == "poses/peace.vpd" && f.Kind == ScannedAssetKind.MmdPoseOrMotion);
            Assert.Contains(found, f => f.RelativePath == "poses/dance.vmd" && f.Kind == ScannedAssetKind.MmdPoseOrMotion);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void MultiPackAssetResolver_ResolvesVirtualFilesForStandaloneMotions()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mr_virtual_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var vpdFile = Path.Combine(tempDir, "pose.vpd");
            File.WriteAllText(vpdFile, "Vocaloid Pose Data file\n");

            var resolver = new MultiPackAssetResolver();
            resolver.RegisterVirtualFile("user_mmd_motions", "clips/pose_1.vpd", vpdFile);

            Assert.True(resolver.TryResolveFilePath("user_mmd_motions", "clips/pose_1.vpd", out var resolved));
            Assert.Equal(Path.GetFullPath(vpdFile), resolved);
            Assert.True(resolver.TryReadBytes("user_mmd_motions", "clips/pose_1.vpd", out var data));
            Assert.NotEmpty(data);

            File.Delete(vpdFile);
            Assert.False(resolver.TryResolveFilePath("user_mmd_motions", "clips/pose_1.vpd", out _));

            resolver.ClearVirtualFiles("user_mmd_motions");
            Assert.False(resolver.TryReadBytes("user_mmd_motions", "clips/pose_1.vpd", out _));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void TransformCues_MergeAtSameTimestamp_AndPreserveRootMotionContinuity()
    {
        var lib = new AnimationLibrary();
        lib.RegisterPack(new AnimationPackManifest
        {
            SchemaVersion = 1,
            PackId = "test_pack",
            Name = "Test Pack",
            Version = "1.0.0",
            Animations =
            [
                new ModularAnimation
                {
                    SchemaVersion = 1,
                    PackId = "test_pack",
                    GroupId = "locomotion",
                    AnimationId = "walk",
                    Loop = true,
                    MotionMode = MotionMode.RootMotion,
                    RootVelocityMetersPerSecond = 2.0f,
                    Main = new AnimationClipRef("walk.glb", "Walk", 1.0f)
                }
            ]
        });

        var graph = new SceneFlowGraph("g1");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n1",
            AnimationId = "test_pack/locomotion:walk",
            Parameters = new NodeParameters { LoopCount = 3 }
        });
        graph.SetEntryNode("n1");

        var project = new SceneProject("p_tc", "Transform Cues Test");
        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "char_1",
            DisplayName = "Walker",
            GraphId = "g1",
            EnableRootMotion = true,
            InitialTransform = new SceneTransform(SceneVec3.Zero, yawDegrees: 0f, scale: 1.0f)
        }, graph);
        project.AddProp(SceneProp.CreatePreset("prop_1", ScenePropKind.Chair, SceneTransform.Identity));
        project.AddScenery(new SceneScenery
        {
            SceneryId = "sc_1",
            DisplayName = "Stage",
            AssetPath = "stage.glb",
            Transform = SceneTransform.Identity
        });

        var history = new CommandHistory();

        // 1. Rotate-only cue at t=1.0s turns character +90 deg mid-walk without resetting accumulated position.
        history.Execute(new UpsertTransformCueCommand(
            project, SceneTransformCueTargetKind.Character, "char_1", 1.0f, yawDegrees: 90f), allowMerge: false);
        Assert.Single(project.GetTransformCues(SceneTransformCueTargetKind.Character, "char_1"));
        Assert.Equal("Rot", project.GetTransformCues(SceneTransformCueTargetKind.Character, "char_1")[0].TypeBadge);

        var compat = CompatibilityGraph.Build(lib);
        var compiled = TimelineCompiler.Compile(project, lib, compat);

        var at1 = compiled.Evaluate(1.0f).CharactersByTrackId["char_1"].WorldTransform;
        Assert.Equal(0f, at1.Position.X, precision: 3);
        Assert.Equal(2.0f, at1.Position.Z, precision: 3);
        Assert.Equal(90f, at1.YawDegrees, precision: 3);

        // From t=1..2s character walks 2m along +X (yaw 90 deg) from (0,0,2) -> (2,0,2).
        var at2 = compiled.Evaluate(2.0f).CharactersByTrackId["char_1"].WorldTransform;
        Assert.Equal(2.0f, at2.Position.X, precision: 3);
        Assert.Equal(2.0f, at2.Position.Z, precision: 3);
        Assert.Equal(90f, at2.YawDegrees, precision: 3);

        // 2. Adding Move and Scale at the same point (within merge window) merges into ONE M+R+S cue!
        history.Execute(new UpsertTransformCueCommand(
            project, SceneTransformCueTargetKind.Character, "char_1", 1.02f, position: new SceneVec3(5f, 0f, 5f)), allowMerge: false);
        history.Execute(new UpsertTransformCueCommand(
            project, SceneTransformCueTargetKind.Character, "char_1", 1.0f, scale: 0.5f), allowMerge: false);

        var charCues = project.GetTransformCues(SceneTransformCueTargetKind.Character, "char_1");
        Assert.Single(charCues);
        Assert.Equal("M+R+S", charCues[0].TypeBadge);
        Assert.Equal(new SceneVec3(5f, 0f, 5f), charCues[0].Position);
        Assert.Equal(90f, charCues[0].YawDegrees);
        Assert.Equal(0.5f, charCues[0].Scale);

        // Undo reverts scale cleanly back to M+R.
        Assert.True(history.Undo());
        Assert.Equal("M+R", project.GetTransformCues(SceneTransformCueTargetKind.Character, "char_1")[0].TypeBadge);
        Assert.True(history.Redo());
        Assert.Equal("M+R+S", project.GetTransformCues(SceneTransformCueTargetKind.Character, "char_1")[0].TypeBadge);

        // 3. Prop and Scenery cues evaluate instantaneously and survive JSON round-trip.
        history.Execute(new UpsertTransformCueCommand(
            project, SceneTransformCueTargetKind.Prop, "prop_1", 1.5f, position: new SceneVec3(3f, 0f, -1f), yawDegrees: 180f), allowMerge: false);
        history.Execute(new UpsertTransformCueCommand(
            project, SceneTransformCueTargetKind.Scenery, "sc_1", 2.0f, scale: 2.0f), allowMerge: false);

        var reloaded = SceneProject.FromJson(project.ToJson());
        var compiledReloaded = TimelineCompiler.Compile(reloaded, lib, compat);

        var beforeProp = compiledReloaded.Evaluate(1.0f);
        Assert.Equal(SceneVec3.Zero, beforeProp.PropTransformsById["prop_1"].Position);
        var afterProp = compiledReloaded.Evaluate(1.5f);
        Assert.Equal(new SceneVec3(3f, 0f, -1f), afterProp.PropTransformsById["prop_1"].Position);
        Assert.Equal(180f, afterProp.PropTransformsById["prop_1"].YawDegrees, precision: 3);

        var afterScenery = compiledReloaded.Evaluate(2.0f);
        Assert.Equal(2.0f, afterScenery.SceneryTransformsById["sc_1"].Scale, precision: 3);

        // 4. Update & Remove commands work cleanly with Undo/Redo.
        var cueId = charCues[0].CueId;
        history.Execute(new RemoveTransformCueCommand(project, SceneTransformCueTargetKind.Character, "char_1", cueId), allowMerge: false);
        Assert.Empty(project.GetTransformCues(SceneTransformCueTargetKind.Character, "char_1"));
        Assert.True(history.Undo());
        Assert.Single(project.GetTransformCues(SceneTransformCueTargetKind.Character, "char_1"));
    }

    [Fact]
    public void SceneTransform_Full3DRotation_QuaternionEulerRoundTrip_AndTransformCuePersistence()
    {
        // 1. Verify YXZ Euler <-> Quaternion round-trip across general 3D angles (including pitch & roll)
        //    and gimbal-lock boundaries (+/-90 deg pitch).
        var cases = new (float Pitch, float Yaw, float Roll)[]
        {
            (0f, 0f, 0f),
            (45f, 0f, 0f),
            (0f, 90f, 0f),
            (0f, 0f, -35f),
            (32.5f, -115f, 22.5f),
            (-60f, 140f, -75f),
            (90f, 30f, 0f),
            (-90f, -45f, 0f)
        };

        foreach (var (pitch, yaw, roll) in cases)
        {
            var t = new SceneTransform(new SceneVec3(1f, 2f, 3f), yawDegrees: yaw, scale: 1.5f, pitchDegrees: pitch, rollDegrees: roll);
            var q = t.GetRotationQuaternion();
            var roundTripped = SceneTransform.FromRotationQuaternion(t.Position, q, t.Scale);
            var q2 = roundTripped.GetRotationQuaternion();

            // Quaternions q and -q represent the identical 3D rotation.
            Assert.True(MathF.Abs(Quaternion.Dot(q, q2)) > 0.9999f,
                $"Quaternion round-trip diverged for ({pitch}, {yaw}, {roll}): got ({roundTripped.PitchDegrees}, {roundTripped.YawDegrees}, {roundTripped.RollDegrees}).");
        }

        // 2. Verify vertical pitch/roll cues evaluate, survive JSON round-trip, and preserve pitch/roll during root motion.
        var lib = new AnimationLibrary();
        lib.RegisterPack(new AnimationPackManifest
        {
            SchemaVersion = 1,
            PackId = "rot_pack",
            Version = "1.0.0",
            Name = "Rotation Test Pack",
            Animations =
            [
                new ModularAnimation
                {
                    SchemaVersion = 1,
                    PackId = "rot_pack",
                    GroupId = "locomotion",
                    AnimationId = "walk_rot",
                    Loop = true,
                    EntryStance = "standing",
                    ExitStance = "standing",
                    MotionMode = MotionMode.RootMotion,
                    RootVelocityMetersPerSecond = 2.0f,
                    Main = new AnimationClipRef("walk.glb", "walk", 1.0f),
                    NeutralPoints = [0.5f]
                }
            ]
        });

        var graph = new SceneFlowGraph("g_rot");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n1",
            AnimationId = "rot_pack/locomotion:walk_rot",
            Parameters = new NodeParameters { LoopCount = 2 }
        });
        graph.SetEntryNode("n1");

        var project = new SceneProject("p_rot", "3D Rotation Test");
        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "char_rot",
            DisplayName = "Tilted Walker",
            GraphId = "g_rot",
            EnableRootMotion = true,
            InitialTransform = new SceneTransform(SceneVec3.Zero, yawDegrees: 0f, scale: 1f, pitchDegrees: 15f, rollDegrees: -10f)
        }, graph);
        project.AddProp(SceneProp.CreatePreset(
            "prop_tilted",
            ScenePropKind.Table,
            new SceneTransform(new SceneVec3(0f, 1f, 0f), yawDegrees: 0f, scale: 1f, pitchDegrees: 45f, rollDegrees: 20f)));

        var history = new CommandHistory();
        history.Execute(new UpsertTransformCueCommand(
            project,
            SceneTransformCueTargetKind.Character,
            "char_rot",
            1.0f,
            pitchDegrees: -30f,
            yawDegrees: 90f,
            rollDegrees: 25f), allowMerge: false);

        var cue = Assert.Single(project.GetTransformCues(SceneTransformCueTargetKind.Character, "char_rot"));
        Assert.True(cue.HasRotate);
        Assert.Equal("Rot", cue.TypeBadge);
        Assert.Contains("Rx-30.00", TransformCueEvaluator.ComputeFingerprint([cue]));
        Assert.Contains("Rz25.00", TransformCueEvaluator.ComputeFingerprint([cue]));

        var reloaded = SceneProject.FromJson(project.ToJson());
        var compiled = TimelineCompiler.Compile(reloaded, lib, CompatibilityGraph.Build(lib));

        var at05 = compiled.Evaluate(0.5f).CharactersByTrackId["char_rot"].WorldTransform;
        Assert.Equal(15f, at05.PitchDegrees, precision: 3);
        Assert.Equal(0f, at05.YawDegrees, precision: 3);
        Assert.Equal(-10f, at05.RollDegrees, precision: 3);

        var at15 = compiled.Evaluate(1.5f).CharactersByTrackId["char_rot"].WorldTransform;
        Assert.Equal(-30f, at15.PitchDegrees, precision: 3);
        Assert.Equal(90f, at15.YawDegrees, precision: 3);
        Assert.Equal(25f, at15.RollDegrees, precision: 3);

        var prop = reloaded.TryGetProp("prop_tilted");
        Assert.NotNull(prop);
        Assert.Equal(45f, prop!.Transform.PitchDegrees, precision: 3);
        Assert.Equal(20f, prop.Transform.RollDegrees, precision: 3);

        // 3. Ragdoll prop collider extractor uses full 3D rotation & includes pitch/roll in fingerprint.
        var uprightProp = prop with { Transform = new SceneTransform(prop.Transform.Position, 0f, 1f, 0f, 0f) };
        var fpTilted = ModularRender.Core.Physics.ScenePropColliderExtractor.ComputePropsFingerprint([prop]);
        var fpUpright = ModularRender.Core.Physics.ScenePropColliderExtractor.ComputePropsFingerprint([uprightProp]);
        Assert.NotEqual(fpUpright, fpTilted);

        var tiltedBoxes = ModularRender.Core.Physics.ScenePropColliderExtractor.ExtractPropColliders([prop]);
        Assert.NotEmpty(tiltedBoxes);
        Assert.True(MathF.Abs(Quaternion.Dot(tiltedBoxes[0].Rotation, prop.Transform.GetRotationQuaternion())) > 0.9999f);
    }

    [Fact]
    public void TransformCues_ApplyImmediatelyAtUnroundedPausedTime_AndDuringPropSteeringOrSync()
    {
        // 1. Unrounded paused timestamp (e.g. 1.236s) floors to 1.23s (never rounds up to 1.24s in the future).
        Assert.Equal(1.23f, TransformCueEvaluator.NormalizeCueTime(1.236f), precision: 4);
        Assert.Equal(1.24f, TransformCueEvaluator.NormalizeCueTime(1.24f), precision: 4);
        Assert.Equal(0f, TransformCueEvaluator.NormalizeCueTime(0.006f), precision: 4);

        var (cues1, cue1) = TransformCueEvaluator.UpsertMergedCue([], 1.25f, new SceneVec3(1f, 0f, 0f), null, null);
        Assert.Equal(1.25f, cue1.StartTime, precision: 3);

        // Merging from an earlier paused timestamp within the merge window (1.236s -> 1.23s) pulls StartTime
        // back to 1.23s so the merged cue is immediately visible at 1.236s.
        var (cues2, cue2) = TransformCueEvaluator.UpsertMergedCue(cues1, 1.236f, null, 75f, null);
        Assert.Single(cues2);
        Assert.Equal(1.23f, cue2.StartTime, precision: 3);
        var evalAtPaused = TransformCueEvaluator.EvaluateStaticTransform(SceneTransform.Identity, cues2, 1.236f);
        Assert.Equal(75f, evalAtPaused.YawDegrees, precision: 3);

        // 2. Character with a Prop Interaction Plan (walk -> sit on chair) immediately reflects
        //    Move/Rotate cues placed during steered approach AND during seated dwell.
        var lib = new AnimationLibrary();
        lib.RegisterPack(new AnimationPackManifest
        {
            SchemaVersion = 1,
            PackId = "pause_pack",
            Version = "1.0.0",
            Name = "Pause Cue Pack",
            Animations =
            [
                new ModularAnimation
                {
                    SchemaVersion = 1,
                    PackId = "pause_pack",
                    GroupId = "locomotion",
                    AnimationId = "walk",
                    Loop = true,
                    EntryStance = "standing",
                    ExitStance = "standing",
                    MotionMode = MotionMode.RootMotion,
                    RootVelocityMetersPerSecond = 1.5f,
                    Main = new AnimationClipRef("walk.glb", "walk", 2.0f)
                },
                new ModularAnimation
                {
                    SchemaVersion = 1,
                    PackId = "pause_pack",
                    GroupId = "sitting",
                    AnimationId = "sit_idle",
                    Loop = true,
                    EntryStance = "standing",
                    ExitStance = "seated",
                    MotionMode = MotionMode.InPlace,
                    Main = new AnimationClipRef("sit.glb", "sit", 2.0f)
                }
            ]
        });

        var graph = new SceneFlowGraph("g_chair");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_walk",
            AnimationId = "pause_pack/locomotion:walk",
            Parameters = new NodeParameters { LoopCount = 1 }
        });
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_sit",
            AnimationId = "pause_pack/sitting:sit_idle",
            Parameters = new NodeParameters
            {
                LoopCount = 1,
                PropAnchorTarget = new PropAnchorTarget
                {
                    PropId = "chair_1",
                    AnchorId = "seat",
                    AlignYaw = true,
                    EnableContactIk = true
                }
            }
        });
        graph.AddLink(new SceneFlowLink { LinkId = "l1", FromNodeId = "n_walk", ToNodeId = "n_sit" });
        graph.SetEntryNode("n_walk");

        var project = new SceneProject("p_pause", "Paused Transform Cue Test");
        project.AddProp(SceneProp.CreatePreset("chair_1", ScenePropKind.Chair, new SceneTransform(new SceneVec3(0f, 0f, 3f), 180f, 1f)));
        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "lead",
            DisplayName = "Lead",
            GraphId = "g_chair",
            EnableRootMotion = true,
            InitialTransform = SceneTransform.Identity
        }, graph);

        var partnerGraph = new SceneFlowGraph("g_partner");
        partnerGraph.AddNode(new SceneFlowNode
        {
            NodeId = "p_walk",
            AnimationId = "pause_pack/locomotion:walk",
            Parameters = new NodeParameters { LoopCount = 2 }
        });
        partnerGraph.SetEntryNode("p_walk");
        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "partner",
            DisplayName = "Partner",
            GraphId = "g_partner",
            EnableRootMotion = true,
            InitialTransform = new SceneTransform(new SceneVec3(1f, 0f, 0f), 0f, 1f)
        }, partnerGraph);
        project.AddSyncGroup(new MultiCharacterSyncGroup
        {
            SyncId = "sync_1",
            Label = "Walk Together",
            LeaderCharacterTrackId = "lead",
            FollowerCharacterTrackId = "partner",
            StartTime = 0.5f,
            DurationSeconds = 1.5f,
            RelativeOffset = new SceneVec3(0.8f, 0f, 0f),
            RelativeYawDegrees = 0f
        });

        var history = new CommandHistory();
        // Cue during steered walk at unrounded paused time 1.236s
        history.Execute(new UpsertTransformCueCommand(
            project, SceneTransformCueTargetKind.Character, "lead", 1.236f,
            position: new SceneVec3(2.5f, 0f, 1.0f), pitchDegrees: 20f, yawDegrees: -45f, rollDegrees: 10f), allowMerge: false);
        // Cue during seated dwell at unrounded paused time 2.847s
        history.Execute(new UpsertTransformCueCommand(
            project, SceneTransformCueTargetKind.Character, "lead", 2.847f,
            position: new SceneVec3(-1.5f, 0.2f, 3.0f), yawDegrees: 45f), allowMerge: false);
        // Cue on sync follower during active sync window at unrounded paused time 1.158s
        history.Execute(new UpsertTransformCueCommand(
            project, SceneTransformCueTargetKind.Character, "partner", 1.158f,
            position: new SceneVec3(4.0f, 0f, -2.0f), yawDegrees: -120f), allowMerge: false);

        var compiled = TimelineCompiler.Compile(project, lib, CompatibilityGraph.Build(lib));

        var leadDuringWalk = compiled.Evaluate(1.236f).CharactersByTrackId["lead"].WorldTransform;
        Assert.Equal(20f, leadDuringWalk.PitchDegrees, precision: 3);
        Assert.Equal(-45f, leadDuringWalk.YawDegrees, precision: 3);
        Assert.Equal(10f, leadDuringWalk.RollDegrees, precision: 3);
        Assert.InRange(leadDuringWalk.Position.X, 2.45f, 2.55f);

        var leadDuringSit = compiled.Evaluate(2.847f).CharactersByTrackId["lead"].WorldTransform;
        Assert.Equal(new SceneVec3(-1.5f, 0.2f, 3.0f), leadDuringSit.Position);
        Assert.Equal(45f, leadDuringSit.YawDegrees, precision: 3);

        var partnerDuringSync = compiled.Evaluate(1.158f).CharactersByTrackId["partner"].WorldTransform;
        Assert.Equal(-120f, partnerDuringSync.YawDegrees, precision: 3);
        Assert.InRange(partnerDuringSync.Position.X, 3.95f, 4.05f);
    }

    [Fact]
    public void DirectorAssistCamera_TeleportsWithoutGlideAcrossTransformCues()
    {
        var lib = new AnimationLibrary();
        lib.RegisterPack(new AnimationPackManifest
        {
            SchemaVersion = 1,
            PackId = "cam_cue_pack",
            Version = "1.0.0",
            Name = "Camera Cue Test Pack",
            Animations =
            [
                new ModularAnimation
                {
                    SchemaVersion = 1,
                    PackId = "cam_cue_pack",
                    GroupId = "idle",
                    AnimationId = "stand",
                    Loop = true,
                    EntryStance = "standing",
                    ExitStance = "standing",
                    MotionMode = MotionMode.InPlace,
                    Main = new AnimationClipRef("stand.glb", "stand", 5.0f)
                }
            ]
        });

        var graph = new SceneFlowGraph("g_cam_cue");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n1",
            AnimationId = "cam_cue_pack/idle:stand",
            Parameters = new NodeParameters { LoopCount = 1 }
        });
        graph.SetEntryNode("n1");

        var project = new SceneProject("p_cam_cue", "Director Cue Teleport Test");
        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "char_a",
            DisplayName = "Actor A",
            GraphId = "g_cam_cue",
            InitialTransform = new SceneTransform(new SceneVec3(0f, 0f, 0f), yawDegrees: 0f, scale: 1f),
            TransformCues =
            [
                new SceneTransformCue
                {
                    CueId = "tc_jump",
                    StartTime = 2.0f,
                    Position = new SceneVec3(25f, 0f, -15f),
                    YawDegrees = 180f,
                    Scale = 1.5f
                }
            ]
        }, graph);

        // Director Assist shot with heavy smoothing spanning across the t = 2.0s transform cue.
        var shot = new CameraShot
        {
            ShotId = "shot_follow",
            Preset = DirectorShotPreset.MediumTracking,
            TargetCharacterTrackId = "char_a",
            TargetBone = ModularRender.Core.Abstractions.HumanoidBone.Chest,
            StartTime = 0f,
            DurationSeconds = 5f,
            SmoothingSeconds = 0.60f
        };
        project.AddCameraShot(shot);

        var compiled = TimelineCompiler.Compile(project, lib, CompatibilityGraph.Build(lib));

        // 1. Just before the cue (t = 1.95s): camera frames character near origin.
        var before = compiled.Evaluate(1.95f);
        Assert.InRange(before.Camera.LookAtTarget.X, -2.0f, 2.0f);
        Assert.InRange(before.Camera.Position.X, -3.5f, 3.5f);

        // 2. Exact timestamp of the cue (t = 2.00s): camera teleports instantaneously to match zero-smoothing framing.
        var atCue = compiled.Evaluate(2.00f);
        var expectedAtCue = DirectorAssistSolver.EvaluateShot(
            shot with { SmoothingSeconds = 0f },
            2.00f,
            atCue.CharactersByTrackId["char_a"].DefaultAnchors,
            historicalAnchorSampler: null);
        Assert.Equal(expectedAtCue.Position.X, atCue.Camera.Position.X, precision: 3);
        Assert.Equal(expectedAtCue.Position.Y, atCue.Camera.Position.Y, precision: 3);
        Assert.Equal(expectedAtCue.Position.Z, atCue.Camera.Position.Z, precision: 3);
        Assert.Equal(expectedAtCue.LookAtTarget.X, atCue.Camera.LookAtTarget.X, precision: 3);
        Assert.Equal(expectedAtCue.LookAtTarget.Z, atCue.Camera.LookAtTarget.Z, precision: 3);

        // 3. Immediately after the cue (t = 2.05s, well inside SmoothingSeconds = 0.60s):
        //    zero pre-teleport glide or yaw swing may bleed across the boundary.
        var afterCue = compiled.Evaluate(2.05f);
        var expectedAfterCue = DirectorAssistSolver.EvaluateShot(
            shot with { SmoothingSeconds = 0f },
            2.05f,
            afterCue.CharactersByTrackId["char_a"].DefaultAnchors,
            historicalAnchorSampler: null);
        Assert.Equal(expectedAfterCue.Position.X, afterCue.Camera.Position.X, precision: 3);
        Assert.Equal(expectedAfterCue.Position.Y, afterCue.Camera.Position.Y, precision: 3);
        Assert.Equal(expectedAfterCue.Position.Z, afterCue.Camera.Position.Z, precision: 3);
        Assert.Equal(expectedAfterCue.LookAtTarget.X, afterCue.Camera.LookAtTarget.X, precision: 3);
        Assert.Equal(expectedAfterCue.LookAtTarget.Z, afterCue.Camera.LookAtTarget.Z, precision: 3);
    }

    private static void WriteVmdBoneFrame(
        BinaryWriter bw,
        string boneName,
        uint frame,
        Vector3 trans,
        Quaternion rot,
        byte x1,
        byte y1,
        byte x2,
        byte y2)
    {
        var nameBytes = new byte[15];
        Encoding.ASCII.GetBytes(boneName).CopyTo(nameBytes, 0);
        bw.Write(nameBytes);
        bw.Write(frame);
        bw.Write(trans.X);
        bw.Write(trans.Y);
        bw.Write(trans.Z);
        bw.Write(rot.X);
        bw.Write(rot.Y);
        bw.Write(rot.Z);
        bw.Write(rot.W);

        var interp = new byte[64];
        for (var ch = 0; ch < 4; ch++)
        {
            interp[ch] = x1;
            interp[4 + ch] = y1;
            interp[8 + ch] = x2;
            interp[12 + ch] = y2;
        }

        bw.Write(interp);
    }

    private static void WriteVmdMorphFrame(BinaryWriter bw, string morphName, uint frame, float weight)
    {
        var nameBytes = new byte[15];
        Encoding.ASCII.GetBytes(morphName).CopyTo(nameBytes, 0);
        bw.Write(nameBytes);
        bw.Write(frame);
        bw.Write(weight);
    }
}
