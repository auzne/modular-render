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
    private sealed class DraftAnimation
    {
        public string GroupId { get; set; } = "emote";
        public string AnimationId { get; set; } = "custom_anim";
        public string DisplayName { get; set; } = "Custom Animation";
        public bool Loop { get; set; }
        public MotionMode MotionMode { get; set; } = MotionMode.InPlace;
        public float RootVelocityMps { get; set; }
        public string MainFile { get; set; } = "clips/stand_relaxed.glb";
        public string MainClip { get; set; } = "StandRelaxed";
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
    private readonly SpinBox _blendSpin;
    private readonly LineEdit _tagsEdit;
    private readonly LineEdit _compatibleBodyTypesEdit;
    private readonly OptionButton _bodyPartsPresetOption;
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

        leftCol.AddChild(new Label { Text = Loc.T("pack_creator.pack_metadata"), Modulate = WorkspaceThemeManager.CurrentPalette.AccentHover });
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
            Modulate = WorkspaceThemeManager.CurrentPalette.AccentHover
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

        rightCol.AddChild(new Label { Text = Loc.T("pack_creator.selected_anim"), Modulate = WorkspaceThemeManager.CurrentPalette.AccentHover });
        var animGrid = new GridContainer { Columns = 2, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        rightCol.AddChild(animGrid);

        _animGroupEdit = AddFieldRow(animGrid, Loc.T("pack_creator.group_id"), "emote", OnAnimFieldChanged);
        _animIdEdit = AddFieldRow(animGrid, Loc.T("pack_creator.anim_id"), "custom_anim", OnAnimFieldChanged);
        _animNameEdit = AddFieldRow(animGrid, Loc.T("pack_creator.display_name"), "Custom Animation", OnAnimFieldChanged);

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

        // 3. Bottom Validation Report & Options
        var bottomBar = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        root.AddChild(bottomBar);
        bottomBar.AddChild(new Label
        {
            Text = Loc.T("pack_creator.validation_report"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            Modulate = WorkspaceThemeManager.CurrentPalette.AccentHover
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
            _draftAnims.Add(new DraftAnimation
            {
                GroupId = anim.GroupId,
                AnimationId = anim.AnimationId,
                DisplayName = anim.EffectiveDisplayName,
                Loop = anim.Loop,
                MotionMode = anim.MotionMode,
                RootVelocityMps = anim.RootVelocityMetersPerSecond ?? 0f,
                MainFile = anim.Main.File,
                MainClip = anim.Main.Clip,
                EnterFile = anim.Enter?.File ?? string.Empty,
                EnterClip = anim.Enter?.Clip ?? string.Empty,
                ExitFile = anim.Exit?.File ?? string.Empty,
                ExitClip = anim.Exit?.Clip ?? string.Empty,
                ParentGroupsCsv = string.Join(", ", anim.ParentGroups),
                EntryStance = anim.EntryStance ?? string.Empty,
                ExitStance = anim.ExitStance ?? string.Empty,
                NeutralPointsCsv = string.Join(", ", anim.NeutralPoints.Select(n => n.ToString("0.##", CultureInfo.InvariantCulture))),
                DefaultBlendSeconds = anim.DefaultBlendSeconds,
                TagsCsv = string.Join(", ", anim.Tags),
                CompatibleBodyTypesCsv = string.Join(", ", anim.CompatibleBodyTypes),
                AffectedBodyParts = anim.AffectedBodyParts,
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
            Loop = src.Loop,
            MotionMode = src.MotionMode,
            RootVelocityMps = src.RootVelocityMps,
            MainFile = src.MainFile,
            MainClip = src.MainClip,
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
            _animList.AddItem($"[{d.GroupId}] {d.DisplayName} ({d.AnimationId})");

        if (selectIndex >= 0 && selectIndex < _draftAnims.Count)
        {
            _animList.Select(selectIndex);
            SelectDraftAnimation(selectIndex);
        }
        else
        {
            _selectedAnimIndex = -1;
        }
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
        _animLoopCheck.ButtonPressed = d.Loop;
        _motionModeOption.Selected = _motionModeOption.GetItemIndex((int)d.MotionMode);
        _rootVelSpin.Value = d.RootVelocityMps;
        _mainFileEdit.Text = d.MainFile;
        _mainClipEdit.Text = d.MainClip;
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
    }

    private void OnAnimFieldChanged(string _) => ApplyUiToSelectedDraft();

    private void ApplyUiToSelectedDraft()
    {
        if (_suppressUiEvents || _selectedAnimIndex < 0 || _selectedAnimIndex >= _draftAnims.Count)
            return;

        var d = _draftAnims[_selectedAnimIndex];
        d.GroupId = _animGroupEdit.Text.Trim();
        d.AnimationId = _animIdEdit.Text.Trim();
        d.DisplayName = _animNameEdit.Text.Trim();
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

        _animList.SetItemText(_selectedAnimIndex, $"[{d.GroupId}] {d.DisplayName} ({d.AnimationId})");
    }

    private (AnimationPackManifest Manifest, Dictionary<string, byte[]> Payloads, List<string> FileWarnings) BuildCandidatePackage(bool singleAnimationOnly)
    {
        ApplyUiToSelectedDraft();

        var selectedDrafts = singleAnimationOnly && _selectedAnimIndex >= 0 && _selectedAnimIndex < _draftAnims.Count
            ? new List<DraftAnimation> { _draftAnims[_selectedAnimIndex] }
            : _draftAnims;

        var payloads = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var fileWarnings = new List<string>();
        var anims = new List<ModularAnimation>(selectedDrafts.Count);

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
        foreach (var d in selectedDrafts)
        {
            var mainRel = NormalizeAndCollectClipFile(d.MainFile, d.SourcePackId);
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

            anims.Add(new ModularAnimation
            {
                PackId = packId,
                GroupId = d.GroupId,
                AnimationId = d.AnimationId,
                DisplayName = d.DisplayName,
                Loop = d.Loop,
                MotionMode = d.MotionMode,
                RootVelocityMetersPerSecond = d.MotionMode == MotionMode.RootMotion && d.RootVelocityMps > 0f ? d.RootVelocityMps : null,
                AffectedBodyParts = d.AffectedBodyParts,
                Main = new AnimationClipRef(mainRel, d.MainClip),
                Enter = enterRef,
                Exit = exitRef,
                NeutralPoints = neutralPoints.Count > 0 ? neutralPoints : [0.0f],
                DefaultBlendSeconds = d.DefaultBlendSeconds,
                ParentGroups = parentGroups,
                EntryStance = string.IsNullOrWhiteSpace(d.EntryStance) ? null : d.EntryStance,
                ExitStance = string.IsNullOrWhiteSpace(d.ExitStance) ? null : d.ExitStance,
                Tags = tags,
                CompatibleBodyTypes = compatibleBodyTypes
            });
        }

        var manifest = new AnimationPackManifest
        {
            PackId = packId,
            Name = string.IsNullOrWhiteSpace(_packNameEdit.Text) ? "Custom Pack" : _packNameEdit.Text.Trim(),
            Version = string.IsNullOrWhiteSpace(_packVersionEdit.Text) ? "1.0.0" : _packVersionEdit.Text.Trim(),
            Author = string.IsNullOrWhiteSpace(_packAuthorEdit.Text) ? null : _packAuthorEdit.Text.Trim(),
            License = string.IsNullOrWhiteSpace(_packLicenseEdit.Text) ? null : _packLicenseEdit.Text.Trim(),
            Description = string.IsNullOrWhiteSpace(_packDescEdit.Text) ? null : _packDescEdit.Text.Trim(),
            Animations = anims
        };

        return (manifest, payloads, fileWarnings);
    }

    private void RunValidationAndDisplay()
    {
        var (manifest, payloads, fileWarnings) = BuildCandidatePackage(singleAnimationOnly: false);
        var errors = manifest.Validate();
        var lines = new List<string>();

        if (errors.Count == 0 && fileWarnings.Count == 0)
            lines.Add($"[color=#6BE399][b]VALID PACK[/b][/color] — '{manifest.Name}' ({manifest.Animations.Count} anim(s), {payloads.Count} clip asset(s) ready to export).");
        else
            lines.Add($"[color=#F5B841][b]VALIDATION SUMMARY[/b][/color] — {errors.Count} error(s), {fileWarnings.Count} warning(s).");

        foreach (var err in errors)
            lines.Add($"[color=#F56B6B]  [ERROR] {err}[/color]");

        foreach (var warn in fileWarnings)
            lines.Add($"[color=#F5B841]  [WARN]  {warn}[/color]");

        if (errors.Count == 0 && manifest.Animations.Count >= 2)
        {
            var clipPathLookup = BuildDraftClipDiskLookup();
            var scores = _continuityProvider.ScoreCandidatePack(manifest, rel =>
                clipPathLookup.TryGetValue(rel, out var diskPath) ? diskPath : null);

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

    private void BrowseClipGlb(string targetTag)
    {
        OpenFileDialog(
            FileDialog.FileModeEnum.OpenFile,
            Loc.T("pack_creator.select_clip_title"),
            ["*.glb, *.gltf, *.fbx, *.vpd, *.vmd ; 3D Animation / Pose File (glTF / FBX / MMD VPD / VMD)"],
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
