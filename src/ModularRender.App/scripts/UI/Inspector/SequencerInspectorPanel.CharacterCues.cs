using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.App.Rigging;
using ModularRender.App.Viewport;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

public sealed partial class SequencerInspectorPanel
{
    private static readonly RagdollImpulseTarget[] RagdollImpulseTargetOrder =
    [
        RagdollImpulseTarget.Torso,
        RagdollImpulseTarget.FullBody,
        RagdollImpulseTarget.Head,
        RagdollImpulseTarget.Hips
    ];


    // Character Ragdoll Span section (Step 3.5 Deterministic Ragdoll)
    private VBoxContainer _ragdollBox = null!;
    private Label _ragdollStatusLabel = null!;
    private LineEdit _ragdollLabelEdit = null!;
    private CheckBox _ragdollEnabledCheck = null!;
    private SpinBox _ragdollStartSpin = null!;
    private SpinBox _ragdollDurationSpin = null!;
    private CheckBox _ragdollHoldUntilEndCheck = null!;
    private SpinBox _ragdollBlendOutSpin = null!;
    private SpinBox _ragdollGravitySpin = null!;
    private SpinBox _ragdollDampingSpin = null!;
    private SpinBox _ragdollMuscleSpin = null!;
    private SpinBox _ragdollFrictionSpin = null!;
    private SpinBox _ragdollBounceSpin = null!;
    private SpinBox _ragdollInheritVelSpin = null!;
    private OptionButton _ragdollImpulseTargetOption = null!;
    private SpinBox _ragdollImpulseXSpin = null!;
    private SpinBox _ragdollImpulseYSpin = null!;
    private SpinBox _ragdollImpulseZSpin = null!;
    private CheckBox _ragdollCollideFloorCheck = null!;
    private SpinBox _ragdollFloorHeightSpin = null!;
    private CheckBox _ragdollCollidePropsCheck = null!;
    private CheckBox _ragdollCollideSceneryCheck = null!;
    private CheckBox _ragdollSelfCollideCheck = null!;
    private SpinBox _ragdollFpsSpin = null!;
    private SpinBox _ragdollSubStepsSpin = null!;
    private Button _ragdollRebakeBtn = null!;
    private Button _removeRagdollBtn = null!;

    // Character State Cue section (timed mesh visibility & physics overrides)
    private VBoxContainer _charCueBox = null!;
    private LineEdit _charCueLabelEdit = null!;
    private SpinBox _charCueStartSpin = null!;
    private OptionButton _charCuePhysicsModeOption = null!;
    private Button _charCueMeshToggleBtn = null!;
    private LineEdit _charCueMeshFilterEdit = null!;
    private HFlowContainer _charCuePresetsBox = null!;
    private Tree _charCueMeshTree = null!;
    private Button _charCuePhysicsToggleBtn = null!;
    private Tree _charCuePhysicsTree = null!;
    private Button _removeCharCueBtn = null!;
    private bool _cueMeshPartsExpanded;
    private bool _cuePhysicsPartsExpanded;
    private bool _cueHasPresets;
    private readonly Dictionary<string, IReadOnlyList<string>> _cuePhysicsChainsByCategory = new(StringComparer.OrdinalIgnoreCase);


    private void BuildCharacterStateCueSection(VBoxContainer root)
    {
        // --- Character State Cue UI (Timed Mesh Visibility & Physics Overrides) ---
        _charCueBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _charCueBox.AddThemeConstantOverride("separation", 6);
        root.AddChild(_charCueBox);

        _charCueLabelEdit = new LineEdit { PlaceholderText = Loc.T("sequencer_inspector.cue_label_placeholder") };
        _charCueLabelEdit.TextSubmitted += _ => ApplyCharacterStateCueHeaderFromUi();
        _charCueLabelEdit.FocusExited += ApplyCharacterStateCueHeaderFromUi;
        _charCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_cue_label"), _charCueLabelEdit));

        _charCueStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 600.0, Step = 0.05, Format = "%s s" };
        _charCueStartSpin.ValueChanged += _ => ApplyCharacterStateCueHeaderFromUi();
        _charCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_start_time"), _charCueStartSpin));

        _charCuePhysicsModeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charCuePhysicsModeOption.AddItem(Loc.T("sequencer_inspector.physics_mode_unchanged"), 0);
        _charCuePhysicsModeOption.AddItem(Loc.T("sequencer_inspector.physics_mode_enable"), 1);
        _charCuePhysicsModeOption.AddItem(Loc.T("sequencer_inspector.physics_mode_disable"), 2);
        _charCuePhysicsModeOption.ItemSelected += _ => ApplyCharacterStateCueHeaderFromUi();
        _charCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_master_physics"), _charCuePhysicsModeOption));

