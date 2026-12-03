using System;
using System.Linq;
using Godot;
using ModularRender.App.Rigging;
using ModularRender.App.UI;
using ModularRender.App.Viewport;
using ModularRender.Core.Animations;
using ModularRender.Core.Compiler;
using ModularRender.Core.Graph;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;
using CoreAnimationLibrary = ModularRender.Core.Packs.AnimationLibrary;

namespace ModularRender.App;

public partial class MainWorkspace : Control
{
    private readonly GltfHumanoidRigAdapter _rigAdapter = new();
    private readonly CoreAnimationLibrary _animationLibrary = new();
    private readonly MultiPackAssetResolver _assetResolver = new();

    private OrbitCameraRig? _orbitCamera;
    private AnimationGraphController? _graphController;
    private CompatibilityMapPanel? _compatibilityPanel;
    private NodeInspectorPanel? _inspectorPanel;
    private CompiledTrackPlayer? _trackPlayer;

    private Button? _undoButton;
    private Button? _redoButton;
    private Label? _statusLabel;
    private Button? _playPauseButton;
    private CheckBox? _loopCheck;
    private HSlider? _scrubSlider;
    private Label? _timeLabel;
    private Label? _activeSegmentLabel;
    private HBoxContainer? _compiledStripContainer;
    private Label? _diagnosticsLabel;

    private float _playbackTime;
    private bool _isPlaying = true;
    private bool _loopPlayback = true;
    private bool _suppressScrubSignal;

    public override void _Ready()
    {
        var appVersion = ProjectSettings.GetSetting("application/config/version", "0.2.0").AsString();
        GD.Print($"Modular Render v{appVersion} initialized (ModularAnimation schema v{ModularAnimation.CurrentSchemaVersion}).");

        InitializeWorkspace(appVersion);
    }

    public override void _Process(double delta)
    {
        if (!_isPlaying || _trackPlayer?.CurrentTrack is not { TotalDuration: > 0f } track)
            return;

        _playbackTime += (float)delta;
        if (_playbackTime > track.TotalDuration)
        {
            if (_loopPlayback)
            {
                _playbackTime %= track.TotalDuration;
            }
            else
            {
                _playbackTime = track.TotalDuration;
                _isPlaying = false;
                UpdateTransportUi();
            }
        }

        ApplyPlaybackTime(_playbackTime);
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey { Pressed: true, Echo: false } keyEvent)
            return;

        if (keyEvent.IsCommandOrControlPressed())
        {
            if (keyEvent.Keycode == Key.Z && keyEvent.ShiftPressed)
            {
                _graphController?.Redo();
                GetViewport().SetInputAsHandled();
                return;
            }

            if (keyEvent.Keycode == Key.Z)
            {
                _graphController?.Undo();
                GetViewport().SetInputAsHandled();
                return;
            }

            if (keyEvent.Keycode == Key.Y)
            {
                _graphController?.Redo();
                GetViewport().SetInputAsHandled();
                return;
            }
        }

