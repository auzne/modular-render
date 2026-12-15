using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace ModularRender.App.UI;

public enum NotificationLevel
{
    Info,
    Success,
    Warning,
    Error
}

/// <summary>
/// Docked Activity &amp; Notifications feed recording timestamped completed jobs and workspace events
/// (video/image exports with 1-click "Open Folder", project saves/loads, pack imports/exports)
/// with unread badge tracking for its edge rail tab.
/// </summary>
public sealed partial class NotificationsDockPanel : PanelContainer
{
    private sealed class NotificationItem
    {
        public required NotificationLevel Level { get; init; }
        public required string Title { get; init; }
        public required string Detail { get; init; }
        public required DateTime Timestamp { get; init; }
        public string? RevealPath { get; init; }
        public bool IsUnread { get; set; } = true;
    }

    private readonly List<NotificationItem> _items = [];
    private readonly VBoxContainer _listBox;

    public NotificationsDockPanel()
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

        toolbar.AddChild(new Label
        {
            Text = Loc.T("notifications.title"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        });

        var markReadBtn = new Button { Text = Loc.T("notifications.mark_read") };
        markReadBtn.Pressed += MarkAllRead;
        toolbar.AddChild(markReadBtn);

        var clearBtn = new Button { Text = Loc.T("notifications.clear_all") };
        clearBtn.Pressed += ClearAll;
        toolbar.AddChild(clearBtn);

        var scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
            FollowFocus = false
        };
        root.AddChild(scroll);

        _listBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(_listBox);

        RebuildList();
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

    private void OnWorkspaceThemeChanged(WorkspaceThemePalette _) => RebuildList();

    public event Action<int>? UnreadCountChanged;

    public int UnreadCount
    {
        get
        {
            var count = 0;
            for (var i = 0; i < _items.Count; i++)
            {
                if (_items[i].IsUnread)
                    count++;
            }

            return count;
        }
    }

    public void Push(NotificationLevel level, string title, string detail, string? revealPath = null)
    {
        _items.Insert(0, new NotificationItem
        {
            Level = level,
            Title = title,
            Detail = detail,
            Timestamp = DateTime.Now,
            RevealPath = revealPath,
            IsUnread = !IsVisibleInTree()
        });

        if (_items.Count > 60)
            _items.RemoveAt(_items.Count - 1);

        RebuildList();
        UnreadCountChanged?.Invoke(UnreadCount);
    }

    public void MarkAllRead()
    {
        var changed = false;
        foreach (var item in _items)
        {
            if (item.IsUnread)
            {
                item.IsUnread = false;
                changed = true;
            }
        }

        if (changed)
        {
            RebuildList();
            UnreadCountChanged?.Invoke(0);
        }
    }

    public void ClearAll()
    {
        _items.Clear();
        RebuildList();
        UnreadCountChanged?.Invoke(0);
    }

    private void RebuildList()
    {
        foreach (var child in _listBox.GetChildren())
        {
            _listBox.RemoveChild(child);
            child.QueueFree();
        }

        var palette = WorkspaceThemeManager.CurrentPalette;
        if (_items.Count == 0)
        {
            _listBox.AddChild(new Label
            {
                Text = Loc.T("notifications.empty"),
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                ThemeTypeVariation = WorkspaceThemeVariations.MutedLabel
            });
            return;
        }

        foreach (var item in _items)
        {
            var (accent, iconKind) = item.Level switch
            {
                NotificationLevel.Success => (palette.SeveritySuccess, WorkspaceIconKind.SeveritySuccess),
                NotificationLevel.Warning => (palette.SeverityWarning, WorkspaceIconKind.SeverityWarning),
                NotificationLevel.Error => (palette.SeverityError, WorkspaceIconKind.SeverityError),
                _ => (palette.SeverityInfo, WorkspaceIconKind.SeverityInfo)
            };

            var card = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            card.AddThemeStyleboxOverride(
                "panel",
                WorkspaceThemeManager.CreateFlatBox(
                    item.IsUnread ? palette.SurfaceElevated : palette.SurfacePanel,
                    item.IsUnread ? accent : palette.BorderSubtle,
                    borderWidth: 1,
                    cornerRadius: 6,
                    padH: 10,
                    padV: 6));

            var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            row.AddThemeConstantOverride("separation", 8);
            card.AddChild(row);

            row.AddChild(new TextureRect
            {
                Texture = WorkspaceIcons.Get(iconKind, accent, 15),
                StretchMode = TextureRect.StretchModeEnum.KeepCentered,
                SizeFlagsVertical = SizeFlags.ShrinkCenter
            });

            var textCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            row.AddChild(textCol);

            var titleLbl = new Label
            {
                Text = $"{item.Title}  [{item.Timestamp:HH:mm:ss}]"
            };
            WorkspaceThemeManager.SetLabelColor(titleLbl, accent);
            textCol.AddChild(titleLbl);

            textCol.AddChild(new Label
            {
                Text = item.Detail,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
            });

            if (!string.IsNullOrWhiteSpace(item.RevealPath))
            {
                var targetPath = item.RevealPath;
                var openBtn = new Button
                {
                    Text = Loc.T("notifications.open_folder"),
                    SizeFlagsVertical = SizeFlags.ShrinkCenter
                };
                openBtn.Pressed += () => RevealFolderInOs(targetPath);
                row.AddChild(openBtn);
            }

            _listBox.AddChild(card);
        }
    }

    private static void RevealFolderInOs(string path)
    {
        try
        {
            var dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                OS.ShellOpen(dir);
        }
        catch (Exception)
        {
            // Ignore OS shell errors in headless/sandboxed environments.
        }
    }
}
