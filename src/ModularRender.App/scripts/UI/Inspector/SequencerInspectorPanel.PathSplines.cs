using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

public sealed partial class SequencerInspectorPanel
{
    private static readonly PathSplineCurveKind[] SplineCurveOrder =
    [
        PathSplineCurveKind.CatmullRom,
        PathSplineCurveKind.CubicBezier,
        PathSplineCurveKind.Linear
    ];

    private static readonly PathEasingKind[] SplineEasingOrder =
    [
        PathEasingKind.EaseInOut,
        PathEasingKind.Linear,
        PathEasingKind.EaseIn,
        PathEasingKind.EaseOut,
        PathEasingKind.SmootherStep
    ];

    private static readonly PathLoopMode[] SplineLoopModeOrder =
    [
        PathLoopMode.HoldEnd,
        PathLoopMode.Loop,
        PathLoopMode.PingPong
    ];

    // Motion Path Spline section (shared by Character/Prop PathSplines and CameraShot DollyPath)
    private VBoxContainer _pathBox = null!;
    private VBoxContainer _pathOwnerTimingBox = null!;
    private LineEdit _pathLabelEdit = null!;
    private CheckBox _pathEnabledCheck = null!;
    private SpinBox _pathStartSpin = null!;
    private SpinBox _pathDurationSpin = null!;
    private OptionButton _pathCurveOption = null!;
    private OptionButton _pathEasingOption = null!;
    private CheckBox _pathClosedLoopCheck = null!;
    private OptionButton _pathLoopModeOption = null!;
    private VBoxContainer _pathOrientBox = null!;
    private CheckBox _pathOrientCheck = null!;
    private CheckBox _pathPitchCheck = null!;
    private SpinBox _pathYawOffsetSpin = null!;
    private SpinBox _pathBankSpin = null!;
    private Label _pathMetricsLabel = null!;
    private OptionButton _pathWaypointOption = null!;
    private SpinBox _pathWpXSpin = null!;
    private SpinBox _pathWpYSpin = null!;
    private SpinBox _pathWpZSpin = null!;
    private SpinBox _pathWpRollSpin = null!;
    private VBoxContainer _pathBezierHandlesBox = null!;
    private SpinBox _pathInXSpin = null!;
    private SpinBox _pathInYSpin = null!;
    private SpinBox _pathInZSpin = null!;
    private SpinBox _pathOutXSpin = null!;
    private SpinBox _pathOutYSpin = null!;
    private SpinBox _pathOutZSpin = null!;
    private Button _pathDeleteWpBtn = null!;
    private Button _pathAutoSmoothBtn = null!;
    private Button _pathCaptureCamWpBtn = null!;
    private Button _pathDeleteBtn = null!;

    private PathSplineOwnerKind _activePathOwnerKind;
    private string? _activePathOwnerId;
    private string? _activePathId;
    private int _selectedPathWaypointIndex;

    public event Action<PathSplineOwnerKind, string, string, int>? PathWaypointSelected;

    public void SelectPathWaypointFromViewport(PathSplineOwnerKind ownerKind, string ownerId, string pathId, int waypointIndex)
    {
        _activePathOwnerKind = ownerKind;
        _activePathOwnerId = ownerId;
        _activePathId = pathId;
        _selectedPathWaypointIndex = Math.Max(0, waypointIndex);
        if (_pathBox.Visible)
            Refresh();
    }

