using System;
using System.Globalization;
using System.Text.Json.Serialization;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Animations;

/// <summary>
/// Travel direction preset controlling how <see cref="MotionMode.RootMotion"/> locomotion clips
/// (such as walk, jog, or run) translate a character in 3D space.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LocomotionTravelDirection
{
    [JsonStringEnumMemberName("forward")]
    Forward = 0,

    [JsonStringEnumMemberName("up_slope")]
    UpSlope = 1,

    [JsonStringEnumMemberName("down_slope")]
    DownSlope = 2,

    [JsonStringEnumMemberName("straight_up")]
    StraightUp = 3,

    [JsonStringEnumMemberName("straight_down")]
    StraightDown = 4,

    [JsonStringEnumMemberName("backward")]
    Backward = 5,

    [JsonStringEnumMemberName("custom_slope")]
    CustomSlope = 6
}

/// <summary>
/// Pure-C# math helpers for directional locomotion (up/down slopes, stairs, vertical ascent/descent,
/// backward/diagonal travel, and optional body pitch alignment along the travel slope).
/// </summary>
public static class LocomotionTravelHelper
{
    public const float DefaultUpSlopePitchDegrees = 30.0f;
    public const float DefaultDownSlopePitchDegrees = -30.0f;

    /// <summary>
    /// Resolves effective elevation pitch angle (in <c>[-90, +90]</c>, positive = up, negative = down)
    /// and horizontal heading offset (in <c>[-180, +180]</c>, relative to character facing yaw).
    /// </summary>
    public static (float PitchDegrees, float YawOffsetDegrees) ResolveEffectiveAngles(
        LocomotionTravelDirection direction,
        float? pitchOverrideDegrees,
        float? yawOffsetOverrideDegrees)
    {
        var yawOverride = yawOffsetOverrideDegrees is float y && float.IsFinite(y)
            ? NormalizeDegrees(y)
            : 0f;

        float rawPitch;
        float rawYawOffset;
        switch (direction)
        {
            case LocomotionTravelDirection.UpSlope:
                rawPitch = pitchOverrideDegrees is float up && float.IsFinite(up) ? up : DefaultUpSlopePitchDegrees;
                rawYawOffset = yawOverride;
                break;

            case LocomotionTravelDirection.DownSlope:
                rawPitch = pitchOverrideDegrees is float dn && float.IsFinite(dn) ? dn : DefaultDownSlopePitchDegrees;
                rawYawOffset = yawOverride;
                break;

            case LocomotionTravelDirection.StraightUp:
                rawPitch = 90.0f;
                rawYawOffset = 0f;
                break;

            case LocomotionTravelDirection.StraightDown:
                rawPitch = -90.0f;
                rawYawOffset = 0f;
                break;

            case LocomotionTravelDirection.Backward:
                rawPitch = pitchOverrideDegrees is float bp && float.IsFinite(bp) ? bp : 0f;
                rawYawOffset = NormalizeDegrees(180.0f + yawOverride);
                break;

            case LocomotionTravelDirection.CustomSlope:
                rawPitch = pitchOverrideDegrees is float cp && float.IsFinite(cp) ? cp : 0f;
                rawYawOffset = yawOverride;
                break;

            default: // Forward
                rawPitch = pitchOverrideDegrees is float fp && float.IsFinite(fp) ? fp : 0f;
                rawYawOffset = yawOverride;
                break;
        }

        var clampedPitch = Math.Clamp(rawPitch, -90.0f, 90.0f);
        if (MathF.Abs(clampedPitch) < 1e-4f)
            clampedPitch = 0f;
        if (MathF.Abs(rawYawOffset) < 1e-4f)
            rawYawOffset = 0f;

        return (clampedPitch, rawYawOffset);
    }

