using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using ModularRender.Core.Export;

namespace ModularRender.Core.Physics;

/// <summary>
/// Result of converting an Alembic (<c>.abc</c>) Mantaflow liquid cache into a numbered <c>.glb</c> frame
/// sequence via headless Blender CLI for live Godot viewport preview and 3D export.
/// </summary>
public sealed record AlembicConversionResult(
    bool Succeeded,
    string? FirstFrameGlbPath,
    int FrameCount,
    string? BlenderPath,
    string? ErrorMessage = null);

/// <summary>
/// JSON-serializable runtime configuration passed to the embedded <c>alembic_to_glb.py</c> Blender script.
/// </summary>
public sealed record BlenderAlembicScriptConfig
{
    [JsonPropertyName("input_abc")]
    public string InputAbc { get; init; } = string.Empty;

    [JsonPropertyName("output_dir")]
    public string OutputDir { get; init; } = string.Empty;

    [JsonPropertyName("max_frames")]
    public int MaxFrames { get; init; } = 600;

    [JsonPropertyName("file_prefix")]
    public string FilePrefix { get; init; } = "liquid_";
}

/// <summary>
/// Pure-C# headless Blender CLI bridge converting Blender Mantaflow / DCC Alembic (<c>.abc</c>) liquid
/// mesh caches into deterministic numbered <c>.glb</c> frame sequences for real-time viewport scrubbing.
/// </summary>
public static class BlenderAlembicBridge
{
    public const string ProgressMarkerPrefix = "[MR_ABC_FRAME]";

    private static readonly JsonSerializerOptions ConfigJsonOptions = new()
    {
        WriteIndented = false
    };

    /// <summary>
    /// Returns the unmodified embedded Alembic-to-GLB Blender script (<c>alembic_to_glb.py</c>).
    /// </summary>
    public static string GetAlembicToGlbSequenceScriptSource() =>
        BlenderScriptResources.LoadScript(BlenderScriptResources.AlembicToGlbScriptName);

    /// <summary>
    /// Builds the typed JSON configuration consumed by <c>alembic_to_glb.py</c>.
    /// </summary>
    public static BlenderAlembicScriptConfig BuildAlembicConfig(
        int maxFrames = 600,
        string filePrefix = "liquid_",
        string? inputAbcPath = null,
        string? outputDirectory = null)
    {
        var cleanedPrefix = (filePrefix ?? string.Empty)
            .Replace("\0", string.Empty, StringComparison.Ordinal)
            .Replace("\r", string.Empty, StringComparison.Ordinal)
            .Replace("\n", string.Empty, StringComparison.Ordinal);

        return new BlenderAlembicScriptConfig
        {
            InputAbc = string.IsNullOrWhiteSpace(inputAbcPath) ? string.Empty : Path.GetFullPath(inputAbcPath),
            OutputDir = string.IsNullOrWhiteSpace(outputDirectory) ? string.Empty : Path.GetFullPath(outputDirectory),
            MaxFrames = Math.Clamp(maxFrames, 1, 10000),
            FilePrefix = string.IsNullOrWhiteSpace(cleanedPrefix) ? "liquid_" : cleanedPrefix
        };
    }

    /// <summary>
    /// Serializes a <see cref="BlenderAlembicScriptConfig"/> to compact UTF-8 JSON for <c>--config</c> passing.
    /// </summary>
    public static string SerializeAlembicConfig(BlenderAlembicScriptConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return JsonSerializer.Serialize(config, ConfigJsonOptions);
    }

    /// <summary>
    /// Returns the embedded Blender 3.6–5.x Alembic-to-GLB Python script with default parameters serialized
    /// safely into <c>DEFAULT_CONFIG_JSON</c>; runtime execution via <see cref="ConvertAlembicToGlbSequenceAsync"/>
    /// writes the unmodified embedded script and passes a JSON config file via <c>--config</c>.
    /// </summary>
    public static string BuildAlembicToGlbSequenceScript(int maxFrames = 600, string filePrefix = "liquid_")
    {
        var configJson = SerializeAlembicConfig(BuildAlembicConfig(maxFrames, filePrefix));
        return BlenderScriptResources.WithDefaultConfigJson(GetAlembicToGlbSequenceScriptSource(), configJson);
    }

