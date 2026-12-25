using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.App.UI;
using ModularRender.Core.Animations;
using ModularRender.Core.Interactions;
using ModularRender.Core.Marketplace;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.Physics;
using ModularRender.Core.Rigging;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Settings;
using ModularRender.Core.Timeline;

namespace ModularRender.App;

public partial class MainWorkspace
{
    private void ApplyCharacterModelToActiveTrack(PackCharacterAsset characterAsset)
    {
        if (RejectEditWhilePlaying())
            return;

        var targetTrackId = _activeCharacterTrackId ?? _project.CharacterTracks.FirstOrDefault()?.TrackId;
        if (targetTrackId is null || _project.TryGetCharacterTrack(targetTrackId) is not CharacterTrack existing)
            return;

        var updated = existing with
        {
            PackId = characterAsset.PackId,
            CharacterAssetPath = characterAsset.Entry.File,
            BodyTypes = characterAsset.Entry.BodyTypes.Count > 0 ? characterAsset.Entry.BodyTypes : existing.BodyTypes,
            InitialTransform = existing.InitialTransform with { Scale = characterAsset.Entry.DefaultScale }
        };

        _commandHistory.Execute(new UpdateCharacterTrackCommand(_project, updated), allowMerge: false);
        SetStatus(Loc.Format("workspace.applied_char_to_track", characterAsset.Entry.DisplayName, existing.DisplayName), isError: false);
    }

    private static CharacterImportDialog.ImportedCharacterSpec ToImportedSpec(ImportedCharacterRecord record)
        => new(record.FilePath, record.DisplayName, record.Scale, record.BodyTypes, record.FormatLabel, record.BoneMappingOverrides);

    private void RememberImportedCharacter(CharacterImportDialog.ImportedCharacterSpec spec)
    {
        _userCharacterLibrary?.Upsert(
            spec.FilePath,
            spec.DisplayName,
            spec.Scale,
            spec.BodyTypes,
            spec.FormatLabel,
            spec.BoneMappingOverrides);
        _assetBrowserPanel?.Refresh();
    }

    private void SaveImportedCharacterToLibrary(CharacterImportDialog.ImportedCharacterSpec spec)
    {
        RememberImportedCharacter(spec);
        SetStatus(Loc.Format("workspace.saved_char_to_library", spec.DisplayName), isError: false);
    }

    private void RemoveImportedCharacterFromLibrary(ImportedCharacterRecord record)
    {
        if (_userCharacterLibrary is not null && _userCharacterLibrary.Remove(record.FilePath))
        {
            _assetBrowserPanel?.Refresh();
            SetStatus(Loc.Format("workspace.removed_char_from_library", record.DisplayName), isError: false);
        }
    }

    private void ApplyImportedCharacterToActiveTrack(CharacterImportDialog.ImportedCharacterSpec spec)
    {
        if (RejectEditWhilePlaying())
            return;

        RememberImportedCharacter(spec);
        var targetTrackId = _activeCharacterTrackId ?? _project.CharacterTracks.FirstOrDefault()?.TrackId;
        if (targetTrackId is null || _project.TryGetCharacterTrack(targetTrackId) is not CharacterTrack existing)
            return;

        var updated = existing with
        {
            PackId = null,
            CharacterAssetPath = spec.FilePath,
            BodyTypes = spec.BodyTypes,
            BoneMappingOverrides = spec.BoneMappingOverrides,
            InitialTransform = existing.InitialTransform with { Scale = spec.Scale }
        };

        _commandHistory.Execute(new UpdateCharacterTrackCommand(_project, updated), allowMerge: false);
        SetStatus(Loc.Format("workspace.applied_imported_model", spec.DisplayName, existing.DisplayName), isError: false);
    }

    private void SpawnImportedCharacterTrack(CharacterImportDialog.ImportedCharacterSpec spec)
        => SpawnImportedCharacterTrack(spec, positionOverride: null, yawOverrideDegrees: null);

