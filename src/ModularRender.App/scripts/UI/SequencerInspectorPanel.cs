using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.App.Rigging;
using ModularRender.App.Viewport;
using ModularRender.Core.Commands;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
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
/// Context-sensitive inspector inside the Timeline Sequencer dock for editing the selected
/// <see cref="CharacterTrack"/>, <see cref="CameraShot"/> (Director Assist &amp; manual keyframes),
/// <see cref="EnvironmentCue"/> / Lookbook preset, or <see cref="AudioTrackClip"/> via shared <see cref="CommandHistory"/>.
/// </summary>
public sealed partial class SequencerInspectorPanel : PanelContainer
{
    private readonly CommandHistory _history;
    private readonly Func<(SceneVec3 Position, SceneVec3 Target, float FovDegrees)> _captureViewportCamera;
    private readonly Func<float> _getPlayheadTime;

    private SceneProject? _project;
    private SequencerSelection _selection;
    private IReadOnlyList<SceneObjectRef> _multiSelection = [];
    private bool _suppressEvents;

    private readonly VBoxContainer _rootBox;
    private readonly Label _headerLabel;
    private readonly Label _playbackLockBanner;
    private readonly Label _emptyLabel;
    private readonly PlaybackLockUiHelper _playbackLock = new();


    public SequencerInspectorPanel(
        CommandHistory history,
        Func<(SceneVec3 Position, SceneVec3 Target, float FovDegrees)> captureViewportCamera,
        Func<float> getPlayheadTime)
    {
        _history = history ?? throw new ArgumentNullException(nameof(history));
        _captureViewportCamera = captureViewportCamera ?? throw new ArgumentNullException(nameof(captureViewportCamera));
        _getPlayheadTime = getPlayheadTime ?? throw new ArgumentNullException(nameof(getPlayheadTime));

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


        BuildCharacterSection(root);
        BuildCharacterStateCueSection(root);
        BuildCharacterExpressionCueSection(root);
        BuildRagdollSection(root);
        BuildLayerSection(root);
        BuildCameraSection(root);
        BuildEnvironmentSection(root);
        BuildAudioSection(root);
        BuildPropSection(root);
        BuildScenerySection(root);
        BuildLightSections(root);
        BuildSyncSection(root);
        BuildTransformCueSection(root);
        BuildPathSplineSection(root);
        BuildMarkerSection(root);
        BuildMultiSelectSection(root);
        BuildPluginPropertiesSection(root);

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

    public Func<string, SecondaryMotionActorStatus?>? SecondaryMotionStatusProvider { get; set; }
    public Func<TimelineEvaluationSample?>? EvaluationSampleProvider { get; set; }
    public Func<string, CustomShaderRuntimeStatus?>? CustomShaderStatusProvider { get; set; }
    public Func<string, (LiquidCacheSequenceInfo Source, LiquidCacheSequenceInfo? Preview)?>? LiquidCacheStatusProvider { get; set; }
    public Func<string, PropDeformationRuntimeStatus?>? PropDeformationStatusProvider { get; set; }

    public SequencerSelection CurrentSelection => _selection;

    public void RefreshForPlayheadTime()
    {
        if (_project is null || _playbackLock.IsLocked)
            return;

        if (_selection.Kind == SequencerSelectionKind.EnvironmentDefault)
        {
            RefreshPostFxKeyframesUi();
            return;
        }

        if (_selection.Kind is not (SequencerSelectionKind.CharacterTrack or SequencerSelectionKind.SceneProp or SequencerSelectionKind.SceneScenery or SequencerSelectionKind.SceneLight))
            return;

        // Avoid interrupting active typing inside a SpinBox/LineEdit.
        var focus = GetViewport()?.GuiGetFocusOwner();
        if (focus is not null && IsAncestorOf(focus) && focus is LineEdit)
            return;

        Refresh();
    }

    public void Bind(SceneProject? project, SequencerSelection selection)
    {
        _project = project;
        _selection = selection;
        _multiSelection = [];
        Refresh();
    }

    public void BindMultiSelection(
        SceneProject? project,
        SequencerSelection primarySelection,
        IReadOnlyList<SceneObjectRef> selectedObjects)
    {
        _project = project;
        _selection = primarySelection;
        _multiSelection = selectedObjects ?? [];
        Refresh();
    }

    public void Refresh()
    {
        _suppressEvents = true;
        try
        {
            _charBox.Visible = false;
            _charCueBox.Visible = false;
            _charExprCueBox.Visible = false;
            _ragdollBox.Visible = false;
            _transformCueBox.Visible = false;
            _pathBox.Visible = false;
            _layerBox.Visible = false;
            _propBox.Visible = false;
            _sceneryBox.Visible = false;
            _lightBox.Visible = false;
            _lightCueBox.Visible = false;
            _syncBox.Visible = false;
            _camBox.Visible = false;
            _envBox.Visible = false;
            _audioBox.Visible = false;
            _markerBox.Visible = false;
            _multiSelectBox.Visible = false;
            _pluginPropsBox.Visible = false;
            _emptyLabel.Visible = false;

            if (_project is not null && _multiSelection.Count >= 2)
            {
                RefreshMultiSelectInspector();
                return;
            }

            if (_project is null || _selection.Kind == SequencerSelectionKind.None)
            {
                _headerLabel.Text = Loc.T("sequencer_inspector.header");
                _emptyLabel.Visible = true;
                RefreshPluginPropertiesSection();
                return;
            }

            switch (_selection.Kind)
            {
                case SequencerSelectionKind.CharacterTrack:
                    RefreshCharacterInspector();
                    break;
                case SequencerSelectionKind.CharacterLayer:
                    RefreshLayerInspector();
                    break;
                case SequencerSelectionKind.CharacterStateCue:
                    RefreshCharacterStateCueInspector();
                    break;
                case SequencerSelectionKind.CharacterExpressionCue:
                    RefreshCharacterExpressionCueInspector();
                    break;
                case SequencerSelectionKind.CharacterRagdollSpan:
                    RefreshRagdollSpanInspector();
                    break;
                case SequencerSelectionKind.TransformCue:
                    RefreshTransformCueInspector();
                    break;
                case SequencerSelectionKind.PathSpline:
                    RefreshPathSplineInspector();
                    break;
                case SequencerSelectionKind.SceneProp:
                    RefreshPropInspector();
                    break;
                case SequencerSelectionKind.SceneScenery:
                    RefreshSceneryInspector();
                    break;
                case SequencerSelectionKind.SceneLight:
                    RefreshLightInspector();
                    break;
                case SequencerSelectionKind.SceneLightCue:
                    RefreshLightCueInspector();
                    break;
                case SequencerSelectionKind.SyncGroup:
                    RefreshSyncGroupInspector();
                    break;
                case SequencerSelectionKind.CameraShot:
                    RefreshCameraShotInspector();
                    break;
                case SequencerSelectionKind.EnvironmentDefault:
                case SequencerSelectionKind.EnvironmentCue:
                    RefreshEnvironmentInspector();
                    break;
                case SequencerSelectionKind.AudioTrack:
                    if (_selection.TrackId is string audId &&
                        _project.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, audId, StringComparison.Ordinal)) is AudioTrack selAud)
                    {
                        _headerLabel.Text = Loc.Format("sequencer_inspector.header_audio_track", selAud.Name);
                        _emptyLabel.Text = Loc.Format("sequencer_inspector.empty_audio_track", selAud.Name, selAud.Role, selAud.Clips.Count);
                        _emptyLabel.Visible = true;
                    }
                    else
                    {
                        _headerLabel.Text = Loc.T("sequencer_inspector.header");
                        _emptyLabel.Visible = true;
                    }
                    break;
                case SequencerSelectionKind.AudioClip:
                    RefreshAudioClipInspector();
                    break;
                case SequencerSelectionKind.TimelineMarker:
                    RefreshMarkerInspector();
                    break;
                default:
                    _emptyLabel.Visible = true;
                    break;
            }

            RefreshPluginPropertiesSection();
        }
        finally
        {
            _suppressEvents = false;
            _playbackLock.ReapplyIfLocked(_rootBox);
        }
    }

    public void SetPlaybackEditLocked(bool locked)
    {
        _playbackLock.SetLocked(_rootBox, _playbackLockBanner, locked);
    }

    private void PopulateCharacterDropdown(
        OptionButton dropdown,
        List<string?> idStorage,
        string includeAutoLabel,
        string? selectedId)
    {
        dropdown.Clear();
        idStorage.Clear();

        dropdown.AddItem(includeAutoLabel);
        idStorage.Add(null);

        if (_project is null)
            return;

        var selectedIndex = 0;
        for (var i = 0; i < _project.CharacterTracks.Count; i++)
        {
            var ct = _project.CharacterTracks[i];
            dropdown.AddItem(ct.DisplayName);
            idStorage.Add(ct.TrackId);
            if (string.Equals(ct.TrackId, selectedId, StringComparison.Ordinal))
                selectedIndex = i + 1;
        }

        dropdown.Selected = selectedIndex;
    }

    private (HBoxContainer Row, Label Label) CreateTransformCueHintRow()
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        var label = new Label
        {
            Text = Loc.T("sequencer_inspector.keying_transform_cue"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipText = true,
            ThemeTypeVariation = WorkspaceThemeVariations.AccentLabel
        };
        var jumpZeroBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.go_to_start"),
            TooltipText = Loc.T("sequencer_inspector.go_to_start_tooltip")
        };
        jumpZeroBtn.Pressed += () => JumpToTimeRequested?.Invoke(0f);
        row.AddChild(label);
        row.AddChild(jumpZeroBtn);
        return (row, label);
    }

    private static void UpdateTransformCueHintRow(HBoxContainer row, Label label, float playheadTime)
    {
        var cueTime = TransformCueEvaluator.NormalizeCueTime(playheadTime);
        var isCueMode = cueTime > 0f;
        row.Visible = isCueMode;
        if (isCueMode)
            label.Text = Loc.Format("sequencer_inspector.keying_transform_cue_at", $"{cueTime:0.00}");
    }

    private static HBoxContainer MakeRow(string labelText, Control editor)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddChild(new Label
        {
            Text = labelText,
            CustomMinimumSize = new Vector2(72, 0),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 0.85f,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            TooltipText = labelText
        });
        editor.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        editor.SizeFlagsStretchRatio = 1.15f;
        row.AddChild(editor);
        return row;
    }
}
