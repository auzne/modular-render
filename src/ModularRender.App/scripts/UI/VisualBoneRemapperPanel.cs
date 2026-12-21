using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Rigging;

namespace ModularRender.App.UI;

/// <summary>
/// Interactive visual humanoid bone-remapping widget (Step 6.6) combining a clickable
/// humanoid silhouette diagram with a categorized/filterable bone assignment list,
/// fuzzy bone suggestions, L&lt;-&gt;R mirroring, and live validation.
/// Embeddable inside <see cref="CharacterImportDialog"/> and <see cref="BoneRemapperDialog"/>.
/// </summary>
public sealed partial class VisualBoneRemapperPanel : VBoxContainer
{
    private enum FilterMode
    {
        CoreAndLimbs,
        Fingers,
        UnmappedOnly,
        All
    }

    private readonly HumanoidSilhouetteCanvas _silhouetteCanvas;
    private readonly OptionButton _filterOption;
    private readonly LineEdit _searchEdit;
    private readonly Button _autoSuggestBtn;
    private readonly Button _mirrorBtn;
    private readonly Button _resetAllBtn;
    private readonly Label _validationLabel;
    private readonly VBoxContainer _rowsBox;

    private RigBoneMapping? _autoMapping;
    private RigBoneMapping? _effectiveMapping;
    private Func<IReadOnlyDictionary<HumanoidBone, string>?, RigBoneMapping>? _rebuildMapping;
    private readonly Dictionary<HumanoidBone, string> _userOverrides = [];
    private HumanoidBone _selectedBone = HumanoidBone.Hips;
    private FilterMode _filterMode = FilterMode.CoreAndLimbs;
    private bool _suppressUiEvents;

    public VisualBoneRemapperPanel()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;
        AddThemeConstantOverride("separation", 6);

        // Top toolbar: filter, search, Auto-Suggest, Mirror L<->R, Reset Auto
        var toolbar = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        toolbar.AddThemeConstantOverride("separation", 6);
        AddChild(toolbar);

        _filterOption = new OptionButton { CustomMinimumSize = new Vector2(140, 0) };
        _filterOption.AddItem(Loc.T("bone_remap.filter_core"), (int)FilterMode.CoreAndLimbs);
        _filterOption.AddItem(Loc.T("bone_remap.filter_fingers"), (int)FilterMode.Fingers);
        _filterOption.AddItem(Loc.T("bone_remap.filter_unmapped"), (int)FilterMode.UnmappedOnly);
        _filterOption.AddItem(Loc.T("bone_remap.filter_all"), (int)FilterMode.All);
        _filterOption.ItemSelected += idx =>
        {
            _filterMode = (FilterMode)_filterOption.GetItemId((int)idx);
            RebuildRows();
        };
        toolbar.AddChild(_filterOption);