    /// <summary>
    /// Computes the unit 3D world travel direction vector for a character facing
    /// <paramref name="characterYawDegrees"/> moving along (<paramref name="travelPitchDegrees"/>,
    /// <paramref name="travelYawOffsetDegrees"/>).
    /// Bit-identical to <see cref="SceneTransform.GetForwardVector"/> when both angles are <c>0</c>.
    /// </summary>
    public static SceneVec3 ComputeWorldTravelDirection(
        float characterYawDegrees,
        float travelPitchDegrees,
        float travelYawOffsetDegrees)
    {
        var baseYaw = float.IsFinite(characterYawDegrees) ? characterYawDegrees : 0f;
        var pitch = Math.Clamp(float.IsFinite(travelPitchDegrees) ? travelPitchDegrees : 0f, -90f, 90f);
        var yawOff = float.IsFinite(travelYawOffsetDegrees) ? travelYawOffsetDegrees : 0f;

        const float DegToRad = MathF.PI / 180f;
        var worldYawRad = (baseYaw + yawOff) * DegToRad;
        if (MathF.Abs(pitch) < 1e-5f)
            return new SceneVec3(MathF.Sin(worldYawRad), 0f, MathF.Cos(worldYawRad));

        if (pitch >= 89.999f)
            return new SceneVec3(0f, 1f, 0f);
        if (pitch <= -89.999f)
            return new SceneVec3(0f, -1f, 0f);

        var pitchRad = pitch * DegToRad;
        var cosP = MathF.Cos(pitchRad);
        var sinP = MathF.Sin(pitchRad);
        return new SceneVec3(
            MathF.Sin(worldYawRad) * cosP,
            sinP,
            MathF.Cos(worldYawRad) * cosP);
    }

    /// <summary>
    /// Computes the Euler pitch offset (in Godot YXZ right-handed degrees, where pitching down is +X)
    /// when <paramref name="alignPitchToTravel"/> is enabled.
    /// </summary>
    public static float ComputeSlopeBodyPitchDeltaDegrees(float travelPitchDegrees, bool alignPitchToTravel)
    {
        if (!alignPitchToTravel || !float.IsFinite(travelPitchDegrees) || MathF.Abs(travelPitchDegrees) < 1e-4f)
            return 0f;

        return Math.Clamp(-travelPitchDegrees, -85.0f, 85.0f);
    }

    /// <summary>
    /// Formats a concise node-card badge summarizing non-default travel direction settings,
    /// or <see langword="null"/> when using standard flat forward locomotion.
    /// </summary>
    public static string? FormatShortBadge(
        LocomotionTravelDirection direction,
        float? pitchOverrideDegrees,
        float? yawOffsetOverrideDegrees)
    {
        var (pitch, yawOff) = ResolveEffectiveAngles(direction, pitchOverrideDegrees, yawOffsetOverrideDegrees);
        if (direction == LocomotionTravelDirection.Forward && MathF.Abs(pitch) < 0.05f && MathF.Abs(yawOff) < 0.05f)
            return null;

        if (direction == LocomotionTravelDirection.StraightUp)
            return "Up +90°";
        if (direction == LocomotionTravelDirection.StraightDown)
            return "Down -90°";

        var pitchTag = MathF.Abs(pitch) >= 0.05f
            ? string.Create(CultureInfo.InvariantCulture, $"{(pitch > 0f ? "Up +" : "Down ")}{pitch:0.#}°")
            : null;
        var yawTag = MathF.Abs(yawOff) >= 0.05f
            ? (MathF.Abs(MathF.Abs(yawOff) - 180f) < 0.5f
                ? "Back"
                : string.Create(CultureInfo.InvariantCulture, $"Dir {yawOff:+0.#;-0.#;0}°"))
            : null;

        if (pitchTag is not null && yawTag is not null)
            return $"{pitchTag} · {yawTag}";
        return pitchTag ?? yawTag;
    }

    private static float NormalizeDegrees(float degrees)
    {
        var d = ((degrees % 360f) + 540f) % 360f - 180f;
        return MathF.Abs(d) < 1e-4f ? 0f : d;
    }
}
