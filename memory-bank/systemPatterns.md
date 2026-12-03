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
5. **Command-Driven Editing (Undo/Redo from Day 1)**: Model all `SceneFlowGraph` and `Timeline` mutations as reversible commands (or immutable snapshots) in `ModularRender.Core` starting in Phase 1 so Undo/Redo is rock-solid across the entire application.
6. **Cross-Platform / macOS-Friendly Habits**: Even while prioritizing Linux & Windows in Phases 1–2, always use `Path.Combine`/`user://`, Godot's `CommandOrControl` shortcuts, and PATH/user-configured `ffmpeg` discovery so adding experimental macOS (`arm64`) CI & builds in Phase 3 requires minimal rework.

## Proposed Repository Structure

```text
modular-render/
├── LICENSE                         # GPL-3.0 (code) + user-output clarification
├── ASSETS_LICENSE.md               # CC0 1.0 (Public Domain) for built-in 3D models & animations
├── AGENTS.md                       # Project memory & workflow rules
├── memory-bank/                    # Persistent project context
├── src/
│   ├── ModularRender.Core/         # Pure C# (.NET 10): animation schema, compatibility graph, solver, packaging, serializer
│   ├── ModularRender.Core.Tests/   # xUnit tests for transitions, neutral points, validation, serialization
│   ├── ModularRender.App/          # Godot 4 (.NET) project: viewport, Node Graph UI, Timeline UI, runtime playback
│   └── native/                     # C++ GDExtension modules (FFmpeg encoder, EXR/high-bit-depth I/O, future render bridges)
├── assets/
│   └── builtin-packs/              # Built-in character models & modular animation packs (glTF 2.0 + manifests)
└── docs/                           # User & creator documentation (pack format, rigging guide)
```

## Core Subsystems

### 1. Animation Compatibility Graph, Auto-Connector & Compiler (`ModularRender.Core`)
- **Animation Compatibility Graph**: Automatically indexes every loaded pack's `group_id`, `parent_groups`, and `entry_stance`/`exit_stance` into a directed transition map.
- **Smart Auto-Connector**: Resolves incompatible links in a character's Scene Flow Graph using BFS/Dijkstra shortest-path search or a **seeded Random Bridge** (default live smart bridge searching simple paths only, with reroll, tag constraints, a user-configurable **`max_hops` parameter defaulting to `3`**, deterministic seed for scrubbing/export, and an **"Expand into Nodes"** action). Stance/state routing stays separate from 3D spatial orientation alignment.
- **Graph Compiler**: Takes a character's **Scene Flow Graph** (nodes, built-in/custom parameters like `speed`/`mirror`/neutral-point overrides, motion paths, resolved bridges) and compiles it into a deterministic **Compiled Animation Track** (resolved sequence of `enter`, `main`, `exit`, and crossfade segments with exact timestamps) for the Timeline.
- **Unified Portable Packaging**:
  - **`.mranim` / `.mrpack`**: Unified ZIP archive (`manifest.json` + `.glb` clips + optional thumbnail) where `.mranim` is a single-animation `.mrpack`.
  - **`.mrender` Project File**: ZIP container (`project.json` + assets) that references built-in packs by ID + version while embedding custom imported assets by default, with an optional **"Save Self-Contained (Bundle All Assets)"** export mode.

### 2. Node Graph + Timeline Hybrid (`ModularRender.App`)
- **Scene Flow Graph Panel** (Godot `GraphEdit`/`GraphNode`): Per-character visual authoring of modular animation chains, per-node parameters, smart bridges (with expand/reroll), and transition overrides.
- **Animation Compatibility Map / Spawner**: Visual browser over the global Animation Compatibility Graph to explore valid group connections and spawn animation nodes into the Scene Flow Graph.
- **Timeline Panel**: Multi-track sequencer synchronizing:
  - Character tracks (displaying compiled animation blocks from each character's Scene Flow Graph)
  - Camera tracks (cuts, smooth paths, FOV/DOF keyframes, and **"Director Assist" Smart Camera Presets** auto-targeting character `Head`/`Chest` bones)
  - Lighting & Environment tracks (sun angle, 1-click **"Lookbook" Studio Presets**, stylized vs. PBR look)
  - Audio tracks (dialogue, music, SFX, plus Phase 3 **Audio-Driven Auto Lip-Sync**)
- **3D Viewport**: Interactive camera, transform/path gizmos, live real-time PBR/stylized preview, Phase 2 **Transition Ghost / Onion-Skin Preview**, plus Phase 3–4 **Prop Interaction Anchors**, **Contact IK** (height/prop contact adjustments), and deterministic cached **Hair/SpringBone Simulation** (model-defined spring bones + software solver).

### 3. Rendering & Export Pipeline (3 Modes)
- **Instant Runtime Preset Switching (Vulkan Forward+)**: Switch live between **Lightweight / Stylized Mode** (built-in toon/cel, flat/low-poly, outline shaders, low-overhead lighting) and **Real-Time PBR Mode** (full PBR lighting, GI, reflections, post-processing) via 1-click **"Lookbook" Studio Presets** without restarting the app. *(Optional `--rendering-method gl_compatibility` OpenGL fallback is low priority.)*
- **Deterministic Frame Capture & Headless CLI Render Mode**: Steps the compiled timeline frame-by-frame at target FPS (e.g., 24/30/60) either interactively or via `--render <scene.mrender>` headless CLI mode in Lightweight/Stylized or Real-Time PBR mode, rendering into:
  - Image sequences: `PNG` (8/16-bit) and `EXR` (HDR linear) natively via Godot 4 (`Image.SavePng()` / `Image.SaveExr()`).
  - Video containers: `MP4` (H.264/H.265), `WebM` (VP9/AV1), `MKV` via an `IVideoEncoder` abstraction backed initially by **FFmpeg CLI raw-frame piping (`stdin`)** (optionally extensible with a C++ `libav` GDExtension backend later).
- **Offline Photorealistic Path-Tracing Mode (Future)**: Exports the engine-agnostic scene + baked skeletal animation frames to headless **Blender Cycles** (or native C++ path-tracer) for cinematic photorealistic renders.
