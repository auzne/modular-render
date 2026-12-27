using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using ModularRender.Core.Export;

namespace ModularRender.Mcp;

public sealed record HeadlessInvocationSpec(
    string ExecutablePath,
    IReadOnlyList<string> Arguments,
    string RunnerKind);

public sealed record HeadlessExecutionResult(
    bool Succeeded,
    bool DryRun,
    int? ExitCode,
    string? ExecutablePath,
    IReadOnlyList<string> Arguments,
    string CommandLinePreview,
    string StdOut,
    string StdErr,
    IReadOnlyList<string> ValidationErrors,
    IReadOnlyList<string> CompileDiagnostics);

/// <summary>
/// Resolves a Modular Render standalone binary or <c>godot --headless --path &lt;app&gt;</c> runner,
/// builds validated CLI arguments, and executes or dry-runs headless <c>--render</c> and <c>--export-3d</c> jobs.
/// </summary>
public static class HeadlessProcessRunner
{
    public static HeadlessInvocationSpec? ResolveRunner(
        ToolkitEnvironment env,
        IReadOnlyList<string> appArguments)
    {
        ArgumentNullException.ThrowIfNull(env);
        ArgumentNullException.ThrowIfNull(appArguments);

        // 1. Explicit packaged Modular Render binary (--app-bin or MODULAR_RENDER_BIN)
        var appBin = !string.IsNullOrWhiteSpace(env.Options.AppExecutablePath)
            ? env.Options.AppExecutablePath
            : Environment.GetEnvironmentVariable("MODULAR_RENDER_BIN");

        if (!string.IsNullOrWhiteSpace(appBin) && File.Exists(appBin))
        {
            var fullArgs = new List<string> { "--headless", "--quit" };
            fullArgs.AddRange(appArguments);
            return new HeadlessInvocationSpec(Path.GetFullPath(appBin), fullArgs, "packaged_app");
        }

        // 2. Sibling packaged app binary inside a release archive (<release>/mcp/modular-render-mcp)
        var bundledBin = env.FindBundledAppExecutable();
        if (!string.IsNullOrWhiteSpace(bundledBin) && File.Exists(bundledBin))
        {
            var fullArgs = new List<string> { "--headless", "--quit" };
            fullArgs.AddRange(appArguments);
            return new HeadlessInvocationSpec(bundledBin, fullArgs, "packaged_app");
        }

        // 3. Source-tree Godot 4 (.NET) invocation: godot --headless --path src/ModularRender.App -- <appArgs>
        var projectDir = env.FindGodotProjectDirectory();
        var godotBin = ResolveGodotBinary(env.Options.GodotExecutablePath);
        if (projectDir is not null && godotBin is not null)
        {
            var fullArgs = new List<string> { "--headless", "--path", projectDir, "--" };
            fullArgs.AddRange(appArguments);
            return new HeadlessInvocationSpec(godotBin, fullArgs, "godot_headless");
        }

        return null;
    }

