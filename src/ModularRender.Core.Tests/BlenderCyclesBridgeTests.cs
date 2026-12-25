using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Export;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class BlenderCyclesBridgeTests
{
    private static byte[] CreateValidRgbPng(int width, int height, byte r, byte g, byte b)
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 2; // RGB
        WritePngChunk(ms, "IHDR"u8, ihdr);

        using var rawScanlines = new MemoryStream();
        for (var y = 0; y < height; y++)
        {
            rawScanlines.WriteByte(0); // filter type None
            for (var x = 0; x < width; x++)
            {
                rawScanlines.WriteByte(r);
                rawScanlines.WriteByte(g);
                rawScanlines.WriteByte(b);
            }
        }

        using var idatStream = new MemoryStream();
        using (var zlib = new ZLibStream(idatStream, CompressionLevel.Fastest, leaveOpen: true))
            zlib.Write(rawScanlines.ToArray());
        WritePngChunk(ms, "IDAT"u8, idatStream.ToArray());
        WritePngChunk(ms, "IEND"u8, []);
        return ms.ToArray();
    }

    private static void WritePngChunk(Stream output, ReadOnlySpan<byte> type, byte[] data)
    {
        Span<byte> lenBuf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lenBuf, data.Length);
        output.Write(lenBuf);
        output.Write(type);
        output.Write(data);

        var crc = ComputeCrc32(type, data);
        Span<byte> crcBuf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBuf, crc);
        output.Write(crcBuf);
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> type, byte[] data)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (var bt in type)
            crc = UpdateCrcByte(crc, bt);
        foreach (var bt in data)
            crc = UpdateCrcByte(crc, bt);
        return crc ^ 0xFFFFFFFFu;

        static uint UpdateCrcByte(uint current, byte b)
        {
            current ^= b;
            for (var i = 0; i < 8; i++)
                current = (current & 1u) != 0 ? (current >> 1) ^ 0xEDB88320u : current >> 1;
            return current;
        }
    }

    [Fact]
    public void CyclesRenderSettings_PresetsAndValidation_WorkDeterministically()
    {
        var draft = CyclesRenderSettings.FromPreset(CyclesQualityPreset.DraftPreview);
        var balanced = CyclesRenderSettings.FromPreset(CyclesQualityPreset.Balanced);
        var cinematic = CyclesRenderSettings.FromPreset(CyclesQualityPreset.Cinematic);

        Assert.Equal(32, draft.Samples);
        Assert.Equal(4, draft.MaxBounces);
        Assert.Empty(draft.Validate());

        Assert.Equal(96, balanced.Samples);
        Assert.Equal(8, balanced.MaxBounces);
        Assert.Empty(balanced.Validate());

        Assert.Equal(256, cinematic.Samples);
        Assert.Equal(12, cinematic.MaxBounces);
        Assert.Empty(cinematic.Validate());

        var invalid = new CyclesRenderSettings
        {
            Samples = 0,
            AdaptiveThreshold = -0.1f,
            MaxBounces = 99,
            DofFStop = 0f,
            MotionBlurShutter = 3.0f
        };
        var errors = invalid.Validate();
        Assert.True(errors.Count >= 5);
    }

    [Fact]
    public void CliRenderArguments_ParsesCyclesFlagsAndValidatesErrors()
    {
        var parsed = CliRenderArguments.Parse([
            "--headless",
            "--render", "demo",
            "--out", "/tmp/cinematic.mp4",
            "--engine", "cycles",
            "--cycles-preset", "cinematic",
            "--samples", "128",
            "--max-bounces", "10",
            "--cycles-device", "optix",
            "--denoiser", "optix",
            "--color-management", "agx",
            "--transparent-bg",
            "--motion-blur",
            "--keep-staging",
            "--save-blend", "/tmp/scene_debug.blend",
            "--blender", "/opt/blender/blender",
            "--width", "1920",
            "--height", "1080",
            "--fps", "24",
            "--lookbook", "golden_hour"
        ]);

        Assert.True(parsed.IsValid, string.Join("; ", parsed.Errors));
        Assert.NotNull(parsed.Request);
        var s = parsed.Request!.Settings;
        Assert.Equal(RenderEngineKind.BlenderCycles, s.RenderEngine);
        Assert.Equal(LookbookPresetId.GoldenHourRim, s.LookbookOverride);
        Assert.NotNull(s.CyclesSettings);
        Assert.Equal(CyclesQualityPreset.Custom, s.CyclesSettings!.QualityPreset);
        Assert.Equal(128, s.CyclesSettings.Samples);
        Assert.Equal(10, s.CyclesSettings.MaxBounces);
        Assert.Equal(CyclesDevicePreference.OptiX, s.CyclesSettings.Device);
        Assert.Equal(CyclesDenoiserMode.OptiX, s.CyclesSettings.Denoiser);
        Assert.Equal(CyclesColorManagementMode.AgX, s.CyclesSettings.ColorManagement);
        Assert.True(s.CyclesSettings.UseTransparentBackground);
        Assert.True(s.CyclesSettings.UseMotionBlur);
        Assert.True(s.CyclesSettings.KeepIntermediateFiles);
        Assert.Equal("/tmp/scene_debug.blend", s.CyclesSettings.SaveBlendFilePath);
        Assert.Equal("/opt/blender/blender", s.CyclesSettings.BlenderExecutablePath);

        var bad = CliRenderArguments.Parse([
            "--render", "demo",
            "--out", "/tmp/out.mp4",
            "--engine", "cycles",
            "--cycles-device", "quantum",
            "--denoiser", "magic",
            "--samples", "-5"
        ]);
        Assert.True(bad.IsRenderCommand);
        Assert.False(bad.IsValid);
        Assert.True(bad.Errors.Count >= 3);
    }

    [Fact]
    public void BuildRenderScript_GeneratesValidPythonCoveringExrAndPngModes()
    {
        var exrRenderSettings = new RenderExportSettings
        {
            OutputPath = "/tmp/out/shot.exr",
            OutputKind = RenderOutputKind.ExrSequence,
            Width = 1920,
            Height = 1080,
            FramesPerSecond = 24,
            RenderEngine = RenderEngineKind.BlenderCycles
        };

        var cycles = new CyclesRenderSettings
        {
            Samples = 128,
            MaxBounces = 10,
            Device = CyclesDevicePreference.AutoGpu,
            Denoiser = CyclesDenoiserMode.OpenImageDenoise,
            ColorManagement = CyclesColorManagementMode.AgX,
            UseTransparentBackground = true,
            UseMotionBlur = true,
            UseDepthOfField = true
        };

        var exrConfig = BlenderCyclesBridge.BuildRenderConfig(exrRenderSettings, cycles, "shot_");
        Assert.Equal(1920, exrConfig.Width);
        Assert.Equal(1080, exrConfig.Height);
        Assert.Equal(24, exrConfig.Fps);
        Assert.Equal(128, exrConfig.Samples);
        Assert.Equal(10, exrConfig.MaxBounces);
        Assert.True(exrConfig.TransparentBackground);
        Assert.True(exrConfig.UseMotionBlur);
        Assert.True(exrConfig.UseDepthOfField);
        Assert.Equal("OPEN_EXR", exrConfig.OutputFormat);
        Assert.Equal("AgX", exrConfig.ColorManagement);
        Assert.Equal("OPENIMAGEDENOISE", exrConfig.Denoiser);
        Assert.Equal("FAST", exrConfig.DenoisingPrefilter);
        Assert.Equal("shot_", exrConfig.OutputFilenamePrefix);

        var exrScript = BlenderCyclesBridge.BuildRenderScript(exrRenderSettings, cycles, "shot_");
        Assert.Contains("scene.render.engine = \"CYCLES\"", exrScript);
        Assert.Contains("bpy.ops.import_scene.gltf(filepath=input_glb)", exrScript);
        Assert.Contains("bpy.ops.wm.save_as_mainfile(filepath=save_blend_path)", exrScript);
        Assert.Contains(BlenderCyclesBridge.FrameMarkerPrefix, exrScript);
        Assert.Contains(BlenderCyclesBridge.DeviceMarkerPrefix, exrScript);
        Assert.Contains("OPEN_EXR", exrScript);
        Assert.Contains("use_persistent_data = True", exrScript);
        Assert.Contains("denoising_use_gpu = resolved_device != \"CPU\"", exrScript);
        Assert.Contains("use_auto_tile = False", exrScript);

        var pngRenderSettings = exrRenderSettings with
        {
            OutputPath = "/tmp/out/movie.mp4",
            OutputKind = RenderOutputKind.Mp4Video
        };
        var pngConfig = BlenderCyclesBridge.BuildRenderConfig(
            pngRenderSettings,
            cycles with { Denoiser = CyclesDenoiserMode.None, ColorManagement = CyclesColorManagementMode.Filmic, Samples = 256 },
            "frame_");
        Assert.Equal("PNG", pngConfig.OutputFormat);
        Assert.Equal(0, pngConfig.PngCompression);
        Assert.Equal("NONE", pngConfig.Denoiser);
        Assert.Equal("Filmic", pngConfig.ColorManagement);
        Assert.Equal("ACCURATE", pngConfig.DenoisingPrefilter);

        var pngSeqConfig = BlenderCyclesBridge.BuildRenderConfig(
            pngRenderSettings with { OutputKind = RenderOutputKind.PngSequence, OutputPath = "/tmp/out/shot.png" },
            cycles,
            "shot_");
        Assert.Equal("PNG", pngSeqConfig.OutputFormat);
        Assert.Equal(15, pngSeqConfig.PngCompression);

        // Verify syntax with python3 -m py_compile when python3 is present on the host.
        var tempPy = Path.Combine(Path.GetTempPath(), $"mr_cycles_syntax_{Guid.NewGuid():N}.py");
        try
        {
            File.WriteAllText(tempPy, exrScript);
            if (TryRunPythonSyntaxCheck(tempPy, out var pyError))
                Assert.True(string.IsNullOrEmpty(pyError), $"Generated Cycles Python script has syntax error: {pyError}");
        }
        finally
        {
            if (File.Exists(tempPy))
                File.Delete(tempPy);
        }
    }

    [Fact]
    public void CapabilitiesProbe_BuildsValidPythonAndFiltersGpuBackendsAndOptiXDenoiser()
    {
        var probeScript = BlenderCyclesBridge.BuildCapabilitiesProbeScript();
        Assert.Contains(BlenderCyclesBridge.CapabilitiesMarkerPrefix, probeScript);
        Assert.Contains("refresh_devices", probeScript);

        var tempPy = Path.Combine(Path.GetTempPath(), $"mr_cycles_probe_syntax_{Guid.NewGuid():N}.py");
        try
        {
            File.WriteAllText(tempPy, probeScript);
            if (TryRunPythonSyntaxCheck(tempPy, out var pyError))
                Assert.True(string.IsNullOrEmpty(pyError), $"Probe script syntax error: {pyError}");
        }
        finally
        {
            if (File.Exists(tempPy))
                File.Delete(tempPy);
        }

        // AMD HIP-only machine: must expose HIP & CPU, and NOT expose OptiX / CUDA / OptiX denoiser.
        const string amdStdout = """
            Blender 4.3.2
            [MR_CYCLES_CAPS] {"version": "Blender 4.3.2", "backends": {"HIP": ["AMD Radeon RX 7800 XT"]}}
            """;
        var amdCaps = BlenderCyclesBridge.ParseCapabilitiesProbeOutput("/usr/bin/blender", amdStdout);
        Assert.Equal("Blender 4.3.2", amdCaps.BlenderVersion);
        Assert.True(amdCaps.HasAnyGpu);
        Assert.True(amdCaps.SupportsBackend(CyclesDevicePreference.AutoGpu));
        Assert.True(amdCaps.SupportsBackend(CyclesDevicePreference.Cpu));
        Assert.True(amdCaps.SupportsBackend(CyclesDevicePreference.Hip));
        Assert.False(amdCaps.SupportsBackend(CyclesDevicePreference.OptiX));
        Assert.False(amdCaps.SupportsBackend(CyclesDevicePreference.Cuda));
        Assert.False(amdCaps.SupportsOptiXDenoiser);
        Assert.Contains("HIP (AMD Radeon RX 7800 XT)", amdCaps.FormatSummary());

        // NVIDIA RTX machine: exposes OptiX, CUDA, and OptiX denoiser.
        const string nvStdout = """
            [MR_CYCLES_CAPS] {"version": "Blender 4.3.2", "backends": {"OPTIX": ["NVIDIA GeForce RTX 4080"], "CUDA": ["NVIDIA GeForce RTX 4080"]}}
            """;
        var nvCaps = BlenderCyclesBridge.ParseCapabilitiesProbeOutput("/usr/bin/blender", nvStdout);
        Assert.True(nvCaps.SupportsOptiXDenoiser);
        Assert.True(nvCaps.SupportsBackend(CyclesDevicePreference.OptiX));
        Assert.True(nvCaps.SupportsBackend(CyclesDevicePreference.Cuda));
        Assert.False(nvCaps.SupportsBackend(CyclesDevicePreference.Hip));
    }

    [Fact]
    public void TryParseProgressLine_ParsesMarkersAndNativeCyclesStdout()
    {
        var completed = 0;
        string? device = null;

        Assert.True(BlenderCyclesBridge.TryParseProgressLine(
            "[MR_CYCLES_DEVICE] OPTIX",
            totalFrames: 30,
            totalSamples: 96,
            ref completed,
            ref device,
            out var devEv));
        Assert.Equal("OPTIX", device);
        Assert.Equal("OPTIX", devEv.ResolvedDevice);

        Assert.True(BlenderCyclesBridge.TryParseProgressLine(
            "Fra:4 Mem:215.32M (Peak 240.00M) | Time:00:03.12 | Remaining:00:06.10 | Mem:104.2M | Scene, ViewLayer | Sample 48/96",
            totalFrames: 30,
            totalSamples: 96,
            ref completed,
            ref device,
            out var sampleEv));
        Assert.Equal(4, sampleEv.CurrentFrame);
        Assert.Equal(48, sampleEv.CurrentSample);
        Assert.Equal(96, sampleEv.TotalSamples);
        Assert.Equal(3, sampleEv.CompletedFrames);

        Assert.True(BlenderCyclesBridge.TryParseProgressLine(
            "[MR_CYCLES_FRAME] 4/30",
            totalFrames: 30,
            totalSamples: 96,
            ref completed,
            ref device,
            out var frameEv));
        Assert.Equal(4, completed);
        Assert.Equal(4, frameEv.CompletedFrames);
        Assert.Equal(30, frameEv.TotalFrames);

        Assert.False(BlenderCyclesBridge.TryParseProgressLine(
            "Read blend: /tmp/scene.blend",
            totalFrames: 30,
            totalSamples: 96,
            ref completed,
            ref device,
            out _));
    }

    [Fact]
    public void ResolveSequenceOutputDirectoryAndPrefix_MatchesResolveSequenceFramePath()
    {
        var expectedDir = Path.Combine(Path.GetTempPath(), "renders");
        var settings = new RenderExportSettings
        {
            OutputPath = Path.Combine(expectedDir, "hero_shot.exr"),
            OutputKind = RenderOutputKind.ExrSequence
        };

        var (dir, prefix) = BlenderCyclesBridge.ResolveSequenceOutputDirectoryAndPrefix(settings);
        Assert.Equal(expectedDir, dir);
        Assert.Equal("hero_shot_", prefix);
        Assert.Equal(
            Path.Combine(dir, $"{prefix}000001.exr"),
            settings.ResolveSequenceFramePath(1));
    }

    [Fact]
    public async Task RenderFramesAsync_ReturnsClearErrorWhenBlenderBinaryIsMissing()
    {
        var settings = new RenderExportSettings
        {
            OutputPath = "/tmp/out.mp4",
            OutputKind = RenderOutputKind.Mp4Video,
            RenderEngine = RenderEngineKind.BlenderCycles
        };
        var cycles = new CyclesRenderSettings
        {
            BlenderExecutablePath = "/nonexistent/path/to/blender_missing"
        };

        // Only run the missing-binary assertion when Blender is not globally installed on PATH
        // (since DiscoverBlenderPath falls back to PATH when the explicit override doesn't exist).
        if (BlenderCliExporter.DiscoverBlenderPath() is null)
        {
            var result = await BlenderCyclesBridge.RenderFramesAsync(
                "/tmp/missing.glb",
                "/tmp/missing.mrscene.json",
                "/tmp/frames",
                "frame_",
                10,
                settings,
                cycles);
            Assert.False(result.Succeeded);
            Assert.False(result.Cancelled);
            Assert.Contains("Blender executable was not found", result.ErrorMessage);
        }
    }

    [Fact]
    public async Task FfmpegImageSequenceEncoding_BuildsArgumentsAndEncodesRealPngSequenceToMp4()
    {
        var videoSettings = new VideoExportSettings(
            OutputPath: "/tmp/cycles_test.mp4",
            Width: 16,
            Height: 16,
            FramesPerSecond: 24,
            ContainerFormat: "mp4",
            VideoCodec: "libx264",
            Crf: 20,
            AudioInputPath: "/tmp/dialogue.wav",
            AudioCodec: "aac");

        var args = FfmpegCliVideoEncoder.BuildImageSequenceArguments("/tmp/frames/frame_%06d.png", videoSettings, startNumber: 1);
        Assert.Contains("-framerate", args);
        Assert.Contains("24", args);
        Assert.Contains("-start_number", args);
        Assert.Contains("/tmp/frames/frame_%06d.png", args);
        Assert.Contains("libx264", args);
        Assert.Contains("-movflags", args);
        Assert.Contains("+faststart", args);
        Assert.Contains("/tmp/dialogue.wav", args);
        Assert.Contains("aac", args);

        var ffmpegPath = FfmpegCliVideoEncoder.DiscoverFfmpegPath();
        if (string.IsNullOrWhiteSpace(ffmpegPath))
            return;

        var tempDir = Path.Combine(Path.GetTempPath(), $"mr_cycles_seq_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var pngFrame1 = CreateValidRgbPng(16, 16, 64, 140, 220);
            var pngFrame2 = CreateValidRgbPng(16, 16, 220, 120, 64);
            await File.WriteAllBytesAsync(Path.Combine(tempDir, "frame_000001.png"), pngFrame1);
            await File.WriteAllBytesAsync(Path.Combine(tempDir, "frame_000002.png"), pngFrame2);

            var outMp4 = Path.Combine(tempDir, "assembled.mp4");
            var liveSettings = new VideoExportSettings(
                OutputPath: outMp4,
                Width: 16,
                Height: 16,
                FramesPerSecond: 24,
                ContainerFormat: "mp4",
                VideoCodec: "libx264",
                Crf: 23);

            var (resolvedPath, resolvedCodec) = await FfmpegCliVideoEncoder.EncodeImageSequenceAsync(
                Path.Combine(tempDir, "frame_%06d.png"),
                liveSettings,
                ffmpegPath,
                startNumber: 1);

            Assert.Equal(ffmpegPath, resolvedPath);
            Assert.Equal("libx264", resolvedCodec);
            Assert.True(File.Exists(outMp4));
            Assert.True(new FileInfo(outMp4).Length > 256);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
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
