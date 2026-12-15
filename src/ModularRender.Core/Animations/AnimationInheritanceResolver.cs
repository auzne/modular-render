using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace ModularRender.Core.Animations;

/// <summary>
/// Selective body-part clip override attached to a <see cref="ModularAnimation"/> (typically a derived
/// animation using <see cref="ModularAnimation.InheritsFrom"/>), layering a partial clip over the base
/// animation strictly for the specified <see cref="AffectedBodyParts"/> mask.
/// </summary>
public sealed record AnimationClipOverride
{
    [JsonPropertyName("affected_body_parts")]
    public required BodyPartMask AffectedBodyParts { get; init; }

    [JsonPropertyName("clip")]
    public required AnimationClipRef Clip { get; init; }

    /// <summary>
    /// When <see langword="true"/>, this override also layers onto <c>enter</c> and <c>exit</c>
    /// transition segments in addition to <c>main</c>. Defaults to <see langword="false"/> (<c>main</c> only).
    /// </summary>
    [JsonPropertyName("apply_to_transitions")]
    public bool ApplyToTransitions { get; init; }

    /// <summary>
    /// When <see langword="true"/> (default), the override clip loops independently when shorter
    /// than the host segment. When <see langword="false"/>, it clamps at its end frame.
    /// </summary>
    [JsonPropertyName("loop")]
    public bool Loop { get; init; } = true;

    /// <summary>
    /// Relative playback speed multiplier on top of the node's playback speed. Defaults to <c>1.0</c>.
    /// </summary>
    [JsonPropertyName("speed")]
    public float Speed { get; init; } = 1.0f;

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (!BodyPartMaskUtility.IsValidMask(AffectedBodyParts) || AffectedBodyParts == BodyPartMask.None)
            errors.Add("clip_override affected_body_parts must specify at least one valid body-part flag.");

        if (Clip is null || string.IsNullOrWhiteSpace(Clip.File) || string.IsNullOrWhiteSpace(Clip.Clip))
            errors.Add("clip_override clip must specify non-empty file and clip names.");
        else if (Clip.DurationSeconds is float dur && (!float.IsFinite(dur) || dur <= 0f))
            errors.Add("clip_override clip duration_seconds must be a finite value > 0 when specified.");

        if (!float.IsFinite(Speed) || Speed <= 0f)
            errors.Add("clip_override speed must be a finite value > 0.");

        return errors;
    }
}

/// <summary>
/// Categorizes an animation inheritance resolution failure.
/// </summary>
public enum AnimationInheritanceIssueKind
{
    InvalidReference,
    MissingBase,
    CycleDetected,
    MaxDepthExceeded
}

/// <summary>
/// Structured diagnostic produced when resolving <see cref="ModularAnimation.InheritsFrom"/> chains.
/// </summary>
public sealed record AnimationInheritanceIssue(
    string AnimationId,
    string InheritsFrom,
    AnimationInheritanceIssueKind Kind,
    string Code,
    string Message);

/// <summary>
/// Result of resolving inheritance across a collection of <see cref="ModularAnimation"/> definitions.
/// </summary>
public sealed record AnimationInheritanceResolutionResult(
    IReadOnlyDictionary<string, ModularAnimation> ResolvedAnimations,
    IReadOnlyDictionary<string, AnimationInheritanceIssue> IssuesByAnimationId)
{
    public bool HasIssues => IssuesByAnimationId.Count > 0;
}

/// <summary>
/// Deterministic, pure-C# resolver for modular animation inheritance (<c>inherits_from</c>).
/// Supports single-pack and cross-pack inheritance, multi-level chains with cycle &amp; depth guards,
/// selective field overrides, parameter/tag merging, layered <see cref="AnimationClipOverride"/>s,
/// and per-clip <see cref="AnimationClipRef.SourcePackId"/> attribution.
/// </summary>
public static class AnimationInheritanceResolver
{
    public const int MaxInheritanceDepth = 16;

