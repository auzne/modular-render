using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Serialization;

namespace ModularRender.Core.Audio;

/// <summary>
/// Deterministic master audio levels evaluated at an explicit timeline timestamp for built-in shader globals
/// (<c>u_audio_rms</c>, <c>u_audio_peak</c>, <c>u_audio_beat</c>).
/// </summary>
public readonly record struct EvaluatedAudioLevels(float Rms, float Peak, float BeatPulse);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AudioReactiveMode
{
    /// <summary>Smooth RMS loudness envelope sampled over a trailing time window.</summary>
    RmsEnvelope = 0,

    /// <summary>Instantaneous peak amplitude sampled over a trailing time window.</summary>
    PeakAmplitude = 1,

    /// <summary>Exponentially decaying pulse triggered at each detected beat/onset timestamp.</summary>
    BeatPulse = 2
}

/// <summary>
/// Declarative audio-reactive modulation binding mapping an audio track's waveform energy or beat onsets
/// to a scalar scene parameter (light intensity, bloom/glow, exposure, camera FOV pulse, or shader uniform).
/// </summary>
public sealed record AudioReactiveBinding
{
    public string BindingId { get; init; } = string.Empty;
    public string AudioTrackId { get; init; } = string.Empty;
    public AudioReactiveMode Mode { get; init; } = AudioReactiveMode.RmsEnvelope;
    public float MinOutput { get; init; } = 0f;
    public float MaxOutput { get; init; } = 1f;
    public float Threshold { get; init; } = 0.05f;
    public float Gain { get; init; } = 1.0f;
    public float WindowSeconds { get; init; } = 0.06f;
    public float BeatDecaySeconds { get; init; } = 0.18f;
    public float CurveExponent { get; init; } = 1.0f;
    public bool Enabled { get; init; } = true;

    public IReadOnlyList<string> Validate(string contextLabel)
    {
        var errors = new List<string>();
        if (!float.IsFinite(MinOutput))
            errors.Add($"{contextLabel} min_output must be finite.");
        if (!float.IsFinite(MaxOutput))
            errors.Add($"{contextLabel} max_output must be finite.");
        if (!float.IsFinite(Threshold) || Threshold < 0f || Threshold > 0.99f)
            errors.Add($"{contextLabel} threshold must be in [0, 0.99].");
        if (!float.IsFinite(Gain) || Gain < 0f || Gain > 20f)
            errors.Add($"{contextLabel} gain must be in [0, 20].");
        if (!float.IsFinite(WindowSeconds) || WindowSeconds < 0.005f || WindowSeconds > 1.0f)
            errors.Add($"{contextLabel} window_seconds must be in [0.005, 1.0].");
        if (!float.IsFinite(BeatDecaySeconds) || BeatDecaySeconds < 0.01f || BeatDecaySeconds > 5.0f)
            errors.Add($"{contextLabel} beat_decay_seconds must be in [0.01, 5.0].");
        if (!float.IsFinite(CurveExponent) || CurveExponent < 0.1f || CurveExponent > 8.0f)
            errors.Add($"{contextLabel} curve_exponent must be in [0.1, 8.0].");
        return errors;
    }

    public string ComputeFingerprint()
    {
        return string.Format(
            CultureInfo.InvariantCulture,
            "{0}|{(int)Mode}|{1}|{2:F4}|{3:F4}|{4:F4}|{5:F3}|{6:F3}|{7:F3}|{8:F3}",
            Enabled ? 1 : 0,
            AudioTrackId ?? string.Empty,
            MinOutput,
            MaxOutput,
            Threshold,
            Gain,
            WindowSeconds,
            BeatDecaySeconds,
            CurveExponent);
    }
}

