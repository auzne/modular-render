using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.Core.Animations;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.Timeline;
using CoreAnimationLibrary = ModularRender.Core.Packs.AnimationLibrary;

namespace ModularRender.App.UI;

/// <summary>
/// Manages cross-platform file dialogs and OS drag-and-drop workflows for saving/opening portable
/// <c>.mrender</c> ZIP projects (default built-in-referenced + custom-embedded, or Self-Contained Bundle All)
/// and importing/exporting <c>.mranim</c> / <c>.mrpack</c> animation bundles.
/// </summary>
public sealed class WorkspacePackageController
{
    private readonly Control _dialogHost;
    private readonly CoreAnimationLibrary _library;
    private readonly MultiPackAssetResolver _assetResolver;
    private readonly IReadOnlySet<string> _builtinPackIds;
    private readonly Func<SceneProject> _getCurrentProject;
    private readonly Func<ModularAnimation?> _getSelectedAnimation;
    private readonly bool _isHeadless;

    private FileDialog? _activeDialog;
    private DialogAction _pendingAction;
    private ModularAnimation? _pendingExportAnimation;
    private AnimationPackManifest? _pendingExportPack;

    public WorkspacePackageController(
        Control dialogHost,
        CoreAnimationLibrary library,
        MultiPackAssetResolver assetResolver,
        IReadOnlySet<string> builtinPackIds,
        Func<SceneProject> getCurrentProject,
        Func<ModularAnimation?> getSelectedAnimation)
    {
        _dialogHost = dialogHost ?? throw new ArgumentNullException(nameof(dialogHost));
        _library = library ?? throw new ArgumentNullException(nameof(library));
        _assetResolver = assetResolver ?? throw new ArgumentNullException(nameof(assetResolver));
        _builtinPackIds = builtinPackIds ?? throw new ArgumentNullException(nameof(builtinPackIds));
        _getCurrentProject = getCurrentProject ?? throw new ArgumentNullException(nameof(getCurrentProject));
        _getSelectedAnimation = getSelectedAnimation ?? throw new ArgumentNullException(nameof(getSelectedAnimation));
        _isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);
    }

    public string? CurrentProjectPath { get; private set; }
    public bool UseNativeFileDialogs { get; set; } = true;

    public event Action<SceneProject, string, ProjectLoadResult>? ProjectLoaded;
    public event Action<SceneProject, string>? ProjectSaved;
    public event Action? SaveAborted;
    public event Action<string>? LibraryPacksUpdated;
    public event Action<string, AnimationPackManifest>? PackArchiveImported;
    public event Action<string, bool>? StatusReported;

    public void ClearCurrentProjectPath()
    {
        CurrentProjectPath = null;
    }

    public void SetCurrentProjectPath(string? path)
    {
        CurrentProjectPath = string.IsNullOrWhiteSpace(path) ? null : path;
    }

    public void QuickSaveOrPrompt()
    {
        if (!string.IsNullOrWhiteSpace(CurrentProjectPath))
        {
            SaveProjectToPath(CurrentProjectPath, ProjectBundleMode.ReferenceBuiltinsEmbedCustom);
            return;
        }

        PromptSaveProject(ProjectBundleMode.ReferenceBuiltinsEmbedCustom);
    }

    public void PromptSaveProject(ProjectBundleMode mode)
    {
        var action = mode == ProjectBundleMode.SelfContainedBundleAll
            ? DialogAction.SaveProjectSelfContained
            : DialogAction.SaveProjectDefault;

        var title = mode == ProjectBundleMode.SelfContainedBundleAll
            ? Loc.T("package.save_self_contained_title")
            : Loc.T("package.save_title");

        var project = _getCurrentProject();
        var suggestedName = $"{SanitizeFileStem(project.Name)}{(mode == ProjectBundleMode.SelfContainedBundleAll ? "_bundle" : "")}.mrender";
        OpenFileDialog(
            action,
            FileDialog.FileModeEnum.SaveFile,
            title,
            ["*.mrender ; Modular Render Project"],
            suggestedName);
    }

    public void PromptOpenProject()
    {
        OpenFileDialog(
            DialogAction.OpenProject,
            FileDialog.FileModeEnum.OpenFile,
            Loc.T("package.open_title"),
            ["*.mrender ; Modular Render Project"]);
    }

    public void PromptImportPack()
    {
        OpenFileDialog(
            DialogAction.ImportPack,
            FileDialog.FileModeEnum.OpenFile,
            Loc.T("package.import_pack_title"),
            ["*.mrpack, *.mranim ; Modular Render Animation Bundles"]);
    }

    public void PromptExportSelectedAnimation()
    {
        var anim = _getSelectedAnimation();
        if (anim is null)
        {
            StatusReported?.Invoke("Select an animation node first to export as .mranim.", true);
            return;
        }

        _pendingExportAnimation = anim;
        OpenFileDialog(
            DialogAction.ExportSingleAnimation,
            FileDialog.FileModeEnum.SaveFile,
            $"Export '{anim.EffectiveDisplayName}' (.mranim)",
            ["*.mranim ; Single Modular Animation Bundle"],
            $"{SanitizeFileStem(anim.AnimationId)}.mranim");
    }

    public void PromptExportActivePack()
    {
        var anim = _getSelectedAnimation();
        AnimationPackManifest? manifest = null;
        if (anim?.PackId is string pid && _library.Packs.TryGetValue(pid, out var found))
            manifest = found;
        else
            manifest = _library.Packs.Values.FirstOrDefault();

        if (manifest is null)
        {
            StatusReported?.Invoke("No loaded animation pack available to export.", true);
            return;
        }

        _pendingExportPack = manifest;
        OpenFileDialog(
            DialogAction.ExportPack,
            FileDialog.FileModeEnum.SaveFile,
            $"Export Pack '{manifest.Name}' (.mrpack)",
            ["*.mrpack ; Modular Render Animation Pack"],
            $"{SanitizeFileStem(manifest.PackId)}.mrpack");
    }

    /// <summary>
    /// Handles OS drag-and-drop of <c>.mrender</c>, <c>.mrpack</c>, and <c>.mranim</c> files onto the app window.
    /// </summary>
    public void HandleDroppedFiles(string[] filePaths)
    {
        if (filePaths is null || filePaths.Length == 0)
            return;

        string? projectToOpen = null;
        var importedPackSummaries = new List<string>();
        var errors = new List<string>();

        foreach (var rawPath in filePaths)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
                continue;

            var ext = Path.GetExtension(rawPath);
            if (string.Equals(ext, ProjectPackager.FileExtension, StringComparison.OrdinalIgnoreCase))
            {
                projectToOpen = rawPath;
            }
            else if (string.Equals(ext, AnimationPackLoader.PackExtension, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(ext, AnimationPackLoader.SingleAnimationExtension, StringComparison.OrdinalIgnoreCase))
            {
                if (TryImportPackArchive(rawPath, out var summary, out var err))
                    importedPackSummaries.Add(summary);
                else
                    errors.Add(err);
            }
            else
            {
                errors.Add($"Unsupported dropped file '{Path.GetFileName(rawPath)}' (expected .mrender, .mrpack, or .mranim).");
            }
        }

        if (importedPackSummaries.Count > 0)
            LibraryPacksUpdated?.Invoke(string.Join(" | ", importedPackSummaries));

        if (projectToOpen is not null)
            OpenProjectFromPath(projectToOpen);
        else if (errors.Count > 0)
            StatusReported?.Invoke(string.Join(" | ", errors), true);
    }

    public bool SaveProjectToPath(string path, ProjectBundleMode mode)
    {
        if (!path.EndsWith(ProjectPackager.FileExtension, StringComparison.OrdinalIgnoreCase))
            path += ProjectPackager.FileExtension;

        try
        {
            var project = _getCurrentProject();
            var isFirstSave = string.IsNullOrWhiteSpace(CurrentProjectPath);
            var resolvedName = ProjectPackager.ResolveSceneNameForSave(project.Name, path, isFirstSave, mode);
            if (!string.Equals(project.Name, resolvedName, StringComparison.Ordinal))
                project.SetProjectSettings(resolvedName, project.FrameRate, project.DurationOverrideSeconds);

            var result = ProjectPackager.SaveToArchive(
                project,
                path,
                _library,
                _assetResolver,
                new ProjectSaveOptions
                {
                    BundleMode = mode,
                    BuiltinPackIds = _builtinPackIds
                });

            CurrentProjectPath = path;
            var embeddedCount = result.PackageManifest.PackReferences.Count(r => !string.IsNullOrEmpty(r.EmbeddedArchivePath));
            var modeLabel = mode == ProjectBundleMode.SelfContainedBundleAll ? "Self-Contained" : "Standard";
            var warnSuffix = result.Warnings.Count > 0 ? $" ({result.Warnings.Count} warning(s))" : string.Empty;
            var msg = $"Saved [{modeLabel}] '{Path.GetFileName(path)}' ({embeddedCount} embedded pack(s)){warnSuffix}.";
            ProjectSaved?.Invoke(_getCurrentProject(), path);
            StatusReported?.Invoke(msg, false);
            GD.Print(msg);
            return true;
        }
        catch (Exception ex)
        {
            var err = $"Failed to save project '{path}': {ex.Message}";
            StatusReported?.Invoke(err, true);
            GD.PushError(err);
            SaveAborted?.Invoke();
            return false;
        }
    }

    public bool OpenProjectFromPath(string path)
    {
        var result = ProjectPackager.LoadFromArchive(path, _library, _assetResolver);
        if (!result.IsSuccess || result.Project is null)
        {
            var err = $"Failed to open '{Path.GetFileName(path)}': {string.Join("; ", result.Errors)}";
            StatusReported?.Invoke(err, true);
            GD.PushError(err);
            return false;
        }

        CurrentProjectPath = path;
        ProjectLoaded?.Invoke(result.Project, path, result);

        var warnSuffix = result.Warnings.Count > 0 ? $" | {result.Warnings[0]}" : string.Empty;
        var embeddedInfo = result.LoadedEmbeddedPackIds.Count > 0
            ? $", loaded {result.LoadedEmbeddedPackIds.Count} embedded pack(s)"
            : string.Empty;
        var msg = $"Opened '{Path.GetFileName(path)}' ({result.Project.CharacterTracks.Count} actor(s){embeddedInfo}){warnSuffix}";
        StatusReported?.Invoke(msg, result.Warnings.Count > 0);
        GD.Print(msg);
        return true;
    }

    public bool TryImportPackArchive(string archivePath, out string summary, out string error)
    {
        var loadResult = AnimationPackLoader.LoadFromArchive(archivePath, verifyReferencedFiles: true);
        if (!loadResult.IsSuccess || loadResult.Manifest is null)
        {
            summary = string.Empty;
            error = $"Failed to import '{Path.GetFileName(archivePath)}': {string.Join("; ", loadResult.Errors)}";
            return false;
        }

        var replaced = _library.RegisterOrReplacePack(loadResult.Manifest);
        _assetResolver.RegisterArchivePack(loadResult.Manifest.PackId, archivePath);
        PackArchiveImported?.Invoke(Path.GetFullPath(archivePath), loadResult.Manifest);

        var actionVerb = replaced ? "Updated" : "Imported";
        var warnTag = loadResult.Warnings.Count > 0 ? $" ({loadResult.Warnings.Count} warning(s))" : string.Empty;
        summary = $"{actionVerb} '{loadResult.Manifest.Name}' ({loadResult.NormalizedAnimations.Count} anim(s)){warnTag}";
        error = string.Empty;
        GD.Print($"{summary} from '{archivePath}'.");
        return true;
    }

    private void OpenFileDialog(
        DialogAction action,
        FileDialog.FileModeEnum mode,
        string title,
        string[] filters,
        string? suggestedFileName = null)
    {
        if (_activeDialog is not null)
        {
            _activeDialog.QueueFree();
            _activeDialog = null;
        }

        _pendingAction = action;
        var dialog = new FileDialog
        {
            Title = title,
            FileMode = mode,
            Access = FileDialog.AccessEnum.Filesystem,
            Filters = filters,
            UseNativeDialog = !_isHeadless && UseNativeFileDialogs,
            Exclusive = true,
            Transient = true,
            Size = new Vector2I(760, 480)
        };

        var initialDir = !string.IsNullOrWhiteSpace(CurrentProjectPath)
            ? Path.GetDirectoryName(CurrentProjectPath)
            : OS.GetSystemDir(OS.SystemDir.Documents);
        if (!string.IsNullOrWhiteSpace(initialDir) && Directory.Exists(initialDir))
            dialog.CurrentDir = initialDir;

        if (!string.IsNullOrWhiteSpace(suggestedFileName))
            dialog.CurrentFile = suggestedFileName;

        dialog.FileSelected += OnDialogFileSelected;
        dialog.Canceled += () =>
        {
            var wasSave = _pendingAction is DialogAction.SaveProjectDefault or DialogAction.SaveProjectSelfContained;
            dialog.QueueFree();
            if (ReferenceEquals(_activeDialog, dialog))
                _activeDialog = null;
            if (wasSave)
                SaveAborted?.Invoke();
        };

        _activeDialog = dialog;
        _dialogHost.AddChild(dialog);
        dialog.PopupCentered();
    }

    private void OnDialogFileSelected(string selectedPath)
    {
        var action = _pendingAction;
        if (_activeDialog is not null)
        {
            _activeDialog.QueueFree();
            _activeDialog = null;
        }

        switch (action)
        {
            case DialogAction.SaveProjectDefault:
                SaveProjectToPath(selectedPath, ProjectBundleMode.ReferenceBuiltinsEmbedCustom);
                break;

            case DialogAction.SaveProjectSelfContained:
                SaveProjectToPath(selectedPath, ProjectBundleMode.SelfContainedBundleAll);
                break;

            case DialogAction.OpenProject:
                OpenProjectFromPath(selectedPath);
                break;

            case DialogAction.ImportPack:
                if (TryImportPackArchive(selectedPath, out var summary, out var err))
                    LibraryPacksUpdated?.Invoke(summary);
                else
                    StatusReported?.Invoke(err, true);
                break;

            case DialogAction.ExportSingleAnimation when _pendingExportAnimation is ModularAnimation anim:
                ExportSingleAnimationToPath(anim, selectedPath);
                _pendingExportAnimation = null;
                break;

            case DialogAction.ExportPack when _pendingExportPack is AnimationPackManifest manifest:
                ExportPackToPath(manifest, selectedPath);
                _pendingExportPack = null;
                break;
        }
    }

    private void ExportSingleAnimationToPath(ModularAnimation anim, string path)
    {
        if (!path.EndsWith(AnimationPackLoader.SingleAnimationExtension, StringComparison.OrdinalIgnoreCase))
            path += AnimationPackLoader.SingleAnimationExtension;

        try
        {
            var missing = AnimationPackLoader.ExportSingleAnimation(anim, _assetResolver, path);
            var warnTag = missing.Count > 0 ? $" ({missing.Count} missing file(s))" : string.Empty;
            var msg = $"Exported animation '{anim.EffectiveDisplayName}' -> '{Path.GetFileName(path)}'{warnTag}.";
            StatusReported?.Invoke(msg, missing.Count > 0);
            GD.Print(msg);
        }
        catch (Exception ex)
        {
            StatusReported?.Invoke($"Failed to export .mranim: {ex.Message}", true);
        }
    }

    private void ExportPackToPath(AnimationPackManifest manifest, string path)
    {
        if (!path.EndsWith(AnimationPackLoader.PackExtension, StringComparison.OrdinalIgnoreCase))
            path += AnimationPackLoader.PackExtension;

        try
        {
            var project = _getCurrentProject();
            var extraFiles = project.CharacterTracks
                .Where(ct => string.Equals(ct.PackId, manifest.PackId, StringComparison.Ordinal) &&
                             !string.IsNullOrWhiteSpace(ct.CharacterAssetPath) &&
                             !Path.IsPathRooted(ct.CharacterAssetPath))
                .Select(ct => ct.CharacterAssetPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            using var fs = File.Create(path);
            var missing = AnimationPackLoader.ExportPackFromResolver(manifest, _assetResolver, fs, extraFiles);
            var warnTag = missing.Count > 0 ? $" ({missing.Count} missing file(s))" : string.Empty;
            var msg = $"Exported pack '{manifest.Name}' -> '{Path.GetFileName(path)}'{warnTag}.";
            StatusReported?.Invoke(msg, missing.Count > 0);
            GD.Print(msg);
        }
        catch (Exception ex)
        {
            StatusReported?.Invoke($"Failed to export .mrpack: {ex.Message}", true);
        }
    }

    private static string SanitizeFileStem(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "scene";

        Span<char> buf = stackalloc char[raw.Length];
        for (var i = 0; i < raw.Length; i++)
        {
            var ch = raw[i];
            buf[i] = char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_';
        }

        return new string(buf).Trim('_');
    }

    private enum DialogAction
    {
        None,
        SaveProjectDefault,
        SaveProjectSelfContained,
        OpenProject,
        ImportPack,
        ExportSingleAnimation,
        ExportPack
    }
}
