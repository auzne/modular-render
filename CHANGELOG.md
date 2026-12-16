# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added
- **Step 6.2 — Timeline Beat Markers & Audio Waveform Rendering (`AudioWaveformExtractor`, `AudioWaveformProvider`, `TimelineMarker`, `TimelineMarkerSnapHelper`, `SceneProject`, `TimelineCommands`, `TimelineSequencerPanel`, `SequencerInspectorPanel`, `MainWorkspace`, `en.json`, `pt-BR.json`, `TimelineMarkersAndWaveformTests`)**:
  - Added pure-C# `AudioWaveformExtractor` and caching `AudioWaveformProvider` extracting min/max/RMS PCM peak buckets natively from WAV files (8/16/24-bit PCM and 32-bit float, sharing `WavLipSyncAnalyzer.DecodeWavToMonoSamples`) plus background FFmpeg decoding for compressed OGG/MP3/FLAC clips, rendered directly inside Timeline audio clip bars with zoom-accurate sampling, trim/volume/fade-in/fade-out envelope scaling, and legible label pills.
  - Added deterministic energy-flux beat/onset detection (`AudioWaveformExtractor.DetectBeatTimestamps`) accessible from the Audio Clip context menu and Inspector (**Detect Beat Markers from Audio**) as a single undoable batch command.
  - Added backward-compatible `TimelineMarker` persistence (`timeline_markers` on `SceneProject`) with `Bookmark`/`Beat`/`Dialogue`/`Action` kinds, custom colors, and notes; full Undo/Redo commands; ruler flag pins and full-height vertical lane guidelines; interactive marker dragging, `M` quick-add at playhead, `[` / `]` prev/next marker navigation, `F2` rename, `Delete`, Ruler context menu, dedicated Timeline Marker Inspector, and **Snap-to-Marker** (`Snap` toggle + `Alt` temporary bypass + live vertical snap guide line) across dragged/resized clips, cues, shots, offsets, and animation drops.
  - Maintained 100% `en`/`pt-BR` localization parity and added 5 new unit tests (`TimelineMarkersAndWaveformTests`).
- **Step 6.1 — Auto-Save & Crash Recovery (`AutoSaveManager`, `AppSettings`, `AppPaths`, `ProjectPackager`, `WorkspacePackageController`, `AppSettingsOverlay`, `ProjectLauncherOverlay`, `MainWorkspace`, `en.json`, `pt-BR.json`, `AutoSaveManagerTests`, `AppSettingsTests`)**:
  - Added pure-C# `AutoSaveManager` writing atomic background JSON recovery snapshots (`*.mrbackup.json`) into the platform config directory (`AppPaths.GetAutoSaveDirectory()` -> `<config>/autosave/`) with per-session rolling backup pruning, dead-process crash detection (skipping active concurrent instances and stale temp files), clean shutdown cleanup, and `.mrender` embedded-pack/asset hydration on recovery.
  - Added backward-compatible Settings preferences (`AutoSaveEnabled`, `AutoSaveIntervalMinutes` `1–60` min default `3`, `AutoSaveMaxBackups` `1–20` default `5`) with live controls and **Open Folder** shortcut under **Workspace & Controls** in `AppSettingsOverlay`.
  - Added a **Crash Recovery** warning prompt in `ProjectLauncherOverlay` (shown automatically on startup whenever unexpected-exit backups are detected, even if Startup Launcher is disabled) with per-session rolling snapshot selection, 1-click **Recover**, **Discard**, and **Discard All**, keeping recovered projects marked dirty so `Ctrl+S` saves back to the original `.mrender` archive (or prompts Save As for unsaved scenes).
  - Maintained 100% `en`/`pt-BR` localization parity and added 5 new unit tests (`AutoSaveManagerTests` + legacy `AppSettings` backward-compatibility test).

### Fixed
- **Transport Bar & Top Bar Button Bottom Clipping (`MainWorkspace.Initialization`)**: Synced the clipped `controlsHost` / `leftSlot` vertical minimum height dynamically to the inner `HBoxContainer`'s combined minimum height (`>= 34px` on Transport Bar, `>= 32px` on Top Bar) and increased Transport Bar row spacing (`4px -> 6px`) so the `Play`, `Restart`, and `Cam` buttons are no longer clipped at the bottom against the status readout line.

## [1.0.0] - 2026-12-15

### Added
- **Fullscreen Scene Viewer (`MainWorkspace`, `WorkspaceDockHost`, `WindowChromeController`, `WorkspaceIcons`, `en.json`, `pt-BR.json`)**: Added a non-destructive **Fullscreen Scene Viewer** mode (`F11`, Transport Bar button, and `View → Fullscreen Scene Viewer [F11]`) that enters OS fullscreen while temporarily hiding the top bar and all dock panels/rails without closing or altering any panel layout, keeps playback/scrubbing/camera controls accessible in the bottom transport bar, supports pressing `H` to toggle pure edge-to-edge 3D preview (with a compact floating top-right **Controls (H) / Exit Fullscreen (F11)** HUD pill), and restores the exact prior window mode and dock layout on `F11` or `Esc`.
- **Step 5.4 — Built-In CC0 Character & Animation Polish + Full-Feature Studio Demo (`generate_starter_pack.py`, `generate_library_packs.py`, `generate_starter_demo.py`, `starter-humanoid`, `studio-expressive`, `starter_demo.mrender`, `ProjectPackagingTests`)**:
  - Upgraded all 4 built-in CC0 characters (`humanoid_mannequin.glb`, `stylized_hero.glb`, `chibi_companion.glb`, `studio_robot.glb`) from blocky cubes to smooth sculpted articulated studio figures with spherical joints, sculpted torsos/hands/boots/hair silhouettes, preserved multi-material shading on styled characters, and 5 embedded glTF 2.0 facial/lip-sync morph targets (`aa`, `ee`, `ou`, `blink`, `happy`).
  - Rewrote all 19 built-in CC0 animation clips (`starter-humanoid` & `studio-expressive`) with analytical forward-kinematics foot-grounding (preventing floor sink/float), natural outward arm-torso clearance (eliminating arm/hip/torso clipping across built-in, glTF, VRM, and MMD rigs), corrected `wave_hello`/`cheer_celebrate` raised-arm orientation, unified passing-phase locomotion cycles (`walk_casual` ↔ `jog_relaxed` ↔ `run_energetic`), natural forward-lean `stand_to_sit`/`sit_to_stand` transitions, grounded `bow_polite`, 4-beat athletic `jump_hop`, and chin-aligned `think_ponder`.
  - Upgraded `assets/examples/starter_demo.mrender` via a deterministic generator (`tools/generate_starter_demo.py`) to showcase all 4 built-in characters and the full studio feature set: multi-layer timelines, mirrored upper-body overlays, Animation Inheritance (`hand_hold_walk`), cross-pack locomotion & auto-bridges, Multi-Character Sync with height-compensated Hand Contact IK, deformable Plush Couch & Accent Chair (`ObjectDeformationSettings` + `WeightKg`), interactive Reflection Pool (`LiquidSurface` with character-proximity ripples), XPBD Ragdoll with smooth recovery, Contact Physics, Soft-Tissue fallback, timed mesh-part visibility cues (`CharacterStateCue`), instantaneous `SceneTransformCue`, Custom Shaders (Fresnel Rim Glow + Cinematic Vignette), Audio Rhubarb Lip-Sync, 5 Director Assist camera shots, and 3 Lookbook studio presets (`SoftStudioPbr` → `AnimeCelInkOutlines` → `GoldenHourRim`).
- **Chrome-Style Integrated Window Title Bar & System Buttons (`WindowChromeController`, `WorkspaceIcons`, `WorkspaceTheme`, `AppSettings`, `MainWorkspace`, `en.json`, `pt-BR.json`)**: Integrated Minimize, Maximize/Restore, and Close (red hover) vector buttons directly into the top studio bar (and onto the Startup Launcher and Settings overlays) using Godot 4's native borderless window mode, `WindowStartDrag()`, 8-edge `WindowStartResize()` handles, taskbar-safe Windows maximize/restore, a crisp 1px outer border when windowed, and full unsaved-changes close protection — reclaiming OS title bar vertical space while keeping a unified Dark/Light Studio frame, with a live **Window Title Bar** toggle in Settings (`UseIntegratedTitleBar`).
- **Settings Search, Resizable Dialog & Expanded Preferences (`AppSettings`, `AppSettingsOverlay`, `OrbitCameraRig`, `CommandHistory`, `MainWorkspace`, `AppSettingsTests`, `en.json`, `pt-BR.json`)**:
  - Enlarged the Settings overlay (`1080×720` default, responsive clamping) and added 8-edge/corner resizing with a bottom-right resize grip plus header dragging to reposition the window.
  - Added a live cross-category **Search** bar to Settings (`Ctrl+F` to focus, `Escape` to clear) filtering by title, description, category, and keywords with per-category match counts and an empty-state Clear Search action.
  - Added and wired new preferences: **Viewport Orbit & Pan Sensitivity**, **Invert Orbit Vertical Axis**, **Viewport Selection Highlight**, **Integrated Window Title Bar**, **Default Playback Loop**, **Scene Flow Graph Grid Snapping & Grid Spacing**, **Undo History Limit** (`CommandHistory.MaxHistoryDepth`), and exposed **Async Export Queue Buffer** (`AsyncExportQueueCapacity`).

### Changed
- **Decoupled Starter Demo from App UI & Startup (`ProjectLauncherOverlay`, `MainWorkspace.Initialization`, `MainWorkspace.ProjectAndPlayback`, `BuiltinPackLocator`, `en.json`, `pt-BR.json`, `.github/workflows/ci.yml`, `.github/workflows/cd.yml`, `docs/export-and-packaging.md`, `README.md`)**: Removed **Open Starter Demo** from the Project Launcher, **Reset Demo Scene** from the File menu, startup demo auto-loading (now starting on a clean empty project), and the CLI `"demo"` special-case alias; `assets/examples/starter_demo.mrender` continues to ship as an optional standalone `.mrender` example archive opened like any other project.

### Fixed
- **Fullscreen Exit Dock-Drop Overlay & Narrow-Window Toolbar Overflow (`WorkspaceDockHost`, `MainWorkspace.Initialization`, `MainWorkspace.ProjectAndPlayback`, `en.json`, `pt-BR.json`)**:
  - Fixed exiting Fullscreen Scene Viewer (`F11`/`Esc`) leaving the `"Dock Left / Dock Right / Dock Bottom"` drag-drop target overlay stuck visible (`_dropOverlayLayer.Visible` now restores strictly to `_isDraggingDockPanel` and cancels any active dock drag on fullscreen entry).
  - Fixed narrow windows overflowing `RootVBox` horizontally and pushing dock rails and window buttons off-screen by breaking minimum-width propagation on `TopBar` and `TransportBar`, automatically collapsing Lookbook presets into a compact **Lookbook** dropdown menu below `1340px`, compacting Undo/Redo/Settings/Transport labels on narrower viewports, keeping window controls pinned at the far right, and trimming duplicate title separators.
- **Quaternion Axis Normalization Guard (`CompiledTrackPlayer`)**: Guarded `Quaternion.GetAxis()` normalization in `ScaleOwnedPoseRotationsFromRest` and `ApplyBoneInheritanceRules` so custom `pose_intensity > 1.0` scaling and MMD bone-inheritance deltas never throw `ArgumentException` on near-identity bone rotations.
- **Top Menu Button Clipping & Non-Cycles Export Dialog Spacing (`WorkspaceTheme`, `MainWorkspace.Initialization`, `WorkspaceDockHost`, `ExportRenderDialog`)**: Fixed `MenuButton`s (`File`, `Packs`, `View`, dock menu) clipping text (e.g. `"File"` → `"Fil"`) on press by disabling `Flat` so minimum-size calculation includes the pill horizontal padding (`padH: 10`), and dynamically sized `ExportRenderDialog` to its measured visible content + footer height so non-Cycles exports fit snugly without dead space above the progress bar.
- **Scene Flow Graph Snap Button (`SceneFlowGraphEdit`, `AnimationGraphController`, `en.json`, `pt-BR.json`)**: Fixed the **Snap** toggle button appearing to do nothing by giving it clear active-accent styling and a descriptive tooltip, visually toggling the minor snap grid and intersection dots immediately on the canvas, applying grid snapping consistently across node dragging (with `Alt` to temporarily invert), drag-and-drop spawning, pasting, and vertical arrangement (`DefaultOriginY=40`, `VerticalNodeStepY=160`), and adding an undoable **Snap All Nodes to Grid** action to the graph canvas context menu.

## [0.21.0] - 2026-12-15

### Added
- **Step 5.3 — UI Improvements & Built-In Light Theme (`WorkspaceTheme`, `WorkspaceIcons`, `AppSettings`, `WorkspaceDockHost`, `MainWorkspace`, `AppSettingsOverlay`, `ProjectLauncherOverlay`, `TimelineSequencerPanel`, `SceneFlowGraphEdit`, `CompatibilityMapPanel`, `AssetBrowserPanel`, `DiagnosticsDockPanel`, `NotificationsDockPanel`, `ProjectFilesDockPanel`, `SequencerInspectorPanel`, `NodeInspectorPanel`, `ViewportTransformController`, modal dialogs, `en.json`, `pt-BR.json`, `AppSettingsTests`)**:
  - **IntelliJ New UI / Blender-Inspired Visual Polish (Step 5.3.1)**: Extended `WorkspaceThemePalette` with complete semantic elevation, hairline, hover-pill, scrollbar, badge, HUD, and custom-canvas tokens; upgraded `WorkspaceThemeManager.BuildGodotTheme(...)` across all Godot controls (`PanelContainer`, `Button`, `OptionButton`, `MenuButton`, `LineEdit`, `TextEdit`/`CodeEdit`, `SpinBox`, `CheckBox`/`CheckButton`, `TabBar`/`TabContainer`, `Tree`/`ItemList`, `PopupMenu`/`PopupPanel`/dialog `Window`s, `HSeparator`/`VSeparator`, `HSlider`/`VSlider`, `ProgressBar`, slim `HScrollBar`/`VScrollBar`) with reusable `ThemeTypeVariation`s (`WorkspaceThemeVariations`) and `SetLabelColor`; added procedural SVG iconography (`WorkspaceIcons`) for transport, toolbar, dock header controls, graph tools, checkboxes, sliders, and severity badges; and migrated all hardcoded UI colors across panels, docks, overlays, dialogs, and custom canvases to semantic palette tokens without changing the dock layout.
  - **Built-In Light Theme & Live Persistence (Step 5.3.2)**: Added an IntelliJ Light–inspired `WorkspaceThemeManager.LightPalette` (`"light"` / `theme.light`) alongside `DarkPalette` (`"dark"`), added validated `AppSettings.ThemeId` persistence with unit tests, wired a live **Appearance Theme** selector (`Dark Studio` / `Light Studio`) in `AppSettingsOverlay` that updates every open dock, rail, launcher, overlay, inspector, and custom-drawn canvas immediately without restarting, applied the persisted theme on startup, and maintained 100% `en`/`pt-BR` localization parity.
- **Step 5.2 — Deterministic Object Deformation (`ObjectDeformationModels`, `ObjectDeformationSolver`, `ObjectDeformationShaderGenerator`, `ObjectDeformationController`, `SceneProp`, `ScenePropKind`, `CharacterTrack`, `ScenePropColliderExtractor`, `CharacterStageController`, `PropStageController`, `SelectionHighlightController`, `DeterministicSceneRenderer`, `Scene3DExporter`, `UsdSceneWriter`, `FbxBinarySceneWriter`, `SceneExportSidecarWriter`, `SequencerInspectorPanel`, `TimelineSequencerPanel`, `AssetBrowserPanel`, `MainWorkspace`, `en.json`, `pt-BR.json`, `ObjectDeformationTests`)**:
  - Added pure-C# deterministic object deformation models & solver (`ObjectDeformationSettings`, `ObjectDeformationPreset` — **Plush Couch**, **Soft Mattress**, **Memory Foam Cushion**, **Firm Upholstery** — `ObjectDeformationMode`, `ObjectDeformationZone`, `DeformationContactPoint`, `ObjectDeformationSolver`, `ObjectDeformationShaderGenerator`) driven purely by explicit character bone proximity (`Hips`, `Chest`, `Head`, `LeftFoot`/`RightFoot`, `LeftHand`/`RightHand`) and optional **`CharacterTrack.WeightKg`** (`weight_kg`, falling back to `ContactPhysics.MassKg` / `70 kg`).
  - Added built-in deformable studio furniture prop presets (`ScenePropKind.Couch` 2-seater sofa with dual seat anchors, `ScenePropKind.Bed` with subdivided mattress & pillows, `ScenePropKind.Cushion` floor cushion, plus subdivided seat surfaces on `Chair`/`Stool` and ragdoll collider extraction in `ScenePropColliderExtractor`), alongside full support for enabling deformation on any imported custom `.glb`/`.gltf`/`.fbx` prop.
  - Added `ObjectDeformationController` supporting both contact-zone **BlendShapes** (explicit `ContactZones` and auto-discovered deformation morph names) and a Lookbook-synced Gaussian crater + volume-preserving rim-bulge vertex-displacement `.gdshader` with analytical normal perturbation, preserving authored PBR textures, alpha cutout/blend, double-sided culling, Toon/Clay presets, and Step 4.3 Custom Shaders.
  - Preserved 100% deterministic playback, Godot video rendering, 3D scene export, and Blender Cycles parity: `Scene3DExporter` clusters per-frame vertex deformations into compact spatial basis morph targets (`mr_deform_zone_0..K`) and emits animated BlendShape tracks in `.glb`/`.gltf` (importing directly as animated Shape Keys in Blender Cycles), animated `point3f[] points.timeSamples` in OpenUSD `.usda`/`.usdz`, BlendShape deformers in Binary FBX 7.4, and `deformable_props` entries in `*.mrscene.json` sidecars.
  - Added Character Inspector **Weight (kg)** control, Prop Inspector **Object Deformation** controls with live contact/depth status and full Undo/Redo, Timeline `+ Prop` & Asset Browser entries + turntable previews for Couch/Bed/Cushion, 100% `en`/`pt-BR` localization parity, and 9 new xUnit tests (`ObjectDeformationTests`).

