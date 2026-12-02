using System.Text.Json;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class ModularAnimationTests
{
    private sealed class StubClipMetadataProvider(float fallbackDuration) : IClipMetadataProvider
    {
        public bool TryGetDurationSeconds(AnimationClipRef clipRef, out float durationSeconds)
        {
            durationSeconds = fallbackDuration;
            return true;
        }
    }

    [Fact]
    public void Id_SupportsLocalAndPackQualifiedFormats()
    {
        var local = new ModularAnimation
        {
            GroupId = "locomotion",
            AnimationId = "walk_casual",
            Main = new AnimationClipRef("clips/walk_casual.glb", "WalkCasual")
        };

        var packed = local with { PackId = "builtin" };

        Assert.Equal("locomotion:walk_casual", local.LocalId);
        Assert.Equal("locomotion:walk_casual", local.Id);
        Assert.Equal("locomotion:walk_casual", packed.LocalId);
        Assert.Equal("builtin/locomotion:walk_casual", packed.Id);
        Assert.Equal("walk_casual", local.EffectiveDisplayName);
        Assert.Empty(packed.Validate());
    }

    [Fact]
    public void ExitBehavior_ReversesEnterWhenExitIsMissing()
    {
        var anim = new ModularAnimation
        {
            PackId = "builtin",
            GroupId = "chair_sit",
            AnimationId = "sit_idle",
            DisplayName = "Sit (Idle)",
            Main = new AnimationClipRef("clips/sit_idle.glb", "SitIdle", 2.0f),
            Enter = new AnimationClipRef("clips/sit_down.glb", "SitDown", 0.8f),
            EntryStance = "standing"
        };

        Assert.True(anim.UsesReversedEnterForExit);
        Assert.Equal("standing", anim.EffectiveExitStance);
        Assert.Equal("Sit (Idle)", anim.EffectiveDisplayName);
        Assert.Empty(anim.Validate());
    }

    [Fact]
    public void JsonRoundTrip_PreservesSchemaFields()
    {
        var original = new ModularAnimation
        {
            PackId = "builtin",
            GroupId = "locomotion",
            AnimationId = "walk_casual",
            DisplayName = "Casual Walk",
            Loop = true,
            MotionMode = MotionMode.RootMotion,
            Main = new AnimationClipRef("clips/walk_casual.glb", "WalkCasual", 1.2f),
            Enter = new AnimationClipRef("clips/walk_start.glb", "WalkStart", 0.4f),
            Exit = new AnimationClipRef("clips/walk_stop.glb", "WalkStop", 0.45f),
            NeutralPoints = [0.0f, 0.5f],
            DefaultBlendSeconds = 0.15f,
            ParentGroups = ["idle", "turn"],
            EntryStance = "standing",
            ExitStance = "standing",
            Tags = ["casual", "everyday"]
        };

        var json = JsonSerializer.Serialize(original);
        var restored = JsonSerializer.Deserialize<ModularAnimation>(json);

        Assert.NotNull(restored);
        Assert.Equal(original.PackId, restored.PackId);
        Assert.Equal(original.Id, restored.Id);
        Assert.Equal(original.DisplayName, restored.DisplayName);
        Assert.Equal(original.MotionMode, restored.MotionMode);
        Assert.Equal(original.NeutralPoints, restored.NeutralPoints);
        Assert.Equal(original.ParentGroups, restored.ParentGroups);
        Assert.Equal(original.Tags, restored.Tags);
        Assert.Equal(original.Main, restored.Main);
        Assert.Equal(original.Enter, restored.Enter);
        Assert.Equal(original.Exit, restored.Exit);
    }

    [Fact]
    public void Validate_RejectsInvalidIdentifiersBlendAndNeutralPoints()
    {
        var invalid = new ModularAnimation
        {
            PackId = "bad/pack",
            GroupId = "bad:group",
            AnimationId = "walk/1",
            Main = new AnimationClipRef("clips/walk.glb", "Walk", -1.0f),
            NeutralPoints = [-0.1f, 0.5f, 0.5f, 1.2f],
            DefaultBlendSeconds = -0.5f
        };

        var errors = invalid.Validate();

        Assert.Contains(errors, e => e.Contains("pack_id"));
        Assert.Contains(errors, e => e.Contains("group_id"));
        Assert.Contains(errors, e => e.Contains("animation_id"));
        Assert.Contains(errors, e => e.Contains("duration_seconds"));
        Assert.Contains(errors, e => e.Contains("default_blend_seconds"));
        Assert.Contains(errors, e => e.Contains("out-of-range"));
        Assert.Contains(errors, e => e.Contains("duplicate"));
    }

    [Fact]
    public void Validate_RejectsEmptyNeutralPointsAndInvalidClipRefs()
    {
        var invalid = new ModularAnimation
        {
            GroupId = "locomotion",
            AnimationId = "walk",
            Main = new AnimationClipRef("", "Walk"),
            Enter = new AnimationClipRef("clips/start.glb", ""),
            NeutralPoints = []
        };

        var errors = invalid.Validate();

        Assert.Contains(errors, e => e.Contains("main clip"));
        Assert.Contains(errors, e => e.Contains("enter clip"));
        Assert.Contains(errors, e => e.Contains("neutral_points"));
    }

    [Fact]
    public void ClipMetadataProvider_UsesCachedDurationFirstAndFallsBackToProvider()
    {
        var provider = new StubClipMetadataProvider(fallbackDuration: 2.5f);
        var cachedClip = new AnimationClipRef("clips/walk.glb", "Walk", DurationSeconds: 1.2f);
        var uncachedClip = new AnimationClipRef("clips/run.glb", "Run");

        Assert.True(provider.TryResolveDurationSeconds(cachedClip, out var cachedDuration));
        Assert.Equal(1.2f, cachedDuration);

        Assert.True(provider.TryResolveDurationSeconds(uncachedClip, out var resolvedDuration));
        Assert.Equal(2.5f, resolvedDuration);

        IClipMetadataProvider? noProvider = null;
        Assert.False(noProvider.TryResolveDurationSeconds(uncachedClip, out _));
    }
}
