# Getting Started

This guide walks you through installing **Modular Render**, navigating the studio workspace, and creating your first animated scene in a few minutes.

---

## 1. Installation

Download the latest release archive for your platform from GitHub Releases and extract it anywhere you like:

| Platform | Distribution | Executable |
| :--- | :--- | :--- |
| **Linux (`x86_64`)** | Automated GitHub Release (`modular-render-vX.Y.Z-linux-x86_64.tar.gz`) | `./modular-render.x86_64` |
| **Windows (`x86_64`)** | Automated GitHub Release (`modular-render-vX.Y.Z-windows-x86_64.zip`) | `modular-render.exe` |
| **macOS (`arm64` & `x86_64`)** | [Manual local build](export-and-packaging.md#building-manually-on-macos-arm64--x86_64) | `ModularRender.app` / Godot source run |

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
- Open the **Community Marketplace** to install optional CC0 starter packs, characters, props, prefabs, and demo scenes (such as `starter_demo.mrender` from [`auzne/modular-render-community`](https://github.com/auzne/modular-render-community)). Modular Render ships strictly as the application with zero hardcoded content assets — nothing is downloaded unless you choose to open the Marketplace.
- Reopen **Recent Projects** or browse for any `.mrender` archive.
- Restore unsaved work via **Auto-Save Crash Recovery** if the app ever closes unexpectedly (enabled by default every 3 minutes, keeping up to 5 rolling backups).

You can reopen the launcher anytime via **File → Project Launcher...**, press **`Esc`** to dismiss it when a project is open, or disable it on startup in **Settings**.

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
| **Asset Browser** | `Assets` | Browse installed Community Marketplace & imported **Characters** (`Chars`), **Animations** (`Anims`), **Props**, **Packs** (with non-destructive Enable/Disable toggles), and **Prefabs** with live 3D previews. |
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

1. **Install Starter Content (or Import Your Own)**
   - Open **Community Marketplace** from the Asset Browser or Command Palette (`Ctrl/Cmd + Shift + P`) and install the official CC0 **Starter Humanoid** pack (`auzne/modular-render-community`) — every asset is SHA-256 verified and automatically resolves optional dependencies.
   - Or import any local `.glb`/`.gltf`, `.fbx`, `.vrm`, `.pmx`/`.pmd`, or `.dae` character via **File → Import Character Model...**.
2. **Add a Character**
   - Open **Asset Browser → Chars** and add **Studio Mannequin** (or right-click directly on the 3D Viewport floor and choose **Add Character**).
3. **Chain Modular Animations**
   - Select the character track in the Timeline and open the **Scene Flow Graph**.
   - Add **Stand (Relaxed)**, **Walk (Casual)**, and **Wave Hello** from the **Anims** tab (or right-click inside the graph).
   - Connect them top-to-bottom: `Stand → Walk → Wave`. Notice that Modular Render automatically resolves crossfades and start/stop transition clips.
4. **Preview Transitions & Camera**
   - Press **`Space`** to play/pause, **`O`** to toggle **Transition Ghosts** (onion-skin previews at transition boundaries), and **`C`** to switch between **Free Orbit** and the **Timeline Camera** (try **Command Palette → Auto-Direct Cameras** to generate a Smart Storyboard automatically).
   - Drag with the mouse in the 3D Viewport to orbit; press **`F`** to reset the orbit view.
5. **Pick a Visual Style**
   - Pause playback, then open the **Lookbook** menu in the top bar and try switching between **Soft Studio PBR**, **Golden Hour Rim**, **High-Contrast Noir**, **Anime Cel + Ink Outlines**, and **Clay Mannequin**.
6. **Save & Export**
   - Press **`Ctrl/Cmd + S`** to save your `.mrender` project archive (use **`Ctrl/Cmd + Shift + S`** for a Self-Contained archive that bundles installed packs too).
   - Press **`Ctrl/Cmd + E`** to export an `MP4`/`WebM`/`MKV` video or `PNG`/`EXR` image sequence.

---

## 5. Productivity Essentials

- **Command Palette (`Ctrl/Cmd + Shift + P`)**: Fuzzy-search and run almost any action, panel toggle, prefab, Project Doctor check, Smart Storyboard auto-director, or selection command without hunting through menus.
- **Community Marketplace**: Browse 11 asset categories (`pack`, `model`, `prop`, `animation`, `scene`, `prefab`, `shader`, `lut`, `theme`, `skybox`, `audio`) across the official repository and custom user feeds with SHA-256 verification, SemVer update tracking, and automatic dependency resolution.
- **Project Doctor**: Run **Command Palette → Run Project Doctor** to audit missing packs, broken file paths, and timeline issues, with one-click **Relink File...** (undoable) and **Install Missing Pack** quick-fixes per issue card.
- **Right-Click Create at Cursor**: Right-click anywhere in the 3D Viewport to spawn Characters, Props, VFX emitters, Lights, or Scenery right at the cursor's ground coordinate (or choose *Import ... Here...*).
- **Multi-Object Selection & Batch Editing**: Hold `Shift` or `Ctrl/Cmd` and click multiple objects in the 3D Viewport or Timeline headers to transform them together with `G`/`R`/`S` or batch-edit scale, offsets, alignment, visibility, and deletion in the **Batch Edit Inspector**.
- **Themes & Live Theme Editor**: Switch between **Dark Studio**, **Light Studio**, **High Contrast** (WCAG AAA), and custom `*.mrtheme.json` themes from **View → Theme** or **Settings**, or design your own in the **Live Theme Editor**.
- **Universal `Esc` Dismissal**: Press **`Esc`** to close any modal or floating dialog cleanly (closing nested popups and dropdowns first).
- **Languages**: Switch between **English (`en`)** and **Portuguese (`pt-BR`)** in **Settings** (or drop custom JSON catalogs into the user `locales/` directory).

---

## Next Steps

- Learn how smart transitions, stances, and layering work in **[Modular Animations & Scene Flow Graph](modular-animations.md)**.
- Direct camera shots, props, audio lip-sync, and expressions in **[Timeline & Scene Authoring](timeline-and-scene-authoring.md)**.
- Import your own models and motions in **[Characters, Rigging & Mocap](characters-rigging-and-mocap.md)**.
