using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.App.Rigging;
using ModularRender.App.Viewport;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

public sealed partial class SequencerInspectorPanel
{
    // Scene Prop section
    private VBoxContainer _propBox = null!;
    private LineEdit _propNameEdit = null!;
    private HBoxContainer _propTransformCueHintRow = null!;
    private Label _propTransformCueHintLabel = null!;
    private SpinBox _propPosXSpin = null!;
    private SpinBox _propPosYSpin = null!;
    private SpinBox _propPosZSpin = null!;
    private SpinBox _propPitchSpin = null!;
    private SpinBox _propYawSpin = null!;
    private SpinBox _propRollSpin = null!;
    private SpinBox _propScaleSpin = null!;
    private Control _propSeatHeightRow = null!;
    private SpinBox _propSeatHeightSpin = null!;
    private CheckBox _propVisibleCheck = null!;
    private Button _propAddTransformCueBtn = null!;
    private CustomShaderInspectorSection _propCustomShaders = null!;
    private Button _removePropBtn = null!;

    // Liquid Surface sub-section (Step 4.6)
    private VBoxContainer _propLiquidSurfaceBox = null!;
    private OptionButton _liquidPresetOption = null!;
    private SpinBox _liquidWidthSpin = null!;
    private SpinBox _liquidDepthSpin = null!;
    private SpinBox _liquidSubdivSpin = null!;
    private SpinBox _liquidWaveAmpSpin = null!;
    private SpinBox _liquidWaveFreqSpin = null!;
    private SpinBox _liquidWaveSpeedSpin = null!;
    private SpinBox _liquidWaveSteepSpin = null!;
    private ColorPickerButton _liquidShallowColorBtn = null!;
    private ColorPickerButton _liquidDeepColorBtn = null!;
    private ColorPickerButton _liquidFoamColorBtn = null!;
    private SpinBox _liquidOpacitySpin = null!;
    private SpinBox _liquidRoughnessSpin = null!;
    private SpinBox _liquidIorSpin = null!;
    private SpinBox _liquidFoamThresholdSpin = null!;
    private SpinBox _liquidFoamIntensitySpin = null!;
    private SpinBox _liquidEmissionSpin = null!;
    private CheckBox _liquidCelCheck = null!;
    private CheckBox _liquidRipplesCheck = null!;
    private SpinBox _liquidRippleStrengthSpin = null!;
    private SpinBox _liquidRippleRadiusSpin = null!;

    // Baked Liquid Cache sub-section (Step 4.6)
    private VBoxContainer _propLiquidCacheBox = null!;
    private Label _liquidCacheStatusLabel = null!;
    private Label _liquidCachePathLabel = null!;
    private Button _liquidCacheReplaceBtn = null!;
    private Button _liquidCacheBakeAbcBtn = null!;
    private SpinBox _liquidCacheFpsSpin = null!;
    private SpinBox _liquidCacheOffsetSpin = null!;
    private SpinBox _liquidCacheSpeedSpin = null!;
    private OptionButton _liquidCacheLoopOption = null!;
    private OptionButton _liquidCacheMatOption = null!;
    private ColorPickerButton _liquidCacheTintBtn = null!;
    private SpinBox _liquidCacheOpacitySpin = null!;
    private SpinBox _liquidCacheRoughnessSpin = null!;
    private SpinBox _liquidCacheIorSpin = null!;

    // Deterministic Object Deformation sub-section (Step 5.2)
    private VBoxContainer _propDeformationBox = null!;
    private Label _deformStatusLabel = null!;
    private CheckBox _deformEnabledCheck = null!;
    private VBoxContainer _deformDetailsBox = null!;
    private OptionButton _deformPresetOption = null!;
    private OptionButton _deformModeOption = null!;
    private SpinBox _deformMaxDepthSpin = null!;
    private SpinBox _deformRadiusSpin = null!;
    private SpinBox _deformVertRangeSpin = null!;
    private SpinBox _deformFirmnessSpin = null!;
    private SpinBox _deformEdgeBulgeSpin = null!;
    private SpinBox _deformWeightInfluenceSpin = null!;
    private SpinBox _deformRefWeightSpin = null!;

    // Scene Scenery section
    private VBoxContainer _sceneryBox = null!;
    private LineEdit _sceneryNameEdit = null!;
    private Label _sceneryPathLabel = null!;
    private HBoxContainer _sceneryTransformCueHintRow = null!;
    private Label _sceneryTransformCueHintLabel = null!;
    private SpinBox _sceneryPosXSpin = null!;
    private SpinBox _sceneryPosYSpin = null!;
    private SpinBox _sceneryPosZSpin = null!;
    private SpinBox _sceneryPitchSpin = null!;
    private SpinBox _sceneryYawSpin = null!;
    private SpinBox _sceneryRollSpin = null!;
    private SpinBox _sceneryScaleSpin = null!;
    private CheckBox _sceneryVisibleCheck = null!;
    private CheckBox _sceneryHideFloorCheck = null!;
    private Button _sceneryAddTransformCueBtn = null!;
    private CustomShaderInspectorSection _sceneryCustomShaders = null!;
    private Button _removeSceneryBtn = null!;

    // Instantaneous Transform Cue section (Characters, Props, Sceneries)
    private VBoxContainer _transformCueBox = null!;
    private Label _transformCueOwnerLabel = null!;
    private LineEdit _transformCueLabelEdit = null!;
    private SpinBox _transformCueTimeSpin = null!;
    private CheckBox _transformCueMoveCheck = null!;
    private SpinBox _transformCuePosXSpin = null!;
    private SpinBox _transformCuePosYSpin = null!;
    private SpinBox _transformCuePosZSpin = null!;
    private CheckBox _transformCueRotateCheck = null!;
    private SpinBox _transformCuePitchSpin = null!;
    private SpinBox _transformCueYawSpin = null!;
    private SpinBox _transformCueRollSpin = null!;
    private CheckBox _transformCueScaleCheck = null!;
    private SpinBox _transformCueScaleSpin = null!;
    private Button _transformCueJumpBtn = null!;
    private Button _removeTransformCueBtn = null!;

    // Multi-Character Sync Group section
    private VBoxContainer _syncBox = null!;
    private LineEdit _syncLabelEdit = null!;
    private OptionButton _syncLeaderOption = null!;
    private OptionButton _syncFollowerOption = null!;
    private SpinBox _syncStartSpin = null!;
    private SpinBox _syncDurationSpin = null!;
    private SpinBox _syncBlendSpin = null!;
    private SpinBox _syncOffsetXSpin = null!;
    private SpinBox _syncOffsetZSpin = null!;
    private SpinBox _syncYawSpin = null!;
    private CheckBox _syncHandIkCheck = null!;
    private SpinBox _syncHeightRatioSpin = null!;
    private Button _removeSyncBtn = null!;
    private readonly List<string> _syncCharTrackIds = [];


    private void BuildPropSection(VBoxContainer root)
    {
        // --- Scene Prop UI ---
        _propBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        root.AddChild(_propBox);

        _propNameEdit = new LineEdit();
        _propNameEdit.TextSubmitted += _ => ApplyPropFromUi();
        _propNameEdit.FocusExited += ApplyPropFromUi;
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.prop_name"), _propNameEdit));

        (_propTransformCueHintRow, _propTransformCueHintLabel) = CreateTransformCueHintRow();
        _propBox.AddChild(_propTransformCueHintRow);

        _propPosXSpin = new SpinBox { MinValue = -25.0, MaxValue = 25.0, Step = 0.1, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _propPosXSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: true, editRot: false, editScale: false);
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_x"), _propPosXSpin));

        _propPosYSpin = new SpinBox { MinValue = -10.0, MaxValue = 10.0, Step = 0.05, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _propPosYSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: true, editRot: false, editScale: false);
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_y"), _propPosYSpin));

        _propPosZSpin = new SpinBox { MinValue = -25.0, MaxValue = 25.0, Step = 0.1, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _propPosZSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: true, editRot: false, editScale: false);
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_z"), _propPosZSpin));

        _propPitchSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _propPitchSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: false, editRot: true, editScale: false);
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_x"), _propPitchSpin));

