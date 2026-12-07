using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;

namespace ModularRender.App.Rigging;

/// <summary>
/// Cross-platform helper for locating built-in CC0 character and animation packs across
/// local development checkouts and packaged desktop builds.
/// </summary>
public static class BuiltinPackLocator
{
    public const string StarterPackFolderName = "starter-humanoid";
    public const string StarterHumanoidRelativePath = "characters/humanoid_mannequin.glb";
    public const string StarterDemoFileName = "starter_demo.mrender";

    public static string? FindExamplesDirectory()
    {
        var projectDir = ProjectSettings.GlobalizePath("res://");
        var exeDir = OS.GetExecutablePath().GetBaseDir();

        string[] candidates =
        [
            Path.Combine(projectDir, "assets", "examples"),
            Path.Combine(exeDir, "assets", "examples"),
            Path.GetFullPath(Path.Combine(exeDir, "..", "Resources", "assets", "examples")),
            Path.GetFullPath(Path.Combine(exeDir, "..", "..", "..", "assets", "examples")),
            Path.GetFullPath(Path.Combine(projectDir, "..", "..", "assets", "examples"))
        ];

        foreach (var candidate in candidates)
        {
            if (Directory.Exists(candidate))
                return candidate;
        }

        return null;
    }

    public static string? FindStarterDemoProjectPath()
    {
        var examplesDir = FindExamplesDirectory();
        if (examplesDir is null)
            return null;

        var demoPath = Path.Combine(examplesDir, StarterDemoFileName);
        return File.Exists(demoPath) ? demoPath : null;
    }

    public static string? FindBuiltinPacksDirectory()
    {
        var projectDir = ProjectSettings.GlobalizePath("res://");
        var exeDir = OS.GetExecutablePath().GetBaseDir();

        string[] candidates =
        [
            Path.Combine(projectDir, "assets", "builtin-packs"),
            Path.Combine(exeDir, "assets", "builtin-packs"),
            Path.GetFullPath(Path.Combine(exeDir, "..", "Resources", "assets", "builtin-packs")),
            Path.GetFullPath(Path.Combine(exeDir, "..", "..", "..", "assets", "builtin-packs")),
            Path.GetFullPath(Path.Combine(projectDir, "..", "..", "assets", "builtin-packs"))
        ];

        foreach (var candidate in candidates)
        {
            if (Directory.Exists(candidate))
                return candidate;
        }

        return null;
    }

    public static IReadOnlyList<string> FindAllBuiltinPackDirectories()
    {
        var packsRoot = FindBuiltinPacksDirectory();
        if (packsRoot is null)
            return [];

        return Directory.GetDirectories(packsRoot)
            .Where(dir => File.Exists(Path.Combine(dir, "manifest.json")))
            .OrderByDescending(dir => string.Equals(Path.GetFileName(dir), StarterPackFolderName, StringComparison.OrdinalIgnoreCase))
            .ThenBy(dir => Path.GetFileName(dir), StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static string? FindStarterPackDirectory()
    {
        var packsRoot = FindBuiltinPacksDirectory();
        if (packsRoot is null)
            return null;

        var starterDir = Path.Combine(packsRoot, StarterPackFolderName);
        return Directory.Exists(starterDir) ? starterDir : null;
    }

    public static string? FindStarterHumanoidPath()
    {
        var starterDir = FindStarterPackDirectory();
        if (starterDir is null)
            return null;

        var modelPath = Path.Combine(starterDir, "characters", "humanoid_mannequin.glb");
        return File.Exists(modelPath) ? modelPath : null;
    }
}
