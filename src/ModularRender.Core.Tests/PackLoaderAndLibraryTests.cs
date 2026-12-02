using System;
using System.Collections.Generic;
using System.IO;
using ModularRender.Core.Animations;
using ModularRender.Core.Packs;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class PackLoaderAndLibraryTests
{
    private static AnimationPackManifest CreateSamplePack(string packId = "builtin") => new()
    {
        PackId = packId,
        Name = "Built-in Locomotion Pack",
        Version = "1.0.0",
        Author = "modular-render",
        License = "CC0-1.0",
        Thumbnail = "thumb.png",
        Animations =
        [
            new ModularAnimation
            {
                GroupId = "idle",
                AnimationId = "stand_relaxed",
                DisplayName = "Relaxed Stand",
                Main = new AnimationClipRef("clips/stand.glb", "Stand", 2.0f),
                EntryStance = "standing",
                Tags = ["casual"]
            },
            new ModularAnimation
            {
                PackId = packId,
                GroupId = "locomotion",
                AnimationId = "walk_casual",
                DisplayName = "Casual Walk",
                Main = new AnimationClipRef("clips/walk.glb", "Walk", 1.2f),
                Enter = new AnimationClipRef("clips/walk_start.glb", "WalkStart", 0.4f),
                Exit = new AnimationClipRef("clips/walk_stop.glb", "WalkStop", 0.4f),
                NeutralPoints = [0.0f, 0.5f],
                ParentGroups = ["idle"],
                EntryStance = "standing",
                Tags = ["casual", "everyday"]
            }
        ]
    };

    [Fact]
    public void ArchiveRoundTrip_SupportsUnifiedMranimAndMrpackBundles()
    {
        var manifest = CreateSamplePack("builtin");
        var assets = new Dictionary<string, byte[]>
        {
            ["clips/stand.glb"] = [1, 2, 3],
            ["clips/walk.glb"] = [4, 5, 6],
            ["clips/walk_start.glb"] = [7, 8, 9],
            ["clips/walk_stop.glb"] = [10, 11, 12],
            ["thumb.png"] = [13, 14]
        };

        using var memoryStream = new MemoryStream();
        AnimationPackLoader.SaveToArchive(manifest, memoryStream, assets);
        memoryStream.Position = 0;

        var loaded = AnimationPackLoader.LoadFromArchive(memoryStream, "builtin.mrpack");

        Assert.True(loaded.IsSuccess);
        Assert.Empty(loaded.Errors);
        Assert.Empty(loaded.Warnings);
        Assert.NotNull(loaded.Manifest);
        Assert.Equal("builtin", loaded.Manifest.PackId);
        Assert.Equal(2, loaded.NormalizedAnimations.Count);
        Assert.All(loaded.NormalizedAnimations, a => Assert.Equal("builtin", a.PackId));
        Assert.Contains(loaded.NormalizedAnimations, a => a.Id == "builtin/idle:stand_relaxed");
        Assert.Contains(loaded.NormalizedAnimations, a => a.Id == "builtin/locomotion:walk_casual");
    }

    [Fact]
    public void LoadFromArchive_ReportsMissingClipsAsWarningsAndRejectsPathTraversal()
    {
        var manifestWithMissingClips = CreateSamplePack("missing_test");
        using var stream1 = new MemoryStream();
        AnimationPackLoader.SaveToArchive(manifestWithMissingClips, stream1);
        stream1.Position = 0;

        var missingResult = AnimationPackLoader.LoadFromArchive(stream1, "missing.mrpack");
        Assert.True(missingResult.IsSuccess);
        Assert.NotEmpty(missingResult.Warnings);
        Assert.Contains(missingResult.Warnings, w => w.Contains("clips/walk.glb"));

        var traversalManifest = new AnimationPackManifest
        {
            PackId = "evil_pack",
            Name = "Evil Pack",
            Animations =
            [
                new ModularAnimation
                {
                    GroupId = "idle",
                    AnimationId = "bad",
                    Main = new AnimationClipRef("../escape.glb", "Bad", 1.0f)
                }
            ]
        };

        using var stream2 = new MemoryStream();
        AnimationPackLoader.SaveToArchive(traversalManifest, stream2);
        stream2.Position = 0;

        var traversalResult = AnimationPackLoader.LoadFromArchive(stream2, "evil.mranim");
        Assert.False(traversalResult.IsSuccess);
        Assert.Contains(traversalResult.Errors, e => e.Contains("unsafe clip path"));
    }

    [Fact]
    public void LoadFromDirectory_LoadsManifestAndVerifiesReferencedFiles()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mr_pack_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(tempDir, "clips"));

        try
        {
            var manifestJson = """
            {
              "schema_version": 1,
              "pack_id": "dir_pack",
              "name": "Directory Pack",
              "version": "0.2.0",
              "animations": [
                {
                  "group_id": "idle",
                  "animation_id": "stand",
                  "main": { "file": "clips/stand.glb", "clip": "Stand", "duration_seconds": 1.5 }
                }
              ]
            }
            """;

            File.WriteAllText(Path.Combine(tempDir, AnimationPackLoader.ManifestFileName), manifestJson);
            File.WriteAllBytes(Path.Combine(tempDir, "clips", "stand.glb"), [0x67, 0x6C, 0x54, 0x46]);

            var loaded = AnimationPackLoader.LoadFromDirectory(tempDir);

            Assert.True(loaded.IsSuccess);
            Assert.Empty(loaded.Warnings);
            Assert.Single(loaded.NormalizedAnimations);
            Assert.Equal("dir_pack/idle:stand", loaded.NormalizedAnimations[0].Id);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ManifestValidate_RejectsMismatchedAnimationPackIdAndDuplicates()
    {
        var manifest = new AnimationPackManifest
        {
            PackId = "pack_a",
            Name = "Pack A",
            Animations =
            [
                new ModularAnimation
                {
                    PackId = "pack_b",
                    GroupId = "idle",
                    AnimationId = "stand",
                    Main = new AnimationClipRef("clips/stand.glb", "Stand", 1.0f)
                },
                new ModularAnimation
                {
                    GroupId = "idle",
                    AnimationId = "dup",
                    Main = new AnimationClipRef("clips/dup1.glb", "Dup1", 1.0f)
                },
                new ModularAnimation
                {
                    GroupId = "idle",
                    AnimationId = "dup",
                    Main = new AnimationClipRef("clips/dup2.glb", "Dup2", 1.0f)
                }
            ]
        };

        var errors = manifest.Validate();
        Assert.Contains(errors, e => e.Contains("does not match manifest pack_id"));
        Assert.Contains(errors, e => e.Contains("Duplicate animation id"));
    }

    [Fact]
    public void AnimationLibrary_SupportsCrossPackSharedGroupsAndUnregister()
    {
        var library = new AnimationLibrary();
        library.RegisterPack(CreateSamplePack("builtin"));
        library.RegisterPack(new AnimationPackManifest
        {
            PackId = "parkour",
            Name = "Parkour Pack",
            Animations =
            [
                new ModularAnimation
                {
                    GroupId = "locomotion",
                    AnimationId = "sprint_fast",
                    Main = new AnimationClipRef("clips/sprint.glb", "Sprint", 0.8f),
                    EntryStance = "standing",
                    Tags = ["athletic", "everyday"]
                }
            ]
        });

        Assert.Equal(2, library.Packs.Count);
        Assert.Equal(3, library.Animations.Count);

        var locomotion = library.GetByGroup("locomotion");
        Assert.Equal(2, locomotion.Count);
        Assert.Contains(locomotion, a => a.Id == "builtin/locomotion:walk_casual");
        Assert.Contains(locomotion, a => a.Id == "parkour/locomotion:sprint_fast");

        var everyday = library.FindByTag("EVERYDAY");
        Assert.Equal(2, everyday.Count);

        Assert.True(library.UnregisterPack("parkour"));
        Assert.Single(library.GetByGroup("locomotion"));
        Assert.False(library.TryGetAnimation("parkour/locomotion:sprint_fast", out _));
    }
}
