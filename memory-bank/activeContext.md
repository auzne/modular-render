# Active Context

## Current Stage
**Phase 1 Complete (`v0.2.0`)** — Delivered the complete Phase 1 Core Modular Animation Engine & Node Graph MVP: pure-C# `ModularRender.Core` animation engine (pack manifest/loader, `CompatibilityGraph`, simple-path `AutoConnector`, Undo/Redo `SceneFlowGraph`, `TransitionResolver`, `SceneGraphCompiler`, `CompiledTrack`), glTF 2.0 + `SkeletonProfileHumanoid` rigging & reproducible CC0 starter humanoid pack (`assets/builtin-packs/starter-humanoid/`), and the interactive Godot 4 workspace (`GraphEdit` + `AnimationGraphController`, `CompatibilityMapPanel` spawner, `NodeInspectorPanel` with per-node parameters & "Expand Bridge into Nodes", `OrbitCameraRig`, live playback/scrubbing transport, and Compiled Track Preview). Full solution builds with 0 warnings/errors, 29/29 xUnit tests pass, and `godot-mono` headless smoke test verified `v0.2.0` startup, 20/20 humanoid bone mapping, and live auto-bridged compilation. Ready to begin **Phase 2**.

## Completed Specifications
- **Engine & Languages**: Godot 4 (.NET) with **C#** primary + **C++ (GDExtension)** for native/heavy modules (no GDScript).
- **Licensing**: Dual license — **GPL-3.0** for code (with user-output exception) + **CC0 1.0 (Public Domain)** for built-in assets (`ASSETS_LICENSE.md`).
- **UX**: Node Graph + Timeline Hybrid.
- **Rigging**: Start with glTF 2.0 + `SkeletonProfileHumanoid` behind `ICharacterRigAdapter`, abstracted so VRM can be adopted/added later.
- **Rendering Modes**: 3 tiers — **Lightweight / Stylized** (toon, low-poly, anime/VRM-friendly on modest GPUs), **Real-Time PBR** (Godot Forward+), and **Offline Photorealistic Path-Tracing** (future bridge).
- **Export Pipeline**: Godot 4 native `PNG`/`EXR` image sequences + `IVideoEncoder` backed initially by **FFmpeg CLI raw-frame piping (`stdin`)** for `MP4`/`WebM`/`MKV` (extensible to a C++ `libav` backend later).
- **Modular Animation System**:
  - `enter` / `exit` transition clip naming (empty `exit` reverses `enter`).
  - Multiple normalized `neutral_points` + optional short crossfade blend, with per-node user override.
  - Cross-group compatibility via both `parent_groups` and optional `entry_stance` / `exit_stance` tags.
  - Per-node parameters: built-in (`speed`, `loop_count`/duration, `neutral_point_override`, `blend_seconds`, `mirror`) in Phase 1; creator-defined typed parameters in Phase 2/3.
  - Global **Animation Compatibility Graph** (visual browser/spawner) + **Auto-Connector** (shortest-path in Phase 1; default live **seeded Random Bridge** with optional **"Expand into Nodes"** in Phase 2).
  - Unified ZIP packaging: `.mranim`/`.mrpack` animation bundles and `.mrender` project files (references built-in packs by default + optional "Save Self-Contained / Bundle All").
  - Phase 1: Full-body clips with Root Motion + In-Place-on-Path; Phase 3–4: Upper-body/facial layering, optional Contact IK (height adjustments), and model-defined + software-simulated hair physics (SpringBone).
  - Identity & groups: pack-qualified unique IDs (`<pack_id>/<group_id>:<animation_id>`) with **shared global groups** across packs (with stance-mismatch warnings).
  - Clip durations: hybrid cached `duration_seconds` in `AnimationClipRef` + `IClipMetadataProvider` runtime `.glb` fallback.
  - Backlog / Low-priority: Object deformation (couches/beds via deterministic contact-zone blendshapes/shaders + character weight).

## Immediate Next Steps (Phase 2)
1. Build the **Multi-Track Timeline Sequencer** synchronized with compiled Scene Flow Graphs (multi-character tracks, Camera track with cuts/paths, Lighting & Environment presets with instant runtime Lightweight/Stylized ↔ Real-Time PBR switching, and Audio track) sharing `CommandHistory` Undo/Redo.
2. Add **Creator-Defined Animation Parameters** (`float`/`bool`/`enum` schema + auto-generated UI controls) and upgrade the visual **Animation Compatibility Map** into a full interactive graph view.
3. Implement portable **`.mrender`** ZIP project save/load (referencing built-in packs by ID+version while embedding custom assets by default, plus "Save Self-Contained / Bundle All") and drag-and-drop **`.mranim`/`.mrpack`** import/export.
4. Implement **Deterministic Renderer & Export** (`PNG`/`EXR` image sequences + `IVideoEncoder` FFmpeg CLI raw-frame piping for `MP4`/`WebM`/`MKV`) and package first Linux/Windows alpha builds.
