using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularRender.Core.Animations;
using ModularRender.Core.Interactions;
using ModularRender.Core.Packs;
using ModularRender.Core.Physics;
using ModularRender.Core.Rigging;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Packaging;

/// <summary>
/// Logical asset category used to group project files in the studio <b>Files</b> dock.
/// </summary>
public enum ProjectFileCategory
{
    Project,
    Characters,
    Props,
    Scenery,
    Shaders,
    AudioAndLipSync,
    Packs,
    AnimationClips
}

/// <summary>
/// A single resolved file or directory referenced by an active <see cref="SceneProject"/>.
/// </summary>
public sealed record ProjectFileEntry
{
    public required ProjectFileCategory Category { get; init; }
    public required string Label { get; init; }
    public required string AbsolutePath { get; init; }
    public required string RelativePath { get; init; }
    public required bool Exists { get; init; }
    public bool IsDirectory { get; init; }
    public string? Detail { get; init; }
    public string? PackId { get; init; }
    public IReadOnlyList<ProjectFileEntry> RelatedFiles { get; init; } = [];
}

/// <summary>
/// Immutable snapshot of every file related to a <see cref="SceneProject"/>, grouped by category.
/// </summary>
public sealed record ProjectFileInventorySnapshot
{
    public required IReadOnlyList<ProjectFileEntry> Entries { get; init; }

    public int TotalCount => Entries.Count;

    public int MissingCount
    {
        get
        {
            var missing = 0;
            for (var i = 0; i < Entries.Count; i++)
            {
                if (!Entries[i].Exists)
                    missing++;
            }

            return missing;
        }
    }

    public IReadOnlyList<ProjectFileEntry> GetByCategory(ProjectFileCategory category)
    {
        return Entries.Where(e => e.Category == category).ToArray();
    }
}

