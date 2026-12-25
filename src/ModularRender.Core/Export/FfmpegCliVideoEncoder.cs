using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ModularRender.Core.Abstractions;

namespace ModularRender.Core.Export;

/// <summary>
/// Cross-platform <see cref="IVideoEncoder"/> backed by FFmpeg CLI raw-frame piping over <c>stdin</c>
/// (zero temporary image files written to disk). Supports <c>MP4</c> (H.264/H.265), <c>WebM</c> (VP9/AV1),
/// and <c>MKV</c> containers with optional audio track muxing.
/// </summary>
public sealed class FfmpegCliVideoEncoder : IVideoEncoder
{
    private readonly string? _configuredFfmpegPath;
    private readonly StringBuilder _stderrBuffer = new();

    private Process? _process;
    private VideoExportSettings? _settings;
    private int _expectedFrameBytes;
    private bool _finished;
    private bool _disposed;

    public FfmpegCliVideoEncoder(string? ffmpegExecutablePath = null)
    {
        _configuredFfmpegPath = ffmpegExecutablePath;
    }

    public int FramesWritten { get; private set; }
    public string? ResolvedExecutablePath { get; private set; }
    public string? ResolvedVideoCodec { get; private set; }

    /// <summary>
    /// Locates the FFmpeg executable via explicit configuration, <c>MODULAR_RENDER_FFMPEG</c> env var,
    /// or cross-platform <c>PATH</c> discovery (Linux, Windows, macOS).
    /// </summary>
    public static string? DiscoverFfmpegPath(string? configuredPath = null)
    {
        var exeName = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";

        static string? ResolveConfigured(string? raw, string binaryName)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;

            var trimmed = raw.Trim().Trim('"');
            if (File.Exists(trimmed))
                return Path.GetFullPath(trimmed);

            if (Directory.Exists(trimmed))
            {
                var nested = Path.Combine(trimmed, binaryName);
                if (File.Exists(nested))
                    return Path.GetFullPath(nested);
            }

            return null;
        }

        if (ResolveConfigured(configuredPath, exeName) is string explicitPath)
            return explicitPath;

