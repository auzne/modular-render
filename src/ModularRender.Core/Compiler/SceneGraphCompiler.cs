using System;
using System.Collections.Generic;
using System.Linq;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Animations;
using ModularRender.Core.Graph;
using ModularRender.Core.Packs;
using ModularRender.Core.SceneGraph;

namespace ModularRender.Core.Compiler;

/// <summary>
/// Options controlling how <see cref="SceneGraphCompiler"/> compiles a <see cref="SceneFlowGraph"/>.
/// </summary>
public sealed record CompileOptions
{
    public bool PlayInitialEnterClip { get; init; }
    public bool PlayFinalExitClip { get; init; }
    public SmartBridgeConfig DefaultBridgeConfig { get; init; } = new();
}

/// <summary>
/// Compiles a character's <see cref="SceneFlowGraph"/> into a deterministic <see cref="CompiledTrack"/>
/// by validating links, auto-bridging incompatible animations via <see cref="AutoConnector"/>,
/// resolving intra-group neutral-point switches and cross-group <c>enter</c>/<c>exit</c> transitions,
/// and calculating exact segment and crossfade timestamps.
/// </summary>
public static class SceneGraphCompiler
{
    public static CompiledTrack Compile(
        SceneFlowGraph graph,
        AnimationLibrary library,
        CompatibilityGraph? compatibilityGraph = null,
        IClipMetadataProvider? clipMetadataProvider = null,
        CompileOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(library);

        options ??= new CompileOptions();
        var diagnostics = new List<CompileDiagnostic>();

        if (graph.Nodes.Count == 0)
        {
            return new CompiledTrack
            {
                GraphId = graph.GraphId,
                TotalDuration = 0f
            };
        }

        compatibilityGraph ??= CompatibilityGraph.Build(library);

        var entryNodeId = ResolveEntryNodeId(graph, diagnostics);
        if (entryNodeId is null)
            return BuildErrorTrack(graph.GraphId, diagnostics);

        var authoredChain = TraverseLinearChain(graph, entryNodeId, diagnostics);
        if (diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
            return BuildErrorTrack(graph.GraphId, diagnostics);

        var reachableNodeIds = new HashSet<string>(authoredChain.Select(s => s.Node.NodeId), StringComparer.Ordinal);
        foreach (var node in graph.Nodes.Values.OrderBy(n => n.NodeId, StringComparer.Ordinal))
        {
            if (!reachableNodeIds.Contains(node.NodeId))
            {
                diagnostics.Add(new CompileDiagnostic(
                    DiagnosticSeverity.Warning,
                    "UNREACHABLE_NODE",
                    $"Node '{node.NodeId}' is not reachable from entry node '{entryNodeId}' and was omitted from compilation.",
                    NodeId: node.NodeId));
            }
        }

        // Validate authored nodes exist in library and have valid parameters.
        var authoredAnimations = new Dictionary<string, ModularAnimation>(StringComparer.Ordinal);
        foreach (var step in authoredChain)
        {
            if (!library.TryGetAnimation(step.Node.AnimationId, out var animation) || animation is null)
            {
                diagnostics.Add(new CompileDiagnostic(
                    DiagnosticSeverity.Error,
                    "MISSING_ANIMATION",
                    $"Node '{step.Node.NodeId}' references unknown animation '{step.Node.AnimationId}'.",
                    NodeId: step.Node.NodeId));
                continue;
            }

            if (library.TryGetInheritanceIssue(step.Node.AnimationId, out var inheritanceIssue) && inheritanceIssue is not null)
            {
                diagnostics.Add(new CompileDiagnostic(
                    DiagnosticSeverity.Error,
                    inheritanceIssue.Code,
                    $"Node '{step.Node.NodeId}' references animation '{step.Node.AnimationId}' with broken inheritance: {inheritanceIssue.Message}",
                    NodeId: step.Node.NodeId));
                continue;
            }

            if (animation.Main is null)
            {
                diagnostics.Add(new CompileDiagnostic(
                    DiagnosticSeverity.Error,
                    "MISSING_MAIN_CLIP",
                    $"Node '{step.Node.NodeId}' references animation '{step.Node.AnimationId}' which has no main clip after inheritance resolution.",
                    NodeId: step.Node.NodeId));
                continue;
            }

            authoredAnimations[step.Node.NodeId] = animation;

            foreach (var paramError in step.Node.Parameters.Validate())
            {
                diagnostics.Add(new CompileDiagnostic(
                    DiagnosticSeverity.Error,
                    "INVALID_NODE_PARAMETERS",
                    $"Node '{step.Node.NodeId}' has invalid parameters: {paramError}",
                    NodeId: step.Node.NodeId));
            }

            ValidateCustomParametersAgainstSchema(step.Node, animation, diagnostics);

            if (step.IncomingLink?.BlendSecondsOverride is float linkBlend &&
                (!float.IsFinite(linkBlend) || linkBlend < 0f))
            {
                diagnostics.Add(new CompileDiagnostic(
                    DiagnosticSeverity.Error,
                    "INVALID_LINK_BLEND",
                    $"Link '{step.IncomingLink.LinkId}' has invalid blend_seconds_override: {linkBlend}.",
                    LinkId: step.IncomingLink.LinkId));
            }
        }

        if (diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
            return BuildErrorTrack(graph.GraphId, diagnostics);

        // Expand incompatible links using AutoConnector (or soft override).
        var resolvedBridges = new List<ResolvedBridgeInfo>();
        var executionChain = ExpandChainWithBridges(
            authoredChain,
            authoredAnimations,
            library,
            compatibilityGraph,
            options,
            resolvedBridges,
            diagnostics);

        if (diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
            return BuildErrorTrack(graph.GraphId, diagnostics, resolvedBridges);

        // Compile segments and crossfades with exact deterministic timestamps.
        var segments = new List<CompiledSegment>();
        var crossfades = new List<CompiledCrossfade>();

        var cursorTime = 0f;
        var lastCrossfadeEndTime = 0f;
        float? previousExitPhase = null;

        for (var i = 0; i < executionChain.Count; i++)
        {
            var current = executionChain[i];
            var next = i + 1 < executionChain.Count ? executionChain[i + 1] : null;
            var anim = current.Animation;
            var parameters = current.Node.Parameters;
            var effectiveMotionMode = parameters.MotionModeOverride ?? anim.MotionMode;
            var (travelPitchDeg, travelYawOffsetDeg) = LocomotionTravelHelper.ResolveEffectiveAngles(
                parameters.TravelDirection,
                parameters.TravelPitchDegrees,
                parameters.TravelYawOffsetDegrees);
            var alignPitchToTravel = parameters.AlignPitchToTravel;
            var effectiveBodyParts = parameters.Mirror
                ? BodyPartMaskUtility.Mirror(anim.AffectedBodyParts)
                : anim.AffectedBodyParts;
            var resolvedCustomParams = BuildResolvedParameters(anim, parameters);

            if (!TryBuildCompiledClipOverrides(
                    anim,
                    parameters.Mirror,
                    clipMetadataProvider,
                    current.Node.NodeId,
                    diagnostics,
                    out var mainClipOverrides,
                    out var transitionClipOverrides))
            {
                return BuildErrorTrack(graph.GraphId, diagnostics, resolvedBridges);
            }

            var incomingTransition = current.IncomingTransition;
            var outgoingTransition = next?.IncomingTransition;
            var isIntraGroupEntry = incomingTransition?.Kind == TransitionKind.IntraGroupSwitch;
            var isIntraGroupExit = outgoingTransition?.Kind == TransitionKind.IntraGroupSwitch;

            var shouldPlayEnter =
                (i == 0 && options.PlayInitialEnterClip && anim.Enter is not null) ||
                (i > 0 && !isIntraGroupEntry && anim.Enter is not null);

            var incomingBlendApplied = false;
            var mainStartPhase = 0f;

            // 1. Enter Phase
            if (shouldPlayEnter && anim.Enter is not null)
            {
                var enterPackId = anim.Enter.SourcePackId ?? anim.PackId;
                if (!TryResolveClipDuration(
                        clipMetadataProvider,
                        enterPackId,
                        anim.Enter,
                        current.Node.NodeId,
                        $"{anim.Id} (enter)",
                        diagnostics,
                        out var enterRawDuration))
                {
                    return BuildErrorTrack(graph.GraphId, diagnostics, resolvedBridges);
                }

                var enterDuration = enterRawDuration / parameters.Speed;
                var enterStart = cursorTime;

                if (i > 0 && incomingTransition is not null && segments.Count > 0)
                {
                    var prevSegment = segments[^1];
                    var prevAvailableTail = MathF.Max(0f, prevSegment.EndTime - lastCrossfadeEndTime);
                    var requestedBlend = TransitionResolver.ResolveBlendSeconds(incomingTransition.SourceLink, parameters, anim);
                    var clampedBlend = ClampBlend(requestedBlend, prevAvailableTail, enterDuration, current.Node.NodeId, incomingTransition.SourceLink?.LinkId, diagnostics);

                    enterStart = cursorTime - clampedBlend;
                    if (clampedBlend > 0f)
                    {
                        crossfades.Add(new CompiledCrossfade(
                            FromSegmentIndex: prevSegment.SegmentIndex,
                            ToSegmentIndex: segments.Count,
                            StartTime: enterStart,
                            EndTime: cursorTime,
                            TransitionKind: incomingTransition.Kind));
                        lastCrossfadeEndTime = cursorTime;
                    }

                    incomingBlendApplied = true;
                }

                var enterEnd = enterStart + enterDuration;
                segments.Add(new CompiledSegment
                {
                    SegmentIndex = segments.Count,
                    SourceNodeId = current.Node.NodeId,
                    IsBridgeSegment = current.IsBridge,
                    PackId = enterPackId,
                    AnimationId = anim.Id,
                    GroupId = anim.GroupId,
                    Role = ClipRole.Enter,
                    Clip = anim.Enter,
                    ClipRawDurationSeconds = enterRawDuration,
                    ClipTrimStartSeconds = anim.Enter.EffectiveTrimStartSeconds,
                    StartTime = enterStart,
                    EndTime = enterEnd,
                    Speed = parameters.Speed,
                    Reversed = false,
                    Loop = false,
                    Mirror = parameters.Mirror,
                    AffectedBodyParts = effectiveBodyParts,
                    MotionMode = effectiveMotionMode,
                    RootVelocityMetersPerSecond = anim.RootVelocityMetersPerSecond,
                    TravelPitchDegrees = travelPitchDeg,
                    TravelYawOffsetDegrees = travelYawOffsetDeg,
                    AlignPitchToTravel = alignPitchToTravel,
                    StartNormalizedTime = 0f,
                    ExitNormalizedPhase = 1f,
                    ResolvedParameters = resolvedCustomParams,
                    ClipOverrides = transitionClipOverrides,
                    PropAnchorTarget = parameters.PropAnchorTarget,
                    EntryStance = anim.EntryStance,
                    ExitStance = anim.EffectiveExitStance
                });

                cursorTime = enterEnd;
                mainStartPhase = 0f;
            }
            else
            {
                mainStartPhase = TransitionResolver.SelectDirectEntryPhase(
                    anim,
                    parameters,
                    sourceExitPhase: i > 0 ? previousExitPhase : null,
                    isIntraGroupSwitch: isIntraGroupEntry);
            }

            // 2. Main Phase
            if (anim.Main is null)
            {
                diagnostics.Add(new CompileDiagnostic(
                    DiagnosticSeverity.Error,
                    "MISSING_MAIN_CLIP",
                    $"Animation '{anim.Id}' has no main clip.",
                    NodeId: current.Node.NodeId));
                return BuildErrorTrack(graph.GraphId, diagnostics, resolvedBridges);
            }

            var mainPackId = anim.Main.SourcePackId ?? anim.PackId;
            if (!TryResolveClipDuration(
                    clipMetadataProvider,
                    mainPackId,
                    anim.Main,
                    current.Node.NodeId,
                    $"{anim.Id} (main)",
                    diagnostics,
                    out var mainRawDuration))
            {
                return BuildErrorTrack(graph.GraphId, diagnostics, resolvedBridges);
            }

            var willPlayFinalExit = i == executionChain.Count - 1 &&
                                    options.PlayFinalExitClip &&
                                    (anim.Exit is not null || anim.Enter is not null);
            var alignExitToNeutralPoint = next is not null || willPlayFinalExit;

            var timing = TransitionResolver.ComputeMainPlayback(
                anim,
                parameters,
                mainRawDuration,
                mainStartPhase,
                alignExitToNeutralPoint);

            var mainStart = cursorTime;
            if (i > 0 && !incomingBlendApplied && incomingTransition is not null && segments.Count > 0)
            {
                var prevSegment = segments[^1];
                var prevAvailableTail = MathF.Max(0f, prevSegment.EndTime - lastCrossfadeEndTime);
                var requestedBlend = TransitionResolver.ResolveBlendSeconds(incomingTransition.SourceLink, parameters, anim);
                var clampedBlend = ClampBlend(requestedBlend, prevAvailableTail, timing.DurationSeconds, current.Node.NodeId, incomingTransition.SourceLink?.LinkId, diagnostics);

                mainStart = cursorTime - clampedBlend;
                if (clampedBlend > 0f)
                {
                    crossfades.Add(new CompiledCrossfade(
                        FromSegmentIndex: prevSegment.SegmentIndex,
                        ToSegmentIndex: segments.Count,
                        StartTime: mainStart,
                        EndTime: cursorTime,
                        TransitionKind: incomingTransition.Kind));
                    lastCrossfadeEndTime = cursorTime;
                }
            }

            var mainEnd = mainStart + timing.DurationSeconds;
            segments.Add(new CompiledSegment
            {
                SegmentIndex = segments.Count,
                SourceNodeId = current.Node.NodeId,
                IsBridgeSegment = current.IsBridge,
                PackId = mainPackId,
                AnimationId = anim.Id,
                GroupId = anim.GroupId,
                Role = ClipRole.Main,
                Clip = anim.Main,
                ClipRawDurationSeconds = mainRawDuration,
                ClipTrimStartSeconds = anim.Main.EffectiveTrimStartSeconds,
                StartTime = mainStart,
                EndTime = mainEnd,
                Speed = parameters.Speed,
                Reversed = false,
                Loop = anim.Loop,
                Mirror = parameters.Mirror,
                AffectedBodyParts = effectiveBodyParts,
                MotionMode = effectiveMotionMode,
                RootVelocityMetersPerSecond = anim.RootVelocityMetersPerSecond,
                TravelPitchDegrees = travelPitchDeg,
                TravelYawOffsetDegrees = travelYawOffsetDeg,
                AlignPitchToTravel = alignPitchToTravel,
                StartNormalizedTime = timing.StartNormalizedPhase,
                ExitNormalizedPhase = timing.ExitNormalizedPhase,
                ResolvedParameters = resolvedCustomParams,
                ClipOverrides = mainClipOverrides,
                PropAnchorTarget = parameters.PropAnchorTarget,
                EntryStance = anim.EntryStance,
                ExitStance = anim.EffectiveExitStance
            });

            cursorTime = mainEnd;
            previousExitPhase = timing.ExitNormalizedPhase;

            // 3. Exit Phase
            var shouldPlayExit = (next is not null && !isIntraGroupExit) || willPlayFinalExit;
            if (shouldPlayExit)
            {
                AnimationClipRef? exitClip = null;
                var reversed = false;
                var role = ClipRole.Exit;

                if (anim.Exit is not null)
                {
                    exitClip = anim.Exit;
                }
                else if (anim.Enter is not null)
                {
                    exitClip = anim.Enter;
                    reversed = true;
                    role = ClipRole.ReversedEnterExit;
                }

                if (exitClip is not null)
                {
                    var exitPackId = exitClip.SourcePackId ?? anim.PackId;
                    if (!TryResolveClipDuration(
                            clipMetadataProvider,
                            exitPackId,
                            exitClip,
                            current.Node.NodeId,
                            $"{anim.Id} ({(reversed ? "reversed enter as exit" : "exit")})",
                            diagnostics,
                            out var exitRawDuration))
                    {
                        return BuildErrorTrack(graph.GraphId, diagnostics, resolvedBridges);
                    }

                    var exitDuration = exitRawDuration / parameters.Speed;
                    var exitStart = cursorTime;
                    var exitEnd = exitStart + exitDuration;

                    segments.Add(new CompiledSegment
                    {
                        SegmentIndex = segments.Count,
                        SourceNodeId = current.Node.NodeId,
                        IsBridgeSegment = current.IsBridge,
                        PackId = exitPackId,
                        AnimationId = anim.Id,
                        GroupId = anim.GroupId,
                        Role = role,
                        Clip = exitClip,
                        ClipRawDurationSeconds = exitRawDuration,
                        ClipTrimStartSeconds = exitClip.EffectiveTrimStartSeconds,
                        StartTime = exitStart,
                        EndTime = exitEnd,
                        Speed = parameters.Speed,
                        Reversed = reversed,
                        Loop = false,
                        Mirror = parameters.Mirror,
                        AffectedBodyParts = effectiveBodyParts,
                        MotionMode = effectiveMotionMode,
                        RootVelocityMetersPerSecond = anim.RootVelocityMetersPerSecond,
                        TravelPitchDegrees = travelPitchDeg,
                        TravelYawOffsetDegrees = travelYawOffsetDeg,
                        AlignPitchToTravel = alignPitchToTravel,
                        StartNormalizedTime = reversed ? 1f : 0f,
                        ExitNormalizedPhase = reversed ? 0f : 1f,
                        ResolvedParameters = resolvedCustomParams,
                        ClipOverrides = transitionClipOverrides,
                        PropAnchorTarget = parameters.PropAnchorTarget,
                        EntryStance = anim.EntryStance,
                        ExitStance = anim.EffectiveExitStance
                    });

                    cursorTime = exitEnd;
                    previousExitPhase = reversed ? 0f : 1f;
                }
            }
        }

        return new CompiledTrack
        {
            GraphId = graph.GraphId,
            TotalDuration = cursorTime,
            Segments = segments,
            Crossfades = crossfades,
            ResolvedBridges = resolvedBridges,
            Diagnostics = diagnostics
        };
    }

    private static string? ResolveEntryNodeId(SceneFlowGraph graph, List<CompileDiagnostic> diagnostics)
    {
        if (graph.EntryNodeId is not null)
        {
            if (graph.Nodes.ContainsKey(graph.EntryNodeId))
                return graph.EntryNodeId;

            diagnostics.Add(new CompileDiagnostic(
                DiagnosticSeverity.Error,
                "MISSING_ENTRY_NODE",
                $"Entry node '{graph.EntryNodeId}' does not exist in graph '{graph.GraphId}'.",
                NodeId: graph.EntryNodeId));
            return null;
        }

        var rootNodes = graph.Nodes.Values
            .Where(node => graph.GetIncomingLinks(node.NodeId).Count == 0)
            .OrderBy(node => node.NodeId, StringComparer.Ordinal)
            .ToArray();

        if (rootNodes.Length == 1)
            return rootNodes[0].NodeId;

        if (rootNodes.Length == 0)
        {
            diagnostics.Add(new CompileDiagnostic(
                DiagnosticSeverity.Error,
                "GRAPH_CYCLE",
                $"Graph '{graph.GraphId}' has no entry node and no root node with zero incoming links (cycle detected)."));
            return null;
        }

        diagnostics.Add(new CompileDiagnostic(
            DiagnosticSeverity.Error,
            "AMBIGUOUS_ENTRY_NODE",
            $"Graph '{graph.GraphId}' has {rootNodes.Length} root nodes ({string.Join(", ", rootNodes.Select(n => n.NodeId))}). Set EntryNodeId explicitly."));
        return null;
    }

    private static List<AuthoredChainStep> TraverseLinearChain(
        SceneFlowGraph graph,
        string entryNodeId,
        List<CompileDiagnostic> diagnostics)
    {
        var steps = new List<AuthoredChainStep>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        string? currentId = entryNodeId;
        SceneFlowLink? incomingLink = null;

        while (currentId is not null)
        {
            if (!visited.Add(currentId))
            {
                diagnostics.Add(new CompileDiagnostic(
                    DiagnosticSeverity.Error,
                    "GRAPH_CYCLE",
                    $"Cycle detected in SceneFlowGraph '{graph.GraphId}' revisiting node '{currentId}'.",
                    NodeId: currentId,
                    LinkId: incomingLink?.LinkId));
                break;
            }

            var node = graph.Nodes[currentId];
            steps.Add(new AuthoredChainStep(node, incomingLink));

            var outgoing = graph.GetOutgoingLinks(currentId);
            if (outgoing.Count == 0)
                break;

            if (outgoing.Count > 1)
            {
                diagnostics.Add(new CompileDiagnostic(
                    DiagnosticSeverity.Error,
                    "AMBIGUOUS_BRANCH",
                    $"Node '{currentId}' has {outgoing.Count} outgoing links; linear chain compilation expects at most 1.",
                    NodeId: currentId));
                break;
            }

            incomingLink = outgoing[0];
            currentId = incomingLink.ToNodeId;
        }

        return steps;
    }

    private static List<ExecutionStep> ExpandChainWithBridges(
        List<AuthoredChainStep> authoredChain,
        Dictionary<string, ModularAnimation> authoredAnimations,
        AnimationLibrary library,
        CompatibilityGraph compatibilityGraph,
        CompileOptions options,
        List<ResolvedBridgeInfo> resolvedBridges,
        List<CompileDiagnostic> diagnostics)
    {
        var result = new List<ExecutionStep>(authoredChain.Count);
        string? runningStance = null;

        for (var i = 0; i < authoredChain.Count; i++)
        {
            var authored = authoredChain[i];
            var anim = authoredAnimations[authored.Node.NodeId];

            if (i == 0)
            {
                result.Add(new ExecutionStep(authored.Node, anim, IsBridge: false, IncomingTransition: null));
                if (ModularAnimation.IsConcreteStance(anim.EffectiveExitStance))
                    runningStance = anim.EffectiveExitStance;
                continue;
            }

            var prevStep = result[^1];
            var link = authored.IncomingLink!;

            var hasDirectEdge =
                compatibilityGraph.TryGetDirectEdge(prevStep.Animation.Id, anim.Id, out var directEdge) &&
                directEdge is not null;

            // If a posture-preserving animation ("any") carried forward a concrete stance that conflicts
            // with this target's entry stance, require bridging rather than teleporting posture.
            var hasInheritedStanceConflict =
                hasDirectEdge &&
                ModularAnimation.AreStancesConflicting(runningStance, anim.EntryStance) &&
                (!directEdge!.IsIntraGroup || !ModularAnimation.IsConcreteStance(prevStep.Animation.EffectiveExitStance));

            if (hasDirectEdge && !hasInheritedStanceConflict)
            {
                if (directEdge!.HasStanceMismatchWarning)
                {
                    diagnostics.Add(new CompileDiagnostic(
                        DiagnosticSeverity.Warning,
                        "STANCE_MISMATCH",
                        $"Intra-group transition from '{prevStep.Animation.Id}' (exit_stance='{prevStep.Animation.EffectiveExitStance}') to '{anim.Id}' (entry_stance='{anim.EntryStance}') shares group '{anim.GroupId}' but has mismatched stances.",
                        NodeId: authored.Node.NodeId,
                        LinkId: link.LinkId));
                }

                var kind = directEdge.IsIntraGroup
                    ? TransitionKind.IntraGroupSwitch
                    : TransitionKind.CrossGroupTransition;

                result.Add(new ExecutionStep(
                    authored.Node,
                    anim,
                    IsBridge: false,
                    IncomingTransition: new StepTransition(kind, link)));
                if (ModularAnimation.IsConcreteStance(anim.EffectiveExitStance))
                    runningStance = anim.EffectiveExitStance;
                continue;
            }

            if (link.AllowSoftOverride)
            {
                diagnostics.Add(new CompileDiagnostic(
                    DiagnosticSeverity.Warning,
                    "SOFT_OVERRIDE_TRANSITION",
                    $"Link '{link.LinkId}' forces an incompatible cross-group transition from '{prevStep.Animation.Id}' to '{anim.Id}' via AllowSoftOverride.",
                    NodeId: authored.Node.NodeId,
                    LinkId: link.LinkId));

                result.Add(new ExecutionStep(
                    authored.Node,
                    anim,
                    IsBridge: false,
                    IncomingTransition: new StepTransition(TransitionKind.SoftOverrideTransition, link)));
                if (ModularAnimation.IsConcreteStance(anim.EffectiveExitStance))
                    runningStance = anim.EffectiveExitStance;
                continue;
            }

            var bridgeConfig = link.BridgeConfig ?? options.DefaultBridgeConfig;
            if (!bridgeConfig.Enabled)
            {
                diagnostics.Add(new CompileDiagnostic(
                    DiagnosticSeverity.Error,
                    "INCOMPATIBLE_LINK",
                    $"Link '{link.LinkId}' from '{prevStep.Animation.Id}' to '{anim.Id}' is incompatible and auto-bridging is disabled.",
                    NodeId: authored.Node.NodeId,
                    LinkId: link.LinkId));
                continue;
            }

            var connectOpts = bridgeConfig.ToAutoConnectOptions() with { InitialStance = runningStance };
            var bridgeResult = AutoConnector.FindPath(
                compatibilityGraph,
                prevStep.Animation.Id,
                anim.Id,
                connectOpts);

            if (!bridgeResult.IsSuccess)
            {
                diagnostics.Add(new CompileDiagnostic(
                    DiagnosticSeverity.Error,
                    "INCOMPATIBLE_LINK",
                    $"Link '{link.LinkId}' from '{prevStep.Animation.Id}' to '{anim.Id}' could not be bridged: {bridgeResult.FailureReason}",
                    NodeId: authored.Node.NodeId,
                    LinkId: link.LinkId));
                continue;
            }

            resolvedBridges.Add(new ResolvedBridgeInfo(
                LinkId: link.LinkId,
                FromNodeId: link.FromNodeId,
                ToNodeId: link.ToNodeId,
                IntermediateAnimationIds: bridgeResult.IntermediateAnimationIds,
                Mode: bridgeConfig.Mode,
                Seed: bridgeConfig.Seed));

            diagnostics.Add(new CompileDiagnostic(
                DiagnosticSeverity.Info,
                "AUTO_BRIDGED",
                $"Auto-connected link '{link.LinkId}' ({prevStep.Animation.Id} -> {anim.Id}) via [{string.Join(" -> ", bridgeResult.IntermediateAnimationIds)}].",
                NodeId: authored.Node.NodeId,
                LinkId: link.LinkId));

            // Insert each bridge step and then the authored target step using the edges from bridgeResult.
            for (var b = 0; b < bridgeResult.IntermediateAnimationIds.Count; b++)
            {
                var bridgeAnimId = bridgeResult.IntermediateAnimationIds[b];
                var bridgeAnim = library.GetAnimation(bridgeAnimId);
                var edge = bridgeResult.Edges[b];

                if (edge.HasStanceMismatchWarning)
                {
                    diagnostics.Add(new CompileDiagnostic(
                        DiagnosticSeverity.Warning,
                        "STANCE_MISMATCH",
                        $"Auto-bridged intra-group transition '{edge.SourceId}' -> '{edge.TargetId}' has mismatched stances.",
                        LinkId: link.LinkId));
                }

                var bridgeNode = new SceneFlowNode
                {
                    NodeId = $"bridge:{link.LinkId}:{b}",
                    AnimationId = bridgeAnimId,
                    Label = bridgeAnim.EffectiveDisplayName
                };

                var bridgeKind = edge.IsIntraGroup
                    ? TransitionKind.IntraGroupSwitch
                    : TransitionKind.CrossGroupTransition;

                result.Add(new ExecutionStep(
                    bridgeNode,
                    bridgeAnim,
                    IsBridge: true,
                    IncomingTransition: new StepTransition(bridgeKind, SourceLink: null)));

                if (ModularAnimation.IsConcreteStance(bridgeAnim.EffectiveExitStance))
                    runningStance = bridgeAnim.EffectiveExitStance;
            }

            var finalEdge = bridgeResult.Edges[^1];
            var finalKind = finalEdge.IsIntraGroup
                ? TransitionKind.IntraGroupSwitch
                : TransitionKind.CrossGroupTransition;

            result.Add(new ExecutionStep(
                authored.Node,
                anim,
                IsBridge: false,
                IncomingTransition: new StepTransition(finalKind, link)));
            if (ModularAnimation.IsConcreteStance(anim.EffectiveExitStance))
                runningStance = anim.EffectiveExitStance;
        }

        return result;
    }

    private static bool TryBuildCompiledClipOverrides(
        ModularAnimation anim,
        bool mirror,
        IClipMetadataProvider? clipMetadataProvider,
        string nodeId,
        List<CompileDiagnostic> diagnostics,
        out IReadOnlyList<CompiledClipOverride> mainOverrides,
        out IReadOnlyList<CompiledClipOverride> transitionOverrides)
    {
        if (anim.ClipOverrides.Count == 0)
        {
            mainOverrides = [];
            transitionOverrides = [];
            return true;
        }

        var mainList = new List<CompiledClipOverride>(anim.ClipOverrides.Count);
        var transList = new List<CompiledClipOverride>();

        for (var i = 0; i < anim.ClipOverrides.Count; i++)
        {
            var ov = anim.ClipOverrides[i];
            var ovPackId = ov.Clip.SourcePackId ?? anim.PackId;
            if (!TryResolveClipDuration(
                    clipMetadataProvider,
                    ovPackId,
                    ov.Clip,
                    nodeId,
                    $"{anim.Id} (clip_override[{i}])",
                    diagnostics,
                    out var ovDuration))
            {
                mainOverrides = [];
                transitionOverrides = [];
                return false;
            }

            var ovMask = mirror ? BodyPartMaskUtility.Mirror(ov.AffectedBodyParts) : ov.AffectedBodyParts;
            var compiled = new CompiledClipOverride(
                PackId: ovPackId,
                Clip: ov.Clip,
                ClipRawDurationSeconds: ovDuration,
                AffectedBodyParts: ovMask,
                Loop: ov.Loop,
                Speed: ov.Speed,
                ClipTrimStartSeconds: ov.Clip.EffectiveTrimStartSeconds);

            mainList.Add(compiled);
            if (ov.ApplyToTransitions)
                transList.Add(compiled);
        }

        mainOverrides = mainList;
        transitionOverrides = transList;
        return true;
    }

    private static bool TryResolveClipDuration(
        IClipMetadataProvider? provider,
        string? packId,
        AnimationClipRef clipRef,
        string nodeId,
        string label,
        List<CompileDiagnostic> diagnostics,
        out float durationSeconds)
    {
        if (provider.TryResolveDurationSeconds(packId, clipRef, out durationSeconds))
            return true;

        diagnostics.Add(new CompileDiagnostic(
            DiagnosticSeverity.Error,
            "MISSING_CLIP_DURATION",
            $"Could not resolve clip duration for {label} ('{clipRef.File}' / '{clipRef.Clip}'). Provide cached duration_seconds or an IClipMetadataProvider.",
            NodeId: nodeId));
        return false;
    }

    private static float ClampBlend(
        float requestedBlend,
        float prevDuration,
        float nextDuration,
        string nodeId,
        string? linkId,
        List<CompileDiagnostic> diagnostics)
    {
        var maxAllowed = MathF.Min(prevDuration, nextDuration);
        if (requestedBlend <= maxAllowed)
            return requestedBlend;

        diagnostics.Add(new CompileDiagnostic(
            DiagnosticSeverity.Warning,
            "BLEND_CLAMPED",
            $"Requested blend ({requestedBlend:0.###}s) exceeded adjacent segment duration ({maxAllowed:0.###}s) and was clamped.",
            NodeId: nodeId,
            LinkId: linkId));

        return MathF.Max(0f, maxAllowed);
    }

    private static void ValidateCustomParametersAgainstSchema(
        SceneFlowNode node,
        ModularAnimation animation,
        List<CompileDiagnostic> diagnostics)
    {
        if (node.Parameters.CustomParameters is not { Count: > 0 } custom)
            return;

        var schemaByName = animation.Parameters.ToDictionary(p => p.Name, p => p, StringComparer.Ordinal);
        foreach (var (key, value) in custom.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (!schemaByName.TryGetValue(key, out var def))
            {
                diagnostics.Add(new CompileDiagnostic(
                    DiagnosticSeverity.Warning,
                    "UNKNOWN_CUSTOM_PARAMETER",
                    $"Node '{node.NodeId}' sets undeclared custom parameter '{key}' on animation '{animation.Id}'.",
                    NodeId: node.NodeId));
                continue;
            }

            if (!def.ValidateValue(value, out var err))
            {
                diagnostics.Add(new CompileDiagnostic(
                    DiagnosticSeverity.Error,
                    "INVALID_CUSTOM_PARAMETER",
                    $"Node '{node.NodeId}' has invalid custom parameter: {err}",
                    NodeId: node.NodeId));
            }
        }
    }

    private static Dictionary<string, ParameterValue> BuildResolvedParameters(
        ModularAnimation animation,
        NodeParameters nodeParameters)
    {
        var resolved = new Dictionary<string, ParameterValue>(StringComparer.Ordinal);
        foreach (var def in animation.Parameters)
            resolved[def.Name] = def.GetDefaultValue();

        if (nodeParameters.CustomParameters is { Count: > 0 } custom)
        {
            foreach (var (key, val) in custom)
            {
                if (resolved.ContainsKey(key))
                    resolved[key] = val;
            }
        }

        return resolved;
    }

    private static CompiledTrack BuildErrorTrack(
        string graphId,
        List<CompileDiagnostic> diagnostics,
        List<ResolvedBridgeInfo>? resolvedBridges = null)
    {
        return new CompiledTrack
        {
            GraphId = graphId,
            TotalDuration = 0f,
            ResolvedBridges = resolvedBridges ?? [],
            Diagnostics = diagnostics
        };
    }

    private sealed record AuthoredChainStep(SceneFlowNode Node, SceneFlowLink? IncomingLink);

    private sealed record StepTransition(TransitionKind Kind, SceneFlowLink? SourceLink);

    private sealed record ExecutionStep(
        SceneFlowNode Node,
        ModularAnimation Animation,
        bool IsBridge,
        StepTransition? IncomingTransition);
}
