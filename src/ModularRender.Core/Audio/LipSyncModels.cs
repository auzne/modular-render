using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModularRender.Core.Packs;

namespace ModularRender.Core.Audio;

/// <summary>
/// Controls how an <see cref="Timeline.AudioTrackClip"/> drives deterministic lip-sync on its target character.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LipSyncMode
{
    [JsonStringEnumMemberName("auto")]
    Auto,

    [JsonStringEnumMemberName("audio_envelope")]
    AudioEnvelope,

    [JsonStringEnumMemberName("rhubarb_json")]
    RhubarbJson,

    [JsonStringEnumMemberName("off")]
    Off
}

/// <summary>
/// Canonical 9-shape Preston Blair / Rhubarb Lip Sync viseme set (<c>X</c> silence + <c>A</c>–<c>H</c>).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LipSyncViseme
{
    X,
    A,
    B,
    C,
    D,
    E,
    F,
    G,
    H
}

/// <summary>
/// Single timed mouth cue parsed from Rhubarb Lip Sync JSON (<c>mouthCues</c>).
/// </summary>
public sealed record LipSyncMouthCue(
    float StartSeconds,
    float EndSeconds,
    LipSyncViseme Viseme)
{
    public float DurationSeconds => MathF.Max(0f, EndSeconds - StartSeconds);
}

