using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ModularRender.Core.Interactions;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Physics;

/// <summary>
/// Pure-C# deterministic evaluator for Step 5.2 Object Deformation (deformable couches, beds,
/// cushions, and custom furniture props). Computes exact local-space contact impulses,
/// contact-zone BlendShape weights, and analytical CPU vertex displacement matching
/// <see cref="ObjectDeformationShaderGenerator"/> 1:1 for 3D export and Blender Cycles parity.
/// </summary>
public static class ObjectDeformationSolver
{
    /// <summary>
    /// Standard BlendShape name substrings auto-discovered on custom deformable props when
    /// no explicit <see cref="ObjectDeformationSettings.ContactZones"/> are configured.
    /// </summary>
    private static readonly string[] AutoBlendShapeKeywords =
    [
        "deform", "indent", "sit", "press", "sink", "cushion", "compress", "dent", "weight", "squish", "mattress", "sag"
    ];

    /// <summary>
    /// Deterministically evaluates prop deformation impulses and BlendShape weights at a single instant
    /// from the prop's evaluated world transform, local mesh bounds, settings, and live character contacts.
    /// </summary>
    public static EvaluatedPropDeformation Evaluate(
        SceneProp prop,
        SceneTransform evaluatedPropTransform,
        SceneVec3 localBoundsMin,
        SceneVec3 localBoundsMax,
        IReadOnlyList<DeformationContactPoint>? contacts,
        IReadOnlyList<string>? availableBlendShapeNames = null)
    {
        ArgumentNullException.ThrowIfNull(prop);

        var settings = prop.Deformation;
        if (settings is null || !settings.Enabled)
            return EvaluatedPropDeformation.Inactive;

        var deformDir = NormalizeOrDefault(
            new Vector3(settings.DeformDirectionLocal.X, settings.DeformDirectionLocal.Y, settings.DeformDirectionLocal.Z),
            -Vector3.UnitY);
        var upDir = -deformDir;

        var boundsMin = new Vector3(localBoundsMin.X, localBoundsMin.Y, localBoundsMin.Z);
        var boundsMax = new Vector3(localBoundsMax.X, localBoundsMax.Y, localBoundsMax.Z);
        if (boundsMax.X <= boundsMin.X) { boundsMin.X = -0.5f; boundsMax.X = 0.5f; }
        if (boundsMax.Y <= boundsMin.Y) { boundsMin.Y = 0f; boundsMax.Y = 0.5f; }
        if (boundsMax.Z <= boundsMin.Z) { boundsMin.Z = -0.5f; boundsMax.Z = 0.5f; }

        var inferredSurfaceTopY = settings.SurfaceTopLocalY
            ?? prop.Anchors.FirstOrDefault(a => a.SeatHeightMeters.HasValue)?.SeatHeightMeters
            ?? boundsMax.Y;

        var heightSpan = MathF.Max(0.06f, inferredSurfaceTopY - boundsMin.Y);
        var minDeformHeight = boundsMin.Y + (heightSpan * 0.12f);
        var maxDeformHeight = MathF.Max(minDeformHeight + 0.04f, inferredSurfaceTopY - (heightSpan * 0.05f));

        if (contacts is null || contacts.Count == 0 || settings.MaxIndentDepthMeters <= 1e-5f)
        {
            return new EvaluatedPropDeformation(
                IsActive: true,
                LocalDeformDirection: new SceneVec3(deformDir.X, deformDir.Y, deformDir.Z),
                MinDeformHeight: minDeformHeight,
                MaxDeformHeight: maxDeformHeight,
                MaxActiveDepthMeters: 0f,
                Impulses: [],
                BlendShapeWeights: BuildZeroBlendShapeMap(settings, availableBlendShapeNames));
        }

        var propScale = float.IsFinite(evaluatedPropTransform.Scale) && evaluatedPropTransform.Scale > 1e-4f
            ? evaluatedPropTransform.Scale
            : 1f;
        var invScale = 1f / propScale;
        var propRot = evaluatedPropTransform.GetRotationQuaternion();
        var invPropRot = Quaternion.Inverse(propRot);
        var propOrigin = new Vector3(
            evaluatedPropTransform.Position.X,
            evaluatedPropTransform.Position.Y,
            evaluatedPropTransform.Position.Z);

        var firmness = Math.Clamp(settings.Firmness, 0f, 1f);
        var softnessFactor = 1.0f - (firmness * 0.68f);
        var baseRadius = Math.Clamp(settings.ContactRadiusMeters, 0.05f, 3.0f) * (1.0f - firmness * 0.22f);
        var verticalRange = Math.Clamp(settings.VerticalContactRangeMeters, 0.05f, 2.5f);
        var refWeight = Math.Clamp(settings.ReferenceWeightKg, 5f, 2000f);
        var weightInfluence = Math.Clamp(settings.WeightInfluence, 0f, 2.5f);
        var edgeBulge = Math.Clamp(settings.EdgeBulge, 0f, 1f);
        var maxDepth = Math.Clamp(settings.MaxIndentDepthMeters, 0f, 0.6f);

        var rawImpulses = new List<EvaluatedDeformationImpulse>(contacts.Count);
        var horizPad = baseRadius * 0.75f;

        for (var i = 0; i < contacts.Count; i++)
        {
            var c = contacts[i];
            if (!float.IsFinite(c.WorldPosition.X) || !float.IsFinite(c.WorldPosition.Y) || !float.IsFinite(c.WorldPosition.Z))
                continue;

            var worldPos = new Vector3(c.WorldPosition.X, c.WorldPosition.Y, c.WorldPosition.Z);
            var localPos = Vector3.Transform(worldPos - propOrigin, invPropRot) * invScale;
            var localProbeRadius = MathF.Max(0.05f, c.RadiusMeters * invScale);

            // Check horizontal proximity to the prop's local bounds.
            var clampedX = Math.Clamp(localPos.X, boundsMin.X, boundsMax.X);
            var clampedZ = Math.Clamp(localPos.Z, boundsMin.Z, boundsMax.Z);
            var horizOutsideSq = ((localPos.X - clampedX) * (localPos.X - clampedX)) +
                                 ((localPos.Z - clampedZ) * (localPos.Z - clampedZ));
            var maxHorizReach = horizPad + localProbeRadius;
            if (horizOutsideSq > maxHorizReach * maxHorizReach)
                continue;

            var horizFactor = horizOutsideSq <= 1e-6f
                ? 1.0f
                : SmoothStep(maxHorizReach, 0f, MathF.Sqrt(horizOutsideSq));

            // Vertical proximity relative to the top cushion surface.
            // Characters resting on top (or slightly embedded into the cushion) achieve full contact;
            // feet far below the cushion bottom (e.g., on the floor in front of a chair/couch) fade out cleanly.
            var heightAboveTop = localPos.Y - inferredSurfaceTopY;
            float verticalFactor;
            if (heightAboveTop > verticalRange + localProbeRadius)
            {
                continue;
            }
            else if (heightAboveTop >= 0f)
            {
                verticalFactor = SmoothStep(verticalRange + localProbeRadius, 0f, heightAboveTop);
            }
            else
            {
                var belowTop = -heightAboveTop;
                var allowedSink = MathF.Max(0.28f, heightSpan * 0.80f);
                if (belowTop > allowedSink + 0.16f)
                    continue;
                verticalFactor = belowTop <= allowedSink
                    ? 1.0f
                    : SmoothStep(allowedSink + 0.16f, allowedSink, belowTop);
            }

            if (verticalFactor <= 1e-4f || horizFactor <= 1e-4f)
                continue;

            var weightKg = float.IsFinite(c.WeightKg) && c.WeightKg > 0f ? c.WeightKg : refWeight;
            var loadFrac = Math.Clamp(c.LoadFraction, 0.05f, 1.5f);
            var weightRatio = 1.0f + (weightInfluence * ((weightKg / refWeight) - 1.0f));
            var clampedWeightMult = Math.Clamp(weightRatio, 0.15f, 2.5f);

            var effectiveRadius = Math.Clamp(MathF.Max(baseRadius, localProbeRadius * 1.35f), 0.06f, 3.0f);
            var depth = Math.Clamp(
                maxDepth * verticalFactor * horizFactor * softnessFactor * clampedWeightMult * loadFrac,
                0f,
                maxDepth * 1.85f);

            if (depth <= 1e-4f)
                continue;

            // Project contact anchor onto the top deformable plane along the surface so the radial crater aligns cleanly.
            var contactAnchor = new SceneVec3(
                Math.Clamp(localPos.X, boundsMin.X - (effectiveRadius * 0.35f), boundsMax.X + (effectiveRadius * 0.35f)),
                inferredSurfaceTopY,
                Math.Clamp(localPos.Z, boundsMin.Z - (effectiveRadius * 0.35f), boundsMax.Z + (effectiveRadius * 0.35f)));

            rawImpulses.Add(new EvaluatedDeformationImpulse(contactAnchor, effectiveRadius, depth, edgeBulge));
        }

        // Coalesce overlapping impulses within half a radius so multiple bones at the same spot
        // produce a clean weight-capped indentation rather than excessive linear stacking.
        var merged = CoalesceImpulses(rawImpulses, maxDepth * 1.85f);

        // Deterministic sort: strongest first, then stable spatial tie-break.
        merged.Sort((a, b) =>
        {
            var cmp = b.DepthMeters.CompareTo(a.DepthMeters);
            if (cmp != 0) return cmp;
            cmp = a.LocalPosition.X.CompareTo(b.LocalPosition.X);
            if (cmp != 0) return cmp;
            return a.LocalPosition.Z.CompareTo(b.LocalPosition.Z);
        });

        if (merged.Count > ObjectDeformationSettings.MaxShaderContactPoints)
            merged.RemoveRange(ObjectDeformationSettings.MaxShaderContactPoints, merged.Count - ObjectDeformationSettings.MaxShaderContactPoints);

        var maxActiveDepth = merged.Count > 0 ? merged[0].DepthMeters : 0f;
        var blendWeights = EvaluateBlendShapeWeights(
            settings,
            boundsMin,
            boundsMax,
            inferredSurfaceTopY,
            maxDepth,
            merged,
            availableBlendShapeNames);

        return new EvaluatedPropDeformation(
            IsActive: true,
            LocalDeformDirection: new SceneVec3(deformDir.X, deformDir.Y, deformDir.Z),
            MinDeformHeight: minDeformHeight,
            MaxDeformHeight: maxDeformHeight,
            MaxActiveDepthMeters: maxActiveDepth,
            Impulses: merged,
            BlendShapeWeights: blendWeights);
    }

