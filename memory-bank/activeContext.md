# Active Context

## Current Stage
**Phase 1 In Progress (Core Engine + glTF Humanoid Rigging & Starter Pack Complete)** — Completed `ModularRender.Core` animation engine (pack loader, `CompatibilityGraph`, `AutoConnector`, Undo/Redo `SceneFlowGraph`, `TransitionResolver`, `SceneGraphCompiler`, `CompiledTrack`) and the glTF 2.0 + `SkeletonProfileHumanoid` rigging stack (`HumanoidBoneMap`, `GltfHumanoidRigAdapter`, `GltfClipMetadataProvider`, `CompiledTrackPlayer`, `BuiltinPackLocator`) along with a reproducible CC0 starter humanoid mannequin and 7-animation modular starter pack (`assets/builtin-packs/starter-humanoid/`). Full solution builds with 0 warnings/errors, 29/29 xUnit tests pass, and `godot-mono` headless smoke test verified 20/20 `SkeletonProfileHumanoid` bone mapping and live deterministic `CompiledTrackPlayer` pose playback. Ready for the final Phase 1 step: interactive Scene Flow Graph (`GraphEdit`) UI, Undo/Redo wiring, and Compatibility Map spawner in `ModularRender.App`.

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
2. ~~Implement `ICharacterRigAdapter` (`glTF 2.0 + SkeletonProfileHumanoid`) and create/add a minimal CC0 test humanoid + sample modular animations.~~ *(Done — 29/29 unit tests passing + headless Godot 4.7 smoke test verified 20/20 bone mapping & deterministic playback)*
3. Build the interactive Scene Flow Graph (`GraphEdit`) with Undo/Redo, initial Animation Compatibility Map spawner, per-node parameter controls, and live 3D viewport playback controls inside `ModularRender.App`.
