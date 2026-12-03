using System;
using System.Linq;
using Godot;
using ModularRender.Core.Animations;
using ModularRender.Core.Graph;
using ModularRender.Core.SceneGraph;
using CoreAnimationLibrary = ModularRender.Core.Packs.AnimationLibrary;

namespace ModularRender.App.UI;

/// <summary>
/// Inspector panel for editing the selected <see cref="SceneFlowNode"/>'s built-in parameters
/// (speed, loop count / duration, neutral-point override, blend override, mirror, motion mode)
/// and outgoing smart-bridge link settings (mode, max hops, seed reroll, soft override, expand into nodes).
/// All edits execute through <see cref="AnimationGraphController"/> for full Undo/Redo support.
/// </summary>
public sealed partial class NodeInspectorPanel : PanelContainer
{
    private readonly CoreAnimationLibrary _library;
    private readonly AnimationGraphController _controller;

    private readonly VBoxContainer _contentBox;
    private readonly Label _emptyLabel;
    private readonly Label _nodeTitleLabel;
    private readonly Label _nodeMetaLabel;
    private readonly Button _setEntryButton;
    private readonly Button _deleteNodeButton;

    private readonly SpinBox _speedSpin;
    private readonly OptionButton _timingModeOption;
    private readonly SpinBox _loopCountSpin;
    private readonly SpinBox _durationSpin;
    private readonly CheckBox _neutralOverrideCheck;
    private readonly SpinBox _neutralOverrideSpin;
    private readonly CheckBox _blendOverrideCheck;
    private readonly SpinBox _blendOverrideSpin;
    private readonly CheckButton _mirrorToggle;
    private readonly OptionButton _motionModeOption;

    private readonly VBoxContainer _linkSection;
    private readonly Label _linkStatusLabel;
    private readonly OptionButton _bridgeModeOption;
    private readonly SpinBox _maxHopsSpin;
    private readonly SpinBox _seedSpin;
    private readonly Button _rerollSeedButton;
    private readonly CheckBox _softOverrideCheck;
    private readonly Button _expandBridgeButton;

    private bool _suppressEvents;

