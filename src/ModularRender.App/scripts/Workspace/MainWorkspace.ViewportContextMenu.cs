using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.App.UI;
using ModularRender.Core.Interactions;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;

namespace ModularRender.App;

public partial class MainWorkspace
{
    private const int ViewportCtxMaxLibraryItems = 15;
    private const int ViewportCtxImportCustomCharId = 9001;
    private const int ViewportCtxImportCustomPropId = 9002;
    private const int ViewportCtxImportLiquidCacheId = 9003;
    private const int ViewportCtxImportSceneryId = 9004;
    private const int ViewportCtxUserCharIdBase = 1000;
    private const int ViewportCtxUserPropIdBase = 2000;
    private const int ViewportCtxUserSceneryIdBase = 3000;

    private PopupMenu? _viewportCreateMenu;
    private PopupMenu? _viewportCharSubmenu;
    private PopupMenu? _viewportPropSubmenu;
    private PopupMenu? _viewportVfxSubmenu;
    private PopupMenu? _viewportLightSubmenu;
    private PopupMenu? _viewportScenerySubmenu;

    private readonly List<PackCharacterAsset> _viewportMenuPackChars = [];
    private readonly List<ImportedCharacterRecord> _viewportMenuUserChars = [];
    private readonly List<ImportedPropRecord> _viewportMenuUserProps = [];
    private readonly List<ImportedPropRecord> _viewportMenuUserSceneries = [];

    private ViewportPlacementResult _viewportMenuPlacement;
    private ViewportPlacementResult? _pendingViewportSpawn;

    private Node3D? _viewportPlacementMarkerRoot;
    private StandardMaterial3D? _viewportPlacementMarkerMat;

    private void InitializeViewportContextMenu(SubViewportContainer viewportContainer, SubViewport sceneViewport)
    {
        _viewportContainer = viewportContainer;

        _viewportCreateMenu = new PopupMenu { Name = "ViewportCreateContextMenu" };
        _viewportCreateMenu.PopupHide += HideViewportPlacementMarker;

        _viewportCharSubmenu = new PopupMenu { Name = "ViewportCreateCharSubmenu" };
        _viewportCharSubmenu.IdPressed += OnViewportCharSubmenuIdPressed;
        _viewportCreateMenu.AddChild(_viewportCharSubmenu);

        _viewportPropSubmenu = new PopupMenu { Name = "ViewportCreatePropSubmenu" };
        _viewportPropSubmenu.IdPressed += OnViewportPropSubmenuIdPressed;
        _viewportCreateMenu.AddChild(_viewportPropSubmenu);

        _viewportVfxSubmenu = new PopupMenu { Name = "ViewportCreateVfxSubmenu" };
        _viewportVfxSubmenu.IdPressed += OnViewportVfxSubmenuIdPressed;
        _viewportCreateMenu.AddChild(_viewportVfxSubmenu);

        _viewportLightSubmenu = new PopupMenu { Name = "ViewportCreateLightSubmenu" };
        _viewportLightSubmenu.IdPressed += OnViewportLightSubmenuIdPressed;
        _viewportCreateMenu.AddChild(_viewportLightSubmenu);

        _viewportScenerySubmenu = new PopupMenu { Name = "ViewportCreateScenerySubmenu" };
        _viewportScenerySubmenu.IdPressed += OnViewportScenerySubmenuIdPressed;
        _viewportCreateMenu.AddChild(_viewportScenerySubmenu);

        AddChild(_viewportCreateMenu);

        BuildViewportPlacementMarker(sceneViewport);
    }

    private void BuildViewportPlacementMarker(SubViewport sceneViewport)
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        _viewportPlacementMarkerRoot = new Node3D
        {
            Name = "ViewportPlacementMarker",
            Visible = false
        };

        _viewportPlacementMarkerMat = new StandardMaterial3D
        {
            AlbedoColor = palette.AccentPrimary,
            EmissionEnabled = true,
            Emission = palette.AccentPrimary,
            EmissionEnergyMultiplier = 1.35f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            NoDepthTest = true
        };

