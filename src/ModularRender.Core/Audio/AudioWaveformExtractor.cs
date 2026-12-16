using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using ModularRender.Core.Export;
using ModularRender.Core.Packs;

namespace ModularRender.Core.Audio;

/// <summary>
/// Single fixed-time peak/RMS summary bucket used for fast, alias-free timeline waveform rendering
/// and deterministic beat/onset detection.
/// </summary>
public readonly record struct WaveformBucket(
    float Min,
    float Max,
    float Rms);

/// <summary>
/// Precomputed fixed-resolution PCM waveform peaks for an audio file.
/// </summary>
public sealed record AudioWaveformData
{
    public int SampleRate { get; init; }
    public int Channels { get; init; }
    public float DurationSeconds { get; init; }
    public float BucketsPerSecond { get; init; } = AudioWaveformExtractor.DefaultBucketsPerSecond;
    public IReadOnlyList<WaveformBucket> Buckets { get; init; } = [];

    /// <summary>
    /// Aggregates min, max, and RMS amplitude across all buckets overlapping
    /// <c>[startSeconds, endSeconds]</c>. Safe for any zoom level or out-of-range query.
    /// </summary>
    public WaveformBucket SampleRange(float startSeconds, float endSeconds)
    {
        if (Buckets.Count == 0 || BucketsPerSecond <= 0f || !float.IsFinite(startSeconds) || !float.IsFinite(endSeconds))
            return default;

        if (endSeconds < startSeconds)
            (startSeconds, endSeconds) = (endSeconds, startSeconds);

        if (endSeconds <= 0f || startSeconds >= DurationSeconds)
            return default;

        var clampedStart = MathF.Max(0f, startSeconds);
        var clampedEnd = MathF.Min(DurationSeconds, endSeconds);
        var i0 = Math.Clamp((int)MathF.Floor(clampedStart * BucketsPerSecond), 0, Buckets.Count - 1);
        var i1 = Math.Clamp((int)MathF.Floor(clampedEnd * BucketsPerSecond), i0, Buckets.Count - 1);

        var min = float.PositiveInfinity;
        var max = float.NegativeInfinity;
        double rmsSumSq = 0.0;
        var count = (i1 - i0) + 1;

        for (var i = i0; i <= i1; i++)
        {
            var b = Buckets[i];
            if (b.Min < min) min = b.Min;
            if (b.Max > max) max = b.Max;
            rmsSumSq += b.Rms * b.Rms;
        }

        if (!float.IsFinite(min)) min = 0f;
        if (!float.IsFinite(max)) max = 0f;
        var rms = MathF.Sqrt((float)(rmsSumSq / Math.Max(1, count)));
        return new WaveformBucket(min, max, rms);
    }
}

/// <summary>
/// Pure-C# PCM waveform bucket extractor and deterministic energy-flux beat/onset detector.
/// Decodes WAV files natively (8/16/24-bit PCM and 32-bit float) and optionally decodes compressed
/// formats (OGG/MP3/FLAC) via FFmpeg when available.
/// </summary>
public static class AudioWaveformExtractor
{
    public const float DefaultBucketsPerSecond = 200f;
    private const int FfmpegDecodeSampleRate = 16000;

    public static bool TryExtractFromWavFile(
        string filePath,
        out AudioWaveformData? waveform,
        out string? error,
        float bucketsPerSecond = DefaultBucketsPerSecond)
    {
        waveform = null;
        error = null;

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            error = $"Audio file does not exist: '{filePath}'.";
            return false;
        }

