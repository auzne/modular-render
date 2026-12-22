using System;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;

namespace ModularRender.Core.Timeline;

/// <summary>
/// Resolved 3D world placement computed from a 2D viewport cursor raycast.
/// </summary>
public readonly record struct ViewportPlacementResult(
    SceneVec3 GroundPosition,
    float FacingCameraYawDegrees,
    bool HitGroundPlane);

/// <summary>
/// Pure-C# ray-to-ground placement solver for spawning characters, props, lights, VFX emitters,
/// and sceneries directly at the 3D viewport cursor location.
/// </summary>
public static class ViewportPlacementSolver
{
    public const float DefaultFallbackDistance = 4.0f;
    public const float DefaultMaxGroundDistance = 120.0f;

    public static ViewportPlacementResult ResolvePlacement(
        SceneVec3 rayOrigin,
        SceneVec3 rayDirection,
        SceneVec3 cameraPosition,
        float fallbackDistance = DefaultFallbackDistance,
        float groundY = 0.0f,
        float maxGroundDistance = DefaultMaxGroundDistance)
    {
        var dx = float.IsFinite(rayDirection.X) ? rayDirection.X : 0f;
        var dy = float.IsFinite(rayDirection.Y) ? rayDirection.Y : 0f;
        var dz = float.IsFinite(rayDirection.Z) ? rayDirection.Z : -1f;
        var lenSq = (dx * dx) + (dy * dy) + (dz * dz);
        if (lenSq < 1e-8f)
        {
            dx = 0f;
            dy = 0f;
            dz = -1f;
        }
        else
        {
            var invLen = 1f / MathF.Sqrt(lenSq);
            dx *= invLen;
            dy *= invLen;
            dz *= invLen;
        }

        var ox = float.IsFinite(rayOrigin.X) ? rayOrigin.X : 0f;
        var oy = float.IsFinite(rayOrigin.Y) ? rayOrigin.Y : 0f;
        var oz = float.IsFinite(rayOrigin.Z) ? rayOrigin.Z : 0f;
        var planeY = float.IsFinite(groundY) ? groundY : 0f;
        var maxDist = float.IsFinite(maxGroundDistance) ? Math.Clamp(maxGroundDistance, 1f, 1000f) : DefaultMaxGroundDistance;
        var fallbackDist = float.IsFinite(fallbackDistance) ? Math.Clamp(fallbackDistance, 1f, 30f) : DefaultFallbackDistance;

        var hitGround = false;
        float hitX;
        float hitZ;

        if (MathF.Abs(dy) > 1e-4f)
        {
            var t = (planeY - oy) / dy;
            if (t > 0.05f && t <= maxDist)
            {
                hitX = ox + (dx * t);
                hitZ = oz + (dz * t);
                hitGround = true;
            }
            else
            {
                hitX = ox + (dx * fallbackDist);
                hitZ = oz + (dz * fallbackDist);
            }
        }
        else
        {
            hitX = ox + (dx * fallbackDist);
            hitZ = oz + (dz * fallbackDist);
        }

        var groundPos = new SceneVec3(
            RoundMeters(hitX),
            RoundMeters(planeY),
            RoundMeters(hitZ));

        var camX = float.IsFinite(cameraPosition.X) ? cameraPosition.X : 0f;
        var camZ = float.IsFinite(cameraPosition.Z) ? cameraPosition.Z : 0f;
        var toCamX = camX - groundPos.X;
        var toCamZ = camZ - groundPos.Z;
        var facingYaw = (toCamX * toCamX) + (toCamZ * toCamZ) > 1e-4f
            ? NormalizeYawDegrees(MathF.Round(MathF.Atan2(toCamX, toCamZ) * (180f / MathF.PI)))
            : 0f;

        return new ViewportPlacementResult(groundPos, facingYaw, hitGround);
    }

    public static SceneVec3 ResolveLightPosition(SceneVec3 groundPosition, SceneLightKind kind)
    {
        var heightOffset = kind == SceneLightKind.Point ? 2.1f : 2.8f;
        return new SceneVec3(
            RoundMeters(groundPosition.X),
            RoundMeters(groundPosition.Y + heightOffset),
            RoundMeters(groundPosition.Z));
    }

    public static SceneVec3 ResolveParticlePosition(SceneVec3 groundPosition, ParticleVfxPreset preset)
    {
        var heightOffset = preset == ParticleVfxPreset.Sparks ? 0.2f : 0f;
        return new SceneVec3(
            RoundMeters(groundPosition.X),
            RoundMeters(groundPosition.Y + heightOffset),
            RoundMeters(groundPosition.Z));
    }

    private static float RoundMeters(float value)
    {
        var rounded = MathF.Round(value, 2);
        return MathF.Abs(rounded) < 1e-5f ? 0f : rounded;
    }

    private static float NormalizeYawDegrees(float degrees)
    {
        var d = degrees % 360f;
        if (d > 180f) d -= 360f;
        if (d < -180f) d += 360f;
        return MathF.Abs(d) < 1e-5f ? 0f : d;
    }
}