    private void BuildPathSplineSection(VBoxContainer root)
    {
        _pathBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        root.AddChild(_pathBox);

        _pathOwnerTimingBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _pathBox.AddChild(_pathOwnerTimingBox);

        _pathLabelEdit = new LineEdit { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _pathLabelEdit.TextSubmitted += _ => ApplyPathSplineFromUi();
        _pathLabelEdit.FocusExited += () => ApplyPathSplineFromUi();
        _pathOwnerTimingBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_label"), _pathLabelEdit));

        _pathEnabledCheck = new CheckBox { Text = Loc.T("sequencer_inspector.path_enabled") };
        _pathEnabledCheck.Toggled += _ => ApplyPathSplineFromUi();
        _pathOwnerTimingBox.AddChild(_pathEnabledCheck);

        _pathStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 600.0, Step = 0.05, Format = "%s s", AllowGreater = true };
        _pathStartSpin.ValueChanged += _ => ApplyPathSplineFromUi();
        _pathOwnerTimingBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_start"), _pathStartSpin));

        _pathDurationSpin = new SpinBox { MinValue = 0.1, MaxValue = 600.0, Step = 0.05, Format = "%s s", AllowGreater = true };
        _pathDurationSpin.ValueChanged += _ => ApplyPathSplineFromUi();
        _pathOwnerTimingBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_duration"), _pathDurationSpin));

        _pathBox.AddChild(new HSeparator());

        _pathCurveOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _pathCurveOption.AddItem(Loc.T("sequencer_inspector.path_curve_catmull"));
        _pathCurveOption.AddItem(Loc.T("sequencer_inspector.path_curve_bezier"));
        _pathCurveOption.AddItem(Loc.T("sequencer_inspector.path_curve_linear"));
        _pathCurveOption.ItemSelected += _ => ApplyPathSplineFromUi(convertHandlesIfBezier: true);
        _pathBox.AddChild(MakeRow(Loc.T("sequencer_inspector.path_field_curve"), _pathCurveOption));

        _pathEasingOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _pathEasingOption.AddItem(Loc.T("sequencer_inspector.path_easing_ease_in_out"));
        _pathEasingOption.AddItem(Loc.T("sequencer_inspector.path_easing_linear"));
        _pathEasingOption.AddItem(Loc.T("sequencer_inspector.path_easing_ease_in"));
        _pathEasingOption.AddItem(Loc.T("sequencer_inspector.path_easing_ease_out"));
        _pathEasingOption.AddItem(Loc.T("sequencer_inspector.path_easing_smoother"));
        _pathEasingOption.ItemSelected += _ => ApplyPathSplineFromUi();
        _pathBox.AddChild(MakeRow(Loc.T("sequencer_inspector.path_field_easing"), _pathEasingOption));

        _pathClosedLoopCheck = new CheckBox { Text = Loc.T("sequencer_inspector.path_closed_loop") };
        _pathClosedLoopCheck.Toggled += _ => ApplyPathSplineFromUi();
        _pathBox.AddChild(_pathClosedLoopCheck);

        _pathLoopModeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _pathLoopModeOption.AddItem(Loc.T("sequencer_inspector.path_loop_hold"));
        _pathLoopModeOption.AddItem(Loc.T("sequencer_inspector.path_loop_repeat"));
        _pathLoopModeOption.AddItem(Loc.T("sequencer_inspector.path_loop_pingpong"));
        _pathLoopModeOption.ItemSelected += _ => ApplyPathSplineFromUi();
        _pathBox.AddChild(MakeRow(Loc.T("sequencer_inspector.path_field_loop_mode"), _pathLoopModeOption));

        _pathOrientBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _pathBox.AddChild(_pathOrientBox);

        _pathOrientCheck = new CheckBox { Text = Loc.T("sequencer_inspector.path_orient_to_path") };
        _pathOrientCheck.Toggled += _ => ApplyPathSplineFromUi();
        _pathOrientBox.AddChild(_pathOrientCheck);

        _pathPitchCheck = new CheckBox { Text = Loc.T("sequencer_inspector.path_orient_pitch") };
        _pathPitchCheck.Toggled += _ => ApplyPathSplineFromUi();
        _pathOrientBox.AddChild(_pathPitchCheck);

        _pathYawOffsetSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _pathYawOffsetSpin.ValueChanged += _ => ApplyPathSplineFromUi();
        _pathOrientBox.AddChild(MakeRow(Loc.T("sequencer_inspector.path_field_yaw_offset"), _pathYawOffsetSpin));

        _pathBankSpin = new SpinBox { MinValue = -45.0, MaxValue = 45.0, Step = 1.0, Format = "%s deg" };
        _pathBankSpin.ValueChanged += _ => ApplyPathSplineFromUi();
        _pathOrientBox.AddChild(MakeRow(Loc.T("sequencer_inspector.path_field_bank"), _pathBankSpin));

        _pathMetricsLabel = new Label
        {
            Text = string.Empty,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        _pathBox.AddChild(_pathMetricsLabel);

        var hintLbl = new Label
        {
            Text = Loc.T("sequencer_inspector.path_viewport_hint"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        _pathBox.AddChild(hintLbl);

        _pathBox.AddChild(new HSeparator());

        _pathBox.AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.path_waypoints_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _pathWaypointOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _pathWaypointOption.ItemSelected += idx =>
        {
            if (_suppressEvents)
                return;

            _selectedPathWaypointIndex = Math.Max(0, (int)idx);
            if (_activePathOwnerId is not null && _activePathId is not null)
                PathWaypointSelected?.Invoke(_activePathOwnerKind, _activePathOwnerId, _activePathId, _selectedPathWaypointIndex);
            RefreshSelectedPathWaypointFields();
        };
        _pathBox.AddChild(MakeRow(Loc.T("sequencer_inspector.path_field_waypoint"), _pathWaypointOption));

        _pathWpXSpin = CreatePathCoordSpin();
        _pathWpYSpin = CreatePathCoordSpin();
        _pathWpZSpin = CreatePathCoordSpin();
        _pathWpRollSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 1.0, Format = "%s deg" };
        _pathWpRollSpin.ValueChanged += _ => ApplySelectedWaypointFromUi();

        _pathBox.AddChild(MakeRow("Pos X", _pathWpXSpin));
        _pathBox.AddChild(MakeRow("Pos Y", _pathWpYSpin));
        _pathBox.AddChild(MakeRow("Pos Z", _pathWpZSpin));
        _pathBox.AddChild(MakeRow(Loc.T("sequencer_inspector.path_field_wp_roll"), _pathWpRollSpin));

        _pathBezierHandlesBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _pathBox.AddChild(_pathBezierHandlesBox);

        _pathBezierHandlesBox.AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.path_bezier_handles_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        });

        _pathInXSpin = CreatePathCoordSpin();
        _pathInYSpin = CreatePathCoordSpin();
        _pathInZSpin = CreatePathCoordSpin();
        _pathOutXSpin = CreatePathCoordSpin();
        _pathOutYSpin = CreatePathCoordSpin();
        _pathOutZSpin = CreatePathCoordSpin();

        _pathBezierHandlesBox.AddChild(MakeRow("In X", _pathInXSpin));
        _pathBezierHandlesBox.AddChild(MakeRow("In Y", _pathInYSpin));
        _pathBezierHandlesBox.AddChild(MakeRow("In Z", _pathInZSpin));
        _pathBezierHandlesBox.AddChild(MakeRow("Out X", _pathOutXSpin));
        _pathBezierHandlesBox.AddChild(MakeRow("Out Y", _pathOutYSpin));
        _pathBezierHandlesBox.AddChild(MakeRow("Out Z", _pathOutZSpin));

        var wpActions = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var appendWpBtn = new Button { Text = Loc.T("sequencer_inspector.path_append_wp") };
        appendWpBtn.Pressed += OnAppendPathWaypointPressed;
        wpActions.AddChild(appendWpBtn);

        var insertWpBtn = new Button { Text = Loc.T("sequencer_inspector.path_insert_wp") };
        insertWpBtn.Pressed += OnInsertPathWaypointAfterPressed;
        wpActions.AddChild(insertWpBtn);

        _pathDeleteWpBtn = new Button { Text = Loc.T("sequencer_inspector.path_delete_wp") };
        _pathDeleteWpBtn.Pressed += OnDeletePathWaypointPressed;
        wpActions.AddChild(_pathDeleteWpBtn);

        var reverseBtn = new Button { Text = Loc.T("sequencer_inspector.path_reverse") };
        reverseBtn.Pressed += OnReversePathPressed;
        wpActions.AddChild(reverseBtn);

        var flattenBtn = new Button { Text = Loc.T("sequencer_inspector.path_flatten_y") };
        flattenBtn.Pressed += OnFlattenPathYPressed;
        wpActions.AddChild(flattenBtn);

        _pathAutoSmoothBtn = new Button { Text = Loc.T("sequencer_inspector.path_auto_smooth") };
        _pathAutoSmoothBtn.Pressed += OnAutoSmoothBezierHandlesPressed;
        wpActions.AddChild(_pathAutoSmoothBtn);

        _pathCaptureCamWpBtn = new Button { Text = Loc.T("sequencer_inspector.path_capture_cam_wp"), Visible = false };
        _pathCaptureCamWpBtn.Pressed += OnCaptureViewportCameraAsWaypointPressed;
        wpActions.AddChild(_pathCaptureCamWpBtn);

        _pathBox.AddChild(wpActions);

        _pathDeleteBtn = new Button { Text = Loc.T("sequencer_inspector.path_delete") };
        _pathDeleteBtn.Pressed += () =>
        {
            if (_project is null || _activePathOwnerId is null || _activePathId is null ||
                _activePathOwnerKind == PathSplineOwnerKind.CameraShot)
            {
                return;
            }

            _history.Execute(
                new RemovePathSplineCommand(_project, _activePathOwnerKind, _activePathOwnerId, _activePathId),
                allowMerge: false);
            SelectionDeleted?.Invoke();
        };
        _pathBox.AddChild(_pathDeleteBtn);
    }

