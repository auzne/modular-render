using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ModularRender.Core.Export;

/// <summary>
/// JSON-serializable runtime configuration passed to the embedded <c>cycles_render.py</c> Blender script.
/// </summary>
public sealed record BlenderCyclesScriptConfig
{
    [JsonPropertyName("input_glb")]
    public string InputGlb { get; init; } = string.Empty;

    [JsonPropertyName("sidecar_path")]
    public string SidecarPath { get; init; } = string.Empty;

    [JsonPropertyName("output_dir")]
    public string OutputDir { get; init; } = string.Empty;

    [JsonPropertyName("save_blend_path")]
    public string SaveBlendPath { get; init; } = string.Empty;

    [JsonPropertyName("width")]
    public int Width { get; init; } = 1920;

    [JsonPropertyName("height")]
    public int Height { get; init; } = 1080;

    [JsonPropertyName("fps")]
    public int Fps { get; init; } = 30;

    [JsonPropertyName("output_format")]
    public string OutputFormat { get; init; } = "PNG";

    [JsonPropertyName("png_compression")]
    public int PngCompression { get; init; } = 15;

    [JsonPropertyName("output_filename_prefix")]
    public string OutputFilenamePrefix { get; init; } = "frame_";

    [JsonPropertyName("samples")]
    public int Samples { get; init; } = 64;

    [JsonPropertyName("use_adaptive_sampling")]
    public bool UseAdaptiveSampling { get; init; } = true;

    [JsonPropertyName("adaptive_threshold")]
    public float AdaptiveThreshold { get; init; } = 0.01f;

    [JsonPropertyName("max_bounces")]
    public int MaxBounces { get; init; } = 8;

    [JsonPropertyName("diffuse_bounces")]
    public int DiffuseBounces { get; init; } = 4;

    [JsonPropertyName("glossy_bounces")]
    public int GlossyBounces { get; init; } = 4;

    [JsonPropertyName("transmission_bounces")]
    public int TransmissionBounces { get; init; } = 6;

    [JsonPropertyName("transparent_max_bounces")]
    public int TransparentMaxBounces { get; init; } = 8;

    [JsonPropertyName("use_depth_of_field")]
    public bool UseDepthOfField { get; init; } = true;

    [JsonPropertyName("dof_fstop")]
    public float DofFStop { get; init; } = 2.8f;

    [JsonPropertyName("use_motion_blur")]
    public bool UseMotionBlur { get; init; }

    [JsonPropertyName("motion_blur_shutter")]
    public float MotionBlurShutter { get; init; } = 0.5f;

    [JsonPropertyName("transparent_background")]
    public bool TransparentBackground { get; init; }

    [JsonPropertyName("device")]
    public string Device { get; init; } = "AUTO";

    [JsonPropertyName("denoiser")]
    public string Denoiser { get; init; } = "OPENIMAGEDENOISE";

    [JsonPropertyName("denoising_prefilter")]
    public string DenoisingPrefilter { get; init; } = "FAST";

    [JsonPropertyName("color_management")]
    public string ColorManagement { get; init; } = "AgX";
}

/// <summary>
/// Pure-C# bridge driving headless <b>Blender Cycles</b> for offline photorealistic path-traced
/// renders from Step 4.4's baked <c>.glb</c> scene + <c>*.mrscene.json</c> sidecar manifest.
/// Preserves multi-layer skeletal animation, Contact IK, SpringBone hair/cloth, Soft-Tissue
/// squash-and-stretch, Ragdoll, Contact Physics, BlendShapes, Lookbook lighting/sky, camera FOV/DOF,
/// and optional <c>.blend</c> scene export.
/// </summary>
public static partial class BlenderCyclesBridge
{
    public const string FrameMarkerPrefix = "[MR_CYCLES_FRAME]";
    public const string DeviceMarkerPrefix = "[MR_CYCLES_DEVICE]";
    public const string BlendSavedMarkerPrefix = "[MR_CYCLES_BLEND]";
    public const string CapabilitiesMarkerPrefix = "[MR_CYCLES_CAPS]";

    private static readonly JsonSerializerOptions ConfigJsonOptions = new()
    {
        WriteIndented = false
    };

