using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;
using ModularRender.Core.Commands;
using ModularRender.Core.Compiler;
using ModularRender.Core.Graph;
using ModularRender.Core.SceneGraph;
using CoreAnimationLibrary = ModularRender.Core.Packs.AnimationLibrary;

namespace ModularRender.App.UI;

/// <summary>
/// Synchronizes a <see cref="SceneFlowGraph"/> and <see cref="CommandHistory"/> with Godot's
/// <see cref="GraphEdit"/> control, handling visual node rendering, connections, moves, deletions,
/// auto-bridge inspection, and live track recompilation.
/// </summary>
public sealed class AnimationGraphController
{
    public const string AnimationDragPayloadPrefix = "mr_anim_id:";

    public static string CreateAnimationDragPayload(string animationId) =>
        AnimationDragPayloadPrefix + animationId;

    public static string? TryParseAnimationDragPayload(Variant data)
    {
        if (data.VariantType != Variant.Type.String)
            return null;

        var raw = data.AsString();
        return raw.StartsWith(AnimationDragPayloadPrefix, StringComparison.Ordinal)
            ? raw[AnimationDragPayloadPrefix.Length..]
            : null;
    }

    private readonly GraphEdit _graphEdit;
    private readonly CoreAnimationLibrary _library;
    private CompatibilityGraph _compatibilityGraph;
    private readonly IClipMetadataProvider? _clipMetadataProvider;
    private readonly Dictionary<string, NodeVisual> _nodeVisuals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GraphPosition> _dragStartPositions = new(StringComparer.Ordinal);
    private readonly HashSet<(string FromId, string ToId)> _activeConnections = [];
    private readonly PopupMenu _contextMenu;
    private readonly PopupMenu _addAnimSubmenu;
    private readonly List<string> _addAnimMenuIds = [];

    private List<SceneFlowNode> _clipboardNodes = [];
    private List<SceneFlowLink> _clipboardLinks = [];
    private GraphPosition _lastContextGraphPos;
    private string? _contextTargetNodeId;

    private int _nextNodeCounter = 1;
    private int _nextLinkCounter = 1;
    private bool _isSyncing;

    public const float DefaultOriginX = 40f;
    public const float DefaultOriginY = 36f;
    public const float VerticalNodeStepY = 156f;
    public const float SideBranchStepX = 270f;

    private const int MenuCut = 1;
    private const int MenuCopy = 2;
    private const int MenuPaste = 3;
    private const int MenuDuplicate = 4;
    private const int MenuSetEntry = 5;
    private const int MenuDisconnect = 6;
    private const int MenuExpandBridge = 7;
    private const int MenuDelete = 8;
    private const int MenuSelectAll = 9;
    private const int MenuUndo = 10;
    private const int MenuRedo = 11;
    private const int MenuArrangeVertical = 12;

    public AnimationGraphController(
        GraphEdit graphEdit,
        CoreAnimationLibrary library,
        CompatibilityGraph compatibilityGraph,
        IClipMetadataProvider? clipMetadataProvider = null,
        CommandHistory? sharedHistory = null)
    {
        _graphEdit = graphEdit ?? throw new ArgumentNullException(nameof(graphEdit));
        _library = library ?? throw new ArgumentNullException(nameof(library));
        _compatibilityGraph = compatibilityGraph ?? throw new ArgumentNullException(nameof(compatibilityGraph));
        _clipMetadataProvider = clipMetadataProvider;

        Graph = new SceneFlowGraph("character_main");
        History = sharedHistory ?? new CommandHistory();

        _contextMenu = new PopupMenu { Name = "SceneFlowContextMenu" };
        _contextMenu.IdPressed += OnContextMenuIdPressed;

        _addAnimSubmenu = new PopupMenu { Name = "AddAnimationSubmenu" };
        _addAnimSubmenu.IdPressed += OnAddAnimationSubmenuPressed;
        _contextMenu.AddChild(_addAnimSubmenu);
        _graphEdit.AddChild(_contextMenu);

        // Replace Godot's horizontal-only arrange button with our vertical top-to-bottom auto-arrange button.
        _graphEdit.ShowArrangeButton = false;
        var menuHBox = _graphEdit.GetMenuHBox();
        if (menuHBox is not null)
        {
            var arrangeBtn = new Button
            {
                Text = Loc.T("graph.arrange_vertical"),
                TooltipText = Loc.T("graph.arrange_vertical_tooltip")
            };
            arrangeBtn.Pressed += ArrangeNodesVertically;
            menuHBox.AddChild(arrangeBtn);
        }

        WireGraphEditSignals();
        History.HistoryChanged += (_, _) => OnModelChanged();
    }

    public SceneFlowGraph Graph { get; private set; }
    public CommandHistory History { get; }
    public CompiledTrack? LastCompiledTrack { get; private set; }
    public string? SelectedNodeId { get; private set; }
    public bool IsPlaybackLocked { get; private set; }

    public event Action<CompiledTrack>? TrackCompiled;
    public event Action<string?>? SelectionChanged;
    public event Action<string>? EditBlockedDuringPlayback;

    public void SetPlaybackEditLocked(bool locked)
    {
        IsPlaybackLocked = locked;
    }

    private bool CheckBlockedDuringPlayback()
    {
        if (!IsPlaybackLocked)
            return false;

        EditBlockedDuringPlayback?.Invoke("Pause playback before editing the Scene Flow Graph.");
        return true;
    }

    public void LoadGraph(SceneFlowGraph newGraph)
    {
        BindGraph(newGraph, clearHistory: true);
    }

    public void UpdateCompatibilityGraph(CompatibilityGraph compatibilityGraph)
    {
        _compatibilityGraph = compatibilityGraph ?? throw new ArgumentNullException(nameof(compatibilityGraph));
        OnModelChanged();
    }

