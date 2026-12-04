# Active Context

## Current Stage
**Phase 2 Complete (`v0.6.3` — Alpha Ready)** — Delivered all 4 Phase 2 milestones:
- **Step 2.1 (`v0.3.0`)**: Multi-track `SceneProject` / `Timeline`, `TimelineSequencerPanel`, multi-character stage, `Head`/`Chest`-targeted `DirectorAssistSolver`, and instant Stylized ↔ Real-Time PBR `LookbookViewportController`.
- **Step 2.2 (`v0.4.0`)**: Creator-defined `float`/`bool`/`enum` animation parameters with crossfade blending, auto-generated `NodeInspectorPanel` controls & smart-bridge tag filters, 3D `TransitionGhostController` amber/cyan onion-skin pose ghosts, and interactive pan/zoomable visual `CompatibilityMapPanel`.
- **Step 2.3 (`v0.5.0`)**: Portable `.mrender` ZIP project save/load (`ProjectPackager`) with default built-in-referenced/custom-embedded + Self-Contained Bundle-All modes, `.mranim`/`.mrpack` export helpers, `WorkspacePackageController` menus & shortcuts, and OS drag-and-drop import.
- **Step 2.4 (`v0.6.0`)**: Deterministic `PNG`/`EXR` image-sequence & FFmpeg CLI stdin raw-frame video export (`MP4`/`WebM`/`MKV`), `ExportRenderDialog` (`Ctrl/Cmd+E`), Headless CLI `--render` batch mode, Linux/Windows alpha build packaging workflow (`.github/workflows/release-alpha.yml`), and `docs/export-and-packaging.md`.
- **Alpha Polish (`v0.6.1`–`v0.6.3`)**: Fixed offscreen export `World3D` (`FindWorld3D()`) grey-render bug & live-playback pause during export, added Visual Studio–style retractable & movable `WorkspaceDockHost` with remembered pin state & JSON layout persistence, added dedicated `DiagnosticsDockPanel` (`Problems`) & `NotificationsDockPanel` (`Activity`), added startup `ProjectLauncherOverlay` + `RecentProjectsStore`, added Compatibility Map group expansion with constrained sub-node dragging, added `1440p`/`2160p` & `24`/`30`/`60` FPS export presets, added structured embedded JSON localization (`LocalizationCatalog`/`Loc`) & `WorkspaceThemeManager` (Dark Studio), disabled Godot splash logo, and upgraded CI/release workflows with path filters and Node 24 actions.

Full solution builds with 0 warnings/0 errors across `Debug` & `Release`, 56/56 xUnit tests pass (including live FFmpeg piping & localization catalog tests), and Godot 4.7 headless smoke + end-to-end CLI `--render` (`MP4`, `PNG`, `EXR`) checks are verified with 0 leaks.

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
  - Backlog / Low-priority: GitHub Pages project site; UI improvements & additional themes (beyond Dark Studio); non-English translation catalogs; Animation inheritance (e.g. `hand-holding-walk` inheriting `walk`); Executable signing (Phase 4); Object deformation (couches/beds via deterministic contact-zone blendshapes/shaders + character weight).

## Immediate Next Steps (Phase 3)
1. **Step 3.1**: **Affected Body Parts (`BodyPartMask`) & Multiple Character Timelines** (`Timeline 0 = highest priority`, append-below & reorderable, conflict warnings in Diagnostics) + **Upper-Body & Facial Layering** + **Audio-Driven Auto Lip-Sync**.
2. **Step 3.2**: **Prop Interaction Anchors ("Walk to Chair & Sit")** + **Height / Contact IK Adjustments** (`SkeletonModifier3D` / `SkeletonIK3D`) + **Multi-Character Synchronized Animations** (e.g., hand holding).
3. **Step 3.3**: **Automated Pose Continuity Scoring** (`Smooth` / `Minor Pop` / `Hard Cut`), asset browser with live previews, in-app pack creator/validator, and expanded built-in CC0 pack library.
4. **Step 3.4**: Re-evaluate **VRM** + deterministic **Hair / Secondary-Motion Simulation (SpringBone)**, and enable experimental unsigned Apple Silicon (`arm64`) **macOS** builds in CI.
