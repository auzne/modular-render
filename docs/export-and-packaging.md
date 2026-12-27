# Exporting, Headless CLI Rendering & Packaging

Modular Render provides deterministic frame-by-frame rendering for interactive studio exports, multi-shot batch queues, and automated headless CLI rendering, alongside portable ZIP-based project and animation pack archives.

> Back to the [Documentation Hub](README.md) · Related: [Lookbooks, Lighting & Shaders](lighting-lookbooks-and-shaders.md) · [Physics, Deformation & VFX](physics-and-vfx.md)

---

## 1. Interactive Studio Export (`Ctrl/Cmd+E`)

Open **File → Export Video / Image Sequence...** (or press `Ctrl+E` / `Cmd+E`) to configure and run a deterministic render — or open **File → Offline Photorealistic Render (Blender Cycles)...** directly for path-traced offline rendering.

### Render Engines
- **Godot 4 Real-Time (Stylized / PBR)**: Instant deterministic frame capture from Godot's Forward+ / OpenGL renderer with zero temp files for video export.
- **Blender Cycles (Offline Path-Tracing)**: Deterministically bakes the scene (including multi-layer animation, Animation Inheritance overrides, Contact IK, multi-character sync, MMD D-bones, Ragdoll, Contact Physics, SpringBone Hair/Cloth, Soft-Tissue squash-and-stretch, Deformable Props, Liquid Surfaces/Caches, BlendShapes, hidden mesh parts, props, sceneries, camera FOV/DOF, and Lookbook studio lighting/sky) into `.glb` + `*.mrscene.json`, renders path-traced frames via headless Blender Cycles (auto GPU via OptiX/CUDA/HIP/oneAPI/Metal with CPU fallback, GPU OIDN/OptiX denoising, AgX/Filmic/Standard color management, optional transparent background, motion blur, and optional packed `.blend` copy), and assembles `MP4`/`WebM`/`MKV` via FFmpeg or outputs lossless `PNG`/`EXR` sequences directly.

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
1. Explicit `--ffmpeg <path>` CLI override (file path or directory containing `ffmpeg`).
2. Configured custom FFmpeg path in **Settings → Export & Tools** (`AppSettings.FfmpegExecutablePath`).
3. `MODULAR_RENDER_FFMPEG` environment variable (file path or directory containing `ffmpeg`).
4. System `PATH` (`ffmpeg` / `ffmpeg.exe`).
5. Common macOS Homebrew & MacPorts locations (`/opt/homebrew/bin/ffmpeg`, `/usr/local/bin/ffmpeg`, `/opt/local/bin/ffmpeg`).

---

## 2. Headless CLI Batch Render Mode (`--render`)

Run Modular Render without a desktop UI for overnight renders, render farms, or CI validation:

```bash
# Packaged Linux binary
./modular-render.x86_64 --headless -- \
  --render path/to/scene.mrender \
  --out renders/final_cut.mp4 \
  --fps 30 --width 1920 --height 1080 --crf 18

# Packaged macOS (Apple Silicon arm64) .app bundle
./ModularRender.app/Contents/MacOS/ModularRender --headless -- \
  --render path/to/scene.mrender \
  --out renders/final_cut.mp4 \
  --fps 30 --width 1920 --height 1080 --crf 18

# From a Godot 4.8 (.NET) source checkout
godot-mono --headless --path src/ModularRender.App -- \
  --render path/to/scene.mrender \
  --out renders/anime_pass.mp4 \
  --fps 24 --width 1280 --height 720 --lookbook anime_cel

# Offline photorealistic path-tracing via headless Blender Cycles
godot-mono --headless --path src/ModularRender.App -- \
  --render path/to/scene.mrender \
  --out renders/cinematic_cycles.mp4 \
  --engine cycles --cycles-preset balanced --samples 128 \
  --cycles-device auto --denoiser oidn --color-management agx \
  --fps 24 --width 1920 --height 1080 --save-blend renders/cinematic_cycles.blend
```

### CLI Flag Reference

