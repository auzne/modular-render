# Active Context

## Current Stage
**Phase 7 Complete (`v1.9.0`)**:
- **`[Unreleased]`**:
  - **Community Marketplace UX, Dependencies & Category Colors**: Larger `CommunityMarketplaceDialog` (`1240×780`) with dedicated author-only search + vertical sidebar (**All Authors**, **Installed**, **Updates Available**, per-author groups), global all-user search bar, theme-colored horizontal category pills (11 categories with 11 theme tokens integrated into Dark/Light/High Contrast & Theme Editor), color-coded asset cards with double-click install/update, optional dependency resolution (explicit + auto-inferred pack dependencies in `modular-render-community` with an in-app warning dialog to install selected item only or all dependencies), and reorganized `auzne` catalog on `modular-render-community` (`pack: 2`, `prefab: 13`, `prop: 7`, `scene: 1`, 5 items with auto-inferred dependencies).
- For all released versions (`v0.1.0`–`v1.9.0`), see [`CHANGELOG.md`](../CHANGELOG.md).

## Active Focus / Next Up
- Marketplace UX overhaul and 11-category expansion are complete across both repositories; ready to test interactively in Modular Render or cut `v1.10.0` / `v1.9.1` via `./tools/bump_version.py`.

## Working Notes & Non-Obvious Constraints
- **Build & Test**: `dotnet build ModularRender.sln` builds `ModularRender.Core`, `ModularRender.Core.Tests`, and `ModularRender.App` cleanly (0 warnings/errors). `dotnet test` enforces 100% `en.json` ↔ `pt-BR.json` localization key & format-placeholder parity (`LocalizationCatalogTests`) and bans `Loc.FormatFallback`.
- **Version Bump Contract**: `tools/bump_version.py` expects exact markdown patterns in `projectbrief.md` (`## Status\n**...(\`vX.Y.Z\`)**`) and `activeContext.md` (`## Current Stage\n**...(\`vX.Y.Z\`...)**:`) — always verify with `./tools/bump_version.py <target> --dry-run` if editing those headings.
- **No-Account Sketchfab Import**: Evaluated and discarded (Sketchfab Download API requires OAuth 2.0 user authentication).