## [0.20.0] - 2026-12-15

### Added
- **Vertical Scene Flow Graph, Selected Node Border & Persistent Compatibility Map Options (`SceneFlowGraphEdit`, `AnimationGraphController`, `WorkspaceTheme`, `CompatibilityMapSettings`, `CompatibilityMapPanel`, `MainWorkspace`, `TimelineSequencerPanel.Actions`, `starter_demo.mrender`, `en.json`, `pt-BR.json`, `AppSettingsTests`)**:
  - Switched the Scene Flow Graph to a custom vertical (top-to-bottom) canvas (`SceneFlowGraphEdit`) tailored for the right-hand dock with genuine **top-center input ports** and **bottom-center output ports**, smooth vertical cubic Bezier wires with directional arrowheads, interactive port wiring & pull-to-disconnect, marquee multi-select, grid snap, cursor-anchored zoom/pan, Fit view, updated vertical node spawning/bridge-expansion and `starter_demo.mrender`, and an undoable **Arrange** (`Arrange Vertically`) action.
  - Rendered crisp `2.4px` bright accent selection borders with soft outer glow around selected Scene Flow Graph node cards (plus matching `GraphNode` theme styles in `WorkspaceTheme`).
  - Added persistent `CompatibilityMapSettings` (`compatibility_map_settings.json`) remembering Split/Graph/List view mode, **Expand** state, **Fit** toggle (upgraded to true bounding-box auto-fit on resize) vs. custom pan/zoom, and exact Split pane offset across sessions.
- **Step 5.1 — Animation Inheritance (`AnimationInheritanceResolver`, `AnimationClipOverride`, `ModularAnimation`, `AnimationClipRef`, `AnimationPackManifest`, `AnimationPackLoader`, `AnimationLibrary`, `CompatibilityGraph`, `CompiledTrack`, `SceneGraphCompiler`, `ProjectPackager`, `ProjectFileInventory`, `CompiledTrackPlayer`, `GltfPoseContinuityProvider`, `PackCreatorDialog`, `AssetBrowserPanel`, `NodeInspectorPanel`, `starter-humanoid/manifest.json`, `en.json`, `pt-BR.json`, `AnimationInheritanceTests`)**:
  - Added modular animation inheritance via `inherits_from` (supporting same-pack `<group_id>:<animation_id>` and cross-pack `<pack_id>/<group_id>:<animation_id>` multi-level chains) and selective body-part clip layering via `clip_overrides` (`affected_body_parts`, `clip`, `apply_to_transitions`, `loop`, `speed`), with explicit-vs-omitted override tracking so derived JSON manifests only emit overridden fields while cleanly inheriting `main`/`enter`/`exit` clips, stances, motion mode, timing, neutral points, body-part masks, and parameters (merged by name) plus additive tag unions.
  - Added pure-C# `AnimationInheritanceResolver` with syntax validation, direct/multi-hop/cross-pack cycle guards (`INHERITANCE_CYCLE`), max-depth guards (`INHERITANCE_DEPTH_EXCEEDED`), missing-base diagnostics (`MISSING_INHERITANCE_BASE`), per-clip `SourcePackId` attribution, and load-order-independent dynamic resolution in `AnimationLibrary`; integrated into `AnimationPackManifest.Validate()`, `CompatibilityGraph`, `SceneGraphCompiler` (propagating & mirroring `CompiledClipOverride`s onto `CompiledSegment`s), `ProjectPackager`, `ProjectFileInventory`, and standalone `.mranim` export flattening.
  - Added zero-allocation deterministic `CompiledClipOverride` pose & face-blendshape layering in `CompiledTrackPlayer`, cross-pack inherited clip resolution in `GltfPoseContinuityProvider`, full **Inherits From** + **Override Motion & Timing** + **Body-Part Clip Overrides** authoring and live validation in `PackCreatorDialog`, inheritance indicators in `AssetBrowserPanel` and `NodeInspectorPanel`, refactored `builtin_starter/locomotion:hand_hold_walk` to inherit from `locomotion:walk_casual`, maintained 100% `en`/`pt-BR` localization parity, and added 5 new xUnit tests (`AnimationInheritanceTests`).

## [0.19.1] - 2026-12-14

### Fixed
- **Windows Path Separator in Cycles Sequence Output Test (`BlenderCyclesBridgeTests`)**: Replaced a hardcoded Unix `/tmp/renders` path expectation in `ResolveSequenceOutputDirectoryAndPrefix_MatchesResolveSequenceFramePath` with `Path.Combine(Path.GetTempPath(), "renders")` so CI passes cleanly on `windows-latest`.

## [0.19.0] - 2026-12-14

### Added
- **Step 4.6 — Liquid Simulation Support (Deterministic Water/Lava Surfaces & Baked Mantaflow/Alembic Liquid Caches) (`LiquidModels`, `LiquidShaderGenerator`, `BlenderAlembicBridge`, `SceneProp`, `ScenePropColliderExtractor`, `ProjectPackager`, `ProjectFileInventory`, `SceneExportSidecarWriter`, `BlenderCyclesBridge`, `PropStageController`, `DeterministicSceneRenderer`, `Scene3DExporter`, `SequencerInspectorPanel.WorldObjects`, `TimelineSequencerPanel`, `AssetBrowserPanel`, `MainWorkspace`, `en.json`, `pt-BR.json`, `LiquidSimulationTests`)**:
  - Added deterministic shader-driven **`LiquidSurface`** props (`ScenePropKind.LiquidSurface`, `LiquidSurfaceSettings`, `LiquidShaderGenerator`) with 5 built-in presets (**Clear Pool**, **Ocean Waves**, **Calm Pond**, **Stylized Anime Water**, **Molten Lava / Magma**), 4-wave directional Gerstner displacement with analytical normals synced to timeline `u_time`, deterministic character-proximity expanding wake ripples (`ripple_points[8]`), Fresnel absorption, crest whitecaps, cel-stepped stylized shading, magma emission, Clay Mannequin compatibility, and Step 4.3 Custom Shader layering.
  - Added imported baked **`LiquidCache`** props (`ScenePropKind.LiquidCache`, `LiquidCacheSettings`, `LiquidCacheScanner`, `BlenderAlembicBridge`) supporting auto-discovered numbered `.glb`/`.gltf` Mantaflow mesh frame sequences (with deterministic LRU frame caching across `Clamp`/`Loop`/`PingPong`/`HideOutsideRange` modes), animated `.glb`/`.gltf` morph/node caches, and Blender Mantaflow **Alembic (`.abc`)** caches with 1-click headless Blender `.abc -> .glb` preview baking, optional liquid material overrides, ragdoll rigid-collider exclusion, `.mrender` multi-frame sequence bundling & remapping, and grouped sequence entries in the **Files** dock.
  - Added **`liquid_props`** sidecar metadata in Step 4.4/4.5 exports so headless Blender Cycles upgrades `LiquidSurface` props to physically-based Cycles transmission/water/lava shaders with animated 4D procedural wave bump and natively imports `.abc` `LiquidCache` files via `bpy.ops.wm.alembic_import`; added Timeline `+ Prop`, File menu, Asset Browser, and Prop Inspector controls with full Undo/Redo, 100% `en`/`pt-BR` localization parity, and 7 new xUnit tests (`LiquidSimulationTests`).
- **Step 4.5 — Offline Photorealistic Render Bridge (Headless Blender Cycles) (`CyclesRenderModels`, `BlenderCyclesBridge`, `OfflineCyclesRenderer`, `FfmpegCliVideoEncoder`, `RenderExportSettings`, `CliRenderArguments`, `Scene3DExporter`, `ExportRenderDialog`, `MainWorkspace`, `en.json`, `pt-BR.json`, `BlenderCyclesBridgeTests`)**:
  - Added pure-C# Cycles configuration models (`RenderEngineKind`, `CyclesDevicePreference`, `CyclesDenoiserMode`, `CyclesColorManagementMode`, `CyclesQualityPreset`, `CyclesRenderSettings` with Draft/Balanced/Cinematic presets & validation) and `BlenderCyclesBridge` generating a self-contained Blender 3.6–5.x Python render script consuming Step 4.4's baked `.glb` + `*.mrscene.json` sidecar (preserving layered skeletal animations, Contact IK, multi-character sync, MMD D-bones, Ragdoll, Contact Physics, SpringBone Hair/Cloth, Soft-Tissue squash-and-stretch, BlendShapes, hidden mesh parts, props, sceneries, camera vertical FOV & animated DOF, 3-point sun lights color/energy/shadows, Lookbook world sky gradient, Clay Mannequin material override, AgX/Filmic/Standard color management, GPU compute device auto-probing with CPU fallback, OIDN/OptiX denoising, transparent background, motion blur, optional packed `.blend` scene copy, and live frame/sample progress markers).
  - Extended `FfmpegCliVideoEncoder` with `BuildImageSequenceArguments` and `EncodeImageSequenceAsync` to assemble Cycles-rendered PNG sequences into `MP4`/`WebM`/`MKV` (reusing GPU hardware encoders + optional audio muxing), while writing `PNG` and 16-bit ZIP `EXR` sequences directly to the target prefix.
  - Added `OfflineCyclesRenderer` coordinating the 3-stage offline pipeline (`Scene3DExporter` with `LookbookOverride` support -> `BlenderCyclesBridge` -> `FfmpegCliVideoEncoder`), upgraded `ExportRenderDialog` with a **Render Engine** switcher (`Godot 4 Real-Time` vs. `Blender Cycles`), contextual Cycles controls + async Blender version probe + persisted preferences, added **`File -> Offline Photorealistic Render (Blender Cycles)...`**, extended headless CLI **`--render`** with `--engine cycles` and full Cycles flags (`--cycles-preset`, `--samples`, `--max-bounces`, `--cycles-device`, `--denoiser`, `--color-management`, `--transparent-bg`, `--motion-blur`, `--save-blend`, `--keep-staging`, `--blender`), added 100% `en`/`pt-BR` localization parity, and added 7 new xUnit tests (`BlenderCyclesBridgeTests`).

### Fixed
- **Offline Blender Cycles Export Dialog, GPU Throughput, Dialog Sizing & Asset Browser Pack Selector (`BlenderCyclesBridge`, `CyclesRenderModels`, `ExportRenderDialog`, `Export3DSceneDialog`, `CharacterImportDialog`, `FolderImportResultsDialog`, `AssetBrowserPanel`, `en.json`, `pt-BR.json`)**:
  - Added cached local Blender Cycles hardware probing (`BlenderCyclesBridge.ProbeCapabilitiesAsync`) so **Compute Device** lists only verified compatible GPU backends (with detected GPU names) plus CPU, and **Denoiser** only lists **NVIDIA OptiX Denoiser** when an OptiX-capable NVIDIA GPU is actually present.
  - Fixed Cycles quality presets snapping Samples by `+1` (`32 -> 33`, `96 -> 97`, `256 -> 257`) caused by Godot `SpinBox` `MinValue = 1` + `Step = 8` alignment (switched to `Step = 1, Rounded = true`).
  - Eliminated inter-frame GPU idle / 100%-CPU stalls during Cycles animation rendering by enabling `use_persistent_data = True`, GPU-accelerated OpenImageDenoise (`denoising_use_gpu = True` on Blender 4.1+ when rendering on GPU), `denoising_prefilter = 'FAST'` for <= 128 spp, `use_auto_tile = False` on <= 4K GPU renders, strict single-backend GPU device selection (`refresh_devices()` + exact backend type match), and zero-compression (`compression = 0`) temporary PNG staging writes for video renders.
  - Locked all remaining editable controls (`SpinBox`es, `LineEdit`s, `Browse`/`Clear` buttons, checkboxes) while rendering/exporting in `ExportRenderDialog` and `Export3DSceneDialog`, wrapped/clamped export failure messages to 3 lines with full-error tooltips so errors never overflow dialog bounds, dynamically sized `ExportRenderDialog` for Godot vs. Cycles (and enlarged `Export3DSceneDialog`, `CharacterImportDialog`, and `FolderImportResultsDialog`), and moved the Asset Browser **Pack** filter dropdown onto its own full-width row so pack names remain readable at any dock width.

  - Enforced modal input blocking (`Exclusive = true`, `Transient = true`) across all workspace dialogs (`ExportRenderDialog`, `Export3DSceneDialog`, `CharacterImportDialog`, `FolderImportResultsDialog`, `PackCreatorDialog`, `AppSettingsOverlay` pickers/prompts, `CustomShaderInspectorSection` code/file dialogs, `WorkspacePackageController`, and all `FileDialog`/`ConfirmationDialog` popups) plus `IsModalUiActive()` guards in `MainWorkspace` so neither mouse nor keyboard input reaches the workspace behind an open dialog.

## [0.18.1] - 2026-12-14

### Changed
- **Inspector List Sections Collapsed by Default (`SequencerInspectorPanel.Character`, `SequencerInspectorPanel.CharacterCues`)**: Collapsed the **Physics Parts**, **Mesh Parts**, **Soft-Tissue Bones**, and Part/Physics Cue override `Tree` lists by default so scrolling vertically through the Timeline Properties dock is not interrupted by inner tree scrollbars.

### Fixed
- **Soft-Tissue Shader Fallback Singular-Transform Crash, Black Emissive Characters & Playback Lock Desync (`SoftTissueFallbackController`, `MainWorkspace.ProjectAndPlayback`, `GodotSoftTissueSkeletonAdapter`, `CompiledTrackPlayer`)**:
  - Guarded `SoftTissueFallbackController.ApplyAtTime` against zero-scale / zero-determinant `MeshInstance3D.GlobalTransform` nodes (such as Blender-exported zero-scale reference meshes like `flat_texture` in `001_celestial_girl.glb`) so `Transform3D.AffineInverse()` no longer throws `InvalidOperationException` and aborts `ApplyPlaybackTime` mid-frame (which previously froze the playhead cursor, broke Ghosts (`O`) and Cam (`C`), and left the Play/Pause button and editing panels permanently stuck in read-only playback-locked state).
  - Updated `SoftTissueFallbackController` shader variants to preserve full authored `BaseMaterial3D` properties — including `Emission` / `EmissionTexture` / `EmissionOnUV2` / `EmissionOperator`, double-sided `CullMode`, `AlphaScissor` / `Alpha` transparency, `Unshaded` mode, `VertexColorUseAsAlbedo`, `UV1`/`UV2` scale & offset, `RoughnessTexture`, `MetallicTexture`, `NormalTexture`, and `NextPass` — while cleanly disabling them in **Clay Mannequin** mode, preventing emissive-textured models (`baseColorFactor = [0, 0, 0, 1]`) from rendering solid black.
  - Updated `TogglePlayPause` and `ToggleViewportCameraPilot` so transport buttons and edit-lock states always stay synchronized with `_isPlaying` and `_pilotFreeOrbit`, and added finite/determinant guards to basis inversion/orthonormalization in `GodotSoftTissueSkeletonAdapter` and `CompiledTrackPlayer`.
- **Responsive Docked Panel Resizing & Horizontal Scroll Fallback (`WorkspaceDockHost`, `SequencerInspectorPanel`, `NodeInspectorPanel`, `CustomShaderInspectorSection`, `AssetBrowserPanel`, `CompatibilityMapPanel`, `DiagnosticsDockPanel`, `NotificationsDockPanel`, `ProjectFilesDockPanel`, `TimelineSequencerPanel`)**:
  - Wrapped docked panel content inside `DockPanelFrame` in a horizontal-only `ScrollContainer` (`HorizontalScrollMode = Auto`) and reduced the header drag handle minimum width so narrow pinned/flyout panels never overflow their slot bounds or clip their `Dock` / `Float` / `_` header buttons.
  - Removed hardcoded minimum widths from docked panel roots, enabled responsive wrapping/clipping on inspector `CheckBox`, `Button`, `OptionButton` (`FitToLongestItem = false`), and proportional label/input `MakeRow` columns, switched panel toolbars (`AssetBrowserPanel`, `CompatibilityMapPanel`, `TimelineSequencerPanel`) to wrapping `HFlowContainer`s, and enabled `HorizontalScrollMode = Auto` on all docked `ScrollContainer`s so controls shrink cleanly first and expose a horizontal scrollbar once they hit their minimum width.