/// <summary>
/// Deterministic evaluated mouth/viseme state at an explicit scene timestamp.
/// Maps cleanly to VRM/glTF/ARKit/Oculus mouth blendshapes as well as a jaw/head fallback.
/// </summary>
public sealed record LipSyncPoseSample(
    LipSyncViseme ActiveViseme,
    float MouthOpen,
    float MouthWide,
    float MouthRound,
    float LipPress,
    float Energy)
{
    public static LipSyncPoseSample Silent { get; } = new(LipSyncViseme.X, 0f, 0f, 0f, 0f, 0f);

    public bool IsActive =>
        Energy > 1e-4f ||
        MouthOpen > 1e-4f ||
        MouthWide > 1e-4f ||
        MouthRound > 1e-4f ||
        LipPress > 1e-4f;

    public static LipSyncPoseSample FromViseme(LipSyncViseme viseme, float gain = 1f)
    {
        var g = Math.Clamp(float.IsFinite(gain) ? gain : 1f, 0f, 2f);
        var (open, wide, round, press, energy) = viseme switch
        {
            LipSyncViseme.A => (0.04f, 0.05f, 0.00f, 0.85f, 0.25f), // M, B, P closed lips
            LipSyncViseme.B => (0.24f, 0.55f, 0.05f, 0.15f, 0.45f), // K, S, T, EE slightly open
            LipSyncViseme.C => (0.52f, 0.65f, 0.10f, 0.00f, 0.70f), // EH, AE open wide
            LipSyncViseme.D => (0.95f, 0.35f, 0.15f, 0.00f, 1.00f), // AA wide open jaw
            LipSyncViseme.E => (0.58f, 0.12f, 0.65f, 0.00f, 0.72f), // AO, ER rounded open
            LipSyncViseme.F => (0.26f, 0.00f, 0.92f, 0.12f, 0.52f), // UW, OW, W puckered
            LipSyncViseme.G => (0.16f, 0.28f, 0.05f, 0.72f, 0.42f), // F, V lower lip tuck
            LipSyncViseme.H => (0.44f, 0.48f, 0.12f, 0.00f, 0.60f), // L tongue up
            _ => (0.0f, 0.0f, 0.0f, 0.0f, 0.0f)                     // X silence
        };

        return new LipSyncPoseSample(
            ActiveViseme: viseme,
            MouthOpen: Math.Clamp(open * g, 0f, 1f),
            MouthWide: Math.Clamp(wide * g, 0f, 1f),
            MouthRound: Math.Clamp(round * g, 0f, 1f),
            LipPress: Math.Clamp(press * g, 0f, 1f),
            Energy: Math.Clamp(energy * g, 0f, 1f));
    }

    public static LipSyncPoseSample Lerp(LipSyncPoseSample a, LipSyncPoseSample b, float t)
    {
        var alpha = Math.Clamp(t, 0f, 1f);
        var dominant = alpha >= 0.5f ? b.ActiveViseme : a.ActiveViseme;
        return new LipSyncPoseSample(
            ActiveViseme: dominant,
            MouthOpen: a.MouthOpen + ((b.MouthOpen - a.MouthOpen) * alpha),
            MouthWide: a.MouthWide + ((b.MouthWide - a.MouthWide) * alpha),
            MouthRound: a.MouthRound + ((b.MouthRound - a.MouthRound) * alpha),
            LipPress: a.LipPress + ((b.LipPress - a.LipPress) * alpha),
            Energy: a.Energy + ((b.Energy - a.Energy) * alpha));
    }

    public static LipSyncPoseSample Combine(LipSyncPoseSample a, LipSyncPoseSample b)
    {
        if (!a.IsActive)
            return b;
        if (!b.IsActive)
            return a;

        var dominant = b.Energy >= a.Energy ? b.ActiveViseme : a.ActiveViseme;
        return new LipSyncPoseSample(
            ActiveViseme: dominant,
            MouthOpen: MathF.Max(a.MouthOpen, b.MouthOpen),
            MouthWide: MathF.Max(a.MouthWide, b.MouthWide),
            MouthRound: MathF.Max(a.MouthRound, b.MouthRound),
            LipPress: MathF.Max(a.LipPress, b.LipPress),
            Energy: MathF.Max(a.Energy, b.Energy));
    }

    /// <summary>
    /// Evaluates the morph target weight for a lower-case blendshape name across standard VRM,
    /// ARKit, Oculus Viseme, and generic mouth/jaw naming conventions.
    /// Returns <c>null</c> if <paramref name="blendShapeNameLower"/> is not a recognized lip-sync morph target.
    /// </summary>
    public float? EvaluateBlendShapeWeight(string blendShapeNameLower)
    {
        if (string.IsNullOrWhiteSpace(blendShapeNameLower))
            return null;

        // Normalize common separators so e.g. "jaw_open", "jawOpen", "vrc.v_aa", "viseme_aa", "Fcl_MTH_A" match cleanly.
        var key = NormalizeShapeKey(blendShapeNameLower);

        switch (key)
        {
            case "jawopen":
            case "mouthopen":
            case "mthopen":
            case "openmouth":
            case "aa":
            case "a":
            case "vrcvaa":
            case "visemeaa":
            case "fclmtha":
            case "mtha":
            case "あ":
            case "あ2":
            case "ワ":
                return MouthOpen;

            case "ee":
            case "e":
            case "ih":
            case "i":
            case "vrcve":
            case "vrcvih":
            case "visemee":
            case "visemei":
            case "fclmthe":
            case "fclmthi":
            case "mthe":
            case "mthi":
            case "mouthstretch":
            case "mouthstretchleft":
            case "mouthstretchright":
            case "い":
            case "え":
                return MouthWide;

            case "ou":
            case "oo":
            case "u":
            case "oh":
            case "o":
            case "vrcvou":
            case "vrcvoh":
            case "visemeu":
            case "visemeo":
            case "fclmthu":
            case "fclmtho":
            case "mthu":
            case "mtho":
            case "mouthfunnel":
            case "mouthpucker":
            case "う":
            case "お":
                return MouthRound;

            case "mouthclose":
            case "mouthpress":
            case "mouthpressleft":
            case "mouthpressright":
            case "pp":
            case "mbp":
            case "ff":
            case "fv":
            case "vrcvpp":
            case "vrcvff":
            case "visemepp":
            case "visemeff":
            case "ん":
                return LipPress;

            default:
                return null;
        }
    }

    private static string NormalizeShapeKey(string raw)
    {
        Span<char> buf = stackalloc char[raw.Length];
        var len = 0;
        foreach (var ch in raw)
        {
            if (char.IsLetterOrDigit(ch))
                buf[len++] = char.ToLowerInvariant(ch);
        }

        return new string(buf[..len]);
    }
}

/// <summary>
/// Parsed Rhubarb Lip Sync cue track capable of deterministic, frame-accurate evaluation at any timestamp.
/// </summary>
public sealed record RhubarbLipSyncTrack
{
    public string? SoundFile { get; init; }
    public float DurationSeconds { get; init; }
    public IReadOnlyList<LipSyncMouthCue> MouthCues { get; init; } = [];

