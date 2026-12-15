using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using ModularRender.Core.Export;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class ObjectDeformationTests
{
    [Fact]
    public void FurniturePresets_CreateValidDeformablePropsWithExpectedAnchors()
    {
        var couch = SceneProp.CreatePreset("prop_couch", ScenePropKind.Couch, SceneTransform.Identity);
        var bed = SceneProp.CreatePreset("prop_bed", ScenePropKind.Bed, SceneTransform.Identity);
        var cushion = SceneProp.CreatePreset("prop_cushion", ScenePropKind.Cushion, SceneTransform.Identity);

        Assert.Empty(couch.Validate());
        Assert.Empty(bed.Validate());
        Assert.Empty(cushion.Validate());

        Assert.True(couch.Deformation?.Enabled);
        Assert.Equal(ObjectDeformationPreset.PlushCouch, couch.Deformation!.Preset);
        Assert.Equal(2, couch.Anchors.Count);

        Assert.True(bed.Deformation?.Enabled);
        Assert.Equal(ObjectDeformationPreset.SoftMattress, bed.Deformation!.Preset);
        Assert.Equal(2, bed.Anchors.Count);

        Assert.True(cushion.Deformation?.Enabled);
        Assert.Equal(ObjectDeformationPreset.MemoryFoamCushion, cushion.Deformation!.Preset);
        Assert.Single(cushion.Anchors);
    }

    [Fact]
    public void Validation_RejectsInvalidDeformationSettingsAndCharacterWeight()
    {
        var badProp = SceneProp.CreatePreset("prop_bad", ScenePropKind.Couch, SceneTransform.Identity) with
        {
            Deformation = new ObjectDeformationSettings
            {
                Enabled = true,
                ReferenceWeightKg = 1f,
                MaxIndentDepthMeters = 2.0f,
                ContactRadiusMeters = 0.01f,
                Firmness = 1.5f,
                EdgeBulge = -0.2f,
                ContactZones =
                [
                    new ObjectDeformationZone { ZoneId = "z1", RadiusMeters = 0.4f },
                    new ObjectDeformationZone { ZoneId = "z1", RadiusMeters = 0.01f }
                ]
            }
        };

        var propErrors = badProp.Validate();
        Assert.True(propErrors.Count >= 6);
        Assert.Contains(propErrors, e => e.Contains("duplicate zone_id", StringComparison.OrdinalIgnoreCase));

        var badChar = new CharacterTrack
        {
            TrackId = "char_1",
            DisplayName = "Actor",
            GraphId = "g1",
            WeightKg = 2f
        };
        Assert.Contains(badChar.Validate(), e => e.Contains("weight_kg", StringComparison.OrdinalIgnoreCase));

        var defaultWeightChar = new CharacterTrack
        {
            TrackId = "char_2",
            DisplayName = "Actor",
            GraphId = "g1",
            ContactPhysics = new CharacterContactPhysicsSettings { MassKg = 84f }
        };
        Assert.Equal(84f, defaultWeightChar.GetEffectiveWeightKg(), precision: 3);

        var explicitWeightChar = defaultWeightChar with { WeightKg = 55f };
        Assert.Equal(55f, explicitWeightChar.GetEffectiveWeightKg(), precision: 3);
    }

    [Fact]
    public void Solver_HeavierCharacterIndentsDeeper_AndWeightInfluenceZeroEqualizes()
    {
        var couch = SceneProp.CreatePreset("couch_1", ScenePropKind.Couch, SceneTransform.Identity);
        var boundsMin = new SceneVec3(-0.77f, 0.28f, -0.31f);
        var boundsMax = new SceneVec3(0.77f, 0.44f, 0.41f);

        var lightContact = new[] { new DeformationContactPoint("a", new SceneVec3(0f, 0.44f, 0.05f), 0.22f, WeightKg: 42f, LoadFraction: 1f) };
        var nominalContact = new[] { new DeformationContactPoint("a", new SceneVec3(0f, 0.44f, 0.05f), 0.22f, WeightKg: 70f, LoadFraction: 1f) };
        var heavyContact = new[] { new DeformationContactPoint("a", new SceneVec3(0f, 0.44f, 0.05f), 0.22f, WeightKg: 118f, LoadFraction: 1f) };

        var evalLight = ObjectDeformationSolver.Evaluate(couch, couch.Transform, boundsMin, boundsMax, lightContact);
        var evalNominal = ObjectDeformationSolver.Evaluate(couch, couch.Transform, boundsMin, boundsMax, nominalContact);
        var evalHeavy = ObjectDeformationSolver.Evaluate(couch, couch.Transform, boundsMin, boundsMax, heavyContact);

        Assert.True(evalLight.MaxActiveDepthMeters > 0.01f);
        Assert.True(evalNominal.MaxActiveDepthMeters > evalLight.MaxActiveDepthMeters);
        Assert.True(evalHeavy.MaxActiveDepthMeters > evalNominal.MaxActiveDepthMeters);

        // With WeightInfluence = 0, light and heavy characters produce identical indentation depth.
        var flatWeightCouch = couch with { Deformation = couch.Deformation! with { WeightInfluence = 0f } };
        var evalFlatLight = ObjectDeformationSolver.Evaluate(flatWeightCouch, flatWeightCouch.Transform, boundsMin, boundsMax, lightContact);
        var evalFlatHeavy = ObjectDeformationSolver.Evaluate(flatWeightCouch, flatWeightCouch.Transform, boundsMin, boundsMax, heavyContact);
        Assert.Equal(evalFlatLight.MaxActiveDepthMeters, evalFlatHeavy.MaxActiveDepthMeters, precision: 5);
    }

    [Fact]
    public void Solver_IgnoresDistantContactsAndFeetFarBelowSeat_SupportsTwoCharactersAndPropRotation()
    {
        var couch = SceneProp.CreatePreset(
            "couch_rot",
            ScenePropKind.Couch,
            new SceneTransform(new SceneVec3(2.0f, 0f, 1.0f), yawDegrees: 90f, scale: 1.0f));
        var boundsMin = new SceneVec3(-0.77f, 0.28f, -0.31f);
        var boundsMax = new SceneVec3(0.77f, 0.44f, 0.41f);

        // Local seats at (-0.42, 0.44, 0.08) and (+0.42, 0.44, 0.08).
        // Under +90 deg yaw: x' = z, z' = -x -> world seats at (2.08, 0.44, 1.42) and (2.08, 0.44, 0.58).
        var contacts = new[]
        {
            new DeformationContactPoint("c1", new SceneVec3(2.08f, 0.44f, 1.42f), 0.22f, 75f, 1.0f),
            new DeformationContactPoint("c2", new SceneVec3(2.08f, 0.44f, 0.58f), 0.22f, 65f, 1.0f),
            // Distant character far away should be ignored
            new DeformationContactPoint("c3", new SceneVec3(10.0f, 0.44f, 10.0f), 0.22f, 90f, 1.0f),
            // Foot standing on the floor far below a high stool surface should be ignored
            new DeformationContactPoint("c1", new SceneVec3(2.08f, -0.40f, 1.42f), 0.12f, 75f, 0.6f)
        };

        var eval = ObjectDeformationSolver.Evaluate(couch, couch.Transform, boundsMin, boundsMax, contacts);
        Assert.True(eval.IsActive);
        Assert.Equal(2, eval.Impulses.Count);

        // Verify determinism regardless of input order.
        var evalReversed = ObjectDeformationSolver.Evaluate(couch, couch.Transform, boundsMin, boundsMax, contacts.Reverse().ToArray());
        Assert.Equal(eval.Impulses.Count, evalReversed.Impulses.Count);
        for (var i = 0; i < eval.Impulses.Count; i++)
        {
            Assert.Equal(eval.Impulses[i].DepthMeters, evalReversed.Impulses[i].DepthMeters, precision: 5);
            Assert.Equal(eval.Impulses[i].LocalPosition.X, evalReversed.Impulses[i].LocalPosition.X, precision: 4);
            Assert.Equal(eval.Impulses[i].LocalPosition.Z, evalReversed.Impulses[i].LocalPosition.Z, precision: 4);
        }
    }

    [Fact]
    public void VertexDisplacement_DepressesCenter_RaisesRimBulge_AndPinsBottom()
    {
        var cushion = SceneProp.CreatePreset("cush_1", ScenePropKind.Cushion, SceneTransform.Identity);
        var boundsMin = new SceneVec3(-0.38f, 0.0f, -0.38f);
        var boundsMax = new SceneVec3(0.38f, 0.24f, 0.38f);

        var contacts = new[]
        {
            new DeformationContactPoint("actor", new SceneVec3(0f, 0.24f, 0f), 0.20f, 80f, 1.0f)
        };

        var eval = ObjectDeformationSolver.Evaluate(cushion, cushion.Transform, boundsMin, boundsMax, contacts);
        Assert.Single(eval.Impulses);
        var imp = eval.Impulses[0];

        var centerDisp = ObjectDeformationSolver.EvaluateVertexDisplacement(new Vector3(0f, 0.24f, 0f), eval);
        var rimDisp = ObjectDeformationSolver.EvaluateVertexDisplacement(new Vector3(imp.RadiusMeters * 1.35f, 0.24f, 0f), eval);
        var bottomDisp = ObjectDeformationSolver.EvaluateVertexDisplacement(new Vector3(0f, 0.0f, 0f), eval);

        Assert.True(centerDisp.Y < -0.02f, $"Expected negative Y crater depression, got {centerDisp.Y}.");
        Assert.True(rimDisp.Y > 0.001f, $"Expected positive Y volume-preserving rim bulge, got {rimDisp.Y}.");
        Assert.Equal(0f, bottomDisp.Y, precision: 5);
    }

    [Fact]
    public void BlendShapes_SupportsExplicitZonesAndAutoDiscoveredSpatialNames()
    {
        var prop = SceneProp.CreatePreset("custom_sofa", ScenePropKind.CustomMesh, SceneTransform.Identity) with
        {
            Deformation = ObjectDeformationSettings.FromPreset(ObjectDeformationPreset.PlushCouch, enabled: true) with
            {
                ContactZones =
                [
                    new ObjectDeformationZone
                    {
                        ZoneId = "left",
                        Label = "Left Cushion",
                        LocalCenter = new SceneVec3(-0.45f, 0.44f, 0f),
                        RadiusMeters = 0.38f,
                        BlendShapeName = "SofaPress_Left"
                    },
                    new ObjectDeformationZone
                    {
                        ZoneId = "right",
                        Label = "Right Cushion",
                        LocalCenter = new SceneVec3(0.45f, 0.44f, 0f),
                        RadiusMeters = 0.38f,
                        BlendShapeName = "SofaPress_Right"
                    }
                ]
            }
        };

        var boundsMin = new SceneVec3(-0.9f, 0f, -0.45f);
        var boundsMax = new SceneVec3(0.9f, 0.44f, 0.45f);
        var contacts = new[]
        {
            new DeformationContactPoint("actor", new SceneVec3(-0.45f, 0.44f, 0f), 0.22f, 75f, 1.0f)
        };
        var availableMorphs = new[] { "SofaPress_Left", "SofaPress_Right", "AutoIndent_Right", "UnrelatedBlink" };

        var eval = ObjectDeformationSolver.Evaluate(prop, prop.Transform, boundsMin, boundsMax, contacts, availableMorphs);

        Assert.True(eval.BlendShapeWeights.ContainsKey("SofaPress_Left"));
        Assert.True(eval.BlendShapeWeights.ContainsKey("SofaPress_Right"));
        Assert.True(eval.BlendShapeWeights.ContainsKey("AutoIndent_Right"));
        Assert.False(eval.BlendShapeWeights.ContainsKey("UnrelatedBlink"));
        Assert.True(eval.BlendShapeWeights["SofaPress_Left"] > 0.4f);
        Assert.True(eval.BlendShapeWeights["SofaPress_Left"] > eval.BlendShapeWeights["SofaPress_Right"] * 3f);
    }

    [Fact]
    public void ShaderGeneratorAndColliders_AreValidAndParseable()
    {
        var code = ObjectDeformationShaderGenerator.BuildDeformationShaderCode(cullDisabled: true, alphaScissor: true);
        var parsed = GdShaderUniformParser.Parse(code);

        Assert.Equal("spatial", parsed.ShaderType);
        Assert.Contains("u_contact_pos_depth[8]", code, StringComparison.Ordinal);
        Assert.Contains("u_contact_rad_bulge[8]", code, StringComparison.Ordinal);
        Assert.Contains(parsed.Uniforms, u => u.Name == "u_contact_count");
        Assert.Contains(parsed.Uniforms, u => u.Name == "u_clay_override");
        Assert.Contains(parsed.Uniforms, u => u.Name == "u_use_toon");

        var props = new[]
        {
            SceneProp.CreatePreset("c1", ScenePropKind.Couch, SceneTransform.Identity),
            SceneProp.CreatePreset("b1", ScenePropKind.Bed, SceneTransform.Identity),
            SceneProp.CreatePreset("q1", ScenePropKind.Cushion, SceneTransform.Identity)
        };
        var colliders = ScenePropColliderExtractor.ExtractPropColliders(props);
        Assert.Equal(4 + 2 + 1, colliders.Count);
    }

    [Fact]
    public void ExportClusters_UsdPointsTimeSamples_FbxBlendShapes_AndSidecarRoundTrip()
    {
        var couch = SceneProp.CreatePreset("couch_exp", ScenePropKind.Couch, SceneTransform.Identity);
        var boundsMin = new SceneVec3(-0.77f, 0.28f, -0.31f);
        var boundsMax = new SceneVec3(0.77f, 0.44f, 0.41f);

        // Simulate 4 frames: empty -> descending -> seated -> empty
        var frameEvals = new[]
        {
            ObjectDeformationSolver.Evaluate(couch, couch.Transform, boundsMin, boundsMax, []),
            ObjectDeformationSolver.Evaluate(couch, couch.Transform, boundsMin, boundsMax,
                [new DeformationContactPoint("a", new SceneVec3(0f, 0.72f, 0.05f), 0.22f, 70f, 1f)]),
            ObjectDeformationSolver.Evaluate(couch, couch.Transform, boundsMin, boundsMax,
                [new DeformationContactPoint("a", new SceneVec3(0f, 0.44f, 0.05f), 0.22f, 70f, 1f)]),
            ObjectDeformationSolver.Evaluate(couch, couch.Transform, boundsMin, boundsMax, [])
        };

        var clusters = ObjectDeformationSolver.BuildExportClusters(frameEvals);
        Assert.Single(clusters);
        Assert.Equal("mr_deform_zone_0", clusters[0].Name);
        Assert.Equal(0f, clusters[0].FrameWeights[0], precision: 4);
        Assert.True(clusters[0].FrameWeights[2] > clusters[0].FrameWeights[1]);
        Assert.True(clusters[0].FrameWeights[2] > 0.95f);
        Assert.Equal(0f, clusters[0].FrameWeights[3], precision: 4);

        // Build minimal SceneExportDocument with deformed prop mesh and verify USD, FBX, and Sidecar export!
        var basePositions = new[]
        {
            new Vector3(-0.5f, 0.44f, -0.3f),
            new Vector3(0.5f, 0.44f, -0.3f),
            new Vector3(0.0f, 0.44f, 0.3f)
        };
        var deltas = new[]
        {
            new Vector3(0f, -0.02f, 0f),
            new Vector3(0f, -0.02f, 0f),
            new Vector3(0f, -0.07f, 0f)
        };

        var doc = new SceneExportDocument
        {
            SceneName = "DeformExportTest",
            FramesPerSecond = 24,
            StartTimeSeconds = 0f,
            EndTimeSeconds = 3f / 24f,
            FrameTimes = [0f, 1f / 24f, 2f / 24f, 3f / 24f],
            Materials = [new ExportMaterialAsset { Id = "m0", Name = "Fabric" }],
            Objects =
            [
                new ExportObjectAsset
                {
                    Id = couch.PropId,
                    Name = couch.DisplayName,
                    Kind = ExportObjectKind.Prop,
                    FrameTransforms = Enumerable.Repeat(ExportTransformSample.Identity, 4).ToArray(),
                    Meshes =
                    [
                        new ExportMeshAsset
                        {
                            Name = "CouchSeatCushion",
                            Positions = basePositions,
                            Normals = [Vector3.UnitY, Vector3.UnitY, Vector3.UnitY],
                            Uvs = [Vector2.Zero, Vector2.UnitX, Vector2.UnitY],
                            SubMeshes = [new ExportSubMesh(0, [0, 1, 2])],
                            BlendShapes =
                            [
                                new ExportBlendShapeTarget
                                {
                                    Name = clusters[0].Name,
                                    DeltaPositions = deltas,
                                    FrameWeights = clusters[0].FrameWeights
                                }
                            ]
                        }
                    ]
                }
            ],
            DeformableProps =
            [
                new ExportDeformablePropRef(
                    couch.PropId,
                    couch.DisplayName,
                    couch.Kind,
                    couch.Deformation!,
                    PeakIndentMeters: clusters[0].CanonicalImpulse.DepthMeters,
                    BakedMorphClusterCount: clusters.Count)
            ]
        };

        var settings = new Scene3DExportSettings
        {
            OutputPath = "/tmp/deform_test.usda",
            Format = Scene3DExportFormat.Usda,
            IncludeCharacters = false,
            IncludeProps = true,
            IncludeCamera = false,
            IncludeLights = false,
            IncludeBlendShapes = true,
            WriteSidecarManifest = true
        };

        var usda = UsdSceneWriter.BuildUsdaString(doc, settings);
        Assert.Contains("point3f[] points.timeSamples", usda, StringComparison.Ordinal);

        var fbxBytes = FbxBinarySceneWriter.BuildFbxBytes(doc, settings with { Format = Scene3DExportFormat.Fbx, OutputPath = "/tmp/deform_test.fbx" });
        Assert.True(fbxBytes.Length > 200);
        Assert.Contains("mr_deform_zone_0", Encoding.ASCII.GetString(fbxBytes), StringComparison.Ordinal);

        var sidecarManifest = SceneExportSidecarWriter.BuildManifest(doc, settings);
        var sidecarJson = SceneExportSidecarWriter.Serialize(sidecarManifest);
        var roundTripped = SceneExportSidecarWriter.Deserialize(sidecarJson);
        Assert.NotNull(roundTripped);
        Assert.Single(roundTripped!.DeformableProps);
        Assert.Equal("couch_exp", roundTripped.DeformableProps[0].PropId);
        Assert.Equal(1, roundTripped.DeformableProps[0].BakedMorphClusterCount);

        // Verify SceneProp JSON round-trip with Deformation + CharacterTrack with WeightKg
        var propJson = JsonSerializer.Serialize(couch);
        var restoredProp = JsonSerializer.Deserialize<SceneProp>(propJson);
        Assert.NotNull(restoredProp);
        Assert.True(restoredProp!.Deformation?.Enabled);
        Assert.Equal(couch.Deformation!.MaxIndentDepthMeters, restoredProp.Deformation!.MaxIndentDepthMeters, precision: 5);
    }
}