    /// <summary>
    /// Validates the syntax of an <c>inherits_from</c> target string (<c>&lt;group_id&gt;:&lt;animation_id&gt;</c>
    /// or <c>&lt;pack_id&gt;/&lt;group_id&gt;:&lt;animation_id&gt;</c>).
    /// </summary>
    public static bool TryParseReference(
        string? rawReference,
        out string? packId,
        out string groupId,
        out string animationId,
        out string? error)
    {
        packId = null;
        groupId = string.Empty;
        animationId = string.Empty;
        error = null;

        if (string.IsNullOrWhiteSpace(rawReference))
        {
            error = "inherits_from must not be empty when specified.";
            return false;
        }

        var trimmed = rawReference.Trim();
        var localPart = trimmed;

        var slashIdx = trimmed.IndexOf('/');
        if (slashIdx >= 0)
        {
            if (trimmed.IndexOf('/', slashIdx + 1) >= 0)
            {
                error = $"inherits_from ('{rawReference}') contains multiple '/' separators (expected '<pack_id>/<group_id>:<animation_id>' or '<group_id>:<animation_id>').";
                return false;
            }

            packId = trimmed[..slashIdx];
            localPart = trimmed[(slashIdx + 1)..];
        }

        var colonIdx = localPart.IndexOf(':');
        if (colonIdx <= 0 || colonIdx != localPart.LastIndexOf(':') || colonIdx == localPart.Length - 1)
        {
            error = $"inherits_from ('{rawReference}') must have format '<group_id>:<animation_id>' or '<pack_id>/<group_id>:<animation_id>'.";
            return false;
        }

        groupId = localPart[..colonIdx];
        animationId = localPart[(colonIdx + 1)..];

        var idErrors = new List<string>();
        if (packId is not null)
            ModularAnimation.ValidateIdentifier(packId, "inherits_from.pack_id", idErrors);
        ModularAnimation.ValidateIdentifier(groupId, "inherits_from.group_id", idErrors);
        ModularAnimation.ValidateIdentifier(animationId, "inherits_from.animation_id", idErrors);

        if (idErrors.Count > 0)
        {
            error = string.Join(" ", idErrors);
            return false;
        }

        return true;
    }

    /// <summary>
    /// Resolves a child's <see cref="ModularAnimation.InheritsFrom"/> string into a canonical animation ID
    /// (qualifying local <c>group:anim</c> references with the child's <see cref="ModularAnimation.PackId"/> when set).
    /// </summary>
    public static string? ResolveTargetId(ModularAnimation child)
    {
        ArgumentNullException.ThrowIfNull(child);
        if (string.IsNullOrWhiteSpace(child.InheritsFrom))
            return null;

        var trimmed = child.InheritsFrom.Trim();
        if (trimmed.Contains('/'))
            return trimmed;

        return string.IsNullOrWhiteSpace(child.PackId)
            ? trimmed
            : $"{child.PackId}/{trimmed}";
    }

    /// <summary>
    /// Resolves inheritance across <paramref name="animations"/> (optionally consulting
    /// <paramref name="externalBaseLookup"/> for cross-pack parent animations not in the primary set).
    /// Animations with unresolved bases or cycles are recorded in
    /// <see cref="AnimationInheritanceResolutionResult.IssuesByAnimationId"/> and still returned
    /// safely in their unmerged form (with clips stamped) so callers can inspect diagnostics without crashing.
    /// </summary>
    public static AnimationInheritanceResolutionResult ResolveAll(
        IEnumerable<ModularAnimation> animations,
        IReadOnlyDictionary<string, ModularAnimation>? externalBaseLookup = null)
    {
        ArgumentNullException.ThrowIfNull(animations);

        var rawMap = new Dictionary<string, ModularAnimation>(StringComparer.Ordinal);
        foreach (var anim in animations)
            rawMap[anim.Id] = anim;

        var resolved = new Dictionary<string, ModularAnimation>(StringComparer.Ordinal);
        var issues = new Dictionary<string, AnimationInheritanceIssue>(StringComparer.Ordinal);
        var visiting = new List<string>();

        foreach (var id in rawMap.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            ResolveNode(id, rawMap, externalBaseLookup, resolved, issues, visiting, depth: 0);
        }

        return new AnimationInheritanceResolutionResult(resolved, issues);
    }

