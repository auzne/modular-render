using System;
using System.Text;
using Godot;
using ModularRender.Core.Packaging;

namespace ModularRender.App.UI;

/// <summary>
/// Interactive "Project Doctor" dialog powered by <see cref="ProjectHealthChecker"/> showing
/// missing packs, broken asset/skybox/LUT paths, compile diagnostics, and actionable fix suggestions.
/// </summary>
public sealed partial class ProjectDoctorDialog : Window
{
    private readonly Func<ProjectHealthReport> _runCheck;
    private readonly Action? _openMarketplace;
    private readonly Action<ProjectHealthIssue, Action>? _relinkFile;
    private readonly Action<string>? _installMissingPack;

    private readonly Label _summaryLabel;
    private readonly PanelContainer _missingPacksBanner;
    private readonly Label _missingPacksLabel;
    private readonly Button _openMarketplaceBtn;
    private readonly VBoxContainer _issuesBox;
    private ProjectHealthReport? _lastReport;

    public ProjectDoctorDialog(
        Func<ProjectHealthReport> runCheck,
        Action? openMarketplace = null,
        Action<ProjectHealthIssue, Action>? relinkFile = null,
        Action<string>? installMissingPack = null)
    {
        _runCheck = runCheck ?? throw new ArgumentNullException(nameof(runCheck));
        _openMarketplace = openMarketplace;
        _relinkFile = relinkFile;
        _installMissingPack = installMissingPack;

        Title = Loc.T("project_doctor.title");
        Size = new Vector2I(760, 540);
        MinSize = new Vector2I(580, 400);
        Transient = true;
        Exclusive = false;
        WrapControls = false;
        Visible = false;

        CloseRequested += Hide;
        DialogEscapeHelper.Attach(this);

        var margin = new MarginContainer();
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", 16);
        margin.AddThemeConstantOverride("margin_right", 16);
        margin.AddThemeConstantOverride("margin_top", 14);
        margin.AddThemeConstantOverride("margin_bottom", 14);
        AddChild(margin);

        var root = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        root.AddThemeConstantOverride("separation", 10);
        margin.AddChild(root);

        var headerLabel = new Label
        {
            Text = Loc.T("project_doctor.subtitle"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
        };
        root.AddChild(headerLabel);

        _summaryLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        root.AddChild(_summaryLabel);

        _missingPacksBanner = new PanelContainer
        {
            Visible = false,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        var bannerRow = new HBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        bannerRow.AddThemeConstantOverride("separation", 10);
        var bannerMargin = new MarginContainer();
        bannerMargin.AddThemeConstantOverride("margin_left", 10);
        bannerMargin.AddThemeConstantOverride("margin_right", 10);
        bannerMargin.AddThemeConstantOverride("margin_top", 8);
        bannerMargin.AddThemeConstantOverride("margin_bottom", 8);
        bannerMargin.AddChild(bannerRow);
        _missingPacksBanner.AddChild(bannerMargin);

        _missingPacksLabel = new Label
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        bannerRow.AddChild(_missingPacksLabel);

        _openMarketplaceBtn = new Button
        {
            Text = Loc.T("project_doctor.open_marketplace"),
            Visible = _openMarketplace is not null || _installMissingPack is not null
        };
        _openMarketplaceBtn.Pressed += () =>
        {
            if (_lastReport is { MissingPackIds.Count: 1 } && _installMissingPack is not null)
                _installMissingPack(_lastReport.MissingPackIds[0]);
            else
                _openMarketplace?.Invoke();
        };
        bannerRow.AddChild(_openMarketplaceBtn);
        root.AddChild(_missingPacksBanner);

        var scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        root.AddChild(scroll);

        _issuesBox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _issuesBox.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(_issuesBox);

        var footer = new HBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        footer.AddThemeConstantOverride("separation", 8);
        root.AddChild(footer);

        var rescanBtn = new Button { Text = Loc.T("project_doctor.rescan") };
        rescanBtn.Pressed += RefreshReport;
        footer.AddChild(rescanBtn);

        var copyBtn = new Button { Text = Loc.T("project_doctor.copy_report") };
        copyBtn.Pressed += CopyReportToClipboard;
        footer.AddChild(copyBtn);

        footer.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });

        var closeBtn = new Button { Text = Loc.T("common.close") };
        closeBtn.Pressed += Hide;
        footer.AddChild(closeBtn);

        WorkspaceThemeManager.ThemeChanged += OnThemeChanged;
    }

    public override void _ExitTree()
    {
        WorkspaceThemeManager.ThemeChanged -= OnThemeChanged;
    }

    public void OpenDoctor()
    {
        RefreshReport();
        PopupCentered();
        GrabFocus();
    }

    public void RefreshIfVisible()
    {
        if (IsInsideTree() && Visible)
            RefreshReport();
    }

    private void OnThemeChanged(WorkspaceThemePalette _)
    {
        if (IsInsideTree() && Visible && _lastReport is not null)
            RenderReport(_lastReport);
    }

    private void RefreshReport()
    {
        _lastReport = _runCheck();
        RenderReport(_lastReport);
    }

