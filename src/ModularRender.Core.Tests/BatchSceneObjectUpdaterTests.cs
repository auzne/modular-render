using System.Collections.Generic;
using ModularRender.Core.Commands;
using ModularRender.Core.Interactions;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class BatchSceneObjectUpdaterTests
{
    private static SceneProject CreateTestProject()
    {
        var project = new SceneProject("batch_test", "Batch Test");
        project.AddCharacterTrack(
            new CharacterTrack
            {
                TrackId = "char_1",
                DisplayName = "Hero",
                GraphId = "g1",
                InitialTransform = new SceneTransform(new SceneVec3(-1f, 0f, 0f), yawDegrees: 15f, scale: 1.0f),
                Visible = true
            },
            new SceneFlowGraph("g1"));
        project.AddCharacterTrack(
            new CharacterTrack
            {
                TrackId = "char_2",
                DisplayName = "Companion",
                GraphId = "g2",
                InitialTransform = new SceneTransform(new SceneVec3(1f, 0f, 0f), yawDegrees: -15f, scale: 1.5f),
                Visible = true
            },
            new SceneFlowGraph("g2"));
        project.AddProp(SceneProp.CreatePreset(
            "prop_1",
            ScenePropKind.Chair,
            new SceneTransform(new SceneVec3(0f, 0.5f, 2f), yawDegrees: 90f, scale: 1.0f)));
        project.AddScenery(new SceneScenery
        {
            SceneryId = "sc_1",
            DisplayName = "Stage",
            AssetPath = "stage.glb",
            Transform = new SceneTransform(new SceneVec3(0f, 0f, 0f), yawDegrees: 0f, scale: 2.0f),
            Visible = true
        });
        project.AddLight(SceneLight.CreatePreset(
            "light_1",
            SceneLightKind.Point,
            new SceneVec3(0f, 2.1f, 1f),
            "Key Point"));
        return project;
    }

    [Fact]
    public void Summarize_ComputesCountsMixedScaleAndAverages()
    {
        var project = CreateTestProject();
        var all = BatchSceneObjectUpdater.GetAllSceneObjects(project);
        var summary = BatchSceneObjectUpdater.Summarize(project, all);

        Assert.Equal(5, summary.TotalCount);
        Assert.Equal(2, summary.CharacterCount);
        Assert.Equal(1, summary.PropCount);
        Assert.Equal(1, summary.SceneryCount);
        Assert.Equal(1, summary.LightCount);
        Assert.Equal(4, summary.ScalableCount);
        Assert.True(summary.IsScaleMixed);
        Assert.Equal(1.375f, summary.AverageScale, 3);
        Assert.True(summary.AllVisible);
        Assert.False(summary.AllHidden);
    }

    [Fact]
    public void SetAndMultiplyScale_UpdateAllScalableObjectsAtomicallyWithUndoRedo()
    {
        var project = CreateTestProject();
        var history = new CommandHistory();
        var selected = BatchSceneObjectUpdater.GetAllSceneObjects(project);

        var setCmd = BatchSceneObjectUpdater.BuildSetUniformScaleCommand(project, selected, 2.0f);
        Assert.NotNull(setCmd);
        history.Execute(setCmd!);

        Assert.Equal(2.0f, project.TryGetCharacterTrack("char_1")!.InitialTransform.Scale, 3);
        Assert.Equal(2.0f, project.TryGetCharacterTrack("char_2")!.InitialTransform.Scale, 3);
        Assert.Equal(2.0f, project.TryGetProp("prop_1")!.Transform.Scale, 3);
        Assert.Equal(2.0f, project.TryGetScenery("sc_1")!.Transform.Scale, 3);
        Assert.Equal(1.0f, project.TryGetLight("light_1")!.Transform.Scale, 3); // Lights stay unscaled

        var multCmd = BatchSceneObjectUpdater.BuildMultiplyScaleCommand(project, selected, 0.5f);
        Assert.NotNull(multCmd);
        history.Execute(multCmd!);

        Assert.Equal(1.0f, project.TryGetCharacterTrack("char_1")!.InitialTransform.Scale, 3);
        Assert.Equal(1.0f, project.TryGetProp("prop_1")!.Transform.Scale, 3);

        // Single Undo reverses the multiply across all objects; second Undo restores original mixed scales
        history.Undo();
        Assert.Equal(2.0f, project.TryGetCharacterTrack("char_2")!.InitialTransform.Scale, 3);
        history.Undo();
        Assert.Equal(1.0f, project.TryGetCharacterTrack("char_1")!.InitialTransform.Scale, 3);
        Assert.Equal(1.5f, project.TryGetCharacterTrack("char_2")!.InitialTransform.Scale, 3);
        Assert.Equal(2.0f, project.TryGetScenery("sc_1")!.Transform.Scale, 3);
    }

    [Fact]
    public void OffsetAlignRotateVisibilityAndDelete_AllWorkAtomicallyWithUndo()
    {
        var project = CreateTestProject();
        var history = new CommandHistory();
        IReadOnlyList<SceneObjectRef> selection =
        [
            new(SceneObjectKind.Character, "char_1"),
            new(SceneObjectKind.Prop, "prop_1"),
            new(SceneObjectKind.Light, "light_1")
        ];

        // Offset position
        var moveCmd = BatchSceneObjectUpdater.BuildTranslateOffsetCommand(project, selection, new SceneVec3(2f, 0.5f, -1f));
        Assert.NotNull(moveCmd);
        history.Execute(moveCmd!);
        Assert.Equal(new SceneVec3(1f, 0.5f, -1f), project.TryGetCharacterTrack("char_1")!.InitialTransform.Position);
        Assert.Equal(new SceneVec3(2f, 1.0f, 1f), project.TryGetProp("prop_1")!.Transform.Position);
        Assert.Equal(new SceneVec3(2f, 2.6f, 0f), project.TryGetLight("light_1")!.Transform.Position);

        // Snap to floor (Y = 0)
        var floorCmd = BatchSceneObjectUpdater.BuildSetPositionAxisCommand(project, selection, y: 0f);
        Assert.NotNull(floorCmd);
        history.Execute(floorCmd!);
        Assert.Equal(0f, project.TryGetProp("prop_1")!.Transform.Position.Y, 3);
        Assert.Equal(0f, project.TryGetLight("light_1")!.Transform.Position.Y, 3);

        // Rotate offset
        var rotCmd = BatchSceneObjectUpdater.BuildRotateOffsetCommand(project, selection, deltaYawDegrees: 45f);
        Assert.NotNull(rotCmd);
        history.Execute(rotCmd!);
        Assert.Equal(60f, project.TryGetCharacterTrack("char_1")!.InitialTransform.YawDegrees, 1);
        Assert.Equal(135f, project.TryGetProp("prop_1")!.Transform.YawDegrees, 1);

        // Hide all (Characters/Props Visible=false, Lights Enabled=false)
        var hideCmd = BatchSceneObjectUpdater.BuildSetVisibilityCommand(project, selection, visible: false);
        Assert.NotNull(hideCmd);
        history.Execute(hideCmd!);
        Assert.False(project.TryGetCharacterTrack("char_1")!.Visible);
        Assert.False(project.TryGetProp("prop_1")!.Visible);
        Assert.False(project.TryGetLight("light_1")!.Enabled);

        // Delete all selected atomically, then Undo restores all 3
        var delCmd = BatchSceneObjectUpdater.BuildDeleteSelectedCommand(project, selection);
        Assert.NotNull(delCmd);
        history.Execute(delCmd!);
        Assert.Null(project.TryGetCharacterTrack("char_1"));
        Assert.Null(project.TryGetProp("prop_1"));
        Assert.Null(project.TryGetLight("light_1"));

        history.Undo();
        Assert.NotNull(project.TryGetCharacterTrack("char_1"));
        Assert.NotNull(project.TryGetProp("prop_1"));
        Assert.NotNull(project.TryGetLight("light_1"));
    }
}