    /// <summary>
    /// Runs headless Blender to bake <paramref name="inputAbcPath"/> into numbered <c>.glb</c> meshes inside
    /// <paramref name="outputDirectory"/> using JSON config passing.
    /// </summary>
    public static async Task<AlembicConversionResult> ConvertAlembicToGlbSequenceAsync(
        string inputAbcPath,
        string outputDirectory,
        string? configuredBlenderPath = null,
        int maxFrames = 600,
        Action<int, int>? onFrameBaked = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputAbcPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);

        var blenderPath = BlenderCliExporter.DiscoverBlenderPath(configuredBlenderPath);
        if (string.IsNullOrWhiteSpace(blenderPath))
        {
            return new AlembicConversionResult(
                Succeeded: false,
                FirstFrameGlbPath: null,
                FrameCount: 0,
                BlenderPath: null,
                ErrorMessage: "Blender executable was not found. Configure Blender Path in Settings to bake Alembic (.abc) liquid previews.");
        }

        if (!File.Exists(inputAbcPath))
        {
            return new AlembicConversionResult(
                Succeeded: false,
                FirstFrameGlbPath: null,
                FrameCount: 0,
                BlenderPath: blenderPath,
                ErrorMessage: $"Alembic cache not found: {inputAbcPath}");
        }

        Directory.CreateDirectory(outputDirectory);
        var runToken = Guid.NewGuid().ToString("N");
        var scriptPath = Path.Combine(Path.GetTempPath(), $"mr_abc_bake_{runToken}.py");
        var configPath = Path.Combine(Path.GetTempPath(), $"mr_abc_config_{runToken}.json");
        var stderrBuffer = new StringBuilder();

        try
        {
            var config = BuildAlembicConfig(maxFrames, "liquid_", inputAbcPath, outputDirectory);
            await File.WriteAllTextAsync(scriptPath, GetAlembicToGlbSequenceScriptSource(), cancellationToken);
            await File.WriteAllTextAsync(configPath, SerializeAlembicConfig(config), cancellationToken);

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
                return new AlembicConversionResult(false, null, 0, blenderPath, "Failed to start headless Blender process.");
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
                    var trimmed = line.Trim();
                    if (!trimmed.StartsWith(ProgressMarkerPrefix, StringComparison.Ordinal))
                        continue;

                    var payload = trimmed[ProgressMarkerPrefix.Length..].Trim();
                    var slash = payload.IndexOf('/');
                    if (slash > 0 &&
                        int.TryParse(payload[..slash], NumberStyles.Integer, CultureInfo.InvariantCulture, out var done) &&
                        int.TryParse(payload[(slash + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var total))
                    {
                        onFrameBaked?.Invoke(done, Math.Max(1, total));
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
                        if (stderrBuffer.Length < 16384)
                            stderrBuffer.AppendLine(line);
                    }
                }
            }, CancellationToken.None);

            await proc.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(stdoutTask, stderrTask);
            cancellationToken.ThrowIfCancellationRequested();

            if (proc.ExitCode != 0)
            {
                var detail = stderrBuffer.ToString().Trim();
                if (detail.Length > 500)
                    detail = detail[^500..];
                return new AlembicConversionResult(
                    false,
                    null,
                    0,
                    blenderPath,
                    $"Blender Alembic bake exited with code {proc.ExitCode}. {detail}");
            }

            var info = LiquidCacheScanner.InspectSource(outputDirectory);
            if (!info.Exists || info.FrameFiles.Count == 0)
            {
                return new AlembicConversionResult(
                    false,
                    null,
                    0,
                    blenderPath,
                    "Blender completed Alembic bake, but no .glb frames were produced.");
            }

            return new AlembicConversionResult(
                Succeeded: true,
                FirstFrameGlbPath: info.FrameFiles[0],
                FrameCount: info.FrameFiles.Count,
                BlenderPath: blenderPath);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new AlembicConversionResult(false, null, 0, blenderPath, ex.Message);
        }
        finally
        {
            try
            {
                if (File.Exists(scriptPath))
                    File.Delete(scriptPath);
                if (File.Exists(configPath))
                    File.Delete(configPath);
            }
            catch (Exception)
            {
                // Ignore temp cleanup failure.
            }
        }
    }
}
