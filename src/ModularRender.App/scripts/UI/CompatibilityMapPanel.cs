using System;
using System.Linq;
using Godot;
using ModularRender.Core.Animations;
using ModularRender.Core.Graph;
using CoreAnimationLibrary = ModularRender.Core.Packs.AnimationLibrary;

namespace ModularRender.App.UI;

/// <summary>
/// Interactive Animation Compatibility Map and spawner panel: browses loaded animations by group,
/// previews direct compatibility and shortest-path auto-bridges from the currently selected node,
/// and spawns or chains animations directly into the Scene Flow Graph.
/// </summary>
public sealed partial class CompatibilityMapPanel : PanelContainer
{
    private readonly CoreAnimationLibrary _library;
    private readonly CompatibilityGraph _compatibilityGraph;
    private readonly AnimationGraphController _controller;

    private readonly LineEdit _filterInput;
    private readonly Label _contextLabel;
    private readonly VBoxContainer _listContainer;
    private readonly Label _groupSummaryLabel;

    public CompatibilityMapPanel(
        CoreAnimationLibrary library,
        CompatibilityGraph compatibilityGraph,
        AnimationGraphController controller)
    {
        _library = library ?? throw new ArgumentNullException(nameof(library));
        _compatibilityGraph = compatibilityGraph ?? throw new ArgumentNullException(nameof(compatibilityGraph));
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));

        CustomMinimumSize = new Vector2(260, 0);
        SizeFlagsVertical = SizeFlags.ExpandFill;

        var rootVBox = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        AddChild(rootVBox);

        var header = new Label
        {
            Text = "Compatibility Map & Spawner",
            Modulate = new Color(0.92f, 0.96f, 1.0f)
        };
        rootVBox.AddChild(header);

        _contextLabel = new Label
        {
            Text = "No node selected (add any animation)",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = new Color(0.72f, 0.80f, 0.88f)
        };
        rootVBox.AddChild(_contextLabel);

        _filterInput = new LineEdit
        {
            PlaceholderText = "Filter by name, group, or tag..."
        };
        _filterInput.TextChanged += _ => Refresh();
        rootVBox.AddChild(_filterInput);

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        rootVBox.AddChild(scroll);

        _listContainer = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        scroll.AddChild(_listContainer);

        rootVBox.AddChild(new HSeparator());

        _groupSummaryLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = new Color(0.66f, 0.74f, 0.82f)
        };
        rootVBox.AddChild(_groupSummaryLabel);

        _controller.SelectionChanged += _ => Refresh();
        _controller.TrackCompiled += _ => Refresh();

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
        if (_controller.SelectedNodeId is string selectedId &&
            _controller.Graph.Nodes.TryGetValue(selectedId, out var selectedNode) &&
            _library.TryGetAnimation(selectedNode.AnimationId, out var foundAnim) &&
            foundAnim is not null)
        {
            selectedAnim = foundAnim;
            _contextLabel.Text =
                $"From: {selectedAnim.EffectiveDisplayName} [{selectedAnim.GroupId} | exit: {selectedAnim.EffectiveExitStance ?? "any"}]";
        }
        else
        {
            _contextLabel.Text = "Select a node to inspect outgoing transitions & bridges.";
        }

        var query = _filterInput.Text.Trim();
        var groups = _library.GetAllGroups();

        foreach (var groupId in groups)
        {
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
            {
                _listContainer.AddChild(CreateAnimationRow(anim, selectedAnim));
            }
        }

        var groupEdges = _compatibilityGraph.GetGroupEdges(includeIntraGroup: false);
        _groupSummaryLabel.Text = groupEdges.Count == 0
            ? "Group edges: none"
            : $"Global Group Map ({groupEdges.Count} links): " +
              string.Join(", ", groupEdges.Take(6).Select(e => $"{e.SourceGroupId}->{e.TargetGroupId}")) +
              (groupEdges.Count > 6 ? ", ..." : string.Empty);
    }

    private Control CreateAnimationRow(ModularAnimation anim, ModularAnimation? selectedAnim)
    {
        var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var topRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        box.AddChild(topRow);

        var nameLabel = new Label
        {
            Text = anim.EffectiveDisplayName,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipText = true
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
            TooltipText = $"Add and connect after selected node",
            Disabled = selectedAnim is null
        };
        chainBtn.Pressed += () => _controller.AddAnimationNode(anim.Id, connectFromSelected: true);
        topRow.AddChild(chainBtn);

        var (statusText, statusColor) = DescribeCompatibility(selectedAnim, anim);
        var statusLabel = new Label
        {
            Text = statusText,
            Modulate = statusColor,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        box.AddChild(statusLabel);

        return box;
    }

    private (string Text, Color Color) DescribeCompatibility(ModularAnimation? fromAnim, ModularAnimation targetAnim)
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

        var path = AutoConnector.FindPath(_compatibilityGraph, fromAnim.Id, targetAnim.Id);
        if (path.IsSuccess)
        {
            var hops = path.IntermediateAnimationIds
                .Select(id => _library.TryGetAnimation(id, out var a) && a is not null ? a.EffectiveDisplayName : id);
            return ($"  Auto-Bridge: via {string.Join(" -> ", hops)}", new Color(0.96f, 0.80f, 0.38f));
        }

        return ("  Incompatible (no bridge within 3 hops)", new Color(0.65f, 0.50f, 0.50f));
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
}
