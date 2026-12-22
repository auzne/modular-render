using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.App.Rigging;
using ModularRender.App.Viewport;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;
using ModularRender.Core.Compiler;
using ModularRender.Core.Graph;
using ModularRender.Core.Interactions;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;
using CoreAnimationLibrary = ModularRender.Core.Packs.AnimationLibrary;

namespace ModularRender.App.UI;

/// <summary>
/// Dockable Asset Browser panel with category filtering (Animations, Characters, Props, Packs),
/// search/pack filtering, embedded isolated 3D live preview turntable (<c>OwnWorld3D = true</c>),
/// drag-and-drop spawning onto the Scene Flow Graph, and 1-click character model swapping.
/// </summary>
public sealed partial class AssetBrowserPanel : PanelContainer
{
    private enum BrowserCategory
    {
        Animations = 0,
        Characters = 1,
        Props = 2,
        Packs = 3,
        Prefabs = 4
    }

    private readonly CoreAnimationLibrary _library;
    private readonly IGodotCharacterRigAdapter _rigAdapter;
    private readonly IPackAssetResolver _assetResolver;
    private readonly string? _defaultCharacterPath;
    private readonly AnimationGraphController _graphController;
    private readonly IPoseContinuityProvider? _continuityProvider;
    private readonly IClipMetadataProvider? _clipMetadataProvider;
    private readonly UserCharacterLibrary? _userCharacters;
    private readonly UserPropLibrary? _userProps;
    private readonly UserPackLibrary? _userPacks;
    private readonly UserMotionLibrary? _userMotions;
    private readonly UserScenePrefabLibrary? _userPrefabs;
    private readonly IReadOnlySet<string>? _builtinPackIds;
    private readonly PopupMenu _assetContextMenu;
    private readonly Dictionary<int, Action> _assetContextActions = [];

    private readonly Button _tabAnimsBtn;
    private readonly Button _tabCharsBtn;
    private readonly Button _tabPropsBtn;
    private readonly Button _tabPacksBtn;
    private readonly Button _tabPrefabsBtn;
    private readonly LineEdit _searchInput;
    private readonly OptionButton _packFilterOption;
    private readonly VBoxContainer _listBox;
    private readonly Label _previewCaption;
    private readonly SubViewport _previewViewport;
    private readonly Node3D _previewStageRoot;
    private readonly Camera3D _previewCamera;

    private BrowserCategory _activeCategory = BrowserCategory.Animations;
    private ScenePrefabKind? _selectedPrefabKindFilter;
    private string _selectedPackFilter = string.Empty;
    private string? _selectedItemId;
    public IReadOnlyList<string> ActiveCharacterBodyTypes { get; set; } = [];

    private LoadedCharacterRig? _previewRig;
    private string? _previewRigPath;
    private CompiledTrackPlayer? _previewPlayer;
    private CompiledTrack? _previewTrack;
    private Node3D? _previewPropNode;
    private float _previewTime;
    private float _previewOrbitYaw = 28f;
    private float _previewCameraDistance = 2.65f;
    private float _previewCameraTargetY = 0.92f;
    private float _previewCameraHeightY = 1.32f;
    private bool _orbitDragging;
    private bool _isHeadless;
    private bool _previewNeedsClearFrame = true;
    private Vector2I _lastRenderedPreviewSize = Vector2I.Zero;

    public AssetBrowserPanel(
        CoreAnimationLibrary library,
        IGodotCharacterRigAdapter rigAdapter,
        IPackAssetResolver assetResolver,
        string? defaultCharacterPath,
        AnimationGraphController graphController,
        IPoseContinuityProvider? continuityProvider = null,
        IClipMetadataProvider? clipMetadataProvider = null,
        UserCharacterLibrary? userCharacters = null,
        UserPropLibrary? userProps = null,
        UserPackLibrary? userPacks = null,
        IReadOnlySet<string>? builtinPackIds = null,
        UserMotionLibrary? userMotions = null,
        UserScenePrefabLibrary? userPrefabs = null)
    {
        _library = library ?? throw new ArgumentNullException(nameof(library));
        _rigAdapter = rigAdapter ?? throw new ArgumentNullException(nameof(rigAdapter));
        _assetResolver = assetResolver ?? throw new ArgumentNullException(nameof(assetResolver));
        _defaultCharacterPath = defaultCharacterPath;
        _graphController = graphController ?? throw new ArgumentNullException(nameof(graphController));
        _continuityProvider = continuityProvider;
        _clipMetadataProvider = clipMetadataProvider;
        _userCharacters = userCharacters;
        _userProps = userProps;
        _userPacks = userPacks;
        _userMotions = userMotions;
        _userPrefabs = userPrefabs;
        _builtinPackIds = builtinPackIds;
        _isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);

        _assetContextMenu = new PopupMenu { Name = "AssetBrowserContextMenu" };
        _assetContextMenu.IdPressed += id =>
        {
            if (_assetContextActions.TryGetValue((int)id, out var action))
                action();
        };
        AddChild(_assetContextMenu);

        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;

        var root = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        AddChild(root);

        // 1. Category tabs + Pack Creator shortcut
        var tabsRow = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        root.AddChild(tabsRow);

