using System;
using System.Numerics;
using System.Text.Json.Serialization;

namespace ModularRender.Core.Timeline;

/// <summary>
/// Interpolation curve applied between adjacent timeline keyframes.
/// </summary>
public enum KeyframeInterpolation
{
    Hold,
    Linear,
    SmoothStep
}

/// <summary>
/// Horizontal composition framing bias used by Director Assist smart camera presets.
/// </summary>
public enum FramingRuleOfThirds
{
    Center,
    LeftThird,
    RightThird
}

/// <summary>
/// Engine-agnostic 2D vector for serializable framing offsets and parameters.
/// </summary>
public readonly record struct SceneVec2(
    [property: JsonPropertyName("x")] float X,
    [property: JsonPropertyName("y")] float Y)
{
    public static SceneVec2 Zero => new(0f, 0f);

    public static SceneVec2 Lerp(SceneVec2 a, SceneVec2 b, float t)
    {
        var clamped = Math.Clamp(t, 0f, 1f);
        return new SceneVec2(
            a.X + ((b.X - a.X) * clamped),
            a.Y + ((b.Y - a.Y) * clamped));
    }

    public Vector2 ToNumerics() => new(X, Y);

    public static SceneVec2 FromNumerics(Vector2 v) => new(v.X, v.Y);
}

