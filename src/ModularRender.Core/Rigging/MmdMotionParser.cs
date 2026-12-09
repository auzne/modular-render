using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

namespace ModularRender.Core.Rigging;

/// <summary>
/// Detected MikuMikuDance pose/motion file format.
/// </summary>
public enum MmdMotionFormat
{
    Vpd,
    Vmd
}

/// <summary>
/// Cubic Bezier interpolation control points stored in a VMD bone keyframe
/// (channel values in <c>[0, 127]</c>, mapped to <c>[0, 1]</c>).
/// </summary>
public readonly record struct MmdBezierCurve(byte X1, byte Y1, byte X2, byte Y2)
{
    public static readonly MmdBezierCurve Linear = new(20, 20, 107, 107);

    public bool IsLinear => X1 == Y1 && X2 == Y2;

    /// <summary>
    /// Evaluates the MMD cubic Bezier easing curve <c>B(t)</c> for normalized input <paramref name="x"/> in <c>[0, 1]</c>.
    /// </summary>
    public float Evaluate(float x)
    {
        var clamped = Math.Clamp(x, 0f, 1f);
        if (clamped <= 0f || clamped >= 1f || IsLinear)
            return clamped;

        var x1 = X1 / 127f;
        var y1 = Y1 / 127f;
        var x2 = X2 / 127f;
        var y2 = Y2 / 127f;

        // Solve Bx(u) = clamped using bisection (always monotonic & deterministic for x1,x2 in [0,1]).
        var lo = 0f;
        var hi = 1f;
        var u = clamped;
        for (var i = 0; i < 16; i++)
        {
            u = 0.5f * (lo + hi);
            var bx = EvalCubic(u, x1, x2);
            if (bx < clamped)
                lo = u;
            else
                hi = u;
        }

        return Math.Clamp(EvalCubic(u, y1, y2), 0f, 1f);
    }

    private static float EvalCubic(float u, float p1, float p2)
    {
        var inv = 1f - u;
        return (3f * inv * inv * u * p1) + (3f * inv * u * u * p2) + (u * u * u);
    }
}

/// <summary>
/// Single bone keyframe parsed from a <c>.vpd</c> or <c>.vmd</c> file, stored in MMD native left-handed space.
/// </summary>
public readonly record struct MmdBoneKeyframe(
    uint FrameNumber,
    Vector3 Translation,
    Quaternion Rotation,
    MmdBezierCurve InterpX,
    MmdBezierCurve InterpY,
    MmdBezierCurve InterpZ,
    MmdBezierCurve InterpRot)
{
    public float TimeSeconds => FrameNumber / MmdMotionDocument.DefaultFps;
}

/// <summary>
/// Single facial/morph keyframe parsed from a <c>.vpd</c> or <c>.vmd</c> file.
/// </summary>
public readonly record struct MmdMorphKeyframe(
    uint FrameNumber,
    float Weight)
{
    public float TimeSeconds => FrameNumber / MmdMotionDocument.DefaultFps;
}

/// <summary>
/// Engine-agnostic MMD pose (<c>.vpd</c>) or keyframed motion (<c>.vmd</c>) document.
/// </summary>
public sealed record MmdMotionDocument
{
    public const float DefaultFps = 30.0f;
    public const float DefaultPoseHoldSeconds = 1.0f;

    public required MmdMotionFormat Format { get; init; }
    public required string Name { get; init; }
    public string? ModelName { get; init; }
    public string? SourcePath { get; init; }
    public uint MaxFrameNumber { get; init; }
    public float DurationSeconds { get; init; }

    /// <summary>
    /// Bone keyframes grouped by MMD bone name and sorted chronologically by frame number.
    /// </summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<MmdBoneKeyframe>> BoneTracks { get; init; }

    /// <summary>
    /// Morph/expression keyframes grouped by MMD morph name and sorted chronologically by frame number.
    /// </summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<MmdMorphKeyframe>> MorphTracks { get; init; }

    public bool IsPose => Format == MmdMotionFormat.Vpd || MaxFrameNumber == 0;
}

