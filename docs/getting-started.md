# Getting Started

This guide walks you through installing **Modular Render**, navigating the studio workspace, and creating your first animated scene in a few minutes.

---

## 1. Installation

Download the latest release archive for your platform from GitHub Releases and extract it anywhere you like:

| Platform | Archive | Executable |
| :--- | :--- | :--- |
| **Linux (`x86_64`)** | `modular-render-vX.Y.Z-linux-x86_64.tar.gz` | `./modular-render.x86_64` |
| **Windows (`x86_64`)** | `modular-render-vX.Y.Z-windows-x86_64.zip` | `modular-render.exe` |
| **macOS (`arm64`)** | `modular-render-vX.Y.Z-macos-arm64.zip` | `ModularRender.app` |

> **Security & First Launch:** Automated releases include `SHA256SUMS.txt`, optional GPG signatures (`SHA256SUMS.txt.asc`), and GitHub Build Provenance Attestations. See [Verifying Release Integrity](export-and-packaging.md#verifying-release-integrity-sha-256-gpg--github-build-provenance) and the Windows SmartScreen / macOS `xattr` notes before first launch.

### Optional External Tools

Modular Render works out of the box for authoring, previewing, `PNG`/`EXR` rendering, and native `glTF`/`OpenUSD`/`FBX` 3D export. Install these optional tools to unlock extra features:

- **FFmpeg** — Required for `MP4`, `WebM`, and `MKV` video export (on macOS: `brew install ffmpeg`).
- **Blender 3.6+** — Required for offline photorealistic **Blender Cycles** path-tracing and optional Blender-backed FBX conversion.
- **Python 3 + OpenCV + MediaPipe** — Required only for live webcam or video-to-BVH motion capture (`pip install opencv-python mediapipe`).

To build from source instead, follow the setup steps in the project [README](../README.md#development-setup).

---

## 2. Project Launcher & Crash Recovery

When you launch Modular Render, the **Project Launcher** lets you:

- Start a **New Empty Project**.
- Open the bundled **Starter Demo** (`assets/examples/starter_demo.mrender`) to explore a finished showcase scene.
- Reopen **Recent Projects** or browse for any `.mrender` archive.
- Restore unsaved work via **Auto-Save Crash Recovery** if the app ever closes unexpectedly (enabled by default every 3 minutes, keeping up to 5 rolling backups).

You can reopen the launcher anytime via **File → Project Launcher...** or disable it on startup in **Settings**.

---

## 3. Studio Workspace Tour

The workspace uses a flexible, retractable docking layout (similar to modern IDEs and DCC apps) around a central **3D Viewport**:

```text
+-------------------------------------------------------------------+
| Top Bar: File | Packs | View | Undo/Redo | Lookbook | Command | ⚙ |
+------------+----------------------------------------+-------------+
| Left Dock  |                                        | Right Dock  |
| - Assets   |           Central 3D Viewport          | - Graph     |
| - Files    |   (Orbit, Gizmos, Right-Click Create)  | - Inspector |
| - Map      |                                        | - Props/UI  |
+------------+----------------------------------------+-------------+
| Bottom Dock: Timeline Sequencer | Diagnostics | Notifications     |
+-------------------------------------------------------------------+
```

### All 9 Dock Panels

| Panel | Rail Tab | Purpose |
| :--- | :--- | :--- |
| **Asset Browser** | `Assets` | Browse built-in & imported **Characters** (`Chars`), **Animations** (`Anims`), **Props**, **Packs**, and **Prefabs** with live 3D previews. |
| **Project Files** | `Files` | Inspect every asset, pack, shader, audio, and cache referenced or embedded in the current `.mrender` archive. |
| **Compatibility Map** | `Map` | Visualize global animation groups, stances, and valid bridge paths across all loaded packs. |
| **Scene Flow Graph** | `Graph` | Vertical top-to-bottom node graph where you chain modular animations for the selected character layer. |
| **Node & Transition Inspector** | `Inspector` | Tune the selected animation node's speed, loops, mirror, travel direction, transitions, and creator-defined parameters. |
| **Timeline Properties** | `Properties` | Context-sensitive inspector for characters, expressions, props, physics, lights, particles, path splines, Post-FX, and multi-select batch edits. |
| **Timeline Sequencer** | `Timeline` | Multi-track timeline coordinating character layers, camera shots, lights, props, scenery, VFX, audio waveforms, and beat markers. |
| **Diagnostics** | `Problems` | Live compile warnings and errors (e.g., incompatible transitions, body-part overlaps, hard pose cuts, missing assets). |
| **Notifications** | `Activity` | Toast log and background progress history (imports, exports, auto-saves). |

**Docking Tips:**
- Click any edge rail tab to open it as a persistent **Flyout drawer** or click **Pin** to dock it into the split layout.
- Drag a panel's title bar to move it between **Left**, **Right**, and **Bottom** edges.
- Use **View → Retract All Panels** to maximize the viewport, or **View → Reset Default Layout** to restore the default arrangement.
- Press **`F11`** to enter the **Fullscreen Scene Viewer** (press **`H`** inside fullscreen to hide/show the minimal playback HUD, **`Esc`** to exit).

---

## 4. Quickstart: Build Your First Scene

1. **Add a Character**
   - Open **Asset Browser → Chars** and add **Studio Mannequin** (or right-click directly on the 3D Viewport floor and choose **Add Character → Studio Mannequin**).
2. **Chain Modular Animations**
   - Select the character track in the Timeline and open the **Scene Flow Graph**.
   - Add **Stand (Relaxed)**, **Walk (Casual)**, and **Wave Hello** from the **Anims** tab (or right-click inside the graph).
   - Connect them top-to-bottom: `Stand → Walk → Wave`. Notice that Modular Render automatically resolves crossfades and start/stop transition clips.
3. **Preview Transitions & Camera**
   - Press **`Space`** to play/pause, **`O`** to toggle **Transition Ghosts** (onion-skin previews at transition boundaries), and **`C`** to switch between **Free Orbit** and the **Timeline Camera**.
   - Drag with the mouse in the 3D Viewport to orbit; press **`F`** to reset the orbit view.
4. **Pick a Visual Style**
   - Pause playback, then open the **Lookbook** menu in the top bar and try switching between **Soft Studio PBR**, **Golden Hour Rim**, **High-Contrast Noir**, **Anime Cel + Ink Outlines**, and **Clay Mannequin**.
5. **Save & Export**
   - Press **`Ctrl/Cmd + S`** to save your `.mrender` project archive (use **`Ctrl/Cmd + Shift + S`** for a Self-Contained archive that bundles built-in packs too).
   - Press **`Ctrl/Cmd + E`** to export an `MP4`/`WebM`/`MKV` video or `PNG`/`EXR` image sequence.

---

## 5. Productivity Essentials

- **Command Palette (`Ctrl/Cmd + Shift + P`)**: Fuzzy-search and run almost any action, panel toggle, prefab, or selection command without hunting through menus.
- **Right-Click Create at Cursor**: Right-click anywhere in the 3D Viewport to spawn Characters, Props, VFX emitters, Lights, or Scenery right at the cursor's ground coordinate (or choose *Import ... Here...*).
- **Multi-Object Selection & Batch Editing**: Hold `Shift` or `Ctrl/Cmd` and click multiple objects in the 3D Viewport or Timeline headers to transform them together with `G`/`R`/`S` or batch-edit scale, offsets, alignment, visibility, and deletion in the **Batch Edit Inspector**.
- **Dark & Light Themes**: Toggle between **Dark Studio** and **Light Studio** from **View → Theme** or **Settings**.
- **Languages**: Switch between **English (`en`)** and **Portuguese (`pt-BR`)** in **Settings** (or drop custom JSON catalogs into the user `locales/` directory).

---

## Next Steps

- Learn how smart transitions, stances, and layering work in **[Modular Animations & Scene Flow Graph](modular-animations.md)**.
- Direct camera shots, props, audio lip-sync, and expressions in **[Timeline & Scene Authoring](timeline-and-scene-authoring.md)**.
- Import your own models and motions in **[Characters, Rigging & Mocap](characters-rigging-and-mocap.md)**.