        _tabAnimsBtn = new Button { Text = Loc.T("browser.tab_animations"), ToggleMode = true, ButtonPressed = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _tabCharsBtn = new Button { Text = Loc.T("browser.tab_characters"), ToggleMode = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _tabPropsBtn = new Button { Text = Loc.T("browser.tab_props"), ToggleMode = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _tabPrefabsBtn = new Button { Text = Loc.T("browser.tab_prefabs"), ToggleMode = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _tabPacksBtn = new Button { Text = Loc.T("browser.tab_packs"), ToggleMode = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };

        _tabAnimsBtn.Pressed += () => SetCategory(BrowserCategory.Animations);
        _tabCharsBtn.Pressed += () => SetCategory(BrowserCategory.Characters);
        _tabPropsBtn.Pressed += () => SetCategory(BrowserCategory.Props);
        _tabPrefabsBtn.Pressed += () => SetCategory(BrowserCategory.Prefabs);
        _tabPacksBtn.Pressed += () => SetCategory(BrowserCategory.Packs);

        tabsRow.AddChild(_tabAnimsBtn);
        tabsRow.AddChild(_tabCharsBtn);
        tabsRow.AddChild(_tabPropsBtn);
        tabsRow.AddChild(_tabPrefabsBtn);
        tabsRow.AddChild(_tabPacksBtn);

        var communityBtn = new Button
        {
            Text = Loc.T("browser.community_btn"),
            TooltipText = Loc.T("browser.community_tooltip")
        };
        communityBtn.Pressed += () => OpenCommunityMarketplaceRequested?.Invoke();
        tabsRow.AddChild(communityBtn);

        // 2. Search & Pack filter bar (stacked full-width rows so pack names remain readable at all dock widths)
        var filterCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        filterCol.AddThemeConstantOverride("separation", 4);
        root.AddChild(filterCol);

        _searchInput = new LineEdit
        {
            PlaceholderText = Loc.T("browser.search_placeholder"),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _searchInput.TextChanged += _ => RebuildAssetList();
        filterCol.AddChild(_searchInput);

        _packFilterOption = new OptionButton
        {
            CustomMinimumSize = new Vector2(140, 0),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            FitToLongestItem = false,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            TooltipText = Loc.T("browser.pack_filter_tooltip")
        };
        _packFilterOption.ItemSelected += idx =>
        {
            var meta = _packFilterOption.GetItemMetadata((int)idx);
            _selectedPackFilter = meta.VariantType == Variant.Type.String ? meta.AsString() : string.Empty;
            RebuildAssetList();
        };
        filterCol.AddChild(_packFilterOption);

        // 3. Embedded Live 3D Preview Turntable (isolated OwnWorld3D; sleeps when retracted)
        var previewFrame = new PanelContainer
        {
            CustomMinimumSize = new Vector2(0, 175),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        root.AddChild(previewFrame);

        var previewVBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        previewFrame.AddChild(previewVBox);

        var svContainer = new SubViewportContainer
        {
            Stretch = true,
            CustomMinimumSize = new Vector2(0, 148),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        svContainer.GuiInput += OnPreviewGuiInput;
        previewVBox.AddChild(svContainer);

        _previewViewport = new SubViewport
        {
            OwnWorld3D = true,
            Size = new Vector2I(320, 160),
            Msaa3D = Godot.Viewport.Msaa.Msaa2X,
            RenderTargetClearMode = SubViewport.ClearMode.Always,
            RenderTargetUpdateMode = _isHeadless ? SubViewport.UpdateMode.Disabled : SubViewport.UpdateMode.Once
        };
        svContainer.AddChild(_previewViewport);
        svContainer.Resized += RequestPreviewClearFrame;
        _previewViewport.SizeChanged += RequestPreviewClearFrame;
        VisibilityChanged += () =>
        {
            if (IsVisibleInTree())
                RequestPreviewClearFrame();
        };

        (_previewStageRoot, _previewCamera) = BuildPreviewStage(_previewViewport);

        _previewCaption = new Label
        {
            Text = Loc.T("browser.preview_hint"),
            ClipText = true,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        previewVBox.AddChild(_previewCaption);

        // 4. Scrollable Asset List
        var scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
            FollowFocus = false
        };
        root.AddChild(scroll);

        _listBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _listBox.AddThemeConstantOverride("separation", 4);
        scroll.AddChild(_listBox);

        Refresh();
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

    private void OnWorkspaceThemeChanged(WorkspaceThemePalette _) => Refresh();

    public event Action<PackCharacterAsset>? ApplyCharacterToActiveRequested;
    public event Action<PackCharacterAsset>? SpawnCharacterTrackRequested;
    public event Action<ImportedCharacterRecord>? ApplyImportedCharacterRequested;
    public event Action<ImportedCharacterRecord>? SpawnImportedCharacterRequested;
    public event Action<ImportedCharacterRecord>? RemapImportedCharacterRequested;
    public event Action<ImportedCharacterRecord>? RenameImportedCharacterRequested;
    public event Action<ImportedCharacterRecord>? LocateImportedCharacterRequested;
    public event Action<ImportedCharacterRecord>? RemoveImportedCharacterRequested;
    public event Action? ImportCharacterModelRequested;
    public event Action? ImportCharacterFolderRequested;
    public event Action<ScenePropKind>? AddPropRequested;
    public event Action<ModularRender.Core.Physics.ParticleVfxPreset>? AddParticleEmitterRequested;
    public event Action? ImportPropModelRequested;
    public event Action? ImportSceneryModelRequested;
    public event Action? ImportPropFolderRequested;
    public event Action<ImportedPropRecord>? SpawnImportedPropRequested;
    public event Action<ImportedPropRecord>? SpawnImportedSceneryRequested;
    public event Action<ImportedPropRecord>? RenameImportedPropRequested;
    public event Action<ImportedPropRecord>? LocateImportedPropRequested;
    public event Action<ImportedPropRecord>? RemoveImportedPropRequested;
    public event Action<ImportedPackRecord>? RenameImportedPackRequested;
    public event Action<ImportedPackRecord>? LocateImportedPackRequested;
    public event Action<ImportedPackRecord>? RemoveImportedPackRequested;
    public event Action<ImportedMotionRecord>? TrimImportedMotionRequested;
    public event Action<ImportedMotionRecord>? RenameImportedMotionRequested;
    public event Action<ImportedMotionRecord>? LocateImportedMotionRequested;
    public event Action<ImportedMotionRecord>? RemoveImportedMotionRequested;
    public event Action? OpenPackCreatorRequested;
    public event Action? OpenCommunityMarketplaceRequested;
    public event Action? ImportPackRequested;
    public event Action? ImportPackFolderRequested;
    public event Action? ImportMmdMotionRequested;
    public event Action? WebcamMocapRequested;
    public event Action<ScenePrefabDocument, ScenePrefabApplyMode>? ApplyScenePrefabRequested;
    public event Action? SaveScenePrefabRequested;
    public event Action? ImportScenePrefabRequested;
    public event Action<ScenePrefabDocument>? ExportScenePrefabRequested;
    public event Action<ScenePrefabDocument>? RenameScenePrefabRequested;
    public event Action<ScenePrefabDocument>? DuplicateScenePrefabRequested;
    public event Action<ScenePrefabDocument>? RemoveScenePrefabRequested;

    public void SelectPrefabsTab() => SetCategory(BrowserCategory.Prefabs);

    public void SetPreviewMsaa(Godot.Viewport.Msaa msaa)
    {
        if (!_isHeadless)
        {
            _previewViewport.Msaa3D = msaa;
            RequestPreviewClearFrame();
        }
    }

    private void RequestPreviewClearFrame()
    {
        if (_isHeadless)
            return;

        _previewNeedsClearFrame = true;
        if (IsVisibleInTree() &&
            _previewRig is null &&
            _previewPropNode is null &&
            _previewViewport.Size.X > 0 &&
            _previewViewport.Size.Y > 0)
        {
            _previewViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            _lastRenderedPreviewSize = _previewViewport.Size;
            _previewNeedsClearFrame = false;
        }
    }

    public override void _Process(double delta)
    {
        if (_isHeadless)
            return;

        var visible = IsVisibleInTree();
        var hasPreviewContent = _previewRig is not null || _previewPropNode is not null;

        if (!visible)
        {
            if (_previewViewport.RenderTargetUpdateMode != SubViewport.UpdateMode.Disabled)
                _previewViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            return;
        }

        if (!hasPreviewContent)
        {
            var curSize = _previewViewport.Size;
            if (curSize.X > 0 && curSize.Y > 0 &&
                (_previewNeedsClearFrame ||
                 curSize != _lastRenderedPreviewSize ||
                 _previewViewport.RenderTargetUpdateMode == SubViewport.UpdateMode.Always))
            {
                _previewViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
                _lastRenderedPreviewSize = curSize;
                _previewNeedsClearFrame = false;
            }

            return;
        }

        if (_previewViewport.RenderTargetUpdateMode != SubViewport.UpdateMode.Always)
            _previewViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        _lastRenderedPreviewSize = _previewViewport.Size;
        _previewNeedsClearFrame = false;

        var dt = (float)delta;
        if (!_orbitDragging)
            _previewOrbitYaw = (_previewOrbitYaw + dt * 16f) % 360f;
        UpdatePreviewCameraTransform();

        if (_previewPlayer is not null && _previewTrack is { TotalDuration: > 0.01f })
        {
            _previewTime = (_previewTime + dt) % _previewTrack.TotalDuration;
            _previewPlayer.ApplyTime(_previewTime);
            if (_previewRig is not null)
                _previewRig.RootNode.Position = Vector3.Zero;
        }
    }

    public void Refresh()
    {
        RebuildPackFilterOptions();
        RebuildAssetList();
    }

    private void SetCategory(BrowserCategory category)
    {
        _activeCategory = category;
        _tabAnimsBtn.ButtonPressed = category == BrowserCategory.Animations;
        _tabCharsBtn.ButtonPressed = category == BrowserCategory.Characters;
        _tabPropsBtn.ButtonPressed = category == BrowserCategory.Props;
        _tabPrefabsBtn.ButtonPressed = category == BrowserCategory.Prefabs;
        _tabPacksBtn.ButtonPressed = category == BrowserCategory.Packs;
        _packFilterOption.Visible = category != BrowserCategory.Prefabs;
        RebuildAssetList();
    }

    private void RebuildPackFilterOptions()
    {
        var previous = _selectedPackFilter;
        _packFilterOption.Clear();
        _packFilterOption.AddItem(Loc.T("browser.all_packs"), 0);
        _packFilterOption.SetItemMetadata(0, string.Empty);

        var idx = 1;
        var selectedIdx = 0;
        foreach (var pack in _library.Packs.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
        {
            _packFilterOption.AddItem(pack.Name, idx);
            _packFilterOption.SetItemMetadata(idx, pack.PackId);
            if (string.Equals(pack.PackId, previous, StringComparison.Ordinal))
                selectedIdx = idx;
            idx++;
        }

        _packFilterOption.Selected = selectedIdx;
        _selectedPackFilter = selectedIdx == 0 ? string.Empty : previous;
    }

    private void RebuildAssetList()
    {
        foreach (var child in _listBox.GetChildren())
        {
            _listBox.RemoveChild(child);
            child.QueueFree();
        }

        var query = (_searchInput.Text ?? string.Empty).Trim();

        switch (_activeCategory)
        {
            case BrowserCategory.Animations:
                PopulateAnimationsList(query);
                break;
            case BrowserCategory.Characters:
                PopulateCharactersList(query);
                break;
            case BrowserCategory.Props:
                PopulatePropsList(query);
                break;
            case BrowserCategory.Prefabs:
                PopulatePrefabsList(query);
                break;
            case BrowserCategory.Packs:
                PopulatePacksList(query);
                break;
        }
    }

    private void PopulateAnimationsList(string query)
    {
        var importRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var importAnimBtn = new Button
        {
            Text = Loc.T("browser.add_pack_btn"),
            TooltipText = Loc.T("browser.add_pack_tooltip"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        importAnimBtn.Pressed += () => ImportPackRequested?.Invoke();
        importRow.AddChild(importAnimBtn);

        var importMmdBtn = new Button
        {
            Text = Loc.T("browser.add_mmd_btn"),
            TooltipText = Loc.T("browser.add_mmd_tooltip"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        importMmdBtn.Pressed += () => ImportMmdMotionRequested?.Invoke();
        importRow.AddChild(importMmdBtn);

        var importFolderBtn = new Button
        {
            Text = Loc.T("browser.add_folder_btn"),
            TooltipText = Loc.T("browser.add_packs_folder_tooltip"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        importFolderBtn.Pressed += () => ImportPackFolderRequested?.Invoke();
        importRow.AddChild(importFolderBtn);
        _listBox.AddChild(importRow);

        var mocapBtn = new Button
        {
            Text = Loc.T("browser.webcam_mocap_btn"),
            TooltipText = Loc.T("browser.webcam_mocap_tooltip"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        mocapBtn.Pressed += () => WebcamMocapRequested?.Invoke();
        _listBox.AddChild(mocapBtn);

        var motionByAnimId = new Dictionary<string, ImportedMotionRecord>(StringComparer.Ordinal);
        var missingMotions = new List<ImportedMotionRecord>();
        if (_userMotions is not null)
        {
            foreach (var m in _userMotions.Entries)
            {
                if (File.Exists(m.FilePath))
                {
                    motionByAnimId.TryAdd(m.AnimationId, m);
                }
                else if (string.IsNullOrEmpty(query) ||
                         m.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                         m.FilePath.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    missingMotions.Add(m);
                }
            }
        }

        if (missingMotions.Count > 0 && string.IsNullOrEmpty(_selectedPackFilter))
        {
            _listBox.AddChild(new Label
            {
                Text = Loc.Format("browser.missing_motions_header", missingMotions.Count),
                ThemeTypeVariation = WorkspaceThemeVariations.WarningLabel
            });

            foreach (var missing in missingMotions)
            {
                var capturedMissing = missing;
                var card = CreateCardShell();
                var vbox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                card.AddChild(vbox);

                var top = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                vbox.AddChild(top);

                top.AddChild(new Label
                {
                    Text = Loc.Format("browser.missing_label", missing.DisplayName),
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    ClipText = true,
                    ThemeTypeVariation = WorkspaceThemeVariations.WarningLabel
                });

                var locateBtn = new Button
                {
                    Text = Loc.T("browser.locate_btn"),
                    TooltipText = Loc.T("browser.locate_motion_tooltip")
                };
                locateBtn.Pressed += () => LocateImportedMotionRequested?.Invoke(capturedMissing);
                top.AddChild(locateBtn);

                var removeBtn = new Button
                {
                    Text = "x",
                    TooltipText = Loc.T("browser.remove_missing_tooltip")
                };
                removeBtn.Pressed += () => RemoveImportedMotionRequested?.Invoke(capturedMissing);
                top.AddChild(removeBtn);

                vbox.AddChild(new Label
                {
                    Text = $"{missing.FormatLabel} • {missing.FilePath}",
                    ClipText = true,
                    TooltipText = missing.FilePath,
                    ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
                });

                _listBox.AddChild(card);
            }
        }

        ModularAnimation? selectedGraphAnim = null;
        if (_graphController.SelectedNodeId is string selNodeId &&
            _graphController.Graph.Nodes.TryGetValue(selNodeId, out var selNode))
        {
            _library.TryGetAnimation(selNode.AnimationId, out selectedGraphAnim);
        }

        var anims = _library.Animations.Values
            .Where(a => string.IsNullOrEmpty(_selectedPackFilter) || string.Equals(a.PackId, _selectedPackFilter, StringComparison.Ordinal))
            .Where(a => MatchesAnimationQuery(a, query))
            .OrderBy(a => a.GroupId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => a.EffectiveDisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (anims.Length == 0)
        {
            _listBox.AddChild(new Label
            {
                Text = Loc.T("browser.no_matches"),
                ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
            });
            return;
        }

        foreach (var anim in anims)
        {
            var captured = anim;
            var card = new DraggableBrowserCard(anim, () => PreviewAnimation(captured), () =>
            {
                var connect = _graphController.SelectedNodeId is not null;
                _graphController.AddAnimationNode(captured.Id, connectFromSelected: connect);
            });

            var cardVBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass };
            card.AddChild(cardVBox);

            var topRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass };
            cardVBox.AddChild(topRow);

            var title = new Label
            {
                Text = $"{anim.EffectiveDisplayName}",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                ClipText = true,
                MouseFilter = MouseFilterEnum.Ignore
            };
            if (string.Equals(_selectedItemId, anim.Id, StringComparison.Ordinal))
                title.ThemeTypeVariation = WorkspaceThemeVariations.AccentLabel;
            topRow.AddChild(title);

            var addBtn = new Button { Text = "+", TooltipText = Loc.Format("browser.add_anim_graph_tooltip", anim.EffectiveDisplayName) };
            addBtn.Pressed += () => _graphController.AddAnimationNode(captured.Id, connectFromSelected: false);
            topRow.AddChild(addBtn);

            var chainBtn = new Button
            {
                Text = "->",
                TooltipText = Loc.T("browser.chain_anim_tooltip"),
                Disabled = selectedGraphAnim is null
            };
            chainBtn.Pressed += () => _graphController.AddAnimationNode(captured.Id, connectFromSelected: true);
            topRow.AddChild(chainBtn);

            if (string.Equals(anim.PackId, "user_mmd_motions", StringComparison.Ordinal) &&
                motionByAnimId.TryGetValue(anim.AnimationId, out var motionRec))
            {
                var capturedMotion = motionRec;
                var removeBtn = new Button
                {
                    Text = "x",
                    TooltipText = Loc.T("browser.remove_motion_tooltip")
                };
                removeBtn.Pressed += () => RemoveImportedMotionRequested?.Invoke(capturedMotion);
                topRow.AddChild(removeBtn);

                card.RightClickAction = () => ShowImportedAssetContextMenu(
                    onRename: () => RenameImportedMotionRequested?.Invoke(capturedMotion),
                    onLocate: () => LocateImportedMotionRequested?.Invoke(capturedMotion),
                    onRemove: () => RemoveImportedMotionRequested?.Invoke(capturedMotion),
                    extraLabel: Loc.T("browser.ctx_trim_motion"),
                    onExtra: () => TrimImportedMotionRequested?.Invoke(capturedMotion));
            }

            var partsSuffix = anim.AffectedBodyParts != BodyPartMask.FullBody
                ? $" | {BodyPartMaskUtility.FormatDisplay(anim.AffectedBodyParts)}"
                : string.Empty;
            var bodyTypesSuffix = anim.CompatibleBodyTypes is { Count: > 0 }
                ? $" | For: {BodyTypeCompatibility.FormatCsv(anim.CompatibleBodyTypes)}"
                : string.Empty;
            var bodyMatch = BodyTypeCompatibility.Evaluate(ActiveCharacterBodyTypes, anim.CompatibleBodyTypes);
            var bodyHint = bodyMatch == BodyTypeMatchStatus.SuggestionMismatch ? " (diff body type)" : string.Empty;
            var inheritsSuffix = string.Empty;
            if (anim.HasBaseAnimation)
            {
                var baseId = anim.ResolvedInheritanceChain.Count > 0 ? anim.ResolvedInheritanceChain[0] : anim.InheritsFrom!;
                var baseLabel = _library.TryGetAnimation(baseId, out var baseAnim) && baseAnim is not null
                    ? baseAnim.EffectiveDisplayName
                    : baseId;
                inheritsSuffix = " | " + Loc.Format("browser.inherits_badge", baseLabel);
            }

            var palette = WorkspaceThemeManager.CurrentPalette;
            var metaText = $"[{anim.GroupId}] {anim.EntryStance ?? "any"}->{anim.EffectiveExitStance ?? "any"}{partsSuffix}{inheritsSuffix}{bodyTypesSuffix}{bodyHint}";
            var metaColor = bodyMatch == BodyTypeMatchStatus.SuggestionMismatch
                ? palette.SeverityWarning
                : palette.TextSecondary;

            if (selectedGraphAnim is not null && !string.Equals(selectedGraphAnim.Id, anim.Id, StringComparison.Ordinal))
            {
                var score = _continuityProvider?.ScoreTransition(selectedGraphAnim, anim);
                if (score is not null && score.Rating != PoseContinuityRating.Unknown)
                {
                    metaText += $" | {score.ShortBadge}";
                    metaColor = score.Rating switch
                    {
                        PoseContinuityRating.Smooth => palette.SeveritySuccess,
                        PoseContinuityRating.MinorPop => palette.SeverityWarning,
                        PoseContinuityRating.HardCut => palette.SeverityError,
                        _ => metaColor
                    };
                }
            }

            var metaLbl = new Label
            {
                Text = metaText,
                ClipText = true,
                MouseFilter = MouseFilterEnum.Ignore
            };
            WorkspaceThemeManager.SetLabelColor(metaLbl, metaColor);
            cardVBox.AddChild(metaLbl);

            card.TooltipText = Loc.Format("browser.anim_card_tooltip", anim.Id);
            _listBox.AddChild(card);
        }
    }

    private void PopulateCharactersList(string query)
    {
        var importRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var importBtn = new Button
        {
            Text = Loc.T("browser.import_char_btn"),
            TooltipText = Loc.T("browser.import_char_tooltip"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        importBtn.Pressed += () => ImportCharacterModelRequested?.Invoke();
        importRow.AddChild(importBtn);

        var importFolderBtn = new Button
        {
            Text = Loc.T("browser.add_folder_btn"),
            TooltipText = Loc.T("browser.import_char_folder_tooltip"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        importFolderBtn.Pressed += () => ImportCharacterFolderRequested?.Invoke();
        importRow.AddChild(importFolderBtn);
        _listBox.AddChild(importRow);

        var importedChars = _userCharacters is not null && string.IsNullOrEmpty(_selectedPackFilter)
            ? _userCharacters.Entries
                .Where(c => string.IsNullOrEmpty(query) ||
                            c.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                            c.FilePath.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                            (!string.IsNullOrWhiteSpace(c.FormatLabel) && c.FormatLabel.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
                            c.BodyTypes.Any(b => b.Contains(query, StringComparison.OrdinalIgnoreCase)))
                .ToArray()
            : Array.Empty<ImportedCharacterRecord>();

        var chars = _library.GetAllCharacters()
            .Where(c => string.IsNullOrEmpty(_selectedPackFilter) || string.Equals(c.PackId, _selectedPackFilter, StringComparison.Ordinal))
            .Where(c => string.IsNullOrEmpty(query) ||
                        c.Entry.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        c.Entry.CharacterId.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        c.Entry.BodyTypes.Any(b => b.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
                        c.Entry.Tags.Any(t => t.Contains(query, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        if (importedChars.Length == 0 && chars.Length == 0)
        {
            _listBox.AddChild(new Label
            {
                Text = Loc.T("browser.no_characters"),
                ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
            });
            return;
        }

        if (importedChars.Length > 0)
        {
            _listBox.AddChild(new Label
            {
                Text = Loc.Format("browser.imported_chars_header", importedChars.Length),
                ThemeTypeVariation = WorkspaceThemeVariations.AccentLabel
            });

            foreach (var record in importedChars)
            {
                var captured = record;
                var fileExists = File.Exists(record.FilePath);
                var card = CreateCardShell();
                card.GuiInput += @event =>
                {
                    if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
                    {
                        PreviewImportedCharacter(captured);
                        card.AcceptEvent();
                    }
                    else if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
                    {
                        ShowImportedAssetContextMenu(
                            onRename: () => RenameImportedCharacterRequested?.Invoke(captured),
                            onLocate: () => LocateImportedCharacterRequested?.Invoke(captured),
                            onRemove: () => RemoveImportedCharacterRequested?.Invoke(captured),
                            extraLabel: fileExists ? Loc.T("browser.ctx_remap_bones") : null,
                            onExtra: fileExists ? () => RemapImportedCharacterRequested?.Invoke(captured) : null);
                        card.AcceptEvent();
                    }
                };

                var vbox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass };
                card.AddChild(vbox);

                var top = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass };
                vbox.AddChild(top);

                var titleText = fileExists ? record.DisplayName : $"{record.DisplayName} (Missing)";
            var charTitleLbl = new Label
                {
                    Text = titleText,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    ClipText = true,
                    MouseFilter = MouseFilterEnum.Ignore
                };
                if (!fileExists)
                    charTitleLbl.ThemeTypeVariation = WorkspaceThemeVariations.WarningLabel;
                else if (string.Equals(_selectedItemId, record.Id, StringComparison.Ordinal))
                    charTitleLbl.ThemeTypeVariation = WorkspaceThemeVariations.AccentLabel;
                top.AddChild(charTitleLbl);

                if (fileExists)
                {
                    var applyBtn = new Button
                    {
                        Text = Loc.T("browser.apply_char"),
                        TooltipText = Loc.T("browser.apply_char_tooltip")
                    };
                    applyBtn.Pressed += () => ApplyImportedCharacterRequested?.Invoke(captured);
                    top.AddChild(applyBtn);

                    var spawnBtn = new Button
                    {
                        Text = "+",
                        TooltipText = Loc.T("browser.spawn_char_tooltip")
                    };
                    spawnBtn.Pressed += () => SpawnImportedCharacterRequested?.Invoke(captured);
                    top.AddChild(spawnBtn);
                }
                else
                {
                    var locateBtn = new Button
                    {
                        Text = Loc.T("browser.locate_btn"),
                        TooltipText = Loc.T("browser.locate_char_tooltip")
                    };
                    locateBtn.Pressed += () => LocateImportedCharacterRequested?.Invoke(captured);
                    top.AddChild(locateBtn);
                }

                var removeBtn = new Button
                {
                    Text = "x",
                    TooltipText = Loc.T("browser.remove_char_tooltip")
                };
                removeBtn.Pressed += () => RemoveImportedCharacterRequested?.Invoke(captured);
                top.AddChild(removeBtn);

                var formatPart = string.IsNullOrWhiteSpace(record.FormatLabel)
                    ? Path.GetExtension(record.FilePath).TrimStart('.').ToUpperInvariant()
                    : record.FormatLabel;
                var scalePart = MathF.Abs(record.Scale - 1.0f) > 0.005f ? $"  •  {record.Scale:0.00}x" : string.Empty;
                var remapPart = record.BoneMappingOverrides is { Count: > 0 }
                    ? $"  •  {Loc.Format("bone_remap.card_badge", record.BoneMappingOverrides.Count)}"
                    : string.Empty;
                var detailLabel = new Label
                {
                    Text = $"{formatPart}{scalePart}{remapPart}  •  {Path.GetFileName(record.FilePath)}",
                    ClipText = true,
                    TooltipText = record.FilePath,
                    ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel,
                    MouseFilter = MouseFilterEnum.Ignore
                };
                vbox.AddChild(detailLabel);

                _listBox.AddChild(card);
            }

            if (chars.Length > 0)
            {
                _listBox.AddChild(new Label
                {
                    Text = Loc.T("browser.pack_chars_header"),
                    ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
                });
            }
        }

        foreach (var asset in chars)
        {
            var captured = asset;
            var card = CreateCardShell();
            card.GuiInput += @event =>
            {
                if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
                {
                    PreviewCharacter(captured);
                    card.AcceptEvent();
                }
            };

            var vbox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass };
            card.AddChild(vbox);

            var top = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass };
            vbox.AddChild(top);

            var charNameLbl = new Label
            {
                Text = asset.Entry.DisplayName,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                ClipText = true,
                MouseFilter = MouseFilterEnum.Ignore
            };
            if (string.Equals(_selectedItemId, asset.Id, StringComparison.Ordinal))
                charNameLbl.ThemeTypeVariation = WorkspaceThemeVariations.AccentLabel;
            top.AddChild(charNameLbl);

            var applyBtn = new Button
            {
                Text = Loc.T("browser.apply_char"),
                TooltipText = Loc.T("browser.apply_char_tooltip")
            };
            applyBtn.Pressed += () => ApplyCharacterToActiveRequested?.Invoke(captured);
            top.AddChild(applyBtn);

            var spawnBtn = new Button
            {
                Text = "+",
                TooltipText = Loc.T("browser.spawn_char_tooltip")
            };
            spawnBtn.Pressed += () => SpawnCharacterTrackRequested?.Invoke(captured);
            top.AddChild(spawnBtn);

            if (!string.IsNullOrWhiteSpace(asset.Entry.Description))
            {
                vbox.AddChild(new Label
                {
                    Text = asset.Entry.Description,
                    AutowrapMode = TextServer.AutowrapMode.WordSmart,
                    ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel,
                    MouseFilter = MouseFilterEnum.Ignore
                });
            }

            _listBox.AddChild(card);
        }
    }

    private void PopulatePropsList(string query)
    {
        var importRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var importPropBtn = new Button
        {
            Text = Loc.T("browser.import_prop_btn"),
            TooltipText = Loc.T("browser.import_prop_tooltip"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        importPropBtn.Pressed += () => ImportPropModelRequested?.Invoke();
        importRow.AddChild(importPropBtn);

        var importSceneryBtn = new Button
        {
            Text = Loc.T("browser.import_scenery_btn"),
            TooltipText = Loc.T("browser.import_scenery_tooltip"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        importSceneryBtn.Pressed += () => ImportSceneryModelRequested?.Invoke();
        importRow.AddChild(importSceneryBtn);

        var importFolderBtn = new Button
        {
            Text = Loc.T("browser.add_folder_btn"),
            TooltipText = Loc.T("browser.import_prop_folder_tooltip"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        importFolderBtn.Pressed += () => ImportPropFolderRequested?.Invoke();
        importRow.AddChild(importFolderBtn);
        _listBox.AddChild(importRow);

        var importedProps = _userProps is not null
            ? _userProps.Entries
                .Where(p => string.IsNullOrEmpty(query) ||
                            p.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                            p.FilePath.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                            p.Role.ToString().Contains(query, StringComparison.OrdinalIgnoreCase))
                .ToArray()
            : Array.Empty<ImportedPropRecord>();

        if (importedProps.Length > 0)
        {
            _listBox.AddChild(new Label
            {
                Text = Loc.Format("browser.imported_props_header", importedProps.Length),
                ThemeTypeVariation = WorkspaceThemeVariations.AccentLabel
            });

            foreach (var record in importedProps)
            {
                var captured = record;
                var fileExists = File.Exists(record.FilePath);
                var card = CreateCardShell();
                card.GuiInput += @event =>
                {
                    if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
                    {
                        PreviewImportedProp(captured);
                        card.AcceptEvent();
                    }
                    else if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
                    {
                        ShowImportedAssetContextMenu(
                            onRename: () => RenameImportedPropRequested?.Invoke(captured),
                            onLocate: () => LocateImportedPropRequested?.Invoke(captured),
                            onRemove: () => RemoveImportedPropRequested?.Invoke(captured));
                        card.AcceptEvent();
                    }
                };

                var vbox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass };
                card.AddChild(vbox);

                var top = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass };
                vbox.AddChild(top);

                var titleText = fileExists ? record.DisplayName : $"{record.DisplayName} (Missing)";
            var charTitleLbl = new Label
                {
                    Text = titleText,
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    ClipText = true,
                    MouseFilter = MouseFilterEnum.Ignore
                };
                if (!fileExists)
                    charTitleLbl.ThemeTypeVariation = WorkspaceThemeVariations.WarningLabel;
                else if (string.Equals(_selectedItemId, record.Id, StringComparison.Ordinal))
                    charTitleLbl.ThemeTypeVariation = WorkspaceThemeVariations.AccentLabel;
                top.AddChild(charTitleLbl);

                if (fileExists)
                {
                    var spawnPropBtn = new Button
                    {
                        Text = Loc.T("browser.spawn_prop_btn"),
                        TooltipText = Loc.T("browser.spawn_prop_tooltip")
                    };
                    spawnPropBtn.Pressed += () => SpawnImportedPropRequested?.Invoke(captured);
                    top.AddChild(spawnPropBtn);

                    var spawnSceneryBtn = new Button
                    {
                        Text = Loc.T("browser.spawn_scenery_btn"),
                        TooltipText = Loc.T("browser.spawn_scenery_tooltip")
                    };
                    spawnSceneryBtn.Pressed += () => SpawnImportedSceneryRequested?.Invoke(captured);
                    top.AddChild(spawnSceneryBtn);
                }
                else
                {
                    var locateBtn = new Button
                    {
                        Text = Loc.T("browser.locate_btn"),
                        TooltipText = Loc.T("browser.locate_prop_tooltip")
                    };
                    locateBtn.Pressed += () => LocateImportedPropRequested?.Invoke(captured);
                    top.AddChild(locateBtn);
                }

                var removeBtn = new Button
                {
                    Text = "x",
                    TooltipText = Loc.T("browser.remove_prop_tooltip")
                };
                removeBtn.Pressed += () => RemoveImportedPropRequested?.Invoke(captured);
                top.AddChild(removeBtn);

                var formatPart = string.IsNullOrWhiteSpace(record.FormatLabel)
                    ? Path.GetExtension(record.FilePath).TrimStart('.').ToUpperInvariant()
                    : record.FormatLabel;
                var rolePart = record.Role == ImportedPropRole.Scenery ? "Scenery" : "Prop";
                vbox.AddChild(new Label
                {
                    Text = $"{rolePart} • {formatPart} • {Path.GetFileName(record.FilePath)}",
                    ClipText = true,
                    TooltipText = record.FilePath,
                    ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel,
                    MouseFilter = MouseFilterEnum.Ignore
                });

                _listBox.AddChild(card);
            }

            _listBox.AddChild(new Label
            {
                Text = Loc.T("browser.builtin_props_header"),
                ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
            });
        }

        (ScenePropKind Kind, string Name, string Desc)[] presets =
        [
            (ScenePropKind.Chair, "Studio Chair", "Seat interaction anchor for 'Walk to Chair & Sit' + Contact IK."),
            (ScenePropKind.Stool, "Bar Stool", "High seat anchor (0.68m) for seated height-compensated Contact IK."),
            (ScenePropKind.Table, "Studio Table", "Tabletop surface with front standing/hand interaction anchor."),
            (ScenePropKind.Door, "Doorway", "Door frame + handle interaction anchor."),
            (ScenePropKind.Couch, "Studio Couch", "Deformable 2-seater sofa with dual seat anchors and weight-driven cushion indentation."),
            (ScenePropKind.Bed, "Studio Bed", "Deformable mattress & pillows responding to sitting, lying, or ragdoll contact."),
            (ScenePropKind.Cushion, "Floor Cushion", "Plush memory-foam floor cushion deforming under character weight and proximity."),
            (ScenePropKind.LiquidSurface, "Water / Liquid Surface", "Deterministic Gerstner wave surface with character-proximity ripples, cel/lava presets & Cycles transmission."),
            (ScenePropKind.SphLiquidVolume, "3D SPH Liquid Volume", "Deterministic 3D WCSPH fluid droplets powered by the native C++ GDExtension solver (with managed C# fallback) and actor collision splashing.")
        ];

        foreach (var (kind, name, desc) in presets)
        {
            if (!string.IsNullOrEmpty(query) &&
                !name.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !desc.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var capturedKind = kind;
            var card = CreateCardShell();
            card.GuiInput += @event =>
            {
                if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
                {
                    PreviewProp(capturedKind, name);
                    card.AcceptEvent();
                }
            };

            var vbox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass };
            card.AddChild(vbox);

            var top = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass };
            vbox.AddChild(top);
            top.AddChild(new Label { Text = name, SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });

            var addBtn = new Button { Text = Loc.T("browser.add_prop") };
            addBtn.Pressed += () => AddPropRequested?.Invoke(capturedKind);
            top.AddChild(addBtn);

            vbox.AddChild(new Label
            {
                Text = desc,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel,
                MouseFilter = MouseFilterEnum.Ignore
            });

            _listBox.AddChild(card);
        }

        (ModularRender.Core.Physics.ParticleVfxPreset Preset, string Name, string Desc)[] vfxPresets =
        [
            (ModularRender.Core.Physics.ParticleVfxPreset.Rain, Loc.T("particles.preset_rain"), Loc.T("particles.browser_desc_rain")),
            (ModularRender.Core.Physics.ParticleVfxPreset.Snow, Loc.T("particles.preset_snow"), Loc.T("particles.browser_desc_snow")),
            (ModularRender.Core.Physics.ParticleVfxPreset.DustMotes, Loc.T("particles.preset_dust"), Loc.T("particles.browser_desc_dust")),
            (ModularRender.Core.Physics.ParticleVfxPreset.Sparks, Loc.T("particles.preset_sparks"), Loc.T("particles.browser_desc_sparks")),
            (ModularRender.Core.Physics.ParticleVfxPreset.FogSmokeCards, Loc.T("particles.preset_fog"), Loc.T("particles.browser_desc_fog"))
        ];

        foreach (var (preset, name, desc) in vfxPresets)
        {
            if (!string.IsNullOrEmpty(query) &&
                !name.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !desc.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !"particle vfx emitter".Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var capturedPreset = preset;
            var card = CreateCardShell();
            card.GuiInput += @event =>
            {
                if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
                {
                    PreviewParticleEmitter(capturedPreset, name);
                    card.AcceptEvent();
                }
            };

            var vbox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass };
            card.AddChild(vbox);

            var top = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass };
            vbox.AddChild(top);
            top.AddChild(new Label { Text = name, SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });

            var addBtn = new Button { Text = Loc.T("browser.add_prop") };
            addBtn.Pressed += () => AddParticleEmitterRequested?.Invoke(capturedPreset);
            top.AddChild(addBtn);

            vbox.AddChild(new Label
            {
                Text = desc,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel,
                MouseFilter = MouseFilterEnum.Ignore
            });

            _listBox.AddChild(card);
        }
    }

    private void PopulatePacksList(string query)
    {
        var actionsRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var createBtn = new Button
        {
            Text = Loc.T("browser.open_pack_creator"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        createBtn.Pressed += () => OpenPackCreatorRequested?.Invoke();
        actionsRow.AddChild(createBtn);

        var importBtn = new Button
        {
            Text = Loc.T("browser.import_pack"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        importBtn.Pressed += () => ImportPackRequested?.Invoke();
        actionsRow.AddChild(importBtn);

        var importFolderBtn = new Button
        {
            Text = Loc.T("browser.add_folder_btn"),
            TooltipText = Loc.T("browser.import_packs_folder_dir_tooltip"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        importFolderBtn.Pressed += () => ImportPackFolderRequested?.Invoke();
        actionsRow.AddChild(importFolderBtn);
        _listBox.AddChild(actionsRow);

        var rememberedByPackId = new Dictionary<string, ImportedPackRecord>(StringComparer.Ordinal);
        if (_userPacks is not null)
        {
            foreach (var entry in _userPacks.Entries)
                rememberedByPackId.TryAdd(entry.PackId, entry);
        }

        foreach (var pack in _library.Packs.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrEmpty(query) &&
                !pack.Name.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !pack.PackId.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var isBuiltin = _builtinPackIds is not null && _builtinPackIds.Contains(pack.PackId);
            rememberedByPackId.TryGetValue(pack.PackId, out var remembered);

            var card = CreateCardShell();
            var vbox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            card.AddChild(vbox);

            var top = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            vbox.AddChild(top);

            top.AddChild(new Label
            {
                Text = $"{pack.Name}  v{pack.Version}",
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                ClipText = true
            });

            if (!isBuiltin && remembered is not null)
            {
                var capturedRecord = remembered;
                card.GuiInput += @event =>
                {
                    if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
                    {
                        ShowImportedAssetContextMenu(
                            onRename: () => RenameImportedPackRequested?.Invoke(capturedRecord),
                            onLocate: () => LocateImportedPackRequested?.Invoke(capturedRecord),
                            onRemove: () => RemoveImportedPackRequested?.Invoke(capturedRecord));
                        card.AcceptEvent();
                    }
                };

                var removeBtn = new Button
                {
                    Text = "x",
                    TooltipText = Loc.T("browser.remove_pack_tooltip")
                };
                removeBtn.Pressed += () => RemoveImportedPackRequested?.Invoke(capturedRecord);
                top.AddChild(removeBtn);
            }

            vbox.AddChild(new Label
            {
                Text = Loc.Format("browser.pack_meta_line", pack.PackId, pack.Animations.Count, pack.Characters.Count, pack.License ?? Loc.T("common.custom")),
                ThemeTypeVariation = WorkspaceThemeVariations.AccentLabel,
                ClipText = true
            });
            if (remembered is not null)
            {
                vbox.AddChild(new Label
                {
                    Text = Loc.Format("browser.remembered_file", Path.GetFileName(remembered.FilePath)),
                    TooltipText = remembered.FilePath,
                    ClipText = true,
                    ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
                });
            }
            if (!string.IsNullOrWhiteSpace(pack.Description))
            {
                vbox.AddChild(new Label
                {
                    Text = pack.Description,
                    AutowrapMode = TextServer.AutowrapMode.WordSmart,
                    ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
                });
            }

            _listBox.AddChild(card);
        }

        // Surface any remembered imported packs whose archive file is currently missing on disk.
        if (_userPacks is not null)
        {
            foreach (var record in _userPacks.Entries)
            {
                if (_library.Packs.ContainsKey(record.PackId))
                    continue;
                if (!string.IsNullOrEmpty(query) &&
                    !record.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !record.PackId.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var capturedRecord = record;
                var card = CreateCardShell();
                card.GuiInput += @event =>
                {
                    if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
                    {
                        ShowImportedAssetContextMenu(
                            onRename: () => RenameImportedPackRequested?.Invoke(capturedRecord),
                            onLocate: () => LocateImportedPackRequested?.Invoke(capturedRecord),
                            onRemove: () => RemoveImportedPackRequested?.Invoke(capturedRecord));
                        card.AcceptEvent();
                    }
                };
                var vbox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                card.AddChild(vbox);

                var top = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                vbox.AddChild(top);

                top.AddChild(new Label
                {
                    Text = Loc.Format("browser.missing_label", record.DisplayName),
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    ClipText = true,
                    ThemeTypeVariation = WorkspaceThemeVariations.WarningLabel
                });

                var locateBtn = new Button
                {
                    Text = Loc.T("browser.locate_btn"),
                    TooltipText = Loc.T("browser.locate_pack_tooltip")
                };
                locateBtn.Pressed += () => LocateImportedPackRequested?.Invoke(capturedRecord);
                top.AddChild(locateBtn);

                var removeBtn = new Button
                {
                    Text = "x",
                    TooltipText = Loc.T("browser.forget_pack_tooltip")
                };
                removeBtn.Pressed += () => RemoveImportedPackRequested?.Invoke(capturedRecord);
                top.AddChild(removeBtn);

                vbox.AddChild(new Label
                {
                    Text = $"{record.PackId} • {record.FilePath}",
                    ClipText = true,
                    TooltipText = record.FilePath,
                    ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
                });

                _listBox.AddChild(card);
            }
        }
    }

    private void PopulatePrefabsList(string query)
    {
        var actionsRow = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        actionsRow.AddThemeConstantOverride("separation", 4);

        var saveBtn = new Button
        {
            Text = Loc.T("browser.save_prefab_btn"),
            TooltipText = Loc.T("browser.save_prefab_tooltip"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        saveBtn.Pressed += () => SaveScenePrefabRequested?.Invoke();
        actionsRow.AddChild(saveBtn);

        var importBtn = new Button
        {
            Text = Loc.T("browser.import_prefab_btn"),
            TooltipText = Loc.T("browser.import_prefab_tooltip"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        importBtn.Pressed += () => ImportScenePrefabRequested?.Invoke();
        actionsRow.AddChild(importBtn);
        _listBox.AddChild(actionsRow);

        var filterRow = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        AddPrefabKindFilterButton(filterRow, null, Loc.T("browser.prefab_filter_all"));
        AddPrefabKindFilterButton(filterRow, ScenePrefabKind.SceneLayout, Loc.T("browser.prefab_filter_layouts"));
        AddPrefabKindFilterButton(filterRow, ScenePrefabKind.ShotPreset, Loc.T("browser.prefab_filter_shots"));
        AddPrefabKindFilterButton(filterRow, ScenePrefabKind.CharacterPosePreset, Loc.T("browser.prefab_filter_poses"));
        _listBox.AddChild(filterRow);

        var shownAny = false;

        // 1. User-saved prefabs
        if (_userPrefabs is not null && _userPrefabs.Entries.Count > 0)
        {
            var matchingUser = _userPrefabs.Entries
                .Where(p => MatchesPrefabFilter(p, query))
                .ToArray();

            if (matchingUser.Length > 0)
            {
                shownAny = true;
                _listBox.AddChild(new Label
                {
                    Text = Loc.Format("browser.user_prefabs_header", matchingUser.Length),
                    ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
                });

                foreach (var prefab in matchingUser)
                    _listBox.AddChild(CreatePrefabCard(prefab));
            }
        }

        // 2. Built-in studio prefabs
        var matchingBuiltins = BuiltInScenePrefabs.All
            .Where(p => MatchesPrefabFilter(p, query))
            .ToArray();

        if (matchingBuiltins.Length > 0)
        {
            shownAny = true;
            _listBox.AddChild(new Label
            {
                Text = Loc.Format("browser.builtin_prefabs_header", matchingBuiltins.Length),
                ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
            });

            foreach (var prefab in matchingBuiltins)
                _listBox.AddChild(CreatePrefabCard(prefab));
        }

        if (!shownAny)
        {
            _listBox.AddChild(new Label
            {
                Text = Loc.T("browser.no_matches"),
                ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
            });
        }
    }

    private void AddPrefabKindFilterButton(Control parent, ScenePrefabKind? kind, string label)
    {
        var btn = new Button
        {
            Text = label,
            ToggleMode = true,
            ButtonPressed = _selectedPrefabKindFilter == kind,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        btn.Pressed += () =>
        {
            _selectedPrefabKindFilter = kind;
            RebuildAssetList();
        };
        parent.AddChild(btn);
    }

    private bool MatchesPrefabFilter(ScenePrefabDocument prefab, string query)
    {
        if (_selectedPrefabKindFilter is ScenePrefabKind requiredKind && prefab.Kind != requiredKind)
            return false;

        if (string.IsNullOrEmpty(query))
            return true;

        return prefab.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               (prefab.Description?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
               (prefab.Category?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
               prefab.Tags.Any(t => t.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
               prefab.BuildContentsSummary().Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private PanelContainer CreatePrefabCard(ScenePrefabDocument prefab)
    {
        var captured = prefab;
        var card = CreateCardShell();
        card.TooltipText = string.IsNullOrWhiteSpace(prefab.Description)
            ? prefab.BuildContentsSummary()
            : $"{prefab.Description}\n\n{prefab.BuildContentsSummary()}";

        card.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
            {
                PreviewScenePrefab(captured);
                card.AcceptEvent();
            }
            else if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
            {
                ShowPrefabContextMenu(captured);
                card.AcceptEvent();
            }
        };

        var vbox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        vbox.AddThemeConstantOverride("separation", 3);
        card.AddChild(vbox);

        var top = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        top.AddThemeConstantOverride("separation", 4);
        vbox.AddChild(top);

        var kindTag = prefab.Kind switch
        {
            ScenePrefabKind.SceneLayout => Loc.T("browser.prefab_badge_layout"),
            ScenePrefabKind.ShotPreset => Loc.T("browser.prefab_badge_shot"),
            _ => Loc.T("browser.prefab_badge_pose")
        };

        top.AddChild(new Label
        {
            Text = $"[{kindTag}] {prefab.Name}",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        });

        switch (prefab.Kind)
        {
            case ScenePrefabKind.SceneLayout:
            {
                var mergeBtn = new Button
                {
                    Text = Loc.T("browser.prefab_apply_btn"),
                    TooltipText = Loc.T("browser.prefab_apply_layout_tooltip")
                };
                mergeBtn.Pressed += () => ApplyScenePrefabRequested?.Invoke(captured, ScenePrefabApplyMode.Merge);
                top.AddChild(mergeBtn);

                var replaceBtn = new Button
                {
                    Text = Loc.T("browser.prefab_replace_btn"),
                    TooltipText = Loc.T("browser.prefab_replace_layout_tooltip")
                };
                replaceBtn.Pressed += () => ApplyScenePrefabRequested?.Invoke(captured, ScenePrefabApplyMode.ReplaceMatchingSections);
                top.AddChild(replaceBtn);
                break;
            }
            case ScenePrefabKind.ShotPreset:
            {
                var insertBtn = new Button
                {
                    Text = Loc.T("browser.prefab_insert_shot_btn"),
                    TooltipText = Loc.T("browser.prefab_insert_shot_tooltip")
                };
                insertBtn.Pressed += () => ApplyScenePrefabRequested?.Invoke(captured, ScenePrefabApplyMode.InsertAtPlayhead);
                top.AddChild(insertBtn);

                var replaceBtn = new Button
                {
                    Text = Loc.T("browser.prefab_replace_btn"),
                    TooltipText = Loc.T("browser.prefab_replace_shot_tooltip")
                };
                replaceBtn.Pressed += () => ApplyScenePrefabRequested?.Invoke(captured, ScenePrefabApplyMode.ReplaceCameraTrack);
                top.AddChild(replaceBtn);
                break;
            }
            case ScenePrefabKind.CharacterPosePreset:
            {
                var applyBtn = new Button
                {
                    Text = Loc.T("browser.prefab_apply_btn"),
                    TooltipText = Loc.T("browser.prefab_apply_pose_tooltip")
                };
                applyBtn.Pressed += () => ApplyScenePrefabRequested?.Invoke(captured, ScenePrefabApplyMode.ApplyToActiveCharacter);
                top.AddChild(applyBtn);

                var spawnBtn = new Button
                {
                    Text = Loc.T("browser.prefab_spawn_pose_btn"),
                    TooltipText = Loc.T("browser.prefab_spawn_pose_tooltip")
                };
                spawnBtn.Pressed += () => ApplyScenePrefabRequested?.Invoke(captured, ScenePrefabApplyMode.SpawnNewCharacter);
                top.AddChild(spawnBtn);
                break;
            }
        }

        if (!prefab.IsBuiltIn)
        {
            var removeBtn = new Button
            {
                Text = "x",
                TooltipText = Loc.T("browser.remove_prefab_tooltip")
            };
            removeBtn.Pressed += () => RemoveScenePrefabRequested?.Invoke(captured);
            top.AddChild(removeBtn);
        }

        var metaParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(prefab.Category))
            metaParts.Add(prefab.Category);
        metaParts.Add(prefab.BuildContentsSummary());
        vbox.AddChild(new Label
        {
            Text = string.Join(" • ", metaParts),
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        });

        return card;
    }

    private void ShowPrefabContextMenu(ScenePrefabDocument prefab)
    {
        _assetContextMenu.Clear();
        _assetContextActions.Clear();

        if (!prefab.IsBuiltIn)
        {
            _assetContextMenu.AddItem(Loc.T("browser.ctx_rename"), 1);
            _assetContextActions[1] = () => RenameScenePrefabRequested?.Invoke(prefab);
        }

        _assetContextMenu.AddItem(Loc.T("browser.ctx_duplicate_prefab"), 2);
        _assetContextActions[2] = () => DuplicateScenePrefabRequested?.Invoke(prefab);

        _assetContextMenu.AddItem(Loc.T("browser.ctx_export_prefab"), 3);
        _assetContextActions[3] = () => ExportScenePrefabRequested?.Invoke(prefab);

        if (!prefab.IsBuiltIn)
        {
            _assetContextMenu.AddSeparator();
            _assetContextMenu.AddItem(Loc.T("browser.ctx_remove"), 4);
            _assetContextActions[4] = () => RemoveScenePrefabRequested?.Invoke(prefab);
        }

        WorkspaceContextMenuHelper.ShowAtCursor(_assetContextMenu, this);
    }

    private void PreviewScenePrefab(ScenePrefabDocument prefab)
    {
        _selectedItemId = prefab.PrefabId;
        _previewCaption.Text = Loc.Format("browser.preview_prefab", prefab.Name, prefab.BuildContentsSummary());
        if (_isHeadless)
            return;

        if (prefab.Kind == ScenePrefabKind.CharacterPosePreset &&
            prefab.CharacterPose?.PrimaryAnimationId is string animId &&
            _library.TryGetAnimation(animId, out var anim) &&
            anim is not null)
        {
            PreviewAnimation(anim);
            _previewCaption.Text = Loc.Format("browser.preview_prefab", prefab.Name, prefab.BuildContentsSummary());
            return;
        }

        if (prefab.Kind == ScenePrefabKind.SceneLayout &&
            prefab.SceneLayout is { IncludeProps: true, Props.Count: > 0 } layout)
        {
            var firstProp = layout.Props[0];
            if (firstProp.Kind == ScenePropKind.CustomMesh &&
                !string.IsNullOrWhiteSpace(firstProp.CustomAssetPath) &&
                File.Exists(firstProp.CustomAssetPath))
            {
                PreviewImportedProp(new ImportedPropRecord
                {
                    Id = firstProp.PropId,
                    DisplayName = firstProp.DisplayName,
                    FilePath = firstProp.CustomAssetPath
                });
            }
            else if (firstProp.Kind != ScenePropKind.LiquidCache)
            {
                PreviewProp(firstProp.Kind, firstProp.DisplayName);
            }
            else
            {
                ClearPreviewRig();
                ClearPreviewProp();
            }

            _previewCaption.Text = Loc.Format("browser.preview_prefab", prefab.Name, prefab.BuildContentsSummary());
            return;
        }

        ClearPreviewRig();
        ClearPreviewProp();
    }

    private void PreviewAnimation(ModularAnimation anim)
    {
        _selectedItemId = anim.Id;
        _previewCaption.Text = Loc.Format("browser.preview_anim", anim.GroupId, anim.EffectiveDisplayName);
        if (_isHeadless)
            return;

        ClearPreviewProp();
        SetPreviewFraming(distance: 2.65f, targetY: 0.92f, heightY: 1.32f);
        EnsurePreviewRig(ResolveDefaultPreviewCharacterPath());
        if (_previewRig is null || _previewPlayer is null)
            return;

        var tempGraph = new SceneFlowGraph("preview_graph");
        tempGraph.AddNode(new SceneFlowNode
        {
            NodeId = "p0",
            AnimationId = anim.Id,
            Parameters = new NodeParameters
            {
                LoopCount = anim.Loop ? 2 : 1,
                MotionModeOverride = MotionMode.InPlace
            }
        });
        tempGraph.SetEntryNode("p0");

        var compat = CompatibilityGraph.Build(_library);
        var compiled = SceneGraphCompiler.Compile(tempGraph, _library, compat, _clipMetadataProvider);
        _previewTrack = compiled.HasErrors ? null : compiled;
        _previewPlayer.SetTrack(_previewTrack);
        _previewTime = 0f;
        if (_previewTrack is not null)
            _previewPlayer.ApplyTime(0f);
    }

    private void PreviewImportedCharacter(ImportedCharacterRecord record)
    {
        _selectedItemId = record.Id;
        if (!File.Exists(record.FilePath))
        {
            _previewCaption.Text = Loc.Format("browser.preview_missing", Path.GetFileName(record.FilePath));
            return;
        }

        var formatSuffix = string.IsNullOrWhiteSpace(record.FormatLabel) ? "Imported" : record.FormatLabel;
        _previewCaption.Text = Loc.Format("browser.preview_char", record.DisplayName, formatSuffix);
        if (_isHeadless)
            return;

        ClearPreviewProp();
        SetPreviewFraming(distance: 2.65f, targetY: 0.92f, heightY: 1.32f);
        EnsurePreviewRig(record.FilePath);
        if (_previewRig is null || _previewPlayer is null)
            return;

        var safeScale = Math.Clamp(record.Scale, 0.05f, 10.0f);
        _previewRig.RootNode.Scale = new Vector3(safeScale, safeScale, safeScale);

        if (_library.TryGetAnimation("builtin_starter/idle:stand_relaxed", out var idle) && idle is not null)
        {
            var tempGraph = new SceneFlowGraph("preview_imported_char_idle");
            tempGraph.AddNode(new SceneFlowNode { NodeId = "p0", AnimationId = idle.Id });
            tempGraph.SetEntryNode("p0");
            var compiled = SceneGraphCompiler.Compile(tempGraph, _library, CompatibilityGraph.Build(_library), _clipMetadataProvider);
            _previewTrack = compiled.HasErrors ? null : compiled;
            _previewPlayer.SetTrack(_previewTrack);
            _previewTime = 0f;
            if (_previewTrack is not null)
                _previewPlayer.ApplyTime(0f);
        }
    }

    private void PreviewCharacter(PackCharacterAsset asset)
    {
        _selectedItemId = asset.Id;
        _previewCaption.Text = Loc.Format("browser.preview_char", asset.Entry.DisplayName, asset.PackName);
        if (_isHeadless)
            return;

        ClearPreviewProp();
        SetPreviewFraming(distance: 2.65f, targetY: 0.92f, heightY: 1.32f);
        string? resolved = null;
        if (_assetResolver.TryResolveFilePath(asset.PackId, asset.Entry.File, out var found) && File.Exists(found))
            resolved = found;
        else if (File.Exists(asset.Entry.File))
            resolved = asset.Entry.File;

        if (resolved is null)
            return;

        EnsurePreviewRig(resolved);
        if (_previewRig is null || _previewPlayer is null)
            return;

        _previewRig.RootNode.Scale = Vector3.One;

        // Play relaxed stand idle if available so the character breathes gently on the turntable.
        if (_library.TryGetAnimation("builtin_starter/idle:stand_relaxed", out var idle) && idle is not null)
        {
            var tempGraph = new SceneFlowGraph("preview_char_idle");
            tempGraph.AddNode(new SceneFlowNode { NodeId = "p0", AnimationId = idle.Id });
            tempGraph.SetEntryNode("p0");
            var compiled = SceneGraphCompiler.Compile(tempGraph, _library, CompatibilityGraph.Build(_library), _clipMetadataProvider);
            _previewTrack = compiled.HasErrors ? null : compiled;
            _previewPlayer.SetTrack(_previewTrack);
            _previewTime = 0f;
            if (_previewTrack is not null)
                _previewPlayer.ApplyTime(0f);
        }
    }

    private void PreviewImportedProp(ImportedPropRecord record)
    {
        _selectedItemId = record.Id;
        if (!File.Exists(record.FilePath))
        {
            _previewCaption.Text = Loc.Format("browser.preview_missing", Path.GetFileName(record.FilePath));
            return;
        }

        var roleTag = record.Role == ImportedPropRole.Scenery ? "Scenery" : "Prop";
        _previewCaption.Text = $"{roleTag}: {record.DisplayName}";
        if (_isHeadless)
            return;

        ClearPreviewRig();
        ClearPreviewProp();

        var holder = PropStageController.BuildCustomMeshPreviewNode(record.FilePath, out var localBounds);
        var maxExtent = MathF.Max(localBounds.Size.X, MathF.Max(localBounds.Size.Y, localBounds.Size.Z));
        var normScale = maxExtent > 1e-4f ? 1.4f / maxExtent : 1f;
        var center = localBounds.Position + (localBounds.Size * 0.5f);
        holder.Scale = Vector3.One * normScale;
        holder.Position = new Vector3(
            -center.X * normScale,
            -localBounds.Position.Y * normScale,
            -center.Z * normScale);
        _previewStageRoot.AddChild(holder);
        _previewPropNode = holder;

        var previewHeight = Math.Clamp(localBounds.Size.Y * normScale, 0.35f, 1.8f);
        SetPreviewFraming(distance: 2.35f, targetY: previewHeight * 0.5f, heightY: (previewHeight * 0.5f) + 0.45f);
    }

    private void PreviewParticleEmitter(ModularRender.Core.Physics.ParticleVfxPreset preset, string displayName)
    {
        _selectedItemId = $"vfx:{preset}";
        _previewCaption.Text = Loc.Format("browser.preview_prop_preset", displayName);
        if (_isHeadless)
            return;

        ClearPreviewRig();
        ClearPreviewProp();

        var prop = SceneProp.CreateParticleEmitter("preview_vfx", preset, SceneTransform.Identity, displayName);
        var holder = PropStageController.BuildPropPreviewNode(prop);
        _previewStageRoot.AddChild(holder);
        _previewPropNode = holder;
        SetPreviewFraming(distance: 2.9f, targetY: 0.72f, heightY: 1.25f);
    }

    private void PreviewProp(ScenePropKind kind, string displayName)
    {
        _selectedItemId = $"prop:{kind}";
        _previewCaption.Text = Loc.Format("browser.preview_prop_preset", displayName);
        if (_isHeadless)
            return;

        ClearPreviewRig();
        ClearPreviewProp();

        var prop = SceneProp.CreatePreset("preview_prop", kind, SceneTransform.Identity, displayName);
        var holder = PropStageController.BuildPropPreviewNode(prop);
        _previewStageRoot.AddChild(holder);
        _previewPropNode = holder;

        switch (kind)
        {
            case ScenePropKind.Door:
                SetPreviewFraming(distance: 3.1f, targetY: 1.05f, heightY: 1.50f);
                break;
            case ScenePropKind.Couch:
                SetPreviewFraming(distance: 2.9f, targetY: 0.45f, heightY: 1.15f);
                break;
            case ScenePropKind.Bed:
                SetPreviewFraming(distance: 3.4f, targetY: 0.50f, heightY: 1.45f);
                break;
            case ScenePropKind.Cushion:
                SetPreviewFraming(distance: 1.6f, targetY: 0.20f, heightY: 0.65f);
                break;
            case ScenePropKind.Table:
                SetPreviewFraming(distance: 2.4f, targetY: 0.45f, heightY: 1.05f);
                break;
            default:
                SetPreviewFraming(distance: 2.0f, targetY: 0.48f, heightY: 0.95f);
                break;
        }
    }

    private void SetPreviewFraming(float distance, float targetY, float heightY)
    {
        _previewCameraDistance = distance;
        _previewCameraTargetY = targetY;
        _previewCameraHeightY = heightY;
        UpdatePreviewCameraTransform();
    }

    private string ResolveDefaultPreviewCharacterPath()
    {
        if (!string.IsNullOrWhiteSpace(_defaultCharacterPath) && File.Exists(_defaultCharacterPath))
            return _defaultCharacterPath;

        foreach (var ch in _library.GetAllCharacters())
        {
            if (_assetResolver.TryResolveFilePath(ch.PackId, ch.Entry.File, out var resolved) && File.Exists(resolved))
                return resolved;
        }

        if (_userCharacters is not null)
        {
            foreach (var rec in _userCharacters.Entries)
            {
                if (File.Exists(rec.FilePath))
                    return rec.FilePath;
            }
        }

        return string.Empty;
    }

    private void EnsurePreviewRig(string modelPath)
    {
        if (_previewRig is not null && string.Equals(_previewRigPath, modelPath, StringComparison.Ordinal))
            return;

        ClearPreviewRig();
        if (!File.Exists(modelPath))
            return;

        _previewRig = _rigAdapter.LoadCharacter(modelPath);
        _previewRigPath = modelPath;
        _previewStageRoot.AddChild(_previewRig.RootNode);
        _previewPlayer = new CompiledTrackPlayer(_previewRig, _rigAdapter, _assetResolver)
        {
            ManageRootTransformInternally = false
        };
    }

    private void ClearPreviewRig()
    {
        _previewTrack = null;
        _previewPlayer = null;
        _previewRigPath = null;
        if (_previewRig is not null)
        {
            if (_previewRig.RootNode.GetParent() is Node p)
                p.RemoveChild(_previewRig.RootNode);
            _previewRig.RootNode.QueueFree();
            _previewRig = null;
        }

        RequestPreviewClearFrame();
    }

    private void ClearPreviewProp()
    {
        if (_previewPropNode is not null)
        {
            if (_previewPropNode.GetParent() is Node p)
                p.RemoveChild(_previewPropNode);
            _previewPropNode.QueueFree();
            _previewPropNode = null;
        }

        RequestPreviewClearFrame();
    }

    private void OnPreviewGuiInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left } mb:
                _orbitDragging = mb.Pressed;
                break;
            case InputEventMouseMotion mm when _orbitDragging:
                _previewOrbitYaw = (_previewOrbitYaw - mm.Relative.X * 0.7f) % 360f;
                UpdatePreviewCameraTransform();
                break;
        }
    }

    private void UpdatePreviewCameraTransform()
    {
        var rad = Mathf.DegToRad(_previewOrbitYaw);
        var target = new Vector3(0f, _previewCameraTargetY, 0f);
        var camPos = new Vector3(MathF.Sin(rad) * _previewCameraDistance, _previewCameraHeightY, MathF.Cos(rad) * _previewCameraDistance);
        _previewCamera.LookAtFromPosition(camPos, target, Vector3.Up);
    }

    private static (Node3D StageRoot, Camera3D Camera) BuildPreviewStage(SubViewport viewport)
    {
        var stage = new Node3D { Name = "AssetPreviewStage" };
        viewport.AddChild(stage);

        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.11f, 0.13f, 0.17f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.75f, 0.80f, 0.90f),
            AmbientLightEnergy = 0.55f
        };
        stage.AddChild(new WorldEnvironment { Environment = env });

        var keyLight = new DirectionalLight3D { LightEnergy = 1.25f };
        keyLight.RotationDegrees = new Vector3(-38f, 35f, 0f);
        stage.AddChild(keyLight);

        var fillLight = new DirectionalLight3D { LightEnergy = 0.45f, LightColor = new Color(0.78f, 0.86f, 1.0f) };
        fillLight.RotationDegrees = new Vector3(-18f, -135f, 0f);
        stage.AddChild(fillLight);

        var disc = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.95f, BottomRadius = 1.02f, Height = 0.04f, RadialSegments = 28 },
            Position = new Vector3(0f, -0.02f, 0f),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.18f, 0.21f, 0.27f), Roughness = 0.72f }
        };
        stage.AddChild(disc);

        var camera = new Camera3D { Fov = 42f, Current = true };
        stage.AddChild(camera);
        camera.LookAtFromPosition(new Vector3(1.25f, 1.32f, 2.35f), new Vector3(0f, 0.92f, 0f), Vector3.Up);
        return (stage, camera);
    }

    private static PanelContainer CreateCardShell()
    {
        var palette = WorkspaceThemeManager.CurrentPalette;
        var card = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Stop
        };
        card.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = palette.SurfacePanel,
            BorderColor = palette.BorderSubtle,
            BorderWidthLeft = 1,
            BorderWidthRight = 1,
            BorderWidthTop = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4,
            ContentMarginLeft = 7,
            ContentMarginRight = 7,
            ContentMarginTop = 5,
            ContentMarginBottom = 5
        });
        return card;
    }

    private void ShowImportedAssetContextMenu(
        Action onRename,
        Action onLocate,
        Action onRemove,
        string? extraLabel = null,
        Action? onExtra = null)
    {
        _assetContextMenu.Clear();
        _assetContextActions.Clear();

        if (!string.IsNullOrWhiteSpace(extraLabel) && onExtra is not null)
        {
            _assetContextMenu.AddItem(extraLabel, 10);
            _assetContextActions[10] = onExtra;
            _assetContextMenu.AddSeparator();
        }

        _assetContextMenu.AddItem(Loc.T("browser.ctx_rename"), 1);
        _assetContextActions[1] = onRename;

        _assetContextMenu.AddItem(Loc.T("browser.ctx_locate"), 2);
        _assetContextActions[2] = onLocate;

        _assetContextMenu.AddSeparator();
        _assetContextMenu.AddItem(Loc.T("browser.ctx_remove"), 3);
        _assetContextActions[3] = onRemove;

        WorkspaceContextMenuHelper.ShowAtCursor(_assetContextMenu, this);
    }

    private static bool MatchesAnimationQuery(ModularAnimation anim, string query)
    {
        if (string.IsNullOrEmpty(query))
            return true;

        return anim.EffectiveDisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               anim.AnimationId.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               anim.GroupId.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               anim.Tags.Any(t => t.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    private sealed partial class DraggableBrowserCard : PanelContainer
    {
        private readonly ModularAnimation _animation;
        private readonly Action _onClick;
        private readonly Action _onDoubleClick;

        public DraggableBrowserCard(ModularAnimation animation, Action onClick, Action onDoubleClick)
        {
            _animation = animation;
            _onClick = onClick;
            _onDoubleClick = onDoubleClick;
            SizeFlagsHorizontal = SizeFlags.ExpandFill;
            MouseFilter = MouseFilterEnum.Stop;
            MouseDefaultCursorShape = CursorShape.PointingHand;

            var palette = WorkspaceThemeManager.CurrentPalette;
            AddThemeStyleboxOverride("panel", new StyleBoxFlat
            {
                BgColor = palette.SurfacePanel,
                BorderColor = palette.BorderSubtle,
                BorderWidthLeft = 1,
                BorderWidthRight = 1,
                BorderWidthTop = 1,
                BorderWidthBottom = 1,
                CornerRadiusTopLeft = 4,
                CornerRadiusTopRight = 4,
                CornerRadiusBottomLeft = 4,
                CornerRadiusBottomRight = 4,
                ContentMarginLeft = 7,
                ContentMarginRight = 7,
                ContentMarginTop = 5,
                ContentMarginBottom = 5
            });
        }

        public Action? RightClickAction { get; set; }

        public override void _GuiInput(InputEvent @event)
        {
            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } mb)
            {
                if (mb.DoubleClick)
                    _onDoubleClick();
                else
                    _onClick();
                AcceptEvent();
            }
            else if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } && RightClickAction is not null)
            {
                RightClickAction();
                AcceptEvent();
            }
        }

        public override Variant _GetDragData(Vector2 atPosition)
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            var preview = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
            preview.AddThemeStyleboxOverride("panel", new StyleBoxFlat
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
            });
            preview.AddChild(new Label
            {
                Text = $"[{_animation.GroupId}] {_animation.EffectiveDisplayName}",
                MouseFilter = MouseFilterEnum.Ignore
            });
            SetDragPreview(preview);
            return AnimationGraphController.CreateAnimationDragPayload(_animation.Id);
        }
    }
}
