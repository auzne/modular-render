using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.App.Viewport;
using ModularRender.Core.Audio;
using ModularRender.Core.Commands;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Reusable Inspector section for attaching, editing, reloading, and tuning runtime-compiled
/// <c>.gdshader</c> custom shaders (Material Override, Next-Pass Overlay, or Full-Screen Post-Process)
/// with auto-parsed <c>uniform</c> controls and full <see cref="CommandHistory"/> Undo/Redo.
/// </summary>
public sealed partial class CustomShaderInspectorSection : VBoxContainer
{
    private readonly CommandHistory _history;
    private readonly CustomShaderTargetKind _targetKind;
    private readonly Label _headerLabel;
    private readonly MenuButton _addTemplateBtn;
    private readonly Button _loadFileBtn;
    private readonly Button _reloadBtn;
    private readonly Label _emptyLabel;
    private readonly VBoxContainer _cardsHost;

    private FileDialog? _shaderFileDialog;
    private FileDialog? _textureFileDialog;
    private AcceptDialog? _codeEditorDialog;
    private CodeEdit? _codeEdit;
    private string? _editingShaderId;
    private (string ShaderId, string UniformName)? _pendingTextureTarget;

    private SceneProject? _project;
    private string _targetId = string.Empty;
    private IReadOnlyList<string> _availableMeshParts = [];
    private IReadOnlyList<BuiltInShaderTemplate> _templates = [];
    private bool _suppressEvents;
    private string _lastStructuralKey = string.Empty;
    private string _lastUniformKey = string.Empty;

