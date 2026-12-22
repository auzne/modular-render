using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.App.UI;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.Rigging;

namespace ModularRender.App;

public partial class MainWorkspace
{
    private void PromptImportDirectory(DirectoryImportScope scope)
    {
        if (_folderImportDialog is null)
        {
            _folderImportDialog = new FileDialog
            {
                FileMode = FileDialog.FileModeEnum.OpenDir,
                Access = FileDialog.AccessEnum.Filesystem,
                Exclusive = true,
                Transient = true,
                Size = new Vector2I(760, 500)
            };
            _folderImportDialog.DirSelected += dirPath => ImportCompatibleFilesFromDirectory(dirPath, _pendingFolderImportScope);
            AddChild(_folderImportDialog);
        }

        _pendingFolderImportScope = scope;
        _folderImportDialog.Title = scope switch
        {
            DirectoryImportScope.Characters => "Import Character Models from Folder (Recursive)",
            DirectoryImportScope.PropsAndScenery => "Import Props & Scenery from Folder (Recursive)",
            DirectoryImportScope.AnimationsAndPacks => "Import Packs & MMD Poses/Motions from Folder (Recursive)",
            _ => "Import All Compatible Assets from Folder (Recursive)"
        };
        _folderImportDialog.UseNativeDialog = !_isHeadless && (_appSettingsStore?.Current.UseNativeFileDialogs ?? true);
        _folderImportDialog.PopupCentered();
    }

    private sealed record PreparedPackImport(int EntryId, string FullPath, AnimationPackManifest Manifest);
    private sealed record PreparedMotionImport(int EntryId, string FullPath, string DisplayName, bool IsPose, float DurationSeconds, string FormatLabel);
    private sealed record PreparedCharacterImport(int EntryId, string FullPath, string DisplayName, string? FormatLabel);
    private sealed record PreparedPropImport(int EntryId, string FullPath, string DisplayName);

    private sealed class PreparedFolderImportBatch
    {
        public required string DisplayFolderName { get; init; }
        public required FolderImportReport Report { get; init; }
        public List<PreparedPackImport> Packs { get; } = [];
        public List<PreparedMotionImport> Motions { get; } = [];
        public List<PreparedCharacterImport> Characters { get; } = [];
        public List<PreparedPropImport> Props { get; } = [];
        public int SkippedCount { get; set; }
        public int ReadyCount => Packs.Count + Motions.Count + Characters.Count + Props.Count;
    }

    private void ImportCompatibleFilesFromDirectory(string directoryPath, DirectoryImportScope scope)
    {
        var nextEntryId = 1;
        var batch = PrepareFolderImportBatch(directoryPath, scope, ref nextEntryId);
        if (batch is null)
            return;

        PresentFolderImportBatch(batch);
    }

    private PreparedFolderImportBatch? PrepareFolderImportBatch(
        string directoryPath,
        DirectoryImportScope scope,
        ref int nextEntryId)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
        {
            SetStatus(Loc.Format("workspace.folder_not_found", directoryPath), isError: true);
            return null;
        }

        IReadOnlySet<ScannedAssetKind>? allowedKinds = scope switch
        {
            DirectoryImportScope.Characters => new HashSet<ScannedAssetKind> { ScannedAssetKind.DedicatedCharacter, ScannedAssetKind.Scene3DModel },
            DirectoryImportScope.PropsAndScenery => new HashSet<ScannedAssetKind> { ScannedAssetKind.Scene3DModel },
            DirectoryImportScope.AnimationsAndPacks => new HashSet<ScannedAssetKind> { ScannedAssetKind.PackArchive, ScannedAssetKind.MmdPoseOrMotion, ScannedAssetKind.BvhMocap },
            _ => null
        };

        var scopeLabel = GetDirectoryImportScopeLabel(scope);
        var extensionsHint = GetSupportedExtensionsHint(scope);
        var fullRoot = Path.GetFullPath(directoryPath);
        var folderName = Path.GetFileName(fullRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(folderName))
            folderName = fullRoot;

        var discovered = AssetDirectoryScanner.ScanDirectory(fullRoot, allowedKinds);
        var resultEntries = new List<FolderImportResultEntry>(discovered.Count);
        var batch = new PreparedFolderImportBatch
        {
            DisplayFolderName = folderName,
            Report = new FolderImportReport(fullRoot, scopeLabel, extensionsHint, resultEntries)
        };

        if (discovered.Count == 0)
            return batch;