        if (ResolveConfigured(Environment.GetEnvironmentVariable("MODULAR_RENDER_FFMPEG"), exeName) is string envResolved)
            return envResolved;

        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (var rawDir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                var dir = rawDir.Trim().Trim('"');
                if (string.IsNullOrEmpty(dir))
                    continue;

                var candidate = Path.Combine(dir, exeName);
                if (File.Exists(candidate))
                    return candidate;
            }
        }

        // Common macOS Homebrew & MacPorts fallback locations when launched from GUI .app bundles without shell PATH.
        if (OperatingSystem.IsMacOS())
        {
            string[] macCandidates = ["/opt/homebrew/bin/ffmpeg", "/usr/local/bin/ffmpeg", "/opt/local/bin/ffmpeg"];
            foreach (var c in macCandidates)
            {
                if (File.Exists(c))
                    return c;
            }
        }

        return null;
    }

    /// <summary>
    /// Builds safe, argument-list-ready FFmpeg CLI arguments for raw RGBA stdin piping across both
    /// CPU software codecs (<c>libx264</c>, <c>libx265</c>, <c>libvpx-vp9</c>) and GPU hardware encoders
    /// (<c>*_nvenc</c>, <c>*_vaapi</c>, <c>*_amf</c>, <c>*_qsv</c>, <c>*_videotoolbox</c>).
    /// </summary>
    public static IReadOnlyList<string> BuildArguments(VideoExportSettings settings, string? vaapiDevicePath = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var inputPixFmt = settings.PixelFormat == VideoPixelFormat.RgbaHalf ? "rgba64le" : "rgba";
        var container = (settings.ContainerFormat ?? "mp4").Trim().ToLowerInvariant();
        var videoCodec = string.IsNullOrWhiteSpace(settings.VideoCodec)
            ? (container == "webm" ? "libvpx-vp9" : "libx264")
            : settings.VideoCodec.Trim();
        var codecLower = videoCodec.ToLowerInvariant();
        var clampedCrf = Math.Clamp(settings.Crf, 0, 51);
        var crfStr = clampedCrf.ToString(CultureInfo.InvariantCulture);

        var isNvenc = codecLower.EndsWith("_nvenc", StringComparison.Ordinal);
        var isVaapi = codecLower.EndsWith("_vaapi", StringComparison.Ordinal);
        var isAmf = codecLower.EndsWith("_amf", StringComparison.Ordinal);
        var isQsv = codecLower.EndsWith("_qsv", StringComparison.Ordinal);
        var isVideoToolbox = codecLower.EndsWith("_videotoolbox", StringComparison.Ordinal);

        var args = new List<string>
        {
            "-y",
            "-hide_banner",
            "-loglevel", "error"
        };

        if (isVaapi)
        {
            var device = string.IsNullOrWhiteSpace(vaapiDevicePath)
                ? (FfmpegHardwareEncoders.DiscoverVaapiDevicePath() ?? "/dev/dri/renderD128")
                : vaapiDevicePath.Trim();
            args.Add("-vaapi_device");
            args.Add(device);
        }

        args.Add("-f");
        args.Add("rawvideo");
        args.Add("-pix_fmt");
        args.Add(inputPixFmt);
        args.Add("-s:v");
        args.Add(string.Create(CultureInfo.InvariantCulture, $"{settings.Width}x{settings.Height}"));
        args.Add("-r");
        args.Add(settings.FramesPerSecond.ToString(CultureInfo.InvariantCulture));
        args.Add("-i");
        args.Add("pipe:0");

        AppendOutputEncodingArguments(args, settings, container, videoCodec, codecLower, crfStr, clampedCrf, isNvenc, isVaapi, isAmf, isQsv, isVideoToolbox);
        return args;
    }

    /// <summary>
    /// Builds FFmpeg CLI arguments to encode a numbered image sequence (e.g. <c>frame_%06d.png</c> rendered
    /// by headless Blender Cycles) into <c>MP4</c>/<c>WebM</c>/<c>MKV</c> using the same CPU/GPU hardware
    /// encoder settings and optional audio muxing.
    /// </summary>
    public static IReadOnlyList<string> BuildImageSequenceArguments(
        string inputPatternPath,
        VideoExportSettings settings,
        int startNumber = 1,
        string? vaapiDevicePath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPatternPath);
        ArgumentNullException.ThrowIfNull(settings);

        var container = (settings.ContainerFormat ?? "mp4").Trim().ToLowerInvariant();
        var videoCodec = string.IsNullOrWhiteSpace(settings.VideoCodec)
            ? (container == "webm" ? "libvpx-vp9" : "libx264")
            : settings.VideoCodec.Trim();
        var codecLower = videoCodec.ToLowerInvariant();
        var clampedCrf = Math.Clamp(settings.Crf, 0, 51);
        var crfStr = clampedCrf.ToString(CultureInfo.InvariantCulture);

        var isNvenc = codecLower.EndsWith("_nvenc", StringComparison.Ordinal);
        var isVaapi = codecLower.EndsWith("_vaapi", StringComparison.Ordinal);
        var isAmf = codecLower.EndsWith("_amf", StringComparison.Ordinal);
        var isQsv = codecLower.EndsWith("_qsv", StringComparison.Ordinal);
        var isVideoToolbox = codecLower.EndsWith("_videotoolbox", StringComparison.Ordinal);

        var args = new List<string>
        {
            "-y",
            "-hide_banner",
            "-loglevel", "error"
        };

        if (isVaapi)
        {
            var device = string.IsNullOrWhiteSpace(vaapiDevicePath)
                ? (FfmpegHardwareEncoders.DiscoverVaapiDevicePath() ?? "/dev/dri/renderD128")
                : vaapiDevicePath.Trim();
            args.Add("-vaapi_device");
            args.Add(device);
        }

        args.Add("-framerate");
        args.Add(settings.FramesPerSecond.ToString(CultureInfo.InvariantCulture));
        args.Add("-start_number");
        args.Add(Math.Max(0, startNumber).ToString(CultureInfo.InvariantCulture));
        args.Add("-i");
        args.Add(inputPatternPath);

        AppendOutputEncodingArguments(args, settings, container, videoCodec, codecLower, crfStr, clampedCrf, isNvenc, isVaapi, isAmf, isQsv, isVideoToolbox);
        return args;
    }

    /// <summary>
    /// Encodes a numbered image sequence (e.g. <c>frame_%06d.png</c>) into a video container via FFmpeg.
    /// </summary>
    public static async Task<(string FfmpegPath, string ResolvedCodec)> EncodeImageSequenceAsync(
        string inputPatternPath,
        VideoExportSettings settings,
        string? ffmpegExecutablePath = null,
        int startNumber = 1,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPatternPath);
        ArgumentNullException.ThrowIfNull(settings);

        var ffmpegPath = DiscoverFfmpegPath(ffmpegExecutablePath);
        if (string.IsNullOrWhiteSpace(ffmpegPath))
        {
            throw new FileNotFoundException(
                "FFmpeg executable was not found on PATH or via MODULAR_RENDER_FFMPEG. Install FFmpeg to export video.");
        }

        var outputDir = Path.GetDirectoryName(settings.OutputPath);
        if (!string.IsNullOrEmpty(outputDir))
            Directory.CreateDirectory(outputDir);

        var resolvedCodec = string.IsNullOrWhiteSpace(settings.VideoCodec)
            ? (string.Equals(settings.ContainerFormat, "webm", StringComparison.OrdinalIgnoreCase) ? "libvpx-vp9" : "libx264")
            : settings.VideoCodec.Trim();

        var startInfo = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            UseShellExecute = false,
            RedirectStandardInput = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var arg in BuildImageSequenceArguments(inputPatternPath, settings, startNumber))
            startInfo.ArgumentList.Add(arg);

        using var proc = new Process { StartInfo = startInfo };
        if (!proc.Start())
            throw new InvalidOperationException($"Failed to start FFmpeg process '{ffmpegPath}'.");

        using var cancelReg = cancellationToken.Register(() =>
        {
            try
            {
                if (!proc.HasExited)
                    proc.Kill(entireProcessTree: true);
            }
            catch (Exception)
            {
                // Already exited.
            }
        });

        var stderrTask = proc.StandardError.ReadToEndAsync(CancellationToken.None);
        var stdoutTask = proc.StandardOutput.ReadToEndAsync(CancellationToken.None);
        await proc.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        _ = await stdoutTask.ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"FFmpeg image-sequence encoding exited with code {proc.ExitCode}: {stderr.Trim()}");

        return (ffmpegPath, resolvedCodec);
    }

    private static void AppendOutputEncodingArguments(
        List<string> args,
        VideoExportSettings settings,
        string container,
        string videoCodec,
        string codecLower,
        string crfStr,
        int clampedCrf,
        bool isNvenc,
        bool isVaapi,
        bool isAmf,
        bool isQsv,
        bool isVideoToolbox)
    {
        var hasAudio = !string.IsNullOrWhiteSpace(settings.AudioInputPath);
        if (hasAudio)
        {
            args.Add("-i");
            args.Add(settings.AudioInputPath!);
        }

        if (isVaapi)
        {
            args.Add("-vf");
            args.Add("format=nv12,hwupload");
            args.Add("-c:v");
            args.Add(videoCodec);
            args.Add("-qp");
            args.Add(crfStr);
        }
        else if (isNvenc)
        {
            args.Add("-c:v");
            args.Add(videoCodec);
            args.Add("-preset");
            args.Add("p4");
            args.Add("-rc");
            args.Add("vbr");
            args.Add("-cq");
            args.Add(crfStr);
            args.Add("-b:v");
            args.Add("0");
            args.Add("-pix_fmt");
            args.Add("yuv420p");
        }
        else if (isAmf)
        {
            args.Add("-c:v");
            args.Add(videoCodec);
            args.Add("-rc");
            args.Add("cqp");
            args.Add("-qp_i");
            args.Add(crfStr);
            args.Add("-qp_p");
            args.Add(crfStr);
            args.Add("-quality");
            args.Add("balanced");
            args.Add("-pix_fmt");
            args.Add("yuv420p");
        }
        else if (isQsv)
        {
            args.Add("-c:v");
            args.Add(videoCodec);
            args.Add("-global_quality");
            args.Add(crfStr);
            args.Add("-preset");
            args.Add("medium");
            args.Add("-pix_fmt");
            args.Add("nv12");
        }
        else if (isVideoToolbox)
        {
            // VideoToolbox -q:v uses 1..100 where higher means higher quality; invert CRF 0..51 cleanly.
            var vtQuality = Math.Clamp((int)Math.Round(100.0 - (clampedCrf * 1.6)), 20, 100);
            args.Add("-c:v");
            args.Add(videoCodec);
            args.Add("-q:v");
            args.Add(vtQuality.ToString(CultureInfo.InvariantCulture));
            args.Add("-pix_fmt");
            args.Add("yuv420p");
        }
        else
        {
            args.Add("-c:v");
            args.Add(videoCodec);
            args.Add("-crf");
            args.Add(crfStr);

            if (container == "webm" || codecLower.Contains("vpx", StringComparison.Ordinal))
            {
                // Constant-quality CRF mode for libvpx/VP9 requires -b:v 0; -row-mt 1 enables multi-threaded tile encoding.
                args.Add("-b:v");
                args.Add("0");
                args.Add("-row-mt");
                args.Add("1");
            }
            else if (codecLower.Contains("x264", StringComparison.Ordinal) ||
                     codecLower.Contains("x265", StringComparison.Ordinal))
            {
                args.Add("-preset");
                args.Add("medium");
            }

            args.Add("-pix_fmt");
            args.Add("yuv420p");
        }

        if (container == "mp4")
        {
            args.Add("-movflags");
            args.Add("+faststart");
        }

        if (hasAudio)
        {
            var audioCodec = string.IsNullOrWhiteSpace(settings.AudioCodec)
                ? (container == "webm" ? "libopus" : "aac")
                : settings.AudioCodec.Trim();
            args.Add("-c:a");
            args.Add(audioCodec);
            args.Add("-shortest");
        }

        args.Add(settings.OutputPath);
    }

    public ValueTask BeginAsync(VideoExportSettings settings, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(settings);

        if (_process is not null)
            throw new InvalidOperationException("FfmpegCliVideoEncoder session has already started.");

        if (settings.Width <= 0 || settings.Height <= 0 || settings.Width % 2 != 0 || settings.Height % 2 != 0)
            throw new ArgumentException("Video dimensions must be positive even integers.", nameof(settings));

        if (settings.FramesPerSecond <= 0)
            throw new ArgumentOutOfRangeException(nameof(settings), "FramesPerSecond must be > 0.");

        var ffmpegPath = DiscoverFfmpegPath(_configuredFfmpegPath);
        if (string.IsNullOrWhiteSpace(ffmpegPath))
        {
            throw new FileNotFoundException(
                "FFmpeg executable was not found on PATH or via MODULAR_RENDER_FFMPEG. Install FFmpeg to export video.");
        }

        var outputDir = Path.GetDirectoryName(settings.OutputPath);
        if (!string.IsNullOrEmpty(outputDir))
            Directory.CreateDirectory(outputDir);

        var startInfo = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = false,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        foreach (var arg in BuildArguments(settings))
            startInfo.ArgumentList.Add(arg);

        var proc = new Process { StartInfo = startInfo };
        proc.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (_stderrBuffer)
                    _stderrBuffer.AppendLine(e.Data);
            }
        };

        try
        {
            if (!proc.Start())
                throw new InvalidOperationException($"Failed to start FFmpeg process '{ffmpegPath}'.");

            proc.BeginErrorReadLine();
            _expectedFrameBytes = checked(settings.Width * settings.Height * (settings.PixelFormat == VideoPixelFormat.RgbaHalf ? 8 : 4));
        }
        catch
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch (Exception) { }
            proc.Dispose();
            throw;
        }

        _process = proc;
        _settings = settings;
        ResolvedExecutablePath = ffmpegPath;
        ResolvedVideoCodec = string.IsNullOrWhiteSpace(settings.VideoCodec)
            ? (string.Equals(settings.ContainerFormat, "webm", StringComparison.OrdinalIgnoreCase) ? "libvpx-vp9" : "libx264")
            : settings.VideoCodec.Trim();
        FramesWritten = 0;
        _finished = false;

        return ValueTask.CompletedTask;
    }

    public async ValueTask WriteRgbaFrameAsync(ReadOnlyMemory<byte> rgbaFrameData, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_process is null || _settings is null)
            throw new InvalidOperationException("BeginAsync must be called before writing frames.");

        if (_finished)
            throw new InvalidOperationException("Cannot write frames after FinishAsync has been called.");

        if (rgbaFrameData.Length != _expectedFrameBytes)
        {
            throw new ArgumentException(
                $"Expected {_expectedFrameBytes} bytes per frame ({_settings.Width}x{_settings.Height} {_settings.PixelFormat}), received {rgbaFrameData.Length}.",
                nameof(rgbaFrameData));
        }

        if (_process.HasExited)
            throw new IOException($"FFmpeg terminated unexpectedly (exit code {_process.ExitCode}): {GetStderrText()}");

        await _process.StandardInput.BaseStream.WriteAsync(rgbaFrameData, cancellationToken).ConfigureAwait(false);
        FramesWritten++;
    }

    public async ValueTask FinishAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_process is null || _finished)
            return;

        _finished = true;
        try
        {
            await _process.StandardInput.BaseStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            _process.StandardInput.Close();
        }
        catch (IOException)
        {
            // Pipe may already be closed if FFmpeg exited early; surface stderr below.
        }

        await _process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

        var exitCode = _process.ExitCode;
        if (exitCode != 0)
            throw new InvalidOperationException($"FFmpeg exited with code {exitCode}: {GetStderrText()}");
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (_process is not null)
        {
            try
            {
                if (!_process.HasExited)
                {
                    if (!_finished)
                    {
                        try
                        {
                            _process.StandardInput.Close();
                        }
                        catch (IOException)
                        {
                            // Ignore closed pipe during cleanup.
                        }
                    }

                    if (!_process.WaitForExit(1500))
                        _process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
                // Process already exited.
            }
            finally
            {
                _process.Dispose();
                _process = null;
            }
        }

        await Task.CompletedTask.ConfigureAwait(false);
    }

    private string GetStderrText()
    {
        lock (_stderrBuffer)
            return _stderrBuffer.ToString().Trim();
    }
}
