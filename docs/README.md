# Modular Render Documentation

Welcome to the documentation hub for **Modular Render** — an open-source, cross-platform 3D rendering and modular animation studio.

## Guides & References
- **[Exporting, 3D Scene Export, Headless CLI & Packaging](export-and-packaging.md)** — Interactive video/image export, GPU hardware encoders, Headless Blender Cycles path-tracing, native `glTF`/`OpenUSD`/`FBX` 3D scene export, `--render` & `--export-3d` CLI reference, portable `.mrender`/`.mrpack`/`.mranim` archives, and release checksum/GPG/provenance verification.
- **[Project Overview & Development Setup](../README.md)** — Feature overview, licensing, technology stack, and building from source.
- **[Modular Animation System Specification](../.memory-bank/animation-system.md)** — Schema reference for modular animations (`group_id`, `neutral_points`, `enter`/`exit`, `inherits_from`, `clip_overrides`, `affected_body_parts`, `participants`, `parameters`, and compatibility routing).
- **[System Architecture & Patterns](../.memory-bank/systemPatterns.md)** — Engine-agnostic `ModularRender.Core` vs. Godot 4 `ModularRender.App` subsystem design.
- **[Roadmap & Post-1.0 Backlog](../.memory-bank/roadmap.md)** — Completed v1.0.0 milestones (Phases 0–5) and future post-1.0 ideas.
- **[Changelog](../CHANGELOG.md)** — Complete release history following Keep a Changelog 1.1.0.
- **[Built-In Assets License (CC0 1.0)](../ASSETS_LICENSE.md)** & **[Source Code License (GPL-3.0)](../LICENSE)** — Licensing terms and user-output ownership clarification.

## Essential Studio Shortcuts

| Shortcut | Action |
| --- | --- |
| `Space` | Play / Pause timeline |
| `Ctrl/Cmd + S` / `Ctrl/Cmd + Shift + S` | Save `.mrender` project / Save Self-Contained (bundle all assets) |
| `Ctrl/Cmd + O` | Open `.mrender` project |
| `Ctrl/Cmd + Z` / `Ctrl/Cmd + Y` (or `Ctrl/Cmd + Shift + Z`) | Undo / Redo |
| `Ctrl/Cmd + E` | Open Export Video / Image Sequence dialog |
| `Ctrl/Cmd + ,` | Open Settings overlay (`Ctrl/Cmd + F` focuses search inside Settings) |
| `F11` | Toggle Fullscreen Scene Viewer (`H` toggles pure edge-to-edge HUD; `Esc` exits) |
| `C` | Toggle Free-Orbit Camera vs. Timeline Camera / Director Assist |
| `O` | Toggle Amber/Cyan Transition Ghosts (onion-skin preview) |
| `G` / `R` / `S` | Blender-style Viewport Move / Full 3D Rotate (`R→R` trackball, `X`/`Y`/`Z` axis locks) / Scale |
| `F2` / `Delete` | Rename / Delete selected timeline item |
| `Ctrl/Cmd + C / X / V / D / A` | Copy / Cut / Paste / Duplicate / Select All in Scene Flow Graph |
| `Ctrl/Cmd + Scroll` (Timeline) | Cursor-anchored horizontal timeline zoom |
| `Shift + Scroll` (Timeline) | Horizontal timeline scroll |
