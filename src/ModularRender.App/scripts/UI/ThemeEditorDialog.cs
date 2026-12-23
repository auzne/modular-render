using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.Core.Settings;

namespace ModularRender.App.UI;

/// <summary>
/// Interactive Live Theme Editor window for creating, customizing, importing, exporting,
/// and managing user-defined JSON themes (<c>*.mrtheme.json</c>) with real-time workspace preview
/// and WCAG 2.1 contrast indicators.
/// </summary>
public sealed partial class ThemeEditorDialog : Window
{
    private const int FilterCoreIndex = -2;
    private const int FilterAllIndex = -1;

    private sealed class TokenRowUi
    {
        public required WorkspaceThemeTokenDescriptor Descriptor { get; init; }
        public required PanelContainer RowPanel { get; init; }
        public required Label ModifiedDot { get; init; }
        public required ColorPickerButton PickerButton { get; init; }
        public required LineEdit HexEdit { get; init; }
        public required Button ResetButton { get; init; }
        public required string SearchHaystack { get; init; }
    }

    private readonly Func<bool> _useNativeFileDialogs;
    private readonly bool _isHeadless;

    private readonly PanelContainer _rootPanel;
    private readonly OptionButton _themeSelectOption;
    private readonly List<string> _listedThemeIds = [];
    private readonly Button _duplicateBtn;
    private readonly Button _importBtn;
    private readonly Button _exportBtn;
    private readonly Button _deleteBtn;
    private readonly Button _openFolderBtn;
    private readonly Button _reloadBtn;

    private readonly PanelContainer _builtInBanner;
    private readonly Label _builtInBannerLabel;
    private readonly Button _builtInDuplicateBtn;

    private readonly LineEdit _nameEdit;
    private readonly LineEdit _authorEdit;
    private readonly LineEdit _descriptionEdit;
    private readonly OptionButton _baseThemeOption;
    private readonly CheckBox _isLightCheck;
    private readonly CheckBox _isHighContrastCheck;
    private readonly CheckBox _livePreviewCheck;
    private readonly Label _contrastLabel;

    private readonly LineEdit _tokenSearchEdit;
    private readonly OptionButton _categoryFilterOption;
    private readonly CheckBox _modifiedOnlyCheck;
    private readonly Button _resetAllTokensBtn;
    private readonly Label _tokenCountLabel;

    private readonly ScrollContainer _tokenScroll;
    private readonly VBoxContainer _tokenListBox;
    private readonly List<TokenRowUi> _tokenRows = [];

    private readonly Label _statusLabel;
    private readonly Button _cancelBtn;
    private readonly Button _saveApplyBtn;

    private readonly Timer _previewDebounceTimer;
    private FileDialog? _fileDialog;
    private ConfirmationDialog? _deleteConfirmDialog;

    private WorkspaceThemeDefinition _draft = BuiltInWorkspaceThemes.Dark;
    private bool _draftIsUnsavedNew;
    private bool _hasUnsavedChanges;
    private bool _suppressUiEvents;
    private bool _previewPending;

    public event Action<WorkspaceThemeDefinition>? ThemeSavedAndApplied;
    public event Action<string>? ThemeDeleted;

    public ThemeEditorDialog(Func<bool>? useNativeFileDialogs = null)
    {
        _useNativeFileDialogs = useNativeFileDialogs ?? (() => true);
        _isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);

        Title = Loc.T("theme_editor.title");
        Size = new Vector2I(960, 700);
        MinSize = new Vector2I(740, 520);
        Exclusive = false;
        Transient = true;
        Visible = false;
        CloseRequested += CancelAndClose;

        _previewDebounceTimer = new Timer
        {
            OneShot = true,
            WaitTime = 0.055
        };
        _previewDebounceTimer.Timeout += FlushPendingPreview;
        AddChild(_previewDebounceTimer);

