using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ModularRender.Core.Abstractions;

namespace ModularRender.Core.Rigging;

/// <summary>
/// Anatomical UI grouping for the Visual Bone Remapper.
/// </summary>
public enum BoneRemapperCategory
{
    CoreTorso,
    LeftArm,
    RightArm,
    LeftLeg,
    RightLeg,
    LeftFingers,
    RightFingers
}

/// <summary>
/// Metadata describing a canonical <see cref="HumanoidBone"/> slot for UI presentation and
/// interactive humanoid silhouette visualization.
/// </summary>
public sealed record BoneRemapperSlotInfo(
    HumanoidBone Bone,
    BoneRemapperCategory Category,
    bool IsRequired,
    float? SilhouetteX = null,
    float? SilhouetteY = null);

/// <summary>
/// Ranked skeleton bone candidate suggested for an unmapped or non-standard <see cref="HumanoidBone"/>.
/// </summary>
public sealed record BoneCandidateSuggestion(
    string SkeletonBoneName,
    float Confidence,
    string Reason);

/// <summary>
/// Duplicate assignment conflict where multiple canonical humanoid bones point to the same skeleton bone.
/// </summary>
public sealed record BoneMappingConflict(
    string SkeletonBoneName,
    IReadOnlyList<HumanoidBone> AssignedBones);

/// <summary>
/// Validation report for a bone mapping with user overrides applied.
/// </summary>
public sealed record BoneMappingValidationResult(
    bool IsValidHumanoid,
    IReadOnlyList<HumanoidBone> MissingRequiredBones,
    IReadOnlyList<BoneMappingConflict> DuplicateAssignments,
    IReadOnlyList<HumanoidBone> MissingTargetBones)
{
    public bool HasWarnings => DuplicateAssignments.Count > 0 || MissingTargetBones.Count > 0 || !IsValidHumanoid;
}

/// <summary>
/// Pure-C# bone remapping analysis, fuzzy candidate suggestion, L&lt;-&gt;R mirroring,
/// validation, and fingerprinting utilities for non-standard glTF, FBX, VRM, and MMD rigs.
/// </summary>
public static class BoneRemapperAnalyzer
{
    private static readonly HashSet<HumanoidBone> RequiredSet = new(HumanoidBoneMap.RequiredCoreBones);

    private static readonly BoneRemapperSlotInfo[] AllSlotsCache = BuildAllSlots();

    public static IReadOnlyList<BoneRemapperSlotInfo> AllSlots => AllSlotsCache;

    public static IReadOnlyList<BoneRemapperSlotInfo> SilhouetteSlots { get; } =
        AllSlotsCache.Where(s => s.SilhouetteX.HasValue && s.SilhouetteY.HasValue).ToArray();

    public static BoneRemapperCategory GetCategory(HumanoidBone bone) => bone switch
    {
        HumanoidBone.Root or HumanoidBone.Hips or HumanoidBone.Spine or HumanoidBone.Chest
            or HumanoidBone.UpperChest or HumanoidBone.Neck or HumanoidBone.Head
            => BoneRemapperCategory.CoreTorso,

        HumanoidBone.LeftShoulder or HumanoidBone.LeftUpperArm or HumanoidBone.LeftLowerArm or HumanoidBone.LeftHand
            => BoneRemapperCategory.LeftArm,

        HumanoidBone.RightShoulder or HumanoidBone.RightUpperArm or HumanoidBone.RightLowerArm or HumanoidBone.RightHand
            => BoneRemapperCategory.RightArm,

        HumanoidBone.LeftUpperLeg or HumanoidBone.LeftLowerLeg or HumanoidBone.LeftFoot or HumanoidBone.LeftToes
            => BoneRemapperCategory.LeftLeg,

        HumanoidBone.RightUpperLeg or HumanoidBone.RightLowerLeg or HumanoidBone.RightFoot or HumanoidBone.RightToes
            => BoneRemapperCategory.RightLeg,

        >= HumanoidBone.LeftThumbMetacarpal and <= HumanoidBone.LeftLittleDistal
            => BoneRemapperCategory.LeftFingers,

        _ => BoneRemapperCategory.RightFingers
    };

