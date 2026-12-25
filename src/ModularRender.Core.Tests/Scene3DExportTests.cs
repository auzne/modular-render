using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using ModularRender.Core.Export;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class Scene3DExportTests
{
    private static readonly byte[] TinyPngBytes =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
        0x89, 0x00, 0x00, 0x00, 0x0A, 0x49, 0x44, 0x41,
        0x54, 0x78, 0x9C, 0x63, 0x00, 0x01, 0x00, 0x00,
        0x05, 0x00, 0x01, 0x0D, 0x0A, 0x2D, 0xB4, 0x00,
        0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE,
        0x42, 0x60, 0x82
    ];

    private static SceneExportDocument BuildSampleDocument()
    {
        var restHips = new ExportTransformSample(new Vector3(0f, 1f, 0f), Quaternion.Identity, Vector3.One);
        var restSpine = new ExportTransformSample(new Vector3(0f, 0.4f, 0f), Quaternion.Identity, Vector3.One);
        var bindHips = restHips.ToRowMajorMatrix();
        var bindSpine = restSpine.ToRowMajorMatrix() * bindHips;
        Matrix4x4.Invert(bindHips, out var invHips);
        Matrix4x4.Invert(bindSpine, out var invSpine);

        var frame0Bones = new[]
        {
            restHips,
            restSpine
        };
        var frame1Bones = new[]
        {
            new ExportTransformSample(new Vector3(0f, 1.02f, 0.1f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.2f), Vector3.One),
            new ExportTransformSample(new Vector3(0f, 0.4f, 0f), Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.15f), new Vector3(1.02f, 0.98f, 1.0f))
        };

        var charMesh = new ExportMeshAsset
        {
            Name = "HeroBody",
            Positions =
            [
                new Vector3(-0.2f, 0f, 0f),
                new Vector3(0.2f, 0f, 0f),
                new Vector3(0f, 1.5f, 0f)
            ],
            Normals =
            [
                Vector3.UnitZ,
                Vector3.UnitZ,
                Vector3.UnitZ
            ],
            Uvs =
            [
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(0.5f, 0f)
            ],
            SubMeshes = [new ExportSubMesh(0, [0, 1, 2])],
            SkinBinding = new ExportSkinBinding(
                BoneIndices4: [0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0],
                BoneWeights4: [1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0.7f, 0.3f, 0f, 0f]),
            BlendShapes =
            [
                new ExportBlendShapeTarget
                {
                    Name = "Smile",
                    DeltaPositions = [Vector3.Zero, Vector3.Zero, new Vector3(0f, 0.05f, 0.02f)],
                    FrameWeights = [0.0f, 0.85f]
                }
            ]
        };

        var propMesh = new ExportMeshAsset
        {
            Name = "ChairSeat",
            Positions =
            [
                new Vector3(-0.3f, 0.45f, -0.3f),
                new Vector3(0.3f, 0.45f, -0.3f),
                new Vector3(0.3f, 0.45f, 0.3f)
            ],
            Normals = [Vector3.UnitY, Vector3.UnitY, Vector3.UnitY],
            Uvs = [Vector2.Zero, Vector2.UnitX, Vector2.One],
            SubMeshes = [new ExportSubMesh(1, [0, 1, 2])]
        };

        return new SceneExportDocument
        {
            SceneName = "Test Studio Scene",
            FramesPerSecond = 30,
            StartTimeSeconds = 0f,
            EndTimeSeconds = 1f / 30f,
            FrameTimes = [0f, 1f / 30f],
            Textures = [new ExportTextureAsset("tex_0", "HeroAlbedo", TinyPngBytes)],
            Materials =
            [
                new ExportMaterialAsset
                {
                    Id = "mat_0",
                    Name = "HeroMat",
                    BaseColor = new SceneColor(0.9f, 0.85f, 0.8f),
                    Roughness = 0.5f,
                    Metallic = 0.1f,
                    AlbedoTextureIndex = 0
                },
                new ExportMaterialAsset
                {
                    Id = "mat_1",
                    Name = "PropMat",
                    BaseColor = new SceneColor(0.3f, 0.4f, 0.5f),
                    Roughness = 0.7f
                }
            ],
            Characters =
            [
                new ExportCharacterAsset
                {
                    TrackId = "char_lead",
                    Name = "Lead Actor",
                    RootTransforms =
                    [
                        ExportTransformSample.Identity,
                        new ExportTransformSample(new Vector3(0f, 0f, 0.25f), Quaternion.Identity, Vector3.One)
                    ],
                    Skeleton = new ExportSkeletonAsset
                    {
                        Name = "GeneralSkeleton",
                        Bones =
                        [
                            new ExportBoneDefinition
                            {
                                Name = "Hips",
                                ParentIndex = -1,
                                RestLocalTransform = restHips,
                                BindSkeletonMatrix = bindHips,
                                InverseBindMatrix = invHips
                            },
                            new ExportBoneDefinition
                            {
                                Name = "Spine",
                                ParentIndex = 0,
                                RestLocalTransform = restSpine,
                                BindSkeletonMatrix = bindSpine,
                                InverseBindMatrix = invSpine
                            }
                        ],
                        FrameBonePoses = [frame0Bones, frame1Bones]
                    },
                    Meshes = [charMesh],
                    HiddenMeshParts = ["Hat"]
                }
            ],
            Objects =
            [
                new ExportObjectAsset
                {
                    Id = "prop_chair",
                    Name = "Studio Chair",
                    Kind = ExportObjectKind.Prop,
                    FrameTransforms =
                    [
                        new ExportTransformSample(new Vector3(1.5f, 0f, 0f), Quaternion.Identity, Vector3.One),
                        new ExportTransformSample(new Vector3(1.5f, 0f, 0f), Quaternion.Identity, Vector3.One)
                    ],
                    Meshes = [propMesh]
                }
            ],
            Camera = new ExportCameraTrack
            {
                Name = "MainCamera",
                Frames =
                [
                    new ExportCameraFrameSample(new Vector3(0f, 1.5f, 4f), Quaternion.Identity, 45f, 0.05f, 100f, true, 3.8f),
                    new ExportCameraFrameSample(new Vector3(0.2f, 1.5f, 3.9f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.05f), 42f, 0.05f, 100f, true, 3.6f)
                ]
            },
            Lights =
            [
                new ExportLightTrack
                {
                    Name = "KeyLight",
                    CastsShadows = true,
                    Frames =
                    [
                        new ExportLightFrameSample(Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitX, -0.7f), new SceneColor(1f, 0.96f, 0.9f), 1.4f),
                        new ExportLightFrameSample(Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.UnitX, -0.7f), new SceneColor(1f, 0.96f, 0.9f), 1.4f)
                    ]
                }
            ],
            Environment = new ExportEnvironmentMetadata
            {
                ActivePreset = LookbookPresetId.GoldenHourRim,
                ActiveTier = RenderTier.RealTimePbr,
                AmbientEnergy = 0.75f,
                Exposure = 1.1f
            },
            AudioTracks = [new ExportAudioTrackRef("aud_1", "Dialogue", "dialogue.wav", 0.5f, 0f, false)],
            CustomShaders =
            [
                new ExportCustomShaderRef(
                    "sh_1",
                    "Rim Glow",
                    CustomShaderTargetKind.Character,
                    "char_lead",
                    null,
                    CustomShaderPassMode.NextPassOverlay,
                    true,
                    "rim.gdshader",
                    new Dictionary<string, ShaderUniformValue>())
            ]
        };
    }

    [Fact]
    public void SettingsValidationAndPathInference_WorkAsExpected()
    {
        Assert.Equal(Scene3DExportFormat.Glb, Scene3DExportSettings.InferFormatFromPath("scene.glb"));
        Assert.Equal(Scene3DExportFormat.Gltf, Scene3DExportSettings.InferFormatFromPath("scene.gltf"));
        Assert.Equal(Scene3DExportFormat.Usda, Scene3DExportSettings.InferFormatFromPath("scene.usda"));
        Assert.Equal(Scene3DExportFormat.Usdz, Scene3DExportSettings.InferFormatFromPath("scene.usdz"));
        Assert.Equal(Scene3DExportFormat.Fbx, Scene3DExportSettings.InferFormatFromPath("scene.fbx"));

        var sidecar = Scene3DExportSettings.ResolveSidecarPath("/tmp/my_shot.glb");
        Assert.EndsWith("my_shot.mrscene.json", sidecar, StringComparison.Ordinal);

        var invalid = new Scene3DExportSettings
        {
            OutputPath = "",
            FramesPerSecond = 0,
            IncludeCharacters = false,
            IncludeProps = false,
            IncludeScenery = false,
            IncludeReferenceFloor = false,
            IncludeCamera = false,
            IncludeLights = false
        };
        var errors = invalid.Validate();
        Assert.True(errors.Count >= 3);
    }

    [Fact]
    public void CliExport3DArguments_ParsesAllFlagsAndRejectsMissingValues()
    {
        var parsed = CliExport3DArguments.Parse([
            "--headless",
            "--export-3d", "demo.mrender",
            "--out=/tmp/out.usdz",
            "--fps", "60",
            "--start", "0.5",
            "--end=2.5",
            "--preset", "unreal",
            "--backend", "blender",
            "--blender", "/usr/bin/blender",
            "--sidecar",
            "--include-floor",
            "--no-lights"
        ]);

        Assert.True(parsed.IsExport3DCommand);
        Assert.True(parsed.IsValid);
        Assert.NotNull(parsed.Request);
        Assert.Equal("demo.mrender", parsed.Request!.ProjectArchivePath);
        Assert.Equal(Scene3DExportFormat.Usdz, parsed.Request.Settings.Format);
        Assert.Equal(Scene3DExportTargetPreset.UnrealEngine, parsed.Request.Settings.TargetPreset);
        Assert.Equal(Scene3DExportBackend.BlenderCli, parsed.Request.Settings.Backend);
        Assert.Equal(60, parsed.Request.Settings.FramesPerSecond);
        Assert.Equal(0.5f, parsed.Request.Settings.StartTimeSeconds);
        Assert.Equal(2.5f, parsed.Request.Settings.EndTimeSeconds);
        Assert.True(parsed.Request.Settings.WriteSidecarManifest);
        Assert.True(parsed.Request.Settings.IncludeReferenceFloor);
        Assert.False(parsed.Request.Settings.IncludeLights);
        Assert.Equal("/usr/bin/blender", parsed.Request.Settings.BlenderExecutablePath);

        var bad = CliExport3DArguments.Parse(["--export-3d", "demo.mrender", "--format", "obj"]);
        Assert.True(bad.IsExport3DCommand);
        Assert.False(bad.IsValid);
        Assert.NotEmpty(bad.Errors);

        var nonExport = CliExport3DArguments.Parse(["--headless", "--render", "demo.mrender"]);
        Assert.False(nonExport.IsExport3DCommand);
    }

    [Fact]
    public void UsdSceneWriter_GeneratesValidUsdaWithSkelBlendShapesCameraLightsAndMaterials()
    {
        var doc = BuildSampleDocument();
        var settings = new Scene3DExportSettings
        {
            OutputPath = "/tmp/sample.usda",
            Format = Scene3DExportFormat.Usda
        };

        var usda = UsdSceneWriter.BuildUsdaString(doc, settings);

        Assert.StartsWith("#usda 1.0", usda, StringComparison.Ordinal);
        Assert.Contains("defaultPrim = \"Scene\"", usda, StringComparison.Ordinal);
        Assert.Contains("framesPerSecond = 30", usda, StringComparison.Ordinal);
        Assert.Contains("def SkelRoot \"Lead_Actor\"", usda, StringComparison.Ordinal);
        Assert.Contains("def Skeleton \"Skeleton\"", usda, StringComparison.Ordinal);
        Assert.Contains("\"Hips/Spine\"", usda, StringComparison.Ordinal);
        Assert.Contains("def SkelAnimation \"Anim\"", usda, StringComparison.Ordinal);
        Assert.Contains("rotations.timeSamples", usda, StringComparison.Ordinal);
        Assert.Contains("scales.timeSamples", usda, StringComparison.Ordinal);
        Assert.Contains("blendShapeWeights.timeSamples", usda, StringComparison.Ordinal);
        Assert.Contains("def BlendShape \"BlendShape_Smile\"", usda, StringComparison.Ordinal);
        Assert.Contains("UsdPreviewSurface", usda, StringComparison.Ordinal);
        Assert.Contains("UsdUVTexture", usda, StringComparison.Ordinal);
        Assert.Contains("def Camera \"MainCamera\"", usda, StringComparison.Ordinal);
        Assert.Contains("def DistantLight \"KeyLight\"", usda, StringComparison.Ordinal);
        Assert.Contains("def DomeLight \"SkyDome\"", usda, StringComparison.Ordinal);
    }

    [Fact]
    public void UsdSceneWriter_WritesValidUncompressed64ByteAlignedUsdzArchive()
    {
        var doc = BuildSampleDocument();
        var tempDir = Path.Combine(Path.GetTempPath(), $"mr_usdz_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var usdzPath = Path.Combine(tempDir, "scene_out.usdz");
            UsdSceneWriter.WriteToFile(doc, new Scene3DExportSettings
            {
                OutputPath = usdzPath,
                Format = Scene3DExportFormat.Usdz
            });

            Assert.True(File.Exists(usdzPath));
            var rawBytes = File.ReadAllBytes(usdzPath);

            // Verify every local file header has compression method 0 (Store) and 64-byte-aligned payload offset.
            var offset = 0;
            var entryCount = 0;
            while (offset + 30 <= rawBytes.Length && BitConverter.ToUInt32(rawBytes, offset) == 0x04034b50u)
            {
                var method = BitConverter.ToUInt16(rawBytes, offset + 8);
                var compSize = BitConverter.ToUInt32(rawBytes, offset + 18);
                var uncompSize = BitConverter.ToUInt32(rawBytes, offset + 22);
                var nameLen = BitConverter.ToUInt16(rawBytes, offset + 26);
                var extraLen = BitConverter.ToUInt16(rawBytes, offset + 28);
                var dataOffset = offset + 30 + nameLen + extraLen;

                Assert.Equal(0, method);
                Assert.Equal(uncompSize, compSize);
                Assert.Equal(0, dataOffset % 64);

                offset = dataOffset + (int)compSize;
                entryCount++;
            }

            Assert.Equal(2, entryCount); // scene_out.usda + textures/tex_0_HeroAlbedo.png

            // Also verify System.IO.Compression.ZipArchive opens it cleanly.
            using var zip = ZipFile.OpenRead(usdzPath);
            Assert.Equal(2, zip.Entries.Count);
            Assert.Equal("scene_out.usda", zip.Entries[0].FullName);
            Assert.StartsWith("textures/", zip.Entries[1].FullName, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void FbxBinarySceneWriter_EulerRoundTrip_MatchesQuaternionRotation()
    {
        var testQuats = new[]
        {
            Quaternion.Identity,
            Quaternion.CreateFromYawPitchRoll(0.45f, -0.3f, 0.2f),
            Quaternion.CreateFromYawPitchRoll(-1.2f, 0.7f, -0.8f),
            Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(1f, 2f, -1.5f)), 1.7f)
        };

        foreach (var q in testQuats)
        {
            var eulerDeg = FbxBinarySceneWriter.QuaternionToFbxEulerDegreesXyz(q);
            const float deg2Rad = MathF.PI / 180f;
            var reconstructed =
                Matrix4x4.CreateRotationX(eulerDeg.X * deg2Rad) *
                Matrix4x4.CreateRotationY(eulerDeg.Y * deg2Rad) *
                Matrix4x4.CreateRotationZ(eulerDeg.Z * deg2Rad);
            var expected = Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(q));

            Assert.True(MathF.Abs(reconstructed.M11 - expected.M11) < 1e-4f);
            Assert.True(MathF.Abs(reconstructed.M12 - expected.M12) < 1e-4f);
            Assert.True(MathF.Abs(reconstructed.M13 - expected.M13) < 1e-4f);
            Assert.True(MathF.Abs(reconstructed.M21 - expected.M21) < 1e-4f);
            Assert.True(MathF.Abs(reconstructed.M22 - expected.M22) < 1e-4f);
            Assert.True(MathF.Abs(reconstructed.M23 - expected.M23) < 1e-4f);
            Assert.True(MathF.Abs(reconstructed.M31 - expected.M31) < 1e-4f);
            Assert.True(MathF.Abs(reconstructed.M32 - expected.M32) < 1e-4f);
            Assert.True(MathF.Abs(reconstructed.M33 - expected.M33) < 1e-4f);
        }
    }

    [Fact]
    public void FbxBinarySceneWriter_GeneratesValidFbx7400BinaryTree()
    {
        var doc = BuildSampleDocument();
        var bytes = FbxBinarySceneWriter.BuildFbxBytes(doc, new Scene3DExportSettings
        {
            OutputPath = "/tmp/sample.fbx",
            Format = Scene3DExportFormat.Fbx
        });

        // Verify 27-byte header ("Kaydara FBX Binary  \0\x1a\0" + uint32 7400).
        Assert.True(bytes.Length > 256);
        var magic = Encoding.ASCII.GetString(bytes, 0, 20);
        Assert.Equal("Kaydara FBX Binary  ", magic);
        Assert.Equal(0x00, bytes[20]);
        Assert.Equal(0x1A, bytes[21]);
        Assert.Equal(0x00, bytes[22]);
        Assert.Equal(7400u, BitConverter.ToUInt32(bytes, 23));

        // Walk top-level binary FBX nodes and verify exact EndOffset chain.
        var topLevelNames = new List<string>();
        var pos = 27;
        while (pos + 13 <= bytes.Length)
        {
            var endOffset = BitConverter.ToUInt32(bytes, pos);
            var numProps = BitConverter.ToUInt32(bytes, pos + 4);
            var propLen = BitConverter.ToUInt32(bytes, pos + 8);
            var nameLen = bytes[pos + 12];
            if (endOffset == 0 && numProps == 0 && propLen == 0 && nameLen == 0)
                break;

            var name = Encoding.UTF8.GetString(bytes, pos + 13, nameLen);
            topLevelNames.Add(name);
            Assert.True(endOffset > pos && endOffset <= bytes.Length);
            pos = (int)endOffset;
        }

        Assert.Contains("FBXHeaderExtension", topLevelNames);
        Assert.Contains("GlobalSettings", topLevelNames);
        Assert.Contains("Definitions", topLevelNames);
        Assert.Contains("Objects", topLevelNames);
        Assert.Contains("Connections", topLevelNames);
        Assert.Contains("Takes", topLevelNames);
    }

    [Fact]
    public void SceneExportSidecarWriter_RoundTripsFullManifest()
    {
        var doc = BuildSampleDocument();
        var settings = new Scene3DExportSettings
        {
            OutputPath = "/tmp/shot_01.glb",
            Format = Scene3DExportFormat.Glb,
            TargetPreset = Scene3DExportTargetPreset.Blender,
            WriteSidecarManifest = true
        };

        var manifest = SceneExportSidecarWriter.BuildManifest(doc, settings);
        var json = SceneExportSidecarWriter.Serialize(manifest);
        var restored = SceneExportSidecarWriter.Deserialize(json);

        Assert.NotNull(restored);
        Assert.Equal(SceneExportSidecarManifest.CurrentSchemaVersion, restored!.SchemaVersion);
        Assert.Equal("shot_01.glb", restored.SceneFileName);
        Assert.Equal(2, restored.FrameCount);
        Assert.Single(restored.Characters);
        Assert.Equal(2, restored.Characters[0].BoneCount);
        Assert.Equal(1, restored.Characters[0].BlendShapeCount);
        Assert.Contains("Hat", restored.Characters[0].HiddenMeshParts);
        Assert.Single(restored.Objects);
        Assert.Equal(2, restored.CameraFrames.Count);
        Assert.Single(restored.Lights);
        Assert.Equal(LookbookPresetId.GoldenHourRim, restored.Environment.ActivePreset);
        Assert.Single(restored.AudioTracks);
        Assert.Single(restored.CustomShaders);
    }

    [Fact]
    public void BlenderCliExporter_GeneratesCleanConversionScript()
    {
        var settings = new Scene3DExportSettings
        {
            OutputPath = "/tmp/out.fbx",
            Format = Scene3DExportFormat.Fbx,
            FramesPerSecond = 24,
            EmbedTextures = true
        };
        var config = BlenderCliExporter.BuildConversionConfig(settings, "/tmp/in.glb");
        Assert.Equal(24, config.Fps);
        Assert.Equal("fbx", config.Format);
        Assert.True(config.EmbedTextures);
        Assert.Equal("COPY", config.PathMode);

        var script = BlenderCliExporter.BuildConversionScript(settings);
        Assert.Contains("bpy.ops.import_scene.gltf", script, StringComparison.Ordinal);
        Assert.Contains("bpy.ops.export_scene.fbx", script, StringComparison.Ordinal);
        Assert.Contains("bpy.context.scene.render.fps = fps", script, StringComparison.Ordinal);
        Assert.Contains("embed_textures=embed_textures", script, StringComparison.Ordinal);
    }
}
