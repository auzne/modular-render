using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class ViewportPlacementSolverTests
{
    [Fact]
    public void ResolvePlacement_DownwardRay_HitsGroundPlaneAndFacesCamera()
    {
        var origin = new SceneVec3(0f, 2f, 4f);
        var dir = new SceneVec3(1f, -1f, -2f);

        var result = ViewportPlacementSolver.ResolvePlacement(origin, dir, cameraPosition: origin);

        Assert.True(result.HitGroundPlane);
        Assert.Equal(2f, result.GroundPosition.X, 2);
        Assert.Equal(0f, result.GroundPosition.Y, 2);
        Assert.Equal(0f, result.GroundPosition.Z, 2);
        // Camera is at (-2, +4) relative to (2, 0), so atan2(-2, 4) ≈ -27°
        Assert.InRange(result.FacingCameraYawDegrees, -28f, -26f);
    }

    [Fact]
    public void ResolvePlacement_UpwardOrHorizonRay_FallsBackToProjectedDistanceOnGround()
    {
        var origin = new SceneVec3(1f, 1.5f, 3f);
        var upwardDir = new SceneVec3(0f, 0.4f, -0.9f);

        var result = ViewportPlacementSolver.ResolvePlacement(origin, upwardDir, cameraPosition: origin, fallbackDistance: 5f);

        Assert.False(result.HitGroundPlane);
        Assert.Equal(1f, result.GroundPosition.X, 2);
        Assert.Equal(0f, result.GroundPosition.Y, 2);
        Assert.True(result.GroundPosition.Z < origin.Z);
        Assert.Equal(0f, result.FacingCameraYawDegrees, 1);
    }

    [Fact]
    public void ResolvePlacement_GrazingFarRay_FallsBackWhenBeyondMaxDistance()
    {
        var origin = new SceneVec3(0f, 2f, 0f);
        var shallowDir = new SceneVec3(0f, -0.005f, -1f);

        var result = ViewportPlacementSolver.ResolvePlacement(
            origin,
            shallowDir,
            cameraPosition: origin,
            fallbackDistance: 4f,
            maxGroundDistance: 50f);

        Assert.False(result.HitGroundPlane);
        Assert.Equal(-4f, result.GroundPosition.Z, 2);
        Assert.Equal(0f, result.GroundPosition.Y, 2);
    }

    [Fact]
    public void ResolveLightAndParticlePositions_PreserveCursorXZWithAppropriateHeights()
    {
        var ground = new SceneVec3(-1.35f, 0f, 2.45f);

        var pointPos = ViewportPlacementSolver.ResolveLightPosition(ground, SceneLightKind.Point);
        var spotPos = ViewportPlacementSolver.ResolveLightPosition(ground, SceneLightKind.Spot);
        var areaPos = ViewportPlacementSolver.ResolveLightPosition(ground, SceneLightKind.Area);

        Assert.Equal(new SceneVec3(-1.35f, 2.1f, 2.45f), pointPos);
        Assert.Equal(new SceneVec3(-1.35f, 2.8f, 2.45f), spotPos);
        Assert.Equal(new SceneVec3(-1.35f, 2.8f, 2.45f), areaPos);

        var rainPos = ViewportPlacementSolver.ResolveParticlePosition(ground, ParticleVfxPreset.Rain);
        var sparksPos = ViewportPlacementSolver.ResolveParticlePosition(ground, ParticleVfxPreset.Sparks);

        Assert.Equal(ground, rainPos);
        Assert.Equal(new SceneVec3(-1.35f, 0.2f, 2.45f), sparksPos);
    }
}
