using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModularRender.Core.SceneGraph;

/// <summary>
/// Per-character modular animation authoring graph mutated via reversible commands
/// and compiled into a deterministic <see cref="Compiler.CompiledTrack"/>.
/// </summary>
public sealed class SceneFlowGraph
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly Dictionary<string, SceneFlowNode> _nodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SceneFlowLink> _links = new(StringComparer.Ordinal);

    public SceneFlowGraph(string graphId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(graphId);
        GraphId = graphId;
    }

    public string GraphId { get; }
    public string? EntryNodeId { get; private set; }
    public IReadOnlyDictionary<string, SceneFlowNode> Nodes => _nodes;
    public IReadOnlyDictionary<string, SceneFlowLink> Links => _links;

    public void AddNode(SceneFlowNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentException.ThrowIfNullOrWhiteSpace(node.NodeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(node.AnimationId);

        if (!_nodes.TryAdd(node.NodeId, node))
            throw new InvalidOperationException($"Node '{node.NodeId}' already exists in graph '{GraphId}'.");
    }

    public (SceneFlowNode RemovedNode, IReadOnlyList<SceneFlowLink> RemovedLinks, bool WasEntryNode) RemoveNode(string nodeId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeId);

        if (!_nodes.Remove(nodeId, out var removedNode))
            throw new KeyNotFoundException($"Node '{nodeId}' does not exist in graph '{GraphId}'.");

        var attachedLinks = _links.Values
            .Where(l => string.Equals(l.FromNodeId, nodeId, StringComparison.Ordinal) ||
                        string.Equals(l.ToNodeId, nodeId, StringComparison.Ordinal))
            .OrderBy(l => l.LinkId, StringComparer.Ordinal)
            .ToArray();

        foreach (var link in attachedLinks)
            _links.Remove(link.LinkId);

        var wasEntry = string.Equals(EntryNodeId, nodeId, StringComparison.Ordinal);
        if (wasEntry)
            EntryNodeId = null;

        return (removedNode, attachedLinks, wasEntry);
    }

    public SceneFlowNode UpdateNode(SceneFlowNode updatedNode)
    {
        ArgumentNullException.ThrowIfNull(updatedNode);
        ArgumentException.ThrowIfNullOrWhiteSpace(updatedNode.NodeId);

        if (!_nodes.TryGetValue(updatedNode.NodeId, out var previous))
            throw new KeyNotFoundException($"Node '{updatedNode.NodeId}' does not exist in graph '{GraphId}'.");

        _nodes[updatedNode.NodeId] = updatedNode;
        return previous;
    }

    public void AddLink(SceneFlowLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentException.ThrowIfNullOrWhiteSpace(link.LinkId);

        if (!_nodes.ContainsKey(link.FromNodeId))
            throw new KeyNotFoundException($"Source node '{link.FromNodeId}' does not exist in graph '{GraphId}'.");

        if (!_nodes.ContainsKey(link.ToNodeId))
            throw new KeyNotFoundException($"Target node '{link.ToNodeId}' does not exist in graph '{GraphId}'.");

        if (string.Equals(link.FromNodeId, link.ToNodeId, StringComparison.Ordinal))
            throw new InvalidOperationException($"Self-link on node '{link.FromNodeId}' is not allowed.");

        if (_links.ContainsKey(link.LinkId))
            throw new InvalidOperationException($"Link '{link.LinkId}' already exists in graph '{GraphId}'.");

        var duplicateEndpoints = _links.Values.Any(existing =>
            string.Equals(existing.FromNodeId, link.FromNodeId, StringComparison.Ordinal) &&
            string.Equals(existing.ToNodeId, link.ToNodeId, StringComparison.Ordinal));

        if (duplicateEndpoints)
            throw new InvalidOperationException($"A link from '{link.FromNodeId}' to '{link.ToNodeId}' already exists.");

        _links.Add(link.LinkId, link);
    }

    public SceneFlowLink RemoveLink(string linkId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(linkId);

        if (!_links.Remove(linkId, out var removed))
            throw new KeyNotFoundException($"Link '{linkId}' does not exist in graph '{GraphId}'.");

        return removed;
    }

    public SceneFlowLink UpdateLink(SceneFlowLink updatedLink)
    {
        ArgumentNullException.ThrowIfNull(updatedLink);
        ArgumentException.ThrowIfNullOrWhiteSpace(updatedLink.LinkId);

        if (!_links.TryGetValue(updatedLink.LinkId, out var previous))
            throw new KeyNotFoundException($"Link '{updatedLink.LinkId}' does not exist in graph '{GraphId}'.");

        if (!_nodes.ContainsKey(updatedLink.FromNodeId) || !_nodes.ContainsKey(updatedLink.ToNodeId))
            throw new KeyNotFoundException("Updated link references missing node(s).");

        if (string.Equals(updatedLink.FromNodeId, updatedLink.ToNodeId, StringComparison.Ordinal))
            throw new InvalidOperationException($"Self-link on node '{updatedLink.FromNodeId}' is not allowed.");

        var duplicateEndpoints = _links.Values.Any(existing =>
            !string.Equals(existing.LinkId, updatedLink.LinkId, StringComparison.Ordinal) &&
            string.Equals(existing.FromNodeId, updatedLink.FromNodeId, StringComparison.Ordinal) &&
            string.Equals(existing.ToNodeId, updatedLink.ToNodeId, StringComparison.Ordinal));

        if (duplicateEndpoints)
            throw new InvalidOperationException($"A link from '{updatedLink.FromNodeId}' to '{updatedLink.ToNodeId}' already exists.");

        _links[updatedLink.LinkId] = updatedLink;
        return previous;
    }

    public string? SetEntryNode(string? nodeId)
    {
        if (nodeId is not null && !_nodes.ContainsKey(nodeId))
            throw new KeyNotFoundException($"Entry node '{nodeId}' does not exist in graph '{GraphId}'.");

        var previous = EntryNodeId;
        EntryNodeId = nodeId;
        return previous;
    }

    public IReadOnlyList<SceneFlowLink> GetOutgoingLinks(string nodeId)
    {
        return _links.Values
            .Where(l => string.Equals(l.FromNodeId, nodeId, StringComparison.Ordinal))
            .OrderBy(l => l.LinkId, StringComparer.Ordinal)
            .ToArray();
    }

    public IReadOnlyList<SceneFlowLink> GetIncomingLinks(string nodeId)
    {
        return _links.Values
            .Where(l => string.Equals(l.ToNodeId, nodeId, StringComparison.Ordinal))
            .OrderBy(l => l.LinkId, StringComparer.Ordinal)
            .ToArray();
    }

    public SceneFlowGraphSnapshot ToSnapshot() => new()
    {
        GraphId = GraphId,
        EntryNodeId = EntryNodeId,
        Nodes = _nodes.Values.OrderBy(n => n.NodeId, StringComparer.Ordinal).ToArray(),
        Links = _links.Values.OrderBy(l => l.LinkId, StringComparer.Ordinal).ToArray()
    };

    /// <summary>
    /// Atomically replaces all nodes, links, and the entry node of this graph from
    /// <paramref name="snapshot"/> (keeping <see cref="GraphId"/> unchanged) and returns
    /// the prior snapshot for reversible Undo/Redo.
    /// </summary>
    public SceneFlowGraphSnapshot ReplaceContentsFromSnapshot(SceneFlowGraphSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var previous = ToSnapshot();
        _nodes.Clear();
        _links.Clear();
        EntryNodeId = null;

        try
        {
            foreach (var node in snapshot.Nodes)
                AddNode(node);

            foreach (var link in snapshot.Links)
                AddLink(link);

            if (snapshot.EntryNodeId is not null && _nodes.ContainsKey(snapshot.EntryNodeId))
                SetEntryNode(snapshot.EntryNodeId);
        }
        catch
        {
            _nodes.Clear();
            _links.Clear();
            EntryNodeId = null;
            foreach (var node in previous.Nodes)
                AddNode(node);
            foreach (var link in previous.Links)
                AddLink(link);
            if (previous.EntryNodeId is not null && _nodes.ContainsKey(previous.EntryNodeId))
                SetEntryNode(previous.EntryNodeId);
            throw;
        }

        return previous;
    }

    public static SceneFlowGraph FromSnapshot(SceneFlowGraphSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var graph = new SceneFlowGraph(snapshot.GraphId);
        foreach (var node in snapshot.Nodes)
            graph.AddNode(node);

        foreach (var link in snapshot.Links)
            graph.AddLink(link);

        if (snapshot.EntryNodeId is not null)
            graph.SetEntryNode(snapshot.EntryNodeId);

        return graph;
    }

    public string ToJson() => JsonSerializer.Serialize(ToSnapshot(), JsonOptions);

    public static SceneFlowGraph FromJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        var snapshot = JsonSerializer.Deserialize<SceneFlowGraphSnapshot>(json, JsonOptions)
            ?? throw new InvalidDataException("SceneFlowGraph JSON deserialized to null.");

        return FromSnapshot(snapshot);
    }
}
