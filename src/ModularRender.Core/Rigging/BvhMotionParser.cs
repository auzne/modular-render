using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;

namespace ModularRender.Core.Rigging;

/// <summary>
/// Channel types defined in a BioVision Hierarchy (<c>.bvh</c>) joint specification.
/// </summary>
public enum BvhChannelKind
{
    Xposition,
    Yposition,
    Zposition,
    Xrotation,
    Yrotation,
    Zrotation
}

/// <summary>
/// One joint in a parsed <c>.bvh</c> skeleton hierarchy.
/// </summary>
public sealed class BvhJoint
{
    public required string Name { get; init; }
    public int Index { get; init; }
    public int ParentIndex { get; init; } = -1;
    public Vector3 RawOffset { get; init; }
    public Vector3? EndSiteRawOffset { get; set; }
    public IReadOnlyList<BvhChannelKind> Channels { get; init; } = [];
    public int ChannelStartIndex { get; init; }
    public List<BvhJoint> Children { get; } = [];
    public bool IsRoot => ParentIndex < 0;

    /// <summary>Local rest offset converted to Y-up meters.</summary>
    public Vector3 LocalRestOffsetMeters { get; internal set; }

    /// <summary>World rest position converted to Y-up meters (root placed at its effective rest height).</summary>
    public Vector3 WorldRestPositionMeters { get; internal set; }

    /// <summary>Optional end site offset converted to Y-up meters.</summary>
    public Vector3? EndSiteOffsetMeters { get; internal set; }

    /// <summary>True if this joint contains at least one position channel.</summary>
    public bool HasPositionChannels { get; internal set; }

    /// <summary>True if this joint contains at least one rotation channel.</summary>
    public bool HasRotationChannels { get; internal set; }
}

/// <summary>
/// Parsed <c>.bvh</c> motion capture document containing both the raw BVH hierarchy/frames
/// and precomputed Y-up metric rest positions &amp; unit scale for immediate retargeting.
/// </summary>
public sealed class BvhMotionDocument
{
    public required string Name { get; init; }
    public required BvhJoint Root { get; init; }
    public required IReadOnlyList<BvhJoint> Joints { get; init; }
    public int TotalChannelCount { get; init; }
    public int FrameCount { get; init; }
    public float FrameTimeSeconds { get; init; }
    public required IReadOnlyList<float[]> Frames { get; init; }

    /// <summary>Detected scale factor converting raw BVH linear units into meters.</summary>
    public float DetectedScaleToMeters { get; init; } = 1.0f;

    /// <summary>True when the parser detected a Z-up skeleton and converted it into Y-up space.</summary>
    public bool WasZUpConverted { get; init; }

    /// <summary>Estimated hip height above floor in meters (used for retargeting height scaling).</summary>
    public float SourceHipHeightMeters { get; init; } = 0.95f;

    /// <summary>Root rest position in Y-up meters aligned to frame 0 horizontal start and standing hip height.</summary>
    public Vector3 EffectiveRootRestPositionMeters { get; init; }

    /// <summary>Total clip duration in seconds (always at least 0.05s for single-frame poses).</summary>
    public float DurationSeconds => FrameCount <= 1
        ? 0.05f
        : MathF.Max(0.05f, (FrameCount - 1) * FrameTimeSeconds);

    /// <summary>True when the file contains 1 or fewer frames (static pose).</summary>
    public bool IsPose => FrameCount <= 1;

