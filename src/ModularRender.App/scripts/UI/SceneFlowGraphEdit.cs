using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.Core.SceneGraph;

namespace ModularRender.App.UI;

/// <summary>
/// Read-only visual model of a node rendered by <see cref="SceneFlowGraphEdit"/>.
/// </summary>
public sealed record SceneFlowNodeCard(
    string NodeId,
    string Title,
    bool IsEntry,
    string Subtitle,
    string? ParamSummary,
    string? BridgeSummary,
    GraphPosition Position,
    Color AccentColor);

/// <summary>
/// Read-only visual model of a directed link rendered by <see cref="SceneFlowGraphEdit"/>.
/// </summary>
public sealed record SceneFlowEdgeVisual(
    string FromNodeId,
    string ToNodeId,
    bool IsAutoBridged);

/// <summary>
/// Custom vertical (top-to-bottom) Scene Flow Graph canvas with genuine top-center input ports,
/// bottom-center output ports, crisp glowing selection borders, vertical cubic Bezier wires with
/// arrowheads, interactive wiring &amp; pull-to-disconnect, marquee multi-select, grid snap,
/// cursor-anchored zoom/pan, and drag-and-drop animation spawning.
/// </summary>
public sealed partial class SceneFlowGraphEdit : Control
{
    public const float NodeWidth = 236f;
    private const float TitleBarHeight = 28f;
    private const float BodyPadTop = 8f;
    private const float BodyPadBottom = 9f;
    private const float BodyLineHeight = 18f;
    private const float PortRadius = 6f;
    private const float PortHitRadiusScreen = 15f;
    private const float CornerRadius = 6f;
    public const float DefaultGridStep = 20f;
    private const float MinZoom = 0.35f;
    private const float MaxZoom = 2.0f;
    private const float ToolbarClearanceY = 44f;

    private readonly Dictionary<string, SceneFlowNodeCard> _nodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, float> _nodeHeights = new(StringComparer.Ordinal);
    private readonly List<SceneFlowEdgeVisual> _edges = [];
    private readonly HashSet<string> _selectedNodeIds = new(StringComparer.Ordinal);

    private readonly PanelContainer _toolbarPanel;
    private readonly Button _zoomOutBtn;
    private readonly Button _zoomResetBtn;
    private readonly Button _zoomInBtn;
    private readonly Button _fitBtn;
    private readonly Button _snapBtn;
    private readonly Button _arrangeBtn;

    private Vector2 _panOffset = new(24f, 52f);
    private float _zoom = 1.0f;
    private float _gridStep = DefaultGridStep;
    private bool _snapEnabled = true;
    private bool _suppressSnapSignal;
    private string? _primarySelectedNodeId;

    // Interactive state
    private string? _hoveredNodeId;
    private string? _hoveredInputPortNodeId;
    private string? _hoveredOutputPortNodeId;

    private bool _panning;
    private bool _rightButtonDown;
    private Vector2 _rightPressPos;
    private bool _rightDragged;

    private bool _draggingNodes;
    private Vector2 _dragStartMouseScreen;
    private readonly Dictionary<string, GraphPosition> _dragStartNodePositions = new(StringComparer.Ordinal);

    private bool _boxSelecting;
    private Vector2 _boxStartScreen;
    private Vector2 _boxCurrentScreen;

    private string? _wiringFromNodeId;
    private string? _wiringToNodeId;
    private string? _rewiringDetachedFromId;
    private string? _rewiringDetachedToId;
    private Vector2 _wireCursorScreen;

    public SceneFlowGraphEdit()
    {
        ClipContents = true;
        FocusMode = FocusModeEnum.All;
        MouseFilter = MouseFilterEnum.Stop;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;

        // Floating compact toolbar at top-left
        _toolbarPanel = new PanelContainer
        {
            Position = new Vector2(8f, 8f),
            MouseFilter = MouseFilterEnum.Stop
        };
        AddChild(_toolbarPanel);

        var hbox = new HBoxContainer();
        hbox.AddThemeConstantOverride("separation", 3);
        _toolbarPanel.AddChild(hbox);

        _zoomOutBtn = new Button { Text = string.Empty, ThemeTypeVariation = WorkspaceThemeVariations.ToolbarButton, CustomMinimumSize = new Vector2(26, 0), FocusMode = FocusModeEnum.None };
        _zoomOutBtn.Pressed += () => ApplyZoomAroundCenter(0.85f);
        hbox.AddChild(_zoomOutBtn);

        _zoomResetBtn = new Button { Text = "100%", ThemeTypeVariation = WorkspaceThemeVariations.ToolbarButton, CustomMinimumSize = new Vector2(48, 0), FocusMode = FocusModeEnum.None };
        _zoomResetBtn.Pressed += ResetZoom;
        hbox.AddChild(_zoomResetBtn);

        _zoomInBtn = new Button { Text = string.Empty, ThemeTypeVariation = WorkspaceThemeVariations.ToolbarButton, CustomMinimumSize = new Vector2(26, 0), FocusMode = FocusModeEnum.None };
        _zoomInBtn.Pressed += () => ApplyZoomAroundCenter(1.18f);
        hbox.AddChild(_zoomInBtn);

        _fitBtn = new Button
        {
            Text = Loc.T("map.fit"),
            ThemeTypeVariation = WorkspaceThemeVariations.ToolbarButton,
            FocusMode = FocusModeEnum.None
        };
        _fitBtn.Pressed += FitToNodes;
        hbox.AddChild(_fitBtn);

        _snapBtn = new Button
        {
            Text = Loc.T("graph.snap_grid"),
            ThemeTypeVariation = WorkspaceThemeVariations.ToolbarButton,
            ToggleMode = true,
            ButtonPressed = _snapEnabled,
            FocusMode = FocusModeEnum.None
        };
        _snapBtn.Toggled += pressed =>
        {
            if (_suppressSnapSignal)
                return;

            _snapEnabled = pressed;
            UpdateSnapButtonVisuals(WorkspaceThemeManager.CurrentPalette);
            SnapEnabledChanged?.Invoke(pressed);
            QueueRedraw();
        };
        hbox.AddChild(_snapBtn);

        _arrangeBtn = new Button
        {
            Text = Loc.T("graph.arrange_vertical"),
            ThemeTypeVariation = WorkspaceThemeVariations.ToolbarButton,
            TooltipText = Loc.T("graph.arrange_vertical_tooltip"),
            FocusMode = FocusModeEnum.None
        };
        _arrangeBtn.Pressed += () => ArrangeVerticalRequested?.Invoke();
        hbox.AddChild(_arrangeBtn);

        RefreshTheme(WorkspaceThemeManager.CurrentPalette);
    }

