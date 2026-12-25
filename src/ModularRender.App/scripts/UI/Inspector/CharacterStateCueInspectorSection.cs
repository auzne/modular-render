using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.App.Rigging;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;

namespace ModularRender.App.UI;

/// <summary>
/// Independent lazily instantiated inspector section for editing a selected <see cref="CharacterStateCue"/>
/// (timed mesh visibility &amp; physics overrides).
/// </summary>
public sealed partial class CharacterStateCueInspectorSection : SequencerInspectorSectionBase
{
    private readonly LineEdit _charCueLabelEdit;
    private readonly SpinBox _charCueStartSpin;
    private readonly OptionButton _charCuePhysicsModeOption;
    private readonly Button _charCueMeshToggleBtn;
    private readonly LineEdit _charCueMeshFilterEdit;
    private readonly HFlowContainer _charCuePresetsBox;
    private readonly Tree _charCueMeshTree;
    private readonly Button _charCuePhysicsToggleBtn;
    private readonly Tree _charCuePhysicsTree;
    private readonly Button _removeCharCueBtn;

    private bool _cueMeshPartsExpanded;
    private bool _cuePhysicsPartsExpanded;
    private bool _cueHasPresets;
    private readonly Dictionary<string, IReadOnlyList<string>> _cuePhysicsChainsByCategory = new(StringComparer.OrdinalIgnoreCase);

