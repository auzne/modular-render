using System;
using System.Collections.Generic;
using ModularRender.App.Rigging;
using ModularRender.App.Viewport;
using ModularRender.Core.Commands;
using ModularRender.Core.Physics;
using ModularRender.Core.Plugins;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Shared live state, provider delegates, and event-forwarding callbacks passed to lazily instantiated
/// <see cref="SequencerInspectorSectionBase"/> controls hosted by <see cref="SequencerInspectorPanel"/>.
/// </summary>
public sealed class SequencerInspectorContext
{
    private readonly SequencerInspectorPanel _owner;

    public SequencerInspectorContext(
        SequencerInspectorPanel owner,
        CommandHistory history,
        Func<(SceneVec3 Position, SceneVec3 Target, float FovDegrees)> captureViewportCamera,
        Func<float> getPlayheadTime)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        History = history ?? throw new ArgumentNullException(nameof(history));
        CaptureViewportCamera = captureViewportCamera ?? throw new ArgumentNullException(nameof(captureViewportCamera));
        GetPlayheadTime = getPlayheadTime ?? throw new ArgumentNullException(nameof(getPlayheadTime));
    }

    public CommandHistory History { get; }
    public Func<(SceneVec3 Position, SceneVec3 Target, float FovDegrees)> CaptureViewportCamera { get; }
    public Func<float> GetPlayheadTime { get; }

    public SceneProject? Project { get; internal set; }
    public SequencerSelection Selection { get; internal set; }
    public IReadOnlyList<SceneObjectRef> MultiSelection { get; internal set; } = [];
    public bool SuppressEvents { get; internal set; }

    // Providers read dynamically from owner so late-bound providers always take effect.
    public Func<string, SecondaryMotionActorStatus?>? SecondaryMotionStatusProvider => _owner.SecondaryMotionStatusProvider;
    public Func<TimelineEvaluationSample?>? EvaluationSampleProvider => _owner.EvaluationSampleProvider;
    public Func<string, CustomShaderRuntimeStatus?>? CustomShaderStatusProvider => _owner.CustomShaderStatusProvider;
    public Func<string, (LiquidCacheSequenceInfo Source, LiquidCacheSequenceInfo? Preview)?>? LiquidCacheStatusProvider => _owner.LiquidCacheStatusProvider;
    public Func<string, PropDeformationRuntimeStatus?>? PropDeformationStatusProvider => _owner.PropDeformationStatusProvider;
    public Func<string, int?>? ParticleActiveCountProvider => _owner.ParticleActiveCountProvider;
    public Func<(string? Summary, string? Error)>? PostFxStatusProvider => _owner.PostFxStatusProvider;
    public Func<PluginInspectorTargetKind, IReadOnlyList<RegisteredPluginInspectorProperty>>? PluginPropertiesProvider => _owner.PluginPropertiesProvider;

    public void SetHeader(string text) => _owner.SetHeaderText(text);
    public void ShowEmpty(string? text = null) => _owner.ShowEmptyPrompt(text);

    public void ShowCameraDollyPath(string shotId, MotionPathSpline dollySpline, float effectiveDuration) =>
        _owner.ShowCameraDollyPathSection(shotId, dollySpline, effectiveDuration);

    public void RequestRefresh() => _owner.Refresh();

    // Event forwarders
    public void NotifySelectionDeleted() => _owner.RaiseSelectionDeleted();
    public void RequestAddTimelineLayer(string trackId) => _owner.RaiseAddTimelineLayerRequested(trackId);
    public void RequestAddCharacterStateCue(string trackId) => _owner.RaiseAddCharacterStateCueRequested(trackId);
    public void RequestAddCharacterExpressionCue(string trackId) => _owner.RaiseAddCharacterExpressionCueRequested(trackId);
    public void RequestAddCharacterRagdollSpan(string trackId) => _owner.RaiseAddCharacterRagdollSpanRequested(trackId);
    public void RequestAddTransformCue(SceneTransformCueTargetKind kind, string targetId) => _owner.RaiseAddTransformCueRequested(kind, targetId);
    public void RequestAddPathSpline(PathSplineOwnerKind kind, string ownerId) => _owner.RaiseAddPathSplineRequested(kind, ownerId);
    public void RequestAddLightCue(string lightId) => _owner.RaiseAddLightCueRequested(lightId);
    public void RequestJumpToTime(float timeSeconds) => _owner.RaiseJumpToTimeRequested(timeSeconds);
    public void RequestDetectBeatMarkers(string trackId, string clipId) => _owner.RaiseDetectBeatMarkersRequested(trackId, clipId);
    public void RequestSelectTimelineMarker(string markerId) => _owner.RaiseSelectTimelineMarkerRequested(markerId);
    public void RequestRebakeSecondaryMotion(string trackId) => _owner.RaiseRebakeSecondaryMotionRequested(trackId);
    public void RequestRebakeSoftTissue(string trackId) => _owner.RaiseRebakeSoftTissueRequested(trackId);
    public void RequestRebakeRagdoll(string trackId) => _owner.RaiseRebakeRagdollRequested(trackId);
    public void RequestRebakeContactPhysics() => _owner.RaiseRebakeContactPhysicsRequested();
    public void RequestReloadCustomShaders() => _owner.RaiseReloadCustomShadersRequested();
    public void RequestReplaceLiquidCacheFile(string propId) => _owner.RaiseReplaceLiquidCacheFileRequested(propId);
    public void RequestBakeAlembicLiquidPreview(string propId) => _owner.RaiseBakeAlembicLiquidPreviewRequested(propId);
    public void RequestRemapCharacterBones(string trackId) => _owner.RaiseRemapCharacterBonesRequested(trackId);
    public void RequestSaveCameraShotPreset(string shotId) => _owner.RaiseSaveCameraShotPresetRequested(shotId);
    public void RequestSaveCharacterPosePreset(string trackId) => _owner.RaiseSaveCharacterPosePresetRequested(trackId);
    public void RequestMultiSelectionChanged(IReadOnlyList<SceneObjectRef> objects) => _owner.RaiseMultiSelectionChangedRequested(objects);
    public void NotifyPathWaypointSelected(PathSplineOwnerKind ownerKind, string ownerId, string splineId, int waypointIndex) =>
        _owner.RaisePathWaypointSelected(ownerKind, ownerId, splineId, waypointIndex);
    public void NotifyPluginPropertyChanged(string pluginId, PluginPropertyTarget target, string propertyId, string? value) =>
        _owner.RaisePluginPropertyChanged(pluginId, target, propertyId, value);
}
