using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.App.UI;
using ModularRender.Core.Commands;
using ModularRender.Core.Timeline;

namespace ModularRender.App.Viewport;

/// <summary>
/// Interactive 3D viewport visualizer and gizmo editor for <see cref="MotionPathSpline"/> curves
/// owned by Characters, Props, and <see cref="DirectorShotPreset.DollyPath"/> Camera Shots.
/// Supports Catmull-Rom, Cubic Bezier (with clickable tangent handles), and Linear paths,
/// direct LMB waypoint dragging (XZ default, Shift = vertical Y, Ctrl = 0.25m snap, Alt = break Bezier tangent),
/// Alt+Click waypoint insertion, live playhead beads, and single-step Undo/Redo commits.
/// </summary>
public sealed class PathSplineViewportController
{
    public enum HandlePartKind
    {
        None,
        Waypoint,
        BezierHandleIn,
        BezierHandleOut
    }

    private readonly record struct SplineTarget(
        PathSplineOwnerKind OwnerKind,
        string OwnerId,
        MotionPathSpline Spline,
        float EffectiveStartTime,
        float EffectiveDuration,
        bool IsSelected);

    private readonly record struct HitCandidate(
        SplineTarget Target,
        int WaypointIndex,
        HandlePartKind Part,
        Vector3 WorldPos,
        float PixelDist);

    private const float WaypointPickRadiusPx = 18f;
    private const float HandlePickRadiusPx = 14f;
    private const float CurvePickRadiusPx = 11f;

    private readonly SubViewportContainer _viewportContainer;
    private readonly Camera3D _camera;
    private readonly CommandHistory _history;
    private readonly Func<SceneProject> _getProject;
    private readonly Func<SequencerSelection> _getSelection;
    private readonly Action<SequencerSelection> _selectItem;
    private readonly Action _refreshLiveViewport;
    private readonly Func<bool>? _isPlaybackRunning;
    private readonly Func<float>? _getPlayheadTime;
    private readonly Action<string, bool>? _reportStatus;

    private readonly Node3D _rootNode;
    private readonly MeshInstance3D _linesMeshInstance;
    private readonly ImmediateMesh _linesMesh;
    private readonly StandardMaterial3D _linesMaterial;

    private readonly Node3D _markersRoot;
    private readonly List<MeshInstance3D> _spherePool = [];
    private readonly List<MeshInstance3D> _diamondPool = [];
    private readonly SphereMesh _waypointMesh;
    private readonly SphereMesh _playheadBeadMesh;
    private readonly BoxMesh _handleKnobMesh;
    private readonly StandardMaterial3D _matStart;
    private readonly StandardMaterial3D _matMid;
    private readonly StandardMaterial3D _matEnd;
    private readonly StandardMaterial3D _matSelected;
    private readonly StandardMaterial3D _matHandle;
    private readonly StandardMaterial3D _matHandleSelected;
    private readonly StandardMaterial3D _matBeadChar;
    private readonly StandardMaterial3D _matBeadProp;
    private readonly StandardMaterial3D _matBeadCam;

    private readonly PanelContainer _hudPanel;
    private readonly Label _hudLabel;

    private bool _enabled = true;
    private float _lastPlayheadTime;

    // Current selected waypoint (synced with Inspector)
    private PathSplineOwnerKind _selectedOwnerKind;
    private string? _selectedOwnerId;
    private string? _selectedPathId;
    private int _selectedWaypointIndex = -1;

    // Active drag state
    private bool _isDragging;
    private SplineTarget _dragTarget;
    private int _dragWaypointIndex = -1;
    private HandlePartKind _dragPart = HandlePartKind.None;
    private MotionPathSpline? _dragOriginalSpline;
    private MotionPathSpline? _dragCurrentSpline;
    private Vector3 _dragStartWorld;
    private Vector3 _dragStartHit;
    private bool _dragWasVertical;

