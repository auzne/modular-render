using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.App.UI;
using ModularRender.Core.Commands;
using ModularRender.Core.Plugins;
using ModularRender.Core.Settings;
using ModularRender.Core.Timeline;

namespace ModularRender.App.Plugins;

/// <summary>
/// Application-level plugin manager bridging <see cref="PluginHostRuntime"/> with
/// <see cref="WorkspaceDockHost"/>, floating <see cref="PluginToolWindow"/>s,
/// <see cref="SequencerInspectorPanel"/>, and the Command Palette.
/// </summary>
public sealed class PluginManagerService : IDisposable
{
    private readonly Node _windowHostNode;
    private readonly WorkspaceDockHost _dockHost;
    private readonly string _appVersion;
    private readonly Func<SceneProject?> _getProject;
    private readonly Func<CommandHistory> _getCommandHistory;
    private readonly Func<PluginPropertyTarget> _getSelectedTarget;
    private readonly Func<float> _getPlayheadTime;
    private readonly Action<string, bool> _notify;
    private readonly Action _requestWorkspaceRefresh;

    private readonly PluginTrustStore _trustStore;
    private readonly PluginCatalogManager _catalog;
    private readonly PluginHostRuntime _runtime;

    private readonly List<string> _mountedDockPanelIds = [];
    private readonly Dictionary<string, PluginDeclarativePanelView> _declarativeViews = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PluginToolWindow> _floatingWindows = new(StringComparer.Ordinal);

    public PluginManagerService(
        Node windowHostNode,
        WorkspaceDockHost dockHost,
        string appVersion,
        Func<SceneProject?> getProject,
        Func<CommandHistory> getCommandHistory,
        Func<PluginPropertyTarget> getSelectedTarget,
        Func<float> getPlayheadTime,
        Action<string, bool> notify,
        Action requestWorkspaceRefresh,
        string? pluginsDirectoryOverride = null,
        string? trustFilePathOverride = null)
    {
        _windowHostNode = windowHostNode ?? throw new ArgumentNullException(nameof(windowHostNode));
        _dockHost = dockHost ?? throw new ArgumentNullException(nameof(dockHost));
        _appVersion = string.IsNullOrWhiteSpace(appVersion) ? "0.0.0" : appVersion;
        _getProject = getProject ?? throw new ArgumentNullException(nameof(getProject));
        _getCommandHistory = getCommandHistory ?? throw new ArgumentNullException(nameof(getCommandHistory));
        _getSelectedTarget = getSelectedTarget ?? throw new ArgumentNullException(nameof(getSelectedTarget));
        _getPlayheadTime = getPlayheadTime ?? throw new ArgumentNullException(nameof(getPlayheadTime));
        _notify = notify ?? throw new ArgumentNullException(nameof(notify));
        _requestWorkspaceRefresh = requestWorkspaceRefresh ?? throw new ArgumentNullException(nameof(requestWorkspaceRefresh));

        var pluginsDir = string.IsNullOrWhiteSpace(pluginsDirectoryOverride)
            ? AppPaths.GetUserPluginsDirectory()
            : pluginsDirectoryOverride;
        var trustFile = string.IsNullOrWhiteSpace(trustFilePathOverride)
            ? AppPaths.GetPluginTrustFilePath()
            : trustFilePathOverride;

        _trustStore = new PluginTrustStore(trustFile);
        _catalog = new PluginCatalogManager(pluginsDir, _trustStore);
        _runtime = new PluginHostRuntime(_catalog, CreateHostContext);
        _runtime.PluginsChanged += () => PluginsChanged?.Invoke();
    }

    public string PluginsDirectory => _catalog.PluginsDirectory;
    public PluginCatalogManager Catalog => _catalog;
    public PluginTrustStore TrustStore => _trustStore;
    public PluginHostRuntime Runtime => _runtime;

    public IReadOnlyList<DiscoveredPlugin> DiscoveredPlugins => _runtime.DiscoveredPlugins;
    public IReadOnlyCollection<LoadedPluginInstance> LoadedPlugins => _runtime.LoadedPlugins;

