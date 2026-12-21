# Active Context

## Current Stage
**Phase 6 Completed (`v1.4.0` + `[Unreleased]`)**:
- **`[Unreleased]` (Steps 6.10–6.12 — ready for next `minor` release `v1.5.0`)**:
  - **Step 6.10**: Customizable Keyboard Shortcuts (`KeyBinding`, `ShortcutCatalog`, `KeyboardShortcutMap`, Settings **Keyboard Shortcuts** tab) & fuzzy **Command Palette** (`Ctrl+Shift+P`, `CommandPaletteOverlay`).
  - **Step 6.11**: Deterministic Particle / VFX Props (`ScenePropKind.ParticleEmitter`, `ParticleVfxEvaluator`, 5 studio presets, `MultiMeshInstance3D` + `.gdshader`, 3D export & Cycles parity).
  - **Step 6.12**: Pure-C# `.bvh` mocap parser/writer (`BvhMotionParser`, `BvhMotionWriter`, CMU/Bandai Namco bone aliases) + 3D pose-to-BVH solver (`WebcamPoseSolver`, `WebcamMocapBridge`, `WebcamMocapDialog`).
- For all prior releases (`v0.1.0`–`v1.4.0`), see [`CHANGELOG.md`](../CHANGELOG.md).

## Active Focus / Next Up
- Ready to cut `v1.5.0` via `./tools/bump_version.py minor` (after user confirmation) and select next priorities from [`.memory-bank/roadmap.md`](roadmap.md) Backlog (or start Phase 7).

## Working Notes & Non-Obvious Constraints
- **Build & Test**: `dotnet build ModularRender.sln` builds `ModularRender.Core`, `ModularRender.Core.Tests`, and `ModularRender.App` cleanly (0 warnings/errors). `dotnet test` enforces 100% `en.json` ↔ `pt-BR.json` localization key & format-placeholder parity (`LocalizationCatalogTests`) and bans `Loc.FormatFallback`.
- **Version Bump Contract**: `tools/bump_version.py` expects exact markdown patterns in `projectbrief.md` (`## Status\n**...(\`vX.Y.Z\`)**`) and `activeContext.md` (`## Current Stage\n**...(\`vX.Y.Z\`...)**:`) — always verify with `./tools/bump_version.py <target> --dry-run` if editing those headings.
- **No-Account Sketchfab Import**: Evaluated and discarded (Sketchfab Download API requires OAuth 2.0 user authentication).
