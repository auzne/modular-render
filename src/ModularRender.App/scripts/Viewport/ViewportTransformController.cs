using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using ModularRender.App.UI;
using ModularRender.Core.Commands;
using ModularRender.Core.Interactions;
using ModularRender.Core.Timeline;

namespace ModularRender.App.Viewport;

/// <summary>
/// Blender-style interactive 3D viewport selection and modal transform controller supporting:
/// <list type="bullet">
/// <item>Left-click raycast picking of Characters and Props directly in the 3D viewport</item>
/// <item><c>G</c> (Grab/Move) on XZ plane with <c>X</c>/<c>Y</c>/<c>Z</c> axis locks, <c>Shift+X/Y/Z</c> plane locks, numeric meter input, and <c>Ctrl</c> grid snapping</item>
/// <item><c>R</c> (Rotate) Blender-style: view-axis by default, <c>R</c> again for trackball, <c>X</c>/<c>Y</c>/<c>Z</c> for global/local axis locks, numeric degree input, and <c>Ctrl</c> 15° snapping</item>
/// <item><c>S</c> (Scale) uniformly around pivot with radial mouse distance, numeric scale factor input, and <c>Ctrl</c> snapping</item>
/// <item><c>LMB</c>/<c>Enter</c> to commit as a single Undoable command, <c>RMB</c>/<c>Esc</c> to cancel</item>
/// </list>
/// </summary>
public sealed class ViewportTransformController
{
    public enum TransformMode
    {
        None,
        Move,
        Rotate,
        Scale
    }

    public enum AxisConstraint
    {
        PlaneXZ,
        AxisX,
        AxisY,
        AxisZ,
        PlaneYZ,
        PlaneXY
    }

    public enum RotationConstraint
    {
        ViewAxis,
        Trackball,
        AxisX,
        AxisY,
        AxisZ,
        LocalAxisX,
        LocalAxisY,
        LocalAxisZ
    }

    private readonly SubViewportContainer _viewportContainer;
    private readonly Camera3D _camera;
    private readonly CommandHistory _history;
    private readonly Func<SceneProject> _getProject;
    private readonly Func<TimelineEvaluationSample?> _getLastSample;
    private readonly Func<SequencerSelection> _getSelection;
    private readonly Action<SequencerSelection> _selectItem;
    private readonly Action _refreshLiveViewport;
    private readonly CharacterStageController? _characterStage;
    private readonly PropStageController? _propStage;
    private readonly SceneryStageController? _sceneryStage;
    private readonly LightStageController? _lightStage;
    private readonly Func<bool>? _isPlaybackRunning;
    private readonly Func<float>? _getPlayheadTime;
    private readonly Action<string, bool>? _reportStatus;

    private readonly Node3D _guideRoot;
    private readonly MeshInstance3D _axisLineMesh;
    private readonly StandardMaterial3D _axisLineMat;
    private readonly Label _hudLabel;
    private readonly PanelContainer _hudPanel;

    private TransformMode _mode = TransformMode.None;
    private AxisConstraint _constraint = AxisConstraint.PlaneXZ;
    private RotationConstraint _rotationConstraint = RotationConstraint.ViewAxis;
    private SequencerSelection _targetSelection;
    private string _targetName = string.Empty;
    private SceneTransform _originalTransform;
    private SceneTransform _currentTransform;
    private Quaternion _originalRotation = Quaternion.Identity;
    private bool _isKeyingTransformCue;
    private float _keyCueTimeSeconds;
    private SceneTransformCueTargetKind _cueTargetKind;
    private string _cueTargetId = string.Empty;
    private IReadOnlyList<SceneTransformCue> _originalCues = [];
    private sealed record BatchTransformEntry(
        SceneObjectRef ObjectRef,
        SequencerSelection Selection,
        SceneTransform OriginalTransform,
        Quaternion OriginalRotation,
        SceneTransformCueTargetKind CueKind,
        string CueTargetId,
        IReadOnlyList<SceneTransformCue> OriginalCues);

    private readonly List<BatchTransformEntry> _batchEntries = [];
    private Vector3 _pivotWorld;
    private Vector3 _startWorldHit;
    private Vector2 _pivotScreen;
    private float _startScreenAngle;
    private float _prevScreenAngle;
    private float _accumulatedScreenAngle;
    private float _lastRotateDeltaDeg;
    private Vector2 _trackballStartMousePos;
    private float _startScreenDistance;
    private Vector2 _lastMousePos;
    private string _numericBuffer = string.Empty;

    public ViewportTransformController(
        SubViewportContainer viewportContainer,
        Node sceneParent,
        Camera3D camera,
        CommandHistory history,
        Func<SceneProject> getProject,
        Func<TimelineEvaluationSample?> getLastSample,
        Func<SequencerSelection> getSelection,
        Action<SequencerSelection> selectItem,
        Action refreshLiveViewport,
        CharacterStageController? characterStage = null,
        PropStageController? propStage = null,
        SceneryStageController? sceneryStage = null,
        Func<bool>? isPlaybackRunning = null,
        Action<string, bool>? reportStatus = null,
        Func<float>? getPlayheadTime = null,
        LightStageController? lightStage = null)
    {
        _viewportContainer = viewportContainer ?? throw new ArgumentNullException(nameof(viewportContainer));
        ArgumentNullException.ThrowIfNull(sceneParent);
        _camera = camera ?? throw new ArgumentNullException(nameof(camera));
        _history = history ?? throw new ArgumentNullException(nameof(history));
        _getProject = getProject ?? throw new ArgumentNullException(nameof(getProject));
        _getLastSample = getLastSample ?? throw new ArgumentNullException(nameof(getLastSample));
        _getSelection = getSelection ?? throw new ArgumentNullException(nameof(getSelection));
        _selectItem = selectItem ?? throw new ArgumentNullException(nameof(selectItem));
        _refreshLiveViewport = refreshLiveViewport ?? throw new ArgumentNullException(nameof(refreshLiveViewport));
        _characterStage = characterStage;
        _propStage = propStage;
        _sceneryStage = sceneryStage;
        _lightStage = lightStage;
        _isPlaybackRunning = isPlaybackRunning;
        _reportStatus = reportStatus;
        _getPlayheadTime = getPlayheadTime;

        _guideRoot = new Node3D { Name = "ViewportTransformGuide", Visible = false };
        sceneParent.AddChild(_guideRoot);

        _axisLineMat = new StandardMaterial3D
        {
            AlbedoColor = new Color(1f, 0.32f, 0.32f, 0.92f),
            EmissionEnabled = true,
            Emission = new Color(1f, 0.32f, 0.32f),
            EmissionEnergyMultiplier = 1.4f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
        };

        _axisLineMesh = new MeshInstance3D
        {
            Name = "AxisGuideLine",
            Mesh = new BoxMesh { Size = new Vector3(40f, 0.022f, 0.022f) },
            MaterialOverride = _axisLineMat
        };
        _guideRoot.AddChild(_axisLineMesh);

        // Floating HUD overlay inside the viewport container
        _hudPanel = new PanelContainer
        {
            Name = "TransformHudBanner",
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Position = new Vector2(12, 12)
        };

        _hudLabel = new Label
        {
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _hudPanel.AddChild(_hudLabel);
        _viewportContainer.AddChild(_hudPanel);
        RefreshTheme(WorkspaceThemeManager.CurrentPalette);
    }

    public void RefreshTheme(WorkspaceThemePalette palette)
    {
        var hudStyle = WorkspaceThemeManager.CreateFlatBox(
            palette.HudOverlayBg,
            palette.HudOverlayBorder,
            borderWidth: 1,
            cornerRadius: 6,
            padH: 10,
            padV: 5);
        hudStyle.ShadowSize = 6;
        hudStyle.ShadowColor = palette.ShadowColor;
        _hudPanel.AddThemeStyleboxOverride("panel", hudStyle);
        WorkspaceThemeManager.SetLabelColor(_hudLabel, palette.TextPrimary);
    }

    public bool IsActive => _mode != TransformMode.None;

    /// <summary>
    /// Handles mouse &amp; click events inside the 3D viewport container.
    /// Returns <see langword="true"/> if the event was consumed (preventing orbit camera interference).
    /// </summary>
    public bool HandleViewportGuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseMotion mm)
        {
            _lastMousePos = mm.Position;
            if (IsActive)
            {
                if (string.IsNullOrEmpty(_numericBuffer))
                    UpdateModalFromMouse(mm.Position, mm.IsCommandOrControlPressed());
                return true;
            }

            return false;
        }

