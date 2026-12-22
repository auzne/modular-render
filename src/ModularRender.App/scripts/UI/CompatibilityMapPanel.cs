using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.Core.Animations;
using ModularRender.Core.Graph;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Settings;
using CoreAnimationLibrary = ModularRender.Core.Packs.AnimationLibrary;

namespace ModularRender.App.UI;

/// <summary>
/// Interactive visual Animation Compatibility Map and spawner: renders a pan/zoomable directed
/// group transition graph highlighting live direct compatibility and auto-bridge routes from the
/// selected <see cref="SceneFlowNode"/>, paired with a filterable animation spawner list.
/// </summary>
public sealed partial class CompatibilityMapPanel : PanelContainer
{
    private readonly CoreAnimationLibrary _library;
    private CompatibilityGraph _compatibilityGraph;
    private readonly AnimationGraphController _controller;
    private readonly IPoseContinuityProvider? _continuityProvider;

    private readonly Button _modeSplitBtn;
    private readonly Button _modeMapBtn;
    private readonly Button _modeListBtn;
    private readonly Button _expandGroupsBtn;
    private readonly Button _fitBtn;
    private readonly Label _contextLabel;
    private readonly VSplitContainer _vSplit;
    private readonly PanelContainer _mapContainer;
    private readonly CompatibilityGraphCanvas _graphCanvas;
    private readonly VBoxContainer _spawnerContainer;
    private readonly LineEdit _filterInput;
    private readonly Button _clearGroupFilterBtn;
    private readonly VBoxContainer _listContainer;
    private readonly PopupMenu _contextMenu;
    private readonly Dictionary<int, Action> _contextActions = [];

    private CompatibilityMapSettingsStore? _settingsStore;
    private CompatibilityMapViewMode _viewMode = CompatibilityMapViewMode.Split;
    private int _savedSplitOffset = CompatibilityMapSettings.DefaultSplitOffset;
    private bool _suppressPersistence;
    private string? _selectedMapGroupId;

