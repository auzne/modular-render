using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModularRender.Core.Rigging;

/// <summary>
/// Smoothing preset for the One-Euro adaptive landmark filter used by <see cref="WebcamPoseSolver"/>.
/// </summary>
public enum PoseSmoothingPreset
{
    Off = 0,
    Low = 1,
    Balanced = 2,
    Smooth = 3
}

/// <summary>
/// Single 3D pose landmark with visibility confidence in [0, 1].
/// </summary>
public sealed record PoseLandmark3D(
    float X,
    float Y,
    float Z,
    float Visibility = 1.0f)
{
    public Vector3 ToVector3() => new(X, Y, Z);
}

/// <summary>
/// One timestamped frame of 3D pose landmarks (MediaPipe 33-landmark names or canonical joint names).
/// </summary>
public sealed class PoseLandmarkFrame
{
    public float TimeSeconds { get; set; }
    public Dictionary<string, PoseLandmark3D> Landmarks { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Optional world root offset in meters (X, Y, Z) in the document's coordinate space.</summary>
    public float[]? RootOffsetMeters { get; set; }

    /// <summary>Optional normalized image-space hip center [u, v, depthScale] from 2D video/webcam tracking.</summary>
    public float[]? HipScreenPosition { get; set; }
}

/// <summary>
/// Serializable 3D pose sequence document (<c>.mrpose.json</c>) produced by the webcam/video
/// capture bridge or imported from external MediaPipe / 3D pose estimators.
/// </summary>
public sealed class PoseCaptureSequenceDocument
{
    public int SchemaVersion { get; set; } = 1;
    public string Name { get; set; } = "Webcam Mocap";

    /// <summary>
    /// <c>"mediapipe_world"</c> (Y-down, Z away from camera, +X subject left when facing camera)
    /// or <c>"yup_meters"</c> (Y-up, +Z forward, +X character left).
    /// </summary>
    public string CoordinateSpace { get; set; } = "mediapipe_world";

    public float Fps { get; set; } = 30f;
    public List<PoseLandmarkFrame> Frames { get; set; } = [];
}

/// <summary>
/// Configuration options controlling how 3D pose landmarks are filtered and converted into a <c>.bvh</c> motion.
/// </summary>
public sealed record WebcamPoseConversionOptions(
    float TargetFps = 30f,
    bool MirrorLeftRight = false,
    bool RootMotion = false,
    PoseSmoothingPreset Smoothing = PoseSmoothingPreset.Balanced,
    float MinVisibility = 0.25f,
    float StandingHipHeightMeters = 0.95f);

/// <summary>
/// Pure-C# 1-Euro adaptive low-pass filter (Casiez et al., CHI 2012) for smooth, low-latency 3D pose filtering.
/// </summary>
public sealed class OneEuroFilter3
{
    private readonly float _minCutoff;
    private readonly float _beta;
    private readonly float _dCutoff;
    private bool _initialized;
    private Vector3 _prevValue;
    private Vector3 _prevDerivative;

    public OneEuroFilter3(float minCutoff = 1.4f, float beta = 0.08f, float dCutoff = 1.0f)
    {
        _minCutoff = MathF.Max(0.01f, minCutoff);
        _beta = MathF.Max(0f, beta);
        _dCutoff = MathF.Max(0.01f, dCutoff);
    }

    public Vector3 Filter(Vector3 value, float dtSeconds)
    {
        if (!_initialized || dtSeconds <= 1e-5f)
        {
            _initialized = true;
            _prevValue = value;
            _prevDerivative = Vector3.Zero;
            return value;
        }

        var derivative = (value - _prevValue) / dtSeconds;
        var alphaD = ComputeAlpha(_dCutoff, dtSeconds);
        var smoothedDerivative = Vector3.Lerp(_prevDerivative, derivative, alphaD);

        var speed = smoothedDerivative.Length();
        var cutoff = _minCutoff + _beta * speed;
        var alpha = ComputeAlpha(cutoff, dtSeconds);
        var filtered = Vector3.Lerp(_prevValue, value, alpha);

        _prevValue = filtered;
        _prevDerivative = smoothedDerivative;
        return filtered;
    }

    private static float ComputeAlpha(float cutoffHz, float dtSeconds)
    {
        var tau = 1f / (2f * MathF.PI * MathF.Max(1e-4f, cutoffHz));
        return 1f / (1f + tau / dtSeconds);
    }
}

/// <summary>
/// Pure-C# analytical 3D landmark-to-BVH motion solver. Converts MediaPipe 33-landmark (or named 3D landmark)
/// sequences from live webcams, videos, or <c>.mrpose.json</c> files into clean, standard T-pose Y-up
/// <see cref="BvhMotionDocument"/> clips that retarget seamlessly onto any Modular Render character rig.
/// </summary>
public static class WebcamPoseSolver
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly string[] CanonicalLandmarkKeys =
    [
        "nose",
        "left_ear", "right_ear",
        "left_shoulder", "right_shoulder",
        "left_elbow", "right_elbow",
        "left_wrist", "right_wrist",
        "left_index", "right_index",
        "left_hip", "right_hip",
        "left_knee", "right_knee",
        "left_ankle", "right_ankle",
        "left_heel", "right_heel",
        "left_foot_index", "right_foot_index"
    ];

