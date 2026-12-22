using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using ModularRender.App.Viewport;
using ModularRender.Core.Audio;
using ModularRender.Core.Commands;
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
    private readonly MenuButton _addLightMenu;
    private readonly Button _importSceneryButton;
    private readonly Button _addSyncGroupButton;
    private readonly Button _addRagdollButton;
    private readonly Button _addExpressionButton;
    private readonly Button _addPathButton;
    private readonly Button _addMarkerButton;
    private readonly Button _snapMarkersToggle;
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

        // 1. Sequencer Top Action Bar (wraps cleanly if Timeline is docked in a narrow slot)
        var toolbar = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        outerVBox.AddChild(toolbar);

        toolbar.AddChild(new Label
        {
            Text = Loc.T("timeline.active_graph"),
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        });

        _activeCharSelector = new OptionButton
        {
            CustomMinimumSize = new Vector2(120, 0),
            FitToLongestItem = false,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };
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

        _addCharacterButton = new Button { Text = Loc.T("timeline.add_character") };
        _addCharacterButton.TooltipText = Loc.T("timeline.add_character_tooltip");
        _addCharacterButton.Pressed += () => AddCharacterRequested?.Invoke();
        toolbar.AddChild(_addCharacterButton);

        _addAnimationMenu = new MenuButton
        {
            Text = Loc.T("timeline.add_animation"),
            Flat = false,
            TooltipText = Loc.T("timeline.add_animation_tooltip")
        };
        _addAnimationMenu.GetPopup().IdPressed += id =>
        {
            var idx = (int)id;
            if (idx >= 0 && idx < _menuAnimationIds.Count)
                AddAnimationToTimeline(_menuAnimationIds[idx], _activeCharacterTrackId, _activeLayerId, _playbackTime, forceNewLayer: false);
        };
        toolbar.AddChild(_addAnimationMenu);

        toolbar.AddChild(new VSeparator { CustomMinimumSize = new Vector2(2, 18) });

        _addCameraShotMenu = new MenuButton
        {
            Text = Loc.T("timeline.add_director_shot"),
            Flat = false
        };
        var shotPopup = _addCameraShotMenu.GetPopup();
        shotPopup.AddItem(Loc.T("timeline.shot_wide"), (int)DirectorShotPreset.EstablishingWide);
        shotPopup.AddItem(Loc.T("timeline.shot_medium"), (int)DirectorShotPreset.MediumTracking);
        shotPopup.AddItem(Loc.T("timeline.shot_ots"), (int)DirectorShotPreset.OverTheShoulder);
        shotPopup.AddItem(Loc.T("timeline.shot_portrait"), (int)DirectorShotPreset.CloseUpPortrait);
        shotPopup.AddItem(Loc.T("timeline.shot_orbit"), (int)DirectorShotPreset.HeroOrbit);
        shotPopup.AddItem(Loc.T("timeline.shot_dolly"), (int)DirectorShotPreset.DollyPath);
        shotPopup.AddSeparator();
        shotPopup.AddItem(Loc.T("timeline.shot_manual"), (int)DirectorShotPreset.ManualKeyframes);
        shotPopup.IdPressed += id => AddCameraShotAtPlayhead((DirectorShotPreset)id);
        toolbar.AddChild(_addCameraShotMenu);

        _cameraTrackToggle = new CheckButton
        {
            Text = Loc.T("timeline.cam_track"),
            ButtonPressed = true,
            TooltipText = Loc.T("timeline.cam_track_tooltip")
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
            Text = Loc.T("timeline.add_lookbook_cue"),
            TooltipText = Loc.T("timeline.add_lookbook_cue_tooltip")
        };
        _addEnvCueButton.Pressed += AddEnvironmentCueAtPlayhead;
        toolbar.AddChild(_addEnvCueButton);

        _addAudioClipButton = new Button
        {
            Text = Loc.T("timeline.add_audio_clip"),
            TooltipText = Loc.T("timeline.add_audio_clip_tooltip")
        };
        _addAudioClipButton.Pressed += AddAudioClipAtPlayhead;
        toolbar.AddChild(_addAudioClipButton);

        _addPropMenu = new MenuButton
        {
            Text = Loc.T("timeline.add_prop"),
            Flat = false,
            TooltipText = Loc.T("timeline.add_prop_tooltip")
        };
        var propPopup = _addPropMenu.GetPopup();
        propPopup.AddItem(Loc.T("timeline.prop_chair"), (int)ScenePropKind.Chair);
        propPopup.AddItem(Loc.T("timeline.prop_stool"), (int)ScenePropKind.Stool);
        propPopup.AddItem(Loc.T("timeline.prop_table"), (int)ScenePropKind.Table);
        propPopup.AddItem(Loc.T("timeline.prop_door"), (int)ScenePropKind.Door);
        propPopup.AddSeparator();
        propPopup.AddItem(Loc.T("timeline.prop_couch"), (int)ScenePropKind.Couch);
        propPopup.AddItem(Loc.T("timeline.prop_bed"), (int)ScenePropKind.Bed);
        propPopup.AddItem(Loc.T("timeline.prop_cushion"), (int)ScenePropKind.Cushion);
        propPopup.AddSeparator();
        propPopup.AddItem(Loc.T("timeline.prop_liquid_surface"), (int)ScenePropKind.LiquidSurface);
        propPopup.AddItem(Loc.T("timeline.prop_sph_liquid"), (int)ScenePropKind.SphLiquidVolume);
        propPopup.AddItem(Loc.T("timeline.prop_import_liquid_cache"), (int)ScenePropKind.LiquidCache);
        propPopup.AddSeparator();
        propPopup.AddItem(Loc.T("timeline.prop_vfx_rain"), 1000 + (int)ParticleVfxPreset.Rain);
        propPopup.AddItem(Loc.T("timeline.prop_vfx_snow"), 1000 + (int)ParticleVfxPreset.Snow);
        propPopup.AddItem(Loc.T("timeline.prop_vfx_dust"), 1000 + (int)ParticleVfxPreset.DustMotes);
        propPopup.AddItem(Loc.T("timeline.prop_vfx_sparks"), 1000 + (int)ParticleVfxPreset.Sparks);
        propPopup.AddItem(Loc.T("timeline.prop_vfx_fog"), 1000 + (int)ParticleVfxPreset.FogSmokeCards);
        propPopup.AddSeparator();
        propPopup.AddItem(Loc.T("timeline.prop_import_custom"), (int)ScenePropKind.CustomMesh);
        propPopup.IdPressed += id =>
        {
            if (id >= 1000)
            {
                AddParticleEmitterProp((ParticleVfxPreset)(id - 1000));
                return;
            }

            var kind = (ScenePropKind)id;
            if (kind == ScenePropKind.CustomMesh)
                ImportPropRequested?.Invoke();
            else if (kind == ScenePropKind.LiquidCache)
                ImportLiquidCacheRequested?.Invoke();
            else
                AddSceneProp(kind);
        };
        toolbar.AddChild(_addPropMenu);

        _addLightMenu = new MenuButton
        {
            Text = Loc.T("timeline.add_light"),
            Flat = false,
            TooltipText = Loc.T("timeline.add_light_tooltip")
        };
        var lightPopup = _addLightMenu.GetPopup();
        lightPopup.AddItem(Loc.T("timeline.light_point"), (int)SceneLightKind.Point);
        lightPopup.AddItem(Loc.T("timeline.light_spot"), (int)SceneLightKind.Spot);
        lightPopup.AddItem(Loc.T("timeline.light_area"), (int)SceneLightKind.Area);
        lightPopup.IdPressed += id => AddSceneLight((SceneLightKind)id);
        toolbar.AddChild(_addLightMenu);

        _importSceneryButton = new Button
        {
            Text = Loc.T("timeline.import_scenery"),
            TooltipText = Loc.T("timeline.import_scenery_tooltip")
        };
        _importSceneryButton.Pressed += () => ImportSceneryRequested?.Invoke();
        toolbar.AddChild(_importSceneryButton);

        _addSyncGroupButton = new Button
        {
            Text = Loc.T("timeline.add_sync"),
            TooltipText = Loc.T("timeline.add_sync_tooltip")
        };
        _addSyncGroupButton.Pressed += AddSyncGroupAtPlayhead;
        toolbar.AddChild(_addSyncGroupButton);

        _addRagdollButton = new Button
        {
            Text = Loc.T("timeline.add_ragdoll"),
            TooltipText = Loc.T("timeline.add_ragdoll_tooltip")
        };
        _addRagdollButton.Pressed += AddRagdollSpanAtPlayhead;
        toolbar.AddChild(_addRagdollButton);

        _addExpressionButton = new Button
        {
            Text = Loc.T("timeline.add_expression"),
            TooltipText = Loc.T("timeline.add_expression_tooltip")
        };
        _addExpressionButton.Pressed += AddExpressionCueAtPlayhead;
        toolbar.AddChild(_addExpressionButton);

        _addPathButton = new Button
        {
            Text = Loc.T("timeline.add_path"),
            TooltipText = Loc.T("timeline.add_path_tooltip")
        };
        _addPathButton.Pressed += AddPathSplineAtPlayhead;
        toolbar.AddChild(_addPathButton);

        toolbar.AddChild(new VSeparator { CustomMinimumSize = new Vector2(2, 18) });

        _addMarkerButton = new Button
        {
            Text = Loc.T("timeline.add_marker"),
            TooltipText = Loc.T("timeline.add_marker_tooltip")
        };
        _addMarkerButton.Pressed += AddMarkerAtPlayhead;
        toolbar.AddChild(_addMarkerButton);

        _snapMarkersToggle = new Button
        {
            Text = Loc.T("timeline.snap_markers"),
            ToggleMode = true,
            ButtonPressed = true,
            TooltipText = Loc.T("timeline.snap_markers_tooltip")
        };
        _snapMarkersToggle.Toggled += enabled =>
        {
            if (_canvas is not null)
                _canvas.SnapToMarkers = enabled;
            UpdateSnapToggleVisual();
        };
        toolbar.AddChild(_snapMarkersToggle);
        UpdateSnapToggleVisual();

        toolbar.AddChild(new Label
        {
            Text = Loc.T("timeline.zoom"),
            VerticalAlignment = VerticalAlignment.Center,
            SizeFlagsVertical = SizeFlags.ShrinkCenter
        });
        _zoomSlider = new HSlider
        {
            MinValue = 30.0,
            MaxValue = 360.0,
            Step = 5.0,
            Value = _pixelsPerSecond,
            CustomMinimumSize = new Vector2(95, 0),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            TooltipText = Loc.T("timeline.zoom_tooltip")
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
        _addShotSubmenu.AddItem(Loc.T("timeline.shot_wide"), (int)DirectorShotPreset.EstablishingWide);
        _addShotSubmenu.AddItem(Loc.T("timeline.shot_medium"), (int)DirectorShotPreset.MediumTracking);
        _addShotSubmenu.AddItem(Loc.T("timeline.shot_ots"), (int)DirectorShotPreset.OverTheShoulder);
        _addShotSubmenu.AddItem(Loc.T("timeline.shot_portrait"), (int)DirectorShotPreset.CloseUpPortrait);
        _addShotSubmenu.AddItem(Loc.T("timeline.shot_orbit"), (int)DirectorShotPreset.HeroOrbit);
        _addShotSubmenu.AddItem(Loc.T("timeline.shot_dolly"), (int)DirectorShotPreset.DollyPath);
        _addShotSubmenu.AddSeparator();
        _addShotSubmenu.AddItem(Loc.T("timeline.shot_manual"), (int)DirectorShotPreset.ManualKeyframes);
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
            Title = Loc.T("context_menu.rename_dialog_title"),
            OkButtonText = Loc.T("context_menu.rename_ok"),
            Exclusive = true
        };
        var renameVBox = new VBoxContainer { CustomMinimumSize = new Vector2(320, 0) };
        _renameEdit = new LineEdit
        {
            PlaceholderText = Loc.T("context_menu.rename_placeholder"),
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
        _inspector.AddCharacterExpressionCueRequested += trackId => AddCharacterExpressionCueAtTime(trackId, _playbackTime);
        _inspector.AddCharacterRagdollSpanRequested += trackId => AddCharacterRagdollSpanAtTime(trackId, _playbackTime);
        _inspector.AddTransformCueRequested += (targetKind, targetId) => AddTransformCueAtTime(targetKind, targetId, _playbackTime);
        _inspector.AddPathSplineRequested += (ownerKind, ownerId) => AddPathSplineAtTime(ownerKind, ownerId, _playbackTime);
        _inspector.AddLightCueRequested += lightId => AddSceneLightCueAtTime(lightId, _playbackTime);
        _inspector.JumpToTimeRequested += t => ScrubRequested?.Invoke(t);
        _inspector.DetectBeatMarkersRequested += DetectBeatMarkersFromAudioClip;
        _inspector.SelectTimelineMarkerRequested += markerId =>
        {
            ApplySelection(new SequencerSelection(SequencerSelectionKind.TimelineMarker, ItemId: markerId));
            _canvas.QueueRedraw();
        };
        _inspector.RebakeSecondaryMotionRequested += trackId => RebakeSecondaryMotionRequested?.Invoke(trackId);
        _inspector.RebakeSoftTissueRequested += trackId => RebakeSoftTissueRequested?.Invoke(trackId);
        _inspector.RebakeRagdollRequested += trackId => RebakeRagdollRequested?.Invoke(trackId);
        _inspector.RebakeContactPhysicsRequested += () => RebakeContactPhysicsRequested?.Invoke();
        _inspector.ReloadCustomShadersRequested += () => ReloadCustomShadersRequested?.Invoke();
        _inspector.SelectionDeleted += () =>
        {
            ApplySelection(default);
        };
        _inspector.MultiSelectionChangedRequested += SetMultiSelection;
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
    public event Action? ImportLiquidCacheRequested;
    public event Action? ImportSceneryRequested;
    public event Action<bool>? CameraFollowChanged;
    public event Action<SequencerSelection>? SelectionChanged;
    public event Action<IReadOnlyList<SceneObjectRef>>? MultiSelectionChanged;
    public event Action<string>? RebakeSecondaryMotionRequested;
    public event Action<string>? RebakeSoftTissueRequested;
    public event Action<string>? RebakeRagdollRequested;
    public event Action? RebakeContactPhysicsRequested;
    public event Action? ReloadCustomShadersRequested;
    public event Action<string, bool>? StatusReported;

    public Func<IReadOnlyList<ContactImpactEvent>>? ContactImpactProvider
    {
        get => _canvas.ContactImpactProvider;
        set => _canvas.ContactImpactProvider = value;
    }

    public AudioWaveformProvider? WaveformProvider
    {
        get => _canvas.WaveformProvider;
        set
        {
            _canvas.WaveformProvider = value;
            _canvas.QueueRedraw();
        }
    }

    public bool SnapToMarkers
    {
        get => _canvas.SnapToMarkers;
        set
        {
            _canvas.SnapToMarkers = value;
            _snapMarkersToggle.SetPressedNoSignal(value);
            UpdateSnapToggleVisual();
        }
    }

    private void UpdateSnapToggleVisual()
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        if (_snapMarkersToggle.ButtonPressed)
        {
            _snapMarkersToggle.ThemeTypeVariation = WorkspaceThemeVariations.AccentButton;
            var snapIconColor = palette.IsHighContrast ? palette.TextPrimary : palette.TextOnAccent;
            _snapMarkersToggle.Icon = WorkspaceIcons.Get(WorkspaceIconKind.SnapGrid, snapIconColor, 13);
        }
        else
        {
            _snapMarkersToggle.ThemeTypeVariation = string.Empty;
            _snapMarkersToggle.Icon = WorkspaceIcons.Get(WorkspaceIconKind.SnapGrid, palette.TextSecondary, 13);
        }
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
        UpdateSnapToggleVisual();
        RebuildHeadersAndRows();
        _canvas.QueueRedraw();
    }

    public void QueueCanvasRedraw() => _canvas.QueueRedraw();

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
        _addLightMenu.Disabled = locked;
        _importSceneryButton.Disabled = locked;
        _addSyncGroupButton.Disabled = locked;
        _addRagdollButton.Disabled = locked;
        _addExpressionButton.Disabled = locked;
        _addPathButton.Disabled = locked;
        _addMarkerButton.Disabled = locked;
    }

    private readonly List<SceneObjectRef> _selectedObjects = [];

    public IReadOnlyList<SceneObjectRef> SelectedObjects => _selectedObjects;

    public static bool TryToSceneObjectRef(SequencerSelection selection, out SceneObjectRef objRef)
    {
        switch (selection.Kind)
        {
            case SequencerSelectionKind.CharacterTrack or SequencerSelectionKind.CharacterLayer
                when !string.IsNullOrWhiteSpace(selection.TrackId):
                objRef = new SceneObjectRef(SceneObjectKind.Character, selection.TrackId);
                return true;
            case SequencerSelectionKind.SceneProp when !string.IsNullOrWhiteSpace(selection.ItemId):
                objRef = new SceneObjectRef(SceneObjectKind.Prop, selection.ItemId);
                return true;
            case SequencerSelectionKind.SceneScenery when !string.IsNullOrWhiteSpace(selection.ItemId):
                objRef = new SceneObjectRef(SceneObjectKind.Scenery, selection.ItemId);
                return true;
            case SequencerSelectionKind.SceneLight when !string.IsNullOrWhiteSpace(selection.ItemId):
                objRef = new SceneObjectRef(SceneObjectKind.Light, selection.ItemId);
                return true;
            default:
                objRef = default;
                return false;
        }
    }

    public static SequencerSelection FromSceneObjectRef(SceneObjectRef objRef) => objRef.Kind switch
    {
        SceneObjectKind.Character => new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: objRef.ObjectId),
        SceneObjectKind.Prop => new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: objRef.ObjectId),
        SceneObjectKind.Scenery => new SequencerSelection(SequencerSelectionKind.SceneScenery, ItemId: objRef.ObjectId),
        SceneObjectKind.Light => new SequencerSelection(SequencerSelectionKind.SceneLight, ItemId: objRef.ObjectId),
        _ => default
    };

    public bool IsSceneObjectSelected(SceneObjectKind kind, string objectId)
    {
        if (string.IsNullOrWhiteSpace(objectId))
            return false;

        var target = new SceneObjectRef(kind, objectId);
        if (_selectedObjects.Contains(target))
            return true;

        return TryToSceneObjectRef(_selection, out var single) && single == target;
    }

    public void ToggleObjectInSelection(SequencerSelection selection)
    {
        if (_project is null)
            return;

        if (!TryToSceneObjectRef(selection, out var clicked))
        {
            SelectItem(selection);
            return;
        }

        // Seed existing single-selected top-level object if _selectedObjects was empty.
        if (_selectedObjects.Count == 0 && TryToSceneObjectRef(_selection, out var existing))
            _selectedObjects.Add(existing);

        var existingIdx = _selectedObjects.IndexOf(clicked);
        if (existingIdx >= 0)
            _selectedObjects.RemoveAt(existingIdx);
        else
            _selectedObjects.Add(clicked);

        SetMultiSelection([.. _selectedObjects]);
    }

    public void SetMultiSelection(IReadOnlyList<SceneObjectRef> objects)
    {
        if (_project is null)
            return;

        var filtered = BatchSceneObjectUpdater.FilterExisting(_project, objects ?? []);
        _selectedObjects.Clear();
        _selectedObjects.AddRange(filtered);

        if (_selectedObjects.Count == 0)
        {
            ApplySelection(default);
            RebuildHeadersAndRows();
            return;
        }

        if (_selectedObjects.Count == 1)
        {
            var singleSel = FromSceneObjectRef(_selectedObjects[0]);
            SelectItem(singleSel);
            return;
        }

        var last = _selectedObjects[^1];
        _selection = FromSceneObjectRef(last);
        if (last.Kind == SceneObjectKind.Character)
        {
            _activeCharacterTrackId = last.ObjectId;
            if (_project.TryGetCharacterTrack(last.ObjectId) is CharacterTrack ct)
                _activeLayerId = ct.EffectiveTimelines[0].LayerId;
        }

        _canvas.SetSelection(_selection);
        _inspector.BindMultiSelection(_project, _selection, _selectedObjects);
        RebuildHeadersAndRows();
        SelectionChanged?.Invoke(_selection);
        MultiSelectionChanged?.Invoke(_selectedObjects);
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
        _selectedObjects.Clear();
        if (TryToSceneObjectRef(selection, out var singleObj))
            _selectedObjects.Add(singleObj);

        _canvas.SetSelection(_selection);
        _inspector.Bind(_project, _selection);
        SelectionChanged?.Invoke(_selection);
        MultiSelectionChanged?.Invoke(_selectedObjects);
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
        if (_selectedObjects.Count >= 2)
        {
            _inspector.BindMultiSelection(_project, _selection, _selectedObjects);
            SelectionChanged?.Invoke(_selection);
            MultiSelectionChanged?.Invoke(_selectedObjects);
        }
        else
        {
            _inspector.Bind(_project, _selection);
            SelectionChanged?.Invoke(_selection);
            MultiSelectionChanged?.Invoke(_selectedObjects);
        }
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
            _selectedObjects.Clear();
            return;
        }

        if (_selectedObjects.Count > 0)
        {
            var surviving = BatchSceneObjectUpdater.FilterExisting(_project, _selectedObjects);
            _selectedObjects.Clear();
            _selectedObjects.AddRange(surviving);
            if (_selectedObjects.Count >= 2)
            {
                _selection = FromSceneObjectRef(_selectedObjects[^1]);
                return;
            }
            if (_selectedObjects.Count == 1)
            {
                _selection = FromSceneObjectRef(_selectedObjects[0]);
                return;
            }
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
            SequencerSelectionKind.CharacterExpressionCue =>
                _selection.TrackId is string etid && _selection.ItemId is string ecid &&
                _project.TryGetCharacterExpressionCue(etid, ecid) is not null,
            SequencerSelectionKind.CharacterRagdollSpan =>
                _selection.TrackId is string rtid && _selection.ItemId is string rsid &&
                _project.TryGetCharacterRagdollSpan(rtid, rsid) is not null,
            SequencerSelectionKind.TransformCue =>
                _selection.TrackId is string ttid && _selection.ItemId is string tcid &&
                _project.TryGetTransformCue(_selection.TargetKind, ttid, tcid) is not null,
            SequencerSelectionKind.PathSpline =>
                _selection.TrackId is string ptid && _selection.ItemId is string psid &&
                _project.TryGetPathSpline(
                    _selection.TargetKind == SceneTransformCueTargetKind.Prop
                        ? PathSplineOwnerKind.Prop
                        : PathSplineOwnerKind.Character,
                    ptid,
                    psid) is not null,
            SequencerSelectionKind.SceneProp =>
                _selection.ItemId is string pid && _project.TryGetProp(pid) is not null,
            SequencerSelectionKind.SceneScenery =>
                _selection.ItemId is string scid && _project.TryGetScenery(scid) is not null,
            SequencerSelectionKind.SceneLight =>
                _selection.ItemId is string lid && _project.TryGetLight(lid) is not null,
            SequencerSelectionKind.SceneLightCue =>
                _selection.TrackId is string ltid && _selection.ItemId is string lcid &&
                _project.TryGetLightCue(ltid, lcid) is not null,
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
            SequencerSelectionKind.TimelineMarker =>
                _selection.ItemId is string mid && _project.TryGetTimelineMarker(mid) is not null,
            _ => false
        };

        if (!valid && _activeCharacterTrackId is not null)
            _selection = new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: _activeCharacterTrackId);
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

    private enum SequencerRowKind
    {
        Character,
        CharacterGroupHeader,
        CharacterLayer,
        CharacterCues,
        CharacterExpressions,
        CharacterRagdoll,
        TransformCues,
        PathSplines,
        SyncGroup,
        SceneProp,
        SceneScenery,
        SceneLight,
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
        SceneLight? SceneLight = null,
        SceneTransformCueTargetKind TransformTargetKind = SceneTransformCueTargetKind.Character);
}
