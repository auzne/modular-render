using System;
using System.IO;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;

namespace ModularRender.App.Rigging;

/// <summary>
/// Runtime fallback <see cref="IClipMetadataProvider"/> resolving clip durations directly from
/// glTF 2.0 (<c>.glb</c>/<c>.gltf</c>) files when <see cref="AnimationClipRef.DurationSeconds"/> is omitted.
/// </summary>
public sealed class GltfClipMetadataProvider : IClipMetadataProvider
{
    private readonly GltfHumanoidRigAdapter _adapter;
    private readonly Func<string, string> _resolveFilePath;

    public GltfClipMetadataProvider(GltfHumanoidRigAdapter adapter, string packRootDirectory)
        : this(adapter, relativePath => Path.Combine(packRootDirectory, relativePath))
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packRootDirectory);
    }

    public GltfClipMetadataProvider(GltfHumanoidRigAdapter adapter, Func<string, string> resolveFilePath)
    {
        _adapter = adapter ?? throw new ArgumentNullException(nameof(adapter));
        _resolveFilePath = resolveFilePath ?? throw new ArgumentNullException(nameof(resolveFilePath));
    }

    public bool TryGetDurationSeconds(AnimationClipRef clipRef, out float durationSeconds)
    {
        ArgumentNullException.ThrowIfNull(clipRef);

        var resolvedPath = _resolveFilePath(clipRef.File);
        if (!File.Exists(resolvedPath) || !_adapter.CanLoad(resolvedPath))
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
}