    /// <summary>
    /// Binds a character's <see cref="SceneFlowGraph"/> into the <see cref="GraphEdit"/> editor.
    /// When <paramref name="clearHistory"/> is <c>false</c>, preserves the shared project <see cref="CommandHistory"/>.
    /// </summary>
    public void BindGraph(SceneFlowGraph newGraph, bool clearHistory = false)
    {
        ArgumentNullException.ThrowIfNull(newGraph);

        var sameInstance = ReferenceEquals(Graph, newGraph);
        Graph = newGraph;

        if (clearHistory)
            History.Clear();

        if (!sameInstance || (SelectedNodeId is not null && !Graph.Nodes.ContainsKey(SelectedNodeId)))
            SelectedNodeId = Graph.EntryNodeId ?? Graph.Nodes.Keys.FirstOrDefault();

        SyncCountersFromGraph();
        OnModelChanged();
        SelectionChanged?.Invoke(SelectedNodeId);
    }

    public string AddAnimationNode(string animationId, bool connectFromSelected = false, GraphPosition? explicitPosition = null)
    {
        if (CheckBlockedDuringPlayback())
            return SelectedNodeId ?? string.Empty;

        if (!_library.TryGetAnimation(animationId, out var anim) || anim is null)
            throw new KeyNotFoundException($"Animation '{animationId}' was not found in the library.");

        var nodeId = AllocateNodeId(anim.AnimationId);
        var spawnPos = explicitPosition ?? ComputeNextSpawnPosition(connectFromSelected ? SelectedNodeId : null);

        var newNode = new SceneFlowNode
        {
            NodeId = nodeId,
            AnimationId = anim.Id,
            Label = anim.EffectiveDisplayName,
            Position = spawnPos
        };

        if (connectFromSelected && SelectedNodeId is not null && Graph.Nodes.ContainsKey(SelectedNodeId))
        {
            var commands = new List<IEditCommand>
            {
                new AddNodeCommand(Graph, newNode, setAsEntryIfEmpty: true)
            };

            foreach (var existingOut in Graph.GetOutgoingLinks(SelectedNodeId))
                commands.Add(new RemoveLinkCommand(Graph, existingOut.LinkId));

            var link = new SceneFlowLink
            {
                LinkId = AllocateLinkId(),
                FromNodeId = SelectedNodeId,
                ToNodeId = nodeId
            };
            commands.Add(new AddLinkCommand(Graph, link));

            History.Execute(new CompositeCommand($"Chain '{anim.EffectiveDisplayName}'", commands));
        }
        else
        {
            History.Execute(new AddNodeCommand(Graph, newNode, setAsEntryIfEmpty: true));
        }

        SelectNode(nodeId);
        return nodeId;
    }

    public void UpdateNodeParameters(string nodeId, NodeParameters newParameters)
    {
        if (CheckBlockedDuringPlayback())
            return;

        if (!Graph.Nodes.ContainsKey(nodeId))
            return;

        if (Graph.Nodes[nodeId].Parameters == newParameters)
            return;

        History.Execute(new UpdateNodeParametersCommand(Graph, nodeId, newParameters));
    }

    public void SetEntryNode(string nodeId)
    {
        if (CheckBlockedDuringPlayback())
            return;

        if (!Graph.Nodes.ContainsKey(nodeId) || string.Equals(Graph.EntryNodeId, nodeId, StringComparison.Ordinal))
            return;

        History.Execute(new SetEntryNodeCommand(Graph, nodeId));
    }

    public void RemoveNode(string nodeId)
    {
        if (CheckBlockedDuringPlayback())
            return;

        if (!Graph.Nodes.ContainsKey(nodeId))
            return;

        History.Execute(new RemoveNodeCommand(Graph, nodeId));
        if (string.Equals(SelectedNodeId, nodeId, StringComparison.Ordinal))
        {
            SelectedNodeId = Graph.EntryNodeId ?? Graph.Nodes.Keys.FirstOrDefault();
            SelectionChanged?.Invoke(SelectedNodeId);
        }
    }

    public void UpdateLink(SceneFlowLink updatedLink)
    {
        if (CheckBlockedDuringPlayback())
            return;

        if (!Graph.Links.ContainsKey(updatedLink.LinkId))
            return;

        if (Graph.Links[updatedLink.LinkId] == updatedLink)
            return;

        History.Execute(new UpdateLinkCommand(Graph, updatedLink));
    }

    public bool ExpandResolvedBridge(string linkId)
    {
        if (CheckBlockedDuringPlayback())
            return false;

        if (LastCompiledTrack is null)
            return false;

        var bridge = LastCompiledTrack.ResolvedBridges
            .FirstOrDefault(b => string.Equals(b.LinkId, linkId, StringComparison.Ordinal));
        if (bridge is null || bridge.IntermediateAnimationIds.Count == 0)
            return false;

        var startNodeIdx = _nextNodeCounter;
        var startLinkIdx = _nextLinkCounter;
        _nextNodeCounter += bridge.IntermediateAnimationIds.Count;
        _nextLinkCounter += bridge.IntermediateAnimationIds.Count + 1;

        var expandCmd = new ExpandBridgeCommand(
            Graph,
            linkId,
            bridge.IntermediateAnimationIds,
            nodeIdFactory: i => $"bridge_n{startNodeIdx + i}",
            linkIdFactory: i => $"bridge_l{startLinkIdx + i}");

        // If expanding inside a vertical chain where the gap is tighter than the inserted nodes need,
        // shift the target node and its downstream chain downward cleanly in the same atomic Undo step.
        if (Graph.Links.TryGetValue(linkId, out var existingLink) &&
            Graph.Nodes.TryGetValue(existingLink.FromNodeId, out var fromNode) &&
            Graph.Nodes.TryGetValue(existingLink.ToNodeId, out var toNode) &&
            MathF.Abs(toNode.Position.X - fromNode.Position.X) <= 120f &&
            toNode.Position.Y >= fromNode.Position.Y)
        {
            var requiredGap = (bridge.IntermediateAnimationIds.Count + 1) * VerticalNodeStepY;
            var currentGap = toNode.Position.Y - fromNode.Position.Y;
            if (currentGap < requiredGap - 8f)
            {
                var shiftY = requiredGap - currentGap;
                var commands = new List<IEditCommand>();
                var visited = new HashSet<string>(StringComparer.Ordinal);
                string? cursor = existingLink.ToNodeId;
                while (cursor is not null && visited.Add(cursor) && Graph.Nodes.TryGetValue(cursor, out var curNode))
                {
                    commands.Add(new MoveNodeCommand(
                        Graph,
                        cursor,
                        new GraphPosition(curNode.Position.X, curNode.Position.Y + shiftY)));
                    var outgoing = Graph.GetOutgoingLinks(cursor);
                    cursor = outgoing.Count > 0 ? outgoing[0].ToNodeId : null;
                }

                commands.Add(expandCmd);
                History.Execute(new CompositeCommand(expandCmd.Description, commands));
                return true;
            }
        }

        History.Execute(expandCmd);
        return true;
    }