        _propYawSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _propYawSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: false, editRot: true, editScale: false);
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_y"), _propYawSpin));

        _propRollSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _propRollSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: false, editRot: true, editScale: false);
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_z"), _propRollSpin));

        _propScaleSpin = new SpinBox { MinValue = 0.001, MaxValue = 100.0, Step = 0.05, Value = 1.0, Format = "%s x", AllowGreater = true };
        _propScaleSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: false, editRot: false, editScale: true);
        _propBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_scale"), _propScaleSpin));

        _propAddTransformCueBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.key_transform_cue"),
            TooltipText = Loc.T("sequencer_inspector.key_transform_cue_prop_tooltip")
        };
        _propAddTransformCueBtn.Pressed += () =>
        {
            if (_project is not null && _selection.ItemId is string pid)
                AddTransformCueRequested?.Invoke(SceneTransformCueTargetKind.Prop, pid);
        };
        _propBox.AddChild(_propAddTransformCueBtn);

        var propAddPathBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.add_motion_path"),
            TooltipText = Loc.T("sequencer_inspector.add_motion_path_prop_tooltip")
        };
        propAddPathBtn.Pressed += () =>
        {
            if (_project is not null && _selection.ItemId is string pid)
                AddPathSplineRequested?.Invoke(PathSplineOwnerKind.Prop, pid);
        };
        _propBox.AddChild(propAddPathBtn);

        _propSeatHeightSpin = new SpinBox { MinValue = 0.22, MaxValue = 1.15, Step = 0.02, Value = 0.46, Format = "%s m" };
        _propSeatHeightSpin.ValueChanged += _ => ApplyPropFromUi();
        _propSeatHeightRow = MakeRow(Loc.T("sequencer_inspector.prop_seat_height"), _propSeatHeightSpin);
        _propBox.AddChild(_propSeatHeightRow);

        _propVisibleCheck = new CheckBox { Text = Loc.T("sequencer_inspector.prop_visible"), ButtonPressed = true };
        _propVisibleCheck.Toggled += _ => ApplyPropFromUi();
        _propBox.AddChild(_propVisibleCheck);

        // --- Liquid Surface Controls (Step 4.6) ---
        _propLiquidSurfaceBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _propBox.AddChild(_propLiquidSurfaceBox);
        _propLiquidSurfaceBox.AddChild(new HSeparator());
        _propLiquidSurfaceBox.AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.liquid_surface_section"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _liquidPresetOption = new OptionButton();
        _liquidPresetOption.AddItem(Loc.T("sequencer_inspector.liquid_preset_pool"), (int)LiquidSurfacePreset.ClearPool);
        _liquidPresetOption.AddItem(Loc.T("sequencer_inspector.liquid_preset_ocean"), (int)LiquidSurfacePreset.OceanWaves);
        _liquidPresetOption.AddItem(Loc.T("sequencer_inspector.liquid_preset_pond"), (int)LiquidSurfacePreset.CalmPond);
        _liquidPresetOption.AddItem(Loc.T("sequencer_inspector.liquid_preset_anime"), (int)LiquidSurfacePreset.StylizedAnimeWater);
        _liquidPresetOption.AddItem(Loc.T("sequencer_inspector.liquid_preset_lava"), (int)LiquidSurfacePreset.LavaMagma);
        _liquidPresetOption.AddItem(Loc.T("common.custom"), (int)LiquidSurfacePreset.Custom);
        _liquidPresetOption.ItemSelected += idx =>
        {
            if (_suppressEvents) return;
            var preset = (LiquidSurfacePreset)_liquidPresetOption.GetItemId((int)idx);
            if (preset == LiquidSurfacePreset.Custom) return;
            ApplyLiquidSurfacePreset(preset);
        };
        _propLiquidSurfaceBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_preset"), _liquidPresetOption));

        _liquidWidthSpin = new SpinBox { MinValue = 0.2, MaxValue = 200.0, Step = 0.25, Value = 4.0, Format = "%s m" };
        _liquidWidthSpin.ValueChanged += _ => ApplyLiquidSurfaceFromUi();
        _propLiquidSurfaceBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_width"), _liquidWidthSpin));

        _liquidDepthSpin = new SpinBox { MinValue = 0.2, MaxValue = 200.0, Step = 0.25, Value = 4.0, Format = "%s m" };
        _liquidDepthSpin.ValueChanged += _ => ApplyLiquidSurfaceFromUi();
        _propLiquidSurfaceBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_depth"), _liquidDepthSpin));

        _liquidSubdivSpin = new SpinBox { MinValue = 8, MaxValue = 256, Step = 8, Value = 64 };
        _liquidSubdivSpin.ValueChanged += _ => ApplyLiquidSurfaceFromUi();
        _propLiquidSurfaceBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_subdivisions"), _liquidSubdivSpin));

        _liquidWaveAmpSpin = new SpinBox { MinValue = 0.0, MaxValue = 2.0, Step = 0.005, Value = 0.045, Format = "%s m" };
        _liquidWaveAmpSpin.ValueChanged += _ => ApplyLiquidSurfaceFromUi();
        _propLiquidSurfaceBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_wave_amp"), _liquidWaveAmpSpin));

        _liquidWaveFreqSpin = new SpinBox { MinValue = 0.1, MaxValue = 20.0, Step = 0.1, Value = 2.4 };
        _liquidWaveFreqSpin.ValueChanged += _ => ApplyLiquidSurfaceFromUi();
        _propLiquidSurfaceBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_wave_freq"), _liquidWaveFreqSpin));

        _liquidWaveSpeedSpin = new SpinBox { MinValue = 0.0, MaxValue = 10.0, Step = 0.05, Value = 1.45 };
        _liquidWaveSpeedSpin.ValueChanged += _ => ApplyLiquidSurfaceFromUi();
        _propLiquidSurfaceBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_wave_speed"), _liquidWaveSpeedSpin));

        _liquidWaveSteepSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.02, Value = 0.32 };
        _liquidWaveSteepSpin.ValueChanged += _ => ApplyLiquidSurfaceFromUi();
        _propLiquidSurfaceBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_wave_steep"), _liquidWaveSteepSpin));

        _liquidShallowColorBtn = new ColorPickerButton { CustomMinimumSize = new Vector2(60, 24), EditAlpha = true };
        _liquidShallowColorBtn.ColorChanged += _ => ApplyLiquidSurfaceFromUi();
        _propLiquidSurfaceBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_shallow_color"), _liquidShallowColorBtn));

        _liquidDeepColorBtn = new ColorPickerButton { CustomMinimumSize = new Vector2(60, 24), EditAlpha = true };
        _liquidDeepColorBtn.ColorChanged += _ => ApplyLiquidSurfaceFromUi();
        _propLiquidSurfaceBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_deep_color"), _liquidDeepColorBtn));

        _liquidFoamColorBtn = new ColorPickerButton { CustomMinimumSize = new Vector2(60, 24), EditAlpha = false };
        _liquidFoamColorBtn.ColorChanged += _ => ApplyLiquidSurfaceFromUi();
        _propLiquidSurfaceBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_foam_color"), _liquidFoamColorBtn));

        _liquidOpacitySpin = new SpinBox { MinValue = 0.05, MaxValue = 1.0, Step = 0.02, Value = 0.84 };
        _liquidOpacitySpin.ValueChanged += _ => ApplyLiquidSurfaceFromUi();
        _propLiquidSurfaceBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_opacity"), _liquidOpacitySpin));

        _liquidRoughnessSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.02, Value = 0.08 };
        _liquidRoughnessSpin.ValueChanged += _ => ApplyLiquidSurfaceFromUi();
        _propLiquidSurfaceBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_roughness"), _liquidRoughnessSpin));

        _liquidIorSpin = new SpinBox { MinValue = 1.0, MaxValue = 2.5, Step = 0.01, Value = 1.333 };
        _liquidIorSpin.ValueChanged += _ => ApplyLiquidSurfaceFromUi();
        _propLiquidSurfaceBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_ior"), _liquidIorSpin));

        _liquidFoamThresholdSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.02, Value = 0.68 };
        _liquidFoamThresholdSpin.ValueChanged += _ => ApplyLiquidSurfaceFromUi();
        _propLiquidSurfaceBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_foam_threshold"), _liquidFoamThresholdSpin));

        _liquidFoamIntensitySpin = new SpinBox { MinValue = 0.0, MaxValue = 1.5, Step = 0.05, Value = 0.50 };
        _liquidFoamIntensitySpin.ValueChanged += _ => ApplyLiquidSurfaceFromUi();
        _propLiquidSurfaceBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_foam_intensity"), _liquidFoamIntensitySpin));

        _liquidEmissionSpin = new SpinBox { MinValue = 0.0, MaxValue = 20.0, Step = 0.1, Value = 0.0 };
        _liquidEmissionSpin.ValueChanged += _ => ApplyLiquidSurfaceFromUi();
        _propLiquidSurfaceBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_emission"), _liquidEmissionSpin));

        _liquidCelCheck = new CheckBox { Text = Loc.T("sequencer_inspector.liquid_stylized_cel") };
        _liquidCelCheck.Toggled += _ => ApplyLiquidSurfaceFromUi();
        _propLiquidSurfaceBox.AddChild(_liquidCelCheck);

        _liquidRipplesCheck = new CheckBox { Text = Loc.T("sequencer_inspector.liquid_interactive_ripples"), ButtonPressed = true };
        _liquidRipplesCheck.Toggled += _ => ApplyLiquidSurfaceFromUi();
        _propLiquidSurfaceBox.AddChild(_liquidRipplesCheck);

        _liquidRippleStrengthSpin = new SpinBox { MinValue = 0.0, MaxValue = 0.5, Step = 0.005, Value = 0.045, Format = "%s m" };
        _liquidRippleStrengthSpin.ValueChanged += _ => ApplyLiquidSurfaceFromUi();
        _propLiquidSurfaceBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_ripple_strength"), _liquidRippleStrengthSpin));

        _liquidRippleRadiusSpin = new SpinBox { MinValue = 0.1, MaxValue = 5.0, Step = 0.05, Value = 0.90, Format = "%s m" };
        _liquidRippleRadiusSpin.ValueChanged += _ => ApplyLiquidSurfaceFromUi();
        _propLiquidSurfaceBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_ripple_radius"), _liquidRippleRadiusSpin));

        // --- Baked Liquid Cache Controls (Step 4.6) ---
        _propLiquidCacheBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _propBox.AddChild(_propLiquidCacheBox);
        _propLiquidCacheBox.AddChild(new HSeparator());
        _propLiquidCacheBox.AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.liquid_cache_section"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _liquidCacheStatusLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        _liquidCacheStatusLabel.AddThemeFontSizeOverride("font_size", 12);
        _propLiquidCacheBox.AddChild(_liquidCacheStatusLabel);

        _liquidCachePathLabel = new Label
        {
            ClipText = true,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        _propLiquidCacheBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_file"), _liquidCachePathLabel));

        _liquidCacheReplaceBtn = new Button { Text = Loc.T("sequencer_inspector.liquid_cache_replace") };
        _liquidCacheReplaceBtn.Pressed += () =>
        {
            if (_project is not null && _selection.ItemId is string pid)
                ReplaceLiquidCacheFileRequested?.Invoke(pid);
        };
        _propLiquidCacheBox.AddChild(_liquidCacheReplaceBtn);

        _liquidCacheBakeAbcBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.liquid_cache_bake_abc"),
            TooltipText = Loc.T("sequencer_inspector.liquid_cache_bake_abc_tooltip"),
            Visible = false
        };
        _liquidCacheBakeAbcBtn.Pressed += () =>
        {
            if (_project is not null && _selection.ItemId is string pid)
                BakeAlembicLiquidPreviewRequested?.Invoke(pid);
        };
        _propLiquidCacheBox.AddChild(_liquidCacheBakeAbcBtn);

        _liquidCacheFpsSpin = new SpinBox { MinValue = 1.0, MaxValue = 240.0, Step = 1.0, Value = 24.0, Format = "%s fps" };
        _liquidCacheFpsSpin.ValueChanged += _ => ApplyLiquidCacheFromUi();
        _propLiquidCacheBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_cache_fps"), _liquidCacheFpsSpin));

        _liquidCacheOffsetSpin = new SpinBox { MinValue = -60.0, MaxValue = 600.0, Step = 0.05, Value = 0.0, Format = "%s s", AllowGreater = true, AllowLesser = true };
        _liquidCacheOffsetSpin.ValueChanged += _ => ApplyLiquidCacheFromUi();
        _propLiquidCacheBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_cache_offset"), _liquidCacheOffsetSpin));

        _liquidCacheSpeedSpin = new SpinBox { MinValue = 0.05, MaxValue = 10.0, Step = 0.05, Value = 1.0, Format = "%s x" };
        _liquidCacheSpeedSpin.ValueChanged += _ => ApplyLiquidCacheFromUi();
        _propLiquidCacheBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_cache_speed"), _liquidCacheSpeedSpin));

        _liquidCacheLoopOption = new OptionButton();
        _liquidCacheLoopOption.AddItem(Loc.T("sequencer_inspector.liquid_loop_clamp"), (int)LiquidCacheLoopMode.Clamp);
        _liquidCacheLoopOption.AddItem(Loc.T("sequencer_inspector.liquid_loop_loop"), (int)LiquidCacheLoopMode.Loop);
        _liquidCacheLoopOption.AddItem(Loc.T("sequencer_inspector.liquid_loop_pingpong"), (int)LiquidCacheLoopMode.PingPong);
        _liquidCacheLoopOption.AddItem(Loc.T("sequencer_inspector.liquid_loop_hide"), (int)LiquidCacheLoopMode.HideOutsideRange);
        _liquidCacheLoopOption.ItemSelected += _ => ApplyLiquidCacheFromUi();
        _propLiquidCacheBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_cache_loop"), _liquidCacheLoopOption));

        _liquidCacheMatOption = new OptionButton();
        _liquidCacheMatOption.AddItem(Loc.T("sequencer_inspector.liquid_mat_source"), (int)LiquidCacheMaterialPreset.KeepSourceMaterial);
        _liquidCacheMatOption.AddItem(Loc.T("sequencer_inspector.liquid_mat_clear"), (int)LiquidCacheMaterialPreset.ClearWater);
        _liquidCacheMatOption.AddItem(Loc.T("sequencer_inspector.liquid_mat_ocean"), (int)LiquidCacheMaterialPreset.OceanWater);
        _liquidCacheMatOption.AddItem(Loc.T("sequencer_inspector.liquid_mat_stylized"), (int)LiquidCacheMaterialPreset.StylizedWater);
        _liquidCacheMatOption.AddItem(Loc.T("sequencer_inspector.liquid_mat_lava"), (int)LiquidCacheMaterialPreset.MoltenLava);
        _liquidCacheMatOption.ItemSelected += _ => ApplyLiquidCacheFromUi();
        _propLiquidCacheBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_cache_material"), _liquidCacheMatOption));

        _liquidCacheTintBtn = new ColorPickerButton { CustomMinimumSize = new Vector2(60, 24), EditAlpha = false };
        _liquidCacheTintBtn.ColorChanged += _ => ApplyLiquidCacheFromUi();
        _propLiquidCacheBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_cache_tint"), _liquidCacheTintBtn));

        _liquidCacheOpacitySpin = new SpinBox { MinValue = 0.05, MaxValue = 1.0, Step = 0.02, Value = 0.82 };
        _liquidCacheOpacitySpin.ValueChanged += _ => ApplyLiquidCacheFromUi();
        _propLiquidCacheBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_opacity"), _liquidCacheOpacitySpin));

        _liquidCacheRoughnessSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.02, Value = 0.06 };
        _liquidCacheRoughnessSpin.ValueChanged += _ => ApplyLiquidCacheFromUi();
        _propLiquidCacheBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_roughness"), _liquidCacheRoughnessSpin));

        _liquidCacheIorSpin = new SpinBox { MinValue = 1.0, MaxValue = 2.5, Step = 0.01, Value = 1.333 };
        _liquidCacheIorSpin.ValueChanged += _ => ApplyLiquidCacheFromUi();
        _propLiquidCacheBox.AddChild(MakeRow(Loc.T("sequencer_inspector.liquid_ior"), _liquidCacheIorSpin));

        // --- Deterministic Particle / VFX Emitter Controls (Step 6.11) ---
        BuildPropParticleVfxSection(_propBox);
        BuildPropSphLiquidSection(_propBox);

        // --- Deterministic Object Deformation Controls (Step 5.2) ---
        _propDeformationBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _propBox.AddChild(_propDeformationBox);
        _propDeformationBox.AddChild(new HSeparator());
        _propDeformationBox.AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.deform_section"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _deformStatusLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        _deformStatusLabel.AddThemeFontSizeOverride("font_size", 12);
        _propDeformationBox.AddChild(_deformStatusLabel);

        _deformEnabledCheck = new CheckBox
        {
            Text = Loc.T("sequencer_inspector.deform_enabled"),
            TooltipText = Loc.T("sequencer_inspector.deform_enabled_tooltip")
        };
        _deformEnabledCheck.Toggled += enabled =>
        {
            _deformDetailsBox.Visible = enabled;
            ApplyPropDeformationFromUi();
        };
        _propDeformationBox.AddChild(_deformEnabledCheck);

        _deformDetailsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _propDeformationBox.AddChild(_deformDetailsBox);

        _deformPresetOption = new OptionButton();
        _deformPresetOption.AddItem(Loc.T("sequencer_inspector.deform_preset_couch"), (int)ObjectDeformationPreset.PlushCouch);
        _deformPresetOption.AddItem(Loc.T("sequencer_inspector.deform_preset_mattress"), (int)ObjectDeformationPreset.SoftMattress);
        _deformPresetOption.AddItem(Loc.T("sequencer_inspector.deform_preset_cushion"), (int)ObjectDeformationPreset.MemoryFoamCushion);
        _deformPresetOption.AddItem(Loc.T("sequencer_inspector.deform_preset_firm"), (int)ObjectDeformationPreset.FirmUpholstery);
        _deformPresetOption.AddItem(Loc.T("common.custom"), (int)ObjectDeformationPreset.Custom);
        _deformPresetOption.ItemSelected += idx =>
        {
            if (_suppressEvents) return;
            var preset = (ObjectDeformationPreset)_deformPresetOption.GetItemId((int)idx);
            if (preset == ObjectDeformationPreset.Custom) return;
            ApplyPropDeformationPreset(preset);
        };
        _deformDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.deform_preset"), _deformPresetOption));

        _deformModeOption = new OptionButton();
        _deformModeOption.AddItem(Loc.T("sequencer_inspector.deform_mode_auto"), (int)ObjectDeformationMode.Auto);
        _deformModeOption.AddItem(Loc.T("sequencer_inspector.deform_mode_shader"), (int)ObjectDeformationMode.VertexDisplacementShader);
        _deformModeOption.AddItem(Loc.T("sequencer_inspector.deform_mode_blendshapes"), (int)ObjectDeformationMode.BlendShapesOnly);
        _deformModeOption.AddItem(Loc.T("sequencer_inspector.deform_mode_both"), (int)ObjectDeformationMode.Both);
        _deformModeOption.ItemSelected += _ => ApplyPropDeformationFromUi();
        _deformDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.deform_mode"), _deformModeOption));

        _deformMaxDepthSpin = new SpinBox { MinValue = 0.0, MaxValue = 0.50, Step = 0.005, Value = 0.085, Format = "%s m" };
        _deformMaxDepthSpin.ValueChanged += _ => ApplyPropDeformationFromUi();
        _deformDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.deform_max_depth"), _deformMaxDepthSpin));

        _deformRadiusSpin = new SpinBox { MinValue = 0.05, MaxValue = 2.50, Step = 0.02, Value = 0.42, Format = "%s m" };
        _deformRadiusSpin.ValueChanged += _ => ApplyPropDeformationFromUi();
        _deformDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.deform_radius"), _deformRadiusSpin));

        _deformVertRangeSpin = new SpinBox { MinValue = 0.05, MaxValue = 2.00, Step = 0.05, Value = 0.55, Format = "%s m" };
        _deformVertRangeSpin.ValueChanged += _ => ApplyPropDeformationFromUi();
        _deformDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.deform_vert_range"), _deformVertRangeSpin));

        _deformFirmnessSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 0.42 };
        _deformFirmnessSpin.ValueChanged += _ => ApplyPropDeformationFromUi();
        _deformDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.deform_firmness"), _deformFirmnessSpin));

        _deformEdgeBulgeSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 0.28 };
        _deformEdgeBulgeSpin.ValueChanged += _ => ApplyPropDeformationFromUi();
        _deformDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.deform_edge_bulge"), _deformEdgeBulgeSpin));

        _deformWeightInfluenceSpin = new SpinBox { MinValue = 0.0, MaxValue = 2.5, Step = 0.05, Value = 1.0 };
        _deformWeightInfluenceSpin.ValueChanged += _ => ApplyPropDeformationFromUi();
        _deformDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.deform_weight_influence"), _deformWeightInfluenceSpin));

        _deformRefWeightSpin = new SpinBox { MinValue = 10.0, MaxValue = 500.0, Step = 5.0, Value = 70.0, Format = "%s kg" };
        _deformRefWeightSpin.ValueChanged += _ => ApplyPropDeformationFromUi();
        _deformDetailsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.deform_ref_weight"), _deformRefWeightSpin));

        _propBox.AddChild(new HSeparator());
        _propCustomShaders = new CustomShaderInspectorSection(_history, CustomShaderTargetKind.Prop);
        _propCustomShaders.ReloadShaderFilesRequested += () => ReloadCustomShadersRequested?.Invoke();
        _propCustomShaders.ShaderStatusProvider = id => CustomShaderStatusProvider?.Invoke(id);
        _propBox.AddChild(_propCustomShaders);
        _propBox.AddChild(new HSeparator());

        _removePropBtn = new Button { Text = Loc.T("sequencer_inspector.prop_remove") };
        _removePropBtn.Pressed += () =>
        {
            if (_project is not null && _selection.ItemId is string propId)
            {
                _history.Execute(new RemoveScenePropCommand(_project, propId), allowMerge: false);
                SelectionDeleted?.Invoke();
            }
        };
        _propBox.AddChild(_removePropBtn);

    }

    private void BuildScenerySection(VBoxContainer root)
    {
        // --- Imported Scenery UI ---
        _sceneryBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        root.AddChild(_sceneryBox);

        _sceneryNameEdit = new LineEdit();
        _sceneryNameEdit.TextSubmitted += _ => ApplySceneryFromUi();
        _sceneryNameEdit.FocusExited += ApplySceneryFromUi;
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_name"), _sceneryNameEdit));

        _sceneryPathLabel = new Label
        {
            ClipText = true,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_file"), _sceneryPathLabel));

        (_sceneryTransformCueHintRow, _sceneryTransformCueHintLabel) = CreateTransformCueHintRow();
        _sceneryBox.AddChild(_sceneryTransformCueHintRow);

        _sceneryPosXSpin = new SpinBox { MinValue = -100.0, MaxValue = 100.0, Step = 0.1, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _sceneryPosXSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: true, editRot: false, editScale: false);
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_x"), _sceneryPosXSpin));

        _sceneryPosYSpin = new SpinBox { MinValue = -50.0, MaxValue = 50.0, Step = 0.05, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _sceneryPosYSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: true, editRot: false, editScale: false);
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_y"), _sceneryPosYSpin));

        _sceneryPosZSpin = new SpinBox { MinValue = -100.0, MaxValue = 100.0, Step = 0.1, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _sceneryPosZSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: true, editRot: false, editScale: false);
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_z"), _sceneryPosZSpin));

        _sceneryPitchSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _sceneryPitchSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: false, editRot: true, editScale: false);
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_x"), _sceneryPitchSpin));

        _sceneryYawSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _sceneryYawSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: false, editRot: true, editScale: false);
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_y"), _sceneryYawSpin));

        _sceneryRollSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _sceneryRollSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: false, editRot: true, editScale: false);
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_z"), _sceneryRollSpin));

        _sceneryScaleSpin = new SpinBox { MinValue = 0.001, MaxValue = 100.0, Step = 0.05, Value = 1.0, Format = "%s x", AllowGreater = true };
        _sceneryScaleSpin.ValueChanged += _ => ApplySceneryTransformChannel(editPos: false, editRot: false, editScale: true);
        _sceneryBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_scale"), _sceneryScaleSpin));

        _sceneryAddTransformCueBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.key_transform_cue"),
            TooltipText = Loc.T("sequencer_inspector.key_transform_cue_scenery_tooltip")
        };
        _sceneryAddTransformCueBtn.Pressed += () =>
        {
            if (_project is not null && _selection.ItemId is string scId)
                AddTransformCueRequested?.Invoke(SceneTransformCueTargetKind.Scenery, scId);
        };
        _sceneryBox.AddChild(_sceneryAddTransformCueBtn);

        _sceneryVisibleCheck = new CheckBox { Text = Loc.T("sequencer_inspector.char_visible"), ButtonPressed = true };
        _sceneryVisibleCheck.Toggled += _ => ApplySceneryFromUi();
        _sceneryBox.AddChild(_sceneryVisibleCheck);

        _sceneryHideFloorCheck = new CheckBox
        {
            Text = Loc.T("sequencer_inspector.scenery_hide_floor"),
            TooltipText = Loc.T("sequencer_inspector.scenery_hide_floor_tooltip"),
            ButtonPressed = true
        };
        _sceneryHideFloorCheck.Toggled += _ => ApplySceneryFromUi();
        _sceneryBox.AddChild(_sceneryHideFloorCheck);

        _sceneryBox.AddChild(new HSeparator());
        _sceneryCustomShaders = new CustomShaderInspectorSection(_history, CustomShaderTargetKind.Scenery);
        _sceneryCustomShaders.ReloadShaderFilesRequested += () => ReloadCustomShadersRequested?.Invoke();
        _sceneryCustomShaders.ShaderStatusProvider = id => CustomShaderStatusProvider?.Invoke(id);
        _sceneryBox.AddChild(_sceneryCustomShaders);
        _sceneryBox.AddChild(new HSeparator());

        _removeSceneryBtn = new Button { Text = Loc.T("sequencer_inspector.remove_scenery") };
        _removeSceneryBtn.Pressed += () =>
        {
            if (_project is not null && _selection.ItemId is string sceneryId)
            {
                _history.Execute(new RemoveSceneSceneryCommand(_project, sceneryId), allowMerge: false);
                SelectionDeleted?.Invoke();
            }
        };
        _sceneryBox.AddChild(_removeSceneryBtn);

    }

    private void BuildSyncSection(VBoxContainer root)
    {
        // --- Multi-Character Sync Lock UI ---
        _syncBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        root.AddChild(_syncBox);

        _syncLabelEdit = new LineEdit();
        _syncLabelEdit.TextSubmitted += _ => ApplySyncGroupFromUi();
        _syncLabelEdit.FocusExited += ApplySyncGroupFromUi;
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_label"), _syncLabelEdit));

        _syncLeaderOption = new OptionButton();
        _syncLeaderOption.ItemSelected += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_leader"), _syncLeaderOption));

        _syncFollowerOption = new OptionButton();
        _syncFollowerOption.ItemSelected += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_follower"), _syncFollowerOption));

        _syncStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 120.0, Step = 0.05, Format = "%s s" };
        _syncStartSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_start"), _syncStartSpin));

        _syncDurationSpin = new SpinBox { MinValue = 0.1, MaxValue = 120.0, Step = 0.05, Format = "%s s" };
        _syncDurationSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_duration"), _syncDurationSpin));

        _syncBlendSpin = new SpinBox { MinValue = 0.0, MaxValue = 2.0, Step = 0.05, Format = "%s s" };
        _syncBlendSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_blend"), _syncBlendSpin));

        _syncOffsetXSpin = new SpinBox { MinValue = -3.0, MaxValue = 3.0, Step = 0.04, Format = "%s m" };
        _syncOffsetXSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_offset_x"), _syncOffsetXSpin));

        _syncOffsetZSpin = new SpinBox { MinValue = -3.0, MaxValue = 3.0, Step = 0.04, Format = "%s m" };
        _syncOffsetZSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_offset_z"), _syncOffsetZSpin));

        _syncYawSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _syncYawSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_yaw"), _syncYawSpin));

        _syncHandIkCheck = new CheckBox { Text = Loc.T("sequencer_inspector.sync_hand_ik"), ButtonPressed = true };
        _syncHandIkCheck.Toggled += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(_syncHandIkCheck);

        _syncHeightRatioSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 0.5 };
        _syncHeightRatioSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        _syncBox.AddChild(MakeRow(Loc.T("sequencer_inspector.sync_height_ratio"), _syncHeightRatioSpin));

        _removeSyncBtn = new Button { Text = Loc.T("sequencer_inspector.sync_remove") };
        _removeSyncBtn.Pressed += () =>
        {
            if (_project is not null && _selection.ItemId is string syncId)
            {
                _history.Execute(new RemoveSyncGroupCommand(_project, syncId), allowMerge: false);
                SelectionDeleted?.Invoke();
            }
        };
        _syncBox.AddChild(_removeSyncBtn);

    }

    private void BuildTransformCueSection(VBoxContainer root)
    {
        // --- Instantaneous Transform Cue UI ---
        _transformCueBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        root.AddChild(_transformCueBox);

        _transformCueOwnerLabel = new Label
        {
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel,
            ClipText = true
        };
        _transformCueBox.AddChild(_transformCueOwnerLabel);

        _transformCueLabelEdit = new LineEdit { PlaceholderText = Loc.T("sequencer_inspector.transform_cue_placeholder") };
        _transformCueLabelEdit.TextSubmitted += _ => ApplyTransformCueFromUi();
        _transformCueLabelEdit.FocusExited += ApplyTransformCueFromUi;
        _transformCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_label"), _transformCueLabelEdit));

        _transformCueTimeSpin = new SpinBox { MinValue = 0.0, MaxValue = 600.0, Step = 0.05, Format = "%s s", AllowGreater = true };
        _transformCueTimeSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        _transformCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_time"), _transformCueTimeSpin));

        _transformCueBox.AddChild(new HSeparator());

        _transformCueMoveCheck = new CheckBox { Text = Loc.T("sequencer_inspector.transform_cue_move") };
        _transformCueMoveCheck.Toggled += enabled =>
        {
            SetTransformCueChannelEditability();
            ApplyTransformCueFromUi();
        };
        _transformCueBox.AddChild(_transformCueMoveCheck);

        _transformCuePosXSpin = new SpinBox { MinValue = -100.0, MaxValue = 100.0, Step = 0.1, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _transformCuePosXSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        _transformCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_x"), _transformCuePosXSpin));

        _transformCuePosYSpin = new SpinBox { MinValue = -50.0, MaxValue = 50.0, Step = 0.05, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _transformCuePosYSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        _transformCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_y"), _transformCuePosYSpin));

        _transformCuePosZSpin = new SpinBox { MinValue = -100.0, MaxValue = 100.0, Step = 0.1, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _transformCuePosZSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        _transformCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_z"), _transformCuePosZSpin));

        _transformCueBox.AddChild(new HSeparator());

        _transformCueRotateCheck = new CheckBox { Text = Loc.T("sequencer_inspector.transform_cue_rotate") };
        _transformCueRotateCheck.Toggled += _ =>
        {
            SetTransformCueChannelEditability();
            ApplyTransformCueFromUi();
        };
        _transformCueBox.AddChild(_transformCueRotateCheck);

        _transformCuePitchSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _transformCuePitchSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        _transformCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_x"), _transformCuePitchSpin));

        _transformCueYawSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _transformCueYawSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        _transformCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_y"), _transformCueYawSpin));

        _transformCueRollSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _transformCueRollSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        _transformCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_z"), _transformCueRollSpin));

        _transformCueBox.AddChild(new HSeparator());

        _transformCueScaleCheck = new CheckBox { Text = Loc.T("sequencer_inspector.field_scale") };
        _transformCueScaleCheck.Toggled += _ =>
        {
            SetTransformCueChannelEditability();
            ApplyTransformCueFromUi();
        };
        _transformCueBox.AddChild(_transformCueScaleCheck);

        _transformCueScaleSpin = new SpinBox { MinValue = 0.001, MaxValue = 100.0, Step = 0.05, Value = 1.0, Format = "%s x", AllowGreater = true };
        _transformCueScaleSpin.ValueChanged += _ => ApplyTransformCueFromUi();
        _transformCueBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_scale"), _transformCueScaleSpin));

        _transformCueBox.AddChild(new HSeparator());

        _transformCueJumpBtn = new Button { Text = Loc.T("sequencer_inspector.transform_cue_jump") };
        _transformCueJumpBtn.Pressed += () =>
        {
            if (_project is not null && _selection.TrackId is string ownerId && _selection.ItemId is string cueId &&
                _project.TryGetTransformCue(_selection.TargetKind, ownerId, cueId) is SceneTransformCue cue)
            {
                JumpToTimeRequested?.Invoke(cue.StartTime);
            }
        };
        _transformCueBox.AddChild(_transformCueJumpBtn);

        _removeTransformCueBtn = new Button { Text = Loc.T("sequencer_inspector.delete_transform_cue") };
        _removeTransformCueBtn.Pressed += () =>
        {
            if (_project is not null && _selection.TrackId is string ownerId && _selection.ItemId is string cueId)
            {
                _history.Execute(new RemoveTransformCueCommand(_project, _selection.TargetKind, ownerId, cueId), allowMerge: false);
                SelectionDeleted?.Invoke();
            }
        };
        _transformCueBox.AddChild(_removeTransformCueBtn);
    }

    private void RefreshPropInspector()
    {
        if (_project is null || _selection.ItemId is not string propId ||
            _project.TryGetProp(propId) is not SceneProp prop)
        {
            _emptyLabel.Visible = true;
            return;
        }

        _headerLabel.Text = Loc.Format("sequencer_inspector.prop_header", prop.DisplayName);
        _propBox.Visible = true;

        var playhead = _getPlayheadTime();
        var liveTransform = EvaluationSampleProvider?.Invoke() is TimelineEvaluationSample sample &&
                            sample.PropTransformsById.TryGetValue(prop.PropId, out var evalProp)
            ? evalProp
            : TransformCueEvaluator.EvaluateStaticTransform(prop.Transform, prop.TransformCues, playhead);
        UpdateTransformCueHintRow(_propTransformCueHintRow, _propTransformCueHintLabel, playhead);

        _propNameEdit.Text = prop.DisplayName;
        _propPosXSpin.Value = liveTransform.Position.X;
        _propPosYSpin.Value = liveTransform.Position.Y;
        _propPosZSpin.Value = liveTransform.Position.Z;
        _propPitchSpin.Value = liveTransform.PitchDegrees;
        _propYawSpin.Value = liveTransform.YawDegrees;
        _propRollSpin.Value = liveTransform.RollDegrees;
        _propScaleSpin.Value = liveTransform.Scale;
        _propVisibleCheck.ButtonPressed = prop.Visible;

        var primaryAnchor = prop.Anchors.FirstOrDefault();
        var hasSeat = primaryAnchor?.SeatHeightMeters.HasValue == true;
        _propSeatHeightRow.Visible = hasSeat;
        if (hasSeat)
            _propSeatHeightSpin.Value = primaryAnchor!.SeatHeightMeters!.Value;

        _propLiquidSurfaceBox.Visible = prop.Kind == ScenePropKind.LiquidSurface;
        if (prop.Kind == ScenePropKind.LiquidSurface)
        {
            var ls = prop.LiquidSurface ?? LiquidSurfaceSettings.FromPreset(LiquidSurfacePreset.ClearPool);
            var presetIdx = _liquidPresetOption.GetItemIndex((int)ls.Preset);
            if (presetIdx >= 0) _liquidPresetOption.Selected = presetIdx;
            _liquidWidthSpin.Value = ls.WidthMeters;
            _liquidDepthSpin.Value = ls.DepthMeters;
            _liquidSubdivSpin.Value = ls.MeshSubdivisions;
            _liquidWaveAmpSpin.Value = ls.WaveAmplitude;
            _liquidWaveFreqSpin.Value = ls.WaveFrequency;
            _liquidWaveSpeedSpin.Value = ls.WaveSpeed;
            _liquidWaveSteepSpin.Value = ls.WaveSteepness;
            _liquidShallowColorBtn.Color = new Color(ls.ShallowColor.R, ls.ShallowColor.G, ls.ShallowColor.B, ls.ShallowColor.A);
            _liquidDeepColorBtn.Color = new Color(ls.DeepColor.R, ls.DeepColor.G, ls.DeepColor.B, ls.DeepColor.A);
            _liquidFoamColorBtn.Color = new Color(ls.FoamColor.R, ls.FoamColor.G, ls.FoamColor.B, 1.0f);
            _liquidOpacitySpin.Value = ls.Opacity;
            _liquidRoughnessSpin.Value = ls.Roughness;
            _liquidIorSpin.Value = ls.RefractionIor;
            _liquidFoamThresholdSpin.Value = ls.FoamThreshold;
            _liquidFoamIntensitySpin.Value = ls.FoamIntensity;
            _liquidEmissionSpin.Value = ls.EmissionStrength;
            _liquidCelCheck.ButtonPressed = ls.StylizedCel;
            _liquidRipplesCheck.ButtonPressed = ls.InteractiveRipplesEnabled;
            _liquidRippleStrengthSpin.Value = ls.RippleStrength;
            _liquidRippleRadiusSpin.Value = ls.RippleRadius;
        }

        _propLiquidCacheBox.Visible = prop.Kind == ScenePropKind.LiquidCache;
        if (prop.Kind == ScenePropKind.LiquidCache)
        {
            var lc = prop.LiquidCache ?? new LiquidCacheSettings();
            var status = LiquidCacheStatusProvider?.Invoke(prop.PropId);
            var srcInfo = status?.Source ?? LiquidCacheScanner.InspectSource(lc.SourcePath);
            var prevInfo = status?.Preview;
            var statusSummary = prevInfo is { Exists: true }
                ? $"{srcInfo.DisplaySummary}  •  Preview: {prevInfo.DisplaySummary}"
                : srcInfo.DisplaySummary;
            _liquidCacheStatusLabel.Text = statusSummary;
            WorkspaceThemeManager.SetLabelColor(
                _liquidCacheStatusLabel,
                srcInfo.Exists
                    ? WorkspaceThemeManager.CurrentPalette.SeveritySuccess
                    : WorkspaceThemeManager.CurrentPalette.SeverityWarning);
            _liquidCachePathLabel.Text = string.IsNullOrWhiteSpace(lc.SourcePath)
                ? Loc.T("sequencer_inspector.liquid_cache_none")
                : System.IO.Path.GetFileName(lc.SourcePath);
            _liquidCachePathLabel.TooltipText = lc.SourcePath;
            _liquidCacheBakeAbcBtn.Visible = LiquidCacheScanner.IsAlembicPath(lc.SourcePath) && srcInfo.Exists;
            _liquidCacheFpsSpin.Value = lc.SourceFps;
            _liquidCacheOffsetSpin.Value = lc.StartOffsetSeconds;
            _liquidCacheSpeedSpin.Value = lc.PlaybackSpeed;
            var loopIdx = _liquidCacheLoopOption.GetItemIndex((int)lc.LoopMode);
            if (loopIdx >= 0) _liquidCacheLoopOption.Selected = loopIdx;
            var matIdx = _liquidCacheMatOption.GetItemIndex((int)lc.MaterialPreset);
            if (matIdx >= 0) _liquidCacheMatOption.Selected = matIdx;
            _liquidCacheTintBtn.Color = new Color(lc.TintColor.R, lc.TintColor.G, lc.TintColor.B, 1.0f);
            _liquidCacheOpacitySpin.Value = lc.Opacity;
            _liquidCacheRoughnessSpin.Value = lc.Roughness;
            _liquidCacheIorSpin.Value = lc.RefractionIor;
        }

        PopulatePropParticleVfxInspector(prop);
        PopulatePropSphLiquidInspector(prop);

        var supportsDeform = prop.Kind is not (ScenePropKind.LiquidSurface or ScenePropKind.LiquidCache or ScenePropKind.ParticleEmitter or ScenePropKind.SphLiquidVolume);
        _propDeformationBox.Visible = supportsDeform;
        if (supportsDeform)
        {
            var def = prop.Deformation ?? ObjectDeformationSettings.FromPreset(ObjectDeformationPreset.PlushCouch, enabled: false);
            _deformEnabledCheck.ButtonPressed = def.Enabled;
            _deformDetailsBox.Visible = def.Enabled;
            var presetIdx = _deformPresetOption.GetItemIndex((int)def.Preset);
            if (presetIdx >= 0) _deformPresetOption.Selected = presetIdx;
            var modeIdx = _deformModeOption.GetItemIndex((int)def.Mode);
            if (modeIdx >= 0) _deformModeOption.Selected = modeIdx;
            _deformMaxDepthSpin.Value = def.MaxIndentDepthMeters;
            _deformRadiusSpin.Value = def.ContactRadiusMeters;
            _deformVertRangeSpin.Value = def.VerticalContactRangeMeters;
            _deformFirmnessSpin.Value = def.Firmness;
            _deformEdgeBulgeSpin.Value = def.EdgeBulge;
            _deformWeightInfluenceSpin.Value = def.WeightInfluence;
            _deformRefWeightSpin.Value = def.ReferenceWeightKg;

            var status = PropDeformationStatusProvider?.Invoke(prop.PropId);
            if (!def.Enabled)
            {
                _deformStatusLabel.Text = status is { AvailableBlendShapeCount: > 0 } sOff
                    ? Loc.Format("sequencer_inspector.deform_status_off_morphs", sOff.AvailableBlendShapeCount)
                    : Loc.T("sequencer_inspector.deform_status_off");
                WorkspaceThemeManager.SetLabelColor(_deformStatusLabel, WorkspaceThemeManager.CurrentPalette.TextSecondary);
            }
            else if (status is PropDeformationRuntimeStatus st)
            {
                var backendName = (st.UsingBlendShapes, st.UsingVertexShader) switch
                {
                    (true, true) => Loc.T("sequencer_inspector.deform_backend_both"),
                    (true, false) => Loc.Format("sequencer_inspector.deform_backend_blendshapes", st.MatchedBlendShapeCount),
                    (false, true) => Loc.T("sequencer_inspector.deform_backend_shader"),
                    _ => Loc.T("sequencer_inspector.deform_backend_none")
                };
                _deformStatusLabel.Text = st.ActiveContactCount > 0
                    ? Loc.Format("sequencer_inspector.deform_status_active", backendName, st.ActiveContactCount, st.MaxIndentMeters * 100f)
                    : Loc.Format("sequencer_inspector.deform_status_idle", backendName);
                WorkspaceThemeManager.SetLabelColor(
                    _deformStatusLabel,
                    st.ActiveContactCount > 0
                        ? WorkspaceThemeManager.CurrentPalette.SeveritySuccess
                        : WorkspaceThemeManager.CurrentPalette.AccentHover);
            }
            else
            {
                _deformStatusLabel.Text = Loc.T("sequencer_inspector.deform_status_ready");
                WorkspaceThemeManager.SetLabelColor(_deformStatusLabel, WorkspaceThemeManager.CurrentPalette.AccentHover);
            }
        }

        _propCustomShaders.Bind(_project, prop.PropId);
    }

    private void RefreshSyncGroupInspector()
    {
        if (_project is null || _selection.ItemId is not string syncId ||
            _project.TryGetSyncGroup(syncId) is not MultiCharacterSyncGroup sync)
        {
            _emptyLabel.Visible = true;
            return;
        }

        _headerLabel.Text = Loc.Format("sequencer_inspector.sync_header", sync.Label);
        _syncBox.Visible = true;

        _syncLabelEdit.Text = sync.Label;
        _syncStartSpin.Value = sync.StartTime;
        _syncDurationSpin.Value = sync.DurationSeconds;
        _syncBlendSpin.Value = sync.BlendSeconds;
        _syncOffsetXSpin.Value = sync.RelativeOffset.X;
        _syncOffsetZSpin.Value = sync.RelativeOffset.Z;
        _syncYawSpin.Value = sync.RelativeYawDegrees;
        _syncHandIkCheck.ButtonPressed = sync.EnableHandContactIk;
        _syncHeightRatioSpin.Value = sync.ContactHeightRatio;
        _syncHeightRatioSpin.Editable = sync.EnableHandContactIk;

        _syncLeaderOption.Clear();
        _syncFollowerOption.Clear();
        _syncCharTrackIds.Clear();

        var leaderIdx = 0;
        var followerIdx = 0;
        for (var i = 0; i < _project.CharacterTracks.Count; i++)
        {
            var ct = _project.CharacterTracks[i];
            _syncCharTrackIds.Add(ct.TrackId);
            _syncLeaderOption.AddItem(ct.DisplayName);
            _syncFollowerOption.AddItem(ct.DisplayName);
            if (string.Equals(ct.TrackId, sync.LeaderCharacterTrackId, StringComparison.Ordinal))
                leaderIdx = i;
            if (string.Equals(ct.TrackId, sync.FollowerCharacterTrackId, StringComparison.Ordinal))
                followerIdx = i;
        }

        if (_syncCharTrackIds.Count > 0)
        {
            _syncLeaderOption.Selected = leaderIdx;
            _syncFollowerOption.Selected = followerIdx;
        }
    }

    private void ApplyPropFromUi()
    {
        if (_suppressEvents || _project is null || _selection.ItemId is not string propId)
            return;

        var existing = _project.TryGetProp(propId);
        if (existing is null)
            return;

        var anchors = existing.Anchors;
        if (_propSeatHeightRow.Visible && anchors.Count > 0 && anchors[0].SeatHeightMeters.HasValue)
        {
            var updatedAnchors = anchors.ToArray();
            updatedAnchors[0] = updatedAnchors[0] with { SeatHeightMeters = (float)_propSeatHeightSpin.Value };
            anchors = updatedAnchors;
        }

        var updated = existing with
        {
            DisplayName = string.IsNullOrWhiteSpace(_propNameEdit.Text) ? existing.DisplayName : _propNameEdit.Text.Trim(),
            Transform = TransformCueEvaluator.NormalizeCueTime(_getPlayheadTime()) <= 0f
                ? new SceneTransform(
                    new SceneVec3((float)_propPosXSpin.Value, (float)_propPosYSpin.Value, (float)_propPosZSpin.Value),
                    yawDegrees: (float)_propYawSpin.Value,
                    scale: (float)_propScaleSpin.Value,
                    pitchDegrees: (float)_propPitchSpin.Value,
                    rollDegrees: (float)_propRollSpin.Value)
                : existing.Transform,
            Visible = _propVisibleCheck.ButtonPressed,
            Anchors = anchors
        };

        if (updated != existing)
            _history.Execute(new UpdateScenePropCommand(_project, updated));
    }

    private void ApplyLiquidSurfacePreset(LiquidSurfacePreset preset)
    {
        if (_suppressEvents || _project is null || _selection.ItemId is not string propId)
            return;

        var existing = _project.TryGetProp(propId);
        if (existing is null || existing.Kind != ScenePropKind.LiquidSurface)
            return;

        var settings = LiquidSurfaceSettings.FromPreset(preset);
        var updated = existing with
        {
            Color = settings.ShallowColor,
            LiquidSurface = settings
        };
        if (updated != existing)
            _history.Execute(new UpdateScenePropCommand(_project, updated), allowMerge: false);
    }

    private void ApplyLiquidSurfaceFromUi()
    {
        if (_suppressEvents || _project is null || _selection.ItemId is not string propId)
            return;

        var existing = _project.TryGetProp(propId);
        if (existing is null || existing.Kind != ScenePropKind.LiquidSurface)
            return;

        var sc = _liquidShallowColorBtn.Color;
        var dc = _liquidDeepColorBtn.Color;
        var fc = _liquidFoamColorBtn.Color;
        var settings = new LiquidSurfaceSettings
        {
            Preset = LiquidSurfacePreset.Custom,
            WidthMeters = (float)_liquidWidthSpin.Value,
            DepthMeters = (float)_liquidDepthSpin.Value,
            MeshSubdivisions = (int)Math.Round(_liquidSubdivSpin.Value),
            WaveAmplitude = (float)_liquidWaveAmpSpin.Value,
            WaveFrequency = (float)_liquidWaveFreqSpin.Value,
            WaveSpeed = (float)_liquidWaveSpeedSpin.Value,
            WaveSteepness = (float)_liquidWaveSteepSpin.Value,
            ShallowColor = new SceneColor(sc.R, sc.G, sc.B, sc.A),
            DeepColor = new SceneColor(dc.R, dc.G, dc.B, dc.A),
            FoamColor = new SceneColor(fc.R, fc.G, fc.B, 1.0f),
            Opacity = (float)_liquidOpacitySpin.Value,
            Roughness = (float)_liquidRoughnessSpin.Value,
            RefractionIor = (float)_liquidIorSpin.Value,
            FoamThreshold = (float)_liquidFoamThresholdSpin.Value,
            FoamIntensity = (float)_liquidFoamIntensitySpin.Value,
            EmissionStrength = (float)_liquidEmissionSpin.Value,
            StylizedCel = _liquidCelCheck.ButtonPressed,
            InteractiveRipplesEnabled = _liquidRipplesCheck.ButtonPressed,
            RippleStrength = (float)_liquidRippleStrengthSpin.Value,
            RippleRadius = (float)_liquidRippleRadiusSpin.Value
        };

        var updated = existing with
        {
            Color = settings.ShallowColor,
            LiquidSurface = settings
        };
        if (updated != existing)
            _history.Execute(new UpdateScenePropCommand(_project, updated));
    }

    private void ApplyLiquidCacheFromUi()
    {
        if (_suppressEvents || _project is null || _selection.ItemId is not string propId)
            return;

        var existing = _project.TryGetProp(propId);
        if (existing is null || existing.Kind != ScenePropKind.LiquidCache)
            return;

        var cur = existing.LiquidCache ?? new LiquidCacheSettings();
        var tint = _liquidCacheTintBtn.Color;
        var updatedCache = cur with
        {
            SourceFps = (float)_liquidCacheFpsSpin.Value,
            StartOffsetSeconds = (float)_liquidCacheOffsetSpin.Value,
            PlaybackSpeed = (float)_liquidCacheSpeedSpin.Value,
            LoopMode = (LiquidCacheLoopMode)_liquidCacheLoopOption.GetSelectedId(),
            MaterialPreset = (LiquidCacheMaterialPreset)_liquidCacheMatOption.GetSelectedId(),
            TintColor = new SceneColor(tint.R, tint.G, tint.B, 1.0f),
            Opacity = (float)_liquidCacheOpacitySpin.Value,
            Roughness = (float)_liquidCacheRoughnessSpin.Value,
            RefractionIor = (float)_liquidCacheIorSpin.Value
        };

        var updated = existing with { LiquidCache = updatedCache };
        if (updated != existing)
            _history.Execute(new UpdateScenePropCommand(_project, updated));
    }

    private void ApplyPropDeformationPreset(ObjectDeformationPreset preset)
    {
        if (_suppressEvents || _project is null || _selection.ItemId is not string propId)
            return;

        var existing = _project.TryGetProp(propId);
        if (existing is null || existing.Kind is ScenePropKind.LiquidSurface or ScenePropKind.LiquidCache or ScenePropKind.ParticleEmitter)
            return;

        var cur = existing.Deformation;
        var next = ObjectDeformationSettings.FromPreset(preset, enabled: _deformEnabledCheck.ButtonPressed) with
        {
            Mode = (ObjectDeformationMode)_deformModeOption.GetSelectedId(),
            SurfaceTopLocalY = cur?.SurfaceTopLocalY,
            DeformDirectionLocal = cur?.DeformDirectionLocal ?? new SceneVec3(0f, -1f, 0f),
            ContactZones = cur?.ContactZones ?? []
        };

        var updated = existing with { Deformation = next };
        if (updated != existing)
            _history.Execute(new UpdateScenePropCommand(_project, updated), allowMerge: false);
    }

    private void ApplyPropDeformationFromUi()
    {
        if (_suppressEvents || _project is null || _selection.ItemId is not string propId)
            return;

        var existing = _project.TryGetProp(propId);
        if (existing is null || existing.Kind is ScenePropKind.LiquidSurface or ScenePropKind.LiquidCache or ScenePropKind.ParticleEmitter)
            return;

        var cur = existing.Deformation ?? ObjectDeformationSettings.FromPreset(ObjectDeformationPreset.PlushCouch, enabled: false);
        var enabled = _deformEnabledCheck.ButtonPressed;
        var next = cur with
        {
            Enabled = enabled,
            Preset = ObjectDeformationPreset.Custom,
            Mode = (ObjectDeformationMode)_deformModeOption.GetSelectedId(),
            MaxIndentDepthMeters = (float)_deformMaxDepthSpin.Value,
            ContactRadiusMeters = (float)_deformRadiusSpin.Value,
            VerticalContactRangeMeters = (float)_deformVertRangeSpin.Value,
            Firmness = (float)_deformFirmnessSpin.Value,
            EdgeBulge = (float)_deformEdgeBulgeSpin.Value,
            WeightInfluence = (float)_deformWeightInfluenceSpin.Value,
            ReferenceWeightKg = (float)_deformRefWeightSpin.Value
        };

        var updated = existing with { Deformation = next };
        if (updated != existing)
            _history.Execute(new UpdateScenePropCommand(_project, updated));
    }

    private void RefreshSceneryInspector()
    {
        if (_project is null || _selection.ItemId is not string sceneryId ||
            _project.TryGetScenery(sceneryId) is not SceneScenery scenery)
        {
            _emptyLabel.Visible = true;
            return;
        }

        _headerLabel.Text = Loc.Format("sequencer_inspector.header_scenery", scenery.DisplayName);
        _sceneryBox.Visible = true;

        var playhead = _getPlayheadTime();
        var liveTransform = EvaluationSampleProvider?.Invoke() is TimelineEvaluationSample sample &&
                            sample.SceneryTransformsById.TryGetValue(scenery.SceneryId, out var evalScenery)
            ? evalScenery
            : TransformCueEvaluator.EvaluateStaticTransform(scenery.Transform, scenery.TransformCues, playhead);
        UpdateTransformCueHintRow(_sceneryTransformCueHintRow, _sceneryTransformCueHintLabel, playhead);

        _sceneryNameEdit.Text = scenery.DisplayName;
        _sceneryPathLabel.Text = System.IO.Path.GetFileName(scenery.AssetPath);
        _sceneryPathLabel.TooltipText = scenery.AssetPath;
        _sceneryPosXSpin.Value = liveTransform.Position.X;
        _sceneryPosYSpin.Value = liveTransform.Position.Y;
        _sceneryPosZSpin.Value = liveTransform.Position.Z;
        _sceneryPitchSpin.Value = liveTransform.PitchDegrees;
        _sceneryYawSpin.Value = liveTransform.YawDegrees;
        _sceneryRollSpin.Value = liveTransform.RollDegrees;
        _sceneryScaleSpin.Value = liveTransform.Scale;
        _sceneryVisibleCheck.ButtonPressed = scenery.Visible;
        _sceneryHideFloorCheck.ButtonPressed = scenery.HideReferenceFloor;
        _sceneryCustomShaders.Bind(_project, scenery.SceneryId);
    }

    private void ApplySceneryFromUi()
    {
        if (_suppressEvents || _project is null || _selection.ItemId is not string sceneryId)
            return;

        var existing = _project.TryGetScenery(sceneryId);
        if (existing is null)
            return;

        var updated = existing with
        {
            DisplayName = string.IsNullOrWhiteSpace(_sceneryNameEdit.Text) ? existing.DisplayName : _sceneryNameEdit.Text.Trim(),
            Transform = TransformCueEvaluator.NormalizeCueTime(_getPlayheadTime()) <= 0f
                ? new SceneTransform(
                    new SceneVec3((float)_sceneryPosXSpin.Value, (float)_sceneryPosYSpin.Value, (float)_sceneryPosZSpin.Value),
                    yawDegrees: (float)_sceneryYawSpin.Value,
                    scale: (float)_sceneryScaleSpin.Value,
                    pitchDegrees: (float)_sceneryPitchSpin.Value,
                    rollDegrees: (float)_sceneryRollSpin.Value)
                : existing.Transform,
            Visible = _sceneryVisibleCheck.ButtonPressed,
            HideReferenceFloor = _sceneryHideFloorCheck.ButtonPressed
        };

        if (updated != existing)
            _history.Execute(new UpdateSceneSceneryCommand(_project, updated));
    }

    private void ApplySyncGroupFromUi()
    {
        if (_suppressEvents || _project is null || _selection.ItemId is not string syncId)
            return;

        var existing = _project.TryGetSyncGroup(syncId);
        if (existing is null || _syncCharTrackIds.Count < 2)
            return;

        var leaderId = _syncCharTrackIds[Math.Clamp(_syncLeaderOption.Selected, 0, _syncCharTrackIds.Count - 1)];
        var followerId = _syncCharTrackIds[Math.Clamp(_syncFollowerOption.Selected, 0, _syncCharTrackIds.Count - 1)];
        if (string.Equals(leaderId, followerId, StringComparison.Ordinal))
            return;

        var updated = existing with
        {
            Label = string.IsNullOrWhiteSpace(_syncLabelEdit.Text) ? existing.Label : _syncLabelEdit.Text.Trim(),
            LeaderCharacterTrackId = leaderId,
            FollowerCharacterTrackId = followerId,
            StartTime = (float)_syncStartSpin.Value,
            DurationSeconds = (float)_syncDurationSpin.Value,
            BlendSeconds = (float)_syncBlendSpin.Value,
            RelativeOffset = new SceneVec3((float)_syncOffsetXSpin.Value, existing.RelativeOffset.Y, (float)_syncOffsetZSpin.Value),
            RelativeYawDegrees = (float)_syncYawSpin.Value,
            EnableHandContactIk = _syncHandIkCheck.ButtonPressed,
            ContactHeightRatio = (float)_syncHeightRatioSpin.Value
        };

        if (updated != existing)
            _history.Execute(new UpdateSyncGroupCommand(_project, updated));
    }

    private void ApplyPropTransformChannel(bool editPos, bool editRot, bool editScale)
    {
        if (_suppressEvents || _project is null || _selection.ItemId is not string pid)
            return;

        var cueTime = TransformCueEvaluator.NormalizeCueTime(_getPlayheadTime());
        if (cueTime <= 0f)
        {
            ApplyPropFromUi();
            return;
        }

        _history.Execute(new UpsertTransformCueCommand(
            _project,
            SceneTransformCueTargetKind.Prop,
            pid,
            cueTime,
            position: editPos ? new SceneVec3((float)_propPosXSpin.Value, (float)_propPosYSpin.Value, (float)_propPosZSpin.Value) : null,
            yawDegrees: editRot ? (float)_propYawSpin.Value : null,
            scale: editScale ? (float)_propScaleSpin.Value : null,
            pitchDegrees: editRot ? (float)_propPitchSpin.Value : null,
            rollDegrees: editRot ? (float)_propRollSpin.Value : null));
    }

    private void ApplySceneryTransformChannel(bool editPos, bool editRot, bool editScale)
    {
        if (_suppressEvents || _project is null || _selection.ItemId is not string scId)
            return;

        var cueTime = TransformCueEvaluator.NormalizeCueTime(_getPlayheadTime());
        if (cueTime <= 0f)
        {
            ApplySceneryFromUi();
            return;
        }

        _history.Execute(new UpsertTransformCueCommand(
            _project,
            SceneTransformCueTargetKind.Scenery,
            scId,
            cueTime,
            position: editPos ? new SceneVec3((float)_sceneryPosXSpin.Value, (float)_sceneryPosYSpin.Value, (float)_sceneryPosZSpin.Value) : null,
            yawDegrees: editRot ? (float)_sceneryYawSpin.Value : null,
            scale: editScale ? (float)_sceneryScaleSpin.Value : null,
            pitchDegrees: editRot ? (float)_sceneryPitchSpin.Value : null,
            rollDegrees: editRot ? (float)_sceneryRollSpin.Value : null));
    }

    private void RefreshTransformCueInspector()
    {
        if (_project is null ||
            _selection.TrackId is not string ownerId ||
            _selection.ItemId is not string cueId ||
            _project.TryGetTransformCue(_selection.TargetKind, ownerId, cueId) is not SceneTransformCue cue)
        {
            _emptyLabel.Visible = true;
            return;
        }

        var ownerName = _selection.TargetKind switch
        {
            SceneTransformCueTargetKind.Character => _project.TryGetCharacterTrack(ownerId)?.DisplayName ?? ownerId,
            SceneTransformCueTargetKind.Prop => _project.TryGetProp(ownerId)?.DisplayName ?? ownerId,
            SceneTransformCueTargetKind.Scenery => _project.TryGetScenery(ownerId)?.DisplayName ?? ownerId,
            _ => ownerId
        };

        var fallbackTransform = ResolveBaseTransformForOwner(_selection.TargetKind, ownerId);

        _headerLabel.Text = Loc.Format("sequencer_inspector.header_transform_cue", cue.EffectiveLabel);
        _transformCueBox.Visible = true;
        _transformCueOwnerLabel.Text = Loc.Format("sequencer_inspector.transform_cue_owner", _selection.TargetKind, ownerName, cue.TypeBadge);

        _transformCueLabelEdit.Text = cue.Label ?? string.Empty;
        _transformCueTimeSpin.Value = cue.StartTime;

        _transformCueMoveCheck.ButtonPressed = cue.HasMove;
        var pos = cue.Position ?? fallbackTransform.Position;
        _transformCuePosXSpin.Value = pos.X;
        _transformCuePosYSpin.Value = pos.Y;
        _transformCuePosZSpin.Value = pos.Z;

        _transformCueRotateCheck.ButtonPressed = cue.HasRotate;
        _transformCuePitchSpin.Value = cue.PitchDegrees ?? fallbackTransform.PitchDegrees;
        _transformCueYawSpin.Value = cue.YawDegrees ?? fallbackTransform.YawDegrees;
        _transformCueRollSpin.Value = cue.RollDegrees ?? fallbackTransform.RollDegrees;

        _transformCueScaleCheck.ButtonPressed = cue.HasScale;
        _transformCueScaleSpin.Value = cue.Scale ?? fallbackTransform.Scale;

        SetTransformCueChannelEditability();
    }

    private SceneTransform ResolveBaseTransformForOwner(SceneTransformCueTargetKind targetKind, string ownerId)
    {
        if (_project is null)
            return SceneTransform.Identity;

        var sample = EvaluationSampleProvider?.Invoke();
        return targetKind switch
        {
            SceneTransformCueTargetKind.Character => sample is not null && sample.CharactersByTrackId.TryGetValue(ownerId, out var c)
                ? c.WorldTransform
                : (_project.TryGetCharacterTrack(ownerId)?.InitialTransform ?? SceneTransform.Identity),
            SceneTransformCueTargetKind.Prop => sample is not null && sample.PropTransformsById.TryGetValue(ownerId, out var p)
                ? p
                : (_project.TryGetProp(ownerId)?.Transform ?? SceneTransform.Identity),
            SceneTransformCueTargetKind.Scenery => sample is not null && sample.SceneryTransformsById.TryGetValue(ownerId, out var s)
                ? s
                : (_project.TryGetScenery(ownerId)?.Transform ?? SceneTransform.Identity),
            _ => SceneTransform.Identity
        };
    }

    private void SetTransformCueChannelEditability()
    {
        var moveOn = _transformCueMoveCheck.ButtonPressed;
        _transformCuePosXSpin.Editable = moveOn;
        _transformCuePosYSpin.Editable = moveOn;
        _transformCuePosZSpin.Editable = moveOn;
        var rotOn = _transformCueRotateCheck.ButtonPressed;
        _transformCuePitchSpin.Editable = rotOn;
        _transformCueYawSpin.Editable = rotOn;
        _transformCueRollSpin.Editable = rotOn;
        _transformCueScaleSpin.Editable = _transformCueScaleCheck.ButtonPressed;
    }

    private void ApplyTransformCueFromUi()
    {
        if (_suppressEvents || _project is null ||
            _selection.TrackId is not string ownerId ||
            _selection.ItemId is not string cueId ||
            _project.TryGetTransformCue(_selection.TargetKind, ownerId, cueId) is not SceneTransformCue existing)
        {
            return;
        }

        var trimmedLabel = (_transformCueLabelEdit.Text ?? string.Empty).Trim();
        var updated = existing with
        {
            Label = string.IsNullOrWhiteSpace(trimmedLabel) ? null : trimmedLabel,
            StartTime = MathF.Round(MathF.Max(0f, (float)_transformCueTimeSpin.Value), 2),
            Position = _transformCueMoveCheck.ButtonPressed
                ? new SceneVec3((float)_transformCuePosXSpin.Value, (float)_transformCuePosYSpin.Value, (float)_transformCuePosZSpin.Value)
                : null,
            PitchDegrees = _transformCueRotateCheck.ButtonPressed
                ? (float)_transformCuePitchSpin.Value
                : null,
            YawDegrees = _transformCueRotateCheck.ButtonPressed
                ? (float)_transformCueYawSpin.Value
                : null,
            RollDegrees = _transformCueRotateCheck.ButtonPressed
                ? (float)_transformCueRollSpin.Value
                : null,
            Scale = _transformCueScaleCheck.ButtonPressed
                ? (float)_transformCueScaleSpin.Value
                : null
        };

        if (updated != existing)
            _history.Execute(new UpdateTransformCueCommand(_project, _selection.TargetKind, ownerId, updated));
    }
}
