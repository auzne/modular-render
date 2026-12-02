# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added
- Phase 1 `ModularRender.Core` animation engine & unit tests (26/26 passing):
  - Unified `.mranim`/`.mrpack` pack manifest (`AnimationPackManifest`), ZIP/directory bundle loader & writer with path-traversal protection (`AnimationPackLoader`), and pack/group/tag catalog (`AnimationLibrary`).
  - Global `CompatibilityGraph` indexing shared groups (with stance-mismatch warnings), `parent_groups`, `entry_stance`/`exit_stance`, dedicated bridge animation detection, and group-level compatibility map summaries.
  - Simple-path `AutoConnector` supporting Dijkstra shortest-path and deterministic seeded `RandomBridge` modes with `max_hops` bounds, tag filters, and cycle/meandering prevention.
  - Command-driven Undo/Redo subsystem (`IEditCommand`, `CompositeCommand`, `CommandHistory`) and serializable `SceneFlowGraph` with built-in per-node parameters (`speed`, `loop_count`, `duration_seconds`, `neutral_point_override`, `blend_seconds_override`, `mirror`, `motion_mode_override`) and atomic `ExpandBridgeCommand`.
  - Deterministic `TransitionResolver` and `SceneGraphCompiler` producing `CompiledTrack` timelines (intra-group neutral-point phase alignment, cross-group `enter`/`exit`/reversed-`enter` playback, live auto-bridging, soft overrides, blend clamping, diagnostics, and explicit-time `Evaluate(t)` sampling).
- `PackId`, `LocalId`, pack-qualified `Id`, `DisplayName`, `Tags`, and structural `Validate()` checks on `ModularAnimation`, plus hybrid clip duration metadata (`AnimationClipRef.DurationSeconds` + `IClipMetadataProvider`) with expanded unit test coverage.
- Audio input/codec and `VideoPixelFormat` (`Rgba8`/`RgbaHalf`) options on `VideoExportSettings`.
- Cross-platform repository hygiene files (`.gitattributes`, `.editorconfig`) and centralized C# analyzer/build settings in `Directory.Build.props`.
- Default `WorldEnvironment` (procedural sky + ambient lighting), `own_world_3d`, directional shadows, and reference studio floor in `MainWorkspace.tscn`.
- GitHub Actions CI workflow (`.github/workflows/ci.yml`) building `ModularRender.sln` and running unit tests on Linux & Windows, plus a cached Linux headless Godot 4.7.2 `.NET` smoke test.

### Changed
- Disabled `ImplicitUsings` in `Directory.Build.props` and added explicit `using` directives across all C# source and test files.
- Expanded project specifications and roadmap (`memory-bank/`) to include built-in & creator-defined animation parameters, global Animation Compatibility Graph, shortest-path & seeded Random Bridge Auto-Connector (simple-path cycle prevention, configurable `max_hops` node parameter defaulting to `3`, and "Expand into Nodes"), command-based Undo/Redo starting in Phase 1, instant runtime Stylized ↔ PBR preset switching (OpenGL Compatibility low priority), unified ZIP `.mranim`/`.mrpack` bundles, hybrid `.mrender` project packaging, Phase 3–4 Contact IK height adjustments, model-defined + software-simulated hair physics, and a low-priority backlog item for deterministic object deformation.
- Added Godot `.NET` local NuGet source setup note to `README.md`.
- Documented staged macOS support plan in `memory-bank/roadmap.md` and `memory-bank/systemPatterns.md` (macOS-friendly cross-platform habits in Phases 1–2, experimental `macos-latest` CI & unsigned `arm64` build in Phase 3, full support in Phase 4).

## [0.1.0] - 2026-12-02

### Added
- Project memory bank (`memory-bank/`) and workspace agent rules (`AGENTS.md`) capturing specifications, modular animation design, system architecture, and phased roadmap.
- Dual-licensing documentation: GPL-3.0 for source code (`LICENSE`, with user-output clarification in `README.md`) and CC0 1.0 Universal for built-in assets (`ASSETS_LICENSE.md`).
- Pure-C# domain library (`src/ModularRender.Core`) with initial modular animation schema (`ModularAnimation`, `AnimationClipRef`, `MotionMode`) and core abstractions (`ICharacterRigAdapter`, `IVideoEncoder`).
- xUnit test project (`src/ModularRender.Core.Tests`) with initial schema and JSON round-trip unit tests.
- Godot 4.7 `.NET` workspace shell (`src/ModularRender.App`) featuring a split 3D Viewport, `GraphEdit` Node Graph, and Timeline dock layout.
- Solution file (`ModularRender.sln`), `.gitignore`, and placeholder directories for native C++ GDExtensions (`src/native/`), built-in CC0 packs (`assets/builtin-packs/`), and documentation (`docs/`).
