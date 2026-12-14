using System;
using System.Collections.Generic;
using System.Numerics;

namespace ModularRender.Core.Physics;

/// <summary>
/// Engine-agnostic, deterministic per-frame bone pose cache shared by Step 3.4 Secondary Motion
/// (SpringBone hair/cloth), Step 3.5 Deterministic Ragdoll, Step 4.1 Contact Physics, and Step 4.2 Soft-Tissue Physics.
/// Enables zero-allocation, frame-exact playback, reverse scrubbing, and CLI/video/3D export.
/// </summary>
public sealed class BakedBonePoseCache
{
    private readonly Quaternion[] _localRotations;
    private readonly Vector3[]? _localPositions;
    private readonly Vector3[]? _localScales;

    public BakedBonePoseCache(
        string cacheKey,
        float sampleFps,
        float startTimeSeconds,
        int frameCount,
        IReadOnlyList<string> boneNames,
        Quaternion[] localRotations,
        Vector3[]? localPositions = null,
        Vector3[]? localScales = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);
        if (!float.IsFinite(sampleFps) || sampleFps <= 0f)
            throw new ArgumentOutOfRangeException(nameof(sampleFps), "Sample FPS must be > 0.");
        if (!float.IsFinite(startTimeSeconds) || startTimeSeconds < 0f)
            throw new ArgumentOutOfRangeException(nameof(startTimeSeconds), "Start time must be >= 0.");
        if (frameCount < 0)
            throw new ArgumentOutOfRangeException(nameof(frameCount), "Frame count must be >= 0.");
        ArgumentNullException.ThrowIfNull(boneNames);
        ArgumentNullException.ThrowIfNull(localRotations);

        var expectedLength = frameCount * boneNames.Count;
        if (localRotations.Length != expectedLength)
            throw new ArgumentException($"Expected {expectedLength} rotation entries, got {localRotations.Length}.", nameof(localRotations));
        if (localPositions is not null && localPositions.Length != expectedLength)
            throw new ArgumentException($"Expected {expectedLength} position entries, got {localPositions.Length}.", nameof(localPositions));
        if (localScales is not null && localScales.Length != expectedLength)
            throw new ArgumentException($"Expected {expectedLength} scale entries, got {localScales.Length}.", nameof(localScales));

        CacheKey = cacheKey;
        SampleFps = sampleFps;
        StartTimeSeconds = startTimeSeconds;
        FrameCount = frameCount;
        BoneNames = boneNames;
        _localRotations = localRotations;
        _localPositions = localPositions;
        _localScales = localScales;
    }

    public string CacheKey { get; }
    public float SampleFps { get; }
    public float StartTimeSeconds { get; }
    public int FrameCount { get; }
    public IReadOnlyList<string> BoneNames { get; }
    public bool HasPositions => _localPositions is not null;
    public bool HasScales => _localScales is not null;
    public int BoneCount => BoneNames.Count;
    public float DurationSeconds => FrameCount <= 1 ? 0f : (FrameCount - 1) / SampleFps;
    public bool IsEmpty => FrameCount == 0 || BoneNames.Count == 0;

    /// <summary>
    /// Deterministically samples interpolated local bone rotations (and optional positions)
    /// at <paramref name="timeSeconds"/> with zero heap allocations.
    /// </summary>
    public bool SamplePose(
        float timeSeconds,
        Span<Quaternion> outRotations,
        Span<Vector3> outPositions,
        out bool wrotePositions)
    {
        return SamplePose(timeSeconds, outRotations, outPositions, Span<Vector3>.Empty, out wrotePositions, out _);
    }

    /// <summary>
    /// Deterministically samples interpolated local bone rotations, optional positions, and optional
    /// squash-and-stretch scales at <paramref name="timeSeconds"/> with zero heap allocations.
    /// </summary>
    public bool SamplePose(
        float timeSeconds,
        Span<Quaternion> outRotations,
        Span<Vector3> outPositions,
        Span<Vector3> outScales,
        out bool wrotePositions,
        out bool wroteScales)
    {
        wrotePositions = false;
        wroteScales = false;
        var boneCount = BoneNames.Count;
        if (FrameCount == 0 || boneCount == 0 || outRotations.Length < boneCount)
            return false;

        var clampedTime = MathF.Max(0f, float.IsFinite(timeSeconds) ? timeSeconds - StartTimeSeconds : 0f);
        var exactFrame = clampedTime * SampleFps;
        var frameA = Math.Clamp((int)MathF.Floor(exactFrame), 0, FrameCount - 1);
        var frameB = Math.Clamp(frameA + 1, 0, FrameCount - 1);
        var alpha = frameA == frameB ? 0f : Math.Clamp(exactFrame - frameA, 0f, 1f);

        var offsetA = frameA * boneCount;
        var offsetB = frameB * boneCount;

        if (alpha <= 1e-5f)
        {
            for (var i = 0; i < boneCount; i++)
                outRotations[i] = _localRotations[offsetA + i];

            if (_localPositions is not null && outPositions.Length >= boneCount)
            {
                for (var i = 0; i < boneCount; i++)
                    outPositions[i] = _localPositions[offsetA + i];
                wrotePositions = true;
            }

            if (_localScales is not null && outScales.Length >= boneCount)
            {
                for (var i = 0; i < boneCount; i++)
                    outScales[i] = _localScales[offsetA + i];
                wroteScales = true;
            }
        }
        else if (alpha >= 1f - 1e-5f)
        {
            for (var i = 0; i < boneCount; i++)
                outRotations[i] = _localRotations[offsetB + i];

            if (_localPositions is not null && outPositions.Length >= boneCount)
            {
                for (var i = 0; i < boneCount; i++)
                    outPositions[i] = _localPositions[offsetB + i];
                wrotePositions = true;
            }

            if (_localScales is not null && outScales.Length >= boneCount)
            {
                for (var i = 0; i < boneCount; i++)
                    outScales[i] = _localScales[offsetB + i];
                wroteScales = true;
            }
        }
        else
        {
            for (var i = 0; i < boneCount; i++)
            {
                var qA = _localRotations[offsetA + i];
                var qB = _localRotations[offsetB + i];
                if (Quaternion.Dot(qA, qB) < 0f)
                    qB = new Quaternion(-qB.X, -qB.Y, -qB.Z, -qB.W);
                outRotations[i] = Quaternion.Normalize(Quaternion.Slerp(qA, qB, alpha));
            }

            if (_localPositions is not null && outPositions.Length >= boneCount)
            {
                for (var i = 0; i < boneCount; i++)
                    outPositions[i] = Vector3.Lerp(_localPositions[offsetA + i], _localPositions[offsetB + i], alpha);
                wrotePositions = true;
            }

            if (_localScales is not null && outScales.Length >= boneCount)
            {
                for (var i = 0; i < boneCount; i++)
                    outScales[i] = Vector3.Lerp(_localScales[offsetA + i], _localScales[offsetB + i], alpha);
                wroteScales = true;
            }
        }

        return true;
    }

    public Quaternion GetFrameBoneRotation(int frameIndex, int boneSlot)
    {
        return _localRotations[(frameIndex * BoneNames.Count) + boneSlot];
    }

    public Vector3 GetFrameBonePosition(int frameIndex, int boneSlot)
    {
        return _localPositions is not null
            ? _localPositions[(frameIndex * BoneNames.Count) + boneSlot]
            : Vector3.Zero;
    }

    public Vector3 GetFrameBoneScale(int frameIndex, int boneSlot)
    {
        return _localScales is not null
            ? _localScales[(frameIndex * BoneNames.Count) + boneSlot]
            : Vector3.One;
    }
}