    public static HeadlessExecutionResult Execute(
        ToolkitEnvironment env,
        IReadOnlyList<string> appArguments,
        bool dryRun,
        int timeoutSeconds,
        IReadOnlyList<string> compileDiagnostics)
    {
        var runner = ResolveRunner(env, appArguments);
        if (runner is null)
        {
            var fallbackPreview = FormatCommandPreview("modular-render", ["--headless", "--quit", .. appArguments]);
            if (dryRun)
            {
                return new HeadlessExecutionResult(
                    Succeeded: true,
                    DryRun: true,
                    ExitCode: null,
                    ExecutablePath: null,
                    Arguments: ["--headless", "--quit", .. appArguments],
                    CommandLinePreview: fallbackPreview,
                    StdOut: string.Empty,
                    StdErr: "Dry-run only: no local Modular Render binary or godot executable was detected on PATH.",
                    ValidationErrors: [],
                    CompileDiagnostics: compileDiagnostics);
            }

            return new HeadlessExecutionResult(
                Succeeded: false,
                DryRun: false,
                ExitCode: null,
                ExecutablePath: null,
                Arguments: appArguments,
                CommandLinePreview: fallbackPreview,
                StdOut: string.Empty,
                StdErr: "Could not locate a Modular Render binary (--app-bin / MODULAR_RENDER_BIN) or a Godot 4 (.NET) executable (--godot-bin / GODOT_BIN / PATH).",
                ValidationErrors: [],
                CompileDiagnostics: compileDiagnostics);
        }

        var preview = FormatCommandPreview(runner.ExecutablePath, runner.Arguments);
        if (dryRun)
        {
            return new HeadlessExecutionResult(
                Succeeded: true,
                DryRun: true,
                ExitCode: null,
                ExecutablePath: runner.ExecutablePath,
                Arguments: runner.Arguments,
                CommandLinePreview: preview,
                StdOut: string.Empty,
                StdErr: string.Empty,
                ValidationErrors: [],
                CompileDiagnostics: compileDiagnostics);
        }

        var psi = new ProcessStartInfo
        {
            FileName = runner.ExecutablePath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = env.WorkspaceRootFull
        };
        foreach (var arg in runner.Arguments)
            psi.ArgumentList.Add(arg);

        const int maxCapturedChars = 256 * 1024;
        var outputLock = new object();
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        using var proc = new Process { StartInfo = psi };
        proc.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (outputLock)
                {
                    if (stdout.Length < maxCapturedChars)
                        stdout.AppendLine(e.Data);
                }
            }
        };
        proc.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (outputLock)
                {
                    if (stderr.Length < maxCapturedChars)
                        stderr.AppendLine(e.Data);
                }
            }
        };

        proc.Start();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        var clampedTimeoutMs = Math.Clamp(timeoutSeconds, 5, 3600) * 1000;
        var exited = proc.WaitForExit(clampedTimeoutMs);
        if (!exited)
        {
            try { proc.Kill(entireProcessTree: true); }
            catch (Exception) { /* Ignore kill race. */ }

            string outText;
            string errText;
            lock (outputLock)
            {
                outText = stdout.ToString();
                errText = stderr.ToString();
            }

            return new HeadlessExecutionResult(
                Succeeded: false,
                DryRun: false,
                ExitCode: null,
                ExecutablePath: runner.ExecutablePath,
                Arguments: runner.Arguments,
                CommandLinePreview: preview,
                StdOut: TruncateOutput(outText),
                StdErr: $"Process timed out after {timeoutSeconds}s.\n{TruncateOutput(errText)}",
                ValidationErrors: [],
                CompileDiagnostics: compileDiagnostics);
        }

        proc.WaitForExit();
        string finalOut;
        string finalErr;
        lock (outputLock)
        {
            finalOut = stdout.ToString();
            finalErr = stderr.ToString();
        }

        return new HeadlessExecutionResult(
            Succeeded: proc.ExitCode == 0,
            DryRun: false,
            ExitCode: proc.ExitCode,
            ExecutablePath: runner.ExecutablePath,
            Arguments: runner.Arguments,
            CommandLinePreview: preview,
            StdOut: TruncateOutput(finalOut),
            StdErr: TruncateOutput(finalErr),
            ValidationErrors: [],
            CompileDiagnostics: compileDiagnostics);
    }

    public static IReadOnlyList<string> BuildRenderAppArguments(
        string projectPath,
        string outputPath,
        string? format = null,
        int? width = null,
        int? height = null,
        int? fps = null,
        string? engine = null,
        string? lookbook = null,
        string? encoder = null,
        string? cyclesPreset = null,
        int? samples = null,
        float? startSeconds = null,
        float? endSeconds = null,
        string? frameRange = null,
        bool noVsync = false,
        int? crf = null,
        string? codec = null,
        string? cyclesDevice = null,
        string? denoiser = null,
        string? colorManagement = null,
        bool transparentBg = false,
        bool motionBlur = false,
        string? saveBlendPath = null)
    {
        var args = new List<string> { "--render", projectPath, "--out", outputPath };
        if (!string.IsNullOrWhiteSpace(format))
        {
            args.Add("--format");
            args.Add(format.Trim());
        }
        if (width is int w)
        {
            args.Add("--width");
            args.Add(w.ToString(CultureInfo.InvariantCulture));
        }
        if (height is int h)
        {
            args.Add("--height");
            args.Add(h.ToString(CultureInfo.InvariantCulture));
        }
        if (fps is int f)
        {
            args.Add("--fps");
            args.Add(f.ToString(CultureInfo.InvariantCulture));
        }
        if (!string.IsNullOrWhiteSpace(engine))
        {
            args.Add("--engine");
            args.Add(engine.Trim());
        }
        if (!string.IsNullOrWhiteSpace(lookbook))
        {
            args.Add("--lookbook");
            args.Add(lookbook.Trim());
        }
        if (!string.IsNullOrWhiteSpace(encoder))
        {
            args.Add("--encoder");
            args.Add(encoder.Trim());
        }
        if (!string.IsNullOrWhiteSpace(codec))
        {
            args.Add("--codec");
            args.Add(codec.Trim());
        }
        if (crf is int c)
        {
            args.Add("--crf");
            args.Add(c.ToString(CultureInfo.InvariantCulture));
        }
        if (!string.IsNullOrWhiteSpace(cyclesPreset))
        {
            args.Add("--cycles-preset");
            args.Add(cyclesPreset.Trim());
        }
        if (samples is int s)
        {
            args.Add("--samples");
            args.Add(s.ToString(CultureInfo.InvariantCulture));
        }
        if (!string.IsNullOrWhiteSpace(cyclesDevice))
        {
            args.Add("--cycles-device");
            args.Add(cyclesDevice.Trim());
        }
        if (!string.IsNullOrWhiteSpace(denoiser))
        {
            args.Add("--denoiser");
            args.Add(denoiser.Trim());
        }
        if (!string.IsNullOrWhiteSpace(colorManagement))
        {
            args.Add("--color-management");
            args.Add(colorManagement.Trim());
        }
        if (transparentBg)
            args.Add("--transparent-bg");
        if (motionBlur)
            args.Add("--motion-blur");
        if (!string.IsNullOrWhiteSpace(saveBlendPath))
        {
            args.Add("--save-blend");
            args.Add(saveBlendPath.Trim());
        }
        if (startSeconds is float st)
        {
            args.Add("--start");
            args.Add(st.ToString("0.###", CultureInfo.InvariantCulture));
        }
        if (endSeconds is float en)
        {
            args.Add("--end");
            args.Add(en.ToString("0.###", CultureInfo.InvariantCulture));
        }
        if (!string.IsNullOrWhiteSpace(frameRange))
        {
            args.Add("--frame-range");
            args.Add(frameRange.Trim());
        }
        if (noVsync)
            args.Add("--no-vsync");

        return args;
    }

    public static IReadOnlyList<string> BuildBatchRenderAppArguments(
        string queueFilePath,
        bool? stopOnError = null)
    {
        var args = new List<string> { "--render-batch", queueFilePath };
        if (stopOnError is true)
            args.Add("--stop-on-error");
        else if (stopOnError is false)
            args.Add("--continue-on-error");
        return args;
    }

    public static IReadOnlyList<string> BuildExport3DAppArguments(
        string projectPath,
        string outputPath,
        string? format = null,
        string? preset = null,
        string? backend = null,
        int? fps = null,
        bool writeSidecar = false,
        float? startSeconds = null,
        float? endSeconds = null,
        bool includeFloor = false,
        bool noCharacters = false,
        bool noProps = false,
        bool noScenery = false,
        bool noCamera = false,
        bool noLights = false,
        bool noBlendshapes = false)
    {
        var args = new List<string> { "--export-3d", projectPath, "--out", outputPath };
        if (!string.IsNullOrWhiteSpace(format))
        {
            args.Add("--format");
            args.Add(format.Trim());
        }
        if (!string.IsNullOrWhiteSpace(preset))
        {
            args.Add("--preset");
            args.Add(preset.Trim());
        }
        if (!string.IsNullOrWhiteSpace(backend))
        {
            args.Add("--backend");
            args.Add(backend.Trim());
        }
        if (fps is int f)
        {
            args.Add("--fps");
            args.Add(f.ToString(CultureInfo.InvariantCulture));
        }
        if (writeSidecar)
            args.Add("--sidecar");
        if (includeFloor)
            args.Add("--include-floor");
        if (noCharacters)
            args.Add("--no-characters");
        if (noProps)
            args.Add("--no-props");
        if (noScenery)
            args.Add("--no-scenery");
        if (noCamera)
            args.Add("--no-camera");
        if (noLights)
            args.Add("--no-lights");
        if (noBlendshapes)
            args.Add("--no-blendshapes");
        if (startSeconds is float st)
        {
            args.Add("--start");
            args.Add(st.ToString("0.###", CultureInfo.InvariantCulture));
        }
        if (endSeconds is float en)
        {
            args.Add("--end");
            args.Add(en.ToString("0.###", CultureInfo.InvariantCulture));
        }

        return args;
    }

    private static string? ResolveGodotBinary(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath))
            return Path.GetFullPath(explicitPath);

        var envGodot = Environment.GetEnvironmentVariable("GODOT_BIN");
        if (!string.IsNullOrWhiteSpace(envGodot) && File.Exists(envGodot))
            return Path.GetFullPath(envGodot);

        string[] candidates = OperatingSystem.IsWindows()
            ? ["godot-mono.exe", "godot4.exe", "godot.exe"]
            : ["godot-mono", "godot4", "godot"];

        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var name in candidates)
            {
                var full = Path.Combine(dir, name);
                if (File.Exists(full))
                    return full;
            }
        }

        return null;
    }

    private static string FormatCommandPreview(string executable, IReadOnlyList<string> args)
    {
        var sb = new StringBuilder();
        sb.Append(QuoteIfNeeded(executable));
        foreach (var arg in args)
        {
            sb.Append(' ');
            sb.Append(QuoteIfNeeded(arg));
        }

        return sb.ToString();
    }

    private static string QuoteIfNeeded(string token) =>
        token.Contains(' ', StringComparison.Ordinal) || token.Contains('"', StringComparison.Ordinal)
            ? $"\"{token.Replace("\"", "\\\"", StringComparison.Ordinal)}\""
            : token;

    private static string TruncateOutput(string text, int maxChars = 12000)
    {
        if (text.Length <= maxChars)
            return text;

        return text[^maxChars..];
    }
}
