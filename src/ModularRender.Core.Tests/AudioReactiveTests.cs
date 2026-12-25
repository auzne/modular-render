using System.Collections.Generic;
using System.Linq;
using ModularRender.Core.Audio;
using ModularRender.Core.Packs;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;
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

    [Fact]
    public void CompiledTimeline_ModulatesPostFxBloomAndExposure_FromRmsWaveformAndBeatPulse()
    {
        var waveform = BuildSyntheticWaveform();
        var project = new SceneProject("p_postfx_ar", "PostFX Audio Scene", frameRate: 30);
        project.AddAudioTrack(new AudioTrack
        {
            TrackId = "aud_music",
            Name = "Music",
            Clips =
            [
                new AudioTrackClip
                {
                    ClipId = "clip_1",
                    Label = "Synth",
                    AssetPath = "synthetic://music.wav",
                    StartTime = 0f,
                    DurationSeconds = 2.0f
                }
            ]
        });
        project.AddTimelineMarker(new TimelineMarker
        {
            MarkerId = "beat_1",
            TimeSeconds = 1.0f,
            Label = "Drop"
        });
        project.SetEnvironmentTrack(project.EnvironmentTrack with
        {
            PostFx = new EnvironmentPostFxSettings
            {
                ExposureOverride = 1.0f,
                BloomIntensityOverride = 0.2f,
                BloomAudioReactive = new AudioReactiveBinding
                {
                    AudioTrackId = "aud_music",
                    Mode = AudioReactiveMode.RmsEnvelope,
                    MinOutput = 0f,
                    MaxOutput = 1.5f,
                    Threshold = 0.10f,
                    WindowSeconds = 0.05f,
                    Enabled = true
                },
                ExposureAudioReactive = new AudioReactiveBinding
                {
                    Mode = AudioReactiveMode.BeatPulse,
                    MinOutput = 0f,
                    MaxOutput = 0.8f,
                    Threshold = 0f,
                    BeatDecaySeconds = 0.20f,
                    Enabled = true
                }
            }
        });

        var compiled = TimelineCompiler.Compile(project, new AnimationLibrary()) with
        {
            AudioWaveformProvider = path => path == "synthetic://music.wav" ? waveform : null
        };

        var quietBeforeBeat = compiled.Evaluate(0.5f).Environment;
        var onBeat = compiled.Evaluate(1.0f).Environment;
        var loudAfterBeat = compiled.Evaluate(1.5f).Environment;

        // Quiet region before beat -> baseline values preserved.
        Assert.Equal(0.2f, quietBeforeBeat.GlowIntensity, precision: 3);
        Assert.Equal(1.0f, quietBeforeBeat.Exposure, precision: 3);

        // Exact beat hit -> Exposure spikes by +0.8 to 1.8.
        Assert.Equal(1.8f, onBeat.Exposure, precision: 2);

        // Loud audio region -> Bloom scales well above baseline, and Exposure decays back toward baseline.
        Assert.True(loudAfterBeat.GlowIntensity > 1.2f && loudAfterBeat.GlowIntensity <= 1.7f);
        Assert.True(loudAfterBeat.Exposure >= 1.0f && loudAfterBeat.Exposure < onBeat.Exposure);

        // Explicit-time determinism: backward scrubbing returns identical values.
        Assert.Equal(loudAfterBeat.GlowIntensity, compiled.Evaluate(1.5f).Environment.GlowIntensity);
        Assert.Equal(onBeat.Exposure, compiled.Evaluate(1.0f).Environment.Exposure);
    }

    [Fact]
    public void CompiledTimeline_ModulatesCameraFovPulse_ShotOverridesTrackFallback()
    {
        var project = new SceneProject("p_fov_ar", "FOV Pulse Scene", frameRate: 30);
        project.AddTimelineMarker(new TimelineMarker { MarkerId = "m1", TimeSeconds = 1.0f, Label = "Kick 1" });
        project.AddTimelineMarker(new TimelineMarker { MarkerId = "m2", TimeSeconds = 3.0f, Label = "Kick 2" });

        // Shot 1 has its own negative FOV punch (-8 deg); Shot 2 falls back to track-wide +6 deg pulse.
        project.AddCameraShot(new CameraShot
        {
            ShotId = "shot_1",
            StartTime = 0f,
            DurationSeconds = 2.0f,
            FovDegreesOverride = 50f,
            FovAudioReactive = new AudioReactiveBinding
            {
                Mode = AudioReactiveMode.BeatPulse,
                MinOutput = 0f,
                MaxOutput = -8.0f,
                Threshold = 0f,
                BeatDecaySeconds = 0.2f,
                Enabled = true
            }
        });
        project.AddCameraShot(new CameraShot
        {
            ShotId = "shot_2",
            StartTime = 2.0f,
            DurationSeconds = 2.0f,
            FovDegreesOverride = 48f
        });

        var snap = project.ToSnapshot();
        var projectWithTrackFallback = SceneProject.FromSnapshot(snap with
        {
            CameraTrack = snap.CameraTrack with
            {
                FovAudioReactive = new AudioReactiveBinding
                {
                    Mode = AudioReactiveMode.BeatPulse,
                    MinOutput = 0f,
                    MaxOutput = 6.0f,
                    Threshold = 0f,
                    BeatDecaySeconds = 0.2f,
                    Enabled = true
                }
            }
        });

        var compiled = TimelineCompiler.Compile(projectWithTrackFallback, new AnimationLibrary());

        Assert.Equal(50f, compiled.Evaluate(0.5f).Camera.FovDegrees, precision: 2);
        Assert.Equal(42f, compiled.Evaluate(1.0f).Camera.FovDegrees, precision: 2);
        var shot1Decaying = compiled.Evaluate(1.1f).Camera.FovDegrees;
        Assert.True(shot1Decaying > 42f && shot1Decaying < 50f);

        // Shot 2 inherits CameraTrack.FovAudioReactive (+6 deg on beat at t = 3.0s).
        Assert.Equal(48f, compiled.Evaluate(2.5f).Camera.FovDegrees, precision: 2);
        Assert.Equal(54f, compiled.Evaluate(3.0f).Camera.FovDegrees, precision: 2);
    }

    [Fact]
    public void CompiledTimeline_ModulatesCustomShaderUniforms_RespectsTrackFilterAndEvaluatesAudioLevels()
    {
        var loudWaveform = BuildSyntheticWaveform();
        var silentWaveform = new AudioWaveformData
        {
            SampleRate = 16000,
            Channels = 1,
            DurationSeconds = 2.0f,
            BucketsPerSecond = 10f,
            Buckets = Enumerable.Repeat(new WaveformBucket(0f, 0f, 0f), 20).ToArray()
        };

        var project = new SceneProject("p_shader_ar", "Shader Audio Scene", frameRate: 30);
        project.AddAudioTrack(new AudioTrack
        {
            TrackId = "aud_drums",
            Name = "Drums",
            Clips =
            [
                new AudioTrackClip
                {
                    ClipId = "c_drums",
                    Label = "Drums",
                    AssetPath = "synthetic://drums.wav",
                    StartTime = 0f,
                    DurationSeconds = 2.0f
                }
            ]
        });
        project.AddAudioTrack(new AudioTrack
        {
            TrackId = "aud_vocals",
            Name = "Vocals",
            Clips =
            [
                new AudioTrackClip
                {
                    ClipId = "c_vocals",
                    Label = "Vocals",
                    AssetPath = "synthetic://vocals.wav",
                    StartTime = 0f,
                    DurationSeconds = 2.0f
                }
            ]
        });
        project.AddTimelineMarker(new TimelineMarker { MarkerId = "b1", TimeSeconds = 1.5f, Label = "Beat" });

        project.AddCustomShader(new CustomShaderAttachment
        {
            ShaderId = "sh_post",
            DisplayName = "Reactive Post",
            TargetKind = CustomShaderTargetKind.Environment,
            TargetId = "environment",
            PassMode = CustomShaderPassMode.PostProcessScreen,
            Enabled = true,
            InlineShaderCode = BuiltInCustomShaderTemplates.FindById("post_chromatic_grain")!.ShaderCode,
            AudioReactiveUniforms = new Dictionary<string, AudioReactiveBinding>
            {
                ["aberration_amount"] = new AudioReactiveBinding
                {
                    AudioTrackId = "aud_drums",
                    Mode = AudioReactiveMode.RmsEnvelope,
                    MinOutput = 0f,
                    MaxOutput = 0.02f,
                    Threshold = 0.10f,
                    WindowSeconds = 0.05f,
                    Enabled = true
                },
                ["grain_intensity"] = new AudioReactiveBinding
                {
                    AudioTrackId = "aud_vocals",
                    Mode = AudioReactiveMode.RmsEnvelope,
                    MinOutput = 0f,
                    MaxOutput = 0.15f,
                    Threshold = 0.10f,
                    WindowSeconds = 0.05f,
                    Enabled = true
                }
            }
        });

        var compiled = TimelineCompiler.Compile(project, new AnimationLibrary()) with
        {
            AudioWaveformProvider = path => path switch
            {
                "synthetic://drums.wav" => loudWaveform,
                "synthetic://vocals.wav" => silentWaveform,
                _ => null
            }
        };

        var sample = compiled.Evaluate(1.5f);
        Assert.True(sample.ShaderUniformAudioDeltas.TryGetValue("sh_post", out var shDeltas));
        Assert.True(shDeltas!["aberration_amount"] > 0.012f);
        Assert.Equal(0f, shDeltas["grain_intensity"], precision: 4);

        // Built-in master audio levels populate for u_audio_rms, u_audio_peak, u_audio_beat.
        Assert.True(sample.AudioLevels.Rms > 0.7f);
        Assert.True(sample.AudioLevels.Peak > 0.8f);
        Assert.Equal(1.0f, sample.AudioLevels.BeatPulse, precision: 2);

        Assert.True(GdShaderUniformParser.TryGetAutoAudioChannel("u_audio_rms", out var mRms) && mRms == AudioReactiveMode.RmsEnvelope);
        Assert.True(GdShaderUniformParser.TryGetAutoAudioChannel("u_audio_peak", out var mPeak) && mPeak == AudioReactiveMode.PeakAmplitude);
        Assert.True(GdShaderUniformParser.TryGetAutoAudioChannel("u_audio_beat", out var mBeat) && mBeat == AudioReactiveMode.BeatPulse);
        Assert.False(GdShaderUniformParser.TryGetAutoAudioChannel("u_time", out _));
    }

    [Fact]
    public void ShaderUniformAudioModulator_ModulatesFloatIntColorVecAndBool()
    {
        var f = ShaderUniformAudioModulator.Apply(ShaderUniformType.Float, ShaderUniformValue.FromFloat(1.2f), 0.8f);
        Assert.Equal(2.0f, f.FloatValue!.Value, precision: 3);

        var i = ShaderUniformAudioModulator.Apply(ShaderUniformType.Int, ShaderUniformValue.FromInt(4), 2.6f);
        Assert.Equal(7, i.IntValue);

        var col = ShaderUniformAudioModulator.Apply(ShaderUniformType.Color, ShaderUniformValue.FromColor(0.5f, 0.25f, 0.1f, 0.8f), 1.0f);
        Assert.Equal(1.0f, col.VecValues![0], precision: 3);
        Assert.Equal(0.5f, col.VecValues[1], precision: 3);
        Assert.Equal(0.2f, col.VecValues[2], precision: 3);
        Assert.Equal(0.8f, col.VecValues[3], precision: 3);

        var v3 = ShaderUniformAudioModulator.Apply(ShaderUniformType.Vec3, ShaderUniformValue.FromVec3(1f, 2f, 3f), 0.5f);
        Assert.Equal([1.5f, 2.5f, 3.5f], v3.VecValues!);

        var b = ShaderUniformAudioModulator.Apply(ShaderUniformType.Bool, ShaderUniformValue.FromBool(false), 0.9f);
        Assert.True(b.BoolValue);

        var nanSafe = ShaderUniformAudioModulator.Apply(ShaderUniformType.Float, ShaderUniformValue.FromFloat(1.5f), float.NaN);
        Assert.Equal(1.5f, nanSafe.FloatValue!.Value, precision: 3);
    }

    [Fact]
    public void SceneProject_JsonRoundTrip_PreservesPostFxCameraAndShaderAudioReactiveBindings()
    {
        var project = new SceneProject("p_rt_ar", "RoundTrip AudioReactive", frameRate: 24);
        project.SetEnvironmentTrack(project.EnvironmentTrack with
        {
            PostFx = new EnvironmentPostFxSettings
            {
                BloomAudioReactive = new AudioReactiveBinding
                {
                    AudioTrackId = "t1",
                    Mode = AudioReactiveMode.PeakAmplitude,
                    MaxOutput = 1.25f,
                    Threshold = 0.12f,
                    Enabled = true
                },
                ExposureAudioReactive = new AudioReactiveBinding
                {
                    Mode = AudioReactiveMode.BeatPulse,
                    MaxOutput = 0.5f,
                    Threshold = 0.02f,
                    Enabled = true
                }
            }
        });
        project.AddCameraShot(new CameraShot
        {
            ShotId = "s1",
            StartTime = 0f,
            DurationSeconds = 4f,
            FovAudioReactive = new AudioReactiveBinding
            {
                Mode = AudioReactiveMode.BeatPulse,
                MaxOutput = -7.5f,
                Threshold = 0.05f,
                Enabled = true
            }
        });
        project.AddCustomShader(new CustomShaderAttachment
        {
            ShaderId = "sh1",
            DisplayName = "Rim",
            TargetKind = CustomShaderTargetKind.Environment,
            TargetId = "environment",
            PassMode = CustomShaderPassMode.PostProcessScreen,
            InlineShaderCode = BuiltInCustomShaderTemplates.FindById("post_vignette_grade")!.ShaderCode,
            AudioReactiveUniforms = new Dictionary<string, AudioReactiveBinding>
            {
                ["vignette_strength"] = new AudioReactiveBinding
                {
                    AudioTrackId = "t1",
                    Mode = AudioReactiveMode.RmsEnvelope,
                    MaxOutput = 0.35f,
                    Threshold = 0.08f,
                    Enabled = true
                }
            }
        });

        var json = project.ToJson();
        var reloaded = SceneProject.FromJson(json);

        Assert.Empty(reloaded.Validate());
        Assert.Equal(1.25f, reloaded.EnvironmentTrack.PostFx.BloomAudioReactive!.MaxOutput, precision: 3);
        Assert.Equal("t1", reloaded.EnvironmentTrack.PostFx.BloomAudioReactive.AudioTrackId);
        Assert.Equal(AudioReactiveMode.BeatPulse, reloaded.EnvironmentTrack.PostFx.ExposureAudioReactive!.Mode);
        Assert.Equal(-7.5f, reloaded.CameraTrack.Shots[0].FovAudioReactive!.MaxOutput, precision: 3);
        Assert.Equal(0.35f, reloaded.CustomShaders[0].AudioReactiveUniforms["vignette_strength"].MaxOutput, precision: 3);
    }

    [Fact]
    public void SceneProject_Validate_RejectsInvalidAudioReactiveBindings()
    {
        var project = new SceneProject("p_bad_ar", "Invalid AudioReactive", frameRate: 30);
        project.SetEnvironmentTrack(project.EnvironmentTrack with
        {
            PostFx = new EnvironmentPostFxSettings
            {
                BloomAudioReactive = new AudioReactiveBinding { Threshold = 1.5f, Gain = -1f }
            }
        });

        var errors = project.Validate();
        Assert.Contains(errors, e => e.Contains("bloom_audio_reactive threshold"));
        Assert.Contains(errors, e => e.Contains("bloom_audio_reactive gain"));
    }
}
