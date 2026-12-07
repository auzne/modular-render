using System;
using System.Collections.Generic;
using System.Numerics;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Commands;
using ModularRender.Core.Graph;
using ModularRender.Core.Interactions;
using ModularRender.Core.Packs;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class RagdollSimulationTests
{
    [Fact]
    public void RagdollSolver_BakeSpan_IsBitDeterministic_AndMatchesTriggerPoseOnFrame0()
    {
        var skeletonA = new SyntheticHumanoidSkeleton();
        var skeletonB = new SyntheticHumanoidSkeleton();
        var span = new CharacterRagdollSpan
        {
            SpanId = "rag_det",
            StartTime = 0.5f,
            DurationSeconds = 1.5f,
            SimulationFps = 60,
            SubSteps = 4,
            ImpulseVelocity = new SceneVec3(0.4f, 0.8f, -2.2f),
            ImpulseTarget = RagdollImpulseTarget.Torso
        };

        var solver = new RagdollSolver();
        var cacheA = solver.BakeSpan("det_key", span, skeletonA, RagdollWorldColliderSet.Empty, 2.0f, t => skeletonA.PoseStanding(t, forwardSpeed: 1.2f));
        var cacheB = solver.BakeSpan("det_key", span, skeletonB, RagdollWorldColliderSet.Empty, 2.0f, t => skeletonB.PoseStanding(t, forwardSpeed: 1.2f));

        Assert.NotNull(cacheA);
        Assert.NotNull(cacheB);
        Assert.True(cacheA!.HasPositions);
        Assert.Equal(cacheA.FrameCount, cacheB!.FrameCount);
        Assert.Equal(cacheA.BoneCount, cacheB.BoneCount);
        Assert.True(cacheA.BoneCount >= 12);

        // Frame 0 must match exact trigger pose (zero pop on entry).
        skeletonA.PoseStanding(span.StartTime, forwardSpeed: 1.2f);
        var expectedHipsLocalPos = skeletonA.GetBoneLocalPosePosition(skeletonA.FindCanonicalBone(HumanoidBone.Hips));
        var expectedHipsLocalRot = skeletonA.GetBoneLocalPoseRotation(skeletonA.FindCanonicalBone(HumanoidBone.Hips));

        var rotA = new Quaternion[cacheA.BoneCount];
        var posA = new Vector3[cacheA.BoneCount];
        var rotB = new Quaternion[cacheB.BoneCount];
        var posB = new Vector3[cacheB.BoneCount];

        Assert.True(cacheA.SamplePose(span.StartTime, rotA, posA, out var wrotePosA));
        Assert.True(wrotePosA);
        Assert.True(Vector3.Distance(expectedHipsLocalPos, posA[0]) < 1e-4f);
        Assert.True(MathF.Abs(Quaternion.Dot(expectedHipsLocalRot, rotA[0])) > 0.9999f);

        // Every sampled timestamp must be bit-identical across runs.
        for (var f = 0; f < cacheA.FrameCount; f++)
        {
            var t = span.StartTime + (f / cacheA.SampleFps);
            cacheA.SamplePose(t, rotA, posA, out _);
            cacheB.SamplePose(t, rotB, posB, out _);
            for (var b = 0; b < cacheA.BoneCount; b++)
            {
                Assert.Equal(rotA[b], rotB[b]);
                Assert.Equal(posA[b], posB[b]);
                Assert.True(float.IsFinite(rotA[b].X) && float.IsFinite(rotA[b].W));
                Assert.True(float.IsFinite(posA[b].X) && float.IsFinite(posA[b].Y) && float.IsFinite(posA[b].Z));
            }
        }
    }

    [Fact]
    public void RagdollSolver_GravityDrop_FallsAndSettlesAboveFloor()
    {
        var skeleton = new SyntheticHumanoidSkeleton();
        var span = new CharacterRagdollSpan
        {
            SpanId = "rag_drop",
            StartTime = 0.0f,
            DurationSeconds = 1.6f,
            SimulationFps = 60,
            SubSteps = 4,
            FloorHeight = 0.0f,
            CollideWithFloor = true,
            ImpulseVelocity = new SceneVec3(0f, 0f, -0.35f) // Slight nudge so standing rig tips cleanly
        };

        var cache = new RagdollSolver().BakeSpan(
            "drop_key",
            span,
            skeleton,
            RagdollWorldColliderSet.Empty,
            span.EndTime,
            t => skeleton.PoseStanding(t, forwardSpeed: 0f));

        Assert.NotNull(cache);
        var rots = new Quaternion[cache!.BoneCount];
        var pos = new Vector3[cache.BoneCount];

        cache.SamplePose(0.0f, rots, pos, out _);
        var startHipsY = pos[0].Y;

        cache.SamplePose(span.EndTime, rots, pos, out _);
        var endHipsY = pos[0].Y;

        // Character should drop significantly from standing hips (~0.92m) and stay above floor (y >= 0.08m).
        Assert.True(startHipsY > 0.85f);
        Assert.True(endHipsY < startHipsY - 0.35f, $"Expected hips to fall from {startHipsY:F3}m, ended at {endHipsY:F3}m.");
        Assert.True(endHipsY >= 0.08f, $"Expected hips to stay above floor, got {endHipsY:F3}m.");
    }

    [Fact]
    public void RagdollSolver_InheritsVelocity_AndRespondsToDirectionalImpulse()
    {
        var skelStill = new SyntheticHumanoidSkeleton();
        var skelRunning = new SyntheticHumanoidSkeleton();
        var skelShoved = new SyntheticHumanoidSkeleton();

        var baseSpan = new CharacterRagdollSpan
        {
            SpanId = "rag_vel",
            StartTime = 0.5f,
            DurationSeconds = 1.0f,
            SimulationFps = 60,
            SubSteps = 4,
            InheritVelocityScale = 1.0f
        };

        var shoveSpan = baseSpan with
        {
            SpanId = "rag_shove",
            ImpulseVelocity = new SceneVec3(0f, 1.5f, -5.0f),
            ImpulseTarget = RagdollImpulseTarget.Torso
        };

        var solver = new RagdollSolver();
        var cacheStill = solver.BakeSpan("k1", baseSpan, skelStill, RagdollWorldColliderSet.Empty, 1.5f, t => skelStill.PoseStanding(t, forwardSpeed: 0f));
        var cacheRunning = solver.BakeSpan("k2", baseSpan, skelRunning, RagdollWorldColliderSet.Empty, 1.5f, t => skelRunning.PoseStanding(t, forwardSpeed: 3.0f));
        var cacheShoved = solver.BakeSpan("k3", shoveSpan, skelShoved, RagdollWorldColliderSet.Empty, 1.5f, t => skelShoved.PoseStanding(t, forwardSpeed: 0f));

        Assert.NotNull(cacheStill);
        Assert.NotNull(cacheRunning);
        Assert.NotNull(cacheShoved);

        Vector3 SampleWorldHips(SyntheticHumanoidSkeleton skel, BakedBonePoseCache cache, float forwardSpeed, float time)
        {
            skel.PoseStanding(time, forwardSpeed);
            var r = new Quaternion[cache.BoneCount];
            var p = new Vector3[cache.BoneCount];
            cache.SamplePose(time, r, p, out _);
            skel.SetBoneLocalPose(skel.FindCanonicalBone(HumanoidBone.Hips), p[0], r[0]);
            return skel.GetBoneWorldPosition(skel.FindCanonicalBone(HumanoidBone.Hips));
        }

        // Running character at startTime=0.5s starts at Z=1.5m and flies further forward (+Z) than start Z.
        var runStartWorld = SampleWorldHips(skelRunning, cacheRunning!, 3.0f, 0.5f);
        var runEndWorld = SampleWorldHips(skelRunning, cacheRunning!, 3.0f, 1.5f);
        var stillStartWorld = SampleWorldHips(skelStill, cacheStill!, 0f, 0.5f);
        var stillEndWorld = SampleWorldHips(skelStill, cacheStill!, 0f, 1.5f);
        var shovedEndWorld = SampleWorldHips(skelShoved, cacheShoved!, 0f, 1.5f);

        Assert.True(runEndWorld.Z - runStartWorld.Z > 0.6f, $"Expected inherited +Z travel > 0.6m, got {runEndWorld.Z - runStartWorld.Z:F3}m.");
        Assert.True(shovedEndWorld.Z < stillEndWorld.Z - 0.8f, $"Expected backward impulse to push Z < {stillEndWorld.Z - 0.8f:F3}m, got {shovedEndWorld.Z:F3}m (still start {stillStartWorld.Z:F3}m).");
    }

    [Fact]
    public void RagdollSolver_MuscleStiffness_ResistsCollapseMoreThanLimp()
    {
        var skelLimp = new SyntheticHumanoidSkeleton();
        var skelActive = new SyntheticHumanoidSkeleton();

        var limpSpan = new CharacterRagdollSpan
        {
            SpanId = "rag_limp",
            StartTime = 0.0f,
            DurationSeconds = 0.6f,
            MuscleStiffness = 0.0f,
            ImpulseVelocity = new SceneVec3(0f, 0f, -1.8f),
            ImpulseTarget = RagdollImpulseTarget.Torso
        };

        var activeSpan = limpSpan with
        {
            SpanId = "rag_active",
            MuscleStiffness = 0.65f
        };

        var solver = new RagdollSolver();
        var cacheLimp = solver.BakeSpan("kl", limpSpan, skelLimp, RagdollWorldColliderSet.Empty, 0.6f, t => skelLimp.PoseStanding(t, 0f));
        var cacheActive = solver.BakeSpan("ka", activeSpan, skelActive, RagdollWorldColliderSet.Empty, 0.6f, t => skelActive.PoseStanding(t, 0f));

        Assert.NotNull(cacheLimp);
        Assert.NotNull(cacheActive);

        float SampleHeadAboveHips(SyntheticHumanoidSkeleton skel, BakedBonePoseCache cache, float time)
        {
            skel.PoseStanding(time, 0f);
            var r = new Quaternion[cache.BoneCount];
            var p = new Vector3[cache.BoneCount];
            cache.SamplePose(time, r, p, out _);
            for (var i = 0; i < cache.BoneCount; i++)
            {
                var idx = skel.FindBone(cache.BoneNames[i]);
                if (idx >= 0)
                    skel.SetBoneLocalPose(idx, p[i], r[i]);
            }

            var headY = skel.GetBoneWorldPosition(skel.FindCanonicalBone(HumanoidBone.Head)).Y;
            var hipsY = skel.GetBoneWorldPosition(skel.FindCanonicalBone(HumanoidBone.Hips)).Y;
            return headY - hipsY;
        }

        // At 0.45s, the active muscle-tone ragdoll should keep its head/torso more aligned with the animated upright offset.
        var limpDiff = SampleHeadAboveHips(skelLimp, cacheLimp!, 0.45f);
        var activeDiff = SampleHeadAboveHips(skelActive, cacheActive!, 0.45f);
        Assert.True(activeDiff > limpDiff, $"Expected active muscle ragdoll head-hips delta ({activeDiff:F3}) > limp ({limpDiff:F3}).");
    }

    [Fact]
    public void RagdollSolver_CollidesWithSceneProps_AndSceneryTriangles()
    {
        // 1. Studio Table directly under a character dropped from y=1.1m should catch them around tabletop y=0.76m.
        var table = SceneProp.CreatePreset("table_1", ScenePropKind.Table, new SceneTransform(SceneVec3.Zero, 0f, 1f));
        var propBoxes = ScenePropColliderExtractor.ExtractPropColliders([table]);
        Assert.Equal(5, propBoxes.Count); // Tabletop + 4 legs

        var skelProp = new SyntheticHumanoidSkeleton(rootElevationY: 1.0f);
        var propSpan = new CharacterRagdollSpan
        {
            SpanId = "rag_prop",
            StartTime = 0.0f,
            DurationSeconds = 1.2f,
            CollideWithProps = true,
            CollideWithFloor = true
        };

        var propCache = new RagdollSolver().BakeSpan(
            "prop_col",
            propSpan,
            skelProp,
            new RagdollWorldColliderSet(propBoxes, []),
            1.2f,
            t => skelProp.PoseStanding(t, 0f));
        Assert.NotNull(propCache);

        var r = new Quaternion[propCache!.BoneCount];
        var p = new Vector3[propCache.BoneCount];
        propCache.SamplePose(1.2f, r, p, out _);
        skelProp.PoseStanding(1.2f, 0f);
        skelProp.SetBoneLocalPose(skelProp.FindCanonicalBone(HumanoidBone.Hips), p[0], r[0]);
        var hipsOnTableY = skelProp.GetBoneWorldPosition(skelProp.FindCanonicalBone(HumanoidBone.Hips)).Y;
        Assert.True(hipsOnTableY > 0.72f, $"Expected table (0.76m) to catch ragdoll hips, got {hipsOnTableY:F3}m.");

        // 2. Large elevated scenery platform at y = 1.25m (testing both large-triangle routing & triangle collision).
        var yPlat = 1.25f;
        var sceneryTris = new RagdollTriangleCollider[]
        {
            new(new Vector3(-25f, yPlat, -25f), new Vector3(25f, yPlat, -25f), new Vector3(25f, yPlat, 25f)),
            new(new Vector3(-25f, yPlat, -25f), new Vector3(25f, yPlat, 25f), new Vector3(-25f, yPlat, 25f))
        };

        var skelScenery = new SyntheticHumanoidSkeleton(rootElevationY: 1.5f);
        var scenerySpan = new CharacterRagdollSpan
        {
            SpanId = "rag_scenery",
            StartTime = 0.0f,
            DurationSeconds = 1.2f,
            CollideWithScenery = true,
            CollideWithFloor = true
        };

        var sceneryCache = new RagdollSolver().BakeSpan(
            "scenery_col",
            scenerySpan,
            skelScenery,
            new RagdollWorldColliderSet([], sceneryTris),
            1.2f,
            t => skelScenery.PoseStanding(t, 0f));
        Assert.NotNull(sceneryCache);

        sceneryCache!.SamplePose(1.2f, r, p, out _);
        skelScenery.PoseStanding(1.2f, 0f);
        skelScenery.SetBoneLocalPose(skelScenery.FindCanonicalBone(HumanoidBone.Hips), p[0], r[0]);
        var hipsOnSceneryY = skelScenery.GetBoneWorldPosition(skelScenery.FindCanonicalBone(HumanoidBone.Hips)).Y;
        Assert.True(hipsOnSceneryY > 1.20f, $"Expected elevated scenery platform (1.25m) to catch ragdoll hips, got {hipsOnSceneryY:F3}m.");
    }

    [Fact]
    public void SpringBoneSolver_LayersDeterministicallyOnTopOfBakedRagdoll()
    {
        var skeleton = new SyntheticHumanoidSkeleton(includeHairChain: true);
        var ragdollSpan = new CharacterRagdollSpan
        {
            SpanId = "rag_hair",
            StartTime = 0.0f,
            DurationSeconds = 1.0f,
            ImpulseVelocity = new SceneVec3(0f, 0f, -2.5f)
        };

        var ragdollCache = new RagdollSolver().BakeSpan(
            "rag_for_hair",
            ragdollSpan,
            skeleton,
            RagdollWorldColliderSet.Empty,
            1.0f,
            t => skeleton.PoseStanding(t, 0f));
        Assert.NotNull(ragdollCache);

        var hairRig = new SecondaryMotionRigDefinition
        {
            SourceFormat = "TestHair",
            Chains =
            [
                new SpringBoneChainDefinition
                {
                    Name = "Ponytail",
                    Joints =
                    [
                        new SpringBoneJointDefinition { BoneName = "Hair_0", Stiffness = 0.6f, DragForce = 0.35f, GravityPower = 0.8f },
                        new SpringBoneJointDefinition { BoneName = "Hair_1", Stiffness = 0.5f, DragForce = 0.35f, GravityPower = 0.8f }
                    ]
                }
            ]
        };

        var rScratch = new Quaternion[ragdollCache!.BoneCount];
        var pScratch = new Vector3[ragdollCache.BoneCount];
        var springCache = new SpringBoneSolver().BakeTimeline(
            "hair_on_ragdoll",
            hairRig,
            skeleton,
            new SecondaryMotionSettings { Enabled = true, SimulationFps = 60, WarmupSeconds = 0.1f },
            durationSeconds: 1.0f,
            applyAnimatedPoseAtTime: t =>
            {
                skeleton.PoseStanding(t, 0f);
                if (ragdollCache.SamplePose(t, rScratch, pScratch, out _))
                {
                    for (var i = 0; i < ragdollCache.BoneCount; i++)
                    {
                        var idx = skeleton.FindBone(ragdollCache.BoneNames[i]);
                        if (idx >= 0)
                            skeleton.SetBoneLocalPose(idx, pScratch[i], rScratch[i]);
                    }
                }
            });

        Assert.NotNull(springCache);
        Assert.Equal(2, springCache!.BoneCount);

        // Hair bone rotation should respond dynamically during the fall (not frozen at identity).
        var qStart = springCache.GetFrameBoneRotation(0, 0);
        var qMid = springCache.GetFrameBoneRotation(20, 0);
        var angleDelta = 2f * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(qStart, qMid)), 0f, 1f));
        Assert.True(angleDelta > 0.05f, $"Expected hair spring bone to react to ragdoll fall, delta was {angleDelta:F4} rad.");
    }

    [Fact]
    public void RagdollSpanEvaluator_AndCommands_AndJsonRoundTrip_WorkDeterministically()
    {
        var project = new SceneProject("rag_proj", "Ragdoll Test", frameRate: 30);
        var track = new CharacterTrack
        {
            TrackId = "hero",
            DisplayName = "Hero",
            GraphId = "g_hero"
        };
        project.AddCharacterTrack(track);

        var history = new CommandHistory();
        var span = new CharacterRagdollSpan
        {
            SpanId = "rag_1",
            Label = "Knockback",
            StartTime = 1.0f,
            DurationSeconds = 2.0f,
            BlendOutSeconds = 0.4f,
            ImpulseVelocity = new SceneVec3(0f, 1.0f, -3.5f),
            ImpulseTarget = RagdollImpulseTarget.Torso,
            MuscleStiffness = 0.2f
        };

        history.Execute(new AddCharacterRagdollSpanCommand(project, "hero", span), allowMerge: false);
        Assert.Single(project.TryGetCharacterTrack("hero")!.RagdollSpans);

        // Coalesced update via TryMerge
        history.Execute(new UpdateCharacterRagdollSpanCommand(project, "hero", span with { StartTime = 1.2f }));
        history.Execute(new UpdateCharacterRagdollSpanCommand(project, "hero", span with { StartTime = 1.5f }));
        Assert.Equal(1.5f, project.TryGetCharacterRagdollSpan("hero", "rag_1")!.StartTime);

        // Evaluate blend weights: before span = 0, inside = 1, during blend-out = (0, 1), after = 0.
        var curTrack = project.TryGetCharacterTrack("hero")!;
        Assert.False(RagdollSpanEvaluator.EvaluateAtTime(curTrack, 1.0f, 5.0f).IsActive);
        Assert.Equal(1.0f, RagdollSpanEvaluator.EvaluateAtTime(curTrack, 2.0f, 5.0f).BlendWeight, 3);
        var midBlendOut = RagdollSpanEvaluator.EvaluateAtTime(curTrack, 3.3f, 5.0f).BlendWeight;
        Assert.True(midBlendOut > 0.1f && midBlendOut < 0.9f, $"Expected smooth blend-out weight in (0.1, 0.9), got {midBlendOut:F3}.");
        Assert.False(RagdollSpanEvaluator.EvaluateAtTime(curTrack, 3.6f, 5.0f).IsActive);

        // HoldUntilEnd stays 1.0 all the way to timeline duration.
        history.Execute(new UpdateCharacterRagdollSpanCommand(project, "hero", curTrack.RagdollSpans[0] with { HoldUntilEnd = true }), allowMerge: false);
        var holdTrack = project.TryGetCharacterTrack("hero")!;
        Assert.Equal(1.0f, RagdollSpanEvaluator.EvaluateAtTime(holdTrack, 8.0f, 10.0f).BlendWeight, 3);

        // JSON persistence round-trip
        var json = project.ToJson();
        var reloaded = SceneProject.FromJson(json);
        var reloadedSpan = reloaded.TryGetCharacterRagdollSpan("hero", "rag_1");
        Assert.NotNull(reloadedSpan);
        Assert.Equal("Knockback", reloadedSpan!.Label);
        Assert.Equal(-3.5f, reloadedSpan.ImpulseVelocity.Z);
        Assert.Equal(0.2f, reloadedSpan.MuscleStiffness);
        Assert.True(reloadedSpan.HoldUntilEnd);

        // TimelineCompiler extends TotalDuration to cover ragdoll spans
        var lib = new AnimationLibrary();
        var compiled = TimelineCompiler.Compile(reloaded, lib, CompatibilityGraph.Build(lib));
        Assert.True(compiled.TotalDuration >= 3.5f);

        // Undo removes HoldUntilEnd, then coalesced StartTime edit, then Remove + Undo restore
        history.Undo();
        Assert.False(project.TryGetCharacterRagdollSpan("hero", "rag_1")!.HoldUntilEnd);
        history.Undo();
        Assert.Equal(1.0f, project.TryGetCharacterRagdollSpan("hero", "rag_1")!.StartTime);
        history.Execute(new RemoveCharacterRagdollSpanCommand(project, "hero", "rag_1"), allowMerge: false);
        Assert.Empty(project.TryGetCharacterTrack("hero")!.RagdollSpans);
        history.Undo();
        Assert.Single(project.TryGetCharacterTrack("hero")!.RagdollSpans);
    }

    /// <summary>
    /// Engine-agnostic synthetic humanoid skeleton implementing both <see cref="IRagdollSkeletonAdapter"/>
    /// and <see cref="ISpringBoneSkeletonAdapter"/> for pure-C# deterministic physics unit tests.
    /// </summary>
    private sealed class SyntheticHumanoidSkeleton : IRagdollSkeletonAdapter, ISpringBoneSkeletonAdapter
    {
        private readonly List<BoneDef> _bones = [];
        private readonly Dictionary<HumanoidBone, int> _canonical = [];
        private readonly Dictionary<string, int> _byName = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<int>[] _children;
        private readonly Vector3[] _localPos;
        private readonly Quaternion[] _localRot;
        private readonly float _rootElevationY;
        private Vector3 _rootWorldPos;
        private Quaternion _rootWorldRot = Quaternion.Identity;

        public SyntheticHumanoidSkeleton(float rootElevationY = 0f, bool includeHairChain = false)
        {
            _rootElevationY = rootElevationY;

            // Canonical humanoid facing +Z (Left = +X, Right = -X, Up = +Y) matching Godot/VRM convention.
            var hips = AddBone("Hips", -1, new Vector3(0f, 0.92f, 0f), HumanoidBone.Hips);
            var spine = AddBone("Spine", hips, new Vector3(0f, 0.14f, 0f), HumanoidBone.Spine);
            var chest = AddBone("Chest", spine, new Vector3(0f, 0.22f, 0f), HumanoidBone.Chest);
            var neck = AddBone("Neck", chest, new Vector3(0f, 0.18f, 0f), HumanoidBone.Neck);
            var head = AddBone("Head", neck, new Vector3(0f, 0.11f, 0f), HumanoidBone.Head);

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

            if (includeHairChain)
            {
                var h0 = AddBone("Hair_0", head, new Vector3(0f, 0.04f, -0.10f));
                AddBone("Hair_1", h0, new Vector3(0f, -0.16f, -0.04f));
            }

            _children = new List<int>[_bones.Count];
            _localPos = new Vector3[_bones.Count];
            _localRot = new Quaternion[_bones.Count];
            for (var i = 0; i < _bones.Count; i++)
                _children[i] = [];
            for (var i = 0; i < _bones.Count; i++)
            {
                if (_bones[i].Parent >= 0)
                    _children[_bones[i].Parent].Add(i);
            }

            PoseStanding(0f, 0f);
        }

        public int BoneCount => _bones.Count;

        public void PoseStanding(float timeSeconds, float forwardSpeed)
        {
            _rootWorldPos = new Vector3(0f, _rootElevationY, timeSeconds * forwardSpeed);
            _rootWorldRot = Quaternion.Identity;
            for (var i = 0; i < _bones.Count; i++)
            {
                _localPos[i] = _bones[i].RestLocalPos;
                _localRot[i] = Quaternion.Identity;
            }
        }

        public int FindCanonicalBone(HumanoidBone bone) => _canonical.TryGetValue(bone, out var idx) ? idx : -1;
        public int FindBone(string boneName) => _byName.TryGetValue(boneName, out var idx) ? idx : -1;
        public string GetBoneName(int boneIndex) => _bones[boneIndex].Name;
        public int GetBoneParent(int boneIndex) => _bones[boneIndex].Parent;
        public IReadOnlyList<int> GetBoneChildren(int boneIndex) => _children[boneIndex];
        public Vector3 GetBoneLocalRestPosition(int boneIndex) => _bones[boneIndex].RestLocalPos;
        public Quaternion GetBoneLocalRestRotation(int boneIndex) => Quaternion.Identity;
        public Vector3 GetBoneLocalPosePosition(int boneIndex) => _localPos[boneIndex];
        public Quaternion GetBoneLocalPoseRotation(int boneIndex) => _localRot[boneIndex];
        public Vector3 GetRootWorldPosition() => _rootWorldPos;
        public Quaternion GetRootWorldRotation() => _rootWorldRot;
        public float GetWorldScale() => 1.0f;

        public Vector3 GetBoneWorldPosition(int boneIndex)
        {
            var (pos, _) = ComputeWorldTransform(boneIndex);
            return pos;
        }

        public Quaternion GetBoneWorldRotation(int boneIndex)
        {
            var (_, rot) = ComputeWorldTransform(boneIndex);
            return rot;
        }

        public void SetBoneLocalPose(int boneIndex, Vector3 localPosition, Quaternion localRotation)
        {
            _localPos[boneIndex] = localPosition;
            _localRot[boneIndex] = Quaternion.Normalize(localRotation);
        }

        public void SetBoneLocalPoseRotation(int boneIndex, Quaternion localRotation)
        {
            _localRot[boneIndex] = Quaternion.Normalize(localRotation);
        }

        private (Vector3 Pos, Quaternion Rot) ComputeWorldTransform(int boneIndex)
        {
            var parent = _bones[boneIndex].Parent;
            if (parent < 0)
            {
                var wp = _rootWorldPos + Vector3.Transform(_localPos[boneIndex], _rootWorldRot);
                var wr = Quaternion.Normalize(_rootWorldRot * _localRot[boneIndex]);
                return (wp, wr);
            }

            var (pPos, pRot) = ComputeWorldTransform(parent);
            var pos = pPos + Vector3.Transform(_localPos[boneIndex], pRot);
            var rot = Quaternion.Normalize(pRot * _localRot[boneIndex]);
            return (pos, rot);
        }

        private int AddBone(string name, int parent, Vector3 restLocalPos, HumanoidBone? canonical = null)
        {
            var idx = _bones.Count;
            _bones.Add(new BoneDef(name, parent, restLocalPos));
            _byName[name] = idx;
            if (canonical is HumanoidBone hb)
                _canonical[hb] = idx;
            return idx;
        }

        private readonly record struct BoneDef(string Name, int Parent, Vector3 RestLocalPos);
    }
}
