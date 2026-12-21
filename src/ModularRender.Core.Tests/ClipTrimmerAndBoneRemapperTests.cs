using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;
using ModularRender.Core.Compiler;
using ModularRender.Core.Graph;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.Rigging;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class ClipTrimmerAndBoneRemapperTests
{
    [Fact]
    public void BuildMapping_UserOverridesWinOverAuthoritativeAndAllowExplicitUnmap()
    {
        var skeletonBones = new[]
        {
            "PelvisRoot", "TorsoMid", "SkullTop",
            "L_Arm_Upper_Custom", "L_Arm_Fore_Custom",
            "R_Arm_Upper_Custom", "R_Arm_Fore_Custom",
            "LeftUpperLeg", "LeftLowerLeg", "RightUpperLeg", "RightLowerLeg",
            "ExtraChestBone"
        };

        var authoritative = new Dictionary<HumanoidBone, string>
        {
            [HumanoidBone.Hips] = "PelvisRoot",
            [HumanoidBone.Chest] = "ExtraChestBone"
        };

        var userOverrides = new Dictionary<HumanoidBone, string>
        {
            [HumanoidBone.Spine] = "TorsoMid",
            [HumanoidBone.Head] = "SkullTop",
            [HumanoidBone.LeftUpperArm] = "L_Arm_Upper_Custom",
            [HumanoidBone.LeftLowerArm] = "L_Arm_Fore_Custom",
            [HumanoidBone.RightUpperArm] = "R_Arm_Upper_Custom",
            [HumanoidBone.RightLowerArm] = "R_Arm_Fore_Custom",
            // Explicitly unmap Chest even though authoritative metadata declared it
            [HumanoidBone.Chest] = HumanoidBoneMap.UnmappedBoneSentinel
        };

        var mapping = HumanoidBoneMap.BuildMapping(
            "NonStandardHero",
            "hero.fbx",
            "FBX",
            skeletonBones,
            authoritative,
            userOverrides);

        Assert.True(mapping.IsValidHumanoid);
        Assert.Equal("PelvisRoot", mapping.MappedBones[HumanoidBone.Hips]);
        Assert.Equal("L_Arm_Upper_Custom", mapping.MappedBones[HumanoidBone.LeftUpperArm]);
        Assert.False(mapping.MappedBones.ContainsKey(HumanoidBone.Chest));
    }

    [Fact]
    public void BoneRemapperAnalyzer_SuggestCandidatesAndAutoSuggest_HandlesNonStandardNamesAndRespectsSides()
    {
        var nonStandardBones = new[]
        {
            "jnt_pelvis_01",
            "jnt_spine_01",
            "jnt_head_01",
            "jnt_bicep_L",
            "jnt_forearm_L",
            "jnt_bicep_R",
            "jnt_forearm_R",
            "jnt_thigh_L",
            "jnt_shin_L",
            "jnt_thigh_R",
            "jnt_shin_R"
        };

        var autoMapping = HumanoidBoneMap.BuildMapping("CustomRig", "rig.glb", "glTF", nonStandardBones);
        Assert.False(autoMapping.IsValidHumanoid);

        var leftArmSuggestions = BoneRemapperAnalyzer.SuggestCandidates(HumanoidBone.LeftUpperArm, nonStandardBones);
        Assert.NotEmpty(leftArmSuggestions);
        Assert.Equal("jnt_bicep_L", leftArmSuggestions[0].SkeletonBoneName);
        Assert.DoesNotContain(leftArmSuggestions, s => s.SkeletonBoneName == "jnt_bicep_R");

        var proposed = BoneRemapperAnalyzer.AutoSuggestMissing(autoMapping);
        Assert.Equal("jnt_pelvis_01", proposed[HumanoidBone.Hips]);
        Assert.Equal("jnt_bicep_L", proposed[HumanoidBone.LeftUpperArm]);
        Assert.Equal("jnt_bicep_R", proposed[HumanoidBone.RightUpperArm]);
        Assert.Equal("jnt_thigh_L", proposed[HumanoidBone.LeftUpperLeg]);
        Assert.Equal("jnt_shin_R", proposed[HumanoidBone.RightLowerLeg]);

        var remapped = HumanoidBoneMap.BuildMapping("CustomRig", "rig.glb", "glTF", nonStandardBones, userOverrides: proposed);
        Assert.True(remapped.IsValidHumanoid);
    }

    [Fact]
    public void BoneRemapperAnalyzer_MirrorOverridesAndValidation_DetectsMirrorsAndDuplicates()
    {
        var bones = new[] { "L_Shoulder_01", "R_Shoulder_01", "左腕カスタム", "右腕カスタム", "SharedBone" };
        var effective = new Dictionary<HumanoidBone, string>
        {
            [HumanoidBone.LeftShoulder] = "L_Shoulder_01",
            [HumanoidBone.LeftUpperArm] = "左腕カスタム"
        };

        var mirrored = BoneRemapperAnalyzer.MirrorOverrides(effective, existingOverrides: null, bones);
        Assert.Equal("R_Shoulder_01", mirrored[HumanoidBone.RightShoulder]);
        Assert.Equal("右腕カスタム", mirrored[HumanoidBone.RightUpperArm]);

        var dupOverrides = new Dictionary<HumanoidBone, string>
        {
            [HumanoidBone.Spine] = "SharedBone",
            [HumanoidBone.Chest] = "SharedBone",
            [HumanoidBone.Head] = "NonExistentBone"
        };

        var dupMap = HumanoidBoneMap.BuildMapping("Dup", "dup.glb", "glTF", bones, userOverrides: dupOverrides);
        var report = BoneRemapperAnalyzer.Validate(dupMap, dupOverrides);
        Assert.Single(report.DuplicateAssignments);
        Assert.Equal("SharedBone", report.DuplicateAssignments[0].SkeletonBoneName);
        Assert.Contains(HumanoidBone.Head, report.MissingTargetBones);
        Assert.NotEqual(
            BoneRemapperAnalyzer.ComputeOverridesFingerprint(mirrored),
            BoneRemapperAnalyzer.ComputeOverridesFingerprint(dupOverrides));
    }

    [Fact]
    public void AnimationClipRef_TrimValidationAndCompilerEvaluation_RemapsClipTimestampsDeterministically()
    {
        var invalidAnim = new ModularAnimation
        {
            GroupId = "locomotion",
            AnimationId = "bad_trim",
            Main = new AnimationClipRef("clips/walk.glb", "Walk", TrimStartSeconds: 2.0f, TrimEndSeconds: 1.5f)
        };
        Assert.Contains(invalidAnim.Validate(), e => e.Contains("trim_end_seconds", StringComparison.OrdinalIgnoreCase));

        var validAnim = new ModularAnimation
        {
            PackId = "test_pack",
            GroupId = "locomotion",
            AnimationId = "walk_slice",
            Loop = true,
            Main = new AnimationClipRef("clips/walk.glb", "Walk", TrimStartSeconds: 1.0f, TrimEndSeconds: 2.5f),
            NeutralPoints = [0.0f, 0.5f]
        };
        Assert.Empty(validAnim.Validate());

        var library = new AnimationLibrary();
        library.RegisterOrReplacePack(new AnimationPackManifest
        {
            PackId = "test_pack",
            Name = "Test Pack",
            Version = "1.0.0",
            Animations = [validAnim]
        });

        var graph = new SceneFlowGraph("g_trim");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n1",
            AnimationId = validAnim.Id,
            Parameters = new NodeParameters { LoopCount = 2 }
        });
        graph.SetEntryNode("n1");

        var compiled = SceneGraphCompiler.Compile(graph, library);
        Assert.False(compiled.HasErrors);
        Assert.Single(compiled.Segments);

        var seg = compiled.Segments[0];
        Assert.Equal(1.0f, seg.ClipTrimStartSeconds, precision: 3);
        Assert.Equal(1.5f, seg.ClipRawDurationSeconds, precision: 3);
        Assert.Equal(3.0f, compiled.TotalDuration, precision: 3);

        // At t = 0.0 -> source clip time 1.0, normalized 0.0
        var s0 = compiled.Evaluate(0.0f);
        Assert.Equal(1.0f, s0.Primary!.LocalClipTimeSeconds, precision: 3);
        Assert.Equal(0.0f, s0.Primary.NormalizedClipTime, precision: 3);

        // At t = 0.75 -> halfway through trimmed window -> source clip time 1.75, normalized 0.5
        var sMid = compiled.Evaluate(0.75f);
        Assert.Equal(1.75f, sMid.Primary!.LocalClipTimeSeconds, precision: 3);
        Assert.Equal(0.5f, sMid.Primary.NormalizedClipTime, precision: 3);

        // At t = 1.75 -> second loop -> wraps cleanly back inside [1.0, 2.5] to 1.25!
        var sLoop2 = compiled.Evaluate(1.75f);
        Assert.Equal(1.25f, sLoop2.Primary!.LocalClipTimeSeconds, precision: 3);
        Assert.InRange(sLoop2.Primary.NormalizedClipTime, 0.15f, 0.18f);
    }

    [Fact]
    public void ClipAnalysisSolver_DetectsActiveRange_BestLoopSlice_AndNeutralPoints()
    {
        // Build a synthetic 4.0s clip at 20 fps:
        // [0.0..0.6s]: static idle lead-in
        // [0.6..3.0s]: 2 clean 1.2s bipedal walk cycles (sinusoidal opposing upper-leg pitch)
        // [3.0..4.0s]: static idle tail
        const float fps = 20f;
        const float cyclePeriod = 1.2f;
        var frames = new List<ClipPoseFrame>();

        for (var i = 0; i <= 80; i++)
        {
            var t = i / fps;
            float leftLegPitch = 0f;
            float rightLegPitch = 0f;
            float hipsHeight = 1.0f;

            if (t >= 0.6f && t <= 3.0f)
            {
                var phase = ((t - 0.6f) / cyclePeriod) * MathF.Tau;
                leftLegPitch = MathF.Sin(phase) * 0.55f;
                rightLegPitch = -MathF.Sin(phase) * 0.55f;
                hipsHeight = 1.0f - (0.04f * MathF.Abs(MathF.Sin(phase)));
            }

            var pose = new BoundaryPoseSnapshot(
                new Dictionary<HumanoidBone, Quaternion>
                {
                    [HumanoidBone.LeftUpperLeg] = Quaternion.CreateFromAxisAngle(Vector3.UnitX, leftLegPitch),
                    [HumanoidBone.RightUpperLeg] = Quaternion.CreateFromAxisAngle(Vector3.UnitX, rightLegPitch),
                    [HumanoidBone.Spine] = Quaternion.Identity
                },
                NormalizedHipsHeight: hipsHeight);

            frames.Add(new ClipPoseFrame(t, pose));
        }

        // 1. Active range should strip static lead-in & trailing tail.
        var active = ClipAnalysisSolver.DetectActiveMotionRange(frames);
        Assert.True(active.TrimmedLeadingIdle);
        Assert.True(active.TrimmedTrailingIdle);
        Assert.InRange(active.StartTimeSeconds, 0.45f, 0.70f);
        Assert.InRange(active.EndTimeSeconds, 2.90f, 3.15f);

        // 2. Loop slice finder should find a smooth loop over the periodic walk portion.
        var loops = ClipAnalysisSolver.FindBestLoopSlices(frames, minLoopDurationSeconds: 0.9f, maxLoopDurationSeconds: 1.5f);
        Assert.NotEmpty(loops);
        Assert.Equal(PoseContinuityRating.Smooth, loops[0].Rating);
        Assert.InRange(loops[0].DurationSeconds, 1.05f, 1.35f);

        // 3. Neutral-point auto-detector on one cycle [0.6, 1.8] should detect 0.0 and ~0.5 passing poses.
        var neutrals = ClipAnalysisSolver.DetectNeutralPoints(frames, 0.6f, 1.8f, isLoop: true, maxNeutralPoints: 3);
        Assert.Contains(neutrals, n => n.NormalizedTime <= 0.05f);
        Assert.Contains(neutrals, n => n.NormalizedTime >= 0.42f && n.NormalizedTime <= 0.58f);
    }

    [Fact]
    public void UserLibrariesAndSceneProject_PersistBoneMappingOverridesAndTrimmedMotions()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mr_step66_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var charStorePath = Path.Combine(tempDir, "imported_characters.json");
            var charLib = new UserCharacterLibrary(charStorePath);
            var fakeModelPath = Path.Combine(tempDir, "nonstandard.fbx");
            File.WriteAllText(fakeModelPath, "stub");

            var overrides = new Dictionary<HumanoidBone, string>
            {
                [HumanoidBone.Hips] = "RootPelvis",
                [HumanoidBone.LeftUpperArm] = "L_Arm_01"
            };
            var charRec = charLib.Upsert(fakeModelPath, "Nonstandard Hero", 1.1f, ["humanoid"], "FBX", overrides);
            Assert.NotNull(charRec.BoneMappingOverrides);

            var reloadedCharLib = new UserCharacterLibrary(charStorePath);
            Assert.Single(reloadedCharLib.Entries);
            Assert.Equal("RootPelvis", reloadedCharLib.Entries[0].BoneMappingOverrides![HumanoidBone.Hips]);

            // Multi-clip motion library persistence
            var motionStorePath = Path.Combine(tempDir, "imported_motions.json");
            var motionLib = new UserMotionLibrary(motionStorePath);
            var fakeMotionPath = Path.Combine(tempDir, "locomotion_pack.fbx");
            File.WriteAllText(fakeMotionPath, "stub");

            var m1 = motionLib.Upsert(
                fakeMotionPath, "Walk Slice", isPose: false, durationSeconds: 1.2f, formatLabel: "FBX",
                clipName: "Take01", sourceDurationSeconds: 4.0f, trimStartSeconds: 0.6f, trimEndSeconds: 1.8f,
                loop: true, neutralPoints: [0.0f, 0.5f], groupId: "locomotion", motionMode: MotionMode.RootMotion);
            var m2 = motionLib.Upsert(
                fakeMotionPath, "Run Slice", isPose: false, durationSeconds: 0.8f, formatLabel: "FBX",
                clipName: "Take02", sourceDurationSeconds: 2.5f, trimStartSeconds: 0.2f, trimEndSeconds: 1.0f,
                loop: true, neutralPoints: [0.0f, 0.5f], groupId: "locomotion", motionMode: MotionMode.RootMotion);

            var reloadedMotionLib = new UserMotionLibrary(motionStorePath);
            Assert.Equal(2, reloadedMotionLib.Entries.Count);
            var savedWalk = reloadedMotionLib.Entries.Single(e => e.Id == m1.Id);
            Assert.Equal("Take01", savedWalk.ClipName);
            Assert.Equal(0.6f, savedWalk.TrimStartSeconds);
            Assert.Equal(1.8f, savedWalk.TrimEndSeconds);
            Assert.Equal([0.0f, 0.5f], savedWalk.NeutralPoints);
            Assert.Equal(MotionMode.RootMotion, savedWalk.MotionMode);
            Assert.NotEqual(m1.Id, m2.Id);

            // SceneProject JSON round-trip with BoneMappingOverrides
            var proj = new SceneProject("p1", "Remap Test");
            proj.AddCharacterTrack(new CharacterTrack
            {
                TrackId = "c1",
                DisplayName = "Hero",
                GraphId = "g1",
                BoneMappingOverrides = overrides
            });
            var json = proj.ToJson();
            var roundTripped = SceneProject.FromJson(json);
            Assert.Equal("L_Arm_01", roundTripped.CharacterTracks[0].BoneMappingOverrides![HumanoidBone.LeftUpperArm]);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
