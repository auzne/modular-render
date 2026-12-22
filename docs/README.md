# Modular Render Documentation

Welcome to the documentation for **Modular Render** (`v1.6.0`) — an open-source, cross-platform 3D animation and rendering studio built around a **Node Graph + Timeline Hybrid** workflow.

Create scenes, chain modular animations, direct cameras, simulate deterministic physics, and render video or 3D exports — all without writing code.

---

## Start Here

| If you want to... | Read |
| :--- | :--- |
| Install, launch, tour the studio, and build your first scene | [Getting Started](getting-started.md) |
| Understand modular animations, transitions, layering, and packs | [Modular Animations & Scene Flow Graph](modular-animations.md) |
| Direct cameras, props, splines, audio lip-sync, expressions, and prefabs | [Timeline & Scene Authoring](timeline-and-scene-authoring.md) |
| Import characters (`.glb`, `.fbx`, `.vrm`, `.pmx`), motions, or webcam mocap | [Characters, Rigging & Mocap](characters-rigging-and-mocap.md) |
| Configure SpringBone, ragdoll, contact, soft-tissue, liquids, or particles | [Physics, Deformation, Liquids & VFX](physics-and-vfx.md) |
| Tune Lookbooks, lights, HDRIs, `.cube` LUTs, Post-FX, and `.gdshader` effects | [Lookbooks, Lighting, Color & Shaders](lighting-lookbooks-and-shaders.md) |
| Render videos, Blender Cycles, 3D scene exports, batch queues, or CLI jobs | [Exporting, CLI Rendering & Packaging](export-and-packaging.md) |
| Look up shortcuts, preferences, localization, and config paths | [Keyboard Shortcuts & Settings](shortcuts-and-settings.md) |
| Fix common problems or check licensing and compatibility answers | [Troubleshooting & FAQ](troubleshooting-and-faq.md) |

---

## At a Glance: Three Rendering Tiers

Modular Render lets you author once and choose the output quality that fits your hardware or shot:

1. **Lightweight / Stylized** — Fast cel-shading (`Anime Cel + Ink Outlines`) and clay preview (`Clay Mannequin`) modes for smooth blocking on modest GPUs.
2. **Real-Time PBR** — Godot 4 Forward+ (Vulkan, with optional OpenGL Compatibility) studio lighting (`Soft Studio PBR`, `Golden Hour Rim`, `High-Contrast Noir`) for interactive preview and fast video export.
3. **Offline Path-Tracing** — Headless **Blender Cycles** bridge consuming deterministically baked `.glb` + `*.mrscene.json` scenes for cinematic path-traced renders.

---

## Project Links

- [Project README & Build Instructions](../README.md) — Tech stack, repository layout, and compiling from source.
- [Changelog](../CHANGELOG.md) — Full release history (Keep a Changelog 1.1.0).
- [Roadmap & Backlog](../.memory-bank/roadmap.md) — Completed phases (`v0.1.0`–`v1.6.0`) and upcoming ideas.
- [System Architecture Notes](../.memory-bank/systemPatterns.md) — Technical overview of `ModularRender.Core` and `ModularRender.App`.
- [Animation Data Schema](../.memory-bank/animation-system.md) — Detailed technical field specification for `ModularAnimation`.
- [Source License (GPL-3.0)](../LICENSE) & [Built-In Assets License (CC0 1.0)](../ASSETS_LICENSE.md).

---

## Porting to GitHub Wiki

Every page in `docs/` uses a flat layout designed to work both in this repository and inside a GitHub Wiki (with [`_Sidebar.md`](_Sidebar.md) ready for automatic sidebar navigation):

1. Clone your repository's `.wiki.git` repo.
2. Copy all `docs/*.md` files into the root of the wiki repo.
3. Rename `README.md` to `Home.md` (and optionally adjust repo-relative links like `../CHANGELOG.md` to full GitHub URLs).
4. GitHub Wiki resolves both `page-name` and `page-name.md` links cleanly — verify any links to files outside `docs/` point to your GitHub branch URL.
