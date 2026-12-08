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
/// and native MMD <c>.pmx</c>/<c>.pmd</c>) with live <see cref="RigBoneMapping"/> inspection
/// (including 30-bone fingers, toes, VRM metadata, MMD physics/morphs, and Japanese MMD bone names),
/// user-defined <c>body_types</c>, scale configuration, and 1-click Apply or Spawn.
/// </summary>
public sealed partial class CharacterImportDialog : Window
{
    public sealed record ImportedCharacterSpec(
        string FilePath,
        string DisplayName,
        float Scale,
        IReadOnlyList<string> BodyTypes,
        string? FormatLabel = null);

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
    private readonly RichTextLabel _rigReportLabel;
    private readonly Button _doneBtn;
    private readonly Button _applyActiveBtn;
    private readonly Button _spawnNewBtn;
    private FileDialog? _fileDialog;

    private string? _inspectedPath;
    private RigBoneMapping? _lastMapping;

    public CharacterImportDialog(IGodotCharacterRigAdapter rigAdapter)
    {
        _rigAdapter = rigAdapter ?? throw new ArgumentNullException(nameof(rigAdapter));

        Title = "Import Character Model (.glb / .gltf / .vrm / .pmx / .pmd)";
        Size = new Vector2I(600, 440);
        MinSize = new Vector2I(520, 380);
        Exclusive = false;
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
            Text = "Import rigged glTF 2.0 (.glb / .gltf), VRM 0.x/1.0 (.vrm), or native MMD (.pmx / .pmd) characters directly — zero external tools required. Supports Godot, Mixamo, Rigify, VRM, and Japanese/English MMD rigs, SpringBone physics, and morphs.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = WorkspaceThemeManager.CurrentPalette.TextSecondary
        });

        var fileRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _filePathEdit = new LineEdit
        {
            PlaceholderText = "Select a .glb, .gltf, .vrm, .pmx, or .pmd character file...",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            Editable = false
        };
        fileRow.AddChild(_filePathEdit);

        var browseBtn = new Button { Text = "Browse..." };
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

        grid.AddChild(new Label { Text = "Display Name" });
        _displayNameEdit = new LineEdit
        {
            PlaceholderText = "Character Name",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        grid.AddChild(_displayNameEdit);

        grid.AddChild(new Label { Text = "Scale" });
        _scaleSpin = new SpinBox
        {
            MinValue = 0.05,
            MaxValue = 10.0,
            Step = 0.05,
            Value = 1.0,
            Suffix = "x",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        grid.AddChild(_scaleSpin);

        grid.AddChild(new Label { Text = "Body Types / Races" });
        _bodyTypesEdit = new LineEdit
        {
            PlaceholderText = "Optional (csv): humanoid, bird, dog, cat...",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        grid.AddChild(_bodyTypesEdit);

        root.AddChild(new Label
        {
            Text = "Rig & Skeleton Inspection",
            Modulate = WorkspaceThemeManager.CurrentPalette.AccentHover
        });

        _rigReportLabel = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = false,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            Text = "Choose a character file to inspect its skeleton and canonical bone mapping."
        };
        root.AddChild(_rigReportLabel);

        var buttonsRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        buttonsRow.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });

        _doneBtn = new Button
        {
            Text = "Done",
            TooltipText = "Save this character to your Asset Browser library without spawning or replacing an active character",
            Disabled = true
        };
        _doneBtn.Pressed += () => SubmitImport(ImportSubmitAction.SaveToLibraryOnly);
        buttonsRow.AddChild(_doneBtn);

        _applyActiveBtn = new Button
        {
            Text = "Apply to Active Character",
            Disabled = true
        };
        _applyActiveBtn.Pressed += () => SubmitImport(ImportSubmitAction.ApplyToActive);
        buttonsRow.AddChild(_applyActiveBtn);

        _spawnNewBtn = new Button
        {
            Text = "Spawn New Character",
            Disabled = true
        };
        _spawnNewBtn.Pressed += () => SubmitImport(ImportSubmitAction.SpawnNew);
        buttonsRow.AddChild(_spawnNewBtn);

        var cancelBtn = new Button { Text = "Cancel" };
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
                Title = "Select Rigged Character Model (.glb / .gltf / .vrm / .fbx / .pmx / .pmd)",
                FileMode = FileDialog.FileModeEnum.OpenFile,
                Access = FileDialog.AccessEnum.Filesystem,
                UseNativeDialog = !string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase),
                Filters =
                [
                    "*.glb, *.gltf, *.vrm, *.fbx, *.pmx, *.pmd ; All Rigged Characters (glTF / VRM / FBX / MMD)",
                    "*.pmx, *.pmd ; MMD Character Models (.pmx / .pmd)",
                    "*.vrm ; VRM Avatars (.vrm)",
                    "*.fbx ; Autodesk FBX Characters (.fbx)",
                    "*.glb, *.gltf ; glTF 2.0 Characters (.glb / .gltf)"
                ],
                Size = new Vector2I(780, 520)
            };
            _fileDialog.FileSelected += InspectSelectedFile;
            AddChild(_fileDialog);
        }

        _fileDialog.PopupCentered();
    }

    private void InspectSelectedFile(string path)
    {
        _inspectedPath = null;
        _lastMapping = null;
        _doneBtn.Disabled = true;
        _applyActiveBtn.Disabled = true;
        _spawnNewBtn.Disabled = true;

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            _rigReportLabel.Text = "[color=#f26b6b]File does not exist.[/color]";
            return;
        }

        var fullPath = Path.GetFullPath(path);
        _filePathEdit.Text = fullPath;

        var defaultName = Path.GetFileNameWithoutExtension(fullPath);
        if (string.IsNullOrWhiteSpace(defaultName))
            defaultName = "Imported Character";
        _displayNameEdit.Text = defaultName;

        try
        {
            var mapping = _rigAdapter.InspectRig(fullPath);
            _inspectedPath = fullPath;
            _lastMapping = mapping;
            _doneBtn.Disabled = false;
            _applyActiveBtn.Disabled = false;
            _spawnNewBtn.Disabled = false;

            if (mapping.IsValidHumanoid && string.IsNullOrWhiteSpace(_bodyTypesEdit.Text))
                _bodyTypesEdit.Text = "humanoid";

            var fingerCount = mapping.MappedBones.Keys.Count(b => b >= HumanoidBone.LeftThumbMetacarpal);
            var toeCount = (mapping.MappedBones.ContainsKey(HumanoidBone.LeftToes) ? 1 : 0) +
                           (mapping.MappedBones.ContainsKey(HumanoidBone.RightToes) ? 1 : 0);

            var statusColor = mapping.IsValidHumanoid ? "#6de89c" : "#f5c451";
            var statusHeader = mapping.IsValidHumanoid
                ? "Valid Humanoid Rig Detected"
                : "Partial / Non-Humanoid Rig (Still Importable)";

            var lines = new List<string>
            {
                $"[b][color={statusColor}]{statusHeader}[/color][/b]",
                $"Format: [b]{mapping.FormatName}[/b]  |  Skeleton Bones: [b]{mapping.AllSkeletonBones.Count}[/b]  |  Canonical Mapped: [b]{mapping.MappedBones.Count}[/b]  |  Fingers: [b]{fingerCount}/30[/b]  |  Toes: [b]{toeCount}/2[/b]"
            };

            if (!string.IsNullOrWhiteSpace(mapping.VrmVersionLabel))
            {
                var isMmd = mapping.VrmVersionLabel.StartsWith("MMD", StringComparison.OrdinalIgnoreCase);
                var authorSuffix = !string.IsNullOrWhiteSpace(mapping.ModelAuthor)
                    ? $"  |  Author: [b]{mapping.ModelAuthor}[/b]"
                    : string.Empty;
                var morphLabel = isMmd ? "Vertex Morphs" : "Expressions";
                var matLabel = isMmd ? "Materials" : "MToon Materials";
                lines.Add(
                    $"[color=#7fd8ff]{mapping.VrmVersionLabel} Features:[/color] " +
                    $"{morphLabel}: [b]{mapping.ExpressionPresetCount}[/b]  |  " +
                    $"{matLabel}: [b]{mapping.MToonMaterialCount}[/b]  |  " +
                    $"SpringBone: [b]{mapping.SpringChainCount} chain(s), {mapping.SpringColliderCount} collider(s)[/b]{authorSuffix}");
            }

            if (mapping.UnmappedRequiredBones.Count > 0)
            {
                lines.Add($"[color=#f5c451]Unmapped Core Humanoid Bones:[/color] {string.Join(", ", mapping.UnmappedRequiredBones)}");
                lines.Add("[color=#9fb0c2]Note: Non-humanoid rigs (e.g., birds, dogs, custom creatures) can still be imported; extra bones animate via direct name + rest-pose delta retargeting.[/color]");
            }
            else
            {
                lines.Add("[color=#9fb0c2]Ready for automatic cross-rig retargeting, mirroring, Contact IK, and .mrender project bundling.[/color]");
            }

            _rigReportLabel.Text = string.Join("\n", lines);
        }
        catch (Exception ex)
        {
            _rigReportLabel.Text = $"[color=#f26b6b]Failed to inspect character rig:[/color]\n{ex.Message}";
        }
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

        var spec = new ImportedCharacterSpec(_inspectedPath, name, scale, bodyTypes, formatLabel);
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