    /// <summary>
    /// Computes the exact local-space vertex position offset for a vertex in prop local space.
    /// Matches <see cref="ObjectDeformationShaderGenerator.BuildDeformationShaderCode"/> 1:1
    /// for deterministic CPU baking, unit testing, 3D scene export, and Blender Cycles parity.
    /// </summary>
    public static Vector3 EvaluateVertexDisplacement(
        Vector3 propLocalVertex,
        EvaluatedPropDeformation evaluation)
    {
        if (!evaluation.IsActive || evaluation.Impulses.Count == 0)
            return Vector3.Zero;

        var down = NormalizeOrDefault(
            new Vector3(evaluation.LocalDeformDirection.X, evaluation.LocalDeformDirection.Y, evaluation.LocalDeformDirection.Z),
            -Vector3.UnitY);
        var up = -down;

        var height = Vector3.Dot(propLocalVertex, up);
        var heightMask = SmoothStep(evaluation.MinDeformHeight, evaluation.MaxDeformHeight, height);
        if (heightMask <= 1e-4f)
            return Vector3.Zero;

        var totalIndent = 0f;
        for (var i = 0; i < evaluation.Impulses.Count; i++)
        {
            var imp = evaluation.Impulses[i];
            totalIndent += EvaluateSingleImpulseIndent(propLocalVertex, down, imp, heightMask);
        }

        return down * totalIndent;
    }

