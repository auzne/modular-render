using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.Core.Audio;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Independent lazily instantiated inspector section for editing a selected <see cref="AudioTrackClip"/>.
/// </summary>
public sealed partial class AudioClipInspectorSection : SequencerInspectorSectionBase
{
    private static readonly LipSyncMode[] LipSyncModeOrder =
    [
        LipSyncMode.Auto,
        LipSyncMode.AudioEnvelope,
        LipSyncMode.RhubarbJson,
        LipSyncMode.Off
    ];

    private readonly LineEdit _audioLabelEdit;
    private readonly LineEdit _audioPathEdit;
    private readonly SpinBox _audioStartSpin;
    private readonly SpinBox _audioDurationSpin;
    private readonly SpinBox _audioTrimSpin;
    private readonly SpinBox _audioVolumeSpin;
    private readonly SpinBox _audioFadeInSpin;
    private readonly SpinBox _audioFadeOutSpin;
    private readonly Button _audioDetectBeatsBtn;
    private readonly OptionButton _audioTargetCharOption;
    private readonly OptionButton _audioLipSyncModeOption;
    private readonly LineEdit _audioRhubarbPathEdit;
    private readonly SpinBox _audioLipSyncGainSpin;
    private readonly Button _deleteAudioClipBtn;
    private readonly List<string?> _audioCharTrackIds = [];
    private readonly FileDialog _audioFileDialog;
    private readonly FileDialog _rhubarbFileDialog;