    private SpinBox CreatePathCoordSpin()
    {
        var sp = new SpinBox
        {
            MinValue = -500.0,
            MaxValue = 500.0,
            Step = 0.05,
            Format = "%s m",
            AllowGreater = true,
            AllowLesser = true
        };
        sp.ValueChanged += _ => ApplySelectedWaypointFromUi();
        return sp;
    }

    private void RefreshPathSplineInspector()
    {
        if (_project is null || _selection.TrackId is not string ownerId || _selection.ItemId is not string pathId)
        {
            _emptyLabel.Visible = true;
            return;
        }

        var ownerKind = _selection.TargetKind == SceneTransformCueTargetKind.Prop
            ? PathSplineOwnerKind.Prop
            : PathSplineOwnerKind.Character;

        var spline = _project.TryGetPathSpline(ownerKind, ownerId, pathId);
        if (spline is null)
        {
            _emptyLabel.Visible = true;
            return;
        }

        var ownerName = ownerKind == PathSplineOwnerKind.Prop
            ? (_project.TryGetProp(ownerId)?.DisplayName ?? ownerId)
            : (_project.TryGetCharacterTrack(ownerId)?.DisplayName ?? ownerId);

        _headerLabel.Text = Loc.Format("sequencer_inspector.header_path_spline", spline.EffectiveLabel, ownerName);
        PopulatePathSplineSection(ownerKind, ownerId, spline, effectiveDuration: spline.DurationSeconds, isCameraDolly: false);
    }