    /// <summary>
    /// Evaluates the scalar indentation (positive along <paramref name="downDir"/>, negative = rim bulge)
    /// contributed by a single <see cref="EvaluatedDeformationImpulse"/>.
    /// </summary>
    public static float EvaluateSingleImpulseIndent(
        Vector3 propLocalVertex,
        Vector3 downDir,
        EvaluatedDeformationImpulse impulse,
        float heightMask)
    {
        if (impulse.DepthMeters <= 1e-5f || heightMask <= 1e-4f)
            return 0f;

        var pos = new Vector3(impulse.LocalPosition.X, impulse.LocalPosition.Y, impulse.LocalPosition.Z);
        var rel = propLocalVertex - pos;
        var axial = Vector3.Dot(rel, downDir);
        var radial = rel - (downDir * axial);
        var rDist = radial.Length();
        var rad = MathF.Max(impulse.RadiusMeters, 0.02f);
        var u = rDist / rad;
        if (u >= 3.2f)
            return 0f;

        var crater = MathF.Exp(-1.6f * u * u);
        var rimDiff = (u - 1.35f) / 0.40f;
        var rim = MathF.Exp(-0.5f * rimDiff * rimDiff) * Math.Clamp(impulse.EdgeBulge, 0f, 1f) * 0.42f;
        return (crater - rim) * impulse.DepthMeters * heightMask;
    }

