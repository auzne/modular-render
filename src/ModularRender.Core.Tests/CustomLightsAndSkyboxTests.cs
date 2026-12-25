using System;
using System.IO;
using System.Linq;
using System.Numerics;
using ModularRender.Core.Commands;
using ModularRender.Core.Export;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class CustomLightsAndSkyboxTests
{
    [Fact]
    public void SceneLightEvaluator_SmoothlyInterpolatesColorEnergyShadowsSpotAngleAndTransformCues()
    {
        var light = SceneLight.CreatePreset("light_1", SceneLightKind.Spot, new SceneVec3(1f, 3f, 2f), "Key Spot") with
        {
            Color = new SceneColor(1f, 0f, 0f),
            Energy = 2.0f,
            CastShadows = true,
            SpotAngleDegrees = 30f,
            TransformCues =
            [
                new SceneTransformCue
                {
                    CueId = "tc1",
                    StartTime = 2.0f,
                    Position = new SceneVec3(4f, 5f, 6f),
                    YawDegrees = 90f
                }
            ],
            Cues =
            [
                new SceneLightCue
                {
                    CueId = "lc1",
                    StartTime = 1.0f,
                    TransitionSeconds = 1.0f,
                    Color = new SceneColor(0f, 0f, 1f),
                    Energy = 6.0f,
                    CastShadows = false,
                    SpotAngleDegrees = 50f
                },
                new SceneLightCue
                {
                    CueId = "lc2",
                    StartTime = 3.0f,
                    TransitionSeconds = 0.0f,
                    Enabled = false
                }
            ]
        };

        var atStart = SceneLightEvaluator.EvaluateAtTime(light, 0.5f);
        Assert.True(atStart.Enabled);
        Assert.InRange(atStart.Color.R, 0.99f, 1.0f);
        Assert.InRange(atStart.Energy, 1.99f, 2.01f);
        Assert.True(atStart.CastShadows);
        Assert.InRange(atStart.WorldTransform.Position.X, 0.99f, 1.01f);

        // Midpoint of lc1 (t = 1.5s, SmoothStep(0.5) = 0.5)
        var atMid = SceneLightEvaluator.EvaluateAtTime(light, 1.5f);
        Assert.InRange(atMid.Color.R, 0.49f, 0.51f);
        Assert.InRange(atMid.Color.B, 0.49f, 0.51f);
        Assert.InRange(atMid.Energy, 3.95f, 4.05f);
        Assert.InRange(atMid.SpotAngleDegrees, 39.5f, 40.5f);

        // After lc1 & tc1 (t = 2.5s)
        var atAfter = SceneLightEvaluator.EvaluateAtTime(light, 2.5f);
        Assert.False(atAfter.CastShadows);
        Assert.InRange(atAfter.Energy, 5.95f, 6.05f);
        Assert.InRange(atAfter.WorldTransform.Position.X, 3.99f, 4.01f);
        Assert.InRange(atAfter.WorldTransform.YawDegrees, 89.5f, 90.5f);

        // After lc2 turns light off (t = 3.5s)
        var atOff = SceneLightEvaluator.EvaluateAtTime(light, 3.5f);
        Assert.False(atOff.Enabled);
    }

    [Fact]
    public void CompiledTimeline_EvaluatesPlaceableLightsAndCustomHdriSkyboxCues()
    {
        var project = new SceneProject("proj_lights", "Lighting Studio");
        var history = new CommandHistory();

        var skyTrack = project.EnvironmentTrack with
        {
            CustomSkyboxPath = "/studio/hdri/studio_day.hdr",
            CustomSkyboxEnabled = true,
            CustomSkyboxRotationDegrees = 0f,
            CustomSkyboxEnergy = 1.0f
        };
        history.Execute(new UpdateEnvironmentTrackCommand(project, skyTrack), allowMerge: false);
        history.Execute(new AddEnvironmentCueCommand(project, new EnvironmentCue
        {
            CueId = "ec_night",
            StartTime = 1.0f,
            TransitionDurationSeconds = 1.0f,
            Preset = LookbookPresetId.GoldenHourRim,
            CustomSkyboxPathOverride = "/studio/hdri/sunset.exr",
            CustomSkyboxRotationOverride = 90f,
            CustomSkyboxEnergyOverride = 2.0f
        }), allowMerge: false);

        var areaLight = SceneLight.CreatePreset("light_area", SceneLightKind.Area, new SceneVec3(-2f, 2.5f, 2f), "Softbox");
        history.Execute(new AddSceneLightCommand(project, areaLight), allowMerge: false);
        history.Execute(new AddSceneLightCueCommand(project, "light_area", new SceneLightCue
        {
            CueId = "lc_boost",
            StartTime = 1.0f,
            TransitionSeconds = 0f,
            Energy = 8.0f
        }), allowMerge: false);

        var compiled = TimelineCompiler.Compile(project, new AnimationLibrary());
        Assert.False(compiled.HasErrors);
        Assert.True(compiled.TotalDuration >= 2.0f);

        var s0 = compiled.Evaluate(0.0f);
        Assert.Equal("/studio/hdri/studio_day.hdr", s0.Environment.CustomSkyboxPath);
        Assert.InRange(s0.Environment.CustomSkyboxRotationDegrees, -0.1f, 0.1f);
        Assert.InRange(s0.Environment.CustomSkyboxEnergy, 0.99f, 1.01f);
        Assert.Single(s0.Lights);
        Assert.Equal(SceneLightKind.Area, s0.LightsById["light_area"].Kind);

        // Midpoint of EnvironmentCue transition (t = 1.5s) blends rotation and energy cleanly
        var sMid = compiled.Evaluate(1.5f);
        Assert.InRange(sMid.Environment.CustomSkyboxRotationDegrees, 44f, 46f);
        Assert.InRange(sMid.Environment.CustomSkyboxEnergy, 1.49f, 1.51f);
        Assert.InRange(sMid.LightsById["light_area"].Energy, 7.95f, 8.05f);

        // End of EnvironmentCue transition (t = 2.0s) switches to sunset.exr
        var sEnd = compiled.Evaluate(2.0f);
        Assert.Equal("/studio/hdri/sunset.exr", sEnd.Environment.CustomSkyboxPath);
        Assert.InRange(sEnd.Environment.CustomSkyboxRotationDegrees, 89.5f, 90.5f);

        // JSON round-trip preserves lights, light cues, and custom skybox settings
        var restored = SceneProject.FromJson(project.ToJson());
        Assert.Single(restored.Lights);
        Assert.Single(restored.Lights[0].Cues);
        Assert.Equal("/studio/hdri/studio_day.hdr", restored.EnvironmentTrack.CustomSkyboxPath);

        // Undo removes light cue cleanly
        history.Undo();
        Assert.Empty(project.TryGetLight("light_area")!.Cues);
    }

    [Fact]
    public void ProjectPackagerAndInventory_EmbedAndRemapCustomHdriSkyboxes()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mr_skybox_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var skyFile = Path.Combine(tempDir, "studio_dome.hdr");
            File.WriteAllBytes(skyFile, [0x23, 0x3F, 0x52, 0x41, 0x44, 0x49, 0x41, 0x4E, 0x43, 0x45, 0x0A]);

            var project = new SceneProject("proj_sky_pkg", "Skybox Package Test");
            project.SetEnvironmentTrack(project.EnvironmentTrack with
            {
                CustomSkyboxPath = skyFile,
                CustomSkyboxEnabled = true,
                CustomSkyboxRotationDegrees = 35f,
                CustomSkyboxEnergy = 1.4f
            });

            var lib = new AnimationLibrary();
            var resolver = new MultiPackAssetResolver();
            var inventory = ProjectFileInventory.Collect(project, lib, resolver);
            Assert.Contains(inventory.Entries, e =>
                e.Category == ProjectFileCategory.Scenery &&
                e.AbsolutePath.EndsWith("studio_dome.hdr", StringComparison.OrdinalIgnoreCase));

            var archivePath = Path.Combine(tempDir, "sky_test.mrender");
            var saveRes = ProjectPackager.SaveToArchive(project, archivePath, lib, resolver);
            Assert.Contains(saveRes.PackageManifest.EmbeddedAssets, a =>
                a.ArchiveEntryPath.Contains("skyboxes/", StringComparison.OrdinalIgnoreCase));

            // Remove original skybox file before loading archive so remapping from extracted embedded assets is verified
            File.Delete(skyFile);

            var extractDir = Path.Combine(tempDir, "extracted");
            var loadRes = ProjectPackager.LoadFromArchive(archivePath, lib, resolver, extractDir);
            Assert.True(loadRes.IsSuccess);
            Assert.NotNull(loadRes.Project);
            Assert.False(string.IsNullOrWhiteSpace(loadRes.Project!.EnvironmentTrack.CustomSkyboxPath));
            Assert.True(File.Exists(loadRes.Project.EnvironmentTrack.CustomSkyboxPath));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void SidecarUsdAndCyclesBridge_SyncPointSpotAreaLightsAndCustomHdriSkybox()
    {
        var doc = new SceneExportDocument
        {
            SceneName = "CyclesLightsAndHdri",
            FramesPerSecond = 24,
            StartTimeSeconds = 0f,
            EndTimeSeconds = 0.5f,
            FrameTimes = [0f, 0.25f, 0.5f],
            Environment = new ExportEnvironmentMetadata
            {
                CustomSkyboxPath = "/studio/env/studio.exr",
                CustomSkyboxRotationDegrees = 45f,
                CustomSkyboxEnergy = 1.6f,
                AmbientEnergy = 0.8f
            },
            Lights =
            [
                new ExportLightTrack
                {
                    Name = "CustomLight_point_1",
                    Kind = ExportLightKind.Point,
                    CastsShadows = true,
                    Range = 10f,
                    ShadowRadius = 0.2f,
                    Frames =
                    [
                        new ExportLightFrameSample(new Vector3(1f, 2f, 1f), Quaternion.Identity, new SceneColor(1f, 0.9f, 0.7f), 3.0f, Enabled: true, CastsShadows: true),
                        new ExportLightFrameSample(new Vector3(1f, 2f, 1f), Quaternion.Identity, new SceneColor(1f, 0.9f, 0.7f), 5.0f, Enabled: true, CastsShadows: true),
                        new ExportLightFrameSample(new Vector3(1f, 2f, 1f), Quaternion.Identity, new SceneColor(1f, 0.9f, 0.7f), 0.0f, Enabled: false, CastsShadows: false)
                    ]
                },
                new ExportLightTrack
                {
                    Name = "CustomLight_area_1",
                    Kind = ExportLightKind.Area,
                    CastsShadows = true,
                    AreaWidth = 2.0f,
                    AreaHeight = 1.2f,
                    Frames =
                    [
                        new ExportLightFrameSample(new Vector3(-2f, 3f, 2f), Quaternion.Identity, SceneColor.White, 4.0f),
                        new ExportLightFrameSample(new Vector3(-2f, 3f, 2f), Quaternion.Identity, SceneColor.White, 4.0f),
                        new ExportLightFrameSample(new Vector3(-2f, 3f, 2f), Quaternion.Identity, SceneColor.White, 4.0f)
                    ]
                }
            ]
        };

        var settings = new Scene3DExportSettings
        {
            OutputPath = "/tmp/test_scene.glb",
            Format = Scene3DExportFormat.Glb
        };
        var manifest = SceneExportSidecarWriter.BuildManifest(doc, settings);
        var json = SceneExportSidecarWriter.Serialize(manifest);
        Assert.Contains("CustomLight_point_1", json);
        Assert.Contains("CustomLight_area_1", json);
        Assert.Contains("/studio/env/studio.exr", json);

        // OpenUSD writes SphereLight, RectLight, and DomeLight with HDRI texture asset
        var usda = UsdSceneWriter.BuildUsdaString(doc, settings);
        Assert.Contains("def SphereLight \"CustomLight_point_1\"", usda);
        Assert.Contains("def RectLight \"CustomLight_area_1\"", usda);
        Assert.Contains("inputs:width = 2", usda);
        Assert.Contains("inputs:texture:file = @/studio/env/studio.exr@", usda);

        // Blender Cycles Python script supports POINT/SPOT/AREA lights and ShaderNodeTexEnvironment HDRI world
        var script = BlenderCyclesBridge.BuildRenderScript(
            new RenderExportSettings { OutputPath = "/tmp/out.mp4", Width = 1280, Height = 720, FramesPerSecond = 24 },
            new CyclesRenderSettings());
        Assert.Contains("ldata.type = \"POINT\"", script);
        Assert.Contains("ldata.type = \"SPOT\"", script);
        Assert.Contains("ldata.type = \"AREA\"", script);
        Assert.Contains("ShaderNodeTexEnvironment", script);
        Assert.Contains("custom_skybox_path", script);
    }
}
