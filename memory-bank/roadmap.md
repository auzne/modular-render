# Phased Development Roadmap

## Phase 0: Foundation & Toolchain Setup *(Completed)*
- [x] Install & verify local toolchain (**Godot 4.7.2 .NET**, **`.NET SDK 10.0.114`**, `g++`, `scons`, `cmake`, `ffmpeg`).
- [x] Add `ASSETS_LICENSE.md` (**CC0 1.0**) and user-output license clarification in `README.md`.
- [x] Scaffold repository structure (`ModularRender.sln`, `ModularRender.Core`, `ModularRender.Core.Tests`, `ModularRender.App`, `src/native/`, `assets/builtin-packs/`, `docs/`).
- [x] Verify full solution build, unit tests, and Godot 4.7 `.NET` headless startup.
- [ ] *(Optional)* Set up CI workflow (Linux & Windows build/test) when remote repository is ready.

## Phase 1: Core Modular Animation Engine & Node Graph MVP
- Implement `ModularRender.Core` data structures (`ModularAnimation`, `AnimationPack`, `AnimationGraph`, `TransitionResolver`, `CompiledTrack`) with comprehensive unit tests.
- Implement `ICharacterRigAdapter` using **glTF 2.0 + Godot `SkeletonProfileHumanoid`** with a minimal test humanoid + 3–4 sample modular animations (e.g., `idle`, `walk`, `run`, `sit`).
- Build the Godot 4 **3D Viewport + Node Graph Editor** (`GraphEdit`):
  - Drag/drop modular animations, connect nodes, validate `group_id`/`parent_groups`/stances.
  - Per-node overrides for neutral point, loop count/duration, blend time, and motion mode (`root_motion` vs. `in_place` on path).
  - Live real-time playback of compiled modular chains.

## Phase 2: Timeline Hybrid, Scene Staging & Video/Image Export
- Build the **Timeline Sequencer** synchronized with compiled Node Graphs:
  - Multi-character tracks, Camera track (cuts & paths), Lighting/Environment presets (**Lightweight/Stylized** toon/low-poly mode + **Real-Time PBR** mode), and Audio track.
- Save/Load engine-agnostic project files (`.mrender`).
- Implement **Deterministic Renderer & Export**:
  - `PNG` and `EXR` image sequence export.
  - `MP4`, `WebM`, and `MKV` video export via `IVideoEncoder` (FFmpeg CLI raw-frame piping).
- Package first alpha builds for **Linux and Windows**.

## Phase 3: Layering, Usability & Built-In Content Library
- Add **Upper-Body & Facial Animation Layering** (e.g., waving, talking, head look-at while walking).
- Build a curated library of built-in CC0 modular animation packs & character models.
- Add Undo/Redo history, asset browser with live previews, and creator tools to author/validate new modular animation packs inside the app.
- Re-evaluate **VRM** adoption/support based on real-world rigging and facial animation needs.

## Phase 4: Extensibility, Offline Rendering & Ecosystem
- Local import wizard for custom user characters (`glTF`/`VRM`) and animation packs (`.mrpack`).
- **Offline Photorealistic Render Bridge** (e.g., headless Blender Cycles integration using exported scene/animation data).
- **3D Scene & Animation Export** (`glTF`, `USD`, `FBX`) for Blender, Unreal, Unity, etc.
- Community marketplace/repository integration (pack discovery, versioning, checksum verification) and macOS builds.
