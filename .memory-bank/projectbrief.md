# Project Brief: modular-render

## Vision
An open-source 3D rendering and scene-creation studio featuring built-in CC0 modular animations and character models, enabling no-code 3D scene authoring via a **Node Graph + Timeline Hybrid** workflow (linking modular animations visually while coordinating characters, cameras, lights, VFX, and audio on a deterministic timeline).

## Core Scope
- **No-Code Authoring**: Vertical Scene Flow Graph for modular animations & smart transitions + multi-track Timeline for characters, cameras, lights, props, VFX, sceneries, and audio.
- **Community & Imported Assets**: Installs optional CC0 starter packs, characters, props, prefabs, and scenes via the multi-feed **Community Marketplace** (`auzne/modular-render-community`); imports custom characters (`.glb`/`.gltf`, `.fbx`, `.vrm`, `.pmx`/`.pmd`, `.dae`), motions/poses (`.bvh`, `.vmd`/`.vpd`, `.glb`/`.fbx`, webcam/video pose-to-BVH), props/sceneries, liquid caches, `.cube` LUTs, `.hdr`/`.exr` skyboxes, `.gdshader` shaders, and portable `.mranim`/`.mrpack` packs.
- **Three Rendering Tiers**:
  1. **Lightweight / Stylized 3D**: Fast NPR/cel/low-poly presets for modest hardware.
  2. **Real-Time PBR**: Godot 4 Forward+ viewport preview and quick video/sequence export.
  3. **Offline Path-Tracing**: Headless **Blender Cycles** bridge consuming baked `.glb` + `*.mrscene.json` sidecars.
- **Target Outputs**: Interactive playback; deterministic video (`MP4`, `WebM`, `MKV`) & image sequences (`PNG`, `EXR`) via GUI or headless CLI (`--render`, `--render-batch`); and baked 3D scene export (`glTF 2.0`, `OpenUSD`, `Binary FBX 7.4`).
- **Target Platforms**: Automated CI/CD builds for Linux & Windows (`x86_64`); macOS (`arm64` Apple Silicon & `x86_64` Intel, ad-hoc-signed `.app`) supported via manual local build instructions (`docs/export-and-packaging.md`). Releases ship with `SHA256SUMS.txt`, optional GPG signatures (`KEYS.asc`), and GitHub build provenance attestations (no paid Windows CA or Apple notarization certs planned).
- **Licensing**: Open source, non-commercial. **Code**: **GPL-3.0** (with explicit exception that user-created scenes and rendered outputs are not bound by GPL). **Built-in Assets**: **CC0 1.0 (Public Domain)** (`ASSETS_LICENSE.md`).

## Status
**Phases 0–8 Complete (`v1.15.1`)** — Full post-1.0 studio including Community Marketplace (`auzne/modular-render-community`), custom JSON themes & High Contrast preset, C++20 GDExtension SPH liquid solver & optional `libav` encoder, opt-in user plugin system, zero-dependency MCP server / AI toolkit (`modular-render-mcp`), Smart Storyboard Auto-Director, Live Foot-Locking IK, Audio-Reactive lights/Post-FX/FOV/shader uniforms, Project Doctor with one-click quick-fixes, and golden-frame CI visual regression gating. See [`.memory-bank/roadmap.md`](roadmap.md) for the milestone index, and [`CHANGELOG.md`](../CHANGELOG.md) for detailed release history.
