# System Architecture & Patterns

## Architectural Principles
1. **Engine-Agnostic Core (`ModularRender.Core`)**: All schemas, graph/timeline compilers, deterministic physics/IK/VFX solvers, rigging/motion parsers, packaging, exporters, settings, and localization live in pure C# (zero Godot references) for fast `dotnet test` coverage and headless/external bridge reuse.
2. **Swappable Character/Rig Layer**: `CompositeCharacterRigAdapter` / `ICharacterRigAdapter` abstracts `GltfHumanoidRigAdapter` (glTF 2.0, FBX, VRM 0.x/1.0, `.vpd`/`.vmd`, `.bvh`), `MmdCharacterRigAdapter` (native `.pmx`/`.pmd` with D-bones, morphs, rigid-body SpringBones), and `ColladaCharacterRigAdapter` (native `.dae` with `<skin>`, `<morph>`, and static props/scenery) away from graph/timeline logic.
3. **Deterministic Explicit-Time Evaluation**: Timeline playback, physics baking (`BakedBonePoseCache`), particle VFX (`ParticleVfxEvaluator`), liquid surfaces, object deformation, expressions, and path splines evaluate cleanly from explicit time `t` / frame index—guaranteeing identical forward/backward scrubbing, viewport preview, Godot renders, 3D exports, and Cycles renders.
4. **Command-Driven Undo/Redo**: All `SceneFlowGraph` and `Timeline` mutations go through reversible `ICommand` implementations in `CommandHistory`.
5. **Unified Pack & Project Containers**: Built-in CC0 packs and user-imported assets share the same `.mrpack`/`.mranim` manifest structure; `.mrender` archives reference built-in packs by ID+version and embed custom assets by default (with an optional Self-Contained mode).
6. **Cross-Platform Delivery**: Standalone `AppPaths` (`~/.config/modular-render` + `~/.local/share/modular-render` on Linux; `%APPDATA%\modular-render` on Windows; `~/Library/Application Support/modular-render` on macOS), native OS file dialogs, PATH/Homebrew/configured tool probing (`ffmpeg`, `blender`, `python3`), and chained `CI -> CD` GitHub Actions workflows.

## Repository Layout
```text
modular-render/
├── LICENSE / ASSETS_LICENSE.md   # GPL-3.0 (code + user-output exception) & CC0 1.0 (assets)
├── AGENTS.md / .memory-bank/     # Agent rules & concise architecture/roadmap memory
├── Directory.Build.props         # Shared version & C# build settings
├── src/
│   ├── ModularRender.Core/       # Pure C# (.NET 11) domain library (zero Godot refs)
│   ├── ModularRender.Core.Tests/ # xUnit suite (domain, parsers, solvers, packaging, MCP, locale parity)
│   ├── ModularRender.App/        # Godot 4 (.NET) desktop app & Resources/Locales/{en,pt-BR}.json
│   ├── ModularRender.Mcp/        # Zero-dependency MCP JSON-RPC 2.0 stdio server & JSON CLI (modular-render-mcp)
│   └── native/                   # C++20 GDExtension library (3D SPH liquid solver & optional libav encoder)
├── assets/
│   ├── builtin-packs/            # CC0 starter-humanoid & studio-expressive packs
│   └── examples/                 # Portable demo archive (starter_demo.mrender)
├── tools/                        # bump_version.py & CC0 asset/demo generators
└── docs/                         # Pack format, export & packaging guides
```