    public PathSplineViewportController(
        SubViewportContainer viewportContainer,
        Node sceneParent,
        Camera3D camera,
        CommandHistory history,
        Func<SceneProject> getProject,
        Func<SequencerSelection> getSelection,
        Action<SequencerSelection> selectItem,
        Action refreshLiveViewport,
        Func<bool>? isPlaybackRunning = null,
        Action<string, bool>? reportStatus = null,
        Func<float>? getPlayheadTime = null)
    {
        _viewportContainer = viewportContainer ?? throw new ArgumentNullException(nameof(viewportContainer));
        ArgumentNullException.ThrowIfNull(sceneParent);
        _camera = camera ?? throw new ArgumentNullException(nameof(camera));
        _history = history ?? throw new ArgumentNullException(nameof(history));
        _getProject = getProject ?? throw new ArgumentNullException(nameof(getProject));
        _getSelection = getSelection ?? throw new ArgumentNullException(nameof(getSelection));
        _selectItem = selectItem ?? throw new ArgumentNullException(nameof(selectItem));
        _refreshLiveViewport = refreshLiveViewport ?? throw new ArgumentNullException(nameof(refreshLiveViewport));
        _isPlaybackRunning = isPlaybackRunning;
        _reportStatus = reportStatus;
        _getPlayheadTime = getPlayheadTime;

        _rootNode = new Node3D { Name = "ViewportPathSplinesRoot" };
        sceneParent.AddChild(_rootNode);

        _linesMesh = new ImmediateMesh();
        _linesMaterial = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            NoDepthTest = false,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled
        };
        _linesMeshInstance = new MeshInstance3D
        {
            Name = "SplineCurveLines",
            Mesh = _linesMesh,
            MaterialOverride = _linesMaterial,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        _rootNode.AddChild(_linesMeshInstance);

        _markersRoot = new Node3D { Name = "SplineMarkers" };
        _rootNode.AddChild(_markersRoot);

        _waypointMesh = new SphereMesh { Radius = 0.085f, Height = 0.17f, RadialSegments = 14, Rings = 8 };
        _playheadBeadMesh = new SphereMesh { Radius = 0.065f, Height = 0.13f, RadialSegments = 12, Rings = 6 };
        _handleKnobMesh = new BoxMesh { Size = new Vector3(0.085f, 0.085f, 0.085f) };

        _matStart = CreateUnshadedMat(new Color(0.24f, 0.90f, 0.56f, 0.95f));
        _matMid = CreateUnshadedMat(new Color(0.28f, 0.80f, 0.98f, 0.92f));
        _matEnd = CreateUnshadedMat(new Color(0.98f, 0.48f, 0.40f, 0.95f));
        _matSelected = CreateUnshadedMat(new Color(1.0f, 0.92f, 0.34f, 1.0f));
        _matHandle = CreateUnshadedMat(new Color(0.92f, 0.64f, 1.0f, 0.92f));
        _matHandleSelected = CreateUnshadedMat(new Color(1.0f, 0.96f, 0.60f, 1.0f));
        _matBeadChar = CreateUnshadedMat(new Color(0.18f, 0.94f, 0.72f, 0.95f));
        _matBeadProp = CreateUnshadedMat(new Color(1.0f, 0.74f, 0.22f, 0.95f));
        _matBeadCam = CreateUnshadedMat(new Color(0.45f, 0.72f, 1.0f, 0.95f));

        _hudPanel = new PanelContainer
        {
            Name = "PathSplineHudBanner",
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Position = new Vector2(12, 46)
        };
        _hudLabel = new Label
        {
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _hudPanel.AddChild(_hudLabel);
        _viewportContainer.AddChild(_hudPanel);
        RefreshTheme(WorkspaceThemeManager.CurrentPalette);
    }

    public event Action<PathSplineOwnerKind, string, string, int>? WaypointSelected;

    public bool IsDragging => _isDragging;

    public int SelectedWaypointIndex => _selectedWaypointIndex;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            _rootNode.Visible = value;
            if (!value && _isDragging)
                CancelDrag();
        }
    }

    public void SetSelectedWaypoint(PathSplineOwnerKind ownerKind, string ownerId, string pathId, int waypointIndex)
    {
        _selectedOwnerKind = ownerKind;
        _selectedOwnerId = ownerId;
        _selectedPathId = pathId;
        _selectedWaypointIndex = waypointIndex;
        UpdateVisuals(_lastPlayheadTime);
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

    public void UpdateVisuals(float playheadTimeSeconds)
    {
        _lastPlayheadTime = playheadTimeSeconds;
        _rootNode.Visible = _enabled;
        if (!_enabled)
            return;

        var targets = GatherSplineTargets();
        _linesMesh.ClearSurfaces();

        var sphereIdx = 0;
        var diamondIdx = 0;

        if (targets.Count > 0)
        {
            _linesMesh.SurfaceBegin(Mesh.PrimitiveType.Lines);

            for (var i = 0; i < targets.Count; i++)
            {
                var target = targets[i];
                var spline = target.Spline;
                if (spline.Waypoints is null || spline.Waypoints.Count < 2)
                    continue;

                var baseColor = GetColorForOwner(target.OwnerKind, target.IsSelected, spline.Enabled);
                var poly = PathSplineEvaluator.SamplePolyline(spline, target.IsSelected ? 24 : 14);
                for (var p = 0; p < poly.Length - 1; p++)
                {
                    AddLine(ToGodot(poly[p]), ToGodot(poly[p + 1]), baseColor);
                }

                // Direction chevrons along curve
                var chevronCount = target.IsSelected ? 5 : 2;
                var chevronColor = new Color(baseColor.R, baseColor.G, baseColor.B, MathF.Min(1f, baseColor.A + 0.15f));
                for (var c = 1; c <= chevronCount; c++)
                {
                    var frac = c / (float)(chevronCount + 1);
                    var s = PathSplineEvaluator.EvaluateAtNormalizedDistance(spline, frac);
                    var pt = ToGodot(s.Position);
                    var dir = ToGodot(s.Tangent);
                    if (dir.LengthSquared() < 1e-5f)
                        continue;
                    dir = dir.Normalized();
                    var side = dir.Cross(Vector3.Up);
                    if (side.LengthSquared() < 1e-4f)
                        side = dir.Cross(Vector3.Right);
                    side = side.Normalized();

                    var back = pt - (dir * 0.16f);
                    AddLine(pt, back + (side * 0.085f), chevronColor);
                    AddLine(pt, back - (side * 0.085f), chevronColor);
                }

                // Live playhead bead along spline
                if (spline.Enabled)
                {
                    var evalSample = PathSplineEvaluator.EvaluateAtTime(
                        spline,
                        playheadTimeSeconds,
                        overrideStartTime: target.EffectiveStartTime,
                        overrideDuration: target.EffectiveDuration);
                    var beadPos = ToGodot(evalSample.Position);
                    var beadMat = target.OwnerKind switch
                    {
                        PathSplineOwnerKind.Prop => _matBeadProp,
                        PathSplineOwnerKind.CameraShot => _matBeadCam,
                        _ => _matBeadChar
                    };
                    PlacePoolMarker(
                        _spherePool,
                        ref sphereIdx,
                        _playheadBeadMesh,
                        beadMat,
                        beadPos,
                        scale: target.IsSelected ? 1.15f : 0.85f);

                    // Draw subtle camera aim line for DollyPath shots
                    if (target.OwnerKind == PathSplineOwnerKind.CameraShot && target.IsSelected)
                    {
                        var forwardTip = beadPos + (ToGodot(evalSample.Tangent).Normalized() * 0.55f);
                        AddLine(beadPos, forwardTip, new Color(0.70f, 0.86f, 1.0f, 0.85f));
                    }
                }

                // Control point spheres, drop lines, and Bezier handles for selected spline (or subtle knots for unselected)
                var isSelectedTarget = target.IsSelected;
                var showKnots = isSelectedTarget;
                if (!showKnots)
                    continue;

                var dropColor = new Color(baseColor.R, baseColor.G, baseColor.B, 0.34f);
                var handleLineColor = new Color(0.90f, 0.66f, 1.0f, 0.72f);

                for (var w = 0; w < spline.Waypoints.Count; w++)
                {
                    var wp = spline.Waypoints[w];
                    var wpPos = ToGodot(wp.Position);
                    var isWpSelected = IsWaypointSelected(target, w);

                    if (MathF.Abs(wpPos.Y) > 0.05f)
                        AddLine(wpPos, new Vector3(wpPos.X, 0f, wpPos.Z), dropColor);

                    var wpMat = isWpSelected
                        ? _matSelected
                        : w == 0
                            ? _matStart
                            : w == spline.Waypoints.Count - 1
                                ? _matEnd
                                : _matMid;

                    PlacePoolMarker(
                        _spherePool,
                        ref sphereIdx,
                        _waypointMesh,
                        wpMat,
                        wpPos,
                        scale: isWpSelected ? 1.35f : 1.0f);

                    if (spline.CurveKind == PathSplineCurveKind.CubicBezier)
                    {
                        var hasIn = spline.ClosedLoop || w > 0;
                        var hasOut = spline.ClosedLoop || w < spline.Waypoints.Count - 1;

                        if (hasIn)
                        {
                            var hInPos = ToGodot(wp.Position + wp.HandleIn);
                            AddLine(wpPos, hInPos, handleLineColor);
                            PlacePoolMarker(
                                _diamondPool,
                                ref diamondIdx,
                                _handleKnobMesh,
                                isWpSelected && _dragPart == HandlePartKind.BezierHandleIn ? _matHandleSelected : _matHandle,
                                hInPos,
                                scale: isWpSelected ? 1.15f : 0.9f,
                                rotateDiamond: true);
                        }

                        if (hasOut)
                        {
                            var hOutPos = ToGodot(wp.Position + wp.HandleOut);
                            AddLine(wpPos, hOutPos, handleLineColor);
                            PlacePoolMarker(
                                _diamondPool,
                                ref diamondIdx,
                                _handleKnobMesh,
                                isWpSelected && _dragPart == HandlePartKind.BezierHandleOut ? _matHandleSelected : _matHandle,
                                hOutPos,
                                scale: isWpSelected ? 1.15f : 0.9f,
                                rotateDiamond: true);
                        }
                    }
                }
            }

            _linesMesh.SurfaceEnd();
        }

        // Hide unused pooled markers
        for (var i = sphereIdx; i < _spherePool.Count; i++)
            _spherePool[i].Visible = false;
        for (var i = diamondIdx; i < _diamondPool.Count; i++)
            _diamondPool[i].Visible = false;
    }

    public bool HandleViewportGuiInput(InputEvent @event)
    {
        if (!_enabled)
            return false;

        if (@event is InputEventMouseMotion mm)
        {
            if (_isDragging)
            {
                UpdateDragFromMouse(mm.Position, mm.ShiftPressed, mm.IsCommandOrControlPressed(), mm.AltPressed);
                return true;
            }

            return false;
        }

        if (@event is InputEventMouseButton mb)
        {
            if (_isDragging)
            {
                if (mb.ButtonIndex == MouseButton.Left && !mb.Pressed)
                {
                    CommitDrag();
                    return true;
                }

                if (mb.ButtonIndex == MouseButton.Right && mb.Pressed)
                {
                    CancelDrag();
                    return true;
                }

                return true;
            }

            if (!mb.Pressed || mb.ButtonIndex != MouseButton.Left)
                return false;

            // Alt + Left Click appends a new waypoint to the currently selected spline
            if (mb.AltPressed)
            {
                if (TryAppendWaypointAtCursor(mb.Position))
                {
                    _viewportContainer.GrabFocus();
                    return true;
                }

                return false;
            }

            // Try picking a waypoint or Bezier handle on the currently selected spline
            var targets = GatherSplineTargets();
            if (TryPickHandle(targets, mb.Position, out var hit))
            {
                _viewportContainer.GrabFocus();
                SelectSplineTarget(hit.Target, hit.WaypointIndex);

                if (_isPlaybackRunning?.Invoke() == true)
                {
                    _reportStatus?.Invoke(Loc.T("path_spline.pause_before_edit"), false);
                    return true;
                }

                BeginDrag(hit, mb.Position, mb.ShiftPressed);
                return true;
            }

            // Try clicking directly on a spline curve polyline to select that path
            if (TryPickCurve(targets, mb.Position, out var pickedCurve))
            {
                _viewportContainer.GrabFocus();
                SelectSplineTarget(pickedCurve, Math.Clamp(_selectedWaypointIndex, 0, Math.Max(0, pickedCurve.Spline.Waypoints.Count - 1)));
                return true;
            }
        }

        return false;
    }

    public bool HandleKeyInput(InputEventKey keyEvent)
    {
        if (!_isDragging || !keyEvent.Pressed || keyEvent.Echo)
            return false;

        if (keyEvent.Keycode == Key.Escape)
        {
            CancelDrag();
            return true;
        }

        return false;
    }

    private void BeginDrag(HitCandidate hit, Vector2 mousePos, bool shiftVertical)
    {
        _isDragging = true;
        _dragTarget = hit.Target;
        _dragWaypointIndex = hit.WaypointIndex;
        _dragPart = hit.Part;
        _dragOriginalSpline = hit.Target.Spline;
        _dragCurrentSpline = hit.Target.Spline;
        _dragStartWorld = hit.WorldPos;
        _dragWasVertical = shiftVertical;
        _dragStartHit = ProjectCursor(mousePos, _dragStartWorld, shiftVertical) ?? _dragStartWorld;

        UpdateHudText(_dragStartWorld, shiftVertical);
        _hudPanel.Visible = true;
    }

    private void UpdateDragFromMouse(Vector2 mousePos, bool shiftVertical, bool ctrlSnap, bool altBreakTangent)
    {
        if (!_isDragging || _dragOriginalSpline is null)
            return;

        if (shiftVertical != _dragWasVertical)
        {
            // Seamless pivot switch when user presses/releases Shift mid-drag
            _dragWasVertical = shiftVertical;
            var currentWorld = GetDraggedPartWorldPosition(_dragCurrentSpline ?? _dragOriginalSpline, _dragWaypointIndex, _dragPart);
            _dragStartWorld = currentWorld;
            _dragStartHit = ProjectCursor(mousePos, _dragStartWorld, shiftVertical) ?? _dragStartWorld;
        }

        var hit = ProjectCursor(mousePos, _dragStartWorld, shiftVertical);
        if (hit is null)
            return;

        var delta = hit.Value - _dragStartHit;
        if (shiftVertical)
            delta = new Vector3(0f, delta.Y, 0f);
        else
            delta = new Vector3(delta.X, 0f, delta.Z);

        var targetWorld = _dragStartWorld + delta;
        if (ctrlSnap)
        {
            targetWorld = new Vector3(
                MathF.Round(targetWorld.X * 4f) / 4f,
                MathF.Round(targetWorld.Y * 4f) / 4f,
                MathF.Round(targetWorld.Z * 4f) / 4f);
        }
        else
        {
            targetWorld = new Vector3(
                MathF.Round(targetWorld.X, 3),
                MathF.Round(targetWorld.Y, 3),
                MathF.Round(targetWorld.Z, 3));
        }

        var nextSpline = ApplyDraggedPosition(_dragOriginalSpline, _dragWaypointIndex, _dragPart, FromGodot(targetWorld), altBreakTangent);
        _dragCurrentSpline = nextSpline;

        // Live preview mutation (restored before executing Undoable command on release)
        var project = _getProject();
        project.UpdatePathSpline(_dragTarget.OwnerKind, _dragTarget.OwnerId, nextSpline);
        _refreshLiveViewport();
        UpdateVisuals(_getPlayheadTime?.Invoke() ?? _lastPlayheadTime);
        UpdateHudText(targetWorld, shiftVertical);
    }

    private void CommitDrag()
    {
        if (!_isDragging)
            return;

        var target = _dragTarget;
        var orig = _dragOriginalSpline;
        var final = _dragCurrentSpline;
        EndDragState();

        if (orig is null || final is null || ReferenceEquals(orig, final) || orig == final)
        {
            _refreshLiveViewport();
            return;
        }

        var project = _getProject();
        // Restore original momentarily, then execute a single reversible Undo/Redo command.
        project.UpdatePathSpline(target.OwnerKind, target.OwnerId, orig);
        _history.Execute(new UpdatePathSplineCommand(project, target.OwnerKind, target.OwnerId, final), allowMerge: false);
    }

    public void CancelDrag()
    {
        if (!_isDragging)
            return;

        var target = _dragTarget;
        var orig = _dragOriginalSpline;
        EndDragState();

        if (orig is not null)
            _getProject().UpdatePathSpline(target.OwnerKind, target.OwnerId, orig);
        _refreshLiveViewport();
    }

    private void EndDragState()
    {
        _isDragging = false;
        _dragOriginalSpline = null;
        _dragCurrentSpline = null;
        _dragPart = HandlePartKind.None;
        _hudPanel.Visible = false;
    }

    private bool TryAppendWaypointAtCursor(Vector2 mousePos)
    {
        if (_isPlaybackRunning?.Invoke() == true)
        {
            _reportStatus?.Invoke(Loc.T("path_spline.pause_before_edit"), false);
            return true;
        }

        var targets = GatherSplineTargets();
        var selected = targets.FirstOrDefault(t => t.IsSelected);
        if (selected.Spline is null)
            return false;

        var refY = selected.Spline.Waypoints.Count > 0 ? selected.Spline.Waypoints[^1].Position.Y : 0f;
        var hit = ProjectCursor(mousePos, new Vector3(0f, refY, 0f), verticalY: false);
        if (hit is null)
            return false;

        var newPos = new SceneVec3(
            MathF.Round(hit.Value.X, 3),
            MathF.Round(refY, 3),
            MathF.Round(hit.Value.Z, 3));

        var list = selected.Spline.Waypoints.ToList();
        list.Add(new PathSplineWaypoint { Position = newPos });
        var smoothed = PathSplineEvaluator.ComputeAutoSmoothBezierHandles(list, selected.Spline.ClosedLoop);
        var updated = selected.Spline with { Waypoints = smoothed };

        var project = _getProject();
        _history.Execute(new UpdatePathSplineCommand(project, selected.OwnerKind, selected.OwnerId, updated), allowMerge: false);
        SelectSplineTarget(selected with { Spline = updated }, updated.Waypoints.Count - 1);
        _reportStatus?.Invoke(Loc.Format("path_spline.status_appended_waypoint", updated.Waypoints.Count), false);
        return true;
    }

    private void SelectSplineTarget(SplineTarget target, int waypointIndex)
    {
        _selectedOwnerKind = target.OwnerKind;
        _selectedOwnerId = target.OwnerId;
        _selectedPathId = target.Spline.PathId;
        _selectedWaypointIndex = Math.Clamp(waypointIndex, 0, Math.Max(0, target.Spline.Waypoints.Count - 1));

        SequencerSelection desiredSelection = target.OwnerKind switch
        {
            PathSplineOwnerKind.Character => new SequencerSelection(
                SequencerSelectionKind.PathSpline,
                TrackId: target.OwnerId,
                ItemId: target.Spline.PathId,
                TargetKind: SceneTransformCueTargetKind.Character),
            PathSplineOwnerKind.Prop => new SequencerSelection(
                SequencerSelectionKind.PathSpline,
                TrackId: target.OwnerId,
                ItemId: target.Spline.PathId,
                TargetKind: SceneTransformCueTargetKind.Prop),
            PathSplineOwnerKind.CameraShot => new SequencerSelection(
                SequencerSelectionKind.CameraShot,
                TrackId: "camera_main",
                ItemId: target.OwnerId),
            _ => default
        };

        if (desiredSelection.Kind != SequencerSelectionKind.None && _getSelection() != desiredSelection)
            _selectItem(desiredSelection);

        WaypointSelected?.Invoke(target.OwnerKind, target.OwnerId, target.Spline.PathId, _selectedWaypointIndex);
        UpdateVisuals(_lastPlayheadTime);
    }

    private List<SplineTarget> GatherSplineTargets()
    {
        var list = new List<SplineTarget>();
        var project = _getProject();
        var sel = _getSelection();

        foreach (var ct in project.CharacterTracks)
        {
            if (!ct.Visible || ct.PathSplines is not { Count: > 0 })
                continue;

            foreach (var sp in ct.PathSplines)
            {
                var isSelected =
                    (sel.Kind == SequencerSelectionKind.PathSpline &&
                     sel.TargetKind == SceneTransformCueTargetKind.Character &&
                     string.Equals(sel.TrackId, ct.TrackId, StringComparison.Ordinal) &&
                     string.Equals(sel.ItemId, sp.PathId, StringComparison.Ordinal)) ||
                    (sel.Kind is SequencerSelectionKind.CharacterTrack or SequencerSelectionKind.CharacterLayer &&
                     string.Equals(sel.TrackId, ct.TrackId, StringComparison.Ordinal) &&
                     ct.PathSplines.Count == 1);

                list.Add(new SplineTarget(
                    PathSplineOwnerKind.Character,
                    ct.TrackId,
                    sp,
                    sp.StartTime,
                    sp.DurationSeconds,
                    isSelected));
            }
        }

        foreach (var prop in project.Props)
        {
            if (!prop.Visible || prop.PathSplines is not { Count: > 0 })
                continue;

            foreach (var sp in prop.PathSplines)
            {
                var isSelected =
                    (sel.Kind == SequencerSelectionKind.PathSpline &&
                     sel.TargetKind == SceneTransformCueTargetKind.Prop &&
                     string.Equals(sel.TrackId, prop.PropId, StringComparison.Ordinal) &&
                     string.Equals(sel.ItemId, sp.PathId, StringComparison.Ordinal)) ||
                    (sel.Kind == SequencerSelectionKind.SceneProp &&
                     string.Equals(sel.ItemId, prop.PropId, StringComparison.Ordinal) &&
                     prop.PathSplines.Count == 1);

                list.Add(new SplineTarget(
                    PathSplineOwnerKind.Prop,
                    prop.PropId,
                    sp,
                    sp.StartTime,
                    sp.DurationSeconds,
                    isSelected));
            }
        }

        foreach (var shot in project.CameraTrack.Shots)
        {
            if (shot.Preset != DirectorShotPreset.DollyPath || shot.DollyPath is not MotionPathSpline dolly)
                continue;

            var isSelected = sel.Kind == SequencerSelectionKind.CameraShot &&
                             string.Equals(sel.ItemId, shot.ShotId, StringComparison.Ordinal);

            list.Add(new SplineTarget(
                PathSplineOwnerKind.CameraShot,
                shot.ShotId,
                dolly,
                shot.StartTime,
                shot.DurationSeconds,
                isSelected));
        }

        return list;
    }

    private bool TryPickHandle(List<SplineTarget> targets, Vector2 mousePos, out HitCandidate best)
    {
        best = default;
        var found = false;
        var bestDist = float.MaxValue;

        for (var i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            if (!target.IsSelected || target.Spline.Waypoints is null)
                continue;

            var wps = target.Spline.Waypoints;
            for (var w = 0; w < wps.Count; w++)
            {
                var wp = wps[w];
                var wpWorld = ToGodot(wp.Position);
                if (TryProjectScreenDistance(wpWorld, mousePos, out var wpDist) &&
                    wpDist <= WaypointPickRadiusPx && wpDist < bestDist)
                {
                    bestDist = wpDist;
                    best = new HitCandidate(target, w, HandlePartKind.Waypoint, wpWorld, wpDist);
                    found = true;
                }

                if (target.Spline.CurveKind == PathSplineCurveKind.CubicBezier)
                {
                    var hasIn = target.Spline.ClosedLoop || w > 0;
                    var hasOut = target.Spline.ClosedLoop || w < wps.Count - 1;

                    if (hasIn)
                    {
                        var hInWorld = ToGodot(wp.Position + wp.HandleIn);
                        if (TryProjectScreenDistance(hInWorld, mousePos, out var hInDist) &&
                            hInDist <= HandlePickRadiusPx && hInDist < bestDist)
                        {
                            bestDist = hInDist;
                            best = new HitCandidate(target, w, HandlePartKind.BezierHandleIn, hInWorld, hInDist);
                            found = true;
                        }
                    }

                    if (hasOut)
                    {
                        var hOutWorld = ToGodot(wp.Position + wp.HandleOut);
                        if (TryProjectScreenDistance(hOutWorld, mousePos, out var hOutDist) &&
                            hOutDist <= HandlePickRadiusPx && hOutDist < bestDist)
                        {
                            bestDist = hOutDist;
                            best = new HitCandidate(target, w, HandlePartKind.BezierHandleOut, hOutWorld, hOutDist);
                            found = true;
                        }
                    }
                }
            }
        }

        return found;
    }

    private bool TryPickCurve(List<SplineTarget> targets, Vector2 mousePos, out SplineTarget bestTarget)
    {
        bestTarget = default;
        var found = false;
        var bestDist = CurvePickRadiusPx;

        for (var i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            if (target.Spline.Waypoints is null || target.Spline.Waypoints.Count < 2)
                continue;

            var poly = PathSplineEvaluator.SamplePolyline(target.Spline, 12);
            for (var p = 0; p < poly.Length - 1; p++)
            {
                var a = ToGodot(poly[p]);
                var b = ToGodot(poly[p + 1]);
                if (_camera.IsPositionBehind(a) || _camera.IsPositionBehind(b))
                    continue;

                var sa = _camera.UnprojectPosition(a);
                var sb = _camera.UnprojectPosition(b);
                var dist = DistancePointToSegment2D(mousePos, sa, sb);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestTarget = target;
                    found = true;
                }
            }
        }

        return found;
    }

    private bool TryProjectScreenDistance(Vector3 worldPos, Vector2 mousePos, out float distPx)
    {
        distPx = float.MaxValue;
        if (_camera.IsPositionBehind(worldPos))
            return false;

        var screenPos = _camera.UnprojectPosition(worldPos);
        distPx = screenPos.DistanceTo(mousePos);
        return true;
    }

    private Vector3? ProjectCursor(Vector2 mousePos, Vector3 anchorWorld, bool verticalY)
    {
        var origin = _camera.ProjectRayOrigin(mousePos);
        var dir = _camera.ProjectRayNormal(mousePos);

        Plane plane;
        if (verticalY)
        {
            var camForward = -_camera.GlobalBasis.Z;
            var horizNormal = new Vector3(camForward.X, 0f, camForward.Z);
            if (horizNormal.LengthSquared() < 1e-4f)
                horizNormal = Vector3.Back;
            plane = new Plane(horizNormal.Normalized(), anchorWorld);
        }
        else
        {
            plane = new Plane(Vector3.Up, anchorWorld.Y);
        }

        return plane.IntersectsRay(origin, dir);
    }

    private static MotionPathSpline ApplyDraggedPosition(
        MotionPathSpline spline,
        int waypointIndex,
        HandlePartKind part,
        SceneVec3 newWorldPos,
        bool breakTangent)
    {
        if (waypointIndex < 0 || waypointIndex >= spline.Waypoints.Count)
            return spline;

        var list = spline.Waypoints.ToArray();
        var wp = list[waypointIndex];

        switch (part)
        {
            case HandlePartKind.Waypoint:
                list[waypointIndex] = wp with { Position = newWorldPos };
                break;

            case HandlePartKind.BezierHandleIn:
            {
                var offsetIn = newWorldPos - wp.Position;
                var nextOut = breakTangent ? wp.HandleOut : (offsetIn * -1f);
                list[waypointIndex] = wp with { HandleIn = offsetIn, HandleOut = nextOut };
                break;
            }

            case HandlePartKind.BezierHandleOut:
            {
                var offsetOut = newWorldPos - wp.Position;
                var nextIn = breakTangent ? wp.HandleIn : (offsetOut * -1f);
                list[waypointIndex] = wp with { HandleIn = nextIn, HandleOut = offsetOut };
                break;
            }
        }

        return spline with { Waypoints = list };
    }

    private static Vector3 GetDraggedPartWorldPosition(MotionPathSpline spline, int wpIdx, HandlePartKind part)
    {
        if (wpIdx < 0 || wpIdx >= spline.Waypoints.Count)
            return Vector3.Zero;

        var wp = spline.Waypoints[wpIdx];
        return part switch
        {
            HandlePartKind.BezierHandleIn => ToGodot(wp.Position + wp.HandleIn),
            HandlePartKind.BezierHandleOut => ToGodot(wp.Position + wp.HandleOut),
            _ => ToGodot(wp.Position)
        };
    }

    private void UpdateHudText(Vector3 pos, bool verticalY)
    {
        var partLabel = _dragPart switch
        {
            HandlePartKind.BezierHandleIn => Loc.Format("path_spline.hud_handle_in", _dragWaypointIndex + 1),
            HandlePartKind.BezierHandleOut => Loc.Format("path_spline.hud_handle_out", _dragWaypointIndex + 1),
            _ => Loc.Format("path_spline.hud_waypoint", _dragWaypointIndex + 1)
        };
        var axisTag = verticalY ? "Y" : "XZ";
        _hudLabel.Text = Loc.Format(
            "path_spline.hud_drag_hint",
            partLabel,
            pos.X,
            pos.Y,
            pos.Z,
            axisTag);
    }

    private bool IsWaypointSelected(SplineTarget target, int waypointIndex)
    {
        return _selectedOwnerKind == target.OwnerKind &&
               string.Equals(_selectedOwnerId, target.OwnerId, StringComparison.Ordinal) &&
               string.Equals(_selectedPathId, target.Spline.PathId, StringComparison.Ordinal) &&
               _selectedWaypointIndex == waypointIndex;
    }

    private void PlacePoolMarker(
        List<MeshInstance3D> pool,
        ref int index,
        Mesh mesh,
        Material material,
        Vector3 position,
        float scale = 1.0f,
        bool rotateDiamond = false)
    {
        MeshInstance3D inst;
        if (index < pool.Count)
        {
            inst = pool[index];
        }
        else
        {
            inst = new MeshInstance3D
            {
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            _markersRoot.AddChild(inst);
            pool.Add(inst);
        }

        index++;
        inst.Visible = true;
        inst.Mesh = mesh;
        inst.MaterialOverride = material;

        var basis = rotateDiamond
            ? Basis.FromEuler(new Vector3(Mathf.Pi * 0.25f, Mathf.Pi * 0.25f, 0f)).Scaled(Vector3.One * scale)
            : Basis.Identity.Scaled(Vector3.One * scale);
        inst.Transform = new Transform3D(basis, position);
    }

    private void AddLine(Vector3 a, Vector3 b, Color color)
    {
        _linesMesh.SurfaceSetColor(color);
        _linesMesh.SurfaceAddVertex(a);
        _linesMesh.SurfaceSetColor(color);
        _linesMesh.SurfaceAddVertex(b);
    }

    private static Color GetColorForOwner(PathSplineOwnerKind ownerKind, bool selected, bool enabled)
    {
        var alpha = !enabled ? 0.26f : (selected ? 0.96f : 0.50f);
        return ownerKind switch
        {
            PathSplineOwnerKind.Prop => selected
                ? new Color(1.0f, 0.72f, 0.20f, alpha)
                : new Color(0.88f, 0.62f, 0.24f, alpha),
            PathSplineOwnerKind.CameraShot => selected
                ? new Color(0.42f, 0.74f, 1.0f, alpha)
                : new Color(0.36f, 0.58f, 0.88f, alpha),
            _ => selected
                ? new Color(0.20f, 0.92f, 0.70f, alpha)
                : new Color(0.22f, 0.72f, 0.58f, alpha)
        };
    }

    private static StandardMaterial3D CreateUnshadedMat(Color color) => new()
    {
        AlbedoColor = color,
        EmissionEnabled = true,
        Emission = new Color(color.R, color.G, color.B),
        EmissionEnergyMultiplier = 0.7f,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
    };

    private static float DistancePointToSegment2D(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        var lenSq = ab.LengthSquared();
        if (lenSq < 1e-5f)
            return p.DistanceTo(a);

        var t = Math.Clamp((p - a).Dot(ab) / lenSq, 0f, 1f);
        return p.DistanceTo(a + (ab * t));
    }

    private static Vector3 ToGodot(SceneVec3 v) => new(v.X, v.Y, v.Z);

    private static SceneVec3 FromGodot(Vector3 v) => new(v.X, v.Y, v.Z);
}
