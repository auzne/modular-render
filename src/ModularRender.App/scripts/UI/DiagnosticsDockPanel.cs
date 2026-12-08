using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.Core.Compiler;
using ModularRender.Core.Graph;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Docked Diagnostics (Problems) panel displaying Errors, Warnings, and Info emitted by
/// <see cref="CompiledTimeline"/> compilation as well as runtime/packaging messages,
/// replacing the cramped single-line banner previously embedded in the Timeline toolbar.
/// </summary>
public sealed partial class DiagnosticsDockPanel : PanelContainer
{
    public sealed record DiagnosticEntry(
        DiagnosticSeverity Severity,
        string Code,
        string Source,
        string Message,
        string? CharacterTrackId = null,
        string? LayerId = null,
        string? NodeId = null,
        bool IsRuntimeLog = false);

    private readonly List<DiagnosticEntry> _compilerEntries = [];
    private readonly List<DiagnosticEntry> _runtimeEntries = [];

    private readonly Button _errorsToggle;
    private readonly Button _warningsToggle;
    private readonly Button _infoToggle;
    private readonly LineEdit _searchEdit;
    private readonly VBoxContainer _listBox;
    private readonly PopupMenu _contextMenu;
    private readonly List<(DiagnosticEntry Entry, Button RowButton, Color SeverityColor)> _renderedRows = [];
    private DiagnosticEntry? _selectedEntry;
    private DiagnosticEntry? _contextEntry;

    private bool _showErrors = true;
    private bool _showWarnings = true;
    private bool _showInfo = true;

    private const int MenuJump = 1;
    private const int MenuCopy = 2;
    private const int MenuClearRuntime = 3;

    public DiagnosticsDockPanel()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;

        var root = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        AddChild(root);

        var toolbar = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        root.AddChild(toolbar);

        _errorsToggle = new Button
        {
            ToggleMode = true,
            ButtonPressed = true,
            Text = Loc.FormatFallback("diagnostics.errors_filter", "Errors ({0})", 0)
        };
        _errorsToggle.Toggled += on =>
        {
            _showErrors = on;
            RebuildList();
        };
        toolbar.AddChild(_errorsToggle);

        _warningsToggle = new Button
        {
            ToggleMode = true,
            ButtonPressed = true,
            Text = Loc.FormatFallback("diagnostics.warnings_filter", "Warnings ({0})", 0)
        };
        _warningsToggle.Toggled += on =>
        {
            _showWarnings = on;
            RebuildList();
        };
        toolbar.AddChild(_warningsToggle);

        _infoToggle = new Button
        {
            ToggleMode = true,
            ButtonPressed = true,
            Text = Loc.FormatFallback("diagnostics.info_filter", "Info ({0})", 0)
        };
        _infoToggle.Toggled += on =>
        {
            _showInfo = on;
            RebuildList();
        };
        toolbar.AddChild(_infoToggle);

        _searchEdit = new LineEdit
        {
            PlaceholderText = Loc.T("diagnostics.filter_placeholder", "Filter diagnostics..."),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClearButtonEnabled = true
        };
        _searchEdit.TextChanged += _ => RebuildList();
        toolbar.AddChild(_searchEdit);

        var clearBtn = new Button { Text = Loc.T("common.clear", "Clear") };
        clearBtn.Pressed += () =>
        {
            _runtimeEntries.Clear();
            RefreshCountsAndList();
        };
        toolbar.AddChild(clearBtn);

        var scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        root.AddChild(scroll);

        _listBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        scroll.AddChild(_listBox);

        _contextMenu = new PopupMenu { Name = "DiagnosticsContextMenu" };
        _contextMenu.IdPressed += OnContextMenuIdPressed;
        AddChild(_contextMenu);