    private void PopulatePathSplineSection(
        PathSplineOwnerKind ownerKind,
        string ownerId,
        MotionPathSpline spline,
        float effectiveDuration,
        bool isCameraDolly)
    {
        _activePathOwnerKind = ownerKind;
        _activePathOwnerId = ownerId;
        _activePathId = spline.PathId;

        _pathBox.Visible = true;
        _pathOwnerTimingBox.Visible = !isCameraDolly;
        _pathOrientBox.Visible = !isCameraDolly;
        _pathDeleteBtn.Visible = !isCameraDolly;
        _pathCaptureCamWpBtn.Visible = isCameraDolly;

        _pathLabelEdit.Text = spline.EffectiveLabel;
        _pathEnabledCheck.ButtonPressed = spline.Enabled;
        _pathStartSpin.Value = spline.StartTime;
        _pathDurationSpin.Value = spline.DurationSeconds;

        var curveIdx = Array.IndexOf(SplineCurveOrder, spline.CurveKind);
        _pathCurveOption.Selected = curveIdx >= 0 ? curveIdx : 0;

        var easeIdx = Array.IndexOf(SplineEasingOrder, spline.Easing);
        _pathEasingOption.Selected = easeIdx >= 0 ? easeIdx : 0;

        _pathClosedLoopCheck.ButtonPressed = spline.ClosedLoop;

        var loopIdx = Array.IndexOf(SplineLoopModeOrder, spline.LoopMode);
        _pathLoopModeOption.Selected = loopIdx >= 0 ? loopIdx : 0;

        _pathOrientCheck.ButtonPressed = spline.OrientToPath;
        _pathPitchCheck.ButtonPressed = spline.OrientPitch;
        _pathPitchCheck.Disabled = !spline.OrientToPath;
        _pathYawOffsetSpin.Value = spline.YawOffsetDegrees;
        _pathYawOffsetSpin.Editable = spline.OrientToPath;
        _pathBankSpin.Value = spline.BankStrength;
        _pathBankSpin.Editable = spline.OrientToPath;

        var totalLen = PathSplineEvaluator.ComputeTotalLength(spline);
        var avgSpeed = effectiveDuration > 1e-4f ? totalLen / effectiveDuration : 0f;
        _pathMetricsLabel.Text = Loc.Format("sequencer_inspector.path_metrics", totalLen, avgSpeed, spline.Waypoints.Count);

        _pathWaypointOption.Clear();
        for (var i = 0; i < spline.Waypoints.Count; i++)
            _pathWaypointOption.AddItem(Loc.Format("sequencer_inspector.path_wp_item", i + 1, spline.Waypoints.Count));

        if (spline.Waypoints.Count > 0)
        {
            _selectedPathWaypointIndex = Math.Clamp(_selectedPathWaypointIndex, 0, spline.Waypoints.Count - 1);
            _pathWaypointOption.Selected = _selectedPathWaypointIndex;
        }
        else
        {
            _selectedPathWaypointIndex = 0;
        }

        _pathDeleteWpBtn.Disabled = spline.Waypoints.Count <= 2;
        _pathAutoSmoothBtn.Visible = spline.CurveKind == PathSplineCurveKind.CubicBezier;
        _pathBezierHandlesBox.Visible = spline.CurveKind == PathSplineCurveKind.CubicBezier;

        RefreshSelectedPathWaypointFields(spline);
    }

