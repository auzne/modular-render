using System;
using System.Diagnostics;
using System.IO;

namespace ModularRender.Core.Tests;

/// <summary>
/// Provides on-demand synthetic starter packs and the demo scene archive for unit tests
/// after the binary CC0 packs were migrated to <c>modular-render-community</c>.
/// Generates fixtures once per test process into a temp directory using the committed
/// pure-stdlib Python generators under <c>tools/</c>.
/// </summary>
internal static class TestStarterAssetsFixture
{
    private static readonly Lazy<string> GeneratedAssetsRoot = new(EnsureAssetsGenerated);

    public static string AssetsRoot => GeneratedAssetsRoot.Value;
    public static string BuiltinPacksRoot => Path.Combine(AssetsRoot, "builtin-packs");
    public static string StarterHumanoidDir => Path.Combine(BuiltinPacksRoot, "starter-humanoid");
    public static string StudioExpressiveDir => Path.Combine(BuiltinPacksRoot, "studio-expressive");
    public static string StarterDemoPath => Path.Combine(AssetsRoot, "examples", "starter_demo.mrender");

    private static string EnsureAssetsGenerated()
    {
        var repoRoot = FindRepoRoot();

        // Reuse committed/pre-generated assets if present locally (e.g. CI stage).
        var repoAssets = Path.Combine(repoRoot, "assets");
        if (Directory.Exists(Path.Combine(repoAssets, "builtin-packs", "starter-humanoid")) &&
            Directory.Exists(Path.Combine(repoAssets, "builtin-packs", "studio-expressive")) &&
            File.Exists(Path.Combine(repoAssets, "examples", "starter_demo.mrender")))
        {
            return repoAssets;
        }

        var tempAssets = Path.Combine(Path.GetTempPath(), $"mrender_test_assets_{Environment.ProcessId}");
        Directory.CreateDirectory(tempAssets);

        var generatorsDir = Path.Combine(repoRoot, "src", "ModularRender.Core.Tests", "Fixtures", "Generators");
        var pythonExe = FindPythonExecutable();

        RunScript(pythonExe, Path.Combine(generatorsDir, "generate_starter_pack.py"), tempAssets);
        RunScript(pythonExe, Path.Combine(generatorsDir, "generate_library_packs.py"), tempAssets);
        RunScript(pythonExe, Path.Combine(generatorsDir, "generate_starter_demo.py"), tempAssets);

        return tempAssets;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ModularRender.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate ModularRender.sln for TestStarterAssetsFixture.");
    }

    private static string FindPythonExecutable()
    {
        foreach (var candidate in OperatingSystem.IsWindows() ? new[] { "python", "python3" } : new[] { "python3", "python" })
        {
            try
            {
                using var proc = Process.Start(new ProcessStartInfo
                {
                    FileName = candidate,
                    ArgumentList = { "--version" },
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false
                });
                if (proc is not null)
                {
                    proc.WaitForExit(5000);
                    if (proc.ExitCode == 0)
                        return candidate;
                }
            }
            catch (Exception)
            {
                // Try next executable name.
            }
        }

        throw new InvalidOperationException("Python 3 is required to generate synthetic starter pack test fixtures.");
    }

    private static void RunScript(string pythonExe, string scriptPath, string outputRoot)
    {
        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = pythonExe,
            ArgumentList = { scriptPath, outputRoot },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        }) ?? throw new InvalidOperationException($"Failed to launch '{pythonExe} {scriptPath}'.");

        var stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit(30000);
        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"Fixture generator '{Path.GetFileName(scriptPath)}' failed (exit {proc.ExitCode}): {stderr}");
    }
}
