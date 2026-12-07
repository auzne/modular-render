using System;
using System.IO;
using System.Threading.Tasks;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Export;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class ExportPipelineTests
{
    [Fact]
    public void RenderExportPlanner_BuildsExactDeterministicScheduleAndSequencePaths()
    {
        var settings = new RenderExportSettings
        {
            OutputPath = Path.Combine("renders", "shot_a.exr"),
            OutputKind = RenderOutputKind.ExrSequence,
            Width = 1920,
            Height = 1080,
            FramesPerSecond = 24,
            StartTimeSeconds = 1.0f,
            EndTimeSeconds = 2.0f
        };

        Assert.Empty(settings.Validate());
        var schedule = RenderExportPlanner.BuildFrameSchedule(5.0f, settings);
        Assert.Equal(24, schedule.Count);
        Assert.Equal(0, schedule[0].FrameIndex);
        Assert.Equal(1, schedule[0].FrameNumberOneBased);
        Assert.Equal(1.0f, schedule[0].TimeSeconds, precision: 4);
        Assert.Equal(1.0f + (23f / 24f), schedule[^1].TimeSeconds, precision: 4);

        Assert.Equal(Path.Combine("renders", "shot_a_000001.exr"), settings.ResolveSequenceFramePath(1));
        Assert.Equal(Path.Combine("renders", "shot_a_000024.exr"), settings.ResolveSequenceFramePath(24));

        // Directory output path produces frame_000001.png
        var pngSettings = settings with
        {
            OutputPath = Path.Combine("renders", "png_out"),
            OutputKind = RenderOutputKind.PngSequence
        };
        Assert.Equal(Path.Combine("renders", "png_out", "frame_000001.png"), pngSettings.ResolveSequenceFramePath(1));

        // Zero-duration timeline still produces 1 deterministic still frame.
        var still = RenderExportPlanner.BuildFrameSchedule(0f, pngSettings);
        Assert.Single(still);
        Assert.Equal(0f, still[0].TimeSeconds, precision: 4);
    }

    [Fact]
    public void FfmpegCliVideoEncoder_BuildsSafeArgumentsForMp4WebMAndMkv()
    {
        var mp4Args = FfmpegCliVideoEncoder.BuildArguments(new VideoExportSettings(
            OutputPath: "out/my scene.mp4",
            Width: 1280,
            Height: 720,
            FramesPerSecond: 30,
            ContainerFormat: "mp4",
            VideoCodec: "libx264",
            Crf: 18,
            AudioInputPath: "audio/score.ogg",
            AudioCodec: "aac"));

        Assert.Contains("rawvideo", mp4Args);
        Assert.Contains("rgba", mp4Args);
        Assert.Contains("1280x720", mp4Args);
        Assert.Contains("pipe:0", mp4Args);
        Assert.Contains("+faststart", mp4Args);
        Assert.Contains("aac", mp4Args);
        Assert.Equal("out/my scene.mp4", mp4Args[^1]);

        var webmArgs = FfmpegCliVideoEncoder.BuildArguments(new VideoExportSettings(
            OutputPath: "out/preview.webm",
            Width: 640,
            Height: 360,
            FramesPerSecond: 24,
            ContainerFormat: "webm",
            VideoCodec: "libvpx-vp9",
            Crf: 28,
            AudioInputPath: "audio/vo.wav",
            AudioCodec: "libopus"));

        Assert.Contains("libvpx-vp9", webmArgs);
        Assert.Contains("-b:v", webmArgs);
        Assert.Contains("libopus", webmArgs);
        Assert.DoesNotContain("+faststart", webmArgs);
    }

    [Fact]
    public async Task FfmpegCliVideoEncoder_PipesRawRgbaFramesToValidMp4AndMkvWhenFfmpegAvailable()
    {
        var ffmpegPath = FfmpegCliVideoEncoder.DiscoverFfmpegPath();
        if (ffmpegPath is null)
            return; // Gracefully pass on build environments without FFmpeg installed.

        var tempDir = Path.Combine(Path.GetTempPath(), $"mr_ffmpeg_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            const int width = 64;
            const int height = 48;
            var frameBuffer = new byte[width * height * 4];

            foreach (var (ext, container) in new[] { (".mp4", "mp4"), (".mkv", "mkv") })
            {
                var outPath = Path.Combine(tempDir, $"pipe_test{ext}");
                await using var encoder = new FfmpegCliVideoEncoder(ffmpegPath);
                await encoder.BeginAsync(new VideoExportSettings(
                    OutputPath: outPath,
                    Width: width,
                    Height: height,
                    FramesPerSecond: 24,
                    ContainerFormat: container,
                    VideoCodec: "libx264",
                    Crf: 24));

                for (var f = 0; f < 6; f++)
                {
                    // Synthesize simple deterministic color ramp per frame
                    for (var i = 0; i < frameBuffer.Length; i += 4)
                    {
                        frameBuffer[i] = (byte)(40 + (f * 30));
                        frameBuffer[i + 1] = 120;
                        frameBuffer[i + 2] = 200;
                        frameBuffer[i + 3] = 255;
                    }

                    await encoder.WriteRgbaFrameAsync(frameBuffer);
                }

                await encoder.FinishAsync();

                Assert.Equal(6, encoder.FramesWritten);
                Assert.True(File.Exists(outPath));
                Assert.True(new FileInfo(outPath).Length > 256, $"Expected non-empty encoded {ext} video.");
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void CliRenderArguments_ParsesInterleavedGodotFlagsAndValidatesOptions()
    {
        // No --render flag -> interactive mode
        var interactive = CliRenderArguments.Parse(["--headless", "--path", "src/ModularRender.App"]);
        Assert.False(interactive.IsRenderCommand);
        Assert.Null(interactive.Request);

        // Valid CLI batch render command with interleaved Godot flags
        var parsed = CliRenderArguments.Parse(
        [
            "--headless",
            "--path", "src/ModularRender.App",
            "--render", "/tmp/demo.mrender",
            "--out=/tmp/render.webm",
            "--fps", "24",
            "--width", "1280",
            "--height", "720",
            "--start", "0.5",
            "--end", "3.5",
            "--crf", "22",
            "--lookbook", "anime_cel"
        ]);

        Assert.True(parsed.IsValid, string.Join("; ", parsed.Errors));
        Assert.NotNull(parsed.Request);
        Assert.Equal("/tmp/demo.mrender", parsed.Request.ProjectArchivePath);
        Assert.Equal(RenderOutputKind.WebMVideo, parsed.Request.Settings.OutputKind);
        Assert.Equal(24, parsed.Request.Settings.FramesPerSecond);
        Assert.Equal(1280, parsed.Request.Settings.Width);
        Assert.Equal(720, parsed.Request.Settings.Height);
        Assert.Equal(0.5f, parsed.Request.Settings.StartTimeSeconds, precision: 4);
        Assert.Equal(3.5f, parsed.Request.Settings.EndTimeSeconds);
        Assert.Equal(LookbookPresetId.AnimeCelInkOutlines, parsed.Request.Settings.LookbookOverride);

        // Invalid odd dimensions for video + unknown lookbook + missing --out
        var invalid = CliRenderArguments.Parse(["--render", "scene.mrender", "--width", "641", "--lookbook", "bogus"]);
        Assert.True(invalid.IsRenderCommand);
        Assert.False(invalid.IsValid);
        Assert.True(invalid.Errors.Count >= 3);
    }

    [Fact]
    public void FfmpegCliVideoEncoder_DiscoverFfmpegPath_ResolvesConfiguredDirectoryAndFile()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mr_ffmpeg_disc_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var exeName = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
            var fakeBin = Path.Combine(tempDir, exeName);
            File.WriteAllBytes(fakeBin, [0x01, 0x02]);

            Assert.Equal(Path.GetFullPath(fakeBin), FfmpegCliVideoEncoder.DiscoverFfmpegPath(tempDir));
            Assert.Equal(Path.GetFullPath(fakeBin), FfmpegCliVideoEncoder.DiscoverFfmpegPath(fakeBin));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
