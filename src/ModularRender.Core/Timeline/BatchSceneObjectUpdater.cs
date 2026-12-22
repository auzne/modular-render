using System;
using System.Collections.Generic;
using System.Linq;
using ModularRender.Core.Commands;
using ModularRender.Core.Interactions;

namespace ModularRender.Core.Timeline;

/// <summary>
/// Kinds of top-level 3D scene objects that participate in multi-object selection and batch updates.
/// </summary>
public enum SceneObjectKind
{
    Character,
    Prop,
    Scenery,
    Light
}

/// <summary>
/// Stable reference to a top-level 3D scene object in a <see cref="SceneProject"/>.
/// </summary>
public readonly record struct SceneObjectRef(SceneObjectKind Kind, string ObjectId);

/// <summary>
/// Aggregated state across a multi-object selection for driving the Batch Inspector UI.
/// </summary>
public sealed record BatchObjectSummary(
    int TotalCount,
    int CharacterCount,
    int PropCount,
    int SceneryCount,
    int LightCount,
    int ScalableCount,
    float AverageScale,
    bool IsScaleMixed,
    SceneVec3 AveragePosition,
    float AverageYawDegrees,
    float AveragePitchDegrees,
    float AverageRollDegrees,
    bool AllVisible,
    bool AllHidden,
    IReadOnlyList<string> DisplayNames);

/// <summary>
/// Pure-C# multi-object selection utilities and atomic <see cref="CompositeCommand"/> builders
/// for batch-updating transforms (scale, position offset/align, rotation), visibility, and deletion
/// across multiple selected characters, props, sceneries, and lights.
/// </summary>
public static class BatchSceneObjectUpdater
{
    public static float ClampScale(SceneObjectKind kind, float scale)
    {
        if (!float.IsFinite(scale))
            return 1.0f;

        return kind switch
        {
            SceneObjectKind.Character => Math.Clamp(scale, 0.05f, 10.0f),
            SceneObjectKind.Prop => Math.Clamp(scale, 0.05f, 100.0f),
            SceneObjectKind.Scenery => Math.Clamp(scale, 0.01f, 500.0f),
            SceneObjectKind.Light => 1.0f,
            _ => Math.Clamp(scale, 0.05f, 100.0f)
        };
    }

    public static IReadOnlyList<SceneObjectRef> GetAllSceneObjects(SceneProject project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var list = new List<SceneObjectRef>(
            project.CharacterTracks.Count + project.Props.Count + project.Sceneries.Count + project.Lights.Count);

        foreach (var ct in project.CharacterTracks)
            list.Add(new SceneObjectRef(SceneObjectKind.Character, ct.TrackId));
        foreach (var prop in project.Props)
            list.Add(new SceneObjectRef(SceneObjectKind.Prop, prop.PropId));
        foreach (var sc in project.Sceneries)
            list.Add(new SceneObjectRef(SceneObjectKind.Scenery, sc.SceneryId));
        foreach (var light in project.Lights)
            list.Add(new SceneObjectRef(SceneObjectKind.Light, light.LightId));

        return list;
    }

    public static IReadOnlyList<SceneObjectRef> FilterExisting(
        SceneProject project,
        IEnumerable<SceneObjectRef> objects)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(objects);

        var seen = new HashSet<SceneObjectRef>();
        var result = new List<SceneObjectRef>();
        foreach (var obj in objects)
        {
            if (string.IsNullOrWhiteSpace(obj.ObjectId) || !seen.Add(obj))
                continue;

            if (TryGetObjectInfo(project, obj, out _, out _, out _))
                result.Add(obj);
        }

