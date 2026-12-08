using System;
using System.IO;
using System.Linq;
using ModularRender.Core.Animations;
using ModularRender.Core.Audio;
using ModularRender.Core.Interactions;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class ProjectFileInventoryTests
{
    [Fact]
    public void Collect_GroupsAllProjectAssetsWithAbsolutePaths_AndDetectsMissingFiles()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"mr_files_inv_{Guid.NewGuid():N}");
        var packDir = Path.Combine(tempRoot, "pack_a");
        var clipsDir = Path.Combine(packDir, "clips");
        var charsDir = Path.Combine(packDir, "characters");
        Directory.CreateDirectory(clipsDir);
        Directory.CreateDirectory(charsDir);

        try
        {
            var projectFile = Path.Combine(tempRoot, "demo.mrender");
            var charFile = Path.Combine(charsDir, "hero.glb");
            var clipFile = Path.Combine(clipsDir, "walk.glb");
            var propFile = Path.Combine(tempRoot, "chair.glb");
            var sceneryFile = Path.Combine(tempRoot, "room.glb");
            var audioFile = Path.Combine(tempRoot, "voice.wav");
            var lipSyncFile = Path.Combine(tempRoot, "voice.rhubarb.json");
            var missingScenery = Path.Combine(tempRoot, "missing_env.glb");

            File.WriteAllBytes(projectFile, [1, 2, 3]);
            File.WriteAllBytes(charFile, [1, 2, 3]);
            File.WriteAllBytes(clipFile, [1, 2, 3]);
            File.WriteAllBytes(propFile, [1, 2, 3]);
            File.WriteAllBytes(sceneryFile, [1, 2, 3]);
            File.WriteAllBytes(audioFile, [1, 2, 3]);
            File.WriteAllText(lipSyncFile, "{}");

            var library = new AnimationLibrary();
            library.RegisterOrReplacePack(new AnimationPackManifest
            {
                PackId = "pack_a",
                Name = "Pack A",
                Version = "1.0.0",
                Animations =
                [
                    new ModularAnimation
                    {
                        PackId = "pack_a",
                        GroupId = "locomotion",
                        AnimationId = "walk",
                        DisplayName = "Walk",
                        Loop = true,
                        Main = new AnimationClipRef("clips/walk.glb", "Walk", 1.0f)
                    }
                ]
            });

            var resolver = new MultiPackAssetResolver();
            resolver.RegisterDirectoryPack("pack_a", packDir);

            var project = new SceneProject("inv_proj", "Inventory Scene", 30);
            var graph = new SceneFlowGraph("g1");
            graph.AddNode(new SceneFlowNode
            {
                NodeId = "n1",
                AnimationId = "pack_a/locomotion:walk"
            });

            project.AddCharacterTrack(new CharacterTrack
            {
                TrackId = "c1",
                DisplayName = "Hero",
                GraphId = "g1",
                PackId = "pack_a",
                CharacterAssetPath = "characters/hero.glb"
            }, graph);

            project.AddProp(new SceneProp
            {
                PropId = "p1",
                DisplayName = "Custom Chair",
                Kind = ScenePropKind.CustomMesh,
                CustomAssetPath = propFile
            });

            project.AddScenery(new SceneScenery
            {
                SceneryId = "s1",
                DisplayName = "Studio Room",
                AssetPath = sceneryFile
            });
            project.AddScenery(new SceneScenery
            {
                SceneryId = "s2",
                DisplayName = "Missing Room",
                AssetPath = missingScenery
            });

            project.AddAudioTrack(new AudioTrack
            {
                TrackId = "a1",
                Name = "Dialogue",
                Role = AudioBusRole.Dialogue,
                Clips =
                [
                    new AudioTrackClip
                    {
                        ClipId = "ac1",
                        Label = "Greeting",
                        AssetPath = audioFile,
                        LipSyncDataPath = lipSyncFile
                    }
                ]
            });

            var snapshot = ProjectFileInventory.Collect(project, library, resolver, projectFile);

            Assert.Equal(9, snapshot.TotalCount);
            Assert.Equal(1, snapshot.MissingCount);

            Assert.Single(snapshot.GetByCategory(ProjectFileCategory.Project));
            Assert.Equal(Path.GetFullPath(projectFile), snapshot.GetByCategory(ProjectFileCategory.Project)[0].AbsolutePath);

            Assert.Single(snapshot.GetByCategory(ProjectFileCategory.Characters));
            Assert.Equal(Path.GetFullPath(charFile), snapshot.GetByCategory(ProjectFileCategory.Characters)[0].AbsolutePath);

            Assert.Single(snapshot.GetByCategory(ProjectFileCategory.Props));
            Assert.Equal(Path.GetFullPath(propFile), snapshot.GetByCategory(ProjectFileCategory.Props)[0].AbsolutePath);

            var sceneries = snapshot.GetByCategory(ProjectFileCategory.Scenery);
            Assert.Equal(2, sceneries.Count);
            Assert.Contains(sceneries, s => s.AbsolutePath == Path.GetFullPath(sceneryFile) && s.Exists);
            Assert.Contains(sceneries, s => s.AbsolutePath == Path.GetFullPath(missingScenery) && !s.Exists);

            var audios = snapshot.GetByCategory(ProjectFileCategory.AudioAndLipSync);
            Assert.Equal(2, audios.Count);
            Assert.Contains(audios, a => a.AbsolutePath == Path.GetFullPath(audioFile));
            Assert.Contains(audios, a => a.AbsolutePath == Path.GetFullPath(lipSyncFile));

            var packs = snapshot.GetByCategory(ProjectFileCategory.Packs);
            Assert.Single(packs);
            Assert.True(packs[0].IsDirectory);
            Assert.Equal(Path.GetFullPath(packDir), packs[0].AbsolutePath);

            var clips = snapshot.GetByCategory(ProjectFileCategory.AnimationClips);
            Assert.Single(clips);
            Assert.Equal(Path.GetFullPath(clipFile), clips[0].AbsolutePath);

            // Every returned entry exposes both an absolute path and a clean relative path
            Assert.All(snapshot.Entries, e =>
            {
                Assert.True(Path.IsPathRooted(e.AbsolutePath), $"Not absolute: {e.AbsolutePath}");
                Assert.False(string.IsNullOrWhiteSpace(e.RelativePath));
                Assert.False(Path.IsPathRooted(e.RelativePath), $"Expected relative path, got: {e.RelativePath}");
            });

            Assert.Equal("demo.mrender", snapshot.GetByCategory(ProjectFileCategory.Project)[0].RelativePath);
            Assert.Equal("pack_a/characters/hero.glb", snapshot.GetByCategory(ProjectFileCategory.Characters)[0].RelativePath);
            Assert.Equal("pack_a/clips/walk.glb", snapshot.GetByCategory(ProjectFileCategory.AnimationClips)[0].RelativePath);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void Collect_GroupsMmdCharacterTexturesIntoSingleCharacterEntryWithMainPmxPath()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"mr_mmd_files_inv_{Guid.NewGuid():N}");
        var modelDir = Path.Combine(tempRoot, "mmd_char");
        var texDir = Path.Combine(modelDir, "tex");
        Directory.CreateDirectory(texDir);

        try
        {
            var projectFile = Path.Combine(tempRoot, "mmd_demo.mrender");
            var pmxFile = Path.Combine(modelDir, "heroine.pmx");
            File.WriteAllBytes(projectFile, [1, 2, 3]);
            File.WriteAllBytes(pmxFile, MmdLoaderAndPackagingTests.BuildSyntheticPmx(utf8: true));
            File.WriteAllBytes(Path.Combine(texDir, "face.png"), [1, 2, 3]);
            File.WriteAllBytes(Path.Combine(texDir, "hair.png"), [1, 2, 3]);

            var library = new AnimationLibrary();
            var resolver = new MultiPackAssetResolver();
            var project = new SceneProject("mmd_proj", "MMD Scene", 30);
            project.AddCharacterTrack(new CharacterTrack
            {
                TrackId = "c_mmd",
                DisplayName = "Heroine",
                GraphId = "g_mmd",
                CharacterAssetPath = pmxFile
            }, new SceneFlowGraph("g_mmd"));

            var snapshot = ProjectFileInventory.Collect(project, library, resolver, projectFile);

            var characters = snapshot.GetByCategory(ProjectFileCategory.Characters);
            var singleChar = Assert.Single(characters);
            Assert.Equal(Path.GetFullPath(pmxFile), singleChar.AbsolutePath);
            Assert.Equal("mmd_char/heroine.pmx", singleChar.RelativePath);
            Assert.Equal(2, singleChar.RelatedFiles.Count);
            Assert.All(singleChar.RelatedFiles, rf => Assert.True(rf.Exists));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void UserCharacterLibrary_PersistsUpsertsDeduplicatesAndRemovesImportedCharacters()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"mr_user_chars_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var storePath = Path.Combine(tempRoot, "imported_characters.json");
            var pmxPath = Path.Combine(tempRoot, "ImportedCharacter1.pmx");
            var vrmPath = Path.Combine(tempRoot, "Avatar.vrm");

            var store = new UserCharacterLibrary(storePath);
            var rec1 = store.Upsert(pmxPath, "ImportedCharacter1", 1.0f, ["humanoid"], "MMD PMX 2.0");
            store.Upsert(vrmPath, "Avatar", 1.15f, ["humanoid", "anime"], "VRM 1.0");
            // Upserting the same path updates name/scale without duplicating and preserves Id.
            var rec1Updated = store.Upsert(pmxPath, "ImportedCharacter1 Default", 0.95f, ["humanoid"], "MMD PMX 2.0");

            Assert.Equal(rec1.Id, rec1Updated.Id);
            Assert.Equal(2, store.Entries.Count);
            Assert.Equal("ImportedCharacter1 Default", store.Entries[0].DisplayName);

            // Reload from disk in a fresh instance.
            var reloaded = new UserCharacterLibrary(storePath);
            Assert.Equal(2, reloaded.Entries.Count);
            Assert.Equal("ImportedCharacter1 Default", reloaded.Entries[0].DisplayName);
            Assert.Equal(0.95f, reloaded.Entries[0].Scale, precision: 4);
            Assert.Equal("MMD PMX 2.0", reloaded.Entries[0].FormatLabel);

            Assert.True(reloaded.Remove(pmxPath));
            Assert.Single(reloaded.Entries);
            Assert.Equal("Avatar", reloaded.Entries[0].DisplayName);

            var reloadedAfterRemove = new UserCharacterLibrary(storePath);
            Assert.Single(reloadedAfterRemove.Entries);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void UserPropLibrary_PersistsUpsertsDeduplicatesAndRemovesPropsAndSceneries()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"mr_user_props_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var storePath = Path.Combine(tempRoot, "imported_props.json");
            var propPath = Path.Combine(tempRoot, "Moon.glb");
            var sceneryPath = Path.Combine(tempRoot, "StudioRoom.glb");

            var store = new UserPropLibrary(storePath);
            var rec1 = store.Upsert(propPath, "Moon", ImportedPropRole.Prop, 1.0f);
            store.Upsert(sceneryPath, "Studio Room", ImportedPropRole.Scenery, 1.0f);
            var rec1Updated = store.Upsert(propPath, "Stylized Moon", ImportedPropRole.Prop, 0.5f);

            Assert.Equal(rec1.Id, rec1Updated.Id);
            Assert.Equal(2, store.Entries.Count);
            Assert.Equal("Stylized Moon", store.Entries[0].DisplayName);
            Assert.Equal(ImportedPropRole.Prop, store.Entries[0].Role);

            var reloaded = new UserPropLibrary(storePath);
            Assert.Equal(2, reloaded.Entries.Count);
            Assert.Equal("Stylized Moon", reloaded.Entries[0].DisplayName);
            Assert.Equal(0.5f, reloaded.Entries[0].Scale, precision: 4);
            Assert.Equal("GLB", reloaded.Entries[0].FormatLabel);
            Assert.Equal(ImportedPropRole.Scenery, reloaded.Entries[1].Role);

            Assert.True(reloaded.Remove(propPath));
            Assert.Single(reloaded.Entries);
            Assert.Equal("Studio Room", reloaded.Entries[0].DisplayName);

            var reloadedAfterRemove = new UserPropLibrary(storePath);
            Assert.Single(reloadedAfterRemove.Entries);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void UserPackLibrary_PersistsUpsertsDeduplicatesByPackIdAndRemovesPacks()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"mr_user_packs_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var storePath = Path.Combine(tempRoot, "imported_packs.json");
            var pack1Path = Path.Combine(tempRoot, "dance_pack.mrpack");
            var pack2Path = Path.Combine(tempRoot, "wave_clip.mranim");
            var pack1NewPath = Path.Combine(tempRoot, "dance_pack_v2.mrpack");

            var store = new UserPackLibrary(storePath);
            var rec1 = store.Upsert(pack1Path, "custom_dance", "Dance Pack", "1.0.0", animationCount: 5, characterCount: 1);
            store.Upsert(pack2Path, "custom_wave", "Wave Clip", "1.0.0", animationCount: 1, characterCount: 0);
            // Re-importing same pack_id from a new path replaces the old entry and preserves Id.
            var rec1Updated = store.Upsert(pack1NewPath, "custom_dance", "Dance Pack v2", "2.0.0", animationCount: 8, characterCount: 1);

            Assert.Equal(rec1.Id, rec1Updated.Id);
            Assert.Equal(2, store.Entries.Count);
            Assert.True(store.ContainsPackId("custom_dance"));
            Assert.Equal("Dance Pack v2", store.Entries[0].DisplayName);
            Assert.Equal(8, store.Entries[0].AnimationCount);

            var reloaded = new UserPackLibrary(storePath);
            Assert.Equal(2, reloaded.Entries.Count);
            Assert.Equal("2.0.0", reloaded.Entries[0].Version);
            Assert.Equal(Path.GetFullPath(pack1NewPath), reloaded.Entries[0].FilePath);

            Assert.True(reloaded.Remove("custom_dance"));
            Assert.Single(reloaded.Entries);
            Assert.Equal("custom_wave", reloaded.Entries[0].PackId);

            var reloadedAfterRemove = new UserPackLibrary(storePath);
            Assert.Single(reloadedAfterRemove.Entries);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }
}
