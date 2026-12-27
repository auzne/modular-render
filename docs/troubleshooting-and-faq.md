# Troubleshooting & FAQ

Quick answers to the most common setup, rendering, import, and licensing questions.

---

## Common Issues & Fixes

### 1. Video export says FFmpeg was not found
`PNG` and `EXR` image sequences work without external tools, but `MP4`, `WebM`, and `MKV` exports require **FFmpeg**:
- **Linux**: Install via your package manager (`sudo apt install ffmpeg`, `sudo dnf install ffmpeg`, `sudo pacman -S ffmpeg`).
- **Windows**: Install FFmpeg and add its `bin` folder to `PATH`, or select `ffmpeg.exe` in **Settings → Export & Tools**.
- **macOS**: Run `brew install ffmpeg` (Homebrew paths `/opt/homebrew/bin` and `/usr/local/bin` are detected automatically even when launched from Finder).
- **Override**: Pass `--ffmpeg /path/to/ffmpeg` in CLI mode or set the `MODULAR_RENDER_FFMPEG` environment variable.
- **Note**: If the optional C++20 GDExtension is built with `libav`, video-only software exports can run in-process without FFmpeg CLI, while audio muxing and GPU hardware encoders still require FFmpeg.

### 2. Black viewport, crashes on launch, or Vulkan driver issues
Open **Settings → Graphics & Viewport → Graphics Backend** and switch from **Vulkan (Forward+)** to **OpenGL (Compatibility)**, then restart the app. OpenGL Compatibility works well on older GPUs, virtual machines, and systems with incomplete Vulkan drivers.

### 3. Lookbook / style dropdown is disabled
Style switching is **intentionally locked while timeline playback is running** to avoid mid-frame shader/lighting stalls. Press **`Space`** to pause playback, then switch Lookbooks.

### 4. Blender Cycles renders slowly or reports no GPU
- Ensure **Blender 3.6+** is installed and discovered (configure explicitly in **Settings** or pass `--blender <path>` / set `MODULAR_RENDER_BLENDER`).
- Use `--cycles-device auto` (default) to auto-probe **OptiX → CUDA → HIP → oneAPI → Metal** with automatic **CPU fallback**.
- Start with the **`draft`** preset (`32 spp`) for framing checks, then render final output with **`balanced`** (`96 spp`) or **`cinematic`** (`256 spp`).

### 5. Webcam or video pose capture isn't ready
Live webcam and video-to-BVH capture require optional Python packages:
```bash
pip install opencv-python mediapipe
```
(Converting an already-saved `.mrpose.json` file to `.bvh` runs purely in C# and does not need Python.)

### 6. Windows SmartScreen or macOS Gatekeeper warns on first launch
Modular Render is an open-source project without paid Windows Authenticode or Apple Developer ID / Notarization certificates. **Verify your download first** using `SHA256SUMS.txt`, optional GPG (`SHA256SUMS.txt.asc`), or GitHub Build Provenance Attestations (see [Verifying Release Integrity](export-and-packaging.md#verifying-release-integrity-sha-256-gpg--github-build-provenance)):
- **Windows**: Click **More info → Run anyway**.
- **macOS**: Run `xattr -cr ModularRender.app && open ModularRender.app`.

### 7. Missing packs or broken asset paths after moving files
Run **Command Palette (`Ctrl/Cmd + Shift + P`) → Run Project Doctor** to audit the current project for missing packs, broken character/prop/scenery/skybox/LUT/shader/audio paths, and compile errors. Each broken-path or missing-pack card includes one-click **Relink File...** (undoable) and **Install Missing Pack** (opens the Community Marketplace highlighted on that pack) quick-fixes with automatic live re-scan.

### 8. Linux Wayland / Niri file picker doesn't open or ignores preference
Modular Render routes every file and folder picker through a resilient 3-tier native pipeline on Linux: XDG Desktop Portal → direct `zenity` (`GTK_USE_PORTAL=0`) or `kdialog` fallback if the portal errors or silently drops requests → Godot's built-in `FileDialog`. You can also switch permanently to the built-in Godot picker in **Settings → Workspace & Controls → Native File Dialogs**.

### 9. Diagnostics shows `BODY_PART_CONFLICT` or `POSE_CONTINUITY_HARD_CUT`
- **`BODY_PART_CONFLICT`**: Two overlapping, non-muted timeline layers on the same character touch the same body region. This is non-blocking — the higher-priority layer (smaller index; **Timeline `0` is highest**) wins contested bones. Mute or trim one layer, or adjust `affected_body_parts`.
- **`POSE_CONTINUITY_HARD_CUT`**: A large canonical bone-angle or hip-height jump was detected at a transition boundary. Try increasing `blend_seconds`, choosing a different `neutral_point`, or inserting a bridge clip via the **Compatibility Map / Auto-Connector**.

---

## Frequently Asked Questions

### Who owns the scenes, images, and videos I create?
**You do — 100%.** Modular Render's source code is licensed under **GPL-3.0** with an explicit exception confirming that user-created scenes and rendered outputs are *not* bound by the GPL. Official starter characters, prefabs, props, and animation packs distributed via `auzne/modular-render-community` are **CC0 1.0 (Public Domain)** (`ASSETS_LICENSE.md`).

### Does Modular Render require an internet connection or account?
No. Authoring, importing local assets, physics simulation, real-time rendering, 3D export, and Cycles rendering all run completely offline with no accounts required. Opening the optional **Community Marketplace** is strictly user-initiated — zero background network calls happen at startup.

### Will my `.mrender` projects keep working across updates?
Yes — within the same **MAJOR** version (e.g., all `v1.x` releases), Modular Render maintains backward compatibility for `.mrender` projects, `.mrpack`/`.mranim` packs, settings, and CLI contracts by default.

### Should I use normal Save or Save Self-Contained?
- **Save Project (`Ctrl/Cmd + S`)**: Embeds custom assets/packs while referencing installed official/community packs by ID and version (smaller file size).
- **Save Self-Contained (`Ctrl/Cmd + Shift + S`)**: Bundles all referenced packs too, making the `.mrender` archive completely standalone for long-term archival or sharing on machines without those packs installed.

### Why is my newly installed plugin disabled or flagged as Modified?
Modular Render uses an **opt-in trust model** pinned to each plugin's SHA-256 directory fingerprint (`plugin_trust.json`). Newly installed plugins start disabled until you click **Review & Trust...** in **Settings → Plugins** to inspect their capabilities and files. If any file inside a trusted plugin folder changes on disk, trust is automatically revoked until you re-review the updated files. See [Plugins & Extensions](plugins-and-extensions.md).

### How can I contribute a translation or report a bug?
- **Translations**: Modular Render ships with English (`en.json`) and Brazilian Portuguese (`pt-BR.json`). Copy `src/ModularRender.App/Resources/Locales/en.json` into your user `locales/` directory to test a new language, or open a PR (automated tests enforce 100% key and placeholder parity).
- **Bug Reports**: Include your Modular Render version, OS, graphics backend (`Vulkan`/`OpenGL`), and any messages from the **Diagnostics** or **Notifications** panels.

---

## Related Guides

- [Documentation Hub](README.md)
- [Getting Started](getting-started.md)
- [Exporting, CLI Rendering & Packaging](export-and-packaging.md)
- [Keyboard Shortcuts & Settings](shortcuts-and-settings.md)
