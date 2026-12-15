using System;
using System.Collections.Generic;
using System.Linq;
using ModularRender.Core.Animations;

namespace ModularRender.Core.Packs;

/// <summary>
/// A character model registered via a loaded <see cref="AnimationPackManifest"/>.
/// </summary>
public sealed record PackCharacterAsset(string PackId, string PackName, CharacterModelEntry Entry)
{
    public string Id => $"{PackId}/{Entry.CharacterId}";
}

/// <summary>
/// In-memory registry of loaded animation packs and modular animations, supporting
/// pack-qualified ID lookups, shared global group queries, and tag filtering.
/// </summary>
public sealed class AnimationLibrary
{
    private readonly Dictionary<string, AnimationPackManifest> _packs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ModularAnimation> _rawAnimations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _packAnimationIds = new(StringComparer.Ordinal);
    private IReadOnlyDictionary<string, ModularAnimation> _resolvedAnimations =
        new Dictionary<string, ModularAnimation>(StringComparer.Ordinal);
    private IReadOnlyDictionary<string, AnimationInheritanceIssue> _inheritanceIssues =
        new Dictionary<string, AnimationInheritanceIssue>(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, AnimationPackManifest> Packs => _packs;
    public IReadOnlyDictionary<string, ModularAnimation> Animations => _resolvedAnimations;
    public IReadOnlyDictionary<string, ModularAnimation> RawAnimations => _rawAnimations;
    public IReadOnlyDictionary<string, AnimationInheritanceIssue> InheritanceIssues => _inheritanceIssues;

    public IReadOnlyList<PackCharacterAsset> GetAllCharacters()
    {
        return _packs.Values
            .OrderBy(p => p.PackId, StringComparer.Ordinal)
            .SelectMany(p => p.Characters.Select(c => new PackCharacterAsset(p.PackId, p.Name, c)))
            .ToArray();
    }

    /// <summary>
    /// Validates and registers an entire pack manifest, stamping <see cref="AnimationPackManifest.PackId"/>
    /// onto animations that omit <c>pack_id</c> and resolving all inheritance chains across loaded packs.
    /// </summary>
    public void RegisterPack(AnimationPackManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        var errors = manifest.Validate();
        if (errors.Count > 0)
            throw new ArgumentException($"Invalid pack manifest '{manifest.PackId}': {string.Join("; ", errors)}", nameof(manifest));

        if (_packs.ContainsKey(manifest.PackId))
            throw new InvalidOperationException($"Pack '{manifest.PackId}' is already registered.");

        var normalizedAnimations = manifest.GetNormalizedAnimations();
        foreach (var anim in normalizedAnimations)
        {
            if (_rawAnimations.ContainsKey(anim.Id))
                throw new InvalidOperationException($"Animation '{anim.Id}' is already registered.");
        }

        _packs[manifest.PackId] = manifest;
        var ids = new List<string>(normalizedAnimations.Count);
        foreach (var anim in normalizedAnimations)
        {
            _rawAnimations[anim.Id] = anim;
            ids.Add(anim.Id);
        }

        _packAnimationIds[manifest.PackId] = ids;
        RebuildResolvedAnimations();
    }

    /// <summary>
    /// Registers a pack manifest, replacing any previously registered pack with the same <c>pack_id</c>.
    /// Useful for live <c>.mranim</c>/<c>.mrpack</c> re-imports in the editor.
    /// </summary>
    public bool RegisterOrReplacePack(AnimationPackManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        var errors = manifest.Validate();
        if (errors.Count > 0)
            throw new ArgumentException($"Invalid pack manifest '{manifest.PackId}': {string.Join("; ", errors)}", nameof(manifest));

        var replaced = UnregisterPack(manifest.PackId);
        RegisterPack(manifest);
        return replaced;
    }

    /// <summary>
    /// Removes a previously registered pack and all of its animations.
    /// </summary>
    public bool UnregisterPack(string packId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packId);

        if (!_packs.Remove(packId))
            return false;

        if (_packAnimationIds.Remove(packId, out var ids))
        {
            foreach (var id in ids)
                _rawAnimations.Remove(id);
        }

        RebuildResolvedAnimations();
        return true;
    }

    /// <summary>
    /// Registers a single standalone <see cref="ModularAnimation"/> (useful for unit tests or ad-hoc animations).
    /// </summary>
    public void RegisterAnimation(ModularAnimation animation)
    {
        ArgumentNullException.ThrowIfNull(animation);

        var errors = animation.Validate();
        if (errors.Count > 0)
            throw new ArgumentException($"Invalid modular animation '{animation.Id}': {string.Join("; ", errors)}", nameof(animation));

        if (!_rawAnimations.TryAdd(animation.Id, animation))
            throw new InvalidOperationException($"Animation '{animation.Id}' is already registered.");

        RebuildResolvedAnimations();
    }

    public bool TryGetAnimation(string id, out ModularAnimation? animation)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            animation = null;
            return false;
        }

        return _resolvedAnimations.TryGetValue(id, out animation);
    }

    public bool TryGetRawAnimation(string id, out ModularAnimation? animation)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            animation = null;
            return false;
        }

        return _rawAnimations.TryGetValue(id, out animation);
    }

    public bool TryGetInheritanceIssue(string id, out AnimationInheritanceIssue? issue)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            issue = null;
            return false;
        }

        return _inheritanceIssues.TryGetValue(id, out issue);
    }

    public ModularAnimation GetAnimation(string id)
    {
        if (!TryGetAnimation(id, out var animation) || animation is null)
            throw new KeyNotFoundException($"Animation '{id}' was not found in the library.");
        return animation;
    }

    public IReadOnlyList<ModularAnimation> FindByLocalId(string localId)
    {
        if (string.IsNullOrWhiteSpace(localId))
            return [];

        return _resolvedAnimations.Values
            .Where(a => string.Equals(a.LocalId, localId, StringComparison.Ordinal))
            .OrderBy(a => a.Id, StringComparer.Ordinal)
            .ToArray();
    }

    public IReadOnlyList<ModularAnimation> GetByGroup(string groupId)
    {
        if (string.IsNullOrWhiteSpace(groupId))
            return [];

        return _resolvedAnimations.Values
            .Where(a => string.Equals(a.GroupId, groupId, StringComparison.Ordinal))
            .OrderBy(a => a.Id, StringComparer.Ordinal)
            .ToArray();
    }

    public IReadOnlyList<ModularAnimation> FindByTag(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return [];

        return _resolvedAnimations.Values
            .Where(a => a.Tags.Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(a => a.Id, StringComparer.Ordinal)
            .ToArray();
    }

    public IReadOnlyList<string> GetAllGroups()
    {
        return _resolvedAnimations.Values
            .Select(a => a.GroupId)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(g => g, StringComparer.Ordinal)
            .ToArray();
    }

    private void RebuildResolvedAnimations()
    {
        var result = AnimationInheritanceResolver.ResolveAll(_rawAnimations.Values);
        _resolvedAnimations = result.ResolvedAnimations;
        _inheritanceIssues = result.IssuesByAnimationId;
    }
}
