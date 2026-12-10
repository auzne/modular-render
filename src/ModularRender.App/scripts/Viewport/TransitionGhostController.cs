using System;
using System.Linq;
using Godot;
using ModularRender.App.Rigging;
using ModularRender.Core.Compiler;
using ModularRender.Core.Packs;
using ModularRender.Core.Timeline;

namespace ModularRender.App.Viewport;

/// <summary>
/// Renders translucent onion-skin pose ghosts in the 3D viewport at transition boundaries:
/// an Amber ghost for the outgoing clip's exit pose and a Cyan ghost for the incoming clip's entry pose,
/// updating live while scrubbing crossfades or tuning neutral points and blend durations in the Node Inspector.
/// </summary>
public sealed class TransitionGhostController
{
    private readonly IGodotCharacterRigAdapter _rigAdapter;
    private readonly IPackAssetResolver _assetResolver;
    private readonly Node3D _ghostRoot;
    private readonly StandardMaterial3D _outgoingAmberMaterial;
    private readonly StandardMaterial3D _incomingCyanMaterial;

    private GhostActor? _outgoingGhost;
    private GhostActor? _incomingGhost;
    private string? _loadedModelPath;

    public TransitionGhostController(
        Node sceneViewport,
        IGodotCharacterRigAdapter rigAdapter,
        IPackAssetResolver assetResolver)
    {
        ArgumentNullException.ThrowIfNull(sceneViewport);
        _rigAdapter = rigAdapter ?? throw new ArgumentNullException(nameof(rigAdapter));
        _assetResolver = assetResolver ?? throw new ArgumentNullException(nameof(assetResolver));

        _ghostRoot = new Node3D
        {
            Name = "TransitionGhostContainer",
            Visible = false
        };
        sceneViewport.AddChild(_ghostRoot);

        _outgoingAmberMaterial = CreateGhostMaterial(
            albedo: new Color(1.00f, 0.66f, 0.16f, 0.38f),
            emission: new Color(0.95f, 0.55f, 0.10f));

        _incomingCyanMaterial = CreateGhostMaterial(
            albedo: new Color(0.18f, 0.86f, 1.00f, 0.38f),
            emission: new Color(0.12f, 0.72f, 0.95f));
    }

    public bool Enabled { get; set; } = false;

    public string LastActiveSummary { get; private set; } = string.Empty;

    public void Update(
        CompiledCharacterTrack? activeCharacterTrack,
        string? resolvedCharacterModelPath,
        float sceneTimeSeconds,
        string? selectedNodeId,
        string? activeLayerId = null)
    {
        var activeLayer = activeCharacterTrack?.TryGetLayer(activeLayerId);
        if (!Enabled ||
            activeCharacterTrack is null ||
            activeLayer is null ||
            string.IsNullOrWhiteSpace(resolvedCharacterModelPath) ||
            !activeCharacterTrack.Track.Visible ||
            activeLayer.Layer.Muted ||
            activeLayer.CompiledGraphTrack.HasErrors ||
            activeLayer.CompiledGraphTrack.Segments.Count < 2)
        {
            HideGhosts();
            return;
        }

        if (!TrySelectPreviewSeam(
                activeLayer,
                sceneTimeSeconds,
                selectedNodeId,
                out var fromSeg,
                out var toSeg,
                out var outgoingLocalTrackTime,
                out var incomingLocalTrackTime,
                out var seamLocalTrackTime))
        {
            HideGhosts();
            return;
        }

        EnsureGhostRigsLoaded(resolvedCharacterModelPath);
        if (_outgoingGhost is null || _incomingGhost is null)
        {
            HideGhosts();
            return;
        }

        var outOk = _outgoingGhost.Player.ApplySingleSegment(
            fromSeg,
            fromSeg.EvaluateClipTime(outgoingLocalTrackTime));
        var inOk = _incomingGhost.Player.ApplySingleSegment(
            toSeg,
            toSeg.EvaluateClipTime(incomingLocalTrackTime));

        if (!outOk && !inOk)
        {
            HideGhosts();
            return;
        }

        // Evaluate the character's exact deterministic world root transform at the transition seam.
        var seamSceneTime = activeLayer.StartTime + seamLocalTrackTime;
        var seamState = activeCharacterTrack.Evaluate(seamSceneTime);
        var wt = seamState.WorldTransform;
        var basis = Basis.FromEuler(
                new Vector3(Mathf.DegToRad(wt.PitchDegrees), Mathf.DegToRad(wt.YawDegrees), Mathf.DegToRad(wt.RollDegrees)),
                EulerOrder.Yxz)
            .Scaled(Vector3.One * wt.Scale);
        var seamTransform = new Transform3D(basis, new Vector3(wt.Position.X, wt.Position.Y, wt.Position.Z));

        _outgoingGhost.Rig.RootNode.Transform = seamTransform;
        _outgoingGhost.Rig.RootNode.Visible = outOk;

        _incomingGhost.Rig.RootNode.Transform = seamTransform;
        _incomingGhost.Rig.RootNode.Visible = inOk;

        _ghostRoot.Visible = true;
        LastActiveSummary = $"Onion-Skin: {fromSeg.Clip.Clip} (Amber) -> {toSeg.Clip.Clip} (Cyan) @ {seamSceneTime:0.00}s";
    }

