using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModularRender.Core.Export;

namespace ModularRender.Mcp;

/// <summary>
/// Dual-mode entrypoint for <c>modular-render-mcp</c>:
/// <list type="bullet">
/// <item><description>Default / <c>serve</c>: runs the Model Context Protocol JSON-RPC 2.0 server on <c>stdio</c>.</description></item>
/// <item><description>Direct CLI subcommands (<c>inspect-packs</c>, <c>list-lookbooks</c>, <c>list-shaders</c>, <c>list-ecosystem</c>, <c>find-path</c>, <c>create-project</c>, <c>inspect-project</c>, <c>inspect-files</c>, <c>check-health</c>, <c>relink-asset</c>, <c>auto-direct</c>, <c>analyze-audio</c>, <c>compile</c>, <c>render</c>, <c>render-batch</c>, <c>export-3d</c>, <c>compare-image</c>): execute toolkit actions and output JSON to <c>stdout</c>.</description></item>
/// </list>
/// </summary>
public static class Program
{
    private static readonly JsonSerializerOptions CliJsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static int Main(string[] args)
    {
        try
        {
            var parsed = ParseGlobalArgs(args, out var command, out var commandArgs, out var options);
            if (!parsed)
                return 2;

            if (command is "--help" or "-h" or "help")
            {
                PrintUsage();
                return 0;
            }

            if (command is "--version" or "-v" or "version")
            {
                Console.WriteLine($"{McpServer.ServerName} {GetVersion()}");
                return 0;
            }

            var env = new ToolkitEnvironment(options);
            var toolkit = new ModularRenderToolkit(env);

            if (string.IsNullOrEmpty(command) || string.Equals(command, "serve", StringComparison.OrdinalIgnoreCase))
            {
                var server = new McpServer(toolkit);
                return server.Run();
            }

            return RunCliSubcommand(toolkit, command, commandArgs);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }

    private static int RunCliSubcommand(ModularRenderToolkit toolkit, string command, IReadOnlyList<string> args)
    {
        object result;
        switch (command.ToLowerInvariant())
        {
            case "inspect-packs":
                result = toolkit.ListPacks(
                    GetFlag(args, "--pack"),
                    GetFlag(args, "--tag"),
                    GetFlag(args, "--stance"));
                break;

            case "list-lookbooks":
                result = toolkit.ListLookbooksAndPrefabs();
                break;

            case "list-shaders":
                result = toolkit.ListShaderTemplates();
                break;

            case "list-ecosystem":
                result = new
                {
                    themes = toolkit.ListThemes(),
                    plugins = toolkit.ListInstalledPlugins(),
                    marketplace = toolkit.ListMarketplaceState()
                };
                break;

            case "find-path":
            {
                var fromId = GetPositional(args, 0) ?? GetFlag(args, "--from")
                    ?? throw new ArgumentException("find-path requires <from_animation_id> <to_animation_id>.");
                var toId = GetPositional(args, 1) ?? GetFlag(args, "--to")
                    ?? throw new ArgumentException("find-path requires <from_animation_id> <to_animation_id>.");
                result = toolkit.FindAnimationPath(
                    fromId,
                    toId,
                    GetFlag(args, "--mode"),
                    GetIntFlag(args, "--max-hops") ?? 3,
                    GetIntFlag(args, "--seed") ?? 0);
                break;
            }

            case "create-project":
            {
                var outPath = GetPositional(args, 0) ?? GetFlag(args, "--out")
                    ?? throw new ArgumentException("create-project requires <output.mrender>.");
                result = toolkit.CreateProject(
                    outPath,
                    GetFlag(args, "--name") ?? "Untitled AI Scene",
                    GetIntFlag(args, "--fps") ?? 30,
                    GetFlag(args, "--lookbook"),
                    HasFlag(args, "--self-contained"));
                break;
            }

            case "inspect-project":
            {
                var projPath = GetPositional(args, 0) ?? GetFlag(args, "--project")
                    ?? throw new ArgumentException("inspect-project requires <scene.mrender>.");
                result = toolkit.InspectProject(projPath);
                break;
            }

            case "inspect-files":
            {
                var projPath = GetPositional(args, 0) ?? GetFlag(args, "--project")
                    ?? throw new ArgumentException("inspect-files requires <scene.mrender>.");
                result = toolkit.InspectProjectFiles(projPath);
                break;
            }

            case "check-health":
            {
                var projPath = GetPositional(args, 0) ?? GetFlag(args, "--project")
                    ?? throw new ArgumentException("check-health requires <scene.mrender>.");
                result = toolkit.CheckProjectHealth(projPath);
                break;
            }

            case "relink-asset":
            {
                var projPath = GetPositional(args, 0) ?? GetFlag(args, "--project")
                    ?? throw new ArgumentException("relink-asset requires <scene.mrender> --broken <path> --replacement <path>.");
                var broken = GetFlag(args, "--broken")
                    ?? throw new ArgumentException("relink-asset requires --broken <path>.");
                var replacement = GetFlag(args, "--replacement")
                    ?? throw new ArgumentException("relink-asset requires --replacement <path>.");
                result = toolkit.RelinkProjectAsset(projPath, broken, replacement, GetFlag(args, "--save"));
                break;
            }

            case "auto-direct":
            {
                var projPath = GetPositional(args, 0) ?? GetFlag(args, "--project")
                    ?? throw new ArgumentException("auto-direct requires <scene.mrender>.");
                result = toolkit.AutoDirectCameras(
                    projPath,
                    HasFlag(args, "--replace"),
                    GetFloatFlag(args, "--min-shot") ?? 1.5f,
                    GetFloatFlag(args, "--max-shot") ?? 4.5f,
                    GetFlag(args, "--save"));
                break;
            }

            case "analyze-audio":
            {
                var wavPath = GetPositional(args, 0) ?? GetFlag(args, "--wav")
                    ?? throw new ArgumentException("analyze-audio requires <audio.wav>.");
                result = toolkit.AnalyzeAudioWav(
                    wavPath,
                    GetFloatFlag(args, "--sensitivity") ?? 0.5f,
                    GetFloatFlag(args, "--min-spacing") ?? 0.25f,
                    GetIntFlag(args, "--max-beats") ?? 200);
                break;
            }

            case "compile":
            {
                var projPath = GetPositional(args, 0) ?? GetFlag(args, "--project")
                    ?? throw new ArgumentException("compile requires <scene.mrender>.");
                result = toolkit.CompileProject(projPath, GetFloatFlag(args, "--at"));
                break;
            }

            case "render":
            {
                var projPath = GetPositional(args, 0) ?? GetFlag(args, "--project")
                    ?? throw new ArgumentException("render requires <scene.mrender> --out <output>.");
                var outPath = GetFlag(args, "--out")
                    ?? throw new ArgumentException("render requires --out <output>.");
                var exec = toolkit.InvokeRender(
                    projPath,
                    outPath,
                    format: GetFlag(args, "--format"),
                    width: GetIntFlag(args, "--width"),
                    height: GetIntFlag(args, "--height"),
                    fps: GetIntFlag(args, "--fps"),
                    engine: GetFlag(args, "--engine"),
                    lookbook: GetFlag(args, "--lookbook"),
                    encoder: GetFlag(args, "--encoder"),
                    cyclesPreset: GetFlag(args, "--cycles-preset"),
                    samples: GetIntFlag(args, "--samples"),
                    startSeconds: GetFloatFlag(args, "--start"),
                    endSeconds: GetFloatFlag(args, "--end"),
                    dryRun: HasFlag(args, "--dry-run"),
                    timeoutSeconds: GetIntFlag(args, "--timeout") ?? 600,
                    frameRange: GetFlag(args, "--frame-range"),
                    noVsync: HasFlag(args, "--no-vsync"),
                    crf: GetIntFlag(args, "--crf"),
                    codec: GetFlag(args, "--codec"),
                    cyclesDevice: GetFlag(args, "--cycles-device"),
                    denoiser: GetFlag(args, "--denoiser"),
                    colorManagement: GetFlag(args, "--color-management"),
                    transparentBg: HasFlag(args, "--transparent-bg"),
                    motionBlur: HasFlag(args, "--motion-blur"),
                    saveBlendPath: GetFlag(args, "--save-blend"));
                Console.WriteLine(JsonSerializer.Serialize(exec, CliJsonOptions));
                return exec.Succeeded ? 0 : 1;
            }

            case "render-batch":
            {
                var queuePath = GetPositional(args, 0) ?? GetFlag(args, "--queue")
                    ?? throw new ArgumentException("render-batch requires <queue.mrbatch.json>.");
                bool? stopOnError = HasFlag(args, "--stop-on-error")
                    ? true
                    : HasFlag(args, "--continue-on-error")
                        ? false
                        : null;
                var exec = toolkit.InvokeBatchRender(
                    queuePath,
                    stopOnError,
                    dryRun: HasFlag(args, "--dry-run"),
                    timeoutSeconds: GetIntFlag(args, "--timeout") ?? 1800);
                Console.WriteLine(JsonSerializer.Serialize(exec, CliJsonOptions));
                return exec.Succeeded ? 0 : 1;
            }

            case "export-3d":
            {
                var projPath = GetPositional(args, 0) ?? GetFlag(args, "--project")
                    ?? throw new ArgumentException("export-3d requires <scene.mrender> --out <output>.");
                var outPath = GetFlag(args, "--out")
                    ?? throw new ArgumentException("export-3d requires --out <output>.");
                var exec = toolkit.InvokeExport3D(
                    projPath,
                    outPath,
                    format: GetFlag(args, "--format"),
                    preset: GetFlag(args, "--preset"),
                    backend: GetFlag(args, "--backend"),
                    fps: GetIntFlag(args, "--fps"),
                    writeSidecar: HasFlag(args, "--sidecar"),
                    startSeconds: GetFloatFlag(args, "--start"),
                    endSeconds: GetFloatFlag(args, "--end"),
                    dryRun: HasFlag(args, "--dry-run"),
                    timeoutSeconds: GetIntFlag(args, "--timeout") ?? 300,
                    includeFloor: HasFlag(args, "--include-floor"),
                    noCharacters: HasFlag(args, "--no-characters"),
                    noProps: HasFlag(args, "--no-props"),
                    noScenery: HasFlag(args, "--no-scenery"),
                    noCamera: HasFlag(args, "--no-camera"),
                    noLights: HasFlag(args, "--no-lights"),
                    noBlendshapes: HasFlag(args, "--no-blendshapes"));
                Console.WriteLine(JsonSerializer.Serialize(exec, CliJsonOptions));
                return exec.Succeeded ? 0 : 1;
            }

            case "compare-image":
            {
                var expectedPath = GetPositional(args, 0) ?? GetFlag(args, "--expected")
                    ?? throw new ArgumentException("compare-image requires <expected.png> <actual.png>.");
                var actualPath = GetPositional(args, 1) ?? GetFlag(args, "--actual")
                    ?? throw new ArgumentException("compare-image requires <expected.png> <actual.png>.");
                var defaults = new ImageRegressionThresholds();
                var thresholds = new ImageRegressionThresholds(
                    MaxMeanAbsoluteError: GetDoubleFlag(args, "--max-mae") ?? defaults.MaxMeanAbsoluteError,
                    MinPsnrDb: GetDoubleFlag(args, "--min-psnr") ?? defaults.MinPsnrDb,
                    MaxPerceptualHashDistance: GetIntFlag(args, "--max-dhash") ?? defaults.MaxPerceptualHashDistance,
                    MinLumaStdDev: GetDoubleFlag(args, "--min-luma-stddev") ?? defaults.MinLumaStdDev);
                var report = ImageRegressionComparer.EvaluatePngFiles(expectedPath, actualPath, thresholds);
                var payload = new
                {
                    passed = report.Passed,
                    width = report.Width,
                    height = report.Height,
                    mean_absolute_error = double.IsFinite(report.Metrics.MeanAbsoluteError)
                        ? Math.Round(report.Metrics.MeanAbsoluteError, 4)
                        : (double?)null,
                    psnr_db = double.IsPositiveInfinity(report.Metrics.PsnrDb)
                        ? (object)"Infinity"
                        : (double.IsFinite(report.Metrics.PsnrDb) ? Math.Round(report.Metrics.PsnrDb, 3) : null),
                    perceptual_hash_distance = report.Metrics.PerceptualHashDistance,
                    expected_luma_stddev = Math.Round(report.ExpectedLumaStdDev, 3),
                    actual_luma_stddev = Math.Round(report.ActualLumaStdDev, 3),
                    thresholds = new
                    {
                        max_mae = thresholds.MaxMeanAbsoluteError,
                        min_psnr_db = thresholds.MinPsnrDb,
                        max_dhash = thresholds.MaxPerceptualHashDistance,
                        min_luma_stddev = thresholds.MinLumaStdDev
                    },
                    failure_reasons = report.FailureReasons
                };
                Console.WriteLine(JsonSerializer.Serialize(payload, CliJsonOptions));
                return report.Passed ? 0 : 1;
            }

            default:
                Console.Error.WriteLine($"Unknown subcommand '{command}'. Run with --help for usage.");
                return 2;
        }

        Console.WriteLine(JsonSerializer.Serialize(result, CliJsonOptions));
        return 0;
    }

    private static bool ParseGlobalArgs(
        string[] args,
        out string command,
        out List<string> remaining,
        out ToolkitOptions options)
    {
        command = string.Empty;
        remaining = [];
        var workspace = Environment.CurrentDirectory;
        var allowAnyPath = false;
        string? packsDir = null;
        string? appBin = null;
        string? godotBin = null;
        string? godotProject = null;
        var extraPacks = new List<string>();
        var includeUserPacks = true;

        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i];
            if (string.IsNullOrEmpty(command) && token is "--help" or "-h" or "--version" or "-v")
            {
                command = token;
                options = new ToolkitOptions();
                return true;
            }

            switch (token)
            {
                case "--workspace":
                    if (i + 1 >= args.Length) { Console.Error.WriteLine("Missing value for --workspace."); options = new(); return false; }
                    workspace = args[++i];
                    continue;
                case "--allow-any-path":
                    allowAnyPath = true;
                    continue;
                case "--packs-dir":
                    if (i + 1 >= args.Length) { Console.Error.WriteLine("Missing value for --packs-dir."); options = new(); return false; }
                    packsDir = args[++i];
                    continue;
                case "--extra-pack":
                    if (i + 1 >= args.Length) { Console.Error.WriteLine("Missing value for --extra-pack."); options = new(); return false; }
                    extraPacks.Add(args[++i]);
                    continue;
                case "--no-user-packs":
                    includeUserPacks = false;
                    continue;
                case "--app-bin":
                    if (i + 1 >= args.Length) { Console.Error.WriteLine("Missing value for --app-bin."); options = new(); return false; }
                    appBin = args[++i];
                    continue;
                case "--godot-bin":
                    if (i + 1 >= args.Length) { Console.Error.WriteLine("Missing value for --godot-bin."); options = new(); return false; }
                    godotBin = args[++i];
                    continue;
                case "--godot-project":
                    if (i + 1 >= args.Length) { Console.Error.WriteLine("Missing value for --godot-project."); options = new(); return false; }
                    godotProject = args[++i];
                    continue;
            }

            if (string.IsNullOrEmpty(command) && !token.StartsWith('-'))
                command = token;
            else
                remaining.Add(token);
        }

