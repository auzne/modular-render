# AI Toolkit & MCP Server (`ModularRender.Mcp`)

**Modular Render** ships a zero-dependency `.NET 11` **Model Context Protocol (MCP)** server and scriptable CLI (`modular-render-mcp`) built directly on `ModularRender.Core`.

AI agents (Claude Desktop, Cursor, Antigravity, VS Code Copilot, or custom MCP clients) and shell/CI pipelines can:
- Inspect loaded Community Marketplace & user animation packs, characters, stances, body-part masks, tags, Lookbooks, Film LUTs, Scene Prefabs, built-in `.gdshader` templates (with auto-parsed uniforms), Workspace Themes, installed Plugins (with SHA-256 trust state), and Marketplace feeds.
- Query `AutoConnector` across `CompatibilityGraph` for shortest-path or seeded random bridge transitions.
- Create, inspect, edit, and remove elements inside portable `.mrender` archives — including characters (pack or custom `.glb`/`.fbx`/`.vrm`/`.pmx`/`.dae`), multi-layer timelines, animation sequences with auto-bridging, live **Foot-Locking IK**, SpringBone/Contact/Soft-Tissue/XPBD Ragdoll physics, facial expressions & eye look-at, character state cues, 3D path splines, Director Assist & **Smart Storyboard** cameras, simulation/custom props & sceneries, lights & timed light cues, audio tracks & lip-sync, Post-FX curves / LUTs / HDRI skyboxes, custom `.gdshader` attachments, and **Audio-Reactive** bindings across lights, Post-FX, camera FOV, and shader uniforms.
- Run **Project Doctor** health checks (`check_project_health` with quick-fix metadata), one-click asset relinking (`relink_project_asset`), project file inventory (`inspect_project_files`), deterministic `TimelineCompiler` validation (`compile_project`), WAV waveform/beat detection (`analyze_audio_wav`), and perceptual golden-frame PNG regression checks (`compare_images` / `compare-image`).
- Generate `.mrbatch.json` batch queues (`create_batch_render_queue`) and invoke headless `--render` (Godot Real-Time or Blender Cycles, including `--frame-range` & `--no-vsync`), `--render-batch`, and `--export-3d` (`glTF`/`GLB`, `OpenUSD`, `FBX`) with `dry_run` preview support.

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
- By default, all project read/write, asset/prefab load, relink, and export paths are confined to `--workspace <dir>` (default: current working directory) to prevent unintended access outside your working folder.
- Pass `--allow-any-path` only if you intentionally want the server to access files anywhere on disk.
- Installed Community Marketplace & user packs are loaded automatically from your user config directory (or set explicitly via `--packs-dir` / `--extra-pack` / `MODULAR_RENDER_PACKS_DIR`; pass `--no-user-packs` for isolated runs).

---

## Exposed MCP Tools, Resources & Prompts

### Tools (`tools/list` / `tools/call` — 43 Tools)

