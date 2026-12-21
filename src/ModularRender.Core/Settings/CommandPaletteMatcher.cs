using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularRender.Core.Settings;

/// <summary>
/// A single executable entry displayed in the fuzzy-search Command Palette.
/// </summary>
public sealed record CommandPaletteItem(
    string Id,
    string Category,
    string Title,
    string Subtitle = "",
    string Keywords = "",
    string ShortcutDisplay = "",
    bool IsEnabled = true,
    int BasePriority = 0);

/// <summary>
/// Scored search result returned by <see cref="CommandPaletteMatcher"/>.
/// </summary>
public readonly record struct CommandPaletteMatch(
    CommandPaletteItem Item,
    int Score,
    int[] MatchedTitleIndices);

/// <summary>
/// Deterministic fuzzy &amp; multi-token matcher for the Command Palette.
/// Supports both multi-word token queries (e.g. <c>"dock timeline"</c>, <c>"lookbook cel"</c>)
/// and compact subsequence fuzzy queries (e.g. <c>"exp3d"</c>, <c>"fs"</c>, <c>"brq"</c>),
/// with recency boosting and tie-breaking.
/// </summary>
public static class CommandPaletteMatcher
{
    public static IReadOnlyList<CommandPaletteMatch> Search(
        IEnumerable<CommandPaletteItem> items,
        string? query,
        IReadOnlyList<string>? recentIds = null,
        int maxResults = 60)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (maxResults <= 0)
            return [];

        var recentRank = BuildRecentRankMap(recentIds);
        var trimmed = query?.Trim() ?? string.Empty;

        if (trimmed.Length == 0)
        {
            return items
                .Select(item =>
                {
                    var recency = GetRecencyBoost(item.Id, recentRank);
                    var score = (item.IsEnabled ? 100 : 0) + recency + item.BasePriority;
                    return new CommandPaletteMatch(item, score, []);
                })
                .OrderByDescending(m => m.Item.IsEnabled)
                .ThenByDescending(m => GetRecencyBoost(m.Item.Id, recentRank))
                .ThenByDescending(m => m.Item.BasePriority)
                .ThenBy(m => m.Item.Category, StringComparer.OrdinalIgnoreCase)
                .ThenBy(m => m.Item.Title, StringComparer.OrdinalIgnoreCase)
                .Take(maxResults)
                .ToList();
        }

        var tokens = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var matches = new List<CommandPaletteMatch>();

        foreach (var item in items)
        {
            if (!TryScoreItem(item, trimmed, tokens, out var score, out var titleIndices))
                continue;

            var recency = GetRecencyBoost(item.Id, recentRank);
            var totalScore = score + recency + item.BasePriority + (item.IsEnabled ? 40 : -120);
            matches.Add(new CommandPaletteMatch(item, totalScore, titleIndices));
        }

        matches.Sort((a, b) =>
        {
            var cmp = b.Score.CompareTo(a.Score);
            if (cmp != 0)
                return cmp;

            cmp = b.Item.IsEnabled.CompareTo(a.Item.IsEnabled);
            if (cmp != 0)
                return cmp;

            cmp = b.Item.BasePriority.CompareTo(a.Item.BasePriority);
            if (cmp != 0)
                return cmp;

            return string.Compare(a.Item.Title, b.Item.Title, StringComparison.OrdinalIgnoreCase);
        });

        if (matches.Count > maxResults)
            matches.RemoveRange(maxResults, matches.Count - maxResults);

