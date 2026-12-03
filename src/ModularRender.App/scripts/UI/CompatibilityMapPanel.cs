using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.Core.Animations;
using ModularRender.Core.Graph;
using ModularRender.Core.SceneGraph;
using CoreAnimationLibrary = ModularRender.Core.Packs.AnimationLibrary;

namespace ModularRender.App.UI;

/// <summary>
/// Interactive visual Animation Compatibility Map and spawner: renders a pan/zoomable directed
/// group transition graph highlighting live direct compatibility and auto-bridge routes from the
/// selected <see cref="SceneFlowNode"/>, paired with a filterable animation spawner list.
/// </summary>
public sealed partial class CompatibilityMapPanel : PanelContainer
{
    private readonly CoreAnimationLibrary _library;
    private CompatibilityGraph _compatibilityGraph;
    private readonly AnimationGraphController _controller;

    private readonly Button _modeSplitBtn;
    private readonly Button _modeMapBtn;
    private readonly Button _modeListBtn;
    private readonly Label _contextLabel;
    private readonly VSplitContainer _vSplit;
    private readonly PanelContainer _mapContainer;
    private readonly CompatibilityGraphCanvas _graphCanvas;
    private readonly VBoxContainer _spawnerContainer;
    private readonly LineEdit _filterInput;
    private readonly Button _clearGroupFilterBtn;
    private readonly VBoxContainer _listContainer;

    private string? _selectedMapGroupId;

