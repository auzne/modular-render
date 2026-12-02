using Godot;
using ModularRender.Core.Animations;

namespace ModularRender.App;

public partial class MainWorkspace : Control
{
    public override void _Ready()
    {
        GD.Print($"Modular Render initialized (ModularAnimation schema v{ModularAnimation.CurrentSchemaVersion}).");
    }
}