/// <summary>
/// Zero-dependency pure-C# parser for MikuMikuDance <c>.vpd</c> (Vocaloid Pose Data, text Shift-JIS/UTF-8)
/// and <c>.vmd</c> (Vocaloid Motion Data v1 &amp; v2, binary) files.
/// </summary>
public static class MmdMotionParser
{
    public static bool IsVpdFilePath(string? filePath) =>
        !string.IsNullOrWhiteSpace(filePath) &&
        string.Equals(Path.GetExtension(filePath), ".vpd", StringComparison.OrdinalIgnoreCase);

    public static bool IsVmdFilePath(string? filePath) =>
        !string.IsNullOrWhiteSpace(filePath) &&
        string.Equals(Path.GetExtension(filePath), ".vmd", StringComparison.OrdinalIgnoreCase);

    public static bool IsMmdMotionOrPosePath(string? filePath) =>
        IsVpdFilePath(filePath) || IsVmdFilePath(filePath);

    public static MmdMotionDocument ParseFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!File.Exists(filePath))
            throw new FileNotFoundException($"MMD pose/motion file not found: '{filePath}'.", filePath);

        var bytes = File.ReadAllBytes(filePath);
        var defaultName = Path.GetFileNameWithoutExtension(filePath);
        var doc = IsVpdFilePath(filePath)
            ? ParseVpdBytes(bytes, defaultName)
            : IsVmdFilePath(filePath)
                ? ParseVmdBytes(bytes, defaultName)
                : throw new NotSupportedException($"Unsupported MMD animation extension for '{filePath}'.");

        return doc with { SourcePath = Path.GetFullPath(filePath) };
    }

    public static MmdMotionDocument ParseVpdBytes(ReadOnlySpan<byte> bytes, string name = "MmdPose")
    {
        var text = ShiftJisDecoder.DecodeAutoUtf8OrShiftJis(bytes);
        return ParseVpdText(text, name);
    }

    /// <summary>
    /// Parses a <c>.vpd</c> (Vocaloid Pose Data) text document containing <c>BoneN{...}</c>
    /// and optional MMD 9.x <c>MorphN{...}</c> blocks.
    /// </summary>
    public static MmdMotionDocument ParseVpdText(string text, string name = "MmdPose")
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidDataException("VPD file is empty.");

        var cleaned = StripLineComments(text);
        if (!cleaned.Contains("Vocaloid Pose Data", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Invalid VPD header (expected 'Vocaloid Pose Data file').");

        string? modelName = null;
        var boneTracks = new Dictionary<string, IReadOnlyList<MmdBoneKeyframe>>(StringComparer.Ordinal);
        var morphTracks = new Dictionary<string, IReadOnlyList<MmdMorphKeyframe>>(StringComparer.Ordinal);

        // Extract model name if present (line ending with .osm;)
        using (var reader = new StringReader(cleaned))
        {
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                var trimmed = line.Trim();
                if (trimmed.EndsWith(".osm;", StringComparison.OrdinalIgnoreCase))
                {
                    modelName = trimmed[..^1].Trim();
                    break;
                }
            }
        }

        // Parse BoneN{...} and MorphN{...} blocks robustly across arbitrary line breaks/spacing.
        var pos = 0;
        var len = cleaned.Length;
        while (pos < len)
        {
            var openBrace = cleaned.IndexOf('{', pos);
            if (openBrace < 0)
                break;

            var closeBrace = cleaned.IndexOf('}', openBrace + 1);
            if (closeBrace < 0)
                break;

            // Identify token immediately preceding '{' (e.g., "Bone0", "Morph12")
            var tokenEnd = openBrace;
            while (tokenEnd > pos && char.IsWhiteSpace(cleaned[tokenEnd - 1]))
                tokenEnd--;
            var tokenStart = tokenEnd;
            while (tokenStart > pos && !char.IsWhiteSpace(cleaned[tokenStart - 1]) && cleaned[tokenStart - 1] != ';' && cleaned[tokenStart - 1] != '}')
                tokenStart--;

            var headerToken = cleaned[tokenStart..tokenEnd];
            var body = cleaned[(openBrace + 1)..closeBrace];
            pos = closeBrace + 1;

            if (headerToken.StartsWith("Bone", StringComparison.OrdinalIgnoreCase))
            {
                if (TryParseVpdBoneBlock(body, out var boneName, out var translation, out var rotation))
                {
                    var kf = new MmdBoneKeyframe(
                        FrameNumber: 0,
                        Translation: translation,
                        Rotation: rotation,
                        InterpX: MmdBezierCurve.Linear,
                        InterpY: MmdBezierCurve.Linear,
                        InterpZ: MmdBezierCurve.Linear,
                        InterpRot: MmdBezierCurve.Linear);
                    boneTracks[boneName] = [kf];
                }
            }
            else if (headerToken.StartsWith("Morph", StringComparison.OrdinalIgnoreCase))
            {
                if (TryParseVpdMorphBlock(body, out var morphName, out var weight))
                {
                    morphTracks[morphName] = [new MmdMorphKeyframe(0, weight)];
                }
            }
        }

        return new MmdMotionDocument
        {
            Format = MmdMotionFormat.Vpd,
            Name = string.IsNullOrWhiteSpace(name) ? "MmdPose" : name.Trim(),
            ModelName = modelName,
            MaxFrameNumber = 0,
            DurationSeconds = MmdMotionDocument.DefaultPoseHoldSeconds,
            BoneTracks = boneTracks,
            MorphTracks = morphTracks
        };
    }

    /// <summary>
    /// Parses a binary <c>.vmd</c> (Vocaloid Motion Data v1 or v2) file including bone keyframes
    /// (with per-channel Bezier interpolation curves) and facial morph keyframes.
    /// </summary>
    public static MmdMotionDocument ParseVmdBytes(ReadOnlySpan<byte> bytes, string name = "MmdMotion")
    {
        if (bytes.Length < 44)
            throw new InvalidDataException("VMD file is too small to contain a valid header.");

        var magic = Encoding.ASCII.GetString(bytes[..30]);
        int modelNameLength;
        if (magic.StartsWith("Vocaloid Motion Data 0002", StringComparison.Ordinal))
            modelNameLength = 20;
        else if (magic.StartsWith("Vocaloid Motion Data file", StringComparison.Ordinal))
            modelNameLength = 10;
        else
            throw new InvalidDataException($"Unrecognized VMD header signature: '{magic.TrimEnd('\0')}'.");

        var offset = 30;
        var modelName = ShiftJisDecoder.Decode(bytes.Slice(offset, modelNameLength)).Trim();
        offset += modelNameLength;

        if (offset + 4 > bytes.Length)
            throw new InvalidDataException("Unexpected end of VMD file before bone keyframe count.");

        var boneFrameCount = BitConverter.ToUInt32(bytes.Slice(offset, 4));
        offset += 4;

        var rawBones = new Dictionary<string, List<MmdBoneKeyframe>>(StringComparer.Ordinal);
        uint maxFrame = 0;

        const int BoneRecordBytes = 111;
        for (uint i = 0; i < boneFrameCount; i++)
        {
            if (offset + BoneRecordBytes > bytes.Length)
                throw new InvalidDataException($"Unexpected end of VMD file reading bone keyframe {i}/{boneFrameCount}.");

            var boneName = ShiftJisDecoder.Decode(bytes.Slice(offset, 15)).Trim();
            offset += 15;

            var frameNum = BitConverter.ToUInt32(bytes.Slice(offset, 4));
            offset += 4;

            var tx = BitConverter.ToSingle(bytes.Slice(offset, 4));
            var ty = BitConverter.ToSingle(bytes.Slice(offset + 4, 4));
            var tz = BitConverter.ToSingle(bytes.Slice(offset + 8, 4));
            offset += 12;

            var qx = BitConverter.ToSingle(bytes.Slice(offset, 4));
            var qy = BitConverter.ToSingle(bytes.Slice(offset + 4, 4));
            var qz = BitConverter.ToSingle(bytes.Slice(offset + 8, 4));
            var qw = BitConverter.ToSingle(bytes.Slice(offset + 12, 4));
            offset += 16;

            // 64-byte interpolation matrix:
            // Standard VMD layout: X = [0,4,8,12], Y = [1,5,9,13], Z = [2,6,10,14], R = [3,7,11,15]
            var interp = bytes.Slice(offset, 64);
            offset += 64;

            if (string.IsNullOrWhiteSpace(boneName))
                continue;

            var ix = new MmdBezierCurve(ClampByte127(interp[0]), ClampByte127(interp[4]), ClampByte127(interp[8]), ClampByte127(interp[12]));
            var iy = new MmdBezierCurve(ClampByte127(interp[1]), ClampByte127(interp[5]), ClampByte127(interp[9]), ClampByte127(interp[13]));
            var iz = new MmdBezierCurve(ClampByte127(interp[2]), ClampByte127(interp[6]), ClampByte127(interp[10]), ClampByte127(interp[14]));
            var ir = new MmdBezierCurve(ClampByte127(interp[3]), ClampByte127(interp[7]), ClampByte127(interp[11]), ClampByte127(interp[15]));

            var quat = SanitizeQuaternion(qx, qy, qz, qw);
            var trans = SanitizeVector3(tx, ty, tz);

            if (frameNum > maxFrame)
                maxFrame = frameNum;

            if (!rawBones.TryGetValue(boneName, out var list))
            {
                list = [];
                rawBones[boneName] = list;
            }

            list.Add(new MmdBoneKeyframe(frameNum, trans, quat, ix, iy, iz, ir));
        }

        // Morph keyframes (optional if file ends cleanly right after bone frames)
        var rawMorphs = new Dictionary<string, List<MmdMorphKeyframe>>(StringComparer.Ordinal);
        if (offset + 4 <= bytes.Length)
        {
            var morphFrameCount = BitConverter.ToUInt32(bytes.Slice(offset, 4));
            offset += 4;

            const int MorphRecordBytes = 23;
            for (uint i = 0; i < morphFrameCount; i++)
            {
                if (offset + MorphRecordBytes > bytes.Length)
                    break;

                var morphName = ShiftJisDecoder.Decode(bytes.Slice(offset, 15)).Trim();
                offset += 15;

                var frameNum = BitConverter.ToUInt32(bytes.Slice(offset, 4));
                offset += 4;

                var weight = BitConverter.ToSingle(bytes.Slice(offset, 4));
                offset += 4;

                if (string.IsNullOrWhiteSpace(morphName))
                    continue;

                if (!float.IsFinite(weight))
                    weight = 0f;

                if (frameNum > maxFrame)
                    maxFrame = frameNum;

                if (!rawMorphs.TryGetValue(morphName, out var list))
                {
                    list = [];
                    rawMorphs[morphName] = list;
                }

                list.Add(new MmdMorphKeyframe(frameNum, Math.Clamp(weight, 0f, 1.5f)));
            }
        }

        // Deduplicate & sort frames chronologically per track (last keyframe at same frame wins).
        var sortedBones = new Dictionary<string, IReadOnlyList<MmdBoneKeyframe>>(rawBones.Count, StringComparer.Ordinal);
        foreach (var (boneName, list) in rawBones)
        {
            list.Sort((a, b) => a.FrameNumber.CompareTo(b.FrameNumber));
            var deduped = new List<MmdBoneKeyframe>(list.Count);
            foreach (var kf in list)
            {
                if (deduped.Count > 0 && deduped[^1].FrameNumber == kf.FrameNumber)
                    deduped[^1] = kf;
                else
                    deduped.Add(kf);
            }

            sortedBones[boneName] = deduped;
        }

        var sortedMorphs = new Dictionary<string, IReadOnlyList<MmdMorphKeyframe>>(rawMorphs.Count, StringComparer.Ordinal);
        foreach (var (morphName, list) in rawMorphs)
        {
            list.Sort((a, b) => a.FrameNumber.CompareTo(b.FrameNumber));
            var deduped = new List<MmdMorphKeyframe>(list.Count);
            foreach (var kf in list)
            {
                if (deduped.Count > 0 && deduped[^1].FrameNumber == kf.FrameNumber)
                    deduped[^1] = kf;
                else
                    deduped.Add(kf);
            }

            sortedMorphs[morphName] = deduped;
        }

        var duration = maxFrame > 0
            ? maxFrame / MmdMotionDocument.DefaultFps
            : MmdMotionDocument.DefaultPoseHoldSeconds;

        return new MmdMotionDocument
        {
            Format = MmdMotionFormat.Vmd,
            Name = string.IsNullOrWhiteSpace(name) ? "MmdMotion" : name.Trim(),
            ModelName = string.IsNullOrWhiteSpace(modelName) ? null : modelName,
            MaxFrameNumber = maxFrame,
            DurationSeconds = MathF.Max(0.1f, duration),
            BoneTracks = sortedBones,
            MorphTracks = sortedMorphs
        };
    }

    private static bool TryParseVpdBoneBlock(
        string body,
        out string boneName,
        out Vector3 translation,
        out Quaternion rotation)
    {
        boneName = string.Empty;
        translation = Vector3.Zero;
        rotation = Quaternion.Identity;

        var lines = body.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
            return false;

        boneName = lines[0].Trim();
        if (string.IsNullOrWhiteSpace(boneName))
            return false;

        var rest = string.Join(" ", lines.Skip(1));
        var parts = rest.Split(';', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
            return false;

        var posTokens = parts[0].Split(',', StringSplitOptions.RemoveEmptyEntries);
        var rotTokens = parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (posTokens.Length < 3 || rotTokens.Length < 4)
            return false;

        if (!TryParseFloat(posTokens[0], out var tx) ||
            !TryParseFloat(posTokens[1], out var ty) ||
            !TryParseFloat(posTokens[2], out var tz))
        {
            return false;
        }

        if (!TryParseFloat(rotTokens[0], out var qx) ||
            !TryParseFloat(rotTokens[1], out var qy) ||
            !TryParseFloat(rotTokens[2], out var qz) ||
            !TryParseFloat(rotTokens[3], out var qw))
        {
            return false;
        }

        translation = SanitizeVector3(tx, ty, tz);
        rotation = SanitizeQuaternion(qx, qy, qz, qw);
        return true;
    }

    private static bool TryParseVpdMorphBlock(
        string body,
        out string morphName,
        out float weight)
    {
        morphName = string.Empty;
        weight = 0f;

        var lines = body.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 2)
            return false;

        morphName = lines[0].Trim();
        if (string.IsNullOrWhiteSpace(morphName))
            return false;

        var weightToken = lines[1].Split(';')[0].Trim();
        if (!TryParseFloat(weightToken, out var w))
            return false;

        weight = Math.Clamp(w, 0f, 1.5f);
        return true;
    }

    private static string StripLineComments(string input)
    {
        var sb = new StringBuilder(input.Length);
        using var reader = new StringReader(input);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var commentIdx = line.IndexOf("//", StringComparison.Ordinal);
            if (commentIdx >= 0)
                line = line[..commentIdx];
            sb.AppendLine(line);
        }

        return sb.ToString();
    }

    private static bool TryParseFloat(string token, out float value) =>
        float.TryParse(token.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
        float.IsFinite(value);

    private static byte ClampByte127(byte b) => b > 127 ? (byte)127 : b;

    private static Vector3 SanitizeVector3(float x, float y, float z) =>
        new(
            float.IsFinite(x) ? x : 0f,
            float.IsFinite(y) ? y : 0f,
            float.IsFinite(z) ? z : 0f);

    private static Quaternion SanitizeQuaternion(float x, float y, float z, float w)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z) || !float.IsFinite(w))
            return Quaternion.Identity;

        var q = new Quaternion(x, y, z, w);
        var lenSq = q.LengthSquared();
        return lenSq > 1e-12f ? Quaternion.Normalize(q) : Quaternion.Identity;
    }
}
