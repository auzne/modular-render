using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.Core.Packaging;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Modal dialog for capturing reusable Scene Layout bundles, Camera Shot Presets,
/// and Character Pose Presets from the active <see cref="SceneProject"/> directly into
/// the Asset Browser (and optionally exporting them as portable <c>.mrprefab.json</c> files).
/// </summary>
public sealed partial class SaveScenePrefabDialog : Window
{
    private readonly Func<CameraKeyframe>? _captureViewportCamera;
    private readonly Func<bool> _useNativeFileDialogs;
    private readonly bool _isHeadless;

    private readonly OptionButton _kindOption;
    private readonly LineEdit _nameEdit;
    private readonly LineEdit _categoryEdit;
    private readonly LineEdit _descriptionEdit;
    private readonly LineEdit _tagsEdit;

    // Scene Layout controls
    private readonly VBoxContainer _layoutBox;
    private readonly CheckBox _incEnvCheck;
    private readonly CheckBox _incLightsCheck;
    private readonly CheckBox _incCameraCheck;
    private readonly CheckBox _incPropsCheck;
    private readonly CheckBox _incSceneriesCheck;
    private readonly CheckBox _incEnvShadersCheck;

    // Shot Preset controls
    private readonly VBoxContainer _shotBox;
    private readonly OptionButton _shotSourceOption;
    private readonly CheckBox _shotIncludeEnvCueCheck;
    private readonly CheckBox _shotIncludeLightsCheck;
    private readonly List<string?> _shotSourceIds = [];

    // Character Pose controls
    private readonly VBoxContainer _poseBox;
    private readonly OptionButton _poseCharOption;
    private readonly CheckBox _poseIncludeGraphCheck;
    private readonly CheckBox _poseIncludeExprCheck;
    private readonly CheckBox _poseIncludeTransformCheck;
    private readonly CheckBox _poseIncludeHiddenPartsCheck;
    private readonly CheckBox _poseIncludePhysicsCheck;
    private readonly Label _poseNoCharsLabel;
    private readonly List<string> _poseCharTrackIds = [];

    private readonly Label _validationLabel;
    private readonly Button _saveAndExportBtn;
    private readonly Button _saveBtn;
    private FileDialog? _exportFileDialog;

    private SceneProject? _project;
    private ScenePrefabDocument? _pendingExportDoc;
    private bool _suppressEvents;

    public SaveScenePrefabDialog(
        Func<CameraKeyframe>? captureViewportCamera,
        Func<bool>? useNativeFileDialogs = null)
    {
        _captureViewportCamera = captureViewportCamera;
        _useNativeFileDialogs = useNativeFileDialogs ?? (() => true);
        _isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);

        Title = Loc.T("prefabs.save_dialog_title");
        Size = new Vector2I(620, 600);
        MinSize = new Vector2I(520, 460);
        Exclusive = true;
        Transient = true;
        Visible = false;
        CloseRequested += Hide;

