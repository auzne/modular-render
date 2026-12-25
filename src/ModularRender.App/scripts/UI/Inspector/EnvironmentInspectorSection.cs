using System;
using System.Linq;
using Godot;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Independent lazily instantiated inspector section for editing the Environment / Lookbook track
/// default settings or a selected <see cref="EnvironmentCue"/>, including skybox, Post-FX curves, and custom shaders.
/// </summary>
public sealed partial class EnvironmentInspectorSection : SequencerInspectorSectionBase
{
    private static readonly LookbookPresetId[] LookbookOrder =
    [
        LookbookPresetId.SoftStudioPbr,
        LookbookPresetId.GoldenHourRim,
        LookbookPresetId.HighContrastNoir,
        LookbookPresetId.AnimeCelInkOutlines,
        LookbookPresetId.ClayMannequin
    ];

    private readonly OptionButton _envPresetOption;
    private readonly VBoxContainer _envCueFieldsBox;
    private readonly SpinBox _envStartSpin;
    private readonly SpinBox _envTransitionSpin;
    private readonly CheckBox _envAzimuthCheck;
    private readonly SpinBox _envAzimuthSpin;
    private readonly CheckBox _envElevationCheck;
    private readonly SpinBox _envElevationSpin;
    private readonly CheckBox _envEnergyCheck;
    private readonly SpinBox _envEnergySpin;
    private readonly CheckBox _envExposureCheck;
    private readonly SpinBox _envExposureSpin;
    private readonly LineEdit _envSkyboxPathEdit;
    private readonly CheckBox _envSkyboxEnabledCheck;
    private readonly SpinBox _envSkyboxRotSpin;
    private readonly SpinBox _envSkyboxEnergySpin;
    private readonly FileDialog _envSkyboxFileDialog;
    private readonly Button _deleteCueBtn;
    private readonly EnvironmentPostFxSubsection _postFx;
    private readonly CustomShaderInspectorSection _envCustomShaders;

    public EnvironmentInspectorSection(SequencerInspectorContext context)
        : base(context)
    {
        _envPresetOption = new OptionButton();
        foreach (var presetId in LookbookOrder)
        {
            var def = LookbookPresetCatalog.Get(presetId);
            var tierTag = def.Tier == RenderTier.Stylized ? "Stylized" : "PBR";
            _envPresetOption.AddItem($"{def.DisplayName} [{tierTag}]");
        }
        _envPresetOption.ItemSelected += _ => ApplyEnvironmentFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_lookbook"), _envPresetOption));

        _envCueFieldsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        AddChild(_envCueFieldsBox);

        _envStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 120.0, Step = 0.05, Format = "%s s" };
        _envStartSpin.ValueChanged += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_cue_start"), _envStartSpin));

        _envTransitionSpin = new SpinBox { MinValue = 0.0, MaxValue = 10.0, Step = 0.05, Format = "%s s" };
        _envTransitionSpin.ValueChanged += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_blend_dur"), _envTransitionSpin));

        _envAzimuthCheck = new CheckBox { Text = Loc.T("sequencer_inspector.env_override_azimuth") };
        _envAzimuthCheck.Toggled += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(_envAzimuthCheck);

        _envAzimuthSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _envAzimuthSpin.ValueChanged += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_azimuth"), _envAzimuthSpin));

        _envElevationCheck = new CheckBox { Text = Loc.T("sequencer_inspector.env_override_elevation") };
        _envElevationCheck.Toggled += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(_envElevationCheck);

        _envElevationSpin = new SpinBox { MinValue = 5.0, MaxValue = 88.0, Step = 2.0, Format = "%s deg" };
        _envElevationSpin.ValueChanged += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_elevation"), _envElevationSpin));

        _envEnergyCheck = new CheckBox { Text = Loc.T("sequencer_inspector.env_override_energy") };
        _envEnergyCheck.Toggled += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(_envEnergyCheck);

        _envEnergySpin = new SpinBox { MinValue = 0.0, MaxValue = 5.0, Step = 0.05 };
        _envEnergySpin.ValueChanged += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_key_energy"), _envEnergySpin));

        _envExposureCheck = new CheckBox { Text = Loc.T("sequencer_inspector.env_override_exposure") };
        _envExposureCheck.Toggled += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(_envExposureCheck);

        _envExposureSpin = new SpinBox { MinValue = 0.2, MaxValue = 3.0, Step = 0.05 };
        _envExposureSpin.ValueChanged += _ => ApplyEnvironmentFromUi();
        _envCueFieldsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.field_exposure"), _envExposureSpin));

        _deleteCueBtn = new Button { Text = Loc.T("sequencer_inspector.delete_lookbook_cue") };
        _deleteCueBtn.Pressed += () =>
        {
            if (Project is not null && Selection.ItemId is string cueId)
            {
                History.Execute(new RemoveEnvironmentCueCommand(Project, cueId));
                Context.NotifySelectionDeleted();
            }
        };
        _envCueFieldsBox.AddChild(_deleteCueBtn);

