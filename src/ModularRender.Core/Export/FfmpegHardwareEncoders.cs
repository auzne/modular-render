using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace ModularRender.Core.Export;

/// <summary>
/// Video encoder backend preference for FFmpeg exports.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VideoEncoderBackend
{
    /// <summary>
    /// Automatically selects the best hardware GPU encoder verified on this system for the chosen codec
    /// family, falling back smoothly to CPU software encoding (<c>libx264</c> / <c>libx265</c> / <c>libvpx-vp9</c>).
    /// </summary>
    Auto = 0,

    /// <summary>
    /// Forces CPU software encoding (<c>libx264</c>, <c>libx265</c>, <c>libvpx-vp9</c>).
    /// </summary>
    CpuSoftware = 1,

    /// <summary>
    /// NVIDIA NVENC GPU media engine (<c>h264_nvenc</c>, <c>hevc_nvenc</c>).
    /// </summary>
    Nvenc = 2,

    /// <summary>
    /// Linux VA-API GPU encoding for AMD / Intel GPUs (<c>h264_vaapi</c>, <c>hevc_vaapi</c>, <c>vp9_vaapi</c>).
    /// </summary>
    Vaapi = 3,

    /// <summary>
    /// AMD AMF GPU encoding on Windows (<c>h264_amf</c>, <c>hevc_amf</c>).
    /// </summary>
    Amf = 4,

    /// <summary>
    /// Intel Quick Sync Video (<c>h264_qsv</c>, <c>hevc_qsv</c>, <c>vp9_qsv</c>).
    /// </summary>
    Qsv = 5,

    /// <summary>
    /// Apple VideoToolbox on macOS (<c>h264_videotoolbox</c>, <c>hevc_videotoolbox</c>).
    /// </summary>
    VideoToolbox = 6
}

/// <summary>
/// Result of probing an FFmpeg binary for genuinely working GPU hardware video encoders.
/// </summary>
public sealed record HardwareEncoderCapabilities
{
    public required string FfmpegPath { get; init; }
    public required IReadOnlySet<string> AvailableEncoders { get; init; }
    public required IReadOnlyList<VideoEncoderBackend> VerifiedBackends { get; init; }
    public string? VaapiDevicePath { get; init; }

    public bool HasHardwareEncoder => VerifiedBackends.Count > 0;

    public bool SupportsCodec(string codecName) =>
        !string.IsNullOrWhiteSpace(codecName) && AvailableEncoders.Contains(codecName);

    public string FormatSummary()
    {
        if (VerifiedBackends.Count == 0)
            return "CPU only";

        return string.Join(", ", VerifiedBackends.Select(FfmpegHardwareEncoders.GetDisplayName));
    }
}

/// <summary>
/// Resolves FFmpeg video codecs across CPU software and GPU hardware backends (NVENC, VA-API, AMF, QSV,
/// VideoToolbox) and caches real 1-frame hardware encoder probes per FFmpeg binary path.
/// </summary>
public static class FfmpegHardwareEncoders
{
    private static readonly ConcurrentDictionary<string, HardwareEncoderCapabilities> ProbeCache =
        new(StringComparer.OrdinalIgnoreCase);

    public static string GetDisplayName(VideoEncoderBackend backend) => backend switch
    {
        VideoEncoderBackend.Auto => "Auto (GPU if available)",
        VideoEncoderBackend.CpuSoftware => "CPU Software",
        VideoEncoderBackend.Nvenc => "NVIDIA NVENC",
        VideoEncoderBackend.Vaapi => "VA-API (Linux GPU)",
        VideoEncoderBackend.Amf => "AMD AMF",
        VideoEncoderBackend.Qsv => "Intel Quick Sync",
        VideoEncoderBackend.VideoToolbox => "Apple VideoToolbox",
        _ => backend.ToString()
    };

