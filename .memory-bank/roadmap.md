# Phased Development Roadmap

Completed phases and steps link to their implementation details in [`CHANGELOG.md`](../CHANGELOG.md).

## Completed Phases (Phases 0–6)

### Phase 0–2: Foundation, Modular Animation MVP, Timeline & Export *(v0.1.0–v0.6.3)*
- [x] **Phase 0 — Foundation & Toolchain Setup** → [`v0.1.0`](../CHANGELOG.md#010---2026-12-02)
- [x] **Phase 1 — Core Modular Animation Engine & Node Graph MVP** → [`v0.2.0`](../CHANGELOG.md#020---2026-12-02)
- [x] **Phase 2 — Timeline Hybrid, Smart Bridges, Packaging & Video/Image Export** → [`v0.3.0`](../CHANGELOG.md#030---2026-12-03)–[`v0.6.3`](../CHANGELOG.md#063---2026-12-04)

### Phase 3: Layering, Interactions, Secondary Motion & Studio Polish *(v0.7.0–v0.15.2)*
- [x] **Step 3.1 — `BodyPartMask`, Multi-Timeline Layering & Audio Lip-Sync** → [`v0.7.0`](../CHANGELOG.md#070---2026-12-04)
- [x] **Step 3.2 — Prop Interaction Anchors, Contact IK & Multi-Character Sync** → [`v0.8.0`](../CHANGELOG.md#080---2026-12-04)
- [x] **Step 3.3 — Built-In CC0 Library, Asset Browser, Pose Continuity & Pack Creator** → [`v0.9.0`](../CHANGELOG.md#090---2026-12-04)
- [x] **Step 3.3.5 — 30-Bone Fingers/Toes, `body_types`, Viewport Transforms & Scenery Import** → [`v0.9.3`](../CHANGELOG.md#093---2026-12-07)
- [x] **Step 3.4 — VRM 0.x/1.0, SpringBone Physics, Native MMD (`.pmx`/`.pmd`) & macOS Support** → [`v0.10.0`](../CHANGELOG.md#0100---2026-12-07)–[`v0.11.0`](../CHANGELOG.md#0110---2026-12-07)
- [x] **Step 3.5 — Deterministic XPBD Ragdoll Physics** → [`v0.12.0`](../CHANGELOG.md#0120---2026-12-07)
- [x] **Post-3.5 Polish — Settings, GPU Video Export, Native FBX, MMD `.vpd`/`.vmd`, Folder Import & `pt-BR`** → [`v0.12.1`](../CHANGELOG.md#0121---2026-12-07)–[`v0.15.2`](../CHANGELOG.md#0152---2026-12-10)

### Phase 4: Extensibility, Offline Rendering & Ecosystem *(v0.16.0–v0.19.1)*
- [x] **Step 4.0 — Workspace UI Modularization (Partials Refactor)** → [`v0.16.1`](../CHANGELOG.md#0161---2026-12-11)
- [x] **Step 4.1 — Character-to-Character Contact Physics** → [`v0.16.1`](../CHANGELOG.md#0161---2026-12-11)
- [x] **Step 4.2 — Soft-Tissue / Flesh Physics & Boneless Fallback** → [`v0.17.0`](../CHANGELOG.md#0170---2026-12-14)
- [x] **Step 4.3 — Custom Shaders (`.gdshader`)** → [`v0.17.0`](../CHANGELOG.md#0170---2026-12-14)
- [x] **Step 4.4 — 3D Scene & Animation Export (`glTF`, `USD`, `FBX`)** → [`v0.18.0`](../CHANGELOG.md#0180---2026-12-14)
- [x] **Step 4.5 — Offline Photorealistic Render Bridge (Headless Blender Cycles)** → [`v0.19.0`](../CHANGELOG.md#0190---2026-12-14)
- [x] **Step 4.6 — Liquid Simulation Support (Surfaces & Mantaflow/Alembic Caches)** → [`v0.19.0`](../CHANGELOG.md#0190---2026-12-14)
- [x] **Step 4.7 — Release Checksums, GPG Signing & Build Provenance** → [`v0.16.0`](../CHANGELOG.md#0160---2026-12-10)

### Phase 5: Authoring Depth, Visual Polish & Content Refinement *(v0.20.0–v1.0.0)*
- [x] **Step 5.1 — Animation Inheritance (`inherits_from` & `clip_overrides`)** → [`v0.20.0`](../CHANGELOG.md#0200---2026-12-15)
- [x] **Step 5.2 — Deterministic Object Deformation** → [`v0.21.0`](../CHANGELOG.md#0210---2026-12-15)
- [x] **Step 5.3 — UI Improvements & Built-In Light Theme** → [`v0.21.0`](../CHANGELOG.md#0210---2026-12-15)
- [x] **Step 5.4 — Starter Demo Decoupling & Built-In CC0 Content Polish** → [`v1.0.0`](../CHANGELOG.md#100---2026-12-15)

### Phase 6: Post-1.0 Authoring Depth, Lighting, Polish & Productivity *(v1.1.0–v1.5.0)*
- [x] **Step 6.1 — Auto-Save & Crash Recovery** → [`v1.1.0`](../CHANGELOG.md#110---2026-12-15)
- [x] **Step 6.2 — Timeline Beat Markers & Audio Waveform Rendering** → [`v1.1.0`](../CHANGELOG.md#110---2026-12-15)
- [x] **Step 6.3 — Facial Expression, Eye Look-At & Blink Track** → [`v1.1.0`](../CHANGELOG.md#110---2026-12-15)
- [x] **Step 6.4 — 3D Viewport Path Splines (Characters, Props & Camera Dolly)** → [`v1.2.0`](../CHANGELOG.md#120---2026-12-16)
- [x] **Step 6.5 — Placeable Custom Lights & Custom `.hdr`/`.exr` Skyboxes** → [`v1.2.0`](../CHANGELOG.md#120---2026-12-16)
- [x] **Step 6.6 — Clip Trimmer, Loop Slicer & Visual Bone Remapper** → [`v1.3.0`](../CHANGELOG.md#130---2026-12-21)
- [x] **Step 6.7 — Multi-Shot / Batch Render Queue** → [`v1.3.0`](../CHANGELOG.md#130---2026-12-21)
- [x] **Step 6.8 — Reusable Scene Prefabs & Shot Presets** → [`v1.4.0`](../CHANGELOG.md#140---2026-12-21)
- [x] **Step 6.9 — Color Grading LUTs (`.cube`) & Environment Post-FX Curves** → [`v1.4.0`](../CHANGELOG.md#140---2026-12-21)
- [x] **Step 6.10 — Customizable Keyboard Shortcuts & Command Palette (`Ctrl+Shift+P`)** → [`v1.5.0`](../CHANGELOG.md#150---2026-12-21)
- [x] **Step 6.11 — Deterministic Particle / VFX Props** → [`v1.5.0`](../CHANGELOG.md#150---2026-12-21)
- [x] **Step 6.12 — BVH Motion Capture & Webcam Pose-to-Clip Import** → [`v1.5.0`](../CHANGELOG.md#150---2026-12-21)

## Upcoming Phase

### Phase 7: Viewport Workflow, Multi-Selection, Locomotion Direction & Toolbar Polish *(Planned)*
- [ ] **Step 7.1 — Compact Style/Lookbook Menu & Playback Switching Lock**: Replace top-bar Lookbook/style mode buttons with a compact dropdown menu to save toolbar space, and lock/disable style mode switching (e.g., PBR ↔ Anime Cel) while animation playback is active.
- [ ] **Step 7.2 — Viewport Right-Click Object Creation at Cursor**: Open a 3D viewport right-click context menu to create/spawn objects (characters, props, sceneries, lights) directly at the raycasted cursor world position.
- [ ] **Step 7.3 — Multi-Object Selection & Batch Updates**: Allow selecting multiple scene objects simultaneously (viewport & timeline) to apply batch property edits (e.g., scaling all selected models, transforms, visibility) with atomic Undo/Redo.
- [ ] **Step 7.4 — Directional Locomotion / Animation Travel Direction (Up / Down / Slopes)**: Allow locomotion animations (e.g., walk) to move upward or downward (ramps, stairs, vertical slope/direction) instead of strictly flat forward movement.

## Backlog / Future Ideas
- **User-Created Plugins (Opt-In Trust Model)**: Extensible plugin system allowing user-authored plugins to add custom windows/docks, inspector properties, and actions/functions, kept disabled by default until the user explicitly reviews and trusts each plugin to enable it.
- **User-Created Themes & High-Contrast Preset**: User-authored custom JSON themes (external theme loading, import/export, and live theme editor on `WorkspaceThemeManager`) plus an accessibility High-Contrast preset.
- **AI Toolkit / MCP Server (`ModularRender.Mcp`)**: Model Context Protocol server & CLI/SDK built on `ModularRender.Core` so AI agents can inspect packs, author/edit `.mrender` scenes, run `TimelineCompiler` diagnostics, and invoke headless `--render` / `--export-3d`.
- **Native C++ GDExtension Modules (`src/native/`)**: Optional SPH/FLIP liquid solver or `libav` video encoder if/when needed.
- **GitHub Wiki & Creator Documentation**: Getting started, workspace workflows, rigging compatible humanoid models, authoring modular `.mranim`/`.mrpack` packs, and troubleshooting.
- **Community Pack Marketplace / Repository**: Pack discovery, versioning, and checksum verification.
- **Additional Community Translations**: Non-English JSON locale catalogs (`Resources/Locales/*.json` or external `locales/`).
