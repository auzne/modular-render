using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModularRender.Core.Abstractions;

namespace ModularRender.Core.Animations;

/// <summary>
/// Bitmask identifying which anatomical body regions an animation clip affects.
/// Used for multi-timeline pose layering and compile-time <c>BODY_PART_CONFLICT</c> detection.
/// </summary>
[Flags]
[JsonConverter(typeof(BodyPartMaskJsonConverter))]
public enum BodyPartMask
{
    None = 0,
    HipsRoot = 1 << 0,
    SpineTorso = 1 << 1,
    Head = 1 << 2,
    FaceBlendshapes = 1 << 3,
    LeftArm = 1 << 4,
    LeftHand = 1 << 5,
    RightArm = 1 << 6,
    RightHand = 1 << 7,
    LeftLeg = 1 << 8,
    RightLeg = 1 << 9,

    LowerBody = HipsRoot | LeftLeg | RightLeg,
    ArmsAndHands = LeftArm | LeftHand | RightArm | RightHand,
    UpperBody = SpineTorso | Head | LeftArm | LeftHand | RightArm | RightHand,
    FullBody = HipsRoot | SpineTorso | Head | FaceBlendshapes | LeftArm | LeftHand | RightArm | RightHand | LeftLeg | RightLeg
}

/// <summary>
/// Helpers for mapping humanoid bones to <see cref="BodyPartMask"/>, mirroring left/right masks,
/// and formatting/parsing snake_case JSON tokens.
/// </summary>
public static class BodyPartMaskUtility
{
    private static readonly (BodyPartMask Flag, string Token, string DisplayName)[] AtomicFlags =
    [
        (BodyPartMask.HipsRoot, "hips_root", "Hips/Root"),
        (BodyPartMask.SpineTorso, "spine_torso", "Spine/Torso"),
        (BodyPartMask.Head, "head", "Head"),
        (BodyPartMask.FaceBlendshapes, "face_blendshapes", "Face Blendshapes"),
        (BodyPartMask.LeftArm, "left_arm", "Left Arm"),
        (BodyPartMask.LeftHand, "left_hand", "Left Hand"),
        (BodyPartMask.RightArm, "right_arm", "Right Arm"),
        (BodyPartMask.RightHand, "right_hand", "Right Hand"),
        (BodyPartMask.LeftLeg, "left_leg", "Left Leg"),
        (BodyPartMask.RightLeg, "right_leg", "Right Leg")
    ];

    private static readonly Dictionary<string, BodyPartMask> TokenToMask = BuildTokenMap();

    public static bool IsValidMask(BodyPartMask mask)
    {
        return (mask & ~BodyPartMask.FullBody) == BodyPartMask.None;
    }