        var mesh = new ImmediateMesh();
        mesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        const int segments = 32;
        const float radius = 0.28f;
        for (var i = 0; i < segments; i++)
        {
            var a0 = (i / (float)segments) * MathF.Tau;
            var a1 = ((i + 1) / (float)segments) * MathF.Tau;
            mesh.SurfaceAddVertex(new Vector3(MathF.Cos(a0) * radius, 0f, MathF.Sin(a0) * radius));
            mesh.SurfaceAddVertex(new Vector3(MathF.Cos(a1) * radius, 0f, MathF.Sin(a1) * radius));
        }

        const float cross = 0.38f;
        mesh.SurfaceAddVertex(new Vector3(-cross, 0f, 0f));
        mesh.SurfaceAddVertex(new Vector3(cross, 0f, 0f));
        mesh.SurfaceAddVertex(new Vector3(0f, 0f, -cross));
        mesh.SurfaceAddVertex(new Vector3(0f, 0f, cross));
        mesh.SurfaceEnd();

        var markerMesh = new MeshInstance3D
        {
            Name = "PlacementReticleLines",
            Mesh = mesh,
            MaterialOverride = _viewportPlacementMarkerMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        _viewportPlacementMarkerRoot.AddChild(markerMesh);
        sceneViewport.AddChild(_viewportPlacementMarkerRoot);
    }

    private void RefreshViewportPlacementMarkerTheme(WorkspaceThemePalette palette)
    {
        if (_viewportPlacementMarkerMat is null)
            return;

        _viewportPlacementMarkerMat.AlbedoColor = palette.AccentPrimary;
        _viewportPlacementMarkerMat.Emission = palette.AccentPrimary;
    }

    private void HideViewportPlacementMarker()
    {
        if (_viewportPlacementMarkerRoot is not null)
            _viewportPlacementMarkerRoot.Visible = false;
    }

    private void HideViewportCreateMenuAndMarker()
    {
        _viewportCreateMenu?.Hide();
        HideViewportPlacementMarker();
    }

    private void OnViewportRightClicked(Vector2 mousePos)
    {
        if (_viewportCreateMenu is null || _viewportContainer is null || _orbitCamera is null)
            return;

        if (IsModalUiActive() || _viewportTransform is { IsActive: true })
            return;

        if (RejectEditWhilePlaying())
            return;

        var cam = _orbitCamera.Camera;
        var origin = cam.ProjectRayOrigin(mousePos);
        var dir = cam.ProjectRayNormal(mousePos);
        var camPos = cam.GlobalPosition;
        var fallbackDist = Math.Clamp(camPos.DistanceTo(_orbitCamera.Target), 2.5f, 12.0f);

        _viewportMenuPlacement = ViewportPlacementSolver.ResolvePlacement(
            new SceneVec3(origin.X, origin.Y, origin.Z),
            new SceneVec3(dir.X, dir.Y, dir.Z),
            new SceneVec3(camPos.X, camPos.Y, camPos.Z),
            fallbackDistance: fallbackDist);

        if (_viewportPlacementMarkerRoot is not null)
        {
            var gp = _viewportMenuPlacement.GroundPosition;
            _viewportPlacementMarkerRoot.GlobalPosition = new Vector3(gp.X, gp.Y + 0.015f, gp.Z);
            _viewportPlacementMarkerRoot.Visible = true;
        }

        PopulateViewportCreateMenus();
        WorkspaceContextMenuHelper.ShowAtCursor(_viewportCreateMenu, _viewportContainer);
    }

