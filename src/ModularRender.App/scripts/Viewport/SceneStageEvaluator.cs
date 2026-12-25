using System;
using System.Collections.Generic;
using Godot;
using ModularRender.Core.Export;
using ModularRender.Core.Timeline;

namespace ModularRender.App.Viewport;

/// <summary>
/// Result of a unified two-pass deterministic scene evaluation across all 3D stage controllers.
/// </summary>
public readonly record struct SceneStageEvaluationResult(
    TimelineEvaluationSample Sample,
    EvaluatedEnvironmentState EnvironmentState,
    IReadOnlyDictionary<string, CharacterBoneAnchors> LiveBoneAnchors);

/// <summary>
/// Single source of truth for deterministic two-pass scene evaluation across interactive viewport playback,
/// deterministic video/image rendering, and 3D scene baking so all three pipelines stay strictly identical.
/// </summary>
public static class SceneStageEvaluator
{
    public static SceneStageEvaluationResult EvaluateAndApply(
        CompiledTimeline timeline,
        float timeSeconds,
        CharacterStageController characterStage,
        LookbookViewportController lookbookController,
        OrbitCameraRig? orbitCamera = null,
        PropStageController? propStage = null,
        SceneryStageController? sceneryStage = null,
        LightStageController? lightStage = null,
        PostFxViewportController? postFxController = null,
        CustomShaderStageController? customShaderStage = null,
        SceneProject? project = null,
        Vector3? fallbackCameraWorldPos = null,
        bool applyCamera = true,
        CameraRenderOverride? cameraOverride = null,
        LookbookPresetId? lookbookOverride = null,
        SubViewport? externalPostFxViewport = null)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentNullException.ThrowIfNull(characterStage);
        ArgumentNullException.ThrowIfNull(lookbookController);

        // Pass 1: Evaluate character tracks and pose all 3D skeletons to extract live world Head/Chest anchors.
        var pass1 = timeline.Evaluate(timeSeconds);
        propStage?.ApplyEvaluatedTransforms(pass1);
        sceneryStage?.ApplyEvaluatedTransforms(pass1);
        var liveBoneAnchors = characterStage.ApplyCharacterStates(pass1, fallbackCameraWorldPos);

        // Pass 2: Re-evaluate with live bone anchors only when Director Assist camera shots or an explicit
        // camera override can consume them, avoiding redundant per-frame timeline evaluation otherwise.
        var needsSecondPass = cameraOverride is not null ||
                              (liveBoneAnchors.Count > 0 && pass1.Camera.IsTrackEnabled && pass1.Camera.HasActiveShot);
        var sample = needsSecondPass
            ? timeline.Evaluate(timeSeconds, liveBoneAnchors, cameraOverride: cameraOverride)
            : pass1;

        var envState = lookbookOverride is LookbookPresetId presetOverride
            ? EvaluatedEnvironmentState.FromPreset(presetOverride)
            : sample.Environment;

        if (applyCamera && sample.Camera.IsTrackEnabled && sample.Camera.HasActiveShot)
            orbitCamera?.ApplyEvaluatedCamera(sample.Camera);

        lookbookController.Apply(envState, sample.Camera, characterStage.EnumerateActorMeshes());
        lightStage?.ApplyEvaluatedLights(sample);
        propStage?.ApplyLookbookStyle(envState);
        propStage?.ApplyLiquidState(sample.TimeSeconds, liveBoneAnchors);
        propStage?.ApplyDeformationState(sample, characterStage.LatestDeformationContacts);

        if (postFxController is not null)
        {
            postFxController.Apply(envState);
            if (externalPostFxViewport is not null)
                postFxController.SyncToExternalViewport(externalPostFxViewport);
        }

        if (customShaderStage is not null)
        {
            customShaderStage.Apply(project, sample.TimeSeconds, characterStage, propStage, sceneryStage, sample);
            if (externalPostFxViewport is not null)
                customShaderStage.SyncPostProcessToExternalViewport(externalPostFxViewport);
        }

        return new SceneStageEvaluationResult(sample, envState, liveBoneAnchors);
    }
}