| Flag | Required | Default | Description |
| --- | --- | --- | --- |
| `--render <path>` | Yes | — | Path to a `.mrender` project archive. |
| `--out <path>` | Yes | — | Output video file (`.mp4`, `.webm`, `.mkv`) or image sequence prefix (e.g. `out/shot.png` → `out/shot_000001.png`). |
| `--engine <name>` | No | `godot` | Render engine: `godot` (real-time stylized/PBR) or `cycles` (headless Blender Cycles path-tracing). |
| `--fps <int>` | No | `30` | Deterministic output frame rate (`1`–`240`). |
| `--width <int>` | No | `1280` | Render width in pixels (must be even for video codecs). |
| `--height <int>` | No | `720` | Render height in pixels (must be even for video codecs). |
| `--format <fmt>` | No | Inferred from `--out` | Explicit format override: `mp4`, `webm`, `mkv`, `png`, or `exr`. |
| `--codec <name>` | No | Format default | FFmpeg video codec override (e.g. `libx264`, `libx265`, `libvpx-vp9`, `libsvtav1`). |
| `--encoder <name>` | No | `auto` | Video encoder backend: `auto`, `cpu`, `nvenc`, `vaapi`, `amf`, `qsv`, or `videotoolbox`. |
| `--sync-export` | No | Off | Disables the async export queue and encodes/writes each frame synchronously on the render thread. |
| `--crf <int>` | No | `18` | Constant Rate Factor (`0`–`51`) for video exports. |
| `--start <sec>` | No | `0.0` | Start timestamp in seconds. |
| `--end <sec>` | No | Timeline end | End timestamp in seconds. |
| `--frame-range <start>:<end>` | No | Full range | Optional 1-based inclusive frame slice (e.g. `1:150`) for chunked multi-machine image sequence rendering. |
| `--no-vsync` | No | Off | Skips VSync toggling during headless/CI renders (useful under Xvfb / software OpenGL drivers). |
| `--lookbook <preset>` | No | Timeline default | Lookbook override: `soft_studio_pbr`, `golden_hour_rim`, `high_contrast_noir`, `anime_cel`, or `clay_mannequin`. |
| `--ffmpeg <path>` | No | Auto-discovered | Explicit path to the `ffmpeg` binary. |
| `--cycles-preset <name>` | No | `balanced` | Cycles quality preset: `draft` (32 spp), `balanced` (96 spp), `cinematic` (256 spp), or `custom`. |
| `--samples <int>` | No | Preset default | Cycles path-tracing sample count per pixel (`1`–`16384`). |
| `--max-bounces <int>` | No | Preset default | Cycles maximum light bounces (`0`–`64`). |
| `--cycles-device <dev>` | No | `auto` | Compute device: `auto` (GPU → CPU fallback), `cpu`, `optix`, `cuda`, `hip`, `oneapi`, or `metal`. |
| `--denoiser <mode>` | No | `oidn` | Cycles denoiser: `oidn` (OpenImageDenoise), `optix`, or `none`. |
| `--color-management <vt>` | No | `agx` | Color management view transform: `agx`, `filmic`, or `standard`. |
| `--transparent-bg` | No | Off | Renders Cycles frames with a transparent film background (RGBA PNG / EXR). |
| `--motion-blur` | No | Off | Enables Cycles camera/object motion blur. |
| `--save-blend <path>` | No | — | Saves a packed `.blend` copy of the auto-configured Cycles scene before rendering. |
| `--keep-staging` | No | Off | Preserves the intermediate `.glb`, `*.mrscene.json`, and rendered PNG staging folder next to the output. |
| `--blender <path>` | No | Auto-discovered | Explicit path to the Blender 3.6+ executable (overrides Settings & `MODULAR_RENDER_BLENDER`). |

### Exit Codes
- `0` — Render completed successfully.
- `1` — Project loading, timeline compilation, or rendering error.
- `2` — Invalid CLI arguments.

---

## 3. Multi-Shot / Batch Render Queue (`.mrbatch.json` & `--render-batch`)

Open **File → Batch Render Queue...** to queue multiple shots, camera angles, Lookbook variants, time ranges, or external `.mrender` projects for unattended sequential rendering — mixing Godot Real-Time and headless Blender Cycles jobs inside a single queue.

Save the queue as a portable **`.mrbatch.json`** file and execute it headlessly on a render machine or CI job:

```bash
godot-mono --headless --path src/ModularRender.App -- \
  --render-batch renders/episode_01.mrbatch.json \
  --continue-on-error
```

