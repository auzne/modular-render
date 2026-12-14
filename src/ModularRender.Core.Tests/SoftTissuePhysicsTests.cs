using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Commands;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class SoftTissuePhysicsTests
{
    [Fact]
    public void SoftTissueRigDiscovery_DiscoversMultiFormatBonesAndExcludesStructuralOrCostumeBones()
    {
        var boneNames = new[]
        {
            "Hips",                // 0 canonical
            "Spine",               // 1 canonical
            "Chest",               // 2 canonical
            "Head",                // 3 canonical
            "LeftUpperLeg",        // 4 canonical
            "RightUpperLeg",       // 5 canonical
            "J_Sec_L_Bust1",       // 6 VRM breast L depth 0
            "J_Sec_L_Bust2",       // 7 VRM breast L depth 1
            "J_Sec_L_Bust2_end",   // 8 leaf dummy -> excluded
            "右胸1",                // 9 MMD breast R depth 0
            "右胸先",               // 10 MMD leaf dummy -> excluded
            "Glute_L",             // 11 glTF/FBX glute L
            "お尻R",                // 12 MMD glute R
            "Belly_Jiggle",        // 13 belly
            "Thigh_Fat_L",         // 14 thigh soft L
            "Cheek_L",             // 15 facial cheek under Head -> excluded
            "Hair_Front_L",        // 16 hair -> excluded
            "Skirt_Back_01",       // 17 skirt -> excluded
            "CustomWobbleBone"     // 18 custom user bone
        };

        var parents = new[]
        {
            -1, // 0 Hips
            0,  // 1 Spine
            1,  // 2 Chest
            2,  // 3 Head
            0,  // 4 LeftUpperLeg
            0,  // 5 RightUpperLeg
            2,  // 6 J_Sec_L_Bust1
            6,  // 7 J_Sec_L_Bust2
            7,  // 8 J_Sec_L_Bust2_end
            2,  // 9 右胸1
            9,  // 10 右胸先
            0,  // 11 Glute_L
            0,  // 12 お尻R
            1,  // 13 Belly_Jiggle
            4,  // 14 Thigh_Fat_L
            3,  // 15 Cheek_L (under Head!)
            3,  // 16 Hair_Front_L
            0,  // 17 Skirt_Back_01
            2   // 18 CustomWobbleBone
        };

        var mapping = new RigBoneMapping
        {
            CharacterName = "TestRig",
            SourcePath = "test.glb",
            FormatName = "glTF",
            MappedBones = new Dictionary<HumanoidBone, string>
            {
                [HumanoidBone.Hips] = "Hips",
                [HumanoidBone.Spine] = "Spine",
                [HumanoidBone.Chest] = "Chest",
                [HumanoidBone.Head] = "Head",
                [HumanoidBone.LeftUpperLeg] = "LeftUpperLeg",
                [HumanoidBone.RightUpperLeg] = "RightUpperLeg"
            },
            UnmappedRequiredBones = [],
            AllSkeletonBones = boneNames
        };

        var blendShapes = new[]
        {
            "Fcl_ALL_Joy",
            "Breast_BounceUp_L",
            "Glute_Squish_R",
            "Belly_Jiggle"
        };

        var profile = SoftTissueRigDiscovery.Discover(
            boneNames,
            parents,
            mapping,
            customBoneNames: ["CustomWobbleBone"],
            blendShapeNames: blendShapes);

        var discoveredNames = profile.BoneNodes.Select(n => n.BoneName).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("J_Sec_L_Bust1", discoveredNames);
        Assert.Contains("J_Sec_L_Bust2", discoveredNames);
        Assert.Contains("右胸1", discoveredNames);
        Assert.Contains("Glute_L", discoveredNames);
        Assert.Contains("お尻R", discoveredNames);
        Assert.Contains("Belly_Jiggle", discoveredNames);
        Assert.Contains("Thigh_Fat_L", discoveredNames);
        Assert.Contains("CustomWobbleBone", discoveredNames);

        // Excluded structural, dummy, facial, and costume bones
        Assert.DoesNotContain("Hips", discoveredNames);
        Assert.DoesNotContain("Chest", discoveredNames);
        Assert.DoesNotContain("LeftUpperLeg", discoveredNames);
        Assert.DoesNotContain("J_Sec_L_Bust2_end", discoveredNames);
        Assert.DoesNotContain("右胸先", discoveredNames);
        Assert.DoesNotContain("Cheek_L", discoveredNames);
        Assert.DoesNotContain("Hair_Front_L", discoveredNames);
        Assert.DoesNotContain("Skirt_Back_01", discoveredNames);

        // Verify chain hierarchy & regions
        var bust1 = profile.BoneNodes.Single(n => n.BoneName == "J_Sec_L_Bust1");
        var bust2 = profile.BoneNodes.Single(n => n.BoneName == "J_Sec_L_Bust2");
        Assert.Equal(SoftTissueRegion.Breasts, bust1.Region);
        Assert.Equal(SoftTissueSide.Left, bust1.Side);
        Assert.Equal(0, bust1.ChainDepth);
        Assert.Equal(1, bust2.ChainDepth);
        Assert.Equal("J_Sec_L_Bust1", bust2.ParentSoftTissueBoneName);

        var mmdBreastR = profile.BoneNodes.Single(n => n.BoneName == "右胸1");
        Assert.Equal(SoftTissueRegion.Breasts, mmdBreastR.Region);
        Assert.Equal(SoftTissueSide.Right, mmdBreastR.Side);

        var thighL = profile.BoneNodes.Single(n => n.BoneName == "Thigh_Fat_L");
        Assert.Equal(SoftTissueRegion.Thighs, thighL.Region);
        Assert.Equal(SoftTissueSide.Left, thighL.Side);

        var customNode = profile.BoneNodes.Single(n => n.BoneName == "CustomWobbleBone");
        Assert.Equal(SoftTissueRegion.Custom, customNode.Region);

        // Verify blendshape discovery
        Assert.Equal(3, profile.BlendShapes.Count);
        Assert.Contains(profile.BlendShapes, s => s.BlendShapeName == "Breast_BounceUp_L" && s.Region == SoftTissueRegion.Breasts && s.Axis == SoftTissueBlendShapeAxis.BounceUp);
        Assert.Contains(profile.BlendShapes, s => s.BlendShapeName == "Glute_Squish_R" && s.Region == SoftTissueRegion.Glutes && s.Axis == SoftTissueBlendShapeAxis.CompressInward);
        Assert.Contains(profile.BlendShapes, s => s.BlendShapeName == "Belly_Jiggle" && s.Region == SoftTissueRegion.Belly && s.Axis == SoftTissueBlendShapeAxis.JiggleMagnitude);
    }

    [Fact]
    public void SoftTissueSolver_IsBitExactDeterministicAcrossRuns_AndBakesRotationPositionScale()
    {
        var rig1 = MockSoftTissueSkeleton.CreateWithSoftTissueBones();
        var rig2 = MockSoftTissueSkeleton.CreateWithSoftTissueBones();
        var profile = rig1.DiscoverProfile();
        var settings = CharacterSoftTissueSettings.CreatePreset(SoftTissuePreset.Natural) with
        {
            SimulationFps = 60,
            WarmupSeconds = 0.2f
        };

        var solver1 = new SoftTissueSolver();
        var bake1 = solver1.BakeTimeline(
            "det-key",
            profile,
            rig1,
            settings,
            RagdollWorldColliderSet.Empty,
            durationSeconds: 1.5f,
            t => rig1.SetRootBounceOffset(t));

        var solver2 = new SoftTissueSolver();
        var bake2 = solver2.BakeTimeline(
            "det-key",
            profile,
            rig2,
            settings,
            RagdollWorldColliderSet.Empty,
            durationSeconds: 1.5f,
            t => rig2.SetRootBounceOffset(t));

        Assert.NotNull(bake1.BonePoseCache);
        Assert.NotNull(bake2.BonePoseCache);
        Assert.True(bake1.BonePoseCache!.HasPositions);
        Assert.True(bake1.BonePoseCache.HasScales);
        Assert.Equal(bake1.BonePoseCache.FrameCount, bake2.BonePoseCache!.FrameCount);
        Assert.Equal(bake1.BonePoseCache.BoneCount, bake2.BonePoseCache.BoneCount);

        var anyMotion = false;
        var anyScaleMod = false;
        for (var f = 0; f < bake1.BonePoseCache.FrameCount; f++)
        {
            for (var b = 0; b < bake1.BonePoseCache.BoneCount; b++)
            {
                var r1 = bake1.BonePoseCache.GetFrameBoneRotation(f, b);
                var r2 = bake2.BonePoseCache.GetFrameBoneRotation(f, b);
                var p1 = bake1.BonePoseCache.GetFrameBonePosition(f, b);
                var p2 = bake2.BonePoseCache.GetFrameBonePosition(f, b);
                var s1 = bake1.BonePoseCache.GetFrameBoneScale(f, b);
                var s2 = bake2.BonePoseCache.GetFrameBoneScale(f, b);

                Assert.Equal(r1, r2);
                Assert.Equal(p1, p2);
                Assert.Equal(s1, s2);

                // Bounds & volume preservation check
                Assert.InRange(s1.X, 0.75f, 1.26f);
                Assert.InRange(s1.Y, 0.75f, 1.26f);
                Assert.InRange(s1.Z, 0.75f, 1.26f);
                var vol = s1.X * s1.Y * s1.Z;
                Assert.InRange(vol, 0.88f, 1.12f);

                if (Quaternion.Dot(Quaternion.Identity, r1) < 0.9999f)
                    anyMotion = true;
                if (MathF.Abs(s1.Z - 1.0f) > 1e-4f || MathF.Abs(s1.Y - 1.0f) > 1e-4f)
                    anyScaleMod = true;
            }
        }

        Assert.True(anyMotion, "Expected bounce animation to produce measurable soft-tissue angular motion.");
        Assert.True(anyScaleMod, "Expected bounce animation to produce measurable squash-and-stretch scale modulation.");
    }

    [Fact]
    public void SoftTissueSolver_GravitySagAndStiffnessRespondPredictably()
    {
        var rigSoft = MockSoftTissueSkeleton.CreateWithSoftTissueBones();
        var rigFirm = MockSoftTissueSkeleton.CreateWithSoftTissueBones();
        var profile = rigSoft.DiscoverProfile();

        var softSettings = CharacterSoftTissueSettings.CreatePreset(SoftTissuePreset.Soft) with
        {
            SimulationFps = 60,
            WarmupSeconds = 0.4f,
            CollideWithSelfArms = false,
            CollideWithProps = false,
            CollideWithOtherCharacters = false
        };
        var firmSettings = CharacterSoftTissueSettings.CreatePreset(SoftTissuePreset.Firm) with
        {
            SimulationFps = 60,
            WarmupSeconds = 0.4f,
            CollideWithSelfArms = false,
            CollideWithProps = false,
            CollideWithOtherCharacters = false
        };

        var softBake = new SoftTissueSolver().BakeTimeline(
            "soft",
            profile,
            rigSoft,
            softSettings,
            RagdollWorldColliderSet.Empty,
            0.5f,
            _ => rigSoft.ResetToNeutral());

        var firmBake = new SoftTissueSolver().BakeTimeline(
            "firm",
            profile,
            rigFirm,
            firmSettings,
            RagdollWorldColliderSet.Empty,
            0.5f,
            _ => rigFirm.ResetToNeutral());

        var breastSlot = Enumerable.Range(0, softBake.BonePoseCache!.BoneCount)
            .First(i => softBake.BonePoseCache.BoneNames[i] == "Breast_L");

        var restPos = rigSoft.GetBoneLocalRestPosition(rigSoft.FindBoneByName("Breast_L"));
        var softPos = softBake.BonePoseCache.GetFrameBonePosition(softBake.BonePoseCache.FrameCount - 1, breastSlot);
        var firmPos = firmBake.BonePoseCache!.GetFrameBonePosition(firmBake.BonePoseCache.FrameCount - 1, breastSlot);

        var softDropY = restPos.Y - softPos.Y;
        var firmDropY = restPos.Y - firmPos.Y;
        Assert.True(softDropY > 0.001f, $"Expected downward gravity sag, got {softDropY:F5}m.");
        Assert.True(softDropY > firmDropY * 1.5f, $"Expected Soft preset sag ({softDropY:F5}m) > Firm preset sag ({firmDropY:F5}m).");
    }

    [Fact]
    public void SoftTissueSolver_ColliderCompressionRespondsToSelfArmPropAndOtherCharacter()
    {
        var rigNoCol = MockSoftTissueSkeleton.CreateWithSoftTissueBones();
        var rigWithCol = MockSoftTissueSkeleton.CreateWithSoftTissueBones();
        var profile = rigNoCol.DiscoverProfile();

        // Place a chair seat OBB pressing right into the glutes + an external character capsule pressing into the chest.
        var gluteWorldPos = rigWithCol.GetBoneWorldPosition(rigWithCol.FindBoneByName("Glute_L"));
        var breastWorldPos = rigWithCol.GetBoneWorldPosition(rigWithCol.FindBoneByName("Breast_L"));

        var chairCollider = new RagdollOrientedBoxCollider(
            gluteWorldPos + new Vector3(0f, -0.05f, -0.05f),
            new Vector3(0.25f, 0.06f, 0.25f),
            Quaternion.Identity);
        var worldColliders = new RagdollWorldColliderSet([chairCollider], []);

        var externalCharCapsule = new SoftTissueCapsuleCollider(
            PointA: breastWorldPos + new Vector3(-0.08f, 0f, 0.06f),
            PointB: breastWorldPos + new Vector3(+0.08f, 0f, 0.06f),
            Radius: 0.065f,
            IsSelfBody: false);

        var noColSettings = CharacterSoftTissueSettings.CreatePreset(SoftTissuePreset.Natural) with
        {
            CollideWithSelfArms = false,
            CollideWithProps = false,
            CollideWithOtherCharacters = false,
            WarmupSeconds = 0.2f
        };
        var withColSettings = noColSettings with
        {
            CollideWithProps = true,
            CollideWithOtherCharacters = true,
            CompressionStrength = 1.25f
        };

        var bakeNoCol = new SoftTissueSolver().BakeTimeline(
            "nocol",
            profile,
            rigNoCol,
            noColSettings,
            RagdollWorldColliderSet.Empty,
            0.5f,
            _ => rigNoCol.ResetToNeutral());

        var bakeWithCol = new SoftTissueSolver().BakeTimeline(
            "withcol",
            profile,
            rigWithCol,
            withColSettings,
            worldColliders,
            0.5f,
            _ => rigWithCol.ResetToNeutral(),
            _ => [externalCharCapsule]);

        Assert.True(bakeWithCol.ColliderContactCount > 0, "Expected prop & external character colliders to register soft-tissue contacts.");

        var breastSlot = Enumerable.Range(0, bakeWithCol.BonePoseCache!.BoneCount)
            .First(i => bakeWithCol.BonePoseCache.BoneNames[i] == "Breast_L");
        var gluteSlot = Enumerable.Range(0, bakeWithCol.BonePoseCache.BoneCount)
            .First(i => bakeWithCol.BonePoseCache.BoneNames[i] == "Glute_L");

        var lastFrame = bakeWithCol.BonePoseCache.FrameCount - 1;
        var breastNoColZ = bakeNoCol.BonePoseCache!.GetFrameBonePosition(lastFrame, breastSlot).Z;
        var breastWithColZ = bakeWithCol.BonePoseCache.GetFrameBonePosition(lastFrame, breastSlot).Z;
        Assert.True(breastWithColZ < breastNoColZ - 0.002f, $"Expected external capsule to compress Breast_L inward (-Z): {breastWithColZ:F4} vs {breastNoColZ:F4}");

        var gluteNoColY = bakeNoCol.BonePoseCache.GetFrameBonePosition(lastFrame, gluteSlot).Y;
        var gluteWithColY = bakeWithCol.BonePoseCache.GetFrameBonePosition(lastFrame, gluteSlot).Y;
        Assert.True(gluteWithColY > gluteNoColY + 0.001f, $"Expected chair seat OBB to compress Glute_L upward (+Y): {gluteWithColY:F4} vs {gluteNoColY:F4}");

        // Compression should squash the breast along outward Z and preserve volume by expanding orthogonal axes.
        var breastScale = bakeWithCol.BonePoseCache.GetFrameBoneScale(lastFrame, breastSlot);
        Assert.True(breastScale.Z < 0.98f, $"Expected breast Z squash under compression, got {breastScale.Z:F4}");
        Assert.True(breastScale.X > 1.005f, $"Expected volume-preserving lateral bulge under compression, got {breastScale.X:F4}");
    }

    [Fact]
    public void SoftTissueSolver_TeleportGuardPreventsExplosionAcrossTransformCue()
    {
        var rig = MockSoftTissueSkeleton.CreateWithSoftTissueBones();
        var profile = rig.DiscoverProfile();
        var settings = CharacterSoftTissueSettings.CreatePreset(SoftTissuePreset.Soft) with
        {
            SimulationFps = 60,
            WarmupSeconds = 0.1f
        };

        var bake = new SoftTissueSolver().BakeTimeline(
            "teleport",
            profile,
            rig,
            settings,
            RagdollWorldColliderSet.Empty,
            durationSeconds: 1.0f,
            t =>
            {
                rig.ResetToNeutral();
                if (t >= 0.4f)
                    rig.SetRootWorldOffset(new Vector3(15f, 0f, -10f));
            });

        Assert.NotNull(bake.BonePoseCache);
        for (var f = 0; f < bake.BonePoseCache!.FrameCount; f++)
        {
            for (var b = 0; b < bake.BonePoseCache.BoneCount; b++)
            {
                var p = bake.BonePoseCache.GetFrameBonePosition(f, b);
                var r = bake.BonePoseCache.GetFrameBoneRotation(f, b);
                var s = bake.BonePoseCache.GetFrameBoneScale(f, b);
                Assert.True(float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z));
                Assert.True(float.IsFinite(r.X) && float.IsFinite(r.Y) && float.IsFinite(r.Z) && float.IsFinite(r.W));
                Assert.InRange(s.X, 0.75f, 1.25f);
            }
        }
    }

    [Fact]
    public void SoftTissueSolver_BonelessAutoFallbackSynthesizesVirtualZonesDeterministically()
    {
        var bonelessRig = MockSoftTissueSkeleton.CreateBonelessHumanoid();
        var profile = bonelessRig.DiscoverProfile();
        Assert.False(profile.HasSoftTissueBones);

        var autoSettings = CharacterSoftTissueSettings.CreatePreset(SoftTissuePreset.Natural) with
        {
            BonelessFallbackMode = SoftTissueFallbackMode.Auto,
            BonelessFallbackIntensity = 1.0f,
            WarmupSeconds = 0.15f
        };

        var autoBake = new SoftTissueSolver().BakeTimeline(
            "boneless-auto",
            profile,
            bonelessRig,
            autoSettings,
            RagdollWorldColliderSet.Empty,
            durationSeconds: 1.0f,
            t => bonelessRig.SetRootBounceOffset(t));

        Assert.Null(autoBake.BonePoseCache);
        Assert.False(autoBake.FallbackCache.IsEmpty);
        Assert.Equal(5, autoBake.ActiveVirtualZoneCount);

        var disps = new Vector3[5];
        var comps = new float[5];
        Assert.True(autoBake.FallbackCache.Sample(0.45f, disps, comps));
        Assert.True(disps.Any(d => d.Length() > 0.001f), "Expected measurable virtual-zone displacement on boneless rig during bounce.");

        // Off mode disables fallback cleanly
        var offBake = new SoftTissueSolver().BakeTimeline(
            "boneless-off",
            profile,
            bonelessRig,
            autoSettings with { BonelessFallbackMode = SoftTissueFallbackMode.Off },
            RagdollWorldColliderSet.Empty,
            durationSeconds: 0.5f,
            t => bonelessRig.SetRootBounceOffset(t));

        Assert.False(offBake.HasBakedData);
        Assert.True(offBake.FallbackCache.IsEmpty);
    }

    [Fact]
    public void CharacterSoftTissueSettings_JsonSerializationValidationAndUndoRedoRoundTrip()
    {
        var project = new SceneProject("soft-tissue-test");
        var track = new CharacterTrack
        {
            TrackId = "char_a",
            DisplayName = "Hero",
            GraphId = "graph_a",
            SoftTissue = CharacterSoftTissueSettings.CreatePreset(SoftTissuePreset.Stylized) with
            {
                CustomBoneNames = ["ExtraJiggle"],
                DisabledBones = ["Thigh_Fat_L"]
            }
        };
        project.AddCharacterTrack(track);

        var json = project.ToJson();
        var restored = SceneProject.FromJson(json);
        var restoredTrack = restored.TryGetCharacterTrack("char_a");
        Assert.NotNull(restoredTrack);
        Assert.True(restoredTrack!.SoftTissue.Enabled);
        Assert.Equal(1.35f, restoredTrack.SoftTissue.GlobalIntensity, precision: 3);
        Assert.Equal(1.70f, restoredTrack.SoftTissue.Breasts.Bounce, precision: 3);
        Assert.Contains("ExtraJiggle", restoredTrack.SoftTissue.CustomBoneNames);
        Assert.Contains("Thigh_Fat_L", restoredTrack.SoftTissue.DisabledBones);
        Assert.Empty(restoredTrack.Validate());

        // Invalid range caught by validation
        var invalidTrack = restoredTrack with
        {
            SoftTissue = restoredTrack.SoftTissue with { GlobalIntensity = 9.9f, SimulationFps = 5 }
        };
        Assert.NotEmpty(invalidTrack.Validate());

        // Undo/Redo round-trip via UpdateCharacterTrackCommand
        var history = new CommandHistory();
        var toggled = restoredTrack with { SoftTissue = restoredTrack.SoftTissue with { Enabled = false } };
        history.Execute(new UpdateCharacterTrackCommand(restored, toggled), allowMerge: false);
        Assert.False(restored.TryGetCharacterTrack("char_a")!.SoftTissue.Enabled);

        history.Undo();
        Assert.True(restored.TryGetCharacterTrack("char_a")!.SoftTissue.Enabled);

        history.Redo();
        Assert.False(restored.TryGetCharacterTrack("char_a")!.SoftTissue.Enabled);
    }

    private sealed class MockSoftTissueSkeleton : ISoftTissueSkeletonAdapter
    {
        private readonly List<BoneData> _bones = [];
        private readonly Dictionary<HumanoidBone, int> _canonical = [];
        private Vector3 _rootOffset = Vector3.Zero;

        public static MockSoftTissueSkeleton CreateBonelessHumanoid()
        {
            var s = new MockSoftTissueSkeleton();
            var hips = s.AddBone("Hips", -1, new Vector3(0f, 0.95f, 0f), HumanoidBone.Hips);
            var spine = s.AddBone("Spine", hips, new Vector3(0f, 0.14f, 0f), HumanoidBone.Spine);
            var chest = s.AddBone("Chest", spine, new Vector3(0f, 0.18f, 0f), HumanoidBone.Chest);
            var neck = s.AddBone("Neck", chest, new Vector3(0f, 0.16f, 0f), HumanoidBone.Neck);
            s.AddBone("Head", neck, new Vector3(0f, 0.10f, 0f), HumanoidBone.Head);

            var lArm = s.AddBone("LeftUpperArm", chest, new Vector3(0.18f, 0.12f, 0f), HumanoidBone.LeftUpperArm);
            var lFore = s.AddBone("LeftLowerArm", lArm, new Vector3(0.24f, 0f, 0f), HumanoidBone.LeftLowerArm);
            s.AddBone("LeftHand", lFore, new Vector3(0.22f, 0f, 0f), HumanoidBone.LeftHand);

            var rArm = s.AddBone("RightUpperArm", chest, new Vector3(-0.18f, 0.12f, 0f), HumanoidBone.RightUpperArm);
            var rFore = s.AddBone("RightLowerArm", rArm, new Vector3(-0.24f, 0f, 0f), HumanoidBone.RightLowerArm);
            s.AddBone("RightHand", rFore, new Vector3(-0.22f, 0f, 0f), HumanoidBone.RightHand);

            var lLeg = s.AddBone("LeftUpperLeg", hips, new Vector3(0.09f, -0.05f, 0f), HumanoidBone.LeftUpperLeg);
            var lKnee = s.AddBone("LeftLowerLeg", lLeg, new Vector3(0f, -0.42f, 0f), HumanoidBone.LeftLowerLeg);
            s.AddBone("LeftFoot", lKnee, new Vector3(0f, -0.42f, 0f), HumanoidBone.LeftFoot);

            var rLeg = s.AddBone("RightUpperLeg", hips, new Vector3(-0.09f, -0.05f, 0f), HumanoidBone.RightUpperLeg);
            var rKnee = s.AddBone("RightLowerLeg", rLeg, new Vector3(0f, -0.42f, 0f), HumanoidBone.RightLowerLeg);
            s.AddBone("RightFoot", rKnee, new Vector3(0f, -0.42f, 0f), HumanoidBone.RightFoot);

            return s;
        }

        public static MockSoftTissueSkeleton CreateWithSoftTissueBones()
        {
            var s = CreateBonelessHumanoid();
            var chest = s.FindCanonicalBone(HumanoidBone.Chest);
            var hips = s.FindCanonicalBone(HumanoidBone.Hips);
            var spine = s.FindCanonicalBone(HumanoidBone.Spine);

            var bL = s.AddBone("Breast_L", chest, new Vector3(0.085f, -0.01f, 0.10f));
            s.AddBone("Breast_L_end", bL, new Vector3(0f, 0f, 0.08f));
            var bR = s.AddBone("Breast_R", chest, new Vector3(-0.085f, -0.01f, 0.10f));
            s.AddBone("Breast_R_end", bR, new Vector3(0f, 0f, 0.08f));

            var gL = s.AddBone("Glute_L", hips, new Vector3(0.085f, -0.05f, -0.09f));
            s.AddBone("Glute_L_end", gL, new Vector3(0f, 0f, -0.08f));
            var gR = s.AddBone("Glute_R", hips, new Vector3(-0.085f, -0.05f, -0.09f));
            s.AddBone("Glute_R_end", gR, new Vector3(0f, 0f, -0.08f));

            var belly = s.AddBone("Belly_Jiggle", spine, new Vector3(0f, 0.02f, 0.10f));
            s.AddBone("Belly_Jiggle_end", belly, new Vector3(0f, 0f, 0.07f));
            return s;
        }

        public SoftTissueRigProfile DiscoverProfile()
        {
            var names = _bones.Select(b => b.Name).ToArray();
            var parents = _bones.Select(b => b.Parent).ToArray();
            var mapDict = _canonical.ToDictionary(kv => kv.Key, kv => _bones[kv.Value].Name);
            var mapping = new RigBoneMapping
            {
                CharacterName = "MockRig",
                SourcePath = "mock.glb",
                FormatName = "glTF",
                MappedBones = mapDict,
                UnmappedRequiredBones = [],
                AllSkeletonBones = names
            };
            return SoftTissueRigDiscovery.Discover(names, parents, mapping);
        }

        public int FindBoneByName(string name) =>
            _bones.FindIndex(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));

        public void ResetToNeutral()
        {
            _rootOffset = Vector3.Zero;
            for (var i = 0; i < _bones.Count; i++)
            {
                _bones[i].PosePos = _bones[i].RestPos;
                _bones[i].PoseRot = Quaternion.Identity;
                _bones[i].PoseScale = Vector3.One;
            }
        }

        public void SetRootWorldOffset(Vector3 offset) => _rootOffset = offset;

        public void SetRootBounceOffset(float timeSeconds)
        {
            ResetToNeutral();
            var y = 0.14f * MathF.Abs(MathF.Sin(timeSeconds * MathF.PI * 3.0f));
            var x = 0.06f * MathF.Sin(timeSeconds * MathF.PI * 2.0f);
            _rootOffset = new Vector3(x, y, 0f);
        }

        private int AddBone(string name, int parent, Vector3 restPos, HumanoidBone? canonical = null)
        {
            var idx = _bones.Count;
            _bones.Add(new BoneData(name, parent, restPos));
            if (parent >= 0)
                _bones[parent].Children.Add(idx);
            if (canonical.HasValue)
                _canonical[canonical.Value] = idx;
            return idx;
        }

        public int BoneCount => _bones.Count;
        public int FindCanonicalBone(HumanoidBone bone) => _canonical.TryGetValue(bone, out var idx) ? idx : -1;
        public string GetBoneName(int boneIndex) => _bones[boneIndex].Name;
        public int GetBoneParent(int boneIndex) => _bones[boneIndex].Parent;
        public IReadOnlyList<int> GetBoneChildren(int boneIndex) => _bones[boneIndex].Children;
        public Vector3 GetBoneLocalRestPosition(int boneIndex) => _bones[boneIndex].RestPos;
        public Quaternion GetBoneLocalRestRotation(int boneIndex) => Quaternion.Identity;
        public Vector3 GetBoneLocalPosePosition(int boneIndex) => _bones[boneIndex].PosePos;
        public Quaternion GetBoneLocalPoseRotation(int boneIndex) => _bones[boneIndex].PoseRot;
        public Vector3 GetBoneLocalPoseScale(int boneIndex) => _bones[boneIndex].PoseScale;
        public Vector3 GetRootWorldPosition() => _rootOffset;
        public Quaternion GetRootWorldRotation() => Quaternion.Identity;
        public float GetWorldScale() => 1.0f;

        public Vector3 GetBoneWorldPosition(int boneIndex)
        {
            var b = _bones[boneIndex];
            if (b.Parent < 0)
                return _rootOffset + b.PosePos;

            var parentPos = GetBoneWorldPosition(b.Parent);
            var parentRot = GetBoneWorldRotation(b.Parent);
            return parentPos + Vector3.Transform(b.PosePos, parentRot);
        }

        public Quaternion GetBoneWorldRotation(int boneIndex)
        {
            var b = _bones[boneIndex];
            if (b.Parent < 0)
                return Quaternion.Normalize(b.PoseRot);

            return Quaternion.Normalize(GetBoneWorldRotation(b.Parent) * b.PoseRot);
        }

        public void SetBoneLocalPose(int boneIndex, Vector3 localPosition, Quaternion localRotation, Vector3 localScale)
        {
            _bones[boneIndex].PosePos = localPosition;
            _bones[boneIndex].PoseRot = Quaternion.Normalize(localRotation);
            _bones[boneIndex].PoseScale = localScale;
        }

        private sealed class BoneData(string name, int parent, Vector3 restPos)
        {
            public string Name { get; } = name;
            public int Parent { get; } = parent;
            public Vector3 RestPos { get; } = restPos;
            public Vector3 PosePos { get; set; } = restPos;
            public Quaternion PoseRot { get; set; } = Quaternion.Identity;
            public Vector3 PoseScale { get; set; } = Vector3.One;
            public List<int> Children { get; } = [];
        }
    }
}
