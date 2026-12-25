using System;
using System.Collections.Generic;
using System.Globalization;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Export;

/// <summary>
/// Parsed configuration for Headless CLI Batch Render mode
/// (<c>--render &lt;scene.mrender&gt; --out &lt;path&gt; --fps &lt;N&gt; ...</c>).
/// </summary>
public sealed record CliRenderRequest
{
    public required string ProjectArchivePath { get; init; }
    public required RenderExportSettings Settings { get; init; }
}

/// <summary>
/// Result of parsing command-line arguments for <c>--render</c> batch mode.
/// </summary>
public sealed record CliRenderParseResult
{
    public bool IsRenderCommand { get; init; }
    public CliRenderRequest? Request { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = [];

    public bool IsValid => IsRenderCommand && Request is not null && Errors.Count == 0;
}

/// <summary>
/// Engine-agnostic parser for Modular Render's Headless CLI <c>--render</c> arguments,
/// tolerating interleaved Godot engine flags such as <c>--headless</c>, <c>--path</c>, and <c>--quit</c>.
/// </summary>
public static class CliRenderArguments
{
    public static CliRenderParseResult Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        string? projectPath = null;
        string? outputPath = null;
        string? formatRaw = null;
        string? codec = null;
        string? encoderRaw = null;
        string? ffmpegPath = null;
        string? lookbookRaw = null;
        string? engineRaw = null;
        string? cyclesPresetRaw = null;
        string? cyclesDeviceRaw = null;
        string? denoiserRaw = null;
        string? colorMgmtRaw = null;
        string? saveBlendPath = null;
        string? blenderPath = null;
        int? cyclesSamples = null;
        int? cyclesMaxBounces = null;
        var transparentBg = false;
        var motionBlur = false;
        var keepStaging = false;
        var useAsyncPipeline = true;
        int fps = 30;
        int width = 1280;
        int height = 720;
        int crf = 18;
        float startSeconds = 0f;
        float? endSeconds = null;
        int? startFrameOneBased = null;
        int? endFrameOneBased = null;
        var hasRenderFlag = false;
        var errors = new List<string>();

        for (var i = 0; i < args.Count; i++)
        {
            var token = args[i];
            if (string.IsNullOrWhiteSpace(token))
                continue;

            string key;
            string? inlineValue = null;
            var eqIdx = token.IndexOf('=');
            if (eqIdx > 0 && token.StartsWith("--", StringComparison.Ordinal))
            {
                key = token[..eqIdx].ToLowerInvariant();
                inlineValue = token[(eqIdx + 1)..];
            }
            else
            {
                key = token.ToLowerInvariant();
            }

            bool TryReadValue(out string val)
            {
                if (inlineValue is not null)
                {
                    val = inlineValue;
                    return true;
                }

                if (i + 1 < args.Count)
                {
                    val = args[++i];
                    return true;
                }

                val = string.Empty;
                errors.Add($"Missing value after '{key}'.");
                return false;
            }

            switch (key)
            {
                case "--render":
                    hasRenderFlag = true;
                    if (TryReadValue(out var proj))
                        projectPath = proj;
                    break;

                case "--out":
                case "--output":
                    if (TryReadValue(out var outVal))
                        outputPath = outVal;
                    break;

                case "--fps":
                    if (TryReadValue(out var fpsStr) &&
                        !int.TryParse(fpsStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out fps))
                    {
                        errors.Add($"Invalid --fps value '{fpsStr}'.");
                    }

                    break;

                case "--width":
                    if (TryReadValue(out var wStr) &&
                        !int.TryParse(wStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out width))
                    {
                        errors.Add($"Invalid --width value '{wStr}'.");
                    }

                    break;

                case "--height":
                    if (TryReadValue(out var hStr) &&
                        !int.TryParse(hStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out height))
                    {
                        errors.Add($"Invalid --height value '{hStr}'.");
                    }

                    break;

                case "--format":
                    if (TryReadValue(out var fmt))
                        formatRaw = fmt;
                    break;

                case "--codec":
                    if (TryReadValue(out var codecVal))
                        codec = codecVal;
                    break;

                case "--encoder":
                    if (TryReadValue(out var encVal))
                        encoderRaw = encVal;
                    break;

                case "--sync-export":
                    useAsyncPipeline = false;
                    break;

                case "--crf":
                    if (TryReadValue(out var crfStr) &&
                        !int.TryParse(crfStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out crf))
                    {
                        errors.Add($"Invalid --crf value '{crfStr}'.");
                    }

                    break;

                case "--start":
                    if (TryReadValue(out var startStr) &&
                        !float.TryParse(startStr, NumberStyles.Float, CultureInfo.InvariantCulture, out startSeconds))
                    {
                        errors.Add($"Invalid --start value '{startStr}'.");
                    }

                    break;

                case "--frame-range":
                    if (TryReadValue(out var rangeStr))
                    {
                        var parts = rangeStr.Split(':', StringSplitOptions.TrimEntries);
                        if (parts.Length == 2 &&
                            int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var sf) &&
                            int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ef))
                        {
                            startFrameOneBased = sf;
                            endFrameOneBased = ef;
                        }
                        else
                        {
                            errors.Add($"Invalid --frame-range value '{rangeStr}' (expected <start>:<end>, e.g. 1:150).");
                        }
                    }

