using System;
using Godot;
using ModularRender.App.Viewport;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Independent lazily instantiated inspector section for editing a selected <see cref="CharacterRagdollSpan"/>.
/// </summary>
public sealed partial class RagdollSpanInspectorSection : SequencerInspectorSectionBase
{
    private static readonly RagdollImpulseTarget[] RagdollImpulseTargetOrder =
    [
        RagdollImpulseTarget.Torso,
        RagdollImpulseTarget.FullBody,
        RagdollImpulseTarget.Head,
        RagdollImpulseTarget.Hips
    ];

    private readonly Label _ragdollStatusLabel;
    private readonly LineEdit _ragdollLabelEdit;
    private readonly CheckBox _ragdollEnabledCheck;
    private readonly SpinBox _ragdollStartSpin;
    private readonly SpinBox _ragdollDurationSpin;
    private readonly CheckBox _ragdollHoldUntilEndCheck;
    private readonly SpinBox _ragdollBlendOutSpin;
    private readonly SpinBox _ragdollGravitySpin;
    private readonly SpinBox _ragdollDampingSpin;
    private readonly SpinBox _ragdollMuscleSpin;
    private readonly SpinBox _ragdollFrictionSpin;
    private readonly SpinBox _ragdollBounceSpin;
    private readonly SpinBox _ragdollInheritVelSpin;
    private readonly OptionButton _ragdollImpulseTargetOption;
    private readonly SpinBox _ragdollImpulseXSpin;
    private readonly SpinBox _ragdollImpulseYSpin;
    private readonly SpinBox _ragdollImpulseZSpin;
    private readonly CheckBox _ragdollCollideFloorCheck;
    private readonly SpinBox _ragdollFloorHeightSpin;
    private readonly CheckBox _ragdollCollidePropsCheck;
    private readonly CheckBox _ragdollCollideSceneryCheck;
    private readonly CheckBox _ragdollSelfCollideCheck;
    private readonly SpinBox _ragdollFpsSpin;
    private readonly SpinBox _ragdollSubStepsSpin;
    private readonly Button _ragdollRebakeBtn;
    private readonly Button _removeRagdollBtn;

    public RagdollSpanInspectorSection(SequencerInspectorContext context)
        : base(context)
    {
        AddThemeConstantOverride("separation", 5);

        _ragdollStatusLabel = new Label
        {
            Text = Loc.T("sequencer_inspector.ragdoll_cache_pending"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        AddChild(_ragdollStatusLabel);

        _ragdollLabelEdit = new LineEdit { PlaceholderText = Loc.T("sequencer_inspector.ragdoll_label_placeholder") };
        _ragdollLabelEdit.TextSubmitted += _ => ApplyRagdollSpanFromUi();
        _ragdollLabelEdit.FocusExited += ApplyRagdollSpanFromUi;
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_label"), _ragdollLabelEdit));

        _ragdollEnabledCheck = new CheckBox { Text = Loc.T("common.enabled"), ButtonPressed = true };
        _ragdollEnabledCheck.Toggled += _ => ApplyRagdollSpanFromUi();
        AddChild(_ragdollEnabledCheck);

        _ragdollStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 600.0, Step = 0.05, Format = "%s s" };
        _ragdollStartSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_start_time"), _ragdollStartSpin));

        _ragdollDurationSpin = new SpinBox { MinValue = 0.1, MaxValue = 120.0, Step = 0.05, Value = 3.0, Format = "%s s" };
        _ragdollDurationSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_duration"), _ragdollDurationSpin));

        _ragdollHoldUntilEndCheck = new CheckBox
        {
            Text = Loc.T("sequencer_inspector.ragdoll_hold_until_end"),
            TooltipText = Loc.T("sequencer_inspector.ragdoll_hold_until_end_tooltip")
        };
        _ragdollHoldUntilEndCheck.Toggled += _ => ApplyRagdollSpanFromUi();
        AddChild(_ragdollHoldUntilEndCheck);

        _ragdollBlendOutSpin = new SpinBox { MinValue = 0.0, MaxValue = 5.0, Step = 0.05, Value = 0.35, Format = "%s s" };
        _ragdollBlendOutSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_blend_out"), _ragdollBlendOutSpin));

        AddChild(new HSeparator());
        AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.ragdoll_physics_section"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _ragdollGravitySpin = new SpinBox { MinValue = 0.0, MaxValue = 4.0, Step = 0.05, Value = 1.0, Format = "%s x" };
        _ragdollGravitySpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_gravity"), _ragdollGravitySpin));

        _ragdollDampingSpin = new SpinBox { MinValue = 0.0, MaxValue = 4.0, Step = 0.05, Value = 0.25 };
        _ragdollDampingSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_air_damping"), _ragdollDampingSpin));

        _ragdollMuscleSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 0.0 };
        _ragdollMuscleSpin.TooltipText = Loc.T("sequencer_inspector.ragdoll_muscle_tooltip");
        _ragdollMuscleSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_muscle_tone"), _ragdollMuscleSpin));

        _ragdollFrictionSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 0.72 };
        _ragdollFrictionSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_friction"), _ragdollFrictionSpin));