    /// <summary>
    /// Deterministically evaluates the mouth pose at <paramref name="sourceTimeSeconds"/> with
    /// optional smooth crossfade ramps at cue boundaries.
    /// </summary>
    public LipSyncPoseSample Evaluate(float sourceTimeSeconds, float gain = 1f, float transitionSeconds = 0.03f)
    {
        if (MouthCues.Count == 0 || !float.IsFinite(sourceTimeSeconds) || sourceTimeSeconds < 0f)
            return LipSyncPoseSample.Silent;

        // Binary search for the cue covering sourceTimeSeconds.
        var lo = 0;
        var hi = MouthCues.Count - 1;
        var activeIdx = -1;

        while (lo <= hi)
        {
            var mid = lo + ((hi - lo) / 2);
            var cue = MouthCues[mid];
            if (sourceTimeSeconds < cue.StartSeconds)
            {
                hi = mid - 1;
            }
            else if (sourceTimeSeconds >= cue.EndSeconds)
            {
                lo = mid + 1;
            }
            else
            {
                activeIdx = mid;
                break;
            }
        }

        if (activeIdx < 0)
            return LipSyncPoseSample.Silent;

        var activeCue = MouthCues[activeIdx];
        var currentPose = LipSyncPoseSample.FromViseme(activeCue.Viseme, gain);

        if (transitionSeconds <= 1e-5f)
            return currentPose;

        // Smooth blend at entry boundary from previous cue (or silence).
        var halfDuration = activeCue.DurationSeconds * 0.5f;
        var effectiveRamp = MathF.Min(transitionSeconds, halfDuration);
        var timeIntoCue = sourceTimeSeconds - activeCue.StartSeconds;

        if (effectiveRamp > 1e-5f && timeIntoCue < effectiveRamp)
        {
            var prevViseme = activeIdx > 0 && MathF.Abs(MouthCues[activeIdx - 1].EndSeconds - activeCue.StartSeconds) <= 0.05f
                ? MouthCues[activeIdx - 1].Viseme
                : LipSyncViseme.X;
            if (prevViseme != activeCue.Viseme)
            {
                var prevPose = LipSyncPoseSample.FromViseme(prevViseme, gain);
                var alpha = Math.Clamp(timeIntoCue / effectiveRamp, 0f, 1f);
                return LipSyncPoseSample.Lerp(prevPose, currentPose, alpha);
            }
        }

        return currentPose;
    }
}

/// <summary>
/// Parses standard Rhubarb Lip Sync JSON output files (<c>{ "metadata": ..., "mouthCues": [...] }</c>).
/// </summary>
public static class RhubarbLipSyncParser
{
    public static RhubarbLipSyncTrack ParseJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });

        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Rhubarb Lip Sync JSON root must be an object.");

        string? soundFile = null;
        var metadataDuration = 0f;

        if (TryGetPropertyIgnoreCase(root, "metadata", out var metaElem) && metaElem.ValueKind == JsonValueKind.Object)
        {
            if (TryGetPropertyIgnoreCase(metaElem, "soundFile", out var sfElem) && sfElem.ValueKind == JsonValueKind.String)
                soundFile = sfElem.GetString();

            if (TryGetPropertyIgnoreCase(metaElem, "duration", out var durElem) && durElem.TryGetSingle(out var dur) && float.IsFinite(dur) && dur >= 0f)
                metadataDuration = dur;
        }

        if (!TryGetPropertyIgnoreCase(root, "mouthCues", out var cuesElem) || cuesElem.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Rhubarb Lip Sync JSON is missing required 'mouthCues' array.");

        var cues = new List<LipSyncMouthCue>();
        var maxEnd = metadataDuration;

        foreach (var item in cuesElem.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                continue;

            if (!TryGetPropertyIgnoreCase(item, "start", out var startElem) || !startElem.TryGetSingle(out var start) ||
                !TryGetPropertyIgnoreCase(item, "end", out var endElem) || !endElem.TryGetSingle(out var end) ||
                !TryGetPropertyIgnoreCase(item, "value", out var valElem) || valElem.ValueKind != JsonValueKind.String)
            {
                throw new InvalidDataException("Each mouthCue entry must specify numeric 'start', 'end', and string 'value'.");
            }

            if (!float.IsFinite(start) || !float.IsFinite(end) || start < 0f || end < start)
                throw new InvalidDataException($"Invalid mouthCue time window [{start}, {end}].");

            var rawValue = valElem.GetString()?.Trim();
            if (!TryParseViseme(rawValue, out var viseme))
                throw new InvalidDataException($"Unknown Rhubarb viseme value '{rawValue}'. Expected A-H or X.");

            cues.Add(new LipSyncMouthCue(start, end, viseme));
            if (end > maxEnd)
                maxEnd = end;
        }

        cues.Sort((a, b) => a.StartSeconds.CompareTo(b.StartSeconds));

        return new RhubarbLipSyncTrack
        {
            SoundFile = soundFile,
            DurationSeconds = maxEnd,
            MouthCues = cues
        };
    }

    public static bool TryLoadFromFile(string filePath, out RhubarbLipSyncTrack? track, out string? error)
    {
        track = null;
        error = null;

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            error = $"Rhubarb JSON file does not exist: '{filePath}'.";
            return false;
        }

        try
        {
            var json = File.ReadAllText(filePath);
            track = ParseJson(json);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException)
        {
            error = $"Failed to load Rhubarb JSON '{filePath}': {ex.Message}";
            return false;
        }
    }

    private static bool TryParseViseme(string? raw, out LipSyncViseme viseme)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            viseme = LipSyncViseme.X;
            return false;
        }

        switch (raw.ToUpperInvariant())
        {
            case "X": viseme = LipSyncViseme.X; return true;
            case "A": viseme = LipSyncViseme.A; return true;
            case "B": viseme = LipSyncViseme.B; return true;
            case "C": viseme = LipSyncViseme.C; return true;
            case "D": viseme = LipSyncViseme.D; return true;
            case "E": viseme = LipSyncViseme.E; return true;
            case "F": viseme = LipSyncViseme.F; return true;
            case "G": viseme = LipSyncViseme.G; return true;
            case "H": viseme = LipSyncViseme.H; return true;
            default:
                viseme = LipSyncViseme.X;
                return false;
        }
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.TryGetProperty(name, out value))
            return true;

        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }
}

