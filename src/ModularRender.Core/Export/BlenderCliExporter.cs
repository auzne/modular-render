using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace ModularRender.Core.Export;

/// <summary>
/// Result of running optional headless Blender CLI 3D format conversion.
/// </summary>
public sealed record BlenderCliExportResult(
    bool Succeeded,
    string? BlenderPath,
    string? ErrorMessage = null,
    string? StandardOutput = null);

/// <summary>
/// JSON-serializable runtime configuration passed to the embedded <c>export_convert.py</c> Blender script.
/// </summary>
public sealed record BlenderConversionScriptConfig
{
    [JsonPropertyName("input_glb")]
    public string InputGlb { get; init; } = string.Empty;

    [JsonPropertyName("output_path")]
    public string OutputPath { get; init; } = string.Empty;

    [JsonPropertyName("fps")]
    public int Fps { get; init; } = 30;

    [JsonPropertyName("format")]
    public string Format { get; init; } = "glb";

    [JsonPropertyName("embed_textures")]
    public bool EmbedTextures { get; init; } = true;

    [JsonPropertyName("path_mode")]
    public string PathMode { get; init; } = "COPY";

    [JsonPropertyName("fbx_scale")]
    public float FbxScale { get; init; } = 1.0f;
}

/// <summary>
/// Cross-platform discovery and optional headless Blender CLI exporter bridging an intermediate
/// <c>.glb</c> scene to <c>.fbx</c>, <c>.usda</c>, <c>.usdz</c>, or <c>.gltf</c> when the user
/// opts into <see cref="Scene3DExportBackend.BlenderCli"/> (and reusable foundation for Step 4.5 Cycles).
/// </summary>
public static class BlenderCliExporter
{
    public const string EnvironmentVariableName = "MODULAR_RENDER_BLENDER";

    private static readonly JsonSerializerOptions ConfigJsonOptions = new()
    {
        WriteIndented = false
    };

    /// <summary>
    /// Discovers a Blender executable from an explicit override, <c>MODULAR_RENDER_BLENDER</c>,
    /// <c>PATH</c>, or standard OS install locations. Returns <c>null</c> when Blender is not installed.
    /// </summary>
    public static string? DiscoverBlenderPath(string? configuredOverridePath = null)
    {
        var exeName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "blender.exe" : "blender";

        static string? ResolveCandidate(string? raw, string exe)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;
            var trimmed = raw.Trim().Trim('"');
            if (File.Exists(trimmed))
                return Path.GetFullPath(trimmed);
            if (Directory.Exists(trimmed))
            {
                var nested = Path.Combine(trimmed, exe);
                if (File.Exists(nested))
                    return Path.GetFullPath(nested);
            }

            return null;
        }

        if (ResolveCandidate(configuredOverridePath, exeName) is string explicitPath)
            return explicitPath;

