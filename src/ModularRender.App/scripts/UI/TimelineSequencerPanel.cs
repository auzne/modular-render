using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using ModularRender.Core.Commands;
using ModularRender.Core.Compiler;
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
    private const float HeaderColumnWidth = 228f;

    private readonly CoreAnimationLibrary _library;
    private readonly CommandHistory _history;

    private readonly OptionButton _activeCharSelector;
    private readonly Button _addCharacterButton;
    private readonly MenuButton _addCameraShotMenu;
    private readonly CheckButton _cameraTrackToggle;
    private readonly Button _addEnvCueButton;
    private readonly Button _addAudioClipButton;
    private readonly HSlider _zoomSlider;
    private readonly Label _diagnosticsLabel;
    private readonly Label _rulerCornerTimeLabel;
    private readonly VBoxContainer _headersColumn;
    private readonly ScrollContainer _horizontalScroll;
    private readonly SequencerCanvas _canvas;
    private readonly SequencerInspectorPanel _inspector;

    private SceneProject? _project;
    private CompiledTimeline? _compiledTimeline;
    private string? _activeCharacterTrackId;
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
            Text = "Active Graph:",
            Modulate = new Color(0.84f, 0.92f, 1.0f)
        });

        _activeCharSelector = new OptionButton { CustomMinimumSize = new Vector2(130, 0) };
        _activeCharSelector.ItemSelected += idx =>
        {
            if (_suppressUiSignals || _project is null || idx < 0 || idx >= _project.CharacterTracks.Count)
                return;

            SelectActiveCharacter(_project.CharacterTracks[(int)idx].TrackId, selectInInspector: true);
        };
        toolbar.AddChild(_activeCharSelector);

        _addCharacterButton = new Button { Text = "+ Character" };
        _addCharacterButton.TooltipText = "Add a new humanoid character track with its own Scene Flow Graph";
        _addCharacterButton.Pressed += () => AddCharacterRequested?.Invoke();
        toolbar.AddChild(_addCharacterButton);

        toolbar.AddChild(new VSeparator());

        _addCameraShotMenu = new MenuButton
        {
            Text = "+ Director Shot",
            Flat = false
        };
        var shotPopup = _addCameraShotMenu.GetPopup();
        shotPopup.AddItem("Establishing Wide [Chest]", (int)DirectorShotPreset.EstablishingWide);
        shotPopup.AddItem("Medium Tracking [Chest]", (int)DirectorShotPreset.MediumTracking);
        shotPopup.AddItem("Over-the-Shoulder [Head]", (int)DirectorShotPreset.OverTheShoulder);
        shotPopup.AddItem("Close-Up Portrait [Head]", (int)DirectorShotPreset.CloseUpPortrait);
        shotPopup.AddItem("Hero Orbit [Chest]", (int)DirectorShotPreset.HeroOrbit);
        shotPopup.AddSeparator();
        shotPopup.AddItem("Manual Keyframed Shot", (int)DirectorShotPreset.ManualKeyframes);
        shotPopup.IdPressed += id => AddCameraShotAtPlayhead((DirectorShotPreset)id);
        toolbar.AddChild(_addCameraShotMenu);

        _cameraTrackToggle = new CheckButton
        {
            Text = "Cam Track",
            ButtonPressed = true,
            TooltipText = "Toggle Timeline Camera Track vs. Free Viewport Orbit (Shortcut: C)"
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
            Text = "+ Lookbook Cue",
            TooltipText = "Stamp a Lookbook lighting/style preset transition at the playhead"
        };
        _addEnvCueButton.Pressed += AddEnvironmentCueAtPlayhead;
        toolbar.AddChild(_addEnvCueButton);

        _addAudioClipButton = new Button
        {
            Text = "+ Audio Clip",
            TooltipText = "Place an audio metadata clip on the Audio track at the playhead"
        };
        _addAudioClipButton.Pressed += AddAudioClipAtPlayhead;
        toolbar.AddChild(_addAudioClipButton);

        toolbar.AddChild(new Label { Text = "Zoom:" });
        _zoomSlider = new HSlider
        {
            MinValue = 55.0,
            MaxValue = 250.0,
            Step = 5.0,
            Value = _pixelsPerSecond,
            CustomMinimumSize = new Vector2(95, 0)
        };
        toolbar.AddChild(_zoomSlider);

        _diagnosticsLabel = new Label
        {
            Text = "Ready",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalAlignment = HorizontalAlignment.Right,
            ClipText = true
        };
        toolbar.AddChild(_diagnosticsLabel);

        // 2. Sequencer Tracks + Right Inspector Split
        var mainSplit = new HSplitContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SplitOffsets = [1040]
        };
        outerVBox.AddChild(mainSplit);

        var verticalScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        mainSplit.AddChild(verticalScroll);

        var tracksHBox = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        tracksHBox.AddThemeConstantOverride("separation", 0);
        verticalScroll.AddChild(tracksHBox);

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
        _canvas.GraphNodeFocusRequested += (charTrackId, nodeId) =>
        {
            SelectActiveCharacter(charTrackId, selectInInspector: false);
            GraphNodeFocusRequested?.Invoke(charTrackId, nodeId);
        };
        _horizontalScroll.AddChild(_canvas);

        _zoomSlider.ValueChanged += val =>
        {
            _pixelsPerSecond = (float)val;
            _canvas.SetZoom(_pixelsPerSecond);
        };

        _inspector = new SequencerInspectorPanel(
            _history,
            captureViewportCamera,
            () => _playbackTime);
        _inspector.SelectionDeleted += () =>
        {
            _selection = default;
            _canvas.SetSelection(_selection);
            _inspector.Bind(_project, _selection);
        };
        mainSplit.AddChild(_inspector);
    }

    public event Action<float>? ScrubRequested;
    public event Action<string>? ActiveCharacterChanged;
    public event Action<string, string>? GraphNodeFocusRequested;
    public event Action? AddCharacterRequested;
    public event Action<bool>? CameraFollowChanged;

    public string? ActiveCharacterTrackId => _activeCharacterTrackId;

    public void SetCameraFollowToggleVisual(bool followingCameraTrack)
    {
        _suppressUiSignals = true;
        _cameraTrackToggle.ButtonPressed = followingCameraTrack;
        _suppressUiSignals = false;
    }

    public void BindTimeline(
        SceneProject project,
        CompiledTimeline compiled,
        string? activeCharacterTrackId)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(compiled);

        _project = project;
        _compiledTimeline = compiled;

        if (activeCharacterTrackId is not null && project.TryGetCharacterTrack(activeCharacterTrackId) is not null)
            _activeCharacterTrackId = activeCharacterTrackId;
        else
            _activeCharacterTrackId = project.CharacterTracks.FirstOrDefault()?.TrackId;

        ValidateSelection();
        RebuildHeadersAndRows();
        UpdateDiagnosticsBanner(compiled);
        _inspector.Bind(_project, _selection);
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
        if (_project is null || _project.TryGetCharacterTrack(trackId) is null)
            return;

        var changed = !string.Equals(_activeCharacterTrackId, trackId, StringComparison.Ordinal);
        _activeCharacterTrackId = trackId;

        if (selectInInspector)
        {
            _selection = new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: trackId);
            _canvas.SetSelection(_selection);
            _inspector.Bind(_project, _selection);
        }

        RebuildHeadersAndRows();

        if (changed)
            ActiveCharacterChanged?.Invoke(trackId);
    }

    private void OnCanvasSelectionRequested(SequencerSelection selection)
    {
        _selection = selection;
        if (selection.Kind == SequencerSelectionKind.CharacterTrack && selection.TrackId is string charId)
            SelectActiveCharacter(charId, selectInInspector: true);
        else
        {
            _canvas.SetSelection(_selection);
            _inspector.Bind(_project, _selection);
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
            SequencerSelectionKind.CameraShot =>
                _selection.ItemId is string sid && _project.CameraTrack.Shots.Any(s => string.Equals(s.ShotId, sid, StringComparison.Ordinal)),
            SequencerSelectionKind.EnvironmentDefault => true,
            SequencerSelectionKind.EnvironmentCue =>
                _selection.ItemId is string cid && _project.EnvironmentTrack.Cues.Any(c => string.Equals(c.CueId, cid, StringComparison.Ordinal)),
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
            for (var i = 0; i < _project.CharacterTracks.Count; i++)
            {
                var ct = _project.CharacterTracks[i];
                _activeCharSelector.AddItem(ct.DisplayName);
                if (string.Equals(ct.TrackId, _activeCharacterTrackId, StringComparison.Ordinal))
                    _activeCharSelector.Selected = i;
            }

            _cameraTrackToggle.ButtonPressed = _project.CameraTrack.Enabled;
        }
        finally
        {
            _suppressUiSignals = false;
        }

        // Detach reusable corner time label before clearing header rows.
        if (_rulerCornerTimeLabel.GetParent() is Node parent)
            parent.RemoveChild(_rulerCornerTimeLabel);

        foreach (var child in _headersColumn.GetChildren())
        {
            _headersColumn.RemoveChild(child);
            child.QueueFree();
        }

        // Row 0: Ruler corner header
        var cornerCell = CreateHeaderCell(RulerHeight, new Color(0.13f, 0.15f, 0.18f));
        cornerCell.AddChild(_rulerCornerTimeLabel);
        _headersColumn.AddChild(cornerCell);

        var rows = new List<SequencerRowDescriptor>();

        // Character Track Rows
        foreach (var compiledChar in _compiledTimeline.CharacterTracks)
        {
            var ct = compiledChar.Track;
            var isActive = string.Equals(ct.TrackId, _activeCharacterTrackId, StringComparison.Ordinal);
            var bg = isActive ? new Color(0.18f, 0.28f, 0.38f) : new Color(0.15f, 0.17f, 0.20f);

            var cell = CreateHeaderCell(TrackRowHeight, bg);
            var rowBox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            cell.AddChild(rowBox);

            var selectBtn = new Button
            {
                Text = isActive ? $"* {ct.DisplayName}" : ct.DisplayName,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Alignment = HorizontalAlignment.Left,
                ClipText = true,
                Flat = !isActive,
                TooltipText = $"Edit '{ct.DisplayName}' in Scene Flow Graph (Start +{ct.StartOffsetSeconds:0.00}s)"
            };
            var capturedId = ct.TrackId;
            selectBtn.Pressed += () => SelectActiveCharacter(capturedId, selectInInspector: true);
            rowBox.AddChild(selectBtn);

            var visBtn = new Button
            {
                Text = ct.Visible ? "V" : "-",
                TooltipText = "Toggle visibility",
                CustomMinimumSize = new Vector2(26, 0)
            };
            visBtn.Pressed += () =>
            {
                if (_project?.TryGetCharacterTrack(capturedId) is CharacterTrack cur)
                    _history.Execute(new UpdateCharacterTrackCommand(_project, cur with { Visible = !cur.Visible }), allowMerge: false);
            };
            rowBox.AddChild(visBtn);

            _headersColumn.AddChild(cell);
            rows.Add(new SequencerRowDescriptor(SequencerRowKind.Character, ct.TrackId, CompiledCharacter: compiledChar));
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
                _selection = new SequencerSelection(SequencerSelectionKind.EnvironmentDefault);
                _canvas.SetSelection(_selection);
                _inspector.Bind(_project, _selection);
            };
            rowBox.AddChild(envBtn);
            _headersColumn.AddChild(envCell);
            rows.Add(new SequencerRowDescriptor(SequencerRowKind.Environment, _project.EnvironmentTrack.TrackId));
        }

        // Audio Track Rows
        foreach (var audioTrack in _project.AudioTracks)
        {
            var audCell = CreateHeaderCell(TrackRowHeight, new Color(0.14f, 0.19f, 0.18f));
            var rowBox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            audCell.AddChild(rowBox);

            rowBox.AddChild(new Label
            {
                Text = $"Audio: {audioTrack.Name}",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                Modulate = new Color(0.64f, 0.94f, 0.86f),
                ClipText = true
            });

            var capturedTrackId = audioTrack.TrackId;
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

        _canvas.BindData(_project, _compiledTimeline, rows, _activeCharacterTrackId, _selection, _pixelsPerSecond, _playbackTime);
    }

    private void AddCameraShotAtPlayhead(DirectorShotPreset preset)
    {
        if (_project is null)
            return;

        var startTime = MathF.Round(_playbackTime, 2);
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

    private void AddEnvironmentCueAtPlayhead()
    {
        if (_project is null)
            return;

        var cueId = AllocateId("cue");
        var cue = new EnvironmentCue
        {
            CueId = cueId,
            StartTime = MathF.Round(_playbackTime, 2),
            TransitionDurationSeconds = 0.4f,
            Preset = _project.EnvironmentTrack.DefaultPreset
        };

        _history.Execute(new AddEnvironmentCueCommand(_project, cue), allowMerge: false);
        _selection = new SequencerSelection(SequencerSelectionKind.EnvironmentCue, ItemId: cueId);
        _canvas.SetSelection(_selection);
        _inspector.Bind(_project, _selection);
    }

    private void AddAudioClipAtPlayhead()
    {
        if (_project is null)
            return;

        var targetTrack = _project.AudioTracks.FirstOrDefault();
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
            StartTime = MathF.Round(_playbackTime, 2),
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

    private void UpdateDiagnosticsBanner(CompiledTimeline compiled)
    {
        if (compiled.Diagnostics.Count == 0)
        {
            _diagnosticsLabel.Text = $"Timeline OK ({compiled.CharacterTracks.Count} actor(s), {compiled.CameraTrack.Shots.Count} shot(s), {compiled.TotalDuration:0.00}s)";
            _diagnosticsLabel.Modulate = new Color(0.56f, 0.88f, 0.70f);
            return;
        }

        _diagnosticsLabel.Text = string.Join(
            " | ",
            compiled.Diagnostics.Take(2).Select(d => $"[{d.Severity}:{d.Code}] {d.Message}"));
        _diagnosticsLabel.Modulate = compiled.HasErrors
            ? new Color(0.98f, 0.48f, 0.48f)
            : new Color(0.96f, 0.82f, 0.42f);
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

    private enum SequencerRowKind
    {
        Character,
        Camera,
        Environment,
        Audio
    }

    private sealed record SequencerRowDescriptor(
        SequencerRowKind Kind,
        string TrackId,
        CompiledCharacterTrack? CompiledCharacter = null,
        AudioTrack? AudioTrack = null);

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
        private SequencerSelection _selection;
        private float _pixelsPerSecond = 115f;
        private float _playheadTime;

        private DragOperation _dragOp;

        public SequencerCanvas(CoreAnimationLibrary library, CommandHistory history)
        {
            _library = library;
            _history = history;
            MouseFilter = MouseFilterEnum.Stop;
            ClipContents = true;
        }

        public event Action<float>? ScrubRequested;
        public event Action<SequencerSelection>? SelectionRequested;
        public event Action<string, string>? GraphNodeFocusRequested;

        public void BindData(
            SceneProject project,
            CompiledTimeline compiled,
            IReadOnlyList<SequencerRowDescriptor> rows,
            string? activeCharTrackId,
            SequencerSelection selection,
            float pixelsPerSecond,
            float playheadTime)
        {
            _project = project;
            _compiled = compiled;
            _rows = rows;
            _activeCharTrackId = activeCharTrackId;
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

        public override void _GuiInput(InputEvent @event)
        {
            if (_project is null || _compiled is null)
                return;

            switch (@event)
            {
                case InputEventMouseButton { ButtonIndex: MouseButton.Left } mb:
                    if (mb.Pressed)
                        BeginLeftClick(mb.Position);
                    else
                        _dragOp = default;
                    AcceptEvent();
                    break;

                case InputEventMouseMotion mm when _dragOp.Mode != DragMode.None:
                    ContinueDrag(mm.Position);
                    AcceptEvent();
                    break;
            }
        }

        private void BeginLeftClick(Vector2 pos)
        {
            if (_project is null || _compiled is null)
                return;

            var clickedTime = MathF.Max(0f, pos.X / _pixelsPerSecond);

            // Clicking inside Time Ruler scrubs immediately.
            if (pos.Y <= RulerHeight)
            {
                _dragOp = new DragOperation(DragMode.ScrubRuler, string.Empty, string.Empty, pos.X, clickedTime, 0f);
                ScrubRequested?.Invoke(clickedTime);
                return;
            }

            var rowIdx = (int)MathF.Floor((pos.Y - RulerHeight) / TrackRowHeight);
            if (rowIdx < 0 || rowIdx >= _rows.Count)
            {
                _dragOp = new DragOperation(DragMode.ScrubRuler, string.Empty, string.Empty, pos.X, clickedTime, 0f);
                ScrubRequested?.Invoke(clickedTime);
                return;
            }

            var row = _rows[rowIdx];
            switch (row.Kind)
            {
                case SequencerRowKind.Character when row.CompiledCharacter is CompiledCharacterTrack cct:
                    HandleCharacterLaneClick(cct, pos.X, clickedTime);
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

        private void HandleCharacterLaneClick(CompiledCharacterTrack cct, float mouseX, float clickedTime)
        {
            var offsetPx = cct.Track.StartOffsetSeconds * _pixelsPerSecond;
            var endPx = cct.EndTime * _pixelsPerSecond;

            // Grabbing within 10px of start edge drags StartOffsetSeconds!
            if (MathF.Abs(mouseX - offsetPx) <= 10f)
            {
                SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: cct.Track.TrackId));
                _dragOp = new DragOperation(
                    DragMode.MoveCharacterOffset,
                    cct.Track.TrackId,
                    string.Empty,
                    mouseX,
                    cct.Track.StartOffsetSeconds,
                    0f);
                return;
            }

            // Clicking inside a compiled segment selects the character + highlights its SceneFlowNode + scrubs!
            if (mouseX >= offsetPx && mouseX <= endPx)
            {
                var localTime = clickedTime - cct.Track.StartOffsetSeconds;
                var hitSeg = cct.CompiledGraphTrack.Segments.LastOrDefault(
                    s => localTime >= s.StartTime && localTime <= s.EndTime);

                SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: cct.Track.TrackId));
                if (hitSeg is not null && !hitSeg.IsBridgeSegment)
                    GraphNodeFocusRequested?.Invoke(cct.Track.TrackId, hitSeg.SourceNodeId);

                ScrubRequested?.Invoke(clickedTime);
                return;
            }

            SelectionRequested?.Invoke(new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: cct.Track.TrackId));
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
                    _dragOp = new DragOperation(DragMode.ResizeCameraShot, string.Empty, hitShot.ShotId, mouseX, hitShot.StartTime, hitShot.DurationSeconds);
                }
                else
                {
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
                    _dragOp = new DragOperation(DragMode.ResizeAudioClip, track.TrackId, hitClip.ClipId, mouseX, hitClip.StartTime, hitClip.DurationSeconds);
                else
                    _dragOp = new DragOperation(DragMode.MoveAudioClip, track.TrackId, hitClip.ClipId, mouseX, hitClip.StartTime, hitClip.DurationSeconds);
                return;
            }

            ScrubRequested?.Invoke(clickedTime);
        }

        private void ContinueDrag(Vector2 pos)
        {
            if (_project is null)
                return;

            var deltaSeconds = (pos.X - _dragOp.StartMouseX) / _pixelsPerSecond;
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
            for (var r = 0; r < _rows.Count; r++)
            {
                var yTop = RulerHeight + (r * TrackRowHeight);
                var row = _rows[r];

                var isActiveChar = row.Kind == SequencerRowKind.Character &&
                                   string.Equals(row.TrackId, _activeCharTrackId, StringComparison.Ordinal);
                if (isActiveChar)
                    DrawRect(new Rect2(0, yTop, size.X, TrackRowHeight), new Color(0.18f, 0.28f, 0.38f, 0.35f));

                DrawLine(new Vector2(0, yTop + TrackRowHeight), new Vector2(size.X, yTop + TrackRowHeight), new Color(0.22f, 0.25f, 0.30f), 1f);

                switch (row.Kind)
                {
                    case SequencerRowKind.Character when row.CompiledCharacter is CompiledCharacterTrack cct:
                        DrawCharacterLane(font, cct, yTop);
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

        private void DrawCharacterLane(Font? font, CompiledCharacterTrack cct, float yTop)
        {
            var offset = cct.Track.StartOffsetSeconds;
            var offsetPx = offset * _pixelsPerSecond;

            // Start-offset drag handle bar
            DrawRect(new Rect2(offsetPx - 2f, yTop + 4f, 4f, TrackRowHeight - 8f), new Color(0.95f, 0.85f, 0.45f));

            var segments = cct.CompiledGraphTrack.Segments;
            for (var i = 0; i < segments.Count; i++)
            {
                var seg = segments[i];
                var x0 = (offset + seg.StartTime) * _pixelsPerSecond;
                var w = MathF.Max(4f, seg.Duration * _pixelsPerSecond);
                var rect = new Rect2(x0, yTop + 4f, w, TrackRowHeight - 8f);

                var fill = GetSegmentFillColor(seg, cct.Track.Muted || !cct.Track.Visible);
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
                    DrawString(
                        font,
                        new Vector2(x0 + 5f, yTop + 24f),
                        $"{tag}{name}",
                        HorizontalAlignment.Left,
                        w - 8f,
                        12,
                        new Color(0.96f, 0.98f, 1.0f));
                }
            }

            // Crossfade windows highlighted along top edge
            foreach (var fade in cct.CompiledGraphTrack.Crossfades)
            {
                var fx0 = (offset + fade.StartTime) * _pixelsPerSecond;
                var fw = MathF.Max(2f, fade.Duration * _pixelsPerSecond);
                DrawRect(new Rect2(fx0, yTop + 4f, fw, 5f), new Color(1.0f, 0.94f, 0.45f, 0.85f));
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
            MoveCameraShot,
            ResizeCameraShot,
            MoveEnvironmentCue,
            MoveAudioClip,
            ResizeAudioClip
        }

        private readonly record struct DragOperation(
            DragMode Mode,
            string TrackId,
            string ItemId,
            float StartMouseX,
            float InitialStart,
            float InitialDuration);
    }
}
