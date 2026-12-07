using System;
using System.IO;
using System.Linq;
using System.Numerics;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Commands;
using ModularRender.Core.Compiler;
using ModularRender.Core.Graph;
using ModularRender.Core.Interactions;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class InteractionsAndContactIkTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ModularRender.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate ModularRender.sln.");
    }

    private static AnimationLibrary LoadStarterLibrary()
    {
        var starterDir = Path.Combine(FindRepoRoot(), "assets", "builtin-packs", "starter-humanoid");
        var res = AnimationPackLoader.LoadFromDirectory(starterDir, verifyReferencedFiles: true);
        Assert.True(res.IsSuccess, string.Join("; ", res.Errors));
        var lib = new AnimationLibrary();
        lib.RegisterPack(res.Manifest!);
        return lib;
    }

    // --- 1. Analytical 2-Bone Contact IK & Seated Hips Height Math ---

    [Fact]
    public void ContactIkSolver_TwoBoneIkReachesTargetWithinOneMillimeterAndRespectsPole()
    {
        // Arm starting straight down: shoulder at (0, 1.4, 0), elbow at (0, 1.1, 0), hand at (0, 0.8, 0).
        var root = new Vector3(0f, 1.4f, 0f);
        var mid = new Vector3(0f, 1.1f, 0f);
        var end = new Vector3(0f, 0.8f, 0f);
        var lenA = Vector3.Distance(root, mid);
        var lenB = Vector3.Distance(mid, end);

        // Reachable forward-and-inward hand target.
        var target = new Vector3(0.18f, 1.25f, 0.36f);
        var pole = new Vector3(0f, -0.5f, -1f); // bend elbow backward & slightly down

        var solved = ContactIkSolver.SolveTwoBoneIk(root, mid, end, target, pole, weight: 1.0f);
        Assert.True(solved.IsValid);

        // Apply returned world delta quaternions to original limb vectors to verify exact forward kinematics!
        var solvedMid = root + Vector3.Transform(mid - root, solved.UpperDeltaWorld);
        var solvedEnd = solvedMid + Vector3.Transform(end - mid, solved.LowerDeltaWorld * solved.UpperDeltaWorld);

        Assert.True(Vector3.Distance(solvedEnd, target) < 0.001f, $"End-effector error too large: {Vector3.Distance(solvedEnd, target):0.0000}m");
        Assert.Equal(lenA, Vector3.Distance(root, solvedMid), 3);
        Assert.Equal(lenB, Vector3.Distance(solvedMid, solvedEnd), 3);

        // Verify elbow bends toward pole direction (-Z).
        var midOffset = solvedMid - Vector3.Lerp(root, target, 0.5f);
        Assert.True(Vector3.Dot(midOffset, pole) > 0f);

        // Out-of-reach target clamps cleanly along target ray without NaN.
        var farTarget = new Vector3(0f, 1.4f, 5.0f);
        var farSolved = ContactIkSolver.SolveTwoBoneIk(root, mid, end, farTarget, pole, weight: 1.0f);
        Assert.True(farSolved.IsValid);
        Assert.True(float.IsFinite(farSolved.SolvedEndPosition.Z));
        Assert.True(Vector3.Distance(root, farSolved.SolvedEndPosition) <= (lenA + lenB) + 1e-3f);

        // Weight 0 returns identity deltas.
        var zeroSolved = ContactIkSolver.SolveTwoBoneIk(root, mid, end, target, pole, weight: 0f);
        Assert.Equal(Quaternion.Identity, zeroSolved.UpperDeltaWorld);
        Assert.Equal(Quaternion.Identity, zeroSolved.LowerDeltaWorld);
    }

    [Fact]
    public void ContactIkSolver_ComputeSeatedHipsDeltaYAdjustsForDifferentCharacterHeights()
    {
        // Standard character hips at 0.62m sitting on a 0.46m chair (desired = 0.46 + 0.08 = 0.54m => delta -0.08m).
        var deltaStd = ContactIkSolver.ComputeSeatedHipsDeltaY(0.62f, 0.46f, characterScale: 1.0f, weight: 1.0f);
        Assert.Equal(-0.08f, deltaStd, 3);

        // Shorter character (scale 0.8) sitting on a tall 0.66m bar stool lifts hips upward.
        var deltaShort = ContactIkSolver.ComputeSeatedHipsDeltaY(0.45f, 0.66f, characterScale: 0.8f, weight: 1.0f);
        Assert.True(deltaShort > 0.2f);
    }

    // --- 2. Prop Interaction Anchors & Deterministic "Walk to Chair & Sit" Steering ---

    [Fact]
    public void PropSteeringSolver_WalkToChairAndSitSteersPathAlignsYawAndEmitsSeatContactIk()
    {
        var library = LoadStarterLibrary();
        var compat = CompatibilityGraph.Build(library);
        var project = new SceneProject("proj_chair", "Walk to Chair", frameRate: 30);

        // Place a chair off to the right and rotated -90 deg.
        var chair = SceneProp.CreatePreset(
            "prop_chair_1",
            ScenePropKind.Chair,
            new SceneTransform(new SceneVec3(1.5f, 0f, 2.0f), yawDegrees: -90f, scale: 1.0f));
        project.AddProp(chair);

        var graph = new SceneFlowGraph("g_hero");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_stand",
            AnimationId = "builtin_starter/idle:stand_relaxed",
            Parameters = new NodeParameters { DurationSeconds = 0.6f }
        });
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_walk",
            AnimationId = "builtin_starter/locomotion:walk_casual",
            Parameters = new NodeParameters { LoopCount = 2 }
        });
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_sit",
            AnimationId = "builtin_starter/chair_sit:sit_idle",
            Parameters = new NodeParameters
            {
                DurationSeconds = 1.5f,
                PropAnchorTarget = new PropAnchorTarget
                {
                    PropId = "prop_chair_1",
                    AnchorId = "seat",
                    AlignYaw = true,
                    EnableContactIk = true
                }
            }
        });
        graph.AddLink(new SceneFlowLink { LinkId = "l1", FromNodeId = "n_stand", ToNodeId = "n_walk" });
        graph.AddLink(new SceneFlowLink { LinkId = "l2", FromNodeId = "n_walk", ToNodeId = "n_sit" });
        graph.SetEntryNode("n_stand");

        project.AddCharacterTrack(
            new CharacterTrack
            {
                TrackId = "hero",
                DisplayName = "Hero",
                GraphId = "g_hero",
                InitialTransform = new SceneTransform(new SceneVec3(0f, 0f, 0f), yawDegrees: 0f, scale: 1.0f)
            },
            graph);

        var compiled = TimelineCompiler.Compile(project, library, compat);
        Assert.False(compiled.HasErrors);
        Assert.DoesNotContain(compiled.Diagnostics, d => d.Code == "MISSING_PROP_ANCHOR");

        var expectedAnchor = chair.Anchors[0].TransformToWorld(chair.PropId, chair.Transform);

        // During initial stand (t=0.2s): character is still at origin.
        var atStand = compiled.Evaluate(0.2f).CharactersByTrackId["hero"];
        Assert.Equal(0f, atStand.WorldTransform.Position.X, 2);
        Assert.Equal(0f, atStand.WorldTransform.Position.Z, 2);
        Assert.Empty(atStand.ContactIkTargets);

        // Mid-walk (t=3.5s): character is actively steered toward the chair's XZ (+X, +Z).
        var atMidWalk = compiled.Evaluate(3.5f).CharactersByTrackId["hero"];
        Assert.True(
            atMidWalk.WorldTransform.Position.X > 0.2f && atMidWalk.WorldTransform.Position.X < expectedAnchor.WorldPosition.X,
            $"Unexpected mid-walk pos={atMidWalk.WorldTransform.Position}, anchor={expectedAnchor.WorldPosition}, dur={compiled.TotalDuration:0.00}");
        Assert.True(
            atMidWalk.WorldTransform.Position.Z > 0.2f && atMidWalk.WorldTransform.Position.Z < expectedAnchor.WorldPosition.Z,
            $"Unexpected mid-walk pos={atMidWalk.WorldTransform.Position}, anchor={expectedAnchor.WorldPosition}");

        // Seated inside sit_idle (near end of timeline): locked to chair anchor XZ + yaw, with HipsHeight Contact IK!
        var atSit = compiled.Evaluate(compiled.TotalDuration - 0.3f).CharactersByTrackId["hero"];
        Assert.Equal(expectedAnchor.WorldPosition.X, atSit.WorldTransform.Position.X, 2);
        Assert.Equal(expectedAnchor.WorldPosition.Z, atSit.WorldTransform.Position.Z, 2);
        Assert.Equal(expectedAnchor.WorldYawDegrees, atSit.WorldTransform.YawDegrees, 1);

        var hipsIk = Assert.Single(atSit.ContactIkTargets, t => t.Limb == ContactIkLimb.HipsHeight);
        Assert.Equal(expectedAnchor.SeatHeightMeters!.Value, hipsIk.WorldTarget.Y, 3);
        Assert.Equal(1.0f, hipsIk.Weight, 2);
    }

    // --- 3. Multi-Character Synchronized Animations, Commands & Diagnostics ---

    [Fact]
    public void MultiCharacterSyncGroup_AlignsFollowerUndoRedoAndRoundTripsJson()
    {
        var library = LoadStarterLibrary();
        var syncAnim = library.GetAnimation("builtin_starter/locomotion:hand_hold_walk");
        Assert.True(syncAnim.IsMultiCharacterSync);
        Assert.Equal(2, syncAnim.Participants!.Count);
        Assert.Equal(HumanoidBone.RightHand, syncAnim.Participants[0].ContactBone);
        Assert.Equal(HumanoidBone.LeftHand, syncAnim.Participants[1].ContactBone);

        var project = new SceneProject("proj_sync", "Sync Scene", frameRate: 30);
        var history = new CommandHistory();

        var gLead = new SceneFlowGraph("g_lead");
        gLead.AddNode(new SceneFlowNode { NodeId = "n0", AnimationId = syncAnim.Id, Parameters = new NodeParameters { LoopCount = 2 } });
        gLead.SetEntryNode("n0");

        var gFollow = new SceneFlowGraph("g_follow");
        gFollow.AddNode(new SceneFlowNode { NodeId = "n0", AnimationId = syncAnim.Id, Parameters = new NodeParameters { LoopCount = 2 } });
        gFollow.SetEntryNode("n0");

        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "lead",
            DisplayName = "Lead",
            GraphId = "g_lead",
            InitialTransform = new SceneTransform(new SceneVec3(0f, 0f, 0f), yawDegrees: 0f, scale: 1.0f)
        }, gLead);

        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "follow",
            DisplayName = "Follower",
            GraphId = "g_follow",
            InitialTransform = new SceneTransform(new SceneVec3(2.5f, 0f, -1.0f), yawDegrees: 90f, scale: 0.85f)
        }, gFollow);

        // Add prop + sync group via CommandHistory for Undo/Redo verification.
        var chair = SceneProp.CreatePreset("p1", ScenePropKind.Chair, new SceneTransform(new SceneVec3(0f, 0f, 3f), 180f, 1f));
        history.Execute(new AddScenePropCommand(project, chair));
        Assert.Single(project.Props);

        var syncGroup = new MultiCharacterSyncGroup
        {
            SyncId = "sync_hands",
            Label = "Hand Holding",
            AnimationId = syncAnim.Id,
            StartTime = 0.5f,
            DurationSeconds = 1.8f,
            BlendSeconds = 0.2f,
            LeaderCharacterTrackId = "lead",
            FollowerCharacterTrackId = "follow",
            RelativeOffset = new SceneVec3(0.68f, 0f, 0f),
            RelativeYawDegrees = 0f,
            EnableHandContactIk = true
        };
        history.Execute(new AddSyncGroupCommand(project, syncGroup));
        Assert.Single(project.SyncGroups);

        // Compile and evaluate during full-weight sync window (t=1.2s).
        var compiled = TimelineCompiler.Compile(project, library);
        Assert.False(compiled.HasErrors);

        var eval = compiled.Evaluate(1.2f);
        var activeSync = Assert.Single(eval.ActiveSyncPairs);
        Assert.Equal(1.0f, activeSync.Weight, 3);
        Assert.True(activeSync.EnableHandContactIk);

        var leadPos = eval.CharactersByTrackId["lead"].WorldTransform;
        var followPos = eval.CharactersByTrackId["follow"].WorldTransform;
        Assert.Equal(leadPos.Position.X + 0.68f, followPos.Position.X, 2);
        Assert.Equal(leadPos.Position.Z, followPos.Position.Z, 2);
        Assert.Equal(leadPos.YawDegrees, followPos.YawDegrees, 1);
        Assert.Equal(0.85f, followPos.Scale, 3);

        // JSON snapshot round-trip preserves Props & SyncGroups.
        var roundTripped = SceneProject.FromJson(project.ToJson());
        Assert.Single(roundTripped.Props);
        Assert.Single(roundTripped.SyncGroups);
        Assert.Equal("sync_hands", roundTripped.SyncGroups[0].SyncId);

        // Undo removes sync group & prop cleanly.
        history.Undo();
        Assert.Empty(project.SyncGroups);
        history.Undo();
        Assert.Empty(project.Props);
        history.Redo();
        history.Redo();
        Assert.Single(project.Props);
        Assert.Single(project.SyncGroups);
    }

    private static AnimationLibrary LoadAllBuiltinPacks()
    {
        var lib = LoadStarterLibrary();
        var expressiveDir = Path.Combine(FindRepoRoot(), "assets", "builtin-packs", "studio-expressive");
        var res = AnimationPackLoader.LoadFromDirectory(expressiveDir, verifyReferencedFiles: true);
        Assert.True(res.IsSuccess, string.Join("; ", res.Errors));
        lib.RegisterPack(res.Manifest!);
        return lib;
    }

    [Fact]
    public void PropSteeringSolver_SteersPrecedingLocomotionEvenWhenStandToSitIsExpandedIntoExplicitNode()
    {
        var library = LoadStarterLibrary();
        var compat = CompatibilityGraph.Build(library);
        var project = new SceneProject("proj_expanded_bridge", "Expanded Bridge Chair", frameRate: 30);

        var chair = SceneProp.CreatePreset(
            "prop_chair_1",
            ScenePropKind.Chair,
            new SceneTransform(new SceneVec3(0.45f, 0f, 2.85f), yawDegrees: -150f, scale: 1.0f));
        project.AddProp(chair);

        // Explicit stand_to_sit node (as created by "Expand Bridge into Nodes", so IsBridgeSegment == false).
        var graph = new SceneFlowGraph("g_lead");
        graph.AddNode(new SceneFlowNode { NodeId = "n_stand", AnimationId = "builtin_starter/idle:stand_relaxed", Parameters = new NodeParameters { DurationSeconds = 1.0f } });
        graph.AddNode(new SceneFlowNode { NodeId = "n_walk", AnimationId = "builtin_starter/locomotion:walk_casual", Parameters = new NodeParameters { LoopCount = 1 } });
        graph.AddNode(new SceneFlowNode { NodeId = "n_run", AnimationId = "builtin_starter/locomotion:run_energetic", Parameters = new NodeParameters { LoopCount = 2 } });
        graph.AddNode(new SceneFlowNode { NodeId = "bridge_n15", AnimationId = "builtin_starter/bridge.stand_to_sit:stand_to_sit" });
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_sit",
            AnimationId = "builtin_starter/chair_sit:sit_idle",
            Parameters = new NodeParameters
            {
                DurationSeconds = 1.6f,
                PropAnchorTarget = new PropAnchorTarget { PropId = "prop_chair_1", AnchorId = "seat", AlignYaw = true, EnableContactIk = true }
            }
        });
        graph.AddLink(new SceneFlowLink { LinkId = "l1", FromNodeId = "n_stand", ToNodeId = "n_walk" });
        graph.AddLink(new SceneFlowLink { LinkId = "l2", FromNodeId = "n_walk", ToNodeId = "n_run" });
        graph.AddLink(new SceneFlowLink { LinkId = "l3", FromNodeId = "n_run", ToNodeId = "bridge_n15" });
        graph.AddLink(new SceneFlowLink { LinkId = "l4", FromNodeId = "bridge_n15", ToNodeId = "n_sit" });
        graph.SetEntryNode("n_stand");

        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "lead",
            DisplayName = "Lead",
            GraphId = "g_lead",
            InitialTransform = new SceneTransform(new SceneVec3(-0.45f, 0f, -1.6f), yawDegrees: 0f, scale: 1.0f)
        }, graph);

        var compiled = TimelineCompiler.Compile(project, library, compat);
        Assert.False(compiled.HasErrors);

        // Sample densely across the whole timeline and assert there is NEVER a teleport jump between adjacent 30fps frames!
        var prevPos = compiled.Evaluate(0f).CharactersByTrackId["lead"].WorldTransform.Position;
        var dt = 1f / 30f;
        for (var t = dt; t <= compiled.TotalDuration; t += dt)
        {
            var pos = compiled.Evaluate(t).CharactersByTrackId["lead"].WorldTransform.Position;
            var dx = pos.X - prevPos.X;
            var dz = pos.Z - prevPos.Z;
            var stepDist = MathF.Sqrt((dx * dx) + (dz * dz));
            Assert.True(stepDist < 0.25f, $"Teleport jump of {stepDist:0.00}m detected at t={t:0.00}s (prev={prevPos}, cur={pos}).");
            prevPos = pos;
        }
    }

    [Fact]
    public void AutoConnectorAndPropSteering_SitTalkToCheerCelebrateUsesSitToStandAndClearsChair()
    {
        var library = LoadAllBuiltinPacks();
        var compat = CompatibilityGraph.Build(library);

        // 1. Direct AutoConnector check: sit_talk (sitting) -> cheer_celebrate (standing) MUST use sit_to_stand, never nod_agree!
        var path = AutoConnector.FindPath(
            compat,
            "builtin_expressive/chair_sit:sit_talk",
            "builtin_expressive/emote:cheer_celebrate");
        Assert.True(path.IsSuccess, path.FailureReason);
        Assert.Contains("builtin_starter/bridge.sit_to_stand:sit_to_stand", path.IntermediateAnimationIds);
        Assert.DoesNotContain("builtin_expressive/emote:nod_agree", path.IntermediateAnimationIds);

        // 2. Explicit posture-preserving chain: sit_talk -> nod_agree (any) -> cheer_celebrate MUST still auto-bridge via sit_to_stand!
        var nodGraph = new SceneFlowGraph("g_nod");
        nodGraph.AddNode(new SceneFlowNode { NodeId = "s1", AnimationId = "builtin_expressive/chair_sit:sit_talk", Parameters = new NodeParameters { DurationSeconds = 1.0f } });
        nodGraph.AddNode(new SceneFlowNode { NodeId = "s2", AnimationId = "builtin_expressive/emote:nod_agree" });
        nodGraph.AddNode(new SceneFlowNode { NodeId = "s3", AnimationId = "builtin_expressive/emote:cheer_celebrate" });
        nodGraph.AddLink(new SceneFlowLink { LinkId = "nl1", FromNodeId = "s1", ToNodeId = "s2" });
        nodGraph.AddLink(new SceneFlowLink { LinkId = "nl2", FromNodeId = "s2", ToNodeId = "s3" });
        nodGraph.SetEntryNode("s1");

        var compiledNod = SceneGraphCompiler.Compile(nodGraph, library, compat);
        Assert.False(compiledNod.HasErrors);
        Assert.Contains(compiledNod.Segments, s => s.AnimationId == "builtin_starter/bridge.sit_to_stand:sit_to_stand");

        // 3. Full chair sit -> sit_talk -> cheer_celebrate scene: character stays seated during sit_talk,
        // stands up via sit_to_stand, and performs cheer_celebrate cleanly in front of the chair (not inside it!).
        var project = new SceneProject("proj_sit_cheer", "Sit Talk to Cheer", frameRate: 30);
        var chair = SceneProp.CreatePreset(
            "prop_chair_1",
            ScenePropKind.Chair,
            new SceneTransform(new SceneVec3(0.45f, 0f, 2.85f), yawDegrees: -150f, scale: 1.0f));
        project.AddProp(chair);

        var graph = new SceneFlowGraph("g_lead");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_sit",
            AnimationId = "builtin_starter/chair_sit:sit_idle",
            Parameters = new NodeParameters
            {
                DurationSeconds = 1.2f,
                PropAnchorTarget = new PropAnchorTarget { PropId = "prop_chair_1", AnchorId = "seat", AlignYaw = true, EnableContactIk = true }
            }
        });
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_sit_talk",
            AnimationId = "builtin_expressive/chair_sit:sit_talk",
            Parameters = new NodeParameters { DurationSeconds = 1.2f }
        });
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_cheer",
            AnimationId = "builtin_expressive/emote:cheer_celebrate"
        });
        graph.AddLink(new SceneFlowLink { LinkId = "l1", FromNodeId = "n_sit", ToNodeId = "n_sit_talk" });
        graph.AddLink(new SceneFlowLink { LinkId = "l2", FromNodeId = "n_sit_talk", ToNodeId = "n_cheer" });
        graph.SetEntryNode("n_sit");

        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "lead",
            DisplayName = "Lead",
            GraphId = "g_lead",
            InitialTransform = new SceneTransform(new SceneVec3(0f, 0f, 0f), yawDegrees: 0f, scale: 1.0f)
        }, graph);

        var compiled = TimelineCompiler.Compile(project, library, compat);
        Assert.False(compiled.HasErrors);

        var leadSegs = compiled.CharacterTracks[0].CompiledGraphTrack.Segments;
        Assert.Contains(leadSegs, s => s.AnimationId == "builtin_starter/bridge.sit_to_stand:sit_to_stand");
        var sitTalkSeg = leadSegs.First(s => s.AnimationId == "builtin_expressive/chair_sit:sit_talk");
        var cheerSeg = leadSegs.First(s => s.AnimationId == "builtin_expressive/emote:cheer_celebrate");

        var expectedAnchor = chair.Anchors[0].TransformToWorld(chair.PropId, chair.Transform);
        var anchorFwd = new SceneTransform(expectedAnchor.WorldPosition, expectedAnchor.WorldYawDegrees, 1f).GetForwardVector();

        // During sit_talk, character remains seated on the chair with full seated Contact IK.
        var atSitTalk = compiled.Evaluate((sitTalkSeg.StartTime + sitTalkSeg.EndTime) * 0.5f).CharactersByTrackId["lead"];
        Assert.Equal(expectedAnchor.WorldPosition.X, atSitTalk.WorldTransform.Position.X, 2);
        Assert.Equal(expectedAnchor.WorldPosition.Z, atSitTalk.WorldTransform.Position.Z, 2);
        Assert.Single(atSitTalk.ContactIkTargets, ik => ik.Limb == ContactIkLimb.HipsHeight && ik.Weight > 0.99f);

        // During cheer_celebrate, character has stepped forward clear of the chair with no seated IK!
        var atCheer = compiled.Evaluate((cheerSeg.StartTime + cheerSeg.EndTime) * 0.5f).CharactersByTrackId["lead"];
        var relX = atCheer.WorldTransform.Position.X - expectedAnchor.WorldPosition.X;
        var relZ = atCheer.WorldTransform.Position.Z - expectedAnchor.WorldPosition.Z;
        var forwardClearance = (relX * anchorFwd.X) + (relZ * anchorFwd.Z);
        Assert.True(forwardClearance >= 0.40f, $"Expected character to stand clear in front of chair (>=0.40m), got {forwardClearance:0.00}m.");
        Assert.Empty(atCheer.ContactIkTargets);
    }

    [Fact]
    public void MultiCharacterSyncGroup_RetainsPostSyncPositionAndWarnsOnDistanceJumpOrStanceMismatch()
    {
        var library = LoadStarterLibrary();
        var compat = CompatibilityGraph.Build(library);
        var project = new SceneProject("proj_sync_continuity", "Sync Continuity", frameRate: 30);

        var gLead = new SceneFlowGraph("g_lead");
        gLead.AddNode(new SceneFlowNode { NodeId = "n0", AnimationId = "builtin_starter/chair_sit:sit_idle", Parameters = new NodeParameters { DurationSeconds = 6.0f } });
        gLead.SetEntryNode("n0");

        var gFollow = new SceneFlowGraph("g_follow");
        gFollow.AddNode(new SceneFlowNode { NodeId = "n0", AnimationId = "builtin_starter/idle:stand_relaxed", Parameters = new NodeParameters { DurationSeconds = 6.0f } });
        gFollow.SetEntryNode("n0");

        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "lead",
            DisplayName = "Lead",
            GraphId = "g_lead",
            InitialTransform = new SceneTransform(new SceneVec3(3.0f, 0f, 3.0f), yawDegrees: 0f, scale: 1.0f)
        }, gLead);

        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "follow",
            DisplayName = "Follower",
            GraphId = "g_follow",
            InitialTransform = new SceneTransform(new SceneVec3(0f, 0f, 0f), yawDegrees: 0f, scale: 1.0f)
        }, gFollow);

        project.AddSyncGroup(new MultiCharacterSyncGroup
        {
            SyncId = "sync_late",
            Label = "Late Hand Hold",
            StartTime = 2.0f,
            DurationSeconds = 1.5f,
            BlendSeconds = 0.25f,
            LeaderCharacterTrackId = "lead",
            FollowerCharacterTrackId = "follow",
            RelativeOffset = new SceneVec3(0.68f, 0f, 0f),
            ReturnToTrackAfterSync = false
        });

        var compiled = TimelineCompiler.Compile(project, library, compat);
        Assert.False(compiled.HasErrors);
        Assert.Contains(compiled.Diagnostics, d => d.Code == "SYNC_DISTANCE_JUMP");
        Assert.Contains(compiled.Diagnostics, d => d.Code == "SYNC_STANCE_MISMATCH");

        // At sync end (t=3.5s) and after sync (t=4.5s), follower stays cleanly at its post-sync position instead of teleporting back!
        var atEnd = compiled.Evaluate(3.5f).CharactersByTrackId["follow"].WorldTransform;
        var afterSync = compiled.Evaluate(4.5f).CharactersByTrackId["follow"].WorldTransform;
        Assert.Equal(3.68f, atEnd.Position.X, 2);
        Assert.Equal(3.0f, atEnd.Position.Z, 2);
        Assert.Equal(atEnd.Position.X, afterSync.Position.X, 2);
        Assert.Equal(atEnd.Position.Z, afterSync.Position.Z, 2);
    }

    [Fact]
    public void PropSteeringSolver_WalkAndRunFromChairBackToSameChairFollowsSmoothLoopInsteadOfRunningInPlace()
    {
        var library = LoadStarterLibrary();
        var compat = CompatibilityGraph.Build(library);
        var project = new SceneProject("proj_same_chair_loop", "Same Chair Loop", frameRate: 30);

        var chair = SceneProp.CreatePreset(
            "prop_chair_1",
            ScenePropKind.Chair,
            new SceneTransform(new SceneVec3(0.45f, 0f, 2.85f), yawDegrees: -150f, scale: 1.0f));
        project.AddProp(chair);

        var anchorTarget = new PropAnchorTarget { PropId = "prop_chair_1", AnchorId = "seat", AlignYaw = true, EnableContactIk = true };

        var graph = new SceneFlowGraph("g_lead");
        graph.AddNode(new SceneFlowNode { NodeId = "n_sit1", AnimationId = "builtin_starter/chair_sit:sit_idle", Parameters = new NodeParameters { DurationSeconds = 1.0f, PropAnchorTarget = anchorTarget } });
        graph.AddNode(new SceneFlowNode { NodeId = "b_up", AnimationId = "builtin_starter/bridge.sit_to_stand:sit_to_stand" });
        graph.AddNode(new SceneFlowNode { NodeId = "n_walk", AnimationId = "builtin_starter/locomotion:walk_casual", Parameters = new NodeParameters { LoopCount = 1 } });
        graph.AddNode(new SceneFlowNode { NodeId = "n_run", AnimationId = "builtin_starter/locomotion:run_energetic", Parameters = new NodeParameters { LoopCount = 2 } });
        graph.AddNode(new SceneFlowNode { NodeId = "b_down", AnimationId = "builtin_starter/bridge.stand_to_sit:stand_to_sit" });
        graph.AddNode(new SceneFlowNode { NodeId = "n_sit2", AnimationId = "builtin_starter/chair_sit:sit_idle", Parameters = new NodeParameters { DurationSeconds = 1.2f, PropAnchorTarget = anchorTarget } });

        graph.AddLink(new SceneFlowLink { LinkId = "l1", FromNodeId = "n_sit1", ToNodeId = "b_up" });
        graph.AddLink(new SceneFlowLink { LinkId = "l2", FromNodeId = "b_up", ToNodeId = "n_walk" });
        graph.AddLink(new SceneFlowLink { LinkId = "l3", FromNodeId = "n_walk", ToNodeId = "n_run" });
        graph.AddLink(new SceneFlowLink { LinkId = "l4", FromNodeId = "n_run", ToNodeId = "b_down" });
        graph.AddLink(new SceneFlowLink { LinkId = "l5", FromNodeId = "b_down", ToNodeId = "n_sit2" });
        graph.SetEntryNode("n_sit1");

        project.AddCharacterTrack(new CharacterTrack
        {
            TrackId = "lead",
            DisplayName = "Lead",
            GraphId = "g_lead",
            InitialTransform = new SceneTransform(new SceneVec3(0f, 0f, 0f), yawDegrees: 0f, scale: 1.0f)
        }, graph);

        var compiled = TimelineCompiler.Compile(project, library, compat);
        Assert.False(compiled.HasErrors);

        var expectedAnchor = chair.Anchors[0].TransformToWorld(chair.PropId, chair.Transform);
        var walkSeg = compiled.CharacterTracks[0].CompiledGraphTrack.Segments.First(s => s.SourceNodeId == "n_walk");
        var runSeg = compiled.CharacterTracks[0].CompiledGraphTrack.Segments.Last(s => s.SourceNodeId == "n_run");

        var maxDistFromSeat = 0f;
        var prevPos = compiled.Evaluate(walkSeg.StartTime).CharactersByTrackId["lead"].WorldTransform.Position;
        var dt = 1f / 30f;
        for (var t = walkSeg.StartTime + dt; t <= runSeg.EndTime; t += dt)
        {
            var pos = compiled.Evaluate(t).CharactersByTrackId["lead"].WorldTransform.Position;
            var stepX = pos.X - prevPos.X;
            var stepZ = pos.Z - prevPos.Z;
            var stepDist = MathF.Sqrt((stepX * stepX) + (stepZ * stepZ));
            Assert.True(stepDist < 0.25f, $"Unexpected jump of {stepDist:0.00}m at t={t:0.00}s.");

            var distSeatX = pos.X - expectedAnchor.WorldPosition.X;
            var distSeatZ = pos.Z - expectedAnchor.WorldPosition.Z;
            var distSeat = MathF.Sqrt((distSeatX * distSeatX) + (distSeatZ * distSeatZ));
            if (distSeat > maxDistFromSeat)
                maxDistFromSeat = distSeat;

            prevPos = pos;
        }

        // Character actually moved out on a loop (> 1.2m from chair) instead of walking/running in place!
        Assert.True(maxDistFromSeat > 1.2f, $"Expected character to move along a loop away from chair (>1.2m), max distance was {maxDistFromSeat:0.00}m.");

        // And arrives back seated cleanly on the chair during n_sit2!
        var atSit2 = compiled.Evaluate(compiled.TotalDuration - 0.3f).CharactersByTrackId["lead"];
        Assert.Equal(expectedAnchor.WorldPosition.X, atSit2.WorldTransform.Position.X, 2);
        Assert.Equal(expectedAnchor.WorldPosition.Z, atSit2.WorldTransform.Position.Z, 2);
    }
}
