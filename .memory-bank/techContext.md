# Technology Context

## Confirmed Decisions
- **Core Engine**: **Godot 4 (.NET build)** — standalone cross-platform desktop app targeting Linux (`x86_64`), Windows (`x86_64`), and macOS (`arm64`) builds.
- **Languages**:
  - **C# (`.NET 10`)**: Primary language for application logic, UI/editor, Node Graph, Timeline, modular animation graph solver, deterministic physics (`SpringBoneSolver` & `RagdollSolver`), and engine-agnostic serialization (enables fast standalone xUnit testing of core domain libraries). Built with `<ImplicitUsings>disable</ImplicitUsings>` and explicit `using` directives (`System.*` sorted first).
  - **C++ (GDExtension)**: Native/performance-critical modules (e.g., future native video/EXR encoders, heavy liquid particle solvers, or offline path-tracing bridges).
  - *Note*: Avoid GDScript.
- **Licensing**:
  - **Code**: **GPL-3.0** with an explicit user-output exception (user-created scenes, projects, and rendered outputs belong solely to the user).
  - **Built-in Assets (Models & Modular Animations)**: **CC0 1.0 (Public Domain)** (`ASSETS_LICENSE.md`).
- **Scene Authoring UX**: **Vertical Node Graph (`SceneFlowGraphEdit`) + Timeline Hybrid** inside a Visual Studio–style retractable/movable dock shell (`WorkspaceDockHost`) with Chrome-style integrated window controls (`WindowChromeController`), non-destructive **Fullscreen Scene Viewer** (`F11`/`H`), a detached Right-docked **`Timeline Properties`** inspector (`SequencerInspectorPanel`), startup Project Launcher, searchable/resizable software-wide **Settings** overlay (`AppSettingsOverlay` backed by `AppPaths` standalone config directories), **Asset Browser** (with live 3D turntable previews & persistent `UserCharacterLibrary`/`UserPropLibrary`/`UserPackLibrary`/`UserMotionLibrary` supporting Rename & missing-asset **Locate...**), dry-run **Folder Import Preview** (`FolderImportResultsDialog`), **Project Files Dock** (`ProjectFilesDockPanel`), dedicated **Diagnostics** & **Notifications** docks, **Pack Creator & Validator** (`PackCreatorDialog`), **Character Import** (`CharacterImportDialog`), native OS file pickers, Blender-style `G`/`R`/`S` full 3D viewport transforms with instantaneous `SceneTransformCue`s, playback edit locking, fallback-free structured JSON localization (`Resources/Locales/en.json` & `pt-BR.json` embedded + external `locales/*.json` with language-change restart prompt), and IntelliJ New UI / Blender-inspired theme system (`WorkspaceThemeManager` + `WorkspaceIcons`) with built-in **Dark Studio** (default) and **Light Studio** palettes and live zero-restart switching persisted in `AppSettings.ThemeId`.
- **3D Asset & Rigging Standard**:
  - **Current**: **glTF 2.0 (`.glb`/`.gltf`) + Native Autodesk FBX (`.fbx` via Godot `FbxDocument`/`ufbx`) + Full VRM 0.x & 1.0 (`.vrm` metadata, authoritative humanoid map, expressions, MToon, `VRMC_springBone`/`secondaryAnimation`) + Native Pure-C# MMD (`.pmx` 2.0/2.1 & `.pmd` 1.0 models plus `.vpd` poses & `.vmd` motions with zero external tools) + Godot `SkeletonProfileHumanoid`** behind `CompositeCharacterRigAdapter` / `ICharacterRigAdapter` (supporting 30-bone fingers/toes, Mixamo, Blender Rigify, VRM, Japanese/English MMD bone names, PMX D-bone inheritance, semantic A/T-pose bind alignment, deterministic Verlet SpringBone & XPBD Articulated Ragdoll `BakedBonePoseCache` with floor/prop/scenery collisions and SpringBone-on-Ragdoll layering, timed `CharacterStateCue` mesh/physics toggles, extra-bone rest-pose retargeting, custom `.glb`/`.gltf`/`.fbx` props & sceneries, `.mrender` sibling texture bundling, and `CharacterImportDialog`).
