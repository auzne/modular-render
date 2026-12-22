using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularRender.Core.Graph;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.Settings;

namespace ModularRender.Mcp;

/// <summary>
/// Configuration options governing workspace sandboxing, pack discovery, and headless executable resolution.
/// </summary>
public sealed record ToolkitOptions
{
    /// <summary>
    /// Root directory confining project/output file operations when <see cref="AllowAnyPath"/> is <c>false</c>.
    /// Defaults to the current working directory.
    /// </summary>
    public string WorkspaceRoot { get; init; } = Directory.GetCurrentDirectory();

    /// <summary>
    /// When <c>true</c>, permits reading and writing project/export files outside <see cref="WorkspaceRoot"/>.
    /// </summary>
    public bool AllowAnyPath { get; init; }

    /// <summary>
    /// Optional explicit directory containing built-in CC0 animation packs (e.g. <c>assets/builtin-packs</c>).
    /// Auto-discovered upward from <see cref="WorkspaceRoot"/> and app base directory when omitted.
    /// </summary>
    public string? BuiltinPacksDirectory { get; init; }

    /// <summary>
    /// Additional pack directories or <c>.mrpack</c>/<c>.mranim</c> archives to load alongside built-in packs.
    /// </summary>
    public IReadOnlyList<string> ExtraPackPaths { get; init; } = [];

    /// <summary>
    /// When <c>true</c> (default), also loads user-remembered packs from <c>AppPaths.GetConfigFilePath("imported_packs.json")</c>.
    /// </summary>
    public bool IncludeUserImportedPacks { get; init; } = true;

    /// <summary>
    /// Optional explicit path to a packaged Modular Render binary (e.g. <c>ModularRender.x86_64</c>).
    /// </summary>
    public string? AppExecutablePath { get; init; }

    /// <summary>
    /// Optional explicit path to a <c>godot</c>/<c>godot-mono</c> executable for headless source-tree execution.
    /// </summary>
    public string? GodotExecutablePath { get; init; }

    /// <summary>
    /// Optional explicit path to <c>src/ModularRender.App</c> (used together with <see cref="GodotExecutablePath"/>).
    /// </summary>
    public string? GodotProjectDirectory { get; init; }
}

/// <summary>
/// Loaded animation pack context containing the resolved <see cref="AnimationLibrary"/>,
/// <see cref="MultiPackAssetResolver"/>, <see cref="CompatibilityGraph"/>, and built-in pack IDs.
/// </summary>
public sealed class LoadedPackContext
{
    public required AnimationLibrary Library { get; init; }
    public required MultiPackAssetResolver AssetResolver { get; init; }
    public required CompatibilityGraph CompatibilityGraph { get; init; }
    public required HashSet<string> BuiltinPackIds { get; init; }
    public required IReadOnlyList<string> Warnings { get; init; }
}

/// <summary>
/// Resolves workspace-scoped file paths, built-in/user animation packs, and headless runner executables.
/// </summary>
public sealed class ToolkitEnvironment
{
    public ToolkitEnvironment(ToolkitOptions? options = null)
    {
        Options = options ?? new ToolkitOptions();
        WorkspaceRootFull = Path.GetFullPath(
            string.IsNullOrWhiteSpace(Options.WorkspaceRoot)
                ? Directory.GetCurrentDirectory()
                : Options.WorkspaceRoot);
    }

    public ToolkitOptions Options { get; }
    public string WorkspaceRootFull { get; }

    /// <summary>
    /// Resolves a user/agent-supplied file path relative to <see cref="WorkspaceRootFull"/> and enforces
    /// the workspace boundary unless <see cref="ToolkitOptions.AllowAnyPath"/> is enabled.
    /// </summary>
    public string ResolveWorkspacePath(string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
            throw new ArgumentException("Path must not be empty.", nameof(rawPath));

        var trimmed = rawPath.Trim();
        var combined = Path.IsPathRooted(trimmed)
            ? Path.GetFullPath(trimmed)
            : Path.GetFullPath(Path.Combine(WorkspaceRootFull, trimmed));

        if (!Options.AllowAnyPath && !IsSubPathOrEqual(WorkspaceRootFull, combined))
        {
            throw new UnauthorizedAccessException(
                $"Path '{rawPath}' resolves to '{combined}', which is outside the configured workspace root '{WorkspaceRootFull}'. " +
                "Pass --allow-any-path or adjust --workspace to allow access.");
        }

        return combined;
    }

