# Project Brief: modular-render

## Vision
An open-source 3D rendering and scene-creation software featuring built-in modular animations and character models, allowing users to build full 3D scenes without scripting via a **Node Graph + Timeline Hybrid** workflow (linking modular animations visually like Unreal Engine while coordinating characters, cameras, lights, and audio on a timeline).

## Core Requirements
- **No-code scene authoring**: Node Graph for chaining modular animations & transitions + Timeline for multi-character, camera, lighting, and audio choreography.
- **Built-in assets**: Ships with built-in modular animations and character models using **glTF 2.0 + `SkeletonProfileHumanoid`** (with an abstraction allowing a future move/addition of **VRM** if beneficial).
- **Versatile rendering (3 tiers)**:
  - **Lightweight / Stylized 3D**: Toon, low-poly, anime/VRM-friendly shading that runs fast even on modest hardware.
  - **Real-Time 3D (PBR)**: Game-engine quality fast viewport preview and quick video/image export in Godot 4.
  - **Offline Photorealistic Path-Tracing**: Engine-agnostic scene architecture supporting optional cinematic path-tracing (e.g., external headless Blender Cycles bridge or C++ path-tracer).
- **Target outputs**:
  - *Initial*: Real-time interactive playback/preview; rendered video (`MP4`, `WebM`, `MKV`) and image sequences (`PNG`, `EXR`).
  - *Future*: Exportable 3D scenes/animations (`glTF`, `USD`, `FBX`) for external 3D software.
- **Extensibility (Future)**: Support importing custom models/animations and a community marketplace/repository.
- **Target Platforms**:
  - **Primary**: Linux and Windows.
  - **Secondary (Nice-to-have)**: macOS (not an initial priority).
- **License & Business Model**: Open source, no monetization planned.
  - **Code**: **GPL-3.0** (with explicit exception that user-created scenes and rendered outputs are not bound by GPL).
  - **Built-in Assets**: **CC0 1.0 (Public Domain)** so users face zero attribution or copyleft friction in their renders/projects.

## Status
**Phase 2 Complete (`v0.6.3` — Alpha Ready)** — Delivered the engine-agnostic `SceneProject` & multi-track `Timeline` engine, interactive multi-character Timeline Sequencer UI, `Head`/`Chest`-targeted "Director Assist" camera presets, instant Stylized ↔ Real-Time PBR "Lookbook" Studio Presets, Creator-Defined Animation Parameters (`float`/`bool`/`enum`), 3D Transition Ghost / Onion-Skin Preview, expandable visual Animation Compatibility Map, portable `.mrender` ZIP project save/load + drag-and-drop `.mranim`/`.mrpack` import/export, deterministic `PNG`/`EXR` & FFmpeg `MP4`/`WebM`/`MKV` export (up to 4K/60fps + Headless CLI `--render`), Visual Studio–style retractable/movable dock panels (including dedicated Diagnostics & Notifications docks), startup Project Launcher, structured JSON localization & Dark Studio theme core, and Linux/Windows Alpha builds. Ready to begin **Phase 3** (Affected Body Parts, Multiple Character Timelines, Layering, Auto Lip-Sync, Contact IK & Multi-Character Sync).
