using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Color Grading LUT, baseline Post-FX, cue Post-FX overrides, and keyframed Post-FX curve editor
/// hosted inside <see cref="EnvironmentInspectorSection"/>.
/// </summary>
public sealed partial class EnvironmentPostFxSubsection : VBoxContainer
{
    private static readonly BuiltInLutPresetId[] LutPresetOrder =
    [
        BuiltInLutPresetId.None,
        BuiltInLutPresetId.TealAndOrange,
        BuiltInLutPresetId.KodakWarmFilm,
        BuiltInLutPresetId.FujiCoolAnime,
        BuiltInLutPresetId.BleachBypass,
        BuiltInLutPresetId.VintageSepia,
        BuiltInLutPresetId.CyberpunkNeon,
        BuiltInLutPresetId.CustomCubeFile
    ];

    private static readonly KeyframeInterpolation[] PostFxInterpOrder =
    [
        KeyframeInterpolation.SmoothStep,
        KeyframeInterpolation.Linear,
        KeyframeInterpolation.Hold
    ];

    private readonly SequencerInspectorContext _context;
    private readonly Action _onEnvironmentChanged;

    // Color Grading LUT controls (shared between EnvironmentDefault & EnvironmentCue)
    private readonly OptionButton _envLutPresetOption;
    private readonly Control _envLutFileRow;
    private readonly LineEdit _envLutPathEdit;
    private readonly SpinBox _envLutIntensitySpin;
    private readonly Label _envLutStatusLabel;
    private readonly FileDialog _envLutFileDialog;

    // Environment Cue Post-FX overrides (mounted into EnvironmentInspectorSection's cue fields box)
    private readonly CheckBox _envCueBloomCheck;
    private readonly SpinBox _envCueBloomSpin;
    private readonly CheckBox _envCueVigCheck;
    private readonly SpinBox _envCueVigSpin;
    private readonly OptionButton _envCueDofOption;
    private readonly SpinBox _envCueDofBlurSpin;
    private readonly CheckBox _envCueDofFocusCheck;
    private readonly SpinBox _envCueDofFocusSpin;

    // Environment Default Post-FX baseline + Keyframed Curves controls
    private readonly VBoxContainer _envPostFxDefaultBox;
    private readonly CheckBox _envBaseExposureCheck;
    private readonly SpinBox _envBaseExposureSpin;
    private readonly CheckBox _envBaseBloomCheck;
    private readonly SpinBox _envBaseBloomSpin;
    private readonly SpinBox _envBaseBloomThreshSpin;
    private readonly SpinBox _envBaseVigSpin;
    private readonly SpinBox _envBaseVigSoftSpin;
    private readonly OptionButton _envBaseDofModeOption;
    private readonly SpinBox _envBaseDofBlurSpin;
    private readonly CheckBox _envBaseDofFocusCheck;
    private readonly SpinBox _envBaseDofFocusSpin;
    private readonly AudioReactiveBindingEditor _envBloomAudioEditor;
    private readonly AudioReactiveBindingEditor _envExposureAudioEditor;

    // Keyframed Post-FX Curves editor
    private readonly PostFxCurvePreviewControl _postFxCurvePreview;
    private readonly Button _addPostFxKfBtn;
    private readonly VBoxContainer _postFxKfEditorBox;
    private readonly OptionButton _postFxKfSelectOption;
    private readonly Button _postFxKfJumpBtn;
    private readonly Button _postFxKfDeleteBtn;
    private readonly SpinBox _postFxKfTimeSpin;
    private readonly OptionButton _postFxKfInterpOption;
    private readonly CheckBox _postFxKfExpCheck;
    private readonly SpinBox _postFxKfExpSpin;
    private readonly CheckBox _postFxKfBloomCheck;
    private readonly SpinBox _postFxKfBloomSpin;
    private readonly CheckBox _postFxKfVigCheck;
    private readonly SpinBox _postFxKfVigSpin;
    private readonly OptionButton _postFxKfDofModeOption;
    private readonly CheckBox _postFxKfDofBlurCheck;
    private readonly SpinBox _postFxKfDofBlurSpin;
    private readonly CheckBox _postFxKfDofFocusCheck;
    private readonly SpinBox _postFxKfDofFocusSpin;
    private readonly CheckBox _postFxKfLutCheck;
    private readonly SpinBox _postFxKfLutSpin;

    private readonly List<string> _postFxKfIds = [];
    private string? _selectedPostFxKfId;

    public EnvironmentPostFxSubsection(
        SequencerInspectorContext context,
        VBoxContainer envCueFieldsBox,
        Action onEnvironmentChanged)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _onEnvironmentChanged = onEnvironmentChanged ?? throw new ArgumentNullException(nameof(onEnvironmentChanged));
        SizeFlagsHorizontal = SizeFlags.ExpandFill;

