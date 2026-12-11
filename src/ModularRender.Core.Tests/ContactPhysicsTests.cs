using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Commands;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class ContactPhysicsTests
{
    [Fact]
    public void MultiCharacterContactSolver_IsBitDeterministic_AcrossRepeatedBakes()
    {
        var resultA = RunTwoActorCharge(strikerSpeed: 4.5f, receiverMode: ContactPhysicsReactionMode.ThreeTier);
        var resultB = RunTwoActorCharge(strikerSpeed: 4.5f, receiverMode: ContactPhysicsReactionMode.ThreeTier);

        Assert.Equal(resultA.ImpactEvents.Count, resultB.ImpactEvents.Count);
        Assert.NotEmpty(resultA.ImpactEvents);
        for (var i = 0; i < resultA.ImpactEvents.Count; i++)
            Assert.Equal(resultA.ImpactEvents[i], resultB.ImpactEvents[i]);

        Assert.True(resultA.TracksByCharacterId.TryGetValue("receiver", out var trackA));
        Assert.True(resultB.TracksByCharacterId.TryGetValue("receiver", out var trackB));
        Assert.Equal(trackA!.Cache.FrameCount, trackB!.Cache.FrameCount);

        var rotA = new Quaternion[trackA.Cache.BoneCount];
        var posA = new Vector3[trackA.Cache.BoneCount];
        var rotB = new Quaternion[trackB.Cache.BoneCount];
        var posB = new Vector3[trackB.Cache.BoneCount];

        for (var f = 0; f < trackA.Cache.FrameCount; f++)
        {
            var t = f / trackA.Cache.SampleFps;
            Assert.Equal(trackA.SampleBlendWeight(t), trackB.SampleBlendWeight(t));
            trackA.Cache.SamplePose(t, rotA, posA, out _);
            trackB.Cache.SamplePose(t, rotB, posB, out _);
            for (var b = 0; b < trackA.Cache.BoneCount; b++)
            {
                Assert.Equal(rotA[b], rotB[b]);
                Assert.Equal(posA[b], posB[b]);
                Assert.True(float.IsFinite(posA[b].X) && float.IsFinite(posA[b].Y) && float.IsFinite(posA[b].Z));
            }
        }
    }

    [Fact]
    public void MultiCharacterContactSolver_LowSpeedOverlap_ProducesBumpAvoidanceWithoutKnockdown()
    {
        // Slow walking shoulder/body brush (0.65 m/s < RecoilSpeedThreshold 1.35 m/s) -> Bump only, stays upright!
        var result = RunTwoActorCharge(
            strikerSpeed: 0.65f,
            receiverMode: ContactPhysicsReactionMode.ThreeTier,
            duration: 2.2f,
            initialSeparationZ: 0.70f);

        var receiverEvents = result.ImpactEvents
            .Where(e => string.Equals(e.ReceiverTrackId, "receiver", StringComparison.Ordinal))
            .ToArray();
        Assert.NotEmpty(receiverEvents);
        Assert.All(receiverEvents, e => Assert.Equal(ContactReactionKind.Bump, e.ReactionKind));

        Assert.True(result.TracksByCharacterId.TryGetValue("receiver", out var recTrack));
        var rots = new Quaternion[recTrack!.Cache.BoneCount];
        var pos = new Vector3[recTrack.Cache.BoneCount];
        recTrack.Cache.SamplePose(2.2f, rots, pos, out _);
        // Should stay upright (hips near standing 0.92m), not collapsed on the floor.
        Assert.True(pos[0].Y > 0.72f, $"Expected receiver to stay upright on soft bump, got hips Y={pos[0].Y:F3}m.");
    }

    [Fact]
    public void MultiCharacterContactSolver_MediumStrike_TriggersLocalizedActiveRecoilAndRecovers()
    {
        // Medium punch/shove (~2.2 m/s closing speed: above RecoilSpeedThreshold 1.35, below Knockdown 3.20)
        // that contacts at ~0.35s and then retracts so the receiver recovers smoothly back to its animation.
        var skelStriker = new ContactTestHumanoidSkeleton();
        var skelReceiver = new ContactTestHumanoidSkeleton();
        var inputs = new[]
        {
            new ContactPhysicsActorInput(
                "striker",
                new CharacterContactPhysicsSettings
                {
                    Enabled = true,
                    ReactionMode = ContactPhysicsReactionMode.KinematicOnly,
                    MassKg = 75f,
                    ImpactMultiplier = 1.35f
                },
                [],
                skelStriker),
            new ContactPhysicsActorInput(
                "receiver",
                new CharacterContactPhysicsSettings
                {
                    Enabled = true,
                    ReactionMode = ContactPhysicsReactionMode.ThreeTier,
                    MassKg = 70f,
                    RecoilSpeedThreshold = 1.35f,
                    KnockdownImpulseThreshold = 3.20f,
                    RecoverySeconds = 0.70f
                },
                [],
                skelReceiver)
        };

        var result = new MultiCharacterContactSolver().BakeScene(
            "medium_strike_key",
            inputs,
            [],
            RagdollWorldColliderSet.Empty,
            totalDurationSeconds: 2.2f,
            t =>
            {
                // Advance forward at 2.2 m/s until t = 0.42s, then retract cleanly away from the receiver.
                var strikerZ = t <= 0.42f
                    ? -1.0f + (t * 2.2f)
                    : -0.076f - ((t - 0.42f) * 2.0f);
                skelStriker.PoseAt(new Vector3(0f, 0f, strikerZ));
                skelReceiver.PoseAt(Vector3.Zero);
            });

        var receiverEvents = result.ImpactEvents
            .Where(e => string.Equals(e.ReceiverTrackId, "receiver", StringComparison.Ordinal))
            .ToArray();
        Assert.Contains(receiverEvents, e => e.ReactionKind == ContactReactionKind.ActiveRecoil);
        Assert.DoesNotContain(receiverEvents, e => e.ReactionKind == ContactReactionKind.Knockdown);

        Assert.True(result.TracksByCharacterId.TryGetValue("receiver", out var recTrack));
        var hitTime = receiverEvents.First(e => e.ReactionKind == ContactReactionKind.ActiveRecoil).TimeSeconds;

        // Immediately after recoil hit, dynamic blend weight is high (> 0.5) and character stays upright.
        Assert.True(recTrack!.SampleBlendWeight(hitTime + 0.08f) > 0.5f);

        // Well after RecoverySeconds (0.70s) once striker has retracted, weight smoothly recovers back to 0.
        Assert.True(recTrack.SampleBlendWeight(hitTime + 1.15f) < 0.05f,
            $"Expected recoil to recover smoothly to 0, got {recTrack.SampleBlendWeight(hitTime + 1.15f):F3}.");
    }

    [Fact]
    public void MultiCharacterContactSolver_HighSpeedTackle_TriggersFullKnockdownAndFallsToFloor()
    {
        // Fast running tackle (~5.2 m/s) exceeds KnockdownImpulseThreshold -> full XPBD ragdoll collapse!
        var result = RunTwoActorCharge(
            strikerSpeed: 5.2f,
            receiverMode: ContactPhysicsReactionMode.ThreeTier,
            duration: 2.0f,
            initialSeparationZ: 1.2f,
            stopStrikerAtTime: 0.40f);

        var knockdowns = result.ImpactEvents
            .Where(e => string.Equals(e.ReceiverTrackId, "receiver", StringComparison.Ordinal) &&
                        e.ReactionKind == ContactReactionKind.Knockdown)
            .ToArray();
        Assert.NotEmpty(knockdowns);

        Assert.True(result.TracksByCharacterId.TryGetValue("receiver", out var recTrack));
        var rots = new Quaternion[recTrack!.Cache.BoneCount];
        var pos = new Vector3[recTrack.Cache.BoneCount];

        // At end of simulation, knocked-down receiver has fallen toward floor & been displaced along +Z!
        recTrack.Cache.SamplePose(2.0f, rots, pos, out _);
        Assert.Equal(1.0f, recTrack.SampleBlendWeight(2.0f), precision: 3);
        Assert.True(pos[0].Y < 0.55f, $"Expected knocked-down receiver hips to fall below 0.55m, got {pos[0].Y:F3}m.");
        Assert.True(pos[0].Y >= 0.08f, $"Expected floor collision to keep hips >= 0.08m, got {pos[0].Y:F3}m.");
        Assert.True(pos[0].Z > 0.15f, $"Expected positive +Z knockback displacement, got Z={pos[0].Z:F3}m.");
    }

    [Fact]
    public void MultiCharacterContactSolver_KinematicStriker_RemainsUnaffectedWhileKnockingDownTarget()
    {
        var result = RunTwoActorCharge(
            strikerSpeed: 5.0f,
            receiverMode: ContactPhysicsReactionMode.ThreeTier,
            strikerMode: ContactPhysicsReactionMode.KinematicOnly,
            duration: 1.8f,
            initialSeparationZ: 1.1f);

        // KinematicOnly striker stays strictly on its own animation (no baked override track emitted).
        Assert.False(result.TracksByCharacterId.ContainsKey("striker"));
        // Receiver gets knocked down cleanly.
        Assert.True(result.TracksByCharacterId.ContainsKey("receiver"));
        Assert.Contains(result.ImpactEvents, e =>
            string.Equals(e.StrikerTrackId, "striker", StringComparison.Ordinal) &&
            string.Equals(e.ReceiverTrackId, "receiver", StringComparison.Ordinal) &&
            e.ReactionKind == ContactReactionKind.Knockdown);
    }

    [Fact]
    public void MultiCharacterContactSolver_ActiveRecoilOnly_RecoversEvenOnHeavyStrike()
    {
        var result = RunTwoActorCharge(
            strikerSpeed: 5.5f,
            receiverMode: ContactPhysicsReactionMode.ActiveRecoilOnly,
            duration: 2.0f,
            initialSeparationZ: 1.1f,
            stopStrikerAtTime: 0.35f);

        Assert.DoesNotContain(result.ImpactEvents, e =>
            string.Equals(e.ReceiverTrackId, "receiver", StringComparison.Ordinal) &&
            e.ReactionKind == ContactReactionKind.Knockdown);
        Assert.Contains(result.ImpactEvents, e =>
            string.Equals(e.ReceiverTrackId, "receiver", StringComparison.Ordinal) &&
            e.ReactionKind == ContactReactionKind.ActiveRecoil);

        Assert.True(result.TracksByCharacterId.TryGetValue("receiver", out var recTrack));
        Assert.True(recTrack!.SampleBlendWeight(1.95f) < 0.05f);
    }

    [Fact]
    public void MultiCharacterContactSolver_IgnoreSyncedPartners_SuppressesFalseContactsDuringSyncGroup()
    {
        var skelA = new ContactTestHumanoidSkeleton();
        var skelB = new ContactTestHumanoidSkeleton();

        // Two characters walking side-by-side very close together (0.30m apart — arms/hands touching) in a SyncGroup.
        var syncGroup = new MultiCharacterSyncGroup
        {
            SyncId = "sync_handhold",
            Label = "Hand-Hold Walk",
            LeaderCharacterTrackId = "char_a",
            FollowerCharacterTrackId = "char_b",
            StartTime = 0.0f,
            DurationSeconds = 2.0f
        };

        var inputs = new[]
        {
            new ContactPhysicsActorInput(
                "char_a",
                new CharacterContactPhysicsSettings { Enabled = true, IgnoreSyncedPartners = true },
                [],
                skelA),
            new ContactPhysicsActorInput(
                "char_b",
                new CharacterContactPhysicsSettings { Enabled = true, IgnoreSyncedPartners = true },
                [],
                skelB)
        };

        var solver = new MultiCharacterContactSolver();
        var syncedResult = solver.BakeScene(
            "sync_ignore_key",
            inputs,
            [syncGroup],
            RagdollWorldColliderSet.Empty,
            totalDurationSeconds: 1.5f,
            t =>
            {
                skelA.PoseAt(new Vector3(-0.14f, 0f, t * 1.2f));
                skelB.PoseAt(new Vector3(+0.14f, 0f, t * 1.2f));
            });

        Assert.Empty(syncedResult.ImpactEvents);
        Assert.Empty(syncedResult.TracksByCharacterId);
    }

    [Fact]
    public void MultiCharacterContactSolver_AnimatedCharacterCanShoveActiveRagdoll()
    {
        var skelKicker = new ContactTestHumanoidSkeleton();
        var skelRagdoll = new ContactTestHumanoidSkeleton();

        var ragSpan = new CharacterRagdollSpan
        {
            SpanId = "rag_victim",
            StartTime = 0.0f,
            DurationSeconds = 1.6f,
            HoldUntilEnd = true,
            GravityScale = 0.0f, // Zero gravity so any +Z motion comes purely from the animated character's shove!
            Damping = 0.1f
        };

        var inputs = new[]
        {
            new ContactPhysicsActorInput(
                "kicker",
                new CharacterContactPhysicsSettings { Enabled = true, ReactionMode = ContactPhysicsReactionMode.KinematicOnly, ImpactMultiplier = 1.8f },
                [],
                skelKicker),
            new ContactPhysicsActorInput(
                "ragdoll",
                new CharacterContactPhysicsSettings { Enabled = false },
                [ragSpan],
                skelRagdoll)
        };

        var result = new MultiCharacterContactSolver().BakeScene(
            "kick_ragdoll_key",
            inputs,
            [],
            RagdollWorldColliderSet.Empty,
            totalDurationSeconds: 1.2f,
            t =>
            {
                // Kicker charges from Z=-0.8m into the ragdoll at Z=0m.
                var z = MathF.Min(-0.05f, -0.8f + (t * 3.5f));
                skelKicker.PoseAt(new Vector3(0f, 0f, z));
                skelRagdoll.PoseAt(Vector3.Zero);
            });

        Assert.True(result.TracksByCharacterId.TryGetValue("ragdoll", out var ragTrack));
        var rots = new Quaternion[ragTrack!.Cache.BoneCount];
        var pos = new Vector3[ragTrack.Cache.BoneCount];
        ragTrack.Cache.SamplePose(1.0f, rots, pos, out _);
        Assert.True(pos[0].Z > 0.35f, $"Expected animated kicker to shove ragdoll forward along +Z, got Z={pos[0].Z:F3}m.");
    }

    [Fact]
    public void ContactPhysicsSettings_JsonRoundTrip_Validation_AndUndoRedo()
    {
        var project = new SceneProject("proj_cp", "Contact Physics Test");
        var graph = new SceneFlowGraph("g_cp");
        var track = new CharacterTrack
        {
            TrackId = "char_1",
            DisplayName = "Fighter",
            GraphId = "g_cp",
            ContactPhysics = new CharacterContactPhysicsSettings
            {
                Enabled = true,
                ReactionMode = ContactPhysicsReactionMode.ActiveRecoilOnly,
                MassKg = 82.5f,
                ImpactMultiplier = 1.75f,
                RecoilSpeedThreshold = 1.1f,
                KnockdownImpulseThreshold = 2.8f,
                RecoilMuscleStiffness = 0.45f,
                RecoverySeconds = 0.9f,
                HoldKnockdownUntilEnd = false,
                KnockdownDurationSeconds = 3.0f,
                IgnoreSyncedPartners = false
            }
        };
        project.AddCharacterTrack(track, graph);
        Assert.Empty(project.Validate());

        // JSON persistence round-trip
        var reloaded = SceneProject.FromJson(project.ToJson());
        var cp = reloaded.TryGetCharacterTrack("char_1")?.ContactPhysics;
        Assert.NotNull(cp);
        Assert.True(cp!.Enabled);
        Assert.Equal(ContactPhysicsReactionMode.ActiveRecoilOnly, cp.ReactionMode);
        Assert.Equal(82.5f, cp.MassKg, precision: 3);
        Assert.Equal(1.75f, cp.ImpactMultiplier, precision: 3);
        Assert.False(cp.HoldKnockdownUntilEnd);
        Assert.False(cp.IgnoreSyncedPartners);

        // Undo/Redo via UpdateCharacterTrackCommand
        var history = new CommandHistory();
        history.Execute(new UpdateCharacterTrackCommand(
            reloaded,
            reloaded.TryGetCharacterTrack("char_1")! with
            {
                ContactPhysics = cp with { Enabled = false }
            }), allowMerge: false);
        Assert.False(reloaded.TryGetCharacterTrack("char_1")!.ContactPhysics.Enabled);
        Assert.True(history.Undo());
        Assert.True(reloaded.TryGetCharacterTrack("char_1")!.ContactPhysics.Enabled);
        Assert.True(history.Redo());
        Assert.False(reloaded.TryGetCharacterTrack("char_1")!.ContactPhysics.Enabled);

        // Validation rejects out-of-range settings
        var bad = new CharacterContactPhysicsSettings { Enabled = true, MassKg = 5f, ImpactMultiplier = 10f };
        Assert.NotEmpty(bad.Validate("char_bad"));
    }

    private static CoupledCharacterBakeResult RunTwoActorCharge(
        float strikerSpeed,
        ContactPhysicsReactionMode receiverMode,
        ContactPhysicsReactionMode strikerMode = ContactPhysicsReactionMode.KinematicOnly,
        float duration = 1.8f,
        float initialSeparationZ = 1.0f,
        float stopStrikerAtTime = 10f)
    {
        var skelStriker = new ContactTestHumanoidSkeleton();
        var skelReceiver = new ContactTestHumanoidSkeleton();

        var inputs = new[]
        {
            new ContactPhysicsActorInput(
                "striker",
                new CharacterContactPhysicsSettings
                {
                    Enabled = true,
                    ReactionMode = strikerMode,
                    MassKg = 75f,
                    ImpactMultiplier = 1.35f
                },
                [],
                skelStriker),
            new ContactPhysicsActorInput(
                "receiver",
                new CharacterContactPhysicsSettings
                {
                    Enabled = true,
                    ReactionMode = receiverMode,
                    MassKg = 70f,
                    RecoilSpeedThreshold = 1.35f,
                    KnockdownImpulseThreshold = 3.20f,
                    RecoverySeconds = 0.70f,
                    HoldKnockdownUntilEnd = true
                },
                [],
                skelReceiver)
        };

        return new MultiCharacterContactSolver().BakeScene(
            "charge_key",
            inputs,
            [],
            RagdollWorldColliderSet.Empty,
            duration,
            t =>
            {
                var moveT = MathF.Min(t, stopStrikerAtTime);
                var strikerZ = -initialSeparationZ + (moveT * strikerSpeed);
                skelStriker.PoseAt(new Vector3(0f, 0f, strikerZ));
                skelReceiver.PoseAt(Vector3.Zero);
            });
    }

    /// <summary>
    /// Pure-C# articulated humanoid rig matching canonical Godot/VRM proportions for multi-character contact tests.
    /// </summary>
    private sealed class ContactTestHumanoidSkeleton : IRagdollSkeletonAdapter
    {
        private readonly List<BoneDef> _bones = [];
        private readonly Dictionary<HumanoidBone, int> _canonical = [];
        private readonly Vector3[] _localPos;
        private readonly Quaternion[] _localRot;
        private Vector3 _rootWorldPos;
        private Quaternion _rootWorldRot = Quaternion.Identity;

        public ContactTestHumanoidSkeleton()
        {
            var hips = AddBone("Hips", -1, new Vector3(0f, 0.92f, 0f), HumanoidBone.Hips);
            var spine = AddBone("Spine", hips, new Vector3(0f, 0.14f, 0f), HumanoidBone.Spine);
            var chest = AddBone("Chest", spine, new Vector3(0f, 0.22f, 0f), HumanoidBone.Chest);
            var neck = AddBone("Neck", chest, new Vector3(0f, 0.18f, 0f), HumanoidBone.Neck);
            AddBone("Head", neck, new Vector3(0f, 0.11f, 0f), HumanoidBone.Head);

            var lULeg = AddBone("LeftUpperLeg", hips, new Vector3(+0.10f, -0.04f, 0f), HumanoidBone.LeftUpperLeg);
            var lLLeg = AddBone("LeftLowerLeg", lULeg, new Vector3(0f, -0.42f, 0f), HumanoidBone.LeftLowerLeg);
            AddBone("LeftFoot", lLLeg, new Vector3(0f, -0.42f, 0f), HumanoidBone.LeftFoot);

            var rULeg = AddBone("RightUpperLeg", hips, new Vector3(-0.10f, -0.04f, 0f), HumanoidBone.RightUpperLeg);
            var rLLeg = AddBone("RightLowerLeg", rULeg, new Vector3(0f, -0.42f, 0f), HumanoidBone.RightLowerLeg);
            AddBone("RightFoot", rLLeg, new Vector3(0f, -0.42f, 0f), HumanoidBone.RightFoot);

            var lUArm = AddBone("LeftUpperArm", chest, new Vector3(+0.18f, 0.12f, 0f), HumanoidBone.LeftUpperArm);
            var lLArm = AddBone("LeftLowerArm", lUArm, new Vector3(+0.26f, -0.02f, 0f), HumanoidBone.LeftLowerArm);
            AddBone("LeftHand", lLArm, new Vector3(+0.24f, 0f, 0f), HumanoidBone.LeftHand);

            var rUArm = AddBone("RightUpperArm", chest, new Vector3(-0.18f, 0.12f, 0f), HumanoidBone.RightUpperArm);
            var rLArm = AddBone("RightLowerArm", rUArm, new Vector3(-0.26f, -0.02f, 0f), HumanoidBone.RightLowerArm);
            AddBone("RightHand", rLArm, new Vector3(-0.24f, 0f, 0f), HumanoidBone.RightHand);

            _localPos = new Vector3[_bones.Count];
            _localRot = new Quaternion[_bones.Count];
            PoseAt(Vector3.Zero);
        }

        public int BoneCount => _bones.Count;

        public void PoseAt(Vector3 rootWorldPos, float yawRadians = 0f)
        {
            _rootWorldPos = rootWorldPos;
            _rootWorldRot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yawRadians);
            for (var i = 0; i < _bones.Count; i++)
            {
                _localPos[i] = _bones[i].RestLocalPos;
                _localRot[i] = Quaternion.Identity;
            }
        }

        public int FindCanonicalBone(HumanoidBone bone) => _canonical.TryGetValue(bone, out var idx) ? idx : -1;
        public string GetBoneName(int boneIndex) => _bones[boneIndex].Name;
        public int GetBoneParent(int boneIndex) => _bones[boneIndex].Parent;
        public Vector3 GetBoneLocalRestPosition(int boneIndex) => _bones[boneIndex].RestLocalPos;
        public Quaternion GetBoneLocalRestRotation(int boneIndex) => Quaternion.Identity;
        public Vector3 GetBoneLocalPosePosition(int boneIndex) => _localPos[boneIndex];
        public Quaternion GetBoneLocalPoseRotation(int boneIndex) => _localRot[boneIndex];
        public Vector3 GetRootWorldPosition() => _rootWorldPos;
        public Quaternion GetRootWorldRotation() => _rootWorldRot;
        public float GetWorldScale() => 1.0f;

        public Vector3 GetBoneWorldPosition(int boneIndex) => ComputeWorld(boneIndex).Pos;
        public Quaternion GetBoneWorldRotation(int boneIndex) => ComputeWorld(boneIndex).Rot;

        public void SetBoneLocalPose(int boneIndex, Vector3 localPosition, Quaternion localRotation)
        {
            _localPos[boneIndex] = localPosition;
            _localRot[boneIndex] = Quaternion.Normalize(localRotation);
        }

        private (Vector3 Pos, Quaternion Rot) ComputeWorld(int boneIndex)
        {
            var parent = _bones[boneIndex].Parent;
            if (parent < 0)
            {
                return (
                    _rootWorldPos + Vector3.Transform(_localPos[boneIndex], _rootWorldRot),
                    Quaternion.Normalize(_rootWorldRot * _localRot[boneIndex]));
            }

            var (pPos, pRot) = ComputeWorld(parent);
            return (
                pPos + Vector3.Transform(_localPos[boneIndex], pRot),
                Quaternion.Normalize(pRot * _localRot[boneIndex]));
        }

        private int AddBone(string name, int parent, Vector3 restLocalPos, HumanoidBone canonical)
        {
            var idx = _bones.Count;
            _bones.Add(new BoneDef(name, parent, restLocalPos));
            _canonical[canonical] = idx;
            return idx;
        }

        private readonly record struct BoneDef(string Name, int Parent, Vector3 RestLocalPos);
    }
}