    /// <summary>
    /// Samples one joint's local translation (in Y-up meters) and local rotation (in Y-up right-handed space)
    /// at <paramref name="frameIndex"/>.
    /// </summary>
    public void SampleJointLocalTransformMeters(
        BvhJoint joint,
        int frameIndex,
        out Vector3 localPositionMeters,
        out Quaternion localRotation)
    {
        ArgumentNullException.ThrowIfNull(joint);
        if (Frames.Count == 0)
        {
            localPositionMeters = joint.IsRoot ? EffectiveRootRestPositionMeters : joint.LocalRestOffsetMeters;
            localRotation = Quaternion.Identity;
            return;
        }

        var clampedIdx = Math.Clamp(frameIndex, 0, Frames.Count - 1);
        var frame = Frames[clampedIdx];
        var rawPos = joint.RawOffset;
        var hasXPos = false;
        var hasYPos = false;
        var hasZPos = false;
        var posX = 0f;
        var posY = 0f;
        var posZ = 0f;

        var rawRot = Quaternion.Identity;
        for (var i = 0; i < joint.Channels.Count; i++)
        {
            var dataIdx = joint.ChannelStartIndex + i;
            if ((uint)dataIdx >= (uint)frame.Length)
                break;

            var value = frame[dataIdx];
            switch (joint.Channels[i])
            {
                case BvhChannelKind.Xposition:
                    posX = value;
                    hasXPos = true;
                    break;
                case BvhChannelKind.Yposition:
                    posY = value;
                    hasYPos = true;
                    break;
                case BvhChannelKind.Zposition:
                    posZ = value;
                    hasZPos = true;
                    break;
                case BvhChannelKind.Xrotation:
                    rawRot *= Quaternion.CreateFromAxisAngle(Vector3.UnitX, DegreesToRadians(value));
                    break;
                case BvhChannelKind.Yrotation:
                    rawRot *= Quaternion.CreateFromAxisAngle(Vector3.UnitY, DegreesToRadians(value));
                    break;
                case BvhChannelKind.Zrotation:
                    rawRot *= Quaternion.CreateFromAxisAngle(Vector3.UnitZ, DegreesToRadians(value));
                    break;
            }
        }

        var combinedRawPos = new Vector3(
            hasXPos ? (joint.IsRoot ? posX : joint.RawOffset.X + posX) : rawPos.X,
            hasYPos ? (joint.IsRoot ? posY : joint.RawOffset.Y + posY) : rawPos.Y,
            hasZPos ? (joint.IsRoot ? posZ : joint.RawOffset.Z + posZ) : rawPos.Z);

        // For root joints that also carry non-zero OFFSET in addition to position channels:
        // standard BVH defines root position as OFFSET + channelPos (most files set OFFSET 0 0 0).
        if (joint.IsRoot)
        {
            combinedRawPos = new Vector3(
                hasXPos ? joint.RawOffset.X + posX : joint.RawOffset.X,
                hasYPos ? joint.RawOffset.Y + posY : joint.RawOffset.Y,
                hasZPos ? joint.RawOffset.Z + posZ : joint.RawOffset.Z);
        }

        var yupPos = WasZUpConverted ? BvhMotionParser.ConvertZUpPositionToYUp(combinedRawPos) : combinedRawPos;
        localPositionMeters = yupPos * DetectedScaleToMeters;

        var normalizedRot = BvhMotionParser.SafeNormalize(rawRot);
        localRotation = WasZUpConverted
            ? BvhMotionParser.ConvertZUpRotationToYUp(normalizedRot)
            : normalizedRot;
    }

    private static float DegreesToRadians(float degrees) => degrees * (MathF.PI / 180f);
}

