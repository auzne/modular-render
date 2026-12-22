using System;
using ModularRender.Core.Animations;
using ModularRender.Core.Compiler;
using ModularRender.Core.Graph;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class DirectionalLocomotionTests
{
    private static (AnimationLibrary Library, CompatibilityGraph Graph) CreateWalkLibrary()
    {
        var manifest = new AnimationPackManifest
        {
            PackId = "test_loco",
            Name = "Test Locomotion",
            Version = "1.0.0",
            Animations =
            [
                new ModularAnimation
                {
                    AnimationId = "walk",
                    GroupId = "locomotion",
                    DisplayName = "Walk",
                    EntryStance = "standing",
                    MotionMode = MotionMode.RootMotion,
                    RootVelocityMetersPerSecond = 2.0f,
                    Loop = true,
                    NeutralPoints = [0.0f, 0.5f],
                    Main = new AnimationClipRef("walk.glb", "walk", DurationSeconds: 1.0f)
                }
            ]
        };

        var library = new AnimationLibrary();
        library.RegisterOrReplacePack(manifest);
        var compat = CompatibilityGraph.Build(library);
        return (library, compat);
    }

    [Fact]
    public void UpSlopeAndDownSlope_TranslateAlong3DSlopeAndPreserveDeterministicScrubbing()
    {
        var (library, compat) = CreateWalkLibrary();
        var project = new SceneProject("slope_scene", "Slope Scene");

        var graph = new SceneFlowGraph("g_walk");
        // Node 1: walk up a 30-degree slope for 2.0s (4.0m total distance -> +2.0m Y, +3.464m Z)
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_up",
            AnimationId = "test_loco/locomotion:walk",
            Parameters = new NodeParameters
            {
                DurationSeconds = 2.0f,
                TravelDirection = LocomotionTravelDirection.UpSlope
            }
        });
        // Node 2: walk down a 30-degree slope for 2.0s (4.0m total distance -> -2.0m Y, +3.464m Z)
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_down",
            AnimationId = "test_loco/locomotion:walk",
            Parameters = new NodeParameters
            {
                DurationSeconds = 2.0f,
                TravelDirection = LocomotionTravelDirection.DownSlope
            }
        });
        graph.AddLink(new SceneFlowLink { LinkId = "l1", FromNodeId = "n_up", ToNodeId = "n_down", BlendSecondsOverride = 0f });
        graph.SetEntryNode("n_up");

        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "char_1",
            DisplayName = "Walker",
            GraphId = "g_walk",
            InitialTransform = SceneTransform.Identity,
            EnableRootMotion = true
        }, graph);

        var timeline = TimelineCompiler.Compile(project, library, compat);

        // At t = 2.0s (peak of UpSlope): Y = 4 * sin(30°) = 2.0m, Z = 4 * cos(30°) ≈ 3.464m
        var atPeak = timeline.Evaluate(2.0f).CharactersByTrackId["char_1"].WorldTransform;
        Assert.Equal(0f, atPeak.Position.X, 3);
        Assert.Equal(2.0f, atPeak.Position.Y, 2);
        Assert.Equal(4.0f * MathF.Cos(30f * MathF.PI / 180f), atPeak.Position.Z, 2);
        // Upright by default when AlignPitchToTravel is false
        Assert.Equal(0f, atPeak.PitchDegrees, 2);

        // At t = 4.0s (bottom of DownSlope): back to Y ≈ 0.0m, Z ≈ 6.928m
        var atEnd = timeline.Evaluate(4.0f).CharactersByTrackId["char_1"].WorldTransform;
        Assert.Equal(0f, atEnd.Position.Y, 2);
        Assert.Equal(8.0f * MathF.Cos(30f * MathF.PI / 180f), atEnd.Position.Z, 2);

        // Deterministic backward scrubbing reproduces exact same peak coordinates
        var scrubbedBack = timeline.Evaluate(2.0f).CharactersByTrackId["char_1"].WorldTransform;
        Assert.Equal(atPeak.Position, scrubbedBack.Position);
    }

    [Fact]
    public void StraightUpStraightDownBackwardAndPitchAlignment_WorkAccurately()
    {
        var (library, compat) = CreateWalkLibrary();
        var project = new SceneProject("vertical_scene", "Vertical Scene");

        var graph = new SceneFlowGraph("g_vert");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_up",
            AnimationId = "test_loco/locomotion:walk",
            Parameters = new NodeParameters
            {
                DurationSeconds = 1.0f,
                TravelDirection = LocomotionTravelDirection.StraightUp
            }
        });
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_down",
            AnimationId = "test_loco/locomotion:walk",
            Parameters = new NodeParameters
            {
                DurationSeconds = 1.5f,
                TravelDirection = LocomotionTravelDirection.StraightDown
            }
        });
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_back",
            AnimationId = "test_loco/locomotion:walk",
            Parameters = new NodeParameters
            {
                DurationSeconds = 1.0f,
                TravelDirection = LocomotionTravelDirection.Backward,
                TravelPitchDegrees = 20f,
                AlignPitchToTravel = true
            }
        });
        graph.AddLink(new SceneFlowLink { LinkId = "l1", FromNodeId = "n_up", ToNodeId = "n_down", BlendSecondsOverride = 0f });
        graph.AddLink(new SceneFlowLink { LinkId = "l2", FromNodeId = "n_down", ToNodeId = "n_back", BlendSecondsOverride = 0f });
        graph.SetEntryNode("n_up");

        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "char_1",
            DisplayName = "Climber",
            GraphId = "g_vert",
            InitialTransform = SceneTransform.Identity,
            EnableRootMotion = true
        }, graph);

        var timeline = TimelineCompiler.Compile(project, library, compat);

        // t=1.0s: straight up +2.0m on Y, 0 on XZ
        var t1 = timeline.Evaluate(1.0f).CharactersByTrackId["char_1"].WorldTransform;
        Assert.Equal(0f, t1.Position.X, 3);
        Assert.Equal(2.0f, t1.Position.Y, 2);
        Assert.Equal(0f, t1.Position.Z, 3);

        // t=2.5s: straight down -3.0m from +2.0m -> -1.0m on Y
        var t25 = timeline.Evaluate(2.5f).CharactersByTrackId["char_1"].WorldTransform;
        Assert.Equal(-1.0f, t25.Position.Y, 2);
        Assert.Equal(0f, t25.Position.Z, 3);

        // t=3.25s (inside Backward +20° with AlignPitchToTravel=true): moves -Z and +Y, pitched -20°
        var t325 = timeline.Evaluate(3.25f).CharactersByTrackId["char_1"].WorldTransform;
        Assert.True(t325.Position.Z < -1.0f);
        Assert.True(t325.Position.Y > -1.0f);
        Assert.Equal(-20f, t325.PitchDegrees, 1);
    }

    [Fact]
    public void NodeParameters_JsonRoundTripAndDefaultOmission_PreserveBackwardCompatibility()
    {
        var defaultGraph = new SceneFlowGraph("g_default");
        defaultGraph.AddNode(new SceneFlowNode
        {
            NodeId = "n1",
            AnimationId = "test_loco/locomotion:walk"
        });
        defaultGraph.SetEntryNode("n1");

        var defaultJson = defaultGraph.ToJson();
        Assert.DoesNotContain("travel_direction", defaultJson);
        Assert.DoesNotContain("travel_pitch_degrees", defaultJson);
        Assert.DoesNotContain("align_pitch_to_travel", defaultJson);

        var customGraph = new SceneFlowGraph("g_custom");
        customGraph.AddNode(new SceneFlowNode
        {
            NodeId = "n1",
            AnimationId = "test_loco/locomotion:walk",
            Parameters = new NodeParameters
            {
                TravelDirection = LocomotionTravelDirection.DownSlope,
                TravelPitchDegrees = -22.5f,
                TravelYawOffsetDegrees = 45f,
                AlignPitchToTravel = true
            }
        });
        customGraph.SetEntryNode("n1");

        var roundTripped = SceneFlowGraph.FromJson(customGraph.ToJson());
        var p = roundTripped.Nodes["n1"].Parameters;
        Assert.Equal(LocomotionTravelDirection.DownSlope, p.TravelDirection);
        Assert.Equal(-22.5f, p.TravelPitchDegrees);
        Assert.Equal(45f, p.TravelYawOffsetDegrees);
        Assert.True(p.AlignPitchToTravel);
        Assert.Empty(p.Validate());
        Assert.Equal("Down -22.5° · Dir +45°", LocomotionTravelHelper.FormatShortBadge(p.TravelDirection, p.TravelPitchDegrees, p.TravelYawOffsetDegrees));
    }
}
