using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.App.Viewport;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;
using ModularRender.Core.Physics;
using ModularRender.Core.Rigging;
using NumQuaternion = System.Numerics.Quaternion;
using NumVector3 = System.Numerics.Vector3;

namespace ModularRender.App.Rigging;

/// <summary>
/// Phase 1 <see cref="ICharacterRigAdapter"/> implementation backed by glTF 2.0 (<c>.glb</c>/<c>.gltf</c>)
/// and Godot's <see cref="SkeletonProfileHumanoid"/> + <see cref="BoneMap"/>, using true rest-pose delta
/// retargeting across differing humanoid bind poses and proportions.
/// </summary>
public sealed class GltfHumanoidRigAdapter : IGodotCharacterRigAdapter
{
    private readonly Dictionary<string, RawClipBundle> _rawClipCache = new(StringComparer.Ordinal);

    public string FormatName => "glTF 2.0 / VRM / FBX (SkeletonProfileHumanoid)";

    public IReadOnlyList<string> SupportedExtensions { get; } = [".glb", ".gltf", ".vrm", ".fbx"];

    public bool CanLoad(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return false;

        var ext = Path.GetExtension(filePath);
        return SupportedExtensions.Any(supported => string.Equals(supported, ext, StringComparison.OrdinalIgnoreCase));
    }

    public RigBoneMapping InspectRig(string filePath)
        => InspectRig(filePath, boneMappingOverrides: null);

    public RigBoneMapping InspectRig(
        string filePath,
        IReadOnlyDictionary<HumanoidBone, string>? boneMappingOverrides)
    {
        VrmMetadataParser.TryParseFile(filePath, out var vrmMeta);
        var sceneRoot = LoadGltfScene(filePath);
        try
        {
            var skeleton = FindFirstNodeOfType<Skeleton3D>(sceneRoot)
                ?? throw new InvalidDataException($"No Skeleton3D found in glTF file '{filePath}'.");

            var charName = !string.IsNullOrWhiteSpace(vrmMeta?.Title) ? vrmMeta.Title! : sceneRoot.Name.ToString();
            return BuildBoneMapping(charName, filePath, skeleton, vrmMeta, boneMappingOverrides);
        }
        finally
        {
            sceneRoot.Free();
        }
    }

    public LoadedCharacterRig LoadCharacter(string filePath)
        => LoadCharacter(filePath, boneMappingOverrides: null);

    public LoadedCharacterRig LoadCharacter(
        string filePath,
        IReadOnlyDictionary<HumanoidBone, string>? boneMappingOverrides)
    {
        VrmMetadataParser.TryParseFile(filePath, out var vrmMeta);
        var sceneRoot = LoadGltfScene(filePath);
        var rootNode = sceneRoot as Node3D ?? WrapInNode3D(sceneRoot);

        var skeleton = FindFirstNodeOfType<Skeleton3D>(rootNode)
            ?? throw new InvalidDataException($"No Skeleton3D found in character file '{filePath}'.");

        var charName = !string.IsNullOrWhiteSpace(vrmMeta?.Title) ? vrmMeta.Title! : rootNode.Name.ToString();
        var mapping = BuildBoneMapping(charName, filePath, skeleton, vrmMeta, boneMappingOverrides);
        var profile = new SkeletonProfileHumanoid();
        var boneMap = new BoneMap { Profile = profile };

        foreach (var (canonicalBone, skeletonBoneName) in mapping.MappedBones)
        {
            boneMap.SetSkeletonBoneName(HumanoidBoneMap.GetCanonicalName(canonicalBone), skeletonBoneName);
        }

        var animPlayer = FindFirstNodeOfType<AnimationPlayer>(rootNode);
        if (animPlayer is null)
        {
            animPlayer = new AnimationPlayer { Name = "ModularAnimationPlayer" };
            rootNode.AddChild(animPlayer);
        }

        if (vrmMeta is not null && vrmMeta.MToonMaterials.Count > 0)
            ApplyVrmMToonMaterialHints(rootNode, vrmMeta.MToonMaterials);

        var hasAuthoredTextures = DetectAuthoredTexturedMaterials(rootNode) ||
                                  (vrmMeta is not null && vrmMeta.MToonMaterials.Count > 0);
        var meshParts = CollectMeshPartBindings(rootNode);

        var skeletonRelPath = ComputeRelativePath(rootNode, skeleton);

        return new LoadedCharacterRig
        {
            RootNode = rootNode,
            Skeleton = skeleton,
            AnimationPlayer = animPlayer,
            HumanoidProfile = profile,
            BoneMap = boneMap,
            BoneMapping = mapping,
            SkeletonPathFromAnimationRoot = skeletonRelPath,
            VrmMetadata = vrmMeta,
            SecondaryMotionRig = vrmMeta?.SecondaryMotionRig ?? SecondaryMotionRigDefinition.Empty,
            MeshParts = meshParts,
            HasAuthoredTexturedMaterials = hasAuthoredTextures
        };
    }

    public Animation? LoadAndRetargetClip(
        string clipFilePath,
        string clipName,
        LoadedCharacterRig targetRig,
        bool mirror = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clipFilePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(clipName);
        ArgumentNullException.ThrowIfNull(targetRig);

        var bundle = GetOrLoadRawClipBundle(clipFilePath);
        if (!TrySelectClip(bundle.Clips, clipName, out var sourceClip) || sourceClip is null)
            return null;

        return RetargetAnimation(sourceClip, bundle, targetRig, mirror);
    }

    internal Dictionary<string, Animation> GetOrLoadRawClips(string glbPath)
    {
        return GetOrLoadRawClipBundle(glbPath).Clips;
    }

    public void InvalidateClipCache(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return;

        try
        {
            _rawClipCache.Remove(Path.GetFullPath(filePath));
        }
        catch (Exception)
        {
            // Ignore malformed paths.
        }
    }

