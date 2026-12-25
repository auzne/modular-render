using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using ModularRender.App.Rigging;
using ModularRender.Core.Audio;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;

namespace ModularRender.App.Viewport;

/// <summary>
/// Live compilation &amp; static-parse status of a <see cref="CustomShaderAttachment"/> for Inspector badges.
/// </summary>
public sealed record CustomShaderRuntimeStatus(
    string ShaderId,
    bool IsCompiled,
    string? ShaderType,
    string? ErrorMessage,
    string EffectiveSourceCode,
    IReadOnlyList<ParsedShaderUniform> ParsedUniforms);

/// <summary>
/// Runtime-compiles and applies custom <c>.gdshader</c> attachments across Characters (whole or per Mesh Part),
/// Props, Sceneries (<see cref="CustomShaderPassMode.MaterialOverride"/> &amp; <see cref="CustomShaderPassMode.NextPassOverlay"/>),
/// and Scene Environment (<see cref="CustomShaderPassMode.PostProcessScreen"/> stacked full-screen <c>CanvasLayer</c>),
/// injecting deterministic timeline <c>u_time</c> every frame for scrub- and export-exact visuals.
/// </summary>
public sealed class CustomShaderStageController : IDisposable
{
    public const string CustomShaderMetaKey = "modular_render_custom_shader";

    private readonly SubViewport _subViewport;
    private readonly CanvasLayer _postProcessLayer;
    private readonly Dictionary<string, CompiledShaderEntry> _compiledById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CustomShaderRuntimeStatus> _statusById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (long Ticks, ImageTexture Texture)> _textureCache = new(StringComparer.Ordinal);

    // Active material override & next-pass restoration tracking
    private readonly List<AppliedSurfaceOverride> _activeSurfaceOverrides = [];
    private readonly List<AppliedNextPassLink> _activeNextPasses = [];
    private readonly List<Node> _postProcessNodes = [];
    private readonly List<ShaderMaterial> _activePostProcessMaterials = [];
    private int _reloadGeneration;

    public CustomShaderStageController(SubViewport subViewport)
    {
        _subViewport = subViewport ?? throw new ArgumentNullException(nameof(subViewport));
        _postProcessLayer = new CanvasLayer
        {
            Name = "CustomPostProcessLayer",
            Layer = 10
        };
        _subViewport.AddChild(_postProcessLayer);
    }

    public static bool IsCustomShaderMaterial(Material? mat) =>
        mat is ShaderMaterial sm && sm.HasMeta(CustomShaderMetaKey);

    public CustomShaderRuntimeStatus? TryGetStatus(string shaderId)
    {
        return _statusById.TryGetValue(shaderId, out var status) ? status : null;
    }

    /// <summary>
    /// Forces external <c>.gdshader</c> files on disk to be re-read and recompiled on the next sync.
    /// </summary>
    public void ForceReloadShaderFiles()
    {
        _reloadGeneration++;
        _compiledById.Clear();
    }

    /// <summary>
    /// Compiles, validates, binds uniforms, and applies all custom shaders for the current <paramref name="project"/>
    /// and deterministic timeline <paramref name="timeSeconds"/>.
    /// Safe to invoke every frame (reuses compiled <see cref="ShaderMaterial"/>s and textures with minimal overhead).
    /// </summary>
    public void Apply(
        SceneProject? project,
        float timeSeconds,
        CharacterStageController? characterStage,
        PropStageController? propStage,
        SceneryStageController? sceneryStage,
        TimelineEvaluationSample? evaluationSample = null)
    {
        RestoreAll3DMaterials();

        if (project is null || project.CustomShaders.Count == 0)
        {
            ClearPostProcessNodes();
            _statusById.Clear();
            return;
        }

        // Remove stale compiled entries for deleted shaders.
        var activeIds = new HashSet<string>(project.CustomShaders.Select(s => s.ShaderId), StringComparer.Ordinal);
        foreach (var staleId in _compiledById.Keys.Where(id => !activeIds.Contains(id)).ToArray())
            _compiledById.Remove(staleId);
        foreach (var staleId in _statusById.Keys.Where(id => !activeIds.Contains(id)).ToArray())
            _statusById.Remove(staleId);

        var postProcessMaterials = new List<ShaderMaterial>();
        var audioLevels = evaluationSample?.AudioLevels ?? default;

        for (var i = 0; i < project.CustomShaders.Count; i++)
        {
            var attachment = project.CustomShaders[i];
            var entry = GetOrCompile(attachment);
            if (!attachment.Enabled || entry.Material is null || !entry.Status.IsCompiled)
                continue;

            IReadOnlyDictionary<string, float>? audioDeltas = null;
            evaluationSample?.ShaderUniformAudioDeltas.TryGetValue(attachment.ShaderId, out audioDeltas);

            BindUniforms(
                entry.Material,
                entry.Status.ParsedUniforms,
                attachment.UniformValues,
                audioDeltas,
                audioLevels,
                timeSeconds);

            if (attachment.TargetKind == CustomShaderTargetKind.Environment &&
                attachment.PassMode == CustomShaderPassMode.PostProcessScreen)
            {
                postProcessMaterials.Add(entry.Material);
                continue;
            }

            ApplyTo3DTarget(attachment, entry.Material, characterStage, propStage, sceneryStage);
        }

        SyncPostProcessLayer(postProcessMaterials);
    }