| Flag | Description |
| :--- | :--- |
| `--render-batch <path>` | Path to a `.mrbatch.json` batch render queue document. |
| `--stop-on-error` | Stop executing remaining jobs after the first failure (overrides queue setting). |
| `--continue-on-error` | Continue processing remaining jobs even if one fails (overrides queue setting). |
| `--ffmpeg <path>` | Explicit path to the `ffmpeg` binary for video jobs. |
| `--blender <path>` | Explicit path to the Blender 3.6+ binary for Cycles jobs. |

---

## 4. 3D Scene & Animation Export (`glTF`, `OpenUSD`, `FBX` & `--export-3d`)

Open **File → Export 3D Scene...** (or run headless CLI `--export-3d`) to export the entire deterministically baked scene — characters (including multi-layer skeletal animation, Contact IK, multi-character sync, MMD D-bones, Ragdoll, Contact Physics, SpringBone, Soft-Tissue squash-and-stretch, BlendShapes, and hidden mesh part exclusion), deformable props, liquid props, sceneries, camera, and 3-point lights — for Blender, Unreal Engine, Unity, or external pipelines.

| Format | Backend | Notes |
| --- | --- | --- |
| **glTF 2.0 (`.glb` / `.gltf`)** | Native Godot `GltfDocument` | Baked skeletal `AnimationPlayer`, BlendShapes, and spatial morph-target clusters for deformable props. |
| **OpenUSD (`.usda` / `.usdz`)** | Pure-C# `UsdSceneWriter` | Zero-dependency OpenUSD 1.0 (`UsdSkel`, `BlendShape`, `point3f[] points.timeSamples`, `UsdPreviewSurface`, uncompressed 64-byte-aligned `.usdz`). |
| **Binary FBX 7.4 (`.fbx`)** | Pure-C# `FbxBinarySceneWriter` | Zero-dependency FBX 7400 (`Geometry`, `Skin`/`Cluster`, `BlendShape`, `AnimationStack`, embedded PNG textures) or optional headless **Blender CLI** backend. |
| **Scene Sidecar (`*.mrscene.json`)** | Optional (`--sidecar`) | Preserves Lookbook sky/tonemapping, camera FOV/DOF curves, lights, audio tracks, deformable props, liquid props, and custom shader metadata. |

```bash
# Headless CLI 3D scene export example
godot-mono --headless --path src/ModularRender.App -- \
  --export-3d path/to/scene.mrender \
  --out exports/scene.glb --preset blender --fps 30 --sidecar
```

### `--export-3d` CLI Flag Reference

| Flag | Required | Default | Description |
| --- | --- | --- | --- |
| `--export-3d <path>` | Yes | — | Path to a `.mrender` project archive. |
| `--out <path>` | Yes | — | Output 3D scene path (`.glb`, `.gltf`, `.usda`, `.usdz`, or `.fbx`). |
| `--format <fmt>` | No | Inferred from `--out` | Explicit format override: `glb`, `gltf`, `usda`, `usdz`, or `fbx`. |
| `--preset <target>` | No | `blender` | Target DCC/engine preset: `generic`, `blender`, `unreal`, or `unity`. |
| `--backend <name>` | No | `native` | Export backend: `native` (zero external tools) or `blender` (headless Blender CLI conversion). |
| `--fps <int>` | No | `30` | Deterministic animation baking sample rate. |
| `--start <sec>` / `--end <sec>` | No | `0.0` / Timeline end | Export time range in seconds. |
| `--sidecar` | No | Off | Writes an accompanying `*.mrscene.json` scene metadata sidecar. |
| `--include-floor` | No | Off | Includes the studio reference floor mesh in the exported 3D scene. |
| `--no-characters`, `--no-props`, `--no-scenery`, `--no-camera`, `--no-lights`, `--no-blendshapes`, `--external-textures` | No | Off | Granular scene content & texture embedding filters. |
| `--blender <path>` | No | Auto-discovered | Explicit Blender executable path when using `--backend blender`. |

---

## 5. Portable Archives & Drag-and-Drop

