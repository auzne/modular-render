using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularRender.Core.Abstractions;

/// <summary>
/// Canonical humanoid bone identifiers aligned with Godot's <c>SkeletonProfileHumanoid</c>
/// and VRM humanoid specifications.
/// </summary>
public enum HumanoidBone
{
    Root,
    Hips,
    Spine,
    Chest,
    UpperChest,
    Neck,
    Head,
    LeftShoulder,
    LeftUpperArm,
    LeftLowerArm,
    LeftHand,
    RightShoulder,
    RightUpperArm,
    RightLowerArm,
    RightHand,
    LeftUpperLeg,
    LeftLowerLeg,
    LeftFoot,
    LeftToes,
    RightUpperLeg,
    RightLowerLeg,
    RightFoot,
    RightToes
}

/// <summary>
/// Engine-agnostic description of a loaded character skeleton and its mapping to <see cref="HumanoidBone"/>.
/// </summary>
public sealed record RigBoneMapping
{
    public required string CharacterName { get; init; }
    public required string SourcePath { get; init; }
    public required string FormatName { get; init; }
    public required IReadOnlyDictionary<HumanoidBone, string> MappedBones { get; init; }
    public required IReadOnlyList<HumanoidBone> UnmappedRequiredBones { get; init; }
    public required IReadOnlyList<string> AllSkeletonBones { get; init; }

    public bool IsValidHumanoid => UnmappedRequiredBones.Count == 0;

    public bool TryGetBoneName(HumanoidBone bone, out string? boneName)
    {
        return MappedBones.TryGetValue(bone, out boneName);
    }
}

/// <summary>
/// Pure-C# bone naming and retargeting helper mapping common humanoid rigs
/// (Godot <c>SkeletonProfileHumanoid</c>, Mixamo, Blender Rigify, VRM) to <see cref="HumanoidBone"/>.
/// </summary>
public static class HumanoidBoneMap
{
    public static IReadOnlyList<HumanoidBone> RequiredCoreBones { get; } =
    [
        HumanoidBone.Hips,
        HumanoidBone.Spine,
        HumanoidBone.Head,
        HumanoidBone.LeftUpperArm,
        HumanoidBone.LeftLowerArm,
        HumanoidBone.RightUpperArm,
        HumanoidBone.RightLowerArm,
        HumanoidBone.LeftUpperLeg,
        HumanoidBone.LeftLowerLeg,
        HumanoidBone.RightUpperLeg,
        HumanoidBone.RightLowerLeg
    ];