        _searchEdit = new LineEdit
        {
            PlaceholderText = Loc.T("bone_remap.search_placeholder"),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _searchEdit.TextChanged += _ => RebuildRows();
        toolbar.AddChild(_searchEdit);

        _autoSuggestBtn = new Button
        {
            Text = Loc.T("bone_remap.auto_suggest"),
            TooltipText = Loc.T("bone_remap.auto_suggest_tooltip"),
            Disabled = true
        };
        _autoSuggestBtn.Pressed += OnAutoSuggestPressed;
        toolbar.AddChild(_autoSuggestBtn);

        _mirrorBtn = new Button
        {
            Text = Loc.T("bone_remap.mirror_lr"),
            TooltipText = Loc.T("bone_remap.mirror_lr_tooltip"),
            Disabled = true
        };
        _mirrorBtn.Pressed += OnMirrorPressed;
        toolbar.AddChild(_mirrorBtn);

        _resetAllBtn = new Button
        {
            Text = Loc.T("bone_remap.reset_auto"),
            TooltipText = Loc.T("bone_remap.reset_auto_tooltip"),
            Disabled = true
        };
        _resetAllBtn.Pressed += OnResetAllPressed;
        toolbar.AddChild(_resetAllBtn);

        // Live validation status banner
        _validationLabel = new Label
        {
            Text = Loc.T("bone_remap.no_rig"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        AddChild(_validationLabel);

        // Main split: Left Humanoid Silhouette | Right Bone Assignment Table
        var split = new HSplitContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SplitOffsets = [230]
        };
        AddChild(split);

        var leftCol = new VBoxContainer
        {
            CustomMinimumSize = new Vector2(210, 0),
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        leftCol.AddThemeConstantOverride("separation", 4);
        split.AddChild(leftCol);

        var diagramPanel = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        leftCol.AddChild(diagramPanel);

        _silhouetteCanvas = new HumanoidSilhouetteCanvas
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(190, 260)
        };
        _silhouetteCanvas.BoneSelected += OnSilhouetteBoneSelected;
        diagramPanel.AddChild(_silhouetteCanvas);

        var legendLabel = new Label
        {
            Text = Loc.T("bone_remap.legend"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
        };
        leftCol.AddChild(legendLabel);

        var scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        split.AddChild(scroll);

        _rowsBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _rowsBox.AddThemeConstantOverride("separation", 4);
        scroll.AddChild(_rowsBox);
    }

    public event Action<RigBoneMapping, IReadOnlyDictionary<HumanoidBone, string>?>? MappingChanged;

    public RigBoneMapping? CurrentEffectiveMapping => _effectiveMapping;

    public IReadOnlyDictionary<HumanoidBone, string>? GetNormalizedOverrides()
        => BoneRemapperAnalyzer.NormalizeOverrides(_userOverrides);

    public void ClearRig()
    {
        _autoMapping = null;
        _effectiveMapping = null;
        _rebuildMapping = null;
        _userOverrides.Clear();
        _autoSuggestBtn.Disabled = true;
        _mirrorBtn.Disabled = true;
        _resetAllBtn.Disabled = true;
        _validationLabel.Text = Loc.T("bone_remap.no_rig");
        ClearRows();
        _silhouetteCanvas.SetState(null, _userOverrides, _selectedBone);
    }

    public void LoadRig(
        RigBoneMapping autoMapping,
        IReadOnlyDictionary<HumanoidBone, string>? initialOverrides,
        Func<IReadOnlyDictionary<HumanoidBone, string>?, RigBoneMapping> rebuildMapping)
    {
        _autoMapping = autoMapping ?? throw new ArgumentNullException(nameof(autoMapping));
        _rebuildMapping = rebuildMapping ?? throw new ArgumentNullException(nameof(rebuildMapping));

        _userOverrides.Clear();
        if (initialOverrides is not null)
        {
            foreach (var (bone, value) in initialOverrides)
            {
                if (value is not null)
                    _userOverrides[bone] = value.Trim();
            }
        }

        _autoSuggestBtn.Disabled = false;
        _mirrorBtn.Disabled = false;
        _resetAllBtn.Disabled = false;

        RecomputeEffectiveMapping(notify: false);
        if (_effectiveMapping is not null && _effectiveMapping.UnmappedRequiredBones.Count > 0)
            _selectedBone = _effectiveMapping.UnmappedRequiredBones[0];
        else
            _selectedBone = HumanoidBone.Hips;

        RebuildRows();
        _silhouetteCanvas.SetState(_effectiveMapping, _userOverrides, _selectedBone);
    }

    private void RecomputeEffectiveMapping(bool notify)
    {
        if (_rebuildMapping is null || _autoMapping is null)
            return;

        var normalized = BoneRemapperAnalyzer.NormalizeOverrides(_userOverrides);
        _effectiveMapping = _rebuildMapping(normalized);
        UpdateValidationBanner();
        _silhouetteCanvas.SetState(_effectiveMapping, _userOverrides, _selectedBone);

        if (notify)
            MappingChanged?.Invoke(_effectiveMapping, normalized);
    }

    private void UpdateValidationBanner()
    {
        if (_effectiveMapping is null)
        {
            _validationLabel.Text = Loc.T("bone_remap.no_rig");
            return;
        }

        var validation = BoneRemapperAnalyzer.Validate(_effectiveMapping, _userOverrides);
        var palette = WorkspaceThemeManager.CurrentPalette;
        var overrideCount = _userOverrides.Count;
        var totalSlots = BoneRemapperAnalyzer.AllSlots.Count;
        var mappedCount = _effectiveMapping.MappedBones.Count;

        if (validation.DuplicateAssignments.Count > 0)
        {
            var firstDup = validation.DuplicateAssignments[0];
            _validationLabel.Text = Loc.Format(
                "bone_remap.status_duplicate",
                mappedCount,
                totalSlots,
                firstDup.SkeletonBoneName,
                string.Join(", ", firstDup.AssignedBones));
            WorkspaceThemeManager.SetLabelColor(_validationLabel, palette.SeverityWarning);
        }
        else if (!validation.IsValidHumanoid)
        {
            _validationLabel.Text = Loc.Format(
                "bone_remap.status_missing_req",
                mappedCount,
                totalSlots,
                validation.MissingRequiredBones.Count,
                string.Join(", ", validation.MissingRequiredBones.Take(5)));
            WorkspaceThemeManager.SetLabelColor(_validationLabel, palette.SeverityWarning);
        }
        else
        {
            _validationLabel.Text = overrideCount > 0
                ? Loc.Format("bone_remap.status_valid_overrides", mappedCount, totalSlots, overrideCount)
                : Loc.Format("bone_remap.status_valid", mappedCount, totalSlots);
            WorkspaceThemeManager.SetLabelColor(_validationLabel, palette.SeveritySuccess);
        }
    }

    private void OnSilhouetteBoneSelected(HumanoidBone bone)
    {
        _selectedBone = bone;
        var isFinger = BoneRemapperAnalyzer.GetCategory(bone) is BoneRemapperCategory.LeftFingers or BoneRemapperCategory.RightFingers;
        if (_filterMode == FilterMode.Fingers && !isFinger)
            SetFilterMode(FilterMode.CoreAndLimbs);
        else if (_filterMode == FilterMode.UnmappedOnly && _effectiveMapping?.MappedBones.ContainsKey(bone) == true)
            SetFilterMode(isFinger ? FilterMode.Fingers : FilterMode.CoreAndLimbs);
        else
            RebuildRows();

        _silhouetteCanvas.SetState(_effectiveMapping, _userOverrides, _selectedBone);
    }

    private void SetFilterMode(FilterMode mode)
    {
        _filterMode = mode;
        for (var i = 0; i < _filterOption.ItemCount; i++)
        {
            if (_filterOption.GetItemId(i) == (int)mode)
            {
                _filterOption.Select(i);
                break;
            }
        }

        RebuildRows();
    }

    private void OnAutoSuggestPressed()
    {
        if (_effectiveMapping is null)
            return;

        var proposed = BoneRemapperAnalyzer.AutoSuggestMissing(_effectiveMapping);
        if (proposed.Count == 0)
            return;

        foreach (var (bone, target) in proposed)
            _userOverrides[bone] = target;

        RecomputeEffectiveMapping(notify: true);
        RebuildRows();
    }

    private void OnMirrorPressed()
    {
        if (_effectiveMapping is null)
            return;

        var mirrored = BoneRemapperAnalyzer.MirrorOverrides(
            _effectiveMapping.MappedBones,
            _userOverrides,
            _effectiveMapping.AllSkeletonBones);

        _userOverrides.Clear();
        foreach (var (bone, target) in mirrored)
            _userOverrides[bone] = target;

        RecomputeEffectiveMapping(notify: true);
        RebuildRows();
    }

    private void OnResetAllPressed()
    {
        if (_userOverrides.Count == 0)
            return;

        _userOverrides.Clear();
        RecomputeEffectiveMapping(notify: true);
        RebuildRows();
    }

    private void ClearRows()
    {
        foreach (var child in _rowsBox.GetChildren())
            child.QueueFree();
    }

    private void RebuildRows()
    {
        ClearRows();
        if (_effectiveMapping is null || _autoMapping is null)
            return;

        var query = _searchEdit.Text.Trim();
        var sortedSkeletonBones = _effectiveMapping.AllSkeletonBones
            .Where(b => !string.IsNullOrWhiteSpace(b))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(b => b, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var palette = WorkspaceThemeManager.CurrentPalette;
        BoneRemapperCategory? lastCategory = null;
        var shownCount = 0;

        foreach (var slot in BoneRemapperAnalyzer.AllSlots)
        {
            var isFinger = slot.Category is BoneRemapperCategory.LeftFingers or BoneRemapperCategory.RightFingers;
            var isMapped = _effectiveMapping.MappedBones.TryGetValue(slot.Bone, out var mappedName) && !string.IsNullOrWhiteSpace(mappedName);

            var passesFilter = _filterMode switch
            {
                FilterMode.CoreAndLimbs => !isFinger,
                FilterMode.Fingers => isFinger,
                FilterMode.UnmappedOnly => !isMapped,
                _ => true
            };
            if (!passesFilter)
                continue;

            var canonicalName = HumanoidBoneMap.GetCanonicalName(slot.Bone);
            if (!string.IsNullOrEmpty(query) &&
                !canonicalName.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrEmpty(mappedName) || !mappedName.Contains(query, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (lastCategory != slot.Category)
            {
                lastCategory = slot.Category;
                var header = new Label
                {
                    Text = GetCategoryDisplayName(slot.Category),
                    ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
                };
                _rowsBox.AddChild(header);
            }

            shownCount++;
            var hasOverride = _userOverrides.ContainsKey(slot.Bone);
            var isSelected = slot.Bone == _selectedBone;

            var rowPanel = new PanelContainer
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };
            if (isSelected)
            {
                var style = new StyleBoxFlat
                {
                    BgColor = new Color(palette.AccentPrimary.R, palette.AccentPrimary.G, palette.AccentPrimary.B, 0.16f),
                    BorderColor = palette.AccentPrimary,
                    BorderWidthLeft = 2,
                    BorderWidthTop = 1,
                    BorderWidthRight = 1,
                    BorderWidthBottom = 1,
                    CornerRadiusTopLeft = 4,
                    CornerRadiusTopRight = 4,
                    CornerRadiusBottomLeft = 4,
                    CornerRadiusBottomRight = 4,
                    ContentMarginLeft = 6,
                    ContentMarginRight = 6,
                    ContentMarginTop = 3,
                    ContentMarginBottom = 3
                };
                rowPanel.AddThemeStyleboxOverride("panel", style);
            }

            var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            row.AddThemeConstantOverride("separation", 6);
            rowPanel.AddChild(row);

            var statusDot = new ColorRect
            {
                CustomMinimumSize = new Vector2(8, 8),
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
                Color = hasOverride
                    ? palette.AccentPrimary
                    : isMapped
                        ? palette.SeveritySuccess
                        : slot.IsRequired
                            ? palette.SeverityError
                            : palette.TextMuted
            };
            row.AddChild(statusDot);

            var slotBtn = new Button
            {
                Text = slot.IsRequired ? $"{canonicalName} *" : canonicalName,
                Flat = true,
                Alignment = HorizontalAlignment.Left,
                CustomMinimumSize = new Vector2(165, 0),
                TooltipText = hasOverride
                    ? Loc.T("bone_remap.row_override_tooltip")
                    : slot.IsRequired
                        ? Loc.T("bone_remap.row_required_tooltip")
                        : Loc.T("bone_remap.row_optional_tooltip")
            };
            var capturedBone = slot.Bone;
            slotBtn.Pressed += () =>
            {
                _selectedBone = capturedBone;
                _silhouetteCanvas.SetState(_effectiveMapping, _userOverrides, _selectedBone);
                RebuildRows();
            };
            row.AddChild(slotBtn);

            var option = new OptionButton
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                ClipText = true
            };

            var itemValueByIndex = new List<string?>();
            option.AddItem(Loc.T("bone_remap.unmapped_option"));
            itemValueByIndex.Add(HumanoidBoneMap.UnmappedBoneSentinel);

            var suggestions = BoneRemapperAnalyzer.SuggestCandidates(
                slot.Bone,
                _effectiveMapping.AllSkeletonBones,
                _effectiveMapping.MappedBones,
                maxResults: 4);

            var suggestedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var cand in suggestions)
            {
                if (!suggestedSet.Add(cand.SkeletonBoneName))
                    continue;
                option.AddItem($"★ {cand.SkeletonBoneName} ({Mathf.RoundToInt(cand.Confidence * 100f)}%)");
                itemValueByIndex.Add(cand.SkeletonBoneName);
            }

            if (suggestedSet.Count > 0 && sortedSkeletonBones.Length > 0)
            {
                option.AddSeparator();
                itemValueByIndex.Add(null);
            }

            foreach (var rawBone in sortedSkeletonBones)
            {
                option.AddItem(rawBone);
                itemValueByIndex.Add(rawBone);
            }

            // Select currently effective bone (preferring exact match in list)
            var selectIdx = 0;
            if (isMapped && !string.IsNullOrWhiteSpace(mappedName))
            {
                for (var i = 1; i < itemValueByIndex.Count; i++)
                {
                    if (string.Equals(itemValueByIndex[i], mappedName, StringComparison.OrdinalIgnoreCase))
                    {
                        selectIdx = i;
                        break;
                    }
                }
            }

            _suppressUiEvents = true;
            option.Select(selectIdx);
            _suppressUiEvents = false;

            option.ItemSelected += idx =>
            {
                if (_suppressUiEvents)
                    return;

                var chosenIdx = (int)idx;
                if (chosenIdx < 0 || chosenIdx >= itemValueByIndex.Count)
                    return;

                var chosenBoneName = itemValueByIndex[chosenIdx];
                if (chosenBoneName is null)
                    return;

                ApplyBoneSelection(capturedBone, chosenBoneName);
            };
            row.AddChild(option);

            var resetBtn = new Button
            {
                Text = "↺",
                TooltipText = Loc.T("bone_remap.reset_bone_tooltip"),
                Disabled = !hasOverride,
                CustomMinimumSize = new Vector2(28, 0)
            };
            resetBtn.Pressed += () =>
            {
                _userOverrides.Remove(capturedBone);
                _selectedBone = capturedBone;
                RecomputeEffectiveMapping(notify: true);
                RebuildRows();
            };
            row.AddChild(resetBtn);

            _rowsBox.AddChild(rowPanel);
        }

        if (shownCount == 0)
        {
            _rowsBox.AddChild(new Label
            {
                Text = Loc.T("bone_remap.no_matching_bones"),
                ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
            });
        }
    }

    private void ApplyBoneSelection(HumanoidBone canonicalBone, string selectedSkeletonBone)
    {
        _selectedBone = canonicalBone;

        // If user picked the exact same mapping that auto-detection already produces, drop the redundant override.
        string? autoName = null;
        var autoHasBone = _autoMapping is not null &&
                          _autoMapping.MappedBones.TryGetValue(canonicalBone, out autoName);
        var matchesAuto = (string.IsNullOrEmpty(selectedSkeletonBone) && !autoHasBone) ||
                          (autoHasBone && string.Equals(autoName, selectedSkeletonBone, StringComparison.OrdinalIgnoreCase));

        if (matchesAuto)
            _userOverrides.Remove(canonicalBone);
        else
            _userOverrides[canonicalBone] = selectedSkeletonBone;

        RecomputeEffectiveMapping(notify: true);
        RebuildRows();
    }

    private static string GetCategoryDisplayName(BoneRemapperCategory category) => category switch
    {
        BoneRemapperCategory.CoreTorso => Loc.T("bone_remap.cat_core"),
        BoneRemapperCategory.LeftArm => Loc.T("bone_remap.cat_left_arm"),
        BoneRemapperCategory.RightArm => Loc.T("bone_remap.cat_right_arm"),
        BoneRemapperCategory.LeftLeg => Loc.T("bone_remap.cat_left_leg"),
        BoneRemapperCategory.RightLeg => Loc.T("bone_remap.cat_right_leg"),
        BoneRemapperCategory.LeftFingers => Loc.T("bone_remap.cat_left_fingers"),
        BoneRemapperCategory.RightFingers => Loc.T("bone_remap.cat_right_fingers"),
        _ => category.ToString()
    };

    /// <summary>
    /// Custom-drawn interactive front-view humanoid silhouette showing color-coded joint nodes.
    /// </summary>
    private sealed partial class HumanoidSilhouetteCanvas : Control
    {
        private static readonly (HumanoidBone A, HumanoidBone B)[] SkeletonLinks =
        [
            (HumanoidBone.Head, HumanoidBone.Neck),
            (HumanoidBone.Neck, HumanoidBone.UpperChest),
            (HumanoidBone.UpperChest, HumanoidBone.Chest),
            (HumanoidBone.Chest, HumanoidBone.Spine),
            (HumanoidBone.Spine, HumanoidBone.Hips),
            (HumanoidBone.UpperChest, HumanoidBone.RightShoulder),
            (HumanoidBone.RightShoulder, HumanoidBone.RightUpperArm),
            (HumanoidBone.RightUpperArm, HumanoidBone.RightLowerArm),
            (HumanoidBone.RightLowerArm, HumanoidBone.RightHand),
            (HumanoidBone.UpperChest, HumanoidBone.LeftShoulder),
            (HumanoidBone.LeftShoulder, HumanoidBone.LeftUpperArm),
            (HumanoidBone.LeftUpperArm, HumanoidBone.LeftLowerArm),
            (HumanoidBone.LeftLowerArm, HumanoidBone.LeftHand),
            (HumanoidBone.Hips, HumanoidBone.RightUpperLeg),
            (HumanoidBone.RightUpperLeg, HumanoidBone.RightLowerLeg),
            (HumanoidBone.RightLowerLeg, HumanoidBone.RightFoot),
            (HumanoidBone.RightFoot, HumanoidBone.RightToes),
            (HumanoidBone.Hips, HumanoidBone.LeftUpperLeg),
            (HumanoidBone.LeftUpperLeg, HumanoidBone.LeftLowerLeg),
            (HumanoidBone.LeftLowerLeg, HumanoidBone.LeftFoot),
            (HumanoidBone.LeftFoot, HumanoidBone.LeftToes)
        ];

        private RigBoneMapping? _mapping;
        private IReadOnlyDictionary<HumanoidBone, string>? _overrides;
        private HumanoidBone _selectedBone = HumanoidBone.Hips;
        private HumanoidBone? _hoveredBone;

        public event Action<HumanoidBone>? BoneSelected;

        public void SetState(
            RigBoneMapping? mapping,
            IReadOnlyDictionary<HumanoidBone, string>? overrides,
            HumanoidBone selectedBone)
        {
            _mapping = mapping;
            _overrides = overrides;
            _selectedBone = selectedBone;
            QueueRedraw();
        }

        public override void _GuiInput(InputEvent @event)
        {
            if (@event is InputEventMouseMotion mm)
            {
                var hit = HitTest(mm.Position);
                if (hit != _hoveredBone)
                {
                    _hoveredBone = hit;
                    UpdateHoverTooltip(hit);
                    QueueRedraw();
                }
            }
            else if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } mb)
            {
                var hit = HitTest(mb.Position);
                if (hit.HasValue)
                {
                    _selectedBone = hit.Value;
                    BoneSelected?.Invoke(hit.Value);
                    QueueRedraw();
                    AcceptEvent();
                }
            }
        }

        public override void _Draw()
        {
            var palette = WorkspaceThemeManager.CurrentPalette;
            var rect = new Rect2(Vector2.Zero, Size);
            DrawRect(rect, palette.BackgroundBase, filled: true);

            var pad = 16f;
            var drawW = MathF.Max(40f, Size.X - (pad * 2f));
            var drawH = MathF.Max(60f, Size.Y - (pad * 2f));
            var slotPos = new Dictionary<HumanoidBone, Vector2>();
            foreach (var slot in BoneRemapperAnalyzer.SilhouetteSlots)
            {
                var px = pad + (slot.SilhouetteX!.Value * drawW);
                var py = pad + (slot.SilhouetteY!.Value * drawH);
                slotPos[slot.Bone] = new Vector2(px, py);
            }

            // Draw soft silhouette backdrop (head + torso)
            if (slotPos.TryGetValue(HumanoidBone.Head, out var headPt))
            {
                DrawCircle(headPt, 14f, new Color(palette.BorderSubtle.R, palette.BorderSubtle.G, palette.BorderSubtle.B, 0.25f));
            }

            // Draw connecting bone segments
            var lineColor = new Color(palette.TextMuted.R, palette.TextMuted.G, palette.TextMuted.B, 0.55f);
            foreach (var (a, b) in SkeletonLinks)
            {
                if (slotPos.TryGetValue(a, out var pa) && slotPos.TryGetValue(b, out var pb))
                    DrawLine(pa, pb, lineColor, 2.0f, antialiased: true);
            }

            // Draw R / L side cues
            var font = ThemeDB.FallbackFont;
            if (font is not null)
            {
                DrawString(font, new Vector2(10f, 18f), "R", HorizontalAlignment.Left, -1, 11, palette.TextMuted);
                DrawString(font, new Vector2(Size.X - 18f, 18f), "L", HorizontalAlignment.Left, -1, 11, palette.TextMuted);
            }

            // Draw interactive joint circles
            foreach (var slot in BoneRemapperAnalyzer.SilhouetteSlots)
            {
                var pt = slotPos[slot.Bone];
                var isMapped = _mapping?.MappedBones.ContainsKey(slot.Bone) == true;
                var isOverride = _overrides?.ContainsKey(slot.Bone) == true;
                var isSelected = slot.Bone == _selectedBone;
                var isHovered = _hoveredBone == slot.Bone;

                var fillColor = isOverride
                    ? palette.AccentPrimary
                    : isMapped
                        ? palette.SeveritySuccess
                        : slot.IsRequired
                            ? palette.SeverityError
                            : palette.TextMuted;

                var radius = slot.IsRequired ? 6.2f : 4.8f;
                if (isHovered)
                    radius += 1.5f;

                if (isSelected)
                {
                    DrawArc(pt, radius + 3.5f, 0f, Mathf.Tau, 24, palette.TextPrimary, 2.0f, antialiased: true);
                }

                DrawCircle(pt, radius, fillColor);
                DrawArc(pt, radius, 0f, Mathf.Tau, 20, palette.BackgroundBase, 1.2f, antialiased: true);
            }
        }

        private HumanoidBone? HitTest(Vector2 localPos)
        {
            var pad = 16f;
            var drawW = MathF.Max(40f, Size.X - (pad * 2f));
            var drawH = MathF.Max(60f, Size.Y - (pad * 2f));

            HumanoidBone? best = null;
            var bestDistSq = 15f * 15f;
            foreach (var slot in BoneRemapperAnalyzer.SilhouetteSlots)
            {
                var pt = new Vector2(pad + (slot.SilhouetteX!.Value * drawW), pad + (slot.SilhouetteY!.Value * drawH));
                var dSq = pt.DistanceSquaredTo(localPos);
                if (dSq <= bestDistSq)
                {
                    bestDistSq = dSq;
                    best = slot.Bone;
                }
            }

            return best;
        }

        private void UpdateHoverTooltip(HumanoidBone? bone)
        {
            if (bone is null)
            {
                TooltipText = string.Empty;
                return;
            }

            var canonical = HumanoidBoneMap.GetCanonicalName(bone.Value);
            if (_mapping is not null && _mapping.MappedBones.TryGetValue(bone.Value, out var raw))
                TooltipText = $"{canonical} -> {raw}";
            else
                TooltipText = $"{canonical} ({Loc.T("bone_remap.unmapped_short")})";
        }
    }
}
