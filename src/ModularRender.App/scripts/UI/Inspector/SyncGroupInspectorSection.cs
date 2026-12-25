using System;
using System.Collections.Generic;
using Godot;
using ModularRender.Core.Interactions;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Independent lazily instantiated inspector section for editing a selected <see cref="MultiCharacterSyncGroup"/>.
/// </summary>
public sealed partial class SyncGroupInspectorSection : SequencerInspectorSectionBase
{
    private readonly LineEdit _syncLabelEdit;
    private readonly OptionButton _syncLeaderOption;
    private readonly OptionButton _syncFollowerOption;
    private readonly SpinBox _syncStartSpin;
    private readonly SpinBox _syncDurationSpin;
    private readonly SpinBox _syncBlendSpin;
    private readonly SpinBox _syncOffsetXSpin;
    private readonly SpinBox _syncOffsetZSpin;
    private readonly SpinBox _syncYawSpin;
    private readonly CheckBox _syncHandIkCheck;
    private readonly SpinBox _syncHeightRatioSpin;
    private readonly Button _removeSyncBtn;
    private readonly List<string> _syncCharTrackIds = [];

    public SyncGroupInspectorSection(SequencerInspectorContext context)
        : base(context)
    {
        _syncLabelEdit = new LineEdit();
        _syncLabelEdit.TextSubmitted += _ => ApplySyncGroupFromUi();
        _syncLabelEdit.FocusExited += ApplySyncGroupFromUi;
        AddChild(MakeRow(Loc.T("sequencer_inspector.sync_label"), _syncLabelEdit));

        _syncLeaderOption = new OptionButton();
        _syncLeaderOption.ItemSelected += _ => ApplySyncGroupFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.sync_leader"), _syncLeaderOption));

        _syncFollowerOption = new OptionButton();
        _syncFollowerOption.ItemSelected += _ => ApplySyncGroupFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.sync_follower"), _syncFollowerOption));

        _syncStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 120.0, Step = 0.05, Format = "%s s" };
        _syncStartSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.sync_start"), _syncStartSpin));

        _syncDurationSpin = new SpinBox { MinValue = 0.1, MaxValue = 120.0, Step = 0.05, Format = "%s s" };
        _syncDurationSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.sync_duration"), _syncDurationSpin));

        _syncBlendSpin = new SpinBox { MinValue = 0.0, MaxValue = 2.0, Step = 0.05, Format = "%s s" };
        _syncBlendSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.sync_blend"), _syncBlendSpin));

        _syncOffsetXSpin = new SpinBox { MinValue = -3.0, MaxValue = 3.0, Step = 0.04, Format = "%s m" };
        _syncOffsetXSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.sync_offset_x"), _syncOffsetXSpin));

        _syncOffsetZSpin = new SpinBox { MinValue = -3.0, MaxValue = 3.0, Step = 0.04, Format = "%s m" };
        _syncOffsetZSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.sync_offset_z"), _syncOffsetZSpin));

        _syncYawSpin = new SpinBox { MinValue = -180.0, MaxValue = 180.0, Step = 5.0, Format = "%s deg" };
        _syncYawSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.sync_yaw"), _syncYawSpin));

        _syncHandIkCheck = new CheckBox { Text = Loc.T("sequencer_inspector.sync_hand_ik"), ButtonPressed = true };
        _syncHandIkCheck.Toggled += _ => ApplySyncGroupFromUi();
        AddChild(_syncHandIkCheck);

        _syncHeightRatioSpin = new SpinBox { MinValue = 0.0, MaxValue = 1.0, Step = 0.05, Value = 0.5 };
        _syncHeightRatioSpin.ValueChanged += _ => ApplySyncGroupFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.sync_height_ratio"), _syncHeightRatioSpin));

        _removeSyncBtn = new Button { Text = Loc.T("sequencer_inspector.sync_remove") };
        _removeSyncBtn.Pressed += () =>
        {
            if (Project is not null && Selection.ItemId is string syncId)
            {
                History.Execute(new RemoveSyncGroupCommand(Project, syncId), allowMerge: false);
                Context.NotifySelectionDeleted();
            }
        };
        AddChild(_removeSyncBtn);
    }

    public override void Refresh()
    {
        if (Project is null || Selection.ItemId is not string syncId ||
            Project.TryGetSyncGroup(syncId) is not MultiCharacterSyncGroup sync)
        {
            Context.ShowEmpty();
            return;
        }

        Context.SetHeader(Loc.Format("sequencer_inspector.sync_header", sync.Label));
        Visible = true;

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
        for (var i = 0; i < Project.CharacterTracks.Count; i++)
        {
            var ct = Project.CharacterTracks[i];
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

    private void ApplySyncGroupFromUi()
    {
        if (SuppressEvents || Project is null || Selection.ItemId is not string syncId)
            return;

        var existing = Project.TryGetSyncGroup(syncId);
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
            History.Execute(new UpdateSyncGroupCommand(Project, updated));
    }
}