    public string? FindBuiltinPacksDirectory()
    {
        if (!string.IsNullOrWhiteSpace(Options.BuiltinPacksDirectory))
        {
            var explicitDir = Path.GetFullPath(Options.BuiltinPacksDirectory);
            if (Directory.Exists(explicitDir))
                return explicitDir;
        }

        var envDir = Environment.GetEnvironmentVariable("MODULAR_RENDER_PACKS_DIR");
        if (!string.IsNullOrWhiteSpace(envDir) && Directory.Exists(envDir))
            return Path.GetFullPath(envDir);

        foreach (var start in new[] { WorkspaceRootFull, Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var found = SearchUpwardForSubdirectory(start, Path.Combine("assets", "builtin-packs"));
            if (found is not null)
                return found;

            var macBundlePacks = SearchUpwardForSubdirectory(
                start,
                Path.Combine("ModularRender.app", "Contents", "Resources", "assets", "builtin-packs"));
            if (macBundlePacks is not null)
                return macBundlePacks;
        }

        return null;
    }

    public string? FindBundledAppExecutable()
    {
        var baseDir = Path.GetFullPath(AppContext.BaseDirectory);
        var candidateDirs = new List<string> { baseDir };
        var parent = Directory.GetParent(baseDir);
        if (parent is not null)
            candidateDirs.Add(parent.FullName);

        foreach (var dir in candidateDirs)
        {
            foreach (var name in new[] { "modular-render.x86_64", "modular-render.exe", "modular-render" })
            {
                var full = Path.Combine(dir, name);
                if (File.Exists(full))
                    return full;
            }

            var macOsDir = Path.Combine(dir, "ModularRender.app", "Contents", "MacOS");
            if (Directory.Exists(macOsDir))
            {
                var macBin = Directory.GetFiles(macOsDir)
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
                if (macBin is not null)
                    return macBin;
            }
        }

        return null;
    }

    public string? FindGodotProjectDirectory()
    {
        if (!string.IsNullOrWhiteSpace(Options.GodotProjectDirectory))
        {
            var explicitDir = Path.GetFullPath(Options.GodotProjectDirectory);
            if (File.Exists(Path.Combine(explicitDir, "project.godot")))
                return explicitDir;
        }

        foreach (var start in new[] { WorkspaceRootFull, Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var found = SearchUpwardForSubdirectory(start, Path.Combine("src", "ModularRender.App"));
            if (found is not null && File.Exists(Path.Combine(found, "project.godot")))
                return found;
        }

        return null;
    }

    public LoadedPackContext LoadPacks()
    {
        var library = new AnimationLibrary();
        var resolver = new MultiPackAssetResolver();
        var builtinIds = new HashSet<string>(StringComparer.Ordinal);
        var warnings = new List<string>();

        var builtinRoot = FindBuiltinPacksDirectory();
        if (builtinRoot is not null)
        {
            foreach (var packDir in Directory.GetDirectories(builtinRoot).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                if (!File.Exists(Path.Combine(packDir, "manifest.json")))
                    continue;

                var load = AnimationPackLoader.LoadFromDirectory(packDir);
                if (!load.IsSuccess || load.Manifest is null)
                {
                    warnings.Add($"Skipped built-in pack '{packDir}': {string.Join("; ", load.Errors)}");
                    continue;
                }

                library.RegisterOrReplacePack(load.Manifest);
                resolver.RegisterDirectoryPack(load.Manifest.PackId, packDir);
                builtinIds.Add(load.Manifest.PackId);
            }
        }

        if (Options.IncludeUserImportedPacks)
        {
            try
            {
                var importedPath = AppPaths.GetConfigFilePath("imported_packs.json");
                if (File.Exists(importedPath))
                {
                    var userPackLib = new UserPackLibrary(importedPath);
                    foreach (var entry in userPackLib.Entries)
                    {
                        if (builtinIds.Contains(entry.PackId) || !File.Exists(entry.FilePath))
                            continue;

                        var load = AnimationPackLoader.LoadFromArchive(entry.FilePath);
                        if (!load.IsSuccess || load.Manifest is null)
                            continue;

                        library.RegisterOrReplacePack(load.Manifest);
                        resolver.RegisterArchivePack(load.Manifest.PackId, entry.FilePath);
                    }
                }
            }
            catch (Exception ex)
            {
                warnings.Add($"Failed reading user imported packs: {ex.Message}");
            }
        }

        foreach (var extra in Options.ExtraPackPaths)
        {
            if (string.IsNullOrWhiteSpace(extra))
                continue;

            var full = Path.GetFullPath(extra);
            if (Directory.Exists(full))
            {
                var load = AnimationPackLoader.LoadFromDirectory(full);
                if (load.IsSuccess && load.Manifest is not null)
                {
                    library.RegisterOrReplacePack(load.Manifest);
                    resolver.RegisterDirectoryPack(load.Manifest.PackId, full);
                }
                else
                {
                    warnings.Add($"Failed to load extra pack directory '{full}': {string.Join("; ", load.Errors)}");
                }
            }
            else if (File.Exists(full))
            {
                var load = AnimationPackLoader.LoadFromArchive(full);
                if (load.IsSuccess && load.Manifest is not null)
                {
                    library.RegisterOrReplacePack(load.Manifest);
                    resolver.RegisterArchivePack(load.Manifest.PackId, full);
                }
                else
                {
                    warnings.Add($"Failed to load extra pack archive '{full}': {string.Join("; ", load.Errors)}");
                }
            }
            else
            {
                warnings.Add($"Extra pack path not found: '{full}'.");
            }
        }

        var compat = CompatibilityGraph.Build(library);
        return new LoadedPackContext
        {
            Library = library,
            AssetResolver = resolver,
            CompatibilityGraph = compat,
            BuiltinPackIds = builtinIds,
            Warnings = warnings
        };
    }

    public IReadOnlyList<string> DiscoverWorkspaceProjects(int maxResults = 100)
    {
        if (!Directory.Exists(WorkspaceRootFull))
            return [];

        var found = new List<string>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(WorkspaceRootFull, "*.mrender", SearchOption.AllDirectories))
            {
                found.Add(Path.GetRelativePath(WorkspaceRootFull, file).Replace('\\', '/'));
                if (found.Count >= maxResults)
                    break;
            }
        }
        catch (Exception)
        {
            // Ignore unreadable directories inside workspace.
        }

        found.Sort(StringComparer.OrdinalIgnoreCase);
        return found;
    }

    private static string? SearchUpwardForSubdirectory(string? startDirectory, string relativeSubdirectory)
    {
        if (string.IsNullOrWhiteSpace(startDirectory))
            return null;

        var current = Path.GetFullPath(startDirectory);
        for (var depth = 0; depth < 8; depth++)
        {
            var candidate = Path.Combine(current, relativeSubdirectory);
            if (Directory.Exists(candidate))
                return candidate;

            var parent = Directory.GetParent(current);
            if (parent is null)
                break;

            current = parent.FullName;
        }

        return null;
    }

    private static bool IsSubPathOrEqual(string rootFullPath, string candidateFullPath)
    {
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        var trimmedRoot = rootFullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var trimmedCandidate = candidateFullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(trimmedRoot, trimmedCandidate, comparison))
            return true;

        var prefix = trimmedRoot + Path.DirectorySeparatorChar;
        return trimmedCandidate.StartsWith(prefix, comparison);
    }
}