    private void HideGhosts()
    {
        _ghostRoot.Visible = false;
        LastActiveSummary = string.Empty;
    }

    private static bool TrySelectPreviewSeam(
        CompiledCharacterTimelineLayer layer,
        float sceneTimeSeconds,
        string? selectedNodeId,
        out CompiledSegment fromSeg,
        out CompiledSegment toSeg,
        out float outgoingLocalTrackTime,
        out float incomingLocalTrackTime,
        out float seamLocalTrackTime)
    {
        var track = layer.CompiledGraphTrack;
        var segments = track.Segments;
        var localTime = Math.Clamp(sceneTimeSeconds - layer.StartTime, 0f, track.TotalDuration);

        // Priority 1: Playhead is currently inside a crossfade window.
        for (var i = 0; i < track.Crossfades.Count; i++)
        {
            var fade = track.Crossfades[i];
            if (fade.Duration > 0f && localTime >= fade.StartTime && localTime < fade.EndTime)
            {
                fromSeg = segments[fade.FromSegmentIndex];
                toSeg = segments[fade.ToSegmentIndex];
                outgoingLocalTrackTime = fade.EndTime;
                incomingLocalTrackTime = fade.StartTime;
                seamLocalTrackTime = (fade.StartTime + fade.EndTime) * 0.5f;
                return true;
            }
        }

        // Priority 2: Selected node in Scene Flow Graph has an outgoing transition seam in the compiled track.
        if (!string.IsNullOrWhiteSpace(selectedNodeId))
        {
            var lastSegIdxForNode = -1;
            for (var i = 0; i < segments.Count; i++)
            {
                if (!segments[i].IsBridgeSegment &&
                    string.Equals(segments[i].SourceNodeId, selectedNodeId, StringComparison.Ordinal))
                {
                    lastSegIdxForNode = i;
                }
            }

            if (lastSegIdxForNode >= 0 && lastSegIdxForNode + 1 < segments.Count)
            {
                fromSeg = segments[lastSegIdxForNode];
                toSeg = segments[lastSegIdxForNode + 1];

                var matchingFade = track.Crossfades.FirstOrDefault(
                    f => f.FromSegmentIndex == lastSegIdxForNode && f.ToSegmentIndex == lastSegIdxForNode + 1);

                if (matchingFade is not null)
                {
                    outgoingLocalTrackTime = matchingFade.EndTime;
                    incomingLocalTrackTime = matchingFade.StartTime;
                    seamLocalTrackTime = (matchingFade.StartTime + matchingFade.EndTime) * 0.5f;
                }
                else
                {
                    outgoingLocalTrackTime = fromSeg.EndTime;
                    incomingLocalTrackTime = toSeg.StartTime;
                    seamLocalTrackTime = fromSeg.EndTime;
                }

                return true;
            }
        }

        fromSeg = default!;
        toSeg = default!;
        outgoingLocalTrackTime = 0f;
        incomingLocalTrackTime = 0f;
        seamLocalTrackTime = 0f;
        return false;
    }

    private void EnsureGhostRigsLoaded(string modelPath)
    {
        if (string.Equals(_loadedModelPath, modelPath, StringComparison.Ordinal) &&
            _outgoingGhost is not null &&
            _incomingGhost is not null)
        {
            return;
        }

        FreeGhost(ref _outgoingGhost);
        FreeGhost(ref _incomingGhost);

        _outgoingGhost = InstantiateGhostRig(modelPath, "GhostOutgoingAmber", _outgoingAmberMaterial);
        _incomingGhost = InstantiateGhostRig(modelPath, "GhostIncomingCyan", _incomingCyanMaterial);
        _loadedModelPath = modelPath;
    }

    private GhostActor InstantiateGhostRig(string modelPath, string nodeName, StandardMaterial3D material)
    {
        var rig = _rigAdapter.LoadCharacter(modelPath);
        rig.RootNode.Name = nodeName;
        ApplyGhostMaterialRecursive(rig.RootNode, material);
        _ghostRoot.AddChild(rig.RootNode);

        var player = new CompiledTrackPlayer(rig, _rigAdapter, _assetResolver)
        {
            ManageRootTransformInternally = false
        };
        return new GhostActor(rig, player);
    }

    private static void FreeGhost(ref GhostActor? ghost)
    {
        if (ghost is null)
            return;

        if (ghost.Rig.RootNode.GetParent() is Node parent)
            parent.RemoveChild(ghost.Rig.RootNode);
        ghost.Rig.RootNode.QueueFree();
        ghost = null;
    }

    private static void ApplyGhostMaterialRecursive(Node node, StandardMaterial3D material)
    {
        if (node is MeshInstance3D meshInstance)
        {
            meshInstance.MaterialOverride = material;
            meshInstance.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }

        foreach (var child in node.GetChildren())
            ApplyGhostMaterialRecursive(child, material);
    }

    private static StandardMaterial3D CreateGhostMaterial(Color albedo, Color emission)
    {
        return new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = albedo,
            EmissionEnabled = true,
            Emission = emission,
            EmissionEnergyMultiplier = 0.45f,
            Roughness = 0.6f,
            SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled,
            CullMode = BaseMaterial3D.CullModeEnum.Back
        };
    }

    private sealed record GhostActor(LoadedCharacterRig Rig, CompiledTrackPlayer Player);
}
