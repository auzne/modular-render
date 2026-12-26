using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using ModularRender.App.Rigging;
using ModularRender.Core.Abstractions;

namespace ModularRender.App.UI;

/// <summary>
/// Standalone modal dialog wrapping <see cref="VisualBoneRemapperPanel"/> for remapping bones on
/// existing scene character tracks (from Character Inspector) or library characters (from Asset Browser).
/// </summary>
public sealed partial class BoneRemapperDialog : Window
{
    private readonly IGodotCharacterRigAdapter _rigAdapter;
    private readonly Label _subtitleLabel;
    private readonly VisualBoneRemapperPanel _remapperPanel;
    private readonly Button _applyBtn;

    private Action<IReadOnlyDictionary<HumanoidBone, string>?>? _onApply;

    public BoneRemapperDialog(IGodotCharacterRigAdapter rigAdapter)
    {
        _rigAdapter = rigAdapter ?? throw new ArgumentNullException(nameof(rigAdapter));

        Title = Loc.T("bone_remap.dialog_title");
        Size = new Vector2I(920, 680);
        MinSize = new Vector2I(740, 520);
        Exclusive = true;
        Transient = true;
        Visible = false;
        CloseRequested += Hide;
        DialogEscapeHelper.Attach(this);

        var margin = new MarginContainer();
        margin.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 14);
        margin.AddThemeConstantOverride("margin_right", 14);
        margin.AddThemeConstantOverride("margin_top", 12);
        margin.AddThemeConstantOverride("margin_bottom", 12);
        AddChild(margin);

        var root = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        root.AddThemeConstantOverride("separation", 8);
        margin.AddChild(root);

        _subtitleLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        root.AddChild(_subtitleLabel);

        _remapperPanel = new VisualBoneRemapperPanel();
        root.AddChild(_remapperPanel);

        var buttonsRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        buttonsRow.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });

        _applyBtn = new Button { Text = Loc.T("bone_remap.apply_btn") };
        _applyBtn.Pressed += () =>
        {
            var cb = _onApply;
            _onApply = null;
            var overrides = _remapperPanel.GetNormalizedOverrides();
            Hide();
            cb?.Invoke(overrides);
        };
        buttonsRow.AddChild(_applyBtn);

        var cancelBtn = new Button { Text = Loc.T("common.cancel") };
        cancelBtn.Pressed += Hide;
        buttonsRow.AddChild(cancelBtn);
        root.AddChild(buttonsRow);
    }

    public bool OpenForModel(
        string displayName,
        string modelFilePath,
        IReadOnlyDictionary<HumanoidBone, string>? existingOverrides,
        Action<IReadOnlyDictionary<HumanoidBone, string>?> onApply,
        out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(modelFilePath) || !File.Exists(modelFilePath))
        {
            error = Loc.Format("bone_remap.model_missing", modelFilePath);
            return false;
        }

        try
        {
            var fullPath = Path.GetFullPath(modelFilePath);
            var autoMapping = _rigAdapter.InspectRig(fullPath, boneMappingOverrides: null);
            _subtitleLabel.Text = Loc.Format("bone_remap.dialog_subtitle", displayName, Path.GetFileName(fullPath), autoMapping.FormatName);
            _onApply = onApply;
            _remapperPanel.LoadRig(
                autoMapping,
                existingOverrides,
                overrides => _rigAdapter.InspectRig(fullPath, overrides));
            PopupCentered();
            return true;
        }
        catch (Exception ex)
        {
            error = Loc.Format("char_import.inspect_failed", ex.Message);
            return false;
        }
    }
}
