using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.Core.Animations;
using ModularRender.Core.Graph;
using ModularRender.Core.Interactions;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;
using CoreAnimationLibrary = ModularRender.Core.Packs.AnimationLibrary;

namespace ModularRender.App.UI;

/// <summary>
/// Inspector panel for editing the selected <see cref="SceneFlowNode"/>'s built-in parameters,
/// auto-generated creator-defined custom parameters (<c>float</c>, <c>bool</c>, <c>enum</c>),
/// and outgoing smart-bridge link settings (mode, max hops, seed reroll, required/excluded tags,
/// link blend override, soft override, and expand into nodes).
/// All edits execute through <see cref="AnimationGraphController"/> for full Undo/Redo support.
/// </summary>
public sealed partial class NodeInspectorPanel : PanelContainer
{
    private readonly CoreAnimationLibrary _library;
    private readonly AnimationGraphController _controller;

    private readonly VBoxContainer _contentBox;
    private readonly Label _playbackLockBanner;
    private readonly PlaybackLockUiHelper _playbackLock = new();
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
    private readonly OptionButton _travelDirectionOption;
    private readonly SpinBox _travelPitchSpin;
    private readonly SpinBox _travelYawOffsetSpin;
    private readonly CheckBox _alignPitchToTravelCheck;

    // Prop Interaction Anchor section
    private readonly OptionButton _propAnchorOption;
    private readonly CheckBox _propAlignYawCheck;
    private readonly CheckBox _propContactIkCheck;
    private readonly List<(string PropId, string AnchorId)?> _propAnchorEntries = [];
    private SceneProject? _project;

    // Auto-generated Creator-Defined Custom Parameters section
    private readonly VBoxContainer _customParamsSection;
    private readonly VBoxContainer _customParamsControlsBox;
    private readonly Button _resetCustomParamsButton;
    private readonly List<CustomParamEditorBinding> _customEditors = [];
    private string? _boundCustomSchemaAnimationId;

    // Outgoing Link / Smart Bridge Section
    private readonly VBoxContainer _linkSection;
    private readonly Label _linkStatusLabel;
    private readonly CheckBox _linkBlendOverrideCheck;
    private readonly SpinBox _linkBlendOverrideSpin;
    private readonly OptionButton _bridgeModeOption;
    private readonly SpinBox _maxHopsSpin;
    private readonly SpinBox _seedSpin;
    private readonly Button _rerollSeedButton;
    private readonly LineEdit _requiredTagsEdit;
    private readonly LineEdit _excludedTagsEdit;
    private readonly CheckBox _allowStanceOnlyCheck;
    private readonly CheckBox _softOverrideCheck;
    private readonly Button _expandBridgeButton;

    private bool _suppressEvents;