| Category | Tool Name | Purpose |
| :--- | :--- | :--- |
| **Catalogs & Ecosystem** | `list_packs` | List packs, characters, animations, stances, body-part masks, tags, and inheritance |
| | `find_animation_path` | Run `AutoConnector` shortest-path or seeded `random_bridge` search |
| | `list_lookbooks_and_prefabs` | List Lookbooks, Film LUTs, Scene Prefabs, shader/particle/liquid/expression presets, and audio-reactive modes |
| | `list_shader_templates` | List built-in `.gdshader` templates with auto-parsed uniforms, ranges, and `u_audio_*` globals |
| | `list_themes` | List built-in (Dark, Light, High Contrast) and user `*.mrtheme.json` themes |
| | `list_installed_plugins` | Inspect discovered user plugins, capabilities, SHA-256 fingerprints, and opt-in trust states |
| | `list_marketplace_state` | List configured Community Marketplace feeds and installed SHA-256 verified community assets |
| **Project Lifecycle & Repair** | `create_project` | Create a new `.mrender` archive (or `.json` scene) |
| | `update_project_settings` | Update scene title, FPS, or explicit duration override |
| | `inspect_project` | Full summary of characters, layers, Foot-Locking, physics, expressions, shots, props, sceneries, lights, Post-FX, shaders, audio, and markers |
| | `inspect_project_files` | Run `ProjectFileInventory` to list every tracked file and missing assets |
| | `check_project_health` | Run **Project Doctor** to detect missing packs, broken paths, compile errors, and quick-fix kinds |
| | `relink_project_asset` | Atomically relink every broken asset/skybox/LUT/shader/audio reference to an existing workspace file |
| | `remove_scene_object` | Remove a character, prop, scenery, light, camera shot, shader, audio track, marker, environment cue, or Post-FX keyframe by ID |
| **Characters, Rigging & Physics** | `add_character` | Add a pack or local (`.glb`/`.fbx`/`.vrm`/`.pmx`/`.dae`) `CharacterTrack` + `SceneFlowGraph` |
| | `add_character_layer` | Add a multi-layer `CharacterTimelineLayer` for body-part masked overlays |
| | `add_animation_sequence` | Append modular animations (on primary or specific `layer_id`) with auto-bridge, mirror, blend, travel slope, and prop anchor target |
| | `configure_character_foot_locking` | Enable and tune live deterministic **Foot-Locking IK** (`ground_height`, `lift_height_threshold`, floor clamping) |
| | `configure_character_physics` | Configure SpringBone, coupled Contact Physics, and Soft-Tissue physics (presets + boneless fallback) |
| | `add_ragdoll_span` | Add a deterministic XPBD ragdoll span with knockback impulse and recovery blend-out |
| | `add_expression_cue` | Configure baseline facial expression/auto-blink/eye look-at or add a timed `CharacterExpressionCue` |
| | `add_character_state_cue` | Toggle mesh/costume part visibility and SpringBone physics chains mid-scene |
| | `add_path_spline` | Attach a 3D `MotionPathSpline` (Catmull-Rom / Cubic Bezier / Linear) to a character, prop, or `DollyPath` camera shot |
| **Cameras, Stage & Audio-Reactive** | `add_camera_shot` | Add a Director Assist or manual `CameraShot` (with framing, DOF, distance, orbit speed) |
| | `auto_direct_cameras` | Generate a deterministic multi-shot **Smart Storyboard** camera track from animations, dialogue, and beats |
| | `add_prop` | Add simulation props (`particle_emitter`, `liquid_surface`, `sph_liquid_volume`), furniture props, or custom meshes |
| | `add_scenery` | Add a 3D scenery environment mesh (`.glb`/`.gltf`/`.fbx`/`.dae`) |
| | `add_light` | Add a placeable `point`, `spot`, or `area` studio light with hex color, energy, range, and softbox size |
| | `add_light_cue` | Add a timed `SceneLightCue` animating color, energy, enabled state, range, or spot angle |
| | `add_audio_track` | Add an `AudioTrack` (`dialogue`/`music`/`sfx`/`ambience`) + clip with auto `.wav` duration & lip-sync binding |
| | `set_lookbook` | Change the default Lookbook preset or add a timed `EnvironmentCue` |
| | `configure_post_fx` | Configure Film/`.cube` LUTs, exposure, bloom, vignette, DOF, `.hdr`/`.exr` skybox, or sparse `PostFxKeyframe`s |
| | `add_custom_shader` | Attach a built-in `.gdshader` template, external `.gdshader` file, or inline code with uniform overrides |
| | `configure_audio_reactive` | Bind deterministic `rms_envelope`/`peak_amplitude`/`beat_pulse` modulation to lights, Post-FX bloom/exposure, camera FOV, or shader uniforms |
| | `add_marker` | Add a timeline beat/note marker |
| | `apply_prefab` | Apply an installed Scene Prefab or workspace-sandboxed `.mrprefab.json` file |
| **Compilation, Audio & QA** | `compile_project` | Run `TimelineCompiler`, report diagnostics/conflicts, and sample world/camera/Post-FX/audio state at `evaluate_at_seconds` |
| | `analyze_audio_wav` | Decode a workspace `.wav` file and detect duration, peak RMS/amplitude, and rhythmic beat/onset timestamps |
| | `compare_images` | Run perceptual PNG regression comparison (MAE, PSNR dB, 8×8 dHash, luma stddev) against a golden frame |
| **Batch & Headless Rendering** | `create_batch_render_queue` | Generate a `.mrbatch.json` queue (`shots`, `lookbooks`, `camera_angles`, or `projects`) |
| | `render_scene` | Validate & run `--render` (Godot or Cycles, incl. `frame_range`, `no_vsync`, `crf`, `denoiser`, `save_blend_path`) with `dry_run` |
| | `render_batch_queue` | Validate & run `--render-batch` on a `.mrbatch.json` queue with `dry_run` |
| | `export_3d_scene` | Validate & run `--export-3d` (`glb`/`gltf`/`usda`/`usdz`/`fbx`, filters, sidecar) with `dry_run` |

