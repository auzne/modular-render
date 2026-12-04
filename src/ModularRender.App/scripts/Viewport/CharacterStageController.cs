using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.App.Rigging;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Packs;
using ModularRender.Core.Timeline;
using NumVector3 = System.Numerics.Vector3;

namespace ModularRender.App.Viewport;

/// <summary>
/// Manages multiple runtime 3D character rigs inside the <see cref="SubViewport"/>,
/// synchronizing <see cref="CharacterTrack"/> instances, deterministic skeletal poses,
/// world root transforms, and live <c>Head</c>/<c>Chest</c> bone world positions for Director Assist cameras.
/// </summary>
public sealed class CharacterStageController
{
    private readonly Node _sceneParent;
    private readonly IGodotCharacterRigAdapter _rigAdapter;
    private readonly IPackAssetResolver _assetResolver;
    private readonly string _fallbackHumanoidPath;

    private readonly Dictionary<string, RuntimeActor> _actors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CharacterBoneAnchors> _boneAnchorBuffer = new(StringComparer.Ordinal);

    public CharacterStageController(
        Node sceneParent,
        IGodotCharacterRigAdapter rigAdapter,
        IPackAssetResolver assetResolver,
        string fallbackHumanoidPath)
    {
        _sceneParent = sceneParent ?? throw new ArgumentNullException(nameof(sceneParent));
        _rigAdapter = rigAdapter ?? throw new ArgumentNullException(nameof(rigAdapter));
        _assetResolver = assetResolver ?? throw new ArgumentNullException(nameof(assetResolver));
        ArgumentException.ThrowIfNullOrWhiteSpace(fallbackHumanoidPath);
        _fallbackHumanoidPath = fallbackHumanoidPath;
    }

    public IReadOnlyDictionary<string, CharacterBoneAnchors> LatestBoneAnchors => _boneAnchorBuffer;

    /// <summary>
    /// Ensures runtime 3D rigs match <paramref name="project"/>'s character tracks and binds compiled tracks.
    /// Returns true if any rig was added or removed.
    /// </summary>
    public bool SyncTracks(SceneProject project, CompiledTimeline compiledTimeline)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(compiledTimeline);

        var desiredIds = new HashSet<string>(
            project.CharacterTracks.Select(t => t.TrackId),
            StringComparer.Ordinal);

        var removedIds = _actors.Keys.Where(id => !desiredIds.Contains(id)).ToArray();
        var changed = removedIds.Length > 0;

        foreach (var removedId in removedIds)
        {
            var actor = _actors[removedId];
            if (actor.Rig.RootNode.GetParent() is not null)
                actor.Rig.RootNode.GetParent().RemoveChild(actor.Rig.RootNode);
            actor.Rig.RootNode.QueueFree();
            _actors.Remove(removedId);
            _boneAnchorBuffer.Remove(removedId);
        }

        foreach (var compiledChar in compiledTimeline.CharacterTracks)
        {
            var track = compiledChar.Track;
            var modelPath = ResolveCharacterModelPath(track);

            if (!_actors.TryGetValue(track.TrackId, out var actor) ||
                !string.Equals(actor.ModelPath, modelPath, StringComparison.Ordinal))
            {
                if (actor is not null)
                {
                    if (actor.Rig.RootNode.GetParent() is not null)
                        actor.Rig.RootNode.GetParent().RemoveChild(actor.Rig.RootNode);
                    actor.Rig.RootNode.QueueFree();
                }

                var rig = _rigAdapter.LoadCharacter(modelPath);
                rig.RootNode.Name = $"Actor_{track.TrackId}";
                _sceneParent.AddChild(rig.RootNode);

                var player = new CompiledTrackPlayer(rig, _rigAdapter, _assetResolver)
                {
                    ManageRootTransformInternally = false
                };

                var meshes = CollectMeshes(rig.RootNode);
                var chestBoneIdx = FindCanonicalBoneIndex(rig, HumanoidBone.Chest, HumanoidBone.UpperChest, HumanoidBone.Spine);
                var headBoneIdx = FindCanonicalBoneIndex(rig, HumanoidBone.Head, HumanoidBone.Neck, HumanoidBone.Chest);
                var skeletonLocal = ComputeRelativeTransform(rig.RootNode, rig.Skeleton);

                actor = new RuntimeActor(
                    track.TrackId,
                    modelPath,
                    rig,
                    player,
                    meshes,
                    chestBoneIdx,
                    headBoneIdx,
                    skeletonLocal);

                _actors[track.TrackId] = actor;
                changed = true;
            }

            actor.Track = track;
            actor.Player.SetTrack(compiledChar.CompiledGraphTrack.HasErrors ? null : compiledChar.CompiledGraphTrack);
        }