        try
        {
            var bytes = File.ReadAllBytes(filePath);
            waveform = ExtractFromWavBytes(bytes, bucketsPerSecond);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException)
        {
            error = $"Failed to extract WAV waveform from '{filePath}': {ex.Message}";
            return false;
        }
    }

    public static AudioWaveformData ExtractFromWavBytes(
        ReadOnlySpan<byte> wavBytes,
        float bucketsPerSecond = DefaultBucketsPerSecond)
    {
        var mono = WavLipSyncAnalyzer.DecodeWavToMonoSamples(wavBytes, out var sampleRate, out var channels);
        return BuildFromMonoSamples(mono, sampleRate, channels, bucketsPerSecond);
    }

    public static AudioWaveformData BuildFromMonoSamples(
        ReadOnlySpan<float> monoSamples,
        int sampleRate,
        int channels = 1,
        float bucketsPerSecond = DefaultBucketsPerSecond)
    {
        if (sampleRate <= 0)
            throw new ArgumentOutOfRangeException(nameof(sampleRate), "sampleRate must be > 0.");
        if (!float.IsFinite(bucketsPerSecond) || bucketsPerSecond <= 0f)
            throw new ArgumentOutOfRangeException(nameof(bucketsPerSecond), "bucketsPerSecond must be > 0.");

        if (monoSamples.Length == 0)
        {
            return new AudioWaveformData
            {
                SampleRate = sampleRate,
                Channels = Math.Max(1, channels),
                DurationSeconds = 0f,
                BucketsPerSecond = bucketsPerSecond,
                Buckets = []
            };
        }

        var duration = monoSamples.Length / (float)sampleRate;
        var samplesPerBucket = MathF.Max(1f, sampleRate / bucketsPerSecond);
        var bucketCount = Math.Max(1, (int)MathF.Ceiling(monoSamples.Length / samplesPerBucket));
        var buckets = new WaveformBucket[bucketCount];

        for (var b = 0; b < bucketCount; b++)
        {
            var s0 = (int)MathF.Floor(b * samplesPerBucket);
            var s1 = Math.Min(monoSamples.Length, (int)MathF.Ceiling((b + 1) * samplesPerBucket));
            if (s0 >= monoSamples.Length)
                s0 = monoSamples.Length - 1;
            if (s1 <= s0)
                s1 = Math.Min(monoSamples.Length, s0 + 1);

            var min = 0f;
            var max = 0f;
            double sumSq = 0.0;
            var count = Math.Max(1, s1 - s0);

            for (var s = s0; s < s1; s++)
            {
                var v = monoSamples[s];
                if (v < min) min = v;
                if (v > max) max = v;
                sumSq += v * v;
            }

            var rms = MathF.Sqrt((float)(sumSq / count));
            buckets[b] = new WaveformBucket(
                Math.Clamp(min, -1f, 0f),
                Math.Clamp(max, 0f, 1f),
                Math.Clamp(rms, 0f, 1f));
        }

        return new AudioWaveformData
        {
            SampleRate = sampleRate,
            Channels = Math.Max(1, channels),
            DurationSeconds = duration,
            BucketsPerSecond = bucketsPerSecond,
            Buckets = buckets
        };
    }

    /// <summary>
    /// Decodes a non-WAV audio file (e.g., OGG, MP3, FLAC) to mono float32 PCM via FFmpeg CLI.
    /// Intended for background thread execution.
    /// </summary>
    public static bool TryExtractWithFfmpeg(
        string filePath,
        string? configuredFfmpegPath,
        out AudioWaveformData? waveform,
        out string? error,
        float bucketsPerSecond = DefaultBucketsPerSecond)
    {
        waveform = null;
        error = null;

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            error = $"Audio file does not exist: '{filePath}'.";
            return false;
        }

        var ffmpeg = FfmpegCliVideoEncoder.DiscoverFfmpegPath(configuredFfmpegPath);
        if (string.IsNullOrWhiteSpace(ffmpeg))
        {
            error = "FFmpeg executable not found for non-WAV waveform decoding.";
            return false;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffmpeg,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-v");
            psi.ArgumentList.Add("error");
            psi.ArgumentList.Add("-i");
            psi.ArgumentList.Add(filePath);
            psi.ArgumentList.Add("-vn");
            psi.ArgumentList.Add("-ac");
            psi.ArgumentList.Add("1");
            psi.ArgumentList.Add("-ar");
            psi.ArgumentList.Add(FfmpegDecodeSampleRate.ToString());
            psi.ArgumentList.Add("-f");
            psi.ArgumentList.Add("f32le");
            psi.ArgumentList.Add("pipe:1");

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                error = "Failed to start FFmpeg process.";
                return false;
            }

            using var ms = new MemoryStream();
            proc.StandardOutput.BaseStream.CopyTo(ms);
            proc.WaitForExit(15000);
            if (!proc.HasExited)
            {
                try { proc.Kill(entireProcessTree: true); } catch { /* ignore */ }
                error = "FFmpeg waveform decode timed out.";
                return false;
            }

            if (proc.ExitCode != 0)
            {
                error = $"FFmpeg exited with code {proc.ExitCode}.";
                return false;
            }

            var rawBytes = ms.ToArray();
            var sampleCount = rawBytes.Length / 4;
            if (sampleCount <= 0)
            {
                error = "FFmpeg produced no PCM samples.";
                return false;
            }

            var samples = new float[sampleCount];
            var span = rawBytes.AsSpan();
            for (var i = 0; i < sampleCount; i++)
            {
                var s = BinaryPrimitives.ReadSingleLittleEndian(span.Slice(i * 4, 4));
                samples[i] = float.IsFinite(s) ? Math.Clamp(s, -1f, 1f) : 0f;
            }

            waveform = BuildFromMonoSamples(samples, FfmpegDecodeSampleRate, channels: 1, bucketsPerSecond);
            return true;
        }
        catch (Exception ex)
        {
            error = $"FFmpeg waveform decode failed: {ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// Deterministically detects prominent rhythmic beat / transient onset timestamps (in source
    /// audio seconds) from a precomputed <see cref="AudioWaveformData"/> using adaptive positive
    /// energy-flux peak picking.
    /// </summary>
    public static IReadOnlyList<float> DetectBeatTimestamps(
        AudioWaveformData waveform,
        float sensitivity = 0.5f,
        float minSpacingSeconds = 0.25f,
        int maxBeats = 200)
    {
        ArgumentNullException.ThrowIfNull(waveform);
        if (waveform.Buckets.Count < 4 || waveform.BucketsPerSecond <= 0f)
            return [];

        var sens = Math.Clamp(float.IsFinite(sensitivity) ? sensitivity : 0.5f, 0f, 1f);
        var minSpace = Math.Clamp(float.IsFinite(minSpacingSeconds) ? minSpacingSeconds : 0.25f, 0.08f, 4f);
        var cap = Math.Clamp(maxBeats, 1, 500);

        // Downsample buckets into ~25ms energy frames (40 Hz) for smooth transient detection.
        var hopBuckets = Math.Max(1, (int)MathF.Round(waveform.BucketsPerSecond * 0.025f));
        var frameCount = waveform.Buckets.Count / hopBuckets;
        if (frameCount < 3)
            return [];

        var hopSeconds = hopBuckets / waveform.BucketsPerSecond;
        var energies = new float[frameCount];
        var maxEnergy = 0f;

        for (var f = 0; f < frameCount; f++)
        {
            var start = f * hopBuckets;
            var end = Math.Min(waveform.Buckets.Count, start + hopBuckets);
            var sum = 0f;
            for (var b = start; b < end; b++)
                sum += waveform.Buckets[b].Rms;
            var avg = sum / Math.Max(1, end - start);
            energies[f] = avg;
            if (avg > maxEnergy)
                maxEnergy = avg;
        }

        if (maxEnergy < 0.015f)
            return [];

        // Positive energy flux (onset strength function)
        var flux = new float[frameCount];
        for (var f = 1; f < frameCount; f++)
        {
            var diff = energies[f] - energies[f - 1];
            flux[f] = diff > 0f ? diff : 0f;
        }

        // Adaptive local threshold over a ~0.5s sliding window
        var halfWindow = Math.Max(2, (int)MathF.Round(0.25f / hopSeconds));
        var multiplier = 2.4f - (sens * 1.15f); // sens=0 -> 2.4 (strict), sens=0.5 -> 1.825, sens=1 -> 1.25 (sensitive)
        var minAbsoluteFlux = maxEnergy * (0.14f - (sens * 0.08f));

        var beats = new List<float>();
        var lastBeatTime = -minSpace;

        for (var f = 1; f < frameCount - 1; f++)
        {
            var cur = flux[f];
            if (cur < minAbsoluteFlux)
                continue;

            // Strict local peak check
            if (cur < flux[f - 1] || cur <= flux[f + 1])
                continue;

            var wStart = Math.Max(0, f - halfWindow);
            var wEnd = Math.Min(frameCount - 1, f + halfWindow);
            var mean = 0f;
            for (var k = wStart; k <= wEnd; k++)
                mean += flux[k];
            mean /= Math.Max(1, (wEnd - wStart) + 1);

            if (cur < mean * multiplier)
                continue;

            var t = MathF.Round(f * hopSeconds, 2);
            if (t - lastBeatTime < minSpace)
                continue;

            beats.Add(t);
            lastBeatTime = t;
            if (beats.Count >= cap)
                break;
        }

        return beats;
    }
}