    private void RefreshSelectedPathWaypointFields(MotionPathSpline? explicitSpline = null)
    {
        var spline = explicitSpline ?? ResolveActivePathSpline();
        if (spline is null || spline.Waypoints.Count == 0)
            return;

        var idx = Math.Clamp(_selectedPathWaypointIndex, 0, spline.Waypoints.Count - 1);
        var wp = spline.Waypoints[idx];

        var prevSuppress = _suppressEvents;
        _suppressEvents = true;
        try
        {
            _pathWpXSpin.Value = wp.Position.X;
            _pathWpYSpin.Value = wp.Position.Y;
            _pathWpZSpin.Value = wp.Position.Z;
            _pathWpRollSpin.Value = wp.RollDegrees;

            _pathInXSpin.Value = wp.HandleIn.X;
            _pathInYSpin.Value = wp.HandleIn.Y;
            _pathInZSpin.Value = wp.HandleIn.Z;
            _pathOutXSpin.Value = wp.HandleOut.X;
            _pathOutYSpin.Value = wp.HandleOut.Y;
            _pathOutZSpin.Value = wp.HandleOut.Z;
        }
        finally
        {
            _suppressEvents = prevSuppress;
        }
    }

    private MotionPathSpline? ResolveActivePathSpline()
    {
        if (_project is null || string.IsNullOrWhiteSpace(_activePathOwnerId))
            return null;

        return _project.TryGetPathSpline(_activePathOwnerKind, _activePathOwnerId, _activePathId);
    }