    public AudioClipInspectorSection(SequencerInspectorContext context)
        : base(context)
    {
        _audioLabelEdit = new LineEdit();
        _audioLabelEdit.TextSubmitted += _ => ApplyAudioClipFromUi();
        _audioLabelEdit.FocusExited += ApplyAudioClipFromUi;
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_label"), _audioLabelEdit));

        var audioPathRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _audioPathEdit = new LineEdit { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _audioPathEdit.TextSubmitted += _ => ApplyAudioClipFromUi();
        _audioPathEdit.FocusExited += ApplyAudioClipFromUi;
        audioPathRow.AddChild(_audioPathEdit);

        var browseAudioBtn = new Button { Text = Loc.T("common.browse") };
        browseAudioBtn.Pressed += () => _audioFileDialog?.PopupCenteredRatio(0.55f);
        audioPathRow.AddChild(browseAudioBtn);
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_asset"), audioPathRow));

        _audioStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 120.0, Step = 0.05, Format = "%s s" };
        _audioStartSpin.ValueChanged += _ => ApplyAudioClipFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_start"), _audioStartSpin));

        _audioDurationSpin = new SpinBox { MinValue = 0.1, MaxValue = 120.0, Step = 0.05, Format = "%s s" };
        _audioDurationSpin.ValueChanged += _ => ApplyAudioClipFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_duration"), _audioDurationSpin));

        _audioTrimSpin = new SpinBox { MinValue = 0.0, MaxValue = 120.0, Step = 0.05, Format = "%s s" };
        _audioTrimSpin.ValueChanged += _ => ApplyAudioClipFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_trim_in"), _audioTrimSpin));

        _audioVolumeSpin = new SpinBox { MinValue = 0.0, MaxValue = 2.0, Step = 0.05, Value = 1.0 };
        _audioVolumeSpin.ValueChanged += _ => ApplyAudioClipFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_volume"), _audioVolumeSpin));

        _audioFadeInSpin = new SpinBox { MinValue = 0.0, MaxValue = 10.0, Step = 0.05, Format = "%s s" };
        _audioFadeInSpin.ValueChanged += _ => ApplyAudioClipFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_fade_in"), _audioFadeInSpin));

        _audioFadeOutSpin = new SpinBox { MinValue = 0.0, MaxValue = 10.0, Step = 0.05, Format = "%s s" };
        _audioFadeOutSpin.ValueChanged += _ => ApplyAudioClipFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_fade_out"), _audioFadeOutSpin));

        _audioTargetCharOption = new OptionButton();
        _audioTargetCharOption.ItemSelected += _ => ApplyAudioClipFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_voice_actor"), _audioTargetCharOption));

        AddChild(new HSeparator());
        AddChild(new Label
        {
            Text = Loc.T("sequencer_inspector.lipsync_section"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        _audioLipSyncModeOption = new OptionButton();
        _audioLipSyncModeOption.AddItem(Loc.T("sequencer_inspector.lipsync_mode_auto"));
        _audioLipSyncModeOption.AddItem(Loc.T("sequencer_inspector.lipsync_mode_envelope"));
        _audioLipSyncModeOption.AddItem(Loc.T("sequencer_inspector.lipsync_mode_rhubarb"));
        _audioLipSyncModeOption.AddItem(Loc.T("sequencer_inspector.lipsync_mode_off"));
        _audioLipSyncModeOption.ItemSelected += _ => ApplyAudioClipFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.lipsync_mode"), _audioLipSyncModeOption));

        var rhubarbRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _audioRhubarbPathEdit = new LineEdit { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _audioRhubarbPathEdit.TextSubmitted += _ => ApplyAudioClipFromUi();
        _audioRhubarbPathEdit.FocusExited += ApplyAudioClipFromUi;
        rhubarbRow.AddChild(_audioRhubarbPathEdit);

        var browseRhubarbBtn = new Button { Text = Loc.T("common.browse") };
        browseRhubarbBtn.Pressed += () => _rhubarbFileDialog?.PopupCenteredRatio(0.55f);
        rhubarbRow.AddChild(browseRhubarbBtn);

        var clearRhubarbBtn = new Button { Text = "x", TooltipText = Loc.T("common.clear") };
        clearRhubarbBtn.Pressed += () =>
        {
            _audioRhubarbPathEdit.Text = string.Empty;
            ApplyAudioClipFromUi();
        };
        rhubarbRow.AddChild(clearRhubarbBtn);
        AddChild(MakeRow(Loc.T("sequencer_inspector.lipsync_rhubarb_path"), rhubarbRow));

        _audioLipSyncGainSpin = new SpinBox { MinValue = 0.0, MaxValue = 2.0, Step = 0.05, Value = 1.0 };
        _audioLipSyncGainSpin.ValueChanged += _ => ApplyAudioClipFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.lipsync_gain"), _audioLipSyncGainSpin));

        var useNativeDialog = !string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);

        _audioFileDialog = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenFile,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = useNativeDialog,
            Exclusive = true,
            Transient = true,
            Title = Loc.T("sequencer_inspector.browse_audio_title"),
            Filters = ["*.wav ; WAV Audio", "*.ogg ; OGG Audio", "*.mp3 ; MP3 Audio"]
        };
        _audioFileDialog.FileSelected += path =>
        {
            _audioPathEdit.Text = path;
            ApplyAudioClipFromUi();
        };
        AddChild(_audioFileDialog);

        _rhubarbFileDialog = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenFile,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = useNativeDialog,
            Exclusive = true,
            Transient = true,
            Title = Loc.T("sequencer_inspector.browse_rhubarb_title"),
            Filters = ["*.json ; Rhubarb Lip Sync JSON"]
        };
        _rhubarbFileDialog.FileSelected += path =>
        {
            _audioRhubarbPathEdit.Text = path;
            ApplyAudioClipFromUi();
        };
        AddChild(_rhubarbFileDialog);

        _audioDetectBeatsBtn = new Button
        {
            Text = Loc.T("sequencer_inspector.audio_detect_beats"),
            TooltipText = Loc.T("sequencer_inspector.audio_detect_beats_tooltip")
        };
        _audioDetectBeatsBtn.Pressed += () =>
        {
            if (Selection.TrackId is string trackId && Selection.ItemId is string clipId)
                Context.RequestDetectBeatMarkers(trackId, clipId);
        };
        AddChild(_audioDetectBeatsBtn);

        _deleteAudioClipBtn = new Button { Text = Loc.T("sequencer_inspector.delete_audio_clip") };
        _deleteAudioClipBtn.Pressed += () =>
        {
            if (Project is not null &&
                Selection.TrackId is string trackId &&
                Selection.ItemId is string clipId)
            {
                History.Execute(new RemoveAudioClipCommand(Project, trackId, clipId));
                Context.NotifySelectionDeleted();
            }
        };
        AddChild(_deleteAudioClipBtn);
    }

    public override void Refresh()
    {
        if (Project is null ||
            Selection.TrackId is not string trackId ||
            Selection.ItemId is not string clipId)
        {
            Context.ShowEmpty();
            return;
        }

        var track = Project.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, trackId, StringComparison.Ordinal));
        var clip = track?.Clips.FirstOrDefault(c => string.Equals(c.ClipId, clipId, StringComparison.Ordinal));
        if (track is null || clip is null)
        {
            Context.ShowEmpty();
            return;
        }

