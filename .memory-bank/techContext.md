# Technology Context

## Core Stack & Conventions
- **Engine**: **Godot 4 (.NET)** (`Godot.NET.Sdk 4.8.0`) — standalone cross-platform desktop app (`x86_64` Linux/Windows, `arm64` macOS).
- **Languages**:
  - **C# (`.NET 11`)**: Primary language across `ModularRender.Core` (pure C#, zero Godot dependencies, fast xUnit testing) and `ModularRender.App`. Uses `<ImplicitUsings>disable</ImplicitUsings>`, `<Nullable>enable</Nullable>`, and explicit sorted `using` directives (`System.*` first).
  - **C++20 (GDExtension)** (`src/native/`): CMake-built `modular_render_native` GDExtension using Godot 4.8's C GDExtension ABI (`gdextension_interface.h`) for the deterministic 3D WCSPH liquid solver and optional in-process `libav` video encoder (with automatic C# / FFmpeg CLI fallback).
  - **Avoid GDScript.**
- **Localization**: Embedded UTF-8 JSON catalogs (`src/ModularRender.App/Resources/Locales/en.json` and `pt-BR.json`) + external `locales/*.json` discovery. Fallback-free (`Loc.T`/`Loc.Format` return `string.Empty` on missing keys); `LocalizationCatalogTests` enforces 100% `en` ↔ `pt-BR` key and placeholder parity.

## Supported Formats & Standards
- **Characters & Rigs**: glTF 2.0 (`.glb`/`.gltf`), native Autodesk FBX (`.fbx` via Godot `FbxDocument`/`ufbx`), VRM 0.x & 1.0 (`.vrm` with expressions, MToon, SpringBone), native pure-C# MMD (`.pmx` 2.0/2.1, `.pmd` 1.0), and native pure-C# COLLADA 1.4.1 (`.dae` with `<skin>` rigs, `<morph>` blendshapes, `Z_UP`/`X_UP` conversion, and static props/scenery), mapped to Godot `SkeletonProfileHumanoid` (53 bones incl. 30-bone fingers/toes + per-character override map).
- **Motions & Poses**: glTF/FBX clips, pure-C# MMD (`.vmd`/`.vpd`), pure-C# BioVision Hierarchy (`.bvh` — CMU, Bandai Namco, SFU, Mixamo, Blender), and 3D pose JSON (`.mrpose.json`) + optional Python/OpenCV/MediaPipe live webcam/video bridge.
- **Project & Content Packaging**: `.mrender` (ZIP project archive), `.mrpack`/`.mranim` (ZIP animation/character packs), `.mrplugin` (ZIP user plugin archive + `plugin.json` manifest with SHA-256 opt-in trust pinning), `.mrprefab.json` (scene/shot/pose prefabs), `.mrbatch.json` (batch render queues), `.mrbackup.json` (auto-save recovery snapshots), `.cube` (1D/3D LUTs), `.hdr`/`.exr` (HDRI skyboxes), `.gdshader` (custom shaders), `.abc`/`.glb` sequences (baked liquid caches).

## Rendering & Export Backends
- **Real-Time / Stylized**: Godot 4 Forward+ (Vulkan, default) with optional OpenGL Compatibility (`gl_compatibility` via `override.cfg` + restart); instant runtime switching across Stylized and PBR Lookbook presets.
- **Video & Image Export**: Parallel `PNG`/`EXR` via Godot `Image` + `AsyncFrameExportQueue<T>`; `MP4`/`WebM`/`MKV` via `IVideoEncoder` supporting direct in-process C++ `libav` (`LibavNativeVideoEncoder` for software video exports when linked) and **FFmpeg CLI** piping (`FfmpegCliVideoEncoder`) with 1-frame probed GPU hardware encoders (`NVENC`, `VA-API`, `AMF`, `QSV`, `VideoToolbox`) + software fallback.
- **3D Scene Export**: Native `.glb`/`.gltf` (`GltfDocument`), pure-C# OpenUSD `.usda`/`.usdz`, pure-C# Binary FBX 7.4, optional headless Blender CLI conversion, and `*.mrscene.json` sidecar manifests.
- **Offline Path-Tracing**: Headless **Blender Cycles** bridge (`BlenderCyclesBridge` + `OfflineCyclesRenderer`) consuming exported `.glb` + `*.mrscene.json` with GPU auto-probing (OptiX/CUDA/HIP/oneAPI/Metal + CPU fallback), OIDN/OptiX denoising, AgX/Filmic color management, and FFmpeg video assembly.
- **Headless CLI & AI Automation**: `--render` (including `--frame-range <start>:<end>` chunking and `--no-vsync` CI flag), `--render --engine cycles`, `--render-batch`, `--export-3d`, plus `modular-render-mcp` (`src/ModularRender.Mcp/`) providing a zero-dependency MCP JSON-RPC 2.0 `stdio` server and scriptable JSON CLI (incl. `check_project_health`, `auto_direct_cameras`, and `compare-image` golden-frame regression checks) built on `ModularRender.Core`.

## Verified Dev Toolchain
- `godot-mono` `4.8` (`Godot.NET.Sdk 4.8.0`), `.NET SDK 11.0.x`, `g++`, `make`/`scons`/`cmake`/`ctest`, `ffmpeg`, `python3`, `git`.
- *(Note: Remote cloud dev VMs may lack `godot-mono`; verify compilation via `dotnet build ModularRender.sln`, C# unit tests via `dotnet test`, embedded Blender scripts via `./tools/lint_python.py`, and native C++20 ABI tests via `ctest --test-dir src/native/build --output-on-failure`.)*

## Compatibility & Migration Policy (v1.0.0+)
- Backward compatibility is maintained for `.mrender` projects, `.mrpack`/`.mranim` packs, settings, and CLI contracts within the same MAJOR version; MAJOR bumps may break it (confirm with the user first).
- When a MAJOR release breaks file compatibility, always propose a migration process for users: versioned schema detection, an automatic or one-click migrator (in-app and CLI), a backup of the original file before converting, a migration report of changes/warnings, and migration notes in `CHANGELOG.md`/docs. Present the migration design to the user for confirmation before implementing.
