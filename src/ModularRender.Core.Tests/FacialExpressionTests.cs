using System;
using ModularRender.Core.Commands;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class FacialExpressionTests
{
    [Fact]
    public void FacialExpressionEvaluator_CrossfadesPresetsAndEvaluatesDeterministicAutoBlink()
    {
        var track = new CharacterTrack
        {
            TrackId = "hero",
            DisplayName = "Hero",
            GraphId = "g_hero",
            ExpressionSettings = new CharacterExpressionSettings
            {
                DefaultExpression = FacialExpressionPreset.Neutral,
                AutoBlinkEnabled = true,
                BlinkIntervalSeconds = 2.0f,
                BlinkDurationSeconds = 0.20f,
                BlinkJitter = 0.0f,
                BlinkSeed = 42
            },
            ExpressionCues =
            [
                new CharacterExpressionCue
                {
                    CueId = "ec1",
                    StartTime = 1.0f,
                    TransitionSeconds = 0.4f,
                    Expression = FacialExpressionPreset.Happy,
                    Intensity = 0.8f
                },
                new CharacterExpressionCue
                {
                    CueId = "ec2",
                    StartTime = 2.5f,
                    TransitionSeconds = 0.5f,
                    Expression = FacialExpressionPreset.Angry,
                    Intensity = 1.0f,
                    BlinkOverride = 0.0f
                }
            ]
        };

        // At t=0.5s: Neutral expression, outside blink window (blink centered at 1.0s with jitter=0)
        var s0 = FacialExpressionEvaluator.EvaluateAtTime(track, 0.5f);
        Assert.Equal(0f, s0.Happy);
        Assert.Equal(0f, s0.BlinkLeft);

        // At t=1.0s: Auto-blink center reaches full blink weight (1.0), deterministic on repeated calls
        var sBlinkA = FacialExpressionEvaluator.EvaluateAtTime(track, 1.0f);
        var sBlinkB = FacialExpressionEvaluator.EvaluateAtTime(track, 1.0f);
        Assert.Equal(sBlinkA.BlinkLeft, sBlinkB.BlinkLeft);
        Assert.InRange(sBlinkA.BlinkLeft, 0.99f, 1.0f);
        Assert.Equal(sBlinkA.BlinkLeft, sBlinkA.BlinkRight);

        // At t=1.2s (midpoint of 0.4s Happy transition): Happy == 0.4
        var sMid = FacialExpressionEvaluator.EvaluateAtTime(track, 1.2f);
        Assert.InRange(sMid.Happy, 0.39f, 0.41f);

        // At t=1.6s: Happy reached target intensity 0.8
        var sFull = FacialExpressionEvaluator.EvaluateAtTime(track, 1.6f);
        Assert.InRange(sFull.Happy, 0.79f, 0.81f);

        // At t=2.75s (midpoint of Happy 0.8 -> Angry 1.0): both blended cleanly
        var sCross = FacialExpressionEvaluator.EvaluateAtTime(track, 2.75f);
        Assert.InRange(sCross.Happy, 0.39f, 0.41f);
        Assert.InRange(sCross.Angry, 0.49f, 0.51f);

        // At t=3.0s (would normally blink, but ec2 forced BlinkOverride = 0.0)
        var sOpen = FacialExpressionEvaluator.EvaluateAtTime(track, 3.0f);
        Assert.InRange(sOpen.Angry, 0.99f, 1.0f);
        Assert.Equal(0f, sOpen.BlinkLeft);
        Assert.Equal(0f, sOpen.BlinkRight);
    }

    [Fact]
    public void EvaluatedFacialExpressionState_MapsCrossRigMorphsAndRespectsActiveLipSync()
    {
        var state = new EvaluatedFacialExpressionState
        {
            Happy = 0.75f,
            Surprised = 0.9f,
            BlinkLeft = 1.0f,
            BlinkRight = 0.2f
        };

        // Built-in / VRM 1.0 / VRM 0.x / MMD aliases
        Assert.Equal(0.75f, state.EvaluateBlendShapeWeight("happy", lipSyncActive: true));
        Assert.Equal(0.75f, state.EvaluateBlendShapeWeight("joy", lipSyncActive: true));
        Assert.Equal(0.75f, state.EvaluateBlendShapeWeight("笑い", lipSyncActive: true));
        Assert.Equal(0.2f, state.EvaluateBlendShapeWeight("blink", lipSyncActive: true));
        Assert.Equal(1.0f, state.EvaluateBlendShapeWeight("blinkleft", lipSyncActive: true));
        Assert.Equal(1.0f, state.EvaluateBlendShapeWeight("ウィンク左", lipSyncActive: true));
        Assert.Equal(0.2f, state.EvaluateBlendShapeWeight("blinkright", lipSyncActive: true));

        // ARKit mouth-open surprise yields cleanly when audio lip-sync owns the mouth
        Assert.Null(state.EvaluateBlendShapeWeight("jawopen", lipSyncActive: true));
        Assert.NotNull(state.EvaluateBlendShapeWeight("jawopen", lipSyncActive: false));

        // Eye look blendshape weights
        Assert.Equal(0.6f, state.EvaluateBlendShapeWeight("lookleft", lipSyncActive: false, lookLeftWeight: 0.6f));
        Assert.Equal(0.4f, state.EvaluateBlendShapeWeight("lookup", lipSyncActive: false, lookUpWeight: 0.4f));
    }

    [Fact]
    public void EyeLookAtSolver_SplitsClampedYawPitchBetweenHeadAndEyesAndReleasesBehindHead()
    {
        var headPos = new SceneVec3(0f, 1.6f, 0f);
        var headRight = new SceneVec3(1f, 0f, 0f);
        var headUp = new SceneVec3(0f, 1f, 0f);
        var headFwd = new SceneVec3(0f, 0f, 1f);

        // Target 30 deg to character's left (-X) and slightly above (+Y)
        var targetLeftUp = new SceneVec3(-1.0f, 2.0f, 1.732f);
        var res = EyeLookAtSolver.Solve(
            headPos, headRight, headUp, headFwd,
            targetLeftUp,
            weight: 1.0f,
            headFollowWeight: 0.4f,
            eyeMaxYawDeg: 24f,
            eyeMaxPitchDeg: 16f,
            headMaxYawDeg: 28f,
            headMaxPitchDeg: 18f);

        Assert.True(res.IsActive);
        Assert.InRange(res.HeadYawDegrees, 10f, 14f);
        Assert.InRange(res.EyeYawDegrees, 15f, 20f);
        Assert.True(res.HeadPitchDegrees > 0f);
        Assert.True(res.EyePitchDegrees > 0f);
        Assert.True(res.LookLeftWeight > 0.5f);
        Assert.Equal(0f, res.LookRightWeight);
        Assert.True(res.LookUpWeight > 0f);

        // Target directly behind the character's head -> smoothly releases gaze
        var targetBehind = new SceneVec3(0f, 1.6f, -3.0f);
        var behindRes = EyeLookAtSolver.Solve(
            headPos, headRight, headUp, headFwd,
            targetBehind,
            weight: 1.0f,
            headFollowWeight: 0.35f,
            eyeMaxYawDeg: 24f,
            eyeMaxPitchDeg: 16f,
            headMaxYawDeg: 28f,
            headMaxPitchDeg: 18f);
        Assert.False(behindRes.IsActive);
    }

    [Fact]
    public void SceneProject_ExpressionCues_CommandsRoundTripAndLegacyCompatWorkCleanly()
    {
        var project = new SceneProject("proj_expr", "Expression Studio", 30);
        var track = new CharacterTrack
        {
            TrackId = "actor_1",
            DisplayName = "Hero",
            GraphId = "g_actor_1",
            ExpressionSettings = new CharacterExpressionSettings
            {
                AutoBlinkEnabled = true,
                DefaultLookAtMode = EyeLookAtTargetKind.Camera,
                LookAtHeadFollowWeight = 0.4f
            }
        };
        project.AddCharacterTrack(track);

        var history = new CommandHistory();
        var cue1 = new CharacterExpressionCue
        {
            CueId = "ec_1",
            StartTime = 2.0f,
            Expression = FacialExpressionPreset.Surprised,
            Intensity = 0.9f,
            LookAtMode = EyeLookAtTargetKind.Camera
        };

        history.Execute(new AddCharacterExpressionCueCommand(project, "actor_1", cue1), allowMerge: false);
        Assert.Single(project.TryGetCharacterTrack("actor_1")!.ExpressionCues);

        // Coalesced drag updates merge into 1 undo step
        history.Execute(new UpdateCharacterExpressionCueCommand(project, "actor_1", cue1 with { StartTime = 2.4f }));
        history.Execute(new UpdateCharacterExpressionCueCommand(project, "actor_1", cue1 with { StartTime = 2.8f }));
        Assert.Equal(2.8f, project.TryGetCharacterExpressionCue("actor_1", "ec_1")!.StartTime);

        history.Undo();
        Assert.Equal(2.0f, project.TryGetCharacterExpressionCue("actor_1", "ec_1")!.StartTime);
        history.Redo();
        Assert.Equal(2.8f, project.TryGetCharacterExpressionCue("actor_1", "ec_1")!.StartTime);

        Assert.Empty(project.Validate());
        var reloaded = SceneProject.FromJson(project.ToJson());
        var reloadedTrack = reloaded.TryGetCharacterTrack("actor_1")!;
        Assert.True(reloadedTrack.ExpressionSettings.AutoBlinkEnabled);
        Assert.Equal(EyeLookAtTargetKind.Camera, reloadedTrack.ExpressionSettings.DefaultLookAtMode);
        Assert.Single(reloadedTrack.ExpressionCues);
        Assert.Equal(FacialExpressionPreset.Surprised, reloadedTrack.ExpressionCues[0].Expression);

        // Remove & Undo
        history.Execute(new RemoveCharacterExpressionCueCommand(project, "actor_1", "ec_1"), allowMerge: false);
        Assert.Empty(project.TryGetCharacterTrack("actor_1")!.ExpressionCues);
        history.Undo();
        Assert.Single(project.TryGetCharacterTrack("actor_1")!.ExpressionCues);

        // Backward compatibility: legacy v1.0.0 character JSON without expression_settings / expression_cues
        var legacyJson = """
        {
          "schema_version": 1,
          "project_id": "legacy_expr",
          "name": "Legacy",
          "frame_rate": 30,
          "character_tracks": [
            { "track_id": "a1", "display_name": "Hero", "graph_id": "g1" }
          ],
          "character_graphs": [
            { "graph_id": "g1", "nodes": [], "links": [] }
          ]
        }
        """;
        var legacy = SceneProject.FromJson(legacyJson);
        var legacyActor = legacy.TryGetCharacterTrack("a1")!;
        Assert.False(legacyActor.ExpressionSettings.AutoBlinkEnabled);
        Assert.Equal(FacialExpressionPreset.Neutral, legacyActor.ExpressionSettings.DefaultExpression);
        Assert.Empty(legacyActor.ExpressionCues);
    }
}
