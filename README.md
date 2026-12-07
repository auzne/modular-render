# modular-render

An open-source, cross-platform 3D rendering and scene-creation studio featuring built-in modular animations and character models. Build full 3D scenes without scripting using a **Node Graph + Timeline Hybrid** workflow.

> **Current Status:** **v0.9.3 Alpha (Phase 3 — Step 3.3.5: Character & Scenery Import, 30-Bone Fingers/MMD Rigging, Blender Viewport Transforms, Body Types & Steering/Stance Fixes)** — see [CHANGELOG.md](CHANGELOG.md) and [memory-bank/roadmap.md](memory-bank/roadmap.md).

## Key Features (Available in Alpha)
- **No-Code Modular Animation Graph**: Chain modular animations visually in a Godot `GraphEdit` with automatic `enter`/`exit` transitions, multi-point `neutral_points` switching, crossfade blending, creator-defined typed animation parameters (`float`/`bool`/`enum`), and project-wide Undo/Redo.
- **Smart Auto-Connector & Visual Compatibility Map**: Browse valid group connections on an interactive directed graph, automatically bridge incompatible stances via shortest-path or seeded Random Bridge (with tag constraints and **Expand into Nodes**), and tune seams live with translucent **Amber/Cyan Transition Ghost** onion-skin previews (`G`).
- **Multi-Track Timeline Sequencer & Director Assist Cameras**: Coordinate multiple 3D characters, audio tracks, and smart camera presets (*Establishing Wide*, *Medium Tracking*, *Over-the-Shoulder*, *Close-Up Portrait*, *Hero Orbit*) targeting posed `Head`/`Chest` bones with Rule-of-Thirds framing and smooth free-orbit handoff (`C`).
- **Instant Runtime Stylized ↔ Real-Time PBR Switching**: Flip live between **Lightweight / Stylized** (*Anime Cel + Ink Outlines*, *Clay Mannequin*) and **Real-Time PBR** (*Soft Studio PBR*, *Golden Hour Rim*, *High-Contrast Noir*) **Lookbook Studio Presets** without restarting.
- **Deterministic Export & Headless CLI `--render` Mode**: Export `PNG` (8-bit) and `EXR` (HDR linear) sequences natively via Godot 4, or pipe raw frames directly into FFmpeg for `MP4`, `WebM`, and `MKV` (`Ctrl/Cmd+E`) — interactively or headless via CLI. See [docs/export-and-packaging.md](docs/export-and-packaging.md).
- **Portable Project & Pack Archives**: Save/open portable `.mrender` ZIP projects (built-in-referenced + custom-embedded by default, or **Save Self-Contained / Bundle All**) and drag-and-drop `.mranim` / `.mrpack` animation bundles directly onto the window.
- **Built-in CC0 Starter Pack**: Ships with a CC0 humanoid mannequin and modular animation pack built on glTF 2.0 + `SkeletonProfileHumanoid` (abstracted behind `ICharacterRigAdapter` for future VRM support).

## Upcoming (Phase 3–4 Roadmap)
- Upper-body & facial animation layering + audio-driven auto lip-sync
- Prop interaction anchors ("Walk to Chair & Sit") & optional contact IK adjustments
- Automated pose continuity scoring, asset browser previews, and in-app pack authoring tools
- VRM evaluation, deterministic hair/SpringBone secondary motion, experimental macOS (`arm64`) builds, offline path-tracing bridge (e.g., headless Blender Cycles), and `glTF`/`USD`/`FBX` scene export

## Technology Stack
- **Engine**: Godot 4.7+ (.NET)
- **Languages**: C# (.NET 10) primary + C++ (GDExtension) for future native modules
- **Architecture**: Pure-C# decoupled domain core (`src/ModularRender.Core`) + Godot 4 `.NET` editor/runtime (`src/ModularRender.App`) + native C++ modules (`src/native`)
- **Platforms**: Linux (`x86_64`) and Windows (`x86_64`) alpha builds; experimental macOS (`arm64`) planned in Phase 3

## Repository Layout
- `src/ModularRender.Core/` — Engine-agnostic C# domain library (modular animation schema, compatibility graph, solver, timeline compiler, ZIP packaging, FFmpeg CLI encoder, CLI parser).
- `src/ModularRender.Core.Tests/` — Automated xUnit tests for `ModularRender.Core`.
- `src/ModularRender.App/` — Godot 4 (.NET) desktop application (3D viewport, Node Graph editor, Compatibility Map, Timeline sequencer, Export dialog, Headless CLI runner).
- `src/native/` — Future C++ GDExtension modules.
- `assets/builtin-packs/` — Built-in CC0 3D characters and modular animation packs.
- `docs/` — User and creator documentation ([Export, Headless CLI & Packaging](docs/export-and-packaging.md)).
- `memory-bank/` — Project specifications, architecture notes, and development roadmap.

## Licensing
- **Source Code**: Licensed under the **GNU General Public License v3.0 (GPL-3.0)** — see [LICENSE](LICENSE).
  - **User Output Clarification**: Scenes, project files, images, and rendered videos you create with `modular-render` are **100% yours**. Using `modular-render` does not place your creative outputs under the GPL-3.0 license.
- **Built-in Assets** (`assets/builtin-packs/`): Dedicated to the public domain under **CC0 1.0 Universal** — see [ASSETS_LICENSE.md](ASSETS_LICENSE.md). You may use, modify, and include built-in models and modular animations in personal or commercial renders and projects without attribution requirements.

## Development Setup
1. Install **.NET SDK 10+** and **Godot 4.7+ (.NET build)**.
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
