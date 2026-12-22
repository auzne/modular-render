using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Plugins;

/// <summary>
/// Host services exposed to an initialized plugin.
/// </summary>
public interface IPluginHostContext
{
    string PluginId { get; }
    string PluginDirectory { get; }
    string AppVersion { get; }
    SceneProject? CurrentProject { get; }
    float PlayheadTimeSeconds { get; }

    void Log(string message, bool isWarning = false);
    void ShowNotification(string message, bool isError = false);
    void OpenPanel(string panelId);
    void RequestPanelRefresh(string panelId);
    void RequestWorkspaceRefresh();
}

/// <summary>
/// Engine-agnostic contract implemented by user-authored Modular Render C# plugins.
/// Plugins referencing only <c>ModularRender.Core</c> can contribute Command Palette actions,
/// declarative dock/floating UI panels, and persistent per-object/project inspector properties.
/// </summary>
public interface IModularRenderPlugin
{
    void Initialize(IPluginHostContext host);
    void Shutdown();

    IReadOnlyList<PluginActionDefinition> GetActions();
    IReadOnlyList<PluginPanelDefinition> GetPanels();
    IReadOnlyList<PluginInspectorPropertyDefinition> GetInspectorProperties();

    PluginActionResult ExecuteAction(string actionId, PluginActionContext context);
    PluginPanelViewModel? BuildPanelView(string panelId, PluginPanelContext context);
    void OnPanelWidgetChanged(string panelId, string widgetId, string? value, PluginPanelContext context);
    void OnInspectorPropertyChanged(PluginPropertyTarget target, string propertyId, string? value, PluginActionContext context);
}

/// <summary>
/// Convenience base class for C# plugins so authors only need to override the hooks they use.
/// </summary>
public abstract class ModularRenderPluginBase : IModularRenderPlugin
{
    protected IPluginHostContext? Host { get; private set; }

    public virtual void Initialize(IPluginHostContext host) => Host = host;
    public virtual void Shutdown() => Host = null;

    public virtual IReadOnlyList<PluginActionDefinition> GetActions() => [];
    public virtual IReadOnlyList<PluginPanelDefinition> GetPanels() => [];
    public virtual IReadOnlyList<PluginInspectorPropertyDefinition> GetInspectorProperties() => [];

    public virtual PluginActionResult ExecuteAction(string actionId, PluginActionContext context) =>
        PluginActionResult.Fail($"Action '{actionId}' is not implemented.");

    public virtual PluginPanelViewModel? BuildPanelView(string panelId, PluginPanelContext context) => null;

    public virtual void OnPanelWidgetChanged(string panelId, string widgetId, string? value, PluginPanelContext context)
    {
    }

    public virtual void OnInspectorPropertyChanged(PluginPropertyTarget target, string propertyId, string? value, PluginActionContext context)
    {
    }
}

/// <summary>
/// Built-in <see cref="IModularRenderPlugin"/> implementation that runs manifest-only declarative plugins
/// (no compiled C# assembly required).
/// </summary>
public sealed class DeclarativeManifestPlugin : ModularRenderPluginBase
{
    private readonly PluginManifest _manifest;
    private readonly Dictionary<string, Dictionary<string, string>> _panelValues = new(StringComparer.Ordinal);
    private readonly List<string> _logLines = [];

    public DeclarativeManifestPlugin(PluginManifest manifest)
    {
        _manifest = manifest ?? throw new ArgumentNullException(nameof(manifest));
    }

    public override void Initialize(IPluginHostContext host)
    {
        base.Initialize(host);
        AppendLog($"Initialized '{_manifest.Name}' v{_manifest.Version}.");
    }

    public override IReadOnlyList<PluginActionDefinition> GetActions() => _manifest.Actions;
    public override IReadOnlyList<PluginPanelDefinition> GetPanels() => _manifest.Panels;
    public override IReadOnlyList<PluginInspectorPropertyDefinition> GetInspectorProperties() => _manifest.InspectorProperties;

