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
  - *Initial*: Real-time interactive playback/preview; rendered video (`MP4`, `WebM`, `MKV`) and image sequences (`PNG`, `EXR`).
  - *Future*: Exportable 3D scenes/animations (`glTF`, `USD`, `FBX`) for external 3D software.
- **Extensibility**: Local import of custom characters (`.glb`/`.gltf`/`.fbx`/`.vrm`/`.pmx`/`.pmd`), custom props & sceneries, MMD `.vpd`/`.vmd` motions, recursive folder imports, and portable `.mranim`/`.mrpack` animation packs (with an in-app Pack Creator & Validator) is implemented; a community marketplace/repository is in the future backlog.
- **Target Platforms**:
  - **Primary**: Linux and Windows (`x86_64`).
  - **Secondary**: macOS (`universal`/`arm64` CI and ad-hoc-signed `.app` builds active since `v0.10.0`; paid Apple Developer ID/notarization and Windows CA certs are not planned — releases ship with `SHA256SUMS.txt`, optional GPG signatures, and GitHub build provenance attestations).
- **License & Business Model**: Open source, no monetization planned.
  - **Code**: **GPL-3.0** (with explicit exception that user-created scenes and rendered outputs are not bound by GPL).
  - **Built-in Assets**: **CC0 1.0 (Public Domain)** so users face zero attribution or copyleft friction in their renders/projects.

## Status
**Phase 3 Complete (`v0.18.1`)** — Full Node Graph + Timeline Hybrid studio with:
- Multi-layer `BodyPartMask` compositing & Audio-Driven Auto Lip-Sync (`v0.7.0`),
- Prop Interaction Anchors, analytical Contact IK & Multi-Character Sync Locks (`v0.8.0`–`v0.8.2`),
- Expanded CC0 Built-in Library, Asset Browser with live 3D previews, Automated Pose Continuity Scoring & Pack Creator/Validator (`v0.9.0`–`v0.9.2`),
- 30-bone finger/toe retargeting, user-defined `body_types`, Blender-style viewport `G`/`R` transforms, and `.glb`/`.gltf` Scenery Import (`v0.9.3`),
- Full VRM 0.x/1.0 & native pure-C# MMD (`.pmx`/`.pmd`) support, deterministic SpringBone hair/cloth physics with `BakedBonePoseCache`, macOS CI & universal builds, Project Files dock, persistent imported character library, mesh-part visibility & timed Part/Physics Cues (`v0.10.0`–`v0.11.0`), and
- Pure-C# deterministic XPBD Articulated Ragdoll physics with floor/prop/scenery collisions & SpringBone layering (`v0.12.0`), and
- Detached `Timeline Properties` dock, software-wide Settings & standalone config directories, async GPU hardware video export, native `.fbx` & custom props, Blender-style `G`/`R`/`S` full 3D transforms & instantaneous `SceneTransformCue`s, MMD `.vpd`/`.vmd` motions, dry-run folder import preview, and fallback-free `en` + `pt-BR` localization (`v0.12.1`–`v0.15.2`).

**Next up: Phase 4** — Steps 4.0 (Workspace UI Modularization), 4.1 (Character-to-Character Contact Physics), and 4.7 (Release Checksums, GPG Signing & Build Provenance) are complete; remaining milestones: Step 4.2 Soft-Tissue / Flesh Physics (breasts, glutes & body jiggle), Step 4.3 Custom Shaders (`.gdshader`), Step 4.4 3D Scene & Animation Export (`glTF`/`USD`/`FBX`), Step 4.5 Offline Photorealistic Render Bridge (headless Blender Cycles), and Step 4.6 Liquid Simulation Support.