    /// <summary>
    /// Arranges all nodes in the active <see cref="SceneFlowGraph"/> into a clean top-to-bottom vertical flow
    /// (main chain starting from Entry on the left column, disconnected chains/nodes in parallel vertical columns)
    /// as a single undoable command.
    /// </summary>
    public void ArrangeNodesVertically()
    {
        if (CheckBlockedDuringPlayback() || Graph.Nodes.Count == 0)
            return;

        var targetPositions = new Dictionary<string, GraphPosition>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);

        void PlaceChain(string startId, int columnIndex)
        {
            var x = DefaultOriginX + (columnIndex * SideBranchStepX);
            var row = 0;
            string? current = startId;
            while (current is not null && visited.Add(current) && Graph.Nodes.ContainsKey(current))
            {
                targetPositions[current] = new GraphPosition(x, DefaultOriginY + (row * VerticalNodeStepY));
                row++;
                var outgoing = Graph.GetOutgoingLinks(current);
                current = outgoing.Count > 0 ? outgoing[0].ToNodeId : null;
            }
        }

        var col = 0;
        if (!string.IsNullOrWhiteSpace(Graph.EntryNodeId) && Graph.Nodes.ContainsKey(Graph.EntryNodeId))
            PlaceChain(Graph.EntryNodeId, col++);

        var roots = Graph.Nodes.Values
            .Where(n => !visited.Contains(n.NodeId) && Graph.GetIncomingLinks(n.NodeId).Count == 0)
            .OrderBy(n => n.Position.Y)
            .ThenBy(n => n.Position.X)
            .ThenBy(n => n.NodeId, StringComparer.Ordinal)
            .ToArray();

        foreach (var root in roots)
        {
            if (!visited.Contains(root.NodeId))
                PlaceChain(root.NodeId, col++);
        }

        var remaining = Graph.Nodes.Values
            .Where(n => !visited.Contains(n.NodeId))
            .OrderBy(n => n.Position.Y)
            .ThenBy(n => n.Position.X)
            .ThenBy(n => n.NodeId, StringComparer.Ordinal)
            .ToArray();

        foreach (var node in remaining)
        {
            if (!visited.Contains(node.NodeId))
                PlaceChain(node.NodeId, col++);
        }

        var moveCommands = new List<IEditCommand>();
        foreach (var (nodeId, desiredPos) in targetPositions)
        {
            var cur = Graph.Nodes[nodeId].Position;
            if (MathF.Abs(cur.X - desiredPos.X) > 0.5f || MathF.Abs(cur.Y - desiredPos.Y) > 0.5f)
                moveCommands.Add(new MoveNodeCommand(Graph, nodeId, desiredPos));
        }

        if (moveCommands.Count == 1)
            History.Execute(moveCommands[0]);
        else if (moveCommands.Count > 1)
            History.Execute(new CompositeCommand("Arrange graph vertically", moveCommands));

