using System;
using System.Collections.Generic;
using System.Linq;
using ModularRender.Core.Animations;
using ModularRender.Core.Packs;

namespace ModularRender.Core.Graph;

/// <summary>
/// Explains why two modular animations are directly compatible.
/// </summary>
public enum CompatibilityReason
{
    SameGroup,
    ParentGroup,
    StanceMatch,
    ParentGroupAndStanceMatch
}

/// <summary>
/// Directed compatibility edge between two modular animations in the global <see cref="CompatibilityGraph"/>.
/// </summary>
public sealed record CompatibilityEdge(
    string SourceId,
    string TargetId,
    string SourceGroupId,
    string TargetGroupId,
    CompatibilityReason Reason,
    float Weight,
    bool HasStanceMismatchWarning = false)
{
    public bool IsIntraGroup => Reason == CompatibilityReason.SameGroup;
}

/// <summary>
/// Group-level summary edge used by the visual Animation Compatibility Map browser.
/// </summary>
public sealed record GroupCompatibilityEdge(
    string SourceGroupId,
    string TargetGroupId,
    int AnimationEdgeCount,
    bool HasParentGroupRule,
    bool HasStanceMatchRule,
    bool HasStanceMismatchWarning);

/// <summary>
/// Global directed transition map built automatically from loaded modular animations'
/// <c>group_id</c>, <c>parent_groups</c>, and <c>entry_stance</c>/<c>exit_stance</c> metadata.
/// </summary>
public sealed class CompatibilityGraph
{
    private readonly Dictionary<string, ModularAnimation> _animations;
    private readonly Dictionary<string, IReadOnlyList<ModularAnimation>> _groups;
    private readonly Dictionary<string, IReadOnlyList<CompatibilityEdge>> _outgoing;
    private readonly Dictionary<string, IReadOnlyList<CompatibilityEdge>> _incoming;
    private readonly Dictionary<(string SourceId, string TargetId), CompatibilityEdge> _edgeLookup;

    private CompatibilityGraph(
        Dictionary<string, ModularAnimation> animations,
        Dictionary<string, IReadOnlyList<ModularAnimation>> groups,
        Dictionary<string, IReadOnlyList<CompatibilityEdge>> outgoing,
        Dictionary<string, IReadOnlyList<CompatibilityEdge>> incoming,
        Dictionary<(string SourceId, string TargetId), CompatibilityEdge> edgeLookup)
    {
        _animations = animations;
        _groups = groups;
        _outgoing = outgoing;
        _incoming = incoming;
        _edgeLookup = edgeLookup;
    }

    public IReadOnlyDictionary<string, ModularAnimation> Animations => _animations;
    public IReadOnlyDictionary<string, IReadOnlyList<ModularAnimation>> Groups => _groups;

    public static CompatibilityGraph Build(AnimationLibrary library)
    {
        ArgumentNullException.ThrowIfNull(library);

        // Exclude animations with unresolved/cyclic inheritance so AutoConnector never routes through broken entries.
        var validAnimations = library.Animations.Values
            .Where(a => !library.InheritanceIssues.ContainsKey(a.Id) && a.Main is not null);
        return Build(validAnimations);
    }

    public static CompatibilityGraph Build(IEnumerable<ModularAnimation> animations)
    {
        ArgumentNullException.ThrowIfNull(animations);

        var inputList = new List<ModularAnimation>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var needsInheritanceResolution = false;
        foreach (var anim in animations)
        {
            if (!seenIds.Add(anim.Id))
                throw new ArgumentException($"Duplicate animation id '{anim.Id}' when building CompatibilityGraph.", nameof(animations));

            if (anim.HasBaseAnimation && anim.ResolvedInheritanceChain.Count == 0)
                needsInheritanceResolution = true;

            inputList.Add(anim);
        }

        Dictionary<string, ModularAnimation> animationMap;
        if (needsInheritanceResolution)
        {
            var resolution = AnimationInheritanceResolver.ResolveAll(inputList);
            animationMap = new Dictionary<string, ModularAnimation>(StringComparer.Ordinal);
            foreach (var kvp in resolution.ResolvedAnimations)
            {
                if (!resolution.IssuesByAnimationId.ContainsKey(kvp.Key) && kvp.Value.Main is not null)
                    animationMap[kvp.Key] = kvp.Value;
            }
        }
        else
        {
            animationMap = new Dictionary<string, ModularAnimation>(inputList.Count, StringComparer.Ordinal);
            foreach (var anim in inputList)
                animationMap[anim.Id] = anim;
        }

        var orderedAnimations = animationMap.Values
            .OrderBy(a => a.Id, StringComparer.Ordinal)
            .ToArray();

        var groups = orderedAnimations
            .GroupBy(a => a.GroupId, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<ModularAnimation>)g.ToArray(),
                StringComparer.Ordinal);

