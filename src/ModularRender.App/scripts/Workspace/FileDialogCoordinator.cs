using System;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.App.UI;
using ModularRender.Core.Packaging;

namespace ModularRender.App;

/// <summary>
/// Centralizes lazy creation, native-dialog preference synchronization, and callback dispatch
/// for all workspace import/export/locate <see cref="FileDialog"/> modals via <see cref="FileDialogHelper"/>.
/// </summary>
public sealed class FileDialogCoordinator
{
    private readonly Node _parent;
    private readonly bool _isHeadless;
    private readonly Func<bool> _getUseNativeDialogs;

    private FileDialog? _propDialog;
    private Action<string>? _propOnSelected;
    private Action? _propOnCanceled;

    private FileDialog? _liquidCacheDialog;
    private Action<string>? _liquidCacheOnSelected;
    private Action? _liquidCacheOnCanceled;

    private FileDialog? _sceneryDialog;
    private Action<string>? _sceneryOnSelected;
    private Action? _sceneryOnCanceled;

    private FileDialog? _mmdMotionDialog;
    private Action<string>? _mmdMotionOnSelected;

    private FileDialog? _folderImportDialog;
    private Action<string>? _folderImportOnDirSelected;

    private FileDialog? _locateFileDialog;
    private Action<string>? _locateOnSelected;

    private FileDialog? _importPrefabDialog;
    private Action<string>? _importPrefabOnSelected;

    private FileDialog? _exportPrefabDialog;
    private ScenePrefabDocument? _pendingExportPrefab;
    private Action<ScenePrefabDocument, string>? _exportPrefabOnSelected;

    public FileDialogCoordinator(Node parent, bool isHeadless, Func<bool> getUseNativeDialogs)
    {
        _parent = parent ?? throw new ArgumentNullException(nameof(parent));
        _isHeadless = isHeadless;
        _getUseNativeDialogs = getUseNativeDialogs ?? throw new ArgumentNullException(nameof(getUseNativeDialogs));
    }

    public void ApplyNativePreference()
    {
        var useNative = _getUseNativeDialogs();
        FileDialogHelper.ApplyNativePreference(_propDialog, _isHeadless, useNative);
        FileDialogHelper.ApplyNativePreference(_liquidCacheDialog, _isHeadless, useNative);
        FileDialogHelper.ApplyNativePreference(_sceneryDialog, _isHeadless, useNative);
        FileDialogHelper.ApplyNativePreference(_mmdMotionDialog, _isHeadless, useNative);
        FileDialogHelper.ApplyNativePreference(_folderImportDialog, _isHeadless, useNative);
        FileDialogHelper.ApplyNativePreference(_locateFileDialog, _isHeadless, useNative);
        FileDialogHelper.ApplyNativePreference(_importPrefabDialog, _isHeadless, useNative);
        FileDialogHelper.ApplyNativePreference(_exportPrefabDialog, _isHeadless, useNative);
    }

    public void OpenCustomProp(Action<string> onSelected, Action? onCanceled = null)
    {
        _propOnSelected = onSelected;
        _propOnCanceled = onCanceled;
        var useNative = _getUseNativeDialogs();
        if (_propDialog is null)
        {
            _propDialog = FileDialogHelper.Create(
                _parent,
                Loc.T("workspace.import_prop_title"),
                FileDialog.FileModeEnum.OpenFile,
                ["*.glb, *.gltf, *.fbx, *.dae ; 3D Props (glTF 2.0 / FBX / COLLADA)"],
                _isHeadless,
                useNative,
                onFileSelected: path => _propOnSelected?.Invoke(path),
                onCanceled: () => _propOnCanceled?.Invoke(),
                size: new Vector2I(760, 500));
        }
        else
        {
            FileDialogHelper.ApplyNativePreference(_propDialog, _isHeadless, useNative);
        }

        _propDialog.PopupCentered();
    }

    public void OpenLiquidCache(Action<string> onSelected, Action? onCanceled = null)
    {
        _liquidCacheOnSelected = onSelected;
        _liquidCacheOnCanceled = onCanceled;
        var useNative = _getUseNativeDialogs();
        if (_liquidCacheDialog is null)
        {
            _liquidCacheDialog = FileDialogHelper.Create(
                _parent,
                Loc.T("workspace.import_liquid_cache_title"),
                FileDialog.FileModeEnum.OpenFile,
                ["*.glb, *.gltf, *.abc ; Baked Liquid Caches (glTF Sequence / Alembic .abc)"],
                _isHeadless,
                useNative,
                onFileSelected: path => _liquidCacheOnSelected?.Invoke(path),
                onCanceled: () => _liquidCacheOnCanceled?.Invoke(),
                size: new Vector2I(760, 500));
        }
        else
        {
            FileDialogHelper.ApplyNativePreference(_liquidCacheDialog, _isHeadless, useNative);
        }

        _liquidCacheDialog.PopupCentered();
    }

    public void OpenScenery(Action<string> onSelected, Action? onCanceled = null)
    {
        _sceneryOnSelected = onSelected;
        _sceneryOnCanceled = onCanceled;
        var useNative = _getUseNativeDialogs();
        if (_sceneryDialog is null)
        {
            _sceneryDialog = FileDialogHelper.Create(
                _parent,
                Loc.T("workspace.import_scenery_title"),
                FileDialog.FileModeEnum.OpenFile,
                ["*.glb, *.gltf, *.fbx, *.dae ; 3D Scenery (glTF 2.0 / FBX / COLLADA)"],
                _isHeadless,
                useNative,
                onFileSelected: path => _sceneryOnSelected?.Invoke(path),
                onCanceled: () => _sceneryOnCanceled?.Invoke(),
                size: new Vector2I(760, 500));
        }
        else
        {
            FileDialogHelper.ApplyNativePreference(_sceneryDialog, _isHeadless, useNative);
        }

        _sceneryDialog.PopupCentered();
    }