/// <summary>
/// Builder for incrementally populating a <see cref="BakedBonePoseCache"/> during fixed-timestep simulation.
/// </summary>
public sealed class BakedBonePoseCacheBuilder
{
    private readonly string _cacheKey;
    private readonly float _sampleFps;
    private readonly float _startTimeSeconds;
    private readonly int _frameCount;
    private readonly string[] _boneNames;
    private readonly Quaternion[] _rotations;
    private readonly Vector3[]? _positions;
    private readonly Vector3[]? _scales;

    public BakedBonePoseCacheBuilder(
        string cacheKey,
        float sampleFps,
        float startTimeSeconds,
        int frameCount,
        IReadOnlyList<string> boneNames,
        bool includePositions = false,
        bool includeScales = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);
        if (!float.IsFinite(sampleFps) || sampleFps <= 0f)
            throw new ArgumentOutOfRangeException(nameof(sampleFps));
        if (frameCount < 0)
            throw new ArgumentOutOfRangeException(nameof(frameCount));
        ArgumentNullException.ThrowIfNull(boneNames);

        _cacheKey = cacheKey;
        _sampleFps = sampleFps;
        _startTimeSeconds = MathF.Max(0f, startTimeSeconds);
        _frameCount = frameCount;
        _boneNames = new string[boneNames.Count];
        for (var i = 0; i < boneNames.Count; i++)
            _boneNames[i] = boneNames[i];

        var total = frameCount * _boneNames.Length;
        _rotations = new Quaternion[total];
        for (var i = 0; i < total; i++)
            _rotations[i] = Quaternion.Identity;

        _positions = includePositions ? new Vector3[total] : null;
        if (includeScales)
        {
            _scales = new Vector3[total];
            for (var i = 0; i < total; i++)
                _scales[i] = Vector3.One;
        }
    }

    public int FrameCount => _frameCount;
    public int BoneCount => _boneNames.Length;

    public void SetBoneRotation(int frameIndex, int boneSlot, Quaternion localRotation)
    {
        if ((uint)frameIndex >= (uint)_frameCount || (uint)boneSlot >= (uint)_boneNames.Length)
            return;

        _rotations[(frameIndex * _boneNames.Length) + boneSlot] = Quaternion.Normalize(localRotation);
    }

    public void SetBonePosition(int frameIndex, int boneSlot, Vector3 localPosition)
    {
        if (_positions is null || (uint)frameIndex >= (uint)_frameCount || (uint)boneSlot >= (uint)_boneNames.Length)
            return;

        _positions[(frameIndex * _boneNames.Length) + boneSlot] = localPosition;
    }

    public void SetBoneScale(int frameIndex, int boneSlot, Vector3 localScale)
    {
        if (_scales is null || (uint)frameIndex >= (uint)_frameCount || (uint)boneSlot >= (uint)_boneNames.Length)
            return;

        _scales[(frameIndex * _boneNames.Length) + boneSlot] = localScale;
    }

    public BakedBonePoseCache Build()
    {
        return new BakedBonePoseCache(
            _cacheKey,
            _sampleFps,
            _startTimeSeconds,
            _frameCount,
            _boneNames,
            _rotations,
            _positions,
            _scales);
    }
}