    private static readonly Dictionary<string, HumanoidBone> AliasTable = new(StringComparer.OrdinalIgnoreCase)
    {
        ["root"] = HumanoidBone.Root,
        ["armature"] = HumanoidBone.Root,

        ["hips"] = HumanoidBone.Hips,
        ["pelvis"] = HumanoidBone.Hips,
        ["hip"] = HumanoidBone.Hips,

        ["spine"] = HumanoidBone.Spine,
        ["spine0"] = HumanoidBone.Spine,
        ["spine01"] = HumanoidBone.Spine,

        ["chest"] = HumanoidBone.Chest,
        ["spine1"] = HumanoidBone.Chest,
        ["spine02"] = HumanoidBone.Chest,

        ["upperchest"] = HumanoidBone.UpperChest,
        ["spine2"] = HumanoidBone.UpperChest,
        ["spine03"] = HumanoidBone.UpperChest,

        ["neck"] = HumanoidBone.Neck,
        ["head"] = HumanoidBone.Head,

        ["leftshoulder"] = HumanoidBone.LeftShoulder,
        ["shoulderl"] = HumanoidBone.LeftShoulder,
        ["leftclavicle"] = HumanoidBone.LeftShoulder,
        ["claviclel"] = HumanoidBone.LeftShoulder,

        ["leftupperarm"] = HumanoidBone.LeftUpperArm,
        ["leftarm"] = HumanoidBone.LeftUpperArm,
        ["upperarml"] = HumanoidBone.LeftUpperArm,
        ["arml"] = HumanoidBone.LeftUpperArm,

        ["leftlowerarm"] = HumanoidBone.LeftLowerArm,
        ["leftforearm"] = HumanoidBone.LeftLowerArm,
        ["lowerarml"] = HumanoidBone.LeftLowerArm,
        ["forearml"] = HumanoidBone.LeftLowerArm,

        ["lefthand"] = HumanoidBone.LeftHand,
        ["handl"] = HumanoidBone.LeftHand,

        ["rightshoulder"] = HumanoidBone.RightShoulder,
        ["shoulderr"] = HumanoidBone.RightShoulder,
        ["rightclavicle"] = HumanoidBone.RightShoulder,
        ["clavicler"] = HumanoidBone.RightShoulder,

        ["rightupperarm"] = HumanoidBone.RightUpperArm,
        ["rightarm"] = HumanoidBone.RightUpperArm,
        ["upperarmr"] = HumanoidBone.RightUpperArm,
        ["armr"] = HumanoidBone.RightUpperArm,

        ["rightlowerarm"] = HumanoidBone.RightLowerArm,
        ["rightforearm"] = HumanoidBone.RightLowerArm,
        ["lowerarmr"] = HumanoidBone.RightLowerArm,
        ["forearmr"] = HumanoidBone.RightLowerArm,

        ["righthand"] = HumanoidBone.RightHand,
        ["handr"] = HumanoidBone.RightHand,

        ["leftupperleg"] = HumanoidBone.LeftUpperLeg,
        ["leftupleg"] = HumanoidBone.LeftUpperLeg,
        ["leftthigh"] = HumanoidBone.LeftUpperLeg,
        ["thighl"] = HumanoidBone.LeftUpperLeg,
        ["upperlegl"] = HumanoidBone.LeftUpperLeg,

        ["leftlowerleg"] = HumanoidBone.LeftLowerLeg,
        ["leftleg"] = HumanoidBone.LeftLowerLeg,
        ["leftshin"] = HumanoidBone.LeftLowerLeg,
        ["leftcalf"] = HumanoidBone.LeftLowerLeg,
        ["shinl"] = HumanoidBone.LeftLowerLeg,
        ["lowerlegl"] = HumanoidBone.LeftLowerLeg,

        ["leftfoot"] = HumanoidBone.LeftFoot,
        ["footl"] = HumanoidBone.LeftFoot,

        ["lefttoes"] = HumanoidBone.LeftToes,
        ["lefttoebase"] = HumanoidBone.LeftToes,
        ["toel"] = HumanoidBone.LeftToes,
        ["toesl"] = HumanoidBone.LeftToes,

        ["rightupperleg"] = HumanoidBone.RightUpperLeg,
        ["rightupleg"] = HumanoidBone.RightUpperLeg,
        ["rightthigh"] = HumanoidBone.RightUpperLeg,
        ["thighr"] = HumanoidBone.RightUpperLeg,
        ["upperlegr"] = HumanoidBone.RightUpperLeg,

        ["rightlowerleg"] = HumanoidBone.RightLowerLeg,
        ["rightleg"] = HumanoidBone.RightLowerLeg,
        ["rightshin"] = HumanoidBone.RightLowerLeg,
        ["rightcalf"] = HumanoidBone.RightLowerLeg,
        ["shinr"] = HumanoidBone.RightLowerLeg,
        ["lowerlegr"] = HumanoidBone.RightLowerLeg,

        ["rightfoot"] = HumanoidBone.RightFoot,
        ["footr"] = HumanoidBone.RightFoot,

        ["righttoes"] = HumanoidBone.RightToes,
        ["righttoebase"] = HumanoidBone.RightToes,
        ["toer"] = HumanoidBone.RightToes,
        ["toesr"] = HumanoidBone.RightToes
    };

    /// <summary>
    /// Returns the canonical Godot <c>SkeletonProfileHumanoid</c> bone name for <paramref name="bone"/>.
    /// </summary>
    public static string GetCanonicalName(HumanoidBone bone) => bone.ToString();

