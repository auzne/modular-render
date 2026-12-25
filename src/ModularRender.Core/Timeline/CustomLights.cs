using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using ModularRender.Core.Audio;

namespace ModularRender.Core.Timeline;

/// <summary>
/// Physical emitter type for a placeable <see cref="SceneLight"/>.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SceneLightKind
{
    [JsonStringEnumMemberName("point")]
    Point,

    [JsonStringEnumMemberName("spot")]
    Spot,

    [JsonStringEnumMemberName("area")]
    Area
}

/// <summary>
/// Timed animation cue modifying a <see cref="SceneLight"/>'s color, energy, enabled state,
/// shadows, range, or spot angle smoothly over <see cref="TransitionSeconds"/>.
/// Unspecified fields inherit the active state from the light's baseline or earlier cues.
/// </summary>
public sealed record SceneLightCue
{
    [JsonPropertyName("cue_id")]
    public required string CueId { get; init; }

    [JsonPropertyName("start_time")]
    public float StartTime { get; init; }

    [JsonPropertyName("transition_seconds")]
    public float TransitionSeconds { get; init; } = 0.35f;

    [JsonPropertyName("label")]
    public string? Label { get; init; }

    [JsonPropertyName("enabled")]
    public bool? Enabled { get; init; }

    [JsonPropertyName("color")]
    public SceneColor? Color { get; init; }

    [JsonPropertyName("energy")]
    public float? Energy { get; init; }

    [JsonPropertyName("cast_shadows")]
    public bool? CastShadows { get; init; }

    [JsonPropertyName("range")]
    public float? Range { get; init; }

    [JsonPropertyName("spot_angle_degrees")]
    public float? SpotAngleDegrees { get; init; }

    [JsonIgnore]
    public string EffectiveLabel
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Label))
                return Label.Trim();
            if (Enabled == false)
                return "Off";
            if (Energy is float e)
                return $"Light ({e:0.0})";
            if (Color.HasValue)
                return "Color Shift";
            return "Light Cue";
        }
    }

    public IReadOnlyList<string> Validate(string lightId)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(CueId))
            errors.Add($"SceneLight '{lightId}' cue_id must not be empty.");
        if (!float.IsFinite(StartTime) || StartTime < 0f)
            errors.Add($"SceneLight '{lightId}' cue '{CueId}' start_time must be >= 0.");
        if (!float.IsFinite(TransitionSeconds) || TransitionSeconds < 0f)
            errors.Add($"SceneLight '{lightId}' cue '{CueId}' transition_seconds must be >= 0.");
        if (Energy is float e && (!float.IsFinite(e) || e < 0f || e > 500f))
            errors.Add($"SceneLight '{lightId}' cue '{CueId}' energy must be in [0, 500].");
        if (Range is float r && (!float.IsFinite(r) || r <= 0.1f || r > 500f))
            errors.Add($"SceneLight '{lightId}' cue '{CueId}' range must be in (0.1, 500].");
        if (SpotAngleDegrees is float a && (!float.IsFinite(a) || a < 2f || a > 89f))
            errors.Add($"SceneLight '{lightId}' cue '{CueId}' spot_angle_degrees must be in [2, 89].");
        return errors;
    }
}

/// <summary>
/// Placeable 3D studio light (Point, Spot, or Area) synced across Godot real-time Lookbooks,
/// 3D scene exports (glTF/USD/FBX), and the headless Blender Cycles path-tracing bridge.
/// </summary>
public sealed record SceneLight
{
    [JsonPropertyName("light_id")]
    public required string LightId { get; init; }

    [JsonPropertyName("display_name")]
    public required string DisplayName { get; init; }

    [JsonPropertyName("kind")]
    public SceneLightKind Kind { get; init; } = SceneLightKind.Point;

    [JsonPropertyName("enabled")]
    public bool Enabled { get; init; } = true;

    [JsonPropertyName("transform")]
    public SceneTransform Transform { get; init; } = new(new SceneVec3(1.8f, 2.4f, 1.8f));

    [JsonPropertyName("color")]
    public SceneColor Color { get; init; } = new(1.0f, 0.96f, 0.90f, 1.0f);

    [JsonPropertyName("energy")]
    public float Energy { get; init; } = 2.5f;

