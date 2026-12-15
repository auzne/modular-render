# modular-render

An open-source, cross-platform 3D rendering and scene-creation studio featuring built-in modular animations and character models. Build full 3D scenes without scripting using a **Node Graph + Timeline Hybrid** workflow.

> **Current Status:** **v0.21.0 (Phases 0–5 Complete — Stable 1.0 Release)** — Complete **Node Graph + Timeline Hybrid** 3D animation & rendering studio featuring Vertical Scene Flow Graphs with Animation Inheritance, Deterministic Object Deformation, Coupled Multi-Character Contact Physics, Soft-Tissue / Flesh Physics, SpringBone Hair/Cloth, XPBD Articulated Ragdoll, Custom `.gdshader` Materials & Post-Processing, Deterministic Liquid Surfaces & Mantaflow/Alembic Liquid Caches, Native `glTF`/`OpenUSD`/`FBX` 3D Scene Export, Headless Blender Cycles Offline Path-Tracing Bridge, VRM 0.x/1.0 & Native Pure-C# MMD (`.pmx`/`.pmd`/`.vpd`/`.vmd`), Native `.fbx`, Sculpted CC0 Built-In Characters & 19 Modular Animations, Dark & Light Studio Themes, Chrome-Style Integrated Window Controls, Fullscreen Scene Viewer, English & Brazilian Portuguese Localization, Async GPU Video Export, and Signed Linux/Windows/macOS `arm64` Builds — see [CHANGELOG.md](CHANGELOG.md) and [.memory-bank/roadmap.md](.memory-bank/roadmap.md).

