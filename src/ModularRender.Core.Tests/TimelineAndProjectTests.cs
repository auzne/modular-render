using System;
using System.Collections.Generic;
using System.Numerics;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;
using ModularRender.Core.Commands;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class TimelineAndProjectTests
{
    private static AnimationLibrary CreateTestLibrary()
    {
        var library = new AnimationLibrary();
        library.RegisterAnimation(new ModularAnimation
        {
            PackId = "test",
            GroupId = "idle",
            AnimationId = "stand",
            DisplayName = "Stand",
            Loop = true,
            MotionMode = MotionMode.InPlace,
            Main = new AnimationClipRef("clips/stand.glb", "Stand", 1.0f),
            EntryStance = "standing",
            ExitStance = "standing"
        });
        library.RegisterAnimation(new ModularAnimation
        {
            PackId = "test",
            GroupId = "locomotion",
            AnimationId = "walk",
            DisplayName = "Walk",
            Loop = true,
            MotionMode = MotionMode.RootMotion,
            RootVelocityMetersPerSecond = 1.5f,
            Main = new AnimationClipRef("clips/walk.glb", "Walk", 1.0f),
            ParentGroups = ["idle"],
            EntryStance = "standing",
            ExitStance = "standing"
        });
        library.RegisterAnimation(new ModularAnimation
        {
            PackId = "test",
            GroupId = "emote",
            AnimationId = "wave",
            DisplayName = "Wave",
            Loop = false,
            MotionMode = MotionMode.InPlace,
            Main = new AnimationClipRef("clips/wave.glb", "Wave", 1.2f),
            ParentGroups = ["idle"],
            EntryStance = "standing",
            ExitStance = "standing"
        });
        return library;
    }

    [Fact]
    public void MultiCharacterTracks_RespectStartOffsetsTransformsYawRootMotionAndLooping()
    {
        var library = CreateTestLibrary();
        var project = new SceneProject("multi_char_scene", "Studio Duet", frameRate: 30);

        var heroGraph = new SceneFlowGraph("g_hero");
        heroGraph.AddNode(new SceneFlowNode
        {
            NodeId = "n_walk",
            AnimationId = "test/locomotion:walk",
            Parameters = new NodeParameters { LoopCount = 2 } // 2.0s at 1.5 m/s along yaw=90 (+X)
        });
        heroGraph.SetEntryNode("n_walk");

        var partnerGraph = new SceneFlowGraph("g_partner");
        partnerGraph.AddNode(new SceneFlowNode
        {
            NodeId = "n_wave",
            AnimationId = "test/emote:wave" // 1.2s one-shot
        });
        partnerGraph.SetEntryNode("n_wave");

        project.AddCharacterTrack(
            new CharacterTrack
            {
                TrackId = "char_hero",
                DisplayName = "Hero",
                GraphId = "g_hero",
                StartOffsetSeconds = 0.5f,
                LoopTrack = false,
                EnableRootMotion = true,
                InitialTransform = new SceneTransform(new SceneVec3(-2.0f, 0f, 1.0f), yawDegrees: 90f, scale: 1.0f)
            },
            heroGraph);

        project.AddCharacterTrack(
            new CharacterTrack
            {
                TrackId = "char_partner",
                DisplayName = "Partner",
                GraphId = "g_partner",
                StartOffsetSeconds = 1.0f,
                LoopTrack = true,
                EnableRootMotion = false,
                InitialTransform = new SceneTransform(new SceneVec3(1.5f, 0f, -0.5f), yawDegrees: -45f, scale: 1.1f)
            },
            partnerGraph);

        var compiled = TimelineCompiler.Compile(project, library);
        Assert.False(compiled.HasErrors);
        Assert.Equal(2.5f, compiled.TotalDuration, precision: 4);

        // Before Hero's StartOffsetSeconds (0.25s): Hero holds initial pose at (-2, 0, 1).
        var beforeStart = compiled.Evaluate(0.25f);
        var heroAt025 = beforeStart.CharactersByTrackId["char_hero"];
        Assert.False(heroAt025.IsWithinClipWindow);
        Assert.Equal(0f, heroAt025.LocalTrackTimeSeconds, precision: 4);
        Assert.Equal(-2.0f, heroAt025.WorldTransform.Position.X, precision: 4);
        Assert.Equal(1.0f, heroAt025.WorldTransform.Position.Z, precision: 4);

        // At 1.5s: Hero has walked for 1.0s at 1.5 m/s along +X -> X = -2.0 + 1.5 = -0.5.
        var mid = compiled.Evaluate(1.5f);
        var heroAt15 = mid.CharactersByTrackId["char_hero"];
        Assert.True(heroAt15.IsWithinClipWindow);
        Assert.Equal(1.0f, heroAt15.LocalTrackTimeSeconds, precision: 4);
        Assert.Equal(-0.5f, heroAt15.WorldTransform.Position.X, precision: 4);
        Assert.Equal(1.0f, heroAt15.WorldTransform.Position.Z, precision: 4);

        // Partner has LoopTrack=true, StartOffset=1.0s, duration=1.2s -> at 2.5s elapsed=1.5s -> wraps to 0.3s!
        var end = compiled.Evaluate(2.5f);
        var partnerAt25 = end.CharactersByTrackId["char_partner"];
        Assert.True(partnerAt25.IsWithinClipWindow);
        Assert.Equal(0.3f, partnerAt25.LocalTrackTimeSeconds, precision: 4);
        Assert.Equal(1.5f, partnerAt25.WorldTransform.Position.X, precision: 4);

        // Scrubbing backward to 1.5s reproduces identical deterministic result bit-for-bit.
        var scrubbedBack = compiled.Evaluate(1.5f);
        Assert.Equal(heroAt15.WorldTransform, scrubbedBack.CharactersByTrackId["char_hero"].WorldTransform);
        Assert.Equal(heroAt15.LocalTrackTimeSeconds, scrubbedBack.CharactersByTrackId["char_hero"].LocalTrackTimeSeconds);
    }

    [Fact]
    public void DirectorAssistPresets_TargetHeadAndChestBonesApplyRuleOfThirdsAndCutCleanly()
    {
        var library = CreateTestLibrary();
        var project = new SceneProject("cam_scene", "Camera Test");

        var graph = new SceneFlowGraph("g1");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n1",
            AnimationId = "test/locomotion:walk",
            Parameters = new NodeParameters { DurationSeconds = 6.0f }
        });
        graph.SetEntryNode("n1");

        project.AddCharacterTrack(
            new CharacterTrack
            {
                TrackId = "c1",
                DisplayName = "Actor",
                GraphId = "g1",
                InitialTransform = SceneTransform.Identity
            },
            graph);

        project.AddCameraShot(new CameraShot
        {
            ShotId = "shot_wide",
            StartTime = 0.0f,
            DurationSeconds = 1.5f,
            Preset = DirectorShotPreset.EstablishingWide,
            TargetCharacterTrackId = "c1",
            TargetBone = HumanoidBone.Chest
        });
        project.AddCameraShot(new CameraShot
        {
            ShotId = "shot_portrait_left",
            StartTime = 1.5f,
            DurationSeconds = 1.5f,
            Preset = DirectorShotPreset.CloseUpPortrait,
            TargetCharacterTrackId = "c1",
            TargetBone = HumanoidBone.Head,
            Framing = FramingRuleOfThirds.LeftThird,
            SmoothingSeconds = 0f
        });
        project.AddCameraShot(new CameraShot
        {
            ShotId = "shot_orbit",
            StartTime = 3.0f,
            DurationSeconds = 2.0f,
            Preset = DirectorShotPreset.HeroOrbit,
            TargetCharacterTrackId = "c1",
            TargetBone = HumanoidBone.Chest,
            OrbitSpeedDegreesPerSecond = 45f,
            SmoothingSeconds = 0f
        });
        project.AddCameraShot(new CameraShot
        {
            ShotId = "shot_ots",
            StartTime = 5.0f,
            DurationSeconds = 1.0f,
            Preset = DirectorShotPreset.OverTheShoulder,
            TargetCharacterTrackId = "c1",
            TargetBone = HumanoidBone.Head,
            SmoothingSeconds = 0f
        });

        var compiled = TimelineCompiler.Compile(project, library);
        Assert.False(compiled.HasErrors);

        // Shot 1: Wide Chest shot at 0.5s
        var sWide = compiled.Evaluate(0.5f).Camera;
        Assert.Equal("shot_wide", sWide.ActiveShotId);
        Assert.Equal(DirectorShotPreset.EstablishingWide, sWide.Preset);
        Assert.Equal(52f, sWide.FovDegrees, precision: 3);

        // Shot 2: Hard cut at 1.5s to CloseUpPortrait targeting Head with LeftThird framing + live seated Head override!
        var seatedAnchors = new Dictionary<string, CharacterBoneAnchors>
        {
            ["c1"] = new CharacterBoneAnchors(
                WorldRootPosition: new SceneVec3(0f, 0f, 2.25f),
                WorldYawDegrees: 0f,
                WorldChestPosition: new SceneVec3(0f, 0.95f, 2.25f),
                WorldHeadPosition: new SceneVec3(0f, 1.20f, 2.25f),
                Scale: 1f)
        };
        var sPortrait = compiled.Evaluate(1.5f, seatedAnchors).Camera;
        Assert.Equal("shot_portrait_left", sPortrait.ActiveShotId);
        Assert.True(sPortrait.DepthOfFieldEnabled);
        Assert.Equal(32f, sPortrait.FovDegrees, precision: 3);
        Assert.Equal(1.24f, sPortrait.Position.Y, precision: 2); // Tracks lowered seated Head height (1.20 + 0.04)!

        // Verify LeftThird framing places the Head bone on the left third (negative X in camera view space).
        var camForward = (sPortrait.LookAtTarget - sPortrait.Position).Normalized().ToNumerics();
        var camRight = Vector3.Normalize(Vector3.Cross(camForward, Vector3.UnitY));
        var toHead = new Vector3(0f, 1.20f, 2.25f) - sPortrait.Position.ToNumerics();
        var projRight = Vector3.Dot(toHead, camRight);
        Assert.True(projRight < -0.05f, $"Expected Head to project on left side of frame (projRight={projRight}).");

        // Shot 3: Hero Orbit rotates deterministically between 3.0s and 4.0s.
        var orbitStart = compiled.Evaluate(3.0f).Camera;
        var orbitLater = compiled.Evaluate(4.0f).Camera;
        Assert.Equal("shot_orbit", orbitStart.ActiveShotId);
        Assert.NotEqual(orbitStart.Position.X, orbitLater.Position.X);

        // Shot 4: Over-the-Shoulder places camera behind the actor's head looking forward (+Z).
        var ots = compiled.Evaluate(5.2f).Camera;
        Assert.Equal("shot_ots", ots.ActiveShotId);
        Assert.True(ots.LookAtTarget.Z > ots.Position.Z);
    }

    [Fact]
    public void KeyframedCameraShot_SupportsHoldLinearAndSmoothStepInterpolation()
    {
        var library = CreateTestLibrary();
        var project = new SceneProject("kf_cam", "Keyframed Camera");
        project.AddCameraShot(new CameraShot
        {
            ShotId = "kf_shot",
            StartTime = 0f,
            DurationSeconds = 3.0f,
            Preset = DirectorShotPreset.ManualKeyframes,
            Keyframes =
            [
                new CameraKeyframe
                {
                    LocalTimeSeconds = 0.0f,
                    Position = new SceneVec3(0f, 1f, 5f),
                    LookAtTarget = new SceneVec3(0f, 1f, 0f),
                    FovDegrees = 50f,
                    Interpolation = KeyframeInterpolation.Linear
                },
                new CameraKeyframe
                {
                    LocalTimeSeconds = 1.0f,
                    Position = new SceneVec3(4f, 2f, 5f),
                    LookAtTarget = new SceneVec3(0f, 1.5f, 0f),
                    FovDegrees = 40f,
                    Interpolation = KeyframeInterpolation.Hold
                },
                new CameraKeyframe
                {
                    LocalTimeSeconds = 2.0f,
                    Position = new SceneVec3(-2f, 3f, 2f),
                    LookAtTarget = new SceneVec3(0f, 1.0f, 0f),
                    FovDegrees = 60f,
                    Interpolation = KeyframeInterpolation.SmoothStep
                }
            ]
        });

        var compiled = TimelineCompiler.Compile(project, library);

        // Linear midpoint at 0.5s: X = 2.0, FOV = 45
        var at05 = compiled.Evaluate(0.5f).Camera;
        Assert.Equal(2.0f, at05.Position.X, precision: 4);
        Assert.Equal(45f, at05.FovDegrees, precision: 4);

        // Hold segment [1.0s, 2.0s) holds k1 at 1.8s, then cuts to k2 at 2.0s!
        var at18 = compiled.Evaluate(1.8f).Camera;
        Assert.Equal(4.0f, at18.Position.X, precision: 4);
        Assert.Equal(40f, at18.FovDegrees, precision: 4);

        var at20 = compiled.Evaluate(2.0f).Camera;
        Assert.Equal(-2.0f, at20.Position.X, precision: 4);
        Assert.Equal(60f, at20.FovDegrees, precision: 4);
    }

    [Fact]
    public void LookbookEnvironmentAndAudioTracks_EvaluateCutsBlendsFadesAndSoloSemantics()
    {
        var library = CreateTestLibrary();
        var project = new SceneProject("env_audio_scene", "Lookbook & Audio");

        // Verify all 5 named Lookbook presets exist across Stylized & RealTimePbr tiers.
        Assert.Equal(5, LookbookPresetCatalog.AllPresets.Count);
        Assert.Equal(2, LookbookPresetCatalog.GetByTier(RenderTier.Stylized).Count);
        Assert.Equal(3, LookbookPresetCatalog.GetByTier(RenderTier.RealTimePbr).Count);

        project.SetDefaultLookbookPreset(LookbookPresetId.SoftStudioPbr);
        project.AddEnvironmentCue(new EnvironmentCue
        {
            CueId = "cue_anime",
            StartTime = 1.0f,
            TransitionDurationSeconds = 0.0f, // instant cut to Stylized
            Preset = LookbookPresetId.AnimeCelInkOutlines
        });
        project.AddEnvironmentCue(new EnvironmentCue
        {
            CueId = "cue_noir_blend",
            StartTime = 2.0f,
            TransitionDurationSeconds = 1.0f, // 1s smooth transition to High-Contrast Noir
            Preset = LookbookPresetId.HighContrastNoir,
            ExposureOverride = 1.25f
        });

        project.AddAudioTrack(new AudioTrack
        {
            TrackId = "aud_music",
            Name = "Music",
            Role = AudioBusRole.Music,
            Volume = 0.8f,
            Clips =
            [
                new AudioTrackClip
                {
                    ClipId = "m1",
                    Label = "Theme",
                    AssetPath = "audio/theme.ogg",
                    StartTime = 0.0f,
                    DurationSeconds = 4.0f,
                    TrimStartSeconds = 2.0f,
                    Volume = 1.0f,
                    FadeInSeconds = 1.0f,
                    FadeOutSeconds = 1.0f
                }
            ]
        });

        project.AddAudioTrack(new AudioTrack
        {
            TrackId = "aud_sfx_muted",
            Name = "Muted SFX",
            Role = AudioBusRole.Sfx,
            Muted = true,
            Clips =
            [
                new AudioTrackClip
                {
                    ClipId = "s1",
                    Label = "Footstep",
                    AssetPath = "audio/step.wav",
                    StartTime = 0.0f,
                    DurationSeconds = 2.0f
                }
            ]
        });

        var compiled = TimelineCompiler.Compile(project, library);
        Assert.False(compiled.HasErrors);

        // At 0.5s: SoftStudioPbr (PBR), Music fading in (0.5 / 1.0 * 0.8 = 0.40 gain), source time = 2.5s
        var s05 = compiled.Evaluate(0.5f);
        Assert.Equal(LookbookPresetId.SoftStudioPbr, s05.Environment.ActivePreset);
        Assert.Equal(RenderTier.RealTimePbr, s05.Environment.ActiveTier);
        Assert.False(s05.Environment.UseToonShading);
        var music05 = Assert.Single(s05.ActiveAudioClips);
        Assert.Equal(2.5f, music05.SourceTimeSeconds, precision: 4);
        Assert.Equal(0.40f, music05.EffectiveGain, precision: 4);

        // At 1.2s: Instant cut to AnimeCelInkOutlines (Stylized, toon + ink outlines)
        var s12 = compiled.Evaluate(1.2f);
        Assert.Equal(LookbookPresetId.AnimeCelInkOutlines, s12.Environment.ActivePreset);
        Assert.Equal(RenderTier.Stylized, s12.Environment.ActiveTier);
        Assert.True(s12.Environment.UseToonShading);
        Assert.True(s12.Environment.OutlineThickness > 0.01f);

        // At 2.5s: Midpoint of 1s SmoothStep blend toward HighContrastNoir (t=0.5 -> alpha=0.5)
        var s25 = compiled.Evaluate(2.5f);
        Assert.Equal(LookbookPresetId.HighContrastNoir, s25.Environment.ActivePreset);
        Assert.InRange(s25.Environment.Saturation, 0.50f, 0.70f); // halfway between 1.12 and 0.12

        // At 3.5s: Transition finished -> full HighContrastNoir with ExposureOverride=1.25; music fading out (0.5s left -> 0.40 gain)
        var s35 = compiled.Evaluate(3.5f);
        Assert.Equal(1.25f, s35.Environment.Exposure, precision: 4);
        Assert.Equal(0.12f, s35.Environment.Saturation, precision: 4);
        Assert.Equal(0.40f, Assert.Single(s35.ActiveAudioClips).EffectiveGain, precision: 4);
    }

    [Fact]
    public void SharedCommandHistory_InterleavesGraphAndTimelineEditsWithCoalescingAndJsonRoundTrip()
    {
        var library = CreateTestLibrary();
        var project = new SceneProject("shared_history_proj", "Hybrid Undo Scene", frameRate: 24);
        var history = new CommandHistory();

        // 1. Add Character 1 via command
        var g1 = new SceneFlowGraph("g_lead");
        history.Execute(new AddCharacterTrackCommand(
            project,
            new CharacterTrack { TrackId = "c_lead", DisplayName = "Lead", GraphId = "g_lead" },
            g1));

        // 2. Mutate Character 1's SceneFlowGraph on the SAME CommandHistory
        history.Execute(new AddNodeCommand(g1, new SceneFlowNode
        {
            NodeId = "n1",
            AnimationId = "test/idle:stand"
        }));

        // 3. Coalesce multiple StartOffsetSeconds nudges on Character 1
        history.Execute(new UpdateCharacterTrackCommand(project, project.CharacterTracks[0] with { StartOffsetSeconds = 0.2f }));
        history.Execute(new UpdateCharacterTrackCommand(project, project.CharacterTracks[0] with { StartOffsetSeconds = 0.4f }));
        history.Execute(new UpdateCharacterTrackCommand(project, project.CharacterTracks[0] with { StartOffsetSeconds = 0.6f }));
        Assert.Equal(3, history.UndoCount); // AddCharacter + AddNode + 1 merged UpdateCharacterTrack

        // 4. Add Camera Shot & switch Lookbook preset
        history.Execute(new AddCameraShotCommand(project, new CameraShot
        {
            ShotId = "cam_1",
            StartTime = 0f,
            DurationSeconds = 2.0f,
            Preset = DirectorShotPreset.MediumTracking,
            TargetCharacterTrackId = "c_lead",
            Framing = FramingRuleOfThirds.RightThird
        }));
        history.Execute(new SetDefaultLookbookPresetCommand(project, LookbookPresetId.ClayMannequin));

        // 5. Add Character 2 and then Remove Character 1 (testing index & graph restoration on Undo!)
        history.Execute(new AddCharacterTrackCommand(
            project,
            new CharacterTrack { TrackId = "c_second", DisplayName = "Second", GraphId = "g_second" }));
        history.Execute(new RemoveCharacterTrackCommand(project, "c_lead"));

        Assert.Single(project.CharacterTracks);
        Assert.Equal("c_second", project.CharacterTracks[0].TrackId);
        Assert.False(project.CharacterGraphs.ContainsKey("g_lead"));

        // Undo RemoveCharacterTrack -> Lead restored at index 0 with its graph & node intact!
        Assert.True(history.Undo());
        Assert.Equal(2, project.CharacterTracks.Count);
        Assert.Equal("c_lead", project.CharacterTracks[0].TrackId);
        Assert.Single(project.GetGraphForTrack("c_lead").Nodes);

        // Verify full JSON round-trip preserves identical compiled evaluation!
        var json = project.ToJson();
        var roundTripped = SceneProject.FromJson(json);

        Assert.Empty(roundTripped.Validate());
        Assert.Equal(project.Name, roundTripped.Name);
        Assert.Equal(project.FrameRate, roundTripped.FrameRate);
        Assert.Equal(LookbookPresetId.ClayMannequin, roundTripped.EnvironmentTrack.DefaultPreset);
        Assert.Equal(2, roundTripped.CharacterTracks.Count);
        Assert.Equal(0.6f, roundTripped.CharacterTracks[0].StartOffsetSeconds, precision: 4);

        var evalBefore = TimelineCompiler.Compile(project, library).Evaluate(1.1f);
        var evalAfter = TimelineCompiler.Compile(roundTripped, library).Evaluate(1.1f);

        Assert.Equal(evalBefore.FrameIndex, evalAfter.FrameIndex);
        Assert.Equal(evalBefore.Camera.Position, evalAfter.Camera.Position);
        Assert.Equal(evalBefore.Camera.LookAtTarget, evalAfter.Camera.LookAtTarget);
        Assert.Equal(evalBefore.Environment.ActivePreset, evalAfter.Environment.ActivePreset);
        Assert.Equal(
            evalBefore.CharactersByTrackId["c_lead"].LocalTrackTimeSeconds,
            evalAfter.CharactersByTrackId["c_lead"].LocalTrackTimeSeconds,
            precision: 5);

        // Undo all the way back to empty project, then Redo all the way forward!
        while (history.CanUndo)
            history.Undo();

        Assert.Empty(project.CharacterTracks);
        Assert.Empty(project.CameraTrack.Shots);
        Assert.Equal(LookbookPresetId.SoftStudioPbr, project.EnvironmentTrack.DefaultPreset);

        while (history.CanRedo)
            history.Redo();

        Assert.Single(project.CharacterTracks);
        Assert.Equal("c_second", project.CharacterTracks[0].TrackId);
    }

    [Fact]
    public void IntraShotFollowSmoothing_ProducesCrispHardCutsAndDeterministicScrubTracking()
    {
        var library = CreateTestLibrary();
        var project = new SceneProject("damping_proj", "Smoothing Test");

        var graph = new SceneFlowGraph("g_move");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_stand",
            AnimationId = "test/idle:stand",
            Parameters = new NodeParameters { DurationSeconds = 1.0f }
        });
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_walk",
            AnimationId = "test/locomotion:walk",
            Parameters = new NodeParameters { DurationSeconds = 3.0f }
        });
        graph.AddLink(new SceneFlowLink { LinkId = "l1", FromNodeId = "n_stand", ToNodeId = "n_walk" });
        graph.SetEntryNode("n_stand");

        project.AddCharacterTrack(
            new CharacterTrack { TrackId = "c1", DisplayName = "Runner", GraphId = "g_move" },
            graph);

        project.AddCameraShot(new CameraShot
        {
            ShotId = "s_wide",
            StartTime = 0.0f,
            DurationSeconds = 1.5f,
            Preset = DirectorShotPreset.EstablishingWide,
            TargetCharacterTrackId = "c1"
        });
        project.AddCameraShot(new CameraShot
        {
            ShotId = "s_track_damped",
            StartTime = 1.5f,
            DurationSeconds = 2.0f,
            Preset = DirectorShotPreset.MediumTracking,
            TargetCharacterTrackId = "c1",
            SmoothingSeconds = 0.35f
        });

        var compiled = TimelineCompiler.Compile(project, library);
        Assert.False(compiled.HasErrors);

        // At exact cut boundary t = 1.5s, SmoothingSeconds does NOT bleed from s_wide; lookAt equals exact character chest Z.
        var atCut = compiled.Evaluate(1.5f);
        var charAtCut = atCut.CharactersByTrackId["c1"];
        Assert.Equal("s_track_damped", atCut.Camera.ActiveShotId);
        Assert.Equal(charAtCut.DefaultAnchors.WorldChestPosition.Z, atCut.Camera.LookAtTarget.Z, precision: 4);

        // Inside the tracking shot at t = 2.0s while walking forward (+Z), causal lookback smoothing trails slightly behind instantaneous Z.
        var at20First = compiled.Evaluate(2.0f);
        var charAt20 = at20First.CharactersByTrackId["c1"];
        Assert.True(at20First.Camera.LookAtTarget.Z < charAt20.DefaultAnchors.WorldChestPosition.Z);
        Assert.True(at20First.Camera.LookAtTarget.Z > charAtCut.DefaultAnchors.WorldChestPosition.Z);

        // Evaluating out of order (3.4s -> 0.2s -> 2.0s) yields bit-identical camera state at 2.0s.
        _ = compiled.Evaluate(3.4f);
        _ = compiled.Evaluate(0.2f);
        var at20Scrubbed = compiled.Evaluate(2.0f);
        Assert.Equal(at20First.Camera.Position, at20Scrubbed.Camera.Position);
        Assert.Equal(at20First.Camera.LookAtTarget, at20Scrubbed.Camera.LookAtTarget);
    }

    [Fact]
    public void ValidationAndAudioSolo_ReportErrorsAndIsolateSoloTracks()
    {
        var library = CreateTestLibrary();
        var project = new SceneProject("val_proj", "Validation & Solo");

        project.AddAudioTrack(new AudioTrack
        {
            TrackId = "a_bg",
            Name = "Background",
            Solo = false,
            Clips = [new AudioTrackClip { ClipId = "c1", Label = "Pad", AssetPath = "pad.ogg", StartTime = 0f, DurationSeconds = 2f }]
        });
        project.AddAudioTrack(new AudioTrack
        {
            TrackId = "a_vo",
            Name = "Voiceover",
            Role = AudioBusRole.Dialogue,
            Solo = true,
            Clips = [new AudioTrackClip { ClipId = "c2", Label = "Line 1", AssetPath = "vo.wav", StartTime = 0f, DurationSeconds = 2f, TargetCharacterTrackId = "hero" }]
        });

        var compiled = TimelineCompiler.Compile(project, library);
        var sample = compiled.Evaluate(0.5f);
        var activeClip = Assert.Single(sample.ActiveAudioClips);
        Assert.Equal("a_vo", activeClip.AudioTrackId);
        Assert.Equal("hero", activeClip.TargetCharacterTrackId);

        // Add invalid camera shot & invalid character scale and verify Validate() + TimelineCompiler catch them.
        project.AddCameraShot(new CameraShot
        {
            ShotId = "bad_shot",
            StartTime = -1f,
            DurationSeconds = 0f,
            FovDegreesOverride = 200f
        });

        var errors = project.Validate();
        Assert.True(errors.Count >= 3);

        var invalidCompiled = TimelineCompiler.Compile(project, library);
        Assert.True(invalidCompiled.HasErrors);
    }
}
