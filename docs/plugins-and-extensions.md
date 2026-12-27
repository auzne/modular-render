# Plugins & Extensions (Opt-In Trust Model)

Modular Render includes an extensible **User Plugin System** (`v1.8.0+`) that lets creators and technical artists add:

- **Custom Workspace Dock Panels** (retractable/pinnable Left, Right, or Bottom docks) and **Floating Tool Windows**
- **Custom Inspector Properties** (attached to the Project, Characters, Props, Sceneries, Lights, Camera Shots, Environment, Audio, or Markers — persisted inside `.mrender` projects with full Undo/Redo)
- **Custom Actions & Functions** (surfaced in the Command Palette `Ctrl+Shift+P` and panel buttons)

---

## Security: Opt-In Trust & SHA-256 Fingerprinting

All user plugins follow a strict **opt-in trust model**:

1. **Disabled by Default**: Newly discovered or installed plugins are never loaded automatically. They appear as **Untrusted — Disabled** in **Settings → Plugins**.
2. **Explicit Review**: Click **Review & Trust...** to inspect the plugin's metadata, runtime type (**Declarative JSON** vs **Compiled C# Assembly**), declared capabilities with risk badges (`LOW`, `MEDIUM`, `HIGH`), every file inside the plugin directory, and the full **SHA-256 bundle fingerprint**.
3. **Tamper Detection & Archive Safety**: Trust is pinned to the plugin's SHA-256 directory fingerprint (`plugin_trust.json`). If any file in a trusted plugin folder is added, removed, or modified on disk, Modular Render automatically revokes trust and disables the plugin until you re-review and re-trust the updated files. `.mrplugin` archive extraction enforces uncompressed byte/entry caps, symlink checks, path-traversal guards, and rollback-safe directory replacement.
4. **Exception Isolation & Runtime Error Inspection**: Plugin initialization, action execution, and panel rendering are isolated so a misbehaving plugin reports an error rather than crashing the studio, and `PluginHostRuntime.RuntimeErrors` / `TryGetRuntimeError(...)` expose load/init failure diagnostics to UI tooling.

---

## Where Plugins Live

Plugins are stored under your platform-native Modular Render config directory:

| OS | Plugins Folder | Trust Store |
| :--- | :--- | :--- |
| **Linux** | `~/.config/modular-render/plugins/` | `~/.config/modular-render/plugin_trust.json` |
| **Windows** | `%APPDATA%\modular-render\plugins\` | `%APPDATA%\modular-render\plugin_trust.json` |
| **macOS** | `~/Library/Application Support/modular-render/plugins/` | `~/Library/Application Support/modular-render/plugin_trust.json` |

You can install plugins in **Settings → Plugins** via:
- **Install `.mrplugin`...** (ZIP archive with `plugin.json` at root or inside a single top-level folder)
- **Install Folder...** (local directory containing `plugin.json`)
- **Create Sample Plugin** (generates the **Director Notes** sample declarative plugin ready to review and enable)

---

## Authoring Mode 1: Declarative JSON Plugins (No Code Needed)

A declarative plugin requires only a single `plugin.json` file inside `<config>/plugins/<plugin-id>/`:

```json
{
  "schema_version": 1,
  "id": "my-shot-notes",
  "name": "My Shot Notes",
  "version": "1.0.0",
  "author": "Your Name",
  "description": "Adds a custom dock panel, timeline marker shortcut, and per-object production notes.",
  "capabilities": [
    "ui.dock",
    "inspector.properties",
    "actions.command_palette",
    "scene.read",
    "scene.write"
  ],
  "actions": [
    {
      "id": "drop_note_marker",
      "title": "Drop Note Marker at Playhead",
      "requires_project": true,
      "operation": "add_marker",
      "parameters": {
        "label": "Note: {widget:note_text}",
        "notes": "Created at {time}s in {project}"
      }
    }
  ],
  "panels": [
    {
      "id": "notes_dock",
      "title": "Shot Notes",
      "short_tab_label": "Notes",
      "kind": "dock_panel",
      "default_zone": "right",
      "default_width": 320,
      "widgets": [
        { "id": "title", "kind": "heading", "label": "Quick Notes" },
        { "id": "note_text", "kind": "text_input", "label": "Marker Text", "value": "Check rim light" },
        { "id": "go", "kind": "button", "label": "Add Marker", "action_id": "drop_note_marker" },
        { "id": "log", "kind": "log_view", "label": "Activity" }
      ]
    }
  ],
  "inspector_properties": [
    {
      "id": "shot_status",
      "label": "Shot Status",
      "targets": ["project", "character", "prop", "camera"],
      "type": "enum",
      "default_value": "Draft",
      "enum_options": ["Draft", "Blocking", "Lighting", "Approved"]
    }
  ]
}
```

### Supported Declarative Widget Kinds
`heading`, `label`, `separator`, `text_input`, `multiline_text`, `number`, `slider`, `checkbox`, `dropdown`, `color`, `button`, `status_badge`, `log_view`.

### Supported Declarative Operations
`notify`, `open_panel`, `add_marker`, `set_property`, `reset_plugin_properties`. Parameter templates expand `{project}`, `{time}`, `{target_kind}`, `{target_id}`, and `{widget:<widget_id>}`.

---

## Authoring Mode 2: Compiled C# `.NET` Plugins

For full programmatic logic, create a C# class library targeting `.NET 11` that references `ModularRender.Core` (with `<Private>false</Private>` so the host's copy is shared):

```csharp
using System.Collections.Generic;
using ModularRender.Core.Plugins;

