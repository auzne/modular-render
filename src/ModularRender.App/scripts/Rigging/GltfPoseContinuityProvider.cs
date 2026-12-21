using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularRender.Core.Animations;
using ModularRender.Core.Graph;
using ModularRender.Core.Packs;

namespace ModularRender.App.Rigging;

/// <summary>
/// Samples and caches boundary poses from loaded glTF animation clips via <see cref="GltfHumanoidRigAdapter"/>
/// to compute deterministic <see cref="PoseContinuityScore"/> ratings between modular animations.
/// </summary>
public sealed class GltfPoseContinuityProvider : IPoseContinuityProvider
{
    private readonly GltfHumanoidRigAdapter _rigAdapter;
    private readonly AnimationLibrary _library;
    private readonly IPackAssetResolver _assetResolver;

    private readonly Dictionary<string, AnimationBoundaryPoses?> _boundaryCache = new(StringComparer.Ordinal);
    private readonly Dictionary<(string SourceId, string TargetId), PoseContinuityScore> _scoreCache = new();

    public GltfPoseContinuityProvider(
        GltfHumanoidRigAdapter rigAdapter,
        AnimationLibrary library,
        IPackAssetResolver assetResolver)
    {
        _rigAdapter = rigAdapter ?? throw new ArgumentNullException(nameof(rigAdapter));
        _library = library ?? throw new ArgumentNullException(nameof(library));
        _assetResolver = assetResolver ?? throw new ArgumentNullException(nameof(assetResolver));
    }

    public void Invalidate()
    {
        _boundaryCache.Clear();
        _scoreCache.Clear();
    }

    public PoseContinuityScore? ScoreTransitionById(string sourceId, string targetId)
    {
        if (!_library.TryGetAnimation(sourceId, out var src) || src is null ||
            !_library.TryGetAnimation(targetId, out var dst) || dst is null)
        {
            return null;
        }

        return ScoreTransition(src, dst);
    }

