using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.App.Viewport;
using ModularRender.Core.Commands;
using ModularRender.Core.Physics;
using ModularRender.Core.Plugins;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

public enum SequencerSelectionKind
{
    None,
    CharacterTrack,
    CharacterLayer,
    CharacterStateCue,
    CharacterExpressionCue,
    CharacterRagdollSpan,
    TransformCue,
    PathSpline,
    SceneProp,
    SceneScenery,
    SceneLight,
    SceneLightCue,
    SyncGroup,
    CameraShot,
    EnvironmentDefault,
    EnvironmentCue,
    AudioTrack,
    AudioClip,
    TimelineMarker
}

public readonly record struct SequencerSelection(
    SequencerSelectionKind Kind,
    string? TrackId = null,
    string? ItemId = null,
    SceneTransformCueTargetKind TargetKind = SceneTransformCueTargetKind.Character);

/// <summary>
/// Context-sensitive inspector inside the Timeline Sequencer dock that lazily instantiates independent
/// <see cref="SequencerInspectorSectionBase"/> controls on demand for editing the selected
/// <see cref="CharacterTrack"/>, <see cref="CameraShot"/>, <see cref="EnvironmentCue"/>,
/// <see cref="AudioTrackClip"/>, world objects, cues, splines, multi-selection, and plugin properties
/// via shared <see cref="CommandHistory"/>.
/// </summary>
public sealed partial class SequencerInspectorPanel : PanelContainer
{
    private readonly SequencerInspectorContext _context;
    private readonly VBoxContainer _rootBox;
    private readonly Label _headerLabel;
    private readonly Label _playbackLockBanner;
    private readonly Label _emptyLabel;
    private readonly VBoxContainer _sectionsHost;
    private readonly VBoxContainer _pluginSectionHost;
    private readonly PlaybackLockUiHelper _playbackLock = new();
    private readonly List<SequencerInspectorSectionBase> _instantiatedSections = [];

    // Lazily instantiated section controls (0 created at startup)
    private CharacterInspectorSection? _characterSection;
    private CharacterLayerInspectorSection? _layerSection;
    private CharacterStateCueInspectorSection? _charStateCueSection;
    private CharacterExpressionCueInspectorSection? _charExprCueSection;
    private RagdollSpanInspectorSection? _ragdollSection;
    private CameraShotInspectorSection? _cameraSection;
    private EnvironmentInspectorSection? _environmentSection;
    private AudioClipInspectorSection? _audioSection;
    private TimelineMarkerInspectorSection? _markerSection;
    private ScenePropInspectorSection? _propSection;
    private SceneSceneryInspectorSection? _scenerySection;
    private SceneLightInspectorSection? _lightSection;
    private SceneLightCueInspectorSection? _lightCueSection;
    private SyncGroupInspectorSection? _syncSection;
    private TransformCueInspectorSection? _transformCueSection;
    private PathSplineInspectorSection? _pathSplineSection;
    private MultiSelectInspectorSection? _multiSelectSection;
    private PluginPropertiesInspectorSection? _pluginPropsSection;

    private (PathSplineOwnerKind OwnerKind, string OwnerId, string PathId, int WaypointIndex)? _pendingViewportWaypoint;

    public SequencerInspectorPanel(
        CommandHistory history,
        Func<(SceneVec3 Position, SceneVec3 Target, float FovDegrees)> captureViewportCamera,
        Func<float> getPlayheadTime)
    {
        _context = new SequencerInspectorContext(this, history, captureViewportCamera, getPlayheadTime);

        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;

        var scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
            FollowFocus = false
        };
        AddChild(scroll);

        var root = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rootBox = root;
        scroll.AddChild(root);

        _headerLabel = new Label
        {
            Text = Loc.T("sequencer_inspector.header"),
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };
        root.AddChild(_headerLabel);

        _playbackLockBanner = PlaybackLockUiHelper.CreateLockBanner(Loc.T("sequencer_inspector.playback_locked_banner"));
        root.AddChild(_playbackLockBanner);