### Resources (`resources/list` / `resources/read` — 7 Resources)
- `mrender://packs` — JSON catalog of all loaded packs & animations
- `mrender://lookbooks` — Lookbooks, Film LUTs, Prefabs, and built-in presets
- `mrender://shaders` — Built-in `.gdshader` templates with auto-parsed uniforms & `u_audio_*` globals
- `mrender://themes` — Built-in and user `*.mrtheme.json` themes
- `mrender://marketplace` — Configured Community Marketplace feeds & installed community items
- `mrender://plugins` — Discovered user plugins & opt-in SHA-256 trust states
- `mrender://workspace/projects` — Discovered `.mrender` projects inside `--workspace`

### Prompts (`prompts/list` / `prompts/get` — 5 Prompts)
- `author-scene` — Guided workflow to create, animate, foot-lock, direct, and compile a scene
- `music-video-scene` — Analyze WAV beats, place beat markers, wire audio-reactive lights/Post-FX/FOV/shaders, and auto-direct cameras
- `fix-project-health` — Run Project Doctor, inspect files, and relink broken workspace paths
- `diagnose-scene` — Inspect + health-check + compile + summarize errors/warnings/conflicts
- `render-scene` — Compile-check + dry-run + headless render/export + optional `compare_images` verification

---

## Direct Scriptable CLI Mode

Every inspection, repair, audio-analysis, compilation, and render command can also run directly in terminals or CI pipelines (outputting structured JSON to `stdout`):

```bash
# Inspect loaded packs, shader templates, or studio ecosystem
modular-render-mcp inspect-packs
modular-render-mcp list-shaders
modular-render-mcp list-ecosystem

# Create, health-check, relink broken assets, and auto-direct cameras
modular-render-mcp create-project shots/intro.mrender --name "Intro Shot" --lookbook golden_hour_rim
modular-render-mcp check-health shots/intro.mrender
modular-render-mcp inspect-files shots/intro.mrender
modular-render-mcp relink-asset shots/intro.mrender --broken old/stage.glb --replacement assets/stage.glb
modular-render-mcp auto-direct shots/intro.mrender --replace

# Analyze a WAV track's rhythmic beats
modular-render-mcp analyze-audio audio/beat.wav --sensitivity 0.55

# Compile & evaluate deterministic state at t = 1.5s
modular-render-mcp compile shots/intro.mrender --at 1.5

# Preview exact headless render (incl. chunked --frame-range & --no-vsync) or batch queue command
modular-render-mcp render shots/intro.mrender --out out/intro.png --width 1920 --height 1080 --fps 30 --frame-range 1:150 --no-vsync --dry-run
modular-render-mcp render-batch queues/variants.mrbatch.json --stop-on-error --dry-run

# Run headless 3D USD export (using --app-bin or --godot-bin / GODOT_BIN)
modular-render-mcp --godot-bin godot-mono export-3d shots/intro.mrender --out out/intro.usda --preset blender --sidecar

# Perceptual visual regression check between expected and rendered PNG frames (MAE, PSNR, 8x8 dHash)
modular-render-mcp compare-image golden/frame_000001.png actual/frame_000001.png \
  --max-mae 6.0 --min-psnr 28.0 --max-dhash 4 --min-luma-stddev 2.0
```
