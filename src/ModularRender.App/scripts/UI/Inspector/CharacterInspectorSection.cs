using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.App.Rigging;
using ModularRender.App.Viewport;
using ModularRender.Core.Animations;
using ModularRender.Core.Physics;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Independent lazily instantiated inspector section for editing a selected <see cref="CharacterTrack"/>.
/// </summary>
public sealed partial class CharacterInspectorSection : SequencerInspectorSectionBase
{
    private static readonly ContactPhysicsReactionMode[] ContactReactionModeOrder =
    [
        ContactPhysicsReactionMode.ThreeTier,
        ContactPhysicsReactionMode.ActiveRecoilOnly,
        ContactPhysicsReactionMode.FullRagdollOnImpact,
        ContactPhysicsReactionMode.KinematicOnly
    ];

    private static readonly SoftTissueFallbackMode[] SoftTissueFallbackModeOrder =
    [
        SoftTissueFallbackMode.Auto,
        SoftTissueFallbackMode.Off,
        SoftTissueFallbackMode.Force
    ];

    private static readonly SoftTissueRegion[] SoftTissueRegionOrder =
    [
        SoftTissueRegion.Breasts,
        SoftTissueRegion.Glutes,
        SoftTissueRegion.Belly,
        SoftTissueRegion.Thighs,
        SoftTissueRegion.Custom
    ];

    private readonly LineEdit _charNameEdit;
    private readonly LineEdit _charBodyTypesEdit;
    private readonly Button _charRemapBonesBtn;
    private readonly SpinBox _charWeightSpin;
    private readonly SpinBox _charOffsetSpin;
    private readonly SpinBox _charPosXSpin;
    private readonly SpinBox _charPosYSpin;
    private readonly SpinBox _charPosZSpin;
    private readonly SpinBox _charPitchSpin;
    private readonly SpinBox _charYawSpin;
    private readonly SpinBox _charRollSpin;
    private readonly SpinBox _charScaleSpin;
    private readonly HBoxContainer _charTransformCueHintRow;
    private readonly Label _charTransformCueHintLabel;
    private readonly Button _charAddTransformCueBtn;
    private readonly CheckBox _charLoopCheck;
    private readonly CheckBox _charRootMotionCheck;
    private readonly CheckBox _charScaleRootMotionCheck;
    private readonly CheckBox _charVisibleCheck;
    private readonly CheckBox _charMutedCheck;
    private readonly Label _charPhysicsStatusLabel;
    private readonly CheckBox _charPhysicsEnabledCheck;
    private readonly SpinBox _charPhysicsStiffnessSpin;
    private readonly SpinBox _charPhysicsGravitySpin;
    private readonly SpinBox _charPhysicsDragSpin;
    private readonly SpinBox _charPhysicsWindXSpin;
    private readonly SpinBox _charPhysicsWindZSpin;
    private readonly SpinBox _charPhysicsTurbulenceSpin;
    private readonly SpinBox _charPhysicsFpsSpin;
    private readonly Button _charRebakePhysicsBtn;
    private readonly VBoxContainer _charPhysicsChainsSection;
    private readonly Button _charPhysicsChainsToggleBtn;
    private readonly Button _charPhysicsAllOnBtn;
    private readonly Button _charPhysicsAllOffBtn;
    private readonly Tree _charPhysicsChainsTree;
    private readonly HashSet<string> _collapsedPhysicsCategories = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyList<string>> _physicsChainsByCategory = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<SecondaryMotionChainInfo> _currentPhysicsChains = [];
    private bool _physicsChainsExpanded;

    private readonly VBoxContainer _charMeshPartsSection;
    private readonly Button _charMeshPartsToggleBtn;
    private readonly Button _charMeshShowAllBtn;
    private readonly LineEdit _charMeshFilterEdit;
    private readonly HFlowContainer _charMeshPresetsBox;
    private readonly Tree _charMeshPartsTree;
    private IReadOnlyList<string> _currentMeshParts = [];
    private IReadOnlyList<CharacterMeshPartPreset> _currentMeshPresets = [];
    private bool _meshPartsExpanded;

    private readonly Button _addCharExprCueBtn;
    private readonly Button _addCharStateCueBtn;
    private readonly Button _addCharRagdollSpanBtn;
    private readonly Button _addCharLayerBtn;
    private readonly Button _saveCharPosePresetBtn;
    private readonly Button _removeCharBtn;

    // Contact Physics
    private readonly Label _charContactStatusLabel;
    private readonly CheckBox _charContactEnabledCheck;
    private readonly VBoxContainer _charContactDetailsBox;
    private readonly OptionButton _charContactModeOption;
    private readonly SpinBox _charContactMassSpin;
    private readonly SpinBox _charContactImpactSpin;
    private readonly SpinBox _charContactRecoilSpeedSpin;
    private readonly SpinBox _charContactKnockdownSpin;
    private readonly SpinBox _charContactStiffnessSpin;
    private readonly SpinBox _charContactRecoverySpin;
    private readonly CheckBox _charContactHoldKnockdownCheck;
    private readonly SpinBox _charContactKnockdownDurSpin;
    private readonly CheckBox _charContactIgnoreSyncCheck;
    private readonly Button _charRebakeContactBtn;

    // Soft-Tissue Physics
    private readonly Label _charSoftTissueStatusLabel;
    private readonly CheckBox _charSoftTissueEnabledCheck;
    private readonly VBoxContainer _charSoftTissueDetailsBox;
    private readonly SpinBox _charSoftTissueIntensitySpin;
    private readonly SpinBox _charSoftTissueCompressionSpin;
    private readonly SpinBox _charSoftTissueFpsSpin;
    private readonly CheckBox _charSoftTissueCollideArmsCheck;
    private readonly CheckBox _charSoftTissueCollidePropsCheck;
    private readonly CheckBox _charSoftTissueCollideCharsCheck;
    private readonly OptionButton _charSoftTissueFallbackOption;
    private readonly SpinBox _charSoftTissueFallbackIntensitySpin;
    private readonly OptionButton _charSoftTissueRegionOption;
    private readonly CheckBox _charSoftTissueRegionEnabledCheck;
    private readonly SpinBox _charSoftTissueRegionStiffnessSpin;
    private readonly SpinBox _charSoftTissueRegionDampingSpin;
    private readonly SpinBox _charSoftTissueRegionBounceSpin;
    private readonly SpinBox _charSoftTissueRegionGravitySpin;
    private readonly SpinBox _charSoftTissueRegionSquashSpin;
    private readonly SpinBox _charSoftTissueRegionAngleSpin;
    private readonly LineEdit _charSoftTissueCustomBonesEdit;
    private readonly VBoxContainer _charSoftTissueBonesSection;
    private readonly Button _charSoftTissueBonesToggleBtn;
    private readonly Tree _charSoftTissueBonesTree;
    private readonly Button _charRebakeSoftTissueBtn;
    private IReadOnlyList<SoftTissueBoneInfo> _currentSoftTissueBones = [];
    private bool _softTissueBonesExpanded;
    private SoftTissueRegion _selectedSoftTissueRegion = SoftTissueRegion.Breasts;

    // Expressions, Foot-Locking & Custom Shaders
    private readonly CharacterExpressionSettingsSubsection _expressionSettings;
    private readonly CheckBox _charFootLockEnabledCheck;
    private readonly VBoxContainer _charFootLockBox;
    private readonly SpinBox _charFootLockGroundSpin;
    private readonly SpinBox _charFootLockLiftSpin;
    private readonly CustomShaderInspectorSection _charCustomShaders;

