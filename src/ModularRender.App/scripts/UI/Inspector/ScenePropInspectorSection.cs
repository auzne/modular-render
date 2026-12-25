using System;
using System.Linq;
using Godot;
using ModularRender.App.Viewport;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Independent lazily instantiated inspector section for editing a selected <see cref="SceneProp"/>,
/// including Liquid Surface, Liquid Cache, Object Deformation, Custom Shaders, and lazily instantiated
/// Particle VFX and 3D SPH Liquid subsections.
/// </summary>
public sealed partial class ScenePropInspectorSection : SequencerInspectorSectionBase
{
    private readonly LineEdit _propNameEdit;
    private readonly HBoxContainer _propTransformCueHintRow;
    private readonly Label _propTransformCueHintLabel;
    private readonly SpinBox _propPosXSpin;
    private readonly SpinBox _propPosYSpin;
    private readonly SpinBox _propPosZSpin;
    private readonly SpinBox _propPitchSpin;
    private readonly SpinBox _propYawSpin;
    private readonly SpinBox _propRollSpin;
    private readonly SpinBox _propScaleSpin;
    private readonly Control _propSeatHeightRow;
    private readonly SpinBox _propSeatHeightSpin;
    private readonly CheckBox _propVisibleCheck;
    private readonly Button _propAddTransformCueBtn;
    private readonly CustomShaderInspectorSection _propCustomShaders;
    private readonly Button _removePropBtn;

    // Liquid Surface sub-section
    private readonly VBoxContainer _propLiquidSurfaceBox;
    private readonly OptionButton _liquidPresetOption;
    private readonly SpinBox _liquidWidthSpin;
    private readonly SpinBox _liquidDepthSpin;
    private readonly SpinBox _liquidSubdivSpin;
    private readonly SpinBox _liquidWaveAmpSpin;
    private readonly SpinBox _liquidWaveFreqSpin;
    private readonly SpinBox _liquidWaveSpeedSpin;
    private readonly SpinBox _liquidWaveSteepSpin;
    private readonly ColorPickerButton _liquidShallowColorBtn;
    private readonly ColorPickerButton _liquidDeepColorBtn;
    private readonly ColorPickerButton _liquidFoamColorBtn;
    private readonly SpinBox _liquidOpacitySpin;
    private readonly SpinBox _liquidRoughnessSpin;
    private readonly SpinBox _liquidIorSpin;
    private readonly SpinBox _liquidFoamThresholdSpin;
    private readonly SpinBox _liquidFoamIntensitySpin;
    private readonly SpinBox _liquidEmissionSpin;
    private readonly CheckBox _liquidCelCheck;
    private readonly CheckBox _liquidRipplesCheck;
    private readonly SpinBox _liquidRippleStrengthSpin;
    private readonly SpinBox _liquidRippleRadiusSpin;

    // Baked Liquid Cache sub-section
    private readonly VBoxContainer _propLiquidCacheBox;
    private readonly Label _liquidCacheStatusLabel;
    private readonly Label _liquidCachePathLabel;
    private readonly Button _liquidCacheReplaceBtn;
    private readonly Button _liquidCacheBakeAbcBtn;
    private readonly SpinBox _liquidCacheFpsSpin;
    private readonly SpinBox _liquidCacheOffsetSpin;
    private readonly SpinBox _liquidCacheSpeedSpin;
    private readonly OptionButton _liquidCacheLoopOption;
    private readonly OptionButton _liquidCacheMatOption;
    private readonly ColorPickerButton _liquidCacheTintBtn;
    private readonly SpinBox _liquidCacheOpacitySpin;
    private readonly SpinBox _liquidCacheRoughnessSpin;
    private readonly SpinBox _liquidCacheIorSpin;

    // Lazy hosts for specialized prop kinds
    private readonly VBoxContainer _specializedPropHost;
    private PropParticleVfxSubsection? _particleVfxSubsection;
    private PropSphLiquidSubsection? _sphLiquidSubsection;