## [0.18.0] - 2026-12-14

### Added
- **Step 4.4 — 3D Scene & Animation Export (`glTF`, `USD`, `FBX`, Optional Blender CLI Bridge & Step 4.5 Sidecar) (`Scene3DExportModels`, `UsdSceneWriter`, `FbxBinarySceneWriter`, `SceneExportSidecarWriter`, `BlenderCliExporter`, `CliExport3DArguments`, `Scene3DExporter`, `Export3DSceneDialog`, `AppSettings`, `AppSettingsOverlay`, `MainWorkspace`, `en.json`, `pt-BR.json`)**:
  - Added a unified engine-agnostic `SceneExportDocument` intermediate representation sampled deterministically from the live compiled timeline (capturing characters with full multi-layer skeletal animations, root motion, prop steering, Contact IK, multi-character sync, MMD D-bones, Ragdoll, Contact Physics, SpringBone, Soft-Tissue squash-and-stretch, BlendShapes, and hidden mesh part exclusion, plus props, sceneries, optional studio floor, animated camera, and 3-point lights).
  - Implemented 100% zero-dependency native exporters across all target formats: **glTF 2.0 (`.glb` / `.gltf`)** via Godot's native `GltfDocument` + baked `AnimationPlayer`, pure-C# **OpenUSD (`.usda` / uncompressed 64-byte-aligned `.usdz`)** (`UsdSceneWriter` with `UsdSkel`, `BlendShape`, `UsdPreviewSurface`, `UsdUVTexture`, `Camera`, `DistantLight`, `DomeLight`), and pure-C# **Binary FBX 7.4 (`.fbx`)** (`FbxBinarySceneWriter` with zlib-compressed geometry/curves, `Skin`/`Cluster` weights, `BlendShape` deformers, embedded PNG textures, continuous XYZ Euler unwrapping, and exact camera/light basis alignment — round-trip verified with Godot's native `FbxDocument`/`ufbx`).
  - Added an optional **Blender CLI Bridge** backend (`BlenderCliExporter`, configurable `BlenderExecutablePath` in **Settings -> Export & Tools**) converting baked `.glb` via headless Blender, plus an optional **`*.mrscene.json` Step 4.5 sidecar manifest** (`SceneExportSidecarWriter`) preserving Lookbook sky/tonemapping, camera FOV/DOF curves, light color/energy curves, audio tracks, and custom shader metadata.
  - Added dedicated **`File -> Export 3D Scene...`** dialog (`Export3DSceneDialog` with target presets for Blender/Unreal/Unity, include filters, persisted preferences, and Notifications/Diagnostics integration), headless CLI **`--export-3d <scene.mrender> --out <path>`** mode, full `en`/`pt-BR` localization parity, and 8 new xUnit tests (`Scene3DExportTests`).

### Changed
- **macOS `arm64`-Only Release Packaging (`.github/workflows/cd.yml`, `README.md`, `docs/export-and-packaging.md`)**: Dropped `x86_64`/Universal macOS bundling and switched `package-macos` to export Apple Silicon `arm64` (`modular-render-<tag>-macos-arm64.zip`) using Godot 4.8's `mono_macos.arm64` binary.

### Fixed
- **Asset Browser Preview Uninitialized Framebuffer Glitch (`AssetBrowserPanel`)**: Configured the Asset Browser 3D preview `SubViewport` with `ClearMode.Always` and triggered a single `UpdateMode.Once` clear/backdrop render on first open, resize, MSAA change, and preview clear so Vulkan never displays uninitialized GPU memory before an asset is selected while keeping idle GPU usage at zero.

## [0.17.1] - 2026-12-14

### Changed
- **Godot 4.8 (.NET) Upgrade (`ModularRender.App.csproj`, `project.godot`, `MainWorkspace.tscn`, `.github/workflows/ci.yml`, `.github/workflows/cd.yml`, `README.md`, `docs/export-and-packaging.md`)**: Upgraded the runtime, SDK (`Godot.NET.Sdk/4.8.0`), and CI/CD workflows to Godot `4.8`, and migrated all 97 obsolete `SpinBox.Suffix`/`Prefix` usages to Godot 4.8's `SpinBox.Format` for zero-warning builds.

### Fixed
- **Viewport Camera Reset on New / Opened Project (`MainWorkspace.ProjectAndPlayback`, `OrbitCameraRig`)**: Reset the viewport orbit camera (`ResetView()`, clearing drag/pan state, orbit target, angles, distance, and FOV) inside `LoadSceneProject` so starting a new empty project or switching between projects no longer inherits the previous project's camera pose or FOV.

## [0.17.0] - 2026-12-14

### Added
- **Custom Shaders (`.gdshader`) — Material Overrides, Next-Pass Overlays & Post-Processing (`CustomShaderModels`, `GdShaderUniformParser`, `BuiltInCustomShaderTemplates`, `SceneProject`, `TimelineCommands`, `ProjectPackager`, `ProjectFileInventory`, `ProjectFilesDockPanel`, `CustomShaderStageController`, `CustomShaderInspectorSection`, `LookbookViewportController`, `PropStageController`, `SceneryStageController`, `DeterministicSceneRenderer`, `MainWorkspace`, `en.json`, `pt-BR.json`)**:
  - Added pure-C# `.gdshader` models (`CustomShaderAttachment`, `ShaderUniformValue`, `CustomShaderPassMode`: `MaterialOverride` / `NextPassOverlay` / `PostProcessScreen`), static uniform/hint/default parser (`GdShaderUniformParser` supporting `float`, `int`, `bool`, `vec2`, `vec3`, `vec4`, `source_color`, `hint_range`, `sampler2D`, `hint_screen_texture`, and automatic deterministic timeline-synced `u_time`), and 7 built-in starter templates (**Fresnel Rim Glow**, **Custom Ink Outline**, **Hologram Scanlines**, **Animated Water / Liquid**, **Cinematic Vignette & Grade**, **Chromatic Aberration & Grain**, **Stylized Posterize / Scanlines**).
  - Implemented runtime `.gdshader` compilation and application (`CustomShaderStageController`) targeting Characters (whole character or individual **Mesh Parts**), Props, Sceneries, and Scene Environment (stacked `BackBufferCopy` full-screen post-processing), synchronized across live playback, Lookbook presets, and offline `DeterministicSceneRenderer` exports with clean restoration on disable/removal.
  - Added reusable `CustomShaderInspectorSection` (template dropdown, native `.gdshader` loader, external file **Reload**, auto-generated typed `uniform` controls, `sampler2D` texture browser, and an in-app `CodeEdit` shader editor dialog) embedded in Character, Prop, Scenery, and Environment Inspectors with full Undo/Redo (`Add`/`Update`/`RemoveCustomShaderCommand`), `.mrender` bundling/remapping for external `.gdshader` files and shader textures, `ProjectFileCategory.Shaders` in the **Files** dock, and full `en`/`pt-BR` localization parity.
- **Soft-Tissue / Flesh Physics — Breasts, Glutes, Belly & Thighs (`SoftTissueModels`, `SoftTissueSolver`, `BakedBonePoseCache`, `CharacterTrack`, `GodotSoftTissueSkeletonAdapter`, `SoftTissueFallbackController`, `CharacterStageController`, `LookbookViewportController`, `CompiledTrackPlayer`, `SequencerInspectorPanel.Character`, `MainWorkspace`, `en.json`, `pt-BR.json`)**:
  - Extended `BakedBonePoseCache` and `CompiledTrackPlayer` with optional per-frame local bone scales so deterministic volume-preserving squash-and-stretch bakes alongside bone rotations and positions (preserved for future Step 4.4 3D Export and Step 4.5 Blender Cycles).
  - Added `CharacterSoftTissueSettings` (`soft_tissue`), per-region `SoftTissueRegionSettings` (Breasts, Glutes, Belly, Thighs, Custom), 5 anatomical presets (**Natural**, **Firm**, **Soft**, **Stylized**, **Subtle**), and multi-format `SoftTissueRigDiscovery` automatically discovering jiggle bones and blendshapes across glTF, FBX, VRM, and MMD rigs while excluding canonical structural, facial, and costume bones.
  - Implemented pure-C# deterministic `SoftTissueSolver` (4x sub-stepped spring-mass oscillator with elliptical anatomical limits, gravity sag, Transform Cue teleport guard, volume-preserving squash-and-stretch, self-arm / prop-chair / inter-character collider compression, and automatic SpringBone overlap suppression on claimed bones).
  - Added deterministic boneless mesh fallback (`SoftTissueFallbackBakeCache` + `SoftTissueFallbackController`) driving auto-discovered soft-tissue blendshapes or a Gaussian-falloff vertex-displacement `.gdshader` (synchronized with Stylized/Clay/PBR Lookbook presets and hidden mesh parts) for models without jiggle bones.
  - Added the **Soft-Tissue / Flesh Physics** section in the Character Inspector (live bake/contact summary, presets, global intensity/compression/FPS, collision toggles, boneless fallback controls, per-region tuning, custom bone input, per-bone toggle tree, and **Re-Bake Soft-Tissue**) with full `en` and `pt-BR` localization.

### Changed
- **GitHub Releases Published as Regular Releases by Default (`.github/workflows/cd.yml`)**: Releases are now published as regular `--latest` releases instead of `--prerelease`, with a new optional `prerelease` checkbox (default `false`) on the manual `workflow_dispatch` CD run to mark a release as a pre-release.

## [0.16.1] - 2026-12-11

### Added
- **Character-to-Character Contact Physics — Punches, Shoves & Bumps (`ContactPhysicsModels`, `MultiCharacterContactSolver`, `RagdollSolver`, `CharacterTrack`, `CharacterStageController`, `SequencerInspectorPanel.Character`, `TimelineSequencerPanel.CanvasDraw`, `MainWorkspace`, `en.json`, `pt-BR.json`)**:
  - Added per-character `CharacterContactPhysicsSettings` (`contact_physics`) and a pure-C# deterministic coupled multi-character XPBD solver (`MultiCharacterContactSolver`) stepping all participating characters simultaneously with exact segment-vs-segment capsule collision detection, broadphase culling, and mass-weighted directional impulse transfer into `BakedBonePoseCache`.
  - Implemented three-tier contact responses — soft low-speed **Bump** collision avoidance, localized **Active Recoil** with smooth recovery back to animation, and automatic **Knockdown** into full XPBD ragdoll above threshold — alongside `ActiveRecoilOnly`, `FullRagdollOnImpact`, and immovable `KinematicOnly` modes, automatic `IgnoreSyncedPartners` suppression during `MultiCharacterSyncGroup`s, coupled ragdoll-vs-ragdoll and animated-vs-ragdoll shoving/collisions, and automatic SpringBone hair/cloth layering on top of baked contact poses.
  - Added a **Contact Physics** section in the Character Inspector (live impact counts, 1-click **Fighter** / **Heavy Striker** / **Glass Jaw** / **Soft Bump** presets, **Re-Bake Contact Physics**, Undo/Redo) and color-coded Timeline impact diamond markers (`Bump` / `Hit:<Region>` / `KO:<Region>`) with full `en` and `pt-BR` localization.

### Changed
- **Workspace UI Modularization (`TimelineSequencerPanel`, `SequencerInspectorPanel`, `MainWorkspace`)**: Split the three largest App UI classes into focused, behavior-preserving partial modules (`scripts/UI/Timeline/*.cs`, `scripts/UI/Inspector/*.cs`, and `scripts/Workspace/*.cs`) to prepare clean extension points for Phase 4 features.
- **CD Workflow Run Title, Artifact Retention & Release Naming (`.github/workflows/cd.yml`, `docs/export-and-packaging.md`, `README.md`, `.memory-bank/`)**: Added dynamic `run-name` so `workflow_run`-triggered CD runs display the triggering CI run's commit title (with tag/ref fallback for manual dispatches), set `retention-days: 2` on CD packaged platform archives (alongside `retention-days: 1` on CI build artifacts), and removed `experimental`, `alpha`, and `unsigned` qualifiers from CI/CD job/step names and documentation.

### Fixed
- **Director Assist Camera Teleport on Character Transform Cues (`DirectorAssistSolver`, `CompiledTimeline`)**: Clamped the Director Assist intra-shot smoothing window to the latest active `SceneTransformCue` timestamp on the tracked character (or its active multi-character sync leader), so following camera shots teleport cleanly with the character instead of physically gliding/swinging across pre-teleport coordinates.

## [0.16.0] - 2026-12-10

### Added
- **Release Checksums, GPG Signing & GitHub Build Provenance (`.github/workflows/cd.yml`, `KEYS.asc`, `docs/export-and-packaging.md`, `README.md`)**: Automated generation and publication of deterministic `SHA256SUMS.txt` checksums for all release archives, detached GPG signing (`SHA256SUMS.txt.asc` via `RELEASE_GPG_PRIVATE_KEY` / `RELEASE_GPG_PASSPHRASE` repository secrets with in-workflow self-verification and committed release public key `KEYS.asc`), official GitHub Artifact Build Provenance Attestations (`actions/attest-build-provenance@v4`), and end-user/maintainer verification & key-setup documentation.
- **Language Change Restart Prompt (`AppSettingsOverlay`, `en.json`, `pt-BR.json`)**: Changing the interface language in Settings now prompts the user with a confirmation dialog offering to restart Modular Render immediately (**Restart Now** / **Later**) to reload all menus and panels in the selected language, and keeps an inline restart banner + footer **Restart Now** button visible if deferred.

## [0.15.2] - 2026-12-10

### Added
- **Brazilian Portuguese (`pt-BR`) Localization (`Resources/Locales/pt-BR.json`, `LocalizationCatalogTests`)**: Added a complete embedded Brazilian Portuguese (`Português (Brasil)`) localization catalog covering all UI strings across menus, launcher, settings, docks, timeline, inspectors, dialogs, and workspace messages, along with automated key and placeholder parity tests against `en.json`.
- **Full 3D Rotation & Blender-Style `R` Viewport Rotation (`SceneTransform`, `SceneTransformCue`, `TransformCueEvaluator`, `UpsertTransformCueCommand`, `PropSteeringSolver`, `CompiledTimeline`, `ScenePropColliderExtractor`, `ViewportTransformController`, `CharacterStageController`, `PropStageController`, `SceneryStageController`, `TransitionGhostController`, `SequencerInspectorPanel`, `TimelineSequencerPanel`, `en.json`, `pt-BR.json`)**:
  - Extended `SceneTransform` and `SceneTransformCue` with `PitchDegrees` (`pitch_degrees`, X) and `RollDegrees` (`roll_degrees`, Z) alongside `YawDegrees` (`yaw_degrees`, Y) using right-handed `YXZ` Euler order (`R_y(yaw) * R_x(pitch) * R_z(roll)`), with quaternion conversion helpers, full root-motion & ragdoll collider propagation, and `Rot X` / `Rot Y` / `Rot Z` spinboxes across Character, Prop, Scenery, and Transform Cue Inspectors.
  - Upgraded modal `R` viewport rotation to match Blender: **`R`** rotates around the camera view axis by default (enabling vertical/screen-plane rotation from any viewing angle), **`R` → `R`** toggles free **Trackball** rotation (vertical + horizontal mouse drag), **`X` / `Y` / `Z`** cycles **Global Axis → Local Axis → View Axis** with 3D world/local axis guide lines, and numeric degree entry + `Ctrl` 15° snapping + `SceneTransformCue` keying work across all three axes.

### Changed
- **CD Workflow Branch & PR Gating (`.github/workflows/cd.yml`, `.github/workflows/ci.yml`, `docs/export-and-packaging.md`)**: Restricted `cd.yml` `workflow_run` triggers and `resolve-release` gating to non-PR `push` runs from the repository's `master`/`main` branch, and restricted CI Release artifact uploads to non-PR `master`/`main` runs.
- **Phase 4 Roadmap (`.memory-bank/roadmap.md`, `.memory-bank/activeContext.md`)**: Added **Character-to-Character Contact Physics (Punches, Shoves & Bumps)** built on the deterministic XPBD ragdoll & `BakedBonePoseCache` pipeline.

### Fixed
- **Paused-Timeline Viewport & Inspector Transform Preview Not Updating (`TransformCueEvaluator`, `UpsertTransformCueCommand`, `PropSteeringSolver`, `CompiledTimeline`, `ViewportTransformController`, `SequencerInspectorPanel`, `TimelineSequencerPanel`, `MainWorkspace`)**:
  - Replaced nearest-centisecond rounding with downward quantization (`TransformCueEvaluator.NormalizeCueTime`), pulled merged nearby cue timestamps backward when editing earlier in the merge window, and snapped `_playbackTime` cleanly on Pause so transform cues created at a paused frame are never placed a few milliseconds in the future relative to the current playhead.
  - Applied active `SceneTransformCue` overrides across all `PropSteeringSolver` phases (pre-approach, steered walk, arrival/seated dwell, and departure) and respected explicit follower cues inside/after `MultiCharacterSyncGroup` windows so `G` / `R` / `S` live previews and confirmed cues update characters immediately on paused frames.
