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
/// Synchronizes a <see cref="SceneFlowGraph"/> and <see cref="CommandHistory"/> with our custom
/// vertical (top-to-bottom) <see cref="SceneFlowGraphEdit"/> canvas, handling top-input / bottom-output
/// connections, selection, moves, deletions, clipboard actions, auto-bridge inspection, and live track recompilation.
/// </summary>
public sealed class AnimationGraphController
{
    public const string AnimationDragPayloadPrefix = "mr_anim_id:";
    public const float DefaultOriginX = 40f;
    public const float DefaultOriginY = 40f;
    public const float VerticalNodeStepY = 160f;
    public const float SideBranchStepX = 280f;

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

    private readonly SceneFlowGraphEdit _graphEdit;
    private readonly CoreAnimationLibrary _library;
    private CompatibilityGraph _compatibilityGraph;
    private readonly IClipMetadataProvider? _clipMetadataProvider;
    private readonly PopupMenu _contextMenu;
    private readonly PopupMenu _addAnimSubmenu;
    private readonly List<string> _addAnimMenuIds = [];

    private List<SceneFlowNode> _clipboardNodes = [];
    private List<SceneFlowLink> _clipboardLinks = [];
    private GraphPosition _lastContextGraphPos;
    private string? _contextTargetNodeId;

    private int _nextNodeCounter = 1;
    private int _nextLinkCounter = 1;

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
    private const int MenuSnapAllToGrid = 13;

    public AnimationGraphController(
        SceneFlowGraphEdit graphEdit,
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
        _graphEdit.IsPlaybackLocked = locked;
    }

    public void ConfigureGrid(bool snapEnabled, float gridStep)
    {
        _graphEdit.GridStep = gridStep;
        _graphEdit.SnapEnabled = snapEnabled;
    }

    public void SetGridStep(float gridStep)
    {
        _graphEdit.GridStep = gridStep;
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
    /// Binds a character's <see cref="SceneFlowGraph"/> into the <see cref="SceneFlowGraphEdit"/> editor.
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
        if (!sameInstance)
            _graphEdit.ResetViewToTop();
        SelectionChanged?.Invoke(SelectedNodeId);
    }

    public string AddAnimationNode(string animationId, bool connectFromSelected = false, GraphPosition? explicitPosition = null)
    {
        if (CheckBlockedDuringPlayback())
            return SelectedNodeId ?? string.Empty;

        if (!_library.TryGetAnimation(animationId, out var anim) || anim is null)
            throw new KeyNotFoundException($"Animation '{animationId}' was not found in the library.");

        var nodeId = AllocateNodeId(anim.AnimationId);
        var spawnPos = _graphEdit.SnapPosition(explicitPosition ?? ComputeNextSpawnPosition(connectFromSelected ? SelectedNodeId : null));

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
            _graphEdit.SetSelection(SelectedNodeId is not null ? [SelectedNodeId] : [], SelectedNodeId);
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

        _graphEdit.ResetViewToTop();
    }

    /// <summary>
    /// Snaps every node in the active <see cref="SceneFlowGraph"/> to the current grid spacing
    /// as a single undoable command.
    /// </summary>
    public void SnapAllNodesToGrid()
    {
        if (CheckBlockedDuringPlayback() || Graph.Nodes.Count == 0)
            return;

        var moveCommands = new List<IEditCommand>();
        foreach (var node in Graph.Nodes.Values)
        {
            var snapped = _graphEdit.SnapPositionToGridAlways(node.Position);
            if (MathF.Abs(node.Position.X - snapped.X) > 0.5f ||
                MathF.Abs(node.Position.Y - snapped.Y) > 0.5f)
            {
                moveCommands.Add(new MoveNodeCommand(Graph, node.NodeId, snapped));
            }
        }

        if (moveCommands.Count == 1)
            History.Execute(moveCommands[0]);
        else if (moveCommands.Count > 1)
            History.Execute(new CompositeCommand("Snap nodes to grid", moveCommands));
    }

    public void SelectNode(string? nodeId)
    {
        if (nodeId is not null && !Graph.Nodes.ContainsKey(nodeId))
            nodeId = null;

        SelectedNodeId = nodeId;
        _graphEdit.SetSelection(nodeId is not null ? [nodeId] : [], nodeId);
        SelectionChanged?.Invoke(SelectedNodeId);
    }

    public bool HasClipboardNodes => _clipboardNodes.Count > 0;