        _rootPanel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        _rootPanel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_rootPanel);

        var rootVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        rootVBox.AddThemeConstantOverride("separation", 10);
        _rootPanel.AddChild(rootVBox);

        // 1. Top Theme Selector & Library Management Bar
        var topBar = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        topBar.AddThemeConstantOverride("separation", 6);
        rootVBox.AddChild(topBar);

        var selectLabel = new Label
        {
            Text = Loc.T("theme_editor.theme_label"),
            VerticalAlignment = VerticalAlignment.Center
        };
        topBar.AddChild(selectLabel);

        _themeSelectOption = new OptionButton
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(200f, 0f)
        };
        _themeSelectOption.ItemSelected += OnThemeSelectionChanged;
        topBar.AddChild(_themeSelectOption);

        _duplicateBtn = new Button
        {
            Text = Loc.T("theme_editor.duplicate_btn"),
            TooltipText = Loc.T("theme_editor.duplicate_tooltip")
        };
        _duplicateBtn.Pressed += CreateEditableCopyOfCurrent;
        topBar.AddChild(_duplicateBtn);

        _importBtn = new Button
        {
            Text = Loc.T("theme_editor.import_btn"),
            TooltipText = Loc.T("theme_editor.import_tooltip")
        };
        _importBtn.Pressed += PromptImportTheme;
        topBar.AddChild(_importBtn);

        _exportBtn = new Button
        {
            Text = Loc.T("theme_editor.export_btn"),
            TooltipText = Loc.T("theme_editor.export_tooltip")
        };
        _exportBtn.Pressed += PromptExportTheme;
        topBar.AddChild(_exportBtn);

        _deleteBtn = new Button
        {
            Text = Loc.T("common.delete"),
            TooltipText = Loc.T("theme_editor.delete_tooltip")
        };
        _deleteBtn.Pressed += PromptDeleteCurrentTheme;
        topBar.AddChild(_deleteBtn);

        _openFolderBtn = new Button
        {
            Text = Loc.T("common.open_folder"),
            TooltipText = WorkspaceThemeManager.UserThemesDirectory
        };
        _openFolderBtn.Pressed += OpenThemesFolder;
        topBar.AddChild(_openFolderBtn);

        _reloadBtn = new Button
        {
            Text = Loc.T("theme_editor.reload_btn"),
            TooltipText = Loc.T("theme_editor.reload_tooltip")
        };
        _reloadBtn.Pressed += ReloadThemesFromDisk;
        topBar.AddChild(_reloadBtn);

        // 2. Built-in Read-Only Notice Banner
        _builtInBanner = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.WarningBannerPanel,
            Visible = false
        };
        var bannerRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        bannerRow.AddThemeConstantOverride("separation", 10);
        _builtInBanner.AddChild(bannerRow);

        _builtInBannerLabel = new Label
        {
            Text = Loc.T("theme_editor.builtin_readonly_notice"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center,
            ThemeTypeVariation = WorkspaceThemeVariations.WarningLabel
        };
        bannerRow.AddChild(_builtInBannerLabel);

        _builtInDuplicateBtn = new Button
        {
            Text = Loc.T("theme_editor.duplicate_and_edit"),
            ThemeTypeVariation = WorkspaceThemeVariations.AccentButton,
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd
        };
        _builtInDuplicateBtn.Pressed += CreateEditableCopyOfCurrent;
        bannerRow.AddChild(_builtInDuplicateBtn);
        rootVBox.AddChild(_builtInBanner);

        // 3. Metadata Card
        var metaCard = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.CardPanel
        };
        rootVBox.AddChild(metaCard);

        var metaVBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        metaVBox.AddThemeConstantOverride("separation", 8);
        metaCard.AddChild(metaVBox);

        var metaRow1 = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        metaRow1.AddThemeConstantOverride("separation", 10);
        metaVBox.AddChild(metaRow1);

        metaRow1.AddChild(MakeFieldLabel(Loc.T("theme_editor.name_label")));
        _nameEdit = new LineEdit
        {
            PlaceholderText = Loc.T("theme_editor.name_placeholder"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _nameEdit.TextChanged += OnMetadataEdited;
        metaRow1.AddChild(_nameEdit);

        metaRow1.AddChild(MakeFieldLabel(Loc.T("theme_editor.author_label")));
        _authorEdit = new LineEdit
        {
            PlaceholderText = Loc.T("theme_editor.author_placeholder"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _authorEdit.TextChanged += OnMetadataEdited;
        metaRow1.AddChild(_authorEdit);

        metaRow1.AddChild(MakeFieldLabel(Loc.T("theme_editor.base_theme_label")));
        _baseThemeOption = new OptionButton { CustomMinimumSize = new Vector2(150f, 0f) };
        _baseThemeOption.AddItem(Loc.T("theme.dark"), 0);
        _baseThemeOption.AddItem(Loc.T("theme.light"), 1);
        _baseThemeOption.AddItem(Loc.T("theme.high_contrast"), 2);
        _baseThemeOption.ItemSelected += OnBaseThemeChanged;
        metaRow1.AddChild(_baseThemeOption);

        var metaRow2 = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        metaRow2.AddThemeConstantOverride("separation", 12);
        metaVBox.AddChild(metaRow2);

        metaRow2.AddChild(MakeFieldLabel(Loc.T("theme_editor.description_label")));
        _descriptionEdit = new LineEdit
        {
            PlaceholderText = Loc.T("theme_editor.description_placeholder"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _descriptionEdit.TextChanged += OnMetadataEdited;
        metaRow2.AddChild(_descriptionEdit);

        _isLightCheck = new CheckBox { Text = Loc.T("theme_editor.is_light_check") };
        _isLightCheck.Toggled += OnFlagsChanged;
        metaRow2.AddChild(_isLightCheck);

        _isHighContrastCheck = new CheckBox { Text = Loc.T("theme_editor.is_high_contrast_check") };
        _isHighContrastCheck.Toggled += OnFlagsChanged;
        metaRow2.AddChild(_isHighContrastCheck);

        var metaRow3 = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        metaRow3.AddThemeConstantOverride("separation", 12);
        metaVBox.AddChild(metaRow3);

        _livePreviewCheck = new CheckBox
        {
            Text = Loc.T("theme_editor.live_preview_check"),
            ButtonPressed = true
        };
        _livePreviewCheck.Toggled += OnLivePreviewToggled;
        metaRow3.AddChild(_livePreviewCheck);

        metaRow3.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });

        _contrastLabel = new Label
        {
            Text = string.Empty,
            VerticalAlignment = VerticalAlignment.Center
        };
        _contrastLabel.AddThemeFontSizeOverride("font_size", 12);
        metaRow3.AddChild(_contrastLabel);

        // 4. Filter & Category Bar
        var filterRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        filterRow.AddThemeConstantOverride("separation", 8);
        rootVBox.AddChild(filterRow);

        _tokenSearchEdit = new LineEdit
        {
            PlaceholderText = Loc.T("theme_editor.search_tokens_placeholder"),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _tokenSearchEdit.TextChanged += _ => ApplyTokenFilter();
        filterRow.AddChild(_tokenSearchEdit);

        _categoryFilterOption = new OptionButton { CustomMinimumSize = new Vector2(215f, 0f) };
        PopulateCategoryFilterOptions();
        _categoryFilterOption.ItemSelected += _ => ApplyTokenFilter();
        filterRow.AddChild(_categoryFilterOption);

        _modifiedOnlyCheck = new CheckBox { Text = Loc.T("theme_editor.modified_only_check") };
        _modifiedOnlyCheck.Toggled += _ => ApplyTokenFilter();
        filterRow.AddChild(_modifiedOnlyCheck);

        _resetAllTokensBtn = new Button
        {
            Text = Loc.T("theme_editor.reset_all_btn"),
            TooltipText = Loc.T("theme_editor.reset_all_tooltip")
        };
        _resetAllTokensBtn.Pressed += ResetAllTokensToBase;
        filterRow.AddChild(_resetAllTokensBtn);

        _tokenCountLabel = new Label
        {
            Text = string.Empty,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel,
            VerticalAlignment = VerticalAlignment.Center
        };
        _tokenCountLabel.AddThemeFontSizeOverride("font_size", 12);
        filterRow.AddChild(_tokenCountLabel);

        // 5. Scrollable Token List
        _tokenScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        rootVBox.AddChild(_tokenScroll);

        _tokenListBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _tokenListBox.AddThemeConstantOverride("separation", 5);
        _tokenScroll.AddChild(_tokenListBox);

        BuildTokenRows();

        rootVBox.AddChild(new HSeparator());

        // 6. Footer Row
        var footerRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        footerRow.AddThemeConstantOverride("separation", 8);
        rootVBox.AddChild(footerRow);

        _statusLabel = new Label
        {
            Text = string.Empty,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        footerRow.AddChild(_statusLabel);

        _cancelBtn = new Button { Text = Loc.T("common.close") };
        _cancelBtn.Pressed += CancelAndClose;
        footerRow.AddChild(_cancelBtn);

        _saveApplyBtn = new Button
        {
            Text = Loc.T("theme_editor.save_and_apply"),
            ThemeTypeVariation = WorkspaceThemeVariations.AccentButton
        };
        _saveApplyBtn.Pressed += SaveAndApplyDraft;
        footerRow.AddChild(_saveApplyBtn);

        RefreshWindowTheme(WorkspaceThemeManager.CurrentPalette);
    }

    public override void _EnterTree()
    {
        WorkspaceThemeManager.ThemeChanged += RefreshWindowTheme;
        WorkspaceThemeManager.ThemesListChanged += OnThemesListChanged;
        RefreshWindowTheme(WorkspaceThemeManager.CurrentPalette);
    }

    public override void _ExitTree()
    {
        WorkspaceThemeManager.ThemeChanged -= RefreshWindowTheme;
        WorkspaceThemeManager.ThemesListChanged -= OnThemesListChanged;
    }

    /// <summary>
    /// Opens the Live Theme Editor preloaded with the specified theme (or active theme if null).
    /// When <paramref name="startAsNewCopy"/> is <c>true</c>, immediately forks an unsaved custom draft.
    /// </summary>
    public void OpenEditor(string? themeId = null, bool startAsNewCopy = false)
    {
        var targetId = string.IsNullOrWhiteSpace(themeId)
            ? WorkspaceThemeManager.CurrentThemeId
            : themeId;

        PopulateThemeSelector(targetId);

        if (!WorkspaceThemeManager.TryGetDefinition(targetId, out var def))
            def = BuiltInWorkspaceThemes.Dark;

        if (startAsNewCopy)
            LoadAsNewCopyDraft(def);
        else
            LoadExistingDefinitionIntoDraft(def);

        SetStatus(string.Empty, isError: false);
        PopupCentered();
    }

    private void RefreshWindowTheme(WorkspaceThemePalette palette)
    {
        var panelStyle = WorkspaceThemeManager.CreateFlatBox(
            palette.SurfacePanel,
            palette.BorderSubtle,
            borderWidth: 0,
            cornerRadius: 0,
            padH: 16,
            padV: 14);
        _rootPanel.AddThemeStyleboxOverride("panel", panelStyle);
        _tokenSearchEdit.RightIcon = WorkspaceIcons.Get(WorkspaceIconKind.Search, palette.TextMuted, 14);
    }

    private void OnThemesListChanged()
    {
        if (!Visible)
            return;

        PopulateThemeSelector(_draftIsUnsavedNew ? null : _draft.Id);
    }

    private void PopulateThemeSelector(string? selectThemeId)
    {
        _suppressUiEvents = true;
        try
        {
            _themeSelectOption.Clear();
            _listedThemeIds.Clear();

            var index = 0;
            var selectedIdx = 0;
            foreach (var palette in WorkspaceThemeManager.AvailableThemes)
            {
                _listedThemeIds.Add(palette.Id);
                var label = WorkspaceThemeManager.GetDisplayName(palette);
                if (!palette.IsBuiltIn)
                    label = Loc.Format("theme.custom_suffix", label);
                _themeSelectOption.AddItem(label, index);
                if (!string.IsNullOrWhiteSpace(selectThemeId) &&
                    string.Equals(palette.Id, selectThemeId, StringComparison.OrdinalIgnoreCase))
                {
                    selectedIdx = index;
                }

                index++;
            }

            if (_themeSelectOption.ItemCount > 0)
                _themeSelectOption.Selected = selectedIdx;
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void PopulateCategoryFilterOptions()
    {
        _categoryFilterOption.Clear();
        _categoryFilterOption.AddItem(Loc.T("theme_editor.cat_core"), FilterCoreIndex);
        _categoryFilterOption.AddItem(Loc.T("theme_editor.cat_all"), FilterAllIndex);
        foreach (ThemeTokenCategory cat in Enum.GetValues<ThemeTokenCategory>())
            _categoryFilterOption.AddItem(GetCategoryDisplayName(cat), (int)cat);
        _categoryFilterOption.Selected = 0;
    }

    private static string GetCategoryDisplayName(ThemeTokenCategory category) => category switch
    {
        ThemeTokenCategory.Surfaces => Loc.T("theme_editor.cat_surfaces"),
        ThemeTokenCategory.ControlsAndBorders => Loc.T("theme_editor.cat_controls"),
        ThemeTokenCategory.TypographyAndAccents => Loc.T("theme_editor.cat_typography"),
        ThemeTokenCategory.StatusesAndOverlays => Loc.T("theme_editor.cat_statuses"),
        ThemeTokenCategory.Canvases => Loc.T("theme_editor.cat_canvases"),
        ThemeTokenCategory.TimelineChrome => Loc.T("theme_editor.cat_timeline_chrome"),
        ThemeTokenCategory.TimelineClips => Loc.T("theme_editor.cat_timeline_clips"),
        ThemeTokenCategory.SceneFlowGraph => Loc.T("theme_editor.cat_graph"),
        ThemeTokenCategory.CompatibilityMap => Loc.T("theme_editor.cat_map"),
        ThemeTokenCategory.Marketplace => Loc.T("theme_editor.cat_marketplace"),
        _ => category.ToString()
    };

    private void BuildTokenRows()
    {
        foreach (var descriptor in WorkspaceThemeTokenCatalog.All)
        {
            var captured = descriptor;
            var rowPanel = new PanelContainer
            {
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                ThemeTypeVariation = WorkspaceThemeVariations.CardPanel
            };

            var row = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            row.AddThemeConstantOverride("separation", 8);
            rowPanel.AddChild(row);

            var modifiedDot = new Label
            {
                Text = "●",
                ThemeTypeVariation = WorkspaceThemeVariations.AccentLabel,
                VerticalAlignment = VerticalAlignment.Center,
                CustomMinimumSize = new Vector2(12f, 0f),
                Visible = false
            };
            modifiedDot.AddThemeFontSizeOverride("font_size", 10);
            row.AddChild(modifiedDot);

            var nameCol = new VBoxContainer
            {
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
            };
            nameCol.AddThemeConstantOverride("separation", 1);
            row.AddChild(nameCol);

            var titleLabel = new Label
            {
                Text = descriptor.DisplayName,
                ClipText = true,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
            };
            titleLabel.AddThemeFontSizeOverride("font_size", 13);
            nameCol.AddChild(titleLabel);

            var keyLabel = new Label
            {
                Text = $"{descriptor.Key}  •  {GetCategoryDisplayName(descriptor.Category)}",
                ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel,
                ClipText = true,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
            };
            keyLabel.AddThemeFontSizeOverride("font_size", 10);
            nameCol.AddChild(keyLabel);

            var picker = new ColorPickerButton
            {
                CustomMinimumSize = new Vector2(56f, 28f),
                EditAlpha = true,
                TooltipText = descriptor.Key
            };
            row.AddChild(picker);

            var hexEdit = new LineEdit
            {
                CustomMinimumSize = new Vector2(104f, 28f),
                PlaceholderText = "#RRGGBB",
                TooltipText = Loc.T("theme_editor.hex_tooltip")
            };
            row.AddChild(hexEdit);

            var resetBtn = new Button
            {
                Text = Loc.T("common.reset"),
                CustomMinimumSize = new Vector2(58f, 28f),
                TooltipText = Loc.T("theme_editor.reset_token_tooltip")
            };
            row.AddChild(resetBtn);

            var rowUi = new TokenRowUi
            {
                Descriptor = descriptor,
                RowPanel = rowPanel,
                ModifiedDot = modifiedDot,
                PickerButton = picker,
                HexEdit = hexEdit,
                ResetButton = resetBtn,
                SearchHaystack = $"{descriptor.DisplayName} {descriptor.Key} {GetCategoryDisplayName(descriptor.Category)}"
            };

            picker.ColorChanged += color => OnTokenColorPicked(rowUi, color);
            hexEdit.TextSubmitted += text => OnTokenHexCommitted(rowUi, text);
            hexEdit.FocusExited += () => OnTokenHexCommitted(rowUi, hexEdit.Text);
            resetBtn.Pressed += () => ResetSingleToken(rowUi);

            _tokenListBox.AddChild(rowPanel);
            _tokenRows.Add(rowUi);
        }
    }

    private void LoadExistingDefinitionIntoDraft(WorkspaceThemeDefinition def)
    {
        _draft = def;
        _draftIsUnsavedNew = false;
        _hasUnsavedChanges = false;
        SyncUiFromDraft();
        if (_livePreviewCheck.ButtonPressed)
            ScheduleLivePreview();
    }

    private void LoadAsNewCopyDraft(WorkspaceThemeDefinition source)
    {
        var existingIds = WorkspaceThemeManager.AvailableThemes.Select(t => t.Id);
        var sourceDisplayName = WorkspaceThemeManager.TryGetPalette(source.Id, out var p)
            ? WorkspaceThemeManager.GetDisplayName(p)
            : source.Name;
        var suggestedName = Loc.Format("theme_editor.copy_name_format", sourceDisplayName);
        var newId = UserThemeLibrary.GenerateUniqueId(suggestedName, existingIds);
        var baseId = source.IsBuiltIn
            ? source.Id
            : BuiltInWorkspaceThemes.GetOrDefault(source.BaseThemeId).Id;

        _draft = source with
        {
            Id = newId,
            Name = suggestedName,
            DisplayNameKey = string.Empty,
            Author = source.IsBuiltIn ? string.Empty : source.Author,
            Description = source.IsBuiltIn ? string.Empty : source.Description,
            BaseThemeId = baseId,
            IsBuiltIn = false,
            SourceFilePath = null
        };
        _draftIsUnsavedNew = true;
        _hasUnsavedChanges = true;
        SyncUiFromDraft();
        ScheduleLivePreview();
        SetStatus(Loc.Format("theme_editor.status_editing_copy", suggestedName), isError: false);
    }

    private void EnsureDraftIsEditableCopy()
    {
        if (!_draft.IsBuiltIn)
            return;

        LoadAsNewCopyDraft(_draft);
    }

    private void SyncUiFromDraft()
    {
        _suppressUiEvents = true;
        try
        {
            var isReadOnly = _draft.IsBuiltIn;
            _builtInBanner.Visible = isReadOnly;
            _deleteBtn.Disabled = isReadOnly || _draftIsUnsavedNew;

            var displayName = _draft.IsBuiltIn && !string.IsNullOrWhiteSpace(_draft.DisplayNameKey)
                ? Loc.T(_draft.DisplayNameKey)
                : _draft.Name;
            _nameEdit.Text = displayName;
            _authorEdit.Text = _draft.Author;
            _descriptionEdit.Text = _draft.Description;
            _nameEdit.Editable = !isReadOnly;
            _authorEdit.Editable = !isReadOnly;
            _descriptionEdit.Editable = !isReadOnly;

            var baseIdx = _draft.BaseThemeId switch
            {
                BuiltInWorkspaceThemes.LightId => 1,
                BuiltInWorkspaceThemes.HighContrastId => 2,
                _ => 0
            };
            _baseThemeOption.Selected = baseIdx;
            _baseThemeOption.Disabled = isReadOnly;

            _isLightCheck.ButtonPressed = _draft.IsLight;
            _isLightCheck.Disabled = isReadOnly;
            _isHighContrastCheck.ButtonPressed = _draft.IsHighContrast;
            _isHighContrastCheck.Disabled = isReadOnly;

            _saveApplyBtn.Text = isReadOnly
                ? Loc.T("theme_editor.apply_preset")
                : Loc.T("theme_editor.save_and_apply");

            var basePalette = BuiltInWorkspaceThemes.GetOrDefault(_draft.BaseThemeId).Palette;
            var anyModified = false;
            foreach (var row in _tokenRows)
            {
                var color = row.Descriptor.Get(_draft.Palette);
                var baseColor = row.Descriptor.Get(basePalette);
                var isDiff = !color.NearlyEquals(baseColor);
                if (isDiff)
                    anyModified = true;

                row.PickerButton.Color = WorkspaceThemePalette.ToGodotColor(color);
                row.HexEdit.Text = color.ToHex();
                row.ModifiedDot.Visible = isDiff;
                row.ResetButton.Disabled = isReadOnly || !isDiff;
            }

            _resetAllTokensBtn.Disabled = isReadOnly || !anyModified;
            UpdateContrastIndicator();
            ApplyTokenFilter();
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void UpdateContrastIndicator()
    {
        var palette = _draft.Palette;
        var textContrast = palette.TextPrimary.ContrastRatio(palette.SurfacePanel);
        var accentContrast = palette.TextOnAccent.ContrastRatio(palette.AccentPrimary);
        var minContrast = Math.Min(textContrast, accentContrast);

        var rating = minContrast >= 7.0
            ? "AAA"
            : minContrast >= 4.5
                ? "AA"
                : Loc.T("theme_editor.contrast_low");

        _contrastLabel.Text = Loc.Format(
            "theme_editor.contrast_summary",
            textContrast.ToString("0.0", CultureInfo.InvariantCulture),
            accentContrast.ToString("0.0", CultureInfo.InvariantCulture),
            rating);

        var uiPalette = WorkspaceThemeManager.CurrentPalette;
        var color = minContrast >= 7.0
            ? uiPalette.SeveritySuccess
            : minContrast >= 4.5
                ? uiPalette.SeverityInfo
                : uiPalette.SeverityWarning;
        WorkspaceThemeManager.SetLabelColor(_contrastLabel, color);
    }

    private void ApplyTokenFilter()
    {
        var query = _tokenSearchEdit.Text.Trim();
        var selectedFilterId = _categoryFilterOption.GetSelectedId();
        var modifiedOnly = _modifiedOnlyCheck.ButtonPressed;
        var basePalette = BuiltInWorkspaceThemes.GetOrDefault(_draft.BaseThemeId).Palette;

        var visibleCount = 0;
        foreach (var row in _tokenRows)
        {
            var matchesCategory = selectedFilterId switch
            {
                FilterAllIndex => true,
                FilterCoreIndex => row.Descriptor.IsCore,
                _ => (int)row.Descriptor.Category == selectedFilterId
            };

            // When user types a search query, search across all categories for fast discovery
            if (!string.IsNullOrEmpty(query) && selectedFilterId == FilterCoreIndex)
                matchesCategory = true;

            var matchesQuery = string.IsNullOrEmpty(query) ||
                row.SearchHaystack.Contains(query, StringComparison.OrdinalIgnoreCase);

            var matchesModified = !modifiedOnly ||
                !row.Descriptor.Get(_draft.Palette).NearlyEquals(row.Descriptor.Get(basePalette));

            var visible = matchesCategory && matchesQuery && matchesModified;
            row.RowPanel.Visible = visible;
            if (visible)
                visibleCount++;
        }

        _tokenCountLabel.Text = Loc.Format("theme_editor.token_count", visibleCount, _tokenRows.Count);
    }

    private void OnThemeSelectionChanged(long selectedIndex)
    {
        if (_suppressUiEvents)
            return;

        var idx = (int)selectedIndex;
        if (idx < 0 || idx >= _listedThemeIds.Count)
            return;

        var id = _listedThemeIds[idx];
        if (WorkspaceThemeManager.TryGetDefinition(id, out var def))
        {
            LoadExistingDefinitionIntoDraft(def);
            SetStatus(string.Empty, isError: false);
        }
    }

    private void CreateEditableCopyOfCurrent()
    {
        LoadAsNewCopyDraft(_draft);
        _nameEdit.GrabFocus();
        _nameEdit.SelectAll();
    }

    private void OnMetadataEdited(string _)
    {
        if (_suppressUiEvents || _draft.IsBuiltIn)
            return;

        _draft = _draft with
        {
            Name = _nameEdit.Text,
            Author = _authorEdit.Text,
            Description = _descriptionEdit.Text
        };
        _hasUnsavedChanges = true;
    }

    private void OnBaseThemeChanged(long selectedIndex)
    {
        if (_suppressUiEvents || _draft.IsBuiltIn)
            return;

        var nextBase = selectedIndex switch
        {
            1 => BuiltInWorkspaceThemes.Light,
            2 => BuiltInWorkspaceThemes.HighContrast,
            _ => BuiltInWorkspaceThemes.Dark
        };

        var prevBase = BuiltInWorkspaceThemes.GetOrDefault(_draft.BaseThemeId);
        // Preserve user's explicit overrides relative to the old base, and re-apply onto the new base!
        var diffHex = WorkspaceThemeTokenCatalog.ComputeDiff(prevBase.Palette, _draft.Palette);
        var overrides = new Dictionary<string, ThemeRgbaColor>(diffHex.Count, StringComparer.Ordinal);
        foreach (var (k, hex) in diffHex)
        {
            if (ThemeRgbaColor.TryParseHex(hex, out var color))
                overrides[k] = color;
        }

        var rebasedPalette = WorkspaceThemeTokenCatalog.ApplyOverrides(nextBase.Palette, overrides);
        _draft = _draft with
        {
            BaseThemeId = nextBase.Id,
            IsLight = nextBase.IsLight,
            IsHighContrast = nextBase.IsHighContrast,
            Palette = rebasedPalette
        };
        _hasUnsavedChanges = true;
        SyncUiFromDraft();
        ScheduleLivePreview();
    }

    private void OnFlagsChanged(bool _)
    {
        if (_suppressUiEvents || _draft.IsBuiltIn)
            return;

        _draft = _draft with
        {
            IsLight = _isLightCheck.ButtonPressed,
            IsHighContrast = _isHighContrastCheck.ButtonPressed
        };
        _hasUnsavedChanges = true;
        ScheduleLivePreview();
    }

    private void OnLivePreviewToggled(bool enabled)
    {
        if (enabled)
            ScheduleLivePreview();
        else
            WorkspaceThemeManager.ClearPreview();
    }

    private void OnTokenColorPicked(TokenRowUi row, Color color)
    {
        if (_suppressUiEvents)
            return;

        if (_draft.IsBuiltIn)
            EnsureDraftIsEditableCopy();

        var coreColor = WorkspaceThemePalette.ToCoreColor(color);
        ApplyTokenChange(row, coreColor);
    }

    private void OnTokenHexCommitted(TokenRowUi row, string text)
    {
        if (_suppressUiEvents)
            return;

        if (!ThemeRgbaColor.TryParseHex(text, out var parsed))
        {
            // Revert invalid hex text back to current token color
            _suppressUiEvents = true;
            try
            {
                row.HexEdit.Text = row.Descriptor.Get(_draft.Palette).ToHex();
            }
            finally
            {
                _suppressUiEvents = false;
            }

            SetStatus(Loc.Format("theme_editor.invalid_hex", text), isError: true);
            return;
        }

        var current = row.Descriptor.Get(_draft.Palette);
        if (current.NearlyEquals(parsed))
        {
            _suppressUiEvents = true;
            try { row.HexEdit.Text = parsed.ToHex(); }
            finally { _suppressUiEvents = false; }
            return;
        }

        if (_draft.IsBuiltIn)
            EnsureDraftIsEditableCopy();

        ApplyTokenChange(row, parsed);
        SetStatus(string.Empty, isError: false);
    }

    private void ResetSingleToken(TokenRowUi row)
    {
        if (_draft.IsBuiltIn)
            return;

        var baseColor = row.Descriptor.Get(BuiltInWorkspaceThemes.GetOrDefault(_draft.BaseThemeId).Palette);
        ApplyTokenChange(row, baseColor);
    }

    private void ResetAllTokensToBase()
    {
        if (_draft.IsBuiltIn)
            return;

        var baseTheme = BuiltInWorkspaceThemes.GetOrDefault(_draft.BaseThemeId);
        _draft = _draft with { Palette = baseTheme.Palette };
        _hasUnsavedChanges = true;
        SyncUiFromDraft();
        ScheduleLivePreview();
        SetStatus(Loc.T("theme_editor.status_reset_all"), isError: false);
    }

    private void ApplyTokenChange(TokenRowUi row, ThemeRgbaColor newColor)
    {
        _draft = _draft with { Palette = row.Descriptor.Set(_draft.Palette, newColor) };
        _hasUnsavedChanges = true;

        var baseColor = row.Descriptor.Get(BuiltInWorkspaceThemes.GetOrDefault(_draft.BaseThemeId).Palette);
        var isDiff = !newColor.NearlyEquals(baseColor);

        _suppressUiEvents = true;
        try
        {
            row.PickerButton.Color = WorkspaceThemePalette.ToGodotColor(newColor);
            row.HexEdit.Text = newColor.ToHex();
            row.ModifiedDot.Visible = isDiff;
            row.ResetButton.Disabled = !isDiff;
        }
        finally
        {
            _suppressUiEvents = false;
        }

        _resetAllTokensBtn.Disabled = false;
        UpdateContrastIndicator();
        ScheduleLivePreview();
    }

    private void ScheduleLivePreview()
    {
        if (!_livePreviewCheck.ButtonPressed)
            return;

        _previewPending = true;
        if (!_previewDebounceTimer.IsStopped())
            _previewDebounceTimer.Stop();
        _previewDebounceTimer.Start();
    }

    private void FlushPendingPreview()
    {
        if (!_previewPending || !Visible)
            return;

        _previewPending = false;
        if (_livePreviewCheck.ButtonPressed)
            WorkspaceThemeManager.ApplyPreview(_draft);
    }

    private void SaveAndApplyDraft()
    {
        _previewPending = false;
        _previewDebounceTimer.Stop();

        if (_draft.IsBuiltIn)
        {
            WorkspaceThemeManager.ClearPreview();
            WorkspaceThemeManager.SetTheme(_draft.Id);
            ThemeSavedAndApplied?.Invoke(_draft);
            Hide();
            return;
        }

        var trimmedName = _nameEdit.Text.Trim();
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            SetStatus(Loc.T("theme_editor.error_name_required"), isError: true);
            _nameEdit.GrabFocus();
            return;
        }

        try
        {
            var library = new UserThemeLibrary(WorkspaceThemeManager.UserThemesDirectory);
            var targetId = _draft.Id;
            if (_draftIsUnsavedNew)
            {
                var existingIds = WorkspaceThemeManager.AvailableThemes.Select(t => t.Id);
                targetId = UserThemeLibrary.GenerateUniqueId(trimmedName, existingIds);
            }

            var toSave = _draft with
            {
                Id = targetId,
                Name = trimmedName,
                Author = _authorEdit.Text.Trim(),
                Description = _descriptionEdit.Text.Trim(),
                IsBuiltIn = false
            };

            var saved = library.SaveCustomTheme(toSave);
            _draft = saved;
            _draftIsUnsavedNew = false;
            _hasUnsavedChanges = false;

            WorkspaceThemeManager.ClearPreview();
            WorkspaceThemeManager.RegisterTheme(saved);
            WorkspaceThemeManager.SetTheme(saved.Id);
            PopulateThemeSelector(saved.Id);
            ThemeSavedAndApplied?.Invoke(saved);
            SetStatus(Loc.Format("theme_editor.status_saved", saved.Name), isError: false);
            Hide();
        }
        catch (Exception ex)
        {
            SetStatus(Loc.Format("theme_editor.error_save_failed", ex.Message), isError: true);
        }
    }

    private void CancelAndClose()
    {
        _previewPending = false;
        _previewDebounceTimer.Stop();
        WorkspaceThemeManager.ClearPreview();
        Hide();
    }

    private void PromptImportTheme()
    {
        OpenFilePicker(
            title: Loc.T("theme_editor.import_dialog_title"),
            mode: FileDialog.FileModeEnum.OpenFile,
            filters: ["*.mrtheme.json ; Modular Render Theme", "*.json ; JSON Theme"],
            defaultFileName: null,
            onSelected: path =>
            {
                var library = new UserThemeLibrary(WorkspaceThemeManager.UserThemesDirectory);
                var result = library.ImportThemeFile(path, overwriteExisting: false);
                if (!result.Succeeded || result.Theme is null)
                {
                    SetStatus(Loc.Format("theme_editor.error_import_failed", string.Join(" ", result.Errors)), isError: true);
                    return;
                }

                WorkspaceThemeManager.RegisterTheme(result.Theme);
                WorkspaceThemeManager.SetTheme(result.Theme.Id);
                PopulateThemeSelector(result.Theme.Id);
                LoadExistingDefinitionIntoDraft(result.Theme);
                ThemeSavedAndApplied?.Invoke(result.Theme);
                SetStatus(Loc.Format("theme_editor.status_imported", result.Theme.Name), isError: false);
            });
    }

    private void PromptExportTheme()
    {
        var cleanSlug = UserThemeLibrary.SanitizeThemeId(
            string.IsNullOrWhiteSpace(_nameEdit.Text) ? _draft.Id : _nameEdit.Text);
        if (string.IsNullOrEmpty(cleanSlug))
            cleanSlug = "custom-theme";

        var exportDef = _draft with
        {
            Name = string.IsNullOrWhiteSpace(_nameEdit.Text) ? _draft.Name : _nameEdit.Text.Trim(),
            Author = _authorEdit.Text.Trim(),
            Description = _descriptionEdit.Text.Trim()
        };

        OpenFilePicker(
            title: Loc.T("theme_editor.export_dialog_title"),
            mode: FileDialog.FileModeEnum.SaveFile,
            filters: ["*.mrtheme.json ; Modular Render Theme", "*.json ; JSON Theme"],
            defaultFileName: $"{cleanSlug}{UserThemeLibrary.ThemeFileExtension}",
            onSelected: path =>
            {
                try
                {
                    var destPath = path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                        ? path
                        : $"{path}{UserThemeLibrary.ThemeFileExtension}";
                    UserThemeLibrary.ExportThemeFile(exportDef, destPath, includeAllTokens: false);
                    SetStatus(Loc.Format("theme_editor.status_exported", Path.GetFileName(destPath)), isError: false);
                }
                catch (Exception ex)
                {
                    SetStatus(Loc.Format("theme_editor.error_export_failed", ex.Message), isError: true);
                }
            });
    }

    private void PromptDeleteCurrentTheme()
    {
        if (_draft.IsBuiltIn || _draftIsUnsavedNew)
            return;

        if (_deleteConfirmDialog is null)
        {
            _deleteConfirmDialog = new ConfirmationDialog
            {
                Exclusive = true,
                Transient = true
            };
            _deleteConfirmDialog.Confirmed += ConfirmDeleteCurrentTheme;
            AddChild(_deleteConfirmDialog);
        }

        _deleteConfirmDialog.Title = Loc.T("theme_editor.delete_confirm_title");
        _deleteConfirmDialog.DialogText = Loc.Format("theme_editor.delete_confirm_body", _draft.Name);
        _deleteConfirmDialog.OkButtonText = Loc.T("common.delete");
        _deleteConfirmDialog.CancelButtonText = Loc.T("common.cancel");
        _deleteConfirmDialog.PopupCentered(new Vector2I(420, 150));
    }

    private void ConfirmDeleteCurrentTheme()
    {
        if (_draft.IsBuiltIn || _draftIsUnsavedNew)
            return;

        var deletedId = _draft.Id;
        var deletedName = _draft.Name;
        var library = new UserThemeLibrary(WorkspaceThemeManager.UserThemesDirectory);
        library.DeleteCustomTheme(deletedId);

        WorkspaceThemeManager.ClearPreview();
        WorkspaceThemeManager.UnregisterTheme(deletedId);
        PopulateThemeSelector(WorkspaceThemeManager.CurrentThemeId);

        if (WorkspaceThemeManager.TryGetDefinition(WorkspaceThemeManager.CurrentThemeId, out var activeDef))
            LoadExistingDefinitionIntoDraft(activeDef);

        ThemeDeleted?.Invoke(deletedId);
        SetStatus(Loc.Format("theme_editor.status_deleted", deletedName), isError: false);
    }

    private void OpenThemesFolder()
    {
        try
        {
            var dir = WorkspaceThemeManager.UserThemesDirectory;
            Directory.CreateDirectory(dir);
            OS.ShellOpen(new Uri(Path.GetFullPath(dir)).AbsoluteUri);
        }
        catch (Exception)
        {
            // Ignore shell open failures on headless/minimal environments.
        }
    }

    private void ReloadThemesFromDisk()
    {
        var currentId = _draftIsUnsavedNew ? WorkspaceThemeManager.CurrentThemeId : _draft.Id;
        var result = WorkspaceThemeManager.LoadUserThemes();
        PopulateThemeSelector(currentId);

        if (WorkspaceThemeManager.TryGetDefinition(currentId, out var refreshed))
            LoadExistingDefinitionIntoDraft(refreshed);
        else if (WorkspaceThemeManager.TryGetDefinition(WorkspaceThemeManager.CurrentThemeId, out var fallback))
            LoadExistingDefinitionIntoDraft(fallback);

        var customCount = result.Themes.Count(t => !t.IsBuiltIn);
        SetStatus(
            result.Warnings.Count == 0
                ? Loc.Format("theme_editor.status_reloaded", customCount)
                : Loc.Format("theme_editor.status_reloaded_warnings", customCount, result.Warnings.Count),
            isError: false);
    }

    private void OpenFilePicker(
        string title,
        FileDialog.FileModeEnum mode,
        string[] filters,
        string? defaultFileName,
        Action<string> onSelected)
    {
        if (_fileDialog is not null)
        {
            _fileDialog.QueueFree();
            _fileDialog = null;
        }

        var dialog = new FileDialog
        {
            Title = title,
            FileMode = mode,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = !_isHeadless && _useNativeFileDialogs(),
            Exclusive = true,
            Transient = true,
            Size = new Vector2I(720, 440),
            Filters = filters
        };

        var themesDir = WorkspaceThemeManager.UserThemesDirectory;
        if (Directory.Exists(themesDir))
            dialog.CurrentDir = themesDir;

        if (!string.IsNullOrWhiteSpace(defaultFileName))
            dialog.CurrentFile = defaultFileName;

        void Cleanup()
        {
            dialog.QueueFree();
            if (_fileDialog == dialog)
                _fileDialog = null;
        }

        dialog.FileSelected += path =>
        {
            onSelected(path);
            Cleanup();
        };
        dialog.Canceled += Cleanup;

        _fileDialog = dialog;
        AddChild(dialog);
        dialog.PopupCentered();
    }

    private void SetStatus(string text, bool isError)
    {
        _statusLabel.Text = text;
        var palette = WorkspaceThemeManager.CurrentPalette;
        WorkspaceThemeManager.SetLabelColor(_statusLabel, isError ? palette.SeverityError : palette.TextSecondary);
    }

    private static Label MakeFieldLabel(string text) => new()
    {
        Text = text,
        VerticalAlignment = VerticalAlignment.Center
    };
}
