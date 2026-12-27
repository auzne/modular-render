# AI Toolkit & MCP Server (`ModularRender.Mcp`)

**Modular Render** ships a zero-dependency `.NET 11` **Model Context Protocol (MCP)** server and scriptable CLI (`modular-render-mcp`) built directly on `ModularRender.Core`.

AI agents (Claude Desktop, Cursor, Antigravity, VS Code Copilot, or custom MCP clients) and shell/CI pipelines can:
- Inspect loaded Community Marketplace & user animation packs, characters, stances, tags, Lookbooks, Film LUTs, and Scene Prefabs.
- Query `AutoConnector` across `CompatibilityGraph` for shortest-path or seeded random bridge transitions.
- Create, inspect, and author portable `.mrender` archives (characters, animation sequences with automatic stance bridging, Director Assist & Smart Storyboard cameras, props, lights, Lookbooks, markers, and prefabs).
- Run **Project Doctor** health checks (`check_project_health`), deterministic `TimelineCompiler` validation (`compile_project`), and perceptual golden-frame PNG regression checks (`compare-image`).
- Validate and invoke headless `--render` (Godot Real-Time or Blender Cycles) and `--export-3d` (`glTF`/`GLB`, `OpenUSD`, `FBX`) with `dry_run` preview support.

---

## Running as an MCP Server (`stdio`)

Build or run directly from the repository:

```bash
dotnet build src/ModularRender.Mcp/ModularRender.Mcp.csproj
```

Add `modular-render-mcp` to your MCP client configuration (Claude Desktop, Cursor, Antigravity, etc.):

```json
{
  "mcpServers": {
    "modular-render": {
      "command": "dotnet",
      "args": [
        "run",
        "--project",
        "/path/to/modular-render/src/ModularRender.Mcp/ModularRender.Mcp.csproj",
        "--",
        "serve",
        "--workspace",
        "/path/to/your-scenes"
      ]
    }
  }
}
```

Or point `command` directly to the compiled `modular-render-mcp` binary — included in every GitHub release archive at `mcp/modular-render-mcp` (`mcp\modular-render-mcp.exe` on Windows, self-contained with no `.NET` runtime required), where it automatically discovers the sibling app binary and installed user/marketplace packs! From source, it builds to `src/ModularRender.Mcp/bin/Release/net11.0/modular-render-mcp`.

### Workspace Security Boundary
- By default, all project read/write, prefab load, and export paths are confined to `--workspace <dir>` (default: current working directory) to prevent unintended access outside your working folder.
- Pass `--allow-any-path` only if you intentionally want the server to access files anywhere on disk.
- Installed Community Marketplace & user packs are loaded automatically from your user config directory (or set explicitly via `--packs-dir` / `--extra-pack` / `MODULAR_RENDER_PACKS_DIR`; pass `--no-user-packs` for isolated runs).

---

## Exposed MCP Tools, Resources & Prompts

### Tools (`tools/list` / `tools/call`)
| Category | Tool Name | Purpose |
| :--- | :--- | :--- |
| **Packs & Presets** | `list_packs` | List packs, characters, animations, stances, tags, and inheritance |
| | `find_animation_path` | Run `AutoConnector` shortest-path or seeded `random_bridge` search |
| | `list_lookbooks_and_prefabs` | List built-in Lookbooks, Film LUTs, and Scene Prefabs |
| **Scene Authoring** | `create_project` | Create a new `.mrender` archive (or `.json` scene) |
| | `inspect_project` | Summarize characters, graphs, shots, props, lights, cues, and markers |
| | `add_character` | Add a humanoid `CharacterTrack` + `SceneFlowGraph` |
| | `add_animation_sequence` | Append modular animations with optional automatic stance bridging |
| | `add_camera_shot` | Add a Director Assist or manual `CameraShot` |
| | `auto_direct_cameras` | Generate a deterministic multi-shot Smart Storyboard camera track from animations, dialogue, and beat markers |
| | `add_prop` | Add a prop (`chair`, `table`, `couch`, `bed`, `liquid_surface`, `particle_emitter`, `sph_liquid_volume`, etc.) |
| | `add_light` | Add a placeable `point`, `spot`, or `area` studio light |
| | `set_lookbook` | Change the default Lookbook preset or add a timed `EnvironmentCue` |
| | `add_marker` | Add a timeline beat/note marker |
| | `apply_prefab` | Apply a Scene Prefab (by ID or workspace-sandboxed `.mrprefab.json` path) |
| **Diagnostics** | `check_project_health` | Run **Project Doctor** to detect missing packs, broken asset/skybox/LUT paths, compile errors, and scene issues |
| | `compile_project` | Run `TimelineCompiler`, list errors/warnings/conflicts, and sample state at `evaluate_at_seconds` |
| **Headless Render** | `render_scene` | Validate & run `--render` (Godot or Cycles) with `dry_run` option |
| | `export_3d_scene` | Validate & run `--export-3d` (`glb`/`gltf`/`usda`/`usdz`/`fbx`) with `dry_run` option |

### Resources (`resources/list` / `resources/read`)
- `mrender://packs` — JSON catalog of all loaded packs & animations
- `mrender://lookbooks` — Built-in Lookbooks, Film LUTs, and Prefabs
- `mrender://workspace/projects` — Discovered `.mrender` projects inside `--workspace`

### Prompts (`prompts/list` / `prompts/get`)
- `author-scene` — Guided workflow to create, animate, light, and compile a scene
- `diagnose-scene` — Inspect + compile + summarize errors/warnings/conflicts
- `render-scene` — Compile-check + dry-run + headless render/export

---

## Direct Scriptable CLI Mode

Every core inspection, compilation, and render command can also run directly in terminals or CI pipelines (outputting structured JSON to `stdout`):

```bash
# Inspect built-in & imported packs
modular-render-mcp inspect-packs

# Create a new scene inside the workspace
modular-render-mcp create-project shots/intro.mrender --name "Intro Shot" --lookbook golden_hour_rim

# Compile & evaluate deterministic state at t = 1.5s
modular-render-mcp compile shots/intro.mrender --at 1.5

# Preview exact headless render command without running Godot
modular-render-mcp render shots/intro.mrender --out out/intro.mp4 --width 1920 --height 1080 --fps 30 --dry-run

# Run headless 3D USD export (using --app-bin or --godot-bin / GODOT_BIN)
modular-render-mcp --godot-bin godot-mono export-3d shots/intro.mrender --out out/intro.usda --preset blender --sidecar

# Perceptual visual regression check between expected and rendered PNG frames (MAE, PSNR, 8x8 dHash)
modular-render-mcp compare-image golden/frame_000001.png actual/frame_000001.png \
  --max-mae 6.0 --min-psnr 28.0 --max-dhash 4 --min-luma-stddev 2.0
```
