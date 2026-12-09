# System Architecture & Patterns

## Architectural Principles
1. **Engine-Agnostic Core Domain**: Keep the modular animation schema, transition graph compiler/validator, timeline model, and project serializer in a **pure C# library** (`ModularRender.Core`) with zero Godot dependencies.
   - Enables fast automated unit testing (`dotnet test`).
   - Makes future features (headless Blender Cycles render bridge, `glTF`/`USD` export, CLI batch rendering) straightforward without rewriting domain logic.
2. **Swappable Character/Rig Layer**: Abstract character loading and skeletal retargeting behind `ICharacterRigAdapter` / `CompositeCharacterRigAdapter`.
   - Implemented adapters: **`GltfHumanoidRigAdapter`** (glTF 2.0 + VRM 0.x/1.0 metadata, expressions, MToon & SpringBone + `SkeletonProfileHumanoid` 30-bone fingers/toes + A/T-pose limb alignment) and **`MmdCharacterRigAdapter`** (native pure-C# PMX 2.0/2.1 & PMD 1.0 parser, D-bone inheritance, vertex/material morphs, and rigid-body/joint SpringBone mapping), cleanly decoupled from the animation graph and timeline systems.
3. **Pack-Based Content Architecture**: Built-in animations and characters use the exact same package manifest structure as user-imported assets and future community marketplace packs.
4. **Deterministic Playback & Export**: Timeline evaluation and physics baking (`SpringBoneSolver`, `RagdollSolver` -> `BakedBonePoseCache`) are driven by explicit time (`t` in seconds / fixed frame index) rather than frame-rate-dependent delta accumulation, ensuring reproducible scrubbing, real-time preview, and frame-accurate offline video/image-sequence rendering.
5. **Command-Driven Editing (Undo/Redo from Day 1)**: Model all `SceneFlowGraph` and `Timeline` mutations as reversible commands in `ModularRender.Core` so Undo/Redo is rock-solid across the entire application.
6. **Cross-Platform Delivery**: Consistently uses `Path.Combine`/`user://`, Godot's `CommandOrControl` shortcuts, native OS file pickers, `.app/Contents/Resources` asset discovery, and PATH/Homebrew/user-configured `ffmpeg` discovery across Linux, Windows, and experimental macOS (`universal`/`arm64`) CI & alpha builds.

## Repository Structure

```text
modular-render/
├── LICENSE                         # GPL-3.0 (code) + user-output clarification
├── ASSETS_LICENSE.md               # CC0 1.0 (Public Domain) for built-in 3D models & animations
├── AGENTS.md                       # Project memory & workflow rules
├── memory-bank/                    # Persistent project context
├── src/
│   ├── ModularRender.Core/         # Pure C# (.NET 10): animation schema, graph solver, physics (SpringBone/Ragdoll), rigging parsers (VRM/MMD), IK/steering, lip-sync, packaging, export, localization
│   ├── ModularRender.Core.Tests/   # xUnit tests (129 tests covering transitions, layering, IK, pose continuity, VRM/MMD/.vpd/.vmd, TransformCues, SpringBone, Ragdoll, directory scanning, packaging, export, localization)
│   ├── ModularRender.App/          # Godot 4 (.NET) project: viewport, retractable dock UI, launcher, Asset Browser, Files dock, Node Graph, Timeline, JSON locales
│   └── native/                     # C++ GDExtension modules (future native encoders / liquid solvers / offline render bridges)
├── assets/
│   ├── builtin-packs/              # Built-in CC0 character models & modular animation packs (starter-humanoid, studio-expressive)
│   └── examples/                   # Data-driven portable example scenes (starter_demo.mrender)
└── docs/                           # User & creator documentation (pack format, export & packaging guide)
```

## Core Subsystems

### 1. Animation Compatibility Graph, Auto-Connector & Compiler (`ModularRender.Core`)
- **Animation Compatibility Graph**: Automatically indexes every loaded pack's `group_id`, `parent_groups`, and `entry_stance`/`exit_stance` into a directed transition map.
- **Smart Auto-Connector**: Resolves incompatible links in a character's Scene Flow Graph using BFS/Dijkstra shortest-path search or a **seeded Random Bridge** (default live smart bridge searching simple paths only, with reroll, tag constraints, a user-configurable **`max_hops` parameter defaulting to `3`**, deterministic seed for scrubbing/export, and an **"Expand into Nodes"** action). Stance/state routing stays separate from 3D spatial orientation alignment.
- **Graph Compiler**: Takes a character's **Scene Flow Graph** (nodes, built-in/custom parameters like `speed`/`mirror`/neutral-point overrides, motion paths, resolved bridges) and compiles it into a deterministic **Compiled Animation Track** (resolved sequence of `enter`, `main`, `exit`, and crossfade segments with exact timestamps) for the Timeline.
- **Deterministic Physics, IK, Lip-Sync & Analysis (`ModularRender.Core`)**:
  - **Secondary Motion & Ragdoll (`SpringBoneSolver`, `RagdollSolver`, `BakedBonePoseCache`, `ScenePropColliderExtractor`)**: Pure-C# fixed-timestep Verlet SpringBone hair/cloth solver and XPBD articulated humanoid ragdoll solver sharing a zero-allocation `BakedBonePoseCache` (with SpringBone layered automatically on top of ragdoll poses).
  - **Interactions & IK (`PropSteeringSolver`, `ContactIkSolver`, `PoseContinuityEvaluator`)**: Deterministic prop approach/exit steering, seated hips + analytical 2-bone limb Contact IK, multi-character sync locks, and automated pose-continuity quality scoring.
  - **Audio Lip-Sync & Asset Inventory (`WavLipSyncAnalyzer`, `RhubarbLipSyncParser`, `ProjectFileInventory`, `UserCharacterLibrary`, `UserPropLibrary`, `UserPackLibrary`, `UserMotionLibrary`, `AssetDirectoryScanner`)**: Pure-C# viseme/envelope lip-sync, project-wide file inventory (with grouped MMD textures), recursive folder asset discovery, and persistent user asset libraries with Rename and Locate/Relink.
- **Unified Portable Packaging**:
  - **`.mranim` / `.mrpack`**: Unified ZIP archive (`manifest.json` + `.glb` clips + optional thumbnail) where `.mranim` is a single-animation `.mrpack`.
  - **`.mrender` Project File**: ZIP container (`project.json` + assets) that references built-in packs by ID + version while embedding custom imported assets (including MMD referenced sibling textures, sceneries, and Rhubarb lip-sync JSON) by default, with an optional **"Save Self-Contained (Bundle All Assets)"** export mode.
- **Structured JSON Localization (`ModularRender.Core.Localization`)**: Hierarchical UTF-8 JSON locale catalogs (`LocalizationCatalog` & `LocalizationRegistry`) embedded as `.NET` resources (`Resources/Locales/en.json`) with runtime discovery of external community catalogs (`locales/*.json` and `user://locales/*.json`).

### 2. Retractable Workspace Shell, Node Graph & Timeline Hybrid (`ModularRender.App`)
- **Startup Project Launcher (`ProjectLauncherOverlay` & `RecentProjectsStore`)**: Opens on desktop launch (bypassed in `--headless` and CLI `--render` modes) for creating empty projects, opening the Starter Demo, opening `.mrender` archives, and reopening recent projects (`user://recent_projects.json`).
- **Visual Studio–Style Retractable & Movable Dock Shell (`WorkspaceDockHost`)**: Wraps the central 3D Viewport with Left, Right, and Bottom tool-window zones, click-to-open persistent resizable flyout drawers, remembered pin state (`WasPinned`), drag-and-drop edge drop guides, 1-click dock menus, rail tab badge counters, and JSON layout persistence (`user://workspace_layout.json`).
- **Theme Compatibility (`WorkspaceThemeManager`)**: Centralized `WorkspaceThemePalette` + Godot `Theme` builder shipping with **Dark Studio** and extensible for future themes.
- **Scene Flow Graph Panel** (Godot `GraphEdit`/`GraphNode`): Per-character visual authoring of modular animation chains, per-node parameters, smart bridges (with expand/reroll), and transition overrides.
- **Animation Compatibility Map / Spawner (`CompatibilityMapPanel`)**: Visual pan/zoomable directed group graph with an **Expand** mode turning groups into framed containers holding constrained-draggable animation sub-nodes, paired with a filterable spawner list.
- **Asset Browser, Project Files, Pack Creator & Character Import (`AssetBrowserPanel`, `ProjectFilesDockPanel`, `PackCreatorDialog`, `CharacterImportDialog`)**: Retractable Asset Browser dock with isolated `OwnWorld3D` live 3D turntable previews and persistent imported characters; Project Files dock indexing every project asset (grouping MMD sibling textures under each character); in-app `.mrpack`/`.mranim` Pack Creator & Validator; and Character Import dialog supporting `.glb`/`.gltf`/`.vrm`/`.pmx`/`.pmd` with native OS file pickers.
- **Timeline Panel (`TimelineSequencerPanel`)**: Multi-track sequencer with mouse start-offset dragging, vertical wheel / `Shift + Scroll` horizontal scrolling, `F2` rename, `Delete`, and right-click context menus synchronizing:
  - Character tracks (single-layer compact rows and multi-layer ordered `CharacterTimelineLayer` stacks with `Timeline 0` highest priority, `^`/`v` reorder, mute/remove, `BODY_PART_CONFLICT` stripes, per-layer Scene Flow Graph switching, compact **Parts/Physics** `CharacterStateCue` sub-rows, and draggable/resizable **Ragdoll** `CharacterRagdollSpan` sub-rows)
  - Actor Sync Locks (`MultiCharacterSyncGroup`), Interactive Props (`SceneProp`), and Imported Sceneries (`SceneScenery`)
  - Camera tracks (cuts, smooth paths, FOV/DOF keyframes, and **"Director Assist" Smart Camera Presets** auto-targeting live character `Head`/`Chest` bones — including ragdolled poses)
  - Lighting & Environment tracks (sun angle, 1-click **"Lookbook" Studio Presets**, stylized vs. PBR look)
  - Audio tracks (dialogue, music, SFX, plus deterministic **Audio-Driven Auto Lip-Sync** via WAV amplitude/viseme envelope analysis and Rhubarb Lip Sync JSON cue import)
- **Diagnostics & Notifications Docks (`DiagnosticsDockPanel` & `NotificationsDockPanel`)**: Dedicated bottom tool windows for live compiler/runtime Errors/Warnings/Info (with click-to-jump node focus) and timestamped activity/job history (with 1-click **Open Folder** on exports).
- **3D Viewport**: Interactive orbit camera, left-click selection with editor-only `SelectionHighlightController`, Blender-style modal `G` Move / `R` Rotate transforms (`ViewportTransformController`), live PBR/stylized Lookbook preview, toggleable **Transition Ghost / Onion-Skin Preview** (`O`), **Prop Interaction Anchors** (`PropStageController`), imported **Blender Scenery** (`SceneryStageController`), **Contact IK**, and deterministic baked **SpringBone Hair/Cloth** & **XPBD Ragdoll** (`CharacterStageController`).

### 3. Rendering & Export Pipeline (3 Modes)
- **Instant Runtime Preset Switching (Vulkan Forward+)**: Switch live between **Lightweight / Stylized Mode** (built-in toon/cel, flat/low-poly, outline shaders, low-overhead lighting) and **Real-Time PBR Mode** (full PBR lighting, GI, reflections, post-processing) via 1-click **"Lookbook" Studio Presets** without restarting the app. *(Optional `--rendering-method gl_compatibility` OpenGL fallback is low priority.)*
- **Deterministic Frame Capture & Headless CLI Render Mode**: Steps the compiled timeline frame-by-frame at target FPS (e.g., 24/30/60) either interactively or via `--render <scene.mrender>` headless CLI mode in Lightweight/Stylized or Real-Time PBR mode, rendering into:
  - Image sequences: `PNG` (8/16-bit) and `EXR` (HDR linear) natively via Godot 4 (`Image.SavePng()` / `Image.SaveExr()`).
  - Video containers: `MP4` (H.264/H.265), `WebM` (VP9/AV1), `MKV` via an `IVideoEncoder` abstraction backed initially by **FFmpeg CLI raw-frame piping (`stdin`)** (optionally extensible with a C++ `libav` GDExtension backend later).
- **Offline Photorealistic Path-Tracing Mode (Future)**: Exports the engine-agnostic scene + baked skeletal animation frames to headless **Blender Cycles** (or native C++ path-tracer) for cinematic photorealistic renders.
