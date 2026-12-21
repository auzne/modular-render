using System;
using System.Collections.Generic;
using System.Linq;
using ModularRender.Core.Commands;

namespace ModularRender.Core.SceneGraph;

public sealed class AddNodeCommand : IEditCommand
{
    private readonly SceneFlowGraph _graph;
    private readonly SceneFlowNode _node;
    private readonly bool _setAsEntryIfEmpty;
    private string? _previousEntryNodeId;
    private bool _changedEntry;

    public AddNodeCommand(SceneFlowGraph graph, SceneFlowNode node, bool setAsEntryIfEmpty = true)
    {
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        _node = node ?? throw new ArgumentNullException(nameof(node));
        _setAsEntryIfEmpty = setAsEntryIfEmpty;
    }

    public string Description => $"Add node '{_node.Label ?? _node.AnimationId}'";

    public void Execute()
    {
        _graph.AddNode(_node);
        _changedEntry = false;
        if (_setAsEntryIfEmpty && _graph.EntryNodeId is null)
        {
            _previousEntryNodeId = _graph.SetEntryNode(_node.NodeId);
            _changedEntry = true;
        }
    }

    public void Undo()
    {
        if (_changedEntry)
            _graph.SetEntryNode(_previousEntryNodeId);

        _graph.RemoveNode(_node.NodeId);
    }
}

public sealed class RemoveNodeCommand : IEditCommand
{
    private readonly SceneFlowGraph _graph;
    private readonly string _nodeId;
    private SceneFlowNode? _removedNode;
    private IReadOnlyList<SceneFlowLink> _removedLinks = [];
    private bool _wasEntryNode;

    public RemoveNodeCommand(SceneFlowGraph graph, string nodeId)
    {
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeId);
        _nodeId = nodeId;
    }

    public string Description => $"Remove node '{_removedNode?.Label ?? _nodeId}'";

    public void Execute()
    {
        (_removedNode, _removedLinks, _wasEntryNode) = _graph.RemoveNode(_nodeId);
    }

    public void Undo()
    {
        if (_removedNode is null)
            return;

        _graph.AddNode(_removedNode);
        foreach (var link in _removedLinks)
            _graph.AddLink(link);

        if (_wasEntryNode)
            _graph.SetEntryNode(_removedNode.NodeId);
    }
}

public sealed class UpdateNodeParametersCommand : IEditCommand
{
    private readonly SceneFlowGraph _graph;
    private readonly string _nodeId;
    private NodeParameters _newParameters;
    private NodeParameters? _previousParameters;

    public UpdateNodeParametersCommand(SceneFlowGraph graph, string nodeId, NodeParameters newParameters)
    {
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeId);
        _nodeId = nodeId;
        _newParameters = newParameters ?? throw new ArgumentNullException(nameof(newParameters));
    }

    public string Description => $"Update parameters on node '{_nodeId}'";

    public void Execute()
    {
        var current = _graph.Nodes[_nodeId];
        _previousParameters ??= current.Parameters;
        _graph.UpdateNode(current with { Parameters = _newParameters });
    }

    public void Undo()
    {
        if (_previousParameters is null)
            return;

        var current = _graph.Nodes[_nodeId];
        _graph.UpdateNode(current with { Parameters = _previousParameters });
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdateNodeParametersCommand other &&
            ReferenceEquals(_graph, other._graph) &&
            string.Equals(_nodeId, other._nodeId, StringComparison.Ordinal))
        {
            _newParameters = other._newParameters;
            return true;
        }

        return false;
    }
}

public sealed class MoveNodeCommand : IEditCommand
{
    private readonly SceneFlowGraph _graph;
    private readonly string _nodeId;
    private GraphPosition _newPosition;
    private GraphPosition _previousPosition;
    private bool _hasCapturedPrevious;

    public MoveNodeCommand(SceneFlowGraph graph, string nodeId, GraphPosition newPosition)
    {
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeId);
        _nodeId = nodeId;
        _newPosition = newPosition;
    }

    public string Description => $"Move node '{_nodeId}'";

    public void Execute()
    {
        var current = _graph.Nodes[_nodeId];
        if (!_hasCapturedPrevious)
        {
            _previousPosition = current.Position;
            _hasCapturedPrevious = true;
        }

        _graph.UpdateNode(current with { Position = _newPosition });
    }

    public void Undo()
    {
        var current = _graph.Nodes[_nodeId];
        _graph.UpdateNode(current with { Position = _previousPosition });
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is MoveNodeCommand other &&
            ReferenceEquals(_graph, other._graph) &&
            string.Equals(_nodeId, other._nodeId, StringComparison.Ordinal))
        {
            _newPosition = other._newPosition;
            return true;
        }

        return false;
    }
}

