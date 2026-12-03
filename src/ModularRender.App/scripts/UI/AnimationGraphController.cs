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
    private readonly GraphEdit _graphEdit;
    private readonly CoreAnimationLibrary _library;
    private readonly CompatibilityGraph _compatibilityGraph;
    private readonly IClipMetadataProvider? _clipMetadataProvider;
    private readonly Dictionary<string, GraphNode> _nodeControls = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GraphPosition> _dragStartPositions = new(StringComparer.Ordinal);

    private int _nextNodeCounter = 1;
    private int _nextLinkCounter = 1;
    private bool _isRebuilding;

    public AnimationGraphController(
        GraphEdit graphEdit,
        CoreAnimationLibrary library,
        CompatibilityGraph compatibilityGraph,
        IClipMetadataProvider? clipMetadataProvider = null)
    {
        _graphEdit = graphEdit ?? throw new ArgumentNullException(nameof(graphEdit));
        _library = library ?? throw new ArgumentNullException(nameof(library));
        _compatibilityGraph = compatibilityGraph ?? throw new ArgumentNullException(nameof(compatibilityGraph));
        _clipMetadataProvider = clipMetadataProvider;

        Graph = new SceneFlowGraph("character_main");
        History = new CommandHistory();

        WireGraphEditSignals();
        History.HistoryChanged += (_, _) => OnModelChanged();
    }

    public SceneFlowGraph Graph { get; private set; }
    public CommandHistory History { get; }
    public CompiledTrack? LastCompiledTrack { get; private set; }
    public string? SelectedNodeId { get; private set; }

    public event Action<CompiledTrack>? TrackCompiled;
    public event Action<string?>? SelectionChanged;

    public void LoadGraph(SceneFlowGraph newGraph)
    {
        Graph = newGraph ?? throw new ArgumentNullException(nameof(newGraph));
        History.Clear();
        SelectedNodeId = Graph.EntryNodeId ?? Graph.Nodes.Keys.FirstOrDefault();
        SyncCountersFromGraph();
        OnModelChanged();
        SelectionChanged?.Invoke(SelectedNodeId);
    }

    public string AddAnimationNode(string animationId, bool connectFromSelected = false)
    {
        if (!_library.TryGetAnimation(animationId, out var anim) || anim is null)
            throw new KeyNotFoundException($"Animation '{animationId}' was not found in the library.");

        var nodeId = AllocateNodeId(anim.AnimationId);
        var spawnPos = ComputeNextSpawnPosition(connectFromSelected ? SelectedNodeId : null);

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
        if (!Graph.Nodes.ContainsKey(nodeId))
            return;

        if (Graph.Nodes[nodeId].Parameters == newParameters)
            return;

        History.Execute(new UpdateNodeParametersCommand(Graph, nodeId, newParameters));
    }

    public void SetEntryNode(string nodeId)
    {
        if (!Graph.Nodes.ContainsKey(nodeId) || string.Equals(Graph.EntryNodeId, nodeId, StringComparison.Ordinal))
            return;

        History.Execute(new SetEntryNodeCommand(Graph, nodeId));
    }

    public void RemoveNode(string nodeId)
    {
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
        if (!Graph.Links.ContainsKey(updatedLink.LinkId))
            return;

        if (Graph.Links[updatedLink.LinkId] == updatedLink)
            return;

        History.Execute(new UpdateLinkCommand(Graph, updatedLink));
    }

    public bool ExpandResolvedBridge(string linkId)
    {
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

        var cmd = new ExpandBridgeCommand(
            Graph,
            linkId,
            bridge.IntermediateAnimationIds,
            nodeIdFactory: i => $"bridge_n{startNodeIdx + i}",
            linkIdFactory: i => $"bridge_l{startLinkIdx + i}");

        History.Execute(cmd);
        return true;
    }

    public void SelectNode(string? nodeId)
    {
        if (nodeId is not null && !Graph.Nodes.ContainsKey(nodeId))
            nodeId = null;

        SelectedNodeId = nodeId;
        foreach (var (id, control) in _nodeControls)
            control.Selected = string.Equals(id, SelectedNodeId, StringComparison.Ordinal);

        SelectionChanged?.Invoke(SelectedNodeId);
    }

    public void Undo()
    {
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
        _graphEdit.BeginNodeMove += OnBeginNodeMove;
        _graphEdit.EndNodeMove += OnEndNodeMove;
        _graphEdit.NodeSelected += OnGraphNodeSelected;
        _graphEdit.NodeDeselected += OnGraphNodeDeselected;
    }

    private void OnConnectionRequest(StringName fromNodeName, long fromPort, StringName toNodeName, long toPort)
    {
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
        if (_isRebuilding)
            return;

        var moveCommands = new List<IEditCommand>();
        foreach (var (nodeId, control) in _nodeControls)
        {
            if (!_dragStartPositions.TryGetValue(nodeId, out var startPos))
                continue;

            var endPos = new GraphPosition(control.PositionOffset.X, control.PositionOffset.Y);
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
        if (_isRebuilding)
            return;

        var id = node.Name.ToString();
        if (Graph.Nodes.ContainsKey(id))
        {
            SelectedNodeId = id;
            SelectionChanged?.Invoke(SelectedNodeId);
        }
    }

    private void OnGraphNodeDeselected(Node node)
    {
        if (_isRebuilding)
            return;

        var id = node.Name.ToString();
        if (string.Equals(SelectedNodeId, id, StringComparison.Ordinal))
        {
            var remaining = _nodeControls.FirstOrDefault(kvp => kvp.Value.Selected).Key;
            SelectedNodeId = remaining;
            SelectionChanged?.Invoke(SelectedNodeId);
        }
    }

    private void OnModelChanged()
    {
        LastCompiledTrack = SceneGraphCompiler.Compile(
            Graph,
            _library,
            _compatibilityGraph,
            _clipMetadataProvider);

        RebuildGraphEditVisuals();
        TrackCompiled?.Invoke(LastCompiledTrack);
        SelectionChanged?.Invoke(SelectedNodeId);
    }

    private void RebuildGraphEditVisuals()
    {
        _isRebuilding = true;
        try
        {
            _graphEdit.ClearConnections();
            foreach (var existing in _nodeControls.Values)
            {
                _graphEdit.RemoveChild(existing);
                existing.QueueFree();
            }

            _nodeControls.Clear();

            var bridgesByFromNode = (LastCompiledTrack?.ResolvedBridges ?? [])
                .ToDictionary(b => b.FromNodeId, b => b, StringComparer.Ordinal);

            foreach (var node in Graph.Nodes.Values.OrderBy(n => n.NodeId, StringComparer.Ordinal))
            {
                var graphNode = CreateVisualGraphNode(node, bridgesByFromNode);
                _graphEdit.AddChild(graphNode);
                _nodeControls[node.NodeId] = graphNode;
            }

            foreach (var link in Graph.Links.Values.OrderBy(l => l.LinkId, StringComparer.Ordinal))
            {
                if (_nodeControls.ContainsKey(link.FromNodeId) && _nodeControls.ContainsKey(link.ToNodeId))
                    _graphEdit.ConnectNode(link.FromNodeId, 0, link.ToNodeId, 0);
            }
        }
        finally
        {
            _isRebuilding = false;
        }
    }

    private GraphNode CreateVisualGraphNode(
        SceneFlowNode node,
        Dictionary<string, ResolvedBridgeInfo> bridgesByFromNode)
    {
        _library.TryGetAnimation(node.AnimationId, out var anim);
        var isEntry = string.Equals(Graph.EntryNodeId, node.NodeId, StringComparison.Ordinal);

        var title = anim?.EffectiveDisplayName ?? node.Label ?? node.AnimationId;
        if (isEntry)
            title = $"[ENTRY] {title}";

        var graphNode = new GraphNode
        {
            Name = node.NodeId,
            Title = title,
            PositionOffset = new Vector2(node.Position.X, node.Position.Y),
            Resizable = false,
            CustomMinimumSize = new Vector2(210, 0),
            Selected = string.Equals(SelectedNodeId, node.NodeId, StringComparison.Ordinal)
        };

        var accent = GetGroupAccentColor(anim?.GroupId);

        // Slot 0: group + stance line with input (left) and output (right) ports.
        var stanceText = anim is null
            ? "unknown animation"
            : $"{anim.GroupId}  ({anim.EntryStance ?? "any"} -> {anim.EffectiveExitStance ?? "any"})";

        var slotLabel = new Label
        {
            Text = stanceText,
            Modulate = new Color(0.84f, 0.89f, 0.94f)
        };
        graphNode.AddChild(slotLabel);
        graphNode.SetSlot(
            slotIndex: 0,
            enableLeftPort: true,
            typeLeft: 0,
            colorLeft: accent,
            enableRightPort: true,
            typeRight: 0,
            colorRight: accent);

        // Compact summary of active parameter overrides.
        var paramBadges = BuildParameterBadges(node.Parameters, anim);
        if (paramBadges.Count > 0)
        {
            graphNode.AddChild(new Label
            {
                Text = string.Join(" | ", paramBadges),
                Modulate = new Color(0.68f, 0.85f, 0.78f)
            });
        }

        // Show live auto-bridge indicator directly on the source node if its outgoing link was bridged.
        if (bridgesByFromNode.TryGetValue(node.NodeId, out var bridge))
        {
            var bridgeNames = bridge.IntermediateAnimationIds
                .Select(id => _library.TryGetAnimation(id, out var bAnim) && bAnim is not null ? bAnim.EffectiveDisplayName : id);
            graphNode.AddChild(new Label
            {
                Text = $"Bridge ({bridge.Mode}): {string.Join(" -> ", bridgeNames)}",
                Modulate = new Color(0.95f, 0.78f, 0.35f)
            });
        }

        return graphNode;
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
            return new GraphPosition(anchor.Position.X + 260f, anchor.Position.Y);

        if (Graph.Nodes.Count == 0)
            return new GraphPosition(40f, 100f);

        var maxX = Graph.Nodes.Values.Max(n => n.Position.X);
        var avgY = Graph.Nodes.Values.Average(n => n.Position.Y);
        return new GraphPosition(maxX + 260f, avgY);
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
