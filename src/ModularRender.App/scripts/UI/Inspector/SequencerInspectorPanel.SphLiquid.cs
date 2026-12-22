using System;
using Godot;
using ModularRender.Core.Interactions;
using ModularRender.Core.Native;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

public sealed partial class SequencerInspectorPanel
{
    private VBoxContainer _propSphLiquidBox = null!;
    private Label _sphBackendBadgeLabel = null!;
    private OptionButton _sphPresetOption = null!;
    private OptionButton _sphEmitterOption = null!;
    private SpinBox _sphParticleCountSpin = null!;
    private SpinBox _sphWidthSpin = null!;
    private SpinBox _sphHeightSpin = null!;
    private SpinBox _sphDepthSpin = null!;
    private SpinBox _sphViscositySpin = null!;
    private SpinBox _sphGravitySpin = null!;
    private SpinBox _sphDropletRadiusSpin = null!;
    private ColorPickerButton _sphFluidColorBtn = null!;
    private ColorPickerButton _sphFoamColorBtn = null!;
    private CheckBox _sphActorCollidersCheck = null!;

    private void BuildPropSphLiquidSection(VBoxContainer propBox)
    {
        _propSphLiquidBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        propBox.AddChild(_propSphLiquidBox);
        _propSphLiquidBox.AddChild(new HSeparator());

        var header = new Label
        {
            Text = Loc.T("sph_liquid.section_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        };
        _propSphLiquidBox.AddChild(header);

        _sphBackendBadgeLabel = new Label
        {
            Text = string.Empty,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        _sphBackendBadgeLabel.AddThemeFontSizeOverride("font_size", 11);
        _propSphLiquidBox.AddChild(_sphBackendBadgeLabel);

        _sphPresetOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _sphPresetOption.AddItem(Loc.T("sph_liquid.preset_dam_break"), (int)SphLiquidPreset.DamBreakSplash);
        _sphPresetOption.AddItem(Loc.T("sph_liquid.preset_pool"), (int)SphLiquidPreset.InteractivePool);
        _sphPresetOption.AddItem(Loc.T("sph_liquid.preset_fountain"), (int)SphLiquidPreset.FountainStream);
        _sphPresetOption.AddItem(Loc.T("sph_liquid.preset_magma"), (int)SphLiquidPreset.MoltenMagma);
        _sphPresetOption.AddItem(Loc.T("common.custom"), (int)SphLiquidPreset.Custom);
        _sphPresetOption.ItemSelected += idx =>
        {
            if (_suppressEvents) return;
            var preset = (SphLiquidPreset)_sphPresetOption.GetItemId((int)idx);
            if (preset == SphLiquidPreset.Custom) return;
            ApplySphLiquidPreset(preset);
        };
        _propSphLiquidBox.AddChild(MakeRow(Loc.T("sph_liquid.preset_label"), _sphPresetOption));

        _sphEmitterOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _sphEmitterOption.AddItem(Loc.T("sph_liquid.emitter_dam_break"), (int)SphLiquidEmitterMode.DamBreak);
        _sphEmitterOption.AddItem(Loc.T("sph_liquid.emitter_pool"), (int)SphLiquidEmitterMode.BasinPool);
        _sphEmitterOption.AddItem(Loc.T("sph_liquid.emitter_fountain"), (int)SphLiquidEmitterMode.Fountain);
        _sphEmitterOption.ItemSelected += _ => ApplySphLiquidFromUi();
        _propSphLiquidBox.AddChild(MakeRow(Loc.T("sph_liquid.emitter_label"), _sphEmitterOption));

        _sphParticleCountSpin = new SpinBox { MinValue = 32, MaxValue = 4096, Step = 32, Rounded = true, Value = 480 };
        _sphParticleCountSpin.ValueChanged += _ => ApplySphLiquidFromUi();
        _propSphLiquidBox.AddChild(MakeRow(Loc.T("sph_liquid.particle_count"), _sphParticleCountSpin));

        _sphWidthSpin = new SpinBox { MinValue = 0.6, MaxValue = 20.0, Step = 0.2, Value = 2.6, Format = "%s m" };
        _sphWidthSpin.ValueChanged += _ => ApplySphLiquidFromUi();
        _propSphLiquidBox.AddChild(MakeRow(Loc.T("sph_liquid.domain_width"), _sphWidthSpin));

        _sphHeightSpin = new SpinBox { MinValue = 0.6, MaxValue = 20.0, Step = 0.2, Value = 2.0, Format = "%s m" };
        _sphHeightSpin.ValueChanged += _ => ApplySphLiquidFromUi();
        _propSphLiquidBox.AddChild(MakeRow(Loc.T("sph_liquid.domain_height"), _sphHeightSpin));

        _sphDepthSpin = new SpinBox { MinValue = 0.6, MaxValue = 20.0, Step = 0.2, Value = 2.2, Format = "%s m" };
        _sphDepthSpin.ValueChanged += _ => ApplySphLiquidFromUi();
        _propSphLiquidBox.AddChild(MakeRow(Loc.T("sph_liquid.domain_depth"), _sphDepthSpin));

        _sphViscositySpin = new SpinBox { MinValue = 0.0, MaxValue = 20.0, Step = 0.2, Value = 1.8 };
        _sphViscositySpin.ValueChanged += _ => ApplySphLiquidFromUi();
        _propSphLiquidBox.AddChild(MakeRow(Loc.T("sph_liquid.viscosity"), _sphViscositySpin));

        _sphGravitySpin = new SpinBox { MinValue = -25.0, MaxValue = 5.0, Step = 0.5, Value = -9.81, Format = "%s m/s²" };
        _sphGravitySpin.ValueChanged += _ => ApplySphLiquidFromUi();
        _propSphLiquidBox.AddChild(MakeRow(Loc.T("sph_liquid.gravity"), _sphGravitySpin));

        _sphDropletRadiusSpin = new SpinBox { MinValue = 0.02, MaxValue = 0.30, Step = 0.005, Value = 0.085, Format = "%s m" };
        _sphDropletRadiusSpin.ValueChanged += _ => ApplySphLiquidFromUi();
        _propSphLiquidBox.AddChild(MakeRow(Loc.T("sph_liquid.droplet_radius"), _sphDropletRadiusSpin));

        _sphFluidColorBtn = new ColorPickerButton { CustomMinimumSize = new Vector2(80, 26), EditAlpha = true };
        _sphFluidColorBtn.ColorChanged += _ => ApplySphLiquidFromUi();
        _propSphLiquidBox.AddChild(MakeRow(Loc.T("sph_liquid.fluid_color"), _sphFluidColorBtn));

        _sphFoamColorBtn = new ColorPickerButton { CustomMinimumSize = new Vector2(80, 26), EditAlpha = false };
        _sphFoamColorBtn.ColorChanged += _ => ApplySphLiquidFromUi();
        _propSphLiquidBox.AddChild(MakeRow(Loc.T("sph_liquid.foam_color"), _sphFoamColorBtn));

        _sphActorCollidersCheck = new CheckBox { Text = Loc.T("sph_liquid.actor_colliders") };
        _sphActorCollidersCheck.Toggled += _ => ApplySphLiquidFromUi();
        _propSphLiquidBox.AddChild(_sphActorCollidersCheck);
    }

    private void PopulatePropSphLiquidInspector(SceneProp prop)
    {
        var isSph = prop.Kind == ScenePropKind.SphLiquidVolume;
        _propSphLiquidBox.Visible = isSph;
        if (!isSph)
            return;

        var s = prop.SphLiquid ?? SphLiquidSettings.FromPreset(SphLiquidPreset.DamBreakSplash);
        var caps = NativeModuleRuntime.Capabilities;
        _sphBackendBadgeLabel.Text = caps.HasSphLiquidSolver
            ? Loc.Format("sph_liquid.backend_native", s.ParticleCount)
            : Loc.Format("sph_liquid.backend_managed", s.ParticleCount);
        WorkspaceThemeManager.SetLabelColor(
            _sphBackendBadgeLabel,
            caps.HasSphLiquidSolver
                ? WorkspaceThemeManager.CurrentPalette.SeveritySuccess
                : WorkspaceThemeManager.CurrentPalette.SeverityInfo);

        var presetIdx = _sphPresetOption.GetItemIndex((int)s.Preset);
        if (presetIdx >= 0) _sphPresetOption.Selected = presetIdx;

        var emitterIdx = _sphEmitterOption.GetItemIndex((int)s.EmitterMode);
        if (emitterIdx >= 0) _sphEmitterOption.Selected = emitterIdx;

        _sphParticleCountSpin.Value = s.ParticleCount;
        _sphWidthSpin.Value = s.DomainWidth;
        _sphHeightSpin.Value = s.DomainHeight;
        _sphDepthSpin.Value = s.DomainDepth;
        _sphViscositySpin.Value = s.Viscosity;
        _sphGravitySpin.Value = s.Gravity;
        _sphDropletRadiusSpin.Value = s.ParticleRenderRadius;
        _sphFluidColorBtn.Color = new Color(s.FluidColor.R, s.FluidColor.G, s.FluidColor.B, s.Opacity);
        _sphFoamColorBtn.Color = new Color(s.FoamColor.R, s.FoamColor.G, s.FoamColor.B, 1f);
        _sphActorCollidersCheck.ButtonPressed = s.InteractiveActorColliders;
    }

    private void ApplySphLiquidPreset(SphLiquidPreset preset)
    {
        if (_suppressEvents || _project is null || _selection.ItemId is not string propId ||
            _project.TryGetProp(propId) is not SceneProp existing)
        {
            return;
        }

        var nextSettings = SphLiquidSettings.FromPreset(preset);
        var updated = existing with
        {
            Color = nextSettings.FluidColor,
            SphLiquid = nextSettings
        };
        _history.Execute(new UpdateScenePropCommand(_project, updated), allowMerge: false);
        Refresh();
    }

    private void ApplySphLiquidFromUi()
    {
        if (_suppressEvents || _project is null || _selection.ItemId is not string propId ||
            _project.TryGetProp(propId) is not SceneProp existing)
        {
            return;
        }

        var prev = existing.SphLiquid ?? SphLiquidSettings.FromPreset(SphLiquidPreset.DamBreakSplash);
        var fc = _sphFluidColorBtn.Color;
        var fm = _sphFoamColorBtn.Color;
        var next = prev with
        {
            Preset = SphLiquidPreset.Custom,
            EmitterMode = (SphLiquidEmitterMode)_sphEmitterOption.GetSelectedId(),
            ParticleCount = (int)Math.Round(_sphParticleCountSpin.Value),
            DomainWidth = (float)_sphWidthSpin.Value,
            DomainHeight = (float)_sphHeightSpin.Value,
            DomainDepth = (float)_sphDepthSpin.Value,
            Viscosity = (float)_sphViscositySpin.Value,
            Gravity = (float)_sphGravitySpin.Value,
            ParticleRenderRadius = (float)_sphDropletRadiusSpin.Value,
            FluidColor = new SceneColor(fc.R, fc.G, fc.B, fc.A),
            FoamColor = new SceneColor(fm.R, fm.G, fm.B, 1f),
            Opacity = Math.Clamp(fc.A, 0.1f, 1f),
            InteractiveActorColliders = _sphActorCollidersCheck.ButtonPressed
        };

        var updated = existing with
        {
            Color = next.FluidColor,
            SphLiquid = next
        };
        _history.Execute(new UpdateScenePropCommand(_project, updated), allowMerge: true);
    }
}