/// <summary>
/// Engine-agnostic right-handed Y-up 3D vector for serializable positions and targets.
/// </summary>
public readonly record struct SceneVec3(
    [property: JsonPropertyName("x")] float X,
    [property: JsonPropertyName("y")] float Y,
    [property: JsonPropertyName("z")] float Z)
{
    public static SceneVec3 Zero => new(0f, 0f, 0f);
    public static SceneVec3 One => new(1f, 1f, 1f);
    public static SceneVec3 Up => new(0f, 1f, 0f);

    public float Length => MathF.Sqrt((X * X) + (Y * Y) + (Z * Z));

    public SceneVec3 Normalized()
    {
        var len = Length;
        return len > 1e-6f
            ? new SceneVec3(X / len, Y / len, Z / len)
            : Zero;
    }

    public static SceneVec3 Cross(SceneVec3 a, SceneVec3 b) => new(
        (a.Y * b.Z) - (a.Z * b.Y),
        (a.Z * b.X) - (a.X * b.Z),
        (a.X * b.Y) - (a.Y * b.X));

    public static float Distance(SceneVec3 a, SceneVec3 b) => (a - b).Length;

    public static SceneVec3 Lerp(SceneVec3 a, SceneVec3 b, float t)
    {
        var clamped = Math.Clamp(t, 0f, 1f);
        return new SceneVec3(
            a.X + ((b.X - a.X) * clamped),
            a.Y + ((b.Y - a.Y) * clamped),
            a.Z + ((b.Z - a.Z) * clamped));
    }

    public Vector3 ToNumerics() => new(X, Y, Z);

    public static SceneVec3 FromNumerics(Vector3 v) => new(v.X, v.Y, v.Z);

    public static SceneVec3 operator +(SceneVec3 a, SceneVec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    public static SceneVec3 operator -(SceneVec3 a, SceneVec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    public static SceneVec3 operator *(SceneVec3 v, float scalar) => new(v.X * scalar, v.Y * scalar, v.Z * scalar);

    public static SceneVec3 operator *(float scalar, SceneVec3 v) => new(v.X * scalar, v.Y * scalar, v.Z * scalar);
}

/// <summary>
/// Engine-agnostic RGBA color for lighting, sky, and Lookbook studio presets.
/// </summary>
public readonly record struct SceneColor(
    [property: JsonPropertyName("r")] float R,
    [property: JsonPropertyName("g")] float G,
    [property: JsonPropertyName("b")] float B,
    [property: JsonPropertyName("a")] float A = 1f)
{
    public static SceneColor White => new(1f, 1f, 1f, 1f);
    public static SceneColor Black => new(0f, 0f, 0f, 1f);

    public static SceneColor Lerp(SceneColor a, SceneColor b, float t)
    {
        var clamped = Math.Clamp(t, 0f, 1f);
        return new SceneColor(
            a.R + ((b.R - a.R) * clamped),
            a.G + ((b.G - a.G) * clamped),
            a.B + ((b.B - a.B) * clamped),
            a.A + ((b.A - a.A) * clamped));
    }
}

/// <summary>
/// Engine-agnostic 3D placement (position, YXZ Euler rotation in degrees: pitch/yaw/roll, and uniform scale).
/// At zero rotation, forward points along <c>+Z</c> in right-handed Y-up space.
/// Rotation order matches Godot's <c>EulerOrder.Yxz</c> and <c>Quaternion.CreateFromYawPitchRoll</c>
/// (<c>R = R_y(yaw) * R_x(pitch) * R_z(roll)</c>).
/// </summary>
public readonly record struct SceneTransform
{
    public SceneTransform()
    {
        Position = SceneVec3.Zero;
        PitchDegrees = 0f;
        YawDegrees = 0f;
        RollDegrees = 0f;
        Scale = 1f;
    }

    [JsonConstructor]
    public SceneTransform(
        SceneVec3 position,
        float yawDegrees = 0f,
        float scale = 1f,
        float pitchDegrees = 0f,
        float rollDegrees = 0f)
    {
        Position = position;
        PitchDegrees = pitchDegrees;
        YawDegrees = yawDegrees;
        RollDegrees = rollDegrees;
        Scale = scale;
    }

    [JsonPropertyName("position")]
    public SceneVec3 Position { get; init; } = SceneVec3.Zero;

    [JsonPropertyName("pitch_degrees")]
    public float PitchDegrees { get; init; }

    [JsonPropertyName("yaw_degrees")]
    public float YawDegrees { get; init; }

    [JsonPropertyName("roll_degrees")]
    public float RollDegrees { get; init; }

    [JsonPropertyName("scale")]
    public float Scale { get; init; } = 1f;

    public static SceneTransform Identity => new(SceneVec3.Zero, 0f, 1f, 0f, 0f);

    /// <summary>
    /// Full 3D rotation quaternion in right-handed Y-up space (<c>R_y(yaw) * R_x(pitch) * R_z(roll)</c>).
    /// </summary>
    public Quaternion GetRotationQuaternion()
    {
        const float DegToRad = MathF.PI / 180f;
        var pitch = float.IsFinite(PitchDegrees) ? PitchDegrees * DegToRad : 0f;
        var yaw = float.IsFinite(YawDegrees) ? YawDegrees * DegToRad : 0f;
        var roll = float.IsFinite(RollDegrees) ? RollDegrees * DegToRad : 0f;
        return Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(yaw, pitch, roll));
    }

    /// <summary>
    /// Decomposes a right-handed rotation quaternion into YXZ Euler degrees
    /// (<c>PitchDegrees</c>, <c>YawDegrees</c>, <c>RollDegrees</c>) matching Godot's <c>Basis.GetEuler(EulerOrder.Yxz)</c>.
    /// </summary>
    public static (float PitchDegrees, float YawDegrees, float RollDegrees) ToEulerYxzDegrees(Quaternion rotation)
    {
        const float RadToDeg = 180f / MathF.PI;
        var q = Quaternion.Normalize(rotation);
        var m = Matrix4x4.CreateFromQuaternion(q);

        // System.Numerics Matrix4x4 uses row-vector convention (transpose of column-vector R_y * R_x * R_z):
        // M32 = -sin(pitch), M31 = sin(yaw)*cos(pitch), M33 = cos(yaw)*cos(pitch),
        // M12 = cos(pitch)*sin(roll), M22 = cos(pitch)*cos(roll).
        var sinPitch = Math.Clamp(-m.M32, -1f, 1f);
        var pitchRad = MathF.Asin(sinPitch);

        float yawRad;
        float rollRad;
        if (MathF.Abs(sinPitch) < 0.99999f)
        {
            yawRad = MathF.Atan2(m.M31, m.M33);
            rollRad = MathF.Atan2(m.M12, m.M22);
        }
        else
        {
            yawRad = MathF.Atan2(-m.M13, m.M11);
            rollRad = 0f;
        }

        return (
            NormalizeDegrees(pitchRad * RadToDeg),
            NormalizeDegrees(yawRad * RadToDeg),
            NormalizeDegrees(rollRad * RadToDeg));
    }

    /// <summary>
    /// Creates a <see cref="SceneTransform"/> from position, full 3D rotation quaternion, and scale.
    /// </summary>
    public static SceneTransform FromRotationQuaternion(SceneVec3 position, Quaternion rotation, float scale = 1f)
    {
        var (pitch, yaw, roll) = ToEulerYxzDegrees(rotation);
        return new SceneTransform(position, yaw, scale, pitch, roll);
    }

    /// <summary>
    /// Unit horizontal forward vector (<c>+Z</c> when <see cref="YawDegrees"/> is <c>0</c>).
    /// </summary>
    public SceneVec3 GetForwardVector()
    {
        var rad = YawDegrees * (MathF.PI / 180f);
        return new SceneVec3(MathF.Sin(rad), 0f, MathF.Cos(rad));
    }

    /// <summary>
    /// Unit horizontal axis rotated +90 degrees around +Y from <see cref="GetForwardVector"/>.
    /// </summary>
    public SceneVec3 GetLateralVector()
    {
        var rad = YawDegrees * (MathF.PI / 180f);
        return new SceneVec3(MathF.Cos(rad), 0f, -MathF.Sin(rad));
    }

    private static float NormalizeDegrees(float deg)
    {
        var n = ((deg % 360f) + 540f) % 360f - 180f;
        return MathF.Abs(n) < 1e-4f ? 0f : n;
    }
}

/// <summary>
/// Shared math utilities for timeline keyframe curves and angles.
/// </summary>
public static class TimelineMath
{
    public static float EvaluateCurve(KeyframeInterpolation mode, float t)
    {
        var clamped = Math.Clamp(t, 0f, 1f);
        return mode switch
        {
            KeyframeInterpolation.Hold => clamped >= 1f ? 1f : 0f,
            KeyframeInterpolation.SmoothStep => clamped * clamped * (3f - (2f * clamped)),
            _ => clamped
        };
    }

    public static float LerpScalar(float a, float b, float t)
    {
        var clamped = Math.Clamp(t, 0f, 1f);
        return a + ((b - a) * clamped);
    }

    public static float LerpAngleDegrees(float aDegrees, float bDegrees, float t)
    {
        var clamped = Math.Clamp(t, 0f, 1f);
        var delta = ((bDegrees - aDegrees) % 360f + 540f) % 360f - 180f;
        return aDegrees + (delta * clamped);
    }
}