    // Deterministic Object Deformation sub-section
    private readonly VBoxContainer _propDeformationBox;
    private readonly Label _deformStatusLabel;
    private readonly CheckBox _deformEnabledCheck;
    private readonly VBoxContainer _deformDetailsBox;
    private readonly OptionButton _deformPresetOption;
    private readonly OptionButton _deformModeOption;
    private readonly SpinBox _deformMaxDepthSpin;
    private readonly SpinBox _deformRadiusSpin;
    private readonly SpinBox _deformVertRangeSpin;
    private readonly SpinBox _deformFirmnessSpin;
    private readonly SpinBox _deformEdgeBulgeSpin;
    private readonly SpinBox _deformWeightInfluenceSpin;
    private readonly SpinBox _deformRefWeightSpin;

    public ScenePropInspectorSection(SequencerInspectorContext context)
        : base(context)
    {
        _propNameEdit = new LineEdit();
        _propNameEdit.TextSubmitted += _ => ApplyPropFromUi();
        _propNameEdit.FocusExited += ApplyPropFromUi;
        AddChild(MakeRow(Loc.T("sequencer_inspector.prop_name"), _propNameEdit));

        (_propTransformCueHintRow, _propTransformCueHintLabel) = CreateTransformCueHintRow();
        AddChild(_propTransformCueHintRow);

        _propPosXSpin = new SpinBox { MinValue = -25.0, MaxValue = 25.0, Step = 0.1, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _propPosXSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: true, editRot: false, editScale: false);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_x"), _propPosXSpin));

        _propPosYSpin = new SpinBox { MinValue = -10.0, MaxValue = 10.0, Step = 0.05, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _propPosYSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: true, editRot: false, editScale: false);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_y"), _propPosYSpin));

        _propPosZSpin = new SpinBox { MinValue = -25.0, MaxValue = 25.0, Step = 0.1, Format = "%s m", AllowGreater = true, AllowLesser = true };
        _propPosZSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: true, editRot: false, editScale: false);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_pos_z"), _propPosZSpin));