    private void PopulateViewportCreateMenus()
    {
        if (_viewportCreateMenu is null ||
            _viewportCharSubmenu is null ||
            _viewportPropSubmenu is null ||
            _viewportVfxSubmenu is null ||
            _viewportLightSubmenu is null ||
            _viewportScenerySubmenu is null)
        {
            return;
        }

        var gp = _viewportMenuPlacement.GroundPosition;
        var coordText = Loc.Format(
            "viewport_ctx.header",
            gp.X.ToString("0.00", CultureInfo.InvariantCulture),
            gp.Y.ToString("0.00", CultureInfo.InvariantCulture),
            gp.Z.ToString("0.00", CultureInfo.InvariantCulture));

        _viewportCreateMenu.Clear();
        _viewportCreateMenu.AddItem(coordText, 0);
        _viewportCreateMenu.SetItemDisabled(0, true);
        _viewportCreateMenu.AddSeparator();

        // 1. Characters submenu
        _viewportCharSubmenu.Clear();
        _viewportMenuPackChars.Clear();
        _viewportMenuUserChars.Clear();

        var packChars = _animationLibrary.GetAllCharacters();
        for (var i = 0; i < packChars.Count; i++)
        {
            var asset = packChars[i];
            _viewportMenuPackChars.Add(asset);
            _viewportCharSubmenu.AddItem(asset.Entry.DisplayName, i);
        }

        if (_userCharacterLibrary is not null)
        {
            var availableUserChars = _userCharacterLibrary.Entries
                .Where(e => File.Exists(e.FilePath))
                .Take(ViewportCtxMaxLibraryItems)
                .ToList();
            if (availableUserChars.Count > 0)
            {
                if (_viewportCharSubmenu.ItemCount > 0)
                    _viewportCharSubmenu.AddSeparator();
                for (var i = 0; i < availableUserChars.Count; i++)
                {
                    _viewportMenuUserChars.Add(availableUserChars[i]);
                    _viewportCharSubmenu.AddItem(availableUserChars[i].DisplayName, ViewportCtxUserCharIdBase + i);
                }
            }
        }

        if (_viewportCharSubmenu.ItemCount > 0)
            _viewportCharSubmenu.AddSeparator();
        _viewportCharSubmenu.AddItem(Loc.T("viewport_ctx.import_character_here"), ViewportCtxImportCustomCharId);
        _viewportCreateMenu.AddSubmenuNodeItem(Loc.T("viewport_ctx.add_character"), _viewportCharSubmenu);

        // 2. Props submenu
        _viewportPropSubmenu.Clear();
        _viewportMenuUserProps.Clear();
        _viewportPropSubmenu.AddItem(Loc.T("timeline.prop_chair"), (int)ScenePropKind.Chair);
        _viewportPropSubmenu.AddItem(Loc.T("timeline.prop_stool"), (int)ScenePropKind.Stool);
        _viewportPropSubmenu.AddItem(Loc.T("timeline.prop_table"), (int)ScenePropKind.Table);
        _viewportPropSubmenu.AddItem(Loc.T("timeline.prop_door"), (int)ScenePropKind.Door);
        _viewportPropSubmenu.AddSeparator();
        _viewportPropSubmenu.AddItem(Loc.T("timeline.prop_couch"), (int)ScenePropKind.Couch);
        _viewportPropSubmenu.AddItem(Loc.T("timeline.prop_bed"), (int)ScenePropKind.Bed);
        _viewportPropSubmenu.AddItem(Loc.T("timeline.prop_cushion"), (int)ScenePropKind.Cushion);
        _viewportPropSubmenu.AddSeparator();
        _viewportPropSubmenu.AddItem(Loc.T("timeline.prop_liquid_surface"), (int)ScenePropKind.LiquidSurface);
        _viewportPropSubmenu.AddItem(Loc.T("timeline.prop_sph_liquid"), (int)ScenePropKind.SphLiquidVolume);
        _viewportPropSubmenu.AddItem(Loc.T("timeline.prop_import_liquid_cache"), ViewportCtxImportLiquidCacheId);

        if (_userPropLibrary is not null)
        {
            var availableUserProps = _userPropLibrary.Entries
                .Where(e => e.Role == ImportedPropRole.Prop && File.Exists(e.FilePath))
                .Take(ViewportCtxMaxLibraryItems)
                .ToList();
            if (availableUserProps.Count > 0)
            {
                _viewportPropSubmenu.AddSeparator();
                for (var i = 0; i < availableUserProps.Count; i++)
                {
                    _viewportMenuUserProps.Add(availableUserProps[i]);
                    _viewportPropSubmenu.AddItem(availableUserProps[i].DisplayName, ViewportCtxUserPropIdBase + i);
                }
            }
        }

        _viewportPropSubmenu.AddSeparator();
        _viewportPropSubmenu.AddItem(Loc.T("viewport_ctx.import_prop_here"), ViewportCtxImportCustomPropId);
        _viewportCreateMenu.AddSubmenuNodeItem(Loc.T("viewport_ctx.add_prop"), _viewportPropSubmenu);

        // 3. Particle / VFX submenu
        _viewportVfxSubmenu.Clear();
        _viewportVfxSubmenu.AddItem(Loc.T("timeline.prop_vfx_rain"), (int)ParticleVfxPreset.Rain);
        _viewportVfxSubmenu.AddItem(Loc.T("timeline.prop_vfx_snow"), (int)ParticleVfxPreset.Snow);
        _viewportVfxSubmenu.AddItem(Loc.T("timeline.prop_vfx_dust"), (int)ParticleVfxPreset.DustMotes);
        _viewportVfxSubmenu.AddItem(Loc.T("timeline.prop_vfx_sparks"), (int)ParticleVfxPreset.Sparks);
        _viewportVfxSubmenu.AddItem(Loc.T("timeline.prop_vfx_fog"), (int)ParticleVfxPreset.FogSmokeCards);
        _viewportCreateMenu.AddSubmenuNodeItem(Loc.T("viewport_ctx.add_vfx"), _viewportVfxSubmenu);

        // 4. Lights submenu
        _viewportLightSubmenu.Clear();
        _viewportLightSubmenu.AddItem(Loc.T("timeline.light_point"), (int)SceneLightKind.Point);
        _viewportLightSubmenu.AddItem(Loc.T("timeline.light_spot"), (int)SceneLightKind.Spot);
        _viewportLightSubmenu.AddItem(Loc.T("timeline.light_area"), (int)SceneLightKind.Area);
        _viewportCreateMenu.AddSubmenuNodeItem(Loc.T("viewport_ctx.add_light"), _viewportLightSubmenu);

        // 5. Scenery submenu
        _viewportScenerySubmenu.Clear();
        _viewportMenuUserSceneries.Clear();
        if (_userPropLibrary is not null)
        {
            var availableSceneries = _userPropLibrary.Entries
                .Where(e => e.Role == ImportedPropRole.Scenery && File.Exists(e.FilePath))
                .Take(ViewportCtxMaxLibraryItems)
                .ToList();
            for (var i = 0; i < availableSceneries.Count; i++)
            {
                _viewportMenuUserSceneries.Add(availableSceneries[i]);
                _viewportScenerySubmenu.AddItem(availableSceneries[i].DisplayName, ViewportCtxUserSceneryIdBase + i);
            }

            if (availableSceneries.Count > 0)
                _viewportScenerySubmenu.AddSeparator();
        }

        _viewportScenerySubmenu.AddItem(Loc.T("viewport_ctx.import_scenery_here"), ViewportCtxImportSceneryId);
        _viewportCreateMenu.AddSubmenuNodeItem(Loc.T("viewport_ctx.add_scenery"), _viewportScenerySubmenu);
    }

