using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using ModularRender.Core.Animations;
using ModularRender.Core.Compiler;
using ModularRender.Core.Graph;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class ProjectPackagingTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ModularRender.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate ModularRender.sln above test output directory.");
    }

    private static (AnimationPackManifest CustomManifest, string ArchivePath) CreateCustomPackArchive(string tempRoot)
    {
        var manifest = new AnimationPackManifest
        {
            PackId = "custom_parkour",
            Name = "Custom Parkour",
            Version = "2.1.0",
            Author = "Creator",
            License = "CC0-1.0",
            Animations =
            [
                new ModularAnimation
                {
                    GroupId = "parkour",
                    AnimationId = "vault_low",
                    DisplayName = "Low Vault",
                    Loop = false,
                    Main = new AnimationClipRef("clips/vault_low.glb", "VaultLow", 0.9f),
                    ParentGroups = ["locomotion", "idle"],
                    EntryStance = "standing",
                    ExitStance = "standing",
                    Tags = ["parkour", "athletic"]
                }
            ]
        };

        var archivePath = Path.Combine(tempRoot, "custom_parkour.mrpack");
        byte[] dummyGlb = [0x67, 0x6C, 0x54, 0x46, 0x02, 0x00, 0x00, 0x00, 0x10, 0x00, 0x00, 0x00];
        AnimationPackLoader.SaveToArchive(
            manifest,
            archivePath,
            new Dictionary<string, byte[]> { ["clips/vault_low.glb"] = dummyGlb });

        return (manifest, archivePath);
    }

    [Fact]
    public void ProjectPackager_DefaultModeReferencesBuiltinsAndEmbedsCustomPacksAndExternalAssets()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"mr_pkg_default_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var repoRoot = FindRepoRoot();
            var starterDir = Path.Combine(repoRoot, "assets", "builtin-packs", "starter-humanoid");
            var starterLoad = AnimationPackLoader.LoadFromDirectory(starterDir, verifyReferencedFiles: true);
            Assert.True(starterLoad.IsSuccess);

            var (customManifest, customArchivePath) = CreateCustomPackArchive(tempRoot);
            var externalAudioPath = Path.Combine(tempRoot, "custom_voice.wav");
            byte[] audioBytes = [0x52, 0x49, 0x46, 0x46, 0x24, 0x00, 0x00, 0x00];
            File.WriteAllBytes(externalAudioPath, audioBytes);

            // Authoring environment has both builtin_starter and custom_parkour loaded.
            var authorLibrary = new AnimationLibrary();
            authorLibrary.RegisterPack(starterLoad.Manifest!);
            authorLibrary.RegisterPack(customManifest);

            var authorResolver = new MultiPackAssetResolver(Path.Combine(tempRoot, "author_cache"));
            authorResolver.RegisterDirectoryPack(starterLoad.Manifest!.PackId, starterDir);
            authorResolver.RegisterArchivePack(customManifest.PackId, customArchivePath);

            var project = new SceneProject("hybrid_pkg_scene", "Parkour Studio");
            var heroGraph = new SceneFlowGraph("g_hero");
            heroGraph.AddNode(new SceneFlowNode { NodeId = "n1", AnimationId = "builtin_starter/idle:stand_relaxed" });
            heroGraph.AddNode(new SceneFlowNode { NodeId = "n2", AnimationId = "custom_parkour/parkour:vault_low" });
            heroGraph.AddLink(new SceneFlowLink { LinkId = "l1", FromNodeId = "n1", ToNodeId = "n2" });
            heroGraph.SetEntryNode("n1");

            project.AddCharacterTrack(
                new CharacterTrack { TrackId = "c_hero", DisplayName = "Hero", GraphId = "g_hero", PackId = "builtin_starter" },
                heroGraph);
            project.AddAudioTrack(new AudioTrack
            {
                TrackId = "aud_vo",
                Name = "VO",
                Role = AudioBusRole.Dialogue,
                Clips =
                [
                    new AudioTrackClip
                    {
                        ClipId = "vo1",
                        Label = "Vault Effort",
                        AssetPath = externalAudioPath,
                        StartTime = 1.0f,
                        DurationSeconds = 0.8f
                    }
                ]
            });

            var mrenderPath = Path.Combine(tempRoot, "scene_default.mrender");
            var saveResult = ProjectPackager.SaveToArchive(
                project,
                mrenderPath,
                authorLibrary,
                authorResolver,
                new ProjectSaveOptions
                {
                    BundleMode = ProjectBundleMode.ReferenceBuiltinsEmbedCustom,
                    BuiltinPackIds = new HashSet<string>(StringComparer.Ordinal) { "builtin_starter" }
                });

            Assert.Empty(saveResult.Warnings);
            var builtinRef = Assert.Single(saveResult.PackageManifest.PackReferences, r => r.PackId == "builtin_starter");
            Assert.True(builtinRef.IsBuiltin);
            Assert.Null(builtinRef.EmbeddedArchivePath);

            var customRef = Assert.Single(saveResult.PackageManifest.PackReferences, r => r.PackId == "custom_parkour");
            Assert.False(customRef.IsBuiltin);
            Assert.Equal("packs/custom_parkour.mrpack", customRef.EmbeddedArchivePath);
            Assert.Single(saveResult.PackageManifest.EmbeddedAssets);

            // Simulate opening on another machine: delete original external audio & custom pack archive; only builtin_starter is installed!
            File.Delete(externalAudioPath);
            File.Delete(customArchivePath);

            var targetLibrary = new AnimationLibrary();
            targetLibrary.RegisterPack(starterLoad.Manifest!);
            var targetResolver = new MultiPackAssetResolver(Path.Combine(tempRoot, "target_cache"));
            targetResolver.RegisterDirectoryPack(starterLoad.Manifest!.PackId, starterDir);

            var loadResult = ProjectPackager.LoadFromArchive(mrenderPath, targetLibrary, targetResolver);
            Assert.True(loadResult.IsSuccess, string.Join("; ", loadResult.Errors));
            Assert.Empty(loadResult.Warnings);
            Assert.Equal(["custom_parkour"], loadResult.LoadedEmbeddedPackIds);
            Assert.True(targetLibrary.TryGetAnimation("custom_parkour/parkour:vault_low", out _));
            Assert.True(targetResolver.TryReadBytes("custom_parkour", "clips/vault_low.glb", out var readGlb));
            Assert.NotEmpty(readGlb);

            // External audio path should be remapped cleanly to extracted cached copy.
            var loadedAudioPath = loadResult.Project!.AudioTracks[0].Clips[0].AssetPath;
            Assert.True(File.Exists(loadedAudioPath));
            Assert.Equal(audioBytes, File.ReadAllBytes(loadedAudioPath));

            var compiled = TimelineCompiler.Compile(loadResult.Project, targetLibrary);
            Assert.False(compiled.HasErrors);
            Assert.Equal(2.75f, compiled.TotalDuration, precision: 2);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void ProjectPackager_SelfContainedModeBundlesBuiltinsAndOpensWithEmptyLibrary()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"mr_pkg_self_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var repoRoot = FindRepoRoot();
            var starterDir = Path.Combine(repoRoot, "assets", "builtin-packs", "starter-humanoid");
            var starterLoad = AnimationPackLoader.LoadFromDirectory(starterDir, verifyReferencedFiles: true);
            Assert.True(starterLoad.IsSuccess);

            var authorLibrary = new AnimationLibrary();
            authorLibrary.RegisterPack(starterLoad.Manifest!);
            var authorResolver = new MultiPackAssetResolver(Path.Combine(tempRoot, "author_cache"));
            authorResolver.RegisterDirectoryPack(starterLoad.Manifest!.PackId, starterDir);

            var project = new SceneProject("self_contained_scene", "Self Contained");
            var g = new SceneFlowGraph("g1");
            g.AddNode(new SceneFlowNode { NodeId = "n1", AnimationId = "builtin_starter/idle:stand_relaxed" });
            g.AddNode(new SceneFlowNode { NodeId = "n2", AnimationId = "builtin_starter/locomotion:walk_casual" });
            g.AddLink(new SceneFlowLink { LinkId = "l1", FromNodeId = "n1", ToNodeId = "n2" });
            g.SetEntryNode("n1");

            project.AddCharacterTrack(
                new CharacterTrack
                {
                    TrackId = "c1",
                    DisplayName = "Lead",
                    GraphId = "g1",
                    PackId = "builtin_starter",
                    CharacterAssetPath = "characters/humanoid_mannequin.glb"
                },
                g);

            var bundlePath = Path.Combine(tempRoot, "portable_all.mrender");
            var saveResult = ProjectPackager.SaveToArchive(
                project,
                bundlePath,
                authorLibrary,
                authorResolver,
                new ProjectSaveOptions { BundleMode = ProjectBundleMode.SelfContainedBundleAll });

            Assert.Empty(saveResult.Warnings);
            Assert.Equal(ProjectBundleMode.SelfContainedBundleAll, saveResult.PackageManifest.BundleMode);
            var packRef = Assert.Single(saveResult.PackageManifest.PackReferences);
            Assert.Equal("packs/builtin_starter.mrpack", packRef.EmbeddedArchivePath);

            // Open on a completely blank library & resolver (no built-in packs installed!).
            var emptyLibrary = new AnimationLibrary();
            var emptyResolver = new MultiPackAssetResolver(Path.Combine(tempRoot, "empty_cache"));

            var loadResult = ProjectPackager.LoadFromArchive(bundlePath, emptyLibrary, emptyResolver);
            Assert.True(loadResult.IsSuccess, string.Join("; ", loadResult.Errors));
            Assert.Equal(["builtin_starter"], loadResult.LoadedEmbeddedPackIds);

            // Verify both animation clips and character mannequin .glb are resolvable from embedded archive!
            Assert.True(emptyResolver.TryResolveFilePath("builtin_starter", "characters/humanoid_mannequin.glb", out var rigFile));
            Assert.True(File.Exists(rigFile));
            Assert.True(emptyResolver.TryResolveFilePath("builtin_starter", "clips/walk_casual.glb", out var clipFile));
            Assert.True(File.Exists(clipFile));

            var compiled = TimelineCompiler.Compile(loadResult.Project!, emptyLibrary);
            Assert.False(compiled.HasErrors);
            Assert.True(compiled.TotalDuration > 3.0f);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void ProjectPackager_RejectsPathTraversalAndReportsMissingReferencedPack()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"mr_pkg_sec_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            // 1. Tampered ZIP with "../escape.txt" must be rejected cleanly.
            var badZipPath = Path.Combine(tempRoot, "evil.mrender");
            using (var zip = ZipFile.Open(badZipPath, ZipArchiveMode.Create))
            {
                var pEntry = zip.CreateEntry("project.json");
                using (var w = new StreamWriter(pEntry.Open()))
                    w.Write(new SceneProject("p", "Bad").ToJson());

                var evil = zip.CreateEntry("../escape.txt");
                using (var w = new StreamWriter(evil.Open()))
                    w.Write("nope");
            }

            var lib = new AnimationLibrary();
            var resolver = new MultiPackAssetResolver(Path.Combine(tempRoot, "cache"));
            var badLoad = ProjectPackager.LoadFromArchive(badZipPath, lib, resolver);
            Assert.False(badLoad.IsSuccess);
            Assert.Contains(badLoad.Errors, e => e.Contains("path traversal", StringComparison.OrdinalIgnoreCase));

            // 2. Missing unembedded built-in pack emits clear warning.
            var missingRefPath = Path.Combine(tempRoot, "missing_builtin.mrender");
            var proj = new SceneProject("p_miss", "Needs Builtin");
            var g = new SceneFlowGraph("g");
            g.AddNode(new SceneFlowNode { NodeId = "n1", AnimationId = "builtin_starter/idle:stand_relaxed" });
            g.SetEntryNode("n1");
            proj.AddCharacterTrack(new CharacterTrack { TrackId = "c1", DisplayName = "A", GraphId = "g", PackId = "builtin_starter" }, g);

            ProjectPackager.SaveToArchive(
                proj,
                missingRefPath,
                lib,
                resolver,
                new ProjectSaveOptions { BundleMode = ProjectBundleMode.ReferenceBuiltinsEmbedCustom });

            var warnLoad = ProjectPackager.LoadFromArchive(missingRefPath, lib, resolver);
            Assert.True(warnLoad.IsSuccess);
            Assert.Contains(warnLoad.Warnings, w => w.Contains("builtin_starter", StringComparison.Ordinal));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void AnimationPackLoader_ExportsSingleMranimAndSupportsRegisterOrReplaceReimport()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"mr_mranim_exp_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var repoRoot = FindRepoRoot();
            var starterDir = Path.Combine(repoRoot, "assets", "builtin-packs", "starter-humanoid");
            var starterLoad = AnimationPackLoader.LoadFromDirectory(starterDir, verifyReferencedFiles: true);
            Assert.True(starterLoad.IsSuccess);

            var lib = new AnimationLibrary();
            lib.RegisterPack(starterLoad.Manifest!);
            var resolver = new MultiPackAssetResolver(Path.Combine(tempRoot, "cache"));
            resolver.RegisterDirectoryPack("builtin_starter", starterDir);

            var walkAnim = lib.GetAnimation("builtin_starter/locomotion:walk_casual");
            var mranimPath = Path.Combine(tempRoot, "walk_casual.mranim");
            var missing = AnimationPackLoader.ExportSingleAnimation(
                walkAnim,
                resolver,
                mranimPath,
                exportPackId: "exported_walk",
                author: "Tester",
                license: "CC0-1.0");

            Assert.Empty(missing);
            Assert.True(File.Exists(mranimPath));

            var reimport = AnimationPackLoader.LoadFromArchive(mranimPath, verifyReferencedFiles: true);
            Assert.True(reimport.IsSuccess, string.Join("; ", reimport.Errors));
            Assert.Empty(reimport.Warnings);
            Assert.Single(reimport.NormalizedAnimations);
            Assert.Equal("exported_walk/locomotion:walk_casual", reimport.NormalizedAnimations[0].Id);

            // First RegisterOrReplacePack adds it (returns false); second replaces cleanly (returns true).
            Assert.False(lib.RegisterOrReplacePack(reimport.Manifest!));
            Assert.True(lib.RegisterOrReplacePack(reimport.Manifest!));

            resolver.RegisterArchivePack("exported_walk", mranimPath);
            Assert.True(resolver.TryResolveFilePath("exported_walk", "clips/walk_start.glb", out var enterPath));
            Assert.True(File.Exists(enterPath));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void BuiltinStarterDemoExample_LoadsCleanlyAndCompilesWithoutErrors()
    {
        var repoRoot = FindRepoRoot();
        var starterDir = Path.Combine(repoRoot, "assets", "builtin-packs", "starter-humanoid");
        var expressiveDir = Path.Combine(repoRoot, "assets", "builtin-packs", "studio-expressive");
        var demoPath = Path.Combine(repoRoot, "assets", "examples", "starter_demo.mrender");

        Assert.True(File.Exists(demoPath), $"Missing example starter demo at '{demoPath}'.");

        var starterLoad = AnimationPackLoader.LoadFromDirectory(starterDir, verifyReferencedFiles: true);
        Assert.True(starterLoad.IsSuccess, string.Join("; ", starterLoad.Errors));
        var expressiveLoad = AnimationPackLoader.LoadFromDirectory(expressiveDir, verifyReferencedFiles: true);
        Assert.True(expressiveLoad.IsSuccess, string.Join("; ", expressiveLoad.Errors));

        var library = new AnimationLibrary();
        library.RegisterPack(starterLoad.Manifest!);
        library.RegisterPack(expressiveLoad.Manifest!);
        var resolver = new MultiPackAssetResolver();
        resolver.RegisterDirectoryPack(starterLoad.Manifest!.PackId, starterDir);
        resolver.RegisterDirectoryPack(expressiveLoad.Manifest!.PackId, expressiveDir);

        var loaded = ProjectPackager.LoadFromArchive(demoPath, library, resolver);
        Assert.True(loaded.IsSuccess, string.Join("; ", loaded.Errors));
        Assert.Empty(loaded.Warnings);
        Assert.NotNull(loaded.Project);
        Assert.Equal(4, loaded.Project.CharacterTracks.Count);
        Assert.Equal(3, loaded.Project.Props.Count);
        Assert.Single(loaded.Project.SyncGroups);
        Assert.Equal(2, loaded.Project.CustomShaders.Count);
        Assert.Single(loaded.Project.AudioTracks);
        Assert.Equal(5, loaded.Project.CameraTrack.Shots.Count);
        Assert.Equal(2, loaded.Project.EnvironmentTrack.Cues.Count);

        var compat = CompatibilityGraph.Build(library);
        var compiled = TimelineCompiler.Compile(loaded.Project, library, compat);
        Assert.False(compiled.HasErrors, string.Join("; ", compiled.Diagnostics.Select(d => d.Message)));
        // Intentional multi-layer upper-body override on Hero emits BODY_PART_CONFLICT; no other warnings should occur.
        Assert.DoesNotContain(
            compiled.Diagnostics,
            d => d.Severity == DiagnosticSeverity.Warning && d.Code != "BODY_PART_CONFLICT");
        Assert.True(compiled.TotalDuration > 12.0f);
    }

    [Fact]
    public void ResolveSceneNameForSave_UsesFilenameOnFirstSaveOnlyWhenUnnamed()
    {
        Assert.Equal("Winter Shrine", ProjectPackager.ResolveSceneNameForSave(
            "Untitled Scene",
            "/tmp/Winter Shrine.mrender",
            isFirstSave: true));

        Assert.Equal("Winter Shrine", ProjectPackager.ResolveSceneNameForSave(
            "Untitled Scene",
            "/tmp/Winter Shrine_bundle.mrender",
            isFirstSave: true,
            ProjectBundleMode.SelfContainedBundleAll));

        // Preserves explicitly set custom scene name even on first save.
        Assert.Equal("My Custom Title", ProjectPackager.ResolveSceneNameForSave(
            "My Custom Title",
            "/tmp/other_filename.mrender",
            isFirstSave: true));

        // Does not overwrite scene name on subsequent saves even if still named "Untitled Scene".
        Assert.Equal("Untitled Scene", ProjectPackager.ResolveSceneNameForSave(
            "Untitled Scene",
            "/tmp/renamed_file.mrender",
            isFirstSave: false));
    }
}