    /// <summary>
    /// Normalizes an override map by trimming whitespace and returning <see langword="null"/> when empty.
    /// Empty string values are preserved as explicit unmap markers (<see cref="HumanoidBoneMap.UnmappedBoneSentinel"/>).
    /// </summary>
    public static IReadOnlyDictionary<HumanoidBone, string>? NormalizeOverrides(
        IReadOnlyDictionary<HumanoidBone, string>? overrides)
    {
        if (overrides is null || overrides.Count == 0)
            return null;

        var clean = new Dictionary<HumanoidBone, string>(overrides.Count);
        foreach (var (bone, value) in overrides)
        {
            if (value is null)
                continue;

            var trimmed = value.Trim();
            clean[bone] = trimmed;
        }

        return clean.Count == 0 ? null : clean;
    }

    /// <summary>
    /// Computes a deterministic fingerprint string representing <paramref name="overrides"/> for
    /// runtime rig reload and physics cache invalidation.
    /// </summary>
    public static string ComputeOverridesFingerprint(IReadOnlyDictionary<HumanoidBone, string>? overrides)
    {
        if (overrides is null || overrides.Count == 0)
            return string.Empty;

        var sb = new StringBuilder();
        foreach (var kv in overrides.OrderBy(k => (int)k.Key))
        {
            sb.Append((int)kv.Key)
              .Append('=')
              .Append(kv.Value?.Trim() ?? string.Empty)
              .Append(';');
        }

        return sb.ToString();
    }

    /// <summary>
    /// Suggests ranked skeleton bone candidates for <paramref name="target"/> using fuzzy token similarity,
    /// anatomical synonyms, side detection (<c>L</c>/<c>R</c>/<c>Left</c>/<c>Right</c>/<c>左</c>/<c>右</c>),
    /// and phalange index matching.
    /// </summary>
    public static IReadOnlyList<BoneCandidateSuggestion> SuggestCandidates(
        HumanoidBone target,
        IReadOnlyList<string> allSkeletonBones,
        IReadOnlyDictionary<HumanoidBone, string>? currentMapped = null,
        int maxResults = 6)
    {
        ArgumentNullException.ThrowIfNull(allSkeletonBones);
        if (allSkeletonBones.Count == 0 || maxResults <= 0)
            return [];

        var usedBones = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (currentMapped is not null)
        {
            foreach (var (bone, name) in currentMapped)
            {
                if (bone != target && !string.IsNullOrWhiteSpace(name))
                    usedBones.Add(name);
            }
        }

        var expectedSide = GetExpectedSide(target);
        var keywords = GetTargetKeywords(target);
        var fingerIndex = GetFingerSegmentIndex(target);

        var candidates = new List<BoneCandidateSuggestion>();
        foreach (var raw in allSkeletonBones)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            var score = ScoreCandidate(target, raw, expectedSide, keywords, fingerIndex, usedBones.Contains(raw), out var reason);
            if (score >= 0.25f)
                candidates.Add(new BoneCandidateSuggestion(raw, Math.Clamp(score, 0f, 1f), reason));
        }

