using System;
using System.IO;
using System.Linq;
using ModularRender.Core.Animations;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class AutoSaveManagerTests
{
    [Fact]
    public void WriteSnapshot_PrunesOldestRollingBackupsPerSession()
    {
        var tempDir = CreateTempDir();
        try
        {
            var now = new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);
            var manager = new AutoSaveManager(
                tempDir,
                appVersion: "1.0.0",
                sessionId: "sess_alpha",
                processId: 4242,
                utcNow: () => now,
                isProcessAlive: (_, _) => false);

            var project = new SceneProject("proj_1", "Rolling Backup Scene", 30);

            for (var i = 1; i <= 5; i++)
            {
                now = now.AddMinutes(3);
                project.SetProjectSettings($"Revision {i}", 30, null);
                manager.WriteSnapshot(
                    project.ProjectId,
                    project.Name,
                    project.ToJson(),
                    sourceProjectPath: null,
                    characterCount: 1,
                    durationSeconds: 4.5f,
                    maxBackupsPerSession: 3);
            }

            // A new session inspecting the directory should see only the 3 newest snapshots for sess_alpha.
            var nextManager = new AutoSaveManager(
                tempDir,
                appVersion: "1.0.0",
                sessionId: "sess_beta",
                processId: 5000,
                utcNow: () => now.AddMinutes(5),
                isProcessAlive: (_, _) => false);

            var sessions = nextManager.DiscoverRecoverableSessions();
            var session = Assert.Single(sessions);
            Assert.Equal("sess_alpha", session.SessionId);
            Assert.Equal(3, session.Snapshots.Count);
            Assert.Equal("Revision 5", session.Latest.Metadata.ProjectName);
            Assert.Equal("Revision 4", session.Snapshots[1].Metadata.ProjectName);
            Assert.Equal("Revision 3", session.Snapshots[2].Metadata.ProjectName);
        }
        finally
        {
            CleanupTempDir(tempDir);
        }
    }

    [Fact]
    public void DiscoverRecoverableSessions_SkipsCurrentSessionLiveProcessesAndCorruptFiles()
    {
        var tempDir = CreateTempDir();
        try
        {
            var t0 = new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
            var project = new SceneProject("proj_a", "Crashed Project", 30);

            // Crashed session (dead PID 1111)
            var crashed = new AutoSaveManager(tempDir, "1.0.0", "crashed_sess", 1111, () => t0, (_, _) => false);
            crashed.WriteSnapshot(project.ProjectId, "Crashed Project", project.ToJson(), null, 2, 8.0f);

            // Another concurrent live instance (alive PID 2222)
            var liveOther = new AutoSaveManager(tempDir, "1.0.0", "live_other", 2222, () => t0.AddMinutes(1), (_, _) => false);
            liveOther.WriteSnapshot("proj_b", "Live Other Project", project.ToJson(), null, 1, 3.0f);

            // Corrupt snapshot & stale temp file
            File.WriteAllText(Path.Combine(tempDir, $"autosave_corrupt{AutoSaveManager.SnapshotFileExtension}"), "{ not valid json");
            var staleTmp = Path.Combine(tempDir, $"autosave_interrupted{AutoSaveManager.TempFileExtension}");
            File.WriteAllText(staleTmp, "partial write");
            File.SetLastWriteTimeUtc(staleTmp, t0.AddMinutes(-15).UtcDateTime);

            // Current running session (PID 3333)
            var current = new AutoSaveManager(
                tempDir,
                "1.0.0",
                "current_sess",
                3333,
                () => t0.AddMinutes(2),
                isProcessAlive: (pid, _) => pid == 2222);
            current.WriteSnapshot("proj_c", "Current Project", project.ToJson(), null, 1, 2.0f);

            var discovered = current.DiscoverRecoverableSessions();
            var only = Assert.Single(discovered);
            Assert.Equal("crashed_sess", only.SessionId);
            Assert.Equal("Crashed Project", only.Latest.Metadata.ProjectName);
            Assert.False(File.Exists(staleTmp));
        }
        finally
        {
            CleanupTempDir(tempDir);
        }
    }

    [Fact]
    public void LoadSnapshotForRecovery_HydratesEmbeddedPackFromSourceArchiveAndRecoversEditedProject()
    {
        var tempDir = CreateTempDir();
        try
        {
            // 1. Build a small custom animation pack and save an initial .mrender project embedding it.
            var packDir = Path.Combine(tempDir, "custom_pack");
            Directory.CreateDirectory(packDir);
            var clipPath = Path.Combine(packDir, "idle.glb");
            File.WriteAllBytes(clipPath, [0x67, 0x6C, 0x54, 0x46, 0x02, 0x00, 0x00, 0x00]); // minimal bytes

            var packManifest = new AnimationPackManifest
            {
                PackId = "custom_recovery_pack",
                Name = "Custom Recovery Pack",
                Version = "1.0.0",
                Animations =
                [
                    new ModularAnimation
                    {
                        AnimationId = "idle_wave",
                        DisplayName = "Idle Wave",
                        GroupId = "idle",
                        EntryStance = "standing",
                        ExitStance = "standing",
                        Main = new AnimationClipRef("idle.glb", "IdleWave", 1.5f)
                    }
                ]
            };

            var sourceLibrary = new AnimationLibrary();
            sourceLibrary.RegisterPack(packManifest);
            var sourceResolver = new MultiPackAssetResolver();
            sourceResolver.RegisterDirectoryPack(packManifest.PackId, packDir);

            var originalProject = new SceneProject("proj_recover", "Original Title", 30);
            var track = new CharacterTrack
            {
                TrackId = "actor_1",
                DisplayName = "Hero",
                GraphId = "graph_actor_1",
                PackId = packManifest.PackId,
                CharacterAssetPath = "idle.glb"
            };
            originalProject.AddCharacterTrack(track);
            originalProject.GetGraphForTrack("actor_1").AddNode(new SceneFlowNode
            {
                NodeId = "n1",
                AnimationId = "custom_recovery_pack/idle:idle_wave"
            });

            var archivePath = Path.Combine(tempDir, "scene.mrender");
            ProjectPackager.SaveToArchive(
                originalProject,
                archivePath,
                sourceLibrary,
                sourceResolver,
                new ProjectSaveOptions { BundleMode = ProjectBundleMode.ReferenceBuiltinsEmbedCustom });

            // 2. Simulate unsaved user edits after opening scene.mrender, auto-saved before crash.
            originalProject.SetProjectSettings("Edited Before Crash", 60, 12.5f);

            var autosaveDir = Path.Combine(tempDir, "autosave");
            var crashedSession = new AutoSaveManager(autosaveDir, "1.0.0", "sess_crash", 7777, isProcessAlive: (_, _) => false);
            var savedEntry = crashedSession.WriteSnapshot(
                originalProject.ProjectId,
                originalProject.Name,
                originalProject.ToJson(),
                sourceProjectPath: archivePath,
                characterCount: originalProject.CharacterTracks.Count,
                durationSeconds: 12.5f);

            // 3. Recover into a fresh library/resolver (without custom_recovery_pack pre-installed).
            var freshLibrary = new AnimationLibrary();
            var freshResolver = new MultiPackAssetResolver(Path.Combine(tempDir, "cache"));
            var result = AutoSaveManager.LoadSnapshotForRecovery(savedEntry.FilePath, freshLibrary, freshResolver);

            Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
            Assert.NotNull(result.Project);
            Assert.Equal("Edited Before Crash", result.Project!.Name);
            Assert.Equal(60, result.Project.FrameRate);
            Assert.Equal(12.5f, result.Project.DurationOverrideSeconds);
            Assert.Contains("custom_recovery_pack", result.LoadedEmbeddedPackIds);
            Assert.True(freshLibrary.Packs.ContainsKey("custom_recovery_pack"));
            Assert.Equal(archivePath, result.Metadata?.SourceProjectPath);
        }
        finally
        {
            CleanupTempDir(tempDir);
        }
    }

    [Fact]
    public void MarkCleanShutdown_RemovesOnlyCurrentAndAdoptedSessionSnapshots()
    {
        var tempDir = CreateTempDir();
        try
        {
            var project = new SceneProject("proj_clean", "Clean Scene", 30);

            var oldCrash = new AutoSaveManager(tempDir, "1.0.0", "old_crash", 1001, isProcessAlive: (_, _) => false);
            oldCrash.WriteSnapshot(project.ProjectId, "Old Crash", project.ToJson(), null, 1, 2f);

            var adoptedCrash = new AutoSaveManager(tempDir, "1.0.0", "adopted_crash", 1002, isProcessAlive: (_, _) => false);
            adoptedCrash.WriteSnapshot(project.ProjectId, "Adopted Crash", project.ToJson(), null, 1, 2f);

            var active = new AutoSaveManager(tempDir, "1.0.0", "active_sess", 1003, isProcessAlive: (_, _) => false);
            active.WriteSnapshot(project.ProjectId, "Active Work", project.ToJson(), null, 1, 2f);

            active.MarkCleanShutdown(adoptedRecoverySessionId: "adopted_crash");

            var verifier = new AutoSaveManager(tempDir, "1.0.0", "next_sess", 1004, isProcessAlive: (_, _) => false);
            var remaining = verifier.DiscoverRecoverableSessions();
            var single = Assert.Single(remaining);
            Assert.Equal("old_crash", single.SessionId);

            var discarded = verifier.DiscardAllRecoverableSessions();
            Assert.Equal(1, discarded);
            Assert.Empty(verifier.DiscoverRecoverableSessions());
        }
        finally
        {
            CleanupTempDir(tempDir);
        }
    }

    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"mrender_autosave_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void CleanupTempDir(string dir)
    {
        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);
    }
}