    /// <summary>
    /// Returns the canonical codec family (<c>"h264"</c>, <c>"hevc"</c>, or <c>"vp9"</c>) for a codec name.
    /// </summary>
    public static string ResolveCodecFamily(string? videoCodec, RenderOutputKind outputKind)
    {
        if (!string.IsNullOrWhiteSpace(videoCodec))
        {
            var lower = videoCodec.Trim().ToLowerInvariant();
            if (lower.Contains("265", StringComparison.Ordinal) || lower.Contains("hevc", StringComparison.Ordinal))
                return "hevc";
            if (lower.Contains("vp9", StringComparison.Ordinal) || lower.Contains("vpx", StringComparison.Ordinal))
                return "vp9";
            if (lower.Contains("264", StringComparison.Ordinal) || lower.Contains("avc", StringComparison.Ordinal))
                return "h264";
        }

        return outputKind == RenderOutputKind.WebMVideo ? "vp9" : "h264";
    }

    /// <summary>
    /// Maps a codec family + target backend to the corresponding FFmpeg encoder name,
    /// returning <c>null</c> if that backend does not have an encoder for the family.
    /// </summary>
    public static string? TryMapCodec(string codecFamily, VideoEncoderBackend backend)
    {
        return (codecFamily.ToLowerInvariant(), backend) switch
        {
            ("h264", VideoEncoderBackend.CpuSoftware) => "libx264",
            ("hevc", VideoEncoderBackend.CpuSoftware) => "libx265",
            ("vp9", VideoEncoderBackend.CpuSoftware) => "libvpx-vp9",

            ("h264", VideoEncoderBackend.Nvenc) => "h264_nvenc",
            ("hevc", VideoEncoderBackend.Nvenc) => "hevc_nvenc",

            ("h264", VideoEncoderBackend.Vaapi) => "h264_vaapi",
            ("hevc", VideoEncoderBackend.Vaapi) => "hevc_vaapi",
            ("vp9", VideoEncoderBackend.Vaapi) => "vp9_vaapi",

            ("h264", VideoEncoderBackend.Amf) => "h264_amf",
            ("hevc", VideoEncoderBackend.Amf) => "hevc_amf",

            ("h264", VideoEncoderBackend.Qsv) => "h264_qsv",
            ("hevc", VideoEncoderBackend.Qsv) => "hevc_qsv",
            ("vp9", VideoEncoderBackend.Qsv) => "vp9_qsv",

            ("h264", VideoEncoderBackend.VideoToolbox) => "h264_videotoolbox",
            ("hevc", VideoEncoderBackend.VideoToolbox) => "hevc_videotoolbox",

            _ => null
        };
    }

    public static bool IsHardwareCodec(string? codecName)
    {
        if (string.IsNullOrWhiteSpace(codecName))
            return false;

        var lower = codecName.Trim().ToLowerInvariant();
        return lower.EndsWith("_nvenc", StringComparison.Ordinal) ||
               lower.EndsWith("_vaapi", StringComparison.Ordinal) ||
               lower.EndsWith("_amf", StringComparison.Ordinal) ||
               lower.EndsWith("_qsv", StringComparison.Ordinal) ||
               lower.EndsWith("_videotoolbox", StringComparison.Ordinal);
    }

    /// <summary>
    /// Resolves the concrete FFmpeg video codec name for a requested output kind, base codec,
    /// encoder backend preference, and probed system hardware capabilities.
    /// </summary>
    public static string ResolveCodec(
        RenderOutputKind outputKind,
        string? requestedVideoCodec,
        VideoEncoderBackend backend,
        HardwareEncoderCapabilities? capabilities = null)
    {
        // If caller explicitly passed a concrete hardware codec (e.g. via CLI --codec h264_nvenc), honor it directly.
        if (IsHardwareCodec(requestedVideoCodec))
            return requestedVideoCodec!.Trim();

        var family = ResolveCodecFamily(requestedVideoCodec, outputKind);
        var softwareFallback = TryMapCodec(family, VideoEncoderBackend.CpuSoftware) ?? "libx264";

        if (backend == VideoEncoderBackend.CpuSoftware)
            return softwareFallback;

        if (backend == VideoEncoderBackend.Auto)
        {
            if (capabilities is not null)
            {
                foreach (var candidateBackend in capabilities.VerifiedBackends)
                {
                    var mapped = TryMapCodec(family, candidateBackend);
                    if (mapped is not null && capabilities.SupportsCodec(mapped))
                        return mapped;
                }
            }

            return softwareFallback;
        }

        // Explicit GPU backend requested: use it if mapped for this codec family (and supported if capabilities provided).
        var explicitMapped = TryMapCodec(family, backend);
        if (explicitMapped is null)
            return softwareFallback;

        if (capabilities is not null && capabilities.AvailableEncoders.Count > 0 && !capabilities.SupportsCodec(explicitMapped))
            return softwareFallback;

        return explicitMapped;
    }