        _charCueBox.AddChild(new HSeparator());
        var cueMeshHeader = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charCueMeshToggleBtn = new Button
        {
            Text = $"> {Loc.T("sequencer_inspector.cue_mesh_parts")}",
            Flat = true,
            Alignment = HorizontalAlignment.Left,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        };
        _charCueMeshToggleBtn.Pressed += () =>
        {
            _cueMeshPartsExpanded = !_cueMeshPartsExpanded;
            _charCueMeshFilterEdit.Visible = _cueMeshPartsExpanded;
            _charCuePresetsBox.Visible = _cueMeshPartsExpanded && _cueHasPresets;
            _charCueMeshTree.Visible = _cueMeshPartsExpanded;
            _charCueMeshToggleBtn.Text = $"{(_cueMeshPartsExpanded ? "v" : ">")} {Loc.T("sequencer_inspector.cue_mesh_parts")}";
        };
        cueMeshHeader.AddChild(_charCueMeshToggleBtn);
        var clearCueMeshBtn = new Button { Text = Loc.T("common.clear") };
        clearCueMeshBtn.Pressed += ClearCueMeshOverrides;
        cueMeshHeader.AddChild(clearCueMeshBtn);
        _charCueBox.AddChild(cueMeshHeader);

        _charCueMeshFilterEdit = new LineEdit
        {
            PlaceholderText = Loc.T("sequencer_inspector.filter_mesh_parts"),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _charCueMeshFilterEdit.TextChanged += _ => RefreshCharacterStateCueInspector();
        _charCueBox.AddChild(_charCueMeshFilterEdit);

        _charCuePresetsBox = new HFlowContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _charCueBox.AddChild(_charCuePresetsBox);

        _charCueMeshTree = new Tree
        {
            Columns = 2,
            HideRoot = true,
            ColumnTitlesVisible = true,
            SelectMode = Tree.SelectModeEnum.Row,
            CustomMinimumSize = new Vector2(0, 155),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _charCueMeshTree.SetColumnTitle(0, Loc.T("sequencer_inspector.col_part"));
        _charCueMeshTree.SetColumnTitle(1, Loc.T("sequencer_inspector.col_action"));
        _charCueMeshTree.SetColumnExpand(0, true);
        _charCueMeshTree.SetColumnExpandRatio(0, 2);
        _charCueMeshTree.SetColumnExpand(1, true);
        _charCueMeshTree.SetColumnExpandRatio(1, 1);
        _charCueMeshTree.ItemEdited += OnCueMeshTreeItemEdited;
        _charCueBox.AddChild(_charCueMeshTree);

        _charCueBox.AddChild(new HSeparator());
        var cuePhysHeader = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charCuePhysicsToggleBtn = new Button
        {
            Text = $"> {Loc.T("sequencer_inspector.cue_physics_parts")}",
            Flat = true,
            Alignment = HorizontalAlignment.Left,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        };
        _charCuePhysicsToggleBtn.Pressed += () =>
        {
            _cuePhysicsPartsExpanded = !_cuePhysicsPartsExpanded;
            _charCuePhysicsTree.Visible = _cuePhysicsPartsExpanded;
            _charCuePhysicsToggleBtn.Text = $"{(_cuePhysicsPartsExpanded ? "v" : ">")} {Loc.T("sequencer_inspector.cue_physics_parts")}";
        };
        cuePhysHeader.AddChild(_charCuePhysicsToggleBtn);
        var clearCuePhysBtn = new Button { Text = Loc.T("common.clear") };
        clearCuePhysBtn.Pressed += ClearCuePhysicsOverrides;
        cuePhysHeader.AddChild(clearCuePhysBtn);
        _charCueBox.AddChild(cuePhysHeader);

        _charCuePhysicsTree = new Tree
        {
            Columns = 2,
            HideRoot = true,
            ColumnTitlesVisible = true,
            SelectMode = Tree.SelectModeEnum.Row,
            CustomMinimumSize = new Vector2(0, 165),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _charCuePhysicsTree.SetColumnTitle(0, Loc.T("sequencer_inspector.col_group_chain"));
        _charCuePhysicsTree.SetColumnTitle(1, Loc.T("sequencer_inspector.col_action"));
        _charCuePhysicsTree.SetColumnExpand(0, true);
        _charCuePhysicsTree.SetColumnExpandRatio(0, 2);
        _charCuePhysicsTree.SetColumnExpand(1, true);
        _charCuePhysicsTree.SetColumnExpandRatio(1, 1);
        _charCuePhysicsTree.ItemEdited += OnCuePhysicsTreeItemEdited;
        _charCueBox.AddChild(_charCuePhysicsTree);

        _removeCharCueBtn = new Button { Text = Loc.T("sequencer_inspector.delete_part_cue") };
        _removeCharCueBtn.Pressed += () =>
        {
            if (_project is not null && _selection.TrackId is string tid && _selection.ItemId is string cid)
            {
                _history.Execute(new RemoveCharacterStateCueCommand(_project, tid, cid), allowMerge: false);
                SelectionDeleted?.Invoke();
            }
        };
        _charCueBox.AddChild(_removeCharCueBtn);

    }

    private void BuildRagdollSection(VBoxContainer root)
    {
        // --- Character Ragdoll Span UI (Step 3.5 Deterministic Ragdoll) ---
        _ragdollBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _ragdollBox.AddThemeConstantOverride("separation", 5);
        root.AddChild(_ragdollBox);

        _ragdollStatusLabel = new Label
        {
            Text = Loc.T("sequencer_inspector.ragdoll_cache_pending"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        _ragdollBox.AddChild(_ragdollStatusLabel);

        _ragdollLabelEdit = new LineEdit { PlaceholderText = Loc.T("sequencer_inspector.ragdoll_label_placeholder") };
        _ragdollLabelEdit.TextSubmitted += _ => ApplyRagdollSpanFromUi();
        _ragdollLabelEdit.FocusExited += ApplyRagdollSpanFromUi;
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_label"), _ragdollLabelEdit));

        _ragdollEnabledCheck = new CheckBox { Text = Loc.T("common.enabled"), ButtonPressed = true };
        _ragdollEnabledCheck.Toggled += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(_ragdollEnabledCheck);

        _ragdollStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 600.0, Step = 0.05, Format = "%s s" };
        _ragdollStartSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_start_time"), _ragdollStartSpin));

        _ragdollDurationSpin = new SpinBox { MinValue = 0.1, MaxValue = 120.0, Step = 0.05, Value = 3.0, Format = "%s s" };
        _ragdollDurationSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_duration"), _ragdollDurationSpin));

        _ragdollHoldUntilEndCheck = new CheckBox
        {
            Text = Loc.T("sequencer_inspector.ragdoll_hold_until_end"),
            TooltipText = Loc.T("sequencer_inspector.ragdoll_hold_until_end_tooltip")
        };
        _ragdollHoldUntilEndCheck.Toggled += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(_ragdollHoldUntilEndCheck);

        _ragdollBlendOutSpin = new SpinBox { MinValue = 0.0, MaxValue = 5.0, Step = 0.05, Value = 0.35, Format = "%s s" };
        _ragdollBlendOutSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_blend_out"), _ragdollBlendOutSpin));

        _ragdollBox.AddChild(new HSeparator());
        _ragdollBox.AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.ragdoll_physics_section"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _ragdollGravitySpin = new SpinBox { MinValue = 0.0, MaxValue = 4.0, Step = 0.05, Value = 1.0, Format = "%s x" };
        _ragdollGravitySpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_gravity"), _ragdollGravitySpin));

        _ragdollDampingSpin = new SpinBox { MinValue = 0.0, MaxValue = 4.0, Step = 0.05, Value = 0.25 };
        _ragdollDampingSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_air_damping"), _ragdollDampingSpin));

        _ragdollMuscleSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 0.0 };
        _ragdollMuscleSpin.TooltipText = Loc.T("sequencer_inspector.ragdoll_muscle_tooltip");
        _ragdollMuscleSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_muscle_tone"), _ragdollMuscleSpin));

        _ragdollFrictionSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 0.72 };
        _ragdollFrictionSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_friction"), _ragdollFrictionSpin));

        _ragdollBounceSpin = new SpinBox { MinValue = 0.0, MaxValue = 0.9, Step = 0.05, Value = 0.12 };
        _ragdollBounceSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_bounciness"), _ragdollBounceSpin));

        _ragdollInheritVelSpin = new SpinBox { MinValue = 0.0, MaxValue = 3.0, Step = 0.05, Value = 1.0, Format = "%s x" };
        _ragdollInheritVelSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_inherit_vel"), _ragdollInheritVelSpin));

        _ragdollBox.AddChild(new HSeparator());
        _ragdollBox.AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.ragdoll_impulse_section"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        var impulsePresetRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        impulsePresetRow.AddThemeConstantOverride("separation", 4);
        var limpPresetBtn = new Button { Text = Loc.T("sequencer_inspector.ragdoll_preset_limp"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        limpPresetBtn.Pressed += () => ApplyRagdollImpulsePreset(SceneVec3.Zero, RagdollImpulseTarget.FullBody, muscle: 0.0f);
        var shovePresetBtn = new Button { Text = Loc.T("sequencer_inspector.ragdoll_preset_shove"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        shovePresetBtn.Pressed += () => ApplyRagdollImpulsePreset(new SceneVec3(0f, 1.2f, -4.5f), RagdollImpulseTarget.Torso, muscle: 0.0f);
        var launchPresetBtn = new Button { Text = Loc.T("sequencer_inspector.ragdoll_preset_launch"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        launchPresetBtn.Pressed += () => ApplyRagdollImpulsePreset(new SceneVec3(0f, 4.8f, -2.5f), RagdollImpulseTarget.FullBody, muscle: 0.0f);
        impulsePresetRow.AddChild(limpPresetBtn);
        impulsePresetRow.AddChild(shovePresetBtn);
        impulsePresetRow.AddChild(launchPresetBtn);
        _ragdollBox.AddChild(impulsePresetRow);

        _ragdollImpulseTargetOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _ragdollImpulseTargetOption.AddItem(Loc.T("sequencer_inspector.ragdoll_target_torso"));
        _ragdollImpulseTargetOption.AddItem(Loc.T("sequencer_inspector.ragdoll_target_full_body"));
        _ragdollImpulseTargetOption.AddItem(Loc.T("sequencer_inspector.ragdoll_target_head"));
        _ragdollImpulseTargetOption.AddItem(Loc.T("sequencer_inspector.ragdoll_target_hips"));
        _ragdollImpulseTargetOption.ItemSelected += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_target"), _ragdollImpulseTargetOption));

        _ragdollImpulseXSpin = new SpinBox { MinValue = -30.0, MaxValue = 30.0, Step = 0.25, Format = "%s m/s" };
        _ragdollImpulseXSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_impulse_x"), _ragdollImpulseXSpin));

        _ragdollImpulseYSpin = new SpinBox { MinValue = -30.0, MaxValue = 30.0, Step = 0.25, Format = "%s m/s" };
        _ragdollImpulseYSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_impulse_y"), _ragdollImpulseYSpin));

        _ragdollImpulseZSpin = new SpinBox { MinValue = -30.0, MaxValue = 30.0, Step = 0.25, Format = "%s m/s" };
        _ragdollImpulseZSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_impulse_z"), _ragdollImpulseZSpin));

        _ragdollBox.AddChild(new HSeparator());
        _ragdollBox.AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.ragdoll_collisions_section"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _ragdollCollideFloorCheck = new CheckBox { Text = Loc.T("sequencer_inspector.ragdoll_collide_floor"), ButtonPressed = true };
        _ragdollCollideFloorCheck.Toggled += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(_ragdollCollideFloorCheck);

        _ragdollFloorHeightSpin = new SpinBox { MinValue = -50.0, MaxValue = 50.0, Step = 0.05, Value = 0.0, Format = "%s m" };
        _ragdollFloorHeightSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_floor_height"), _ragdollFloorHeightSpin));

        var ragColRow = new HBoxContainer();
        _ragdollCollidePropsCheck = new CheckBox { Text = Loc.T("sequencer_inspector.ragdoll_collide_props"), ButtonPressed = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _ragdollCollidePropsCheck.Toggled += _ => ApplyRagdollSpanFromUi();
        _ragdollCollideSceneryCheck = new CheckBox { Text = Loc.T("sequencer_inspector.ragdoll_collide_scenery"), ButtonPressed = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _ragdollCollideSceneryCheck.Toggled += _ => ApplyRagdollSpanFromUi();
        ragColRow.AddChild(_ragdollCollidePropsCheck);
        ragColRow.AddChild(_ragdollCollideSceneryCheck);
        _ragdollBox.AddChild(ragColRow);

        _ragdollSelfCollideCheck = new CheckBox { Text = Loc.T("sequencer_inspector.ragdoll_self_collide"), ButtonPressed = true };
        _ragdollSelfCollideCheck.Toggled += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(_ragdollSelfCollideCheck);

        _ragdollFpsSpin = new SpinBox { MinValue = 24, MaxValue = 120, Step = 6, Value = 60, Format = "%s Hz" };
        _ragdollFpsSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_bake_rate"), _ragdollFpsSpin));

        _ragdollSubStepsSpin = new SpinBox { MinValue = 1, MaxValue = 12, Step = 1, Value = 4 };
        _ragdollSubStepsSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        _ragdollBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_sub_steps"), _ragdollSubStepsSpin));

        _ragdollRebakeBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.rebake_ragdoll"),
            TooltipText = Loc.T("sequencer_inspector.rebake_ragdoll_tooltip")
        };
        _ragdollRebakeBtn.Pressed += () =>
        {
            if (_selection.TrackId is string tid)
                RebakeRagdollRequested?.Invoke(tid);
        };
        _ragdollBox.AddChild(_ragdollRebakeBtn);

        _removeRagdollBtn = new Button { Text = Loc.T("sequencer_inspector.delete_ragdoll") };
        _removeRagdollBtn.Pressed += () =>
        {
            if (_project is not null && _selection.TrackId is string tid && _selection.ItemId is string sid)
            {
                _history.Execute(new RemoveCharacterRagdollSpanCommand(_project, tid, sid), allowMerge: false);
                SelectionDeleted?.Invoke();
            }
        };
        _ragdollBox.AddChild(_removeRagdollBtn);

    }

    // --- Character State Cue Inspector (Timed Mesh & Physics Overrides) ---

    private void RefreshCharacterStateCueInspector()
    {
        if (_project is null || _selection.TrackId is not string tid || _selection.ItemId is not string cid)
        {
            _emptyLabel.Visible = true;
            return;
        }

        var track = _project.TryGetCharacterTrack(tid);
        var cue = _project.TryGetCharacterStateCue(tid, cid);
        if (track is null || cue is null)
        {
            _emptyLabel.Visible = true;
            return;
        }

        _headerLabel.Text = Loc.Format("sequencer_inspector.header_part_cue", track.DisplayName);
        _charCueBox.Visible = true;

        var prevSuppress = _suppressEvents;
        _suppressEvents = true;
        try
        {
            _charCueLabelEdit.Text = cue.Label;
            _charCueStartSpin.Value = cue.StartTime;
            _charCuePhysicsModeOption.Selected = cue.PhysicsEnabled switch
            {
                true => 1,
                false => 2,
                null => 0
            };

            var status = SecondaryMotionStatusProvider?.Invoke(tid);
            var meshParts = status?.MeshPartNames ?? [];
            var presets = status?.MeshPartPresets ?? [];
            var chains = status?.Chains ?? [];

            var showSet = new HashSet<string>(cue.ShowMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
            var hideSet = new HashSet<string>(cue.HideMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
            var enSet = new HashSet<string>(cue.EnablePhysicsChains ?? [], StringComparer.OrdinalIgnoreCase);
            var disSet = new HashSet<string>(cue.DisablePhysicsChains ?? [], StringComparer.OrdinalIgnoreCase);

            // Rebuild Cue MMD Presets (quick Hide / Show buttons)
            foreach (var child in _charCuePresetsBox.GetChildren())
                child.QueueFree();
            _cueHasPresets = presets.Count > 0;
            _charCueMeshFilterEdit.Visible = _cueMeshPartsExpanded;
            _charCuePresetsBox.Visible = _cueMeshPartsExpanded && _cueHasPresets;
            _charCueMeshTree.Visible = _cueMeshPartsExpanded;
            _charCuePhysicsTree.Visible = _cuePhysicsPartsExpanded;
            foreach (var preset in presets)
            {
                var captured = preset;
                var isHidingPreset = preset.HiddenPartNames.All(p => hideSet.Contains(p));
                var btn = new Button
                {
                    Text = isHidingPreset ? $"[Hide] {preset.Name}" : preset.Name,
                    TooltipText = Loc.Format("sequencer_inspector.preset_cue_toggle_tooltip", preset.Name, string.Join(", ", preset.HiddenPartNames))
                };
                btn.Pressed += () => ApplyPresetToCue(captured);
                _charCuePresetsBox.AddChild(btn);
            }

            // Rebuild Cue Mesh Parts Tree
            _charCueMeshTree.Clear();
            var meshRoot = _charCueMeshTree.CreateItem();
            var filter = _charCueMeshFilterEdit.Text?.Trim() ?? string.Empty;
            var hasFilter = !string.IsNullOrEmpty(filter);
            var palette = WorkspaceThemeManager.CurrentPalette;

            foreach (var part in meshParts)
            {
                if (hasFilter && !part.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    continue;

                var stateIdx = showSet.Contains(part) ? 1 : (hideSet.Contains(part) ? 2 : 0);
                var item = _charCueMeshTree.CreateItem(meshRoot);
                item.SetText(0, part);
                item.SetMetadata(0, part);
                item.SetCellMode(1, TreeItem.TreeCellMode.Range);
                item.SetEditable(1, true);
                item.SetText(1, "Unchanged,Show,Hide");
                item.SetRange(1, stateIdx);
                item.SetCustomColor(1, stateIdx switch
                {
                    1 => palette.SeveritySuccess,
                    2 => palette.SeverityError,
                    _ => palette.TextMuted
                });
            }

            // Rebuild Cue Physics Parts Tree (Categories + Individual Chains)
            _charCuePhysicsTree.Clear();
            _cuePhysicsChainsByCategory.Clear();
            var physRoot = _charCuePhysicsTree.CreateItem();
            var grouped = chains
                .GroupBy(c => c.Category, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g =>
                {
                    for (var i = 0; i < SecondaryMotionCategorizer.CategoryOrder.Count; i++)
                    {
                        if (string.Equals(SecondaryMotionCategorizer.CategoryOrder[i], g.Key, StringComparison.OrdinalIgnoreCase))
                            return i;
                    }

                    return SecondaryMotionCategorizer.CategoryOrder.Count;
                })
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

            foreach (var group in grouped)
            {
                var catName = group.Key;
                var items = group.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToArray();
                _cuePhysicsChainsByCategory[catName] = items.Select(i => i.Name).ToArray();

                var allEn = items.All(i => enSet.Contains(i.Name));
                var allDis = items.All(i => disSet.Contains(i.Name));
                var catIdx = allEn ? 1 : (allDis ? 2 : 0);

                var catItem = _charCuePhysicsTree.CreateItem(physRoot);
                catItem.SetText(0, $"{catName} ({items.Length})");
                catItem.SetMetadata(0, $"cat:{catName}");
                catItem.SetCustomColor(0, palette.AccentHover);
                catItem.SetCellMode(1, TreeItem.TreeCellMode.Range);
                catItem.SetEditable(1, true);
                catItem.SetText(1, "Unchanged,Enable,Disable");
                catItem.SetRange(1, catIdx);
                catItem.SetCustomColor(1, catIdx switch
                {
                    1 => palette.SeveritySuccess,
                    2 => palette.SeverityError,
                    _ => palette.TextMuted
                });

                foreach (var chain in items)
                {
                    var chainIdx = enSet.Contains(chain.Name) ? 1 : (disSet.Contains(chain.Name) ? 2 : 0);
                    var childItem = _charCuePhysicsTree.CreateItem(catItem);
                    childItem.SetText(0, chain.Name);
                    childItem.SetMetadata(0, $"chain:{chain.Name}");
                    childItem.SetCellMode(1, TreeItem.TreeCellMode.Range);
                    childItem.SetEditable(1, true);
                    childItem.SetText(1, "Unchanged,Enable,Disable");
                    childItem.SetRange(1, chainIdx);
                    childItem.SetCustomColor(1, chainIdx switch
                    {
                        1 => palette.SeveritySuccess,
                        2 => palette.SeverityError,
                        _ => palette.TextMuted
                    });
                }
            }
        }
        finally
        {
            _suppressEvents = prevSuppress;
        }
    }

    private void ApplyCharacterStateCueHeaderFromUi()
    {
        if (_suppressEvents || _project is null || _selection.TrackId is not string tid || _selection.ItemId is not string cid)
            return;

        var existing = _project.TryGetCharacterStateCue(tid, cid);
        if (existing is null)
            return;

        var label = string.IsNullOrWhiteSpace(_charCueLabelEdit.Text) ? existing.EffectiveLabel : _charCueLabelEdit.Text.Trim();
        var start = MathF.Round(MathF.Max(0f, (float)_charCueStartSpin.Value), 2);
        bool? physEnabled = _charCuePhysicsModeOption.Selected switch
        {
            1 => true,
            2 => false,
            _ => null
        };

        var updated = existing with
        {
            Label = label,
            StartTime = start,
            PhysicsEnabled = physEnabled
        };

        if (updated != existing)
            _history.Execute(new UpdateCharacterStateCueCommand(_project, tid, updated));
    }

    private void OnCueMeshTreeItemEdited()
    {
        if (_suppressEvents || _project is null || _selection.TrackId is not string tid || _selection.ItemId is not string cid)
            return;

        var edited = _charCueMeshTree.GetEdited();
        var existing = _project.TryGetCharacterStateCue(tid, cid);
        if (edited is null || existing is null)
            return;

        var partName = edited.GetMetadata(0).AsString();
        if (string.IsNullOrWhiteSpace(partName))
            return;

        var choice = (int)Math.Round(edited.GetRange(1));
        var showSet = new HashSet<string>(existing.ShowMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
        var hideSet = new HashSet<string>(existing.HideMeshParts ?? [], StringComparer.OrdinalIgnoreCase);

        showSet.Remove(partName);
        hideSet.Remove(partName);
        if (choice == 1)
            showSet.Add(partName);
        else if (choice == 2)
            hideSet.Add(partName);

        var updated = existing with
        {
            ShowMeshParts = showSet.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray(),
            HideMeshParts = hideSet.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray()
        };
        _history.Execute(new UpdateCharacterStateCueCommand(_project, tid, updated), allowMerge: false);
    }

    private void ApplyPresetToCue(CharacterMeshPartPreset preset)
    {
        if (_suppressEvents || _project is null || _selection.TrackId is not string tid || _selection.ItemId is not string cid)
            return;

        var existing = _project.TryGetCharacterStateCue(tid, cid);
        if (existing is null)
            return;

        var showSet = new HashSet<string>(existing.ShowMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
        var hideSet = new HashSet<string>(existing.HideMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
        var alreadyHiding = preset.HiddenPartNames.All(p => hideSet.Contains(p));

        foreach (var p in preset.HiddenPartNames)
        {
            showSet.Remove(p);
            hideSet.Remove(p);
            if (alreadyHiding)
                showSet.Add(p);
            else
                hideSet.Add(p);
        }

        var updated = existing with
        {
            ShowMeshParts = showSet.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray(),
            HideMeshParts = hideSet.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray()
        };
        _history.Execute(new UpdateCharacterStateCueCommand(_project, tid, updated), allowMerge: false);
    }

    private void ClearCueMeshOverrides()
    {
        if (_suppressEvents || _project is null || _selection.TrackId is not string tid || _selection.ItemId is not string cid)
            return;

        var existing = _project.TryGetCharacterStateCue(tid, cid);
        if (existing is null || !existing.HasMeshOverrides)
            return;

        var updated = existing with { ShowMeshParts = [], HideMeshParts = [] };
        _history.Execute(new UpdateCharacterStateCueCommand(_project, tid, updated), allowMerge: false);
    }

    private void OnCuePhysicsTreeItemEdited()
    {
        if (_suppressEvents || _project is null || _selection.TrackId is not string tid || _selection.ItemId is not string cid)
            return;

        var edited = _charCuePhysicsTree.GetEdited();
        var existing = _project.TryGetCharacterStateCue(tid, cid);
        if (edited is null || existing is null)
            return;

        var meta = edited.GetMetadata(0).AsString();
        if (string.IsNullOrWhiteSpace(meta))
            return;

        var choice = (int)Math.Round(edited.GetRange(1));
        var enSet = new HashSet<string>(existing.EnablePhysicsChains ?? [], StringComparer.OrdinalIgnoreCase);
        var disSet = new HashSet<string>(existing.DisablePhysicsChains ?? [], StringComparer.OrdinalIgnoreCase);

        void SetChainChoice(string chainName)
        {
            enSet.Remove(chainName);
            disSet.Remove(chainName);
            if (choice == 1)
                enSet.Add(chainName);
            else if (choice == 2)
                disSet.Add(chainName);
        }

        if (meta.StartsWith("cat:", StringComparison.Ordinal))
        {
            var cat = meta["cat:".Length..];
            if (_cuePhysicsChainsByCategory.TryGetValue(cat, out var names))
            {
                foreach (var name in names)
                    SetChainChoice(name);
            }
        }
        else if (meta.StartsWith("chain:", StringComparison.Ordinal))
        {
            SetChainChoice(meta["chain:".Length..]);
        }
        else
        {
            return;
        }

        var updated = existing with
        {
            EnablePhysicsChains = enSet.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray(),
            DisablePhysicsChains = disSet.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray()
        };
        _history.Execute(new UpdateCharacterStateCueCommand(_project, tid, updated), allowMerge: false);
    }

    private void ClearCuePhysicsOverrides()
    {
        if (_suppressEvents || _project is null || _selection.TrackId is not string tid || _selection.ItemId is not string cid)
            return;

        var existing = _project.TryGetCharacterStateCue(tid, cid);
        if (existing is null || !existing.HasPhysicsOverrides)
            return;

        var updated = existing with
        {
            PhysicsEnabled = null,
            EnablePhysicsChains = [],
            DisablePhysicsChains = []
        };
        _history.Execute(new UpdateCharacterStateCueCommand(_project, tid, updated), allowMerge: false);
    }

    private void RefreshRagdollSpanInspector()
    {
        if (_project is null ||
            _selection.TrackId is not string tid ||
            _selection.ItemId is not string sid ||
            _project.TryGetCharacterTrack(tid) is not CharacterTrack track ||
            _project.TryGetCharacterRagdollSpan(tid, sid) is not CharacterRagdollSpan span)
        {
            _emptyLabel.Visible = true;
            return;
        }

        _headerLabel.Text = Loc.Format("sequencer_inspector.header_ragdoll", track.DisplayName, span.EffectiveLabel);
        _ragdollBox.Visible = true;

        var palette = WorkspaceThemeManager.CurrentPalette;
        var status = SecondaryMotionStatusProvider?.Invoke(tid);
        if (status is SecondaryMotionActorStatus actorStatus)
        {
            var rs = actorStatus.RagdollStatus;
            if (!span.Enabled)
            {
                _ragdollStatusLabel.Text = Loc.T("sequencer_inspector.ragdoll_disabled");
                WorkspaceThemeManager.SetLabelColor(_ragdollStatusLabel, palette.TextSecondary);
            }
            else if (rs.IsBaked)
            {
                _ragdollStatusLabel.Text =
                    $"Baked {rs.TotalBakedFrames}f · {rs.SimulatedBoneCount} bones · {rs.PropColliderCount} prop box(es) · {rs.SceneryTriangleCount} scenery tri(s)";
                WorkspaceThemeManager.SetLabelColor(_ragdollStatusLabel, palette.SeveritySuccess);
            }
            else
            {
                _ragdollStatusLabel.Text = Loc.T("sequencer_inspector.ragdoll_pending");
                WorkspaceThemeManager.SetLabelColor(_ragdollStatusLabel, palette.SeverityWarning);
            }
        }
        else
        {
            _ragdollStatusLabel.Text = Loc.T("sequencer_inspector.ragdoll_ready");
            WorkspaceThemeManager.SetLabelColor(_ragdollStatusLabel, palette.SeverityWarning);
        }

        _ragdollLabelEdit.Text = span.Label;
        _ragdollEnabledCheck.ButtonPressed = span.Enabled;
        _ragdollStartSpin.Value = span.StartTime;
        _ragdollDurationSpin.Value = span.DurationSeconds;
        _ragdollDurationSpin.Editable = !span.HoldUntilEnd;
        _ragdollHoldUntilEndCheck.ButtonPressed = span.HoldUntilEnd;
        _ragdollBlendOutSpin.Value = span.BlendOutSeconds;
        _ragdollBlendOutSpin.Editable = !span.HoldUntilEnd;

        _ragdollGravitySpin.Value = span.GravityScale;
        _ragdollDampingSpin.Value = span.Damping;
        _ragdollMuscleSpin.Value = span.MuscleStiffness;
        _ragdollFrictionSpin.Value = span.Friction;
        _ragdollBounceSpin.Value = span.Bounciness;
        _ragdollInheritVelSpin.Value = span.InheritVelocityScale;

        var targetIdx = Array.IndexOf(RagdollImpulseTargetOrder, span.ImpulseTarget);
        _ragdollImpulseTargetOption.Selected = targetIdx >= 0 ? targetIdx : 0;
        _ragdollImpulseXSpin.Value = span.ImpulseVelocity.X;
        _ragdollImpulseYSpin.Value = span.ImpulseVelocity.Y;
        _ragdollImpulseZSpin.Value = span.ImpulseVelocity.Z;

        _ragdollCollideFloorCheck.ButtonPressed = span.CollideWithFloor;
        _ragdollFloorHeightSpin.Value = span.FloorHeight;
        _ragdollFloorHeightSpin.Editable = span.CollideWithFloor;
        _ragdollCollidePropsCheck.ButtonPressed = span.CollideWithProps;
        _ragdollCollideSceneryCheck.ButtonPressed = span.CollideWithScenery;
        _ragdollSelfCollideCheck.ButtonPressed = span.SelfCollision;
        _ragdollFpsSpin.Value = span.SimulationFps;
        _ragdollSubStepsSpin.Value = span.SubSteps;
        _ragdollRebakeBtn.Disabled = !span.Enabled;
    }

    private void ApplyRagdollSpanFromUi()
    {
        if (_suppressEvents ||
            _project is null ||
            _selection.TrackId is not string tid ||
            _selection.ItemId is not string sid ||
            _project.TryGetCharacterRagdollSpan(tid, sid) is not CharacterRagdollSpan existing)
        {
            return;
        }

        var holdUntilEnd = _ragdollHoldUntilEndCheck.ButtonPressed;
        var collideFloor = _ragdollCollideFloorCheck.ButtonPressed;
        _ragdollDurationSpin.Editable = !holdUntilEnd;
        _ragdollBlendOutSpin.Editable = !holdUntilEnd;
        _ragdollFloorHeightSpin.Editable = collideFloor;

        var target = RagdollImpulseTargetOrder[Math.Clamp(_ragdollImpulseTargetOption.Selected, 0, RagdollImpulseTargetOrder.Length - 1)];
        var updated = existing with
        {
            Label = string.IsNullOrWhiteSpace(_ragdollLabelEdit.Text) ? existing.Label : _ragdollLabelEdit.Text.Trim(),
            Enabled = _ragdollEnabledCheck.ButtonPressed,
            StartTime = (float)_ragdollStartSpin.Value,
            DurationSeconds = MathF.Max(0.1f, (float)_ragdollDurationSpin.Value),
            HoldUntilEnd = holdUntilEnd,
            BlendOutSeconds = (float)_ragdollBlendOutSpin.Value,
            GravityScale = (float)_ragdollGravitySpin.Value,
            Damping = (float)_ragdollDampingSpin.Value,
            MuscleStiffness = (float)_ragdollMuscleSpin.Value,
            Friction = (float)_ragdollFrictionSpin.Value,
            Bounciness = (float)_ragdollBounceSpin.Value,
            InheritVelocityScale = (float)_ragdollInheritVelSpin.Value,
            ImpulseTarget = target,
            ImpulseVelocity = new SceneVec3(
                (float)_ragdollImpulseXSpin.Value,
                (float)_ragdollImpulseYSpin.Value,
                (float)_ragdollImpulseZSpin.Value),
            CollideWithFloor = collideFloor,
            FloorHeight = (float)_ragdollFloorHeightSpin.Value,
            CollideWithProps = _ragdollCollidePropsCheck.ButtonPressed,
            CollideWithScenery = _ragdollCollideSceneryCheck.ButtonPressed,
            SelfCollision = _ragdollSelfCollideCheck.ButtonPressed,
            SimulationFps = (int)Math.Clamp(Math.Round(_ragdollFpsSpin.Value), 24, 120),
            SubSteps = (int)Math.Clamp(Math.Round(_ragdollSubStepsSpin.Value), 1, 12)
        };

        if (updated != existing)
            _history.Execute(new UpdateCharacterRagdollSpanCommand(_project, tid, updated));
    }

    private void ApplyRagdollImpulsePreset(SceneVec3 velocity, RagdollImpulseTarget target, float muscle)
    {
        if (_project is null ||
            _selection.TrackId is not string tid ||
            _selection.ItemId is not string sid ||
            _project.TryGetCharacterRagdollSpan(tid, sid) is not CharacterRagdollSpan existing)
        {
            return;
        }

        var updated = existing with
        {
            ImpulseVelocity = velocity,
            ImpulseTarget = target,
            MuscleStiffness = muscle
        };

        if (updated != existing)
            _history.Execute(new UpdateCharacterRagdollSpanCommand(_project, tid, updated), allowMerge: false);
    }
}