- **MSBuild Project Version Sync (`Directory.Build.props`, `tools/bump_version.py`, `AGENTS.md`)**: Updated `Directory.Build.props` `<Version>` to `0.15.1` and added `Directory.Build.props` to `tools/bump_version.py` so future SemVer bumps update the MSBuild project version automatically.

## [0.15.1] - 2026-12-09

### Added
- **Dry-Run Folder Import Preview Dialog (`FolderImportResultsDialog`, `ResizableColumnTree`, `MainWorkspace`)**: Importing a folder (from `File -> Import Folder`, Asset Browser `+ Folder...`, or folder drag-and-drop) now runs a non-destructive dry-run scan first and opens a preview dialog listing every discovered asset with a leading include checkbox (checked by default, plus **Select All** / **Select None**), inline asset renaming before saving (double-click Name, `F2`, **Rename** button, or right-click menu), draggable resizable column headers, detected type/format, ready/skip/error status, an opt-in **Show Path** column (hidden by default), live search, category filter buttons (`All`, `Characters`, `Props`, `Packs`, `MMD`, `Skipped / Errors`), **Open Folder**, **Copy List**, and explicit **Save** / **Cancel** buttons so only checked items are added with their chosen names.
- **Timeline `Ctrl/Cmd + Scroll` Horizontal Zoom (`TimelineSequencerPanel`)**: Holding `Ctrl` (or `Cmd` on macOS) while scrolling the mouse wheel over the Timeline now zooms horizontally (`30–360 px/s`) anchored to the timestamp under the mouse cursor.

### Changed
- **Fallback-Free Localization & Full `en.json` Coverage (`LocalizationRegistry`, `Loc`, `en.json`, `LocalizationCatalogTests`, UI panels & dialogs)**:
  - Removed inline fallback parameters from `LocalizationRegistry.Get`/`Format` and `Loc.T`/`Format` (and removed `Loc.FormatFallback`); missing localization keys now resolve cleanly to `string.Empty`.
  - Added the 33 previously missing keys and moved hardcoded UI strings across dialogs, inspectors, Asset Browser, Timeline, and workspace status/rename prompts into `Resources/Locales/en.json` (~975 keys), guarded by a new unit test (`AllAppLocKeys_ExistInEnglishLocaleCatalog_AndNoFallbackCallsRemain`).
- **Asset Browser Context-Menu-Only Rename (`AssetBrowserPanel`)**: Removed the inline `Ren` buttons from imported Character, Prop/Scenery, Pack, and MMD Pose/Motion cards so renaming is accessed cleanly via right-click context menu (including on missing Pack entries).
- **Chained CI -> CD GitHub Actions Pipeline (`.github/workflows/ci.yml`, `.github/workflows/cd.yml`, `docs/export-and-packaging.md`)**:
  - Renamed `.github/workflows/release-alpha.yml` to `.github/workflows/cd.yml` and triggered CD via `workflow_run` after `CI` completes successfully (plus `workflow_dispatch` support).
  - Required `ci_run_id` on manual CD dispatches, removed all workflow input default values, gated CD execution on valid SemVer tags (`vX.Y.Z`), and enabled manual CD runs dispatched from a tagged commit/ref to publish GitHub Releases.
  - Uploaded Release build artifacts from CI (`ci-build-<os>`) with NuGet caching and reused them in CD packaging jobs (along with shared Godot Linux binary caching), removing duplicate Core unit test runs during release packaging.

### Fixed
- **Windows CD Hang After `savepack` (`.github/workflows/cd.yml`, `.github/workflows/ci.yml`)**: Disabled persistent `.NET`/MSBuild background compiler servers (`DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1`, `MSBUILDDISABLENODEREUSE=1`, `UseSharedCompilation=false`) so Godot's Windows console wrapper (`*_console.exe`) no longer waits indefinitely for lingering `VBCSCompiler`/MSBuild child processes after `--export-release`, and added `timeout-minutes: 30` to Linux and Windows packaging jobs.
- **Version Bump Changelog Spacing (`tools/bump_version.py`, `CHANGELOG.md`)**: Fixed `update_changelog` consuming the empty line between the newly inserted version heading (`## [X.Y.Z] - YYYY-MM-DD`) and the first section header (`### Added`), and restored the blank line under `0.15.0`.

## [0.15.0] - 2026-12-08

### Added
- **Instantaneous Timeline Transform Cues for Characters, Props & Sceneries (`SceneTransformCue`, `TransformCueEvaluator`, `UpsertTransformCueCommand`, `UpdateTransformCueCommand`, `RemoveTransformCueCommand`, `PropSteeringSolver`, `CompiledTimeline`, `ViewportTransformController`, `PropStageController`, `SceneryStageController`, `DeterministicSceneRenderer`, `SelectionHighlightController`, `TimelineSequencerPanel`, `SequencerInspectorPanel`, `MainWorkspace`)**:
  - Moving (`G`), rotating (`R`), or scaling (`S`) any Character, Prop, or Scenery in the viewport — or editing Pos/Yaw/Scale in the Properties Inspector — when the playhead is past `t = 0.00s` now creates an instantaneous `SceneTransformCue` at that timestamp (with a 1-click **Go to 0.00s** button in Properties to edit the Initial Transform).
  - Multiple transform edits at the same timestamp (within `±0.05s`) automatically merge into a single unified cue with independent Move/Rotate/Scale channels and compact type badges (`Move`, `Rot`, `Scale`, `M+R`, `M+S`, `R+S`, `M+R+S`), preserving untouched channels so mid-walk rotations seamlessly steer subsequent root motion without resetting position.
  - Added an auto-appearing **`↳ Transform`** Timeline sub-row under Characters, Props, and Sceneries with draggable/renameable/deletable diamond-pill markers, subtle vertical alignment ticks projected onto parent/animation rows, a full **Transform Cue Inspector** (per-channel toggles & values), live deterministic playback/export evaluation across all stages, and physics/ragdoll cache key sync.
- **MMD Pose (`.vpd`) & Motion (`.vmd`) Native Compatibility (`MmdMotionParser`, `MmdModelDocument`, `GltfHumanoidRigAdapter`, `CompiledTrackPlayer`, `MultiPackAssetResolver`, `UserMotionLibrary`, `PackCreatorDialog`, `AssetBrowserPanel`, `MainWorkspace`)**:
  - Added pure-C# zero-dependency parsers for MikuMikuDance `.vpd` (Vocaloid Pose Data, UTF-8 & Shift-JIS, bone transforms + MMD 9.x morphs) and `.vmd` (Vocaloid Motion Data v1/v2 binary bone keyframes with cubic Bezier easing curves + facial morph keyframes).
  - Converted MMD left-handed positions and quaternions (`(-x, -y, z, w)`) directly into Godot right-handed `Animation` clips (including `BlendShape` morph tracks mapped to both MMD morph names and VRM expression presets), retargeting seamlessly onto MMD, VRM, glTF, and FBX rigs.
  - Added standalone `.vpd`/`.vmd` direct import (`File -> Import MMD Pose / Motion`, Asset Browser **Anims** tab `+ .vpd/.vmd...`, drag-and-drop onto window, and Pack Creator clip picker) persisted in `imported_motions.json` under a virtual pack (`user_mmd_motions`).
- **Recursive Directory Asset Import (`AssetDirectoryScanner`, `AssetBrowserPanel`, `MainWorkspace`)**:
  - Added pure-C# recursive directory scanning (`File -> Import Folder (All Compatible Assets)...`, window folder drag-and-drop, and per-tab `+ Folder...` buttons in **Anims**, **Chars**, **Props**, and **Packs**) discovering all compatible `.glb`, `.gltf`, `.fbx`, `.vrm`, `.pmx`, `.pmd`, `.mrpack`, `.mranim`, `.vpd`, and `.vmd` files across nested folders.
  - Automatically derives readable display names from meaningful parent folders for generic filenames (e.g., `assets/model_1/model.glb` -> `model_1`), auto-classifies rigged `.glb`/`.gltf`/`.fbx` models vs. static props, and raised persisted library caps from `64` to `512` entries.
- **Rename & Missing-Asset Locate/Relink for Imported Assets (`UserCharacterLibrary`, `UserPropLibrary`, `UserPackLibrary`, `UserMotionLibrary`, `AssetBrowserPanel`, `MainWorkspace`)**:
  - Added **Rename** actions (`Ren` button + right-click context menu -> Rename dialog) across imported Characters, Props/Scenery, Packs, and MMD Poses/Motions, persisted cleanly across sessions.
  - When any imported asset file is missing on disk, removed disabled `Apply` / `+` (`+ Prop` / `+ Scene`) buttons and replaced them with a **`Locate...`** button opening the OS file explorer to relink the file (automatically reloading packs/motions and relinking matching paths in the active scene).
- **Root-Motion Scale Toggle (`CharacterTrack`, `PropSteeringSolver`, `CompiledTimeline`, `SequencerInspectorPanel`)**:
  - Added `ScaleRootMotionWithCharacterScale` (`scale_root_motion_with_character`, **on by default**) with a **Scale Root-Motion Distance with Character** checkbox in the Character Inspector so users can toggle between scale-proportional stride length (default) and full authored world travel distance regardless of character scale.
- **Full Edit Lock During Playback (`PlaybackLockUiHelper`, `ViewportTransformController`, `AnimationGraphController`, `TimelineSequencerPanel`, `SequencerInspectorPanel`, `NodeInspectorPanel`, `MainWorkspace`)**:
  - Starting playback now cancels any active `G`/`R`/`S` modal transform and locks viewport transforms, Inspector edits, Timeline drag/add/delete/rename, Scene Flow Graph mutations, and Undo/Redo until playback is paused (while keeping camera orbit, selection, timeline scrubbing, and Play/Pause free).

### Changed
- **Bigger Viewport Zoom Out (`OrbitCameraRig`, `ViewportTransformController`)**: Widened orbit camera zoom range from `0.7m–22m` to `0.25m–300m` (with faster multiplicative wheel steps), raised ray-plane transform distance to `2000m`, and dynamically scaled move-axis guide lines with camera distance.
- **Modal Scene Rename Dialog (`MainWorkspace`)**: Removed the inline `LineEdit` Scene Name input from the top toolbar; renaming is now handled via a clean modal dialog under `File -> Rename Scene...`.
- **Asset Browser GPU Preview Polish (`AssetBrowserPanel`, `MainWorkspace`)**: Synced the GPU-rendered Asset Browser `SubViewport` MSAA with global `AppSettings` and disabled turntable viewport updates whenever no asset is selected for preview.