                    break;

                case "--end":
                    if (TryReadValue(out var endStr))
                    {
                        if (float.TryParse(endStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedEnd))
                            endSeconds = parsedEnd;
                        else
                            errors.Add($"Invalid --end value '{endStr}'.");
                    }

                    break;

                case "--lookbook":
                    if (TryReadValue(out var lb))
                        lookbookRaw = lb;
                    break;

                case "--ffmpeg":
                    if (TryReadValue(out var ff))
                        ffmpegPath = ff;
                    break;

                case "--engine":
                    if (TryReadValue(out var engVal))
                        engineRaw = engVal;
                    break;

                case "--cycles-preset":
                    if (TryReadValue(out var cpVal))
                        cyclesPresetRaw = cpVal;
                    break;

                case "--samples":
                    if (TryReadValue(out var smpStr))
                    {
                        if (int.TryParse(smpStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSamples))
                            cyclesSamples = parsedSamples;
                        else
                            errors.Add($"Invalid --samples value '{smpStr}'.");
                    }
                    break;

                case "--max-bounces":
                    if (TryReadValue(out var bncStr))
                    {
                        if (int.TryParse(bncStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedBounces))
                            cyclesMaxBounces = parsedBounces;
                        else
                            errors.Add($"Invalid --max-bounces value '{bncStr}'.");
                    }
                    break;

                case "--cycles-device":
                    if (TryReadValue(out var devVal))
                        cyclesDeviceRaw = devVal;
                    break;

                case "--denoiser":
                    if (TryReadValue(out var denVal))
                        denoiserRaw = denVal;
                    break;

                case "--color-management":
                    if (TryReadValue(out var cmVal))
                        colorMgmtRaw = cmVal;
                    break;

                case "--transparent-bg":
                    transparentBg = true;
                    break;

                case "--motion-blur":
                    motionBlur = true;
                    break;

                case "--save-blend":
                    if (TryReadValue(out var blendVal))
                        saveBlendPath = blendVal;
                    break;

                case "--keep-staging":
                    keepStaging = true;
                    break;

