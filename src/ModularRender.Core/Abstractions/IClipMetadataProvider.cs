using ModularRender.Core.Animations;

namespace ModularRender.Core.Abstractions;

/// <summary>
/// Fallback provider for resolving clip metadata (such as duration) directly from 3D asset files
/// (e.g., glTF 2.0 .glb via Godot) when cached manifest metadata is absent.
/// </summary>
public interface IClipMetadataProvider
{
    bool TryGetDurationSeconds(AnimationClipRef clipRef, out float durationSeconds);

    bool TryGetDurationSeconds(string? packId, AnimationClipRef clipRef, out float durationSeconds)
        => TryGetDurationSeconds(clipRef, out durationSeconds);
}

public static class ClipMetadataProviderExtensions
{
    /// <summary>
    /// Resolves clip duration using the cached <see cref="AnimationClipRef.DurationSeconds"/> first,
    /// falling back to <paramref name="provider"/> if omitted.
    /// </summary>
    public static bool TryResolveDurationSeconds(
        this IClipMetadataProvider? provider,
        AnimationClipRef clipRef,
        out float durationSeconds)
        => provider.TryResolveDurationSeconds(packId: null, clipRef, out durationSeconds);

    public static bool TryResolveDurationSeconds(
        this IClipMetadataProvider? provider,
        string? packId,
        AnimationClipRef clipRef,
        out float durationSeconds)
    {
        if (clipRef.DurationSeconds is float cached && float.IsFinite(cached) && cached > 0f)
        {
            durationSeconds = cached;
            return true;
        }

        if (provider is not null &&
            provider.TryGetDurationSeconds(packId, clipRef, out var resolved) &&
            float.IsFinite(resolved) &&
            resolved > 0f)
        {
            durationSeconds = resolved;
            return true;
        }

        durationSeconds = 0f;
        return false;
    }
}