/// <summary>
/// Engine-agnostic inventory collector discovering every file associated with a <see cref="SceneProject"/>:
/// the saved <c>.mrender</c> file, character rigs (including MMD referenced sibling textures), custom props,
/// imported scenery, audio &amp; Rhubarb lip-sync files, referenced animation packs, and resolved animation clips.
/// </summary>
public static class ProjectFileInventory
{
    public static ProjectFileInventorySnapshot Collect(
        SceneProject project,
        AnimationLibrary library,
        MultiPackAssetResolver assetResolver,
        string? currentProjectPath = null,
        string? fallbackBaseDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(assetResolver);

        var relativeBaseDir = ResolveRelativeBaseDirectory(currentProjectPath, fallbackBaseDirectory);

        var entries = new List<ProjectFileEntry>();
        var seen = new HashSet<(ProjectFileCategory Category, string Path)>();
        var referencedPackIds = new HashSet<string>(StringComparer.Ordinal);

        void AddEntry(
            ProjectFileCategory category,
            string label,
            string resolvedPath,
            bool isDirectory = false,
            string? detail = null,
            string? packId = null,
            IReadOnlyList<ProjectFileEntry>? relatedFiles = null)
        {
            if (string.IsNullOrWhiteSpace(resolvedPath))
                return;

            var fullPath = TryGetFullPath(resolvedPath);
            if (!seen.Add((category, fullPath)))
                return;

            var exists = isDirectory ? Directory.Exists(fullPath) : File.Exists(fullPath);
            entries.Add(new ProjectFileEntry
            {
                Category = category,
                Label = label,
                AbsolutePath = fullPath,
                RelativePath = ComputeDisplayRelativePath(fullPath, relativeBaseDir),
                Exists = exists,
                IsDirectory = isDirectory,
                Detail = detail,
                PackId = packId,
                RelatedFiles = relatedFiles ?? []
            });
        }

        // 1. Project archive file (.mrender)
        if (!string.IsNullOrWhiteSpace(currentProjectPath))
        {
            AddEntry(
                ProjectFileCategory.Project,
                $"{project.Name} ({Path.GetFileName(currentProjectPath)})",
                currentProjectPath,
                detail: "Project Archive");
        }

        // 2. Character rigs (MMD sibling textures grouped into the single character item)
        foreach (var ct in project.CharacterTracks)
        {
            if (!string.IsNullOrWhiteSpace(ct.PackId))
                referencedPackIds.Add(ct.PackId);

            var resolved = ResolveAssetPath(ct.PackId, ct.CharacterAssetPath, assetResolver);
            if (string.IsNullOrWhiteSpace(resolved))
                continue;

            List<ProjectFileEntry>? relatedFiles = null;
            var missingRelatedCount = 0;
            if (MmdBinaryParser.IsMmdFilePath(resolved) && File.Exists(resolved))
            {
                var baseDir = Path.GetDirectoryName(Path.GetFullPath(resolved));
                if (!string.IsNullOrWhiteSpace(baseDir))
                {
                    var seenTex = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    relatedFiles = [];
                    foreach (var relTex in MmdBinaryParser.ExtractReferencedTexturePaths(resolved))
                    {
                        var resolvedTex = ResolveSiblingFileCaseInsensitive(baseDir, relTex)
                            ?? Path.GetFullPath(Path.Combine(baseDir, relTex.Replace('/', Path.DirectorySeparatorChar)));
                        var fullTex = TryGetFullPath(resolvedTex);
                        if (!seenTex.Add(fullTex))
                            continue;

                        var texExists = File.Exists(fullTex);
                        if (!texExists)
                            missingRelatedCount++;

                        relatedFiles.Add(new ProjectFileEntry
                        {
                            Category = ProjectFileCategory.Characters,
                            Label = Path.GetFileName(fullTex),
                            AbsolutePath = fullTex,
                            RelativePath = ComputeDisplayRelativePath(fullTex, relativeBaseDir),
                            Exists = texExists,
                            Detail = $"MMD Texture ({relTex})",
                            PackId = ct.PackId
                        });
                    }
                }
            }

            var fileName = Path.GetFileName(resolved);
            var baseDetail = string.IsNullOrWhiteSpace(ct.PackId) ? "Custom Character" : $"Pack: {ct.PackId}";
            if (relatedFiles is { Count: > 0 })
            {
                baseDetail = missingRelatedCount > 0
                    ? $"{baseDetail} · MMD (+{relatedFiles.Count} texture(s), {missingRelatedCount} missing)"
                    : $"{baseDetail} · MMD (+{relatedFiles.Count} texture(s))";
            }

            AddEntry(
                ProjectFileCategory.Characters,
                $"{ct.DisplayName} ({fileName})",
                resolved,
                detail: baseDetail,
                packId: ct.PackId,
                relatedFiles: relatedFiles);
        }

        // 3. Custom mesh props & baked liquid caches
        foreach (var prop in project.Props)
        {
            if (!string.IsNullOrWhiteSpace(prop.CustomAssetPath))
            {
                var resolved = ResolveAssetPath(null, prop.CustomAssetPath, assetResolver);
                if (!string.IsNullOrWhiteSpace(resolved))
                {
                    AddEntry(
                        ProjectFileCategory.Props,
                        $"{prop.DisplayName} ({Path.GetFileName(resolved)})",
                        resolved,
                        detail: "Custom Prop Mesh");
                }
            }

            if (prop.Kind == ScenePropKind.LiquidCache &&
                prop.LiquidCache is not null &&
                !string.IsNullOrWhiteSpace(prop.LiquidCache.SourcePath))
            {
                var info = LiquidCacheScanner.InspectSource(prop.LiquidCache.SourcePath);
                var primaryPath = string.IsNullOrWhiteSpace(info.PrimaryPath) ? prop.LiquidCache.SourcePath : info.PrimaryPath;
                var related = info.FrameFiles.Count > 1
                    ? info.FrameFiles.Skip(1).Select(f => new ProjectFileEntry
                    {
                        Category = ProjectFileCategory.Props,
                        Label = Path.GetFileName(f),
                        AbsolutePath = TryGetFullPath(f),
                        RelativePath = ComputeDisplayRelativePath(TryGetFullPath(f), relativeBaseDir),
                        Exists = File.Exists(f),
                        Detail = "Liquid Cache Sequence Frame"
                    }).ToArray()
                    : [];

                AddEntry(
                    ProjectFileCategory.Props,
                    $"{prop.DisplayName} ({Path.GetFileName(primaryPath)})",
                    primaryPath,
                    detail: $"Liquid Cache · {info.DisplaySummary}",
                    relatedFiles: related);
            }
        }

        // 4. Imported scenery / environments
        foreach (var scenery in project.Sceneries)
        {
            if (!string.IsNullOrWhiteSpace(scenery.PackId))
                referencedPackIds.Add(scenery.PackId);

            var resolved = ResolveAssetPath(scenery.PackId, scenery.AssetPath, assetResolver);
            if (!string.IsNullOrWhiteSpace(resolved))
            {
                AddEntry(
                    ProjectFileCategory.Scenery,
                    $"{scenery.DisplayName} ({Path.GetFileName(resolved)})",
                    resolved,
                    detail: string.IsNullOrWhiteSpace(scenery.PackId) ? "Imported Scenery" : $"Pack: {scenery.PackId}",
                    packId: scenery.PackId);
            }
        }

        // 4a. Custom .hdr/.exr skyboxes
        if (!string.IsNullOrWhiteSpace(project.EnvironmentTrack.CustomSkyboxPath))
        {
            var resolvedSky = ResolveAssetPath(null, project.EnvironmentTrack.CustomSkyboxPath, assetResolver);
            if (!string.IsNullOrWhiteSpace(resolvedSky))
            {
                AddEntry(
                    ProjectFileCategory.Scenery,
                    $"Skybox ({Path.GetFileName(resolvedSky)})",
                    resolvedSky,
                    detail: "Custom HDRI / EXR Skybox");
            }
        }

        foreach (var envCue in project.EnvironmentTrack.Cues)
        {
            if (string.IsNullOrWhiteSpace(envCue.CustomSkyboxPathOverride))
                continue;

            var resolvedCueSky = ResolveAssetPath(null, envCue.CustomSkyboxPathOverride, assetResolver);
            if (!string.IsNullOrWhiteSpace(resolvedCueSky))
            {
                AddEntry(
                    ProjectFileCategory.Scenery,
                    $"Skybox Cue '{envCue.EffectiveLabel}' ({Path.GetFileName(resolvedCueSky)})",
                    resolvedCueSky,
                    detail: "Custom HDRI / EXR Skybox (Cue Override)");
            }
        }

        // 4a-bis. Color Grading .cube LUTs (Step 6.9)
        if (!string.IsNullOrWhiteSpace(project.EnvironmentTrack.PostFx?.LutFilePath))
        {
            var resolvedLut = ResolveAssetPath(null, project.EnvironmentTrack.PostFx.LutFilePath, assetResolver);
            if (!string.IsNullOrWhiteSpace(resolvedLut))
            {
                AddEntry(
                    ProjectFileCategory.Shaders,
                    $"Color LUT ({Path.GetFileName(resolvedLut)})",
                    resolvedLut,
                    detail: "Color Grading .cube LUT");
            }
        }

        foreach (var envCue in project.EnvironmentTrack.Cues)
        {
            if (string.IsNullOrWhiteSpace(envCue.LutFilePathOverride))
                continue;

            var resolvedCueLut = ResolveAssetPath(null, envCue.LutFilePathOverride, assetResolver);
            if (!string.IsNullOrWhiteSpace(resolvedCueLut))
            {
                AddEntry(
                    ProjectFileCategory.Shaders,
                    $"Color LUT Cue '{envCue.EffectiveLabel}' ({Path.GetFileName(resolvedCueLut)})",
                    resolvedCueLut,
                    detail: "Color Grading .cube LUT (Cue Override)");
            }
        }

        // 4b. Custom .gdshader files and shader sampler2D textures
        foreach (var shader in project.CustomShaders)
        {
            if (!string.IsNullOrWhiteSpace(shader.ShaderFilePath))
            {
                var resolvedShader = ResolveAssetPath(null, shader.ShaderFilePath, assetResolver);
                if (!string.IsNullOrWhiteSpace(resolvedShader))
                {
                    AddEntry(
                        ProjectFileCategory.Shaders,
                        $"{shader.DisplayName} ({Path.GetFileName(resolvedShader)})",
                        resolvedShader,
                        detail: $"Custom Shader · {shader.TargetKind} ({shader.PassMode})");
                }
            }

            if (shader.UniformValues is { Count: > 0 })
            {
                foreach (var (uName, uVal) in shader.UniformValues)
                {
                    if (uVal.Type == ShaderUniformType.Sampler2D && !string.IsNullOrWhiteSpace(uVal.TexturePath))
                    {
                        var resolvedTex = ResolveAssetPath(null, uVal.TexturePath, assetResolver);
                        if (!string.IsNullOrWhiteSpace(resolvedTex))
                        {
                            AddEntry(
                                ProjectFileCategory.Shaders,
                                $"{shader.DisplayName}.{uName} ({Path.GetFileName(resolvedTex)})",
                                resolvedTex,
                                detail: "Shader Texture (sampler2D)");
                        }
                    }
                }
            }
        }

        // 5. Audio clips & Rhubarb lip-sync JSON files
        foreach (var audioTrack in project.AudioTracks)
        {
            foreach (var clip in audioTrack.Clips)
            {
                var resolvedAudio = ResolveAssetPath("builtin_starter", clip.AssetPath, assetResolver);
                if (!string.IsNullOrWhiteSpace(resolvedAudio))
                {
                    AddEntry(
                        ProjectFileCategory.AudioAndLipSync,
                        $"{clip.Label} ({Path.GetFileName(resolvedAudio)})",
                        resolvedAudio,
                        detail: $"Audio · {audioTrack.Name}");
                }

                if (!string.IsNullOrWhiteSpace(clip.LipSyncDataPath))
                {
                    var resolvedLip = ResolveAssetPath("builtin_starter", clip.LipSyncDataPath, assetResolver);
                    if (!string.IsNullOrWhiteSpace(resolvedLip))
                    {
                        AddEntry(
                            ProjectFileCategory.AudioAndLipSync,
                            $"{clip.Label} · Lip-Sync ({Path.GetFileName(resolvedLip)})",
                            resolvedLip,
                            detail: "Rhubarb Lip-Sync JSON");
                    }
                }
            }
        }

        // 6. Referenced animation packs & clips used in character graphs
        var usedClipRefs = new List<(string? PackId, string AnimLabel, string ClipFile)>();
        foreach (var graph in project.CharacterGraphs.Values)
        {
            foreach (var node in graph.Nodes.Values)
            {
                if (library.TryGetAnimation(node.AnimationId, out var anim) && anim is not null)
                {
                    if (!string.IsNullOrWhiteSpace(anim.PackId))
                        referencedPackIds.Add(anim.PackId);

                    foreach (var ancestorId in anim.ResolvedInheritanceChain)
                    {
                        var ancSlash = ancestorId.IndexOf('/');
                        if (ancSlash > 0)
                            referencedPackIds.Add(ancestorId[..ancSlash]);
                    }

                    var animLabel = anim.EffectiveDisplayName;
                    AddClipRefIfPresent(usedClipRefs, anim.Main?.SourcePackId ?? anim.PackId, animLabel, anim.Main);
                    AddClipRefIfPresent(usedClipRefs, anim.Enter?.SourcePackId ?? anim.PackId, animLabel, anim.Enter);
                    AddClipRefIfPresent(usedClipRefs, anim.Exit?.SourcePackId ?? anim.PackId, animLabel, anim.Exit);

                    if (anim.Participants is { Count: > 0 })
                    {
                        foreach (var participant in anim.Participants)
                            AddClipRefIfPresent(usedClipRefs, participant.Clip?.SourcePackId ?? anim.PackId, animLabel, participant.Clip);
                    }

                    foreach (var ov in anim.ClipOverrides)
                    {
                        var ovPack = ov.Clip.SourcePackId ?? anim.PackId;
                        if (!string.IsNullOrWhiteSpace(ovPack))
                            referencedPackIds.Add(ovPack);
                        AddClipRefIfPresent(usedClipRefs, ovPack, animLabel, ov.Clip);
                    }
                }
                else
                {
                    var slashIdx = node.AnimationId.IndexOf('/');
                    if (slashIdx > 0)
                        referencedPackIds.Add(node.AnimationId[..slashIdx]);
                }
            }
        }

        foreach (var packId in referencedPackIds.OrderBy(id => id, StringComparer.OrdinalIgnoreCase))
        {
            var displayName = library.Packs.TryGetValue(packId, out var manifest) && manifest is not null
                ? $"{(string.IsNullOrWhiteSpace(manifest.Name) ? packId : manifest.Name)} (v{manifest.Version})"
                : packId;

            if (assetResolver.TryGetPackSourcePath(packId, out var packSourcePath, out var isArchive))
            {
                AddEntry(
                    ProjectFileCategory.Packs,
                    displayName,
                    packSourcePath,
                    isDirectory: !isArchive,
                    detail: isArchive ? "Archive Pack (.mrpack)" : "Directory Pack",
                    packId: packId);
            }
        }

        foreach (var (packId, animLabel, clipFile) in usedClipRefs)
        {
            var resolvedClip = ResolveAssetPath(packId, clipFile, assetResolver);
            if (!string.IsNullOrWhiteSpace(resolvedClip))
            {
                AddEntry(
                    ProjectFileCategory.AnimationClips,
                    $"{animLabel} ({Path.GetFileName(resolvedClip)})",
                    resolvedClip,
                    detail: string.IsNullOrWhiteSpace(packId) ? clipFile : $"{packId} · {clipFile}",
                    packId: packId);
            }
        }

        return new ProjectFileInventorySnapshot { Entries = entries };
    }