    public event Action? PluginsChanged;

    public IReadOnlyList<DiscoveredPlugin> ReloadPlugins(bool emitNotifications = false)
    {
        UnmountAllPluginUi();
        var discovered = _runtime.ReloadAll();
        MountActivePluginPanels();

        if (emitNotifications)
        {
            var modifiedCount = discovered.Count(p => p.TrustState == PluginTrustState.FingerprintChanged);
            if (modifiedCount > 0)
                _notify(Loc.Format("plugins.notify_modified_disabled", modifiedCount), true);

            var errorCount = discovered.Count(p => p.TrustState == PluginTrustState.LoadError);
            if (errorCount > 0)
                _notify(Loc.Format("plugins.notify_load_errors", errorCount), true);
        }

        PluginsChanged?.Invoke();
        return discovered;
    }

    public PluginTrustRecord? TrustPlugin(string pluginId, bool enableImmediately)
    {
        var plugin = _runtime.DiscoveredPlugins.FirstOrDefault(p =>
            string.Equals(p.PluginId, pluginId, StringComparison.OrdinalIgnoreCase));
        if (plugin?.Manifest is null || plugin.ValidationErrors.Count > 0)
            return null;

        var record = _trustStore.TrustPlugin(plugin.Manifest, plugin.Fingerprint, enableImmediately);
        ReloadPlugins(emitNotifications: false);
        return record;
    }

    public bool SetPluginEnabled(string pluginId, bool enabled)
    {
        var plugin = _runtime.DiscoveredPlugins.FirstOrDefault(p =>
            string.Equals(p.PluginId, pluginId, StringComparison.OrdinalIgnoreCase));
        if (plugin is null)
            return false;

        if (!_trustStore.TrySetEnabled(plugin.PluginId, plugin.Fingerprint, enabled))
            return false;

        ReloadPlugins(emitNotifications: false);
        return true;
    }

    public bool RevokePluginTrust(string pluginId)
    {
        var revoked = _trustStore.RevokeTrust(pluginId);
        ReloadPlugins(emitNotifications: false);
        return revoked;
    }

    public PluginInstallResult InstallFromPath(string path)
    {
        var result = _catalog.InstallFromPath(path, overwriteExisting: true);
        ReloadPlugins(emitNotifications: false);
        return result;
    }

    public PluginInstallResult CreateSamplePlugin()
    {
        var result = _catalog.CreateSamplePlugin();
        ReloadPlugins(emitNotifications: false);
        return result;
    }

    public bool UninstallPlugin(string pluginId)
    {
        UnmountAllPluginUi();
        _runtime.UnloadAll(notify: false);
        var removed = _catalog.UninstallPlugin(pluginId);
        ReloadPlugins(emitNotifications: false);
        return removed;
    }

    public IReadOnlyList<RegisteredPluginAction> GetActiveActions() => _runtime.GetActiveActions();
    public IReadOnlyList<RegisteredPluginPanel> GetActivePanels() => _runtime.GetActivePanels();

    public IReadOnlyList<RegisteredPluginInspectorProperty> GetInspectorPropertiesForTarget(PluginInspectorTargetKind kind) =>
        _runtime.GetInspectorPropertiesForTarget(kind);

    public PluginActionResult ExecuteAction(
        string pluginId,
        string actionId,
        IReadOnlyDictionary<string, string>? widgetValues = null)
    {
        var context = BuildActionContext(pluginId, widgetValues);
        var result = _runtime.ExecuteAction(pluginId, actionId, context);

        if (!result.Succeeded && !string.IsNullOrWhiteSpace(result.Message))
            _notify(result.Message, true);
        else if (result.RequestWorkspaceRefresh)
            _requestWorkspaceRefresh();

        return result;
    }

    public void NotifyInspectorPropertyChanged(
        string pluginId,
        PluginPropertyTarget target,
        string propertyId,
        string? value)
    {
        var context = BuildActionContext(pluginId);
        _runtime.NotifyInspectorPropertyChanged(pluginId, target, propertyId, value, context);
    }

