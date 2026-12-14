# modular-render

An open-source, cross-platform 3D rendering and scene-creation studio featuring built-in modular animations and character models. Build full 3D scenes without scripting using a **Node Graph + Timeline Hybrid** workflow.

> **Current Status:** **v0.17.0 (Phase 3 Complete — VRM 0.x/1.0, Native MMD `.pmx`/`.pmd` & Autodesk `.fbx` Support, Deterministic SpringBone Hair/Cloth & XPBD Articulated Ragdoll Physics, Timed Part/Physics Cues, Multi-Layer Compositing, Direct Timeline Animation Placement, Audio Lip-Sync, Prop Anchors & Contact IK, Custom Props & Scenery Import, Blender-Style `G`/`R`/`S` Viewport Transforms, Persistent Asset Libraries, Async GPU-Accelerated Video Export, Software-Wide Settings, Asset Browser & Project Files Dock, and macOS Universal Builds)** — see [CHANGELOG.md](CHANGELOG.md) and [memory-bank/roadmap.md](memory-bank/roadmap.md).

## Key Features
- **No-Code Modular Animation Graph**: Chain modular animations visually in a Godot `GraphEdit` with automatic `enter`/`exit` transitions, multi-point `neutral_points` switching, crossfade blending, creator-defined typed animation parameters (`float`/`bool`/`enum`), atomic clipboard (`Ctrl/Cmd+C/V/X/D`), and project-wide Undo/Redo.
- **Smart Auto-Connector, Pose Continuity & Visual Compatibility Map**: Browse valid group connections on an interactive directed graph, automatically bridge incompatible stances via shortest-path or seeded Random Bridge (with tag constraints and **Expand into Nodes**), inspect automated **Pose Continuity** quality badges (`Smooth` / `Minor Pop` / `Hard Cut`), and tune seams live with translucent **Amber/Cyan Transition Ghost** onion-skin previews (`O`).
- **Multi-Layer Timeline Sequencer & Audio Auto Lip-Sync**: Coordinate multiple characters with ordered `BodyPartMask` timeline layers (upper-body/facial compositing over locomotion with `BODY_PART_CONFLICT` diagnostics), audio tracks with deterministic **Auto Lip-Sync** (pure-C# WAV envelope analyzer + Rhubarb Lip Sync JSON cues driving VRM/ARKit/Oculus/MMD vowel morphs or jaw/head fallback), and **Director Assist** smart cameras (*Establishing Wide*, *Medium Tracking*, *Over-the-Shoulder*, *Close-Up Portrait*, *Hero Orbit*) targeting posed `Head`/`Chest` bones with smooth free-orbit handoff (`C`).
- **Prop Interaction Anchors, Analytical Contact IK & Multi-Character Sync**: Place interactive studio props (*Chair*, *Stool*, *Table*, *Door*) with automatic approach/exit steering and seated pelvis + 2-bone limb Contact IK, synchronize character pairs (e.g., *Hand-Hold Walk*) with live midpoint Hand Contact IK, import Blender **`.glb`/`.gltf` Scenery**, and position characters/props directly in the 3D viewport using Blender-style **`G` (Move)** and **`R` (Rotate)** transforms with axis locks.
- **Multi-Format Character Rigging & Costume/Mesh Visibility**: Ships with CC0 humanoid characters and modular animation packs (`starter-humanoid`, `studio-expressive`) plus native runtime import for **glTF 2.0 (`.glb`/`.gltf`)**, **VRM 0.x & 1.0 (`.vrm`)**, and pure-C# **MMD (`.pmx`/`.pmd`)** — with 30-bone fingers/toes, PMX D-bone inheritance, A/T-pose bind alignment, persistent imported characters library, baseline **Mesh Part Visibility** toggles (including MMD material morph presets), and timestamped **Part / Physics Cues** along the timeline.
- **Deterministic SpringBone Hair/Cloth & Articulated Ragdoll Physics**: Pure-C# fixed-timestep **Verlet SpringBone** secondary motion (with per-group/per-chain toggles, wind, colliders, and joint limits) and **XPBD Articulated Humanoid Ragdoll** spans (inherited bone velocities, directional knockback impulses, active-ragdoll muscle tone, recovery blend-out, floor/prop/scenery collisions, and SpringBone hair/cloth layered on top of ragdoll poses) — all auto-baked into a shared zero-allocation `BakedBonePoseCache` for bit-identical scrubbing and export.
- **Instant Runtime Stylized ↔ Real-Time PBR Switching**: Flip live between **Lightweight / Stylized** (*Anime Cel + Ink Outlines*, *Clay Mannequin*) and **Real-Time PBR** (*Soft Studio PBR*, *Golden Hour Rim*, *High-Contrast Noir*) **Lookbook Studio Presets** without restarting.
- **Retractable Studio Docks, Asset Browser, Files Dock & Pack Creator**: Visual Studio–style retractable/movable dock layout with isolated live 3D **Asset Browser** previews, **Project Files** dock (with grouped MMD sibling textures), **Diagnostics (Problems)** & **Notifications** docks, and an in-app **Pack Creator & Validator** for authoring `.mrpack` / `.mranim` bundles.
- **Deterministic Export, Portable Archives & Headless CLI `--render` Mode**: Save portable `.mrender` ZIP projects (built-in-referenced + custom-embedded by default, or **Save Self-Contained / Bundle All**), and export `PNG` (8-bit), `EXR` (HDR linear), or FFmpeg-piped `MP4`, `WebM`, and `MKV` (`Ctrl/Cmd+E`) interactively or via headless CLI. See [docs/export-and-packaging.md](docs/export-and-packaging.md).

## Upcoming (Phase 4 Roadmap)
- **Workspace UI Modularization** *(Completed — Step 4.0)*
- **Character-to-Character Contact Physics** *(Completed — Step 4.1)*
- **Soft-Tissue / Flesh Physics** (Step 4.2 — deterministic spring-mass breast, glute & body jiggle baking into `BakedBonePoseCache` with auto-discovered rig bones and contact compression)
- **Custom Shaders (`.gdshader`)** (Step 4.3 — runtime material overrides, next-pass overlays, post-processing, and auto-parsed uniform inspectors)
- **3D Scene & Animation Export** (Step 4.4 — `glTF`, `USD`, `FBX` for Blender, Unreal, Unity, etc.)
- **Offline Photorealistic Render Bridge** (Step 4.5 — headless Blender Cycles integration refining Contact IK, SpringBone, Soft-Tissue, and Ragdoll caches)
- **Liquid Simulation Support** (Step 4.6 — shader-driven surfaces, baked Mantaflow caches, and optional native C++ GDExtension SPH/FLIP solver)

> **Release Verification:** Automated releases publish `SHA256SUMS.txt`, optional GPG signatures (`SHA256SUMS.txt.asc`), and GitHub Build Provenance Attestations — see [docs/export-and-packaging.md](docs/export-and-packaging.md) for verification instructions and Windows/macOS first-launch notes.

## Technology Stack
- **Engine**: Godot 4.8+ (.NET)
- **Languages**: C# (.NET 10) primary + C++ (GDExtension) for future native modules
- **Architecture**: Pure-C# decoupled domain core (`src/ModularRender.Core`) + Godot 4 `.NET` editor/runtime (`src/ModularRender.App`) + native C++ modules (`src/native`)
- **Platforms**: Linux (`x86_64`), Windows (`x86_64`), and macOS Universal (`arm64` + `x86_64`)

## Repository Layout
- `src/ModularRender.Core/` — Engine-agnostic C# domain library (modular animation schema, compatibility graph, solver, timeline compiler, SpringBone & XPBD Ragdoll physics, VRM/MMD parsers, prop steering & Contact IK, pose continuity, lip-sync, ZIP packaging, FFmpeg CLI encoder, CLI parser).
- `src/ModularRender.Core.Tests/` — Automated xUnit tests for `ModularRender.Core`.
- `src/ModularRender.App/` — Godot 4 (.NET) desktop application (3D viewport, retractable dock shell, Asset Browser, Project Files dock, Node Graph editor, Compatibility Map, Timeline sequencer, Pack Creator, Character Import, Export dialog, Headless CLI runner).
- `src/native/` — Future C++ GDExtension modules.
- `assets/builtin-packs/` — Built-in CC0 3D characters and modular animation packs (`starter-humanoid`, `studio-expressive`).
- `assets/examples/` — Data-driven portable starter scenes (`starter_demo.mrender`).
- `docs/` — User and creator documentation ([Export, Headless CLI & Packaging](docs/export-and-packaging.md)).
- `memory-bank/` — Project specifications, architecture notes, and development roadmap.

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