        AddChild(new HSeparator());
        AddChild(new Label
        {
            Text = Loc.T("postfx.lut_section_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _envLutPresetOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var preset in LutPresetOrder)
            _envLutPresetOption.AddItem(BuiltInLutCatalog.GetDisplayName(preset));
        _envLutPresetOption.ItemSelected += _ => _onEnvironmentChanged();
        AddChild(MakeRow(Loc.T("postfx.lut_preset"), _envLutPresetOption));

        var lutPathRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _envLutPathEdit = new LineEdit
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            PlaceholderText = Loc.T("postfx.lut_path_placeholder")
        };
        _envLutPathEdit.TextSubmitted += _ => _onEnvironmentChanged();
        _envLutPathEdit.FocusExited += _onEnvironmentChanged;
        lutPathRow.AddChild(_envLutPathEdit);

        var browseLutBtn = new Button { Text = Loc.T("common.browse") };
        browseLutBtn.Pressed += () => _envLutFileDialog?.PopupCenteredRatio(0.55f);
        lutPathRow.AddChild(browseLutBtn);

        var clearLutBtn = new Button { Text = "x", TooltipText = Loc.T("common.clear") };
        clearLutBtn.Pressed += () =>
        {
            _envLutPathEdit.Text = string.Empty;
            if (_envLutPresetOption.Selected == Array.IndexOf(LutPresetOrder, BuiltInLutPresetId.CustomCubeFile))
                _envLutPresetOption.Selected = 0;
            _onEnvironmentChanged();
        };
        lutPathRow.AddChild(clearLutBtn);
        _envLutFileRow = MakeRow(Loc.T("postfx.lut_file"), lutPathRow);
        AddChild(_envLutFileRow);

        _envLutIntensitySpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 1.0 };
        _envLutIntensitySpin.ValueChanged += _ => _onEnvironmentChanged();
        AddChild(MakeRow(Loc.T("postfx.lut_intensity"), _envLutIntensitySpin));

        _envLutStatusLabel = new Label
        {
            Visible = false,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        AddChild(_envLutStatusLabel);

        var useNativeLutDialog = !string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);
        _envLutFileDialog = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenFile,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = useNativeLutDialog,
            Exclusive = true,
            Transient = true,
            Title = Loc.T("postfx.lut_browse_title"),
            Filters = ["*.cube ; Color Grading LUT (.cube)"]
        };
        _envLutFileDialog.FileSelected += path =>
        {
            _envLutPathEdit.Text = path;
            var customIdx = Array.IndexOf(LutPresetOrder, BuiltInLutPresetId.CustomCubeFile);
            if (customIdx >= 0)
                _envLutPresetOption.Selected = customIdx;
            _onEnvironmentChanged();
        };
        AddChild(_envLutFileDialog);

