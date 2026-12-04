# Active Context

## Current Stage
**Phase 3 — Step 3.3 Complete (`v0.9.1`)** — Built on top of Step 3.1 (`v0.7.0`) & Step 3.2 (`v0.8.0`–`v0.8.2`):
- **Step 3.3 (`v0.9.0`–`v0.9.1`)**:
  - **Data-Driven Starter Demo & Prop Previews (`v0.9.1`)**: Moved Starter Demo out of hardcoded C# into portable `assets/examples/starter_demo.mrender` (packaged in Linux/Windows alpha releases alongside all `assets/builtin-packs/*`), and unified Asset Browser prop previews with `PropStageController.BuildPropPreviewNode`.
  - **Automated Pose Continuity Scoring**: Pure-C# `PoseContinuityEvaluator` (`Smooth` / `Minor Pop` / `Hard Cut` over canonical bone rotations & normalized hip height, scoped by shared `BodyPartMask`) + cached `GltfPoseContinuityProvider` surfaced in `CompatibilityMapPanel`, `AssetBrowserPanel`, `DiagnosticsDockPanel` (`POSE_CONTINUITY_HARD_CUT`), and `PackCreatorDialog`.
  - **Expanded Built-in CC0 Library**: First-class `CharacterModelEntry` on `AnimationPackManifest` + `BuiltinPackLocator.FindAllBuiltinPackDirectories()` auto-discovery; 4 CC0 humanoid characters (`Studio Mannequin`, `Stylized Hero`, `Compact Companion`, `Studio Bot`) in `starter-humanoid`; new `builtin_expressive` (`assets/builtin-packs/studio-expressive/`) pack with 8 modular animations (`cheer_celebrate`, `nod_agree`, `point_forward`, `bow_polite`, `jog_relaxed`, `jump_hop`, `sit_talk`, `think_ponder`).
  - **Asset Browser Dock (`AssetBrowserPanel`)**: Retractable dock panel (Animations / Characters / Props / Packs) with search & pack filters, isolated `OwnWorld3D` live 3D turntable preview (auto-disabled when minimized), drag-to-Flow-Graph, and 1-click Undo/Redo character swapping & prop spawning.
  - **In-App Pack Creator & Validator (`PackCreatorDialog`)**: Author or clone packs, browse `.glb` clips with auto clip detection, run live schema + file + Pose Continuity validation, export `.mrpack`/`.mranim`, and auto-import into the live library.
- **Workspace UX & Demo Polish (`v0.8.1`–`v0.8.2`)**: Right-click context menus & atomic graph clipboard (`Ctrl/Cmd+X/C/V/D/A`) across Scene Flow Graph, Timeline Sequencer, Compatibility Map, and Diagnostics Dock (positioned accurately via `WorkspaceContextMenuHelper` / `PopupOnParent`); drag-and-drop from Compatibility Map (spawner list & interactive map nodes) directly onto the Scene Flow Graph alongside double-click spawning; non-pinned dock windows starting minimized; unsaved-changes Save/Don't Save/Cancel confirmation & dirty `*` window title; stopped-by-default playback; and live `Hand-Hold Walk` sync lock example in the Starter Demo.
- **Step 3.2 (`v0.8.0`)**:
  - **Prop Interaction Anchors ("Walk to Chair & Sit")**: `SceneProp` (`Chair`/`Stool`/`Table`/`Door`/`CustomMesh`), `PropAnchor`, `PropSteeringSolver` (deterministic approach path + yaw alignment + seat Contact IK), `PropStageController` (procedural meshes + editor-only 3D anchor gizmos hidden during export), `+ Prop` UI & `NodeInspectorPanel` anchor linker, and live Studio Chair wired to `Lead`'s `n_sit` in Starter Demo.
  - **Height / Contact IK Adjustments**: Pure-C# zero-iteration `ContactIkSolver` (`ComputeSeatedHipsDeltaY` + analytical 3D 2-bone `SolveTwoBoneIk` verified `< 1mm` in xUnit) applied in `CompiledTrackPlayer`.
  - **Multi-Character Synchronized Animations**: `SyncParticipantDefinition` (`participants` on `ModularAnimation` + `hand_hold_walk` in starter pack), `MultiCharacterSyncGroup` with Undo/Redo commands, smooth follower spatial alignment, two-pass live midpoint Hand Contact IK in `CharacterStageController`, and `+ Sync Lock` UI in `TimelineSequencerPanel` / `SequencerInspectorPanel`.
- **Step 3.1 (`v0.7.0`)**:
  - **Affected Body Parts (`BodyPartMask`)**: `[Flags]` enum (`HipsRoot`, `SpineTorso`, `Head`, `FaceBlendshapes`, `LeftArm`, `LeftHand`, `RightArm`, `RightHand`, `LeftLeg`, `RightLeg` + `LowerBody`/`UpperBody`/`ArmsAndHands`/`FullBody` presets), `affected_body_parts` JSON schema (defaulting to `FullBody`), mirror-aware propagation onto `CompiledSegment`, and `builtin_starter` `wave_hello` updated to `["right_arm", "right_hand", "head"]`.
  - **Multiple Character Timelines / Layers**: `CharacterTimelineLayer` ordered per-character timelines (`Timeline 0` = highest priority, append-below, reorder/mute/remove with full `CommandHistory` Undo/Redo), compile-time `BODY_PART_CONFLICT` warnings in `DiagnosticsDockPanel`, and compact-to-expanded multi-layer UI in `TimelineSequencerPanel` & `SequencerInspectorPanel`.
  - **Upper-Body & Facial Layering + Audio-Driven Auto Lip-Sync**: Zero-allocation per-bone/blendshape priority compositing in `CompiledTrackPlayer`, pure-C# `RhubarbLipSyncParser` + `WavLipSyncAnalyzer` + `FileLipSyncDataProvider`, VRM/ARKit/Oculus mouth blendshape mapping with `Jaw`/`Head` fallback, `.mrender` embedding for Rhubarb JSON, and Starter Demo `Partner` 2-layer walk+wave + CC0 `wave_greeting.wav`/`wave_greeting.rhubarb.json`.
- **Phase 2 Delivered (`v0.3.0`–`v0.6.3`)**: Multi-track Timeline, Director Assist & Lookbook presets, creator-defined custom parameters, Transition Ghosts, Compatibility Map expansion, portable `.mrender`/`.mranim`/`.mrpack` packaging, deterministic `PNG`/`EXR` & FFmpeg `MP4`/`WebM`/`MKV` export + CLI `--render`, retractable `WorkspaceDockHost`, Diagnostics/Notifications docks, Project Launcher, structured JSON localization, and Dark Studio theme.

Full solution builds with 0 warnings/0 errors across `Debug` & `Release`, 75/75 xUnit tests pass (including `PoseContinuityTests`, expanded built-in library cross-pack tests, `InteractionsAndContactIkTests`, `LayeringAndLipSyncTests`, live FFmpeg piping, and localization catalog tests), and Godot 4.7 headless smoke checks are verified with 0 leaks.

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
1. **Step 3.3**: **Automated Pose Continuity Scoring** (`Smooth` / `Minor Pop` / `Hard Cut`), asset browser with live previews, in-app pack creator/validator, and expanded built-in CC0 pack library.
2. **Step 3.4**: Re-evaluate **VRM** + deterministic **Hair / Secondary-Motion Simulation (SpringBone)**, and enable experimental unsigned Apple Silicon (`arm64`) **macOS** builds in CI.
