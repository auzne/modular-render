using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;

namespace ModularRender.Core.Timeline;

/// <summary>
/// Built-in cross-rig facial emotion / expression presets mapped seamlessly across built-in CC0 rigs,
/// glTF 2.0, VRM 0.x/1.0, ARKit/ReadyPlayerMe, and Japanese MMD PMX/PMD morph targets.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FacialExpressionPreset
{
    [JsonStringEnumMemberName("neutral")]
    Neutral = 0,

    [JsonStringEnumMemberName("happy")]
    Happy = 1,

    [JsonStringEnumMemberName("angry")]
    Angry = 2,

    [JsonStringEnumMemberName("sad")]
    Sad = 3,

    [JsonStringEnumMemberName("surprised")]
    Surprised = 4,

    [JsonStringEnumMemberName("relaxed")]
    Relaxed = 5,

    [JsonStringEnumMemberName("wink_left")]
    WinkLeft = 6,

    [JsonStringEnumMemberName("wink_right")]
    WinkRight = 7
}

/// <summary>
/// Gaze target mode for deterministic eye and optional head follow look-at.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EyeLookAtTargetKind
{
    [JsonStringEnumMemberName("none")]
    None = 0,

    [JsonStringEnumMemberName("camera")]
    Camera = 1,

    [JsonStringEnumMemberName("character")]
    Character = 2,

    [JsonStringEnumMemberName("prop")]
    Prop = 3,

    [JsonStringEnumMemberName("world_point")]
    WorldPoint = 4
}

/// <summary>
/// Per-character baseline facial expression, deterministic auto-blink, and eye/head look-at settings.
/// </summary>
public sealed record CharacterExpressionSettings
{
    [JsonPropertyName("default_expression")]
    public FacialExpressionPreset DefaultExpression { get; init; } = FacialExpressionPreset.Neutral;

    [JsonPropertyName("default_intensity")]
    public float DefaultIntensity { get; init; } = 1.0f;

    [JsonPropertyName("auto_blink_enabled")]
    public bool AutoBlinkEnabled { get; init; }

    [JsonPropertyName("blink_interval_seconds")]
    public float BlinkIntervalSeconds { get; init; } = 3.6f;

    [JsonPropertyName("blink_duration_seconds")]
    public float BlinkDurationSeconds { get; init; } = 0.15f;

    [JsonPropertyName("blink_jitter")]
    public float BlinkJitter { get; init; } = 0.35f;

    [JsonPropertyName("blink_seed")]
    public int BlinkSeed { get; init; } = 1337;

    [JsonPropertyName("default_look_at_mode")]
    public EyeLookAtTargetKind DefaultLookAtMode { get; init; } = EyeLookAtTargetKind.None;

    [JsonPropertyName("default_look_at_target_id")]
    public string? DefaultLookAtTargetId { get; init; }

    [JsonPropertyName("default_look_at_world_point")]
    public SceneVec3? DefaultLookAtWorldPoint { get; init; }

    [JsonPropertyName("look_at_head_follow_weight")]
    public float LookAtHeadFollowWeight { get; init; } = 0.35f;

    [JsonPropertyName("look_at_eye_max_yaw_degrees")]
    public float LookAtEyeMaxYawDegrees { get; init; } = 24.0f;

    [JsonPropertyName("look_at_eye_max_pitch_degrees")]
    public float LookAtEyeMaxPitchDegrees { get; init; } = 16.0f;

    [JsonPropertyName("look_at_head_max_yaw_degrees")]
    public float LookAtHeadMaxYawDegrees { get; init; } = 28.0f;

    [JsonPropertyName("look_at_head_max_pitch_degrees")]
    public float LookAtHeadMaxPitchDegrees { get; init; } = 18.0f;

    [JsonIgnore]
    public bool HasActiveFeatures =>
        DefaultExpression != FacialExpressionPreset.Neutral ||
        AutoBlinkEnabled ||
        DefaultLookAtMode != EyeLookAtTargetKind.None;