/// <summary>
/// Engine-agnostic provider resolving cached Rhubarb lip-sync JSON tracks and WAV amplitude/viseme envelopes
/// during deterministic timeline evaluation and export.
/// </summary>
public interface ILipSyncDataProvider
{
    bool TryGetRhubarbTrack(string path, out RhubarbLipSyncTrack? track);
    bool TryGetAudioEnvelope(string path, out AudioLipSyncEnvelope? envelope);
}

/// <summary>
/// Caching file- and pack-aware implementation of <see cref="ILipSyncDataProvider"/>.
/// </summary>
public sealed class FileLipSyncDataProvider : ILipSyncDataProvider
{
    private readonly IPackAssetResolver? _packAssetResolver;
    private readonly string? _defaultPackId;
    private readonly Dictionary<string, RhubarbLipSyncTrack?> _rhubarbCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AudioLipSyncEnvelope?> _envelopeCache = new(StringComparer.Ordinal);

    public FileLipSyncDataProvider(IPackAssetResolver? packAssetResolver = null, string? defaultPackId = "builtin_starter")
    {
        _packAssetResolver = packAssetResolver;
        _defaultPackId = defaultPackId;
    }

    public void ClearCache()
    {
        _rhubarbCache.Clear();
        _envelopeCache.Clear();
    }

    public bool TryGetRhubarbTrack(string path, out RhubarbLipSyncTrack? track)
    {
        track = null;
        if (string.IsNullOrWhiteSpace(path))
            return false;

        var resolved = ResolvePath(path);
        if (resolved is null)
            return false;

        if (_rhubarbCache.TryGetValue(resolved, out track))
            return track is not null;

        RhubarbLipSyncParser.TryLoadFromFile(resolved, out track, out _);
        _rhubarbCache[resolved] = track;
        return track is not null;
    }

    public bool TryGetAudioEnvelope(string path, out AudioLipSyncEnvelope? envelope)
    {
        envelope = null;
        if (string.IsNullOrWhiteSpace(path))
            return false;

        var resolved = ResolvePath(path);
        if (resolved is null)
            return false;

        if (_envelopeCache.TryGetValue(resolved, out envelope))
            return envelope is not null;

        WavLipSyncAnalyzer.TryAnalyzeFile(resolved, out envelope, out _);
        _envelopeCache[resolved] = envelope;
        return envelope is not null;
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
