using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Text;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Audio;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.Physics;
using ModularRender.Core.Rigging;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class MmdLoaderAndPackagingTests
{
    [Fact]
    public void PmxBinaryParser_ParsesGeometry_SkinWeights_Morphs_RigidBodies_AndMapsSpringBone()
    {
        var pmxBytes = BuildSyntheticPmx(utf8: false);
        using var ms = new MemoryStream(pmxBytes);
        var doc = MmdBinaryParser.Parse(ms, "miku_sample.pmx");

        Assert.Equal(MmdModelFormat.Pmx, doc.Format);
        Assert.Equal(2.0f, doc.Version, precision: 2);
        Assert.Equal("テストモデル", doc.Name);
        Assert.Equal("Test Model", doc.NameEnglish);
        Assert.Equal(4, doc.Vertices.Count);
        Assert.Equal(6, doc.Indices.Length);
        Assert.Equal(["tex/face.png", "tex/hair.png"], doc.Textures);
        Assert.Equal(2, doc.Materials.Count);
        Assert.Equal("tex/face.png", doc.Materials[0].DiffuseTexturePath);
        Assert.Equal("tex/hair.png", doc.Materials[1].DiffuseTexturePath);
        Assert.Equal(4, doc.Bones.Count);

        // Verify normalized SDEF / BDEF4 weights
        Assert.Equal(1.0f, doc.Vertices[0].Weight0 + doc.Vertices[0].Weight1, precision: 4);
        Assert.Equal(1.0f, doc.Vertices[2].Weight0 + doc.Vertices[2].Weight1 + doc.Vertices[2].Weight2 + doc.Vertices[2].Weight3, precision: 4);

        // Vertex morph "あ" + flattened group morph "SmileOpen"
        Assert.Equal(2, doc.VertexMorphs.Count);
        var morphA = doc.VertexMorphs.Single(m => m.Name == "あ");
        Assert.Single(morphA.Offsets);
        Assert.Equal(0.5f, morphA.Offsets[0].Offset.Y, precision: 3);

        var grpMorph = doc.VertexMorphs.Single(m => m.Name == "SmileOpen");
        Assert.Single(grpMorph.Offsets);
        Assert.Equal(0.25f, grpMorph.Offsets[0].Offset.Y, precision: 3);

        // Japanese MMD bone mapping
        var mapping = HumanoidBoneMap.BuildMapping(doc.Name, "miku_sample.pmx", "MMD PMX 2.0", doc.Bones.Select(b => b.Name));
        Assert.Equal("センター", mapping.MappedBones[HumanoidBone.Hips]);
        Assert.Equal("頭", mapping.MappedBones[HumanoidBone.Head]);

        // MMD RigidBodies & Joints -> SecondaryMotionRigDefinition (1 head collider + 1 2-joint hair chain)
        var secondary = MmdSecondaryMotionMapper.BuildSecondaryMotionRig(doc);
        Assert.True(secondary.HasSimulationData);
        Assert.Single(secondary.Colliders);
        Assert.Equal("頭", secondary.Colliders[0].BoneName);
        Assert.Single(secondary.Chains);
        Assert.Equal(["髪1", "髪2"], secondary.Chains[0].Joints.Select(j => j.BoneName).ToArray());
        Assert.Contains("mmd_grp_0", secondary.Chains[0].ColliderGroupIds);
    }

    [Fact]
    public void PmdBinaryParser_DecodesShiftJisBones_BaseRelativeMorphs_AndMaterials()
    {
        var pmdBytes = BuildSyntheticPmd();
        using var ms = new MemoryStream(pmdBytes);
        var doc = MmdBinaryParser.Parse(ms, "classic.pmd");

        Assert.Equal(MmdModelFormat.Pmd, doc.Format);
        Assert.Equal(1.0f, doc.Version, precision: 2);
        Assert.Equal("PMDModel", doc.Name);
        Assert.Equal(3, doc.Vertices.Count);
        Assert.Equal(3, doc.Indices.Length);
        Assert.Single(doc.Materials);
        Assert.Equal("tex/body.bmp", doc.Materials[0].DiffuseTexturePath);
        Assert.Equal("s.spa", doc.Materials[0].SphereTexturePath);
        Assert.Equal(MmdSphereMode.Add, doc.Materials[0].SphereMode);

        // Japanese Shift-JIS bone names decoded without System.Text.Encoding.CodePages
        Assert.Equal(["センター", "上半身", "頭"], doc.Bones.Select(b => b.Name).ToArray());
        var mapping = HumanoidBoneMap.BuildMapping(doc.Name, "classic.pmd", "MMD PMD 1.0", doc.Bones.Select(b => b.Name));
        Assert.Equal("センター", mapping.MappedBones[HumanoidBone.Hips]);
        Assert.Equal("上半身", mapping.MappedBones[HumanoidBone.Spine]);
        Assert.Equal("頭", mapping.MappedBones[HumanoidBone.Head]);

        // Base-relative vertex morph mapped back to original vertex index 2
        Assert.Single(doc.VertexMorphs);
        Assert.Equal("あ", doc.VertexMorphs[0].Name);
        Assert.Single(doc.VertexMorphs[0].Offsets);
        Assert.Equal(2, doc.VertexMorphs[0].Offsets[0].VertexIndex);
    }

    [Fact]
    public void LipSyncPoseSample_MatchesJapaneseMmdVowelMorphs()
    {
        var openSample = LipSyncPoseSample.FromViseme(LipSyncViseme.D);
        var roundSample = LipSyncPoseSample.FromViseme(LipSyncViseme.F);
        var pressSample = LipSyncPoseSample.FromViseme(LipSyncViseme.A);

        Assert.Equal(openSample.MouthOpen, openSample.EvaluateBlendShapeWeight("あ"));
        Assert.Equal(openSample.MouthWide, openSample.EvaluateBlendShapeWeight("い"));
        Assert.Equal(roundSample.MouthRound, roundSample.EvaluateBlendShapeWeight("う"));
        Assert.Equal(roundSample.MouthRound, roundSample.EvaluateBlendShapeWeight("お"));
        Assert.Equal(pressSample.LipPress, pressSample.EvaluateBlendShapeWeight("ん"));
    }

    [Fact]
    public void ProjectPackager_BundlesMmdReferencedSiblingTextures_AndPreservesRelativePathsOnExtract()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"mr_mmd_bundle_{Guid.NewGuid():N}");
        var modelDir = Path.Combine(tempRoot, "my_mmd_char");
        var texDir = Path.Combine(modelDir, "tex");
        var extractDir = Path.Combine(tempRoot, "extracted");
        Directory.CreateDirectory(texDir);

        try
        {
            var pmxPath = Path.Combine(modelDir, "hero.pmx");
            File.WriteAllBytes(pmxPath, BuildSyntheticPmx(utf8: true));
            File.WriteAllBytes(Path.Combine(texDir, "face.png"), [0x89, 0x50, 0x4E, 0x47, 0x01, 0x02]);
            File.WriteAllBytes(Path.Combine(texDir, "hair.png"), [0x89, 0x50, 0x4E, 0x47, 0x03, 0x04]);
            File.WriteAllBytes(Path.Combine(texDir, "unused_big.png"), [0x00, 0x01, 0x02, 0x03]);

            var project = new SceneProject("mmd_scene", "MMD Scene", 30);
            project.AddCharacterTrack(new CharacterTrack
            {
                TrackId = "char_mmd",
                DisplayName = "MMD Hero",
                GraphId = "graph_mmd",
                PackId = null,
                CharacterAssetPath = pmxPath
            });

            var archivePath = Path.Combine(tempRoot, "scene.mrender");
            var library = new AnimationLibrary();
            var resolver = new MultiPackAssetResolver();

            var saveResult = ProjectPackager.SaveToArchive(project, archivePath, library, resolver);
            Assert.Empty(saveResult.Warnings);

            // Verify ZIP contains .pmx + only the 2 referenced textures (not unused_big.png)
            using (var zip = ZipFile.OpenRead(archivePath))
            {
                var entryNames = zip.Entries.Select(e => e.FullName).ToArray();
                Assert.Contains(entryNames, n => n.EndsWith("/hero.pmx", StringComparison.Ordinal));
                Assert.Contains(entryNames, n => n.EndsWith("/tex/face.png", StringComparison.Ordinal));
                Assert.Contains(entryNames, n => n.EndsWith("/tex/hair.png", StringComparison.Ordinal));
                Assert.DoesNotContain(entryNames, n => n.Contains("unused_big.png", StringComparison.Ordinal));
            }

            // Delete original source folder to simulate opening on another machine
            Directory.Delete(modelDir, recursive: true);

            var loadResult = ProjectPackager.LoadFromArchive(archivePath, new AnimationLibrary(), new MultiPackAssetResolver(), extractDir);
            Assert.True(loadResult.IsSuccess);
            var loadedTrack = loadResult.Project!.TryGetCharacterTrack("char_mmd");
            Assert.NotNull(loadedTrack);
            Assert.True(File.Exists(loadedTrack!.CharacterAssetPath));

            var extractedModelDir = Path.GetDirectoryName(loadedTrack.CharacterAssetPath)!;
            Assert.True(File.Exists(Path.Combine(extractedModelDir, "tex", "face.png")));
            Assert.True(File.Exists(Path.Combine(extractedModelDir, "tex", "hair.png")));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void ParsePmx_ParsesBoneTransformInheritanceFlagsForDBones()
    {
        var bytes = BuildSyntheticPmxWithInheritance();
        using var ms = new MemoryStream(bytes);
        var doc = MmdBinaryParser.Parse(ms, "dbone_test.pmx");

        Assert.Equal(3, doc.Bones.Count);
        var srcLeg = doc.Bones[0];
        var dLeg = doc.Bones[1];
        var twistBone = doc.Bones[2];

        Assert.False(srcLeg.InheritRotation);
        Assert.False(srcLeg.InheritTranslation);

        Assert.True(dLeg.InheritRotation);
        Assert.True(dLeg.InheritTranslation);
        Assert.Equal(0, dLeg.InheritParentIndex);
        Assert.Equal(1.0f, dLeg.InheritWeight, precision: 4);

        Assert.True(twistBone.InheritRotation);
        Assert.False(twistBone.InheritTranslation);
        Assert.Equal(1, twistBone.InheritParentIndex);
        Assert.Equal(-0.5f, twistBone.InheritWeight, precision: 4);
    }

    [Fact]
    public void BuildSecondaryMotionRig_HonorsJointRotationLimits_SkipsLockedChains_AndBalancesUprightBones()
    {
        // Pure synthetic PMX model with:
        // - Head (FollowBone collider, grp 0)
        // - LockedChest (dynamic single bone, joint rotLimit = 0..0 -> must be skipped!)
        // - Ear_L01 (dynamic, rotLimit = 0..0) -> Ear_L02 (dynamic, rotLimit = +-15 deg, pointing +Y)
        // - HairA1 (dynamic, rotLimit = +-10 deg, pointing -Y)
        var doc = new MmdModelDocument
        {
            Format = MmdModelFormat.Pmx,
            Version = 2.0f,
            Name = "SyntheticPhysicsModel",
            Vertices = [],
            Indices = [],
            Textures = [],
            Materials = [],
            VertexMorphs = [],
            Bones =
            [
                new MmdBone { Index = 0, Name = "頭", ParentIndex = -1, Position = new Vector3(0f, 18f, 0f) },
                new MmdBone { Index = 1, Name = "Chest_L", ParentIndex = 0, Position = new Vector3(1f, 14f, -1f) },
                new MmdBone { Index = 2, Name = "Ear_L01", ParentIndex = 0, Position = new Vector3(1f, 19f, 0f) },
                new MmdBone { Index = 3, Name = "Ear_L02", ParentIndex = 2, Position = new Vector3(1.5f, 21f, 0f) },
                new MmdBone { Index = 4, Name = "HairA1", ParentIndex = 0, Position = new Vector3(0f, 18f, 1f) },
                new MmdBone { Index = 5, Name = "HairA2", ParentIndex = 4, Position = new Vector3(0f, 15f, 1f) }
            ],
            RigidBodies =
            [
                new MmdRigidBody { Name = "HeadCol", BoneIndex = 0, GroupIndex = 0, CollisionGroupMask = 0xFFFF, Shape = MmdRigidBodyShape.Sphere, ShapeSize = new Vector3(1.2f, 0f, 0f), Position = new Vector3(0f, 18f, 0f), Mode = MmdRigidBodyMode.FollowBone },
                new MmdRigidBody { Name = "Chest_L", BoneIndex = 1, GroupIndex = 1, CollisionGroupMask = 0x0000, Shape = MmdRigidBodyShape.Sphere, ShapeSize = new Vector3(0.3f, 0f, 0f), Position = new Vector3(1f, 14f, -1f), Mode = MmdRigidBodyMode.Dynamic },
                new MmdRigidBody { Name = "Ear_L01", BoneIndex = 2, GroupIndex = 2, CollisionGroupMask = 0x0001, Shape = MmdRigidBodyShape.Capsule, ShapeSize = new Vector3(0.3f, 0.4f, 0f), Position = new Vector3(1f, 19.5f, 0f), LinearDamping = 0.9f, AngularDamping = 0.9f, Mode = MmdRigidBodyMode.Dynamic },
                new MmdRigidBody { Name = "Ear_L02", BoneIndex = 3, GroupIndex = 2, CollisionGroupMask = 0x0000, Shape = MmdRigidBodyShape.Capsule, ShapeSize = new Vector3(0.3f, 0.4f, 0f), Position = new Vector3(1.5f, 21.5f, 0f), LinearDamping = 0.95f, AngularDamping = 0.95f, Mode = MmdRigidBodyMode.Dynamic },
                new MmdRigidBody { Name = "HairA1", BoneIndex = 4, GroupIndex = 3, CollisionGroupMask = 0x0001, Shape = MmdRigidBodyShape.Sphere, ShapeSize = new Vector3(0.5f, 0f, 0f), Position = new Vector3(0f, 16.5f, 1f), LinearDamping = 0.8f, AngularDamping = 0.8f, Mode = MmdRigidBodyMode.Dynamic }
            ],
            Joints =
            [
                // Rotation locked at 0 deg (translation-only chest)
                new MmdJoint { Name = "Chest_L", RigidBodyIndexA = 0, RigidBodyIndexB = 1, PositionLimitMax = new Vector3(0f, 0.15f, 0f), RotationLimitMin = Vector3.Zero, RotationLimitMax = Vector3.Zero },
                // Ear base locked at 0 deg, ear tip limited to +-15 deg (~0.2618 rad)
                new MmdJoint { Name = "Ear_L01", RigidBodyIndexA = 0, RigidBodyIndexB = 2, RotationLimitMin = Vector3.Zero, RotationLimitMax = Vector3.Zero },
                new MmdJoint { Name = "Ear_L02", RigidBodyIndexA = 2, RigidBodyIndexB = 3, RotationLimitMin = new Vector3(0f, -0.17f, -0.2618f), RotationLimitMax = new Vector3(0.2618f, 0.17f, 0.2618f) },
                // Hair limited to +-10 deg (~0.1745 rad)
                new MmdJoint { Name = "HairA1", RigidBodyIndexA = 0, RigidBodyIndexB = 4, RotationLimitMin = new Vector3(-0.1745f, -0.1745f, -0.1745f), RotationLimitMax = new Vector3(0.1745f, 0.1745f, 0.1745f) }
            ]
        };

        var rig = MmdSecondaryMotionMapper.BuildSecondaryMotionRig(doc);

        // Locked single-bone Chest_L must be skipped so it never collapses into rotational liquid.
        Assert.DoesNotContain(rig.Chains, c => c.Name == "Chest_L");
        Assert.Equal(2, rig.Chains.Count);

        var earChain = Assert.Single(rig.Chains, c => c.Name == "Ear_L01");
        Assert.Equal(SecondaryMotionCategorizer.CategoryEarsAndTail, earChain.EffectiveCategory);
        Assert.Equal(2, earChain.Joints.Count);
        Assert.Equal(0f, earChain.Joints[0].MaxAngleRadians!.Value, precision: 4);
        Assert.Equal(0.2618f, earChain.Joints[1].MaxAngleRadians!.Value, precision: 3);
        // Upright ear tip has minimal downward gravity and strong restoring stiffness
        Assert.True(earChain.Joints[1].GravityPower < 0.10f);
        Assert.True(earChain.Joints[1].Stiffness > earChain.Joints[1].GravityPower * 10f);
        // Per-joint collider masks are preserved separately (Ear_L01 collides grp 0, Ear_L02 collides none)
        Assert.Single(earChain.Joints[0].ColliderGroupIds!);
        Assert.Empty(earChain.Joints[1].ColliderGroupIds!);

        var hairChain = Assert.Single(rig.Chains, c => c.Name == "HairA1");
        Assert.Equal(SecondaryMotionCategorizer.CategoryHair, hairChain.EffectiveCategory);
        Assert.Equal(0.1745f, hairChain.Joints[0].MaxAngleRadians!.Value, precision: 3);
        Assert.True(hairChain.Joints[0].Stiffness > hairChain.Joints[0].GravityPower);
    }

    [Fact]
    public void ParsePmx_ExtractsMaterialAlphaHidingMorphsAndGroupMorphs()
    {
        var enc = Encoding.UTF8;
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);

        void WriteStr(string s)
        {
            var bytes = enc.GetBytes(s);
            bw.Write(bytes.Length);
            bw.Write(bytes);
        }

        bw.Write(Encoding.ASCII.GetBytes("PMX "));
        bw.Write(2.0f);
        bw.Write((byte)8);
        bw.Write((byte)1); // UTF-8
        bw.Write((byte)0);
        bw.Write((byte)2);
        bw.Write((byte)1);
        bw.Write((byte)1);
        bw.Write((byte)1);
        bw.Write((byte)1);
        bw.Write((byte)1);

        WriteStr("MorphMatTest"); WriteStr("MorphMatTest"); WriteStr(""); WriteStr("");
        bw.Write(0); // vertices
        bw.Write(0); // indices
        bw.Write(0); // textures

        // 2 materials: 0 = Hat, 1 = Coat
        bw.Write(2);
        for (var m = 0; m < 2; m++)
        {
            WriteStr(m == 0 ? "Hat" : "Coat");
            WriteStr(m == 0 ? "Hat" : "Coat");
            bw.Write(1f); bw.Write(1f); bw.Write(1f); bw.Write(1f);
            bw.Write(0f); bw.Write(0f); bw.Write(0f); bw.Write(1f);
            bw.Write(0f); bw.Write(0f); bw.Write(0f);
            bw.Write((byte)0);
            bw.Write(0f); bw.Write(0f); bw.Write(0f); bw.Write(1f); bw.Write(1f);
            bw.Write((sbyte)-1); bw.Write((sbyte)-1); bw.Write((byte)0); bw.Write((byte)1); bw.Write((byte)0);
            WriteStr("");
            bw.Write(0);
        }

        bw.Write(0); // bones

        // 3 morphs:
        // 0: Material morph "Hat Off" (Multiply mat 0 alpha by 0)
        // 1: Material morph "Coat Off" (Add -1 to mat 1 alpha)
        // 2: Group morph "Casual" combining morph 0 + morph 1
        bw.Write(3);

        // Morph 0 (type 8)
        WriteStr("Hat Off"); WriteStr("Hat Off"); bw.Write((byte)4); bw.Write((byte)8); bw.Write(1);
        bw.Write((sbyte)0); bw.Write((byte)0); // mat 0, Multiply
        bw.Write(1f); bw.Write(1f); bw.Write(1f); bw.Write(0f); // diffuse RGBA (A=0)
        bw.Write(new byte[96]);

        // Morph 1 (type 8)
        WriteStr("Coat Off"); WriteStr("Coat Off"); bw.Write((byte)4); bw.Write((byte)8); bw.Write(1);
        bw.Write((sbyte)1); bw.Write((byte)1); // mat 1, Add
        bw.Write(0f); bw.Write(0f); bw.Write(0f); bw.Write(-1f); // diffuse RGBA (A=-1)
        bw.Write(new byte[96]);

        // Morph 2 (type 0 Group)
        WriteStr("Casual"); WriteStr("Casual"); bw.Write((byte)4); bw.Write((byte)0); bw.Write(2);
        bw.Write((sbyte)0); bw.Write(1f);
        bw.Write((sbyte)1); bw.Write(1f);

        bw.Write(0); // display frames
        bw.Write(0); // rigid bodies
        bw.Write(0); // joints

        ms.Position = 0;
        var doc = MmdBinaryParser.Parse(ms, "morph_mat.pmx");

        Assert.Equal(3, doc.MaterialVisibilityMorphs.Count);
        Assert.Equal([0], doc.MaterialVisibilityMorphs[0].HiddenMaterialIndices);
        Assert.Equal([1], doc.MaterialVisibilityMorphs[1].HiddenMaterialIndices);
        Assert.Equal([0, 1], doc.MaterialVisibilityMorphs[2].HiddenMaterialIndices);
    }

    private static byte[] BuildSyntheticPmxWithInheritance()
    {
        var enc = Encoding.UTF8;
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);

        void WriteStr(string s)
        {
            var bytes = enc.GetBytes(s);
            bw.Write(bytes.Length);
            bw.Write(bytes);
        }

        bw.Write(Encoding.ASCII.GetBytes("PMX "));
        bw.Write(2.0f);
        bw.Write((byte)8);
        bw.Write((byte)1); // UTF-8
        bw.Write((byte)0);
        bw.Write((byte)2);
        bw.Write((byte)1);
        bw.Write((byte)1);
        bw.Write((byte)1);
        bw.Write((byte)1);
        bw.Write((byte)1);

        WriteStr("DBoneModel"); WriteStr("DBoneModel"); WriteStr(""); WriteStr("");
        bw.Write(0); // vertices
        bw.Write(0); // indices
        bw.Write(0); // textures
        bw.Write(0); // materials

        // 3 bones: 左足, 左足D (rot+trans inherit from 0, w=1.0), 左肩C (rot inherit from 1, w=-0.5)
        bw.Write(3);
        // Bone 0: 左足
        WriteStr("左足"); WriteStr("leg_L");
        WriteVec3(bw, 1f, 8f, 0f);
        bw.Write((sbyte)-1);
        bw.Write(0);
        bw.Write((ushort)0);
        WriteVec3(bw, 0f, -1f, 0f);

        // Bone 1: 左足D (flags 0x0100 | 0x0200 = 0x0300)
        WriteStr("左足D"); WriteStr("leg_D_L");
        WriteVec3(bw, 1f, 8f, 0f);
        bw.Write((sbyte)-1);
        bw.Write(0);
        bw.Write((ushort)0x0300);
        WriteVec3(bw, 0f, -1f, 0f);
        bw.Write((sbyte)0);
        bw.Write(1.0f);

        // Bone 2: 左肩C (flags 0x0100)
        WriteStr("左肩C"); WriteStr("shoulder_C_L");
        WriteVec3(bw, 1f, 12f, 0f);
        bw.Write((sbyte)0);
        bw.Write(0);
        bw.Write((ushort)0x0100);
        WriteVec3(bw, 0f, -1f, 0f);
        bw.Write((sbyte)1);
        bw.Write(-0.5f);

        bw.Write(0); // morphs
        bw.Write(0); // display frames
        bw.Write(0); // rigid bodies
        bw.Write(0); // joints

        return ms.ToArray();
    }

    internal static byte[] BuildSyntheticPmx(bool utf8)
    {
        var enc = utf8 ? Encoding.UTF8 : Encoding.Unicode;
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);

        void WriteStr(string s)
        {
            var bytes = enc.GetBytes(s);
            bw.Write(bytes.Length);
            bw.Write(bytes);
        }

        // Header
        bw.Write(Encoding.ASCII.GetBytes("PMX "));
        bw.Write(2.0f);
        bw.Write((byte)8);
        bw.Write((byte)(utf8 ? 1 : 0)); // encoding
        bw.Write((byte)0);              // extra vec4s
        bw.Write((byte)2);              // vertIdxSize (ushort)
        bw.Write((byte)1);              // texIdxSize (sbyte)
        bw.Write((byte)1);              // matIdxSize (sbyte)
        bw.Write((byte)1);              // boneIdxSize (sbyte)
        bw.Write((byte)1);              // morphIdxSize (sbyte)
        bw.Write((byte)1);              // rbIdxSize (sbyte)

        WriteStr("テストモデル");
        WriteStr("Test Model");
        WriteStr("Comment");
        WriteStr("CommentEn");

        // 4 vertices covering BDEF1, BDEF2, BDEF4, SDEF
        bw.Write(4);
        // V0: BDEF2
        WriteVec3(bw, 0f, 10f, 0f); WriteVec3(bw, 0f, 0f, -1f); bw.Write(0f); bw.Write(0f);
        bw.Write((byte)1); bw.Write((sbyte)0); bw.Write((sbyte)1); bw.Write(0.75f); bw.Write(1.0f);
        // V1: BDEF1
        WriteVec3(bw, 1f, 10f, 0f); WriteVec3(bw, 0f, 0f, -1f); bw.Write(1f); bw.Write(0f);
        bw.Write((byte)0); bw.Write((sbyte)1); bw.Write(1.0f);
        // V2: BDEF4
        WriteVec3(bw, 0f, 11f, 0f); WriteVec3(bw, 0f, 0f, -1f); bw.Write(0f); bw.Write(1f);
        bw.Write((byte)2); bw.Write((sbyte)0); bw.Write((sbyte)1); bw.Write((sbyte)2); bw.Write((sbyte)3);
        bw.Write(0.4f); bw.Write(0.3f); bw.Write(0.2f); bw.Write(0.1f); bw.Write(1.0f);
        // V3: SDEF
        WriteVec3(bw, 1f, 11f, 0f); WriteVec3(bw, 0f, 0f, -1f); bw.Write(1f); bw.Write(1f);
        bw.Write((byte)3); bw.Write((sbyte)2); bw.Write((sbyte)3); bw.Write(0.5f);
        WriteVec3(bw, 0f, 0f, 0f); WriteVec3(bw, 0f, 0f, 0f); WriteVec3(bw, 0f, 0f, 0f);
        bw.Write(1.0f);

        // 6 indices (2 triangles)
        bw.Write(6);
        bw.Write((ushort)0); bw.Write((ushort)1); bw.Write((ushort)2);
        bw.Write((ushort)1); bw.Write((ushort)3); bw.Write((ushort)2);

        // 2 textures
        bw.Write(2);
        WriteStr(@"tex\face.png");
        WriteStr("tex/hair.png");

        // 2 materials (3 indices each)
        bw.Write(2);
        for (var m = 0; m < 2; m++)
        {
            WriteStr(m == 0 ? "Face" : "Hair");
            WriteStr(m == 0 ? "Face" : "Hair");
            bw.Write(1f); bw.Write(1f); bw.Write(1f); bw.Write(1f); // diffuse
            bw.Write(0.2f); bw.Write(0.2f); bw.Write(0.2f);         // spec
            bw.Write(8f);                                           // specPower
            bw.Write(0.3f); bw.Write(0.3f); bw.Write(0.3f);         // ambient
            bw.Write((byte)0x11);                                   // doubleSided + edge
            bw.Write(0.1f); bw.Write(0.1f); bw.Write(0.1f); bw.Write(1f);
            bw.Write(1.0f);
            bw.Write((sbyte)m);                                     // diffuseTex
            bw.Write((sbyte)-1);                                    // sphereTex
            bw.Write((byte)0);                                      // sphereMode
            bw.Write((byte)1);                                      // shared toon
            bw.Write((byte)0);                                      // toon index
            WriteStr("");                                           // memo
            bw.Write(3);                                            // surface index count
        }

        // 4 bones: 0=センター, 1=頭, 2=髪1 (child of 1), 3=髪2 (child of 2)
        bw.Write(4);
        void WriteBone(string name, string nameEn, Vector3 pos, sbyte parent)
        {
            WriteStr(name);
            WriteStr(nameEn);
            WriteVec3(bw, pos.X, pos.Y, pos.Z);
            bw.Write(parent);
            bw.Write(0);        // layer
            bw.Write((ushort)0); // flags (tail offset)
            WriteVec3(bw, 0f, -1f, 0f);
        }

        WriteBone("センター", "center", new Vector3(0f, 10f, 0f), -1);
        WriteBone("頭", "head", new Vector3(0f, 18f, 0f), 0);
        WriteBone("髪1", "hair_1", new Vector3(1f, 17f, 0f), 1);
        WriteBone("髪2", "hair_2", new Vector3(1f, 15f, 0f), 2);

        // 2 morphs: 0 = vertex morph "あ", 1 = group morph "SmileOpen" (0.5 * morph 0)
        bw.Write(2);
        WriteStr("あ"); WriteStr("a"); bw.Write((byte)3); bw.Write((byte)1); bw.Write(1);
        bw.Write((ushort)0); WriteVec3(bw, 0f, 0.5f, 0f);

        WriteStr("SmileOpen"); WriteStr("SmileOpen"); bw.Write((byte)3); bw.Write((byte)0); bw.Write(1);
        bw.Write((sbyte)0); bw.Write(0.5f);

        // Display frames: 0
        bw.Write(0);

        // Rigid bodies: 0 = head sphere collider (group 0), 1 = hair1 dynamic, 2 = hair2 dynamic
        bw.Write(3);
        void WriteRb(string name, sbyte boneIdx, byte group, ushort colMask, byte shape, Vector3 size, Vector3 pos, byte mode)
        {
            WriteStr(name);
            WriteStr(name);
            bw.Write(boneIdx);
            bw.Write(group);
            bw.Write(colMask);
            bw.Write(shape);
            WriteVec3(bw, size.X, size.Y, size.Z);
            WriteVec3(bw, pos.X, pos.Y, pos.Z);
            WriteVec3(bw, 0f, 0f, 0f); // rot
            bw.Write(1.0f);            // mass
            bw.Write(0.4f);            // linDamp
            bw.Write(0.4f);            // angDamp
            bw.Write(0.0f);            // restit
            bw.Write(0.5f);            // friction
            bw.Write(mode);
        }

        WriteRb("HeadCol", 1, 0, 0xFFFF, 0, new Vector3(1.2f, 0f, 0f), new Vector3(0f, 18.5f, 0f), 0);
        WriteRb("Hair1Dyn", 2, 1, 0x0001, 0, new Vector3(0.3f, 0f, 0f), new Vector3(1f, 17f, 0f), 1);
        WriteRb("Hair2Dyn", 3, 1, 0x0001, 0, new Vector3(0.3f, 0f, 0f), new Vector3(1f, 15f, 0f), 1);

        // Joints: 1 joint connecting Hair1Dyn -> Hair2Dyn
        bw.Write(1);
        WriteStr("HairJoint"); WriteStr("HairJoint");
        bw.Write((byte)0);
        bw.Write((sbyte)1); bw.Write((sbyte)2);
        WriteVec3(bw, 1f, 16f, 0f);
        WriteVec3(bw, 0f, 0f, 0f);
        WriteVec3(bw, 0f, 0f, 0f); WriteVec3(bw, 0f, 0f, 0f);
        WriteVec3(bw, -0.5f, -0.5f, -0.5f); WriteVec3(bw, 0.5f, 0.5f, 0.5f);
        WriteVec3(bw, 0f, 0f, 0f); WriteVec3(bw, 10f, 10f, 10f);

        return ms.ToArray();
    }

    private static byte[] BuildSyntheticPmd()
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);

        void WriteFixed(byte[] raw, int len)
        {
            var buf = new byte[len];
            Array.Copy(raw, buf, Math.Min(raw.Length, len));
            bw.Write(buf);
        }

        bw.Write(Encoding.ASCII.GetBytes("Pmd"));
        bw.Write(1.0f);
        WriteFixed(Encoding.ASCII.GetBytes("PMDModel"), 20);
        WriteFixed(Encoding.ASCII.GetBytes("Test PMD"), 256);

        // 3 vertices
        bw.Write((uint)3);
        for (var i = 0; i < 3; i++)
        {
            WriteVec3(bw, i, 10f, 0f);
            WriteVec3(bw, 0f, 0f, -1f);
            bw.Write(0f); bw.Write(0f);
            bw.Write((ushort)0); bw.Write((ushort)1);
            bw.Write((byte)100); bw.Write((byte)0);
        }

        // 3 indices
        bw.Write((uint)3);
        bw.Write((ushort)0); bw.Write((ushort)1); bw.Write((ushort)2);

        // 1 material with combined diffuse*spa texture
        bw.Write((uint)1);
        bw.Write(1f); bw.Write(1f); bw.Write(1f); bw.Write(1f);
        bw.Write(5f);
        bw.Write(0.2f); bw.Write(0.2f); bw.Write(0.2f);
        bw.Write(0.3f); bw.Write(0.3f); bw.Write(0.3f);
        bw.Write((byte)0); bw.Write((byte)1);
        bw.Write((uint)3);
        WriteFixed(Encoding.ASCII.GetBytes(@"tex\body.bmp*s.spa"), 20);

        // 3 bones in exact Shift-JIS bytes:
        // センター = 83 5A 83 93 83 5E 81 5B
        // 上半身 = 8F E3 94 BC 90 67
        // 頭 = 93 AA
        bw.Write((ushort)3);
        byte[][] boneNames =
        [
            [0x83, 0x5A, 0x83, 0x93, 0x83, 0x5E, 0x81, 0x5B],
            [0x8F, 0xE3, 0x94, 0xBC, 0x90, 0x67],
            [0x93, 0xAA]
        ];
        short[] parents = [-1, 0, 1];
        for (var i = 0; i < 3; i++)
        {
            WriteFixed(boneNames[i], 20);
            bw.Write(parents[i]);
            bw.Write((short)0);
            bw.Write((byte)0);
            bw.Write((short)0);
            WriteVec3(bw, 0f, 10f + (i * 4f), 0f);
        }

        // IK count = 0
        bw.Write((ushort)0);

        // 2 skins: 0 = base (maps slot 0 -> vertex 2), 1 = "あ" (Shift-JIS 0x82 0xA0) moving slot 0
        bw.Write((ushort)2);
        WriteFixed(Encoding.ASCII.GetBytes("base"), 20);
        bw.Write((uint)1);
        bw.Write((byte)0);
        bw.Write((uint)2); WriteVec3(bw, 2f, 10f, 0f);

        WriteFixed([0x82, 0xA0], 20); // "あ"
        bw.Write((uint)1);
        bw.Write((byte)3);
        bw.Write((uint)0); WriteVec3(bw, 0f, -0.3f, 0f);

        return ms.ToArray();
    }

    private static void WriteVec3(BinaryWriter bw, float x, float y, float z)
    {
        bw.Write(x);
        bw.Write(y);
        bw.Write(z);
    }
}