        return matches;
    }

    private static Dictionary<string, int> BuildRecentRankMap(IReadOnlyList<string>? recentIds)
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        if (recentIds is null || recentIds.Count == 0)
            return map;

        for (var i = 0; i < recentIds.Count; i++)
        {
            var id = recentIds[i];
            if (!string.IsNullOrEmpty(id) && !map.ContainsKey(id))
                map[id] = i;
        }

        return map;
    }

    private static int GetRecencyBoost(string id, Dictionary<string, int> recentRank)
    {
        if (!recentRank.TryGetValue(id, out var rank))
            return 0;

        // Most recent gets +90, decaying cleanly down to +20.
        return Math.Max(20, 90 - (rank * 7));
    }

    private static bool TryScoreItem(
        CommandPaletteItem item,
        string fullQuery,
        string[] tokens,
        out int totalScore,
        out int[] matchedTitleIndices)
    {
        totalScore = 0;
        matchedTitleIndices = [];

        var title = item.Title ?? string.Empty;
        var category = item.Category ?? string.Empty;
        var subtitle = item.Subtitle ?? string.Empty;
        var keywords = item.Keywords ?? string.Empty;
        var shortcut = item.ShortcutDisplay ?? string.Empty;

        // Every whitespace-separated token must match at least one field.
        var titleIndexSet = new SortedSet<int>();
        var tokenScoreSum = 0;

        foreach (var token in tokens)
        {
            var bestTokenScore = int.MinValue;
            int[]? bestTitleMatch = null;

            if (TryFuzzyScoreField(title, token, fieldWeight: 3, out var sTitle, out var idxTitle))
            {
                bestTokenScore = sTitle;
                bestTitleMatch = idxTitle;
            }

            if (TryFuzzyScoreField(category, token, fieldWeight: 2, out var sCat, out _))
                bestTokenScore = Math.Max(bestTokenScore, sCat);

            if (TryFuzzyScoreField(subtitle, token, fieldWeight: 1, out var sSub, out _))
                bestTokenScore = Math.Max(bestTokenScore, sSub);

            if (TryFuzzyScoreField(keywords, token, fieldWeight: 1, out var sKey, out _))
                bestTokenScore = Math.Max(bestTokenScore, sKey);

            if (!string.IsNullOrEmpty(shortcut) &&
                shortcut.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                bestTokenScore = Math.Max(bestTokenScore, 45);
            }

            if (bestTokenScore == int.MinValue)
                return false;

            tokenScoreSum += bestTokenScore;
            if (bestTitleMatch is not null)
            {
                foreach (var idx in bestTitleMatch)
                    titleIndexSet.Add(idx);
            }
        }

        // Full-query exact / prefix bonus on Title or "Category: Title".
        if (title.Equals(fullQuery, StringComparison.OrdinalIgnoreCase))
            tokenScoreSum += 260;
        else if (title.StartsWith(fullQuery, StringComparison.OrdinalIgnoreCase))
            tokenScoreSum += 140;
        else if (title.Contains(fullQuery, StringComparison.OrdinalIgnoreCase))
            tokenScoreSum += 70;

        var combined = $"{category} {title}";
        if (tokens.Length > 1 && combined.Contains(fullQuery, StringComparison.OrdinalIgnoreCase))
            tokenScoreSum += 60;

        totalScore = tokenScoreSum;
        matchedTitleIndices = titleIndexSet.Count > 0 ? [.. titleIndexSet] : [];
        return true;
    }

    private static bool TryFuzzyScoreField(
        string field,
        string token,
        int fieldWeight,
        out int score,
        out int[] matchedIndices)
    {
        score = 0;
        matchedIndices = [];

        if (string.IsNullOrEmpty(field) || string.IsNullOrEmpty(token))
            return false;

        // 1. Fast path: contiguous substring match (highest precision).
        var subIdx = field.IndexOf(token, StringComparison.OrdinalIgnoreCase);
        if (subIdx >= 0)
        {
            var indices = new int[token.Length];
            for (var i = 0; i < token.Length; i++)
                indices[i] = subIdx + i;

            var boundaryBonus = subIdx == 0
                ? 48
                : IsWordBoundary(field, subIdx) ? 32 : 8;
            var exactBonus = field.Length == token.Length ? 60 : 0;
            var compactnessPenalty = Math.Min(18, Math.Max(0, field.Length - token.Length) / 3);

            score = ((65 + boundaryBonus + exactBonus + (token.Length * 4) - compactnessPenalty) * fieldWeight);
            matchedIndices = indices;
            return true;
        }

        // 2. Subsequence fuzzy match (e.g. "exp3d" -> "Export 3D Scene", "bqr" -> "Batch Queue Render").
        if (token.Length > field.Length)
            return false;

        var positions = new int[token.Length];
        var fi = 0;
        for (var ti = 0; ti < token.Length; ti++)
        {
            var targetChar = char.ToLowerInvariant(token[ti]);
            var found = -1;

            // Prefer a word-boundary hit when scanning forward if the immediate next hit is mid-word
            // and a boundary hit exists closely ahead.
            var firstHit = -1;
            var boundaryHit = -1;
            for (var scan = fi; scan < field.Length; scan++)
            {
                if (char.ToLowerInvariant(field[scan]) != targetChar)
                    continue;

                if (firstHit < 0)
                    firstHit = scan;

                if (IsWordBoundary(field, scan))
                {
                    boundaryHit = scan;
                    break;
                }
            }

            if (firstHit < 0)
                return false;

            found = boundaryHit >= 0 && (ti == 0 || (boundaryHit - firstHit) <= 8) ? boundaryHit : firstHit;
            positions[ti] = found;
            fi = found + 1;
        }

        // Reject overly sparse accidental matches on long keyword/subtitle blobs.
        var span = positions[^1] - positions[0] + 1;
        if (fieldWeight == 1 && token.Length >= 3 && span > token.Length * 5)
            return false;

        var rawScore = 24;
        for (var i = 0; i < positions.Length; i++)
        {
            var pos = positions[i];
            if (pos == 0)
                rawScore += 22;
            else if (IsWordBoundary(field, pos))
                rawScore += 18;
            else
                rawScore += 4;

            if (i > 0)
            {
                var gap = pos - positions[i - 1] - 1;
                if (gap == 0)
                    rawScore += 14;
                else
                    rawScore -= Math.Min(8, gap);
            }
        }

        if (rawScore <= 0)
            rawScore = 1;

        score = rawScore * fieldWeight;
        matchedIndices = positions;
        return true;
    }

    private static bool IsWordBoundary(string text, int index)
    {
        if (index <= 0)
            return true;

        var prev = text[index - 1];
        var curr = text[index];
        if (prev is ' ' or '-' or '_' or '/' or ':' or '(' or '[' or '.' or '·')
            return true;

        // CamelCase / digit boundary (e.g. "3D" or "PostFX")
        if (char.IsLower(prev) && char.IsUpper(curr))
            return true;

        return false;
    }
}

/// <summary>
/// Bounded MRU history of recently executed Command Palette action IDs.
/// </summary>
public sealed class CommandPaletteHistory
{
    private readonly List<string> _recentIds = [];
    private readonly int _maxEntries;

    public CommandPaletteHistory(int maxEntries = 12)
    {
        _maxEntries = Math.Clamp(maxEntries, 1, 50);
    }

    public IReadOnlyList<string> RecentIds => _recentIds;

    public void Record(string commandId)
    {
        if (string.IsNullOrWhiteSpace(commandId))
            return;

        _recentIds.RemoveAll(id => string.Equals(id, commandId, StringComparison.Ordinal));
        _recentIds.Insert(0, commandId);
        if (_recentIds.Count > _maxEntries)
            _recentIds.RemoveRange(_maxEntries, _recentIds.Count - _maxEntries);
    }

    public void Clear() => _recentIds.Clear();
}
