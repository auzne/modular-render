using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using ModularRender.Core.Audio;

namespace ModularRender.Core.Timeline;

/// <summary>
/// Selectable scalar Post-FX curve channel plotted in the Environment Post-FX curve preview
/// and evaluated smoothly across shots.
/// </summary>
public enum PostFxCurveChannel
{
    Exposure = 0,
    BloomIntensity = 1,
    VignetteIntensity = 2,
    DofBlurAmount = 3,
    DofFocusDistance = 4,
    LutIntensity = 5
}

/// <summary>
/// Sparse timestamped Post-FX keyframe on <see cref="EnvironmentPostFxSettings.Keyframes"/>.
/// Any non-null channel smoothly interpolates across neighboring keyframes specifying that channel;
/// omitted channels remain driven by surrounding keyframes or baseline/Lookbook cue values.
/// </summary>
public sealed record PostFxKeyframe
{
    [JsonPropertyName("keyframe_id")]
    public required string KeyframeId { get; init; }

    [JsonPropertyName("time_seconds")]
    public float TimeSeconds { get; init; }

    [JsonPropertyName("label")]
    public string? Label { get; init; }

    [JsonPropertyName("interpolation")]
    public KeyframeInterpolation Interpolation { get; init; } = KeyframeInterpolation.SmoothStep;

    [JsonPropertyName("exposure")]
    public float? Exposure { get; init; }

    [JsonPropertyName("bloom_intensity")]
    public float? BloomIntensity { get; init; }

    [JsonPropertyName("bloom_threshold")]
    public float? BloomThreshold { get; init; }

    [JsonPropertyName("vignette_intensity")]
    public float? VignetteIntensity { get; init; }

    [JsonPropertyName("vignette_softness")]
    public float? VignetteSoftness { get; init; }

    [JsonPropertyName("dof_enabled")]
    public bool? DofEnabled { get; init; }

    [JsonPropertyName("dof_blur_amount")]
    public float? DofBlurAmount { get; init; }

    [JsonPropertyName("dof_focus_distance")]
    public float? DofFocusDistance { get; init; }

    [JsonPropertyName("lut_intensity")]
    public float? LutIntensity { get; init; }

    [JsonIgnore]
    public bool HasAnyOverride =>
        Exposure.HasValue || BloomIntensity.HasValue || BloomThreshold.HasValue ||
        VignetteIntensity.HasValue || VignetteSoftness.HasValue ||
        DofEnabled.HasValue || DofBlurAmount.HasValue || DofFocusDistance.HasValue ||
        LutIntensity.HasValue;

    [JsonIgnore]
    public string EffectiveLabel
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Label))
                return Label.Trim();

            var tags = new List<string>(4);
            if (Exposure is float exp)
                tags.Add(string.Create(CultureInfo.InvariantCulture, $"Exp {exp:0.00}"));
            if (BloomIntensity is float bl)
                tags.Add(string.Create(CultureInfo.InvariantCulture, $"Bloom {bl:0.00}"));
            if (VignetteIntensity is float vig)
                tags.Add(string.Create(CultureInfo.InvariantCulture, $"Vig {(int)MathF.Round(vig * 100f)}%"));
            if (DofFocusDistance is float fd)
                tags.Add(string.Create(CultureInfo.InvariantCulture, $"DOF {fd:0.0}m"));
            else if (DofEnabled is bool de)
                tags.Add(de ? "DOF On" : "DOF Off");
            if (LutIntensity is float lut)
                tags.Add(string.Create(CultureInfo.InvariantCulture, $"LUT {(int)MathF.Round(lut * 100f)}%"));

            return tags.Count > 0
                ? string.Join(" · ", tags)
                : string.Create(CultureInfo.InvariantCulture, $"PostFX @{TimeSeconds:0.00}s");
        }
    }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(KeyframeId))
            errors.Add("PostFxKeyframe keyframe_id must not be empty.");
        if (!float.IsFinite(TimeSeconds) || TimeSeconds < 0f)
            errors.Add($"PostFxKeyframe '{KeyframeId}' time_seconds must be >= 0.");
        if (Exposure is float exp && (!float.IsFinite(exp) || exp < 0.05f || exp > 8f))
            errors.Add($"PostFxKeyframe '{KeyframeId}' exposure must be in [0.05, 8].");
        if (BloomIntensity is float bl && (!float.IsFinite(bl) || bl < 0f || bl > 4f))
            errors.Add($"PostFxKeyframe '{KeyframeId}' bloom_intensity must be in [0, 4].");
        if (BloomThreshold is float bt && (!float.IsFinite(bt) || bt < 0f || bt > 6f))
            errors.Add($"PostFxKeyframe '{KeyframeId}' bloom_threshold must be in [0, 6].");
        if (VignetteIntensity is float vig && (!float.IsFinite(vig) || vig < 0f || vig > 1f))
            errors.Add($"PostFxKeyframe '{KeyframeId}' vignette_intensity must be in [0, 1].");
        if (VignetteSoftness is float vs && (!float.IsFinite(vs) || vs < 0.05f || vs > 1f))
            errors.Add($"PostFxKeyframe '{KeyframeId}' vignette_softness must be in [0.05, 1].");
        if (DofBlurAmount is float db && (!float.IsFinite(db) || db < 0f || db > 0.5f))
            errors.Add($"PostFxKeyframe '{KeyframeId}' dof_blur_amount must be in [0, 0.5].");
        if (DofFocusDistance is float df && (!float.IsFinite(df) || df < 0.2f || df > 200f))
            errors.Add($"PostFxKeyframe '{KeyframeId}' dof_focus_distance must be in [0.2, 200].");
        if (LutIntensity is float li && (!float.IsFinite(li) || li < 0f || li > 1f))
            errors.Add($"PostFxKeyframe '{KeyframeId}' lut_intensity must be in [0, 1].");
        return errors;
    }
}