    public override void _EnterTree()
    {
        WorkspaceThemeManager.ThemeChanged += RefreshTheme;
        RefreshTheme(WorkspaceThemeManager.CurrentPalette);
    }

    public override void _ExitTree()
    {
        WorkspaceThemeManager.ThemeChanged -= RefreshTheme;
    }

    private void RefreshTheme(WorkspaceThemePalette p)
    {
        var style = WorkspaceThemeManager.CreateFlatBox(
            new Color(p.SurfaceElevated.R, p.SurfaceElevated.G, p.SurfaceElevated.B, 0.94f),
            p.BorderSubtle,
            borderWidth: 1,
            cornerRadius: 6,
            padH: 4,
            padV: 3);
        style.ShadowSize = 6;
        style.ShadowColor = p.ShadowColor;
        _toolbarPanel.AddThemeStyleboxOverride("panel", style);
        _zoomOutBtn.Icon = WorkspaceIcons.Get(WorkspaceIconKind.Minus, p.TextSecondary, 13);
        _zoomInBtn.Icon = WorkspaceIcons.Get(WorkspaceIconKind.Plus, p.TextSecondary, 13);
        _fitBtn.Icon = WorkspaceIcons.Get(WorkspaceIconKind.FitView, p.TextSecondary, 13);
        UpdateSnapButtonVisuals(p);
        _arrangeBtn.Icon = WorkspaceIcons.Get(WorkspaceIconKind.ArrangeVertical, p.TextSecondary, 13);
        QueueRedraw();
    }

    private void UpdateSnapButtonVisuals(WorkspaceThemePalette p)
    {
        var stepPx = (int)MathF.Round(_gridStep);
        _snapBtn.TooltipText = Loc.Format("graph.snap_grid_tooltip", stepPx);
        _snapBtn.Icon = WorkspaceIcons.Get(
            WorkspaceIconKind.SnapGrid,
            _snapEnabled ? (p.IsLight ? p.AccentPrimary : p.AccentHover) : p.TextMuted,
            13);

        if (_snapEnabled)
        {
            var activeBox = WorkspaceThemeManager.CreateFlatBox(
                p.SelectionFill,
                p.BorderAccent,
                borderWidth: 1,
                cornerRadius: 5,
                padH: 7,
                padV: 3);
            var activeHoverBox = WorkspaceThemeManager.CreateFlatBox(
                p.PressedPill,
                p.BorderAccent,
                borderWidth: 1,
                cornerRadius: 5,
                padH: 7,
                padV: 3);
            _snapBtn.AddThemeStyleboxOverride("pressed", activeBox);
            _snapBtn.AddThemeStyleboxOverride("hover_pressed", activeHoverBox);
            _snapBtn.AddThemeColorOverride("font_pressed_color", p.IsLight ? p.AccentPrimary : p.TextOnAccent);
            _snapBtn.AddThemeColorOverride("font_hover_pressed_color", p.IsLight ? p.AccentPrimary : p.TextOnAccent);
        }
        else
        {
            _snapBtn.RemoveThemeStyleboxOverride("pressed");
            _snapBtn.RemoveThemeStyleboxOverride("hover_pressed");
            _snapBtn.RemoveThemeColorOverride("font_pressed_color");
            _snapBtn.RemoveThemeColorOverride("font_hover_pressed_color");
        }
    }

    public bool SnapEnabled
    {
        get => _snapEnabled;
        set
        {
            if (_snapEnabled == value && _snapBtn.ButtonPressed == value)
                return;

            _snapEnabled = value;
            _suppressSnapSignal = true;
            _snapBtn.ButtonPressed = value;
            _suppressSnapSignal = false;
            UpdateSnapButtonVisuals(WorkspaceThemeManager.CurrentPalette);
            QueueRedraw();
        }
    }

    public float GridStep
    {
        get => _gridStep;
        set
        {
            var clamped = Math.Clamp(value, 10f, 60f);
            if (MathF.Abs(_gridStep - clamped) < 0.01f)
                return;

            _gridStep = clamped;
            UpdateSnapButtonVisuals(WorkspaceThemeManager.CurrentPalette);
            QueueRedraw();
        }
    }

    public GraphPosition SnapPosition(GraphPosition pos)
    {
        if (!_snapEnabled)
            return pos;

        return new GraphPosition(
            MathF.Round(pos.X / _gridStep) * _gridStep,
            MathF.Round(pos.Y / _gridStep) * _gridStep);
    }

    public GraphPosition SnapPositionToGridAlways(GraphPosition pos) => new(
        MathF.Round(pos.X / _gridStep) * _gridStep,
        MathF.Round(pos.Y / _gridStep) * _gridStep);

    public Func<Variant, bool>? CanDropAnimationCallback { get; set; }
    public bool IsPlaybackLocked { get; set; }

    public event Action<bool>? SnapEnabledChanged;

    public event Action<string, string>? ConnectionRequested;
    public event Action<string, string>? DisconnectionRequested;
    public event Action<IReadOnlyDictionary<string, GraphPosition>>? NodesMoved;
    public event Action<string?>? PrimarySelectionChanged;
    public event Action<IReadOnlyList<string>>? DeleteNodesRequested;
    public event Action? CopyRequested;
    public event Action? CutRequested;
    public event Action? PasteRequested;
    public event Action? DuplicateRequested;
    public event Action? SelectAllRequested;
    public event Action<string>? NodeContextMenuRequested;
    public event Action<GraphPosition>? CanvasContextMenuRequested;
    public event Action<GraphPosition, Variant>? AnimationDropped;
    public event Action? ArrangeVerticalRequested;
    public event Action? PlaybackEditBlocked;

    public IReadOnlyList<string> GetSelectedNodeIds()
    {
        return _selectedNodeIds
            .Where(id => _nodes.ContainsKey(id))
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();
    }

    public void SetGraphVisuals(
        IReadOnlyList<SceneFlowNodeCard> nodes,
        IReadOnlyList<SceneFlowEdgeVisual> edges,
        string? primarySelectedNodeId)
    {
        _nodes.Clear();
        _nodeHeights.Clear();
        foreach (var node in nodes)
        {
            _nodes[node.NodeId] = node;
            _nodeHeights[node.NodeId] = ComputeNodeHeight(node);
        }

        _edges.Clear();
        _edges.AddRange(edges);

        _selectedNodeIds.RemoveWhere(id => !_nodes.ContainsKey(id));
        _primarySelectedNodeId = primarySelectedNodeId is not null && _nodes.ContainsKey(primarySelectedNodeId)
            ? primarySelectedNodeId
            : null;

        if (_primarySelectedNodeId is not null)
            _selectedNodeIds.Add(_primarySelectedNodeId);

        QueueRedraw();
    }

