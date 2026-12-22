# Active Context

## Current Stage
**Phase 7 Complete (`v1.8.1`)**:
- **`[Unreleased]`**:
  - **Step 7.8**: User-created plugin system (`ModularRender.Core/Plugins/` + `ModularRender.App/scripts/Plugins/`) with strict opt-in SHA-256 fingerprint trust pinning (`plugin_trust.json`), compiled C# (`AssemblyLoadContext`) & declarative JSON manifest plugins, `.mrplugin` archive install, dynamic dock panels & floating windows (`PluginDeclarativePanelView` + optional `IGodotPluginUiProvider`), backward-compatible `plugin_properties` on `SceneProject` with Undo/Redo (`SetPluginPropertyCommand`/`RemovePluginPropertyCommand`), Command Palette actions, **Settings → Plugins** + **Plugin Trust Review Dialog**, `en`/`pt-BR` parity, `docs/plugins-and-extensions.md`, and `PluginSystemTests`.
  - **Step 7.9**: Zero-dependency AI Toolkit & MCP Server (`src/ModularRender.Mcp/` — `modular-render-mcp`) built on `ModularRender.Core` providing both a Model Context Protocol JSON-RPC 2.0 `stdio` server (16 tools, 3 resources, 3 prompts) and direct JSON CLI subcommands for pack inspection, `AutoConnector` pathfinding, `.mrender` scene authoring, `TimelineCompiler` diagnostics, and validated headless `--render` / `--export-3d` invocation (with `--workspace` sandboxing & `dry_run`), plus `docs/ai-toolkit-and-mcp.md` and `McpToolkitTests`.
  - High-Contrast theme legibility fix in Compatibility Map and Timeline.
- For all released versions (`v0.1.0`–`v1.7.0`), see [`CHANGELOG.md`](../CHANGELOG.md).

## Active Focus / Next Up
- Phase 7 roadmap items (Steps 7.1–7.9) are complete! Ready to test Plugins & `modular-render-mcp` interactively, cut `v1.8.0` via `./tools/bump_version.py minor`, or pick up future backlog items (Community Pack Marketplace or additional translations) in [`.memory-bank/roadmap.md`](roadmap.md).

## Working Notes & Non-Obvious Constraints
- **Build & Test**: `dotnet build ModularRender.sln` builds `ModularRender.Core`, `ModularRender.Core.Tests`, and `ModularRender.App` cleanly (0 warnings/errors). `dotnet test` enforces 100% `en.json` ↔ `pt-BR.json` localization key & format-placeholder parity (`LocalizationCatalogTests`) and bans `Loc.FormatFallback`.
- **Version Bump Contract**: `tools/bump_version.py` expects exact markdown patterns in `projectbrief.md` (`## Status\n**...(\`vX.Y.Z\`)**`) and `activeContext.md` (`## Current Stage\n**...(\`vX.Y.Z\`...)**:`) — always verify with `./tools/bump_version.py <target> --dry-run` if editing those headings.
- **No-Account Sketchfab Import**: Evaluated and discarded (Sketchfab Download API requires OAuth 2.0 user authentication).
