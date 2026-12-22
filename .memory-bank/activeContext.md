# Active Context

## Current Stage
**Phase 7 In Progress (`v1.6.0` released; `[Unreleased]` active)**:
- **`[Unreleased]`**:
  - **Step 7.5**: GitHub Wiki & creator documentation in `docs/` with automated GitHub Actions sync workflow.
  - **Step 7.6**: User-defined JSON themes (`*.mrtheme.json` in `<config>/themes/`), pure-C# `WorkspaceThemeTokenCatalog` (116 tokens + WCAG contrast helpers) & `UserThemeLibrary`, built-in WCAG AAA **High Contrast** (`high-contrast`) preset, non-blocking **Live Theme Editor** (`ThemeEditorDialog`) with real-time preview, Settings/Command Palette integration, `en`/`pt-BR` parity, and `ThemeLibraryTests`.
  - **Step 7.7**: Native C++20 GDExtension modules (`src/native/` CMake + Godot 4.8 `gdextension_interface.h` C ABI + `modular_render_native.gdextension`) delivering a deterministic 3D WCSPH liquid solver (`SphLiquidVolume` + `SphLiquidStageNode` + managed C# fallback), optional in-process `libav` video encoder (`LibavNativeVideoEncoder` with automatic FFmpeg CLI fallback), CI/CD builds (`ci.yml`/`cd.yml`), `en`/`pt-BR` parity, and `NativeModulesTests`.
- For all released versions (`v0.1.0`–`v1.6.0`), see [`CHANGELOG.md`](../CHANGELOG.md).

## Active Focus / Next Up
- Ready to test User-Defined Themes & Native C++ GDExtension modules in Godot, cut the next minor release via `./tools/bump_version.py minor` when ready, or proceed to the next backlog item (e.g., User-Created Plugins or AI Toolkit / MCP Server) in [`.memory-bank/roadmap.md`](roadmap.md).

## Working Notes & Non-Obvious Constraints
- **Build & Test**: `dotnet build ModularRender.sln` builds `ModularRender.Core`, `ModularRender.Core.Tests`, and `ModularRender.App` cleanly (0 warnings/errors). `dotnet test` enforces 100% `en.json` ↔ `pt-BR.json` localization key & format-placeholder parity (`LocalizationCatalogTests`) and bans `Loc.FormatFallback`.
- **Version Bump Contract**: `tools/bump_version.py` expects exact markdown patterns in `projectbrief.md` (`## Status\n**...(\`vX.Y.Z\`)**`) and `activeContext.md` (`## Current Stage\n**...(\`vX.Y.Z\`...)**:`) — always verify with `./tools/bump_version.py <target> --dry-run` if editing those headings.
- **No-Account Sketchfab Import**: Evaluated and discarded (Sketchfab Download API requires OAuth 2.0 user authentication).
