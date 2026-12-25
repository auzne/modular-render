using System;
using System.Collections.Generic;
using Godot;
using ModularRender.Core.Audio;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Reusable collapsible Inspector editor for an <see cref="AudioReactiveBinding"/>
/// (shared by Lights, Environment Post-FX Bloom/Exposure, and Camera Shot FOV pulse).
/// </summary>
public sealed partial class AudioReactiveBindingEditor : VBoxContainer
{
    private readonly CheckBox _enableCheck;
    private readonly VBoxContainer _fieldsBox;
    private readonly OptionButton _trackOption;
    private readonly OptionButton _modeOption;
    private readonly SpinBox _boostSpin;
    private readonly SpinBox _thresholdSpin;
    private readonly float _minBoost;
    private readonly float _maxBoost;
    private readonly float _defaultBoost;
    private readonly bool _allowGreater;
    private readonly bool _allowLesser;
    private readonly List<string> _audioTrackIds = [];

    public AudioReactiveBindingEditor(
        string toggleText,
        string boostLabel,
        float minBoost,
        float maxBoost,
        float boostStep,
        float defaultBoost,
        Action onChanged,
        string? boostFormat = null,
        bool allowGreater = false,
        bool allowLesser = false)
    {
        ArgumentNullException.ThrowIfNull(onChanged);

        _minBoost = minBoost;
        _maxBoost = maxBoost;
        _defaultBoost = defaultBoost;
        _allowGreater = allowGreater;
        _allowLesser = allowLesser;

        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddThemeConstantOverride("separation", 3);

        _enableCheck = new CheckBox { Text = toggleText };
        AddChild(_enableCheck);

        _fieldsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Visible = false };
        _fieldsBox.AddThemeConstantOverride("separation", 3);

        _enableCheck.Toggled += on =>
        {
            _fieldsBox.Visible = on;
            onChanged();
        };

        _trackOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _trackOption.ItemSelected += _ => onChanged();
        _fieldsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.audio_reactive_track"), _trackOption));

        _modeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _modeOption.AddItem(Loc.T("sequencer_inspector.light_audio_mode_rms"), (int)AudioReactiveMode.RmsEnvelope);
        _modeOption.AddItem(Loc.T("sequencer_inspector.light_audio_mode_peak"), (int)AudioReactiveMode.PeakAmplitude);
        _modeOption.AddItem(Loc.T("sequencer_inspector.light_audio_mode_beat"), (int)AudioReactiveMode.BeatPulse);
        _modeOption.ItemSelected += _ => onChanged();
        _fieldsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_audio_reactive_mode"), _modeOption));

        _boostSpin = new SpinBox
        {
            MinValue = minBoost,
            MaxValue = maxBoost,
            Step = boostStep,
            Value = defaultBoost,
            AllowGreater = allowGreater,
            AllowLesser = allowLesser,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        if (!string.IsNullOrWhiteSpace(boostFormat))
            _boostSpin.Format = boostFormat;
        _boostSpin.ValueChanged += _ => onChanged();
        _fieldsBox.AddChild(MakeRow(boostLabel, _boostSpin));

        _thresholdSpin = new SpinBox
        {
            MinValue = 0.0,
            MaxValue = 0.95,
            Step = 0.02,
            Value = 0.05,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _thresholdSpin.ValueChanged += _ => onChanged();
        _fieldsBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_audio_reactive_threshold"), _thresholdSpin));

        AddChild(_fieldsBox);
    }

    public void Refresh(AudioReactiveBinding? binding, IReadOnlyList<AudioTrack>? audioTracks)
    {
        var enabled = binding is { Enabled: true };
        _enableCheck.ButtonPressed = enabled;
        _fieldsBox.Visible = enabled;

        _trackOption.Clear();
        _audioTrackIds.Clear();
        _audioTrackIds.Add(string.Empty);
        _trackOption.AddItem(Loc.T("sequencer_inspector.audio_reactive_track_auto"), 0);

        var selectedTrackIdx = 0;
        if (audioTracks is not null)
        {
            for (var i = 0; i < audioTracks.Count; i++)
            {
                var track = audioTracks[i];
                _audioTrackIds.Add(track.TrackId);
                _trackOption.AddItem(track.Name, i + 1);
                if (!string.IsNullOrWhiteSpace(binding?.AudioTrackId) &&
                    string.Equals(track.TrackId, binding.AudioTrackId, StringComparison.Ordinal))
                {
                    selectedTrackIdx = i + 1;
                }
            }
        }
        _trackOption.Selected = selectedTrackIdx;

        var modeIdx = _modeOption.GetItemIndex((int)(binding?.Mode ?? AudioReactiveMode.RmsEnvelope));
        _modeOption.Selected = modeIdx >= 0 ? modeIdx : 0;
        _boostSpin.Value = binding?.MaxOutput ?? _defaultBoost;
        _thresholdSpin.Value = binding?.Threshold ?? 0.05f;
    }

    public AudioReactiveBinding? BuildBinding(AudioReactiveBinding? existing)
    {
        if (!_enableCheck.ButtonPressed)
            return existing is not null ? existing with { Enabled = false } : null;

        var trackId = _trackOption.Selected >= 0 && _trackOption.Selected < _audioTrackIds.Count
            ? _audioTrackIds[_trackOption.Selected]
            : string.Empty;

        var rawBoost = (float)_boostSpin.Value;
        if (!_allowLesser && rawBoost < _minBoost)
            rawBoost = _minBoost;
        if (!_allowGreater && rawBoost > _maxBoost)
            rawBoost = _maxBoost;

        return (existing ?? new AudioReactiveBinding()) with
        {
            Enabled = true,
            AudioTrackId = trackId,
            Mode = (AudioReactiveMode)_modeOption.GetSelectedId(),
            MinOutput = 0f,
            MaxOutput = rawBoost,
            Threshold = Math.Clamp((float)_thresholdSpin.Value, 0f, 0.95f)
        };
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