    public PoseContinuityScore? ScoreTransition(ModularAnimation source, ModularAnimation target)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);

        var key = (source.Id, target.Id);
        if (_scoreCache.TryGetValue(key, out var cached))
            return cached;

        var srcPoses = GetOrSampleBoundaryPoses(source);
        var dstPoses = GetOrSampleBoundaryPoses(target);
        if (srcPoses is null || dstPoses is null)
            return null;

        var score = PoseContinuityEvaluator.Evaluate(
            source.Id,
            target.Id,
            srcPoses.ExitPose,
            dstPoses.EntryPose,
            source.AffectedBodyParts,
            target.AffectedBodyParts);

        _scoreCache[key] = score;
        return score;
    }

    public IReadOnlyList<PoseContinuityScore> ScoreAllDirectEdges(CompatibilityGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);

        var results = new List<PoseContinuityScore>();
        foreach (var source in graph.Animations.Values)
        {
            foreach (var edge in graph.GetOutgoingEdges(source.Id))
            {
                if (!graph.Animations.TryGetValue(edge.TargetId, out var target))
                    continue;

                var score = ScoreTransition(source, target);
                if (score is not null)
                    results.Add(score);
            }
        }

        return results;
    }

    /// <summary>
    /// Scores all direct compatible pairs within a single candidate <see cref="AnimationPackManifest"/>
    /// (used by the in-app Pack Creator &amp; Validator before exporting), resolving any intra-pack or
    /// cross-pack animation inheritance first.
    /// </summary>
    public IReadOnlyList<PoseContinuityScore> ScoreCandidatePack(
        AnimationPackManifest manifest,
        Func<string, string?> resolveClipPath,
        AnimationLibrary? externalBaseLibrary = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(resolveClipPath);

        var normalized = manifest.GetNormalizedAnimations();
        if (normalized.Count < 2)
            return [];

        var inheritance = AnimationInheritanceResolver.ResolveAll(normalized, externalBaseLibrary?.Animations);
        var resolvedAnims = inheritance.ResolvedAnimations.Values
            .Where(a => !inheritance.IssuesByAnimationId.ContainsKey(a.Id) && a.Main is not null)
            .OrderBy(a => a.Id, StringComparer.Ordinal)
            .ToArray();
        if (resolvedAnims.Length < 2)
            return [];

        var graph = CompatibilityGraph.Build(resolvedAnims);
        var tempPoses = new Dictionary<string, AnimationBoundaryPoses>(StringComparer.Ordinal);
        foreach (var anim in resolvedAnims)
        {
            var sampled = SampleAnimationBoundaryPoses(anim, (packId, relPath) =>
            {
                if (string.IsNullOrWhiteSpace(packId) ||
                    string.Equals(packId, manifest.PackId, StringComparison.Ordinal))
                {
                    var local = resolveClipPath(relPath);
                    if (!string.IsNullOrWhiteSpace(local))
                        return local;
                }

                if (_assetResolver.TryResolveFilePath(packId, relPath, out var external) &&
                    !string.IsNullOrWhiteSpace(external) &&
                    File.Exists(external))
                {
                    return external;
                }

                return File.Exists(relPath) ? relPath : null;
            });
            if (sampled is not null)
                tempPoses[anim.Id] = sampled;
        }

        var scores = new List<PoseContinuityScore>();
        foreach (var src in resolvedAnims)
        {
            if (!tempPoses.TryGetValue(src.Id, out var srcPose))
                continue;

            foreach (var edge in graph.GetOutgoingEdges(src.Id))
            {
                if (!graph.Animations.TryGetValue(edge.TargetId, out var dst) ||
                    !tempPoses.TryGetValue(dst.Id, out var dstPose))
                {
                    continue;
                }

                scores.Add(PoseContinuityEvaluator.Evaluate(
                    src.Id,
                    dst.Id,
                    srcPose.ExitPose,
                    dstPose.EntryPose,
                    src.AffectedBodyParts,
                    dst.AffectedBodyParts));
            }
        }

        return scores;
    }

    private AnimationBoundaryPoses? GetOrSampleBoundaryPoses(ModularAnimation anim)
    {
        if (_boundaryCache.TryGetValue(anim.Id, out var cached))
            return cached;

        var sampled = SampleAnimationBoundaryPoses(anim, (packId, relPath) =>
        {
            var effectivePack = string.IsNullOrWhiteSpace(packId) ? anim.PackId : packId;
            if (_assetResolver.TryResolveFilePath(effectivePack, relPath, out var resolved) &&
                !string.IsNullOrWhiteSpace(resolved) &&
                File.Exists(resolved))
            {
                return resolved;
            }

            return File.Exists(relPath) ? relPath : null;
        });

        _boundaryCache[anim.Id] = sampled;
        return sampled;
    }

    private AnimationBoundaryPoses? SampleAnimationBoundaryPoses(
        ModularAnimation anim,
        Func<string?, string, string?> resolveClipPath)
    {
        var neutralPoints = anim.NeutralPoints;
        var entryNeutral = neutralPoints.Count > 0 ? neutralPoints[0] : 0f;
        var exitNeutral = neutralPoints.Count > 0 ? neutralPoints[0] : 1f;

        BoundaryPoseSnapshot? entryPose = null;
        if (anim.Enter is not null)
        {
            var enterPath = resolveClipPath(anim.Enter.SourcePackId ?? anim.PackId, anim.Enter.File);
            if (enterPath is not null)
                entryPose = _rigAdapter.SampleCanonicalBoundaryPose(enterPath, anim.Enter.Clip, 0f, anim.Enter.TrimStartSeconds, anim.Enter.TrimEndSeconds);
        }

        if (entryPose is null && anim.Main is not null)
        {
            var mainPath = resolveClipPath(anim.Main.SourcePackId ?? anim.PackId, anim.Main.File);
            if (mainPath is not null)
                entryPose = _rigAdapter.SampleCanonicalBoundaryPose(mainPath, anim.Main.Clip, entryNeutral, anim.Main.TrimStartSeconds, anim.Main.TrimEndSeconds);
        }

        BoundaryPoseSnapshot? exitPose = null;
        if (anim.Exit is not null)
        {
            var exitPath = resolveClipPath(anim.Exit.SourcePackId ?? anim.PackId, anim.Exit.File);
            if (exitPath is not null)
                exitPose = _rigAdapter.SampleCanonicalBoundaryPose(exitPath, anim.Exit.Clip, 1f, anim.Exit.TrimStartSeconds, anim.Exit.TrimEndSeconds);
        }
        else if (anim.Enter is not null)
        {
            // ModularAnimation convention: omitted exit clip plays enter in reverse -> ends at enter t=0.
            var enterPath = resolveClipPath(anim.Enter.SourcePackId ?? anim.PackId, anim.Enter.File);
            if (enterPath is not null)
                exitPose = _rigAdapter.SampleCanonicalBoundaryPose(enterPath, anim.Enter.Clip, 0f, anim.Enter.TrimStartSeconds, anim.Enter.TrimEndSeconds);
        }

        if (exitPose is null && anim.Main is not null)
        {
            var mainPath = resolveClipPath(anim.Main.SourcePackId ?? anim.PackId, anim.Main.File);
            if (mainPath is not null)
                exitPose = _rigAdapter.SampleCanonicalBoundaryPose(mainPath, anim.Main.Clip, anim.Loop ? exitNeutral : 1f, anim.Main.TrimStartSeconds, anim.Main.TrimEndSeconds);
        }

        if (entryPose is null || exitPose is null)
            return null;

        return new AnimationBoundaryPoses(anim.Id, entryPose, exitPose);
    }
}
