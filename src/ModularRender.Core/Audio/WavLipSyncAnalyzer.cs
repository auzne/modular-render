using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ModularRender.Core.Audio;

/// <summary>
/// Single fixed-hop acoustic feature frame extracted from a WAV audio buffer.
/// </summary>
public readonly record struct AudioEnvelopeFrame(
    float TimeSeconds,
    float Rms,
    float ZeroCrossingRate);

/// <summary>
/// Deterministic fixed-hop amplitude and zero-crossing-rate envelope for lightweight audio-driven lip-sync.
/// </summary>
public sealed record AudioLipSyncEnvelope
{
    public float FrameHopSeconds { get; init; } = 0.02f;
    public float DurationSeconds { get; init; }
    public IReadOnlyList<AudioEnvelopeFrame> Frames { get; init; } = [];

    /// <summary>
    /// Deterministically evaluates a smooth <see cref="LipSyncPoseSample"/> at <paramref name="sourceTimeSeconds"/>.
    /// </summary>
    public LipSyncPoseSample Evaluate(float sourceTimeSeconds, float gain = 1f)
    {
        if (Frames.Count == 0 || FrameHopSeconds <= 0f || !float.IsFinite(sourceTimeSeconds) || sourceTimeSeconds < 0f)
            return LipSyncPoseSample.Silent;

        if (sourceTimeSeconds > DurationSeconds + FrameHopSeconds)
            return LipSyncPoseSample.Silent;

        var exactIndex = sourceTimeSeconds / FrameHopSeconds;
        var idx0 = Math.Clamp((int)MathF.Floor(exactIndex), 0, Frames.Count - 1);
        var idx1 = Math.Clamp(idx0 + 1, 0, Frames.Count - 1);
        var frac = Math.Clamp(exactIndex - idx0, 0f, 1f);

        var f0 = Frames[idx0];
        var f1 = Frames[idx1];
        var rms = f0.Rms + ((f1.Rms - f0.Rms) * frac);
        var zcr = f0.ZeroCrossingRate + ((f1.ZeroCrossingRate - f0.ZeroCrossingRate) * frac);

        var g = Math.Clamp(float.IsFinite(gain) ? gain : 1f, 0f, 2f);
        var scaledRms = Math.Clamp(rms * g, 0f, 1f);

        // Noise gate for silence.
        if (scaledRms < 0.045f)
            return LipSyncPoseSample.Silent;

        var normalizedEnergy = Math.Clamp((scaledRms - 0.045f) / 0.72f, 0f, 1f);

        // Lightweight heuristic viseme classification from RMS energy + zero-crossing rate (spectral brightness):
        // - Low ZCR + high RMS -> open vowels (D / E / F)
        // - Medium ZCR -> mid vowels (C / H)
        // - High ZCR -> consonants / fricatives / EE (B / G)
        LipSyncViseme viseme;
        float mouthOpen;
        float mouthWide;
        float mouthRound;
        float lipPress;

        if (normalizedEnergy < 0.16f)
        {
            viseme = LipSyncViseme.A;
            mouthOpen = normalizedEnergy * 0.6f;
            mouthWide = 0.08f * normalizedEnergy;
            mouthRound = 0.04f * normalizedEnergy;
            lipPress = Math.Clamp(0.45f * (1f - normalizedEnergy), 0f, 1f);
        }
        else if (zcr >= 0.24f)
        {
            viseme = normalizedEnergy > 0.45f ? LipSyncViseme.B : LipSyncViseme.G;
            mouthOpen = Math.Clamp(0.18f + (normalizedEnergy * 0.34f), 0f, 1f);
            mouthWide = Math.Clamp(0.35f + (normalizedEnergy * 0.48f), 0f, 1f);
            mouthRound = 0.05f;
            lipPress = viseme == LipSyncViseme.G ? 0.35f : 0.10f;
        }
        else if (zcr <= 0.09f)
        {
            viseme = normalizedEnergy > 0.65f ? LipSyncViseme.D : LipSyncViseme.F;
            mouthOpen = Math.Clamp(0.32f + (normalizedEnergy * 0.66f), 0f, 1f);
            mouthWide = 0.12f * normalizedEnergy;
            mouthRound = Math.Clamp(0.45f + ((1f - Math.Clamp(zcr / 0.09f, 0f, 1f)) * 0.45f * normalizedEnergy), 0f, 1f);
            lipPress = 0f;
        }
        else if (normalizedEnergy >= 0.68f)
        {
            viseme = LipSyncViseme.D;
            mouthOpen = Math.Clamp(0.55f + (normalizedEnergy * 0.44f), 0f, 1f);
            mouthWide = Math.Clamp(0.28f + (zcr * 1.1f), 0f, 0.75f);
            mouthRound = Math.Clamp(0.22f * normalizedEnergy, 0f, 1f);
            lipPress = 0f;
        }
        else
        {
            viseme = zcr > 0.16f ? LipSyncViseme.C : LipSyncViseme.E;
            mouthOpen = Math.Clamp(0.28f + (normalizedEnergy * 0.52f), 0f, 1f);
            mouthWide = viseme == LipSyncViseme.C ? Math.Clamp(0.45f * normalizedEnergy, 0f, 1f) : 0.15f * normalizedEnergy;
            mouthRound = viseme == LipSyncViseme.E ? Math.Clamp(0.55f * normalizedEnergy, 0f, 1f) : 0.10f * normalizedEnergy;
            lipPress = 0f;
        }

        return new LipSyncPoseSample(
            ActiveViseme: viseme,
            MouthOpen: mouthOpen,
            MouthWide: mouthWide,
            MouthRound: mouthRound,
            LipPress: lipPress,
            Energy: normalizedEnergy);
    }
}

