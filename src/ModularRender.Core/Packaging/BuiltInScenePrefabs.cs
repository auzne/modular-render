using System;
using System.Collections.Generic;

namespace ModularRender.Core.Packaging;

/// <summary>
/// Built-in Scene Prefab catalog accessor retained for <c>v1.x</c> API compatibility.
/// All curated Scene Layouts, Shot Presets, Character Pose Presets, and Studio Furniture Props
/// are distributed optionally through <c>auzne/modular-render-community</c> via the Community Marketplace.
/// </summary>
public static class BuiltInScenePrefabs
{
    public static IReadOnlyList<ScenePrefabDocument> All { get; } = [];

    public static ScenePrefabDocument? TryGetById(string? prefabId)
    {
        if (string.IsNullOrWhiteSpace(prefabId))
            return null;

        for (var i = 0; i < All.Count; i++)
        {
            if (string.Equals(All[i].PrefabId, prefabId, StringComparison.Ordinal))
                return All[i];
        }

        return null;
    }
}
