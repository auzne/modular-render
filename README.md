# modular-render

An open-source, cross-platform 3D rendering and scene-creation studio featuring built-in modular animations and character models. Build full 3D scenes without scripting using a **Node Graph + Timeline Hybrid** workflow.

> **Current Status:** **v0.21.0 (Phase 4 Complete — Coupled Character-to-Character Contact Physics, Soft-Tissue / Flesh Physics, Custom `.gdshader` Materials & Post-Processing, Native `glTF`/`USD`/`FBX` 3D Scene Export, Headless Blender Cycles Offline Path-Tracing Bridge, Deterministic Liquid Surfaces & Mantaflow/Alembic Liquid Caches, plus VRM 0.x/1.0, Native MMD `.pmx`/`.pmd`/`.vpd`/`.vmd`, `.fbx`, SpringBone, XPBD Ragdoll, Async GPU Video Export, and Signed Linux/Windows/macOS `arm64` Builds)** — see [CHANGELOG.md](CHANGELOG.md) and [.memory-bank/roadmap.md](.memory-bank/roadmap.md).

## Key Features
- **No-Code Modular Animation Graph**: Chain modular animations visually in a Godot `GraphEdit` with automatic `enter`/`exit` transitions, multi-point `neutral_points` switching, crossfade blending, creator-defined typed animation parameters (`float`/`bool`/`enum`), atomic clipboard (`Ctrl/Cmd+C/V/X/D`), and project-wide Undo/Redo.
- **Smart Auto-Connector, Pose Continuity & Visual Compatibility Map**: Browse valid group connections on an interactive directed graph, automatically bridge incompatible stances via shortest-path or seeded Random Bridge (with tag constraints and **Expand into Nodes**), inspect automated **Pose Continuity** quality badges (`Smooth` / `Minor Pop` / `Hard Cut`), and tune seams live with translucent **Amber/Cyan Transition Ghost** onion-skin previews (`O`).
- **Multi-Layer Timeline Sequencer & Audio Auto Lip-Sync**: Coordinate multiple characters with ordered `BodyPartMask` timeline layers (upper-body/facial compositing over locomotion with `BODY_PART_CONFLICT` diagnostics), audio tracks with deterministic **Auto Lip-Sync** (pure-C# WAV envelope analyzer + Rhubarb Lip Sync JSON cues driving VRM/ARKit/Oculus/MMD vowel morphs or jaw/head fallback), and **Director Assist** smart cameras (*Establishing Wide*, *Medium Tracking*, *Over-the-Shoulder*, *Close-Up Portrait*, *Hero Orbit*) targeting posed `Head`/`Chest` bones with smooth free-orbit handoff (`C`).
- **Prop Interaction Anchors, Analytical Contact IK & Multi-Character Sync**: Place interactive studio props (*Chair*, *Stool*, *Table*, *Door*) with automatic approach/exit steering and seated pelvis + 2-bone limb Contact IK, synchronize character pairs (e.g., *Hand-Hold Walk*) with live midpoint Hand Contact IK, import Blender **`.glb`/`.gltf` Scenery**, and position characters/props directly in the 3D viewport using Blender-style **`G` (Move)** and **`R` (Rotate)** transforms with axis locks.
- **Multi-Format Character Rigging & Costume/Mesh Visibility**: Ships with CC0 humanoid characters and modular animation packs (`starter-humanoid`, `studio-expressive`) plus native runtime import for **glTF 2.0 (`.glb`/`.gltf`)**, **VRM 0.x & 1.0 (`.vrm`)**, and pure-C# **MMD (`.pmx`/`.pmd`)** — with 30-bone fingers/toes, PMX D-bone inheritance, A/T-pose bind alignment, persistent imported characters library, baseline **Mesh Part Visibility** toggles (including MMD material morph presets), and timestamped **Part / Physics Cues** along the timeline.
- **Deterministic SpringBone Hair/Cloth & Articulated Ragdoll Physics**: Pure-C# fixed-timestep **Verlet SpringBone** secondary motion (with per-group/per-chain toggles, wind, colliders, and joint limits) and **XPBD Articulated Humanoid Ragdoll** spans (inherited bone velocities, directional knockback impulses, active-ragdoll muscle tone, recovery blend-out, floor/prop/scenery collisions, and SpringBone hair/cloth layered on top of ragdoll poses) — all auto-baked into a shared zero-allocation `BakedBonePoseCache` for bit-identical scrubbing and export.
- **Instant Runtime Stylized ↔ Real-Time PBR Switching**: Flip live between **Lightweight / Stylized** (*Anime Cel + Ink Outlines*, *Clay Mannequin*) and **Real-Time PBR** (*Soft Studio PBR*, *Golden Hour Rim*, *High-Contrast Noir*) **Lookbook Studio Presets** without restarting.
- **Retractable Studio Docks, Asset Browser, Files Dock & Pack Creator**: Visual Studio–style retractable/movable dock layout with isolated live 3D **Asset Browser** previews, **Project Files** dock (with grouped MMD sibling textures), **Diagnostics (Problems)** & **Notifications** docks, and an in-app **Pack Creator & Validator** for authoring `.mrpack` / `.mranim` bundles.
- **Deterministic Export, 3D Scene Export, Offline Blender Cycles & Headless CLI Mode**: Save portable `.mrender` ZIP projects, export deterministic `PNG`/`EXR` sequences or async GPU-accelerated `MP4`/`WebM`/`MKV` video (`Ctrl/Cmd+E`), export complete baked 3D scenes to **`glTF 2.0` (`.glb`/`.gltf`), `OpenUSD` (`.usda`/`.usdz`), and `Binary FBX 7.4` (`.fbx`)**, or render cinematic photorealistic path-traced shots via the **Headless Blender Cycles Bridge** (`--render --engine cycles`) with GPU auto-probing, GPU OIDN/OptiX denoising, AgX color management, and optional `.blend` export. See [docs/export-and-packaging.md](docs/export-and-packaging.md).
- **Custom Shaders (`.gdshader`), Contact & Soft-Tissue Physics & Liquid Simulation**: Layer runtime-compiled `.gdshader` material overrides, next-pass overlays, and full-screen post-processing; simulate deterministic coupled multi-character **Contact Physics** (bumps, localized active recoil, full knockdowns) and **Soft-Tissue / Flesh Physics** (auto-discovered jiggle bones + boneless blendshape/shader fallback); and add deterministic Gerstner/character-ripple **Liquid Surfaces** (water, ocean, cel water, lava) or imported **Mantaflow `.glb` sequence / Alembic `.abc` Liquid Caches** with native Cycles water & Alembic support.

## Upcoming (Phase 5 Roadmap)
- **Step 5.1 — Animation Inheritance**: Allow animations to inherit from a base animation (e.g., `hand-holding-walk` inheriting `walk` and overriding only affected body-part clips/parameters).
- **Step 5.2 — Deterministic Object Deformation**: Deformable props/furniture (couches, beds, cushions) driven by deterministic character proximity + optional `weight` metadata via contact-zone blendshapes or vertex-displacement shaders.
- **Step 5.3 — UI Improvements & Additional Themes**: Visual polish, custom vector icons, high-DPI refinements, and Light / High-Contrast / custom themes built on top of `WorkspaceThemeManager`.
- **Step 5.4 — Starter Demo Analysis & Animation Polish**: Audit and refine Starter Demo choreography and built-in CC0 animation clips to smooth transitions and poses.

> **Release Verification:** Automated releases publish `SHA256SUMS.txt`, optional GPG signatures (`SHA256SUMS.txt.asc`), and GitHub Build Provenance Attestations — see [docs/export-and-packaging.md](docs/export-and-packaging.md) for verification instructions and Windows/macOS first-launch notes.

## Technology Stack
- **Engine**: Godot 4.8+ (.NET)
- **Languages**: C# (.NET 10) primary + C++ (GDExtension) for future native modules
- **Architecture**: Pure-C# decoupled domain core (`src/ModularRender.Core`) + Godot 4 `.NET` editor/runtime (`src/ModularRender.App`) + native C++ modules (`src/native`)
- **Platforms**: Linux (`x86_64`), Windows (`x86_64`), and macOS (`arm64`)

## Repository Layout
- `src/ModularRender.Core/` — Engine-agnostic C# domain library (modular animation schema, compatibility graph, solver, timeline compiler, SpringBone & XPBD Ragdoll physics, VRM/MMD parsers, prop steering & Contact IK, pose continuity, lip-sync, ZIP packaging, FFmpeg CLI encoder, CLI parser).
- `src/ModularRender.Core.Tests/` — Automated xUnit tests for `ModularRender.Core`.
- `src/ModularRender.App/` — Godot 4 (.NET) desktop application (3D viewport, retractable dock shell, Asset Browser, Project Files dock, Node Graph editor, Compatibility Map, Timeline sequencer, Pack Creator, Character Import, Export dialog, Headless CLI runner).
- `src/native/` — Future C++ GDExtension modules.
- `assets/builtin-packs/` — Built-in CC0 3D characters and modular animation packs (`starter-humanoid`, `studio-expressive`).
- `assets/examples/` — Data-driven portable starter scenes (`starter_demo.mrender`).
- `docs/` — User and creator documentation ([Export, Headless CLI & Packaging](docs/export-and-packaging.md)).
- `.memory-bank/` — Project specifications, architecture notes, and development roadmap.

## Licensing
- **Source Code**: Licensed under the **GNU General Public License v3.0 (GPL-3.0)** — see [LICENSE](LICENSE).
  - **User Output Clarification**: Scenes, project files, images, and rendered videos you create with `modular-render` are **100% yours**. Using `modular-render` does not place your creative outputs under the GPL-3.0 license.
- **Built-in Assets** (`assets/builtin-packs/`): Dedicated to the public domain under **CC0 1.0 Universal** — see [ASSETS_LICENSE.md](ASSETS_LICENSE.md). You may use, modify, and include built-in models and modular animations in personal or commercial renders and projects without attribution requirements.

## Development Setup
1. Install **.NET SDK 10+** and **Godot 4.8+ (.NET build)**.
2. Install **FFmpeg** (used for `MP4`/`WebM`/`MKV` video export; `PNG`/`EXR` export works without FFmpeg).
3. Open `src/ModularRender.App/project.godot` in **Godot 4 (.NET)** once so Godot registers its local `GodotSharp/Tools/nupkgs` NuGet source *(or pass `--source <path-to-GodotSharp/Tools/nupkgs>` to `dotnet restore` if building from CLI before opening Godot)*.
4. Build and test the solution:
   ```bash
   dotnet build ModularRender.sln --configuration Release
   dotnet test src/ModularRender.Core.Tests/ModularRender.Core.Tests.csproj --configuration Release
   ```
5. Run a headless CLI render smoke test:
   ```bash
   godot-mono --headless --path src/ModularRender.App -- \
     --render demo --out /tmp/demo.mp4 --fps 30 --width 1280 --height 720 --lookbook anime_cel
   ```