    public static string GetCategoryDisplayName(ProjectFileCategory category) => category switch
    {
        ProjectFileCategory.Project => "Project",
        ProjectFileCategory.Characters => "Characters",
        ProjectFileCategory.Props => "Props",
        ProjectFileCategory.Scenery => "Scenery",
        ProjectFileCategory.Shaders => "Shaders",
        ProjectFileCategory.AudioAndLipSync => "Audio & Lip-Sync",
        ProjectFileCategory.Packs => "Packs",
        ProjectFileCategory.AnimationClips => "Animation Clips",
        _ => category.ToString()
    };

    private static void AddClipRefIfPresent(
        List<(string? PackId, string AnimLabel, string ClipFile)> target,
        string? packId,
        string animLabel,
        AnimationClipRef? clipRef)
    {
        if (clipRef is not null && !string.IsNullOrWhiteSpace(clipRef.File))
            target.Add((packId, animLabel, clipRef.File));
    }

    private static string? ResolveAssetPath(string? packId, string? rawPath, MultiPackAssetResolver assetResolver)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
            return null;

        if (File.Exists(rawPath))
            return Path.GetFullPath(rawPath);

        if (!string.IsNullOrWhiteSpace(packId) &&
            assetResolver.TryResolveFilePath(packId, rawPath, out var fromPack))
        {
            return Path.GetFullPath(fromPack);
        }