## Key Features
- **Vertical No-Code Modular Animation Graph & Animation Inheritance**: Chain modular animations top-to-bottom in a custom vertical **Scene Flow Graph** (`SceneFlowGraphEdit`) with top/bottom ports, grid snapping (`Alt` temporary invert), automatic `enter`/`exit` transitions, multi-point `neutral_points` switching, **Animation Inheritance** (`inherits_from` intra-pack/cross-pack + selective body-part `clip_overrides`), crossfade blending, creator-defined typed animation parameters (`float`/`bool`/`enum`), atomic clipboard (`Ctrl/Cmd+C/V/X/D`), and project-wide Undo/Redo.
- **Smart Auto-Connector, Pose Continuity & Visual Compatibility Map**: Browse valid group connections on an interactive directed graph (with persistent Split/Graph/List, Expand, and bounding-box Fit preferences), automatically bridge incompatible stances via shortest-path or seeded Random Bridge (with tag constraints and **Expand into Nodes**), inspect automated **Pose Continuity** quality badges (`Smooth` / `Minor Pop` / `Hard Cut`), and tune seams live with translucent **Amber/Cyan Transition Ghost** onion-skin previews (`O`).
- **Multi-Layer Timeline Sequencer, Transform Cues & Audio Auto Lip-Sync**: Coordinate multiple characters with ordered `BodyPartMask` timeline layers (upper-body/facial compositing over locomotion with `BODY_PART_CONFLICT` diagnostics), instantaneous **`SceneTransformCue`s** (`↳ Transform`), audio tracks with deterministic **Auto Lip-Sync** (pure-C# WAV envelope analyzer + Rhubarb Lip Sync JSON cues driving VRM/ARKit/Oculus/MMD vowel morphs or jaw/head fallback), and **Director Assist** smart cameras (*Establishing Wide*, *Medium Tracking*, *Over-the-Shoulder*, *Close-Up Portrait*, *Hero Orbit*) targeting posed `Head`/`Chest` bones with smooth free-orbit handoff (`C`).
- **Prop Anchors, Object Deformation, Contact IK & Multi-Character Sync**: Place interactive studio props (*Chair*, *Stool*, *Table*, *Door*, *Couch*, *Bed*, *Cushion*) and custom `.glb`/`.gltf`/`.fbx` props/scenery with automatic approach/exit steering, seated pelvis + 2-bone limb Contact IK, **Deterministic Object Deformation** driven by multi-bone contact & character `WeightKg` (BlendShapes or Gaussian crater + rim-bulge `.gdshader` with glTF/USD/FBX/Cycles export parity), **Multi-Character Sync** locks (e.g., *Hand-Hold Walk*) with live midpoint Hand Contact IK, and Blender-style **`G` (Move) / `R` (Full 3D Rotate) / `S` (Scale)** viewport transforms with axis locks.
- **Multi-Format Character Rigging, Built-In CC0 Library & Costume/Mesh Visibility**: Ships with 4 sculpted CC0 humanoid characters (`humanoid_mannequin`, `stylized_hero`, `chibi_companion`, `studio_robot` with facial/lip-sync morphs) and 19 biomechanically grounded CC0 modular animations (`starter-humanoid`, `studio-expressive`, plus a standalone 4-character full-feature showcase at `assets/examples/starter_demo.mrender`), alongside native runtime import for **glTF 2.0 (`.glb`/`.gltf`)**, **Autodesk FBX (`.fbx`)**, **VRM 0.x & 1.0 (`.vrm`)**, and pure-C# **MMD (`.pmx`/`.pmd` models + `.vpd`/`.vmd` poses & motions)** — with 30-bone fingers/toes, PMX D-bone inheritance, A/T-pose bind alignment, dry-run **Recursive Folder Import**, persistent asset libraries with **Rename** & missing-asset **Locate...**, baseline **Mesh Part Visibility** toggles, and timestamped **Part / Physics Cues**.
- **Deterministic Physics Suite & Liquid Simulation**: Pure-C# fixed-timestep **Verlet SpringBone** hair/cloth, **XPBD Articulated Ragdoll** spans (inherited velocities, directional knockback, active-ragdoll muscle tone, recovery blend-out, floor/prop/scenery collisions), coupled multi-character **Contact Physics** (bumps, localized active recoil, full knockdowns), and **Soft-Tissue / Flesh Physics** (auto-discovered jiggle bones + boneless blendshape/shader fallback) — all auto-baked into a shared zero-allocation `BakedBonePoseCache` for bit-identical scrubbing and export — plus deterministic Gerstner/character-ripple **Liquid Surfaces** (Clear Pool, Ocean, Calm Pond, Anime Water, Molten Lava) and imported **Mantaflow `.glb` sequence / Alembic `.abc` Liquid Caches** with native Cycles water & Alembic support.
- **Instant Stylized ↔ PBR Lookbooks & Custom Shaders (`.gdshader`)**: Flip live between **Lightweight / Stylized** (*Anime Cel + Ink Outlines*, *Clay Mannequin*) and **Real-Time PBR** (*Soft Studio PBR*, *Golden Hour Rim*, *High-Contrast Noir*) **Lookbook Studio Presets** without restarting, and layer runtime-compiled **`.gdshader`** material overrides, next-pass overlays, and stacked full-screen post-processing (with 7 built-in templates, auto-parsed uniform Inspector controls, and an in-app `CodeEdit` shader editor).
- **Modern Studio Shell, Dark & Light Themes, Fullscreen Viewer & Localization**: Retractable/movable dock layout with detached **Timeline Properties**, isolated live 3D **Asset Browser** previews, **Project Files**, **Diagnostics**, & **Notifications** docks, in-app **Pack Creator & Validator**, built-in **Dark Studio** & **Light Studio** themes with zero-restart live switching, procedural SVG icons, **Chrome-style integrated window title bar**, searchable/resizable **Settings** overlay (`Ctrl/Cmd+,`), non-destructive **Fullscreen Scene Viewer** (`F11` / `H`), and complete **English (`en`) + Brazilian Portuguese (`pt-BR`)** localization.
- **Deterministic Export, 3D Scene Export, Offline Blender Cycles & Headless CLI Mode**: Save portable `.mrender` ZIP projects, export deterministic `PNG`/`EXR` sequences or async GPU-accelerated `MP4`/`WebM`/`MKV` video (`Ctrl/Cmd+E`), export complete baked 3D scenes to **`glTF 2.0` (`.glb`/`.gltf`), `OpenUSD` (`.usda`/`.usdz`), and `Binary FBX 7.4` (`.fbx`)** (GUI & CLI `--export-3d`), or render cinematic photorealistic path-traced shots via the **Headless Blender Cycles Bridge** (`--render --engine cycles`) with GPU auto-probing, GPU OIDN/OptiX denoising, AgX color management, and optional `.blend` export. See [docs/export-and-packaging.md](docs/export-and-packaging.md).

## Post-1.0 Roadmap & Backlog
All planned v1.0.0 milestones (**Phases 0–5**) are complete. Future post-1.0 backlog directions tracked in [.memory-bank/roadmap.md](.memory-bank/roadmap.md) include:
- **AI Toolkit / MCP Server (`ModularRender.Mcp`)**: Pure-C# MCP server & CLI/SDK enabling AI agents to inspect packs, author `.mrender` scenes from prompts, validate timelines, and trigger headless `--render` / `--export-3d` jobs.
- **High-Contrast Theme & Custom JSON Theme Editor**: Accessibility-focused High-Contrast palette and importable/exportable JSON studio themes.
- **Creator Documentation & GitHub Wiki**: End-to-end rigging, modular animation authoring, and studio workflow guides.
- **Community Pack Repository & Translations**: Discoverable `.mrpack`/`.mranim` sharing and additional community locale catalogs.

> **Release Verification:** Automated releases publish `SHA256SUMS.txt`, optional GPG signatures (`SHA256SUMS.txt.asc`), and GitHub Build Provenance Attestations — see [docs/export-and-packaging.md](docs/export-and-packaging.md) for verification instructions and Windows/macOS first-launch notes.

## Technology Stack
- **Engine**: Godot 4.8+ (.NET)
- **Languages**: C# (.NET 10) primary + C++ (GDExtension) for future native modules
- **Architecture**: Pure-C# decoupled domain core (`src/ModularRender.Core`) + Godot 4 `.NET` editor/runtime (`src/ModularRender.App`) + native C++ modules (`src/native`)
- **Platforms**: Linux (`x86_64`), Windows (`x86_64`), and macOS (`arm64`)

## Repository Layout
- `src/ModularRender.Core/` — Engine-agnostic C# domain library (modular animation schema & inheritance, compatibility graph, solver, timeline compiler, SpringBone/Ragdoll/Contact/Soft-Tissue/Object-Deformation/Liquid models & solvers, custom shader parser, VRM/MMD parsers, prop steering & Contact IK, pose continuity, lip-sync, ZIP packaging, `OpenUSD`/`FBX` writers, Blender Cycles bridge, FFmpeg CLI encoder, CLI parsers, localization).
- `src/ModularRender.Core.Tests/` — Automated xUnit tests for `ModularRender.Core`.
- `src/ModularRender.App/` — Godot 4 (.NET) desktop application (3D viewport, retractable dock shell, Chrome-style window chrome, Fullscreen Scene Viewer, Dark/Light Studio themes, Asset Browser, Project Files dock, vertical Scene Flow Graph, Compatibility Map, Timeline sequencer, detached Properties Inspector, Pack Creator, Character Import, Settings overlay, Export & 3D Export dialogs, Headless CLI runner, `en`/`pt-BR` locales).
- `src/native/` — Future C++ GDExtension modules.
- `assets/builtin-packs/` — Built-in CC0 3D characters and modular animation packs (`starter-humanoid`, `studio-expressive`).
- `assets/examples/` — Optional standalone portable showcase scenes (`starter_demo.mrender`).
- `docs/` — Documentation hub ([docs/README.md](docs/README.md)) and [Export, 3D Scene Export, Headless CLI & Packaging](docs/export-and-packaging.md).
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
     --render assets/examples/starter_demo.mrender --out /tmp/demo.mp4 --fps 30 --width 1280 --height 720 --lookbook anime_cel
   ```