### Fixed
- **Pack Creator Initial Window Size (`PackCreatorDialog`)**: Sized the Pack Creator window cleanly to its content (`>= 1180x820`, clamped to 92% of the current screen's usable rect via `PopupCentered(targetSize)`) so it no longer opens smaller than its controls.

## [0.14.0] - 2026-12-08

### Added
- **Viewport Click-to-Select & Highlight for All Scene Objects (`ViewportMeshPickHelper`, `ViewportTransformController`, `SelectionHighlightController`, `CharacterStageController`, `PropStageController`, `SceneryStageController`)**:
  - Extended 3D viewport left-click picking to support **Characters** (using live posed skeleton bounds), **Props** (exact ray-mesh hit for both procedural presets and custom `.glb`/`.gltf` props), and **Sceneries** (double-sided Möller–Trumbore ray-triangle picking with foreground priority for characters/props standing on scenery geometry), plus left-clicking empty background to clear the selection highlight.
  - Wired actual world-space bounding boxes from `PropStageController` and `SceneryStageController` into `SelectionHighlightController` so clicking any object immediately wraps it in a properly sized selection ring, corner ticks, halo, and overhead beacon.
- **Custom `.glb`/`.gltf` Prop Import & Persistent Workspace Asset Libraries (`UserPackLibrary`, `UserPropLibrary`, `PropStageController`, `AssetBrowserPanel`, `WorkspacePackageController`, `TimelineSequencerPanel`, `MainWorkspace`)**:
  - Added full runtime `GltfDocument` mesh loading and 3D turntable preview support for `ScenePropKind.CustomMesh` props (`File -> Import Custom Prop`, Timeline `+ Prop -> Import Custom Prop`, and Asset Browser **Props** tab).
  - Added `UserPackLibrary` (`imported_packs.json`) to persist imported `.mrpack`/`.mranim` animation bundles across sessions and automatically reload them on startup into the Asset Browser and Compatibility Map, with 1-click **Remove (`x`)** and missing-file indicators in the **Packs** tab (plus a quick `+ Import Animation Pack / Clip` button in the **Anims** tab).
  - Added `UserPropLibrary` (`imported_props.json`) to remember imported `.glb`/`.gltf` props and sceneries across sessions in the Asset Browser **Props** tab with live 3D turntable preview, 1-click **`+ Prop`**, **`+ Scene`**, and **`x` Remove** actions.
- **Blender-Style Modal Scale (`S`) Keybind (`ViewportTransformController`, `SequencerInspectorPanel`)**:
  - Press **`S`** with any Character, Prop, or Scenery selected to uniformly scale via radial mouse distance from pivot, typed numeric multiplier (e.g. `0.5`, `2`), `Ctrl` snapping, mid-modal `G`/`R`/`S` switching, and single-step Undo/Redo commit (`LMB`/`Enter`) or cancel (`RMB`/`Esc`); widened Inspector scale SpinBox ranges (`0.05x–10x` for characters, `0.001x–100x` with `AllowGreater` for props and sceneries).
- **Inline Scene Name Editor & First-Save Auto-Naming (`ProjectPackager`, `WorkspacePackageController`, `MainWorkspace`)**:
  - Added an inline editable **Scene Name** field directly in the top toolbar (plus `File -> Rename Scene...`) backed by `UpdateProjectSettingsCommand` (Undoable, live-synced with the OS window title, Recent Projects, and Files dock).
  - When saving a project for the first time while its name is still unset/default (`Untitled Scene`), automatically sets the scene name from the chosen `.mrender` filename (stripping `_bundle` on Self-Contained saves).
- **Native Autodesk FBX (`.fbx`) Runtime Support (`RuntimeSceneDocumentLoader`, `GltfHumanoidRigAdapter`, `PropStageController`, `SceneryStageController`, `CharacterImportDialog`, `PackCreatorDialog`, `AssetBrowserPanel`, `MainWorkspace`)**:
  - Added zero-dependency runtime `.fbx` loading powered by Godot 4's native `FbxDocument` (`ufbx`) across **Scenery**, **Custom Props**, **Rigged Characters**, and **Animation Clips**, including automatic Sketchfab sibling `textures/` base-path resolution and implicit alpha-cutout post-processing.
- **Hide Studio Reference Floor by Default on Scenery Import (`SceneScenery`, `MainWorkspace`, `SequencerInspectorPanel`)**:
  - Importing a 3D scenery now defaults `HideReferenceFloor = true` so the studio floor mesh doesn't z-fight or clip with imported environments while keeping the ground physics/gravity plane active (still toggleable per scenery via the **Hide Studio Reference Floor** checkbox in Properties).
- **Direct Animation Placement on the Timeline (`TimelineSequencerPanel`, `AssetBrowserPanel`, `MainWorkspace`)**:
  - Drag and drop animations from the **Asset Browser** or **Compatibility Map** directly onto any Character or Layer row on the Timeline (with live target row highlight, timestamp line, and action badge): places at the dropped timestamp on empty tracks, auto-layers partial-body animations (e.g. `Wave Hello`, `Nod Agree`) when dropped onto an occupied interval, and appends & auto-connects onto existing chains in a single Undoable `CompositeCommand`.
  - Added a **`+ Anim`** toolbar button and right-click **`Add Animation to Track`** / **`Add Animation on New Layer`** submenus on Character and Layer Timeline rows, kept automatically in sync with imported packs.

### Fixed
- **Emissive / Hand-Painted Character Textures in Viewport (`GltfHumanoidRigAdapter`)**: Expanded `DetectAuthoredTexturedMaterials` to recognize `EmissionTexture`, `NormalTexture`, `RoughnessTexture`, `MetallicTexture`, `VertexColorUseAsAlbedo`, and `ShaderMaterial` (in addition to `AlbedoTexture`) so hand-painted/emissive glTF characters keep their authored textures in the main viewport instead of being overridden by the untextured Lookbook body material.
- **Implicit Alpha-Cutout Transparency on Imported glTF Models (`ViewportMeshPickHelper`, `PropStageController`, `SceneryStageController`, `GltfHumanoidRigAdapter`)**: Automatically enables `AlphaScissor` (`0.5` threshold) on opaque glTF materials whose embedded `AlbedoTexture` actually contains transparent alpha pixels (fixing black square cutouts on foliage/leaf cards exported without `alphaMode: "MASK"`).

## [0.13.1] - 2026-12-08

### Changed
- **Platform-Native Standalone Config Directory (`AppPaths`, `AppSettingsStore`, `AppSettingsOverlay`, `MainWorkspace`, `Loc`, `project.godot`)**:
  - Detached all Modular Render user settings and Godot runtime data from `godot/app_userdata/` by enabling `config/use_custom_user_dir=true` (`custom_user_dir_name="modular-render"`) in `project.godot` and introducing pure-C# `AppPaths`.
  - **Linux (XDG split)**: User settings (`app_settings.json`, `workspace_layout.json`, `export_settings.json`, `recent_projects.json`, `imported_characters.json`) and external `locales/` now live in `$XDG_CONFIG_HOME/modular-render/` (`~/.config/modular-render/`), while Godot engine runtime files (`override.cfg`, `logs/`, shader cache) live in `~/.local/share/modular-render/` (with automatic startup `override.cfg` sync).
  - **Windows & macOS (unified)**: Settings and engine runtime files live together in `%APPDATA%\modular-render\` and `~/Library/Application Support/modular-render/`.
  - Added an **Open Config Folder** button in the Settings window footer to open the active config directory directly in the OS file manager.
- **Compatible-Only GPU Encoder Lists & Settings Tab Scroll Reset (`AppSettingsOverlay`, `ExportRenderDialog`)**:
  - Filtered the Video Encoder dropdowns in both **Settings** and **Export** to show only **Auto (GPU if available)**, **CPU Software**, and GPU hardware encoders verified as working on the user's current hardware (hiding incompatible vendor encoders like NVIDIA NVENC on AMD GPUs).
  - Switching category tabs (or reopening) in the Settings overlay now resets the vertical scroll position to the top.
- **CHANGELOG Release Notes in GitHub Alpha Releases (`.github/workflows/release-alpha.yml`)**: Automatically extracts the matching `## [X.Y.Z]` section from `CHANGELOG.md` into the published GitHub Release body (with fallback to GitHub auto-generated notes if no section matches).

### Fixed
- **Export Dialog Inheriting Global FPS, Encoder & Export Folder Defaults (`ExportRenderDialog`, `AppSettingsOverlay`)**: Fixed Export Render ignoring **Default Project & Export FPS**, **Preferred Video Encoder**, and **Default Export Folder** from App Settings (stopped `export_settings.json` from freezing unmodified default values as overrides, applied App Settings defaults on open, and immediately synced changes made in Settings into the Export dialog).

## [0.13.0] - 2026-12-08

### Added
- **Software-Wide Settings Overlay (`AppSettings`, `AppSettingsStore`, `AppSettingsOverlay`, `MainWorkspace`, `ProjectLauncherOverlay`, `project.godot`)**:
  - Added a dedicated modal **Settings** window (styled consistently with the Project Launcher) accessible from the top toolbar, `File -> Settings... [Ctrl+,]`, and the Project Launcher footer, persisted in `user://app_settings.json`.
  - **Graphics & Viewport**: **Graphics Backend** switcher between **Vulkan (Forward+ — Default / Recommended)** and **OpenGL (Compatibility)** persisted via Godot's `user://override.cfg` (`application/config/project_settings_override`) with live active renderer readout, restart banner, and 1-click **Restart Now** relaunch; plus live **3D Anti-Aliasing (MSAA)** (`Off`/`2x`/`4x`/`8x`), **Display VSync**, **Viewport Max FPS**, and **Default Lookbook Preset**.
  - **Workspace & Controls**: **Show Project Launcher on Startup**, **Confirm Unsaved Changes on Exit**, **Timeline Mouse Wheel** axis preference, **Use Native OS File Dialogs**, **Show 3D Prop Anchor Gizmos**, **Transition Ghosts by Default**, and **Interface Language** selector.
  - **Export & Tools**: **Uncap Render Speed during Export** (temporarily disables VSync & `Engine.MaxFps` inside `DeterministicSceneRenderer.RenderAsync` so GPU export isn't throttled to 60 Hz, restoring settings afterward), **Async Export Queue** toggle, **Preferred Video Encoder** selector, **Default New Project FPS**, **Custom FFmpeg Executable Path** (with live FFmpeg + GPU encoder auto-detection), and **Default Export Folder**.
- **Async Bounded `Channel<T>` Export Pipeline & GPU Hardware Video Encoding (`AsyncFrameExportQueue`, `FfmpegHardwareEncoders`, `FfmpegCliVideoEncoder`, `DeterministicSceneRenderer`, `ExportRenderDialog`, `CliRenderArguments`)**:
  - Added a bounded producer-consumer `Channel<T>` background export queue (`AsyncFrameExportQueue<TFrame>`): strictly ordered single-worker streaming to FFmpeg `stdin` for video exports and parallel multi-threaded `PNG`/`EXR` saving for image sequences, with backpressure, immediate error propagation, and leak-free disposal on cancellation.
  - Added cached 1-frame real hardware encoder probing (`FfmpegHardwareEncoders`) and per-backend FFmpeg CLI argument generation for **NVIDIA NVENC** (`*_nvenc`), **Linux VA-API** (`*_vaapi` via `/dev/dri/renderD*`), **AMD AMF** (`*_amf`), **Intel Quick Sync** (`*_qsv`), and **Apple VideoToolbox** (`*_videotoolbox`), with automatic fallback to CPU software encoding (`libx264` / `libx265` / `libvpx-vp9` with `-row-mt 1`).
  - Added an **Encoder** selector to `ExportRenderDialog` (persisted in `user://export_settings.json`), CLI `--encoder <auto|cpu|nvenc|vaapi|amf|qsv|videotoolbox>` and `--sync-export` flags, and live render FPS + active codec readouts during and after export.

### Changed
- **Detached `Timeline Properties` Dock Window (`TimelineSequencerPanel`, `SequencerInspectorPanel`, `MainWorkspace`)**: Moved `SequencerInspectorPanel` out of the cramped internal split inside `TimelineSequencerPanel` into its own full-height dockable window (**Timeline Properties** / `Properties`, pinned on the Right dock by default), giving the Timeline Sequencer full horizontal width and making selected track/clip/cue/ragdoll properties clearly visible and freely repositionable.

## [0.12.1] - 2026-12-07

### Added
- **Persistent Export / Render Dialog Preferences** (`ExportRenderDialog`, `MainWorkspace`): Remembers the last selected export options (format/codec, resolution/dimensions, FPS, CRF quality, Lookbook override, and output path) in `user://export_settings.json` across sessions and dialog reopens.
- **Dock Rail Toggle Button Context Menu** (`WorkspaceDockHost`): Right-clicking any edge rail tab now opens a context menu to **Show / Hide**, switch between **Pin to Dock** and **Float (Overlay Drawer)**, move the window to **Dock Left / Dock Right / Dock Bottom**, or **Reset Default Layout**.

### Changed
- **Timeline Scroll Axes Inverted** (`TimelineSequencerPanel`): Normal mouse-wheel scrolling now scrolls the timeline vertically while `Shift + Scroll` scrolls horizontally (with strict axis isolation at scroll boundaries).
- **Consistent Left/Right Horizontal Dock Stacking, Independent Per-Panel Resize Bars & Auto-Shrinking Zones** (`WorkspaceDockHost`): Pinned panels in the Left dock now stack horizontally side-by-side matching the Right dock; replaced nested `SplitContainer`s with explicit per-panel resize bars (`DockedResizeBar`) so each divider resizes strictly its own window across Left, Right, and Bottom docks (with the 3D Viewport absorbing the delta), and hiding/retracting any pinned panel immediately shrinks the dock zone back by that panel's exact size.
- **Problems (Diagnostics) Row Selection Highlight** (`DiagnosticsDockPanel`): Clicking or right-clicking any row in the Diagnostics/Problems dock now highlights the active line with a tinted accent background and severity-colored left border (including non-jumpable runtime/timeline entries).
- **Updated README** (`README.md`): Refreshed project status, key features, keyboard shortcuts (`O` for Transition Ghosts, `G`/`R` viewport transforms), repository layout, and Phase 4 roadmap for `v0.12.0`.

## [0.12.0] - 2026-12-07

### Added
- **Step 3.5 — Deterministic Articulated Ragdoll Physics & SpringBone Layering** (`RagdollModels`, `RagdollSolver`, `ScenePropColliderExtractor`, `GodotRagdollSkeletonAdapter`, `CompiledTrackPlayer`, `SceneryStageController`, `CharacterStageController`, `TimelineSequencerPanel`, `SequencerInspectorPanel`, `MainWorkspace`):
  - Implemented a pure-C# fixed-timestep **XPBD articulated humanoid ragdoll solver** (`RagdollSolver`) reusing Step 3.4's `BakedBonePoseCache` (with both local bone rotations and world-anchored hips local positions) for instant (~10ms), bit-deterministic baking across Linux/Windows/macOS, interactive forward/reverse scrubbing, and headless CLI `--render` export across glTF, VRM, and MMD rigs (including MMD D-bone inheritance).
  - Supports inherited linear bone velocities from the preceding animation (`inherit_velocity_scale`), directional knockback impulses (`impulse_velocity` targeting `Torso`, `FullBody`, `Head`, or `Hips`), active-ragdoll muscle tone (`muscle_stiffness`), anatomical pelvis/ribcage trusses and knee/elbow/spine joint limits, limb self-collision, floor collisions, analytical `SceneProp` box collisions (`Chair`, `Stool`, `Table`, `Door`, `CustomMesh`), and spatial-hashed static triangle collisions extracted from imported Blender `.glb`/`.gltf` sceneries.
  - Layers Step 3.4 deterministic **SpringBone hair/cloth simulation** directly on top of baked ragdoll poses so hair, skirts, and accessories naturally follow ragdoll falls and impacts, while live Director Assist cameras track the ragdolled `Head`/`Chest` bones.
  - Added `ragdoll_spans` (`CharacterRagdollSpan`, `RagdollSpanEvaluator`, reversible `Add/Update/RemoveCharacterRagdollSpanCommand` Undo/Redo, and `.mrender` persistence), a Timeline **`+ Ragdoll`** toolbar button & compact draggable/resizable **Ragdoll** sub-row (with recovery blend-out tail & `Hold Until Scene End` mode), context menus (`F2` rename, `Delete`, toggle, re-bake), and a dedicated **Ragdoll Span Inspector** with 1-click impulse presets (**Drop Limp**, **Shove Back**, **Launch Up**).

## [0.11.0] - 2026-12-07

### Added
- **Persistent Imported Characters Library & `Done` Import Action** (`UserCharacterLibrary`, `CharacterImportDialog`, `AssetBrowserPanel`, `MainWorkspace`): Imported custom character models (`.glb`, `.gltf`, `.vrm`, `.pmx`, `.pmd`) are now persisted across sessions in `user://imported_characters.json` and displayed directly in the Asset Browser **Characters** tab with live 3D turntable preview, 1-click **Apply**, **`+` Spawn**, and **`x` Remove** (keeps file on disk). Added a **`Done`** button to `CharacterImportDialog` to save a character into the workspace library without spawning a track or replacing the active character.
- **Native System File Explorer Dialogs** (`MainWorkspace`, `CharacterImportDialog`, `SequencerInspectorPanel`): Enabled `UseNativeDialog = true` (when not headless) across character import, scenery import, audio clip, and Rhubarb lip-sync file browsers so all project/asset browsing consistently opens the OS native file picker.
- **Timeline Mouse Start-Offset Dragging** (`TimelineSequencerPanel`): Dragging horizontally anywhere on a character track body, multi-layer character layer body, or multi-layer character group summary bar now smoothly moves its start offset with coalesced Undo/Redo, 4px click-vs-drag protection (plain click still selects, focuses the graph node, and scrubs), and hover cursor feedback (`Move` / `Hsize`).
- **Per-Part & Per-Chain Secondary Motion Physics Toggles** (`SecondaryMotionModels`, `SpringBoneSolver`, `CharacterStageController`, `SequencerInspectorPanel`): Added `disabled_chains` persistence to `SecondaryMotionSettings` (integrated into deterministic cache fingerprints and Undo/Redo) plus a collapsible **Physics Parts** tree in the Character Inspector grouped by category (*Hair*, *Ears & Tail*, *Cloth & Skirt*, *Chest*, *Accessories & Other*) with group-level, individual chain-level, and **All On / All Off** toggles for both VRM and MMD characters.
- **Character Mesh Part Visibility & Timed Part / Physics Timeline Cues** (`TimelineTracks`, `SceneProject`, `TimelineCommands`, `MmdModel`, `MmdBinaryParser`, `MmdCharacterRigAdapter`, `GltfHumanoidRigAdapter`, `LoadedCharacterRig`, `LookbookViewportController`, `SpringBoneSolver`, `CharacterStageController`, `TimelineSequencerPanel`, `SequencerInspectorPanel`):
  - Added baseline **Mesh Parts** visibility toggles (`hidden_mesh_parts`) across glTF, VRM, and MMD models (per-material `MeshInstance3D` nodes on MMD for zero-shadow native `Visible` hiding, single-surface `Visible` + zero-area vertex-discard surface override on merged glTF/VRM meshes, and 1-click presets extracted from PMX `morphType == 8` alpha-hiding material morphs & group morphs).
  - Added timestamped **Part / Physics Cues** (`state_cues`, `CharacterStateCue`, `CharacterStateCueEvaluator`, Undo/Redo commands) enabling deterministic showing/hiding of mesh parts and enabling/disabling of master physics or individual/grouped SpringBone chains at any timestamp along the timeline (with smooth timed `SpringBoneSolver.BakeTimeline` baking, draggable diamond/pill cue markers in a compact Timeline sub-row, right-click context menu, `F2` rename, `Delete`, and a dedicated Cue Inspector).

### Changed
- **Grouped MMD Character Entries in Files Dock** (`ProjectFileInventory`, `ProjectFilesDockPanel`): MMD character sibling textures are now grouped under the single character entry (`RelatedFiles`) instead of flooding the **Characters** category with individual texture rows, showing only the main model file (e.g. `.pmx` / `.pmd`) in the **Path** column and summarizing the grouped texture count in the entry detail/tooltip.

### Fixed
- **MMD Secondary-Motion Physics Stability & Joint Limits** (`MmdModel`, `MmdBinaryParser`, `MmdSecondaryMotionMapper`, `SecondaryMotionModels`, `SpringBoneSolver`): Parsed PMX/PMD `PositionLimitMin/Max` and `RotationLimitMin/Max` on `MmdJoint`, added per-joint `MaxAngleRadians` swing-cone clamping and per-joint collider group filtering in `SpringBoneSolver`, skipped rotationally locked (`0°`) standalone chains (preventing chest/collar collapse and flipping), and calibrated MMD gravity vs. stiffness by bone rest orientation and damping so upright bones (e.g. fox ears) stay upright while hanging hair and cloth drape naturally.
- **MMD Character T-Pose, D-Bone Leg Rigging & A-Pose/T-Pose Retargeting** (`MmdCharacterRigAdapter`, `MmdBinaryParser`, `MmdModel`, `LoadedCharacterRig`, `CompiledTrackPlayer`, `HumanoidRetargetMath`, `GltfHumanoidRigAdapter`): Fixed unbound `MeshInstance3D.Skeleton = ".."` on procedurally built MMD meshes (which previously left skinned meshes frozen in bind pose while animating `Skeleton3D`), added PMX bone transform inheritance (`flags & 0x0100 / 0x0200`) parsing and topologically sorted deterministic evaluation in `CompiledTrackPlayer` (so MMD D-bones such as `左足D`/`左ひざD`/`左足首D`, arm twist bones, and cancel bones animate accurately), and added semantic world-space limb bind-pose alignment (`HumanoidRetargetMath.ComputeLimbBindPoseAlignments`) so A-pose MMD and T-pose rigs retarget accurately from arms-down clips (including mirrored clips).

## [0.10.2] - 2026-12-07

### Fixed
- **Release Workflow Export Presets (`release-alpha.yml`)**: Moved Linux and Windows `binary_format/architecture="x86_64"` under `[preset.0.options]` (eliminating the nonexistent `preset.0.options` warning) and switched macOS export architecture to `"universal"` (`arm64` + `x86_64`) to match Godot's official `godot_macos_release.universal` export template.

## [0.10.1] - 2026-12-07

### Added
- **Project "Files" Docked Panel** (`ProjectFileInventory`, `ProjectFilesDockPanel`, `MultiPackAssetResolver`, `MainWorkspace`): Added a retractable, movable **Files** dock window displaying every file related to the active project — grouped by **Project**, **Characters** (including MMD referenced sibling textures), **Props**, **Scenery**, **Audio & Lip-Sync**, **Packs**, and **Animation Clips** — with a toggleable **Path** column (hidden by default) displaying clean relative paths (full absolute paths preserved in tooltips, OS reveal, and clipboard actions), live search filtering, missing-file indicators & rail badge count, double-click reveal, and a right-click context menu (**Open in File Explorer**, **Open Containing Folder**, **Open File**, **Copy Relative Path**, **Copy Absolute Path**, **Copy Containing Folder Path**, **Show Path Column**, **Refresh**).

### Fixed
- **macOS `arm64` Export Texture Compression** (`project.godot`): Enabled `rendering/textures/vram_compression/import_etc2_astc=true` required by Godot 4 when exporting Apple Silicon (`arm64`) macOS bundles.
- **Timeline Track Header `Delete` & Multi-Layer Character Selection** (`TimelineSequencerPanel`): Preserved keyboard focus inside the Timeline canvas whenever clicking/rebuilding track header rows so pressing `Delete` works immediately after selecting any row name (characters, layers, props, scenery, audio tracks); enabled direct visual selection of multi-layer character headers and summary bars so pressing `Delete` removes the character together with all of its timeline layers and graphs (with full Undo/Redo).

## [0.10.0] - 2026-12-07

### Added
- **Experimental macOS Apple Silicon (`arm64`) Support** (`.github/workflows/ci.yml`, `.github/workflows/release-alpha.yml`, `BuiltinPackLocator`, `Loc`, `FfmpegCliVideoEncoder`, `docs/export-and-packaging.md`): Added `macos-latest` to the CI build-and-test matrix, added an automated `package-macos` release job exporting ad-hoc-signed `ModularRender.app` (`arm64`) bundles with embedded `Contents/Resources/assets` and headless CLI render verification, extended `BuiltinPackLocator` & `Loc` to discover assets inside `.app/Contents/Resources`, and extended `FfmpegCliVideoEncoder` with directory-path resolution plus Homebrew/MacPorts macOS fallbacks.
- **Native Pure-C# MMD (`.pmx` / `.pmd`) Runtime Loader & `.mrender` Sibling Texture Bundling** (`MmdModelDocument`, `MmdBinaryParser`, `ShiftJisDecoder`, `MmdSecondaryMotionMapper`, `MmdCharacterRigAdapter`, `CompositeCharacterRigAdapter`, `ProjectPackager`, `LipSyncModels`, `CharacterImportDialog`): Load MMD **PMX 2.0/2.1** and **PMD 1.0** characters directly at runtime with zero external tools — including geometry, BDEF1/BDEF2/BDEF4/SDEF/QDEF skinning, per-material compacted `ArrayMesh` surfaces, case-insensitive sibling textures, vertex/group morphs as Godot BlendShapes (with Japanese vowel morph `あ`/`い`/`う`/`え`/`お`/`ん` auto lip-sync), MMD rigid-body/joint → deterministic SpringBone mapping, and portable `.mrender` bundling of referenced sibling textures preserving relative paths.
- **Full VRM 0.x & 1.0 Support** (`VrmMetadataParser`, `GltfHumanoidRigAdapter`, `CompiledTrackPlayer`, `LookbookViewportController`, `CharacterImportDialog`): Pure-C# GLB/glTF extension parser reading VRM 1.0 (`VRMC_vrm`, `VRMC_springBone`, `VRMC_materials_mtoon`) and VRM 0.x (`VRM` `meta`, `humanoid`, `blendShapeMaster`, `secondaryAnimation`, `materialProperties`), authoritative humanoid bone overrides taking precedence over heuristic matching, normalized VRM expression presets wired into deterministic lip-sync & custom parameters, MToon & textured material preservation across Lookbook presets (except Clay Mannequin sculpt mode), and VRM inspection summaries in `CharacterImportDialog`.
- **Deterministic Hair / Secondary-Motion Simulation (SpringBone) & Reusable Bake Cache** (`SecondaryMotionModels`, `SpringBoneSolver`, `BakedBonePoseCache`, `GodotSpringBoneSkeletonAdapter`, `CharacterStageController`, `SequencerInspectorPanel`): Pure-C# fixed-timestep Verlet SpringBone solver with sphere/capsule colliders, center-space inertia, deterministic warmup & wind turbulence, auto-bake-on-demand into a reusable per-frame `BakedBonePoseCache` (designed for Step 3.5 Ragdoll reuse) guaranteeing bit-identical playback, reverse scrubbing, and CLI/video export, plus Undo/Redo Character Inspector controls (`Enabled`, `Stiffness`, `Gravity`, `Drag`, `Wind X/Z`, `Wind Gusts`, `Bake Rate`, and **Re-Bake Physics Cache**).

### Fixed
- **Strict Timeline Scroll Axis Isolation** (`TimelineSequencerPanel`): Normal mouse-wheel scrolling now strictly scrolls the timeline horizontally (and stops at horizontal boundaries without spilling into vertical scrolling), while `Shift + Scroll` strictly scrolls vertically.

## [0.9.3] - 2026-12-07

### Added
- **Character Model Import Wizard (`.glb` / `.gltf` / `.vrm`) & Japanese MMD Bone Mapping** (`CharacterImportDialog`, `HumanoidBoneMap`, `GltfHumanoidRigAdapter`, `AssetBrowserPanel`, `MainWorkspace`): Added **File -> Import Character Model (.glb / .gltf / .vrm)...** and an Asset Browser Characters import button with live skeleton/rig inspection (canonical bone count, fingers, toes, missing core bones), editable Display Name, Scale, and Body Types/Races, 1-click **Apply to Active Character** or **Spawn New Character** (with automatic `.mrender` bundling), `.vrm` glTF container support, and Japanese/English MMD bone aliases (including full-width digits `０`–`９`) for Blender `mmd_tools` exports.
- **Timeline Vertical Scrolling (`Shift + Scroll`)** (`TimelineSequencerPanel`): Holding `Shift` while scrolling the mouse wheel anywhere over the timeline canvas or track lanes scrolls the timeline vertically.
- **Full 30-Bone Finger & Toe Rig Compatibility** (`HumanoidBone`, `HumanoidBoneMap`, `BodyPartMask`, `GltfHumanoidRigAdapter`): Added all 30 canonical Godot `SkeletonProfileHumanoid` / VRM finger bones with Godot, VRM, Mixamo, and Blender Rigify aliases, full left/right mirroring, `LeftHand`/`RightHand` mask mapping, extra-toe classification, and rest-pose delta retargeting + name mirroring (`*.L` ↔ `*.R`, `Left*` ↔ `Right*`) for unmapped extra bones.
- **Character `body_types` (`string[]`) & Non-Blocking Animation Suggestions** (`BodyTypeCompatibility`, `CharacterTrack`, `CharacterModelEntry`, `ModularAnimation`, `TimelineCompiler`, `SequencerInspectorPanel`, `AssetBrowserPanel`, `PackCreatorDialog`): Added freeform user-defined `body_types` (e.g. `["humanoid"]`, `["bird"]`, `["dog"]`, empty allowed) on characters and `compatible_body_types` on animations, surfacing advisory non-blocking `BODY_TYPE_SUGGESTION` Info diagnostics and Asset Browser badges without ever blocking authoring.
- **Blender glTF/GLB Scenery Import** (`SceneScenery`, `SceneryStageController`, `ProjectPackager`, `TimelineSequencerPanel`, `SequencerInspectorPanel`): Added first-class imported 3D scenery/environment support (`.glb`/`.gltf` exported from Blender or scenery packs) via **File -> Import Scenery (.glb / .gltf)...** and Timeline **`+ Scenery`**, with transform controls, toggleable studio reference floor hiding, full Undo/Redo, and automatic `.mrender` archive bundling.
- **Blender-Style 3D Viewport Transforms & Click-to-Select** (`ViewportTransformController`): Left-click characters or props in the 3D viewport to select them; press **`G`** (Move on XZ plane with `X`/`Y`/`Z` axis locks, `Shift+X/Y/Z` plane locks, 3D axis guide lines, numeric meter entry, and `Ctrl` grid snap) or **`R`** (Rotate yaw with numeric degree entry and `Ctrl` 15° snap), with `LMB`/`Enter` confirming as a single Undo step and `RMB`/`Esc` canceling.
- **3D Viewport Selection Highlight** (`SelectionHighlightController`): Displays an editor-only glowing floor ring, corner ticks, translucent halo, and overhead marker tracking the currently selected character or prop across the Timeline, Inspector, and Viewport (automatically hidden during video/image export).
- **Timeline Track Deletion (`Delete`) & Renaming (Context Menu + `F2`)** (`TimelineSequencerPanel`, `SequencerInspectorPanel`): Pressing `Delete`/`Backspace` while focused in the Timeline removes the selected character track, layer, prop, audio track, audio clip, camera shot, lookbook cue, or sync lock with Undo/Redo; pressing `F2` or choosing **Rename... [F2]** from any row/lane context menu opens a rename dialog (with Undo/Redo), and Audio Track headers are now clickable/selectable.
- **Sync Lock Spatial Continuity & Diagnostics** (`MultiCharacterSyncGroup`, `CompiledTimeline`): Added pre-sync approach locomotion steering, post-sync world position continuity (`return_to_track_after_sync` defaulting to `false` so followers no longer snap back after a sync ends), and compile-time `SYNC_DISTANCE_JUMP` / `SYNC_STANCE_MISMATCH` warnings.
- **Seated Prop Anchor Clearance** (`PropAnchor.ExitClearanceMeters` & `PropSteeringSolver`): Seated anchors now smoothly approach and step forward clear of chair geometry during `stand_to_sit` / `sit_to_stand` transitions while ramping Contact IK smoothly in and out.

### Changed
- **Transition Ghosts Disabled by Default** (`TransitionGhostController`, `MainWorkspace`): Onion-skin transition ghosts now start disabled and toggle with **`O`** (freeing **`G`** for upcoming Blender-style Grab/Move transforms).
- **Strict Posture/Stance Enforcement in Compatibility Graph & Auto-Connector** (`ModularAnimation`, `CompatibilityGraph`, `AutoConnector`, `SceneGraphCompiler`, `studio-expressive/manifest.json`): Cross-group `parent_groups` edges can no longer bypass conflicting concrete stances (e.g. `sitting` -> `standing`); posture-preserving `"any"` animations (such as `nod_agree`) now carry forward the active concrete stance during pathfinding and compilation so `AutoConnector` never skips `sit_to_stand`.

### Fixed
- **GraphEdit Clipboard Shortcuts (`Ctrl+C` / `Ctrl+V` / `Ctrl+X` / `Ctrl+D`)** (`AnimationGraphController`, `MainWorkspace`): Connected Godot `GraphEdit`'s native `CopyNodesRequest`, `PasteNodesRequest`, `CutNodesRequest`, and `DuplicateNodesRequest` signals and guarded bare single-key shortcuts (`C`, `O`, `Space`) from firing on modifier key combos.
- **Chair Teleportation on Expanded `stand_to_sit` Bridges & Same-Chair Walk/Run Loop** (`PropSteeringSolver`): Recognized any preceding `InPlace` stance-changing bridge segment (whether auto-inserted or expanded/manually placed), extended seated anchor dwell across immediately following same-stance clips (e.g., `sit_idle` -> `sit_talk`), and added a smooth deterministic teardrop loop when walking/running away from and returning to the same prop anchor so characters no longer run in place.

## [0.9.2] - 2026-12-04

### Fixed
- **Auto-Hide Unpinned Dock Flyouts on Focus Loss** (`WorkspaceDockHost`): Unpinned dock panels opened as flyout drawers now automatically retract back to their edge rails when focus moves outside the panel (via clicking outside, keyboard focus change, or finishing a drag-and-drop onto another workspace panel), while staying open during in-panel interactions and open dropdown/context menus.
- **Vertical Stacking for Bottom Dock Panels** (`WorkspaceDockHost`): Pinned panels in the Bottom dock zone now stack vertically (`VSplitContainer`) instead of splitting horizontally so wide panels like the Timeline Sequencer keep full horizontal width.

## [0.9.1] - 2026-12-04

### Changed
- **Data-Driven Starter Demo Example (`assets/examples/starter_demo.mrender`)**: Moved the Starter Demo scene out of hardcoded C# (`MainWorkspace.CreateStarterDemoProject`) into a real portable `.mrender` example project loaded via `ProjectPackager.LoadFromArchive` (so the demo can be edited, saved, dragged-and-dropped, or CLI-rendered directly), and updated `.github/workflows/release-alpha.yml` to package all built-in packs and `assets/examples/`.

### Fixed
- **Asset Browser Prop Previews** (`AssetBrowserPanel` & `PropStageController`): Reused `PropStageController.BuildPropPreviewNode` (chair legs/backrest, stool pedestal, table legs/top, doorway frame/handle, and anchor gizmos) with per-prop turntable framing instead of placeholder bounding boxes.

## [0.9.0] - 2026-12-04

### Added
- **Automated Pose Continuity Scoring** (`ModularRender.Core.Graph.PoseContinuityEvaluator` & `GltfPoseContinuityProvider`):
  - Computes rig-independent canonical boundary bone-angle deltas (`WeightedMeanAngleDegrees`, `MaxBoneAngleDegrees`, `WorstBone`) and normalized hip-height deltas across clip boundaries (scoped by shared `BodyPartMask`), classifying transitions as **`Smooth`**, **`Minor Pop`**, or **`Hard Cut`**.
  - Displays live continuity badges and color-coded status in `CompatibilityMapPanel` (spawner rows & hover tooltips) and `AssetBrowserPanel`, and emits clickable `POSE_CONTINUITY_HARD_CUT` warnings in `DiagnosticsDockPanel` for abrupt direct links.
- **Expanded Built-in CC0 Content Library** (`assets/builtin-packs/` & `tools/generate_library_packs.py`):
  - Added first-class `CharacterModelEntry` (`characters`) support on `AnimationPackManifest`, `AnimationPackLoader`, and `AnimationLibrary`, plus automatic discovery of all built-in packs under `assets/builtin-packs/` via `BuiltinPackLocator.FindAllBuiltinPackDirectories()`.
  - Added 3 new CC0 humanoid character rigs in `starter-humanoid/characters/` (**Stylized Hero**, **Compact Companion**, and **Studio Bot**, alongside **Studio Mannequin**) all on `SkeletonProfileHumanoid`.
  - Added new built-in CC0 modular animation pack **`builtin_expressive`** (`assets/builtin-packs/studio-expressive/`) featuring 8 new animations across 10 `.glb` clips: `cheer_celebrate`, `nod_agree`, `point_forward`, `bow_polite`, `jog_relaxed` (with `enter`/`exit`), `jump_hop`, `sit_talk`, and `think_ponder`.
- **Asset Browser Dock with Live 3D Previews** (`AssetBrowserPanel`):
  - Added retractable **Asset Browser** dock panel (starting minimized on the Left rail) with **Animations**, **Characters**, **Props**, and **Packs** tabs, search & pack filtering, and an isolated `OwnWorld3D` 3D preview turntable (automatically disabled when minimized) playing selected animations, characters, and prop anchors live in 3D with mouse-drag orbit.
  - Supports dragging animations directly onto the Scene Flow Graph, double-click spawning, 1-click Undo/Redo character model swapping (**Apply**) or new actor spawning, and 1-click prop spawning.
- **In-App Pack Creator & Validator** (`PackCreatorDialog`):
  - Accessible from **Packs -> Pack Creator & Validator...** and the Asset Browser **Packs** tab to author new packs or clone existing packs as templates, edit pack/animation metadata & body-part presets, browse `.glb` clips with automatic clip-name inspection, run live schema + file + **Pose Continuity** validation, export `.mrpack` or single `.mranim` archives, and optionally auto-import into the live workspace library.

## [0.8.2] - 2026-12-04

### Added
- **Drag from Compatibility Map to Scene Flow Graph** (`CompatibilityMapPanel` & `AnimationGraphController`): Added drag-and-drop spawning from both the Compatibility Map spawner list rows and interactive map nodes (compact groups or expanded animation sub-nodes dragged past their group box) directly onto the Scene Flow Graph at the drop position, alongside existing double-click spawning.
- **Starter Demo Hand-Holding Sync Example** (`MainWorkspace`): Added a live `Hand-Hold Walk` (`MultiCharacterSyncGroup`) pairing `Lead` (`RightHand`) and `Partner` (`LeftHand`, `scale = 0.94`) with height-compensated two-pass Hand Contact IK while `Partner`'s free right arm performs the layered `Wave Overlay` and lip-sync greeting.

### Changed
- **Non-Pinned Dock Windows Start Minimized** (`WorkspaceDockHost`): Unpinned dock panels now always start retracted to their edge rails (both on initial registration and when restoring persisted layouts), keeping the 3D viewport unobstructed until opened.

## [0.8.1] - 2026-12-04

### Added
- **Workspace Right-Click Context Menus & Graph Clipboard** (`AnimationGraphController`, `TimelineSequencerPanel`, `CompatibilityMapPanel`, `DiagnosticsDockPanel`):
  - **Scene Flow Graph**: Added full Cut (`Ctrl/Cmd+X`), Copy (`Ctrl/Cmd+C`), Paste (`Ctrl/Cmd+V`), Duplicate (`Ctrl/Cmd+D`), Select All (`Ctrl/Cmd+A`), Disconnect Links, Set as Entry Node, Expand Smart Bridge, Delete, and canvas **Add Animation** submenu (spawning directly at the right-clicked graph position) — all backed by atomic `CommandHistory` Undo/Redo and preserving internal links/parameters across multi-node copies.
  - **Timeline Sequencer**: Added right-click context menus across track headers (Character, Layer, Prop) and timeline canvas items/empty lanes (focus graph node, add/reorder/mute/remove timeline layers, add/duplicate/delete camera shots, lookbook cues, audio clips, sync locks, toggle/remove props, and jump playhead).
  - **Compatibility Map & Diagnostics**: Added right-click menus on animation spawner items & map canvas (distinguishing quick right-click from right-drag pan: Spawn, Chain After Selected, Filter/Clear Group, Expand Groups, Fit View) and Diagnostics rows (Jump to Source, Copy Message, Clear Runtime Messages), with all strings routed through `Resources/Locales/en.json`.
- **Unsaved Project Save Reminder & Dirty Indicator** (`MainWorkspace` & `WorkspacePackageController`):
  - Tracks exact project dirty state against the last saved/loaded snapshot (clearing cleanly if edits are undone back to the saved state) and reflects unsaved changes with a `*` indicator in the window title.
  - Intercepts window close (`NotificationWMCloseRequest` with `AutoAcceptQuit = false` in interactive desktop mode), `New Empty Project`, `Open Project`, `Reset Demo Scene`, Project Launcher transitions, and `.mrender` drag-and-drop with a localized **Save / Don't Save / Cancel** dialog (automatically completing the pending action after saving, or aborting cleanly if the Save dialog is canceled).

### Changed
- **Stopped-by-Default Playback**: Workspace startup, new projects, starter demo resets, and opened `.mrender` projects now always start with timeline playback stopped at `t = 0.00s` (with the transport button showing `Play`) until the user explicitly starts playback.

### Fixed
- **Context Menu Positioning** (`WorkspaceContextMenuHelper`): Positioned `PopupMenu` context menus in parent window viewport coordinates via `PopupOnParent` instead of global screen coordinates so menus open directly at the cursor and clamp cleanly inside window bounds across window offsets, multi-monitor setups, and display scaling.

## [0.8.0] - 2026-12-04

### Added
- **Prop Interaction Anchors ("Walk to Chair & Sit")** (`ModularRender.Core.Interactions` & `PropStageController`):
  - Added `SceneProp` (`Chair`, `Stool`, `Table`, `Door`, `CustomMesh` presets), `PropAnchor` (local position, facing yaw, optional seat height), `PropAnchorTarget` on `NodeParameters` / `CompiledSegment`, and reversible `CommandHistory` commands (`AddScenePropCommand`, `RemoveScenePropCommand`, `UpdateScenePropCommand`).
  - Added pure-C# deterministic `PropSteeringSolver` automatically steering preceding contiguous `RootMotion` locomotion spans along a smooth horizontal curve toward the target `PropAnchor`, aligning facing yaw across the approach/bridge transition before sitting/interacting, and emitting `MISSING_PROP_ANCHOR` diagnostics if an anchor is missing.
  - Added `PropStageController` rendering procedural CC0 studio props (`Chair`, `Stool`, `Table`, `Door`) matching Lookbook shading plus editor-only 3D anchor ring/arrow gizmos (hidden automatically during offline export), `+ Prop` toolbar menu & inspector in `TimelineSequencerPanel` / `SequencerInspectorPanel`, a **Prop Interaction Anchor** selector on `NodeInspectorPanel`, and a live Studio Chair linked to `Lead`'s `n_sit` node in the Starter Demo.
- **Deterministic Height / Contact IK Adjustments** (`ContactIkSolver` & `CompiledTrackPlayer`):
  - Added pure-C# zero-iteration `ContactIkSolver` providing seated pelvis/seat height matching (`ComputeSeatedHipsDeltaY`) and analytical 3D law-of-cosines 2-bone limb IK (`SolveTwoBoneIk`) for `LeftHand`, `RightHand`, `LeftFoot`, and `RightFoot`, applied deterministically in `CompiledTrackPlayer` during live playback, scrubbing, and offline export.
- **Multi-Character Synchronized Animations** (`SyncParticipantDefinition` & `MultiCharacterSyncGroup`):
  - Added optional `participants` schema (`role`, `clip`, `relative_offset`, `relative_yaw_degrees`, `contact_bone`) on `ModularAnimation` and added `hand_hold_walk` (`leader` + `follower`) to `assets/builtin-packs/starter-humanoid/manifest.json`.
  - Added `MultiCharacterSyncGroup` on `SceneProject.SyncGroups` with reversible commands (`AddSyncGroupCommand`, `RemoveSyncGroupCommand`, `UpdateSyncGroupCommand`), smooth follower spatial alignment, two-pass live midpoint **Hand Contact IK** in `CharacterStageController` compensating height differences across characters, and `+ Sync Lock` UI & draggable/resizable sync bars in `TimelineSequencerPanel` / `SequencerInspectorPanel`.
  - Added `InteractionsAndContactIkTests` xUnit suite covering `< 1mm` analytical 2-bone IK reach, seat height scaling, "Walk to Chair & Sit" steering, and multi-character sync Undo/Redo & JSON round-trip (69/69 tests passing).

## [0.7.0] - 2026-12-04

### Added
- **Affected Body Parts (`BodyPartMask`)** (`ModularRender.Core.Animations`):
  - Added `[Flags]` `BodyPartMask` enum (`HipsRoot`, `SpineTorso`, `Head`, `FaceBlendshapes`, `LeftArm`, `LeftHand`, `RightArm`, `RightHand`, `LeftLeg`, `RightLeg`, plus `LowerBody`, `UpperBody`, `ArmsAndHands`, and `FullBody` presets), snake_case JSON array/token converter (`affected_body_parts` on `ModularAnimation`, defaulting to `FullBody` when omitted for full backward compatibility), `BodyPartMaskUtility` bone classification and left/right mirroring, and propagation onto `CompiledSegment.AffectedBodyParts` (mirror-adjusted when `Mirror = true`).
  - Updated `builtin_starter` pack's `wave_hello` to `["right_arm", "right_hand", "head"]` so it layers cleanly on top of locomotion while remaining standalone-compatible, and added a read-only `Body Parts` summary to `NodeInspectorPanel`.
- **Multiple Character Timelines / Layers & Conflict Detection** (`ModularRender.Core.Timeline` & `TimelineSequencerPanel`):
  - Added `CharacterTimelineLayer` and optional `timelines` list on `CharacterTrack` (preserving 100% backward compatibility with legacy single-graph projects via `EffectiveTimelines`) with ascending priority (`Timeline 0` = highest priority; newly added layers append below lowest priority).
  - Added reversible `CommandHistory` commands (`AddCharacterTimelineLayerCommand`, `RemoveCharacterTimelineLayerCommand`, `UpdateCharacterTimelineLayerCommand`, `ReorderCharacterTimelineLayerCommand`) and multi-layer UX in `TimelineSequencerPanel` & `SequencerInspectorPanel` (compact single row with `+L` expanding into grouped `T0`/`T1`... rows with `^`/`v` priority reorder, `M` mute, `x` remove, per-layer offset drag, and active graph switching).
  - Added compile-time `BODY_PART_CONFLICT` warning detection in `TimelineCompiler` checking overlapping active windows across a character's non-muted timelines, reporting contested body parts and priority winner to `DiagnosticsDockPanel` (with click-to-jump layer/node focus) and highlighting contested spans on the sequencer canvas.
- **Upper-Body & Facial Layering + Deterministic Audio-Driven Auto Lip-Sync** (`ModularRender.Core.Audio` & `CompiledTrackPlayer`):
  - Upgraded `CompiledTrackPlayer` to zero-allocation ascending-priority per-bone and per-blendshape compositing (`ApplyEvaluatedState` / `ApplyLayers`), applying custom parameters only to bones/blendshapes owned by each layer and letting the highest-priority `HipsRoot` layer drive root displacement.
  - Added engine-agnostic `RhubarbLipSyncParser` (standard 9-shape `A–H, X` JSON `mouthCues` with smooth boundary ramps), pure-C# `WavLipSyncAnalyzer` (8/16/24-bit PCM & 32-bit IEEE float RIFF/WAVE RMS + ZCR envelope/viseme analyzer), `ILipSyncDataProvider` / `FileLipSyncDataProvider`, and `AudioTrackClip` lip-sync fields (`lip_sync_mode`, `lip_sync_data_path`, `lip_sync_gain`, plus `.mrender` archive embedding/remapping in `ProjectPackager`).
  - Wired deterministic lip-sync evaluation into `CompiledTimeline.Evaluate(...)` and `CompiledTrackPlayer` (driving standard VRM/ARKit/Oculus mouth blendshapes with automatic `Jaw` bone or subtle deterministic `Head` speech-cadence fallback on rigs without mouth morph targets), working identically during scrubbing and offline video/image export.
  - Added CC0 sample `assets/builtin-packs/starter-humanoid/audio/wave_greeting.wav` and `wave_greeting.rhubarb.json` wired to `Partner`'s 2-layer walk+wave demo in the Starter Scene, plus audio/Rhubarb file browser & lip-sync inspector controls in `SequencerInspectorPanel`.
  - Added `LayeringAndLipSyncTests` xUnit test suite covering `BodyPartMask`, multi-timeline commands, conflict detection, Rhubarb JSON parsing, WAV analysis, and `.mrender` lip-sync packaging (65/65 tests passing).

## [0.6.3] - 2026-12-04

### Added
- **Startup Project Launcher Screen** (`ProjectLauncherOverlay` & `RecentProjectsStore`):
  - Launches on desktop startup (skipped automatically in `--headless` and CLI `--render` modes) with **New Empty Project**, **Open Starter Demo**, **Open Project (`.mrender`)...**, persisted **Recent Projects** history (`user://recent_projects.json`), version badge, and a clickable GitHub repository link, plus `File → Project Launcher...` and `File → New Empty Project`.
- **Diagnostics & Notifications Dock Panels** (`DiagnosticsDockPanel` & `NotificationsDockPanel`):
  - Dedicated **Diagnostics (`Problems`)** bottom dock displaying filterable Errors, Warnings, and Info with click-to-jump character/node focus and live severity badges on its edge tab (replacing the cramped single-line diagnostics banner on the Timeline toolbar).
  - Dedicated **Notifications (`Activity`)** bottom dock logging timestamped render completions (with 1-click **Open Folder**), project saves/opens, and pack imports with unread badge indicators.
- **Compatibility Map Group Expansion**:
  - Added an **Expand** toggle on `CompatibilityMapPanel` that turns each group into a framed container with the group name and count along its top header and individual animation sub-nodes inside; animation sub-nodes can be dragged freely while clamped strictly inside their group box and double-clicked to spawn/chain into the Scene Flow Graph.
- **Expanded Render Export Presets** (`ExportRenderDialog`):
  - Added **1440p (`2560x1440`)** and **4K UHD (`3840x2160`)** resolution presets plus an **FPS preset selector** (`24`, `30`, `60`, `Custom`) synced bidirectionally with the manual FPS spinbox.
- **Structured JSON Localization & Theme Compatibility Infrastructure**:
  - Added `ModularRender.Core.Localization` (`LocalizationCatalog`, `LocalizationRegistry`), embedded structured JSON English catalog (`Resources/Locales/en.json` with external `locales/*.json` override discovery), and `Loc` wrapper wired across workspace UI controls.
  - Added `WorkspaceThemeManager` & `WorkspaceThemePalette` (shipping with built-in **Dark Studio** theme and ready for future themes).

### Changed
- Upgraded `WorkspaceDockHost` to remember each panel's pinned/floating preference when retracted and reopened, persist dock layout to `user://workspace_layout.json`, and display live badge counts on edge rail tabs.
- Disabled the default Godot boot splash logo in `src/ModularRender.App/project.godot` (`boot_splash/show_image=false`) with a matching dark studio background color.
- Upgraded official GitHub Actions in `.github/workflows/ci.yml` and `.github/workflows/release-alpha.yml` to Node 24 releases (`actions/checkout@v6`, `actions/setup-dotnet@v5`, `actions/cache@v5`, `actions/upload-artifact@v6`, `actions/download-artifact@v7`) to resolve Node.js 20 deprecation warnings.

## [0.6.2] - 2026-12-03

### Added
- **Visual Studio–style Retractable & Movable Dock Panels** (`WorkspaceDockHost`):
  - Made **Compatibility Map**, **Scene Flow Graph**, **Node & Transition Inspector**, and **Timeline Sequencer** individually retractable to slim Left/Right/Bottom edge rails (with rotated vertical tabs on side rails and horizontal tabs on the bottom rail).
  - Click-to-open persistent flyout drawers with resizable inner edges, Pin/Float toggling, drag-and-drop repositioning across Left/Right/Bottom drop guides, 1-click `Dock` side menus, and a top-bar `View` menu (`Retract All Panels`, `Pin All Panels`, `Reset Default Layout`).

### Changed
- Scoped `.github/workflows/ci.yml` `push` and `pull_request` triggers with `paths:` filters (`src/**`, `assets/**`, `ModularRender.sln`, `*.props`, `*.targets`, `global.json`, `.github/workflows/ci.yml`) so docs-only or .memory-bank commits skip redundant CI runs.

### Fixed
- Fixed deterministic video and image-sequence rendering (`DeterministicSceneRenderer`) outputting solid grey frames by resolving the active 3D scene world via `SubViewport.FindWorld3D()` (required when `own_world_3d = true` in Godot 4), synchronizing `ProcessFrame` + `FramePostDraw` for `Skeleton3D` skin updates, copying MSAA/AA/cull settings, and pausing live viewport playback in `MainWorkspace` during active export jobs.

## [0.6.1] - 2026-12-03

### Changed
- Replaced third-party release action in `.github/workflows/release-alpha.yml` with GitHub's built-in `gh` CLI using an immutable-release-safe draft-upload-publish flow so Linux and Windows alpha archives attach atomically before publication.
- Updated `README.md` to document shipped Alpha features, Headless CLI `--render` usage, and link to `docs/export-and-packaging.md`.

## [0.6.0] - 2026-12-03

### Added
- **Deterministic Renderer & Export Pipeline** (`ModularRender.Core.Export` & `ModularRender.App.Export`):
  - `RenderExportPlan` (`RenderOutputKind`, `RenderExportSettings`, `RenderExportPlanner`) computing deterministic fixed-timestamp frame schedules (`t = start + i / fps`) and 6-digit padded image sequence paths.
  - `FfmpegCliVideoEncoder` implementing `IVideoEncoder` by piping raw `RGBA8` frames directly into `ffmpeg` `stdin` (zero temporary image files on disk), supporting `MP4` (`libx264`/`libx265` with `+faststart`), `WebM` (`libvpx-vp9`), `MKV`, optional audio muxing, async `stderr` draining, and cross-platform `ffmpeg` discovery (`--ffmpeg`, `MODULAR_RENDER_FFMPEG`, `PATH`, Homebrew).
  - `DeterministicSceneRenderer` stepping `CompiledTimeline` inside an offscreen `SubViewport` sharing the scene `World3D` (independent of window layout, hiding onion-skin transition ghosts, supporting `--lookbook` preset overrides) to export Godot 4 native `PNG` (8-bit) and `EXR` (HDR linear half-float) sequences or pipe raw video frames into FFmpeg, with deterministic Lookbook frame fallback when running under GPU-less `--headless` dummy display drivers.
  - `ExportRenderDialog` modal UI (`File → Export Video / Image Sequence...` / `Ctrl/Cmd+E`) with format/codec selector, resolution presets & custom dimensions, FPS/CRF quality, Lookbook override, start/end range, live FFmpeg availability banner, progress bar, and cancellation.
- **Headless CLI Batch Render Mode** (`CliRenderArguments` & `MainWorkspace.RunCliRenderAndQuit`):
  - Supports `--render <scene.mrender|demo> --out <path> [--fps N] [--width W] [--height H] [--format png|exr|mp4|webm|mkv] [--codec ...] [--crf N] [--start S] [--end E] [--lookbook ...] [--ffmpeg ...]` while tolerating interleaved Godot flags, exiting with clean status codes (`0` success, `1` runtime error, `2` invalid arguments).
- **Alpha Build Packaging & Documentation**:
  - Added `.github/workflows/release-alpha.yml` to build, bundle (`assets/builtin-packs/starter-humanoid/`, licenses, docs), smoke-test, and publish Linux (`x86_64` `.tar.gz`) and Windows (`x86_64` `.zip`) alpha releases on `v*` tags and `workflow_dispatch`.
  - Added CI headless CLI PNG sequence render verification to `.github/workflows/ci.yml`.
  - Added `docs/export-and-packaging.md` covering interactive export, FFmpeg setup, Headless CLI `--render` flags, portable `.mrender`/`.mrpack`/`.mranim` archives, and alpha packaging.
- Added `ExportPipelineTests` xUnit suite including live FFmpeg stdin piping tests (54/54 total tests passing).

## [0.5.0] - 2026-12-03

### Added
- Portable `.mrender` ZIP project packaging & loading (`ModularRender.Core.Packaging.ProjectPackager`):
  - Default `ReferenceBuiltinsEmbedCustom` mode: references built-in packs by `pack_id` + `version` while embedding custom imported packs (`packs/<pack_id>.mrpack`) and standalone external character/audio assets (`assets/...`) inside the `.mrender` ZIP.
  - Optional `SelfContainedBundleAll` ("Save Self-Contained / Bundle All") mode: embeds every referenced pack (including built-ins and character `.glb` rigs) so projects open portably even with zero installed packs.
  - Strict ZIP path-traversal protection, automatic extraction caching & external path remapping on load, version-mismatch / missing-pack diagnostics, and `.mranim`/`.mrpack` export helpers (`AnimationPackLoader.ExportPackFromResolver`, `ExportSingleAnimation`, and `AnimationLibrary.RegisterOrReplacePack`).
- Project & bundle workflows in `ModularRender.App`:
  - `WorkspacePackageController` with `File` (`Save .mrender` / `Ctrl+S`, `Save As`, `Save Self-Contained` / `Ctrl+Shift+S`, `Open .mrender` / `Ctrl+O`, `Reset Demo`) and `Packs` (`Import .mrpack/.mranim`, `Export Selected Animation .mranim`, `Export Active Pack .mrpack`) menus.
  - Native OS drag-and-drop (`Window.FilesDropped`) supporting `.mranim`, `.mrpack`, and `.mrender` files directly onto the app window, with live `CompatibilityGraph` rebuilding and immediate UI/Map refresh (`AnimationGraphController.UpdateCompatibilityGraph`, `CompatibilityMapPanel.UpdateCompatibilityGraph`).
- Added `ProjectPackagingTests` xUnit suite (50/50 total tests passing).

## [0.4.0] - 2026-12-03

### Added
- Creator-defined custom animation parameters (`ModularRender.Core` & `ModularRender.App`):
  - `AnimationParameterDefinition`, `AnimationParameterType` (`float`, `bool`, `enum`), and native-primitive JSON `ParameterValue` (`ParameterValueJsonConverter`) on `ModularAnimation` and `NodeParameters.CustomParameters`.
  - Schema validation, compiler diagnostics (`INVALID_CUSTOM_PARAMETER` error and `UNKNOWN_CUSTOM_PARAMETER` warning), per-segment `ResolvedParameters`, and smooth crossfade interpolation (`TrackSample.EvaluateFloatParameter`/`EvaluateBoolParameter`/`EvaluateEnumParameter`).
  - Auto-generated slider/SpinBox, toggle, and dropdown controls in `NodeInspectorPanel` (with 1-click Reset), custom parameter badges on `GraphNode`s in `AnimationGraphController`, and runtime `ArrayMesh` blendshape + procedural posture/intensity application in `CompiledTrackPlayer`.
  - Populated creator-defined `parameters` (`posture`, `head_turn`, `pose_intensity`, `torso_lean`, `enthusiastic`) in the CC0 starter humanoid pack (`assets/builtin-packs/starter-humanoid/manifest.json` & `tools/generate_starter_pack.py`).
- **Transition Ghost / Onion-Skin Preview** (`TransitionGhostController`):
  - Renders translucent **Amber** (outgoing exit pose) and **Cyan** (incoming entry pose) 3D ghost rigs at the active crossfade or selected node's outgoing transition seam, updating live while tuning neutral points and blends (`Ghosts (G)` transport toggle & `G` shortcut).
- Interactive visual **Animation Compatibility Map** & smart-bridge tag controls:
  - Pan/zoomable directed group graph canvas inside `CompatibilityMapPanel` (`Split` / `Graph` / `List` views) highlighting direct compatibility and live auto-bridged routes, with click-to-filter and double-click-to-spawn/chain.
  - `RequiredTags`, `ExcludedTags`, `AllowStanceOnlyEdges`, and `BlendSecondsOverride` link controls in `NodeInspectorPanel`, backed by value-based `SmartBridgeConfig` equality and `UpdateLinkCommand.TryMerge` coalescing.
- Added `CustomParametersTests` xUnit suite (46/46 total tests passing).

## [0.3.0] - 2026-12-03

### Added
- Engine-agnostic `SceneProject` and multi-track `Timeline` domain in `ModularRender.Core.Timeline`:
  - `SceneVec2`, `SceneVec3`, `SceneColor`, `SceneTransform`, `KeyframeInterpolation`, and `FramingRuleOfThirds` primitives.
  - Multi-character `CharacterTrack` referencing per-character `SceneFlowGraph`s with `StartOffsetSeconds`, `LoopTrack`, `EnableRootMotion`, `InitialTransform` (`Position`, `YawDegrees`, `Scale`), costume `TintColor`, `Visible`, and `Muted` settings.
  - `CameraTrack` & `CameraShot` supporting hard cuts, manual keyframed interpolation (`Hold`, `Linear`, `SmoothStep`), and `DirectorAssistSolver` smart camera presets (*Establishing Wide*, *Medium Tracking*, *Over-the-Shoulder*, *Close-Up Portrait*, *Hero Orbit*) targeting character `Head`/`Chest` bones with perspective Rule-of-Thirds composition (`Center`, `LeftThird`, `RightThird`) and scrub-invariant causal follow damping.
  - `LookbookPresetCatalog` & `EnvironmentTrack` defining 5 built-in 1-click "Lookbook" Studio Presets across Lightweight/Stylized (*Anime Cel + Ink Outlines*, *Clay Mannequin*) and Real-Time PBR (*Soft Studio PBR*, *Golden Hour Rim*, *High-Contrast Noir*) tiers, plus timed `EnvironmentCue` cuts and smooth blends.
  - `AudioTrack` & `AudioTrackClip` metadata with trim offsets, linear fade-in/fade-out envelopes, mute/solo track isolation, and optional target character routing for future lip-sync.
  - Reversible `TimelineCommands` with `IEditCommand.TryMerge` coalescing sharing a unified `CommandHistory` with `SceneFlowGraph` edits, `SceneProject` JSON round-trip serialization, and deterministic `TimelineCompiler` + `CompiledTimeline.Evaluate(t)`.
- Phase 2 — Step 2.1 interactive Sequencer & Viewport systems in `ModularRender.App`:
  - `TimelineSequencerPanel` & `SequencerInspectorPanel` replacing the Phase 1 compiled preview strip with a zoomable custom-drawn multi-track sequencer, ruler playhead scrubbing, direct block drag/resize manipulation, node-graph focus synchronization, and context-sensitive track/clip editing.
  - `CharacterStageController` managing multiple simultaneous 3D humanoid rigs in the viewport and extracting live posed world-space `Head` and `Chest` bone anchors for Director Assist cameras.
  - `LookbookViewportController` applying instant runtime Lightweight/Stylized (Toon cel + inverted-hull ink outlines, matte Clay Mannequin) ↔ Real-Time PBR (3-point studio lighting, Filmic tonemapping, glow/SSAO, camera DOF) Lookbook switching with 1-click top-bar buttons.
  - Seamless Timeline Director Camera ↔ Free Viewport Orbit handoff (`C` shortcut or right-mouse drag in viewport) on `OrbitCameraRig`.
- Comprehensive xUnit test suite `TimelineAndProjectTests` (41/41 total tests passing) and CI headless smoke check for `Timeline compiled:`.

### Changed
- Upgraded `AnimationGraphController` to accept a shared `CommandHistory` and `BindGraph(..., clearHistory: false)` so switching between multiple characters preserves unified project-wide Undo/Redo history.
- Added `ManageRootTransformInternally` to `CompiledTrackPlayer` so multi-character timeline evaluation drives world-space character placement cleanly without resetting root nodes to origin.

## [0.2.1] - 2026-12-03

### Added
- Pack-scoped multi-pack asset resolver (`IPackAssetResolver` & `MultiPackAssetResolver`) supporting simultaneous loose pack directories and `.mranim`/`.mrpack` ZIP archives with lazy extraction caching and path-traversal protection.
- Pure-C# rest-pose delta retargeting math (`HumanoidRetargetMath`) handling arbitrary bone rest-pose orientations, world-space X-plane mirroring, and proportional hip-height scaling, wired into `GltfHumanoidRigAdapter`.
- Optional `root_velocity_mps` field on `ModularAnimation` and `CompiledSegment` (with `PackId` propagation) replacing hardcoded root-motion speed heuristics, populated in the CC0 starter humanoid pack.
- `UNREACHABLE_NODE` compiler warning diagnostic for disconnected orphan nodes in `SceneFlowGraph`.
- Command coalescing (`IEditCommand.TryMerge`) on `CommandHistory`, `UpdateNodeParametersCommand`, and `MoveNodeCommand` so consecutive UI nudges collapse into single Undo/Redo steps.
- Expanded unit test coverage (`HardeningAndRetargetingTests`, 34/34 tests passing).

### Changed
- `SceneGraphCompiler` now clamps incoming crossfade durations against the previous segment's remaining unblended tail (`prevSegment.EndTime - lastCrossfadeEndTime`), guaranteeing disjoint, non-overlapping crossfade windows.
- `CompiledTrackPlayer` pre-binds retargeted clips to skeleton bone indices and reuses fixed scratch buffers for zero per-frame heap allocations during multi-character playback and scrubbing.
- `AnimationGraphController` now updates existing `GraphNode` controls in-place instead of rebuilding every node on parameter edits and eliminates duplicate UI refreshes between `TrackCompiled` and `SelectionChanged`.
- `SceneFlowGraph.UpdateLink` now rejects duplicate `(FromNodeId, ToNodeId)` endpoint collisions.
- `IClipMetadataProvider` and `GltfClipMetadataProvider` now support pack-scoped clip duration resolution via `IPackAssetResolver`.
- Updated Phase 2–3 roadmap and specifications (`.memory-bank/`) to plan 1-click "Lookbook" Studio Presets, "Director Assist" Smart Camera Presets, Headless CLI `--render` mode, Transition Ghost / Onion-Skin Preview, Automated Pose Continuity Scoring, Prop Interaction Anchors, and Audio-Driven Auto Lip-Sync.

## [0.2.0] - 2026-12-02

### Added
- Phase 1 interactive Godot 4 workspace & Node Graph MVP in `ModularRender.App`:
  - `AnimationGraphController` synchronizing `SceneFlowGraph` and `CommandHistory` with Godot `GraphEdit` (node spawning, connecting/reconnecting, disconnecting, deleting, dragging with Undo/Redo, live auto-bridge indicators, and `ExpandBridgeCommand`).
  - `CompatibilityMapPanel` for browsing loaded animations by group, inspecting direct compatibility and shortest-path bridge previews from the selected node, and spawning or chaining animations in one click.
  - `NodeInspectorPanel` exposing built-in per-node parameters (`speed`, `loop_count`/`duration_seconds`, `neutral_point_override`, `blend_seconds_override`, `mirror`, `motion_mode_override`) and outgoing smart-bridge settings (`ShortestPath`/`RandomBridge`, `max_hops`, `seed` reroll, soft override, and "Expand Bridge into Nodes").
  - `OrbitCameraRig` (right/middle-drag orbit, Shift+drag pan, scroll zoom, `F` reset), live playback transport bar (Play/Pause/`Space`, Restart, Loop, deterministic scrubbing slider, active segment & crossfade readout), deterministic root-motion preview displacement, `CommandOrControl+Z/Y` Undo/Redo shortcuts, and interactive Compiled Track Preview dock.
- Phase 1 glTF 2.0 humanoid rigging & CC0 starter pack (29/29 unit tests passing + headless Godot 4.7 smoke test verified):
  - Engine-agnostic `HumanoidBone`, `RigBoneMapping`, and `HumanoidBoneMap` (supporting Godot `SkeletonProfileHumanoid`, Mixamo, and Rigify bone naming plus left/right mirroring) in `ModularRender.Core.Abstractions`.
  - Godot 4 runtime rigging layer in `ModularRender.App.Rigging`: `GltfHumanoidRigAdapter` (`glTF 2.0 + SkeletonProfileHumanoid` + `BoneMap` loading & clip retargeting/mirroring), `GltfClipMetadataProvider` (`IClipMetadataProvider` fallback), `CompiledTrackPlayer` (deterministic explicit-time `Skeleton3D` pose blending), and cross-platform `BuiltinPackLocator`.
  - Reproducible CC0 1.0 starter humanoid mannequin (`humanoid_mannequin.glb`, 20 canonical humanoid bones) and 7-animation modular starter pack (`assets/builtin-packs/starter-humanoid/`, generated by `tools/generate_starter_pack.py`), wired into `MainWorkspace.cs` for live auto-bridged preview playback.
- Phase 1 `ModularRender.Core` animation engine & unit tests (26/26 passing):
  - Unified `.mranim`/`.mrpack` pack manifest (`AnimationPackManifest`), ZIP/directory bundle loader & writer with path-traversal protection (`AnimationPackLoader`), and pack/group/tag catalog (`AnimationLibrary`).
  - Global `CompatibilityGraph` indexing shared groups (with stance-mismatch warnings), `parent_groups`, `entry_stance`/`exit_stance`, dedicated bridge animation detection, and group-level compatibility map summaries.
  - Simple-path `AutoConnector` supporting Dijkstra shortest-path and deterministic seeded `RandomBridge` modes with `max_hops` bounds, tag filters, and cycle/meandering prevention.
  - Command-driven Undo/Redo subsystem (`IEditCommand`, `CompositeCommand`, `CommandHistory`) and serializable `SceneFlowGraph` with built-in per-node parameters (`speed`, `loop_count`, `duration_seconds`, `neutral_point_override`, `blend_seconds_override`, `mirror`, `motion_mode_override`) and atomic `ExpandBridgeCommand`.
  - Deterministic `TransitionResolver` and `SceneGraphCompiler` producing `CompiledTrack` timelines (intra-group neutral-point phase alignment, cross-group `enter`/`exit`/reversed-`enter` playback, live auto-bridging, soft overrides, blend clamping, diagnostics, and explicit-time `Evaluate(t)` sampling).
- `PackId`, `LocalId`, pack-qualified `Id`, `DisplayName`, `Tags`, and structural `Validate()` checks on `ModularAnimation`, plus hybrid clip duration metadata (`AnimationClipRef.DurationSeconds` + `IClipMetadataProvider`) with expanded unit test coverage.
- Audio input/codec and `VideoPixelFormat` (`Rgba8`/`RgbaHalf`) options on `VideoExportSettings`.
- Cross-platform repository hygiene files (`.gitattributes`, `.editorconfig`) and centralized C# analyzer/build settings in `Directory.Build.props`.
- Default `WorldEnvironment` (procedural sky + ambient lighting), `own_world_3d`, directional shadows, and reference studio floor in `MainWorkspace.tscn`.
- GitHub Actions CI workflow (`.github/workflows/ci.yml`) building `ModularRender.sln` and running unit tests on Linux & Windows, plus a cached Linux headless Godot 4.7.2 `.NET` smoke test.

### Changed
- Disabled `ImplicitUsings` in `Directory.Build.props` and added explicit `using` directives across all C# source and test files.
- Expanded project specifications and roadmap (`.memory-bank/`) to include built-in & creator-defined animation parameters, global Animation Compatibility Graph, shortest-path & seeded Random Bridge Auto-Connector (simple-path cycle prevention, configurable `max_hops` node parameter defaulting to `3`, and "Expand into Nodes"), command-based Undo/Redo starting in Phase 1, instant runtime Stylized ↔ PBR preset switching (OpenGL Compatibility low priority), unified ZIP `.mranim`/`.mrpack` bundles, hybrid `.mrender` project packaging, Phase 3–4 Contact IK height adjustments, model-defined + software-simulated hair physics, and a low-priority backlog item for deterministic object deformation.
- Added Godot `.NET` local NuGet source setup note to `README.md`.
- Documented staged macOS support plan in `.memory-bank/roadmap.md` and `.memory-bank/systemPatterns.md` (macOS-friendly cross-platform habits in Phases 1–2, experimental `macos-latest` CI & unsigned `arm64` build in Phase 3, full support in Phase 4).

## [0.1.0] - 2026-12-02

### Added
- Project memory bank (`.memory-bank/`) and workspace agent rules (`AGENTS.md`) capturing specifications, modular animation design, system architecture, and phased roadmap.
- Dual-licensing documentation: GPL-3.0 for source code (`LICENSE`, with user-output clarification in `README.md`) and CC0 1.0 Universal for built-in assets (`ASSETS_LICENSE.md`).
- Pure-C# domain library (`src/ModularRender.Core`) with initial modular animation schema (`ModularAnimation`, `AnimationClipRef`, `MotionMode`) and core abstractions (`ICharacterRigAdapter`, `IVideoEncoder`).
- xUnit test project (`src/ModularRender.Core.Tests`) with initial schema and JSON round-trip unit tests.
- Godot 4.7 `.NET` workspace shell (`src/ModularRender.App`) featuring a split 3D Viewport, `GraphEdit` Node Graph, and Timeline dock layout.
- Solution file (`ModularRender.sln`), `.gitignore`, and placeholder directories for native C++ GDExtensions (`src/native/`), built-in CC0 packs (`assets/builtin-packs/`), and documentation (`docs/`).
