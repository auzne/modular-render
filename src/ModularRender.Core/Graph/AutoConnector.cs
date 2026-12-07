using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using ModularRender.Core.Animations;

namespace ModularRender.Core.Graph;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AutoConnectMode
{
    [JsonStringEnumMemberName("shortest_path")]
    ShortestPath,

    [JsonStringEnumMemberName("random_bridge")]
    RandomBridge
}

/// <summary>
/// Configuration controlling how <see cref="AutoConnector"/> bridges incompatible animations.
/// </summary>
public sealed record AutoConnectOptions
{
    public const int DefaultMaxHops = 3;

    public AutoConnectMode Mode { get; init; } = AutoConnectMode.ShortestPath;
    public int MaxHops { get; init; } = DefaultMaxHops;
    public int Seed { get; init; }
    public IReadOnlyList<string>? RequiredTags { get; init; }
    public IReadOnlyList<string>? ExcludedTags { get; init; }
    public bool AllowStanceOnlyEdges { get; init; } = true;
    public int MaxRandomCandidates { get; init; } = 256;

    /// <summary>
    /// Optional resolved concrete posture/stance inherited from earlier nodes in the chain
    /// (used when the immediate source animation is posture-preserving, e.g. <c>any</c>).
    /// </summary>
    public string? InitialStance { get; init; }
}

/// <summary>
/// Result of querying <see cref="AutoConnector"/> between two animations.
/// </summary>
public sealed record AutoConnectResult
{
    public bool IsSuccess { get; init; }
    public bool IsDirect { get; init; }
    public IReadOnlyList<string> PathAnimationIds { get; init; } = [];
    public IReadOnlyList<string> IntermediateAnimationIds { get; init; } = [];
    public IReadOnlyList<CompatibilityEdge> Edges { get; init; } = [];
    public float TotalCost { get; init; }
    public string? FailureReason { get; init; }

    public static AutoConnectResult Failure(string reason) => new()
    {
        IsSuccess = false,
        FailureReason = reason
    };
}

/// <summary>
/// Resolves paths across a <see cref="CompatibilityGraph"/> over strictly simple paths
/// (no revisited animations, no re-entering previously left groups, and at most one intra-group step per group),
/// supporting both deterministic shortest-path and seeded random bridge modes.
/// </summary>
public static class AutoConnector
{
    public static AutoConnectResult FindPath(
        CompatibilityGraph graph,
        string fromAnimationId,
        string toAnimationId,
        AutoConnectOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        options ??= new AutoConnectOptions();

        if (options.MaxHops < 0)
            return AutoConnectResult.Failure("max_hops must be >= 0.");

        if (!graph.Animations.TryGetValue(fromAnimationId, out var fromAnim))
            return AutoConnectResult.Failure($"Source animation '{fromAnimationId}' does not exist in the compatibility graph.");

        if (!graph.Animations.TryGetValue(toAnimationId, out var toAnim))
            return AutoConnectResult.Failure($"Target animation '{toAnimationId}' does not exist in the compatibility graph.");

        var initialStance = ResolveInitialStance(fromAnim, options);

        if (graph.TryGetDirectEdge(fromAnimationId, toAnimationId, out var directEdge) &&
            directEdge is not null &&
            IsEdgeAllowed(directEdge, options) &&
            !(ModularAnimation.AreStancesConflicting(initialStance, toAnim.EntryStance) &&
              (!directEdge.IsIntraGroup || !ModularAnimation.IsConcreteStance(fromAnim.EffectiveExitStance))))
        {
            return new AutoConnectResult
            {
                IsSuccess = true,
                IsDirect = true,
                PathAnimationIds = [fromAnimationId, toAnimationId],
                IntermediateAnimationIds = [],
                Edges = [directEdge],
                TotalCost = directEdge.Weight
            };
        }

        if (options.MaxHops == 0)
        {
            return AutoConnectResult.Failure(
                $"No direct transition from '{fromAnimationId}' to '{toAnimationId}' and max_hops is 0.");
        }

        return options.Mode switch
        {
            AutoConnectMode.ShortestPath => FindShortestSimplePath(graph, fromAnim, toAnim, options),
            AutoConnectMode.RandomBridge => FindSeededRandomSimplePath(graph, fromAnim, toAnim, options),
            _ => AutoConnectResult.Failure($"Unsupported AutoConnectMode '{options.Mode}'.")
        };
    }