    public NodeInspectorPanel(CoreAnimationLibrary library, AnimationGraphController controller)
    {
        _library = library ?? throw new ArgumentNullException(nameof(library));
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));

        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
            FollowFocus = false
        };
        AddChild(scroll);

        var rootVBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(rootVBox);

        rootVBox.AddChild(new Label
        {
            Text = Loc.T("inspector.title")
        });

        _playbackLockBanner = PlaybackLockUiHelper.CreateLockBanner("Playback running — pause to edit nodes");
        rootVBox.AddChild(_playbackLockBanner);

        _emptyLabel = new Label
        {
            Text = Loc.T("inspector.empty"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        };
        rootVBox.AddChild(_emptyLabel);

        _contentBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rootVBox.AddChild(_contentBox);

        _nodeTitleLabel = new Label { ThemeTypeVariation = WorkspaceThemeVariations.AccentLabel };
        _contentBox.AddChild(_nodeTitleLabel);

        _nodeMetaLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        _contentBox.AddChild(_nodeMetaLabel);

        var actionsRow = new HBoxContainer();
        _contentBox.AddChild(actionsRow);

        _setEntryButton = new Button { Text = Loc.T("inspector.set_entry"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _setEntryButton.Pressed += () =>
        {
            if (_controller.SelectedNodeId is string id)
                _controller.SetEntryNode(id);
        };
        actionsRow.AddChild(_setEntryButton);

        _deleteNodeButton = new Button { Text = Loc.T("inspector.delete_node"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _deleteNodeButton.Pressed += () =>
        {
            if (_controller.SelectedNodeId is string id)
                _controller.RemoveNode(id);
        };
        actionsRow.AddChild(_deleteNodeButton);

        _contentBox.AddChild(new HSeparator());

        // Speed
        _speedSpin = new SpinBox { MinValue = 0.1, MaxValue = 4.0, Step = 0.05, Value = 1.0, Format = "%s x" };
        _speedSpin.ValueChanged += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(MakeLabeledRow(Loc.T("inspector.speed"), _speedSpin));

        // Timing mode (Loop count vs Duration)
        _timingModeOption = new OptionButton();
        _timingModeOption.AddItem(Loc.T("inspector.loop_count"), 0);
        _timingModeOption.AddItem(Loc.T("inspector.duration"), 1);
        _timingModeOption.ItemSelected += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(MakeLabeledRow(Loc.T("inspector.timing_mode"), _timingModeOption));

        _loopCountSpin = new SpinBox { MinValue = 1, MaxValue = 20, Step = 1, Value = 1 };
        _loopCountSpin.ValueChanged += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(MakeLabeledRow(Loc.T("inspector.loop_count"), _loopCountSpin));

        _durationSpin = new SpinBox { MinValue = 0.1, MaxValue = 30.0, Step = 0.1, Value = 1.5, Format = "%s s" };
        _durationSpin.ValueChanged += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(MakeLabeledRow(Loc.T("inspector.duration"), _durationSpin));

        // Neutral Point Override
        _neutralOverrideCheck = new CheckBox { Text = Loc.T("inspector.neutral_override") };
        _neutralOverrideCheck.Toggled += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(_neutralOverrideCheck);

        _neutralOverrideSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 0.0 };
        _neutralOverrideSpin.ValueChanged += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(MakeLabeledRow("Neutral Pt", _neutralOverrideSpin));

        // Blend Seconds Override
        _blendOverrideCheck = new CheckBox { Text = Loc.T("inspector.blend_override") };
        _blendOverrideCheck.Toggled += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(_blendOverrideCheck);

        _blendOverrideSpin = new SpinBox { MinValue = 0.0, MaxValue = 2.0, Step = 0.05, Value = 0.15, Format = "%s s" };
        _blendOverrideSpin.ValueChanged += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(MakeLabeledRow("Blend", _blendOverrideSpin));

        // Mirror
        _mirrorToggle = new CheckButton { Text = Loc.T("inspector.mirror") };
        _mirrorToggle.Toggled += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(_mirrorToggle);

        // Motion Mode
        _motionModeOption = new OptionButton();
        _motionModeOption.AddItem(Loc.T("inspector.motion_default"), 0);
        _motionModeOption.AddItem(Loc.T("inspector.motion_root"), 1);
        _motionModeOption.AddItem(Loc.T("inspector.motion_in_place"), 2);
        _motionModeOption.ItemSelected += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(MakeLabeledRow(Loc.T("inspector.motion_mode"), _motionModeOption));

        // Directional Locomotion (Up / Down / Slopes / Heading Offset)
        _travelDirectionOption = new OptionButton
        {
            TooltipText = Loc.T("inspector.travel_direction_tooltip")
        };
        _travelDirectionOption.AddItem(Loc.T("inspector.travel_dir_forward"), (int)LocomotionTravelDirection.Forward);
        _travelDirectionOption.AddItem(Loc.T("inspector.travel_dir_up_slope"), (int)LocomotionTravelDirection.UpSlope);
        _travelDirectionOption.AddItem(Loc.T("inspector.travel_dir_down_slope"), (int)LocomotionTravelDirection.DownSlope);
        _travelDirectionOption.AddItem(Loc.T("inspector.travel_dir_straight_up"), (int)LocomotionTravelDirection.StraightUp);
        _travelDirectionOption.AddItem(Loc.T("inspector.travel_dir_straight_down"), (int)LocomotionTravelDirection.StraightDown);
        _travelDirectionOption.AddItem(Loc.T("inspector.travel_dir_backward"), (int)LocomotionTravelDirection.Backward);
        _travelDirectionOption.AddItem(Loc.T("inspector.travel_dir_custom"), (int)LocomotionTravelDirection.CustomSlope);
        _travelDirectionOption.ItemSelected += _ => ApplyNodeParametersFromUi(resetTravelPitchOverride: true);
        _contentBox.AddChild(MakeLabeledRow(Loc.T("inspector.travel_direction"), _travelDirectionOption));

        _travelPitchSpin = new SpinBox
        {
            MinValue = -90.0,
            MaxValue = 90.0,
            Step = 5.0,
            Value = 0.0,
            Format = "%s°",
            TooltipText = Loc.T("inspector.travel_pitch_tooltip")
        };
        _travelPitchSpin.ValueChanged += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(MakeLabeledRow(Loc.T("inspector.travel_pitch"), _travelPitchSpin));

        _travelYawOffsetSpin = new SpinBox
        {
            MinValue = -180.0,
            MaxValue = 180.0,
            Step = 15.0,
            Value = 0.0,
            Format = "%s°",
            TooltipText = Loc.T("inspector.travel_yaw_offset_tooltip")
        };
        _travelYawOffsetSpin.ValueChanged += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(MakeLabeledRow(Loc.T("inspector.travel_yaw_offset"), _travelYawOffsetSpin));

        _alignPitchToTravelCheck = new CheckBox
        {
            Text = Loc.T("inspector.align_pitch_to_travel"),
            TooltipText = Loc.T("inspector.align_pitch_to_travel_tooltip")
        };
        _alignPitchToTravelCheck.Toggled += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(_alignPitchToTravelCheck);

        // Prop Interaction Anchor ("Walk to Chair & Sit" steering + Contact IK)
        _contentBox.AddChild(new HSeparator());
        _contentBox.AddChild(new Label
        {
            Text = Loc.T("inspector.prop_anchor_section"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _propAnchorOption = new OptionButton();
        _propAnchorOption.ItemSelected += _ => ApplyNodeParametersFromUi();
        _contentBox.AddChild(MakeLabeledRow(Loc.T("inspector.prop_anchor_target"), _propAnchorOption));

        var propFlagsRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _propAlignYawCheck = new CheckBox
        {
            Text = Loc.T("inspector.prop_align_yaw"),
            ButtonPressed = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _propAlignYawCheck.Toggled += _ => ApplyNodeParametersFromUi();
        _propContactIkCheck = new CheckBox
        {
            Text = Loc.T("inspector.prop_contact_ik"),
            ButtonPressed = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _propContactIkCheck.Toggled += _ => ApplyNodeParametersFromUi();
        propFlagsRow.AddChild(_propAlignYawCheck);
        propFlagsRow.AddChild(_propContactIkCheck);
        _contentBox.AddChild(propFlagsRow);

        // Auto-generated Creator-Defined Custom Parameters
        _customParamsSection = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _contentBox.AddChild(_customParamsSection);
        _customParamsSection.AddChild(new HSeparator());

        var customHeaderRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        customHeaderRow.AddChild(new Label
        {
            Text = Loc.T("inspector.custom_params_title"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.SuccessLabel
        });
        _resetCustomParamsButton = new Button
        {
            Text = Loc.T("inspector.reset_defaults"),
            TooltipText = Loc.T("inspector.reset_defaults_tooltip")
        };
        _resetCustomParamsButton.Pressed += OnResetCustomParametersPressed;
        customHeaderRow.AddChild(_resetCustomParamsButton);
        _customParamsSection.AddChild(customHeaderRow);

        _customParamsControlsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _customParamsSection.AddChild(_customParamsControlsBox);

        // Outgoing Link / Smart Bridge Section
        _linkSection = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _contentBox.AddChild(_linkSection);
        _linkSection.AddChild(new HSeparator());
        _linkSection.AddChild(new Label
        {
            Text = Loc.T("inspector.outgoing_link_title"),
            ThemeTypeVariation = WorkspaceThemeVariations.WarningLabel
        });

        _linkStatusLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        _linkSection.AddChild(_linkStatusLabel);

        _linkBlendOverrideCheck = new CheckBox { Text = Loc.T("inspector.override_link_blend") };
        _linkBlendOverrideCheck.Toggled += _ => ApplyLinkSettingsFromUi();
        _linkSection.AddChild(_linkBlendOverrideCheck);

        _linkBlendOverrideSpin = new SpinBox { MinValue = 0.0, MaxValue = 2.0, Step = 0.05, Value = 0.15, Format = "%s s" };
        _linkBlendOverrideSpin.ValueChanged += _ => ApplyLinkSettingsFromUi();
        _linkSection.AddChild(MakeLabeledRow(Loc.T("inspector.link_blend"), _linkBlendOverrideSpin));

        _bridgeModeOption = new OptionButton();
        _bridgeModeOption.AddItem(Loc.T("inspector.bridge_shortest"), 0);
        _bridgeModeOption.AddItem(Loc.T("inspector.bridge_random"), 1);
        _bridgeModeOption.ItemSelected += _ => ApplyLinkSettingsFromUi();
        _linkSection.AddChild(MakeLabeledRow(Loc.T("inspector.bridge_mode"), _bridgeModeOption));

        _maxHopsSpin = new SpinBox { MinValue = 0, MaxValue = 6, Step = 1, Value = AutoConnectOptions.DefaultMaxHops };
        _maxHopsSpin.ValueChanged += _ => ApplyLinkSettingsFromUi();
        _linkSection.AddChild(MakeLabeledRow(Loc.T("inspector.max_hops"), _maxHopsSpin));

        var seedRow = new HBoxContainer();
        _seedSpin = new SpinBox { MinValue = 0, MaxValue = 9999, Step = 1, Value = 0, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _seedSpin.ValueChanged += _ => ApplyLinkSettingsFromUi();
        _rerollSeedButton = new Button { Text = Loc.T("inspector.reroll_seed") };
        _rerollSeedButton.Pressed += () =>
        {
            _seedSpin.Value = ((int)_seedSpin.Value + 1) % 10000;
        };
        seedRow.AddChild(_seedSpin);
        seedRow.AddChild(_rerollSeedButton);
        _linkSection.AddChild(MakeLabeledRow(Loc.T("inspector.bridge_seed"), seedRow));

        _requiredTagsEdit = new LineEdit
        {
            PlaceholderText = Loc.T("inspector.required_tags_placeholder"),
            TooltipText = Loc.T("inspector.required_tags_tooltip")
        };
        _requiredTagsEdit.TextSubmitted += _ => ApplyLinkSettingsFromUi();
        _requiredTagsEdit.FocusExited += ApplyLinkSettingsFromUi;
        _linkSection.AddChild(MakeLabeledRow(Loc.T("inspector.required_tags"), _requiredTagsEdit));

        _excludedTagsEdit = new LineEdit
        {
            PlaceholderText = Loc.T("inspector.excluded_tags_placeholder"),
            TooltipText = Loc.T("inspector.excluded_tags_tooltip")
        };
        _excludedTagsEdit.TextSubmitted += _ => ApplyLinkSettingsFromUi();
        _excludedTagsEdit.FocusExited += ApplyLinkSettingsFromUi;
        _linkSection.AddChild(MakeLabeledRow(Loc.T("inspector.excluded_tags"), _excludedTagsEdit));

        _allowStanceOnlyCheck = new CheckBox
        {
            Text = Loc.T("inspector.allow_stance_only"),
            ButtonPressed = true
        };
        _allowStanceOnlyCheck.Toggled += _ => ApplyLinkSettingsFromUi();
        _linkSection.AddChild(_allowStanceOnlyCheck);

        _softOverrideCheck = new CheckBox { Text = Loc.T("inspector.soft_override") };
        _softOverrideCheck.Toggled += _ => ApplyLinkSettingsFromUi();
        _linkSection.AddChild(_softOverrideCheck);

        _expandBridgeButton = new Button { Text = Loc.T("inspector.expand_bridge") };
        _expandBridgeButton.Pressed += OnExpandBridgePressed;
        _linkSection.AddChild(_expandBridgeButton);

        _controller.SelectionChanged += _ => Refresh();
        _controller.TrackCompiled += _ => Refresh();

        WorkspaceDockHost.ApplyResponsiveSizing(rootVBox);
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
            var tagsSummary = anim is { Tags.Count: > 0 } ? string.Join(", ", anim.Tags) : "none";
            var effectiveMask = anim is null
                ? BodyPartMask.FullBody
                : (node.Parameters.Mirror ? BodyPartMaskUtility.Mirror(anim.AffectedBodyParts) : anim.AffectedBodyParts);
            var bodyPartsLine = Loc.Format("inspector.body_parts", BodyPartMaskUtility.FormatDisplay(effectiveMask));
            var inheritsLine = string.Empty;
            if (anim is { HasBaseAnimation: true })
            {
                var baseId = anim.ResolvedInheritanceChain.Count > 0
                    ? anim.ResolvedInheritanceChain[0]
                    : anim.InheritsFrom!;
                var baseLabel = _library.TryGetAnimation(baseId, out var baseAnim) && baseAnim is not null
                    ? baseAnim.EffectiveDisplayName
                    : baseId;
                inheritsLine = anim.ClipOverrides.Count > 0
                    ? "\n" + Loc.Format("inspector.inherits_from_overrides", baseLabel, anim.ClipOverrides.Count)
                    : "\n" + Loc.Format("inspector.inherits_from", baseLabel);
            }

            _nodeMetaLabel.Text =
                $"ID: {node.AnimationId}\n" +
                $"Group: {anim?.GroupId ?? "?"} | Neutral: [{neutralSummary}]\n" +
                $"{bodyPartsLine}{inheritsLine}\n" +
                $"Tags: {tagsSummary}";

            _setEntryButton.Disabled = isEntry;
            _setEntryButton.Text = isEntry ? "Entry Node" : "Set Entry";

            var p = node.Parameters;
            _speedSpin.Value = p.Speed;

            var useDuration = p.DurationSeconds.HasValue;
            _timingModeOption.Selected = useDuration ? 1 : 0;
            _loopCountSpin.Value = p.LoopCount ?? 1;
            _loopCountSpin.Editable = !useDuration;
            _durationSpin.Value = p.DurationSeconds ?? (anim?.Main?.DurationSeconds ?? 1.5f);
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

            var effectiveMotionMode = p.MotionModeOverride ?? anim?.MotionMode ?? MotionMode.RootMotion;
            var isRootMotion = effectiveMotionMode == MotionMode.RootMotion;
            var dirIdx = _travelDirectionOption.GetItemIndex((int)p.TravelDirection);
            _travelDirectionOption.Selected = dirIdx >= 0 ? dirIdx : 0;
            _travelDirectionOption.Disabled = !isRootMotion;

            var (effectivePitch, _) = LocomotionTravelHelper.ResolveEffectiveAngles(
                p.TravelDirection,
                p.TravelPitchDegrees,
                p.TravelYawOffsetDegrees);
            var isPureVertical = p.TravelDirection is LocomotionTravelDirection.StraightUp or LocomotionTravelDirection.StraightDown;
            _travelPitchSpin.Value = effectivePitch;
            _travelPitchSpin.Editable = isRootMotion && !isPureVertical;
            _travelYawOffsetSpin.Value = p.TravelYawOffsetDegrees ?? 0f;
            _travelYawOffsetSpin.Editable = isRootMotion && !isPureVertical;
            _alignPitchToTravelCheck.ButtonPressed = p.AlignPitchToTravel;
            _alignPitchToTravelCheck.Disabled = !isRootMotion;

            RefreshPropAnchorControls(p.PropAnchorTarget);
            RefreshCustomParametersSection(anim, p);
            RefreshLinkSection(node);
        }
        finally
        {
            _suppressEvents = false;
            _playbackLock.ReapplyIfLocked(_contentBox);
        }
    }

    public void SetPlaybackEditLocked(bool locked)
    {
        _playbackLock.SetLocked(_contentBox, _playbackLockBanner, locked);
    }

    public void BindProject(SceneProject? project)
    {
        _project = project;
        Refresh();
    }

    private void RefreshPropAnchorControls(PropAnchorTarget? currentTarget)
    {
        _propAnchorOption.Clear();
        _propAnchorEntries.Clear();

        _propAnchorOption.AddItem(Loc.T("inspector.prop_anchor_none"));
        _propAnchorEntries.Add(null);

        var selectedIdx = 0;
        if (_project is not null)
        {
            foreach (var prop in _project.Props)
            {
                foreach (var anchor in prop.Anchors)
                {
                    var idx = _propAnchorEntries.Count;
                    _propAnchorOption.AddItem($"{prop.DisplayName}: {anchor.Label}");
                    _propAnchorEntries.Add((prop.PropId, anchor.AnchorId));
                    if (currentTarget is not null &&
                        string.Equals(currentTarget.PropId, prop.PropId, StringComparison.Ordinal) &&
                        string.Equals(currentTarget.AnchorId, anchor.AnchorId, StringComparison.Ordinal))
                    {
                        selectedIdx = idx;
                    }
                }
            }
        }

        _propAnchorOption.Selected = selectedIdx;
        var hasTarget = selectedIdx > 0;
        _propAlignYawCheck.ButtonPressed = currentTarget?.AlignYaw ?? true;
        _propContactIkCheck.ButtonPressed = currentTarget?.EnableContactIk ?? true;
        _propAlignYawCheck.Disabled = !hasTarget;
        _propContactIkCheck.Disabled = !hasTarget;
    }

    private void RefreshCustomParametersSection(ModularAnimation? anim, NodeParameters p)
    {
        if (anim is null || anim.Parameters.Count == 0)
        {
            _customParamsSection.Visible = false;
            _boundCustomSchemaAnimationId = null;
            return;
        }

        _customParamsSection.Visible = true;

        // Rebuild widget structure only when the selected node's animation schema changes,
        // preserving active slider/SpinBox focus during live dragging!
        if (!string.Equals(_boundCustomSchemaAnimationId, anim.Id, StringComparison.Ordinal))
        {
            RebuildCustomParameterEditors(anim);
            _boundCustomSchemaAnimationId = anim.Id;
        }

        var hasAnyOverride = false;
        foreach (var binding in _customEditors)
        {
            var def = binding.Definition;
            var effective = p.CustomParameters is not null && p.CustomParameters.TryGetValue(def.Name, out var stored)
                ? stored
                : def.GetDefaultValue();

            if (effective != def.GetDefaultValue())
                hasAnyOverride = true;

            switch (def.Type)
            {
                case AnimationParameterType.Float:
                    if (binding.FloatSlider is not null)
                        binding.FloatSlider.Value = effective.FloatValue;
                    if (binding.FloatSpin is not null)
                        binding.FloatSpin.Value = effective.FloatValue;
                    break;

                case AnimationParameterType.Bool:
                    if (binding.BoolToggle is not null)
                        binding.BoolToggle.ButtonPressed = effective.BoolValue;
                    break;

                case AnimationParameterType.Enum:
                    if (binding.EnumOption is not null && def.Options is not null)
                    {
                        var optIdx = -1;
                        for (var i = 0; i < def.Options.Count; i++)
                        {
                            if (string.Equals(def.Options[i], effective.EnumValue, StringComparison.Ordinal))
                            {
                                optIdx = i;
                                break;
                            }
                        }

                        binding.EnumOption.Selected = Math.Max(0, optIdx);
                    }

                    break;
            }
        }

        _resetCustomParamsButton.Disabled = !hasAnyOverride;
    }

    private void RebuildCustomParameterEditors(ModularAnimation anim)
    {
        foreach (var child in _customParamsControlsBox.GetChildren())
        {
            _customParamsControlsBox.RemoveChild(child);
            child.QueueFree();
        }

        _customEditors.Clear();

        foreach (var def in anim.Parameters)
        {
            switch (def.Type)
            {
                case AnimationParameterType.Float:
                {
                    var slider = new HSlider
                    {
                        MinValue = def.EffectiveMin,
                        MaxValue = def.EffectiveMax,
                        Step = def.EffectiveStep,
                        SizeFlagsHorizontal = SizeFlags.ExpandFill,
                        SizeFlagsVertical = SizeFlags.ShrinkCenter,
                        CustomMinimumSize = new Vector2(65, 0),
                        TooltipText = def.Description ?? string.Empty
                    };
                    var spin = new SpinBox
                    {
                        MinValue = def.EffectiveMin,
                        MaxValue = def.EffectiveMax,
                        Step = def.EffectiveStep,
                        CustomMinimumSize = new Vector2(72, 0),
                        TooltipText = def.Description ?? string.Empty
                    };

                    slider.ValueChanged += val =>
                    {
                        if (_suppressEvents)
                            return;

                        _suppressEvents = true;
                        spin.Value = val;
                        _suppressEvents = false;
                        ApplyNodeParametersFromUi();
                    };
                    spin.ValueChanged += val =>
                    {
                        if (_suppressEvents)
                            return;

                        _suppressEvents = true;
                        slider.Value = val;
                        _suppressEvents = false;
                        ApplyNodeParametersFromUi();
                    };

                    var pair = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                    pair.AddChild(slider);
                    pair.AddChild(spin);
                    _customParamsControlsBox.AddChild(MakeLabeledRow(def.EffectiveDisplayName, pair));
                    _customEditors.Add(new CustomParamEditorBinding(def, slider, spin, null, null));
                    break;
                }

                case AnimationParameterType.Bool:
                {
                    var toggle = new CheckButton
                    {
                        Text = def.EffectiveDisplayName,
                        TooltipText = def.Description ?? string.Empty
                    };
                    toggle.Toggled += _ => ApplyNodeParametersFromUi();
                    _customParamsControlsBox.AddChild(toggle);
                    _customEditors.Add(new CustomParamEditorBinding(def, null, null, toggle, null));
                    break;
                }

                case AnimationParameterType.Enum:
                {
                    var dropdown = new OptionButton
                    {
                        FitToLongestItem = false,
                        ClipText = true,
                        TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                        TooltipText = def.Description ?? string.Empty
                    };
                    if (def.Options is not null)
                    {
                        for (var i = 0; i < def.Options.Count; i++)
                            dropdown.AddItem(def.Options[i], i);
                    }

                    dropdown.ItemSelected += _ => ApplyNodeParametersFromUi();
                    _customParamsControlsBox.AddChild(MakeLabeledRow(def.EffectiveDisplayName, dropdown));
                    _customEditors.Add(new CustomParamEditorBinding(def, null, null, null, dropdown));
                    break;
                }
            }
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
            _linkStatusLabel.Text = Loc.Format("inspector.link_auto_bridged", string.Join(" -> ", names));
            _expandBridgeButton.Disabled = false;
        }
        else if (link.AllowSoftOverride)
        {
            _linkStatusLabel.Text = Loc.T("inspector.link_soft_override");
            _expandBridgeButton.Disabled = true;
        }
        else
        {
            _linkStatusLabel.Text = Loc.T("inspector.link_direct");
            _expandBridgeButton.Disabled = true;
        }

        _linkBlendOverrideCheck.ButtonPressed = link.BlendSecondsOverride.HasValue;
        _linkBlendOverrideSpin.Value = link.BlendSecondsOverride ?? 0.15f;
        _linkBlendOverrideSpin.Editable = link.BlendSecondsOverride.HasValue;

        _bridgeModeOption.Selected = cfg.Mode == AutoConnectMode.RandomBridge ? 1 : 0;
        _maxHopsSpin.Value = cfg.MaxHops;
        _seedSpin.Value = cfg.Seed;
        _seedSpin.Editable = cfg.Mode == AutoConnectMode.RandomBridge;
        _rerollSeedButton.Disabled = cfg.Mode != AutoConnectMode.RandomBridge;

        _requiredTagsEdit.Text = cfg.RequiredTags is { Count: > 0 } ? string.Join(", ", cfg.RequiredTags) : string.Empty;
        _excludedTagsEdit.Text = cfg.ExcludedTags is { Count: > 0 } ? string.Join(", ", cfg.ExcludedTags) : string.Empty;
        _allowStanceOnlyCheck.ButtonPressed = cfg.AllowStanceOnlyEdges;
        _softOverrideCheck.ButtonPressed = link.AllowSoftOverride;
    }

    private void ApplyNodeParametersFromUi(bool resetTravelPitchOverride = false)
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

        var travelDirId = _travelDirectionOption.GetSelectedId();
        var travelDir = Enum.IsDefined(typeof(LocomotionTravelDirection), travelDirId)
            ? (LocomotionTravelDirection)travelDirId
            : LocomotionTravelDirection.Forward;

        float? travelPitchOverride;
        float? travelYawOffsetOverride;
        if (travelDir is LocomotionTravelDirection.StraightUp or LocomotionTravelDirection.StraightDown)
        {
            travelPitchOverride = null;
            travelYawOffsetOverride = null;
        }
        else
        {
            var presetDefaultPitch = travelDir switch
            {
                LocomotionTravelDirection.UpSlope => LocomotionTravelHelper.DefaultUpSlopePitchDegrees,
                LocomotionTravelDirection.DownSlope => LocomotionTravelHelper.DefaultDownSlopePitchDegrees,
                _ => 0f
            };
            if (resetTravelPitchOverride)
            {
                travelPitchOverride = null;
            }
            else
            {
                var spinPitch = (float)_travelPitchSpin.Value;
                travelPitchOverride = MathF.Abs(spinPitch - presetDefaultPitch) < 0.05f ? null : spinPitch;
            }

            var spinYaw = (float)_travelYawOffsetSpin.Value;
            travelYawOffsetOverride = MathF.Abs(spinYaw) < 0.05f ? null : spinYaw;
        }

        var customDict = CollectCustomParametersFromUi(node.Parameters.CustomParameters);
        PropAnchorTarget? propTarget = null;
        if (_propAnchorOption.Selected > 0 && _propAnchorOption.Selected < _propAnchorEntries.Count &&
            _propAnchorEntries[_propAnchorOption.Selected] is var (propId, anchorId))
        {
            propTarget = new PropAnchorTarget
            {
                PropId = propId,
                AnchorId = anchorId,
                AlignYaw = _propAlignYawCheck.ButtonPressed,
                EnableContactIk = _propContactIkCheck.ButtonPressed
            };
        }

        var updated = new NodeParameters
        {
            Speed = (float)_speedSpin.Value,
            LoopCount = useDuration ? null : (int)_loopCountSpin.Value,
            DurationSeconds = useDuration ? (float)_durationSpin.Value : null,
            NeutralPointOverride = _neutralOverrideCheck.ButtonPressed ? (float)_neutralOverrideSpin.Value : null,
            BlendSecondsOverride = _blendOverrideCheck.ButtonPressed ? (float)_blendOverrideSpin.Value : null,
            Mirror = _mirrorToggle.ButtonPressed,
            MotionModeOverride = motionOverride,
            TravelDirection = travelDir,
            TravelPitchDegrees = travelPitchOverride,
            TravelYawOffsetDegrees = travelYawOffsetOverride,
            AlignPitchToTravel = _alignPitchToTravelCheck.ButtonPressed,
            PropAnchorTarget = propTarget,
            CustomParameters = customDict
        };

        _controller.UpdateNodeParameters(nodeId, updated);
    }

    private IReadOnlyDictionary<string, ParameterValue>? CollectCustomParametersFromUi(
        IReadOnlyDictionary<string, ParameterValue>? existing)
    {
        if (_customEditors.Count == 0)
            return existing;

        var result = new Dictionary<string, ParameterValue>(StringComparer.Ordinal);

        // Preserve any unknown/legacy keys that aren't in the current schema editor list.
        if (existing is not null)
        {
            foreach (var (key, val) in existing)
            {
                if (_customEditors.All(e => !string.Equals(e.Definition.Name, key, StringComparison.Ordinal)))
                    result[key] = val;
            }
        }

        foreach (var binding in _customEditors)
        {
            var def = binding.Definition;
            ParameterValue currentVal = def.Type switch
            {
                AnimationParameterType.Float => ParameterValue.FromFloat((float)(binding.FloatSpin?.Value ?? 0.0)),
                AnimationParameterType.Bool => ParameterValue.FromBool(binding.BoolToggle?.ButtonPressed ?? false),
                AnimationParameterType.Enum when def.Options is { Count: > 0 } && binding.EnumOption is not null =>
                    ParameterValue.FromEnum(def.Options[Math.Clamp(binding.EnumOption.Selected, 0, def.Options.Count - 1)]),
                _ => def.GetDefaultValue()
            };

            if (currentVal != def.GetDefaultValue())
                result[def.Name] = currentVal;
        }

        return result.Count > 0 ? result : null;
    }

    private void OnResetCustomParametersPressed()
    {
        if (_controller.SelectedNodeId is not string nodeId ||
            !_controller.Graph.Nodes.TryGetValue(nodeId, out var node))
        {
            return;
        }

        _controller.UpdateNodeParameters(nodeId, node.Parameters with { CustomParameters = null });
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
            Seed = (int)_seedSpin.Value,
            RequiredTags = ParseTagCsv(_requiredTagsEdit.Text),
            ExcludedTags = ParseTagCsv(_excludedTagsEdit.Text),
            AllowStanceOnlyEdges = _allowStanceOnlyCheck.ButtonPressed
        };

        var updatedLink = link with
        {
            BlendSecondsOverride = _linkBlendOverrideCheck.ButtonPressed ? (float)_linkBlendOverrideSpin.Value : null,
            AllowSoftOverride = _softOverrideCheck.ButtonPressed,
            BridgeConfig = updatedCfg
        };

        _controller.UpdateLink(updatedLink);
    }

    private static IReadOnlyList<string>? ParseTagCsv(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var tags = raw
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return tags.Length > 0 ? tags : null;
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
            CustomMinimumSize = new Vector2(72, 0),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 0.85f,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            TooltipText = labelText
        };
        editor.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        editor.SizeFlagsStretchRatio = 1.15f;
        row.AddChild(label);
        row.AddChild(editor);
        return row;
    }

    private sealed record CustomParamEditorBinding(
        AnimationParameterDefinition Definition,
        HSlider? FloatSlider,
        SpinBox? FloatSpin,
        CheckButton? BoolToggle,
        OptionButton? EnumOption);
}