    public static BodyPartMask GetMaskForBone(HumanoidBone bone) => bone switch
    {
        HumanoidBone.Root => BodyPartMask.HipsRoot,
        HumanoidBone.Hips => BodyPartMask.HipsRoot,
        HumanoidBone.Spine => BodyPartMask.SpineTorso,
        HumanoidBone.Chest => BodyPartMask.SpineTorso,
        HumanoidBone.UpperChest => BodyPartMask.SpineTorso,
        HumanoidBone.Neck => BodyPartMask.Head,
        HumanoidBone.Head => BodyPartMask.Head,
        HumanoidBone.LeftShoulder => BodyPartMask.LeftArm,
        HumanoidBone.LeftUpperArm => BodyPartMask.LeftArm,
        HumanoidBone.LeftLowerArm => BodyPartMask.LeftArm,
        HumanoidBone.LeftHand => BodyPartMask.LeftHand,
        HumanoidBone.RightShoulder => BodyPartMask.RightArm,
        HumanoidBone.RightUpperArm => BodyPartMask.RightArm,
        HumanoidBone.RightLowerArm => BodyPartMask.RightArm,
        HumanoidBone.RightHand => BodyPartMask.RightHand,
        HumanoidBone.LeftUpperLeg => BodyPartMask.LeftLeg,
        HumanoidBone.LeftLowerLeg => BodyPartMask.LeftLeg,
        HumanoidBone.LeftFoot => BodyPartMask.LeftLeg,
        HumanoidBone.LeftToes => BodyPartMask.LeftLeg,
        HumanoidBone.RightUpperLeg => BodyPartMask.RightLeg,
        HumanoidBone.RightLowerLeg => BodyPartMask.RightLeg,
        HumanoidBone.RightFoot => BodyPartMask.RightLeg,
        HumanoidBone.RightToes => BodyPartMask.RightLeg,
        HumanoidBone.LeftThumbMetacarpal or HumanoidBone.LeftThumbProximal or HumanoidBone.LeftThumbDistal
            or HumanoidBone.LeftIndexProximal or HumanoidBone.LeftIndexIntermediate or HumanoidBone.LeftIndexDistal
            or HumanoidBone.LeftMiddleProximal or HumanoidBone.LeftMiddleIntermediate or HumanoidBone.LeftMiddleDistal
            or HumanoidBone.LeftRingProximal or HumanoidBone.LeftRingIntermediate or HumanoidBone.LeftRingDistal
            or HumanoidBone.LeftLittleProximal or HumanoidBone.LeftLittleIntermediate or HumanoidBone.LeftLittleDistal
            => BodyPartMask.LeftHand,
        HumanoidBone.RightThumbMetacarpal or HumanoidBone.RightThumbProximal or HumanoidBone.RightThumbDistal
            or HumanoidBone.RightIndexProximal or HumanoidBone.RightIndexIntermediate or HumanoidBone.RightIndexDistal
            or HumanoidBone.RightMiddleProximal or HumanoidBone.RightMiddleIntermediate or HumanoidBone.RightMiddleDistal
            or HumanoidBone.RightRingProximal or HumanoidBone.RightRingIntermediate or HumanoidBone.RightRingDistal
            or HumanoidBone.RightLittleProximal or HumanoidBone.RightLittleIntermediate or HumanoidBone.RightLittleDistal
            => BodyPartMask.RightHand,
        _ => BodyPartMask.FullBody
    };

    /// <summary>
    /// Classifies an arbitrary unmapped skeleton bone name (e.g., jaw, eyes, fingers) into a
    /// <see cref="BodyPartMask"/> when no direct <see cref="HumanoidBone"/> mapping exists.
    /// Returns <see cref="BodyPartMask.None"/> if unrecognized (caller can fall back to parent bone).
    /// </summary>
    public static BodyPartMask ClassifyUnmappedBoneName(string rawBoneName)
    {
        if (string.IsNullOrWhiteSpace(rawBoneName))
            return BodyPartMask.None;

        var lower = rawBoneName.ToLowerInvariant();
        if (lower.Contains("jaw", StringComparison.Ordinal) ||
            lower.Contains("mouth", StringComparison.Ordinal) ||
            lower.Contains("lip", StringComparison.Ordinal) ||
            lower.Contains("tongue", StringComparison.Ordinal) ||
            lower.Contains("eyelid", StringComparison.Ordinal) ||
            lower.Contains("eyebrow", StringComparison.Ordinal) ||
            lower.Contains("brow", StringComparison.Ordinal) ||
            lower.Contains("cheek", StringComparison.Ordinal))
        {
            return BodyPartMask.FaceBlendshapes | BodyPartMask.Head;
        }

        if (lower.Contains("eye", StringComparison.Ordinal))
            return BodyPartMask.Head;

        var isLeft = lower.Contains("left", StringComparison.Ordinal) ||
                     lower.EndsWith(".l", StringComparison.Ordinal) ||
                     lower.EndsWith("_l", StringComparison.Ordinal);
        var isRight = lower.Contains("right", StringComparison.Ordinal) ||
                      lower.EndsWith(".r", StringComparison.Ordinal) ||
                      lower.EndsWith("_r", StringComparison.Ordinal);

        if (lower.Contains("thumb", StringComparison.Ordinal) ||
            lower.Contains("index", StringComparison.Ordinal) ||
            lower.Contains("middle", StringComparison.Ordinal) ||
            lower.Contains("ring", StringComparison.Ordinal) ||
            lower.Contains("little", StringComparison.Ordinal) ||
            lower.Contains("pinky", StringComparison.Ordinal) ||
            lower.Contains("finger", StringComparison.Ordinal))
        {
            if (isLeft)
                return BodyPartMask.LeftHand;
            if (isRight)
                return BodyPartMask.RightHand;
        }

        if (lower.Contains("toe", StringComparison.Ordinal))
        {
            if (isLeft)
                return BodyPartMask.LeftLeg;
            if (isRight)
                return BodyPartMask.RightLeg;
        }

        return BodyPartMask.None;
    }

