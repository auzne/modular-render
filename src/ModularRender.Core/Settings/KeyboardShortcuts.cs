using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularRender.Core.Settings;

/// <summary>
/// Context scope in which a keyboard shortcut is active.
/// Used to detect conflicting key bindings accurately while permitting non-overlapping contexts.
/// </summary>
public enum ShortcutScope
{
    Global = 0,
    Viewport = 1,
    Timeline = 2,
    SceneFlowGraph = 3
}

/// <summary>
/// Engine-agnostic canonical keyboard chord (Primary = Ctrl on Linux/Windows, Cmd on macOS).
/// </summary>
public readonly record struct KeyBinding(string Key, bool Primary = false, bool Shift = false, bool Alt = false)
{
    public static KeyBinding None => new(string.Empty, false, false, false);

    public bool IsEmpty => string.IsNullOrEmpty(Key);

    /// <summary>
    /// Formats the binding in a deterministic canonical string suitable for JSON persistence
    /// (e.g. <c>Ctrl+Shift+P</c>, <c>Ctrl+Comma</c>, <c>Space</c>, <c>F11</c>, or empty string when unbound).
    /// </summary>
    public string ToCanonicalString()
    {
        if (IsEmpty)
            return string.Empty;

        var parts = new List<string>(4);
        if (Primary)
            parts.Add("Ctrl");
        if (Alt)
            parts.Add("Alt");
        if (Shift)
            parts.Add("Shift");
        parts.Add(Key);
        return string.Join('+', parts);
    }

    /// <summary>
    /// Formats the binding for user-facing menus, tooltips, badges, and the Command Palette.
    /// </summary>
    public string FormatDisplay(bool useMacLabels = false)
    {
        if (IsEmpty)
            return string.Empty;

        var parts = new List<string>(4);
        if (Primary)
            parts.Add(useMacLabels ? "Cmd" : "Ctrl");
        if (Alt)
            parts.Add(useMacLabels ? "Option" : "Alt");
        if (Shift)
            parts.Add("Shift");
        parts.Add(FormatKeyDisplay(Key));
        return string.Join('+', parts);
    }

    public override string ToString() => ToCanonicalString();

    public static KeyBinding Parse(string? text)
    {
        if (!TryParse(text, out var binding))
            throw new FormatException($"Invalid key binding '{text}'.");

        return binding;
    }

    /// <summary>
    /// Parses a canonical or human-friendly shortcut string into a normalized <see cref="KeyBinding"/>.
    /// Blank strings, <c>None</c>, and <c>Unbound</c> parse to <see cref="None"/>.
    /// </summary>
    public static bool TryParse(string? text, out KeyBinding binding)
    {
        binding = None;
        if (string.IsNullOrWhiteSpace(text))
            return true;

        var trimmed = text.Trim();
        if (trimmed.Equals("None", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Unbound", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Split on '+' while preserving a trailing literal '+' key (e.g. "Ctrl++" or "+").
        var tokens = SplitChordTokens(trimmed);
        if (tokens.Count == 0)
            return false;

        var primary = false;
        var shift = false;
        var alt = false;
        string? normalizedKey = null;

        foreach (var rawToken in tokens)
        {
            var token = rawToken.Trim();
            if (token.Length == 0)
                return false;

            if (token.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Control", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Cmd", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Command", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Meta", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Primary", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Ctrl/Cmd", StringComparison.OrdinalIgnoreCase))
            {
                primary = true;
                continue;
            }

            if (token.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                shift = true;
                continue;
            }

            if (token.Equals("Alt", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Option", StringComparison.OrdinalIgnoreCase))
            {
                alt = true;
                continue;
            }

            if (normalizedKey is not null)
                return false;

            normalizedKey = NormalizeKeyToken(token);
            if (normalizedKey is null)
                return false;
        }

        if (normalizedKey is null)
            return false;

        binding = new KeyBinding(normalizedKey, primary, shift, alt);
        return true;
    }

    public static string? NormalizeKeyToken(string? rawToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
            return null;

        var token = rawToken.Trim();
        if (token.Length == 1)
        {
            var ch = token[0];
            if (ch is >= 'a' and <= 'z')
                return char.ToUpperInvariant(ch).ToString();
            if (ch is >= 'A' and <= 'Z' or >= '0' and <= '9')
                return ch.ToString();

            return ch switch
            {
                ',' => "Comma",
                '.' => "Period",
                '/' => "Slash",
                '\\' => "Backslash",
                ';' => "Semicolon",
                '\'' => "Quote",
                '-' => "Minus",
                '=' => "Equal",
                '[' => "BracketLeft",
                ']' => "BracketRight",
                '`' => "Backquote",
                '+' => "Plus",
                ' ' => "Space",
                _ => null
            };
        }

        var lower = token.ToLowerInvariant();
        if (lower.Length is 2 or 3 && lower[0] == 'f' && int.TryParse(lower[1..], out var fn) && fn is >= 1 and <= 12)
            return $"F{fn}";

        if (lower.StartsWith("key", StringComparison.Ordinal) && lower.Length == 4 && char.IsDigit(lower[3]))
            return lower[3].ToString();

        return lower switch
        {
            "space" or "spacebar" => "Space",
            "enter" or "return" or "kpenter" => "Enter",
            "tab" => "Tab",
            "escape" or "esc" => "Escape",
            "backspace" or "bs" => "Backspace",
            "delete" or "del" => "Delete",
            "insert" or "ins" => "Insert",
            "home" => "Home",
            "end" => "End",
            "pageup" or "pgup" => "PageUp",
            "pagedown" or "pgdn" => "PageDown",
            "up" or "arrowup" => "Up",
            "down" or "arrowdown" => "Down",
            "left" or "arrowleft" => "Left",
            "right" or "arrowright" => "Right",
            "comma" => "Comma",
            "period" or "dot" => "Period",
            "slash" => "Slash",
            "backslash" => "Backslash",
            "semicolon" => "Semicolon",
            "quote" or "apostrophe" => "Quote",
            "minus" or "subtract" => "Minus",
            "equal" or "equals" => "Equal",
            "bracketleft" or "leftbracket" => "BracketLeft",
            "bracketright" or "rightbracket" => "BracketRight",
            "backquote" or "quoteleft" or "grave" => "Backquote",
            "plus" => "Plus",
            _ => null
        };
    }

    public static string FormatKeyDisplay(string canonicalKey) => canonicalKey switch
    {
        "Comma" => ",",
        "Period" => ".",
        "Slash" => "/",
        "Backslash" => "\\",
        "Semicolon" => ";",
        "Quote" => "'",
        "Minus" => "-",
        "Equal" => "=",
        "BracketLeft" => "[",
        "BracketRight" => "]",
        "Backquote" => "`",
        "Plus" => "+",
        "Delete" => "Del",
        "Escape" => "Esc",
        "PageUp" => "PgUp",
        "PageDown" => "PgDn",
        _ => canonicalKey
    };

    private static List<string> SplitChordTokens(string input)
    {
        var tokens = new List<string>(4);
        var start = 0;
        for (var i = 0; i < input.Length; i++)
        {
            if (input[i] != '+')
                continue;

            if (i == input.Length - 1)
            {
                // Trailing '+' is the Plus key itself (either standalone "+" or after a delimiter like "Ctrl++").
                if (i > start)
                    tokens.Add(input[start..i]);
                tokens.Add("+");
                return tokens;
            }

            if (i > start)
                tokens.Add(input[start..i]);
            start = i + 1;
        }

        if (start < input.Length)
            tokens.Add(input[start..]);

        return tokens;
    }
}

/// <summary>
/// Stable action identifiers for all customizable keyboard shortcuts in Modular Render.
/// </summary>
public static class ShortcutActionIds
{
    // General & Workspace
    public const string CommandPalette = "workspace.command_palette";
    public const string OpenSettings = "file.settings";
    public const string OpenProjectLauncher = "file.project_launcher";
    public const string ToggleFullscreen = "view.fullscreen";
    public const string ToggleFullscreenHud = "view.fullscreen_hud";

    // File & Export
    public const string NewEmptyProject = "file.new_empty";
    public const string SaveProject = "file.save";
    public const string SaveProjectAs = "file.save_as";
    public const string SaveSelfContained = "file.save_self_contained";
    public const string OpenProject = "file.open";
    public const string ExportRender = "file.export";
    public const string ExportCycles = "file.export_cycles";
    public const string BatchRenderQueue = "file.batch_render_queue";
    public const string Export3DScene = "file.export_3d";
    public const string SaveScenePrefab = "file.save_prefab";
    public const string OpenPackCreator = "packs.creator";

    // Edit
    public const string Undo = "edit.undo";
    public const string Redo = "edit.redo";
    public const string RedoAlt = "edit.redo_alt";

    // Playback & Camera
    public const string TogglePlayPause = "playback.toggle_play";
    public const string RestartPlayback = "playback.restart";
    public const string ToggleCameraMode = "playback.toggle_camera_mode";
    public const string ToggleTransitionGhosts = "playback.toggle_ghosts";
    public const string FlipRenderTier = "lookbook.flip_tier";

    // Timeline & Markers
    public const string AddMarkerAtPlayhead = "timeline.add_marker";
    public const string JumpPrevMarker = "timeline.prev_marker";
    public const string JumpNextMarker = "timeline.next_marker";
    public const string ToggleSnapToMarkers = "timeline.toggle_snap_markers";
    public const string RenameSelectedTimelineItem = "timeline.rename_selected";
    public const string DeleteSelectedTimelineItem = "timeline.delete_selected";

    // 3D Viewport
    public const string ViewportMove = "viewport.move";
    public const string ViewportRotate = "viewport.rotate";
    public const string ViewportScale = "viewport.scale";
    public const string ViewportResetOrbit = "viewport.reset_orbit";
    public const string TogglePathSplines = "view.toggle_path_splines";
    public const string ToggleLightGizmos = "view.toggle_light_gizmos";
    public const string RetractAllPanels = "view.retract_all";
    public const string ResetDockLayout = "view.reset_layout";

    // Scene Flow Graph
    public const string GraphCut = "graph.cut";
    public const string GraphCopy = "graph.copy";
    public const string GraphPaste = "graph.paste";
    public const string GraphDuplicate = "graph.duplicate";
    public const string GraphSelectAll = "graph.select_all";
}

/// <summary>
/// Metadata and default binding for a customizable keyboard shortcut action.
/// </summary>
public sealed record ShortcutActionDefinition(
    string ActionId,
    string CategoryKey,
    string LabelKey,
    string DefaultCategory,
    string DefaultLabel,
    KeyBinding DefaultBinding,
    ShortcutScope Scope,
    string SearchKeywords = "");

/// <summary>
/// Canonical catalog of all customizable keyboard shortcuts and their out-of-the-box defaults.
/// </summary>
public static class ShortcutCatalog
{
    public static IReadOnlyList<ShortcutActionDefinition> All { get; } =
    [
        // General & Workspace
        new(ShortcutActionIds.CommandPalette, "shortcuts.cat_general", "shortcuts.action_command_palette", "General", "Open Command Palette", new KeyBinding("P", Primary: true, Shift: true), ShortcutScope.Global, "command palette search quick run actions"),
        new(ShortcutActionIds.OpenSettings, "shortcuts.cat_general", "shortcuts.action_settings", "General", "Open Settings", new KeyBinding("Comma", Primary: true), ShortcutScope.Global, "preferences config options"),
        new(ShortcutActionIds.OpenProjectLauncher, "shortcuts.cat_general", "shortcuts.action_project_launcher", "General", "Open Project Launcher", KeyBinding.None, ShortcutScope.Global, "launcher recent projects startup"),
        new(ShortcutActionIds.ToggleFullscreen, "shortcuts.cat_general", "shortcuts.action_fullscreen", "General", "Toggle Fullscreen Scene Viewer", new KeyBinding("F11"), ShortcutScope.Global, "fullscreen viewer focus theater"),
        new(ShortcutActionIds.ToggleFullscreenHud, "shortcuts.cat_general", "shortcuts.action_fullscreen_hud", "General", "Toggle Fullscreen HUD", new KeyBinding("H"), ShortcutScope.Global, "fullscreen hide hud transport"),

        // File & Export
        new(ShortcutActionIds.NewEmptyProject, "shortcuts.cat_file", "shortcuts.action_new_empty", "File & Export", "New Empty Project", KeyBinding.None, ShortcutScope.Global, "new project blank empty"),
        new(ShortcutActionIds.SaveProject, "shortcuts.cat_file", "shortcuts.action_save", "File & Export", "Save Project (.mrender)", new KeyBinding("S", Primary: true), ShortcutScope.Global, "save project archive"),
        new(ShortcutActionIds.SaveProjectAs, "shortcuts.cat_file", "shortcuts.action_save_as", "File & Export", "Save Project As...", KeyBinding.None, ShortcutScope.Global, "save as copy"),
        new(ShortcutActionIds.SaveSelfContained, "shortcuts.cat_file", "shortcuts.action_save_self_contained", "File & Export", "Save Self-Contained (Bundle All)", new KeyBinding("S", Primary: true, Shift: true), ShortcutScope.Global, "bundle self contained archive"),
        new(ShortcutActionIds.OpenProject, "shortcuts.cat_file", "shortcuts.action_open", "File & Export", "Open Project (.mrender)...", new KeyBinding("O", Primary: true), ShortcutScope.Global, "open load project"),
        new(ShortcutActionIds.ExportRender, "shortcuts.cat_file", "shortcuts.action_export", "File & Export", "Export Video / Image Sequence...", new KeyBinding("E", Primary: true), ShortcutScope.Global, "export render video png exr mp4"),
        new(ShortcutActionIds.ExportCycles, "shortcuts.cat_file", "shortcuts.action_export_cycles", "File & Export", "Offline Render (Blender Cycles)...", KeyBinding.None, ShortcutScope.Global, "cycles blender photorealistic path trace"),
        new(ShortcutActionIds.BatchRenderQueue, "shortcuts.cat_file", "shortcuts.action_batch_render", "File & Export", "Batch Render Queue...", KeyBinding.None, ShortcutScope.Global, "batch multi shot queue render"),
        new(ShortcutActionIds.Export3DScene, "shortcuts.cat_file", "shortcuts.action_export_3d", "File & Export", "Export 3D Scene (glTF / USD / FBX)...", KeyBinding.None, ShortcutScope.Global, "export 3d gltf glb usd usdz fbx"),
        new(ShortcutActionIds.SaveScenePrefab, "shortcuts.cat_file", "shortcuts.action_save_prefab", "File & Export", "Save Scene Prefab / Preset...", KeyBinding.None, ShortcutScope.Global, "prefab preset template save"),
        new(ShortcutActionIds.OpenPackCreator, "shortcuts.cat_file", "shortcuts.action_pack_creator", "File & Export", "Pack Creator & Validator...", KeyBinding.None, ShortcutScope.Global, "pack creator mrpack mranim"),

        // Edit
        new(ShortcutActionIds.Undo, "shortcuts.cat_edit", "shortcuts.action_undo", "Edit", "Undo", new KeyBinding("Z", Primary: true), ShortcutScope.Global, "undo revert history"),
        new(ShortcutActionIds.Redo, "shortcuts.cat_edit", "shortcuts.action_redo", "Edit", "Redo", new KeyBinding("Y", Primary: true), ShortcutScope.Global, "redo history"),
        new(ShortcutActionIds.RedoAlt, "shortcuts.cat_edit", "shortcuts.action_redo_alt", "Edit", "Redo (Alternate)", new KeyBinding("Z", Primary: true, Shift: true), ShortcutScope.Global, "redo secondary shift z"),

        // Playback & Camera
        new(ShortcutActionIds.TogglePlayPause, "shortcuts.cat_playback", "shortcuts.action_play_pause", "Playback & Camera", "Play / Pause", new KeyBinding("Space"), ShortcutScope.Global, "play pause transport animation"),
        new(ShortcutActionIds.RestartPlayback, "shortcuts.cat_playback", "shortcuts.action_restart", "Playback & Camera", "Restart Playback (0.00s)", KeyBinding.None, ShortcutScope.Global, "restart rewind beginning start"),
        new(ShortcutActionIds.ToggleCameraMode, "shortcuts.cat_playback", "shortcuts.action_camera_mode", "Playback & Camera", "Toggle Director / Free Orbit Camera", new KeyBinding("C"), ShortcutScope.Global, "camera director orbit pilot"),
        new(ShortcutActionIds.ToggleTransitionGhosts, "shortcuts.cat_playback", "shortcuts.action_ghosts", "Playback & Camera", "Toggle Transition Ghosts", new KeyBinding("O"), ShortcutScope.Global, "ghosts onion skin transition preview"),
        new(ShortcutActionIds.FlipRenderTier, "shortcuts.cat_playback", "shortcuts.action_flip_tier", "Playback & Camera", "Flip PBR / Stylized Lookbook Tier", KeyBinding.None, ShortcutScope.Global, "lookbook pbr stylized anime cel switch"),

        // Timeline & Markers
        new(ShortcutActionIds.AddMarkerAtPlayhead, "shortcuts.cat_timeline", "shortcuts.action_add_marker", "Timeline & Markers", "Add Marker at Playhead", new KeyBinding("M"), ShortcutScope.Global, "marker bookmark beat timeline"),
        new(ShortcutActionIds.JumpPrevMarker, "shortcuts.cat_timeline", "shortcuts.action_prev_marker", "Timeline & Markers", "Jump to Previous Marker", new KeyBinding("BracketLeft"), ShortcutScope.Global, "previous marker jump seek"),
        new(ShortcutActionIds.JumpNextMarker, "shortcuts.cat_timeline", "shortcuts.action_next_marker", "Timeline & Markers", "Jump to Next Marker", new KeyBinding("BracketRight"), ShortcutScope.Global, "next marker jump seek"),
        new(ShortcutActionIds.ToggleSnapToMarkers, "shortcuts.cat_timeline", "shortcuts.action_toggle_snap", "Timeline & Markers", "Toggle Snap-to-Marker", KeyBinding.None, ShortcutScope.Timeline, "snap markers magnet timeline"),
        new(ShortcutActionIds.RenameSelectedTimelineItem, "shortcuts.cat_timeline", "shortcuts.action_rename_selected", "Timeline & Markers", "Rename Selected Timeline Item", new KeyBinding("F2"), ShortcutScope.Timeline, "rename timeline track item cue"),
        new(ShortcutActionIds.DeleteSelectedTimelineItem, "shortcuts.cat_timeline", "shortcuts.action_delete_selected", "Timeline & Markers", "Delete Selected Timeline Item", new KeyBinding("Delete"), ShortcutScope.Timeline, "delete remove timeline item"),

        // 3D Viewport & View
        new(ShortcutActionIds.ViewportMove, "shortcuts.cat_viewport", "shortcuts.action_viewport_move", "3D Viewport & View", "Move Selected (3D Grab)", new KeyBinding("G"), ShortcutScope.Viewport, "grab move translate position 3d"),
        new(ShortcutActionIds.ViewportRotate, "shortcuts.cat_viewport", "shortcuts.action_viewport_rotate", "3D Viewport & View", "Rotate Selected (3D)", new KeyBinding("R"), ShortcutScope.Viewport, "rotate turn yaw pitch roll 3d"),
        new(ShortcutActionIds.ViewportScale, "shortcuts.cat_viewport", "shortcuts.action_viewport_scale", "3D Viewport & View", "Scale Selected (3D)", new KeyBinding("S"), ShortcutScope.Viewport, "scale resize size 3d"),
        new(ShortcutActionIds.ViewportResetOrbit, "shortcuts.cat_viewport", "shortcuts.action_reset_orbit", "3D Viewport & View", "Reset Orbit Camera View", new KeyBinding("F"), ShortcutScope.Viewport, "focus frame reset orbit camera"),
        new(ShortcutActionIds.TogglePathSplines, "shortcuts.cat_viewport", "shortcuts.action_toggle_splines", "3D Viewport & View", "Toggle 3D Path Splines", KeyBinding.None, ShortcutScope.Global, "path spline curve dolly gizmo"),
        new(ShortcutActionIds.ToggleLightGizmos, "shortcuts.cat_viewport", "shortcuts.action_toggle_lights", "3D Viewport & View", "Toggle 3D Light Gizmos", KeyBinding.None, ShortcutScope.Global, "light gizmo point spot area"),
        new(ShortcutActionIds.RetractAllPanels, "shortcuts.cat_viewport", "shortcuts.action_retract_panels", "3D Viewport & View", "Retract All Dock Panels", KeyBinding.None, ShortcutScope.Global, "retract hide docks focus viewport"),
        new(ShortcutActionIds.ResetDockLayout, "shortcuts.cat_viewport", "shortcuts.action_reset_layout", "3D Viewport & View", "Reset Default Dock Layout", KeyBinding.None, ShortcutScope.Global, "reset layout docks panels"),

        // Scene Flow Graph
        new(ShortcutActionIds.GraphCut, "shortcuts.cat_graph", "shortcuts.action_graph_cut", "Scene Flow Graph", "Cut Selected Nodes", new KeyBinding("X", Primary: true), ShortcutScope.SceneFlowGraph, "cut graph nodes clipboard"),
        new(ShortcutActionIds.GraphCopy, "shortcuts.cat_graph", "shortcuts.action_graph_copy", "Scene Flow Graph", "Copy Selected Nodes", new KeyBinding("C", Primary: true), ShortcutScope.SceneFlowGraph, "copy graph nodes clipboard"),
        new(ShortcutActionIds.GraphPaste, "shortcuts.cat_graph", "shortcuts.action_graph_paste", "Scene Flow Graph", "Paste Nodes", new KeyBinding("V", Primary: true), ShortcutScope.SceneFlowGraph, "paste graph nodes clipboard"),
        new(ShortcutActionIds.GraphDuplicate, "shortcuts.cat_graph", "shortcuts.action_graph_duplicate", "Scene Flow Graph", "Duplicate Selected Nodes", new KeyBinding("D", Primary: true), ShortcutScope.SceneFlowGraph, "duplicate clone graph nodes"),
        new(ShortcutActionIds.GraphSelectAll, "shortcuts.cat_graph", "shortcuts.action_graph_select_all", "Scene Flow Graph", "Select All Nodes", new KeyBinding("A", Primary: true), ShortcutScope.SceneFlowGraph, "select all graph nodes")
    ];

    private static readonly Dictionary<string, ShortcutActionDefinition> ById =
        All.ToDictionary(d => d.ActionId, StringComparer.Ordinal);

    public static bool TryGet(string? actionId, out ShortcutActionDefinition definition)
    {
        if (string.IsNullOrWhiteSpace(actionId))
        {
            definition = null!;
            return false;
        }

        return ById.TryGetValue(actionId, out definition!);
    }

    public static bool ScopesOverlap(ShortcutScope a, ShortcutScope b) =>
        a == ShortcutScope.Global || b == ShortcutScope.Global || a == b;
}

/// <summary>
/// Resolved effective shortcut bindings combining <see cref="ShortcutCatalog"/> defaults
/// with persisted user overrides from <see cref="AppSettings.KeyBindings"/>.
/// </summary>
public sealed class KeyboardShortcutMap
{
    public static KeyboardShortcutMap Default { get; } = new(overrides: null);

    private readonly Dictionary<string, KeyBinding> _effective = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _normalizedOverrides;

    public KeyboardShortcutMap(IReadOnlyDictionary<string, string>? overrides)
    {
        _normalizedOverrides = NormalizeOverrides(overrides);

        foreach (var def in ShortcutCatalog.All)
        {
            if (_normalizedOverrides.TryGetValue(def.ActionId, out var raw) &&
                KeyBinding.TryParse(raw, out var parsed))
            {
                _effective[def.ActionId] = parsed;
            }
            else
            {
                _effective[def.ActionId] = def.DefaultBinding;
            }
        }
    }

    public IReadOnlyDictionary<string, string> Overrides => _normalizedOverrides;

    public int CustomizedCount => _normalizedOverrides.Count;

    public KeyBinding GetBinding(string actionId) =>
        _effective.TryGetValue(actionId, out var binding) ? binding : KeyBinding.None;

    public string FormatBinding(string actionId, bool useMacLabels = false) =>
        GetBinding(actionId).FormatDisplay(useMacLabels);

    public bool IsCustomized(string actionId) =>
        _normalizedOverrides.ContainsKey(actionId);

    public bool Matches(string actionId, KeyBinding pressed)
    {
        if (pressed.IsEmpty)
            return false;

        return _effective.TryGetValue(actionId, out var bound) && !bound.IsEmpty && bound == pressed;
    }

    /// <summary>
    /// Returns all other actions whose effective binding equals <paramref name="candidate"/>
    /// in an overlapping <see cref="ShortcutScope"/>.
    /// </summary>
    public IReadOnlyList<ShortcutActionDefinition> FindConflicts(string actionId, KeyBinding candidate)
    {
        if (candidate.IsEmpty || !ShortcutCatalog.TryGet(actionId, out var target))
            return [];

        var conflicts = new List<ShortcutActionDefinition>();
        foreach (var def in ShortcutCatalog.All)
        {
            if (string.Equals(def.ActionId, actionId, StringComparison.Ordinal))
                continue;

            if (!ShortcutCatalog.ScopesOverlap(target.Scope, def.Scope))
                continue;

            if (_effective.TryGetValue(def.ActionId, out var existing) &&
                !existing.IsEmpty &&
                existing == candidate)
            {
                conflicts.Add(def);
            }
        }

        return conflicts;
    }

    /// <summary>
    /// Produces a new normalized overrides dictionary with <paramref name="actionId"/> bound to
    /// <paramref name="binding"/> (or removed when matching its default).
    /// </summary>
    public KeyBindingOverrides WithOverride(string actionId, KeyBinding binding, bool unbindConflicts = false)
    {
        var next = new Dictionary<string, string>(_normalizedOverrides, StringComparer.Ordinal);
        if (!ShortcutCatalog.TryGet(actionId, out var def))
            return NormalizeOverrides(next);

        if (unbindConflicts && !binding.IsEmpty)
        {
            foreach (var conflict in FindConflicts(actionId, binding))
            {
                if (conflict.DefaultBinding.IsEmpty)
                    next.Remove(conflict.ActionId);
                else
                    next[conflict.ActionId] = string.Empty;
            }
        }

        if (binding == def.DefaultBinding)
            next.Remove(actionId);
        else
            next[actionId] = binding.ToCanonicalString();

        return NormalizeOverrides(next);
    }

    public KeyBindingOverrides WithReset(string actionId)
    {
        var next = new Dictionary<string, string>(_normalizedOverrides, StringComparer.Ordinal);
        next.Remove(actionId);
        return NormalizeOverrides(next);
    }

    /// <summary>
    /// Sanitizes and canonicalizes a persisted key-binding overrides map:
    /// removes unknown action IDs, drops invalid strings, omits entries equal to default,
    /// and preserves empty string (<c>""</c>) for explicitly unbound shortcuts.
    /// </summary>
    public static KeyBindingOverrides NormalizeOverrides(IReadOnlyDictionary<string, string>? raw)
    {
        var result = new KeyBindingOverrides();
        if (raw is null || raw.Count == 0)
            return result;

        foreach (var kvp in raw)
        {
            if (string.IsNullOrWhiteSpace(kvp.Key))
                continue;

            var actionId = kvp.Key.Trim();
            if (!ShortcutCatalog.TryGet(actionId, out var def))
                continue;

            if (!KeyBinding.TryParse(kvp.Value, out var parsed))
                continue;

            if (parsed == def.DefaultBinding)
                continue;

            result[actionId] = parsed.ToCanonicalString();
        }

        return result;
    }
}

/// <summary>
/// Value-equatable string-to-string dictionary storing customized keyboard shortcut overrides in <see cref="AppSettings"/>.
/// Serializes as a standard JSON object while preserving C# record equality semantics.
/// </summary>
public sealed class KeyBindingOverrides : Dictionary<string, string>, IEquatable<KeyBindingOverrides>
{
    public KeyBindingOverrides()
        : base(StringComparer.Ordinal)
    {
    }

    public KeyBindingOverrides(IDictionary<string, string> dictionary)
        : base(dictionary, StringComparer.Ordinal)
    {
    }

    public bool Equals(KeyBindingOverrides? other)
    {
        if (ReferenceEquals(this, other))
            return true;
        if (other is null || Count != other.Count)
            return false;

        foreach (var kvp in this)
        {
            if (!other.TryGetValue(kvp.Key, out var otherVal) ||
                !string.Equals(kvp.Value, otherVal, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    public override bool Equals(object? obj) => obj is KeyBindingOverrides other && Equals(other);

    public override int GetHashCode()
    {
        var hash = 0;
        foreach (var kvp in this)
            hash ^= HashCode.Combine(StringComparer.Ordinal.GetHashCode(kvp.Key), StringComparer.Ordinal.GetHashCode(kvp.Value));
        return hash;
    }
}