| Extension | Contents | How to Use |
| --- | --- | --- |
| `.mrender` | Scene project (`project.json`), package manifest (`package.json`), embedded custom packs (`packs/*.mrpack`), custom characters/props/sceneries, MMD sibling textures, custom `.gdshader` files & textures, `.hdr`/`.exr` skyboxes, `.cube` LUTs, liquid sequences, and audio/lip-sync files. | **File → Save Project (`Ctrl+S`)** references built-in packs and embeds custom assets. **File → Save Self-Contained (`Ctrl+Shift+S`)** bundles all packs (including built-ins) for offline archival. |
| `.mrpack` | Portable animation pack ZIP (`manifest.json`, `.glb`/`.gltf`/`.fbx`/`.vpd`/`.vmd`/`.bvh` clips, optional characters/thumbnails, supports Animation Inheritance). | **Packs → Import** or drag-and-drop onto the studio window. |
| `.mranim` | Single shareable modular animation ZIP bundle (same schema as `.mrpack`, flattened on standalone export). | **Packs → Export Selected Animation** or drag-and-drop onto the studio window. |
| `.mrprefab.json` | Reusable scene layout, camera shot preset, or character pose preset. | **File → Save Scene Prefab / Preset...** or **Import Scene Prefab...** (browse in **Asset Browser → Prefabs**). |
| `.mrbatch.json` | Portable multi-shot / batch render queue definition. | **File → Batch Render Queue...** or headless CLI `--render-batch`. |
| `.mrbackup.json` | Automatic background recovery snapshot for unsaved work. | Managed automatically via **Auto-Save** and restored from the **Project Launcher**. |

---

## 6. Release Build Packaging (Linux, Windows & macOS)