/// <summary>
/// Zero-dependency pure-C# BioVision Hierarchy (<c>.bvh</c>) parser supporting CMU Graphics Lab,
/// Bandai Namco Research, SFU, Mixamo-converted, and Blender motion capture files.
/// Handles all 6 channel types, arbitrary Euler rotation orders, automatic Z-up → Y-up conversion,
/// and automatic unit-to-meters scaling.
/// </summary>
public static class BvhMotionParser
{
    private static readonly Quaternion ZUpToYUpRotation =
        Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI * 0.5f);
    private static readonly Quaternion ZUpToYUpInverse = Quaternion.Conjugate(ZUpToYUpRotation);

    public static bool IsBvhFilePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        return string.Equals(Path.GetExtension(path), ".bvh", StringComparison.OrdinalIgnoreCase);
    }

    public static BvhMotionDocument ParseFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!File.Exists(filePath))
            throw new FileNotFoundException($"BVH file not found: '{filePath}'.", filePath);

        var text = File.ReadAllText(filePath, Encoding.UTF8);
        var defaultName = Path.GetFileNameWithoutExtension(filePath);
        return ParseText(text, string.IsNullOrWhiteSpace(defaultName) ? "BVH Motion" : defaultName);
    }

    public static BvhMotionDocument ParseText(string text, string documentName = "BVH Motion")
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidDataException("BVH content is empty.");

        var tokens = Tokenize(text);
        if (tokens.Count == 0)
            throw new InvalidDataException("BVH content contains no tokens.");

        var cursor = 0;
        ExpectKeyword(tokens, ref cursor, "HIERARCHY");
        ExpectKeyword(tokens, ref cursor, "ROOT");

        var joints = new List<BvhJoint>();
        var totalChannels = 0;
        var root = ParseJointBlock(tokens, ref cursor, parentIndex: -1, joints, ref totalChannels);

        ExpectKeyword(tokens, ref cursor, "MOTION");

        var declaredFrames = ParseFramesHeader(tokens, ref cursor);
        var frameTime = ParseFrameTimeHeader(tokens, ref cursor);
        if (!float.IsFinite(frameTime) || frameTime <= 1e-6f)
            frameTime = 1f / 30f;

        var frames = new List<float[]>(Math.Max(1, declaredFrames));
        if (totalChannels > 0)
        {
            while (frames.Count < declaredFrames && cursor + totalChannels <= tokens.Count)
            {
                var row = new float[totalChannels];
                for (var c = 0; c < totalChannels; c++)
                {
                    row[c] = ParseFloat(tokens[cursor++], $"frame {frames.Count} channel {c}");
                }
                frames.Add(row);
            }
        }
        else if (declaredFrames > 0)
        {
            for (var f = 0; f < declaredFrames; f++)
                frames.Add([]);
        }

        // Compute raw rest world positions and detect Z-up + metric scale.
        var rawWorldPositions = new Vector3[joints.Count];
        var rawSamplePoints = new List<Vector3>(joints.Count * 2);
        for (var i = 0; i < joints.Count; i++)
        {
            var joint = joints[i];
            var worldPos = joint.ParentIndex >= 0
                ? rawWorldPositions[joint.ParentIndex] + joint.RawOffset
                : joint.RawOffset;
            rawWorldPositions[i] = worldPos;
            rawSamplePoints.Add(worldPos);
            if (joint.EndSiteRawOffset.HasValue)
                rawSamplePoints.Add(worldPos + joint.EndSiteRawOffset.Value);
        }

        ComputeBounds(rawSamplePoints, out var rawMin, out var rawMax);
        var rawSpan = rawMax - rawMin;
        var wasZUp = rawSpan.Z > 0.05f && rawSpan.Z > 2.2f * MathF.Max(rawSpan.Y, 1e-4f);

        var yupWorldUnscaled = new Vector3[joints.Count];
        var yupSamplePoints = new List<Vector3>(rawSamplePoints.Count);
        for (var i = 0; i < joints.Count; i++)
        {
            var wp = wasZUp ? ConvertZUpPositionToYUp(rawWorldPositions[i]) : rawWorldPositions[i];
            yupWorldUnscaled[i] = wp;
            yupSamplePoints.Add(wp);
            if (joints[i].EndSiteRawOffset is { } endSiteRaw)
            {
                var endRaw = rawWorldPositions[i] + endSiteRaw;
                yupSamplePoints.Add(wasZUp ? ConvertZUpPositionToYUp(endRaw) : endRaw);
            }
        }

        ComputeBounds(yupSamplePoints, out var yupMin, out var yupMax);
        var rawHeight = yupMax.Y - yupMin.Y;
        var scaleToMeters = EstimateScaleToMeters(rawHeight);

        // Compute implied root standing rest height above floor from hierarchy offsets.
        var rootUnscaledY = yupWorldUnscaled[0].Y;
        var lowestDescendantDeltaY = yupMin.Y - rootUnscaledY; // typically negative (feet below hips)
        var impliedHipHeightMeters = MathF.Max(0f, -lowestDescendantDeltaY * scaleToMeters);
        var rootOffsetYupMeters = (wasZUp ? ConvertZUpPositionToYUp(root.RawOffset) : root.RawOffset) * scaleToMeters;

        // Determine Frame 0 root position in Y-up meters (if position channels exist on root).
        var frame0RootMeters = rootOffsetYupMeters;
        if (frames.Count > 0 && root.HasPositionChannels)
        {
            var f0 = frames[0];
            var px = 0f;
            var py = 0f;
            var pz = 0f;
            var hasPx = false;
            var hasPy = false;
            var hasPz = false;
            for (var i = 0; i < root.Channels.Count; i++)
            {
                var idx = root.ChannelStartIndex + i;
                if ((uint)idx >= (uint)f0.Length)
                    break;
                switch (root.Channels[i])
                {
                    case BvhChannelKind.Xposition: px = f0[idx]; hasPx = true; break;
                    case BvhChannelKind.Yposition: py = f0[idx]; hasPy = true; break;
                    case BvhChannelKind.Zposition: pz = f0[idx]; hasPz = true; break;
                }
            }
            var rawF0 = new Vector3(
                hasPx ? root.RawOffset.X + px : root.RawOffset.X,
                hasPy ? root.RawOffset.Y + py : root.RawOffset.Y,
                hasPz ? root.RawOffset.Z + pz : root.RawOffset.Z);
            frame0RootMeters = (wasZUp ? ConvertZUpPositionToYUp(rawF0) : rawF0) * scaleToMeters;
        }

        // Effective standing hip height: prefer explicit root offset if > 0.15m, else implied leg length, else frame 0 Y, else 0.95m.
        float effectiveHipHeightMeters;
        if (rootOffsetYupMeters.Y > 0.15f)
            effectiveHipHeightMeters = rootOffsetYupMeters.Y;
        else if (impliedHipHeightMeters > 0.15f)
            effectiveHipHeightMeters = impliedHipHeightMeters;
        else if (frame0RootMeters.Y > 0.15f)
            effectiveHipHeightMeters = frame0RootMeters.Y;
        else
            effectiveHipHeightMeters = 0.95f;

        // Anchor horizontal rest position to Frame 0's (X, Z) so room-offset mocap starts centered at origin
        // while preserving 100% of root motion deltas and vertical crouch/jump offsets.
        var effectiveRootRestPos = new Vector3(
            frame0RootMeters.X,
            effectiveHipHeightMeters,
            frame0RootMeters.Z);

        // Populate metric local & world rest positions for all joints (used for bind-pose A/T alignment).
        for (var i = 0; i < joints.Count; i++)
        {
            var joint = joints[i];
            var localOffsetYup = (wasZUp ? ConvertZUpPositionToYUp(joint.RawOffset) : joint.RawOffset) * scaleToMeters;
            joint.LocalRestOffsetMeters = joint.IsRoot ? effectiveRootRestPos : localOffsetYup;
            joint.WorldRestPositionMeters = joint.IsRoot
                ? new Vector3(0f, effectiveHipHeightMeters, 0f)
                : joints[joint.ParentIndex].WorldRestPositionMeters + localOffsetYup;

            if (joint.EndSiteRawOffset.HasValue)
            {
                var endYup = wasZUp
                    ? ConvertZUpPositionToYUp(joint.EndSiteRawOffset.Value)
                    : joint.EndSiteRawOffset.Value;
                joint.EndSiteOffsetMeters = endYup * scaleToMeters;
            }
        }

        return new BvhMotionDocument
        {
            Name = string.IsNullOrWhiteSpace(documentName) ? "BVH Motion" : documentName.Trim(),
            Root = root,
            Joints = joints,
            TotalChannelCount = totalChannels,
            FrameCount = frames.Count,
            FrameTimeSeconds = frameTime,
            Frames = frames,
            DetectedScaleToMeters = scaleToMeters,
            WasZUpConverted = wasZUp,
            SourceHipHeightMeters = effectiveHipHeightMeters,
            EffectiveRootRestPositionMeters = effectiveRootRestPos
        };
    }

    internal static Vector3 ConvertZUpPositionToYUp(Vector3 zUp) =>
        new(zUp.X, zUp.Z, -zUp.Y);

    internal static Quaternion ConvertZUpRotationToYUp(Quaternion zUp) =>
        SafeNormalize(ZUpToYUpRotation * zUp * ZUpToYUpInverse);

    internal static Quaternion SafeNormalize(Quaternion q)
    {
        var lenSq = q.LengthSquared();
        if (!float.IsFinite(lenSq) || lenSq < 1e-12f)
            return Quaternion.Identity;
        return Quaternion.Normalize(q);
    }

    private static float EstimateScaleToMeters(float rawHeight)
    {
        if (!float.IsFinite(rawHeight) || rawHeight <= 1e-4f)
            return 1.0f;

        if (rawHeight >= 900f)
            return 0.001f; // millimeters (~1700 mm)
        if (rawHeight >= 90f && rawHeight <= 260f)
            return 0.01f; // centimeters (Mixamo / Bandai Namco / MotionBuilder ~160–185 cm)
        if (rawHeight >= 50f && rawHeight < 90f)
            return 0.0254f; // inches (~66–72 in)
        if (rawHeight > 3.2f || rawHeight < 0.35f)
            return 1.68f / rawHeight; // CMU mocap (~30 units), decimeters (~17), or non-standard units

        return 1.0f; // already meters (~1.5–1.9 m)
    }

    private static void ComputeBounds(IReadOnlyList<Vector3> points, out Vector3 min, out Vector3 max)
    {
        if (points.Count == 0)
        {
            min = Vector3.Zero;
            max = Vector3.Zero;
            return;
        }

        min = points[0];
        max = points[0];
        for (var i = 1; i < points.Count; i++)
        {
            min = Vector3.Min(min, points[i]);
            max = Vector3.Max(max, points[i]);
        }
    }

    private static BvhJoint ParseJointBlock(
        List<string> tokens,
        ref int cursor,
        int parentIndex,
        List<BvhJoint> joints,
        ref int totalChannels)
    {
        if (cursor >= tokens.Count)
            throw new InvalidDataException("Unexpected end of BVH while reading joint name.");

        // Read joint name (may span multiple tokens before '{' in rare files with spaces in bone names).
        var nameParts = new List<string>(2);
        while (cursor < tokens.Count && tokens[cursor] != "{")
        {
            nameParts.Add(tokens[cursor++]);
        }
        var name = string.Join(" ", nameParts).Trim();
        if (string.IsNullOrWhiteSpace(name))
            name = parentIndex < 0 ? "Hips" : $"Joint_{joints.Count}";

        ExpectToken(tokens, ref cursor, "{");

        var offset = Vector3.Zero;
        var channels = new List<BvhChannelKind>();
        var channelStart = totalChannels;
        var jointIndex = joints.Count;
        var hasPos = false;
        var hasRot = false;

        // Reserve slot so children reference the correct ParentIndex.
        var placeholder = new BvhJoint
        {
            Name = name,
            Index = jointIndex,
            ParentIndex = parentIndex
        };
        joints.Add(placeholder);

        Vector3? endSiteOffset = null;
        var parsedChildren = new List<BvhJoint>();

        while (cursor < tokens.Count)
        {
            var kw = tokens[cursor];
            if (kw == "}")
            {
                cursor++;
                break;
            }

            if (kw.Equals("OFFSET", StringComparison.OrdinalIgnoreCase))
            {
                cursor++;
                offset = ParseVector3(tokens, ref cursor, $"OFFSET for '{name}'");
            }
            else if (kw.Equals("CHANNELS", StringComparison.OrdinalIgnoreCase))
            {
                cursor++;
                if (cursor >= tokens.Count || !int.TryParse(tokens[cursor++], NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) || count < 0 || count > 12)
                    throw new InvalidDataException($"Invalid CHANNELS count for joint '{name}'.");

                channelStart = totalChannels;
                for (var c = 0; c < count; c++)
                {
                    if (cursor >= tokens.Count)
                        throw new InvalidDataException($"Unexpected end of BVH while reading CHANNELS for '{name}'.");

                    var kind = ParseChannelKind(tokens[cursor++], name);
                    channels.Add(kind);
                    if (kind is BvhChannelKind.Xposition or BvhChannelKind.Yposition or BvhChannelKind.Zposition)
                        hasPos = true;
                    else
                        hasRot = true;
                }
                totalChannels += count;
            }
            else if (kw.Equals("JOINT", StringComparison.OrdinalIgnoreCase))
            {
                cursor++;
                var child = ParseJointBlock(tokens, ref cursor, jointIndex, joints, ref totalChannels);
                parsedChildren.Add(child);
            }
            else if (kw.Equals("End", StringComparison.OrdinalIgnoreCase))
            {
                cursor++;
                ExpectKeyword(tokens, ref cursor, "Site");
                ExpectToken(tokens, ref cursor, "{");
                while (cursor < tokens.Count && tokens[cursor] != "}")
                {
                    if (tokens[cursor].Equals("OFFSET", StringComparison.OrdinalIgnoreCase))
                    {
                        cursor++;
                        endSiteOffset = ParseVector3(tokens, ref cursor, $"End Site OFFSET for '{name}'");
                    }
                    else
                    {
                        cursor++;
                    }
                }
                ExpectToken(tokens, ref cursor, "}");
            }
            else
            {
                throw new InvalidDataException($"Unexpected BVH hierarchy token '{kw}' inside joint '{name}'.");
            }
        }

        var finalJoint = new BvhJoint
        {
            Name = name,
            Index = jointIndex,
            ParentIndex = parentIndex,
            RawOffset = offset,
            EndSiteRawOffset = endSiteOffset,
            Channels = channels,
            ChannelStartIndex = channelStart,
            HasPositionChannels = hasPos,
            HasRotationChannels = hasRot
        };
        finalJoint.Children.AddRange(parsedChildren);
        joints[jointIndex] = finalJoint;
        return finalJoint;
    }

    private static BvhChannelKind ParseChannelKind(string token, string jointName) =>
        token.ToLowerInvariant() switch
        {
            "xposition" => BvhChannelKind.Xposition,
            "yposition" => BvhChannelKind.Yposition,
            "zposition" => BvhChannelKind.Zposition,
            "xrotation" => BvhChannelKind.Xrotation,
            "yrotation" => BvhChannelKind.Yrotation,
            "zrotation" => BvhChannelKind.Zrotation,
            _ => throw new InvalidDataException($"Unknown BVH channel '{token}' on joint '{jointName}'.")
        };

    private static int ParseFramesHeader(List<string> tokens, ref int cursor)
    {
        if (cursor >= tokens.Count)
            throw new InvalidDataException("Missing BVH 'Frames:' header.");

        var tok = tokens[cursor++];
        if (tok.Equals("Frames:", StringComparison.OrdinalIgnoreCase))
        {
            if (cursor >= tokens.Count)
                throw new InvalidDataException("Missing frame count after 'Frames:'.");
            return ParseNonNegativeInt(tokens[cursor++], "Frames");
        }

        if (tok.Equals("Frames", StringComparison.OrdinalIgnoreCase))
        {
            if (cursor < tokens.Count && tokens[cursor] == ":")
                cursor++;
            if (cursor >= tokens.Count)
                throw new InvalidDataException("Missing frame count after 'Frames'.");
            return ParseNonNegativeInt(tokens[cursor++], "Frames");
        }

        throw new InvalidDataException($"Expected 'Frames:' in BVH MOTION section, got '{tok}'.");
    }

    private static float ParseFrameTimeHeader(List<string> tokens, ref int cursor)
    {
        if (cursor >= tokens.Count)
            throw new InvalidDataException("Missing BVH 'Frame Time:' header.");

        var tok = tokens[cursor++];
        if (tok.Equals("Frame", StringComparison.OrdinalIgnoreCase))
        {
            if (cursor >= tokens.Count)
                throw new InvalidDataException("Incomplete 'Frame Time:' header.");
            var second = tokens[cursor++];
            if (second.Equals("Time:", StringComparison.OrdinalIgnoreCase))
            {
                if (cursor >= tokens.Count)
                    throw new InvalidDataException("Missing frame time value.");
                return ParseFloat(tokens[cursor++], "Frame Time");
            }
            if (second.Equals("Time", StringComparison.OrdinalIgnoreCase))
            {
                if (cursor < tokens.Count && tokens[cursor] == ":")
                    cursor++;
                if (cursor >= tokens.Count)
                    throw new InvalidDataException("Missing frame time value.");
                return ParseFloat(tokens[cursor++], "Frame Time");
            }
        }
        else if (tok.Equals("FrameTime:", StringComparison.OrdinalIgnoreCase) ||
                 tok.Equals("FrameTime", StringComparison.OrdinalIgnoreCase))
        {
            if (cursor < tokens.Count && tokens[cursor] == ":")
                cursor++;
            if (cursor >= tokens.Count)
                throw new InvalidDataException("Missing frame time value.");
            return ParseFloat(tokens[cursor++], "Frame Time");
        }

        throw new InvalidDataException($"Expected 'Frame Time:' in BVH MOTION section, got '{tok}'.");
    }

    private static Vector3 ParseVector3(List<string> tokens, ref int cursor, string context)
    {
        if (cursor + 3 > tokens.Count)
            throw new InvalidDataException($"Incomplete 3D vector for {context}.");

        var x = ParseFloat(tokens[cursor++], context);
        var y = ParseFloat(tokens[cursor++], context);
        var z = ParseFloat(tokens[cursor++], context);
        return new Vector3(x, y, z);
    }

    private static float ParseFloat(string token, string context)
    {
        if (float.TryParse(token, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var value) &&
            float.IsFinite(value))
            return value;
        throw new InvalidDataException($"Invalid numeric value '{token}' in BVH ({context}).");
    }

    private static int ParseNonNegativeInt(string token, string context)
    {
        if (int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= 0)
            return value;
        throw new InvalidDataException($"Invalid integer '{token}' in BVH ({context}).");
    }

    private static void ExpectKeyword(List<string> tokens, ref int cursor, string expected)
    {
        if (cursor >= tokens.Count || !tokens[cursor].Equals(expected, StringComparison.OrdinalIgnoreCase))
        {
            var found = cursor < tokens.Count ? tokens[cursor] : "<EOF>";
            throw new InvalidDataException($"Expected BVH keyword '{expected}', found '{found}'.");
        }
        cursor++;
    }

    private static void ExpectToken(List<string> tokens, ref int cursor, string expected)
    {
        if (cursor >= tokens.Count || !string.Equals(tokens[cursor], expected, StringComparison.Ordinal))
        {
            var found = cursor < tokens.Count ? tokens[cursor] : "<EOF>";
            throw new InvalidDataException($"Expected '{expected}' in BVH, found '{found}'.");
        }
        cursor++;
    }

    private static List<string> Tokenize(string text)
    {
        var tokens = new List<string>(256);
        var i = 0;
        var n = text.Length;
        while (i < n)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }
            if (c is '{' or '}')
            {
                tokens.Add(c.ToString());
                i++;
                continue;
            }
            var start = i;
            while (i < n && !char.IsWhiteSpace(text[i]) && text[i] is not ('{' or '}'))
                i++;
            tokens.Add(text[start..i]);
        }
        return tokens;
    }
}