    public IReadOnlyList<string> Validate(string trackId)
    {
        var errors = new List<string>();
        if (!float.IsFinite(DefaultIntensity) || DefaultIntensity < 0f || DefaultIntensity > 1f)
            errors.Add($"CharacterTrack '{trackId}' expression_settings.default_intensity must be in [0, 1].");
        if (!float.IsFinite(BlinkIntervalSeconds) || BlinkIntervalSeconds < 0.5f || BlinkIntervalSeconds > 30f)
            errors.Add($"CharacterTrack '{trackId}' expression_settings.blink_interval_seconds must be in [0.5, 30].");
        if (!float.IsFinite(BlinkDurationSeconds) || BlinkDurationSeconds < 0.04f || BlinkDurationSeconds > 1.0f)
            errors.Add($"CharacterTrack '{trackId}' expression_settings.blink_duration_seconds must be in [0.04, 1.0].");
        if (!float.IsFinite(BlinkJitter) || BlinkJitter < 0f || BlinkJitter > 0.75f)
            errors.Add($"CharacterTrack '{trackId}' expression_settings.blink_jitter must be in [0, 0.75].");
        if (!float.IsFinite(LookAtHeadFollowWeight) || LookAtHeadFollowWeight < 0f || LookAtHeadFollowWeight > 1f)
            errors.Add($"CharacterTrack '{trackId}' expression_settings.look_at_head_follow_weight must be in [0, 1].");
        return errors;
    }
}

/// <summary>
/// Timestamped facial expression, blink override, and/or eye look-at cue on a <see cref="CharacterTrack"/>.
/// Smoothly crossfades from the prior expression/gaze state over <see cref="TransitionSeconds"/>.
/// </summary>
public sealed record CharacterExpressionCue
{
    [JsonPropertyName("cue_id")]
    public required string CueId { get; init; }

    [JsonPropertyName("start_time")]
    public float StartTime { get; init; }

    [JsonPropertyName("label")]
    public string? Label { get; init; }

    [JsonPropertyName("transition_seconds")]
    public float TransitionSeconds { get; init; } = 0.25f;

    [JsonPropertyName("expression")]
    public FacialExpressionPreset? Expression { get; init; }

    [JsonPropertyName("intensity")]
    public float Intensity { get; init; } = 1.0f;

    /// <summary>
    /// Optional explicit blink weight override (<c>0..1</c>; <c>1</c> = eyes closed, <c>0</c> = force open).
    /// When <see langword="null"/>, auto-blink continues normally unless paused by <see cref="AutoBlinkEnabledOverride"/>.
    /// </summary>
    [JsonPropertyName("blink_override")]
    public float? BlinkOverride { get; init; }

    [JsonPropertyName("auto_blink_enabled_override")]
    public bool? AutoBlinkEnabledOverride { get; init; }

    [JsonPropertyName("look_at_mode")]
    public EyeLookAtTargetKind? LookAtMode { get; init; }

    [JsonPropertyName("look_at_target_id")]
    public string? LookAtTargetId { get; init; }

    [JsonPropertyName("look_at_world_point")]
    public SceneVec3? LookAtWorldPoint { get; init; }

    [JsonPropertyName("look_at_head_follow_weight_override")]
    public float? LookAtHeadFollowWeightOverride { get; init; }

