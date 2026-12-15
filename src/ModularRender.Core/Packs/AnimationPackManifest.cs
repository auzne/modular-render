using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using ModularRender.Core.Animations;

namespace ModularRender.Core.Packs;

/// <summary>
/// Describes a rigged character model (<c>.glb</c>/<c>.gltf</c>) bundled inside an animation/character pack.
/// </summary>
public sealed record CharacterModelEntry
{
    [JsonPropertyName("character_id")]
    public required string CharacterId { get; init; }

    [JsonPropertyName("display_name")]
    public required string DisplayName { get; init; }

    [JsonPropertyName("file")]
    public required string File { get; init; }

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("tags")]
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>
    /// Optional user-defined body types or races for this character (e.g., <c>["humanoid"]</c>, <c>["bird"]</c>).
    /// Empty means unspecified.
    /// </summary>
    [JsonPropertyName("body_types")]
    public IReadOnlyList<string> BodyTypes { get; init; } = [];

    [JsonPropertyName("default_scale")]
    public float DefaultScale { get; init; } = 1.0f;
}

/// <summary>
/// Unified manifest format for both single-animation (<c>.mranim</c>) and multi-animation (<c>.mrpack</c>) bundles,
/// as well as loose built-in asset pack directories.
/// </summary>
public sealed record AnimationPackManifest
{
    public const int CurrentSchemaVersion = 1;

    [JsonPropertyName("schema_version")]
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    [JsonPropertyName("pack_id")]
    public required string PackId { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("version")]
    public string Version { get; init; } = "1.0.0";

    [JsonPropertyName("author")]
    public string? Author { get; init; }

    [JsonPropertyName("license")]
    public string? License { get; init; }

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("thumbnail")]
    public string? Thumbnail { get; init; }

    [JsonPropertyName("characters")]
    public IReadOnlyList<CharacterModelEntry> Characters { get; init; } = [];

    [JsonPropertyName("animations")]
    public IReadOnlyList<ModularAnimation> Animations { get; init; } = [];

    /// <summary>
    /// Returns all animations in this pack with <see cref="ModularAnimation.PackId"/> populated from <see cref="PackId"/>
    /// when omitted on individual animation entries.
    /// </summary>
    public IReadOnlyList<ModularAnimation> GetNormalizedAnimations()
    {
        if (Animations is null || Animations.Count == 0)
            return [];

        var normalized = new List<ModularAnimation>(Animations.Count);
        foreach (var animation in Animations)
        {
            normalized.Add(string.IsNullOrWhiteSpace(animation.PackId)
                ? animation with { PackId = PackId }
                : animation);
        }

        return normalized;
    }

    /// <summary>
    /// Validates structural invariants of the pack manifest and all contained modular animations.
    /// </summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (SchemaVersion < 1)
            errors.Add("manifest schema_version must be >= 1.");

        ModularAnimation.ValidateIdentifier(PackId, "pack_id", errors);

        if (string.IsNullOrWhiteSpace(Name))
            errors.Add("manifest name must not be empty.");

        if (string.IsNullOrWhiteSpace(Version))
            errors.Add("manifest version must not be empty.");

        if (Characters is { Count: > 0 })
        {
            var seenChars = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < Characters.Count; i++)
            {
                var c = Characters[i];
                ModularAnimation.ValidateIdentifier(c.CharacterId, $"characters[{i}].character_id", errors);
                if (string.IsNullOrWhiteSpace(c.DisplayName))
                    errors.Add($"characters[{i}] display_name must not be empty.");
                if (string.IsNullOrWhiteSpace(c.File))
                    errors.Add($"characters[{i}] file must not be empty.");
                if (c.DefaultScale <= 0f || !float.IsFinite(c.DefaultScale))
                    errors.Add($"characters[{i}] default_scale must be > 0.");
                if (!seenChars.Add(c.CharacterId))
                    errors.Add($"Duplicate character_id '{c.CharacterId}' in pack '{PackId}'.");
            }
        }

        if (Animations is null || Animations.Count == 0)
        {
            errors.Add("manifest animations must contain at least one animation.");
            return errors;
        }

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var normalizedList = new List<ModularAnimation>(Animations.Count);
        for (var i = 0; i < Animations.Count; i++)
        {
            var raw = Animations[i];
            if (!string.IsNullOrWhiteSpace(raw.PackId) &&
                !string.Equals(raw.PackId, PackId, StringComparison.Ordinal))
            {
                errors.Add($"animations[{i}] has pack_id '{raw.PackId}' which does not match manifest pack_id '{PackId}'.");
            }

            var normalized = string.IsNullOrWhiteSpace(raw.PackId)
                ? raw with { PackId = PackId }
                : raw;
            normalizedList.Add(normalized);

            foreach (var animError in normalized.Validate())
                errors.Add($"animations[{i}] ({normalized.LocalId}): {animError}");

            if (!seenIds.Add(normalized.Id))
                errors.Add($"Duplicate animation id '{normalized.Id}' in pack '{PackId}'.");
        }

        foreach (var inheritanceError in AnimationInheritanceResolver.ValidateIntraPackInheritance(PackId, normalizedList))
            errors.Add(inheritanceError);

        return errors;
    }
}