/// <summary>
/// Pure-C# deterministic explicit-time evaluator for audio-reactive parameter modulation.
/// Guarantees identical output for forward/backward scrubbing, viewport preview, and offline renders.
/// </summary>
public static class AudioReactiveEvaluator
{
    public static float EvaluateNormalized(
        AudioWaveformData? waveform,
        float clipLocalTimeSeconds,
        AudioReactiveBinding binding,
        IReadOnlyList<float>? beatTimesSeconds = null)
    {
        ArgumentNullException.ThrowIfNull(binding);

        if (!binding.Enabled || !float.IsFinite(clipLocalTimeSeconds) || clipLocalTimeSeconds < 0f)
            return 0f;

        var raw = binding.Mode switch
        {
            AudioReactiveMode.BeatPulse => EvaluateBeatPulse(clipLocalTimeSeconds, beatTimesSeconds, binding.BeatDecaySeconds),
            AudioReactiveMode.PeakAmplitude => EvaluateWaveformPeak(waveform, clipLocalTimeSeconds, binding.WindowSeconds),
            _ => EvaluateWaveformRms(waveform, clipLocalTimeSeconds, binding.WindowSeconds)
        };

        var gain = float.IsFinite(binding.Gain) ? Math.Clamp(binding.Gain, 0f, 20f) : 1f;
        var gated = raw * gain;

        var threshold = float.IsFinite(binding.Threshold) ? Math.Clamp(binding.Threshold, 0f, 0.99f) : 0f;
        if (gated <= threshold)
            return 0f;

        var normalized = Math.Clamp((gated - threshold) / MathF.Max(1e-4f, 1f - threshold), 0f, 1f);
        var exponent = float.IsFinite(binding.CurveExponent) ? Math.Clamp(binding.CurveExponent, 0.1f, 8f) : 1f;
        if (MathF.Abs(exponent - 1f) > 1e-4f)
            normalized = MathF.Pow(normalized, exponent);

        return Math.Clamp(normalized, 0f, 1f);
    }

    public static float EvaluateOutput(
        AudioWaveformData? waveform,
        float clipLocalTimeSeconds,
        AudioReactiveBinding binding,
        IReadOnlyList<float>? beatTimesSeconds = null)
    {
        ArgumentNullException.ThrowIfNull(binding);
        var minOut = float.IsFinite(binding.MinOutput) ? binding.MinOutput : 0f;
        var maxOut = float.IsFinite(binding.MaxOutput) ? binding.MaxOutput : 1f;
        var t = EvaluateNormalized(waveform, clipLocalTimeSeconds, binding, beatTimesSeconds);
        return minOut + ((maxOut - minOut) * t);
    }

    private static float EvaluateWaveformRms(AudioWaveformData? waveform, float timeSeconds, float windowSeconds)
    {
        if (waveform is null || waveform.Buckets.Count == 0 || timeSeconds >= waveform.DurationSeconds)
            return 0f;

        var win = float.IsFinite(windowSeconds) ? Math.Clamp(windowSeconds, 0.005f, 1.0f) : 0.06f;
        var bucket = waveform.SampleRange(MathF.Max(0f, timeSeconds - win), timeSeconds);
        return Math.Clamp(bucket.Rms, 0f, 1f);
    }

    private static float EvaluateWaveformPeak(AudioWaveformData? waveform, float timeSeconds, float windowSeconds)
    {
        if (waveform is null || waveform.Buckets.Count == 0 || timeSeconds >= waveform.DurationSeconds)
            return 0f;

        var win = float.IsFinite(windowSeconds) ? Math.Clamp(windowSeconds, 0.005f, 1.0f) : 0.06f;
        var bucket = waveform.SampleRange(MathF.Max(0f, timeSeconds - win), timeSeconds);
        return Math.Clamp(MathF.Max(MathF.Abs(bucket.Min), MathF.Abs(bucket.Max)), 0f, 1f);
    }

    private static float EvaluateBeatPulse(float timeSeconds, IReadOnlyList<float>? beatTimesSeconds, float decaySeconds)
    {
        if (beatTimesSeconds is null || beatTimesSeconds.Count == 0)
            return 0f;

        var decay = float.IsFinite(decaySeconds) ? Math.Clamp(decaySeconds, 0.01f, 5.0f) : 0.18f;
        float bestPulse = 0f;

        for (var i = 0; i < beatTimesSeconds.Count; i++)
        {
            var bt = beatTimesSeconds[i];
            if (!float.IsFinite(bt) || bt > timeSeconds)
                continue;

            var dt = timeSeconds - bt;
            if (dt > decay * 6f)
                continue;

            // Exponential decay e^(-3 * dt / decay) drops to ~5% at dt == decay.
            var pulse = MathF.Exp(-3.0f * dt / decay);
            if (pulse > bestPulse)
                bestPulse = pulse;
        }

        return Math.Clamp(bestPulse, 0f, 1f);
    }
}