    private static AutoConnectResult FindShortestSimplePath(
        CompatibilityGraph graph,
        ModularAnimation fromAnim,
        ModularAnimation toAnim,
        AutoConnectOptions options)
    {
        var candidates = CollectSimplePaths(graph, fromAnim, toAnim, options, maxCandidates: int.MaxValue, findOptimalOnly: true);
        if (candidates.Count == 0)
        {
            return AutoConnectResult.Failure(
                $"No compatible bridge path found from '{fromAnim.Id}' to '{toAnim.Id}' within {options.MaxHops} hop(s).");
        }

        var best = candidates[0];
        return BuildSuccessResult(best);
    }

    private static AutoConnectResult FindSeededRandomSimplePath(
        CompatibilityGraph graph,
        ModularAnimation fromAnim,
        ModularAnimation toAnim,
        AutoConnectOptions options)
    {
        var cap = Math.Max(1, options.MaxRandomCandidates);
        var candidates = CollectSimplePaths(graph, fromAnim, toAnim, options, maxCandidates: cap, findOptimalOnly: false);
        if (candidates.Count == 0)
        {
            return AutoConnectResult.Failure(
                $"No compatible random bridge path found from '{fromAnim.Id}' to '{toAnim.Id}' within {options.MaxHops} hop(s).");
        }

        // Sort deterministically so the same seed always selects the exact same path across platforms/runtimes.
        candidates.Sort(ComparePathsDeterministically);

        var index = (int)(SplitMix64((ulong)(uint)options.Seed) % (ulong)candidates.Count);
        return BuildSuccessResult(candidates[index]);
    }

