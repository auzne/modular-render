using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularRender.Core.Animations;
using ModularRender.Core.Commands;
using ModularRender.Core.Compiler;
using ModularRender.Core.Graph;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class CustomParametersTests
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

        throw new DirectoryNotFoundException("Could not locate ModularRender.sln above test output directory.");
    }

    private static AnimationLibrary CreateParameterizedLibrary()
    {
        var lib = new AnimationLibrary();
        lib.RegisterAnimation(new ModularAnimation
        {
            PackId = "p",
            GroupId = "locomotion",
            AnimationId = "walk_a",
            Main = new AnimationClipRef("a.glb", "WalkA", 1.0f),
            DefaultBlendSeconds = 0.2f,
            Parameters =
            [
                new AnimationParameterDefinition
                {
                    Name = "pose_intensity",
                    DisplayName = "Pose Intensity",
                    Type = AnimationParameterType.Float,
                    Min = 0.5f,
                    Max = 1.5f,
                    Step = 0.05f,
                    DefaultFloat = 1.0f
                },
                new AnimationParameterDefinition
                {
                    Name = "enthusiastic",
                    Type = AnimationParameterType.Bool,
                    DefaultBool = false
                },
                new AnimationParameterDefinition
                {
                    Name = "posture",
                    Type = AnimationParameterType.Enum,
                    Options = ["relaxed", "neutral", "proud"],
                    DefaultEnum = "relaxed"
                }
            ]
        });

        lib.RegisterAnimation(new ModularAnimation
        {
            PackId = "p",
            GroupId = "locomotion",
            AnimationId = "walk_b",
            Main = new AnimationClipRef("b.glb", "WalkB", 1.0f),
            DefaultBlendSeconds = 0.2f,
            Parameters =
            [
                new AnimationParameterDefinition
                {
                    Name = "pose_intensity",
                    Type = AnimationParameterType.Float,
                    Min = 0.5f,
                    Max = 2.0f,
                    DefaultFloat = 1.0f
                },
                new AnimationParameterDefinition
                {
                    Name = "enthusiastic",
                    Type = AnimationParameterType.Bool,
                    DefaultBool = false
                },
                new AnimationParameterDefinition
                {
                    Name = "posture",
                    Type = AnimationParameterType.Enum,
                    Options = ["relaxed", "neutral", "proud"],
                    DefaultEnum = "neutral"
                }
            ]
        });

        return lib;
    }

    [Fact]
    public void AnimationParameterSchema_ValidatesFloatBoundsEnumOptionsAndDuplicates()
    {
        var invalidAnim = new ModularAnimation
        {
            PackId = "p",
            GroupId = "idle",
            AnimationId = "bad_params",
            Main = new AnimationClipRef("c.glb", "Clip", 1.0f),
            Parameters =
            [
                new AnimationParameterDefinition
                {
                    Name = "energy",
                    Type = AnimationParameterType.Float,
                    Min = 2.0f,
                    Max = 1.0f,
                    Step = -0.1f,
                    DefaultFloat = 3.0f
                },
                new AnimationParameterDefinition
                {
                    Name = "energy", // duplicate name
                    Type = AnimationParameterType.Bool
                },
                new AnimationParameterDefinition
                {
                    Name = "style",
                    Type = AnimationParameterType.Enum,
                    Options = ["calm", "calm"],
                    DefaultEnum = "missing"
                }
            ]
        };

        var errors = invalidAnim.Validate();
        Assert.Contains(errors, e => e.Contains("duplicate parameter name 'energy'", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("float bounds", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("step must be finite and > 0", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("duplicate choice 'calm'", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("default_enum 'missing'", StringComparison.Ordinal));
    }

    [Fact]
    public void Compiler_ResolvesDefaultsAppliesOverridesAndBlendsFloatParametersAcrossCrossfade()
    {
        var lib = CreateParameterizedLibrary();
        var graph = new SceneFlowGraph("param_blend");

        // Node 1 uses default pose_intensity (1.0), enthusiastic=false, posture="relaxed"
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n1",
            AnimationId = "p/locomotion:walk_a"
        });

        // Node 2 overrides pose_intensity=1.8, enthusiastic=true, posture="proud"
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n2",
            AnimationId = "p/locomotion:walk_b",
            Parameters = new NodeParameters
            {
                CustomParameters = new Dictionary<string, ParameterValue>
                {
                    ["pose_intensity"] = ParameterValue.FromFloat(1.8f),
                    ["enthusiastic"] = ParameterValue.FromBool(true),
                    ["posture"] = ParameterValue.FromEnum("proud")
                }
            }
        });

        graph.AddLink(new SceneFlowLink { LinkId = "l1", FromNodeId = "n1", ToNodeId = "n2" });
        graph.SetEntryNode("n1");

        var track = SceneGraphCompiler.Compile(graph, lib);
        Assert.False(track.HasErrors);
        Assert.Single(track.Crossfades); // [0.80, 1.00]

        // Before crossfade (0.4s): defaults on n1
        var s04 = track.Evaluate(0.4f);
        Assert.Equal(1.0f, s04.EvaluateFloatParameter("pose_intensity"), precision: 4);
        Assert.False(s04.EvaluateBoolParameter("enthusiastic"));
        Assert.Equal("relaxed", s04.EvaluateEnumParameter("posture"));

        // Mid-crossfade (0.9s -> alpha = 0.5): float blends smoothly to 1.4!
        var s09 = track.Evaluate(0.9f);
        Assert.Equal(0.5f, s09.BlendWeight, precision: 4);
        Assert.Equal(1.4f, s09.EvaluateFloatParameter("pose_intensity"), precision: 4);
        Assert.True(s09.EvaluateBoolParameter("enthusiastic"));
        Assert.Equal("proud", s09.EvaluateEnumParameter("posture"));

        // After crossfade (1.2s): full n2 overrides
        var s12 = track.Evaluate(1.2f);
        Assert.Equal(1.8f, s12.EvaluateFloatParameter("pose_intensity"), precision: 4);
    }

    [Fact]
    public void Compiler_ReportsErrorsForInvalidCustomValuesAndWarningsForUndeclaredKeys()
    {
        var lib = CreateParameterizedLibrary();
        var graph = new SceneFlowGraph("param_validation");
        graph.AddNode(new SceneFlowNode
        {
            NodeId = "n_warn",
            AnimationId = "p/locomotion:walk_a",
            Parameters = new NodeParameters
            {
                CustomParameters = new Dictionary<string, ParameterValue>
                {
                    ["legacy_removed_param"] = ParameterValue.FromFloat(0.3f)
                }
            }
        });
        graph.SetEntryNode("n_warn");

        var warnTrack = SceneGraphCompiler.Compile(graph, lib);
        Assert.False(warnTrack.HasErrors);
        Assert.Contains(warnTrack.Diagnostics, d => d.Code == "UNKNOWN_CUSTOM_PARAMETER" && d.Severity == DiagnosticSeverity.Warning);

        // Out-of-bounds float and invalid enum option must produce compile errors.
        graph.UpdateNode(graph.Nodes["n_warn"] with
        {
            Parameters = new NodeParameters
            {
                CustomParameters = new Dictionary<string, ParameterValue>
                {
                    ["pose_intensity"] = ParameterValue.FromFloat(9.5f),
                    ["posture"] = ParameterValue.FromEnum("nonexistent")
                }
            }
        });

        var errTrack = SceneGraphCompiler.Compile(graph, lib);
        Assert.True(errTrack.HasErrors);
        Assert.Equal(2, errTrack.Diagnostics.Count(d => d.Code == "INVALID_CUSTOM_PARAMETER" && d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void JsonRoundTripValueEqualityAndLinkCoalescing_PreserveTypedParametersAndTagFilters()
    {
        var p1 = new NodeParameters
        {
            Speed = 1.1f,
            CustomParameters = new Dictionary<string, ParameterValue>
            {
                ["pose_intensity"] = ParameterValue.FromFloat(1.25f),
                ["enthusiastic"] = ParameterValue.FromBool(true),
                ["posture"] = ParameterValue.FromEnum("proud")
            }
        };
        var p2 = new NodeParameters
        {
            Speed = 1.1f,
            CustomParameters = new Dictionary<string, ParameterValue>
            {
                ["posture"] = ParameterValue.FromEnum("proud"),
                ["pose_intensity"] = ParameterValue.FromFloat(1.25f),
                ["enthusiastic"] = ParameterValue.FromBool(true)
            }
        };
        Assert.Equal(p1, p2);
        Assert.Equal(p1.GetHashCode(), p2.GetHashCode());

        var project = new SceneProject("proj_custom", "Custom Params Project");
        var graph = new SceneFlowGraph("g1");
        var history = new CommandHistory();

        history.Execute(new AddNodeCommand(graph, new SceneFlowNode
        {
            NodeId = "n1",
            AnimationId = "p/locomotion:walk_a",
            Parameters = p1
        }));
        history.Execute(new AddNodeCommand(graph, new SceneFlowNode
        {
            NodeId = "n2",
            AnimationId = "p/locomotion:walk_b"
        }));
        history.Execute(new AddLinkCommand(graph, new SceneFlowLink
        {
            LinkId = "l1",
            FromNodeId = "n1",
            ToNodeId = "n2"
        }));

        // Consecutive UpdateLinkCommands on the same link coalesce in CommandHistory!
        var undoBeforeLinkEdits = history.UndoCount;
        history.Execute(new UpdateLinkCommand(graph, graph.Links["l1"] with
        {
            BridgeConfig = new SmartBridgeConfig { Mode = AutoConnectMode.RandomBridge, Seed = 1, RequiredTags = ["casual"] }
        }));
        history.Execute(new UpdateLinkCommand(graph, graph.Links["l1"] with
        {
            BridgeConfig = new SmartBridgeConfig
            {
                Mode = AutoConnectMode.RandomBridge,
                Seed = 7,
                RequiredTags = ["casual"],
                ExcludedTags = ["dramatic"]
            }
        }));
        Assert.Equal(undoBeforeLinkEdits + 1, history.UndoCount);

        project.AddCharacterTrack(new CharacterTrack { TrackId = "c1", DisplayName = "Hero", GraphId = "g1" }, graph);

        var json = project.ToJson();
        Assert.Contains("\"pose_intensity\": 1.25", json, StringComparison.Ordinal);
        Assert.Contains("\"enthusiastic\": true", json, StringComparison.Ordinal);
        Assert.Contains("\"posture\": \"proud\"", json, StringComparison.Ordinal);

        var restored = SceneProject.FromJson(json);
        var restoredNode = restored.GetGraphForTrack("c1").Nodes["n1"];
        Assert.Equal(p1, restoredNode.Parameters);
        Assert.Equal(["casual"], restored.GetGraphForTrack("c1").Links["l1"].BridgeConfig?.RequiredTags);
        Assert.Equal(["dramatic"], restored.GetGraphForTrack("c1").Links["l1"].BridgeConfig?.ExcludedTags);
    }

    [Fact]
    public void StarterHumanoidPack_ExposesValidatedCreatorDefinedParameters()
    {
        var repoRoot = FindRepoRoot();
        var starterDir = Path.Combine(repoRoot, "assets", "builtin-packs", "starter-humanoid");
        var loadResult = AnimationPackLoader.LoadFromDirectory(starterDir, verifyReferencedFiles: true);

        Assert.True(loadResult.IsSuccess, string.Join("; ", loadResult.Errors));
        Assert.NotNull(loadResult.Manifest);

        var library = new AnimationLibrary();
        library.RegisterPack(loadResult.Manifest);

        var stand = library.GetAnimation("builtin_starter/idle:stand_relaxed");
        Assert.Contains(stand.Parameters, p => p.Name == "posture" && p.Type == AnimationParameterType.Enum);
        Assert.Contains(stand.Parameters, p => p.Name == "head_turn" && p.Type == AnimationParameterType.Float);

        var wave = library.GetAnimation("builtin_starter/emote:wave_hello");
        Assert.Contains(wave.Parameters, p => p.Name == "enthusiastic" && p.Type == AnimationParameterType.Bool);
    }
}
