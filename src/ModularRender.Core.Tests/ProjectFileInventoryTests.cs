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
}
