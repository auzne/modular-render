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
1. Explicit `--ffmpeg <path>` CLI override (file path or directory containing `ffmpeg`).
2. `MODULAR_RENDER_FFMPEG` environment variable (file path or directory containing `ffmpeg`).
3. System `PATH` (`ffmpeg` / `ffmpeg.exe`).
4. Common macOS Homebrew & MacPorts locations (`/opt/homebrew/bin/ffmpeg`, `/usr/local/bin/ffmpeg`, `/opt/local/bin/ffmpeg`).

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

## 4. Alpha Build Packaging (Linux, Windows & Experimental macOS)

Alpha standalone packages for Linux (`x86_64` `.tar.gz`), Windows (`x86_64` `.zip`), and experimental unsigned macOS Universal (`arm64` + `x86_64` `.zip`) are built automatically by [`.github/workflows/cd.yml`](../.github/workflows/cd.yml) after [`.github/workflows/ci.yml`](../.github/workflows/ci.yml) succeeds on non-PR `push` commits to `main`/`master` carrying a valid SemVer `v*` tag (reusing CI's compiled Release artifacts and skipping duplicate unit tests), as well as on manual `workflow_dispatch` runs (requiring a `ci_run_id` and a valid SemVer `release_tag` or SemVer tag ref, and publishing a GitHub Release when run from a matching tag).

Each package bundles:
- The exported Godot 4.7 (.NET) desktop executable (`modular-render.x86_64`, `modular-render.exe`, or `ModularRender.app`) and `.pck` / managed assemblies.
- All built-in CC0 character & animation packs under `assets/builtin-packs/` (embedded inside `ModularRender.app/Contents/Resources/assets/` on macOS so dragging the app to `/Applications` stays self-contained) plus `assets/examples/starter_demo.mrender`.
- `LICENSE`, `ASSETS_LICENSE.md`, `README.md`, and this guide.

### Verifying Release Integrity (SHA-256, GPG & GitHub Build Provenance)
Every automated GitHub Release publishes:
- **`SHA256SUMS.txt`** — deterministic SHA-256 checksums for all Linux, Windows, and macOS release archives.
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

### Unsigned Windows & Experimental macOS First-Launch Notes
Modular Render is an open-source project built via GitHub Actions without paid Windows CA (Authenticode) or Apple Developer ID / Notarization certificates. Always verify the downloaded archive's checksum/signature/attestation above before bypassing OS warnings:
- **Windows (Defender SmartScreen)**: On first run, Windows may show *"Windows protected your PC"*. Click **More info → Run anyway** after verifying the file hash.
- **macOS (`arm64` / `x86_64` Universal, ad-hoc signed)**: On first launch after downloading from GitHub Releases, clear the quarantine attribute before opening `ModularRender.app`:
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