        var outgoingLists = orderedAnimations.ToDictionary(
            a => a.Id,
            _ => new List<CompatibilityEdge>(),
            StringComparer.Ordinal);
        var incomingLists = orderedAnimations.ToDictionary(
            a => a.Id,
            _ => new List<CompatibilityEdge>(),
            StringComparer.Ordinal);
        var edgeLookup = new Dictionary<(string SourceId, string TargetId), CompatibilityEdge>();

        foreach (var source in orderedAnimations)
        {
            foreach (var target in orderedAnimations)
            {
                if (string.Equals(source.Id, target.Id, StringComparison.Ordinal))
                    continue;

                var edge = EvaluateDirectCompatibility(source, target);
                if (edge is null)
                    continue;

                outgoingLists[source.Id].Add(edge);
                incomingLists[target.Id].Add(edge);
                edgeLookup[(source.Id, target.Id)] = edge;
            }
        }

        var outgoing = outgoingLists.ToDictionary(
            kvp => kvp.Key,
            kvp => (IReadOnlyList<CompatibilityEdge>)kvp.Value,
            StringComparer.Ordinal);
        var incoming = incomingLists.ToDictionary(
            kvp => kvp.Key,
            kvp => (IReadOnlyList<CompatibilityEdge>)kvp.Value,
            StringComparer.Ordinal);