    public void OpenMmdMotion(Action<string> onSelected)
    {
        _mmdMotionOnSelected = onSelected;
        var useNative = _getUseNativeDialogs();
        if (_mmdMotionDialog is null)
        {
            _mmdMotionDialog = FileDialogHelper.Create(
                _parent,
                Loc.T("workspace.import_mmd_title"),
                FileDialog.FileModeEnum.OpenFile,
                ["*.vpd, *.vmd, *.bvh ; Motion & Pose Files (.bvh, .vmd, .vpd)"],
                _isHeadless,
                useNative,
                onFileSelected: path => _mmdMotionOnSelected?.Invoke(path),
                size: new Vector2I(760, 500));
        }
        else
        {
            FileDialogHelper.ApplyNativePreference(_mmdMotionDialog, _isHeadless, useNative);
        }

        _mmdMotionDialog.PopupCentered();
    }

    public void OpenFolderImport(string title, Action<string> onDirSelected)
    {
        _folderImportOnDirSelected = onDirSelected;
        var useNative = _getUseNativeDialogs();
        if (_folderImportDialog is null)
        {
            _folderImportDialog = FileDialogHelper.Create(
                _parent,
                title,
                FileDialog.FileModeEnum.OpenDir,
                [],
                _isHeadless,
                useNative,
                onDirSelected: dir => _folderImportOnDirSelected?.Invoke(dir),
                size: new Vector2I(760, 500));
        }
        else
        {
            _folderImportDialog.Title = title;
            FileDialogHelper.ApplyNativePreference(_folderImportDialog, _isHeadless, useNative);
        }

        _folderImportDialog.PopupCentered();
    }

    public void OpenLocateFile(string title, string[] filters, string oldFilePath, Action<string> onLocated)
    {
        var useNative = _getUseNativeDialogs();
        if (_locateFileDialog is null)
        {
            _locateFileDialog = FileDialogHelper.Create(
                _parent,
                title,
                FileDialog.FileModeEnum.OpenFile,
                filters,
                _isHeadless,
                useNative,
                onFileSelected: path =>
                {
                    var cb = _locateOnSelected;
                    _locateOnSelected = null;
                    cb?.Invoke(path);
                },
                onCanceled: () => _locateOnSelected = null,
                size: new Vector2I(760, 500));
        }
        else
        {
            _locateFileDialog.Title = title;
            _locateFileDialog.Filters = filters;
            FileDialogHelper.ApplyNativePreference(_locateFileDialog, _isHeadless, useNative);
        }

        var oldDir = Path.GetDirectoryName(oldFilePath);
        if (!string.IsNullOrWhiteSpace(oldDir) && Directory.Exists(oldDir))
            _locateFileDialog.CurrentDir = oldDir;

        _locateOnSelected = onLocated;
        _locateFileDialog.PopupCentered();
    }

    public void OpenImportScenePrefab(Action<string> onSelected)
    {
        _importPrefabOnSelected = onSelected;
        var useNative = _getUseNativeDialogs();
        if (_importPrefabDialog is null)
        {
            _importPrefabDialog = FileDialogHelper.Create(
                _parent,
                Loc.T("prefabs.import_file_title"),
                FileDialog.FileModeEnum.OpenFile,
                [$"*{ScenePrefabDocument.FileExtension} ; Modular Render Scene Prefabs"],
                _isHeadless,
                useNative,
                onFileSelected: path => _importPrefabOnSelected?.Invoke(path),
                size: new Vector2I(740, 480));
        }
        else
        {
            FileDialogHelper.ApplyNativePreference(_importPrefabDialog, _isHeadless, useNative);
        }

        _importPrefabDialog.PopupCentered();
    }

    public void OpenExportScenePrefab(ScenePrefabDocument prefab, Action<ScenePrefabDocument, string> onExported)
    {
        _pendingExportPrefab = prefab;
        _exportPrefabOnSelected = onExported;
        var useNative = _getUseNativeDialogs();
        if (_exportPrefabDialog is null)
        {
            _exportPrefabDialog = FileDialogHelper.Create(
                _parent,
                Loc.T("prefabs.export_file_title"),
                FileDialog.FileModeEnum.SaveFile,
                [$"*{ScenePrefabDocument.FileExtension} ; Modular Render Scene Prefabs"],
                _isHeadless,
                useNative,
                onFileSelected: path =>
                {
                    if (_pendingExportPrefab is null)
                        return;
                    var target = _pendingExportPrefab;
                    _pendingExportPrefab = null;
                    var normalized = path.EndsWith(ScenePrefabDocument.FileExtension, StringComparison.OrdinalIgnoreCase)
                        ? path
                        : $"{path}{ScenePrefabDocument.FileExtension}";
                    _exportPrefabOnSelected?.Invoke(target, normalized);
                },
                onCanceled: () => _pendingExportPrefab = null,
                size: new Vector2I(740, 480));
        }
        else
        {
            FileDialogHelper.ApplyNativePreference(_exportPrefabDialog, _isHeadless, useNative);
        }

        var invalid = Path.GetInvalidFileNameChars();
        var stemChars = prefab.Name.Trim().Select(c => Array.IndexOf(invalid, c) >= 0 || char.IsWhiteSpace(c) ? '_' : c).ToArray();
        var stem = new string(stemChars).Trim('_');
        _exportPrefabDialog.CurrentFile = (string.IsNullOrWhiteSpace(stem) ? "scene_prefab" : stem.ToLowerInvariant()) + ScenePrefabDocument.FileExtension;
        _exportPrefabDialog.PopupCentered();
    }
}