        _emptyLabel = new Label
        {
            Text = Loc.T("sequencer_inspector.empty_prompt"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        root.AddChild(_emptyLabel);

        _sectionsHost = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        root.AddChild(_sectionsHost);

        _pluginSectionHost = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        root.AddChild(_pluginSectionHost);

        WorkspaceDockHost.ApplyResponsiveSizing(root);
    }

    public override void _EnterTree()
    {
        WorkspaceThemeManager.ThemeChanged += OnWorkspaceThemeChanged;
        OnWorkspaceThemeChanged(WorkspaceThemeManager.CurrentPalette);
    }

    public override void _ExitTree()
    {
        WorkspaceThemeManager.ThemeChanged -= OnWorkspaceThemeChanged;
    }

    private void OnWorkspaceThemeChanged(WorkspaceThemePalette _)
    {
        Refresh();
    }

    public event Action? SelectionDeleted;
    public event Action<string>? AddTimelineLayerRequested;
    public event Action<string>? AddCharacterStateCueRequested;
    public event Action<string>? AddCharacterExpressionCueRequested;
    public event Action<string>? AddCharacterRagdollSpanRequested;
    public event Action<SceneTransformCueTargetKind, string>? AddTransformCueRequested;
    public event Action<PathSplineOwnerKind, string>? AddPathSplineRequested;
    public event Action<string>? AddLightCueRequested;
    public event Action<float>? JumpToTimeRequested;
    public event Action<string, string>? DetectBeatMarkersRequested;
    public event Action<string>? SelectTimelineMarkerRequested;
    public event Action<string>? RebakeSecondaryMotionRequested;
    public event Action<string>? RebakeSoftTissueRequested;
    public event Action<string>? RebakeRagdollRequested;
    public event Action? RebakeContactPhysicsRequested;
    public event Action? ReloadCustomShadersRequested;
    public event Action<string>? ReplaceLiquidCacheFileRequested;
    public event Action<string>? BakeAlembicLiquidPreviewRequested;
    public event Action<string>? RemapCharacterBonesRequested;
    public event Action<string>? SaveCameraShotPresetRequested;
    public event Action<string>? SaveCharacterPosePresetRequested;
    public event Action<IReadOnlyList<SceneObjectRef>>? MultiSelectionChangedRequested;
    public event Action<PathSplineOwnerKind, string, string, int>? PathWaypointSelected;
    public event Action<string, PluginPropertyTarget, string, string?>? PluginPropertyChanged;

    public Func<string, SecondaryMotionActorStatus?>? SecondaryMotionStatusProvider { get; set; }
    public Func<TimelineEvaluationSample?>? EvaluationSampleProvider { get; set; }
    public Func<string, CustomShaderRuntimeStatus?>? CustomShaderStatusProvider { get; set; }
    public Func<string, (LiquidCacheSequenceInfo Source, LiquidCacheSequenceInfo? Preview)?>? LiquidCacheStatusProvider { get; set; }
    public Func<string, PropDeformationRuntimeStatus?>? PropDeformationStatusProvider { get; set; }
    public Func<string, int?>? ParticleActiveCountProvider { get; set; }
    public Func<(string? Summary, string? Error)>? PostFxStatusProvider { get; set; }
    public Func<PluginInspectorTargetKind, IReadOnlyList<RegisteredPluginInspectorProperty>>? PluginPropertiesProvider { get; set; }

    public SequencerSelection CurrentSelection => _context.Selection;

    public static PluginPropertyTarget ResolvePluginPropertyTarget(SequencerSelection selection)
    {
        return selection.Kind switch
        {
            SequencerSelectionKind.CharacterTrack or
            SequencerSelectionKind.CharacterLayer or
            SequencerSelectionKind.CharacterStateCue or
            SequencerSelectionKind.CharacterExpressionCue or
            SequencerSelectionKind.CharacterRagdollSpan when !string.IsNullOrWhiteSpace(selection.TrackId)
                => new PluginPropertyTarget(PluginInspectorTargetKind.Character, selection.TrackId!),

            SequencerSelectionKind.SceneProp when !string.IsNullOrWhiteSpace(selection.ItemId)
                => new PluginPropertyTarget(PluginInspectorTargetKind.Prop, selection.ItemId!),

            SequencerSelectionKind.SceneScenery when !string.IsNullOrWhiteSpace(selection.ItemId)
                => new PluginPropertyTarget(PluginInspectorTargetKind.Scenery, selection.ItemId!),

            SequencerSelectionKind.SceneLight or SequencerSelectionKind.SceneLightCue when !string.IsNullOrWhiteSpace(selection.TrackId ?? selection.ItemId)
                => new PluginPropertyTarget(PluginInspectorTargetKind.Light, selection.TrackId ?? selection.ItemId!),

            SequencerSelectionKind.CameraShot when !string.IsNullOrWhiteSpace(selection.ItemId)
                => new PluginPropertyTarget(PluginInspectorTargetKind.Camera, selection.ItemId!),

            SequencerSelectionKind.EnvironmentDefault or SequencerSelectionKind.EnvironmentCue
                => new PluginPropertyTarget(PluginInspectorTargetKind.Environment, selection.ItemId ?? "__environment__"),

            SequencerSelectionKind.AudioTrack or SequencerSelectionKind.AudioClip when !string.IsNullOrWhiteSpace(selection.TrackId ?? selection.ItemId)
                => new PluginPropertyTarget(PluginInspectorTargetKind.Audio, selection.TrackId ?? selection.ItemId!),

            SequencerSelectionKind.TimelineMarker when !string.IsNullOrWhiteSpace(selection.ItemId)
                => new PluginPropertyTarget(PluginInspectorTargetKind.Marker, selection.ItemId!),

            _ => PluginPropertyTarget.Project
        };
    }

    public void SelectPathWaypointFromViewport(PathSplineOwnerKind ownerKind, string ownerId, string pathId, int waypointIndex)
    {
        if (_pathSplineSection is not null)
        {
            _pathSplineSection.SetSelectedWaypointFromViewport(ownerKind, ownerId, pathId, waypointIndex);
            if (_pathSplineSection.Visible)
                Refresh();
        }
        else
        {
            _pendingViewportWaypoint = (ownerKind, ownerId, pathId, waypointIndex);
        }
    }

    public void RefreshForPlayheadTime()
    {
        if (_context.Project is null || _playbackLock.IsLocked)
            return;

        if (_context.Selection.Kind == SequencerSelectionKind.EnvironmentDefault)
        {
            _environmentSection?.RefreshPostFxKeyframes();
            return;
        }

        if (_context.Selection.Kind is not (SequencerSelectionKind.CharacterTrack or SequencerSelectionKind.SceneProp or SequencerSelectionKind.SceneScenery or SequencerSelectionKind.SceneLight))
            return;

        // Avoid interrupting active typing inside a SpinBox/LineEdit.
        var focus = GetViewport()?.GuiGetFocusOwner();
        if (focus is not null && IsAncestorOf(focus) && focus is LineEdit)
            return;

        Refresh();
    }

    public void Bind(SceneProject? project, SequencerSelection selection)
    {
        _context.Project = project;
        _context.Selection = selection;
        _context.MultiSelection = [];
        Refresh();
    }

    public void BindMultiSelection(
        SceneProject? project,
        SequencerSelection primarySelection,
        IReadOnlyList<SceneObjectRef> selectedObjects)
    {
        _context.Project = project;
        _context.Selection = primarySelection;
        _context.MultiSelection = selectedObjects ?? [];
        Refresh();
    }

    public void Refresh()
    {
        _context.SuppressEvents = true;
        try
        {
            for (var i = 0; i < _instantiatedSections.Count; i++)
                _instantiatedSections[i].Visible = false;
            if (_pluginPropsSection is not null)
                _pluginPropsSection.Visible = false;
            _emptyLabel.Visible = false;

            var project = _context.Project;
            if (project is not null && _context.MultiSelection.Count >= 2)
            {
                GetOrCreateSection(ref _multiSelectSection, static ctx => new MultiSelectInspectorSection(ctx)).Refresh();
                return;
            }

            if (project is null || _context.Selection.Kind == SequencerSelectionKind.None)
            {
                _headerLabel.Text = Loc.T("sequencer_inspector.header");
                ShowEmptyPrompt();
                RefreshPluginPropertiesSection();
                return;
            }

            switch (_context.Selection.Kind)
            {
                case SequencerSelectionKind.CharacterTrack:
                    GetOrCreateSection(ref _characterSection, static ctx => new CharacterInspectorSection(ctx)).Refresh();
                    break;
                case SequencerSelectionKind.CharacterLayer:
                    GetOrCreateSection(ref _layerSection, static ctx => new CharacterLayerInspectorSection(ctx)).Refresh();
                    break;
                case SequencerSelectionKind.CharacterStateCue:
                    GetOrCreateSection(ref _charStateCueSection, static ctx => new CharacterStateCueInspectorSection(ctx)).Refresh();
                    break;
                case SequencerSelectionKind.CharacterExpressionCue:
                    GetOrCreateSection(ref _charExprCueSection, static ctx => new CharacterExpressionCueInspectorSection(ctx)).Refresh();
                    break;
                case SequencerSelectionKind.CharacterRagdollSpan:
                    GetOrCreateSection(ref _ragdollSection, static ctx => new RagdollSpanInspectorSection(ctx)).Refresh();
                    break;
                case SequencerSelectionKind.TransformCue:
                    GetOrCreateSection(ref _transformCueSection, static ctx => new TransformCueInspectorSection(ctx)).Refresh();
                    break;
                case SequencerSelectionKind.PathSpline:
                    GetOrCreatePathSplineSection().Refresh();
                    break;
                case SequencerSelectionKind.SceneProp:
                    GetOrCreateSection(ref _propSection, static ctx => new ScenePropInspectorSection(ctx)).Refresh();
                    break;
                case SequencerSelectionKind.SceneScenery:
                    GetOrCreateSection(ref _scenerySection, static ctx => new SceneSceneryInspectorSection(ctx)).Refresh();
                    break;
                case SequencerSelectionKind.SceneLight:
                    GetOrCreateSection(ref _lightSection, static ctx => new SceneLightInspectorSection(ctx)).Refresh();
                    break;
                case SequencerSelectionKind.SceneLightCue:
                    GetOrCreateSection(ref _lightCueSection, static ctx => new SceneLightCueInspectorSection(ctx)).Refresh();
                    break;
                case SequencerSelectionKind.SyncGroup:
                    GetOrCreateSection(ref _syncSection, static ctx => new SyncGroupInspectorSection(ctx)).Refresh();
                    break;
                case SequencerSelectionKind.CameraShot:
                    GetOrCreateSection(ref _cameraSection, static ctx => new CameraShotInspectorSection(ctx)).Refresh();
                    break;
                case SequencerSelectionKind.EnvironmentDefault:
                case SequencerSelectionKind.EnvironmentCue:
                    GetOrCreateSection(ref _environmentSection, static ctx => new EnvironmentInspectorSection(ctx)).Refresh();
                    break;
                case SequencerSelectionKind.AudioTrack:
                    if (_context.Selection.TrackId is string audId &&
                        project.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, audId, StringComparison.Ordinal)) is AudioTrack selAud)
                    {
                        _headerLabel.Text = Loc.Format("sequencer_inspector.header_audio_track", selAud.Name);
                        ShowEmptyPrompt(Loc.Format("sequencer_inspector.empty_audio_track", selAud.Name, selAud.Role, selAud.Clips.Count));
                    }
                    else
                    {
                        _headerLabel.Text = Loc.T("sequencer_inspector.header");
                        ShowEmptyPrompt();
                    }
                    break;
                case SequencerSelectionKind.AudioClip:
                    GetOrCreateSection(ref _audioSection, static ctx => new AudioClipInspectorSection(ctx)).Refresh();
                    break;
                case SequencerSelectionKind.TimelineMarker:
                    GetOrCreateSection(ref _markerSection, static ctx => new TimelineMarkerInspectorSection(ctx)).Refresh();
                    break;
                default:
                    ShowEmptyPrompt();
                    break;
            }

            RefreshPluginPropertiesSection();
        }
        finally
        {
            _context.SuppressEvents = false;
            _playbackLock.ReapplyIfLocked(_rootBox);
        }
    }

    public void SetPlaybackEditLocked(bool locked)
    {
        _playbackLock.SetLocked(_rootBox, _playbackLockBanner, locked);
    }

    private T GetOrCreateSection<T>(ref T? field, Func<SequencerInspectorContext, T> factory)
        where T : SequencerInspectorSectionBase
    {
        if (field is not null)
            return field;

        field = factory(_context);
        _sectionsHost.AddChild(field);
        _instantiatedSections.Add(field);
        WorkspaceDockHost.ApplyResponsiveSizing(field);
        return field;
    }

    private PathSplineInspectorSection GetOrCreatePathSplineSection()
    {
        var createdNow = _pathSplineSection is null;
        var section = GetOrCreateSection(ref _pathSplineSection, static ctx => new PathSplineInspectorSection(ctx));
        if (createdNow && _pendingViewportWaypoint is var (ownerKind, ownerId, pathId, wpIdx))
        {
            _pendingViewportWaypoint = null;
            section.SetSelectedWaypointFromViewport(ownerKind, ownerId, pathId, wpIdx);
        }
        return section;
    }

    private void RefreshPluginPropertiesSection()
    {
        if (_context.Project is null || PluginPropertiesProvider is null)
        {
            _pluginPropsSection?.ClearAndHide();
            return;
        }

        var target = ResolvePluginPropertyTarget(_context.Selection);
        var props = PluginPropertiesProvider(target.TargetKind);
        if (props.Count == 0)
        {
            _pluginPropsSection?.ClearAndHide();
            return;
        }

        if (_pluginPropsSection is null)
        {
            _pluginPropsSection = new PluginPropertiesInspectorSection(_context);
            _pluginSectionHost.AddChild(_pluginPropsSection);
            WorkspaceDockHost.ApplyResponsiveSizing(_pluginPropsSection);
        }

        _pluginPropsSection.RefreshWithProperties(target, props);
    }

    // Internal hooks invoked by SequencerInspectorContext
    internal void SetHeaderText(string text) => _headerLabel.Text = text;

    internal void ShowEmptyPrompt(string? text = null)
    {
        _emptyLabel.Text = text ?? Loc.T("sequencer_inspector.empty_prompt");
        _emptyLabel.Visible = true;
    }

    internal void ShowCameraDollyPathSection(string shotId, MotionPathSpline dollySpline, float effectiveDuration)
    {
        var pathSection = GetOrCreatePathSplineSection();
        _sectionsHost.MoveChild(pathSection, _sectionsHost.GetChildCount() - 1);
        pathSection.Populate(
            PathSplineOwnerKind.CameraShot,
            shotId,
            dollySpline,
            effectiveDuration,
            isCameraDolly: true);
    }

    internal void RaiseSelectionDeleted() => SelectionDeleted?.Invoke();
    internal void RaiseAddTimelineLayerRequested(string trackId) => AddTimelineLayerRequested?.Invoke(trackId);
    internal void RaiseAddCharacterStateCueRequested(string trackId) => AddCharacterStateCueRequested?.Invoke(trackId);
    internal void RaiseAddCharacterExpressionCueRequested(string trackId) => AddCharacterExpressionCueRequested?.Invoke(trackId);
    internal void RaiseAddCharacterRagdollSpanRequested(string trackId) => AddCharacterRagdollSpanRequested?.Invoke(trackId);
    internal void RaiseAddTransformCueRequested(SceneTransformCueTargetKind kind, string targetId) => AddTransformCueRequested?.Invoke(kind, targetId);
    internal void RaiseAddPathSplineRequested(PathSplineOwnerKind kind, string ownerId) => AddPathSplineRequested?.Invoke(kind, ownerId);
    internal void RaiseAddLightCueRequested(string lightId) => AddLightCueRequested?.Invoke(lightId);
    internal void RaiseJumpToTimeRequested(float timeSeconds) => JumpToTimeRequested?.Invoke(timeSeconds);
    internal void RaiseDetectBeatMarkersRequested(string trackId, string clipId) => DetectBeatMarkersRequested?.Invoke(trackId, clipId);
    internal void RaiseSelectTimelineMarkerRequested(string markerId) => SelectTimelineMarkerRequested?.Invoke(markerId);
    internal void RaiseRebakeSecondaryMotionRequested(string trackId) => RebakeSecondaryMotionRequested?.Invoke(trackId);
    internal void RaiseRebakeSoftTissueRequested(string trackId) => RebakeSoftTissueRequested?.Invoke(trackId);
    internal void RaiseRebakeRagdollRequested(string trackId) => RebakeRagdollRequested?.Invoke(trackId);
    internal void RaiseRebakeContactPhysicsRequested() => RebakeContactPhysicsRequested?.Invoke();
    internal void RaiseReloadCustomShadersRequested() => ReloadCustomShadersRequested?.Invoke();
    internal void RaiseReplaceLiquidCacheFileRequested(string propId) => ReplaceLiquidCacheFileRequested?.Invoke(propId);
    internal void RaiseBakeAlembicLiquidPreviewRequested(string propId) => BakeAlembicLiquidPreviewRequested?.Invoke(propId);
    internal void RaiseRemapCharacterBonesRequested(string trackId) => RemapCharacterBonesRequested?.Invoke(trackId);
    internal void RaiseSaveCameraShotPresetRequested(string shotId) => SaveCameraShotPresetRequested?.Invoke(shotId);
    internal void RaiseSaveCharacterPosePresetRequested(string trackId) => SaveCharacterPosePresetRequested?.Invoke(trackId);
    internal void RaiseMultiSelectionChangedRequested(IReadOnlyList<SceneObjectRef> objects) => MultiSelectionChangedRequested?.Invoke(objects);
    internal void RaisePathWaypointSelected(PathSplineOwnerKind ownerKind, string ownerId, string splineId, int waypointIndex) =>
        PathWaypointSelected?.Invoke(ownerKind, ownerId, splineId, waypointIndex);
    internal void RaisePluginPropertyChanged(string pluginId, PluginPropertyTarget target, string propertyId, string? value) =>
        PluginPropertyChanged?.Invoke(pluginId, target, propertyId, value);
}