## Core Subsystems (`src/ModularRender.Core/`)
- **Animations & Graph (`Animations/`, `Graph/`, `Timeline/`)**: `ModularAnimation`, `AnimationInheritanceResolver`, `AnimationLibrary`, `CompatibilityGraph`, `AutoConnector` (shortest-path & seeded simple-path Random Bridge), `SceneFlowGraph`, `SceneGraphCompiler`, `TimelineCompiler`, `CompiledTimeline`, `DirectorAssistSolver`, `PathSplineEvaluator`, `FacialExpressionEvaluator`, `EyeLookAtSolver`, `SceneLightEvaluator`, `PostFxCurveEvaluator`, `ParticleVfxEvaluator`, `TransformCueEvaluator`, `PropSteeringSolver`, `ContactIkSolver`, `PoseContinuityEvaluator`, `ClipAnalysisSolver`, and `CommandHistory` commands.
- **Physics (`Physics/`)**: Fixed-timestep deterministic solvers sharing `BakedBonePoseCache`—`SpringBoneSolver` (Verlet hair/cloth), `RagdollSolver` (XPBD articulated humanoid), `MultiCharacterContactSolver` (coupled multi-character Bump/ActiveRecoil/Knockdown), `SoftTissueSolver` & `SoftTissueRigDiscovery` (sub-stepped oscillator + boneless fallback), `ObjectDeformationSolver` & `ObjectDeformationShaderGenerator`, `LiquidShaderGenerator`, `SphLiquidSolverClient` (native C++ WCSPH + managed C# fallback), `BlenderAlembicBridge`, and `ScenePropColliderExtractor`.
- **Rigging & Mocap (`Rigging/`, `Abstractions/`)**: `HumanoidBoneMap`, `HumanoidRetargetMath`, `BoneRemapperAnalyzer`, `VrmMetadataParser`, `MmdBinaryParser`, `MmdMotionParser` (`.vpd`/`.vmd`), `ColladaParser` (`.dae`), `BvhMotionParser` & `BvhMotionWriter` (`.bvh`), `WebcamPoseSolver` (`OneEuroFilter3`, `.mrpose.json` → `.bvh`), and `WebcamMocapBridge` (optional Python/OpenCV/MediaPipe webcam/video capture).
- **Audio, Shaders & Color (`Audio/`, `Shaders/`, `Color/`)**: `WavLipSyncAnalyzer`, `RhubarbLipSyncParser`, `AudioWaveformExtractor` (PCM buckets + beat/onset detection), `GdShaderUniformParser`, `BuiltInCustomShaderTemplates`, `CubeLutParser`, `BuiltInLutCatalog`.
- **Packaging, Libraries, Marketplace, Plugins & Settings (`Packs/`, `Packaging/`, `Marketplace/`, `Prefabs/`, `Plugins/`, `Settings/`, `Localization/`)**: `AnimationPackLoader`, `ProjectPackager`, `ProjectFileInventory`, `AutoSaveManager`, `AssetDirectoryScanner`, `User*Library` stores, `MarketplaceModels`/`MarketplaceFeedStore`/`MarketplaceInstalledStore`/`MarketplaceArchiveValidator`/`MarketplaceCatalogClient` (multi-feed SHA-256 verified community asset discovery & install), `ScenePrefabDocument`/`BuiltInScenePrefabs`/`ScenePrefabApplier`, `PluginModels`/`IModularRenderPlugin`/`PluginTrustStore`/`PluginCatalogManager`/`PluginHostRuntime` (opt-in SHA-256 trusted C# `AssemblyLoadContext` & declarative JSON plugins), `AppSettings`/`AppPaths`, `WorkspaceThemeModels`/`UserThemeLibrary` (built-in Dark/Light/High-Contrast + external `*.mrtheme.json`), `ShortcutCatalog`/`KeyboardShortcutMap`, `CommandPaletteMatcher`, `LocalizationCatalog`/`LocalizationRegistry`.
- **Export, Native Interop & Render Bridges (`Export/`, `Native/`)**: `NativeModuleRuntime` (`modular_render_native` C ABI bridge), `LibavNativeVideoEncoder` (optional in-process C++ `libav` encoder), `RenderExportSettings`, `FfmpegCliVideoEncoder`, `FfmpegHardwareEncoders`, `AsyncFrameExportQueue<T>`, `UsdSceneWriter`, `FbxBinarySceneWriter`, `SceneExportSidecarWriter`, `BlenderCliExporter`, `BlenderCyclesBridge`, `BatchRenderQueuePlanner`, and CLI argument parsers.

## App Workspace Architecture (`src/ModularRender.App/scripts/`)
- **Modular Partial Classes**:
  - `MainWorkspace.cs` + `Workspace/{Initialization,ProjectAndPlayback,AssetLibraries,FolderImport,CommandPalette}.cs`
  - `UI/TimelineSequencerPanel.cs` + `UI/Timeline/{Headers,Actions,ContextMenus,CanvasInput,CanvasDraw}.cs`
  - `UI/SequencerInspectorPanel.cs` + `UI/Inspector/{Character,CharacterCues,WorldObjects,MediaTracks,Expressions,PathSplines,Lights,PostFx,Particles,Plugins}.cs`
  - `UI/AppSettingsOverlay.cs` + `UI/AppSettingsOverlay.{Shortcuts,Plugins,Community}.cs`
- **Shell, Theme, Plugins & Overlays (`UI/`, `Plugins/`)**: `WorkspaceDockHost` (retractable/movable Left/Right/Bottom docks + dynamic plugin dock register/unregister + `F11`/`H` Fullscreen Scene Viewer), `WindowChromeController`, `WorkspaceThemeManager` (`Dark Studio`/`Light Studio`/`High Contrast` + user `*.mrtheme.json` live switch & preview), `ThemeEditorDialog`, `PluginManagerService`/`PluginDeclarativePanelView`/`PluginToolWindow`/`IGodotPluginUiProvider`/`PluginTrustReviewDialog` & `WorkspaceIcons`, `CommunityMarketplaceDialog`, `CommandPaletteOverlay` (`Ctrl+Shift+P`), `ProjectLauncherOverlay` (with Crash Recovery), `SceneFlowGraphEdit` (vertical top-to-bottom canvas), `CompatibilityMapPanel`, `AssetBrowserPanel` (Characters, Animations, Props, VFX, Prefabs with live 3D previews), `DiagnosticsDockPanel`, `NotificationsDockPanel`, `ProjectFilesDockPanel`, plus workflow modals (`CharacterImportDialog`, `BoneRemapperDialog`, `MotionImportDialog`, `WebcamMocapDialog`, `PackCreatorDialog`, `SaveScenePrefabDialog`, `ExportRenderDialog`, `BatchRenderQueueDialog`, `Export3DSceneDialog`, `FolderImportResultsDialog`).
- **3D Stage & Rendering (`Viewport/`, `Rigging/`, `Export/`)**: `CharacterStageController`, `CompiledTrackPlayer`, `PropStageController`, `ParticleVfxStageNode`, `SceneryStageController`, `LightStageController`, `LookbookViewportController`, `PostFxViewportController`, `CustomShaderStageController`, `PathSplineViewportController`, `SelectionHighlightController`, `ViewportTransformController` (`G`/`R`/`S`), `OrbitCameraRig`, `TransitionGhostController`, `DeterministicSceneRenderer`, `Scene3DExporter`, `OfflineCyclesRenderer`, `BatchRenderQueueRunner`.