    /// <summary>
    /// Returns true if <paramref name="blendShapeName"/> looks like an authored contact-deformation
    /// morph target on a custom furniture mesh (e.g., <c>SitIndent</c>, <c>CushionPress_L</c>, <c>BedSink</c>).
    /// </summary>
    public static bool IsAutoDiscoveredDeformationBlendShape(string? blendShapeName)
    {
        if (string.IsNullOrWhiteSpace(blendShapeName))
            return false;

        foreach (var kw in AutoBlendShapeKeywords)
        {
            if (blendShapeName.Contains(kw, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Clusters per-frame <see cref="EvaluatedPropDeformation"/> snapshots into up to <paramref name="maxClusters"/>
    /// compact spatial basis morph targets so vertex-displacement props export cleanly into glTF 2.0,
    /// Binary FBX, OpenUSD, and Blender Cycles with animated Shape Keys.
    /// </summary>
    public static IReadOnlyList<DeformationExportCluster> BuildExportClusters(
        IReadOnlyList<EvaluatedPropDeformation> frameEvaluations,
        int maxClusters = ObjectDeformationSettings.MaxShaderContactPoints,
        float mergeDistanceMeters = 0.24f)
    {
        if (frameEvaluations is null || frameEvaluations.Count == 0 || maxClusters <= 0)
            return [];

        var frameCount = frameEvaluations.Count;
        var clusterList = new List<(Vector3 SumPos, float WeightSum, float MaxDepth, float RadiusSum, float BulgeSum)>();
        var mergeDistSq = mergeDistanceMeters * mergeDistanceMeters;

        // Pass 1: discover representative spatial contact clusters across all frames.
        for (var f = 0; f < frameCount; f++)
        {
            var eval = frameEvaluations[f];
            if (!eval.IsActive)
                continue;

            foreach (var imp in eval.Impulses)
            {
                if (imp.DepthMeters <= 1e-4f)
                    continue;

                var pos = new Vector3(imp.LocalPosition.X, imp.LocalPosition.Y, imp.LocalPosition.Z);
                var bestIdx = -1;
                var bestDistSq = mergeDistSq;

                for (var c = 0; c < clusterList.Count; c++)
                {
                    var center = clusterList[c].SumPos / clusterList[c].WeightSum;
                    var dSq = Vector3.DistanceSquared(center, pos);
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        bestIdx = c;
                    }
                }

                if (bestIdx >= 0)
                {
                    var cur = clusterList[bestIdx];
                    var w = imp.DepthMeters;
                    clusterList[bestIdx] = (
                        cur.SumPos + (pos * w),
                        cur.WeightSum + w,
                        MathF.Max(cur.MaxDepth, imp.DepthMeters),
                        cur.RadiusSum + (imp.RadiusMeters * w),
                        cur.BulgeSum + (imp.EdgeBulge * w));
                }
                else if (clusterList.Count < maxClusters)
                {
                    var w = imp.DepthMeters;
                    clusterList.Add((pos * w, w, imp.DepthMeters, imp.RadiusMeters * w, imp.EdgeBulge * w));
                }
            }
        }

        if (clusterList.Count == 0)
            return [];

        // Build final representative impulses and solve exact per-frame weights [0..1].
        var result = new List<DeformationExportCluster>(clusterList.Count);
        for (var c = 0; c < clusterList.Count; c++)
        {
            var entry = clusterList[c];
            var invW = 1f / MathF.Max(entry.WeightSum, 1e-6f);
            var center = entry.SumPos * invW;
            var repRadius = MathF.Max(0.06f, entry.RadiusSum * invW);
            var repBulge = Math.Clamp(entry.BulgeSum * invW, 0f, 1f);
            var repMaxDepth = MathF.Max(1e-4f, entry.MaxDepth);

            var weights = new float[frameCount];
            for (var f = 0; f < frameCount; f++)
            {
                var eval = frameEvaluations[f];
                if (!eval.IsActive || eval.Impulses.Count == 0)
                    continue;

                var bestFrameWeight = 0f;
                for (var i = 0; i < eval.Impulses.Count; i++)
                {
                    var imp = eval.Impulses[i];
                    var p = new Vector3(imp.LocalPosition.X, imp.LocalPosition.Y, imp.LocalPosition.Z);
                    var dist = Vector3.Distance(center, p);
                    var spatialFalloff = MathF.Exp(-0.5f * (dist / MathF.Max(repRadius * 0.75f, 0.08f)) * (dist / MathF.Max(repRadius * 0.75f, 0.08f)));
                    var w = (imp.DepthMeters / repMaxDepth) * spatialFalloff;
                    if (w > bestFrameWeight)
                        bestFrameWeight = w;
                }

                weights[f] = Math.Clamp(bestFrameWeight, 0f, 1.5f);
            }

            result.Add(new DeformationExportCluster(
                Name: $"mr_deform_zone_{c}",
                CanonicalImpulse: new EvaluatedDeformationImpulse(
                    new SceneVec3(center.X, center.Y, center.Z),
                    repRadius,
                    repMaxDepth,
                    repBulge),
                FrameWeights: weights));
        }

        return result;
    }

    private static List<EvaluatedDeformationImpulse> CoalesceImpulses(
        List<EvaluatedDeformationImpulse> raw,
        float maxCapDepth)
    {
        if (raw.Count <= 1)
            return raw;

        var merged = new List<EvaluatedDeformationImpulse>(raw.Count);
        for (var i = 0; i < raw.Count; i++)
        {
            var cur = raw[i];
            var curPos = new Vector3(cur.LocalPosition.X, cur.LocalPosition.Y, cur.LocalPosition.Z);
            var absorbed = false;

            for (var j = 0; j < merged.Count; j++)
            {
                var existing = merged[j];
                var exPos = new Vector3(existing.LocalPosition.X, existing.LocalPosition.Y, existing.LocalPosition.Z);
                var mergeThreshold = MathF.Min(existing.RadiusMeters, cur.RadiusMeters) * 0.55f;
                if (Vector3.Distance(curPos, exPos) <= mergeThreshold)
                {
                    var wSum = existing.DepthMeters + cur.DepthMeters;
                    var blendedPos = ((exPos * existing.DepthMeters) + (curPos * cur.DepthMeters)) / MathF.Max(wSum, 1e-6f);
                    // Smooth max + mild additive bonus for overlapping weight on the exact same spot.
                    var combinedDepth = MathF.Min(
                        maxCapDepth,
                        MathF.Max(existing.DepthMeters, cur.DepthMeters) + (MathF.Min(existing.DepthMeters, cur.DepthMeters) * 0.25f));
                    merged[j] = new EvaluatedDeformationImpulse(
                        new SceneVec3(blendedPos.X, blendedPos.Y, blendedPos.Z),
                        MathF.Max(existing.RadiusMeters, cur.RadiusMeters),
                        combinedDepth,
                        MathF.Max(existing.EdgeBulge, cur.EdgeBulge));
                    absorbed = true;
                    break;
                }
            }

            if (!absorbed)
                merged.Add(cur);
        }

        return merged;
    }

    private static Dictionary<string, float> BuildZeroBlendShapeMap(
        ObjectDeformationSettings settings,
        IReadOnlyList<string>? availableBlendShapeNames)
    {
        var map = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        if (settings.ContactZones is { Count: > 0 })
        {
            foreach (var z in settings.ContactZones)
            {
                if (!string.IsNullOrWhiteSpace(z.BlendShapeName))
                    map[z.BlendShapeName] = 0f;
            }
        }

        if (availableBlendShapeNames is { Count: > 0 })
        {
            foreach (var name in availableBlendShapeNames)
            {
                if (IsAutoDiscoveredDeformationBlendShape(name))
                    map.TryAdd(name, 0f);
            }
        }

        return map;
    }

    private static Dictionary<string, float> EvaluateBlendShapeWeights(
        ObjectDeformationSettings settings,
        Vector3 boundsMin,
        Vector3 boundsMax,
        float surfaceTopY,
        float nominalMaxDepth,
        IReadOnlyList<EvaluatedDeformationImpulse> impulses,
        IReadOnlyList<string>? availableBlendShapeNames)
    {
        var weights = BuildZeroBlendShapeMap(settings, availableBlendShapeNames);
        if (impulses.Count == 0 || nominalMaxDepth <= 1e-5f)
            return weights;

        var explicitTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Explicit ContactZones targeting specific BlendShape names.
        if (settings.ContactZones is { Count: > 0 })
        {
            foreach (var zone in settings.ContactZones)
            {
                if (string.IsNullOrWhiteSpace(zone.BlendShapeName))
                    continue;

                explicitTargets.Add(zone.BlendShapeName);
                var zoneCenter = new Vector3(zone.LocalCenter.X, surfaceTopY, zone.LocalCenter.Z);
                var zoneRad = MathF.Max(0.05f, zone.RadiusMeters);
                var zoneMaxDepth = MathF.Max(1e-4f, zone.MaxDepthMeters ?? nominalMaxDepth);

                var best = 0f;
                for (var i = 0; i < impulses.Count; i++)
                {
                    var imp = impulses[i];
                    var p = new Vector3(imp.LocalPosition.X, surfaceTopY, imp.LocalPosition.Z);
                    var dist = Vector3.Distance(zoneCenter, p);
                    var falloff = MathF.Exp(-0.5f * (dist / zoneRad) * (dist / zoneRad));
                    var w = Math.Clamp((imp.DepthMeters / zoneMaxDepth) * falloff, 0f, 1f);
                    if (w > best)
                        best = w;
                }

                weights[zone.BlendShapeName] = MathF.Max(weights.GetValueOrDefault(zone.BlendShapeName), best);
            }
        }

        // 2. Auto-discovered BlendShapes on custom meshes (spatial hints left/right/front/back/center).
        if (availableBlendShapeNames is { Count: > 0 })
        {
            var centerX = (boundsMin.X + boundsMax.X) * 0.5f;
            var centerZ = (boundsMin.Z + boundsMax.Z) * 0.5f;
            var spanX = MathF.Max(0.2f, boundsMax.X - boundsMin.X);
            var spanZ = MathF.Max(0.2f, boundsMax.Z - boundsMin.Z);

            foreach (var bsName in availableBlendShapeNames)
            {
                if (explicitTargets.Contains(bsName) || !IsAutoDiscoveredDeformationBlendShape(bsName))
                    continue;

                var lower = bsName.ToLowerInvariant();
                var targetX = centerX;
                var targetZ = centerZ;
                var zoneRad = MathF.Max(settings.ContactRadiusMeters, MathF.Max(spanX, spanZ) * 0.5f);

                if (lower.Contains("left", StringComparison.Ordinal) || lower.EndsWith("_l", StringComparison.Ordinal))
                {
                    targetX = boundsMin.X + (spanX * 0.25f);
                    zoneRad = MathF.Max(settings.ContactRadiusMeters, spanX * 0.35f);
                }
                else if (lower.Contains("right", StringComparison.Ordinal) || lower.EndsWith("_r", StringComparison.Ordinal))
                {
                    targetX = boundsMax.X - (spanX * 0.25f);
                    zoneRad = MathF.Max(settings.ContactRadiusMeters, spanX * 0.35f);
                }

                if (lower.Contains("front", StringComparison.Ordinal))
                    targetZ = boundsMax.Z - (spanZ * 0.25f);
                else if (lower.Contains("back", StringComparison.Ordinal))
                    targetZ = boundsMin.Z + (spanZ * 0.25f);

                var zoneCenter = new Vector3(targetX, surfaceTopY, targetZ);
                var best = 0f;
                for (var i = 0; i < impulses.Count; i++)
                {
                    var imp = impulses[i];
                    var p = new Vector3(imp.LocalPosition.X, surfaceTopY, imp.LocalPosition.Z);
                    var dist = Vector3.Distance(zoneCenter, p);
                    var falloff = MathF.Exp(-0.5f * (dist / zoneRad) * (dist / zoneRad));
                    var w = Math.Clamp((imp.DepthMeters / nominalMaxDepth) * falloff, 0f, 1f);
                    if (w > best)
                        best = w;
                }

                weights[bsName] = best;
            }
        }

        return weights;
    }

    private static Vector3 NormalizeOrDefault(Vector3 v, Vector3 fallback)
    {
        var lenSq = v.LengthSquared();
        if (!float.IsFinite(lenSq) || lenSq < 1e-8f)
            return fallback;
        return v / MathF.Sqrt(lenSq);
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        if (MathF.Abs(edge1 - edge0) < 1e-6f)
            return x >= edge1 ? 1f : 0f;

        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - (2f * t));
    }
}

/// <summary>
/// Compact spatial morph-target cluster synthesized from per-frame vertex-displacement evaluations
/// for deterministic glTF 2.0 / Binary FBX / OpenUSD / Blender Cycles export parity.
/// </summary>
public sealed record DeformationExportCluster(
    string Name,
    EvaluatedDeformationImpulse CanonicalImpulse,
    float[] FrameWeights);
