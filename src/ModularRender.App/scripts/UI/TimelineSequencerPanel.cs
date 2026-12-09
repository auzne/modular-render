using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using ModularRender.App.Viewport;
using ModularRender.Core.Animations;
using ModularRender.Core.Commands;
using ModularRender.Core.Compiler;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;
using CoreAnimationLibrary = ModularRender.Core.Packs.AnimationLibrary;

namespace ModularRender.App.UI;

/// <summary>
/// Interactive Phase 2 Multi-Track Timeline Sequencer dock synchronizing per-character compiled
/// <see cref="ModularRender.Core.SceneGraph.SceneFlowGraph"/> tracks, Director Assist &amp; keyframed
/// camera shots, Lookbook lighting/environment cues, and audio tracks with shared Undo/Redo.
/// </summary>
public sealed partial class TimelineSequencerPanel : PanelContainer
{
    public const float RulerHeight = 28f;
    public const float TrackRowHeight = 40f;
    private const float HeaderColumnWidth = 264f;

    private readonly CoreAnimationLibrary _library;
    private readonly CommandHistory _history;

    private readonly OptionButton _activeCharSelector;
    private readonly List<(string TrackId, string LayerId)> _graphSelectorEntries = [];
    private readonly Button _addCharacterButton;
    private readonly MenuButton _addAnimationMenu;
    private readonly MenuButton _addCameraShotMenu;
    private readonly CheckButton _cameraTrackToggle;
    private readonly Button _addEnvCueButton;
    private readonly Button _addAudioClipButton;
    private readonly MenuButton _addPropMenu;
    private readonly Button _importSceneryButton;
    private readonly Button _addSyncGroupButton;
    private readonly Button _addRagdollButton;
    private readonly HSlider _zoomSlider;
    private readonly Label _rulerCornerTimeLabel;
    private readonly VBoxContainer _headersColumn;
    private readonly ScrollContainer _verticalScroll;
    private readonly ScrollContainer _horizontalScroll;
    private readonly SequencerCanvas _canvas;
    private readonly SequencerInspectorPanel _inspector;
    private readonly PopupMenu _contextMenu;
    private readonly PopupMenu _addShotSubmenu;
    private readonly PopupMenu _addAnimSubmenu;
    private readonly PopupMenu _addAnimLayerSubmenu;
    private readonly List<string> _menuAnimationIds = [];
    private string? _contextTargetTrackId;
    private string? _contextTargetLayerId;
    private readonly Dictionary<int, Action> _contextActions = [];
    private readonly AcceptDialog _renameDialog;
    private readonly LineEdit _renameEdit;
    private Action<string>? _pendingRenameAction;
    private float _contextClickTime;

    private SceneProject? _project;
    private CompiledTimeline? _compiledTimeline;
    private string? _activeCharacterTrackId;
    private string? _activeLayerId;
    private SequencerSelection _selection;
    private float _playbackTime;
    private float _pixelsPerSecond = 115f;
    private int _nextGeneratedId = 10;
    private bool _suppressUiSignals;

    public TimelineSequencerPanel(
        CoreAnimationLibrary library,
        CommandHistory history,
        Func<(SceneVec3 Position, SceneVec3 Target, float FovDegrees)> captureViewportCamera)
    {
        _library = library ?? throw new ArgumentNullException(nameof(library));
        _history = history ?? throw new ArgumentNullException(nameof(history));
        ArgumentNullException.ThrowIfNull(captureViewportCamera);

        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;

        var outerVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        AddChild(outerVBox);

        // 1. Sequencer Top Action Bar
        var toolbar = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        outerVBox.AddChild(toolbar);

        toolbar.AddChild(new Label
        {
            Text = Loc.T("timeline.active_graph", "Active Graph:"),
            Modulate = new Color(0.84f, 0.92f, 1.0f)
        });

        _activeCharSelector = new OptionButton { CustomMinimumSize = new Vector2(155, 0) };
        _activeCharSelector.ItemSelected += idx =>
        {
            if (_suppressUiSignals || _project is null || idx < 0 || idx >= _graphSelectorEntries.Count)
                return;

            var (trackId, layerId) = _graphSelectorEntries[(int)idx];
            var track = _project.TryGetCharacterTrack(trackId);
            var selectLayer = track is not null && track.EffectiveTimelines.Count > 1;
            SelectActiveGraph(trackId, layerId, selectInInspector: true, inspectLayerInsteadOfCharacter: selectLayer);
        };
        toolbar.AddChild(_activeCharSelector);

        _addCharacterButton = new Button { Text = Loc.T("timeline.add_character", "+ Character") };
        _addCharacterButton.TooltipText = Loc.T("timeline.add_character_tooltip", "Add a new humanoid character track with its own Scene Flow Graph");
        _addCharacterButton.Pressed += () => AddCharacterRequested?.Invoke();
        toolbar.AddChild(_addCharacterButton);

        _addAnimationMenu = new MenuButton
        {
            Text = Loc.T("timeline.add_animation", "+ Anim"),
            Flat = false,
            TooltipText = Loc.T("timeline.add_animation_tooltip", "Place an animation directly onto the active character's timeline (or drag animations from Asset Browser onto any character row)")
        };
        _addAnimationMenu.GetPopup().IdPressed += id =>
        {
            var idx = (int)id;
            if (idx >= 0 && idx < _menuAnimationIds.Count)
                AddAnimationToTimeline(_menuAnimationIds[idx], _activeCharacterTrackId, _activeLayerId, _playbackTime, forceNewLayer: false);
        };
        toolbar.AddChild(_addAnimationMenu);

        toolbar.AddChild(new VSeparator());

        _addCameraShotMenu = new MenuButton
        {
            Text = Loc.T("timeline.add_director_shot", "+ Director Shot"),
            Flat = false
        };
        var shotPopup = _addCameraShotMenu.GetPopup();
        shotPopup.AddItem(Loc.T("timeline.shot_wide", "Establishing Wide [Chest]"), (int)DirectorShotPreset.EstablishingWide);
        shotPopup.AddItem(Loc.T("timeline.shot_medium", "Medium Tracking [Chest]"), (int)DirectorShotPreset.MediumTracking);
        shotPopup.AddItem(Loc.T("timeline.shot_ots", "Over-the-Shoulder [Head]"), (int)DirectorShotPreset.OverTheShoulder);
        shotPopup.AddItem(Loc.T("timeline.shot_portrait", "Close-Up Portrait [Head]"), (int)DirectorShotPreset.CloseUpPortrait);
        shotPopup.AddItem(Loc.T("timeline.shot_orbit", "Hero Orbit [Chest]"), (int)DirectorShotPreset.HeroOrbit);
        shotPopup.AddSeparator();
        shotPopup.AddItem(Loc.T("timeline.shot_manual", "Manual Keyframed Shot"), (int)DirectorShotPreset.ManualKeyframes);
        shotPopup.IdPressed += id => AddCameraShotAtPlayhead((DirectorShotPreset)id);
        toolbar.AddChild(_addCameraShotMenu);

        _cameraTrackToggle = new CheckButton
        {
            Text = Loc.T("timeline.cam_track", "Cam Track"),
            ButtonPressed = true,
            TooltipText = Loc.T("timeline.cam_track_tooltip", "Toggle Timeline Camera Track vs. Free Viewport Orbit (Shortcut: C)")
        };
        _cameraTrackToggle.Toggled += enabled =>
        {
            if (_suppressUiSignals || _project is null)
                return;

            if (_project.CameraTrack.Enabled != enabled)
                _history.Execute(new SetCameraTrackEnabledCommand(_project, enabled));
            CameraFollowChanged?.Invoke(enabled);
        };
        toolbar.AddChild(_cameraTrackToggle);

        _addEnvCueButton = new Button
        {
            Text = Loc.T("timeline.add_lookbook_cue", "+ Lookbook Cue"),
            TooltipText = Loc.T("timeline.add_lookbook_cue_tooltip", "Stamp a Lookbook lighting/style preset transition at the playhead")
        };
        _addEnvCueButton.Pressed += AddEnvironmentCueAtPlayhead;
        toolbar.AddChild(_addEnvCueButton);

        _addAudioClipButton = new Button
        {
            Text = Loc.T("timeline.add_audio_clip", "+ Audio Clip"),
            TooltipText = Loc.T("timeline.add_audio_clip_tooltip", "Place an audio metadata clip on the Audio track at the playhead")
        };
        _addAudioClipButton.Pressed += AddAudioClipAtPlayhead;
        toolbar.AddChild(_addAudioClipButton);

        _addPropMenu = new MenuButton
        {
            Text = Loc.T("timeline.add_prop", "+ Prop"),
            Flat = false,
            TooltipText = Loc.T("timeline.add_prop_tooltip", "Add a 3D studio prop with spatial interaction anchors (Chair, Stool, Table, Door)")
        };
        var propPopup = _addPropMenu.GetPopup();
        propPopup.AddItem(Loc.T("timeline.prop_chair", "Studio Chair (Seat Anchor)"), (int)ScenePropKind.Chair);
        propPopup.AddItem(Loc.T("timeline.prop_stool", "Bar Stool (High Seat)"), (int)ScenePropKind.Stool);
        propPopup.AddItem(Loc.T("timeline.prop_table", "Studio Table (Front Anchor)"), (int)ScenePropKind.Table);
        propPopup.AddItem(Loc.T("timeline.prop_door", "Doorway (Handle Anchor)"), (int)ScenePropKind.Door);
        propPopup.AddSeparator();
        propPopup.AddItem(Loc.T("timeline.prop_import_custom", "Import Custom Prop (.glb / .gltf / .fbx)..."), (int)ScenePropKind.CustomMesh);
        propPopup.IdPressed += id =>
        {
            if ((ScenePropKind)id == ScenePropKind.CustomMesh)
                ImportPropRequested?.Invoke();
            else
                AddSceneProp((ScenePropKind)id);
        };
        toolbar.AddChild(_addPropMenu);

        _importSceneryButton = new Button
        {
            Text = Loc.T("timeline.import_scenery", "+ Scenery"),
            TooltipText = Loc.T("timeline.import_scenery_tooltip", "Import a 3D scenery/environment (.glb/.gltf/.fbx, e.g., exported from Blender or Sketchfab)")
        };
        _importSceneryButton.Pressed += () => ImportSceneryRequested?.Invoke();
        toolbar.AddChild(_importSceneryButton);

        _addSyncGroupButton = new Button
        {
            Text = Loc.T("timeline.add_sync", "+ Sync Lock"),
            TooltipText = Loc.T("timeline.add_sync_tooltip", "Add a multi-character synchronization lock with optional Hand Contact IK")
        };
        _addSyncGroupButton.Pressed += AddSyncGroupAtPlayhead;
        toolbar.AddChild(_addSyncGroupButton);

        _addRagdollButton = new Button
        {
            Text = Loc.T("timeline.add_ragdoll", "+ Ragdoll"),
            TooltipText = Loc.T("timeline.add_ragdoll_tooltip", "Add a deterministic Ragdoll physics span for the active character at the playhead")
        };
        _addRagdollButton.Pressed += AddRagdollSpanAtPlayhead;
        toolbar.AddChild(_addRagdollButton);

        toolbar.AddChild(new Label { Text = Loc.T("timeline.zoom", "Zoom:") });
        _zoomSlider = new HSlider
        {
            MinValue = 30.0,
            MaxValue = 360.0,
            Step = 5.0,
            Value = _pixelsPerSecond,
            CustomMinimumSize = new Vector2(95, 0),
            TooltipText = "Timeline horizontal zoom (or Ctrl/Cmd + Mouse Wheel over timeline)"
        };
        toolbar.AddChild(_zoomSlider);

        // 2. Sequencer Tracks (full width — Properties live in their own docked Timeline Properties panel)
        _verticalScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        outerVBox.AddChild(_verticalScroll);

        var tracksHBox = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        tracksHBox.AddThemeConstantOverride("separation", 0);
        _verticalScroll.AddChild(tracksHBox);

        _headersColumn = new VBoxContainer
        {
            CustomMinimumSize = new Vector2(HeaderColumnWidth, 0),
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        _headersColumn.AddThemeConstantOverride("separation", 0);
        tracksHBox.AddChild(_headersColumn);

        _rulerCornerTimeLabel = new Label
        {
            Text = "00.00s | F000",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        _horizontalScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            VerticalScrollMode = ScrollContainer.ScrollMode.Disabled,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Auto
        };
        tracksHBox.AddChild(_horizontalScroll);

        _canvas = new SequencerCanvas(_library, _history);
        _canvas.ScrubRequested += time => ScrubRequested?.Invoke(time);
        _canvas.SelectionRequested += OnCanvasSelectionRequested;
        _canvas.ContextMenuRequested += ShowCanvasContextMenu;
        _canvas.AnimationDropped += OnAnimationDroppedOnCanvas;
        _canvas.ScrollWheelRequested += (deltaPx, vertical) => ApplyTimelineScrollDelta(deltaPx, vertical);
        _canvas.ZoomWheelRequested += (zoomIn, factor, anchorCanvasX) => ApplyTimelineZoomDelta(zoomIn, factor, anchorCanvasX);
        _horizontalScroll.GuiInput += @event =>
        {
            if (TryHandleTimelineWheelEvent(@event))
                _horizontalScroll.AcceptEvent();
        };
        _verticalScroll.GuiInput += @event =>
        {
            if (TryHandleTimelineWheelEvent(@event))
                _verticalScroll.AcceptEvent();
        };
        _canvas.GraphNodeFocusRequested += (charTrackId, layerId, nodeId) =>
        {
            SelectActiveGraph(charTrackId, layerId, selectInInspector: false);
            GraphNodeFocusRequested?.Invoke(charTrackId, layerId, nodeId);
        };
        _horizontalScroll.AddChild(_canvas);

        _contextMenu = new PopupMenu { Name = "TimelineContextMenu" };
        _contextMenu.IdPressed += id =>
        {
            if (_isPlaybackLocked)
                return;
            if (_contextActions.TryGetValue((int)id, out var action))
                action();
        };
        _addShotSubmenu = new PopupMenu { Name = "TimelineAddShotSubmenu" };
        _addShotSubmenu.AddItem(Loc.T("timeline.shot_wide", "Establishing Wide [Chest]"), (int)DirectorShotPreset.EstablishingWide);
        _addShotSubmenu.AddItem(Loc.T("timeline.shot_medium", "Medium Tracking [Chest]"), (int)DirectorShotPreset.MediumTracking);
        _addShotSubmenu.AddItem(Loc.T("timeline.shot_ots", "Over-the-Shoulder [Head]"), (int)DirectorShotPreset.OverTheShoulder);
        _addShotSubmenu.AddItem(Loc.T("timeline.shot_portrait", "Close-Up Portrait [Head]"), (int)DirectorShotPreset.CloseUpPortrait);
        _addShotSubmenu.AddItem(Loc.T("timeline.shot_orbit", "Hero Orbit [Chest]"), (int)DirectorShotPreset.HeroOrbit);
        _addShotSubmenu.AddSeparator();
        _addShotSubmenu.AddItem(Loc.T("timeline.shot_manual", "Manual Keyframed Shot"), (int)DirectorShotPreset.ManualKeyframes);
        _addShotSubmenu.IdPressed += id =>
        {
            if (_isPlaybackLocked)
                return;
            AddCameraShotAtTime((DirectorShotPreset)id, _contextClickTime);
        };
        _contextMenu.AddChild(_addShotSubmenu);

        _addAnimSubmenu = new PopupMenu { Name = "TimelineAddAnimSubmenu" };
        _addAnimSubmenu.IdPressed += id =>
        {
            if (_isPlaybackLocked)
                return;
            var idx = (int)id;
            if (idx >= 0 && idx < _menuAnimationIds.Count)
                AddAnimationToTimeline(_menuAnimationIds[idx], _contextTargetTrackId, _contextTargetLayerId, _contextClickTime, forceNewLayer: false);
        };
        _contextMenu.AddChild(_addAnimSubmenu);

        _addAnimLayerSubmenu = new PopupMenu { Name = "TimelineAddAnimLayerSubmenu" };
        _addAnimLayerSubmenu.IdPressed += id =>
        {
            if (_isPlaybackLocked)
                return;
            var idx = (int)id;
            if (idx >= 0 && idx < _menuAnimationIds.Count)
                AddAnimationToTimeline(_menuAnimationIds[idx], _contextTargetTrackId, _contextTargetLayerId, _contextClickTime, forceNewLayer: true);
        };
        _contextMenu.AddChild(_addAnimLayerSubmenu);

        AddChild(_contextMenu);
        RefreshAnimationLibraryMenus();

        _renameDialog = new AcceptDialog
        {
            Name = "TimelineRenameDialog",
            Title = Loc.T("context_menu.rename_dialog_title", "Rename Timeline Line"),
            OkButtonText = Loc.T("context_menu.rename_ok", "Rename"),
            Exclusive = true
        };
        var renameVBox = new VBoxContainer { CustomMinimumSize = new Vector2(320, 0) };
        _renameEdit = new LineEdit
        {
            PlaceholderText = Loc.T("context_menu.rename_placeholder", "Enter new name..."),
            SelectAllOnFocus = true
        };
        _renameEdit.TextSubmitted += _ =>
        {
            CommitPendingRename();
            _renameDialog.Hide();
        };
        renameVBox.AddChild(_renameEdit);
        _renameDialog.AddChild(renameVBox);
        _renameDialog.Confirmed += CommitPendingRename;
        AddChild(_renameDialog);

        _zoomSlider.ValueChanged += val =>
        {
            _pixelsPerSecond = (float)val;
            _canvas.SetZoom(_pixelsPerSecond);
        };

        _inspector = new SequencerInspectorPanel(
            _history,
            captureViewportCamera,
            () => _playbackTime);
        _inspector.AddTimelineLayerRequested += AppendTimelineLayer;
        _inspector.AddCharacterStateCueRequested += trackId => AddCharacterStateCueAtTime(trackId, _playbackTime);
        _inspector.AddCharacterRagdollSpanRequested += trackId => AddCharacterRagdollSpanAtTime(trackId, _playbackTime);
        _inspector.AddTransformCueRequested += (targetKind, targetId) => AddTransformCueAtTime(targetKind, targetId, _playbackTime);
        _inspector.JumpToTimeRequested += t => ScrubRequested?.Invoke(t);
        _inspector.RebakeSecondaryMotionRequested += trackId => RebakeSecondaryMotionRequested?.Invoke(trackId);
        _inspector.RebakeRagdollRequested += trackId => RebakeRagdollRequested?.Invoke(trackId);
        _inspector.SelectionDeleted += () =>
        {
            ApplySelection(default);
        };
    }

    public SequencerInspectorPanel InspectorPanel => _inspector;

    public bool InvertScrollAxes
    {
        get => _invertScrollAxes;
        set
        {
            _invertScrollAxes = value;
            _canvas.InvertScrollAxes = value;
        }
    }

    private bool _invertScrollAxes;

    public event Action<float>? ScrubRequested;
    public event Action<string, string>? ActiveGraphChanged;
    public event Action<string, string, string>? GraphNodeFocusRequested;
    public event Action? AddCharacterRequested;
    public event Action? ImportPropRequested;
    public event Action? ImportSceneryRequested;
    public event Action<bool>? CameraFollowChanged;
    public event Action<SequencerSelection>? SelectionChanged;
    public event Action<string>? RebakeSecondaryMotionRequested;
    public event Action<string>? RebakeRagdollRequested;

    public Func<string, SecondaryMotionActorStatus?>? SecondaryMotionStatusProvider
    {
        get => _inspector.SecondaryMotionStatusProvider;
        set => _inspector.SecondaryMotionStatusProvider = value;
    }

    public void RefreshInspector() => _inspector.Refresh();

    public string? ActiveCharacterTrackId => _activeCharacterTrackId;
    public string? ActiveLayerId => _activeLayerId;
    public SequencerSelection CurrentSelection => _selection;

    public bool HasFocusWithin()
    {
        var owner = GetViewport()?.GuiGetFocusOwner();
        if (owner is null or LineEdit or TextEdit)
            return false;

        Node? cursor = owner;
        while (cursor is not null)
        {
            if (ReferenceEquals(cursor, this))
                return true;
            cursor = cursor.GetParent();
        }

        return false;
    }

    private bool _isPlaybackLocked;

    public bool IsPlaybackLocked => _isPlaybackLocked;

    public void SetPlaybackEditLocked(bool locked)
    {
        _isPlaybackLocked = locked;
        _canvas.IsPlaybackLocked = locked;
        _addCharacterButton.Disabled = locked;
        _addAnimationMenu.Disabled = locked;
        _addCameraShotMenu.Disabled = locked;
        _addEnvCueButton.Disabled = locked;
        _addAudioClipButton.Disabled = locked;
        _addPropMenu.Disabled = locked;
        _importSceneryButton.Disabled = locked;
        _addSyncGroupButton.Disabled = locked;
        _addRagdollButton.Disabled = locked;
    }

    public bool DeleteSelectedItem()
    {
        if (_project is null || _isPlaybackLocked)
            return false;

        switch (_selection.Kind)
        {
            case SequencerSelectionKind.CharacterTrack when _selection.TrackId is string charId:
                if (_project.CharacterTracks.Count <= 1 || _project.TryGetCharacterTrack(charId) is null)
                    return false;
                _history.Execute(new RemoveCharacterTrackCommand(_project, charId), allowMerge: false);
                ApplySelection(default);
                return true;

            case SequencerSelectionKind.CharacterLayer when _selection.TrackId is string layerCharId && _selection.ItemId is string layerId:
                if (_project.TryGetCharacterTrack(layerCharId) is not CharacterTrack ct || ct.EffectiveTimelines.Count <= 1)
                    return false;
                _history.Execute(new RemoveCharacterTimelineLayerCommand(_project, layerCharId, layerId), allowMerge: false);
                ApplySelection(new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: layerCharId));
                return true;

            case SequencerSelectionKind.SceneProp when _selection.ItemId is string propId:
                if (_project.TryGetProp(propId) is null)
                    return false;
                _history.Execute(new RemoveScenePropCommand(_project, propId), allowMerge: false);
                ApplySelection(default);
                return true;

            case SequencerSelectionKind.SceneScenery when _selection.ItemId is string sceneryId:
                if (_project.TryGetScenery(sceneryId) is null)
                    return false;
                _history.Execute(new RemoveSceneSceneryCommand(_project, sceneryId), allowMerge: false);
                ApplySelection(default);
                return true;

            case SequencerSelectionKind.SyncGroup when _selection.ItemId is string syncId:
                if (_project.TryGetSyncGroup(syncId) is null)
                    return false;
                _history.Execute(new RemoveSyncGroupCommand(_project, syncId), allowMerge: false);
                ApplySelection(default);
                return true;

            case SequencerSelectionKind.CameraShot when _selection.ItemId is string shotId:
                if (!_project.CameraTrack.Shots.Any(s => string.Equals(s.ShotId, shotId, StringComparison.Ordinal)))
                    return false;
                _history.Execute(new RemoveCameraShotCommand(_project, shotId), allowMerge: false);
                ApplySelection(default);
                return true;

            case SequencerSelectionKind.EnvironmentCue when _selection.ItemId is string cueId:
                if (!_project.EnvironmentTrack.Cues.Any(c => string.Equals(c.CueId, cueId, StringComparison.Ordinal)))
                    return false;
                _history.Execute(new RemoveEnvironmentCueCommand(_project, cueId), allowMerge: false);
                ApplySelection(default);
                return true;

            case SequencerSelectionKind.CharacterStateCue when _selection.TrackId is string cueTrackId && _selection.ItemId is string charCueId:
                if (_project.TryGetCharacterStateCue(cueTrackId, charCueId) is null)
                    return false;
                _history.Execute(new RemoveCharacterStateCueCommand(_project, cueTrackId, charCueId), allowMerge: false);
                ApplySelection(new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: cueTrackId));
                return true;

            case SequencerSelectionKind.CharacterRagdollSpan when _selection.TrackId is string ragTrackId && _selection.ItemId is string ragSpanId:
                if (_project.TryGetCharacterRagdollSpan(ragTrackId, ragSpanId) is null)
                    return false;
                _history.Execute(new RemoveCharacterRagdollSpanCommand(_project, ragTrackId, ragSpanId), allowMerge: false);
                ApplySelection(new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: ragTrackId));
                return true;