    /// <summary>
    /// Finds the default Linux VA-API DRM render node (<c>/dev/dri/renderD128</c> or first <c>renderD*</c>).
    /// </summary>
    public static string? DiscoverVaapiDevicePath()
    {
        if (!OperatingSystem.IsLinux())
            return null;

        const string defaultNode = "/dev/dri/renderD128";
        if (File.Exists(defaultNode))
            return defaultNode;

        const string driDir = "/dev/dri";
        if (!Directory.Exists(driDir))
            return null;

        try
        {
            return Directory.EnumerateFiles(driDir, "renderD*")
                .OrderBy(p => p, StringComparer.Ordinal)
                .FirstOrDefault();
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Probes FFmpeg once (cached per path) to discover which GPU hardware encoders genuinely work on this machine.
    /// </summary>
    public static HardwareEncoderCapabilities ProbeCapabilities(string ffmpegPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ffmpegPath);
        if (ProbeCache.TryGetValue(ffmpegPath, out var cached))
            return cached;

        var probed = RunHardwareProbe(ffmpegPath, cancellationToken);
        if (!cancellationToken.IsCancellationRequested)
            ProbeCache[ffmpegPath] = probed;
        return probed;
    }

    public static Task<HardwareEncoderCapabilities> ProbeCapabilitiesAsync(
        string ffmpegPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ffmpegPath);
        if (ProbeCache.TryGetValue(ffmpegPath, out var cached))
            return Task.FromResult(cached);

        return Task.Run(() => ProbeCapabilities(ffmpegPath, cancellationToken), cancellationToken);
    }

    public static bool TryGetCachedCapabilities(string? ffmpegPath, out HardwareEncoderCapabilities? capabilities)
    {
        if (!string.IsNullOrWhiteSpace(ffmpegPath) && ProbeCache.TryGetValue(ffmpegPath, out var cached))
        {
            capabilities = cached;
            return true;
        }

        capabilities = null;
        return false;
    }

    private static HardwareEncoderCapabilities RunHardwareProbe(string ffmpegPath, CancellationToken cancellationToken)
    {
        var compiledEncoders = QueryCompiledEncoders(ffmpegPath, cancellationToken);
        var vaapiDevice = DiscoverVaapiDevicePath();
        var verifiedEncoders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var verifiedBackends = new List<VideoEncoderBackend>();

        // Include software encoders that are compiled in.
        foreach (var sw in new[] { "libx264", "libx265", "libvpx-vp9" })
        {
            if (compiledEncoders.Contains(sw))
                verifiedEncoders.Add(sw);
        }

        var candidateOrder = GetPlatformCandidateOrder();
        foreach (var backend in candidateOrder)
        {
            if (cancellationToken.IsCancellationRequested)
                break;

            if (backend == VideoEncoderBackend.Vaapi && string.IsNullOrWhiteSpace(vaapiDevice))
                continue;

            var anyCodecWorked = false;
            foreach (var family in new[] { "h264", "hevc", "vp9" })
            {
                var codec = TryMapCodec(family, backend);
                if (codec is null || !compiledEncoders.Contains(codec))
                    continue;

                if (VerifySingleFrameHardwareEncode(ffmpegPath, codec, vaapiDevice))
                {
                    verifiedEncoders.Add(codec);
                    anyCodecWorked = true;
                }
            }

            if (anyCodecWorked)
                verifiedBackends.Add(backend);
        }

        return new HardwareEncoderCapabilities
        {
            FfmpegPath = ffmpegPath,
            AvailableEncoders = verifiedEncoders,
            VerifiedBackends = verifiedBackends,
            VaapiDevicePath = vaapiDevice
        };
    }