    /// <summary>
    /// Mirrors left/right body-part flags symmetrically (used when a node has <c>Mirror = true</c>).
    /// </summary>
    public static BodyPartMask Mirror(BodyPartMask mask)
    {
        var result = mask & (BodyPartMask.HipsRoot | BodyPartMask.SpineTorso | BodyPartMask.Head | BodyPartMask.FaceBlendshapes);

        if (mask.HasFlag(BodyPartMask.LeftArm)) result |= BodyPartMask.RightArm;
        if (mask.HasFlag(BodyPartMask.RightArm)) result |= BodyPartMask.LeftArm;
        if (mask.HasFlag(BodyPartMask.LeftHand)) result |= BodyPartMask.RightHand;
        if (mask.HasFlag(BodyPartMask.RightHand)) result |= BodyPartMask.LeftHand;
        if (mask.HasFlag(BodyPartMask.LeftLeg)) result |= BodyPartMask.RightLeg;
        if (mask.HasFlag(BodyPartMask.RightLeg)) result |= BodyPartMask.LeftLeg;

        return result;
    }

    public static bool TryParseToken(string? rawToken, out BodyPartMask mask)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            mask = BodyPartMask.None;
            return false;
        }

        var normalized = NormalizeToken(rawToken);
        return TokenToMask.TryGetValue(normalized, out mask);
    }

    /// <summary>
    /// Converts a <see cref="BodyPartMask"/> into canonical snake_case JSON tokens.
    /// Uses compact preset tokens (<c>full_body</c>, <c>upper_body</c>, <c>lower_body</c>) when exact.
    /// </summary>
    public static IReadOnlyList<string> ToJsonTokens(BodyPartMask mask)
    {
        var valid = mask & BodyPartMask.FullBody;
        if (valid == BodyPartMask.None)
            return [];
        if (valid == BodyPartMask.FullBody)
            return ["full_body"];
        if (valid == BodyPartMask.UpperBody)
            return ["upper_body"];
        if (valid == BodyPartMask.LowerBody)
            return ["lower_body"];

        var tokens = new List<string>(AtomicFlags.Length);
        foreach (var (flag, token, _) in AtomicFlags)
        {
            if (valid.HasFlag(flag))
                tokens.Add(token);
        }

        return tokens;
    }

    /// <summary>
    /// Formats a human-readable summary of <paramref name="mask"/> for diagnostics and UI labels.
    /// </summary>
    public static string FormatDisplay(BodyPartMask mask)
    {
        var valid = mask & BodyPartMask.FullBody;
        if (valid == BodyPartMask.None)
            return "None";
        if (valid == BodyPartMask.FullBody)
            return "Full Body";
        if (valid == BodyPartMask.UpperBody)
            return "Upper Body";
        if (valid == BodyPartMask.LowerBody)
            return "Lower Body";
        if (valid == BodyPartMask.ArmsAndHands)
            return "Arms & Hands";

        var parts = AtomicFlags
            .Where(entry => valid.HasFlag(entry.Flag))
            .Select(entry => entry.DisplayName);
        return string.Join(", ", parts);
    }

    private static Dictionary<string, BodyPartMask> BuildTokenMap()
    {
        var map = new Dictionary<string, BodyPartMask>(StringComparer.OrdinalIgnoreCase)
        {
            ["none"] = BodyPartMask.None,
            ["hipsroot"] = BodyPartMask.HipsRoot,
            ["hips"] = BodyPartMask.HipsRoot,
            ["root"] = BodyPartMask.HipsRoot,
            ["spinetorso"] = BodyPartMask.SpineTorso,
            ["spine"] = BodyPartMask.SpineTorso,
            ["torso"] = BodyPartMask.SpineTorso,
            ["head"] = BodyPartMask.Head,
            ["faceblendshapes"] = BodyPartMask.FaceBlendshapes,
            ["face"] = BodyPartMask.FaceBlendshapes,
            ["blendshapes"] = BodyPartMask.FaceBlendshapes,
            ["leftarm"] = BodyPartMask.LeftArm,
            ["lefthand"] = BodyPartMask.LeftHand,
            ["rightarm"] = BodyPartMask.RightArm,
            ["righthand"] = BodyPartMask.RightHand,
            ["leftleg"] = BodyPartMask.LeftLeg,
            ["rightleg"] = BodyPartMask.RightLeg,
            ["lowerbody"] = BodyPartMask.LowerBody,
            ["upperbody"] = BodyPartMask.UpperBody,
            ["armsandhands"] = BodyPartMask.ArmsAndHands,
            ["fullbody"] = BodyPartMask.FullBody
        };
        return map;
    }

    private static string NormalizeToken(string raw)
    {
        Span<char> buffer = stackalloc char[raw.Length];
        var len = 0;
        foreach (var ch in raw)
        {
            if (char.IsLetterOrDigit(ch))
                buffer[len++] = char.ToLowerInvariant(ch);
        }

        return new string(buffer[..len]);
    }
}