    /// <summary>
    /// Synchronizes the active full-screen post-processing stack into an external offscreen export
    /// <see cref="SubViewport"/> so <see cref="ModularRender.App.Export.DeterministicSceneRenderer"/>
    /// renders post-processing identically to the live viewport.
    /// </summary>
    public void SyncPostProcessToExternalViewport(SubViewport targetViewport)
    {
        ArgumentNullException.ThrowIfNull(targetViewport);

        const string exportLayerName = "ExportCustomPostProcessLayer";
        var existingLayer = targetViewport.GetNodeOrNull<CanvasLayer>(exportLayerName);
        if (_activePostProcessMaterials.Count == 0)
        {
            if (existingLayer is not null)
            {
                targetViewport.RemoveChild(existingLayer);
                existingLayer.QueueFree();
            }

            return;
        }

        if (existingLayer is null)
        {
            existingLayer = new CanvasLayer { Name = exportLayerName, Layer = 10 };
            targetViewport.AddChild(existingLayer);
        }

        var existingRects = new List<ColorRect>();
        foreach (var child in existingLayer.GetChildren())
        {
            if (child is ColorRect cr)
                existingRects.Add(cr);
        }

        var matches = existingRects.Count == _activePostProcessMaterials.Count;
        for (var i = 0; matches && i < existingRects.Count; i++)
        {
            if (!ReferenceEquals(existingRects[i].Material, _activePostProcessMaterials[i]))
                matches = false;
        }

        if (matches)
            return;

        foreach (var child in existingLayer.GetChildren())
        {
            existingLayer.RemoveChild(child);
            child.QueueFree();
        }

        for (var i = 0; i < _activePostProcessMaterials.Count; i++)
        {
            if (i > 0)
            {
                existingLayer.AddChild(new BackBufferCopy
                {
                    Name = $"ExportPostCopy_{i}",
                    CopyMode = BackBufferCopy.CopyModeEnum.Viewport
                });
            }

            var rect = new ColorRect
            {
                Name = $"ExportPostPass_{i}",
                MouseFilter = Control.MouseFilterEnum.Ignore,
                Color = Colors.White,
                Material = _activePostProcessMaterials[i]
            };
            rect.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            existingLayer.AddChild(rect);
        }
    }