    [JsonPropertyName("range")]
    public float Range { get; init; } = 12.0f;

    [JsonPropertyName("attenuation")]
    public float Attenuation { get; init; } = 1.0f;

    [JsonPropertyName("cast_shadows")]
    public bool CastShadows { get; init; } = true;

    [JsonPropertyName("shadow_radius")]
    public float ShadowRadius { get; init; } = 0.15f;

    /// <summary>
    /// Half-angle of the spotlight cone in degrees (matching Godot <c>SpotLight3D.SpotAngle</c>).
    /// </summary>
    [JsonPropertyName("spot_angle_degrees")]
    public float SpotAngleDegrees { get; init; } = 38.0f;

    [JsonPropertyName("spot_attenuation")]
    public float SpotAttenuation { get; init; } = 1.25f;

    /// <summary>
    /// Horizontal width of an <see cref="SceneLightKind.Area"/> softbox emitter in meters.
    /// </summary>
    [JsonPropertyName("area_width")]
    public float AreaWidth { get; init; } = 1.5f;

    /// <summary>
    /// Vertical height of an <see cref="SceneLightKind.Area"/> softbox emitter in meters.
    /// </summary>
    [JsonPropertyName("area_height")]
    public float AreaHeight { get; init; } = 1.0f;

    /// <summary>
    /// Optional audio-reactive energy modulation binding (waveform RMS/Peak or beat pulse).
    /// </summary>
    [JsonPropertyName("audio_reactive")]
    public AudioReactiveBinding? AudioReactive { get; init; }

    /// <summary>
    /// Optional instantaneous world-transform cues (Move / Rotate) applied at explicit timestamps.
    /// </summary>
    [JsonPropertyName("transform_cues")]
    public IReadOnlyList<SceneTransformCue> TransformCues { get; init; } = [];

    /// <summary>
    /// Optional timed cues smoothly animating color, energy, enabled state, shadows, range, or spot angle.
    /// </summary>
    [JsonPropertyName("cues")]
    public IReadOnlyList<SceneLightCue> Cues { get; init; } = [];

    public static SceneLight CreatePreset(
        string lightId,
        SceneLightKind kind,
        SceneVec3? position = null,
        string? displayName = null)
    {
        return kind switch
        {
            SceneLightKind.Spot => new SceneLight
            {
                LightId = lightId,
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? "Studio Spotlight" : displayName.Trim(),
                Kind = SceneLightKind.Spot,
                Transform = new SceneTransform(
                    position ?? new SceneVec3(2.2f, 3.1f, 2.4f),
                    yawDegrees: 42f,
                    scale: 1f,
                    pitchDegrees: -38f,
                    rollDegrees: 0f),
                Color = new SceneColor(1.0f, 0.94f, 0.86f, 1.0f),
                Energy = 4.5f,
                Range = 16.0f,
                CastShadows = true,
                ShadowRadius = 0.12f,
                SpotAngleDegrees = 36f,
                SpotAttenuation = 1.3f
            },
            SceneLightKind.Area => new SceneLight
            {
                LightId = lightId,
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? "Softbox Area Light" : displayName.Trim(),
                Kind = SceneLightKind.Area,
                Transform = new SceneTransform(
                    position ?? new SceneVec3(-2.4f, 2.5f, 2.0f),
                    yawDegrees: -48f,
                    scale: 1f,
                    pitchDegrees: -24f,
                    rollDegrees: 0f),
                Color = new SceneColor(0.92f, 0.96f, 1.0f, 1.0f),
                Energy = 3.2f,
                Range = 14.0f,
                CastShadows = true,
                ShadowRadius = 0.45f,
                SpotAngleDegrees = 74f,
                SpotAttenuation = 0.85f,
                AreaWidth = 1.6f,
                AreaHeight = 1.0f
            },
            _ => new SceneLight
            {
                LightId = lightId,
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? "Point Light" : displayName.Trim(),
                Kind = SceneLightKind.Point,
                Transform = new SceneTransform(position ?? new SceneVec3(1.6f, 2.2f, 1.6f)),
                Color = new SceneColor(1.0f, 0.92f, 0.80f, 1.0f),
                Energy = 2.4f,
                Range = 10.0f,
                CastShadows = true,
                ShadowRadius = 0.15f
            }
        };
    }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(LightId))
            errors.Add("SceneLight light_id must not be empty.");
        if (string.IsNullOrWhiteSpace(DisplayName))
            errors.Add($"SceneLight '{LightId}' display_name must not be empty.");
        if (!float.IsFinite(Energy) || Energy < 0f || Energy > 500f)
            errors.Add($"SceneLight '{LightId}' energy must be in [0, 500].");
        if (!float.IsFinite(Range) || Range <= 0.1f || Range > 500f)
            errors.Add($"SceneLight '{LightId}' range must be in (0.1, 500].");
        if (!float.IsFinite(Attenuation) || Attenuation < 0.05f || Attenuation > 8f)
            errors.Add($"SceneLight '{LightId}' attenuation must be in [0.05, 8].");
        if (!float.IsFinite(ShadowRadius) || ShadowRadius < 0f || ShadowRadius > 10f)
            errors.Add($"SceneLight '{LightId}' shadow_radius must be in [0, 10].");
        if (!float.IsFinite(SpotAngleDegrees) || SpotAngleDegrees < 2f || SpotAngleDegrees > 89f)
            errors.Add($"SceneLight '{LightId}' spot_angle_degrees must be in [2, 89].");
        if (!float.IsFinite(AreaWidth) || AreaWidth <= 0.05f || AreaWidth > 50f)
            errors.Add($"SceneLight '{LightId}' area_width must be in (0.05, 50].");
        if (!float.IsFinite(AreaHeight) || AreaHeight <= 0.05f || AreaHeight > 50f)
            errors.Add($"SceneLight '{LightId}' area_height must be in (0.05, 50].");

        if (Cues is { Count: > 0 })
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var cue in Cues)
            {
                if (!string.IsNullOrWhiteSpace(cue.CueId) && !seen.Add(cue.CueId))
                    errors.Add($"SceneLight '{LightId}' contains duplicate cue_id '{cue.CueId}'.");
                errors.AddRange(cue.Validate(LightId));
            }
        }

        if (TransformCues is { Count: > 0 })
        {
            foreach (var tc in TransformCues)
                errors.AddRange(tc.Validate($"SceneLight '{LightId}'"));
        }

        return errors;
    }
}

