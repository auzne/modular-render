# System Architecture & Patterns

## Architectural Principles
1. **Engine-Agnostic Core Domain**: Keep the modular animation schema, transition graph compiler/validator, timeline model, and project serializer in a **pure C# library** (`ModularRender.Core`) with zero Godot dependencies.
   - Enables fast automated unit testing (`dotnet test`).
   - Makes future features (headless Blender Cycles render bridge, `glTF`/`USD` export, CLI batch rendering) straightforward without rewriting domain logic.
2. **Swappable Character/Rig Layer**: Abstract character loading and skeletal retargeting behind an interface (`ICharacterRigAdapter`).
   - Phase 1 implementation: **glTF 2.0 + Godot `SkeletonProfileHumanoid`**.
   - Future evolution: Add or pivot to **VRM** without changing the animation graph or timeline systems.
3. **Pack-Based Content Architecture**: Built-in animations and characters use the exact same package manifest structure as future user-imported assets and community marketplace packs.
4. **Deterministic Playback & Export**: Timeline evaluation is driven by explicit time (`t` in seconds / fixed frame index) rather than frame-rate-dependent delta accumulation, ensuring reproducible scrubbing, real-time preview, and frame-accurate offline video/image-sequence rendering.

## Proposed Repository Structure

```text
modular-render/
├── LICENSE                         # GPL-3.0 (code) + user-output clarification
├── ASSETS_LICENSE.md               # CC0 1.0 (Public Domain) for built-in 3D models & animations
├── AGENTS.md                       # Project memory & workflow rules
├── memory-bank/                    # Persistent project context
├── src/
│   ├── ModularRender.Core/         # Pure C# (.NET 8): animation schema, graph solver, timeline model, serializer
│   ├── ModularRender.Core.Tests/   # xUnit tests for transitions, neutral points, validation, serialization
│   ├── ModularRender.App/          # Godot 4 (.NET) project: viewport, Node Graph UI, Timeline UI, runtime playback
│   └── native/                     # C++ GDExtension modules (FFmpeg encoder, EXR/high-bit-depth I/O, future render bridges)
├── assets/
│   └── builtin-packs/              # Built-in character models & modular animation packs (glTF 2.0 + manifests)
└── docs/                           # User & creator documentation (pack format, rigging guide)
```

## Core Subsystems

### 1. Animation Graph Compiler (`ModularRender.Core`)
- Takes a user's visual **Node Graph** (linked modular animation nodes, loop counts/durations, per-node neutral-point overrides, blend overrides, motion paths).
- Validates transitions (`group_id`, `parent_groups`, `entry_stance`/`exit_stance`).
- Compiles the graph into a deterministic **Compiled Animation Track** (resolved sequence of `enter`, `main`, `exit`, and crossfade segments with exact timestamps) that can be scrubbed cleanly on the Timeline!

### 2. Node Graph + Timeline Hybrid (`ModularRender.App`)
- **Node Graph Panel** (Godot `GraphEdit`/`GraphNode`): Per-character visual authoring of modular animation chains, transition overrides, and parameters.
- **Timeline Panel**: Multi-track sequencer synchronizing:
  - Character tracks (displaying compiled animation blocks from each character's Node Graph)
  - Camera tracks (cuts, smooth paths, FOV/DOF keyframes)
  - Lighting & Environment tracks (sun angle, presets, stylized vs. PBR look)
  - Audio tracks (dialogue, music, SFX)
- **3D Viewport**: Interactive camera, transform/path gizmos, live real-time PBR/stylized preview.

### 3. Rendering & Export Pipeline (3 Modes)
- **Lightweight / Stylized Mode**: Built-in toon/cel, flat/low-poly, and outline shaders on Godot 4's Compatibility (OpenGL) / Mobile paths so scenes run fast on lower-end hardware and fit anime/stylized workflows.
- **Real-Time PBR Mode**: Godot 4 Forward+ (Vulkan) PBR lighting, GI, reflections, and post-processing for fast high-quality previews and renders.
- **Deterministic Frame Capture**: Steps the compiled timeline frame-by-frame at target FPS (e.g., 24/30/60) in either Lightweight/Stylized or Real-Time PBR mode, rendering into:
  - Image sequences: `PNG` (8/16-bit) and `EXR` (HDR linear) natively via Godot 4 (`Image.SavePng()` / `Image.SaveExr()`).
  - Video containers: `MP4` (H.264/H.265), `WebM` (VP9/AV1), `MKV` via an `IVideoEncoder` abstraction backed initially by **FFmpeg CLI raw-frame piping (`stdin`)** (optionally extensible with a C++ `libav` GDExtension backend later).
- **Offline Photorealistic Path-Tracing Mode (Future)**: Exports the engine-agnostic scene + baked skeletal animation frames to headless **Blender Cycles** (or native C++ path-tracer) for cinematic photorealistic renders.
