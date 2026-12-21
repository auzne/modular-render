using System;
using System.IO;
using System.Linq;
using ModularRender.Core.Commands;
using ModularRender.Core.Export;
using ModularRender.Core.Graph;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class ColorGradingAndPostFxTests
{
    [Fact]
    public void CubeLutParser_Parses3DLutSamplesTrilinearlyAndBakesHorizontalStrip()
    {
        // Identity 2x2x2 3D LUT with a warm tint on white corner (1,1,1) -> (1.0, 0.8, 0.6)
        const string cubeText = """
            # Sample 3D LUT
            TITLE "Warm Identity 2x2x2"
            DOMAIN_MIN 0.0 0.0 0.0
            DOMAIN_MAX 1.0 1.0 1.0
            LUT_3D_SIZE 2

            0.0 0.0 0.0
            1.0 0.0 0.0
            0.0 1.0 0.0
            1.0 1.0 0.0
            0.0 0.0 1.0
            1.0 0.0 1.0
            0.0 1.0 1.0
            1.0 0.8 0.6
            """;

        var lut = CubeLutParser.Parse(cubeText);
        Assert.True(lut.Is3D);
        Assert.Equal(2, lut.Size);
        Assert.Equal("Warm Identity 2x2x2", lut.Title);

        // Corner check
        var (wr, wg, wb) = lut.Sample(1f, 1f, 1f);
        Assert.Equal(1.0f, wr, precision: 3);
        Assert.Equal(0.8f, wg, precision: 3);
        Assert.Equal(0.6f, wb, precision: 3);

        // Midpoint check (average of all 8 corners)
        var (mr, mg, mb) = lut.Sample(0.5f, 0.5f, 0.5f);
        Assert.Equal(0.5f, mr, precision: 3);
        Assert.Equal(0.475f, mg, precision: 3);
        Assert.Equal(0.45f, mb, precision: 3);

        // Bake 2D strip: width = 2*2 = 4, height = 2; pixel (x = b*2 + r, y = g)
        var rgba = lut.BakeToHorizontalStripRgba8(out var w, out var h, out var cubeSize);
        Assert.Equal(4, w);
        Assert.Equal(2, h);
        Assert.Equal(2, cubeSize);
        Assert.Equal(w * h * 4, rgba.Length);

        // White corner is (r=1, g=1, b=1) -> x = 1*2 + 1 = 3, y = 1
        var whitePixelIdx = ((1 * w) + 3) * 4;
        Assert.Equal(255, rgba[whitePixelIdx]);
        Assert.InRange(rgba[whitePixelIdx + 1], 203, 205); // 0.8 * 255 = 204
        Assert.InRange(rgba[whitePixelIdx + 2], 152, 154); // 0.6 * 255 = 153
        Assert.Equal(255, rgba[whitePixelIdx + 3]);
    }

    [Fact]
    public void CubeLutParser_Parses1DLutAndRejectsMalformedInputs()
    {
        const string lut1D = """
            TITLE "Invert 1D"
            LUT_1D_SIZE 3
            1.0 1.0 1.0
            0.5 0.5 0.5
            0.0 0.0 0.0
            """;

        var doc = CubeLutParser.Parse(lut1D);
        Assert.False(doc.Is3D);
        Assert.Equal(3, doc.Size);

        var (r, g, b) = doc.Sample(0.25f, 0.5f, 1.0f);
        Assert.Equal(0.75f, r, precision: 3);
        Assert.Equal(0.5f, g, precision: 3);
        Assert.Equal(0.0f, b, precision: 3);

        var bytes = doc.BakeToHorizontalStripRgba8(out var w, out var h, out var cubeSize, resampled1DSize: 5);
        Assert.Equal(25, w);
        Assert.Equal(5, h);
        Assert.Equal(5, cubeSize);
        Assert.Equal(25 * 5 * 4, bytes.Length);

        // Malformed cases
        Assert.Throws<InvalidDataException>(() => CubeLutParser.Parse("TITLE \"No Size\"\n0 0 0"));
        Assert.Throws<InvalidDataException>(() => CubeLutParser.Parse("LUT_3D_SIZE 2\n0 0 0"));
        Assert.Throws<InvalidDataException>(() => CubeLutParser.Parse("LUT_1D_SIZE 2\nLUT_3D_SIZE 2\n0 0 0\n1 1 1"));
    }

    [Fact]
    public void BuiltInLutCatalog_GeneratesValidDistinctFilmLuts()
    {
        Assert.Null(BuiltInLutCatalog.TryGetBuiltInLut(BuiltInLutPresetId.None));
        Assert.Null(BuiltInLutCatalog.TryGetBuiltInLut(BuiltInLutPresetId.CustomCubeFile));

        var builtIns = BuiltInLutCatalog.AllPresets
            .Where(p => p is not (BuiltInLutPresetId.None or BuiltInLutPresetId.CustomCubeFile))
            .ToArray();
        Assert.True(builtIns.Length >= 6);

        foreach (var preset in builtIns)
        {
            var lut = BuiltInLutCatalog.TryGetBuiltInLut(preset);
            Assert.NotNull(lut);
            Assert.True(lut!.Is3D);
            Assert.Equal(17, lut.Size);

            var (r, g, b) = lut.Sample(0.5f, 0.5f, 0.5f);
            Assert.InRange(r, 0f, 1f);
            Assert.InRange(g, 0f, 1f);
            Assert.InRange(b, 0f, 1f);
        }
    }

    [Fact]
    public void PostFxCurves_InterpolateAcrossShotsAndSupportFullUndoRedo()
    {
        var project = new SceneProject("postfx_curves_test", "PostFX Curve Scene", 30);
        project.SetProjectSettings("PostFX Curve Scene", 30, 6.0f);
        var history = new CommandHistory();

        history.Execute(new UpdateEnvironmentTrackCommand(project, project.EnvironmentTrack with
        {
            DefaultPreset = LookbookPresetId.SoftStudioPbr,
            PostFx = new EnvironmentPostFxSettings
            {
                LutPreset = BuiltInLutPresetId.KodakWarmFilm,
                LutIntensity = 0.8f,
                VignetteIntensity = 0.1f,
                BloomThreshold = 0.85f
            }
        }), allowMerge: false);

        history.Execute(new AddPostFxKeyframeCommand(project, new PostFxKeyframe
        {
            KeyframeId = "kf_start",
            TimeSeconds = 0.0f,
            Interpolation = KeyframeInterpolation.Linear,
            Exposure = 0.8f,
            BloomIntensity = 0.1f,
            VignetteIntensity = 0.1f,
            DofEnabled = true,
            DofBlurAmount = 0.04f,
            DofFocusDistance = 2.0f,
            LutIntensity = 0.2f
        }), allowMerge: false);

        history.Execute(new AddPostFxKeyframeCommand(project, new PostFxKeyframe
        {
            KeyframeId = "kf_end",
            TimeSeconds = 4.0f,
            Interpolation = KeyframeInterpolation.SmoothStep,
            Exposure = 1.6f,
            BloomIntensity = 0.9f,
            VignetteIntensity = 0.7f,
            DofEnabled = false,
            DofBlurAmount = 0.24f,
            DofFocusDistance = 6.0f,
            LutIntensity = 1.0f
        }), allowMerge: false);

        Assert.Empty(project.Validate());

        var library = new AnimationLibrary();
        var compiled = TimelineCompiler.Compile(project, library, CompatibilityGraph.Build(library));

        // Midpoint t = 2.0s (Linear from kf_start -> kf_end)
        var mid = compiled.Evaluate(2.0f).Environment;
        Assert.Equal(1.2f, mid.Exposure, precision: 2);
        Assert.Equal(0.5f, mid.GlowIntensity, precision: 2);
        Assert.Equal(0.4f, mid.VignetteIntensity, precision: 2);
        Assert.Equal(0.14f, mid.DofBlurAmount, precision: 2);
        Assert.Equal(4.0f, mid.DofFocusDistanceOverride!.Value, precision: 2);
        Assert.Equal(0.6f, mid.LutIntensity, precision: 2);
        Assert.True(mid.DofEnabledOverride);
        Assert.Equal(BuiltInLutPresetId.KodakWarmFilm, mid.LutPreset);

        // At t = 4.0s DOF flips off
        var end = compiled.Evaluate(4.0f).Environment;
        Assert.False(end.DofEnabledOverride);
        Assert.Equal(1.6f, end.Exposure, precision: 2);

        // Undo removes kf_end and restores constant kf_start curve
        Assert.True(history.Undo());
        Assert.Single(project.EnvironmentTrack.PostFx.Keyframes);
        var afterUndo = TimelineCompiler.Compile(project, library, CompatibilityGraph.Build(library)).Evaluate(4.0f).Environment;
        Assert.Equal(0.8f, afterUndo.Exposure, precision: 2);

        // Redo restores kf_end
        Assert.True(history.Redo());
        Assert.Equal(2, project.EnvironmentTrack.PostFx.Keyframes.Count);
    }

    [Fact]
    public void CustomCubeLut_BundlesInMrenderArchive_IndexesInInventory_AndFlowsToCyclesSidecar()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mr_lut_pkg_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var lutPath = Path.Combine(tempDir, "studio_grade.cube");
            File.WriteAllText(lutPath, """
                TITLE "Studio Test Grade"
                LUT_3D_SIZE 2
                0 0 0
                1 0 0
                0 1 0
                1 1 0
                0 0 1
                1 0 1
                0 1 1
                1 1 1
                """);

            var project = new SceneProject("lut_pkg", "LUT Package Scene", 30);
            project.SetEnvironmentTrack(project.EnvironmentTrack with
            {
                PostFx = new EnvironmentPostFxSettings
                {
                    LutPreset = BuiltInLutPresetId.CustomCubeFile,
                    LutFilePath = lutPath,
                    LutIntensity = 0.85f,
                    VignetteIntensity = 0.3f
                }
            });

            // 1. ProjectFileInventory indexes the .cube LUT
            var lib = new AnimationLibrary();
            var resolver = new MultiPackAssetResolver();
            var inventory = ProjectFileInventory.Collect(project, lib, resolver);
            Assert.Contains(inventory.Entries, e =>
                e.Category == ProjectFileCategory.Shaders &&
                string.Equals(e.AbsolutePath, lutPath, StringComparison.OrdinalIgnoreCase) &&
                e.Exists);

            // 2. .mrender packaging embeds the .cube LUT and remaps if original is moved/deleted
            var archivePath = Path.Combine(tempDir, "lut_scene.mrender");
            var saveResult = ProjectPackager.SaveToArchive(project, archivePath, lib, resolver);
            Assert.Contains(saveResult.PackageManifest.EmbeddedAssets, a =>
                a.ArchiveEntryPath.Contains("luts/", StringComparison.OrdinalIgnoreCase));

            File.Delete(lutPath);
            var extractDir = Path.Combine(tempDir, "extracted");
            var loaded = ProjectPackager.LoadFromArchive(archivePath, lib, resolver, extractDir);
            Assert.True(loaded.IsSuccess);
            Assert.NotNull(loaded.Project);
            var remappedLut = loaded.Project!.EnvironmentTrack.PostFx.LutFilePath;
            Assert.False(string.IsNullOrWhiteSpace(remappedLut));
            Assert.True(File.Exists(remappedLut), $"Expected remapped LUT to exist at '{remappedLut}'.");
            Assert.NotEqual(lutPath, remappedLut);

            // 3. Sidecar & Cycles script include Post-FX frames and compositor hooks
            var exportDoc = new SceneExportDocument
            {
                SceneName = "LUT Test",
                FramesPerSecond = 24,
                StartTimeSeconds = 0f,
                EndTimeSeconds = 1f,
                FrameTimes = [0f, 0.5f],
                Environment = new ExportEnvironmentMetadata
                {
                    Exposure = 1.2f,
                    GlowIntensity = 0.6f,
                    VignetteIntensity = 0.35f,
                    LutPreset = BuiltInLutPresetId.CustomCubeFile,
                    LutFilePath = remappedLut,
                    LutIntensity = 0.85f
                },
                PostFxFrames =
                [
                    new ExportPostFxFrameSample(0f, 1.0f, 0.2f, 0.95f, 0.1f, 0.48f, 0.06f, 0.5f),
                    new ExportPostFxFrameSample(0.5f, 1.5f, 0.7f, 0.95f, 0.4f, 0.48f, 0.14f, 0.9f)
                ]
            };

            var manifest = SceneExportSidecarWriter.BuildManifest(exportDoc, new Scene3DExportSettings
            {
                OutputPath = Path.Combine(tempDir, "scene.glb"),
                Format = Scene3DExportFormat.Glb
            });
            Assert.Equal(2, manifest.PostFxFrames.Count);
            Assert.Equal(1.5f, manifest.PostFxFrames[1].Exposure, precision: 2);
            Assert.Equal(0.4f, manifest.PostFxFrames[1].VignetteIntensity, precision: 2);

            var cyclesScript = BlenderCyclesBridge.BuildRenderScript(
                new RenderExportSettings
                {
                    OutputPath = Path.Combine(tempDir, "out.mp4"),
                    OutputKind = RenderOutputKind.Mp4Video,
                    RenderEngine = RenderEngineKind.BlenderCycles
                },
                new CyclesRenderSettings());
            Assert.Contains("post_fx_frames", cyclesScript);
            Assert.Contains("CompositorNodeGlare", cyclesScript);
            Assert.Contains("CompositorNodeEllipseMask", cyclesScript);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
