# Keyboard Shortcuts, Settings & Configuration

All default shortcuts below can be customized, unbound, or reset individually in **Settings (`Ctrl/Cmd + ,`)** with automatic conflict detection across overlapping scopes (`Global`, `Viewport`, `Timeline`, and `Scene Flow Graph`).

> On macOS, `Ctrl` corresponds to **`Cmd`** and `Alt` corresponds to **`Option`**.

---

## 1. General & Workspace

| Shortcut | Action |
| :--- | :--- |
| `Ctrl + Shift + P` | Open Command Palette |
| `Ctrl + ,` | Open Settings (`Ctrl + F` searches inside Settings) |
| `F11` | Toggle Fullscreen Scene Viewer |
| `H` | Toggle Fullscreen HUD |
| `Esc` | Close active modal/floating dialog, popup, or Fullscreen Scene Viewer |
| *(Unbound)* | Open Project Launcher, Run Project Doctor, Auto-Direct Cameras, Open Community Marketplace |

## 2. File & Export

| Shortcut | Action |
| :--- | :--- |
| `Ctrl + S` | Save Project (`.mrender`) |
| `Ctrl + Shift + S` | Save Self-Contained (Bundle All Packs & Assets) |
| `Ctrl + O` | Open Project (`.mrender`)... |
| `Ctrl + E` | Export Video / Image Sequence... |
| *(Unbound)* | New Empty Project, Save Project As..., Offline Render (Blender Cycles)..., Batch Render Queue..., Export 3D Scene..., Save Scene Prefab..., Pack Creator & Validator... |

## 3. Edit

| Shortcut | Action |
| :--- | :--- |
| `Ctrl + Z` | Undo |
| `Ctrl + Y` | Redo |
| `Ctrl + Shift + Z` | Redo (Alternate) |

## 4. Playback & Camera

| Shortcut | Action |
| :--- | :--- |
| `Space` | Play / Pause |
| `C` | Toggle Director / Free Orbit Camera |
| `O` | Toggle Transition Ghosts (onion-skin preview) |
| *(Unbound)* | Restart Playback (`0.00s`), Flip PBR / Stylized Lookbook Tier |

## 5. Timeline & Markers

| Shortcut | Action |
| :--- | :--- |
| `M` | Add Marker at Playhead |
| `[` | Jump to Previous Marker |
| `]` | Jump to Next Marker |
| `F2` | Rename Selected Timeline Item *(Timeline scope)* |
| `Delete` | Delete Selected Timeline Item *(Timeline scope)* |
| *(Unbound)* | Toggle Snap-to-Marker |
| `Ctrl + Scroll` | Cursor-anchored horizontal timeline zoom |
| `Shift + Scroll` | Horizontal timeline scroll (configurable in Settings) |

## 6. 3D Viewport & View

| Shortcut | Action |
| :--- | :--- |
| `G` | Move Selected (3D Grab) *(Viewport scope)* |
| `R` | Rotate Selected (press `R` again for trackball) *(Viewport scope)* |
| `S` | Scale Selected (3D) *(Viewport scope)* |
| `X` / `Y` / `Z` | Lock axis while transforming with `G` / `R` / `S` |
| `F` | Reset Orbit Camera View *(Viewport scope)* |
| `Shift + Click` / `Ctrl + Click` | Multi-select objects in 3D Viewport or Timeline headers |
| `Right-Click` | Open **Create at Cursor** context menu in 3D Viewport |
| *(Unbound)* | Toggle 3D Path Splines, Toggle 3D Light Gizmos, Retract All Dock Panels, Reset Default Dock Layout |

## 7. Scene Flow Graph *(Graph scope)*

| Shortcut | Action |
| :--- | :--- |
| `Ctrl + X` | Cut Selected Nodes |
| `Ctrl + C` | Copy Selected Nodes |
| `Ctrl + V` | Paste Nodes |
| `Ctrl + D` | Duplicate Selected Nodes |
| `Ctrl + A` | Select All Nodes |

---

## 8. Key Settings Overview

Open **Settings** (`Ctrl/Cmd + ,`) to configure software-wide preferences persisted in `app_settings.json`:

- **Graphics & Viewport**
  - **Graphics Backend**: `Vulkan` (Forward+, default/recommended) or `OpenGL` (Compatibility mode for older GPUs, VMs, or driver workarounds — writes `override.cfg` and prompts to restart).
  - **MSAA**: `Off`, `2x`, `4x`, or `8x`.
  - **VSync** & **Max FPS** cap (`0` = Unlimited).
  - **Default Lookbook Preset**, **Orbit Sensitivity** (`0.25–3.0`), **Invert Orbit Y**, and **Show Selection Highlight**.
