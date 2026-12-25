using System.Collections.Generic;
using System.Numerics;
using ModularRender.Core.Rigging;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class FootLockingSolverTests
{
    [Fact]
    public void Bake_PinsSlidingFootDuringStanceAndClampsFloorPenetration()
    {
        // 30 frames at 30fps (1.0s): left foot is planted near y=0 with slow drift (0.08 m/s) for 0..0.5s,
        // then lifts up and steps forward. Right foot dips slightly below floor (-0.05m).
        var frames = new List<FootFramePose>();
        for (var i = 0; i < 30; i++)
        {
            var t = i / 30f;
            var left = i < 15
                ? new Vector3(0.10f + (t * 0.08f), 0.01f, 0.0f)
                : new Vector3(0.14f + ((t - 0.5f) * 1.2f), 0.25f, 0.0f);
            var right = new Vector3(-0.10f, -0.05f, 0.0f);
            frames.Add(new FootFramePose(t, left, right));
        }

        var baked = FootLockingSolver.Bake(frames, new FootLockingSettings
        {
            GroundHeight = 0f,
            LiftHeightThreshold = 0.08f,
            LockSpeedThreshold = 0.25f,
            BlendSeconds = 0.10f,
            ClampFloorPenetration = true
        });

        var early = baked.SampleAtTime(0.0f);
        var midStance = baked.SampleAtTime(0.30f);
        var inAir = baked.SampleAtTime(0.90f);

        // Left foot stays pinned at entry X=0.10 throughout stance despite input drift.
        Assert.Equal(1f, midStance.LeftLockWeight, precision: 3);
        Assert.Equal(early.LeftFootTargetPos.X, midStance.LeftFootTargetPos.X, precision: 4);

        // Once lifted high and moving fast, left foot releases cleanly.
        Assert.Equal(0f, inAir.LeftLockWeight, precision: 3);
        Assert.True(inAir.LeftFootTargetPos.Y >= 0.20f);

        // Right foot penetration below floor (y=-0.05) is clamped to y >= 0.
        Assert.True(midStance.RightFootTargetPos.Y >= 0f);

        // Explicit-time determinism: backward scrubbing returns identical values.
        Assert.Equal(midStance, baked.SampleAtTime(0.30f));
    }

    [Fact]
    public void CharacterTrack_FootLocking_RoundTripsThroughSceneProjectJson()
    {
        var project = new ModularRender.Core.Timeline.SceneProject("p_fl", "Foot Lock Scene", frameRate: 30);
        var graph = new ModularRender.Core.SceneGraph.SceneFlowGraph("g_fl");
        project.AddCharacterTrack(new ModularRender.Core.Timeline.CharacterTrack
        {
            TrackId = "char_fl",
            DisplayName = "Runner",
            GraphId = "g_fl",
            FootLocking = new FootLockingSettings
            {
                Enabled = true,
                GroundHeight = 0.05f,
                LiftHeightThreshold = 0.10f,
                LockSpeedThreshold = 0.30f
            }
        }, graph);

        var reloaded = ModularRender.Core.Timeline.SceneProject.FromJson(project.ToJson());
        var track = reloaded.CharacterTracks[0];
        Assert.NotNull(track.FootLocking);
        Assert.True(track.FootLocking!.Enabled);
        Assert.Equal(0.05f, track.FootLocking.GroundHeight, precision: 4);
        Assert.Equal(0.10f, track.FootLocking.LiftHeightThreshold, precision: 4);
    }

    [Fact]
    public void BuildIkTargets_EmitsLockedStanceAndSwingFloorClampTargetsWithForwardKneePole()
    {
        var settings = new FootLockingSettings
        {
            Enabled = true,
            GroundHeight = 0.0f,
            FootSoleOffset = 0.09f,
            ClampFloorPenetration = true
        };

        var evaluated = new EvaluatedFootLock(
            LeftFootTargetPos: new Vector3(0.12f, 0.09f, 0.25f),
            LeftLockWeight: 1.0f,
            RightFootTargetPos: new Vector3(-0.12f, 0.09f, 0.40f),
            RightLockWeight: 0.0f);

        var targets = new List<ModularRender.Core.Abstractions.ContactIkTarget>(2);
        var count = FootLockingSolver.BuildIkTargets(
            evaluated,
            currentLeftFootWorld: new Vector3(0.16f, 0.095f, 0.30f),
            currentRightFootWorld: new Vector3(-0.12f, 0.02f, 0.40f), // Penetrating below floorY (0.09m) during swing!
            characterForwardWorld: Vector3.UnitZ,
            settings,
            targets,
            leftKneeBendHintWorld: new Vector3(0.1f, 0f, 1.0f),
            rightKneeBendHintWorld: new Vector3(0f, 0f, -1.0f)); // Backward hint must be ignored!

        Assert.Equal(2, count);
        Assert.Equal(ModularRender.Core.Abstractions.ContactIkLimb.LeftFoot, targets[0].Limb);
        Assert.Equal(1.0f, targets[0].Weight, precision: 4);
        Assert.Equal(0.12f, targets[0].WorldTarget.X, precision: 4);
        Assert.True(targets[0].PoleDirectionWorld.Z > 0.8f);

        // Right foot was swinging below floorY -> floor clamp target emitted at Y = 0.09f with forward pole.
        Assert.Equal(ModularRender.Core.Abstractions.ContactIkLimb.RightFoot, targets[1].Limb);
        Assert.Equal(1.0f, targets[1].Weight, precision: 4);
        Assert.Equal(0.09f, targets[1].WorldTarget.Y, precision: 4);
        Assert.Equal(-0.12f, targets[1].WorldTarget.X, precision: 4);
        Assert.Equal(Vector3.UnitZ, targets[1].PoleDirectionWorld);

        // Swing foot well above floor emits no IK target.
        var noClampCount = FootLockingSolver.BuildIkTargets(
            new EvaluatedFootLock(Vector3.Zero, 0f, Vector3.Zero, 0f),
            currentLeftFootWorld: new Vector3(0.1f, 0.30f, 0f),
            currentRightFootWorld: new Vector3(-0.1f, 0.25f, 0f),
            characterForwardWorld: Vector3.UnitZ,
            settings,
            targets);
        Assert.Equal(0, noClampCount);

        // Fingerprint changes deterministically when settings change.
        Assert.NotEqual(
            settings.ComputeFingerprint(),
            (settings with { GroundHeight = 0.25f }).ComputeFingerprint());
        Assert.Equal("off", (settings with { Enabled = false }).ComputeFingerprint());
    }
}
