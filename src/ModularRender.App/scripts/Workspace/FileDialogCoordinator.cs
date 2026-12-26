using System;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.App.UI;
using ModularRender.Core.Packaging;

namespace ModularRender.App;

/// <summary>
/// Centralizes workspace import/export/locate file and folder picker dispatch via <see cref="FileDialogHelper"/>.
/// </summary>
public sealed class FileDialogCoordinator
{
    private readonly Node _parent;
    private readonly Func<bool> _getUseNativeDialogs;

    public FileDialogCoordinator(Node parent, bool isHeadless, Func<bool> getUseNativeDialogs)
    {
        _parent = parent ?? throw new ArgumentNullException(nameof(parent));
        _ = isHeadless;
        _getUseNativeDialogs = getUseNativeDialogs ?? throw new ArgumentNullException(nameof(getUseNativeDialogs));
    }

    public void ApplyNativePreference()
    {
        FileDialogHelper.ResetSessionPortalState();
    }

    public void OpenCustomProp(Action<string> onSelected, Action? onCanceled = null)
    {
        FileDialogHelper.Show(
            _parent,
            Loc.T("workspace.import_prop_title"),
            FileDialog.FileModeEnum.OpenFile,
            filters: ["*.glb, *.gltf, *.fbx, *.dae ; 3D Props (glTF 2.0 / FBX / COLLADA)"],
            onFileSelected: onSelected,
            onCanceled: onCanceled,
            size: new Vector2I(760, 500),
            useNativeOverride: _getUseNativeDialogs());
    }

    public void OpenLiquidCache(Action<string> onSelected, Action? onCanceled = null)
    {
        FileDialogHelper.Show(
            _parent,
            Loc.T("workspace.import_liquid_cache_title"),
            FileDialog.FileModeEnum.OpenFile,
            filters: ["*.glb, *.gltf, *.abc ; Baked Liquid Caches (glTF Sequence / Alembic .abc)"],
            onFileSelected: onSelected,
            onCanceled: onCanceled,
            size: new Vector2I(760, 500),
            useNativeOverride: _getUseNativeDialogs());
    }

    public void OpenScenery(Action<string> onSelected, Action? onCanceled = null)
    {
        FileDialogHelper.Show(
            _parent,
            Loc.T("workspace.import_scenery_title"),
            FileDialog.FileModeEnum.OpenFile,
            filters: ["*.glb, *.gltf, *.fbx, *.dae ; 3D Scenery (glTF 2.0 / FBX / COLLADA)"],
            onFileSelected: onSelected,
            onCanceled: onCanceled,
            size: new Vector2I(760, 500),
            useNativeOverride: _getUseNativeDialogs());
    }

    public void OpenMmdMotion(Action<string> onSelected)
    {
        FileDialogHelper.Show(
            _parent,
            Loc.T("workspace.import_mmd_title"),
            FileDialog.FileModeEnum.OpenFile,
            filters: ["*.vpd, *.vmd, *.bvh ; Motion & Pose Files (.bvh, .vmd, .vpd)"],
            onFileSelected: onSelected,
            size: new Vector2I(760, 500),
            useNativeOverride: _getUseNativeDialogs());
    }

    public void OpenFolderImport(string title, Action<string> onDirSelected)
    {
        FileDialogHelper.Show(
            _parent,
            title,
            FileDialog.FileModeEnum.OpenDir,
            onDirSelected: onDirSelected,
            size: new Vector2I(760, 500),
            useNativeOverride: _getUseNativeDialogs());
    }

    public void OpenLocateFile(string title, string[] filters, string oldFilePath, Action<string> onLocated)
    {
        var oldDir = Path.GetDirectoryName(oldFilePath);
        FileDialogHelper.Show(
            _parent,
            title,
            FileDialog.FileModeEnum.OpenFile,
            filters: filters,
            currentDir: !string.IsNullOrWhiteSpace(oldDir) && Directory.Exists(oldDir) ? oldDir : null,
            onFileSelected: onLocated,
            size: new Vector2I(760, 500),
            useNativeOverride: _getUseNativeDialogs());
    }

    public void OpenImportScenePrefab(Action<string> onSelected)
    {
        FileDialogHelper.Show(
            _parent,
            Loc.T("prefabs.import_file_title"),
            FileDialog.FileModeEnum.OpenFile,
            filters: [$"*{ScenePrefabDocument.FileExtension} ; Modular Render Scene Prefabs"],
            onFileSelected: onSelected,
            size: new Vector2I(740, 480),
            useNativeOverride: _getUseNativeDialogs());
    }

    public void OpenExportScenePrefab(ScenePrefabDocument prefab, Action<ScenePrefabDocument, string> onExported)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var stemChars = prefab.Name.Trim().Select(c => Array.IndexOf(invalid, c) >= 0 || char.IsWhiteSpace(c) ? '_' : c).ToArray();
        var stem = new string(stemChars).Trim('_');
        var defaultFileName = (string.IsNullOrWhiteSpace(stem) ? "scene_prefab" : stem.ToLowerInvariant()) + ScenePrefabDocument.FileExtension;

        FileDialogHelper.Show(
            _parent,
            Loc.T("prefabs.export_file_title"),
            FileDialog.FileModeEnum.SaveFile,
            filters: [$"*{ScenePrefabDocument.FileExtension} ; Modular Render Scene Prefabs"],
            currentFile: defaultFileName,
            onFileSelected: path =>
            {
                var normalized = path.EndsWith(ScenePrefabDocument.FileExtension, StringComparison.OrdinalIgnoreCase)
                    ? path
                    : $"{path}{ScenePrefabDocument.FileExtension}";
                onExported(prefab, normalized);
            },
            size: new Vector2I(740, 480),
            useNativeOverride: _getUseNativeDialogs());
    }
}
