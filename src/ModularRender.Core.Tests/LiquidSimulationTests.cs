using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using ModularRender.Core.Export;
using ModularRender.Core.Interactions;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.Physics;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class LiquidSimulationTests
{
    [Fact]
    public void LiquidSurfaceSettings_AllPresetsValidateCleanly_AndInvalidValuesAreCaught()
    {
        foreach (var preset in new[]
        {
            LiquidSurfacePreset.ClearPool,
            LiquidSurfacePreset.OceanWaves,
            LiquidSurfacePreset.CalmPond,
            LiquidSurfacePreset.StylizedAnimeWater,
            LiquidSurfacePreset.LavaMagma
        })
        {
            var settings = LiquidSurfaceSettings.FromPreset(preset);
            Assert.Empty(settings.Validate());
        }

        Assert.True(LiquidSurfaceSettings.FromPreset(LiquidSurfacePreset.StylizedAnimeWater).StylizedCel);
        Assert.True(LiquidSurfaceSettings.FromPreset(LiquidSurfacePreset.LavaMagma).EmissionStrength > 1.0f);

        var invalid = new LiquidSurfaceSettings
        {
            WidthMeters = 0.01f,
            MeshSubdivisions = 2,
            WaveAmplitude = -1f,
            Opacity = 0f,
            RefractionIor = 0.5f,
            RippleRadius = 0f
        };
        Assert.True(invalid.Validate().Count >= 6);
    }

    [Fact]
    public void LiquidShaderGenerator_ProducesValidSpatialShaderWithExpectedUniforms()
    {
        var code = LiquidShaderGenerator.BuildLiquidSurfaceShaderCode();
        Assert.Contains("shader_type spatial;", code);
        Assert.Contains("uniform float u_time", code);
        Assert.Contains("uniform vec4 ripple_points[8];", code);
        Assert.Contains("eval_gerstner(", code);
        Assert.Contains("if (clay_override)", code);

        var parsed = GdShaderUniformParser.Parse(code);
        Assert.Equal("spatial", parsed.ShaderType);
        Assert.Contains(parsed.Uniforms, u => u.Name == "u_time" && u.Type == ShaderUniformType.Float);
        Assert.Contains(parsed.Uniforms, u => u.Name == "wave_amplitude" && u.Type == ShaderUniformType.Float);
        Assert.Contains(parsed.Uniforms, u => u.Name == "shallow_color" && u.Type == ShaderUniformType.Color);
        Assert.Contains(parsed.Uniforms, u => u.Name == "stylized_cel" && u.Type == ShaderUniformType.Bool);
    }

    [Fact]
    public void LiquidCacheScanner_DiscoversNumericSequenceOrder_AnimatedGlb_AndAlembic()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mr_liquid_scan_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // Write out-of-lexicographical-order numbered frames (2, 10, 1) to verify numeric sorting.
            var f1 = Path.Combine(tempDir, "splash_1.glb");
            var f2 = Path.Combine(tempDir, "splash_2.glb");
            var f10 = Path.Combine(tempDir, "splash_10.glb");
            var other = Path.Combine(tempDir, "other_001.glb");
            var single = Path.Combine(tempDir, "morph_water.glb");
            var abc = Path.Combine(tempDir, "mantaflow_sim.abc");

            File.WriteAllBytes(f1, [1, 2, 3]);
            File.WriteAllBytes(f2, [1, 2, 3]);
            File.WriteAllBytes(f10, [1, 2, 3]);
            File.WriteAllBytes(other, [1, 2, 3]);
            File.WriteAllBytes(single, [1, 2, 3]);
            File.WriteAllBytes(abc, [1, 2, 3]);

            var seqInfo = LiquidCacheScanner.InspectSource(f2);
            Assert.Equal(LiquidCacheFormat.GlbFrameSequence, seqInfo.Format);
            Assert.True(seqInfo.Exists);
            Assert.Equal(3, seqInfo.FrameCount);
            Assert.Equal(Path.GetFullPath(f1), seqInfo.FrameFiles[0]);
            Assert.Equal(Path.GetFullPath(f2), seqInfo.FrameFiles[1]);
            Assert.Equal(Path.GetFullPath(f10), seqInfo.FrameFiles[2]);

            var singleInfo = LiquidCacheScanner.InspectSource(single);
            Assert.Equal(LiquidCacheFormat.GlbAnimated, singleInfo.Format);
            Assert.Equal(1, singleInfo.FrameCount);

            var abcInfo = LiquidCacheScanner.InspectSource(abc);
            Assert.Equal(LiquidCacheFormat.AlembicAbc, abcInfo.Format);
            Assert.True(abcInfo.Exists);
            Assert.True(LiquidCacheScanner.IsAlembicPath(abc));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void LiquidCacheScanner_EvaluateCacheFrame_HandlesAllLoopModesDeterministically()
    {
        var baseSettings = new LiquidCacheSettings
        {
            SourceFps = 10f,
            StartOffsetSeconds = 1.0f,
            PlaybackSpeed = 1.0f,
            LoopMode = LiquidCacheLoopMode.Clamp
        };

        // 5 frames (indices 0..4) at 10 fps = 0.5s duration starting at t=1.0s
        var beforeClamp = LiquidCacheScanner.EvaluateCacheFrame(baseSettings, 5, 0.2f);
        Assert.True(beforeClamp.IsVisible);
        Assert.Equal(0, beforeClamp.FrameIndex);

        var midClamp = LiquidCacheScanner.EvaluateCacheFrame(baseSettings, 5, 1.25f);
        Assert.Equal(2, midClamp.FrameIndex);

        var afterClamp = LiquidCacheScanner.EvaluateCacheFrame(baseSettings, 5, 5.0f);
        Assert.True(afterClamp.IsVisible);
        Assert.Equal(4, afterClamp.FrameIndex);

        var hideSettings = baseSettings with { LoopMode = LiquidCacheLoopMode.HideOutsideRange };
        Assert.False(LiquidCacheScanner.EvaluateCacheFrame(hideSettings, 5, 0.5f).IsVisible);
        Assert.True(LiquidCacheScanner.EvaluateCacheFrame(hideSettings, 5, 1.2f).IsVisible);
        Assert.False(LiquidCacheScanner.EvaluateCacheFrame(hideSettings, 5, 1.6f).IsVisible);

        var loopSettings = baseSettings with { LoopMode = LiquidCacheLoopMode.Loop };
        Assert.Equal(1, LiquidCacheScanner.EvaluateCacheFrame(loopSettings, 5, 1.6f).FrameIndex);

        var pingSettings = baseSettings with { LoopMode = LiquidCacheLoopMode.PingPong };
        // Period = (5-1)*2 = 8 frames: 0,1,2,3,4,3,2,1,0...
        Assert.Equal(3, LiquidCacheScanner.EvaluateCacheFrame(pingSettings, 5, 1.5f).FrameIndex); // raw frame 5 -> 3
        Assert.Equal(2, LiquidCacheScanner.EvaluateCacheFrame(pingSettings, 5, 1.6f).FrameIndex); // raw frame 6 -> 2
    }

    [Fact]
    public void SceneProp_LiquidPropsRoundTripJson_AndEmitNoRigidRagdollColliders()
    {
        var project = new SceneProject("liquid_test", "Liquid Test");
        var water = SceneProp.CreateLiquidSurface(
            "prop_water",
            LiquidSurfacePreset.OceanWaves,
            new SceneTransform(new SceneVec3(0f, 0.05f, 0f)));
        var cache = SceneProp.CreateLiquidCache(
            "prop_splash",
            "/tmp/splash_0001.glb",
            new SceneTransform(new SceneVec3(1f, 0f, 0f))) with
        {
            LiquidCache = new LiquidCacheSettings
            {
                SourcePath = "/tmp/splash_0001.glb",
                SourceFps = 30f,
                LoopMode = LiquidCacheLoopMode.Loop,
                MaterialPreset = LiquidCacheMaterialPreset.StylizedWater
            }
        };
        var chair = SceneProp.CreatePreset("prop_chair", ScenePropKind.Chair, SceneTransform.Identity);

        project.AddProp(water);
        project.AddProp(cache);
        project.AddProp(chair);

        // Liquid props must not produce solid ragdoll collision boxes; chair still produces boxes.
        Assert.Empty(ScenePropColliderExtractor.ExtractPropColliders([water, cache]));
        Assert.NotEmpty(ScenePropColliderExtractor.ExtractPropColliders([chair]));

        var json = project.ToJson();
        var reloaded = SceneProject.FromJson(json);
        var loadedWater = reloaded.TryGetProp("prop_water");
        var loadedCache = reloaded.TryGetProp("prop_splash");

        Assert.NotNull(loadedWater);
        Assert.Equal(ScenePropKind.LiquidSurface, loadedWater!.Kind);
        Assert.Equal(LiquidSurfacePreset.OceanWaves, loadedWater.LiquidSurface!.Preset);
        Assert.Equal(10.0f, loadedWater.LiquidSurface.WidthMeters);

        Assert.NotNull(loadedCache);
        Assert.Equal(ScenePropKind.LiquidCache, loadedCache!.Kind);
        Assert.Equal("/tmp/splash_0001.glb", loadedCache.LiquidCache!.SourcePath);
        Assert.Equal(LiquidCacheLoopMode.Loop, loadedCache.LiquidCache.LoopMode);
        Assert.Equal(LiquidCacheMaterialPreset.StylizedWater, loadedCache.LiquidCache.MaterialPreset);
    }

    [Fact]
    public void ProjectPackagerAndInventory_BundleRemapAndIndexLiquidCacheSequences()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mr_liquid_pkg_{Guid.NewGuid():N}");
        var seqDir = Path.Combine(tempDir, "sim");
        Directory.CreateDirectory(seqDir);
        try
        {
            var f1 = Path.Combine(seqDir, "water_0001.glb");
            var f2 = Path.Combine(seqDir, "water_0002.glb");
            var f3 = Path.Combine(seqDir, "water_0003.glb");
            File.WriteAllBytes(f1, [0x67, 0x6C, 0x54, 0x46, 1]);
            File.WriteAllBytes(f2, [0x67, 0x6C, 0x54, 0x46, 2]);
            File.WriteAllBytes(f3, [0x67, 0x6C, 0x54, 0x46, 3]);

            var project = new SceneProject("liquid_pkg", "Liquid Packaging Scene");
            project.AddProp(SceneProp.CreateLiquidCache("prop_lc", f1, SceneTransform.Identity, "Mantaflow Splash"));

            var library = new AnimationLibrary();
            var resolver = new MultiPackAssetResolver();

            var inventory = ProjectFileInventory.Collect(project, library, resolver);
            var propEntries = inventory.GetByCategory(ProjectFileCategory.Props);
            var lcEntry = Assert.Single(propEntries);
            Assert.True(lcEntry.Exists);
            Assert.Equal(2, lcEntry.RelatedFiles.Count); // f2 & f3 grouped under primary f1

            var archivePath = Path.Combine(tempDir, "scene_liquid.mrender");
            var saveRes = ProjectPackager.SaveToArchive(project, archivePath, library, resolver);
            Assert.True(File.Exists(archivePath));
            Assert.True(saveRes.PackageManifest.EmbeddedAssets.Count >= 3);

            // Delete original source sequence to verify portable extraction & remapping on load.
            Directory.Delete(seqDir, recursive: true);

            var loadRes = ProjectPackager.LoadFromArchive(archivePath, library, resolver);
            Assert.True(loadRes.IsSuccess, string.Join("; ", loadRes.Errors));
            var restoredProp = loadRes.Project!.TryGetProp("prop_lc");
            Assert.NotNull(restoredProp);
            var restoredInfo = LiquidCacheScanner.InspectSource(restoredProp!.LiquidCache!.SourcePath);
            Assert.Equal(LiquidCacheFormat.GlbFrameSequence, restoredInfo.Format);
            Assert.True(restoredInfo.Exists);
            Assert.Equal(3, restoredInfo.FrameCount);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void BlenderAlembicAndCyclesScripts_CompileCleanlyWithPython3()
    {
        var abcScript = BlenderAlembicBridge.BuildAlembicToGlbSequenceScript(maxFrames: 240, filePrefix: "splash_");
        Assert.Contains("bpy.ops.wm.alembic_import", abcScript);
        Assert.Contains("bpy.ops.export_scene.gltf", abcScript);
        Assert.Contains(BlenderAlembicBridge.ProgressMarkerPrefix, abcScript);

        var cyclesScript = BlenderCyclesBridge.BuildRenderScript(
            new RenderExportSettings
            {
                OutputPath = "/tmp/liquid_cycles.mp4",
                OutputKind = RenderOutputKind.Mp4Video,
                RenderEngine = RenderEngineKind.BlenderCycles
            },
            new CyclesRenderSettings());
        Assert.Contains("build_cycles_liquid_material", cyclesScript);
        Assert.Contains("sidecar.get(\"liquid_props\", [])", cyclesScript);
        Assert.Contains("bpy.ops.wm.alembic_import", cyclesScript);

        foreach (var script in new[] { abcScript, cyclesScript })
        {
            var pyPath = Path.Combine(Path.GetTempPath(), $"mr_liquid_py_{Guid.NewGuid():N}.py");
            try
            {
                File.WriteAllText(pyPath, script);
                if (TryRunPythonSyntaxCheck(pyPath, out var pyErr))
                    Assert.True(string.IsNullOrEmpty(pyErr), $"Python syntax error: {pyErr}");
            }
            finally
            {
                if (File.Exists(pyPath))
                    File.Delete(pyPath);
            }
        }
    }

    private static bool TryRunPythonSyntaxCheck(string pyPath, out string error)
    {
        error = string.Empty;
        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "python3",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };
            proc.StartInfo.ArgumentList.Add("-m");
            proc.StartInfo.ArgumentList.Add("py_compile");
            proc.StartInfo.ArgumentList.Add(pyPath);
            if (!proc.Start())
                return false;

            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(5000);
            if (proc.ExitCode != 0)
                error = stderr.Trim();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
