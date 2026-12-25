using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModularRender.Core.Animations;
using ModularRender.Core.Interactions;
using ModularRender.Core.Packs;
using ModularRender.Core.Physics;
using ModularRender.Core.Rigging;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Packaging;

/// <summary>
/// Controls how assets and animation packs are bundled when saving a portable <c>.mrender</c> ZIP project.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProjectBundleMode
{
    /// <summary>
    /// Default mode: references built-in packs by ID + version while embedding custom imported packs
    /// and loose external character/audio assets inside the <c>.mrender</c> archive.
    /// </summary>
    [JsonStringEnumMemberName("reference_builtins_embed_custom")]
    ReferenceBuiltinsEmbedCustom,

    /// <summary>
    /// Self-contained archival mode: embeds every referenced pack (including built-in packs) and
    /// external asset inside the <c>.mrender</c> archive for standalone portability.
    /// </summary>
    [JsonStringEnumMemberName("self_contained_bundle_all")]
    SelfContainedBundleAll
}

/// <summary>
/// Metadata describing an animation/character pack referenced by a <c>.mrender</c> project.
/// </summary>
public sealed record ProjectPackReference
{
    [JsonPropertyName("pack_id")]
    public required string PackId { get; init; }

    [JsonPropertyName("version")]
    public string Version { get; init; } = "1.0.0";

    [JsonPropertyName("is_builtin")]
    public bool IsBuiltin { get; init; }

    [JsonPropertyName("embedded_archive_path")]
    public string? EmbeddedArchivePath { get; init; }
}

/// <summary>
/// Metadata mapping a standalone project-referenced asset path to its embedded ZIP entry inside <c>.mrender</c>.
/// </summary>
public sealed record EmbeddedAssetRecord
{
    [JsonPropertyName("original_path")]
    public required string OriginalPath { get; init; }

    [JsonPropertyName("archive_entry_path")]
    public required string ArchiveEntryPath { get; init; }

    [JsonPropertyName("asset_kind")]
    public required string AssetKind { get; init; }
}

/// <summary>
/// Root package metadata stored as <c>package_manifest.json</c> inside every <c>.mrender</c> ZIP archive.
/// </summary>
public sealed record ProjectPackageManifest
{
    public const int CurrentSchemaVersion = 1;

    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    [JsonPropertyName("format")]
    public string Format { get; init; } = "mrender";

    [JsonPropertyName("bundle_mode")]
    public ProjectBundleMode BundleMode { get; init; } = ProjectBundleMode.ReferenceBuiltinsEmbedCustom;

    [JsonPropertyName("saved_utc")]
    public DateTimeOffset SavedUtc { get; init; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("pack_references")]
    public IReadOnlyList<ProjectPackReference> PackReferences { get; init; } = [];

    [JsonPropertyName("embedded_assets")]
    public IReadOnlyList<EmbeddedAssetRecord> EmbeddedAssets { get; init; } = [];
}