        // Cue-level Post-FX overrides (shown inside envCueFieldsBox)
        envCueFieldsBox.AddChild(new HSeparator());
        envCueFieldsBox.AddChild(new Label
        {
            Text = Loc.T("postfx.cue_overrides_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _envCueBloomCheck = new CheckBox { Text = Loc.T("postfx.override_bloom") };
        _envCueBloomCheck.Toggled += _ => _onEnvironmentChanged();
        envCueFieldsBox.AddChild(_envCueBloomCheck);
        _envCueBloomSpin = new SpinBox { MinValue = 0.0, MaxValue = 3.0, Step = 0.05, Value = 0.25 };
        _envCueBloomSpin.ValueChanged += _ => _onEnvironmentChanged();
        envCueFieldsBox.AddChild(MakeRow(Loc.T("postfx.bloom_intensity"), _envCueBloomSpin));

        _envCueVigCheck = new CheckBox { Text = Loc.T("postfx.override_vignette") };
        _envCueVigCheck.Toggled += _ => _onEnvironmentChanged();
        envCueFieldsBox.AddChild(_envCueVigCheck);
        _envCueVigSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 0.25 };
        _envCueVigSpin.ValueChanged += _ => _onEnvironmentChanged();
        envCueFieldsBox.AddChild(MakeRow(Loc.T("postfx.vignette_intensity"), _envCueVigSpin));

        _envCueDofOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _envCueDofOption.AddItem(Loc.T("postfx.dof_mode_inherit"));
        _envCueDofOption.AddItem(Loc.T("postfx.dof_mode_on"));
        _envCueDofOption.AddItem(Loc.T("postfx.dof_mode_off"));
        _envCueDofOption.ItemSelected += _ => _onEnvironmentChanged();
        envCueFieldsBox.AddChild(MakeRow(Loc.T("postfx.dof_mode"), _envCueDofOption));

        _envCueDofBlurSpin = new SpinBox { MinValue = 0.0, MaxValue = 0.5, Step = 0.01, Value = 0.08 };
        _envCueDofBlurSpin.ValueChanged += _ => _onEnvironmentChanged();
        envCueFieldsBox.AddChild(MakeRow(Loc.T("postfx.dof_blur"), _envCueDofBlurSpin));

        _envCueDofFocusCheck = new CheckBox { Text = Loc.T("postfx.override_dof_focus") };
        _envCueDofFocusCheck.Toggled += _ => _onEnvironmentChanged();
        envCueFieldsBox.AddChild(_envCueDofFocusCheck);
        _envCueDofFocusSpin = new SpinBox { MinValue = 0.2, MaxValue = 50.0, Step = 0.1, Value = 3.2, Format = "%s m" };
        _envCueDofFocusSpin.ValueChanged += _ => _onEnvironmentChanged();
        envCueFieldsBox.AddChild(MakeRow(Loc.T("postfx.dof_focus_distance"), _envCueDofFocusSpin));

        // Default-level Post-FX baseline + Keyframed Curves
        _envPostFxDefaultBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _envPostFxDefaultBox.AddThemeConstantOverride("separation", 4);
        AddChild(_envPostFxDefaultBox);

        _envPostFxDefaultBox.AddChild(new HSeparator());
        _envPostFxDefaultBox.AddChild(new Label
        {
            Text = Loc.T("postfx.baseline_section_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _envBaseExposureCheck = new CheckBox { Text = Loc.T("postfx.override_exposure") };
        _envBaseExposureCheck.Toggled += _ => _onEnvironmentChanged();
        _envPostFxDefaultBox.AddChild(_envBaseExposureCheck);
        _envBaseExposureSpin = new SpinBox { MinValue = 0.1, MaxValue = 5.0, Step = 0.05, Value = 1.0 };
        _envBaseExposureSpin.ValueChanged += _ => _onEnvironmentChanged();
        _envPostFxDefaultBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_exposure"), _envBaseExposureSpin));

        _envBaseBloomCheck = new CheckBox { Text = Loc.T("postfx.override_bloom") };
        _envBaseBloomCheck.Toggled += _ => _onEnvironmentChanged();
        _envPostFxDefaultBox.AddChild(_envBaseBloomCheck);
        _envBaseBloomSpin = new SpinBox { MinValue = 0.0, MaxValue = 3.0, Step = 0.05, Value = 0.22 };
        _envBaseBloomSpin.ValueChanged += _ => _onEnvironmentChanged();
        _envPostFxDefaultBox.AddChild(MakeRow(Loc.T("postfx.bloom_intensity"), _envBaseBloomSpin));

        _envBaseBloomThreshSpin = new SpinBox { MinValue = 0.0, MaxValue = 4.0, Step = 0.05, Value = 0.95 };
        _envBaseBloomThreshSpin.ValueChanged += _ => _onEnvironmentChanged();
        _envPostFxDefaultBox.AddChild(MakeRow(Loc.T("postfx.bloom_threshold"), _envBaseBloomThreshSpin));

        _envBaseVigSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 0.0 };
        _envBaseVigSpin.ValueChanged += _ => _onEnvironmentChanged();
        _envPostFxDefaultBox.AddChild(MakeRow(Loc.T("postfx.vignette_intensity"), _envBaseVigSpin));

        _envBaseVigSoftSpin = new SpinBox { MinValue = 0.05, MaxValue = 1.0, Step = 0.05, Value = 0.48 };
        _envBaseVigSoftSpin.ValueChanged += _ => _onEnvironmentChanged();
        _envPostFxDefaultBox.AddChild(MakeRow(Loc.T("postfx.vignette_softness"), _envBaseVigSoftSpin));

        _envBaseDofModeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _envBaseDofModeOption.AddItem(Loc.T("postfx.dof_mode_follow_shot"));
        _envBaseDofModeOption.AddItem(Loc.T("postfx.dof_mode_on"));
        _envBaseDofModeOption.AddItem(Loc.T("postfx.dof_mode_off"));
        _envBaseDofModeOption.ItemSelected += _ => _onEnvironmentChanged();
        _envPostFxDefaultBox.AddChild(MakeRow(Loc.T("postfx.dof_mode"), _envBaseDofModeOption));

        _envBaseDofBlurSpin = new SpinBox { MinValue = 0.0, MaxValue = 0.5, Step = 0.01, Value = 0.08 };
        _envBaseDofBlurSpin.ValueChanged += _ => _onEnvironmentChanged();
        _envPostFxDefaultBox.AddChild(MakeRow(Loc.T("postfx.dof_blur"), _envBaseDofBlurSpin));

        _envBaseDofFocusCheck = new CheckBox { Text = Loc.T("postfx.override_dof_focus") };
        _envBaseDofFocusCheck.Toggled += _ => _onEnvironmentChanged();
        _envPostFxDefaultBox.AddChild(_envBaseDofFocusCheck);
        _envBaseDofFocusSpin = new SpinBox { MinValue = 0.2, MaxValue = 50.0, Step = 0.1, Value = 3.2, Format = "%s m" };
        _envBaseDofFocusSpin.ValueChanged += _ => _onEnvironmentChanged();
        _envPostFxDefaultBox.AddChild(MakeRow(Loc.T("postfx.dof_focus_distance"), _envBaseDofFocusSpin));

        // Audio-Reactive Post-FX (Bloom & Exposure)
        _envPostFxDefaultBox.AddChild(new HSeparator());
        _envPostFxDefaultBox.AddChild(new Label
        {
            Text = Loc.T("postfx.audio_reactive_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _envBloomAudioEditor = new AudioReactiveBindingEditor(
            toggleText: Loc.T("postfx.audio_reactive_bloom"),
            boostLabel: Loc.T("postfx.audio_reactive_bloom_boost"),
            minBoost: -2.0f,
            maxBoost: 4.0f,
            boostStep: 0.05f,
            defaultBoost: 0.80f,
            onChanged: _onEnvironmentChanged);
        _envPostFxDefaultBox.AddChild(_envBloomAudioEditor);

        _envExposureAudioEditor = new AudioReactiveBindingEditor(
            toggleText: Loc.T("postfx.audio_reactive_exposure"),
            boostLabel: Loc.T("postfx.audio_reactive_exposure_delta"),
            minBoost: -2.0f,
            maxBoost: 4.0f,
            boostStep: 0.05f,
            defaultBoost: 0.45f,
            onChanged: _onEnvironmentChanged);
        _envPostFxDefaultBox.AddChild(_envExposureAudioEditor);

        // Keyframed Post-FX Curves
        _envPostFxDefaultBox.AddChild(new HSeparator());
        _envPostFxDefaultBox.AddChild(new Label
        {
            Text = Loc.T("postfx.curves_section_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _postFxCurvePreview = new PostFxCurvePreviewControl
        {
            CustomMinimumSize = new Vector2(0f, 84f),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _postFxCurvePreview.KeyframeClicked += kfId =>
        {
            _selectedPostFxKfId = kfId;
            RefreshKeyframesUi();
            var kf = _context.Project?.TryGetPostFxKeyframe(kfId);
            if (kf is not null)
                _context.RequestJumpToTime(kf.TimeSeconds);
        };
        _envPostFxDefaultBox.AddChild(_postFxCurvePreview);

        _envPostFxDefaultBox.AddChild(new Label
        {
            Text = Loc.T("postfx.curve_legend"),
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel,
            ClipText = true
        });

        _addPostFxKfBtn = new Button
        {
            Text = Loc.T("postfx.add_keyframe_btn"),
            TooltipText = Loc.T("postfx.add_keyframe_tooltip")
        };
        _addPostFxKfBtn.Pressed += OnAddPostFxKeyframeAtPlayhead;
        _envPostFxDefaultBox.AddChild(_addPostFxKfBtn);

        _postFxKfEditorBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _postFxKfEditorBox.AddThemeConstantOverride("separation", 4);
        _envPostFxDefaultBox.AddChild(_postFxKfEditorBox);

        var kfSelectRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _postFxKfSelectOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _postFxKfSelectOption.ItemSelected += idx =>
        {
            if (_context.SuppressEvents)
                return;
            if (idx >= 0 && idx < _postFxKfIds.Count)
            {
                _selectedPostFxKfId = _postFxKfIds[(int)idx];
                RefreshKeyframesUi();
            }
        };
        kfSelectRow.AddChild(_postFxKfSelectOption);

        _postFxKfJumpBtn = new Button { Text = Loc.T("postfx.kf_jump_btn"), TooltipText = Loc.T("postfx.kf_jump_tooltip") };
        _postFxKfJumpBtn.Pressed += () =>
        {
            if (_context.Project?.TryGetPostFxKeyframe(_selectedPostFxKfId ?? string.Empty) is PostFxKeyframe kf)
                _context.RequestJumpToTime(kf.TimeSeconds);
        };
        kfSelectRow.AddChild(_postFxKfJumpBtn);

        _postFxKfDeleteBtn = new Button { Text = "x", TooltipText = Loc.T("postfx.kf_delete_tooltip") };
        _postFxKfDeleteBtn.Pressed += () =>
        {
            if (_context.Project is not null && !string.IsNullOrWhiteSpace(_selectedPostFxKfId))
            {
                var delId = _selectedPostFxKfId;
                _selectedPostFxKfId = null;
                _context.History.Execute(new RemovePostFxKeyframeCommand(_context.Project, delId), allowMerge: false);
            }
        };
        kfSelectRow.AddChild(_postFxKfDeleteBtn);
        _postFxKfEditorBox.AddChild(kfSelectRow);

        _postFxKfTimeSpin = new SpinBox { MinValue = 0.0, MaxValue = 600.0, Step = 0.05, Format = "%s s" };
        _postFxKfTimeSpin.ValueChanged += _ => ApplySelectedPostFxKeyframeFromUi();
        _postFxKfEditorBox.AddChild(MakeRow(Loc.T("postfx.kf_time"), _postFxKfTimeSpin));

        _postFxKfInterpOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _postFxKfInterpOption.AddItem(Loc.T("sequencer_inspector.kf_smoothstep"));
        _postFxKfInterpOption.AddItem(Loc.T("sequencer_inspector.kf_linear"));
        _postFxKfInterpOption.AddItem(Loc.T("sequencer_inspector.kf_hold"));
        _postFxKfInterpOption.ItemSelected += _ => ApplySelectedPostFxKeyframeFromUi();
        _postFxKfEditorBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_curve"), _postFxKfInterpOption));

        _postFxKfExpCheck = new CheckBox { Text = Loc.T("sequencer_inspector.field_exposure") };
        _postFxKfExpCheck.Toggled += _ => ApplySelectedPostFxKeyframeFromUi();
        _postFxKfExpSpin = new SpinBox { MinValue = 0.1, MaxValue = 5.0, Step = 0.05, Value = 1.0 };
        _postFxKfExpSpin.ValueChanged += _ => ApplySelectedPostFxKeyframeFromUi();
        _postFxKfEditorBox.AddChild(MakeToggleSpinRow(_postFxKfExpCheck, _postFxKfExpSpin));

        _postFxKfBloomCheck = new CheckBox { Text = Loc.T("postfx.bloom_short") };
        _postFxKfBloomCheck.Toggled += _ => ApplySelectedPostFxKeyframeFromUi();
        _postFxKfBloomSpin = new SpinBox { MinValue = 0.0, MaxValue = 3.0, Step = 0.05, Value = 0.25 };
        _postFxKfBloomSpin.ValueChanged += _ => ApplySelectedPostFxKeyframeFromUi();
        _postFxKfEditorBox.AddChild(MakeToggleSpinRow(_postFxKfBloomCheck, _postFxKfBloomSpin));

        _postFxKfVigCheck = new CheckBox { Text = Loc.T("postfx.vignette_short") };
        _postFxKfVigCheck.Toggled += _ => ApplySelectedPostFxKeyframeFromUi();
        _postFxKfVigSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 0.25 };
        _postFxKfVigSpin.ValueChanged += _ => ApplySelectedPostFxKeyframeFromUi();
        _postFxKfEditorBox.AddChild(MakeToggleSpinRow(_postFxKfVigCheck, _postFxKfVigSpin));

        _postFxKfDofModeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _postFxKfDofModeOption.AddItem(Loc.T("postfx.dof_mode_inherit"));
        _postFxKfDofModeOption.AddItem(Loc.T("postfx.dof_mode_on"));
        _postFxKfDofModeOption.AddItem(Loc.T("postfx.dof_mode_off"));
        _postFxKfDofModeOption.ItemSelected += _ => ApplySelectedPostFxKeyframeFromUi();
        _postFxKfEditorBox.AddChild(MakeRow(Loc.T("postfx.dof_mode"), _postFxKfDofModeOption));

        _postFxKfDofBlurCheck = new CheckBox { Text = Loc.T("postfx.dof_blur") };
        _postFxKfDofBlurCheck.Toggled += _ => ApplySelectedPostFxKeyframeFromUi();
        _postFxKfDofBlurSpin = new SpinBox { MinValue = 0.0, MaxValue = 0.5, Step = 0.01, Value = 0.08 };
        _postFxKfDofBlurSpin.ValueChanged += _ => ApplySelectedPostFxKeyframeFromUi();
        _postFxKfEditorBox.AddChild(MakeToggleSpinRow(_postFxKfDofBlurCheck, _postFxKfDofBlurSpin));

        _postFxKfDofFocusCheck = new CheckBox { Text = Loc.T("postfx.dof_focus_short") };
        _postFxKfDofFocusCheck.Toggled += _ => ApplySelectedPostFxKeyframeFromUi();
        _postFxKfDofFocusSpin = new SpinBox { MinValue = 0.2, MaxValue = 50.0, Step = 0.1, Value = 3.2, Format = "%s m" };
        _postFxKfDofFocusSpin.ValueChanged += _ => ApplySelectedPostFxKeyframeFromUi();
        _postFxKfEditorBox.AddChild(MakeToggleSpinRow(_postFxKfDofFocusCheck, _postFxKfDofFocusSpin));

        _postFxKfLutCheck = new CheckBox { Text = Loc.T("postfx.lut_short") };
        _postFxKfLutCheck.Toggled += _ => ApplySelectedPostFxKeyframeFromUi();
        _postFxKfLutSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 1.0 };
        _postFxKfLutSpin.ValueChanged += _ => ApplySelectedPostFxKeyframeFromUi();
        _postFxKfEditorBox.AddChild(MakeToggleSpinRow(_postFxKfLutCheck, _postFxKfLutSpin));
    }

    public void RefreshDefaultUi()
    {
        var project = _context.Project;
        if (project is null)
            return;

        _envPostFxDefaultBox.Visible = true;
        var postFx = project.EnvironmentTrack.PostFx ?? new EnvironmentPostFxSettings();
        var lookDef = LookbookPresetCatalog.Get(project.EnvironmentTrack.DefaultPreset);

        var lutIdx = Array.IndexOf(LutPresetOrder, postFx.LutPreset);
        _envLutPresetOption.Selected = lutIdx >= 0 ? lutIdx : 0;
        _envLutPathEdit.Text = postFx.LutFilePath ?? string.Empty;
        _envLutFileRow.Visible = postFx.LutPreset == BuiltInLutPresetId.CustomCubeFile || !string.IsNullOrWhiteSpace(postFx.LutFilePath);
        _envLutIntensitySpin.Value = postFx.LutIntensity;
        UpdateLutStatusLabel();

        _envBaseExposureCheck.ButtonPressed = postFx.ExposureOverride.HasValue;
        _envBaseExposureSpin.Value = postFx.ExposureOverride ?? lookDef.Exposure;
        _envBaseExposureSpin.Editable = postFx.ExposureOverride.HasValue;

        _envBaseBloomCheck.ButtonPressed = postFx.BloomIntensityOverride.HasValue;
        _envBaseBloomSpin.Value = postFx.BloomIntensityOverride ?? lookDef.GlowIntensity;
        _envBaseBloomSpin.Editable = postFx.BloomIntensityOverride.HasValue;

        _envBaseBloomThreshSpin.Value = postFx.BloomThreshold;
        _envBaseVigSpin.Value = postFx.VignetteIntensity;
        _envBaseVigSoftSpin.Value = postFx.VignetteSoftness;

        _envBaseDofModeOption.Selected = postFx.DofEnabledOverride switch
        {
            true => 1,
            false => 2,
            null => 0
        };
        _envBaseDofBlurSpin.Value = postFx.DofBlurAmount;
        _envBaseDofFocusCheck.ButtonPressed = postFx.DofFocusDistanceOverride.HasValue;
        _envBaseDofFocusSpin.Value = postFx.DofFocusDistanceOverride ?? 3.2f;
        _envBaseDofFocusSpin.Editable = postFx.DofFocusDistanceOverride.HasValue;

        _envBloomAudioEditor.Refresh(postFx.BloomAudioReactive, project.AudioTracks);
        _envExposureAudioEditor.Refresh(postFx.ExposureAudioReactive, project.AudioTracks);

        if (!string.IsNullOrWhiteSpace(_context.Selection.ItemId))
            _selectedPostFxKfId = _context.Selection.ItemId;

        RefreshKeyframesUi();
    }

    public void RefreshCueUi(EnvironmentCue cue)
    {
        _envPostFxDefaultBox.Visible = false;
        var basePostFx = _context.Project?.EnvironmentTrack.PostFx ?? new EnvironmentPostFxSettings();
        var presetDef = LookbookPresetCatalog.Get(cue.Preset);

        var lutPreset = cue.LutPresetOverride ?? basePostFx.LutPreset;
        var lutIdx = Array.IndexOf(LutPresetOrder, lutPreset);
        _envLutPresetOption.Selected = lutIdx >= 0 ? lutIdx : 0;
        var lutPath = cue.LutFilePathOverride ?? (lutPreset == BuiltInLutPresetId.CustomCubeFile ? basePostFx.LutFilePath : null);
        _envLutPathEdit.Text = lutPath ?? string.Empty;
        _envLutFileRow.Visible = lutPreset == BuiltInLutPresetId.CustomCubeFile || !string.IsNullOrWhiteSpace(lutPath);
        _envLutIntensitySpin.Value = cue.LutIntensityOverride ?? basePostFx.LutIntensity;
        UpdateLutStatusLabel();

        _envCueBloomCheck.ButtonPressed = cue.BloomIntensityOverride.HasValue;
        _envCueBloomSpin.Value = cue.BloomIntensityOverride ?? presetDef.GlowIntensity;
        _envCueBloomSpin.Editable = cue.BloomIntensityOverride.HasValue;

        _envCueVigCheck.ButtonPressed = cue.VignetteIntensityOverride.HasValue;
        _envCueVigSpin.Value = cue.VignetteIntensityOverride ?? basePostFx.VignetteIntensity;
        _envCueVigSpin.Editable = cue.VignetteIntensityOverride.HasValue;

        _envCueDofOption.Selected = cue.DofEnabledOverride switch
        {
            true => 1,
            false => 2,
            null => 0
        };
        _envCueDofBlurSpin.Value = cue.DofBlurAmountOverride ?? basePostFx.DofBlurAmount;
        _envCueDofFocusCheck.ButtonPressed = cue.DofFocusDistanceOverride.HasValue;
        _envCueDofFocusSpin.Value = cue.DofFocusDistanceOverride ?? basePostFx.DofFocusDistanceOverride ?? 3.2f;
        _envCueDofFocusSpin.Editable = cue.DofFocusDistanceOverride.HasValue;
    }

    public void RefreshKeyframesUi()
    {
        var project = _context.Project;
        if (project is null)
            return;

        var postFx = project.EnvironmentTrack.PostFx ?? new EnvironmentPostFxSettings();
        var kfs = PostFxCurveEvaluator.OrderKeyframes(postFx.Keyframes);

        var prevSuppress = _context.SuppressEvents;
        _context.SuppressEvents = true;
        try
        {
            _postFxKfSelectOption.Clear();
            _postFxKfIds.Clear();

            var selectedIdx = -1;
            for (var i = 0; i < kfs.Count; i++)
            {
                var kf = kfs[i];
                _postFxKfIds.Add(kf.KeyframeId);
                _postFxKfSelectOption.AddItem(
                    string.Create(CultureInfo.InvariantCulture, $"@{kf.TimeSeconds:0.00}s — {kf.EffectiveLabel}"),
                    i);
                if (string.Equals(kf.KeyframeId, _selectedPostFxKfId, StringComparison.Ordinal))
                    selectedIdx = i;
            }

            if (kfs.Count == 0)
            {
                _selectedPostFxKfId = null;
                _postFxKfEditorBox.Visible = false;
            }
            else
            {
                if (selectedIdx < 0)
                {
                    selectedIdx = 0;
                    _selectedPostFxKfId = kfs[0].KeyframeId;
                }

                _postFxKfSelectOption.Selected = selectedIdx;
                _postFxKfEditorBox.Visible = true;

                var active = kfs[selectedIdx];
                _postFxKfTimeSpin.Value = active.TimeSeconds;
                var interpIdx = Array.IndexOf(PostFxInterpOrder, active.Interpolation);
                _postFxKfInterpOption.Selected = interpIdx >= 0 ? interpIdx : 0;

                _postFxKfExpCheck.ButtonPressed = active.Exposure.HasValue;
                _postFxKfExpSpin.Value = active.Exposure ?? 1.0f;
                _postFxKfExpSpin.Editable = active.Exposure.HasValue;

                _postFxKfBloomCheck.ButtonPressed = active.BloomIntensity.HasValue;
                _postFxKfBloomSpin.Value = active.BloomIntensity ?? 0.25f;
                _postFxKfBloomSpin.Editable = active.BloomIntensity.HasValue;

                _postFxKfVigCheck.ButtonPressed = active.VignetteIntensity.HasValue;
                _postFxKfVigSpin.Value = active.VignetteIntensity ?? 0.25f;
                _postFxKfVigSpin.Editable = active.VignetteIntensity.HasValue;

                _postFxKfDofModeOption.Selected = active.DofEnabled switch
                {
                    true => 1,
                    false => 2,
                    null => 0
                };

                _postFxKfDofBlurCheck.ButtonPressed = active.DofBlurAmount.HasValue;
                _postFxKfDofBlurSpin.Value = active.DofBlurAmount ?? 0.08f;
                _postFxKfDofBlurSpin.Editable = active.DofBlurAmount.HasValue;

                _postFxKfDofFocusCheck.ButtonPressed = active.DofFocusDistance.HasValue;
                _postFxKfDofFocusSpin.Value = active.DofFocusDistance ?? 3.2f;
                _postFxKfDofFocusSpin.Editable = active.DofFocusDistance.HasValue;

                _postFxKfLutCheck.ButtonPressed = active.LutIntensity.HasValue;
                _postFxKfLutSpin.Value = active.LutIntensity ?? 1.0f;
                _postFxKfLutSpin.Editable = active.LutIntensity.HasValue;
            }

            var previewDuration = MathF.Max(
                project.DurationOverrideSeconds ?? 6.0f,
                MathF.Max(
                    kfs.Count > 0 ? kfs[^1].TimeSeconds + 1.0f : 6.0f,
                    project.CameraTrack.Shots.Count > 0 ? project.CameraTrack.Shots.Max(s => s.EndTime) : 6.0f));
            _postFxCurvePreview.SetData(project.EnvironmentTrack, previewDuration, _context.GetPlayheadTime(), _selectedPostFxKfId);
        }
        finally
        {
            _context.SuppressEvents = prevSuppress;
        }
    }

    public EnvironmentPostFxSettings BuildUpdatedBasePostFxFromUi(EnvironmentPostFxSettings existing)
    {
        var chosenLutPreset = LutPresetOrder[Math.Clamp(_envLutPresetOption.Selected, 0, LutPresetOrder.Length - 1)];
        var lutPathTrimmed = _envLutPathEdit.Text.Trim();
        var lutPathVal = string.IsNullOrWhiteSpace(lutPathTrimmed) ? null : lutPathTrimmed;
        _envLutFileRow.Visible = chosenLutPreset == BuiltInLutPresetId.CustomCubeFile || lutPathVal is not null;

        bool? dofOverride = _envBaseDofModeOption.Selected switch
        {
            1 => true,
            2 => false,
            _ => null
        };

        return existing with
        {
            LutPreset = chosenLutPreset,
            LutFilePath = lutPathVal,
            LutIntensity = Math.Clamp((float)_envLutIntensitySpin.Value, 0f, 1f),
            ExposureOverride = _envBaseExposureCheck.ButtonPressed ? (float)_envBaseExposureSpin.Value : null,
            BloomIntensityOverride = _envBaseBloomCheck.ButtonPressed ? (float)_envBaseBloomSpin.Value : null,
            BloomThreshold = MathF.Max(0f, (float)_envBaseBloomThreshSpin.Value),
            VignetteIntensity = Math.Clamp((float)_envBaseVigSpin.Value, 0f, 1f),
            VignetteSoftness = Math.Clamp((float)_envBaseVigSoftSpin.Value, 0.05f, 1f),
            DofEnabledOverride = dofOverride,
            DofBlurAmount = Math.Clamp((float)_envBaseDofBlurSpin.Value, 0f, 0.5f),
            DofFocusDistanceOverride = _envBaseDofFocusCheck.ButtonPressed ? (float)_envBaseDofFocusSpin.Value : null,
            BloomAudioReactive = _envBloomAudioEditor.BuildBinding(existing.BloomAudioReactive),
            ExposureAudioReactive = _envExposureAudioEditor.BuildBinding(existing.ExposureAudioReactive)
        };
    }

    public EnvironmentCue ApplyCuePostFxOverridesFromUi(EnvironmentCue existing)
    {
        var basePostFx = _context.Project?.EnvironmentTrack.PostFx ?? new EnvironmentPostFxSettings();
        var chosenLutPreset = LutPresetOrder[Math.Clamp(_envLutPresetOption.Selected, 0, LutPresetOrder.Length - 1)];
        var lutPathTrimmed = _envLutPathEdit.Text.Trim();
        var lutPathVal = string.IsNullOrWhiteSpace(lutPathTrimmed) ? null : lutPathTrimmed;
        _envLutFileRow.Visible = chosenLutPreset == BuiltInLutPresetId.CustomCubeFile || lutPathVal is not null;
        var lutIntensityVal = Math.Clamp((float)_envLutIntensitySpin.Value, 0f, 1f);

        bool? cueDof = _envCueDofOption.Selected switch
        {
            1 => true,
            2 => false,
            _ => null
        };
        var cueBlurVal = Math.Clamp((float)_envCueDofBlurSpin.Value, 0f, 0.5f);

        return existing with
        {
            BloomIntensityOverride = _envCueBloomCheck.ButtonPressed ? (float)_envCueBloomSpin.Value : null,
            VignetteIntensityOverride = _envCueVigCheck.ButtonPressed ? (float)_envCueVigSpin.Value : null,
            DofEnabledOverride = cueDof,
            DofBlurAmountOverride = cueDof.HasValue || MathF.Abs(cueBlurVal - basePostFx.DofBlurAmount) > 1e-4f ? cueBlurVal : null,
            DofFocusDistanceOverride = _envCueDofFocusCheck.ButtonPressed ? (float)_envCueDofFocusSpin.Value : null,
            LutPresetOverride = chosenLutPreset != basePostFx.LutPreset ? chosenLutPreset : null,
            LutFilePathOverride = !string.Equals(lutPathVal, basePostFx.LutFilePath, StringComparison.Ordinal) ? lutPathVal : null,
            LutIntensityOverride = MathF.Abs(lutIntensityVal - basePostFx.LutIntensity) > 1e-3f ? lutIntensityVal : null
        };
    }

    private void UpdateLutStatusLabel()
    {
        var provider = _context.PostFxStatusProvider;
        if (provider is null)
        {
            _envLutStatusLabel.Visible = false;
            return;
        }

        var (summary, error) = provider();
        if (!string.IsNullOrWhiteSpace(error))
        {
            _envLutStatusLabel.Text = error;
            _envLutStatusLabel.ThemeTypeVariation = WorkspaceThemeVariations.WarningLabel;
            _envLutStatusLabel.Visible = true;
        }
        else if (!string.IsNullOrWhiteSpace(summary))
        {
            _envLutStatusLabel.Text = summary;
            _envLutStatusLabel.ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel;
            _envLutStatusLabel.Visible = true;
        }
        else
        {
            _envLutStatusLabel.Visible = false;
        }
    }

    private void OnAddPostFxKeyframeAtPlayhead()
    {
        var project = _context.Project;
        if (project is null)
            return;

        var t = MathF.Round(MathF.Max(0f, _context.GetPlayheadTime()), 2);
        var evalEnv = _context.EvaluationSampleProvider?.Invoke()?.Environment
                      ?? PostFxCurveEvaluator.ApplyCurves(
                          project.EnvironmentTrack,
                          EvaluatedEnvironmentState.FromPreset(project.EnvironmentTrack.DefaultPreset, null, project.EnvironmentTrack),
                          t);

        var existingNear = project.EnvironmentTrack.PostFx?.Keyframes
            .FirstOrDefault(k => MathF.Abs(k.TimeSeconds - t) <= 0.04f);

        if (existingNear is not null)
        {
            var updated = existingNear with
            {
                Exposure = evalEnv.Exposure,
                BloomIntensity = evalEnv.GlowIntensity,
                VignetteIntensity = evalEnv.VignetteIntensity,
                DofEnabled = evalEnv.DofEnabledOverride,
                DofBlurAmount = evalEnv.DofBlurAmount,
                DofFocusDistance = evalEnv.DofFocusDistanceOverride,
                LutIntensity = evalEnv.LutIntensity
            };
            _selectedPostFxKfId = updated.KeyframeId;
            _context.History.Execute(new UpdatePostFxKeyframeCommand(project, updated), allowMerge: false);
            return;
        }

        var kfId = $"pfx_kf_{Guid.NewGuid():N}"[..16];
        var newKf = new PostFxKeyframe
        {
            KeyframeId = kfId,
            TimeSeconds = t,
            Interpolation = KeyframeInterpolation.SmoothStep,
            Exposure = evalEnv.Exposure,
            BloomIntensity = evalEnv.GlowIntensity,
            VignetteIntensity = evalEnv.VignetteIntensity,
            DofEnabled = evalEnv.DofEnabledOverride,
            DofBlurAmount = evalEnv.DofBlurAmount,
            DofFocusDistance = evalEnv.DofFocusDistanceOverride,
            LutIntensity = evalEnv.LutIntensity
        };
        _selectedPostFxKfId = kfId;
        _context.History.Execute(new AddPostFxKeyframeCommand(project, newKf), allowMerge: false);
    }

    private void ApplySelectedPostFxKeyframeFromUi()
    {
        var project = _context.Project;
        if (_context.SuppressEvents || project is null || string.IsNullOrWhiteSpace(_selectedPostFxKfId))
            return;

        var existing = project.TryGetPostFxKeyframe(_selectedPostFxKfId);
        if (existing is null)
            return;

        var interp = PostFxInterpOrder[Math.Clamp(_postFxKfInterpOption.Selected, 0, PostFxInterpOrder.Length - 1)];
        bool? dofEnabled = _postFxKfDofModeOption.Selected switch
        {
            1 => true,
            2 => false,
            _ => null
        };

        var updated = existing with
        {
            TimeSeconds = MathF.Round(MathF.Max(0f, (float)_postFxKfTimeSpin.Value), 2),
            Interpolation = interp,
            Exposure = _postFxKfExpCheck.ButtonPressed ? (float)_postFxKfExpSpin.Value : null,
            BloomIntensity = _postFxKfBloomCheck.ButtonPressed ? (float)_postFxKfBloomSpin.Value : null,
            VignetteIntensity = _postFxKfVigCheck.ButtonPressed ? (float)_postFxKfVigSpin.Value : null,
            DofEnabled = dofEnabled,
            DofBlurAmount = _postFxKfDofBlurCheck.ButtonPressed ? (float)_postFxKfDofBlurSpin.Value : null,
            DofFocusDistance = _postFxKfDofFocusCheck.ButtonPressed ? (float)_postFxKfDofFocusSpin.Value : null,
            LutIntensity = _postFxKfLutCheck.ButtonPressed ? (float)_postFxKfLutSpin.Value : null
        };

        if (updated != existing)
            _context.History.Execute(new UpdatePostFxKeyframeCommand(project, updated));
    }

    private static HBoxContainer MakeRow(string labelText, Control editor)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddChild(new Label
        {
            Text = labelText,
            CustomMinimumSize = new Vector2(72, 0),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 0.85f,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            TooltipText = labelText
        });
        editor.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        editor.SizeFlagsStretchRatio = 1.15f;
        row.AddChild(editor);
        return row;
    }

    private static HBoxContainer MakeToggleSpinRow(CheckBox toggle, SpinBox spin)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 6);
        toggle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        spin.CustomMinimumSize = new Vector2(88f, 0f);
        row.AddChild(toggle);
        row.AddChild(spin);
        return row;
    }

    /// <summary>
    /// Compact theme-aware multi-channel Post-FX curve preview sparkline plotting Exposure, Bloom,
    /// Vignette, DOF Blur, and LUT Intensity curves with clickable keyframe diamonds.
    /// </summary>
    private sealed partial class PostFxCurvePreviewControl : Control
    {
        private EnvironmentTrack? _track;
        private float _duration = 6f;
        private float _playhead;
        private string? _selectedKfId;
        private readonly List<(string Id, Vector2 Pos)> _hitDiamonds = [];

        public event Action<string>? KeyframeClicked;

        public void SetData(EnvironmentTrack track, float duration, float playhead, string? selectedKfId)
        {
            _track = track;
            _duration = MathF.Max(0.25f, duration);
            _playhead = Math.Clamp(playhead, 0f, _duration);
            _selectedKfId = selectedKfId;
            QueueRedraw();
        }

        public override void _GuiInput(InputEvent @event)
        {
            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } mb)
            {
                foreach (var (id, pos) in _hitDiamonds)
                {
                    if (mb.Position.DistanceTo(pos) <= 9f)
                    {
                        KeyframeClicked?.Invoke(id);
                        AcceptEvent();
                        return;
                    }
                }
            }
        }

        public override void _Draw()
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            var rect = new Rect2(Vector2.Zero, Size);
            DrawRect(rect, palette.CanvasBackground);
            DrawRect(rect, palette.BorderSubtle, filled: false, width: 1f);

            if (_track is null || Size.X < 20f || Size.Y < 20f)
                return;

            const float padX = 8f;
            const float padY = 8f;
            var innerW = MathF.Max(1f, Size.X - (padX * 2f));
            var innerH = MathF.Max(1f, Size.Y - (padY * 2f));

            DrawLine(new Vector2(padX, padY + (innerH * 0.5f)), new Vector2(padX + innerW, padY + (innerH * 0.5f)), palette.CanvasGridMajor, 1f);

            DrawCurve(_track, PostFxCurveChannel.Exposure, 0.2f, 2.5f, new Color(0.98f, 0.74f, 0.26f), padX, padY, innerW, innerH);
            DrawCurve(_track, PostFxCurveChannel.BloomIntensity, 0f, 1.5f, new Color(0.32f, 0.85f, 0.96f), padX, padY, innerW, innerH);
            DrawCurve(_track, PostFxCurveChannel.VignetteIntensity, 0f, 1.0f, new Color(0.92f, 0.44f, 0.78f), padX, padY, innerW, innerH);
            DrawCurve(_track, PostFxCurveChannel.DofBlurAmount, 0f, 0.35f, new Color(0.42f, 0.90f, 0.56f), padX, padY, innerW, innerH);

            var px = padX + ((_playhead / _duration) * innerW);
            DrawLine(new Vector2(px, 2f), new Vector2(px, Size.Y - 2f), palette.TimelinePlayhead, 1.5f);

            _hitDiamonds.Clear();
            var kfs = _track.PostFx?.Keyframes ?? [];
            for (var i = 0; i < kfs.Count; i++)
            {
                var kf = kfs[i];
                var kx = padX + (Math.Clamp(kf.TimeSeconds / _duration, 0f, 1f) * innerW);
                var ky = padY + (innerH * 0.5f);
                var isSel = string.Equals(kf.KeyframeId, _selectedKfId, StringComparison.Ordinal);
                var r = isSel ? 5.5f : 4.2f;
                var col = isSel ? palette.TimelineSelectionBorder : palette.AccentPrimary;
                Vector2[] pts =
                [
                    new(kx, ky - r),
                    new(kx + r, ky),
                    new(kx, ky + r),
                    new(kx - r, ky)
                ];
                DrawColoredPolygon(pts, col);
                _hitDiamonds.Add((kf.KeyframeId, new Vector2(kx, ky)));
            }
        }

        private void DrawCurve(
            EnvironmentTrack track,
            PostFxCurveChannel channel,
            float minVal,
            float maxVal,
            Color color,
            float padX,
            float padY,
            float innerW,
            float innerH)
        {
            const int samples = 48;
            var vals = PostFxCurveEvaluator.SampleChannelCurve(track, channel, _duration, samples);
            var span = MathF.Max(1e-4f, maxVal - minVal);
            var pts = new Vector2[samples];
            for (var i = 0; i < samples; i++)
            {
                var u = i / (float)(samples - 1);
                var norm = Math.Clamp((vals[i] - minVal) / span, 0f, 1f);
                pts[i] = new Vector2(padX + (u * innerW), padY + ((1f - norm) * innerH));
            }

            DrawPolyline(pts, color, 1.6f, antialiased: true);
        }
    }
}