namespace MyCompany.StudioPlugin;

public sealed class MyStudioPlugin : ModularRenderPluginBase
{
    public override IReadOnlyList<PluginActionDefinition> GetActions() =>
    [
        new PluginActionDefinition
        {
            Id = "summarize_scene",
            Title = "Summarize Scene Tracks",
            RequiresProject = true
        }
    ];

    public override PluginActionResult ExecuteAction(string actionId, PluginActionContext context)
    {
        if (actionId == "summarize_scene" && context.Project is not null)
        {
            var msg = $"Scene '{context.Project.Name}' has {context.Project.CharacterTracks.Count} character(s) and {context.Project.Props.Count} prop(s).";
            context.Notify?.Invoke(msg, false);
            return PluginActionResult.Ok(msg);
        }

        return base.ExecuteAction(actionId, context);
    }
}
```

Then reference the compiled assembly in `plugin.json`:

```json
{
  "schema_version": 1,
  "id": "my-studio-plugin",
  "name": "My Studio Plugin",
  "version": "1.0.0",
  "author": "MyCompany",
  "entry_assembly": "MyCompany.StudioPlugin.dll",
  "entry_type": "MyCompany.StudioPlugin.MyStudioPlugin",
  "capabilities": ["actions.command_palette", "scene.read"]
}
```

### Optional Native Godot UI (`IGodotPluginUiProvider`)
C# plugins that render declarative `PluginPanelViewModel` widgets need **zero Godot dependencies** and automatically match Dark Studio, Light Studio, High Contrast, and user-created themes. If an advanced C# plugin also references `GodotSharp` and `ModularRender.App`, it may optionally implement `ModularRender.App.Plugins.IGodotPluginUiProvider` to return a custom Godot `Control` tree for its dock or floating window.

---

## Project Persistence & Compatibility

Custom inspector property values are stored inside `.mrender` (`project.json` → `plugin_properties`).
- When a project has no plugin properties, `plugin_properties` is omitted from `project.json` (100% backward-compatible with `v1.x` projects).
- If a project containing plugin properties is opened and re-saved while the plugin is disabled or uninstalled, those values are preserved non-destructively.
- Every property edit executes through `CommandHistory` (`SetPluginPropertyCommand` / `RemovePluginPropertyCommand`) for full Undo/Redo support.