    public void OpenPanel(string pluginId, string panelId)
    {
        var fullId = $"plugin:{pluginId}:{panelId}";
        if (_floatingWindows.TryGetValue(fullId, out var window) && GodotObject.IsInstanceValid(window))
        {
            RefreshPanelView(fullId);
            window.ShowAndFocus();
            return;
        }

        if (_dockHost.HasPanel(fullId))
        {
            RefreshPanelView(fullId);
            _dockHost.RevealPanel(fullId);
        }
    }

    public void RefreshPanelView(string fullPanelId)
    {
        if (_declarativeViews.TryGetValue(fullPanelId, out var view) && GodotObject.IsInstanceValid(view))
            view.RefreshView();
    }

    public void RefreshAllPanelViews()
    {
        foreach (var view in _declarativeViews.Values)
        {
            if (GodotObject.IsInstanceValid(view))
                view.RefreshView();
        }
    }

    public void Dispose()
    {
        UnmountAllPluginUi();
        _runtime.Dispose();
    }

    private void MountActivePluginPanels()
    {
        foreach (var registered in _runtime.GetActivePanels())
        {
            var loaded = _runtime.TryGetLoadedPlugin(registered.PluginId);
            if (loaded is null)
                continue;

            var def = registered.Definition;
            var fullPanelId = registered.FullPanelId;
            Control? panelControl = null;

            if (loaded.Instance is IGodotPluginUiProvider godotUi)
            {
                try
                {
                    panelControl = godotUi.CreateGodotPanelControl(def.Id, BuildPanelContext(registered.PluginId, def.Id, null));
                }
                catch (Exception ex)
                {
                    _notify($"Plugin '{registered.PluginName}' custom UI failed: {ex.Message}", true);
                }
            }

            if (panelControl is null)
            {
                var capturedPluginId = registered.PluginId;
                var capturedPanelId = def.Id;
                var declarativeView = new PluginDeclarativePanelView(
                    capturedPluginId,
                    capturedPanelId,
                    values => _runtime.BuildPanelView(capturedPluginId, capturedPanelId, BuildPanelContext(capturedPluginId, capturedPanelId, values)),
                    (widgetId, value, values) =>
                    {
                        _runtime.NotifyPanelWidgetChanged(
                            capturedPluginId,
                            capturedPanelId,
                            widgetId,
                            value,
                            BuildPanelContext(capturedPluginId, capturedPanelId, values));
                    },
                    (actionId, values) => ExecuteAction(capturedPluginId, actionId, values));

                _declarativeViews[fullPanelId] = declarativeView;
                panelControl = declarativeView;
            }

            if (def.Kind == PluginPanelKind.FloatingWindow)
            {
                var win = new PluginToolWindow(
                    fullPanelId,
                    def.Title,
                    panelControl,
                    new Vector2I((int)MathF.Max(260f, def.DefaultWidth), (int)MathF.Max(200f, def.DefaultHeight)));
                _windowHostNode.AddChild(win);
                _floatingWindows[fullPanelId] = win;
            }
            else
            {
                var zone = def.DefaultZone switch
                {
                    PluginDockZonePreference.Left => DockZone.Left,
                    PluginDockZonePreference.Bottom => DockZone.Bottom,
                    _ => DockZone.Right
                };
                var shortLabel = string.IsNullOrWhiteSpace(def.ShortTabLabel) ? def.Title : def.ShortTabLabel;
                _dockHost.RegisterPanel(
                    panelId: fullPanelId,
                    title: def.Title,
                    shortTabLabel: shortLabel,
                    content: panelControl,
                    defaultZone: zone,
                    defaultState: DockPanelState.Retracted,
                    defaultFlyoutExtent: Math.Clamp(def.DefaultWidth, 240f, 720f));
                _mountedDockPanelIds.Add(fullPanelId);
            }
        }
    }