/// <summary>
/// Backward-compatible color-grading LUT (<c>.cube</c> / built-in film LUTs) and Post-FX baseline +
/// keyframed curve settings owned by <see cref="EnvironmentTrack"/>.
/// </summary>
public sealed record EnvironmentPostFxSettings
{
    [JsonPropertyName("lut_preset")]
    public BuiltInLutPresetId LutPreset { get; init; } = BuiltInLutPresetId.None;

    [JsonPropertyName("lut_file_path")]
    public string? LutFilePath { get; init; }

    [JsonPropertyName("lut_intensity")]
    public float LutIntensity { get; init; } = 1.0f;

    [JsonPropertyName("exposure_override")]
    public float? ExposureOverride { get; init; }

    [JsonPropertyName("bloom_intensity_override")]
    public float? BloomIntensityOverride { get; init; }

    [JsonPropertyName("bloom_threshold")]
    public float BloomThreshold { get; init; } = 0.95f;

    [JsonPropertyName("vignette_intensity")]
    public float VignetteIntensity { get; init; }

    [JsonPropertyName("vignette_softness")]
    public float VignetteSoftness { get; init; } = 0.48f;

    [JsonPropertyName("vignette_color")]
    public SceneColor VignetteColor { get; init; } = new(0.02f, 0.02f, 0.04f, 1.0f);

    /// <summary>
    /// Optional scene-wide Depth-of-Field override (<see langword="null"/> follows active Camera Shot DOF).
    /// </summary>
    [JsonPropertyName("dof_enabled_override")]
    public bool? DofEnabledOverride { get; init; }

    [JsonPropertyName("dof_blur_amount")]
    public float DofBlurAmount { get; init; } = 0.08f;

    [JsonPropertyName("dof_focus_distance_override")]
    public float? DofFocusDistanceOverride { get; init; }

    [JsonPropertyName("dof_transition_meters")]
    public float DofTransitionMeters { get; init; } = 2.5f;

    [JsonPropertyName("keyframes")]
    public IReadOnlyList<PostFxKeyframe> Keyframes { get; init; } = [];

    /// <summary>
    /// Optional audio-reactive modulation binding adding dynamic boost to Post-FX Bloom / Glow intensity.
    /// </summary>
    [JsonPropertyName("bloom_audio_reactive")]
    public AudioReactiveBinding? BloomAudioReactive { get; init; }

    /// <summary>
    /// Optional audio-reactive modulation binding adding dynamic delta to Post-FX Exposure.
    /// </summary>
    [JsonPropertyName("exposure_audio_reactive")]
    public AudioReactiveBinding? ExposureAudioReactive { get; init; }

