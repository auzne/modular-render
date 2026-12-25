using System;
using System.Linq;
using Godot;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Lazily instantiated deterministic Particle / VFX Emitter subsection hosted inside <see cref="ScenePropInspectorSection"/>.
/// </summary>
public sealed partial class PropParticleVfxSubsection : VBoxContainer
{
    private readonly SequencerInspectorContext _context;

    private readonly Label _particleStatusLabel;
    private readonly OptionButton _particlePresetOption;
    private readonly OptionButton _particleEmitterShapeOption;
    private readonly OptionButton _particleRenderShapeOption;
    private readonly SpinBox _particleCountSpin;
    private readonly SpinBox _particleSeedSpin;
    private readonly SpinBox _particleStartTimeSpin;
    private readonly CheckBox _particleEndTimeCheck;
    private readonly SpinBox _particleEndTimeSpin;
    private readonly CheckBox _particleLoopCheck;
    private readonly CheckBox _particlePrewarmCheck;
    private readonly SpinBox _particleVolXSpin;
    private readonly SpinBox _particleVolYSpin;
    private readonly SpinBox _particleVolZSpin;
    private readonly SpinBox _particleLifetimeSpin;
    private readonly SpinBox _particleVelXSpin;
    private readonly SpinBox _particleVelYSpin;
    private readonly SpinBox _particleVelZSpin;
    private readonly SpinBox _particleVelSpreadSpin;
    private readonly SpinBox _particleGravitySpin;
    private readonly SpinBox _particleWindXSpin;
    private readonly SpinBox _particleWindZSpin;
    private readonly SpinBox _particleTurbStrSpin;
    private readonly SpinBox _particleTurbFreqSpin;
    private readonly SpinBox _particleSizeSpin;
    private readonly SpinBox _particleStretchSpin;
    private readonly SpinBox _particleStartScaleSpin;
    private readonly SpinBox _particleEndScaleSpin;
    private readonly ColorPickerButton _particleStartColorBtn;
    private readonly ColorPickerButton _particleEndColorBtn;
    private readonly SpinBox _particleOpacitySpin;
    private readonly SpinBox _particleEmissionSpin;
    private readonly CheckBox _particleAdditiveCheck;
    private readonly CheckBox _particleFloorColCheck;
    private readonly CheckBox _particleFloorBounceCheck;
    private readonly SpinBox _particleFloorYSpin;
    private readonly SpinBox _particleBounceRestSpin;