    public void SetSelection(IEnumerable<string> selectedIds, string? primaryNodeId)
    {
        _selectedNodeIds.Clear();
        foreach (var id in selectedIds)
        {
            if (_nodes.ContainsKey(id))
                _selectedNodeIds.Add(id);
        }

        _primarySelectedNodeId = primaryNodeId is not null && _nodes.ContainsKey(primaryNodeId)
            ? primaryNodeId
            : _selectedNodeIds.FirstOrDefault();

        if (_primarySelectedNodeId is not null)
            _selectedNodeIds.Add(_primarySelectedNodeId);

        QueueRedraw();
    }

    public void SelectAllNodes()
    {
        _selectedNodeIds.Clear();
        foreach (var id in _nodes.Keys)
            _selectedNodeIds.Add(id);

        if (_primarySelectedNodeId is null || !_nodes.ContainsKey(_primarySelectedNodeId))
            _primarySelectedNodeId = _nodes.Keys.OrderBy(k => k, StringComparer.Ordinal).FirstOrDefault();

        QueueRedraw();
    }

    public void ResetViewToTop()
    {
        _panOffset = new Vector2(24f, 52f);
        _zoom = 1.0f;
        UpdateZoomLabel();
        QueueRedraw();
    }

    public void FitToNodes()
    {
        if (_nodes.Count == 0 || Size.X < 40f || Size.Y < 60f)
        {
            ResetViewToTop();
            return;
        }

        var minX = float.MaxValue;
        var minY = float.MaxValue;
        var maxX = float.MinValue;
        var maxY = float.MinValue;
        foreach (var (id, node) in _nodes)
        {
            var h = _nodeHeights[id];
            if (node.Position.X < minX) minX = node.Position.X;
            if (node.Position.Y < minY) minY = node.Position.Y;
            if (node.Position.X + NodeWidth > maxX) maxX = node.Position.X + NodeWidth;
            if (node.Position.Y + h > maxY) maxY = node.Position.Y + h;
        }

        const float padX = 28f;
        const float padTop = ToolbarClearanceY + 18f;
        const float padBottom = 28f;
        var contentW = MathF.Max(1f, maxX - minX);
        var contentH = MathF.Max(1f, maxY - minY);
        var availW = MathF.Max(40f, Size.X - (padX * 2f));
        var availH = MathF.Max(40f, Size.Y - padTop - padBottom);

        _zoom = Mathf.Clamp(MathF.Min(availW / contentW, availH / contentH), MinZoom, 1.15f);
        var scaledW = contentW * _zoom;
        var scaledH = contentH * _zoom;
        var offX = padX + MathF.Max(0f, (availW - scaledW) * 0.5f) - (minX * _zoom);
        var offY = padTop + MathF.Max(0f, (availH - scaledH) * 0.5f) - (minY * _zoom);
        _panOffset = new Vector2(offX, offY);
        UpdateZoomLabel();
        QueueRedraw();
    }

    public override bool _CanDropData(Vector2 atPosition, Variant data)
    {
        return CanDropAnimationCallback?.Invoke(data) ?? false;
    }

    public override void _DropData(Vector2 atPosition, Variant data)
    {
        var graphPos = ScreenToGraph(atPosition);
        var centered = SnapPosition(new GraphPosition(graphPos.X - (NodeWidth * 0.5f), graphPos.Y - 28f));
        AnimationDropped?.Invoke(centered, data);
    }

    public override void _GuiInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventKey keyEvent when keyEvent.Pressed && !keyEvent.Echo:
                HandleKeyInput(keyEvent);
                break;

            case InputEventMouseButton mb:
                HandleMouseButton(mb);
                break;

