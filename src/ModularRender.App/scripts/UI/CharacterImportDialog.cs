using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.App.Rigging;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;

namespace ModularRender.App.UI;

/// <summary>
/// Modal wizard for importing custom rigged 3D character models (<c>.glb</c>, <c>.gltf</c>, <c>.vrm</c>,
/// <c>.fbx</c>, and native MMD <c>.pmx</c>/<c>.pmd</c>) with live <see cref="RigBoneMapping"/> inspection,
/// an integrated Step 6.6 <see cref="VisualBoneRemapperPanel"/> for non-standard rigs,
/// user-defined <c>body_types</c>, scale configuration, and 1-click Save, Apply, or Spawn.
/// </summary>
public sealed partial class CharacterImportDialog : Window
{
    public sealed record ImportedCharacterSpec(
        string FilePath,
        string DisplayName,
        float Scale,
        IReadOnlyList<string> BodyTypes,
        string? FormatLabel = null,
        IReadOnlyDictionary<HumanoidBone, string>? BoneMappingOverrides = null);

    private enum ImportSubmitAction
    {
        ApplyToActive,
        SpawnNew,
        SaveToLibraryOnly
    }

    private readonly IGodotCharacterRigAdapter _rigAdapter;

    private readonly LineEdit _filePathEdit;
    private readonly LineEdit _displayNameEdit;
    private readonly SpinBox _scaleSpin;
    private readonly LineEdit _bodyTypesEdit;
    private readonly TabContainer _tabs;
    private readonly RichTextLabel _rigReportLabel;
    private readonly Button _openRemapperTabBtn;
    private readonly VisualBoneRemapperPanel _boneRemapperPanel;
    private readonly Button _doneBtn;
    private readonly Button _applyActiveBtn;
    private readonly Button _spawnNewBtn;
    private FileDialog? _fileDialog;

    private string? _inspectedPath;
    private RigBoneMapping? _lastMapping;
    private IReadOnlyDictionary<HumanoidBone, string>? _boneOverrides;