    private void SpawnImportedCharacterTrack(
        CharacterImportDialog.ImportedCharacterSpec spec,
        SceneVec3? positionOverride,
        float? yawOverrideDegrees)
    {
        if (RejectEditWhilePlaying())
            return;

        RememberImportedCharacter(spec);
        var idx = _addedActorCounter++;
        var trackId = $"char_actor_{idx}";
        var graphId = $"graph_actor_{idx}";

        var pending = positionOverride is null ? ConsumePendingViewportSpawn() : null;
        var existingCount = _project.CharacterTracks.Count;
        var side = existingCount % 2 == 0 ? -1f : 1f;
        var ring = (existingCount + 1) / 2;
        var pos = positionOverride ?? pending?.GroundPosition ?? new SceneVec3(side * 1.15f * ring, 0f, -0.4f * ring);
        var yaw = yawOverrideDegrees ?? pending?.FacingCameraYawDegrees ?? (side < 0f ? 20f : -20f);
        var tint = CharacterAccentPalette[existingCount % CharacterAccentPalette.Length];

        var newGraph = new SceneFlowGraph(graphId);
        newGraph.AddNode(new SceneFlowNode
        {
            NodeId = "n_stand",
            AnimationId = "builtin_starter/idle:stand_relaxed",
            Label = "Relaxed Stand",
            Position = new GraphPosition(AnimationGraphController.DefaultOriginX, AnimationGraphController.DefaultOriginY),
            Parameters = new NodeParameters { DurationSeconds = 2.0f }
        });
        newGraph.SetEntryNode("n_stand");

        var newTrack = new CharacterTrack
        {
            TrackId = trackId,
            DisplayName = spec.DisplayName,
            GraphId = graphId,
            PackId = null,
            CharacterAssetPath = spec.FilePath,
            BodyTypes = spec.BodyTypes,
            BoneMappingOverrides = spec.BoneMappingOverrides,
            StartOffsetSeconds = MathF.Round(_playbackTime, 2),
            InitialTransform = new SceneTransform(pos, yawDegrees: yaw, scale: spec.Scale),
            TintColor = tint
        };

        _activeCharacterTrackId = trackId;
        _commandHistory.Execute(new AddCharacterTrackCommand(_project, newTrack, newGraph), allowMerge: false);
        _sequencerPanel?.SelectItem(new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: trackId));
        SetStatus(Loc.Format("workspace.imported_char", spec.DisplayName, Path.GetFileName(spec.FilePath)), isError: false);
    }

    private void AddScenePropFromBrowser(ScenePropKind kind)
        => AddScenePropFromBrowser(kind, positionOverride: null, yawOverrideDegrees: null);

    private void AddScenePropFromBrowser(ScenePropKind kind, SceneVec3? positionOverride, float? yawOverrideDegrees)
    {
        if (RejectEditWhilePlaying())
            return;

        var propIdx = _project.Props.Count + 1;
        var propId = $"prop_{kind.ToString().ToLowerInvariant()}_{propIdx}";
        while (_project.TryGetProp(propId) is not null)
            propId = $"prop_{kind.ToString().ToLowerInvariant()}_{++propIdx}";

        var offsetX = (propIdx - 1) * 0.9f;
        var pos = positionOverride ?? new SceneVec3(offsetX, 0f, 1.5f);
        var yaw = yawOverrideDegrees ?? 180f;
        var prop = SceneProp.CreatePreset(
            propId,
            kind,
            new SceneTransform(pos, yawDegrees: yaw, scale: 1.0f));
        _commandHistory.Execute(new AddScenePropCommand(_project, prop), allowMerge: false);
        _sequencerPanel?.SelectItem(new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: propId));
        if (positionOverride is not null)
            SetStatus(Loc.Format("viewport_ctx.created_at", prop.DisplayName, pos.X, pos.Y, pos.Z), isError: false);
    }

    private void PromptImportCustomProp() => PromptImportCustomProp(preservePendingViewportSpawn: false);

    private void PromptImportCustomProp(bool preservePendingViewportSpawn)
    {
        if (!preservePendingViewportSpawn)
            _pendingViewportSpawn = null;

        if (_propFileDialog is null)
        {
            _propFileDialog = new FileDialog
            {
                Title = Loc.T("workspace.import_prop_title"),
                FileMode = FileDialog.FileModeEnum.OpenFile,
                Access = FileDialog.AccessEnum.Filesystem,
                UseNativeDialog = !_isHeadless && (_appSettingsStore?.Current.UseNativeFileDialogs ?? true),
                Exclusive = true,
                Transient = true,
                Filters = ["*.glb, *.gltf, *.fbx, *.dae ; 3D Props (glTF 2.0 / FBX / COLLADA)"],
                Size = new Vector2I(760, 500)
            };
            _propFileDialog.FileSelected += ImportCustomPropFromFile;
            _propFileDialog.Canceled += () => _pendingViewportSpawn = null;
            AddChild(_propFileDialog);
        }
        else
        {
            _propFileDialog.UseNativeDialog = !_isHeadless && (_appSettingsStore?.Current.UseNativeFileDialogs ?? true);
        }

        _propFileDialog.PopupCentered();
    }

    private void ImportCustomPropFromFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            SetStatus(Loc.Format("workspace.prop_not_found", filePath), isError: true);
            return;
        }

        var fullPath = Path.GetFullPath(filePath);
        var displayName = Path.GetFileNameWithoutExtension(fullPath);
        if (string.IsNullOrWhiteSpace(displayName))
            displayName = $"Prop {_project.Props.Count + 1}";

        _userPropLibrary?.Upsert(fullPath, displayName, ImportedPropRole.Prop);
        SpawnCustomMeshProp(fullPath, displayName, scale: 1.0f);
        _assetBrowserPanel?.Refresh();
    }

    private void SpawnImportedPropFromLibrary(ImportedPropRecord record)
    {
        if (!File.Exists(record.FilePath))
        {
            SetStatus(Loc.Format("workspace.prop_not_found", record.FilePath), isError: true);
            return;
        }

        SpawnCustomMeshProp(record.FilePath, record.DisplayName, record.Scale);
    }

    private void SpawnCustomMeshProp(
        string filePath,
        string displayName,
        float scale,
        SceneVec3? positionOverride = null,
        float? yawOverrideDegrees = null)
    {
        if (RejectEditWhilePlaying())
            return;

        var idx = _project.Props.Count + 1;
        var propId = $"prop_{idx}";
        while (_project.TryGetProp(propId) is not null)
            propId = $"prop_{++idx}";

        var pending = positionOverride is null ? ConsumePendingViewportSpawn() : null;
        var offsetX = (_project.Props.Count % 2 == 0 ? 1f : -1f) * (0.9f + (_project.Props.Count / 2) * 0.8f);
        var pos = positionOverride ?? pending?.GroundPosition ?? new SceneVec3(offsetX, 0f, 1.2f);
        var yaw = yawOverrideDegrees ?? pending?.FacingCameraYawDegrees ?? 0f;
        var prop = SceneProp.CreatePreset(
            propId,
            ScenePropKind.CustomMesh,
            new SceneTransform(pos, yawDegrees: yaw, scale: Math.Clamp(scale, 0.05f, 100f)),
            displayName) with
        {
            CustomAssetPath = Path.GetFullPath(filePath)
        };

        _commandHistory.Execute(new AddScenePropCommand(_project, prop), allowMerge: false);
        _sequencerPanel?.SelectItem(new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: propId));
        SetStatus(Loc.Format("workspace.imported_prop", displayName, Path.GetFileName(filePath)), isError: false);
    }

    private void PromptImportLiquidCache() => PromptImportLiquidCache(preservePendingViewportSpawn: false);

    private void PromptImportLiquidCache(bool preservePendingViewportSpawn)
    {
        if (RejectEditWhilePlaying())
            return;

        if (!preservePendingViewportSpawn)
            _pendingViewportSpawn = null;

        _pendingReplaceLiquidCachePropId = null;
        OpenLiquidCacheFileDialog();
    }

    private void PromptReplaceLiquidCacheFile(string propId)
    {
        if (RejectEditWhilePlaying())
            return;

        _pendingReplaceLiquidCachePropId = propId;
        OpenLiquidCacheFileDialog();
    }

    private void OpenLiquidCacheFileDialog()
    {
        if (_liquidCacheFileDialog is null)
        {
            _liquidCacheFileDialog = new FileDialog
            {
                Title = Loc.T("workspace.import_liquid_cache_title"),
                FileMode = FileDialog.FileModeEnum.OpenFile,
                Access = FileDialog.AccessEnum.Filesystem,
                UseNativeDialog = !_isHeadless && (_appSettingsStore?.Current.UseNativeFileDialogs ?? true),
                Exclusive = true,
                Transient = true,
                Filters = ["*.glb, *.gltf, *.abc ; Baked Liquid Caches (glTF Sequence / Alembic .abc)"],
                Size = new Vector2I(760, 500)
            };
            _liquidCacheFileDialog.FileSelected += ImportOrReplaceLiquidCacheFromFile;
            _liquidCacheFileDialog.Canceled += () => _pendingViewportSpawn = null;
            AddChild(_liquidCacheFileDialog);
        }
        else
        {
            _liquidCacheFileDialog.UseNativeDialog = !_isHeadless && (_appSettingsStore?.Current.UseNativeFileDialogs ?? true);
        }

        _liquidCacheFileDialog.PopupCentered();
    }

    private void ImportOrReplaceLiquidCacheFromFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            SetStatus(Loc.Format("workspace.liquid_cache_not_found", filePath), isError: true);
            return;
        }

        var fullPath = Path.GetFullPath(filePath);
        var info = LiquidCacheScanner.InspectSource(fullPath);
        var replaceId = _pendingReplaceLiquidCachePropId;
        _pendingReplaceLiquidCachePropId = null;

        if (!string.IsNullOrWhiteSpace(replaceId) && _project.TryGetProp(replaceId) is SceneProp existing)
        {
            var cur = existing.LiquidCache ?? new LiquidCacheSettings();
            var updated = existing with
            {
                LiquidCache = cur with
                {
                    SourcePath = fullPath,
                    PreviewGlbSequencePath = null
                }
            };
            _commandHistory.Execute(new UpdateScenePropCommand(_project, updated), allowMerge: false);
            SetStatus(Loc.Format("workspace.imported_liquid_cache", existing.DisplayName, info.DisplaySummary), isError: false);
            return;
        }

        var idx = _project.Props.Count + 1;
        var propId = $"prop_liquid_cache_{idx}";
        while (_project.TryGetProp(propId) is not null)
            propId = $"prop_liquid_cache_{++idx}";

        var pending = ConsumePendingViewportSpawn();
        var pos = pending?.GroundPosition ?? new SceneVec3(0f, 0f, 0f);
        var prop = SceneProp.CreateLiquidCache(
            propId,
            fullPath,
            new SceneTransform(pos, yawDegrees: 0f, scale: 1.0f));

        _commandHistory.Execute(new AddScenePropCommand(_project, prop), allowMerge: false);
        _sequencerPanel?.SelectItem(new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: propId));
        SetStatus(Loc.Format("workspace.imported_liquid_cache", prop.DisplayName, info.DisplaySummary), isError: false);
    }

    private async void BakeAlembicLiquidPreviewAsync(string propId)
    {
        if (RejectEditWhilePlaying())
            return;

        if (_project.TryGetProp(propId) is not SceneProp prop ||
            prop.Kind != ScenePropKind.LiquidCache ||
            prop.LiquidCache is not LiquidCacheSettings lc ||
            !LiquidCacheScanner.IsAlembicPath(lc.SourcePath) ||
            !File.Exists(lc.SourcePath))
        {
            SetStatus(Loc.T("workspace.liquid_abc_invalid"), isError: true);
            return;
        }

        var sourceDir = Path.GetDirectoryName(Path.GetFullPath(lc.SourcePath)) ?? Path.GetTempPath();
        var stem = Path.GetFileNameWithoutExtension(lc.SourcePath);
        var previewDir = Path.Combine(sourceDir, $"{stem}_mr_glb_preview");
        SetStatus(Loc.Format("workspace.liquid_abc_baking", Path.GetFileName(lc.SourcePath)), isError: false);

        try
        {
            var result = await BlenderAlembicBridge.ConvertAlembicToGlbSequenceAsync(
                lc.SourcePath,
                previewDir,
                configuredBlenderPath: _appSettingsStore?.Current.BlenderExecutablePath,
                onFrameBaked: (done, total) =>
                {
                    Callable.From(() =>
                    {
                        if (IsInsideTree())
                            SetStatus(Loc.Format("workspace.liquid_abc_progress", done, total), isError: false);
                    }).CallDeferred();
                });

            if (!IsInsideTree())
                return;

            if (!result.Succeeded || string.IsNullOrWhiteSpace(result.FirstFrameGlbPath))
            {
                var err = Loc.Format("workspace.liquid_abc_failed", result.ErrorMessage ?? "Unknown error");
                SetStatus(err, isError: true);
                _notificationsPanel?.Push(NotificationLevel.Error, Loc.T("sequencer_inspector.liquid_cache_section"), err);
                return;
            }

            if (_project.TryGetProp(propId) is SceneProp latest && latest.LiquidCache is not null)
            {
                var updated = latest with
                {
                    LiquidCache = latest.LiquidCache with
                    {
                        PreviewGlbSequencePath = result.FirstFrameGlbPath
                    }
                };
                _commandHistory.Execute(new UpdateScenePropCommand(_project, updated), allowMerge: false);
                var msg = Loc.Format("workspace.liquid_abc_complete", result.FrameCount, previewDir);
                SetStatus(msg, isError: false);
                _notificationsPanel?.Push(NotificationLevel.Success, Loc.T("sequencer_inspector.liquid_cache_section"), msg, revealPath: previewDir);
            }
        }
        catch (Exception ex)
        {
            if (IsInsideTree())
            {
                var err = Loc.Format("workspace.liquid_abc_failed", ex.Message);
                SetStatus(err, isError: true);
                _notificationsPanel?.Push(NotificationLevel.Error, Loc.T("sequencer_inspector.liquid_cache_section"), err);
            }
        }
    }

    private void SpawnImportedSceneryFromLibrary(ImportedPropRecord record)
    {
        if (!File.Exists(record.FilePath))
        {
            SetStatus(Loc.Format("workspace.scenery_not_found", record.FilePath), isError: true);
            return;
        }

        ImportSceneryFromFile(record.FilePath);
    }

    private void RemoveImportedPropFromLibrary(ImportedPropRecord record)
    {
        if (_userPropLibrary is not null && _userPropLibrary.Remove(record.FilePath))
        {
            _assetBrowserPanel?.Refresh();
            SetStatus(Loc.Format("workspace.removed_prop", record.DisplayName), isError: false);
        }
    }

    private void RememberImportedPackArchive(string archivePath, AnimationPackManifest manifest)
    {
        if (_userPackLibrary is null || _builtinPackIds.Contains(manifest.PackId))
            return;

        _userPackLibrary.Upsert(
            archivePath,
            manifest.PackId,
            manifest.Name,
            manifest.Version,
            manifest.Animations.Count,
            manifest.Characters.Count);
        _assetBrowserPanel?.Refresh();
    }

    private void RemoveImportedPackFromLibrary(ImportedPackRecord record)
    {
        if (_userPackLibrary is null)
            return;

        var removedStore = _userPackLibrary.Remove(record.PackId) || _userPackLibrary.Remove(record.FilePath);
        var unloaded = false;
        if (!_builtinPackIds.Contains(record.PackId))
        {
            unloaded = _animationLibrary.UnregisterPack(record.PackId);
            _assetResolver.UnregisterPack(record.PackId);
        }

        if (removedStore || unloaded)
        {
            RebuildCompatibilityGraphAndRefresh();
            SetStatus(Loc.Format("workspace.removed_pack", record.DisplayName), isError: false);
        }
    }

    private void SetImportedPackEnabled(ImportedPackRecord record, bool enabled)
    {
        if (_userPackLibrary is null || _builtinPackIds.Contains(record.PackId))
            return;

        if (enabled)
        {
            if (!File.Exists(record.FilePath))
            {
                SetStatus(Loc.Format("workspace.pack_enable_missing", record.DisplayName), isError: true);
                return;
            }

            var loadResult = AnimationPackLoader.LoadFromArchive(record.FilePath, verifyReferencedFiles: true);
            if (!loadResult.IsSuccess || loadResult.Manifest is null)
            {
                SetStatus(Loc.Format("workspace.pack_enable_failed", record.DisplayName, string.Join("; ", loadResult.Errors)), isError: true);
                return;
            }

            var manifestToRegister = !string.IsNullOrWhiteSpace(record.DisplayName) &&
                                     !string.Equals(record.DisplayName, loadResult.Manifest.Name, StringComparison.Ordinal)
                ? loadResult.Manifest with { Name = record.DisplayName }
                : loadResult.Manifest;

            _userPackLibrary.SetEnabled(record.Id, true);
            _animationLibrary.RegisterOrReplacePack(manifestToRegister);
            _assetResolver.RegisterArchivePack(manifestToRegister.PackId, record.FilePath);
            RebuildCompatibilityGraphAndRefresh();
            SetStatus(Loc.Format("workspace.enabled_pack", record.DisplayName), isError: false);
        }
        else
        {
            _userPackLibrary.SetEnabled(record.Id, false);
            _animationLibrary.UnregisterPack(record.PackId);
            _assetResolver.UnregisterPack(record.PackId);
            RebuildCompatibilityGraphAndRefresh();
            SetStatus(Loc.Format("workspace.disabled_pack", record.DisplayName), isError: false);
        }
    }

    private void PromptImportScenery() => PromptImportScenery(preservePendingViewportSpawn: false);

    private void PromptImportScenery(bool preservePendingViewportSpawn)
    {
        if (!preservePendingViewportSpawn)
            _pendingViewportSpawn = null;

        if (_sceneryFileDialog is null)
        {
            _sceneryFileDialog = new FileDialog
            {
                Title = Loc.T("workspace.import_scenery_title"),
                FileMode = FileDialog.FileModeEnum.OpenFile,
                Access = FileDialog.AccessEnum.Filesystem,
                UseNativeDialog = !_isHeadless && (_appSettingsStore?.Current.UseNativeFileDialogs ?? true),
                Exclusive = true,
                Transient = true,
                Filters = ["*.glb, *.gltf, *.fbx, *.dae ; 3D Scenery (glTF 2.0 / FBX / COLLADA)"],
                Size = new Vector2I(760, 500)
            };
            _sceneryFileDialog.FileSelected += ImportSceneryFromFile;
            _sceneryFileDialog.Canceled += () => _pendingViewportSpawn = null;
            AddChild(_sceneryFileDialog);
        }
        else
        {
            _sceneryFileDialog.UseNativeDialog = !_isHeadless && (_appSettingsStore?.Current.UseNativeFileDialogs ?? true);
        }

        _sceneryFileDialog.PopupCentered();
    }

    private void ImportSceneryFromFile(string filePath)
        => ImportSceneryFromFile(filePath, positionOverride: null);

    private void ImportSceneryFromFile(string filePath, SceneVec3? positionOverride)
    {
        if (RejectEditWhilePlaying())
            return;

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            SetStatus(Loc.Format("workspace.scenery_not_found", filePath), isError: true);
            return;
        }

        var idx = _project.Sceneries.Count + 1;
        var sceneryId = $"scenery_{idx}";
        while (_project.TryGetScenery(sceneryId) is not null)
            sceneryId = $"scenery_{++idx}";

        var displayName = Path.GetFileNameWithoutExtension(filePath);
        if (string.IsNullOrWhiteSpace(displayName))
            displayName = $"Scenery {idx}";

        var fullPath = Path.GetFullPath(filePath);
        _userPropLibrary?.Upsert(fullPath, displayName, ImportedPropRole.Scenery);

        var pending = positionOverride is null ? ConsumePendingViewportSpawn() : null;
        var pos = positionOverride ?? pending?.GroundPosition;
        var transform = pos is SceneVec3 p
            ? new SceneTransform(p, yawDegrees: 0f, scale: 1.0f)
            : SceneTransform.Identity;

        var scenery = new SceneScenery
        {
            SceneryId = sceneryId,
            DisplayName = displayName,
            AssetPath = fullPath,
            Transform = transform,
            Visible = true,
            HideReferenceFloor = true
        };

        _commandHistory.Execute(new AddSceneSceneryCommand(_project, scenery), allowMerge: false);
        _sequencerPanel?.SelectItem(new SequencerSelection(SequencerSelectionKind.SceneScenery, ItemId: sceneryId));
        _assetBrowserPanel?.Refresh();
        SetStatus(Loc.Format("workspace.imported_scenery", displayName, Path.GetFileName(filePath)), isError: false);
    }

    private void SpawnNewCharacterTrack(
        PackCharacterAsset? characterAsset = null,
        SceneVec3? positionOverride = null,
        float? yawOverrideDegrees = null)
    {
        if (RejectEditWhilePlaying())
            return;

        var idx = _addedActorCounter++;
        var trackId = $"char_actor_{idx}";
        var graphId = $"graph_actor_{idx}";

        // Place new actors in an alternating studio arc unless spawned at a 3D viewport cursor position.
        var existingCount = _project.CharacterTracks.Count;
        var side = existingCount % 2 == 0 ? -1f : 1f;
        var ring = (existingCount + 1) / 2;
        var pos = positionOverride ?? new SceneVec3(side * 1.15f * ring, 0f, -0.4f * ring);
        var yaw = yawOverrideDegrees ?? (side < 0f ? 20f : -20f);
        var tint = CharacterAccentPalette[existingCount % CharacterAccentPalette.Length];

        var newGraph = new SceneFlowGraph(graphId);
        newGraph.AddNode(new SceneFlowNode
        {
            NodeId = "n_stand",
            AnimationId = "builtin_starter/idle:stand_relaxed",
            Label = "Relaxed Stand",
            Position = new GraphPosition(AnimationGraphController.DefaultOriginX, AnimationGraphController.DefaultOriginY),
            Parameters = new NodeParameters { DurationSeconds = 1.4f }
        });
        newGraph.AddNode(new SceneFlowNode
        {
            NodeId = "n_wave",
            AnimationId = "builtin_starter/emote:wave_hello",
            Label = "Wave Hello",
            Position = new GraphPosition(
                AnimationGraphController.DefaultOriginX,
                AnimationGraphController.DefaultOriginY + AnimationGraphController.VerticalNodeStepY)
        });
        newGraph.AddLink(new SceneFlowLink { LinkId = "l_init", FromNodeId = "n_stand", ToNodeId = "n_wave" });
        newGraph.SetEntryNode("n_stand");

        var newTrack = new CharacterTrack
        {
            TrackId = trackId,
            DisplayName = characterAsset is not null ? $"{characterAsset.Entry.DisplayName} {idx}" : $"Actor {idx}",
            GraphId = graphId,
            PackId = characterAsset?.PackId ?? "builtin_starter",
            CharacterAssetPath = characterAsset?.Entry.File ?? "characters/humanoid_mannequin.glb",
            BodyTypes = characterAsset?.Entry.BodyTypes is { Count: > 0 } bts ? bts : ["humanoid"],
            StartOffsetSeconds = MathF.Round(_playbackTime, 2),
            InitialTransform = new SceneTransform(pos, yawDegrees: yaw, scale: characterAsset?.Entry.DefaultScale ?? 1.0f),
            TintColor = tint
        };

        _activeCharacterTrackId = trackId;
        _commandHistory.Execute(new AddCharacterTrackCommand(_project, newTrack, newGraph), allowMerge: false);
        _sequencerPanel?.SelectItem(new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: trackId));
        if (positionOverride is not null)
            SetStatus(Loc.Format("viewport_ctx.created_at", newTrack.DisplayName, pos.X, pos.Y, pos.Z), isError: false);
    }

    // -------------------------------------------------------------------------
    // Imported Asset Rename, Missing Asset Locate/Relink, MMD .vpd/.vmd & Folder Import
    // -------------------------------------------------------------------------

    private void SyncUserMotionsPackIntoLibrary()
    {
        _assetResolver.ClearVirtualFiles(UserMmdMotionsPackId);

        if (_userMotionLibrary is null || _userMotionLibrary.Entries.Count == 0)
        {
            _animationLibrary.UnregisterPack(UserMmdMotionsPackId);
            return;
        }

        var animations = new List<ModularAnimation>();
        foreach (var rec in _userMotionLibrary.Entries)
        {
            if (!File.Exists(rec.FilePath))
                continue;

            var ext = Path.GetExtension(rec.FilePath).ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(ext))
                ext = rec.IsPose ? ".vpd" : ".vmd";

            var virtualRelPath = $"clips/{rec.AnimationId}{ext}";
            _assetResolver.RegisterVirtualFile(UserMmdMotionsPackId, virtualRelPath, rec.FilePath);

            var groupId = !string.IsNullOrWhiteSpace(rec.GroupId)
                ? rec.GroupId
                : (rec.IsPose
                    ? "mmd_pose"
                    : (ext is ".vmd"
                        ? "mmd_motion"
                        : ext is ".bvh" ? "bvh_mocap" : "custom_motion"));
            var clipName = !string.IsNullOrWhiteSpace(rec.ClipName)
                ? rec.ClipName
                : Path.GetFileNameWithoutExtension(rec.FilePath);
            var neutralPoints = rec.NeutralPoints is { Count: > 0 } ? rec.NeutralPoints : [0.0f];
            var tags = new List<string> { ext.TrimStart('.'), "imported" };
            if (ext is ".vpd" or ".vmd")
                tags.Add("mmd");
            else if (ext is ".bvh")
                tags.Add("mocap");

            animations.Add(new ModularAnimation
            {
                SchemaVersion = 1,
                PackId = UserMmdMotionsPackId,
                GroupId = groupId,
                AnimationId = rec.AnimationId,
                DisplayName = rec.DisplayName,
                Loop = rec.Loop ?? rec.IsPose,
                MotionMode = rec.MotionMode ?? MotionMode.InPlace,
                Main = new AnimationClipRef(
                    virtualRelPath,
                    clipName,
                    MathF.Max(0.05f, rec.DurationSeconds),
                    TrimStartSeconds: rec.TrimStartSeconds,
                    TrimEndSeconds: rec.TrimEndSeconds),
                NeutralPoints = neutralPoints,
                DefaultBlendSeconds = 0.18f,
                ParentGroups = ["idle", "locomotion", "emote", "mmd_pose", "mmd_motion", "bvh_mocap", "custom_motion"],
                EntryStance = "any",
                ExitStance = "any",
                Tags = tags
            });
        }

        if (animations.Count == 0)
        {
            _animationLibrary.UnregisterPack(UserMmdMotionsPackId);
            return;
        }

        var manifest = new AnimationPackManifest
        {
            SchemaVersion = 1,
            PackId = UserMmdMotionsPackId,
            Name = "Imported Motions & Mocap",
            Version = "1.0.0",
            Author = "User Library",
            License = "Custom",
            Description = "Standalone imported BVH mocap, MMD .vpd/.vmd, and custom glTF/FBX motions.",
            Animations = animations
        };
        _animationLibrary.RegisterOrReplacePack(manifest);
    }

    private void PromptImportMmdMotion()
    {
        if (_motionImportDialog is not null)
        {
            _motionImportDialog.OpenForNewImport();
            return;
        }

        if (_mmdMotionFileDialog is null)
        {
            _mmdMotionFileDialog = new FileDialog
            {
                Title = Loc.T("workspace.import_mmd_title"),
                FileMode = FileDialog.FileModeEnum.OpenFile,
                Access = FileDialog.AccessEnum.Filesystem,
                UseNativeDialog = !_isHeadless && (_appSettingsStore?.Current.UseNativeFileDialogs ?? true),
                Exclusive = true,
                Transient = true,
                Filters = ["*.vpd, *.vmd, *.bvh ; Motion & Pose Files (.bvh, .vmd, .vpd)"],
                Size = new Vector2I(760, 500)
            };
            _mmdMotionFileDialog.FileSelected += path =>
            {
                if (TryImportMmdMotionFile(path, displayNameOverride: null, out var imported, out var err))
                {
                    SyncUserMotionsPackIntoLibrary();
                    RebuildCompatibilityGraphAndRefresh();
                    SetStatus(Loc.Format("workspace.imported_mmd", imported!.FormatLabel, imported.DisplayName, $"{imported.DurationSeconds:0.00}"), isError: false);
                }
                else
                {
                    SetStatus(err ?? Loc.Format("workspace.import_failed", path), isError: true);
                }
            };
            AddChild(_mmdMotionFileDialog);
        }
        else
        {
            _mmdMotionFileDialog.UseNativeDialog = !_isHeadless && (_appSettingsStore?.Current.UseNativeFileDialogs ?? true);
        }

        _mmdMotionFileDialog.PopupCentered();
    }

    private void PromptWebcamMocap()
    {
        _webcamMocapDialog?.OpenDialog();
    }

    private void OnWebcamMocapCaptured(string bvhPath, string clipName, bool openInTrimmer)
    {
        if (string.IsNullOrWhiteSpace(bvhPath) || !File.Exists(bvhPath))
            return;

        if (openInTrimmer && _motionImportDialog is not null)
        {
            _motionImportDialog.OpenForFile(bvhPath, displayNameOverride: clipName, groupOverride: "bvh_mocap");
            SetStatus(Loc.Format("workspace.mocap_captured_trimmer", clipName), isError: false);
            return;
        }

        if (TryImportMmdMotionFile(bvhPath, displayNameOverride: clipName, out var imported, out var err))
        {
            SyncUserMotionsPackIntoLibrary();
            RebuildCompatibilityGraphAndRefresh();
            SetStatus(Loc.Format("workspace.imported_mmd", imported!.FormatLabel, imported.DisplayName, $"{imported.DurationSeconds:0.00}"), isError: false);
        }
        else
        {
            SetStatus(err ?? Loc.Format("workspace.import_failed", bvhPath), isError: true);
        }
    }

    private bool TryImportMmdMotionFile(
        string filePath,
        string? displayNameOverride,
        out ImportedMotionRecord? record,
        out string? error)
    {
        record = null;
        error = null;
        if (_userMotionLibrary is null)
        {
            error = "User motion library is not initialized.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            error = $"File not found: '{filePath}'.";
            return false;
        }

        try
        {
            var fullPath = Path.GetFullPath(filePath);
            if (BvhMotionParser.IsBvhFilePath(fullPath))
            {
                var bvh = BvhMotionParser.ParseFile(fullPath);
                var bvhDisplayName = string.IsNullOrWhiteSpace(displayNameOverride)
                    ? bvh.Name
                    : displayNameOverride.Trim();
                _gltfRigAdapter.InvalidateClipCache(fullPath);
                record = _userMotionLibrary.Upsert(
                    fullPath,
                    bvhDisplayName,
                    bvh.IsPose,
                    bvh.DurationSeconds,
                    "BVH",
                    clipName: bvh.Name,
                    groupId: "bvh_mocap");
                return true;
            }

            var doc = MmdMotionParser.ParseFile(fullPath);
            var displayName = string.IsNullOrWhiteSpace(displayNameOverride)
                ? doc.Name
                : displayNameOverride.Trim();
            var formatLabel = doc.Format == MmdMotionFormat.Vpd ? "VPD" : "VMD";
            _gltfRigAdapter.InvalidateClipCache(fullPath);
            record = _userMotionLibrary.Upsert(fullPath, displayName, doc.IsPose, doc.DurationSeconds, formatLabel);
            return true;
        }
        catch (Exception ex)
        {
            error = $"Failed to parse motion '{Path.GetFileName(filePath)}': {ex.Message}";
            return false;
        }
    }

    private void PromptTrimImportedMotion(ImportedMotionRecord record)
    {
        _motionImportDialog?.OpenForEditRecord(record);
    }

    private void OnMotionImportedFromTrimmer(MotionImportDialog.ImportedMotionSpec spec)
    {
        if (_userMotionLibrary is null)
            return;

        _gltfRigAdapter.InvalidateClipCache(spec.FilePath);
        var saved = _userMotionLibrary.Upsert(
            filePath: spec.FilePath,
            displayName: spec.DisplayName,
            isPose: spec.IsPose,
            durationSeconds: spec.EffectiveDurationSeconds,
            formatLabel: spec.FormatLabel,
            clipName: spec.ClipName,
            sourceDurationSeconds: spec.SourceDurationSeconds,
            trimStartSeconds: spec.TrimStartSeconds,
            trimEndSeconds: spec.TrimEndSeconds,
            loop: spec.Loop,
            neutralPoints: spec.NeutralPoints,
            groupId: spec.GroupId,
            motionMode: spec.MotionMode,
            existingRecordId: spec.ExistingRecordId);

        SyncUserMotionsPackIntoLibrary();
        RebuildCompatibilityGraphAndRefresh();

        if (spec.AddToGraphImmediately && _graphController is not null)
        {
            var animId = $"{UserMmdMotionsPackId}/{saved.GroupId ?? (saved.IsPose ? "mmd_pose" : "custom_motion")}:{saved.AnimationId}";
            if (_animationLibrary.TryGetAnimation(animId, out _))
                _graphController.AddAnimationNode(animId, connectFromSelected: _graphController.SelectedNodeId is not null);
        }

        SetStatus(Loc.Format("clip_trimmer.saved_status", saved.FormatLabel, saved.DisplayName, $"{saved.DurationSeconds:0.00}"), isError: false);
    }

    private void PromptRemapCharacterTrackBones(string trackId)
    {
        if (RejectEditWhilePlaying() || _boneRemapperDialog is null || _characterStage is null)
            return;

        if (_project.TryGetCharacterTrack(trackId) is not CharacterTrack track)
            return;

        var modelPath = _characterStage.ResolveCharacterModelPath(track);
        var ok = _boneRemapperDialog.OpenForModel(
            track.DisplayName,
            modelPath,
            track.BoneMappingOverrides,
            onApply: newOverrides =>
            {
                if (_project.TryGetCharacterTrack(trackId) is not CharacterTrack current)
                    return;

                var updated = current with { BoneMappingOverrides = newOverrides };
                _commandHistory.Execute(new UpdateCharacterTrackCommand(_project, updated), allowMerge: false);
                var count = newOverrides?.Count ?? 0;
                SetStatus(
                    count > 0
                        ? Loc.Format("bone_remap.applied_track_status", current.DisplayName, count)
                        : Loc.Format("bone_remap.reset_track_status", current.DisplayName),
                    isError: false);
            },
            out var err);

        if (!ok && !string.IsNullOrWhiteSpace(err))
            SetStatus(err, isError: true);
    }

    private void PromptRemapImportedCharacter(ImportedCharacterRecord record)
    {
        if (_boneRemapperDialog is null)
            return;

        var ok = _boneRemapperDialog.OpenForModel(
            record.DisplayName,
            record.FilePath,
            record.BoneMappingOverrides,
            onApply: newOverrides =>
            {
                var updatedRec = _userCharacterLibrary?.UpdateBoneMappingOverrides(record.Id, newOverrides);
                if (updatedRec is null)
                    return;

                // Propagate updated overrides to any scene character track referencing this exact custom model path.
                var sceneUpdated = false;
                foreach (var track in _project.CharacterTracks.ToArray())
                {
                    if (string.Equals(track.CharacterAssetPath, updatedRec.FilePath, StringComparison.OrdinalIgnoreCase))
                    {
                        _project.UpdateCharacterTrack(track with { BoneMappingOverrides = newOverrides });
                        sceneUpdated = true;
                    }
                }

                if (sceneUpdated)
                    RebuildAndSyncAll(emitStartupLogs: false);

                _assetBrowserPanel?.Refresh();
                var count = newOverrides?.Count ?? 0;
                SetStatus(
                    count > 0
                        ? Loc.Format("bone_remap.applied_library_status", updatedRec.DisplayName, count)
                        : Loc.Format("bone_remap.reset_library_status", updatedRec.DisplayName),
                    isError: false);
            },
            out var err);

        if (!ok && !string.IsNullOrWhiteSpace(err))
            SetStatus(err, isError: true);
    }

    private void PromptRenameImportedCharacter(ImportedCharacterRecord record)
    {
        PromptTextDialog(
            title: Loc.T("workspace.rename_char_title"),
            promptLabel: Loc.T("workspace.rename_char_prompt"),
            initialValue: record.DisplayName,
            onConfirm: newName =>
            {
                if (_userCharacterLibrary is not null && _userCharacterLibrary.Rename(record.Id, newName))
                {
                    _assetBrowserPanel?.Refresh();
                    SetStatus(Loc.Format("workspace.renamed_char", newName.Trim()), isError: false);
                }
            });
    }

    private void PromptRenameImportedProp(ImportedPropRecord record)
    {
        PromptTextDialog(
            title: Loc.T("workspace.rename_prop_title"),
            promptLabel: Loc.T("workspace.rename_prop_prompt"),
            initialValue: record.DisplayName,
            onConfirm: newName =>
            {
                if (_userPropLibrary is not null && _userPropLibrary.Rename(record.Id, newName))
                {
                    _assetBrowserPanel?.Refresh();
                    SetStatus(Loc.Format("workspace.renamed_prop", newName.Trim()), isError: false);
                }
            });
    }

    private void PromptRenameImportedPack(ImportedPackRecord record)
    {
        PromptTextDialog(
            title: Loc.T("workspace.rename_pack_title"),
            promptLabel: Loc.T("workspace.rename_pack_prompt"),
            initialValue: record.DisplayName,
            onConfirm: newName =>
            {
                var trimmed = newName.Trim();
                if (string.IsNullOrWhiteSpace(trimmed))
                    return;

                if (_userPackLibrary is not null && _userPackLibrary.Rename(record.Id, trimmed))
                {
                    if (_animationLibrary.Packs.TryGetValue(record.PackId, out var loadedPack))
                        _animationLibrary.RegisterOrReplacePack(loadedPack with { Name = trimmed });

                    _assetBrowserPanel?.Refresh();
                    SetStatus(Loc.Format("workspace.renamed_pack", trimmed), isError: false);
                }
            });
    }

    private void PromptRenameImportedMotion(ImportedMotionRecord record)
    {
        PromptTextDialog(
            title: Loc.T("workspace.rename_motion_title"),
            promptLabel: Loc.T("workspace.rename_motion_prompt"),
            initialValue: record.DisplayName,
            onConfirm: newName =>
            {
                if (_userMotionLibrary is not null && _userMotionLibrary.Rename(record.Id, newName))
                {
                    SyncUserMotionsPackIntoLibrary();
                    RebuildCompatibilityGraphAndRefresh();
                    SetStatus(Loc.Format("workspace.renamed_motion", newName.Trim()), isError: false);
                }
            });
    }

    private void RemoveImportedMotionFromLibrary(ImportedMotionRecord record)
    {
        if (_userMotionLibrary is not null && _userMotionLibrary.Remove(record.Id))
        {
            _gltfRigAdapter.InvalidateClipCache(record.FilePath);
            SyncUserMotionsPackIntoLibrary();
            RebuildCompatibilityGraphAndRefresh();
            SetStatus(Loc.Format("workspace.removed_motion", record.DisplayName), isError: false);
        }
    }

    private void OpenLocateFileDialog(string title, string[] filters, string oldFilePath, Action<string> onLocated)
    {
        if (_locateFileDialog is null)
        {
            _locateFileDialog = new FileDialog
            {
                FileMode = FileDialog.FileModeEnum.OpenFile,
                Access = FileDialog.AccessEnum.Filesystem,
                Exclusive = true,
                Transient = true,
                Size = new Vector2I(760, 500)
            };
            _locateFileDialog.FileSelected += path =>
            {
                var cb = _pendingLocateCallback;
                _pendingLocateCallback = null;
                cb?.Invoke(path);
            };
            _locateFileDialog.Canceled += () => _pendingLocateCallback = null;
            AddChild(_locateFileDialog);
        }

        _locateFileDialog.Title = title;
        _locateFileDialog.Filters = filters;
        _locateFileDialog.UseNativeDialog = !_isHeadless && (_appSettingsStore?.Current.UseNativeFileDialogs ?? true);
        var oldDir = Path.GetDirectoryName(oldFilePath);
        if (!string.IsNullOrWhiteSpace(oldDir) && Directory.Exists(oldDir))
            _locateFileDialog.CurrentDir = oldDir;

        _pendingLocateCallback = onLocated;
        _locateFileDialog.PopupCentered();
    }

    private void PromptLocateImportedCharacter(ImportedCharacterRecord record)
    {
        OpenLocateFileDialog(
            $"Locate Character: {record.DisplayName}",
            ["*.glb, *.gltf, *.vrm, *.fbx, *.pmx, *.pmd, *.dae ; Character Models"],
            record.FilePath,
            newPath =>
            {
                if (_userCharacterLibrary is null || !File.Exists(newPath))
                    return;

                var oldPath = record.FilePath;
                var fullNew = Path.GetFullPath(newPath);
                string? formatLabel = null;
                try
                {
                    var mapping = _rigAdapter.InspectRig(fullNew);
                    formatLabel = !string.IsNullOrWhiteSpace(mapping.VrmVersionLabel)
                        ? mapping.VrmVersionLabel
                        : mapping.FormatName;
                }
                catch (Exception)
                {
                    // Keep extension fallback format label if inspection fails.
                }

                var updated = _userCharacterLibrary.Relink(record.Id, fullNew, formatLabel);
                if (updated is null)
                    return;

                // Also relink any character track in the active scene that referenced the missing path.
                var sceneUpdated = false;
                foreach (var track in _project.CharacterTracks.ToArray())
                {
                    if (string.Equals(track.CharacterAssetPath, oldPath, StringComparison.OrdinalIgnoreCase))
                    {
                        _project.UpdateCharacterTrack(track with { CharacterAssetPath = fullNew });
                        sceneUpdated = true;
                    }
                }

                if (sceneUpdated)
                    RebuildAndSyncAll(emitStartupLogs: false);

                _assetBrowserPanel?.Refresh();
                SetStatus(Loc.Format("workspace.relinked_char", updated.DisplayName, Path.GetFileName(fullNew)), isError: false);
            });
    }

    private void PromptLocateImportedProp(ImportedPropRecord record)
    {
        OpenLocateFileDialog(
            $"Locate Prop / Scenery: {record.DisplayName}",
            ["*.glb, *.gltf, *.fbx, *.dae ; 3D Props & Scenery (glTF / FBX / COLLADA)"],
            record.FilePath,
            newPath =>
            {
                if (_userPropLibrary is null || !File.Exists(newPath))
                    return;

                var oldPath = record.FilePath;
                var fullNew = Path.GetFullPath(newPath);
                var updated = _userPropLibrary.Relink(record.Id, fullNew);
                if (updated is null)
                    return;

                var sceneUpdated = false;
                foreach (var prop in _project.Props.ToArray())
                {
                    if (!string.IsNullOrWhiteSpace(prop.CustomAssetPath) &&
                        string.Equals(prop.CustomAssetPath, oldPath, StringComparison.OrdinalIgnoreCase))
                    {
                        _project.UpdateProp(prop with { CustomAssetPath = fullNew });
                        sceneUpdated = true;
                    }
                }

                foreach (var scenery in _project.Sceneries.ToArray())
                {
                    if (string.Equals(scenery.AssetPath, oldPath, StringComparison.OrdinalIgnoreCase))
                    {
                        _project.UpdateScenery(scenery with { AssetPath = fullNew });
                        sceneUpdated = true;
                    }
                }

                if (sceneUpdated)
                    RebuildAndSyncAll(emitStartupLogs: false);

                _assetBrowserPanel?.Refresh();
                SetStatus(Loc.Format("workspace.relinked_asset", updated.DisplayName, Path.GetFileName(fullNew)), isError: false);
            });
    }

    private void PromptLocateImportedPack(ImportedPackRecord record)
    {
        OpenLocateFileDialog(
            $"Locate Pack: {record.DisplayName}",
            ["*.mrpack, *.mranim ; Modular Render Animation Packs"],
            record.FilePath,
            newPath =>
            {
                if (_userPackLibrary is null || !File.Exists(newPath))
                    return;

                var fullNew = Path.GetFullPath(newPath);
                var loadResult = AnimationPackLoader.LoadFromArchive(fullNew, verifyReferencedFiles: true);
                if (!loadResult.IsSuccess || loadResult.Manifest is null)
                {
                    SetStatus(Loc.Format("workspace.load_pack_failed", Path.GetFileName(fullNew), string.Join("; ", loadResult.Errors)), isError: true);
                    return;
                }

                if (!_builtinPackIds.Contains(record.PackId) &&
                    !string.Equals(record.PackId, loadResult.Manifest.PackId, StringComparison.Ordinal))
                {
                    _animationLibrary.UnregisterPack(record.PackId);
                    _assetResolver.UnregisterPack(record.PackId);
                }

                var manifest = !string.IsNullOrWhiteSpace(record.DisplayName)
                    ? loadResult.Manifest with { Name = record.DisplayName }
                    : loadResult.Manifest;

                _animationLibrary.RegisterOrReplacePack(manifest);
                _assetResolver.RegisterArchivePack(manifest.PackId, fullNew);
                _userPackLibrary.Relink(
                    record.Id,
                    fullNew,
                    manifest.PackId,
                    manifest.Version,
                    manifest.Animations.Count,
                    manifest.Characters.Count);

                RebuildCompatibilityGraphAndRefresh();
                SetStatus(Loc.Format("workspace.relinked_pack", manifest.Name, Path.GetFileName(fullNew)), isError: false);
            });
    }

    private void PromptLocateImportedMotion(ImportedMotionRecord record)
    {
        OpenLocateFileDialog(
            $"Locate Motion / Pose: {record.DisplayName}",
            ["*.bvh, *.vpd, *.vmd ; Motion / Pose Files (.bvh, .vmd, .vpd)"],
            record.FilePath,
            newPath =>
            {
                if (_userMotionLibrary is null || !File.Exists(newPath))
                    return;

                try
                {
                    var fullNew = Path.GetFullPath(newPath);
                    bool isPose;
                    float durationSeconds;
                    string formatLabel;
                    if (BvhMotionParser.IsBvhFilePath(fullNew))
                    {
                        var bvh = BvhMotionParser.ParseFile(fullNew);
                        isPose = bvh.IsPose;
                        durationSeconds = bvh.DurationSeconds;
                        formatLabel = "BVH";
                    }
                    else
                    {
                        var doc = MmdMotionParser.ParseFile(fullNew);
                        isPose = doc.IsPose;
                        durationSeconds = doc.DurationSeconds;
                        formatLabel = doc.Format == MmdMotionFormat.Vpd ? "VPD" : "VMD";
                    }

                    _gltfRigAdapter.InvalidateClipCache(record.FilePath);
                    _gltfRigAdapter.InvalidateClipCache(fullNew);
                    var updated = _userMotionLibrary.Relink(record.Id, fullNew, isPose, durationSeconds, formatLabel);
                    if (updated is null)
                        return;

                    SyncUserMotionsPackIntoLibrary();
                    RebuildCompatibilityGraphAndRefresh();
                    SetStatus(Loc.Format("workspace.relinked_asset", updated.DisplayName, Path.GetFileName(fullNew)), isError: false);
                }
                catch (Exception ex)
                {
                    SetStatus(Loc.Format("workspace.relink_mmd_failed", ex.Message), isError: true);
                }
            });
    }

    // --- Reusable Scene Prefabs & Shot Presets (Step 6.8) ---

    private void OpenSaveScenePrefabDialog(
        ScenePrefabKind initialKind,
        string? preferredShotId = null,
        string? preferredCharacterTrackId = null)
    {
        _saveScenePrefabDialog?.OpenForProject(
            _project,
            initialKind,
            preferredShotId: preferredShotId,
            preferredCharacterTrackId: preferredCharacterTrackId ?? _activeCharacterTrackId);
    }

    private void OnScenePrefabSavedToLibrary(ScenePrefabDocument doc)
    {
        if (_userScenePrefabLibrary is null)
            return;

        try
        {
            var saved = _userScenePrefabLibrary.Upsert(doc);
            _assetBrowserPanel?.Refresh();
            _assetBrowserPanel?.SelectPrefabsTab();
            var msg = Loc.Format("prefabs.status_saved", saved.Name);
            SetStatus(msg, isError: false);
            _notificationsPanel?.Push(NotificationLevel.Success, Loc.T("prefabs.notif_title"), msg);
        }
        catch (Exception ex)
        {
            SetStatus(Loc.Format("prefabs.status_save_failed", ex.Message), isError: true);
        }
    }

    private void OnScenePrefabExportedToFile(ScenePrefabDocument doc, string outputPath)
    {
        try
        {
            doc.SaveToFile(outputPath);
            var msg = Loc.Format("prefabs.status_exported", doc.Name, Path.GetFileName(outputPath));
            SetStatus(msg, isError: false);
            _notificationsPanel?.Push(
                NotificationLevel.Success,
                Loc.T("prefabs.notif_title"),
                msg,
                revealPath: Path.GetDirectoryName(outputPath));
        }
        catch (Exception ex)
        {
            SetStatus(Loc.Format("prefabs.status_export_failed", ex.Message), isError: true);
        }
    }

    private void ApplyScenePrefab(ScenePrefabDocument prefab, ScenePrefabApplyMode mode)
    {
        if (RejectEditWhilePlaying())
            return;

        try
        {
            var plan = ScenePrefabApplier.BuildApplyPlan(
                _project,
                prefab,
                new ScenePrefabApplyOptions
                {
                    Mode = mode,
                    PlayheadTimeSeconds = _playbackTime,
                    ActiveCharacterTrackId = _activeCharacterTrackId,
                    FallbackCharacterAssetPath = "characters/humanoid_mannequin.glb",
                    FallbackCharacterPackId = "builtin_starter"
                });

            if (plan.PrimaryCharacterTrackId is string charId)
                _activeCharacterTrackId = charId;

            _commandHistory.Execute(plan.Command, allowMerge: false);

            // Sync active graph & timeline selection cleanly to the applied item
            if (plan.PrimaryCharacterTrackId is string selCharId)
            {
                SwitchActiveGraph(selCharId, null);
                _sequencerPanel?.SelectItem(new SequencerSelection(SequencerSelectionKind.CharacterTrack, TrackId: selCharId));
            }
            else if (plan.PrimaryShotId is string selShotId)
            {
                _pilotFreeOrbit = false;
                UpdateCameraModeButton();
                _sequencerPanel?.SetCameraFollowToggleVisual(true);
                _sequencerPanel?.SelectItem(new SequencerSelection(SequencerSelectionKind.CameraShot, ItemId: selShotId));
            }
            else if (plan.PrimaryPropId is string selPropId)
            {
                _sequencerPanel?.SelectItem(new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: selPropId));
            }
            else if (plan.PrimaryLightId is string selLightId)
            {
                _sequencerPanel?.SelectItem(new SequencerSelection(SequencerSelectionKind.SceneLight, ItemId: selLightId));
            }

            if (plan.EnvironmentUpdated)
                UpdateLookbookToolbarVisuals(_project.EnvironmentTrack.DefaultPreset);

            var msg = Loc.Format("prefabs.status_applied", prefab.Name, prefab.BuildContentsSummary());
            SetStatus(msg, isError: false);
            _notificationsPanel?.Push(NotificationLevel.Success, Loc.T("prefabs.notif_title"), msg);
        }
        catch (Exception ex)
        {
            SetStatus(Loc.Format("prefabs.status_apply_failed", prefab.Name, ex.Message), isError: true);
        }
    }

    private void PromptImportScenePrefab()
    {
        if (_importPrefabFileDialog is null)
        {
            _importPrefabFileDialog = new FileDialog
            {
                Title = Loc.T("prefabs.import_file_title"),
                FileMode = FileDialog.FileModeEnum.OpenFile,
                Access = FileDialog.AccessEnum.Filesystem,
                UseNativeDialog = !_isHeadless && (_appSettingsStore?.Current.UseNativeFileDialogs ?? true),
                Exclusive = true,
                Transient = true,
                Filters = [$"*{ScenePrefabDocument.FileExtension} ; Modular Render Scene Prefabs"],
                Size = new Vector2I(740, 480)
            };
            _importPrefabFileDialog.FileSelected += ImportScenePrefabFromFile;
            AddChild(_importPrefabFileDialog);
        }
        else
        {
            _importPrefabFileDialog.UseNativeDialog = !_isHeadless && (_appSettingsStore?.Current.UseNativeFileDialogs ?? true);
        }

        _importPrefabFileDialog.PopupCentered();
    }

    private void ImportScenePrefabFromFile(string filePath)
    {
        if (_userScenePrefabLibrary is null || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return;

        try
        {
            var imported = _userScenePrefabLibrary.ImportFromFile(filePath);
            _assetBrowserPanel?.Refresh();
            _assetBrowserPanel?.SelectPrefabsTab();
            var msg = Loc.Format("prefabs.status_imported", imported.Name, Path.GetFileName(filePath));
            SetStatus(msg, isError: false);
            _notificationsPanel?.Push(NotificationLevel.Success, Loc.T("prefabs.notif_title"), msg);
        }
        catch (Exception ex)
        {
            SetStatus(Loc.Format("prefabs.status_import_failed", Path.GetFileName(filePath), ex.Message), isError: true);
        }
    }

    private void PromptExportScenePrefab(ScenePrefabDocument prefab)
    {
        _pendingExportPrefab = prefab;
        if (_exportPrefabFileDialog is null)
        {
            _exportPrefabFileDialog = new FileDialog
            {
                Title = Loc.T("prefabs.export_file_title"),
                FileMode = FileDialog.FileModeEnum.SaveFile,
                Access = FileDialog.AccessEnum.Filesystem,
                UseNativeDialog = !_isHeadless && (_appSettingsStore?.Current.UseNativeFileDialogs ?? true),
                Exclusive = true,
                Transient = true,
                Filters = [$"*{ScenePrefabDocument.FileExtension} ; Modular Render Scene Prefabs"],
                Size = new Vector2I(740, 480)
            };
            _exportPrefabFileDialog.FileSelected += path =>
            {
                if (_pendingExportPrefab is null)
                    return;
                var target = _pendingExportPrefab;
                _pendingExportPrefab = null;
                var normalized = path.EndsWith(ScenePrefabDocument.FileExtension, StringComparison.OrdinalIgnoreCase)
                    ? path
                    : $"{path}{ScenePrefabDocument.FileExtension}";
                OnScenePrefabExportedToFile(target, normalized);
            };
            AddChild(_exportPrefabFileDialog);
        }
        else
        {
            _exportPrefabFileDialog.UseNativeDialog = !_isHeadless && (_appSettingsStore?.Current.UseNativeFileDialogs ?? true);
        }

        var invalid = Path.GetInvalidFileNameChars();
        var stemChars = prefab.Name.Trim().Select(c => Array.IndexOf(invalid, c) >= 0 || char.IsWhiteSpace(c) ? '_' : c).ToArray();
        var stem = new string(stemChars).Trim('_');
        _exportPrefabFileDialog.CurrentFile = (string.IsNullOrWhiteSpace(stem) ? "scene_prefab" : stem.ToLowerInvariant()) + ScenePrefabDocument.FileExtension;
        _exportPrefabFileDialog.PopupCentered();
    }

    private void PromptRenameScenePrefab(ScenePrefabDocument prefab)
    {
        if (prefab.IsBuiltIn || _userScenePrefabLibrary is null)
            return;

        PromptTextDialog(
            Loc.T("prefabs.rename_title"),
            Loc.T("prefabs.rename_prompt"),
            prefab.Name,
            newName =>
            {
                if (_userScenePrefabLibrary.Rename(prefab.PrefabId, newName))
                {
                    _assetBrowserPanel?.Refresh();
                    SetStatus(Loc.Format("prefabs.status_renamed", newName.Trim()), isError: false);
                }
            });
    }

    private void DuplicateScenePrefab(ScenePrefabDocument prefab)
    {
        if (_userScenePrefabLibrary is null)
            return;

        var copy = _userScenePrefabLibrary.Duplicate(prefab.PrefabId);
        if (copy is not null)
        {
            _assetBrowserPanel?.Refresh();
            SetStatus(Loc.Format("prefabs.status_duplicated", copy.Name), isError: false);
        }
    }

    private void RemoveScenePrefab(ScenePrefabDocument prefab)
    {
        if (prefab.IsBuiltIn || _userScenePrefabLibrary is null)
            return;

        if (_userScenePrefabLibrary.Remove(prefab.PrefabId))
        {
            _assetBrowserPanel?.Refresh();
            SetStatus(Loc.Format("prefabs.status_removed", prefab.Name), isError: false);
        }
    }

    private void OpenCommunityMarketplace()
    {
        _communityMarketplaceDialog?.OpenMarketplace();
    }

    private void OnMarketplaceItemInstalled(InstalledMarketplaceItemRecord record)
    {
        if (string.IsNullOrWhiteSpace(record.LocalPath) || !File.Exists(record.LocalPath))
            return;

        switch (record.Category)
        {
            case MarketplaceCategory.Pack:
            {
                var loadResult = AnimationPackLoader.LoadFromArchive(record.LocalPath, verifyReferencedFiles: true);
                if (loadResult.IsSuccess && loadResult.Manifest is not null)
                {
                    _animationLibrary.RegisterOrReplacePack(loadResult.Manifest);
                    _assetResolver.RegisterArchivePack(loadResult.Manifest.PackId, record.LocalPath);
                    RememberImportedPackArchive(record.LocalPath, loadResult.Manifest);
                    RebuildCompatibilityGraphAndRefresh();
                }
                break;
            }
            case MarketplaceCategory.Model:
            {
                var ext = Path.GetExtension(record.LocalPath).TrimStart('.').ToUpperInvariant();
                _userCharacterLibrary?.Upsert(
                    record.LocalPath,
                    record.Name,
                    scale: 1.0f,
                    bodyTypes: [],
                    formatLabel: string.IsNullOrWhiteSpace(ext) ? "MODEL" : ext);
                _assetBrowserPanel?.Refresh();
                break;
            }
            case MarketplaceCategory.Animation:
            {
                if (record.LocalPath.EndsWith(".mranim", StringComparison.OrdinalIgnoreCase))
                {
                    var loadResult = AnimationPackLoader.LoadFromArchive(record.LocalPath, verifyReferencedFiles: true);
                    if (loadResult.IsSuccess && loadResult.Manifest is not null)
                    {
                        _animationLibrary.RegisterOrReplacePack(loadResult.Manifest);
                        _assetResolver.RegisterArchivePack(loadResult.Manifest.PackId, record.LocalPath);
                        RememberImportedPackArchive(record.LocalPath, loadResult.Manifest);
                        RebuildCompatibilityGraphAndRefresh();
                    }
                }
                else if (TryImportMmdMotionFile(record.LocalPath, record.Name, out _, out _))
                {
                    SyncUserMotionsPackIntoLibrary();
                    RebuildCompatibilityGraphAndRefresh();
                }
                break;
            }
            case MarketplaceCategory.Prop:
            {
                if (record.LocalPath.EndsWith(ScenePrefabDocument.FileExtension, StringComparison.OrdinalIgnoreCase))
                {
                    ImportScenePrefabFromFile(record.LocalPath);
                }
                else
                {
                    var ext = Path.GetExtension(record.LocalPath).TrimStart('.').ToUpperInvariant();
                    _userPropLibrary?.Upsert(
                        record.LocalPath,
                        record.Name,
                        ImportedPropRole.Prop,
                        scale: 1.0f,
                        formatLabel: string.IsNullOrWhiteSpace(ext) ? "PROP" : ext);
                    _assetBrowserPanel?.Refresh();
                }
                break;
            }
            case MarketplaceCategory.Prefab:
            {
                if (record.LocalPath.EndsWith(ScenePrefabDocument.FileExtension, StringComparison.OrdinalIgnoreCase))
                    ImportScenePrefabFromFile(record.LocalPath);
                break;
            }
            case MarketplaceCategory.Theme:
            {
                var themesDir = AppPaths.GetUserThemesDirectory();
                Directory.CreateDirectory(themesDir);
                var dest = Path.Combine(themesDir, Path.GetFileName(record.LocalPath));
                File.Copy(record.LocalPath, dest, overwrite: true);
                break;
            }
            case MarketplaceCategory.Scene:
            {
                if (record.LocalPath.EndsWith(ScenePrefabDocument.FileExtension, StringComparison.OrdinalIgnoreCase))
                    ImportScenePrefabFromFile(record.LocalPath);
                else if (record.LocalPath.EndsWith(".mrender", StringComparison.OrdinalIgnoreCase))
                    _recentProjects?.Record(record.Name, record.LocalPath);
                break;
            }
        }

        SetStatus(Loc.Format("marketplace.workspace_installed_status", record.Name, record.InstalledVersion), isError: false);
    }

    private void OnMarketplaceItemUninstalled(InstalledMarketplaceItemRecord record)
    {
        switch (record.Category)
        {
            case MarketplaceCategory.Pack:
            case MarketplaceCategory.Animation when record.LocalPath.EndsWith(".mranim", StringComparison.OrdinalIgnoreCase):
            {
                if (_userPackLibrary is not null)
                {
                    var match = _userPackLibrary.Entries.FirstOrDefault(e =>
                        string.Equals(e.FilePath, record.LocalPath, StringComparison.OrdinalIgnoreCase));
                    if (match is not null)
                        RemoveImportedPackFromLibrary(match);
                }
                break;
            }
            case MarketplaceCategory.Model:
            {
                if (_userCharacterLibrary?.Remove(record.LocalPath) == true)
                    _assetBrowserPanel?.Refresh();
                break;
            }
            case MarketplaceCategory.Prop:
            {
                if (_userPropLibrary?.Remove(record.LocalPath) == true)
                    _assetBrowserPanel?.Refresh();
                break;
            }
            case MarketplaceCategory.Theme:
            {
                var themeFile = Path.Combine(AppPaths.GetUserThemesDirectory(), Path.GetFileName(record.LocalPath));
                if (File.Exists(themeFile))
                    File.Delete(themeFile);
                break;
            }
            case MarketplaceCategory.Animation:
            {
                if (_userMotionLibrary is not null)
                {
                    var match = _userMotionLibrary.Entries.FirstOrDefault(e =>
                        string.Equals(e.FilePath, record.LocalPath, StringComparison.OrdinalIgnoreCase));
                    if (match is not null && _userMotionLibrary.Remove(match.Id))
                    {
                        SyncUserMotionsPackIntoLibrary();
                        RebuildCompatibilityGraphAndRefresh();
                    }
                }
                break;
            }
        }

        SetStatus(Loc.Format("marketplace.workspace_uninstalled_status", record.Name), isError: false);
    }

    private void OnMarketplaceOpenSceneRequested(InstalledMarketplaceItemRecord record)
    {
        if (string.IsNullOrWhiteSpace(record.LocalPath) || !File.Exists(record.LocalPath))
            return;

        _communityMarketplaceDialog?.Hide();
        _packageController?.OpenProjectFromPath(record.LocalPath);
    }
}
