# Phased Development Roadmap

## Phase 0: Foundation & Toolchain Setup *(Completed)*
- [x] Install & verify local toolchain (**Godot 4.7.2 .NET**, **`.NET SDK 10.0.114`**, `g++`, `scons`, `cmake`, `ffmpeg`).
- [x] Add `ASSETS_LICENSE.md` (**CC0 1.0**) and user-output license clarification in `README.md`.
- [x] Scaffold repository structure (`ModularRender.sln`, `ModularRender.Core`, `ModularRender.Core.Tests`, `ModularRender.App`, `src/native/`, `assets/builtin-packs/`, `docs/`).
- [x] Verify full solution build, unit tests, and Godot 4.7 `.NET` headless startup.
- [x] Set up GitHub Actions CI workflow (`.github/workflows/ci.yml`: Linux & Windows build + unit tests, plus cached Linux headless Godot 4.7.2 `.NET` smoke test).

## Phase 1: Core Modular Animation Engine & Node Graph MVP *(Completed — v0.2.0)*
- [x] Implement `ModularRender.Core` data structures & solvers (`ModularAnimation`, unified `.mranim`/`.mrpack` pack manifest & loader, `CompatibilityGraph`, command-based Undo/Redo-ready `SceneFlowGraph`, `TransitionResolver`, shortest-path & seeded random-bridge `AutoConnector` over simple paths, and `CompiledTrack`) with comprehensive unit tests.
- [x] Implement `ICharacterRigAdapter` using **glTF 2.0 + Godot `SkeletonProfileHumanoid`** with a minimal test humanoid + sample modular animations (`assets/builtin-packs/starter-humanoid/`: `stand_relaxed`, `walk_casual`, `run_energetic`, `stand_to_sit`, `sit_to_stand`, `sit_idle`, `wave_hello`) and deterministic `CompiledTrackPlayer`.
- [x] Build the Godot 4 **3D Viewport + Scene Flow Graph Editor** (`GraphEdit`):
  - Drag/drop or spawn animations (including initial **Animation Compatibility Map** integration), connect nodes, validate `group_id`/`parent_groups`/stances, and auto-bridge incompatible links via shortest-path (plus seeded random-bridge preview & "Expand Bridge into Nodes").
  - Built-in per-node parameters: `speed`, `loop_count`/duration, `neutral_point_override`, `blend_seconds`, `mirror`, and motion mode (`root_motion` vs. `in_place`), plus `CommandHistory` Undo/Redo for graph edits.
  - Live real-time playback, deterministic scrubbing, orbit camera, and compiled track preview bar.

## Phase 2: Timeline Hybrid, Smart Bridges, Packaging & Video/Image Export *(Completed — v0.6.0; Alpha UX Polish — v0.6.3)*
- [x] Build the **Timeline Sequencer** synchronized with compiled Scene Flow Graphs (with shared Undo/Redo command history):
  - Multi-character tracks, Camera track (cuts, paths, and **"Director Assist" Smart Camera Presets** like *Establishing Wide*, *Medium Tracking*, *Over-the-Shoulder*, *Close-Up Portrait*, and *Hero Orbit* auto-targeting `Head`/`Chest` bones with smooth damping & Rule-of-Thirds framing), Lighting/Environment presets (instant runtime **Lightweight/Stylized ↔ Real-Time PBR** switching with 1-click **"Lookbook" Studio Presets**: *Anime Cel + Ink Outlines*, *Clay Mannequin*, *Soft Studio PBR*, *Golden Hour Rim*, *High-Contrast Noir*; OpenGL backend low priority), and Audio track.
- [x] Upgrade the **Auto-Connector** with **Seeded Random Bridge** UX refinements (tag constraints UI, link blend override, coalesced link edits), interactive visual **Animation Compatibility Map** graph view (including expandable group containers with constrained-draggable animation sub-nodes), and **Transition Ghost / Onion-Skin Preview** (translucent outgoing amber + incoming cyan pose ghosts at transition points while tuning neutral points & blends).
- [x] Add **Creator-Defined Animation Parameters** (typed `float`/`bool`/`enum` controls auto-generated on nodes, crossfade interpolation, blendshape & posture evaluation).
- [x] Save/Load portable **`.mrender`** ZIP project files (referencing built-in packs by ID+version while embedding custom assets by default, plus a **"Save Self-Contained / Bundle All"** option) and drag-and-drop **`.mranim`/`.mrpack`** import/export.
- [x] Implement **Deterministic Renderer & Export**:
  - `PNG` and `EXR` image sequence export.
  - `MP4`, `WebM`, and `MKV` video export via `IVideoEncoder` (FFmpeg CLI raw-frame piping) with `480p`/`720p`/`1080p`/`1440p`/`2160p` resolution presets and `24`/`30`/`60`/Custom FPS presets.
  - **Headless CLI Render Mode** (`--render <scene.mrender> --out <path> --fps <N>`) for deterministic overnight, batch, and CI rendering.