        return candidates
            .OrderByDescending(c => c.Confidence)
            .ThenBy(c => c.SkeletonBoneName, StringComparer.OrdinalIgnoreCase)
            .Take(maxResults)
            .ToArray();
    }

    /// <summary>
    /// Automatically proposes high-confidence override mappings for currently unmapped bones on
    /// <paramref name="currentMapping"/> without reusing already-assigned skeleton bones.
    /// </summary>
    public static Dictionary<HumanoidBone, string> AutoSuggestMissing(
        RigBoneMapping currentMapping,
        float minConfidence = 0.58f)
    {
        ArgumentNullException.ThrowIfNull(currentMapping);

        var workingMap = new Dictionary<HumanoidBone, string>(currentMapping.MappedBones);
        var proposed = new Dictionary<HumanoidBone, string>();

        // Prioritize required core bones first, then optional limb/torso bones, then fingers.
        var orderedTargets = AllSlotsCache
            .OrderByDescending(s => s.IsRequired)
            .ThenBy(s => s.Category >= BoneRemapperCategory.LeftFingers ? 1 : 0)
            .ThenBy(s => (int)s.Bone);

        foreach (var slot in orderedTargets)
        {
            if (workingMap.ContainsKey(slot.Bone))
                continue;

            var suggestions = SuggestCandidates(slot.Bone, currentMapping.AllSkeletonBones, workingMap, maxResults: 3);
            var best = suggestions.FirstOrDefault(s =>
                s.Confidence >= minConfidence &&
                !workingMap.Values.Contains(s.SkeletonBoneName, StringComparer.OrdinalIgnoreCase));

            if (best is not null)
            {
                workingMap[slot.Bone] = best.SkeletonBoneName;
                proposed[slot.Bone] = best.SkeletonBoneName;
            }
        }

        return proposed;
    }

    /// <summary>
    /// Mirrors mapped left/right bones to their opposite side using skeleton bone naming conventions
    /// (<c>.L</c>/<c>.R</c>, <c>_L</c>/<c>_R</c>, <c>Left</c>/<c>Right</c>, Japanese <c>左</c>/<c>右</c>).
    /// Only fills bones that exist in <paramref name="allSkeletonBones"/> and are not already overridden.
    /// </summary>
    public static Dictionary<HumanoidBone, string> MirrorOverrides(
        IReadOnlyDictionary<HumanoidBone, string> currentEffectiveMapping,
        IReadOnlyDictionary<HumanoidBone, string>? existingOverrides,
        IReadOnlyList<string> allSkeletonBones)
    {
        ArgumentNullException.ThrowIfNull(currentEffectiveMapping);
        ArgumentNullException.ThrowIfNull(allSkeletonBones);

        var lookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in allSkeletonBones)
        {
            if (!string.IsNullOrWhiteSpace(raw) && !lookup.ContainsKey(raw))
                lookup[raw] = raw;
        }

        var result = existingOverrides is not null
            ? new Dictionary<HumanoidBone, string>(existingOverrides)
            : new Dictionary<HumanoidBone, string>();

        foreach (var (bone, rawName) in currentEffectiveMapping)
        {
            var mirroredBone = HumanoidBoneMap.GetMirroredBone(bone);
            if (mirroredBone == bone || string.IsNullOrWhiteSpace(rawName))
                continue;

            if (result.TryGetValue(mirroredBone, out var existingVal) && !string.IsNullOrWhiteSpace(existingVal))
                continue;

            if (TryFindMirroredSkeletonBone(rawName, lookup, out var mirroredSkeletonName))
                result[mirroredBone] = mirroredSkeletonName;
        }

        return result;
    }

    /// <summary>
    /// Validates <paramref name="effectiveMapping"/> and optional <paramref name="userOverrides"/> for
    /// missing required bones, duplicate skeleton bone assignments, and stale/missing skeleton bone names.
    /// </summary>
    public static BoneMappingValidationResult Validate(
        RigBoneMapping effectiveMapping,
        IReadOnlyDictionary<HumanoidBone, string>? userOverrides = null)
    {
        ArgumentNullException.ThrowIfNull(effectiveMapping);

        var skeletonSet = new HashSet<string>(effectiveMapping.AllSkeletonBones, StringComparer.OrdinalIgnoreCase);

        var bySkeletonBone = new Dictionary<string, List<HumanoidBone>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (canonical, skeletonName) in effectiveMapping.MappedBones)
        {
            if (string.IsNullOrWhiteSpace(skeletonName))
                continue;

            if (!bySkeletonBone.TryGetValue(skeletonName, out var list))
            {
                list = [];
                bySkeletonBone[skeletonName] = list;
            }

            list.Add(canonical);
        }

        var duplicates = bySkeletonBone
            .Where(kv => kv.Value.Count > 1)
            .Select(kv => new BoneMappingConflict(kv.Key, kv.Value.OrderBy(b => (int)b).ToArray()))
            .OrderBy(c => c.SkeletonBoneName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var missingTargets = new List<HumanoidBone>();
        if (userOverrides is not null)
        {
            foreach (var (canonical, targetName) in userOverrides)
            {
                if (!string.IsNullOrWhiteSpace(targetName) && !skeletonSet.Contains(targetName))
                    missingTargets.Add(canonical);
            }
        }

        return new BoneMappingValidationResult(
            IsValidHumanoid: effectiveMapping.IsValidHumanoid,
            MissingRequiredBones: effectiveMapping.UnmappedRequiredBones,
            DuplicateAssignments: duplicates,
            MissingTargetBones: missingTargets.OrderBy(b => (int)b).ToArray());
    }

    private static bool TryFindMirroredSkeletonBone(
        string rawBoneName,
        Dictionary<string, string> skeletonLookup,
        out string mirroredExact)
    {
        if (HumanoidBoneMap.TryMirrorRawBoneName(rawBoneName, out var swapped) &&
            skeletonLookup.TryGetValue(swapped, out mirroredExact!))
        {
            return true;
        }

        // Japanese left/right mirroring (左 <-> 右)
        if (rawBoneName.Contains('左'))
        {
            var jpSwapped = rawBoneName.Replace('左', '右');
            if (skeletonLookup.TryGetValue(jpSwapped, out mirroredExact!))
                return true;
        }
        else if (rawBoneName.Contains('右'))
        {
            var jpSwapped = rawBoneName.Replace('右', '左');
            if (skeletonLookup.TryGetValue(jpSwapped, out mirroredExact!))
                return true;
        }

        // Prefix L_/R_ or L./R. or L-/R- (common in Blender/Maya/Unreal rigs like "L_Arm", "R_Thigh")
        (string L, string R)[] prefixes = [("L_", "R_"), ("l_", "r_"), ("L.", "R."), ("l.", "r."), ("L-", "R-"), ("l-", "r-")];
        foreach (var (l, r) in prefixes)
        {
            if (rawBoneName.StartsWith(l, StringComparison.Ordinal))
            {
                var cand = r + rawBoneName[l.Length..];
                if (skeletonLookup.TryGetValue(cand, out mirroredExact!))
                    return true;
            }
            else if (rawBoneName.StartsWith(r, StringComparison.Ordinal))
            {
                var cand = l + rawBoneName[r.Length..];
                if (skeletonLookup.TryGetValue(cand, out mirroredExact!))
                    return true;
            }
        }

        // Mid-token _L_ / _R_ or .L. / .R.
        (string L, string R)[] infixes = [("_L_", "_R_"), ("_l_", "_r_"), (".L.", ".R."), ("-L-", "-R-")];
        foreach (var (l, r) in infixes)
        {
            if (rawBoneName.Contains(l, StringComparison.Ordinal))
            {
                var cand = rawBoneName.Replace(l, r, StringComparison.Ordinal);
                if (skeletonLookup.TryGetValue(cand, out mirroredExact!))
                    return true;
            }
            else if (rawBoneName.Contains(r, StringComparison.Ordinal))
            {
                var cand = rawBoneName.Replace(r, l, StringComparison.Ordinal);
                if (skeletonLookup.TryGetValue(cand, out mirroredExact!))
                    return true;
            }
        }

        mirroredExact = string.Empty;
        return false;
    }

    private enum BoneSide { Center, Left, Right }

    private static BoneSide GetExpectedSide(HumanoidBone bone)
    {
        var name = bone.ToString();
        if (name.StartsWith("Left", StringComparison.Ordinal))
            return BoneSide.Left;
        if (name.StartsWith("Right", StringComparison.Ordinal))
            return BoneSide.Right;
        return BoneSide.Center;
    }

    private static BoneSide DetectRawSide(string rawName, string[] tokens)
    {
        if (rawName.Contains('左'))
            return BoneSide.Left;
        if (rawBoneHasRightKanji(rawName))
            return BoneSide.Right;

        for (var i = 0; i < tokens.Length; i++)
        {
            var tok = tokens[i];
            if (tok is "l" or "left" or "lt")
                return BoneSide.Left;
            if (tok is "r" or "right" or "rt")
                return BoneSide.Right;
        }

        return BoneSide.Center;
    }

    private static bool rawBoneHasRightKanji(string s) => s.Contains('右');

    private static float ScoreCandidate(
        HumanoidBone target,
        string rawName,
        BoneSide expectedSide,
        (string Keyword, float Weight)[] keywords,
        int? fingerIndex,
        bool alreadyUsed,
        out string reason)
    {
        if (HumanoidBoneMap.TryMatchBoneName(rawName, out var exactMatch) && exactMatch == target)
        {
            reason = "exact alias";
            return alreadyUsed ? 0.85f : 1.0f;
        }

        var tokens = TokenizeBoneName(rawName);
        var rawSide = DetectRawSide(rawName, tokens);

        // Strong penalty for opposite side!
        if (expectedSide != BoneSide.Center && rawSide != BoneSide.Center && rawSide != expectedSide)
        {
            reason = "wrong side";
            return 0f;
        }

        var compact = string.Concat(tokens);
        var score = 0f;
        var matchedKeywords = 0;

        foreach (var (kw, weight) in keywords)
        {
            var tokenExact = tokens.Any(t => string.Equals(t, kw, StringComparison.Ordinal));
            if (tokenExact)
            {
                score += weight;
                matchedKeywords++;
            }
            else if (compact.Contains(kw, StringComparison.Ordinal))
            {
                score += weight * 0.78f;
                matchedKeywords++;
            }
        }

        if (matchedKeywords == 0)
        {
            reason = string.Empty;
            return 0f;
        }

        if (expectedSide != BoneSide.Center)
        {
            if (rawSide == expectedSide)
                score += 0.24f;
            else
                score -= 0.18f; // Unsided bone for a sided slot
        }
        else if (rawSide != BoneSide.Center)
        {
            score -= 0.25f; // Sided bone for a center slot
        }

        if (fingerIndex is int idx)
        {
            var detectedDigit = ExtractTrailingDigit(tokens);
            if (detectedDigit == idx)
                score += 0.22f;
            else if (detectedDigit.HasValue && detectedDigit.Value != idx)
                score -= 0.28f;
        }

        // Penalize helper/twist/end/IK bones slightly so primary deform bones win.
        if (tokens.Any(t => t is "ik" or "end" or "nub" or "twist" or "roll" or "helper" or "ctrl" or "target" or "pole"))
            score -= 0.16f;

        if (alreadyUsed)
            score -= 0.18f;

        reason = rawSide == expectedSide && expectedSide != BoneSide.Center
            ? "keyword + side match"
            : "keyword match";
        return MathF.Max(0f, score);
    }

    private static string[] TokenizeBoneName(string rawName)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();

        for (var i = 0; i < rawName.Length; i++)
        {
            var ch = rawName[i];
            if (ch is >= '\uFF10' and <= '\uFF19')
                ch = (char)('0' + (ch - '\uFF10'));

            if (!char.IsLetterOrDigit(ch))
            {
                FlushToken(current, tokens);
                continue;
            }

            if (current.Length > 0)
            {
                var prev = current[^1];
                var isCamelBoundary = char.IsLower(prev) && char.IsUpper(ch);
                var isDigitBoundary = (char.IsLetter(prev) && char.IsDigit(ch)) || (char.IsDigit(prev) && char.IsLetter(ch));
                if (isCamelBoundary || isDigitBoundary)
                    FlushToken(current, tokens);
            }

            current.Append(char.ToLowerInvariant(ch));
        }

        FlushToken(current, tokens);
        return tokens.ToArray();
    }

    private static void FlushToken(StringBuilder sb, List<string> tokens)
    {
        if (sb.Length == 0)
            return;

        tokens.Add(sb.ToString());
        sb.Clear();
    }

    private static int? ExtractTrailingDigit(string[] tokens)
    {
        for (var i = tokens.Length - 1; i >= 0; i--)
        {
            if (int.TryParse(tokens[i], out var val))
                return val;
        }

        return null;
    }

    private static int? GetFingerSegmentIndex(HumanoidBone bone) => bone switch
    {
        HumanoidBone.LeftThumbMetacarpal or HumanoidBone.RightThumbMetacarpal
            or HumanoidBone.LeftIndexProximal or HumanoidBone.RightIndexProximal
            or HumanoidBone.LeftMiddleProximal or HumanoidBone.RightMiddleProximal
            or HumanoidBone.LeftRingProximal or HumanoidBone.RightRingProximal
            or HumanoidBone.LeftLittleProximal or HumanoidBone.RightLittleProximal => 1,

        HumanoidBone.LeftThumbProximal or HumanoidBone.RightThumbProximal
            or HumanoidBone.LeftIndexIntermediate or HumanoidBone.RightIndexIntermediate
            or HumanoidBone.LeftMiddleIntermediate or HumanoidBone.RightMiddleIntermediate
            or HumanoidBone.LeftRingIntermediate or HumanoidBone.RightRingIntermediate
            or HumanoidBone.LeftLittleIntermediate or HumanoidBone.RightLittleIntermediate => 2,

        HumanoidBone.LeftThumbDistal or HumanoidBone.RightThumbDistal
            or HumanoidBone.LeftIndexDistal or HumanoidBone.RightIndexDistal
            or HumanoidBone.LeftMiddleDistal or HumanoidBone.RightMiddleDistal
            or HumanoidBone.LeftRingDistal or HumanoidBone.RightRingDistal
            or HumanoidBone.LeftLittleDistal or HumanoidBone.RightLittleDistal => 3,

        _ => null
    };

    private static (string Keyword, float Weight)[] GetTargetKeywords(HumanoidBone bone) => bone switch
    {
        HumanoidBone.Root => [("root", 0.65f), ("armature", 0.55f), ("master", 0.45f), ("全ての親", 0.70f)],
        HumanoidBone.Hips => [("hips", 0.72f), ("hip", 0.65f), ("pelvis", 0.72f), ("cog", 0.50f), ("center", 0.45f), ("腰", 0.65f), ("センター", 0.65f), ("下半身", 0.60f)],
        HumanoidBone.Spine => [("spine", 0.62f), ("abdomen", 0.58f), ("waist", 0.55f), ("torso", 0.45f), ("上半身", 0.65f), ("01", 0.12f), ("1", 0.10f)],
        HumanoidBone.Chest => [("chest", 0.72f), ("ribcage", 0.60f), ("thorax", 0.60f), ("spine", 0.42f), ("torso", 0.40f), ("上半身2", 0.72f), ("02", 0.14f), ("2", 0.12f)],
        HumanoidBone.UpperChest => [("upperchest", 0.75f), ("chest", 0.45f), ("spine", 0.36f), ("upper", 0.25f), ("03", 0.16f), ("3", 0.14f)],
        HumanoidBone.Neck => [("neck", 0.78f), ("cervical", 0.60f), ("首", 0.75f)],
        HumanoidBone.Head => [("head", 0.78f), ("skull", 0.60f), ("cranium", 0.60f), ("頭", 0.75f)],
        HumanoidBone.LeftShoulder or HumanoidBone.RightShoulder => [("shoulder", 0.64f), ("clavicle", 0.70f), ("collar", 0.65f), ("scapula", 0.55f), ("肩", 0.70f)],
        HumanoidBone.LeftUpperArm or HumanoidBone.RightUpperArm => [("upperarm", 0.68f), ("uparm", 0.65f), ("bicep", 0.62f), ("humerus", 0.62f), ("arm", 0.50f), ("upper", 0.18f), ("腕", 0.65f)],
        HumanoidBone.LeftLowerArm or HumanoidBone.RightLowerArm => [("forearm", 0.70f), ("lowerarm", 0.70f), ("elbow", 0.65f), ("ulna", 0.55f), ("lower", 0.20f), ("arm", 0.34f), ("ひじ", 0.68f), ("肘", 0.68f)],
        HumanoidBone.LeftHand or HumanoidBone.RightHand => [("hand", 0.66f), ("wrist", 0.68f), ("palm", 0.55f), ("手首", 0.70f), ("手", 0.50f)],
        HumanoidBone.LeftUpperLeg or HumanoidBone.RightUpperLeg => [("thigh", 0.70f), ("upperleg", 0.70f), ("upleg", 0.68f), ("femur", 0.64f), ("leg", 0.46f), ("upper", 0.18f), ("足", 0.62f)],
        HumanoidBone.LeftLowerLeg or HumanoidBone.RightLowerLeg => [("shin", 0.70f), ("calf", 0.70f), ("knee", 0.66f), ("lowerleg", 0.70f), ("tibia", 0.62f), ("leg", 0.38f), ("lower", 0.18f), ("ひざ", 0.68f), ("膝", 0.68f)],
        HumanoidBone.LeftFoot or HumanoidBone.RightFoot => [("foot", 0.70f), ("ankle", 0.68f), ("足首", 0.70f)],
        HumanoidBone.LeftToes or HumanoidBone.RightToes => [("toes", 0.70f), ("toe", 0.68f), ("ball", 0.52f), ("つま先", 0.70f)],
        HumanoidBone.LeftThumbMetacarpal or HumanoidBone.RightThumbMetacarpal
            or HumanoidBone.LeftThumbProximal or HumanoidBone.RightThumbProximal
            or HumanoidBone.LeftThumbDistal or HumanoidBone.RightThumbDistal => [("thumb", 0.60f), ("親指", 0.65f)],
        HumanoidBone.LeftIndexProximal or HumanoidBone.RightIndexProximal
            or HumanoidBone.LeftIndexIntermediate or HumanoidBone.RightIndexIntermediate
            or HumanoidBone.LeftIndexDistal or HumanoidBone.RightIndexDistal => [("index", 0.60f), ("pointer", 0.50f), ("人指", 0.65f), ("人差指", 0.65f)],
        HumanoidBone.LeftMiddleProximal or HumanoidBone.RightMiddleProximal
            or HumanoidBone.LeftMiddleIntermediate or HumanoidBone.RightMiddleIntermediate
            or HumanoidBone.LeftMiddleDistal or HumanoidBone.RightMiddleDistal => [("middle", 0.60f), ("mid", 0.48f), ("中指", 0.65f)],
        HumanoidBone.LeftRingProximal or HumanoidBone.RightRingProximal
            or HumanoidBone.LeftRingIntermediate or HumanoidBone.RightRingIntermediate
            or HumanoidBone.LeftRingDistal or HumanoidBone.RightRingDistal => [("ring", 0.60f), ("薬指", 0.65f)],
        _ => [("little", 0.60f), ("pinky", 0.62f), ("small", 0.44f), ("小指", 0.65f)]
    };

    private static BoneRemapperSlotInfo[] BuildAllSlots()
    {
        // Front-facing humanoid silhouette coordinates (viewer-left = character Right, viewer-right = character Left)
        var coords = new Dictionary<HumanoidBone, (float X, float Y)>
        {
            [HumanoidBone.Head] = (0.50f, 0.10f),
            [HumanoidBone.Neck] = (0.50f, 0.18f),
            [HumanoidBone.UpperChest] = (0.50f, 0.25f),
            [HumanoidBone.Chest] = (0.50f, 0.33f),
            [HumanoidBone.Spine] = (0.50f, 0.42f),
            [HumanoidBone.Hips] = (0.50f, 0.51f),
            [HumanoidBone.Root] = (0.50f, 0.94f),

            [HumanoidBone.RightShoulder] = (0.39f, 0.24f),
            [HumanoidBone.RightUpperArm] = (0.29f, 0.27f),
            [HumanoidBone.RightLowerArm] = (0.19f, 0.38f),
            [HumanoidBone.RightHand] = (0.11f, 0.49f),

            [HumanoidBone.LeftShoulder] = (0.61f, 0.24f),
            [HumanoidBone.LeftUpperArm] = (0.71f, 0.27f),
            [HumanoidBone.LeftLowerArm] = (0.81f, 0.38f),
            [HumanoidBone.LeftHand] = (0.89f, 0.49f),

            [HumanoidBone.RightUpperLeg] = (0.41f, 0.56f),
            [HumanoidBone.RightLowerLeg] = (0.39f, 0.73f),
            [HumanoidBone.RightFoot] = (0.38f, 0.88f),
            [HumanoidBone.RightToes] = (0.33f, 0.94f),

            [HumanoidBone.LeftUpperLeg] = (0.59f, 0.56f),
            [HumanoidBone.LeftLowerLeg] = (0.61f, 0.73f),
            [HumanoidBone.LeftFoot] = (0.62f, 0.88f),
            [HumanoidBone.LeftToes] = (0.67f, 0.94f),
        };

        var list = new List<BoneRemapperSlotInfo>();
        foreach (var bone in Enum.GetValues<HumanoidBone>())
        {
            var hasCoord = coords.TryGetValue(bone, out var pt);
            list.Add(new BoneRemapperSlotInfo(
                Bone: bone,
                Category: GetCategory(bone),
                IsRequired: RequiredSet.Contains(bone),
                SilhouetteX: hasCoord ? pt.X : null,
                SilhouetteY: hasCoord ? pt.Y : null));
        }

        return list.ToArray();
    }
}