        _graphEdit.ScrollOffset = Vector2.Zero;
    }

    public void SelectNode(string? nodeId)
    {
        if (nodeId is not null && !Graph.Nodes.ContainsKey(nodeId))
            nodeId = null;

        SelectedNodeId = nodeId;
        foreach (var (id, visual) in _nodeVisuals)
        {
            visual.Control.Selected = string.Equals(id, SelectedNodeId, StringComparison.Ordinal);
            visual.Control.QueueRedraw();
        }

        SelectionChanged?.Invoke(SelectedNodeId);
    }

    public bool HasClipboardNodes => _clipboardNodes.Count > 0;

    public IReadOnlyList<string> GetSelectedNodeIds()
    {
        var selected = _nodeVisuals
            .Where(kvp => kvp.Value.Control.Selected && Graph.Nodes.ContainsKey(kvp.Key))
            .Select(kvp => kvp.Key)
            .ToList();

        if (selected.Count == 0 && SelectedNodeId is not null && Graph.Nodes.ContainsKey(SelectedNodeId))
            selected.Add(SelectedNodeId);

        return selected;
    }

    public bool CopySelectedNodes()
    {
        var ids = GetSelectedNodeIds();
        if (ids.Count == 0)
            return false;

        var idSet = new HashSet<string>(ids, StringComparer.Ordinal);
        _clipboardNodes = ids.Select(id => Graph.Nodes[id]).ToList();
        _clipboardLinks = Graph.Links.Values
            .Where(l => idSet.Contains(l.FromNodeId) && idSet.Contains(l.ToNodeId))
            .ToList();
        return true;
    }

    public bool CutSelectedNodes()
    {
        if (CheckBlockedDuringPlayback())
            return false;

        if (!CopySelectedNodes())
            return false;

        DeleteSelectedNodes();
        return true;
    }

    public bool PasteNodes(GraphPosition? targetPosition = null)
    {
        if (CheckBlockedDuringPlayback())
            return false;

        if (_clipboardNodes.Count == 0)
            return false;

        var minX = _clipboardNodes.Min(n => n.Position.X);
        var minY = _clipboardNodes.Min(n => n.Position.Y);
        var originX = targetPosition?.X ?? (minX + 28f);
        var originY = targetPosition?.Y ?? (minY + 48f);

        var commands = new List<IEditCommand>(_clipboardNodes.Count + _clipboardLinks.Count);
        var idRemap = new Dictionary<string, string>(StringComparer.Ordinal);
        var pastedIds = new List<string>(_clipboardNodes.Count);

        foreach (var src in _clipboardNodes)
        {
            var animLeaf = src.AnimationId.Contains(':')
                ? src.AnimationId[(src.AnimationId.LastIndexOf(':') + 1)..]
                : src.AnimationId;
            var newId = AllocateNodeId(animLeaf);
            idRemap[src.NodeId] = newId;
            pastedIds.Add(newId);

            var newPos = new GraphPosition(
                originX + (src.Position.X - minX),
                originY + (src.Position.Y - minY));

            var copy = src with
            {
                NodeId = newId,
                Position = newPos
            };
            commands.Add(new AddNodeCommand(Graph, copy, setAsEntryIfEmpty: true));
        }

        foreach (var srcLink in _clipboardLinks)
        {
            if (idRemap.TryGetValue(srcLink.FromNodeId, out var newFrom) &&
                idRemap.TryGetValue(srcLink.ToNodeId, out var newTo))
            {
                var newLink = srcLink with
                {
                    LinkId = AllocateLinkId(),
                    FromNodeId = newFrom,
                    ToNodeId = newTo
                };
                commands.Add(new AddLinkCommand(Graph, newLink));
            }
        }

        var label = pastedIds.Count == 1 ? "Paste node" : $"Paste {pastedIds.Count} nodes";
        History.Execute(new CompositeCommand(label, commands));

        if (pastedIds.Count > 0)
        {
            SelectedNodeId = pastedIds[0];
            var pastedSet = new HashSet<string>(pastedIds, StringComparer.Ordinal);
            foreach (var (id, visual) in _nodeVisuals)
                visual.Control.Selected = pastedSet.Contains(id);
            SelectionChanged?.Invoke(SelectedNodeId);
        }

        return true;
    }

    public bool DuplicateSelectedNodes()
    {
        if (CheckBlockedDuringPlayback())
            return false;

        if (!CopySelectedNodes())
            return false;

        return PasteNodes(targetPosition: null);
    }

    public void DeleteSelectedNodes()
    {
        if (CheckBlockedDuringPlayback())
            return;

        var ids = GetSelectedNodeIds();
        if (ids.Count == 0)
            return;

        if (ids.Count == 1)
        {
            RemoveNode(ids[0]);
            return;
        }

        var commands = ids.Select(id => (IEditCommand)new RemoveNodeCommand(Graph, id)).ToArray();
        History.Execute(new CompositeCommand($"Delete {ids.Count} nodes", commands));

        if (SelectedNodeId is not null && !Graph.Nodes.ContainsKey(SelectedNodeId))
        {
            SelectedNodeId = Graph.EntryNodeId ?? Graph.Nodes.Keys.FirstOrDefault();
            SelectionChanged?.Invoke(SelectedNodeId);
        }
    }

    public void DisconnectSelectedNodes()
    {
        if (CheckBlockedDuringPlayback())
            return;

        var ids = GetSelectedNodeIds();
        if (ids.Count == 0)
            return;

        var idSet = new HashSet<string>(ids, StringComparer.Ordinal);
        var linksToRemove = Graph.Links.Values
            .Where(l => idSet.Contains(l.FromNodeId) || idSet.Contains(l.ToNodeId))
            .Select(l => (IEditCommand)new RemoveLinkCommand(Graph, l.LinkId))
            .ToArray();

        if (linksToRemove.Length == 0)
            return;

        History.Execute(linksToRemove.Length == 1
            ? linksToRemove[0]
            : new CompositeCommand($"Disconnect {linksToRemove.Length} links", linksToRemove));
    }

    public void SelectAllNodes()
    {
        foreach (var (_, visual) in _nodeVisuals)
            visual.Control.Selected = true;

        if (SelectedNodeId is null)
        {
            SelectedNodeId = Graph.EntryNodeId ?? Graph.Nodes.Keys.FirstOrDefault();
            SelectionChanged?.Invoke(SelectedNodeId);
        }
    }

    public void Undo()
    {
        if (CheckBlockedDuringPlayback())
            return;

        if (!History.Undo())
            return;

        if (SelectedNodeId is not null && !Graph.Nodes.ContainsKey(SelectedNodeId))
        {
            SelectedNodeId = Graph.EntryNodeId ?? Graph.Nodes.Keys.FirstOrDefault();
            SelectionChanged?.Invoke(SelectedNodeId);
        }
    }

    public void Redo()
    {
        if (CheckBlockedDuringPlayback())
            return;

        if (!History.Redo())
            return;

        if (SelectedNodeId is not null && !Graph.Nodes.ContainsKey(SelectedNodeId))
        {
            SelectedNodeId = Graph.EntryNodeId ?? Graph.Nodes.Keys.FirstOrDefault();
            SelectionChanged?.Invoke(SelectedNodeId);
        }
    }

    private void WireGraphEditSignals()
    {
        _graphEdit.ConnectionRequest += OnConnectionRequest;
        _graphEdit.DisconnectionRequest += OnDisconnectionRequest;
        _graphEdit.DeleteNodesRequest += OnDeleteNodesRequest;
        _graphEdit.CopyNodesRequest += () => CopySelectedNodes();
        _graphEdit.PasteNodesRequest += () => PasteNodes();
        _graphEdit.CutNodesRequest += () => CutSelectedNodes();
        _graphEdit.DuplicateNodesRequest += () => DuplicateSelectedNodes();
        _graphEdit.BeginNodeMove += OnBeginNodeMove;
        _graphEdit.EndNodeMove += OnEndNodeMove;
        _graphEdit.NodeSelected += OnGraphNodeSelected;
        _graphEdit.NodeDeselected += OnGraphNodeDeselected;
        _graphEdit.PopupRequest += OnGraphPopupRequest;
        _graphEdit.SetDragForwarding(
            Callable.From<Vector2, Variant>(_ => default),
            Callable.From<Vector2, Variant, bool>(CanDropAnimationData),
            Callable.From<Vector2, Variant>(DropAnimationData));
    }

    private bool CanDropAnimationData(Vector2 atPosition, Variant data)
    {
        var animId = TryParseAnimationDragPayload(data);
        return animId is not null && _library.TryGetAnimation(animId, out _);
    }

    private void DropAnimationData(Vector2 atPosition, Variant data)
    {
        var animId = TryParseAnimationDragPayload(data);
        if (animId is null || !_library.TryGetAnimation(animId, out _))
            return;

        var graphPos = (atPosition + _graphEdit.ScrollOffset) / MathF.Max(0.1f, _graphEdit.Zoom);
        var centered = new GraphPosition(graphPos.X - 105f, graphPos.Y - 24f);
        AddAnimationNode(animId, connectFromSelected: false, explicitPosition: centered);
    }

    private void OnGraphPopupRequest(Vector2 atPosition)
    {
        var graphPos = (atPosition + _graphEdit.ScrollOffset) / MathF.Max(0.1f, _graphEdit.Zoom);
        _lastContextGraphPos = new GraphPosition(graphPos.X, graphPos.Y);
        OpenContextMenu(targetNodeId: null);
    }

    private void OpenContextMenu(string? targetNodeId)
    {
        _contextTargetNodeId = targetNodeId;
        _contextMenu.Clear();
        _addAnimSubmenu.Clear();
        _addAnimMenuIds.Clear();

        if (targetNodeId is not null && Graph.Nodes.ContainsKey(targetNodeId))
        {
            // Ensure right-clicked node is selected (preserving multi-selection if already part of it).
            if (_nodeVisuals.TryGetValue(targetNodeId, out var vis) && !vis.Control.Selected)
                SelectNode(targetNodeId);

            var selectedIds = GetSelectedNodeIds();
            var idSet = new HashSet<string>(selectedIds, StringComparer.Ordinal);
            var hasAnyLinks = Graph.Links.Values.Any(l => idSet.Contains(l.FromNodeId) || idSet.Contains(l.ToNodeId));
            var isEntry = string.Equals(Graph.EntryNodeId, targetNodeId, StringComparison.Ordinal);
            var outgoingBridge = LastCompiledTrack?.ResolvedBridges
                .FirstOrDefault(b => string.Equals(b.FromNodeId, targetNodeId, StringComparison.Ordinal));

            _contextMenu.AddItem(Loc.T("context_menu.cut"), MenuCut);
            _contextMenu.AddItem(Loc.T("context_menu.copy"), MenuCopy);
            _contextMenu.AddItem(Loc.T("context_menu.paste"), MenuPaste);
            _contextMenu.SetItemDisabled(_contextMenu.GetItemIndex(MenuPaste), !HasClipboardNodes);
            _contextMenu.AddItem(Loc.T("context_menu.duplicate"), MenuDuplicate);

            _contextMenu.AddSeparator();
            _contextMenu.AddItem(Loc.T("context_menu.set_entry"), MenuSetEntry);
            _contextMenu.SetItemDisabled(_contextMenu.GetItemIndex(MenuSetEntry), isEntry);

            _contextMenu.AddItem(Loc.T("context_menu.disconnect_links"), MenuDisconnect);
            _contextMenu.SetItemDisabled(_contextMenu.GetItemIndex(MenuDisconnect), !hasAnyLinks);

            if (outgoingBridge is not null)
                _contextMenu.AddItem(Loc.T("context_menu.expand_bridge"), MenuExpandBridge);

            _contextMenu.AddSeparator();
            _contextMenu.AddItem(Loc.T("context_menu.delete"), MenuDelete);
        }
        else
        {
            _contextMenu.AddItem(Loc.T("context_menu.paste_here"), MenuPaste);
            _contextMenu.SetItemDisabled(_contextMenu.GetItemIndex(MenuPaste), !HasClipboardNodes);

            var grouped = _library.GetAllGroups()
                .SelectMany(g => _library.GetByGroup(g))
                .OrderBy(a => a.GroupId, StringComparer.OrdinalIgnoreCase)
                .ThenBy(a => a.EffectiveDisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (grouped.Count > 0)
            {
                string? lastGroup = null;
                foreach (var anim in grouped)
                {
                    if (lastGroup is not null && !string.Equals(lastGroup, anim.GroupId, StringComparison.OrdinalIgnoreCase))
                        _addAnimSubmenu.AddSeparator();
                    lastGroup = anim.GroupId;

                    var idx = _addAnimMenuIds.Count;
                    _addAnimMenuIds.Add(anim.Id);
                    _addAnimSubmenu.AddItem($"[{anim.GroupId}] {anim.EffectiveDisplayName}", idx);
                }

                _contextMenu.AddSubmenuNodeItem(Loc.T("context_menu.add_animation"), _addAnimSubmenu);
            }

            _contextMenu.AddSeparator();
            _contextMenu.AddItem(Loc.T("context_menu.arrange_vertical"), MenuArrangeVertical);
            _contextMenu.SetItemDisabled(_contextMenu.GetItemIndex(MenuArrangeVertical), Graph.Nodes.Count == 0);
            _contextMenu.AddItem(Loc.T("context_menu.select_all"), MenuSelectAll);
            _contextMenu.SetItemDisabled(_contextMenu.GetItemIndex(MenuSelectAll), Graph.Nodes.Count == 0);

            _contextMenu.AddSeparator();
            var undoLabel = History.CanUndo
                ? $"{Loc.T("menu.edit.undo")}: {History.UndoDescription}"
                : Loc.T("menu.edit.undo");
            var redoLabel = History.CanRedo
                ? $"{Loc.T("menu.edit.redo")}: {History.RedoDescription}"
                : Loc.T("menu.edit.redo");
            _contextMenu.AddItem(undoLabel, MenuUndo);
            _contextMenu.SetItemDisabled(_contextMenu.GetItemIndex(MenuUndo), !History.CanUndo);
            _contextMenu.AddItem(redoLabel, MenuRedo);
            _contextMenu.SetItemDisabled(_contextMenu.GetItemIndex(MenuRedo), !History.CanRedo);
        }

        WorkspaceContextMenuHelper.ShowAtCursor(_contextMenu, _graphEdit);
    }

    private void OnContextMenuIdPressed(long id)
    {
        switch ((int)id)
        {
            case MenuCut:
                CutSelectedNodes();
                break;
            case MenuCopy:
                CopySelectedNodes();
                break;
            case MenuPaste:
                PasteNodes(_contextTargetNodeId is null ? _lastContextGraphPos : null);
                break;
            case MenuDuplicate:
                DuplicateSelectedNodes();
                break;
            case MenuSetEntry:
                if (_contextTargetNodeId is not null)
                    SetEntryNode(_contextTargetNodeId);
                break;
            case MenuDisconnect:
                DisconnectSelectedNodes();
                break;
            case MenuExpandBridge:
                if (_contextTargetNodeId is not null &&
                    LastCompiledTrack?.ResolvedBridges.FirstOrDefault(
                        b => string.Equals(b.FromNodeId, _contextTargetNodeId, StringComparison.Ordinal)) is ResolvedBridgeInfo bridge)
                {
                    ExpandResolvedBridge(bridge.LinkId);
                }
                break;
            case MenuDelete:
                DeleteSelectedNodes();
                break;
            case MenuArrangeVertical:
                ArrangeNodesVertically();
                break;
            case MenuSelectAll:
                SelectAllNodes();
                break;
            case MenuUndo:
                Undo();
                break;
            case MenuRedo:
                Redo();
                break;
        }
    }

    private void OnAddAnimationSubmenuPressed(long id)
    {
        var idx = (int)id;
        if (idx < 0 || idx >= _addAnimMenuIds.Count)
            return;

        AddAnimationNode(_addAnimMenuIds[idx], connectFromSelected: false, explicitPosition: _lastContextGraphPos);
    }

    private void OnConnectionRequest(StringName fromNodeName, long fromPort, StringName toNodeName, long toPort)
    {
        if (CheckBlockedDuringPlayback())
            return;

        var fromId = fromNodeName.ToString();
        var toId = toNodeName.ToString();

        if (string.Equals(fromId, toId, StringComparison.Ordinal))
            return;

        if (!Graph.Nodes.ContainsKey(fromId) || !Graph.Nodes.ContainsKey(toId))
            return;

        // Avoid duplicate wire.
        if (Graph.Links.Values.Any(l =>
                string.Equals(l.FromNodeId, fromId, StringComparison.Ordinal) &&
                string.Equals(l.ToNodeId, toId, StringComparison.Ordinal)))
        {
            return;
        }

        // Phase 1 linear chain ergonomics: replacing any prior outgoing wire on fromId in one Undo step.
        var existingOutgoing = Graph.GetOutgoingLinks(fromId);
        var newLink = new SceneFlowLink
        {
            LinkId = AllocateLinkId(),
            FromNodeId = fromId,
            ToNodeId = toId
        };

        if (existingOutgoing.Count == 0)
        {
            History.Execute(new AddLinkCommand(Graph, newLink));
        }
        else
        {
            var commands = new List<IEditCommand>(existingOutgoing.Count + 1);
            foreach (var oldLink in existingOutgoing)
                commands.Add(new RemoveLinkCommand(Graph, oldLink.LinkId));
            commands.Add(new AddLinkCommand(Graph, newLink));
            History.Execute(new CompositeCommand($"Reconnect '{fromId}' -> '{toId}'", commands));
        }
    }

    private void OnDisconnectionRequest(StringName fromNodeName, long fromPort, StringName toNodeName, long toPort)
    {
        if (CheckBlockedDuringPlayback())
            return;

        var fromId = fromNodeName.ToString();
        var toId = toNodeName.ToString();

        var existing = Graph.Links.Values.FirstOrDefault(l =>
            string.Equals(l.FromNodeId, fromId, StringComparison.Ordinal) &&
            string.Equals(l.ToNodeId, toId, StringComparison.Ordinal));

        if (existing is not null)
            History.Execute(new RemoveLinkCommand(Graph, existing.LinkId));
    }

    private void OnDeleteNodesRequest(Godot.Collections.Array<StringName> nodesToDelete)
    {
        if (CheckBlockedDuringPlayback())
            return;

        var validIds = nodesToDelete
            .Select(n => n.ToString())
            .Where(id => Graph.Nodes.ContainsKey(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (validIds.Length == 0)
            return;

        if (validIds.Length == 1)
        {
            RemoveNode(validIds[0]);
            return;
        }

        var commands = validIds.Select(id => (IEditCommand)new RemoveNodeCommand(Graph, id)).ToArray();
        History.Execute(new CompositeCommand($"Delete {validIds.Length} nodes", commands));

        if (SelectedNodeId is not null && !Graph.Nodes.ContainsKey(SelectedNodeId))
        {
            SelectedNodeId = Graph.EntryNodeId ?? Graph.Nodes.Keys.FirstOrDefault();
            SelectionChanged?.Invoke(SelectedNodeId);
        }
    }

    private void OnBeginNodeMove()
    {
        _dragStartPositions.Clear();
        foreach (var (nodeId, node) in Graph.Nodes)
            _dragStartPositions[nodeId] = node.Position;
    }

    private void OnEndNodeMove()
    {
        if (_isSyncing)
            return;

        if (CheckBlockedDuringPlayback())
        {
            foreach (var (nodeId, visual) in _nodeVisuals)
            {
                if (_dragStartPositions.TryGetValue(nodeId, out var startPos))
                    visual.Control.PositionOffset = new Vector2(startPos.X, startPos.Y);
            }
            _dragStartPositions.Clear();
            return;
        }

        var moveCommands = new List<IEditCommand>();
        foreach (var (nodeId, visual) in _nodeVisuals)
        {
            if (!_dragStartPositions.TryGetValue(nodeId, out var startPos))
                continue;

            var endPos = new GraphPosition(visual.Control.PositionOffset.X, visual.Control.PositionOffset.Y);
            if (MathF.Abs(endPos.X - startPos.X) > 0.5f || MathF.Abs(endPos.Y - startPos.Y) > 0.5f)
                moveCommands.Add(new MoveNodeCommand(Graph, nodeId, endPos));
        }

        _dragStartPositions.Clear();

        if (moveCommands.Count == 1)
            History.Execute(moveCommands[0]);
        else if (moveCommands.Count > 1)
            History.Execute(new CompositeCommand($"Move {moveCommands.Count} nodes", moveCommands));
    }

    private void OnGraphNodeSelected(Node node)
    {
        if (_isSyncing)
            return;

        var id = node.Name.ToString();
        if (node is GraphElement el)
            el.QueueRedraw();
        if (Graph.Nodes.ContainsKey(id) && !string.Equals(SelectedNodeId, id, StringComparison.Ordinal))
        {
            SelectedNodeId = id;
            SelectionChanged?.Invoke(SelectedNodeId);
        }
    }

    private void OnGraphNodeDeselected(Node node)
    {
        if (_isSyncing)
            return;

        if (node is GraphElement el)
            el.QueueRedraw();
        var id = node.Name.ToString();
        if (string.Equals(SelectedNodeId, id, StringComparison.Ordinal))
        {
            var remaining = _nodeVisuals.FirstOrDefault(kvp => kvp.Value.Control.Selected).Key;
            SelectedNodeId = remaining;
            SelectionChanged?.Invoke(SelectedNodeId);
        }
    }

    private void OnModelChanged()
    {
        var previousSelected = SelectedNodeId;
        if (SelectedNodeId is not null && !Graph.Nodes.ContainsKey(SelectedNodeId))
            SelectedNodeId = Graph.EntryNodeId ?? Graph.Nodes.Keys.FirstOrDefault();

        LastCompiledTrack = SceneGraphCompiler.Compile(
            Graph,
            _library,
            _compatibilityGraph,
            _clipMetadataProvider);

        SyncGraphEditVisuals();
        TrackCompiled?.Invoke(LastCompiledTrack);

        if (!string.Equals(previousSelected, SelectedNodeId, StringComparison.Ordinal))
            SelectionChanged?.Invoke(SelectedNodeId);
    }

    private void SyncGraphEditVisuals()
    {
        _isSyncing = true;
        try
        {
            // Remove controls for deleted nodes.
            var removedNodeIds = _nodeVisuals.Keys
                .Where(id => !Graph.Nodes.ContainsKey(id))
                .ToArray();

            var topologyChanged = removedNodeIds.Length > 0;
            foreach (var removedId in removedNodeIds)
            {
                var visual = _nodeVisuals[removedId];
                _graphEdit.RemoveChild(visual.Control);
                visual.Control.QueueFree();
                _nodeVisuals.Remove(removedId);
            }

            var bridgesByFromNode = (LastCompiledTrack?.ResolvedBridges ?? [])
                .ToDictionary(b => b.FromNodeId, b => b, StringComparer.Ordinal);

            // Create new controls or update existing ones in-place (preserving GraphEdit state & avoiding churn).
            foreach (var node in Graph.Nodes.Values.OrderBy(n => n.NodeId, StringComparer.Ordinal))
            {
                if (!_nodeVisuals.TryGetValue(node.NodeId, out var visual))
                {
                    visual = CreateVisualGraphNode(node);
                    _graphEdit.AddChild(visual.Control);
                    _nodeVisuals[node.NodeId] = visual;
                    topologyChanged = true;
                }

                UpdateVisualGraphNode(visual, node, bridgesByFromNode);
            }

            // Re-sync connections only when the wire set changed or nodes were added/removed.
            var desiredConnections = new HashSet<(string FromId, string ToId)>();
            foreach (var link in Graph.Links.Values)
            {
                if (_nodeVisuals.ContainsKey(link.FromNodeId) && _nodeVisuals.ContainsKey(link.ToNodeId))
                    desiredConnections.Add((link.FromNodeId, link.ToNodeId));
            }

            if (topologyChanged || !_activeConnections.SetEquals(desiredConnections))
            {
                _graphEdit.ClearConnections();
                _activeConnections.Clear();
                foreach (var (fromId, toId) in desiredConnections.OrderBy(c => c.FromId, StringComparer.Ordinal).ThenBy(c => c.ToId, StringComparer.Ordinal))
                {
                    _graphEdit.ConnectNode(fromId, 0, toId, 0);
                    _activeConnections.Add((fromId, toId));
                }
            }
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private NodeVisual CreateVisualGraphNode(SceneFlowNode node)
    {
        var graphNode = new GraphNode
        {
            Name = node.NodeId,
            Resizable = false,
            CustomMinimumSize = new Vector2(210, 0)
        };
        var capturedNodeId = node.NodeId;
        graphNode.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
            {
                OpenContextMenu(capturedNodeId);
                graphNode.AcceptEvent();
            }
        };
        graphNode.SetDragForwarding(
            Callable.From<Vector2, Variant>(_ => default),
            Callable.From<Vector2, Variant, bool>(CanDropAnimationData),
            Callable.From<Vector2, Variant>((_, data) => DropAnimationData(_graphEdit.GetLocalMousePosition(), data)));

        var slotLabel = new Label
        {
            Modulate = new Color(0.84f, 0.89f, 0.94f)
        };
        graphNode.AddChild(slotLabel);

        var paramLabel = new Label
        {
            Modulate = new Color(0.68f, 0.85f, 0.78f),
            Visible = false
        };
        graphNode.AddChild(paramLabel);

        var bridgeLabel = new Label
        {
            Modulate = new Color(0.95f, 0.78f, 0.35f),
            Visible = false
        };
        graphNode.AddChild(bridgeLabel);

        return new NodeVisual(graphNode, slotLabel, paramLabel, bridgeLabel);
    }

    private void UpdateVisualGraphNode(
        NodeVisual visual,
        SceneFlowNode node,
        Dictionary<string, ResolvedBridgeInfo> bridgesByFromNode)
    {
        _library.TryGetAnimation(node.AnimationId, out var anim);
        var isEntry = string.Equals(Graph.EntryNodeId, node.NodeId, StringComparison.Ordinal);

        var title = anim?.EffectiveDisplayName ?? node.Label ?? node.AnimationId;
        if (isEntry)
            title = $"[ENTRY] {title}";

        visual.Control.Title = title;
        visual.Control.PositionOffset = new Vector2(node.Position.X, node.Position.Y);
        visual.Control.Selected = string.Equals(SelectedNodeId, node.NodeId, StringComparison.Ordinal);
        visual.Control.QueueRedraw();

        var accent = GetGroupAccentColor(anim?.GroupId);
        visual.SlotLabel.Text = anim is null
            ? "unknown animation"
            : $"{anim.GroupId}  ({anim.EntryStance ?? "any"} -> {anim.EffectiveExitStance ?? "any"})";

        visual.Control.SetSlot(
            slotIndex: 0,
            enableLeftPort: true,
            typeLeft: 0,
            colorLeft: accent,
            enableRightPort: true,
            typeRight: 0,
            colorRight: accent);

        var paramBadges = BuildParameterBadges(node.Parameters, anim);
        if (paramBadges.Count > 0)
        {
            visual.ParamLabel.Text = string.Join(" | ", paramBadges);
            visual.ParamLabel.Visible = true;
        }
        else
        {
            visual.ParamLabel.Visible = false;
        }

        if (bridgesByFromNode.TryGetValue(node.NodeId, out var bridge))
        {
            var bridgeNames = bridge.IntermediateAnimationIds
                .Select(id => _library.TryGetAnimation(id, out var bAnim) && bAnim is not null ? bAnim.EffectiveDisplayName : id);
            visual.BridgeLabel.Text = Loc.Format("graph.bridge_label", bridge.Mode, string.Join(" -> ", bridgeNames));
            visual.BridgeLabel.Visible = true;
        }
        else
        {
            visual.BridgeLabel.Visible = false;
        }
    }

    private sealed record NodeVisual(
        GraphNode Control,
        Label SlotLabel,
        Label ParamLabel,
        Label BridgeLabel);

    private static List<string> BuildParameterBadges(NodeParameters p, ModularAnimation? anim)
    {
        var badges = new List<string>();
        if (MathF.Abs(p.Speed - 1.0f) > 0.001f)
            badges.Add($"{p.Speed:0.00}x");
        if (p.DurationSeconds is float dur)
            badges.Add($"{dur:0.00}s");
        else if (p.LoopCount is int loops && loops > 1)
            badges.Add($"{loops} loops");
        if (p.NeutralPointOverride is float np)
            badges.Add($"NP={np:0.00}");
        if (p.BlendSecondsOverride is float blend)
            badges.Add($"Blend={blend:0.00}s");
        if (p.Mirror)
            badges.Add("Mirror");
        if (p.MotionModeOverride is MotionMode mode && (anim is null || anim.MotionMode != mode))
            badges.Add(mode == MotionMode.InPlace ? "InPlace" : "RootMotion");

        if (p.CustomParameters is { Count: > 0 } custom)
        {
            foreach (var (key, val) in custom.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                var def = anim?.Parameters.FirstOrDefault(d => string.Equals(d.Name, key, StringComparison.Ordinal));
                if (def is not null && def.GetDefaultValue() == val)
                    continue;

                var label = def?.EffectiveDisplayName ?? key;
                badges.Add($"{label}={val}");
            }
        }

        return badges;
    }

    private static Color GetGroupAccentColor(string? groupId)
    {
        if (string.IsNullOrWhiteSpace(groupId))
            return new Color(0.7f, 0.7f, 0.7f);

        if (groupId.StartsWith("bridge", StringComparison.OrdinalIgnoreCase))
            return new Color(0.75f, 0.52f, 0.98f);

        return groupId.ToLowerInvariant() switch
        {
            "idle" => new Color(0.45f, 0.78f, 0.96f),
            "locomotion" => new Color(0.32f, 0.85f, 0.65f),
            "chair_sit" => new Color(0.96f, 0.72f, 0.32f),
            "emote" => new Color(0.96f, 0.48f, 0.56f),
            _ => new Color(0.62f, 0.76f, 0.88f)
        };
    }

    private GraphPosition ComputeNextSpawnPosition(string? anchorNodeId)
    {
        if (anchorNodeId is not null && Graph.Nodes.TryGetValue(anchorNodeId, out var anchor))
            return new GraphPosition(anchor.Position.X, anchor.Position.Y + VerticalNodeStepY);

        if (Graph.Nodes.Count == 0)
            return new GraphPosition(DefaultOriginX, DefaultOriginY);

        var avgX = Graph.Nodes.Values.Average(n => n.Position.X);
        var maxY = Graph.Nodes.Values.Max(n => n.Position.Y);
        return new GraphPosition(avgX, maxY + VerticalNodeStepY);
    }

    private void SyncCountersFromGraph()
    {
        _nextNodeCounter = Math.Max(1, Graph.Nodes.Count + 1);
        _nextLinkCounter = Math.Max(1, Graph.Links.Count + 1);
    }

    private string AllocateNodeId(string hint)
    {
        string candidate;
        do
        {
            candidate = $"n_{hint}_{_nextNodeCounter++}";
        }
        while (Graph.Nodes.ContainsKey(candidate));
        return candidate;
    }

    private string AllocateLinkId()
    {
        string candidate;
        do
        {
            candidate = $"l_{_nextLinkCounter++}";
        }
        while (Graph.Links.ContainsKey(candidate));
        return candidate;
    }
}
