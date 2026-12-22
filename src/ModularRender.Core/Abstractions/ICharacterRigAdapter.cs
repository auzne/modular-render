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
    RightToes,

    // Canonical Godot SkeletonProfileHumanoid / VRM Left Fingers (15 bones)
    LeftThumbMetacarpal,
    LeftThumbProximal,
    LeftThumbDistal,
    LeftIndexProximal,
    LeftIndexIntermediate,
    LeftIndexDistal,
    LeftMiddleProximal,
    LeftMiddleIntermediate,
    LeftMiddleDistal,
    LeftRingProximal,
    LeftRingIntermediate,
    LeftRingDistal,
    LeftLittleProximal,
    LeftLittleIntermediate,
    LeftLittleDistal,

    // Canonical Godot SkeletonProfileHumanoid / VRM Right Fingers (15 bones)
    RightThumbMetacarpal,
    RightThumbProximal,
    RightThumbDistal,
    RightIndexProximal,
    RightIndexIntermediate,
    RightIndexDistal,
    RightMiddleProximal,
    RightMiddleIntermediate,
    RightMiddleDistal,
    RightRingProximal,
    RightRingIntermediate,
    RightRingDistal,
    RightLittleProximal,
    RightLittleIntermediate,
    RightLittleDistal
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

    /// <summary>
    /// Optional VRM specification label (e.g. <c>"VRM 1.0"</c>, <c>"VRM 0.x"</c>) when detected.
    /// </summary>
    public string? VrmVersionLabel { get; init; }

    public string? ModelAuthor { get; init; }
    public int ExpressionPresetCount { get; init; }
    public int MToonMaterialCount { get; init; }
    public int SpringChainCount { get; init; }
    public int SpringColliderCount { get; init; }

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
        ["rootjoint"] = HumanoidBone.Hips,

        ["spine"] = HumanoidBone.Spine,
        ["spine0"] = HumanoidBone.Spine,
        ["spine01"] = HumanoidBone.Spine,
        ["lowerback"] = HumanoidBone.Spine,
        ["abdomen"] = HumanoidBone.Spine,
        ["torso"] = HumanoidBone.Spine,

        ["chest"] = HumanoidBone.Chest,
        ["chest1"] = HumanoidBone.Chest,
        ["spine1"] = HumanoidBone.Chest,
        ["spine02"] = HumanoidBone.Chest,

        ["upperchest"] = HumanoidBone.UpperChest,
        ["chest2"] = HumanoidBone.UpperChest,
        ["spine2"] = HumanoidBone.UpperChest,
        ["spine03"] = HumanoidBone.UpperChest,

        ["neck"] = HumanoidBone.Neck,
        ["neck1"] = HumanoidBone.Neck,
        ["neck01"] = HumanoidBone.Neck,
        ["head"] = HumanoidBone.Head,

        ["leftshoulder"] = HumanoidBone.LeftShoulder,
        ["shoulderl"] = HumanoidBone.LeftShoulder,
        ["leftclavicle"] = HumanoidBone.LeftShoulder,
        ["claviclel"] = HumanoidBone.LeftShoulder,
        ["lcollar"] = HumanoidBone.LeftShoulder,
        ["leftcollar"] = HumanoidBone.LeftShoulder,
        ["lshoulder"] = HumanoidBone.LeftShoulder,
        ["lclavicle"] = HumanoidBone.LeftShoulder,

        ["leftupperarm"] = HumanoidBone.LeftUpperArm,
        ["leftarm"] = HumanoidBone.LeftUpperArm,
        ["upperarml"] = HumanoidBone.LeftUpperArm,
        ["arml"] = HumanoidBone.LeftUpperArm,
        ["lshldr"] = HumanoidBone.LeftUpperArm,
        ["lupperarm"] = HumanoidBone.LeftUpperArm,
        ["larm"] = HumanoidBone.LeftUpperArm,
        ["lhumerus"] = HumanoidBone.LeftUpperArm,

        ["leftlowerarm"] = HumanoidBone.LeftLowerArm,
        ["leftforearm"] = HumanoidBone.LeftLowerArm,
        ["lowerarml"] = HumanoidBone.LeftLowerArm,
        ["forearml"] = HumanoidBone.LeftLowerArm,
        ["lforearm"] = HumanoidBone.LeftLowerArm,
        ["llowerarm"] = HumanoidBone.LeftLowerArm,
        ["lradius"] = HumanoidBone.LeftLowerArm,
        ["lelbow"] = HumanoidBone.LeftLowerArm,

        ["lefthand"] = HumanoidBone.LeftHand,
        ["handl"] = HumanoidBone.LeftHand,
        ["lhand"] = HumanoidBone.LeftHand,
        ["leftwrist"] = HumanoidBone.LeftHand,
        ["lwrist"] = HumanoidBone.LeftHand,

        ["rightshoulder"] = HumanoidBone.RightShoulder,
        ["shoulderr"] = HumanoidBone.RightShoulder,
        ["rightclavicle"] = HumanoidBone.RightShoulder,
        ["clavicler"] = HumanoidBone.RightShoulder,
        ["rcollar"] = HumanoidBone.RightShoulder,
        ["rightcollar"] = HumanoidBone.RightShoulder,
        ["rshoulder"] = HumanoidBone.RightShoulder,
        ["rclavicle"] = HumanoidBone.RightShoulder,

        ["rightupperarm"] = HumanoidBone.RightUpperArm,
        ["rightarm"] = HumanoidBone.RightUpperArm,
        ["upperarmr"] = HumanoidBone.RightUpperArm,
        ["armr"] = HumanoidBone.RightUpperArm,
        ["rshldr"] = HumanoidBone.RightUpperArm,
        ["rupperarm"] = HumanoidBone.RightUpperArm,
        ["rarm"] = HumanoidBone.RightUpperArm,
        ["rhumerus"] = HumanoidBone.RightUpperArm,

        ["rightlowerarm"] = HumanoidBone.RightLowerArm,
        ["rightforearm"] = HumanoidBone.RightLowerArm,
        ["lowerarmr"] = HumanoidBone.RightLowerArm,
        ["forearmr"] = HumanoidBone.RightLowerArm,
        ["rforearm"] = HumanoidBone.RightLowerArm,
        ["rlowerarm"] = HumanoidBone.RightLowerArm,
        ["rradius"] = HumanoidBone.RightLowerArm,
        ["relbow"] = HumanoidBone.RightLowerArm,

        ["righthand"] = HumanoidBone.RightHand,
        ["handr"] = HumanoidBone.RightHand,
        ["rhand"] = HumanoidBone.RightHand,
        ["rightwrist"] = HumanoidBone.RightHand,
        ["rwrist"] = HumanoidBone.RightHand,

        ["leftupperleg"] = HumanoidBone.LeftUpperLeg,
        ["leftupleg"] = HumanoidBone.LeftUpperLeg,
        ["leftthigh"] = HumanoidBone.LeftUpperLeg,
        ["thighl"] = HumanoidBone.LeftUpperLeg,
        ["upperlegl"] = HumanoidBone.LeftUpperLeg,
        ["lthigh"] = HumanoidBone.LeftUpperLeg,
        ["lupleg"] = HumanoidBone.LeftUpperLeg,
        ["lupperleg"] = HumanoidBone.LeftUpperLeg,
        ["lfemur"] = HumanoidBone.LeftUpperLeg,
        ["lhipjoint"] = HumanoidBone.LeftUpperLeg,

        ["leftlowerleg"] = HumanoidBone.LeftLowerLeg,
        ["leftleg"] = HumanoidBone.LeftLowerLeg,
        ["leftshin"] = HumanoidBone.LeftLowerLeg,
        ["leftcalf"] = HumanoidBone.LeftLowerLeg,
        ["shinl"] = HumanoidBone.LeftLowerLeg,
        ["lowerlegl"] = HumanoidBone.LeftLowerLeg,
        ["lshin"] = HumanoidBone.LeftLowerLeg,
        ["lleg"] = HumanoidBone.LeftLowerLeg,
        ["llowerleg"] = HumanoidBone.LeftLowerLeg,
        ["ltibia"] = HumanoidBone.LeftLowerLeg,
        ["lknee"] = HumanoidBone.LeftLowerLeg,

        ["leftfoot"] = HumanoidBone.LeftFoot,
        ["footl"] = HumanoidBone.LeftFoot,
        ["lfoot"] = HumanoidBone.LeftFoot,
        ["leftankle"] = HumanoidBone.LeftFoot,
        ["lankle"] = HumanoidBone.LeftFoot,

        ["lefttoes"] = HumanoidBone.LeftToes,
        ["lefttoebase"] = HumanoidBone.LeftToes,
        ["toel"] = HumanoidBone.LeftToes,
        ["toesl"] = HumanoidBone.LeftToes,
        ["ltoe"] = HumanoidBone.LeftToes,
        ["ltoes"] = HumanoidBone.LeftToes,
        ["ltoebase"] = HumanoidBone.LeftToes,

        ["rightupperleg"] = HumanoidBone.RightUpperLeg,
        ["rightupleg"] = HumanoidBone.RightUpperLeg,
        ["rightthigh"] = HumanoidBone.RightUpperLeg,
        ["thighr"] = HumanoidBone.RightUpperLeg,
        ["upperlegr"] = HumanoidBone.RightUpperLeg,
        ["rthigh"] = HumanoidBone.RightUpperLeg,
        ["rupleg"] = HumanoidBone.RightUpperLeg,
        ["rupperleg"] = HumanoidBone.RightUpperLeg,
        ["rfemur"] = HumanoidBone.RightUpperLeg,
        ["rhipjoint"] = HumanoidBone.RightUpperLeg,

        ["rightlowerleg"] = HumanoidBone.RightLowerLeg,
        ["rightleg"] = HumanoidBone.RightLowerLeg,
        ["rightshin"] = HumanoidBone.RightLowerLeg,
        ["rightcalf"] = HumanoidBone.RightLowerLeg,
        ["shinr"] = HumanoidBone.RightLowerLeg,
        ["lowerlegr"] = HumanoidBone.RightLowerLeg,
        ["rshin"] = HumanoidBone.RightLowerLeg,
        ["rleg"] = HumanoidBone.RightLowerLeg,
        ["rlowerleg"] = HumanoidBone.RightLowerLeg,
        ["rtibia"] = HumanoidBone.RightLowerLeg,
        ["rknee"] = HumanoidBone.RightLowerLeg,

        ["rightfoot"] = HumanoidBone.RightFoot,
        ["footr"] = HumanoidBone.RightFoot,
        ["rfoot"] = HumanoidBone.RightFoot,
        ["rightankle"] = HumanoidBone.RightFoot,
        ["rankle"] = HumanoidBone.RightFoot,

        ["righttoes"] = HumanoidBone.RightToes,
        ["righttoebase"] = HumanoidBone.RightToes,
        ["toer"] = HumanoidBone.RightToes,
        ["toesr"] = HumanoidBone.RightToes,
        ["rtoe"] = HumanoidBone.RightToes,
        ["rtoes"] = HumanoidBone.RightToes,
        ["rtoebase"] = HumanoidBone.RightToes,

        // --- Left Fingers (Godot SkeletonProfileHumanoid, VRM, Mixamo, Blender Rigify) ---
        ["leftthumbmetacarpal"] = HumanoidBone.LeftThumbMetacarpal,
        ["leftthumb1"] = HumanoidBone.LeftThumbMetacarpal,
        ["lefthandthumb1"] = HumanoidBone.LeftThumbMetacarpal,
        ["thumb01l"] = HumanoidBone.LeftThumbMetacarpal,
        ["thumb1l"] = HumanoidBone.LeftThumbMetacarpal,

        ["leftthumbproximal"] = HumanoidBone.LeftThumbProximal,
        ["leftthumb2"] = HumanoidBone.LeftThumbProximal,
        ["lefthandthumb2"] = HumanoidBone.LeftThumbProximal,
        ["thumb02l"] = HumanoidBone.LeftThumbProximal,
        ["thumb2l"] = HumanoidBone.LeftThumbProximal,

        ["leftthumbdistal"] = HumanoidBone.LeftThumbDistal,
        ["leftthumb3"] = HumanoidBone.LeftThumbDistal,
        ["lefthandthumb3"] = HumanoidBone.LeftThumbDistal,
        ["thumb03l"] = HumanoidBone.LeftThumbDistal,
        ["thumb3l"] = HumanoidBone.LeftThumbDistal,

        ["leftindexproximal"] = HumanoidBone.LeftIndexProximal,
        ["leftindex1"] = HumanoidBone.LeftIndexProximal,
        ["lefthandindex1"] = HumanoidBone.LeftIndexProximal,
        ["findex01l"] = HumanoidBone.LeftIndexProximal,
        ["index01l"] = HumanoidBone.LeftIndexProximal,
        ["index1l"] = HumanoidBone.LeftIndexProximal,

        ["leftindexintermediate"] = HumanoidBone.LeftIndexIntermediate,
        ["leftindex2"] = HumanoidBone.LeftIndexIntermediate,
        ["lefthandindex2"] = HumanoidBone.LeftIndexIntermediate,
        ["findex02l"] = HumanoidBone.LeftIndexIntermediate,
        ["index02l"] = HumanoidBone.LeftIndexIntermediate,
        ["index2l"] = HumanoidBone.LeftIndexIntermediate,

        ["leftindexdistal"] = HumanoidBone.LeftIndexDistal,
        ["leftindex3"] = HumanoidBone.LeftIndexDistal,
        ["lefthandindex3"] = HumanoidBone.LeftIndexDistal,
        ["findex03l"] = HumanoidBone.LeftIndexDistal,
        ["index03l"] = HumanoidBone.LeftIndexDistal,
        ["index3l"] = HumanoidBone.LeftIndexDistal,

        ["leftmiddleproximal"] = HumanoidBone.LeftMiddleProximal,
        ["leftmiddle1"] = HumanoidBone.LeftMiddleProximal,
        ["lefthandmiddle1"] = HumanoidBone.LeftMiddleProximal,
        ["fmiddle01l"] = HumanoidBone.LeftMiddleProximal,
        ["middle01l"] = HumanoidBone.LeftMiddleProximal,
        ["middle1l"] = HumanoidBone.LeftMiddleProximal,

        ["leftmiddleintermediate"] = HumanoidBone.LeftMiddleIntermediate,
        ["leftmiddle2"] = HumanoidBone.LeftMiddleIntermediate,
        ["lefthandmiddle2"] = HumanoidBone.LeftMiddleIntermediate,
        ["fmiddle02l"] = HumanoidBone.LeftMiddleIntermediate,
        ["middle02l"] = HumanoidBone.LeftMiddleIntermediate,
        ["middle2l"] = HumanoidBone.LeftMiddleIntermediate,

        ["leftmiddledistal"] = HumanoidBone.LeftMiddleDistal,
        ["leftmiddle3"] = HumanoidBone.LeftMiddleDistal,
        ["lefthandmiddle3"] = HumanoidBone.LeftMiddleDistal,
        ["fmiddle03l"] = HumanoidBone.LeftMiddleDistal,
        ["middle03l"] = HumanoidBone.LeftMiddleDistal,
        ["middle3l"] = HumanoidBone.LeftMiddleDistal,

        ["leftringproximal"] = HumanoidBone.LeftRingProximal,
        ["leftring1"] = HumanoidBone.LeftRingProximal,
        ["lefthandring1"] = HumanoidBone.LeftRingProximal,
        ["fring01l"] = HumanoidBone.LeftRingProximal,
        ["ring01l"] = HumanoidBone.LeftRingProximal,
        ["ring1l"] = HumanoidBone.LeftRingProximal,

        ["leftringintermediate"] = HumanoidBone.LeftRingIntermediate,
        ["leftring2"] = HumanoidBone.LeftRingIntermediate,
        ["lefthandring2"] = HumanoidBone.LeftRingIntermediate,
        ["fring02l"] = HumanoidBone.LeftRingIntermediate,
        ["ring02l"] = HumanoidBone.LeftRingIntermediate,
        ["ring2l"] = HumanoidBone.LeftRingIntermediate,

        ["leftringdistal"] = HumanoidBone.LeftRingDistal,
        ["leftring3"] = HumanoidBone.LeftRingDistal,
        ["lefthandring3"] = HumanoidBone.LeftRingDistal,
        ["fring03l"] = HumanoidBone.LeftRingDistal,
        ["ring03l"] = HumanoidBone.LeftRingDistal,
        ["ring3l"] = HumanoidBone.LeftRingDistal,

        ["leftlittleproximal"] = HumanoidBone.LeftLittleProximal,
        ["leftlittle1"] = HumanoidBone.LeftLittleProximal,
        ["leftpinky1"] = HumanoidBone.LeftLittleProximal,
        ["lefthandpinky1"] = HumanoidBone.LeftLittleProximal,
        ["fpinky01l"] = HumanoidBone.LeftLittleProximal,
        ["pinky01l"] = HumanoidBone.LeftLittleProximal,
        ["pinky1l"] = HumanoidBone.LeftLittleProximal,
        ["little01l"] = HumanoidBone.LeftLittleProximal,
        ["little1l"] = HumanoidBone.LeftLittleProximal,

        ["leftlittleintermediate"] = HumanoidBone.LeftLittleIntermediate,
        ["leftlittle2"] = HumanoidBone.LeftLittleIntermediate,
        ["leftpinky2"] = HumanoidBone.LeftLittleIntermediate,
        ["lefthandpinky2"] = HumanoidBone.LeftLittleIntermediate,
        ["fpinky02l"] = HumanoidBone.LeftLittleIntermediate,
        ["pinky02l"] = HumanoidBone.LeftLittleIntermediate,
        ["pinky2l"] = HumanoidBone.LeftLittleIntermediate,
        ["little02l"] = HumanoidBone.LeftLittleIntermediate,
        ["little2l"] = HumanoidBone.LeftLittleIntermediate,

        ["leftlittledistal"] = HumanoidBone.LeftLittleDistal,
        ["leftlittle3"] = HumanoidBone.LeftLittleDistal,
        ["leftpinky3"] = HumanoidBone.LeftLittleDistal,
        ["lefthandpinky3"] = HumanoidBone.LeftLittleDistal,
        ["fpinky03l"] = HumanoidBone.LeftLittleDistal,
        ["pinky03l"] = HumanoidBone.LeftLittleDistal,
        ["pinky3l"] = HumanoidBone.LeftLittleDistal,
        ["little03l"] = HumanoidBone.LeftLittleDistal,
        ["little3l"] = HumanoidBone.LeftLittleDistal,

        // --- Right Fingers (Godot SkeletonProfileHumanoid, VRM, Mixamo, Blender Rigify) ---
        ["rightthumbmetacarpal"] = HumanoidBone.RightThumbMetacarpal,
        ["rightthumb1"] = HumanoidBone.RightThumbMetacarpal,
        ["righthandthumb1"] = HumanoidBone.RightThumbMetacarpal,
        ["thumb01r"] = HumanoidBone.RightThumbMetacarpal,
        ["thumb1r"] = HumanoidBone.RightThumbMetacarpal,

        ["rightthumbproximal"] = HumanoidBone.RightThumbProximal,
        ["rightthumb2"] = HumanoidBone.RightThumbProximal,
        ["righthandthumb2"] = HumanoidBone.RightThumbProximal,
        ["thumb02r"] = HumanoidBone.RightThumbProximal,
        ["thumb2r"] = HumanoidBone.RightThumbProximal,

        ["rightthumbdistal"] = HumanoidBone.RightThumbDistal,
        ["rightthumb3"] = HumanoidBone.RightThumbDistal,
        ["righthandthumb3"] = HumanoidBone.RightThumbDistal,
        ["thumb03r"] = HumanoidBone.RightThumbDistal,
        ["thumb3r"] = HumanoidBone.RightThumbDistal,

        ["rightindexproximal"] = HumanoidBone.RightIndexProximal,
        ["rightindex1"] = HumanoidBone.RightIndexProximal,
        ["righthandindex1"] = HumanoidBone.RightIndexProximal,
        ["findex01r"] = HumanoidBone.RightIndexProximal,
        ["index01r"] = HumanoidBone.RightIndexProximal,
        ["index1r"] = HumanoidBone.RightIndexProximal,

        ["rightindexintermediate"] = HumanoidBone.RightIndexIntermediate,
        ["rightindex2"] = HumanoidBone.RightIndexIntermediate,
        ["righthandindex2"] = HumanoidBone.RightIndexIntermediate,
        ["findex02r"] = HumanoidBone.RightIndexIntermediate,
        ["index02r"] = HumanoidBone.RightIndexIntermediate,
        ["index2r"] = HumanoidBone.RightIndexIntermediate,

        ["rightindexdistal"] = HumanoidBone.RightIndexDistal,
        ["rightindex3"] = HumanoidBone.RightIndexDistal,
        ["righthandindex3"] = HumanoidBone.RightIndexDistal,
        ["findex03r"] = HumanoidBone.RightIndexDistal,
        ["index03r"] = HumanoidBone.RightIndexDistal,
        ["index3r"] = HumanoidBone.RightIndexDistal,

        ["rightmiddleproximal"] = HumanoidBone.RightMiddleProximal,
        ["rightmiddle1"] = HumanoidBone.RightMiddleProximal,
        ["righthandmiddle1"] = HumanoidBone.RightMiddleProximal,
        ["fmiddle01r"] = HumanoidBone.RightMiddleProximal,
        ["middle01r"] = HumanoidBone.RightMiddleProximal,
        ["middle1r"] = HumanoidBone.RightMiddleProximal,

        ["rightmiddleintermediate"] = HumanoidBone.RightMiddleIntermediate,
        ["rightmiddle2"] = HumanoidBone.RightMiddleIntermediate,
        ["righthandmiddle2"] = HumanoidBone.RightMiddleIntermediate,
        ["fmiddle02r"] = HumanoidBone.RightMiddleIntermediate,
        ["middle02r"] = HumanoidBone.RightMiddleIntermediate,
        ["middle2r"] = HumanoidBone.RightMiddleIntermediate,

        ["rightmiddledistal"] = HumanoidBone.RightMiddleDistal,
        ["rightmiddle3"] = HumanoidBone.RightMiddleDistal,
        ["righthandmiddle3"] = HumanoidBone.RightMiddleDistal,
        ["fmiddle03r"] = HumanoidBone.RightMiddleDistal,
        ["middle03r"] = HumanoidBone.RightMiddleDistal,
        ["middle3r"] = HumanoidBone.RightMiddleDistal,

        ["rightringproximal"] = HumanoidBone.RightRingProximal,
        ["rightring1"] = HumanoidBone.RightRingProximal,
        ["righthandring1"] = HumanoidBone.RightRingProximal,
        ["fring01r"] = HumanoidBone.RightRingProximal,
        ["ring01r"] = HumanoidBone.RightRingProximal,
        ["ring1r"] = HumanoidBone.RightRingProximal,

        ["rightringintermediate"] = HumanoidBone.RightRingIntermediate,
        ["rightring2"] = HumanoidBone.RightRingIntermediate,
        ["righthandring2"] = HumanoidBone.RightRingIntermediate,
        ["fring02r"] = HumanoidBone.RightRingIntermediate,
        ["ring02r"] = HumanoidBone.RightRingIntermediate,
        ["ring2r"] = HumanoidBone.RightRingIntermediate,

        ["rightringdistal"] = HumanoidBone.RightRingDistal,
        ["rightring3"] = HumanoidBone.RightRingDistal,
        ["righthandring3"] = HumanoidBone.RightRingDistal,
        ["fring03r"] = HumanoidBone.RightRingDistal,
        ["ring03r"] = HumanoidBone.RightRingDistal,
        ["ring3r"] = HumanoidBone.RightRingDistal,

        ["rightlittleproximal"] = HumanoidBone.RightLittleProximal,
        ["rightlittle1"] = HumanoidBone.RightLittleProximal,
        ["rightpinky1"] = HumanoidBone.RightLittleProximal,
        ["righthandpinky1"] = HumanoidBone.RightLittleProximal,
        ["fpinky01r"] = HumanoidBone.RightLittleProximal,
        ["pinky01r"] = HumanoidBone.RightLittleProximal,
        ["pinky1r"] = HumanoidBone.RightLittleProximal,
        ["little01r"] = HumanoidBone.RightLittleProximal,
        ["little1r"] = HumanoidBone.RightLittleProximal,

        ["rightlittleintermediate"] = HumanoidBone.RightLittleIntermediate,
        ["rightlittle2"] = HumanoidBone.RightLittleIntermediate,
        ["rightpinky2"] = HumanoidBone.RightLittleIntermediate,
        ["righthandpinky2"] = HumanoidBone.RightLittleIntermediate,
        ["fpinky02r"] = HumanoidBone.RightLittleIntermediate,
        ["pinky02r"] = HumanoidBone.RightLittleIntermediate,
        ["pinky2r"] = HumanoidBone.RightLittleIntermediate,
        ["little02r"] = HumanoidBone.RightLittleIntermediate,
        ["little2r"] = HumanoidBone.RightLittleIntermediate,

        ["rightlittledistal"] = HumanoidBone.RightLittleDistal,
        ["rightlittle3"] = HumanoidBone.RightLittleDistal,
        ["rightpinky3"] = HumanoidBone.RightLittleDistal,
        ["righthandpinky3"] = HumanoidBone.RightLittleDistal,
        ["fpinky03r"] = HumanoidBone.RightLittleDistal,
        ["pinky03r"] = HumanoidBone.RightLittleDistal,
        ["pinky3r"] = HumanoidBone.RightLittleDistal,
        ["little03r"] = HumanoidBone.RightLittleDistal,
        ["little3r"] = HumanoidBone.RightLittleDistal,

        // --- MMD (MikuMikuDance) Japanese & English Bone Aliases (Blender mmd_tools / PMX) ---
        ["全ての親"] = HumanoidBone.Root,
        ["センター"] = HumanoidBone.Hips,
        ["下半身"] = HumanoidBone.Hips,
        ["center"] = HumanoidBone.Hips,
        ["lowerbody"] = HumanoidBone.Hips,
        ["上半身"] = HumanoidBone.Spine,
        ["upperbody"] = HumanoidBone.Spine,
        ["上半身2"] = HumanoidBone.Chest,
        ["upperbody2"] = HumanoidBone.Chest,
        ["上半身3"] = HumanoidBone.UpperChest,
        ["首"] = HumanoidBone.Neck,
        ["頭"] = HumanoidBone.Head,

        ["左肩"] = HumanoidBone.LeftShoulder,
        ["左腕"] = HumanoidBone.LeftUpperArm,
        ["左ひじ"] = HumanoidBone.LeftLowerArm,
        ["左肘"] = HumanoidBone.LeftLowerArm,
        ["elbowl"] = HumanoidBone.LeftLowerArm,
        ["左手首"] = HumanoidBone.LeftHand,
        ["wristl"] = HumanoidBone.LeftHand,

        ["右肩"] = HumanoidBone.RightShoulder,
        ["右腕"] = HumanoidBone.RightUpperArm,
        ["右ひじ"] = HumanoidBone.RightLowerArm,
        ["右肘"] = HumanoidBone.RightLowerArm,
        ["elbowr"] = HumanoidBone.RightLowerArm,
        ["右手首"] = HumanoidBone.RightHand,
        ["wristr"] = HumanoidBone.RightHand,

        ["左足"] = HumanoidBone.LeftUpperLeg,
        ["legl"] = HumanoidBone.LeftUpperLeg,
        ["左ひざ"] = HumanoidBone.LeftLowerLeg,
        ["左膝"] = HumanoidBone.LeftLowerLeg,
        ["kneel"] = HumanoidBone.LeftLowerLeg,
        ["左足首"] = HumanoidBone.LeftFoot,
        ["anklel"] = HumanoidBone.LeftFoot,
        ["左つま先"] = HumanoidBone.LeftToes,
        ["左足先ex"] = HumanoidBone.LeftToes,

        ["右足"] = HumanoidBone.RightUpperLeg,
        ["legr"] = HumanoidBone.RightUpperLeg,

        // --- Monolith Soft / Xenoblade (JD_* / JU_*) Humanoid Bone Aliases ---
        ["jdhip"] = HumanoidBone.Hips,
        ["juspa"] = HumanoidBone.Spine,
        ["juspb"] = HumanoidBone.Chest,
        ["juspc"] = HumanoidBone.UpperChest,
        ["juneck"] = HumanoidBone.Neck,
        ["juhead"] = HumanoidBone.Head,

        ["jusholl"] = HumanoidBone.LeftShoulder,
        ["juarml"] = HumanoidBone.LeftUpperArm,
        ["juelbl"] = HumanoidBone.LeftLowerArm,
        ["juhandl"] = HumanoidBone.LeftHand,

        ["jusholr"] = HumanoidBone.RightShoulder,
        ["juarmr"] = HumanoidBone.RightUpperArm,
        ["juelbr"] = HumanoidBone.RightLowerArm,
        ["juhandr"] = HumanoidBone.RightHand,

        ["jdtgl"] = HumanoidBone.LeftUpperLeg,
        ["jdlegl"] = HumanoidBone.LeftLowerLeg,
        ["jdfootl"] = HumanoidBone.LeftFoot,
        ["jdtoel"] = HumanoidBone.LeftToes,

        ["jdtgr"] = HumanoidBone.RightUpperLeg,
        ["jdlegr"] = HumanoidBone.RightLowerLeg,
        ["jdfootr"] = HumanoidBone.RightFoot,
        ["jdtoer"] = HumanoidBone.RightToes,

        ["juthmbal"] = HumanoidBone.LeftThumbProximal,
        ["juthmbbl"] = HumanoidBone.LeftThumbDistal,
        ["juindeal"] = HumanoidBone.LeftIndexProximal,
        ["juindebl"] = HumanoidBone.LeftIndexIntermediate,
        ["jumiddal"] = HumanoidBone.LeftMiddleProximal,
        ["jumiddbl"] = HumanoidBone.LeftMiddleIntermediate,
        ["juringal"] = HumanoidBone.LeftRingProximal,
        ["juringbl"] = HumanoidBone.LeftRingIntermediate,
        ["julittal"] = HumanoidBone.LeftLittleProximal,
        ["julittbl"] = HumanoidBone.LeftLittleIntermediate,

        ["juthmbar"] = HumanoidBone.RightThumbProximal,
        ["juthmbbr"] = HumanoidBone.RightThumbDistal,
        ["juindear"] = HumanoidBone.RightIndexProximal,
        ["juindebr"] = HumanoidBone.RightIndexIntermediate,
        ["jumiddar"] = HumanoidBone.RightMiddleProximal,
        ["jumiddbr"] = HumanoidBone.RightMiddleIntermediate,
        ["juringar"] = HumanoidBone.RightRingProximal,
        ["juringbr"] = HumanoidBone.RightRingIntermediate,
        ["julittar"] = HumanoidBone.RightLittleProximal,
        ["julittbr"] = HumanoidBone.RightLittleIntermediate,
        ["右ひざ"] = HumanoidBone.RightLowerLeg,
        ["右膝"] = HumanoidBone.RightLowerLeg,
        ["kneer"] = HumanoidBone.RightLowerLeg,
        ["右足首"] = HumanoidBone.RightFoot,
        ["ankler"] = HumanoidBone.RightFoot,
        ["右つま先"] = HumanoidBone.RightToes,
        ["右足先ex"] = HumanoidBone.RightToes,

        // MMD Left Fingers (full-width digits normalized to ASCII 0-3 in TryMatchBoneName)
        ["左親指0"] = HumanoidBone.LeftThumbMetacarpal,
        ["左親指1"] = HumanoidBone.LeftThumbProximal,
        ["左親指2"] = HumanoidBone.LeftThumbDistal,
        ["左人指1"] = HumanoidBone.LeftIndexProximal,
        ["左人差指1"] = HumanoidBone.LeftIndexProximal,
        ["左人指2"] = HumanoidBone.LeftIndexIntermediate,
        ["左人差指2"] = HumanoidBone.LeftIndexIntermediate,
        ["左人指3"] = HumanoidBone.LeftIndexDistal,
        ["左人差指3"] = HumanoidBone.LeftIndexDistal,
        ["左中指1"] = HumanoidBone.LeftMiddleProximal,
        ["左中指2"] = HumanoidBone.LeftMiddleIntermediate,
        ["左中指3"] = HumanoidBone.LeftMiddleDistal,
        ["左薬指1"] = HumanoidBone.LeftRingProximal,
        ["左薬指2"] = HumanoidBone.LeftRingIntermediate,
        ["左薬指3"] = HumanoidBone.LeftRingDistal,
        ["左小指1"] = HumanoidBone.LeftLittleProximal,
        ["左小指2"] = HumanoidBone.LeftLittleIntermediate,
        ["左小指3"] = HumanoidBone.LeftLittleDistal,

        // MMD Right Fingers
        ["右親指0"] = HumanoidBone.RightThumbMetacarpal,
        ["右親指1"] = HumanoidBone.RightThumbProximal,
        ["右親指2"] = HumanoidBone.RightThumbDistal,
        ["右人指1"] = HumanoidBone.RightIndexProximal,
        ["右人差指1"] = HumanoidBone.RightIndexProximal,
        ["右人指2"] = HumanoidBone.RightIndexIntermediate,
        ["右人差指2"] = HumanoidBone.RightIndexIntermediate,
        ["右人指3"] = HumanoidBone.RightIndexDistal,
        ["右人差指3"] = HumanoidBone.RightIndexDistal,
        ["右中指1"] = HumanoidBone.RightMiddleProximal,
        ["右中指2"] = HumanoidBone.RightMiddleIntermediate,
        ["右中指3"] = HumanoidBone.RightMiddleDistal,
        ["右薬指1"] = HumanoidBone.RightRingProximal,
        ["右薬指2"] = HumanoidBone.RightRingIntermediate,
        ["右薬指3"] = HumanoidBone.RightRingDistal,
        ["右小指1"] = HumanoidBone.RightLittleProximal,
        ["右小指2"] = HumanoidBone.RightLittleIntermediate,
        ["右小指3"] = HumanoidBone.RightLittleDistal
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
        HumanoidBone.LeftThumbMetacarpal => HumanoidBone.RightThumbMetacarpal,
        HumanoidBone.RightThumbMetacarpal => HumanoidBone.LeftThumbMetacarpal,
        HumanoidBone.LeftThumbProximal => HumanoidBone.RightThumbProximal,
        HumanoidBone.RightThumbProximal => HumanoidBone.LeftThumbProximal,
        HumanoidBone.LeftThumbDistal => HumanoidBone.RightThumbDistal,
        HumanoidBone.RightThumbDistal => HumanoidBone.LeftThumbDistal,
        HumanoidBone.LeftIndexProximal => HumanoidBone.RightIndexProximal,
        HumanoidBone.RightIndexProximal => HumanoidBone.LeftIndexProximal,
        HumanoidBone.LeftIndexIntermediate => HumanoidBone.RightIndexIntermediate,
        HumanoidBone.RightIndexIntermediate => HumanoidBone.LeftIndexIntermediate,
        HumanoidBone.LeftIndexDistal => HumanoidBone.RightIndexDistal,
        HumanoidBone.RightIndexDistal => HumanoidBone.LeftIndexDistal,
        HumanoidBone.LeftMiddleProximal => HumanoidBone.RightMiddleProximal,
        HumanoidBone.RightMiddleProximal => HumanoidBone.LeftMiddleProximal,
        HumanoidBone.LeftMiddleIntermediate => HumanoidBone.RightMiddleIntermediate,
        HumanoidBone.RightMiddleIntermediate => HumanoidBone.LeftMiddleIntermediate,
        HumanoidBone.LeftMiddleDistal => HumanoidBone.RightMiddleDistal,
        HumanoidBone.RightMiddleDistal => HumanoidBone.LeftMiddleDistal,
        HumanoidBone.LeftRingProximal => HumanoidBone.RightRingProximal,
        HumanoidBone.RightRingProximal => HumanoidBone.LeftRingProximal,
        HumanoidBone.LeftRingIntermediate => HumanoidBone.RightRingIntermediate,
        HumanoidBone.RightRingIntermediate => HumanoidBone.LeftRingIntermediate,
        HumanoidBone.LeftRingDistal => HumanoidBone.RightRingDistal,
        HumanoidBone.RightRingDistal => HumanoidBone.LeftRingDistal,
        HumanoidBone.LeftLittleProximal => HumanoidBone.RightLittleProximal,
        HumanoidBone.RightLittleProximal => HumanoidBone.LeftLittleProximal,
        HumanoidBone.LeftLittleIntermediate => HumanoidBone.RightLittleIntermediate,
        HumanoidBone.RightLittleIntermediate => HumanoidBone.LeftLittleIntermediate,
        HumanoidBone.LeftLittleDistal => HumanoidBone.RightLittleDistal,
        HumanoidBone.RightLittleDistal => HumanoidBone.LeftLittleDistal,
        _ => bone
    };

    /// <summary>
    /// Attempts to swap common left/right naming conventions on an unmapped extra bone name
    /// (e.g., <c>ToeBig.L</c> &lt;-&gt; <c>ToeBig.R</c>, <c>Wing_L</c> &lt;-&gt; <c>Wing_R</c>, <c>LeftEar</c> &lt;-&gt; <c>RightEar</c>).
    /// </summary>
    public static bool TryMirrorRawBoneName(string rawBoneName, out string mirrored)
    {
        if (string.IsNullOrWhiteSpace(rawBoneName))
        {
            mirrored = rawBoneName;
            return false;
        }

        (string Left, string Right)[] pairs =
        [
            (".L", ".R"), (".l", ".r"),
            ("_L", "_R"), ("_l", "_r"),
            ("-L", "-R"), ("-l", "-r"),
            ("Left", "Right"), ("left", "right"), ("LEFT", "RIGHT")
        ];

        foreach (var (left, right) in pairs)
        {
            if (rawBoneName.EndsWith(left, StringComparison.Ordinal))
            {
                mirrored = rawBoneName[..^left.Length] + right;
                return true;
            }

            if (rawBoneName.EndsWith(right, StringComparison.Ordinal))
            {
                mirrored = rawBoneName[..^right.Length] + left;
                return true;
            }
        }

        foreach (var (left, right) in new (string, string)[] { ("Left", "Right"), ("left", "right"), ("LEFT", "RIGHT") })
        {
            if (rawBoneName.Contains(left, StringComparison.Ordinal))
            {
                mirrored = rawBoneName.Replace(left, right, StringComparison.Ordinal);
                return true;
            }

            if (rawBoneName.Contains(right, StringComparison.Ordinal))
            {
                mirrored = rawBoneName.Replace(right, left, StringComparison.Ordinal);
                return true;
            }
        }

        mirrored = rawBoneName;
        return false;
    }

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

        // Remove separators (spaces, underscores, dots, hyphens, colons) and normalize full-width digits for canonical lookup.
        Span<char> buffer = stackalloc char[cleaned.Length];
        var len = 0;
        foreach (var ch in cleaned)
        {
            if (ch is >= '\uFF10' and <= '\uFF19')
                buffer[len++] = (char)('0' + (ch - '\uFF10'));
            else if (char.IsLetterOrDigit(ch))
                buffer[len++] = ch;
        }

        var key = new string(buffer[..len]);
        return AliasTable.TryGetValue(key, out bone);
    }

    /// <summary>
    /// Sentinel value stored in a user bone-mapping override dictionary to explicitly clear an
    /// auto-detected bone assignment without mapping it to another skeleton bone.
    /// </summary>
    public const string UnmappedBoneSentinel = "";

    /// <summary>
    /// Builds a validated <see cref="RigBoneMapping"/> from a list of raw skeleton bone names,
    /// applying optional authoritative overrides (such as VRM <c>humanoid.humanBones</c>) and
    /// highest-priority user remapping overrides (<paramref name="userOverrides"/>) before falling
    /// back to heuristic alias matching for any remaining bones.
    /// </summary>
    public static RigBoneMapping BuildMapping(
        string characterName,
        string sourcePath,
        string formatName,
        IEnumerable<string> skeletonBoneNames,
        IReadOnlyDictionary<HumanoidBone, string>? authoritativeOverrides = null,
        IReadOnlyDictionary<HumanoidBone, string>? userOverrides = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(characterName);
        ArgumentNullException.ThrowIfNull(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(formatName);
        ArgumentNullException.ThrowIfNull(skeletonBoneNames);

        var allBones = skeletonBoneNames.ToArray();
        var skeletonBoneLookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawBone in allBones)
        {
            if (!string.IsNullOrWhiteSpace(rawBone) && !skeletonBoneLookup.ContainsKey(rawBone))
                skeletonBoneLookup[rawBone] = rawBone;
        }

        var mapped = new Dictionary<HumanoidBone, string>();
        var explicitlyUnmapped = new HashSet<HumanoidBone>();
        var userClaimedSkeletonBones = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. User overrides take highest precedence (including explicit unmap via empty string).
        if (userOverrides is not null)
        {
            foreach (var (canonical, declaredBoneName) in userOverrides)
            {
                if (string.IsNullOrWhiteSpace(declaredBoneName))
                {
                    explicitlyUnmapped.Add(canonical);
                    continue;
                }

                if (skeletonBoneLookup.TryGetValue(declaredBoneName.Trim(), out var exactSkeletonName))
                {
                    mapped[canonical] = exactSkeletonName;
                    userClaimedSkeletonBones.Add(exactSkeletonName);
                }
            }
        }

        // 2. Format-authoritative overrides (e.g., VRM humanBones, MMD English fallback) fill remaining slots.
        if (authoritativeOverrides is not null)
        {
            foreach (var (canonical, declaredBoneName) in authoritativeOverrides)
            {
                if (explicitlyUnmapped.Contains(canonical) || mapped.ContainsKey(canonical))
                    continue;
                if (string.IsNullOrWhiteSpace(declaredBoneName))
                    continue;

                if (skeletonBoneLookup.TryGetValue(declaredBoneName, out var exactSkeletonName) &&
                    !userClaimedSkeletonBones.Contains(exactSkeletonName))
                {
                    mapped[canonical] = exactSkeletonName;
                }
            }
        }

        // 3. Heuristic alias matching fills any remaining slots (skipping user-overridden slots and user-claimed raw bones).
        foreach (var rawBone in allBones)
        {
            if (userClaimedSkeletonBones.Contains(rawBone))
                continue;

            if (TryMatchBoneName(rawBone, out var canonical))
            {
                if (explicitlyUnmapped.Contains(canonical))
                    continue;
                if (userOverrides is not null && userOverrides.ContainsKey(canonical))
                    continue;
                if (authoritativeOverrides is not null && authoritativeOverrides.ContainsKey(canonical) && mapped.ContainsKey(canonical))
                    continue;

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

    RigBoneMapping InspectRig(
        string filePath,
        IReadOnlyDictionary<HumanoidBone, string>? boneMappingOverrides)
        => InspectRig(filePath);
}