    /// <summary>
    /// Validates intra-pack inheritance references and detects intra-pack cycles within a single manifest's animations.
    /// Cross-pack references (pointing to a different <c>pack_id</c>) are syntax-checked only because the target pack
    /// may be loaded separately.
    /// </summary>
    public static IReadOnlyList<string> ValidateIntraPackInheritance(
        string packId,
        IReadOnlyList<ModularAnimation> normalizedAnimations)
    {
        var errors = new List<string>();
        var localMap = new Dictionary<string, ModularAnimation>(StringComparer.Ordinal);
        foreach (var anim in normalizedAnimations)
            localMap[anim.Id] = anim;

        foreach (var anim in normalizedAnimations)
        {
            if (string.IsNullOrWhiteSpace(anim.InheritsFrom))
                continue;

            if (!TryParseReference(anim.InheritsFrom, out var refPackId, out _, out _, out _))
                continue; // Syntax error already reported by ModularAnimation.Validate().

            var targetId = ResolveTargetId(anim)!;
            var isSamePack = string.IsNullOrWhiteSpace(refPackId) ||
                             string.Equals(refPackId, packId, StringComparison.Ordinal);

            if (isSamePack && !localMap.ContainsKey(targetId))
            {
                errors.Add($"Animation '{anim.LocalId}' inherits_from '{anim.InheritsFrom}', which does not exist in pack '{packId}'.");
            }
        }

        // Check cycles and depth strictly across same-pack edges.
        var state = new Dictionary<string, int>(StringComparer.Ordinal); // 0=unvisited, 1=visiting, 2=done
        var path = new List<string>();
        var reportedCycles = new HashSet<string>(StringComparer.Ordinal);

        void Dfs(string id)
        {
            state[id] = 1;
            path.Add(id);

            if (localMap.TryGetValue(id, out var anim) && !string.IsNullOrWhiteSpace(anim.InheritsFrom))
            {
                var targetId = ResolveTargetId(anim);
                if (!string.IsNullOrWhiteSpace(targetId) && localMap.ContainsKey(targetId))
                {
                    if (path.Count > MaxInheritanceDepth)
                    {
                        if (reportedCycles.Add($"depth:{id}"))
                            errors.Add($"Animation '{anim.LocalId}' exceeds maximum inheritance depth ({MaxInheritanceDepth}).");
                    }
                    else if (state.TryGetValue(targetId, out var targetState) && targetState == 1)
                    {
                        var cycleStart = path.IndexOf(targetId);
                        var chain = string.Join(" -> ", path.Skip(cycleStart).Append(targetId));
                        if (reportedCycles.Add(chain))
                            errors.Add($"Animation inheritance cycle detected: {chain}.");
                    }
                    else if (targetState == 0)
                    {
                        Dfs(targetId);
                    }
                }
            }

            path.RemoveAt(path.Count - 1);
            state[id] = 2;
        }

        foreach (var anim in normalizedAnimations)
        {
            if (!state.ContainsKey(anim.Id))
                Dfs(anim.Id);
        }

        return errors;
    }