    [JsonIgnore]
    public string EffectiveLabel
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Label))
                return Label.Trim();

            var parts = new List<string>(3);
            if (Expression is FacialExpressionPreset expr)
            {
                var pct = (int)MathF.Round(Math.Clamp(Intensity, 0f, 1f) * 100f);
                parts.Add(expr == FacialExpressionPreset.Neutral || pct >= 99
                    ? FormatPresetName(expr)
                    : $"{FormatPresetName(expr)} {pct}%");
            }

            if (BlinkOverride is float bo)
                parts.Add(bo >= 0.5f ? "Eyes Closed" : "Eyes Open");
            else if (AutoBlinkEnabledOverride is bool ab)
                parts.Add(ab ? "Blink On" : "Blink Off");

            if (LookAtMode is EyeLookAtTargetKind lm)
                parts.Add(lm == EyeLookAtTargetKind.None ? "Look Off" : $"Look: {FormatLookAtKind(lm)}");

            return parts.Count > 0
                ? string.Join(" · ", parts)
                : string.Create(CultureInfo.InvariantCulture, $"Expr @{StartTime:0.00}s");
        }
    }

    public static string FormatPresetName(FacialExpressionPreset preset) => preset switch
    {
        FacialExpressionPreset.Neutral => "Neutral",
        FacialExpressionPreset.Happy => "Happy",
        FacialExpressionPreset.Angry => "Angry",
        FacialExpressionPreset.Sad => "Sad",
        FacialExpressionPreset.Surprised => "Surprised",
        FacialExpressionPreset.Relaxed => "Relaxed",
        FacialExpressionPreset.WinkLeft => "Wink L",
        FacialExpressionPreset.WinkRight => "Wink R",
        _ => preset.ToString()
    };

    public static string FormatLookAtKind(EyeLookAtTargetKind kind) => kind switch
    {
        EyeLookAtTargetKind.Camera => "Camera",
        EyeLookAtTargetKind.Character => "Character",
        EyeLookAtTargetKind.Prop => "Prop",
        EyeLookAtTargetKind.WorldPoint => "Point",
        _ => "Off"
    };

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(CueId))
            errors.Add("CharacterExpressionCue cue_id must not be empty.");
        if (!float.IsFinite(StartTime) || StartTime < 0f)
            errors.Add($"CharacterExpressionCue '{CueId}' start_time must be >= 0.");
        if (!float.IsFinite(TransitionSeconds) || TransitionSeconds < 0f || TransitionSeconds > 10f)
            errors.Add($"CharacterExpressionCue '{CueId}' transition_seconds must be in [0, 10].");
        if (!float.IsFinite(Intensity) || Intensity < 0f || Intensity > 1f)
            errors.Add($"CharacterExpressionCue '{CueId}' intensity must be in [0, 1].");
        if (BlinkOverride is float bo && (!float.IsFinite(bo) || bo < 0f || bo > 1f))
            errors.Add($"CharacterExpressionCue '{CueId}' blink_override must be in [0, 1] when specified.");
        if (LookAtHeadFollowWeightOverride is float hf && (!float.IsFinite(hf) || hf < 0f || hf > 1f))
            errors.Add($"CharacterExpressionCue '{CueId}' look_at_head_follow_weight_override must be in [0, 1] when specified.");
        return errors;
    }
}

/// <summary>
/// Target descriptor used during smooth eye look-at blending.
/// </summary>
public readonly record struct LookAtTargetSpec(
    EyeLookAtTargetKind Mode,
    string? TargetId,
    SceneVec3? WorldPoint)
{
    public bool IsActive => Mode != EyeLookAtTargetKind.None;
}

/// <summary>
/// Deterministic evaluated facial expression, blink, and eye look-at state at timestamp <c>t</c>.
/// </summary>
public sealed record EvaluatedFacialExpressionState
{
    public static EvaluatedFacialExpressionState Neutral { get; } = new();

    public float Happy { get; init; }
    public float Angry { get; init; }
    public float Sad { get; init; }
    public float Surprised { get; init; }
    public float Relaxed { get; init; }
    public float BlinkLeft { get; init; }
    public float BlinkRight { get; init; }

    public LookAtTargetSpec PrimaryLookAt { get; init; }
    public LookAtTargetSpec PreviousLookAt { get; init; }
    public float LookAtTransitionAlpha { get; init; } = 1.0f;

    public float HeadFollowWeight { get; init; } = 0.35f;
    public float EyeMaxYawDegrees { get; init; } = 24.0f;
    public float EyeMaxPitchDegrees { get; init; } = 16.0f;
    public float HeadMaxYawDegrees { get; init; } = 28.0f;
    public float HeadMaxPitchDegrees { get; init; } = 18.0f;

