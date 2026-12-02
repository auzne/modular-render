# modular-render

An open-source, cross-platform 3D rendering and scene-creation studio featuring built-in modular animations and character models. Build full 3D scenes without scripting using a **Node Graph + Timeline Hybrid** workflow.

## Key Features (Planned)
- **No-Code Scene Creation**: Chain modular animations visually in a Node Graph (with automatic `enter`/`exit` transitions, multi-point `neutral_points` switching, and crossfading) and coordinate characters, cameras, lights, and audio on a synchronized Timeline.
- **Versatile Rendering Tiers**:
  - **Lightweight / Stylized**: Toon, low-poly, and anime-friendly shaders for modest hardware.
  - **Real-Time PBR**: Fast viewport previews and video export powered by Godot 4.
  - **Offline Photorealistic Path-Tracing (Future)**: Engine-agnostic scene architecture built to support optional offline path-tracing bridges (e.g., headless Blender Cycles).
- **Deterministic Outputs**: Real-time interactive playback, `PNG`/`EXR` image sequences, and `MP4`/`WebM`/`MKV` video export via FFmpeg (with 3D scene/animation export planned for a future phase).
- **Built-in Assets & Extensibility**: Ships with built-in modular animations and characters using glTF 2.0 + `SkeletonProfileHumanoid` (abstracted for future VRM support), with custom asset import and a community pack ecosystem planned.
- **Platforms**: Linux and Windows first; macOS secondary.

## Technology Stack
- **Engine**: Godot 4 (.NET)
- **Languages**: C# (.NET 10) primary + C++ (GDExtension) for native modules
- **Architecture**: Pure-C# decoupled domain core (`src/ModularRender.Core`) + Godot 4 `.NET` editor/runtime (`src/ModularRender.App`) + native C++ modules (`src/native`)

## Repository Layout
- `src/ModularRender.Core/` — Engine-agnostic C# domain library (modular animation schema, transition resolver, graph compiler, project serializer).
- `src/ModularRender.Core.Tests/` — Automated xUnit tests for `ModularRender.Core`.
- `src/ModularRender.App/` — Godot 4 (.NET) desktop application (3D viewport, Node Graph editor, Timeline sequencer, rendering/export UI).
- `src/native/` — Future C++ GDExtension modules.
- `assets/builtin-packs/` — Built-in CC0 3D characters and modular animation packs.
- `memory-bank/` — Project specifications, architecture notes, and development roadmap.

## Licensing
- **Source Code**: Licensed under the **GNU General Public License v3.0 (GPL-3.0)** — see [LICENSE](LICENSE).
  - **User Output Clarification**: Scenes, project files, images, and rendered videos you create with `modular-render` are **100% yours**. Using `modular-render` does not place your creative outputs under the GPL-3.0 license.
- **Built-in Assets** (`assets/builtin-packs/`): Dedicated to the public domain under **CC0 1.0 Universal** — see [ASSETS_LICENSE.md](ASSETS_LICENSE.md). You may use, modify, and include built-in models and modular animations in personal or commercial renders and projects without attribution requirements.

## Development Setup
1. Install **.NET SDK 10+** and **Godot 4.7+ (.NET build)**.
2. Install **FFmpeg** (used for video export in Phase 2+).
3. Open `src/ModularRender.App/project.godot` in **Godot 4 (.NET)** once so Godot registers its local `GodotSharp/Tools/nupkgs` NuGet source *(or pass `--source <path-to-GodotSharp/Tools/nupkgs>` to `dotnet restore` if building from CLI before opening Godot)*.
4. Build and test the solution:
   ```bash
   dotnet build ModularRender.sln
   dotnet test ModularRender.sln
   ```