    /// <summary>
    /// Lists all animation clips and their raw durations (seconds) stored in a <c>.glb</c>, <c>.gltf</c>,
    /// <c>.fbx</c>, <c>.vmd</c>, or <c>.vpd</c> motion file.
    /// </summary>
    public IReadOnlyList<(string ClipName, float DurationSeconds)> ListClipSummaries(string clipFilePath)
    {
        if (string.IsNullOrWhiteSpace(clipFilePath) || !File.Exists(clipFilePath))
            return [];

        var bundle = GetOrLoadRawClipBundle(clipFilePath);
        return bundle.Clips
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => (kv.Key, MathF.Max(0.05f, (float)kv.Value.Length)))
            .ToArray();
    }

    /// <summary>
    /// Samples a uniform canonical humanoid pose sequence from <paramref name="clipFilePath"/> /
    /// <paramref name="clipName"/> for deterministic motion energy, loop slicing, and neutral-point analysis.
    /// </summary>
    public IReadOnlyList<ClipPoseFrame> SampleClipPoseSequence(
        string clipFilePath,
        string clipName,
        float sampleFps = 20f)
    {
        if (string.IsNullOrWhiteSpace(clipFilePath) || !File.Exists(clipFilePath))
            return [];

        var bundle = GetOrLoadRawClipBundle(clipFilePath);
        if (!TrySelectClip(bundle.Clips, clipName, out var clip) || clip is null)
            return [];

        var length = MathF.Max(0f, (float)clip.Length);
        if (length <= 1e-4f)
            return [];

        var clampedFps = Math.Clamp(sampleFps, 5f, 60f);
        var stepCount = Math.Clamp((int)MathF.Ceiling(length * clampedFps), 2, 480);
        var frames = new List<ClipPoseFrame>(stepCount + 1);
        for (var i = 0; i <= stepCount; i++)
        {
            var t = (length * i) / stepCount;
            var pose = SampleCanonicalPoseFromClip(clip, bundle, t);
            frames.Add(new ClipPoseFrame(t, pose));
        }

        return frames;
    }

    /// <summary>
    /// Samples a rig-independent canonical <see cref="ModularRender.Core.Graph.BoundaryPoseSnapshot"/>
    /// from <paramref name="clipFilePath"/> / <paramref name="clipName"/> at <paramref name="normalizedTime"/> in [0, 1],
    /// optionally scoped to <c>[trimStartSeconds, trimEndSeconds]</c>.
    /// </summary>
    public ModularRender.Core.Graph.BoundaryPoseSnapshot? SampleCanonicalBoundaryPose(
        string clipFilePath,
        string clipName,
        float normalizedTime,
        float? trimStartSeconds = null,
        float? trimEndSeconds = null)
    {
        if (string.IsNullOrWhiteSpace(clipFilePath) || !File.Exists(clipFilePath))
            return null;

        var bundle = GetOrLoadRawClipBundle(clipFilePath);
        if (!TrySelectClip(bundle.Clips, clipName, out var clip) || clip is null)
            return null;

        var rawLength = MathF.Max(0f, (float)clip.Length);
        var start = trimStartSeconds is float ts && float.IsFinite(ts) && ts > 0f
            ? Math.Clamp(ts, 0f, rawLength)
            : 0f;
        var end = trimEndSeconds is float te && float.IsFinite(te) && te > start
            ? Math.Clamp(te, start, rawLength)
            : rawLength;
        var sampleTime = start + (Math.Clamp(normalizedTime, 0f, 1f) * MathF.Max(0f, end - start));

        return SampleCanonicalPoseFromClip(clip, bundle, sampleTime);
    }

    /// <summary>
    /// Samples a rig-independent canonical pose at an explicit raw timestamp <paramref name="sampleTimeSeconds"/>.
    /// </summary>
    public ModularRender.Core.Graph.BoundaryPoseSnapshot? SampleCanonicalPoseAtTime(
        string clipFilePath,
        string clipName,
        float sampleTimeSeconds)
    {
        if (string.IsNullOrWhiteSpace(clipFilePath) || !File.Exists(clipFilePath))
            return null;

        var bundle = GetOrLoadRawClipBundle(clipFilePath);
        if (!TrySelectClip(bundle.Clips, clipName, out var clip) || clip is null)
            return null;

        var rawLength = MathF.Max(0f, (float)clip.Length);
        return SampleCanonicalPoseFromClip(clip, bundle, Math.Clamp(sampleTimeSeconds, 0f, rawLength));
    }

    private static ModularRender.Core.Graph.BoundaryPoseSnapshot SampleCanonicalPoseFromClip(
        Animation clip,
        RawClipBundle bundle,
        float sampleTime)
    {
        var rotations = new Dictionary<HumanoidBone, NumQuaternion>();
        float? normalizedHipsHeight = null;

        var trackCount = clip.GetTrackCount();
        for (var t = 0; t < trackCount; t++)
        {
            var trackType = clip.TrackGetType(t);
            if (trackType is not (Animation.TrackType.Rotation3D or Animation.TrackType.Position3D))
                continue;

            var rawBoneName = ExtractBoneNameFromTrackPath(clip.TrackGetPath(t));
            if (string.IsNullOrWhiteSpace(rawBoneName) || !HumanoidBoneMap.TryMatchBoneName(rawBoneName, out var canonical))
                continue;

            if (clip.TrackGetKeyCount(t) == 0)
                continue;

            if (trackType == Animation.TrackType.Rotation3D)
            {
                var rawRot = ToNumerics(clip.RotationTrackInterpolate(t, sampleTime));
                if (bundle.SourceRests.TryGetValue(canonical, out var sourceRest))
                {
                    rotations[canonical] = HumanoidRetargetMath.RetargetLocalRotation(
                        sourceLocalRotation: rawRot,
                        sourceParentWorldRest: sourceRest.ParentWorldRestRotation,
                        sourceBoneWorldRest: sourceRest.BoneWorldRestRotation,
                        targetParentWorldRest: NumQuaternion.Identity,
                        targetBoneWorldRest: NumQuaternion.Identity,
                        mirror: false);
                }
                else
                {
                    rotations[canonical] = rawRot;
                }
            }
            else if (trackType == Animation.TrackType.Position3D && canonical == HumanoidBone.Hips)
            {
                var pos = clip.PositionTrackInterpolate(t, sampleTime);
                if (bundle.SourceHipHeight > 1e-3f)
                    normalizedHipsHeight = pos.Y / bundle.SourceHipHeight;
            }
        }

        if (normalizedHipsHeight is null && bundle.SourceHipHeight > 1e-3f)
            normalizedHipsHeight = 1.0f;

        return new ModularRender.Core.Graph.BoundaryPoseSnapshot(rotations, normalizedHipsHeight);
    }

    private RawClipBundle GetOrLoadRawClipBundle(string glbPath)
    {
        var fullPath = Path.GetFullPath(glbPath);
        if (_rawClipCache.TryGetValue(fullPath, out var cached))
            return cached;

        if (MmdMotionParser.IsMmdMotionOrPosePath(fullPath))
        {
            var mmdBundle = BuildMmdMotionClipBundle(fullPath);
            _rawClipCache[fullPath] = mmdBundle;
            return mmdBundle;
        }

        if (BvhMotionParser.IsBvhFilePath(fullPath))
        {
            var bvhBundle = BuildBvhMotionClipBundle(fullPath);
            _rawClipCache[fullPath] = bvhBundle;
            return bvhBundle;
        }

        var sceneRoot = LoadGltfScene(fullPath);
        var clips = new Dictionary<string, Animation>(StringComparer.OrdinalIgnoreCase);
        var sourceRests = new Dictionary<HumanoidBone, BoneRestFrame>();
        var sourceRestsByRawName = new Dictionary<string, BoneRestFrame>(StringComparer.OrdinalIgnoreCase);
        var sourceHipHeight = 0f;

        try
        {
            var player = FindFirstNodeOfType<AnimationPlayer>(sceneRoot);
            if (player is not null)
            {
                foreach (var animName in player.GetAnimationList())
                {
                    var anim = player.GetAnimation(animName);
                    if (anim is not null)
                        clips[animName] = (Animation)anim.Duplicate(true);
                }
            }

            ExtractSourceRestFrames(sceneRoot, sourceRests, sourceRestsByRawName, out sourceHipHeight);
        }
        finally
        {
            sceneRoot.Free();
        }

        var bundle = new RawClipBundle(clips, sourceRests, sourceRestsByRawName, sourceHipHeight);
        _rawClipCache[fullPath] = bundle;
        return bundle;
    }

    private static RawClipBundle BuildBvhMotionClipBundle(string fullPath)
    {
        var doc = BvhMotionParser.ParseFile(fullPath);
        var duration = MathF.Max(0.05f, doc.DurationSeconds);
        var anim = new Animation
        {
            Length = duration,
            Step = doc.FrameTimeSeconds,
            LoopMode = doc.IsPose ? Animation.LoopModeEnum.Linear : Animation.LoopModeEnum.None
        };

        var sourceRests = new Dictionary<HumanoidBone, BoneRestFrame>();
        var sourceRestsByRawName = new Dictionary<string, BoneRestFrame>(StringComparer.OrdinalIgnoreCase);

        foreach (var joint in doc.Joints)
        {
            var restFrame = new BoneRestFrame(
                LocalRestPosition: joint.LocalRestOffsetMeters,
                WorldRestPosition: joint.WorldRestPositionMeters,
                ParentWorldRestRotation: NumQuaternion.Identity,
                BoneWorldRestRotation: NumQuaternion.Identity);

            sourceRestsByRawName[joint.Name] = restFrame;
            if (HumanoidBoneMap.TryMatchBoneName(joint.Name, out var canonical) && !sourceRests.ContainsKey(canonical))
                sourceRests[canonical] = restFrame;

            if (!joint.HasRotationChannels && !(joint.IsRoot && joint.HasPositionChannels))
                continue;

            var trackPath = new NodePath($"Skeleton3D:{joint.Name}");
            var rotTrack = joint.HasRotationChannels ? anim.AddTrack(Animation.TrackType.Rotation3D) : -1;
            if (rotTrack >= 0)
            {
                anim.TrackSetPath(rotTrack, trackPath);
                anim.TrackSetInterpolationType(rotTrack, Animation.InterpolationType.Linear);
            }

            var posTrack = joint.IsRoot && joint.HasPositionChannels ? anim.AddTrack(Animation.TrackType.Position3D) : -1;
            if (posTrack >= 0)
            {
                anim.TrackSetPath(posTrack, trackPath);
                anim.TrackSetInterpolationType(posTrack, Animation.InterpolationType.Linear);
            }

            if (doc.Frames.Count == 0)
            {
                if (rotTrack >= 0)
                {
                    anim.RotationTrackInsertKey(rotTrack, 0.0, Godot.Quaternion.Identity);
                    anim.RotationTrackInsertKey(rotTrack, duration, Godot.Quaternion.Identity);
                }
                if (posTrack >= 0)
                {
                    var p = ToGodot(joint.LocalRestOffsetMeters);
                    anim.PositionTrackInsertKey(posTrack, 0.0, p);
                    anim.PositionTrackInsertKey(posTrack, duration, p);
                }
                continue;
            }

            if (doc.Frames.Count == 1)
            {
                doc.SampleJointLocalTransformMeters(joint, 0, out var pos0, out var rot0);
                if (rotTrack >= 0)
                {
                    var q = ToGodot(rot0);
                    anim.RotationTrackInsertKey(rotTrack, 0.0, q);
                    anim.RotationTrackInsertKey(rotTrack, duration, q);
                }
                if (posTrack >= 0)
                {
                    var p = ToGodot(pos0);
                    anim.PositionTrackInsertKey(posTrack, 0.0, p);
                    anim.PositionTrackInsertKey(posTrack, duration, p);
                }
                continue;
            }

            for (var f = 0; f < doc.Frames.Count; f++)
            {
                var t = f * doc.FrameTimeSeconds;
                doc.SampleJointLocalTransformMeters(joint, f, out var pos, out var rot);
                if (rotTrack >= 0)
                    anim.RotationTrackInsertKey(rotTrack, t, ToGodot(rot));
                if (posTrack >= 0)
                    anim.PositionTrackInsertKey(posTrack, t, ToGodot(pos));
            }
        }

        var clips = new Dictionary<string, Animation>(StringComparer.OrdinalIgnoreCase)
        {
            [doc.Name] = anim
        };

        return new RawClipBundle(clips, sourceRests, sourceRestsByRawName, doc.SourceHipHeightMeters);
    }

    private static RawClipBundle BuildMmdMotionClipBundle(string fullPath)
    {
        var doc = MmdMotionParser.ParseFile(fullPath);
        var duration = MathF.Max(0.1f, doc.DurationSeconds);
        var anim = new Animation
        {
            Length = duration,
            Step = 1f / MmdMotionDocument.DefaultFps,
            LoopMode = doc.IsPose ? Animation.LoopModeEnum.Linear : Animation.LoopModeEnum.None
        };

        var sourceRests = new Dictionary<HumanoidBone, BoneRestFrame>();
        var sourceRestsByRawName = new Dictionary<string, BoneRestFrame>(StringComparer.OrdinalIgnoreCase);

        // MMD .vpd / .vmd bone transforms are authored relative to an identity-rest world-aligned skeleton
        // (matching MmdCharacterRigAdapter's Basis.Identity bone rests).
        var identityRest = new BoneRestFrame(
            LocalRestPosition: NumVector3.Zero,
            WorldRestPosition: NumVector3.Zero,
            ParentWorldRestRotation: NumQuaternion.Identity,
            BoneWorldRestRotation: NumQuaternion.Identity);

        foreach (var (boneName, keyframes) in doc.BoneTracks)
        {
            if (keyframes.Count == 0)
                continue;

            sourceRestsByRawName[boneName] = identityRest;
            if (HumanoidBoneMap.TryMatchBoneName(boneName, out var canonical) && !sourceRests.ContainsKey(canonical))
                sourceRests[canonical] = identityRest;

            var trackPath = new NodePath($"Skeleton3D:{boneName}");

            // Rotation track
            var rotTrack = anim.AddTrack(Animation.TrackType.Rotation3D);
            anim.TrackSetPath(rotTrack, trackPath);
            anim.TrackSetInterpolationType(rotTrack, Animation.InterpolationType.Linear);

            if (keyframes.Count == 1)
            {
                var q = ToGodot(MmdModelDocument.ToGodotQuaternion(keyframes[0].Rotation));
                anim.RotationTrackInsertKey(rotTrack, 0.0, q);
                anim.RotationTrackInsertKey(rotTrack, duration, q);
            }
            else
            {
                for (var i = 0; i < keyframes.Count; i++)
                {
                    var kf = keyframes[i];
                    var qCurr = MmdModelDocument.ToGodotQuaternion(kf.Rotation);
                    anim.RotationTrackInsertKey(rotTrack, kf.TimeSeconds, ToGodot(qCurr));

                    if (i + 1 < keyframes.Count)
                    {
                        var next = keyframes[i + 1];
                        var frameSpan = next.FrameNumber - kf.FrameNumber;
                        if (frameSpan > 1 && !next.InterpRot.IsLinear)
                        {
                            var qNext = MmdModelDocument.ToGodotQuaternion(next.Rotation);
                            var stepFrames = frameSpan > 60 ? 2u : 1u;
                            for (var f = kf.FrameNumber + stepFrames; f < next.FrameNumber; f += stepFrames)
                            {
                                var u = (float)(f - kf.FrameNumber) / frameSpan;
                                var eased = next.InterpRot.Evaluate(u);
                                var qSample = NumQuaternion.Slerp(qCurr, qNext, eased);
                                anim.RotationTrackInsertKey(rotTrack, f / MmdMotionDocument.DefaultFps, ToGodot(qSample));
                            }
                        }
                    }
                }
            }

            // Position track (only emit when any keyframe has non-zero translation delta)
            var hasTranslation = false;
            for (var i = 0; i < keyframes.Count; i++)
            {
                if (keyframes[i].Translation.LengthSquared() > 1e-8f)
                {
                    hasTranslation = true;
                    break;
                }
            }

            if (hasTranslation)
            {
                var posTrack = anim.AddTrack(Animation.TrackType.Position3D);
                anim.TrackSetPath(posTrack, trackPath);
                anim.TrackSetInterpolationType(posTrack, Animation.InterpolationType.Linear);

                if (keyframes.Count == 1)
                {
                    var p = ToGodot(MmdModelDocument.ToGodotPosition(keyframes[0].Translation));
                    anim.PositionTrackInsertKey(posTrack, 0.0, p);
                    anim.PositionTrackInsertKey(posTrack, duration, p);
                }
                else
                {
                    for (var i = 0; i < keyframes.Count; i++)
                    {
                        var kf = keyframes[i];
                        var pCurr = MmdModelDocument.ToGodotPosition(kf.Translation);
                        anim.PositionTrackInsertKey(posTrack, kf.TimeSeconds, ToGodot(pCurr));

                        if (i + 1 < keyframes.Count)
                        {
                            var next = keyframes[i + 1];
                            var frameSpan = next.FrameNumber - kf.FrameNumber;
                            var isNonLinear = !next.InterpX.IsLinear || !next.InterpY.IsLinear || !next.InterpZ.IsLinear;
                            if (frameSpan > 1 && isNonLinear)
                            {
                                var pNext = MmdModelDocument.ToGodotPosition(next.Translation);
                                var stepFrames = frameSpan > 60 ? 2u : 1u;
                                for (var f = kf.FrameNumber + stepFrames; f < next.FrameNumber; f += stepFrames)
                                {
                                    var u = (float)(f - kf.FrameNumber) / frameSpan;
                                    var px = pCurr.X + ((pNext.X - pCurr.X) * next.InterpX.Evaluate(u));
                                    var py = pCurr.Y + ((pNext.Y - pCurr.Y) * next.InterpY.Evaluate(u));
                                    var pz = pCurr.Z + ((pNext.Z - pCurr.Z) * next.InterpZ.Evaluate(u));
                                    anim.PositionTrackInsertKey(posTrack, f / MmdMotionDocument.DefaultFps, new Vector3(px, py, pz));
                                }
                            }
                        }
                    }
                }
            }
        }

        // Morph / facial expression tracks
        foreach (var (morphName, keyframes) in doc.MorphTracks)
        {
            if (keyframes.Count == 0)
                continue;

            var bsTrack = anim.AddTrack(Animation.TrackType.BlendShape);
            anim.TrackSetPath(bsTrack, new NodePath($"morph:{morphName}"));
            anim.TrackSetInterpolationType(bsTrack, Animation.InterpolationType.Linear);

            if (keyframes.Count == 1)
            {
                anim.BlendShapeTrackInsertKey(bsTrack, 0.0, keyframes[0].Weight);
                anim.BlendShapeTrackInsertKey(bsTrack, duration, keyframes[0].Weight);
            }
            else
            {
                for (var i = 0; i < keyframes.Count; i++)
                    anim.BlendShapeTrackInsertKey(bsTrack, keyframes[i].TimeSeconds, keyframes[i].Weight);
            }
        }

        var clipName = string.IsNullOrWhiteSpace(doc.Name) ? Path.GetFileNameWithoutExtension(fullPath) : doc.Name;
        var clips = new Dictionary<string, Animation>(StringComparer.OrdinalIgnoreCase)
        {
            [clipName] = anim
        };

        // Standard MMD humanoid hip height ≈ 12.5 MMD units * 0.08 m/unit = 1.0 m.
        return new RawClipBundle(clips, sourceRests, sourceRestsByRawName, SourceHipHeight: 1.0f);
    }

    private static void ExtractSourceRestFrames(
        Node sceneRoot,
        Dictionary<HumanoidBone, BoneRestFrame> rests,
        Dictionary<string, BoneRestFrame> restsByRawName,
        out float sourceHipHeight)
    {
        sourceHipHeight = 0f;
        var skeleton = FindFirstNodeOfType<Skeleton3D>(sceneRoot);
        if (skeleton is not null)
        {
            var boneCount = skeleton.GetBoneCount();
            for (var i = 0; i < boneCount; i++)
            {
                var boneName = skeleton.GetBoneName(i);
                var frame = GetSkeletonBoneRestFrame(skeleton, i);
                if (!string.IsNullOrWhiteSpace(boneName))
                    restsByRawName[boneName] = frame;

                if (!HumanoidBoneMap.TryMatchBoneName(boneName, out var canonical))
                    continue;

                rests[canonical] = frame;
                if (canonical == HumanoidBone.Hips)
                    sourceHipHeight = MathF.Abs(skeleton.GetBoneGlobalRest(i).Origin.Y);
            }

            return;
        }

        // Animation-only glTF files without a skin import as a Node3D hierarchy.
        TraverseNode3DRestFrames(sceneRoot, Transform3D.Identity, rests, restsByRawName, ref sourceHipHeight);
    }

    private static void TraverseNode3DRestFrames(
        Node node,
        Transform3D parentWorld,
        Dictionary<HumanoidBone, BoneRestFrame> rests,
        Dictionary<string, BoneRestFrame> restsByRawName,
        ref float sourceHipHeight)
    {
        var currentWorld = parentWorld;
        if (node is Node3D node3D)
        {
            currentWorld = parentWorld * node3D.Transform;
            var nodeName = node3D.Name.ToString();
            var frame = new BoneRestFrame(
                LocalRestPosition: ToNumerics(node3D.Transform.Origin),
                WorldRestPosition: ToNumerics(currentWorld.Origin),
                ParentWorldRestRotation: ToNumerics(parentWorld.Basis.GetRotationQuaternion()),
                BoneWorldRestRotation: ToNumerics(currentWorld.Basis.GetRotationQuaternion()));

            if (!string.IsNullOrWhiteSpace(nodeName))
                restsByRawName[nodeName] = frame;

            if (HumanoidBoneMap.TryMatchBoneName(nodeName, out var canonical))
            {
                rests[canonical] = frame;
                if (canonical == HumanoidBone.Hips)
                    sourceHipHeight = MathF.Abs(currentWorld.Origin.Y);
            }
        }

        foreach (var child in node.GetChildren())
            TraverseNode3DRestFrames(child, currentWorld, rests, restsByRawName, ref sourceHipHeight);
    }

    private static BoneRestFrame GetSkeletonBoneRestFrame(Skeleton3D skeleton, int boneIdx)
    {
        var localRest = skeleton.GetBoneRest(boneIdx);
        var worldRest = skeleton.GetBoneGlobalRest(boneIdx);
        var parentIdx = skeleton.GetBoneParent(boneIdx);
        var parentWorldRest = parentIdx >= 0 ? skeleton.GetBoneGlobalRest(parentIdx) : Transform3D.Identity;

        return new BoneRestFrame(
            LocalRestPosition: ToNumerics(localRest.Origin),
            WorldRestPosition: ToNumerics(worldRest.Origin),
            ParentWorldRestRotation: ToNumerics(parentWorldRest.Basis.GetRotationQuaternion()),
            BoneWorldRestRotation: ToNumerics(worldRest.Basis.GetRotationQuaternion()));
    }

    private static bool TrySelectClip(
        Dictionary<string, Animation> clips,
        string requestedName,
        out Animation? clip)
    {
        if (clips.TryGetValue(requestedName, out clip))
            return true;

        foreach (var (key, value) in clips)
        {
            var slashIdx = key.LastIndexOf('/');
            var bareName = slashIdx >= 0 ? key[(slashIdx + 1)..] : key;
            if (string.Equals(bareName, requestedName, StringComparison.OrdinalIgnoreCase))
            {
                clip = value;
                return true;
            }
        }

        if (clips.Count == 1)
        {
            clip = clips.Values.First();
            return true;
        }

        clip = null;
        return false;
    }

    private static Animation RetargetAnimation(
        Animation source,
        RawClipBundle bundle,
        LoadedCharacterRig targetRig,
        bool mirror)
    {
        var retargeted = new Animation
        {
            Length = source.Length,
            LoopMode = source.LoopMode,
            Step = source.Step
        };

        var targetHipHeight = 0f;
        if (targetRig.BoneMapping.TryGetBoneName(HumanoidBone.Hips, out var targetHipsName) &&
            targetHipsName is not null)
        {
            var hipsIdx = targetRig.Skeleton.FindBone(targetHipsName);
            if (hipsIdx >= 0)
                targetHipHeight = MathF.Abs(targetRig.Skeleton.GetBoneGlobalRest(hipsIdx).Origin.Y);
        }

        var heightScale = HumanoidRetargetMath.ComputeHeightScale(bundle.SourceHipHeight, targetHipHeight);
        var skeletonPrefix = targetRig.SkeletonPathFromAnimationRoot.ToString();

        // Build canonical world-rest positions for source & target rigs to compute A-pose / T-pose limb alignments.
        var sourceWorldPositions = new Dictionary<HumanoidBone, NumVector3>(bundle.SourceRests.Count);
        foreach (var (bone, restFrame) in bundle.SourceRests)
            sourceWorldPositions[bone] = restFrame.WorldRestPosition;

        var targetWorldPositions = new Dictionary<HumanoidBone, NumVector3>(targetRig.BoneMapping.MappedBones.Count);
        var targetBoneIdxToCanonical = new Dictionary<int, HumanoidBone>(targetRig.BoneMapping.MappedBones.Count);
        foreach (var (canonicalBone, mappedName) in targetRig.BoneMapping.MappedBones)
        {
            var idx = targetRig.Skeleton.FindBone(mappedName);
            if (idx >= 0)
            {
                targetWorldPositions[canonicalBone] = ToNumerics(targetRig.Skeleton.GetBoneGlobalRest(idx).Origin);
                targetBoneIdxToCanonical[idx] = canonicalBone;
            }
        }

        var limbAlignments = HumanoidRetargetMath.ComputeLimbBindPoseAlignments(
            sourceWorldPositions,
            targetWorldPositions,
            mirror);

        var trackCount = source.GetTrackCount();

        for (var t = 0; t < trackCount; t++)
        {
            var trackType = source.TrackGetType(t);
            if (trackType == Animation.TrackType.BlendShape)
            {
                var dstBsTrack = retargeted.AddTrack(Animation.TrackType.BlendShape);
                retargeted.TrackSetPath(dstBsTrack, source.TrackGetPath(t));
                retargeted.TrackSetInterpolationType(dstBsTrack, source.TrackGetInterpolationType(t));
                retargeted.TrackSetInterpolationLoopWrap(dstBsTrack, source.TrackGetInterpolationLoopWrap(t));
                var bsKeyCount = source.TrackGetKeyCount(t);
                for (var k = 0; k < bsKeyCount; k++)
                {
                    var keyTime = source.TrackGetKeyTime(t, k);
                    var keyVal = source.TrackGetKeyValue(t, k).AsSingle();
                    retargeted.BlendShapeTrackInsertKey(dstBsTrack, keyTime, keyVal);
                }
                continue;
            }

            if (trackType is not (Animation.TrackType.Position3D or Animation.TrackType.Rotation3D or Animation.TrackType.Scale3D))
                continue;

            var sourcePath = source.TrackGetPath(t);
            var rawBoneName = ExtractBoneNameFromTrackPath(sourcePath);
            if (string.IsNullOrWhiteSpace(rawBoneName))
                continue;

            var hasCanonical = HumanoidBoneMap.TryMatchBoneName(rawBoneName, out var sourceCanonical);
            HumanoidBone targetCanonical = default;
            string? targetBoneName = null;
            if (hasCanonical)
            {
                targetCanonical = mirror ? HumanoidBoneMap.GetMirroredBone(sourceCanonical) : sourceCanonical;
                targetRig.BoneMapping.TryGetBoneName(targetCanonical, out targetBoneName);
            }
            else
            {
                if (mirror &&
                    HumanoidBoneMap.TryMirrorRawBoneName(rawBoneName, out var mirroredRaw) &&
                    targetRig.Skeleton.FindBone(mirroredRaw) >= 0)
                {
                    targetBoneName = mirroredRaw;
                }
                else if (targetRig.Skeleton.FindBone(rawBoneName) >= 0)
                {
                    targetBoneName = rawBoneName;
                }
            }

            if (string.IsNullOrWhiteSpace(targetBoneName))
                continue;

            var targetBoneIdx = targetRig.Skeleton.FindBone(targetBoneName);
            if (targetBoneIdx < 0)
                continue;

            var targetRest = GetSkeletonBoneRestFrame(targetRig.Skeleton, targetBoneIdx);
            BoneRestFrame sourceRest;
            if (hasCanonical && bundle.SourceRests.TryGetValue(sourceCanonical, out var foundCanonicalRest))
                sourceRest = foundCanonicalRest;
            else if (bundle.SourceRestsByRawName.TryGetValue(rawBoneName, out var foundRawRest))
                sourceRest = foundRawRest;
            else
                sourceRest = targetRest;

            var boneAlign = hasCanonical && limbAlignments.TryGetValue(targetCanonical, out var qBoneAlign)
                ? qBoneAlign
                : NumQuaternion.Identity;
            var parentAlign = ResolveParentBindAlignment(
                targetRig.Skeleton,
                targetBoneIdx,
                targetBoneIdxToCanonical,
                limbAlignments);

            var effectiveTargetParentWorldRest = NumQuaternion.Normalize(parentAlign * targetRest.ParentWorldRestRotation);
            var effectiveTargetBoneWorldRest = NumQuaternion.Normalize(boneAlign * targetRest.BoneWorldRestRotation);

            var targetPath = new NodePath($"{skeletonPrefix}:{targetBoneName}");
            var dstTrack = retargeted.AddTrack(trackType);
            retargeted.TrackSetPath(dstTrack, targetPath);
            retargeted.TrackSetInterpolationType(dstTrack, source.TrackGetInterpolationType(t));
            retargeted.TrackSetInterpolationLoopWrap(dstTrack, source.TrackGetInterpolationLoopWrap(t));

            var keyCount = source.TrackGetKeyCount(t);
            for (var k = 0; k < keyCount; k++)
            {
                var time = source.TrackGetKeyTime(t, k);
                var rawValue = source.TrackGetKeyValue(t, k);
                switch (trackType)
                {
                    case Animation.TrackType.Position3D:
                        var srcPos = ToNumerics(rawValue.AsVector3());
                        var retargetedPos = HumanoidRetargetMath.RetargetLocalPosition(
                            sourceLocalPosition: srcPos,
                            sourceLocalRestPosition: sourceRest.LocalRestPosition,
                            sourceParentWorldRest: sourceRest.ParentWorldRestRotation,
                            targetLocalRestPosition: targetRest.LocalRestPosition,
                            targetParentWorldRest: targetRest.ParentWorldRestRotation,
                            heightScale: heightScale,
                            mirror: mirror);
                        retargeted.PositionTrackInsertKey(dstTrack, time, ToGodot(retargetedPos));
                        break;

                    case Animation.TrackType.Rotation3D:
                        var srcRot = ToNumerics(rawValue.AsQuaternion());
                        var retargetedRot = HumanoidRetargetMath.RetargetLocalRotation(
                            sourceLocalRotation: srcRot,
                            sourceParentWorldRest: sourceRest.ParentWorldRestRotation,
                            sourceBoneWorldRest: sourceRest.BoneWorldRestRotation,
                            targetParentWorldRest: effectiveTargetParentWorldRest,
                            targetBoneWorldRest: effectiveTargetBoneWorldRest,
                            mirror: mirror);
                        retargeted.RotationTrackInsertKey(dstTrack, time, ToGodot(retargetedRot));
                        break;

                    case Animation.TrackType.Scale3D:
                        var scale = rawValue.AsVector3();
                        retargeted.ScaleTrackInsertKey(dstTrack, time, scale);
                        break;
                }
            }
        }

        return retargeted;
    }

    private static NumQuaternion ResolveParentBindAlignment(
        Skeleton3D skeleton,
        int boneIdx,
        Dictionary<int, HumanoidBone> boneIdxToCanonical,
        Dictionary<HumanoidBone, NumQuaternion> limbAlignments)
    {
        var current = skeleton.GetBoneParent(boneIdx);
        var safety = 0;
        while (current >= 0 && safety++ < 256)
        {
            if (boneIdxToCanonical.TryGetValue(current, out var parentCanonical))
            {
                return limbAlignments.TryGetValue(parentCanonical, out var q)
                    ? q
                    : NumQuaternion.Identity;
            }

            current = skeleton.GetBoneParent(current);
        }

        return NumQuaternion.Identity;
    }

    private static string? ExtractBoneNameFromTrackPath(NodePath path)
    {
        var subNames = path.GetConcatenatedSubNames().ToString();
        if (!string.IsNullOrWhiteSpace(subNames))
            return subNames;

        var nameCount = path.GetNameCount();
        return nameCount > 0 ? path.GetName(nameCount - 1).ToString() : null;
    }

    private RigBoneMapping BuildBoneMapping(
        string characterName,
        string filePath,
        Skeleton3D skeleton,
        VrmDocumentMetadata? vrmMeta,
        IReadOnlyDictionary<HumanoidBone, string>? userBoneMappingOverrides = null)
    {
        var boneCount = skeleton.GetBoneCount();
        var boneNames = new string[boneCount];
        for (var i = 0; i < boneCount; i++)
            boneNames[i] = skeleton.GetBoneName(i);

        var formatLabel = vrmMeta?.Version switch
        {
            VrmVersion.Vrm10 => $"VRM 1.0 ({vrmMeta.SpecVersion ?? "1.0"})",
            VrmVersion.Vrm0x => $"VRM 0.x ({vrmMeta.SpecVersion ?? "0.0"})",
            _ => FormatName
        };

        var mapping = HumanoidBoneMap.BuildMapping(
            characterName,
            filePath,
            formatLabel,
            boneNames,
            vrmMeta?.AuthoritativeHumanoidBones,
            userBoneMappingOverrides);

        if (vrmMeta is null)
            return mapping;

        return mapping with
        {
            VrmVersionLabel = vrmMeta.Version == VrmVersion.Vrm10 ? "VRM 1.0" : "VRM 0.x",
            ModelAuthor = vrmMeta.Author,
            ExpressionPresetCount = vrmMeta.Expressions.Count,
            MToonMaterialCount = vrmMeta.MToonMaterials.Count,
            SpringChainCount = vrmMeta.SecondaryMotionRig.Chains.Count,
            SpringColliderCount = vrmMeta.SecondaryMotionRig.Colliders.Count
        };
    }

    private static void ApplyVrmMToonMaterialHints(Node root, IReadOnlyList<VrmMToonMaterialMetadata> mtoonList)
    {
        var byName = new Dictionary<string, VrmMToonMaterialMetadata>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in mtoonList)
        {
            if (!string.IsNullOrWhiteSpace(item.MaterialName) && !byName.ContainsKey(item.MaterialName))
                byName[item.MaterialName] = item;
        }

        ApplyVrmMToonRecursive(root, byName);
    }

    private static void ApplyVrmMToonRecursive(Node node, Dictionary<string, VrmMToonMaterialMetadata> byName)
    {
        if (node is MeshInstance3D meshInst && meshInst.Mesh is Mesh mesh)
        {
            var surfaceCount = mesh.GetSurfaceCount();
            for (var s = 0; s < surfaceCount; s++)
            {
                var mat = meshInst.GetActiveMaterial(s);
                if (mat is not StandardMaterial3D stdMat)
                    continue;

                var matName = stdMat.ResourceName;
                if (string.IsNullOrWhiteSpace(matName) || !byName.TryGetValue(matName, out var mtoon))
                    continue;

                var cloned = (StandardMaterial3D)stdMat.Duplicate();
                cloned.DiffuseMode = BaseMaterial3D.DiffuseModeEnum.Toon;
                cloned.SpecularMode = BaseMaterial3D.SpecularModeEnum.Toon;
                if (mtoon.DoubleSided)
                    cloned.CullMode = BaseMaterial3D.CullModeEnum.Disabled;

                var rimLuma = (mtoon.RimColor.R + mtoon.RimColor.G + mtoon.RimColor.B) / 3f;
                if (rimLuma > 0.02f)
                {
                    cloned.RimEnabled = true;
                    cloned.Rim = Math.Clamp(rimLuma, 0.1f, 0.85f);
                    cloned.RimTint = 0.5f;
                }

                if (mtoon.OutlineEnabled && mtoon.OutlineWidthMeters > 0.0005f)
                {
                    cloned.NextPass = new StandardMaterial3D
                    {
                        CullMode = BaseMaterial3D.CullModeEnum.Front,
                        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                        Grow = true,
                        GrowAmount = Math.Clamp(mtoon.OutlineWidthMeters, 0.001f, 0.03f),
                        AlbedoColor = new Color(mtoon.OutlineColor.R, mtoon.OutlineColor.G, mtoon.OutlineColor.B, 1f)
                    };
                }

                meshInst.SetSurfaceOverrideMaterial(s, cloned);
            }
        }

        foreach (var child in node.GetChildren())
            ApplyVrmMToonRecursive(child, byName);
    }

    private static List<CharacterMeshPartBinding> CollectMeshPartBindings(Node root)
    {
        var result = new List<CharacterMeshPartBinding>();
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Walk(Node node)
        {
            if (node is MeshInstance3D meshInst && meshInst.Mesh is Mesh mesh)
            {
                var surfaceCount = mesh.GetSurfaceCount();
                if (surfaceCount <= 1)
                {
                    var matName = surfaceCount == 1 ? meshInst.GetActiveMaterial(0)?.ResourceName : null;
                    var rawName = !string.IsNullOrWhiteSpace(meshInst.Name.ToString())
                        ? meshInst.Name.ToString()
                        : !string.IsNullOrWhiteSpace(matName) ? matName! : "Mesh";
                    var uniqueName = MakeUniquePartName(rawName, usedNames);
                    result.Add(new CharacterMeshPartBinding(
                        PartName: uniqueName,
                        MeshInstance: meshInst,
                        SurfaceIndex: 0,
                        IsWholeMeshNode: true));
                }
                else
                {
                    var nodeName = meshInst.Name.ToString();
                    for (var s = 0; s < surfaceCount; s++)
                    {
                        var matName = meshInst.GetActiveMaterial(s)?.ResourceName;
                        var surfName = mesh is ArrayMesh am ? am.SurfaceGetName(s) : null;
                        var rawName = !string.IsNullOrWhiteSpace(matName)
                            ? matName!
                            : !string.IsNullOrWhiteSpace(surfName)
                                ? surfName!
                                : $"{nodeName}_Surface_{s}";
                        var uniqueName = MakeUniquePartName(rawName, usedNames);
                        result.Add(new CharacterMeshPartBinding(
                            PartName: uniqueName,
                            MeshInstance: meshInst,
                            SurfaceIndex: s,
                            IsWholeMeshNode: false,
                            OriginalSurfaceOverride: meshInst.GetSurfaceOverrideMaterial(s)));
                    }
                }
            }

            foreach (var child in node.GetChildren())
                Walk(child);
        }

        Walk(root);
        return result;
    }

    private static string MakeUniquePartName(string rawName, HashSet<string> usedNames)
    {
        var clean = string.IsNullOrWhiteSpace(rawName) ? "Part" : rawName.Trim();
        var candidate = clean;
        var suffix = 2;
        while (!usedNames.Add(candidate))
            candidate = $"{clean} #{suffix++}";
        return candidate;
    }

    private static bool DetectAuthoredTexturedMaterials(Node node)
    {
        if (node is MeshInstance3D meshInst && meshInst.Mesh is Mesh mesh)
        {
            var surfaceCount = mesh.GetSurfaceCount();
            for (var s = 0; s < surfaceCount; s++)
            {
                var mat = meshInst.GetActiveMaterial(s);
                if (mat is ShaderMaterial)
                    return true;

                if (mat is BaseMaterial3D baseMat &&
                    (baseMat.AlbedoTexture is not null ||
                     baseMat.EmissionTexture is not null ||
                     baseMat.NormalTexture is not null ||
                     baseMat.RoughnessTexture is not null ||
                     baseMat.MetallicTexture is not null ||
                     baseMat.VertexColorUseAsAlbedo))
                {
                    return true;
                }
            }
        }

        foreach (var child in node.GetChildren())
        {
            if (DetectAuthoredTexturedMaterials(child))
                return true;
        }

        return false;
    }

    private Node LoadGltfScene(string filePath)
    {
        if (!CanLoad(filePath))
            throw new NotSupportedException($"Unsupported character rig format for '{filePath}'.");

        return RuntimeSceneDocumentLoader.LoadScene(filePath);
    }

    private static Node3D WrapInNode3D(Node node)
    {
        var wrapper = new Node3D { Name = node.Name };
        wrapper.AddChild(node);
        return wrapper;
    }

    private static T? FindFirstNodeOfType<T>(Node root) where T : Node
    {
        if (root is T match)
            return match;

        foreach (var child in root.GetChildren())
        {
            var found = FindFirstNodeOfType<T>(child);
            if (found is not null)
                return found;
        }

        return null;
    }

    private static NodePath ComputeRelativePath(Node ancestor, Node descendant)
    {
        var segments = new Stack<string>();
        var current = descendant;
        while (current is not null && current != ancestor)
        {
            segments.Push(current.Name.ToString());
            current = current.GetParent();
        }

        return segments.Count == 0
            ? new NodePath(".")
            : new NodePath(string.Join("/", segments));
    }

    private static NumVector3 ToNumerics(Vector3 v) => new(v.X, v.Y, v.Z);
    private static Vector3 ToGodot(NumVector3 v) => new(v.X, v.Y, v.Z);
    private static NumQuaternion ToNumerics(Quaternion q) => new(q.X, q.Y, q.Z, q.W);
    private static Quaternion ToGodot(NumQuaternion q) => new(q.X, q.Y, q.Z, q.W);

    private readonly record struct BoneRestFrame(
        NumVector3 LocalRestPosition,
        NumVector3 WorldRestPosition,
        NumQuaternion ParentWorldRestRotation,
        NumQuaternion BoneWorldRestRotation);

    private sealed record RawClipBundle(
        Dictionary<string, Animation> Clips,
        Dictionary<HumanoidBone, BoneRestFrame> SourceRests,
        Dictionary<string, BoneRestFrame> SourceRestsByRawName,
        float SourceHipHeight);
}