    public CustomShaderInspectorSection(CommandHistory history, CustomShaderTargetKind targetKind)
    {
        _history = history ?? throw new ArgumentNullException(nameof(history));
        _targetKind = targetKind;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddThemeConstantOverride("separation", 6);

        _headerLabel = new Label
        {
            Text = targetKind == CustomShaderTargetKind.Environment
                ? Loc.T("custom_shader.post_section_header")
                : Loc.T("custom_shader.section_header"),
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        };
        AddChild(_headerLabel);

        var actionsRow = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _addTemplateBtn = new MenuButton
        {
            Text = Loc.T("custom_shader.add_template"),
            Flat = false
        };
        _templates = BuiltInCustomShaderTemplates.GetForTarget(targetKind);
        var popup = _addTemplateBtn.GetPopup();
        for (var i = 0; i < _templates.Count; i++)
            popup.AddItem(_templates[i].DisplayName, i);
        popup.IdPressed += OnTemplateSelected;
        actionsRow.AddChild(_addTemplateBtn);

        _loadFileBtn = new Button { Text = Loc.T("custom_shader.load_file") };
        _loadFileBtn.Pressed += PromptLoadShaderFile;
        actionsRow.AddChild(_loadFileBtn);

        _reloadBtn = new Button
        {
            Text = Loc.T("custom_shader.reload_files"),
            TooltipText = Loc.T("custom_shader.reload_tooltip")
        };
        _reloadBtn.Pressed += () => ReloadShaderFilesRequested?.Invoke();
        actionsRow.AddChild(_reloadBtn);
        AddChild(actionsRow);

        _emptyLabel = new Label
        {
            Text = Loc.T("custom_shader.empty_hint"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        AddChild(_emptyLabel);

        _cardsHost = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _cardsHost.AddThemeConstantOverride("separation", 8);
        AddChild(_cardsHost);
    }

    public event Action? ReloadShaderFilesRequested;
    public Func<string, CustomShaderRuntimeStatus?>? ShaderStatusProvider { get; set; }

    public void Bind(SceneProject? project, string targetId, IReadOnlyList<string>? meshPartNames = null)
    {
        _project = project;
        _targetId = targetId ?? string.Empty;
        _availableMeshParts = meshPartNames ?? [];
        RebuildCards(force: false);
    }

    public void ForceRebuild() => RebuildCards(force: true);

    private void RebuildCards(bool force)
    {
        if (_project is null)
        {
            ClearCards();
            _emptyLabel.Visible = true;
            _reloadBtn.Visible = false;
            _lastStructuralKey = string.Empty;
            return;
        }

        var attachments = _project.GetCustomShadersForTarget(_targetKind, _targetId);
        var hasFileBacked = attachments.Any(a => !string.IsNullOrWhiteSpace(a.ShaderFilePath));
        _reloadBtn.Visible = hasFileBacked;

        var structuralKey = BuildStructuralKey(attachments, _availableMeshParts);
        var uniformKey = BuildUniformsKey(attachments);
        if (!force && string.Equals(structuralKey, _lastStructuralKey, StringComparison.Ordinal))
        {
            if (string.Equals(uniformKey, _lastUniformKey, StringComparison.Ordinal))
                return;

            // Avoid destroying an active SpinBox/ColorPicker popup while the user is actively dragging inside it.
            var focus = GetViewport()?.GuiGetFocusOwner();
            if (focus is not null && _cardsHost.IsAncestorOf(focus))
            {
                _lastUniformKey = uniformKey;
                return;
            }
        }

        _lastStructuralKey = structuralKey;
        _lastUniformKey = uniformKey;
        ClearCards();
        _emptyLabel.Visible = attachments.Count == 0;

        _suppressEvents = true;
        try
        {
            for (var i = 0; i < attachments.Count; i++)
                _cardsHost.AddChild(BuildShaderCard(attachments[i]));
            WorkspaceDockHost.ApplyResponsiveSizing(_cardsHost);
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    private PanelContainer BuildShaderCard(CustomShaderAttachment attachment)
    {
        var panel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", 4);
        panel.AddChild(box);

        // Header row: enabled checkbox + display name + Edit + Remove
        var topRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var enableCheck = new CheckBox
        {
            ButtonPressed = attachment.Enabled,
            Text = attachment.DisplayName,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipText = true
        };
        enableCheck.Toggled += on => UpdateAttachment(attachment.ShaderId, cur => cur with { Enabled = on }, allowMerge: false);
        topRow.AddChild(enableCheck);

        var editBtn = new Button { Text = Loc.T("custom_shader.edit_code") };
        editBtn.Pressed += () => OpenCodeEditor(attachment.ShaderId);
        topRow.AddChild(editBtn);

        var removeBtn = new Button { Text = Loc.T("custom_shader.remove") };
        removeBtn.Pressed += () =>
        {
            if (_project is not null)
                _history.Execute(new RemoveCustomShaderCommand(_project, attachment.ShaderId), allowMerge: false);
        };
        topRow.AddChild(removeBtn);
        box.AddChild(topRow);

        // Pass Mode row (3D targets allow switching Override <-> Next-Pass Overlay)
        if (_targetKind != CustomShaderTargetKind.Environment)
        {
            var passOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            passOption.AddItem(Loc.T("custom_shader.pass_override"), 0);
            passOption.AddItem(Loc.T("custom_shader.pass_next_pass"), 1);
            passOption.Selected = attachment.PassMode == CustomShaderPassMode.NextPassOverlay ? 1 : 0;
            passOption.ItemSelected += idx =>
            {
                var mode = idx == 1 ? CustomShaderPassMode.NextPassOverlay : CustomShaderPassMode.MaterialOverride;
                UpdateAttachment(attachment.ShaderId, cur => cur with { PassMode = mode }, allowMerge: false);
            };
            box.AddChild(MakeRow(Loc.T("custom_shader.pass_mode"), passOption));
        }

        // Character Mesh Part target dropdown
        if (_targetKind == CustomShaderTargetKind.Character && _availableMeshParts.Count > 0)
        {
            var partOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            partOption.AddItem(Loc.T("custom_shader.mesh_part_all"), 0);
            var selectedIdx = 0;
            for (var p = 0; p < _availableMeshParts.Count; p++)
            {
                partOption.AddItem(_availableMeshParts[p], p + 1);
                if (!string.IsNullOrWhiteSpace(attachment.TargetMeshPart) &&
                    string.Equals(_availableMeshParts[p], attachment.TargetMeshPart, StringComparison.OrdinalIgnoreCase))
                {
                    selectedIdx = p + 1;
                }
            }

            partOption.Selected = selectedIdx;
            partOption.ItemSelected += idx =>
            {
                var part = idx <= 0 || idx - 1 >= _availableMeshParts.Count
                    ? null
                    : _availableMeshParts[(int)idx - 1];
                UpdateAttachment(attachment.ShaderId, cur => cur with { TargetMeshPart = part }, allowMerge: false);
            };
            box.AddChild(MakeRow(Loc.T("custom_shader.mesh_part"), partOption));
        }

        // Compile/Parse status & auto-parsed uniforms
        var status = ResolveRuntimeOrParsedStatus(attachment);
        var statusLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        var palette = WorkspaceThemeManager.CurrentPalette;
        if (status.IsCompiled)
        {
            var editableCount = status.ParsedUniforms.Count(u => !u.IsEngineScreenTexture);
            statusLabel.Text = Loc.Format("custom_shader.status_ok", status.ShaderType ?? "?", editableCount);
            WorkspaceThemeManager.SetLabelColor(statusLabel, palette.SeveritySuccess);
        }
        else
        {
            statusLabel.Text = Loc.Format("custom_shader.status_error", status.ErrorMessage ?? "Invalid shader");
            WorkspaceThemeManager.SetLabelColor(statusLabel, palette.SeverityError);
        }
        box.AddChild(statusLabel);

        // Auto-generated uniform controls
        if (attachment.Enabled && status.ParsedUniforms.Count > 0)
        {
            for (var u = 0; u < status.ParsedUniforms.Count; u++)
            {
                var uniform = status.ParsedUniforms[u];
                if (uniform.IsEngineScreenTexture)
                    continue;

                var row = BuildUniformControl(attachment, uniform);
                if (row is not null)
                    box.AddChild(row);
            }
        }

        return panel;
    }

    private Control? BuildUniformControl(CustomShaderAttachment attachment, ParsedShaderUniform uniform)
    {
        if (uniform.IsTimelineTime)
        {
            var timeLabel = new Label
            {
                Text = Loc.T("custom_shader.uniform_time_auto"),
                ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
            };
            return MakeRow(uniform.Name, timeLabel);
        }

        if (uniform.Type == ShaderUniformType.Float &&
            GdShaderUniformParser.TryGetAutoAudioChannel(uniform.Name, out var autoAudioMode))
        {
            var autoKey = autoAudioMode switch
            {
                AudioReactiveMode.PeakAmplitude => "custom_shader.uniform_audio_auto_peak",
                AudioReactiveMode.BeatPulse => "custom_shader.uniform_audio_auto_beat",
                _ => "custom_shader.uniform_audio_auto_rms"
            };
            var autoLabel = new Label
            {
                Text = Loc.T(autoKey),
                ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
            };
            return MakeRow(uniform.Name, autoLabel);
        }

        var current = attachment.UniformValues.TryGetValue(uniform.Name, out var ov)
            ? ov
            : uniform.DefaultValue;

        switch (uniform.Type)
        {
            case ShaderUniformType.Float:
            {
                var min = uniform.RangeMin ?? -1000f;
                var max = uniform.RangeMax ?? 1000f;
                var step = uniform.RangeStep ?? (uniform.RangeMin.HasValue && uniform.RangeMax.HasValue
                    ? MathF.Max(0.001f, (max - min) / 100f)
                    : 0.05f);
                var spin = new SpinBox
                {
                    MinValue = min,
                    MaxValue = max,
                    Step = step,
                    Value = current?.FloatValue ?? 0f,
                    AllowGreater = !uniform.RangeMax.HasValue,
                    AllowLesser = !uniform.RangeMin.HasValue,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill
                };
                spin.ValueChanged += v => SetUniformValue(attachment.ShaderId, uniform.Name, ShaderUniformValue.FromFloat((float)v));
                return WrapWithAudioReactiveControls(attachment, uniform, spin);
            }

            case ShaderUniformType.Int:
            {
                var spin = new SpinBox
                {
                    MinValue = uniform.RangeMin ?? -1000,
                    MaxValue = uniform.RangeMax ?? 1000,
                    Step = 1,
                    Rounded = true,
                    Value = current?.IntValue ?? 0,
                    AllowGreater = !uniform.RangeMax.HasValue,
                    AllowLesser = !uniform.RangeMin.HasValue,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill
                };
                spin.ValueChanged += v => SetUniformValue(attachment.ShaderId, uniform.Name, ShaderUniformValue.FromInt((int)Math.Round(v)));
                return WrapWithAudioReactiveControls(attachment, uniform, spin);
            }

            case ShaderUniformType.Bool:
            {
                var chk = new CheckBox
                {
                    Text = uniform.Name,
                    ButtonPressed = current?.BoolValue ?? false
                };
                chk.Toggled += b => SetUniformValue(attachment.ShaderId, uniform.Name, ShaderUniformValue.FromBool(b), allowMerge: false);
                return chk;
            }

            case ShaderUniformType.Color:
            {
                var vec = current?.VecValues;
                var col = new Color(
                    vec is { Length: >= 1 } ? vec[0] : 1f,
                    vec is { Length: >= 2 } ? vec[1] : 1f,
                    vec is { Length: >= 3 } ? vec[2] : 1f,
                    vec is { Length: >= 4 } ? vec[3] : 1f);
                var picker = new ColorPickerButton
                {
                    Color = col,
                    EditAlpha = true,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    CustomMinimumSize = new Vector2(0, 24)
                };
                picker.ColorChanged += c => SetUniformValue(
                    attachment.ShaderId,
                    uniform.Name,
                    ShaderUniformValue.FromColor(c.R, c.G, c.B, c.A));
                return WrapWithAudioReactiveControls(attachment, uniform, picker);
            }

            case ShaderUniformType.Vec2:
            case ShaderUniformType.Vec3:
            case ShaderUniformType.Vec4:
            {
                var count = uniform.Type == ShaderUniformType.Vec2 ? 2 : (uniform.Type == ShaderUniformType.Vec3 ? 3 : 4);
                var vec = current?.VecValues ?? new float[count];
                var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                var spins = new SpinBox[count];
                for (var c = 0; c < count; c++)
                {
                    var s = new SpinBox
                    {
                        MinValue = -100,
                        MaxValue = 100,
                        Step = 0.05,
                        AllowGreater = true,
                        AllowLesser = true,
                        Value = c < vec.Length ? vec[c] : (c == 3 ? 1f : 0f),
                        SizeFlagsHorizontal = SizeFlags.ExpandFill
                    };
                    spins[c] = s;
                    row.AddChild(s);
                }

                for (var c = 0; c < count; c++)
                {
                    spins[c].ValueChanged += _ =>
                    {
                        var updated = new float[count];
                        for (var k = 0; k < count; k++)
                            updated[k] = (float)spins[k].Value;
                        SetUniformValue(attachment.ShaderId, uniform.Name, new ShaderUniformValue
                        {
                            Type = uniform.Type,
                            VecValues = updated
                        });
                    };
                }

                return MakeRow(uniform.Name, row);
            }

            case ShaderUniformType.Sampler2D:
            {
                var texRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                var pathLabel = new Label
                {
                    Text = !string.IsNullOrWhiteSpace(current?.TexturePath)
                        ? Path.GetFileName(current.TexturePath)
                        : Loc.T("custom_shader.no_texture"),
                    TooltipText = current?.TexturePath ?? string.Empty,
                    ClipText = true,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill
                };
                texRow.AddChild(pathLabel);

                var browseBtn = new Button { Text = Loc.T("custom_shader.browse_texture") };
                browseBtn.Pressed += () => PromptLoadTexture(attachment.ShaderId, uniform.Name);
                texRow.AddChild(browseBtn);

                if (!string.IsNullOrWhiteSpace(current?.TexturePath))
                {
                    var clearBtn = new Button { Text = Loc.T("custom_shader.clear_texture") };
                    clearBtn.Pressed += () => SetUniformValue(attachment.ShaderId, uniform.Name, ShaderUniformValue.FromTexture(null), allowMerge: false);
                    texRow.AddChild(clearBtn);
                }

                return MakeRow(uniform.Name, texRow);
            }

            default:
                return null;
        }
    }

    private CustomShaderRuntimeStatus ResolveRuntimeOrParsedStatus(CustomShaderAttachment attachment)
    {
        var live = ShaderStatusProvider?.Invoke(attachment.ShaderId);
        if (live is not null)
            return live;

        var src = !string.IsNullOrWhiteSpace(attachment.InlineShaderCode)
            ? attachment.InlineShaderCode
            : (!string.IsNullOrWhiteSpace(attachment.ShaderFilePath) && File.Exists(attachment.ShaderFilePath)
                ? File.ReadAllText(attachment.ShaderFilePath)
                : string.Empty);

        var parsed = GdShaderUniformParser.Parse(src);
        var err = GdShaderUniformParser.ValidatePassModeCompatibility(parsed, attachment.PassMode);
        return new CustomShaderRuntimeStatus(
            attachment.ShaderId,
            IsCompiled: string.IsNullOrEmpty(err),
            ShaderType: parsed.ShaderType,
            ErrorMessage: err,
            EffectiveSourceCode: src,
            ParsedUniforms: parsed.Uniforms);
    }

    private void OnTemplateSelected(long id)
    {
        if (_project is null || id < 0 || id >= _templates.Count)
            return;

        var tpl = _templates[(int)id];
        var attachment = new CustomShaderAttachment
        {
            ShaderId = $"sh_{Guid.NewGuid():N}"[..14],
            DisplayName = tpl.DisplayName,
            TargetKind = _targetKind,
            TargetId = _targetKind == CustomShaderTargetKind.Environment ? "environment" : _targetId,
            PassMode = tpl.DefaultPassMode,
            Enabled = true,
            InlineShaderCode = tpl.ShaderCode
        };

        _history.Execute(new AddCustomShaderCommand(_project, attachment), allowMerge: false);
    }

    private void PromptLoadShaderFile()
    {
        if (_shaderFileDialog is null)
        {
            _shaderFileDialog = new FileDialog
            {
                Title = Loc.T("custom_shader.dialog_title_load"),
                FileMode = FileDialog.FileModeEnum.OpenFile,
                Access = FileDialog.AccessEnum.Filesystem,
                UseNativeDialog = true,
                Exclusive = true,
                Transient = true,
                Filters = ["*.gdshader ; Godot Shader Files"]
            };
            _shaderFileDialog.FileSelected += OnShaderFileSelected;
            AddChild(_shaderFileDialog);
        }

        _shaderFileDialog.PopupCenteredRatio(0.6f);
    }

    private void OnShaderFileSelected(string filePath)
    {
        if (_project is null || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return;

        var src = File.ReadAllText(filePath);
        var parsed = GdShaderUniformParser.Parse(src);
        var passMode = _targetKind == CustomShaderTargetKind.Environment
            ? CustomShaderPassMode.PostProcessScreen
            : (parsed.IsSpatial ? CustomShaderPassMode.MaterialOverride : CustomShaderPassMode.NextPassOverlay);

        var attachment = new CustomShaderAttachment
        {
            ShaderId = $"sh_{Guid.NewGuid():N}"[..14],
            DisplayName = Path.GetFileNameWithoutExtension(filePath),
            TargetKind = _targetKind,
            TargetId = _targetKind == CustomShaderTargetKind.Environment ? "environment" : _targetId,
            PassMode = passMode,
            Enabled = true,
            ShaderFilePath = Path.GetFullPath(filePath)
        };

        _history.Execute(new AddCustomShaderCommand(_project, attachment), allowMerge: false);
    }

    private void PromptLoadTexture(string shaderId, string uniformName)
    {
        _pendingTextureTarget = (shaderId, uniformName);
        if (_textureFileDialog is null)
        {
            _textureFileDialog = new FileDialog
            {
                Title = Loc.T("custom_shader.dialog_title_texture"),
                FileMode = FileDialog.FileModeEnum.OpenFile,
                Access = FileDialog.AccessEnum.Filesystem,
                UseNativeDialog = true,
                Exclusive = true,
                Transient = true,
                Filters = ["*.png, *.jpg, *.jpeg, *.webp, *.bmp, *.tga ; Texture Images"]
            };
            _textureFileDialog.FileSelected += path =>
            {
                if (_pendingTextureTarget is var (sid, uName) && !string.IsNullOrWhiteSpace(path))
                    SetUniformValue(sid, uName, ShaderUniformValue.FromTexture(Path.GetFullPath(path)), allowMerge: false);
            };
            AddChild(_textureFileDialog);
        }

        _textureFileDialog.PopupCenteredRatio(0.6f);
    }

    private void OpenCodeEditor(string shaderId)
    {
        if (_project is null)
            return;

        var att = _project.TryGetCustomShader(shaderId);
        if (att is null)
            return;

        _editingShaderId = shaderId;
        if (_codeEditorDialog is null)
        {
            _codeEditorDialog = new AcceptDialog
            {
                OkButtonText = Loc.T("custom_shader.code_dialog_apply"),
                MinSize = new Vector2I(680, 480),
                Exclusive = true,
                Transient = true
            };

            var vbox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
            vbox.AddChild(new Label
            {
                Text = Loc.T("custom_shader.code_dialog_hint"),
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
            });

            _codeEdit = new CodeEdit
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ExpandFill,
                GuttersDrawLineNumbers = true,
                IndentAutomatic = true
            };
            vbox.AddChild(_codeEdit);
            _codeEditorDialog.AddChild(vbox);
            _codeEditorDialog.Confirmed += OnCodeEditorConfirmed;
            AddChild(_codeEditorDialog);
        }

        var status = ResolveRuntimeOrParsedStatus(att);
        _codeEditorDialog.Title = Loc.Format("custom_shader.code_dialog_title", att.DisplayName);
        if (_codeEdit is not null)
            _codeEdit.Text = status.EffectiveSourceCode;
        _codeEditorDialog.PopupCentered(new Vector2I(720, 520));
    }

    private void OnCodeEditorConfirmed()
    {
        if (_project is null || string.IsNullOrWhiteSpace(_editingShaderId) || _codeEdit is null)
            return;

        var newCode = _codeEdit.Text;
        UpdateAttachment(_editingShaderId, cur => cur with { InlineShaderCode = newCode }, allowMerge: false);
    }

    private Control WrapWithAudioReactiveControls(
        CustomShaderAttachment attachment,
        ParsedShaderUniform uniform,
        Control valueEditor)
    {
        AudioReactiveBinding? existingBinding = null;
        attachment.AudioReactiveUniforms?.TryGetValue(uniform.Name, out existingBinding);
        var isEnabled = existingBinding is { Enabled: true };

        var defaultDelta = ComputeDefaultAudioDelta(uniform);
        var deltaStep = ComputeAudioDeltaStep(uniform);

        var editorRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        editorRow.AddThemeConstantOverride("separation", 4);
        valueEditor.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        editorRow.AddChild(valueEditor);

        var audioToggle = new Button
        {
            Text = "♪",
            ToggleMode = true,
            ButtonPressed = isEnabled,
            CustomMinimumSize = new Vector2(26f, 0f),
            TooltipText = Loc.T("custom_shader.uniform_audio_toggle_tooltip")
        };
        audioToggle.Toggled += on =>
        {
            if (_suppressEvents)
                return;

            var next = on
                ? (existingBinding ?? new AudioReactiveBinding
                {
                    Mode = AudioReactiveMode.RmsEnvelope,
                    MinOutput = 0f,
                    MaxOutput = defaultDelta,
                    Threshold = 0.05f
                }) with { Enabled = true }
                : (existingBinding is not null ? existingBinding with { Enabled = false } : null);
            SetUniformAudioReactive(attachment.ShaderId, uniform.Name, next, allowMerge: false);
        };
        editorRow.AddChild(audioToggle);

        var mainRow = MakeRow(uniform.Name, editorRow);
        if (!isEnabled || existingBinding is null)
            return mainRow;

        var container = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        container.AddThemeConstantOverride("separation", 3);
        container.AddChild(mainRow);

        var subMargin = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        subMargin.AddThemeConstantOverride("margin_left", 14);
        var subBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        subBox.AddThemeConstantOverride("separation", 2);

        var trackOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var trackIds = new List<string> { string.Empty };
        trackOption.AddItem(Loc.T("sequencer_inspector.audio_reactive_track_auto"), 0);
        var selectedTrackIdx = 0;
        var audioTracks = _project?.AudioTracks;
        if (audioTracks is not null)
        {
            for (var i = 0; i < audioTracks.Count; i++)
            {
                trackIds.Add(audioTracks[i].TrackId);
                trackOption.AddItem(audioTracks[i].Name, i + 1);
                if (!string.IsNullOrWhiteSpace(existingBinding.AudioTrackId) &&
                    string.Equals(audioTracks[i].TrackId, existingBinding.AudioTrackId, StringComparison.Ordinal))
                {
                    selectedTrackIdx = i + 1;
                }
            }
        }
        trackOption.Selected = selectedTrackIdx;

        var modeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        modeOption.AddItem(Loc.T("sequencer_inspector.light_audio_mode_rms"), (int)AudioReactiveMode.RmsEnvelope);
        modeOption.AddItem(Loc.T("sequencer_inspector.light_audio_mode_peak"), (int)AudioReactiveMode.PeakAmplitude);
        modeOption.AddItem(Loc.T("sequencer_inspector.light_audio_mode_beat"), (int)AudioReactiveMode.BeatPulse);
        var modeIdx = modeOption.GetItemIndex((int)existingBinding.Mode);
        modeOption.Selected = modeIdx >= 0 ? modeIdx : 0;

        var deltaSpin = new SpinBox
        {
            MinValue = -100.0,
            MaxValue = 100.0,
            Step = deltaStep,
            Rounded = uniform.Type == ShaderUniformType.Int,
            AllowGreater = true,
            AllowLesser = true,
            Value = existingBinding.MaxOutput,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        var thresholdSpin = new SpinBox
        {
            MinValue = 0.0,
            MaxValue = 0.95,
            Step = 0.02,
            Value = existingBinding.Threshold,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        void CommitAudioBinding(bool allowMerge)
        {
            if (_suppressEvents)
                return;

            var tid = trackOption.Selected >= 0 && trackOption.Selected < trackIds.Count
                ? trackIds[trackOption.Selected]
                : string.Empty;
            var updated = existingBinding with
            {
                Enabled = true,
                AudioTrackId = tid,
                Mode = (AudioReactiveMode)modeOption.GetSelectedId(),
                MinOutput = 0f,
                MaxOutput = (float)deltaSpin.Value,
                Threshold = Math.Clamp((float)thresholdSpin.Value, 0f, 0.95f)
            };
            SetUniformAudioReactive(attachment.ShaderId, uniform.Name, updated, allowMerge);
        }

        trackOption.ItemSelected += _ => CommitAudioBinding(allowMerge: false);
        modeOption.ItemSelected += _ => CommitAudioBinding(allowMerge: false);
        deltaSpin.ValueChanged += _ => CommitAudioBinding(allowMerge: true);
        thresholdSpin.ValueChanged += _ => CommitAudioBinding(allowMerge: true);

        subBox.AddChild(MakeRow(Loc.T("sequencer_inspector.audio_reactive_track"), trackOption));
        subBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_audio_reactive_mode"), modeOption));
        subBox.AddChild(MakeRow(Loc.T("custom_shader.uniform_audio_boost"), deltaSpin));
        subBox.AddChild(MakeRow(Loc.T("sequencer_inspector.light_audio_reactive_threshold"), thresholdSpin));

        subMargin.AddChild(subBox);
        container.AddChild(subMargin);
        return container;
    }

    private static float ComputeDefaultAudioDelta(ParsedShaderUniform uniform)
    {
        if (uniform.Type == ShaderUniformType.Int)
            return 2f;
        if (uniform.Type == ShaderUniformType.Color)
            return 0.75f;
        if (uniform.RangeMin is float rMin && uniform.RangeMax is float rMax && rMax > rMin)
            return MathF.Round((rMax - rMin) * 0.25f, 4);
        return 0.5f;
    }

    private static float ComputeAudioDeltaStep(ParsedShaderUniform uniform)
    {
        if (uniform.Type == ShaderUniformType.Int)
            return 1f;
        if (uniform.RangeStep is float rs && rs > 0f)
            return rs;
        if (uniform.RangeMin is float rMin && uniform.RangeMax is float rMax && rMax > rMin)
            return MathF.Max(0.0005f, (rMax - rMin) / 100f);
        return 0.05f;
    }

    private void SetUniformAudioReactive(string shaderId, string uniformName, AudioReactiveBinding? binding, bool allowMerge = true)
    {
        if (_suppressEvents)
            return;

        UpdateAttachment(shaderId, cur =>
        {
            var dict = new Dictionary<string, AudioReactiveBinding>(
                cur.AudioReactiveUniforms ?? new Dictionary<string, AudioReactiveBinding>(),
                StringComparer.Ordinal);
            if (binding is null)
                dict.Remove(uniformName);
            else
                dict[uniformName] = binding;
            return cur with { AudioReactiveUniforms = dict };
        }, allowMerge);
    }

    private void SetUniformValue(string shaderId, string uniformName, ShaderUniformValue value, bool allowMerge = true)
    {
        if (_suppressEvents)
            return;

        UpdateAttachment(shaderId, cur =>
        {
            var dict = new Dictionary<string, ShaderUniformValue>(cur.UniformValues ?? new Dictionary<string, ShaderUniformValue>(), StringComparer.Ordinal)
            {
                [uniformName] = value
            };
            return cur with { UniformValues = dict };
        }, allowMerge);
    }

    private void UpdateAttachment(string shaderId, Func<CustomShaderAttachment, CustomShaderAttachment> mutator, bool allowMerge)
    {
        if (_suppressEvents || _project is null)
            return;

        var existing = _project.TryGetCustomShader(shaderId);
        if (existing is null)
            return;

        var updated = mutator(existing);
        _history.Execute(new UpdateCustomShaderCommand(_project, updated), allowMerge);
    }

    private void ClearCards()
    {
        foreach (var child in _cardsHost.GetChildren())
        {
            _cardsHost.RemoveChild(child);
            child.QueueFree();
        }
    }

    private static HBoxContainer MakeRow(string labelText, Control control)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var label = new Label
        {
            Text = labelText,
            CustomMinimumSize = new Vector2(72, 0),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 0.85f,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            TooltipText = labelText
        };
        control.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        control.SizeFlagsStretchRatio = 1.15f;
        row.AddChild(label);
        row.AddChild(control);
        return row;
    }

    private string BuildStructuralKey(IReadOnlyList<CustomShaderAttachment> attachments, IReadOnlyList<string> meshParts)
    {
        var audioTracksKey = _project is not null && _project.AudioTracks.Count > 0
            ? string.Join(",", _project.AudioTracks.Select(t => $"{t.TrackId}:{t.Name}"))
            : string.Empty;
        var parts = new List<string>(attachments.Count + 2)
        {
            $"{(int)_targetKind}|{_targetId}|{string.Join(",", meshParts)}|{audioTracksKey}"
        };
        for (var i = 0; i < attachments.Count; i++)
        {
            var a = attachments[i];
            var st = ResolveRuntimeOrParsedStatus(a);
            var activeArNames = a.AudioReactiveUniforms is { Count: > 0 }
                ? string.Join(",", a.AudioReactiveUniforms.Where(kv => kv.Value is { Enabled: true }).Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal))
                : string.Empty;
            parts.Add($"{a.ShaderId}:{a.Enabled}:{(int)a.PassMode}:{a.TargetMeshPart}:{a.DisplayName}:{st.IsCompiled}:{st.ErrorMessage}:{st.ParsedUniforms.Count}:{a.ShaderFilePath}:{a.InlineShaderCode?.Length ?? 0}:ar[{activeArNames}]");
        }

        return string.Join("|", parts);
    }

    private static string BuildUniformsKey(IReadOnlyList<CustomShaderAttachment> attachments)
    {
        var parts = new List<string>(attachments.Count);
        for (var i = 0; i < attachments.Count; i++)
            parts.Add($"{attachments[i].ShaderId}={attachments[i].ComputeUniformsFingerprint()}");
        return string.Join("|", parts);
    }
}
