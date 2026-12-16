using System;
using System.IO;
using ModularRender.Core.Audio;
using ModularRender.Core.Commands;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class TimelineMarkersAndWaveformTests
{
    [Fact]
    public void AudioWaveformExtractor_ExtractsAccurateMinMaxRmsBucketsFromWav()
    {
        const int sampleRate = 16000;
        const float duration = 2.0f;
        var samples = new float[(int)(sampleRate * duration)];

        // [0.0s .. 0.5s]: silence
        // [0.5s .. 1.5s]: 440 Hz sine wave at 0.8 amplitude
        // [1.5s .. 2.0s]: silence
        for (var i = (int)(0.5f * sampleRate); i < (int)(1.5f * sampleRate); i++)
        {
            var t = i / (float)sampleRate;
            samples[i] = 0.8f * MathF.Sin(2f * MathF.PI * 440f * t);
        }

        var wavBytes = WavLipSyncAnalyzer.EncodeMonoPcm16Wav(samples, sampleRate);
        var waveform = AudioWaveformExtractor.ExtractFromWavBytes(wavBytes, bucketsPerSecond: 200f);

        Assert.Equal(sampleRate, waveform.SampleRate);
        Assert.Equal(1, waveform.Channels);
        Assert.InRange(waveform.DurationSeconds, 1.99f, 2.01f);
        Assert.Equal(400, waveform.Buckets.Count);

        var silentRange = waveform.SampleRange(0.05f, 0.40f);
        Assert.InRange(silentRange.Max, 0f, 0.01f);
        Assert.InRange(silentRange.Min, -0.01f, 0f);
        Assert.InRange(silentRange.Rms, 0f, 0.01f);

        var toneRange = waveform.SampleRange(0.60f, 1.40f);
        Assert.InRange(toneRange.Max, 0.78f, 0.82f);
        Assert.InRange(toneRange.Min, -0.82f, -0.78f);
        Assert.InRange(toneRange.Rms, 0.52f, 0.60f); // 0.8 / sqrt(2) ~= 0.566

        // Out-of-range query stays safe and silent
        var oob = waveform.SampleRange(3.0f, 4.0f);
        Assert.Equal(0f, oob.Max);
        Assert.Equal(0f, oob.Min);
    }

    [Fact]
    public void AudioWaveformExtractor_DetectBeatTimestamps_FindsRhythmicPulsesAndIgnoresSilence()
    {
        const int sampleRate = 16000;
        const float duration = 3.0f;
        var samples = new float[(int)(sampleRate * duration)];

        // Synthesize 4 crisp percussion pulses at 0.5s, 1.0s, 1.5s, 2.0s, 2.5s (120 BPM)
        float[] expectedBeats = [0.5f, 1.0f, 1.5f, 2.0f, 2.5f];
        foreach (var beatTime in expectedBeats)
        {
            var startIdx = (int)(beatTime * sampleRate);
            var burstLen = (int)(0.07f * sampleRate);
            for (var k = 0; k < burstLen && startIdx + k < samples.Length; k++)
            {
                var env = MathF.Exp(-k / (0.018f * sampleRate));
                var t = k / (float)sampleRate;
                samples[startIdx + k] = 0.9f * env * MathF.Sin(2f * MathF.PI * 180f * t);
            }
        }

        var waveform = AudioWaveformExtractor.BuildFromMonoSamples(samples, sampleRate, channels: 1);
        var detected = AudioWaveformExtractor.DetectBeatTimestamps(waveform, sensitivity: 0.5f, minSpacingSeconds: 0.25f);

        Assert.Equal(expectedBeats.Length, detected.Count);
        for (var i = 0; i < expectedBeats.Length; i++)
            Assert.InRange(MathF.Abs(detected[i] - expectedBeats[i]), 0f, 0.08f);

        // Pure silence produces zero beats
        var silentWaveform = AudioWaveformExtractor.BuildFromMonoSamples(new float[sampleRate], sampleRate);
        Assert.Empty(AudioWaveformExtractor.DetectBeatTimestamps(silentWaveform));
    }

    [Fact]
    public void AudioWaveformProvider_CachesWavFileAndInvalidatesOnTimestampChange()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mrender_wf_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var wavPath = Path.Combine(tempDir, "cue.wav");
            var quiet = new float[8000];
            File.WriteAllBytes(wavPath, WavLipSyncAnalyzer.EncodeMonoPcm16Wav(quiet, 16000));

            var provider = new AudioWaveformProvider();
            Assert.True(provider.TryGetWaveform(wavPath, out var first));
            Assert.NotNull(first);
            Assert.InRange(first!.SampleRange(0f, 0.5f).Max, 0f, 0.01f);

            // Overwrite with loud signal and advance mtime
            var loud = new float[8000];
            for (var i = 0; i < loud.Length; i++)
                loud[i] = 0.9f * MathF.Sin(2f * MathF.PI * 300f * i / 16000f);
            File.WriteAllBytes(wavPath, WavLipSyncAnalyzer.EncodeMonoPcm16Wav(loud, 16000));
            File.SetLastWriteTimeUtc(wavPath, DateTime.UtcNow.AddSeconds(5));

            Assert.True(provider.TryGetWaveform(wavPath, out var refreshed));
            Assert.NotNull(refreshed);
            Assert.True(refreshed!.SampleRange(0f, 0.5f).Max > 0.8f);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void TimelineMarkerSnapHelper_SnapsTimestampsSpanEdgesAndNavigatesPrevNext()
    {
        TimelineMarker[] markers =
        [
            new() { MarkerId = "m1", TimeSeconds = 1.00f, Label = "Intro", Kind = TimelineMarkerKind.Bookmark },
            new() { MarkerId = "m2", TimeSeconds = 2.50f, Label = "Drop", Kind = TimelineMarkerKind.Beat },
            new() { MarkerId = "m3", TimeSeconds = 4.00f, Label = "Line 1", Kind = TimelineMarkerKind.Dialogue }
        ];

        // At 100 px/s, 10px threshold = 0.10s
        var snapNear = TimelineMarkerSnapHelper.SnapTime(2.44f, markers, pixelsPerSecond: 100f, snapThresholdPixels: 10f);
        Assert.True(snapNear.DidSnap);
        Assert.Equal(2.50f, snapNear.TimeSeconds);
        Assert.Equal("m2", snapNear.SnappedMarker?.MarkerId);

        var snapFar = TimelineMarkerSnapHelper.SnapTime(2.10f, markers, pixelsPerSecond: 100f, snapThresholdPixels: 10f);
        Assert.False(snapFar.DidSnap);
        Assert.Equal(2.10f, snapFar.TimeSeconds);

        // Excluding m2 prevents snapping to itself while dragging
        var snapExcluded = TimelineMarkerSnapHelper.SnapTime(2.50f, markers, pixelsPerSecond: 100f, snapThresholdPixels: 10f, excludeMarkerId: "m2");
        Assert.False(snapExcluded.DidSnap);

        // Span end edge snapping: clip duration 1.0s moved to start=2.95s -> end=3.95s snaps to m3 (4.00s) => start=3.00s
        var spanSnap = TimelineMarkerSnapHelper.SnapSpanStart(2.95f, durationSeconds: 1.0f, markers, pixelsPerSecond: 100f, snapThresholdPixels: 10f);
        Assert.True(spanSnap.DidSnap);
        Assert.Equal(3.00f, spanSnap.TimeSeconds, precision: 3);
        Assert.Equal("m3", spanSnap.SnappedMarker?.MarkerId);

        // Prev/Next navigation
        Assert.Equal("m2", TimelineMarkerSnapHelper.FindPreviousMarker(markers, 3.0f)?.MarkerId);
        Assert.Equal("m1", TimelineMarkerSnapHelper.FindPreviousMarker(markers, 2.50f)?.MarkerId);
        Assert.Null(TimelineMarkerSnapHelper.FindPreviousMarker(markers, 1.00f));

        Assert.Equal("m2", TimelineMarkerSnapHelper.FindNextMarker(markers, 1.00f)?.MarkerId);
        Assert.Equal("m3", TimelineMarkerSnapHelper.FindNextMarker(markers, 2.50f)?.MarkerId);
        Assert.Null(TimelineMarkerSnapHelper.FindNextMarker(markers, 4.00f));
    }

    [Fact]
    public void SceneProject_TimelineMarkers_CommandsSerializationAndLegacyCompatWorkCleanly()
    {
        var project = new SceneProject("proj_markers", "Beat Sync Scene", 30);
        var history = new CommandHistory();

        var m1 = new TimelineMarker { MarkerId = "m1", TimeSeconds = 3.0f, Label = "Chorus", Kind = TimelineMarkerKind.Beat };
        var m2 = new TimelineMarker { MarkerId = "m2", TimeSeconds = 1.25f, Label = "Intro", Kind = TimelineMarkerKind.Bookmark, Notes = "Start walk" };

        history.Execute(new AddTimelineMarkerCommand(project, m1), allowMerge: false);
        history.Execute(new AddTimelineMarkerCommand(project, m2), allowMerge: false);

        // Kept sorted chronologically
        Assert.Equal(2, project.TimelineMarkers.Count);
        Assert.Equal("m2", project.TimelineMarkers[0].MarkerId);
        Assert.Equal("m1", project.TimelineMarkers[1].MarkerId);

        // Coalesced drag updates merge into a single undo step
        history.Execute(new UpdateTimelineMarkerCommand(project, m1 with { TimeSeconds = 3.2f }));
        history.Execute(new UpdateTimelineMarkerCommand(project, m1 with { TimeSeconds = 3.5f }));
        Assert.Equal(3.5f, project.TryGetTimelineMarker("m1")!.TimeSeconds);

        history.Undo();
        Assert.Equal(3.0f, project.TryGetTimelineMarker("m1")!.TimeSeconds);
        history.Redo();
        Assert.Equal(3.5f, project.TryGetTimelineMarker("m1")!.TimeSeconds);

        // Batch add & single-step undo
        history.Execute(new AddTimelineMarkersBatchCommand(project,
        [
            new TimelineMarker { MarkerId = "b1", TimeSeconds = 0.5f, Label = "Beat 1", Kind = TimelineMarkerKind.Beat },
            new TimelineMarker { MarkerId = "b2", TimeSeconds = 1.0f, Label = "Beat 2", Kind = TimelineMarkerKind.Beat }
        ]), allowMerge: false);
        Assert.Equal(4, project.TimelineMarkers.Count);
        history.Undo();
        Assert.Equal(2, project.TimelineMarkers.Count);

        // Remove & undo
        history.Execute(new RemoveTimelineMarkerCommand(project, "m2"), allowMerge: false);
        Assert.Single(project.TimelineMarkers);
        history.Undo();
        Assert.Equal(2, project.TimelineMarkers.Count);

        // JSON round-trip
        Assert.Empty(project.Validate());
        var reloaded = SceneProject.FromJson(project.ToJson());
        Assert.Equal(2, reloaded.TimelineMarkers.Count);
        Assert.Equal("Intro", reloaded.TimelineMarkers[0].Label);
        Assert.Equal("Start walk", reloaded.TimelineMarkers[0].Notes);
        Assert.Equal(TimelineMarkerKind.Beat, reloaded.TimelineMarkers[1].Kind);
        Assert.Equal(3.5f, reloaded.TimelineMarkers[1].TimeSeconds);

        // Backward compatibility: legacy JSON without timeline_markers deserializes cleanly
        var legacyJson = """
        {
          "schema_version": 1,
          "project_id": "legacy_v1",
          "name": "Legacy Scene",
          "frame_rate": 30
        }
        """;
        var legacy = SceneProject.FromJson(legacyJson);
        Assert.Empty(legacy.TimelineMarkers);
    }
}