        if (assetResolver.TryResolveFilePath(null, rawPath, out var fromAny))
            return Path.GetFullPath(fromAny);

        // Preserve unresolved path as absolute when rooted, or return raw so missing files remain visible in the Files dock
        return Path.IsPathRooted(rawPath) ? Path.GetFullPath(rawPath) : rawPath;
    }

    public static string ComputeDisplayRelativePath(string absolutePath, string? baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(absolutePath))
            return string.Empty;

        if (!string.IsNullOrWhiteSpace(baseDirectory))
        {
            try
            {
                var rel = Path.GetRelativePath(baseDirectory, absolutePath);
                if (!string.IsNullOrWhiteSpace(rel) && !Path.IsPathRooted(rel))
                    return rel.Replace('\\', '/');
            }
            catch
            {
                // Fall back to absolute path if paths span different roots/volumes.
            }
        }

        return absolutePath.Replace('\\', '/');
    }

    private static string? ResolveRelativeBaseDirectory(string? currentProjectPath, string? fallbackBaseDirectory)
    {
        if (!string.IsNullOrWhiteSpace(currentProjectPath))
        {
            try
            {
                var dir = Path.GetDirectoryName(Path.GetFullPath(currentProjectPath));
                if (!string.IsNullOrWhiteSpace(dir))
                    return dir;
            }
            catch
            {
                // Ignore invalid project path and use fallback.
            }
        }

        if (!string.IsNullOrWhiteSpace(fallbackBaseDirectory))
        {
            try
            {
                return Path.GetFullPath(fallbackBaseDirectory);
            }
            catch
            {
                return fallbackBaseDirectory;
            }
        }

        return Environment.CurrentDirectory;
    }

    private static string TryGetFullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch
        {
            return path;
        }
    }

    private static string? ResolveSiblingFileCaseInsensitive(string baseDir, string relativePath)
    {
        var normalized = relativePath.Replace('\\', '/').Trim().TrimStart('/');
        if (normalized.Length == 0 || normalized.Contains("..", StringComparison.Ordinal))
            return null;

        var direct = Path.Combine(baseDir, normalized.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(direct))
            return direct;

        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var current = baseDir;
        for (var i = 0; i < segments.Length; i++)
        {
            var seg = segments[i];
            var isLast = i == segments.Length - 1;
            var candidate = Path.Combine(current, seg);
            if (isLast ? File.Exists(candidate) : Directory.Exists(candidate))
            {
                current = candidate;
                continue;
            }

            if (!Directory.Exists(current))
                return null;

            string? match = null;
            var entries = isLast ? Directory.EnumerateFiles(current) : Directory.EnumerateDirectories(current);
            foreach (var entry in entries)
            {
                if (string.Equals(Path.GetFileName(entry), seg, StringComparison.OrdinalIgnoreCase))
                {
                    match = entry;
                    break;
                }
            }

            if (match is null)
                return null;

            current = match;
        }

        return File.Exists(current) ? current : null;
    }
}