/// <summary>
/// Deterministic per-light snapshot evaluated at explicit timeline timestamp <c>t</c>.
/// </summary>
public sealed record EvaluatedSceneLightState
{
    public required string LightId { get; init; }
    public required string DisplayName { get; init; }
    public required SceneLightKind Kind { get; init; }
    public required SceneTransform WorldTransform { get; init; }
    public required bool Enabled { get; init; }
    public required SceneColor Color { get; init; }
    public required float Energy { get; init; }
    public required float Range { get; init; }
    public required float Attenuation { get; init; }
    public required bool CastShadows { get; init; }
    public required float ShadowRadius { get; init; }
    public required float SpotAngleDegrees { get; init; }
    public required float SpotAttenuation { get; init; }
    public required float AreaWidth { get; init; }
    public required float AreaHeight { get; init; }
}

/// <summary>
/// Pure-C# deterministic evaluator for <see cref="SceneLight"/> keyframes (<see cref="SceneLight.Cues"/>)
/// and <see cref="SceneLight.TransformCues"/>.
/// </summary>
public static class SceneLightEvaluator
{
    public static EvaluatedSceneLightState EvaluateAtTime(
        SceneLight light,
        float sceneTimeSeconds,
        AudioWaveformData? audioWaveform = null,
        IReadOnlyList<float>? beatTimesSeconds = null)
    {
        ArgumentNullException.ThrowIfNull(light);

        var transform = TransformCueEvaluator.EvaluateStaticTransform(
            light.Transform,
            light.TransformCues,
            sceneTimeSeconds);

        var enabled = light.Enabled;
        var color = light.Color;
        var energy = MathF.Max(0f, light.Energy);
        var castShadows = light.CastShadows;
        var range = Math.Clamp(light.Range, 0.1f, 500f);
        var spotAngle = Math.Clamp(light.SpotAngleDegrees, 2f, 89f);

        if (light.Cues is { Count: > 0 })
        {
            var ordered = OrderCues(light.Cues);
            for (var i = 0; i < ordered.Count; i++)
            {
                var cue = ordered[i];
                if (sceneTimeSeconds < cue.StartTime - 1e-5f)
                    break;

                var targetEnabled = cue.Enabled ?? enabled;
                var targetColor = cue.Color ?? color;
                var targetEnergy = cue.Energy is float ce ? MathF.Max(0f, ce) : energy;
                var targetShadows = cue.CastShadows ?? castShadows;
                var targetRange = cue.Range is float cr ? Math.Clamp(cr, 0.1f, 500f) : range;
                var targetSpotAngle = cue.SpotAngleDegrees is float ca ? Math.Clamp(ca, 2f, 89f) : spotAngle;

                if (cue.TransitionSeconds <= 1e-5f || sceneTimeSeconds >= cue.StartTime + cue.TransitionSeconds)
                {
                    enabled = targetEnabled;
                    color = targetColor;
                    energy = targetEnergy;
                    castShadows = targetShadows;
                    range = targetRange;
                    spotAngle = targetSpotAngle;
                }
                else
                {
                    var rawT = Math.Clamp((sceneTimeSeconds - cue.StartTime) / cue.TransitionSeconds, 0f, 1f);
                    var alpha = TimelineMath.EvaluateCurve(KeyframeInterpolation.SmoothStep, rawT);

                    // Smoothly fade energy to/from 0 when transitioning Enabled state.
                    var startEffEnergy = enabled ? energy : 0f;
                    var endEffEnergy = targetEnabled ? targetEnergy : 0f;

                    enabled = enabled || targetEnabled;
                    color = SceneColor.Lerp(color, targetColor, alpha);
                    energy = TimelineMath.LerpScalar(startEffEnergy, endEffEnergy, alpha);
                    castShadows = alpha >= 0.5f ? targetShadows : castShadows;
                    range = TimelineMath.LerpScalar(range, targetRange, alpha);
                    spotAngle = TimelineMath.LerpScalar(spotAngle, targetSpotAngle, alpha);
                }
            }
        }

        if (light.AudioReactive is { Enabled: true } reactive &&
            (audioWaveform is not null || (beatTimesSeconds is not null && beatTimesSeconds.Count > 0)))
        {
            var reactiveBoost = AudioReactiveEvaluator.EvaluateOutput(
                audioWaveform,
                sceneTimeSeconds,
                reactive,
                beatTimesSeconds);
            energy = MathF.Max(0f, energy + reactiveBoost);
        }

        return new EvaluatedSceneLightState
        {
            LightId = light.LightId,
            DisplayName = light.DisplayName,
            Kind = light.Kind,
            WorldTransform = transform,
            Enabled = enabled && energy > 1e-5f,
            Color = color,
            Energy = energy,
            Range = range,
            Attenuation = Math.Clamp(light.Attenuation, 0.05f, 8f),
            CastShadows = castShadows,
            ShadowRadius = Math.Clamp(light.ShadowRadius, 0f, 10f),
            SpotAngleDegrees = spotAngle,
            SpotAttenuation = Math.Clamp(light.SpotAttenuation, 0.1f, 8f),
            AreaWidth = Math.Clamp(light.AreaWidth, 0.05f, 50f),
            AreaHeight = Math.Clamp(light.AreaHeight, 0.05f, 50f)
        };
    }

    public static IReadOnlyList<SceneLightCue> OrderCues(IReadOnlyList<SceneLightCue>? cues)
    {
        if (cues is null || cues.Count == 0)
            return [];
        if (cues.Count == 1)
            return cues;

        return cues
            .OrderBy(c => c.StartTime)
            .ThenBy(c => c.CueId, StringComparer.Ordinal)
            .ToArray();
    }

    public static string AllocateLightId(IReadOnlyList<SceneLight>? existing)
    {
        var n = (existing?.Count ?? 0) + 1;
        while (existing is not null && existing.Any(l => string.Equals(l.LightId, $"light_{n}", StringComparison.Ordinal)))
            n++;
        return $"light_{n}";
    }

    public static string AllocateCueId(IReadOnlyList<SceneLightCue>? existing)
    {
        var n = (existing?.Count ?? 0) + 1;
        while (existing is not null && existing.Any(c => string.Equals(c.CueId, $"lcue_{n}", StringComparison.Ordinal)))
            n++;
        return $"lcue_{n}";
    }
}