/// <summary>
/// Summary returned by <see cref="ProjectPackager.SaveToArchive(SceneProject, string, AnimationLibrary, IPackAssetResolver, ProjectSaveOptions?)"/>.
/// </summary>
public sealed record ProjectSaveResult
{
    public required string OutputPath { get; init; }
    public required ProjectBundleMode BundleMode { get; init; }
    public required ProjectPackageManifest PackageManifest { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

/// <summary>
/// Options controlling <c>.mrender</c> project saving.
/// </summary>
public sealed record ProjectSaveOptions
{
    public ProjectBundleMode BundleMode { get; init; } = ProjectBundleMode.ReferenceBuiltinsEmbedCustom;
    public IReadOnlySet<string>? BuiltinPackIds { get; init; }
}

/// <summary>
/// Result returned when opening a <c>.mrender</c> ZIP project archive.
/// </summary>
public sealed record ProjectLoadResult
{
    public SceneProject? Project { get; init; }
    public ProjectPackageManifest? PackageManifest { get; init; }
    public string? SourcePath { get; init; }
    public IReadOnlyList<string> LoadedEmbeddedPackIds { get; init; } = [];
    public IReadOnlyDictionary<string, string> ExtractedAssetPaths { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public IReadOnlyList<string> Errors { get; init; } = [];

    public bool IsSuccess => Project is not null && Errors.Count == 0;
}

/// <summary>
/// Saves and loads portable <c>.mrender</c> ZIP project containers (<c>package_manifest.json</c>,
/// <c>project.json</c>, optional embedded <c>packs/&lt;pack_id&gt;.mrpack</c> archives, and custom assets)
/// with path-traversal protection and seamless built-in vs. self-contained bundling.
/// </summary>
public static class ProjectPackager
{
    public const string FileExtension = ".mrender";
    public const string ProjectJsonEntryName = "project.json";
    public const string PackageManifestEntryName = "package_manifest.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="sceneName"/> is blank or still one of the
    /// default placeholder names (<c>Untitled Scene</c>, <c>Untitled</c>, <c>New Scene</c>).
    /// </summary>
    public static bool IsDefaultUntitledSceneName(string? sceneName)
    {
        if (string.IsNullOrWhiteSpace(sceneName))
            return true;

        var trimmed = sceneName.Trim();
        return string.Equals(trimmed, "Untitled Scene", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(trimmed, "Untitled", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(trimmed, "New Scene", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Resolves the scene name to persist when saving a project: if saving for the first time and
    /// no custom scene name has been set yet, derives the scene name from the chosen filename.
    /// </summary>
    public static string ResolveSceneNameForSave(
        string? currentName,
        string targetArchivePath,
        bool isFirstSave,
        ProjectBundleMode mode = ProjectBundleMode.ReferenceBuiltinsEmbedCustom)
    {
        var fallback = string.IsNullOrWhiteSpace(currentName) ? "Untitled Scene" : currentName.Trim();
        if (!isFirstSave || !IsDefaultUntitledSceneName(currentName))
            return fallback;

        var stem = Path.GetFileNameWithoutExtension(targetArchivePath)?.Trim();
        if (string.IsNullOrWhiteSpace(stem))
            return fallback;

        if (mode == ProjectBundleMode.SelfContainedBundleAll &&
            stem.EndsWith("_bundle", StringComparison.OrdinalIgnoreCase) &&
            stem.Length > "_bundle".Length)
        {
            stem = stem[..^"_bundle".Length].Trim();
        }

        return string.IsNullOrWhiteSpace(stem) ? fallback : stem;
    }

    public static ProjectSaveResult SaveToArchive(
        SceneProject project,
        string outputArchivePath,
        AnimationLibrary library,
        IPackAssetResolver assetResolver,
        ProjectSaveOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputArchivePath);
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(assetResolver);

        return AtomicFileWriter.WriteStream(
            outputArchivePath,
            fileStream => SaveToArchive(project, fileStream, outputArchivePath, library, assetResolver, options));
    }

    public static ProjectSaveResult SaveToArchive(
        SceneProject project,
        Stream outputStream,
        string outputLabel,
        AnimationLibrary library,
        IPackAssetResolver assetResolver,
        ProjectSaveOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(outputStream);
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(assetResolver);

        options ??= new ProjectSaveOptions();
        var warnings = new List<string>();
        var referencedPackIds = CollectReferencedPackIds(project, library);
        var packReferences = new List<ProjectPackReference>(referencedPackIds.Count);
        var embeddedAssets = new List<EmbeddedAssetRecord>();

        using var archive = new ZipArchive(outputStream, ZipArchiveMode.Create, leaveOpen: true);

        // 1. Write project.json
        var projectEntry = archive.CreateEntry(ProjectJsonEntryName, CompressionLevel.Optimal);
        using (var writer = new StreamWriter(projectEntry.Open()))
            writer.Write(project.ToJson());

        // 2. Reference built-in packs or embed packs according to BundleMode
        foreach (var packId in referencedPackIds.OrderBy(id => id, StringComparer.Ordinal))
        {
            var isBuiltin = IsBuiltinPack(packId, options.BuiltinPackIds);
            var hasManifest = library.Packs.TryGetValue(packId, out var manifest) && manifest is not null;
            var version = manifest?.Version ?? "1.0.0";
            var shouldEmbedPack = options.BundleMode == ProjectBundleMode.SelfContainedBundleAll || !isBuiltin;

            string? embeddedEntryPath = null;
            if (shouldEmbedPack)
            {
                if (hasManifest && manifest is not null)
                {
                    var extraPackFiles = project.CharacterTracks
                        .Where(ct => string.Equals(ct.PackId, packId, StringComparison.Ordinal) &&
                                     !string.IsNullOrWhiteSpace(ct.CharacterAssetPath) &&
                                     !Path.IsPathRooted(ct.CharacterAssetPath))
                        .Select(ct => ct.CharacterAssetPath)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToArray();

                    embeddedEntryPath = $"packs/{SanitizeArchiveFileName(packId)}{AnimationPackLoader.PackExtension}";
                    var packEntry = archive.CreateEntry(embeddedEntryPath, CompressionLevel.NoCompression);
                    using var packEntryStream = packEntry.Open();
                    var missing = AnimationPackLoader.ExportPackFromResolver(manifest, assetResolver, packEntryStream, extraPackFiles);
                    foreach (var miss in missing)
                        warnings.Add($"Pack '{packId}' referenced missing file '{miss}' while bundling.");
                }
                else
                {
                    warnings.Add($"Pack '{packId}' is referenced by the project but has no registered AnimationPackManifest to embed.");
                }
            }

            packReferences.Add(new ProjectPackReference
            {
                PackId = packId,
                Version = version,
                IsBuiltin = isBuiltin,
                EmbeddedArchivePath = embeddedEntryPath
            });
        }

        // 3. Embed standalone external character rigs and audio files referenced by absolute/loose paths
        var embeddedByOriginal = new HashSet<string>(StringComparer.Ordinal);
        var assetCounter = 1;

        void TryEmbedExternalFile(string? assetPath, string assetKind)
        {
            if (string.IsNullOrWhiteSpace(assetPath) || !embeddedByOriginal.Add(assetPath))
                return;

            if (!File.Exists(assetPath))
                return;

            var safeFileName = SanitizeArchiveFileName(Path.GetFileName(assetPath));
            var entryPath = $"assets/{assetKind}/{assetCounter++:000}_{safeFileName}";
            var entry = archive.CreateEntry(entryPath, CompressionLevel.Optimal);
            using (var entryStream = entry.Open())
            using (var srcStream = File.OpenRead(assetPath))
            {
                srcStream.CopyTo(entryStream);
            }

            embeddedAssets.Add(new EmbeddedAssetRecord
            {
                OriginalPath = assetPath,
                ArchiveEntryPath = entryPath,
                AssetKind = assetKind
            });
        }

        void TryEmbedMmdCharacterWithTextures(string assetPath)
        {
            if (string.IsNullOrWhiteSpace(assetPath) || !embeddedByOriginal.Add(assetPath))
                return;

            if (!File.Exists(assetPath))
                return;

            var fullPath = Path.GetFullPath(assetPath);
            var sourceDir = Path.GetDirectoryName(fullPath);
            var safeStem = SanitizeArchiveFileName(Path.GetFileNameWithoutExtension(fullPath));
            var safeFileName = SanitizeArchiveFileName(Path.GetFileName(fullPath));
            var folderPrefix = $"assets/characters/{assetCounter++:000}_{safeStem}";
            var modelEntryPath = $"{folderPrefix}/{safeFileName}";

            var modelEntry = archive.CreateEntry(modelEntryPath, CompressionLevel.Optimal);
            using (var entryStream = modelEntry.Open())
            using (var srcStream = File.OpenRead(fullPath))
            {
                srcStream.CopyTo(entryStream);
            }

            embeddedAssets.Add(new EmbeddedAssetRecord
            {
                OriginalPath = assetPath,
                ArchiveEntryPath = modelEntryPath,
                AssetKind = "characters"
            });

            if (string.IsNullOrWhiteSpace(sourceDir))
                return;

            var embeddedRelTex = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var isCollada = ColladaParser.IsColladaFilePath(fullPath);
            var relTextures = isCollada
                ? ColladaParser.ExtractReferencedTexturePaths(fullPath)
                : MmdBinaryParser.ExtractReferencedTexturePaths(fullPath);
            foreach (var relTex in relTextures)
            {
                var normRel = NormalizeRelativePath(relTex);
                if (string.IsNullOrEmpty(normRel) || HasPathTraversal(normRel) || !embeddedRelTex.Add(normRel))
                    continue;

                var resolvedTex = ResolveSiblingFileCaseInsensitive(sourceDir, normRel);
                if (resolvedTex is null)
                {
                    var label = isCollada ? "COLLADA" : "MMD";
                    warnings.Add($"{label} character '{Path.GetFileName(fullPath)}' referenced missing texture '{normRel}'.");
                    continue;
                }

                var texEntryPath = $"{folderPrefix}/{normRel}";
                var texEntry = archive.CreateEntry(texEntryPath, CompressionLevel.Optimal);
                using (var texStream = texEntry.Open())
                using (var srcTexStream = File.OpenRead(resolvedTex))
                {
                    srcTexStream.CopyTo(texStream);
                }

                embeddedAssets.Add(new EmbeddedAssetRecord
                {
                    OriginalPath = resolvedTex,
                    ArchiveEntryPath = texEntryPath,
                    AssetKind = "character_texture"
                });
            }
        }

        foreach (var charTrack in project.CharacterTracks)
        {
            if (Path.IsPathRooted(charTrack.CharacterAssetPath) || string.IsNullOrWhiteSpace(charTrack.PackId))
            {
                if (MmdBinaryParser.IsMmdFilePath(charTrack.CharacterAssetPath) ||
                    ColladaParser.IsColladaFilePath(charTrack.CharacterAssetPath))
                {
                    TryEmbedMmdCharacterWithTextures(charTrack.CharacterAssetPath);
                }
                else
                {
                    TryEmbedExternalFile(charTrack.CharacterAssetPath, "characters");
                }
            }
        }

        foreach (var audioTrack in project.AudioTracks)
        {
            foreach (var clip in audioTrack.Clips)
            {
                TryEmbedExternalFile(clip.AssetPath, "audio");
                if (!string.IsNullOrWhiteSpace(clip.LipSyncDataPath))
                    TryEmbedExternalFile(clip.LipSyncDataPath, "lipsync");
            }
        }

        void TryEmbedLiquidCacheSource(string? sourcePath)
        {
            if (string.IsNullOrWhiteSpace(sourcePath))
                return;

            var info = LiquidCacheScanner.InspectSource(sourcePath);
            if (info.Format == LiquidCacheFormat.GlbFrameSequence && info.FrameFiles.Count > 1)
            {
                if (!embeddedByOriginal.Add(sourcePath))
                    return;

                var safeStem = SanitizeArchiveFileName(Path.GetFileNameWithoutExtension(info.PrimaryPath));
                var folderPrefix = $"assets/liquids/{assetCounter++:000}_{safeStem}";
                foreach (var frameFile in info.FrameFiles)
                {
                    if (!File.Exists(frameFile))
                        continue;

                    var frameName = SanitizeArchiveFileName(Path.GetFileName(frameFile));
                    var entryPath = $"{folderPrefix}/{frameName}";
                    var entry = archive.CreateEntry(entryPath, CompressionLevel.Optimal);
                    using (var entryStream = entry.Open())
                    using (var srcFrameStream = File.OpenRead(frameFile))
                    {
                        srcFrameStream.CopyTo(entryStream);
                    }

                    var isPrimary = string.Equals(Path.GetFullPath(frameFile), Path.GetFullPath(info.PrimaryPath), StringComparison.OrdinalIgnoreCase);
                    embeddedAssets.Add(new EmbeddedAssetRecord
                    {
                        OriginalPath = isPrimary ? sourcePath : frameFile,
                        ArchiveEntryPath = entryPath,
                        AssetKind = "liquids"
                    });
                }

                return;
            }

            TryEmbedExternalFile(sourcePath, "liquids");
        }

        foreach (var prop in project.Props)
        {
            if (!string.IsNullOrWhiteSpace(prop.CustomAssetPath))
                TryEmbedExternalFile(prop.CustomAssetPath, "props");

            if (prop.Kind == ScenePropKind.LiquidCache && prop.LiquidCache is not null)
            {
                TryEmbedLiquidCacheSource(prop.LiquidCache.SourcePath);
                if (!string.IsNullOrWhiteSpace(prop.LiquidCache.PreviewGlbSequencePath))
                    TryEmbedLiquidCacheSource(prop.LiquidCache.PreviewGlbSequencePath);
            }
        }

        foreach (var scenery in project.Sceneries)
        {
            if (Path.IsPathRooted(scenery.AssetPath) || string.IsNullOrWhiteSpace(scenery.PackId))
                TryEmbedExternalFile(scenery.AssetPath, "scenery");
        }

        if (!string.IsNullOrWhiteSpace(project.EnvironmentTrack.CustomSkyboxPath))
            TryEmbedExternalFile(project.EnvironmentTrack.CustomSkyboxPath, "skyboxes");

        if (!string.IsNullOrWhiteSpace(project.EnvironmentTrack.PostFx?.LutFilePath))
            TryEmbedExternalFile(project.EnvironmentTrack.PostFx.LutFilePath, "luts");

        foreach (var envCue in project.EnvironmentTrack.Cues)
        {
            if (!string.IsNullOrWhiteSpace(envCue.CustomSkyboxPathOverride))
                TryEmbedExternalFile(envCue.CustomSkyboxPathOverride, "skyboxes");
            if (!string.IsNullOrWhiteSpace(envCue.LutFilePathOverride))
                TryEmbedExternalFile(envCue.LutFilePathOverride, "luts");
        }

        foreach (var shader in project.CustomShaders)
        {
            if (!string.IsNullOrWhiteSpace(shader.ShaderFilePath))
                TryEmbedExternalFile(shader.ShaderFilePath, "shaders");

            if (shader.UniformValues is { Count: > 0 })
            {
                foreach (var uniformVal in shader.UniformValues.Values)
                {
                    if (uniformVal.Type == ShaderUniformType.Sampler2D &&
                        !string.IsNullOrWhiteSpace(uniformVal.TexturePath))
                    {
                        TryEmbedExternalFile(uniformVal.TexturePath, "shader_textures");
                    }
                }
            }
        }

        // 4. Write package_manifest.json
        var pkgManifest = new ProjectPackageManifest
        {
            BundleMode = options.BundleMode,
            SavedUtc = DateTimeOffset.UtcNow,
            PackReferences = packReferences,
            EmbeddedAssets = embeddedAssets
        };

        var manifestEntry = archive.CreateEntry(PackageManifestEntryName, CompressionLevel.Optimal);
        using (var writer = new StreamWriter(manifestEntry.Open()))
            writer.Write(JsonSerializer.Serialize(pkgManifest, JsonOptions));

        return new ProjectSaveResult
        {
            OutputPath = outputLabel,
            BundleMode = options.BundleMode,
            PackageManifest = pkgManifest,
            Warnings = warnings
        };
    }

    public static ProjectLoadResult LoadFromArchive(
        string archivePath,
        AnimationLibrary library,
        MultiPackAssetResolver assetResolver,
        string? extractionCacheRoot = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(assetResolver);

        if (!File.Exists(archivePath))
        {
            return new ProjectLoadResult
            {
                SourcePath = archivePath,
                Errors = [$"Project archive does not exist: '{archivePath}'."]
            };
        }

        try
        {
            using var stream = File.OpenRead(archivePath);
            return LoadFromArchive(stream, archivePath, library, assetResolver, extractionCacheRoot);
        }
        catch (InvalidDataException ex)
        {
            return new ProjectLoadResult
            {
                SourcePath = archivePath,
                Errors = [$"Invalid .mrender ZIP archive '{archivePath}': {ex.Message}"]
            };
        }
    }

    public static ProjectLoadResult LoadFromArchive(
        Stream archiveStream,
        string? sourceLabel,
        AnimationLibrary library,
        MultiPackAssetResolver assetResolver,
        string? extractionCacheRoot = null)
    {
        ArgumentNullException.ThrowIfNull(archiveStream);
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(assetResolver);

        ZipArchive archive;
        try
        {
            archive = new ZipArchive(archiveStream, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (InvalidDataException ex)
        {
            return new ProjectLoadResult
            {
                SourcePath = sourceLabel,
                Errors = [$"Invalid .mrender ZIP archive: {ex.Message}"]
            };
        }

        var errors = new List<string>();
        var warnings = new List<string>();
        var loadedEmbeddedPacks = new List<string>();
        var extractedAssets = new Dictionary<string, string>(StringComparer.Ordinal);

        using (archive)
        {
            var entryMap = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in archive.Entries)
            {
                if (HasPathTraversal(entry.FullName))
                {
                    errors.Add($"Archive contains unsafe path traversal entry '{entry.FullName}'.");
                    continue;
                }

                var normalized = NormalizeRelativePath(entry.FullName);
                if (!string.IsNullOrEmpty(normalized))
                    entryMap[normalized] = entry;
            }

            if (errors.Count > 0)
            {
                return new ProjectLoadResult
                {
                    SourcePath = sourceLabel,
                    Errors = errors
                };
            }

            if (!entryMap.TryGetValue(ProjectJsonEntryName, out var projectEntry))
            {
                return new ProjectLoadResult
                {
                    SourcePath = sourceLabel,
                    Errors = [$"Project archive is missing '{ProjectJsonEntryName}'."]
                };
            }

            SceneProject project;
            try
            {
                using var reader = new StreamReader(projectEntry.Open());
                project = SceneProject.FromJson(reader.ReadToEnd());
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or ArgumentException)
            {
                return new ProjectLoadResult
                {
                    SourcePath = sourceLabel,
                    Errors = [$"Failed to deserialize '{ProjectJsonEntryName}': {ex.Message}"]
                };
            }

            ProjectPackageManifest? pkgManifest = null;
            if (entryMap.TryGetValue(PackageManifestEntryName, out var pkgManifestEntry))
            {
                try
                {
                    using var reader = new StreamReader(pkgManifestEntry.Open());
                    pkgManifest = JsonSerializer.Deserialize<ProjectPackageManifest>(reader.ReadToEnd(), JsonOptions);
                }
                catch (JsonException ex)
                {
                    warnings.Add($"Failed to parse '{PackageManifestEntryName}'; continuing with project.json only ({ex.Message}).");
                }
            }

            var cacheBase = Path.Combine(
                string.IsNullOrWhiteSpace(extractionCacheRoot)
                    ? Path.Combine(assetResolver.ArchiveCacheRoot, "mrender-projects")
                    : Path.GetFullPath(extractionCacheRoot),
                SanitizeArchiveFileName(project.ProjectId));

            // 1. Resolve referenced and embedded packs
            if (pkgManifest is not null)
            {
                foreach (var packRef in pkgManifest.PackReferences)
                {
                    if (library.Packs.TryGetValue(packRef.PackId, out var installedManifest))
                    {
                        if (!string.Equals(installedManifest.Version, packRef.Version, StringComparison.Ordinal))
                        {
                            warnings.Add(
                                $"Pack '{packRef.PackId}' version mismatch: project saved with v{packRef.Version}, installed is v{installedManifest.Version}.");
                        }

                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(packRef.EmbeddedArchivePath))
                    {
                        var normPackPath = NormalizeRelativePath(packRef.EmbeddedArchivePath);
                        if (!HasPathTraversal(packRef.EmbeddedArchivePath) &&
                            entryMap.TryGetValue(normPackPath, out var embeddedPackEntry))
                        {
                            var extractedPackFile = Path.Combine(cacheBase, "packs", $"{SanitizeArchiveFileName(packRef.PackId)}.mrpack");
                            Directory.CreateDirectory(Path.GetDirectoryName(extractedPackFile)!);

                            const long maxEmbeddedPackBytes = 256L * 1024 * 1024;
                            var extractedOk = CopyStreamBounded(embeddedPackEntry.Open(), extractedPackFile, maxEmbeddedPackBytes);
                            if (!extractedOk)
                            {
                                warnings.Add($"Embedded pack '{packRef.PackId}' exceeded maximum extraction size ({maxEmbeddedPackBytes / (1024 * 1024)} MB).");
                                continue;
                            }

                            var packResult = AnimationPackLoader.LoadFromArchive(extractedPackFile, verifyReferencedFiles: true);
                            if (packResult.IsSuccess && packResult.Manifest is not null)
                            {
                                library.RegisterOrReplacePack(packResult.Manifest);
                                assetResolver.RegisterArchivePack(packResult.Manifest.PackId, extractedPackFile);
                                loadedEmbeddedPacks.Add(packResult.Manifest.PackId);
                                foreach (var w in packResult.Warnings)
                                    warnings.Add($"[Embedded pack '{packRef.PackId}'] {w}");
                            }
                            else
                            {
                                warnings.Add($"Failed to load embedded pack '{packRef.PackId}': {string.Join("; ", packResult.Errors)}");
                            }
                        }
                        else
                        {
                            warnings.Add($"Embedded pack archive '{packRef.EmbeddedArchivePath}' for '{packRef.PackId}' was not found inside .mrender.");
                        }
                    }
                    else
                    {
                        warnings.Add(
                            $"Referenced {(packRef.IsBuiltin ? "built-in " : "")}pack '{packRef.PackId}' (v{packRef.Version}) is not installed and was not embedded.");
                    }
                }

                // 2. Extract any standalone embedded custom character/audio files and remap paths cleanly
                foreach (var assetRec in pkgManifest.EmbeddedAssets)
                {
                    if (HasPathTraversal(assetRec.ArchiveEntryPath))
                        continue;

                    var normAssetPath = NormalizeRelativePath(assetRec.ArchiveEntryPath);
                    if (!entryMap.TryGetValue(normAssetPath, out var assetEntry))
                        continue;

                    var extractedFile = Path.GetFullPath(Path.Combine(cacheBase, normAssetPath));
                    var relCheck = Path.GetRelativePath(cacheBase, extractedFile);
                    if (relCheck.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relCheck))
                        continue;

                    const long maxEmbeddedAssetBytes = 256L * 1024 * 1024;
                    if (!CopyStreamBounded(assetEntry.Open(), extractedFile, maxEmbeddedAssetBytes))
                    {
                        warnings.Add($"Embedded asset '{assetRec.ArchiveEntryPath}' exceeded maximum extraction size ({maxEmbeddedAssetBytes / (1024 * 1024)} MB).");
                        continue;
                    }

                    extractedAssets[assetRec.OriginalPath] = extractedFile;
                }

                // Remap character/audio paths whose original external paths don't exist locally to extracted paths
                if (extractedAssets.Count > 0)
                    RemapMissingExternalPaths(project, extractedAssets);
            }

            return new ProjectLoadResult
            {
                Project = project,
                PackageManifest = pkgManifest,
                SourcePath = sourceLabel,
                LoadedEmbeddedPackIds = loadedEmbeddedPacks,
                ExtractedAssetPaths = extractedAssets,
                Warnings = warnings,
                Errors = errors
            };
        }
    }

    internal static void RemapMissingExternalPaths(SceneProject project, IReadOnlyDictionary<string, string> extractedAssets)
    {
        foreach (var ct in project.CharacterTracks.ToArray())
        {
            if (!File.Exists(ct.CharacterAssetPath) &&
                extractedAssets.TryGetValue(ct.CharacterAssetPath, out var extracted))
            {
                project.UpdateCharacterTrack(ct with { CharacterAssetPath = extracted });
            }
        }

        foreach (var at in project.AudioTracks.ToArray())
        {
            foreach (var clip in at.Clips.ToArray())
            {
                var newAssetPath = clip.AssetPath;
                var newLipSyncPath = clip.LipSyncDataPath;
                var changed = false;

                if (!File.Exists(clip.AssetPath) &&
                    extractedAssets.TryGetValue(clip.AssetPath, out var extractedAudio))
                {
                    newAssetPath = extractedAudio;
                    changed = true;
                }

                if (!string.IsNullOrWhiteSpace(clip.LipSyncDataPath) &&
                    !File.Exists(clip.LipSyncDataPath) &&
                    extractedAssets.TryGetValue(clip.LipSyncDataPath, out var extractedLipSync))
                {
                    newLipSyncPath = extractedLipSync;
                    changed = true;
                }

                if (changed)
                {
                    project.UpdateAudioClip(at.TrackId, clip with
                    {
                        AssetPath = newAssetPath,
                        LipSyncDataPath = newLipSyncPath
                    });
                }
            }
        }

        foreach (var scenery in project.Sceneries.ToArray())
        {
            if (!File.Exists(scenery.AssetPath) &&
                extractedAssets.TryGetValue(scenery.AssetPath, out var extractedScenery))
            {
                project.UpdateScenery(scenery with { AssetPath = extractedScenery });
            }
        }

        foreach (var prop in project.Props.ToArray())
        {
            var updated = prop;
            var propChanged = false;

            if (!string.IsNullOrWhiteSpace(updated.CustomAssetPath) &&
                !File.Exists(updated.CustomAssetPath) &&
                extractedAssets.TryGetValue(updated.CustomAssetPath, out var extractedProp))
            {
                updated = updated with { CustomAssetPath = extractedProp };
                propChanged = true;
            }

            if (updated.Kind == ScenePropKind.LiquidCache && updated.LiquidCache is not null)
            {
                var lc = updated.LiquidCache;
                var newSource = lc.SourcePath;
                var newPreview = lc.PreviewGlbSequencePath;
                var lcChanged = false;

                if (!string.IsNullOrWhiteSpace(lc.SourcePath) &&
                    !File.Exists(lc.SourcePath) && !Directory.Exists(lc.SourcePath) &&
                    extractedAssets.TryGetValue(lc.SourcePath, out var extractedLiquid))
                {
                    newSource = extractedLiquid;
                    lcChanged = true;
                }

                if (!string.IsNullOrWhiteSpace(lc.PreviewGlbSequencePath) &&
                    !File.Exists(lc.PreviewGlbSequencePath) && !Directory.Exists(lc.PreviewGlbSequencePath) &&
                    extractedAssets.TryGetValue(lc.PreviewGlbSequencePath, out var extractedPreview))
                {
                    newPreview = extractedPreview;
                    lcChanged = true;
                }

                if (lcChanged)
                {
                    updated = updated with
                    {
                        LiquidCache = lc with
                        {
                            SourcePath = newSource,
                            PreviewGlbSequencePath = newPreview
                        }
                    };
                    propChanged = true;
                }
            }

            if (propChanged)
                project.UpdateProp(updated);
        }

        foreach (var shader in project.CustomShaders.ToArray())
        {
            var newShaderPath = shader.ShaderFilePath;
            var changed = false;
            if (!string.IsNullOrWhiteSpace(shader.ShaderFilePath) &&
                !File.Exists(shader.ShaderFilePath) &&
                extractedAssets.TryGetValue(shader.ShaderFilePath, out var extractedShader))
            {
                newShaderPath = extractedShader;
                changed = true;
            }

            Dictionary<string, ShaderUniformValue>? newUniforms = null;
            if (shader.UniformValues is { Count: > 0 })
            {
                foreach (var (uName, uVal) in shader.UniformValues)
                {
                    if (uVal.Type == ShaderUniformType.Sampler2D &&
                        !string.IsNullOrWhiteSpace(uVal.TexturePath) &&
                        !File.Exists(uVal.TexturePath) &&
                        extractedAssets.TryGetValue(uVal.TexturePath, out var extractedTex))
                    {
                        newUniforms ??= new Dictionary<string, ShaderUniformValue>(shader.UniformValues, StringComparer.Ordinal);
                        newUniforms[uName] = uVal with { TexturePath = extractedTex };
                        changed = true;
                    }
                }
            }

            if (changed)
            {
                project.UpdateCustomShader(shader with
                {
                    ShaderFilePath = newShaderPath,
                    UniformValues = newUniforms ?? shader.UniformValues
                });
            }
        }

        // Remap custom .hdr/.exr skyboxes and .cube LUTs embedded inside the .mrender archive.
        var envTrack = project.EnvironmentTrack;
        var envChanged = false;
        var remappedBaseSky = envTrack.CustomSkyboxPath;
        if (!string.IsNullOrWhiteSpace(remappedBaseSky) &&
            !File.Exists(remappedBaseSky) &&
            extractedAssets.TryGetValue(remappedBaseSky, out var extractedSky))
        {
            remappedBaseSky = extractedSky;
            envChanged = true;
        }

        var remappedPostFx = envTrack.PostFx ?? new EnvironmentPostFxSettings();
        if (!string.IsNullOrWhiteSpace(remappedPostFx.LutFilePath) &&
            !File.Exists(remappedPostFx.LutFilePath) &&
            extractedAssets.TryGetValue(remappedPostFx.LutFilePath, out var extractedLut))
        {
            remappedPostFx = remappedPostFx with { LutFilePath = extractedLut };
            envChanged = true;
        }

        EnvironmentCue[]? remappedEnvCues = null;
        if (envTrack.Cues is { Count: > 0 })
        {
            for (var i = 0; i < envTrack.Cues.Count; i++)
            {
                var c = envTrack.Cues[i];
                var updatedCue = c;
                if (!string.IsNullOrWhiteSpace(c.CustomSkyboxPathOverride) &&
                    !File.Exists(c.CustomSkyboxPathOverride) &&
                    extractedAssets.TryGetValue(c.CustomSkyboxPathOverride, out var extractedCueSky))
                {
                    updatedCue = updatedCue with { CustomSkyboxPathOverride = extractedCueSky };
                }

                if (!string.IsNullOrWhiteSpace(c.LutFilePathOverride) &&
                    !File.Exists(c.LutFilePathOverride) &&
                    extractedAssets.TryGetValue(c.LutFilePathOverride, out var extractedCueLut))
                {
                    updatedCue = updatedCue with { LutFilePathOverride = extractedCueLut };
                }

                if (!ReferenceEquals(updatedCue, c))
                {
                    remappedEnvCues ??= envTrack.Cues.ToArray();
                    remappedEnvCues[i] = updatedCue;
                    envChanged = true;
                }
            }
        }

        if (envChanged)
        {
            project.SetEnvironmentTrack(envTrack with
            {
                CustomSkyboxPath = remappedBaseSky,
                PostFx = remappedPostFx,
                Cues = remappedEnvCues ?? envTrack.Cues
            });
        }
    }

    private static HashSet<string> CollectReferencedPackIds(SceneProject project, AnimationLibrary library)
    {
        var packIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var ct in project.CharacterTracks)
        {
            if (!string.IsNullOrWhiteSpace(ct.PackId))
                packIds.Add(ct.PackId);
        }

        foreach (var graph in project.CharacterGraphs.Values)
        {
            foreach (var node in graph.Nodes.Values)
            {
                if (library.TryGetAnimation(node.AnimationId, out var anim) && anim is not null)
                {
                    if (!string.IsNullOrWhiteSpace(anim.PackId))
                        packIds.Add(anim.PackId);

                    static void AddClipPack(AnimationClipRef? clip, HashSet<string> target)
                    {
                        if (clip is not null && !string.IsNullOrWhiteSpace(clip.SourcePackId))
                            target.Add(clip.SourcePackId);
                    }

                    AddClipPack(anim.Main, packIds);
                    AddClipPack(anim.Enter, packIds);
                    AddClipPack(anim.Exit, packIds);
                    if (anim.Participants is { Count: > 0 })
                    {
                        foreach (var participant in anim.Participants)
                            AddClipPack(participant.Clip, packIds);
                    }

                    foreach (var ov in anim.ClipOverrides)
                        AddClipPack(ov.Clip, packIds);

                    foreach (var ancestorId in anim.ResolvedInheritanceChain)
                    {
                        var ancSlash = ancestorId.IndexOf('/');
                        if (ancSlash > 0)
                            packIds.Add(ancestorId[..ancSlash]);
                    }
                }
                else
                {
                    var slashIdx = node.AnimationId.IndexOf('/');
                    if (slashIdx > 0)
                        packIds.Add(node.AnimationId[..slashIdx]);
                }
            }
        }

        return packIds;
    }

    private static bool IsBuiltinPack(string packId, IReadOnlySet<string>? explicitBuiltins)
    {
        if (explicitBuiltins is not null)
            return explicitBuiltins.Contains(packId);

        return packId.StartsWith("builtin", StringComparison.OrdinalIgnoreCase);
    }

    private static string SanitizeArchiveFileName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "item";

        Span<char> buf = stackalloc char[raw.Length];
        for (var i = 0; i < raw.Length; i++)
        {
            var ch = raw[i];
            buf[i] = char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_' ? ch : '_';
        }

        return new string(buf);
    }

    private static string NormalizeRelativePath(string path)
    {
        var normalized = path.Replace('\\', '/').Trim();
        while (normalized.StartsWith("./", StringComparison.Ordinal))
            normalized = normalized[2..];
        return normalized.TrimStart('/');
    }

    private static string? ResolveSiblingFileCaseInsensitive(string baseDir, string normalizedRelativePath)
    {
        if (string.IsNullOrWhiteSpace(baseDir) || string.IsNullOrWhiteSpace(normalizedRelativePath))
            return null;

        var direct = Path.Combine(baseDir, normalizedRelativePath.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(direct))
            return direct;

        var segments = normalizedRelativePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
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

    private static bool CopyStreamBounded(Stream source, string destinationFile, long maxBytes)
    {
        using (source)
        {
            var parent = Path.GetDirectoryName(destinationFile);
            if (!string.IsNullOrEmpty(parent))
                Directory.CreateDirectory(parent);

            var tempPath = $"{destinationFile}.{Guid.NewGuid():N}.tmp";
            try
            {
                using (var dst = File.Create(tempPath))
                {
                    var buffer = new byte[65536];
                    long total = 0;
                    int read;
                    while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        total += read;
                        if (total > maxBytes)
                        {
                            dst.Close();
                            try { File.Delete(tempPath); } catch (Exception) { }
                            return false;
                        }
                        dst.Write(buffer, 0, read);
                    }
                }

                File.Move(tempPath, destinationFile, overwrite: true);
                return true;
            }
            catch
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch (Exception) { }
                throw;
            }
        }
    }

    private static bool HasPathTraversal(string path)
    {
        var segments = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Any(segment => segment == "..");
    }
}
