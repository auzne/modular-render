# Active Context

## Current Stage
**Phase 1 In Progress (Core Engine Complete)** — Implemented the full engine-agnostic `ModularRender.Core` animation engine: unified `.mranim`/`.mrpack` pack manifest & ZIP/directory loader (`AnimationPackManifest`, `AnimationPackLoader`, `AnimationLibrary`), global `CompatibilityGraph` (shared groups, `parent_groups`, stance rules, bridge detection, group summary edges), simple-path `AutoConnector` (Dijkstra shortest-path + deterministic seeded `RandomBridge` with `max_hops` & tag filters), command-driven Undo/Redo `SceneFlowGraph` (`CommandHistory`, `CompositeCommand`, node/link/parameter/move commands, atomic `ExpandBridgeCommand`, JSON persistence), and deterministic `TransitionResolver` + `SceneGraphCompiler` -> `CompiledTrack` with explicit-time `Evaluate(t)`. Full `ModularRender.sln` builds with 0 warnings/errors and 26/26 xUnit tests pass.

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

## Immediate Next Steps (Phase 1)
1. ~~Implement `ModularRender.Core` animation graph & compiler (unified `.mranim`/`.mrpack` manifest & loader, `CompatibilityGraph`, command-based Undo/Redo-ready `SceneFlowGraph`, `TransitionResolver`, shortest-path `AutoConnector` over simple paths, built-in per-node parameters, and `CompiledTrack`) with comprehensive unit tests.~~ *(Done — 26/26 unit tests passing)*
2. Implement `ICharacterRigAdapter` (`glTF 2.0 + SkeletonProfileHumanoid`) and create/add a minimal CC0 test humanoid + sample modular animations.
3. Build the interactive Scene Flow Graph (`GraphEdit`) with Undo/Redo, initial Animation Compatibility Map spawner, and live 3D viewport playback inside `ModularRender.App`.
