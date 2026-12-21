using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.App.Rigging;
using ModularRender.Core.Animations;
using ModularRender.Core.Graph;
using ModularRender.Core.Packs;
using CoreAnimationLibrary = ModularRender.Core.Packs.AnimationLibrary;

namespace ModularRender.App.UI;

/// <summary>
/// In-app creator and validator dialog for authoring, inspecting, validating (schema + clip existence +
/// automated Pose Continuity Scoring), and exporting portable <c>.mrpack</c> / <c>.mranim</c> bundles.
/// </summary>
public sealed partial class PackCreatorDialog : Window
{
    private sealed class DraftClipOverride
    {
        public BodyPartMask AffectedBodyParts { get; set; } = BodyPartMask.RightArm | BodyPartMask.RightHand;
        public string File { get; set; } = string.Empty;
        public string Clip { get; set; } = string.Empty;
        public bool Loop { get; set; } = true;
        public bool ApplyToTransitions { get; set; }
        public float Speed { get; set; } = 1.0f;
        public string? SourcePackId { get; set; }
    }

    private sealed class DraftAnimation
    {
        public string GroupId { get; set; } = "emote";
        public string AnimationId { get; set; } = "custom_anim";
        public string DisplayName { get; set; } = "Custom Animation";
        public string InheritsFrom { get; set; } = string.Empty;
        public bool OverrideMotionAndTiming { get; set; } = true;
        public bool Loop { get; set; }
        public MotionMode MotionMode { get; set; } = MotionMode.InPlace;
        public float RootVelocityMps { get; set; }
        public string MainFile { get; set; } = "clips/stand_relaxed.glb";
        public string MainClip { get; set; } = "StandRelaxed";
        public float? MainTrimStartSeconds { get; set; }
        public float? MainTrimEndSeconds { get; set; }
        public string EnterFile { get; set; } = string.Empty;
        public string EnterClip { get; set; } = string.Empty;
        public string ExitFile { get; set; } = string.Empty;
        public string ExitClip { get; set; } = string.Empty;
        public string ParentGroupsCsv { get; set; } = "idle";
        public string EntryStance { get; set; } = "standing";
        public string ExitStance { get; set; } = "standing";
        public string NeutralPointsCsv { get; set; } = "0.0";
        public float DefaultBlendSeconds { get; set; } = 0.15f;
        public string TagsCsv { get; set; } = "custom";
        public string CompatibleBodyTypesCsv { get; set; } = string.Empty;
        public BodyPartMask AffectedBodyParts { get; set; } = BodyPartMask.FullBody;
        public List<DraftClipOverride> ClipOverrides { get; set; } = [];
        public IReadOnlyList<AnimationParameterDefinition> Parameters { get; set; } = [];
        public IReadOnlyList<SyncParticipantDefinition>? Participants { get; set; }
        public string? SourcePackId { get; set; }
    }

    private readonly CoreAnimationLibrary _library;
    private readonly GltfHumanoidRigAdapter _rigAdapter;
    private readonly IPackAssetResolver _assetResolver;
    private readonly GltfPoseContinuityProvider _continuityProvider;

    private readonly OptionButton _templateOption;
    private readonly LineEdit _packIdEdit;
    private readonly LineEdit _packNameEdit;
    private readonly LineEdit _packVersionEdit;
    private readonly LineEdit _packAuthorEdit;
    private readonly LineEdit _packLicenseEdit;
    private readonly LineEdit _packDescEdit;

    private readonly ItemList _animList;
    private readonly LineEdit _animGroupEdit;
    private readonly LineEdit _animIdEdit;
    private readonly LineEdit _animNameEdit;
    private readonly LineEdit _inheritsFromEdit;
    private readonly OptionButton _inheritsFromPicker;
    private readonly Label _inheritsStatusLabel;
    private readonly CheckBox _overrideMotionTimingCheck;
    private readonly CheckBox _animLoopCheck;
    private readonly OptionButton _motionModeOption;
    private readonly SpinBox _rootVelSpin;
    private readonly LineEdit _mainFileEdit;
    private readonly LineEdit _mainClipEdit;
    private readonly LineEdit _enterFileEdit;
    private readonly LineEdit _enterClipEdit;
    private readonly LineEdit _exitFileEdit;
    private readonly LineEdit _exitClipEdit;
    private readonly LineEdit _parentGroupsEdit;
    private readonly LineEdit _entryStanceEdit;
    private readonly LineEdit _exitStanceEdit;
    private readonly LineEdit _neutralPointsEdit;
    private readonly Label _mainTrimBadgeLabel;
    private readonly SpinBox _blendSpin;
    private readonly LineEdit _tagsEdit;
    private readonly LineEdit _compatibleBodyTypesEdit;
    private readonly OptionButton _bodyPartsPresetOption;
    private readonly VBoxContainer _clipOverridesBox;
    private readonly CheckBox _importAfterExportCheck;
    private readonly RichTextLabel _validationReport;

    private readonly List<DraftAnimation> _draftAnims = [];
    private int _selectedAnimIndex = -1;
    private bool _suppressUiEvents;
    private FileDialog? _activeFileDialog;
    private readonly bool _isHeadless;

    public PackCreatorDialog(
        CoreAnimationLibrary library,
        GltfHumanoidRigAdapter rigAdapter,
        IPackAssetResolver assetResolver,
        GltfPoseContinuityProvider continuityProvider)
    {
        _library = library ?? throw new ArgumentNullException(nameof(library));
        _rigAdapter = rigAdapter ?? throw new ArgumentNullException(nameof(rigAdapter));
        _assetResolver = assetResolver ?? throw new ArgumentNullException(nameof(assetResolver));
        _continuityProvider = continuityProvider ?? throw new ArgumentNullException(nameof(continuityProvider));
        _isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);

        Title = Loc.T("pack_creator.title");
        Size = new Vector2I(1180, 820);
        MinSize = new Vector2I(860, 620);
        Visible = false;
        Transient = true;
        Exclusive = true;
        CloseRequested += Hide;

        var bg = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        bg.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(bg);

        var root = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        root.AddThemeConstantOverride("separation", 6);
        bg.AddChild(root);

        // 1. Top Toolbar (Template Loader + Validate + Export)
        var topBar = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        root.AddChild(topBar);

        topBar.AddChild(new Label { Text = Loc.T("pack_creator.template_label") });
        _templateOption = new OptionButton { CustomMinimumSize = new Vector2(210, 0) };
        topBar.AddChild(_templateOption);

        var loadTemplateBtn = new Button { Text = Loc.T("pack_creator.load_template") };
        loadTemplateBtn.Pressed += OnLoadTemplatePressed;
        topBar.AddChild(loadTemplateBtn);