    [JsonIgnore]
    public bool HasActiveLut =>
        LutIntensity > 1e-4f &&
        ((LutPreset != BuiltInLutPresetId.None && LutPreset != BuiltInLutPresetId.CustomCubeFile) ||
         (LutPreset == BuiltInLutPresetId.CustomCubeFile && !string.IsNullOrWhiteSpace(LutFilePath)));

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!float.IsFinite(LutIntensity) || LutIntensity < 0f || LutIntensity > 1f)
            errors.Add("EnvironmentTrack post_fx.lut_intensity must be in [0, 1].");
        if (ExposureOverride is float exp && (!float.IsFinite(exp) || exp < 0.05f || exp > 8f))
            errors.Add("EnvironmentTrack post_fx.exposure_override must be in [0.05, 8].");
        if (BloomIntensityOverride is float bl && (!float.IsFinite(bl) || bl < 0f || bl > 4f))
            errors.Add("EnvironmentTrack post_fx.bloom_intensity_override must be in [0, 4].");
        if (!float.IsFinite(BloomThreshold) || BloomThreshold < 0f || BloomThreshold > 6f)
            errors.Add("EnvironmentTrack post_fx.bloom_threshold must be in [0, 6].");
        if (!float.IsFinite(VignetteIntensity) || VignetteIntensity < 0f || VignetteIntensity > 1f)
            errors.Add("EnvironmentTrack post_fx.vignette_intensity must be in [0, 1].");
        if (!float.IsFinite(VignetteSoftness) || VignetteSoftness < 0.05f || VignetteSoftness > 1f)
            errors.Add("EnvironmentTrack post_fx.vignette_softness must be in [0.05, 1].");
        if (!float.IsFinite(DofBlurAmount) || DofBlurAmount < 0f || DofBlurAmount > 0.5f)
            errors.Add("EnvironmentTrack post_fx.dof_blur_amount must be in [0, 0.5].");
        if (DofFocusDistanceOverride is float df && (!float.IsFinite(df) || df < 0.2f || df > 200f))
            errors.Add("EnvironmentTrack post_fx.dof_focus_distance_override must be in [0.2, 200].");
        if (!float.IsFinite(DofTransitionMeters) || DofTransitionMeters < 0.1f || DofTransitionMeters > 100f)
            errors.Add("EnvironmentTrack post_fx.dof_transition_meters must be in [0.1, 100].");

        if (Keyframes is { Count: > 0 })
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var kf in Keyframes)
            {
                if (!string.IsNullOrWhiteSpace(kf.KeyframeId) && !seen.Add(kf.KeyframeId))
                    errors.Add($"EnvironmentTrack post_fx contains duplicate keyframe_id '{kf.KeyframeId}'.");
                errors.AddRange(kf.Validate());
            }
        }

        if (BloomAudioReactive is not null)
            errors.AddRange(BloomAudioReactive.Validate("EnvironmentTrack post_fx.bloom_audio_reactive"));
        if (ExposureAudioReactive is not null)
            errors.AddRange(ExposureAudioReactive.Validate("EnvironmentTrack post_fx.exposure_audio_reactive"));

        return errors;
    }
}

/// <summary>
/// Deterministic pure-C# evaluator interpolating sparse <see cref="PostFxKeyframe"/> curves over
/// an <see cref="EvaluatedEnvironmentState"/> at explicit timeline time <c>t</c>.
/// </summary>
public static class PostFxCurveEvaluator
{
    public static IReadOnlyList<PostFxKeyframe> OrderKeyframes(IReadOnlyList<PostFxKeyframe> keyframes)
    {
        if (keyframes is null || keyframes.Count <= 1)
            return keyframes ?? [];

        return keyframes
            .OrderBy(k => k.TimeSeconds)
            .ThenBy(k => k.KeyframeId, StringComparer.Ordinal)
            .ToArray();
    }

    public static EvaluatedEnvironmentState ApplyCurves(
        EnvironmentTrack track,
        EvaluatedEnvironmentState cueEvaluated,
        float timeSeconds)
    {
        ArgumentNullException.ThrowIfNull(track);
        ArgumentNullException.ThrowIfNull(cueEvaluated);

        var postFx = track.PostFx;
        if (postFx is null || postFx.Keyframes is null || postFx.Keyframes.Count == 0)
            return cueEvaluated;

        var kfs = OrderKeyframes(postFx.Keyframes);
        var exp = EvaluateScalarChannel(kfs, timeSeconds, k => k.Exposure) ?? cueEvaluated.Exposure;
        var bloom = EvaluateScalarChannel(kfs, timeSeconds, k => k.BloomIntensity) ?? cueEvaluated.GlowIntensity;
        var bloomThreshold = EvaluateScalarChannel(kfs, timeSeconds, k => k.BloomThreshold) ?? cueEvaluated.BloomThreshold;
        var vignette = EvaluateScalarChannel(kfs, timeSeconds, k => k.VignetteIntensity) ?? cueEvaluated.VignetteIntensity;
        var vignetteSoftness = EvaluateScalarChannel(kfs, timeSeconds, k => k.VignetteSoftness) ?? cueEvaluated.VignetteSoftness;
        var dofEnabled = EvaluateBoolChannel(kfs, timeSeconds, k => k.DofEnabled) ?? cueEvaluated.DofEnabledOverride;
        var dofBlur = EvaluateScalarChannel(kfs, timeSeconds, k => k.DofBlurAmount) ?? cueEvaluated.DofBlurAmount;
        var dofFocus = EvaluateScalarChannel(kfs, timeSeconds, k => k.DofFocusDistance) ?? cueEvaluated.DofFocusDistanceOverride;
        var lutIntensity = EvaluateScalarChannel(kfs, timeSeconds, k => k.LutIntensity) ?? cueEvaluated.LutIntensity;

        return cueEvaluated with
        {
            Exposure = Math.Clamp(exp, 0.05f, 8f),
            GlowIntensity = Math.Clamp(bloom, 0f, 4f),
            BloomThreshold = Math.Clamp(bloomThreshold, 0f, 6f),
            VignetteIntensity = Math.Clamp(vignette, 0f, 1f),
            VignetteSoftness = Math.Clamp(vignetteSoftness, 0.05f, 1f),
            DofEnabledOverride = dofEnabled,
            DofBlurAmount = Math.Clamp(dofBlur, 0f, 0.5f),
            DofFocusDistanceOverride = dofFocus.HasValue ? Math.Clamp(dofFocus.Value, 0.2f, 200f) : null,
            LutIntensity = Math.Clamp(lutIntensity, 0f, 1f)
        };
    }