    private static ModularAnimation? ResolveNode(
        string id,
        Dictionary<string, ModularAnimation> rawMap,
        IReadOnlyDictionary<string, ModularAnimation>? externalBaseLookup,
        Dictionary<string, ModularAnimation> resolved,
        Dictionary<string, AnimationInheritanceIssue> issues,
        List<string> visiting,
        int depth)
    {
        if (resolved.TryGetValue(id, out var cached))
            return cached;

        if (!rawMap.TryGetValue(id, out var raw))
        {
            if (externalBaseLookup is not null && externalBaseLookup.TryGetValue(id, out var ext))
            {
                if (string.IsNullOrWhiteSpace(ext.InheritsFrom) || ext.ResolvedInheritanceChain.Count > 0)
                    return StampOwnClips(ext);

                // Resolve external animation lazily if it wasn't pre-resolved.
                raw = ext;
            }
            else
            {
                return null;
            }
        }

        if (string.IsNullOrWhiteSpace(raw.InheritsFrom))
        {
            var standalone = StampOwnClips(raw);
            resolved[id] = standalone;
            return standalone;
        }

        if (!TryParseReference(raw.InheritsFrom, out _, out _, out _, out var syntaxErr))
        {
            issues[id] = new AnimationInheritanceIssue(
                id,
                raw.InheritsFrom,
                AnimationInheritanceIssueKind.InvalidReference,
                "INVALID_INHERITANCE_REFERENCE",
                $"Animation '{id}' has invalid inherits_from '{raw.InheritsFrom}': {syntaxErr}");
            var stamped = StampOwnClips(raw);
            resolved[id] = stamped;
            return stamped;
        }

        if (depth >= MaxInheritanceDepth)
        {
            issues[id] = new AnimationInheritanceIssue(
                id,
                raw.InheritsFrom,
                AnimationInheritanceIssueKind.MaxDepthExceeded,
                "INHERITANCE_DEPTH_EXCEEDED",
                $"Animation '{id}' exceeds maximum inheritance depth ({MaxInheritanceDepth}).");
            var stamped = StampOwnClips(raw);
            resolved[id] = stamped;
            return stamped;
        }

        var targetId = ResolveTargetId(raw)!;
        var cycleIdx = visiting.IndexOf(id);
        if (cycleIdx >= 0)
        {
            var chain = string.Join(" -> ", visiting.Skip(cycleIdx).Append(id));
            issues[id] = new AnimationInheritanceIssue(
                id,
                raw.InheritsFrom,
                AnimationInheritanceIssueKind.CycleDetected,
                "INHERITANCE_CYCLE",
                $"Animation inheritance cycle detected: {chain}.");
            return null;
        }

        if (string.Equals(targetId, id, StringComparison.Ordinal))
        {
            issues[id] = new AnimationInheritanceIssue(
                id,
                raw.InheritsFrom,
                AnimationInheritanceIssueKind.CycleDetected,
                "INHERITANCE_CYCLE",
                $"Animation '{id}' cannot inherit from itself.");
            var stamped = StampOwnClips(raw);
            resolved[id] = stamped;
            return stamped;
        }

        visiting.Add(id);
        try
        {
            // Check if target is already in the current visiting stack before recursing.
            var targetCycleIdx = visiting.IndexOf(targetId);
            if (targetCycleIdx >= 0)
            {
                var chain = string.Join(" -> ", visiting.Skip(targetCycleIdx).Append(targetId));
                issues[id] = new AnimationInheritanceIssue(
                    id,
                    raw.InheritsFrom,
                    AnimationInheritanceIssueKind.CycleDetected,
                    "INHERITANCE_CYCLE",
                    $"Animation inheritance cycle detected: {chain}.");
                var stamped = StampOwnClips(raw);
                resolved[id] = stamped;
                return stamped;
            }

            var parentResolved = ResolveNode(targetId, rawMap, externalBaseLookup, resolved, issues, visiting, depth + 1);
            if (parentResolved is null)
            {
                issues[id] = new AnimationInheritanceIssue(
                    id,
                    raw.InheritsFrom,
                    AnimationInheritanceIssueKind.MissingBase,
                    "MISSING_INHERITANCE_BASE",
                    $"Animation '{id}' inherits from '{targetId}', which was not found in any loaded pack.");
                var stamped = StampOwnClips(raw);
                resolved[id] = stamped;
                return stamped;
            }

            if (issues.TryGetValue(targetId, out var parentIssue))
            {
                issues[id] = new AnimationInheritanceIssue(
                    id,
                    raw.InheritsFrom,
                    parentIssue.Kind,
                    parentIssue.Code,
                    $"Animation '{id}' inherits from '{targetId}', which failed inheritance resolution: {parentIssue.Message}");
                var stamped = StampOwnClips(raw);
                resolved[id] = stamped;
                return stamped;
            }

            var merged = MergeChildOntoParent(StampOwnClips(raw), parentResolved);
            resolved[id] = merged;
            return merged;
        }
        finally
        {
            visiting.RemoveAt(visiting.Count - 1);
        }
    }