        AddChild(new HSeparator());
        AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.env_skybox_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _envSkyboxEnabledCheck = new CheckBox { Text = Loc.T("sequencer_inspector.env_skybox_enabled"), ButtonPressed = true };
        _envSkyboxEnabledCheck.Toggled += _ => ApplyEnvironmentFromUi();
        AddChild(_envSkyboxEnabledCheck);

        var skyRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _envSkyboxPathEdit = new LineEdit
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            PlaceholderText = Loc.T("sequencer_inspector.env_skybox_placeholder")
        };
        _envSkyboxPathEdit.TextSubmitted += _ => ApplyEnvironmentFromUi();
        _envSkyboxPathEdit.FocusExited += ApplyEnvironmentFromUi;
        skyRow.AddChild(_envSkyboxPathEdit);

        var browseSkyBtn = new Button { Text = Loc.T("common.browse") };
        browseSkyBtn.Pressed += () => _envSkyboxFileDialog?.PopupCenteredRatio(0.55f);
        skyRow.AddChild(browseSkyBtn);

        var clearSkyBtn = new Button { Text = "x", TooltipText = Loc.T("common.clear") };
        clearSkyBtn.Pressed += () =>
        {
            _envSkyboxPathEdit.Text = string.Empty;
            ApplyEnvironmentFromUi();
        };
        skyRow.AddChild(clearSkyBtn);
        AddChild(MakeRow(Loc.T("sequencer_inspector.env_skybox_file"), skyRow));

        _envSkyboxRotSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _envSkyboxRotSpin.ValueChanged += _ => ApplyEnvironmentFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.env_skybox_rotation"), _envSkyboxRotSpin));

        _envSkyboxEnergySpin = new SpinBox { MinValue = 0.0, MaxValue = 10.0, Step = 0.05, Value = 1.0 };
        _envSkyboxEnergySpin.ValueChanged += _ => ApplyEnvironmentFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.env_skybox_energy"), _envSkyboxEnergySpin));

        var useNativeSkyDialog = !string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);
        _envSkyboxFileDialog = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenFile,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = useNativeSkyDialog,
            Exclusive = true,
            Transient = true,
            Title = Loc.T("sequencer_inspector.env_skybox_browse_title"),
            Filters = ["*.hdr, *.exr ; HDRI / EXR Environment Maps", "*.png, *.jpg, *.jpeg ; Equirectangular Images"]
        };
        _envSkyboxFileDialog.FileSelected += path =>
        {
            _envSkyboxPathEdit.Text = path;
            ApplyEnvironmentFromUi();
        };
        AddChild(_envSkyboxFileDialog);

        AddChild(new HSeparator());
        _postFx = new EnvironmentPostFxSubsection(context, _envCueFieldsBox, ApplyEnvironmentFromUi);
        AddChild(_postFx);

        AddChild(new HSeparator());
        _envCustomShaders = new CustomShaderInspectorSection(History, CustomShaderTargetKind.Environment);
        _envCustomShaders.ReloadShaderFilesRequested += () => Context.RequestReloadCustomShaders();
        _envCustomShaders.ShaderStatusProvider = id => Context.CustomShaderStatusProvider?.Invoke(id);
        AddChild(_envCustomShaders);
    }

    public void RefreshPostFxKeyframes() => _postFx.RefreshKeyframesUi();

    public override void Refresh()
    {
        if (Project is null)
        {
            Context.ShowEmpty();
            return;
        }

        if (Selection.Kind == SequencerSelectionKind.EnvironmentDefault)
        {
            Context.SetHeader(Loc.T("sequencer_inspector.header_lookbook_default"));
            Visible = true;
            _envCueFieldsBox.Visible = false;
            var defIdx = Array.IndexOf(LookbookOrder, Project.EnvironmentTrack.DefaultPreset);
            _envPresetOption.Selected = defIdx >= 0 ? defIdx : 0;
            _envSkyboxEnabledCheck.Visible = true;
            _envSkyboxEnabledCheck.ButtonPressed = Project.EnvironmentTrack.CustomSkyboxEnabled;
            _envSkyboxPathEdit.Text = Project.EnvironmentTrack.CustomSkyboxPath ?? string.Empty;
            _envSkyboxRotSpin.Value = Project.EnvironmentTrack.CustomSkyboxRotationDegrees;
            _envSkyboxEnergySpin.Value = Project.EnvironmentTrack.CustomSkyboxEnergy;
            _postFx.RefreshDefaultUi();
            _envCustomShaders.Bind(Project, "environment");
            return;
        }

        var cue = Project.EnvironmentTrack.Cues.FirstOrDefault(
            c => string.Equals(c.CueId, Selection.ItemId, StringComparison.Ordinal));
        if (cue is null)
        {
            Context.ShowEmpty();
            return;
        }

        Context.SetHeader(Loc.Format("sequencer_inspector.header_lookbook_cue", cue.EffectiveLabel));
        Visible = true;
        _envCueFieldsBox.Visible = true;

        var presetDef = LookbookPresetCatalog.Get(cue.Preset);
        var idx = Array.IndexOf(LookbookOrder, cue.Preset);
        _envPresetOption.Selected = idx >= 0 ? idx : 0;
        _envStartSpin.Value = cue.StartTime;
        _envTransitionSpin.Value = cue.TransitionDurationSeconds;

        _envAzimuthCheck.ButtonPressed = cue.SunAzimuthDegreesOverride.HasValue;
        _envAzimuthSpin.Value = cue.SunAzimuthDegreesOverride ?? presetDef.SunAzimuthDegrees;
        _envAzimuthSpin.Editable = cue.SunAzimuthDegreesOverride.HasValue;

        _envElevationCheck.ButtonPressed = cue.SunElevationDegreesOverride.HasValue;
        _envElevationSpin.Value = cue.SunElevationDegreesOverride ?? presetDef.SunElevationDegrees;
        _envElevationSpin.Editable = cue.SunElevationDegreesOverride.HasValue;

        _envEnergyCheck.ButtonPressed = cue.KeyLightEnergyOverride.HasValue;
        _envEnergySpin.Value = cue.KeyLightEnergyOverride ?? presetDef.KeyLightEnergy;
        _envEnergySpin.Editable = cue.KeyLightEnergyOverride.HasValue;

        _envExposureCheck.ButtonPressed = cue.ExposureOverride.HasValue;
        _envExposureSpin.Value = cue.ExposureOverride ?? presetDef.Exposure;
        _envExposureSpin.Editable = cue.ExposureOverride.HasValue;

        _envSkyboxEnabledCheck.Visible = false;
        _envSkyboxPathEdit.Text = cue.CustomSkyboxPathOverride ?? string.Empty;
        _envSkyboxRotSpin.Value = cue.CustomSkyboxRotationOverride ?? Project.EnvironmentTrack.CustomSkyboxRotationDegrees;
        _envSkyboxEnergySpin.Value = cue.CustomSkyboxEnergyOverride ?? Project.EnvironmentTrack.CustomSkyboxEnergy;
        _postFx.RefreshCueUi(cue);
        _envCustomShaders.Bind(Project, "environment");
    }

    private void ApplyEnvironmentFromUi()
    {
        if (SuppressEvents || Project is null)
            return;

        var chosenPreset = LookbookOrder[Math.Clamp(_envPresetOption.Selected, 0, LookbookOrder.Length - 1)];
        var skyPathTrimmed = _envSkyboxPathEdit.Text.Trim();
        var skyPathVal = string.IsNullOrWhiteSpace(skyPathTrimmed) ? null : skyPathTrimmed;

        if (Selection.Kind == SequencerSelectionKind.EnvironmentDefault)
        {
            var curEnv = Project.EnvironmentTrack;
            var nextPostFx = _postFx.BuildUpdatedBasePostFxFromUi(curEnv.PostFx ?? new EnvironmentPostFxSettings());
            var nextEnv = curEnv with
            {
                DefaultPreset = chosenPreset,
                CustomSkyboxPath = skyPathVal,
                CustomSkyboxEnabled = _envSkyboxEnabledCheck.ButtonPressed,
                CustomSkyboxRotationDegrees = (float)_envSkyboxRotSpin.Value,
                CustomSkyboxEnergy = MathF.Max(0f, (float)_envSkyboxEnergySpin.Value),
                PostFx = nextPostFx
            };
            if (nextEnv != curEnv)
                History.Execute(new UpdateEnvironmentTrackCommand(Project, nextEnv));
            return;
        }

        if (Selection.ItemId is not string cueId)
            return;

        var existing = Project.EnvironmentTrack.Cues.FirstOrDefault(
            c => string.Equals(c.CueId, cueId, StringComparison.Ordinal));
        if (existing is null)
            return;

        var rotSpinVal = (float)_envSkyboxRotSpin.Value;
        var energySpinVal = MathF.Max(0f, (float)_envSkyboxEnergySpin.Value);
        var updated = existing with
        {
            Preset = chosenPreset,
            StartTime = (float)_envStartSpin.Value,
            TransitionDurationSeconds = (float)_envTransitionSpin.Value,
            SunAzimuthDegreesOverride = _envAzimuthCheck.ButtonPressed ? (float)_envAzimuthSpin.Value : null,
            SunElevationDegreesOverride = _envElevationCheck.ButtonPressed ? (float)_envElevationSpin.Value : null,
            KeyLightEnergyOverride = _envEnergyCheck.ButtonPressed ? (float)_envEnergySpin.Value : null,
            ExposureOverride = _envExposureCheck.ButtonPressed ? (float)_envExposureSpin.Value : null,
            CustomSkyboxPathOverride = skyPathVal,
            CustomSkyboxRotationOverride = MathF.Abs(rotSpinVal - Project.EnvironmentTrack.CustomSkyboxRotationDegrees) > 1e-3f || skyPathVal is not null ? rotSpinVal : null,
            CustomSkyboxEnergyOverride = MathF.Abs(energySpinVal - Project.EnvironmentTrack.CustomSkyboxEnergy) > 1e-3f || skyPathVal is not null ? energySpinVal : null
        };
        updated = _postFx.ApplyCuePostFxOverridesFromUi(updated);

        if (updated != existing)
            History.Execute(new UpdateEnvironmentCueCommand(Project, updated));
    }
}