    private void ApplyPathSplineFromUi(bool convertHandlesIfBezier = false)
    {
        if (_suppressEvents || _project is null || string.IsNullOrWhiteSpace(_activePathOwnerId))
            return;

        var existing = ResolveActivePathSpline();
        if (existing is null)
            return;

        var curveKind = SplineCurveOrder[Math.Clamp(_pathCurveOption.Selected, 0, SplineCurveOrder.Length - 1)];
        var easing = SplineEasingOrder[Math.Clamp(_pathEasingOption.Selected, 0, SplineEasingOrder.Length - 1)];
        var loopMode = SplineLoopModeOrder[Math.Clamp(_pathLoopModeOption.Selected, 0, SplineLoopModeOrder.Length - 1)];
        var closedLoop = _pathClosedLoopCheck.ButtonPressed;

        var waypoints = existing.Waypoints;
        if (convertHandlesIfBezier &&
            curveKind == PathSplineCurveKind.CubicBezier &&
            existing.CurveKind != PathSplineCurveKind.CubicBezier)
        {
            waypoints = PathSplineEvaluator.ComputeAutoSmoothBezierHandles(existing.Waypoints, closedLoop);
        }

        var updated = existing with
        {
            Label = _activePathOwnerKind == PathSplineOwnerKind.CameraShot
                ? existing.Label
                : (string.IsNullOrWhiteSpace(_pathLabelEdit.Text) ? existing.Label : _pathLabelEdit.Text.Trim()),
            Enabled = _activePathOwnerKind == PathSplineOwnerKind.CameraShot || _pathEnabledCheck.ButtonPressed,
            StartTime = _activePathOwnerKind == PathSplineOwnerKind.CameraShot
                ? existing.StartTime
                : MathF.Max(0f, (float)_pathStartSpin.Value),
            DurationSeconds = _activePathOwnerKind == PathSplineOwnerKind.CameraShot
                ? existing.DurationSeconds
                : MathF.Max(0.1f, (float)_pathDurationSpin.Value),
            CurveKind = curveKind,
            Easing = easing,
            ClosedLoop = closedLoop,
            LoopMode = loopMode,
            OrientToPath = _activePathOwnerKind == PathSplineOwnerKind.CameraShot || _pathOrientCheck.ButtonPressed,
            OrientPitch = _activePathOwnerKind != PathSplineOwnerKind.CameraShot && _pathPitchCheck.ButtonPressed,
            YawOffsetDegrees = _activePathOwnerKind == PathSplineOwnerKind.CameraShot ? 0f : (float)_pathYawOffsetSpin.Value,
            BankStrength = _activePathOwnerKind == PathSplineOwnerKind.CameraShot ? 0f : (float)_pathBankSpin.Value,
            Waypoints = waypoints
        };

        if (updated != existing)
            _history.Execute(new UpdatePathSplineCommand(_project, _activePathOwnerKind, _activePathOwnerId, updated));
    }

    private void ApplySelectedWaypointFromUi()
    {
        if (_suppressEvents || _project is null || string.IsNullOrWhiteSpace(_activePathOwnerId))
            return;

        var existing = ResolveActivePathSpline();
        if (existing is null || existing.Waypoints.Count == 0)
            return;

        var idx = Math.Clamp(_selectedPathWaypointIndex, 0, existing.Waypoints.Count - 1);
        var list = existing.Waypoints.ToArray();
        var wp = list[idx];

        list[idx] = wp with
        {
            Position = new SceneVec3((float)_pathWpXSpin.Value, (float)_pathWpYSpin.Value, (float)_pathWpZSpin.Value),
            RollDegrees = (float)_pathWpRollSpin.Value,
            HandleIn = new SceneVec3((float)_pathInXSpin.Value, (float)_pathInYSpin.Value, (float)_pathInZSpin.Value),
            HandleOut = new SceneVec3((float)_pathOutXSpin.Value, (float)_pathOutYSpin.Value, (float)_pathOutZSpin.Value)
        };

        var updated = existing with { Waypoints = list };
        if (updated != existing)
            _history.Execute(new UpdatePathSplineCommand(_project, _activePathOwnerKind, _activePathOwnerId, updated));
    }