/// <summary>
/// Pure-C# RIFF/WAVE PCM reader and deterministic fixed-hop amplitude/viseme envelope analyzer.
/// Supports 8-bit unsigned PCM, 16-bit signed PCM, 24-bit signed PCM, and 32-bit IEEE float PCM.
/// </summary>
public static class WavLipSyncAnalyzer
{
    public const float DefaultFrameHopSeconds = 0.02f;

    public static bool TryAnalyzeFile(
        string filePath,
        out AudioLipSyncEnvelope? envelope,
        out string? error,
        float frameHopSeconds = DefaultFrameHopSeconds)
    {
        envelope = null;
        error = null;

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            error = $"Audio file does not exist: '{filePath}'.";
            return false;
        }

        try
        {
            var bytes = File.ReadAllBytes(filePath);
            envelope = AnalyzeBytes(bytes, frameHopSeconds);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException)
        {
            error = $"Failed to analyze WAV file '{filePath}': {ex.Message}";
            return false;
        }
    }

    public static AudioLipSyncEnvelope AnalyzeBytes(ReadOnlySpan<byte> wavBytes, float frameHopSeconds = DefaultFrameHopSeconds)
    {
        var monoSamples = DecodeWavToMonoSamples(wavBytes, out var sampleRate, out _);
        return AnalyzeMonoSamples(monoSamples, sampleRate, frameHopSeconds);
    }

    /// <summary>
    /// Decodes a RIFF/WAVE buffer (8/16/24-bit integer PCM or 32-bit IEEE float PCM) into downmixed
    /// mono floating-point samples in <c>[-1, 1]</c>.
    /// </summary>
    public static float[] DecodeWavToMonoSamples(
        ReadOnlySpan<byte> wavBytes,
        out int sampleRate,
        out int channels)
    {
        if (wavBytes.Length < 44)
            throw new InvalidDataException("WAV buffer is too short to contain a valid RIFF/WAVE header.");

        if (!wavBytes[..4].SequenceEqual("RIFF"u8) || !wavBytes[8..12].SequenceEqual("WAVE"u8))
            throw new InvalidDataException("Input is not a valid RIFF/WAVE file.");

        ushort audioFormat = 0;
        ushort parsedChannels = 0;
        sampleRate = 0;
        ushort bitsPerSample = 0;
        var hasFmt = false;
        ReadOnlySpan<byte> dataChunk = default;
        var hasData = false;

        var offset = 12;
        while (offset + 8 <= wavBytes.Length)
        {
            var chunkId = Encoding.ASCII.GetString(wavBytes.Slice(offset, 4));
            var chunkSize = BinaryPrimitives.ReadInt32LittleEndian(wavBytes.Slice(offset + 4, 4));
            offset += 8;

            if (chunkSize < 0 || offset + chunkSize > wavBytes.Length)
                chunkSize = Math.Max(0, wavBytes.Length - offset);

            var payload = wavBytes.Slice(offset, chunkSize);

            if (string.Equals(chunkId, "fmt ", StringComparison.Ordinal))
            {
                if (payload.Length < 16)
                    throw new InvalidDataException("WAV 'fmt ' chunk is truncated.");

                audioFormat = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(0, 2));
                parsedChannels = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(2, 2));
                sampleRate = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(4, 4));
                bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(14, 2));
                hasFmt = true;
            }
            else if (string.Equals(chunkId, "data", StringComparison.Ordinal))
            {
                dataChunk = payload;
                hasData = true;
            }

            offset += chunkSize + (chunkSize & 1); // RIFF chunks are word-aligned.
        }

        channels = parsedChannels;
        if (!hasFmt || !hasData)
            throw new InvalidDataException("WAV file is missing required 'fmt ' or 'data' chunk.");

        if (parsedChannels < 1 || sampleRate < 1000)
            throw new InvalidDataException($"Unsupported WAV format (channels={parsedChannels}, sampleRate={sampleRate}).");

        if (audioFormat != 1 && audioFormat != 3)
            throw new InvalidDataException($"Unsupported WAV audio format tag {audioFormat} (expected 1=PCM or 3=IEEE Float).");

        var bytesPerSample = bitsPerSample / 8;
        if (bytesPerSample <= 0 || (audioFormat == 1 && bitsPerSample is not (8 or 16 or 24)) ||
            (audioFormat == 3 && bitsPerSample != 32))
        {
            throw new InvalidDataException($"Unsupported WAV bit depth {bitsPerSample} for format {audioFormat}.");
        }

        var frameStride = bytesPerSample * parsedChannels;
        var totalSampleFrames = dataChunk.Length / frameStride;
        var monoSamples = new float[totalSampleFrames];

        for (var i = 0; i < totalSampleFrames; i++)
        {
            var baseOff = i * frameStride;
            var sum = 0f;
            for (var ch = 0; ch < parsedChannels; ch++)
            {
                var sampleOff = baseOff + (ch * bytesPerSample);
                float sample = audioFormat switch
                {
                    3 => BinaryPrimitives.ReadSingleLittleEndian(dataChunk.Slice(sampleOff, 4)),
                    1 when bitsPerSample == 8 => (dataChunk[sampleOff] - 128f) / 128f,
                    1 when bitsPerSample == 16 => BinaryPrimitives.ReadInt16LittleEndian(dataChunk.Slice(sampleOff, 2)) / 32768f,
                    1 when bitsPerSample == 24 => ReadInt24LittleEndian(dataChunk.Slice(sampleOff, 3)) / 8388608f,
                    _ => 0f
                };
                sum += sample;
            }

            monoSamples[i] = Math.Clamp(sum / parsedChannels, -1f, 1f);
        }

        return monoSamples;
    }

    public static AudioLipSyncEnvelope AnalyzeMonoSamples(
        ReadOnlySpan<float> monoSamples,
        int sampleRate,
        float frameHopSeconds = DefaultFrameHopSeconds)
    {
        if (sampleRate <= 0)
            throw new ArgumentOutOfRangeException(nameof(sampleRate), "sampleRate must be > 0.");
        if (!float.IsFinite(frameHopSeconds) || frameHopSeconds <= 0f)
            throw new ArgumentOutOfRangeException(nameof(frameHopSeconds), "frameHopSeconds must be > 0.");

        if (monoSamples.Length == 0)
        {
            return new AudioLipSyncEnvelope
            {
                FrameHopSeconds = frameHopSeconds,
                DurationSeconds = 0f,
                Frames = []
            };
        }

        var hopSamples = Math.Max(1, (int)MathF.Round(sampleRate * frameHopSeconds));
        var windowSamples = Math.Max(hopSamples, hopSamples * 2);
        var duration = monoSamples.Length / (float)sampleRate;
        var frameCount = Math.Max(1, (int)MathF.Ceiling(monoSamples.Length / (float)hopSamples));
        var rawFrames = new AudioEnvelopeFrame[frameCount];
        var peakRms = 0f;

        for (var f = 0; f < frameCount; f++)
        {
            var start = f * hopSamples;
            var end = Math.Min(monoSamples.Length, start + windowSamples);
            var count = Math.Max(1, end - start);

            double sumSq = 0.0;
            var crossings = 0;
            var prev = monoSamples[start];

            for (var s = start; s < end; s++)
            {
                var v = monoSamples[s];
                sumSq += v * v;
                if (s > start && ((prev >= 0f && v < 0f) || (prev < 0f && v >= 0f)))
                    crossings++;
                prev = v;
            }

            var rms = MathF.Sqrt((float)(sumSq / count));
            var zcr = count > 1 ? crossings / (float)(count - 1) : 0f;
            if (rms > peakRms)
                peakRms = rms;

            rawFrames[f] = new AudioEnvelopeFrame(f * frameHopSeconds, rms, zcr);
        }

        // Normalize gently against peak RMS (with a floor so near-silent clips stay silent).
        var normDivisor = MathF.Max(0.25f, peakRms);
        var smoothed = new AudioEnvelopeFrame[frameCount];
        for (var f = 0; f < frameCount; f++)
        {
            var prevRms = f > 0 ? rawFrames[f - 1].Rms : rawFrames[f].Rms;
            var curRms = rawFrames[f].Rms;
            var nextRms = f + 1 < frameCount ? rawFrames[f + 1].Rms : rawFrames[f].Rms;
            var avgRms = ((prevRms * 0.25f) + (curRms * 0.50f) + (nextRms * 0.25f)) / normDivisor;

            smoothed[f] = new AudioEnvelopeFrame(
                rawFrames[f].TimeSeconds,
                Math.Clamp(avgRms, 0f, 1f),
                rawFrames[f].ZeroCrossingRate);
        }

        return new AudioLipSyncEnvelope
        {
            FrameHopSeconds = frameHopSeconds,
            DurationSeconds = duration,
            Frames = smoothed
        };
    }

    /// <summary>
    /// Encodes mono floating-point samples in <c>[-1, 1]</c> to a standard 16-bit PCM RIFF/WAVE byte array.
    /// Useful for unit tests and deterministic sample asset generation.
    /// </summary>
    public static byte[] EncodeMonoPcm16Wav(ReadOnlySpan<float> monoSamples, int sampleRate)
    {
        if (sampleRate <= 0)
            throw new ArgumentOutOfRangeException(nameof(sampleRate));

        var dataBytes = monoSamples.Length * 2;
        var buffer = new byte[44 + dataBytes];
        var span = buffer.AsSpan();

        "RIFF"u8.CopyTo(span[..4]);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(4, 4), 36 + dataBytes);
        "WAVE"u8.CopyTo(span.Slice(8, 4));
        "fmt "u8.CopyTo(span.Slice(12, 4));
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(16, 4), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(20, 2), 1); // PCM
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(22, 2), 1); // Mono
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(24, 4), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(28, 4), sampleRate * 2);
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(32, 2), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(34, 2), 16);
        "data"u8.CopyTo(span.Slice(36, 4));
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(40, 4), dataBytes);

        for (var i = 0; i < monoSamples.Length; i++)
        {
            var clamped = Math.Clamp(monoSamples[i], -1f, 1f);
            var pcm = (short)MathF.Round(clamped * 32767f);
            BinaryPrimitives.WriteInt16LittleEndian(span.Slice(44 + (i * 2), 2), pcm);
        }

        return buffer;
    }

    private static int ReadInt24LittleEndian(ReadOnlySpan<byte> bytes)
    {
        var value = bytes[0] | (bytes[1] << 8) | (bytes[2] << 16);
        if ((value & 0x800000) != 0)
            value |= unchecked((int)0xFF000000);
        return value;
    }
}
