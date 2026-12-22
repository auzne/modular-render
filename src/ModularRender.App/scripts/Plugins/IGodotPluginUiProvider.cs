using Godot;
using ModularRender.Core.Plugins;

namespace ModularRender.App.Plugins;

/// <summary>
/// Optional interface that advanced C# plugins referencing <c>GodotSharp</c> and <c>ModularRender.App</c>
/// can implement alongside <see cref="IModularRenderPlugin"/> to construct custom native Godot <see cref="Control"/>
/// trees for their dock panels or floating tool windows.
/// When not implemented (or returning <c>null</c>), Modular Render automatically renders the plugin's
/// engine-agnostic declarative <see cref="PluginPanelViewModel"/> widgets using the active workspace theme.
/// </summary>
public interface IGodotPluginUiProvider
{
    Control? CreateGodotPanelControl(string panelId, PluginPanelContext context);
}