    private static readonly ConcurrentDictionary<string, CyclesHardwareCapabilities> CapabilitiesCache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Returns cached Cycles GPU &amp; version capabilities for <paramref name="blenderPath"/> if already probed.
    /// </summary>
    public static bool TryGetCachedCapabilities(string? blenderPath, out CyclesHardwareCapabilities? capabilities)
    {
        capabilities = null;
        if (string.IsNullOrWhiteSpace(blenderPath))
            return false;

        return CapabilitiesCache.TryGetValue(Path.GetFullPath(blenderPath), out capabilities);
    }

    /// <summary>
    /// Returns the embedded Blender Python probe script (<c>cycles_probe.py</c>) that inspects
    /// <c>bpy.app.version_string</c> and supported Cycles GPU compute backends (<c>OPTIX</c>,
    /// <c>CUDA</c>, <c>HIP</c>, <c>ONEAPI</c>, <c>METAL</c>) on the local machine.
    /// </summary>
    public static string BuildCapabilitiesProbeScript() =>
        BlenderScriptResources.LoadScript(BlenderScriptResources.CyclesProbeScriptName);

    /// <summary>
    /// Parses the <c>[MR_CYCLES_CAPS]</c> JSON payload emitted by <see cref="BuildCapabilitiesProbeScript"/>.
    /// </summary>
    public static CyclesHardwareCapabilities ParseCapabilitiesProbeOutput(string blenderPath, string? stdout)
    {
        var backends = new List<CyclesGpuBackendInfo>();
        string? version = null;

        if (!string.IsNullOrWhiteSpace(stdout))
        {
            using var reader = new StringReader(stdout);
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                var trimmed = line.Trim();
                if (!trimmed.StartsWith(CapabilitiesMarkerPrefix, StringComparison.Ordinal))
                    continue;

                var json = trimmed[CapabilitiesMarkerPrefix.Length..].Trim();
                try
                {
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("version", out var verEl) && verEl.ValueKind == JsonValueKind.String)
                        version = verEl.GetString();

                    if (doc.RootElement.TryGetProperty("backends", out var backendsEl) && backendsEl.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var prop in backendsEl.EnumerateObject())
                        {
                            var code = prop.Name.Trim().ToUpperInvariant();
                            var mapped = code switch
                            {
                                "OPTIX" => (CyclesDevicePreference?)CyclesDevicePreference.OptiX,
                                "CUDA" => CyclesDevicePreference.Cuda,
                                "HIP" => CyclesDevicePreference.Hip,
                                "ONEAPI" => CyclesDevicePreference.OneApi,
                                "METAL" => CyclesDevicePreference.Metal,
                                _ => null
                            };
                            if (mapped is null || prop.Value.ValueKind != JsonValueKind.Array)
                                continue;

                            var names = new List<string>();
                            foreach (var item in prop.Value.EnumerateArray())
                            {
                                var n = item.GetString()?.Trim();
                                if (!string.IsNullOrEmpty(n))
                                    names.Add(n);
                            }

                            if (names.Count > 0)
                                backends.Add(new CyclesGpuBackendInfo(mapped.Value, code, names));
                        }
                    }
                }
                catch (Exception)
                {
                    // Ignore malformed probe output and fall back to CPU-only list.
                }