    public override PluginPanelViewModel? BuildPanelView(string panelId, PluginPanelContext context)
    {
        var panel = _manifest.Panels.FirstOrDefault(p => string.Equals(p.Id, panelId, StringComparison.Ordinal));
        if (panel is null)
            return null;

        _panelValues.TryGetValue(panelId, out var state);
        var resolvedWidgets = new List<PluginWidgetDefinition>(panel.Widgets.Count);
        foreach (var widget in panel.Widgets)
        {
            var currentVal = state is not null && state.TryGetValue(widget.Id, out var stored)
                ? stored
                : widget.Value;
            resolvedWidgets.Add(widget with { Value = currentVal });
        }

        var status = context.Project is not null
            ? $"Project: {context.Project.Name} @ {context.PlayheadTimeSeconds:0.00}s"
            : "No active project";

        return new PluginPanelViewModel(
            panel.Id,
            panel.Title,
            resolvedWidgets,
            status,
            _logLines.ToArray());
    }

    public override void OnPanelWidgetChanged(string panelId, string widgetId, string? value, PluginPanelContext context)
    {
        if (!_panelValues.TryGetValue(panelId, out var state))
        {
            state = new Dictionary<string, string>(StringComparer.Ordinal);
            _panelValues[panelId] = state;
        }

        state[widgetId] = value ?? string.Empty;
    }

    public override void OnInspectorPropertyChanged(
        PluginPropertyTarget target,
        string propertyId,
        string? value,
        PluginActionContext context)
    {
        AppendLog($"Property '{propertyId}' on {target.TargetKind}:{target.TargetId} = '{value ?? string.Empty}'.");
        foreach (var panel in _manifest.Panels)
            context.RefreshPanel?.Invoke(panel.Id);
    }