    private void OnAppendPathWaypointPressed()
    {
        if (_project is null || string.IsNullOrWhiteSpace(_activePathOwnerId))
            return;

        var existing = ResolveActivePathSpline();
        if (existing is null || existing.Waypoints.Count == 0)
            return;

        var last = existing.Waypoints[^1].Position;
        var dir = existing.Waypoints.Count >= 2
            ? (last - existing.Waypoints[^2].Position).Normalized()
            : new SceneVec3(0f, 0f, 1f);
        if (dir.Length < 1e-4f)
            dir = new SceneVec3(0f, 0f, 1f);

        var nextPos = last + (dir * 1.6f);
        var list = existing.Waypoints.ToList();
        list.Add(new PathSplineWaypoint { Position = nextPos });
        var smoothed = PathSplineEvaluator.ComputeAutoSmoothBezierHandles(list, existing.ClosedLoop);

        _selectedPathWaypointIndex = smoothed.Length - 1;
        _history.Execute(
            new UpdatePathSplineCommand(_project, _activePathOwnerKind, _activePathOwnerId, existing with { Waypoints = smoothed }),
            allowMerge: false);
        PathWaypointSelected?.Invoke(_activePathOwnerKind, _activePathOwnerId, existing.PathId, _selectedPathWaypointIndex);
    }

    private void OnInsertPathWaypointAfterPressed()
    {
        if (_project is null || string.IsNullOrWhiteSpace(_activePathOwnerId))
            return;

        var existing = ResolveActivePathSpline();
        if (existing is null || existing.Waypoints.Count < 2)
            return;

        var idx = Math.Clamp(_selectedPathWaypointIndex, 0, existing.Waypoints.Count - 1);
        var nextIdx = idx < existing.Waypoints.Count - 1 ? idx + 1 : idx - 1;
        var insertAt = idx < existing.Waypoints.Count - 1 ? idx + 1 : idx;
        var midPos = SceneVec3.Lerp(existing.Waypoints[idx].Position, existing.Waypoints[nextIdx].Position, 0.5f);

        var list = existing.Waypoints.ToList();
        list.Insert(insertAt, new PathSplineWaypoint { Position = midPos });
        var smoothed = PathSplineEvaluator.ComputeAutoSmoothBezierHandles(list, existing.ClosedLoop);

        _selectedPathWaypointIndex = insertAt;
        _history.Execute(
            new UpdatePathSplineCommand(_project, _activePathOwnerKind, _activePathOwnerId, existing with { Waypoints = smoothed }),
            allowMerge: false);
        PathWaypointSelected?.Invoke(_activePathOwnerKind, _activePathOwnerId, existing.PathId, _selectedPathWaypointIndex);
    }

    private void OnDeletePathWaypointPressed()
    {
        if (_project is null || string.IsNullOrWhiteSpace(_activePathOwnerId))
            return;

        var existing = ResolveActivePathSpline();
        if (existing is null || existing.Waypoints.Count <= 2)
            return;

        var idx = Math.Clamp(_selectedPathWaypointIndex, 0, existing.Waypoints.Count - 1);
        var list = existing.Waypoints.ToList();
        list.RemoveAt(idx);
        var smoothed = existing.CurveKind == PathSplineCurveKind.CubicBezier
            ? PathSplineEvaluator.ComputeAutoSmoothBezierHandles(list, existing.ClosedLoop)
            : list.ToArray();

        _selectedPathWaypointIndex = Math.Clamp(idx, 0, smoothed.Length - 1);
        _history.Execute(
            new UpdatePathSplineCommand(_project, _activePathOwnerKind, _activePathOwnerId, existing with { Waypoints = smoothed }),
            allowMerge: false);
        PathWaypointSelected?.Invoke(_activePathOwnerKind, _activePathOwnerId, existing.PathId, _selectedPathWaypointIndex);
    }