    private CompiledShaderEntry GetOrCompile(CustomShaderAttachment attachment)
    {
        var (sourceCode, loadError) = ResolveShaderSource(attachment);
        var sourceKey = $"{_reloadGeneration}|{(int)attachment.PassMode}|{sourceCode}";

        if (_compiledById.TryGetValue(attachment.ShaderId, out var existing) &&
            string.Equals(existing.SourceKey, sourceKey, StringComparison.Ordinal))
        {
            _statusById[attachment.ShaderId] = existing.Status;
            return existing;
        }

        if (!string.IsNullOrEmpty(loadError))
        {
            var errStatus = new CustomShaderRuntimeStatus(
                attachment.ShaderId,
                IsCompiled: false,
                ShaderType: null,
                ErrorMessage: loadError,
                EffectiveSourceCode: string.Empty,
                ParsedUniforms: []);
            var errEntry = new CompiledShaderEntry(sourceKey, null, null, errStatus);
            _compiledById[attachment.ShaderId] = errEntry;
            _statusById[attachment.ShaderId] = errStatus;
            return errEntry;
        }

        var parsed = GdShaderUniformParser.Parse(sourceCode);
        var compatError = GdShaderUniformParser.ValidatePassModeCompatibility(parsed, attachment.PassMode);
        if (!string.IsNullOrEmpty(compatError))
        {
            var compatStatus = new CustomShaderRuntimeStatus(
                attachment.ShaderId,
                IsCompiled: false,
                ShaderType: parsed.ShaderType,
                ErrorMessage: compatError,
                EffectiveSourceCode: sourceCode,
                ParsedUniforms: parsed.Uniforms);
            var compatEntry = new CompiledShaderEntry(sourceKey, null, null, compatStatus);
            _compiledById[attachment.ShaderId] = compatEntry;
            _statusById[attachment.ShaderId] = compatStatus;
            return compatEntry;
        }

        var shader = new Shader { Code = sourceCode };
        var mat = new ShaderMaterial { Shader = shader };
        mat.SetMeta(CustomShaderMetaKey, attachment.ShaderId);

        var okStatus = new CustomShaderRuntimeStatus(
            attachment.ShaderId,
            IsCompiled: true,
            ShaderType: parsed.ShaderType,
            ErrorMessage: parsed.Warnings.Count > 0 ? string.Join("; ", parsed.Warnings) : null,
            EffectiveSourceCode: sourceCode,
            ParsedUniforms: parsed.Uniforms);
        var okEntry = new CompiledShaderEntry(sourceKey, shader, mat, okStatus);
        _compiledById[attachment.ShaderId] = okEntry;
        _statusById[attachment.ShaderId] = okStatus;
        return okEntry;
    }

    private static (string SourceCode, string? Error) ResolveShaderSource(CustomShaderAttachment attachment)
    {
        if (!string.IsNullOrWhiteSpace(attachment.InlineShaderCode))
            return (attachment.InlineShaderCode, null);

        if (!string.IsNullOrWhiteSpace(attachment.ShaderFilePath))
        {
            if (!File.Exists(attachment.ShaderFilePath))
                return (string.Empty, $"Shader file not found: '{attachment.ShaderFilePath}'.");

            try
            {
                return (File.ReadAllText(attachment.ShaderFilePath), null);
            }
            catch (Exception ex)
            {
                return (string.Empty, $"Failed to read shader file: {ex.Message}");
            }
        }

        return (string.Empty, "No shader source or file path configured.");
    }