        options = new ToolkitOptions
        {
            WorkspaceRoot = workspace,
            AllowAnyPath = allowAnyPath,
            BuiltinPacksDirectory = packsDir,
            ExtraPackPaths = extraPacks,
            IncludeUserImportedPacks = includeUserPacks,
            AppExecutablePath = appBin,
            GodotExecutablePath = godotBin,
            GodotProjectDirectory = godotProject
        };
        return true;
    }

    private static string? GetFlag(IReadOnlyList<string> args, string flagName)
    {
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (string.Equals(args[i], flagName, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }

        return null;
    }

    private static bool HasFlag(IReadOnlyList<string> args, string flagName)
    {
        for (var i = 0; i < args.Count; i++)
        {
            if (string.Equals(args[i], flagName, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static int? GetIntFlag(IReadOnlyList<string> args, string flagName)
    {
        var raw = GetFlag(args, flagName);
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    private static float? GetFloatFlag(IReadOnlyList<string> args, string flagName)
    {
        var raw = GetFlag(args, flagName);
        return float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    private static double? GetDoubleFlag(IReadOnlyList<string> args, string flagName)
    {
        var raw = GetFlag(args, flagName);
        return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;
    }

    private static string? GetPositional(IReadOnlyList<string> args, int index)
    {
        var pos = 0;
        for (var i = 0; i < args.Count; i++)
        {
            var token = args[i];
            if (token.StartsWith('-'))
            {
                if (token is not (
                    "--dry-run" or "--sidecar" or "--self-contained" or "--replace" or
                    "--no-vsync" or "--transparent-bg" or "--motion-blur" or
                    "--stop-on-error" or "--continue-on-error" or "--include-floor" or
                    "--no-characters" or "--no-props" or "--no-scenery" or
                    "--no-camera" or "--no-lights" or "--no-blendshapes"))
                {
                    i++;
                }
                continue;
            }

            if (pos == index)
                return token;
            pos++;
        }

        return null;
    }

    private static string GetVersion()
    {
        var ver = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(ver))
        {
            var plusIdx = ver.IndexOf('+');
            return plusIdx > 0 ? ver[..plusIdx] : ver;
        }

        return Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.15.1";
    }

    private static void PrintUsage()
    {
        Console.WriteLine("""
            Modular Render AI Toolkit & MCP Server (modular-render-mcp)

            Usage:
              modular-render-mcp [global options] [serve]
                Starts the Model Context Protocol (MCP) JSON-RPC 2.0 server over stdio.

              modular-render-mcp [global options] <command> [command options]
                Runs a scriptable CLI command and prints structured JSON to stdout.

            Commands:
              serve                              Run MCP JSON-RPC 2.0 server over stdin/stdout (default)
              inspect-packs [--pack ID] [--tag T] [--stance S]
              list-lookbooks                     List Lookbooks, Film LUTs, Scene Prefabs & presets
              list-shaders                       List built-in .gdshader templates & parsed uniforms
              list-ecosystem                     List themes, user plugins, and Community Marketplace state
              find-path <from_id> <to_id> [--mode shortest_path|random_bridge] [--max-hops N] [--seed N]
              create-project <out.mrender> [--name N] [--fps 30] [--lookbook L] [--self-contained]
              inspect-project <scene.mrender>    Inspect characters, layers, physics, shots, Post-FX, shaders, audio
              inspect-files <scene.mrender>      List all tracked files and report missing assets
              check-health <scene.mrender>       Run Project Doctor diagnostics with quick-fix metadata
              relink-asset <scene.mrender> --broken <path> --replacement <path> [--save <out>]
              auto-direct <scene.mrender> [--replace] [--min-shot 1.5] [--max-shot 4.5] [--save <out>]
              analyze-audio <audio.wav> [--sensitivity 0.5] [--min-spacing 0.25] [--max-beats 200]
              compile <scene.mrender> [--at SEC] Run deterministic TimelineCompiler diagnostics & sample
              render <scene.mrender> --out <path> [--engine godot|cycles] [--width W] [--height H] [--fps F] [--frame-range S:E] [--no-vsync] [--dry-run]
              render-batch <queue.mrbatch.json> [--stop-on-error|--continue-on-error] [--dry-run]
              export-3d <scene.mrender> --out <path> [--format glb|usda|usdz|fbx] [--preset blender|unreal|unity] [--dry-run]
              compare-image <expected.png> <actual.png> [--max-mae 6.0] [--min-psnr 28.0] [--max-dhash 4] [--min-luma-stddev 2.0]

            Global Options:
              --workspace <dir>                  Workspace root directory boundary (default: current directory)
              --allow-any-path                   Allow reading/writing project paths outside --workspace
              --packs-dir <dir>                  Explicit directory containing animation packs
              --extra-pack <path>                Additional pack directory or .mrpack/.mranim archive
              --no-user-packs                    Skip user-imported packs from config directory
              --app-bin <path>                   Path to packaged Modular Render executable
              --godot-bin <path>                 Path to Godot 4 (.NET) executable for source-tree runs
              --godot-project <dir>              Path to src/ModularRender.App directory
              -h, --help                         Show this help message
              -v, --version                      Print version
            """);
    }
}
