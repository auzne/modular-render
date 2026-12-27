# modular-render

An open-source, cross-platform 3D animation and rendering studio built around a **Node Graph + Timeline Hybrid** workflow. Create scenes, chain modular animations, simulate physics, and render video or 3D exports without writing code.

> **Current Status:** **v1.16.0** — Phases 0–8 complete. See [CHANGELOG.md](CHANGELOG.md) and [.memory-bank/roadmap.md](.memory-bank/roadmap.md) for release notes and milestone history.

## Key Features
- **Modular Animation Graph & Timeline**: Chain animations vertically in a node graph with automatic transitions, animation inheritance, directional locomotion (up/down/slopes), typed parameters, pose continuity checks, onion-skin previews, multi-layer timeline blending, and **Smart Storyboard** automatic camera direction.
- **Characters & Motion Formats**: Install optional CC0 characters, packs, props, prefabs, and demo scenes from the **Community Marketplace** (`auzne/modular-render-community`, 11 categories with SHA-256 verification and dependency resolution), plus local import for **glTF 2.0** (`.glb`/`.gltf`), **FBX** (`.fbx`), **VRM 0.x/1.0** (`.vrm`), **MMD** (`.pmx`/`.pmd`/`.vpd`/`.vmd`), **COLLADA 1.4.1** (`.dae`), and **BVH** (`.bvh`) mocap with webcam/video pose capture.
- **Props, IK & Physics**: Interactive props and scenery, viewport right-click creation, multi-object selection & batch updates, Contact IK, live deterministic **Foot-Locking IK**, object deformation, multi-character sync, deterministic **SpringBone** hair/cloth, **XPBD Ragdoll**, contact and soft-tissue physics, liquid surfaces/caches, a 3D **SPH liquid solver** (C++20 GDExtension + C# fallback), and particle VFX emitters.
- **Lookbooks, Shaders & Color**: Live switching between stylized and PBR presets (compact Lookbook menu), custom `.gdshader` material/post-processing overrides, placeable lights, `.hdr`/`.exr` skyboxes, `.cube` LUT color grading, and deterministic **Audio-Reactive** modulation for lights, Post-FX bloom/exposure, camera FOV pulse, and custom shader uniforms.
- **Studio Workflow & Extensibility**: Dark Studio, Light Studio, **High Contrast** (WCAG AAA), and user-defined JSON themes (`*.mrtheme.json` + Live Theme Editor); opt-in **User Plugins** (`.mrplugin` / C# / declarative JSON with SHA-256 trust pinning); **Project Doctor** diagnostics with one-click *Relink File* and *Install Missing Pack* quick-fixes; customizable shortcuts & universal `Esc`-to-close dialogs; Command Palette (`Ctrl+Shift+P`); auto-save crash recovery; reusable scene prefabs; clip trimmer & bone remapper; batch render queue; and **English (`en`) / Portuguese (`pt-BR`)** localization.
- **Export, CLI & AI Toolkit**: Portable `.mrender` projects, deterministic `PNG`/`EXR` sequences (with chunked `--frame-range` multi-machine slicing), GPU-accelerated `MP4`/`WebM`/`MKV` video (plus optional in-process C++ `libav` encoder), **glTF / OpenUSD / Binary FBX** scene export, headless **Blender Cycles** offline path tracing, CLI automation, and **`modular-render-mcp`** (zero-dependency MCP JSON-RPC 2.0 `stdio` server & JSON CLI including `compare-image` visual regression checks). See [docs/export-and-packaging.md](docs/export-and-packaging.md) and [docs/ai-toolkit-and-mcp.md](docs/ai-toolkit-and-mcp.md).

## Tech Stack
- **Engine**: Godot 4.8+ (.NET)
- **Languages**: C# (.NET 11) + C++20 (GDExtension)
- **Platforms**: Linux (`x86_64`), Windows (`x86_64`), macOS (`arm64` & `x86_64` via manual build)

## Repository Layout
- `src/ModularRender.Core/` — Pure-C# domain library (zero Godot dependencies).
- `src/ModularRender.Core.Tests/` — xUnit test suite.
- `src/ModularRender.App/` — Godot 4 (.NET) desktop app and headless CLI runner.
- `src/ModularRender.Mcp/` — Zero-dependency MCP JSON-RPC 2.0 `stdio` server & JSON CLI (`modular-render-mcp`).
- `src/native/` — C++20 GDExtension library (3D SPH liquid solver & optional in-process `libav` video encoder).
- `docs/` — Documentation hub ([docs/README.md](docs/README.md)), [plugins guide](docs/plugins-and-extensions.md), [AI/MCP guide](docs/ai-toolkit-and-mcp.md), and [export/packaging guide](docs/export-and-packaging.md).
- `.memory-bank/` — Project specs, architecture notes, and roadmap.

## Development Setup
1. Install **.NET SDK 11+** and **Godot 4.8+ (.NET)**.
2. Install **FFmpeg** (required for video export; `PNG`/`EXR` works without it).
3. Open `src/ModularRender.App/project.godot` in Godot once to register the local `GodotSharp/Tools/nupkgs` source (or pass `--source <path-to-GodotSharp/Tools/nupkgs>` to `dotnet restore`).
4. Build and test:
   ```bash
   dotnet build ModularRender.sln --configuration Release
   dotnet test src/ModularRender.Core.Tests/ModularRender.Core.Tests.csproj --configuration Release
   ```
5. Optional headless render smoke test (pass any `.mrender` project, e.g. a scene installed from the Community Marketplace):
   ```bash
   godot-mono --headless --path src/ModularRender.App -- \
     --render path/to/project.mrender --out /tmp/demo.mp4 --fps 30 --width 1280 --height 720 --lookbook anime_cel
   ```

## Licensing
- **Source Code**: [GPL-3.0](LICENSE). Creative outputs (scenes, images, videos) created with `modular-render` remain 100% yours.
- **Official Community & Starter Assets**: [CC0 1.0 Universal](ASSETS_LICENSE.md) (distributed via [`auzne/modular-render-community`](https://github.com/auzne/modular-render-community)).

> Automated releases include `SHA256SUMS.txt`, optional GPG signatures, and GitHub Build Provenance Attestations — see [docs/export-and-packaging.md](docs/export-and-packaging.md) for verification instructions.
