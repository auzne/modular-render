using System;
using System.Collections.Generic;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;
using ModularRender.Core.Commands;
using ModularRender.Core.Interactions;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class PathSplineTests
{
    [Fact]
    public void ArcLengthParameterization_LinearEasingMaintainsConstantPhysicalSpeedAcrossUnevenWaypoints()
    {
        // Segment 1 is 1m long, Segment 2 is 9m long (total 10m straight along +Z).
        var spline = new MotionPathSpline
        {
            PathId = "path_const",
            StartTime = 0f,
            DurationSeconds = 5f,
            CurveKind = PathSplineCurveKind.Linear,
            Easing = PathEasingKind.Linear,
            Waypoints =
            [
                new PathSplineWaypoint { Position = new SceneVec3(0f, 0f, 0f) },
                new PathSplineWaypoint { Position = new SceneVec3(0f, 0f, 1f) },
                new PathSplineWaypoint { Position = new SceneVec3(0f, 0f, 10f) }
            ]
        };

        var totalLen = PathSplineEvaluator.ComputeTotalLength(spline);
        Assert.InRange(totalLen, 9.99f, 10.01f);

        var mid = PathSplineEvaluator.EvaluateAtTime(spline, 2.5f);
        Assert.InRange(mid.Position.Z, 4.95f, 5.05f);
        Assert.InRange(mid.DistanceMeters, 4.95f, 5.05f);
        Assert.InRange(mid.YawDegrees, -0.5f, 0.5f); // +Z forward => 0 deg yaw
    }

    [Fact]
    public void CatmullRomAndCubicBezier_PassThroughEndpointsAndAutoSmoothHandles()
    {
        var rawWaypoints = new[]
        {
            new PathSplineWaypoint { Position = new SceneVec3(0f, 0f, 0f) },
            new PathSplineWaypoint { Position = new SceneVec3(2f, 0.5f, 2f) },
            new PathSplineWaypoint { Position = new SceneVec3(4f, 0f, 0f) }
        };

        var catmull = new MotionPathSpline
        {
            PathId = "p_cat",
            DurationSeconds = 4f,
            CurveKind = PathSplineCurveKind.CatmullRom,
            Easing = PathEasingKind.EaseInOut,
            Waypoints = rawWaypoints
        };

        var bezier = catmull with
        {
            PathId = "p_bez",
            CurveKind = PathSplineCurveKind.CubicBezier,
            Waypoints = PathSplineEvaluator.ComputeAutoSmoothBezierHandles(rawWaypoints, closedLoop: false)
        };

        foreach (var sp in new[] { catmull, bezier })
        {
            var start = PathSplineEvaluator.EvaluateAtTime(sp, 0f);
            var end = PathSplineEvaluator.EvaluateAtTime(sp, 4f);
            var mid = PathSplineEvaluator.EvaluateAtTime(sp, 2f);

            Assert.True(SceneVec3.Distance(start.Position, rawWaypoints[0].Position) < 1e-3f);
            Assert.True(SceneVec3.Distance(end.Position, rawWaypoints[2].Position) < 1e-3f);
            Assert.InRange(mid.Position.X, 1.8f, 2.2f);
            Assert.True(mid.Position.Z > 1.5f);
            Assert.True(PathSplineEvaluator.ComputeTotalLength(sp) > 5.0f);
        }
    }

    [Fact]
    public void EasingAndLoopModes_EvaluateDeterministically()
    {
        var spline = new MotionPathSpline
        {
            PathId = "p_loop",
            StartTime = 1.0f,
            DurationSeconds = 2.0f,
            CurveKind = PathSplineCurveKind.Linear,
            Easing = PathEasingKind.EaseIn,
            LoopMode = PathLoopMode.PingPong,
            Waypoints =
            [
                new PathSplineWaypoint { Position = new SceneVec3(0f, 0f, 0f) },
                new PathSplineWaypoint { Position = new SceneVec3(0f, 0f, 4f) }
            ]
        };

        // At t = 2.0s (raw progress = 0.5), EaseIn (t^2) = 0.25 => z = 1.0m.
        var quarter = PathSplineEvaluator.EvaluateAtTime(spline, 2.0f);
        Assert.InRange(quarter.Position.Z, 0.95f, 1.05f);

        // At t = 3.0s (raw progress = 1.0), reaches z = 4.0m.
        var peak = PathSplineEvaluator.EvaluateAtTime(spline, 3.0f);
        Assert.InRange(peak.Position.Z, 3.95f, 4.05f);

        // At t = 5.0s (raw progress = 2.0 in PingPong), returns to z = 0.0m.
        var back = PathSplineEvaluator.EvaluateAtTime(spline, 5.0f);
        Assert.InRange(back.Position.Z, -0.05f, 0.05f);

        // Loop mode wraps back to 0 at t = 3.0s + epsilon.
        var looped = spline with { LoopMode = PathLoopMode.Loop, Easing = PathEasingKind.Linear };
        var wrapSample = PathSplineEvaluator.EvaluateAtTime(looped, 4.0f); // 1.5 cycles -> 0.5
        Assert.InRange(wrapSample.Position.Z, 1.95f, 2.05f);
    }

    [Fact]
    public void ClosedLoopSpline_ConnectsLastWaypointBackToFirstSmoothly()
    {
        var square = new MotionPathSpline
        {
            PathId = "p_closed",
            DurationSeconds = 4f,
            CurveKind = PathSplineCurveKind.CatmullRom,
            Easing = PathEasingKind.Linear,
            ClosedLoop = true,
            Waypoints =
            [
                new PathSplineWaypoint { Position = new SceneVec3(0f, 0f, 0f) },
                new PathSplineWaypoint { Position = new SceneVec3(2f, 0f, 0f) },
                new PathSplineWaypoint { Position = new SceneVec3(2f, 0f, 2f) },
                new PathSplineWaypoint { Position = new SceneVec3(0f, 0f, 2f) }
            ]
        };

        var start = PathSplineEvaluator.EvaluateAtNormalizedDistance(square, 0f);
        var end = PathSplineEvaluator.EvaluateAtNormalizedDistance(square, 1f);
        Assert.True(SceneVec3.Distance(start.Position, end.Position) < 0.02f);
        Assert.True(square.Validate("Test").Count == 0);
    }

    [Fact]
    public void CompiledTimeline_EvaluatesCharacterInPlacePath_PropPath_AndCameraDolly()
    {
        var library = CreateMinimalLibrary();
        var project = new SceneProject("proj_splines", "Spline Showcase", frameRate: 30);

        var graph = new SceneFlowGraph("g_hero");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n1",
            AnimationId = "test_pack/locomotion:walk_inplace",
            Parameters = new NodeParameters { LoopCount = 4, MotionModeOverride = MotionMode.InPlace }
        });
        graph.SetEntryNode("n1");

        var charPath = new MotionPathSpline
        {
            PathId = "path_walk",
            Label = "Walk Curve",
            StartTime = 0.5f,
            DurationSeconds = 3.0f,
            CurveKind = PathSplineCurveKind.CatmullRom,
            Easing = PathEasingKind.Linear,
            OrientToPath = true,
            Waypoints =
            [
                new PathSplineWaypoint { Position = new SceneVec3(0f, 0f, 0f) },
                new PathSplineWaypoint { Position = new SceneVec3(2f, 0f, 2f) },
                new PathSplineWaypoint { Position = new SceneVec3(4f, 0f, 0f) }
            ]
        };

        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "char_hero",
            DisplayName = "Hero",
            GraphId = "g_hero",
            PathSplines = [charPath],
            TransformCues =
            [
                new SceneTransformCue
                {
                    CueId = "tc_post",
                    StartTime = 4.0f,
                    Position = new SceneVec3(10f, 0f, 10f)
                }
            ]
        }, graph);

        var propPath = new MotionPathSpline
        {
            PathId = "path_drone",
            Label = "Drone Flyby",
            StartTime = 0f,
            DurationSeconds = 2.0f,
            CurveKind = PathSplineCurveKind.Linear,
            Easing = PathEasingKind.Linear,
            OrientToPath = true,
            OrientPitch = true,
            Waypoints =
            [
                new PathSplineWaypoint { Position = new SceneVec3(0f, 1f, 0f) },
                new PathSplineWaypoint { Position = new SceneVec3(0f, 3f, 2f) }
            ]
        };

        project.AddProp(SceneProp.CreatePreset("prop_drone", ScenePropKind.Stool, SceneTransform.Identity, "Drone") with
        {
            PathSplines = [propPath]
        });

        var dollySpline = new MotionPathSpline
        {
            PathId = "shot_1_dolly",
            Label = "Crane Sweep",
            StartTime = 0f,
            DurationSeconds = 4.0f,
            CurveKind = PathSplineCurveKind.CatmullRom,
            Easing = PathEasingKind.EaseInOut,
            Waypoints =
            [
                new PathSplineWaypoint { Position = new SceneVec3(-3f, 1.5f, 4f), RollDegrees = -5f },
                new PathSplineWaypoint { Position = new SceneVec3(0f, 2.5f, 5f), RollDegrees = 0f },
                new PathSplineWaypoint { Position = new SceneVec3(3f, 1.5f, 4f), RollDegrees = 5f }
            ]
        };

        project.AddCameraShot(new CameraShot
        {
            ShotId = "shot_dolly",
            StartTime = 0f,
            DurationSeconds = 4.0f,
            Preset = DirectorShotPreset.DollyPath,
            TargetCharacterTrackId = "char_hero",
            TargetBone = HumanoidBone.Head,
            DollyPath = dollySpline,
            DollyLookAtMode = CameraDollyLookAtMode.TargetActor,
            SmoothingSeconds = 0f,
            FovDegreesOverride = 40f
        });

        var compiled = TimelineCompiler.Compile(project, library);
        Assert.False(compiled.HasErrors);
        Assert.True(compiled.TotalDuration >= 4.0f);

        // Before character path starts (t = 0.2s): stays at initial transform (0,0,0).
        var beforeCharPath = compiled.Evaluate(0.2f);
        Assert.InRange(beforeCharPath.CharactersByTrackId["char_hero"].WorldTransform.Position.X, -0.01f, 0.01f);

        // Midpoint of character path (t = 2.0s): near (2, 0, 2) facing roughly +X (yaw ~90 deg).
        var midSample = compiled.Evaluate(2.0f);
        var heroMid = midSample.CharactersByTrackId["char_hero"].WorldTransform;
        Assert.InRange(heroMid.Position.X, 1.85f, 2.15f);
        Assert.True(heroMid.Position.Z > 1.7f);
        Assert.InRange(heroMid.YawDegrees, 75f, 105f);

        // Prop at t = 1.0s (midpoint of 2s climb from (0,1,0) to (0,3,2)): at (0,2,1) with upward pitch (~ -45 deg).
        var propMid = compiled.Evaluate(1.0f).PropTransformsById["prop_drone"];
        Assert.InRange(propMid.Position.Y, 1.95f, 2.05f);
        Assert.InRange(propMid.Position.Z, 0.95f, 1.05f);
        Assert.InRange(propMid.PitchDegrees, -47f, -43f);

        // Character holds endpoint at t = 3.7s, then respects post-path TransformCue at t = 4.1s.
        var heldEnd = compiled.Evaluate(3.7f).CharactersByTrackId["char_hero"].WorldTransform;
        Assert.InRange(heldEnd.Position.X, 3.95f, 4.05f);
        var postCue = compiled.Evaluate(4.1f).CharactersByTrackId["char_hero"].WorldTransform;
        Assert.InRange(postCue.Position.X, 9.95f, 10.05f);

        // Camera Dolly at t = 0s, 2s, 3.99s sweeps from X=-3 to X=0 (Y=2.5) to X=+3, tracking hero Head & interpolating roll.
        var camStart = compiled.Evaluate(0f).Camera;
        var camMid = compiled.Evaluate(2.0f).Camera;
        var camEnd = compiled.Evaluate(3.999f).Camera;

        Assert.Equal(DirectorShotPreset.DollyPath, camMid.Preset);
        Assert.InRange(camStart.Position.X, -3.05f, -2.95f);
        Assert.InRange(camStart.RollDegrees, -5.1f, -4.9f);
        Assert.InRange(camMid.Position.Y, 2.35f, 2.65f);
        Assert.InRange(camEnd.Position.X, 2.95f, 3.05f);
        Assert.InRange(camEnd.RollDegrees, 4.9f, 5.1f);
        Assert.Equal(40f, camMid.FovDegrees);
        Assert.True(SceneVec3.Distance(camMid.LookAtTarget, midSample.CharactersByTrackId["char_hero"].DefaultAnchors.WorldHeadPosition) < 0.05f);
    }

    [Fact]
    public void DollyCamera_SupportsPathTangentAndFixedPointLookAtModes()
    {
        var spline = new MotionPathSpline
        {
            PathId = "d1",
            DurationSeconds = 2f,
            CurveKind = PathSplineCurveKind.Linear,
            Easing = PathEasingKind.Linear,
            Waypoints =
            [
                new PathSplineWaypoint { Position = new SceneVec3(0f, 2f, 0f) },
                new PathSplineWaypoint { Position = new SceneVec3(6f, 2f, 0f) }
            ]
        };

        var tangentShot = new CameraShot
        {
            ShotId = "s_tan",
            StartTime = 0f,
            DurationSeconds = 2f,
            Preset = DirectorShotPreset.DollyPath,
            DollyPath = spline,
            DollyLookAtMode = CameraDollyLookAtMode.PathTangent
        };

        var fixedShot = tangentShot with
        {
            ShotId = "s_fix",
            DollyLookAtMode = CameraDollyLookAtMode.FixedPoint,
            DollyLookAtPoint = new SceneVec3(3f, 0.5f, -2f)
        };

        var tanCam = DirectorAssistSolver.EvaluateShot(tangentShot, 1.0f, CharacterBoneAnchors.FromRootTransform(SceneTransform.Identity));
        Assert.InRange(tanCam.Position.X, 2.95f, 3.05f);
        Assert.InRange(tanCam.LookAtTarget.X, 5.95f, 6.05f); // Looking +3m along +X tangent

        var fixCam = DirectorAssistSolver.EvaluateShot(fixedShot, 1.0f, CharacterBoneAnchors.FromRootTransform(SceneTransform.Identity));
        Assert.True(SceneVec3.Distance(fixCam.LookAtTarget, new SceneVec3(3f, 0.5f, -2f)) < 1e-3f);
    }

    [Fact]
    public void PathSplineCommands_SupportUndoRedoMergingAndJsonRoundTrip()
    {
        var project = new SceneProject("proj_cmd", "Cmd Test");
        var history = new CommandHistory();

        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "c1",
            DisplayName = "Actor",
            GraphId = "g1"
        });
        project.AddProp(SceneProp.CreatePreset("p1", ScenePropKind.Chair, SceneTransform.Identity));

        var spline = MotionPathSpline.CreateDefaultActorPath("path_1", SceneVec3.Zero, 0f, 0f, 3.0f, "Arc 1");
        history.Execute(new AddPathSplineCommand(project, PathSplineOwnerKind.Character, "c1", spline), allowMerge: false);
        Assert.Single(project.GetPathSplines(PathSplineOwnerKind.Character, "c1"));

        var fp1 = PathSplineEvaluator.ComputeFingerprint(project.GetPathSplines(PathSplineOwnerKind.Character, "c1"));

        // Two sequential updates merge into a single Undo step.
        history.Execute(new UpdatePathSplineCommand(project, PathSplineOwnerKind.Character, "c1", spline with { DurationSeconds = 4.0f }));
        history.Execute(new UpdatePathSplineCommand(project, PathSplineOwnerKind.Character, "c1", spline with { DurationSeconds = 5.5f }));
        Assert.Equal(5.5f, project.TryGetPathSpline(PathSplineOwnerKind.Character, "c1", "path_1")!.DurationSeconds);

        var fp2 = PathSplineEvaluator.ComputeFingerprint(project.GetPathSplines(PathSplineOwnerKind.Character, "c1"));
        Assert.NotEqual(fp1, fp2);

        // JSON round-trip preserves splines cleanly.
        var json = project.ToJson();
        var restored = SceneProject.FromJson(json);
        var restoredSpline = restored.TryGetPathSpline(PathSplineOwnerKind.Character, "c1", "path_1");
        Assert.NotNull(restoredSpline);
        Assert.Equal(5.5f, restoredSpline!.DurationSeconds);
        Assert.Equal(3, restoredSpline.Waypoints.Count);

        // Undo coalesced edit -> back to 3.0s; Undo add -> empty; Redo -> restored.
        history.Undo();
        Assert.Equal(3.0f, project.TryGetPathSpline(PathSplineOwnerKind.Character, "c1", "path_1")!.DurationSeconds);

        history.Undo();
        Assert.Empty(project.GetPathSplines(PathSplineOwnerKind.Character, "c1"));

        history.Redo();
        Assert.Single(project.GetPathSplines(PathSplineOwnerKind.Character, "c1"));

        history.Execute(new RemovePathSplineCommand(project, PathSplineOwnerKind.Character, "c1", "path_1"), allowMerge: false);
        Assert.Empty(project.GetPathSplines(PathSplineOwnerKind.Character, "c1"));
        history.Undo();
        Assert.Single(project.GetPathSplines(PathSplineOwnerKind.Character, "c1"));
    }

    private static AnimationLibrary CreateMinimalLibrary()
    {
        var lib = new AnimationLibrary();
        lib.RegisterPack(new AnimationPackManifest
        {
            PackId = "test_pack",
            Name = "Test Pack",
            Version = "1.0.0",
            Animations =
            [
                new ModularAnimation
                {
                    PackId = "test_pack",
                    AnimationId = "walk_inplace",
                    DisplayName = "Walk In Place",
                    GroupId = "locomotion",
                    EntryStance = "standing",
                    ExitStance = "standing",
                    MotionMode = MotionMode.InPlace,
                    Main = new AnimationClipRef("walk.glb", "walk", 1.0f)
                }
            ]
        });
        return lib;
    }
}