        return new CompatibilityGraph(animationMap, groups, outgoing, incoming, edgeLookup);
    }

    /// <summary>
    /// Identifies transition-only / bridge animations (one-shot, no enter/exit, transitioning between distinct stances).
    /// </summary>
    public static bool IsBridgeAnimation(ModularAnimation animation)
    {
        ArgumentNullException.ThrowIfNull(animation);

        return !animation.Loop &&
               animation.Enter is null &&
               animation.Exit is null &&
               ModularAnimation.AreStancesConflicting(animation.EntryStance, animation.EffectiveExitStance);
    }

    /// <summary>
    /// Evaluates whether <paramref name="source"/> can directly transition into <paramref name="target"/>.
    /// Returns <see langword="null"/> if the two animations are not directly compatible.
    /// </summary>
    public static CompatibilityEdge? EvaluateDirectCompatibility(ModularAnimation source, ModularAnimation target)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);

        var hasStanceConflict = ModularAnimation.AreStancesConflicting(source.EffectiveExitStance, target.EntryStance);

        if (string.Equals(source.GroupId, target.GroupId, StringComparison.Ordinal))
        {
            return new CompatibilityEdge(
                SourceId: source.Id,
                TargetId: target.Id,
                SourceGroupId: source.GroupId,
                TargetGroupId: target.GroupId,
                Reason: CompatibilityReason.SameGroup,
                Weight: hasStanceConflict ? 0.8f : 0.5f,
                HasStanceMismatchWarning: hasStanceConflict);
        }

        // Cross-group transitions must never silently teleport between conflicting concrete stances
        // (e.g., sitting -> standing); they must route through an explicit stance bridge.
        if (hasStanceConflict)
            return null;

        var matchesParentGroup = target.ParentGroups.Any(
            parent => string.Equals(parent, source.GroupId, StringComparison.Ordinal));

        var sourcePreservesStance = string.Equals(source.EffectiveExitStance?.Trim(), ModularAnimation.AnyStance, StringComparison.OrdinalIgnoreCase);
        var matchesStance =
            (ModularAnimation.IsConcreteStance(source.EffectiveExitStance) &&
             ModularAnimation.IsConcreteStance(target.EntryStance) &&
             string.Equals(source.EffectiveExitStance!.Trim(), target.EntryStance!.Trim(), StringComparison.OrdinalIgnoreCase)) ||
            (sourcePreservesStance && IsBridgeAnimation(target));

        if (!matchesParentGroup && !matchesStance)
            return null;

        var reason = (matchesParentGroup, matchesStance) switch
        {
            (true, true) => CompatibilityReason.ParentGroupAndStanceMatch,
            (true, false) => CompatibilityReason.ParentGroup,
            _ => CompatibilityReason.StanceMatch
        };

        var weight = reason switch
        {
            CompatibilityReason.ParentGroupAndStanceMatch => 1.0f,
            CompatibilityReason.ParentGroup => 1.05f,
            _ => 1.25f
        };

        if (IsBridgeAnimation(target))
            weight = MathF.Max(0.25f, weight - 0.1f);

        return new CompatibilityEdge(
            SourceId: source.Id,
            TargetId: target.Id,
            SourceGroupId: source.GroupId,
            TargetGroupId: target.GroupId,
            Reason: reason,
            Weight: weight,
            HasStanceMismatchWarning: false);
    }

    public IReadOnlyList<CompatibilityEdge> GetOutgoingEdges(string animationId)
    {
        return _outgoing.TryGetValue(animationId, out var edges) ? edges : [];
    }

    public IReadOnlyList<CompatibilityEdge> GetIncomingEdges(string animationId)
    {
        return _incoming.TryGetValue(animationId, out var edges) ? edges : [];
    }

    /// <summary>
    /// Looks up a direct compatibility edge from <paramref name="sourceId"/> to <paramref name="targetId"/>.
    /// Two nodes referencing the exact same animation are also directly compatible via <see cref="CompatibilityReason.SameGroup"/>.
    /// </summary>
    public bool TryGetDirectEdge(string sourceId, string targetId, out CompatibilityEdge? edge)
    {
        if (_edgeLookup.TryGetValue((sourceId, targetId), out edge))
            return true;

        if (string.Equals(sourceId, targetId, StringComparison.Ordinal) &&
            _animations.TryGetValue(sourceId, out var anim))
        {
            edge = EvaluateDirectCompatibility(anim, anim);
            return edge is not null;
        }

        edge = null;
        return false;
    }

    /// <summary>
    /// Aggregates animation-level edges into group-to-group connections for the visual Compatibility Map.
    /// </summary>
    public IReadOnlyList<GroupCompatibilityEdge> GetGroupEdges(bool includeIntraGroup = false)
    {
        var grouped = new Dictionary<(string SourceGroup, string TargetGroup), List<CompatibilityEdge>>();

        foreach (var edge in _edgeLookup.Values)
        {
            if (!includeIntraGroup && edge.IsIntraGroup)
                continue;

            var key = (edge.SourceGroupId, edge.TargetGroupId);
            if (!grouped.TryGetValue(key, out var list))
            {
                list = [];
                grouped[key] = list;
            }

            list.Add(edge);
        }

        return grouped
            .OrderBy(kvp => kvp.Key.SourceGroup, StringComparer.Ordinal)
            .ThenBy(kvp => kvp.Key.TargetGroup, StringComparer.Ordinal)
            .Select(kvp => new GroupCompatibilityEdge(
                SourceGroupId: kvp.Key.SourceGroup,
                TargetGroupId: kvp.Key.TargetGroup,
                AnimationEdgeCount: kvp.Value.Count,
                HasParentGroupRule: kvp.Value.Any(e => e.Reason is CompatibilityReason.ParentGroup or CompatibilityReason.ParentGroupAndStanceMatch),
                HasStanceMatchRule: kvp.Value.Any(e => e.Reason is CompatibilityReason.StanceMatch or CompatibilityReason.ParentGroupAndStanceMatch),
                HasStanceMismatchWarning: kvp.Value.Any(e => e.HasStanceMismatchWarning)))
            .ToArray();
    }
}