    private static VideoEncoderBackend[] GetPlatformCandidateOrder()
    {
        if (OperatingSystem.IsMacOS())
            return [VideoEncoderBackend.VideoToolbox];

        if (OperatingSystem.IsWindows())
            return [VideoEncoderBackend.Nvenc, VideoEncoderBackend.Amf, VideoEncoderBackend.Qsv];

        // Linux / Unix
        return [VideoEncoderBackend.Nvenc, VideoEncoderBackend.Vaapi, VideoEncoderBackend.Qsv];
    }

    private static HashSet<string> QueryCompiledEncoders(string ffmpegPath, CancellationToken cancellationToken)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-hide_banner");
            psi.ArgumentList.Add("-encoders");

            using var proc = Process.Start(psi);
            if (proc is null)
                return result;

            proc.ErrorDataReceived += (_, _) => { };
            proc.BeginErrorReadLine();

            var stdout = proc.StandardOutput.ReadToEnd();
            if (!proc.WaitForExit(3000))
            {
                try { proc.Kill(entireProcessTree: true); } catch (Exception) { }
                return result;
            }

            if (cancellationToken.IsCancellationRequested)
                return result;

            foreach (var line in stdout.Split('\n'))
            {
                var trimmed = line.Trim();
                // FFmpeg encoder list lines look like: " V..... h264_nvenc ..."
                if (trimmed.Length < 8 || trimmed[0] != 'V')
                    continue;

                var parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                    result.Add(parts[1]);
            }
        }
        catch (Exception)
        {
            // Ignore probe failures and fall back to CPU software encoding.
        }

        return result;
    }

    private static bool VerifySingleFrameHardwareEncode(string ffmpegPath, string codecName, string? vaapiDevice)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-hide_banner");
            psi.ArgumentList.Add("-loglevel");
            psi.ArgumentList.Add("error");

            var isVaapi = codecName.EndsWith("_vaapi", StringComparison.OrdinalIgnoreCase);
            if (isVaapi && !string.IsNullOrWhiteSpace(vaapiDevice))
            {
                psi.ArgumentList.Add("-vaapi_device");
                psi.ArgumentList.Add(vaapiDevice);
            }

            psi.ArgumentList.Add("-f");
            psi.ArgumentList.Add("lavfi");
            psi.ArgumentList.Add("-i");
            psi.ArgumentList.Add("color=c=black:s=128x128:d=0.04:r=25");

            if (isVaapi)
            {
                psi.ArgumentList.Add("-vf");
                psi.ArgumentList.Add("format=nv12,hwupload");
            }
            else if (codecName.EndsWith("_qsv", StringComparison.OrdinalIgnoreCase))
            {
                psi.ArgumentList.Add("-pix_fmt");
                psi.ArgumentList.Add("nv12");
            }
            else
            {
                psi.ArgumentList.Add("-pix_fmt");
                psi.ArgumentList.Add("yuv420p");
            }

            psi.ArgumentList.Add("-c:v");
            psi.ArgumentList.Add(codecName);
            psi.ArgumentList.Add("-frames:v");
            psi.ArgumentList.Add("1");
            psi.ArgumentList.Add("-f");
            psi.ArgumentList.Add("null");
            psi.ArgumentList.Add("-");

            using var proc = Process.Start(psi);
            if (proc is null)
                return false;

            proc.OutputDataReceived += (_, _) => { };
            proc.ErrorDataReceived += (_, _) => { };
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            if (!proc.WaitForExit(2500))
            {
                try { proc.Kill(entireProcessTree: true); } catch (Exception) { }
                return false;
            }

            return proc.ExitCode == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
