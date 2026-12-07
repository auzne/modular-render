# Technology Context

## Confirmed Decisions
- **Core Engine**: **Godot 4 (.NET build)** — standalone cross-platform desktop app targeting Linux & Windows first, macOS secondary.
- **Languages**:
  - **C# (.NET 8+)**: Primary language for application logic, UI/editor, Node Graph, Timeline, modular animation graph solver, and engine-agnostic serialization (enables standalone unit testing of core domain libraries). Built with `<ImplicitUsings>disable</ImplicitUsings>` and explicit `using` directives (`System.*` sorted first).
  - **C++ (GDExtension)**: Native/performance-critical modules (e.g., FFmpeg video/EXR export pipeline, heavy math/retargeting if needed, future offline path-tracing bridge).
  - *Note*: Avoid GDScript.
- **Licensing**:
  - **Code**: **GPL-3.0** with an explicit user-output exception (user-created scenes, projects, and rendered outputs belong solely to the user).
  - **Built-in Assets (Models & Modular Animations)**: **CC0 1.0 (Public Domain)** (`ASSETS_LICENSE.md`).
- **Scene Authoring UX**: **Node Graph + Timeline Hybrid** inside a Visual Studio–style retractable/movable dock shell (`WorkspaceDockHost`) with a startup Project Launcher, dedicated Diagnostics & Notifications docks, structured JSON localization (`Resources/Locales/en.json` embedded + external `locales/*.json`), and theme compatibility (`WorkspaceThemeManager`, Dark Studio default).
- **3D Asset & Rigging Standard**:
  - **Current**: **glTF 2.0 (`.glb`/`.gltf`) + Full VRM 0.x & 1.0 (`.vrm` metadata, authoritative humanoid map, expressions, MToon, `VRMC_springBone`/`secondaryAnimation`) + Native Pure-C# MMD (`.pmx` 2.0/2.1 & `.pmd` 1.0 runtime loader with zero external tools) + Godot `SkeletonProfileHumanoid`** behind `CompositeCharacterRigAdapter` / `ICharacterRigAdapter` (supporting 30-bone fingers, toes, Mixamo, Blender Rigify, VRM, Japanese/English MMD bone names, deterministic Verlet SpringBone & XPBD Articulated Ragdoll `BakedBonePoseCache` with floor/prop/scenery collisions, extra-bone rest-pose retargeting, `.mrender` sibling texture bundling, and `CharacterImportDialog`).
- **Rendering Strategy (3 Versatile Modes)**:
  - **Lightweight / Stylized Mode**: Toon, low-poly, and anime/VRM-friendly NPR shaders & low-overhead lighting presets switchable **instantly at runtime** inside Godot 4 Forward+ (Vulkan). *(Optional OpenGL Compatibility backend toggle via `--rendering-method` is low priority compared to Vulkan runtime presets.)*
  - **Real-Time PBR Mode**: Game-engine quality real-time viewport preview and fast video/sequence export (Godot 4 Forward+ Vulkan PBR, switchable live with Stylized presets).
  - **Offline Photorealistic Mode (Future)**: Engine-agnostic scene format designed to support an optional offline path-tracing bridge (e.g., headless Blender Cycles or C++ path-tracer) for cinematic renders.
- **Target Outputs & Export Pipeline**:
  - **Initial**:
    - Real-time interactive playback/preview.
    - Deterministic image sequences (`PNG`, `EXR`) via Godot 4 native `Image.SavePng()` / `Image.SaveExr()`.
    - Deterministic video (`MP4`, `WebM`, `MKV`) via an **`IVideoEncoder`** abstraction backed initially by **FFmpeg CLI raw-frame piping (`stdin`)** (no temp images on disk), with the option to add a C++ `libav` GDExtension backend later if needed.
  - **Future**: Exportable 3D scenes & animations (`glTF` / `USD` / `FBX`) for external 3D software.

## Local Dev Environment (EndeavourOS / Arch-based)
- **Installed & Verified**:
  - `godot-mono`: `4.7.2.stable.mono.arch_linux` (`/usr/bin/godot-mono`, bundled `Godot.NET.Sdk 4.7.2`)
  - `dotnet`: `.NET SDK 10.0.114` (`net10.0` runtime & targeting pack)
  - `g++`: `GCC 16.2.1`
  - `make`, `scons`, `cmake`
  - `ffmpeg`: `n9.1`
  - `git`: `2.56.1`
