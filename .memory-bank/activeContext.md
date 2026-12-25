# Active Context

## Current Stage
**Phase 7 Complete (`v1.10.0`)**:
- **`[Unreleased]`**:
  - **Security, Reliability, Native C++20, App Lifecycle & CI/CD Hardening**: Fixed MCP `apply_prefab` workspace sandbox bypass, `PluginCatalogManager.UninstallPlugin` path traversal & bounded/symlink-safe `.mrplugin` extraction, Marketplace cross-scheme SSRF/redirect downgrade, streaming ZIP decompression caps, `304 Not Modified` missing-cache refetch, Blender Alembic Python f-string injection, `NativeModuleRuntime` P/Invoke bounds & volatile double-checked locking, subprocess pipe deadlocks & orphaned Blender cleanup, atomic temp-file saves (`AtomicFileWriter`) + streaming ZIP/SHA-256 I/O, C++ `extern "C"` exception guards & bounded SPH grid allocation, Godot App `ThemeChanged`/CTS/`Image`/native disposal leaks, unified `SceneStageEvaluator` refactor, Linux CI `libav` cache-hit runtime libs, `cd.yml` env-scoped inputs/permissions, and `bump_version.py` + docs hygiene.
- For all released versions (`v0.1.0`–`v1.10.0`), see [`CHANGELOG.md`](../CHANGELOG.md).

## Active Focus / Next Up
- Ready to test interactively or cut the next patch release (`v1.10.1`) via `./tools/bump_version.py`.

## Working Notes & Non-Obvious Constraints
- **Build & Test**: `dotnet build ModularRender.sln` builds `ModularRender.Core`, `ModularRender.Core.Tests`, `ModularRender.Mcp`, and `ModularRender.App` cleanly (0 warnings/errors). `dotnet test` enforces 100% `en.json` ↔ `pt-BR.json` localization key & format-placeholder parity (`LocalizationCatalogTests`) and bans `Loc.FormatFallback`.
- **Version Bump Contract**: `tools/bump_version.py` expects exact markdown patterns in `projectbrief.md` (`## Status\n**...(\`vX.Y.Z\`)**`) and `activeContext.md` (`## Current Stage\n**...(\`vX.Y.Z\`...)**:`) — always verify with `./tools/bump_version.py <target> --dry-run` if editing those headings.
- **No-Account Sketchfab Import**: Evaluated and discarded (Sketchfab Download API requires OAuth 2.0 user authentication).