    public CompatibilityMapPanel(
        CoreAnimationLibrary library,
        CompatibilityGraph compatibilityGraph,
        AnimationGraphController controller,
        IPoseContinuityProvider? continuityProvider = null)
    {
        _library = library ?? throw new ArgumentNullException(nameof(library));
        _compatibilityGraph = compatibilityGraph ?? throw new ArgumentNullException(nameof(compatibilityGraph));
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _continuityProvider = continuityProvider;

        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;

        var rootVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        AddChild(rootVBox);

        var headerRow = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rootVBox.AddChild(headerRow);

        headerRow.AddChild(new Label
        {
            Text = Loc.T("map.title")
        });

        _modeSplitBtn = new Button { Text = Loc.T("map.mode_split"), ToggleMode = true, ButtonPressed = true };
        _modeMapBtn = new Button { Text = Loc.T("map.mode_graph"), ToggleMode = true };
        _modeListBtn = new Button { Text = Loc.T("map.mode_list"), ToggleMode = true };
        _expandGroupsBtn = new Button
        {
            Text = Loc.T("map.expand_groups"),
            ToggleMode = true,
            TooltipText = Loc.T("map.expand_groups_tooltip")
        };
        _fitBtn = new Button
        {
            Text = Loc.T("map.fit"),
            ToggleMode = true,
            ButtonPressed = true,
            TooltipText = Loc.T("map.fit_tooltip")
        };

        _modeSplitBtn.Pressed += () => SetViewMode(CompatibilityMapViewMode.Split, persist: true);
        _modeMapBtn.Pressed += () => SetViewMode(CompatibilityMapViewMode.Graph, persist: true);
        _modeListBtn.Pressed += () => SetViewMode(CompatibilityMapViewMode.List, persist: true);
        headerRow.AddChild(_modeSplitBtn);
        headerRow.AddChild(_modeMapBtn);
        headerRow.AddChild(_modeListBtn);
        headerRow.AddChild(_expandGroupsBtn);
        headerRow.AddChild(_fitBtn);

        _contextLabel = new Label
        {
            Text = Loc.T("map.context_default"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        rootVBox.AddChild(_contextLabel);

        _vSplit = new VSplitContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SplitOffsets = [_savedSplitOffset]
        };
        _vSplit.Dragged += offset =>
        {
            if (!_suppressPersistence && _viewMode == CompatibilityMapViewMode.Split)
                _savedSplitOffset = (int)offset;
        };
        _vSplit.DragEnded += () =>
        {
            if (!_suppressPersistence && _viewMode == CompatibilityMapViewMode.Split)
            {
                var offsets = _vSplit.SplitOffsets;
                if (offsets.Length > 0)
                    _savedSplitOffset = offsets[0];
                SavePersistedSettings();
            }
        };
        rootVBox.AddChild(_vSplit);

        // 1. Visual Directed Group Graph Canvas
        _mapContainer = new PanelContainer
        {
            CustomMinimumSize = new Vector2(0, 175),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _graphCanvas = new CompatibilityGraphCanvas(_library, _compatibilityGraph, _continuityProvider);
        _graphCanvas.GroupClicked += groupId =>
        {
            _selectedMapGroupId = string.Equals(_selectedMapGroupId, groupId, StringComparison.Ordinal)
                ? null
                : groupId;
            Refresh();
        };
        _graphCanvas.GroupDoubleClicked += groupId =>
        {
            var anims = _library.GetByGroup(groupId);
            if (anims.Count > 0)
            {
                var connect = _controller.SelectedNodeId is not null;
                _controller.AddAnimationNode(anims[0].Id, connectFromSelected: connect);
            }
        };
        _graphCanvas.AnimationDoubleClicked += animId =>
        {
            var connect = _controller.SelectedNodeId is not null;
            _controller.AddAnimationNode(animId, connectFromSelected: connect);
        };
        _graphCanvas.ContextMenuRequested += ShowMapContextMenu;
        _graphCanvas.ViewTransformChanged += OnCanvasViewTransformChanged;
        _expandGroupsBtn.Toggled += expanded =>
        {
            _graphCanvas.SetGroupsExpanded(expanded);
            if (!_suppressPersistence)
                SavePersistedSettings();
        };
        _fitBtn.Toggled += fitEnabled =>
        {
            if (_suppressPersistence)
                return;

            if (fitEnabled)
                _graphCanvas.FitContentToCanvas();
            else
                _graphCanvas.SetFitToView(false);

            SavePersistedSettings();
        };
        VisibilityChanged += () =>
        {
            if (IsVisibleInTree())
            {
                if (_viewMode == CompatibilityMapViewMode.Split)
                    CallDeferred(MethodName.ApplySavedSplitOffsetDeferred);
                if (_graphCanvas.FitToView)
                    Callable.From(() => _graphCanvas.FitContentToCanvas()).CallDeferred();
            }
        };
        _mapContainer.AddChild(_graphCanvas);
        _vSplit.AddChild(_mapContainer);

        _contextMenu = new PopupMenu { Name = "CompatibilityMapContextMenu" };
        _contextMenu.IdPressed += id =>
        {
            if (_contextActions.TryGetValue((int)id, out var action))
                action();
        };
        AddChild(_contextMenu);

        // 2. Searchable Animation Spawner List
        _spawnerContainer = new VBoxContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _vSplit.AddChild(_spawnerContainer);

        var filterRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _spawnerContainer.AddChild(filterRow);

        _filterInput = new LineEdit
        {
            PlaceholderText = Loc.T("map.filter_placeholder"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _filterInput.TextChanged += _ => Refresh();
        filterRow.AddChild(_filterInput);

        _clearGroupFilterBtn = new Button
        {
            Text = Loc.T("map.clear_group"),
            Visible = false
        };
        _clearGroupFilterBtn.Pressed += () =>
        {
            _selectedMapGroupId = null;
            Refresh();
        };
        filterRow.AddChild(_clearGroupFilterBtn);

        var scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
            FollowFocus = false
        };
        _spawnerContainer.AddChild(scroll);

        _listContainer = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        scroll.AddChild(_listContainer);

        _controller.SelectionChanged += _ => Refresh();
        _controller.TrackCompiled += _ => Refresh();

        Refresh();
    }

    /// <summary>
    /// Enables automatic JSON persistence of Compatibility Map preferences (Split/Graph/List view mode,
    /// Expand/Fit state, Split pane offset, and custom pan/zoom) and immediately restores saved settings.
    /// </summary>
    public void EnableSettingsPersistence(string settingsFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsFilePath);
        _settingsStore = new CompatibilityMapSettingsStore(settingsFilePath);
        var loaded = _settingsStore.Load();
        ApplySettings(loaded);
    }

    private void ApplySettings(CompatibilityMapSettings settings)
    {
        _suppressPersistence = true;
        try
        {
            _savedSplitOffset = settings.SplitOffset;
            SetViewMode(settings.ViewMode, persist: false);

            _expandGroupsBtn.SetPressedNoSignal(settings.GroupsExpanded);
            _graphCanvas.SetGroupsExpanded(settings.GroupsExpanded);

            _fitBtn.SetPressedNoSignal(settings.FitToView);
            _graphCanvas.ApplyViewState(
                settings.FitToView,
                new Vector2(settings.GraphPanX, settings.GraphPanY),
                settings.GraphZoom);

            if (settings.ViewMode == CompatibilityMapViewMode.Split)
            {
                _vSplit.SplitOffsets = [_savedSplitOffset];
                CallDeferred(MethodName.ApplySavedSplitOffsetDeferred);
            }
        }
        finally
        {
            _suppressPersistence = false;
        }
    }

    private void ApplySavedSplitOffsetDeferred()
    {
        if (_viewMode != CompatibilityMapViewMode.Split)
            return;

        _suppressPersistence = true;
        try
        {
            _vSplit.SplitOffsets = [_savedSplitOffset];
        }
        finally
        {
            _suppressPersistence = false;
        }
    }

    private void OnCanvasViewTransformChanged(bool fitToView)
    {
        if (_suppressPersistence)
            return;

        _fitBtn.SetPressedNoSignal(fitToView);
        SavePersistedSettings();
    }

    private void SavePersistedSettings()
    {
        if (_suppressPersistence || _settingsStore is null)
            return;

        var current = new CompatibilityMapSettings
        {
            ViewMode = _viewMode,
            GroupsExpanded = _expandGroupsBtn.ButtonPressed,
            FitToView = _graphCanvas.FitToView,
            SplitOffset = _savedSplitOffset,
            GraphPanX = _graphCanvas.PanOffset.X,
            GraphPanY = _graphCanvas.PanOffset.Y,
            GraphZoom = _graphCanvas.Zoom
        };
        _settingsStore.Save(current);
    }

    private void SetViewMode(CompatibilityMapViewMode mode, bool persist)
    {
        _viewMode = mode;
        _modeSplitBtn.SetPressedNoSignal(mode == CompatibilityMapViewMode.Split);
        _modeMapBtn.SetPressedNoSignal(mode == CompatibilityMapViewMode.Graph);
        _modeListBtn.SetPressedNoSignal(mode == CompatibilityMapViewMode.List);

        _mapContainer.Visible = mode is CompatibilityMapViewMode.Split or CompatibilityMapViewMode.Graph;
        _spawnerContainer.Visible = mode is CompatibilityMapViewMode.Split or CompatibilityMapViewMode.List;

        if (mode == CompatibilityMapViewMode.Split)
        {
            _vSplit.SplitOffsets = [_savedSplitOffset];
            CallDeferred(MethodName.ApplySavedSplitOffsetDeferred);
        }

        if (_mapContainer.Visible && _graphCanvas.FitToView)
            Callable.From(() => _graphCanvas.FitContentToCanvas()).CallDeferred();

        if (persist && !_suppressPersistence)
            SavePersistedSettings();
    }

    public void UpdateCompatibilityGraph(CompatibilityGraph compatibilityGraph)
    {
        _compatibilityGraph = compatibilityGraph ?? throw new ArgumentNullException(nameof(compatibilityGraph));
        _graphCanvas.UpdateGraph(_compatibilityGraph);
        Refresh();
    }

    public void Refresh()
    {
        foreach (var child in _listContainer.GetChildren())
        {
            _listContainer.RemoveChild(child);
            child.QueueFree();
        }

        ModularAnimation? selectedAnim = null;
        SmartBridgeConfig? activeBridgeCfg = null;
        IReadOnlyList<string>? activeBridgeIntermediates = null;
        string? targetGroupId = null;

        if (_controller.SelectedNodeId is string selectedId &&
            _controller.Graph.Nodes.TryGetValue(selectedId, out var selectedNode) &&
            _library.TryGetAnimation(selectedNode.AnimationId, out var foundAnim) &&
            foundAnim is not null)
        {
            selectedAnim = foundAnim;
            var outgoing = _controller.Graph.GetOutgoingLinks(selectedId);
            if (outgoing.Count > 0)
            {
                var link = outgoing[0];
                activeBridgeCfg = link.BridgeConfig;
                if (_controller.Graph.Nodes.TryGetValue(link.ToNodeId, out var toNode) &&
                    _library.TryGetAnimation(toNode.AnimationId, out var toAnim) &&
                    toAnim is not null)
                {
                    targetGroupId = toAnim.GroupId;
                }

                var resolved = _controller.LastCompiledTrack?.ResolvedBridges
                    .FirstOrDefault(b => string.Equals(b.LinkId, link.LinkId, StringComparison.Ordinal));
                activeBridgeIntermediates = resolved?.IntermediateAnimationIds;
            }

            _contextLabel.Text =
                $"From: {selectedAnim.EffectiveDisplayName} [{selectedAnim.GroupId} -> {selectedAnim.EffectiveExitStance ?? "any"}]";
        }
        else
        {
            _contextLabel.Text = Loc.T("map.context_hint");
        }

        _clearGroupFilterBtn.Visible = _selectedMapGroupId is not null;
        if (_selectedMapGroupId is not null)
            _clearGroupFilterBtn.Text = $"[{_selectedMapGroupId}] x";

        _graphCanvas.UpdateState(
            sourceAnim: selectedAnim,
            activeTargetGroupId: targetGroupId,
            activeBridgeIntermediates: activeBridgeIntermediates,
            selectedFilterGroupId: _selectedMapGroupId);

        var query = _filterInput.Text.Trim();
        var groups = _library.GetAllGroups();
        var options = (activeBridgeCfg ?? new SmartBridgeConfig()).ToAutoConnectOptions();

        foreach (var groupId in groups)
        {
            if (_selectedMapGroupId is not null &&
                !string.Equals(groupId, _selectedMapGroupId, StringComparison.Ordinal))
            {
                continue;
            }

            var animsInGroup = _library.GetByGroup(groupId)
                .Where(a => MatchesFilter(a, query))
                .ToArray();

            if (animsInGroup.Length == 0)
                continue;

            var groupHeader = new Label
            {
                Text = $"[{groupId}]",
                ThemeTypeVariation = WorkspaceThemeVariations.AccentLabel
            };
            _listContainer.AddChild(groupHeader);

            foreach (var anim in animsInGroup)
                _listContainer.AddChild(CreateAnimationRow(anim, selectedAnim, options));
        }
    }

    private Control CreateAnimationRow(
        ModularAnimation anim,
        ModularAnimation? selectedAnim,
        AutoConnectOptions bridgeOptions)
    {
        var box = new DraggableAnimationRow(anim);
        var capturedAnimId = anim.Id;
        var capturedGroupId = anim.GroupId;
        box.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
            {
                ShowAnimationContextMenu(capturedAnimId, capturedGroupId);
                box.AcceptEvent();
            }
            else if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true, DoubleClick: true })
            {
                var connect = _controller.SelectedNodeId is not null;
                _controller.AddAnimationNode(capturedAnimId, connectFromSelected: connect);
                box.AcceptEvent();
            }
        };
        var topRow = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Pass
        };
        box.AddChild(topRow);

        var paramBadge = anim.Parameters.Count > 0 ? $" ({anim.Parameters.Count}p)" : string.Empty;
        var baseTip = anim.Tags.Count > 0 ? $"Tags: {string.Join(", ", anim.Tags)}" : anim.Id;
        var nameLabel = new Label
        {
            Text = $"{anim.EffectiveDisplayName}{paramBadge}",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipText = true,
            MouseFilter = MouseFilterEnum.Ignore,
            TooltipText = baseTip
        };
        box.TooltipText = Loc.Format("map.drag_tooltip", baseTip);
        topRow.AddChild(nameLabel);

        var addBtn = new Button
        {
            Text = "+",
            TooltipText = Loc.Format("map.add_node_tooltip", anim.EffectiveDisplayName)
        };
        addBtn.Pressed += () => _controller.AddAnimationNode(anim.Id, connectFromSelected: false);
        topRow.AddChild(addBtn);

        var chainBtn = new Button
        {
            Text = "->",
            TooltipText = Loc.T("map.chain_node_tooltip"),
            Disabled = selectedAnim is null
        };
        chainBtn.Pressed += () => _controller.AddAnimationNode(anim.Id, connectFromSelected: true);
        topRow.AddChild(chainBtn);

        var (statusText, statusColor) = DescribeCompatibility(selectedAnim, anim, bridgeOptions);
        var statusLabel = new Label
        {
            Text = statusText,
            MouseFilter = MouseFilterEnum.Ignore,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        WorkspaceThemeManager.SetLabelColor(statusLabel, statusColor);
        box.AddChild(statusLabel);

        return box;
    }

    private static Control CreateAnimationDragPreview(ModularAnimation anim)
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        var panel = new PanelContainer
        {
            MouseFilter = MouseFilterEnum.Ignore
        };
        var style = new StyleBoxFlat
        {
            BgColor = palette.SurfaceElevated,
            BorderColor = palette.BorderAccent,
            BorderWidthLeft = 2,
            BorderWidthRight = 2,
            BorderWidthTop = 2,
            BorderWidthBottom = 2,
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4,
            ContentMarginLeft = 8,
            ContentMarginRight = 8,
            ContentMarginTop = 4,
            ContentMarginBottom = 4
        };
        panel.AddThemeStyleboxOverride("panel", style);
        panel.AddChild(new Label
        {
            Text = $"[{anim.GroupId}] {anim.EffectiveDisplayName}",
            MouseFilter = MouseFilterEnum.Ignore
        });
        return panel;
    }

    private sealed partial class DraggableAnimationRow : VBoxContainer
    {
        private readonly ModularAnimation _animation;

        public DraggableAnimationRow(ModularAnimation animation)
        {
            _animation = animation;
            SizeFlagsHorizontal = SizeFlags.ExpandFill;
            MouseFilter = MouseFilterEnum.Stop;
            MouseDefaultCursorShape = CursorShape.PointingHand;
        }

        public override Variant _GetDragData(Vector2 atPosition)
        {
            SetDragPreview(CreateAnimationDragPreview(_animation));
            return AnimationGraphController.CreateAnimationDragPayload(_animation.Id);
        }
    }

    private void ShowAnimationContextMenu(string animationId, string groupId)
    {
        _contextMenu.Clear();
        _contextActions.Clear();
        var id = 1;

        void AddItem(string label, Action action, bool disabled = false)
        {
            var itemId = id++;
            _contextMenu.AddItem(label, itemId);
            if (disabled)
                _contextMenu.SetItemDisabled(_contextMenu.GetItemIndex(itemId), true);
            _contextActions[itemId] = action;
        }

        AddItem(Loc.T("context_menu.spawn_in_graph"),
            () => _controller.AddAnimationNode(animationId, connectFromSelected: false));
        AddItem(
            Loc.T("context_menu.chain_after_selected"),
            () => _controller.AddAnimationNode(animationId, connectFromSelected: true),
            disabled: _controller.SelectedNodeId is null);
        _contextMenu.AddSeparator();
        AddItem(Loc.Format("context_menu.filter_by_group", groupId), () =>
        {
            _selectedMapGroupId = groupId;
            Refresh();
        });

        WorkspaceContextMenuHelper.ShowAtCursor(_contextMenu, this);
    }

    private void ShowMapContextMenu(string? hitGroupId, string? hitAnimationId)
    {
        _contextMenu.Clear();
        _contextActions.Clear();
        var id = 1;

        void AddItem(string label, Action action, bool disabled = false)
        {
            var itemId = id++;
            _contextMenu.AddItem(label, itemId);
            if (disabled)
                _contextMenu.SetItemDisabled(_contextMenu.GetItemIndex(itemId), true);
            _contextActions[itemId] = action;
        }

        var targetAnimId = hitAnimationId;
        if (targetAnimId is null && hitGroupId is not null)
            targetAnimId = _library.GetByGroup(hitGroupId).FirstOrDefault()?.Id;

        if (targetAnimId is not null)
        {
            var animToSpawn = targetAnimId;
            AddItem(Loc.T("context_menu.spawn_in_graph"),
                () => _controller.AddAnimationNode(animToSpawn, connectFromSelected: false));
            AddItem(
                Loc.T("context_menu.chain_after_selected"),
                () => _controller.AddAnimationNode(animToSpawn, connectFromSelected: true),
                disabled: _controller.SelectedNodeId is null);
        }

        if (hitGroupId is not null)
        {
            var grp = hitGroupId;
            if (_contextMenu.ItemCount > 0)
                _contextMenu.AddSeparator();
            AddItem(Loc.Format("context_menu.filter_by_group", grp), () =>
            {
                _selectedMapGroupId = grp;
                Refresh();
            });
        }

        if (_selectedMapGroupId is not null)
        {
            AddItem(Loc.T("context_menu.clear_group_filter"), () =>
            {
                _selectedMapGroupId = null;
                Refresh();
            });
        }

        if (_contextMenu.ItemCount > 0)
            _contextMenu.AddSeparator();

        AddItem(Loc.T("context_menu.toggle_expand_groups"), () =>
        {
            _expandGroupsBtn.ButtonPressed = !_expandGroupsBtn.ButtonPressed;
        });
        AddItem(Loc.T("context_menu.fit_map_view"), () =>
        {
            _fitBtn.SetPressedNoSignal(true);
            _graphCanvas.FitContentToCanvas();
            SavePersistedSettings();
        });

        WorkspaceContextMenuHelper.ShowAtCursor(_contextMenu, this);
    }

    private (string Text, Color Color) DescribeCompatibility(
        ModularAnimation? fromAnim,
        ModularAnimation targetAnim,
        AutoConnectOptions bridgeOptions)
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        if (fromAnim is null)
        {
            var bridgeTag = CompatibilityGraph.IsBridgeAnimation(targetAnim) ? " | bridge" : string.Empty;
            return ($"  stance: {targetAnim.EntryStance ?? "any"} -> {targetAnim.EffectiveExitStance ?? "any"}{bridgeTag}",
                palette.TextSecondary);
        }

        if (_compatibilityGraph.TryGetDirectEdge(fromAnim.Id, targetAnim.Id, out var direct) && direct is not null)
        {
            var (baseText, baseColor) = direct.Reason switch
            {
                CompatibilityReason.SameGroup when direct.HasStanceMismatchWarning =>
                    ("  Same group (stance mismatch warning)", palette.SeverityWarning),
                CompatibilityReason.SameGroup =>
                    ("  Direct: Intra-group neutral-point switch", palette.SeveritySuccess),
                CompatibilityReason.ParentGroupAndStanceMatch =>
                    ("  Direct: Parent group + stance match", palette.SeverityInfo),
                CompatibilityReason.ParentGroup =>
                    ("  Direct: Parent group match", palette.SeverityInfo),
                _ =>
                    ("  Direct: Stance match", palette.AccentHover)
            };

            var score = _continuityProvider?.ScoreTransition(fromAnim, targetAnim);
            if (score is not null && score.Rating != PoseContinuityRating.Unknown)
            {
                var badgeColor = score.Rating switch
                {
                    PoseContinuityRating.Smooth => baseColor,
                    PoseContinuityRating.MinorPop => palette.SeverityWarning,
                    PoseContinuityRating.HardCut => palette.SeverityError,
                    _ => baseColor
                };
                return ($"{baseText} | [{score.ShortBadge}]", badgeColor);
            }

            return (baseText, baseColor);
        }

        var path = AutoConnector.FindPath(_compatibilityGraph, fromAnim.Id, targetAnim.Id, bridgeOptions);
        if (path.IsSuccess)
        {
            var hops = path.IntermediateAnimationIds
                .Select(id => _library.TryGetAnimation(id, out var a) && a is not null ? a.EffectiveDisplayName : id);
            return ($"  Auto-Bridge: via {string.Join(" -> ", hops)}", palette.SeverityWarning);
        }

        return ($"  Incompatible (no bridge within {bridgeOptions.MaxHops} hop(s))", palette.TextMuted);
    }

    public override void _EnterTree()
    {
        WorkspaceThemeManager.ThemeChanged += OnWorkspaceThemeChanged;
        OnWorkspaceThemeChanged(WorkspaceThemeManager.CurrentPalette);
    }

    public override void _ExitTree()
    {
        WorkspaceThemeManager.ThemeChanged -= OnWorkspaceThemeChanged;
    }

    private void OnWorkspaceThemeChanged(WorkspaceThemePalette _)
    {
        Refresh();
        _graphCanvas.QueueRedraw();
    }

    private static bool MatchesFilter(ModularAnimation anim, string query)
    {
        if (string.IsNullOrEmpty(query))
            return true;

        return anim.EffectiveDisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               anim.AnimationId.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               anim.GroupId.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               anim.Tags.Any(t => t.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Custom-drawn interactive directed graph view over <see cref="CompatibilityGraph"/> groups,
    /// supporting pan/zoom, live transition/bridge path highlighting, expandable group containers
    /// with constrained-draggable animation sub-nodes, hover tooltips, and click-to-filter/spawn.
    /// </summary>
    private sealed partial class CompatibilityGraphCanvas : Control
    {
        private const float CompactNodeWidth = 108f;
        private const float CompactNodeHeight = 36f;
        private const float GroupHeaderHeight = 22f;
        private const float GroupInnerPad = 8f;
        private const float AnimNodeWidth = 128f;
        private const float AnimNodeHeight = 26f;
        private const float AnimNodeGap = 6f;

        private readonly CoreAnimationLibrary _library;
        private CompatibilityGraph _graph;
        private readonly IPoseContinuityProvider? _continuityProvider;
        private readonly Dictionary<string, Vector2> _groupPositions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Vector2> _groupSizes = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Vector2> _animLocalOffsets = new(StringComparer.Ordinal);
        private IReadOnlyList<GroupCompatibilityEdge> _groupEdges = [];

        private ModularAnimation? _sourceAnim;
        private string? _activeTargetGroupId;
        private HashSet<string> _bridgeGroupSet = new(StringComparer.Ordinal);
        private List<(string FromGroup, string ToGroup)> _highlightedRouteEdges = [];
        private string? _selectedFilterGroupId;
        private string? _hoveredGroupId;
        private string? _hoveredAnimId;

        private bool _groupsExpanded;
        private string? _draggingAnimId;
        private string? _draggingAnimGroupId;
        private Vector2 _dragPointerOffset;
        private Vector2 _dragAnimStartLocalOffset;
        private bool _didDragAnim;
        private string? _pendingGroupDragId;
        private Vector2 _leftPressPos;

        private Vector2 _panOffset = new(CompatibilityMapSettings.DefaultPanX, CompatibilityMapSettings.DefaultPanY);
        private float _zoom = CompatibilityMapSettings.DefaultZoomCompact;
        private bool _fitToView = true;
        private bool _panning;
        private bool _didPan;
        private bool _rightButtonDown;
        private Vector2 _rightPressPos;
        private bool _rightDragged;

        public CompatibilityGraphCanvas(
            CoreAnimationLibrary library,
            CompatibilityGraph graph,
            IPoseContinuityProvider? continuityProvider = null)
        {
            _library = library;
            _graph = graph;
            _continuityProvider = continuityProvider;
            ClipContents = true;
            MouseFilter = MouseFilterEnum.Stop;
            Resized += () =>
            {
                if (_fitToView)
                    FitContentToCanvas();
            };
            ComputeLayout();
        }

        public bool FitToView => _fitToView;
        public Vector2 PanOffset => _panOffset;
        public float Zoom => _zoom;

        public event Action<string>? GroupClicked;
        public event Action<string>? GroupDoubleClicked;
        public event Action<string>? AnimationDoubleClicked;
        public event Action<string?, string?>? ContextMenuRequested;
        public event Action<bool>? ViewTransformChanged;

        public void SetGroupsExpanded(bool expanded)
        {
            if (_groupsExpanded == expanded)
                return;

            _groupsExpanded = expanded;
            _draggingAnimId = null;
            _draggingAnimGroupId = null;
            ComputeLayout();
            if (_fitToView)
                FitContentToCanvas();
            else
                QueueRedraw();
        }

        public void SetFitToView(bool fit)
        {
            _fitToView = fit;
            if (fit)
                FitContentToCanvas();
        }

        public void ApplyViewState(bool fitToView, Vector2 panOffset, float zoom)
        {
            _fitToView = fitToView;
            _panOffset = panOffset;
            _zoom = Mathf.Clamp(zoom, 0.35f, 1.8f);
            if (_fitToView)
                FitContentToCanvas();
            else
                QueueRedraw();
        }

        public void FitContentToCanvas()
        {
            _fitToView = true;
            if (_groupPositions.Count == 0 || Size.X < 40f || Size.Y < 40f)
            {
                _panOffset = new Vector2(CompatibilityMapSettings.DefaultPanX, CompatibilityMapSettings.DefaultPanY);
                _zoom = _groupsExpanded ? CompatibilityMapSettings.DefaultZoomExpanded : CompatibilityMapSettings.DefaultZoomCompact;
                QueueRedraw();
                return;
            }

            var minX = float.MaxValue;
            var minY = float.MaxValue;
            var maxX = float.MinValue;
            var maxY = float.MinValue;
            foreach (var (gId, pos) in _groupPositions)
            {
                var size = _groupSizes.TryGetValue(gId, out var s)
                    ? s
                    : new Vector2(CompactNodeWidth, CompactNodeHeight);
                if (pos.X < minX) minX = pos.X;
                if (pos.Y < minY) minY = pos.Y;
                if (pos.X + size.X > maxX) maxX = pos.X + size.X;
                if (pos.Y + size.Y > maxY) maxY = pos.Y + size.Y;
            }

            var contentW = MathF.Max(1f, maxX - minX);
            var contentH = MathF.Max(1f, maxY - minY);
            const float padX = 16f;
            const float padTop = 14f;
            const float padBottom = 28f; // leave space for bottom legend line
            var availW = MathF.Max(24f, Size.X - (padX * 2f));
            var availH = MathF.Max(24f, Size.Y - padTop - padBottom);

            _zoom = Mathf.Clamp(MathF.Min(availW / contentW, availH / contentH), 0.35f, 1.35f);
            var scaledW = contentW * _zoom;
            var scaledH = contentH * _zoom;
            var offsetX = padX + MathF.Max(0f, (availW - scaledW) * 0.5f) - (minX * _zoom);
            var offsetY = padTop + MathF.Max(0f, (availH - scaledH) * 0.5f) - (minY * _zoom);
            _panOffset = new Vector2(offsetX, offsetY);
            QueueRedraw();
        }

        public void ResetView() => FitContentToCanvas();

        public void UpdateGraph(CompatibilityGraph graph)
        {
            _graph = graph ?? throw new ArgumentNullException(nameof(graph));
            ComputeLayout();
            if (_fitToView)
                FitContentToCanvas();
            else
                QueueRedraw();
        }

        public void UpdateState(
            ModularAnimation? sourceAnim,
            string? activeTargetGroupId,
            IReadOnlyList<string>? activeBridgeIntermediates,
            string? selectedFilterGroupId)
        {
            if (_groupPositions.Count != _graph.Groups.Count)
                ComputeLayout();

            _sourceAnim = sourceAnim;
            _activeTargetGroupId = activeTargetGroupId;
            _selectedFilterGroupId = selectedFilterGroupId;

            _bridgeGroupSet.Clear();
            _highlightedRouteEdges.Clear();

            if (sourceAnim is not null && activeTargetGroupId is not null)
            {
                var prevGroup = sourceAnim.GroupId;
                if (activeBridgeIntermediates is { Count: > 0 })
                {
                    foreach (var animId in activeBridgeIntermediates)
                    {
                        if (_library.TryGetAnimation(animId, out var bAnim) && bAnim is not null)
                        {
                            _bridgeGroupSet.Add(bAnim.GroupId);
                            _highlightedRouteEdges.Add((prevGroup, bAnim.GroupId));
                            prevGroup = bAnim.GroupId;
                        }
                    }
                }

                _highlightedRouteEdges.Add((prevGroup, activeTargetGroupId));
            }

            QueueRedraw();
        }

        private void ComputeLayout()
        {
            _groupPositions.Clear();
            _groupSizes.Clear();
            _groupEdges = _graph.GetGroupEdges(includeIntraGroup: false);

            var groups = _graph.Groups.Keys.OrderBy(g => g, StringComparer.Ordinal).ToArray();
            var colLeft = new List<string>();
            var colMid = new List<string>();
            var colBridge = new List<string>();
            var colRight = new List<string>();

            foreach (var g in groups)
            {
                var anims = _graph.Groups[g];
                var isBridge = g.StartsWith("bridge", StringComparison.OrdinalIgnoreCase) ||
                               anims.All(CompatibilityGraph.IsBridgeAnimation);

                if (isBridge)
                {
                    colBridge.Add(g);
                }
                else if (g.Contains("idle", StringComparison.OrdinalIgnoreCase))
                {
                    colLeft.Add(g);
                }
                else if (anims.Any(a => !string.Equals(a.EntryStance, "standing", StringComparison.OrdinalIgnoreCase) &&
                                        !string.IsNullOrWhiteSpace(a.EntryStance)))
                {
                    colRight.Add(g);
                }
                else
                {
                    colMid.Add(g);
                }

                ComputeGroupSizeAndChildDefaults(g, anims);
            }

            if (!_groupsExpanded)
            {
                PlaceCompactColumn(colLeft, x: 10f, ySpacing: 64f);
                PlaceCompactColumn(colMid, x: 142f, ySpacing: 68f);
                PlaceCompactColumn(colBridge, x: 278f, ySpacing: 64f);
                PlaceCompactColumn(colRight, x: 414f, ySpacing: 64f);
            }
            else
            {
                var cursorX = 12f;
                foreach (var col in new[] { colLeft, colMid, colBridge, colRight })
                {
                    if (col.Count == 0)
                        continue;

                    var maxColWidth = 0f;
                    var cursorY = 12f;
                    foreach (var g in col)
                    {
                        var size = _groupSizes[g];
                        _groupPositions[g] = new Vector2(cursorX, cursorY);
                        cursorY += size.Y + 26f;
                        maxColWidth = MathF.Max(maxColWidth, size.X);
                    }

                    cursorX += maxColWidth + 44f;
                }
            }
        }

        private void ComputeGroupSizeAndChildDefaults(string groupId, IReadOnlyList<ModularAnimation> anims)
        {
            if (!_groupsExpanded)
            {
                _groupSizes[groupId] = new Vector2(CompactNodeWidth, CompactNodeHeight);
                return;
            }

            var count = Math.Max(1, anims.Count);
            var cols = count >= 4 ? 2 : 1;
            var rows = (int)MathF.Ceiling(count / (float)cols);

            // Provide comfortable interior padding so animation sub-nodes can be freely rearranged inside the group box.
            var width = (GroupInnerPad * 2f) + (cols * AnimNodeWidth) + ((cols - 1) * AnimNodeGap) + 28f;
            var height = GroupHeaderHeight + (GroupInnerPad * 2f) + (rows * AnimNodeHeight) + ((rows - 1) * AnimNodeGap) + 20f;
            var groupSize = new Vector2(MathF.Max(168f, width), MathF.Max(78f, height));
            _groupSizes[groupId] = groupSize;

            for (var i = 0; i < anims.Count; i++)
            {
                var anim = anims[i];
                if (!_animLocalOffsets.TryGetValue(anim.Id, out var existing))
                {
                    var col = i % cols;
                    var row = i / cols;
                    existing = new Vector2(
                        GroupInnerPad + col * (AnimNodeWidth + AnimNodeGap),
                        GroupHeaderHeight + GroupInnerPad + row * (AnimNodeHeight + AnimNodeGap));
                }

                _animLocalOffsets[anim.Id] = ClampAnimLocalOffset(existing, groupSize);
            }
        }

        private static Vector2 ClampAnimLocalOffset(Vector2 localOffset, Vector2 groupSize)
        {
            var minX = GroupInnerPad;
            var maxX = MathF.Max(minX, groupSize.X - GroupInnerPad - AnimNodeWidth);
            var minY = GroupHeaderHeight + GroupInnerPad;
            var maxY = MathF.Max(minY, groupSize.Y - GroupInnerPad - AnimNodeHeight);
            return new Vector2(
                Mathf.Clamp(localOffset.X, minX, maxX),
                Mathf.Clamp(localOffset.Y, minY, maxY));
        }

        private void PlaceCompactColumn(List<string> groupIds, float x, float ySpacing)
        {
            for (var i = 0; i < groupIds.Count; i++)
                _groupPositions[groupIds[i]] = new Vector2(x, 12f + (i * ySpacing));
        }

        public override void _GuiInput(InputEvent @event)
        {
            switch (@event)
            {
                case InputEventMouseButton mb:
                    if (mb.ButtonIndex == MouseButton.Right)
                    {
                        if (mb.Pressed)
                        {
                            _panning = true;
                            _didPan = false;
                            _rightButtonDown = true;
                            _rightPressPos = mb.Position;
                            _rightDragged = false;
                        }
                        else
                        {
                            var finishedPan = _panning && _didPan;
                            _panning = false;
                            _didPan = false;
                            var wasQuickClick = _rightButtonDown && !_rightDragged;
                            _rightButtonDown = false;
                            if (finishedPan)
                            {
                                _fitToView = false;
                                ViewTransformChanged?.Invoke(false);
                            }

                            if (wasQuickClick)
                            {
                                string? hitAnimId = null;
                                string? hitGrpId = null;
                                if (_groupsExpanded && HitTestAnimationNode(mb.Position, out var animGrp, out var aId, out _))
                                {
                                    hitGrpId = animGrp;
                                    hitAnimId = aId;
                                }
                                else
                                {
                                    hitGrpId = HitTestGroup(mb.Position);
                                }

                                ContextMenuRequested?.Invoke(hitGrpId, hitAnimId);
                            }
                        }

                        AcceptEvent();
                    }
                    else if (mb.ButtonIndex == MouseButton.Middle)
                    {
                        if (mb.Pressed)
                        {
                            _panning = true;
                            _didPan = false;
                        }
                        else
                        {
                            var finishedPan = _panning && _didPan;
                            _panning = false;
                            _didPan = false;
                            if (finishedPan)
                            {
                                _fitToView = false;
                                ViewTransformChanged?.Invoke(false);
                            }
                        }

                        AcceptEvent();
                    }
                    else if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelUp)
                    {
                        _zoom = Mathf.Clamp(_zoom * 1.1f, 0.35f, 1.8f);
                        _fitToView = false;
                        QueueRedraw();
                        ViewTransformChanged?.Invoke(false);
                        AcceptEvent();
                    }
                    else if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelDown)
                    {
                        _zoom = Mathf.Clamp(_zoom * 0.9f, 0.35f, 1.8f);
                        _fitToView = false;
                        QueueRedraw();
                        ViewTransformChanged?.Invoke(false);
                        AcceptEvent();
                    }
                    else if (mb.ButtonIndex == MouseButton.Left)
                    {
                        if (mb.Pressed)
                        {
                            _leftPressPos = mb.Position;
                            _pendingGroupDragId = null;

                            if (_groupsExpanded && HitTestAnimationNode(mb.Position, out var animGroupId, out var animId, out var animTopLeft))
                            {
                                if (mb.DoubleClick)
                                {
                                    _draggingAnimId = null;
                                    _draggingAnimGroupId = null;
                                    AnimationDoubleClicked?.Invoke(animId);
                                }
                                else
                                {
                                    var graphPos = (mb.Position - _panOffset) / _zoom;
                                    _draggingAnimId = animId;
                                    _draggingAnimGroupId = animGroupId;
                                    _dragPointerOffset = graphPos - animTopLeft;
                                    _dragAnimStartLocalOffset = _animLocalOffsets.TryGetValue(animId, out var startOff)
                                        ? startOff
                                        : Vector2.Zero;
                                    _didDragAnim = false;
                                }

                                AcceptEvent();
                                return;
                            }

                            var hit = HitTestGroup(mb.Position);
                            if (hit is not null)
                            {
                                if (mb.DoubleClick)
                                    GroupDoubleClicked?.Invoke(hit);
                                else
                                    _pendingGroupDragId = hit;
                            }
                            else if (_selectedFilterGroupId is not null)
                            {
                                GroupClicked?.Invoke(_selectedFilterGroupId);
                            }

                            AcceptEvent();
                        }
                        else if (_draggingAnimId is not null)
                        {
                            var draggedGroup = _draggingAnimGroupId;
                            var wasDrag = _didDragAnim;
                            _draggingAnimId = null;
                            _draggingAnimGroupId = null;
                            _didDragAnim = false;

                            if (!wasDrag && draggedGroup is not null)
                                GroupClicked?.Invoke(draggedGroup);

                            QueueRedraw();
                            AcceptEvent();
                        }
                        else if (_pendingGroupDragId is not null)
                        {
                            var clickedGroup = _pendingGroupDragId;
                            _pendingGroupDragId = null;
                            GroupClicked?.Invoke(clickedGroup);
                            AcceptEvent();
                        }
                    }

                    break;

                case InputEventMouseMotion mm:
                    if (_panning)
                    {
                        if (_rightButtonDown && mm.Position.DistanceTo(_rightPressPos) > 5f)
                            _rightDragged = true;
                        if (mm.Relative.LengthSquared() > 0.01f)
                            _didPan = true;
                        _panOffset += mm.Relative;
                        QueueRedraw();
                        AcceptEvent();
                    }
                    else if (_draggingAnimId is not null &&
                             _draggingAnimGroupId is not null &&
                             _groupPositions.TryGetValue(_draggingAnimGroupId, out var grpPos) &&
                             _groupSizes.TryGetValue(_draggingAnimGroupId, out var grpSize))
                    {
                        var graphPos = (mm.Position - _panOffset) / _zoom;
                        var groupRect = new Rect2(grpPos, grpSize).Grow(8f);
                        var insideCanvas = new Rect2(Vector2.Zero, Size).HasPoint(mm.Position);

                        if (!insideCanvas || !groupRect.HasPoint(graphPos))
                        {
                            var dragAnimId = _draggingAnimId;
                            _animLocalOffsets[dragAnimId] = _dragAnimStartLocalOffset;
                            _draggingAnimId = null;
                            _draggingAnimGroupId = null;
                            _didDragAnim = false;
                            QueueRedraw();
                            StartAnimationDragToGraph(dragAnimId);
                            AcceptEvent();
                        }
                        else
                        {
                            var desiredLocal = graphPos - grpPos - _dragPointerOffset;
                            _animLocalOffsets[_draggingAnimId] = ClampAnimLocalOffset(desiredLocal, grpSize);
                            _didDragAnim = true;
                            QueueRedraw();
                            AcceptEvent();
                        }
                    }
                    else if (_pendingGroupDragId is not null && mm.Position.DistanceTo(_leftPressPos) > 6f)
                    {
                        var dragGroupId = _pendingGroupDragId;
                        _pendingGroupDragId = null;
                        var anims = _library.GetByGroup(dragGroupId);
                        if (anims.Count > 0)
                            StartAnimationDragToGraph(anims[0].Id);
                        AcceptEvent();
                    }
                    else
                    {
                        string? hoveredAnim = null;
                        string? hoveredGroup = null;
                        if (_groupsExpanded && HitTestAnimationNode(mm.Position, out var hitAnimGroup, out var hitAnimId, out _))
                        {
                            hoveredAnim = hitAnimId;
                            hoveredGroup = hitAnimGroup;
                        }
                        else
                        {
                            hoveredGroup = HitTestGroup(mm.Position);
                        }

                        if (!string.Equals(hoveredGroup, _hoveredGroupId, StringComparison.Ordinal) ||
                            !string.Equals(hoveredAnim, _hoveredAnimId, StringComparison.Ordinal))
                        {
                            _hoveredGroupId = hoveredGroup;
                            _hoveredAnimId = hoveredAnim;
                            TooltipText = BuildHoverTooltip(hoveredGroup, hoveredAnim);
                            QueueRedraw();
                        }
                    }

                    break;
            }
        }

        private bool HitTestAnimationNode(Vector2 screenPos, out string groupId, out string animId, out Vector2 animGraphTopLeft)
        {
            var graphPos = (screenPos - _panOffset) / _zoom;
            foreach (var (gId, gPos) in _groupPositions)
            {
                if (!_graph.Groups.TryGetValue(gId, out var anims))
                    continue;

                // Reverse order so top-drawn items win overlap hits
                for (var i = anims.Count - 1; i >= 0; i--)
                {
                    var anim = anims[i];
                    if (!_animLocalOffsets.TryGetValue(anim.Id, out var localOffset))
                        continue;

                    var topLeft = gPos + localOffset;
                    var rect = new Rect2(topLeft, new Vector2(AnimNodeWidth, AnimNodeHeight));
                    if (rect.HasPoint(graphPos))
                    {
                        groupId = gId;
                        animId = anim.Id;
                        animGraphTopLeft = topLeft;
                        return true;
                    }
                }
            }

            groupId = string.Empty;
            animId = string.Empty;
            animGraphTopLeft = Vector2.Zero;
            return false;
        }

        private string? HitTestGroup(Vector2 screenPos)
        {
            var graphPos = (screenPos - _panOffset) / _zoom;
            foreach (var (groupId, topLeft) in _groupPositions)
            {
                var size = _groupSizes.TryGetValue(groupId, out var s) ? s : new Vector2(CompactNodeWidth, CompactNodeHeight);
                var rect = new Rect2(topLeft, size);
                if (rect.HasPoint(graphPos))
                    return groupId;
            }

            return null;
        }

        private void StartAnimationDragToGraph(string animationId)
        {
            if (!_library.TryGetAnimation(animationId, out var anim) || anim is null)
                return;

            ForceDrag(
                AnimationGraphController.CreateAnimationDragPayload(anim.Id),
                CreateAnimationDragPreview(anim));
        }

        private string BuildHoverTooltip(string? groupId, string? animId)
        {
            if (animId is not null && _library.TryGetAnimation(animId, out var anim) && anim is not null)
            {
                var stance = $"{anim.EntryStance ?? "any"}->{anim.EffectiveExitStance ?? "any"}";
                var continuityLine = string.Empty;
                if (_sourceAnim is not null && !string.Equals(_sourceAnim.Id, anim.Id, StringComparison.Ordinal))
                {
                    var score = _continuityProvider?.ScoreTransition(_sourceAnim, anim);
                    if (score is not null && score.Rating != PoseContinuityRating.Unknown)
                        continuityLine = $"\nContinuity from '{_sourceAnim.EffectiveDisplayName}': {score.Summary}";
                }

                return $"{anim.EffectiveDisplayName} ({anim.Id})\nGroup: {anim.GroupId} | Stance: {stance}{continuityLine}\nDrag outside box to Flow Graph (or inside to arrange) | Double-click to spawn/chain";
            }

            if (groupId is null || !_graph.Groups.TryGetValue(groupId, out var anims))
            {
                return _groupsExpanded
                    ? Loc.T("map.legend_expanded")
                    : Loc.T("map.legend_collapsed");
            }

            var names = string.Join(", ", anims.Select(a => a.EffectiveDisplayName));
            var stances = string.Join(
                ", ",
                anims.Select(a => $"{a.EntryStance ?? "any"}->{a.EffectiveExitStance ?? "any"}").Distinct());
            return $"Group [{groupId}]\nAnimations ({anims.Count}): {names}\nStances: {stances}\nDrag to Scene Flow Graph or double-click to spawn";
        }

        public override void _Draw()
        {
            var size = Size;
            var palette = WorkspaceThemeManager.CurrentPalette;
            DrawRect(new Rect2(0, 0, size.X, size.Y), palette.CanvasBackground);

            // Subtle background grid
            var gridStep = 32f * _zoom;
            if (gridStep >= 14f)
            {
                var gridCol = palette.CanvasGridMinor;
                for (var x = ((_panOffset.X % gridStep) + gridStep) % gridStep; x < size.X; x += gridStep)
                    DrawLine(new Vector2(x, 0), new Vector2(x, size.Y), gridCol, 1f);
                for (var y = ((_panOffset.Y % gridStep) + gridStep) % gridStep; y < size.Y; y += gridStep)
                    DrawLine(new Vector2(0, y), new Vector2(size.X, y), gridCol, 1f);
            }

            var font = ThemeDB.FallbackFont;
            var sourceGroup = _sourceAnim?.GroupId;
            var directCompatibleGroups = new HashSet<string>(StringComparer.Ordinal);
            if (_sourceAnim is not null)
            {
                foreach (var outEdge in _graph.GetOutgoingEdges(_sourceAnim.Id))
                    directCompatibleGroups.Add(outEdge.TargetGroupId);
            }

            // 1. Draw Directed Group Edges
            foreach (var edge in _groupEdges)
            {
                if (!_groupPositions.TryGetValue(edge.SourceGroupId, out var srcPos) ||
                    !_groupPositions.TryGetValue(edge.TargetGroupId, out var dstPos))
                {
                    continue;
                }

                var srcSize = _groupSizes.TryGetValue(edge.SourceGroupId, out var ss) ? ss : new Vector2(CompactNodeWidth, CompactNodeHeight);
                var dstSize = _groupSizes.TryGetValue(edge.TargetGroupId, out var ds) ? ds : new Vector2(CompactNodeWidth, CompactNodeHeight);

                var isRouteEdge = _highlightedRouteEdges.Any(r =>
                    string.Equals(r.FromGroup, edge.SourceGroupId, StringComparison.Ordinal) &&
                    string.Equals(r.ToGroup, edge.TargetGroupId, StringComparison.Ordinal));

                var isDirectFromSelected = sourceGroup is not null &&
                                           string.Equals(edge.SourceGroupId, sourceGroup, StringComparison.Ordinal);

                var color = isRouteEdge
                    ? palette.MapEdgeRoute
                    : edge.HasStanceMismatchWarning
                        ? palette.MapEdgeWarning
                        : isDirectFromSelected
                            ? palette.MapEdgeDirect
                            : edge.HasParentGroupRule
                                ? palette.MapEdgeParent
                                : palette.MapEdgeDefault;

                var thickness = isRouteEdge ? 2.6f : (isDirectFromSelected ? 1.9f : 1.2f);
                DrawDirectedGroupArrow(srcPos, srcSize, dstPos, dstSize, color, thickness);
            }

            // 2. Draw Group Boxes (compact or expanded with top header + constrained animation sub-nodes)
            foreach (var (groupId, pos) in _groupPositions)
            {
                var groupSize = _groupSizes.TryGetValue(groupId, out var gs) ? gs : new Vector2(CompactNodeWidth, CompactNodeHeight);
                var screenRect = new Rect2(_panOffset + (pos * _zoom), groupSize * _zoom);

                var isSource = string.Equals(groupId, sourceGroup, StringComparison.Ordinal);
                var isBridgeHop = _bridgeGroupSet.Contains(groupId);
                var isActiveTarget = string.Equals(groupId, _activeTargetGroupId, StringComparison.Ordinal);
                var isDirectTarget = !isSource && directCompatibleGroups.Contains(groupId);
                var isFiltered = string.Equals(groupId, _selectedFilterGroupId, StringComparison.Ordinal);
                var isHovered = string.Equals(groupId, _hoveredGroupId, StringComparison.Ordinal);

                var isBridgeGroup = groupId.StartsWith("bridge", StringComparison.OrdinalIgnoreCase);
                var fill = isBridgeGroup
                    ? palette.MapGroupBridgeBg
                    : palette.MapGroupBg;

                if (isSource)
                    fill = palette.MapGroupSourceBg;
                else if (isBridgeHop)
                    fill = palette.MapGroupHopBg;
                else if (isActiveTarget)
                    fill = palette.MapGroupTargetBg;

                var border = isSource
                    ? palette.AccentHover
                    : isBridgeHop
                        ? palette.MapEdgeRoute
                        : isDirectTarget
                            ? palette.MapEdgeDirect
                            : isFiltered || isHovered
                                ? palette.TextPrimary
                                : palette.BorderStrong;

                var shortGroup = groupId.StartsWith("bridge.", StringComparison.OrdinalIgnoreCase)
                    ? groupId["bridge.".Length..]
                    : groupId;
                var anims = _graph.Groups[groupId];
                var onDarkFillColor = palette.IsHighContrast ? palette.TextPrimary : palette.TextOnAccent;
                var headerTextColor = (isSource || isBridgeHop || isActiveTarget || !palette.IsLight)
                    ? onDarkFillColor
                    : palette.TextPrimary;

                if (!_groupsExpanded)
                {
                    DrawRect(screenRect, fill);
                    DrawRect(screenRect, border, filled: false, width: (isSource || isBridgeHop || isFiltered) ? 2.2f : 1.2f);

                    if (font is not null && _zoom >= 0.55f)
                    {
                        var fontSize = Math.Max(10, (int)MathF.Round(12f * _zoom));
                        DrawString(
                            font,
                            new Vector2(screenRect.Position.X + (5f * _zoom), screenRect.Position.Y + (22f * _zoom)),
                            $"{shortGroup} ({anims.Count})",
                            HorizontalAlignment.Left,
                            screenRect.Size.X - (8f * _zoom),
                            fontSize,
                            headerTextColor);
                    }
                }
                else
                {
                    // Expanded container box: shaded body + distinct header strip at the top with group name & count
                    DrawRect(screenRect, palette.MapGroupBodyBg);

                    var headerScreenRect = new Rect2(
                        screenRect.Position,
                        new Vector2(screenRect.Size.X, GroupHeaderHeight * _zoom));
                    DrawRect(headerScreenRect, fill);
                    DrawLine(
                        new Vector2(headerScreenRect.Position.X, headerScreenRect.End.Y),
                        new Vector2(headerScreenRect.End.X, headerScreenRect.End.Y),
                        border,
                        1.0f);
                    DrawRect(screenRect, border, filled: false, width: (isSource || isBridgeHop || isFiltered) ? 2.2f : 1.4f);

                    if (font is not null && _zoom >= 0.45f)
                    {
                        var headerFontSize = Math.Max(10, (int)MathF.Round(12f * _zoom));
                        DrawString(
                            font,
                            new Vector2(headerScreenRect.Position.X + (6f * _zoom), headerScreenRect.Position.Y + (15f * _zoom)),
                            $"{shortGroup} ({anims.Count})",
                            HorizontalAlignment.Left,
                            headerScreenRect.Size.X - (10f * _zoom),
                            headerFontSize,
                            headerTextColor);
                    }

                    // Draw individual draggable animation sub-nodes inside the group container
                    for (var i = 0; i < anims.Count; i++)
                    {
                        var anim = anims[i];
                        if (!_animLocalOffsets.TryGetValue(anim.Id, out var localOffset))
                            continue;

                        var animScreenRect = new Rect2(
                            _panOffset + ((pos + localOffset) * _zoom),
                            new Vector2(AnimNodeWidth * _zoom, AnimNodeHeight * _zoom));

                        var isAnimSelectedSource = _sourceAnim is not null && string.Equals(_sourceAnim.Id, anim.Id, StringComparison.Ordinal);
                        var isAnimHovered = string.Equals(_hoveredAnimId, anim.Id, StringComparison.Ordinal);
                        var isAnimDragging = string.Equals(_draggingAnimId, anim.Id, StringComparison.Ordinal);

                        var subFill = isAnimDragging || isAnimSelectedSource
                            ? palette.MapSubNodeSelectedBg
                            : isAnimHovered
                                ? palette.MapSubNodeHoverBg
                                : palette.MapSubNodeBg;

                        var subBorder = isAnimDragging || isAnimSelectedSource
                            ? palette.AccentHover
                            : isAnimHovered
                                ? palette.BorderStrong
                                : palette.BorderSubtle;

                        var subTextCol = (isAnimDragging || isAnimSelectedSource)
                            ? (palette.IsHighContrast ? palette.TextPrimary : palette.TextOnAccent)
                            : palette.TextPrimary;

                        DrawRect(animScreenRect, subFill);
                        DrawRect(animScreenRect, subBorder, filled: false, width: (isAnimDragging || isAnimSelectedSource) ? 1.8f : 1.0f);

                        if (font is not null && _zoom >= 0.45f)
                        {
                            var subFontSize = Math.Max(9, (int)MathF.Round(11f * _zoom));
                            DrawString(
                                font,
                                new Vector2(animScreenRect.Position.X + (6f * _zoom), animScreenRect.Position.Y + (17f * _zoom)),
                                anim.EffectiveDisplayName,
                                HorizontalAlignment.Left,
                                animScreenRect.Size.X - (10f * _zoom),
                                subFontSize,
                                subTextCol);
                        }
                    }
                }
            }
        }

        private void DrawDirectedGroupArrow(
            Vector2 srcNodeTopLeft,
            Vector2 srcNodeSize,
            Vector2 dstNodeTopLeft,
            Vector2 dstNodeSize,
            Color color,
            float width)
        {
            var srcCenter = srcNodeTopLeft + (srcNodeSize * 0.5f);
            var dstCenter = dstNodeTopLeft + (dstNodeSize * 0.5f);

            // Offset bidirectional edges slightly perpendicular to their direction so both arrows stay legible!
            var dir = (dstCenter - srcCenter).Normalized();
            var perp = new Vector2(-dir.Y, dir.X) * 5.0f;

            var pStart = _panOffset + (ClipToRectBorder(srcCenter + perp, srcNodeTopLeft, srcNodeSize, dir) * _zoom);
            var pEnd = _panOffset + (ClipToRectBorder(dstCenter + perp, dstNodeTopLeft, dstNodeSize, -dir) * _zoom);

            DrawLine(pStart, pEnd, color, width);

            var screenDir = (pEnd - pStart).Normalized();
            if (screenDir.LengthSquared() > 0.1f)
            {
                var arrowLen = 7.5f * Mathf.Clamp(_zoom, 0.7f, 1.3f);
                var arrowWing = new Vector2(-screenDir.Y, screenDir.X) * (arrowLen * 0.52f);
                var basePt = pEnd - (screenDir * arrowLen);
                DrawColoredPolygon([pEnd, basePt + arrowWing, basePt - arrowWing], color);
            }
        }

        private static Vector2 ClipToRectBorder(Vector2 origin, Vector2 rectPos, Vector2 rectSize, Vector2 rayDir)
        {
            var half = rectSize * 0.5f;
            var center = rectPos + half;
            var tx = MathF.Abs(rayDir.X) > 1e-4f ? half.X / MathF.Abs(rayDir.X) : float.MaxValue;
            var ty = MathF.Abs(rayDir.Y) > 1e-4f ? half.Y / MathF.Abs(rayDir.Y) : float.MaxValue;
            var t = MathF.Min(tx, ty);
            return center + (rayDir * t) + (origin - center) * 0.35f;
        }
    }
}