    private static List<CandidatePath> CollectSimplePaths(
        CompatibilityGraph graph,
        ModularAnimation fromAnim,
        ModularAnimation toAnim,
        AutoConnectOptions options,
        int maxCandidates,
        bool findOptimalOnly)
    {
        var results = new List<CandidatePath>();

        if (findOptimalOnly)
        {
            var queue = new PriorityQueue<SearchState, (float Cost, int Hops, string PathKey)>(
                Comparer<(float Cost, int Hops, string PathKey)>.Create((a, b) =>
                {
                    var c = a.Cost.CompareTo(b.Cost);
                    if (c != 0)
                        return c;
                    c = a.Hops.CompareTo(b.Hops);
                    if (c != 0)
                        return c;
                    return string.Compare(a.PathKey, b.PathKey, StringComparison.Ordinal);
                }));

            var initialStance = ResolveInitialStance(fromAnim, options);
            var initial = new SearchState(
                CurrentId: fromAnim.Id,
                CurrentGroupId: fromAnim.GroupId,
                CurrentStance: initialStance,
                UsedIntraGroupStepInCurrentGroup: false,
                Path: [fromAnim.Id],
                Edges: [],
                ClosedGroups: [],
                TotalCost: 0f);

            queue.Enqueue(initial, (0f, 0, fromAnim.Id));

            CandidatePath? bestCompleted = null;

            while (queue.Count > 0)
            {
                var state = queue.Dequeue();

                // Since all edge weights are strictly positive, once the minimum remaining partial cost
                // exceeds our best completed path cost, no better path can exist.
                if (bestCompleted is not null && state.TotalCost > bestCompleted.TotalCost)
                    break;

                // Number of intermediates already placed in state.Path (excluding source).
                var intermediateCount = state.Path.Length - 1;

                foreach (var edge in graph.GetOutgoingEdges(state.CurrentId))
                {
                    if (!IsEdgeAllowed(edge, options))
                        continue;

                    if (string.Equals(edge.TargetId, toAnim.Id, StringComparison.Ordinal))
                    {
                        if (intermediateCount == 0)
                            continue;

                        if (!CanTransitionToTargetGroup(state, fromAnim.GroupId, initialStance, toAnim.GroupId, edge.IsIntraGroup))
                            continue;

                        if (!CanTransitionStance(state.CurrentStance, toAnim.EntryStance, edge.IsIntraGroup))
                            continue;

                        var completed = new CandidatePath(
                            Path: [.. state.Path, toAnim.Id],
                            Edges: [.. state.Edges, edge],
                            TotalCost: state.TotalCost + edge.Weight);

                        if (bestCompleted is null || CompareShortestDeterministically(completed, bestCompleted) < 0)
                            bestCompleted = completed;

                        continue;
                    }

                    if (intermediateCount >= options.MaxHops)
                        continue;

                    if (!graph.Animations.TryGetValue(edge.TargetId, out var nextAnim))
                        continue;

                    if (!MatchesTagFilters(nextAnim, options))
                        continue;

                    if (state.Path.Contains(nextAnim.Id, StringComparer.Ordinal))
                        continue;

                    if (!CanTransitionGroup(state, nextAnim.GroupId, edge.IsIntraGroup))
                        continue;

                    if (!CanTransitionStance(state.CurrentStance, nextAnim.EntryStance, edge.IsIntraGroup))
                        continue;

                    var nextCost = state.TotalCost + edge.Weight;
                    if (bestCompleted is not null && nextCost > bestCompleted.TotalCost)
                        continue;

                    var nextClosedGroups = edge.IsIntraGroup
                        ? state.ClosedGroups
                        : [.. state.ClosedGroups, state.CurrentGroupId];

                    string[] nextPath = [.. state.Path, nextAnim.Id];
                    var nextState = new SearchState(
                        CurrentId: nextAnim.Id,
                        CurrentGroupId: nextAnim.GroupId,
                        CurrentStance: AdvanceStance(state.CurrentStance, nextAnim),
                        UsedIntraGroupStepInCurrentGroup: edge.IsIntraGroup,
                        Path: nextPath,
                        Edges: [.. state.Edges, edge],
                        ClosedGroups: nextClosedGroups,
                        TotalCost: nextCost);

                    queue.Enqueue(nextState, (nextCost, nextPath.Length - 1, string.Join("|", nextPath)));
                }
            }

            if (bestCompleted is not null)
                results.Add(bestCompleted);

            return results;
        }

        // BFS enumeration for RandomBridge so shorter & diverse paths are discovered evenly up to maxCandidates.
        var bfsInitialStance = ResolveInitialStance(fromAnim, options);
        var bfsQueue = new Queue<SearchState>();
        bfsQueue.Enqueue(new SearchState(
            CurrentId: fromAnim.Id,
            CurrentGroupId: fromAnim.GroupId,
            CurrentStance: bfsInitialStance,
            UsedIntraGroupStepInCurrentGroup: false,
            Path: [fromAnim.Id],
            Edges: [],
            ClosedGroups: [],
            TotalCost: 0f));

        while (bfsQueue.Count > 0 && results.Count < maxCandidates)
        {
            var state = bfsQueue.Dequeue();
            var intermediateCount = state.Path.Length - 1;

            foreach (var edge in graph.GetOutgoingEdges(state.CurrentId))
            {
                if (!IsEdgeAllowed(edge, options))
                    continue;

                if (string.Equals(edge.TargetId, toAnim.Id, StringComparison.Ordinal))
                {
                    if (intermediateCount == 0)
                        continue;

                    if (!CanTransitionToTargetGroup(state, fromAnim.GroupId, bfsInitialStance, toAnim.GroupId, edge.IsIntraGroup))
                        continue;

                    if (!CanTransitionStance(state.CurrentStance, toAnim.EntryStance, edge.IsIntraGroup))
                        continue;

                    results.Add(new CandidatePath(
                        Path: [.. state.Path, toAnim.Id],
                        Edges: [.. state.Edges, edge],
                        TotalCost: state.TotalCost + edge.Weight));

                    if (results.Count >= maxCandidates)
                        break;

                    continue;
                }

                if (intermediateCount >= options.MaxHops)
                    continue;

                if (!graph.Animations.TryGetValue(edge.TargetId, out var nextAnim))
                    continue;

                if (!MatchesTagFilters(nextAnim, options))
                    continue;

                if (state.Path.Contains(nextAnim.Id, StringComparer.Ordinal))
                    continue;

                if (!CanTransitionGroup(state, nextAnim.GroupId, edge.IsIntraGroup))
                    continue;

                if (!CanTransitionStance(state.CurrentStance, nextAnim.EntryStance, edge.IsIntraGroup))
                    continue;

                var nextClosedGroups = edge.IsIntraGroup
                    ? state.ClosedGroups
                    : [.. state.ClosedGroups, state.CurrentGroupId];

                bfsQueue.Enqueue(new SearchState(
                    CurrentId: nextAnim.Id,
                    CurrentGroupId: nextAnim.GroupId,
                    CurrentStance: AdvanceStance(state.CurrentStance, nextAnim),
                    UsedIntraGroupStepInCurrentGroup: edge.IsIntraGroup,
                    Path: [.. state.Path, nextAnim.Id],
                    Edges: [.. state.Edges, edge],
                    ClosedGroups: nextClosedGroups,
                    TotalCost: state.TotalCost + edge.Weight));
            }
        }

        return results;
    }

    private static string? ResolveInitialStance(ModularAnimation fromAnim, AutoConnectOptions options)
    {
        if (ModularAnimation.IsConcreteStance(fromAnim.EffectiveExitStance))
            return fromAnim.EffectiveExitStance;

        return ModularAnimation.IsConcreteStance(options.InitialStance)
            ? options.InitialStance
            : null;
    }

