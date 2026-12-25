using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;

namespace ModularRender.Core.Plugins;

/// <summary>
/// Registered action contributed by an active plugin.
/// </summary>
public sealed record RegisteredPluginAction(
    string PluginId,
    string PluginName,
    PluginActionDefinition Definition)
{
    public string FullActionId => $"{PluginId}:{Definition.Id}";
}

/// <summary>
/// Registered UI panel contributed by an active plugin.
/// </summary>
public sealed record RegisteredPluginPanel(
    string PluginId,
    string PluginName,
    PluginPanelDefinition Definition)
{
    public string FullPanelId => $"plugin:{PluginId}:{Definition.Id}";
}

/// <summary>
/// Registered inspector property contributed by an active plugin.
/// </summary>
public sealed record RegisteredPluginInspectorProperty(
    string PluginId,
    string PluginName,
    PluginInspectorPropertyDefinition Definition);

/// <summary>
/// Live loaded plugin instance managed by <see cref="PluginHostRuntime"/>.
/// </summary>
public sealed class LoadedPluginInstance
{
    internal LoadedPluginInstance(
        DiscoveredPlugin discovered,
        IModularRenderPlugin instance,
        PluginAssemblyLoadContext? loadContext,
        IReadOnlyList<PluginActionDefinition> actions,
        IReadOnlyList<PluginPanelDefinition> panels,
        IReadOnlyList<PluginInspectorPropertyDefinition> inspectorProperties)
    {
        Discovered = discovered;
        Instance = instance;
        LoadContext = loadContext;
        Actions = actions;
        Panels = panels;
        InspectorProperties = inspectorProperties;
    }

    public DiscoveredPlugin Discovered { get; }
    public string PluginId => Discovered.PluginId;
    public PluginManifest Manifest => Discovered.Manifest!;
    public IModularRenderPlugin Instance { get; }
    internal PluginAssemblyLoadContext? LoadContext { get; }
    public IReadOnlyList<PluginActionDefinition> Actions { get; }
    public IReadOnlyList<PluginPanelDefinition> Panels { get; }
    public IReadOnlyList<PluginInspectorPropertyDefinition> InspectorProperties { get; }
}

/// <summary>
/// Collectible <see cref="AssemblyLoadContext"/> isolating a C# plugin's private dependencies
/// while sharing host contracts (<c>ModularRender.Core</c>, <c>GodotSharp</c>, etc.) from the default ALC.
/// </summary>
internal sealed class PluginAssemblyLoadContext : AssemblyLoadContext
{
    private readonly AssemblyDependencyResolver _resolver;

    public PluginAssemblyLoadContext(string pluginAssemblyPath)
        : base($"ModularRenderPlugin:{Path.GetFileNameWithoutExtension(pluginAssemblyPath)}", isCollectible: true)
    {
        _resolver = new AssemblyDependencyResolver(pluginAssemblyPath);
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        // Always unify shared host assemblies so interfaces like IModularRenderPlugin and Godot.Control match.
        var name = assemblyName.Name;
        if (string.Equals(name, "ModularRender.Core", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "ModularRender.App", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "GodotSharp", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var path = _resolver.ResolveAssemblyToPath(assemblyName);
        return path is not null ? LoadFromAssemblyPath(path) : null;
    }

    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path is not null ? LoadUnmanagedDllFromPath(path) : IntPtr.Zero;
    }
}

/// <summary>
/// Manages discovery, trust-gated loading, exception isolation, and unloading of user-created plugins.
/// Strictly refuses to load any plugin whose <see cref="PluginTrustState"/> is not <see cref="PluginTrustState.TrustedEnabled"/>.
/// </summary>
public sealed class PluginHostRuntime : IDisposable
{
    private readonly PluginCatalogManager _catalog;
    private readonly Func<DiscoveredPlugin, IPluginHostContext> _hostContextFactory;
    private readonly Dictionary<string, LoadedPluginInstance> _loaded = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _runtimeErrors = new(StringComparer.Ordinal);
    private IReadOnlyList<DiscoveredPlugin> _discovered = [];

    public PluginHostRuntime(
        PluginCatalogManager catalog,
        Func<DiscoveredPlugin, IPluginHostContext> hostContextFactory)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _hostContextFactory = hostContextFactory ?? throw new ArgumentNullException(nameof(hostContextFactory));
    }

    public PluginCatalogManager Catalog => _catalog;
    public PluginTrustStore TrustStore => _catalog.TrustStore;

    public IReadOnlyList<DiscoveredPlugin> DiscoveredPlugins => _discovered;
    public IReadOnlyCollection<LoadedPluginInstance> LoadedPlugins => _loaded.Values;
    public IReadOnlyDictionary<string, string> RuntimeErrors => _runtimeErrors;

    public bool TryGetRuntimeError(string pluginId, out string? error)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
        {
            error = null;
            return false;
        }