        topBar.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });

        var validateBtn = new Button { Text = Loc.T("pack_creator.validate") };
        validateBtn.Pressed += RunValidationAndDisplay;
        topBar.AddChild(validateBtn);

        var exportSingleBtn = new Button { Text = Loc.T("pack_creator.export_mranim") };
        exportSingleBtn.Pressed += () => PromptExportArchive(singleAnimationOnly: true);
        topBar.AddChild(exportSingleBtn);

        var exportPackBtn = new Button { Text = Loc.T("pack_creator.export_mrpack") };
        exportPackBtn.Pressed += () => PromptExportArchive(singleAnimationOnly: false);
        topBar.AddChild(exportPackBtn);

        // 2. Main Split (Left: Pack Metadata + Anim List | Right: Selected Animation Form)
        var mainSplit = new HSplitContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SplitOffsets = [320]
        };
        root.AddChild(mainSplit);

        var leftCol = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        mainSplit.AddChild(leftCol);

        leftCol.AddChild(new Label { Text = Loc.T("pack_creator.pack_metadata"), ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel });
        var metaGrid = new GridContainer { Columns = 2, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        leftCol.AddChild(metaGrid);

        _packIdEdit = AddFieldRow(metaGrid, Loc.T("pack_creator.pack_id"), "custom_pack");
        _packNameEdit = AddFieldRow(metaGrid, Loc.T("pack_creator.name"), "My Custom Pack");
        _packVersionEdit = AddFieldRow(metaGrid, Loc.T("pack_creator.version"), "1.0.0");
        _packAuthorEdit = AddFieldRow(metaGrid, Loc.T("pack_creator.author"), "Creator");
        _packLicenseEdit = AddFieldRow(metaGrid, Loc.T("pack_creator.license"), "CC0-1.0");
        _packDescEdit = AddFieldRow(metaGrid, Loc.T("pack_creator.description"), "Modular animation pack.");

        leftCol.AddChild(new HSeparator());
        var animListHeader = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        leftCol.AddChild(animListHeader);
        animListHeader.AddChild(new Label
        {
            Text = Loc.T("pack_creator.animations"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });

        var addAnimBtn = new Button { Text = "+" };
        addAnimBtn.Pressed += AddNewDraftAnimation;
        animListHeader.AddChild(addAnimBtn);

        var dupAnimBtn = new Button { Text = Loc.T("pack_creator.dup_btn") };
        dupAnimBtn.Pressed += DuplicateSelectedDraftAnimation;
        animListHeader.AddChild(dupAnimBtn);

        var delAnimBtn = new Button { Text = "-" };
        delAnimBtn.Pressed += RemoveSelectedDraftAnimation;
        animListHeader.AddChild(delAnimBtn);

        _animList = new ItemList
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        _animList.ItemSelected += idx => SelectDraftAnimation((int)idx);
        leftCol.AddChild(_animList);

        // Right Column: Selected Animation Editor
        var rightScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        mainSplit.AddChild(rightScroll);

        var rightCol = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        rightScroll.AddChild(rightCol);

        rightCol.AddChild(new Label { Text = Loc.T("pack_creator.selected_anim"), ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel });
        var animGrid = new GridContainer { Columns = 2, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        rightCol.AddChild(animGrid);

        _animGroupEdit = AddFieldRow(animGrid, Loc.T("pack_creator.group_id"), "emote", OnAnimFieldChanged);
        _animIdEdit = AddFieldRow(animGrid, Loc.T("pack_creator.anim_id"), "custom_anim", OnAnimFieldChanged);
        _animNameEdit = AddFieldRow(animGrid, Loc.T("pack_creator.display_name"), "Custom Animation", OnAnimFieldChanged);

        animGrid.AddChild(new Label { Text = Loc.T("pack_creator.inherits_from") });
        var inheritsRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _inheritsFromEdit = new LineEdit
        {
            PlaceholderText = Loc.T("pack_creator.inherits_placeholder"),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _inheritsFromEdit.TextChanged += OnInheritsFromTextChanged;
        inheritsRow.AddChild(_inheritsFromEdit);

        _inheritsFromPicker = new OptionButton
        {
            CustomMinimumSize = new Vector2(180, 0),
            FitToLongestItem = false,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };
        _inheritsFromPicker.ItemSelected += OnInheritsFromPickerSelected;
        inheritsRow.AddChild(_inheritsFromPicker);
        animGrid.AddChild(inheritsRow);

        animGrid.AddChild(new Control());
        _inheritsStatusLabel = new Label
        {
            Visible = false,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        animGrid.AddChild(_inheritsStatusLabel);

        animGrid.AddChild(new Label { Text = Loc.T("pack_creator.override_motion_timing") });
        _overrideMotionTimingCheck = new CheckBox
        {
            Text = Loc.T("pack_creator.override_motion_timing_check"),
            ButtonPressed = true
        };
        _overrideMotionTimingCheck.Toggled += _ =>
        {
            ApplyUiToSelectedDraft();
            RefreshInheritancePreviewAndState();
        };
        animGrid.AddChild(_overrideMotionTimingCheck);

        animGrid.AddChild(new Label { Text = Loc.T("pack_creator.looping") });
        _animLoopCheck = new CheckBox { Text = Loc.T("pack_creator.loop_main_clip") };
        _animLoopCheck.Toggled += _ => ApplyUiToSelectedDraft();
        animGrid.AddChild(_animLoopCheck);

        animGrid.AddChild(new Label { Text = Loc.T("pack_creator.motion_mode") });
        _motionModeOption = new OptionButton();
        _motionModeOption.AddItem(Loc.T("pack_creator.motion_in_place"), (int)MotionMode.InPlace);
        _motionModeOption.AddItem(Loc.T("pack_creator.motion_root_motion"), (int)MotionMode.RootMotion);
        _motionModeOption.ItemSelected += _ => ApplyUiToSelectedDraft();
        animGrid.AddChild(_motionModeOption);

        animGrid.AddChild(new Label { Text = Loc.T("pack_creator.root_velocity") });
        _rootVelSpin = new SpinBox { MinValue = 0.0, MaxValue = 12.0, Step = 0.05 };
        _rootVelSpin.ValueChanged += _ => ApplyUiToSelectedDraft();
        animGrid.AddChild(_rootVelSpin);

        (_mainFileEdit, _mainClipEdit) = AddClipRows(animGrid, Loc.T("pack_creator.main_clip"), browseTag: "main");

        animGrid.AddChild(new Label { Text = Loc.T("pack_creator.main_trim_label") });
        var mainTrimRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        mainTrimRow.AddThemeConstantOverride("separation", 6);
        _mainTrimBadgeLabel = new Label
        {
            Text = Loc.T("pack_creator.trim_full_clip"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        mainTrimRow.AddChild(_mainTrimBadgeLabel);
        var trimSliceBtn = new Button
        {
            Text = Loc.T("pack_creator.trim_slice_btn"),
            TooltipText = Loc.T("pack_creator.trim_slice_tooltip")
        };
        trimSliceBtn.Pressed += RequestTrimMainClip;
        mainTrimRow.AddChild(trimSliceBtn);
        animGrid.AddChild(mainTrimRow);

        (_enterFileEdit, _enterClipEdit) = AddClipRows(animGrid, Loc.T("pack_creator.enter_clip_opt"), browseTag: "enter");
        (_exitFileEdit, _exitClipEdit) = AddClipRows(animGrid, Loc.T("pack_creator.exit_clip_opt"), browseTag: "exit");

        _parentGroupsEdit = AddFieldRow(animGrid, Loc.T("pack_creator.parent_groups"), "idle", OnAnimFieldChanged);
        _entryStanceEdit = AddFieldRow(animGrid, Loc.T("pack_creator.entry_stance"), "standing", OnAnimFieldChanged);
        _exitStanceEdit = AddFieldRow(animGrid, Loc.T("pack_creator.exit_stance"), "standing", OnAnimFieldChanged);
        _neutralPointsEdit = AddFieldRow(animGrid, Loc.T("pack_creator.neutral_points"), "0.0", OnAnimFieldChanged);

        animGrid.AddChild(new Label { Text = Loc.T("pack_creator.default_blend") });
        _blendSpin = new SpinBox { MinValue = 0.0, MaxValue = 2.0, Step = 0.01, Value = 0.15 };
        _blendSpin.ValueChanged += _ => ApplyUiToSelectedDraft();
        animGrid.AddChild(_blendSpin);

        _tagsEdit = AddFieldRow(animGrid, Loc.T("pack_creator.tags_csv"), "custom", OnAnimFieldChanged);
        _compatibleBodyTypesEdit = AddFieldRow(animGrid, Loc.T("pack_creator.body_types_csv"), "", OnAnimFieldChanged);
        _compatibleBodyTypesEdit.PlaceholderText = Loc.T("pack_creator.body_types_placeholder");

        animGrid.AddChild(new Label { Text = Loc.T("pack_creator.affected_body_parts") });
        _bodyPartsPresetOption = new OptionButton();
        _bodyPartsPresetOption.AddItem(Loc.T("pack_creator.parts_full_body"), (int)BodyPartMask.FullBody);
        _bodyPartsPresetOption.AddItem(Loc.T("pack_creator.parts_upper_body"), (int)BodyPartMask.UpperBody);
        _bodyPartsPresetOption.AddItem(Loc.T("pack_creator.parts_lower_body"), (int)BodyPartMask.LowerBody);
        _bodyPartsPresetOption.AddItem(Loc.T("pack_creator.parts_arms_hands"), (int)BodyPartMask.ArmsAndHands);
        _bodyPartsPresetOption.AddItem(Loc.T("pack_creator.parts_right_arm_head"), (int)(BodyPartMask.RightArm | BodyPartMask.RightHand | BodyPartMask.Head));
        _bodyPartsPresetOption.AddItem(Loc.T("pack_creator.parts_head_torso"), (int)(BodyPartMask.Head | BodyPartMask.SpineTorso));
        _bodyPartsPresetOption.ItemSelected += _ => ApplyUiToSelectedDraft();
        animGrid.AddChild(_bodyPartsPresetOption);

        // Body-Part Clip Overrides section (for selective body-part overrides on inherited/derived animations)
        rightCol.AddChild(new HSeparator());
        var ovHeader = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        rightCol.AddChild(ovHeader);
        ovHeader.AddChild(new Label
        {
            Text = Loc.T("pack_creator.clip_overrides_header"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });
        var addOverrideBtn = new Button { Text = Loc.T("pack_creator.add_clip_override") };
        addOverrideBtn.Pressed += AddClipOverrideToSelectedDraft;
        ovHeader.AddChild(addOverrideBtn);

        _clipOverridesBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _clipOverridesBox.AddThemeConstantOverride("separation", 4);
        rightCol.AddChild(_clipOverridesBox);

        // 3. Bottom Validation Report & Options
        var bottomBar = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        root.AddChild(bottomBar);
        bottomBar.AddChild(new Label
        {
            Text = Loc.T("pack_creator.validation_report"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        });
        _importAfterExportCheck = new CheckBox
        {
            Text = Loc.T("pack_creator.import_after_export"),
            ButtonPressed = true
        };
        bottomBar.AddChild(_importAfterExportCheck);

        _validationReport = new RichTextLabel
        {
            BbcodeEnabled = true,
            CustomMinimumSize = new Vector2(0, 145),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        root.AddChild(_validationReport);
    }

    public event Action<string>? PackExportedAndRequestedImport;
    public event Action<string, bool>? StatusReported;
    public event Action<string, string?, float?, float?, bool, IReadOnlyList<float>, Action<MotionImportDialog.ImportedMotionSpec>>? OpenClipTrimmerRequested;

    public void OpenCreator()
    {
        RebuildTemplateOptions();
        if (_draftAnims.Count == 0)
            InitializeBlankDraft();

        RunValidationAndDisplay();

        var desired = new Vector2I(1180, 820);
        var minContent = GetContentsMinimumSize();
        var contentW = (int)MathF.Ceiling(minContent.X) + 32;
        var contentH = (int)MathF.Ceiling(minContent.Y) + 32;
        var targetW = Math.Max(desired.X, contentW);
        var targetH = Math.Max(desired.Y, contentH);

        if (!_isHeadless)
        {
            var screenIdx = DisplayServer.WindowGetCurrentScreen();
            var usable = DisplayServer.ScreenGetUsableRect(screenIdx);
            if (usable.Size.X > 400 && usable.Size.Y > 300)
            {
                targetW = Math.Min(targetW, (int)(usable.Size.X * 0.92f));
                targetH = Math.Min(targetH, (int)(usable.Size.Y * 0.90f));
            }
        }

        var targetSize = new Vector2I(Math.Max(MinSize.X, targetW), Math.Max(MinSize.Y, targetH));
        Size = targetSize;
        PopupCentered(targetSize);
    }

    private void RebuildTemplateOptions()
    {
        _templateOption.Clear();
        _templateOption.AddItem(Loc.T("pack_creator.blank_starter"), 0);
        _templateOption.SetItemMetadata(0, string.Empty);

        var idx = 1;
        foreach (var pack in _library.Packs.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
        {
            _templateOption.AddItem(Loc.Format("pack_creator.clone_pack", pack.Name), idx);
            _templateOption.SetItemMetadata(idx, pack.PackId);
            idx++;
        }

        _templateOption.Selected = 0;
    }

    private void OnLoadTemplatePressed()
    {
        var meta = _templateOption.GetItemMetadata(_templateOption.Selected);
        var packId = meta.VariantType == Variant.Type.String ? meta.AsString() : string.Empty;
        if (string.IsNullOrEmpty(packId) || !_library.Packs.TryGetValue(packId, out var pack))
        {
            InitializeBlankDraft();
            RunValidationAndDisplay();
            return;
        }

        _suppressUiEvents = true;
        _packIdEdit.Text = $"{pack.PackId}_custom";
        _packNameEdit.Text = $"{pack.Name} (Custom)";
        _packVersionEdit.Text = pack.Version;
        _packAuthorEdit.Text = pack.Author ?? "Creator";
        _packLicenseEdit.Text = pack.License ?? "CC0-1.0";
        _packDescEdit.Text = pack.Description ?? string.Empty;

        _draftAnims.Clear();
        foreach (var anim in pack.GetNormalizedAnimations())
        {
            var isDerived = anim.HasBaseAnimation;
            var hasMotionOverride = !isDerived ||
                                    anim.HasExplicitLoop ||
                                    anim.HasExplicitMotionMode ||
                                    anim.RootVelocityMetersPerSecond.HasValue ||
                                    anim.HasExplicitDefaultBlendSeconds ||
                                    anim.HasExplicitAffectedBodyParts;

            _draftAnims.Add(new DraftAnimation
            {
                GroupId = anim.GroupId,
                AnimationId = anim.AnimationId,
                DisplayName = anim.EffectiveDisplayName,
                InheritsFrom = anim.InheritsFrom ?? string.Empty,
                OverrideMotionAndTiming = hasMotionOverride,
                Loop = anim.Loop,
                MotionMode = anim.MotionMode,
                RootVelocityMps = anim.RootVelocityMetersPerSecond ?? 0f,
                MainFile = anim.Main?.File ?? string.Empty,
                MainClip = anim.Main?.Clip ?? string.Empty,
                MainTrimStartSeconds = anim.Main?.TrimStartSeconds,
                MainTrimEndSeconds = anim.Main?.TrimEndSeconds,
                EnterFile = anim.Enter?.File ?? string.Empty,
                EnterClip = anim.Enter?.Clip ?? string.Empty,
                ExitFile = anim.Exit?.File ?? string.Empty,
                ExitClip = anim.Exit?.Clip ?? string.Empty,
                ParentGroupsCsv = isDerived && !anim.HasExplicitParentGroups
                    ? string.Empty
                    : string.Join(", ", anim.ParentGroups),
                EntryStance = anim.EntryStance ?? string.Empty,
                ExitStance = anim.ExitStance ?? string.Empty,
                NeutralPointsCsv = isDerived && !anim.HasExplicitNeutralPoints
                    ? string.Empty
                    : string.Join(", ", anim.NeutralPoints.Select(n => n.ToString("0.##", CultureInfo.InvariantCulture))),
                DefaultBlendSeconds = anim.DefaultBlendSeconds,
                TagsCsv = string.Join(", ", anim.Tags),
                CompatibleBodyTypesCsv = isDerived && !anim.HasExplicitCompatibleBodyTypes
                    ? string.Empty
                    : string.Join(", ", anim.CompatibleBodyTypes),
                AffectedBodyParts = anim.AffectedBodyParts,
                ClipOverrides = anim.ClipOverrides.Select(ov => new DraftClipOverride
                {
                    AffectedBodyParts = ov.AffectedBodyParts,
                    File = ov.Clip.File,
                    Clip = ov.Clip.Clip,
                    Loop = ov.Loop,
                    ApplyToTransitions = ov.ApplyToTransitions,
                    Speed = ov.Speed,
                    SourcePackId = ov.Clip.SourcePackId ?? pack.PackId
                }).ToList(),
                Parameters = anim.Parameters,
                Participants = anim.Participants,
                SourcePackId = pack.PackId
            });
        }

        _suppressUiEvents = false;
        RefreshDraftAnimList(selectIndex: _draftAnims.Count > 0 ? 0 : -1);
        RunValidationAndDisplay();
    }

    private void InitializeBlankDraft()
    {
        _suppressUiEvents = true;
        _packIdEdit.Text = "custom_pack";
        _packNameEdit.Text = "My Modular Pack";
        _packVersionEdit.Text = "1.0.0";
        _packAuthorEdit.Text = "Creator";
        _packLicenseEdit.Text = "CC0-1.0";
        _packDescEdit.Text = "Custom modular animation pack created in Modular Render.";

        _draftAnims.Clear();
        var starterPackId = _library.Packs.ContainsKey("builtin_starter") ? "builtin_starter" : null;
        _draftAnims.Add(new DraftAnimation
        {
            GroupId = "idle",
            AnimationId = "custom_idle",
            DisplayName = "Custom Idle",
            Loop = true,
            MotionMode = MotionMode.InPlace,
            MainFile = "clips/stand_relaxed.glb",
            MainClip = "StandRelaxed",
            ParentGroupsCsv = "idle",
            EntryStance = "standing",
            ExitStance = "standing",
            NeutralPointsCsv = "0.0",
            DefaultBlendSeconds = 0.15f,
            TagsCsv = "custom, idle",
            AffectedBodyParts = BodyPartMask.FullBody,
            SourcePackId = starterPackId
        });
        _suppressUiEvents = false;
        RefreshDraftAnimList(selectIndex: 0);
    }

    private void AddNewDraftAnimation()
    {
        var idx = _draftAnims.Count + 1;
        _draftAnims.Add(new DraftAnimation
        {
            GroupId = "emote",
            AnimationId = $"custom_anim_{idx}",
            DisplayName = $"Custom Animation {idx}",
            MainFile = "clips/wave_hello.glb",
            MainClip = "WaveHello",
            SourcePackId = _library.Packs.ContainsKey("builtin_starter") ? "builtin_starter" : null
        });
        RefreshDraftAnimList(selectIndex: _draftAnims.Count - 1);
        RunValidationAndDisplay();
    }

    private void DuplicateSelectedDraftAnimation()
    {
        if (_selectedAnimIndex < 0 || _selectedAnimIndex >= _draftAnims.Count)
            return;

        var src = _draftAnims[_selectedAnimIndex];
        _draftAnims.Add(new DraftAnimation
        {
            GroupId = src.GroupId,
            AnimationId = $"{src.AnimationId}_copy",
            DisplayName = $"{src.DisplayName} (Copy)",
            InheritsFrom = src.InheritsFrom,
            OverrideMotionAndTiming = src.OverrideMotionAndTiming,
            Loop = src.Loop,
            MotionMode = src.MotionMode,
            RootVelocityMps = src.RootVelocityMps,
            MainFile = src.MainFile,
            MainClip = src.MainClip,
            MainTrimStartSeconds = src.MainTrimStartSeconds,
            MainTrimEndSeconds = src.MainTrimEndSeconds,
            EnterFile = src.EnterFile,
            EnterClip = src.EnterClip,
            ExitFile = src.ExitFile,
            ExitClip = src.ExitClip,
            ParentGroupsCsv = src.ParentGroupsCsv,
            EntryStance = src.EntryStance,
            ExitStance = src.ExitStance,
            NeutralPointsCsv = src.NeutralPointsCsv,
            DefaultBlendSeconds = src.DefaultBlendSeconds,
            TagsCsv = src.TagsCsv,
            CompatibleBodyTypesCsv = src.CompatibleBodyTypesCsv,
            AffectedBodyParts = src.AffectedBodyParts,
            ClipOverrides = src.ClipOverrides.Select(ov => new DraftClipOverride
            {
                AffectedBodyParts = ov.AffectedBodyParts,
                File = ov.File,
                Clip = ov.Clip,
                Loop = ov.Loop,
                ApplyToTransitions = ov.ApplyToTransitions,
                Speed = ov.Speed,
                SourcePackId = ov.SourcePackId
            }).ToList(),
            Parameters = src.Parameters,
            Participants = src.Participants,
            SourcePackId = src.SourcePackId
        });
        RefreshDraftAnimList(selectIndex: _draftAnims.Count - 1);
        RunValidationAndDisplay();
    }

    private void RemoveSelectedDraftAnimation()
    {
        if (_selectedAnimIndex < 0 || _selectedAnimIndex >= _draftAnims.Count)
            return;

        _draftAnims.RemoveAt(_selectedAnimIndex);
        var next = Math.Min(_selectedAnimIndex, _draftAnims.Count - 1);
        RefreshDraftAnimList(selectIndex: next);
        RunValidationAndDisplay();
    }

    private void RefreshDraftAnimList(int selectIndex)
    {
        _animList.Clear();
        foreach (var d in _draftAnims)
            _animList.AddItem(FormatDraftListLabel(d));

        if (selectIndex >= 0 && selectIndex < _draftAnims.Count)
        {
            _animList.Select(selectIndex);
            SelectDraftAnimation(selectIndex);
        }
        else
        {
            _selectedAnimIndex = -1;
            RebuildClipOverridesUi();
        }
    }

    private static string FormatDraftListLabel(DraftAnimation d)
    {
        var inh = string.IsNullOrWhiteSpace(d.InheritsFrom) ? string.Empty : $" ↳ {d.InheritsFrom}";
        return $"[{d.GroupId}] {d.DisplayName} ({d.AnimationId}){inh}";
    }

    private void SelectDraftAnimation(int index)
    {
        if (index < 0 || index >= _draftAnims.Count)
        {
            _selectedAnimIndex = -1;
            return;
        }

        _selectedAnimIndex = index;
        var d = _draftAnims[index];
        _suppressUiEvents = true;
        _animGroupEdit.Text = d.GroupId;
        _animIdEdit.Text = d.AnimationId;
        _animNameEdit.Text = d.DisplayName;
        _inheritsFromEdit.Text = d.InheritsFrom;
        RebuildInheritsFromPicker(d);
        _overrideMotionTimingCheck.ButtonPressed = d.OverrideMotionAndTiming;
        _animLoopCheck.ButtonPressed = d.Loop;
        _motionModeOption.Selected = _motionModeOption.GetItemIndex((int)d.MotionMode);
        _rootVelSpin.Value = d.RootVelocityMps;
        _mainFileEdit.Text = d.MainFile;
        _mainClipEdit.Text = d.MainClip;
        UpdateMainTrimBadge(d);
        _enterFileEdit.Text = d.EnterFile;
        _enterClipEdit.Text = d.EnterClip;
        _exitFileEdit.Text = d.ExitFile;
        _exitClipEdit.Text = d.ExitClip;
        _parentGroupsEdit.Text = d.ParentGroupsCsv;
        _entryStanceEdit.Text = d.EntryStance;
        _exitStanceEdit.Text = d.ExitStance;
        _neutralPointsEdit.Text = d.NeutralPointsCsv;
        _blendSpin.Value = d.DefaultBlendSeconds;
        _tagsEdit.Text = d.TagsCsv;
        _compatibleBodyTypesEdit.Text = d.CompatibleBodyTypesCsv;
        var maskIdx = _bodyPartsPresetOption.GetItemIndex((int)d.AffectedBodyParts);
        _bodyPartsPresetOption.Selected = maskIdx >= 0 ? maskIdx : 0;
        _suppressUiEvents = false;

        RebuildClipOverridesUi();
        RefreshInheritancePreviewAndState();
    }

    private void OnAnimFieldChanged(string _) => ApplyUiToSelectedDraft();

    private void OnInheritsFromTextChanged(string _)
    {
        if (_suppressUiEvents)
            return;

        ApplyUiToSelectedDraft();
        RefreshInheritancePreviewAndState();
    }

    private void OnInheritsFromPickerSelected(long idx)
    {
        if (_suppressUiEvents || _selectedAnimIndex < 0 || _selectedAnimIndex >= _draftAnims.Count)
            return;

        var meta = _inheritsFromPicker.GetItemMetadata((int)idx);
        var chosen = meta.VariantType == Variant.Type.String ? meta.AsString() : string.Empty;
        var d = _draftAnims[_selectedAnimIndex];
        var wasStandalone = string.IsNullOrWhiteSpace(d.InheritsFrom);

        _suppressUiEvents = true;
        _inheritsFromEdit.Text = chosen;
        if (wasStandalone && !string.IsNullOrWhiteSpace(chosen))
        {
            // When newly switching a standalone draft onto a base animation, default to inheriting
            // base timing/motion/mask so creators don't accidentally clobber the base animation.
            _overrideMotionTimingCheck.ButtonPressed = false;
        }
        else if (string.IsNullOrWhiteSpace(chosen))
        {
            _overrideMotionTimingCheck.ButtonPressed = true;
        }
        _suppressUiEvents = false;

        ApplyUiToSelectedDraft();
        RefreshInheritancePreviewAndState();
        RunValidationAndDisplay();
    }

    private void RebuildInheritsFromPicker(DraftAnimation currentDraft)
    {
        _inheritsFromPicker.Clear();
        _inheritsFromPicker.AddItem(Loc.T("pack_creator.inherits_none"), 0);
        _inheritsFromPicker.SetItemMetadata(0, string.Empty);

        var selectedIdx = 0;
        var itemIdx = 1;
        var currentLocalId = $"{currentDraft.GroupId}:{currentDraft.AnimationId}";

        foreach (var other in _draftAnims)
        {
            if (ReferenceEquals(other, currentDraft))
                continue;

            var otherLocal = $"{other.GroupId}:{other.AnimationId}";
            if (string.Equals(otherLocal, currentLocalId, StringComparison.Ordinal))
                continue;

            _inheritsFromPicker.AddItem(Loc.Format("pack_creator.inherits_draft_item", other.DisplayName, otherLocal), itemIdx);
            _inheritsFromPicker.SetItemMetadata(itemIdx, otherLocal);
            if (string.Equals(currentDraft.InheritsFrom.Trim(), otherLocal, StringComparison.Ordinal))
                selectedIdx = itemIdx;
            itemIdx++;
        }

        foreach (var anim in _library.Animations.Values
                     .OrderBy(a => a.PackId, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(a => a.GroupId, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(a => a.EffectiveDisplayName, StringComparer.OrdinalIgnoreCase))
        {
            _inheritsFromPicker.AddItem(
                Loc.Format("pack_creator.inherits_library_item", anim.PackId ?? "lib", anim.EffectiveDisplayName, anim.LocalId),
                itemIdx);
            _inheritsFromPicker.SetItemMetadata(itemIdx, anim.Id);
            if (string.Equals(currentDraft.InheritsFrom.Trim(), anim.Id, StringComparison.Ordinal))
                selectedIdx = itemIdx;
            itemIdx++;
        }

        _inheritsFromPicker.Selected = selectedIdx;
    }

    private void RefreshInheritancePreviewAndState()
    {
        if (_selectedAnimIndex < 0 || _selectedAnimIndex >= _draftAnims.Count)
            return;

        var d = _draftAnims[_selectedAnimIndex];
        var hasBase = !string.IsNullOrWhiteSpace(d.InheritsFrom);
        _overrideMotionTimingCheck.Disabled = !hasBase;

        var motionEditable = !hasBase || d.OverrideMotionAndTiming;
        _animLoopCheck.Disabled = !motionEditable;
        _motionModeOption.Disabled = !motionEditable;
        _rootVelSpin.Editable = motionEditable;
        _blendSpin.Editable = motionEditable;
        _bodyPartsPresetOption.Disabled = !motionEditable;

        if (!hasBase)
        {
            _inheritsStatusLabel.Visible = false;
            _mainFileEdit.PlaceholderText = string.Empty;
            _mainClipEdit.PlaceholderText = string.Empty;
            _enterFileEdit.PlaceholderText = string.Empty;
            _enterClipEdit.PlaceholderText = string.Empty;
            _exitFileEdit.PlaceholderText = string.Empty;
            _exitClipEdit.PlaceholderText = string.Empty;
            _parentGroupsEdit.PlaceholderText = string.Empty;
            _entryStanceEdit.PlaceholderText = string.Empty;
            _exitStanceEdit.PlaceholderText = string.Empty;
            _neutralPointsEdit.PlaceholderText = string.Empty;
            _compatibleBodyTypesEdit.PlaceholderText = Loc.T("pack_creator.body_types_placeholder");
            return;
        }

        var (manifest, _, _) = BuildCandidatePackage(singleAnimationOnly: false, applyUiFirst: false);
        var normalized = manifest.GetNormalizedAnimations();
        var resolution = AnimationInheritanceResolver.ResolveAll(normalized, _library.Animations);
        var currentAnim = _selectedAnimIndex < normalized.Count ? normalized[_selectedAnimIndex] : null;
        var resolvedBase = ResolveBasePreviewAnimation(d, manifest.PackId, resolution.ResolvedAnimations);

        var palette = WorkspaceThemeManager.CurrentPalette;
        _inheritsStatusLabel.Visible = true;
        if (currentAnim is not null && resolution.IssuesByAnimationId.TryGetValue(currentAnim.Id, out var issue))
        {
            _inheritsStatusLabel.Text = Loc.Format("pack_creator.inherits_status_error", issue.Message);
            WorkspaceThemeManager.SetLabelColor(_inheritsStatusLabel, palette.SeverityError);
        }
        else if (resolvedBase is not null)
        {
            _inheritsStatusLabel.Text = Loc.Format("pack_creator.inherits_status_resolved", resolvedBase.EffectiveDisplayName);
            WorkspaceThemeManager.SetLabelColor(_inheritsStatusLabel, palette.SeveritySuccess);

            _mainFileEdit.PlaceholderText = resolvedBase.Main is not null
                ? Loc.Format("pack_creator.inherited_placeholder", resolvedBase.Main.File)
                : string.Empty;
            _mainClipEdit.PlaceholderText = resolvedBase.Main is not null
                ? Loc.Format("pack_creator.inherited_placeholder", resolvedBase.Main.Clip)
                : string.Empty;
            _enterFileEdit.PlaceholderText = resolvedBase.Enter is not null
                ? Loc.Format("pack_creator.inherited_placeholder", resolvedBase.Enter.File)
                : string.Empty;
            _enterClipEdit.PlaceholderText = resolvedBase.Enter is not null
                ? Loc.Format("pack_creator.inherited_placeholder", resolvedBase.Enter.Clip)
                : string.Empty;
            _exitFileEdit.PlaceholderText = resolvedBase.Exit is not null
                ? Loc.Format("pack_creator.inherited_placeholder", resolvedBase.Exit.File)
                : string.Empty;
            _exitClipEdit.PlaceholderText = resolvedBase.Exit is not null
                ? Loc.Format("pack_creator.inherited_placeholder", resolvedBase.Exit.Clip)
                : string.Empty;
            _parentGroupsEdit.PlaceholderText = Loc.Format("pack_creator.inherited_placeholder", string.Join(", ", resolvedBase.ParentGroups));
            _entryStanceEdit.PlaceholderText = Loc.Format("pack_creator.inherited_placeholder", resolvedBase.EntryStance ?? "any");
            _exitStanceEdit.PlaceholderText = Loc.Format("pack_creator.inherited_placeholder", resolvedBase.EffectiveExitStance ?? "any");
            _neutralPointsEdit.PlaceholderText = Loc.Format(
                "pack_creator.inherited_placeholder",
                string.Join(", ", resolvedBase.NeutralPoints.Select(n => n.ToString("0.##", CultureInfo.InvariantCulture))));
            _compatibleBodyTypesEdit.PlaceholderText = resolvedBase.CompatibleBodyTypes.Count > 0
                ? Loc.Format("pack_creator.inherited_placeholder", string.Join(", ", resolvedBase.CompatibleBodyTypes))
                : Loc.T("pack_creator.body_types_placeholder");

            if (!d.OverrideMotionAndTiming)
            {
                _suppressUiEvents = true;
                _animLoopCheck.ButtonPressed = resolvedBase.Loop;
                _motionModeOption.Selected = _motionModeOption.GetItemIndex((int)resolvedBase.MotionMode);
                _rootVelSpin.Value = resolvedBase.RootVelocityMetersPerSecond ?? 0f;
                _blendSpin.Value = resolvedBase.DefaultBlendSeconds;
                var baseMaskIdx = _bodyPartsPresetOption.GetItemIndex((int)resolvedBase.AffectedBodyParts);
                if (baseMaskIdx >= 0)
                    _bodyPartsPresetOption.Selected = baseMaskIdx;
                _suppressUiEvents = false;
            }
        }
        else
        {
            _inheritsStatusLabel.Text = Loc.Format("pack_creator.inherits_status_missing", d.InheritsFrom.Trim());
            WorkspaceThemeManager.SetLabelColor(_inheritsStatusLabel, palette.SeverityWarning);
        }
    }

    private ModularAnimation? ResolveBasePreviewAnimation(
        DraftAnimation draft,
        string draftPackId,
        IReadOnlyDictionary<string, ModularAnimation> resolvedDrafts)
    {
        var rawRef = draft.InheritsFrom.Trim();
        if (string.IsNullOrWhiteSpace(rawRef))
            return null;

        var targetId = rawRef.Contains('/') ? rawRef : $"{draftPackId}/{rawRef}";
        if (resolvedDrafts.TryGetValue(targetId, out var fromDraft))
            return fromDraft;

        if (_library.TryGetAnimation(targetId, out var fromLib) && fromLib is not null)
            return fromLib;

        if (!rawRef.Contains('/') && _library.TryGetAnimation(rawRef, out var directLib) && directLib is not null)
            return directLib;

        return null;
    }

    private void AddClipOverrideToSelectedDraft()
    {
        if (_selectedAnimIndex < 0 || _selectedAnimIndex >= _draftAnims.Count)
            return;

        var d = _draftAnims[_selectedAnimIndex];
        d.ClipOverrides.Add(new DraftClipOverride
        {
            AffectedBodyParts = BodyPartMask.RightArm | BodyPartMask.RightHand,
            File = "clips/wave_hello.glb",
            Clip = "WaveHello",
            Loop = true,
            ApplyToTransitions = false,
            Speed = 1.0f,
            SourcePackId = d.SourcePackId ?? (_library.Packs.ContainsKey("builtin_starter") ? "builtin_starter" : null)
        });

        RebuildClipOverridesUi();
        RunValidationAndDisplay();
    }

    private void RebuildClipOverridesUi()
    {
        foreach (var child in _clipOverridesBox.GetChildren())
            child.QueueFree();

        if (_selectedAnimIndex < 0 || _selectedAnimIndex >= _draftAnims.Count)
            return;

        var d = _draftAnims[_selectedAnimIndex];
        if (d.ClipOverrides.Count == 0)
        {
            _clipOverridesBox.AddChild(new Label
            {
                Text = Loc.T("pack_creator.clip_overrides_empty"),
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
            });
            return;
        }

        for (var i = 0; i < d.ClipOverrides.Count; i++)
        {
            var ovIndex = i;
            var ov = d.ClipOverrides[ovIndex];

            var card = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            var vbox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            vbox.AddThemeConstantOverride("separation", 4);
            card.AddChild(vbox);

            var topRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            vbox.AddChild(topRow);

            topRow.AddChild(new Label { Text = Loc.T("pack_creator.override_parts_label") });
            var partsOpt = BuildOverrideBodyPartOption(ov.AffectedBodyParts);
            partsOpt.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            partsOpt.ItemSelected += sel =>
            {
                ov.AffectedBodyParts = (BodyPartMask)partsOpt.GetItemId((int)sel);
                RunValidationAndDisplay();
            };
            topRow.AddChild(partsOpt);

            var loopCheck = new CheckBox { Text = Loc.T("pack_creator.override_loop"), ButtonPressed = ov.Loop };
            loopCheck.Toggled += pressed => ov.Loop = pressed;
            topRow.AddChild(loopCheck);

            var transCheck = new CheckBox { Text = Loc.T("pack_creator.override_transitions"), ButtonPressed = ov.ApplyToTransitions };
            transCheck.Toggled += pressed => ov.ApplyToTransitions = pressed;
            topRow.AddChild(transCheck);

            topRow.AddChild(new Label { Text = Loc.T("pack_creator.override_speed") });
            var speedSpin = new SpinBox { MinValue = 0.1, MaxValue = 4.0, Step = 0.05, Value = ov.Speed, CustomMinimumSize = new Vector2(68, 0) };
            speedSpin.ValueChanged += val => ov.Speed = (float)val;
            topRow.AddChild(speedSpin);

            var removeBtn = new Button { Text = "-" };
            removeBtn.Pressed += () =>
            {
                if (ovIndex >= 0 && ovIndex < d.ClipOverrides.Count)
                {
                    d.ClipOverrides.RemoveAt(ovIndex);
                    RebuildClipOverridesUi();
                    RunValidationAndDisplay();
                }
            };
            topRow.AddChild(removeBtn);

            var clipRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            vbox.AddChild(clipRow);

            var fileEdit = new LineEdit
            {
                Text = ov.File,
                PlaceholderText = Loc.T("pack_creator.override_file_placeholder"),
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
            };
            fileEdit.TextChanged += txt => ov.File = txt.Trim();
            clipRow.AddChild(fileEdit);

            var clipEdit = new LineEdit
            {
                Text = ov.Clip,
                PlaceholderText = Loc.T("pack_creator.override_clip_placeholder"),
                CustomMinimumSize = new Vector2(140, 0)
            };
            clipEdit.TextChanged += txt => ov.Clip = txt.Trim();

            var browseBtn = new Button { Text = "..." };
            browseBtn.Pressed += () => BrowseClipOverrideFile(ovIndex, fileEdit, clipEdit);
            clipRow.AddChild(browseBtn);
            clipRow.AddChild(clipEdit);

            _clipOverridesBox.AddChild(card);
        }
    }

    private static OptionButton BuildOverrideBodyPartOption(BodyPartMask selected)
    {
        var opt = new OptionButton();
        (string Key, BodyPartMask Mask)[] presets =
        [
            ("pack_creator.parts_right_arm_hand", BodyPartMask.RightArm | BodyPartMask.RightHand),
            ("pack_creator.parts_left_arm_hand", BodyPartMask.LeftArm | BodyPartMask.LeftHand),
            ("pack_creator.parts_arms_hands", BodyPartMask.ArmsAndHands),
            ("pack_creator.parts_upper_body", BodyPartMask.UpperBody),
            ("pack_creator.parts_right_arm_head", BodyPartMask.RightArm | BodyPartMask.RightHand | BodyPartMask.Head),
            ("pack_creator.parts_head_torso", BodyPartMask.Head | BodyPartMask.SpineTorso),
            ("pack_creator.parts_head", BodyPartMask.Head),
            ("pack_creator.parts_face", BodyPartMask.FaceBlendshapes),
            ("pack_creator.parts_lower_body", BodyPartMask.LowerBody),
            ("pack_creator.parts_full_body", BodyPartMask.FullBody)
        ];

        var selectedIdx = 0;
        for (var i = 0; i < presets.Length; i++)
        {
            opt.AddItem(Loc.T(presets[i].Key), (int)presets[i].Mask);
            if (presets[i].Mask == selected)
                selectedIdx = i;
        }

        if (presets.All(p => p.Mask != selected) && selected != BodyPartMask.None)
        {
            opt.AddItem(BodyPartMaskUtility.FormatDisplay(selected), (int)selected);
            selectedIdx = presets.Length;
        }

        opt.Selected = selectedIdx;
        return opt;
    }

    private void BrowseClipOverrideFile(int overrideIndex, LineEdit fileEdit, LineEdit? clipEdit)
    {
        OpenFileDialog(
            FileDialog.FileModeEnum.OpenFile,
            Loc.T("pack_creator.select_clip_title"),
            ["*.glb, *.gltf, *.fbx, *.vpd, *.vmd, *.bvh ; 3D Animation / Pose File (glTF / FBX / MMD / BVH)"],
            null,
            selectedPath =>
            {
                if (_selectedAnimIndex < 0 || _selectedAnimIndex >= _draftAnims.Count)
                    return;

                var d = _draftAnims[_selectedAnimIndex];
                if (overrideIndex < 0 || overrideIndex >= d.ClipOverrides.Count)
                    return;

                var detectedClipName = Path.GetFileNameWithoutExtension(selectedPath);
                try
                {
                    var clips = _rigAdapter.GetOrLoadRawClips(selectedPath);
                    if (clips.Count > 0)
                        detectedClipName = clips.Keys.First();
                }
                catch (Exception)
                {
                    // Fallback to filename stem.
                }

                var ov = d.ClipOverrides[overrideIndex];
                ov.File = selectedPath;
                ov.Clip = detectedClipName;
                ov.SourcePackId = null;
                fileEdit.Text = selectedPath;
                if (clipEdit is not null)
                    clipEdit.Text = detectedClipName;

                RunValidationAndDisplay();
            });
    }

    private void ApplyUiToSelectedDraft()
    {
        if (_suppressUiEvents || _selectedAnimIndex < 0 || _selectedAnimIndex >= _draftAnims.Count)
            return;

        var d = _draftAnims[_selectedAnimIndex];
        d.GroupId = _animGroupEdit.Text.Trim();
        d.AnimationId = _animIdEdit.Text.Trim();
        d.DisplayName = _animNameEdit.Text.Trim();
        d.InheritsFrom = _inheritsFromEdit.Text.Trim();
        d.OverrideMotionAndTiming = string.IsNullOrWhiteSpace(d.InheritsFrom) || _overrideMotionTimingCheck.ButtonPressed;
        d.Loop = _animLoopCheck.ButtonPressed;
        d.MotionMode = (MotionMode)_motionModeOption.GetItemId(_motionModeOption.Selected);
        d.RootVelocityMps = (float)_rootVelSpin.Value;
        d.MainFile = _mainFileEdit.Text.Trim();
        d.MainClip = _mainClipEdit.Text.Trim();
        d.EnterFile = _enterFileEdit.Text.Trim();
        d.EnterClip = _enterClipEdit.Text.Trim();
        d.ExitFile = _exitFileEdit.Text.Trim();
        d.ExitClip = _exitClipEdit.Text.Trim();
        d.ParentGroupsCsv = _parentGroupsEdit.Text;
        d.EntryStance = _entryStanceEdit.Text.Trim();
        d.ExitStance = _exitStanceEdit.Text.Trim();
        d.NeutralPointsCsv = _neutralPointsEdit.Text;
        d.DefaultBlendSeconds = (float)_blendSpin.Value;
        d.TagsCsv = _tagsEdit.Text;
        d.CompatibleBodyTypesCsv = _compatibleBodyTypesEdit.Text;
        d.AffectedBodyParts = (BodyPartMask)_bodyPartsPresetOption.GetItemId(_bodyPartsPresetOption.Selected);

        _animList.SetItemText(_selectedAnimIndex, FormatDraftListLabel(d));
    }

    private (AnimationPackManifest Manifest, Dictionary<string, byte[]> Payloads, List<string> FileWarnings) BuildCandidatePackage(
        bool singleAnimationOnly,
        bool applyUiFirst = true)
    {
        if (applyUiFirst)
            ApplyUiToSelectedDraft();

        var payloads = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var fileWarnings = new List<string>();

        string NormalizeAndCollectClipFile(string rawPath, string? sourcePackId)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
                return string.Empty;

            if (Path.IsPathRooted(rawPath))
            {
                var rel = $"clips/{Path.GetFileName(rawPath)}";
                if (File.Exists(rawPath))
                    payloads[rel] = File.ReadAllBytes(rawPath);
                else
                    fileWarnings.Add($"Missing local file '{rawPath}'.");
                return rel;
            }

            var cleanRel = rawPath.Replace('\\', '/').TrimStart('/');
            if (!payloads.ContainsKey(cleanRel))
            {
                if (!string.IsNullOrWhiteSpace(sourcePackId) &&
                    _assetResolver.TryReadBytes(sourcePackId, cleanRel, out var bytes))
                {
                    payloads[cleanRel] = bytes;
                }
                else if (File.Exists(rawPath))
                {
                    payloads[cleanRel] = File.ReadAllBytes(rawPath);
                }
                else
                {
                    fileWarnings.Add($"Clip file '{cleanRel}' could not be resolved from disk or source pack '{sourcePackId ?? "none"}'.");
                }
            }

            return cleanRel;
        }

        var packId = string.IsNullOrWhiteSpace(_packIdEdit.Text) ? "custom_pack" : _packIdEdit.Text.Trim();
        var allBuiltAnims = new List<ModularAnimation>(_draftAnims.Count);

        foreach (var d in _draftAnims)
        {
            var isDerived = !string.IsNullOrWhiteSpace(d.InheritsFrom);
            var hasMain = !string.IsNullOrWhiteSpace(d.MainFile) || !string.IsNullOrWhiteSpace(d.MainClip);
            var mainRef = (!isDerived || hasMain)
                ? new AnimationClipRef(
                    NormalizeAndCollectClipFile(d.MainFile, d.SourcePackId),
                    d.MainClip,
                    DurationSeconds: d.MainTrimEndSeconds.HasValue
                        ? MathF.Max(0.05f, d.MainTrimEndSeconds.Value - (d.MainTrimStartSeconds ?? 0f))
                        : null,
                    TrimStartSeconds: d.MainTrimStartSeconds,
                    TrimEndSeconds: d.MainTrimEndSeconds)
                : null;
            var enterRef = !string.IsNullOrWhiteSpace(d.EnterFile) && !string.IsNullOrWhiteSpace(d.EnterClip)
                ? new AnimationClipRef(NormalizeAndCollectClipFile(d.EnterFile, d.SourcePackId), d.EnterClip)
                : null;
            var exitRef = !string.IsNullOrWhiteSpace(d.ExitFile) && !string.IsNullOrWhiteSpace(d.ExitClip)
                ? new AnimationClipRef(NormalizeAndCollectClipFile(d.ExitFile, d.SourcePackId), d.ExitClip)
                : null;

            var neutralPoints = ParseNeutralPoints(d.NeutralPointsCsv);
            var parentGroups = ParseCsv(d.ParentGroupsCsv);
            var tags = ParseCsv(d.TagsCsv);
            var compatibleBodyTypes = ParseCsv(d.CompatibleBodyTypesCsv);

            var clipOverrides = new List<AnimationClipOverride>(d.ClipOverrides.Count);
            foreach (var ov in d.ClipOverrides)
            {
                var ovRel = NormalizeAndCollectClipFile(ov.File, ov.SourcePackId ?? d.SourcePackId);
                clipOverrides.Add(new AnimationClipOverride
                {
                    AffectedBodyParts = ov.AffectedBodyParts,
                    Clip = new AnimationClipRef(ovRel, ov.Clip),
                    Loop = ov.Loop,
                    ApplyToTransitions = ov.ApplyToTransitions,
                    Speed = ov.Speed
                });
            }

            if (d.Participants is { Count: > 0 })
            {
                foreach (var participant in d.Participants)
                    NormalizeAndCollectClipFile(participant.Clip.File, participant.Clip.SourcePackId ?? d.SourcePackId);
            }

            var emitMotionOverrides = !isDerived || d.OverrideMotionAndTiming;
            allBuiltAnims.Add(new ModularAnimation
            {
                PackId = packId,
                GroupId = d.GroupId,
                AnimationId = d.AnimationId,
                DisplayName = d.DisplayName,
                InheritsFrom = isDerived ? d.InheritsFrom.Trim() : null,
                LoopOverride = emitMotionOverrides ? d.Loop : null,
                MotionModeOverride = emitMotionOverrides ? d.MotionMode : null,
                RootVelocityMetersPerSecond = emitMotionOverrides && d.MotionMode == MotionMode.RootMotion && d.RootVelocityMps > 0f
                    ? d.RootVelocityMps
                    : null,
                AffectedBodyPartsOverride = emitMotionOverrides ? d.AffectedBodyParts : null,
                Main = mainRef,
                Enter = enterRef,
                Exit = exitRef,
                NeutralPointsOverride = !isDerived
                    ? (neutralPoints.Count > 0 ? neutralPoints : [0.0f])
                    : (neutralPoints.Count > 0 ? neutralPoints : null),
                DefaultBlendSecondsOverride = emitMotionOverrides ? d.DefaultBlendSeconds : null,
                ParentGroupsOverride = !isDerived
                    ? parentGroups
                    : (parentGroups.Count > 0 ? parentGroups : null),
                EntryStance = string.IsNullOrWhiteSpace(d.EntryStance) ? null : d.EntryStance,
                ExitStance = string.IsNullOrWhiteSpace(d.ExitStance) ? null : d.ExitStance,
                Tags = tags,
                CompatibleBodyTypesOverride = !isDerived
                    ? compatibleBodyTypes
                    : (compatibleBodyTypes.Count > 0 ? compatibleBodyTypes : null),
                Parameters = d.Parameters,
                Participants = d.Participants,
                ClipOverrides = clipOverrides
            });
        }

        var outputAnims = allBuiltAnims;
        if (singleAnimationOnly && _selectedAnimIndex >= 0 && _selectedAnimIndex < allBuiltAnims.Count)
        {
            var chosen = allBuiltAnims[_selectedAnimIndex];
            if (chosen.HasBaseAnimation)
            {
                // Resolve inheritance so a standalone .mranim export is self-contained even if it inherited
                // from another draft animation in this pack.
                var resolved = AnimationInheritanceResolver.ResolveAll(allBuiltAnims, _library.Animations);
                if (resolved.ResolvedAnimations.TryGetValue(chosen.Id, out var merged) &&
                    !resolved.IssuesByAnimationId.ContainsKey(chosen.Id))
                {
                    void CollectResolvedClip(AnimationClipRef? clip)
                    {
                        if (clip is null || string.IsNullOrWhiteSpace(clip.File))
                            return;
                        var clean = clip.File.Replace('\\', '/').TrimStart('/');
                        if (!payloads.ContainsKey(clean) &&
                            _assetResolver.TryReadBytes(clip.SourcePackId ?? packId, clean, out var bytes))
                        {
                            payloads[clean] = bytes;
                        }
                    }

                    CollectResolvedClip(merged.Main);
                    CollectResolvedClip(merged.Enter);
                    CollectResolvedClip(merged.Exit);
                    foreach (var ov in merged.ClipOverrides)
                        CollectResolvedClip(ov.Clip);

                    chosen = merged with { InheritsFrom = null };
                }
            }

            outputAnims = [chosen];
        }

        var manifest = new AnimationPackManifest
        {
            PackId = packId,
            Name = string.IsNullOrWhiteSpace(_packNameEdit.Text) ? "Custom Pack" : _packNameEdit.Text.Trim(),
            Version = string.IsNullOrWhiteSpace(_packVersionEdit.Text) ? "1.0.0" : _packVersionEdit.Text.Trim(),
            Author = string.IsNullOrWhiteSpace(_packAuthorEdit.Text) ? null : _packAuthorEdit.Text.Trim(),
            License = string.IsNullOrWhiteSpace(_packLicenseEdit.Text) ? null : _packLicenseEdit.Text.Trim(),
            Description = string.IsNullOrWhiteSpace(_packDescEdit.Text) ? null : _packDescEdit.Text.Trim(),
            Animations = outputAnims
        };

        return (manifest, payloads, fileWarnings);
    }

    private void RunValidationAndDisplay()
    {
        var (manifest, payloads, fileWarnings) = BuildCandidatePackage(singleAnimationOnly: false);
        var errors = manifest.Validate().ToList();
        var normalized = manifest.GetNormalizedAnimations();
        var inheritance = AnimationInheritanceResolver.ResolveAll(normalized, _library.Animations);
        var derivedCount = normalized.Count(a => a.HasBaseAnimation);

        foreach (var issue in inheritance.IssuesByAnimationId.Values)
        {
            if (!errors.Any(e => e.Contains(issue.Message, StringComparison.Ordinal)))
                errors.Add($"[{issue.Code}] {issue.Message}");
        }

        var lines = new List<string>();

        if (errors.Count == 0 && fileWarnings.Count == 0)
            lines.Add($"[color=#6BE399][b]VALID PACK[/b][/color] — '{manifest.Name}' ({manifest.Animations.Count} anim(s), {payloads.Count} clip asset(s) ready to export).");
        else
            lines.Add($"[color=#F5B841][b]VALIDATION SUMMARY[/b][/color] — {errors.Count} error(s), {fileWarnings.Count} warning(s).");

        if (derivedCount > 0)
        {
            var resolvedDerived = derivedCount - inheritance.IssuesByAnimationId.Count;
            var inhColor = inheritance.HasIssues ? "#F56B6B" : "#7AC4F5";
            lines.Add($"[color={inhColor}][b]INHERITANCE[/b][/color] — {resolvedDerived}/{derivedCount} derived animation(s) resolved.");
        }

        foreach (var err in errors)
            lines.Add($"[color=#F56B6B]  [ERROR] {err}[/color]");

        foreach (var warn in fileWarnings)
            lines.Add($"[color=#F5B841]  [WARN]  {warn}[/color]");

        if (errors.Count == 0 && manifest.Animations.Count >= 2)
        {
            var clipPathLookup = BuildDraftClipDiskLookup();
            var scores = _continuityProvider.ScoreCandidatePack(
                manifest,
                rel => clipPathLookup.TryGetValue(rel, out var diskPath) ? diskPath : null,
                externalBaseLibrary: _library);

            if (scores.Count > 0)
            {
                var smooth = scores.Count(s => s.Rating == PoseContinuityRating.Smooth);
                var minor = scores.Count(s => s.Rating == PoseContinuityRating.MinorPop);
                var hard = scores.Count(s => s.Rating == PoseContinuityRating.HardCut);
                lines.Add($"[color=#7AC4F5][b]POSE CONTINUITY[/b][/color] — {scores.Count} compatible pair(s): [color=#6BE399]{smooth} Smooth[/color], [color=#F5B841]{minor} Minor Pop[/color], [color=#F56B6B]{hard} Hard Cut[/color].");

                foreach (var bad in scores.Where(s => s.Rating != PoseContinuityRating.Smooth).Take(8))
                {
                    var col = bad.Rating == PoseContinuityRating.HardCut ? "#F56B6B" : "#F5B841";
                    lines.Add($"[color={col}]  • {bad.SourceId} -> {bad.TargetId}: {bad.Summary}[/color]");
                }
            }
        }

        _validationReport.Text = string.Join("\n", lines);
    }

    private Dictionary<string, string> BuildDraftClipDiskLookup()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void Register(string rawPath, string? sourcePackId)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
                return;

            if (Path.IsPathRooted(rawPath) && File.Exists(rawPath))
            {
                map[$"clips/{Path.GetFileName(rawPath)}"] = rawPath;
                return;
            }

            var cleanRel = rawPath.Replace('\\', '/').TrimStart('/');
            if (!string.IsNullOrWhiteSpace(sourcePackId) &&
                _assetResolver.TryResolveFilePath(sourcePackId, cleanRel, out var resolved) &&
                !string.IsNullOrWhiteSpace(resolved) &&
                File.Exists(resolved))
            {
                map[cleanRel] = resolved;
            }
            else if (File.Exists(rawPath))
            {
                map[cleanRel] = rawPath;
            }
        }

        foreach (var d in _draftAnims)
        {
            Register(d.MainFile, d.SourcePackId);
            Register(d.EnterFile, d.SourcePackId);
            Register(d.ExitFile, d.SourcePackId);
            foreach (var ov in d.ClipOverrides)
                Register(ov.File, ov.SourcePackId ?? d.SourcePackId);
        }

        return map;
    }

    private void PromptExportArchive(bool singleAnimationOnly)
    {
        RunValidationAndDisplay();
        var (manifest, payloads, _) = BuildCandidatePackage(singleAnimationOnly);
        var errors = manifest.Validate();
        if (errors.Count > 0)
        {
            StatusReported?.Invoke($"Fix {errors.Count} validation error(s) before exporting.", true);
            return;
        }

        var ext = singleAnimationOnly ? AnimationPackLoader.SingleAnimationExtension : AnimationPackLoader.PackExtension;
        var suggested = singleAnimationOnly && manifest.Animations.Count > 0
            ? $"{manifest.Animations[0].AnimationId}{ext}"
            : $"{manifest.PackId}{ext}";

        OpenFileDialog(
            FileDialog.FileModeEnum.SaveFile,
            singleAnimationOnly ? "Export Single Animation (.mranim)" : "Export Modular Animation Pack (.mrpack)",
            singleAnimationOnly
                ? ["*.mranim ; Single Modular Animation Bundle"]
                : ["*.mrpack ; Modular Render Animation Pack"],
            suggested,
            selectedPath =>
            {
                if (!selectedPath.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                    selectedPath += ext;

                try
                {
                    AnimationPackLoader.SaveToArchive(manifest, selectedPath, payloads);
                    var msg = $"Exported '{manifest.Name}' ({manifest.Animations.Count} anim(s), {payloads.Count} clip(s)) to '{Path.GetFileName(selectedPath)}'.";
                    StatusReported?.Invoke(msg, false);
                    _validationReport.AppendText($"\n[color=#6BE399][b]EXPORTED:[/b] {selectedPath}[/color]");

                    if (_importAfterExportCheck.ButtonPressed)
                        PackExportedAndRequestedImport?.Invoke(selectedPath);
                }
                catch (Exception ex)
                {
                    StatusReported?.Invoke(Loc.Format("pack_creator.export_failed", ex.Message), true);
                }
            });
    }

    private (LineEdit FileEdit, LineEdit ClipEdit) AddClipRows(GridContainer grid, string label, string browseTag)
    {
        grid.AddChild(new Label { Text = Loc.Format("pack_creator.clip_file_label", label) });
        var fileRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var fileEdit = new LineEdit { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        fileEdit.TextChanged += OnAnimFieldChanged;
        fileRow.AddChild(fileEdit);

        var browseBtn = new Button { Text = "..." };
        browseBtn.Pressed += () => BrowseClipGlb(browseTag);
        fileRow.AddChild(browseBtn);
        grid.AddChild(fileRow);

        var clipEdit = AddFieldRow(grid, Loc.Format("pack_creator.clip_name_label", label), string.Empty, OnAnimFieldChanged);
        return (fileEdit, clipEdit);
    }

    private void UpdateMainTrimBadge(DraftAnimation d)
    {
        if (d.MainTrimStartSeconds.HasValue || d.MainTrimEndSeconds.HasValue)
        {
            var start = d.MainTrimStartSeconds ?? 0f;
            var endText = d.MainTrimEndSeconds is float e ? $"{e:0.00}s" : Loc.T("pack_creator.trim_end_auto");
            _mainTrimBadgeLabel.Text = Loc.Format("pack_creator.trim_range_badge", $"{start:0.00}s", endText);
        }
        else
        {
            _mainTrimBadgeLabel.Text = Loc.T("pack_creator.trim_full_clip");
        }
    }

    private void RequestTrimMainClip()
    {
        if (_selectedAnimIndex < 0 || _selectedAnimIndex >= _draftAnims.Count)
            return;

        ApplyUiToSelectedDraft();
        var d = _draftAnims[_selectedAnimIndex];

        string? resolvedPath = null;
        if (!string.IsNullOrWhiteSpace(d.MainFile))
        {
            if (File.Exists(d.MainFile))
                resolvedPath = Path.GetFullPath(d.MainFile);
            else if (!string.IsNullOrWhiteSpace(d.SourcePackId) &&
                     _assetResolver.TryResolveFilePath(d.SourcePackId, d.MainFile, out var packPath) &&
                     File.Exists(packPath))
                resolvedPath = packPath;
        }

        if (string.IsNullOrWhiteSpace(resolvedPath))
        {
            StatusReported?.Invoke(Loc.T("pack_creator.trim_select_file_first"), true);
            return;
        }

        var currentNeutrals = ParseNeutralPoints(d.NeutralPointsCsv);
        OpenClipTrimmerRequested?.Invoke(
            resolvedPath,
            d.MainClip,
            d.MainTrimStartSeconds,
            d.MainTrimEndSeconds,
            d.Loop,
            currentNeutrals.Count > 0 ? currentNeutrals : [0.0f],
            spec =>
            {
                if (_selectedAnimIndex < 0 || _selectedAnimIndex >= _draftAnims.Count)
                    return;

                var target = _draftAnims[_selectedAnimIndex];
                target.MainClip = spec.ClipName;
                target.MainTrimStartSeconds = spec.TrimStartSeconds;
                target.MainTrimEndSeconds = spec.TrimEndSeconds;
                target.Loop = spec.Loop;
                target.NeutralPointsCsv = string.Join(", ", spec.NeutralPoints.Select(p => p.ToString("0.###", CultureInfo.InvariantCulture)));

                _suppressUiEvents = true;
                _mainClipEdit.Text = target.MainClip;
                _animLoopCheck.ButtonPressed = target.Loop;
                _neutralPointsEdit.Text = target.NeutralPointsCsv;
                _suppressUiEvents = false;

                UpdateMainTrimBadge(target);
                RunValidationAndDisplay();
            });
    }

    private void BrowseClipGlb(string targetTag)
    {
        OpenFileDialog(
            FileDialog.FileModeEnum.OpenFile,
            Loc.T("pack_creator.select_clip_title"),
            ["*.glb, *.gltf, *.fbx, *.vpd, *.vmd, *.bvh ; 3D Animation / Pose File (glTF / FBX / MMD / BVH)"],
            null,
            selectedPath =>
            {
                string detectedClipName = Path.GetFileNameWithoutExtension(selectedPath);
                try
                {
                    var clips = _rigAdapter.GetOrLoadRawClips(selectedPath);
                    if (clips.Count > 0)
                        detectedClipName = clips.Keys.First();
                }
                catch (Exception)
                {
                    // Fallback to filename stem if clip inspection fails.
                }

                switch (targetTag)
                {
                    case "main":
                        _mainFileEdit.Text = selectedPath;
                        _mainClipEdit.Text = detectedClipName;
                        if (_selectedAnimIndex >= 0 && _selectedAnimIndex < _draftAnims.Count)
                        {
                            _draftAnims[_selectedAnimIndex].MainTrimStartSeconds = null;
                            _draftAnims[_selectedAnimIndex].MainTrimEndSeconds = null;
                            UpdateMainTrimBadge(_draftAnims[_selectedAnimIndex]);
                        }
                        break;
                    case "enter":
                        _enterFileEdit.Text = selectedPath;
                        _enterClipEdit.Text = detectedClipName;
                        break;
                    case "exit":
                        _exitFileEdit.Text = selectedPath;
                        _exitClipEdit.Text = detectedClipName;
                        break;
                }

                ApplyUiToSelectedDraft();
                RunValidationAndDisplay();
            });
    }

    private void OpenFileDialog(
        FileDialog.FileModeEnum mode,
        string title,
        string[] filters,
        string? suggestedFileName,
        Action<string> onSelected)
    {
        if (_activeFileDialog is not null)
        {
            _activeFileDialog.QueueFree();
            _activeFileDialog = null;
        }

        var dialog = new FileDialog
        {
            Title = title,
            FileMode = mode,
            Access = FileDialog.AccessEnum.Filesystem,
            Filters = filters,
            UseNativeDialog = !_isHeadless,
            Exclusive = true,
            Transient = true,
            Size = new Vector2I(740, 460)
        };
        if (!string.IsNullOrWhiteSpace(suggestedFileName))
            dialog.CurrentFile = suggestedFileName;

        dialog.FileSelected += path =>
        {
            dialog.QueueFree();
            if (ReferenceEquals(_activeFileDialog, dialog))
                _activeFileDialog = null;
            onSelected(path);
        };
        dialog.Canceled += () =>
        {
            dialog.QueueFree();
            if (ReferenceEquals(_activeFileDialog, dialog))
                _activeFileDialog = null;
        };

        _activeFileDialog = dialog;
        AddChild(dialog);
        dialog.PopupCentered();
    }

    private static LineEdit AddFieldRow(GridContainer grid, string label, string initialValue, LineEdit.TextChangedEventHandler? onChanged = null)
    {
        grid.AddChild(new Label { Text = label });
        var edit = new LineEdit { Text = initialValue, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        if (onChanged is not null)
            edit.TextChanged += onChanged;
        grid.AddChild(edit);
        return edit;
    }

    private static List<string> ParseCsv(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return [];

        return raw.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<float> ParseNeutralPoints(string raw)
    {
        var result = new List<float>();
        if (string.IsNullOrWhiteSpace(raw))
            return result;

        foreach (var token in raw.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (float.TryParse(token.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
                result.Add(Math.Clamp(val, 0f, 1f));
        }

        return result;
    }
}
