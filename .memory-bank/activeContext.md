# Active Context

## Current Stage
**Phase 7 In Progress (`v1.7.0`)**:
- **`[Unreleased]`**:
  - **Step 7.8**: User-created plugin system (`ModularRender.Core/Plugins/` + `ModularRender.App/scripts/Plugins/`) with strict opt-in SHA-256 fingerprint trust pinning (`plugin_trust.json`), compiled C# (`AssemblyLoadContext`) & declarative JSON manifest plugins, `.mrplugin` archive install, dynamic dock panels & floating windows (`PluginDeclarativePanelView` + optional `IGodotPluginUiProvider`), backward-compatible `plugin_properties` on `SceneProject` with Undo/Redo (`SetPluginPropertyCommand`/`RemovePluginPropertyCommand`), Command Palette actions, **Settings → Plugins** + **Plugin Trust Review Dialog**, `en`/`pt-BR` parity, `docs/plugins-and-extensions.md`, and `PluginSystemTests`.
  - High-Contrast theme legibility fix in Compatibility Map and Timeline.
- For all released versions (`v0.1.0`–`v1.7.0`), see [`CHANGELOG.md`](../CHANGELOG.md).

## Active Focus / Next Up
- Ready to test User-Created Plugins (Step 7.8) in Godot, proceed to **Step 7.9 — AI Toolkit / MCP Server (`ModularRender.Mcp`)** in [`.memory-bank/roadmap.md`](roadmap.md), or cut the next minor release via `./tools/bump_version.py minor`.

## Working Notes & Non-Obvious Constraints
- **Build & Test**: `dotnet build ModularRender.sln` builds `ModularRender.Core`, `ModularRender.Core.Tests`, and `ModularRender.App` cleanly (0 warnings/errors). `dotnet test` enforces 100% `en.json` ↔ `pt-BR.json` localization key & format-placeholder parity (`LocalizationCatalogTests`) and bans `Loc.FormatFallback`.
- **Version Bump Contract**: `tools/bump_version.py` expects exact markdown patterns in `projectbrief.md` (`## Status\n**...(\`vX.Y.Z\`)**`) and `activeContext.md` (`## Current Stage\n**...(\`vX.Y.Z\`...)**:`) — always verify with `./tools/bump_version.py <target> --dry-run` if editing those headings.
- **No-Account Sketchfab Import**: Evaluated and discarded (Sketchfab Download API requires OAuth 2.0 user authentication).