public sealed class AddLinkCommand : IEditCommand
{
    private readonly SceneFlowGraph _graph;
    private readonly SceneFlowLink _link;

    public AddLinkCommand(SceneFlowGraph graph, SceneFlowLink link)
    {
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        _link = link ?? throw new ArgumentNullException(nameof(link));
    }

    public string Description => $"Connect '{_link.FromNodeId}' -> '{_link.ToNodeId}'";

    public void Execute() => _graph.AddLink(_link);

    public void Undo() => _graph.RemoveLink(_link.LinkId);
}

public sealed class RemoveLinkCommand : IEditCommand
{
    private readonly SceneFlowGraph _graph;
    private readonly string _linkId;
    private SceneFlowLink? _removedLink;

    public RemoveLinkCommand(SceneFlowGraph graph, string linkId)
    {
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        ArgumentException.ThrowIfNullOrWhiteSpace(linkId);
        _linkId = linkId;
    }

    public string Description => $"Remove link '{_linkId}'";

    public void Execute()
    {
        _removedLink = _graph.RemoveLink(_linkId);
    }

    public void Undo()
    {
        if (_removedLink is not null)
            _graph.AddLink(_removedLink);
    }
}

public sealed class UpdateLinkCommand : IEditCommand
{
    private readonly SceneFlowGraph _graph;
    private SceneFlowLink _updatedLink;
    private SceneFlowLink? _previousLink;

    public UpdateLinkCommand(SceneFlowGraph graph, SceneFlowLink updatedLink)
    {
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        _updatedLink = updatedLink ?? throw new ArgumentNullException(nameof(updatedLink));
    }

    public string Description => $"Update link '{_updatedLink.LinkId}'";

    public void Execute()
    {
        var prev = _graph.UpdateLink(_updatedLink);
        _previousLink ??= prev;
    }

    public void Undo()
    {
        if (_previousLink is not null)
            _graph.UpdateLink(_previousLink);
    }

    public bool TryMerge(IEditCommand newer)
    {
        if (newer is UpdateLinkCommand other &&
            ReferenceEquals(_graph, other._graph) &&
            string.Equals(_updatedLink.LinkId, other._updatedLink.LinkId, StringComparison.Ordinal))
        {
            _updatedLink = other._updatedLink;
            return true;
        }

        return false;
    }
}

public sealed class SetEntryNodeCommand : IEditCommand
{
    private readonly SceneFlowGraph _graph;
    private readonly string? _newEntryNodeId;
    private string? _previousEntryNodeId;

    public SetEntryNodeCommand(SceneFlowGraph graph, string? newEntryNodeId)
    {
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        _newEntryNodeId = newEntryNodeId;
    }

    public string Description => _newEntryNodeId is null
        ? "Clear entry node"
        : $"Set entry node to '{_newEntryNodeId}'";

    public void Execute()
    {
        _previousEntryNodeId = _graph.SetEntryNode(_newEntryNodeId);
    }

    public void Undo()
    {
        _graph.SetEntryNode(_previousEntryNodeId);
    }
}

/// <summary>
/// Expands an auto-connected smart bridge on a link into explicit editable <see cref="SceneFlowNode"/>s
/// and sequential <see cref="SceneFlowLink"/>s in a single atomic Undo/Redo command.
/// </summary>
public sealed class ExpandBridgeCommand : IEditCommand
{
    private readonly SceneFlowGraph _graph;
    private readonly string _linkId;
    private readonly IReadOnlyList<string> _intermediateAnimationIds;
    private readonly Func<int, string> _nodeIdFactory;
    private readonly Func<int, string> _linkIdFactory;

    private SceneFlowLink? _originalLink;
    private IReadOnlyList<SceneFlowNode>? _createdNodes;
    private IReadOnlyList<SceneFlowLink>? _createdLinks;

