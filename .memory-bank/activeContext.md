# Active Context

## Current Stage
**Phase 6 Completed (`v1.5.0` + `[Unreleased]` maintenance)**:
- **`[Unreleased]`**: Upgraded to `.NET 11`, fixed `WebcamMocapDialog`/Phase 6 dialog sizing & visibility, and fixed exported-release "Restart Now" relaunch (`OS.HasFeature("editor") && !OS.HasFeature("template")`).
- For all released versions (`v0.1.0`–`v1.5.0`), see [`CHANGELOG.md`](../CHANGELOG.md).

## Active Focus / Next Up
- Begin **Phase 7** from [`.memory-bank/roadmap.md`](roadmap.md) (Steps 7.1–7.4: compact style/Lookbook menu & playback lock, viewport right-click object creation at cursor, multi-object selection & batch updates, directional locomotion up/down/slopes) or cut a `patch` release (`v1.5.1`) for current `[Unreleased]` fixes.

## Working Notes & Non-Obvious Constraints
- **Build & Test**: `dotnet build ModularRender.sln` builds `ModularRender.Core`, `ModularRender.Core.Tests`, and `ModularRender.App` cleanly (0 warnings/errors). `dotnet test` enforces 100% `en.json` ↔ `pt-BR.json` localization key & format-placeholder parity (`LocalizationCatalogTests`) and bans `Loc.FormatFallback`.
- **Version Bump Contract**: `tools/bump_version.py` expects exact markdown patterns in `projectbrief.md` (`## Status\n**...(\`vX.Y.Z\`)**`) and `activeContext.md` (`## Current Stage\n**...(\`vX.Y.Z\`...)**:`) — always verify with `./tools/bump_version.py <target> --dry-run` if editing those headings.
- **No-Account Sketchfab Import**: Evaluated and discarded (Sketchfab Download API requires OAuth 2.0 user authentication).