    public CharacterInspectorSection(SequencerInspectorContext context)
        : base(context)
    {
        _charNameEdit = new LineEdit();
        _charNameEdit.TextSubmitted += _ => ApplyCharacterFromUi();
        _charNameEdit.FocusExited += ApplyCharacterFromUi;
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_name"), _charNameEdit));

        _charBodyTypesEdit = new LineEdit
        {
            PlaceholderText = Loc.T("sequencer_inspector.field_body_types_placeholder"),
            TooltipText = Loc.T("sequencer_inspector.field_body_types_tooltip")
        };
        _charBodyTypesEdit.TextSubmitted += _ => ApplyCharacterFromUi();
        _charBodyTypesEdit.FocusExited += ApplyCharacterFromUi;
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_body_types"), _charBodyTypesEdit));

        _charRemapBonesBtn = new Button
        {
            Text = Loc.T("bone_remap.inspector_btn"),
            TooltipText = Loc.T("bone_remap.inspector_btn_tooltip"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _charRemapBonesBtn.Pressed += () =>
        {
            if (Project is not null && Selection.TrackId is string tid)
                Context.RequestRemapCharacterBones(tid);
        };
        AddChild(MakeRow(Loc.T("bone_remap.inspector_label"), _charRemapBonesBtn));

        _charWeightSpin = new SpinBox
        {
            MinValue = 5.0,
            MaxValue = 500.0,
            Step = 1.0,
            Value = 70.0,
            Format = "%s kg",
            AllowGreater = true,
            TooltipText = Loc.T("sequencer_inspector.field_weight_tooltip")
        };
        _charWeightSpin.ValueChanged += _ => ApplyCharacterFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_weight"), _charWeightSpin));

        _charOffsetSpin = new SpinBox { MinValue = 0.0, MaxValue = 120.0, Step = 0.05, Format = "%s s" };
        _charOffsetSpin.ValueChanged += _ => ApplyCharacterFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_start_offset"), _charOffsetSpin));

        (_charTransformCueHintRow, _charTransformCueHintLabel) = CreateTransformCueHintRow();
        AddChild(_charTransformCueHintRow);

        _charPosXSpin = new SpinBox { MinValue = -25.0, MaxValue = 25.0, Step = 0.1, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _charPosXSpin.ValueChanged += _ => ApplyCharacterTransformChannel(editPos: true, editRot: false, editScale: false);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_x"), _charPosXSpin));

        _charPosYSpin = new SpinBox { MinValue = -10.0, MaxValue = 10.0, Step = 0.05, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _charPosYSpin.ValueChanged += _ => ApplyCharacterTransformChannel(editPos: true, editRot: false, editScale: false);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_y"), _charPosYSpin));

        _charPosZSpin = new SpinBox { MinValue = -25.0, MaxValue = 25.0, Step = 0.1, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _charPosZSpin.ValueChanged += _ => ApplyCharacterTransformChannel(editPos: true, editRot: false, editScale: false);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_z"), _charPosZSpin));

        _charPitchSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _charPitchSpin.ValueChanged += _ => ApplyCharacterTransformChannel(editPos: false, editRot: true, editScale: false);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_x"), _charPitchSpin));

        _charYawSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _charYawSpin.ValueChanged += _ => ApplyCharacterTransformChannel(editPos: false, editRot: true, editScale: false);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_y"), _charYawSpin));

        _charRollSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _charRollSpin.ValueChanged += _ => ApplyCharacterTransformChannel(editPos: false, editRot: true, editScale: false);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_z"), _charRollSpin));

        _charScaleSpin = new SpinBox { MinValue = 0.05, MaxValue = 10.0, Step = 0.05, Value = 1.0, Format = "%s x", AllowGreater = true };
        _charScaleSpin.ValueChanged += _ => ApplyCharacterTransformChannel(editPos: false, editRot: false, editScale: true);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_scale"), _charScaleSpin));

        _charAddTransformCueBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.key_transform_cue"),
            TooltipText = Loc.T("sequencer_inspector.key_transform_cue_char_tooltip")
        };
        _charAddTransformCueBtn.Pressed += () =>
        {
            if (Project is not null && Selection.TrackId is string tid)
                Context.RequestAddTransformCue(SceneTransformCueTargetKind.Character, tid);
        };
        AddChild(_charAddTransformCueBtn);

        var charAddPathBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.add_motion_path"),
            TooltipText = Loc.T("sequencer_inspector.add_motion_path_char_tooltip")
        };
        charAddPathBtn.Pressed += () =>
        {
            if (Project is not null && Selection.TrackId is string tid)
                Context.RequestAddPathSpline(PathSplineOwnerKind.Character, tid);
        };
        AddChild(charAddPathBtn);

        var charFlagsRow1 = new HBoxContainer();
        _charLoopCheck = new CheckBox { Text = Loc.T("sequencer_inspector.char_loop"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charLoopCheck.Toggled += _ => ApplyCharacterFromUi();
        _charRootMotionCheck = new CheckBox { Text = Loc.T("sequencer_inspector.char_root_motion"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charRootMotionCheck.Toggled += _ => ApplyCharacterFromUi();
        charFlagsRow1.AddChild(_charLoopCheck);
        charFlagsRow1.AddChild(_charRootMotionCheck);
        AddChild(charFlagsRow1);

        _charScaleRootMotionCheck = new CheckBox
        {
            Text = Loc.T("sequencer_inspector.char_scale_root_motion"),
            TooltipText = Loc.T("sequencer_inspector.char_scale_root_motion_tooltip"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _charScaleRootMotionCheck.Toggled += _ => ApplyCharacterFromUi();
        AddChild(_charScaleRootMotionCheck);

        var charFlagsRow2 = new HBoxContainer();
        _charVisibleCheck = new CheckBox { Text = Loc.T("sequencer_inspector.char_visible"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charVisibleCheck.Toggled += _ => ApplyCharacterFromUi();
        _charMutedCheck = new CheckBox { Text = Loc.T("sequencer_inspector.char_mute_pose"), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charMutedCheck.Toggled += _ => ApplyCharacterFromUi();
        charFlagsRow2.AddChild(_charVisibleCheck);
        charFlagsRow2.AddChild(_charMutedCheck);
        AddChild(charFlagsRow2);

        AddChild(new HSeparator());
        AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.spring_section"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _charPhysicsStatusLabel = new Label
        {
            Text = Loc.T("sequencer_inspector.spring_none"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        AddChild(_charPhysicsStatusLabel);

        _charPhysicsEnabledCheck = new CheckBox
        {
            Text = Loc.T("sequencer_inspector.spring_enable"),
            ButtonPressed = true
        };
        _charPhysicsEnabledCheck.Toggled += _ => ApplyCharacterFromUi();
        AddChild(_charPhysicsEnabledCheck);

        _charPhysicsStiffnessSpin = new SpinBox { MinValue = 0.0, MaxValue = 4.0, Step = 0.05, Value = 1.0, Format = "%s x" };
        _charPhysicsStiffnessSpin.ValueChanged += _ => ApplyCharacterFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_stiffness"), _charPhysicsStiffnessSpin));

        _charPhysicsGravitySpin = new SpinBox { MinValue = 0.0, MaxValue = 4.0, Step = 0.05, Value = 1.0, Format = "%s x" };
        _charPhysicsGravitySpin.ValueChanged += _ => ApplyCharacterFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_gravity"), _charPhysicsGravitySpin));

        _charPhysicsDragSpin = new SpinBox { MinValue = 0.1, MaxValue = 4.0, Step = 0.05, Value = 1.0, Format = "%s x" };
        _charPhysicsDragSpin.ValueChanged += _ => ApplyCharacterFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_drag"), _charPhysicsDragSpin));

        _charPhysicsWindXSpin = new SpinBox { MinValue = -10.0, MaxValue = 10.0, Step = 0.1, Value = 0.0, Format = "%s m/s" };
        _charPhysicsWindXSpin.ValueChanged += _ => ApplyCharacterFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_wind_x"), _charPhysicsWindXSpin));

        _charPhysicsWindZSpin = new SpinBox { MinValue = -10.0, MaxValue = 10.0, Step = 0.1, Value = 0.0, Format = "%s m/s" };
        _charPhysicsWindZSpin.ValueChanged += _ => ApplyCharacterFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_wind_z"), _charPhysicsWindZSpin));

        _charPhysicsTurbulenceSpin = new SpinBox { MinValue = 0.0, MaxValue = 3.0, Step = 0.05, Value = 0.0 };
        _charPhysicsTurbulenceSpin.ValueChanged += _ => ApplyCharacterFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_wind_gusts"), _charPhysicsTurbulenceSpin));

        _charPhysicsFpsSpin = new SpinBox { MinValue = 24, MaxValue = 120, Step = 6, Value = 60, Format = "%s Hz" };
        _charPhysicsFpsSpin.ValueChanged += _ => ApplyCharacterFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_bake_rate"), _charPhysicsFpsSpin));

        _charRebakePhysicsBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.rebake_physics"),
            TooltipText = Loc.T("sequencer_inspector.rebake_physics_tooltip")
        };
        _charRebakePhysicsBtn.Pressed += () =>
        {
            if (Selection.TrackId is string tid)
                Context.RequestRebakeSecondaryMotion(tid);
        };
        AddChild(_charRebakePhysicsBtn);

        _charPhysicsChainsSection = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _charPhysicsChainsSection.AddThemeConstantOverride("separation", 4);

        var chainsHeaderRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        chainsHeaderRow.AddThemeConstantOverride("separation", 4);
        _charPhysicsChainsToggleBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.physics_parts"),
            Flat = true,
            Alignment = HorizontalAlignment.Left,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TooltipText = Loc.T("sequencer_inspector.physics_parts_tooltip")
        };
        chainsHeaderRow.AddChild(_charPhysicsChainsToggleBtn);

        _charPhysicsAllOnBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.all_on"),
            TooltipText = Loc.T("sequencer_inspector.all_on_tooltip")
        };
        _charPhysicsAllOnBtn.Pressed += () => SetAllPhysicsChainsEnabled(true);
        chainsHeaderRow.AddChild(_charPhysicsAllOnBtn);

        _charPhysicsAllOffBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.all_off"),
            TooltipText = Loc.T("sequencer_inspector.all_off_tooltip")
        };
        _charPhysicsAllOffBtn.Pressed += () => SetAllPhysicsChainsEnabled(false);
        chainsHeaderRow.AddChild(_charPhysicsAllOffBtn);
        _charPhysicsChainsSection.AddChild(chainsHeaderRow);

        _charPhysicsChainsTree = new Tree
        {
            Columns = 1,
            HideRoot = true,
            SelectMode = Tree.SelectModeEnum.Single,
            CustomMinimumSize = new Vector2(0, 175),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _charPhysicsChainsTree.ItemEdited += OnPhysicsChainTreeItemEdited;
        _charPhysicsChainsTree.ItemCollapsed += OnPhysicsChainTreeItemCollapsed;
        _charPhysicsChainsSection.AddChild(_charPhysicsChainsTree);

        _charPhysicsChainsToggleBtn.Pressed += () =>
        {
            _physicsChainsExpanded = !_physicsChainsExpanded;
            _charPhysicsChainsTree.Visible = _physicsChainsExpanded;
            UpdatePhysicsChainsHeaderText();
        };

        AddChild(_charPhysicsChainsSection);
        AddChild(new HSeparator());

        // Baseline Mesh Parts / Costume Visibility
        _charMeshPartsSection = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _charMeshPartsSection.AddThemeConstantOverride("separation", 4);

        var meshHeaderRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        meshHeaderRow.AddThemeConstantOverride("separation", 4);
        _charMeshPartsToggleBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.mesh_parts"),
            Flat = true,
            Alignment = HorizontalAlignment.Left,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            TooltipText = Loc.T("sequencer_inspector.mesh_parts_tooltip")
        };
        meshHeaderRow.AddChild(_charMeshPartsToggleBtn);

        _charMeshShowAllBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.show_all"),
            TooltipText = Loc.T("sequencer_inspector.show_all_tooltip")
        };
        _charMeshShowAllBtn.Pressed += ShowAllBaselineMeshParts;
        meshHeaderRow.AddChild(_charMeshShowAllBtn);
        _charMeshPartsSection.AddChild(meshHeaderRow);

        _charMeshFilterEdit = new LineEdit
        {
            PlaceholderText = Loc.T("sequencer_inspector.filter_mesh_parts"),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _charMeshFilterEdit.TextChanged += _ => RebuildBaselineMeshPartsFromCurrentTrack();
        _charMeshPartsSection.AddChild(_charMeshFilterEdit);

        _charMeshPresetsBox = new HFlowContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _charMeshPartsSection.AddChild(_charMeshPresetsBox);

        _charMeshPartsTree = new Tree
        {
            Columns = 1,
            HideRoot = true,
            SelectMode = Tree.SelectModeEnum.Single,
            CustomMinimumSize = new Vector2(0, 155),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _charMeshPartsTree.ItemEdited += OnBaselineMeshPartTreeItemEdited;
        _charMeshPartsSection.AddChild(_charMeshPartsTree);

        _charMeshPartsToggleBtn.Pressed += () =>
        {
            _meshPartsExpanded = !_meshPartsExpanded;
            _charMeshFilterEdit.Visible = _meshPartsExpanded;
            _charMeshPresetsBox.Visible = _meshPartsExpanded && _currentMeshPresets.Count > 0;
            _charMeshPartsTree.Visible = _meshPartsExpanded;
            UpdateMeshPartsHeaderText();
        };

        AddChild(_charMeshPartsSection);
        AddChild(new HSeparator());

        // Character-to-Character Contact Physics
        AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.contact_section_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _charContactStatusLabel = new Label
        {
            Text = Loc.T("sequencer_inspector.contact_status_disabled"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        AddChild(_charContactStatusLabel);

        _charContactEnabledCheck = new CheckBox
        {
            Text = Loc.T("sequencer_inspector.contact_enabled"),
            TooltipText = Loc.T("sequencer_inspector.contact_enabled_tooltip")
        };
        _charContactEnabledCheck.Toggled += _ => ApplyCharacterFromUi();
        AddChild(_charContactEnabledCheck);

        _charContactDetailsBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        AddChild(_charContactDetailsBox);

        _charContactModeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charContactModeOption.AddItem(Loc.T("sequencer_inspector.contact_mode_three_tier"), 0);
        _charContactModeOption.AddItem(Loc.T("sequencer_inspector.contact_mode_recoil_only"), 1);
        _charContactModeOption.AddItem(Loc.T("sequencer_inspector.contact_mode_full_ragdoll"), 2);
        _charContactModeOption.AddItem(Loc.T("sequencer_inspector.contact_mode_kinematic"), 3);
        _charContactModeOption.ItemSelected += _ => ApplyCharacterFromUi();
        _charContactDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.contact_reaction_mode"), _charContactModeOption));

        var contactPresetsRow = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var fighterPresetBtn = new Button { Text = Loc.T("sequencer_inspector.contact_preset_fighter") };
        fighterPresetBtn.Pressed += () => ApplyContactPhysicsPreset(new CharacterContactPhysicsSettings { Enabled = true });
        contactPresetsRow.AddChild(fighterPresetBtn);

        var strikerPresetBtn = new Button { Text = Loc.T("sequencer_inspector.contact_preset_striker") };
        strikerPresetBtn.Pressed += () => ApplyContactPhysicsPreset(new CharacterContactPhysicsSettings
        {
            Enabled = true,
            ReactionMode = ContactPhysicsReactionMode.KinematicOnly,
            MassKg = 95f,
            ImpactMultiplier = 2.0f
        });
        contactPresetsRow.AddChild(strikerPresetBtn);

        var glassPresetBtn = new Button { Text = Loc.T("sequencer_inspector.contact_preset_glass") };
        glassPresetBtn.Pressed += () => ApplyContactPhysicsPreset(new CharacterContactPhysicsSettings
        {
            Enabled = true,
            ReactionMode = ContactPhysicsReactionMode.ThreeTier,
            MassKg = 55f,
            RecoilSpeedThreshold = 0.9f,
            KnockdownImpulseThreshold = 1.9f,
            RecoilMuscleStiffness = 0.40f
        });
        contactPresetsRow.AddChild(glassPresetBtn);

        var bumpPresetBtn = new Button { Text = Loc.T("sequencer_inspector.contact_preset_bump") };
        bumpPresetBtn.Pressed += () => ApplyContactPhysicsPreset(new CharacterContactPhysicsSettings
        {
            Enabled = true,
            ReactionMode = ContactPhysicsReactionMode.ActiveRecoilOnly,
            ImpactMultiplier = 0.75f,
            RecoilSpeedThreshold = 1.6f,
            RecoilMuscleStiffness = 0.80f,
            RecoverySeconds = 0.45f
        });
        contactPresetsRow.AddChild(bumpPresetBtn);
        _charContactDetailsBox.AddChild(contactPresetsRow);

        _charContactMassSpin = new SpinBox { MinValue = 15.0, MaxValue = 300.0, Step = 5.0, Format = "%s kg" };
        _charContactMassSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charContactDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.contact_mass"), _charContactMassSpin));

        _charContactImpactSpin = new SpinBox { MinValue = 0.1, MaxValue = 5.0, Step = 0.05, Format = "%s x" };
        _charContactImpactSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charContactDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.contact_impact_mult"), _charContactImpactSpin));

        _charContactRecoilSpeedSpin = new SpinBox { MinValue = 0.1, MaxValue = 15.0, Step = 0.1, Format = "%s m/s" };
        _charContactRecoilSpeedSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charContactDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.contact_recoil_speed"), _charContactRecoilSpeedSpin));

        _charContactKnockdownSpin = new SpinBox { MinValue = 0.3, MaxValue = 25.0, Step = 0.1, Format = "%s m/s" };
        _charContactKnockdownSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charContactDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.contact_knockdown_thresh"), _charContactKnockdownSpin));

        _charContactStiffnessSpin = new SpinBox { MinValue = 0.05, MaxValue = 1.0, Step = 0.05 };
        _charContactStiffnessSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charContactDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.contact_recoil_stiffness"), _charContactStiffnessSpin));

        _charContactRecoverySpin = new SpinBox { MinValue = 0.1, MaxValue = 5.0, Step = 0.05, Format = "%s s" };
        _charContactRecoverySpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charContactDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.contact_recovery"), _charContactRecoverySpin));

        _charContactHoldKnockdownCheck = new CheckBox { Text = Loc.T("sequencer_inspector.contact_hold_knockdown") };
        _charContactHoldKnockdownCheck.Toggled += _ => ApplyCharacterFromUi();
        _charContactDetailsBox.AddChild(_charContactHoldKnockdownCheck);

        _charContactKnockdownDurSpin = new SpinBox { MinValue = 0.25, MaxValue = 20.0, Step = 0.25, Format = "%s s" };
        _charContactKnockdownDurSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charContactDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.contact_knockdown_dur"), _charContactKnockdownDurSpin));

        _charContactIgnoreSyncCheck = new CheckBox { Text = Loc.T("sequencer_inspector.contact_ignore_sync") };
        _charContactIgnoreSyncCheck.Toggled += _ => ApplyCharacterFromUi();
        _charContactDetailsBox.AddChild(_charContactIgnoreSyncCheck);

        _charRebakeContactBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.rebake_contact"),
            TooltipText = Loc.T("sequencer_inspector.rebake_contact_tooltip")
        };
        _charRebakeContactBtn.Pressed += () => Context.RequestRebakeContactPhysics();
        _charContactDetailsBox.AddChild(_charRebakeContactBtn);

        AddChild(new HSeparator());

        // Soft-Tissue / Flesh Physics
        AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.soft_tissue_section_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _charSoftTissueStatusLabel = new Label
        {
            Text = Loc.T("sequencer_inspector.soft_tissue_status_disabled_boneless"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        AddChild(_charSoftTissueStatusLabel);

        _charSoftTissueEnabledCheck = new CheckBox
        {
            Text = Loc.T("sequencer_inspector.soft_tissue_enabled"),
            TooltipText = Loc.T("sequencer_inspector.soft_tissue_enabled_tooltip")
        };
        _charSoftTissueEnabledCheck.Toggled += _ => ApplyCharacterFromUi();
        AddChild(_charSoftTissueEnabledCheck);

        _charSoftTissueDetailsBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        AddChild(_charSoftTissueDetailsBox);

        var stPresetsRow = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var naturalStBtn = new Button { Text = Loc.T("sequencer_inspector.soft_tissue_preset_natural") };
        naturalStBtn.Pressed += () => ApplySoftTissuePreset(SoftTissuePreset.Natural);
        stPresetsRow.AddChild(naturalStBtn);

        var firmStBtn = new Button { Text = Loc.T("sequencer_inspector.soft_tissue_preset_firm") };
        firmStBtn.Pressed += () => ApplySoftTissuePreset(SoftTissuePreset.Firm);
        stPresetsRow.AddChild(firmStBtn);

        var softStBtn = new Button { Text = Loc.T("sequencer_inspector.soft_tissue_preset_soft") };
        softStBtn.Pressed += () => ApplySoftTissuePreset(SoftTissuePreset.Soft);
        stPresetsRow.AddChild(softStBtn);

        var stylizedStBtn = new Button { Text = Loc.T("sequencer_inspector.soft_tissue_preset_stylized") };
        stylizedStBtn.Pressed += () => ApplySoftTissuePreset(SoftTissuePreset.Stylized);
        stPresetsRow.AddChild(stylizedStBtn);

        var subtleStBtn = new Button { Text = Loc.T("sequencer_inspector.soft_tissue_preset_subtle") };
        subtleStBtn.Pressed += () => ApplySoftTissuePreset(SoftTissuePreset.Subtle);
        stPresetsRow.AddChild(subtleStBtn);
        _charSoftTissueDetailsBox.AddChild(stPresetsRow);

        _charSoftTissueIntensitySpin = new SpinBox { MinValue = 0.0, MaxValue = 2.5, Step = 0.05, Value = 1.0, Format = "%s x" };
        _charSoftTissueIntensitySpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charSoftTissueDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.soft_tissue_intensity"), _charSoftTissueIntensitySpin));

        _charSoftTissueCompressionSpin = new SpinBox { MinValue = 0.0, MaxValue = 2.0, Step = 0.05, Value = 1.0, Format = "%s x" };
        _charSoftTissueCompressionSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charSoftTissueDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.soft_tissue_compression"), _charSoftTissueCompressionSpin));

        _charSoftTissueFpsSpin = new SpinBox { MinValue = 24, MaxValue = 120, Step = 6, Value = 60, Format = "%s Hz" };
        _charSoftTissueFpsSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charSoftTissueDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_bake_rate"), _charSoftTissueFpsSpin));

        var stColRow = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charSoftTissueCollideArmsCheck = new CheckBox { Text = Loc.T("sequencer_inspector.soft_tissue_collide_arms") };
        _charSoftTissueCollideArmsCheck.Toggled += _ => ApplyCharacterFromUi();
        stColRow.AddChild(_charSoftTissueCollideArmsCheck);

        _charSoftTissueCollidePropsCheck = new CheckBox { Text = Loc.T("sequencer_inspector.soft_tissue_collide_props") };
        _charSoftTissueCollidePropsCheck.Toggled += _ => ApplyCharacterFromUi();
        stColRow.AddChild(_charSoftTissueCollidePropsCheck);

        _charSoftTissueCollideCharsCheck = new CheckBox { Text = Loc.T("sequencer_inspector.soft_tissue_collide_chars") };
        _charSoftTissueCollideCharsCheck.Toggled += _ => ApplyCharacterFromUi();
        stColRow.AddChild(_charSoftTissueCollideCharsCheck);
        _charSoftTissueDetailsBox.AddChild(stColRow);

        _charSoftTissueFallbackOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charSoftTissueFallbackOption.AddItem(Loc.T("sequencer_inspector.soft_tissue_fallback_auto"), 0);
        _charSoftTissueFallbackOption.AddItem(Loc.T("sequencer_inspector.soft_tissue_fallback_off"), 1);
        _charSoftTissueFallbackOption.AddItem(Loc.T("sequencer_inspector.soft_tissue_fallback_force"), 2);
        _charSoftTissueFallbackOption.ItemSelected += _ => ApplyCharacterFromUi();
        _charSoftTissueDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.soft_tissue_fallback_mode"), _charSoftTissueFallbackOption));

        _charSoftTissueFallbackIntensitySpin = new SpinBox { MinValue = 0.0, MaxValue = 2.0, Step = 0.05, Value = 0.75, Format = "%s x" };
        _charSoftTissueFallbackIntensitySpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charSoftTissueDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.soft_tissue_fallback_intensity"), _charSoftTissueFallbackIntensitySpin));

        _charSoftTissueRegionOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charSoftTissueRegionOption.AddItem(Loc.T("sequencer_inspector.soft_tissue_region_breasts"), 0);
        _charSoftTissueRegionOption.AddItem(Loc.T("sequencer_inspector.soft_tissue_region_glutes"), 1);
        _charSoftTissueRegionOption.AddItem(Loc.T("sequencer_inspector.soft_tissue_region_belly"), 2);
        _charSoftTissueRegionOption.AddItem(Loc.T("sequencer_inspector.soft_tissue_region_thighs"), 3);
        _charSoftTissueRegionOption.AddItem(Loc.T("sequencer_inspector.soft_tissue_region_custom"), 4);
        _charSoftTissueRegionOption.ItemSelected += idx =>
        {
            if (idx >= 0 && idx < SoftTissueRegionOrder.Length)
            {
                _selectedSoftTissueRegion = SoftTissueRegionOrder[idx];
                RefreshSoftTissueRegionFields();
            }
        };
        _charSoftTissueDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.soft_tissue_region"), _charSoftTissueRegionOption));

        _charSoftTissueRegionEnabledCheck = new CheckBox { Text = Loc.T("sequencer_inspector.soft_tissue_region_enabled") };
        _charSoftTissueRegionEnabledCheck.Toggled += _ => ApplyCharacterFromUi();
        _charSoftTissueDetailsBox.AddChild(_charSoftTissueRegionEnabledCheck);

        _charSoftTissueRegionStiffnessSpin = new SpinBox { MinValue = 0.1, MaxValue = 5.0, Step = 0.05, Format = "%s x" };
        _charSoftTissueRegionStiffnessSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charSoftTissueDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_stiffness"), _charSoftTissueRegionStiffnessSpin));

        _charSoftTissueRegionDampingSpin = new SpinBox { MinValue = 0.05, MaxValue = 3.0, Step = 0.05, Format = "%s x" };
        _charSoftTissueRegionDampingSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charSoftTissueDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.soft_tissue_damping"), _charSoftTissueRegionDampingSpin));

        _charSoftTissueRegionBounceSpin = new SpinBox { MinValue = 0.0, MaxValue = 2.5, Step = 0.05, Format = "%s x" };
        _charSoftTissueRegionBounceSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charSoftTissueDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.soft_tissue_bounce"), _charSoftTissueRegionBounceSpin));

        _charSoftTissueRegionGravitySpin = new SpinBox { MinValue = 0.0, MaxValue = 2.5, Step = 0.05, Format = "%s x" };
        _charSoftTissueRegionGravitySpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charSoftTissueDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.soft_tissue_gravity_sag"), _charSoftTissueRegionGravitySpin));

        _charSoftTissueRegionSquashSpin = new SpinBox { MinValue = 0.0, MaxValue = 2.0, Step = 0.05, Format = "%s x" };
        _charSoftTissueRegionSquashSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charSoftTissueDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.soft_tissue_squash_stretch"), _charSoftTissueRegionSquashSpin));

        _charSoftTissueRegionAngleSpin = new SpinBox { MinValue = 0.0, MaxValue = 45.0, Step = 1.0, Format = "%s deg" };
        _charSoftTissueRegionAngleSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charSoftTissueDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.soft_tissue_max_angle"), _charSoftTissueRegionAngleSpin));

        _charSoftTissueCustomBonesEdit = new LineEdit
        {
            PlaceholderText = Loc.T("sequencer_inspector.soft_tissue_custom_bones_placeholder"),
            TooltipText = Loc.T("sequencer_inspector.soft_tissue_custom_bones_tooltip"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _charSoftTissueCustomBonesEdit.TextSubmitted += _ => ApplyCharacterFromUi();
        _charSoftTissueCustomBonesEdit.FocusExited += ApplyCharacterFromUi;
        _charSoftTissueDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.soft_tissue_custom_bones"), _charSoftTissueCustomBonesEdit));

        _charSoftTissueBonesSection = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _charSoftTissueBonesToggleBtn = new Button
        {
            Flat = true,
            Alignment = HorizontalAlignment.Left,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _charSoftTissueBonesSection.AddChild(_charSoftTissueBonesToggleBtn);

        _charSoftTissueBonesTree = new Tree
        {
            Columns = 1,
            HideRoot = true,
            SelectMode = Tree.SelectModeEnum.Single,
            CustomMinimumSize = new Vector2(0, 120),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _charSoftTissueBonesTree.ItemEdited += OnSoftTissueBoneTreeItemEdited;
        _charSoftTissueBonesToggleBtn.Pressed += () =>
        {
            _softTissueBonesExpanded = !_softTissueBonesExpanded;
            _charSoftTissueBonesTree.Visible = _softTissueBonesExpanded;
            UpdateSoftTissueBonesHeaderText();
        };
        _charSoftTissueBonesSection.AddChild(_charSoftTissueBonesTree);
        _charSoftTissueDetailsBox.AddChild(_charSoftTissueBonesSection);

        _charRebakeSoftTissueBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.soft_tissue_rebake"),
            TooltipText = Loc.T("sequencer_inspector.soft_tissue_rebake_tooltip")
        };
        _charRebakeSoftTissueBtn.Pressed += () =>
        {
            if (Selection.TrackId is string tid)
                Context.RequestRebakeSoftTissue(tid);
        };
        _charSoftTissueDetailsBox.AddChild(_charRebakeSoftTissueBtn);

        AddChild(new HSeparator());

        // Facial Expression, Eye Look-At & Auto-Blink
        _expressionSettings = new CharacterExpressionSettingsSubsection(context, ApplyCharacterFromUi);
        AddChild(_expressionSettings);

        AddChild(new HSeparator());

        // Foot-Locking / Ground Contact
        _charFootLockEnabledCheck = new CheckBox { Text = Loc.T("sequencer_inspector.foot_locking_enabled") };
        AddChild(_charFootLockEnabledCheck);

        _charFootLockBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _charFootLockEnabledCheck.Toggled += on =>
        {
            _charFootLockBox.Visible = on;
            ApplyCharacterFromUi();
        };
        _charFootLockGroundSpin = new SpinBox { MinValue = -20.0, MaxValue = 20.0, Step = 0.02, Value = 0.0, Format = "%s m" };
        _charFootLockGroundSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charFootLockBox.AddChild(MakeRow(Loc.T("sequencer_inspector.foot_locking_ground_height"), _charFootLockGroundSpin));

        _charFootLockLiftSpin = new SpinBox { MinValue = 0.01, MaxValue = 0.50, Step = 0.01, Value = 0.08, Format = "%s m" };
        _charFootLockLiftSpin.ValueChanged += _ => ApplyCharacterFromUi();
        _charFootLockBox.AddChild(MakeRow(Loc.T("sequencer_inspector.foot_locking_lift_threshold"), _charFootLockLiftSpin));
        AddChild(_charFootLockBox);

        AddChild(new HSeparator());

        // Custom Shaders (.gdshader)
        _charCustomShaders = new CustomShaderInspectorSection(History, CustomShaderTargetKind.Character);
        _charCustomShaders.ReloadShaderFilesRequested += () => Context.RequestReloadCustomShaders();
        _charCustomShaders.ShaderStatusProvider = id => Context.CustomShaderStatusProvider?.Invoke(id);
        AddChild(_charCustomShaders);

        AddChild(new HSeparator());

        _addCharExprCueBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.add_expr_cue"),
            TooltipText = Loc.T("sequencer_inspector.add_expr_cue_tooltip")
        };
        _addCharExprCueBtn.Pressed += () =>
        {
            if (Selection.TrackId is string tid)
                Context.RequestAddCharacterExpressionCue(tid);
        };
        AddChild(_addCharExprCueBtn);

        _addCharStateCueBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.add_part_cue"),
            TooltipText = Loc.T("sequencer_inspector.add_part_cue_tooltip")
        };
        _addCharStateCueBtn.Pressed += () =>
        {
            if (Selection.TrackId is string tid)
                Context.RequestAddCharacterStateCue(tid);
        };
        AddChild(_addCharStateCueBtn);

        _addCharRagdollSpanBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.add_ragdoll_span"),
            TooltipText = Loc.T("sequencer_inspector.add_ragdoll_span_tooltip")
        };
        _addCharRagdollSpanBtn.Pressed += () =>
        {
            if (Selection.TrackId is string tid)
                Context.RequestAddCharacterRagdollSpan(tid);
        };
        AddChild(_addCharRagdollSpanBtn);

        _addCharLayerBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.add_layer_button"),
            TooltipText = Loc.T("timeline.add_layer_tooltip")
        };
        _addCharLayerBtn.Pressed += () =>
        {
            if (Selection.TrackId is string tid)
                Context.RequestAddTimelineLayer(tid);
        };
        AddChild(_addCharLayerBtn);

        _saveCharPosePresetBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.save_pose_preset"),
            TooltipText = Loc.T("sequencer_inspector.save_pose_preset_tooltip")
        };
        _saveCharPosePresetBtn.Pressed += () =>
        {
            if (Selection.TrackId is string tid)
                Context.RequestSaveCharacterPosePreset(tid);
        };
        AddChild(_saveCharPosePresetBtn);

        _removeCharBtn = new Button { Text = Loc.T("sequencer_inspector.remove_char_track") };
        _removeCharBtn.Pressed += () =>
        {
            if (Project is not null && Selection.TrackId is string tid && Project.CharacterTracks.Count > 1)
            {
                History.Execute(new RemoveCharacterTrackCommand(Project, tid));
                Context.NotifySelectionDeleted();
            }
        };
        AddChild(_removeCharBtn);
    }

    public override void Refresh()
    {
        if (Project is null || Selection.TrackId is not string tid)
        {
            Context.ShowEmpty();
            return;
        }

        var track = Project.TryGetCharacterTrack(tid);
        if (track is null)
        {
            Context.ShowEmpty();
            return;
        }

        Context.SetHeader(Loc.Format("sequencer_inspector.header_character", track.DisplayName));
        Visible = true;

        var playhead = Context.GetPlayheadTime();
        var liveTransform = Context.EvaluationSampleProvider?.Invoke() is TimelineEvaluationSample sample &&
                            sample.CharactersByTrackId.TryGetValue(track.TrackId, out var evalChar)
            ? evalChar.WorldTransform
            : TransformCueEvaluator.EvaluateStaticTransform(track.InitialTransform, track.TransformCues, playhead);
        UpdateTransformCueHintRow(_charTransformCueHintRow, _charTransformCueHintLabel, playhead);

        _charNameEdit.Text = track.DisplayName;
        _charBodyTypesEdit.Text = BodyTypeCompatibility.FormatCsv(track.BodyTypes);
        var overrideCount = track.BoneMappingOverrides?.Count ?? 0;
        _charRemapBonesBtn.Text = overrideCount > 0
            ? Loc.Format("bone_remap.inspector_btn_count", overrideCount)
            : Loc.T("bone_remap.inspector_btn");
        _charWeightSpin.Value = track.GetEffectiveWeightKg();
        _charOffsetSpin.Value = track.StartOffsetSeconds;
        _charPosXSpin.Value = liveTransform.Position.X;
        _charPosYSpin.Value = liveTransform.Position.Y;
        _charPosZSpin.Value = liveTransform.Position.Z;
        _charPitchSpin.Value = liveTransform.PitchDegrees;
        _charYawSpin.Value = liveTransform.YawDegrees;
        _charRollSpin.Value = liveTransform.RollDegrees;

        var fl = track.FootLocking;
        var flEnabled = fl is { Enabled: true };
        _charFootLockEnabledCheck.ButtonPressed = flEnabled;
        _charFootLockBox.Visible = flEnabled;
        _charFootLockGroundSpin.Value = fl?.GroundHeight ?? 0.0f;
        _charFootLockLiftSpin.Value = fl?.LiftHeightThreshold ?? 0.08f;
        _charScaleSpin.Value = liveTransform.Scale;
        _charLoopCheck.ButtonPressed = track.LoopTrack;
        _charRootMotionCheck.ButtonPressed = track.EnableRootMotion;
        _charScaleRootMotionCheck.ButtonPressed = track.ScaleRootMotionWithCharacterScale;
        _charVisibleCheck.ButtonPressed = track.Visible;
        _charMutedCheck.ButtonPressed = track.Muted;

        var sm = track.SecondaryMotion ?? new SecondaryMotionSettings();
        _charPhysicsEnabledCheck.ButtonPressed = sm.Enabled;
        _charPhysicsStiffnessSpin.Value = sm.StiffnessScale;
        _charPhysicsGravitySpin.Value = sm.GravityScale;
        _charPhysicsDragSpin.Value = sm.DragScale;
        _charPhysicsWindXSpin.Value = sm.WindVelocity.X;
        _charPhysicsWindZSpin.Value = sm.WindVelocity.Z;
        _charPhysicsTurbulenceSpin.Value = sm.WindTurbulence;
        _charPhysicsFpsSpin.Value = sm.SimulationFps;

        var physStatus = Context.SecondaryMotionStatusProvider?.Invoke(track.TrackId);
        if (physStatus is { HasSimulationData: true } activeStatus)
        {
            var enabledChainsCount = activeStatus.Chains.Count(c => !sm.IsChainDisabled(c.Name));
            var bakeText = activeStatus.IsBaked
                ? $"Baked {activeStatus.BakedFrameCount}f @ {activeStatus.BakedFps:0}Hz"
                : sm.Enabled ? (enabledChainsCount > 0 ? "Auto-bake pending" : "All parts off") : "Disabled";
            _charPhysicsStatusLabel.Text = Loc.Format("sequencer_inspector.spring_status_detail", activeStatus.SourceFormat, enabledChainsCount, activeStatus.ChainCount, activeStatus.JointCount, activeStatus.ColliderCount, bakeText);
            WorkspaceThemeManager.SetLabelColor(_charPhysicsStatusLabel, WorkspaceThemeManager.CurrentPalette.SeveritySuccess);
            _charRebakePhysicsBtn.Disabled = !sm.Enabled || enabledChainsCount == 0;
            RebuildPhysicsChainsTree(activeStatus.Chains, sm);
        }
        else
        {
            _charPhysicsStatusLabel.Text = Loc.T("sequencer_inspector.spring_none_detail");
            WorkspaceThemeManager.SetLabelColor(_charPhysicsStatusLabel, WorkspaceThemeManager.CurrentPalette.TextSecondary);
            _charRebakePhysicsBtn.Disabled = true;
            _currentPhysicsChains = [];
            _charPhysicsChainsSection.Visible = false;
        }

        if (physStatus is SecondaryMotionActorStatus actorStatus && actorStatus.MeshPartNames.Count > 0)
        {
            RebuildBaselineMeshPartsTree(actorStatus.MeshPartNames, actorStatus.MeshPartPresets, track);
        }
        else
        {
            _currentMeshParts = [];
            _currentMeshPresets = [];
            _charMeshPartsSection.Visible = false;
        }

        var contact = track.ContactPhysics ?? new CharacterContactPhysicsSettings();
        _charContactEnabledCheck.ButtonPressed = contact.Enabled;
        _charContactDetailsBox.Visible = contact.Enabled;
        var modeIdx = Array.IndexOf(ContactReactionModeOrder, contact.ReactionMode);
        _charContactModeOption.Selected = modeIdx >= 0 ? modeIdx : 0;
        _charContactMassSpin.Value = contact.MassKg;
        _charContactImpactSpin.Value = contact.ImpactMultiplier;
        _charContactRecoilSpeedSpin.Value = contact.RecoilSpeedThreshold;
        _charContactKnockdownSpin.Value = contact.KnockdownImpulseThreshold;
        _charContactStiffnessSpin.Value = contact.RecoilMuscleStiffness;
        _charContactRecoverySpin.Value = contact.RecoverySeconds;
        _charContactHoldKnockdownCheck.ButtonPressed = contact.HoldKnockdownUntilEnd;
        _charContactKnockdownDurSpin.Value = contact.KnockdownDurationSeconds;
        _charContactKnockdownDurSpin.Editable = !contact.HoldKnockdownUntilEnd;
        _charContactIgnoreSyncCheck.ButtonPressed = contact.IgnoreSyncedPartners;

        var palette = WorkspaceThemeManager.CurrentPalette;
        if (!contact.Enabled)
        {
            _charContactStatusLabel.Text = Loc.T("sequencer_inspector.contact_status_disabled");
            WorkspaceThemeManager.SetLabelColor(_charContactStatusLabel, palette.TextSecondary);
        }
        else if (Project.CharacterTracks.Count < 2)
        {
            _charContactStatusLabel.Text = Loc.T("sequencer_inspector.contact_status_single");
            WorkspaceThemeManager.SetLabelColor(_charContactStatusLabel, palette.SeverityWarning);
        }
        else if (physStatus is SecondaryMotionActorStatus csParent && csParent.ContactPhysicsStatus.IsBaked)
        {
            var cs = csParent.ContactPhysicsStatus;
            if (cs.ReceivedImpactCount > 0)
            {
                _charContactStatusLabel.Text = Loc.Format(
                    "sequencer_inspector.contact_status_baked_hits",
                    cs.ReceivedImpactCount,
                    cs.BumpCount,
                    cs.RecoilCount,
                    cs.KnockdownCount,
                    cs.SceneImpactCount);
                WorkspaceThemeManager.SetLabelColor(_charContactStatusLabel, palette.SeverityWarning);
            }
            else
            {
                _charContactStatusLabel.Text = Loc.Format("sequencer_inspector.contact_status_baked_none", cs.SceneImpactCount);
                WorkspaceThemeManager.SetLabelColor(_charContactStatusLabel, palette.SeveritySuccess);
            }
        }
        else
        {
            _charContactStatusLabel.Text = Loc.T("sequencer_inspector.contact_status_pending");
            WorkspaceThemeManager.SetLabelColor(_charContactStatusLabel, palette.TextSecondary);
        }

        var st = track.SoftTissue ?? new CharacterSoftTissueSettings();
        _charSoftTissueEnabledCheck.ButtonPressed = st.Enabled;
        _charSoftTissueDetailsBox.Visible = st.Enabled;
        _charSoftTissueIntensitySpin.Value = st.GlobalIntensity;
        _charSoftTissueCompressionSpin.Value = st.CompressionStrength;
        _charSoftTissueFpsSpin.Value = st.SimulationFps;
        _charSoftTissueCollideArmsCheck.ButtonPressed = st.CollideWithSelfArms;
        _charSoftTissueCollidePropsCheck.ButtonPressed = st.CollideWithProps;
        _charSoftTissueCollideCharsCheck.ButtonPressed = st.CollideWithOtherCharacters;
        var fbIdx = Array.IndexOf(SoftTissueFallbackModeOrder, st.BonelessFallbackMode);
        _charSoftTissueFallbackOption.Selected = fbIdx >= 0 ? fbIdx : 0;
        _charSoftTissueFallbackIntensitySpin.Value = st.BonelessFallbackIntensity;
        var regIdx = Array.IndexOf(SoftTissueRegionOrder, _selectedSoftTissueRegion);
        _charSoftTissueRegionOption.Selected = regIdx >= 0 ? regIdx : 0;
        ApplyRegionSettingsToSpinners(st.GetRegionSettings(_selectedSoftTissueRegion));
        _charSoftTissueCustomBonesEdit.Text = st.CustomBoneNames is { Count: > 0 }
            ? string.Join(", ", st.CustomBoneNames)
            : string.Empty;

        var stStatus = physStatus is SecondaryMotionActorStatus stParent ? stParent.SoftTissueStatus : default;
        if (!st.Enabled)
        {
            _charSoftTissueStatusLabel.Text = stStatus.DiscoveredBoneCount > 0
                ? Loc.Format("sequencer_inspector.soft_tissue_status_disabled_bones", stStatus.DiscoveredBoneCount)
                : Loc.T("sequencer_inspector.soft_tissue_status_disabled_boneless");
            WorkspaceThemeManager.SetLabelColor(_charSoftTissueStatusLabel, palette.TextSecondary);
        }
        else if (stStatus.IsBaked)
        {
            if (stStatus.BakedBoneCount > 0 && stStatus.BakedVirtualZoneCount > 0)
            {
                _charSoftTissueStatusLabel.Text = Loc.Format(
                    "sequencer_inspector.soft_tissue_status_baked_hybrid",
                    stStatus.BakedFrameCount,
                    MathF.Round(stStatus.BakedFps),
                    stStatus.BakedBoneCount,
                    stStatus.BakedVirtualZoneCount,
                    stStatus.ColliderContactCount);
            }
            else if (stStatus.BakedBoneCount > 0)
            {
                _charSoftTissueStatusLabel.Text = Loc.Format(
                    "sequencer_inspector.soft_tissue_status_baked_bones",
                    stStatus.BakedFrameCount,
                    MathF.Round(stStatus.BakedFps),
                    stStatus.BakedBoneCount,
                    stStatus.ColliderContactCount);
            }
            else if (stStatus.UsingBlendShapeFallback)
            {
                _charSoftTissueStatusLabel.Text = Loc.Format(
                    "sequencer_inspector.soft_tissue_status_baked_blendshape",
                    stStatus.BakedFrameCount,
                    MathF.Round(stStatus.BakedFps),
                    stStatus.BakedVirtualZoneCount,
                    stStatus.ColliderContactCount);
            }
            else
            {
                _charSoftTissueStatusLabel.Text = Loc.Format(
                    "sequencer_inspector.soft_tissue_status_baked_shader",
                    stStatus.BakedFrameCount,
                    MathF.Round(stStatus.BakedFps),
                    stStatus.BakedVirtualZoneCount,
                    stStatus.ColliderContactCount);
            }

            WorkspaceThemeManager.SetLabelColor(_charSoftTissueStatusLabel, palette.SeveritySuccess);
        }
        else
        {
            _charSoftTissueStatusLabel.Text = Loc.T("sequencer_inspector.soft_tissue_status_pending");
            WorkspaceThemeManager.SetLabelColor(_charSoftTissueStatusLabel, palette.SeverityWarning);
        }

        RebuildSoftTissueBonesTree(stStatus.Bones ?? [], st);
        _expressionSettings.Refresh(track);
        _charCustomShaders.Bind(Project, track.TrackId, _currentMeshParts);

        _removeCharBtn.Disabled = Project.CharacterTracks.Count <= 1;
    }

    private void ApplyCharacterFromUi()
    {
        if (SuppressEvents || Project is null || Selection.TrackId is not string tid)
            return;

        var existing = Project.TryGetCharacterTrack(tid);
        if (existing is null)
            return;

        var name = string.IsNullOrWhiteSpace(_charNameEdit.Text) ? existing.DisplayName : _charNameEdit.Text.Trim();
        var bodyTypes = BodyTypeCompatibility.ParseCsv(_charBodyTypesEdit.Text);
        var bodyTypesChanged = !existing.BodyTypes.SequenceEqual(bodyTypes, StringComparer.Ordinal);
        var weightVal = (float)_charWeightSpin.Value;
        var effectiveCurrentWeight = existing.GetEffectiveWeightKg();
        float? updatedWeightKg = MathF.Abs(weightVal - effectiveCurrentWeight) > 0.05f
            ? weightVal
            : existing.WeightKg;
        var updated = existing with
        {
            DisplayName = name,
            BodyTypes = bodyTypesChanged ? bodyTypes : existing.BodyTypes,
            WeightKg = updatedWeightKg,
            StartOffsetSeconds = (float)_charOffsetSpin.Value,
            InitialTransform = TransformCueEvaluator.NormalizeCueTime(Context.GetPlayheadTime()) <= 0f
                ? new SceneTransform(
                    position: new SceneVec3((float)_charPosXSpin.Value, (float)_charPosYSpin.Value, (float)_charPosZSpin.Value),
                    yawDegrees: (float)_charYawSpin.Value,
                    scale: (float)_charScaleSpin.Value,
                    pitchDegrees: (float)_charPitchSpin.Value,
                    rollDegrees: (float)_charRollSpin.Value)
                : existing.InitialTransform,
            LoopTrack = _charLoopCheck.ButtonPressed,
            EnableRootMotion = _charRootMotionCheck.ButtonPressed,
            ScaleRootMotionWithCharacterScale = _charScaleRootMotionCheck.ButtonPressed,
            Visible = _charVisibleCheck.ButtonPressed,
            Muted = _charMutedCheck.ButtonPressed,
            FootLocking = _charFootLockEnabledCheck.ButtonPressed
                ? (existing.FootLocking ?? new ModularRender.Core.Rigging.FootLockingSettings()) with
                {
                    Enabled = true,
                    GroundHeight = (float)_charFootLockGroundSpin.Value,
                    LiftHeightThreshold = Math.Clamp((float)_charFootLockLiftSpin.Value, 0.01f, 0.50f)
                }
                : (existing.FootLocking is not null ? existing.FootLocking with { Enabled = false } : null),
            SecondaryMotion = (existing.SecondaryMotion ?? new SecondaryMotionSettings()) with
            {
                Enabled = _charPhysicsEnabledCheck.ButtonPressed,
                StiffnessScale = (float)_charPhysicsStiffnessSpin.Value,
                GravityScale = (float)_charPhysicsGravitySpin.Value,
                DragScale = (float)_charPhysicsDragSpin.Value,
                WindVelocity = new SceneVec3((float)_charPhysicsWindXSpin.Value, existing.SecondaryMotion?.WindVelocity.Y ?? 0f, (float)_charPhysicsWindZSpin.Value),
                WindTurbulence = (float)_charPhysicsTurbulenceSpin.Value,
                SimulationFps = Math.Clamp((int)Math.Round(_charPhysicsFpsSpin.Value), 24, 120)
            },
            ContactPhysics = (existing.ContactPhysics ?? new CharacterContactPhysicsSettings()) with
            {
                Enabled = _charContactEnabledCheck.ButtonPressed,
                ReactionMode = _charContactModeOption.Selected >= 0 && _charContactModeOption.Selected < ContactReactionModeOrder.Length
                    ? ContactReactionModeOrder[_charContactModeOption.Selected]
                    : ContactPhysicsReactionMode.ThreeTier,
                MassKg = (float)_charContactMassSpin.Value,
                ImpactMultiplier = (float)_charContactImpactSpin.Value,
                RecoilSpeedThreshold = (float)_charContactRecoilSpeedSpin.Value,
                KnockdownImpulseThreshold = (float)_charContactKnockdownSpin.Value,
                RecoilMuscleStiffness = (float)_charContactStiffnessSpin.Value,
                RecoverySeconds = (float)_charContactRecoverySpin.Value,
                HoldKnockdownUntilEnd = _charContactHoldKnockdownCheck.ButtonPressed,
                KnockdownDurationSeconds = (float)_charContactKnockdownDurSpin.Value,
                IgnoreSyncedPartners = _charContactIgnoreSyncCheck.ButtonPressed
            },
            SoftTissue = BuildSoftTissueFromUi(existing.SoftTissue ?? new CharacterSoftTissueSettings()),
            ExpressionSettings = _expressionSettings.BuildFromUi(existing.ExpressionSettings ?? new CharacterExpressionSettings())
        };

        var softTissueCustomChanged = !((existing.SoftTissue?.CustomBoneNames ?? []).SequenceEqual(updated.SoftTissue.CustomBoneNames, StringComparer.Ordinal));
        if (bodyTypesChanged || softTissueCustomChanged || updated != existing)
            History.Execute(new UpdateCharacterTrackCommand(Project, updated));
    }

    private CharacterSoftTissueSettings BuildSoftTissueFromUi(CharacterSoftTissueSettings existing)
    {
        var customBones = ParseCsvBoneNames(_charSoftTissueCustomBonesEdit.Text);
        var customUnchanged = (existing.CustomBoneNames ?? []).SequenceEqual(customBones, StringComparer.Ordinal);
        var updatedRegion = existing.GetRegionSettings(_selectedSoftTissueRegion) with
        {
            Enabled = _charSoftTissueRegionEnabledCheck.ButtonPressed,
            Stiffness = (float)_charSoftTissueRegionStiffnessSpin.Value,
            Damping = (float)_charSoftTissueRegionDampingSpin.Value,
            Bounce = (float)_charSoftTissueRegionBounceSpin.Value,
            GravitySag = (float)_charSoftTissueRegionGravitySpin.Value,
            SquashStretch = (float)_charSoftTissueRegionSquashSpin.Value,
            MaxAngleDegrees = (float)_charSoftTissueRegionAngleSpin.Value
        };

        var next = existing with
        {
            Enabled = _charSoftTissueEnabledCheck.ButtonPressed,
            GlobalIntensity = (float)_charSoftTissueIntensitySpin.Value,
            CompressionStrength = (float)_charSoftTissueCompressionSpin.Value,
            SimulationFps = Math.Clamp((int)Math.Round(_charSoftTissueFpsSpin.Value), 24, 120),
            CollideWithSelfArms = _charSoftTissueCollideArmsCheck.ButtonPressed,
            CollideWithProps = _charSoftTissueCollidePropsCheck.ButtonPressed,
            CollideWithOtherCharacters = _charSoftTissueCollideCharsCheck.ButtonPressed,
            BonelessFallbackMode = _charSoftTissueFallbackOption.Selected >= 0 && _charSoftTissueFallbackOption.Selected < SoftTissueFallbackModeOrder.Length
                ? SoftTissueFallbackModeOrder[_charSoftTissueFallbackOption.Selected]
                : SoftTissueFallbackMode.Auto,
            BonelessFallbackIntensity = (float)_charSoftTissueFallbackIntensitySpin.Value,
            CustomBoneNames = customUnchanged ? (existing.CustomBoneNames ?? []) : customBones
        };

        return _selectedSoftTissueRegion switch
        {
            SoftTissueRegion.Breasts => next with { Breasts = updatedRegion },
            SoftTissueRegion.Glutes => next with { Glutes = updatedRegion },
            SoftTissueRegion.Belly => next with { Belly = updatedRegion },
            SoftTissueRegion.Thighs => next with { Thighs = updatedRegion },
            _ => next with { Custom = updatedRegion }
        };
    }

    private void ApplySoftTissuePreset(SoftTissuePreset preset)
    {
        if (Project is null || Selection.TrackId is not string tid)
            return;

        var existing = Project.TryGetCharacterTrack(tid);
        if (existing is null)
            return;

        var prev = existing.SoftTissue ?? new CharacterSoftTissueSettings();
        var presetSettings = CharacterSoftTissueSettings.CreatePreset(preset) with
        {
            CustomBoneNames = prev.CustomBoneNames,
            DisabledBones = prev.DisabledBones,
            SimulationFps = prev.SimulationFps,
            CollideWithSelfArms = prev.CollideWithSelfArms,
            CollideWithProps = prev.CollideWithProps,
            CollideWithOtherCharacters = prev.CollideWithOtherCharacters,
            BonelessFallbackMode = prev.BonelessFallbackMode
        };

        History.Execute(new UpdateCharacterTrackCommand(Project, existing with { SoftTissue = presetSettings }), allowMerge: false);
    }

    private void RefreshSoftTissueRegionFields()
    {
        if (Project is null || Selection.TrackId is not string tid)
            return;

        var track = Project.TryGetCharacterTrack(tid);
        if (track is null)
            return;

        RunSuppressed(() =>
            ApplyRegionSettingsToSpinners((track.SoftTissue ?? new CharacterSoftTissueSettings()).GetRegionSettings(_selectedSoftTissueRegion)));
    }

    private void ApplyRegionSettingsToSpinners(SoftTissueRegionSettings regionCfg)
    {
        _charSoftTissueRegionEnabledCheck.ButtonPressed = regionCfg.Enabled;
        _charSoftTissueRegionStiffnessSpin.Value = regionCfg.Stiffness;
        _charSoftTissueRegionDampingSpin.Value = regionCfg.Damping;
        _charSoftTissueRegionBounceSpin.Value = regionCfg.Bounce;
        _charSoftTissueRegionGravitySpin.Value = regionCfg.GravitySag;
        _charSoftTissueRegionSquashSpin.Value = regionCfg.SquashStretch;
        _charSoftTissueRegionAngleSpin.Value = regionCfg.MaxAngleDegrees;
    }

    private void RebuildSoftTissueBonesTree(IReadOnlyList<SoftTissueBoneInfo> bones, CharacterSoftTissueSettings settings)
    {
        _currentSoftTissueBones = bones;
        _charSoftTissueBonesTree.Clear();

        if (bones.Count == 0)
        {
            _charSoftTissueBonesSection.Visible = false;
            return;
        }

        _charSoftTissueBonesSection.Visible = true;
        _charSoftTissueBonesTree.Visible = _softTissueBonesExpanded;

        RunSuppressed(() =>
        {
            var root = _charSoftTissueBonesTree.CreateItem();
            var palette = WorkspaceThemeManager.CurrentPalette;
            for (var i = 0; i < bones.Count; i++)
            {
                var bone = bones[i];
                var isEnabled = !settings.IsBoneDisabled(bone.BoneName);
                var item = _charSoftTissueBonesTree.CreateItem(root);
                item.SetCellMode(0, TreeItem.TreeCellMode.Check);
                item.SetEditable(0, true);
                item.SetChecked(0, isEnabled);
                item.SetText(0, $"{bone.BoneName} [{bone.Region}]");
                item.SetMetadata(0, bone.BoneName);
                item.SetCustomColor(0, isEnabled ? palette.TextPrimary : palette.TextMuted);
            }

            UpdateSoftTissueBonesHeaderText(settings);
        });
    }

    private void UpdateSoftTissueBonesHeaderText(CharacterSoftTissueSettings? settings = null)
    {
        var st = settings;
        if (st is null && Project is not null && Selection.TrackId is string tid)
            st = Project.TryGetCharacterTrack(tid)?.SoftTissue;

        var total = _currentSoftTissueBones.Count;
        var enabled = st is null ? total : _currentSoftTissueBones.Count(b => !st.IsBoneDisabled(b.BoneName));
        var arrow = _softTissueBonesExpanded ? "v" : ">";
        _charSoftTissueBonesToggleBtn.Text = Loc.Format("sequencer_inspector.soft_tissue_bones_header", arrow, enabled, total);
    }

    private void OnSoftTissueBoneTreeItemEdited()
    {
        if (SuppressEvents || Project is null || Selection.TrackId is not string tid)
            return;

        var edited = _charSoftTissueBonesTree.GetEdited();
        if (edited is null)
            return;

        var existing = Project.TryGetCharacterTrack(tid);
        if (existing is null)
            return;

        var boneName = edited.GetMetadata(0).AsString();
        if (string.IsNullOrWhiteSpace(boneName))
            return;

        var st = existing.SoftTissue ?? new CharacterSoftTissueSettings();
        var disabled = new HashSet<string>(st.DisabledBones ?? [], StringComparer.OrdinalIgnoreCase);
        if (edited.IsChecked(0))
            disabled.Remove(boneName);
        else
            disabled.Add(boneName);

        var updatedList = disabled.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        var updatedTrack = existing with { SoftTissue = st with { DisabledBones = updatedList } };
        History.Execute(new UpdateCharacterTrackCommand(Project, updatedTrack), allowMerge: false);
    }

    private static string[] ParseCsvBoneNames(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv))
            return [];

        return csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private void ApplyContactPhysicsPreset(CharacterContactPhysicsSettings preset)
    {
        if (Project is null || Selection.TrackId is not string tid)
            return;

        var existing = Project.TryGetCharacterTrack(tid);
        if (existing is null)
            return;

        var merged = (existing.ContactPhysics ?? new CharacterContactPhysicsSettings()) with
        {
            Enabled = preset.Enabled,
            ReactionMode = preset.ReactionMode,
            MassKg = preset.MassKg,
            ImpactMultiplier = preset.ImpactMultiplier,
            RecoilSpeedThreshold = preset.RecoilSpeedThreshold,
            KnockdownImpulseThreshold = preset.KnockdownImpulseThreshold,
            RecoilMuscleStiffness = preset.RecoilMuscleStiffness,
            RecoverySeconds = preset.RecoverySeconds,
            HoldKnockdownUntilEnd = preset.HoldKnockdownUntilEnd,
            KnockdownDurationSeconds = preset.KnockdownDurationSeconds,
            IgnoreSyncedPartners = preset.IgnoreSyncedPartners
        };

        History.Execute(new UpdateCharacterTrackCommand(Project, existing with { ContactPhysics = merged }), allowMerge: false);
    }

    private void RebuildPhysicsChainsTree(
        IReadOnlyList<SecondaryMotionChainInfo> chains,
        SecondaryMotionSettings settings)
    {
        _currentPhysicsChains = chains;
        _physicsChainsByCategory.Clear();
        _charPhysicsChainsTree.Clear();

        if (chains.Count == 0)
        {
            _charPhysicsChainsSection.Visible = false;
            return;
        }

        _charPhysicsChainsSection.Visible = true;
        _charPhysicsChainsTree.Visible = _physicsChainsExpanded;
        _charPhysicsChainsSection.Modulate = settings.Enabled
            ? Colors.White
            : new Color(1f, 1f, 1f, 0.68f);

        RunSuppressed(() =>
        {
            var root = _charPhysicsChainsTree.CreateItem();
            var palette = WorkspaceThemeManager.CurrentPalette;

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
                var categoryName = group.Key;
                var items = group.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToArray();
                _physicsChainsByCategory[categoryName] = items.Select(i => i.Name).ToArray();

                var enabledInGroup = items.Count(i => !settings.IsChainDisabled(i.Name));
                var groupItem = _charPhysicsChainsTree.CreateItem(root);
                groupItem.SetCellMode(0, TreeItem.TreeCellMode.Check);
                groupItem.SetEditable(0, true);
                groupItem.SetText(0, $"{categoryName} ({enabledInGroup}/{items.Length})");
                groupItem.SetMetadata(0, $"cat:{categoryName}");
                groupItem.SetCustomColor(0, palette.AccentHover);

                if (enabledInGroup == 0)
                    groupItem.SetChecked(0, false);
                else if (enabledInGroup == items.Length)
                    groupItem.SetChecked(0, true);
                else
                    groupItem.SetIndeterminate(0, true);

                groupItem.Collapsed = _collapsedPhysicsCategories.Contains(categoryName);

                foreach (var chain in items)
                {
                    var isEnabled = !settings.IsChainDisabled(chain.Name);
                    var childItem = _charPhysicsChainsTree.CreateItem(groupItem);
                    childItem.SetCellMode(0, TreeItem.TreeCellMode.Check);
                    childItem.SetEditable(0, true);
                    childItem.SetChecked(0, isEnabled);
                    var jointSuffix = chain.JointCount == 1 ? "1 joint" : $"{chain.JointCount} joints";
                    childItem.SetText(0, $"{chain.Name} ({jointSuffix})");
                    childItem.SetMetadata(0, $"chain:{chain.Name}");
                    childItem.SetCustomColor(0, isEnabled ? palette.TextPrimary : palette.TextMuted);
                }
            }

            UpdatePhysicsChainsHeaderText(settings);
        });
    }

    private void UpdatePhysicsChainsHeaderText(SecondaryMotionSettings? settings = null)
    {
        var sm = settings;
        if (sm is null && Project is not null && Selection.TrackId is string tid)
            sm = Project.TryGetCharacterTrack(tid)?.SecondaryMotion;

        var total = _currentPhysicsChains.Count;
        var enabled = sm is null
            ? total
            : _currentPhysicsChains.Count(c => !sm.IsChainDisabled(c.Name));
        var arrow = _physicsChainsExpanded ? "v" : ">";
        _charPhysicsChainsToggleBtn.Text = Loc.Format("sequencer_inspector.physics_parts_count", arrow, enabled, total);
    }

    private void OnPhysicsChainTreeItemCollapsed(TreeItem item)
    {
        var meta = item.GetMetadata(0).AsString();
        if (string.IsNullOrEmpty(meta) || !meta.StartsWith("cat:", StringComparison.Ordinal))
            return;

        var cat = meta["cat:".Length..];
        if (item.Collapsed)
            _collapsedPhysicsCategories.Add(cat);
        else
            _collapsedPhysicsCategories.Remove(cat);
    }

    private void OnPhysicsChainTreeItemEdited()
    {
        if (SuppressEvents || Project is null || Selection.TrackId is not string tid)
            return;

        var edited = _charPhysicsChainsTree.GetEdited();
        if (edited is null)
            return;

        var existing = Project.TryGetCharacterTrack(tid);
        if (existing is null)
            return;

        var meta = edited.GetMetadata(0).AsString();
        if (string.IsNullOrEmpty(meta))
            return;

        var isChecked = edited.IsChecked(0);
        var sm = existing.SecondaryMotion ?? new SecondaryMotionSettings();
        var disabledSet = new HashSet<string>(sm.DisabledChains ?? [], StringComparer.OrdinalIgnoreCase);

        if (meta.StartsWith("cat:", StringComparison.Ordinal))
        {
            var cat = meta["cat:".Length..];
            if (_physicsChainsByCategory.TryGetValue(cat, out var chainNames))
            {
                foreach (var name in chainNames)
                {
                    if (isChecked)
                        disabledSet.Remove(name);
                    else
                        disabledSet.Add(name);
                }
            }
        }
        else if (meta.StartsWith("chain:", StringComparison.Ordinal))
        {
            var chainName = meta["chain:".Length..];
            if (isChecked)
                disabledSet.Remove(chainName);
            else
                disabledSet.Add(chainName);
        }
        else
        {
            return;
        }

        CommitDisabledPhysicsChains(existing, sm, disabledSet);
    }

    private void SetAllPhysicsChainsEnabled(bool enabled)
    {
        if (SuppressEvents || Project is null || Selection.TrackId is not string tid)
            return;

        var existing = Project.TryGetCharacterTrack(tid);
        if (existing is null || _currentPhysicsChains.Count == 0)
            return;

        var sm = existing.SecondaryMotion ?? new SecondaryMotionSettings();
        var disabledSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!enabled)
        {
            foreach (var c in _currentPhysicsChains)
                disabledSet.Add(c.Name);
        }

        CommitDisabledPhysicsChains(existing, sm, disabledSet);
    }

    private void CommitDisabledPhysicsChains(
        CharacterTrack existing,
        SecondaryMotionSettings sm,
        HashSet<string> disabledSet)
    {
        var sorted = disabledSet.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        var currentSorted = (sm.DisabledChains ?? []).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        if (sorted.SequenceEqual(currentSorted, StringComparer.OrdinalIgnoreCase))
            return;

        var updated = existing with
        {
            SecondaryMotion = sm with { DisabledChains = sorted }
        };
        History.Execute(new UpdateCharacterTrackCommand(Project!, updated), allowMerge: false);
    }

    private void RebuildBaselineMeshPartsFromCurrentTrack()
    {
        if (Project is null || Selection.TrackId is not string tid)
            return;

        if (Project.TryGetCharacterTrack(tid) is CharacterTrack track)
            RebuildBaselineMeshPartsTree(_currentMeshParts, _currentMeshPresets, track);
    }

    private void RebuildBaselineMeshPartsTree(
        IReadOnlyList<string> partNames,
        IReadOnlyList<CharacterMeshPartPreset> presets,
        CharacterTrack track)
    {
        _currentMeshParts = partNames;
        _currentMeshPresets = presets;
        _charMeshPartsTree.Clear();

        if (partNames.Count == 0)
        {
            _charMeshPartsSection.Visible = false;
            return;
        }

        _charMeshPartsSection.Visible = true;
        _charMeshFilterEdit.Visible = _meshPartsExpanded;
        _charMeshPartsTree.Visible = _meshPartsExpanded;

        var hiddenSet = new HashSet<string>(track.HiddenMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
        var filter = _charMeshFilterEdit.Text?.Trim() ?? string.Empty;
        var hasFilter = !string.IsNullOrEmpty(filter);

        foreach (var child in _charMeshPresetsBox.GetChildren())
            child.QueueFree();
        _charMeshPresetsBox.Visible = _meshPartsExpanded && presets.Count > 0;
        foreach (var preset in presets)
        {
            var captured = preset;
            var allHidden = preset.HiddenPartNames.All(p => hiddenSet.Contains(p));
            var btn = new Button
            {
                Text = preset.Name,
                ToggleMode = true,
                ButtonPressed = allHidden,
                TooltipText = Loc.Format("sequencer_inspector.preset_toggle_tooltip", preset.Name, string.Join(", ", preset.HiddenPartNames))
            };
            btn.Toggled += pressed => ToggleBaselineMeshPreset(captured, pressed);
            _charMeshPresetsBox.AddChild(btn);
        }

        RunSuppressed(() =>
        {
            var root = _charMeshPartsTree.CreateItem();
            var palette = WorkspaceThemeManager.CurrentPalette;

            for (var i = 0; i < partNames.Count; i++)
            {
                var partName = partNames[i];
                if (hasFilter && !partName.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    continue;

                var isVisible = !hiddenSet.Contains(partName);
                var item = _charMeshPartsTree.CreateItem(root);
                item.SetCellMode(0, TreeItem.TreeCellMode.Check);
                item.SetEditable(0, true);
                item.SetChecked(0, isVisible);
                item.SetText(0, partName);
                item.SetMetadata(0, partName);
                item.SetCustomColor(0, isVisible ? palette.TextPrimary : palette.TextMuted);
            }

            UpdateMeshPartsHeaderText(track);
        });
    }

    private void UpdateMeshPartsHeaderText(CharacterTrack? track = null)
    {
        var ct = track;
        if (ct is null && Project is not null && Selection.TrackId is string tid)
            ct = Project.TryGetCharacterTrack(tid);

        var hiddenSet = new HashSet<string>(ct?.HiddenMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
        var total = _currentMeshParts.Count;
        var visible = _currentMeshParts.Count(p => !hiddenSet.Contains(p));
        var arrow = _meshPartsExpanded ? "v" : ">";
        _charMeshPartsToggleBtn.Text = Loc.Format("sequencer_inspector.mesh_parts_count", arrow, visible, total);
    }

    private void OnBaselineMeshPartTreeItemEdited()
    {
        if (SuppressEvents || Project is null || Selection.TrackId is not string tid)
            return;

        var edited = _charMeshPartsTree.GetEdited();
        if (edited is null)
            return;

        var existing = Project.TryGetCharacterTrack(tid);
        if (existing is null)
            return;

        var partName = edited.GetMetadata(0).AsString();
        if (string.IsNullOrWhiteSpace(partName))
            return;

        var isVisible = edited.IsChecked(0);
        var hiddenSet = new HashSet<string>(existing.HiddenMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
        if (isVisible)
            hiddenSet.Remove(partName);
        else
            hiddenSet.Add(partName);

        CommitBaselineHiddenMeshParts(existing, hiddenSet);
    }

    private void ToggleBaselineMeshPreset(CharacterMeshPartPreset preset, bool hidePresetParts)
    {
        if (SuppressEvents || Project is null || Selection.TrackId is not string tid)
            return;

        var existing = Project.TryGetCharacterTrack(tid);
        if (existing is null)
            return;

        var hiddenSet = new HashSet<string>(existing.HiddenMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var part in preset.HiddenPartNames)
        {
            if (hidePresetParts)
                hiddenSet.Add(part);
            else
                hiddenSet.Remove(part);
        }

        CommitBaselineHiddenMeshParts(existing, hiddenSet);
    }

    private void ShowAllBaselineMeshParts()
    {
        if (SuppressEvents || Project is null || Selection.TrackId is not string tid)
            return;

        var existing = Project.TryGetCharacterTrack(tid);
        if (existing is null || existing.HiddenMeshParts.Count == 0)
            return;

        CommitBaselineHiddenMeshParts(existing, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    }

    private void CommitBaselineHiddenMeshParts(CharacterTrack existing, HashSet<string> hiddenSet)
    {
        var sorted = hiddenSet.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        var curSorted = (existing.HiddenMeshParts ?? []).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        if (sorted.SequenceEqual(curSorted, StringComparer.OrdinalIgnoreCase))
            return;

        History.Execute(new UpdateCharacterTrackCommand(Project!, existing with { HiddenMeshParts = sorted }), allowMerge: false);
    }

    private void ApplyCharacterTransformChannel(bool editPos, bool editRot, bool editScale)
    {
        if (SuppressEvents || Project is null || Selection.TrackId is not string tid)
            return;

        var cueTime = TransformCueEvaluator.NormalizeCueTime(Context.GetPlayheadTime());
        if (cueTime <= 0f)
        {
            ApplyCharacterFromUi();
            return;
        }

        History.Execute(new UpsertTransformCueCommand(
            Project,
            SceneTransformCueTargetKind.Character,
            tid,
            cueTime,
            position: editPos ? new SceneVec3((float)_charPosXSpin.Value, (float)_charPosYSpin.Value, (float)_charPosZSpin.Value) : null,
            yawDegrees: editRot ? (float)_charYawSpin.Value : null,
            scale: editScale ? (float)_charScaleSpin.Value : null,
            pitchDegrees: editRot ? (float)_charPitchSpin.Value : null,
            rollDegrees: editRot ? (float)_charRollSpin.Value : null));
    }
}
