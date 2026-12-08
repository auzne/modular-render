using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

namespace ModularRender.App.UI;

/// <summary>
/// Edge dock region where retractable workspace tool panels can live.
/// </summary>
public enum DockZone
{
    Left,
    Right,
    Bottom
}

/// <summary>
/// Visibility and docking mode of a workspace tool panel.
/// </summary>
public enum DockPanelState
{
    /// <summary>Docked into the zone's split layout, resizing the central 3D viewport.</summary>
    Pinned,

    /// <summary>Collapsed to a slim clickable tab on its edge rail.</summary>
    Retracted,

    /// <summary>Expanded as a persistent resizable overlay drawer anchored to its edge until retracted or pinned.</summary>
    OpenFlyout
}

/// <summary>
/// Read-only snapshot of a registered dock panel for menus and layout inspection.
/// </summary>
public readonly record struct DockPanelInfo(
    string PanelId,
    string Title,
    string ShortTabLabel,
    DockZone Zone,
    DockPanelState State,
    bool WasPinned);

/// <summary>
/// Visual Studio–style retractable, pinnable, and movable docking shell surrounding a primary central
/// workspace control (the 3D Viewport). Supports Left, Right, and Bottom tool-window zones, remembered
/// pin state on reopen, persistent JSON layout storage, click-to-open persistent flyout drawers with
/// resizable edges, rail tab badge counters, drag-and-drop dock repositioning with visual edge drop
/// guides, and 1-click dock-side menus.
/// </summary>
public sealed partial class WorkspaceDockHost : Control
{
    private const string DragPayloadPrefix = "mr_dock_panel:";
    private const float MinFlyoutSideWidth = 220f;
    private const float MaxFlyoutSideWidth = 960f;
    private const float MinFlyoutBottomHeight = 160f;
    private const float MaxFlyoutBottomHeight = 680f;

    private static readonly JsonSerializerOptions LayoutJsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly List<DockEntry> _entries = [];
    private readonly Dictionary<string, DockEntry> _entriesById = new(StringComparer.Ordinal);

    private readonly PanelContainer _leftRailPanel;
    private readonly VBoxContainer _leftRailBox;
    private readonly PanelContainer _rightRailPanel;
    private readonly VBoxContainer _rightRailBox;
    private readonly PanelContainer _bottomRailPanel;
    private readonly HBoxContainer _bottomRailBox;

    private readonly Control _workspaceStage;
    private readonly VSplitContainer _mainVSplit;
    private readonly HSplitContainer _upperHSplit;
    private readonly HSplitContainer _centerRightHSplit;
    private readonly Control _leftDockHost;
    private readonly Control _centerSlot;
    private readonly Control _rightDockHost;
    private readonly Control _bottomDockHost;

    private readonly Control _flyoutLayer;
    private readonly FlyoutOverlayShell _leftFlyout;
    private readonly FlyoutOverlayShell _rightFlyout;
    private readonly FlyoutOverlayShell _bottomFlyout;

    private readonly Control _dropOverlayLayer;
    private readonly DockDropZoneOverlay _leftDropZone;
    private readonly DockDropZoneOverlay _rightDropZone;
    private readonly DockDropZoneOverlay _bottomDropZone;
    private readonly PopupMenu _railTabContextMenu;
    private string? _railContextPanelId;

    private const int RailMenuToggleVisible = 1;
    private const int RailMenuModePinned = 2;
    private const int RailMenuModeFlyout = 3;
    private const int RailMenuDockLeft = 10;
    private const int RailMenuDockRight = 11;
    private const int RailMenuDockBottom = 12;
    private const int RailMenuResetLayout = 20;

    private string? _layoutPersistencePath;
    private bool _suppressRebuild;
    private bool _suppressPersistence;
    private bool _isDraggingDockPanel;
    private string _lastLeftPinnedSig = string.Empty;
    private string _lastRightPinnedSig = string.Empty;
    private string _lastBottomPinnedSig = string.Empty;

    public WorkspaceDockHost(Control centerContent)
    {
        ArgumentNullException.ThrowIfNull(centerContent);

        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;
        ClipContents = true;

        var rootVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        rootVBox.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        rootVBox.AddThemeConstantOverride("separation", 0);
        AddChild(rootVBox);

        var mainHBox = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        mainHBox.AddThemeConstantOverride("separation", 0);
        rootVBox.AddChild(mainHBox);

        // 1. Left Edge Rail
        (_leftRailPanel, _leftRailBox) = CreateVerticalRail();
        mainHBox.AddChild(_leftRailPanel);

        // 2. Central Dock Stage (splits + flyout overlays + drag-and-drop edge guides)
        _workspaceStage = new Control
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            ClipContents = true
        };
        mainHBox.AddChild(_workspaceStage);

        _mainVSplit = new VSplitContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        _mainVSplit.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _mainVSplit.Dragged += _ => CaptureZoneDockedExtents(DockZone.Bottom);
        _workspaceStage.AddChild(_mainVSplit);