                case "--blender":
                    if (TryReadValue(out var blVal))
                        blenderPath = blVal;
                    break;
            }
        }

        if (!hasRenderFlag)
            return new CliRenderParseResult { IsRenderCommand = false };

        if (string.IsNullOrWhiteSpace(projectPath))
            errors.Add("--render requires a path to a .mrender project archive.");

        if (string.IsNullOrWhiteSpace(outputPath))
            errors.Add("--out is required when using --render.");

        RenderOutputKind outputKind;
        if (!string.IsNullOrWhiteSpace(formatRaw))
        {
            if (!TryParseOutputKind(formatRaw, out outputKind))
                errors.Add($"Unsupported --format '{formatRaw}' (expected png, exr, mp4, webm, or mkv).");
        }
        else
        {
            outputKind = RenderExportSettings.InferOutputKindFromPath(outputPath ?? string.Empty);
        }

        LookbookPresetId? lookbookOverride = null;
        if (!string.IsNullOrWhiteSpace(lookbookRaw))
        {
            if (TryParseLookbookPreset(lookbookRaw, out var parsedPreset))
                lookbookOverride = parsedPreset;
            else
                errors.Add($"Unsupported --lookbook preset '{lookbookRaw}'.");
        }

        var encoderBackend = VideoEncoderBackend.Auto;
        if (!string.IsNullOrWhiteSpace(encoderRaw))
        {
            if (!TryParseEncoderBackend(encoderRaw, out encoderBackend))
                errors.Add($"Unsupported --encoder '{encoderRaw}' (expected auto, cpu, nvenc, vaapi, amf, qsv, or videotoolbox).");
        }

        var renderEngine = RenderEngineKind.GodotRealTime;
        if (!string.IsNullOrWhiteSpace(engineRaw))
        {
            if (!TryParseRenderEngine(engineRaw, out renderEngine))
                errors.Add($"Unsupported --engine '{engineRaw}' (expected godot or cycles).");
        }

        CyclesRenderSettings? cyclesSettings = null;
        if (renderEngine == RenderEngineKind.BlenderCycles)
        {
            var preset = CyclesQualityPreset.Balanced;
            if (!string.IsNullOrWhiteSpace(cyclesPresetRaw) && !TryParseCyclesPreset(cyclesPresetRaw, out preset))
                errors.Add($"Unsupported --cycles-preset '{cyclesPresetRaw}' (expected draft, balanced, cinematic, or custom).");

            var baseCycles = CyclesRenderSettings.FromPreset(preset);

            var device = baseCycles.Device;
            if (!string.IsNullOrWhiteSpace(cyclesDeviceRaw) && !TryParseCyclesDevice(cyclesDeviceRaw, out device))
                errors.Add($"Unsupported --cycles-device '{cyclesDeviceRaw}' (expected auto, cpu, cuda, optix, hip, oneapi, or metal).");

            var denoiser = baseCycles.Denoiser;
            if (!string.IsNullOrWhiteSpace(denoiserRaw) && !TryParseCyclesDenoiser(denoiserRaw, out denoiser))
                errors.Add($"Unsupported --denoiser '{denoiserRaw}' (expected oidn, optix, or none).");

            var colorMgmt = baseCycles.ColorManagement;
            if (!string.IsNullOrWhiteSpace(colorMgmtRaw) && !TryParseCyclesColorManagement(colorMgmtRaw, out colorMgmt))
                errors.Add($"Unsupported --color-management '{colorMgmtRaw}' (expected agx, filmic, or standard).");

            cyclesSettings = baseCycles with
            {
                QualityPreset = cyclesSamples.HasValue || cyclesMaxBounces.HasValue ? CyclesQualityPreset.Custom : preset,
                Samples = cyclesSamples ?? baseCycles.Samples,
                MaxBounces = cyclesMaxBounces ?? baseCycles.MaxBounces,
                Device = device,
                Denoiser = denoiser,
                ColorManagement = colorMgmt,
                UseTransparentBackground = transparentBg,
                UseMotionBlur = motionBlur,
                KeepIntermediateFiles = keepStaging,
                SaveBlendFilePath = saveBlendPath,
                BlenderExecutablePath = blenderPath
            };
        }

        var settings = new RenderExportSettings
        {
            OutputPath = outputPath ?? string.Empty,
            OutputKind = outputKind,
            Width = width,
            Height = height,
            FramesPerSecond = fps,
            StartTimeSeconds = startSeconds,
            EndTimeSeconds = endSeconds,
            StartFrameOneBased = startFrameOneBased,
            EndFrameOneBased = endFrameOneBased,
            LookbookOverride = lookbookOverride,
            VideoCodec = codec,
            Crf = crf,
            FfmpegExecutablePath = ffmpegPath,
            EncoderBackend = encoderBackend,
            UseAsyncPipeline = useAsyncPipeline,
            RenderEngine = renderEngine,
            CyclesSettings = cyclesSettings
        };

        errors.AddRange(settings.Validate());

        if (errors.Count > 0)
        {
            return new CliRenderParseResult
            {
                IsRenderCommand = true,
                Errors = errors
            };
        }

        return new CliRenderParseResult
        {
            IsRenderCommand = true,
            Request = new CliRenderRequest
            {
                ProjectArchivePath = projectPath!,
                Settings = settings
            }
        };
    }

    private static bool TryParseOutputKind(string raw, out RenderOutputKind kind)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "png":
                kind = RenderOutputKind.PngSequence;
                return true;
            case "exr":
                kind = RenderOutputKind.ExrSequence;
                return true;
            case "mp4":
                kind = RenderOutputKind.Mp4Video;
                return true;
            case "webm":
                kind = RenderOutputKind.WebMVideo;
                return true;
            case "mkv":
                kind = RenderOutputKind.MkvVideo;
                return true;
            default:
                kind = RenderOutputKind.Mp4Video;
                return false;
        }
    }

    private static bool TryParseLookbookPreset(string raw, out LookbookPresetId preset)
    {
        var normalized = raw.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal);
        switch (normalized)
        {
            case "soft_studio_pbr":
            case "studio_pbr":
            case "pbr":
                preset = LookbookPresetId.SoftStudioPbr;
                return true;
            case "golden_hour_rim":
            case "golden_hour":
                preset = LookbookPresetId.GoldenHourRim;
                return true;
            case "high_contrast_noir":
            case "noir":
                preset = LookbookPresetId.HighContrastNoir;
                return true;
            case "anime_cel_ink_outlines":
            case "anime_cel":
            case "anime":
            case "stylized":
                preset = LookbookPresetId.AnimeCelInkOutlines;
                return true;
            case "clay_mannequin":
            case "clay":
                preset = LookbookPresetId.ClayMannequin;
                return true;
            default:
                preset = LookbookPresetId.SoftStudioPbr;
                return false;
        }
    }

    private static bool TryParseEncoderBackend(string raw, out VideoEncoderBackend backend)
    {
        switch (raw.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal))
        {
            case "auto":
            case "gpu":
                backend = VideoEncoderBackend.Auto;
                return true;
            case "cpu":
            case "software":
            case "sw":
                backend = VideoEncoderBackend.CpuSoftware;
                return true;
            case "nvenc":
            case "nvidia":
                backend = VideoEncoderBackend.Nvenc;
                return true;
            case "vaapi":
                backend = VideoEncoderBackend.Vaapi;
                return true;
            case "amf":
            case "amd":
                backend = VideoEncoderBackend.Amf;
                return true;
            case "qsv":
            case "intel":
            case "quicksync":
                backend = VideoEncoderBackend.Qsv;
                return true;
            case "videotoolbox":
            case "apple":
            case "vt":
                backend = VideoEncoderBackend.VideoToolbox;
                return true;
            default:
                backend = VideoEncoderBackend.Auto;
                return false;
        }
    }

    private static bool TryParseRenderEngine(string raw, out RenderEngineKind engine)
    {
        switch (raw.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal))
        {
            case "godot":
            case "realtime":
            case "real_time":
            case "pbr":
                engine = RenderEngineKind.GodotRealTime;
                return true;
            case "cycles":
            case "blender":
            case "blender_cycles":
            case "offline":
            case "pathtracer":
                engine = RenderEngineKind.BlenderCycles;
                return true;
            default:
                engine = RenderEngineKind.GodotRealTime;
                return false;
        }
    }

    private static bool TryParseCyclesPreset(string raw, out CyclesQualityPreset preset)
    {
        switch (raw.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal))
        {
            case "draft":
            case "draft_preview":
            case "preview":
                preset = CyclesQualityPreset.DraftPreview;
                return true;
            case "balanced":
            case "standard":
            case "medium":
                preset = CyclesQualityPreset.Balanced;
                return true;
            case "cinematic":
            case "high":
            case "final":
                preset = CyclesQualityPreset.Cinematic;
                return true;
            case "custom":
                preset = CyclesQualityPreset.Custom;
                return true;
            default:
                preset = CyclesQualityPreset.Balanced;
                return false;
        }
    }

    private static bool TryParseCyclesDevice(string raw, out CyclesDevicePreference device)
    {
        switch (raw.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal))
        {
            case "auto":
            case "gpu":
            case "auto_gpu":
                device = CyclesDevicePreference.AutoGpu;
                return true;
            case "cpu":
                device = CyclesDevicePreference.Cpu;
                return true;
            case "cuda":
                device = CyclesDevicePreference.Cuda;
                return true;
            case "optix":
                device = CyclesDevicePreference.OptiX;
                return true;
            case "hip":
            case "amd":
                device = CyclesDevicePreference.Hip;
                return true;
            case "oneapi":
            case "intel":
                device = CyclesDevicePreference.OneApi;
                return true;
            case "metal":
            case "apple":
                device = CyclesDevicePreference.Metal;
                return true;
            default:
                device = CyclesDevicePreference.AutoGpu;
                return false;
        }
    }

    private static bool TryParseCyclesDenoiser(string raw, out CyclesDenoiserMode denoiser)
    {
        switch (raw.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal))
        {
            case "oidn":
            case "openimagedenoise":
            case "open_image_denoise":
                denoiser = CyclesDenoiserMode.OpenImageDenoise;
                return true;
            case "optix":
                denoiser = CyclesDenoiserMode.OptiX;
                return true;
            case "none":
            case "off":
                denoiser = CyclesDenoiserMode.None;
                return true;
            default:
                denoiser = CyclesDenoiserMode.OpenImageDenoise;
                return false;
        }
    }

    private static bool TryParseCyclesColorManagement(string raw, out CyclesColorManagementMode mode)
    {
        switch (raw.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal))
        {
            case "agx":
                mode = CyclesColorManagementMode.AgX;
                return true;
            case "filmic":
                mode = CyclesColorManagementMode.Filmic;
                return true;
            case "standard":
                mode = CyclesColorManagementMode.Standard;
                return true;
            default:
                mode = CyclesColorManagementMode.AgX;
                return false;
        }
    }
}