- [x] Package first alpha builds for **Linux and Windows** (`.github/workflows/release-alpha.yml` + `docs/export-and-packaging.md`) and polish workspace UX (`v0.6.2`–`v0.6.3`): Visual Studio–style retractable/movable dock panels with remembered pin state & layout persistence, dedicated Diagnostics & Notifications docks, startup Project Launcher with Recent Projects, structured JSON localization & Dark Studio theme infrastructure, Godot boot-splash removal, and path-filtered Node 24 CI workflows.

## Phase 3: Layering, Usability, Secondary Motion & Built-In Content Library *(In Progress — Step 3.3 Shipped in v0.9.0)*
- [x] **Step 3.1 (`v0.7.0`)**: Add **Affected Body Parts (`BodyPartMask`) & Multiple Character Timelines** (ordered per-character animation layers where **Timeline `0` = highest priority**, new timelines append below lowest and can be reordered/swapped with full Undo/Redo, overlapping body-part conflict checks emit `BODY_PART_CONFLICT` warnings in the Diagnostics dock with higher priority winning contested bones) plus **Upper-Body/Facial Layering** and **Audio-Driven Auto Lip-Sync** (pure-C# WAV PCM amplitude/viseme envelope analyzer + Rhubarb Lip Sync JSON cue import driving jaw/mouth blendshapes with `Jaw`/`Head` fallback from the Timeline Audio Track).
- [x] **Step 3.2 (`v0.8.0`)**: Add **Prop Interaction Anchors ("Walk to Chair & Sit")** (spatial `SceneProp`/`PropAnchor` markers with procedural studio props + `PropSteeringSolver` auto-steering preceding locomotion paths and yaw alignment before stance transitions), **Height / Contact IK Adjustments** (deterministic pure-C# `ContactIkSolver` seated hips-height + analytical 2-bone limb IK), and **Multi-Character Synchronized Animations** (`participants` metadata + `MultiCharacterSyncGroup` timeline sync locks with two-pass midpoint Hand Contact IK).
- [x] **Step 3.3 (`v0.9.0`)**: Build a curated library of built-in CC0 modular animation packs & character models (`starter-humanoid` 4 characters + `studio-expressive` 8 modular animations with auto-discovery), **Asset Browser** dock with isolated live 3D `SubViewport` previews & drag/click spawning, **Automated Pose Continuity Scoring** (`Smooth` / `Minor Pop` / `Hard Cut` bone-angle & hip-height badges in Compatibility Map, Asset Browser & Diagnostics), and in-app **Pack Creator & Validator** to author/validate/export `.mranim`/`.mrpack` bundles.
- [ ] **Step 3.4**: Re-evaluate **VRM** adoption/support alongside **Hair / Secondary-Motion Simulation** (model-defined SpringBone metadata & colliders + software solver with deterministic bake/cache for scrubbing & export), and add **Experimental macOS Support** (`macos-latest` in CI + unsigned Apple Silicon `arm64` builds).

## Phase 4: Extensibility, Offline Rendering & Ecosystem
- Local import wizard for custom user characters (`glTF`/`VRM`) and animation bundles (`.mranim`/`.mrpack`).
- Refine **Contact IK** and **Hair Simulation** caching across offline rendering workflows.
- **Offline Photorealistic Render Bridge** (e.g., headless Blender Cycles integration using exported scene/animation data).
- **3D Scene & Animation Export** (`glTF`, `USD`, `FBX`) for Blender, Unreal, Unity, etc.
- Community marketplace/repository integration (pack discovery, versioning, checksum verification), **Executable Signing** (Windows Authenticode, macOS Developer ID signing/notarization, SHA-256 checksums), and full macOS support (promoted from Phase 3 experimental builds).

## Backlog / Low-Priority Future Ideas
- **GitHub Wiki** — community-accessible wiki documenting getting started, workspace workflows, shortcuts, and troubleshooting.
- **Creator Documentation (Compatible Animations & Character Models)** — step-by-step user/creator guide for rigging compatible humanoid models (`glTF 2.0` / `SkeletonProfileHumanoid`), authoring modular clips (`enter`/`exit`/`neutral_points`, `affected_body_parts`, `participants`), and packaging `.mranim`/`.mrpack` bundles.
- **Starter Demo Analysis & Animation Polish** — audit and refine the Starter Demo choreography and built-in animation clips (smoothing currently clunky transitions and poses) once major features are implemented.
- **GitHub Pages Project Site** — static showcase, user/creator documentation (`.mrpack`/`.mranim` format reference, rigging & export guides), and release download portal hosted via GitHub Pages.
- **UI Improvements & Additional Themes** — visual polish, custom vector icons, high-DPI refinements, and Light / High-Contrast / custom themes built on top of `WorkspaceThemeManager` (currently Dark Studio only).
- **Community Translations (Localization Catalogs)** — non-English JSON locale catalogs (`Resources/Locales/*.json` / external `locales/`) built on top of `LocalizationCatalog` & `Loc`.
- **Animation Inheritance** — allow animations to inherit from a base animation (e.g., `hand-holding-walk` inheriting `walk` and overriding only affected body-part clips/parameters); to be detailed after Phase 3.1 body-part layering lands.
- **Object Deformation** (e.g., couches/beds deforming under character weight) — low priority; if implemented later, favor deterministic contact-zone blendshapes or vertex-displacement shaders driven by character proximity + optional `weight` metadata rather than non-deterministic soft-body physics.
