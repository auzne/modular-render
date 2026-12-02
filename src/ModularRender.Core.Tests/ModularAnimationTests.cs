using System.Text.Json;
using ModularRender.Core.Animations;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class ModularAnimationTests
{
    [Fact]
    public void Id_CombinesGroupAndAnimationIds()
    {
        var anim = new ModularAnimation
        {
            GroupId = "locomotion",
            AnimationId = "walk_casual",
            Main = new AnimationClipRef("clips/walk_casual.glb", "WalkCasual")
        };

        Assert.Equal("locomotion:walk_casual", anim.Id);
    }

    [Fact]
    public void ExitBehavior_ReversesEnterWhenExitIsMissing()
    {
        var anim = new ModularAnimation
        {
            GroupId = "chair_sit",
            AnimationId = "sit_idle",
            Main = new AnimationClipRef("clips/sit_idle.glb", "SitIdle"),
            Enter = new AnimationClipRef("clips/sit_down.glb", "SitDown"),
            EntryStance = "standing"
        };

        Assert.True(anim.UsesReversedEnterForExit);
        Assert.Equal("standing", anim.EffectiveExitStance);
    }

    [Fact]
    public void JsonRoundTrip_PreservesSchemaFields()
    {
        var original = new ModularAnimation
        {
            GroupId = "locomotion",
            AnimationId = "walk_casual",
            Loop = true,
            MotionMode = MotionMode.RootMotion,
            Main = new AnimationClipRef("clips/walk_casual.glb", "WalkCasual"),
            Enter = new AnimationClipRef("clips/walk_start.glb", "WalkStart"),
            Exit = new AnimationClipRef("clips/walk_stop.glb", "WalkStop"),
            NeutralPoints = [0.0f, 0.5f],
            DefaultBlendSeconds = 0.15f,
            ParentGroups = ["idle", "turn"],
            EntryStance = "standing",
            ExitStance = "standing"
        };

        var json = JsonSerializer.Serialize(original);
        var restored = JsonSerializer.Deserialize<ModularAnimation>(json);

        Assert.NotNull(restored);
        Assert.Equal(original.Id, restored.Id);
        Assert.Equal(original.MotionMode, restored.MotionMode);
        Assert.Equal(original.NeutralPoints, restored.NeutralPoints);
        Assert.Equal(original.ParentGroups, restored.ParentGroups);
        Assert.Equal(original.Main, restored.Main);
        Assert.Equal(original.Enter, restored.Enter);
        Assert.Equal(original.Exit, restored.Exit);
    }
}
