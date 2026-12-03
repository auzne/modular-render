# Active Context

## Current Stage
**Phase 2 In Progress (`v0.5.0` — Steps 2.1–2.3 Complete)** — Delivered Step 2.1 (`SceneProject`, multi-track `Timeline`, `TimelineSequencerPanel`, multi-character stage, `Head`/`Chest`-targeted `DirectorAssistSolver`, and instant Stylized ↔ Real-Time PBR `LookbookViewportController`), Step 2.2 (creator-defined `float`/`bool`/`enum` animation parameters with crossfade blending, auto-generated `NodeInspectorPanel` controls & smart-bridge tag filters, 3D `TransitionGhostController` amber/cyan onion-skin pose ghosts, and interactive pan/zoomable visual `CompatibilityMapPanel`), and Step 2.3 (portable `.mrender` ZIP project save/load via `ProjectPackager` with default built-in-referenced/custom-embedded mode + Self-Contained Bundle-All mode, `.mranim`/`.mrpack` export helpers, `WorkspacePackageController` File/Packs menus & shortcuts, and OS drag-and-drop import with live `CompatibilityGraph` refresh). Full solution builds with 0 warnings/0 errors, 50/50 xUnit tests pass, and `godot-mono` headless smoke test verified.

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

## Immediate Next Steps (Phase 2 — Step 2.4)
1. **Step 2.4**: Implement **Deterministic Renderer & Export** (`PNG`/`EXR` image sequences, `IVideoEncoder` FFmpeg CLI raw-frame piping for `MP4`/`WebM`/`MKV`, and **Headless CLI `--render`** batch mode) and package first Linux/Windows alpha builds.