- **Workspace & Controls**
  - **Integrated Title Bar** (borderless unified header chrome).
  - **Theme**: Built-in **Dark Studio**, **Light Studio**, and **High Contrast** (WCAG AAA accessibility preset), plus **user-defined JSON themes** (`*.mrtheme.json`). Open the **Live Theme Editor** directly from Settings or the Command Palette (`Ctrl/Cmd + Shift + P` → *Open Live Theme Editor...*) to customize colors with real-time workspace preview, live WCAG contrast ratios, import/export, and external JSON reloading.
  - **Show Launcher on Startup**, **Native File Dialogs** (wired consistently across every picker in the studio; on Linux uses a resilient 3-tier pipeline: XDG Desktop Portal → direct `zenity`/`kdialog` fallback → Godot built-in `FileDialog`), **Invert Timeline Scroll**, **Confirm Unsaved on Exit**.
  - **Auto-Save**: Enable/disable, interval (`1–60` min, default `3`), max rolling backups (`1–20`, default `5`).
  - **Defaults**: Loop playback, Transition Ghosts, Prop Anchor gizmos, Scene Flow snap-to-grid.
- **Language & Custom Translations**
  - Ships with **English (`en`)** and **Brazilian Portuguese (`pt-BR`)** at 100% key parity.
  - Drop additional UTF-8 JSON locale catalogs into the user `locales/` directory below to add community translations.
- **Export & External Tools**
  - Custom paths for **FFmpeg**, **Blender 3.6+**, and **Python 3** (overrides automatic PATH/Homebrew discovery).
  - **Prefer Native `libav` Encoder**: When the C++20 GDExtension is built with `libav`, uses in-process encoding for supported software video exports (transparently falling back to FFmpeg CLI for audio muxing or GPU hardware encoders).
- **Keyboard Shortcuts**
  - Rebind, unbind, search, and reset any action in the catalog above.
- **Plugins (Opt-In Trust)**
  - Install `.mrplugin`/`.zip` archives or local plugin folders, create the **Director Notes** sample plugin, inspect capabilities & SHA-256 fingerprints via **Review & Trust...**, and enable/disable, revoke trust, reload, or uninstall plugins. See [Plugins & Extensions](plugins-and-extensions.md).
- **Community Marketplace**
  - Manage official (`auzne/modular-render-community`) and custom `https://`/`file://` feeds, clear HTTP `ETag` / feed caches, and toggle **Show NSFW Community Content** (disabled by default; NSFW items are tagged with `[NSFW]` badges and content warnings).

---

## 9. Configuration, Themes, Plugins, Marketplace & Auto-Save Locations

| Platform | Configuration Directory | Auto-Save | Custom Themes | Custom Plugins | Marketplace Data | Custom Locales |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **Linux** | `$XDG_CONFIG_HOME/modular-render` *(default `~/.config/modular-render`)* | `<config>/autosave` | `<config>/themes` | `<config>/plugins` | `<config>/marketplace` | `<config>/locales` |
| **Windows** | `%APPDATA%\modular-render` | `<config>\autosave` | `<config>\themes` | `<config>\plugins` | `<config>\marketplace` | `<config>\locales` |
| **macOS** | `~/Library/Application Support/modular-render` | `<config>/autosave` | `<config>/themes` | `<config>/plugins` | `<config>/marketplace` | `<config>/locales` |

### Authoring Custom Themes (`*.mrtheme.json`)

You can create custom themes using the in-app **Live Theme Editor** or by dropping any `.mrtheme.json` (or `.json`) file into `<config>/themes/` and clicking **Reload** (or restarting Modular Render). Custom themes inherit all unspecified color tokens from `base_theme` (`"dark"`, `"light"`, or `"high-contrast"`), so you only need to specify the tokens you want to override:

```json
{
  "schema_version": 1,
  "id": "midnight-amber",
  "name": "Midnight Amber",
  "author": "Your Name",
  "description": "Warm amber accents on deep studio surfaces.",
  "base_theme": "dark",
  "is_light": false,
  "is_high_contrast": false,
  "colors": {
    "BackgroundBase": "#141210",
    "SurfacePanel": "#1C1916",
    "AccentPrimary": "#E58B2E",
    "AccentHover": "#F5A44C",
    "BorderAccent": "#F5A44C"
  }
}
```

---

## Related Guides

- [Getting Started](getting-started.md) — Workspace tour and docking tips.
- [Troubleshooting & FAQ](troubleshooting-and-faq.md) — When to switch Vulkan → OpenGL Compatibility or configure external tool paths.
