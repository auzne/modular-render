# Active Context

## Current Stage
**Phase 0 Complete (`v0.1.0`)** — Toolchain verified, repository scaffolded with SemVer starting at `0.1.0` (`Directory.Build.props` + `project.godot` + `CHANGELOG.md`), solution builds with 0 warnings/errors, unit tests pass (3/3), `godot-mono` headless smoke test verified (`MainWorkspace.cs` loading `ModularRender.Core`), and initial Phase 0 commits created. Paused awaiting user go-ahead before starting **Phase 1**.

## Completed Specifications
- **Engine & Languages**: Godot 4 (.NET) with **C#** primary + **C++ (GDExtension)** for native/heavy modules (no GDScript).
- **Licensing**: Dual license — **GPL-3.0** for code (with user-output exception) + **CC0 1.0 (Public Domain)** for built-in assets (`ASSETS_LICENSE.md`).
- **UX**: Node Graph + Timeline Hybrid.
- **Rigging**: Start with glTF 2.0 + `SkeletonProfileHumanoid` behind `ICharacterRigAdapter`, abstracted so VRM can be adopted/added later.
- **Rendering Modes**: 3 tiers — **Lightweight / Stylized** (toon, low-poly, anime/VRM-friendly on modest GPUs), **Real-Time PBR** (Godot Forward+), and **Offline Photorealistic Path-Tracing** (future bridge).
- **Export Pipeline**: Godot 4 native `PNG`/`EXR` image sequences + `IVideoEncoder` backed initially by **FFmpeg CLI raw-frame piping (`stdin`)** for `MP4`/`WebM`/`MKV` (extensible to a C++ `libav` backend later).
- **Modular Animation System**:
  - `enter` / `exit` transition clip naming (empty `exit` reverses `enter`).
  - Multiple normalized `neutral_points` + optional short crossfade blend, with per-node user override.
  - Cross-group compatibility via both `parent_groups` and optional `entry_stance` / `exit_stance` tags.
  - Phase 1: Full-body clips with Root Motion + In-Place-on-Path; Phase 2+: Upper-body & facial layering.

## Immediate Next Steps (Phase 1)
1. Implement `ModularRender.Core` animation graph & compiler (`AnimationPack`, `AnimationGraph`, `TransitionResolver`, `CompiledTrack`) with comprehensive unit tests (same-group neutral-point switches, user overrides, `enter`/`exit` and reverse-`enter` fallback, `parent_groups` + stance validation).
2. Implement `ICharacterRigAdapter` (`glTF 2.0 + SkeletonProfileHumanoid`) and create/add a minimal CC0 test humanoid + sample modular animations.
3. Build the interactive Node Graph (`GraphEdit`) + live 3D viewport playback inside `ModularRender.App`.