        _propPitchSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _propPitchSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: false, editRot: true, editScale: false);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_x"), _propPitchSpin));

        _propYawSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _propYawSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: false, editRot: true, editScale: false);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_y"), _propYawSpin));

        _propRollSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _propRollSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: false, editRot: true, editScale: false);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_rot_z"), _propRollSpin));

        _propScaleSpin = new SpinBox { MinValue = 0.001, MaxValue = 100.0, Step = 0.05, Value = 1.0, Format = "%s x", AllowGreater = true };
        _propScaleSpin.ValueChanged += _ => ApplyPropTransformChannel(editPos: false, editRot: false, editScale: true);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_scale"), _propScaleSpin));

        _propAddTransformCueBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.key_transform_cue"),
            TooltipText = Loc.T("sequencer_inspector.key_transform_cue_prop_tooltip")
        };
        _propAddTransformCueBtn.Pressed += () =>
        {
            if (Project is not null && Selection.ItemId is string pid)
                Context.RequestAddTransformCue(SceneTransformCueTargetKind.Prop, pid);
        };
        AddChild(_propAddTransformCueBtn);

        var propAddPathBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.add_motion_path"),
            TooltipText = Loc.T("sequencer_inspector.add_motion_path_prop_tooltip")
        };
        propAddPathBtn.Pressed += () =>
        {
            if (Project is not null && Selection.ItemId is string pid)
                Context.RequestAddPathSpline(PathSplineOwnerKind.Prop, pid);
        };
        AddChild(propAddPathBtn);

        _propSeatHeightSpin = new SpinBox { MinValue = 0.22, MaxValue = 1.15, Step = 0.02, Value = 0.46, Format = "%s m" };
        _propSeatHeightSpin.ValueChanged += _ => ApplyPropFromUi();
        _propSeatHeightRow = MakeRow(Loc.T("sequencer_inspector.prop_seat_height"), _propSeatHeightSpin);
        AddChild(_propSeatHeightRow);

        _propVisibleCheck = new CheckBox { Text = Loc.T("sequencer_inspector.prop_visible"), ButtonPressed = true };
        _propVisibleCheck.Toggled += _ => ApplyPropFromUi();
        AddChild(_propVisibleCheck);

        // Liquid Surface Controls
        _propLiquidSurfaceBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        AddChild(_propLiquidSurfaceBox);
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
            if (SuppressEvents) return;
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

        // Baked Liquid Cache Controls
        _propLiquidCacheBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        AddChild(_propLiquidCacheBox);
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
            if (Project is not null && Selection.ItemId is string pid)
                Context.RequestReplaceLiquidCacheFile(pid);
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
            if (Project is not null && Selection.ItemId is string pid)
                Context.RequestBakeAlembicLiquidPreview(pid);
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

        // Lazy host for Particle VFX & 3D SPH Liquid subsections
        _specializedPropHost = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        AddChild(_specializedPropHost);

        // Deterministic Object Deformation Controls
        _propDeformationBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        AddChild(_propDeformationBox);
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
        _propDeformationBox.AddChild(_deformEnabledCheck);

        _deformDetailsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _deformEnabledCheck.Toggled += enabled =>
        {
            _deformDetailsBox.Visible = enabled;
            ApplyPropDeformationFromUi();
        };
        _propDeformationBox.AddChild(_deformDetailsBox);

        _deformPresetOption = new OptionButton();
        _deformPresetOption.AddItem(Loc.T("sequencer_inspector.deform_preset_couch"), (int)ObjectDeformationPreset.PlushCouch);
        _deformPresetOption.AddItem(Loc.T("sequencer_inspector.deform_preset_mattress"), (int)ObjectDeformationPreset.SoftMattress);
        _deformPresetOption.AddItem(Loc.T("sequencer_inspector.deform_preset_cushion"), (int)ObjectDeformationPreset.MemoryFoamCushion);
        _deformPresetOption.AddItem(Loc.T("sequencer_inspector.deform_preset_firm"), (int)ObjectDeformationPreset.FirmUpholstery);
        _deformPresetOption.AddItem(Loc.T("common.custom"), (int)ObjectDeformationPreset.Custom);
        _deformPresetOption.ItemSelected += idx =>
        {
            if (SuppressEvents) return;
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

        AddChild(new HSeparator());
        _propCustomShaders = new CustomShaderInspectorSection(History, CustomShaderTargetKind.Prop);
        _propCustomShaders.ReloadShaderFilesRequested += () => Context.RequestReloadCustomShaders();
        _propCustomShaders.ShaderStatusProvider = id => Context.CustomShaderStatusProvider?.Invoke(id);
        AddChild(_propCustomShaders);
        AddChild(new HSeparator());

        _removePropBtn = new Button { Text = Loc.T("sequencer_inspector.prop_remove") };
        _removePropBtn.Pressed += () =>
        {
            if (Project is not null && Selection.ItemId is string propId)
            {
                History.Execute(new RemoveScenePropCommand(Project, propId), allowMerge: false);
                Context.NotifySelectionDeleted();
            }
        };
        AddChild(_removePropBtn);
    }

    public override void Refresh()
    {
        if (Project is null || Selection.ItemId is not string propId ||
            Project.TryGetProp(propId) is not SceneProp prop)
        {
            Context.ShowEmpty();
            return;
        }

        Context.SetHeader(Loc.Format("sequencer_inspector.prop_header", prop.DisplayName));
        Visible = true;

        var playhead = Context.GetPlayheadTime();
        var liveTransform = Context.EvaluationSampleProvider?.Invoke() is TimelineEvaluationSample sample &&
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
            var status = Context.LiquidCacheStatusProvider?.Invoke(prop.PropId);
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

        if (prop.Kind == ScenePropKind.ParticleEmitter)
        {
            if (_particleVfxSubsection is null)
            {
                _particleVfxSubsection = new PropParticleVfxSubsection(Context);
                _specializedPropHost.AddChild(_particleVfxSubsection);
                WorkspaceDockHost.ApplyResponsiveSizing(_particleVfxSubsection);
            }
            _particleVfxSubsection.Populate(prop);
        }
        else if (_particleVfxSubsection is not null)
        {
            _particleVfxSubsection.Visible = false;
        }

        if (prop.Kind == ScenePropKind.SphLiquidVolume)
        {
            if (_sphLiquidSubsection is null)
            {
                _sphLiquidSubsection = new PropSphLiquidSubsection(Context);
                _specializedPropHost.AddChild(_sphLiquidSubsection);
                WorkspaceDockHost.ApplyResponsiveSizing(_sphLiquidSubsection);
            }
            _sphLiquidSubsection.Populate(prop);
        }
        else if (_sphLiquidSubsection is not null)
        {
            _sphLiquidSubsection.Visible = false;
        }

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

            var status = Context.PropDeformationStatusProvider?.Invoke(prop.PropId);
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

        _propCustomShaders.Bind(Project, prop.PropId);
    }

    private void ApplyPropFromUi()
    {
        if (SuppressEvents || Project is null || Selection.ItemId is not string propId)
            return;

        var existing = Project.TryGetProp(propId);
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
            Transform = TransformCueEvaluator.NormalizeCueTime(Context.GetPlayheadTime()) <= 0f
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
            History.Execute(new UpdateScenePropCommand(Project, updated));
    }

    private void ApplyLiquidSurfacePreset(LiquidSurfacePreset preset)
    {
        if (SuppressEvents || Project is null || Selection.ItemId is not string propId)
            return;

        var existing = Project.TryGetProp(propId);
        if (existing is null || existing.Kind != ScenePropKind.LiquidSurface)
            return;

        var settings = LiquidSurfaceSettings.FromPreset(preset);
        var updated = existing with
        {
            Color = settings.ShallowColor,
            LiquidSurface = settings
        };
        if (updated != existing)
            History.Execute(new UpdateScenePropCommand(Project, updated), allowMerge: false);
    }

    private void ApplyLiquidSurfaceFromUi()
    {
        if (SuppressEvents || Project is null || Selection.ItemId is not string propId)
            return;

        var existing = Project.TryGetProp(propId);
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
            History.Execute(new UpdateScenePropCommand(Project, updated));
    }

    private void ApplyLiquidCacheFromUi()
    {
        if (SuppressEvents || Project is null || Selection.ItemId is not string propId)
            return;

        var existing = Project.TryGetProp(propId);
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
            History.Execute(new UpdateScenePropCommand(Project, updated));
    }

    private void ApplyPropDeformationPreset(ObjectDeformationPreset preset)
    {
        if (SuppressEvents || Project is null || Selection.ItemId is not string propId)
            return;

        var existing = Project.TryGetProp(propId);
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
            History.Execute(new UpdateScenePropCommand(Project, updated), allowMerge: false);
    }

    private void ApplyPropDeformationFromUi()
    {
        if (SuppressEvents || Project is null || Selection.ItemId is not string propId)
            return;

        var existing = Project.TryGetProp(propId);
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
            History.Execute(new UpdateScenePropCommand(Project, updated));
    }

    private void ApplyPropTransformChannel(bool editPos, bool editRot, bool editScale)
    {
        if (SuppressEvents || Project is null || Selection.ItemId is not string pid)
            return;

        var cueTime = TransformCueEvaluator.NormalizeCueTime(Context.GetPlayheadTime());
        if (cueTime <= 0f)
        {
            ApplyPropFromUi();
            return;
        }

        History.Execute(new UpsertTransformCueCommand(
            Project,
            SceneTransformCueTargetKind.Prop,
            pid,
            cueTime,
            position: editPos ? new SceneVec3((float)_propPosXSpin.Value, (float)_propPosYSpin.Value, (float)_propPosZSpin.Value) : null,
            yawDegrees: editRot ? (float)_propYawSpin.Value : null,
            scale: editScale ? (float)_propScaleSpin.Value : null,
            pitchDegrees: editRot ? (float)_propPitchSpin.Value : null,
            rollDegrees: editRot ? (float)_propRollSpin.Value : null));
    }
}