        if (@event is InputEventMouseButton mb && mb.Pressed)
        {
            _lastMousePos = mb.Position;

            if (IsActive)
            {
                if (mb.ButtonIndex == MouseButton.Left)
                {
                    ConfirmTransform();
                    return true;
                }

                if (mb.ButtonIndex == MouseButton.Right)
                {
                    CancelTransform();
                    return true;
                }

                return false;
            }

            // Left click inside viewport selects characters, props, sceneries, or lights under cursor.
            // Shift+Click or Ctrl+Click toggles objects in/out of the multi-object selection.
            if (mb.ButtonIndex == MouseButton.Left && !mb.AltPressed)
            {
                _viewportContainer.GrabFocus();
                var additive = mb.ShiftPressed || mb.IsCommandOrControlPressed();
                if (TryPickObject(mb.Position, out var picked))
                {
                    if (additive && ToggleSelectItem is not null)
                        ToggleSelectItem(picked);
                    else
                        _selectItem(picked);
                    return true;
                }

                if (!additive && (_getSelection().Kind != SequencerSelectionKind.None || (MultiSelectionProvider?.Invoke().Count ?? 0) > 0))
                {
                    _selectItem(new SequencerSelection(SequencerSelectionKind.None));
                    return true;
                }
            }
        }

        return false;
    }

    public Func<ModularRender.Core.Settings.KeyboardShortcutMap>? ShortcutMapProvider { get; set; }

    public Func<IReadOnlyList<SceneObjectRef>>? MultiSelectionProvider { get; set; }

    public Action<SequencerSelection>? ToggleSelectItem { get; set; }

    /// <summary>
    /// Handles Blender-style hotkeys (rebindable Move/Rotate/Scale triggers, plus <c>X/Y/Z</c> axis locks,
    /// numeric entry, <c>Enter</c> confirm, <c>Esc</c> cancel while active).
    /// </summary>
    public bool HandleKeyInput(InputEventKey keyEvent)
    {
        if (!keyEvent.Pressed || keyEvent.Echo)
            return false;

        if (IsActive)
            return HandleActiveModalKey(keyEvent);

        if (!GodotKeyBindingHelper.TryFromKeyEvent(keyEvent, out var chord))
            return false;

        var shortcuts = ShortcutMapProvider?.Invoke() ?? ModularRender.Core.Settings.KeyboardShortcutMap.Default;

        if (shortcuts.Matches(ModularRender.Core.Settings.ShortcutActionIds.ViewportMove, chord))
            return BeginTransform(TransformMode.Move);

        if (shortcuts.Matches(ModularRender.Core.Settings.ShortcutActionIds.ViewportRotate, chord))
            return BeginTransform(TransformMode.Rotate);

        if (shortcuts.Matches(ModularRender.Core.Settings.ShortcutActionIds.ViewportScale, chord))
            return BeginTransform(TransformMode.Scale);

        return false;
    }

    public bool BeginTransform(TransformMode mode)
    {
        if (mode == TransformMode.None)
            return false;

        if (_isPlaybackRunning?.Invoke() == true)
        {
            _reportStatus?.Invoke("Pause playback before moving, rotating, or scaling objects.", false);
            return false;
        }

        _batchEntries.Clear();
        var playhead = _getPlayheadTime?.Invoke() ?? 0f;
        _keyCueTimeSeconds = TransformCueEvaluator.NormalizeCueTime(playhead);
        _isKeyingTransformCue = _keyCueTimeSeconds > 0f;

        var multi = MultiSelectionProvider?.Invoke();
        if (multi is { Count: >= 2 })
        {
            var project = _getProject();
            var pivotSum = Vector3.Zero;
            foreach (var obj in multi)
            {
                var objSel = obj.Kind switch
                {
                    SceneObjectKind.Character => new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: obj.ObjectId),
                    SceneObjectKind.Prop => new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: obj.ObjectId),
                    SceneObjectKind.Scenery => new SequencerSelection(SequencerSelectionKind.SceneScenery, ItemId: obj.ObjectId),
                    SceneObjectKind.Light => new SequencerSelection(SequencerSelectionKind.SceneLight, ItemId: obj.ObjectId),
                    _ => default
                };
                if (!TryReadTargetTransform(objSel, out var resolvedSel, out _, out var objT, out var objPivot, out var objCueKind, out var objCueId))
                    continue;

                var objRot = Basis.FromEuler(
                        new Vector3(
                            Mathf.DegToRad(objT.PitchDegrees),
                            Mathf.DegToRad(objT.YawDegrees),
                            Mathf.DegToRad(objT.RollDegrees)),
                        EulerOrder.Yxz)
                    .GetRotationQuaternion()
                    .Normalized();
                _batchEntries.Add(new BatchTransformEntry(
                    obj,
                    resolvedSel,
                    objT,
                    objRot,
                    objCueKind,
                    objCueId,
                    project.GetTransformCues(objCueKind, objCueId)));
                pivotSum += objPivot;
            }

            if (_batchEntries.Count >= 2)
            {
                var centroid = pivotSum / _batchEntries.Count;
                _mode = mode;
                _constraint = AxisConstraint.PlaneXZ;
                _rotationConstraint = RotationConstraint.ViewAxis;
                _targetSelection = _batchEntries[0].Selection;
                _targetName = $"{_batchEntries.Count} objects";
                _originalTransform = new SceneTransform(new SceneVec3(centroid.X, centroid.Y, centroid.Z), 0f, 1.0f);
                _currentTransform = _originalTransform;
                _originalRotation = Quaternion.Identity;
                _pivotWorld = centroid;
                _numericBuffer = string.Empty;
                InitializeModalCursorState();
                return true;
            }

            _batchEntries.Clear();
        }

        if (!TryReadTargetTransform(_getSelection(), out var sel, out var name, out var currentT, out var pivotWorld, out var cueKind, out var cueTargetId))
            return false;

        _cueTargetKind = cueKind;
        _cueTargetId = cueTargetId;
        _originalCues = _getProject().GetTransformCues(cueKind, cueTargetId);

        _mode = mode;
        _constraint = AxisConstraint.PlaneXZ;
        _rotationConstraint = RotationConstraint.ViewAxis;
        _targetSelection = sel;
        _targetName = name;
        _originalTransform = currentT;
        _currentTransform = currentT;
        _originalRotation = Basis.FromEuler(
                new Vector3(
                    Mathf.DegToRad(currentT.PitchDegrees),
                    Mathf.DegToRad(currentT.YawDegrees),
                    Mathf.DegToRad(currentT.RollDegrees)),
                EulerOrder.Yxz)
            .GetRotationQuaternion()
            .Normalized();
        _pivotWorld = pivotWorld;
        _numericBuffer = string.Empty;
        InitializeModalCursorState();
        return true;
    }

    private void InitializeModalCursorState()
    {
        var localMouse = _viewportContainer.GetLocalMousePosition();
        if (localMouse.X >= 0f && localMouse.Y >= 0f &&
            localMouse.X <= _viewportContainer.Size.X && localMouse.Y <= _viewportContainer.Size.Y)
        {
            _lastMousePos = localMouse;
        }
        else
        {
            _lastMousePos = _viewportContainer.Size * 0.5f;
        }

        _pivotScreen = _camera.UnprojectPosition(_pivotWorld);
        var rel = _lastMousePos - _pivotScreen;
        _startScreenAngle = MathF.Atan2(rel.Y, rel.X);
        _prevScreenAngle = _startScreenAngle;
        _accumulatedScreenAngle = 0f;
        _lastRotateDeltaDeg = 0f;
        _trackballStartMousePos = _lastMousePos;
        _startScreenDistance = MathF.Max(28f, rel.Length());
        _startWorldHit = ProjectMouseToMoveConstraint(_lastMousePos, _constraint) ?? _pivotWorld;

        UpdateGuideVisual();
        UpdateHudText();
        _hudPanel.Visible = true;
    }

    public void ConfirmTransform()
    {
        if (!IsActive)
            return;

        var finalTransform = _currentTransform;
        var origTransform = _originalTransform;
        var sel = _targetSelection;
        var finishedMode = _mode;
        var wasCueMode = _isKeyingTransformCue;
        var cueTime = _keyCueTimeSeconds;
        var cueKind = _cueTargetKind;
        var cueTargetId = _cueTargetId;
        var origCues = _originalCues;

        var batchSnapshot = _batchEntries.Count >= 2 ? new List<BatchTransformEntry>(_batchEntries) : null;
        var pivotWorldSnapshot = _pivotWorld;

        EndModalState();

        var project = _getProject();

        if (batchSnapshot is not null)
        {
            // Restore originals momentarily, then commit a single atomic CompositeCommand across all selected objects.
            foreach (var entry in batchSnapshot)
            {
                if (wasCueMode)
                    project.SetTransformCues(entry.CueKind, entry.CueTargetId, entry.OriginalCues);
                else
                    ApplySingleLivePreviewTransform(entry.Selection, entry.OriginalTransform, isCueMode: false, finishedMode, cueTime, entry.CueKind, entry.CueTargetId, entry.OriginalCues);
            }

            if (finalTransform == origTransform)
            {
                _refreshLiveViewport();
                return;
            }

            if (wasCueMode)
            {
                var cueCmds = new List<IEditCommand>();
                foreach (var entry in batchSnapshot)
                {
                    var t = ComputeBatchEntryTransform(entry, origTransform, finalTransform, finishedMode, pivotWorldSnapshot);
                    var posChannel = finishedMode is TransformMode.Move or TransformMode.Rotate ? t.Position : (SceneVec3?)null;
                    var pitchChannel = finishedMode == TransformMode.Rotate ? t.PitchDegrees : (float?)null;
                    var yawChannel = finishedMode == TransformMode.Rotate ? t.YawDegrees : (float?)null;
                    var rollChannel = finishedMode == TransformMode.Rotate ? t.RollDegrees : (float?)null;
                    var scaleChannel = finishedMode == TransformMode.Scale ? t.Scale : (float?)null;
                    cueCmds.Add(new UpsertTransformCueCommand(
                        project,
                        entry.CueKind,
                        entry.CueTargetId,
                        cueTime,
                        position: posChannel,
                        yawDegrees: yawChannel,
                        scale: scaleChannel,
                        pitchDegrees: pitchChannel,
                        rollDegrees: rollChannel));
                }

                if (cueCmds.Count > 0)
                {
                    _history.Execute(new CompositeCommand($"Key {finishedMode} on {cueCmds.Count} objects @ {cueTime:0.00}s", cueCmds), allowMerge: false);
                    _reportStatus?.Invoke($"Keyed {finishedMode} on {cueCmds.Count} objects @ {cueTime:0.00}s.", false);
                }

                return;
            }

            var updates = new List<(SceneObjectRef Ref, SceneTransform NewTransform)>(batchSnapshot.Count);
            foreach (var entry in batchSnapshot)
            {
                var t = ComputeBatchEntryTransform(entry, origTransform, finalTransform, finishedMode, pivotWorldSnapshot);
                updates.Add((entry.ObjectRef, t));
            }

            var batchCmd = BatchSceneObjectUpdater.BuildCommitBatchTransformsCommand(
                project,
                updates,
                $"{finishedMode} {updates.Count} selected objects");
            if (batchCmd is not null)
                _history.Execute(batchCmd, allowMerge: false);
            else
                _refreshLiveViewport();
            return;
        }

        // Restore original momentarily, then execute a single reversible Undo/Redo command.
        if (wasCueMode)
            project.SetTransformCues(cueKind, cueTargetId, origCues);
        else
            ApplyLivePreviewTransform(sel, origTransform, isCueMode: false, finishedMode, cueTime, cueKind, cueTargetId, origCues);

        if (finalTransform == origTransform)
        {
            _refreshLiveViewport();
            return;
        }

        if (wasCueMode)
        {
            var posChannel = finishedMode == TransformMode.Move ? finalTransform.Position : (SceneVec3?)null;
            var pitchChannel = finishedMode == TransformMode.Rotate ? finalTransform.PitchDegrees : (float?)null;
            var yawChannel = finishedMode == TransformMode.Rotate ? finalTransform.YawDegrees : (float?)null;
            var rollChannel = finishedMode == TransformMode.Rotate ? finalTransform.RollDegrees : (float?)null;
            var scaleChannel = finishedMode == TransformMode.Scale ? finalTransform.Scale : (float?)null;
            var cmd = new UpsertTransformCueCommand(
                project,
                cueKind,
                cueTargetId,
                cueTime,
                position: posChannel,
                yawDegrees: yawChannel,
                scale: scaleChannel,
                pitchDegrees: pitchChannel,
                rollDegrees: rollChannel);
            _history.Execute(cmd, allowMerge: false);
            var badge = cmd.ResultingCue?.TypeBadge ?? finishedMode.ToString();
            _reportStatus?.Invoke($"Keyed Transform Cue ({badge}) @ {cueTime:0.00}s.", false);
            return;
        }

        switch (sel.Kind)
        {
            case SequencerSelectionKind.CharacterTrack or SequencerSelectionKind.CharacterLayer
                when sel.TrackId is string tid && project.TryGetCharacterTrack(tid) is CharacterTrack ct:
                _history.Execute(new UpdateCharacterTrackCommand(project, ct with { InitialTransform = finalTransform }), allowMerge: false);
                break;

            case SequencerSelectionKind.SceneProp
                when sel.ItemId is string pid && project.TryGetProp(pid) is SceneProp prop:
                _history.Execute(new UpdateScenePropCommand(project, prop with { Transform = finalTransform }), allowMerge: false);
                break;

            case SequencerSelectionKind.SceneScenery
                when sel.ItemId is string scid && project.TryGetScenery(scid) is SceneScenery sc:
                _history.Execute(new UpdateSceneSceneryCommand(project, sc with { Transform = finalTransform }), allowMerge: false);
                break;

            case SequencerSelectionKind.SceneLight
                when sel.ItemId is string lid && project.TryGetLight(lid) is SceneLight light:
                _history.Execute(new UpdateSceneLightCommand(project, light with { Transform = finalTransform }), allowMerge: false);
                break;
        }
    }

    public void CancelTransform()
    {
        if (!IsActive)
            return;

        var orig = _originalTransform;
        var sel = _targetSelection;
        var mode = _mode;
        var wasCueMode = _isKeyingTransformCue;
        var cueTime = _keyCueTimeSeconds;
        var cueKind = _cueTargetKind;
        var cueTargetId = _cueTargetId;
        var origCues = _originalCues;
        var batchSnapshot = _batchEntries.Count >= 2 ? new List<BatchTransformEntry>(_batchEntries) : null;
        EndModalState();

        if (batchSnapshot is not null)
        {
            var project = _getProject();
            foreach (var entry in batchSnapshot)
            {
                if (wasCueMode)
                    project.SetTransformCues(entry.CueKind, entry.CueTargetId, entry.OriginalCues);
                else
                    ApplySingleLivePreviewTransform(entry.Selection, entry.OriginalTransform, isCueMode: false, mode, cueTime, entry.CueKind, entry.CueTargetId, entry.OriginalCues);
            }

            _refreshLiveViewport();
            return;
        }

        if (wasCueMode)
            _getProject().SetTransformCues(cueKind, cueTargetId, origCues);
        else
            ApplyLivePreviewTransform(sel, orig, isCueMode: false, mode, cueTime, cueKind, cueTargetId, origCues);
        _refreshLiveViewport();
    }

    private void EndModalState()
    {
        _mode = TransformMode.None;
        _numericBuffer = string.Empty;
        _batchEntries.Clear();
        _guideRoot.Visible = false;
        _hudPanel.Visible = false;
    }

    private bool HandleActiveModalKey(InputEventKey keyEvent)
    {
        switch (keyEvent.Keycode)
        {
            case Key.Escape:
                CancelTransform();
                return true;

            case Key.Enter or Key.KpEnter:
                ConfirmTransform();
                return true;

            case Key.G when _mode != TransformMode.Move:
                CancelTransform();
                BeginTransform(TransformMode.Move);
                return true;

            case Key.R when _mode != TransformMode.Rotate:
                CancelTransform();
                BeginTransform(TransformMode.Rotate);
                return true;

            case Key.R when _mode == TransformMode.Rotate:
                ToggleTrackballRotation();
                return true;

            case Key.S when _mode != TransformMode.Scale:
                CancelTransform();
                BeginTransform(TransformMode.Scale);
                return true;

            case Key.X when _mode == TransformMode.Move:
                ToggleMoveConstraint(keyEvent.ShiftPressed ? AxisConstraint.PlaneYZ : AxisConstraint.AxisX);
                return true;

            case Key.Y when _mode == TransformMode.Move:
                ToggleMoveConstraint(keyEvent.ShiftPressed ? AxisConstraint.PlaneXZ : AxisConstraint.AxisY);
                return true;

            case Key.Z when _mode == TransformMode.Move:
                ToggleMoveConstraint(keyEvent.ShiftPressed ? AxisConstraint.PlaneXY : AxisConstraint.AxisZ);
                return true;

            case Key.X when _mode == TransformMode.Rotate:
                CycleRotateAxisConstraint(RotationConstraint.AxisX, RotationConstraint.LocalAxisX);
                return true;

            case Key.Y when _mode == TransformMode.Rotate:
                CycleRotateAxisConstraint(RotationConstraint.AxisY, RotationConstraint.LocalAxisY);
                return true;

            case Key.Z when _mode == TransformMode.Rotate:
                CycleRotateAxisConstraint(RotationConstraint.AxisZ, RotationConstraint.LocalAxisZ);
                return true;

            case Key.Backspace:
                if (_numericBuffer.Length > 0)
                {
                    _numericBuffer = _numericBuffer[..^1];
                    ApplyNumericOrMouse(keyEvent.IsCommandOrControlPressed());
                }
                return true;

            case Key.Minus or Key.KpSubtract:
                _numericBuffer = _numericBuffer.StartsWith('-')
                    ? _numericBuffer[1..]
                    : "-" + _numericBuffer;
                ApplyNumericOrMouse(keyEvent.IsCommandOrControlPressed());
                return true;

            case Key.Period or Key.KpPeriod:
                if (!_numericBuffer.Contains('.'))
                {
                    _numericBuffer += ".";
                    ApplyNumericOrMouse(keyEvent.IsCommandOrControlPressed());
                }
                return true;
        }

        if (TryExtractDigit(keyEvent.Keycode, out var digit))
        {
            _numericBuffer += digit;
            ApplyNumericOrMouse(keyEvent.IsCommandOrControlPressed());
            return true;
        }

        return false;
    }

    private void ToggleMoveConstraint(AxisConstraint desired)
    {
        _constraint = _constraint == desired ? AxisConstraint.PlaneXZ : desired;
        _startWorldHit = ProjectMouseToMoveConstraint(_lastMousePos, _constraint) ?? _pivotWorld;
        UpdateGuideVisual();
        ApplyNumericOrMouse(ctrlSnap: false);
    }

    private void CycleRotateAxisConstraint(RotationConstraint worldAxis, RotationConstraint localAxis)
    {
        _rotationConstraint = _rotationConstraint == worldAxis
            ? localAxis
            : _rotationConstraint == localAxis
                ? RotationConstraint.ViewAxis
                : worldAxis;

        ResetRotationTrackingReference();
        UpdateGuideVisual();
        ApplyNumericOrMouse(ctrlSnap: false);
    }

    private void ToggleTrackballRotation()
    {
        _rotationConstraint = _rotationConstraint == RotationConstraint.Trackball
            ? RotationConstraint.ViewAxis
            : RotationConstraint.Trackball;

        ResetRotationTrackingReference();
        UpdateGuideVisual();
        ApplyNumericOrMouse(ctrlSnap: false);
    }

    private void ResetRotationTrackingReference()
    {
        var rel = _lastMousePos - _pivotScreen;
        _startScreenAngle = MathF.Atan2(rel.Y, rel.X);
        _prevScreenAngle = _startScreenAngle;
        _accumulatedScreenAngle = 0f;
        _lastRotateDeltaDeg = 0f;
        _trackballStartMousePos = _lastMousePos;
    }

    private Vector3 ResolveRotationAxisWorld(RotationConstraint constraint)
    {
        return constraint switch
        {
            RotationConstraint.AxisX => Vector3.Right,
            RotationConstraint.AxisY => Vector3.Up,
            RotationConstraint.AxisZ => Vector3.Back,
            RotationConstraint.LocalAxisX => (_originalRotation * Vector3.Right).Normalized(),
            RotationConstraint.LocalAxisY => (_originalRotation * Vector3.Up).Normalized(),
            RotationConstraint.LocalAxisZ => (_originalRotation * Vector3.Back).Normalized(),
            _ => (-_camera.GlobalBasis.Z).Normalized()
        };
    }

    private void ApplyRotationQuaternion(Quaternion finalRotation)
    {
        var eulerRad = new Basis(finalRotation.Normalized()).GetEuler(EulerOrder.Yxz);
        var pitch = CleanDisplayDegrees(Mathf.RadToDeg(eulerRad.X));
        var yaw = CleanDisplayDegrees(Mathf.RadToDeg(eulerRad.Y));
        var roll = CleanDisplayDegrees(Mathf.RadToDeg(eulerRad.Z));
        _currentTransform = _originalTransform with
        {
            PitchDegrees = pitch,
            YawDegrees = yaw,
            RollDegrees = roll
        };
    }

    private static float CleanDisplayDegrees(float deg)
    {
        var normalized = NormalizeDegrees(deg);
        var rounded = MathF.Round(normalized, 1);
        return MathF.Abs(rounded) < 0.05f ? 0f : rounded;
    }

    private void ApplyNumericOrMouse(bool ctrlSnap)
    {
        if (string.IsNullOrEmpty(_numericBuffer))
        {
            UpdateModalFromMouse(_lastMousePos, ctrlSnap);
            return;
        }

        if (float.TryParse(_numericBuffer, NumberStyles.Float, CultureInfo.InvariantCulture, out var numVal) &&
            float.IsFinite(numVal))
        {
            if (_mode == TransformMode.Move)
            {
                var delta = _constraint switch
                {
                    AxisConstraint.AxisX => new SceneVec3(numVal, 0f, 0f),
                    AxisConstraint.AxisY => new SceneVec3(0f, numVal, 0f),
                    AxisConstraint.AxisZ => new SceneVec3(0f, 0f, numVal),
                    _ => new SceneVec3(numVal, 0f, 0f)
                };
                _currentTransform = _originalTransform with { Position = _originalTransform.Position + delta };
            }
            else if (_mode == TransformMode.Rotate)
            {
                var axisWorld = ResolveRotationAxisWorld(_rotationConstraint);
                _lastRotateDeltaDeg = numVal;
                var deltaQ = new Quaternion(axisWorld, Mathf.DegToRad(numVal));
                ApplyRotationQuaternion(deltaQ * _originalRotation);
            }
            else if (_mode == TransformMode.Scale)
            {
                if (numVal > 0.0001f)
                {
                    var scaled = ClampScaleForSelection(_targetSelection, _originalTransform.Scale * numVal);
                    _currentTransform = _originalTransform with { Scale = MathF.Round(scaled, 4) };
                }
            }

            ApplyLivePreviewTransform(_targetSelection, _currentTransform, _isKeyingTransformCue, _mode, _keyCueTimeSeconds, _cueTargetKind, _cueTargetId, _originalCues);
            _refreshLiveViewport();
        }

        UpdateHudText();
    }

    private void UpdateModalFromMouse(Vector2 mousePos, bool ctrlSnap)
    {
        if (_mode == TransformMode.Move)
        {
            var hit = ProjectMouseToMoveConstraint(mousePos, _constraint);
            if (hit is null)
                return;

            var delta = hit.Value - _startWorldHit;
            delta = _constraint switch
            {
                AxisConstraint.AxisX => new Vector3(delta.X, 0f, 0f),
                AxisConstraint.AxisY => new Vector3(0f, delta.Y, 0f),
                AxisConstraint.AxisZ => new Vector3(0f, 0f, delta.Z),
                AxisConstraint.PlaneXZ => new Vector3(delta.X, 0f, delta.Z),
                AxisConstraint.PlaneYZ => new Vector3(0f, delta.Y, delta.Z),
                AxisConstraint.PlaneXY => new Vector3(delta.X, delta.Y, 0f),
                _ => delta
            };

            if (ctrlSnap)
            {
                delta = new Vector3(
                    MathF.Round(delta.X * 4f) / 4f,
                    MathF.Round(delta.Y * 4f) / 4f,
                    MathF.Round(delta.Z * 4f) / 4f);
            }

            var newPos = new SceneVec3(
                MathF.Round(_originalTransform.Position.X + delta.X, 3),
                MathF.Round(_originalTransform.Position.Y + delta.Y, 3),
                MathF.Round(_originalTransform.Position.Z + delta.Z, 3));

            _currentTransform = _originalTransform with { Position = newPos };
        }
        else if (_mode == TransformMode.Rotate)
        {
            if (_rotationConstraint == RotationConstraint.Trackball)
            {
                var mouseDelta = mousePos - _trackballStartMousePos;
                const float degPerPixel = 0.55f;
                var horizDeg = mouseDelta.X * degPerPixel;
                var vertDeg = mouseDelta.Y * degPerPixel;
                if (ctrlSnap)
                {
                    horizDeg = MathF.Round(horizDeg / 15f) * 15f;
                    vertDeg = MathF.Round(vertDeg / 15f) * 15f;
                }

                var camUp = _camera.GlobalBasis.Y.Normalized();
                var camRight = _camera.GlobalBasis.X.Normalized();
                var qHoriz = new Quaternion(camUp, Mathf.DegToRad(horizDeg));
                var qVert = new Quaternion(camRight, Mathf.DegToRad(vertDeg));
                _lastRotateDeltaDeg = MathF.Sqrt((horizDeg * horizDeg) + (vertDeg * vertDeg));
                ApplyRotationQuaternion(qVert * qHoriz * _originalRotation);
            }
            else
            {
                var rel = mousePos - _pivotScreen;
                if (rel.LengthSquared() < 9f)
                    return;

                var angle = MathF.Atan2(rel.Y, rel.X);
                var step = angle - _prevScreenAngle;
                while (step > Mathf.Pi) step -= Mathf.Tau;
                while (step < -Mathf.Pi) step += Mathf.Tau;
                _prevScreenAngle = angle;
                _accumulatedScreenAngle += step;

                var axisWorld = ResolveRotationAxisWorld(_rotationConstraint);
                float deltaDeg;
                if (_rotationConstraint == RotationConstraint.ViewAxis)
                {
                    // ViewAxis points into the screen (-camera.GlobalBasis.Z), so clockwise screen angle
                    // (+_accumulatedScreenAngle) tracks the cursor 1-to-1 around the pivot.
                    deltaDeg = Mathf.RadToDeg(_accumulatedScreenAngle);
                }
                else
                {
                    // Align drag direction with the camera's view of the constrained axis (Blender convention).
                    var camTowardViewer = _camera.GlobalBasis.Z.Normalized();
                    var sign = axisWorld.Dot(camTowardViewer) >= 0f ? -1f : 1f;
                    deltaDeg = sign * Mathf.RadToDeg(_accumulatedScreenAngle);
                }

                if (ctrlSnap)
                    deltaDeg = MathF.Round(deltaDeg / 15f) * 15f;

                _lastRotateDeltaDeg = deltaDeg;
                var deltaQ = new Quaternion(axisWorld, Mathf.DegToRad(deltaDeg));
                ApplyRotationQuaternion(deltaQ * _originalRotation);
            }
        }
        else if (_mode == TransformMode.Scale)
        {
            var currentDist = (mousePos - _pivotScreen).Length();
            var ratio = Math.Clamp(currentDist / MathF.Max(28f, _startScreenDistance), 0.01f, 100f);
            var targetScale = _originalTransform.Scale * ratio;
            if (ctrlSnap)
            {
                var step = targetScale < 0.5f ? 0.05f : 0.1f;
                targetScale = MathF.Round(targetScale / step) * step;
            }

            var clampedScale = ClampScaleForSelection(_targetSelection, targetScale);
            _currentTransform = _originalTransform with { Scale = MathF.Round(clampedScale, 3) };
        }

        ApplyLivePreviewTransform(_targetSelection, _currentTransform, _isKeyingTransformCue, _mode, _keyCueTimeSeconds, _cueTargetKind, _cueTargetId, _originalCues);
        _refreshLiveViewport();
        UpdateHudText();
    }

    private Vector3? ProjectMouseToMoveConstraint(Vector2 mousePos, AxisConstraint constraint)
    {
        var rayOrigin = _camera.ProjectRayOrigin(mousePos);
        var rayDir = _camera.ProjectRayNormal(mousePos);

        Vector3 planeNormal;
        switch (constraint)
        {
            case AxisConstraint.PlaneXZ or AxisConstraint.AxisX or AxisConstraint.AxisZ:
                planeNormal = Vector3.Up;
                break;

            case AxisConstraint.PlaneYZ:
                planeNormal = Vector3.Right;
                break;

            case AxisConstraint.PlaneXY:
                planeNormal = Vector3.Back;
                break;

            case AxisConstraint.AxisY:
            {
                var camFwd = -_camera.GlobalBasis.Z;
                camFwd.Y = 0f;
                planeNormal = camFwd.LengthSquared() > 1e-4f ? camFwd.Normalized() : Vector3.Back;
                break;
            }

            default:
                planeNormal = Vector3.Up;
                break;
        }

        var denom = rayDir.Dot(planeNormal);
        if (MathF.Abs(denom) < 1e-4f)
            return null;

        var t = (_pivotWorld - rayOrigin).Dot(planeNormal) / denom;
        if (t < 0f || t > 2000f)
            return null;

        return rayOrigin + (rayDir * t);
    }

    private bool TryPickObject(Vector2 mousePos, out SequencerSelection selection)
    {
        selection = default;
        var project = _getProject();
        var sample = _getLastSample();
        var rayOrigin = _camera.ProjectRayOrigin(mousePos);
        var rayDir = _camera.ProjectRayNormal(mousePos).Normalized();

        var bestDist = float.MaxValue;
        var found = false;

        // 1. Test Characters (live skeleton/mesh bounds when available, with standing AABB fallback)
        foreach (var ct in project.CharacterTracks)
        {
            if (!ct.Visible)
                continue;

            Vector3 bMin;
            Vector3 bMax;
            if (_characterStage is not null && _characterStage.TryGetWorldBounds(ct.TrackId, out var charBounds))
            {
                bMin = charBounds.Position;
                bMax = charBounds.End;
            }
            else
            {
                var wt = sample is not null && sample.CharactersByTrackId.TryGetValue(ct.TrackId, out var evalState)
                    ? evalState.WorldTransform
                    : ct.InitialTransform;

                var scale = float.IsFinite(wt.Scale) && wt.Scale > 0f ? wt.Scale : 1f;
                var center = new Vector3(wt.Position.X, wt.Position.Y + (0.90f * scale), wt.Position.Z);
                var halfExtents = new Vector3(0.42f * scale, 0.92f * scale, 0.42f * scale);
                bMin = center - halfExtents;
                bMax = center + halfExtents;
            }

            if (RayIntersectsAabb(rayOrigin, rayDir, bMin, bMax, out var tHit) &&
                tHit < bestDist)
            {
                bestDist = tHit;
                selection = new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: ct.TrackId);
                found = true;
            }
        }

        // 2. Test Props (exact ray-mesh hit for both procedural and custom GLB props, with AABB fallback)
        if (_propStage is not null && _propStage.TryPickProp(rayOrigin, rayDir, out var pickedPropId, out var propDist))
        {
            if (propDist < bestDist)
            {
                bestDist = propDist;
                selection = new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: pickedPropId);
                found = true;
            }
        }
        else
        {
            foreach (var prop in project.Props)
            {
                if (!prop.Visible)
                    continue;

                var scale = float.IsFinite(prop.Transform.Scale) && prop.Transform.Scale > 0f ? prop.Transform.Scale : 1f;
                var (halfW, halfH, halfD) = prop.Kind switch
                {
                    ScenePropKind.Chair => (0.34f, 0.50f, 0.34f),
                    ScenePropKind.Stool => (0.28f, 0.40f, 0.28f),
                    ScenePropKind.Table => (0.64f, 0.44f, 0.42f),
                    ScenePropKind.Door => (0.58f, 1.12f, 0.24f),
                    _ => (0.40f, 0.40f, 0.40f)
                };

                var center = new Vector3(prop.Transform.Position.X, prop.Transform.Position.Y + (halfH * scale), prop.Transform.Position.Z);
                var ext = new Vector3(halfW * scale, halfH * scale, halfD * scale);
                if (RayIntersectsAabb(rayOrigin, rayDir, center - ext, center + ext, out var tHit) &&
                    tHit < bestDist)
                {
                    bestDist = tHit;
                    selection = new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: prop.PropId);
                    found = true;
                }
            }
        }

        // 0. Test placeable custom 3D light gizmos (screen-space picking prioritizes compact light bulbs)
        if (_lightStage is not null && _lightStage.TryPickLight(_camera, mousePos, out var pickedLightId))
        {
            selection = new SequencerSelection(SequencerSelectionKind.SceneLight, ItemId: pickedLightId);
            return true;
        }

        // 3. Test Sceneries (exact double-sided ray-mesh picking; small tie-break bias keeps
        // characters/props standing on a scenery floor easy to click)
        if (_sceneryStage is not null &&
            _sceneryStage.TryPickScenery(rayOrigin, rayDir, out var pickedSceneryId, out var sceneryDist))
        {
            var sceneryCompareDist = found ? sceneryDist + 0.08f : sceneryDist;
            if (sceneryCompareDist < bestDist)
            {
                selection = new SequencerSelection(SequencerSelectionKind.SceneScenery, ItemId: pickedSceneryId);
                found = true;
            }
        }

        return found;
    }

    private bool TryReadTargetTransform(
        SequencerSelection selection,
        out SequencerSelection resolvedSelection,
        out string targetName,
        out SceneTransform transform,
        out Vector3 pivotWorld,
        out SceneTransformCueTargetKind cueKind,
        out string cueTargetId)
    {
        var project = _getProject();
        var sample = _getLastSample();

        if (selection.Kind == SequencerSelectionKind.TransformCue && selection.TrackId is string cueOwnerId)
        {
            selection = selection.TargetKind switch
            {
                SceneTransformCueTargetKind.Character => new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: cueOwnerId),
                SceneTransformCueTargetKind.Prop => new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: cueOwnerId),
                SceneTransformCueTargetKind.Scenery => new SequencerSelection(SequencerSelectionKind.SceneScenery, ItemId: cueOwnerId),
                SceneTransformCueTargetKind.Light => new SequencerSelection(SequencerSelectionKind.SceneLight, ItemId: cueOwnerId),
                _ => default
            };
        }

        switch (selection.Kind)
        {
            case SequencerSelectionKind.CharacterTrack or SequencerSelectionKind.CharacterLayer
                when selection.TrackId is string tid && project.TryGetCharacterTrack(tid) is CharacterTrack ct:
            {
                resolvedSelection = selection;
                targetName = ct.DisplayName;
                transform = sample is not null && sample.CharactersByTrackId.TryGetValue(tid, out var st)
                    ? st.WorldTransform
                    : ct.InitialTransform;
                pivotWorld = new Vector3(transform.Position.X, transform.Position.Y, transform.Position.Z);
                cueKind = SceneTransformCueTargetKind.Character;
                cueTargetId = tid;
                return true;
            }

            case SequencerSelectionKind.SceneProp
                when selection.ItemId is string pid && project.TryGetProp(pid) is SceneProp prop:
            {
                resolvedSelection = selection;
                targetName = prop.DisplayName;
                transform = sample is not null && sample.PropTransformsById.TryGetValue(pid, out var pt)
                    ? pt
                    : prop.Transform;
                pivotWorld = new Vector3(transform.Position.X, transform.Position.Y, transform.Position.Z);
                cueKind = SceneTransformCueTargetKind.Prop;
                cueTargetId = pid;
                return true;
            }

            case SequencerSelectionKind.SceneScenery
                when selection.ItemId is string scid && project.TryGetScenery(scid) is SceneScenery sc:
            {
                resolvedSelection = selection;
                targetName = sc.DisplayName;
                transform = sample is not null && sample.SceneryTransformsById.TryGetValue(scid, out var sct)
                    ? sct
                    : sc.Transform;
                pivotWorld = new Vector3(transform.Position.X, transform.Position.Y, transform.Position.Z);
                cueKind = SceneTransformCueTargetKind.Scenery;
                cueTargetId = scid;
                return true;
            }

            case SequencerSelectionKind.SceneLight
                when selection.ItemId is string lid && project.TryGetLight(lid) is SceneLight light:
            {
                resolvedSelection = selection;
                targetName = light.DisplayName;
                transform = sample is not null && sample.LightsById.TryGetValue(lid, out var evLight)
                    ? evLight.WorldTransform
                    : light.Transform;
                pivotWorld = new Vector3(transform.Position.X, transform.Position.Y, transform.Position.Z);
                cueKind = SceneTransformCueTargetKind.Light;
                cueTargetId = lid;
                return true;
            }

            default:
                resolvedSelection = default;
                targetName = string.Empty;
                transform = SceneTransform.Identity;
                pivotWorld = Vector3.Zero;
                cueKind = SceneTransformCueTargetKind.Character;
                cueTargetId = string.Empty;
                return false;
        }
    }

    private void ApplyLivePreviewTransform(
        SequencerSelection sel,
        SceneTransform transform,
        bool isCueMode,
        TransformMode activeMode,
        float cueTimeSeconds,
        SceneTransformCueTargetKind cueKind,
        string cueTargetId,
        IReadOnlyList<SceneTransformCue> originalCues)
    {
        if (_batchEntries.Count >= 2)
        {
            foreach (var entry in _batchEntries)
            {
                var entryTransform = ComputeBatchEntryTransform(entry, _originalTransform, transform, activeMode, _pivotWorld);
                ApplySingleLivePreviewTransform(
                    entry.Selection,
                    entryTransform,
                    isCueMode,
                    activeMode,
                    cueTimeSeconds,
                    entry.CueKind,
                    entry.CueTargetId,
                    entry.OriginalCues);
            }

            return;
        }

        ApplySingleLivePreviewTransform(sel, transform, isCueMode, activeMode, cueTimeSeconds, cueKind, cueTargetId, originalCues);
    }

    private static SceneTransform ComputeBatchEntryTransform(
        BatchTransformEntry entry,
        SceneTransform groupOriginal,
        SceneTransform groupCurrent,
        TransformMode mode,
        Vector3 pivotWorld)
    {
        var orig = entry.OriginalTransform;
        if (mode == TransformMode.Move)
        {
            var dx = groupCurrent.Position.X - groupOriginal.Position.X;
            var dy = groupCurrent.Position.Y - groupOriginal.Position.Y;
            var dz = groupCurrent.Position.Z - groupOriginal.Position.Z;
            return orig with
            {
                Position = new SceneVec3(
                    MathF.Round(orig.Position.X + dx, 3),
                    MathF.Round(orig.Position.Y + dy, 3),
                    MathF.Round(orig.Position.Z + dz, 3))
            };
        }

        if (mode == TransformMode.Scale)
        {
            if (entry.ObjectRef.Kind == SceneObjectKind.Light)
                return orig;

            var factor = groupOriginal.Scale > 1e-5f ? groupCurrent.Scale / groupOriginal.Scale : 1f;
            var baseScale = float.IsFinite(orig.Scale) && orig.Scale > 0f ? orig.Scale : 1f;
            var clamped = BatchSceneObjectUpdater.ClampScale(entry.ObjectRef.Kind, baseScale * factor);
            return orig with { Scale = MathF.Round(clamped, 3) };
        }

        if (mode == TransformMode.Rotate)
        {
            var deltaQuat = Basis.FromEuler(
                    new Vector3(
                        Mathf.DegToRad(groupCurrent.PitchDegrees),
                        Mathf.DegToRad(groupCurrent.YawDegrees),
                        Mathf.DegToRad(groupCurrent.RollDegrees)),
                    EulerOrder.Yxz)
                .GetRotationQuaternion()
                .Normalized();

            var origPos = new Vector3(orig.Position.X, orig.Position.Y, orig.Position.Z);
            var rotatedPos = pivotWorld + (deltaQuat * (origPos - pivotWorld));
            var finalRot = (deltaQuat * entry.OriginalRotation).Normalized();
            var eulerRad = new Basis(finalRot).GetEuler(EulerOrder.Yxz);
            return orig with
            {
                Position = new SceneVec3(
                    MathF.Round(rotatedPos.X, 3),
                    MathF.Round(rotatedPos.Y, 3),
                    MathF.Round(rotatedPos.Z, 3)),
                PitchDegrees = CleanDisplayDegrees(Mathf.RadToDeg(eulerRad.X)),
                YawDegrees = CleanDisplayDegrees(Mathf.RadToDeg(eulerRad.Y)),
                RollDegrees = CleanDisplayDegrees(Mathf.RadToDeg(eulerRad.Z))
            };
        }

        return orig;
    }

    private void ApplySingleLivePreviewTransform(
        SequencerSelection sel,
        SceneTransform transform,
        bool isCueMode,
        TransformMode activeMode,
        float cueTimeSeconds,
        SceneTransformCueTargetKind cueKind,
        string cueTargetId,
        IReadOnlyList<SceneTransformCue> originalCues)
    {
        var project = _getProject();
        if (isCueMode)
        {
            var posChannel = activeMode == TransformMode.Move ? transform.Position : (SceneVec3?)null;
            var pitchChannel = activeMode == TransformMode.Rotate ? transform.PitchDegrees : (float?)null;
            var yawChannel = activeMode == TransformMode.Rotate ? transform.YawDegrees : (float?)null;
            var rollChannel = activeMode == TransformMode.Rotate ? transform.RollDegrees : (float?)null;
            var scaleChannel = activeMode == TransformMode.Scale ? transform.Scale : (float?)null;
            var (previewList, _) = TransformCueEvaluator.UpsertMergedCue(
                originalCues,
                cueTimeSeconds,
                posChannel,
                yawChannel,
                scaleChannel,
                pitchDegrees: pitchChannel,
                rollDegrees: rollChannel);
            project.SetTransformCues(cueKind, cueTargetId, previewList);
            return;
        }

        switch (sel.Kind)
        {
            case SequencerSelectionKind.CharacterTrack or SequencerSelectionKind.CharacterLayer
                when sel.TrackId is string tid && project.TryGetCharacterTrack(tid) is CharacterTrack ct:
                project.UpdateCharacterTrack(ct with { InitialTransform = transform });
                break;

            case SequencerSelectionKind.SceneProp
                when sel.ItemId is string pid && project.TryGetProp(pid) is SceneProp prop:
                project.UpdateProp(prop with { Transform = transform });
                break;

            case SequencerSelectionKind.SceneScenery
                when sel.ItemId is string scid && project.TryGetScenery(scid) is SceneScenery sc:
                project.UpdateScenery(sc with { Transform = transform });
                break;

            case SequencerSelectionKind.SceneLight
                when sel.ItemId is string lid && project.TryGetLight(lid) is SceneLight light:
                project.UpdateLight(light with { Transform = transform });
                break;
        }
    }

    private void UpdateGuideVisual()
    {
        if (_mode == TransformMode.Move && _constraint is AxisConstraint.AxisX or AxisConstraint.AxisY or AxisConstraint.AxisZ)
        {
            _guideRoot.Position = _pivotWorld;
            var camDist = MathF.Max(4f, (_camera.GlobalPosition - _pivotWorld).Length());
            var lengthScale = Math.Clamp(camDist / 10f, 1f, 30f);
            var thicknessScale = Math.Clamp(camDist / 8f, 1f, 8f);
            switch (_constraint)
            {
                case AxisConstraint.AxisX:
                    _axisLineMesh.Scale = new Vector3(lengthScale, thicknessScale, thicknessScale);
                    _axisLineMesh.Rotation = Vector3.Zero;
                    SetAxisColor(new Color(0.98f, 0.30f, 0.30f, 0.92f));
                    break;
                case AxisConstraint.AxisY:
                    _axisLineMesh.Scale = new Vector3(lengthScale, thicknessScale, thicknessScale);
                    _axisLineMesh.Rotation = new Vector3(0f, 0f, Mathf.Pi * 0.5f);
                    SetAxisColor(new Color(0.32f, 0.94f, 0.42f, 0.92f));
                    break;
                case AxisConstraint.AxisZ:
                    _axisLineMesh.Scale = new Vector3(lengthScale, thicknessScale, thicknessScale);
                    _axisLineMesh.Rotation = new Vector3(0f, Mathf.Pi * 0.5f, 0f);
                    SetAxisColor(new Color(0.32f, 0.62f, 1.0f, 0.92f));
                    break;
            }

            _guideRoot.Visible = true;
        }
        else if (_mode == TransformMode.Rotate)
        {
            if (_rotationConstraint is RotationConstraint.ViewAxis or RotationConstraint.Trackball)
            {
                _guideRoot.Visible = false;
            }
            else
            {
                _guideRoot.Position = _pivotWorld;
                var camDist = MathF.Max(4f, (_camera.GlobalPosition - _pivotWorld).Length());
                var lengthScale = Math.Clamp(camDist / 10f, 1f, 30f);
                var thicknessScale = Math.Clamp(camDist / 8f, 1f, 8f);
                var axisWorld = ResolveRotationAxisWorld(_rotationConstraint);
                _axisLineMesh.Basis = BuildBasisAlignedAlongX(axisWorld)
                    .Scaled(new Vector3(lengthScale, thicknessScale, thicknessScale));

                var color = _rotationConstraint switch
                {
                    RotationConstraint.AxisX or RotationConstraint.LocalAxisX => new Color(0.98f, 0.30f, 0.30f, 0.92f),
                    RotationConstraint.AxisY or RotationConstraint.LocalAxisY => new Color(0.32f, 0.94f, 0.42f, 0.92f),
                    _ => new Color(0.32f, 0.62f, 1.0f, 0.92f)
                };
                SetAxisColor(color);
                _guideRoot.Visible = true;
            }
        }
        else if (_mode == TransformMode.Scale)
        {
            _guideRoot.Position = _pivotWorld;
            _axisLineMesh.Scale = new Vector3(0.18f, 1.4f, 1.4f);
            _axisLineMesh.Rotation = new Vector3(0f, 0f, Mathf.Pi * 0.5f);
            SetAxisColor(new Color(0.28f, 0.84f, 1.0f, 0.88f));
            _guideRoot.Visible = true;
        }
        else
        {
            _guideRoot.Visible = false;
        }
    }

    private static Basis BuildBasisAlignedAlongX(Vector3 axisX)
    {
        var x = axisX.LengthSquared() > 1e-6f ? axisX.Normalized() : Vector3.Right;
        var upRef = MathF.Abs(x.Dot(Vector3.Up)) < 0.95f ? Vector3.Up : Vector3.Back;
        var z = x.Cross(upRef).Normalized();
        var y = z.Cross(x).Normalized();
        return new Basis(x, y, z);
    }

    private void SetAxisColor(Color color)
    {
        _axisLineMat.AlbedoColor = color;
        _axisLineMat.Emission = color;
    }

    private void UpdateHudText()
    {
        var numTag = string.IsNullOrEmpty(_numericBuffer) ? string.Empty : $"  [Typed: {_numericBuffer}]";
        var cueTag = _isKeyingTransformCue ? $" [Cue @ {_keyCueTimeSeconds:0.00}s]" : string.Empty;
        if (_mode == TransformMode.Move)
        {
            var dx = _currentTransform.Position.X - _originalTransform.Position.X;
            var dy = _currentTransform.Position.Y - _originalTransform.Position.Y;
            var dz = _currentTransform.Position.Z - _originalTransform.Position.Z;
            var axisTag = _constraint switch
            {
                AxisConstraint.AxisX => "X",
                AxisConstraint.AxisY => "Y",
                AxisConstraint.AxisZ => "Z",
                AxisConstraint.PlaneYZ => "YZ",
                AxisConstraint.PlaneXY => "XY",
                _ => "XZ"
            };
            _hudLabel.Text =
                $"Move '{_targetName}'{cueTag} [{axisTag}]  dX:{dx:+0.00;-0.00;0.00}m  dY:{dy:+0.00;-0.00;0.00}m  dZ:{dz:+0.00;-0.00;0.00}m{numTag}   |   X/Y/Z axis · Ctrl snap · LMB/Enter confirm · RMB/Esc cancel";
        }
        else if (_mode == TransformMode.Rotate)
        {
            var axisTag = _rotationConstraint switch
            {
                RotationConstraint.Trackball => "Trackball",
                RotationConstraint.AxisX => "X",
                RotationConstraint.AxisY => "Y",
                RotationConstraint.AxisZ => "Z",
                RotationConstraint.LocalAxisX => "Local X",
                RotationConstraint.LocalAxisY => "Local Y",
                RotationConstraint.LocalAxisZ => "Local Z",
                _ => "View"
            };
            _hudLabel.Text =
                $"Rotate '{_targetName}'{cueTag} [{axisTag}]  X:{_currentTransform.PitchDegrees:0.0}deg  Y:{_currentTransform.YawDegrees:0.0}deg  Z:{_currentTransform.RollDegrees:0.0}deg (d{_lastRotateDeltaDeg:+0.0;-0.0;0.0}deg){numTag}   |   X/Y/Z axis (2x local) · R trackball · Type angle · Ctrl 15deg snap · LMB/Enter confirm · RMB/Esc cancel";
        }
        else if (_mode == TransformMode.Scale)
        {
            var factor = _originalTransform.Scale > 1e-5f
                ? _currentTransform.Scale / _originalTransform.Scale
                : 1f;
            _hudLabel.Text =
                $"Scale '{_targetName}'{cueTag}  {_currentTransform.Scale:0.000}x (x{factor:0.00}){numTag}   |   Type factor · Ctrl snap · LMB/Enter confirm · RMB/Esc cancel";
        }
    }

    private static float ClampScaleForSelection(SequencerSelection sel, float scale)
    {
        if (!float.IsFinite(scale))
            return 1f;

        return sel.Kind switch
        {
            SequencerSelectionKind.CharacterTrack or SequencerSelectionKind.CharacterLayer => Math.Clamp(scale, 0.05f, 100.0f),
            _ => Math.Clamp(scale, 0.001f, 1000.0f)
        };
    }

    private static bool RayIntersectsAabb(Vector3 origin, Vector3 dir, Vector3 min, Vector3 max, out float tNear)
    {
        tNear = float.NegativeInfinity;
        var tFar = float.PositiveInfinity;

        for (var axis = 0; axis < 3; axis++)
        {
            var o = origin[axis];
            var d = dir[axis];
            var bMin = min[axis];
            var bMax = max[axis];

            if (MathF.Abs(d) < 1e-6f)
            {
                if (o < bMin || o > bMax)
                    return false;
            }
            else
            {
                var invD = 1f / d;
                var t1 = (bMin - o) * invD;
                var t2 = (bMax - o) * invD;
                if (t1 > t2) (t1, t2) = (t2, t1);
                if (t1 > tNear) tNear = t1;
                if (t2 < tFar) tFar = t2;
                if (tNear > tFar || tFar < 0f)
                    return false;
            }
        }

        if (tNear < 0f)
            tNear = tFar;
        return tNear >= 0f;
    }

    private static bool TryExtractDigit(Key key, out char digit)
    {
        if (key is >= Key.Key0 and <= Key.Key9)
        {
            digit = (char)('0' + (key - Key.Key0));
            return true;
        }

        if (key is >= Key.Kp0 and <= Key.Kp9)
        {
            digit = (char)('0' + (key - Key.Kp0));
            return true;
        }

        digit = default;
        return false;
    }

    private static float NormalizeDegrees(float deg)
    {
        return ((deg % 360f) + 540f) % 360f - 180f;
    }
}