    private static ModularAnimation MergeChildOntoParent(ModularAnimation child, ModularAnimation parent)
    {
        var chain = new List<string>(parent.ResolvedInheritanceChain.Count + 1) { parent.Id };
        chain.AddRange(parent.ResolvedInheritanceChain);

        // Merge tags additively (parent order first, then child's new tags, case-insensitive dedup).
        var mergedTags = new List<string>(parent.Tags.Count + child.Tags.Count);
        var seenTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in parent.Tags)
        {
            if (!string.IsNullOrWhiteSpace(tag) && seenTags.Add(tag))
                mergedTags.Add(tag);
        }

        foreach (var tag in child.Tags)
        {
            if (!string.IsNullOrWhiteSpace(tag) && seenTags.Add(tag))
                mergedTags.Add(tag);
        }

        // Merge parameters by Name (parent order preserved, child overrides same-named or appends new).
        var mergedParams = MergeParameters(parent.Parameters, child.Parameters);

        // Layer ClipOverrides (parent overrides first, child overrides on top so child wins contested body parts).
        IReadOnlyList<AnimationClipOverride> mergedOverrides;
        if (parent.ClipOverrides.Count == 0)
        {
            mergedOverrides = child.ClipOverrides;
        }
        else if (child.ClipOverrides.Count == 0)
        {
            mergedOverrides = parent.ClipOverrides;
        }
        else
        {
            var list = new List<AnimationClipOverride>(parent.ClipOverrides.Count + child.ClipOverrides.Count);
            list.AddRange(parent.ClipOverrides);
            list.AddRange(child.ClipOverrides);
            mergedOverrides = list;
        }

        // Stances: if child explicitly sets EntryStance and omits ExitStance, ExitStance defaults to null
        // (so EffectiveExitStance tracks child's new EntryStance instead of stale parent ExitStance).
        var childSetEntry = !string.IsNullOrWhiteSpace(child.EntryStance);
        var childSetExit = !string.IsNullOrWhiteSpace(child.ExitStance);
        var resolvedEntryStance = childSetEntry ? child.EntryStance : parent.EntryStance;
        var resolvedExitStance = childSetExit
            ? child.ExitStance
            : (childSetEntry ? null : parent.ExitStance);