        RefreshCountsAndList();
    }

    private void ShowRowContextMenu(DiagnosticEntry entry)
    {
        _contextEntry = entry;
        _contextMenu.Clear();

        var canJump = entry.CharacterTrackId is not null || entry.NodeId is not null;
        if (canJump)
            _contextMenu.AddItem(Loc.T("context_menu.jump_to_source", "Jump to Source"), MenuJump);

        _contextMenu.AddItem(Loc.T("context_menu.copy_message", "Copy Message"), MenuCopy);
        _contextMenu.AddSeparator();
        _contextMenu.AddItem(Loc.T("context_menu.clear_runtime_logs", "Clear Runtime Messages"), MenuClearRuntime);
        _contextMenu.SetItemDisabled(_contextMenu.GetItemIndex(MenuClearRuntime), _runtimeEntries.Count == 0);

        WorkspaceContextMenuHelper.ShowAtCursor(_contextMenu, this);
    }

    private void OnContextMenuIdPressed(long id)
    {
        switch ((int)id)
        {
            case MenuJump when _contextEntry is DiagnosticEntry e:
                DiagnosticActivated?.Invoke(e.CharacterTrackId, e.LayerId, e.NodeId);
                break;
            case MenuCopy when _contextEntry is DiagnosticEntry e:
                DisplayServer.ClipboardSet($"[{e.Severity}] [{e.Source} · {e.Code}] {e.Message}");
                break;
            case MenuClearRuntime:
                _runtimeEntries.Clear();
                RefreshCountsAndList();
                break;
        }
    }

    public event Action<string?, string?, string?>? DiagnosticActivated;
    public event Action<int, int, int>? CountsChanged;

    public void UpdateFromCompiledTimeline(
        SceneProject project,
        CompiledTimeline compiled,
        IPoseContinuityProvider? continuityProvider = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(compiled);

        _compilerEntries.Clear();
        var seenMessages = new HashSet<(DiagnosticSeverity, string, string)>();

        foreach (var compiledChar in compiled.CharacterTracks)
        {
            var multiLayer = compiledChar.Layers.Count > 1;
            foreach (var layer in compiledChar.Layers)
            {
                var sourceLabel = multiLayer
                    ? Loc.FormatFallback("diagnostics.source_layer", "{0} / T{1}", compiledChar.Track.DisplayName, layer.PriorityIndex)
                    : compiledChar.Track.DisplayName;
                var layerPrefix = multiLayer
                    ? $"[{compiledChar.Track.DisplayName} / T{layer.PriorityIndex} {layer.Layer.Name}] "
                    : $"[{compiledChar.Track.DisplayName}] ";

                foreach (var d in layer.CompiledGraphTrack.Diagnostics)
                {
                    seenMessages.Add((d.Severity, d.Code, layerPrefix + d.Message));
                    _compilerEntries.Add(new DiagnosticEntry(
                        d.Severity,
                        d.Code,
                        sourceLabel,
                        d.Message,
                        CharacterTrackId: compiledChar.Track.TrackId,
                        LayerId: layer.Layer.LayerId,
                        NodeId: d.NodeId,
                        IsRuntimeLog: false));
                }

                if (continuityProvider is not null && project.CharacterGraphs.TryGetValue(layer.Layer.GraphId, out var layerGraph))
                {
                    var bridgedLinkIds = new HashSet<string>(
                        layer.CompiledGraphTrack.ResolvedBridges.Select(b => b.LinkId),
                        StringComparer.Ordinal);
                    foreach (var link in layerGraph.Links.Values)
                    {
                        if (bridgedLinkIds.Contains(link.LinkId))
                            continue;

                        if (!layerGraph.Nodes.TryGetValue(link.FromNodeId, out var fromNode) ||
                            !layerGraph.Nodes.TryGetValue(link.ToNodeId, out var toNode))
                        {
                            continue;
                        }

                        var score = continuityProvider.ScoreTransitionById(fromNode.AnimationId, toNode.AnimationId);
                        if (score is { Rating: PoseContinuityRating.HardCut })
                        {
                            var msg = $"Transition '{fromNode.Label ?? fromNode.NodeId}' -> '{toNode.Label ?? toNode.NodeId}' has a pose continuity hard cut ({score.Summary}). Consider adjusting neutral points, blend duration, or adding a bridge.";
                            _compilerEntries.Add(new DiagnosticEntry(
                                DiagnosticSeverity.Warning,
                                "POSE_CONTINUITY_HARD_CUT",
                                sourceLabel,
                                msg,
                                CharacterTrackId: compiledChar.Track.TrackId,
                                LayerId: layer.Layer.LayerId,
                                NodeId: toNode.NodeId,
                                IsRuntimeLog: false));
                        }
                    }
                }
            }

            foreach (var conflict in compiledChar.BodyPartConflicts)
            {
                var partsText = Core.Animations.BodyPartMaskUtility.FormatDisplay(conflict.ConflictingParts);
                var msg =
                    $"[{compiledChar.Track.DisplayName}] Timeline {conflict.HigherPriorityIndex} ('{conflict.HigherLayerName}') overlaps Timeline {conflict.LowerPriorityIndex} ('{conflict.LowerLayerName}') on [{conflict.StartTime:0.00}s..{conflict.EndTime:0.00}s] for {partsText}. Timeline {conflict.HigherPriorityIndex} overrides contested bones.";
                seenMessages.Add((DiagnosticSeverity.Warning, "BODY_PART_CONFLICT", msg));
                _compilerEntries.Add(new DiagnosticEntry(
                    DiagnosticSeverity.Warning,
                    "BODY_PART_CONFLICT",
                    compiledChar.Track.DisplayName,
                    msg,
                    CharacterTrackId: compiledChar.Track.TrackId,
                    LayerId: conflict.HigherLayerId,
                    NodeId: conflict.HigherNodeId,
                    IsRuntimeLog: false));
            }
        }

        foreach (var d in compiled.Diagnostics)
        {
            if (seenMessages.Contains((d.Severity, d.Code, d.Message)))
                continue;

            _compilerEntries.Add(new DiagnosticEntry(
                d.Severity,
                d.Code,
                "Timeline",
                d.Message,
                CharacterTrackId: null,
                LayerId: null,
                NodeId: d.NodeId,
                IsRuntimeLog: false));
        }

        RefreshCountsAndList();
    }

    public void AddRuntimeMessage(DiagnosticSeverity severity, string source, string message, string code = "APP")
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        _runtimeEntries.Insert(0, new DiagnosticEntry(
            severity,
            code,
            source,
            message,
            IsRuntimeLog: true));

        if (_runtimeEntries.Count > 100)
            _runtimeEntries.RemoveAt(_runtimeEntries.Count - 1);

        RefreshCountsAndList();
    }

    private void RefreshCountsAndList()
    {
        var all = EnumerateAll().ToList();
        var errorCount = all.Count(e => e.Severity == DiagnosticSeverity.Error);
        var warnCount = all.Count(e => e.Severity == DiagnosticSeverity.Warning);
        var infoCount = all.Count(e => e.Severity == DiagnosticSeverity.Info);

        var palette = WorkspaceThemeManager.CurrentPalette;
        _errorsToggle.Text = Loc.FormatFallback("diagnostics.errors_filter", "Errors ({0})", errorCount);
        _errorsToggle.Modulate = errorCount > 0 ? palette.SeverityError : palette.TextSecondary;

        _warningsToggle.Text = Loc.FormatFallback("diagnostics.warnings_filter", "Warnings ({0})", warnCount);
        _warningsToggle.Modulate = warnCount > 0 ? palette.SeverityWarning : palette.TextSecondary;

        _infoToggle.Text = Loc.FormatFallback("diagnostics.info_filter", "Info ({0})", infoCount);
        _infoToggle.Modulate = infoCount > 0 ? palette.SeverityInfo : palette.TextSecondary;

        CountsChanged?.Invoke(errorCount, warnCount, infoCount);
        RebuildList();
    }

    private void RebuildList()
    {
        foreach (var child in _listBox.GetChildren())
        {
            _listBox.RemoveChild(child);
            child.QueueFree();
        }
        _renderedRows.Clear();

        var query = _searchEdit.Text.Trim();
        var filtered = EnumerateAll().Where(entry =>
        {
            var sevOk = entry.Severity switch
            {
                DiagnosticSeverity.Error => _showErrors,
                DiagnosticSeverity.Warning => _showWarnings,
                _ => _showInfo
            };
            if (!sevOk)
                return false;

            if (string.IsNullOrEmpty(query))
                return true;

            return entry.Message.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                   entry.Code.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                   entry.Source.Contains(query, StringComparison.OrdinalIgnoreCase);
        }).ToList();

        var palette = WorkspaceThemeManager.CurrentPalette;
        if (filtered.Count == 0)
        {
            var isClean = _compilerEntries.Count == 0 && _runtimeEntries.Count == 0;
            _listBox.AddChild(new Label
            {
                Text = isClean
                    ? Loc.T("diagnostics.healthy", "Timeline compiled cleanly with 0 errors and 0 warnings.")
                    : Loc.T("diagnostics.empty", "No diagnostics matching current filters."),
                Modulate = isClean ? palette.SeveritySuccess : palette.TextMuted
            });
            return;
        }

        foreach (var entry in filtered)
        {
            var (badge, color) = entry.Severity switch
            {
                DiagnosticSeverity.Error => ("[ERR]", palette.SeverityError),
                DiagnosticSeverity.Warning => ("[WARN]", palette.SeverityWarning),
                _ => ("[INFO]", palette.SeverityInfo)
            };

            var rowText = $"{badge} [{entry.Source} · {entry.Code}] {entry.Message}";
            var canJump = entry.CharacterTrackId is not null || entry.NodeId is not null;

            var rowBtn = new Button
            {
                Text = rowText,
                Alignment = HorizontalAlignment.Left,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                TooltipText = canJump
                    ? Loc.T("diagnostics.jump_tooltip", "Click to select character/node in workspace")
                    : entry.Message
            };
            rowBtn.AddThemeColorOverride("font_color", color);
            rowBtn.AddThemeColorOverride("font_hover_color", color.Lightened(0.12f));
            rowBtn.AddThemeColorOverride("font_pressed_color", color.Lightened(0.18f));
            rowBtn.AddThemeColorOverride("font_focus_color", color.Lightened(0.12f));

            var isSelected = _selectedEntry is not null && _selectedEntry == entry;
            ApplyRowVisualState(rowBtn, color, isSelected);

            var capturedEntry = entry;
            rowBtn.GuiInput += @event =>
            {
                if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
                {
                    SelectEntry(capturedEntry);
                    ShowRowContextMenu(capturedEntry);
                    rowBtn.AcceptEvent();
                }
            };

            rowBtn.Pressed += () =>
            {
                SelectEntry(capturedEntry);
                if (canJump)
                    DiagnosticActivated?.Invoke(capturedEntry.CharacterTrackId, capturedEntry.LayerId, capturedEntry.NodeId);
            };

            _renderedRows.Add((entry, rowBtn, color));
            _listBox.AddChild(rowBtn);
        }
    }

    private void SelectEntry(DiagnosticEntry entry)
    {
        _selectedEntry = entry;
        for (var i = 0; i < _renderedRows.Count; i++)
        {
            var (rowEntry, rowBtn, color) = _renderedRows[i];
            if (GodotObject.IsInstanceValid(rowBtn))
                ApplyRowVisualState(rowBtn, color, rowEntry == entry);
        }
    }

    private static void ApplyRowVisualState(Button rowBtn, Color severityColor, bool isSelected)
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        var normalBg = isSelected
            ? new Color(palette.AccentPrimary.R, palette.AccentPrimary.G, palette.AccentPrimary.B, 0.26f)
            : Colors.Transparent;
        var hoverBg = isSelected
            ? new Color(palette.AccentPrimary.R, palette.AccentPrimary.G, palette.AccentPrimary.B, 0.34f)
            : new Color(palette.SurfaceElevated.R, palette.SurfaceElevated.G, palette.SurfaceElevated.B, 0.65f);
        var pressedBg = new Color(palette.AccentPrimary.R, palette.AccentPrimary.G, palette.AccentPrimary.B, 0.40f);
        var leftBorder = isSelected ? severityColor : Colors.Transparent;

        rowBtn.AddThemeStyleboxOverride("normal", CreateRowStyle(normalBg, leftBorder));
        rowBtn.AddThemeStyleboxOverride("hover", CreateRowStyle(hoverBg, isSelected ? severityColor : palette.BorderSubtle));
        rowBtn.AddThemeStyleboxOverride("pressed", CreateRowStyle(pressedBg, severityColor));
        rowBtn.AddThemeStyleboxOverride("focus", CreateRowStyle(normalBg, leftBorder));
    }

    private static StyleBoxFlat CreateRowStyle(Color bg, Color leftBorder) => new()
    {
        BgColor = bg,
        BorderWidthLeft = 3,
        BorderColor = leftBorder,
        CornerRadiusTopLeft = 3,
        CornerRadiusTopRight = 3,
        CornerRadiusBottomLeft = 3,
        CornerRadiusBottomRight = 3,
        ContentMarginLeft = 8,
        ContentMarginRight = 8,
        ContentMarginTop = 3,
        ContentMarginBottom = 3
    };

    private IEnumerable<DiagnosticEntry> EnumerateAll()
    {
        foreach (var c in _compilerEntries)
            yield return c;
        foreach (var r in _runtimeEntries)
            yield return r;
    }
}