            case SequencerSelectionKind.TransformCue when _selection.TrackId is string tOwnerId && _selection.ItemId is string tCueId:
                if (_project.TryGetTransformCue(_selection.TargetKind, tOwnerId, tCueId) is null)
                    return false;
                _history.Execute(new RemoveTransformCueCommand(_project, _selection.TargetKind, tOwnerId, tCueId), allowMerge: false);
                ApplySelection(_selection.TargetKind switch
                {
                    SceneTransformCueTargetKind.Character => new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: tOwnerId),
                    SceneTransformCueTargetKind.Prop => new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: tOwnerId),
                    SceneTransformCueTargetKind.Scenery => new SequencerSelection(SequencerSelectionKind.SceneScenery, ItemId: tOwnerId),
                    _ => default
                });
                return true;

            case SequencerSelectionKind.AudioTrack when _selection.TrackId is string audTrackId:
                if (!_project.AudioTracks.Any(t => string.Equals(t.TrackId, audTrackId, StringComparison.Ordinal)))
                    return false;
                _history.Execute(new RemoveAudioTrackCommand(_project, audTrackId), allowMerge: false);
                ApplySelection(default);
                return true;

            case SequencerSelectionKind.AudioClip when _selection.TrackId is string clipTrackId && _selection.ItemId is string clipId:
                if (!_project.AudioTracks.Any(t => string.Equals(t.TrackId, clipTrackId, StringComparison.Ordinal) &&
                                                   t.Clips.Any(c => string.Equals(c.ClipId, clipId, StringComparison.Ordinal))))
                    return false;
                _history.Execute(new RemoveAudioClipCommand(_project, clipTrackId, clipId), allowMerge: false);
                ApplySelection(new SequencerSelection(SequencerSelectionKind.AudioTrack, TrackId: clipTrackId));
                return true;

            default:
                return false;
        }
    }

    public bool BeginRenameSelectedItem()
    {
        if (_project is null || _isPlaybackLocked)
            return false;

        switch (_selection.Kind)
        {
            case SequencerSelectionKind.CharacterTrack when _selection.TrackId is string charId:
                return PromptRenameCharacterTrack(charId);

            case SequencerSelectionKind.CharacterLayer when _selection.TrackId is string layerCharId && _selection.ItemId is string layerId:
                return PromptRenameTimelineLayer(layerCharId, layerId);

            case SequencerSelectionKind.CharacterStateCue when _selection.TrackId is string cueCharId && _selection.ItemId is string charCueId:
                return PromptRenameCharacterStateCue(cueCharId, charCueId);

            case SequencerSelectionKind.CharacterRagdollSpan when _selection.TrackId is string ragCharId && _selection.ItemId is string ragSpanId:
                return PromptRenameCharacterRagdollSpan(ragCharId, ragSpanId);

            case SequencerSelectionKind.TransformCue when _selection.TrackId is string tOwnerId && _selection.ItemId is string tCueId:
                return PromptRenameTransformCue(_selection.TargetKind, tOwnerId, tCueId);

            case SequencerSelectionKind.SceneProp when _selection.ItemId is string propId:
                return PromptRenameProp(propId);

            case SequencerSelectionKind.SceneScenery when _selection.ItemId is string sceneryId:
                return PromptRenameScenery(sceneryId);

            case SequencerSelectionKind.AudioTrack when _selection.TrackId is string audTrackId:
                return PromptRenameAudioTrack(audTrackId);

            case SequencerSelectionKind.SyncGroup when _selection.ItemId is string syncId:
                return PromptRenameSyncGroup(syncId);

            case SequencerSelectionKind.CameraShot when _selection.ItemId is string shotId:
                return PromptRenameCameraShot(shotId);

            case SequencerSelectionKind.AudioClip when _selection.TrackId is string clipTrackId && _selection.ItemId is string clipId:
                return PromptRenameAudioClip(clipTrackId, clipId);

            default:
                return false;
        }
    }

    public void RefreshAnimationLibraryMenus()
    {
        _menuAnimationIds.Clear();
        var toolbarPopup = _addAnimationMenu.GetPopup();
        toolbarPopup.Clear();
        _addAnimSubmenu.Clear();
        _addAnimLayerSubmenu.Clear();

        var ordered = _library.Animations.Values
            .OrderBy(a => a.GroupId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => a.EffectiveDisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        for (var i = 0; i < ordered.Length; i++)
        {
            var anim = ordered[i];
            _menuAnimationIds.Add(anim.Id);
            var partTag = anim.AffectedBodyParts != BodyPartMask.FullBody
                ? $" ({BodyPartMaskUtility.FormatDisplay(anim.AffectedBodyParts)})"
                : string.Empty;
            var label = $"[{anim.GroupId}] {anim.EffectiveDisplayName}{partTag}";
            toolbarPopup.AddItem(label, i);
            _addAnimSubmenu.AddItem(label, i);
            _addAnimLayerSubmenu.AddItem(label, i);
        }

        _addAnimationMenu.Disabled = ordered.Length == 0;
    }

    private void OnAnimationDroppedOnCanvas(string animationId, SequencerRowDescriptor? row, float dropTime)
    {
        if (_project is null)
            return;

        string? targetTrackId = null;
        string? targetLayerId = null;
        var forceNewLayer = false;

        if (row is not null)
        {
            switch (row.Kind)
            {
                case SequencerRowKind.Character or SequencerRowKind.CharacterLayer
                    when row.CompiledCharacter is CompiledCharacterTrack cct && row.CompiledLayer is CompiledCharacterTimelineLayer compiledLayer:
                    targetTrackId = cct.Track.TrackId;
                    targetLayerId = compiledLayer.Layer.LayerId;

                    // If dragging a partial-body animation (e.g. Wave Hello, Nod Agree) directly on top of
                    // an existing non-empty lane interval, automatically layer it at the dropped timestamp.
                    if (_library.TryGetAnimation(animationId, out var droppedAnim) &&
                        droppedAnim is not null &&
                        droppedAnim.AffectedBodyParts != BodyPartMask.FullBody &&
                        compiledLayer.CompiledGraphTrack.Segments.Count > 0 &&
                        dropTime >= compiledLayer.StartTime - 0.05f &&
                        dropTime <= compiledLayer.EndTime + 0.05f)
                    {
                        forceNewLayer = true;
                    }
                    break;

                case SequencerRowKind.CharacterGroupHeader when row.CompiledCharacter is CompiledCharacterTrack groupCct:
                    targetTrackId = groupCct.Track.TrackId;
                    forceNewLayer = true;
                    break;

                case SequencerRowKind.CharacterCues or SequencerRowKind.CharacterRagdoll
                    when row.CompiledCharacter is CompiledCharacterTrack subCct:
                    targetTrackId = subCct.Track.TrackId;
                    targetLayerId = subCct.Track.EffectiveTimelines.FirstOrDefault()?.LayerId;
                    break;
            }
        }

        AddAnimationToTimeline(animationId, targetTrackId, targetLayerId, dropTime, forceNewLayer);
    }

    public void AddAnimationToTimeline(
        string animationId,
        string? targetTrackId,
        string? targetLayerId,
        float targetTimeSeconds,
        bool forceNewLayer)
    {
        if (_project is null)
            return;

        if (!_library.TryGetAnimation(animationId, out var anim) || anim is null)
            return;

        var track = (!string.IsNullOrWhiteSpace(targetTrackId) ? _project.TryGetCharacterTrack(targetTrackId) : null)
            ?? (!string.IsNullOrWhiteSpace(_activeCharacterTrackId) ? _project.TryGetCharacterTrack(_activeCharacterTrackId) : null)
            ?? _project.CharacterTracks.FirstOrDefault();

        if (track is null)
            return;

        var snappedTime = MathF.Max(0f, MathF.Round(targetTimeSeconds * 20f) / 20f);
        if (snappedTime < 0.08f)
            snappedTime = 0f;

        if (forceNewLayer)
        {
            var nextIndex = track.EffectiveTimelines.Count;
            var layerId = AllocateId($"layer_{track.TrackId}");
            var graphId = AllocateId($"graph_{track.TrackId}_layer");
            var nodeId = AllocateId("n_tl");

            var newGraph = new SceneFlowGraph(graphId);
            newGraph.AddNode(new SceneFlowNode
            {
                NodeId = nodeId,
                AnimationId = anim.Id,
                Label = anim.EffectiveDisplayName,
                Position = new GraphPosition(60f, 110f)
            });
            newGraph.SetEntryNode(nodeId);

            var newLayer = new CharacterTimelineLayer
            {
                LayerId = layerId,
                Name = $"{anim.EffectiveDisplayName} (L{nextIndex})",
                GraphId = graphId,
                StartOffsetSeconds = snappedTime
            };

            _history.Execute(new AddCharacterTimelineLayerCommand(_project, track.TrackId, newLayer, newGraph), allowMerge: false);
            SelectActiveGraph(track.TrackId, layerId, selectInInspector: true, inspectLayerInsteadOfCharacter: true);
            GraphNodeFocusRequested?.Invoke(track.TrackId, layerId, nodeId);
            return;
        }

        var layer = (!string.IsNullOrWhiteSpace(targetLayerId) ? _project.TryGetTimelineLayer(track.TrackId, targetLayerId) : null)
            ?? (!string.IsNullOrWhiteSpace(_activeLayerId) ? _project.TryGetTimelineLayer(track.TrackId, _activeLayerId) : null)
            ?? track.EffectiveTimelines.FirstOrDefault();

        if (layer is null)
            return;

        var graph = _project.GetGraphForLayer(track.TrackId, layer.LayerId);
        var newNodeId = AllocateUniqueNodeId(graph, anim.AnimationId);
        var commands = new List<IEditCommand>();

        if (graph.Nodes.Count == 0)
        {
            var newNode = new SceneFlowNode
            {
                NodeId = newNodeId,
                AnimationId = anim.Id,
                Label = anim.EffectiveDisplayName,
                Position = new GraphPosition(60f, 110f)
            };
            commands.Add(new AddNodeCommand(graph, newNode));
            commands.Add(new SetEntryNodeCommand(graph, newNodeId));
            if (MathF.Abs(layer.StartOffsetSeconds - snappedTime) > 0.005f)
            {
                commands.Add(new UpdateCharacterTimelineLayerCommand(
                    _project,
                    track.TrackId,
                    layer with { StartOffsetSeconds = snappedTime }));
            }
        }
        else
        {
            var tailNode = FindTailNode(graph);
            var pos = tailNode is not null
                ? new GraphPosition(tailNode.Position.X + 290f, tailNode.Position.Y)
                : new GraphPosition(60f + (graph.Nodes.Count * 290f), 110f);

            var newNode = new SceneFlowNode
            {
                NodeId = newNodeId,
                AnimationId = anim.Id,
                Label = anim.EffectiveDisplayName,
                Position = pos
            };
            commands.Add(new AddNodeCommand(graph, newNode));

            if (string.IsNullOrWhiteSpace(graph.EntryNodeId))
            {
                commands.Add(new SetEntryNodeCommand(graph, newNodeId));
            }
            else if (tailNode is not null)
            {
                var linkId = AllocateUniqueLinkId(graph);
                commands.Add(new AddLinkCommand(graph, new SceneFlowLink
                {
                    LinkId = linkId,
                    FromNodeId = tailNode.NodeId,
                    ToNodeId = newNodeId
                }));
            }
        }

        _history.Execute(new CompositeCommand($"Add '{anim.EffectiveDisplayName}' to '{track.DisplayName}'", commands), allowMerge: false);
        SelectActiveGraph(track.TrackId, layer.LayerId, selectInInspector: true, inspectLayerInsteadOfCharacter: track.EffectiveTimelines.Count > 1);
        GraphNodeFocusRequested?.Invoke(track.TrackId, layer.LayerId, newNodeId);
    }

    private string AllocateUniqueNodeId(SceneFlowGraph graph, string animShortName)
    {
        var stem = string.IsNullOrWhiteSpace(animShortName) ? "anim" : animShortName.Replace(' ', '_');
        var candidate = $"n_{stem}_{_nextGeneratedId++}";
        while (graph.Nodes.ContainsKey(candidate))
            candidate = $"n_{stem}_{_nextGeneratedId++}";
        return candidate;
    }

    private string AllocateUniqueLinkId(SceneFlowGraph graph)
    {
        var candidate = $"l_tl_{_nextGeneratedId++}";
        while (graph.Links.ContainsKey(candidate))
            candidate = $"l_tl_{_nextGeneratedId++}";
        return candidate;
    }

    private static SceneFlowNode? FindTailNode(SceneFlowGraph graph)
    {
        if (graph.Nodes.Count == 0)
            return null;

        if (!string.IsNullOrWhiteSpace(graph.EntryNodeId) &&
            graph.Nodes.TryGetValue(graph.EntryNodeId, out var current))
        {
            var visited = new HashSet<string>(StringComparer.Ordinal) { current.NodeId };
            while (true)
            {
                var nextLink = graph.Links.Values.FirstOrDefault(l =>
                    string.Equals(l.FromNodeId, current.NodeId, StringComparison.Ordinal) &&
                    graph.Nodes.ContainsKey(l.ToNodeId) &&
                    !visited.Contains(l.ToNodeId));
                if (nextLink is null)
                    break;

                current = graph.Nodes[nextLink.ToNodeId];
                visited.Add(current.NodeId);
            }

            return current;
        }

        return graph.Nodes.Values.OrderByDescending(n => n.Position.X).FirstOrDefault();
    }

    public void SelectItem(SequencerSelection selection)
    {
        if (_project is null)
            return;

        if (selection.Kind == SequencerSelectionKind.CharacterTrack && selection.TrackId is string cid)
        {
            SelectActiveCharacter(cid, selectInInspector: true);
            return;
        }

        if (selection.Kind == SequencerSelectionKind.CharacterLayer && selection.TrackId is string lcid && selection.ItemId is string lid)
        {
            SelectActiveGraph(lcid, lid, selectInInspector: true, inspectLayerInsteadOfCharacter: true);
            return;
        }

        ApplySelection(selection);
        RebuildHeadersAndRows();
    }

    private bool TryHandleTimelineWheelEvent(InputEvent @event)
    {
        if (@event is not InputEventMouseButton { Pressed: true } mb)
            return false;

        if (mb.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
        {
            var factor = mb.Factor > 0f ? mb.Factor : 1f;
            if (mb.IsCommandOrControlPressed())
            {
                var anchorCanvasX = _horizontalScroll.ScrollHorizontal + _horizontalScroll.GetLocalMousePosition().X;
                ApplyTimelineZoomDelta(zoomIn: mb.ButtonIndex == MouseButton.WheelUp, factor, anchorCanvasX);
                return true;
            }

            var sign = mb.ButtonIndex == MouseButton.WheelDown ? 1 : -1;
            var scrollHorizontal = _invertScrollAxes ? !mb.ShiftPressed : mb.ShiftPressed;
            if (scrollHorizontal)
            {
                var step = (int)MathF.Round(72f * factor);
                ApplyTimelineScrollDelta(sign * Math.Max(1, step), vertical: false);
            }
            else
            {
                var step = (int)MathF.Round(TrackRowHeight * 1.25f * factor);
                ApplyTimelineScrollDelta(sign * Math.Max(1, step), vertical: true);
            }

            return true;
        }

        if (mb.ButtonIndex is MouseButton.WheelLeft or MouseButton.WheelRight)
        {
            var sign = mb.ButtonIndex == MouseButton.WheelRight ? 1 : -1;
            var factor = mb.Factor > 0f ? mb.Factor : 1f;
            var step = (int)MathF.Round(72f * factor);
            ApplyTimelineScrollDelta(sign * Math.Max(1, step), vertical: false);
            return true;
        }

        return false;
    }

    private void ApplyTimelineZoomDelta(bool zoomIn, float wheelFactor, float anchorCanvasX)
    {
        var oldPps = _pixelsPerSecond;
        var minPps = (float)_zoomSlider.MinValue;
        var maxPps = (float)_zoomSlider.MaxValue;
        var step = MathF.Max(1f, (float)_zoomSlider.Step);

        var clampedFactor = Math.Clamp(wheelFactor, 0.25f, 4f);
        var mult = MathF.Pow(1.16f, clampedFactor);
        var rawTarget = zoomIn ? oldPps * mult : oldPps / mult;
        if (MathF.Abs(rawTarget - oldPps) < step)
            rawTarget = zoomIn ? oldPps + step : oldPps - step;

        var snappedTarget = Math.Clamp(MathF.Round(rawTarget / step) * step, minPps, maxPps);
        if (MathF.Abs(snappedTarget - oldPps) < 0.01f)
            return;

        var anchorViewportX = anchorCanvasX - _horizontalScroll.ScrollHorizontal;
        var anchorTime = oldPps > 1e-3f ? MathF.Max(0f, anchorCanvasX / oldPps) : 0f;

        _zoomSlider.Value = snappedTarget;

        var targetScrollX = (int)MathF.Round((anchorTime * _pixelsPerSecond) - anchorViewportX);
        var hBar = _horizontalScroll.GetHScrollBar();
        var maxH = hBar is not null ? (int)MathF.Max(0f, (float)(hBar.MaxValue - hBar.Page)) : int.MaxValue;
        _horizontalScroll.ScrollHorizontal = Math.Clamp(targetScrollX, 0, Math.Max(0, maxH));
    }

    private void ApplyTimelineScrollDelta(int deltaPx, bool vertical)
    {
        if (vertical)
        {
            var vBar = _verticalScroll.GetVScrollBar();
            var maxV = vBar is not null ? (int)MathF.Max(0f, (float)(vBar.MaxValue - vBar.Page)) : int.MaxValue;
            _verticalScroll.ScrollVertical = Math.Clamp(_verticalScroll.ScrollVertical + deltaPx, 0, maxV);
        }
        else
        {
            var hBar = _horizontalScroll.GetHScrollBar();
            var maxH = hBar is not null ? (int)MathF.Max(0f, (float)(hBar.MaxValue - hBar.Page)) : int.MaxValue;
            _horizontalScroll.ScrollHorizontal = Math.Clamp(_horizontalScroll.ScrollHorizontal + deltaPx, 0, maxH);
        }
    }

    private void ApplySelection(SequencerSelection selection)
    {
        _selection = selection;
        _canvas.SetSelection(_selection);
        _inspector.Bind(_project, _selection);
        SelectionChanged?.Invoke(_selection);
    }

    private void OpenRenameDialog(string title, string currentName, Action<string> onRename)
    {
        _renameDialog.Title = title;
        _pendingRenameAction = onRename;
        _renameEdit.Text = currentName;
        _renameDialog.PopupCentered();
        _renameEdit.GrabFocus();
        _renameEdit.SelectAll();
    }

    private void CommitPendingRename()
    {
        var action = _pendingRenameAction;
        _pendingRenameAction = null;
        var trimmed = _renameEdit.Text.Trim();
        if (action is not null && !string.IsNullOrWhiteSpace(trimmed))
            action(trimmed);
    }

    private bool PromptRenameCharacterTrack(string trackId)
    {
        if (_project?.TryGetCharacterTrack(trackId) is not CharacterTrack ct)
            return false;

        OpenRenameDialog(
            Loc.T("context_menu.rename_character_title", "Rename Character Track"),
            ct.DisplayName,
            newName =>
            {
                if (_project?.TryGetCharacterTrack(trackId) is CharacterTrack cur &&
                    !string.Equals(cur.DisplayName, newName, StringComparison.Ordinal))
                {
                    _history.Execute(new UpdateCharacterTrackCommand(_project, cur with { DisplayName = newName }), allowMerge: false);
                }
            });
        return true;
    }

    private bool PromptRenameTimelineLayer(string trackId, string layerId)
    {
        if (_project?.TryGetTimelineLayer(trackId, layerId) is not CharacterTimelineLayer layer)
            return false;

        OpenRenameDialog(
            Loc.T("context_menu.rename_layer_title", "Rename Timeline Layer"),
            layer.Name,
            newName =>
            {
                if (_project?.TryGetTimelineLayer(trackId, layerId) is CharacterTimelineLayer cur &&
                    !string.Equals(cur.Name, newName, StringComparison.Ordinal))
                {
                    _history.Execute(new UpdateCharacterTimelineLayerCommand(_project, trackId, cur with { Name = newName }), allowMerge: false);
                }
            });
        return true;
    }

    private bool PromptRenameCharacterStateCue(string trackId, string cueId)
    {
        if (_project?.TryGetCharacterStateCue(trackId, cueId) is not CharacterStateCue cue)
            return false;

        OpenRenameDialog(
            "Rename Part / Physics Cue",
            cue.EffectiveLabel,
            newName =>
            {
                if (_project?.TryGetCharacterStateCue(trackId, cueId) is CharacterStateCue cur &&
                    !string.Equals(cur.Label, newName, StringComparison.Ordinal))
                {
                    _history.Execute(new UpdateCharacterStateCueCommand(_project, trackId, cur with { Label = newName }), allowMerge: false);
                }
            });
        return true;
    }

    private bool PromptRenameProp(string propId)
    {
        if (_project?.TryGetProp(propId) is not SceneProp prop)
            return false;

        OpenRenameDialog(
            Loc.T("context_menu.rename_prop_title", "Rename Prop"),
            prop.DisplayName,
            newName =>
            {
                if (_project?.TryGetProp(propId) is SceneProp cur &&
                    !string.Equals(cur.DisplayName, newName, StringComparison.Ordinal))
                {
                    _history.Execute(new UpdateScenePropCommand(_project, cur with { DisplayName = newName }), allowMerge: false);
                }
            });
        return true;
    }

    private bool PromptRenameScenery(string sceneryId)
    {
        if (_project?.TryGetScenery(sceneryId) is not SceneScenery scenery)
            return false;

        OpenRenameDialog(
            "Rename Scenery",
            scenery.DisplayName,
            newName =>
            {
                if (_project?.TryGetScenery(sceneryId) is SceneScenery cur &&
                    !string.Equals(cur.DisplayName, newName, StringComparison.Ordinal))
                {
                    _history.Execute(new UpdateSceneSceneryCommand(_project, cur with { DisplayName = newName }), allowMerge: false);
                }
            });
        return true;
    }

    private bool PromptRenameAudioTrack(string audioTrackId)
    {
        var track = _project?.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, audioTrackId, StringComparison.Ordinal));
        if (track is null)
            return false;

        OpenRenameDialog(
            Loc.T("context_menu.rename_audio_track_title", "Rename Audio Track"),
            track.Name,
            newName =>
            {
                var cur = _project?.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, audioTrackId, StringComparison.Ordinal));
                if (_project is not null && cur is not null && !string.Equals(cur.Name, newName, StringComparison.Ordinal))
                    _history.Execute(new UpdateAudioTrackCommand(_project, cur with { Name = newName }), allowMerge: false);
            });
        return true;
    }

    private bool PromptRenameSyncGroup(string syncId)
    {
        if (_project?.TryGetSyncGroup(syncId) is not MultiCharacterSyncGroup sync)
            return false;

        OpenRenameDialog(
            Loc.T("context_menu.rename_sync_title", "Rename Sync Lock"),
            sync.Label,
            newName =>
            {
                if (_project?.TryGetSyncGroup(syncId) is MultiCharacterSyncGroup cur &&
                    !string.Equals(cur.Label, newName, StringComparison.Ordinal))
                {
                    _history.Execute(new UpdateSyncGroupCommand(_project, cur with { Label = newName }), allowMerge: false);
                }
            });
        return true;
    }

    private bool PromptRenameCameraShot(string shotId)
    {
        var shot = _project?.CameraTrack.Shots.FirstOrDefault(s => string.Equals(s.ShotId, shotId, StringComparison.Ordinal));
        if (shot is null)
            return false;

        OpenRenameDialog(
            Loc.T("context_menu.rename_shot_title", "Rename Camera Shot"),
            shot.EffectiveLabel,
            newName =>
            {
                var cur = _project?.CameraTrack.Shots.FirstOrDefault(s => string.Equals(s.ShotId, shotId, StringComparison.Ordinal));
                if (_project is not null && cur is not null && !string.Equals(cur.EffectiveLabel, newName, StringComparison.Ordinal))
                    _history.Execute(new UpdateCameraShotCommand(_project, cur with { Label = newName }), allowMerge: false);
            });
        return true;
    }

    private bool PromptRenameAudioClip(string audioTrackId, string clipId)
    {
        var track = _project?.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, audioTrackId, StringComparison.Ordinal));
        var clip = track?.Clips.FirstOrDefault(c => string.Equals(c.ClipId, clipId, StringComparison.Ordinal));
        if (clip is null)
            return false;

        OpenRenameDialog(
            Loc.T("context_menu.rename_audio_clip_title", "Rename Audio Clip"),
            clip.Label,
            newName =>
            {
                var curTrack = _project?.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, audioTrackId, StringComparison.Ordinal));
                var cur = curTrack?.Clips.FirstOrDefault(c => string.Equals(c.ClipId, clipId, StringComparison.Ordinal));
                if (_project is not null && cur is not null && !string.Equals(cur.Label, newName, StringComparison.Ordinal))
                    _history.Execute(new UpdateAudioClipCommand(_project, audioTrackId, cur with { Label = newName }), allowMerge: false);
            });
        return true;
    }

    public void SetCameraFollowToggleVisual(bool followingCameraTrack)
    {
        _suppressUiSignals = true;
        _cameraTrackToggle.ButtonPressed = followingCameraTrack;
        _suppressUiSignals = false;
    }

    public void BindTimeline(
        SceneProject project,
        CompiledTimeline compiled,
        string? activeCharacterTrackId,
        string? activeLayerId = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(compiled);

        _project = project;
        _compiledTimeline = compiled;

        if (activeCharacterTrackId is not null && project.TryGetCharacterTrack(activeCharacterTrackId) is not null)
            _activeCharacterTrackId = activeCharacterTrackId;
        else
            _activeCharacterTrackId = project.CharacterTracks.FirstOrDefault()?.TrackId;

        if (_activeCharacterTrackId is not null &&
            project.TryGetCharacterTrack(_activeCharacterTrackId) is CharacterTrack activeTrack)
        {
            if (activeLayerId is not null &&
                activeTrack.EffectiveTimelines.Any(l => string.Equals(l.LayerId, activeLayerId, StringComparison.Ordinal)))
            {
                _activeLayerId = activeLayerId;
            }
            else if (_activeLayerId is null ||
                     !activeTrack.EffectiveTimelines.Any(l => string.Equals(l.LayerId, _activeLayerId, StringComparison.Ordinal)))
            {
                _activeLayerId = activeTrack.EffectiveTimelines[0].LayerId;
            }
        }
        else
        {
            _activeLayerId = null;
        }

        ValidateSelection();
        RebuildHeadersAndRows();
        _inspector.Bind(_project, _selection);
        SelectionChanged?.Invoke(_selection);
    }

    public void SetPlayheadTime(float timeSeconds, int frameIndex)
    {
        _playbackTime = timeSeconds;
        _rulerCornerTimeLabel.Text = string.Create(
            CultureInfo.InvariantCulture,
            $"{timeSeconds:00.00}s | F{frameIndex:000}");
        _canvas.SetPlayheadTime(timeSeconds);
    }

    public void SelectActiveCharacter(string trackId, bool selectInInspector)
    {
        if (_project is null || _project.TryGetCharacterTrack(trackId) is not CharacterTrack track)
            return;

        var layerId = string.Equals(_activeCharacterTrackId, trackId, StringComparison.Ordinal) &&
                      _activeLayerId is not null &&
                      track.EffectiveTimelines.Any(l => string.Equals(l.LayerId, _activeLayerId, StringComparison.Ordinal))
            ? _activeLayerId
            : track.EffectiveTimelines[0].LayerId;

        SelectActiveGraph(trackId, layerId, selectInInspector, inspectLayerInsteadOfCharacter: false);
    }

    public void SelectActiveGraph(
        string trackId,
        string layerId,
        bool selectInInspector,
        bool inspectLayerInsteadOfCharacter = true)
    {
        if (_project is null || _project.TryGetCharacterTrack(trackId) is not CharacterTrack track)
            return;

        if (!track.EffectiveTimelines.Any(l => string.Equals(l.LayerId, layerId, StringComparison.Ordinal)))
            layerId = track.EffectiveTimelines[0].LayerId;

        var changed = !string.Equals(_activeCharacterTrackId, trackId, StringComparison.Ordinal) ||
                      !string.Equals(_activeLayerId, layerId, StringComparison.Ordinal);
        _activeCharacterTrackId = trackId;
        _activeLayerId = layerId;

        if (selectInInspector)
        {
            var nextSel = inspectLayerInsteadOfCharacter && track.EffectiveTimelines.Count > 1
                ? new SequencerSelection(SequencerSelectionKind.CharacterLayer, TrackId: trackId, ItemId: layerId)
                : new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: trackId);
            ApplySelection(nextSel);
        }

        RebuildHeadersAndRows();

        if (changed)
            ActiveGraphChanged?.Invoke(trackId, layerId);
    }

    private void AppendTimelineLayer(string trackId)
    {
        if (_project is null || _project.TryGetCharacterTrack(trackId) is not CharacterTrack track)
            return;

        var nextIndex = track.EffectiveTimelines.Count;
        var layerId = AllocateId($"{trackId}_tl");
        var graphId = AllocateId($"graph_{trackId}_tl");
        var layerName = Loc.FormatFallback("timeline.layer_default_name", "Layer {0}", nextIndex);

        var newGraph = new SceneFlowGraph(graphId);
        if (_library.TryGetAnimation("builtin_starter/emote:wave_hello", out var waveAnim) && waveAnim is not null)
        {
            newGraph.AddNode(new SceneFlowNode
            {
                NodeId = "n_layer_0",
                AnimationId = waveAnim.Id,
                Label = waveAnim.EffectiveDisplayName,
                Position = new GraphPosition(60f, 110f)
            });
            newGraph.SetEntryNode("n_layer_0");
        }

        var newLayer = new CharacterTimelineLayer
        {
            LayerId = layerId,
            Name = layerName,
            GraphId = graphId,
            StartOffsetSeconds = MathF.Round(_playbackTime, 2)
        };

        // Newly added timelines always append below the lowest-priority timeline.
        _history.Execute(new AddCharacterTimelineLayerCommand(_project, trackId, newLayer, newGraph), allowMerge: false);
        SelectActiveGraph(trackId, layerId, selectInInspector: true, inspectLayerInsteadOfCharacter: true);
    }

    private void OnCanvasSelectionRequested(SequencerSelection selection)
    {
        _selection = selection;
        if (selection.Kind == SequencerSelectionKind.CharacterTrack && selection.TrackId is string charId)
        {
            SelectActiveCharacter(charId, selectInInspector: true);
        }
        else if (selection.Kind == SequencerSelectionKind.CharacterLayer &&
                 selection.TrackId is string layerCharId &&
                 selection.ItemId is string layerId)
        {
            SelectActiveGraph(layerCharId, layerId, selectInInspector: true, inspectLayerInsteadOfCharacter: true);
        }
        else
        {
            ApplySelection(_selection);
            RebuildHeadersAndRows();
        }
    }

    private void ValidateSelection()
    {
        if (_project is null)
        {
            _selection = default;
            return;
        }

        var valid = _selection.Kind switch
        {
            SequencerSelectionKind.CharacterTrack =>
                _selection.TrackId is string tid && _project.TryGetCharacterTrack(tid) is not null,
            SequencerSelectionKind.CharacterLayer =>
                _selection.TrackId is string ltid && _selection.ItemId is string lid &&
                _project.TryGetTimelineLayer(ltid, lid) is not null,
            SequencerSelectionKind.CharacterStateCue =>
                _selection.TrackId is string ctid && _selection.ItemId is string ccid &&
                _project.TryGetCharacterStateCue(ctid, ccid) is not null,
            SequencerSelectionKind.CharacterRagdollSpan =>
                _selection.TrackId is string rtid && _selection.ItemId is string rsid &&
                _project.TryGetCharacterRagdollSpan(rtid, rsid) is not null,
            SequencerSelectionKind.SceneProp =>
                _selection.ItemId is string pid && _project.TryGetProp(pid) is not null,
            SequencerSelectionKind.SceneScenery =>
                _selection.ItemId is string scid && _project.TryGetScenery(scid) is not null,
            SequencerSelectionKind.SyncGroup =>
                _selection.ItemId is string sgid && _project.TryGetSyncGroup(sgid) is not null,
            SequencerSelectionKind.CameraShot =>
                _selection.ItemId is string sid && _project.CameraTrack.Shots.Any(s => string.Equals(s.ShotId, sid, StringComparison.Ordinal)),
            SequencerSelectionKind.EnvironmentDefault => true,
            SequencerSelectionKind.EnvironmentCue =>
                _selection.ItemId is string cid && _project.EnvironmentTrack.Cues.Any(c => string.Equals(c.CueId, cid, StringComparison.Ordinal)),
            SequencerSelectionKind.AudioTrack =>
                _selection.TrackId is string atrackId &&
                _project.AudioTracks.Any(t => string.Equals(t.TrackId, atrackId, StringComparison.Ordinal)),
            SequencerSelectionKind.AudioClip =>
                _selection.TrackId is string atid && _selection.ItemId is string acid &&
                _project.AudioTracks.Any(t => string.Equals(t.TrackId, atid, StringComparison.Ordinal) &&
                                              t.Clips.Any(c => string.Equals(c.ClipId, acid, StringComparison.Ordinal))),
            _ => false
        };

        if (!valid && _activeCharacterTrackId is not null)
            _selection = new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: _activeCharacterTrackId);
    }

    private void RebuildHeadersAndRows()
    {
        if (_project is null || _compiledTimeline is null)
            return;

        _suppressUiSignals = true;
        try
        {
            _activeCharSelector.Clear();
            _graphSelectorEntries.Clear();
            var selectedIdx = 0;

            for (var i = 0; i < _project.CharacterTracks.Count; i++)
            {
                var ct = _project.CharacterTracks[i];
                var layers = ct.EffectiveTimelines;
                if (layers.Count == 1)
                {
                    var layer = layers[0];
                    var entryIdx = _graphSelectorEntries.Count;
                    _activeCharSelector.AddItem(ct.DisplayName);
                    _graphSelectorEntries.Add((ct.TrackId, layer.LayerId));
                    if (string.Equals(ct.TrackId, _activeCharacterTrackId, StringComparison.Ordinal))
                        selectedIdx = entryIdx;
                }
                else
                {
                    for (var l = 0; l < layers.Count; l++)
                    {
                        var layer = layers[l];
                        var entryIdx = _graphSelectorEntries.Count;
                        _activeCharSelector.AddItem($"{ct.DisplayName} / T{l}: {layer.Name}");
                        _graphSelectorEntries.Add((ct.TrackId, layer.LayerId));
                        if (string.Equals(ct.TrackId, _activeCharacterTrackId, StringComparison.Ordinal) &&
                            string.Equals(layer.LayerId, _activeLayerId, StringComparison.Ordinal))
                        {
                            selectedIdx = entryIdx;
                        }
                    }
                }
            }

            if (_graphSelectorEntries.Count > 0)
                _activeCharSelector.Selected = selectedIdx;

            _cameraTrackToggle.ButtonPressed = _project.CameraTrack.Enabled;
        }
        finally
        {
            _suppressUiSignals = false;
        }

        // Preserve keyboard focus inside the timeline when rebuilding header buttons so pressing Delete/F2
        // right after clicking a track/row name continues to work instead of dropping focus to null.
        var hadFocusInHeaders = IsFocusInsideControl(_headersColumn);

        // Detach reusable corner time label before clearing header rows.
        if (_rulerCornerTimeLabel.GetParent() is Node parent)
            parent.RemoveChild(_rulerCornerTimeLabel);

        foreach (var child in _headersColumn.GetChildren())
        {
            _headersColumn.RemoveChild(child);
            child.QueueFree();
        }

        var palette = WorkspaceThemeManager.CurrentPalette;

        // Row 0: Ruler corner header
        var cornerCell = CreateHeaderCell(RulerHeight, palette.SurfaceHeader);
        cornerCell.AddChild(_rulerCornerTimeLabel);
        _headersColumn.AddChild(cornerCell);

        var rows = new List<SequencerRowDescriptor>();

        // Character Track Rows (Option A: compact single row for 1-layer characters, grouped header + T0/T1... rows for multi-layer)
        foreach (var compiledChar in _compiledTimeline.CharacterTracks)
        {
            var ct = compiledChar.Track;
            var isActiveChar = string.Equals(ct.TrackId, _activeCharacterTrackId, StringComparison.Ordinal);
            var isMultiLayer = compiledChar.Layers.Count > 1;
            var isSelectedCharHeader = _selection.Kind == SequencerSelectionKind.CharacterTrack &&
                                       string.Equals(_selection.TrackId, ct.TrackId, StringComparison.Ordinal);
            var capturedTrackId = ct.TrackId;

            var charBg = isSelectedCharHeader
                ? palette.ButtonPressed
                : (isActiveChar && !isMultiLayer ? palette.ButtonPressed : palette.SurfacePanel);
            var charCell = CreateHeaderCell(TrackRowHeight, charBg);
            var rowBox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            charCell.AddChild(rowBox);

            var charLabelText = isMultiLayer
                ? (isSelectedCharHeader ? $"* {ct.DisplayName} ({compiledChar.Layers.Count}L)" : Loc.FormatFallback("timeline.character_layers_badge", "{0} ({1}L)", ct.DisplayName, compiledChar.Layers.Count))
                : (isSelectedCharHeader || isActiveChar ? $"* {ct.DisplayName}" : ct.DisplayName);

            var selectBtn = new Button
            {
                Text = charLabelText,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Alignment = HorizontalAlignment.Left,
                ClipText = true,
                Flat = !isSelectedCharHeader && !(isActiveChar && !isMultiLayer),
                TooltipText = isMultiLayer
                    ? $"Select character '{ct.DisplayName}' ({compiledChar.Layers.Count} timeline layers — F2 to rename, Del to delete character and all layers)"
                    : $"Edit '{ct.DisplayName}' in Scene Flow Graph (Start +{ct.StartOffsetSeconds:0.00}s — F2 to rename, Del to delete)"
            };
            selectBtn.Pressed += () =>
            {
                SelectActiveCharacter(capturedTrackId, selectInInspector: true);
                _canvas.GrabFocus();
            };
            selectBtn.GuiInput += @event =>
            {
                if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
                {
                    SelectActiveCharacter(capturedTrackId, selectInInspector: true);
                    _canvas.GrabFocus();
                    ShowCharacterHeaderContextMenu(capturedTrackId);
                    selectBtn.AcceptEvent();
                }
            };
            rowBox.AddChild(selectBtn);

            var addLayerBtn = new Button
            {
                Text = Loc.T("timeline.add_layer", "+L"),
                TooltipText = Loc.T("timeline.add_layer_tooltip", "Append a lower-priority animation timeline layer below the lowest existing layer"),
                CustomMinimumSize = new Vector2(30, 0)
            };
            addLayerBtn.Pressed += () => AppendTimelineLayer(capturedTrackId);
            rowBox.AddChild(addLayerBtn);

            var visBtn = new Button
            {
                Text = ct.Visible ? "V" : "-",
                TooltipText = "Toggle visibility",
                CustomMinimumSize = new Vector2(26, 0)
            };
            visBtn.Pressed += () =>
            {
                if (_project?.TryGetCharacterTrack(capturedTrackId) is CharacterTrack cur)
                    _history.Execute(new UpdateCharacterTrackCommand(_project, cur with { Visible = !cur.Visible }), allowMerge: false);
            };
            rowBox.AddChild(visBtn);

            _headersColumn.AddChild(charCell);

            if (!isMultiLayer)
            {
                rows.Add(new SequencerRowDescriptor(
                    SequencerRowKind.Character,
                    ct.TrackId,
                    CompiledCharacter: compiledChar,
                    CompiledLayer: compiledChar.Layers[0]));
            }
            else
            {
                // Multi-layer character summary header row on canvas
                rows.Add(new SequencerRowDescriptor(
                    SequencerRowKind.CharacterGroupHeader,
                    ct.TrackId,
                    CompiledCharacter: compiledChar));

                // Stacked ordered timeline layer rows: Timeline 0 (highest priority) -> Timeline N-1 (lowest)
                for (var layerIdx = 0; layerIdx < compiledChar.Layers.Count; layerIdx++)
                {
                    var compiledLayer = compiledChar.Layers[layerIdx];
                    var layer = compiledLayer.Layer;
                    var isSelectedLayer = _selection.Kind == SequencerSelectionKind.CharacterLayer &&
                                          string.Equals(_selection.TrackId, ct.TrackId, StringComparison.Ordinal) &&
                                          string.Equals(_selection.ItemId, layer.LayerId, StringComparison.Ordinal);
                    var isActiveLayerGraph = isActiveChar && string.Equals(layer.LayerId, _activeLayerId, StringComparison.Ordinal);
                    var layerBg = isSelectedLayer ? palette.ButtonPressed : palette.SurfaceElevated;

                    var layerCell = CreateHeaderCell(TrackRowHeight, layerBg);
                    var layerRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                    layerCell.AddChild(layerRow);

                    var capturedLayerId = layer.LayerId;
                    var capturedLayerIdx = layerIdx;

                    var layerBtn = new Button
                    {
                        Text = isSelectedLayer
                            ? $"* T{layerIdx}: {layer.Name}"
                            : (isActiveLayerGraph ? $"> T{layerIdx}: {layer.Name}" : $"  T{layerIdx}: {layer.Name}"),
                        SizeFlagsHorizontal = SizeFlags.ExpandFill,
                        Alignment = HorizontalAlignment.Left,
                        ClipText = true,
                        Flat = !isSelectedLayer,
                        TooltipText = $"Timeline {layerIdx} (Priority {layerIdx}{(layerIdx == 0 ? " - Highest" : "")}) — click to select layer (Del to remove layer)"
                    };
                    layerBtn.Pressed += () =>
                    {
                        SelectActiveGraph(capturedTrackId, capturedLayerId, selectInInspector: true, inspectLayerInsteadOfCharacter: true);
                        _canvas.GrabFocus();
                    };
                    layerBtn.GuiInput += @event =>
                    {
                        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
                        {
                            SelectActiveGraph(capturedTrackId, capturedLayerId, selectInInspector: true, inspectLayerInsteadOfCharacter: true);
                            _canvas.GrabFocus();
                            ShowLayerHeaderContextMenu(capturedTrackId, capturedLayerId, capturedLayerIdx, compiledChar.Layers.Count);
                            layerBtn.AcceptEvent();
                        }
                    };
                    layerRow.AddChild(layerBtn);

                    var upBtn = new Button
                    {
                        Text = "^",
                        Disabled = layerIdx == 0,
                        TooltipText = Loc.T("timeline.layer_up_tooltip", "Move timeline layer up (higher priority)"),
                        CustomMinimumSize = new Vector2(22, 0)
                    };
                    upBtn.Pressed += () =>
                    {
                        if (_project is not null && capturedLayerIdx > 0)
                            _history.Execute(new ReorderCharacterTimelineLayerCommand(_project, capturedTrackId, capturedLayerIdx, capturedLayerIdx - 1), allowMerge: false);
                    };
                    layerRow.AddChild(upBtn);

                    var downBtn = new Button
                    {
                        Text = "v",
                        Disabled = layerIdx >= compiledChar.Layers.Count - 1,
                        TooltipText = Loc.T("timeline.layer_down_tooltip", "Move timeline layer down (lower priority)"),
                        CustomMinimumSize = new Vector2(22, 0)
                    };
                    downBtn.Pressed += () =>
                    {
                        if (_project is not null && capturedLayerIdx < compiledChar.Layers.Count - 1)
                            _history.Execute(new ReorderCharacterTimelineLayerCommand(_project, capturedTrackId, capturedLayerIdx, capturedLayerIdx + 1), allowMerge: false);
                    };
                    layerRow.AddChild(downBtn);

                    var muteBtn = new Button
                    {
                        Text = "M",
                        ToggleMode = true,
                        ButtonPressed = layer.Muted,
                        TooltipText = Loc.T("timeline.layer_mute_tooltip", "Mute timeline layer"),
                        CustomMinimumSize = new Vector2(24, 0)
                    };
                    muteBtn.Toggled += muted =>
                    {
                        var currentLayer = _project?.TryGetTimelineLayer(capturedTrackId, capturedLayerId);
                        if (_project is not null && currentLayer is not null && currentLayer.Muted != muted)
                            _history.Execute(new UpdateCharacterTimelineLayerCommand(_project, capturedTrackId, currentLayer with { Muted = muted }), allowMerge: false);
                    };
                    layerRow.AddChild(muteBtn);

                    var removeBtn = new Button
                    {
                        Text = "x",
                        TooltipText = Loc.T("timeline.layer_remove_tooltip", "Remove timeline layer"),
                        CustomMinimumSize = new Vector2(22, 0)
                    };
                    removeBtn.Pressed += () =>
                    {
                        if (_project is not null)
                            _history.Execute(new RemoveCharacterTimelineLayerCommand(_project, capturedTrackId, capturedLayerId), allowMerge: false);
                    };
                    layerRow.AddChild(removeBtn);

                    _headersColumn.AddChild(layerCell);
                    rows.Add(new SequencerRowDescriptor(
                        SequencerRowKind.CharacterLayer,
                        ct.TrackId,
                        CompiledCharacter: compiledChar,
                        CompiledLayer: compiledLayer));
                }
            }

            // Compact Parts / Physics Cues sub-row (only shown when this character has 1+ timed cues)
            if (ct.StateCues.Count > 0)
            {
                var cueRowSelected = _selection.Kind == SequencerSelectionKind.CharacterStateCue &&
                                     string.Equals(_selection.TrackId, ct.TrackId, StringComparison.Ordinal);
                var cueCell = CreateHeaderCell(TrackRowHeight, cueRowSelected ? palette.ButtonPressed : palette.SurfaceElevated);
                var cueRowBox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                cueCell.AddChild(cueRowBox);

                cueRowBox.AddChild(new Label
                {
                    Text = $"  Parts/Physics ({ct.StateCues.Count})",
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    ClipText = true,
                    Modulate = new Color(0.56f, 0.88f, 0.84f)
                });

                var addCueMiniBtn = new Button
                {
                    Text = "+",
                    TooltipText = "Add timed Part / Physics Cue at playhead",
                    CustomMinimumSize = new Vector2(22, 0)
                };
                addCueMiniBtn.Pressed += () => AddCharacterStateCueAtTime(capturedTrackId, _playbackTime);
                cueRowBox.AddChild(addCueMiniBtn);

                _headersColumn.AddChild(cueCell);
                rows.Add(new SequencerRowDescriptor(
                    SequencerRowKind.CharacterCues,
                    ct.TrackId,
                    CompiledCharacter: compiledChar));
            }

            // Compact Deterministic Ragdoll sub-row (only shown when this character has 1+ ragdoll spans)
            if (ct.RagdollSpans.Count > 0)
            {
                var ragRowSelected = _selection.Kind == SequencerSelectionKind.CharacterRagdollSpan &&
                                     string.Equals(_selection.TrackId, ct.TrackId, StringComparison.Ordinal);
                var ragCell = CreateHeaderCell(TrackRowHeight, ragRowSelected ? palette.ButtonPressed : new Color(0.22f, 0.16f, 0.14f));
                var ragRowBox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                ragCell.AddChild(ragRowBox);

                ragRowBox.AddChild(new Label
                {
                    Text = $"  Ragdoll ({ct.RagdollSpans.Count})",
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    ClipText = true,
                    Modulate = new Color(0.98f, 0.72f, 0.46f)
                });

                var addRagMiniBtn = new Button
                {
                    Text = "+",
                    TooltipText = "Add deterministic Ragdoll span at playhead",
                    CustomMinimumSize = new Vector2(22, 0)
                };
                addRagMiniBtn.Pressed += () => AddCharacterRagdollSpanAtTime(capturedTrackId, _playbackTime);
                ragRowBox.AddChild(addRagMiniBtn);

                _headersColumn.AddChild(ragCell);
                rows.Add(new SequencerRowDescriptor(
                    SequencerRowKind.CharacterRagdoll,
                    ct.TrackId,
                    CompiledCharacter: compiledChar));
            }

            // Compact Transform sub-row (only shown when this character has 1+ instantaneous transform cues)
            if (ct.TransformCues.Count > 0)
            {
                AddTransformCuesSubRow(
                    rows,
                    palette,
                    SceneTransformCueTargetKind.Character,
                    ct.TrackId,
                    ct.TransformCues.Count);
            }
        }

        // Multi-Character Sync Locks Row (shown when any sync group exists)
        if (_project.SyncGroups.Count > 0)
        {
            var syncCell = CreateHeaderCell(TrackRowHeight, palette.SurfaceElevated);
            var syncRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            syncCell.AddChild(syncRow);
            syncRow.AddChild(new Label
            {
                Text = Loc.T("timeline.sync_row_label", "Actor Sync Locks"),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Modulate = palette.SeverityInfo,
                ClipText = true
            });
            _headersColumn.AddChild(syncCell);
            rows.Add(new SequencerRowDescriptor(SequencerRowKind.SyncGroup, "sync_locks"));
        }

        // Interactive Props Rows (shown when any scene prop exists)
        foreach (var prop in _project.Props)
        {
            var capturedPropId = prop.PropId;
            var isSelectedProp = _selection.Kind == SequencerSelectionKind.SceneProp &&
                                 string.Equals(_selection.ItemId, prop.PropId, StringComparison.Ordinal);
            var propCell = CreateHeaderCell(TrackRowHeight, isSelectedProp ? palette.ButtonPressed : palette.SurfacePanel);
            var propRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            propCell.AddChild(propRow);

            var propBtn = new Button
            {
                Text = $"Prop: {prop.DisplayName}",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Alignment = HorizontalAlignment.Left,
                ClipText = true,
                Flat = !isSelectedProp,
                TooltipText = $"Inspect prop '{prop.DisplayName}' ({prop.Kind}, {prop.Anchors.Count} anchor(s))"
            };
            propBtn.Pressed += () =>
            {
                ApplySelection(new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: capturedPropId));
                RebuildHeadersAndRows();
                _canvas.GrabFocus();
            };
            propBtn.GuiInput += @event =>
            {
                if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
                {
                    ApplySelection(new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: capturedPropId));
                    RebuildHeadersAndRows();
                    _canvas.GrabFocus();
                    ShowPropContextMenu(capturedPropId);
                    propBtn.AcceptEvent();
                }
            };
            propRow.AddChild(propBtn);

            var propVisBtn = new Button
            {
                Text = prop.Visible ? "V" : "-",
                TooltipText = "Toggle visibility",
                CustomMinimumSize = new Vector2(26, 0)
            };
            propVisBtn.Pressed += () =>
            {
                if (_project?.TryGetProp(capturedPropId) is SceneProp cur)
                    _history.Execute(new UpdateScenePropCommand(_project, cur with { Visible = !cur.Visible }), allowMerge: false);
            };
            propRow.AddChild(propVisBtn);

            _headersColumn.AddChild(propCell);
            rows.Add(new SequencerRowDescriptor(SequencerRowKind.SceneProp, prop.PropId, SceneProp: prop));

            if (prop.TransformCues.Count > 0)
            {
                AddTransformCuesSubRow(
                    rows,
                    palette,
                    SceneTransformCueTargetKind.Prop,
                    prop.PropId,
                    prop.TransformCues.Count);
            }
        }

        // Imported Sceneries Rows
        foreach (var scenery in _project.Sceneries)
        {
            var capturedSceneryId = scenery.SceneryId;
            var isSelectedScenery = _selection.Kind == SequencerSelectionKind.SceneScenery &&
                                    string.Equals(_selection.ItemId, scenery.SceneryId, StringComparison.Ordinal);
            var scCell = CreateHeaderCell(TrackRowHeight, isSelectedScenery ? palette.ButtonPressed : new Color(0.14f, 0.20f, 0.17f));
            var scRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            scCell.AddChild(scRow);

            var scBtn = new Button
            {
                Text = $"Scenery: {scenery.DisplayName}",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Alignment = HorizontalAlignment.Left,
                ClipText = true,
                Flat = !isSelectedScenery,
                Modulate = new Color(0.56f, 0.94f, 0.74f),
                TooltipText = $"Inspect scenery '{scenery.DisplayName}' ({scenery.AssetPath})"
            };
            scBtn.Pressed += () =>
            {
                ApplySelection(new SequencerSelection(SequencerSelectionKind.SceneScenery, ItemId: capturedSceneryId));
                RebuildHeadersAndRows();
                _canvas.GrabFocus();
            };
            scBtn.GuiInput += @event =>
            {
                if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
                {
                    ApplySelection(new SequencerSelection(SequencerSelectionKind.SceneScenery, ItemId: capturedSceneryId));
                    RebuildHeadersAndRows();
                    _canvas.GrabFocus();
                    ShowSceneryContextMenu(capturedSceneryId);
                    scBtn.AcceptEvent();
                }
            };
            scRow.AddChild(scBtn);

            var scVisBtn = new Button
            {
                Text = scenery.Visible ? "V" : "-",
                TooltipText = "Toggle visibility",
                CustomMinimumSize = new Vector2(26, 0)
            };
            scVisBtn.Pressed += () =>
            {
                if (_project?.TryGetScenery(capturedSceneryId) is SceneScenery cur)
                    _history.Execute(new UpdateSceneSceneryCommand(_project, cur with { Visible = !cur.Visible }), allowMerge: false);
            };
            scRow.AddChild(scVisBtn);

            _headersColumn.AddChild(scCell);
            rows.Add(new SequencerRowDescriptor(SequencerRowKind.SceneScenery, scenery.SceneryId, SceneScenery: scenery));

            if (scenery.TransformCues.Count > 0)
            {
                AddTransformCuesSubRow(
                    rows,
                    palette,
                    SceneTransformCueTargetKind.Scenery,
                    scenery.SceneryId,
                    scenery.TransformCues.Count);
            }
        }

        // Camera Track Row
        {
            var camCell = CreateHeaderCell(TrackRowHeight, new Color(0.17f, 0.16f, 0.22f));
            var rowBox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            camCell.AddChild(rowBox);

            var label = new Label
            {
                Text = _project.CameraTrack.Enabled ? "Camera (Director)" : "Camera [Bypassed]",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Modulate = new Color(0.92f, 0.80f, 0.98f),
                ClipText = true
            };
            rowBox.AddChild(label);
            _headersColumn.AddChild(camCell);
            rows.Add(new SequencerRowDescriptor(SequencerRowKind.Camera, _project.CameraTrack.TrackId));
        }

        // Environment / Lookbook Row
        {
            var envCell = CreateHeaderCell(TrackRowHeight, new Color(0.18f, 0.18f, 0.15f));
            var rowBox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            envCell.AddChild(rowBox);

            var defPreset = LookbookPresetCatalog.Get(_project.EnvironmentTrack.DefaultPreset);
            var envBtn = new Button
            {
                Text = $"Lookbook: {defPreset.DisplayName}",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Alignment = HorizontalAlignment.Left,
                ClipText = true,
                Flat = true,
                Modulate = new Color(0.98f, 0.88f, 0.56f),
                TooltipText = "Click to inspect Default Studio Lookbook preset"
            };
            envBtn.Pressed += () =>
            {
                ApplySelection(new SequencerSelection(SequencerSelectionKind.EnvironmentDefault));
            };
            rowBox.AddChild(envBtn);
            _headersColumn.AddChild(envCell);
            rows.Add(new SequencerRowDescriptor(SequencerRowKind.Environment, _project.EnvironmentTrack.TrackId));
        }

        // Audio Track Rows
        foreach (var audioTrack in _project.AudioTracks)
        {
            var capturedTrackId = audioTrack.TrackId;
            var isSelectedAudio = _selection.Kind == SequencerSelectionKind.AudioTrack &&
                                  string.Equals(_selection.TrackId, audioTrack.TrackId, StringComparison.Ordinal);
            var audCell = CreateHeaderCell(TrackRowHeight, isSelectedAudio ? palette.ButtonPressed : new Color(0.14f, 0.19f, 0.18f));
            var rowBox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            audCell.AddChild(rowBox);

            var audBtn = new Button
            {
                Text = $"Audio: {audioTrack.Name}",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Alignment = HorizontalAlignment.Left,
                ClipText = true,
                Flat = !isSelectedAudio,
                Modulate = new Color(0.64f, 0.94f, 0.86f),
                TooltipText = $"Select audio track '{audioTrack.Name}' (F2 to rename, Del to remove)"
            };
            audBtn.Pressed += () =>
            {
                ApplySelection(new SequencerSelection(SequencerSelectionKind.AudioTrack, TrackId: capturedTrackId));
                RebuildHeadersAndRows();
                _canvas.GrabFocus();
            };
            audBtn.GuiInput += @event =>
            {
                if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
                {
                    ApplySelection(new SequencerSelection(SequencerSelectionKind.AudioTrack, TrackId: capturedTrackId));
                    RebuildHeadersAndRows();
                    _canvas.GrabFocus();
                    ShowAudioTrackHeaderContextMenu(capturedTrackId);
                    audBtn.AcceptEvent();
                }
            };
            rowBox.AddChild(audBtn);
            var muteBtn = new Button
            {
                Text = "M",
                ToggleMode = true,
                ButtonPressed = audioTrack.Muted,
                TooltipText = "Mute audio track",
                CustomMinimumSize = new Vector2(26, 0)
            };
            muteBtn.Toggled += muted =>
            {
                var current = _project?.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, capturedTrackId, StringComparison.Ordinal));
                if (_project is not null && current is not null && current.Muted != muted)
                    _history.Execute(new UpdateAudioTrackCommand(_project, current with { Muted = muted }), allowMerge: false);
            };
            rowBox.AddChild(muteBtn);

            var soloBtn = new Button
            {
                Text = "S",
                ToggleMode = true,
                ButtonPressed = audioTrack.Solo,
                TooltipText = "Solo audio track",
                CustomMinimumSize = new Vector2(26, 0)
            };
            soloBtn.Toggled += solo =>
            {
                var current = _project?.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, capturedTrackId, StringComparison.Ordinal));
                if (_project is not null && current is not null && current.Solo != solo)
                    _history.Execute(new UpdateAudioTrackCommand(_project, current with { Solo = solo }), allowMerge: false);
            };
            rowBox.AddChild(soloBtn);

            _headersColumn.AddChild(audCell);
            rows.Add(new SequencerRowDescriptor(SequencerRowKind.Audio, audioTrack.TrackId, AudioTrack: audioTrack));
        }

        _canvas.BindData(_project, _compiledTimeline, rows, _activeCharacterTrackId, _activeLayerId, _selection, _pixelsPerSecond, _playbackTime);

        if (hadFocusInHeaders)
            _canvas.GrabFocus();
    }

    private bool IsFocusInsideControl(Control container)
    {
        var owner = GetViewport()?.GuiGetFocusOwner();
        if (owner is null)
            return false;

        Node? cursor = owner;
        while (cursor is not null)
        {
            if (ReferenceEquals(cursor, container))
                return true;
            cursor = cursor.GetParent();
        }

        return false;
    }

    private void AddCameraShotAtPlayhead(DirectorShotPreset preset) => AddCameraShotAtTime(preset, _playbackTime);

    private void AddCameraShotAtTime(DirectorShotPreset preset, float timeSeconds)
    {
        if (_project is null)
            return;

        var startTime = MathF.Round(MathF.Max(0f, timeSeconds), 2);
        var shotId = AllocateId("shot");
        var shot = new CameraShot
        {
            ShotId = shotId,
            StartTime = startTime,
            DurationSeconds = 2.5f,
            Preset = preset,
            TargetCharacterTrackId = _activeCharacterTrackId,
            TargetBone = CameraShot.GetDefaultTargetBone(preset)
        };

        _history.Execute(new AddCameraShotCommand(_project, shot), allowMerge: false);
        _selection = new SequencerSelection(SequencerSelectionKind.CameraShot, ItemId: shotId);
        _canvas.SetSelection(_selection);
        _inspector.Bind(_project, _selection);
    }

    private void AddCharacterStateCueAtTime(string trackId, float timeSeconds)
    {
        if (_project?.TryGetCharacterTrack(trackId) is not CharacterTrack ct)
            return;

        var cueId = AllocateId("ccue");
        var cue = new CharacterStateCue
        {
            CueId = cueId,
            StartTime = MathF.Round(MathF.Max(0f, timeSeconds), 2),
            Label = $"Cue {ct.StateCues.Count + 1}"
        };

        _history.Execute(new AddCharacterStateCueCommand(_project, trackId, cue), allowMerge: false);
        ApplySelection(new SequencerSelection(SequencerSelectionKind.CharacterStateCue, TrackId: trackId, ItemId: cueId));
        RebuildHeadersAndRows();
        _canvas.GrabFocus();
    }

    private void AddRagdollSpanAtPlayhead()
    {
        var trackId = _activeCharacterTrackId ?? _project?.CharacterTracks.FirstOrDefault()?.TrackId;
        if (!string.IsNullOrWhiteSpace(trackId))
            AddCharacterRagdollSpanAtTime(trackId, _playbackTime);
    }

    private void AddCharacterRagdollSpanAtTime(string trackId, float timeSeconds)
    {
        if (_project?.TryGetCharacterTrack(trackId) is not CharacterTrack ct)
            return;

        var spanId = AllocateId("ragdoll");
        var span = new CharacterRagdollSpan
        {
            SpanId = spanId,
            StartTime = MathF.Round(MathF.Max(0f, timeSeconds), 2),
            DurationSeconds = 3.0f,
            Label = $"Ragdoll {ct.RagdollSpans.Count + 1}"
        };

        _history.Execute(new AddCharacterRagdollSpanCommand(_project, trackId, span), allowMerge: false);
        ApplySelection(new SequencerSelection(SequencerSelectionKind.CharacterRagdollSpan, TrackId: trackId, ItemId: spanId));
        RebuildHeadersAndRows();
        _canvas.GrabFocus();
    }

    private bool PromptRenameCharacterRagdollSpan(string trackId, string spanId)
    {
        if (_project?.TryGetCharacterRagdollSpan(trackId, spanId) is not CharacterRagdollSpan span)
            return false;

        OpenRenameDialog(
            "Rename Ragdoll Span",
            span.EffectiveLabel,
            newName =>
            {
                if (_project?.TryGetCharacterRagdollSpan(trackId, spanId) is CharacterRagdollSpan cur &&
                    !string.Equals(cur.Label, newName, StringComparison.Ordinal))
                {
                    _history.Execute(new UpdateCharacterRagdollSpanCommand(_project, trackId, cur with { Label = newName }), allowMerge: false);
                }
            });
        return true;
    }

    private void AddEnvironmentCueAtPlayhead() => AddEnvironmentCueAtTime(_playbackTime);

    private void AddEnvironmentCueAtTime(float timeSeconds)
    {
        if (_project is null)
            return;

        var cueId = AllocateId("cue");
        var cue = new EnvironmentCue
        {
            CueId = cueId,
            StartTime = MathF.Round(MathF.Max(0f, timeSeconds), 2),
            TransitionDurationSeconds = 0.4f,
            Preset = _project.EnvironmentTrack.DefaultPreset
        };

        _history.Execute(new AddEnvironmentCueCommand(_project, cue), allowMerge: false);
        _selection = new SequencerSelection(SequencerSelectionKind.EnvironmentCue, ItemId: cueId);
        _canvas.SetSelection(_selection);
        _inspector.Bind(_project, _selection);
    }

    private void AddAudioClipAtPlayhead() => AddAudioClipAtTime(_playbackTime, targetTrackId: null);

    private void AddAudioClipAtTime(float timeSeconds, string? targetTrackId)
    {
        if (_project is null)
            return;

        var targetTrack = targetTrackId is not null
            ? _project.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, targetTrackId, StringComparison.Ordinal))
            : _project.AudioTracks.FirstOrDefault();
        if (targetTrack is null)
        {
            var newTrack = new AudioTrack
            {
                TrackId = "audio_main",
                Name = "Score & Foley",
                Role = AudioBusRole.Music
            };
            _history.Execute(new AddAudioTrackCommand(_project, newTrack), allowMerge: false);
            targetTrack = newTrack;
        }

        var clipId = AllocateId("aclip");
        var clip = new AudioTrackClip
        {
            ClipId = clipId,
            Label = $"Cue {_nextGeneratedId}",
            AssetPath = "audio/cue_placeholder.ogg",
            StartTime = MathF.Round(MathF.Max(0f, timeSeconds), 2),
            DurationSeconds = 2.0f,
            FadeInSeconds = 0.15f,
            FadeOutSeconds = 0.25f,
            TargetCharacterTrackId = _activeCharacterTrackId
        };

        _history.Execute(new AddAudioClipCommand(_project, targetTrack.TrackId, clip), allowMerge: false);
        _selection = new SequencerSelection(SequencerSelectionKind.AudioClip, TrackId: targetTrack.TrackId, ItemId: clipId);
        _canvas.SetSelection(_selection);
        _inspector.Bind(_project, _selection);
    }

    private void AddSceneProp(ScenePropKind kind)
    {
        if (_project is null)
            return;

        var propId = AllocateId("prop");
        var offsetIdx = _project.Props.Count;
        var pos = new SceneVec3(0.6f + (offsetIdx * 0.9f), 0f, 1.5f);
        var prop = SceneProp.CreatePreset(propId, kind, new SceneTransform(pos, yawDegrees: 180f, scale: 1.0f));

        _history.Execute(new AddScenePropCommand(_project, prop), allowMerge: false);
        ApplySelection(new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: propId));
    }

    private void AddSyncGroupAtPlayhead() => AddSyncGroupAtTime(_playbackTime);

    private void AddSyncGroupAtTime(float timeSeconds)
    {
        if (_project is null || _project.CharacterTracks.Count < 2)
            return;

        var leaderId = _activeCharacterTrackId ?? _project.CharacterTracks[0].TrackId;
        var follower = _project.CharacterTracks.FirstOrDefault(t => !string.Equals(t.TrackId, leaderId, StringComparison.Ordinal));
        if (follower is null)
            return;

        var syncId = AllocateId("sync");
        var sync = new MultiCharacterSyncGroup
        {
            SyncId = syncId,
            Label = "Hand-Hold Sync",
            AnimationId = "builtin_starter/locomotion:hand_hold_walk",
            StartTime = MathF.Round(MathF.Max(0f, timeSeconds), 2),
            DurationSeconds = 2.0f,
            BlendSeconds = 0.25f,
            LeaderCharacterTrackId = leaderId,
            FollowerCharacterTrackId = follower.TrackId,
            RelativeOffset = new SceneVec3(0.68f, 0f, 0f),
            RelativeYawDegrees = 0f,
            EnableHandContactIk = true
        };

        _history.Execute(new AddSyncGroupCommand(_project, sync), allowMerge: false);
        _selection = new SequencerSelection(SequencerSelectionKind.SyncGroup, ItemId: syncId);
        _canvas.SetSelection(_selection);
        _inspector.Bind(_project, _selection);
    }

    // --- Context Menus (Track Headers & Canvas Lanes) ---

    private void BeginContextMenu(out int nextId)
    {
        _contextMenu.Clear();
        _contextActions.Clear();
        nextId = 1;
    }

    private void AddContextItem(ref int nextId, string label, Action action, bool disabled = false)
    {
        var id = nextId++;
        _contextMenu.AddItem(label, id);
        if (disabled)
            _contextMenu.SetItemDisabled(_contextMenu.GetItemIndex(id), true);
        _contextActions[id] = action;
    }

    private void PopupContextMenuAtCursor()
    {
        if (_contextMenu.ItemCount == 0)
            return;

        WorkspaceContextMenuHelper.ShowAtCursor(_contextMenu, this);
    }

    private void ShowCharacterHeaderContextMenu(string trackId)
    {
        if (_project is null || _project.TryGetCharacterTrack(trackId) is not CharacterTrack ct)
            return;

        BeginContextMenu(out var id);
        AddContextItem(ref id, Loc.T("context_menu.rename", "Rename...  [F2]"), () => PromptRenameCharacterTrack(trackId));
        AddContextItem(ref id, Loc.T("context_menu.add_layer", "Add Timeline Layer"), () => AppendTimelineLayer(trackId));
        AddContextItem(ref id, "Add Ragdoll Span at Playhead", () => AddCharacterRagdollSpanAtTime(trackId, _playbackTime));
        AddContextItem(ref id, Loc.T("context_menu.toggle_visibility", "Toggle Visibility"), () =>
        {
            if (_project.TryGetCharacterTrack(trackId) is CharacterTrack cur)
                _history.Execute(new UpdateCharacterTrackCommand(_project, cur with { Visible = !cur.Visible }), allowMerge: false);
        });
        _contextMenu.AddSeparator();
        AddContextItem(
            ref id,
            Loc.T("context_menu.remove_character", "Remove Character Track  [Del]"),
            () => _history.Execute(new RemoveCharacterTrackCommand(_project, trackId), allowMerge: false),
            disabled: _project.CharacterTracks.Count <= 1);
        PopupContextMenuAtCursor();
    }

    private void ShowLayerHeaderContextMenu(string trackId, string layerId, int layerIdx, int layerCount)
    {
        if (_project is null || _project.TryGetTimelineLayer(trackId, layerId) is not CharacterTimelineLayer layer)
            return;

        BeginContextMenu(out var id);
        AddContextItem(ref id, Loc.T("context_menu.rename", "Rename...  [F2]"), () => PromptRenameTimelineLayer(trackId, layerId));
        AddContextItem(ref id, Loc.T("context_menu.focus_node", "Focus Node in Scene Flow Graph"),
            () => SelectActiveGraph(trackId, layerId, selectInInspector: true, inspectLayerInsteadOfCharacter: true));
        AddContextItem(ref id, Loc.T("context_menu.add_layer", "Add Timeline Layer"), () => AppendTimelineLayer(trackId));
        _contextMenu.AddSeparator();
        AddContextItem(
            ref id,
            Loc.T("context_menu.move_layer_up", "Move Layer Up (Higher Priority)"),
            () => _history.Execute(new ReorderCharacterTimelineLayerCommand(_project, trackId, layerIdx, layerIdx - 1), allowMerge: false),
            disabled: layerIdx <= 0);
        AddContextItem(
            ref id,
            Loc.T("context_menu.move_layer_down", "Move Layer Down (Lower Priority)"),
            () => _history.Execute(new ReorderCharacterTimelineLayerCommand(_project, trackId, layerIdx, layerIdx + 1), allowMerge: false),
            disabled: layerIdx >= layerCount - 1);
        AddContextItem(ref id, Loc.T("context_menu.toggle_mute", "Toggle Mute"), () =>
        {
            if (_project.TryGetTimelineLayer(trackId, layerId) is CharacterTimelineLayer cur)
                _history.Execute(new UpdateCharacterTimelineLayerCommand(_project, trackId, cur with { Muted = !cur.Muted }), allowMerge: false);
        });
        _contextMenu.AddSeparator();
        AddContextItem(
            ref id,
            Loc.T("context_menu.remove_layer", "Remove Timeline Layer  [Del]"),
            () => _history.Execute(new RemoveCharacterTimelineLayerCommand(_project, trackId, layerId), allowMerge: false),
            disabled: layerCount <= 1);
        PopupContextMenuAtCursor();
    }

    private void ShowPropContextMenu(string propId)
    {
        if (_project is null || _project.TryGetProp(propId) is null)
            return;

        BeginContextMenu(out var id);
        AddContextItem(ref id, Loc.T("context_menu.rename", "Rename...  [F2]"), () => PromptRenameProp(propId));
        AddContextItem(ref id, Loc.T("context_menu.toggle_visibility", "Toggle Visibility"), () =>
        {
            if (_project.TryGetProp(propId) is SceneProp cur)
                _history.Execute(new UpdateScenePropCommand(_project, cur with { Visible = !cur.Visible }), allowMerge: false);
        });
        _contextMenu.AddSeparator();
        AddContextItem(ref id, Loc.T("context_menu.remove_prop", "Remove Prop  [Del]"), () =>
        {
            _history.Execute(new RemoveScenePropCommand(_project, propId), allowMerge: false);
            ApplySelection(default);
        });
        PopupContextMenuAtCursor();
    }

    private void ShowSceneryContextMenu(string sceneryId)
    {
        if (_project is null || _project.TryGetScenery(sceneryId) is null)
            return;

        BeginContextMenu(out var id);
        AddContextItem(ref id, Loc.T("context_menu.rename", "Rename...  [F2]"), () => PromptRenameScenery(sceneryId));
        AddContextItem(ref id, Loc.T("context_menu.toggle_visibility", "Toggle Visibility"), () =>
        {
            if (_project.TryGetScenery(sceneryId) is SceneScenery cur)
                _history.Execute(new UpdateSceneSceneryCommand(_project, cur with { Visible = !cur.Visible }), allowMerge: false);
        });
        _contextMenu.AddSeparator();
        AddContextItem(ref id, "Remove Scenery  [Del]", () =>
        {
            _history.Execute(new RemoveSceneSceneryCommand(_project, sceneryId), allowMerge: false);
            ApplySelection(default);
        });
        PopupContextMenuAtCursor();
    }

    private void ShowAudioTrackHeaderContextMenu(string audioTrackId)
    {
        var track = _project?.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, audioTrackId, StringComparison.Ordinal));
        if (_project is null || track is null)
            return;

        BeginContextMenu(out var id);
        AddContextItem(ref id, Loc.T("context_menu.rename", "Rename...  [F2]"), () => PromptRenameAudioTrack(audioTrackId));
        AddContextItem(ref id, Loc.T("context_menu.add_audio_here", "Add Audio Clip Here"), () => AddAudioClipAtTime(_playbackTime, audioTrackId));
        AddContextItem(ref id, Loc.T("context_menu.toggle_mute", "Toggle Mute"), () =>
        {
            var cur = _project.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, audioTrackId, StringComparison.Ordinal));
            if (cur is not null)
                _history.Execute(new UpdateAudioTrackCommand(_project, cur with { Muted = !cur.Muted }), allowMerge: false);
        });
        _contextMenu.AddSeparator();
        AddContextItem(ref id, Loc.T("context_menu.remove_audio_track", "Remove Audio Track  [Del]"), () =>
        {
            _history.Execute(new RemoveAudioTrackCommand(_project, audioTrackId), allowMerge: false);
            ApplySelection(default);
        });
        PopupContextMenuAtCursor();
    }

    private void ShowCanvasContextMenu(SequencerRowDescriptor? row, float clickedTime)
    {
        if (_project is null || _isPlaybackLocked)
            return;

        _contextClickTime = MathF.Max(0f, clickedTime);
        var roundedTime = MathF.Round(_contextClickTime, 2);
        BeginContextMenu(out var id);

        if (row is null)
        {
            AddContextItem(ref id, Loc.FormatFallback("context_menu.jump_playhead", "Jump Playhead Here ({0}s)", roundedTime.ToString("0.00", CultureInfo.InvariantCulture)),
                () => ScrubRequested?.Invoke(_contextClickTime));
            PopupContextMenuAtCursor();
            return;
        }

        switch (row.Kind)
        {
            case SequencerRowKind.Character or SequencerRowKind.CharacterLayer when row.CompiledCharacter is CompiledCharacterTrack cct && row.CompiledLayer is CompiledCharacterTimelineLayer singleLayer:
            {
                var trackId = cct.Track.TrackId;
                var layer = singleLayer.Layer;
                var localTime = _contextClickTime - layer.StartOffsetSeconds;
                var hitSeg = singleLayer.CompiledGraphTrack.Segments.LastOrDefault(
                    s => localTime >= s.StartTime && localTime <= s.EndTime);

                if (hitSeg is not null && !hitSeg.IsBridgeSegment)
                {
                    var capturedNode = hitSeg.SourceNodeId;
                    AddContextItem(ref id, Loc.T("context_menu.focus_node", "Focus Node in Scene Flow Graph"), () =>
                    {
                        SelectActiveGraph(trackId, layer.LayerId, selectInInspector: true, inspectLayerInsteadOfCharacter: cct.Layers.Count > 1);
                        GraphNodeFocusRequested?.Invoke(trackId, layer.LayerId, capturedNode);
                    });
                }

                _contextTargetTrackId = trackId;
                _contextTargetLayerId = layer.LayerId;
                if (_menuAnimationIds.Count > 0)
                {
                    _contextMenu.AddSubmenuNodeItem("Add Animation to Track", _addAnimSubmenu);
                    _contextMenu.AddSubmenuNodeItem(
                        $"Add Animation on New Layer ({roundedTime.ToString("0.00", CultureInfo.InvariantCulture)}s)",
                        _addAnimLayerSubmenu);
                    _contextMenu.AddSeparator();
                }

                AddContextItem(ref id, Loc.T("context_menu.add_layer", "Add Timeline Layer"), () => AppendTimelineLayer(trackId));
                AddContextItem(ref id, "Add Part / Physics Cue Here", () => AddCharacterStateCueAtTime(trackId, _contextClickTime));
                AddContextItem(ref id, "Add Ragdoll Span Here", () => AddCharacterRagdollSpanAtTime(trackId, _contextClickTime));

                if (cct.Layers.Count > 1)
                {
                    AddContextItem(ref id, Loc.T("context_menu.rename", "Rename...  [F2]"), () => PromptRenameTimelineLayer(trackId, layer.LayerId));
                    var layerIdx = singleLayer.PriorityIndex;
                    _contextMenu.AddSeparator();
                    AddContextItem(ref id, Loc.T("context_menu.move_layer_up", "Move Layer Up (Higher Priority)"),
                        () => _history.Execute(new ReorderCharacterTimelineLayerCommand(_project, trackId, layerIdx, layerIdx - 1), allowMerge: false),
                        disabled: layerIdx <= 0);
                    AddContextItem(ref id, Loc.T("context_menu.move_layer_down", "Move Layer Down (Lower Priority)"),
                        () => _history.Execute(new ReorderCharacterTimelineLayerCommand(_project, trackId, layerIdx, layerIdx + 1), allowMerge: false),
                        disabled: layerIdx >= cct.Layers.Count - 1);
                    AddContextItem(ref id, Loc.T("context_menu.toggle_mute", "Toggle Mute"), () =>
                    {
                        if (_project.TryGetTimelineLayer(trackId, layer.LayerId) is CharacterTimelineLayer cur)
                            _history.Execute(new UpdateCharacterTimelineLayerCommand(_project, trackId, cur with { Muted = !cur.Muted }), allowMerge: false);
                    });
                    AddContextItem(ref id, Loc.T("context_menu.remove_layer", "Remove Timeline Layer  [Del]"),
                        () => _history.Execute(new RemoveCharacterTimelineLayerCommand(_project, trackId, layer.LayerId), allowMerge: false));
                }
                else
                {
                    AddContextItem(ref id, Loc.T("context_menu.rename", "Rename...  [F2]"), () => PromptRenameCharacterTrack(trackId));
                    AddContextItem(ref id, Loc.T("context_menu.toggle_visibility", "Toggle Visibility"), () =>
                    {
                        if (_project.TryGetCharacterTrack(trackId) is CharacterTrack cur)
                            _history.Execute(new UpdateCharacterTrackCommand(_project, cur with { Visible = !cur.Visible }), allowMerge: false);
                    });
                    AddContextItem(
                        ref id,
                        Loc.T("context_menu.remove_character", "Remove Character Track  [Del]"),
                        () => _history.Execute(new RemoveCharacterTrackCommand(_project, trackId), allowMerge: false),
                        disabled: _project.CharacterTracks.Count <= 1);
                }

                break;
            }

            case SequencerRowKind.CharacterGroupHeader when row.CompiledCharacter is CompiledCharacterTrack groupCct:
            {
                var trackId = groupCct.Track.TrackId;
                _contextTargetTrackId = trackId;
                _contextTargetLayerId = null;
                if (_menuAnimationIds.Count > 0)
                {
                    _contextMenu.AddSubmenuNodeItem(
                        $"Add Animation on New Layer ({roundedTime.ToString("0.00", CultureInfo.InvariantCulture)}s)",
                        _addAnimLayerSubmenu);
                    _contextMenu.AddSeparator();
                }
                AddContextItem(ref id, Loc.T("context_menu.rename", "Rename...  [F2]"), () => PromptRenameCharacterTrack(trackId));
                AddContextItem(ref id, Loc.T("context_menu.add_layer", "Add Timeline Layer"), () => AppendTimelineLayer(trackId));
                AddContextItem(ref id, "Add Part / Physics Cue Here", () => AddCharacterStateCueAtTime(trackId, _contextClickTime));
                AddContextItem(ref id, "Add Ragdoll Span Here", () => AddCharacterRagdollSpanAtTime(trackId, _contextClickTime));
                AddContextItem(ref id, Loc.T("context_menu.toggle_visibility", "Toggle Visibility"), () =>
                {
                    if (_project.TryGetCharacterTrack(trackId) is CharacterTrack cur)
                        _history.Execute(new UpdateCharacterTrackCommand(_project, cur with { Visible = !cur.Visible }), allowMerge: false);
                });
                AddContextItem(
                    ref id,
                    Loc.T("context_menu.remove_character", "Remove Character Track  [Del]"),
                    () => _history.Execute(new RemoveCharacterTrackCommand(_project, trackId), allowMerge: false),
                    disabled: _project.CharacterTracks.Count <= 1);
                break;
            }

            case SequencerRowKind.CharacterCues when row.CompiledCharacter is CompiledCharacterTrack cuesCct:
            {
                var trackId = cuesCct.Track.TrackId;
                var hitCue = cuesCct.Track.StateCues.LastOrDefault(c => MathF.Abs((_contextClickTime - c.StartTime) * _pixelsPerSecond) <= 44f);
                if (hitCue is not null)
                {
                    AddContextItem(ref id, Loc.T("context_menu.rename", "Rename...  [F2]"), () => PromptRenameCharacterStateCue(trackId, hitCue.CueId));
                    AddContextItem(ref id, "Delete Part / Physics Cue  [Del]", () =>
                    {
                        _history.Execute(new RemoveCharacterStateCueCommand(_project, trackId, hitCue.CueId), allowMerge: false);
                    });
                    _contextMenu.AddSeparator();
                }

                AddContextItem(ref id, "Add Part / Physics Cue Here", () => AddCharacterStateCueAtTime(trackId, _contextClickTime));
                break;
            }

            case SequencerRowKind.CharacterRagdoll when row.CompiledCharacter is CompiledCharacterTrack ragCct:
            {
                var trackId = ragCct.Track.TrackId;
                var totalDur = _compiledTimeline?.TotalDuration ?? 0f;
                var hitSpan = ragCct.Track.RagdollSpans.LastOrDefault(
                    s => _contextClickTime >= s.StartTime && _contextClickTime <= s.GetEffectiveEndTime(totalDur));
                if (hitSpan is not null)
                {
                    AddContextItem(ref id, Loc.T("context_menu.rename", "Rename...  [F2]"), () => PromptRenameCharacterRagdollSpan(trackId, hitSpan.SpanId));
                    AddContextItem(ref id, hitSpan.Enabled ? "Disable Ragdoll Span" : "Enable Ragdoll Span", () =>
                    {
                        if (_project.TryGetCharacterRagdollSpan(trackId, hitSpan.SpanId) is CharacterRagdollSpan cur)
                            _history.Execute(new UpdateCharacterRagdollSpanCommand(_project, trackId, cur with { Enabled = !cur.Enabled }), allowMerge: false);
                    });
                    AddContextItem(ref id, "Re-Bake Ragdoll Cache", () => RebakeRagdollRequested?.Invoke(trackId));
                    AddContextItem(ref id, "Delete Ragdoll Span  [Del]", () =>
                    {
                        _history.Execute(new RemoveCharacterRagdollSpanCommand(_project, trackId, hitSpan.SpanId), allowMerge: false);
                    });
                    _contextMenu.AddSeparator();
                }

                AddContextItem(ref id, "Add Ragdoll Span Here", () => AddCharacterRagdollSpanAtTime(trackId, _contextClickTime));
                break;
            }

            case SequencerRowKind.TransformCues:
            {
                var ownerId = row.TrackId;
                var kind = row.TransformTargetKind;
                var cues = _project.GetTransformCues(kind, ownerId);
                var hitCue = cues.LastOrDefault(c => MathF.Abs((_contextClickTime - c.StartTime) * _pixelsPerSecond) <= 44f);
                if (hitCue is not null)
                {
                    AddContextItem(ref id, Loc.T("context_menu.rename", "Rename...  [F2]"), () => PromptRenameTransformCue(kind, ownerId, hitCue.CueId));
                    AddContextItem(ref id, "Jump Playhead to Cue", () => ScrubRequested?.Invoke(hitCue.StartTime));
                    AddContextItem(ref id, "Delete Transform Cue  [Del]", () =>
                    {
                        _history.Execute(new RemoveTransformCueCommand(_project, kind, ownerId, hitCue.CueId), allowMerge: false);
                    });
                    _contextMenu.AddSeparator();
                }

                AddContextItem(ref id, "Add Transform Cue Here", () => AddTransformCueAtTime(kind, ownerId, _contextClickTime));
                break;
            }

            case SequencerRowKind.Camera:
            {
                var hitShot = _project.CameraTrack.Shots.LastOrDefault(s => _contextClickTime >= s.StartTime && _contextClickTime <= s.EndTime);
                if (hitShot is not null)
                {
                    AddContextItem(ref id, Loc.T("context_menu.rename", "Rename...  [F2]"), () => PromptRenameCameraShot(hitShot.ShotId));
                    AddContextItem(ref id, Loc.T("context_menu.duplicate_shot", "Duplicate Camera Shot"), () =>
                    {
                        var dupId = AllocateId("shot");
                        var dup = hitShot with { ShotId = dupId, StartTime = MathF.Round(hitShot.EndTime, 2) };
                        _history.Execute(new AddCameraShotCommand(_project, dup), allowMerge: false);
                    });
                    AddContextItem(ref id, Loc.T("context_menu.delete_shot", "Delete Camera Shot  [Del]"), () =>
                    {
                        _history.Execute(new RemoveCameraShotCommand(_project, hitShot.ShotId), allowMerge: false);
                    });
                }
                else
                {
                    _contextMenu.AddSubmenuNodeItem(Loc.T("context_menu.add_shot_here", "Add Director Shot Here"), _addShotSubmenu);
                    AddContextItem(ref id, Loc.T("context_menu.toggle_camera_track", "Toggle Camera Track"), () =>
                    {
                        var next = !_project.CameraTrack.Enabled;
                        _history.Execute(new SetCameraTrackEnabledCommand(_project, next), allowMerge: false);
                        CameraFollowChanged?.Invoke(next);
                    });
                }

                break;
            }

            case SequencerRowKind.Environment:
            {
                var hitCue = _project.EnvironmentTrack.Cues.LastOrDefault(
                    c => _contextClickTime >= c.StartTime && _contextClickTime <= c.StartTime + MathF.Max(0.25f, c.TransitionDurationSeconds));
                if (hitCue is not null)
                {
                    AddContextItem(ref id, Loc.T("context_menu.delete_cue", "Delete Lookbook Cue"),
                        () => _history.Execute(new RemoveEnvironmentCueCommand(_project, hitCue.CueId), allowMerge: false));
                }
                else
                {
                    AddContextItem(ref id, Loc.T("context_menu.add_cue_here", "Add Lookbook Cue Here"),
                        () => AddEnvironmentCueAtTime(_contextClickTime));
                }

                break;
            }

            case SequencerRowKind.Audio when row.AudioTrack is AudioTrack audTrack:
            {
                var hitClip = audTrack.Clips.LastOrDefault(c => _contextClickTime >= c.StartTime && _contextClickTime <= c.EndTime);
                if (hitClip is not null)
                {
                    AddContextItem(ref id, Loc.T("context_menu.rename", "Rename...  [F2]"), () => PromptRenameAudioClip(audTrack.TrackId, hitClip.ClipId));
                    AddContextItem(ref id, Loc.T("context_menu.duplicate_audio", "Duplicate Audio Clip"), () =>
                    {
                        var dupId = AllocateId("aclip");
                        var dup = hitClip with { ClipId = dupId, StartTime = MathF.Round(hitClip.EndTime, 2) };
                        _history.Execute(new AddAudioClipCommand(_project, audTrack.TrackId, dup), allowMerge: false);
                    });
                    AddContextItem(ref id, Loc.T("context_menu.delete_audio", "Delete Audio Clip  [Del]"),
                        () => _history.Execute(new RemoveAudioClipCommand(_project, audTrack.TrackId, hitClip.ClipId), allowMerge: false));
                }
                else
                {
                    AddContextItem(ref id, Loc.T("context_menu.rename", "Rename...  [F2]"), () => PromptRenameAudioTrack(audTrack.TrackId));
                    AddContextItem(ref id, Loc.T("context_menu.add_audio_here", "Add Audio Clip Here"),
                        () => AddAudioClipAtTime(_contextClickTime, audTrack.TrackId));
                    AddContextItem(ref id, Loc.T("context_menu.remove_audio_track", "Remove Audio Track  [Del]"),
                        () => _history.Execute(new RemoveAudioTrackCommand(_project, audTrack.TrackId), allowMerge: false));
                }

                break;
            }

            case SequencerRowKind.SyncGroup:
            {
                var hitSync = _project.SyncGroups.LastOrDefault(s => _contextClickTime >= s.StartTime && _contextClickTime <= s.EndTime);
                if (hitSync is not null)
                {
                    AddContextItem(ref id, Loc.T("context_menu.rename", "Rename...  [F2]"), () => PromptRenameSyncGroup(hitSync.SyncId));
                    AddContextItem(ref id, Loc.T("context_menu.duplicate_sync", "Duplicate Sync Lock"), () =>
                    {
                        var dupId = AllocateId("sync");
                        var dup = hitSync with { SyncId = dupId, StartTime = MathF.Round(hitSync.EndTime, 2) };
                        _history.Execute(new AddSyncGroupCommand(_project, dup), allowMerge: false);
                    });
                    AddContextItem(ref id, Loc.T("context_menu.delete_sync", "Delete Sync Lock  [Del]"),
                        () => _history.Execute(new RemoveSyncGroupCommand(_project, hitSync.SyncId), allowMerge: false));
                }
                else
                {
                    AddContextItem(
                        ref id,
                        Loc.T("context_menu.add_sync_here", "Add Sync Lock Here"),
                        () => AddSyncGroupAtTime(_contextClickTime),
                        disabled: _project.CharacterTracks.Count < 2);
                }

                break;
            }

            case SequencerRowKind.SceneProp when row.SceneProp is SceneProp prop:
            {
                AddContextItem(ref id, Loc.T("context_menu.rename", "Rename...  [F2]"), () => PromptRenameProp(prop.PropId));
                AddContextItem(ref id, Loc.T("context_menu.toggle_visibility", "Toggle Visibility"), () =>
                {
                    if (_project.TryGetProp(prop.PropId) is SceneProp cur)
                        _history.Execute(new UpdateScenePropCommand(_project, cur with { Visible = !cur.Visible }), allowMerge: false);
                });
                AddContextItem(ref id, Loc.T("context_menu.remove_prop", "Remove Prop  [Del]"),
                    () => _history.Execute(new RemoveScenePropCommand(_project, prop.PropId), allowMerge: false));
                break;
            }

            case SequencerRowKind.SceneScenery when row.SceneScenery is SceneScenery scenery:
            {
                AddContextItem(ref id, Loc.T("context_menu.rename", "Rename...  [F2]"), () => PromptRenameScenery(scenery.SceneryId));
                AddContextItem(ref id, Loc.T("context_menu.toggle_visibility", "Toggle Visibility"), () =>
                {
                    if (_project.TryGetScenery(scenery.SceneryId) is SceneScenery cur)
                        _history.Execute(new UpdateSceneSceneryCommand(_project, cur with { Visible = !cur.Visible }), allowMerge: false);
                });
                AddContextItem(ref id, "Remove Scenery  [Del]",
                    () => _history.Execute(new RemoveSceneSceneryCommand(_project, scenery.SceneryId), allowMerge: false));
                break;
            }
        }

        _contextMenu.AddSeparator();
        AddContextItem(
            ref id,
            Loc.FormatFallback("context_menu.jump_playhead", "Jump Playhead Here ({0}s)", roundedTime.ToString("0.00", CultureInfo.InvariantCulture)),
            () => ScrubRequested?.Invoke(_contextClickTime));

        PopupContextMenuAtCursor();
    }

    private string AllocateId(string prefix)
    {
        return $"{prefix}_{_nextGeneratedId++}";
    }

    private static PanelContainer CreateHeaderCell(float height, Color bgColor)
    {
        var style = new StyleBoxFlat
        {
            BgColor = bgColor,
            BorderWidthBottom = 1,
            BorderWidthRight = 1,
            BorderColor = new Color(0.24f, 0.27f, 0.32f),
            ContentMarginLeft = 6,
            ContentMarginRight = 4,
            ContentMarginTop = 2,
            ContentMarginBottom = 2
        };

        var panel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(HeaderColumnWidth, height),
            SizeFlagsVertical = SizeFlags.ShrinkBegin
        };
        panel.AddThemeStyleboxOverride("panel", style);
        return panel;
    }

    private void AddTransformCuesSubRow(
        List<SequencerRowDescriptor> rows,
        WorkspaceThemePalette palette,
        SceneTransformCueTargetKind targetKind,
        string ownerId,
        int cueCount)
    {
        var isSelected = _selection.Kind == SequencerSelectionKind.TransformCue &&
                         _selection.TargetKind == targetKind &&
                         string.Equals(_selection.TrackId, ownerId, StringComparison.Ordinal);
        var cell = CreateHeaderCell(TrackRowHeight, isSelected ? palette.ButtonPressed : new Color(0.14f, 0.20f, 0.26f));
        var box = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        cell.AddChild(box);

        box.AddChild(new Label
        {
            Text = $"  ↳ Transform ({cueCount})",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipText = true,
            Modulate = new Color(0.56f, 0.88f, 0.98f)
        });

        var addBtn = new Button
        {
            Text = "+",
            TooltipText = "Add or merge instantaneous Move/Rotate/Scale cue at playhead",
            CustomMinimumSize = new Vector2(22, 0)
        };
        addBtn.Pressed += () => AddTransformCueAtTime(targetKind, ownerId, _playbackTime);
        box.AddChild(addBtn);

        _headersColumn.AddChild(cell);
        rows.Add(new SequencerRowDescriptor(
            SequencerRowKind.TransformCues,
            ownerId,
            TransformTargetKind: targetKind));
    }

    private void AddTransformCueAtTime(SceneTransformCueTargetKind targetKind, string ownerId, float timeSeconds)
    {
        if (_project is null || _isPlaybackLocked)
            return;

        var evalSample = _inspector.EvaluationSampleProvider?.Invoke();
        var liveTransform = targetKind switch
        {
            SceneTransformCueTargetKind.Character => evalSample is not null && evalSample.CharactersByTrackId.TryGetValue(ownerId, out var c)
                ? c.WorldTransform
                : (_project.TryGetCharacterTrack(ownerId)?.InitialTransform ?? SceneTransform.Identity),
            SceneTransformCueTargetKind.Prop => evalSample is not null && evalSample.PropTransformsById.TryGetValue(ownerId, out var p)
                ? p
                : (_project.TryGetProp(ownerId)?.Transform ?? SceneTransform.Identity),
            SceneTransformCueTargetKind.Scenery => evalSample is not null && evalSample.SceneryTransformsById.TryGetValue(ownerId, out var s)
                ? s
                : (_project.TryGetScenery(ownerId)?.Transform ?? SceneTransform.Identity),
            _ => SceneTransform.Identity
        };

        var cmd = new UpsertTransformCueCommand(
            _project,
            targetKind,
            ownerId,
            MathF.Round(MathF.Max(0f, timeSeconds), 2),
            position: liveTransform.Position,
            yawDegrees: liveTransform.YawDegrees,
            scale: liveTransform.Scale);
        _history.Execute(cmd, allowMerge: false);
        if (cmd.ResultingCue is SceneTransformCue created)
        {
            ApplySelection(new SequencerSelection(
                SequencerSelectionKind.TransformCue,
                TrackId: ownerId,
                ItemId: created.CueId,
                TargetKind: targetKind));
        }
    }

    private bool PromptRenameTransformCue(SceneTransformCueTargetKind targetKind, string ownerId, string cueId)
    {
        if (_project?.TryGetTransformCue(targetKind, ownerId, cueId) is not SceneTransformCue cue)
            return false;

        OpenRenameDialog(
            "Rename Transform Cue",
            cue.Label ?? cue.TypeBadge,
            newName =>
            {
                if (_project?.TryGetTransformCue(targetKind, ownerId, cueId) is SceneTransformCue cur)
                {
                    var trimmed = newName.Trim();
                    _history.Execute(new UpdateTransformCueCommand(
                        _project,
                        targetKind,
                        ownerId,
                        cur with { Label = string.IsNullOrWhiteSpace(trimmed) ? null : trimmed }), allowMerge: false);
                }
            });
        return true;
    }

    private enum SequencerRowKind
    {
        Character,
        CharacterGroupHeader,
        CharacterLayer,
        CharacterCues,
        CharacterRagdoll,
        TransformCues,
        SyncGroup,
        SceneProp,
        SceneScenery,
        Camera,
        Environment,
        Audio
    }

    private sealed record SequencerRowDescriptor(
        SequencerRowKind Kind,
        string TrackId,
        CompiledCharacterTrack? CompiledCharacter = null,
        CompiledCharacterTimelineLayer? CompiledLayer = null,
        AudioTrack? AudioTrack = null,
        SceneProp? SceneProp = null,
        SceneScenery? SceneScenery = null,
        SceneTransformCueTargetKind TransformTargetKind = SceneTransformCueTargetKind.Character);

    /// <summary>
    /// Custom-drawn time-proportional multi-track lane canvas with interactive ruler scrubbing,
    /// segment selection, and direct drag/resize manipulation backed by <see cref="CommandHistory"/>.
    /// </summary>
    private sealed partial class SequencerCanvas : Control
    {
        private readonly CoreAnimationLibrary _library;
        private readonly CommandHistory _history;

        private SceneProject? _project;
        private CompiledTimeline? _compiled;
        private IReadOnlyList<SequencerRowDescriptor> _rows = [];
        private string? _activeCharTrackId;
        private string? _activeLayerId;
        private SequencerSelection _selection;
        private float _pixelsPerSecond = 115f;
        private float _playheadTime;

        private DragOperation _dragOp;
        private IReadOnlyList<(string LayerId, float InitialOffset)>? _dragGroupInitialOffsets;
        private bool _dragHasMoved;
        private float _pendingClickScrubTime = -1f;
        private bool _hasAnimDropPreview;
        private int _dropPreviewRowIdx = -1;
        private float _dropPreviewTime;
        private string _dropPreviewLabel = string.Empty;

        public SequencerCanvas(CoreAnimationLibrary library, CommandHistory history)
        {
            _library = library;
            _history = history;
            MouseFilter = MouseFilterEnum.Stop;
            FocusMode = FocusModeEnum.Click;
            ClipContents = true;
        }

        public event Action<float>? ScrubRequested;
        public event Action<SequencerSelection>? SelectionRequested;
        public event Action<string, string, string>? GraphNodeFocusRequested;
        public event Action<SequencerRowDescriptor?, float>? ContextMenuRequested;
        public event Action<string, SequencerRowDescriptor?, float>? AnimationDropped;
        public event Action<int, bool>? ScrollWheelRequested;
        public event Action<bool, float, float>? ZoomWheelRequested;

        public bool InvertScrollAxes { get; set; }

        public void BindData(
            SceneProject project,
            CompiledTimeline compiled,
            IReadOnlyList<SequencerRowDescriptor> rows,
            string? activeCharTrackId,
            string? activeLayerId,
            SequencerSelection selection,
            float pixelsPerSecond,
            float playheadTime)
        {
            _project = project;
            _compiled = compiled;
            _rows = rows;
            _activeCharTrackId = activeCharTrackId;
            _activeLayerId = activeLayerId;
            _selection = selection;
            _pixelsPerSecond = pixelsPerSecond;
            _playheadTime = playheadTime;
            UpdateCanvasMinimumSize();
            QueueRedraw();
        }

        public void SetZoom(float pixelsPerSecond)
        {
            _pixelsPerSecond = pixelsPerSecond;
            UpdateCanvasMinimumSize();
            QueueRedraw();
        }

        public void SetPlayheadTime(float timeSeconds)
        {
            _playheadTime = timeSeconds;
            QueueRedraw();
        }

        public void SetSelection(SequencerSelection selection)
        {
            _selection = selection;
            QueueRedraw();
        }

        private void UpdateCanvasMinimumSize()
        {
            var duration = MathF.Max(6.0f, (_compiled?.TotalDuration ?? 6.0f) + 1.5f);
            var width = MathF.Max(680f, (duration * _pixelsPerSecond) + 40f);
            var height = RulerHeight + (_rows.Count * TrackRowHeight);
            CustomMinimumSize = new Vector2(width, height);
        }

        public bool IsPlaybackLocked { get; set; }

        public override bool _CanDropData(Vector2 atPosition, Variant data)
        {
            if (IsPlaybackLocked)
            {
                ClearDropPreview();
                return false;
            }

            var animId = AnimationGraphController.TryParseAnimationDragPayload(data);
            if (string.IsNullOrWhiteSpace(animId) || !_library.TryGetAnimation(animId, out var anim) || anim is null)
            {
                ClearDropPreview();
                return false;
            }

            var dropTime = MathF.Max(0f, MathF.Round((atPosition.X / _pixelsPerSecond) * 20f) / 20f);
            var rowIdx = ResolveDropRowIndex(atPosition.Y);
            var row = rowIdx >= 0 && rowIdx < _rows.Count ? _rows[rowIdx] : null;
            var label = BuildDropPreviewLabel(anim, row, dropTime);

            if (!_hasAnimDropPreview ||
                _dropPreviewRowIdx != rowIdx ||
                MathF.Abs(_dropPreviewTime - dropTime) > 0.01f ||
                !string.Equals(_dropPreviewLabel, label, StringComparison.Ordinal))
            {
                _hasAnimDropPreview = true;
                _dropPreviewRowIdx = rowIdx;
                _dropPreviewTime = dropTime;
                _dropPreviewLabel = label;
                QueueRedraw();
            }

            return true;
        }

        public override void _DropData(Vector2 atPosition, Variant data)
        {
            if (IsPlaybackLocked)
            {
                ClearDropPreview();
                return;
            }

            var animId = AnimationGraphController.TryParseAnimationDragPayload(data);
            var dropTime = MathF.Max(0f, MathF.Round((atPosition.X / _pixelsPerSecond) * 20f) / 20f);
            var rowIdx = ResolveDropRowIndex(atPosition.Y);
            var row = rowIdx >= 0 && rowIdx < _rows.Count ? _rows[rowIdx] : null;
            ClearDropPreview();

            if (!string.IsNullOrWhiteSpace(animId))
                AnimationDropped?.Invoke(animId, row, dropTime);
        }

        public override void _Notification(int what)
        {
            base._Notification(what);
            if (what == NotificationDragEnd || what == NotificationMouseExit)
                ClearDropPreview();
        }

        private void ClearDropPreview()
        {
            if (!_hasAnimDropPreview)
                return;

            _hasAnimDropPreview = false;
            _dropPreviewRowIdx = -1;
            _dropPreviewLabel = string.Empty;
            QueueRedraw();
        }

        private int ResolveDropRowIndex(float y)
        {
            if (y > RulerHeight)
            {
                var idx = (int)MathF.Floor((y - RulerHeight) / TrackRowHeight);
                if (idx >= 0 && idx < _rows.Count)
                {
                    var kind = _rows[idx].Kind;
                    if (kind is SequencerRowKind.Character or SequencerRowKind.CharacterLayer
                        or SequencerRowKind.CharacterGroupHeader or SequencerRowKind.CharacterCues or SequencerRowKind.CharacterRagdoll)
                    {
                        return idx;
                    }
                }
            }

            // Fallback to active character/layer row or first character row.
            for (var i = 0; i < _rows.Count; i++)
            {
                var r = _rows[i];
                if (r.Kind == SequencerRowKind.CharacterLayer &&
                    string.Equals(r.TrackId, _activeCharTrackId, StringComparison.Ordinal) &&
                    string.Equals(r.CompiledLayer?.Layer.LayerId, _activeLayerId, StringComparison.Ordinal))
                {
                    return i;
                }
                if (r.Kind == SequencerRowKind.Character &&
                    string.Equals(r.TrackId, _activeCharTrackId, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            for (var i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].Kind is SequencerRowKind.Character or SequencerRowKind.CharacterLayer)
                    return i;
            }

            return -1;
        }

        private static string BuildDropPreviewLabel(ModularAnimation anim, SequencerRowDescriptor? row, float dropTime)
        {
            var timeStr = dropTime.ToString("0.00", CultureInfo.InvariantCulture);
            if (row is null)
                return $"+ {anim.EffectiveDisplayName}";

            if (row.Kind == SequencerRowKind.CharacterGroupHeader && row.CompiledCharacter is CompiledCharacterTrack gCct)
                return $"+ {anim.EffectiveDisplayName} -> New Layer on {gCct.Track.DisplayName} ({timeStr}s)";

            if (row.Kind is SequencerRowKind.Character or SequencerRowKind.CharacterLayer &&
                row.CompiledCharacter is CompiledCharacterTrack cct &&
                row.CompiledLayer is CompiledCharacterTimelineLayer layer)
            {
                if (layer.CompiledGraphTrack.Segments.Count == 0)
                    return $"+ {anim.EffectiveDisplayName} on {cct.Track.DisplayName} ({timeStr}s)";

                if (anim.AffectedBodyParts != BodyPartMask.FullBody &&
                    dropTime >= layer.StartTime - 0.05f &&
                    dropTime <= layer.EndTime + 0.05f)
                {
                    return $"+ {anim.EffectiveDisplayName} -> New Layer ({timeStr}s)";
                }

                return $"+ Append {anim.EffectiveDisplayName} -> {cct.Track.DisplayName}";
            }

            return $"+ {anim.EffectiveDisplayName}";
        }

        public override void _GuiInput(InputEvent @event)
        {
            if (_project is null || _compiled is null)
                return;

            switch (@event)
            {
                case InputEventMouseButton { ButtonIndex: MouseButton.Left } mb:
                    if (mb.Pressed)
                    {
                        GrabFocus();
                        BeginLeftClick(mb.Position);
                    }
                    else
                    {
                        if (_dragOp.Mode != DragMode.None && !_dragHasMoved && _pendingClickScrubTime >= 0f)
                            ScrubRequested?.Invoke(_pendingClickScrubTime);

                        _dragOp = default;
                        _dragGroupInitialOffsets = null;
                        _dragHasMoved = false;
                        _pendingClickScrubTime = -1f;
                    }
                    AcceptEvent();
                    break;

                case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } rmb:
                    GrabFocus();
                    HandleRightClick(rmb.Position);
                    AcceptEvent();
                    break;

                case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown, Pressed: true } wheel:
                {
                    var factor = wheel.Factor > 0f ? wheel.Factor : 1f;
                    if (wheel.IsCommandOrControlPressed())
                    {
                        ZoomWheelRequested?.Invoke(wheel.ButtonIndex == MouseButton.WheelUp, factor, wheel.Position.X);
                        AcceptEvent();
                        break;
                    }

                    var sign = wheel.ButtonIndex == MouseButton.WheelDown ? 1 : -1;
                    var scrollHorizontal = InvertScrollAxes ? !wheel.ShiftPressed : wheel.ShiftPressed;
                    if (scrollHorizontal)
                    {
                        var step = (int)MathF.Round(72f * factor);
                        ScrollWheelRequested?.Invoke(sign * Math.Max(1, step), false);
                    }
                    else
                    {
                        var step = (int)MathF.Round(TrackRowHeight * 1.25f * factor);
                        ScrollWheelRequested?.Invoke(sign * Math.Max(1, step), true);
                    }

                    // Always accept wheel events even at scroll boundaries so vertical/horizontal scrolling never spills across axes.
                    AcceptEvent();
                    break;
                }

                case InputEventMouseButton { ButtonIndex: MouseButton.WheelLeft or MouseButton.WheelRight, Pressed: true } hWheel:
                {
                    var sign = hWheel.ButtonIndex == MouseButton.WheelRight ? 1 : -1;
                    var factor = hWheel.Factor > 0f ? hWheel.Factor : 1f;
                    var step = (int)MathF.Round(72f * factor);
                    ScrollWheelRequested?.Invoke(sign * Math.Max(1, step), false);
                    AcceptEvent();
                    break;
                }

                case InputEventMouseMotion mm when _dragOp.Mode != DragMode.None:
                    ContinueDrag(mm.Position);
                    AcceptEvent();
                    break;

                case InputEventMouseMotion hoverMm:
                    UpdateHoverCursor(hoverMm.Position);
                    break;
            }
        }

        private void HandleRightClick(Vector2 pos)
        {
            var clickedTime = MathF.Max(0f, pos.X / _pixelsPerSecond);
            if (pos.Y <= RulerHeight)
            {
                ContextMenuRequested?.Invoke(null, clickedTime);
                return;
            }

            var rowIdx = (int)MathF.Floor((pos.Y - RulerHeight) / TrackRowHeight);
            var row = rowIdx >= 0 && rowIdx < _rows.Count ? _rows[rowIdx] : null;
            ContextMenuRequested?.Invoke(row, clickedTime);
        }

        private void BeginLeftClick(Vector2 pos)
        {
            if (_project is null || _compiled is null)
                return;

            var clickedTime = MathF.Max(0f, pos.X / _pixelsPerSecond);

            // Clicking inside Time Ruler scrubs immediately.
            if (pos.Y <= RulerHeight)
            {
                _dragHasMoved = true;
                _pendingClickScrubTime = -1f;
                _dragOp = new DragOperation(DragMode.ScrubRuler, string.Empty, string.Empty, pos.X, clickedTime, 0f);
                ScrubRequested?.Invoke(clickedTime);
                return;
            }

            var rowIdx = (int)MathF.Floor((pos.Y - RulerHeight) / TrackRowHeight);
            if (rowIdx < 0 || rowIdx >= _rows.Count)
            {
                _dragHasMoved = true;
                _pendingClickScrubTime = -1f;
                _dragOp = new DragOperation(DragMode.ScrubRuler, string.Empty, string.Empty, pos.X, clickedTime, 0f);
                ScrubRequested?.Invoke(clickedTime);
                return;
            }

            var row = _rows[rowIdx];
            switch (row.Kind)
            {
                case SequencerRowKind.Character when row.CompiledCharacter is CompiledCharacterTrack cct && row.CompiledLayer is CompiledCharacterTimelineLayer singleLayer:
                    HandleLayerLaneClick(cct, singleLayer, isMultiLayer: false, pos.X, clickedTime);
                    break;

                case SequencerRowKind.CharacterGroupHeader when row.CompiledCharacter is CompiledCharacterTrack groupCct:
                    HandleCharacterGroupLaneClick(groupCct, pos.X, clickedTime);
                    break;

                case SequencerRowKind.CharacterLayer when row.CompiledCharacter is CompiledCharacterTrack layerCct && row.CompiledLayer is CompiledCharacterTimelineLayer compiledLayer:
                    HandleLayerLaneClick(layerCct, compiledLayer, isMultiLayer: true, pos.X, clickedTime);
                    break;

                case SequencerRowKind.CharacterCues when row.CompiledCharacter is CompiledCharacterTrack cuesCct:
                    HandleCharacterCuesLaneClick(cuesCct, pos.X, clickedTime);
                    break;

                case SequencerRowKind.CharacterRagdoll when row.CompiledCharacter is CompiledCharacterTrack ragCct:
                    HandleCharacterRagdollLaneClick(ragCct, pos.X, clickedTime);
                    break;

                case SequencerRowKind.TransformCues:
                    HandleTransformCuesLaneClick(row.TransformTargetKind, row.TrackId, pos.X, clickedTime);
                    break;

                case SequencerRowKind.SyncGroup:
                    HandleSyncLaneClick(pos.X, clickedTime);
                    break;

                case SequencerRowKind.SceneProp when row.SceneProp is SceneProp prop:
                    SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: prop.PropId));
                    ScrubRequested?.Invoke(clickedTime);
                    break;

                case SequencerRowKind.SceneScenery when row.SceneScenery is SceneScenery scenery:
                    SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.SceneScenery, ItemId: scenery.SceneryId));
                    ScrubRequested?.Invoke(clickedTime);
                    break;

                case SequencerRowKind.Camera:
                    HandleCameraLaneClick(pos.X, clickedTime);
                    break;

                case SequencerRowKind.Environment:
                    HandleEnvironmentLaneClick(pos.X, clickedTime);
                    break;

                case SequencerRowKind.Audio when row.AudioTrack is AudioTrack audTrack:
                    HandleAudioLaneClick(audTrack, pos.X, clickedTime);
                    break;
            }
        }

        private void HandleCharacterGroupLaneClick(
            CompiledCharacterTrack cct,
            float mouseX,
            float clickedTime)
        {
            var startPx = cct.StartTime * _pixelsPerSecond;
            var endPx = MathF.Max(startPx + 8f, cct.EndTime * _pixelsPerSecond);
            var selection = new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: cct.Track.TrackId);
            SelectionRequested?.Invoke(selection);

            if (mouseX >= startPx - 10f && mouseX <= endPx)
            {
                var layers = cct.Track.EffectiveTimelines;
                var initialOffsets = new (string LayerId, float InitialOffset)[layers.Count];
                var minOffset = float.MaxValue;
                for (var i = 0; i < layers.Count; i++)
                {
                    initialOffsets[i] = (layers[i].LayerId, layers[i].StartOffsetSeconds);
                    if (layers[i].StartOffsetSeconds < minOffset)
                        minOffset = layers[i].StartOffsetSeconds;
                }

                if (minOffset == float.MaxValue)
                    minOffset = 0f;

                _dragGroupInitialOffsets = initialOffsets;
                _dragHasMoved = MathF.Abs(mouseX - startPx) <= 10f;
                _pendingClickScrubTime = _dragHasMoved ? -1f : clickedTime;
                _dragOp = new DragOperation(
                    DragMode.MoveCharacterGroupOffset,
                    cct.Track.TrackId,
                    string.Empty,
                    mouseX,
                    minOffset,
                    0f);
                return;
            }

            ScrubRequested?.Invoke(clickedTime);
        }

        private void HandleLayerLaneClick(
            CompiledCharacterTrack cct,
            CompiledCharacterTimelineLayer compiledLayer,
            bool isMultiLayer,
            float mouseX,
            float clickedTime)
        {
            var layer = compiledLayer.Layer;
            var offsetPx = layer.StartOffsetSeconds * _pixelsPerSecond;
            var endPx = MathF.Max(offsetPx + 12f, compiledLayer.EndTime * _pixelsPerSecond);
            var selection = isMultiLayer
                ? new SequencerSelection(SequencerSelectionKind.CharacterLayer, TrackId: cct.Track.TrackId, ItemId: layer.LayerId)
                : new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: cct.Track.TrackId);

            // Grabbing the left start-offset handle drags StartOffsetSeconds immediately.
            if (MathF.Abs(mouseX - offsetPx) <= 10f)
            {
                SelectionRequested?.Invoke(selection);
                _dragHasMoved = true;
                _pendingClickScrubTime = -1f;
                _dragOp = new DragOperation(
                    isMultiLayer ? DragMode.MoveLayerOffset : DragMode.MoveCharacterOffset,
                    cct.Track.TrackId,
                    layer.LayerId,
                    mouseX,
                    layer.StartOffsetSeconds,
                    0f);
                return;
            }

            // Clicking inside a compiled segment selects the layer/character + focuses its SceneFlowNode,
            // and allows dragging horizontally to move StartOffsetSeconds (plain click scrubs on mouse-up).
            if (mouseX >= offsetPx && mouseX <= endPx)
            {
                var localTime = clickedTime - layer.StartOffsetSeconds;
                var hitSeg = compiledLayer.CompiledGraphTrack.Segments.LastOrDefault(
                    s => localTime >= s.StartTime && localTime <= s.EndTime);

                SelectionRequested?.Invoke(selection);
                if (hitSeg is not null && !hitSeg.IsBridgeSegment)
                    GraphNodeFocusRequested?.Invoke(cct.Track.TrackId, layer.LayerId, hitSeg.SourceNodeId);

                _dragHasMoved = false;
                _pendingClickScrubTime = clickedTime;
                _dragOp = new DragOperation(
                    isMultiLayer ? DragMode.MoveLayerOffset : DragMode.MoveCharacterOffset,
                    cct.Track.TrackId,
                    layer.LayerId,
                    mouseX,
                    layer.StartOffsetSeconds,
                    0f);
                return;
            }

            SelectionRequested?.Invoke(selection);
            ScrubRequested?.Invoke(clickedTime);
        }

        private void HandleCharacterCuesLaneClick(CompiledCharacterTrack cct, float mouseX, float clickedTime)
        {
            foreach (var cue in cct.Track.StateCues.Reverse())
            {
                var cx = cue.StartTime * _pixelsPerSecond;
                var pillWidth = EstimateCharacterCuePillWidth(cue);
                if (mouseX >= cx - 8f && mouseX <= cx + pillWidth + 6f)
                {
                    SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.CharacterStateCue, TrackId: cct.Track.TrackId, ItemId: cue.CueId));
                    _dragHasMoved = false;
                    _pendingClickScrubTime = cue.StartTime;
                    _dragOp = new DragOperation(DragMode.MoveCharacterStateCue, cct.Track.TrackId, cue.CueId, mouseX, cue.StartTime, 0f);
                    return;
                }
            }

            SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: cct.Track.TrackId));
            ScrubRequested?.Invoke(clickedTime);
        }

        private static float EstimateCharacterCuePillWidth(CharacterStateCue cue)
        {
            var labelLen = Math.Max(4, cue.EffectiveLabel.Length);
            return Math.Clamp(22f + (labelLen * 6.8f), 48f, 150f);
        }

        private void HandleTransformCuesLaneClick(SceneTransformCueTargetKind targetKind, string ownerId, float mouseX, float clickedTime)
        {
            if (_project is null)
                return;

            var cues = _project.GetTransformCues(targetKind, ownerId);
            foreach (var cue in cues.Reverse())
            {
                var cx = cue.StartTime * _pixelsPerSecond;
                var pillWidth = EstimateTransformCuePillWidth(cue);
                if (mouseX >= cx - 8f && mouseX <= cx + pillWidth + 6f)
                {
                    SelectionRequested?.Invoke(new SequencerSelection(
                        SequencerSelectionKind.TransformCue,
                        TrackId: ownerId,
                        ItemId: cue.CueId,
                        TargetKind: targetKind));
                    _dragHasMoved = false;
                    _pendingClickScrubTime = cue.StartTime;
                    _dragOp = new DragOperation(DragMode.MoveTransformCue, ownerId, cue.CueId, mouseX, cue.StartTime, 0f, targetKind);
                    return;
                }
            }

            SelectionRequested?.Invoke(targetKind switch
            {
                SceneTransformCueTargetKind.Character => new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: ownerId),
                SceneTransformCueTargetKind.Prop => new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: ownerId),
                SceneTransformCueTargetKind.Scenery => new SequencerSelection(SequencerSelectionKind.SceneScenery, ItemId: ownerId),
                _ => default
            });
            ScrubRequested?.Invoke(clickedTime);
        }

        private static float EstimateTransformCuePillWidth(SceneTransformCue cue)
        {
            var labelLen = Math.Max(3, cue.EffectiveLabel.Length);
            return Math.Clamp(22f + (labelLen * 6.8f), 44f, 145f);
        }

        private void HandleCharacterRagdollLaneClick(CompiledCharacterTrack cct, float mouseX, float clickedTime)
        {
            var totalDur = _compiled?.TotalDuration ?? 0f;
            var hitSpan = cct.Track.RagdollSpans.LastOrDefault(
                s => clickedTime >= s.StartTime && clickedTime <= s.GetEffectiveEndTime(totalDur));
            if (hitSpan is not null)
            {
                SelectionRequested?.Invoke(new SequencerSelection(
                    SequencerSelectionKind.CharacterRagdollSpan,
                    TrackId: cct.Track.TrackId,
                    ItemId: hitSpan.SpanId));

                var rightEdgePx = hitSpan.GetEffectiveEndTime(totalDur) * _pixelsPerSecond;
                if (!hitSpan.HoldUntilEnd && MathF.Abs(mouseX - rightEdgePx) <= 9f)
                {
                    _dragHasMoved = true;
                    _pendingClickScrubTime = -1f;
                    _dragOp = new DragOperation(
                        DragMode.ResizeCharacterRagdollSpan,
                        cct.Track.TrackId,
                        hitSpan.SpanId,
                        mouseX,
                        hitSpan.StartTime,
                        hitSpan.DurationSeconds);
                }
                else
                {
                    _dragHasMoved = false;
                    _pendingClickScrubTime = clickedTime;
                    _dragOp = new DragOperation(
                        DragMode.MoveCharacterRagdollSpan,
                        cct.Track.TrackId,
                        hitSpan.SpanId,
                        mouseX,
                        hitSpan.StartTime,
                        hitSpan.DurationSeconds);
                }

                return;
            }

            SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: cct.Track.TrackId));
            ScrubRequested?.Invoke(clickedTime);
        }

        private void HandleSyncLaneClick(float mouseX, float clickedTime)
        {
            if (_project is null)
                return;

            var hitSync = _project.SyncGroups.LastOrDefault(s => clickedTime >= s.StartTime && clickedTime <= s.EndTime);
            if (hitSync is not null)
            {
                SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.SyncGroup, ItemId: hitSync.SyncId));
                var rightEdgePx = hitSync.EndTime * _pixelsPerSecond;
                if (MathF.Abs(mouseX - rightEdgePx) <= 9f)
                {
                    _dragHasMoved = true;
                    _dragOp = new DragOperation(DragMode.ResizeSyncGroup, string.Empty, hitSync.SyncId, mouseX, hitSync.StartTime, hitSync.DurationSeconds);
                }
                else
                {
                    _dragHasMoved = false;
                    _dragOp = new DragOperation(DragMode.MoveSyncGroup, string.Empty, hitSync.SyncId, mouseX, hitSync.StartTime, hitSync.DurationSeconds);
                }
                return;
            }

            ScrubRequested?.Invoke(clickedTime);
        }

        private void HandleCameraLaneClick(float mouseX, float clickedTime)
        {
            if (_project is null)
                return;

            var hitShot = _project.CameraTrack.Shots.LastOrDefault(
                s => clickedTime >= s.StartTime && clickedTime <= s.EndTime);

            if (hitShot is not null)
            {
                SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.CameraShot, ItemId: hitShot.ShotId));
                var rightEdgePx = hitShot.EndTime * _pixelsPerSecond;
                if (MathF.Abs(mouseX - rightEdgePx) <= 9f)
                {
                    _dragHasMoved = true;
                    _dragOp = new DragOperation(DragMode.ResizeCameraShot, string.Empty, hitShot.ShotId, mouseX, hitShot.StartTime, hitShot.DurationSeconds);
                }
                else
                {
                    _dragHasMoved = false;
                    _dragOp = new DragOperation(DragMode.MoveCameraShot, string.Empty, hitShot.ShotId, mouseX, hitShot.StartTime, hitShot.DurationSeconds);
                }

                return;
            }

            ScrubRequested?.Invoke(clickedTime);
        }

        private void HandleEnvironmentLaneClick(float mouseX, float clickedTime)
        {
            if (_project is null)
                return;

            foreach (var cue in _project.EnvironmentTrack.Cues.Reverse())
            {
                var cueStartPx = cue.StartTime * _pixelsPerSecond;
                var cueEndPx = (cue.StartTime + MathF.Max(0.25f, cue.TransitionDurationSeconds)) * _pixelsPerSecond;
                if (mouseX >= cueStartPx - 8f && mouseX <= cueEndPx + 6f)
                {
                    SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.EnvironmentCue, ItemId: cue.CueId));
                    _dragOp = new DragOperation(DragMode.MoveEnvironmentCue, string.Empty, cue.CueId, mouseX, cue.StartTime, cue.TransitionDurationSeconds);
                    return;
                }
            }

            SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.EnvironmentDefault));
            ScrubRequested?.Invoke(clickedTime);
        }

        private void HandleAudioLaneClick(AudioTrack track, float mouseX, float clickedTime)
        {
            var hitClip = track.Clips.LastOrDefault(c => clickedTime >= c.StartTime && clickedTime <= c.EndTime);
            if (hitClip is not null)
            {
                SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.AudioClip, TrackId: track.TrackId, ItemId: hitClip.ClipId));
                var rightEdgePx = hitClip.EndTime * _pixelsPerSecond;
                if (MathF.Abs(mouseX - rightEdgePx) <= 9f)
                {
                    _dragHasMoved = true;
                    _dragOp = new DragOperation(DragMode.ResizeAudioClip, track.TrackId, hitClip.ClipId, mouseX, hitClip.StartTime, hitClip.DurationSeconds);
                }
                else
                {
                    _dragHasMoved = false;
                    _dragOp = new DragOperation(DragMode.MoveAudioClip, track.TrackId, hitClip.ClipId, mouseX, hitClip.StartTime, hitClip.DurationSeconds);
                }
                return;
            }

            SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.AudioTrack, TrackId: track.TrackId));
            ScrubRequested?.Invoke(clickedTime);
        }

        private void ContinueDrag(Vector2 pos)
        {
            if (_project is null)
                return;

            if (IsPlaybackLocked && _dragOp.Mode != DragMode.ScrubRuler)
                return;

            var deltaPx = pos.X - _dragOp.StartMouseX;
            if (!_dragHasMoved)
            {
                if (MathF.Abs(deltaPx) < 4f)
                    return;

                _dragHasMoved = true;
                _pendingClickScrubTime = -1f;
            }

            var deltaSeconds = deltaPx / _pixelsPerSecond;
            switch (_dragOp.Mode)
            {
                case DragMode.ScrubRuler:
                    ScrubRequested?.Invoke(MathF.Max(0f, pos.X / _pixelsPerSecond));
                    break;

                case DragMode.MoveCharacterOffset:
                {
                    var ct = _project.TryGetCharacterTrack(_dragOp.TrackId);
                    if (ct is not null)
                    {
                        var newOffset = MathF.Round(MathF.Max(0f, _dragOp.InitialStart + deltaSeconds), 2);
                        if (MathF.Abs(newOffset - ct.StartOffsetSeconds) > 0.005f)
                            _history.Execute(new UpdateCharacterTrackCommand(_project, ct with { StartOffsetSeconds = newOffset }));
                    }

                    break;
                }

                case DragMode.MoveLayerOffset:
                {
                    var layer = _project.TryGetTimelineLayer(_dragOp.TrackId, _dragOp.ItemId);
                    if (layer is not null)
                    {
                        var newOffset = MathF.Round(MathF.Max(0f, _dragOp.InitialStart + deltaSeconds), 2);
                        if (MathF.Abs(newOffset - layer.StartOffsetSeconds) > 0.005f)
                            _history.Execute(new UpdateCharacterTimelineLayerCommand(_project, _dragOp.TrackId, layer with { StartOffsetSeconds = newOffset }));
                    }

                    break;
                }

                case DragMode.MoveCharacterGroupOffset:
                {
                    var ct = _project.TryGetCharacterTrack(_dragOp.TrackId);
                    if (ct is not null && _dragGroupInitialOffsets is { Count: > 0 } initialOffsets)
                    {
                        // Clamp group delta so the earliest layer never goes below 0.0s.
                        var clampedDelta = MathF.Max(-_dragOp.InitialStart, deltaSeconds);
                        var roundedDelta = MathF.Round(clampedDelta, 2);
                        var currentLayers = ct.EffectiveTimelines;
                        if (currentLayers.Count == initialOffsets.Count)
                        {
                            var changed = false;
                            var updatedLayers = new List<CharacterTimelineLayer>(currentLayers.Count);
                            for (var i = 0; i < currentLayers.Count; i++)
                            {
                                var targetOffset = MathF.Round(MathF.Max(0f, initialOffsets[i].InitialOffset + roundedDelta), 2);
                                if (MathF.Abs(targetOffset - currentLayers[i].StartOffsetSeconds) > 0.005f)
                                    changed = true;
                                updatedLayers.Add(currentLayers[i] with { StartOffsetSeconds = targetOffset });
                            }

                            if (changed)
                            {
                                var primaryOffset = updatedLayers[0].StartOffsetSeconds;
                                _history.Execute(new UpdateCharacterTrackCommand(
                                    _project,
                                    ct with
                                    {
                                        StartOffsetSeconds = primaryOffset,
                                        Timelines = updatedLayers
                                    }));
                            }
                        }
                    }

                    break;
                }

                case DragMode.MoveSyncGroup:
                {
                    var sync = _project.TryGetSyncGroup(_dragOp.ItemId);
                    if (sync is not null)
                    {
                        var newStart = MathF.Round(MathF.Max(0f, _dragOp.InitialStart + deltaSeconds), 2);
                        if (MathF.Abs(newStart - sync.StartTime) > 0.005f)
                            _history.Execute(new UpdateSyncGroupCommand(_project, sync with { StartTime = newStart }));
                    }

                    break;
                }

                case DragMode.MoveTransformCue:
                {
                    var cue = _project.TryGetTransformCue(_dragOp.TransformTargetKind, _dragOp.TrackId, _dragOp.ItemId);
                    if (cue is not null)
                    {
                        var newStart = MathF.Round(MathF.Max(0f, _dragOp.InitialStart + deltaSeconds), 2);
                        if (MathF.Abs(newStart - cue.StartTime) > 0.005f)
                            _history.Execute(new UpdateTransformCueCommand(_project, _dragOp.TransformTargetKind, _dragOp.TrackId, cue with { StartTime = newStart }));
                    }

                    break;
                }

                case DragMode.ResizeSyncGroup:
                {
                    var sync = _project.TryGetSyncGroup(_dragOp.ItemId);
                    if (sync is not null)
                    {
                        var newDur = MathF.Round(MathF.Max(0.2f, _dragOp.InitialDuration + deltaSeconds), 2);
                        if (MathF.Abs(newDur - sync.DurationSeconds) > 0.005f)
                            _history.Execute(new UpdateSyncGroupCommand(_project, sync with { DurationSeconds = newDur }));
                    }

                    break;
                }

                case DragMode.MoveCameraShot:
                {
                    var shot = _project.CameraTrack.Shots.FirstOrDefault(s => string.Equals(s.ShotId, _dragOp.ItemId, StringComparison.Ordinal));
                    if (shot is not null)
                    {
                        var newStart = MathF.Round(MathF.Max(0f, _dragOp.InitialStart + deltaSeconds), 2);
                        if (MathF.Abs(newStart - shot.StartTime) > 0.005f)
                            _history.Execute(new UpdateCameraShotCommand(_project, shot with { StartTime = newStart }));
                    }

                    break;
                }

                case DragMode.ResizeCameraShot:
                {
                    var shot = _project.CameraTrack.Shots.FirstOrDefault(s => string.Equals(s.ShotId, _dragOp.ItemId, StringComparison.Ordinal));
                    if (shot is not null)
                    {
                        var newDur = MathF.Round(MathF.Max(0.2f, _dragOp.InitialDuration + deltaSeconds), 2);
                        if (MathF.Abs(newDur - shot.DurationSeconds) > 0.005f)
                            _history.Execute(new UpdateCameraShotCommand(_project, shot with { DurationSeconds = newDur }));
                    }

                    break;
                }

                case DragMode.MoveEnvironmentCue:
                {
                    var cue = _project.EnvironmentTrack.Cues.FirstOrDefault(c => string.Equals(c.CueId, _dragOp.ItemId, StringComparison.Ordinal));
                    if (cue is not null)
                    {
                        var newStart = MathF.Round(MathF.Max(0f, _dragOp.InitialStart + deltaSeconds), 2);
                        if (MathF.Abs(newStart - cue.StartTime) > 0.005f)
                            _history.Execute(new UpdateEnvironmentCueCommand(_project, cue with { StartTime = newStart }));
                    }

                    break;
                }

                case DragMode.MoveCharacterStateCue:
                {
                    var cue = _project.TryGetCharacterStateCue(_dragOp.TrackId, _dragOp.ItemId);
                    if (cue is not null)
                    {
                        var newStart = MathF.Round(MathF.Max(0f, _dragOp.InitialStart + deltaSeconds), 2);
                        if (MathF.Abs(newStart - cue.StartTime) > 0.005f)
                            _history.Execute(new UpdateCharacterStateCueCommand(_project, _dragOp.TrackId, cue with { StartTime = newStart }));
                    }

                    break;
                }

                case DragMode.MoveCharacterRagdollSpan:
                {
                    var span = _project.TryGetCharacterRagdollSpan(_dragOp.TrackId, _dragOp.ItemId);
                    if (span is not null)
                    {
                        var newStart = MathF.Round(MathF.Max(0f, _dragOp.InitialStart + deltaSeconds), 2);
                        if (MathF.Abs(newStart - span.StartTime) > 0.005f)
                            _history.Execute(new UpdateCharacterRagdollSpanCommand(_project, _dragOp.TrackId, span with { StartTime = newStart }));
                    }

                    break;
                }

                case DragMode.ResizeCharacterRagdollSpan:
                {
                    var span = _project.TryGetCharacterRagdollSpan(_dragOp.TrackId, _dragOp.ItemId);
                    if (span is not null && !span.HoldUntilEnd)
                    {
                        var newDur = MathF.Round(MathF.Max(0.2f, _dragOp.InitialDuration + deltaSeconds), 2);
                        if (MathF.Abs(newDur - span.DurationSeconds) > 0.005f)
                            _history.Execute(new UpdateCharacterRagdollSpanCommand(_project, _dragOp.TrackId, span with { DurationSeconds = newDur }));
                    }

                    break;
                }

                case DragMode.MoveAudioClip:
                {
                    var track = _project.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, _dragOp.TrackId, StringComparison.Ordinal));
                    var clip = track?.Clips.FirstOrDefault(c => string.Equals(c.ClipId, _dragOp.ItemId, StringComparison.Ordinal));
                    if (clip is not null)
                    {
                        var newStart = MathF.Round(MathF.Max(0f, _dragOp.InitialStart + deltaSeconds), 2);
                        if (MathF.Abs(newStart - clip.StartTime) > 0.005f)
                            _history.Execute(new UpdateAudioClipCommand(_project, _dragOp.TrackId, clip with { StartTime = newStart }));
                    }

                    break;
                }

                case DragMode.ResizeAudioClip:
                {
                    var track = _project.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, _dragOp.TrackId, StringComparison.Ordinal));
                    var clip = track?.Clips.FirstOrDefault(c => string.Equals(c.ClipId, _dragOp.ItemId, StringComparison.Ordinal));
                    if (clip is not null)
                    {
                        var newDur = MathF.Round(MathF.Max(0.2f, _dragOp.InitialDuration + deltaSeconds), 2);
                        if (MathF.Abs(newDur - clip.DurationSeconds) > 0.005f)
                            _history.Execute(new UpdateAudioClipCommand(_project, _dragOp.TrackId, clip with { DurationSeconds = newDur }));
                    }

                    break;
                }
            }
        }

        private void UpdateHoverCursor(Vector2 pos)
        {
            if (IsPlaybackLocked || _project is null || _compiled is null || pos.Y <= RulerHeight)
            {
                MouseDefaultCursorShape = CursorShape.Arrow;
                return;
            }

            var rowIdx = (int)MathF.Floor((pos.Y - RulerHeight) / TrackRowHeight);
            if (rowIdx < 0 || rowIdx >= _rows.Count)
            {
                MouseDefaultCursorShape = CursorShape.Arrow;
                return;
            }

            var mouseX = pos.X;
            var hoverTime = MathF.Max(0f, mouseX / _pixelsPerSecond);
            var row = _rows[rowIdx];

            switch (row.Kind)
            {
                case SequencerRowKind.Character or SequencerRowKind.CharacterLayer when row.CompiledLayer is CompiledCharacterTimelineLayer singleLayer:
                {
                    var offsetPx = singleLayer.Layer.StartOffsetSeconds * _pixelsPerSecond;
                    var endPx = MathF.Max(offsetPx + 12f, singleLayer.EndTime * _pixelsPerSecond);
                    if (MathF.Abs(mouseX - offsetPx) <= 10f)
                        MouseDefaultCursorShape = CursorShape.Hsize;
                    else if (mouseX >= offsetPx && mouseX <= endPx)
                        MouseDefaultCursorShape = CursorShape.Move;
                    else
                        MouseDefaultCursorShape = CursorShape.Arrow;
                    return;
                }

                case SequencerRowKind.CharacterGroupHeader when row.CompiledCharacter is CompiledCharacterTrack groupCct:
                {
                    var startPx = groupCct.StartTime * _pixelsPerSecond;
                    var endPx = MathF.Max(startPx + 8f, groupCct.EndTime * _pixelsPerSecond);
                    MouseDefaultCursorShape = mouseX >= startPx - 10f && mouseX <= endPx
                        ? CursorShape.Move
                        : CursorShape.Arrow;
                    return;
                }

                case SequencerRowKind.CharacterCues when row.CompiledCharacter is CompiledCharacterTrack cuesCct:
                {
                    foreach (var cue in cuesCct.Track.StateCues.Reverse())
                    {
                        var cx = cue.StartTime * _pixelsPerSecond;
                        var pillW = EstimateCharacterCuePillWidth(cue);
                        if (mouseX >= cx - 8f && mouseX <= cx + pillW + 6f)
                        {
                            MouseDefaultCursorShape = CursorShape.Move;
                            return;
                        }
                    }

                    break;
                }

                case SequencerRowKind.CharacterRagdoll when row.CompiledCharacter is CompiledCharacterTrack ragCct:
                {
                    var totalDur = _compiled?.TotalDuration ?? 0f;
                    var hitSpan = ragCct.Track.RagdollSpans.LastOrDefault(
                        s => hoverTime >= s.StartTime && hoverTime <= s.GetEffectiveEndTime(totalDur));
                    if (hitSpan is not null)
                    {
                        var rightEdgePx = hitSpan.GetEffectiveEndTime(totalDur) * _pixelsPerSecond;
                        MouseDefaultCursorShape = !hitSpan.HoldUntilEnd && MathF.Abs(mouseX - rightEdgePx) <= 9f
                            ? CursorShape.Hsize
                            : CursorShape.Move;
                        return;
                    }

                    break;
                }

                case SequencerRowKind.TransformCues:
                {
                    var cues = _project.GetTransformCues(row.TransformTargetKind, row.TrackId);
                    foreach (var cue in cues.Reverse())
                    {
                        var cx = cue.StartTime * _pixelsPerSecond;
                        var pillW = EstimateTransformCuePillWidth(cue);
                        if (mouseX >= cx - 8f && mouseX <= cx + pillW + 6f)
                        {
                            MouseDefaultCursorShape = CursorShape.Move;
                            return;
                        }
                    }

                    break;
                }

                case SequencerRowKind.SyncGroup:
                {
                    var hitSync = _project.SyncGroups.LastOrDefault(s => hoverTime >= s.StartTime && hoverTime <= s.EndTime);
                    if (hitSync is not null)
                    {
                        MouseDefaultCursorShape = MathF.Abs(mouseX - (hitSync.EndTime * _pixelsPerSecond)) <= 9f
                            ? CursorShape.Hsize
                            : CursorShape.Move;
                        return;
                    }

                    break;
                }

                case SequencerRowKind.Camera:
                {
                    var hitShot = _project.CameraTrack.Shots.LastOrDefault(s => hoverTime >= s.StartTime && hoverTime <= s.EndTime);
                    if (hitShot is not null)
                    {
                        MouseDefaultCursorShape = MathF.Abs(mouseX - (hitShot.EndTime * _pixelsPerSecond)) <= 9f
                            ? CursorShape.Hsize
                            : CursorShape.Move;
                        return;
                    }

                    break;
                }

                case SequencerRowKind.Environment:
                {
                    foreach (var cue in _project.EnvironmentTrack.Cues.Reverse())
                    {
                        var cueStartPx = cue.StartTime * _pixelsPerSecond;
                        var cueEndPx = (cue.StartTime + MathF.Max(0.25f, cue.TransitionDurationSeconds)) * _pixelsPerSecond;
                        if (mouseX >= cueStartPx - 8f && mouseX <= cueEndPx + 6f)
                        {
                            MouseDefaultCursorShape = CursorShape.Move;
                            return;
                        }
                    }

                    break;
                }

                case SequencerRowKind.Audio when row.AudioTrack is AudioTrack audTrack:
                {
                    var hitClip = audTrack.Clips.LastOrDefault(c => hoverTime >= c.StartTime && hoverTime <= c.EndTime);
                    if (hitClip is not null)
                    {
                        MouseDefaultCursorShape = MathF.Abs(mouseX - (hitClip.EndTime * _pixelsPerSecond)) <= 9f
                            ? CursorShape.Hsize
                            : CursorShape.Move;
                        return;
                    }

                    break;
                }
            }

            MouseDefaultCursorShape = CursorShape.Arrow;
        }

        public override void _Draw()
        {
            var font = ThemeDB.FallbackFont;
            var size = Size;

            // Background
            DrawRect(new Rect2(0, 0, size.X, size.Y), new Color(0.11f, 0.12f, 0.14f));

            // Time Ruler strip
            DrawRect(new Rect2(0, 0, size.X, RulerHeight), new Color(0.15f, 0.17f, 0.21f));
            DrawLine(new Vector2(0, RulerHeight), new Vector2(size.X, RulerHeight), new Color(0.28f, 0.32f, 0.38f), 1f);

            var maxSeconds = (int)MathF.Ceiling(size.X / _pixelsPerSecond);
            for (var s = 0; s <= maxSeconds; s++)
            {
                var x = s * _pixelsPerSecond;
                DrawLine(new Vector2(x, RulerHeight - 10f), new Vector2(x, RulerHeight), new Color(0.55f, 0.62f, 0.70f), 1f);
                DrawLine(new Vector2(x, RulerHeight), new Vector2(x, size.Y), new Color(0.18f, 0.20f, 0.24f), 1f);

                if (font is not null)
                {
                    DrawString(
                        font,
                        new Vector2(x + 4f, 18f),
                        string.Create(CultureInfo.InvariantCulture, $"{s}.0s"),
                        HorizontalAlignment.Left,
                        -1f,
                        12,
                        new Color(0.76f, 0.82f, 0.90f));
                }

                var halfX = (s + 0.5f) * _pixelsPerSecond;
                if (halfX < size.X)
                    DrawLine(new Vector2(halfX, RulerHeight - 5f), new Vector2(halfX, RulerHeight), new Color(0.36f, 0.40f, 0.46f), 1f);
            }

            if (_project is null || _compiled is null)
                return;

            // Draw each track row
            var palette = WorkspaceThemeManager.CurrentPalette;
            for (var r = 0; r < _rows.Count; r++)
            {
                var yTop = RulerHeight + (r * TrackRowHeight);
                var row = _rows[r];

                var isHighlighted =
                    (row.Kind == SequencerRowKind.Character &&
                     string.Equals(row.TrackId, _activeCharTrackId, StringComparison.Ordinal)) ||
                    (row.Kind == SequencerRowKind.CharacterLayer &&
                     string.Equals(row.TrackId, _activeCharTrackId, StringComparison.Ordinal) &&
                     string.Equals(row.CompiledLayer?.Layer.LayerId, _activeLayerId, StringComparison.Ordinal));
                if (isHighlighted)
                    DrawRect(new Rect2(0, yTop, size.X, TrackRowHeight), palette.AccentSoft);

                DrawLine(new Vector2(0, yTop + TrackRowHeight), new Vector2(size.X, yTop + TrackRowHeight), palette.BorderSubtle, 1f);

                switch (row.Kind)
                {
                    case SequencerRowKind.Character when row.CompiledCharacter is CompiledCharacterTrack cct && row.CompiledLayer is CompiledCharacterTimelineLayer singleLayer:
                        DrawCharacterLayerLane(font, cct, singleLayer, yTop);
                        DrawTransformCueAlignmentTicks(cct.Track.TransformCues, yTop);
                        break;

                    case SequencerRowKind.CharacterGroupHeader when row.CompiledCharacter is CompiledCharacterTrack groupCct:
                        DrawCharacterGroupSummaryLane(font, groupCct, yTop);
                        DrawTransformCueAlignmentTicks(groupCct.Track.TransformCues, yTop);
                        break;

                    case SequencerRowKind.CharacterLayer when row.CompiledCharacter is CompiledCharacterTrack layerCct && row.CompiledLayer is CompiledCharacterTimelineLayer compiledLayer:
                        DrawCharacterLayerLane(font, layerCct, compiledLayer, yTop);
                        DrawTransformCueAlignmentTicks(layerCct.Track.TransformCues, yTop);
                        break;

                    case SequencerRowKind.CharacterCues when row.CompiledCharacter is CompiledCharacterTrack cuesCct:
                        DrawCharacterCuesLane(font, cuesCct, yTop, size.X);
                        break;

                    case SequencerRowKind.CharacterRagdoll when row.CompiledCharacter is CompiledCharacterTrack ragCct:
                        DrawCharacterRagdollLane(font, ragCct, yTop, size.X);
                        break;

                    case SequencerRowKind.TransformCues:
                        DrawTransformCuesLane(font, row.TransformTargetKind, row.TrackId, yTop, size.X);
                        break;

                    case SequencerRowKind.SyncGroup:
                        DrawSyncGroupLane(font, _project.SyncGroups, yTop);
                        break;

                    case SequencerRowKind.SceneProp when row.SceneProp is SceneProp prop:
                        DrawPropSummaryLane(font, prop, yTop, size.X);
                        DrawTransformCueAlignmentTicks(prop.TransformCues, yTop);
                        break;

                    case SequencerRowKind.SceneScenery when row.SceneScenery is SceneScenery scenery:
                        DrawScenerySummaryLane(font, scenery, yTop, size.X);
                        DrawTransformCueAlignmentTicks(scenery.TransformCues, yTop);
                        break;

                    case SequencerRowKind.Camera:
                        DrawCameraLane(font, _project.CameraTrack, yTop);
                        break;

                    case SequencerRowKind.Environment:
                        DrawEnvironmentLane(font, _project.EnvironmentTrack, yTop, size.X);
                        break;

                    case SequencerRowKind.Audio when row.AudioTrack is AudioTrack audTrack:
                        DrawAudioLane(font, audTrack, yTop);
                        break;
                }
            }

            // End-of-scene marker
            if (_compiled.TotalDuration > 0f)
            {
                var endX = _compiled.TotalDuration * _pixelsPerSecond;
                DrawLine(new Vector2(endX, 0f), new Vector2(endX, size.Y), new Color(0.92f, 0.62f, 0.28f, 0.65f), 1.5f);
            }

            // Live animation drag-and-drop highlight on target row
            if (_hasAnimDropPreview)
            {
                var dropX = _dropPreviewTime * _pixelsPerSecond;
                if (_dropPreviewRowIdx >= 0 && _dropPreviewRowIdx < _rows.Count)
                {
                    var yTop = RulerHeight + (_dropPreviewRowIdx * TrackRowHeight);
                    DrawRect(new Rect2(0f, yTop, size.X, TrackRowHeight), new Color(0.22f, 0.82f, 1.0f, 0.16f));
                    DrawRect(new Rect2(1f, yTop + 1f, size.X - 2f, TrackRowHeight - 2f), new Color(0.32f, 0.88f, 1.0f, 0.85f), filled: false, width: 2f);
                    DrawLine(new Vector2(dropX, yTop), new Vector2(dropX, yTop + TrackRowHeight), new Color(0.38f, 0.94f, 1.0f, 0.95f), 2.5f);

                    if (font is not null && !string.IsNullOrEmpty(_dropPreviewLabel))
                    {
                        var badgeW = MathF.Min(size.X - 12f, MathF.Max(140f, (_dropPreviewLabel.Length * 6.8f) + 16f));
                        var badgeX = Math.Clamp(dropX + 6f, 4f, MathF.Max(4f, size.X - badgeW - 4f));
                        DrawRect(new Rect2(badgeX, yTop + 6f, badgeW, TrackRowHeight - 12f), new Color(0.08f, 0.16f, 0.24f, 0.92f));
                        DrawRect(new Rect2(badgeX, yTop + 6f, badgeW, TrackRowHeight - 12f), new Color(0.38f, 0.94f, 1.0f, 0.92f), filled: false, width: 1f);
                        DrawString(
                            font,
                            new Vector2(badgeX + 6f, yTop + 23f),
                            _dropPreviewLabel,
                            HorizontalAlignment.Left,
                            badgeW - 10f,
                            11,
                            new Color(0.92f, 0.98f, 1.0f));
                    }
                }
            }

            // Playhead vertical line + triangle cap
            var playX = _playheadTime * _pixelsPerSecond;
            DrawLine(new Vector2(playX, 0f), new Vector2(playX, size.Y), new Color(1.0f, 0.36f, 0.36f), 2f);
            DrawColoredPolygon(
                [
                    new Vector2(playX - 6f, 0f),
                    new Vector2(playX + 6f, 0f),
                    new Vector2(playX, 10f)
                ],
                new Color(1.0f, 0.36f, 0.36f));
        }

        private void DrawCharacterGroupSummaryLane(Font? font, CompiledCharacterTrack cct, float yTop)
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            var isSelectedGroup = _selection.Kind == SequencerSelectionKind.CharacterTrack &&
                                  string.Equals(_selection.TrackId, cct.Track.TrackId, StringComparison.Ordinal);
            var startX = cct.StartTime * _pixelsPerSecond;
            var endX = cct.EndTime * _pixelsPerSecond;
            var width = MathF.Max(8f, endX - startX);
            var barRect = new Rect2(startX, yTop + 10f, width, TrackRowHeight - 20f);
            DrawRect(barRect, new Color(palette.AccentPrimary.R, palette.AccentPrimary.G, palette.AccentPrimary.B, isSelectedGroup ? 0.42f : 0.22f));
            DrawRect(barRect, isSelectedGroup ? palette.AccentHover : palette.BorderStrong, filled: false, width: isSelectedGroup ? 2f : 1f);

            // Highlight any BODY_PART_CONFLICT intervals on the group summary bar.
            foreach (var conflict in cct.BodyPartConflicts)
            {
                var cx0 = conflict.StartTime * _pixelsPerSecond;
                var cw = MathF.Max(4f, (conflict.EndTime - conflict.StartTime) * _pixelsPerSecond);
                DrawRect(new Rect2(cx0, yTop + 10f, cw, TrackRowHeight - 20f), new Color(palette.SeverityWarning.R, palette.SeverityWarning.G, palette.SeverityWarning.B, 0.45f));
            }

            if (font is not null && width > 40f)
            {
                var conflictSuffix = cct.BodyPartConflicts.Count > 0
                    ? $" | {cct.BodyPartConflicts.Count} overlap(s)"
                    : string.Empty;
                DrawString(
                    font,
                    new Vector2(startX + 6f, yTop + 24f),
                    $"{cct.Layers.Count} Layers (T0 highest){conflictSuffix}",
                    HorizontalAlignment.Left,
                    width - 10f,
                    11,
                    palette.TextSecondary);
            }
        }

        private void DrawCharacterLayerLane(
            Font? font,
            CompiledCharacterTrack cct,
            CompiledCharacterTimelineLayer compiledLayer,
            float yTop)
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            var layer = compiledLayer.Layer;
            var offset = layer.StartOffsetSeconds;
            var offsetPx = offset * _pixelsPerSecond;
            var dimmed = cct.Track.Muted || !cct.Track.Visible || layer.Muted;

            // Start-offset drag handle bar
            DrawRect(new Rect2(offsetPx - 2f, yTop + 4f, 4f, TrackRowHeight - 8f), palette.SeverityWarning);

            var segments = compiledLayer.CompiledGraphTrack.Segments;
            for (var i = 0; i < segments.Count; i++)
            {
                var seg = segments[i];
                var x0 = (offset + seg.StartTime) * _pixelsPerSecond;
                var w = MathF.Max(4f, seg.Duration * _pixelsPerSecond);
                var rect = new Rect2(x0, yTop + 4f, w, TrackRowHeight - 8f);

                var fill = GetSegmentFillColor(seg, dimmed);
                DrawRect(rect, fill);
                DrawRect(rect, fill.Lightened(0.32f), filled: false, width: 1f);

                if (font is not null && w > 28f)
                {
                    var name = _library.TryGetAnimation(seg.AnimationId, out var anim) && anim is not null
                        ? anim.EffectiveDisplayName
                        : seg.AnimationId;
                    var tag = seg.Role switch
                    {
                        ClipRole.Enter => "[In] ",
                        ClipRole.Exit => "[Out] ",
                        ClipRole.ReversedEnterExit => "[Rev] ",
                        _ => seg.IsBridgeSegment ? "[Brg] " : string.Empty
                    };
                    var maskSuffix = seg.AffectedBodyParts != BodyPartMask.FullBody
                        ? $" [{BodyPartMaskUtility.FormatDisplay(seg.AffectedBodyParts)}]"
                        : string.Empty;
                    DrawString(
                        font,
                        new Vector2(x0 + 5f, yTop + 24f),
                        $"{tag}{name}{maskSuffix}",
                        HorizontalAlignment.Left,
                        w - 8f,
                        12,
                        palette.TextPrimary);
                }
            }

            // Crossfade windows highlighted along top edge
            foreach (var fade in compiledLayer.CompiledGraphTrack.Crossfades)
            {
                var fx0 = (offset + fade.StartTime) * _pixelsPerSecond;
                var fw = MathF.Max(2f, fade.Duration * _pixelsPerSecond);
                DrawRect(new Rect2(fx0, yTop + 4f, fw, 5f), new Color(1.0f, 0.94f, 0.45f, 0.85f));
            }

            // Warning bottom stripe on lower-priority overridden conflict intervals
            foreach (var conflict in cct.BodyPartConflicts)
            {
                if (conflict.LowerPriorityIndex != compiledLayer.PriorityIndex)
                    continue;

                var cx0 = conflict.StartTime * _pixelsPerSecond;
                var cw = MathF.Max(4f, (conflict.EndTime - conflict.StartTime) * _pixelsPerSecond);
                DrawRect(new Rect2(cx0, yTop + TrackRowHeight - 8f, cw, 4f), palette.SeverityWarning);
            }
        }

        private void DrawSyncGroupLane(Font? font, IReadOnlyList<MultiCharacterSyncGroup> syncGroups, float yTop)
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            foreach (var sync in syncGroups)
            {
                var x0 = sync.StartTime * _pixelsPerSecond;
                var w = MathF.Max(8f, sync.DurationSeconds * _pixelsPerSecond);
                var rect = new Rect2(x0, yTop + 4f, w, TrackRowHeight - 8f);
                var isSelected = _selection.Kind == SequencerSelectionKind.SyncGroup &&
                                 string.Equals(_selection.ItemId, sync.SyncId, StringComparison.Ordinal);

                var fill = new Color(palette.AccentPrimary.R * 0.65f, palette.AccentPrimary.G * 0.72f, palette.AccentPrimary.B * 0.85f, 0.85f);
                DrawRect(rect, fill);
                DrawRect(
                    rect,
                    isSelected ? palette.SeverityWarning : palette.AccentHover,
                    filled: false,
                    width: isSelected ? 2f : 1f);

                if (font is not null && w > 24f)
                {
                    var ikBadge = sync.EnableHandContactIk ? " [IK]" : string.Empty;
                    DrawString(
                        font,
                        new Vector2(x0 + 5f, yTop + 24f),
                        $"{sync.Label}{ikBadge}",
                        HorizontalAlignment.Left,
                        w - 10f,
                        12,
                        palette.TextPrimary);
                }
            }
        }

        private void DrawPropSummaryLane(Font? font, SceneProp prop, float yTop, float totalWidth)
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            var rect = new Rect2(0, yTop + 8f, totalWidth, TrackRowHeight - 16f);
            var fill = prop.Visible
                ? new Color(prop.Color.R * 0.55f, prop.Color.G * 0.55f, prop.Color.B * 0.55f, 0.35f)
                : new Color(palette.SurfaceElevated.R, palette.SurfaceElevated.G, palette.SurfaceElevated.B, 0.25f);
            DrawRect(rect, fill);

            if (font is not null)
            {
                var anchorSummary = prop.Anchors.FirstOrDefault() is PropAnchor a
                    ? $"Anchor '{a.Label}' @ ({prop.Transform.Position.X:0.0}, {prop.Transform.Position.Z:0.0}) yaw {prop.Transform.YawDegrees:0}deg" +
                      (a.SeatHeightMeters is float sh ? $" | Seat {sh:0.00}m" : string.Empty)
                    : $"{prop.Kind}";
                DrawString(
                    font,
                    new Vector2(8f, yTop + 24f),
                    anchorSummary,
                    HorizontalAlignment.Left,
                    totalWidth - 16f,
                    11,
                    palette.TextSecondary);
            }
        }

        private void DrawScenerySummaryLane(Font? font, SceneScenery scenery, float yTop, float totalWidth)
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            var rect = new Rect2(0, yTop + 8f, totalWidth, TrackRowHeight - 16f);
            var fill = scenery.Visible
                ? new Color(0.18f, 0.56f, 0.42f, 0.34f)
                : new Color(palette.SurfaceElevated.R, palette.SurfaceElevated.G, palette.SurfaceElevated.B, 0.25f);
            DrawRect(rect, fill);

            if (font is not null)
            {
                var fileName = System.IO.Path.GetFileName(scenery.AssetPath);
                var floorTag = scenery.HideReferenceFloor ? " | Floor Hidden" : string.Empty;
                var summary = $"glTF '{fileName}' @ ({scenery.Transform.Position.X:0.0}, {scenery.Transform.Position.Y:0.0}, {scenery.Transform.Position.Z:0.0}) yaw {scenery.Transform.YawDegrees:0}deg | {scenery.Transform.Scale:0.00}x{floorTag}";
                DrawString(
                    font,
                    new Vector2(8f, yTop + 24f),
                    summary,
                    HorizontalAlignment.Left,
                    totalWidth - 16f,
                    11,
                    palette.TextSecondary);
            }
        }

        private void DrawCameraLane(Font? font, CameraTrack camTrack, float yTop)
        {
            foreach (var shot in camTrack.Shots)
            {
                var x0 = shot.StartTime * _pixelsPerSecond;
                var w = MathF.Max(6f, shot.DurationSeconds * _pixelsPerSecond);
                var rect = new Rect2(x0, yTop + 4f, w, TrackRowHeight - 8f);
                var isSelected = _selection.Kind == SequencerSelectionKind.CameraShot &&
                                 string.Equals(_selection.ItemId, shot.ShotId, StringComparison.Ordinal);

                var baseCol = camTrack.Enabled
                    ? new Color(0.42f, 0.26f, 0.58f, 0.90f)
                    : new Color(0.26f, 0.24f, 0.30f, 0.70f);
                DrawRect(rect, baseCol);
                DrawRect(
                    rect,
                    isSelected ? new Color(1.0f, 0.88f, 0.36f) : new Color(0.72f, 0.56f, 0.90f),
                    filled: false,
                    width: isSelected ? 2f : 1f);

                if (font is not null && w > 24f)
                {
                    var boneBadge = shot.Preset == DirectorShotPreset.ManualKeyframes
                        ? $"KF:{shot.Keyframes.Count}"
                        : shot.TargetBone.ToString();
                    DrawString(
                        font,
                        new Vector2(x0 + 5f, yTop + 24f),
                        $"{shot.EffectiveLabel} [{boneBadge}]",
                        HorizontalAlignment.Left,
                        w - 10f,
                        12,
                        new Color(0.96f, 0.92f, 1.0f));
                }

                // Draw diamond markers for manual keyframes
                if (shot.Preset == DirectorShotPreset.ManualKeyframes)
                {
                    foreach (var kf in shot.Keyframes)
                    {
                        var kx = (shot.StartTime + kf.LocalTimeSeconds) * _pixelsPerSecond;
                        var ky = yTop + (TrackRowHeight * 0.5f);
                        DrawColoredPolygon(
                            [
                                new Vector2(kx, ky - 5f),
                                new Vector2(kx + 5f, ky),
                                new Vector2(kx, ky + 5f),
                                new Vector2(kx - 5f, ky)
                            ],
                            new Color(1.0f, 0.86f, 0.38f));
                    }
                }
            }
        }

        private void DrawTransformCueAlignmentTicks(IReadOnlyList<SceneTransformCue>? cues, float yTop)
        {
            if (cues is null || cues.Count == 0)
                return;

            var tickColor = new Color(0.45f, 0.86f, 0.98f, 0.42f);
            for (var i = 0; i < cues.Count; i++)
            {
                var x = cues[i].StartTime * _pixelsPerSecond;
                DrawLine(new Vector2(x, yTop + 1f), new Vector2(x, yTop + TrackRowHeight - 1f), tickColor, 1.25f);
                DrawColoredPolygon(
                    [
                        new Vector2(x, yTop + TrackRowHeight - 5f),
                        new Vector2(x + 3.5f, yTop + TrackRowHeight - 1f),
                        new Vector2(x - 3.5f, yTop + TrackRowHeight - 1f)
                    ],
                    new Color(0.56f, 0.90f, 1.0f, 0.72f));
            }
        }

        private void DrawTransformCuesLane(Font? font, SceneTransformCueTargetKind targetKind, string ownerId, float yTop, float totalWidth)
        {
            if (_project is null)
                return;

            DrawRect(new Rect2(0, yTop + 6f, totalWidth, TrackRowHeight - 12f), new Color(0.13f, 0.21f, 0.28f, 0.42f));

            var midY = yTop + (TrackRowHeight * 0.5f);
            var cues = _project.GetTransformCues(targetKind, ownerId);
            foreach (var cue in cues)
            {
                var cx = cue.StartTime * _pixelsPerSecond;
                var pillW = EstimateTransformCuePillWidth(cue);
                var isSelected = _selection.Kind == SequencerSelectionKind.TransformCue &&
                                 _selection.TargetKind == targetKind &&
                                 string.Equals(_selection.TrackId, ownerId, StringComparison.Ordinal) &&
                                 string.Equals(_selection.ItemId, cue.CueId, StringComparison.Ordinal);

                var channelCount = (cue.HasMove ? 1 : 0) + (cue.HasRotate ? 1 : 0) + (cue.HasScale ? 1 : 0);
                var fill = channelCount > 1
                    ? new Color(0.22f, 0.48f, 0.66f, 0.92f)
                    : cue.HasMove
                        ? new Color(0.20f, 0.44f, 0.68f, 0.92f)
                        : cue.HasRotate
                            ? new Color(0.24f, 0.52f, 0.36f, 0.92f)
                            : new Color(0.62f, 0.42f, 0.20f, 0.92f);

                var rect = new Rect2(cx, yTop + 5f, pillW, TrackRowHeight - 10f);
                DrawRect(rect, fill);
                DrawRect(
                    rect,
                    isSelected ? new Color(1.0f, 0.92f, 0.42f) : fill.Lightened(0.38f),
                    filled: false,
                    width: isSelected ? 2f : 1f);

                DrawColoredPolygon(
                    [
                        new Vector2(cx, midY - 5f),
                        new Vector2(cx + 5f, midY),
                        new Vector2(cx, midY + 5f),
                        new Vector2(cx - 5f, midY)
                    ],
                    isSelected ? new Color(1.0f, 0.92f, 0.42f) : new Color(0.64f, 0.94f, 1.0f));

                if (font is not null)
                {
                    DrawString(
                        font,
                        new Vector2(cx + 8f, yTop + 23f),
                        cue.EffectiveLabel,
                        HorizontalAlignment.Left,
                        pillW - 12f,
                        11,
                        new Color(0.95f, 0.98f, 1.0f));
                }
            }
        }

        private void DrawCharacterCuesLane(Font? font, CompiledCharacterTrack cct, float yTop, float totalWidth)
        {
            DrawRect(new Rect2(0, yTop + 6f, totalWidth, TrackRowHeight - 12f), new Color(0.14f, 0.22f, 0.24f, 0.40f));

            var midY = yTop + (TrackRowHeight * 0.5f);
            foreach (var cue in cct.Track.StateCues)
            {
                var cx = cue.StartTime * _pixelsPerSecond;
                var pillW = EstimateCharacterCuePillWidth(cue);
                var isSelected = _selection.Kind == SequencerSelectionKind.CharacterStateCue &&
                                 string.Equals(_selection.TrackId, cct.Track.TrackId, StringComparison.Ordinal) &&
                                 string.Equals(_selection.ItemId, cue.CueId, StringComparison.Ordinal);

                var fill = cue.HasMeshOverrides && cue.HasPhysicsOverrides
                    ? new Color(0.24f, 0.48f, 0.54f, 0.90f)
                    : cue.HasPhysicsOverrides
                        ? new Color(0.26f, 0.52f, 0.40f, 0.90f)
                        : new Color(0.32f, 0.42f, 0.62f, 0.90f);

                var rect = new Rect2(cx, yTop + 5f, pillW, TrackRowHeight - 10f);
                DrawRect(rect, fill);
                DrawRect(
                    rect,
                    isSelected ? new Color(1.0f, 0.92f, 0.42f) : fill.Lightened(0.38f),
                    filled: false,
                    width: isSelected ? 2f : 1f);

                // Diamond anchor at exact StartTime
                DrawColoredPolygon(
                    [
                        new Vector2(cx, midY - 5f),
                        new Vector2(cx + 5f, midY),
                        new Vector2(cx, midY + 5f),
                        new Vector2(cx - 5f, midY)
                    ],
                    isSelected ? new Color(1.0f, 0.92f, 0.42f) : new Color(0.68f, 0.96f, 0.92f));

                if (font is not null)
                {
                    DrawString(
                        font,
                        new Vector2(cx + 8f, yTop + 23f),
                        cue.EffectiveLabel,
                        HorizontalAlignment.Left,
                        pillW - 12f,
                        11,
                        new Color(0.95f, 0.98f, 1.0f));
                }
            }
        }

        private void DrawCharacterRagdollLane(Font? font, CompiledCharacterTrack cct, float yTop, float totalWidth)
        {
            DrawRect(new Rect2(0, yTop + 6f, totalWidth, TrackRowHeight - 12f), new Color(0.24f, 0.14f, 0.12f, 0.36f));

            var totalDur = _compiled?.TotalDuration ?? 0f;
            foreach (var span in cct.Track.RagdollSpans)
            {
                var effEnd = span.GetEffectiveEndTime(totalDur);
                var x0 = span.StartTime * _pixelsPerSecond;
                var w = MathF.Max(10f, (effEnd - span.StartTime) * _pixelsPerSecond);
                var rect = new Rect2(x0, yTop + 4f, w, TrackRowHeight - 8f);

                var isSelected = _selection.Kind == SequencerSelectionKind.CharacterRagdollSpan &&
                                 string.Equals(_selection.TrackId, cct.Track.TrackId, StringComparison.Ordinal) &&
                                 string.Equals(_selection.ItemId, span.SpanId, StringComparison.Ordinal);

                var fill = span.Enabled
                    ? new Color(0.74f, 0.34f, 0.20f, 0.88f)
                    : new Color(0.32f, 0.28f, 0.28f, 0.65f);
                DrawRect(rect, fill);

                // Visual recovery blend-out tail on bounded spans
                if (span.Enabled && !span.HoldUntilEnd && span.BlendOutSeconds > 1e-4f)
                {
                    var effBlend = MathF.Min(span.BlendOutSeconds, (effEnd - span.StartTime) * 0.85f);
                    var bw = MathF.Min(w, effBlend * _pixelsPerSecond);
                    if (bw > 3f)
                    {
                        var blendRect = new Rect2(rect.End.X - bw, rect.Position.Y, bw, rect.Size.Y);
                        DrawRect(blendRect, new Color(0.95f, 0.68f, 0.34f, 0.38f));
                        DrawLine(
                            new Vector2(blendRect.Position.X, blendRect.Position.Y),
                            new Vector2(blendRect.End.X, blendRect.End.Y),
                            new Color(1.0f, 0.88f, 0.62f, 0.80f),
                            1.5f);
                    }
                }

                DrawRect(
                    rect,
                    isSelected ? new Color(1.0f, 0.92f, 0.42f) : fill.Lightened(0.36f),
                    filled: false,
                    width: isSelected ? 2f : 1f);

                if (font is not null && w > 24f)
                {
                    var badge = span.HoldUntilEnd ? " [-> End]" : string.Empty;
                    var imp = span.ImpulseVelocity;
                    var impLenSq = (imp.X * imp.X) + (imp.Y * imp.Y) + (imp.Z * imp.Z);
                    if (impLenSq > 1e-4f)
                        badge += " [Impulse]";
                    else if (span.MuscleStiffness > 1e-3f)
                        badge += " [Active]";
                    if (!span.Enabled)
                        badge += " [Off]";

                    DrawString(
                        font,
                        new Vector2(x0 + 6f, yTop + 24f),
                        $"{span.EffectiveLabel}{badge}",
                        HorizontalAlignment.Left,
                        w - 10f,
                        12,
                        new Color(1.0f, 0.95f, 0.90f));
                }
            }
        }

        private void DrawEnvironmentLane(Font? font, EnvironmentTrack envTrack, float yTop, float totalWidth)
        {
            var defInfo = LookbookPresetCatalog.Get(envTrack.DefaultPreset);
            var stripCol = defInfo.Tier == RenderTier.Stylized
                ? new Color(0.20f, 0.34f, 0.44f, 0.45f)
                : new Color(0.36f, 0.28f, 0.16f, 0.45f);
            DrawRect(new Rect2(0, yTop + 6f, totalWidth, TrackRowHeight - 12f), stripCol);

            foreach (var cue in envTrack.Cues)
            {
                var cx = cue.StartTime * _pixelsPerSecond;
                var blendW = MathF.Max(14f, cue.TransitionDurationSeconds * _pixelsPerSecond);
                var isSelected = _selection.Kind == SequencerSelectionKind.EnvironmentCue &&
                                 string.Equals(_selection.ItemId, cue.CueId, StringComparison.Ordinal);

                var rect = new Rect2(cx, yTop + 5f, blendW, TrackRowHeight - 10f);
                DrawRect(rect, new Color(0.62f, 0.48f, 0.18f, 0.85f));
                DrawRect(
                    rect,
                    isSelected ? new Color(1.0f, 0.92f, 0.42f) : new Color(0.90f, 0.76f, 0.38f),
                    filled: false,
                    width: isSelected ? 2f : 1f);

                if (font is not null)
                {
                    DrawString(
                        font,
                        new Vector2(cx + 6f, yTop + 24f),
                        cue.EffectiveLabel,
                        HorizontalAlignment.Left,
                        -1f,
                        12,
                        new Color(1.0f, 0.96f, 0.84f));
                }
            }
        }

        private void DrawAudioLane(Font? font, AudioTrack audTrack, float yTop)
        {
            foreach (var clip in audTrack.Clips)
            {
                var x0 = clip.StartTime * _pixelsPerSecond;
                var w = MathF.Max(8f, clip.DurationSeconds * _pixelsPerSecond);
                var rect = new Rect2(x0, yTop + 4f, w, TrackRowHeight - 8f);
                var isSelected = _selection.Kind == SequencerSelectionKind.AudioClip &&
                                 string.Equals(_selection.TrackId, audTrack.TrackId, StringComparison.Ordinal) &&
                                 string.Equals(_selection.ItemId, clip.ClipId, StringComparison.Ordinal);

                var fill = audTrack.Muted
                    ? new Color(0.22f, 0.26f, 0.26f, 0.70f)
                    : new Color(0.16f, 0.46f, 0.42f, 0.88f);
                DrawRect(rect, fill);
                DrawRect(
                    rect,
                    isSelected ? new Color(1.0f, 0.90f, 0.40f) : new Color(0.42f, 0.86f, 0.78f),
                    filled: false,
                    width: isSelected ? 2f : 1f);

                // Fade-in & fade-out envelope lines
                var fadeInPx = MathF.Min(w, clip.FadeInSeconds * _pixelsPerSecond);
                if (fadeInPx > 2f)
                    DrawLine(new Vector2(x0, rect.End.Y), new Vector2(x0 + fadeInPx, rect.Position.Y), new Color(0.75f, 1.0f, 0.92f), 1.5f);

                var fadeOutPx = MathF.Min(w, clip.FadeOutSeconds * _pixelsPerSecond);
                if (fadeOutPx > 2f)
                    DrawLine(new Vector2(rect.End.X - fadeOutPx, rect.Position.Y), new Vector2(rect.End.X, rect.End.Y), new Color(0.75f, 1.0f, 0.92f), 1.5f);

                if (font is not null && w > 24f)
                {
                    DrawString(
                        font,
                        new Vector2(x0 + 5f, yTop + 24f),
                        clip.Label,
                        HorizontalAlignment.Left,
                        w - 10f,
                        12,
                        new Color(0.92f, 1.0f, 0.98f));
                }
            }
        }

        private static Color GetSegmentFillColor(CompiledSegment seg, bool dimmed)
        {
            var color = seg.IsBridgeSegment
                ? new Color(0.48f, 0.32f, 0.68f, 0.92f)
                : seg.Role switch
                {
                    ClipRole.Enter => new Color(0.22f, 0.46f, 0.64f, 0.92f),
                    ClipRole.Exit or ClipRole.ReversedEnterExit => new Color(0.64f, 0.42f, 0.22f, 0.92f),
                    _ => new Color(0.20f, 0.54f, 0.38f, 0.92f)
                };

            return dimmed ? color.Darkened(0.45f) : color;
        }

        private enum DragMode
        {
            None,
            ScrubRuler,
            MoveCharacterOffset,
            MoveLayerOffset,
            MoveCharacterGroupOffset,
            MoveSyncGroup,
            ResizeSyncGroup,
            MoveCameraShot,
            ResizeCameraShot,
            MoveEnvironmentCue,
            MoveCharacterStateCue,
            MoveCharacterRagdollSpan,
            ResizeCharacterRagdollSpan,
            MoveTransformCue,
            MoveAudioClip,
            ResizeAudioClip
        }

        private readonly record struct DragOperation(
            DragMode Mode,
            string TrackId,
            string ItemId,
            float StartMouseX,
            float InitialStart,
            float InitialDuration,
            SceneTransformCueTargetKind TransformTargetKind = SceneTransformCueTargetKind.Character);
    }
}