    public bool HasAnyBlendShapeWeight =>
        Happy > 1e-4f || Angry > 1e-4f || Sad > 1e-4f ||
        Surprised > 1e-4f || Relaxed > 1e-4f ||
        BlinkLeft > 1e-4f || BlinkRight > 1e-4f;

    public bool HasAnyLookAt =>
        PrimaryLookAt.IsActive || (LookAtTransitionAlpha < 0.999f && PreviousLookAt.IsActive);

    public bool IsActive => HasAnyBlendShapeWeight || HasAnyLookAt;

    /// <summary>
    /// Maps this evaluated facial expression + blink + optional eye-gaze weights onto a normalized
    /// lowercase blendshape / VRM expression name while respecting active lip-sync mouth ownership.
    /// Returns <see langword="null"/> if the blendshape is not driven by this expression state.
    /// </summary>
    public float? EvaluateBlendShapeWeight(
        string lowerBlendShapeName,
        bool lipSyncActive,
        float lookLeftWeight = 0f,
        float lookRightWeight = 0f,
        float lookUpWeight = 0f,
        float lookDownWeight = 0f)
    {
        if (string.IsNullOrWhiteSpace(lowerBlendShapeName))
            return null;

        var blinkBoth = MathF.Min(BlinkLeft, BlinkRight);

        // 1. Exact VRM 0.x / VRM 1.0 / Built-in CC0 / Japanese MMD matches
        switch (lowerBlendShapeName)
        {
            case "happy" or "joy" or "fun" or "smile" or "笑い" or "にこり" or "にっこり":
                return Happy;
            case "angry" or "anger" or "怒り" or "怒る":
                return Angry;
            case "sad" or "sorrow" or "困る" or "悲しい":
                return Sad;
            case "surprised" or "surprise" or "びっくり" or "驚き":
                return Surprised;
            case "relaxed" or "calm":
                return Relaxed;
            case "blink" or "まばたき" or "eyeblink":
                return blinkBoth;
            case "blinkleft" or "blink_l" or "eyeblinkleft" or "eyeblink_l" or "ウィンク" or "ウィンク左" or "ウインク":
                return BlinkLeft;
            case "blinkright" or "blink_r" or "eyeblinkright" or "eyeblink_r" or "ウィンク右" or "ウィンク２":
                return BlinkRight;
            case "lookleft" or "eyelookoutleft" or "eyelookinright":
                return lookLeftWeight;
            case "lookright" or "eyelookoutright" or "eyelookinleft":
                return lookRightWeight;
            case "lookup" or "eyelookupleft" or "eyelookupright":
                return lookUpWeight;
            case "lookdown" or "eyelookdownleft" or "eyelookdownright":
                return lookDownWeight;
        }

        // 2. ARKit / ReadyPlayerMe / Blender multi-channel facial blendshape fallback
        if (lowerBlendShapeName.Contains("mouthsmile", StringComparison.Ordinal))
            return Math.Clamp(Happy + (Relaxed * 0.35f), 0f, 1f);

        if (lowerBlendShapeName.Contains("mouthfrown", StringComparison.Ordinal))
            return Math.Clamp(Sad + (Angry * 0.45f), 0f, 1f);

        if (lowerBlendShapeName.Contains("browdown", StringComparison.Ordinal))
            return Angry;

        if (lowerBlendShapeName.Contains("browinnerup", StringComparison.Ordinal))
            return Math.Clamp((Sad * 0.85f) + (Surprised * 0.70f), 0f, 1f);

        if (lowerBlendShapeName.Contains("browouterup", StringComparison.Ordinal) ||
            lowerBlendShapeName.Contains("eyewide", StringComparison.Ordinal))
        {
            return Surprised;
        }

        if (lowerBlendShapeName.Contains("cheeksquint", StringComparison.Ordinal))
            return Happy * 0.65f;

        if (lowerBlendShapeName.Contains("eyesquint", StringComparison.Ordinal))
            return Math.Clamp((Happy * 0.45f) + (Angry * 0.35f), 0f, 1f);

        // Only drive mouth-open surprise on ARKit rigs when lip-sync is NOT actively driving the mouth.
        if (!lipSyncActive &&
            (lowerBlendShapeName is "jawopen" or "mouthopen"))
        {
            return Surprised * 0.45f;
        }

        return null;
    }
}