    private void UnmountAllPluginUi()
    {
        foreach (var dockId in _mountedDockPanelIds)
            _dockHost.UnregisterPanel(dockId);
        _mountedDockPanelIds.Clear();

        foreach (var win in _floatingWindows.Values)
        {
            if (GodotObject.IsInstanceValid(win))
            {
                if (win.GetParent() is Node parent)
                    parent.RemoveChild(win);
                win.QueueFree();
            }
        }

        _floatingWindows.Clear();
        _declarativeViews.Clear();
    }

    private IPluginHostContext CreateHostContext(DiscoveredPlugin plugin) =>
        new PluginHostContextImpl(this, plugin.PluginId, plugin.DirectoryPath, _appVersion);

    private PluginActionContext BuildActionContext(
        string pluginId,
        IReadOnlyDictionary<string, string>? widgetValues = null)
    {
        var mergedValues = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kvp in _declarativeViews)
        {
            if (!string.Equals(kvp.Value.PluginId, pluginId, StringComparison.Ordinal))
                continue;

            foreach (var w in kvp.Value.WidgetValues)
                mergedValues[w.Key] = w.Value;
        }

        if (widgetValues is not null)
        {
            foreach (var w in widgetValues)
                mergedValues[w.Key] = w.Value;
        }

        return new PluginActionContext
        {
            PluginId = pluginId,
            Project = _getProject(),
            CommandHistory = _getCommandHistory(),
            SelectedTarget = _getSelectedTarget(),
            PlayheadTimeSeconds = _getPlayheadTime(),
            WidgetValues = mergedValues,
            Notify = _notify,
            OpenPanel = panelId => OpenPanel(pluginId, panelId),
            RefreshPanel = panelId => RefreshPanelView($"plugin:{pluginId}:{panelId}"),
            RequestWorkspaceRefresh = _requestWorkspaceRefresh
        };
    }

    private PluginPanelContext BuildPanelContext(
        string pluginId,
        string panelId,
        IReadOnlyDictionary<string, string>? widgetValues) =>
        new()
        {
            PluginId = pluginId,
            PanelId = panelId,
            Project = _getProject(),
            CommandHistory = _getCommandHistory(),
            SelectedTarget = _getSelectedTarget(),
            PlayheadTimeSeconds = _getPlayheadTime(),
            WidgetValues = widgetValues ?? new Dictionary<string, string>(StringComparer.Ordinal),
            Notify = _notify,
            OpenPanel = targetPanelId => OpenPanel(pluginId, targetPanelId),
            RefreshPanel = targetPanelId => RefreshPanelView($"plugin:{pluginId}:{targetPanelId}"),
            RequestWorkspaceRefresh = _requestWorkspaceRefresh
        };

    private sealed class PluginHostContextImpl : IPluginHostContext
    {
        private readonly PluginManagerService _service;

        public PluginHostContextImpl(PluginManagerService service, string pluginId, string pluginDirectory, string appVersion)
        {
            _service = service;
            PluginId = pluginId;
            PluginDirectory = pluginDirectory;
            AppVersion = appVersion;
        }

        public string PluginId { get; }
        public string PluginDirectory { get; }
        public string AppVersion { get; }
        public SceneProject? CurrentProject => _service._getProject();
        public float PlayheadTimeSeconds => _service._getPlayheadTime();

        public void Log(string message, bool isWarning = false)
        {
            if (isWarning)
                GD.PushWarning($"[Plugin:{PluginId}] {message}");
            else
                GD.Print($"[Plugin:{PluginId}] {message}");
        }

        public void ShowNotification(string message, bool isError = false) =>
            _service._notify(message, isError);

        public void OpenPanel(string panelId) =>
            _service.OpenPanel(PluginId, panelId);

        public void RequestPanelRefresh(string panelId) =>
            _service.RefreshPanelView($"plugin:{PluginId}:{panelId}");

        public void RequestWorkspaceRefresh() =>
            _service._requestWorkspaceRefresh();
    }
}