    private void OnReversePathPressed()
    {
        if (_project is null || string.IsNullOrWhiteSpace(_activePathOwnerId))
            return;

        var existing = ResolveActivePathSpline();
        if (existing is null || existing.Waypoints.Count < 2)
            return;

        var reversed = existing.Waypoints
            .Reverse()
            .Select(wp => wp with
            {
                HandleIn = wp.HandleOut,
                HandleOut = wp.HandleIn,
                RollDegrees = -wp.RollDegrees
            })
            .ToArray();

        _history.Execute(
            new UpdatePathSplineCommand(_project, _activePathOwnerKind, _activePathOwnerId, existing with { Waypoints = reversed }),
            allowMerge: false);
    }

    private void OnFlattenPathYPressed()
    {
        if (_project is null || string.IsNullOrWhiteSpace(_activePathOwnerId))
            return;

        var existing = ResolveActivePathSpline();
        if (existing is null || existing.Waypoints.Count == 0)
            return;

        var flattened = existing.Waypoints
            .Select(wp => wp with
            {
                Position = new SceneVec3(wp.Position.X, 0f, wp.Position.Z),
                HandleIn = new SceneVec3(wp.HandleIn.X, 0f, wp.HandleIn.Z),
                HandleOut = new SceneVec3(wp.HandleOut.X, 0f, wp.HandleOut.Z)
            })
            .ToArray();

        _history.Execute(
            new UpdatePathSplineCommand(_project, _activePathOwnerKind, _activePathOwnerId, existing with { Waypoints = flattened }),
            allowMerge: false);
    }

    private void OnAutoSmoothBezierHandlesPressed()
    {
        if (_project is null || string.IsNullOrWhiteSpace(_activePathOwnerId))
            return;

        var existing = ResolveActivePathSpline();
        if (existing is null || existing.Waypoints.Count < 2)
            return;

        var smoothed = PathSplineEvaluator.ComputeAutoSmoothBezierHandles(existing.Waypoints, existing.ClosedLoop);
        _history.Execute(
            new UpdatePathSplineCommand(_project, _activePathOwnerKind, _activePathOwnerId, existing with { Waypoints = smoothed }),
            allowMerge: false);
    }

    private void OnCaptureViewportCameraAsWaypointPressed()
    {
        if (_project is null || string.IsNullOrWhiteSpace(_activePathOwnerId) || _activePathOwnerKind != PathSplineOwnerKind.CameraShot)
            return;

        var existing = ResolveActivePathSpline();
        if (existing is null)
            return;

        var (camPos, _, _) = _captureViewportCamera();
        var list = existing.Waypoints.ToList();
        list.Add(new PathSplineWaypoint
        {
            Position = new SceneVec3(MathF.Round(camPos.X, 3), MathF.Round(camPos.Y, 3), MathF.Round(camPos.Z, 3))
        });
        var smoothed = PathSplineEvaluator.ComputeAutoSmoothBezierHandles(list, existing.ClosedLoop);

        _selectedPathWaypointIndex = smoothed.Length - 1;
        _history.Execute(
            new UpdatePathSplineCommand(_project, _activePathOwnerKind, _activePathOwnerId, existing with { Waypoints = smoothed }),
            allowMerge: false);
        PathWaypointSelected?.Invoke(_activePathOwnerKind, _activePathOwnerId, existing.PathId, _selectedPathWaypointIndex);
    }
}
