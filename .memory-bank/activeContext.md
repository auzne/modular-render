# Active Context

## Current Stage
**Phase 7 Complete (`v1.10.0`)**:
- **`[Unreleased]`**:
  - **Community Marketplace UX, Dependencies, NSFW Controls & Index v2**: Larger `CommunityMarketplaceDialog` (`1240×780`) + larger Missing Dependencies dialog (`720×480`), author-only search + vertical sidebar, global all-user search, sort dropdown (`Name`, `Recently Updated`, `Smallest`, `Largest`), 11 theme-colored asset categories, cycle-safe dependency resolution, opt-in NSFW filtering (`AppSettings.ShowNsfwCommunityContent = false` by default + `[NSFW]` badges), HTTP `ETag`/`304` feed caching, Pack **Enable/Disable** toggle (replacing inline `"x"`), removed Prefab inline `"x"`, moved test generators out of `tools/` into `src/ModularRender.Core.Tests/Fixtures/Generators/`, added `CONTRIBUTING.md` / `CODE_OF_CONDUCT.md` / `COMMUNITY_GUIDELINES.md`, and upgraded `modular-render-community` to `schema_version: 2` with deterministic per-item timestamps.
- For all released versions (`v0.1.0`–`v1.9.0`), see [`CHANGELOG.md`](../CHANGELOG.md).

## Active Focus / Next Up
- Marketplace UX overhaul and 11-category expansion are complete across both repositories; ready to test interactively in Modular Render or cut `v1.10.0` / `v1.9.1` via `./tools/bump_version.py`.

## Working Notes & Non-Obvious Constraints
- **Build & Test**: `dotnet build ModularRender.sln` builds `ModularRender.Core`, `ModularRender.Core.Tests`, and `ModularRender.App` cleanly (0 warnings/errors). `dotnet test` enforces 100% `en.json` ↔ `pt-BR.json` localization key & format-placeholder parity (`LocalizationCatalogTests`) and bans `Loc.FormatFallback`.
- **Version Bump Contract**: `tools/bump_version.py` expects exact markdown patterns in `projectbrief.md` (`## Status\n**...(\`vX.Y.Z\`)**`) and `activeContext.md` (`## Current Stage\n**...(\`vX.Y.Z\`...)**:`) — always verify with `./tools/bump_version.py <target> --dry-run` if editing those headings.
- **No-Account Sketchfab Import**: Evaluated and discarded (Sketchfab Download API requires OAuth 2.0 user authentication).