        var margin = new MarginContainer();
        margin.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 16);
        margin.AddThemeConstantOverride("margin_right", 16);
        margin.AddThemeConstantOverride("margin_top", 14);
        margin.AddThemeConstantOverride("margin_bottom", 14);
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
            Text = Loc.T("prefabs.save_dialog_subtitle"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        });

        var scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            FollowFocus = false,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        root.AddChild(scroll);

        var form = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        form.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(form);

        _kindOption = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _kindOption.AddItem(Loc.T("prefabs.kind_layout"), (int)ScenePrefabKind.SceneLayout);
        _kindOption.AddItem(Loc.T("prefabs.kind_shot"), (int)ScenePrefabKind.ShotPreset);
        _kindOption.AddItem(Loc.T("prefabs.kind_pose"), (int)ScenePrefabKind.CharacterPosePreset);
        _kindOption.ItemSelected += _ =>
        {
            if (_suppressEvents)
                return;
            UpdateKindVisibility();
            ApplyDefaultNameAndCategory();
            ValidateForm();
        };
        form.AddChild(MakeRow(Loc.T("prefabs.field_kind"), _kindOption));

        _nameEdit = new LineEdit
        {
            PlaceholderText = Loc.T("prefabs.field_name_placeholder"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _nameEdit.TextChanged += _ => ValidateForm();
        form.AddChild(MakeRow(Loc.T("prefabs.field_name"), _nameEdit));

        _categoryEdit = new LineEdit
        {
            PlaceholderText = Loc.T("prefabs.field_category_placeholder"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        form.AddChild(MakeRow(Loc.T("prefabs.field_category"), _categoryEdit));

        _descriptionEdit = new LineEdit
        {
            PlaceholderText = Loc.T("prefabs.field_desc_placeholder"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        form.AddChild(MakeRow(Loc.T("prefabs.field_desc"), _descriptionEdit));

        _tagsEdit = new LineEdit
        {
            PlaceholderText = Loc.T("prefabs.field_tags_placeholder"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        form.AddChild(MakeRow(Loc.T("prefabs.field_tags"), _tagsEdit));

        form.AddChild(new HSeparator());

        // --- Scene Layout section ---
        _layoutBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _layoutBox.AddThemeConstantOverride("separation", 4);
        _layoutBox.AddChild(new Label { Text = Loc.T("prefabs.layout_contents_header") });

        _incEnvCheck = new CheckBox { ButtonPressed = true };
        _incLightsCheck = new CheckBox { ButtonPressed = true };
        _incCameraCheck = new CheckBox { ButtonPressed = true };
        _incPropsCheck = new CheckBox { ButtonPressed = true };
        _incSceneriesCheck = new CheckBox { ButtonPressed = true };
        _incEnvShadersCheck = new CheckBox { ButtonPressed = true };

        foreach (var cb in new[] { _incEnvCheck, _incLightsCheck, _incCameraCheck, _incPropsCheck, _incSceneriesCheck, _incEnvShadersCheck })
        {
            cb.Toggled += _ => ValidateForm();
            _layoutBox.AddChild(cb);
        }

        form.AddChild(_layoutBox);

        // --- Shot Preset section ---
        _shotBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Visible = false };
        _shotBox.AddThemeConstantOverride("separation", 5);
        _shotBox.AddChild(new Label { Text = Loc.T("prefabs.shot_contents_header") });

        _shotSourceOption = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _shotSourceOption.ItemSelected += _ => ValidateForm();
        _shotBox.AddChild(MakeRow(Loc.T("prefabs.shot_source_label"), _shotSourceOption));

        _shotIncludeEnvCueCheck = new CheckBox { Text = Loc.T("prefabs.shot_include_env_cue"), ButtonPressed = false };
        _shotIncludeLightsCheck = new CheckBox { Text = Loc.T("prefabs.shot_include_lights"), ButtonPressed = false };
        _shotBox.AddChild(_shotIncludeEnvCueCheck);
        _shotBox.AddChild(_shotIncludeLightsCheck);
        form.AddChild(_shotBox);

        // --- Character Pose section ---
        _poseBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Visible = false };
        _poseBox.AddThemeConstantOverride("separation", 4);
        _poseBox.AddChild(new Label { Text = Loc.T("prefabs.pose_contents_header") });

        _poseCharOption = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _poseCharOption.ItemSelected += _ => ValidateForm();
        _poseBox.AddChild(MakeRow(Loc.T("prefabs.pose_actor_label"), _poseCharOption));

        _poseNoCharsLabel = new Label
        {
            Text = Loc.T("prefabs.pose_no_characters"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Visible = false,
            ThemeTypeVariation = WorkspaceThemeVariations.WarningLabel
        };
        _poseBox.AddChild(_poseNoCharsLabel);

        _poseIncludeGraphCheck = new CheckBox { Text = Loc.T("prefabs.pose_include_graph"), ButtonPressed = true };
        _poseIncludeExprCheck = new CheckBox { Text = Loc.T("prefabs.pose_include_expr"), ButtonPressed = true };
        _poseIncludeTransformCheck = new CheckBox { Text = Loc.T("prefabs.pose_include_transform"), ButtonPressed = false };
        _poseIncludeHiddenPartsCheck = new CheckBox { Text = Loc.T("prefabs.pose_include_hidden_parts"), ButtonPressed = false };
        _poseIncludePhysicsCheck = new CheckBox { Text = Loc.T("prefabs.pose_include_physics"), ButtonPressed = false };

        foreach (var cb in new[] { _poseIncludeGraphCheck, _poseIncludeExprCheck, _poseIncludeTransformCheck, _poseIncludeHiddenPartsCheck, _poseIncludePhysicsCheck })
        {
            cb.Toggled += _ => ValidateForm();
            _poseBox.AddChild(cb);
        }

        form.AddChild(_poseBox);

        _validationLabel = new Label
        {
            Visible = false,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.WarningLabel
        };
        root.AddChild(_validationLabel);

        var footer = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        footer.AddThemeConstantOverride("separation", 6);
        root.AddChild(footer);

        _saveAndExportBtn = new Button
        {
            Text = Loc.T("prefabs.save_and_export_btn"),
            TooltipText = Loc.T("prefabs.save_and_export_tooltip")
        };
        _saveAndExportBtn.Pressed += OnSaveAndExportPressed;
        footer.AddChild(_saveAndExportBtn);

        footer.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });

        _saveBtn = new Button { Text = Loc.T("prefabs.save_to_browser_btn") };
        _saveBtn.Pressed += OnSavePressed;
        footer.AddChild(_saveBtn);

        var cancelBtn = new Button { Text = Loc.T("common.cancel") };
        cancelBtn.Pressed += Hide;
        footer.AddChild(cancelBtn);
    }

    public event Action<ScenePrefabDocument>? PrefabSavedToLibrary;
    public event Action<ScenePrefabDocument, string>? PrefabExportedToFile;

    public void OpenForProject(
        SceneProject project,
        ScenePrefabKind initialKind = ScenePrefabKind.SceneLayout,
        string? preferredShotId = null,
        string? preferredCharacterTrackId = null)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _suppressEvents = true;
        try
        {
            _kindOption.Selected = Math.Clamp((int)initialKind, 0, 2);

            // Populate layout checkboxes with live project counts
            var lookName = LookbookPresetCatalog.Get(project.EnvironmentTrack.DefaultPreset).DisplayName;
            _incEnvCheck.Text = Loc.Format("prefabs.layout_include_env", lookName);
            _incEnvCheck.ButtonPressed = true;

            _incLightsCheck.Text = Loc.Format("prefabs.layout_include_lights", project.Lights.Count);
            _incLightsCheck.ButtonPressed = project.Lights.Count > 0;

            _incCameraCheck.Text = Loc.Format("prefabs.layout_include_camera", project.CameraTrack.Shots.Count);
            _incCameraCheck.ButtonPressed = project.CameraTrack.Shots.Count > 0;

            _incPropsCheck.Text = Loc.Format("prefabs.layout_include_props", project.Props.Count);
            _incPropsCheck.ButtonPressed = project.Props.Count > 0;

            _incSceneriesCheck.Text = Loc.Format("prefabs.layout_include_sceneries", project.Sceneries.Count);
            _incSceneriesCheck.ButtonPressed = project.Sceneries.Count > 0;

            var envShaderCount = project.GetCustomShadersForTarget(CustomShaderTargetKind.Environment, null).Count;
            _incEnvShadersCheck.Text = Loc.Format("prefabs.layout_include_shaders", envShaderCount);
            _incEnvShadersCheck.ButtonPressed = envShaderCount > 0;

            // Populate shot sources
            _shotSourceOption.Clear();
            _shotSourceIds.Clear();
            var selectedShotIdx = 0;
            foreach (var shot in project.CameraTrack.Shots)
            {
                var idx = _shotSourceIds.Count;
                _shotSourceOption.AddItem($"{shot.EffectiveLabel} ({shot.StartTime:0.0}s–{shot.EndTime:0.0}s)", idx);
                _shotSourceIds.Add(shot.ShotId);
                if (!string.IsNullOrWhiteSpace(preferredShotId) &&
                    string.Equals(shot.ShotId, preferredShotId, StringComparison.Ordinal))
                {
                    selectedShotIdx = idx;
                }
            }

            var viewportCamIdx = _shotSourceIds.Count;
            _shotSourceOption.AddItem(Loc.T("prefabs.shot_source_viewport"), viewportCamIdx);
            _shotSourceIds.Add(null);
            _shotSourceOption.Selected = project.CameraTrack.Shots.Count > 0 ? selectedShotIdx : viewportCamIdx;

            _shotIncludeEnvCueCheck.ButtonPressed = false;
            _shotIncludeLightsCheck.Text = Loc.Format("prefabs.shot_include_lights_count", project.Lights.Count);
            _shotIncludeLightsCheck.ButtonPressed = false;
            _shotIncludeLightsCheck.Disabled = project.Lights.Count == 0;

            // Populate character tracks
            _poseCharOption.Clear();
            _poseCharTrackIds.Clear();
            var selectedCharIdx = 0;
            foreach (var track in project.CharacterTracks)
            {
                var idx = _poseCharTrackIds.Count;
                _poseCharOption.AddItem(track.DisplayName, idx);
                _poseCharTrackIds.Add(track.TrackId);
                if (!string.IsNullOrWhiteSpace(preferredCharacterTrackId) &&
                    string.Equals(track.TrackId, preferredCharacterTrackId, StringComparison.Ordinal))
                {
                    selectedCharIdx = idx;
                }
            }

            if (_poseCharTrackIds.Count > 0)
            {
                _poseCharOption.Selected = selectedCharIdx;
                _poseCharOption.Disabled = false;
                _poseNoCharsLabel.Visible = false;
            }
            else
            {
                _poseCharOption.Disabled = true;
                _poseNoCharsLabel.Visible = true;
            }

            _poseIncludeGraphCheck.ButtonPressed = true;
            _poseIncludeExprCheck.ButtonPressed = true;
            _poseIncludeTransformCheck.ButtonPressed = false;
            _poseIncludeHiddenPartsCheck.ButtonPressed = false;
            _poseIncludePhysicsCheck.ButtonPressed = false;

            _descriptionEdit.Text = string.Empty;
            _tagsEdit.Text = string.Empty;

            UpdateKindVisibility();
            ApplyDefaultNameAndCategory();
        }
        finally
        {
            _suppressEvents = false;
        }

        ValidateForm();
        PopupCentered();
        _nameEdit.GrabFocus();
        _nameEdit.SelectAll();
    }

    private ScenePrefabKind SelectedKind => (ScenePrefabKind)Math.Clamp(_kindOption.Selected, 0, 2);

    private void UpdateKindVisibility()
    {
        var kind = SelectedKind;
        _layoutBox.Visible = kind == ScenePrefabKind.SceneLayout;
        _shotBox.Visible = kind == ScenePrefabKind.ShotPreset;
        _poseBox.Visible = kind == ScenePrefabKind.CharacterPosePreset;
    }

    private void ApplyDefaultNameAndCategory()
    {
        if (_project is null)
            return;

        switch (SelectedKind)
        {
            case ScenePrefabKind.SceneLayout:
                _nameEdit.Text = string.IsNullOrWhiteSpace(_project.Name)
                    ? Loc.T("prefabs.default_layout_name")
                    : $"{_project.Name} Layout";
                _categoryEdit.Text = Loc.T("prefabs.default_layout_category");
                break;

            case ScenePrefabKind.ShotPreset:
                var shotId = _shotSourceOption.Selected >= 0 && _shotSourceOption.Selected < _shotSourceIds.Count
                    ? _shotSourceIds[_shotSourceOption.Selected]
                    : null;
                var shot = shotId is not null
                    ? _project.CameraTrack.Shots.FirstOrDefault(s => string.Equals(s.ShotId, shotId, StringComparison.Ordinal))
                    : null;
                _nameEdit.Text = shot is not null
                    ? shot.EffectiveLabel
                    : Loc.T("prefabs.default_shot_name");
                _categoryEdit.Text = Loc.T("prefabs.default_shot_category");
                break;

            case ScenePrefabKind.CharacterPosePreset:
                var charId = _poseCharOption.Selected >= 0 && _poseCharOption.Selected < _poseCharTrackIds.Count
                    ? _poseCharTrackIds[_poseCharOption.Selected]
                    : null;
                var track = charId is not null ? _project.TryGetCharacterTrack(charId) : null;
                _nameEdit.Text = track is not null
                    ? $"{track.DisplayName} Pose"
                    : Loc.T("prefabs.default_pose_name");
                _categoryEdit.Text = Loc.T("prefabs.default_pose_category");
                break;
        }
    }

    private bool ValidateForm()
    {
        var error = GetValidationError();
        _validationLabel.Text = error ?? string.Empty;
        _validationLabel.Visible = !string.IsNullOrEmpty(error);
        var ok = string.IsNullOrEmpty(error);
        _saveBtn.Disabled = !ok;
        _saveAndExportBtn.Disabled = !ok;
        return ok;
    }

    private string? GetValidationError()
    {
        if (_project is null)
            return Loc.T("prefabs.err_no_project");
        if (string.IsNullOrWhiteSpace(_nameEdit.Text))
            return Loc.T("prefabs.err_name_required");

        switch (SelectedKind)
        {
            case ScenePrefabKind.SceneLayout:
                if (!_incEnvCheck.ButtonPressed &&
                    !_incLightsCheck.ButtonPressed &&
                    !_incCameraCheck.ButtonPressed &&
                    !_incPropsCheck.ButtonPressed &&
                    !_incSceneriesCheck.ButtonPressed &&
                    !_incEnvShadersCheck.ButtonPressed)
                {
                    return Loc.T("prefabs.err_select_section");
                }

                break;

            case ScenePrefabKind.CharacterPosePreset:
                if (_poseCharTrackIds.Count == 0)
                    return Loc.T("prefabs.pose_no_characters");
                if (!_poseIncludeGraphCheck.ButtonPressed &&
                    !_poseIncludeExprCheck.ButtonPressed &&
                    !_poseIncludeTransformCheck.ButtonPressed &&
                    !_poseIncludeHiddenPartsCheck.ButtonPressed &&
                    !_poseIncludePhysicsCheck.ButtonPressed)
                {
                    return Loc.T("prefabs.err_select_section");
                }

                break;
        }

        return null;
    }

    private ScenePrefabDocument? TryBuildDocument(out string? error)
    {
        error = GetValidationError();
        if (!string.IsNullOrEmpty(error) || _project is null)
            return null;

        var name = _nameEdit.Text.Trim();
        var category = _categoryEdit.Text.Trim();
        var description = _descriptionEdit.Text.Trim();
        var tags = (_tagsEdit.Text ?? string.Empty)
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        try
        {
            ScenePrefabDocument doc;
            switch (SelectedKind)
            {
                case ScenePrefabKind.SceneLayout:
                    doc = ScenePrefabApplier.CaptureSceneLayout(
                        _project,
                        name,
                        description,
                        category,
                        tags,
                        includeEnvironment: _incEnvCheck.ButtonPressed,
                        includeLights: _incLightsCheck.ButtonPressed,
                        includeCamera: _incCameraCheck.ButtonPressed,
                        includeProps: _incPropsCheck.ButtonPressed,
                        includeSceneries: _incSceneriesCheck.ButtonPressed,
                        includeEnvironmentShaders: _incEnvShadersCheck.ButtonPressed);
                    break;

                case ScenePrefabKind.ShotPreset:
                    var shotId = _shotSourceOption.Selected >= 0 && _shotSourceOption.Selected < _shotSourceIds.Count
                        ? _shotSourceIds[_shotSourceOption.Selected]
                        : null;
                    var sourceShot = shotId is not null
                        ? _project.CameraTrack.Shots.FirstOrDefault(s => string.Equals(s.ShotId, shotId, StringComparison.Ordinal))
                        : null;
                    var viewportKf = sourceShot is null ? _captureViewportCamera?.Invoke() : null;
                    doc = ScenePrefabApplier.CaptureShotPreset(
                        _project,
                        sourceShot,
                        name,
                        description,
                        category,
                        tags,
                        includeEnvironmentCue: _shotIncludeEnvCueCheck.ButtonPressed,
                        includeLights: _shotIncludeLightsCheck.ButtonPressed,
                        fallbackViewportCamera: viewportKf);
                    break;

                case ScenePrefabKind.CharacterPosePreset:
                    var trackId = _poseCharTrackIds[Math.Clamp(_poseCharOption.Selected, 0, _poseCharTrackIds.Count - 1)];
                    var track = _project.TryGetCharacterTrack(trackId)
                        ?? throw new InvalidOperationException($"Character track '{trackId}' not found.");
                    doc = ScenePrefabApplier.CaptureCharacterPosePreset(
                        _project,
                        track,
                        name,
                        description,
                        category,
                        tags,
                        includeGraph: _poseIncludeGraphCheck.ButtonPressed,
                        includeTransform: _poseIncludeTransformCheck.ButtonPressed,
                        includeExpression: _poseIncludeExprCheck.ButtonPressed,
                        includeHiddenMeshParts: _poseIncludeHiddenPartsCheck.ButtonPressed,
                        includePhysicsSettings: _poseIncludePhysicsCheck.ButtonPressed);
                    break;

                default:
                    error = "Unsupported prefab kind.";
                    return null;
            }

            var validationErrors = doc.Validate();
            if (validationErrors.Count > 0)
            {
                error = string.Join("; ", validationErrors);
                return null;
            }

            return doc;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
    }

    private void OnSavePressed()
    {
        var doc = TryBuildDocument(out var error);
        if (doc is null)
        {
            _validationLabel.Text = error ?? string.Empty;
            _validationLabel.Visible = !string.IsNullOrEmpty(error);
            return;
        }

        Hide();
        PrefabSavedToLibrary?.Invoke(doc);
    }

    private void OnSaveAndExportPressed()
    {
        var doc = TryBuildDocument(out var error);
        if (doc is null)
        {
            _validationLabel.Text = error ?? string.Empty;
            _validationLabel.Visible = !string.IsNullOrEmpty(error);
            return;
        }

        _pendingExportDoc = doc;
        if (_exportFileDialog is null)
        {
            _exportFileDialog = new FileDialog
            {
                Title = Loc.T("prefabs.export_file_title"),
                FileMode = FileDialog.FileModeEnum.SaveFile,
                Access = FileDialog.AccessEnum.Filesystem,
                UseNativeDialog = !_isHeadless && _useNativeFileDialogs(),
                Exclusive = true,
                Transient = true,
                Filters = [$"*{ScenePrefabDocument.FileExtension} ; Modular Render Scene Prefabs"],
                Size = new Vector2I(740, 480)
            };
            _exportFileDialog.FileSelected += path =>
            {
                if (_pendingExportDoc is null)
                    return;
                var captured = _pendingExportDoc;
                _pendingExportDoc = null;
                var normalized = path.EndsWith(ScenePrefabDocument.FileExtension, StringComparison.OrdinalIgnoreCase)
                    ? path
                    : $"{path}{ScenePrefabDocument.FileExtension}";
                Hide();
                PrefabSavedToLibrary?.Invoke(captured);
                PrefabExportedToFile?.Invoke(captured, normalized);
            };
            AddChild(_exportFileDialog);
        }
        else
        {
            _exportFileDialog.UseNativeDialog = !_isHeadless && _useNativeFileDialogs();
        }

        var safeFileName = SanitizeFileName(doc.Name) + ScenePrefabDocument.FileExtension;
        _exportFileDialog.CurrentFile = safeFileName;
        _exportFileDialog.PopupCentered();
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Trim().Select(c => Array.IndexOf(invalid, c) >= 0 || char.IsWhiteSpace(c) ? '_' : c).ToArray();
        var clean = new string(chars).Trim('_');
        return string.IsNullOrWhiteSpace(clean) ? "scene_prefab" : clean.ToLowerInvariant();
    }

    private static HBoxContainer MakeRow(string labelText, Control control)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 8);
        var label = new Label
        {
            Text = labelText,
            CustomMinimumSize = new Vector2(110f, 0f),
            VerticalAlignment = VerticalAlignment.Center
        };
        row.AddChild(label);
        row.AddChild(control);
        return row;
    }
}