        return result;
    }

    public static bool TryGetObjectInfo(
        SceneProject project,
        SceneObjectRef obj,
        out string displayName,
        out SceneTransform transform,
        out bool visible)
    {
        ArgumentNullException.ThrowIfNull(project);

        switch (obj.Kind)
        {
            case SceneObjectKind.Character when project.TryGetCharacterTrack(obj.ObjectId) is CharacterTrack ct:
                displayName = ct.DisplayName;
                transform = ct.InitialTransform;
                visible = ct.Visible;
                return true;

            case SceneObjectKind.Prop when project.TryGetProp(obj.ObjectId) is SceneProp prop:
                displayName = prop.DisplayName;
                transform = prop.Transform;
                visible = prop.Visible;
                return true;

            case SceneObjectKind.Scenery when project.TryGetScenery(obj.ObjectId) is SceneScenery sc:
                displayName = sc.DisplayName;
                transform = sc.Transform;
                visible = sc.Visible;
                return true;

            case SceneObjectKind.Light when project.TryGetLight(obj.ObjectId) is SceneLight light:
                displayName = light.DisplayName;
                transform = light.Transform;
                visible = light.Enabled;
                return true;

            default:
                displayName = string.Empty;
                transform = SceneTransform.Identity;
                visible = false;
                return false;
        }
    }

    public static BatchObjectSummary Summarize(
        SceneProject project,
        IReadOnlyList<SceneObjectRef> objects)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(objects);

        var valid = FilterExisting(project, objects);
        if (valid.Count == 0)
        {
            return new BatchObjectSummary(
                0, 0, 0, 0, 0, 0, 1.0f, false,
                SceneVec3.Zero, 0f, 0f, 0f,
                AllVisible: false, AllHidden: false, DisplayNames: []);
        }

        int charCount = 0, propCount = 0, scCount = 0, lightCount = 0, scalableCount = 0;
        float sumScale = 0f, minScale = float.MaxValue, maxScale = float.MinValue;
        float sumX = 0f, sumY = 0f, sumZ = 0f;
        float sumYaw = 0f, sumPitch = 0f, sumRoll = 0f;
        var allVisible = true;
        var allHidden = true;
        var names = new List<string>(valid.Count);

        foreach (var obj in valid)
        {
            if (!TryGetObjectInfo(project, obj, out var name, out var t, out var vis))
                continue;

            names.Add(name);
            switch (obj.Kind)
            {
                case SceneObjectKind.Character: charCount++; break;
                case SceneObjectKind.Prop: propCount++; break;
                case SceneObjectKind.Scenery: scCount++; break;
                case SceneObjectKind.Light: lightCount++; break;
            }

            if (obj.Kind != SceneObjectKind.Light)
            {
                scalableCount++;
                var s = float.IsFinite(t.Scale) && t.Scale > 0f ? t.Scale : 1.0f;
                sumScale += s;
                if (s < minScale) minScale = s;
                if (s > maxScale) maxScale = s;
            }

            sumX += t.Position.X;
            sumY += t.Position.Y;
            sumZ += t.Position.Z;
            sumYaw += t.YawDegrees;
            sumPitch += t.PitchDegrees;
            sumRoll += t.RollDegrees;
            allVisible &= vis;
            allHidden &= !vis;
        }

        var invTotal = 1f / valid.Count;
        var avgScale = scalableCount > 0 ? MathF.Round(sumScale / scalableCount, 3) : 1.0f;
        var isScaleMixed = scalableCount > 1 && (maxScale - minScale) > 0.002f;

        return new BatchObjectSummary(
            TotalCount: valid.Count,
            CharacterCount: charCount,
            PropCount: propCount,
            SceneryCount: scCount,
            LightCount: lightCount,
            ScalableCount: scalableCount,
            AverageScale: avgScale,
            IsScaleMixed: isScaleMixed,
            AveragePosition: new SceneVec3(
                MathF.Round(sumX * invTotal, 3),
                MathF.Round(sumY * invTotal, 3),
                MathF.Round(sumZ * invTotal, 3)),
            AverageYawDegrees: MathF.Round(sumYaw * invTotal, 1),
            AveragePitchDegrees: MathF.Round(sumPitch * invTotal, 1),
            AverageRollDegrees: MathF.Round(sumRoll * invTotal, 1),
            AllVisible: allVisible,
            AllHidden: allHidden,
            DisplayNames: names);
    }

    public static CompositeCommand? BuildSetUniformScaleCommand(
        SceneProject project,
        IReadOnlyList<SceneObjectRef> objects,
        float targetScale)
    {
        if (!float.IsFinite(targetScale) || targetScale <= 0f)
            return null;

        return BuildTransformBatchCommand(
            project,
            objects,
            $"Set scale {MathF.Round(targetScale, 3):0.###} on selected objects",
            (kind, current) =>
            {
                if (kind == SceneObjectKind.Light)
                    return current;

                var clamped = MathF.Round(ClampScale(kind, targetScale), 3);
                return current with { Scale = clamped };
            });
    }

    public static CompositeCommand? BuildMultiplyScaleCommand(
        SceneProject project,
        IReadOnlyList<SceneObjectRef> objects,
        float multiplier)
    {
        if (!float.IsFinite(multiplier) || multiplier <= 0f || MathF.Abs(multiplier - 1f) < 1e-4f)
            return null;

        return BuildTransformBatchCommand(
            project,
            objects,
            $"Multiply scale x{MathF.Round(multiplier, 3):0.###} on selected objects",
            (kind, current) =>
            {
                if (kind == SceneObjectKind.Light)
                    return current;

                var baseScale = float.IsFinite(current.Scale) && current.Scale > 0f ? current.Scale : 1.0f;
                var clamped = MathF.Round(ClampScale(kind, baseScale * multiplier), 3);
                return current with { Scale = clamped };
            });
    }

    public static CompositeCommand? BuildTranslateOffsetCommand(
        SceneProject project,
        IReadOnlyList<SceneObjectRef> objects,
        SceneVec3 deltaPosition)
    {
        if (!float.IsFinite(deltaPosition.X) || !float.IsFinite(deltaPosition.Y) || !float.IsFinite(deltaPosition.Z))
            return null;

        if (MathF.Abs(deltaPosition.X) < 1e-5f && MathF.Abs(deltaPosition.Y) < 1e-5f && MathF.Abs(deltaPosition.Z) < 1e-5f)
            return null;

        return BuildTransformBatchCommand(
            project,
            objects,
            "Offset position of selected objects",
            (_, current) => current with
            {
                Position = new SceneVec3(
                    MathF.Round(current.Position.X + deltaPosition.X, 3),
                    MathF.Round(current.Position.Y + deltaPosition.Y, 3),
                    MathF.Round(current.Position.Z + deltaPosition.Z, 3))
            });
    }

    public static CompositeCommand? BuildSetPositionAxisCommand(
        SceneProject project,
        IReadOnlyList<SceneObjectRef> objects,
        float? x = null,
        float? y = null,
        float? z = null)
    {
        if (x is null && y is null && z is null)
            return null;

        return BuildTransformBatchCommand(
            project,
            objects,
            "Align selected objects",
            (_, current) => current with
            {
                Position = new SceneVec3(
                    x is float nx && float.IsFinite(nx) ? MathF.Round(nx, 3) : current.Position.X,
                    y is float ny && float.IsFinite(ny) ? MathF.Round(ny, 3) : current.Position.Y,
                    z is float nz && float.IsFinite(nz) ? MathF.Round(nz, 3) : current.Position.Z)
            });
    }

    public static CompositeCommand? BuildRotateOffsetCommand(
        SceneProject project,
        IReadOnlyList<SceneObjectRef> objects,
        float deltaYawDegrees,
        float deltaPitchDegrees = 0f,
        float deltaRollDegrees = 0f)
    {
        if (MathF.Abs(deltaYawDegrees) < 1e-4f && MathF.Abs(deltaPitchDegrees) < 1e-4f && MathF.Abs(deltaRollDegrees) < 1e-4f)
            return null;

        return BuildTransformBatchCommand(
            project,
            objects,
            "Rotate selected objects",
            (_, current) => current with
            {
                YawDegrees = NormalizeDegrees(MathF.Round(current.YawDegrees + deltaYawDegrees, 1)),
                PitchDegrees = NormalizeDegrees(MathF.Round(current.PitchDegrees + deltaPitchDegrees, 1)),
                RollDegrees = NormalizeDegrees(MathF.Round(current.RollDegrees + deltaRollDegrees, 1))
            });
    }

    public static CompositeCommand? BuildSetRotationCommand(
        SceneProject project,
        IReadOnlyList<SceneObjectRef> objects,
        float? yawDegrees = null,
        float? pitchDegrees = null,
        float? rollDegrees = null)
    {
        if (yawDegrees is null && pitchDegrees is null && rollDegrees is null)
            return null;

        return BuildTransformBatchCommand(
            project,
            objects,
            "Set rotation of selected objects",
            (_, current) => current with
            {
                YawDegrees = yawDegrees is float ny && float.IsFinite(ny) ? NormalizeDegrees(MathF.Round(ny, 1)) : current.YawDegrees,
                PitchDegrees = pitchDegrees is float np && float.IsFinite(np) ? NormalizeDegrees(MathF.Round(np, 1)) : current.PitchDegrees,
                RollDegrees = rollDegrees is float nr && float.IsFinite(nr) ? NormalizeDegrees(MathF.Round(nr, 1)) : current.RollDegrees
            });
    }

    public static CompositeCommand? BuildResetRotationAndScaleCommand(
        SceneProject project,
        IReadOnlyList<SceneObjectRef> objects)
    {
        return BuildTransformBatchCommand(
            project,
            objects,
            "Reset rotation & scale of selected objects",
            (_, current) => current with
            {
                YawDegrees = 0f,
                PitchDegrees = 0f,
                RollDegrees = 0f,
                Scale = 1.0f
            });
    }

    public static CompositeCommand? BuildSetVisibilityCommand(
        SceneProject project,
        IReadOnlyList<SceneObjectRef> objects,
        bool visible)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(objects);

        var commands = new List<IEditCommand>();
        foreach (var obj in FilterExisting(project, objects))
        {
            switch (obj.Kind)
            {
                case SceneObjectKind.Character when project.TryGetCharacterTrack(obj.ObjectId) is CharacterTrack ct && ct.Visible != visible:
                    commands.Add(new UpdateCharacterTrackCommand(project, ct with { Visible = visible }));
                    break;
                case SceneObjectKind.Prop when project.TryGetProp(obj.ObjectId) is SceneProp prop && prop.Visible != visible:
                    commands.Add(new UpdateScenePropCommand(project, prop with { Visible = visible }));
                    break;
                case SceneObjectKind.Scenery when project.TryGetScenery(obj.ObjectId) is SceneScenery sc && sc.Visible != visible:
                    commands.Add(new UpdateSceneSceneryCommand(project, sc with { Visible = visible }));
                    break;
                case SceneObjectKind.Light when project.TryGetLight(obj.ObjectId) is SceneLight light && light.Enabled != visible:
                    commands.Add(new UpdateSceneLightCommand(project, light with { Enabled = visible }));
                    break;
            }
        }

        if (commands.Count == 0)
            return null;

        return new CompositeCommand(
            visible ? $"Show {commands.Count} selected objects" : $"Hide {commands.Count} selected objects",
            commands);
    }

    public static CompositeCommand? BuildDeleteSelectedCommand(
        SceneProject project,
        IReadOnlyList<SceneObjectRef> objects)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(objects);

        var commands = new List<IEditCommand>();
        foreach (var obj in FilterExisting(project, objects))
        {
            switch (obj.Kind)
            {
                case SceneObjectKind.Character when project.TryGetCharacterTrack(obj.ObjectId) is not null:
                    commands.Add(new RemoveCharacterTrackCommand(project, obj.ObjectId));
                    break;
                case SceneObjectKind.Prop when project.TryGetProp(obj.ObjectId) is not null:
                    commands.Add(new RemoveScenePropCommand(project, obj.ObjectId));
                    break;
                case SceneObjectKind.Scenery when project.TryGetScenery(obj.ObjectId) is not null:
                    commands.Add(new RemoveSceneSceneryCommand(project, obj.ObjectId));
                    break;
                case SceneObjectKind.Light when project.TryGetLight(obj.ObjectId) is not null:
                    commands.Add(new RemoveSceneLightCommand(project, obj.ObjectId));
                    break;
            }
        }

        if (commands.Count == 0)
            return null;

        return new CompositeCommand($"Delete {commands.Count} selected objects", commands);
    }

    public static CompositeCommand? BuildCommitBatchTransformsCommand(
        SceneProject project,
        IReadOnlyList<(SceneObjectRef Ref, SceneTransform NewTransform)> updates,
        string description)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(updates);

        var commands = new List<IEditCommand>();
        foreach (var (obj, newTransform) in updates)
        {
            switch (obj.Kind)
            {
                case SceneObjectKind.Character when project.TryGetCharacterTrack(obj.ObjectId) is CharacterTrack ct && ct.InitialTransform != newTransform:
                    commands.Add(new UpdateCharacterTrackCommand(project, ct with { InitialTransform = newTransform }));
                    break;
                case SceneObjectKind.Prop when project.TryGetProp(obj.ObjectId) is SceneProp prop && prop.Transform != newTransform:
                    commands.Add(new UpdateScenePropCommand(project, prop with { Transform = newTransform }));
                    break;
                case SceneObjectKind.Scenery when project.TryGetScenery(obj.ObjectId) is SceneScenery sc && sc.Transform != newTransform:
                    commands.Add(new UpdateSceneSceneryCommand(project, sc with { Transform = newTransform }));
                    break;
                case SceneObjectKind.Light when project.TryGetLight(obj.ObjectId) is SceneLight light && light.Transform != newTransform:
                    commands.Add(new UpdateSceneLightCommand(project, light with { Transform = newTransform }));
                    break;
            }
        }

        if (commands.Count == 0)
            return null;

        return new CompositeCommand(description, commands);
    }

    private static CompositeCommand? BuildTransformBatchCommand(
        SceneProject project,
        IReadOnlyList<SceneObjectRef> objects,
        string description,
        Func<SceneObjectKind, SceneTransform, SceneTransform> transformFn)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(objects);

        var updates = new List<(SceneObjectRef Ref, SceneTransform NewTransform)>();
        foreach (var obj in FilterExisting(project, objects))
        {
            if (!TryGetObjectInfo(project, obj, out _, out var current, out _))
                continue;

            var updated = transformFn(obj.Kind, current);
            if (updated != current)
                updates.Add((obj, updated));
        }

        return BuildCommitBatchTransformsCommand(project, updates, description);
    }

    private static float NormalizeDegrees(float degrees)
    {
        var d = degrees % 360f;
        if (d > 180f) d -= 360f;
        if (d < -180f) d += 360f;
        return MathF.Abs(d) < 0.05f ? 0f : d;
    }
}
