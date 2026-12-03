# Exporting, Headless CLI Rendering & Packaging

Modular Render provides deterministic frame-by-frame rendering for both interactive studio exports and automated headless CLI batch rendering, alongside portable ZIP-based project and animation pack archives.

---

## 1. Interactive Studio Export (`Ctrl/Cmd+E`)

Open **File → Export Video / Image Sequence...** (or press `Ctrl+E` / `Cmd+E`) to configure and run a deterministic render:

| Output Format | Backend | Notes |
| --- | --- | --- |
| **MP4 (`H.264` / `H.265`)** | FFmpeg CLI (`libx264` / `libx265`) | Uses `+faststart` and `yuv420p` for universal playback. |
| **WebM (`VP9`)** | FFmpeg CLI (`libvpx-vp9`) | Constant-quality CRF (`-b:v 0 -crf <N>`). |
| **MKV (`H.264`)** | FFmpeg CLI (`libx264`) | Matroska container with `yuv420p`. |
| **PNG Image Sequence** | Godot 4 native `Image.SavePng()` | 8-bit RGBA frames (`frame_000001.png`, ...). No external encoder required. |
| **EXR Image Sequence** | Godot 4 native `Image.SaveExr()` | HDR linear half-float frames (`frame_000001.exr`, ...). No external encoder required. |

### Zero Temp-File Video Piping
Video exports never write intermediate PNGs to disk. `DeterministicSceneRenderer` steps the `CompiledTimeline` at exact timestamps `t = start + i / fps` inside an offscreen `SubViewport` (independent of window size, with onion-skin transition ghosts automatically hidden) and streams raw `RGBA8` frames straight into `ffmpeg`'s `stdin`.

### FFmpeg Discovery
`FfmpegCliVideoEncoder` resolves the `ffmpeg` executable in this order:
1. Explicit `--ffmpeg <path>` CLI override.
2. `MODULAR_RENDER_FFMPEG` environment variable (file path or directory containing `ffmpeg`).
3. System `PATH` (`ffmpeg` / `ffmpeg.exe`).
4. Common macOS Homebrew locations (`/opt/homebrew/bin/ffmpeg`, `/usr/local/bin/ffmpeg`).

---

## 2. Headless CLI Batch Render Mode (`--render`)

Run Modular Render without a desktop UI for overnight renders, render farms, or CI validation:

```bash
# Packaged Linux binary
./modular-render.x86_64 --headless -- \
  --render path/to/scene.mrender \
  --out renders/final_cut.mp4 \
  --fps 30 --width 1920 --height 1080 --crf 18

# From a Godot 4.7 (.NET) source checkout
godot-mono --headless --path src/ModularRender.App -- \
  --render path/to/scene.mrender \
  --out renders/anime_pass.mp4 \
  --fps 24 --width 1280 --height 720 --lookbook anime_cel
```

> **Tip:** Pass `--render demo` to render the built-in starter multi-character studio scene directly without creating a `.mrender` file first.

### CLI Flag Reference

| Flag | Required | Default | Description |
| --- | --- | --- | --- |
| `--render <path\|demo>` | Yes | — | Path to a `.mrender` project archive (or `demo` for the built-in starter scene). |
| `--out <path>` | Yes | — | Output video file (`.mp4`, `.webm`, `.mkv`) or image sequence prefix (e.g. `out/shot.png` → `out/shot_000001.png`). |
| `--fps <int>` | No | `30` | Deterministic output frame rate (`1`–`240`). |
| `--width <int>` | No | `1280` | Render width in pixels (must be even for video codecs). |
| `--height <int>` | No | `720` | Render height in pixels (must be even for video codecs). |
| `--format <fmt>` | No | Inferred from `--out` | Explicit format override: `mp4`, `webm`, `mkv`, `png`, or `exr`. |
| `--codec <name>` | No | Format default | FFmpeg video codec override (e.g. `libx264`, `libx265`, `libvpx-vp9`, `libsvtav1`). |
| `--crf <int>` | No | `18` | Constant Rate Factor (`0`–`51`) for video exports. |
| `--start <sec>` | No | `0.0` | Start timestamp in seconds. |
| `--end <sec>` | No | Timeline end | End timestamp in seconds. |
| `--lookbook <preset>` | No | Timeline default | Lookbook override: `soft_studio_pbr`, `golden_hour_rim`, `high_contrast_noir`, `anime_cel`, or `clay_mannequin`. |
| `--ffmpeg <path>` | No | Auto-discovered | Explicit path to the `ffmpeg` binary. |

### Exit Codes
- `0` — Render completed successfully.
- `1` — Project loading, timeline compilation, or rendering error.
- `2` — Invalid CLI arguments.

---

## 3. Portable Archives & Drag-and-Drop

| Extension | Contents | How to Use |
| --- | --- | --- |
| `.mrender` | Scene project (`project.json`), package manifest (`package.json`), and embedded custom packs (`packs/*.mrpack`). | **File → Save Project (`Ctrl+S`)** references built-in packs and embeds custom packs. **File → Save Self-Contained (`Ctrl+Shift+S`)** bundles all packs (including built-ins) for offline archival. |
| `.mrpack` | Portable animation pack ZIP (`pack.json`, `animations/*.json`, `assets/*.glb`). | **Packs → Import** or drag-and-drop onto the studio window. |
| `.mranim` | Single shareable modular animation ZIP bundle. | **Packs → Export Selected Animation** or drag-and-drop onto the studio window. |

---

## 4. Alpha Build Packaging (Linux & Windows)

Alpha standalone packages for Linux (`x86_64` `.tar.gz`) and Windows (`x86_64` `.zip`) are built automatically by [`.github/workflows/release-alpha.yml`](../.github/workflows/release-alpha.yml) on `v*` git tags and manual `workflow_dispatch` runs.

Each package bundles:
- The exported Godot 4.7 (.NET) desktop executable (`modular-render.x86_64` or `modular-render.exe`) and `.pck` / managed assemblies.
- Built-in CC0 starter humanoid pack under `assets/builtin-packs/starter-humanoid/`.
- `LICENSE`, `ASSETS_LICENSE.md`, `README.md`, and this guide.