    /// <summary>
    /// Returns the left/right mirrored counterpart of <paramref name="bone"/> (or the same bone for center bones).
    /// </summary>
    public static HumanoidBone GetMirroredBone(HumanoidBone bone) => bone switch
    {
        HumanoidBone.LeftShoulder => HumanoidBone.RightShoulder,
        HumanoidBone.RightShoulder => HumanoidBone.LeftShoulder,
        HumanoidBone.LeftUpperArm => HumanoidBone.RightUpperArm,
        HumanoidBone.RightUpperArm => HumanoidBone.LeftUpperArm,
        HumanoidBone.LeftLowerArm => HumanoidBone.RightLowerArm,
        HumanoidBone.RightLowerArm => HumanoidBone.LeftLowerArm,
        HumanoidBone.LeftHand => HumanoidBone.RightHand,
        HumanoidBone.RightHand => HumanoidBone.LeftHand,
        HumanoidBone.LeftUpperLeg => HumanoidBone.RightUpperLeg,
        HumanoidBone.RightUpperLeg => HumanoidBone.LeftUpperLeg,
        HumanoidBone.LeftLowerLeg => HumanoidBone.RightLowerLeg,
        HumanoidBone.RightLowerLeg => HumanoidBone.LeftLowerLeg,
        HumanoidBone.LeftFoot => HumanoidBone.RightFoot,
        HumanoidBone.RightFoot => HumanoidBone.LeftFoot,
        HumanoidBone.LeftToes => HumanoidBone.RightToes,
        HumanoidBone.RightToes => HumanoidBone.LeftToes,
        _ => bone
    };

    /// <summary>
    /// Attempts to resolve an arbitrary skeleton bone name (e.g., <c>LeftUpperArm</c>, <c>mixamorig:LeftArm</c>,
    /// <c>upper_arm.L</c>) to a canonical <see cref="HumanoidBone"/>.
    /// </summary>
    public static bool TryMatchBoneName(string rawBoneName, out HumanoidBone bone)
    {
        if (string.IsNullOrWhiteSpace(rawBoneName))
        {
            bone = default;
            return false;
        }

        var cleaned = rawBoneName.Trim();

        // Strip common rig prefixes (Mixamo, Rigify, Bip01).
        string[] prefixes = ["mixamorig:", "mixamorig_", "DEF-", "DEF_", "ORG-", "MCH-", "ValveBiped.Bip01_", "Bip01_"];
        foreach (var prefix in prefixes)
        {
            if (cleaned.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned[prefix.Length..];
                break;
            }
        }

        // Remove separators (spaces, underscores, dots, hyphens, colons) for canonical lookup.
        Span<char> buffer = stackalloc char[cleaned.Length];
        var len = 0;
        foreach (var ch in cleaned)
        {
            if (char.IsLetterOrDigit(ch))
                buffer[len++] = ch;
        }

        var key = new string(buffer[..len]);
        return AliasTable.TryGetValue(key, out bone);
    }

    /// <summary>
    /// Builds a validated <see cref="RigBoneMapping"/> from a list of raw skeleton bone names.
    /// </summary>
    public static RigBoneMapping BuildMapping(
        string characterName,
        string sourcePath,
        string formatName,
        IEnumerable<string> skeletonBoneNames)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(characterName);
        ArgumentNullException.ThrowIfNull(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(formatName);
        ArgumentNullException.ThrowIfNull(skeletonBoneNames);

        var allBones = skeletonBoneNames.ToArray();
        var mapped = new Dictionary<HumanoidBone, string>();

        foreach (var rawBone in allBones)
        {
            if (TryMatchBoneName(rawBone, out var canonical))
            {
                // Prefer exact canonical name match if multiple aliases exist.
                if (!mapped.ContainsKey(canonical) ||
                    string.Equals(rawBone, GetCanonicalName(canonical), StringComparison.Ordinal))
                {
                    mapped[canonical] = rawBone;
                }
            }
        }

        var missing = RequiredCoreBones
            .Where(required => !mapped.ContainsKey(required))
            .ToArray();

        return new RigBoneMapping
        {
            CharacterName = characterName,
            SourcePath = sourcePath,
            FormatName = formatName,
            MappedBones = mapped,
            UnmappedRequiredBones = missing,
            AllSkeletonBones = allBones
        };
    }
}

/// <summary>
/// Engine-agnostic abstraction over character model/rig loading and skeletal retargeting.
/// Phase 1 implements glTF 2.0 + Godot <c>SkeletonProfileHumanoid</c>, keeping the door open for VRM later.
/// </summary>
public interface ICharacterRigAdapter
{
    string FormatName { get; }
    IReadOnlyList<string> SupportedExtensions { get; }
    bool CanLoad(string filePath);
    RigBoneMapping InspectRig(string filePath);
}
