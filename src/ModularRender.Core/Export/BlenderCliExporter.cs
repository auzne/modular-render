using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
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
/// Cross-platform discovery and optional headless Blender CLI exporter bridging an intermediate
/// <c>.glb</c> scene to <c>.fbx</c>, <c>.usda</c>, <c>.usdz</c>, or <c>.gltf</c> when the user
/// opts into <see cref="Scene3DExportBackend.BlenderCli"/> (and reusable foundation for Step 4.5 Cycles).
/// </summary>
public static class BlenderCliExporter
{
    public const string EnvironmentVariableName = "MODULAR_RENDER_BLENDER";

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
    /// Generates a self-contained Blender Python conversion script importing a baked <c>.glb</c> scene
    /// and exporting <c>.fbx</c>, <c>.usda</c>, <c>.usdz</c>, <c>.gltf</c>, or <c>.glb</c>.
    /// </summary>
    public static string BuildConversionScript(Scene3DExportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var fps = Math.Clamp(settings.FramesPerSecond, 1, 240);
        var embedTextures = settings.EmbedTextures ? "True" : "False";
        var pathMode = settings.EmbedTextures ? "COPY" : "AUTO";
        var fbxScale = "1.0";
        var formatToken = settings.Format.ToString().ToLowerInvariant();

        var sb = new StringBuilder();
        sb.AppendLine("# Auto-generated by Modular Render (Step 4.4 Blender CLI Export Bridge)");
        sb.AppendLine("import os, sys, bpy");
        sb.AppendLine();
        sb.AppendLine("argv = sys.argv");
        sb.AppendLine("if '--' not in argv:");
        sb.AppendLine("    raise RuntimeError('Expected -- <input_glb> <output_path>')");
        sb.AppendLine("idx = argv.index('--')");
        sb.AppendLine("input_glb = os.path.abspath(argv[idx + 1])");
        sb.AppendLine("output_path = os.path.abspath(argv[idx + 2])");
        sb.AppendLine("os.makedirs(os.path.dirname(output_path) or '.', exist_ok=True)");
        sb.AppendLine();
        sb.AppendLine("bpy.ops.wm.read_factory_settings(use_empty=True)");
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"bpy.context.scene.render.fps = {fps}"));
        sb.AppendLine("bpy.ops.import_scene.gltf(filepath=input_glb)");
        sb.AppendLine();
        sb.AppendLine("actions = [a for a in bpy.data.actions if a.frame_range[1] >= a.frame_range[0]]");
        sb.AppendLine("if actions:");
        sb.AppendLine("    bpy.context.scene.frame_start = int(min(a.frame_range[0] for a in actions))");
        sb.AppendLine("    bpy.context.scene.frame_end = max(bpy.context.scene.frame_start, int(max(a.frame_range[1] for a in actions)))");
        sb.AppendLine();
        sb.AppendLine($"target_format = '{formatToken}'");
        sb.AppendLine("if target_format == 'fbx':");
        sb.AppendLine("    bpy.ops.export_scene.fbx(");
        sb.AppendLine("        filepath=output_path,");
        sb.AppendLine("        use_selection=False,");
        sb.AppendLine($"        global_scale={fbxScale},");
        sb.AppendLine("        bake_anim=True,");
        sb.AppendLine("        bake_anim_use_all_bones=True,");
        sb.AppendLine("        bake_anim_use_nla_strips=False,");
        sb.AppendLine("        bake_anim_use_all_actions=False,");
        sb.AppendLine("        bake_anim_force_startend_keying=True,");
        sb.AppendLine("        add_leaf_bones=False,");
        sb.AppendLine($"        path_mode='{pathMode}',");
        sb.AppendLine($"        embed_textures={embedTextures},");
        sb.AppendLine("    )");
        sb.AppendLine("elif target_format in ('usda', 'usdz'):");
        sb.AppendLine("    bpy.ops.wm.usd_export(");
        sb.AppendLine("        filepath=output_path,");
        sb.AppendLine("        selected_objects_only=False,");
        sb.AppendLine("        export_animation=True,");
        sb.AppendLine("        export_materials=True,");
        sb.AppendLine("        export_textures=True,");
        sb.AppendLine("        export_armatures=True,");
        sb.AppendLine("        export_shapekeys=True,");
        sb.AppendLine("    )");
        sb.AppendLine("elif target_format == 'gltf':");
        sb.AppendLine("    bpy.ops.export_scene.gltf(filepath=output_path, export_format='GLTF_SEPARATE', export_animations=True)");
        sb.AppendLine("else:");
        sb.AppendLine("    bpy.ops.export_scene.gltf(filepath=output_path, export_format='GLB', export_animations=True)");
        return sb.ToString();
    }

    /// <summary>
    /// Runs headless Blender to convert an intermediate <paramref name="inputGlbPath"/> into
    /// <paramref name="settings"/>.<see cref="Scene3DExportSettings.OutputPath"/>.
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

        var tempScriptPath = Path.Combine(Path.GetTempPath(), $"mr_export_3d_{Guid.NewGuid():N}.py");
        try
        {
            await File.WriteAllTextAsync(tempScriptPath, BuildConversionScript(settings), cancellationToken);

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
            proc.StartInfo.ArgumentList.Add(Path.GetFullPath(inputGlbPath));
            proc.StartInfo.ArgumentList.Add(Path.GetFullPath(settings.OutputPath));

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