    private void OnViewportCharSubmenuIdPressed(long id)
    {
        if (RejectEditWhilePlaying())
            return;

        if (id == ViewportCtxImportCustomCharId)
        {
            _pendingViewportSpawn = _viewportMenuPlacement;
            _characterImportDialog?.OpenDialog();
            return;
        }

        if (id >= ViewportCtxUserCharIdBase)
        {
            var idx = (int)(id - ViewportCtxUserCharIdBase);
            if (idx >= 0 && idx < _viewportMenuUserChars.Count)
            {
                SpawnImportedCharacterTrack(
                    ToImportedSpec(_viewportMenuUserChars[idx]),
                    positionOverride: _viewportMenuPlacement.GroundPosition,
                    yawOverrideDegrees: _viewportMenuPlacement.FacingCameraYawDegrees);
            }

            return;
        }

        if (id >= 0 && id < _viewportMenuPackChars.Count)
        {
            SpawnNewCharacterTrack(
                _viewportMenuPackChars[(int)id],
                positionOverride: _viewportMenuPlacement.GroundPosition,
                yawOverrideDegrees: _viewportMenuPlacement.FacingCameraYawDegrees);
        }
    }

    private void OnViewportPropSubmenuIdPressed(long id)
    {
        if (RejectEditWhilePlaying())
            return;

        if (id == ViewportCtxImportCustomPropId)
        {
            _pendingViewportSpawn = _viewportMenuPlacement;
            PromptImportCustomProp(preservePendingViewportSpawn: true);
            return;
        }

        if (id == ViewportCtxImportLiquidCacheId)
        {
            _pendingViewportSpawn = _viewportMenuPlacement;
            PromptImportLiquidCache(preservePendingViewportSpawn: true);
            return;
        }

        if (id >= ViewportCtxUserPropIdBase)
        {
            var idx = (int)(id - ViewportCtxUserPropIdBase);
            if (idx >= 0 && idx < _viewportMenuUserProps.Count)
            {
                var record = _viewportMenuUserProps[idx];
                if (File.Exists(record.FilePath))
                {
                    SpawnCustomMeshProp(
                        record.FilePath,
                        record.DisplayName,
                        record.Scale,
                        positionOverride: _viewportMenuPlacement.GroundPosition,
                        yawOverrideDegrees: _viewportMenuPlacement.FacingCameraYawDegrees);
                }
            }

            return;
        }

        AddScenePropFromBrowser(
            (ScenePropKind)id,
            positionOverride: _viewportMenuPlacement.GroundPosition,
            yawOverrideDegrees: _viewportMenuPlacement.FacingCameraYawDegrees);
    }