    private static readonly Dictionary<string, string> NumericIndexToName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["0"] = "nose",
        ["7"] = "left_ear",
        ["8"] = "right_ear",
        ["11"] = "left_shoulder",
        ["12"] = "right_shoulder",
        ["13"] = "left_elbow",
        ["14"] = "right_elbow",
        ["15"] = "left_wrist",
        ["16"] = "right_wrist",
        ["19"] = "left_index",
        ["20"] = "right_index",
        ["23"] = "left_hip",
        ["24"] = "right_hip",
        ["25"] = "left_knee",
        ["26"] = "right_knee",
        ["27"] = "left_ankle",
        ["28"] = "right_ankle",
        ["29"] = "left_heel",
        ["30"] = "right_heel",
        ["31"] = "left_foot_index",
        ["32"] = "right_foot_index"
    };

    private static readonly Dictionary<string, string> MirrorSwapPairs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["left_ear"] = "right_ear",
        ["right_ear"] = "left_ear",
        ["left_shoulder"] = "right_shoulder",
        ["right_shoulder"] = "left_shoulder",
        ["left_elbow"] = "right_elbow",
        ["right_elbow"] = "left_elbow",
        ["left_wrist"] = "right_wrist",
        ["right_wrist"] = "left_wrist",
        ["left_index"] = "right_index",
        ["right_index"] = "left_index",
        ["left_hip"] = "right_hip",
        ["right_hip"] = "left_hip",
        ["left_knee"] = "right_knee",
        ["right_knee"] = "left_knee",
        ["left_ankle"] = "right_ankle",
        ["right_ankle"] = "left_ankle",
        ["left_heel"] = "right_heel",
        ["right_heel"] = "left_heel",
        ["left_foot_index"] = "right_foot_index",
        ["right_foot_index"] = "left_foot_index"
    };

    public static bool IsPoseJsonFilePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        return path.EndsWith(".mrpose.json", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
    }

    public static PoseCaptureSequenceDocument LoadPoseJsonFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!File.Exists(filePath))
            throw new FileNotFoundException($"Pose JSON file not found: '{filePath}'.", filePath);

        var json = File.ReadAllText(filePath);
        return ParsePoseJson(json, Path.GetFileNameWithoutExtension(filePath));
    }

    public static PoseCaptureSequenceDocument ParsePoseJson(string json, string fallbackName = "Webcam Mocap")
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException("Pose JSON content is empty.");

        var doc = JsonSerializer.Deserialize<PoseCaptureSequenceDocument>(json, JsonOptions);
        if (doc is null || doc.Frames is null || doc.Frames.Count == 0)
            throw new InvalidDataException("Pose JSON does not contain any landmark frames.");

        if (string.IsNullOrWhiteSpace(doc.Name))
            doc.Name = fallbackName;
        if (!float.IsFinite(doc.Fps) || doc.Fps <= 0.1f)
            doc.Fps = 30f;

        return doc;
    }

    public static string SerializePoseJson(PoseCaptureSequenceDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return JsonSerializer.Serialize(document, JsonOptions);
    }

    /// <summary>
    /// Converts a captured 3D landmark sequence into a standard T-pose Y-up metric <see cref="BvhMotionDocument"/>.
    /// </summary>
    public static BvhMotionDocument ConvertToBvh(
        PoseCaptureSequenceDocument sequence,
        WebcamPoseConversionOptions? options = null,
        string? clipNameOverride = null)
    {
        ArgumentNullException.ThrowIfNull(sequence);
        if (sequence.Frames is null || sequence.Frames.Count == 0)
            throw new InvalidDataException("Cannot convert an empty pose sequence to BVH.");

        options ??= new WebcamPoseConversionOptions();
        var fps = options.TargetFps > 1f
            ? options.TargetFps
            : (sequence.Fps > 1f ? sequence.Fps : 30f);
        var frameTime = 1f / fps;
        var isMediaPipeWorld = !string.Equals(sequence.CoordinateSpace, "yup_meters", StringComparison.OrdinalIgnoreCase);
        var minVis = Math.Clamp(options.MinVisibility, 0f, 1f);
        var standingHipHeight = Math.Clamp(options.StandingHipHeightMeters, 0.4f, 1.5f);

        // 1. Extract & convert landmarks to canonical right-handed Y-up meters per frame, with visibility carry-forward.
        var convertedFrames = ExtractAndFilterLandmarks(
            sequence.Frames,
            isMediaPipeWorld,
            options.MirrorLeftRight,
            minVis,
            options.Smoothing,
            frameTime);

        // 2. Build canonical T-pose BVH hierarchy (17 humanoid joints, ZXY Euler, Y-up meters).
        var (root, joints, totalChannels) = BuildCanonicalHumanoidHierarchy(standingHipHeight);

        // 3. Solve joint rotations & root position per frame.
        var bvhFrames = new List<float[]>(convertedFrames.Count);
        Vector3? baselineRootRaw = null;
        float? baselineStandingDrop = null;

        for (var f = 0; f < convertedFrames.Count; f++)
        {
            var lm = convertedFrames[f].Landmarks;
            var rawRoot = convertedFrames[f].RootPosition;

            // Compute hip center & standing vertical displacement from ankle height when available.
            var hasLHip = lm.TryGetValue("left_hip", out var lHip);
            var hasRHip = lm.TryGetValue("right_hip", out var rHip);
            var hipCenter = (hasLHip && hasRHip) ? (lHip + rHip) * 0.5f : Vector3.Zero;

            var hasLAnkle = lm.TryGetValue("left_ankle", out var lAnkle);
            var hasRAnkle = lm.TryGetValue("right_ankle", out var rAnkle);
            if (hasLAnkle && hasRAnkle)
            {
                var lowestFootY = MathF.Min(lAnkle.Y, rAnkle.Y);
                var currentHipAboveFoot = Math.Clamp(hipCenter.Y - lowestFootY, 0.30f, 1.35f);
                baselineStandingDrop ??= currentHipAboveFoot;
            }

            Vector3 hipWorldPos;
            if (options.RootMotion)
            {
                baselineRootRaw ??= rawRoot;
                var delta = rawRoot - baselineRootRaw.Value;
                hipWorldPos = new Vector3(
                    delta.X,
                    Math.Clamp(standingHipHeight + delta.Y, 0.20f, 2.50f),
                    delta.Z);
            }
            else
            {
                var verticalDelta = 0f;
                if (hasLAnkle && hasRAnkle && baselineStandingDrop.HasValue)
                {
                    var lowestFootY = MathF.Min(lAnkle.Y, rAnkle.Y);
                    var currentHipAboveFoot = Math.Clamp(hipCenter.Y - lowestFootY, 0.30f, 1.35f);
                    verticalDelta = currentHipAboveFoot - baselineStandingDrop.Value;
                }
                hipWorldPos = new Vector3(0f, Math.Clamp(standingHipHeight + verticalDelta, 0.25f, 2.20f), 0f);
            }

            var worldRots = SolveHumanoidWorldRotations(lm);

            // Pack channels: Root (6: XYZ pos + ZXY rot), every child (3: ZXY rot).
            var row = new float[totalChannels];
            for (var j = 0; j < joints.Count; j++)
            {
                var joint = joints[j];
                var worldRot = worldRots.TryGetValue(joint.Name, out var wr) ? wr : Quaternion.Identity;
                var parentWorldRot = joint.ParentIndex >= 0 &&
                                     worldRots.TryGetValue(joints[joint.ParentIndex].Name, out var pwr)
                    ? pwr
                    : Quaternion.Identity;

                var localRot = BvhMotionParser.SafeNormalize(Quaternion.Conjugate(parentWorldRot) * worldRot);
                var (zDeg, xDeg, yDeg) = BvhMotionWriter.QuaternionToIntrinsicZxyDegrees(localRot);

                var chIdx = joint.ChannelStartIndex;
                if (joint.IsRoot)
                {
                    // Root OFFSET is (0, standingHipHeight, 0); channels store displacement from OFFSET
                    // or wait: setting Root OFFSET to (0, 0, 0) and writing absolute hipWorldPos in channels
                    // matches standard BVH (CMU, Mixamo, Blender) universally!
                    row[chIdx + 0] = hipWorldPos.X;
                    row[chIdx + 1] = hipWorldPos.Y;
                    row[chIdx + 2] = hipWorldPos.Z;
                    row[chIdx + 3] = zDeg;
                    row[chIdx + 4] = xDeg;
                    row[chIdx + 5] = yDeg;
                }
                else
                {
                    row[chIdx + 0] = zDeg;
                    row[chIdx + 1] = xDeg;
                    row[chIdx + 2] = yDeg;
                }
            }

            bvhFrames.Add(row);
        }

        // Parse back through BvhMotionParser metadata rules by populating metric rest positions identically.
        var clipName = !string.IsNullOrWhiteSpace(clipNameOverride)
            ? clipNameOverride.Trim()
            : (!string.IsNullOrWhiteSpace(sequence.Name) ? sequence.Name.Trim() : "Webcam Mocap");

        var initialDoc = new BvhMotionDocument
        {
            Name = clipName,
            Root = root,
            Joints = joints,
            TotalChannelCount = totalChannels,
            FrameCount = bvhFrames.Count,
            FrameTimeSeconds = frameTime,
            Frames = bvhFrames,
            DetectedScaleToMeters = 1.0f,
            WasZUpConverted = false,
            SourceHipHeightMeters = standingHipHeight,
            EffectiveRootRestPositionMeters = new Vector3(0f, standingHipHeight, 0f)
        };

        // Round-trip metadata population so LocalRestOffsetMeters / WorldRestPositionMeters match BvhMotionParser 100%.
        var serialized = BvhMotionWriter.WriteToString(initialDoc);
        return BvhMotionParser.ParseText(serialized, clipName);
    }

    private sealed record FilteredFrame(
        Dictionary<string, Vector3> Landmarks,
        Vector3 RootPosition);

    private static List<FilteredFrame> ExtractAndFilterLandmarks(
        IReadOnlyList<PoseLandmarkFrame> rawFrames,
        bool isMediaPipeWorld,
        bool mirrorLeftRight,
        float minVisibility,
        PoseSmoothingPreset smoothing,
        float defaultDt)
    {
        var (minCutoff, beta) = smoothing switch
        {
            PoseSmoothingPreset.Low => (2.6f, 0.25f),
            PoseSmoothingPreset.Balanced => (1.3f, 0.08f),
            PoseSmoothingPreset.Smooth => (0.65f, 0.02f),
            _ => (0f, 0f)
        };
        var useFilter = smoothing != PoseSmoothingPreset.Off;

        var filters = new Dictionary<string, OneEuroFilter3>(StringComparer.OrdinalIgnoreCase);
        OneEuroFilter3? rootFilter = useFilter ? new OneEuroFilter3(minCutoff, beta) : null;
        var lastGood = new Dictionary<string, Vector3>(StringComparer.OrdinalIgnoreCase);
        var lastRoot = Vector3.Zero;
        float? prevTime = null;

        var result = new List<FilteredFrame>(rawFrames.Count);

        for (var i = 0; i < rawFrames.Count; i++)
        {
            var frame = rawFrames[i];
            var dt = prevTime.HasValue && frame.TimeSeconds > prevTime.Value + 1e-4f
                ? frame.TimeSeconds - prevTime.Value
                : defaultDt;
            prevTime = frame.TimeSeconds;

            // Normalize raw dictionary keys (handles both numeric "11" and named "left_shoulder").
            var rawMap = new Dictionary<string, PoseLandmark3D>(StringComparer.OrdinalIgnoreCase);
            if (frame.Landmarks is not null)
            {
                foreach (var (rawKey, lm) in frame.Landmarks)
                {
                    var key = NumericIndexToName.TryGetValue(rawKey, out var mapped)
                        ? mapped
                        : rawKey.Trim().ToLowerInvariant();
                    rawMap[key] = lm;
                }
            }

            var frameLandmarks = new Dictionary<string, Vector3>(StringComparer.OrdinalIgnoreCase);
            foreach (var key in CanonicalLandmarkKeys)
            {
                var lookupKey = mirrorLeftRight && MirrorSwapPairs.TryGetValue(key, out var swapped)
                    ? swapped
                    : key;

                Vector3 pos;
                if (rawMap.TryGetValue(lookupKey, out var lm) &&
                    lm.Visibility >= minVisibility &&
                    IsFinite(lm))
                {
                    pos = ConvertLandmarkSpace(lm.ToVector3(), isMediaPipeWorld, mirrorLeftRight);
                    lastGood[key] = pos;
                }
                else if (lastGood.TryGetValue(key, out var prevPos))
                {
                    pos = prevPos;
                }
                else
                {
                    continue;
                }

                if (useFilter)
                {
                    if (!filters.TryGetValue(key, out var filter))
                    {
                        filter = new OneEuroFilter3(minCutoff, beta);
                        filters[key] = filter;
                    }
                    pos = filter.Filter(pos, dt);
                }

                frameLandmarks[key] = pos;
            }

            // Compute root displacement (prefer explicit RootOffsetMeters, fallback to HipScreenPosition estimate).
            var rootPos = lastRoot;
            if (frame.RootOffsetMeters is { Length: >= 3 } ro &&
                float.IsFinite(ro[0]) && float.IsFinite(ro[1]) && float.IsFinite(ro[2]))
            {
                rootPos = ConvertLandmarkSpace(new Vector3(ro[0], ro[1], ro[2]), isMediaPipeWorld, mirrorLeftRight);
            }
            else if (frame.HipScreenPosition is { Length: >= 2 } hs &&
                     float.IsFinite(hs[0]) && float.IsFinite(hs[1]))
            {
                // Map normalized [0..1] screen coords to approximate world meters (~2.2m horizontal, ~1.5m vertical span).
                var sx = (hs[0] - 0.5f) * 2.2f;
                var sy = -(hs[1] - 0.5f) * 1.5f;
                var sz = hs.Length >= 3 && float.IsFinite(hs[2]) ? -hs[2] * 1.5f : 0f;
                rootPos = new Vector3(mirrorLeftRight ? -sx : sx, sy, sz);
            }

            lastRoot = rootPos;
            if (rootFilter is not null)
                rootPos = rootFilter.Filter(rootPos, dt);

            result.Add(new FilteredFrame(frameLandmarks, rootPos));
        }

        return result;
    }

    private static Vector3 ConvertLandmarkSpace(Vector3 p, bool isMediaPipeWorld, bool mirror)
    {
        var yup = isMediaPipeWorld ? new Vector3(p.X, -p.Y, -p.Z) : p;
        return mirror ? new Vector3(-yup.X, yup.Y, yup.Z) : yup;
    }

    private static bool IsFinite(PoseLandmark3D lm) =>
        float.IsFinite(lm.X) && float.IsFinite(lm.Y) && float.IsFinite(lm.Z) && float.IsFinite(lm.Visibility);

    /// <summary>
    /// Analytically solves world-space rotations for each humanoid joint in canonical Y-up T-pose coordinates:
    /// +Y up, +Z forward, +X character left.
    /// </summary>
    private static Dictionary<string, Quaternion> SolveHumanoidWorldRotations(
        IReadOnlyDictionary<string, Vector3> lm)
    {
        var rots = new Dictionary<string, Quaternion>(StringComparer.Ordinal);

        // --- 1. Hips / Pelvis ---
        var hasLHip = lm.TryGetValue("left_hip", out var lHip);
        var hasRHip = lm.TryGetValue("right_hip", out var rHip);
        var hasLShoulder = lm.TryGetValue("left_shoulder", out var lShoulder);
        var hasRShoulder = lm.TryGetValue("right_shoulder", out var rShoulder);

        var hipCenter = (hasLHip && hasRHip) ? (lHip + rHip) * 0.5f : Vector3.Zero;
        var shoulderCenter = (hasLShoulder && hasRShoulder)
            ? (lShoulder + rShoulder) * 0.5f
            : hipCenter + new Vector3(0f, 0.50f, 0f);

        var spineDir = SafeNormalizeOr(shoulderCenter - hipCenter, Vector3.UnitY);
        var hipLeftDir = (hasLHip && hasRHip)
            ? SafeNormalizeOr(lHip - rHip, Vector3.UnitX)
            : Vector3.UnitX;
        var shoulderLeftDir = (hasLShoulder && hasRShoulder)
            ? SafeNormalizeOr(lShoulder - rShoulder, hipLeftDir)
            : hipLeftDir;

        var hipsWorld = BasisFromLeftAndUp(hipLeftDir, spineDir);
        var chestWorld = BasisFromLeftAndUp(shoulderLeftDir, spineDir);
        var spineWorld = BvhMotionParser.SafeNormalize(Quaternion.Slerp(hipsWorld, chestWorld, 0.5f));

        rots["Hips"] = hipsWorld;
        rots["Spine"] = spineWorld;
        rots["Chest"] = chestWorld;

        // --- 2. Neck & Head ---
        var chestForward = Vector3.Transform(Vector3.UnitZ, chestWorld);
        var headWorld = chestWorld;
        if (lm.TryGetValue("nose", out var nose))
        {
            var hasLEar = lm.TryGetValue("left_ear", out var lEar);
            var hasREar = lm.TryGetValue("right_ear", out var rEar);
            var headLeft = (hasLEar && hasREar)
                ? SafeNormalizeOr(lEar - rEar, shoulderLeftDir)
                : shoulderLeftDir;

            var earCenter = (hasLEar && hasREar)
                ? (lEar + rEar) * 0.5f
                : shoulderCenter + spineDir * 0.20f;
            var headForward = SafeNormalizeOr(nose - earCenter, chestForward);
            headWorld = BasisFromLeftAndForward(headLeft, headForward);
        }

        var neckWorld = BvhMotionParser.SafeNormalize(Quaternion.Slerp(chestWorld, headWorld, 0.5f));
        rots["Neck"] = neckWorld;
        rots["Head"] = headWorld;

        // --- 3. Left Arm (rest direction: +X, rest up: +Y, rest forward: +Z) ---
        var chestUp = Vector3.Transform(Vector3.UnitY, chestWorld);
        SolveArmChain(
            lm,
            isLeft: true,
            parentWorld: chestWorld,
            fallbackUp: chestUp,
            fallbackForward: chestForward,
            shoulderKey: "left_shoulder",
            elbowKey: "left_elbow",
            wristKey: "left_wrist",
            indexKey: "left_index",
            upperName: "LeftUpperArm",
            lowerName: "LeftLowerArm",
            handName: "LeftHand",
            rots);

        // --- 4. Right Arm (rest direction: -X, rest up: +Y, rest forward: +Z) ---
        SolveArmChain(
            lm,
            isLeft: false,
            parentWorld: chestWorld,
            fallbackUp: chestUp,
            fallbackForward: chestForward,
            shoulderKey: "right_shoulder",
            elbowKey: "right_elbow",
            wristKey: "right_wrist",
            indexKey: "right_index",
            upperName: "RightUpperArm",
            lowerName: "RightLowerArm",
            handName: "RightHand",
            rots);

        // --- 5. Left & Right Legs (rest direction: -Y, rest left: +X, rest forward: +Z) ---
        var hipsLeft = Vector3.Transform(Vector3.UnitX, hipsWorld);
        var hipsForward = Vector3.Transform(Vector3.UnitZ, hipsWorld);
        SolveLegChain(
            lm,
            hipsWorld: hipsWorld,
            fallbackLeft: hipsLeft,
            fallbackForward: hipsForward,
            hipKey: "left_hip",
            kneeKey: "left_knee",
            ankleKey: "left_ankle",
            heelKey: "left_heel",
            toeKey: "left_foot_index",
            upperName: "LeftUpperLeg",
            lowerName: "LeftLowerLeg",
            footName: "LeftFoot",
            rots);

        SolveLegChain(
            lm,
            hipsWorld: hipsWorld,
            fallbackLeft: hipsLeft,
            fallbackForward: hipsForward,
            hipKey: "right_hip",
            kneeKey: "right_knee",
            ankleKey: "right_ankle",
            heelKey: "right_heel",
            toeKey: "right_foot_index",
            upperName: "RightUpperLeg",
            lowerName: "RightLowerLeg",
            footName: "RightFoot",
            rots);

        return rots;
    }

    private static void SolveArmChain(
        IReadOnlyDictionary<string, Vector3> lm,
        bool isLeft,
        Quaternion parentWorld,
        Vector3 fallbackUp,
        Vector3 fallbackForward,
        string shoulderKey,
        string elbowKey,
        string wristKey,
        string indexKey,
        string upperName,
        string lowerName,
        string handName,
        Dictionary<string, Quaternion> rots)
    {
        if (!lm.TryGetValue(shoulderKey, out var shoulder) || !lm.TryGetValue(elbowKey, out var elbow))
        {
            rots[upperName] = parentWorld;
            rots[lowerName] = parentWorld;
            rots[handName] = parentWorld;
            return;
        }

        var upperDir = SafeNormalizeOr(elbow - shoulder, isLeft ? Vector3.UnitX : -Vector3.UnitX);
        var hasWrist = lm.TryGetValue(wristKey, out var wrist);
        var lowerDir = hasWrist ? SafeNormalizeOr(wrist - elbow, upperDir) : upperDir;

        // Use elbow bend plane when the arm is bent (> ~12°), else fall back to torso up/forward hint.
        var bendCross = Vector3.Cross(upperDir, lowerDir);
        var upHint = fallbackUp;
        if (bendCross.LengthSquared() > 0.04f)
        {
            // When bending elbow forward:
            // Left arm (+X -> +Z): cross(+X, +Z) = -Y -> negate to get +Y (up).
            // Right arm (-X -> +Z): cross(-X, +Z) = +Y -> keep +Y (up).
            var candidateUp = isLeft ? -bendCross : bendCross;
            if (Vector3.Dot(candidateUp, fallbackUp) < -0.35f)
                candidateUp = -candidateUp;
            upHint = SafeNormalizeOr(candidateUp, fallbackUp);
        }

        var upperWorld = isLeft
            ? BasisFromXAndUp(upperDir, upHint, fallbackForward)
            : BasisFromXAndUp(-upperDir, upHint, fallbackForward);

        var upperUp = Vector3.Transform(Vector3.UnitY, upperWorld);
        var upperFwd = Vector3.Transform(Vector3.UnitZ, upperWorld);
        var lowerWorld = isLeft
            ? BasisFromXAndUp(lowerDir, upperUp, upperFwd)
            : BasisFromXAndUp(-lowerDir, upperUp, upperFwd);

        var handWorld = lowerWorld;
        if (hasWrist && lm.TryGetValue(indexKey, out var indexTip))
        {
            var handDir = SafeNormalizeOr(indexTip - wrist, lowerDir);
            var lowerUp = Vector3.Transform(Vector3.UnitY, lowerWorld);
            var lowerFwd = Vector3.Transform(Vector3.UnitZ, lowerWorld);
            handWorld = isLeft
                ? BasisFromXAndUp(handDir, lowerUp, lowerFwd)
                : BasisFromXAndUp(-handDir, lowerUp, lowerFwd);
        }

        rots[upperName] = upperWorld;
        rots[lowerName] = lowerWorld;
        rots[handName] = handWorld;
    }

    private static void SolveLegChain(
        IReadOnlyDictionary<string, Vector3> lm,
        Quaternion hipsWorld,
        Vector3 fallbackLeft,
        Vector3 fallbackForward,
        string hipKey,
        string kneeKey,
        string ankleKey,
        string heelKey,
        string toeKey,
        string upperName,
        string lowerName,
        string footName,
        Dictionary<string, Quaternion> rots)
    {
        if (!lm.TryGetValue(hipKey, out var hip) || !lm.TryGetValue(kneeKey, out var knee))
        {
            rots[upperName] = hipsWorld;
            rots[lowerName] = hipsWorld;
            rots[footName] = hipsWorld;
            return;
        }

        var thighDown = SafeNormalizeOr(knee - hip, -Vector3.UnitY);
        var hasAnkle = lm.TryGetValue(ankleKey, out var ankle);
        var shinDown = hasAnkle ? SafeNormalizeOr(ankle - knee, thighDown) : thighDown;

        // Knee bends backward (shin goes behind thigh-forward plane): cross(thighDown, shinDown) aligns with -left (+X negated).
        var bendCross = Vector3.Cross(thighDown, shinDown);
        var legLeftHint = fallbackLeft;
        if (bendCross.LengthSquared() > 0.04f)
        {
            var candidateLeft = Vector3.Dot(bendCross, fallbackLeft) >= 0f ? bendCross : -bendCross;
            legLeftHint = SafeNormalizeOr(candidateLeft, fallbackLeft);
        }

        // Rest leg points along -Y, so bone's +Y axis points along -thighDown.
        var upperWorld = BasisFromLeftAndUp(legLeftHint, -thighDown, fallbackForward);
        var upperLeft = Vector3.Transform(Vector3.UnitX, upperWorld);
        var upperFwd = Vector3.Transform(Vector3.UnitZ, upperWorld);
        var lowerWorld = BasisFromLeftAndUp(upperLeft, -shinDown, upperFwd);

        var footWorld = lowerWorld;
        if (hasAnkle && lm.TryGetValue(toeKey, out var toe))
        {
            var origin = lm.TryGetValue(heelKey, out var heel) ? heel : ankle;
            var footForward = SafeNormalizeOr(toe - origin, Vector3.Transform(Vector3.UnitZ, lowerWorld));
            var lowerLeft = Vector3.Transform(Vector3.UnitX, lowerWorld);
            footWorld = BasisFromLeftAndForward(lowerLeft, footForward);
        }

        rots[upperName] = upperWorld;
        rots[lowerName] = lowerWorld;
        rots[footName] = footWorld;
    }

    private static Quaternion BasisFromLeftAndUp(Vector3 leftHint, Vector3 upAxis, Vector3? fallbackForward = null)
    {
        var y = SafeNormalizeOr(upAxis, Vector3.UnitY);
        var z = Vector3.Cross(leftHint, y);
        if (z.LengthSquared() < 1e-6f)
            z = fallbackForward ?? Vector3.UnitZ;
        z = SafeNormalizeOr(z, Vector3.UnitZ);
        var x = SafeNormalizeOr(Vector3.Cross(y, z), Vector3.UnitX);
        z = SafeNormalizeOr(Vector3.Cross(x, y), Vector3.UnitZ);
        return QuaternionFromOrthonormalBasis(x, y, z);
    }

    private static Quaternion BasisFromLeftAndForward(Vector3 leftHint, Vector3 forwardAxis)
    {
        var z = SafeNormalizeOr(forwardAxis, Vector3.UnitZ);
        var y = Vector3.Cross(z, leftHint);
        if (y.LengthSquared() < 1e-6f)
            y = Vector3.UnitY;
        y = SafeNormalizeOr(y, Vector3.UnitY);
        var x = SafeNormalizeOr(Vector3.Cross(y, z), Vector3.UnitX);
        y = SafeNormalizeOr(Vector3.Cross(z, x), Vector3.UnitY);
        return QuaternionFromOrthonormalBasis(x, y, z);
    }

    private static Quaternion BasisFromXAndUp(Vector3 xAxis, Vector3 upHint, Vector3 fallbackForward)
    {
        var x = SafeNormalizeOr(xAxis, Vector3.UnitX);
        var z = Vector3.Cross(x, upHint);
        if (z.LengthSquared() < 1e-6f)
            z = Vector3.Cross(x, fallbackForward);
        if (z.LengthSquared() < 1e-6f)
            z = MathF.Abs(x.Z) < 0.9f ? Vector3.Cross(x, Vector3.UnitZ) : Vector3.Cross(x, Vector3.UnitY);
        z = SafeNormalizeOr(z, Vector3.UnitZ);
        var y = SafeNormalizeOr(Vector3.Cross(z, x), Vector3.UnitY);
        return QuaternionFromOrthonormalBasis(x, y, z);
    }

    /// <summary>
    /// Converts right-handed orthonormal basis columns (<paramref name="x"/>, <paramref name="y"/>, <paramref name="z"/>)
    /// into a unit quaternion <c>q</c> such that <c>Vector3.Transform(UnitX, q) == x</c>,
    /// <c>Vector3.Transform(UnitY, q) == y</c>, and <c>Vector3.Transform(UnitZ, q) == z</c>.
    /// </summary>
    private static Quaternion QuaternionFromOrthonormalBasis(Vector3 x, Vector3 y, Vector3 z)
    {
        // System.Numerics.Matrix4x4 uses row-vector convention:
        // Row 1 = transformed UnitX, Row 2 = transformed UnitY, Row 3 = transformed UnitZ.
        var m = new Matrix4x4(
            x.X, x.Y, x.Z, 0f,
            y.X, y.Y, y.Z, 0f,
            z.X, z.Y, z.Z, 0f,
            0f, 0f, 0f, 1f);
        return BvhMotionParser.SafeNormalize(Quaternion.CreateFromRotationMatrix(m));
    }

    private static Vector3 SafeNormalizeOr(Vector3 v, Vector3 fallback)
    {
        var lenSq = v.LengthSquared();
        if (!float.IsFinite(lenSq) || lenSq < 1e-8f)
            return fallback;
        return v / MathF.Sqrt(lenSq);
    }

    private static (BvhJoint Root, List<BvhJoint> Joints, int TotalChannels) BuildCanonicalHumanoidHierarchy(float standingHipHeight)
    {
        var joints = new List<BvhJoint>(17);
        var nextChannel = 0;

        BvhJoint AddJoint(
            string name,
            BvhJoint? parent,
            Vector3 offset,
            bool isRoot = false,
            Vector3? endSite = null)
        {
            IReadOnlyList<BvhChannelKind> channels = isRoot
                ? [
                    BvhChannelKind.Xposition, BvhChannelKind.Yposition, BvhChannelKind.Zposition,
                    BvhChannelKind.Zrotation, BvhChannelKind.Xrotation, BvhChannelKind.Yrotation
                  ]
                : [
                    BvhChannelKind.Zrotation, BvhChannelKind.Xrotation, BvhChannelKind.Yrotation
                  ];

            var joint = new BvhJoint
            {
                Name = name,
                Index = joints.Count,
                ParentIndex = parent?.Index ?? -1,
                RawOffset = offset,
                EndSiteRawOffset = endSite,
                Channels = channels,
                ChannelStartIndex = nextChannel,
                HasPositionChannels = isRoot,
                HasRotationChannels = true
            };
            nextChannel += channels.Count;
            joints.Add(joint);
            parent?.Children.Add(joint);
            return joint;
        }

        // Standard T-pose proportions (~1.70 m humanoid, standing hips at standingHipHeight via channel Y).
        var legScale = standingHipHeight / 0.95f;
        var hips = AddJoint("Hips", null, Vector3.Zero, isRoot: true);
        var spine = AddJoint("Spine", hips, new Vector3(0f, 0.12f, 0f));
        var chest = AddJoint("Chest", spine, new Vector3(0f, 0.20f, 0f));
        var neck = AddJoint("Neck", chest, new Vector3(0f, 0.18f, 0f));
        AddJoint("Head", neck, new Vector3(0f, 0.10f, 0f), endSite: new Vector3(0f, 0.16f, 0f));

        var lUpperArm = AddJoint("LeftUpperArm", chest, new Vector3(0.18f, 0.14f, 0f));
        var lLowerArm = AddJoint("LeftLowerArm", lUpperArm, new Vector3(0.28f, 0f, 0f));
        AddJoint("LeftHand", lLowerArm, new Vector3(0.25f, 0f, 0f), endSite: new Vector3(0.10f, 0f, 0f));

        var rUpperArm = AddJoint("RightUpperArm", chest, new Vector3(-0.18f, 0.14f, 0f));
        var rLowerArm = AddJoint("RightLowerArm", rUpperArm, new Vector3(-0.28f, 0f, 0f));
        AddJoint("RightHand", rLowerArm, new Vector3(-0.25f, 0f, 0f), endSite: new Vector3(-0.10f, 0f, 0f));

        var lUpperLeg = AddJoint("LeftUpperLeg", hips, new Vector3(0.10f, -0.05f * legScale, 0f));
        var lLowerLeg = AddJoint("LeftLowerLeg", lUpperLeg, new Vector3(0f, -0.42f * legScale, 0f));
        AddJoint("LeftFoot", lLowerLeg, new Vector3(0f, -0.42f * legScale, 0f), endSite: new Vector3(0f, -0.06f * legScale, 0.14f));

        var rUpperLeg = AddJoint("RightUpperLeg", hips, new Vector3(-0.10f, -0.05f * legScale, 0f));
        var rLowerLeg = AddJoint("RightLowerLeg", rUpperLeg, new Vector3(0f, -0.42f * legScale, 0f));
        AddJoint("RightFoot", rLowerLeg, new Vector3(0f, -0.42f * legScale, 0f), endSite: new Vector3(0f, -0.06f * legScale, 0.14f));

        return (hips, joints, nextChannel);
    }
}