        return new ModularAnimation
        {
            SchemaVersion = child.SchemaVersion,
            PackId = child.PackId,
            GroupId = child.GroupId,
            AnimationId = child.AnimationId,
            DisplayName = child.DisplayName,
            InheritsFrom = child.InheritsFrom,
            ResolvedInheritanceChain = chain,
            Loop = child.HasExplicitLoop ? child.Loop : parent.Loop,
            MotionMode = child.HasExplicitMotionMode ? child.MotionMode : parent.MotionMode,
            AffectedBodyParts = child.HasExplicitAffectedBodyParts ? child.AffectedBodyParts : parent.AffectedBodyParts,
            Main = child.Main ?? parent.Main,
            Enter = child.Enter ?? parent.Enter,
            Exit = child.Exit ?? parent.Exit,
            NeutralPoints = child.HasExplicitNeutralPoints ? child.NeutralPoints : parent.NeutralPoints,
            DefaultBlendSeconds = child.HasExplicitDefaultBlendSeconds ? child.DefaultBlendSeconds : parent.DefaultBlendSeconds,
            ParentGroups = child.HasExplicitParentGroups ? child.ParentGroups : parent.ParentGroups,
            EntryStance = resolvedEntryStance,
            ExitStance = resolvedExitStance,
            Tags = mergedTags,
            CompatibleBodyTypes = child.HasExplicitCompatibleBodyTypes ? child.CompatibleBodyTypes : parent.CompatibleBodyTypes,
            Parameters = mergedParams,
            Participants = child.Participants is { Count: > 0 } ? child.Participants : parent.Participants,
            RootVelocityMetersPerSecond = child.RootVelocityMetersPerSecond ?? parent.RootVelocityMetersPerSecond,
            ClipOverrides = mergedOverrides
        };
    }

    private static IReadOnlyList<AnimationParameterDefinition> MergeParameters(
        IReadOnlyList<AnimationParameterDefinition> parentParams,
        IReadOnlyList<AnimationParameterDefinition> childParams)
    {
        if (parentParams.Count == 0)
            return childParams;
        if (childParams.Count == 0)
            return parentParams;

        var result = new List<AnimationParameterDefinition>(parentParams.Count + childParams.Count);
        var indexByName = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var p in parentParams)
        {
            indexByName[p.Name] = result.Count;
            result.Add(p);
        }

        foreach (var c in childParams)
        {
            if (indexByName.TryGetValue(c.Name, out var existingIdx))
                result[existingIdx] = c;
            else
            {
                indexByName[c.Name] = result.Count;
                result.Add(c);
            }
        }

        return result;
    }

    private static ModularAnimation StampOwnClips(ModularAnimation anim)
    {
        var packId = anim.PackId;
        if (string.IsNullOrWhiteSpace(packId))
            return anim;

        static AnimationClipRef? StampClip(AnimationClipRef? clip, string ownerPackId)
        {
            if (clip is null || !string.IsNullOrWhiteSpace(clip.SourcePackId))
                return clip;
            return clip with { SourcePackId = ownerPackId };
        }

        IReadOnlyList<SyncParticipantDefinition>? stampedParticipants = anim.Participants;
        if (anim.Participants is { Count: > 0 })
        {
            var changed = false;
            var list = new List<SyncParticipantDefinition>(anim.Participants.Count);
            foreach (var p in anim.Participants)
            {
                var stampedClip = StampClip(p.Clip, packId);
                if (!ReferenceEquals(stampedClip, p.Clip) && stampedClip is not null)
                {
                    changed = true;
                    list.Add(p with { Clip = stampedClip });
                }
                else
                {
                    list.Add(p);
                }
            }

            if (changed)
                stampedParticipants = list;
        }

        IReadOnlyList<AnimationClipOverride> stampedOverrides = anim.ClipOverrides;
        if (anim.ClipOverrides is { Count: > 0 })
        {
            var changed = false;
            var list = new List<AnimationClipOverride>(anim.ClipOverrides.Count);
            foreach (var ov in anim.ClipOverrides)
            {
                var stampedClip = StampClip(ov.Clip, packId)!;
                if (!ReferenceEquals(stampedClip, ov.Clip))
                    changed = true;
                list.Add(ReferenceEquals(stampedClip, ov.Clip) ? ov : ov with { Clip = stampedClip });
            }

            if (changed)
                stampedOverrides = list;
        }

        return anim with
        {
            Main = StampClip(anim.Main, packId),
            Enter = StampClip(anim.Enter, packId),
            Exit = StampClip(anim.Exit, packId),
            Participants = stampedParticipants,
            ClipOverrides = stampedOverrides
        };
    }
}