/// <summary>
/// Pure-C# deterministic evaluator for per-character facial expressions, smooth cue transitions,
/// and natural seeded auto-blinking.
/// </summary>
public static class FacialExpressionEvaluator
{
    public static EvaluatedFacialExpressionState EvaluateAtTime(CharacterTrack track, float sceneTimeSeconds)
    {
        ArgumentNullException.ThrowIfNull(track);

        var t = float.IsFinite(sceneTimeSeconds) ? MathF.Max(0f, sceneTimeSeconds) : 0f;
        var settings = track.ExpressionSettings ?? new CharacterExpressionSettings();
        var cues = track.ExpressionCues;

        if (!settings.HasActiveFeatures && (cues is null || cues.Count == 0))
            return EvaluatedFacialExpressionState.Neutral;

        // Track evolving state across chronologically sorted cues up to t.
        var curExpr = settings.DefaultExpression;
        var curIntensity = Math.Clamp(settings.DefaultIntensity, 0f, 1f);
        var prevExpr = curExpr;
        var prevIntensity = curIntensity;
        var exprBlend = 1f;

        var curAutoBlink = settings.AutoBlinkEnabled;
        float? curBlinkOverride = null;
        float? prevBlinkOverride = null;
        var blinkBlend = 1f;

        var curLookAt = new LookAtTargetSpec(
            settings.DefaultLookAtMode,
            settings.DefaultLookAtTargetId,
            settings.DefaultLookAtWorldPoint);
        var prevLookAt = curLookAt;
        var lookAtBlend = 1f;

        var curHeadFollow = Math.Clamp(settings.LookAtHeadFollowWeight, 0f, 1f);
        var prevHeadFollow = curHeadFollow;

        if (cues is { Count: > 0 })
        {
            var ordered = cues.OrderBy(c => c.StartTime).ThenBy(c => c.CueId, StringComparer.Ordinal).ToArray();
            for (var i = 0; i < ordered.Length; i++)
            {
                var cue = ordered[i];
                if (cue.StartTime > t + 1e-5f)
                    break;

                var dur = MathF.Max(0f, cue.TransitionSeconds);
                var alpha = dur <= 1e-4f
                    ? 1f
                    : SmoothStep(Math.Clamp((t - cue.StartTime) / dur, 0f, 1f));

                if (cue.Expression is FacialExpressionPreset nextExpr)
                {
                    prevExpr = curExpr;
                    prevIntensity = curIntensity;
                    curExpr = nextExpr;
                    curIntensity = Math.Clamp(cue.Intensity, 0f, 1f);
                    exprBlend = alpha;
                }

                if (cue.AutoBlinkEnabledOverride is bool nextAutoBlink)
                    curAutoBlink = nextAutoBlink;

                if (cue.BlinkOverride is float nextBlinkOverride)
                {
                    prevBlinkOverride = curBlinkOverride;
                    curBlinkOverride = Math.Clamp(nextBlinkOverride, 0f, 1f);
                    blinkBlend = alpha;
                }
                else if (cue.AutoBlinkEnabledOverride.HasValue)
                {
                    // Resuming/toggling auto-blink clears any prior manual blink hold.
                    prevBlinkOverride = curBlinkOverride;
                    curBlinkOverride = null;
                    blinkBlend = alpha;
                }

                if (cue.LookAtMode is EyeLookAtTargetKind nextLookMode)
                {
                    prevLookAt = curLookAt;
                    curLookAt = new LookAtTargetSpec(nextLookMode, cue.LookAtTargetId, cue.LookAtWorldPoint);
                    lookAtBlend = alpha;
                }

                if (cue.LookAtHeadFollowWeightOverride is float nextHeadFollow)
                {
                    prevHeadFollow = curHeadFollow;
                    curHeadFollow = Math.Clamp(nextHeadFollow, 0f, 1f);
                }
            }
        }

        // Accumulate blended emotion preset weights
        var happy = 0f;
        var angry = 0f;
        var sad = 0f;
        var surprised = 0f;
        var relaxed = 0f;
        var winkLeft = 0f;
        var winkRight = 0f;

        void AccumulatePreset(FacialExpressionPreset preset, float weight)
        {
            if (weight <= 1e-5f)
                return;

            switch (preset)
            {
                case FacialExpressionPreset.Happy: happy += weight; break;
                case FacialExpressionPreset.Angry: angry += weight; break;
                case FacialExpressionPreset.Sad: sad += weight; break;
                case FacialExpressionPreset.Surprised: surprised += weight; break;
                case FacialExpressionPreset.Relaxed: relaxed += weight; break;
                case FacialExpressionPreset.WinkLeft: winkLeft += weight; break;
                case FacialExpressionPreset.WinkRight: winkRight += weight; break;
            }
        }

        if (exprBlend < 0.999f)
            AccumulatePreset(prevExpr, prevIntensity * (1f - exprBlend));
        AccumulatePreset(curExpr, curIntensity * exprBlend);

        // Compute deterministic auto-blink pulse
        var autoBlinkWeight = curAutoBlink
            ? EvaluateDeterministicAutoBlink(
                t,
                settings.BlinkIntervalSeconds,
                settings.BlinkDurationSeconds,
                settings.BlinkJitter,
                settings.BlinkSeed)
            : 0f;

        float baseBlink;
        if (curBlinkOverride is float bo)
        {
            var prevVal = prevBlinkOverride ?? autoBlinkWeight;
            baseBlink = prevVal + ((bo - prevVal) * blinkBlend);
        }
        else if (prevBlinkOverride is float prevBo && blinkBlend < 0.999f)
        {
            baseBlink = prevBo + ((autoBlinkWeight - prevBo) * blinkBlend);
        }
        else
        {
            baseBlink = autoBlinkWeight;
        }

        var blinkLeft = Math.Clamp(MathF.Max(baseBlink, winkLeft), 0f, 1f);
        var blinkRight = Math.Clamp(MathF.Max(baseBlink, winkRight), 0f, 1f);
        var effectiveHeadFollow = prevHeadFollow + ((curHeadFollow - prevHeadFollow) * lookAtBlend);

        return new EvaluatedFacialExpressionState
        {
            Happy = Math.Clamp(happy, 0f, 1f),
            Angry = Math.Clamp(angry, 0f, 1f),
            Sad = Math.Clamp(sad, 0f, 1f),
            Surprised = Math.Clamp(surprised, 0f, 1f),
            Relaxed = Math.Clamp(relaxed, 0f, 1f),
            BlinkLeft = blinkLeft,
            BlinkRight = blinkRight,
            PrimaryLookAt = curLookAt,
            PreviousLookAt = prevLookAt,
            LookAtTransitionAlpha = lookAtBlend,
            HeadFollowWeight = Math.Clamp(effectiveHeadFollow, 0f, 1f),
            EyeMaxYawDegrees = Math.Clamp(settings.LookAtEyeMaxYawDegrees, 5f, 45f),
            EyeMaxPitchDegrees = Math.Clamp(settings.LookAtEyeMaxPitchDegrees, 5f, 35f),
            HeadMaxYawDegrees = Math.Clamp(settings.LookAtHeadMaxYawDegrees, 0f, 60f),
            HeadMaxPitchDegrees = Math.Clamp(settings.LookAtHeadMaxPitchDegrees, 0f, 40f)
        };
    }