/// <summary>
/// Caching, pack-aware waveform provider for the Timeline Sequencer. Decodes WAV files immediately
/// in pure C# and optionally decodes OGG/MP3/FLAC files asynchronously via FFmpeg on a worker thread.
/// </summary>
public sealed class AudioWaveformProvider
{
    private sealed record CacheEntry(DateTime LastWriteUtc, AudioWaveformData? Waveform);

    private readonly IPackAssetResolver? _packAssetResolver;
    private readonly string? _defaultPackId;
    private readonly Func<string?>? _getFfmpegPath;
    private readonly ConcurrentDictionary<string, CacheEntry> _cache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _inFlight = new(StringComparer.Ordinal);

    public AudioWaveformProvider(
        IPackAssetResolver? packAssetResolver = null,
        string? defaultPackId = "builtin_starter",
        Func<string?>? getFfmpegPath = null)
    {
        _packAssetResolver = packAssetResolver;
        _defaultPackId = defaultPackId;
        _getFfmpegPath = getFfmpegPath;
    }

    /// <summary>
    /// Raised from a background worker thread once a non-WAV file finishes async FFmpeg decoding.
    /// </summary>
    public event Action<string>? WaveformReady;

    public void ClearCache()
    {
        _cache.Clear();
    }

    public bool TryGetWaveform(string? assetPath, out AudioWaveformData? waveform)
    {
        waveform = null;
        if (string.IsNullOrWhiteSpace(assetPath))
            return false;

        var resolved = ResolvePath(assetPath);
        if (resolved is null)
            return false;

        DateTime lastWriteUtc;
        try
        {
            lastWriteUtc = File.GetLastWriteTimeUtc(resolved);
        }
        catch (Exception)
        {
            return false;
        }

        if (_cache.TryGetValue(resolved, out var cached) && cached.LastWriteUtc == lastWriteUtc)
        {
            waveform = cached.Waveform;
            return waveform is not null;
        }

        // Pure-C# WAV files decode synchronously in a couple milliseconds with zero external tools.
        if (resolved.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
        {
            AudioWaveformExtractor.TryExtractFromWavFile(resolved, out waveform, out _);
            _cache[resolved] = new CacheEntry(lastWriteUtc, waveform);
            return waveform is not null;
        }

        // Compressed audio (OGG/MP3/FLAC/M4A): trigger one background FFmpeg decode if available.
        if (_inFlight.TryAdd(resolved, 0))
        {
            var ffmpegPath = _getFfmpegPath?.Invoke();
            var capturedPath = resolved;
            var capturedStamp = lastWriteUtc;
            _ = Task.Run(() =>
            {
                try
                {
                    AudioWaveformExtractor.TryExtractWithFfmpeg(capturedPath, ffmpegPath, out var decoded, out _);
                    _cache[capturedPath] = new CacheEntry(capturedStamp, decoded);
                    if (decoded is not null)
                        WaveformReady?.Invoke(capturedPath);
                }
                catch (Exception)
                {
                    _cache[capturedPath] = new CacheEntry(capturedStamp, null);
                }
                finally
                {
                    _inFlight.TryRemove(capturedPath, out _);
                }
            });
        }

        return false;
    }

    private string? ResolvePath(string rawPath)
    {
        if (File.Exists(rawPath))
            return Path.GetFullPath(rawPath);

        if (_packAssetResolver is not null)
        {
            if (!string.IsNullOrWhiteSpace(_defaultPackId) &&
                _packAssetResolver.TryResolveFilePath(_defaultPackId, rawPath, out var fromDefault) &&
                File.Exists(fromDefault))
            {
                return Path.GetFullPath(fromDefault);
            }

            if (_packAssetResolver.TryResolveFilePath(null, rawPath, out var fromAny) &&
                File.Exists(fromAny))
            {
                return Path.GetFullPath(fromAny);
            }
        }

        return null;
    }
}