        return _runtimeErrors.TryGetValue(pluginId.Trim().ToLowerInvariant(), out error);
    }

    public event Action? PluginsChanged;

    /// <summary>
    /// Reloads trust records, scans the plugins directory, unloads disabled/modified plugins,
    /// and loads every plugin that is <see cref="PluginTrustState.TrustedEnabled"/>.
    /// </summary>
    public IReadOnlyList<DiscoveredPlugin> ReloadAll()
    {
        UnloadAll(notify: false);
        _runtimeErrors.Clear();
        _catalog.TrustStore.Load();

        var scanned = _catalog.DiscoverPlugins();
        var updated = new List<DiscoveredPlugin>(scanned.Count);

        foreach (var plugin in scanned)
        {
            if (plugin.CanLoad)
            {
                var loadResult = TryLoadPlugin(plugin);
                updated.Add(loadResult);
            }
            else
            {
                updated.Add(plugin);
            }
        }

        _discovered = updated;
        PluginsChanged?.Invoke();
        return _discovered;
    }

    public LoadedPluginInstance? TryGetLoadedPlugin(string pluginId)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
            return null;

        return _loaded.TryGetValue(pluginId.Trim().ToLowerInvariant(), out var loaded) ? loaded : null;
    }

    public IReadOnlyList<RegisteredPluginAction> GetActiveActions()
    {
        var list = new List<RegisteredPluginAction>();
        foreach (var loaded in _loaded.Values.OrderBy(p => p.Manifest.Name, StringComparer.OrdinalIgnoreCase))
        {
            foreach (var action in loaded.Actions)
                list.Add(new RegisteredPluginAction(loaded.PluginId, loaded.Manifest.Name, action));
        }

        return list;
    }

    public IReadOnlyList<RegisteredPluginPanel> GetActivePanels()
    {
        var list = new List<RegisteredPluginPanel>();
        foreach (var loaded in _loaded.Values.OrderBy(p => p.Manifest.Name, StringComparer.OrdinalIgnoreCase))
        {
            foreach (var panel in loaded.Panels)
                list.Add(new RegisteredPluginPanel(loaded.PluginId, loaded.Manifest.Name, panel));
        }

        return list;
    }

    public IReadOnlyList<RegisteredPluginInspectorProperty> GetInspectorPropertiesForTarget(PluginInspectorTargetKind targetKind)
    {
        var list = new List<RegisteredPluginInspectorProperty>();
        foreach (var loaded in _loaded.Values.OrderBy(p => p.Manifest.Name, StringComparer.OrdinalIgnoreCase))
        {
            foreach (var prop in loaded.InspectorProperties)
            {
                if (prop.Targets.Contains(targetKind))
                    list.Add(new RegisteredPluginInspectorProperty(loaded.PluginId, loaded.Manifest.Name, prop));
            }
        }

        return list;
    }

    public PluginActionResult ExecuteAction(string pluginId, string actionId, PluginActionContext context)
    {
        var loaded = TryGetLoadedPlugin(pluginId);
        if (loaded is null)
            return PluginActionResult.Fail($"Plugin '{pluginId}' is not currently enabled.");

        try
        {
            return loaded.Instance.ExecuteAction(actionId, context);
        }
        catch (Exception ex)
        {
            return PluginActionResult.Fail($"Plugin '{loaded.Manifest.Name}' action '{actionId}' failed: {ex.Message}");
        }
    }

    public PluginPanelViewModel? BuildPanelView(string pluginId, string panelId, PluginPanelContext context)
    {
        var loaded = TryGetLoadedPlugin(pluginId);
        if (loaded is null)
            return null;

        try
        {
            return loaded.Instance.BuildPanelView(panelId, context);
        }
        catch (Exception ex)
        {
            return new PluginPanelViewModel(
                panelId,
                loaded.Manifest.Name,
                [
                    new PluginWidgetDefinition
                    {
                        Id = "error",
                        Kind = PluginWidgetKind.StatusBadge,
                        Label = $"Plugin panel error: {ex.Message}",
                        Tone = "danger"
                    }
                ]);
        }
    }

    public void NotifyPanelWidgetChanged(string pluginId, string panelId, string widgetId, string? value, PluginPanelContext context)
    {
        var loaded = TryGetLoadedPlugin(pluginId);
        if (loaded is null)
            return;

        try
        {
            loaded.Instance.OnPanelWidgetChanged(panelId, widgetId, value, context);
        }
        catch (Exception ex)
        {
            context.Notify?.Invoke($"Plugin '{loaded.Manifest.Name}' widget update failed: {ex.Message}", true);
        }
    }

    public void NotifyInspectorPropertyChanged(
        string pluginId,
        PluginPropertyTarget target,
        string propertyId,
        string? value,
        PluginActionContext context)
    {
        var loaded = TryGetLoadedPlugin(pluginId);
        if (loaded is null)
            return;

        try
        {
            loaded.Instance.OnInspectorPropertyChanged(target, propertyId, value, context);
        }
        catch (Exception ex)
        {
            context.Notify?.Invoke($"Plugin '{loaded.Manifest.Name}' inspector hook failed: {ex.Message}", true);
        }
    }

    public void UnloadAll(bool notify = true)
    {
        foreach (var loaded in _loaded.Values)
            ShutdownAndUnload(loaded);

        _loaded.Clear();

        if (notify)
            PluginsChanged?.Invoke();
    }

    public void Dispose() => UnloadAll(notify: false);

    private DiscoveredPlugin TryLoadPlugin(DiscoveredPlugin plugin)
    {
        PluginAssemblyLoadContext? alc = null;
        IModularRenderPlugin? instance = null;

        try
        {
            var manifest = plugin.Manifest!;
            if (manifest.IsAssemblyPlugin)
            {
                var assemblyPath = Path.GetFullPath(Path.Combine(plugin.DirectoryPath, manifest.EntryAssembly!));
                alc = new PluginAssemblyLoadContext(assemblyPath);
                var assembly = alc.LoadFromAssemblyPath(assemblyPath);
                var pluginType = ResolvePluginType(assembly, manifest.EntryType);
                if (pluginType is null)
                {
                    throw new InvalidOperationException(
                        string.IsNullOrWhiteSpace(manifest.EntryType)
                            ? $"No public class implementing {nameof(IModularRenderPlugin)} was found in '{manifest.EntryAssembly}'."
                            : $"Entry type '{manifest.EntryType}' was not found or does not implement {nameof(IModularRenderPlugin)}.");
                }

                instance = (IModularRenderPlugin)(Activator.CreateInstance(pluginType)
                    ?? throw new InvalidOperationException($"Failed to instantiate '{pluginType.FullName}'."));
            }
            else
            {
                instance = new DeclarativeManifestPlugin(manifest);
            }

            var hostContext = _hostContextFactory(plugin);
            instance.Initialize(hostContext);

            // Merge manifest-declared items with dynamically registered items (deduplicated by ID).
            var actions = MergeById(manifest.Actions, instance.GetActions(), a => a.Id);
            var panels = MergeById(manifest.Panels, instance.GetPanels(), p => p.Id);
            var props = MergeById(manifest.InspectorProperties, instance.GetInspectorProperties(), p => p.Id);

            var loaded = new LoadedPluginInstance(plugin, instance, alc, actions, panels, props);
            _loaded[plugin.PluginId] = loaded;
            return plugin;
        }
        catch (Exception ex)
        {
            if (instance is not null)
            {
                try { instance.Shutdown(); }
                catch (Exception) { /* Ignore cleanup errors. */ }
            }

            if (alc is not null)
            {
                try { alc.Unload(); }
                catch (Exception) { /* Ignore ALC unload errors. */ }
            }

            _runtimeErrors[plugin.PluginId] = ex.Message;
            return plugin with
            {
                TrustState = PluginTrustState.LoadError,
                RuntimeError = ex.Message
            };
        }
    }

    private static Type? ResolvePluginType(Assembly assembly, string? entryTypeName)
    {
        var contractType = typeof(IModularRenderPlugin);
        if (!string.IsNullOrWhiteSpace(entryTypeName))
        {
            var exact = assembly.GetType(entryTypeName.Trim(), throwOnError: false, ignoreCase: false);
            return exact is not null && !exact.IsAbstract && !exact.IsInterface && contractType.IsAssignableFrom(exact)
                ? exact
                : null;
        }

        return assembly.GetExportedTypes()
            .FirstOrDefault(t => !t.IsAbstract && !t.IsInterface && contractType.IsAssignableFrom(t));
    }

    private static IReadOnlyList<T> MergeById<T>(
        IReadOnlyList<T> manifestItems,
        IReadOnlyList<T>? dynamicItems,
        Func<T, string> idSelector)
    {
        var result = new List<T>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        if (dynamicItems is not null)
        {
            foreach (var item in dynamicItems)
            {
                var id = idSelector(item);
                if (!string.IsNullOrWhiteSpace(id) && seen.Add(id))
                    result.Add(item);
            }
        }

        foreach (var item in manifestItems)
        {
            var id = idSelector(item);
            if (!string.IsNullOrWhiteSpace(id) && seen.Add(id))
                result.Add(item);
        }

        return result;
    }

    private static void ShutdownAndUnload(LoadedPluginInstance loaded)
    {
        try
        {
            loaded.Instance.Shutdown();
        }
        catch (Exception)
        {
            // Isolate plugin shutdown faults.
        }

        if (loaded.LoadContext is not null)
        {
            try
            {
                loaded.LoadContext.Unload();
            }
            catch (Exception)
            {
                // Ignore collectible ALC unload errors.
            }
        }
    }
}