        Context.SetHeader(Loc.Format("sequencer_inspector.header_audio_clip", clip.Label));
        Visible = true;

        _audioLabelEdit.Text = clip.Label;
        _audioPathEdit.Text = clip.AssetPath;
        _audioStartSpin.Value = clip.StartTime;
        _audioDurationSpin.Value = clip.DurationSeconds;
        _audioTrimSpin.Value = clip.TrimStartSeconds;
        _audioVolumeSpin.Value = clip.Volume;
        _audioFadeInSpin.Value = clip.FadeInSeconds;
        _audioFadeOutSpin.Value = clip.FadeOutSeconds;

        PopulateCharacterDropdown(_audioTargetCharOption, _audioCharTrackIds, includeAutoLabel: "(Global / None)", clip.TargetCharacterTrackId);

        var modeIdx = Array.IndexOf(LipSyncModeOrder, clip.LipSyncMode);
        _audioLipSyncModeOption.Selected = modeIdx >= 0 ? modeIdx : 0;
        _audioRhubarbPathEdit.Text = clip.LipSyncDataPath ?? string.Empty;
        _audioLipSyncGainSpin.Value = clip.LipSyncGain;
    }

    private void ApplyAudioClipFromUi()
    {
        if (SuppressEvents ||
            Project is null ||
            Selection.TrackId is not string trackId ||
            Selection.ItemId is not string clipId)
        {
            return;
        }

        var track = Project.AudioTracks.FirstOrDefault(t => string.Equals(t.TrackId, trackId, StringComparison.Ordinal));
        var existing = track?.Clips.FirstOrDefault(c => string.Equals(c.ClipId, clipId, StringComparison.Ordinal));
        if (existing is null)
            return;

        var targetCharId = _audioTargetCharOption.Selected >= 0 && _audioTargetCharOption.Selected < _audioCharTrackIds.Count
            ? _audioCharTrackIds[_audioTargetCharOption.Selected]
            : null;
        var lipSyncMode = LipSyncModeOrder[Math.Clamp(_audioLipSyncModeOption.Selected, 0, LipSyncModeOrder.Length - 1)];
        var rhubarbPath = string.IsNullOrWhiteSpace(_audioRhubarbPathEdit.Text)
            ? null
            : _audioRhubarbPathEdit.Text.Trim();

        var updated = existing with
        {
            Label = string.IsNullOrWhiteSpace(_audioLabelEdit.Text) ? existing.Label : _audioLabelEdit.Text.Trim(),
            AssetPath = string.IsNullOrWhiteSpace(_audioPathEdit.Text) ? existing.AssetPath : _audioPathEdit.Text.Trim(),
            StartTime = (float)_audioStartSpin.Value,
            DurationSeconds = (float)_audioDurationSpin.Value,
            TrimStartSeconds = (float)_audioTrimSpin.Value,
            Volume = (float)_audioVolumeSpin.Value,
            FadeInSeconds = (float)_audioFadeInSpin.Value,
            FadeOutSeconds = (float)_audioFadeOutSpin.Value,
            TargetCharacterTrackId = targetCharId,
            LipSyncMode = lipSyncMode,
            LipSyncDataPath = rhubarbPath,
            LipSyncGain = (float)_audioLipSyncGainSpin.Value
        };

        if (updated != existing)
            History.Execute(new UpdateAudioClipCommand(Project, trackId, updated));
    }
}