        _ragdollBounceSpin = new SpinBox { MinValue = 0.0, MaxValue = 0.9, Step = 0.05, Value = 0.12 };
        _ragdollBounceSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_bounciness"), _ragdollBounceSpin));

        _ragdollInheritVelSpin = new SpinBox { MinValue = 0.0, MaxValue = 3.0, Step = 0.05, Value = 1.0, Format = "%s x" };
        _ragdollInheritVelSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_inherit_vel"), _ragdollInheritVelSpin));

        AddChild(new HSeparator());
        AddChild(new Label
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
        AddChild(impulsePresetRow);

        _ragdollImpulseTargetOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _ragdollImpulseTargetOption.AddItem(Loc.T("sequencer_inspector.ragdoll_target_torso"));
        _ragdollImpulseTargetOption.AddItem(Loc.T("sequencer_inspector.ragdoll_target_full_body"));
        _ragdollImpulseTargetOption.AddItem(Loc.T("sequencer_inspector.ragdoll_target_head"));
        _ragdollImpulseTargetOption.AddItem(Loc.T("sequencer_inspector.ragdoll_target_hips"));
        _ragdollImpulseTargetOption.ItemSelected += _ => ApplyRagdollSpanFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_target"), _ragdollImpulseTargetOption));

        _ragdollImpulseXSpin = new SpinBox { MinValue = -30.0, MaxValue = 30.0, Step = 0.25, Format = "%s m/s" };
        _ragdollImpulseXSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_impulse_x"), _ragdollImpulseXSpin));

        _ragdollImpulseYSpin = new SpinBox { MinValue = -30.0, MaxValue = 30.0, Step = 0.25, Format = "%s m/s" };
        _ragdollImpulseYSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_impulse_y"), _ragdollImpulseYSpin));

        _ragdollImpulseZSpin = new SpinBox { MinValue = -30.0, MaxValue = 30.0, Step = 0.25, Format = "%s m/s" };
        _ragdollImpulseZSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_impulse_z"), _ragdollImpulseZSpin));

        AddChild(new HSeparator());
        AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.ragdoll_collisions_section"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _ragdollCollideFloorCheck = new CheckBox { Text = Loc.T("sequencer_inspector.ragdoll_collide_floor"), ButtonPressed = true };
        _ragdollCollideFloorCheck.Toggled += _ => ApplyRagdollSpanFromUi();
        AddChild(_ragdollCollideFloorCheck);

        _ragdollFloorHeightSpin = new SpinBox { MinValue = -50.0, MaxValue = 50.0, Step = 0.05, Value = 0.0, Format = "%s m" };
        _ragdollFloorHeightSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_floor_height"), _ragdollFloorHeightSpin));

        var ragColRow = new HBoxContainer();
        _ragdollCollidePropsCheck = new CheckBox { Text = Loc.T("sequencer_inspector.ragdoll_collide_props"), ButtonPressed = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _ragdollCollidePropsCheck.Toggled += _ => ApplyRagdollSpanFromUi();
        _ragdollCollideSceneryCheck = new CheckBox { Text = Loc.T("sequencer_inspector.ragdoll_collide_scenery"), ButtonPressed = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _ragdollCollideSceneryCheck.Toggled += _ => ApplyRagdollSpanFromUi();
        ragColRow.AddChild(_ragdollCollidePropsCheck);
        ragColRow.AddChild(_ragdollCollideSceneryCheck);
        AddChild(ragColRow);

        _ragdollSelfCollideCheck = new CheckBox { Text = Loc.T("sequencer_inspector.ragdoll_self_collide"), ButtonPressed = true };
        _ragdollSelfCollideCheck.Toggled += _ => ApplyRagdollSpanFromUi();
        AddChild(_ragdollSelfCollideCheck);

        _ragdollFpsSpin = new SpinBox { MinValue = 24, MaxValue = 120, Step = 6, Value = 60, Format = "%s Hz" };
        _ragdollFpsSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_bake_rate"), _ragdollFpsSpin));

        _ragdollSubStepsSpin = new SpinBox { MinValue = 1, MaxValue = 12, Step = 1, Value = 4 };
        _ragdollSubStepsSpin.ValueChanged += _ => ApplyRagdollSpanFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_sub_steps"), _ragdollSubStepsSpin));

        _ragdollRebakeBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.rebake_ragdoll"),
            TooltipText = Loc.T("sequencer_inspector.rebake_ragdoll_tooltip")
        };
        _ragdollRebakeBtn.Pressed += () =>
        {
            if (Selection.TrackId is string tid)
                Context.RequestRebakeRagdoll(tid);
        };
        AddChild(_ragdollRebakeBtn);

        _removeRagdollBtn = new Button { Text = Loc.T("sequencer_inspector.delete_ragdoll") };
        _removeRagdollBtn.Pressed += () =>
        {
            if (Project is not null && Selection.TrackId is string tid && Selection.ItemId is string sid)
            {
                History.Execute(new RemoveCharacterRagdollSpanCommand(Project, tid, sid), allowMerge: false);
                Context.NotifySelectionDeleted();
            }
        };
        AddChild(_removeRagdollBtn);
    }

    public override void Refresh()
    {
        if (Project is null ||
            Selection.TrackId is not string tid ||
            Selection.ItemId is not string sid ||
            Project.TryGetCharacterTrack(tid) is not CharacterTrack track ||
            Project.TryGetCharacterRagdollSpan(tid, sid) is not CharacterRagdollSpan span)
        {
            Context.ShowEmpty();
            return;
        }

        Context.SetHeader(Loc.Format("sequencer_inspector.header_ragdoll", track.DisplayName, span.EffectiveLabel));
        Visible = true;

        var palette = WorkspaceThemeManager.CurrentPalette;
        var status = Context.SecondaryMotionStatusProvider?.Invoke(tid);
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
        if (SuppressEvents ||
            Project is null ||
            Selection.TrackId is not string tid ||
            Selection.ItemId is not string sid ||
            Project.TryGetCharacterRagdollSpan(tid, sid) is not CharacterRagdollSpan existing)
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
            History.Execute(new UpdateCharacterRagdollSpanCommand(Project, tid, updated));
    }

    private void ApplyRagdollImpulsePreset(SceneVec3 velocity, RagdollImpulseTarget target, float muscle)
    {
        if (Project is null ||
            Selection.TrackId is not string tid ||
            Selection.ItemId is not string sid ||
            Project.TryGetCharacterRagdollSpan(tid, sid) is not CharacterRagdollSpan existing)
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
            History.Execute(new UpdateCharacterRagdollSpanCommand(Project, tid, updated), allowMerge: false);
    }
}