    public CharacterImportDialog(IGodotCharacterRigAdapter rigAdapter)
    {
        _rigAdapter = rigAdapter ?? throw new ArgumentNullException(nameof(rigAdapter));

        Title = Loc.T("char_import.title");
        Size = new Vector2I(840, 640);
        MinSize = new Vector2I(680, 500);
        Exclusive = true;
        Transient = true;
        Visible = false;
        CloseRequested += Hide;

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

        root.AddChild(new Label
        {
            Text = Loc.T("char_import.description"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        });

        var fileRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _filePathEdit = new LineEdit
        {
            PlaceholderText = Loc.T("char_import.file_placeholder"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            Editable = false
        };
        fileRow.AddChild(_filePathEdit);

        var browseBtn = new Button { Text = Loc.T("common.browse") };
        browseBtn.Pressed += OpenFileBrowser;
        fileRow.AddChild(browseBtn);
        root.AddChild(fileRow);

        var grid = new GridContainer
        {
            Columns = 2,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        grid.AddThemeConstantOverride("h_separation", 10);
        grid.AddThemeConstantOverride("v_separation", 6);
        root.AddChild(grid);

        grid.AddChild(new Label { Text = Loc.T("char_import.display_name") });
        _displayNameEdit = new LineEdit
        {
            PlaceholderText = Loc.T("char_import.display_name_placeholder"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        grid.AddChild(_displayNameEdit);

        grid.AddChild(new Label { Text = Loc.T("char_import.scale") });
        _scaleSpin = new SpinBox
        {
            MinValue = 0.05,
            MaxValue = 10.0,
            Step = 0.05,
            Value = 1.0,
            Format = "%s x",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        grid.AddChild(_scaleSpin);

        grid.AddChild(new Label { Text = Loc.T("char_import.body_types") });
        _bodyTypesEdit = new LineEdit
        {
            PlaceholderText = Loc.T("char_import.body_types_placeholder"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        grid.AddChild(_bodyTypesEdit);

        _tabs = new TabContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        root.AddChild(_tabs);

        // Tab 0: Rig Inspection Summary
        var inspectionTab = new VBoxContainer
        {
            Name = Loc.T("char_import.tab_inspection"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        inspectionTab.AddThemeConstantOverride("separation", 6);
        _tabs.AddChild(inspectionTab);

        var inspectHeader = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        inspectHeader.AddChild(new Label
        {
            Text = Loc.T("char_import.rig_inspection"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });
        _openRemapperTabBtn = new Button
        {
            Text = Loc.T("bone_remap.open_tab_btn"),
            Disabled = true
        };
        _openRemapperTabBtn.Pressed += () => _tabs.CurrentTab = 1;
        inspectHeader.AddChild(_openRemapperTabBtn);
        inspectionTab.AddChild(inspectHeader);

        _rigReportLabel = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = false,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            Text = Loc.T("char_import.rig_prompt")
        };
        inspectionTab.AddChild(_rigReportLabel);

        // Tab 1: Visual Bone Remapper
        _boneRemapperPanel = new VisualBoneRemapperPanel
        {
            Name = Loc.T("char_import.tab_bone_remap")
        };
        _boneRemapperPanel.MappingChanged += (effectiveMapping, overrides) =>
        {
            _lastMapping = effectiveMapping;
            _boneOverrides = overrides;
            UpdateRigReportText(effectiveMapping, overrides);
        };
        _tabs.AddChild(_boneRemapperPanel);

        var buttonsRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        buttonsRow.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });

        _doneBtn = new Button
        {
            Text = Loc.T("char_import.done"),
            TooltipText = Loc.T("char_import.done_tooltip"),
            Disabled = true
        };
        _doneBtn.Pressed += () => SubmitImport(ImportSubmitAction.SaveToLibraryOnly);
        buttonsRow.AddChild(_doneBtn);

        _applyActiveBtn = new Button
        {
            Text = Loc.T("char_import.apply_active"),
            Disabled = true
        };
        _applyActiveBtn.Pressed += () => SubmitImport(ImportSubmitAction.ApplyToActive);
        buttonsRow.AddChild(_applyActiveBtn);

        _spawnNewBtn = new Button
        {
            Text = Loc.T("char_import.spawn_new"),
            Disabled = true
        };
        _spawnNewBtn.Pressed += () => SubmitImport(ImportSubmitAction.SpawnNew);
        buttonsRow.AddChild(_spawnNewBtn);

        var cancelBtn = new Button { Text = Loc.T("common.cancel") };
        cancelBtn.Pressed += Hide;
        buttonsRow.AddChild(cancelBtn);
        root.AddChild(buttonsRow);
    }

    public event Action<ImportedCharacterSpec>? ImportToLibraryRequested;
    public event Action<ImportedCharacterSpec>? ApplyToActiveRequested;
    public event Action<ImportedCharacterSpec>? SpawnNewCharacterRequested;

    public void OpenDialog()
    {
        PopupCentered();
        if (string.IsNullOrWhiteSpace(_inspectedPath))
            OpenFileBrowser();
    }

    private void OpenFileBrowser()
    {
        if (_fileDialog is null)
        {
            _fileDialog = new FileDialog
            {
                Title = Loc.T("char_import.picker_title"),
                FileMode = FileDialog.FileModeEnum.OpenFile,
                Access = FileDialog.AccessEnum.Filesystem,
                UseNativeDialog = !string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase),
                Exclusive = true,
                Transient = true,
                Filters =
                [
                    "*.glb, *.gltf, *.vrm, *.fbx, *.pmx, *.pmd, *.dae ; All Rigged Characters (glTF / VRM / FBX / MMD / COLLADA)",
                    "*.pmx, *.pmd ; MMD Character Models (.pmx / .pmd)",
                    "*.dae ; COLLADA 1.4.1 Characters (.dae)",
                    "*.vrm ; VRM Avatars (.vrm)",
                    "*.fbx ; Autodesk FBX Characters (.fbx)",
                    "*.glb, *.gltf ; glTF 2.0 Characters (.glb / .gltf)"
                ],
                Size = new Vector2I(780, 520)
            };
            _fileDialog.FileSelected += path => InspectSelectedFile(path, initialOverrides: null);
            AddChild(_fileDialog);
        }

        _fileDialog.PopupCentered();
    }

    private void InspectSelectedFile(
        string path,
        IReadOnlyDictionary<HumanoidBone, string>? initialOverrides)
    {
        _inspectedPath = null;
        _lastMapping = null;
        _boneOverrides = null;
        _doneBtn.Disabled = true;
        _applyActiveBtn.Disabled = true;
        _spawnNewBtn.Disabled = true;
        _openRemapperTabBtn.Disabled = true;
        _boneRemapperPanel.ClearRig();

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            _rigReportLabel.Text = Loc.T("char_import.file_missing");
            return;
        }

        var fullPath = Path.GetFullPath(path);
        _filePathEdit.Text = fullPath;

        var defaultName = Path.GetFileNameWithoutExtension(fullPath);
        if (string.IsNullOrWhiteSpace(defaultName))
            defaultName = Loc.T("char_import.default_name");
        _displayNameEdit.Text = defaultName;

        try
        {
            var autoMapping = _rigAdapter.InspectRig(fullPath, boneMappingOverrides: null);
            var effectiveMapping = initialOverrides is { Count: > 0 }
                ? _rigAdapter.InspectRig(fullPath, initialOverrides)
                : autoMapping;

            _inspectedPath = fullPath;
            _lastMapping = effectiveMapping;
            _boneOverrides = initialOverrides;
            _doneBtn.Disabled = false;
            _applyActiveBtn.Disabled = false;
            _spawnNewBtn.Disabled = false;
            _openRemapperTabBtn.Disabled = false;

            if (effectiveMapping.IsValidHumanoid && string.IsNullOrWhiteSpace(_bodyTypesEdit.Text))
                _bodyTypesEdit.Text = "humanoid";

            _boneRemapperPanel.LoadRig(
                autoMapping,
                initialOverrides,
                overrides => _rigAdapter.InspectRig(fullPath, overrides));

            UpdateRigReportText(effectiveMapping, initialOverrides);
        }
        catch (Exception ex)
        {
            _rigReportLabel.Text = Loc.Format("char_import.inspect_failed", ex.Message);
        }
    }

    private void UpdateRigReportText(
        RigBoneMapping mapping,
        IReadOnlyDictionary<HumanoidBone, string>? overrides)
    {
        var fingerCount = mapping.MappedBones.Keys.Count(b => b >= HumanoidBone.LeftThumbMetacarpal);
        var toeCount = (mapping.MappedBones.ContainsKey(HumanoidBone.LeftToes) ? 1 : 0) +
                       (mapping.MappedBones.ContainsKey(HumanoidBone.RightToes) ? 1 : 0);

        var statusColor = mapping.IsValidHumanoid ? "#6de89c" : "#f5c451";
        var statusHeader = mapping.IsValidHumanoid
            ? Loc.T("char_import.valid_humanoid")
            : Loc.T("char_import.partial_rig");

        var lines = new List<string>
        {
            $"[b][color={statusColor}]{statusHeader}[/color][/b]",
            Loc.Format("char_import.rig_summary", mapping.FormatName, mapping.AllSkeletonBones.Count, mapping.MappedBones.Count, fingerCount, toeCount)
        };

        if (overrides is { Count: > 0 })
        {
            lines.Add(Loc.Format("bone_remap.overrides_active_line", overrides.Count));
        }

        if (!string.IsNullOrWhiteSpace(mapping.VrmVersionLabel))
        {
            var isMmd = mapping.VrmVersionLabel.StartsWith("MMD", StringComparison.OrdinalIgnoreCase);
            var authorSuffix = !string.IsNullOrWhiteSpace(mapping.ModelAuthor)
                ? Loc.Format("char_import.author_suffix", mapping.ModelAuthor)
                : string.Empty;
            var morphLabel = isMmd ? Loc.T("char_import.morphs_mmd") : Loc.T("char_import.morphs_vrm");
            var matLabel = isMmd ? Loc.T("char_import.materials_mmd") : Loc.T("char_import.materials_vrm");
            lines.Add(Loc.Format(
                "char_import.features_line",
                mapping.VrmVersionLabel,
                morphLabel,
                mapping.ExpressionPresetCount,
                matLabel,
                mapping.MToonMaterialCount,
                mapping.SpringChainCount,
                mapping.SpringColliderCount,
                authorSuffix));
        }

        if (mapping.UnmappedRequiredBones.Count > 0)
        {
            lines.Add(Loc.Format("char_import.unmapped_bones", string.Join(", ", mapping.UnmappedRequiredBones)));
            lines.Add(Loc.T("char_import.non_humanoid_note"));
        }
        else
        {
            lines.Add(Loc.T("char_import.ready_note"));
        }

        _rigReportLabel.Text = string.Join("\n", lines);
    }

    private void SubmitImport(ImportSubmitAction action)
    {
        if (string.IsNullOrWhiteSpace(_inspectedPath) || _lastMapping is null)
            return;

        var name = string.IsNullOrWhiteSpace(_displayNameEdit.Text)
            ? Path.GetFileNameWithoutExtension(_inspectedPath)
            : _displayNameEdit.Text.Trim();
        var scale = Math.Clamp((float)_scaleSpin.Value, 0.05f, 10.0f);
        var bodyTypes = BodyTypeCompatibility.ParseCsv(_bodyTypesEdit.Text);
        var formatLabel = !string.IsNullOrWhiteSpace(_lastMapping.VrmVersionLabel)
            ? _lastMapping.VrmVersionLabel
            : _lastMapping.FormatName;
        var overrides = _boneRemapperPanel.GetNormalizedOverrides();

        var spec = new ImportedCharacterSpec(_inspectedPath, name, scale, bodyTypes, formatLabel, overrides);
        Hide();

        switch (action)
        {
            case ImportSubmitAction.SaveToLibraryOnly:
                ImportToLibraryRequested?.Invoke(spec);
                break;
            case ImportSubmitAction.SpawnNew:
                SpawnNewCharacterRequested?.Invoke(spec);
                break;
            default:
                ApplyToActiveRequested?.Invoke(spec);
                break;
        }
    }
}
