# Active Context

## Current Stage
**Phase 8 Active (`v1.13.0` + `[Unreleased]`)**:
- **`[Unreleased]`**:
  - **Borderless Window Startup on Wayland / Niri**: Enabled `display/window/size/borderless=true` at startup in `project.godot`.
  - **Lazy `SequencerInspectorPanel` Decomposition**: Converted the 17 eagerly built sections from 12 partial classes into 18 independent, lazily instantiated `SequencerInspectorSectionBase` controls + 4 focused subsections (`SequencerInspectorContext`, `UI/Inspector/*InspectorSection.cs`), verified with `dotnet build` (`0` warnings/errors), `dotnet test` (`335/335`), and Godot 4.8 headless import/smoke test.
- For all released versions (`v0.1.0`–`v1.13.0`), see [`CHANGELOG.md`](../CHANGELOG.md).

## Active Focus / Next Up
- Next Phase 8 roadmap item: **Decompose `MainWorkspace` & `CharacterStageController`** (split out `CliRunner`, `FileDialogCoordinator` using `FileDialogHelper`, `AutoSaveCoordinator`, and `PhysicsBakeCoordinator`).

## Working Notes & Non-Obvious Constraints
- **Build & Test**: `dotnet build ModularRender.sln` builds `ModularRender.Core`, `ModularRender.Core.Tests`, `ModularRender.Mcp`, and `ModularRender.App` cleanly (0 warnings/errors). `dotnet test` enforces 100% `en.json` ↔ `pt-BR.json` localization key & format-placeholder parity (`LocalizationCatalogTests`) and bans `Loc.FormatFallback`.
- **Version Bump Contract**: `tools/bump_version.py` expects exact markdown patterns in `projectbrief.md` (`## Status\n**...(\`vX.Y.Z\`)**`) and `activeContext.md` (`## Current Stage\n**...(\`vX.Y.Z\`...)**:`) — always verify with `./tools/bump_version.py <target> --dry-run` if editing those headings.
- **No-Account Sketchfab Import**: Evaluated and discarded (Sketchfab Download API requires OAuth 2.0 user authentication).