    public CharacterStateCueInspectorSection(SequencerInspectorContext context)
        : base(context)
    {
        AddThemeConstantOverride("separation", 6);

        _charCueLabelEdit = new LineEdit { PlaceholderText = Loc.T("sequencer_inspector.cue_label_placeholder") };
        _charCueLabelEdit.TextSubmitted += _ => ApplyCharacterStateCueHeaderFromUi();
        _charCueLabelEdit.FocusExited += ApplyCharacterStateCueHeaderFromUi;
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_cue_label"), _charCueLabelEdit));

        _charCueStartSpin = new SpinBox { MinValue = 0.0, MaxValue = 600.0, Step = 0.05, Format = "%s s" };
        _charCueStartSpin.ValueChanged += _ => ApplyCharacterStateCueHeaderFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_start_time"), _charCueStartSpin));

        _charCuePhysicsModeOption = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charCuePhysicsModeOption.AddItem(Loc.T("sequencer_inspector.physics_mode_unchanged"), 0);
        _charCuePhysicsModeOption.AddItem(Loc.T("sequencer_inspector.physics_mode_enable"), 1);
        _charCuePhysicsModeOption.AddItem(Loc.T("sequencer_inspector.physics_mode_disable"), 2);
        _charCuePhysicsModeOption.ItemSelected += _ => ApplyCharacterStateCueHeaderFromUi();
        AddChild(MakeRow(Loc.T("sequencer_inspector.field_master_physics"), _charCuePhysicsModeOption));

        AddChild(new HSeparator());
        var cueMeshHeader = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charCueMeshToggleBtn = new Button
        {
            Text = $"> {Loc.T("sequencer_inspector.cue_mesh_parts")}",
            Flat = true,
            Alignment = HorizontalAlignment.Left,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        };
        cueMeshHeader.AddChild(_charCueMeshToggleBtn);
        var clearCueMeshBtn = new Button { Text = Loc.T("common.clear") };
        clearCueMeshBtn.Pressed += ClearCueMeshOverrides;
        cueMeshHeader.AddChild(clearCueMeshBtn);
        AddChild(cueMeshHeader);

        _charCueMeshFilterEdit = new LineEdit
        {
            PlaceholderText = Loc.T("sequencer_inspector.filter_mesh_parts"),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _charCueMeshFilterEdit.TextChanged += _ => Refresh();
        AddChild(_charCueMeshFilterEdit);

        _charCuePresetsBox = new HFlowContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        AddChild(_charCuePresetsBox);

        _charCueMeshTree = new Tree
        {
            Columns = 2,
            HideRoot = true,
            ColumnTitlesVisible = true,
            SelectMode = Tree.SelectModeEnum.Row,
            CustomMinimumSize = new Vector2(0, 155),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _charCueMeshTree.SetColumnTitle(0, Loc.T("sequencer_inspector.col_part"));
        _charCueMeshTree.SetColumnTitle(1, Loc.T("sequencer_inspector.col_action"));
        _charCueMeshTree.SetColumnExpand(0, true);
        _charCueMeshTree.SetColumnExpandRatio(0, 2);
        _charCueMeshTree.SetColumnExpand(1, true);
        _charCueMeshTree.SetColumnExpandRatio(1, 1);
        _charCueMeshTree.ItemEdited += OnCueMeshTreeItemEdited;
        AddChild(_charCueMeshTree);

        _charCueMeshToggleBtn.Pressed += () =>
        {
            _cueMeshPartsExpanded = !_cueMeshPartsExpanded;
            _charCueMeshFilterEdit.Visible = _cueMeshPartsExpanded;
            _charCuePresetsBox.Visible = _cueMeshPartsExpanded && _cueHasPresets;
            _charCueMeshTree.Visible = _cueMeshPartsExpanded;
            _charCueMeshToggleBtn.Text = $"{(_cueMeshPartsExpanded ? "v" : ">")} {Loc.T("sequencer_inspector.cue_mesh_parts")}";
        };

        AddChild(new HSeparator());
        var cuePhysHeader = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _charCuePhysicsToggleBtn = new Button
        {
            Text = $"> {Loc.T("sequencer_inspector.cue_physics_parts")}",
            Flat = true,
            Alignment = HorizontalAlignment.Left,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ThemeTypeVariation = WorkspaceThemeVariations.SectionHeaderLabel
        };
        cuePhysHeader.AddChild(_charCuePhysicsToggleBtn);
        var clearCuePhysBtn = new Button { Text = Loc.T("common.clear") };
        clearCuePhysBtn.Pressed += ClearCuePhysicsOverrides;
        cuePhysHeader.AddChild(clearCuePhysBtn);
        AddChild(cuePhysHeader);

        _charCuePhysicsTree = new Tree
        {
            Columns = 2,
            HideRoot = true,
            ColumnTitlesVisible = true,
            SelectMode = Tree.SelectModeEnum.Row,
            CustomMinimumSize = new Vector2(0, 165),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Visible = false
        };
        _charCuePhysicsTree.SetColumnTitle(0, Loc.T("sequencer_inspector.col_group_chain"));
        _charCuePhysicsTree.SetColumnTitle(1, Loc.T("sequencer_inspector.col_action"));
        _charCuePhysicsTree.SetColumnExpand(0, true);
        _charCuePhysicsTree.SetColumnExpandRatio(0, 2);
        _charCuePhysicsTree.SetColumnExpand(1, true);
        _charCuePhysicsTree.SetColumnExpandRatio(1, 1);
        _charCuePhysicsTree.ItemEdited += OnCuePhysicsTreeItemEdited;
        AddChild(_charCuePhysicsTree);

        _charCuePhysicsToggleBtn.Pressed += () =>
        {
            _cuePhysicsPartsExpanded = !_cuePhysicsPartsExpanded;
            _charCuePhysicsTree.Visible = _cuePhysicsPartsExpanded;
            _charCuePhysicsToggleBtn.Text = $"{(_cuePhysicsPartsExpanded ? "v" : ">")} {Loc.T("sequencer_inspector.cue_physics_parts")}";
        };

        _removeCharCueBtn = new Button { Text = Loc.T("sequencer_inspector.delete_part_cue") };
        _removeCharCueBtn.Pressed += () =>
        {
            if (Project is not null && Selection.TrackId is string tid && Selection.ItemId is string cid)
            {
                History.Execute(new RemoveCharacterStateCueCommand(Project, tid, cid), allowMerge: false);
                Context.NotifySelectionDeleted();
            }
        };
        AddChild(_removeCharCueBtn);
    }

    public override void Refresh()
    {
        if (Project is null || Selection.TrackId is not string tid || Selection.ItemId is not string cid)
        {
            Context.ShowEmpty();
            return;
        }

        var track = Project.TryGetCharacterTrack(tid);
        var cue = Project.TryGetCharacterStateCue(tid, cid);
        if (track is null || cue is null)
        {
            Context.ShowEmpty();
            return;
        }

        Context.SetHeader(Loc.Format("sequencer_inspector.header_part_cue", track.DisplayName));
        Visible = true;

        RunSuppressed(() =>
        {
            _charCueLabelEdit.Text = cue.Label;
            _charCueStartSpin.Value = cue.StartTime;
            _charCuePhysicsModeOption.Selected = cue.PhysicsEnabled switch
            {
                true => 1,
                false => 2,
                null => 0
            };

            var status = Context.SecondaryMotionStatusProvider?.Invoke(tid);
            var meshParts = status?.MeshPartNames ?? [];
            var presets = status?.MeshPartPresets ?? [];
            var chains = status?.Chains ?? [];

            var showSet = new HashSet<string>(cue.ShowMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
            var hideSet = new HashSet<string>(cue.HideMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
            var enSet = new HashSet<string>(cue.EnablePhysicsChains ?? [], StringComparer.OrdinalIgnoreCase);
            var disSet = new HashSet<string>(cue.DisablePhysicsChains ?? [], StringComparer.OrdinalIgnoreCase);

            foreach (var child in _charCuePresetsBox.GetChildren())
                child.QueueFree();
            _cueHasPresets = presets.Count > 0;
            _charCueMeshFilterEdit.Visible = _cueMeshPartsExpanded;
            _charCuePresetsBox.Visible = _cueMeshPartsExpanded && _cueHasPresets;
            _charCueMeshTree.Visible = _cueMeshPartsExpanded;
            _charCuePhysicsTree.Visible = _cuePhysicsPartsExpanded;
            foreach (var preset in presets)
            {
                var captured = preset;
                var isHidingPreset = preset.HiddenPartNames.All(p => hideSet.Contains(p));
                var btn = new Button
                {
                    Text = isHidingPreset ? $"[Hide] {preset.Name}" : preset.Name,
                    TooltipText = Loc.Format("sequencer_inspector.preset_cue_toggle_tooltip", preset.Name, string.Join(", ", preset.HiddenPartNames))
                };
                btn.Pressed += () => ApplyPresetToCue(captured);
                _charCuePresetsBox.AddChild(btn);
            }

            _charCueMeshTree.Clear();
            var meshRoot = _charCueMeshTree.CreateItem();
            var filter = _charCueMeshFilterEdit.Text?.Trim() ?? string.Empty;
            var hasFilter = !string.IsNullOrEmpty(filter);
            var palette = WorkspaceThemeManager.CurrentPalette;

            foreach (var part in meshParts)
            {
                if (hasFilter && !part.Contains(filter, StringComparison.OrdinalIgnoreCase))
                    continue;

                var stateIdx = showSet.Contains(part) ? 1 : (hideSet.Contains(part) ? 2 : 0);
                var item = _charCueMeshTree.CreateItem(meshRoot);
                item.SetText(0, part);
                item.SetMetadata(0, part);
                item.SetCellMode(1, TreeItem.TreeCellMode.Range);
                item.SetEditable(1, true);
                item.SetText(1, "Unchanged,Show,Hide");
                item.SetRange(1, stateIdx);
                item.SetCustomColor(1, stateIdx switch
                {
                    1 => palette.SeveritySuccess,
                    2 => palette.SeverityError,
                    _ => palette.TextMuted
                });
            }

            _charCuePhysicsTree.Clear();
            _cuePhysicsChainsByCategory.Clear();
            var physRoot = _charCuePhysicsTree.CreateItem();
            var grouped = chains
                .GroupBy(c => c.Category, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g =>
                {
                    for (var i = 0; i < SecondaryMotionCategorizer.CategoryOrder.Count; i++)
                    {
                        if (string.Equals(SecondaryMotionCategorizer.CategoryOrder[i], g.Key, StringComparison.OrdinalIgnoreCase))
                            return i;
                    }

                    return SecondaryMotionCategorizer.CategoryOrder.Count;
                })
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

            foreach (var group in grouped)
            {
                var catName = group.Key;
                var items = group.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToArray();
                _cuePhysicsChainsByCategory[catName] = items.Select(i => i.Name).ToArray();

                var allEn = items.All(i => enSet.Contains(i.Name));
                var allDis = items.All(i => disSet.Contains(i.Name));
                var catIdx = allEn ? 1 : (allDis ? 2 : 0);

                var catItem = _charCuePhysicsTree.CreateItem(physRoot);
                catItem.SetText(0, $"{catName} ({items.Length})");
                catItem.SetMetadata(0, $"cat:{catName}");
                catItem.SetCustomColor(0, palette.AccentHover);
                catItem.SetCellMode(1, TreeItem.TreeCellMode.Range);
                catItem.SetEditable(1, true);
                catItem.SetText(1, "Unchanged,Enable,Disable");
                catItem.SetRange(1, catIdx);
                catItem.SetCustomColor(1, catIdx switch
                {
                    1 => palette.SeveritySuccess,
                    2 => palette.SeverityError,
                    _ => palette.TextMuted
                });

                foreach (var chain in items)
                {
                    var chainIdx = enSet.Contains(chain.Name) ? 1 : (disSet.Contains(chain.Name) ? 2 : 0);
                    var childItem = _charCuePhysicsTree.CreateItem(catItem);
                    childItem.SetText(0, chain.Name);
                    childItem.SetMetadata(0, $"chain:{chain.Name}");
                    childItem.SetCellMode(1, TreeItem.TreeCellMode.Range);
                    childItem.SetEditable(1, true);
                    childItem.SetText(1, "Unchanged,Enable,Disable");
                    childItem.SetRange(1, chainIdx);
                    childItem.SetCustomColor(1, chainIdx switch
                    {
                        1 => palette.SeveritySuccess,
                        2 => palette.SeverityError,
                        _ => palette.TextMuted
                    });
                }
            }
        });
    }

    private void ApplyCharacterStateCueHeaderFromUi()
    {
        if (SuppressEvents || Project is null || Selection.TrackId is not string tid || Selection.ItemId is not string cid)
            return;

        var existing = Project.TryGetCharacterStateCue(tid, cid);
        if (existing is null)
            return;

        var label = string.IsNullOrWhiteSpace(_charCueLabelEdit.Text) ? existing.EffectiveLabel : _charCueLabelEdit.Text.Trim();
        var start = MathF.Round(MathF.Max(0f, (float)_charCueStartSpin.Value), 2);
        bool? physEnabled = _charCuePhysicsModeOption.Selected switch
        {
            1 => true,
            2 => false,
            _ => null
        };

        var updated = existing with
        {
            Label = label,
            StartTime = start,
            PhysicsEnabled = physEnabled
        };

        if (updated != existing)
            History.Execute(new UpdateCharacterStateCueCommand(Project, tid, updated));
    }

    private void OnCueMeshTreeItemEdited()
    {
        if (SuppressEvents || Project is null || Selection.TrackId is not string tid || Selection.ItemId is not string cid)
            return;

        var edited = _charCueMeshTree.GetEdited();
        var existing = Project.TryGetCharacterStateCue(tid, cid);
        if (edited is null || existing is null)
            return;

        var partName = edited.GetMetadata(0).AsString();
        if (string.IsNullOrWhiteSpace(partName))
            return;

        var choice = (int)Math.Round(edited.GetRange(1));
        var showSet = new HashSet<string>(existing.ShowMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
        var hideSet = new HashSet<string>(existing.HideMeshParts ?? [], StringComparer.OrdinalIgnoreCase);

        showSet.Remove(partName);
        hideSet.Remove(partName);
        if (choice == 1)
            showSet.Add(partName);
        else if (choice == 2)
            hideSet.Add(partName);

        var updated = existing with
        {
            ShowMeshParts = showSet.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray(),
            HideMeshParts = hideSet.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray()
        };
        History.Execute(new UpdateCharacterStateCueCommand(Project, tid, updated), allowMerge: false);
    }

    private void ApplyPresetToCue(CharacterMeshPartPreset preset)
    {
        if (SuppressEvents || Project is null || Selection.TrackId is not string tid || Selection.ItemId is not string cid)
            return;

        var existing = Project.TryGetCharacterStateCue(tid, cid);
        if (existing is null)
            return;

        var showSet = new HashSet<string>(existing.ShowMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
        var hideSet = new HashSet<string>(existing.HideMeshParts ?? [], StringComparer.OrdinalIgnoreCase);
        var alreadyHiding = preset.HiddenPartNames.All(p => hideSet.Contains(p));

        foreach (var p in preset.HiddenPartNames)
        {
            showSet.Remove(p);
            hideSet.Remove(p);
            if (alreadyHiding)
                showSet.Add(p);
            else
                hideSet.Add(p);
        }

        var updated = existing with
        {
            ShowMeshParts = showSet.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray(),
            HideMeshParts = hideSet.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray()
        };
        History.Execute(new UpdateCharacterStateCueCommand(Project, tid, updated), allowMerge: false);
    }

    private void ClearCueMeshOverrides()
    {
        if (SuppressEvents || Project is null || Selection.TrackId is not string tid || Selection.ItemId is not string cid)
            return;

        var existing = Project.TryGetCharacterStateCue(tid, cid);
        if (existing is null || !existing.HasMeshOverrides)
            return;

        var updated = existing with { ShowMeshParts = [], HideMeshParts = [] };
        History.Execute(new UpdateCharacterStateCueCommand(Project, tid, updated), allowMerge: false);
    }

    private void OnCuePhysicsTreeItemEdited()
    {
        if (SuppressEvents || Project is null || Selection.TrackId is not string tid || Selection.ItemId is not string cid)
            return;

        var edited = _charCuePhysicsTree.GetEdited();
        var existing = Project.TryGetCharacterStateCue(tid, cid);
        if (edited is null || existing is null)
            return;

        var meta = edited.GetMetadata(0).AsString();
        if (string.IsNullOrWhiteSpace(meta))
            return;

        var choice = (int)Math.Round(edited.GetRange(1));
        var enSet = new HashSet<string>(existing.EnablePhysicsChains ?? [], StringComparer.OrdinalIgnoreCase);
        var disSet = new HashSet<string>(existing.DisablePhysicsChains ?? [], StringComparer.OrdinalIgnoreCase);

        void SetChainChoice(string chainName)
        {
            enSet.Remove(chainName);
            disSet.Remove(chainName);
            if (choice == 1)
                enSet.Add(chainName);
            else if (choice == 2)
                disSet.Add(chainName);
        }

        if (meta.StartsWith("cat:", StringComparison.Ordinal))
        {
            var cat = meta["cat:".Length..];
            if (_cuePhysicsChainsByCategory.TryGetValue(cat, out var names))
            {
                foreach (var name in names)
                    SetChainChoice(name);
            }
        }
        else if (meta.StartsWith("chain:", StringComparison.Ordinal))
        {
            SetChainChoice(meta["chain:".Length..]);
        }
        else
        {
            return;
        }

        var updated = existing with
        {
            EnablePhysicsChains = enSet.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray(),
            DisablePhysicsChains = disSet.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray()
        };
        History.Execute(new UpdateCharacterStateCueCommand(Project, tid, updated), allowMerge: false);
    }

    private void ClearCuePhysicsOverrides()
    {
        if (SuppressEvents || Project is null || Selection.TrackId is not string tid || Selection.ItemId is not string cid)
            return;

        var existing = Project.TryGetCharacterStateCue(tid, cid);
        if (existing is null || !existing.HasPhysicsOverrides)
            return;

        var updated = existing with
        {
            PhysicsEnabled = null,
            EnablePhysicsChains = [],
            DisablePhysicsChains = []
        };
        History.Execute(new UpdateCharacterStateCueCommand(Project, tid, updated), allowMerge: false);
    }
}
