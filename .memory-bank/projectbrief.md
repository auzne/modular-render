# Project Brief: modular-render

## Vision
An open-source 3D rendering and scene-creation software featuring built-in modular animations and character models, allowing users to build full 3D scenes without scripting via a **Node Graph + Timeline Hybrid** workflow (linking modular animations visually like Unreal Engine while coordinating characters, cameras, lights, and audio on a timeline).

## Core Requirements
- **No-code scene authoring**: Node Graph for chaining modular animations & transitions + Timeline for multi-character, camera, lighting, and audio choreography.
- **Built-in & imported assets**: Ships with CC0 built-in modular animations and character models, and supports importing custom **glTF 2.0 (`.glb`/`.gltf`)**, **Autodesk FBX (`.fbx`)**, **VRM 0.x & 1.0 (`.vrm`)**, and native pure-C# **MMD (`.pmx`/`.pmd` models + `.vpd`/`.vmd` poses & motions)** plus **custom props & sceneries** behind `CompositeCharacterRigAdapter` / `ICharacterRigAdapter`.
- **Versatile rendering (3 tiers)**:
  - **Lightweight / Stylized 3D**: Toon, low-poly, anime/VRM-friendly shading that runs fast even on modest hardware.
  - **Real-Time 3D (PBR)**: Game-engine quality fast viewport preview and quick video/image export in Godot 4.
  - **Offline Photorealistic Path-Tracing**: Engine-agnostic scene architecture supporting optional cinematic path-tracing (e.g., external headless Blender Cycles bridge or C++ path-tracer).
- **Target outputs**:
  - Real-time interactive playback/preview; deterministic video (`MP4`, `WebM`, `MKV`) and image sequences (`PNG`, `EXR`) via Godot 4 (Stylized / PBR) or headless **Blender Cycles** (Offline Path-Tracing).
  - Exportable 3D scenes & baked animations (`glTF 2.0`, `OpenUSD`, `Binary FBX 7.4`, plus `*.mrscene.json` sidecars) for Blender, Unreal Engine, Unity, and external 3D pipelines.
- **Extensibility**: Local import of custom characters (`.glb`/`.gltf`/`.fbx`/`.vrm`/`.pmx`/`.pmd`), custom props & sceneries, MMD `.vpd`/`.vmd` motions, recursive folder imports, and portable `.mranim`/`.mrpack` animation packs (with an in-app Pack Creator & Validator) is implemented; a community marketplace/repository is in the future backlog.
- **Target Platforms**:
  - **Primary**: Linux and Windows (`x86_64`).
  - **Secondary**: macOS Apple Silicon (`arm64` CI and ad-hoc-signed `.app` builds; paid Apple Developer ID/notarization and Windows CA certs are not planned — releases ship with `SHA256SUMS.txt`, optional GPG signatures, and GitHub build provenance attestations).
- **License & Business Model**: Open source, no monetization planned.
  - **Code**: **GPL-3.0** (with explicit exception that user-created scenes and rendered outputs are not bound by GPL).
  - **Built-in Assets**: **CC0 1.0 (Public Domain)** so users face zero attribution or copyleft friction in their renders/projects.

## Status
**Phases 0–5 Complete (`v1.3.0`)** — Full **Node Graph + Timeline Hybrid** 3D animation & rendering studio ready for stable `v1.0.0`:
- Multi-layer `BodyPartMask` compositing, Audio-Driven Auto Lip-Sync, Prop Interaction Anchors, analytical Contact IK & Multi-Character Sync Locks (`v0.7.0`–`v0.8.2`),
- Expanded sculpted CC0 Built-In Library (4 characters + 19 biomechanically grounded animations + standalone 4-character `assets/examples/starter_demo.mrender`), Asset Browser with live 3D previews, Automated Pose Continuity Scoring, Pack Creator/Validator, 30-bone finger/toe retargeting, user-defined `body_types`, Blender-style `G`/`R`/`S` full 3D viewport transforms, instantaneous `SceneTransformCue`s, dry-run recursive folder import, and `.glb`/`.gltf`/`.fbx` Custom Props & Scenery (`v0.9.0`–`v0.15.2`),
- Full VRM 0.x/1.0 & native pure-C# MMD (`.pmx`/`.pmd` + `.vpd`/`.vmd`) support, deterministic SpringBone hair/cloth physics, XPBD Articulated Ragdoll, coupled multi-character Contact Physics (Step 4.1), Soft-Tissue / Flesh Physics with boneless shader/blendshape fallback (Step 4.2), Custom Shaders `.gdshader` (Step 4.3), 3D Scene & Animation Export `glTF`/`USD`/`FBX` (Step 4.4), Offline Photorealistic Render Bridge via headless Blender Cycles (Step 4.5), Deterministic Liquid Surfaces & Mantaflow/Alembic Liquid Caches (Step 4.6), and Release Checksums / GPG Signing / Build Provenance (Step 4.7),
- Vertical Scene Flow Graph (`SceneFlowGraphEdit`) with **Animation Inheritance** (`inherits_from` + `clip_overrides`, Step 5.1), **Deterministic Object Deformation** (`Couch`/`Bed`/`Cushion`/custom props with glTF/USD/FBX/Cycles parity, Step 5.2), IntelliJ New UI / Blender-inspired visual polish with procedural SVG icons + built-in **Dark Studio** & **Light Studio** themes + Chrome-style integrated window controls + searchable/resizable Settings + **Fullscreen Scene Viewer** (`F11`/`H`) (Step 5.3), and decoupled demo + sculpted CC0 content & animation polish (Step 5.4).

**Next up — Phase 6 & Post-1.0 Backlog**: Priority-ordered **Phase 6** (Auto-Save & Crash Recovery, Audio Waveforms & Beat Markers, Facial Expression/Look-At Track, 3D Viewport Path Splines, Placeable Custom Lights & HDRI Skyboxes, Clip Trimmer & Visual Bone Remapper, Batch Render Queue, Scene Prefabs, `.cube` LUTs & Post-FX Curves, Customizable Shortcuts & Command Palette, Deterministic VFX Props, and BVH/Webcam Mocap Import) plus the long-term backlog are tracked in [.memory-bank/roadmap.md](roadmap.md).