- **Rendering Strategy (3 Versatile Modes)**:
  - **Lightweight / Stylized Mode**: Toon, low-poly, and anime/VRM-friendly NPR shaders & low-overhead lighting presets switchable **instantly at runtime** inside Godot 4 Forward+ (Vulkan), with an optional **OpenGL (`gl_compatibility`)** backend toggle persisted in Settings (`override.cfg`) + 1-click restart.
  - **Real-Time PBR Mode**: Game-engine quality real-time viewport preview and fast video/sequence export (Godot 4 Forward+ Vulkan PBR, switchable live with Stylized presets).
  - **Offline Photorealistic Mode (Step 4.5)**: External path-tracing bridge (`BlenderCyclesBridge` + `OfflineCyclesRenderer`) driving headless **Blender Cycles** from Step 4.4's baked `.glb` + `*.mrscene.json` sidecar (with GPU auto-probing, OIDN/OptiX denoising, AgX color management, optional `.blend` copy, and FFmpeg video assembly) via both the Export dialog and CLI `--render --engine cycles`.
- **Target Outputs & Export Pipeline**:
  - **Current**:
    - Real-time interactive playback/preview.
    - Deterministic image sequences (`PNG`, `EXR`) saved in parallel via `AsyncFrameExportQueue<T>` and Godot 4 native `Image.SavePng()` / `Image.SaveExr()`.
    - Deterministic video (`MP4`, `WebM`, `MKV`) via `IVideoEncoder` backed by **FFmpeg CLI raw-frame piping (`stdin`)** over `AsyncFrameExportQueue<T>` with cached 1-frame probed **GPU Hardware Encoders** (**NVENC**, **VA-API**, **AMF**, **QSV**, **VideoToolbox**) + CLI `--render`, `--encoder`, and `--sync-export` flags (extensible with a C++ `libav` GDExtension backend later).
    - Deterministic 3D scene & animation export (`glTF 2.0` `.glb`/`.gltf` via Godot `GltfDocument`, pure-C# OpenUSD `.usda`/`.usdz`, pure-C# Binary FBX 7.4 `.fbx`, optional headless Blender CLI conversion, and `*.mrscene.json` Step 4.5 sidecars) via `Export 3D Scene...` dialog and CLI `--export-3d`.
    - Offline photorealistic path-tracing via headless **Blender Cycles** (`BlenderCyclesBridge`, `OfflineCyclesRenderer`, `ExportRenderDialog` engine selector, `File -> Offline Photorealistic Render (Blender Cycles)...`, and CLI `--render --engine cycles`).
    - Deterministic liquid simulation support (`ScenePropKind.LiquidSurface` Gerstner/character-ripple water/lava props + `ScenePropKind.LiquidCache` Mantaflow `.glb` frame sequences & Alembic `.abc` caches with Blender CLI preview baking and native Cycles water/Alembic rendering).
  - **Post-1.0 Backlog**: Phases 0–5 are complete for `v1.0.0` (including Step 5.1 Animation Inheritance, Step 5.2 Deterministic Object Deformation, Step 5.3 UI Improvements & Built-In Light Theme, and Step 5.4 Sculpted CC0 Characters / Animation Polish / Standalone Demo Showcase). Future post-1.0 extensions (AI Toolkit / MCP Server, High-Contrast & custom JSON theme editors, optional native C++ GDExtension `src/native/` SPH/FLIP particle solver, Creator Docs / Wiki, Community Pack Repository, Community Translations) live in `.memory-bank/roadmap.md`.

## Local Dev Environment (EndeavourOS / Arch-based)
- **Installed & Verified**:
  - `godot-mono`: `4.8.stable.mono.arch_linux` (`/usr/bin/godot-mono`, bundled `Godot.NET.Sdk 4.8.0`)
  - `dotnet`: `.NET SDK 10.0.114` (`net10.0` runtime & targeting pack)
  - `g++`: `GCC 16.2.1`
  - `make`, `scons`, `cmake`
  - `ffmpeg`: `n9.1`
  - `git`: `2.56.1`