    private void BindUniforms(
        ShaderMaterial mat,
        IReadOnlyList<ParsedShaderUniform> parsedUniforms,
        IReadOnlyDictionary<string, ShaderUniformValue>? overrides,
        IReadOnlyDictionary<string, float>? audioDeltas,
        EvaluatedAudioLevels audioLevels,
        float timeSeconds)
    {
        for (var i = 0; i < parsedUniforms.Count; i++)
        {
            var u = parsedUniforms[i];
            if (u.IsEngineScreenTexture)
                continue;

            if (u.IsTimelineTime)
            {
                mat.SetShaderParameter(u.Name, timeSeconds);
                continue;
            }

            float audioDelta = 0f;
            var hasAudioDelta = audioDeltas is not null &&
                                audioDeltas.TryGetValue(u.Name, out audioDelta) &&
                                float.IsFinite(audioDelta);

            if (!hasAudioDelta &&
                u.Type == ShaderUniformType.Float &&
                GdShaderUniformParser.TryGetAutoAudioChannel(u.Name, out var autoAudioMode))
            {
                var autoVal = autoAudioMode switch
                {
                    AudioReactiveMode.PeakAmplitude => audioLevels.Peak,
                    AudioReactiveMode.BeatPulse => audioLevels.BeatPulse,
                    _ => audioLevels.Rms
                };
                mat.SetShaderParameter(u.Name, autoVal);
                continue;
            }

            ShaderUniformValue? val = null;
            if (overrides is not null && overrides.TryGetValue(u.Name, out var ov))
                val = ov;
            else
                val = u.DefaultValue;

            if (val is null && !hasAudioDelta)
                continue;

            if (hasAudioDelta)
                val = ShaderUniformAudioModulator.Apply(u.Type, val, audioDelta);

            if (val is null)
                continue;

            switch (u.Type)
            {
                case ShaderUniformType.Float:
                    mat.SetShaderParameter(u.Name, val.FloatValue ?? 0f);
                    break;
                case ShaderUniformType.Int:
                    mat.SetShaderParameter(u.Name, val.IntValue ?? 0);
                    break;
                case ShaderUniformType.Bool:
                    mat.SetShaderParameter(u.Name, val.BoolValue ?? false);
                    break;
                case ShaderUniformType.Vec2:
                {
                    var v = val.VecValues;
                    mat.SetShaderParameter(u.Name, new Vector2(v is { Length: >= 1 } ? v[0] : 0f, v is { Length: >= 2 } ? v[1] : 0f));
                    break;
                }
                case ShaderUniformType.Vec3:
                {
                    var v = val.VecValues;
                    mat.SetShaderParameter(u.Name, new Vector3(
                        v is { Length: >= 1 } ? v[0] : 0f,
                        v is { Length: >= 2 } ? v[1] : 0f,
                        v is { Length: >= 3 } ? v[2] : 0f));
                    break;
                }
                case ShaderUniformType.Vec4:
                {
                    var v = val.VecValues;
                    mat.SetShaderParameter(u.Name, new Vector4(
                        v is { Length: >= 1 } ? v[0] : 0f,
                        v is { Length: >= 2 } ? v[1] : 0f,
                        v is { Length: >= 3 } ? v[2] : 0f,
                        v is { Length: >= 4 } ? v[3] : 1f));
                    break;
                }
                case ShaderUniformType.Color:
                {
                    var v = val.VecValues;
                    mat.SetShaderParameter(u.Name, new Color(
                        v is { Length: >= 1 } ? v[0] : 1f,
                        v is { Length: >= 2 } ? v[1] : 1f,
                        v is { Length: >= 3 } ? v[2] : 1f,
                        v is { Length: >= 4 } ? v[3] : 1f));
                    break;
                }
                case ShaderUniformType.Sampler2D:
                {
                    var tex = LoadCachedTexture(val.TexturePath);
                    if (tex is not null)
                        mat.SetShaderParameter(u.Name, tex);
                    else
                        mat.SetShaderParameter(u.Name, default);
                    break;
                }
            }
        }
    }

    private ImageTexture? LoadCachedTexture(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return null;

        try
        {
            var fullPath = Path.GetFullPath(path);
            var ticks = File.GetLastWriteTimeUtc(fullPath).Ticks;
            if (_textureCache.TryGetValue(fullPath, out var cached) &&
                cached.Ticks == ticks &&
                GodotObject.IsInstanceValid(cached.Texture))
            {
                return cached.Texture;
            }

            using var img = Image.LoadFromFile(fullPath);
            if (img is null || img.IsEmpty())
                return null;

            var tex = ImageTexture.CreateFromImage(img);
            _textureCache[fullPath] = (ticks, tex);
            return tex;
        }
        catch
        {
            return null;
        }
    }

