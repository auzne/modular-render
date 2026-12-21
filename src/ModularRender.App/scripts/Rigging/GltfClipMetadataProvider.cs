using System;
using System.IO;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;
using ModularRender.Core.Packs;
using ModularRender.Core.Rigging;

namespace ModularRender.App.Rigging;

/// <summary>
/// Runtime fallback <see cref="IClipMetadataProvider"/> resolving clip durations directly from
/// glTF 2.0 (<c>.glb</c>/<c>.gltf</c>) files across one or more packs when <see cref="AnimationClipRef.DurationSeconds"/> is omitted.
/// </summary>
public sealed class GltfClipMetadataProvider : IClipMetadataProvider
{
    private readonly GltfHumanoidRigAdapter _adapter;
    private readonly IPackAssetResolver _assetResolver;

    public GltfClipMetadataProvider(GltfHumanoidRigAdapter adapter, IPackAssetResolver assetResolver)
    {
        _adapter = adapter ?? throw new ArgumentNullException(nameof(adapter));
        _assetResolver = assetResolver ?? throw new ArgumentNullException(nameof(assetResolver));
    }

    public GltfClipMetadataProvider(GltfHumanoidRigAdapter adapter, string singlePackRootDirectory)
        : this(adapter, CreateSinglePackResolver(singlePackRootDirectory))
    {
    }

    public bool TryGetDurationSeconds(AnimationClipRef clipRef, out float durationSeconds)
        => TryGetDurationSeconds(packId: null, clipRef, out durationSeconds);

    public bool TryGetDurationSeconds(string? packId, AnimationClipRef clipRef, out float durationSeconds)
    {
        ArgumentNullException.ThrowIfNull(clipRef);

        if (!_assetResolver.TryResolveFilePath(packId, clipRef.File, out var resolvedPath) ||
            !File.Exists(resolvedPath) ||
            (!_adapter.CanLoad(resolvedPath) &&
             !MmdMotionParser.IsMmdMotionOrPosePath(resolvedPath) &&
             !BvhMotionParser.IsBvhFilePath(resolvedPath)))
        {
            durationSeconds = 0f;
            return false;
        }

        var clips = _adapter.GetOrLoadRawClips(resolvedPath);
        if (clips.TryGetValue(clipRef.Clip, out var clip) && clip.Length > 0f)
        {
            durationSeconds = (float)clip.Length;
            return true;
        }

        foreach (var (name, candidate) in clips)
        {
            var slash = name.LastIndexOf('/');
            var bare = slash >= 0 ? name[(slash + 1)..] : name;
            if (string.Equals(bare, clipRef.Clip, StringComparison.OrdinalIgnoreCase) && candidate.Length > 0f)
            {
                durationSeconds = (float)candidate.Length;
                return true;
            }
        }

        durationSeconds = 0f;
        return false;
    }

    private static MultiPackAssetResolver CreateSinglePackResolver(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var resolver = new MultiPackAssetResolver();
        resolver.RegisterDirectoryPack("default", directory);
        return resolver;
    }
}
