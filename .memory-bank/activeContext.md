# Active Context

## Current Stage
**Phase 7 In Progress (`v1.5.0` + `[Unreleased]` Steps 7.1–7.3)**:
- **`[Unreleased]`**:
  - **Step 7.1**: Compact Lookbook/style mode dropdown menu at all window widths + playback-locked style switching across TopBar menu, `FlipRenderTier` shortcut, and Command Palette.
  - **Step 7.2**: 3D viewport right-click **Create at Cursor** context menu (`ViewportPlacementSolver`, `OrbitCameraRig` click-vs-drag detection, 3D placement reticle, submenus for Characters/Props/VFX/Lights/Scenery + "Import ... Here...").
  - **Step 7.3**: Multi-object selection (`Shift+Click`/`Ctrl+Click` in 3D viewport & Timeline headers, Command Palette select-all actions), pooled multi-object 3D selection highlights, simultaneous batch `G`/`R`/`S` viewport transforms, and **Batch Edit Inspector** (`BatchSceneObjectUpdater`, scale/offset/align/rotate/visibility/delete with atomic Undo/Redo).
  - Maintenance: Upgraded to `.NET 11`, fixed `WebcamMocapDialog`/Phase 6 dialog sizing & visibility, and fixed exported-release "Restart Now" relaunch (`OS.HasFeature("editor") && !OS.HasFeature("template")`).
- For all released versions (`v0.1.0`–`v1.5.0`), see [`CHANGELOG.md`](../CHANGELOG.md).

## Active Focus / Next Up
- **Step 7.4 — Directional Locomotion / Animation Travel Direction (Up / Down / Slopes)** (see [`.memory-bank/roadmap.md`](roadmap.md)).

## Working Notes & Non-Obvious Constraints
- **Build & Test**: `dotnet build ModularRender.sln` builds `ModularRender.Core`, `ModularRender.Core.Tests`, and `ModularRender.App` cleanly (0 warnings/errors). `dotnet test` enforces 100% `en.json` ↔ `pt-BR.json` localization key & format-placeholder parity (`LocalizationCatalogTests`) and bans `Loc.FormatFallback`.
- **Version Bump Contract**: `tools/bump_version.py` expects exact markdown patterns in `projectbrief.md` (`## Status\n**...(\`vX.Y.Z\`)**`) and `activeContext.md` (`## Current Stage\n**...(\`vX.Y.Z\`...)**:`) — always verify with `./tools/bump_version.py <target> --dry-run` if editing those headings.
- **No-Account Sketchfab Import**: Evaluated and discarded (Sketchfab Download API requires OAuth 2.0 user authentication).