    private void OnViewportVfxSubmenuIdPressed(long id)
    {
        if (RejectEditWhilePlaying())
            return;

        var preset = (ParticleVfxPreset)id;
        var pos = ViewportPlacementSolver.ResolveParticlePosition(_viewportMenuPlacement.GroundPosition, preset);
        AddParticleEmitterPropAt(preset, pos);
    }

    private void OnViewportLightSubmenuIdPressed(long id)
    {
        if (RejectEditWhilePlaying())
            return;

        var kind = (SceneLightKind)id;
        var pos = ViewportPlacementSolver.ResolveLightPosition(_viewportMenuPlacement.GroundPosition, kind);
        AddSceneLightAt(kind, pos);
    }

    private void OnViewportScenerySubmenuIdPressed(long id)
    {
        if (RejectEditWhilePlaying())
            return;

        if (id == ViewportCtxImportSceneryId)
        {
            _pendingViewportSpawn = _viewportMenuPlacement;
            PromptImportScenery(preservePendingViewportSpawn: true);
            return;
        }

        if (id >= ViewportCtxUserSceneryIdBase)
        {
            var idx = (int)(id - ViewportCtxUserSceneryIdBase);
            if (idx >= 0 && idx < _viewportMenuUserSceneries.Count)
            {
                var record = _viewportMenuUserSceneries[idx];
                if (File.Exists(record.FilePath))
                    ImportSceneryFromFile(record.FilePath, positionOverride: _viewportMenuPlacement.GroundPosition);
            }
        }
    }

    private void AddParticleEmitterPropAt(ParticleVfxPreset preset, SceneVec3 position)
    {
        if (RejectEditWhilePlaying())
            return;

        var idx = _project.Props.Count + 1;
        var propId = $"vfx_{preset.ToString().ToLowerInvariant()}_{idx}";
        while (_project.TryGetProp(propId) is not null)
            propId = $"vfx_{preset.ToString().ToLowerInvariant()}_{++idx}";

        var prop = SceneProp.CreateParticleEmitter(
            propId,
            preset,
            new SceneTransform(position, yawDegrees: 0f, scale: 1.0f));
        _commandHistory.Execute(new AddScenePropCommand(_project, prop), allowMerge: false);
        _sequencerPanel?.SelectItem(new SequencerSelection(SequencerSelectionKind.SceneProp, ItemId: propId));
        SetStatus(Loc.Format("viewport_ctx.created_at", prop.DisplayName, position.X, position.Y, position.Z), isError: false);
    }

    private void AddSceneLightAt(SceneLightKind kind, SceneVec3 position)
    {
        if (RejectEditWhilePlaying())
            return;

        var lightId = SceneLightEvaluator.AllocateLightId(_project.Lights);
        var idx = _project.Lights.Count;
        var label = kind switch
        {
            SceneLightKind.Spot => Loc.Format("timeline.default_spot_light", idx + 1),
            SceneLightKind.Area => Loc.Format("timeline.default_area_light", idx + 1),
            _ => Loc.Format("timeline.default_point_light", idx + 1)
        };
        var light = SceneLight.CreatePreset(lightId, kind, position, label);

        _commandHistory.Execute(new AddSceneLightCommand(_project, light), allowMerge: false);
        _sequencerPanel?.SelectItem(new SequencerSelection(SequencerSelectionKind.SceneLight, ItemId: lightId));
        SetStatus(Loc.Format("viewport_ctx.created_at", light.DisplayName, position.X, position.Y, position.Z), isError: false);
    }

    private ViewportPlacementResult? ConsumePendingViewportSpawn()
    {
        var pending = _pendingViewportSpawn;
        _pendingViewportSpawn = null;
        return pending;
    }
}