    public IReadOnlyList<string> GetSelectedNodeIds()
    {
        var selected = _graphEdit.GetSelectedNodeIds()
            .Where(id => Graph.Nodes.ContainsKey(id))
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

            var newPos = _graphEdit.SnapPosition(new GraphPosition(
                originX + (src.Position.X - minX),
                originY + (src.Position.Y - minY)));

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
            _graphEdit.SetSelection(pastedIds, SelectedNodeId);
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
            _graphEdit.SetSelection(SelectedNodeId is not null ? [SelectedNodeId] : [], SelectedNodeId);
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
        _graphEdit.SelectAllNodes();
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
            _graphEdit.SetSelection(SelectedNodeId is not null ? [SelectedNodeId] : [], SelectedNodeId);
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
            _graphEdit.SetSelection(SelectedNodeId is not null ? [SelectedNodeId] : [], SelectedNodeId);
            SelectionChanged?.Invoke(SelectedNodeId);
        }
    }

    private void WireGraphEditSignals()
    {
        _graphEdit.ConnectionRequested += OnConnectionRequested;
        _graphEdit.DisconnectionRequested += OnDisconnectionRequested;
        _graphEdit.NodesMoved += OnNodesMoved;
        _graphEdit.PrimarySelectionChanged += OnPrimarySelectionChanged;
        _graphEdit.DeleteNodesRequested += OnDeleteNodesRequested;
        _graphEdit.CopyRequested += () => CopySelectedNodes();
        _graphEdit.CutRequested += () => CutSelectedNodes();
        _graphEdit.PasteRequested += () => PasteNodes();
        _graphEdit.DuplicateRequested += () => DuplicateSelectedNodes();
        _graphEdit.SelectAllRequested += SelectAllNodes;
        _graphEdit.NodeContextMenuRequested += nodeId => OpenContextMenu(nodeId);
        _graphEdit.CanvasContextMenuRequested += graphPos =>
        {
            _lastContextGraphPos = graphPos;
            OpenContextMenu(targetNodeId: null);
        };
        _graphEdit.CanDropAnimationCallback = CanDropAnimationData;
        _graphEdit.AnimationDropped += DropAnimationData;
        _graphEdit.ArrangeVerticalRequested += ArrangeNodesVertically;
        _graphEdit.PlaybackEditBlocked += () => CheckBlockedDuringPlayback();
    }

    private bool CanDropAnimationData(Variant data)
    {
        var animId = TryParseAnimationDragPayload(data);
        return animId is not null && _library.TryGetAnimation(animId, out _);
    }

    private void DropAnimationData(GraphPosition graphPos, Variant data)
    {
        var animId = TryParseAnimationDragPayload(data);
        if (animId is null || !_library.TryGetAnimation(animId, out _))
            return;

        AddAnimationNode(animId, connectFromSelected: false, explicitPosition: graphPos);
    }

    private void OpenContextMenu(string? targetNodeId)
    {
        _contextTargetNodeId = targetNodeId;
        _contextMenu.Clear();
        _addAnimSubmenu.Clear();
        _addAnimMenuIds.Clear();

        if (targetNodeId is not null && Graph.Nodes.ContainsKey(targetNodeId))
        {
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
            _contextMenu.AddItem(Loc.T("context_menu.snap_to_grid"), MenuSnapAllToGrid);
            _contextMenu.SetItemDisabled(_contextMenu.GetItemIndex(MenuSnapAllToGrid), Graph.Nodes.Count == 0);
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
            case MenuSnapAllToGrid:
                SnapAllNodesToGrid();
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

    private void OnConnectionRequested(string fromId, string toId)
    {
        if (CheckBlockedDuringPlayback())
            return;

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

        // Linear chain ergonomics: replacing any prior outgoing wire on fromId in one Undo step.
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

    private void OnDisconnectionRequested(string fromId, string toId)
    {
        if (CheckBlockedDuringPlayback())
            return;

        var existing = Graph.Links.Values.FirstOrDefault(l =>
            string.Equals(l.FromNodeId, fromId, StringComparison.Ordinal) &&
            string.Equals(l.ToNodeId, toId, StringComparison.Ordinal));

        if (existing is not null)
            History.Execute(new RemoveLinkCommand(Graph, existing.LinkId));
    }

    private void OnDeleteNodesRequested(IReadOnlyList<string> nodeIds)
    {
        if (CheckBlockedDuringPlayback())
            return;

        var validIds = nodeIds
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
            _graphEdit.SetSelection(SelectedNodeId is not null ? [SelectedNodeId] : [], SelectedNodeId);
            SelectionChanged?.Invoke(SelectedNodeId);
        }
    }

    private void OnNodesMoved(IReadOnlyDictionary<string, GraphPosition> newPositions)
    {
        if (CheckBlockedDuringPlayback())
        {
            SyncGraphEditVisuals();
            return;
        }

        var moveCommands = new List<IEditCommand>();
        foreach (var (nodeId, endPos) in newPositions)
        {
            if (!Graph.Nodes.TryGetValue(nodeId, out var existing))
                continue;

            if (MathF.Abs(endPos.X - existing.Position.X) > 0.5f ||
                MathF.Abs(endPos.Y - existing.Position.Y) > 0.5f)
            {
                moveCommands.Add(new MoveNodeCommand(Graph, nodeId, endPos));
            }
        }

        if (moveCommands.Count == 1)
            History.Execute(moveCommands[0]);
        else if (moveCommands.Count > 1)
            History.Execute(new CompositeCommand($"Move {moveCommands.Count} nodes", moveCommands));
    }

    private void OnPrimarySelectionChanged(string? nodeId)
    {
        if (nodeId is not null && !Graph.Nodes.ContainsKey(nodeId))
            nodeId = null;

        if (!string.Equals(SelectedNodeId, nodeId, StringComparison.Ordinal))
        {
            SelectedNodeId = nodeId;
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
        var bridgesByFromNode = (LastCompiledTrack?.ResolvedBridges ?? [])
            .ToDictionary(b => b.FromNodeId, b => b, StringComparer.Ordinal);
        var bridgedLinkIds = new HashSet<string>(
            (LastCompiledTrack?.ResolvedBridges ?? []).Select(b => b.LinkId),
            StringComparer.Ordinal);

        var cards = new List<SceneFlowNodeCard>(Graph.Nodes.Count);
        foreach (var node in Graph.Nodes.Values.OrderBy(n => n.NodeId, StringComparer.Ordinal))
        {
            _library.TryGetAnimation(node.AnimationId, out var anim);
            var isEntry = string.Equals(Graph.EntryNodeId, node.NodeId, StringComparison.Ordinal);
            var title = anim?.EffectiveDisplayName ?? node.Label ?? node.AnimationId;
            var subtitle = anim is null
                ? "unknown animation"
                : $"{anim.GroupId}  ({anim.EntryStance ?? "any"} -> {anim.EffectiveExitStance ?? "any"})";

            var paramBadges = BuildParameterBadges(node.Parameters, anim);
            var paramSummary = paramBadges.Count > 0 ? string.Join(" | ", paramBadges) : null;

            string? bridgeSummary = null;
            if (bridgesByFromNode.TryGetValue(node.NodeId, out var bridge))
            {
                var bridgeNames = bridge.IntermediateAnimationIds
                    .Select(id => _library.TryGetAnimation(id, out var bAnim) && bAnim is not null ? bAnim.EffectiveDisplayName : id);
                bridgeSummary = Loc.Format("graph.bridge_label", bridge.Mode, string.Join(" -> ", bridgeNames));
            }

            cards.Add(new SceneFlowNodeCard(
                NodeId: node.NodeId,
                Title: title,
                IsEntry: isEntry,
                Subtitle: subtitle,
                ParamSummary: paramSummary,
                BridgeSummary: bridgeSummary,
                Position: node.Position,
                AccentColor: GetGroupAccentColor(anim?.GroupId)));
        }

        var edges = new List<SceneFlowEdgeVisual>(Graph.Links.Count);
        foreach (var link in Graph.Links.Values
                     .OrderBy(l => l.FromNodeId, StringComparer.Ordinal)
                     .ThenBy(l => l.ToNodeId, StringComparer.Ordinal))
        {
            if (Graph.Nodes.ContainsKey(link.FromNodeId) && Graph.Nodes.ContainsKey(link.ToNodeId))
                edges.Add(new SceneFlowEdgeVisual(link.FromNodeId, link.ToNodeId, bridgedLinkIds.Contains(link.LinkId)));
        }

        _graphEdit.SetGraphVisuals(cards, edges, SelectedNodeId);
    }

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
        if (LocomotionTravelHelper.FormatShortBadge(p.TravelDirection, p.TravelPitchDegrees, p.TravelYawOffsetDegrees) is string travelBadge)
            badges.Add(travelBadge);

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

    public void RefreshTheme() => SyncGraphEditVisuals();

    private static Color GetGroupAccentColor(string? groupId)
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        if (string.IsNullOrWhiteSpace(groupId))
            return palette.TextMuted;

        if (groupId.StartsWith("bridge", StringComparison.OrdinalIgnoreCase))
            return palette.GraphCategoryBridge;

        return groupId.ToLowerInvariant() switch
        {
            "idle" => palette.GraphCategoryIdle,
            "locomotion" => palette.GraphCategoryLocomotion,
            "chair_sit" => palette.GraphCategorySit,
            "emote" => palette.GraphCategoryEmote,
            _ => palette.GraphCategoryDefault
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
