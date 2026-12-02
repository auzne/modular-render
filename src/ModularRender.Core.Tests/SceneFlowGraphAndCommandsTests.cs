using System;
using ModularRender.Core.Animations;
using ModularRender.Core.Commands;
using ModularRender.Core.Graph;
using ModularRender.Core.SceneGraph;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class SceneFlowGraphAndCommandsTests
{
    private sealed class FailingCommand : IEditCommand
    {
        public string Description => "Always fails";
        public void Execute() => throw new InvalidOperationException("Boom");
        public void Undo() { }
    }

    [Fact]
    public void CommandHistory_ExecutesUndoesAndRedoesGraphEditsCleanly()
    {
        var graph = new SceneFlowGraph("hero_character");
        var history = new CommandHistory();
        var notifications = 0;
        history.HistoryChanged += (_, _) => notifications++;

        var nodeA = new SceneFlowNode
        {
            NodeId = "n1",
            AnimationId = "builtin/idle:stand",
            Position = new GraphPosition(100, 100)
        };
        var nodeB = new SceneFlowNode
        {
            NodeId = "n2",
            AnimationId = "builtin/locomotion:walk",
            Position = new GraphPosition(400, 100)
        };
        var link = new SceneFlowLink
        {
            LinkId = "l1",
            FromNodeId = "n1",
            ToNodeId = "n2"
        };

        history.Execute(new AddNodeCommand(graph, nodeA));
        history.Execute(new AddNodeCommand(graph, nodeB));
        history.Execute(new AddLinkCommand(graph, link));
        history.Execute(new MoveNodeCommand(graph, "n2", new GraphPosition(500, 220)));
        history.Execute(new UpdateNodeParametersCommand(graph, "n2", new NodeParameters { Speed = 1.5f, Mirror = true }));

        Assert.Equal("n1", graph.EntryNodeId);
        Assert.Equal(2, graph.Nodes.Count);
        Assert.Single(graph.Links);
        Assert.Equal(new GraphPosition(500, 220), graph.Nodes["n2"].Position);
        Assert.Equal(1.5f, graph.Nodes["n2"].Parameters.Speed);
        Assert.True(graph.Nodes["n2"].Parameters.Mirror);

        // Removing node n1 also removes l1 and clears EntryNodeId; Undo must restore all of it.
        history.Execute(new RemoveNodeCommand(graph, "n1"));
        Assert.Null(graph.EntryNodeId);
        Assert.Single(graph.Nodes);
        Assert.Empty(graph.Links);

        Assert.True(history.Undo());
        Assert.Equal("n1", graph.EntryNodeId);
        Assert.Equal(2, graph.Nodes.Count);
        Assert.Single(graph.Links);
        Assert.True(graph.Links.ContainsKey("l1"));

        // Redo removal, then Undo back to original moved/updated state.
        Assert.True(history.Redo());
        Assert.Empty(graph.Links);
        Assert.True(history.Undo());

        // Undo parameter update and move.
        Assert.True(history.Undo());
        Assert.Equal(1.0f, graph.Nodes["n2"].Parameters.Speed);
        Assert.False(graph.Nodes["n2"].Parameters.Mirror);

        Assert.True(history.Undo());
        Assert.Equal(new GraphPosition(400, 100), graph.Nodes["n2"].Position);

        Assert.True(notifications > 0);
    }

    [Fact]
    public void ExpandBridgeCommand_BakesIntermediateNodesAndReversesAtomically()
    {
        var graph = new SceneFlowGraph("hero");
        var history = new CommandHistory();

        history.Execute(new AddNodeCommand(graph, new SceneFlowNode
        {
            NodeId = "n_walk",
            AnimationId = "builtin/locomotion:walk",
            Position = new GraphPosition(0, 0)
        }));
        history.Execute(new AddNodeCommand(graph, new SceneFlowNode
        {
            NodeId = "n_sit",
            AnimationId = "builtin/chair_sit:sit",
            Position = new GraphPosition(300, 90)
        }));
        history.Execute(new AddLinkCommand(graph, new SceneFlowLink
        {
            LinkId = "l_main",
            FromNodeId = "n_walk",
            ToNodeId = "n_sit",
            BlendSecondsOverride = 0.2f
        }));

        var expandCmd = new ExpandBridgeCommand(
            graph,
            "l_main",
            ["builtin/locomotion:stop", "builtin/bridge:stand_to_sit"]);

        history.Execute(expandCmd);

        Assert.False(graph.Links.ContainsKey("l_main"));
        Assert.Equal(4, graph.Nodes.Count);
        Assert.Equal(3, graph.Links.Count);
        Assert.Equal(2, expandCmd.CreatedNodes.Count);
        Assert.Equal(new GraphPosition(100, 30), expandCmd.CreatedNodes[0].Position);
        Assert.Equal(new GraphPosition(200, 60), expandCmd.CreatedNodes[1].Position);

        // Undo restores the single original link cleanly.
        Assert.True(history.Undo());
        Assert.True(graph.Links.ContainsKey("l_main"));
        Assert.Equal(2, graph.Nodes.Count);
        Assert.Single(graph.Links);

        // Redo restores the exact same node and link IDs.
        Assert.True(history.Redo());
        Assert.Equal(4, graph.Nodes.Count);
        Assert.True(graph.Nodes.ContainsKey(expandCmd.CreatedNodes[0].NodeId));
        Assert.True(graph.Nodes.ContainsKey(expandCmd.CreatedNodes[1].NodeId));
    }

    [Fact]
    public void CompositeCommand_RollsBackExecutedChildrenIfLaterChildThrows()
    {
        var graph = new SceneFlowGraph("rollback_test");
        var composite = new CompositeCommand("Faulty batch", [
            new AddNodeCommand(graph, new SceneFlowNode { NodeId = "n1", AnimationId = "a:1" }),
            new FailingCommand()
        ]);

        Assert.Throws<InvalidOperationException>(() => composite.Execute());
        Assert.Empty(graph.Nodes);
        Assert.Null(graph.EntryNodeId);
    }

    [Fact]
    public void SceneFlowGraph_JsonRoundTripPreservesNodesLinksAndBridgeConfig()
    {
        var graph = new SceneFlowGraph("char_01");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n1",
            AnimationId = "builtin/locomotion:walk",
            Label = "Walk Forward",
            Position = new GraphPosition(12.5f, 45f),
            Parameters = new NodeParameters
            {
                Speed = 1.25f,
                LoopCount = 2,
                NeutralPointOverride = 0.5f,
                BlendSecondsOverride = 0.2f,
                Mirror = true,
                MotionModeOverride = MotionMode.InPlace
            }
        });
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n2",
            AnimationId = "builtin/chair_sit:sit",
            Position = new GraphPosition(220f, 45f)
        });
        graph.AddLink(new SceneFlowLink
        {
            LinkId = "l1",
            FromNodeId = "n1",
            ToNodeId = "n2",
            BridgeConfig = new SmartBridgeConfig
            {
                Enabled = true,
                Mode = AutoConnectMode.RandomBridge,
                MaxHops = 4,
                Seed = 42,
                RequiredTags = ["casual"]
            }
        });
        graph.SetEntryNode("n1");

        var json = graph.ToJson();
        var restored = SceneFlowGraph.FromJson(json);

        Assert.Equal("char_01", restored.GraphId);
        Assert.Equal("n1", restored.EntryNodeId);
        Assert.Equal(2, restored.Nodes.Count);
        Assert.Equal(MotionMode.InPlace, restored.Nodes["n1"].Parameters.MotionModeOverride);
        Assert.True(restored.Nodes["n1"].Parameters.Mirror);
        Assert.Single(restored.Links);
        Assert.Equal(AutoConnectMode.RandomBridge, restored.Links["l1"].BridgeConfig?.Mode);
        Assert.Equal(42, restored.Links["l1"].BridgeConfig?.Seed);
        Assert.Equal(4, restored.Links["l1"].BridgeConfig?.MaxHops);
    }
}