    /// <summary>
    /// Computes a deterministic natural blink weight in <c>[0, 1]</c> at <paramref name="timeSeconds"/>
    /// with seeded per-cycle timing jitter and realistic asymmetric close/open curve (faster close,
    /// slightly gentler open). Zero mutable state -> frame-accurate for scrubbing and offline export.
    /// </summary>
    public static float EvaluateDeterministicAutoBlink(
        float timeSeconds,
        float intervalSeconds,
        float durationSeconds,
        float jitter,
        int seed)
    {
        if (!float.IsFinite(timeSeconds) || timeSeconds < 0f)
            return 0f;

        var interval = Math.Clamp(float.IsFinite(intervalSeconds) ? intervalSeconds : 3.6f, 0.5f, 30f);
        var dur = Math.Clamp(float.IsFinite(durationSeconds) ? durationSeconds : 0.15f, 0.04f, MathF.Min(1.0f, interval * 0.45f));
        var jit = Math.Clamp(float.IsFinite(jitter) ? jitter : 0.35f, 0f, 0.75f);

        var cycleIndex = (int)MathF.Floor(timeSeconds / interval);
        var localInCycle = timeSeconds - (cycleIndex * interval);

        // Place the blink center inside [0.2*interval .. 0.8*interval] using a deterministic hash of (seed, cycleIndex).
        var hash01 = HashCycle01(seed, cycleIndex);
        var offsetFraction = 0.5f + ((hash01 - 0.5f) * jit * 0.75f);
        var blinkCenter = Math.Clamp(offsetFraction * interval, dur * 0.6f, interval - (dur * 0.6f));

        // Asymmetric close (40% of duration) and open (60% of duration)
        var closeDur = dur * 0.40f;
        var openDur = dur * 0.60f;
        var start = blinkCenter - closeDur;
        var end = blinkCenter + openDur;

        if (localInCycle <= start || localInCycle >= end)
            return 0f;

        if (localInCycle <= blinkCenter)
        {
            var u = Math.Clamp((localInCycle - start) / MathF.Max(1e-4f, closeDur), 0f, 1f);
            return SmoothStep(u);
        }
        else
        {
            var u = Math.Clamp((end - localInCycle) / MathF.Max(1e-4f, openDur), 0f, 1f);
            return SmoothStep(u);
        }
    }