    public NodeInspectorPanel(CoreAnimationLibrary library, AnimationGraphController controller)
    {
        _library = library ?? throw new ArgumentNullException(nameof(library));
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));

        CustomMinimumSize = new Vector2(275, 0);
        SizeFlagsVertical = SizeFlags.ExpandFill;

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        AddChild(scroll);

        var rootVBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(rootVBox);

        rootVBox.AddChild(new Label
        {
            Text = "Node & Transition Inspector",
            Modulate = new Color(0.92f, 0.96f, 1.0f)
        });

        _emptyLabel = new Label
        {
            Text = "Select a node in the Scene Flow Graph to edit its parameters and outgoing link.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = new Color(0.70f, 0.76f, 0.82f)
        };
        rootVBox.AddChild(_emptyLabel);

        _contentBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rootVBox.AddChild(_contentBox);

        _nodeTitleLabel = new Label { Modulate = new Color(0.58f, 0.88f, 0.98f) };
        _contentBox.AddChild(_nodeTitleLabel);

        _nodeMetaLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = new Color(0.72f, 0.78f, 0.84f)
        };
        _contentBox.AddChild(_nodeMetaLabel);

        var actionsRow = new HBoxContainer();
        _contentBox.AddChild(actionsRow);

        _setEntryButton = new Button { Text = "Set Entry", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _setEntryButton.Pressed += () =>
        {
            if (_controller.SelectedNodeId is string id)
                _controller.SetEntryNode(id);
        };
        actionsRow.AddChild(_setEntryButton);

        _deleteNodeButton = new Button { Text = "Delete", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _deleteNodeButton.Pressed += () =>
        {
            if (_controller.SelectedNodeId is string id)
                _controller.RemoveNode(id);
        };
        actionsRow.AddChild(_deleteNodeButton);

        _contentBox.AddChild(new HSeparator());

        // Speed
        _speedSpin = new SpinBox { MinValue = 0.1, MaxValue = 4.0, Step = 0.05, Value = 1.0, Suffix = "x" };
        _speedSpin.ValueChanged += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(MakeLabeledRow("Speed", _speedSpin));

        // Timing mode (Loop count vs Duration)
        _timingModeOption = new OptionButton();
        _timingModeOption.AddItem("Loop Count", 0);
        _timingModeOption.AddItem("Fixed Duration (s)", 1);
        _timingModeOption.ItemSelected += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(MakeLabeledRow("Timing", _timingModeOption));

        _loopCountSpin = new SpinBox { MinValue = 1, MaxValue = 20, Step = 1, Value = 1 };
        _loopCountSpin.ValueChanged += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(MakeLabeledRow("Loops", _loopCountSpin));

        _durationSpin = new SpinBox { MinValue = 0.1, MaxValue = 30.0, Step = 0.1, Value = 1.5, Suffix = "s" };
        _durationSpin.ValueChanged += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(MakeLabeledRow("Duration", _durationSpin));

        // Neutral Point Override
        _neutralOverrideCheck = new CheckBox { Text = "Override Neutral Point" };
        _neutralOverrideCheck.Toggled += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(_neutralOverrideCheck);

        _neutralOverrideSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 0.0 };
        _neutralOverrideSpin.ValueChanged += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(MakeLabeledRow("Neutral Pt", _neutralOverrideSpin));

        // Blend Seconds Override
        _blendOverrideCheck = new CheckBox { Text = "Override Blend (s)" };
        _blendOverrideCheck.Toggled += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(_blendOverrideCheck);

        _blendOverrideSpin = new SpinBox { MinValue = 0.0, MaxValue = 2.0, Step = 0.05, Value = 0.15, Suffix = "s" };
        _blendOverrideSpin.ValueChanged += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(MakeLabeledRow("Blend", _blendOverrideSpin));

        // Mirror
        _mirrorToggle = new CheckButton { Text = "Mirror Left / Right" };
        _mirrorToggle.Toggled += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(_mirrorToggle);

        // Motion Mode
        _motionModeOption = new OptionButton();
        _motionModeOption.AddItem("Animation Default", 0);
        _motionModeOption.AddItem("Root Motion", 1);
        _motionModeOption.AddItem("In Place", 2);
        _motionModeOption.ItemSelected += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(MakeLabeledRow("Motion", _motionModeOption));

        // Outgoing Link / Smart Bridge Section
        _linkSection = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _contentBox.AddChild(_linkSection);
        _linkSection.AddChild(new HSeparator());
        _linkSection.AddChild(new Label
        {
            Text = "Outgoing Transition & Auto-Bridge",
            Modulate = new Color(0.95f, 0.84f, 0.52f)
        });

        _linkStatusLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = new Color(0.84f, 0.88f, 0.92f)
        };
        _linkSection.AddChild(_linkStatusLabel);

        _bridgeModeOption = new OptionButton();
        _bridgeModeOption.AddItem("Shortest Path", 0);
        _bridgeModeOption.AddItem("Random Bridge", 1);
        _bridgeModeOption.ItemSelected += _ => ApplyLinkSettingsFromUi();
        _linkSection.AddChild(MakeLabeledRow("Bridge Mode", _bridgeModeOption));

        _maxHopsSpin = new SpinBox { MinValue = 0, MaxValue = 6, Step = 1, Value = AutoConnectOptions.DefaultMaxHops };
        _maxHopsSpin.ValueChanged += _ => ApplyLinkSettingsFromUi();
        _linkSection.AddChild(MakeLabeledRow("Max Hops", _maxHopsSpin));

        var seedRow = new HBoxContainer();
        _seedSpin = new SpinBox { MinValue = 0, MaxValue = 9999, Step = 1, Value = 0, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _seedSpin.ValueChanged += _ => ApplyLinkSettingsFromUi();
        _rerollSeedButton = new Button { Text = "Reroll" };
        _rerollSeedButton.Pressed += () =>
        {
            _seedSpin.Value = ((int)_seedSpin.Value + 1) % 10000;
        };
        seedRow.AddChild(_seedSpin);
        seedRow.AddChild(_rerollSeedButton);
        _linkSection.AddChild(MakeLabeledRow("Seed", seedRow));

        _softOverrideCheck = new CheckBox { Text = "Allow Soft Override (skip bridge)" };
        _softOverrideCheck.Toggled += _ => ApplyLinkSettingsFromUi();
        _linkSection.AddChild(_softOverrideCheck);

        _expandBridgeButton = new Button { Text = "Expand Bridge into Nodes" };
        _expandBridgeButton.Pressed += OnExpandBridgePressed;
        _linkSection.AddChild(_expandBridgeButton);

        _controller.SelectionChanged += _ => Refresh();
        _controller.TrackCompiled += _ => Refresh();

        Refresh();
    }

    public void Refresh()
    {
        _suppressEvents = true;
        try
        {
            if (_controller.SelectedNodeId is not string nodeId ||
                !_controller.Graph.Nodes.TryGetValue(nodeId, out var node))
            {
                _emptyLabel.Visible = true;
                _contentBox.Visible = false;
                return;
            }

            _emptyLabel.Visible = false;
            _contentBox.Visible = true;

            _library.TryGetAnimation(node.AnimationId, out var anim);
            var isEntry = string.Equals(_controller.Graph.EntryNodeId, node.NodeId, StringComparison.Ordinal);

            _nodeTitleLabel.Text = anim?.EffectiveDisplayName ?? node.Label ?? node.AnimationId;
            var neutralSummary = anim is null
                ? "-"
                : string.Join(", ", anim.NeutralPoints.Select(p => p.ToString("0.00")));
            _nodeMetaLabel.Text =
                $"ID: {node.AnimationId}\n" +
                $"Group: {anim?.GroupId ?? "?"} | Neutral Pts: [{neutralSummary}]";

            _setEntryButton.Disabled = isEntry;
            _setEntryButton.Text = isEntry ? "Entry Node" : "Set Entry";

            var p = node.Parameters;
            _speedSpin.Value = p.Speed;

            var useDuration = p.DurationSeconds.HasValue;
            _timingModeOption.Selected = useDuration ? 1 : 0;
            _loopCountSpin.Value = p.LoopCount ?? 1;
            _loopCountSpin.Editable = !useDuration;
            _durationSpin.Value = p.DurationSeconds ?? (anim?.Main.DurationSeconds ?? 1.5f);
            _durationSpin.Editable = useDuration;

            _neutralOverrideCheck.ButtonPressed = p.NeutralPointOverride.HasValue;
            _neutralOverrideSpin.Value = p.NeutralPointOverride ?? (anim?.NeutralPoints.FirstOrDefault() ?? 0f);
            _neutralOverrideSpin.Editable = p.NeutralPointOverride.HasValue;

            _blendOverrideCheck.ButtonPressed = p.BlendSecondsOverride.HasValue;
            _blendOverrideSpin.Value = p.BlendSecondsOverride ?? (anim?.DefaultBlendSeconds ?? 0.15f);
            _blendOverrideSpin.Editable = p.BlendSecondsOverride.HasValue;

            _mirrorToggle.ButtonPressed = p.Mirror;

            _motionModeOption.Selected = p.MotionModeOverride switch
            {
                MotionMode.RootMotion => 1,
                MotionMode.InPlace => 2,
                _ => 0
            };

            RefreshLinkSection(node);
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private void RefreshLinkSection(SceneFlowNode node)
    {
        var outgoing = _controller.Graph.GetOutgoingLinks(node.NodeId);
        if (outgoing.Count == 0)
        {
            _linkSection.Visible = false;
            return;
        }

        _linkSection.Visible = true;
        var link = outgoing[0];
        var cfg = link.BridgeConfig ?? new SmartBridgeConfig();

        var resolvedBridge = _controller.LastCompiledTrack?.ResolvedBridges
            .FirstOrDefault(b => string.Equals(b.LinkId, link.LinkId, StringComparison.Ordinal));

        if (resolvedBridge is not null)
        {
            var names = resolvedBridge.IntermediateAnimationIds
                .Select(id => _library.TryGetAnimation(id, out var a) && a is not null ? a.EffectiveDisplayName : id);
            _linkStatusLabel.Text = $"Auto-Bridged via: {string.Join(" -> ", names)}";
            _expandBridgeButton.Disabled = false;
        }
        else if (link.AllowSoftOverride)
        {
            _linkStatusLabel.Text = "Soft Override active (forced direct transition).";
            _expandBridgeButton.Disabled = true;
        }
        else
        {
            _linkStatusLabel.Text = "Direct compatible transition (no bridge needed).";
            _expandBridgeButton.Disabled = true;
        }

        _bridgeModeOption.Selected = cfg.Mode == AutoConnectMode.RandomBridge ? 1 : 0;
        _maxHopsSpin.Value = cfg.MaxHops;
        _seedSpin.Value = cfg.Seed;
        _seedSpin.Editable = cfg.Mode == AutoConnectMode.RandomBridge;
        _rerollSeedButton.Disabled = cfg.Mode != AutoConnectMode.RandomBridge;
        _softOverrideCheck.ButtonPressed = link.AllowSoftOverride;
    }

    private void ApplyNodeParametersFromUi()
    {
        if (_suppressEvents || _controller.SelectedNodeId is not string nodeId)
            return;

        if (!_controller.Graph.Nodes.TryGetValue(nodeId, out var node))
            return;

        var useDuration = _timingModeOption.Selected == 1;
        MotionMode? motionOverride = _motionModeOption.Selected switch
        {
            1 => MotionMode.RootMotion,
            2 => MotionMode.InPlace,
            _ => null
        };

        var updated = new NodeParameters
        {
            Speed = (float)_speedSpin.Value,
            LoopCount = useDuration ? null : (int)_loopCountSpin.Value,
            DurationSeconds = useDuration ? (float)_durationSpin.Value : null,
            NeutralPointOverride = _neutralOverrideCheck.ButtonPressed ? (float)_neutralOverrideSpin.Value : null,
            BlendSecondsOverride = _blendOverrideCheck.ButtonPressed ? (float)_blendOverrideSpin.Value : null,
            Mirror = _mirrorToggle.ButtonPressed,
            MotionModeOverride = motionOverride
        };

        _controller.UpdateNodeParameters(nodeId, updated);
    }

    private void ApplyLinkSettingsFromUi()
    {
        if (_suppressEvents || _controller.SelectedNodeId is not string nodeId)
            return;

        var outgoing = _controller.Graph.GetOutgoingLinks(nodeId);
        if (outgoing.Count == 0)
            return;

        var link = outgoing[0];
        var existingCfg = link.BridgeConfig ?? new SmartBridgeConfig();
        var updatedCfg = existingCfg with
        {
            Mode = _bridgeModeOption.Selected == 1 ? AutoConnectMode.RandomBridge : AutoConnectMode.ShortestPath,
            MaxHops = (int)_maxHopsSpin.Value,
            Seed = (int)_seedSpin.Value
        };

        var updatedLink = link with
        {
            AllowSoftOverride = _softOverrideCheck.ButtonPressed,
            BridgeConfig = updatedCfg
        };

        _controller.UpdateLink(updatedLink);
    }

    private void OnExpandBridgePressed()
    {
        if (_controller.SelectedNodeId is not string nodeId)
            return;

        var outgoing = _controller.Graph.GetOutgoingLinks(nodeId);
        if (outgoing.Count > 0)
            _controller.ExpandResolvedBridge(outgoing[0].LinkId);
    }

    private static HBoxContainer MakeLabeledRow(string labelText, Control editor)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var label = new Label
        {
            Text = labelText,
            CustomMinimumSize = new Vector2(88, 0)
        };
        editor.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(label);
        row.AddChild(editor);
        return row;
    }
}