        // Pure dry-run scan: parse and classify everything without modifying any library until Save.
        foreach (var file in discovered)
        {
            var entryId = nextEntryId++;
            var extUpper = file.Extension.TrimStart('.').ToUpperInvariant();
            try
            {
                switch (file.Kind)
                {
                    case ScannedAssetKind.PackArchive:
                    {
                        var packRes = AnimationPackLoader.LoadFromArchive(file.FullPath, verifyReferencedFiles: true);
                        if (!packRes.IsSuccess || packRes.Manifest is null)
                        {
                            batch.SkippedCount++;
                            var errReason = packRes.Errors.Count > 0 ? packRes.Errors[0] : "Invalid animation pack archive";
                            resultEntries.Add(new FolderImportResultEntry(
                                Id: entryId,
                                DisplayName: file.SuggestedDisplayName,
                                RelativePath: file.RelativePath,
                                FullPath: file.FullPath,
                                Category: FolderImportResultCategory.Skipped,
                                TypeLabel: $"Pack ({extUpper})",
                                Status: FolderImportResultStatus.Error,
                                Detail: errReason));
                            break;
                        }

                        if (_builtinPackIds.Contains(packRes.Manifest.PackId))
                        {
                            batch.SkippedCount++;
                            resultEntries.Add(new FolderImportResultEntry(
                                Id: entryId,
                                DisplayName: packRes.Manifest.Name,
                                RelativePath: file.RelativePath,
                                FullPath: file.FullPath,
                                Category: FolderImportResultCategory.Skipped,
                                TypeLabel: $"Pack ({extUpper})",
                                Status: FolderImportResultStatus.Skipped,
                                Detail: $"Built-in pack '{packRes.Manifest.PackId}' already loaded"));
                            break;
                        }

                        batch.Packs.Add(new PreparedPackImport(entryId, file.FullPath, packRes.Manifest));
                        resultEntries.Add(new FolderImportResultEntry(
                            Id: entryId,
                            DisplayName: packRes.Manifest.Name,
                            RelativePath: file.RelativePath,
                            FullPath: file.FullPath,
                            Category: FolderImportResultCategory.AnimationPack,
                            TypeLabel: $"Pack ({extUpper})",
                            Status: FolderImportResultStatus.Ready,
                            Detail: $"{packRes.Manifest.Animations.Count} clip(s), v{packRes.Manifest.Version}"));
                        break;
                    }

                    case ScannedAssetKind.MmdPoseOrMotion:
                    {
                        var isPoseExt = string.Equals(file.Extension, ".vpd", StringComparison.OrdinalIgnoreCase);
                        var typeLabel = isPoseExt ? "MMD Pose (.vpd)" : "MMD Motion (.vmd)";
                        try
                        {
                            var doc = MmdMotionParser.ParseFile(file.FullPath);
                            var displayName = string.IsNullOrWhiteSpace(file.SuggestedDisplayName)
                                ? doc.Name
                                : file.SuggestedDisplayName.Trim();
                            var formatLabel = doc.Format == MmdMotionFormat.Vpd ? "VPD" : "VMD";
                            var detail = !doc.IsPose ? $"{doc.DurationSeconds:0.00}s motion" : "Static pose";

                            batch.Motions.Add(new PreparedMotionImport(
                                entryId,
                                file.FullPath,
                                displayName,
                                doc.IsPose,
                                doc.DurationSeconds,
                                formatLabel));
                            resultEntries.Add(new FolderImportResultEntry(
                                Id: entryId,
                                DisplayName: displayName,
                                RelativePath: file.RelativePath,
                                FullPath: file.FullPath,
                                Category: FolderImportResultCategory.MmdPoseOrMotion,
                                TypeLabel: typeLabel,
                                Status: FolderImportResultStatus.Ready,
                                Detail: detail));
                        }
                        catch (Exception ex)
                        {
                            batch.SkippedCount++;
                            resultEntries.Add(new FolderImportResultEntry(
                                Id: entryId,
                                DisplayName: file.SuggestedDisplayName,
                                RelativePath: file.RelativePath,
                                FullPath: file.FullPath,
                                Category: FolderImportResultCategory.Skipped,
                                TypeLabel: typeLabel,
                                Status: FolderImportResultStatus.Error,
                                Detail: ex.Message));
                        }
                        break;
                    }

                    case ScannedAssetKind.BvhMocap:
                    {
                        const string typeLabel = "BVH Motion (.bvh)";
                        try
                        {
                            var bvh = BvhMotionParser.ParseFile(file.FullPath);
                            var displayName = string.IsNullOrWhiteSpace(file.SuggestedDisplayName)
                                ? bvh.Name
                                : file.SuggestedDisplayName.Trim();
                            var detail = bvh.IsPose
                                ? $"Static pose ({bvh.Joints.Count} joints)"
                                : $"{bvh.DurationSeconds:0.00}s mocap ({bvh.FrameCount}f, {bvh.Joints.Count} joints)";

                            batch.Motions.Add(new PreparedMotionImport(
                                entryId,
                                file.FullPath,
                                displayName,
                                bvh.IsPose,
                                bvh.DurationSeconds,
                                "BVH"));
                            resultEntries.Add(new FolderImportResultEntry(
                                Id: entryId,
                                DisplayName: displayName,
                                RelativePath: file.RelativePath,
                                FullPath: file.FullPath,
                                Category: FolderImportResultCategory.MmdPoseOrMotion,
                                TypeLabel: typeLabel,
                                Status: FolderImportResultStatus.Ready,
                                Detail: detail));
                        }
                        catch (Exception ex)
                        {
                            batch.SkippedCount++;
                            resultEntries.Add(new FolderImportResultEntry(
                                Id: entryId,
                                DisplayName: file.SuggestedDisplayName,
                                RelativePath: file.RelativePath,
                                FullPath: file.FullPath,
                                Category: FolderImportResultCategory.Skipped,
                                TypeLabel: typeLabel,
                                Status: FolderImportResultStatus.Error,
                                Detail: ex.Message));
                        }
                        break;
                    }

                    case ScannedAssetKind.DedicatedCharacter:
                    {
                        var mapping = _rigAdapter.InspectRig(file.FullPath);
                        var formatLabel = !string.IsNullOrWhiteSpace(mapping.VrmVersionLabel)
                            ? mapping.VrmVersionLabel
                            : mapping.FormatName;
                        batch.Characters.Add(new PreparedCharacterImport(
                            entryId,
                            file.FullPath,
                            file.SuggestedDisplayName,
                            formatLabel));
                        resultEntries.Add(new FolderImportResultEntry(
                            Id: entryId,
                            DisplayName: file.SuggestedDisplayName,
                            RelativePath: file.RelativePath,
                            FullPath: file.FullPath,
                            Category: FolderImportResultCategory.Character,
                            TypeLabel: $"Character ({formatLabel ?? extUpper})",
                            Status: FolderImportResultStatus.Ready,
                            Detail: $"{mapping.MappedBones.Count} humanoid bones"));
                        break;
                    }

                    case ScannedAssetKind.Scene3DModel:
                    {
                        if (scope == DirectoryImportScope.PropsAndScenery)
                        {
                            batch.Props.Add(new PreparedPropImport(entryId, file.FullPath, file.SuggestedDisplayName));
                            resultEntries.Add(new FolderImportResultEntry(
                                Id: entryId,
                                DisplayName: file.SuggestedDisplayName,
                                RelativePath: file.RelativePath,
                                FullPath: file.FullPath,
                                Category: FolderImportResultCategory.PropOrScenery,
                                TypeLabel: $"Prop / Scenery ({extUpper})",
                                Status: FolderImportResultStatus.Ready,
                                Detail: "Props & Scenery"));
                            break;
                        }

                        var treatAsCharacter = false;
                        string? charFormat = null;
                        var mappedBonesCount = 0;
                        try
                        {
                            var mapping = _rigAdapter.InspectRig(file.FullPath);
                            mappedBonesCount = mapping.MappedBones.Count;
                            if (mapping.MappedBones.Count >= 6)
                            {
                                treatAsCharacter = true;
                                charFormat = !string.IsNullOrWhiteSpace(mapping.VrmVersionLabel)
                                    ? mapping.VrmVersionLabel
                                    : mapping.FormatName;
                            }
                        }
                        catch (Exception)
                        {
                            // Not a rigged character skeleton (likely a static prop/scenery mesh).
                        }

                        if (treatAsCharacter || scope == DirectoryImportScope.Characters)
                        {
                            if (treatAsCharacter)
                            {
                                batch.Characters.Add(new PreparedCharacterImport(
                                    entryId,
                                    file.FullPath,
                                    file.SuggestedDisplayName,
                                    charFormat));
                                resultEntries.Add(new FolderImportResultEntry(
                                    Id: entryId,
                                    DisplayName: file.SuggestedDisplayName,
                                    RelativePath: file.RelativePath,
                                    FullPath: file.FullPath,
                                    Category: FolderImportResultCategory.Character,
                                    TypeLabel: $"Character ({charFormat ?? extUpper})",
                                    Status: FolderImportResultStatus.Ready,
                                    Detail: $"{mappedBonesCount} humanoid bones"));
                            }
                            else
                            {
                                // Skip unrigged static props when explicitly importing into the Characters tab.
                                batch.SkippedCount++;
                                resultEntries.Add(new FolderImportResultEntry(
                                    Id: entryId,
                                    DisplayName: file.SuggestedDisplayName,
                                    RelativePath: file.RelativePath,
                                    FullPath: file.FullPath,
                                    Category: FolderImportResultCategory.Skipped,
                                    TypeLabel: $"3D Model ({extUpper})",
                                    Status: FolderImportResultStatus.Skipped,
                                    Detail: "No humanoid rig detected (Characters-only scope)"));
                            }
                        }
                        else
                        {
                            batch.Props.Add(new PreparedPropImport(entryId, file.FullPath, file.SuggestedDisplayName));
                            resultEntries.Add(new FolderImportResultEntry(
                                Id: entryId,
                                DisplayName: file.SuggestedDisplayName,
                                RelativePath: file.RelativePath,
                                FullPath: file.FullPath,
                                Category: FolderImportResultCategory.PropOrScenery,
                                TypeLabel: $"Prop / Scenery ({extUpper})",
                                Status: FolderImportResultStatus.Ready,
                                Detail: "Static mesh -> Props & Scenery"));
                        }
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                batch.SkippedCount++;
                resultEntries.Add(new FolderImportResultEntry(
                    Id: entryId,
                    DisplayName: file.SuggestedDisplayName,
                    RelativePath: file.RelativePath,
                    FullPath: file.FullPath,
                    Category: FolderImportResultCategory.Skipped,
                    TypeLabel: extUpper,
                    Status: FolderImportResultStatus.Error,
                    Detail: ex.Message));
            }
        }

        return batch;
    }

    private PreparedFolderImportBatch PrepareMultiFolderImportBatch(string[] directories, DirectoryImportScope scope)
    {
        var combinedEntries = new List<FolderImportResultEntry>();
        var rootDir = Path.GetDirectoryName(Path.GetFullPath(directories[0])) ?? directories[0];
        var combined = new PreparedFolderImportBatch
        {
            DisplayFolderName = $"{directories.Length} folders",
            Report = new FolderImportReport(
                RootDirectory: rootDir,
                ScopeLabel: $"{GetDirectoryImportScopeLabel(scope)} ({directories.Length} folders)",
                SupportedExtensionsHint: GetSupportedExtensionsHint(scope),
                Entries: combinedEntries)
        };

        var nextEntryId = 1;
        foreach (var dir in directories)
        {
            var single = PrepareFolderImportBatch(dir, scope, ref nextEntryId);
            if (single is null)
                continue;

            combined.Packs.AddRange(single.Packs);
            combined.Motions.AddRange(single.Motions);
            combined.Characters.AddRange(single.Characters);
            combined.Props.AddRange(single.Props);
            combined.SkippedCount += single.SkippedCount;

            foreach (var entry in single.Report.Entries)
                combinedEntries.Add(entry with { RelativePath = $"{single.DisplayFolderName}/{entry.RelativePath}" });
        }

        return combined;
    }

    private void PresentFolderImportBatch(PreparedFolderImportBatch batch)
    {
        if (_isHeadless)
        {
            CommitFolderImportBatch(batch, selections: null);
            return;
        }

        if (_folderImportResultsDialog is null)
        {
            _folderImportResultsDialog = new FolderImportResultsDialog();
            AddChild(_folderImportResultsDialog);
        }

        _folderImportResultsDialog.ShowReport(
            batch.Report,
            onSave: selections => CommitFolderImportBatch(batch, selections),
            onCancel: () => SetStatus(Loc.Format("workspace.folder_import_cancelled", batch.DisplayFolderName), isError: false));
    }

    private void CommitFolderImportBatch(
        PreparedFolderImportBatch batch,
        IReadOnlyList<FolderImportSelection>? selections)
    {
        Dictionary<int, string>? selectedNames = null;
        if (selections is not null)
        {
            selectedNames = new Dictionary<int, string>(selections.Count);
            foreach (var sel in selections)
                selectedNames[sel.EntryId] = sel.DisplayName;
        }

        static bool TryResolveSelection(
            Dictionary<int, string>? map,
            int entryId,
            string defaultName,
            out string finalName)
        {
            if (map is null)
            {
                finalName = defaultName;
                return true;
            }

            if (!map.TryGetValue(entryId, out var chosen))
            {
                finalName = defaultName;
                return false;
            }

            finalName = string.IsNullOrWhiteSpace(chosen) ? defaultName : chosen.Trim();
            return true;
        }

        var importedPacks = 0;
        foreach (var pack in batch.Packs)
        {
            if (!TryResolveSelection(selectedNames, pack.EntryId, pack.Manifest.Name, out var finalName))
                continue;

            var manifest = string.Equals(pack.Manifest.Name, finalName, StringComparison.Ordinal)
                ? pack.Manifest
                : pack.Manifest with { Name = finalName };

            _animationLibrary.RegisterOrReplacePack(manifest);
            _assetResolver.RegisterArchivePack(manifest.PackId, pack.FullPath);
            _userPackLibrary?.Upsert(
                pack.FullPath,
                manifest.PackId,
                manifest.Name,
                manifest.Version,
                manifest.Animations.Count,
                manifest.Characters.Count);
            importedPacks++;
        }

        var importedMotions = 0;
        foreach (var motion in batch.Motions)
        {
            if (!TryResolveSelection(selectedNames, motion.EntryId, motion.DisplayName, out var finalName))
                continue;

            _gltfRigAdapter.InvalidateClipCache(motion.FullPath);
            _userMotionLibrary?.Upsert(
                motion.FullPath,
                finalName,
                motion.IsPose,
                motion.DurationSeconds,
                motion.FormatLabel);
            importedMotions++;
        }

        var importedChars = 0;
        foreach (var ch in batch.Characters)
        {
            if (!TryResolveSelection(selectedNames, ch.EntryId, ch.DisplayName, out var finalName))
                continue;

            _userCharacterLibrary?.Upsert(
                ch.FullPath,
                finalName,
                scale: 1.0f,
                bodyTypes: ["humanoid"],
                formatLabel: ch.FormatLabel);
            importedChars++;
        }

        var importedProps = 0;
        foreach (var prop in batch.Props)
        {
            if (!TryResolveSelection(selectedNames, prop.EntryId, prop.DisplayName, out var finalName))
                continue;

            _userPropLibrary?.Upsert(prop.FullPath, finalName, ImportedPropRole.Prop);
            importedProps++;
        }

        var importedTotal = importedPacks + importedMotions + importedChars + importedProps;
        if (importedTotal == 0)
        {
            SetStatus(Loc.Format("workspace.folder_import_none_saved", batch.DisplayFolderName), isError: false);
            return;
        }

        if (importedMotions > 0)
            SyncUserMotionsPackIntoLibrary();

        if (importedPacks > 0 || importedMotions > 0)
            RebuildCompatibilityGraphAndRefresh();
        else
            _assetBrowserPanel?.Refresh();

        var summaryParts = new List<string>();
        if (importedChars > 0) summaryParts.Add($"{importedChars} character(s)");
        if (importedProps > 0) summaryParts.Add($"{importedProps} prop(s)");
        if (importedPacks > 0) summaryParts.Add($"{importedPacks} pack(s)");
        if (importedMotions > 0) summaryParts.Add($"{importedMotions} motion/pose(s)");

        var excludedCount = Math.Max(0, batch.ReadyCount - importedTotal);
        var extraNotes = new List<string>();
        if (excludedCount > 0) extraNotes.Add($"{excludedCount} unchecked");
        if (batch.SkippedCount > 0) extraNotes.Add($"{batch.SkippedCount} skipped");
        var extraSuffix = extraNotes.Count > 0 ? $" ({string.Join(", ", extraNotes)})" : string.Empty;

        var summaryMsg = $"Imported {string.Join(", ", summaryParts)} from '{batch.DisplayFolderName}'{extraSuffix}.";
        SetStatus(summaryMsg, isError: false);
        _notificationsPanel?.Push(NotificationLevel.Info, "Import Folder", summaryMsg, revealPath: batch.Report.RootDirectory);
    }

    private static string GetDirectoryImportScopeLabel(DirectoryImportScope scope) => scope switch
    {
        DirectoryImportScope.Characters => "Characters Only",
        DirectoryImportScope.PropsAndScenery => "Props & Scenery Only",
        DirectoryImportScope.AnimationsAndPacks => "Packs, BVH Mocap & MMD Poses/Motions Only",
        _ => "All Compatible Assets"
    };

    private static string GetSupportedExtensionsHint(DirectoryImportScope scope) => scope switch
    {
        DirectoryImportScope.Characters => ".vrm, .pmx, .pmd, rigged .glb/.gltf/.fbx/.dae",
        DirectoryImportScope.PropsAndScenery => ".glb, .gltf, .fbx, .dae",
        DirectoryImportScope.AnimationsAndPacks => ".mrpack, .mranim, .bvh, .vpd, .vmd",
        _ => ".glb, .gltf, .fbx, .dae, .vrm, .pmx, .pmd, .mrpack, .mranim, .bvh, .vpd, .vmd"
    };
}
