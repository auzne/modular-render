using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.Core.Abstractions;

namespace ModularRender.App.Rigging;

/// <summary>
/// Phase 1 <see cref="ICharacterRigAdapter"/> implementation backed by glTF 2.0 (<c>.glb</c>/<c>.gltf</c>)
/// and Godot's <see cref="SkeletonProfileHumanoid"/> + <see cref="BoneMap"/>.
/// </summary>
public sealed class GltfHumanoidRigAdapter : IGodotCharacterRigAdapter
{
    private readonly Dictionary<string, Dictionary<string, Animation>> _rawClipCache = new(StringComparer.Ordinal);

    public string FormatName => "glTF 2.0 (SkeletonProfileHumanoid)";

    public IReadOnlyList<string> SupportedExtensions { get; } = [".glb", ".gltf"];

    public bool CanLoad(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return false;

        var ext = Path.GetExtension(filePath);
        return SupportedExtensions.Any(supported => string.Equals(supported, ext, StringComparison.OrdinalIgnoreCase));
    }

    public RigBoneMapping InspectRig(string filePath)
    {
        var sceneRoot = LoadGltfScene(filePath);
        try
        {
            var skeleton = FindFirstNodeOfType<Skeleton3D>(sceneRoot)
                ?? throw new InvalidDataException($"No Skeleton3D found in glTF file '{filePath}'.");

            return BuildBoneMapping(sceneRoot.Name, filePath, skeleton);
        }
        finally
        {
            sceneRoot.Free();
        }
    }

    public LoadedCharacterRig LoadCharacter(string filePath)
    {
        var sceneRoot = LoadGltfScene(filePath);
        var rootNode = sceneRoot as Node3D ?? WrapInNode3D(sceneRoot);

        var skeleton = FindFirstNodeOfType<Skeleton3D>(rootNode)
            ?? throw new InvalidDataException($"No Skeleton3D found in character file '{filePath}'.");

        var mapping = BuildBoneMapping(rootNode.Name, filePath, skeleton);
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

        // Compute the relative path from rootNode to skeleton cleanly before entering the SceneTree.
        var skeletonRelPath = ComputeRelativePath(rootNode, skeleton);

        return new LoadedCharacterRig
        {
            RootNode = rootNode,
            Skeleton = skeleton,
            AnimationPlayer = animPlayer,
            HumanoidProfile = profile,
            BoneMap = boneMap,
            BoneMapping = mapping,
            SkeletonPathFromAnimationRoot = skeletonRelPath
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

        var rawClips = GetOrLoadRawClips(clipFilePath);
        if (!TrySelectClip(rawClips, clipName, out var sourceClip) || sourceClip is null)
            return null;

        return RetargetAnimation(sourceClip, targetRig, mirror);
    }

    internal Dictionary<string, Animation> GetOrLoadRawClips(string glbPath)
    {
        var fullPath = Path.GetFullPath(glbPath);
        if (_rawClipCache.TryGetValue(fullPath, out var cached))
            return cached;

        var sceneRoot = LoadGltfScene(fullPath);
        var clips = new Dictionary<string, Animation>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var player = FindFirstNodeOfType<AnimationPlayer>(sceneRoot);
            if (player is not null)
            {
                foreach (var animName in player.GetAnimationList())
                {
                    var anim = player.GetAnimation(animName);
                    if (anim is not null)
                    {
                        clips[animName] = (Animation)anim.Duplicate(true);
                    }
                }
            }
        }
        finally
        {
            sceneRoot.Free();
        }

        _rawClipCache[fullPath] = clips;
        return clips;
    }

    private static bool TrySelectClip(
        Dictionary<string, Animation> clips,
        string requestedName,
        out Animation? clip)
    {
        if (clips.TryGetValue(requestedName, out clip))
            return true;

        // Godot may prefix default library names (e.g., "WalkCasual" vs "default/WalkCasual").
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

    private static Animation RetargetAnimation(Animation source, LoadedCharacterRig targetRig, bool mirror)
    {
        var retargeted = new Animation
        {
            Length = source.Length,
            LoopMode = source.LoopMode,
            Step = source.Step
        };

        var skeletonPrefix = targetRig.SkeletonPathFromAnimationRoot.ToString();
        var trackCount = source.GetTrackCount();

        for (var t = 0; t < trackCount; t++)
        {
            var trackType = source.TrackGetType(t);
            if (trackType is not (Animation.TrackType.Position3D or Animation.TrackType.Rotation3D or Animation.TrackType.Scale3D))
                continue;

            var sourcePath = source.TrackGetPath(t);
            var rawBoneName = ExtractBoneNameFromTrackPath(sourcePath);
            if (string.IsNullOrWhiteSpace(rawBoneName))
                continue;

            string? targetBoneName = null;
            if (HumanoidBoneMap.TryMatchBoneName(rawBoneName, out var canonicalBone))
            {
                var mappedBone = mirror ? HumanoidBoneMap.GetMirroredBone(canonicalBone) : canonicalBone;
                targetRig.BoneMapping.TryGetBoneName(mappedBone, out targetBoneName);
            }
            else if (targetRig.Skeleton.FindBone(rawBoneName) >= 0)
            {
                targetBoneName = rawBoneName;
            }

            if (string.IsNullOrWhiteSpace(targetBoneName))
                continue;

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
                        var pos = rawValue.AsVector3();
                        if (mirror)
                            pos = new Vector3(-pos.X, pos.Y, pos.Z);
                        retargeted.PositionTrackInsertKey(dstTrack, time, pos);
                        break;

                    case Animation.TrackType.Rotation3D:
                        var rot = rawValue.AsQuaternion();
                        if (mirror)
                            rot = new Quaternion(rot.X, -rot.Y, -rot.Z, rot.W).Normalized();
                        retargeted.RotationTrackInsertKey(dstTrack, time, rot);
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

    private static string? ExtractBoneNameFromTrackPath(NodePath path)
    {
        var subNames = path.GetConcatenatedSubNames().ToString();
        if (!string.IsNullOrWhiteSpace(subNames))
            return subNames;

        var nameCount = path.GetNameCount();
        return nameCount > 0 ? path.GetName(nameCount - 1).ToString() : null;
    }

    private RigBoneMapping BuildBoneMapping(string characterName, string filePath, Skeleton3D skeleton)
    {
        var boneCount = skeleton.GetBoneCount();
        var boneNames = new string[boneCount];
        for (var i = 0; i < boneCount; i++)
            boneNames[i] = skeleton.GetBoneName(i);

        return HumanoidBoneMap.BuildMapping(characterName, filePath, FormatName, boneNames);
    }

    private Node LoadGltfScene(string filePath)
    {
        if (!CanLoad(filePath))
            throw new NotSupportedException($"Unsupported character rig format for '{filePath}'.");

        if (!File.Exists(filePath))
            throw new FileNotFoundException($"glTF asset not found: '{filePath}'.", filePath);

        var gltfDoc = new GltfDocument();
        var gltfState = new GltfState();
        var err = gltfDoc.AppendFromFile(filePath, gltfState);
        if (err != Error.Ok)
            throw new InvalidDataException($"Godot GltfDocument failed to load '{filePath}' (Error: {err}).");

        var scene = gltfDoc.GenerateScene(gltfState);
        if (scene is null)
            throw new InvalidDataException($"Godot GltfDocument generated a null scene for '{filePath}'.");

        return scene;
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
}