        return changed;
    }

    /// <summary>
    /// Deterministically applies all character poses and world transforms for <paramref name="sample"/>,
    /// returning live world-space <c>Head</c> and <c>Chest</c> bone anchors for Director Assist camera framing.
    /// </summary>
    public IReadOnlyDictionary<string, CharacterBoneAnchors> ApplyCharacterStates(TimelineEvaluationSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        _boneAnchorBuffer.Clear();

        var actorWorldTransforms = new Dictionary<string, (RuntimeActor Actor, EvaluatedCharacterState State, Transform3D SkelWorld)>(
            sample.CharacterStates.Count,
            StringComparer.Ordinal);

        // Pass 1: Pose all characters (multi-layer + lip-sync + prop seat Contact IK).
        foreach (var charState in sample.CharacterStates)
        {
            if (!_actors.TryGetValue(charState.TrackId, out var actor))
                continue;

            actor.Rig.RootNode.Visible = charState.IsVisible;

            var wt = charState.WorldTransform;
            var rootBasis = Basis.FromEuler(new Vector3(0f, Mathf.DegToRad(wt.YawDegrees), 0f))
                .Scaled(Vector3.One * wt.Scale);
            var rootWorld = new Transform3D(rootBasis, new Vector3(wt.Position.X, wt.Position.Y, wt.Position.Z));
            actor.Rig.RootNode.Transform = rootWorld;

            var skelWorld = rootWorld * actor.SkeletonLocalToRoot;
            if (charState.IsVisible && !charState.IsMuted)
                actor.Player.ApplyEvaluatedState(charState, skelWorld, wt.Scale);
            else
                actor.Rig.Skeleton.ResetBonePoses();

            actorWorldTransforms[charState.TrackId] = (actor, charState, skelWorld);
        }

        // Pass 2: Multi-character synchronized hand/limb Contact IK across differing character heights.
        for (var i = 0; i < sample.ActiveSyncPairs.Count; i++)
        {
            var sync = sample.ActiveSyncPairs[i];
            if (!sync.EnableHandContactIk || sync.Weight <= 1e-4f)
                continue;

            if (!actorWorldTransforms.TryGetValue(sync.LeaderCharacterTrackId, out var leaderEntry) ||
                !actorWorldTransforms.TryGetValue(sync.FollowerCharacterTrackId, out var followerEntry))
            {
                continue;
            }

            if (!leaderEntry.State.IsVisible || leaderEntry.State.IsMuted ||
                !followerEntry.State.IsVisible || followerEntry.State.IsMuted)
            {
                continue;
            }

            if (!leaderEntry.Actor.Player.TryGetLimbEndWorldPosition(sync.LeaderContactLimb, leaderEntry.SkelWorld, out var leadHandWorld) ||
                !followerEntry.Actor.Player.TryGetLimbEndWorldPosition(sync.FollowerContactLimb, followerEntry.SkelWorld, out var followHandWorld))
            {
                continue;
            }

            var meetX = (leadHandWorld.X + followHandWorld.X) * 0.5f;
            var meetY = Mathf.Lerp(leadHandWorld.Y, followHandWorld.Y, sync.ContactHeightRatio);
            var meetZ = (leadHandWorld.Z + followHandWorld.Z) * 0.5f;
            var meetWorld = new NumVector3(meetX, meetY, meetZ);

            var leadFwd = leaderEntry.State.WorldTransform.GetForwardVector();
            var leadPole = new NumVector3(-leadFwd.X * 0.4f, -0.85f, -leadFwd.Z * 0.4f);
            leaderEntry.Actor.Player.ApplyContactIkTargets(
                [new ContactIkTarget(sync.LeaderContactLimb, meetWorld, leadPole, sync.Weight)],
                leaderEntry.SkelWorld,
                leaderEntry.State.WorldTransform.Scale);

            var followFwd = followerEntry.State.WorldTransform.GetForwardVector();
            var followPole = new NumVector3(-followFwd.X * 0.4f, -0.85f, -followFwd.Z * 0.4f);
            followerEntry.Actor.Player.ApplyContactIkTargets(
                [new ContactIkTarget(sync.FollowerContactLimb, meetWorld, followPole, sync.Weight)],
                followerEntry.SkelWorld,
                followerEntry.State.WorldTransform.Scale);
        }

        // Pass 3: Compute exact world-space Head and Chest bone positions directly from final posed Skeleton3D.
        foreach (var (trackId, (actor, charState, skelWorld)) in actorWorldTransforms)
        {
            var wt = charState.WorldTransform;
            var chestWorld = actor.ChestBoneIndex >= 0
                ? ToSceneVec3(skelWorld * actor.Rig.Skeleton.GetBoneGlobalPose(actor.ChestBoneIndex).Origin)
                : charState.DefaultAnchors.WorldChestPosition;

            var headWorld = actor.HeadBoneIndex >= 0
                ? ToSceneVec3(skelWorld * actor.Rig.Skeleton.GetBoneGlobalPose(actor.HeadBoneIndex).Origin)
                : charState.DefaultAnchors.WorldHeadPosition;

            _boneAnchorBuffer[trackId] = new CharacterBoneAnchors(
                WorldRootPosition: wt.Position,
                WorldYawDegrees: wt.YawDegrees,
                WorldChestPosition: chestWorld,
                WorldHeadPosition: headWorld,
                Scale: wt.Scale);
        }

        return _boneAnchorBuffer;
    }

    public IEnumerable<(CharacterTrack Track, IReadOnlyList<MeshInstance3D> Meshes)> EnumerateActorMeshes()
    {
        foreach (var actor in _actors.Values)
            yield return (actor.Track, actor.Meshes);
    }

    public LoadedCharacterRig? TryGetRig(string trackId)
    {
        return _actors.TryGetValue(trackId, out var actor) ? actor.Rig : null;
    }

    public string ResolveCharacterModelPath(CharacterTrack track)
    {
        ArgumentNullException.ThrowIfNull(track);

        if (_assetResolver.TryResolveFilePath(track.PackId, track.CharacterAssetPath, out var resolved) &&
            File.Exists(resolved))
        {
            return resolved;
        }

        if (File.Exists(track.CharacterAssetPath))
            return track.CharacterAssetPath;

        return _fallbackHumanoidPath;
    }

    private static int FindCanonicalBoneIndex(LoadedCharacterRig rig, params HumanoidBone[] candidates)
    {
        foreach (var bone in candidates)
        {
            if (rig.BoneMapping.TryGetBoneName(bone, out var boneName) && !string.IsNullOrWhiteSpace(boneName))
            {
                var idx = rig.Skeleton.FindBone(boneName);
                if (idx >= 0)
                    return idx;
            }
        }

        return -1;
    }

    private static List<MeshInstance3D> CollectMeshes(Node root)
    {
        var list = new List<MeshInstance3D>();
        CollectMeshesRecursive(root, list);
        return list;
    }

    private static void CollectMeshesRecursive(Node node, List<MeshInstance3D> output)
    {
        if (node is MeshInstance3D meshInstance)
            output.Add(meshInstance);

        foreach (var child in node.GetChildren())
            CollectMeshesRecursive(child, output);
    }

    private static Transform3D ComputeRelativeTransform(Node3D ancestor, Node3D descendant)
    {
        var chain = new Stack<Node3D>();
        Node? cursor = descendant;
        while (cursor is Node3D n3d && cursor != ancestor)
        {
            chain.Push(n3d);
            cursor = cursor.GetParent();
        }

        var accum = Transform3D.Identity;
        while (chain.Count > 0)
            accum *= chain.Pop().Transform;

        return accum;
    }

    private static SceneVec3 ToSceneVec3(Vector3 v) => new(v.X, v.Y, v.Z);

    private sealed class RuntimeActor
    {
        public RuntimeActor(
            string trackId,
            string modelPath,
            LoadedCharacterRig rig,
            CompiledTrackPlayer player,
            IReadOnlyList<MeshInstance3D> meshes,
            int chestBoneIndex,
            int headBoneIndex,
            Transform3D skeletonLocalToRoot)
        {
            TrackId = trackId;
            ModelPath = modelPath;
            Rig = rig;
            Player = player;
            Meshes = meshes;
            ChestBoneIndex = chestBoneIndex;
            HeadBoneIndex = headBoneIndex;
            SkeletonLocalToRoot = skeletonLocalToRoot;
            Track = new CharacterTrack
            {
                TrackId = trackId,
                DisplayName = trackId,
                GraphId = trackId
            };
        }

        public string TrackId { get; }
        public string ModelPath { get; }
        public LoadedCharacterRig Rig { get; }
        public CompiledTrackPlayer Player { get; }
        public IReadOnlyList<MeshInstance3D> Meshes { get; }
        public int ChestBoneIndex { get; }
        public int HeadBoneIndex { get; }
        public Transform3D SkeletonLocalToRoot { get; }
        public CharacterTrack Track { get; set; }
    }
}