        if (keyEvent.Keycode == Key.Space && GetViewport().GuiGetFocusOwner() is not (LineEdit or TextEdit))
        {
            TogglePlayPause();
            GetViewport().SetInputAsHandled();
        }
    }

    private void InitializeWorkspace(string appVersion)
    {
        var topBar = GetNode<PanelContainer>("RootVBox/TopBar");
        var topHSplit = GetNode<HSplitContainer>("RootVBox/MainVSplit/TopHSplit");
        var viewportPanel = GetNode<PanelContainer>("RootVBox/MainVSplit/TopHSplit/ViewportPanel");
        var viewportContainer = GetNode<SubViewportContainer>("RootVBox/MainVSplit/TopHSplit/ViewportPanel/ViewportContainer");
        var sceneViewport = GetNode<SubViewport>("RootVBox/MainVSplit/TopHSplit/ViewportPanel/ViewportContainer/SceneViewport");
        var camera = GetNode<Camera3D>("RootVBox/MainVSplit/TopHSplit/ViewportPanel/ViewportContainer/SceneViewport/Camera3D");
        var nodeGraph = GetNode<GraphEdit>("RootVBox/MainVSplit/TopHSplit/NodeGraph");
        var timelinePanel = GetNode<PanelContainer>("RootVBox/MainVSplit/TimelinePanel");

        // 1. Setup 3D Orbit Camera on ViewportContainer
        _orbitCamera = new OrbitCameraRig(camera);
        viewportContainer.FocusMode = FocusModeEnum.Click;
        viewportContainer.GuiInput += @event => _orbitCamera.HandleViewportGuiInput(@event);

        // 2. Wrap ViewportContainer + Transport Bar inside ViewportPanel
        viewportPanel.RemoveChild(viewportContainer);
        var viewportVBox = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        viewportPanel.AddChild(viewportVBox);
        viewportContainer.SizeFlagsVertical = SizeFlags.ExpandFill;
        viewportContainer.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        viewportVBox.AddChild(viewportContainer);
        viewportVBox.AddChild(BuildTransportBar());

        // 3. Build Top Toolbar
        BuildTopToolbar(topBar, appVersion);

        // 4. Build Compiled Track Preview Dock inside TimelinePanel
        BuildTimelinePreviewDock(timelinePanel);

        // 5. Load Built-in Starter Humanoid Pack + Character Rig
        var starterPackDir = BuiltinPackLocator.FindStarterPackDirectory();
        var humanoidPath = BuiltinPackLocator.FindStarterHumanoidPath();
        if (starterPackDir is null || humanoidPath is null)
        {
            SetStatus("Starter humanoid pack not found.", isError: true);
            GD.PushWarning("Starter humanoid pack not found; skipping default character preview.");
            return;
        }

        var loadResult = AnimationPackLoader.LoadFromDirectory(starterPackDir);
        if (!loadResult.IsSuccess || loadResult.Manifest is null)
        {
            var err = $"Failed to load starter pack: {string.Join("; ", loadResult.Errors)}";
            SetStatus(err, isError: true);
            GD.PushError(err);
            return;
        }

        _animationLibrary.RegisterPack(loadResult.Manifest);
        _assetResolver.RegisterDirectoryPack(loadResult.Manifest.PackId, starterPackDir);
        var compatibilityGraph = CompatibilityGraph.Build(_animationLibrary);

        var loadedRig = _rigAdapter.LoadCharacter(humanoidPath);
        sceneViewport.AddChild(loadedRig.RootNode);

        GD.Print(
            $"Loaded character '{loadedRig.BoneMapping.CharacterName}' via {_rigAdapter.FormatName}: " +
            $"{loadedRig.BoneMapping.MappedBones.Count}/{loadedRig.BoneMapping.AllSkeletonBones.Count} bones mapped " +
            $"(valid humanoid: {loadedRig.BoneMapping.IsValidHumanoid}).");

        // 6. Setup Graph Controller, Compatibility Map Spawner, and Node Inspector around GraphEdit
        var clipProvider = new GltfClipMetadataProvider(_rigAdapter, _assetResolver);
        _graphController = new AnimationGraphController(nodeGraph, _animationLibrary, compatibilityGraph, clipProvider);
        _trackPlayer = new CompiledTrackPlayer(loadedRig, _rigAdapter, _assetResolver);

        topHSplit.RemoveChild(nodeGraph);
        var editorOuterSplit = new HSplitContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SplitOffsets = [265]
        };
        topHSplit.AddChild(editorOuterSplit);

        _compatibilityPanel = new CompatibilityMapPanel(_animationLibrary, compatibilityGraph, _graphController);
        editorOuterSplit.AddChild(_compatibilityPanel);

        var graphAndInspectorSplit = new HSplitContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SplitOffsets = [520]
        };
        editorOuterSplit.AddChild(graphAndInspectorSplit);

        nodeGraph.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        nodeGraph.SizeFlagsVertical = SizeFlags.ExpandFill;
        graphAndInspectorSplit.AddChild(nodeGraph);

        _inspectorPanel = new NodeInspectorPanel(_animationLibrary, _graphController);
        graphAndInspectorSplit.AddChild(_inspectorPanel);

        _graphController.TrackCompiled += OnTrackCompiled;
        _graphController.History.HistoryChanged += (_, _) => UpdateUndoRedoButtons();

        // 7. Load initial starter demo graph
        _graphController.LoadGraph(CreateStarterDemoGraph());
        UpdateUndoRedoButtons();
    }

    private void BuildTopToolbar(PanelContainer topBar, string appVersion)
    {
        foreach (var child in topBar.GetChildren())
        {
            topBar.RemoveChild(child);
            child.QueueFree();
        }

        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        topBar.AddChild(row);

        row.AddChild(new Label
        {
            Text = $"Modular Render v{appVersion}  |",
            Modulate = new Color(0.90f, 0.96f, 1.0f)
        });

        _undoButton = new Button { Text = "Undo", Disabled = true };
        _undoButton.Pressed += () => _graphController?.Undo();
        row.AddChild(_undoButton);

        _redoButton = new Button { Text = "Redo", Disabled = true };
        _redoButton.Pressed += () => _graphController?.Redo();
        row.AddChild(_redoButton);

        var resetDemoBtn = new Button { Text = "Reset Demo" };
        resetDemoBtn.Pressed += () => _graphController?.LoadGraph(CreateStarterDemoGraph());
        row.AddChild(resetDemoBtn);

        var toggleMapBtn = new Button { Text = "Toggle Map" };
        toggleMapBtn.Pressed += () =>
        {
            if (_compatibilityPanel is not null)
                _compatibilityPanel.Visible = !_compatibilityPanel.Visible;
        };
        row.AddChild(toggleMapBtn);

        var rootMotionCheck = new CheckBox
        {
            Text = "Root Motion Preview",
            ButtonPressed = true
        };
        rootMotionCheck.Toggled += enabled =>
        {
            if (_trackPlayer is not null)
            {
                _trackPlayer.EnableRootMotionPreview = enabled;
                ApplyPlaybackTime(_playbackTime);
            }
        };
        row.AddChild(rootMotionCheck);

        var resetCamBtn = new Button { Text = "Reset View (F)" };
        resetCamBtn.Pressed += () => _orbitCamera?.ResetView();
        row.AddChild(resetCamBtn);

        _statusLabel = new Label
        {
            Text = "Initializing...",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalAlignment = HorizontalAlignment.Right,
            ClipText = true
        };
        row.AddChild(_statusLabel);
    }

    private Control BuildTransportBar()
    {
        var panel = new PanelContainer();
        var vbox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        panel.AddChild(vbox);

        var controlsRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        vbox.AddChild(controlsRow);

        _playPauseButton = new Button { Text = "Pause" };
        _playPauseButton.Pressed += TogglePlayPause;
        controlsRow.AddChild(_playPauseButton);

        var restartBtn = new Button { Text = "|<" };
        restartBtn.TooltipText = "Restart playback at 0.00s";
        restartBtn.Pressed += () =>
        {
            _playbackTime = 0f;
            ApplyPlaybackTime(0f);
        };
        controlsRow.AddChild(restartBtn);

        _loopCheck = new CheckBox { Text = "Loop", ButtonPressed = _loopPlayback };
        _loopCheck.Toggled += enabled => _loopPlayback = enabled;
        controlsRow.AddChild(_loopCheck);

        _scrubSlider = new HSlider
        {
            MinValue = 0.0,
            MaxValue = 1.0,
            Step = 0.01,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _scrubSlider.ValueChanged += value =>
        {
            if (_suppressScrubSignal)
                return;

            _playbackTime = (float)value;
            ApplyPlaybackTime(_playbackTime);
        };
        controlsRow.AddChild(_scrubSlider);

        _timeLabel = new Label { Text = "0.00s / 0.00s", CustomMinimumSize = new Vector2(105, 0) };
        controlsRow.AddChild(_timeLabel);

        _activeSegmentLabel = new Label
        {
            Text = "Ready",
            Modulate = new Color(0.75f, 0.86f, 0.94f),
            ClipText = true
        };
        vbox.AddChild(_activeSegmentLabel);

        return panel;
    }

    private void BuildTimelinePreviewDock(PanelContainer timelinePanel)
    {
        foreach (var child in timelinePanel.GetChildren())
        {
            timelinePanel.RemoveChild(child);
            child.QueueFree();
        }

        var vbox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        timelinePanel.AddChild(vbox);

        vbox.AddChild(new Label
        {
            Text = "Compiled Track Preview (Click any segment to scrub | Full Multi-Track Timeline in Phase 2)",
            Modulate = new Color(0.84f, 0.90f, 0.96f)
        });

        _compiledStripContainer = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 52)
        };
        vbox.AddChild(_compiledStripContainer);

        _diagnosticsLabel = new Label
        {
            Text = "Diagnostics: none",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = new Color(0.74f, 0.80f, 0.86f)
        };
        vbox.AddChild(_diagnosticsLabel);
    }

    private void OnTrackCompiled(CompiledTrack track)
    {
        if (track.HasErrors)
        {
            var firstError = track.Diagnostics.FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);
            SetStatus($"Compile Error: {firstError?.Message ?? "Invalid graph"}", isError: true);
            _trackPlayer?.SetTrack(null);
            RebuildCompiledStrip(track);
            return;
        }

        _trackPlayer?.SetTrack(track);
        _playbackTime = track.TotalDuration > 0f
            ? Mathf.Clamp(_playbackTime, 0f, track.TotalDuration)
            : 0f;

        if (_scrubSlider is not null)
        {
            _suppressScrubSignal = true;
            _scrubSlider.MaxValue = Math.Max(0.01, track.TotalDuration);
            _scrubSlider.Value = _playbackTime;
            _suppressScrubSignal = false;
        }

        SetStatus(
            $"Compiled: {track.Segments.Count} seg, {track.Crossfades.Count} fade(s), " +
            $"{track.ResolvedBridges.Count} bridge(s), {track.TotalDuration:0.00}s",
            isError: false);

        RebuildCompiledStrip(track);
        ApplyPlaybackTime(_playbackTime);

        GD.Print(
            $"SceneFlowGraph compiled: {track.Segments.Count} segments, {track.Crossfades.Count} crossfades, " +
            $"{track.ResolvedBridges.Count} auto-bridge(s), duration={track.TotalDuration:0.00}s.");
    }

    private void RebuildCompiledStrip(CompiledTrack track)
    {
        if (_compiledStripContainer is null || _diagnosticsLabel is null)
            return;

        foreach (var child in _compiledStripContainer.GetChildren())
        {
            _compiledStripContainer.RemoveChild(child);
            child.QueueFree();
        }

        if (track.Segments.Count == 0)
        {
            _compiledStripContainer.AddChild(new Label
            {
                Text = track.HasErrors ? "Fix graph errors to compile track." : "Add animation nodes to build a track.",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        else
        {
            foreach (var seg in track.Segments)
            {
                var shortName = _animationLibrary.TryGetAnimation(seg.AnimationId, out var anim) && anim is not null
                    ? anim.EffectiveDisplayName
                    : seg.AnimationId;

                var roleTag = seg.Role switch
                {
                    ClipRole.Enter => "Enter",
                    ClipRole.Exit => "Exit",
                    ClipRole.ReversedEnterExit => "RevExit",
                    _ => seg.IsBridgeSegment ? "Bridge" : "Main"
                };

                var segBtn = new Button
                {
                    Text = $"{shortName}\n[{roleTag} {seg.Duration:0.00}s]",
                    TooltipText = $"{seg.AnimationId} ({roleTag})\n{seg.StartTime:0.00}s -> {seg.EndTime:0.00}s | speed={seg.Speed:0.00}x | mirror={seg.Mirror}",
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    SizeFlagsStretchRatio = MathF.Max(0.15f, seg.Duration),
                    ClipText = true,
                    Modulate = GetSegmentTint(seg)
                };

                var targetTime = seg.StartTime;
                segBtn.Pressed += () =>
                {
                    _playbackTime = targetTime;
                    ApplyPlaybackTime(targetTime);
                };
                _compiledStripContainer.AddChild(segBtn);
            }
        }

        if (track.Diagnostics.Count == 0)
        {
            _diagnosticsLabel.Text = "Diagnostics: OK (0 warnings, 0 errors)";
            _diagnosticsLabel.Modulate = new Color(0.55f, 0.86f, 0.68f);
        }
        else
        {
            _diagnosticsLabel.Text = string.Join(
                "  |  ",
                track.Diagnostics.Take(3).Select(d => $"[{d.Severity}:{d.Code}] {d.Message}"));
            _diagnosticsLabel.Modulate = track.HasErrors
                ? new Color(0.98f, 0.48f, 0.48f)
                : new Color(0.96f, 0.82f, 0.42f);
        }
    }

    private void ApplyPlaybackTime(float timeSeconds)
    {
        var track = _trackPlayer?.CurrentTrack;
        var sample = _trackPlayer?.ApplyTime(timeSeconds);

        if (_scrubSlider is not null)
        {
            _suppressScrubSignal = true;
            _scrubSlider.Value = timeSeconds;
            _suppressScrubSignal = false;
        }

        if (_timeLabel is not null)
        {
            var total = track?.TotalDuration ?? 0f;
            _timeLabel.Text = $"{timeSeconds:0.00}s / {total:0.00}s";
        }

        if (_activeSegmentLabel is not null)
        {
            if (sample?.Primary is null)
            {
                _activeSegmentLabel.Text = "No active segment";
            }
            else if (sample.Secondary is not null)
            {
                _activeSegmentLabel.Text =
                    $"Crossfade ({sample.BlendWeight * 100f:0}%): " +
                    $"{sample.Primary.Segment.Clip.Clip} [{sample.Primary.Segment.Role}] -> " +
                    $"{sample.Secondary.Segment.Clip.Clip} [{sample.Secondary.Segment.Role}]";
            }
            else
            {
                var seg = sample.Primary.Segment;
                var mirrorTag = seg.Mirror ? " [Mirror]" : string.Empty;
                _activeSegmentLabel.Text =
                    $"Active: {seg.Clip.Clip} [{seg.Role}{mirrorTag}] " +
                    $"(clip {sample.Primary.LocalClipTimeSeconds:0.00}s / {seg.ClipRawDurationSeconds:0.00}s)";
            }
        }
    }

    private void TogglePlayPause()
    {
        _isPlaying = !_isPlaying;
        UpdateTransportUi();
    }

    private void UpdateTransportUi()
    {
        if (_playPauseButton is not null)
            _playPauseButton.Text = _isPlaying ? "Pause" : "Play";
    }

    private void UpdateUndoRedoButtons()
    {
        if (_graphController is null)
            return;

        var history = _graphController.History;
        if (_undoButton is not null)
        {
            _undoButton.Disabled = !history.CanUndo;
            _undoButton.TooltipText = history.CanUndo
                ? $"Undo: {history.UndoDescription} (Ctrl/Cmd+Z)"
                : "Nothing to undo";
        }

        if (_redoButton is not null)
        {
            _redoButton.Disabled = !history.CanRedo;
            _redoButton.TooltipText = history.CanRedo
                ? $"Redo: {history.RedoDescription} (Ctrl/Cmd+Y)"
                : "Nothing to redo";
        }
    }

    private void SetStatus(string text, bool isError)
    {
        if (_statusLabel is null)
            return;

        _statusLabel.Text = text;
        _statusLabel.Modulate = isError
            ? new Color(0.98f, 0.45f, 0.45f)
            : new Color(0.58f, 0.92f, 0.72f);
    }

    private static Color GetSegmentTint(CompiledSegment segment)
    {
        if (segment.IsBridgeSegment)
            return new Color(0.84f, 0.68f, 1.0f);

        return segment.Role switch
        {
            ClipRole.Enter => new Color(0.62f, 0.86f, 1.0f),
            ClipRole.Exit or ClipRole.ReversedEnterExit => new Color(1.0f, 0.80f, 0.56f),
            _ => new Color(0.64f, 0.94f, 0.76f)
        };
    }

    private static SceneFlowGraph CreateStarterDemoGraph()
    {
        var demoGraph = new SceneFlowGraph("starter_demo");
        demoGraph.AddNode(new SceneFlowNode
        {
            NodeId = "n_stand",
            AnimationId = "builtin_starter/idle:stand_relaxed",
            Position = new GraphPosition(40, 110),
            Parameters = new NodeParameters { DurationSeconds = 1.2f }
        });
        demoGraph.AddNode(new SceneFlowNode
        {
            NodeId = "n_walk",
            AnimationId = "builtin_starter/locomotion:walk_casual",
            Position = new GraphPosition(310, 110),
            Parameters = new NodeParameters { LoopCount = 1 }
        });
        demoGraph.AddNode(new SceneFlowNode
        {
            NodeId = "n_run",
            AnimationId = "builtin_starter/locomotion:run_energetic",
            Position = new GraphPosition(580, 110),
            Parameters = new NodeParameters { LoopCount = 2 }
        });
        demoGraph.AddNode(new SceneFlowNode
        {
            NodeId = "n_sit",
            AnimationId = "builtin_starter/chair_sit:sit_idle",
            Position = new GraphPosition(850, 110),
            Parameters = new NodeParameters { DurationSeconds = 1.5f }
        });
        demoGraph.AddLink(new SceneFlowLink { LinkId = "l1", FromNodeId = "n_stand", ToNodeId = "n_walk" });
        demoGraph.AddLink(new SceneFlowLink { LinkId = "l2", FromNodeId = "n_walk", ToNodeId = "n_run" });
        demoGraph.AddLink(new SceneFlowLink { LinkId = "l3", FromNodeId = "n_run", ToNodeId = "n_sit" });
        demoGraph.SetEntryNode("n_stand");
        return demoGraph;
    }
}