    public ExpandBridgeCommand(
        SceneFlowGraph graph,
        string linkId,
        IReadOnlyList<string> intermediateAnimationIds,
        Func<int, string>? nodeIdFactory = null,
        Func<int, string>? linkIdFactory = null)
    {
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        ArgumentException.ThrowIfNullOrWhiteSpace(linkId);
        ArgumentNullException.ThrowIfNull(intermediateAnimationIds);

        if (intermediateAnimationIds.Count == 0)
            throw new ArgumentException("intermediateAnimationIds must contain at least one animation to expand.", nameof(intermediateAnimationIds));

        _linkId = linkId;
        _intermediateAnimationIds = intermediateAnimationIds.ToArray();
        _nodeIdFactory = nodeIdFactory ?? (index => $"{linkId}_bridge_node_{index}");
        _linkIdFactory = linkIdFactory ?? (index => $"{linkId}_bridge_link_{index}");
    }

    public string Description => $"Expand smart bridge on link '{_linkId}' ({_intermediateAnimationIds.Count} node(s))";

    public IReadOnlyList<SceneFlowNode> CreatedNodes => _createdNodes ?? [];
    public IReadOnlyList<SceneFlowLink> CreatedLinks => _createdLinks ?? [];

    public void Execute()
    {
        if (!_graph.Links.TryGetValue(_linkId, out var existingLink))
            throw new KeyNotFoundException($"Link '{_linkId}' does not exist in graph '{_graph.GraphId}'.");

        _originalLink ??= existingLink;

        if (_createdNodes is null || _createdLinks is null)
        {
            var fromPos = _graph.Nodes[existingLink.FromNodeId].Position;
            var toPos = _graph.Nodes[existingLink.ToNodeId].Position;

            var nodes = new List<SceneFlowNode>(_intermediateAnimationIds.Count);
            for (var i = 0; i < _intermediateAnimationIds.Count; i++)
            {
                var t = (i + 1f) / (_intermediateAnimationIds.Count + 1f);
                var pos = new GraphPosition(
                    X: fromPos.X + ((toPos.X - fromPos.X) * t),
                    Y: fromPos.Y + ((toPos.Y - fromPos.Y) * t));

                nodes.Add(new SceneFlowNode
                {
                    NodeId = _nodeIdFactory(i),
                    AnimationId = _intermediateAnimationIds[i],
                    Position = pos
                });
            }

            var links = new List<SceneFlowLink>(nodes.Count + 1);
            var previousNodeId = existingLink.FromNodeId;
            for (var i = 0; i < nodes.Count; i++)
            {
                links.Add(new SceneFlowLink
                {
                    LinkId = _linkIdFactory(i),
                    FromNodeId = previousNodeId,
                    ToNodeId = nodes[i].NodeId
                });
                previousNodeId = nodes[i].NodeId;
            }

            links.Add(new SceneFlowLink
            {
                LinkId = _linkIdFactory(nodes.Count),
                FromNodeId = previousNodeId,
                ToNodeId = existingLink.ToNodeId,
                BlendSecondsOverride = existingLink.BlendSecondsOverride
            });

            _createdNodes = nodes;
            _createdLinks = links;
        }

        _graph.RemoveLink(_linkId);
        foreach (var node in _createdNodes)
            _graph.AddNode(node);

        foreach (var link in _createdLinks)
            _graph.AddLink(link);
    }

    public void Undo()
    {
        if (_originalLink is null || _createdNodes is null || _createdLinks is null)
            return;

        foreach (var link in _createdLinks)
            _graph.RemoveLink(link.LinkId);

        foreach (var node in _createdNodes)
            _graph.RemoveNode(node.NodeId);

        _graph.AddLink(_originalLink);
    }
}

public sealed class ReplaceGraphSnapshotCommand : IEditCommand
{
    private readonly SceneFlowGraph _graph;
    private readonly SceneFlowGraphSnapshot _newSnapshot;
    private readonly string _description;
    private SceneFlowGraphSnapshot? _previousSnapshot;

    public ReplaceGraphSnapshotCommand(
        SceneFlowGraph graph,
        SceneFlowGraphSnapshot newSnapshot,
        string? description = null)
    {
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        _newSnapshot = newSnapshot ?? throw new ArgumentNullException(nameof(newSnapshot));
        _description = string.IsNullOrWhiteSpace(description)
            ? $"Replace graph '{graph.GraphId}'"
            : description.Trim();
    }

    public string Description => _description;

    public void Execute()
    {
        var prev = _graph.ReplaceContentsFromSnapshot(_newSnapshot);
        _previousSnapshot ??= prev;
    }

    public void Undo()
    {
        if (_previousSnapshot is not null)
            _graph.ReplaceContentsFromSnapshot(_previousSnapshot);
    }
}