    public static float[] SampleChannelCurve(
        EnvironmentTrack track,
        PostFxCurveChannel channel,
        float durationSeconds,
        int sampleCount = 64)
    {
        ArgumentNullException.ThrowIfNull(track);
        var count = Math.Clamp(sampleCount, 2, 256);
        var safeDur = MathF.Max(0.1f, durationSeconds);
        var samples = new float[count];
        var baseState = EvaluatedEnvironmentState.FromPreset(track.DefaultPreset, cue: null, track: track);

        for (var i = 0; i < count; i++)
        {
            var t = (i / (float)(count - 1)) * safeDur;
            var eval = ApplyCurves(track, baseState, t);
            samples[i] = channel switch
            {
                PostFxCurveChannel.Exposure => eval.Exposure,
                PostFxCurveChannel.BloomIntensity => eval.GlowIntensity,
                PostFxCurveChannel.VignetteIntensity => eval.VignetteIntensity,
                PostFxCurveChannel.DofBlurAmount => eval.DofBlurAmount,
                PostFxCurveChannel.DofFocusDistance => eval.DofFocusDistanceOverride ?? 3.5f,
                PostFxCurveChannel.LutIntensity => eval.LutIntensity,
                _ => 0f
            };
        }

        return samples;
    }

    private static float? EvaluateScalarChannel(
        IReadOnlyList<PostFxKeyframe> orderedKeyframes,
        float timeSeconds,
        Func<PostFxKeyframe, float?> selector)
    {
        PostFxKeyframe? prev = null;
        float prevVal = 0f;
        PostFxKeyframe? next = null;
        float nextVal = 0f;

        for (var i = 0; i < orderedKeyframes.Count; i++)
        {
            var kf = orderedKeyframes[i];
            var val = selector(kf);
            if (!val.HasValue)
                continue;

            if (kf.TimeSeconds <= timeSeconds + 1e-5f)
            {
                prev = kf;
                prevVal = val.Value;
            }
            else
            {
                next = kf;
                nextVal = val.Value;
                break;
            }
        }

        if (prev is null && next is null)
            return null;
        if (prev is null)
            return nextVal;
        if (next is null)
            return prevVal;

        var span = next.TimeSeconds - prev.TimeSeconds;
        if (span <= 1e-5f)
            return prevVal;

        var u = Math.Clamp((timeSeconds - prev.TimeSeconds) / span, 0f, 1f);
        var eased = TimelineMath.EvaluateCurve(prev.Interpolation, u);
        return TimelineMath.LerpScalar(prevVal, nextVal, eased);
    }

    private static bool? EvaluateBoolChannel(
        IReadOnlyList<PostFxKeyframe> orderedKeyframes,
        float timeSeconds,
        Func<PostFxKeyframe, bool?> selector)
    {
        bool? latest = null;
        bool? firstFuture = null;

        for (var i = 0; i < orderedKeyframes.Count; i++)
        {
            var kf = orderedKeyframes[i];
            var val = selector(kf);
            if (!val.HasValue)
                continue;

            if (kf.TimeSeconds <= timeSeconds + 1e-5f)
                latest = val.Value;
            else
                firstFuture ??= val.Value;
        }

        return latest ?? firstFuture;
    }
}
