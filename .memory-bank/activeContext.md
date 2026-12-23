# Active Context

## Current Stage
**Phase 7 Complete (`v1.9.0`)**:
- **`[Unreleased]`**:
  - **Community Marketplace UX & Expanded Categories**: Larger `CommunityMarketplaceDialog` (`1240×780`) with dedicated author-only search + vertical sidebar (**All Authors**, **Installed**, **Updates Available**, per-author groups), global all-user search bar, dynamic horizontal category filter pills (hiding 0-count tabs), double-click install/update, 11 supported asset categories (`pack`, `model`, `prop`, `animation`, `scene`, `prefab`, `shader`, `lut`, `theme`, `skybox`, `audio`), backward-compatible `authors[]`/`categories{}`/`subcategory`/`shard_url` index summaries, and reorganized `auzne` catalog on `modular-render-community` (`pack: 2`, `prefab: 13`, `prop: 7`, `scene: 1`).
- For all released versions (`v0.1.0`–`v1.9.0`), see [`CHANGELOG.md`](../CHANGELOG.md).

## Active Focus / Next Up
- Marketplace UX overhaul and 11-category expansion are complete across both repositories; ready to test interactively in Modular Render or cut `v1.10.0` / `v1.9.1` via `./tools/bump_version.py`.

## Working Notes & Non-Obvious Constraints
- **Build & Test**: `dotnet build ModularRender.sln` builds `ModularRender.Core`, `ModularRender.Core.Tests`, and `ModularRender.App` cleanly (0 warnings/errors). `dotnet test` enforces 100% `en.json` ↔ `pt-BR.json` localization key & format-placeholder parity (`LocalizationCatalogTests`) and bans `Loc.FormatFallback`.
- **Version Bump Contract**: `tools/bump_version.py` expects exact markdown patterns in `projectbrief.md` (`## Status\n**...(\`vX.Y.Z\`)**`) and `activeContext.md` (`## Current Stage\n**...(\`vX.Y.Z\`...)**:`) — always verify with `./tools/bump_version.py <target> --dry-run` if editing those headings.
- **No-Account Sketchfab Import**: Evaluated and discarded (Sketchfab Download API requires OAuth 2.0 user authentication).