            case InputEventMouseMotion mm:
                HandleMouseMotion(mm);
                break;
        }
    }

    public Func<ModularRender.Core.Settings.KeyboardShortcutMap>? ShortcutMapProvider { get; set; }

    private void HandleKeyInput(InputEventKey keyEvent)
    {
        if (keyEvent.Keycode is Key.Delete or Key.Backspace)
        {
            var selected = GetSelectedNodeIds();
            if (selected.Count > 0)
            {
                DeleteNodesRequested?.Invoke(selected);
                AcceptEvent();
            }

            return;
        }

        if (!GodotKeyBindingHelper.TryFromKeyEvent(keyEvent, out var chord))
            return;

        var shortcuts = ShortcutMapProvider?.Invoke() ?? ModularRender.Core.Settings.KeyboardShortcutMap.Default;

        if (shortcuts.Matches(ModularRender.Core.Settings.ShortcutActionIds.GraphCopy, chord))
        {
            CopyRequested?.Invoke();
            AcceptEvent();
        }
        else if (shortcuts.Matches(ModularRender.Core.Settings.ShortcutActionIds.GraphCut, chord))
        {
            CutRequested?.Invoke();
            AcceptEvent();
        }
        else if (shortcuts.Matches(ModularRender.Core.Settings.ShortcutActionIds.GraphPaste, chord))
        {
            PasteRequested?.Invoke();
            AcceptEvent();
        }
        else if (shortcuts.Matches(ModularRender.Core.Settings.ShortcutActionIds.GraphDuplicate, chord))
        {
            DuplicateRequested?.Invoke();
            AcceptEvent();
        }
        else if (shortcuts.Matches(ModularRender.Core.Settings.ShortcutActionIds.GraphSelectAll, chord))
        {
            SelectAllRequested?.Invoke();
            AcceptEvent();
        }
    }

    private void HandleMouseButton(InputEventMouseButton mb)
    {
        if (mb.ButtonIndex == MouseButton.WheelUp && mb.Pressed)
        {
            ApplyZoomAroundPoint(mb.Position, 1.12f);
            AcceptEvent();
            return;
        }

        if (mb.ButtonIndex == MouseButton.WheelDown && mb.Pressed)
        {
            ApplyZoomAroundPoint(mb.Position, 0.89f);
            AcceptEvent();
            return;
        }

        if (mb.ButtonIndex == MouseButton.Middle)
        {
            _panning = mb.Pressed;
            AcceptEvent();
            return;
        }

        if (mb.ButtonIndex == MouseButton.Right)
        {
            if (mb.Pressed)
            {
                GrabFocus();
                _panning = true;
                _rightButtonDown = true;
                _rightPressPos = mb.Position;
                _rightDragged = false;
            }
            else
            {
                _panning = false;
                var wasQuickClick = _rightButtonDown && !_rightDragged;
                _rightButtonDown = false;
                if (wasQuickClick)
                {
                    var hitNode = HitTestNode(mb.Position);
                    if (hitNode is not null)
                    {
                        if (!_selectedNodeIds.Contains(hitNode))
                        {
                            _selectedNodeIds.Clear();
                            _selectedNodeIds.Add(hitNode);
                            _primarySelectedNodeId = hitNode;
                            PrimarySelectionChanged?.Invoke(_primarySelectedNodeId);
                            QueueRedraw();
                        }

                        NodeContextMenuRequested?.Invoke(hitNode);
                    }
                    else
                    {
                        var gPos = ScreenToGraph(mb.Position);
                        CanvasContextMenuRequested?.Invoke(new GraphPosition(gPos.X, gPos.Y));
                    }
                }
            }

            AcceptEvent();
            return;
        }

        if (mb.ButtonIndex != MouseButton.Left)
            return;

        if (mb.Pressed)
        {
            GrabFocus();

            // 1. Bottom Output Port -> start outgoing wire
            var outPortNode = HitTestOutputPort(mb.Position);
            if (outPortNode is not null)
            {
                if (IsPlaybackLocked)
                {
                    PlaybackEditBlocked?.Invoke();
                    AcceptEvent();
                    return;
                }

                _wiringFromNodeId = outPortNode;
                _wiringToNodeId = null;
                _rewiringDetachedFromId = null;
                _rewiringDetachedToId = null;
                _wireCursorScreen = mb.Position;
                QueueRedraw();
                AcceptEvent();
                return;
            }

            // 2. Top Input Port -> pull-to-disconnect existing incoming wire OR start reverse wire
            var inPortNode = HitTestInputPort(mb.Position);
            if (inPortNode is not null)
            {
                if (IsPlaybackLocked)
                {
                    PlaybackEditBlocked?.Invoke();
                    AcceptEvent();
                    return;
                }

                var incomingEdge = _edges.FirstOrDefault(e => string.Equals(e.ToNodeId, inPortNode, StringComparison.Ordinal));
                if (incomingEdge is not null)
                {
                    _wiringFromNodeId = incomingEdge.FromNodeId;
                    _wiringToNodeId = null;
                    _rewiringDetachedFromId = incomingEdge.FromNodeId;
                    _rewiringDetachedToId = incomingEdge.ToNodeId;
                }
                else
                {
                    _wiringFromNodeId = null;
                    _wiringToNodeId = inPortNode;
                    _rewiringDetachedFromId = null;
                    _rewiringDetachedToId = null;
                }

                _wireCursorScreen = mb.Position;
                QueueRedraw();
                AcceptEvent();
                return;
            }

            // 3. Node Card click -> select & begin drag
            var hitNode = HitTestNode(mb.Position);
            if (hitNode is not null)
            {
                var additive = mb.ShiftPressed || mb.IsCommandOrControlPressed();
                if (additive)
                {
                    if (!_selectedNodeIds.Remove(hitNode))
                    {
                        _selectedNodeIds.Add(hitNode);
                        _primarySelectedNodeId = hitNode;
                    }
                    else if (string.Equals(_primarySelectedNodeId, hitNode, StringComparison.Ordinal))
                    {
                        _primarySelectedNodeId = _selectedNodeIds.FirstOrDefault();
                    }
                }
                else
                {
                    if (!_selectedNodeIds.Contains(hitNode))
                    {
                        _selectedNodeIds.Clear();
                        _selectedNodeIds.Add(hitNode);
                    }

                    _primarySelectedNodeId = hitNode;
                }

                PrimarySelectionChanged?.Invoke(_primarySelectedNodeId);

                _draggingNodes = true;
                _dragStartMouseScreen = mb.Position;
                _dragStartNodePositions.Clear();
                foreach (var selId in _selectedNodeIds)
                {
                    if (_nodes.TryGetValue(selId, out var card))
                        _dragStartNodePositions[selId] = card.Position;
                }

                QueueRedraw();
                AcceptEvent();
                return;
            }

            // 4. Empty canvas -> start marquee box selection (or deselect on quick click)
            if (!mb.ShiftPressed && !mb.IsCommandOrControlPressed())
            {
                var hadSelection = _selectedNodeIds.Count > 0 || _primarySelectedNodeId is not null;
                _selectedNodeIds.Clear();
                _primarySelectedNodeId = null;
                if (hadSelection)
                    PrimarySelectionChanged?.Invoke(null);
            }

            _boxSelecting = true;
            _boxStartScreen = mb.Position;
            _boxCurrentScreen = mb.Position;
            QueueRedraw();
            AcceptEvent();
        }
        else
        {
            // Mouse release
            if (_wiringFromNodeId is not null || _wiringToNodeId is not null)
            {
                CompleteWireDrag(mb.Position);
                AcceptEvent();
                return;
            }

            if (_draggingNodes)
            {
                CompleteNodeDrag();
                AcceptEvent();
                return;
            }

            if (_boxSelecting)
            {
                CompleteBoxSelect();
                AcceptEvent();
            }
        }
    }

    private void HandleMouseMotion(InputEventMouseMotion mm)
    {
        if (_panning)
        {
            if (_rightButtonDown && mm.Position.DistanceTo(_rightPressPos) > 5f)
                _rightDragged = true;

            _panOffset += mm.Relative;
            QueueRedraw();
            AcceptEvent();
            return;
        }

        if (_wiringFromNodeId is not null || _wiringToNodeId is not null)
        {
            _wireCursorScreen = mm.Position;
            _hoveredInputPortNodeId = HitTestInputPort(mm.Position);
            _hoveredOutputPortNodeId = HitTestOutputPort(mm.Position);
            _hoveredNodeId = HitTestNode(mm.Position);
            QueueRedraw();
            AcceptEvent();
            return;
        }

        if (_draggingNodes)
        {
            if (IsPlaybackLocked)
            {
                _draggingNodes = false;
                _dragStartNodePositions.Clear();
                PlaybackEditBlocked?.Invoke();
                AcceptEvent();
                return;
            }

            var deltaGraph = (mm.Position - _dragStartMouseScreen) / _zoom;
            var effectiveSnap = _snapEnabled ^ mm.AltPressed;
            foreach (var (id, startPos) in _dragStartNodePositions)
            {
                if (!_nodes.TryGetValue(id, out var card))
                    continue;

                var nx = startPos.X + deltaGraph.X;
                var ny = startPos.Y + deltaGraph.Y;
                if (effectiveSnap)
                {
                    nx = MathF.Round(nx / _gridStep) * _gridStep;
                    ny = MathF.Round(ny / _gridStep) * _gridStep;
                }

                _nodes[id] = card with { Position = new GraphPosition(nx, ny) };
            }

            QueueRedraw();
            AcceptEvent();
            return;
        }

        if (_boxSelecting)
        {
            _boxCurrentScreen = mm.Position;
            QueueRedraw();
            AcceptEvent();
            return;
        }

        // Hover updates for port & card highlights
        var prevIn = _hoveredInputPortNodeId;
        var prevOut = _hoveredOutputPortNodeId;
        var prevNode = _hoveredNodeId;

        _hoveredOutputPortNodeId = HitTestOutputPort(mm.Position);
        _hoveredInputPortNodeId = _hoveredOutputPortNodeId is null ? HitTestInputPort(mm.Position) : null;
        _hoveredNodeId = (_hoveredOutputPortNodeId is null && _hoveredInputPortNodeId is null)
            ? HitTestNode(mm.Position)
            : null;

        MouseDefaultCursorShape = (_hoveredOutputPortNodeId is not null || _hoveredInputPortNodeId is not null)
            ? CursorShape.Cross
            : (_hoveredNodeId is not null ? CursorShape.PointingHand : CursorShape.Arrow);

        if (!string.Equals(prevIn, _hoveredInputPortNodeId, StringComparison.Ordinal) ||
            !string.Equals(prevOut, _hoveredOutputPortNodeId, StringComparison.Ordinal) ||
            !string.Equals(prevNode, _hoveredNodeId, StringComparison.Ordinal))
        {
            QueueRedraw();
        }
    }

    private void CompleteWireDrag(Vector2 releasePos)
    {
        var fromId = _wiringFromNodeId;
        var toId = _wiringToNodeId;
        var detachedFrom = _rewiringDetachedFromId;
        var detachedTo = _rewiringDetachedToId;

        _wiringFromNodeId = null;
        _wiringToNodeId = null;
        _rewiringDetachedFromId = null;
        _rewiringDetachedToId = null;

        if (fromId is not null)
        {
            var targetId = HitTestInputPort(releasePos) ?? HitTestNode(releasePos);
            if (targetId is not null && !string.Equals(targetId, fromId, StringComparison.Ordinal))
            {
                if (detachedFrom is not null && detachedTo is not null &&
                    !string.Equals(targetId, detachedTo, StringComparison.Ordinal))
                {
                    DisconnectionRequested?.Invoke(detachedFrom, detachedTo);
                }

                ConnectionRequested?.Invoke(fromId, targetId);
            }
            else if (detachedFrom is not null && detachedTo is not null && targetId is null)
            {
                DisconnectionRequested?.Invoke(detachedFrom, detachedTo);
            }
        }
        else if (toId is not null)
        {
            var sourceId = HitTestOutputPort(releasePos) ?? HitTestNode(releasePos);
            if (sourceId is not null && !string.Equals(sourceId, toId, StringComparison.Ordinal))
                ConnectionRequested?.Invoke(sourceId, toId);
        }

        QueueRedraw();
    }

    private void CompleteNodeDrag()
    {
        _draggingNodes = false;
        var moved = new Dictionary<string, GraphPosition>(StringComparer.Ordinal);
        foreach (var (id, startPos) in _dragStartNodePositions)
        {
            if (!_nodes.TryGetValue(id, out var card))
                continue;

            if (MathF.Abs(card.Position.X - startPos.X) > 0.5f ||
                MathF.Abs(card.Position.Y - startPos.Y) > 0.5f)
            {
                moved[id] = card.Position;
            }
        }

        _dragStartNodePositions.Clear();
        if (moved.Count > 0)
            NodesMoved?.Invoke(moved);

        QueueRedraw();
    }

    private void CompleteBoxSelect()
    {
        _boxSelecting = false;
        var rect = MakeNormalizedRect(_boxStartScreen, _boxCurrentScreen);
        if (rect.Size.X > 4f || rect.Size.Y > 4f)
        {
            foreach (var (id, node) in _nodes)
            {
                var cardRect = GetNodeScreenRect(node);
                if (rect.Intersects(cardRect))
                {
                    _selectedNodeIds.Add(id);
                    _primarySelectedNodeId ??= id;
                }
            }

            PrimarySelectionChanged?.Invoke(_primarySelectedNodeId);
        }

        QueueRedraw();
    }

    private void ApplyZoomAroundCenter(float factor)
    {
        ApplyZoomAroundPoint(Size * 0.5f, factor);
    }

    private void ApplyZoomAroundPoint(Vector2 pivotScreen, float factor)
    {
        var graphBefore = ScreenToGraph(pivotScreen);
        _zoom = Mathf.Clamp(_zoom * factor, MinZoom, MaxZoom);
        _panOffset = pivotScreen - (graphBefore * _zoom);
        UpdateZoomLabel();
        QueueRedraw();
    }

    private void ResetZoom()
    {
        var center = Size * 0.5f;
        var graphBefore = ScreenToGraph(center);
        _zoom = 1.0f;
        _panOffset = center - (graphBefore * _zoom);
        UpdateZoomLabel();
        QueueRedraw();
    }

    private void UpdateZoomLabel()
    {
        _zoomResetBtn.Text = $"{(int)MathF.Round(_zoom * 100f)}%";
    }

    public override void _Draw()
    {
        var p = WorkspaceThemeManager.CurrentPalette;
        var canvasRect = new Rect2(Vector2.Zero, Size);

        // 1. Background & Grid
        DrawRect(canvasRect, p.CanvasBackground);
        DrawBackgroundGrid(p);

        // 2. Connections (bottom-center output -> top-center input)
        foreach (var edge in _edges)
        {
            if (_rewiringDetachedFromId is not null &&
                string.Equals(edge.FromNodeId, _rewiringDetachedFromId, StringComparison.Ordinal) &&
                string.Equals(edge.ToNodeId, _rewiringDetachedToId, StringComparison.Ordinal))
            {
                continue;
            }

            if (!_nodes.TryGetValue(edge.FromNodeId, out var fromNode) ||
                !_nodes.TryGetValue(edge.ToNodeId, out var toNode))
            {
                continue;
            }

            var fromScreen = GetOutputPortScreenPos(fromNode);
            var toScreen = GetInputPortScreenPos(toNode);
            var wireColor = edge.IsAutoBridged
                ? p.SeverityWarning
                : fromNode.AccentColor.Lerp(toNode.AccentColor, 0.5f);
            var isHighlighted = _selectedNodeIds.Contains(edge.FromNodeId) || _selectedNodeIds.Contains(edge.ToNodeId);
            DrawVerticalConnection(fromScreen, toScreen, wireColor, isHighlighted ? 3.0f : 2.3f);
        }

        // 3. Live wiring preview
        if (_wiringFromNodeId is not null && _nodes.TryGetValue(_wiringFromNodeId, out var wireSrc))
        {
            var fromScreen = GetOutputPortScreenPos(wireSrc);
            var snapTarget = _hoveredInputPortNodeId ?? _hoveredNodeId;
            var toScreen = snapTarget is not null &&
                           !string.Equals(snapTarget, _wiringFromNodeId, StringComparison.Ordinal) &&
                           _nodes.TryGetValue(snapTarget, out var dstCard)
                ? GetInputPortScreenPos(dstCard)
                : _wireCursorScreen;
            DrawVerticalConnection(fromScreen, toScreen, p.AccentHover, 2.8f);
        }
        else if (_wiringToNodeId is not null && _nodes.TryGetValue(_wiringToNodeId, out var wireDst))
        {
            var toScreen = GetInputPortScreenPos(wireDst);
            var snapSource = _hoveredOutputPortNodeId ?? _hoveredNodeId;
            var fromScreen = snapSource is not null &&
                             !string.Equals(snapSource, _wiringToNodeId, StringComparison.Ordinal) &&
                             _nodes.TryGetValue(snapSource, out var srcCard)
                ? GetOutputPortScreenPos(srcCard)
                : _wireCursorScreen;
            DrawVerticalConnection(fromScreen, toScreen, p.AccentHover, 2.8f);
        }

        // 4. Node Cards (unselected first, then selected on top so selection borders never clip)
        var font = ThemeDB.FallbackFont;
        foreach (var node in _nodes.Values)
        {
            if (!_selectedNodeIds.Contains(node.NodeId))
                DrawNodeCard(node, isSelected: false, p, font);
        }

        foreach (var node in _nodes.Values)
        {
            if (_selectedNodeIds.Contains(node.NodeId))
                DrawNodeCard(node, isSelected: true, p, font);
        }

        // 5. Box Selection Marquee
        if (_boxSelecting)
        {
            var box = MakeNormalizedRect(_boxStartScreen, _boxCurrentScreen);
            DrawRect(box, p.SelectionFill);
            DrawRect(box, p.SelectionBorder, filled: false, width: 1.5f);
        }
    }

    private void DrawBackgroundGrid(WorkspaceThemePalette p)
    {
        var minorStep = _gridStep * _zoom;
        var majorStep = _gridStep * 5f * _zoom;

        if (!_snapEnabled)
        {
            // When Snap is disabled, keep the canvas clean with only subtle major reference guides
            // so toggling Snap gives immediate visual feedback.
            if (majorStep >= 18f)
            {
                var subtleMajor = new Color(p.CanvasGridMajor.R, p.CanvasGridMajor.G, p.CanvasGridMajor.B, p.CanvasGridMajor.A * 0.35f);
                var startX = ((_panOffset.X % majorStep) + majorStep) % majorStep;
                for (var x = startX; x < Size.X; x += majorStep)
                    DrawLine(new Vector2(x, 0f), new Vector2(x, Size.Y), subtleMajor, 1f);

                var startY = ((_panOffset.Y % majorStep) + majorStep) % majorStep;
                for (var y = startY; y < Size.Y; y += majorStep)
                    DrawLine(new Vector2(0f, y), new Vector2(Size.X, y), subtleMajor, 1f);
            }

            return;
        }

        var minorColor = p.CanvasGridMinor;
        var majorColor = p.CanvasGridMajor;

        if (minorStep >= 10f)
        {
            var startX = ((_panOffset.X % minorStep) + minorStep) % minorStep;
            for (var x = startX; x < Size.X; x += minorStep)
                DrawLine(new Vector2(x, 0f), new Vector2(x, Size.Y), minorColor, 1f);

            var startY = ((_panOffset.Y % minorStep) + minorStep) % minorStep;
            for (var y = startY; y < Size.Y; y += minorStep)
                DrawLine(new Vector2(0f, y), new Vector2(Size.X, y), minorColor, 1f);
        }

        if (majorStep >= 18f)
        {
            var startX = ((_panOffset.X % majorStep) + majorStep) % majorStep;
            for (var x = startX; x < Size.X; x += majorStep)
                DrawLine(new Vector2(x, 0f), new Vector2(x, Size.Y), majorColor, 1f);

            var startY = ((_panOffset.Y % majorStep) + majorStep) % majorStep;
            for (var y = startY; y < Size.Y; y += majorStep)
                DrawLine(new Vector2(0f, y), new Vector2(Size.X, y), majorColor, 1f);

            // Crisp snap dots at major intersections for unmistakable Snap-ON feedback.
            var dotColor = new Color(p.AccentPrimary.R, p.AccentPrimary.G, p.AccentPrimary.B, p.IsLight ? 0.36f : 0.42f);
            for (var x = startX; x < Size.X; x += majorStep)
            {
                for (var y = startY; y < Size.Y; y += majorStep)
                    DrawRect(new Rect2(x - 1.5f, y - 1.5f, 3f, 3f), dotColor);
            }
        }
    }

    private void DrawNodeCard(SceneFlowNodeCard node, bool isSelected, WorkspaceThemePalette p, Font? font)
    {
        var rect = GetNodeScreenRect(node);
        var titleH = TitleBarHeight * _zoom;
        var corner = MathF.Max(2f, CornerRadius * _zoom);
        var isHovered = string.Equals(_hoveredNodeId, node.NodeId, StringComparison.Ordinal);

        // Soft outer selection glow
        if (isSelected)
        {
            DrawRoundedRect(
                rect.Grow(3.5f),
                new Color(p.AccentPrimary.R, p.AccentPrimary.G, p.AccentPrimary.B, 0.20f),
                filled: true,
                width: 0f,
                radius: corner + 3f);
            DrawRoundedRect(
                rect.Grow(1.5f),
                new Color(p.AccentHover.R, p.AccentHover.G, p.AccentHover.B, 0.35f),
                filled: true,
                width: 0f,
                radius: corner + 1.5f);
        }

        // Card body
        var bodyFill = isSelected ? p.SurfaceElevated : p.SurfacePanel;
        DrawRoundedRect(rect, bodyFill, filled: true, width: 0f, radius: corner);

        // Titlebar fill
        var titleRect = new Rect2(rect.Position, new Vector2(rect.Size.X, titleH));
        var titleFill = isSelected ? p.ButtonPressed : p.SurfaceHeader;
        DrawTopRoundedRect(titleRect, titleFill, corner);

        // Accent left strip on titlebar
        var accentStrip = new Rect2(rect.Position.X + 1.5f, rect.Position.Y + 4f * _zoom, 3.5f * _zoom, titleH - 8f * _zoom);
        DrawRect(accentStrip, node.AccentColor);

        // Titlebar separator line
        DrawLine(
            new Vector2(rect.Position.X + 1f, rect.Position.Y + titleH),
            new Vector2(rect.End.X - 1f, rect.Position.Y + titleH),
            isSelected ? p.BorderAccent : p.BorderSubtle,
            1f);

        // Crisp card border (prominent bright border when selected!)
        var borderColor = isSelected
            ? p.AccentHover
            : (isHovered ? p.BorderStrong : p.BorderSubtle);
        var borderWidth = isSelected ? 2.4f : 1.2f;
        DrawRoundedRect(rect, borderColor, filled: false, width: borderWidth, radius: corner);

        // Card text
        if (font is not null && _zoom >= 0.42f)
        {
            var padX = 11f * _zoom;
            var maxW = MathF.Max(20f, rect.Size.X - (padX * 2f));
            var titleFontSize = Math.Max(9, (int)MathF.Round(13f * _zoom));
            var bodyFontSize = Math.Max(8, (int)MathF.Round(11.5f * _zoom));

            var titleText = node.IsEntry ? $"[ENTRY] {node.Title}" : node.Title;
            DrawString(
                font,
                new Vector2(rect.Position.X + padX, rect.Position.Y + (titleH * 0.68f)),
                titleText,
                HorizontalAlignment.Left,
                maxW,
                titleFontSize,
                p.TextPrimary);

            var yCursor = rect.Position.Y + titleH + ((BodyPadTop + 12f) * _zoom);
            DrawString(
                font,
                new Vector2(rect.Position.X + padX, yCursor),
                node.Subtitle,
                HorizontalAlignment.Left,
                maxW,
                bodyFontSize,
                p.TextSecondary);

            if (!string.IsNullOrWhiteSpace(node.ParamSummary))
            {
                yCursor += BodyLineHeight * _zoom;
                DrawString(
                    font,
                    new Vector2(rect.Position.X + padX, yCursor),
                    node.ParamSummary,
                    HorizontalAlignment.Left,
                    maxW,
                    bodyFontSize,
                    p.GraphParamText);
            }

            if (!string.IsNullOrWhiteSpace(node.BridgeSummary))
            {
                yCursor += BodyLineHeight * _zoom;
                DrawString(
                    font,
                    new Vector2(rect.Position.X + padX, yCursor),
                    node.BridgeSummary,
                    HorizontalAlignment.Left,
                    maxW,
                    bodyFontSize,
                    p.SeverityWarning);
            }
        }

        // Top Input Port & Bottom Output Port
        var inPos = GetInputPortScreenPos(node);
        var outPos = GetOutputPortScreenPos(node);
        var isInHot = string.Equals(_hoveredInputPortNodeId, node.NodeId, StringComparison.Ordinal) ||
                      (_wiringFromNodeId is not null && !string.Equals(_wiringFromNodeId, node.NodeId, StringComparison.Ordinal) &&
                       string.Equals(_hoveredNodeId, node.NodeId, StringComparison.Ordinal));
        var isOutHot = string.Equals(_hoveredOutputPortNodeId, node.NodeId, StringComparison.Ordinal) ||
                       string.Equals(_wiringFromNodeId, node.NodeId, StringComparison.Ordinal) ||
                       (_wiringToNodeId is not null && !string.Equals(_wiringToNodeId, node.NodeId, StringComparison.Ordinal) &&
                        string.Equals(_hoveredNodeId, node.NodeId, StringComparison.Ordinal));

        DrawPortSocket(inPos, node.AccentColor, isInHot, p);
        DrawPortSocket(outPos, node.AccentColor, isOutHot, p);
    }

    private void DrawPortSocket(Vector2 center, Color accent, bool isHot, WorkspaceThemePalette p)
    {
        var r = MathF.Max(4f, (isHot ? PortRadius + 2f : PortRadius) * _zoom);
        DrawCircle(center, r + 1.8f, p.CanvasBackground);
        DrawCircle(center, r, isHot ? p.AccentHover : accent);
        DrawArc(center, r, 0f, Mathf.Tau, 20, isHot ? p.TextOnAccent : p.BorderStrong, 1.2f, antialiased: true);
    }

    private void DrawVerticalConnection(Vector2 from, Vector2 to, Color color, float width)
    {
        var dy = to.Y - from.Y;
        var dx = to.X - from.X;
        var portR = PortRadius * _zoom;
        var start = new Vector2(from.X, from.Y + (portR * 0.4f));
        var end = new Vector2(to.X, to.Y - (portR * 1.1f));

        Vector2[] pts;
        if (dy >= -8f * _zoom)
        {
            var tangent = Mathf.Clamp(MathF.Max(MathF.Abs(dy) * 0.48f, MathF.Abs(dx) * 0.22f), 28f * _zoom, 130f * _zoom);
            var c1 = new Vector2(start.X, start.Y + tangent);
            var c2 = new Vector2(end.X, end.Y - tangent);
            pts = SampleCubicBezier(start, c1, c2, end, steps: 22);
        }
        else
        {
            // Clean side detour for upward / backward links so wires never cross over node bodies.
            var sideOffset = ((NodeWidth * 0.5f) + 34f) * _zoom;
            var detourX = (dx >= 0f ? MathF.Max(start.X, end.X) + sideOffset : MathF.Min(start.X, end.X) - sideOffset);
            var drop = 26f * _zoom;
            var mid = new Vector2(detourX, (start.Y + end.Y) * 0.5f);
            var part1 = SampleCubicBezier(start, new Vector2(start.X, start.Y + drop), new Vector2(detourX, start.Y + drop), mid, 12);
            var part2 = SampleCubicBezier(mid, new Vector2(detourX, end.Y - drop), new Vector2(end.X, end.Y - drop), end, 12);
            pts = [.. part1, .. part2.Skip(1)];
        }

        DrawPolyline(pts, color, width, antialiased: true);

        // Crisp downward arrowhead pointing directly into the top input port
        var dir = pts.Length >= 2 ? (pts[^1] - pts[^2]).Normalized() : Vector2.Down;
        if (dir.LengthSquared() < 0.01f)
            dir = Vector2.Down;
        var arrowLen = Mathf.Clamp(9f * _zoom, 6f, 12f);
        var wing = new Vector2(-dir.Y, dir.X) * (arrowLen * 0.52f);
        var tip = end + (dir * 2f);
        var basePt = tip - (dir * arrowLen);
        DrawColoredPolygon([tip, basePt + wing, basePt - wing], color);
    }

    private static Vector2[] SampleCubicBezier(Vector2 p0, Vector2 c1, Vector2 c2, Vector2 p3, int steps)
    {
        var pts = new Vector2[steps + 1];
        for (var i = 0; i <= steps; i++)
        {
            var t = i / (float)steps;
            var u = 1f - t;
            pts[i] =
                (u * u * u * p0) +
                (3f * u * u * t * c1) +
                (3f * u * t * t * c2) +
                (t * t * t * p3);
        }

        return pts;
    }

    private void DrawRoundedRect(Rect2 rect, Color color, bool filled, float width, float radius)
    {
        var r = MathF.Min(radius, MathF.Min(rect.Size.X, rect.Size.Y) * 0.45f);
        var pts = BuildRoundedRectPoints(rect, r, r, r, r);
        if (filled)
        {
            DrawColoredPolygon(pts, color);
        }
        else
        {
            var closed = new Vector2[pts.Length + 1];
            Array.Copy(pts, closed, pts.Length);
            closed[^1] = pts[0];
            DrawPolyline(closed, color, width, antialiased: true);
        }
    }

    private void DrawTopRoundedRect(Rect2 rect, Color color, float radius)
    {
        var r = MathF.Min(radius, MathF.Min(rect.Size.X, rect.Size.Y) * 0.45f);
        var pts = BuildRoundedRectPoints(rect, r, r, 0f, 0f);
        DrawColoredPolygon(pts, color);
    }

    private static Vector2[] BuildRoundedRectPoints(Rect2 rect, float rTL, float rTR, float rBR, float rBL)
    {
        var pts = new List<Vector2>(24);
        AppendCornerArc(pts, new Vector2(rect.Position.X + rTL, rect.Position.Y + rTL), rTL, Mathf.Pi, Mathf.Pi * 1.5f);
        AppendCornerArc(pts, new Vector2(rect.End.X - rTR, rect.Position.Y + rTR), rTR, Mathf.Pi * 1.5f, Mathf.Tau);
        AppendCornerArc(pts, new Vector2(rect.End.X - rBR, rect.End.Y - rBR), rBR, 0f, Mathf.Pi * 0.5f);
        AppendCornerArc(pts, new Vector2(rect.Position.X + rBL, rect.End.Y - rBL), rBL, Mathf.Pi * 0.5f, Mathf.Pi);
        return pts.ToArray();
    }

    private static void AppendCornerArc(List<Vector2> pts, Vector2 center, float radius, float startAngle, float endAngle)
    {
        if (radius <= 0.5f)
        {
            pts.Add(center);
            return;
        }

        const int segs = 4;
        for (var i = 0; i <= segs; i++)
        {
            var a = startAngle + ((endAngle - startAngle) * (i / (float)segs));
            pts.Add(new Vector2(center.X + (MathF.Cos(a) * radius), center.Y + (MathF.Sin(a) * radius)));
        }
    }

    private static float ComputeNodeHeight(SceneFlowNodeCard node)
    {
        var lines = 1; // Subtitle
        if (!string.IsNullOrWhiteSpace(node.ParamSummary))
            lines++;
        if (!string.IsNullOrWhiteSpace(node.BridgeSummary))
            lines++;
        return TitleBarHeight + BodyPadTop + BodyPadBottom + (lines * BodyLineHeight);
    }

    private Vector2 GraphToScreen(Vector2 graphPos) => _panOffset + (graphPos * _zoom);
    private Vector2 ScreenToGraph(Vector2 screenPos) => (screenPos - _panOffset) / MathF.Max(0.1f, _zoom);

    private Rect2 GetNodeScreenRect(SceneFlowNodeCard node)
    {
        var h = _nodeHeights.TryGetValue(node.NodeId, out var cachedH) ? cachedH : ComputeNodeHeight(node);
        var topLeft = GraphToScreen(new Vector2(node.Position.X, node.Position.Y));
        return new Rect2(topLeft, new Vector2(NodeWidth * _zoom, h * _zoom));
    }

    private Vector2 GetInputPortScreenPos(SceneFlowNodeCard node)
    {
        var rect = GetNodeScreenRect(node);
        return new Vector2(rect.Position.X + (rect.Size.X * 0.5f), rect.Position.Y);
    }

    private Vector2 GetOutputPortScreenPos(SceneFlowNodeCard node)
    {
        var rect = GetNodeScreenRect(node);
        return new Vector2(rect.Position.X + (rect.Size.X * 0.5f), rect.End.Y);
    }

    private string? HitTestInputPort(Vector2 screenPos)
    {
        var rSq = PortHitRadiusScreen * PortHitRadiusScreen;
        foreach (var node in _nodes.Values)
        {
            if (GetInputPortScreenPos(node).DistanceSquaredTo(screenPos) <= rSq)
                return node.NodeId;
        }

        return null;
    }

    private string? HitTestOutputPort(Vector2 screenPos)
    {
        var rSq = PortHitRadiusScreen * PortHitRadiusScreen;
        foreach (var node in _nodes.Values)
        {
            if (GetOutputPortScreenPos(node).DistanceSquaredTo(screenPos) <= rSq)
                return node.NodeId;
        }

        return null;
    }

    private string? HitTestNode(Vector2 screenPos)
    {
        // Selected nodes draw on top, so hit-test them first.
        foreach (var node in _nodes.Values)
        {
            if (_selectedNodeIds.Contains(node.NodeId) && GetNodeScreenRect(node).HasPoint(screenPos))
                return node.NodeId;
        }

        foreach (var node in _nodes.Values)
        {
            if (!_selectedNodeIds.Contains(node.NodeId) && GetNodeScreenRect(node).HasPoint(screenPos))
                return node.NodeId;
        }

        return null;
    }

    private static Rect2 MakeNormalizedRect(Vector2 a, Vector2 b)
    {
        var min = new Vector2(MathF.Min(a.X, b.X), MathF.Min(a.Y, b.Y));
        var max = new Vector2(MathF.Max(a.X, b.X), MathF.Max(a.Y, b.Y));
        return new Rect2(min, max - min);
    }
}
