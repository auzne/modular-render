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
        var useAsyncPipeline = true;
        int fps = 30;
        int width = 1280;
        int height = 720;
        int crf = 18;
        float startSeconds = 0f;
        float? endSeconds = null;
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

        var settings = new RenderExportSettings
        {
            OutputPath = outputPath ?? string.Empty,
            OutputKind = outputKind,
            Width = width,
            Height = height,
            FramesPerSecond = fps,
            StartTimeSeconds = startSeconds,
            EndTimeSeconds = endSeconds,
            LookbookOverride = lookbookOverride,
            VideoCodec = codec,
            Crf = crf,
            FfmpegExecutablePath = ffmpegPath,
            EncoderBackend = encoderBackend,
            UseAsyncPipeline = useAsyncPipeline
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
}