    public override PluginActionResult ExecuteAction(string actionId, PluginActionContext context)
    {
        var action = _manifest.Actions.FirstOrDefault(a => string.Equals(a.Id, actionId, StringComparison.Ordinal));
        if (action is null)
            return PluginActionResult.Fail($"Unknown declarative action '{actionId}'.");

        if (action.RequiresProject && context.Project is null)
            return PluginActionResult.Fail("An active project is required for this plugin action.");

        var p = action.Parameters ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        switch (action.Operation)
        {
            case PluginDeclarativeOperationKind.Notify:
            {
                var template = GetParam(p, "message") ?? action.Title;
                var msg = ExpandTokens(template, context);
                AppendLog(msg);
                context.Notify?.Invoke(msg, false);
                RefreshAllPanels(context);
                return PluginActionResult.Ok(msg);
            }

            case PluginDeclarativeOperationKind.OpenPanel:
            {
                var panelId = GetParam(p, "panel_id") ?? _manifest.Panels.FirstOrDefault()?.Id;
                if (string.IsNullOrWhiteSpace(panelId))
                    return PluginActionResult.Fail("No panel_id specified for open_panel action.");

                context.OpenPanel?.Invoke(panelId);
                return PluginActionResult.Ok();
            }

            case PluginDeclarativeOperationKind.AddMarker:
            {
                if (context.Project is null)
                    return PluginActionResult.Fail("No active project.");

                var rawLabel = GetParam(p, "label") ?? "Plugin Marker";
                var label = ExpandTokens(rawLabel, context);
                var marker = new TimelineMarker
                {
                    MarkerId = $"plugin_{_manifest.Id}_{Guid.NewGuid().ToString("N")[..8]}",
                    TimeSeconds = Math.Max(0f, context.PlayheadTimeSeconds),
                    Label = label,
                    Notes = ExpandTokens(GetParam(p, "notes") ?? $"Added by {_manifest.Name}", context)
                };

                if (context.CommandHistory is not null)
                    context.CommandHistory.Execute(new AddTimelineMarkerCommand(context.Project, marker));
                else
                    context.Project.AddTimelineMarker(marker);

                var msg = $"Added marker '{marker.Label}' at {marker.TimeSeconds:0.00}s.";
                AppendLog(msg);
                context.Notify?.Invoke(msg, false);
                RefreshAllPanels(context);
                return PluginActionResult.Ok(msg, requestRefresh: true);
            }

            case PluginDeclarativeOperationKind.SetProperty:
            {
                if (context.Project is null)
                    return PluginActionResult.Fail("No active project.");

                var propId = GetParam(p, "property_id");
                if (string.IsNullOrWhiteSpace(propId))
                    return PluginActionResult.Fail("Missing 'property_id' parameter.");

                var value = ExpandTokens(GetParam(p, "value") ?? string.Empty, context);
                var target = string.Equals(GetParam(p, "target"), "project", StringComparison.OrdinalIgnoreCase)
                    ? PluginPropertyTarget.Project
                    : context.SelectedTarget;

                context.SetPluginProperty(target, propId, value);
                var msg = $"Updated '{propId}' to '{value}'.";
                AppendLog(msg);
                RefreshAllPanels(context);
                return PluginActionResult.Ok(msg, requestRefresh: true);
            }

            case PluginDeclarativeOperationKind.ResetPluginProperties:
            {
                if (context.Project is null)
                    return PluginActionResult.Fail("No active project.");

                var entries = context.Project.PluginProperties
                    .Where(e => string.Equals(e.PluginId, _manifest.Id, StringComparison.Ordinal))
                    .ToArray();

                foreach (var entry in entries)
                {
                    if (context.CommandHistory is not null)
                    {
                        context.CommandHistory.Execute(new RemovePluginPropertyCommand(
                            context.Project,
                            entry.PluginId,
                            entry.TargetKind,
                            entry.TargetId,
                            entry.PropertyId));
                    }
                    else
                    {
                        context.Project.RemovePluginProperty(
                            entry.PluginId,
                            entry.TargetKind,
                            entry.TargetId,
                            entry.PropertyId);
                    }
                }

                var msg = $"Reset {entries.Length} plugin property value(s).";
                AppendLog(msg);
                context.Notify?.Invoke(msg, false);
                RefreshAllPanels(context);
                return PluginActionResult.Ok(msg, requestRefresh: true);
            }

            default:
            {
                var msg = $"Executed '{action.Title}'.";
                AppendLog(msg);
                RefreshAllPanels(context);
                return PluginActionResult.Ok(msg);
            }
        }
    }

    private void RefreshAllPanels(PluginActionContext context)
    {
        foreach (var panel in _manifest.Panels)
            context.RefreshPanel?.Invoke(panel.Id);
    }

    private void AppendLog(string line)
    {
        _logLines.Add(line);
        if (_logLines.Count > 50)
            _logLines.RemoveAt(0);
    }

    private static string? GetParam(Dictionary<string, string> parameters, string key)
    {
        if (parameters.TryGetValue(key, out var exact))
            return exact;

        foreach (var kvp in parameters)
        {
            if (string.Equals(kvp.Key, key, StringComparison.OrdinalIgnoreCase))
                return kvp.Value;
        }

        return null;
    }

    private static string ExpandTokens(string template, PluginActionContext context)
    {
        var result = template
            .Replace("{project}", context.Project?.Name ?? "(none)", StringComparison.Ordinal)
            .Replace("{time}", context.PlayheadTimeSeconds.ToString("0.00", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{target_kind}", context.SelectedTarget.TargetKind.ToString(), StringComparison.Ordinal)
            .Replace("{target_id}", context.SelectedTarget.TargetId, StringComparison.Ordinal);

        foreach (var kvp in context.WidgetValues)
            result = result.Replace($"{{widget:{kvp.Key}}}", kvp.Value ?? string.Empty, StringComparison.Ordinal);

        return result;
    }
}
