# Active Context

## Current Stage
**Phase 8 Complete (`v1.15.1` + `[Unreleased]` UI/CI polish)**:
- **`[Unreleased]`**:
  - **Expanded AI Toolkit & MCP Server (`ModularRender.Mcp`)**: Upgraded `modular-render-mcp` to 43 MCP tools, 7 resources, 5 prompts, and 17 JSON CLI subcommands covering full scene authoring/editing (Foot-Locking IK, physics/ragdoll, expressions, state cues, path splines, sceneries, audio tracks, Post-FX/skybox/LUTs, `.gdshader` templates, Audio-Reactive bindings), Project Doctor relinking & file inventory, WAV beat detection, `compare_images`, `.mrbatch.json` queues, `--frame-range`/`--no-vsync` render args, and theme/plugin/marketplace inspection; verified with `dotnet build --warnaserror` (`0` warnings/errors) and `363/363` unit tests.
  - **Universal `Escape`-to-Close for Dialogs**: Added `DialogEscapeHelper.Attach(...)` across all modal/floating `Window`, `AcceptDialog`, `ConfirmationDialog`, built-in `FileDialog`, and `ProjectLauncherOverlay` views while respecting nested popups and close/cancel guards.
  - **Resilient Linux Native File/Folder Pickers**: Centralized every file/folder picker onto `FileDialogHelper.Show(...)` obeying `AppSettings.UseNativeFileDialogs`, backed by a 3-tier Linux pipeline (`DisplayServer.FileDialogShow` XDG Desktop Portal → `zenity` with `GTK_USE_PORTAL=0` / `kdialog` fallback via `NativeFileDialogCommandBuilder` → Godot built-in `FileDialog`).
  - **CI/CD Polish**: Upgraded `actions/download-artifact` (`v8`) and `actions/upload-artifact` (`v7`), and added optional `--no-vsync` CLI flag for headless CI smoke runs while keeping default VSync behavior intact.
- For all released versions (`v0.1.0`–`v1.15.1`), see [`CHANGELOG.md`](../CHANGELOG.md).

## Active Focus / Next Up
- Phase 8 is complete through `v1.15.1`; `[Unreleased]` UI/CI fixes are ready for the next `patch` release bump (`./tools/bump_version.py patch`) or Phase 9 planning.

## Working Notes & Non-Obvious Constraints
- **Build & Test**: `dotnet build ModularRender.sln` builds `ModularRender.Core`, `ModularRender.Core.Tests`, `ModularRender.Mcp`, and `ModularRender.App` cleanly (0 warnings/errors). `dotnet test` enforces 100% `en.json` ↔ `pt-BR.json` localization key & format-placeholder parity (`LocalizationCatalogTests`) and bans `Loc.FormatFallback`. Native C++20 ABI tests run via `ctest --test-dir src/native/build --output-on-failure`.
- **Version Bump Contract**: `tools/bump_version.py` expects exact markdown patterns in `projectbrief.md` (`## Status\n**...(\`vX.Y.Z\`)**`), `activeContext.md` (`## Current Stage\n**...(\`vX.Y.Z\`...)**:`), and `README.md` (`**Current Status:** **vX.Y.Z**`) — always verify with `./tools/bump_version.py <target> --dry-run` if editing those headings.
- **No-Account Sketchfab Import**: Evaluated and discarded (Sketchfab Download API requires OAuth 2.0 user authentication).