    private static bool CanTransitionStance(string? currentStance, string? targetEntryStance, bool isIntraGroup)
    {
        // Even on intra-group steps within a bridge search, prevent silent posture teleports.
        return !ModularAnimation.AreStancesConflicting(currentStance, targetEntryStance);
    }

    private static string? AdvanceStance(string? currentStance, ModularAnimation nextAnim)
    {
        return ModularAnimation.IsConcreteStance(nextAnim.EffectiveExitStance)
            ? nextAnim.EffectiveExitStance
            : currentStance;
    }

    private static bool CanTransitionToTargetGroup(
        SearchState state,
        string sourceGroupId,
        string? initialStance,
        string targetGroupId,
        bool isIntraGroup)
    {
        if (CanTransitionGroup(state, targetGroupId, isIntraGroup))
            return true;

        // Allow returning to the source group at the final destination when the bridge changed stance
        // (e.g., seated nod_agree [emote, any] -> sit_to_stand -> cheer_celebrate [emote, standing]).
        return !isIntraGroup &&
               string.Equals(targetGroupId, sourceGroupId, StringComparison.Ordinal) &&
               ModularAnimation.AreStancesConflicting(initialStance, state.CurrentStance);
    }

    private static bool CanTransitionGroup(SearchState state, string nextGroupId, bool isIntraGroup)
    {
        if (isIntraGroup)
            return !state.UsedIntraGroupStepInCurrentGroup;

        // Disallow re-entering any group we already left.
        return !state.ClosedGroups.Contains(nextGroupId, StringComparer.Ordinal);
    }

    private static bool IsEdgeAllowed(CompatibilityEdge edge, AutoConnectOptions options)
    {
        if (!options.AllowStanceOnlyEdges && edge.Reason == CompatibilityReason.StanceMatch)
            return false;

        return true;
    }

    private static bool MatchesTagFilters(ModularAnimation animation, AutoConnectOptions options)
    {
        if (options.RequiredTags is { Count: > 0 })
        {
            foreach (var required in options.RequiredTags)
            {
                if (string.IsNullOrWhiteSpace(required))
                    continue;

                if (!animation.Tags.Any(t => string.Equals(t, required, StringComparison.OrdinalIgnoreCase)))
                    return false;
            }
        }

        if (options.ExcludedTags is { Count: > 0 })
        {
            foreach (var excluded in options.ExcludedTags)
            {
                if (string.IsNullOrWhiteSpace(excluded))
                    continue;

                if (animation.Tags.Any(t => string.Equals(t, excluded, StringComparison.OrdinalIgnoreCase)))
                    return false;
            }
        }

        return true;
    }

    private static AutoConnectResult BuildSuccessResult(CandidatePath candidate)
    {
        var intermediates = candidate.Path.Length > 2
            ? candidate.Path[1..^1]
            : [];

        return new AutoConnectResult
        {
            IsSuccess = true,
            IsDirect = intermediates.Length == 0,
            PathAnimationIds = candidate.Path,
            IntermediateAnimationIds = intermediates,
            Edges = candidate.Edges,
            TotalCost = candidate.TotalCost
        };
    }

    private static int CompareShortestDeterministically(CandidatePath a, CandidatePath b)
    {
        var c = a.TotalCost.CompareTo(b.TotalCost);
        if (c != 0)
            return c;

        c = a.Path.Length.CompareTo(b.Path.Length);
        if (c != 0)
            return c;

        for (var i = 0; i < a.Path.Length; i++)
        {
            c = string.Compare(a.Path[i], b.Path[i], StringComparison.Ordinal);
            if (c != 0)
                return c;
        }

        return 0;
    }

    private static int ComparePathsDeterministically(CandidatePath a, CandidatePath b)
    {
        var c = a.Path.Length.CompareTo(b.Path.Length);
        if (c != 0)
            return c;

        c = a.TotalCost.CompareTo(b.TotalCost);
        if (c != 0)
            return c;

        for (var i = 0; i < a.Path.Length; i++)
        {
            c = string.Compare(a.Path[i], b.Path[i], StringComparison.Ordinal);
            if (c != 0)
                return c;
        }

        return 0;
    }

    private static ulong SplitMix64(ulong x)
    {
        x += 0x9E3779B97F4A7C15UL;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        return x ^ (x >> 31);
    }

    private sealed record SearchState(
        string CurrentId,
        string CurrentGroupId,
        string? CurrentStance,
        bool UsedIntraGroupStepInCurrentGroup,
        string[] Path,
        CompatibilityEdge[] Edges,
        string[] ClosedGroups,
        float TotalCost);

    private sealed record CandidatePath(
        string[] Path,
        CompatibilityEdge[] Edges,
        float TotalCost);
}