        if (ResolveCandidate(Environment.GetEnvironmentVariable(EnvironmentVariableName), exeName) is string envPath)
            return envPath;

        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (ResolveCandidate(dir, exeName) is string fromPath)
                    return fromPath;
            }
        }

        foreach (var candidate in EnumerateStandardInstallLocations())
        {
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    /// <summary>
    /// Queries <c>blender --version</c> to return the first version line (e.g. <c>"Blender 4.3.2"</c>), or <c>null</c> on failure.
    /// </summary>
    public static async Task<string?> ProbeVersionAsync(
        string? configuredOverridePath = null,
        CancellationToken cancellationToken = default)
    {
        var blenderPath = DiscoverBlenderPath(configuredOverridePath);
        if (string.IsNullOrWhiteSpace(blenderPath))
            return null;

        try
        {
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
            proc.StartInfo.ArgumentList.Add("--version");
            if (!proc.Start())
                return null;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));
            using var killReg = timeoutCts.Token.Register(() =>
            {
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch (Exception) { }
            });

            var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            await proc.WaitForExitAsync(timeoutCts.Token);
            var output = await stdoutTask;
            _ = await stderrTask;
            if (proc.ExitCode != 0 || string.IsNullOrWhiteSpace(output))
                return null;

            using var reader = new StringReader(output);
            var firstLine = reader.ReadLine()?.Trim();
            return string.IsNullOrWhiteSpace(firstLine) ? null : firstLine;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Returns the unmodified embedded Blender conversion script (<c>export_convert.py</c>).
    /// </summary>
    public static string GetConversionScriptSource() =>
        BlenderScriptResources.LoadScript(BlenderScriptResources.ExportConvertScriptName);

    /// <summary>
    /// Builds the typed JSON configuration consumed by <c>export_convert.py</c>.
    /// </summary>
    public static BlenderConversionScriptConfig BuildConversionConfig(
        Scene3DExportSettings settings,
        string? inputGlbPath = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return new BlenderConversionScriptConfig
        {
            InputGlb = string.IsNullOrWhiteSpace(inputGlbPath) ? string.Empty : Path.GetFullPath(inputGlbPath),
            OutputPath = string.IsNullOrWhiteSpace(settings.OutputPath) ? string.Empty : Path.GetFullPath(settings.OutputPath),
            Fps = Math.Clamp(settings.FramesPerSecond, 1, 240),
            Format = settings.Format.ToString().ToLowerInvariant(),
            EmbedTextures = settings.EmbedTextures,
            PathMode = settings.EmbedTextures ? "COPY" : "AUTO",
            FbxScale = 1.0f
        };
    }

    /// <summary>
    /// Serializes a <see cref="BlenderConversionScriptConfig"/> to compact UTF-8 JSON for <c>--config</c> passing.
    /// </summary>
    public static string SerializeConversionConfig(BlenderConversionScriptConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return JsonSerializer.Serialize(config, ConfigJsonOptions);
    }

    /// <summary>
    /// Returns the embedded Blender conversion script with <paramref name="settings"/> serialized into
    /// <c>DEFAULT_CONFIG_JSON</c> for standalone callers; runtime execution via <see cref="ConvertFromGlbAsync"/>
    /// writes the unmodified embedded script and passes a JSON config file via <c>--config</c>.
    /// </summary>
    public static string BuildConversionScript(Scene3DExportSettings settings)
    {
        var configJson = SerializeConversionConfig(BuildConversionConfig(settings));
        return BlenderScriptResources.WithDefaultConfigJson(GetConversionScriptSource(), configJson);
    }

    /// <summary>
    /// Runs headless Blender to convert an intermediate <paramref name="inputGlbPath"/> into
    /// <paramref name="settings"/>.<see cref="Scene3DExportSettings.OutputPath"/> using JSON config passing.
    /// </summary>
    public static async Task<BlenderCliExportResult> ConvertFromGlbAsync(
        string inputGlbPath,
        Scene3DExportSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputGlbPath);
        ArgumentNullException.ThrowIfNull(settings);

        var blenderPath = DiscoverBlenderPath(settings.BlenderExecutablePath);
        if (string.IsNullOrWhiteSpace(blenderPath))
        {
            return new BlenderCliExportResult(
                Succeeded: false,
                BlenderPath: null,
                ErrorMessage: "Blender executable was not found. Configure Blender Path in Settings or use the Native zero-dependency backend.");
        }

        if (!File.Exists(inputGlbPath))
        {
            return new BlenderCliExportResult(
                Succeeded: false,
                BlenderPath: blenderPath,
                ErrorMessage: $"Intermediate GLB scene not found: {inputGlbPath}");
        }

        var runToken = Guid.NewGuid().ToString("N");
        var tempScriptPath = Path.Combine(Path.GetTempPath(), $"mr_export_3d_{runToken}.py");
        var tempConfigPath = Path.Combine(Path.GetTempPath(), $"mr_export_3d_{runToken}.json");
        try
        {
            var config = BuildConversionConfig(settings, inputGlbPath);
            await File.WriteAllTextAsync(tempScriptPath, GetConversionScriptSource(), cancellationToken);
            await File.WriteAllTextAsync(tempConfigPath, SerializeConversionConfig(config), cancellationToken);

            var outDir = Path.GetDirectoryName(settings.OutputPath);
            if (!string.IsNullOrEmpty(outDir))
                Directory.CreateDirectory(outDir);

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
            proc.StartInfo.ArgumentList.Add(tempScriptPath);
            proc.StartInfo.ArgumentList.Add("--");
            proc.StartInfo.ArgumentList.Add("--config");
            proc.StartInfo.ArgumentList.Add(tempConfigPath);

            if (!proc.Start())
            {
                return new BlenderCliExportResult(
                    Succeeded: false,
                    BlenderPath: blenderPath,
                    ErrorMessage: "Failed to launch Blender process.");
            }

            using var killReg = cancellationToken.Register(() =>
            {
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch (Exception) { }
            });

            var stdoutTask = proc.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderrTask = proc.StandardError.ReadToEndAsync(cancellationToken);
            await proc.WaitForExitAsync(cancellationToken);

            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            if (proc.ExitCode != 0 || !File.Exists(settings.OutputPath))
            {
                var detail = !string.IsNullOrWhiteSpace(stderr) ? stderr.Trim() : stdout.Trim();
                if (detail.Length > 600)
                    detail = detail[^600..];
                return new BlenderCliExportResult(
                    Succeeded: false,
                    BlenderPath: blenderPath,
                    ErrorMessage: $"Blender CLI export exited with code {proc.ExitCode}. {detail}",
                    StandardOutput: stdout);
            }

            return new BlenderCliExportResult(
                Succeeded: true,
                BlenderPath: blenderPath,
                StandardOutput: stdout);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new BlenderCliExportResult(
                Succeeded: false,
                BlenderPath: blenderPath,
                ErrorMessage: ex.Message);
        }
        finally
        {
            try
            {
                if (File.Exists(tempScriptPath))
                    File.Delete(tempScriptPath);
                if (File.Exists(tempConfigPath))
                    File.Delete(tempConfigPath);
            }
            catch (Exception)
            {
                // Ignore temp file cleanup failure.
            }
        }
    }

    private static IEnumerable<string> EnumerateStandardInstallLocations()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var blenderRoot = string.IsNullOrEmpty(programFiles)
                ? @"C:\Program Files\Blender Foundation"
                : Path.Combine(programFiles, "Blender Foundation");
            if (Directory.Exists(blenderRoot))
            {
                string[] dirs;
                try
                {
                    dirs = Directory.GetDirectories(blenderRoot, "Blender*");
                    Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                    Array.Reverse(dirs);
                }
                catch (Exception)
                {
                    dirs = [];
                }

                foreach (var dir in dirs)
                    yield return Path.Combine(dir, "blender.exe");
            }
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            yield return "/Applications/Blender.app/Contents/MacOS/Blender";
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(home))
                yield return Path.Combine(home, "Applications/Blender.app/Contents/MacOS/Blender");
        }
        else
        {
            yield return "/usr/bin/blender";
            yield return "/usr/local/bin/blender";
            yield return "/snap/bin/blender";
        }
    }
}
