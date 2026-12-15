using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ModularRender.Core.Animations;
using ModularRender.Core.Compiler;
using ModularRender.Core.Graph;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class AnimationInheritanceTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ModularRender.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate ModularRender.sln.");
    }

    [Fact]
    public void StarterPack_HandHoldWalk_InheritsFromWalkCasualAndResolvesCleanly()
    {
        var starterDir = Path.Combine(FindRepoRoot(), "assets", "builtin-packs", "starter-humanoid");
        var load = AnimationPackLoader.LoadFromDirectory(starterDir, verifyReferencedFiles: true);

        Assert.True(load.IsSuccess, string.Join("; ", load.Errors));
        Assert.NotNull(load.Manifest);

        var lib = new AnimationLibrary();
        lib.RegisterPack(load.Manifest);

        Assert.Empty(lib.InheritanceIssues);

        var walk = lib.GetAnimation("builtin_starter/locomotion:walk_casual");
        var handHold = lib.GetAnimation("builtin_starter/locomotion:hand_hold_walk");

        Assert.True(handHold.HasBaseAnimation);
        Assert.Equal("locomotion:walk_casual", handHold.InheritsFrom);
        Assert.Equal(["builtin_starter/locomotion:walk_casual"], handHold.ResolvedInheritanceChain);

        // Inherited clips, motion metadata, stances, and parameters from walk_casual:
        Assert.Equal(walk.Main!.File, handHold.Main!.File);
        Assert.Equal(walk.Main.Clip, handHold.Main.Clip);
        Assert.Equal(walk.Enter!.File, handHold.Enter!.File);
        Assert.Equal(walk.Exit!.File, handHold.Exit!.File);
        Assert.Equal(walk.Loop, handHold.Loop);
        Assert.Equal(walk.MotionMode, handHold.MotionMode);
        Assert.Equal(walk.RootVelocityMetersPerSecond, handHold.RootVelocityMetersPerSecond);
        Assert.Equal(walk.EntryStance, handHold.EntryStance);
        Assert.Equal(walk.EffectiveExitStance, handHold.EffectiveExitStance);
        Assert.Equal(walk.Parameters.Count, handHold.Parameters.Count);

        // Merged tags + child's own participants:
        Assert.Contains("casual", handHold.Tags);
        Assert.Contains("locomotion", handHold.Tags);
        Assert.Contains("sync", handHold.Tags);
        Assert.Contains("multi_character", handHold.Tags);
        Assert.True(handHold.IsMultiCharacterSync);

        // Compiles and bridges cleanly via inherited parent_groups/stances.
        var graph = new SceneFlowGraph("g_hand_hold");
        graph.AddNode(new SceneFlowNode { NodeId = "n0", AnimationId = "builtin_starter/idle:stand_relaxed" });
        graph.AddNode(new SceneFlowNode { NodeId = "n1", AnimationId = handHold.Id });
        graph.AddLink(new SceneFlowLink { LinkId = "l0", FromNodeId = "n0", ToNodeId = "n1" });
        graph.SetEntryNode("n0");

        var compiled = SceneGraphCompiler.Compile(graph, lib);
        Assert.False(compiled.HasErrors, string.Join("; ", compiled.Diagnostics.Select(d => d.Message)));
        Assert.Contains(compiled.Segments, s => s.AnimationId == handHold.Id && s.Role == ClipRole.Enter);
        Assert.Contains(compiled.Segments, s => s.AnimationId == handHold.Id && s.Role == ClipRole.Main);
    }

    [Fact]
    public void JsonInheritance_PreservesOmittedVsExplicitOverridesAndMergesParameters()
    {
        const string manifestJson = """
        {
          "schema_version": 1,
          "pack_id": "test_inh",
          "name": "Inheritance Test Pack",
          "version": "1.0.0",
          "animations": [
            {
              "schema_version": 1,
              "group_id": "emote",
              "animation_id": "base_gesture",
              "display_name": "Base Gesture",
              "loop": false,
              "motion_mode": "in_place",
              "affected_body_parts": ["upper_body"],
              "main": { "file": "clips/base.glb", "clip": "Base", "duration_seconds": 1.6 },
              "enter": { "file": "clips/base_in.glb", "clip": "BaseIn", "duration_seconds": 0.3 },
              "neutral_points": [0.25, 0.75],
              "default_blend_seconds": 0.32,
              "parent_groups": ["idle", "locomotion"],
              "entry_stance": "standing",
              "exit_stance": "standing",
              "compatible_body_types": ["humanoid"],
              "tags": ["base", "emote"],
              "parameters": [
                { "name": "pose_intensity", "type": "float", "min": 0.5, "max": 1.5, "default_float": 1.0 },
                { "name": "head_turn", "type": "float", "min": -20.0, "max": 20.0, "default_float": 0.0 }
              ]
            },
            {
              "schema_version": 1,
              "group_id": "emote",
              "animation_id": "child_inherits_all",
              "display_name": "Child Inherits All",
              "inherits_from": "emote:base_gesture",
              "tags": ["child", "EMOTE"],
              "parameters": [
                { "name": "pose_intensity", "type": "float", "min": 0.2, "max": 2.0, "default_float": 1.3 },
                { "name": "extra_flag", "type": "bool", "default_bool": true }
              ]
            },
            {
              "schema_version": 1,
              "group_id": "emote",
              "animation_id": "child_overrides_values",
              "display_name": "Child Overrides Values",
              "inherits_from": "emote:base_gesture",
              "loop": true,
              "motion_mode": "root_motion",
              "root_velocity_mps": 1.2,
              "affected_body_parts": ["full_body"],
              "neutral_points": [0.0],
              "default_blend_seconds": 0.08,
              "parent_groups": ["chair_sit"],
              "entry_stance": "sitting",
              "compatible_body_types": ["robot"]
            }
          ]
        }
        """;

        var load = AnimationPackLoader.LoadManifestFromJson(manifestJson);
        Assert.True(load.IsSuccess, string.Join("; ", load.Errors));

        // Verify omitted fields stay omitted when re-serializing the raw derived animation.
        var rawChild = load.Manifest!.Animations[1];
        Assert.False(rawChild.HasExplicitLoop);
        Assert.False(rawChild.HasExplicitMotionMode);
        Assert.False(rawChild.HasExplicitDefaultBlendSeconds);
        Assert.False(rawChild.HasExplicitAffectedBodyParts);
        Assert.False(rawChild.HasExplicitNeutralPoints);
        Assert.False(rawChild.HasExplicitParentGroups);
        Assert.False(rawChild.HasExplicitCompatibleBodyTypes);

        var reserializedChild = JsonSerializer.Serialize(rawChild);
        Assert.DoesNotContain("\"loop\"", reserializedChild);
        Assert.DoesNotContain("\"motion_mode\"", reserializedChild);
        Assert.DoesNotContain("\"default_blend_seconds\"", reserializedChild);
        Assert.DoesNotContain("\"affected_body_parts\"", reserializedChild);
        Assert.DoesNotContain("\"neutral_points\"", reserializedChild);
        Assert.DoesNotContain("\"parent_groups\"", reserializedChild);

        var lib = new AnimationLibrary();
        lib.RegisterPack(load.Manifest);
        Assert.Empty(lib.InheritanceIssues);

        // Child 1 inherits non-default values (loop=false, in_place, upper_body, 0.32s blend, [0.25, 0.75]):
        var c1 = lib.GetAnimation("test_inh/emote:child_inherits_all");
        Assert.False(c1.Loop);
        Assert.Equal(MotionMode.InPlace, c1.MotionMode);
        Assert.Equal(BodyPartMask.UpperBody, c1.AffectedBodyParts);
        Assert.Equal([0.25f, 0.75f], c1.NeutralPoints);
        Assert.Equal(0.32f, c1.DefaultBlendSeconds, 3);
        Assert.Equal(["idle", "locomotion"], c1.ParentGroups);
        Assert.Equal("standing", c1.EntryStance);
        Assert.Equal("standing", c1.EffectiveExitStance);
        Assert.Equal(["humanoid"], c1.CompatibleBodyTypes);
        Assert.Equal("clips/base.glb", c1.Main!.File);
        Assert.Equal("clips/base_in.glb", c1.Enter!.File);
        Assert.Equal(["base", "emote", "child"], c1.Tags); // case-insensitive dedup preserves parent order

        // Merged parameters: pose_intensity overridden, head_turn inherited, extra_flag added.
        Assert.Equal(3, c1.Parameters.Count);
        Assert.Equal("pose_intensity", c1.Parameters[0].Name);
        Assert.Equal(1.3f, c1.Parameters[0].DefaultFloat);
        Assert.Equal("head_turn", c1.Parameters[1].Name);
        Assert.Equal("extra_flag", c1.Parameters[2].Name);
        Assert.True(c1.Parameters[2].DefaultBool);

        // Child 2 explicitly overrides value-typed fields & entry stance (exit stance tracks new entry stance).
        var c2 = lib.GetAnimation("test_inh/emote:child_overrides_values");
        Assert.True(c2.Loop);
        Assert.Equal(MotionMode.RootMotion, c2.MotionMode);
        Assert.Equal(1.2f, c2.RootVelocityMetersPerSecond);
        Assert.Equal(BodyPartMask.FullBody, c2.AffectedBodyParts);
        Assert.Equal([0.0f], c2.NeutralPoints);
        Assert.Equal(0.08f, c2.DefaultBlendSeconds, 3);
        Assert.Equal(["chair_sit"], c2.ParentGroups);
        Assert.Equal("sitting", c2.EntryStance);
        Assert.Equal("sitting", c2.EffectiveExitStance);
        Assert.Equal(["robot"], c2.CompatibleBodyTypes);
    }

    [Fact]
    public void CrossPackMultiLevelInheritance_SupportsLoadOrderIndependenceAndClipOverrides()
    {
        var basePack = new AnimationPackManifest
        {
            PackId = "pack_base",
            Name = "Base Pack",
            Animations =
            [
                new ModularAnimation
                {
                    GroupId = "locomotion",
                    AnimationId = "walk",
                    DisplayName = "Base Walk",
                    Loop = true,
                    MotionMode = MotionMode.RootMotion,
                    RootVelocityMetersPerSecond = 1.2f,
                    Main = new AnimationClipRef("clips/walk.glb", "Walk", 1.2f),
                    Enter = new AnimationClipRef("clips/walk_start.glb", "WalkStart", 0.4f),
                    Exit = new AnimationClipRef("clips/walk_stop.glb", "WalkStop", 0.4f),
                    NeutralPoints = [0.0f, 0.5f],
                    ParentGroups = ["idle"],
                    EntryStance = "standing",
                    ExitStance = "standing",
                    Tags = ["locomotion"]
                }
            ]
        };

        var midPack = new AnimationPackManifest
        {
            PackId = "pack_mid",
            Name = "Mid Pack",
            Animations =
            [
                new ModularAnimation
                {
                    GroupId = "locomotion",
                    AnimationId = "walk_wave",
                    DisplayName = "Walk & Wave",
                    InheritsFrom = "pack_base/locomotion:walk",
                    Tags = ["friendly"],
                    ClipOverrides =
                    [
                        new AnimationClipOverride
                        {
                            AffectedBodyParts = BodyPartMask.RightArm | BodyPartMask.RightHand,
                            Clip = new AnimationClipRef("clips/wave.glb", "Wave", 0.8f),
                            Loop = true,
                            ApplyToTransitions = false,
                            Speed = 1.5f
                        }
                    ]
                }
            ]
        };

        var topPack = new AnimationPackManifest
        {
            PackId = "pack_top",
            Name = "Top Pack",
            Animations =
            [
                new ModularAnimation
                {
                    GroupId = "locomotion",
                    AnimationId = "walk_wave_nod",
                    DisplayName = "Walk, Wave & Nod",
                    InheritsFrom = "pack_mid/locomotion:walk_wave",
                    ClipOverrides =
                    [
                        new AnimationClipOverride
                        {
                            AffectedBodyParts = BodyPartMask.Head,
                            Clip = new AnimationClipRef("clips/nod.glb", "Nod", 0.6f),
                            Loop = false,
                            ApplyToTransitions = true,
                            Speed = 1.0f
                        }
                    ]
                }
            ]
        };

        // Load in reverse order (top -> mid -> base) to verify load-order independence!
        var lib = new AnimationLibrary();
        lib.RegisterPack(topPack);
        lib.RegisterPack(midPack);

        Assert.Equal(2, lib.InheritanceIssues.Count);
        Assert.True(lib.TryGetInheritanceIssue("pack_mid/locomotion:walk_wave", out var missingBaseIssue));
        Assert.Equal(AnimationInheritanceIssueKind.MissingBase, missingBaseIssue!.Kind);

        // Compiling before base pack is loaded reports clean MISSING_INHERITANCE_BASE error.
        var gBroken = new SceneFlowGraph("g_broken");
        gBroken.AddNode(new SceneFlowNode { NodeId = "n0", AnimationId = "pack_top/locomotion:walk_wave_nod" });
        gBroken.SetEntryNode("n0");
        var brokenCompiled = SceneGraphCompiler.Compile(gBroken, lib);
        Assert.True(brokenCompiled.HasErrors);
        Assert.Contains(brokenCompiled.Diagnostics, d => d.Code == "MISSING_INHERITANCE_BASE");

        // Now register basePack -> everything resolves automatically!
        lib.RegisterPack(basePack);
        Assert.Empty(lib.InheritanceIssues);

        var resolvedTop = lib.GetAnimation("pack_top/locomotion:walk_wave_nod");
        Assert.Equal(["pack_mid/locomotion:walk_wave", "pack_base/locomotion:walk"], resolvedTop.ResolvedInheritanceChain);
        Assert.Equal("pack_base", resolvedTop.Main!.SourcePackId);
        Assert.Equal("pack_base", resolvedTop.Enter!.SourcePackId);
        Assert.Equal(2, resolvedTop.ClipOverrides.Count);
        Assert.Equal("pack_mid", resolvedTop.ClipOverrides[0].Clip.SourcePackId);
        Assert.Equal("pack_top", resolvedTop.ClipOverrides[1].Clip.SourcePackId);

        // Compile with Mirror=true and initial enter/final exit to verify override mirroring, pack attribution & transitions!
        var gTop = new SceneFlowGraph("g_top");
        gTop.AddNode(new SceneFlowNode
        {
            NodeId = "n0",
            AnimationId = resolvedTop.Id,
            Parameters = new NodeParameters { Mirror = true, LoopCount = 2 }
        });
        gTop.SetEntryNode("n0");

        var compiled = SceneGraphCompiler.Compile(
            gTop,
            lib,
            options: new CompileOptions { PlayInitialEnterClip = true, PlayFinalExitClip = true });

        Assert.False(compiled.HasErrors, string.Join("; ", compiled.Diagnostics.Select(d => d.Message)));
        Assert.Equal(3, compiled.Segments.Count); // Enter, Main, Exit

        var enterSeg = compiled.Segments[0];
        var mainSeg = compiled.Segments[1];
        var exitSeg = compiled.Segments[2];

        // Segment base clips point to pack_base!
        Assert.Equal("pack_base", enterSeg.PackId);
        Assert.Equal("pack_base", mainSeg.PackId);
        Assert.Equal("pack_base", exitSeg.PackId);

        // Enter/Exit only get overrides with ApplyToTransitions=true (Head override from pack_top).
        Assert.Single(enterSeg.ClipOverrides);
        Assert.Equal("pack_top", enterSeg.ClipOverrides[0].PackId);
        Assert.Equal(BodyPartMask.Head, enterSeg.ClipOverrides[0].AffectedBodyParts);
        Assert.Single(exitSeg.ClipOverrides);

        // Main gets both overrides; RightArm|RightHand was mirrored to LeftArm|LeftHand!
        Assert.Equal(2, mainSeg.ClipOverrides.Count);
        Assert.Equal("pack_mid", mainSeg.ClipOverrides[0].PackId);
        Assert.Equal(BodyPartMask.LeftArm | BodyPartMask.LeftHand, mainSeg.ClipOverrides[0].AffectedBodyParts);
        Assert.Equal("pack_top", mainSeg.ClipOverrides[1].PackId);
        Assert.Equal(BodyPartMask.Head, mainSeg.ClipOverrides[1].AffectedBodyParts);

        // Verify deterministic override clip timing (looping vs clamping).
        var waveOv = mainSeg.ClipOverrides[0];
        Assert.Equal(0.4f, waveOv.EvaluateClipTime(mainSeg.StartTime, 1.0f, mainSeg.StartTime + 0.8f), 3); // 0.8 * 1.5 = 1.2 % 0.8 = 0.4
        var nodOv = mainSeg.ClipOverrides[1];
        Assert.Equal(0.6f, nodOv.EvaluateClipTime(mainSeg.StartTime, 1.0f, mainSeg.StartTime + 2.0f), 3); // clamped at 0.6s

        // Unregistering basePack immediately flags derived animations again.
        Assert.True(lib.UnregisterPack("pack_base"));
        Assert.Equal(2, lib.InheritanceIssues.Count);
    }

    [Fact]
    public void ValidationAndCycleGuards_RejectSelfIntraPackAndCrossPackCycles()
    {
        // 1. Self-inheritance & invalid reference syntax & missing main without base
        var selfAnim = new ModularAnimation
        {
            PackId = "p",
            GroupId = "g",
            AnimationId = "a",
            InheritsFrom = "g:a"
        };
        Assert.Contains(selfAnim.Validate(), e => e.Contains("cannot reference the animation itself"));

        var badRefAnim = new ModularAnimation
        {
            PackId = "p",
            GroupId = "g",
            AnimationId = "b",
            InheritsFrom = "not_a_valid_ref"
        };
        Assert.Contains(badRefAnim.Validate(), e => e.Contains("inherits_from"));

        var noMainStandalone = new ModularAnimation
        {
            PackId = "p",
            GroupId = "g",
            AnimationId = "c"
        };
        Assert.Contains(noMainStandalone.Validate(), e => e.Contains("main clip"));

        var badOverride = new ModularAnimation
        {
            PackId = "p",
            GroupId = "g",
            AnimationId = "d",
            Main = new AnimationClipRef("clips/d.glb", "D", 1.0f),
            ClipOverrides =
            [
                new AnimationClipOverride
                {
                    AffectedBodyParts = BodyPartMask.None,
                    Clip = new AnimationClipRef("", ""),
                    Speed = 0f
                }
            ]
        };
        var ovErrors = badOverride.Validate();
        Assert.Contains(ovErrors, e => e.Contains("affected_body_parts"));
        Assert.Contains(ovErrors, e => e.Contains("clip must specify"));
        Assert.Contains(ovErrors, e => e.Contains("speed"));

        // 2. Intra-pack 2-node cycle & missing local base rejected by manifest.Validate()
        var cyclicManifest = new AnimationPackManifest
        {
            PackId = "cyc",
            Name = "Cyclic Pack",
            Animations =
            [
                new ModularAnimation { GroupId = "g", AnimationId = "a", InheritsFrom = "g:b" },
                new ModularAnimation { GroupId = "g", AnimationId = "b", InheritsFrom = "g:a" },
                new ModularAnimation { GroupId = "g", AnimationId = "orphan", InheritsFrom = "g:missing" }
            ]
        };
        var manifestErrors = cyclicManifest.Validate();
        Assert.Contains(manifestErrors, e => e.Contains("cycle detected"));
        Assert.Contains(manifestErrors, e => e.Contains("does not exist in pack"));

        // 3. Cross-pack cycle guarded safely by AnimationLibrary, CompatibilityGraph, and SceneGraphCompiler
        var packA = new AnimationPackManifest
        {
            PackId = "pack_a",
            Name = "Pack A",
            Animations = [new ModularAnimation { GroupId = "g", AnimationId = "a", InheritsFrom = "pack_b/g:b" }]
        };
        var packB = new AnimationPackManifest
        {
            PackId = "pack_b",
            Name = "Pack B",
            Animations = [new ModularAnimation { GroupId = "g", AnimationId = "b", InheritsFrom = "pack_a/g:a" }]
        };

        var lib = new AnimationLibrary();
        lib.RegisterPack(packA);
        lib.RegisterPack(packB);

        Assert.True(lib.TryGetInheritanceIssue("pack_a/g:a", out var issueA));
        Assert.Equal(AnimationInheritanceIssueKind.CycleDetected, issueA!.Kind);
        Assert.Equal("INHERITANCE_CYCLE", issueA.Code);

        // CompatibilityGraph excludes cyclic entries safely without hanging or throwing.
        var compat = CompatibilityGraph.Build(lib);
        Assert.Empty(compat.Animations);

        // SceneGraphCompiler emits INHERITANCE_CYCLE error on referencing node.
        var graph = new SceneFlowGraph("g_cyc");
        graph.AddNode(new SceneFlowNode { NodeId = "n0", AnimationId = "pack_a/g:a" });
        graph.SetEntryNode("n0");
        var compiled = SceneGraphCompiler.Compile(graph, lib);
        Assert.True(compiled.HasErrors);
        Assert.Contains(compiled.Diagnostics, d => d.Code == "INHERITANCE_CYCLE");
    }

    [Fact]
    public void CompatibilityGraph_And_ProjectPackaging_HandleCrossPackInheritance()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mr_inh_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var baseDir = Path.Combine(tempDir, "pack_base");
            var childDir = Path.Combine(tempDir, "pack_child");
            Directory.CreateDirectory(Path.Combine(baseDir, "clips"));
            Directory.CreateDirectory(Path.Combine(childDir, "clips"));
            File.WriteAllBytes(Path.Combine(baseDir, "clips", "stand.glb"), [1, 2, 3]);
            File.WriteAllBytes(Path.Combine(baseDir, "clips", "walk.glb"), [4, 5, 6]);
            File.WriteAllBytes(Path.Combine(childDir, "clips", "carry.glb"), [7, 8, 9]);

            var baseManifest = new AnimationPackManifest
            {
                PackId = "pack_base",
                Name = "Base Pack",
                Animations =
                [
                    new ModularAnimation
                    {
                        GroupId = "idle",
                        AnimationId = "stand",
                        Main = new AnimationClipRef("clips/stand.glb", "Stand", 1.0f),
                        EntryStance = "standing",
                        ExitStance = "standing"
                    },
                    new ModularAnimation
                    {
                        GroupId = "locomotion",
                        AnimationId = "walk",
                        Main = new AnimationClipRef("clips/walk.glb", "Walk", 1.2f),
                        ParentGroups = ["idle"],
                        EntryStance = "standing",
                        ExitStance = "standing"
                    }
                ]
            };

            var childManifest = new AnimationPackManifest
            {
                PackId = "pack_child",
                Name = "Child Pack",
                Animations =
                [
                    new ModularAnimation
                    {
                        GroupId = "locomotion",
                        AnimationId = "carry_walk",
                        DisplayName = "Carry Walk",
                        InheritsFrom = "pack_base/locomotion:walk",
                        ClipOverrides =
                        [
                            new AnimationClipOverride
                            {
                                AffectedBodyParts = BodyPartMask.ArmsAndHands,
                                Clip = new AnimationClipRef("clips/carry.glb", "Carry", 1.2f)
                            }
                        ]
                    }
                ]
            };

            var lib = new AnimationLibrary();
            lib.RegisterPack(baseManifest);
            lib.RegisterPack(childManifest);

            var resolver = new MultiPackAssetResolver();
            resolver.RegisterDirectoryPack("pack_base", baseDir);
            resolver.RegisterDirectoryPack("pack_child", childDir);

            // CompatibilityGraph connects idle:stand -> pack_child/locomotion:carry_walk via inherited ParentGroups & EntryStance.
            var compat = CompatibilityGraph.Build(lib);
            Assert.True(compat.TryGetDirectEdge("pack_base/idle:stand", "pack_child/locomotion:carry_walk", out var edge));
            Assert.NotNull(edge);
            Assert.Equal(CompatibilityReason.ParentGroupAndStanceMatch, edge!.Reason);

            // ProjectFileInventory and ProjectPackager include BOTH pack_child and ancestor pack_base!
            var project = new SceneProject("p_inh", "Inherited Project");
            var g = new SceneFlowGraph("g0");
            g.AddNode(new SceneFlowNode { NodeId = "n0", AnimationId = "pack_child/locomotion:carry_walk" });
            g.SetEntryNode("n0");
            project.AddCharacterTrack(new CharacterTrack { TrackId = "c0", DisplayName = "Actor", GraphId = "g0" }, g);

            var inventory = ProjectFileInventory.Collect(project, lib, resolver);
            Assert.Contains(inventory.Entries, e => e.Category == ProjectFileCategory.Packs && e.PackId == "pack_base");
            Assert.Contains(inventory.Entries, e => e.Category == ProjectFileCategory.Packs && e.PackId == "pack_child");
            Assert.Contains(inventory.Entries, e => e.Category == ProjectFileCategory.AnimationClips && e.AbsolutePath.EndsWith("walk.glb", StringComparison.Ordinal));
            Assert.Contains(inventory.Entries, e => e.Category == ProjectFileCategory.AnimationClips && e.AbsolutePath.EndsWith("carry.glb", StringComparison.Ordinal));

            // Saving .mrender bundles BOTH pack_child and ancestor pack_base so opening into a fresh library resolves inheritance cleanly!
            var mrenderPath = Path.Combine(tempDir, "inherited_scene.mrender");
            ProjectPackager.SaveToArchive(
                project,
                mrenderPath,
                lib,
                resolver,
                new ProjectSaveOptions { BundleMode = ProjectBundleMode.SelfContainedBundleAll });

            var freshLib = new AnimationLibrary();
            var freshResolver = new MultiPackAssetResolver(Path.Combine(tempDir, "cache"));
            var loadedProj = ProjectPackager.LoadFromArchive(mrenderPath, freshLib, freshResolver);
            Assert.True(loadedProj.IsSuccess, string.Join("; ", loadedProj.Errors));
            Assert.Empty(freshLib.InheritanceIssues);
            Assert.True(freshLib.TryGetAnimation("pack_child/locomotion:carry_walk", out var reloadedCarry));
            Assert.Equal("pack_base", reloadedCarry!.Main!.SourcePackId);
            Assert.Single(reloadedCarry.ClipOverrides);

            // Exporting single derived animation (.mranim) produces a valid self-contained archive with both base & override clips!
            var mranimPath = Path.Combine(tempDir, "carry_walk.mranim");
            var missing = AnimationPackLoader.ExportSingleAnimation(lib.GetAnimation("pack_child/locomotion:carry_walk"), resolver, mranimPath);
            Assert.Empty(missing);

            var reloaded = AnimationPackLoader.LoadFromArchive(mranimPath, verifyReferencedFiles: true);
            Assert.True(reloaded.IsSuccess, string.Join("; ", reloaded.Errors));
            Assert.Empty(reloaded.Warnings);
            Assert.Single(reloaded.NormalizedAnimations);
            Assert.Equal("clips/walk.glb", reloaded.NormalizedAnimations[0].Main!.File);
            Assert.Single(reloaded.NormalizedAnimations[0].ClipOverrides);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
