using System;
using System.Collections.Generic;
using System.Globalization;

namespace ModularRender.Core.Export;

/// <summary>
/// Parsed configuration for Headless CLI 3D Scene Export mode
/// (<c>--export-3d &lt;scene.mrender&gt; --out &lt;path.glb|.gltf|.usda|.usdz|.fbx&gt; ...</c>).
/// </summary>
public sealed record CliExport3DRequest
{
    public required string ProjectArchivePath { get; init; }
    public required Scene3DExportSettings Settings { get; init; }
}

/// <summary>
/// Result of parsing command-line arguments for <c>--export-3d</c> batch mode.
/// </summary>
public sealed record CliExport3DParseResult
{
    public bool IsExport3DCommand { get; init; }
    public CliExport3DRequest? Request { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = [];

    public bool IsValid => IsExport3DCommand && Request is not null && Errors.Count == 0;
}

/// <summary>
/// Engine-agnostic parser for Modular Render's Headless CLI <c>--export-3d</c> arguments,
/// tolerating interleaved Godot engine flags such as <c>--headless</c>, <c>--path</c>, and <c>--quit</c>.
/// </summary>
public static class CliExport3DArguments
{
    public static CliExport3DParseResult Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        string? projectPath = null;
        string? outputPath = null;
        string? formatRaw = null;
        string? presetRaw = null;
        string? backendRaw = null;
        string? blenderPath = null;
        int fps = 30;
        float startSeconds = 0f;
        float? endSeconds = null;
        bool includeCharacters = true;
        bool includeProps = true;
        bool includeScenery = true;
        bool includeFloor = false;
        bool includeCamera = true;
        bool includeLights = true;
        bool includeBlendShapes = true;
        bool embedTextures = true;
        bool writeSidecar = false;
        var hasExportFlag = false;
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
                case "--export-3d":
                    hasExportFlag = true;
                    if (TryReadValue(out var proj))
                        projectPath = proj;
                    break;

                case "--out":
                case "--output":
                    if (TryReadValue(out var outVal))
                        outputPath = outVal;
                    break;

                case "--format":
                    if (TryReadValue(out var fmt))
                        formatRaw = fmt;
                    break;

                case "--preset":
                case "--target":
                    if (TryReadValue(out var presetVal))
                        presetRaw = presetVal;
                    break;

                case "--backend":
                    if (TryReadValue(out var backendVal))
                        backendRaw = backendVal;
                    break;

                case "--blender":
                    if (TryReadValue(out var blender))
                        blenderPath = blender;
                    break;

                case "--fps":
                    if (TryReadValue(out var fpsStr) &&
                        !int.TryParse(fpsStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out fps))
                    {
                        errors.Add($"Invalid --fps value '{fpsStr}'.");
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

                case "--no-characters":
                    includeCharacters = false;
                    break;

                case "--no-props":
                    includeProps = false;
                    break;

                case "--no-scenery":
                    includeScenery = false;
                    break;

                case "--include-floor":
                    includeFloor = true;
                    break;

                case "--no-camera":
                    includeCamera = false;
                    break;

                case "--no-lights":
                    includeLights = false;
                    break;

                case "--no-blendshapes":
                    includeBlendShapes = false;
                    break;

                case "--external-textures":
                    embedTextures = false;
                    break;

                case "--sidecar":
                    writeSidecar = true;
                    break;
            }
        }

        if (!hasExportFlag)
            return new CliExport3DParseResult { IsExport3DCommand = false };

        if (string.IsNullOrWhiteSpace(projectPath))
            errors.Add("--export-3d requires a path to a .mrender project archive.");

        if (string.IsNullOrWhiteSpace(outputPath))
            errors.Add("--out is required when using --export-3d.");

        Scene3DExportFormat format;
        if (!string.IsNullOrWhiteSpace(formatRaw))
        {
            if (!TryParseFormat(formatRaw, out format))
                errors.Add($"Unsupported --format '{formatRaw}' (expected glb, gltf, usda, usdz, or fbx).");
        }
        else
        {
            format = Scene3DExportSettings.InferFormatFromPath(outputPath);
        }

        var preset = Scene3DExportTargetPreset.Blender;
        if (!string.IsNullOrWhiteSpace(presetRaw) && !TryParsePreset(presetRaw, out preset))
            errors.Add($"Unsupported --preset '{presetRaw}' (expected generic, blender, unreal, or unity).");

        var backend = Scene3DExportBackend.Native;
        if (!string.IsNullOrWhiteSpace(backendRaw) && !TryParseBackend(backendRaw, out backend))
            errors.Add($"Unsupported --backend '{backendRaw}' (expected native or blender).");

        var settings = new Scene3DExportSettings
        {
            OutputPath = outputPath ?? string.Empty,
            Format = format,
            TargetPreset = preset,
            Backend = backend,
            FramesPerSecond = fps,
            StartTimeSeconds = startSeconds,
            EndTimeSeconds = endSeconds,
            IncludeCharacters = includeCharacters,
            IncludeProps = includeProps,
            IncludeScenery = includeScenery,
            IncludeReferenceFloor = includeFloor,
            IncludeCamera = includeCamera,
            IncludeLights = includeLights,
            IncludeBlendShapes = includeBlendShapes,
            EmbedTextures = embedTextures,
            WriteSidecarManifest = writeSidecar,
            BlenderExecutablePath = blenderPath
        };

        errors.AddRange(settings.Validate());

        if (errors.Count > 0)
        {
            return new CliExport3DParseResult
            {
                IsExport3DCommand = true,
                Errors = errors
            };
        }

        return new CliExport3DParseResult
        {
            IsExport3DCommand = true,
            Request = new CliExport3DRequest
            {
                ProjectArchivePath = projectPath!,
                Settings = settings
            }
        };
    }

    private static bool TryParseFormat(string raw, out Scene3DExportFormat format)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "glb":
                format = Scene3DExportFormat.Glb;
                return true;
            case "gltf":
                format = Scene3DExportFormat.Gltf;
                return true;
            case "usda":
            case "usd":
                format = Scene3DExportFormat.Usda;
                return true;
            case "usdz":
                format = Scene3DExportFormat.Usdz;
                return true;
            case "fbx":
                format = Scene3DExportFormat.Fbx;
                return true;
            default:
                format = Scene3DExportFormat.Glb;
                return false;
        }
    }

    private static bool TryParsePreset(string raw, out Scene3DExportTargetPreset preset)
    {
        switch (raw.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal))
        {
            case "generic":
            case "standard":
                preset = Scene3DExportTargetPreset.Generic;
                return true;
            case "blender":
            case "cycles":
                preset = Scene3DExportTargetPreset.Blender;
                return true;
            case "unreal":
            case "unreal_engine":
            case "ue":
            case "ue5":
                preset = Scene3DExportTargetPreset.UnrealEngine;
                return true;
            case "unity":
                preset = Scene3DExportTargetPreset.Unity;
                return true;
            default:
                preset = Scene3DExportTargetPreset.Blender;
                return false;
        }
    }

    private static bool TryParseBackend(string raw, out Scene3DExportBackend backend)
    {
        switch (raw.Trim().ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal))
        {
            case "native":
            case "builtin":
            case "internal":
                backend = Scene3DExportBackend.Native;
                return true;
            case "blender":
            case "blender_cli":
                backend = Scene3DExportBackend.BlenderCli;
                return true;
            default:
                backend = Scene3DExportBackend.Native;
                return false;
        }
    }
}