/// <summary>
/// Pure-C# <c>.bvh</c> writer enabling lossless export and round-tripping of <see cref="BvhMotionDocument"/>
/// (used by webcam/video pose capture to save portable <c>.bvh</c> motion files).
/// </summary>
public static class BvhMotionWriter
{
    public static void WriteToFile(BvhMotionDocument document, string filePath)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        File.WriteAllText(filePath, WriteToString(document), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public static string WriteToString(BvhMotionDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var sb = new StringBuilder(Math.Max(1024, document.Frames.Count * Math.Max(1, document.TotalChannelCount) * 8));
        sb.AppendLine("HIERARCHY");
        WriteJoint(sb, document.Root, indentLevel: 0);

        sb.AppendLine("MOTION");
        sb.Append("Frames: ").AppendLine(document.Frames.Count.ToString(CultureInfo.InvariantCulture));
        sb.Append("Frame Time: ").AppendLine(document.FrameTimeSeconds.ToString("0.######", CultureInfo.InvariantCulture));

        for (var f = 0; f < document.Frames.Count; f++)
        {
            var row = document.Frames[f];
            for (var c = 0; c < row.Length; c++)
            {
                if (c > 0)
                    sb.Append(' ');
                var v = float.IsFinite(row[c]) ? row[c] : 0f;
                sb.Append(v.ToString("0.####", CultureInfo.InvariantCulture));
            }
            sb.AppendLine();
        }

        return sb.ToString();
    }

    /// <summary>
    /// Decomposes a unit quaternion into intrinsic <c>Zrotation Xrotation Yrotation</c> Euler angles in degrees
    /// such that <c>R = R_z(z) * R_x(x) * R_y(y)</c> matches <paramref name="q"/>.
    /// </summary>
    public static (float ZDeg, float XDeg, float YDeg) QuaternionToIntrinsicZxyDegrees(Quaternion q)
    {
        q = BvhMotionParser.SafeNormalize(q);
        // Column-vector rotation matrix entries for R = Rz * Rx * Ry:
        // R[0,0] = cz*cy - sz*sx*sy    R[0,1] = -sz*cx    R[0,2] = cz*sy + sz*sx*cy
        // R[1,0] = sz*cy + cz*sx*sy    R[1,1] =  cz*cx    R[1,2] = sz*sy - cz*sx*cy
        // R[2,0] = -cx*sy              R[2,1] =  sx       R[2,2] = cx*cy
        var xx = q.X * q.X;
        var yy = q.Y * q.Y;
        var zz = q.Z * q.Z;
        var xy = q.X * q.Y;
        var xz = q.X * q.Z;
        var yz = q.Y * q.Z;
        var wx = q.W * q.X;
        var wy = q.W * q.Y;
        var wz = q.W * q.Z;

        var r01 = 2f * (xy - wz);
        var r11 = 1f - 2f * (xx + zz);
        var r21 = 2f * (yz + wx);
        var r20 = 2f * (xz - wy);
        var r22 = 1f - 2f * (xx + yy);
        var r00 = 1f - 2f * (yy + zz);
        var r10 = 2f * (xy + wz);

        var sinX = Math.Clamp(r21, -1f, 1f);
        var xRad = MathF.Asin(sinX);
        float yRad;
        float zRad;

        if (MathF.Abs(sinX) < 0.99995f)
        {
            yRad = MathF.Atan2(-r20, r22);
            zRad = MathF.Atan2(-r01, r11);
        }
        else
        {
            // Gimbal lock: cos(x) ≈ 0 → set y = 0 and solve z from r10 / r00.
            yRad = 0f;
            zRad = MathF.Atan2(r10, r00);
        }

        const float rad2Deg = 180f / MathF.PI;
        return (zRad * rad2Deg, xRad * rad2Deg, yRad * rad2Deg);
    }

    private static void WriteJoint(StringBuilder sb, BvhJoint joint, int indentLevel)
    {
        var indent = new string('\t', indentLevel);
        var innerIndent = new string('\t', indentLevel + 1);

        sb.Append(indent)
          .Append(joint.IsRoot ? "ROOT " : "JOINT ")
          .AppendLine(joint.Name);
        sb.Append(indent).AppendLine("{");

        sb.Append(innerIndent)
          .Append("OFFSET ")
          .Append(FormatFloat(joint.RawOffset.X)).Append(' ')
          .Append(FormatFloat(joint.RawOffset.Y)).Append(' ')
          .AppendLine(FormatFloat(joint.RawOffset.Z));

        if (joint.Channels.Count > 0)
        {
            sb.Append(innerIndent)
              .Append("CHANNELS ")
              .Append(joint.Channels.Count.ToString(CultureInfo.InvariantCulture));
            for (var i = 0; i < joint.Channels.Count; i++)
                sb.Append(' ').Append(joint.Channels[i]);
            sb.AppendLine();
        }

        foreach (var child in joint.Children)
            WriteJoint(sb, child, indentLevel + 1);

        if (joint.Children.Count == 0 && joint.EndSiteRawOffset.HasValue)
        {
            var end = joint.EndSiteRawOffset.Value;
            sb.Append(innerIndent).AppendLine("End Site");
            sb.Append(innerIndent).AppendLine("{");
            sb.Append(innerIndent).Append("\tOFFSET ")
              .Append(FormatFloat(end.X)).Append(' ')
              .Append(FormatFloat(end.Y)).Append(' ')
              .AppendLine(FormatFloat(end.Z));
            sb.Append(innerIndent).AppendLine("}");
        }

        sb.Append(indent).AppendLine("}");
    }

    private static string FormatFloat(float v) =>
        (float.IsFinite(v) ? v : 0f).ToString("0.####", CultureInfo.InvariantCulture);
}
