# Phased Development Roadmap

Completed phases and steps link to their implementation details in [`CHANGELOG.md`](../CHANGELOG.md).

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

### Phase 7: Viewport Workflow, Multi-Selection, Locomotion Direction, Docs & Customization *(v1.5.0–v1.8.0)*
- [x] **Step 7.1 — Compact Style/Lookbook Menu & Playback Switching Lock** → [`v1.6.0`](../CHANGELOG.md#160---2026-12-21)
- [x] **Step 7.2 — Viewport Right-Click Object Creation at Cursor** → [`v1.6.0`](../CHANGELOG.md#160---2026-12-21)
- [x] **Step 7.3 — Multi-Object Selection & Batch Updates** → [`v1.6.0`](../CHANGELOG.md#160---2026-12-21)
- [x] **Step 7.4 — Directional Locomotion / Animation Travel Direction (Up / Down / Slopes)** → [`v1.6.0`](../CHANGELOG.md#160---2026-12-21)
- [x] **Step 7.5 — GitHub Wiki & Creator Documentation (`docs/` + Wiki Sync Workflow)**
- [x] **Step 7.6 — User-Created Themes & High-Contrast Preset** → [`v1.7.0`](../CHANGELOG.md#170---2026-12-22)
- [x] **Step 7.7 — Native C++20 GDExtension Modules (SPH Liquid Solver & Native `libav` Video Encoder)** → [`v1.7.0`](../CHANGELOG.md#170---2026-12-22)
- [x] **Step 7.8 — User-Created Plugins (Opt-In Trust Model)** → [`v1.8.0`](../CHANGELOG.md#180---2026-12-22)
- [x] **Step 7.9 — AI Toolkit / MCP Server (`ModularRender.Mcp`)** → [`v1.8.0`](../CHANGELOG.md#180---2026-12-22)

### Phase 8: Community Marketplace, CI Polish, Refactors & Feature Integrations *(v1.9.0–v1.14.0)*
- [x] **Community Pack Marketplace / Repository**: Multi-feed pack/model/scene/animation discovery, 11 asset categories, dependency resolution, NSFW opt-in controls, SemVer versioning, SHA-256 verification, and autonomous `modular-render-community` repository workflows → [`v1.9.0`](../CHANGELOG.md#190---2026-12-22)–[`v1.10.0`](../CHANGELOG.md#1100---2026-12-24).
- [x] **Windows CD Smoke Test**: Add a post-export smoke check for `modular-render.exe` and `modular-render-mcp.exe` in `.github/workflows/cd.yml` (matching Linux) → [`v1.13.0`](../CHANGELOG.md#1130---2026-12-25).
- [x] **Test SDK & Compiler Warning Hygiene**: Bump `Microsoft.NET.Test.Sdk` in `ModularRender.Core.Tests.csproj` to clear the `.NET 11` `VSTEST_ARTIFACTS_DIRECTORY` warning and optionally enable `--warnaserror` → [`v1.13.0`](../CHANGELOG.md#1130---2026-12-25).
- [x] **Extract `AtomicJsonStore<T>`**: Consolidate the repeated load/save/cap/error-handling boilerplate across the 9 user/marketplace/plugin JSON stores → [`v1.13.0`](../CHANGELOG.md#1130---2026-12-25).
- [x] **UI Theming & Responsiveness Cleanup**: Replaced main-thread `inFlight.Wait(...)` auto-save blocking with non-blocking continuations and consolidated ad-hoc `StyleBoxFlat` allocations onto `WorkspaceThemeManager.CreateFlatBox(...)` → [`v1.13.0`](../CHANGELOG.md#1130---2026-12-25).
- [x] **Decompose `SequencerInspectorPanel`**: Convert the 17 eagerly built sections into independent, lazily instantiated section controls → [`v1.14.0`](../CHANGELOG.md#1140---2026-12-25).
- [x] **Decompose `MainWorkspace` & `CharacterStageController`**: Split out `CliRunner`, `FileDialogCoordinator` (using `FileDialogHelper`), `AutoSaveCoordinator`, and `PhysicsBakeCoordinator` → [`v1.14.0`](../CHANGELOG.md#1140---2026-12-25).
- [x] **Extract Embedded Blender Python Scripts**: Move embedded Python string building in `BlenderCyclesBridge.cs` into embedded `.py` resources with JSON-argument passing and linting → [`v1.14.0`](../CHANGELOG.md#1140---2026-12-25).
- [x] **Live Foot-Locking IK Pass**: Hook `FootLockingSolver` + `CharacterTrack.FootLocking` into `CharacterStageController` so planted feet are actively pinned in the 3D viewport and exports → [`v1.15.0`](../CHANGELOG.md#1150---2026-12-25).
- [x] **Audio-Reactive Post-FX & Shader Uniforms**: Extend `AudioReactiveBinding` beyond lights to modulate bloom/glow, exposure, camera FOV pulse, and custom `.gdshader` uniforms → [`v1.15.0`](../CHANGELOG.md#1150---2026-12-25).
- [x] **Golden-Frame CI Visual Regression Test**: Wire `ImageRegressionComparer` into the Linux `godot-headless-smoke` job to render a tiny synthetic scene (`320×180`) and fail on visual/shader drift → [`v1.15.0`](../CHANGELOG.md#1150---2026-12-25).
- [x] **Project Doctor Quick-Fixes**: Add one-click "Relink File..." and "Install Missing Pack" actions per issue card inside `ProjectDoctorDialog` → [`v1.15.0`](../CHANGELOG.md#1150---2026-12-25).
