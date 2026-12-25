using System;
using System.IO;
using System.Linq;
using ModularRender.Core.Audio;
using ModularRender.Core.Export;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;
using ModularRender.Mcp;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class SmartStoryboardAndFrameRangeTests : IDisposable
{
    private readonly string _tempRoot;

    public SmartStoryboardAndFrameRangeTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"mrender_sb_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
                Directory.Delete(_tempRoot, recursive: true);
        }
        catch (Exception)
        {
            // Ignore temp cleanup errors.
        }
    }

    [Fact]
    public void SmartStoryboardGenerator_CreatesMultiShotSequenceAlignedToDialogueAndBeats()
    {
        var project = new SceneProject("p_sb", "Storyboard Demo", frameRate: 30);
        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "char_a",
            DisplayName = "Alice",
            GraphId = "g_a"
        }, new SceneFlowGraph("g_a"));
        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "char_b",
            DisplayName = "Bob",
            GraphId = "g_b"
        }, new SceneFlowGraph("g_b"));

        project.AddCameraShot(new CameraShot
        {
            ShotId = "seed_len",
            StartTime = 0f,
            DurationSeconds = 10.0f
        });

        project.AddTimelineMarker(new TimelineMarker { MarkerId = "b1", TimeSeconds = 3.0f, Label = "Beat" });
        project.AddTimelineMarker(new TimelineMarker { MarkerId = "b2", TimeSeconds = 6.0f, Label = "Beat" });

        project.AddAudioTrack(new AudioTrack
        {
            TrackId = "aud_dlg",
            Name = "Dialogue",
            Role = AudioBusRole.Dialogue,
            Clips =
            [
                new AudioTrackClip
                {
                    ClipId = "c1",
                    Label = "Bob speaks",
                    AssetPath = "bob.wav",
                    StartTime = 3.1f,
                    DurationSeconds = 3.0f,
                    TargetCharacterTrackId = "char_b"
                }
            ]
        });

        var compiled = TimelineCompiler.Compile(project, new AnimationLibrary());
        var shots = SmartStoryboardGenerator.GenerateShots(project, compiled, new SmartStoryboardOptions
        {
            MinShotDurationSeconds = 1.5f,
            MaxShotDurationSeconds = 4.0f,
            BeatSnapToleranceSeconds = 0.35f
        });

        Assert.True(shots.Count >= 3);
        Assert.Equal(DirectorShotPreset.EstablishingWide, shots[0].Preset);
        // Cut near 3.1s should snap to beat marker at 3.0s and frame Bob during his dialogue.
        var bobShot = shots.FirstOrDefault(s => MathF.Abs(s.StartTime - 3.0f) < 0.05f);
        Assert.NotNull(bobShot);
        Assert.Equal("char_b", bobShot!.TargetCharacterTrackId);
    }

    [Fact]
    public void McpToolkit_AutoDirectCameras_AppliesGeneratedShots()
    {
        var projPath = Path.Combine(_tempRoot, "auto_dir.json");
        var project = new SceneProject("p_ad", "Auto Direct", frameRate: 30);
        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "char_1",
            DisplayName = "Hero",
            GraphId = "g1"
        }, new SceneFlowGraph("g1"));
        project.AddCameraShot(new CameraShot { ShotId = "s0", StartTime = 0f, DurationSeconds = 8f });
        File.WriteAllText(projPath, project.ToJson());

        var env = new ToolkitEnvironment(new ToolkitOptions
        {
            WorkspaceRoot = _tempRoot,
            IncludeUserImportedPacks = false
        });
        var toolkit = new ModularRenderToolkit(env);
        var res = toolkit.AutoDirectCameras(projPath, replaceExisting: true, minShotSeconds: 1.5f, maxShotSeconds: 3.0f);
        Assert.NotNull(res);

        var reloaded = SceneProject.FromJson(File.ReadAllText(projPath));
        Assert.True(reloaded.CameraTrack.Shots.Count >= 2);
    }

    [Fact]
    public void CliRenderArguments_FrameRange_ParsesAndSlicesScheduleDeterministically()
    {
        var parsed = CliRenderArguments.Parse(
        [
            "--render", "scene.mrender",
            "--out", "/tmp/frames",
            "--format", "png",
            "--fps", "30",
            "--frame-range", "16:30"
        ]);

        Assert.True(parsed.IsValid, string.Join("; ", parsed.Errors));
        Assert.NotNull(parsed.Request);
        Assert.Equal(16, parsed.Request!.Settings.StartFrameOneBased);
        Assert.Equal(30, parsed.Request.Settings.EndFrameOneBased);

        var schedule = RenderExportPlanner.BuildFrameSchedule(2.0f, parsed.Request.Settings);
        Assert.Equal(15, schedule.Count);
        Assert.Equal(16, schedule[0].FrameNumberOneBased);
        Assert.Equal(30, schedule[^1].FrameNumberOneBased);
        Assert.Equal(15f / 30f, schedule[0].TimeSeconds, precision: 4);

        var bad = CliRenderArguments.Parse(
        [
            "--render", "scene.mrender",
            "--out", "/tmp/frames",
            "--frame-range", "30:10"
        ]);
        Assert.False(bad.IsValid);
    }
}