    public CompatibilityMapPanel(
        CoreAnimationLibrary library,
        CompatibilityGraph compatibilityGraph,
        AnimationGraphController controller)
    {
        _library = library ?? throw new ArgumentNullException(nameof(library));
        _compatibilityGraph = compatibilityGraph ?? throw new ArgumentNullException(nameof(compatibilityGraph));
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));

        CustomMinimumSize = new Vector2(270, 0);
        SizeFlagsVertical = SizeFlags.ExpandFill;

        var rootVBox = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        AddChild(rootVBox);

        var headerRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rootVBox.AddChild(headerRow);

        headerRow.AddChild(new Label
        {
            Text = "Compatibility Map",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Modulate = new Color(0.92f, 0.96f, 1.0f)
        });

        _modeSplitBtn = new Button { Text = "Split", ToggleMode = true, ButtonPressed = true };
        _modeMapBtn = new Button { Text = "Graph", ToggleMode = true };
        _modeListBtn = new Button { Text = "List", ToggleMode = true };
        var fitBtn = new Button { Text = "Fit", TooltipText = "Reset visual map pan & zoom" };

        _modeSplitBtn.Pressed += () => SetViewMode(0);
        _modeMapBtn.Pressed += () => SetViewMode(1);
        _modeListBtn.Pressed += () => SetViewMode(2);
        headerRow.AddChild(_modeSplitBtn);
        headerRow.AddChild(_modeMapBtn);
        headerRow.AddChild(_modeListBtn);
        headerRow.AddChild(fitBtn);

        _contextLabel = new Label
        {
            Text = "Select a node to highlight outgoing compatibility & smart bridges.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = new Color(0.72f, 0.80f, 0.88f)
        };
        rootVBox.AddChild(_contextLabel);

        _vSplit = new VSplitContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SplitOffsets = [215]
        };
        rootVBox.AddChild(_vSplit);

        // 1. Visual Directed Group Graph Canvas
        _mapContainer = new PanelContainer
        {
            CustomMinimumSize = new Vector2(0, 175),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _graphCanvas = new CompatibilityGraphCanvas(_library, _compatibilityGraph);
        _graphCanvas.GroupClicked += groupId =>
        {
            _selectedMapGroupId = string.Equals(_selectedMapGroupId, groupId, StringComparison.Ordinal)
                ? null
                : groupId;
            Refresh();
        };
        _graphCanvas.GroupDoubleClicked += groupId =>
        {
            var anims = _library.GetByGroup(groupId);
            if (anims.Count > 0)
            {
                var connect = _controller.SelectedNodeId is not null;
                _controller.AddAnimationNode(anims[0].Id, connectFromSelected: connect);
            }
        };
        fitBtn.Pressed += () => _graphCanvas.ResetView();
        _mapContainer.AddChild(_graphCanvas);
        _vSplit.AddChild(_mapContainer);

        // 2. Searchable Animation Spawner List
        _spawnerContainer = new VBoxContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _vSplit.AddChild(_spawnerContainer);

        var filterRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _spawnerContainer.AddChild(filterRow);

        _filterInput = new LineEdit
        {
            PlaceholderText = "Filter name, group, or tag...",
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _filterInput.TextChanged += _ => Refresh();
        filterRow.AddChild(_filterInput);

        _clearGroupFilterBtn = new Button
        {
            Text = "All Groups",
            Visible = false
        };
        _clearGroupFilterBtn.Pressed += () =>
        {
            _selectedMapGroupId = null;
            Refresh();
        };
        filterRow.AddChild(_clearGroupFilterBtn);

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        _spawnerContainer.AddChild(scroll);

        _listContainer = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        scroll.AddChild(_listContainer);

        _controller.SelectionChanged += _ => Refresh();
        _controller.TrackCompiled += _ => Refresh();

        Refresh();
    }

    private void SetViewMode(int mode)
    {
        _modeSplitBtn.ButtonPressed = mode == 0;
        _modeMapBtn.ButtonPressed = mode == 1;
        _modeListBtn.ButtonPressed = mode == 2;

        _mapContainer.Visible = mode is 0 or 1;
        _spawnerContainer.Visible = mode is 0 or 2;
    }

    public void UpdateCompatibilityGraph(CompatibilityGraph compatibilityGraph)
    {
        _compatibilityGraph = compatibilityGraph ?? throw new ArgumentNullException(nameof(compatibilityGraph));
        _graphCanvas.UpdateGraph(_compatibilityGraph);
        Refresh();
    }

    public void Refresh()
    {
        foreach (var child in _listContainer.GetChildren())
        {
            _listContainer.RemoveChild(child);
            child.QueueFree();
        }

        ModularAnimation? selectedAnim = null;
        SmartBridgeConfig? activeBridgeCfg = null;
        IReadOnlyList<string>? activeBridgeIntermediates = null;
        string? targetGroupId = null;

        if (_controller.SelectedNodeId is string selectedId &&
            _controller.Graph.Nodes.TryGetValue(selectedId, out var selectedNode) &&
            _library.TryGetAnimation(selectedNode.AnimationId, out var foundAnim) &&
            foundAnim is not null)
        {
            selectedAnim = foundAnim;
            var outgoing = _controller.Graph.GetOutgoingLinks(selectedId);
            if (outgoing.Count > 0)
            {
                var link = outgoing[0];
                activeBridgeCfg = link.BridgeConfig;
                if (_controller.Graph.Nodes.TryGetValue(link.ToNodeId, out var toNode) &&
                    _library.TryGetAnimation(toNode.AnimationId, out var toAnim) &&
                    toAnim is not null)
                {
                    targetGroupId = toAnim.GroupId;
                }

                var resolved = _controller.LastCompiledTrack?.ResolvedBridges
                    .FirstOrDefault(b => string.Equals(b.LinkId, link.LinkId, StringComparison.Ordinal));
                activeBridgeIntermediates = resolved?.IntermediateAnimationIds;
            }

            _contextLabel.Text =
                $"From: {selectedAnim.EffectiveDisplayName} [{selectedAnim.GroupId} -> {selectedAnim.EffectiveExitStance ?? "any"}]";
        }
        else
        {
            _contextLabel.Text = "Click map group to filter | Double-click group to chain/spawn";
        }

        _clearGroupFilterBtn.Visible = _selectedMapGroupId is not null;
        if (_selectedMapGroupId is not null)
            _clearGroupFilterBtn.Text = $"[{_selectedMapGroupId}] x";

        _graphCanvas.UpdateState(
            sourceAnim: selectedAnim,
            activeTargetGroupId: targetGroupId,
            activeBridgeIntermediates: activeBridgeIntermediates,
            selectedFilterGroupId: _selectedMapGroupId);

        var query = _filterInput.Text.Trim();
        var groups = _library.GetAllGroups();
        var options = (activeBridgeCfg ?? new SmartBridgeConfig()).ToAutoConnectOptions();

        foreach (var groupId in groups)
        {
            if (_selectedMapGroupId is not null &&
                !string.Equals(groupId, _selectedMapGroupId, StringComparison.Ordinal))
            {
                continue;
            }

            var animsInGroup = _library.GetByGroup(groupId)
                .Where(a => MatchesFilter(a, query))
                .ToArray();

            if (animsInGroup.Length == 0)
                continue;

            var groupHeader = new Label
            {
                Text = $"[{groupId}]",
                Modulate = new Color(0.58f, 0.82f, 0.96f)
            };
            _listContainer.AddChild(groupHeader);

            foreach (var anim in animsInGroup)
                _listContainer.AddChild(CreateAnimationRow(anim, selectedAnim, options));
        }
    }

    private Control CreateAnimationRow(
        ModularAnimation anim,
        ModularAnimation? selectedAnim,
        AutoConnectOptions bridgeOptions)
    {
        var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var topRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        box.AddChild(topRow);

        var paramBadge = anim.Parameters.Count > 0 ? $" ({anim.Parameters.Count}p)" : string.Empty;
        var nameLabel = new Label
        {
            Text = $"{anim.EffectiveDisplayName}{paramBadge}",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipText = true,
            TooltipText = anim.Tags.Count > 0 ? $"Tags: {string.Join(", ", anim.Tags)}" : anim.Id
        };
        topRow.AddChild(nameLabel);

        var addBtn = new Button
        {
            Text = "+",
            TooltipText = $"Add '{anim.EffectiveDisplayName}' node"
        };
        addBtn.Pressed += () => _controller.AddAnimationNode(anim.Id, connectFromSelected: false);
        topRow.AddChild(addBtn);

        var chainBtn = new Button
        {
            Text = "->",
            TooltipText = "Add and connect after selected node",
            Disabled = selectedAnim is null
        };
        chainBtn.Pressed += () => _controller.AddAnimationNode(anim.Id, connectFromSelected: true);
        topRow.AddChild(chainBtn);

        var (statusText, statusColor) = DescribeCompatibility(selectedAnim, anim, bridgeOptions);
        var statusLabel = new Label
        {
            Text = statusText,
            Modulate = statusColor,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        box.AddChild(statusLabel);

        return box;
    }

    private (string Text, Color Color) DescribeCompatibility(
        ModularAnimation? fromAnim,
        ModularAnimation targetAnim,
        AutoConnectOptions bridgeOptions)
    {
        if (fromAnim is null)
        {
            var bridgeTag = CompatibilityGraph.IsBridgeAnimation(targetAnim) ? " | bridge" : string.Empty;
            return ($"  stance: {targetAnim.EntryStance ?? "any"} -> {targetAnim.EffectiveExitStance ?? "any"}{bridgeTag}",
                new Color(0.68f, 0.74f, 0.80f));
        }

        if (_compatibilityGraph.TryGetDirectEdge(fromAnim.Id, targetAnim.Id, out var direct) && direct is not null)
        {
            return direct.Reason switch
            {
                CompatibilityReason.SameGroup when direct.HasStanceMismatchWarning =>
                    ("  Same group (stance mismatch warning)", new Color(0.95f, 0.72f, 0.30f)),
                CompatibilityReason.SameGroup =>
                    ("  Direct: Intra-group neutral-point switch", new Color(0.42f, 0.90f, 0.62f)),
                CompatibilityReason.ParentGroupAndStanceMatch =>
                    ("  Direct: Parent group + stance match", new Color(0.45f, 0.86f, 0.98f)),
                CompatibilityReason.ParentGroup =>
                    ("  Direct: Parent group match", new Color(0.45f, 0.86f, 0.98f)),
                _ =>
                    ("  Direct: Stance match", new Color(0.56f, 0.82f, 0.94f))
            };
        }

        var path = AutoConnector.FindPath(_compatibilityGraph, fromAnim.Id, targetAnim.Id, bridgeOptions);
        if (path.IsSuccess)
        {
            var hops = path.IntermediateAnimationIds
                .Select(id => _library.TryGetAnimation(id, out var a) && a is not null ? a.EffectiveDisplayName : id);
            return ($"  Auto-Bridge: via {string.Join(" -> ", hops)}", new Color(0.96f, 0.80f, 0.38f));
        }

        return ($"  Incompatible (no bridge within {bridgeOptions.MaxHops} hop(s))", new Color(0.65f, 0.50f, 0.50f));
    }

    private static bool MatchesFilter(ModularAnimation anim, string query)
    {
        if (string.IsNullOrEmpty(query))
            return true;

        return anim.EffectiveDisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               anim.AnimationId.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               anim.GroupId.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               anim.Tags.Any(t => t.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Custom-drawn interactive directed graph view over <see cref="CompatibilityGraph"/> groups,
    /// supporting pan/zoom, live transition/bridge path highlighting, hover tooltips, and click-to-filter/spawn.
    /// </summary>
    private sealed partial class CompatibilityGraphCanvas : Control
    {
        private const float NodeWidth = 108f;
        private const float NodeHeight = 36f;

        private readonly CoreAnimationLibrary _library;
        private CompatibilityGraph _graph;
        private readonly Dictionary<string, Vector2> _groupPositions = new(StringComparer.Ordinal);
        private IReadOnlyList<GroupCompatibilityEdge> _groupEdges = [];

        private ModularAnimation? _sourceAnim;
        private string? _activeTargetGroupId;
        private HashSet<string> _bridgeGroupSet = new(StringComparer.Ordinal);
        private List<(string FromGroup, string ToGroup)> _highlightedRouteEdges = [];
        private string? _selectedFilterGroupId;
        private string? _hoveredGroupId;

        private Vector2 _panOffset = new(14f, 18f);
        private float _zoom = 0.88f;
        private bool _panning;

        public CompatibilityGraphCanvas(CoreAnimationLibrary library, CompatibilityGraph graph)
        {
            _library = library;
            _graph = graph;
            ClipContents = true;
            MouseFilter = MouseFilterEnum.Stop;
            ComputeLayout();
        }

        public event Action<string>? GroupClicked;
        public event Action<string>? GroupDoubleClicked;

        public void ResetView()
        {
            _panOffset = new Vector2(14f, 18f);
            _zoom = 0.88f;
            QueueRedraw();
        }

        public void UpdateGraph(CompatibilityGraph graph)
        {
            _graph = graph ?? throw new ArgumentNullException(nameof(graph));
            ComputeLayout();
            QueueRedraw();
        }

        public void UpdateState(
            ModularAnimation? sourceAnim,
            string? activeTargetGroupId,
            IReadOnlyList<string>? activeBridgeIntermediates,
            string? selectedFilterGroupId)
        {
            if (_groupPositions.Count != _graph.Groups.Count)
                ComputeLayout();

            _sourceAnim = sourceAnim;
            _activeTargetGroupId = activeTargetGroupId;
            _selectedFilterGroupId = selectedFilterGroupId;

            _bridgeGroupSet.Clear();
            _highlightedRouteEdges.Clear();

            if (sourceAnim is not null && activeTargetGroupId is not null)
            {
                var prevGroup = sourceAnim.GroupId;
                if (activeBridgeIntermediates is { Count: > 0 })
                {
                    foreach (var animId in activeBridgeIntermediates)
                    {
                        if (_library.TryGetAnimation(animId, out var bAnim) && bAnim is not null)
                        {
                            _bridgeGroupSet.Add(bAnim.GroupId);
                            _highlightedRouteEdges.Add((prevGroup, bAnim.GroupId));
                            prevGroup = bAnim.GroupId;
                        }
                    }
                }

                _highlightedRouteEdges.Add((prevGroup, activeTargetGroupId));
            }

            QueueRedraw();
        }

        private void ComputeLayout()
        {
            _groupPositions.Clear();
            _groupEdges = _graph.GetGroupEdges(includeIntraGroup: false);

            var groups = _graph.Groups.Keys.OrderBy(g => g, StringComparer.Ordinal).ToArray();
            var colLeft = new List<string>();
            var colMid = new List<string>();
            var colBridge = new List<string>();
            var colRight = new List<string>();

            foreach (var g in groups)
            {
                var anims = _graph.Groups[g];
                var isBridge = g.StartsWith("bridge", StringComparison.OrdinalIgnoreCase) ||
                               anims.All(CompatibilityGraph.IsBridgeAnimation);

                if (isBridge)
                {
                    colBridge.Add(g);
                }
                else if (g.Contains("idle", StringComparison.OrdinalIgnoreCase))
                {
                    colLeft.Add(g);
                }
                else if (anims.Any(a => !string.Equals(a.EntryStance, "standing", StringComparison.OrdinalIgnoreCase) &&
                                        !string.IsNullOrWhiteSpace(a.EntryStance)))
                {
                    colRight.Add(g);
                }
                else
                {
                    colMid.Add(g);
                }
            }

            PlaceColumn(colLeft, x: 10f, ySpacing: 64f);
            PlaceColumn(colMid, x: 142f, ySpacing: 68f);
            PlaceColumn(colBridge, x: 278f, ySpacing: 64f);
            PlaceColumn(colRight, x: 414f, ySpacing: 64f);
        }

        private void PlaceColumn(List<string> groupIds, float x, float ySpacing)
        {
            for (var i = 0; i < groupIds.Count; i++)
                _groupPositions[groupIds[i]] = new Vector2(x, 12f + (i * ySpacing));
        }

        public override void _GuiInput(InputEvent @event)
        {
            switch (@event)
            {
                case InputEventMouseButton mb:
                    if (mb.ButtonIndex is MouseButton.Right or MouseButton.Middle)
                    {
                        _panning = mb.Pressed;
                        AcceptEvent();
                    }
                    else if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelUp)
                    {
                        _zoom = Mathf.Clamp(_zoom * 1.1f, 0.45f, 1.8f);
                        QueueRedraw();
                        AcceptEvent();
                    }
                    else if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelDown)
                    {
                        _zoom = Mathf.Clamp(_zoom * 0.9f, 0.45f, 1.8f);
                        QueueRedraw();
                        AcceptEvent();
                    }
                    else if (mb.Pressed && mb.ButtonIndex == MouseButton.Left)
                    {
                        var hit = HitTestGroup(mb.Position);
                        if (hit is not null)
                        {
                            if (mb.DoubleClick)
                                GroupDoubleClicked?.Invoke(hit);
                            else
                                GroupClicked?.Invoke(hit);
                        }
                        else if (_selectedFilterGroupId is not null)
                        {
                            GroupClicked?.Invoke(_selectedFilterGroupId);
                        }

                        AcceptEvent();
                    }

                    break;

                case InputEventMouseMotion mm:
                    if (_panning)
                    {
                        _panOffset += mm.Relative;
                        QueueRedraw();
                        AcceptEvent();
                    }
                    else
                    {
                        var hovered = HitTestGroup(mm.Position);
                        if (!string.Equals(hovered, _hoveredGroupId, StringComparison.Ordinal))
                        {
                            _hoveredGroupId = hovered;
                            TooltipText = BuildHoverTooltip(hovered);
                            QueueRedraw();
                        }
                    }

                    break;
            }
        }

        private string? HitTestGroup(Vector2 screenPos)
        {
            var graphPos = (screenPos - _panOffset) / _zoom;
            foreach (var (groupId, topLeft) in _groupPositions)
            {
                var rect = new Rect2(topLeft, new Vector2(NodeWidth, NodeHeight));
                if (rect.HasPoint(graphPos))
                    return groupId;
            }

            return null;
        }

        private string BuildHoverTooltip(string? groupId)
        {
            if (groupId is null || !_graph.Groups.TryGetValue(groupId, out var anims))
                return "Right-drag to pan | Scroll to zoom | Click group to filter | Double-click to spawn";

            var names = string.Join(", ", anims.Select(a => a.EffectiveDisplayName));
            var stances = string.Join(
                ", ",
                anims.Select(a => $"{a.EntryStance ?? "any"}->{a.EffectiveExitStance ?? "any"}").Distinct());
            return $"Group [{groupId}]\nAnimations ({anims.Count}): {names}\nStances: {stances}";
        }

        public override void _Draw()
        {
            var size = Size;
            DrawRect(new Rect2(0, 0, size.X, size.Y), new Color(0.10f, 0.11f, 0.14f));

            // Subtle background grid
            var gridStep = 32f * _zoom;
            if (gridStep >= 14f)
            {
                var gridCol = new Color(0.15f, 0.17f, 0.21f);
                for (var x = ((_panOffset.X % gridStep) + gridStep) % gridStep; x < size.X; x += gridStep)
                    DrawLine(new Vector2(x, 0), new Vector2(x, size.Y), gridCol, 1f);
                for (var y = ((_panOffset.Y % gridStep) + gridStep) % gridStep; y < size.Y; y += gridStep)
                    DrawLine(new Vector2(0, y), new Vector2(size.X, y), gridCol, 1f);
            }

            var font = ThemeDB.FallbackFont;
            var sourceGroup = _sourceAnim?.GroupId;
            var directCompatibleGroups = new HashSet<string>(StringComparer.Ordinal);
            if (_sourceAnim is not null)
            {
                foreach (var outEdge in _graph.GetOutgoingEdges(_sourceAnim.Id))
                    directCompatibleGroups.Add(outEdge.TargetGroupId);
            }

            // 1. Draw Directed Group Edges
            foreach (var edge in _groupEdges)
            {
                if (!_groupPositions.TryGetValue(edge.SourceGroupId, out var srcPos) ||
                    !_groupPositions.TryGetValue(edge.TargetGroupId, out var dstPos))
                {
                    continue;
                }

                var isRouteEdge = _highlightedRouteEdges.Any(r =>
                    string.Equals(r.FromGroup, edge.SourceGroupId, StringComparison.Ordinal) &&
                    string.Equals(r.ToGroup, edge.TargetGroupId, StringComparison.Ordinal));

                var isDirectFromSelected = sourceGroup is not null &&
                                           string.Equals(edge.SourceGroupId, sourceGroup, StringComparison.Ordinal);

                var color = isRouteEdge
                    ? new Color(1.0f, 0.84f, 0.28f, 0.98f)
                    : edge.HasStanceMismatchWarning
                        ? new Color(0.95f, 0.65f, 0.25f, 0.78f)
                        : isDirectFromSelected
                            ? new Color(0.38f, 0.92f, 0.76f, 0.90f)
                            : edge.HasParentGroupRule
                                ? new Color(0.36f, 0.62f, 0.82f, 0.45f)
                                : new Color(0.45f, 0.52f, 0.62f, 0.35f);

                var thickness = isRouteEdge ? 2.6f : (isDirectFromSelected ? 1.9f : 1.2f);
                DrawDirectedGroupArrow(srcPos, dstPos, color, thickness);
            }

            // 2. Draw Group Nodes
            foreach (var (groupId, pos) in _groupPositions)
            {
                var screenRect = new Rect2(
                    _panOffset + (pos * _zoom),
                    new Vector2(NodeWidth * _zoom, NodeHeight * _zoom));

                var isSource = string.Equals(groupId, sourceGroup, StringComparison.Ordinal);
                var isBridgeHop = _bridgeGroupSet.Contains(groupId);
                var isActiveTarget = string.Equals(groupId, _activeTargetGroupId, StringComparison.Ordinal);
                var isDirectTarget = !isSource && directCompatibleGroups.Contains(groupId);
                var isFiltered = string.Equals(groupId, _selectedFilterGroupId, StringComparison.Ordinal);
                var isHovered = string.Equals(groupId, _hoveredGroupId, StringComparison.Ordinal);

                var isBridgeGroup = groupId.StartsWith("bridge", StringComparison.OrdinalIgnoreCase);
                var fill = isBridgeGroup
                    ? new Color(0.28f, 0.20f, 0.40f, 0.95f)
                    : new Color(0.17f, 0.22f, 0.29f, 0.95f);

                if (isSource)
                    fill = new Color(0.18f, 0.38f, 0.52f, 0.98f);
                else if (isBridgeHop)
                    fill = new Color(0.50f, 0.38f, 0.14f, 0.96f);
                else if (isActiveTarget)
                    fill = new Color(0.18f, 0.44f, 0.34f, 0.96f);

                var border = isSource
                    ? new Color(0.45f, 0.90f, 1.0f)
                    : isBridgeHop
                        ? new Color(1.0f, 0.84f, 0.28f)
                        : isDirectTarget
                            ? new Color(0.40f, 0.94f, 0.68f)
                            : isFiltered || isHovered
                                ? new Color(0.92f, 0.95f, 1.0f)
                                : new Color(0.36f, 0.44f, 0.54f);

                DrawRect(screenRect, fill);
                DrawRect(screenRect, border, filled: false, width: (isSource || isBridgeHop || isFiltered) ? 2.2f : 1.2f);

                if (font is not null && _zoom >= 0.55f)
                {
                    var shortGroup = groupId.StartsWith("bridge.", StringComparison.OrdinalIgnoreCase)
                        ? groupId["bridge.".Length..]
                        : groupId;
                    var count = _graph.Groups[groupId].Count;
                    var fontSize = Math.Max(10, (int)MathF.Round(12f * _zoom));

                    DrawString(
                        font,
                        new Vector2(screenRect.Position.X + (5f * _zoom), screenRect.Position.Y + (22f * _zoom)),
                        $"{shortGroup} ({count})",
                        HorizontalAlignment.Left,
                        screenRect.Size.X - (8f * _zoom),
                        fontSize,
                        new Color(0.95f, 0.97f, 1.0f));
                }
            }
        }

        private void DrawDirectedGroupArrow(Vector2 srcNodeTopLeft, Vector2 dstNodeTopLeft, Color color, float width)
        {
            var nodeSize = new Vector2(NodeWidth, NodeHeight);
            var srcCenter = srcNodeTopLeft + (nodeSize * 0.5f);
            var dstCenter = dstNodeTopLeft + (nodeSize * 0.5f);

            // Offset bidirectional edges slightly perpendicular to their direction so both arrows stay legible!
            var dir = (dstCenter - srcCenter).Normalized();
            var perp = new Vector2(-dir.Y, dir.X) * 5.0f;

            var pStart = _panOffset + ((ClipToRectBorder(srcCenter + perp, srcNodeTopLeft, nodeSize, dir)) * _zoom);
            var pEnd = _panOffset + ((ClipToRectBorder(dstCenter + perp, dstNodeTopLeft, nodeSize, -dir)) * _zoom);

            DrawLine(pStart, pEnd, color, width);

            var screenDir = (pEnd - pStart).Normalized();
            if (screenDir.LengthSquared() > 0.1f)
            {
                var arrowLen = 7.5f * Mathf.Clamp(_zoom, 0.7f, 1.3f);
                var arrowWing = new Vector2(-screenDir.Y, screenDir.X) * (arrowLen * 0.52f);
                var basePt = pEnd - (screenDir * arrowLen);
                DrawColoredPolygon([pEnd, basePt + arrowWing, basePt - arrowWing], color);
            }
        }

        private static Vector2 ClipToRectBorder(Vector2 origin, Vector2 rectPos, Vector2 rectSize, Vector2 rayDir)
        {
            var half = rectSize * 0.5f;
            var center = rectPos + half;
            var tx = MathF.Abs(rayDir.X) > 1e-4f ? half.X / MathF.Abs(rayDir.X) : float.MaxValue;
            var ty = MathF.Abs(rayDir.Y) > 1e-4f ? half.Y / MathF.Abs(rayDir.Y) : float.MaxValue;
            var t = MathF.Min(tx, ty);
            return center + (rayDir * t) + (origin - center) * 0.35f;
        }
    }
}