    private void RenderReport(ProjectHealthReport report)
    {
        var palette = WorkspaceThemeManager.CurrentPalette;

        if (report.IsHealthy)
        {
            _summaryLabel.Text = Loc.Format(
                "project_doctor.summary_healthy",
                report.ProjectName,
                report.TotalTrackedFiles,
                $"{report.TotalDurationSeconds:0.0}");
            WorkspaceThemeManager.SetLabelColor(_summaryLabel, palette.SeveritySuccess);
        }
        else
        {
            _summaryLabel.Text = Loc.Format(
                "project_doctor.summary_issues",
                report.ProjectName,
                report.ErrorCount,
                report.WarningCount,
                report.MissingFileCount);
            WorkspaceThemeManager.SetLabelColor(
                _summaryLabel,
                report.ErrorCount > 0 ? palette.SeverityError : palette.SeverityWarning);
        }

        if (report.MissingPackIds.Count > 0)
        {
            _missingPacksLabel.Text = Loc.Format(
                "project_doctor.missing_packs_banner",
                string.Join(", ", report.MissingPackIds));
            WorkspaceThemeManager.SetLabelColor(_missingPacksLabel, palette.SeverityWarning);
            _missingPacksBanner.Visible = true;
        }
        else
        {
            _missingPacksBanner.Visible = false;
        }

        foreach (var child in _issuesBox.GetChildren())
            child.QueueFree();

        if (report.Issues.Count == 0)
        {
            var okLabel = new Label
            {
                Text = Loc.T("project_doctor.no_issues"),
                AutowrapMode = TextServer.AutowrapMode.WordSmart
            };
            WorkspaceThemeManager.SetLabelColor(okLabel, palette.SeveritySuccess);
            _issuesBox.AddChild(okLabel);
            return;
        }

        foreach (var issue in report.Issues)
        {
            var card = new PanelContainer
            {
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
            };
            var cardMargin = new MarginContainer();
            cardMargin.AddThemeConstantOverride("margin_left", 10);
            cardMargin.AddThemeConstantOverride("margin_right", 10);
            cardMargin.AddThemeConstantOverride("margin_top", 8);
            cardMargin.AddThemeConstantOverride("margin_bottom", 8);
            card.AddChild(cardMargin);

            var v = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            v.AddThemeConstantOverride("separation", 3);
            cardMargin.AddChild(v);

            var sevColor = issue.Severity switch
            {
                ProjectHealthSeverity.Error => palette.SeverityError,
                ProjectHealthSeverity.Warning => palette.SeverityWarning,
                _ => palette.SeverityInfo
            };

            var title = new Label
            {
                Text = $"[{issue.Severity.ToString().ToUpperInvariant()}] [{issue.Category}] {issue.Message}",
                AutowrapMode = TextServer.AutowrapMode.WordSmart
            };
            WorkspaceThemeManager.SetLabelColor(title, sevColor);
            v.AddChild(title);

            if (!string.IsNullOrWhiteSpace(issue.SuggestedFix))
            {
                var fixLabel = new Label
                {
                    Text = Loc.Format("project_doctor.suggested_fix", issue.SuggestedFix),
                    AutowrapMode = TextServer.AutowrapMode.WordSmart,
                    ThemeTypeVariation = WorkspaceThemeVariations.SecondaryLabel
                };
                v.AddChild(fixLabel);
            }

            if (issue.QuickFixKind == ProjectHealthQuickFixKind.RelinkFile &&
                _relinkFile is not null &&
                !string.IsNullOrWhiteSpace(issue.QuickFixTargetId))
            {
                var capturedIssue = issue;
                var actionRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                actionRow.AddThemeConstantOverride("separation", 6);
                var relinkBtn = new Button
                {
                    Text = Loc.T("project_doctor.relink_file"),
                    TooltipText = Loc.Format("project_doctor.relink_file_tooltip", capturedIssue.QuickFixTargetId!)
                };
                relinkBtn.Pressed += () => _relinkFile(capturedIssue, RefreshReport);
                actionRow.AddChild(relinkBtn);
                v.AddChild(actionRow);
            }
            else if (issue.QuickFixKind == ProjectHealthQuickFixKind.InstallMissingPack &&
                     _installMissingPack is not null &&
                     !string.IsNullOrWhiteSpace(issue.QuickFixTargetId))
            {
                var packId = issue.QuickFixTargetId!;
                var actionRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                actionRow.AddThemeConstantOverride("separation", 6);
                var installBtn = new Button
                {
                    Text = Loc.Format("project_doctor.install_missing_pack", packId),
                    TooltipText = Loc.Format("project_doctor.install_missing_pack_tooltip", packId)
                };
                installBtn.Pressed += () => _installMissingPack(packId);
                actionRow.AddChild(installBtn);
                v.AddChild(actionRow);
            }

            _issuesBox.AddChild(card);
        }
    }

    private void CopyReportToClipboard()
    {
        if (_lastReport is null)
            return;

        var sb = new StringBuilder();
        sb.AppendLine($"Project Doctor: {_lastReport.ProjectName} ({_lastReport.ProjectId})");
        sb.AppendLine($"Healthy: {_lastReport.IsHealthy} | Errors: {_lastReport.ErrorCount} | Warnings: {_lastReport.WarningCount} | Missing Files: {_lastReport.MissingFileCount}");
        if (_lastReport.MissingPackIds.Count > 0)
            sb.AppendLine($"Missing Packs: {string.Join(", ", _lastReport.MissingPackIds)}");
        foreach (var issue in _lastReport.Issues)
        {
            sb.AppendLine($"- [{issue.Severity}] [{issue.Code}] {issue.Message}");
            if (!string.IsNullOrWhiteSpace(issue.SuggestedFix))
                sb.AppendLine($"  Fix: {issue.SuggestedFix}");
        }

        DisplayServer.ClipboardSet(sb.ToString());
    }
}