    private void ApplyTo3DTarget(
        CustomShaderAttachment attachment,
        ShaderMaterial shaderMat,
        CharacterStageController? characterStage,
        PropStageController? propStage,
        SceneryStageController? sceneryStage)
    {
        var targets = new List<(MeshInstance3D Mesh, int SurfaceIndex)>();

        switch (attachment.TargetKind)
        {
            case CustomShaderTargetKind.Character:
            {
                var rig = characterStage?.TryGetRig(attachment.TargetId);
                if (rig is null)
                    return;

                if (!string.IsNullOrWhiteSpace(attachment.TargetMeshPart) && rig.MeshParts.Count > 0)
                {
                    for (var i = 0; i < rig.MeshParts.Count; i++)
                    {
                        var part = rig.MeshParts[i];
                        if (!string.Equals(part.PartName, attachment.TargetMeshPart, StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (!GodotObject.IsInstanceValid(part.MeshInstance) || part.MeshInstance.Mesh is null)
                            continue;

                        if (part.IsWholeMeshNode)
                        {
                            var sc = part.MeshInstance.Mesh.GetSurfaceCount();
                            for (var s = 0; s < sc; s++)
                                targets.Add((part.MeshInstance, s));
                        }
                        else
                        {
                            targets.Add((part.MeshInstance, part.SurfaceIndex));
                        }
                    }
                }
                else if (characterStage is not null)
                {
                    foreach (var (track, meshes, _) in characterStage.EnumerateActorMeshes())
                    {
                        if (!string.Equals(track.TrackId, attachment.TargetId, StringComparison.Ordinal))
                            continue;

                        CollectAllMeshSurfaces(meshes, targets);
                        break;
                    }
                }

                break;
            }

            case CustomShaderTargetKind.Prop:
            {
                if (propStage is not null && propStage.TryGetPropMeshes(attachment.TargetId, out var propMeshes))
                    CollectAllMeshSurfaces(propMeshes, targets);
                break;
            }

            case CustomShaderTargetKind.Scenery:
            {
                if (sceneryStage is not null && sceneryStage.TryGetSceneryMeshes(attachment.TargetId, out var sceneryMeshes))
                    CollectAllMeshSurfaces(sceneryMeshes, targets);
                break;
            }
        }

        if (targets.Count == 0)
            return;

        if (attachment.PassMode == CustomShaderPassMode.MaterialOverride)
        {
            for (var i = 0; i < targets.Count; i++)
            {
                var (meshInst, surfIdx) = targets[i];
                if (!GodotObject.IsInstanceValid(meshInst))
                    continue;

                var prevSurf = meshInst.GetSurfaceOverrideMaterial(surfIdx);
                if (LoadedCharacterRig.IsHiddenSurfaceMaterial(prevSurf))
                    continue;

                var prevWhole = meshInst.MaterialOverride;
                _activeSurfaceOverrides.Add(new AppliedSurfaceOverride(meshInst, surfIdx, prevSurf, prevWhole));

                if (prevWhole is not null)
                    meshInst.MaterialOverride = null;

                meshInst.SetSurfaceOverrideMaterial(surfIdx, shaderMat);
            }
        }
        else if (attachment.PassMode == CustomShaderPassMode.NextPassOverlay)
        {
            var touchedBaseMaterials = new HashSet<Material>();
            for (var i = 0; i < targets.Count; i++)
            {
                var (meshInst, surfIdx) = targets[i];
                if (!GodotObject.IsInstanceValid(meshInst))
                    continue;

                var surfOverride = meshInst.GetSurfaceOverrideMaterial(surfIdx);
                if (LoadedCharacterRig.IsHiddenSurfaceMaterial(surfOverride))
                    continue;

                var baseMat = surfOverride ?? meshInst.MaterialOverride ?? meshInst.Mesh?.SurfaceGetMaterial(surfIdx);
                if (baseMat is null || ReferenceEquals(baseMat, shaderMat))
                    continue;
                if (!touchedBaseMaterials.Add(baseMat))
                    continue;

                // Walk to the tail of the NextPass chain without creating cycles.
                var tail = baseMat;
                var guard = 0;
                var alreadyInChain = false;
                while (tail.NextPass is not null && guard++ < 8)
                {
                    if (ReferenceEquals(tail.NextPass, shaderMat))
                    {
                        alreadyInChain = true;
                        break;
                    }

                    tail = tail.NextPass;
                }

                if (alreadyInChain || ReferenceEquals(tail, shaderMat))
                    continue;

                _activeNextPasses.Add(new AppliedNextPassLink(tail, tail.NextPass));
                tail.NextPass = shaderMat;
            }
        }
    }

    private void RestoreAll3DMaterials()
    {
        for (var i = _activeNextPasses.Count - 1; i >= 0; i--)
        {
            var link = _activeNextPasses[i];
            if (GodotObject.IsInstanceValid(link.HostMaterial))
                link.HostMaterial.NextPass = link.OriginalNextPass;
        }
        _activeNextPasses.Clear();

        for (var i = _activeSurfaceOverrides.Count - 1; i >= 0; i--)
        {
            var ov = _activeSurfaceOverrides[i];
            if (!GodotObject.IsInstanceValid(ov.MeshInstance))
                continue;

            var curSurf = ov.MeshInstance.GetSurfaceOverrideMaterial(ov.SurfaceIndex);
            if (!LoadedCharacterRig.IsHiddenSurfaceMaterial(curSurf))
                ov.MeshInstance.SetSurfaceOverrideMaterial(ov.SurfaceIndex, ov.OriginalSurfaceOverride);

            if (ov.OriginalWholeMeshOverride is not null && ov.MeshInstance.MaterialOverride is null)
                ov.MeshInstance.MaterialOverride = ov.OriginalWholeMeshOverride;
        }
        _activeSurfaceOverrides.Clear();
    }

    private void SyncPostProcessLayer(List<ShaderMaterial> materials)
    {
        _activePostProcessMaterials.Clear();
        _activePostProcessMaterials.AddRange(materials);

        // Fast path: if the exact same ordered ShaderMaterials are already mounted, nothing to rebuild.
        var existingRects = 0;
        var matches = true;
        for (var i = 0; i < _postProcessNodes.Count; i++)
        {
            if (_postProcessNodes[i] is ColorRect cr)
            {
                if (existingRects >= materials.Count || !ReferenceEquals(cr.Material, materials[existingRects]))
                {
                    matches = false;
                    break;
                }

                existingRects++;
            }
        }

        if (matches && existingRects == materials.Count)
            return;

        ClearPostProcessNodes();

        for (var i = 0; i < materials.Count; i++)
        {
            if (i > 0)
            {
                var copy = new BackBufferCopy
                {
                    Name = $"PostProcessCopy_{i}",
                    CopyMode = BackBufferCopy.CopyModeEnum.Viewport
                };
                _postProcessLayer.AddChild(copy);
                _postProcessNodes.Add(copy);
            }

            var rect = new ColorRect
            {
                Name = $"PostProcessPass_{i}",
                MouseFilter = Control.MouseFilterEnum.Ignore,
                Color = Colors.White,
                Material = materials[i]
            };
            rect.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            _postProcessLayer.AddChild(rect);
            _postProcessNodes.Add(rect);
        }
    }

    private void ClearPostProcessNodes()
    {
        _activePostProcessMaterials.Clear();
        for (var i = 0; i < _postProcessNodes.Count; i++)
        {
            var n = _postProcessNodes[i];
            if (GodotObject.IsInstanceValid(n))
            {
                n.GetParent()?.RemoveChild(n);
                n.QueueFree();
            }
        }
        _postProcessNodes.Clear();
    }

    private static void CollectAllMeshSurfaces(
        IReadOnlyList<MeshInstance3D> meshes,
        List<(MeshInstance3D Mesh, int SurfaceIndex)> output)
    {
        for (var m = 0; m < meshes.Count; m++)
        {
            var mi = meshes[m];
            if (!GodotObject.IsInstanceValid(mi) || mi.Mesh is null)
                continue;

            var sc = mi.Mesh.GetSurfaceCount();
            for (var s = 0; s < sc; s++)
                output.Add((mi, s));
        }
    }

    private sealed record CompiledShaderEntry(
        string SourceKey,
        Shader? Shader,
        ShaderMaterial? Material,
        CustomShaderRuntimeStatus Status);

    private sealed record AppliedSurfaceOverride(
        MeshInstance3D MeshInstance,
        int SurfaceIndex,
        Material? OriginalSurfaceOverride,
        Material? OriginalWholeMeshOverride);

    private sealed record AppliedNextPassLink(
        Material HostMaterial,
        Material? OriginalNextPass);

    public void Dispose()
    {
        RestoreAll3DMaterials();
        ClearPostProcessNodes();

        foreach (var entry in _compiledById.Values)
        {
            if (entry.Material is not null)
            {
                entry.Material.Shader = null;
                entry.Material.Dispose();
            }
            entry.Shader?.Dispose();
        }
        _compiledById.Clear();
        _statusById.Clear();

        foreach (var (_, tex) in _textureCache.Values)
            tex.Dispose();
        _textureCache.Clear();
    }
}
