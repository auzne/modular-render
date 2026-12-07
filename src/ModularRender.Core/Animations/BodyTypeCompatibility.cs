using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularRender.Core.Animations;

/// <summary>
/// Advisory compatibility result between a character's user-defined <c>body_types</c>
/// (e.g., <c>["humanoid"]</c>, <c>["bird"]</c>, <c>["dog", "quadruped"]</c>) and an
/// animation's suggested <c>compatible_body_types</c>. Never blocks authoring or playback.
/// </summary>
public enum BodyTypeMatchStatus
{
    /// <summary>
    /// Either the character or the animation leaves body types empty/unspecified.
    /// </summary>
    Unspecified,

    /// <summary>
    /// At least one body type overlaps (case-insensitive).
    /// </summary>
    Matched,

    /// <summary>
    /// Both specify body types with no overlap (advisory suggestion only).
    /// </summary>
    SuggestionMismatch
}

/// <summary>
/// Pure-C# helper for normalizing, parsing, and evaluating non-blocking character/animation
/// body-type or race suggestions.
/// </summary>
public static class BodyTypeCompatibility
{
    public static IReadOnlyList<string> NormalizeList(IEnumerable<string>? raw)
    {
        if (raw is null)
            return [];

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var item in raw)
        {
            if (string.IsNullOrWhiteSpace(item))
                continue;

            var trimmed = item.Trim();
            if (seen.Add(trimmed))
                result.Add(trimmed);
        }

        return result;
    }

    public static IReadOnlyList<string> ParseCsv(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv))
            return [];

        return NormalizeList(csv.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    public static string FormatCsv(IReadOnlyList<string>? bodyTypes)
    {
        if (bodyTypes is null || bodyTypes.Count == 0)
            return string.Empty;

        return string.Join(", ", NormalizeList(bodyTypes));
    }

    public static BodyTypeMatchStatus Evaluate(
        IReadOnlyList<string>? characterBodyTypes,
        IReadOnlyList<string>? animationCompatibleBodyTypes)
    {
        if (characterBodyTypes is null || characterBodyTypes.Count == 0 ||
            animationCompatibleBodyTypes is null || animationCompatibleBodyTypes.Count == 0)
        {
            return BodyTypeMatchStatus.Unspecified;
        }

        var charSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < characterBodyTypes.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(characterBodyTypes[i]))
                charSet.Add(characterBodyTypes[i].Trim());
        }

        if (charSet.Count == 0)
            return BodyTypeMatchStatus.Unspecified;

        var anyAnimType = false;
        for (var i = 0; i < animationCompatibleBodyTypes.Count; i++)
        {
            var animType = animationCompatibleBodyTypes[i];
            if (string.IsNullOrWhiteSpace(animType))
                continue;

            anyAnimType = true;
            if (charSet.Contains(animType.Trim()))
                return BodyTypeMatchStatus.Matched;
        }

        return anyAnimType ? BodyTypeMatchStatus.SuggestionMismatch : BodyTypeMatchStatus.Unspecified;
    }
}