/// <summary>
/// JSON converter for <see cref="BodyPartMask"/> accepting:
/// <list type="bullet">
/// <item>Array of snake_case / PascalCase part or preset names (e.g. <c>["right_arm", "right_hand", "head"]</c>)</item>
/// <item>Single string token (e.g. <c>"upper_body"</c> or comma-separated <c>"right_arm, head"</c>)</item>
/// <item>Integer bitmask</item>
/// <item><c>null</c> (defaults to <see cref="BodyPartMask.FullBody"/> for backward compatibility)</item>
/// </list>
/// </summary>
public sealed class BodyPartMaskJsonConverter : JsonConverter<BodyPartMask>
{
    public override BodyPartMask Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return BodyPartMask.FullBody;

            case JsonTokenType.Number:
            {
                var rawInt = reader.GetInt32();
                var mask = (BodyPartMask)rawInt;
                if (!BodyPartMaskUtility.IsValidMask(mask))
                    throw new JsonException($"Invalid BodyPartMask integer bitmask: {rawInt}.");
                return mask;
            }

            case JsonTokenType.String:
            {
                var raw = reader.GetString();
                if (string.IsNullOrWhiteSpace(raw))
                    return BodyPartMask.FullBody;

                var combined = BodyPartMask.None;
                foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!BodyPartMaskUtility.TryParseToken(part, out var flag))
                        throw new JsonException($"Unknown BodyPartMask token '{part}'.");
                    combined |= flag;
                }

                return combined;
            }

            case JsonTokenType.StartArray:
            {
                var combined = BodyPartMask.None;
                while (reader.Read())
                {
                    if (reader.TokenType == JsonTokenType.EndArray)
                        return combined;

                    if (reader.TokenType != JsonTokenType.String)
                        throw new JsonException($"Expected string token inside affected_body_parts array, found {reader.TokenType}.");

                    var token = reader.GetString();
                    if (!BodyPartMaskUtility.TryParseToken(token, out var flag))
                        throw new JsonException($"Unknown BodyPartMask token '{token}'.");
                    combined |= flag;
                }

                throw new JsonException("Unterminated affected_body_parts JSON array.");
            }

            default:
                throw new JsonException($"Unexpected JSON token {reader.TokenType} for affected_body_parts.");
        }
    }

    public override void Write(Utf8JsonWriter writer, BodyPartMask value, JsonSerializerOptions options)
    {
        var tokens = BodyPartMaskUtility.ToJsonTokens(value);
        writer.WriteStartArray();
        for (var i = 0; i < tokens.Count; i++)
            writer.WriteStringValue(tokens[i]);
        writer.WriteEndArray();
    }
}
