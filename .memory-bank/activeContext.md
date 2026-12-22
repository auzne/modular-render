# Active Context

## Current Stage
**Phase 7 Complete (`v1.8.2`)**:
- **`[Unreleased]`**:
  - **Community Pack Marketplace / Repository**: Pure-C# multi-feed client (`ModularRender.Core/Marketplace/` — `MarketplaceFeedStore`, `MarketplaceInstalledStore`, `MarketplaceArchiveValidator`, `MarketplaceCatalogClient`) with opt-in refresh (zero startup network calls), SHA-256 verification, SemVer update tracking, `CommunityMarketplaceDialog`, **Settings → Community** (`AppSettingsOverlay.Community`), Asset Browser + Command Palette entry points, `en`/`pt-BR` parity, `MarketplaceTests`, plus companion `modular-render-community` repo scaffolding (PR validator, auto-retarget to `user/<username>`, sharded `index.json` workflows, and GitHub Ruleset JSON templates).
- For all released versions (`v0.1.0`–`v1.8.2`), see [`CHANGELOG.md`](../CHANGELOG.md).

## Active Focus / Next Up
- Community Pack Marketplace core & companion `modular-render-community` workflows are implemented; next optional follow-ups are pushing `modular-render-community` + applying its `.github/rulesets/*.json` rulesets via `gh` CLI, migrating starter assets to the community repo when ready, or cutting `v1.9.0`.

## Working Notes & Non-Obvious Constraints
- **Build & Test**: `dotnet build ModularRender.sln` builds `ModularRender.Core`, `ModularRender.Core.Tests`, and `ModularRender.App` cleanly (0 warnings/errors). `dotnet test` enforces 100% `en.json` ↔ `pt-BR.json` localization key & format-placeholder parity (`LocalizationCatalogTests`) and bans `Loc.FormatFallback`.
- **Version Bump Contract**: `tools/bump_version.py` expects exact markdown patterns in `projectbrief.md` (`## Status\n**...(\`vX.Y.Z\`)**`) and `activeContext.md` (`## Current Stage\n**...(\`vX.Y.Z\`...)**:`) — always verify with `./tools/bump_version.py <target> --dry-run` if editing those headings.
- **No-Account Sketchfab Import**: Evaluated and discarded (Sketchfab Download API requires OAuth 2.0 user authentication).