Automated release packages for **Linux (`x86_64` `.tar.gz`)** and **Windows (`x86_64` `.zip`)** are built by [`.github/workflows/cd.yml`](../.github/workflows/cd.yml) after [`.github/workflows/ci.yml`](../.github/workflows/ci.yml) succeeds on non-PR `push` commits to `main`/`master` carrying a valid SemVer `v*` tag (reusing CI's compiled Release artifacts and skipping duplicate unit tests), as well as on manual `workflow_dispatch` runs (requiring a `ci_run_id` and a valid SemVer `release_tag` or SemVer tag ref, and publishing a GitHub Release when run from a matching tag).

**macOS (`arm64` Apple Silicon & `x86_64` Intel)** is not built in automated CI/CD to avoid public runner queue timeouts; follow [Building Manually on macOS (`arm64` & `x86_64`)](#building-manually-on-macos-arm64--x86_64) below to build and package locally.

Each package bundles:
- The exported Godot 4.8 (.NET) desktop executable (`modular-render.x86_64`, `modular-render.exe`, or `ModularRender.app`), `.pck` / managed assemblies, and the compiled C++20 native GDExtension (`modular_render_native`).
- The self-contained AI Toolkit & MCP Server binary under `mcp/modular-render-mcp` (`mcp\modular-render-mcp.exe` on Windows).
- `LICENSE`, `ASSETS_LICENSE.md`, `README.md`, and `DOCUMENTATION.txt` (linking to the Wiki).

> **Zero Bundled Content Assets:** Release archives ship strictly as the application without embedded starter packs or demo scenes. Install optional CC0 packs, characters, props, prefabs, and demo scenes directly from the in-app **Community Marketplace** (`auzne/modular-render-community`) or import local assets anytime.

### Building Manually on macOS (`arm64` & `x86_64`)

1. **Install prerequisites**:
   - **.NET SDK 11+**
   - **Godot 4.8 (.NET)** (`arm64` or `x86_64` / universal)
   - **CMake** and Homebrew packages (`pkg-config` + `ffmpeg` for native `libav` headers & CLI video export):
     ```bash
     brew install cmake pkg-config ffmpeg
     ```
2. **Build the native C++20 GDExtension**:
   ```bash
   # Use "arm64" for Apple Silicon or "x86_64" for Intel
   export MAC_ARCH="arm64"
   cmake -S src/native -B src/native/build -DCMAKE_BUILD_TYPE=Release -DCMAKE_OSX_ARCHITECTURES="${MAC_ARCH}"
   cmake --build src/native/build --config Release --parallel
   ```
3. **Build and run**:
   - Open `src/ModularRender.App/project.godot` once in Godot (or pass `--source "<path-to-Godot.app>/Contents/Resources/GodotSharp/Tools/nupkgs"` to `dotnet restore`).
   ```bash
   dotnet restore ModularRender.sln
   dotnet build ModularRender.sln --no-restore --configuration Release
   dotnet test src/ModularRender.Core.Tests/ModularRender.Core.Tests.csproj --no-build --configuration Release

   # Run the desktop app from source
   /Applications/Godot_mono.app/Contents/MacOS/Godot --path src/ModularRender.App
   ```
   *(Optional: to run the standalone `modular-render-mcp` binary, build it with `dotnet build src/ModularRender.Mcp/ModularRender.Mcp.csproj -c Release`.)*

### Verifying Release Integrity (SHA-256, GPG & GitHub Build Provenance)
Every automated GitHub Release publishes:
- **`SHA256SUMS.txt`** — deterministic SHA-256 checksums for all published Linux and Windows release archives.
- **`SHA256SUMS.txt.asc`** — detached ASCII-armored GPG signature of `SHA256SUMS.txt` (published whenever `RELEASE_GPG_PRIVATE_KEY` is configured in GitHub Secrets).
- **GitHub Artifact Build Provenance Attestations** (`actions/attest-build-provenance@v4`) — cryptographically proving each release archive and `SHA256SUMS.txt` was built directly by this repository's CD workflow.

#### 1. Verify SHA-256 Checksum
```bash
# Linux
sha256sum --ignore-missing -c SHA256SUMS.txt

# macOS
shasum -a 256 --ignore-missing -c SHA256SUMS.txt
```
```powershell
# Windows (PowerShell)
Get-FileHash .\modular-render-vX.Y.Z-windows-x86_64.zip -Algorithm SHA256
# Compare the printed Hash against the matching line in SHA256SUMS.txt
```

#### 2. Verify GPG Signature (when `SHA256SUMS.txt.asc` is present)
```bash
gpg --import KEYS.asc
gpg --verify SHA256SUMS.txt.asc SHA256SUMS.txt
```

#### 3. Verify GitHub Build Provenance Attestation
Requires the [GitHub CLI (`gh`)](https://cli.github.com/):
```bash
gh attestation verify modular-render-vX.Y.Z-linux-x86_64.tar.gz --repo <owner>/modular-render
```

### Windows & macOS First-Launch Notes
Modular Render is an open-source project built via GitHub Actions without paid Windows CA (Authenticode) or Apple Developer ID / Notarization certificates. Always verify the downloaded archive's checksum/signature/attestation above before bypassing OS warnings:
- **Windows (Defender SmartScreen)**: On first run, Windows may show *"Windows protected your PC"*. Click **More info → Run anyway** after verifying the file hash.
- **macOS (`arm64`, ad-hoc signed)**: On first launch after downloading from GitHub Releases, clear the quarantine attribute before opening `ModularRender.app`:
  ```bash
  xattr -cr ModularRender.app
  open ModularRender.app
  ```
- For `MP4`/`WebM`/`MKV` video exports on macOS, install FFmpeg via Homebrew (`brew install ffmpeg`) — `ModularRender.app` automatically checks `/opt/homebrew/bin/ffmpeg` even when launched from Finder. (`PNG` and `EXR` image sequence exports work out of the box without FFmpeg.)

### Maintainer Setup: Release GPG Signing Key
To enable automated `SHA256SUMS.txt.asc` signing in [`.github/workflows/cd.yml`](../.github/workflows/cd.yml):
1. Generate a dedicated Ed25519 release signing key locally on Linux:
   ```bash
   gpg --quick-generate-key "Modular Render Release Signing <your-email@example.com>" ed25519 sign never
   ```
2. Find its fingerprint and export the public key to the repository root (`KEYS.asc`) so users can verify releases:
   ```bash
   gpg --list-secret-keys --keyid-format LONG
   gpg --armor --export <FINGERPRINT> > KEYS.asc
   ```
3. Export the ASCII-armored private key and add two **Repository Secrets** in GitHub (**Settings → Secrets and variables → Actions**):
   - `RELEASE_GPG_PRIVATE_KEY`: full output of `gpg --armor --export-secret-keys <FINGERPRINT>`
   - `RELEASE_GPG_PASSPHRASE`: the key passphrase (leave unset if the dedicated CI signing key has no passphrase)
4. Commit and push `KEYS.asc`. Subsequent SemVer releases will automatically publish `SHA256SUMS.txt.asc` alongside `SHA256SUMS.txt` and GitHub build provenance attestations.
