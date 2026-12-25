using System.Linq;
using ModularRender.Core.Audio;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class AudioReactiveTests
{
    private static AudioWaveformData BuildSyntheticWaveform()
    {
        // 2 seconds at 10 buckets/sec: first second quiet (0.02), second second loud (0.80).
        var buckets = Enumerable.Range(0, 20)
            .Select(i => i < 10
                ? new WaveformBucket(-0.02f, 0.02f, 0.02f)
                : new WaveformBucket(-0.85f, 0.85f, 0.80f))
            .ToArray();

        return new AudioWaveformData
        {
            SampleRate = 16000,
            Channels = 1,
            DurationSeconds = 2.0f,
            BucketsPerSecond = 10f,
            Buckets = buckets
        };
    }

    [Fact]
    public void EvaluateOutput_RmsEnvelope_GatesSilenceAndScalesLoudRegion()
    {
        var waveform = BuildSyntheticWaveform();
        var binding = new AudioReactiveBinding
        {
            Mode = AudioReactiveMode.RmsEnvelope,
            MinOutput = 1.0f,
            MaxOutput = 5.0f,
            Threshold = 0.10f,
            Gain = 1.0f,
            WindowSeconds = 0.05f
        };

        // Quiet region is below threshold -> returns MinOutput.
        var quiet = AudioReactiveEvaluator.EvaluateOutput(waveform, 0.5f, binding);
        Assert.Equal(1.0f, quiet, precision: 3);

        // Loud region is well above threshold -> scales cleanly toward MaxOutput.
        var loud = AudioReactiveEvaluator.EvaluateOutput(waveform, 1.5f, binding);
        Assert.InRange(loud, 3.8f, 4.5f);

        // Explicit-time determinism: querying again produces the exact same value.
        Assert.Equal(loud, AudioReactiveEvaluator.EvaluateOutput(waveform, 1.5f, binding));
    }

    [Fact]
    public void EvaluateNormalized_BeatPulse_PeaksOnBeatAndDecaysDeterministically()
    {
        var binding = new AudioReactiveBinding
        {
            Mode = AudioReactiveMode.BeatPulse,
            Threshold = 0f,
            BeatDecaySeconds = 0.20f
        };
        float[] beats = [0.5f, 1.0f, 1.5f];

        Assert.Equal(0f, AudioReactiveEvaluator.EvaluateNormalized(null, 0.25f, binding, beats));
        Assert.Equal(1f, AudioReactiveEvaluator.EvaluateNormalized(null, 1.0f, binding, beats), precision: 3);

        var midDecay = AudioReactiveEvaluator.EvaluateNormalized(null, 1.1f, binding, beats);
        var lateDecay = AudioReactiveEvaluator.EvaluateNormalized(null, 1.3f, binding, beats);
        Assert.True(midDecay > lateDecay && lateDecay > 0f);
    }

    [Fact]
    public void EvaluateOutput_DisabledOrOutOfRange_ReturnsMinOutputSafely()
    {
        var waveform = BuildSyntheticWaveform();
        var disabled = new AudioReactiveBinding
        {
            MinOutput = 2.5f,
            MaxOutput = 10f,
            Enabled = false
        };

        Assert.Equal(2.5f, AudioReactiveEvaluator.EvaluateOutput(waveform, 1.5f, disabled));
        Assert.Equal(2.5f, AudioReactiveEvaluator.EvaluateOutput(waveform, float.NaN, disabled with { Enabled = true }));
        Assert.Equal(2.5f, AudioReactiveEvaluator.EvaluateOutput(waveform, -1f, disabled with { Enabled = true }));
    }

    [Fact]
    public void SceneLightEvaluator_ModulatesEnergyWithAudioReactiveBinding()
    {
        var waveform = BuildSyntheticWaveform();
        var light = new ModularRender.Core.Timeline.SceneLight
        {
            LightId = "l_disco",
            DisplayName = "Audio Key",
            Energy = 2.0f,
            AudioReactive = new AudioReactiveBinding
            {
                Mode = AudioReactiveMode.RmsEnvelope,
                MinOutput = 0f,
                MaxOutput = 4.0f,
                Threshold = 0.10f,
                Enabled = true
            }
        };

        var quietState = ModularRender.Core.Timeline.SceneLightEvaluator.EvaluateAtTime(light, 0.5f, waveform);
        var loudState = ModularRender.Core.Timeline.SceneLightEvaluator.EvaluateAtTime(light, 1.5f, waveform);

        Assert.Equal(2.0f, quietState.Energy, precision: 3);
        Assert.True(loudState.Energy > 4.5f);
    }

    [Fact]
    public void CompiledTimeline_EvaluatesBeatPulseLightFromTimelineMarkers()
    {
        var project = new ModularRender.Core.Timeline.SceneProject("p_beat", "Beat Scene", frameRate: 30);
        project.AddCameraShot(new ModularRender.Core.Timeline.CameraShot
        {
            ShotId = "s1",
            StartTime = 0f,
            DurationSeconds = 3.0f
        });
        project.AddTimelineMarker(new ModularRender.Core.Timeline.TimelineMarker
        {
            MarkerId = "m1",
            TimeSeconds = 1.0f,
            Label = "Beat 1"
        });
        project.AddLight(new ModularRender.Core.Timeline.SceneLight
        {
            LightId = "l_beat",
            DisplayName = "Beat Strobe",
            Energy = 1.5f,
            AudioReactive = new AudioReactiveBinding
            {
                Mode = AudioReactiveMode.BeatPulse,
                MinOutput = 0f,
                MaxOutput = 6.0f,
                Threshold = 0f,
                BeatDecaySeconds = 0.2f,
                Enabled = true
            }
        });

        var compiled = ModularRender.Core.Timeline.TimelineCompiler.Compile(
            project,
            new ModularRender.Core.Packs.AnimationLibrary());

        var beforeBeat = compiled.Evaluate(0.5f).LightsById["l_beat"].Energy;
        var onBeat = compiled.Evaluate(1.0f).LightsById["l_beat"].Energy;
        var afterDecay = compiled.Evaluate(1.1f).LightsById["l_beat"].Energy;

        Assert.Equal(1.5f, beforeBeat, precision: 3);
        Assert.Equal(7.5f, onBeat, precision: 2);
        Assert.True(afterDecay > 1.5f && afterDecay < onBeat);
    }
}