    public PropParticleVfxSubsection(SequencerInspectorContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        Visible = false;
        AddThemeConstantOverride("separation", 5);

        AddChild(new HSeparator());
        AddChild(new Label
        {
            Text = Loc.T("particles.section_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _particleStatusLabel = new Label
        {
            Text = string.Empty,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        _particleStatusLabel.AddThemeFontSizeOverride("font_size", 11);
        AddChild(_particleStatusLabel);

        _particlePresetOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _particlePresetOption.AddItem(Loc.T("particles.preset_rain"), (int)ParticleVfxPreset.Rain);
        _particlePresetOption.AddItem(Loc.T("particles.preset_snow"), (int)ParticleVfxPreset.Snow);
        _particlePresetOption.AddItem(Loc.T("particles.preset_dust"), (int)ParticleVfxPreset.DustMotes);
        _particlePresetOption.AddItem(Loc.T("particles.preset_sparks"), (int)ParticleVfxPreset.Sparks);
        _particlePresetOption.AddItem(Loc.T("particles.preset_fog"), (int)ParticleVfxPreset.FogSmokeCards);
        _particlePresetOption.AddItem(Loc.T("common.custom"), (int)ParticleVfxPreset.Custom);
        _particlePresetOption.ItemSelected += idx =>
        {
            var preset = (ParticleVfxPreset)_particlePresetOption.GetItemId((int)idx);
            if (preset != ParticleVfxPreset.Custom)
                ApplyParticlePreset(preset);
        };
        AddChild(MakeRow(Loc.T("particles.preset"), _particlePresetOption));

        _particleEmitterShapeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _particleEmitterShapeOption.AddItem(Loc.T("particles.shape_box"), (int)ParticleEmitterShape.BoxVolume);
        _particleEmitterShapeOption.AddItem(Loc.T("particles.shape_sphere"), (int)ParticleEmitterShape.SphereVolume);
        _particleEmitterShapeOption.AddItem(Loc.T("particles.shape_cone"), (int)ParticleEmitterShape.ConeBurst);
        _particleEmitterShapeOption.ItemSelected += _ => ApplyParticleSettingsFromUi();
        AddChild(MakeRow(Loc.T("particles.emitter_shape"), _particleEmitterShapeOption));

        _particleRenderShapeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _particleRenderShapeOption.AddItem(Loc.T("particles.render_circle"), (int)ParticleRenderShape.SoftCircle);
        _particleRenderShapeOption.AddItem(Loc.T("particles.render_streak"), (int)ParticleRenderShape.VelocityStreak);
        _particleRenderShapeOption.AddItem(Loc.T("particles.render_smoke"), (int)ParticleRenderShape.SmokePuff);
        _particleRenderShapeOption.ItemSelected += _ => ApplyParticleSettingsFromUi();
        AddChild(MakeRow(Loc.T("particles.render_shape"), _particleRenderShapeOption));

        _particleCountSpin = new SpinBox { MinValue = 1, MaxValue = ParticleEmitterSettings.MaxParticleCount, Step = 10, Value = 180 };
        _particleCountSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        AddChild(MakeRow(Loc.T("particles.count"), _particleCountSpin));

        var seedRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        seedRow.AddThemeConstantOverride("separation", 6);
        _particleSeedSpin = new SpinBox { MinValue = 0, MaxValue = 999999, Step = 1, Value = 1337, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _particleSeedSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        var rerollBtn = new Button { Text = Loc.T("particles.reroll_seed") };
        rerollBtn.Pressed += () =>
        {
            _particleSeedSpin.Value = Random.Shared.Next(1, 999999);
            ApplyParticleSettingsFromUi();
        };
        seedRow.AddChild(_particleSeedSpin);
        seedRow.AddChild(rerollBtn);
        AddChild(MakeRow(Loc.T("particles.seed"), seedRow));

        _particleStartTimeSpin = new SpinBox { MinValue = 0.0, MaxValue = 600.0, Step = 0.1, Value = 0.0, Format = "%s s", AllowGreater = true };
        _particleStartTimeSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        AddChild(MakeRow(Loc.T("particles.start_time"), _particleStartTimeSpin));

        var endTimeRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        endTimeRow.AddThemeConstantOverride("separation", 6);
        _particleEndTimeCheck = new CheckBox { Text = Loc.T("particles.use_end_time") };
        _particleEndTimeSpin = new SpinBox { MinValue = 0.0, MaxValue = 600.0, Step = 0.1, Value = 10.0, Format = "%s s", AllowGreater = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _particleEndTimeCheck.Toggled += enabled =>
        {
            _particleEndTimeSpin.Editable = enabled;
            ApplyParticleSettingsFromUi();
        };
        _particleEndTimeSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        endTimeRow.AddChild(_particleEndTimeCheck);
        endTimeRow.AddChild(_particleEndTimeSpin);
        AddChild(MakeRow(Loc.T("particles.end_time"), endTimeRow));

        var loopRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        loopRow.AddThemeConstantOverride("separation", 10);
        _particleLoopCheck = new CheckBox { Text = Loc.T("particles.loop") };
        _particleLoopCheck.Toggled += _ => ApplyParticleSettingsFromUi();
        _particlePrewarmCheck = new CheckBox { Text = Loc.T("particles.prewarm") };
        _particlePrewarmCheck.Toggled += _ => ApplyParticleSettingsFromUi();
        loopRow.AddChild(_particleLoopCheck);
        loopRow.AddChild(_particlePrewarmCheck);
        AddChild(loopRow);

        _particleVolXSpin = new SpinBox { MinValue = 0.1, MaxValue = 60.0, Step = 0.2, Value = 4.0, Format = "%s m" };
        _particleVolYSpin = new SpinBox { MinValue = 0.1, MaxValue = 40.0, Step = 0.2, Value = 2.6, Format = "%s m" };
        _particleVolZSpin = new SpinBox { MinValue = 0.1, MaxValue = 60.0, Step = 0.2, Value = 4.0, Format = "%s m" };
        _particleVolXSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        _particleVolYSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        _particleVolZSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        AddChild(MakeRow(Loc.T("particles.volume_width"), _particleVolXSpin));
        AddChild(MakeRow(Loc.T("particles.volume_height"), _particleVolYSpin));
        AddChild(MakeRow(Loc.T("particles.volume_depth"), _particleVolZSpin));

        _particleLifetimeSpin = new SpinBox { MinValue = 0.1, MaxValue = 60.0, Step = 0.1, Value = 4.5, Format = "%s s" };
        _particleLifetimeSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        AddChild(MakeRow(Loc.T("particles.lifetime"), _particleLifetimeSpin));

        _particleVelXSpin = new SpinBox { MinValue = -30.0, MaxValue = 30.0, Step = 0.1, Value = 0.0, Format = "%s m/s" };
        _particleVelYSpin = new SpinBox { MinValue = -30.0, MaxValue = 30.0, Step = 0.1, Value = 0.08, Format = "%s m/s" };
        _particleVelZSpin = new SpinBox { MinValue = -30.0, MaxValue = 30.0, Step = 0.1, Value = 0.0, Format = "%s m/s" };
        _particleVelXSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        _particleVelYSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        _particleVelZSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        AddChild(MakeRow(Loc.T("particles.vel_x"), _particleVelXSpin));
        AddChild(MakeRow(Loc.T("particles.vel_y"), _particleVelYSpin));
        AddChild(MakeRow(Loc.T("particles.vel_z"), _particleVelZSpin));

        _particleVelSpreadSpin = new SpinBox { MinValue = 0.0, MaxValue = 20.0, Step = 0.05, Value = 0.16, Format = "%s m/s" };
        _particleVelSpreadSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        AddChild(MakeRow(Loc.T("particles.vel_spread"), _particleVelSpreadSpin));

        _particleGravitySpin = new SpinBox { MinValue = -30.0, MaxValue = 30.0, Step = 0.2, Value = 0.0, Format = "%s m/s²" };
        _particleGravitySpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        AddChild(MakeRow(Loc.T("particles.gravity"), _particleGravitySpin));

        _particleWindXSpin = new SpinBox { MinValue = -20.0, MaxValue = 20.0, Step = 0.1, Value = 0.0, Format = "%s m/s²" };
        _particleWindZSpin = new SpinBox { MinValue = -20.0, MaxValue = 20.0, Step = 0.1, Value = 0.0, Format = "%s m/s²" };
        _particleWindXSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        _particleWindZSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        AddChild(MakeRow(Loc.T("particles.wind_x"), _particleWindXSpin));
        AddChild(MakeRow(Loc.T("particles.wind_z"), _particleWindZSpin));

        _particleTurbStrSpin = new SpinBox { MinValue = 0.0, MaxValue = 5.0, Step = 0.05, Value = 0.22, Format = "%s m" };
        _particleTurbFreqSpin = new SpinBox { MinValue = 0.05, MaxValue = 10.0, Step = 0.1, Value = 0.85, Format = "%s Hz" };
        _particleTurbStrSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        _particleTurbFreqSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        AddChild(MakeRow(Loc.T("particles.turbulence"), _particleTurbStrSpin));
        AddChild(MakeRow(Loc.T("particles.turbulence_freq"), _particleTurbFreqSpin));

        _particleSizeSpin = new SpinBox { MinValue = 0.005, MaxValue = 8.0, Step = 0.01, Value = 0.055, Format = "%s m" };
        _particleStretchSpin = new SpinBox { MinValue = 0.2, MaxValue = 25.0, Step = 0.25, Value = 1.0, Format = "%sx" };
        _particleStartScaleSpin = new SpinBox { MinValue = 0.05, MaxValue = 4.0, Step = 0.05, Value = 0.7 };
        _particleEndScaleSpin = new SpinBox { MinValue = 0.05, MaxValue = 4.0, Step = 0.05, Value = 1.1 };
        _particleSizeSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        _particleStretchSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        _particleStartScaleSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        _particleEndScaleSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        AddChild(MakeRow(Loc.T("particles.size"), _particleSizeSpin));
        AddChild(MakeRow(Loc.T("particles.stretch"), _particleStretchSpin));
        AddChild(MakeRow(Loc.T("particles.start_scale"), _particleStartScaleSpin));
        AddChild(MakeRow(Loc.T("particles.end_scale"), _particleEndScaleSpin));

        _particleStartColorBtn = new ColorPickerButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, EditAlpha = true };
        _particleEndColorBtn = new ColorPickerButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, EditAlpha = true };
        _particleStartColorBtn.ColorChanged += _ => ApplyParticleSettingsFromUi();
        _particleEndColorBtn.ColorChanged += _ => ApplyParticleSettingsFromUi();
        AddChild(MakeRow(Loc.T("particles.start_color"), _particleStartColorBtn));
        AddChild(MakeRow(Loc.T("particles.end_color"), _particleEndColorBtn));

        _particleOpacitySpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 0.75 };
        _particleEmissionSpin = new SpinBox { MinValue = 0.0, MaxValue = 12.0, Step = 0.1, Value = 1.15 };
        _particleOpacitySpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        _particleEmissionSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        AddChild(MakeRow(Loc.T("particles.opacity"), _particleOpacitySpin));
        AddChild(MakeRow(Loc.T("particles.emission"), _particleEmissionSpin));

        _particleAdditiveCheck = new CheckBox { Text = Loc.T("particles.additive_glow") };
        _particleAdditiveCheck.Toggled += _ => ApplyParticleSettingsFromUi();
        AddChild(_particleAdditiveCheck);

        _particleFloorColCheck = new CheckBox { Text = Loc.T("particles.floor_collision") };
        AddChild(_particleFloorColCheck);

        _particleFloorBounceCheck = new CheckBox { Text = Loc.T("particles.floor_bounce") };
        AddChild(_particleFloorBounceCheck);

        _particleFloorYSpin = new SpinBox { MinValue = -20.0, MaxValue = 20.0, Step = 0.05, Value = 0.0, Format = "%s m" };
        _particleBounceRestSpin = new SpinBox { MinValue = 0.0, MaxValue = 0.95, Step = 0.05, Value = 0.40 };
        _particleFloorColCheck.Toggled += enabled =>
        {
            _particleFloorBounceCheck.Disabled = !enabled;
            _particleFloorYSpin.Editable = enabled;
            _particleBounceRestSpin.Editable = enabled && _particleFloorBounceCheck.ButtonPressed;
            ApplyParticleSettingsFromUi();
        };
        _particleFloorBounceCheck.Toggled += enabled =>
        {
            _particleBounceRestSpin.Editable = enabled && _particleFloorColCheck.ButtonPressed;
            ApplyParticleSettingsFromUi();
        };
        _particleFloorYSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        _particleBounceRestSpin.ValueChanged += _ => ApplyParticleSettingsFromUi();
        AddChild(MakeRow(Loc.T("particles.floor_y"), _particleFloorYSpin));
        AddChild(MakeRow(Loc.T("particles.bounce_restitution"), _particleBounceRestSpin));
    }

    public void Populate(SceneProp prop)
    {
        var isParticles = prop.Kind == ScenePropKind.ParticleEmitter;
        Visible = isParticles;
        if (!isParticles)
            return;

        var ps = prop.ParticleEmitter ?? ParticleEmitterSettings.FromPreset(ParticleVfxPreset.DustMotes);
        var active = _context.ParticleActiveCountProvider?.Invoke(prop.PropId);
        _particleStatusLabel.Text = active is int act
            ? Loc.Format("particles.status_active", act, ps.ParticleCount)
            : Loc.Format("particles.status_configured", ps.ParticleCount);

        var presetIdx = _particlePresetOption.GetItemIndex((int)ps.Preset);
        if (presetIdx >= 0) _particlePresetOption.Selected = presetIdx;

        var emShapeIdx = _particleEmitterShapeOption.GetItemIndex((int)ps.EmitterShape);
        if (emShapeIdx >= 0) _particleEmitterShapeOption.Selected = emShapeIdx;

        var renShapeIdx = _particleRenderShapeOption.GetItemIndex((int)ps.RenderShape);
        if (renShapeIdx >= 0) _particleRenderShapeOption.Selected = renShapeIdx;

        _particleCountSpin.Value = ps.ParticleCount;
        _particleSeedSpin.Value = ps.Seed;
        _particleStartTimeSpin.Value = ps.StartTimeSeconds;
        _particleEndTimeCheck.ButtonPressed = ps.EndTimeSeconds.HasValue;
        _particleEndTimeSpin.Editable = ps.EndTimeSeconds.HasValue;
        _particleEndTimeSpin.Value = ps.EndTimeSeconds ?? MathF.Max(ps.StartTimeSeconds + 5f, 10f);
        _particleLoopCheck.ButtonPressed = ps.Loop;
        _particlePrewarmCheck.ButtonPressed = ps.Prewarm;
        _particleVolXSpin.Value = ps.EmitterSize.X;
        _particleVolYSpin.Value = ps.EmitterSize.Y;
        _particleVolZSpin.Value = ps.EmitterSize.Z;
        _particleLifetimeSpin.Value = ps.LifetimeSeconds;
        _particleVelXSpin.Value = ps.BaseVelocity.X;
        _particleVelYSpin.Value = ps.BaseVelocity.Y;
        _particleVelZSpin.Value = ps.BaseVelocity.Z;
        _particleVelSpreadSpin.Value = ps.VelocitySpread;
        _particleGravitySpin.Value = ps.Gravity;
        _particleWindXSpin.Value = ps.Wind.X;
        _particleWindZSpin.Value = ps.Wind.Z;
        _particleTurbStrSpin.Value = ps.TurbulenceStrength;
        _particleTurbFreqSpin.Value = ps.TurbulenceFrequency;
        _particleSizeSpin.Value = ps.ParticleSize;
        _particleStretchSpin.Value = ps.StretchFactor;
        _particleStartScaleSpin.Value = ps.StartScale;
        _particleEndScaleSpin.Value = ps.EndScale;
        _particleStartColorBtn.Color = new Color(ps.StartColor.R, ps.StartColor.G, ps.StartColor.B, ps.StartColor.A);
        _particleEndColorBtn.Color = new Color(ps.EndColor.R, ps.EndColor.G, ps.EndColor.B, ps.EndColor.A);
        _particleOpacitySpin.Value = ps.Opacity;
        _particleEmissionSpin.Value = ps.EmissionStrength;
        _particleAdditiveCheck.ButtonPressed = ps.AdditiveBlend;
        _particleFloorColCheck.ButtonPressed = ps.FloorCollision;
        _particleFloorBounceCheck.ButtonPressed = ps.FloorBounce;
        _particleFloorBounceCheck.Disabled = !ps.FloorCollision;
        _particleFloorYSpin.Editable = ps.FloorCollision;
        _particleFloorYSpin.Value = ps.FloorY;
        _particleBounceRestSpin.Editable = ps.FloorCollision && ps.FloorBounce;
        _particleBounceRestSpin.Value = ps.BounceRestitution;
    }

    private void ApplyParticlePreset(ParticleVfxPreset preset)
    {
        var project = _context.Project;
        var sel = _context.Selection;
        if (_context.SuppressEvents || project is null || sel.Kind != SequencerSelectionKind.SceneProp || sel.ItemId is null)
            return;

        var existing = project.Props.FirstOrDefault(p => p.PropId == sel.ItemId);
        if (existing is null || existing.Kind != ScenePropKind.ParticleEmitter)
            return;

        var settings = ParticleEmitterSettings.FromPreset(preset);
        var updated = existing with
        {
            Color = settings.StartColor,
            ParticleEmitter = settings
        };
        _context.History.Execute(new UpdateScenePropCommand(project, updated), allowMerge: false);
    }

    private void ApplyParticleSettingsFromUi()
    {
        var project = _context.Project;
        var sel = _context.Selection;
        if (_context.SuppressEvents || project is null || sel.Kind != SequencerSelectionKind.SceneProp || sel.ItemId is null)
            return;

        var existing = project.Props.FirstOrDefault(p => p.PropId == sel.ItemId);
        if (existing is null || existing.Kind != ScenePropKind.ParticleEmitter)
            return;

        var prev = existing.ParticleEmitter ?? ParticleEmitterSettings.FromPreset(ParticleVfxPreset.DustMotes);
        var sc = _particleStartColorBtn.Color;
        var ec = _particleEndColorBtn.Color;
        var startTime = (float)_particleStartTimeSpin.Value;
        float? endTime = _particleEndTimeCheck.ButtonPressed
            ? MathF.Max(startTime, (float)_particleEndTimeSpin.Value)
            : null;

        var settings = prev with
        {
            Preset = ParticleVfxPreset.Custom,
            EmitterShape = (ParticleEmitterShape)_particleEmitterShapeOption.GetSelectedId(),
            RenderShape = (ParticleRenderShape)_particleRenderShapeOption.GetSelectedId(),
            ParticleCount = Math.Clamp((int)Math.Round(_particleCountSpin.Value), ParticleEmitterSettings.MinParticleCount, ParticleEmitterSettings.MaxParticleCount),
            Seed = (int)Math.Round(_particleSeedSpin.Value),
            StartTimeSeconds = startTime,
            EndTimeSeconds = endTime,
            Loop = _particleLoopCheck.ButtonPressed,
            Prewarm = _particlePrewarmCheck.ButtonPressed,
            EmitterSize = new SceneVec3((float)_particleVolXSpin.Value, (float)_particleVolYSpin.Value, (float)_particleVolZSpin.Value),
            LifetimeSeconds = (float)_particleLifetimeSpin.Value,
            BaseVelocity = new SceneVec3((float)_particleVelXSpin.Value, (float)_particleVelYSpin.Value, (float)_particleVelZSpin.Value),
            VelocitySpread = (float)_particleVelSpreadSpin.Value,
            Gravity = (float)_particleGravitySpin.Value,
            Wind = new SceneVec3((float)_particleWindXSpin.Value, prev.Wind.Y, (float)_particleWindZSpin.Value),
            TurbulenceStrength = (float)_particleTurbStrSpin.Value,
            TurbulenceFrequency = (float)_particleTurbFreqSpin.Value,
            ParticleSize = (float)_particleSizeSpin.Value,
            StretchFactor = (float)_particleStretchSpin.Value,
            StartScale = (float)_particleStartScaleSpin.Value,
            EndScale = (float)_particleEndScaleSpin.Value,
            StartColor = new SceneColor(sc.R, sc.G, sc.B, sc.A),
            EndColor = new SceneColor(ec.R, ec.G, ec.B, ec.A),
            Opacity = (float)_particleOpacitySpin.Value,
            EmissionStrength = (float)_particleEmissionSpin.Value,
            AdditiveBlend = _particleAdditiveCheck.ButtonPressed,
            FloorCollision = _particleFloorColCheck.ButtonPressed,
            FloorBounce = _particleFloorBounceCheck.ButtonPressed,
            FloorY = (float)_particleFloorYSpin.Value,
            BounceRestitution = (float)_particleBounceRestSpin.Value
        };

        var updated = existing with
        {
            Color = settings.StartColor,
            ParticleEmitter = settings
        };
        _context.History.Execute(new UpdateScenePropCommand(project, updated), allowMerge: true);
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
}