                break;
            }
        }

        return new CyclesHardwareCapabilities
        {
            BlenderPath = blenderPath,
            BlenderVersion = version,
            AvailableGpuBackends = backends
        };
    }

    /// <summary>
    /// Probes the local Blender installation once (cached by executable path) to discover its version
    /// and verified compatible Cycles GPU compute backends &amp; OptiX denoiser support.
    /// </summary>
    public static async Task<CyclesHardwareCapabilities?> ProbeCapabilitiesAsync(
        string? configuredOverridePath = null,
        CancellationToken cancellationToken = default)
    {
        var blenderPath = BlenderCliExporter.DiscoverBlenderPath(configuredOverridePath);
        if (string.IsNullOrWhiteSpace(blenderPath))
            return null;

        var fullPath = Path.GetFullPath(blenderPath);
        if (CapabilitiesCache.TryGetValue(fullPath, out var cached))
            return cached;

        var probeScriptPath = Path.Combine(Path.GetTempPath(), $"mr_cycles_probe_{Guid.NewGuid():N}.py");
        try
        {
            await File.WriteAllTextAsync(probeScriptPath, BuildCapabilitiesProbeScript(), cancellationToken).ConfigureAwait(false);

            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = fullPath,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };
            proc.StartInfo.ArgumentList.Add("--background");
            proc.StartInfo.ArgumentList.Add("--factory-startup");
            proc.StartInfo.ArgumentList.Add("--python");
            proc.StartInfo.ArgumentList.Add(probeScriptPath);

            if (!proc.Start())
                return null;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));
            using var killReg = timeoutCts.Token.Register(() =>
            {
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch (Exception) { }
            });

            var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            _ = await stderrTask.ConfigureAwait(false);

            var caps = ParseCapabilitiesProbeOutput(fullPath, stdout);
            if (string.IsNullOrWhiteSpace(caps.BlenderVersion))
            {
                var fallbackVer = await BlenderCliExporter.ProbeVersionAsync(fullPath, cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(fallbackVer))
                    caps = caps with { BlenderVersion = fallbackVer };
            }

            CapabilitiesCache[fullPath] = caps;
            return caps;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            try
            {
                if (File.Exists(probeScriptPath))
                    File.Delete(probeScriptPath);
            }
            catch (Exception)
            {
                // Ignore temp cleanup failure.
            }
        }
    }

    [GeneratedRegex(@"Fra:(\d+).*?(?:Sample\s+(\d+)/(\d+))", RegexOptions.Compiled)]
    private static partial Regex NativeCyclesSampleRegex();

    [GeneratedRegex(@"^Fra:(\d+)\b", RegexOptions.Compiled)]
    private static partial Regex NativeCyclesFrameRegex();

    /// <summary>
    /// Returns the unmodified embedded Blender Cycles render script (<c>cycles_render.py</c>).
    /// </summary>
    public static string GetRenderScriptSource() =>
        BlenderScriptResources.LoadScript(BlenderScriptResources.CyclesRenderScriptName);

    /// <summary>
    /// Builds the typed JSON argument payload consumed by <c>cycles_render.py</c>.
    /// </summary>
    public static BlenderCyclesScriptConfig BuildRenderConfig(
        RenderExportSettings renderSettings,
        CyclesRenderSettings cyclesSettings,
        string outputFilenamePrefix = "frame_",
        string? inputGlbPath = null,
        string? sidecarManifestPath = null,
        string? outputFramesDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(renderSettings);
        ArgumentNullException.ThrowIfNull(cyclesSettings);

        var samples = Math.Clamp(cyclesSettings.Samples, 1, 16384);
        var isExr = renderSettings.OutputKind == RenderOutputKind.ExrSequence;
        var cleanPrefix = SanitizePrefix(outputFilenamePrefix, "frame_");

        var devicePref = cyclesSettings.Device switch
        {
            CyclesDevicePreference.Cpu => "CPU",
            CyclesDevicePreference.Cuda => "CUDA",
            CyclesDevicePreference.OptiX => "OPTIX",
            CyclesDevicePreference.Hip => "HIP",
            CyclesDevicePreference.OneApi => "ONEAPI",
            CyclesDevicePreference.Metal => "METAL",
            _ => "AUTO"
        };

        var denoiserPref = cyclesSettings.Denoiser switch
        {
            CyclesDenoiserMode.OptiX => "OPTIX",
            CyclesDenoiserMode.None => "NONE",
            _ => "OPENIMAGEDENOISE"
        };

        var colorMgmt = cyclesSettings.ColorManagement switch
        {
            CyclesColorManagementMode.Filmic => "Filmic",
            CyclesColorManagementMode.Standard => "Standard",
            _ => "AgX"
        };

        return new BlenderCyclesScriptConfig
        {
            InputGlb = string.IsNullOrWhiteSpace(inputGlbPath) ? string.Empty : Path.GetFullPath(inputGlbPath),
            SidecarPath = string.IsNullOrWhiteSpace(sidecarManifestPath) ? string.Empty : Path.GetFullPath(sidecarManifestPath),
            OutputDir = string.IsNullOrWhiteSpace(outputFramesDirectory) ? string.Empty : Path.GetFullPath(outputFramesDirectory),
            SaveBlendPath = string.IsNullOrWhiteSpace(cyclesSettings.SaveBlendFilePath)
                ? string.Empty
                : Path.GetFullPath(cyclesSettings.SaveBlendFilePath.Trim()),
            Width = Math.Clamp(renderSettings.Width, 16, 7680),
            Height = Math.Clamp(renderSettings.Height, 16, 4320),
            Fps = Math.Clamp(renderSettings.FramesPerSecond, 1, 240),
            OutputFormat = isExr ? "OPEN_EXR" : "PNG",
            PngCompression = renderSettings.IsVideo ? 0 : 15,
            OutputFilenamePrefix = cleanPrefix,
            Samples = samples,
            UseAdaptiveSampling = cyclesSettings.UseAdaptiveSampling,
            AdaptiveThreshold = Math.Clamp(cyclesSettings.AdaptiveThreshold, 0.0001f, 1.0f),
            MaxBounces = Math.Clamp(cyclesSettings.MaxBounces, 0, 64),
            DiffuseBounces = Math.Clamp(cyclesSettings.DiffuseBounces, 0, 64),
            GlossyBounces = Math.Clamp(cyclesSettings.GlossyBounces, 0, 64),
            TransmissionBounces = Math.Clamp(cyclesSettings.TransmissionBounces, 0, 64),
            TransparentMaxBounces = Math.Clamp(cyclesSettings.TransparentMaxBounces, 0, 64),
            UseDepthOfField = cyclesSettings.UseDepthOfField,
            DofFStop = Math.Clamp(cyclesSettings.DofFStop, 0.1f, 128f),
            UseMotionBlur = cyclesSettings.UseMotionBlur,
            MotionBlurShutter = Math.Clamp(cyclesSettings.MotionBlurShutter, 0.01f, 2.0f),
            TransparentBackground = cyclesSettings.UseTransparentBackground,
            Device = devicePref,
            Denoiser = denoiserPref,
            DenoisingPrefilter = samples <= 128 ? "FAST" : "ACCURATE",
            ColorManagement = colorMgmt
        };
    }

    /// <summary>
    /// Serializes a <see cref="BlenderCyclesScriptConfig"/> to compact UTF-8 JSON for <c>--config</c> passing.
    /// </summary>
    public static string SerializeRenderConfig(BlenderCyclesScriptConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return JsonSerializer.Serialize(config, ConfigJsonOptions);
    }

    /// <summary>
    /// Returns the embedded Blender 3.6–5.x Cycles render script with the requested render/Cycles settings
    /// safely serialized into <c>DEFAULT_CONFIG_JSON</c> for standalone callers; runtime execution via
    /// <see cref="RenderFramesAsync"/> writes the unmodified embedded script and passes a JSON config file via <c>--config</c>.
    /// </summary>
    public static string BuildRenderScript(
        RenderExportSettings renderSettings,
        CyclesRenderSettings cyclesSettings,
        string outputFilenamePrefix = "frame_")
    {
        var configJson = SerializeRenderConfig(
            BuildRenderConfig(renderSettings, cyclesSettings, outputFilenamePrefix));
        return BlenderScriptResources.WithDefaultConfigJson(GetRenderScriptSource(), configJson);
    }

    /// <summary>
    /// Parses a single line of headless Blender Cycles stdout into a structured <see cref="CyclesProgressEvent"/>.
    /// Recognizes Modular Render's <c>[MR_CYCLES_FRAME]</c>/<c>[MR_CYCLES_DEVICE]</c> markers as well as
    /// Blender's native <c>Fra:X ... | Sample Y/Z</c> progress lines.
    /// </summary>
    public static bool TryParseProgressLine(
        string? line,
        int totalFrames,
        int totalSamples,
        ref int lastCompletedFrames,
        ref string? resolvedDevice,
        out CyclesProgressEvent progressEvent)
    {
        progressEvent = default;
        if (string.IsNullOrWhiteSpace(line))
            return false;

        var trimmed = line.Trim();
        var safeTotalFrames = Math.Max(1, totalFrames);
        var safeTotalSamples = Math.Max(1, totalSamples);

        if (trimmed.StartsWith(DeviceMarkerPrefix, StringComparison.Ordinal))
        {
            var dev = trimmed[DeviceMarkerPrefix.Length..].Trim();
            if (!string.IsNullOrEmpty(dev))
                resolvedDevice = dev;

            progressEvent = new CyclesProgressEvent(
                CompletedFrames: lastCompletedFrames,
                TotalFrames: safeTotalFrames,
                CurrentFrame: Math.Clamp(lastCompletedFrames + 1, 1, safeTotalFrames),
                CurrentSample: 0,
                TotalSamples: safeTotalSamples,
                ResolvedDevice: resolvedDevice,
                StageMessage: $"Cycles compute device: {resolvedDevice ?? "CPU"}");
            return true;
        }

        if (trimmed.StartsWith(FrameMarkerPrefix, StringComparison.Ordinal))
        {
            var payload = trimmed[FrameMarkerPrefix.Length..].Trim();
            var slash = payload.IndexOf('/');
            if (slash > 0 &&
                int.TryParse(payload[..slash], NumberStyles.Integer, CultureInfo.InvariantCulture, out var done) &&
                int.TryParse(payload[(slash + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var total))
            {
                lastCompletedFrames = Math.Max(lastCompletedFrames, Math.Clamp(done, 0, Math.Max(1, total)));
                progressEvent = new CyclesProgressEvent(
                    CompletedFrames: lastCompletedFrames,
                    TotalFrames: Math.Max(1, total),
                    CurrentFrame: Math.Clamp(lastCompletedFrames, 1, Math.Max(1, total)),
                    CurrentSample: safeTotalSamples,
                    TotalSamples: safeTotalSamples,
                    ResolvedDevice: resolvedDevice,
                    StageMessage: $"Rendered frame {lastCompletedFrames}/{Math.Max(1, total)}");
                return true;
            }
        }

        var sampleMatch = NativeCyclesSampleRegex().Match(trimmed);
        if (sampleMatch.Success &&
            int.TryParse(sampleMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var frameNum) &&
            int.TryParse(sampleMatch.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var curSample) &&
            int.TryParse(sampleMatch.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var maxSample))
        {
            var clampedFrame = Math.Clamp(frameNum, 1, safeTotalFrames);
            var clampedTotalSamples = Math.Max(1, maxSample);
            progressEvent = new CyclesProgressEvent(
                CompletedFrames: Math.Max(lastCompletedFrames, clampedFrame - 1),
                TotalFrames: safeTotalFrames,
                CurrentFrame: clampedFrame,
                CurrentSample: Math.Clamp(curSample, 0, clampedTotalSamples),
                TotalSamples: clampedTotalSamples,
                ResolvedDevice: resolvedDevice,
                StageMessage: $"Frame {clampedFrame}/{safeTotalFrames} · Sample {curSample}/{clampedTotalSamples}");
            return true;
        }

        var frameMatch = NativeCyclesFrameRegex().Match(trimmed);
        if (frameMatch.Success &&
            trimmed.Contains("Synchronizing", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(frameMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var syncFrame))
        {
            var clampedFrame = Math.Clamp(syncFrame, 1, safeTotalFrames);
            progressEvent = new CyclesProgressEvent(
                CompletedFrames: Math.Max(lastCompletedFrames, clampedFrame - 1),
                TotalFrames: safeTotalFrames,
                CurrentFrame: clampedFrame,
                CurrentSample: 0,
                TotalSamples: safeTotalSamples,
                ResolvedDevice: resolvedDevice,
                StageMessage: $"Synchronizing frame {clampedFrame}/{safeTotalFrames}...");
            return true;
        }

        return false;
    }

    /// <summary>
    /// Resolves the output directory and filename prefix (without frame digits or extension) used by Blender
    /// so <c>PNG</c>/<c>EXR</c> sequences match <see cref="RenderExportSettings.ResolveSequenceFramePath"/>.
    /// </summary>
    public static (string OutputDirectory, string FilenamePrefix) ResolveSequenceOutputDirectoryAndPrefix(
        RenderExportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var firstFrame = settings.ResolveSequenceFramePath(1);
        var dir = Path.GetDirectoryName(firstFrame);
        if (string.IsNullOrEmpty(dir))
            dir = Environment.CurrentDirectory;

        var fileNameNoExt = Path.GetFileNameWithoutExtension(firstFrame);
        // ResolveSequenceFramePath ends with "_000001"; strip the 6 frame digits so Blender appends ######.
        var prefix = fileNameNoExt.EndsWith("000001", StringComparison.Ordinal)
            ? fileNameNoExt[..^6]
            : $"{fileNameNoExt}_";
        return (dir, prefix);
    }

    /// <summary>
    /// Executes headless Blender Cycles on a baked <c>.glb</c> scene + <c>*.mrscene.json</c> sidecar,
    /// passing the render configuration as JSON via <c>--config</c>, streaming parsed progress events,
    /// and supporting clean process-tree cancellation.
    /// </summary>
    public static async Task<BlenderCyclesRunResult> RenderFramesAsync(
        string inputGlbPath,
        string sidecarManifestPath,
        string outputFramesDirectory,
        string outputFilenamePrefix,
        int expectedFrameCount,
        RenderExportSettings renderSettings,
        CyclesRenderSettings cyclesSettings,
        Action<CyclesProgressEvent>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputGlbPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(sidecarManifestPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputFramesDirectory);
        ArgumentNullException.ThrowIfNull(renderSettings);
        ArgumentNullException.ThrowIfNull(cyclesSettings);

        var blenderPath = BlenderCliExporter.DiscoverBlenderPath(cyclesSettings.BlenderExecutablePath);
        if (string.IsNullOrWhiteSpace(blenderPath))
        {
            return new BlenderCyclesRunResult
            {
                Succeeded = false,
                Cancelled = false,
                FramesRendered = 0,
                ErrorMessage = "Blender executable was not found. Install Blender 3.6+ and configure Blender Path in Settings (or set MODULAR_RENDER_BLENDER)."
            };
        }

        if (!File.Exists(inputGlbPath))
        {
            return new BlenderCyclesRunResult
            {
                Succeeded = false,
                Cancelled = false,
                FramesRendered = 0,
                BlenderPath = blenderPath,
                ErrorMessage = $"Baked GLB scene not found: {inputGlbPath}"
            };
        }

        if (!File.Exists(sidecarManifestPath))
        {
            return new BlenderCyclesRunResult
            {
                Succeeded = false,
                Cancelled = false,
                FramesRendered = 0,
                BlenderPath = blenderPath,
                ErrorMessage = $"Scene sidecar manifest not found: {sidecarManifestPath}"
            };
        }

        Directory.CreateDirectory(outputFramesDirectory);
        var runToken = Guid.NewGuid().ToString("N");
        var scriptPath = Path.Combine(Path.GetTempPath(), $"mr_cycles_render_{runToken}.py");
        var configPath = Path.Combine(Path.GetTempPath(), $"mr_cycles_config_{runToken}.json");
        var completedFrames = 0;
        string? resolvedDevice = null;
        string? savedBlendPath = null;
        var stdoutBuffer = new StringBuilder();
        var stderrBuffer = new StringBuilder();

        try
        {
            var config = BuildRenderConfig(
                renderSettings,
                cyclesSettings,
                outputFilenamePrefix,
                inputGlbPath,
                sidecarManifestPath,
                outputFramesDirectory);
            await File.WriteAllTextAsync(scriptPath, GetRenderScriptSource(), cancellationToken);
            await File.WriteAllTextAsync(configPath, SerializeRenderConfig(config), cancellationToken);

            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = blenderPath,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };
            proc.StartInfo.ArgumentList.Add("--background");
            proc.StartInfo.ArgumentList.Add("--factory-startup");
            proc.StartInfo.ArgumentList.Add("--python-exit-code");
            proc.StartInfo.ArgumentList.Add("1");
            proc.StartInfo.ArgumentList.Add("--python");
            proc.StartInfo.ArgumentList.Add(scriptPath);
            proc.StartInfo.ArgumentList.Add("--");
            proc.StartInfo.ArgumentList.Add("--config");
            proc.StartInfo.ArgumentList.Add(configPath);

            if (!proc.Start())
            {
                return new BlenderCyclesRunResult
                {
                    Succeeded = false,
                    Cancelled = false,
                    FramesRendered = 0,
                    BlenderPath = blenderPath,
                    ErrorMessage = "Failed to start headless Blender Cycles process."
                };
            }

            using var cancelReg = cancellationToken.Register(() =>
            {
                try
                {
                    if (!proc.HasExited)
                        proc.Kill(entireProcessTree: true);
                }
                catch (Exception)
                {
                    // Process already exited.
                }
            });

            var stdoutTask = Task.Run(async () =>
            {
                string? line;
                while ((line = await proc.StandardOutput.ReadLineAsync(CancellationToken.None)) is not null)
                {
                    lock (stdoutBuffer)
                    {
                        if (stdoutBuffer.Length < 65536)
                            stdoutBuffer.AppendLine(line);
                    }

                    if (line.TrimStart().StartsWith(BlendSavedMarkerPrefix, StringComparison.Ordinal))
                    {
                        savedBlendPath = line.TrimStart()[BlendSavedMarkerPrefix.Length..].Trim();
                        continue;
                    }

                    if (TryParseProgressLine(
                            line,
                            expectedFrameCount,
                            cyclesSettings.Samples,
                            ref completedFrames,
                            ref resolvedDevice,
                            out var progressEvent))
                    {
                        onProgress?.Invoke(progressEvent);
                    }
                }
            }, CancellationToken.None);

            var stderrTask = Task.Run(async () =>
            {
                string? line;
                while ((line = await proc.StandardError.ReadLineAsync(CancellationToken.None)) is not null)
                {
                    lock (stderrBuffer)
                    {
                        if (stderrBuffer.Length < 32768)
                            stderrBuffer.AppendLine(line);
                    }
                }
            }, CancellationToken.None);

            await proc.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(stdoutTask, stderrTask);

            if (cancellationToken.IsCancellationRequested)
            {
                return new BlenderCyclesRunResult
                {
                    Succeeded = false,
                    Cancelled = true,
                    FramesRendered = completedFrames,
                    BlenderPath = blenderPath,
                    ResolvedDevice = resolvedDevice,
                    SavedBlendPath = savedBlendPath,
                    ErrorMessage = "Cycles render cancelled by user."
                };
            }

            if (proc.ExitCode != 0)
            {
                var errText = stderrBuffer.ToString().Trim();
                if (string.IsNullOrWhiteSpace(errText))
                    errText = stdoutBuffer.ToString().Trim();
                if (errText.Length > 700)
                    errText = errText[^700..];

                return new BlenderCyclesRunResult
                {
                    Succeeded = false,
                    Cancelled = false,
                    FramesRendered = completedFrames,
                    BlenderPath = blenderPath,
                    ResolvedDevice = resolvedDevice,
                    SavedBlendPath = savedBlendPath,
                    ErrorMessage = $"Blender Cycles exited with code {proc.ExitCode}. {errText}",
                    StandardOutput = stdoutBuffer.ToString()
                };
            }

            return new BlenderCyclesRunResult
            {
                Succeeded = true,
                Cancelled = false,
                FramesRendered = Math.Max(completedFrames, expectedFrameCount),
                BlenderPath = blenderPath,
                ResolvedDevice = resolvedDevice ?? "CPU",
                SavedBlendPath = savedBlendPath,
                StandardOutput = stdoutBuffer.ToString()
            };
        }
        catch (OperationCanceledException)
        {
            return new BlenderCyclesRunResult
            {
                Succeeded = false,
                Cancelled = true,
                FramesRendered = completedFrames,
                BlenderPath = blenderPath,
                ResolvedDevice = resolvedDevice,
                SavedBlendPath = savedBlendPath,
                ErrorMessage = "Cycles render cancelled by user."
            };
        }
        catch (Exception ex)
        {
            return new BlenderCyclesRunResult
            {
                Succeeded = false,
                Cancelled = false,
                FramesRendered = completedFrames,
                BlenderPath = blenderPath,
                ResolvedDevice = resolvedDevice,
                SavedBlendPath = savedBlendPath,
                ErrorMessage = ex.Message
            };
        }
        finally
        {
            try
            {
                if (!cyclesSettings.KeepIntermediateFiles)
                {
                    if (File.Exists(scriptPath))
                        File.Delete(scriptPath);
                    if (File.Exists(configPath))
                        File.Delete(configPath);
                }
            }
            catch (Exception)
            {
                // Ignore temp cleanup failures.
            }
        }
    }

    private static string SanitizePrefix(string? raw, string fallback)
    {
        var cleaned = (raw ?? string.Empty)
            .Replace("\0", string.Empty, StringComparison.Ordinal)
            .Replace("\r", string.Empty, StringComparison.Ordinal)
            .Replace("\n", string.Empty, StringComparison.Ordinal);
        return string.IsNullOrWhiteSpace(cleaned) ? fallback : cleaned;
    }
}
