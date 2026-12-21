using System;
using System.IO;
using System.Linq;
using ModularRender.Core.Animations;
using ModularRender.Core.Export;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class BatchRenderQueueTests
{
    private static SceneProject CreateSampleProjectWithShots()
    {
        var project = new SceneProject("batch_scene", "Hero Showcase", frameRate: 30);
        var graph = new SceneFlowGraph("g_hero");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n1",
            AnimationId = "pack/idle:stand",
            Parameters = new NodeParameters { DurationSeconds = 4.0f }
        });
        graph.SetEntryNode("n1");
        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "char_1",
            DisplayName = "Hero",
            GraphId = "g_hero"
        }, graph);

        project.AddCameraShot(new CameraShot
        {
            ShotId = "shot_wide",
            Label = "Opening Wide",
            StartTime = 0f,
            DurationSeconds = 2.0f,
            Preset = DirectorShotPreset.EstablishingWide,
            TargetCharacterTrackId = "char_1"
        });
        project.AddCameraShot(new CameraShot
        {
            ShotId = "shot_close",
            Label = "Hero Close-Up",
            StartTime = 2.0f,
            DurationSeconds = 2.0f,
            Preset = DirectorShotPreset.CloseUpPortrait,
            TargetCharacterTrackId = "char_1"
        });

        return project;
    }

    [Fact]
    public void BatchRenderQueuePlanner_GeneratesCollisionFreeShotLookbookAngleAndProjectJobs()
    {
        var project = CreateSampleProjectWithShots();
        var template = new RenderExportSettings
        {
            OutputPath = "/tmp/renders/default.mp4",
            OutputKind = RenderOutputKind.Mp4Video,
            Width = 1280,
            Height = 720,
            FramesPerSecond = 30
        };

        var shotJobs = BatchRenderQueuePlanner.BuildShotJobs(project, template, "/tmp/renders", project.Name);
        Assert.Equal(2, shotJobs.Count);
        Assert.Equal("shot_wide", shotJobs[0].Settings.CameraOverride?.ShotId);
        Assert.Equal(0f, shotJobs[0].Settings.StartTimeSeconds, precision: 3);
        Assert.Equal(2.0f, shotJobs[0].Settings.EndTimeSeconds!.Value, precision: 3);
        Assert.Equal("shot_close", shotJobs[1].Settings.CameraOverride?.ShotId);
        Assert.Equal(2.0f, shotJobs[1].Settings.StartTimeSeconds, precision: 3);
        Assert.Equal(4.0f, shotJobs[1].Settings.EndTimeSeconds!.Value, precision: 3);
        Assert.NotEqual(shotJobs[0].Settings.OutputPath, shotJobs[1].Settings.OutputPath);

        var lookbookJobs = BatchRenderQueuePlanner.BuildLookbookVariantJobs(
            template, "/tmp/renders", project.Name,
            existingOutputPaths: shotJobs.Select(j => j.Settings.OutputPath));
        Assert.Equal(Enum.GetValues<LookbookPresetId>().Length, lookbookJobs.Count);
        Assert.Equal(lookbookJobs.Count, lookbookJobs.Select(j => j.Settings.OutputPath).Distinct(StringComparer.OrdinalIgnoreCase).Count());

        var angleJobs = BatchRenderQueuePlanner.BuildCameraAngleVariantJobs(
            template, "/tmp/renders", project.Name,
            targetCharacterTrackId: "char_1",
            existingOutputPaths: shotJobs.Concat(lookbookJobs).Select(j => j.Settings.OutputPath));
        Assert.Equal(5, angleJobs.Count);
        Assert.All(angleJobs, j =>
        {
            Assert.NotNull(j.Settings.CameraOverride?.DirectorPreset);
            Assert.Equal("char_1", j.Settings.CameraOverride!.TargetCharacterTrackId);
        });

        var projJobs = BatchRenderQueuePlanner.BuildProjectFileJobs(
            ["/tmp/a/scene_one.mrender", "/tmp/b/scene_one.mrender"],
            template,
            "/tmp/renders");
        Assert.Equal(2, projJobs.Count);
        Assert.All(projJobs, j => Assert.Equal(BatchRenderJobSourceKind.ProjectFile, j.SourceKind));
        // Duplicate filename stems from different folders must resolve to unique output files!
        Assert.NotEqual(projJobs[0].Settings.OutputPath, projJobs[1].Settings.OutputPath);
        Assert.EndsWith("_2.mp4", projJobs[1].Settings.OutputPath, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BatchRenderQueueDocument_ValidatesCollisionsAndRoundTripsJsonCleanly()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mr_batch_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var job1 = new BatchRenderJob
            {
                JobId = "job_1",
                Name = "Shot 1 Cycles",
                Enabled = true,
                SourceKind = BatchRenderJobSourceKind.CurrentProject,
                Settings = new RenderExportSettings
                {
                    OutputPath = Path.Combine(tempDir, "shot1.mp4"),
                    OutputKind = RenderOutputKind.Mp4Video,
                    RenderEngine = RenderEngineKind.BlenderCycles,
                    LookbookOverride = LookbookPresetId.GoldenHourRim,
                    CameraOverride = new CameraRenderOverride
                    {
                        FixedPosition = new SceneVec3(1f, 2f, 3f),
                        FixedTarget = new SceneVec3(0f, 1f, 0f),
                        FixedFovDegrees = 42f
                    },
                    CyclesSettings = CyclesRenderSettings.FromPreset(CyclesQualityPreset.DraftPreview)
                }
            };

            var collidingJob = job1 with { JobId = "job_2", Name = "Colliding Job" };
            var invalidDoc = new BatchRenderQueueDocument { Jobs = [job1, collidingJob] };
            Assert.Contains(invalidDoc.Validate(), e => e.Contains("Output path collision", StringComparison.OrdinalIgnoreCase));

            var job2 = new BatchRenderJob
            {
                JobId = "job_2",
                Name = "External Scene",
                Enabled = true,
                SourceKind = BatchRenderJobSourceKind.ProjectFile,
                ProjectArchivePath = Path.Combine(tempDir, "demo.mrender"),
                Settings = new RenderExportSettings
                {
                    OutputPath = Path.Combine(tempDir, "demo.mp4"),
                    OutputKind = RenderOutputKind.Mp4Video
                }
            };

            var validDoc = new BatchRenderQueueDocument
            {
                QueueName = "Overnight Queue",
                StopOnError = true,
                Jobs = [job1, job2]
            };
            Assert.Empty(validDoc.Validate());

            var queueFile = Path.Combine(tempDir, "overnight.mrbatch.json");
            validDoc.SaveToFile(queueFile);

            var reloaded = BatchRenderQueueDocument.LoadFromFile(queueFile);
            Assert.Equal("Overnight Queue", reloaded.QueueName);
            Assert.True(reloaded.StopOnError);
            Assert.Equal(2, reloaded.Jobs.Count);
            Assert.Equal(RenderEngineKind.BlenderCycles, reloaded.Jobs[0].Settings.RenderEngine);
            Assert.Equal(LookbookPresetId.GoldenHourRim, reloaded.Jobs[0].Settings.LookbookOverride);
            Assert.Equal(42f, reloaded.Jobs[0].Settings.CameraOverride!.FixedFovDegrees);
            Assert.Equal(BatchRenderJobSourceKind.ProjectFile, reloaded.Jobs[1].SourceKind);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void CompiledTimeline_Evaluate_AppliesShotPresetAndFixedCameraOverrides()
    {
        var project = CreateSampleProjectWithShots();
        var lib = new AnimationLibrary();
        lib.RegisterOrReplacePack(new AnimationPackManifest
        {
            PackId = "pack",
            Name = "Pack",
            Version = "1.0.0",
            Animations =
            [
                new ModularAnimation
                {
                    PackId = "pack",
                    GroupId = "idle",
                    AnimationId = "stand",
                    Loop = true,
                    Main = new AnimationClipRef("stand.glb", "Stand", 1.0f)
                }
            ]
        });

        var compiled = TimelineCompiler.Compile(project, lib);
        Assert.False(compiled.HasErrors);

        // At t=0.5 normal timeline uses shot_wide, but overriding ShotId="shot_close" forces shot_close!
        var normalSample = compiled.Evaluate(0.5f);
        Assert.Equal("shot_wide", normalSample.Camera.ActiveShotId);

        var forcedShot = compiled.Evaluate(0.5f, cameraOverride: new CameraRenderOverride { ShotId = "shot_close" });
        Assert.Equal("shot_close", forcedShot.Camera.ActiveShotId);
        Assert.Equal(DirectorShotPreset.CloseUpPortrait, forcedShot.Camera.Preset);

        // Director preset override synthesizes HeroOrbit cleanly
        var forcedPreset = compiled.Evaluate(0.5f, cameraOverride: new CameraRenderOverride
        {
            DirectorPreset = DirectorShotPreset.HeroOrbit,
            TargetCharacterTrackId = "char_1"
        });
        Assert.True(forcedPreset.Camera.HasActiveShot);
        Assert.Equal(DirectorShotPreset.HeroOrbit, forcedPreset.Camera.Preset);

        // Fixed Viewport camera override locks exact Position, LookAtTarget & FOV
        var fixedCam = compiled.Evaluate(0.5f, cameraOverride: new CameraRenderOverride
        {
            FixedPosition = new SceneVec3(4f, 2.5f, 5f),
            FixedTarget = new SceneVec3(0f, 1.1f, 0f),
            FixedFovDegrees = 35f
        });
        Assert.True(fixedCam.Camera.HasActiveShot);
        Assert.Equal(new SceneVec3(4f, 2.5f, 5f), fixedCam.Camera.Position);
        Assert.Equal(new SceneVec3(0f, 1.1f, 0f), fixedCam.Camera.LookAtTarget);
        Assert.Equal(35f, fixedCam.Camera.FovDegrees, precision: 3);
    }

    [Fact]
    public void CliBatchRenderArguments_ParsesValidAndInvalidInvocations()
    {
        var nonBatch = CliBatchRenderArguments.Parse(["--headless", "--quit"]);
        Assert.False(nonBatch.IsBatchRenderCommand);

        var missingVal = CliBatchRenderArguments.Parse(["--render-batch"]);
        Assert.True(missingVal.IsBatchRenderCommand);
        Assert.False(missingVal.IsValid);

        var parsed = CliBatchRenderArguments.Parse([
            "--headless",
            "--path", "src/ModularRender.App",
            "--render-batch", "/tmp/shots.mrbatch.json",
            "--stop-on-error",
            "--ffmpeg=/usr/bin/ffmpeg",
            "--blender", "/usr/bin/blender"
        ]);
        Assert.True(parsed.IsValid);
        Assert.Equal("/tmp/shots.mrbatch.json", parsed.Request!.QueueFilePath);
        Assert.True(parsed.Request.StopOnErrorOverride);
        Assert.Equal("/usr/bin/ffmpeg", parsed.Request.FfmpegExecutablePath);
        Assert.Equal("/usr/bin/blender", parsed.Request.BlenderExecutablePath);
    }
}
