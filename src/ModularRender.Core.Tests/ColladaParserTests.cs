using System;
using System.IO;
using System.Linq;
using System.Numerics;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.Rigging;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class ColladaParserTests
{
    private const string SampleZUpSkinnedColladaXml = """
        <?xml version="1.0" encoding="utf-8"?>
        <COLLADA xmlns="http://www.collada.org/2005/11/COLLADASchema" version="1.4.1">
          <asset>
            <contributor><authoring_tool>UnitTest</authoring_tool></contributor>
            <unit name="meter" meter="1"/>
            <up_axis>Z_UP</up_axis>
          </asset>
          <library_images>
            <image id="BodyTex"><init_from>body_col.png</init_from></image>
            <image id="BodyNrm"><init_from>body_nrm.png</init_from></image>
          </library_images>
          <library_effects>
            <effect id="BodyMat-effect">
              <profile_COMMON>
                <newparam sid="BodyTex-surface"><surface type="2D"><init_from>BodyTex</init_from></surface></newparam>
                <newparam sid="BodyTex-sampler"><sampler2D><source>BodyTex-surface</source></sampler2D></newparam>
                <newparam sid="BodyNrm-surface"><surface type="2D"><init_from>BodyNrm</init_from></surface></newparam>
                <newparam sid="BodyNrm-sampler"><sampler2D><source>BodyNrm-surface</source></sampler2D></newparam>
                <technique sid="common">
                  <phong>
                    <diffuse><texture texture="BodyTex-sampler" texcoord="UVMap"/></diffuse>
                    <shininess><float>50</float></shininess>
                  </phong>
                  <extra><technique profile="FCOLLADA"><bump><texture texture="BodyNrm-sampler" texcoord="UVMap"/></bump></technique></extra>
                </technique>
              </profile_COMMON>
            </effect>
          </library_effects>
          <library_materials>
            <material id="BodyMat-material" name="BodyMat">
              <instance_effect url="#BodyMat-effect"/>
            </material>
          </library_materials>
          <library_geometries>
            <geometry id="QuadMesh" name="QuadMesh">
              <mesh>
                <source id="QuadMesh-pos">
                  <float_array id="QuadMesh-pos-arr" count="12">0 -1 0  1 -1 0  1 -1 2  0 -1 2</float_array>
                  <technique_common><accessor source="#QuadMesh-pos-arr" count="4" stride="3"/></technique_common>
                </source>
                <source id="QuadMesh-nrm">
                  <float_array id="QuadMesh-nrm-arr" count="3">0 -1 0</float_array>
                  <technique_common><accessor source="#QuadMesh-nrm-arr" count="1" stride="3"/></technique_common>
                </source>
                <source id="QuadMesh-uv">
                  <float_array id="QuadMesh-uv-arr" count="8">0 0  1 0  1 1  0 1</float_array>
                  <technique_common><accessor source="#QuadMesh-uv-arr" count="4" stride="2"/></technique_common>
                </source>
                <vertices id="QuadMesh-verts">
                  <input semantic="POSITION" source="#QuadMesh-pos"/>
                </vertices>
                <polylist material="BodyMat-material" count="1">
                  <input semantic="VERTEX" source="#QuadMesh-verts" offset="0"/>
                  <input semantic="NORMAL" source="#QuadMesh-nrm" offset="1"/>
                  <input semantic="TEXCOORD" source="#QuadMesh-uv" offset="2"/>
                  <vcount>4</vcount>
                  <p>0 0 0  1 0 1  2 0 2  3 0 3</p>
                </polylist>
              </mesh>
            </geometry>
            <geometry id="QuadMesh_morph_smile" name="smile">
              <mesh>
                <source id="Smile-pos">
                  <float_array id="Smile-pos-arr" count="12">0 -1 0  1 -1 0  1 -1 2.25  0 -1 2.25</float_array>
                  <technique_common><accessor source="#Smile-pos-arr" count="4" stride="3"/></technique_common>
                </source>
                <vertices id="Smile-verts"><input semantic="POSITION" source="#Smile-pos"/></vertices>
              </mesh>
            </geometry>
          </library_geometries>
          <library_controllers>
            <controller id="QuadMesh-skin">
              <skin source="#QuadMesh">
                <bind_shape_matrix>1 0 0 0  0 1 0 0  0 0 1 0  0 0 0 1</bind_shape_matrix>
                <source id="Skin-joints">
                  <Name_array id="Skin-joints-arr" count="2">JD_hip JU_spA</Name_array>
                </source>
                <source id="Skin-ibms">
                  <float_array id="Skin-ibms-arr" count="32">
                    1 0 0 0  0 1 0 0  0 0 1 -0.9  0 0 0 1
                    1 0 0 0  0 1 0 0  0 0 1 -1.1  0 0 0 1
                  </float_array>
                </source>
                <source id="Skin-weights">
                  <float_array id="Skin-weights-arr" count="2">0.75 0.25</float_array>
                </source>
                <joints>
                  <input semantic="JOINT" source="#Skin-joints"/>
                  <input semantic="INV_BIND_MATRIX" source="#Skin-ibms"/>
                </joints>
                <vertex_weights count="4">
                  <input semantic="JOINT" source="#Skin-joints" offset="0"/>
                  <input semantic="WEIGHT" source="#Skin-weights" offset="1"/>
                  <vcount>2 1 1 1</vcount>
                  <v>0 0 1 1  0 0  1 0  1 0</v>
                </vertex_weights>
              </skin>
            </controller>
            <controller id="QuadMesh-morph">
              <morph source="#QuadMesh" method="NORMALIZED">
                <source id="Morph-targets">
                  <IDREF_array id="Morph-targets-arr" count="1">QuadMesh_morph_smile</IDREF_array>
                </source>
                <targets><input semantic="MORPH_TARGET" source="#Morph-targets"/></targets>
              </morph>
            </controller>
          </library_controllers>
          <library_visual_scenes>
            <visual_scene id="Scene">
              <node id="Armature" type="NODE">
                <node id="Arm_JD_hip" name="JD_hip" sid="JD_hip" type="JOINT">
                  <matrix>1 0 0 0  0 1 0 0  0 0 1 0.9  0 0 0 1</matrix>
                  <node id="Arm_JU_spA" name="JU_spA" sid="JU_spA" type="JOINT">
                    <matrix>1 0 0 0  0 1 0 0  0 0 1 0.2  0 0 0 1</matrix>
                  </node>
                </node>
              </node>
              <node id="BodyNode" name="BodyNode" type="NODE">
                <instance_controller url="#QuadMesh-skin">
                  <bind_material>
                    <technique_common>
                      <instance_material symbol="BodyMat-material" target="#BodyMat-material"/>
                    </technique_common>
                  </bind_material>
                </instance_controller>
              </node>
            </visual_scene>
          </library_visual_scenes>
          <scene><instance_visual_scene url="#Scene"/></scene>
        </COLLADA>
        """;

    [Fact]
    public void ColladaParser_ParsesZUpSkinnedQuadMeshMorphsAndTextures()
    {
        var doc = ColladaParser.ParseXml(SampleZUpSkinnedColladaXml, "sample_char.dae");

        Assert.Equal("sample_char", doc.Name);
        Assert.Equal(ColladaUpAxis.ZUp, doc.UpAxis);
        Assert.Equal(2, doc.Joints.Count);
        Assert.Equal("JD_hip", doc.Joints[0].Name);
        Assert.Equal(-1, doc.Joints[0].ParentIndex);
        Assert.Equal(0, doc.Joints[1].ParentIndex);

        // Z_UP translation (0, 0, 0.9) converts to Godot Y_UP (0, 0.9, 0)
        Assert.Equal(0.9f, doc.Joints[0].WorldTransform.Translation.Y, precision: 4);
        Assert.Equal(1.1f, doc.Joints[1].WorldTransform.Translation.Y, precision: 4);

        var mesh = Assert.Single(doc.Meshes);
        Assert.True(mesh.IsSkinned);
        Assert.Equal(4, mesh.Vertices.Length);

        // Polylist quad (4 corners) triangulates cleanly into 2 triangles (6 indices)
        var surf = Assert.Single(mesh.Surfaces);
        Assert.Equal(6, surf.Indices.Length);
        Assert.Equal("BodyMat-material", surf.MaterialId);

        // Z_UP (0, -1, 2) -> Godot Y_UP (0, 2, +1) (facing +Z, standing +Y)
        Assert.Equal(new Vector3(0f, 2f, 1f), mesh.Vertices[3].Position);
        // COLLADA UV (0, 0) flips V to (0, 1) for Godot top-left origin
        Assert.Equal(new Vector2(0f, 1f), mesh.Vertices[0].Uv);
        Assert.Equal(new Vector2(1f, 0f), mesh.Vertices[2].Uv);

        // Skin weights normalized
        Assert.Equal(0.75f, mesh.Vertices[0].Weight0, precision: 4);
        Assert.Equal(0.25f, mesh.Vertices[0].Weight1, precision: 4);

        // Morph controller attached via shared base geometry ID (#QuadMesh)
        var morph = Assert.Single(mesh.MorphTargets);
        Assert.Equal("smile", morph.Name);
        Assert.Equal(2, morph.Deltas.Count);
        Assert.All(morph.Deltas, d => Assert.Equal(0.25f, d.PositionDelta.Y, precision: 4));

        // Material textures resolved (diffuse + normal map)
        Assert.True(doc.Materials.TryGetValue("BodyMat-material", out var mat));
        Assert.Equal("body_col.png", mat!.DiffuseTexturePath);
        Assert.Equal("body_nrm.png", mat.NormalTexturePath);
    }

    [Fact]
    public void HumanoidBoneMap_AutoMapsMonolithSoftXenobladeBones()
    {
        string[] bones =
        [
            "pc000201_Bone", "JD_hip", "JU_spA", "JU_spB", "JU_neck", "JU_head",
            "JU_shol_L", "JU_arm_L", "JU_elb_L", "JU_hand_L",
            "JU_shol_R", "JU_arm_R", "JU_elb_R", "JU_hand_R",
            "JD_tg_L", "JD_leg_L", "JD_foot_L", "JD_toe_L",
            "JD_tg_R", "JD_leg_R", "JD_foot_R", "JD_toe_R",
            "JU_thmbA_L", "JU_indeA_L", "JU_middA_L", "JU_ringA_L", "JU_littA_L"
        ];

        var mapping = HumanoidBoneMap.BuildMapping("NiaTest", "nia.dae", "COLLADA 1.4.1", bones);
        Assert.True(mapping.IsValidHumanoid);
        Assert.Empty(mapping.UnmappedRequiredBones);
        Assert.Equal("JD_hip", mapping.MappedBones[HumanoidBone.Hips]);
        Assert.Equal("JD_tg_L", mapping.MappedBones[HumanoidBone.LeftUpperLeg]);
        Assert.Equal("JU_elb_R", mapping.MappedBones[HumanoidBone.RightLowerArm]);
        Assert.Equal("JU_indeA_L", mapping.MappedBones[HumanoidBone.LeftIndexProximal]);
    }

    [Fact]
    public void AssetDirectoryScannerAndProjectPackager_SupportDaeAndSiblingTextures()
    {
        Assert.True(AssetDirectoryScanner.TryClassifyExtension(".dae", out var kind));
        Assert.Equal(ScannedAssetKind.Scene3DModel, kind);

        var tempDir = Path.Combine(Path.GetTempPath(), $"mr_dae_pkg_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var daePath = Path.Combine(tempDir, "hero.dae");
            File.WriteAllText(daePath, SampleZUpSkinnedColladaXml);
            File.WriteAllBytes(Path.Combine(tempDir, "body_col.png"), [0x89, 0x50, 0x4E, 0x47]);
            File.WriteAllBytes(Path.Combine(tempDir, "body_nrm.png"), [0x89, 0x50, 0x4E, 0x47]);

            var refs = ColladaParser.ExtractReferencedTexturePaths(daePath);
            Assert.Contains("body_col.png", refs);
            Assert.Contains("body_nrm.png", refs);

            var project = new SceneProject("proj_dae", "DAE Bundle Test");
            project.AddCharacterTrack(new CharacterTrack
            {
                TrackId = "char_1",
                DisplayName = "Hero",
                GraphId = "graph_1",
                CharacterAssetPath = daePath,
                PackId = null
            });

            var outArchive = Path.Combine(tempDir, "dae_scene.mrender");
            var saved = ProjectPackager.SaveToArchive(project, outArchive, new AnimationLibrary(), new MultiPackAssetResolver());
            Assert.Contains(saved.PackageManifest.EmbeddedAssets, a => a.ArchiveEntryPath.EndsWith("hero.dae", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(saved.PackageManifest.EmbeddedAssets, a => a.ArchiveEntryPath.EndsWith("body_col.png", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(saved.PackageManifest.EmbeddedAssets, a => a.ArchiveEntryPath.EndsWith("body_nrm.png", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch (Exception) { }
        }
    }

    [Fact]
    public void LocalNiaCharacter_ParsesCleanlyWhenPresentOnDisk()
    {
        var niaPath = TryFindLocalAsset("assets/local/Nia/nia_swimsuit.dae");
        if (niaPath is null)
            return; // Optional local-only validation (assets/local is gitignored)

        var doc = ColladaParser.ParseFile(niaPath);
        Assert.Equal(ColladaUpAxis.ZUp, doc.UpAxis);
        Assert.Equal(119, doc.Joints.Count);
        Assert.Equal(15, doc.Meshes.Count);
        Assert.All(doc.Meshes, m => Assert.True(m.IsSkinned));
        Assert.Equal(45, doc.TotalMorphTargetCount);

        var hip = doc.Joints.First(j => j.Name == "JD_hip");
        Assert.InRange(hip.WorldTransform.Translation.Y, 0.85f, 0.98f);

        var mapping = HumanoidBoneMap.BuildMapping(
            doc.Name,
            niaPath,
            "COLLADA 1.4.1",
            doc.Joints.Select(j => j.Name).ToArray());
        Assert.True(mapping.IsValidHumanoid);
        Assert.Empty(mapping.UnmappedRequiredBones);
    }

    private static string? TryFindLocalAsset(string relativePath)
    {
        var dir = AppContext.BaseDirectory;
        for (var i = 0; i < 8; i++)
        {
            var candidate = Path.Combine(dir, relativePath);
            if (File.Exists(candidate))
                return candidate;

            var parent = Directory.GetParent(dir);
            if (parent is null)
                break;
            dir = parent.FullName;
        }

        return null;
    }
}