    private static float HashCycle01(int seed, int cycleIndex)
    {
        unchecked
        {
            uint x = (uint)(seed * 73856093) ^ (uint)((cycleIndex + 1) * 19349663) ^ 0x9E3779B9u;
            x ^= x >> 16;
            x *= 0x85EBCA6Bu;
            x ^= x >> 13;
            x *= 0xC2B2AE35u;
            x ^= x >> 16;
            return (x & 0x00FFFFFFu) / (float)0x01000000u;
        }
    }

    private static float SmoothStep(float x) => x * x * (3f - (2f * x));
}

/// <summary>
/// Solved angular deflections (in degrees) for head follow, eye bones, and normalized VRM/ARKit
/// eye-look blendshapes produced by <see cref="EyeLookAtSolver"/>.
/// </summary>
public readonly record struct EyeLookAtResult(
    float HeadYawDegrees,
    float HeadPitchDegrees,
    float EyeYawDegrees,
    float EyePitchDegrees,
    float LookLeftWeight,
    float LookRightWeight,
    float LookUpWeight,
    float LookDownWeight,
    bool IsActive);

/// <summary>
/// Pure-C# deterministic gaze solver computing clamped yaw/pitch deflections from a character's
/// posed head basis toward a world-space target point, with smooth off-axis falloff when targets
/// move behind the character's head.
/// </summary>
public static class EyeLookAtSolver
{
    /// <summary>
    /// Solves local head and eye yaw/pitch angles (positive yaw = look left from character POV,
    /// positive pitch = look up) given the posed head world position and orthonormal head basis
    /// (<paramref name="headRight"/>, <paramref name="headUp"/>, <paramref name="headForward"/>).
    /// </summary>
    public static EyeLookAtResult Solve(
        SceneVec3 headWorldPos,
        SceneVec3 headRight,
        SceneVec3 headUp,
        SceneVec3 headForward,
        SceneVec3 targetWorldPos,
        float weight,
        float headFollowWeight,
        float eyeMaxYawDeg,
        float eyeMaxPitchDeg,
        float headMaxYawDeg,
        float headMaxPitchDeg)
    {
        var w = Math.Clamp(float.IsFinite(weight) ? weight : 0f, 0f, 1f);
        if (w <= 1e-4f)
            return default;

        var dx = targetWorldPos.X - headWorldPos.X;
        var dy = targetWorldPos.Y - headWorldPos.Y;
        var dz = targetWorldPos.Z - headWorldPos.Z;
        var distSq = (dx * dx) + (dy * dy) + (dz * dz);
        if (distSq < 1e-5f)
            return default;

        var invDist = 1f / MathF.Sqrt(distSq);
        dx *= invDist;
        dy *= invDist;
        dz *= invDist;

        // Project unit direction into head local basis
        var localRight = (dx * headRight.X) + (dy * headRight.Y) + (dz * headRight.Z);
        var localUp = (dx * headUp.X) + (dy * headUp.Y) + (dz * headUp.Z);
        var localFwd = (dx * headForward.X) + (dy * headForward.Y) + (dz * headForward.Z);

        // Compute signed angles: yaw > 0 means looking toward character's left (-right), pitch > 0 means looking up (+up).
        var rawYawDeg = MathF.Atan2(-localRight, localFwd) * (180f / MathF.PI);
        var horizLen = MathF.Sqrt((localRight * localRight) + (localFwd * localFwd));
        var rawPitchDeg = MathF.Atan2(localUp, MathF.Max(1e-5f, horizLen)) * (180f / MathF.PI);

        // Smooth off-axis attenuation so targets far behind the head gently release gaze instead of snapping.
        var absYaw = MathF.Abs(rawYawDeg);
        var behindAtten = absYaw <= 85f
            ? 1f
            : absYaw >= 135f
                ? 0f
                : 1f - ((absYaw - 85f) / 50f);

        var effectiveW = w * behindAtten;
        if (effectiveW <= 1e-4f)
            return default;

        var hf = Math.Clamp(headFollowWeight, 0f, 1f);
        var headYaw = Math.Clamp(rawYawDeg * hf, -headMaxYawDeg, headMaxYawDeg) * effectiveW;
        var headPitch = Math.Clamp(rawPitchDeg * hf, -headMaxPitchDeg, headMaxPitchDeg) * effectiveW;

        var remYaw = (rawYawDeg * effectiveW) - headYaw;
        var remPitch = (rawPitchDeg * effectiveW) - headPitch;

        var eyeYaw = Math.Clamp(remYaw, -eyeMaxYawDeg, eyeMaxYawDeg);
        var eyePitch = Math.Clamp(remPitch, -eyeMaxPitchDeg, eyeMaxPitchDeg);

        var normYaw = eyeMaxYawDeg > 1e-3f ? Math.Clamp(eyeYaw / eyeMaxYawDeg, -1f, 1f) : 0f;
        var normPitch = eyeMaxPitchDeg > 1e-3f ? Math.Clamp(eyePitch / eyeMaxPitchDeg, -1f, 1f) : 0f;

        return new EyeLookAtResult(
            HeadYawDegrees: headYaw,
            HeadPitchDegrees: headPitch,
            EyeYawDegrees: eyeYaw,
            EyePitchDegrees: eyePitch,
            LookLeftWeight: normYaw > 0f ? normYaw : 0f,
            LookRightWeight: normYaw < 0f ? -normYaw : 0f,
            LookUpWeight: normPitch > 0f ? normPitch : 0f,
            LookDownWeight: normPitch < 0f ? -normPitch : 0f,
            IsActive: true);
    }
}