        _upperHSplit = new HSplitContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 1.95f
        };
        _upperHSplit.Dragged += _ => CaptureZoneDockedExtents(DockZone.Left);
        _mainVSplit.AddChild(_upperHSplit);

        _leftDockHost = CreateDockZoneHost(new Vector2(200f, 0f), stretchRatio: 0.45f);
        _upperHSplit.AddChild(_leftDockHost);

        _centerRightHSplit = new HSplitContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 1.55f
        };
        _centerRightHSplit.Dragged += _ => CaptureZoneDockedExtents(DockZone.Right);
        _upperHSplit.AddChild(_centerRightHSplit);

        _centerSlot = new Control
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 1.0f,
            ClipContents = true
        };
        centerContent.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        centerContent.SizeFlagsVertical = SizeFlags.ExpandFill;
        centerContent.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _centerSlot.AddChild(centerContent);
        _centerRightHSplit.AddChild(_centerSlot);

        _rightDockHost = CreateDockZoneHost(new Vector2(200f, 0f), stretchRatio: 1.05f);
        _centerRightHSplit.AddChild(_rightDockHost);

        _bottomDockHost = CreateDockZoneHost(new Vector2(0f, 160f), stretchRatio: 0.95f);
        _mainVSplit.AddChild(_bottomDockHost);

        // 3. Persistent Click-to-Open Flyout Layer
        _flyoutLayer = new Control
        {
            MouseFilter = MouseFilterEnum.Ignore,
            ClipContents = true
        };
        _flyoutLayer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _workspaceStage.AddChild(_flyoutLayer);

        _leftFlyout = new FlyoutOverlayShell(DockZone.Left, OnFlyoutResized);
        _rightFlyout = new FlyoutOverlayShell(DockZone.Right, OnFlyoutResized);
        _bottomFlyout = new FlyoutOverlayShell(DockZone.Bottom, OnFlyoutResized);
        _flyoutLayer.AddChild(_leftFlyout);
        _flyoutLayer.AddChild(_rightFlyout);
        _flyoutLayer.AddChild(_bottomFlyout);

        // 4. Visual Studio–style Drag-and-Drop Edge Guide Layer
        _dropOverlayLayer = new Control
        {
            Visible = false,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _dropOverlayLayer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _workspaceStage.AddChild(_dropOverlayLayer);

        _leftDropZone = new DockDropZoneOverlay(DockZone.Left, Loc.T("dock.dock_left", "Dock Left"), TryParseDragPanelId, OnPanelDroppedOnZone);
        _rightDropZone = new DockDropZoneOverlay(DockZone.Right, Loc.T("dock.dock_right", "Dock Right"), TryParseDragPanelId, OnPanelDroppedOnZone);
        _bottomDropZone = new DockDropZoneOverlay(DockZone.Bottom, Loc.T("dock.dock_bottom", "Dock Bottom"), TryParseDragPanelId, OnPanelDroppedOnZone);
        _dropOverlayLayer.AddChild(_leftDropZone);
        _dropOverlayLayer.AddChild(_rightDropZone);
        _dropOverlayLayer.AddChild(_bottomDropZone);

        // 5. Right Edge Rail
        (_rightRailPanel, _rightRailBox) = CreateVerticalRail();
        mainHBox.AddChild(_rightRailPanel);

        // 6. Bottom Edge Rail
        (_bottomRailPanel, _bottomRailBox) = CreateHorizontalRail();
        rootVBox.AddChild(_bottomRailPanel);

        // 7. Right-click Context Menu for Edge Rail Toggle Buttons
        _railTabContextMenu = new PopupMenu { Name = "DockRailTabContextMenu" };
        _railTabContextMenu.IdPressed += OnRailTabContextMenuIdPressed;
        AddChild(_railTabContextMenu);
    }

    public event Action? LayoutChanged;

    public IReadOnlyList<DockPanelInfo> Panels =>
        _entries.Select(e => new DockPanelInfo(e.PanelId, e.Title, e.ShortTabLabel, e.Zone, e.State, e.WasPinned)).ToArray();

    public override void _Ready()
    {
        if (GetViewport() is Godot.Viewport vp)
            vp.GuiFocusChanged += OnViewportFocusChanged;
    }

    public override void _Input(InputEvent @event)
    {
        if (@event is not InputEventMouseButton { Pressed: true } mb)
            return;

        if (mb.ButtonIndex is not (MouseButton.Left or MouseButton.Right or MouseButton.Middle))
            return;

        if (GetViewport()?.GuiIsDragging() == true)
            return;

        RetractOpenFlyoutsOutside(mb.GlobalPosition);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationDragEnd)
        {
            var wasDockDrag = _isDraggingDockPanel;
            HideDropGuides();
            if (!wasDockDrag && GetViewport() is Godot.Viewport vp)
                RetractOpenFlyoutsOutside(vp.GetMousePosition());
        }
    }

    public override void _ExitTree()
    {
        if (GetViewport() is Godot.Viewport vp)
            vp.GuiFocusChanged -= OnViewportFocusChanged;

        // Free any currently retracted (orphaned) panel frames so no Controls or RIDs leak on shutdown.
        foreach (var entry in _entries)
        {
            if (entry.Frame is not null &&
                GodotObject.IsInstanceValid(entry.Frame) &&
                entry.Frame.GetParent() is null)
            {
                entry.Frame.Free();
            }

            entry.Frame = null;
        }
    }

    /// <summary>
    /// Enables automatic JSON persistence of panel zones, pin preferences, and flyout sizes.
    /// </summary>
    public void EnableLayoutPersistence(string filePath)
    {
        _layoutPersistencePath = filePath;
        TryLoadPersistedLayout();
    }

    /// <summary>
    /// Registers a dockable/retractable tool panel into the workspace shell.
    /// </summary>
    public void RegisterPanel(
        string panelId,
        string title,
        string shortTabLabel,
        Control content,
        DockZone defaultZone,
        DockPanelState defaultState,
        float defaultFlyoutExtent = 340f)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(panelId);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(shortTabLabel);
        ArgumentNullException.ThrowIfNull(content);

        if (_entriesById.ContainsKey(panelId))
            throw new InvalidOperationException($"Dock panel '{panelId}' is already registered.");

        if (content.GetParent() is Node existingParent)
            existingParent.RemoveChild(content);

        // Non-pinned panels always start minimized (retracted to their edge rail).
        var initialState = defaultState == DockPanelState.Pinned
            ? DockPanelState.Pinned
            : DockPanelState.Retracted;

        var entry = new DockEntry(panelId, title, shortTabLabel, content, defaultZone, initialState, defaultFlyoutExtent);
        entry.Frame = new DockPanelFrame(
            entry,
            onPinToggled: () => TogglePinState(panelId),
            onRetractRequested: () => RetractPanel(panelId),
            onMoveRequested: zone => MovePanel(panelId, zone, ensureOpen: true),
            onDragStarted: ShowDropGuides);

        _entries.Add(entry);
        _entriesById[panelId] = entry;

        if (!_suppressRebuild)
            RebuildLayout(persist: false);
    }

    /// <summary>
    /// Updates an optional numeric badge shown on the panel's edge rail tab (e.g., error/unread count).
    /// </summary>
    public void SetPanelBadge(string panelId, int count, Color? accentColor = null)
    {
        if (!_entriesById.TryGetValue(panelId, out var entry))
            return;

        var clamped = Math.Max(0, count);
        if (entry.BadgeCount == clamped && entry.BadgeColor == accentColor)
            return;

        entry.BadgeCount = clamped;
        entry.BadgeColor = accentColor;

        switch (entry.Zone)
        {
            case DockZone.Left:
                RebuildRail(DockZone.Left, _leftRailPanel, _leftRailBox);
                break;
            case DockZone.Right:
                RebuildRail(DockZone.Right, _rightRailPanel, _rightRailBox);
                break;
            case DockZone.Bottom:
                RebuildRail(DockZone.Bottom, _bottomRailPanel, _bottomRailBox);
                break;
        }
    }

    /// <summary>
    /// Reopens a retracted panel using its remembered pin preference (Pinned vs. persistent Flyout),
    /// or retracts an open panel back to its edge rail.
    /// </summary>
    public void TogglePanel(string panelId)
    {
        if (!_entriesById.TryGetValue(panelId, out var entry))
            return;

        if (entry.State == DockPanelState.Retracted)
            SetPanelState(panelId, entry.WasPinned ? DockPanelState.Pinned : DockPanelState.OpenFlyout);
        else
            SetPanelState(panelId, DockPanelState.Retracted);
    }

    /// <summary>
    /// Ensures a panel is visible (opening it in its remembered Pinned/Flyout mode if retracted).
    /// </summary>
    public void RevealPanel(string panelId)
    {
        if (!_entriesById.TryGetValue(panelId, out var entry))
            return;

        if (entry.State == DockPanelState.Retracted)
            SetPanelState(panelId, entry.WasPinned ? DockPanelState.Pinned : DockPanelState.OpenFlyout);
    }

    public void SetPanelState(string panelId, DockPanelState targetState)
    {
        if (!_entriesById.TryGetValue(panelId, out var entry))
            return;

        if (targetState == DockPanelState.Pinned)
            entry.WasPinned = true;
        else if (targetState == DockPanelState.OpenFlyout)
            entry.WasPinned = false;

        if (targetState == DockPanelState.OpenFlyout)
        {
            // Keep at most one open flyout drawer per edge so drawers never stack on top of each other.
            foreach (var other in _entries)
            {
                if (other != entry && other.Zone == entry.Zone && other.State == DockPanelState.OpenFlyout)
                    other.State = DockPanelState.Retracted;
            }
        }

        entry.State = targetState;
        RebuildLayout(persist: true);
    }

    public void PinPanel(string panelId) => SetPanelState(panelId, DockPanelState.Pinned);

    public void RetractPanel(string panelId) => SetPanelState(panelId, DockPanelState.Retracted);

    /// <summary>
    /// Moves a panel to any dock zone (Left, Right, or Bottom).
    /// </summary>
    public void MovePanel(string panelId, DockZone targetZone, bool ensureOpen = false)
    {
        if (!_entriesById.TryGetValue(panelId, out var entry))
            return;

        entry.Zone = targetZone;

        if (ensureOpen && entry.State == DockPanelState.Retracted)
            entry.State = entry.WasPinned ? DockPanelState.Pinned : DockPanelState.OpenFlyout;

        if (entry.State == DockPanelState.OpenFlyout)
        {
            foreach (var other in _entries)
            {
                if (other != entry && other.Zone == targetZone && other.State == DockPanelState.OpenFlyout)
                    other.State = DockPanelState.Retracted;
            }
        }

        RebuildLayout(persist: true);
    }

    /// <summary>
    /// Retracts every panel to its edge rail (preserving each panel's remembered pin preference).
    /// </summary>
    public void RetractAll()
    {
        foreach (var entry in _entries)
            entry.State = DockPanelState.Retracted;
        RebuildLayout(persist: true);
    }

    /// <summary>
    /// Pins every registered panel into its assigned split zone.
    /// </summary>
    public void PinAll()
    {
        foreach (var entry in _entries)
        {
            entry.WasPinned = true;
            entry.State = DockPanelState.Pinned;
        }

        RebuildLayout(persist: true);
    }

    /// <summary>
    /// Restores every panel to its default zone, state, pin preference, and flyout extent.
    /// </summary>
    public void ResetDefaultLayout()
    {
        foreach (var entry in _entries)
        {
            entry.Zone = entry.DefaultZone;
            entry.State = entry.DefaultState;
            entry.WasPinned = entry.DefaultState == DockPanelState.Pinned;
            entry.FlyoutExtent = entry.DefaultFlyoutExtent;
            entry.DockedExtent = entry.DefaultFlyoutExtent;
        }

        _lastLeftPinnedSig = string.Empty;
        _lastRightPinnedSig = string.Empty;
        _lastBottomPinnedSig = string.Empty;
        RebuildLayout(persist: true);
    }

    /// <summary>
    /// Rebuilds split hosts, flyout drawers, and edge rails after batch registrations or state changes.
    /// </summary>
    public void ApplyBatch(Action batchAction)
    {
        ArgumentNullException.ThrowIfNull(batchAction);
        _suppressRebuild = true;
        try
        {
            batchAction();
        }
        finally
        {
            _suppressRebuild = false;
            RebuildLayout(persist: false);
        }
    }

    private void TogglePinState(string panelId)
    {
        if (!_entriesById.TryGetValue(panelId, out var entry))
            return;

        var next = entry.State == DockPanelState.Pinned
            ? DockPanelState.OpenFlyout
            : DockPanelState.Pinned;
        SetPanelState(panelId, next);
    }

    private void RebuildLayout(bool persist)
    {
        // Capture live docked sizes before detaching frames so hiding one panel shrinks the zone
        // back to the remaining panel(s)' actual extents rather than leaving dead stretched space.
        CaptureZoneDockedExtents(DockZone.Left);
        CaptureZoneDockedExtents(DockZone.Right);
        CaptureZoneDockedExtents(DockZone.Bottom);

        // 1. Safely detach all panel frames before reconstructing containers so panel controls keep full state.
        foreach (var entry in _entries)
        {
            if (entry.Frame?.GetParent() is Node parent)
                parent.RemoveChild(entry.Frame);
        }

        ClearChildren(_leftDockHost);
        ClearChildren(_rightDockHost);
        ClearChildren(_bottomDockHost);
        _leftFlyout.ClearContent();
        _rightFlyout.ClearContent();
        _bottomFlyout.ClearContent();

        // 2. Populate pinned split zones (Left & Right both stack horizontally side-by-side; Bottom stacks vertically).
        var leftPinned = PopulatePinnedZone(DockZone.Left, _leftDockHost, horizontalSplits: true);
        var rightPinned = PopulatePinnedZone(DockZone.Right, _rightDockHost, horizontalSplits: true);
        var bottomPinned = PopulatePinnedZone(DockZone.Bottom, _bottomDockHost, horizontalSplits: false);

        // 2b. Recompute outer split ratios & reset SplitOffset whenever a zone's pinned panel set changes
        // so removing a horizontally/vertically docked window shrinks the zone back cleanly.
        ReconcileOuterZoneSizes(leftPinned, rightPinned, bottomPinned);

        // 3. Populate persistent open flyout overlays (at most one per edge).
        PopulateFlyoutZone(DockZone.Left, _leftFlyout);
        PopulateFlyoutZone(DockZone.Right, _rightFlyout);
        PopulateFlyoutZone(DockZone.Bottom, _bottomFlyout);

        // 4. Refresh panel headers and edge rails.
        foreach (var entry in _entries)
            entry.Frame?.RefreshHeader();

        RebuildRail(DockZone.Left, _leftRailPanel, _leftRailBox);
        RebuildRail(DockZone.Right, _rightRailPanel, _rightRailBox);
        RebuildRail(DockZone.Bottom, _bottomRailPanel, _bottomRailBox);

        if (persist && !_suppressPersistence)
            TrySavePersistedLayout();

        LayoutChanged?.Invoke();
    }

    private List<DockEntry> PopulatePinnedZone(DockZone zone, Control zoneHost, bool horizontalSplits)
    {
        var pinned = _entries.Where(e => e.Zone == zone && e.State == DockPanelState.Pinned).ToList();
        zoneHost.Visible = pinned.Count > 0;
        if (pinned.Count == 0)
            return pinned;

        if (pinned.Count == 1)
        {
            var singleFrame = pinned[0].Frame!;
            singleFrame.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            singleFrame.SizeFlagsVertical = SizeFlags.ExpandFill;
            singleFrame.SizeFlagsStretchRatio = 1.0f;
            singleFrame.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            zoneHost.AddChild(singleFrame);
            return pinned;
        }

        // Chain SplitContainers so any number of pinned panels in a zone can be resized freely
        // while preserving each panel's preferred docked extent proportionally.
        var tailExtent = MathF.Max(140f, pinned[^1].DockedExtent);
        Control currentTree = pinned[^1].Frame!;
        currentTree.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        currentTree.SizeFlagsVertical = SizeFlags.ExpandFill;
        currentTree.SizeFlagsStretchRatio = tailExtent;
        var accumulatedExtent = tailExtent;

        for (var i = pinned.Count - 2; i >= 0; i--)
        {
            SplitContainer split = horizontalSplits
                ? new HSplitContainer()
                : new VSplitContainer();
            split.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            split.SizeFlagsVertical = SizeFlags.ExpandFill;
            var capturedZone = zone;
            split.Dragged += _ => CaptureZoneDockedExtents(capturedZone);

            var panelExtent = MathF.Max(140f, pinned[i].DockedExtent);
            var firstFrame = pinned[i].Frame!;
            firstFrame.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            firstFrame.SizeFlagsVertical = SizeFlags.ExpandFill;
            firstFrame.SizeFlagsStretchRatio = panelExtent;

            currentTree.SizeFlagsStretchRatio = accumulatedExtent;

            split.AddChild(firstFrame);
            split.AddChild(currentTree);
            currentTree = split;
            accumulatedExtent += panelExtent;
        }

        currentTree.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        zoneHost.AddChild(currentTree);
        return pinned;
    }

    private void CaptureZoneDockedExtents(DockZone zone)
    {
        var host = zone switch
        {
            DockZone.Left => _leftDockHost,
            DockZone.Right => _rightDockHost,
            _ => _bottomDockHost
        };
        if (!host.Visible)
            return;

        var isHorizontal = zone is DockZone.Left or DockZone.Right;
        var minExtent = isHorizontal ? MinFlyoutSideWidth : MinFlyoutBottomHeight;
        var maxExtent = isHorizontal ? MaxFlyoutSideWidth : MaxFlyoutBottomHeight;

        foreach (var entry in _entries)
        {
            if (entry.Frame is null || !entry.Frame.IsVisibleInTree() || !IsDescendantOrSelf(host, entry.Frame))
                continue;

            var measured = isHorizontal ? entry.Frame.Size.X : entry.Frame.Size.Y;
            if (measured >= 60f)
                entry.DockedExtent = Mathf.Clamp(measured, minExtent, maxExtent);
        }
    }

    private void ReconcileOuterZoneSizes(
        List<DockEntry> leftPinned,
        List<DockEntry> rightPinned,
        List<DockEntry> bottomPinned)
    {
        var leftSig = BuildPinnedSignature(leftPinned);
        var rightSig = BuildPinnedSignature(rightPinned);
        var bottomSig = BuildPinnedSignature(bottomPinned);

        var leftChanged = !string.Equals(leftSig, _lastLeftPinnedSig, StringComparison.Ordinal);
        var rightChanged = !string.Equals(rightSig, _lastRightPinnedSig, StringComparison.Ordinal);
        var bottomChanged = !string.Equals(bottomSig, _lastBottomPinnedSig, StringComparison.Ordinal);

        _lastLeftPinnedSig = leftSig;
        _lastRightPinnedSig = rightSig;
        _lastBottomPinnedSig = bottomSig;

        if (!leftChanged && !rightChanged && !bottomChanged)
            return;

        var stageWidth = _workspaceStage.Size.X >= 320f ? _workspaceStage.Size.X : 1540f;
        var stageHeight = _workspaceStage.Size.Y >= 240f ? _workspaceStage.Size.Y : 820f;
        const float minCenterWidth = 280f;
        const float minUpperHeight = 260f;
        const float splitSep = 12f;

        var leftDesired = SumPinnedExtents(leftPinned, splitSep);
        var rightDesired = SumPinnedExtents(rightPinned, splitSep);
        var maxCombinedSide = MathF.Max(220f, stageWidth - minCenterWidth - (leftPinned.Count > 0 ? splitSep : 0f) - (rightPinned.Count > 0 ? splitSep : 0f));

        if (leftDesired + rightDesired > maxCombinedSide && leftDesired + rightDesired > 1e-3f)
        {
            var scale = maxCombinedSide / (leftDesired + rightDesired);
            leftDesired *= scale;
            rightDesired *= scale;
        }

        if (leftChanged || rightChanged)
        {
            if (leftPinned.Count == 0)
            {
                _upperHSplit.SplitOffsets = [0];
            }
            else if (leftChanged)
            {
                var rightSideTotal = MathF.Max(minCenterWidth, stageWidth - leftDesired);
                _leftDockHost.SizeFlagsStretchRatio = MathF.Max(180f, leftDesired);
                _centerRightHSplit.SizeFlagsStretchRatio = rightSideTotal;
                _upperHSplit.SplitOffsets = [0];
            }

            if (rightPinned.Count == 0)
            {
                _centerRightHSplit.SplitOffsets = [0];
            }
            else if (rightChanged || leftChanged)
            {
                var availCenterRight = MathF.Max(minCenterWidth + 180f, stageWidth - (leftPinned.Count > 0 ? leftDesired + splitSep : 0f));
                var clampedRight = MathF.Min(rightDesired, MathF.Max(200f, availCenterRight - minCenterWidth));
                _rightDockHost.SizeFlagsStretchRatio = MathF.Max(180f, clampedRight);
                _centerSlot.SizeFlagsStretchRatio = MathF.Max(minCenterWidth, availCenterRight - clampedRight);
                _centerRightHSplit.SplitOffsets = [0];
            }
        }

        if (bottomChanged)
        {
            if (bottomPinned.Count == 0)
            {
                _mainVSplit.SplitOffsets = [0];
            }
            else
            {
                var bottomDesired = SumPinnedExtents(bottomPinned, splitSep);
                var maxBottom = MathF.Max(180f, stageHeight - minUpperHeight - splitSep);
                var clampedBottom = MathF.Min(bottomDesired, maxBottom);
                _bottomDockHost.SizeFlagsStretchRatio = MathF.Max(160f, clampedBottom);
                _upperHSplit.SizeFlagsStretchRatio = MathF.Max(minUpperHeight, stageHeight - clampedBottom);
                _mainVSplit.SplitOffsets = [0];
            }
        }
    }

    private static string BuildPinnedSignature(List<DockEntry> pinned)
    {
        if (pinned.Count == 0)
            return string.Empty;

        return string.Join("|", pinned.Select(e => e.PanelId));
    }

    private static float SumPinnedExtents(List<DockEntry> pinned, float separator)
    {
        if (pinned.Count == 0)
            return 0f;

        var total = 0f;
        for (var i = 0; i < pinned.Count; i++)
            total += MathF.Max(160f, pinned[i].DockedExtent);

        return total + ((pinned.Count - 1) * separator);
    }

    private void PopulateFlyoutZone(DockZone zone, FlyoutOverlayShell shell)
    {
        var active = _entries.FirstOrDefault(e => e.Zone == zone && e.State == DockPanelState.OpenFlyout);
        if (active?.Frame is null)
        {
            shell.HideFlyout();
            return;
        }

        shell.ShowFlyout(active.PanelId, active.Frame, active.FlyoutExtent);
    }

    private void RebuildRail(DockZone zone, PanelContainer railPanel, BoxContainer railBox)
    {
        ClearChildren(railBox);

        var zoneEntries = _entries.Where(e => e.Zone == zone).ToList();
        railPanel.Visible = zoneEntries.Count > 0;
        if (zoneEntries.Count == 0)
            return;

        foreach (var entry in zoneEntries)
        {
            var tab = new DockRailTab(
                entry,
                zone,
                onClicked: () => TogglePanel(entry.PanelId),
                onRightClicked: () => ShowRailTabContextMenu(entry.PanelId),
                onDragStarted: ShowDropGuides);
            railBox.AddChild(tab);
        }
    }

    private void ShowRailTabContextMenu(string panelId)
    {
        if (!_entriesById.TryGetValue(panelId, out var entry))
            return;

        _railContextPanelId = panelId;
        _railTabContextMenu.Clear();

        var isOpen = entry.State != DockPanelState.Retracted;
        _railTabContextMenu.AddItem(
            isOpen
                ? Loc.FormatFallback("dock.context_hide", "Hide '{0}'", entry.Title)
                : Loc.FormatFallback("dock.context_show", "Show '{0}'", entry.Title),
            RailMenuToggleVisible);

        _railTabContextMenu.AddSeparator();

        var prefersPinned = entry.State == DockPanelState.Pinned ||
                            (entry.State == DockPanelState.Retracted && entry.WasPinned);
        _railTabContextMenu.AddRadioCheckItem(Loc.T("dock.context_mode_pinned", "Pin to Dock"), RailMenuModePinned);
        _railTabContextMenu.SetItemChecked(_railTabContextMenu.GetItemIndex(RailMenuModePinned), prefersPinned);

        _railTabContextMenu.AddRadioCheckItem(Loc.T("dock.context_mode_flyout", "Float (Overlay Drawer)"), RailMenuModeFlyout);
        _railTabContextMenu.SetItemChecked(_railTabContextMenu.GetItemIndex(RailMenuModeFlyout), !prefersPinned);

        _railTabContextMenu.AddSeparator();

        _railTabContextMenu.AddRadioCheckItem(Loc.T("dock.dock_left", "Dock Left"), RailMenuDockLeft);
        _railTabContextMenu.SetItemChecked(_railTabContextMenu.GetItemIndex(RailMenuDockLeft), entry.Zone == DockZone.Left);

        _railTabContextMenu.AddRadioCheckItem(Loc.T("dock.dock_right", "Dock Right"), RailMenuDockRight);
        _railTabContextMenu.SetItemChecked(_railTabContextMenu.GetItemIndex(RailMenuDockRight), entry.Zone == DockZone.Right);

        _railTabContextMenu.AddRadioCheckItem(Loc.T("dock.dock_bottom", "Dock Bottom"), RailMenuDockBottom);
        _railTabContextMenu.SetItemChecked(_railTabContextMenu.GetItemIndex(RailMenuDockBottom), entry.Zone == DockZone.Bottom);

        _railTabContextMenu.AddSeparator();
        _railTabContextMenu.AddItem(Loc.T("dock.reset_layout", "Reset Default Layout"), RailMenuResetLayout);

        WorkspaceContextMenuHelper.ShowAtCursor(_railTabContextMenu, this);
    }

    private void OnRailTabContextMenuIdPressed(long id)
    {
        if (_railContextPanelId is not string panelId || !_entriesById.TryGetValue(panelId, out var entry))
            return;

        switch ((int)id)
        {
            case RailMenuToggleVisible:
                TogglePanel(panelId);
                break;

            case RailMenuModePinned:
                if (entry.State == DockPanelState.Retracted)
                {
                    entry.WasPinned = true;
                    RebuildLayout(persist: true);
                }
                else
                {
                    SetPanelState(panelId, DockPanelState.Pinned);
                }
                break;

            case RailMenuModeFlyout:
                if (entry.State == DockPanelState.Retracted)
                {
                    entry.WasPinned = false;
                    RebuildLayout(persist: true);
                }
                else
                {
                    SetPanelState(panelId, DockPanelState.OpenFlyout);
                }
                break;

            case RailMenuDockLeft:
                MovePanel(panelId, DockZone.Left, ensureOpen: entry.State != DockPanelState.Retracted);
                break;

            case RailMenuDockRight:
                MovePanel(panelId, DockZone.Right, ensureOpen: entry.State != DockPanelState.Retracted);
                break;

            case RailMenuDockBottom:
                MovePanel(panelId, DockZone.Bottom, ensureOpen: entry.State != DockPanelState.Retracted);
                break;

            case RailMenuResetLayout:
                ResetDefaultLayout();
                break;
        }
    }

    private void OnFlyoutResized(string panelId, float newExtent)
    {
        if (!_entriesById.TryGetValue(panelId, out var entry))
            return;

        entry.FlyoutExtent = entry.Zone == DockZone.Bottom
            ? Mathf.Clamp(newExtent, MinFlyoutBottomHeight, MaxFlyoutBottomHeight)
            : Mathf.Clamp(newExtent, MinFlyoutSideWidth, MaxFlyoutSideWidth);

        if (!_suppressPersistence)
            TrySavePersistedLayout();
    }

    private void TryLoadPersistedLayout()
    {
        if (string.IsNullOrWhiteSpace(_layoutPersistencePath) || !File.Exists(_layoutPersistencePath))
            return;

        try
        {
            var json = File.ReadAllText(_layoutPersistencePath);
            var snapshot = JsonSerializer.Deserialize<PersistedDockLayout>(json, LayoutJsonOptions);
            if (snapshot?.Panels is null || snapshot.Panels.Count == 0)
                return;

            _suppressPersistence = true;
            try
            {
                foreach (var saved in snapshot.Panels)
                {
                    if (!_entriesById.TryGetValue(saved.PanelId, out var entry))
                        continue;

                    entry.Zone = saved.Zone;
                    // Non-pinned windows always start minimized (retracted) instead of opening as flyouts on startup.
                    entry.State = saved.State == DockPanelState.Pinned
                        ? DockPanelState.Pinned
                        : DockPanelState.Retracted;
                    entry.WasPinned = saved.WasPinned;
                    entry.FlyoutExtent = saved.Zone == DockZone.Bottom
                        ? Mathf.Clamp(saved.FlyoutExtent, MinFlyoutBottomHeight, MaxFlyoutBottomHeight)
                        : Mathf.Clamp(saved.FlyoutExtent, MinFlyoutSideWidth, MaxFlyoutSideWidth);
                    var rawDocked = saved.DockedExtent ?? entry.FlyoutExtent;
                    entry.DockedExtent = saved.Zone == DockZone.Bottom
                        ? Mathf.Clamp(rawDocked, MinFlyoutBottomHeight, MaxFlyoutBottomHeight)
                        : Mathf.Clamp(rawDocked, MinFlyoutSideWidth, MaxFlyoutSideWidth);
                }

                // Ensure at most one flyout per edge even if a hand-edited JSON had duplicates.
                foreach (var zone in Enum.GetValues<DockZone>())
                {
                    var foundFlyout = false;
                    foreach (var entry in _entries.Where(e => e.Zone == zone && e.State == DockPanelState.OpenFlyout))
                    {
                        if (foundFlyout)
                            entry.State = DockPanelState.Retracted;
                        foundFlyout = true;
                    }
                }

                _lastLeftPinnedSig = string.Empty;
                _lastRightPinnedSig = string.Empty;
                _lastBottomPinnedSig = string.Empty;
                RebuildLayout(persist: false);
            }
            finally
            {
                _suppressPersistence = false;
            }
        }
        catch (Exception)
        {
            // Ignore malformed or unreadable layout files and keep default layout.
        }
    }

    private void TrySavePersistedLayout()
    {
        if (string.IsNullOrWhiteSpace(_layoutPersistencePath))
            return;

        if (string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            var dir = Path.GetDirectoryName(_layoutPersistencePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var payload = new PersistedDockLayout
            {
                Version = 1,
                Panels = _entries.Select(e => new PersistedDockPanel
                {
                    PanelId = e.PanelId,
                    Zone = e.Zone,
                    State = e.State,
                    WasPinned = e.WasPinned,
                    FlyoutExtent = e.FlyoutExtent,
                    DockedExtent = e.DockedExtent
                }).ToList()
            };

            File.WriteAllText(_layoutPersistencePath, JsonSerializer.Serialize(payload, LayoutJsonOptions));
        }
        catch (Exception)
        {
            // Ignore write failures in read-only sandboxes.
        }
    }

    private void OnViewportFocusChanged(Control? newFocusOwner)
    {
        if (newFocusOwner is null || !IsInsideTree() || GetViewport()?.GuiIsDragging() == true)
            return;

        var changed = false;
        foreach (var entry in _entries)
        {
            if (entry.State != DockPanelState.OpenFlyout)
                continue;

            var shell = GetFlyoutShell(entry.Zone);
            var rail = GetRailPanel(entry.Zone);
            if (IsDescendantOrSelf(shell, newFocusOwner) || IsDescendantOrSelf(rail, newFocusOwner))
                continue;

            if (HasOpenPopupWindow(shell))
                continue;

            entry.State = DockPanelState.Retracted;
            changed = true;
        }

        if (changed)
            RebuildLayout(persist: true);
    }

    private void RetractOpenFlyoutsOutside(Vector2 globalPos)
    {
        if (_railTabContextMenu.Visible)
            return;

        var hasOpenFlyout = false;
        foreach (var entry in _entries)
        {
            if (entry.State == DockPanelState.OpenFlyout)
            {
                hasOpenFlyout = true;
                break;
            }
        }

        if (!hasOpenFlyout)
            return;

        var changed = false;
        foreach (var entry in _entries)
        {
            if (entry.State != DockPanelState.OpenFlyout)
                continue;

            var shell = GetFlyoutShell(entry.Zone);
            if (shell.Visible && shell.GetGlobalRect().HasPoint(globalPos))
                continue;

            var rail = GetRailPanel(entry.Zone);
            if (rail.Visible && rail.GetGlobalRect().HasPoint(globalPos))
                continue;

            if (HasOpenPopupWindow(shell))
                continue;

            entry.State = DockPanelState.Retracted;
            changed = true;
        }

        if (changed)
            RebuildLayout(persist: true);
    }

    private FlyoutOverlayShell GetFlyoutShell(DockZone zone) => zone switch
    {
        DockZone.Left => _leftFlyout,
        DockZone.Right => _rightFlyout,
        _ => _bottomFlyout
    };

    private PanelContainer GetRailPanel(DockZone zone) => zone switch
    {
        DockZone.Left => _leftRailPanel,
        DockZone.Right => _rightRailPanel,
        _ => _bottomRailPanel
    };

    private static bool IsDescendantOrSelf(Node ancestor, Node? node)
    {
        for (var cur = node; cur is not null; cur = cur.GetParent())
        {
            if (ReferenceEquals(cur, ancestor))
                return true;
        }

        return false;
    }

    private static bool HasOpenPopupWindow(Node root)
    {
        foreach (var child in root.GetChildren())
        {
            if (child is Window { Visible: true })
                return true;
            if (HasOpenPopupWindow(child))
                return true;
        }

        return false;
    }

    private void ShowDropGuides()
    {
        _isDraggingDockPanel = true;
        _dropOverlayLayer.Visible = true;
        _leftDropZone.ResetHoverVisual();
        _rightDropZone.ResetHoverVisual();
        _bottomDropZone.ResetHoverVisual();
    }

    private void HideDropGuides()
    {
        _isDraggingDockPanel = false;
        _dropOverlayLayer.Visible = false;
    }

    private void OnPanelDroppedOnZone(string panelId, DockZone targetZone)
    {
        HideDropGuides();
        MovePanel(panelId, targetZone, ensureOpen: true);
    }

    private static string? TryParseDragPanelId(Variant data)
    {
        if (data.VariantType != Variant.Type.String)
            return null;

        var raw = data.AsString();
        return raw.StartsWith(DragPayloadPrefix, StringComparison.Ordinal)
            ? raw[DragPayloadPrefix.Length..]
            : null;
    }

    private static Control CreateDockZoneHost(Vector2 minSize, float stretchRatio) => new()
    {
        CustomMinimumSize = minSize,
        SizeFlagsHorizontal = SizeFlags.ExpandFill,
        SizeFlagsVertical = SizeFlags.ExpandFill,
        SizeFlagsStretchRatio = stretchRatio,
        ClipContents = true,
        Visible = false
    };

    private static (PanelContainer Panel, VBoxContainer Box) CreateVerticalRail()
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        var panel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(28f, 0f),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            Visible = false
        };
        panel.AddThemeStyleboxOverride("panel", CreateFlatStyle(palette.SurfaceRail, borderWidth: 1, palette.BorderSubtle));

        var box = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        box.AddThemeConstantOverride("separation", 4);
        panel.AddChild(box);
        return (panel, box);
    }

    private static (PanelContainer Panel, HBoxContainer Box) CreateHorizontalRail()
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        var panel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(0f, 28f),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        panel.AddThemeStyleboxOverride("panel", CreateFlatStyle(palette.SurfaceRail, borderWidth: 1, palette.BorderSubtle));

        var box = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        box.AddThemeConstantOverride("separation", 4);
        panel.AddChild(box);
        return (panel, box);
    }

    private static StyleBoxFlat CreateFlatStyle(Color bg, int borderWidth, Color borderColor, int cornerRadius = 0) => new()
    {
        BgColor = bg,
        BorderColor = borderColor,
        BorderWidthLeft = borderWidth,
        BorderWidthRight = borderWidth,
        BorderWidthTop = borderWidth,
        BorderWidthBottom = borderWidth,
        CornerRadiusTopLeft = cornerRadius,
        CornerRadiusTopRight = cornerRadius,
        CornerRadiusBottomLeft = cornerRadius,
        CornerRadiusBottomRight = cornerRadius,
        ContentMarginLeft = 2,
        ContentMarginRight = 2,
        ContentMarginTop = 2,
        ContentMarginBottom = 2
    };

    private static void ClearChildren(Node parent)
    {
        foreach (var child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }

    private sealed class PersistedDockLayout
    {
        public int Version { get; set; } = 1;
        public List<PersistedDockPanel> Panels { get; set; } = [];
    }

    private sealed class PersistedDockPanel
    {
        public string PanelId { get; set; } = string.Empty;
        public DockZone Zone { get; set; }
        public DockPanelState State { get; set; }
        public bool WasPinned { get; set; }
        public float FlyoutExtent { get; set; } = 340f;
        public float? DockedExtent { get; set; }
    }

    private sealed class DockEntry
    {
        public DockEntry(
            string panelId,
            string title,
            string shortTabLabel,
            Control content,
            DockZone defaultZone,
            DockPanelState defaultState,
            float defaultFlyoutExtent)
        {
            PanelId = panelId;
            Title = title;
            ShortTabLabel = shortTabLabel;
            Content = content;
            DefaultZone = defaultZone;
            DefaultState = defaultState;
            DefaultFlyoutExtent = defaultFlyoutExtent;
            Zone = defaultZone;
            State = defaultState;
            WasPinned = defaultState == DockPanelState.Pinned;
            FlyoutExtent = defaultFlyoutExtent;
            DockedExtent = defaultFlyoutExtent;
        }

        public string PanelId { get; }
        public string Title { get; }
        public string ShortTabLabel { get; }
        public Control Content { get; }
        public DockZone DefaultZone { get; }
        public DockPanelState DefaultState { get; }
        public float DefaultFlyoutExtent { get; }

        public DockZone Zone { get; set; }
        public DockPanelState State { get; set; }
        public bool WasPinned { get; set; }
        public float FlyoutExtent { get; set; }
        public float DockedExtent { get; set; }
        public int BadgeCount { get; set; }
        public Color? BadgeColor { get; set; }
        public DockPanelFrame? Frame { get; set; }

        public string EffectiveTabLabel => BadgeCount > 0 ? $"{ShortTabLabel} ({BadgeCount})" : ShortTabLabel;
    }

    private sealed partial class DockPanelFrame : PanelContainer
    {
        private readonly DockEntry _entry;
        private readonly Button _pinButton;
        private readonly MenuButton _dockMenuButton;

        public DockPanelFrame(
            DockEntry entry,
            Action onPinToggled,
            Action onRetractRequested,
            Action<DockZone> onMoveRequested,
            Action onDragStarted)
        {
            _entry = entry;

            SizeFlagsHorizontal = SizeFlags.ExpandFill;
            SizeFlagsVertical = SizeFlags.ExpandFill;
            ClipContents = true;

            var outerVBox = new VBoxContainer
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ExpandFill
            };
            outerVBox.AddThemeConstantOverride("separation", 0);
            AddChild(outerVBox);

            var palette = WorkspaceThemeManager.CurrentPalette;
            var headerPanel = new PanelContainer
            {
                CustomMinimumSize = new Vector2(0f, 26f),
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };
            headerPanel.AddThemeStyleboxOverride("panel", CreateFlatStyle(palette.SurfaceHeader, borderWidth: 1, palette.BorderStrong));
            outerVBox.AddChild(headerPanel);

            var headerRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            headerRow.AddThemeConstantOverride("separation", 4);
            headerPanel.AddChild(headerRow);

            var dragHandle = new DockDragTitleHandle(entry, onDragStarted);
            headerRow.AddChild(dragHandle);

            _dockMenuButton = new MenuButton
            {
                Text = Loc.T("dock.dock_menu", "Dock"),
                Flat = true,
                TooltipText = Loc.T("dock.dock_menu_tooltip", "Move panel to Left, Right, or Bottom dock (or drag the title bar)")
            };
            var popup = _dockMenuButton.GetPopup();
            popup.AddRadioCheckItem(Loc.T("dock.dock_left", "Dock Left"), (int)DockZone.Left);
            popup.AddRadioCheckItem(Loc.T("dock.dock_right", "Dock Right"), (int)DockZone.Right);
            popup.AddRadioCheckItem(Loc.T("dock.dock_bottom", "Dock Bottom"), (int)DockZone.Bottom);
            popup.IdPressed += id => onMoveRequested((DockZone)id);
            headerRow.AddChild(_dockMenuButton);

            _pinButton = new Button
            {
                Flat = true,
                Text = Loc.T("dock.float", "Float")
            };
            _pinButton.Pressed += onPinToggled;
            headerRow.AddChild(_pinButton);

            var retractButton = new Button
            {
                Flat = true,
                Text = Loc.T("dock.retract", "_"),
                TooltipText = Loc.T("dock.retract_tooltip", "Retract panel to its edge rail")
            };
            retractButton.Pressed += onRetractRequested;
            headerRow.AddChild(retractButton);

            entry.Content.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            entry.Content.SizeFlagsVertical = SizeFlags.ExpandFill;
            outerVBox.AddChild(entry.Content);

            RefreshHeader();
        }

        public void RefreshHeader()
        {
            var isPinned = _entry.State == DockPanelState.Pinned;
            _pinButton.Text = isPinned ? Loc.T("dock.float", "Float") : Loc.T("dock.pin", "Pin");
            _pinButton.TooltipText = isPinned
                ? Loc.T("dock.float_tooltip", "Switch to persistent overlay drawer (unpins from workspace split)")
                : Loc.T("dock.pin_tooltip", "Pin drawer into the workspace split layout");

            var popup = _dockMenuButton.GetPopup();
            for (var i = 0; i < popup.ItemCount; i++)
                popup.SetItemChecked(i, popup.GetItemId(i) == (int)_entry.Zone);
        }
    }

    private sealed partial class DockDragTitleHandle : Control
    {
        private readonly DockEntry _entry;
        private readonly Action _onDragStarted;
        private bool _hovered;

        public DockDragTitleHandle(DockEntry entry, Action onDragStarted)
        {
            _entry = entry;
            _onDragStarted = onDragStarted;

            SizeFlagsHorizontal = SizeFlags.ExpandFill;
            SizeFlagsVertical = SizeFlags.ExpandFill;
            CustomMinimumSize = new Vector2(80f, 22f);
            MouseDefaultCursorShape = CursorShape.Move;
            TooltipText = Loc.FormatFallback("dock.drag_title_tooltip", "{0} — drag to Left, Right, or Bottom edge to move panel", entry.Title);

            MouseEntered += () =>
            {
                _hovered = true;
                QueueRedraw();
            };
            MouseExited += () =>
            {
                _hovered = false;
                QueueRedraw();
            };
        }

        public override Variant _GetDragData(Vector2 atPosition)
        {
            _onDragStarted();

            var palette = WorkspaceThemeManager.CurrentPalette;
            var preview = new PanelContainer();
            preview.AddThemeStyleboxOverride(
                "panel",
                CreateFlatStyle(palette.ButtonPressed, borderWidth: 1, palette.AccentHover, cornerRadius: 4));
            preview.AddChild(new Label
            {
                Text = Loc.FormatFallback("dock.drag_preview", "  Move: {0}  ", _entry.Title),
                Modulate = palette.TextPrimary
            });
            SetDragPreview(preview);

            return $"{DragPayloadPrefix}{_entry.PanelId}";
        }

        public override void _Draw()
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            var font = GetThemeDefaultFont();
            var fontSize = Math.Max(11, GetThemeDefaultFontSize() - 1);
            var h = Size.Y;

            if (_hovered)
                DrawRect(new Rect2(Vector2.Zero, Size), palette.AccentSoft, filled: true);

            var gripColor = _hovered ? palette.AccentHover : palette.TextMuted;
            var cy = h * 0.5f;
            for (var col = 0; col < 2; col++)
            {
                for (var row = -1; row <= 1; row++)
                    DrawRect(new Rect2(6f + col * 4f, cy + row * 4f - 1f, 2f, 2f), gripColor, filled: true);
            }

            if (font is not null)
            {
                var baseline = (h + font.GetAscent(fontSize) - font.GetDescent(fontSize)) * 0.5f;
                DrawString(
                    font,
                    new Vector2(18f, baseline),
                    _entry.Title,
                    HorizontalAlignment.Left,
                    MathF.Max(10f, Size.X - 22f),
                    fontSize,
                    palette.TextPrimary);
            }
        }
    }

    private sealed partial class DockRailTab : Control
    {
        private readonly DockEntry _entry;
        private readonly DockZone _zone;
        private readonly Action _onClicked;
        private readonly Action _onRightClicked;
        private readonly Action _onDragStarted;
        private bool _hovered;

        public DockRailTab(DockEntry entry, DockZone zone, Action onClicked, Action onRightClicked, Action onDragStarted)
        {
            _entry = entry;
            _zone = zone;
            _onClicked = onClicked;
            _onRightClicked = onRightClicked;
            _onDragStarted = onDragStarted;

            MouseDefaultCursorShape = CursorShape.PointingHand;
            FocusMode = FocusModeEnum.None;

            var stateHint = entry.State switch
            {
                DockPanelState.Pinned => Loc.T("dock.tab_hint_pinned", "Pinned — click to retract, right-click for options, or drag to another edge"),
                DockPanelState.OpenFlyout => Loc.T("dock.tab_hint_flyout", "Open drawer — click to retract, right-click for options, or drag to another edge"),
                _ => entry.WasPinned
                    ? Loc.T("dock.tab_hint_retracted_pinned", "Retracted (pinned) — click to reopen docked, right-click for options, or drag to another edge")
                    : Loc.T("dock.tab_hint_retracted_flyout", "Retracted — click to open (stays open), right-click for options, or drag to another edge")
            };
            TooltipText = $"{entry.Title} ({stateHint})";

            MouseEntered += () =>
            {
                _hovered = true;
                QueueRedraw();
            };
            MouseExited += () =>
            {
                _hovered = false;
                QueueRedraw();
            };
        }

        public override Vector2 _GetMinimumSize()
        {
            var label = _entry.EffectiveTabLabel;
            var font = GetThemeDefaultFont();
            var fontSize = Math.Max(11, GetThemeDefaultFontSize() - 1);
            var textWidth = font is not null
                ? font.GetStringSize(label, HorizontalAlignment.Left, -1f, fontSize).X
                : label.Length * 7f;
            var length = MathF.Max(68f, textWidth + 22f);

            return _zone == DockZone.Bottom
                ? new Vector2(length, 24f)
                : new Vector2(24f, length);
        }

        public override void _GuiInput(InputEvent @event)
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
            {
                _onClicked();
                AcceptEvent();
            }
            else if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right })
            {
                _onRightClicked();
                AcceptEvent();
            }
        }

        public override Variant _GetDragData(Vector2 atPosition)
        {
            _onDragStarted();

            var palette = WorkspaceThemeManager.CurrentPalette;
            var preview = new PanelContainer();
            preview.AddThemeStyleboxOverride(
                "panel",
                CreateFlatStyle(palette.ButtonPressed, borderWidth: 1, palette.AccentHover, cornerRadius: 4));
            preview.AddChild(new Label
            {
                Text = Loc.FormatFallback("dock.drag_preview", "  Move: {0}  ", _entry.Title),
                Modulate = palette.TextPrimary
            });
            SetDragPreview(preview);

            return $"{DragPayloadPrefix}{_entry.PanelId}";
        }

        public override void _Draw()
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            var isOpen = _entry.State != DockPanelState.Retracted;
            var isFlyout = _entry.State == DockPanelState.OpenFlyout;
            var hasBadge = _entry.BadgeCount > 0;

            var bg = isFlyout
                ? palette.ButtonPressed
                : isOpen
                    ? palette.SurfaceElevated
                    : _hovered
                        ? palette.ButtonHover
                        : palette.SurfacePanel;

            DrawRect(new Rect2(Vector2.Zero, Size), bg, filled: true);

            if (isOpen || _hovered || hasBadge)
            {
                var accent = hasBadge && _entry.BadgeColor is Color badgeCol
                    ? badgeCol
                    : isFlyout
                        ? palette.AccentHover
                        : isOpen
                            ? palette.AccentPrimary
                            : palette.BorderStrong;

                var barRect = _zone switch
                {
                    DockZone.Left => new Rect2(0f, 0f, 3f, Size.Y),
                    DockZone.Right => new Rect2(Size.X - 3f, 0f, 3f, Size.Y),
                    _ => new Rect2(0f, Size.Y - 3f, Size.X, 3f)
                };
                DrawRect(barRect, accent, filled: true);
            }

            var font = GetThemeDefaultFont();
            if (font is null)
                return;

            var label = _entry.EffectiveTabLabel;
            var fontSize = Math.Max(11, GetThemeDefaultFontSize() - 1);
            var textColor = hasBadge && _entry.BadgeColor is Color badgeTextCol && !isOpen
                ? badgeTextCol
                : isOpen
                    ? palette.TextPrimary
                    : _hovered
                        ? palette.TextPrimary
                        : palette.TextSecondary;

            var textSize = font.GetStringSize(label, HorizontalAlignment.Left, -1f, fontSize);
            var ascent = font.GetAscent(fontSize);
            var descent = font.GetDescent(fontSize);

            if (_zone == DockZone.Bottom)
            {
                var x = (Size.X - textSize.X) * 0.5f;
                var y = (Size.Y + ascent - descent) * 0.5f - 1f;
                DrawString(font, new Vector2(x, y), label, HorizontalAlignment.Left, -1f, fontSize, textColor);
            }
            else if (_zone == DockZone.Left)
            {
                DrawSetTransform(new Vector2(Size.X * 0.5f, Size.Y * 0.5f), -Mathf.Pi * 0.5f, Vector2.One);
                var x = -textSize.X * 0.5f;
                var y = (ascent - descent) * 0.5f;
                DrawString(font, new Vector2(x, y), label, HorizontalAlignment.Left, -1f, fontSize, textColor);
                DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
            }
            else
            {
                DrawSetTransform(new Vector2(Size.X * 0.5f, Size.Y * 0.5f), Mathf.Pi * 0.5f, Vector2.One);
                var x = -textSize.X * 0.5f;
                var y = (ascent - descent) * 0.5f;
                DrawString(font, new Vector2(x, y), label, HorizontalAlignment.Left, -1f, fontSize, textColor);
                DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
            }
        }
    }

    private sealed partial class FlyoutOverlayShell : PanelContainer
    {
        private readonly DockZone _zone;
        private readonly Action<string, float> _onResized;
        private readonly Control _contentSlot;
        private string? _activePanelId;
        private float _currentExtent = 340f;

        public FlyoutOverlayShell(DockZone zone, Action<string, float> onResized)
        {
            _zone = zone;
            _onResized = onResized;

            Visible = false;
            ClipContents = true;
            MouseFilter = MouseFilterEnum.Stop;

            var palette = WorkspaceThemeManager.CurrentPalette;
            var style = CreateFlatStyle(
                new Color(palette.SurfacePanel.R, palette.SurfacePanel.G, palette.SurfacePanel.B, 0.98f),
                borderWidth: 2,
                palette.BorderAccent);
            style.ShadowSize = 10;
            style.ShadowColor = new Color(0f, 0f, 0f, 0.45f);
            AddThemeStyleboxOverride("panel", style);

            _contentSlot = new Control
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ExpandFill,
                ClipContents = true
            };

            var grip = new FlyoutResizeGrip(zone, ApplyResizeDelta);

            if (zone == DockZone.Left)
            {
                var hbox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
                hbox.AddThemeConstantOverride("separation", 0);
                hbox.AddChild(_contentSlot);
                hbox.AddChild(grip);
                AddChild(hbox);
            }
            else if (zone == DockZone.Right)
            {
                var hbox = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
                hbox.AddThemeConstantOverride("separation", 0);
                hbox.AddChild(grip);
                hbox.AddChild(_contentSlot);
                AddChild(hbox);
            }
            else
            {
                var vbox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
                vbox.AddThemeConstantOverride("separation", 0);
                vbox.AddChild(grip);
                vbox.AddChild(_contentSlot);
                AddChild(vbox);
            }
        }

        public void ShowFlyout(string panelId, Control frame, float extent)
        {
            ClearContent();
            _activePanelId = panelId;
            _currentExtent = extent;

            frame.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            frame.SizeFlagsVertical = SizeFlags.ExpandFill;
            frame.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            _contentSlot.AddChild(frame);

            ApplyAnchors();
            Visible = true;
        }

        public void HideFlyout()
        {
            ClearContent();
            _activePanelId = null;
            Visible = false;
        }

        public void ClearContent()
        {
            foreach (var child in _contentSlot.GetChildren())
                _contentSlot.RemoveChild(child);
        }

        private void ApplyResizeDelta(float delta)
        {
            if (_activePanelId is null)
                return;

            var parentSize = GetParent() is Control parent ? parent.Size : new Vector2(1280f, 720f);
            if (_zone == DockZone.Bottom)
            {
                var maxH = MathF.Max(MinFlyoutBottomHeight, MathF.Min(MaxFlyoutBottomHeight, parentSize.Y - 80f));
                _currentExtent = Mathf.Clamp(_currentExtent + delta, MinFlyoutBottomHeight, maxH);
            }
            else
            {
                var maxW = MathF.Max(MinFlyoutSideWidth, MathF.Min(MaxFlyoutSideWidth, parentSize.X - 120f));
                _currentExtent = Mathf.Clamp(_currentExtent + delta, MinFlyoutSideWidth, maxW);
            }

            ApplyAnchors();
            _onResized(_activePanelId, _currentExtent);
        }

        private void ApplyAnchors()
        {
            if (_zone == DockZone.Left)
            {
                AnchorLeft = 0f;
                AnchorRight = 0f;
                AnchorTop = 0f;
                AnchorBottom = 1f;
                OffsetLeft = 0f;
                OffsetRight = _currentExtent;
                OffsetTop = 0f;
                OffsetBottom = 0f;
            }
            else if (_zone == DockZone.Right)
            {
                AnchorLeft = 1f;
                AnchorRight = 1f;
                AnchorTop = 0f;
                AnchorBottom = 1f;
                OffsetLeft = -_currentExtent;
                OffsetRight = 0f;
                OffsetTop = 0f;
                OffsetBottom = 0f;
            }
            else
            {
                AnchorLeft = 0f;
                AnchorRight = 1f;
                AnchorTop = 1f;
                AnchorBottom = 1f;
                OffsetLeft = 0f;
                OffsetRight = 0f;
                OffsetTop = -_currentExtent;
                OffsetBottom = 0f;
            }
        }
    }

    private sealed partial class FlyoutResizeGrip : Control
    {
        private readonly DockZone _zone;
        private readonly Action<float> _onDelta;
        private bool _dragging;
        private bool _hovered;

        public FlyoutResizeGrip(DockZone zone, Action<float> onDelta)
        {
            _zone = zone;
            _onDelta = onDelta;

            if (zone == DockZone.Bottom)
            {
                CustomMinimumSize = new Vector2(0f, 6f);
                SizeFlagsHorizontal = SizeFlags.ExpandFill;
                MouseDefaultCursorShape = CursorShape.Vsize;
            }
            else
            {
                CustomMinimumSize = new Vector2(6f, 0f);
                SizeFlagsVertical = SizeFlags.ExpandFill;
                MouseDefaultCursorShape = CursorShape.Hsize;
            }

            TooltipText = Loc.T("dock.resize_tooltip", "Drag to resize drawer");

            MouseEntered += () =>
            {
                _hovered = true;
                QueueRedraw();
            };
            MouseExited += () =>
            {
                _hovered = false;
                QueueRedraw();
            };
        }

        public override void _GuiInput(InputEvent @event)
        {
            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb)
            {
                _dragging = mb.Pressed;
                QueueRedraw();
                AcceptEvent();
            }
            else if (@event is InputEventMouseMotion mm && _dragging)
            {
                var delta = _zone switch
                {
                    DockZone.Left => mm.Relative.X,
                    DockZone.Right => -mm.Relative.X,
                    _ => -mm.Relative.Y
                };
                _onDelta(delta);
                AcceptEvent();
            }
        }

        public override void _Draw()
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            var col = _dragging
                ? palette.AccentHover
                : _hovered
                    ? palette.AccentPrimary
                    : palette.BorderSubtle;
            DrawRect(new Rect2(Vector2.Zero, Size), col, filled: true);
        }
    }

    private sealed partial class DockDropZoneOverlay : Control
    {
        private readonly DockZone _targetZone;
        private readonly string _label;
        private readonly Func<Variant, string?> _parseDragPanelId;
        private readonly Action<string, DockZone> _onDropped;
        private bool _dragHovered;

        public DockDropZoneOverlay(
            DockZone targetZone,
            string label,
            Func<Variant, string?> parseDragPanelId,
            Action<string, DockZone> onDropped)
        {
            _targetZone = targetZone;
            _label = label;
            _parseDragPanelId = parseDragPanelId;
            _onDropped = onDropped;

            MouseFilter = MouseFilterEnum.Stop;

            if (targetZone == DockZone.Left)
            {
                AnchorLeft = 0f;
                AnchorRight = 0.24f;
                AnchorTop = 0.04f;
                AnchorBottom = 0.76f;
                OffsetLeft = 8f;
                OffsetRight = -4f;
                OffsetTop = 0f;
                OffsetBottom = 0f;
            }
            else if (targetZone == DockZone.Right)
            {
                AnchorLeft = 0.76f;
                AnchorRight = 1f;
                AnchorTop = 0.04f;
                AnchorBottom = 0.76f;
                OffsetLeft = 4f;
                OffsetRight = -8f;
                OffsetTop = 0f;
                OffsetBottom = 0f;
            }
            else
            {
                AnchorLeft = 0.16f;
                AnchorRight = 0.84f;
                AnchorTop = 0.77f;
                AnchorBottom = 1f;
                OffsetLeft = 0f;
                OffsetRight = 0f;
                OffsetTop = 4f;
                OffsetBottom = -8f;
            }

            MouseExited += () =>
            {
                if (_dragHovered)
                {
                    _dragHovered = false;
                    QueueRedraw();
                }
            };
        }

        public void ResetHoverVisual()
        {
            _dragHovered = false;
            QueueRedraw();
        }

        public override bool _CanDropData(Vector2 atPosition, Variant data)
        {
            var canDrop = _parseDragPanelId(data) is not null;
            if (canDrop != _dragHovered)
            {
                _dragHovered = canDrop;
                QueueRedraw();
            }

            return canDrop;
        }

        public override void _DropData(Vector2 atPosition, Variant data)
        {
            _dragHovered = false;
            QueueRedraw();

            if (_parseDragPanelId(data) is string panelId)
                _onDropped(panelId, _targetZone);
        }

        public override void _Draw()
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            var fill = _dragHovered ? palette.DropZoneFillHover : palette.DropZoneFill;
            var border = _dragHovered ? palette.DropZoneBorderHover : palette.DropZoneBorder;

            var rect = new Rect2(Vector2.Zero, Size);
            DrawRect(rect, fill, filled: true);
            DrawRect(rect, border, filled: false, width: 2f);

            var font = GetThemeDefaultFont();
            if (font is null)
                return;

            var fontSize = Math.Max(13, GetThemeDefaultFontSize() + 1);
            var textSize = font.GetStringSize(_label, HorizontalAlignment.Left, -1f, fontSize);
            var pos = new Vector2(
                (Size.X - textSize.X) * 0.5f,
                (Size.Y + font.GetAscent(fontSize) - font.GetDescent(fontSize)) * 0.5f);
            DrawString(font, pos, _label, HorizontalAlignment.Left, -1f, fontSize, palette.TextPrimary);
        }
    }
}
