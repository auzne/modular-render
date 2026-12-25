using System;
using System.Collections.Generic;
using System.IO;
using ModularRender.Core.Commands;
using ModularRender.Core.Interactions;
using ModularRender.Core.Packs;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Packaging;

/// <summary>
/// Pure-C# undoable file-relinking service backing Project Doctor's one-click "Relink File..." quick-fix.
/// Replaces every matching broken asset, skybox, LUT, shader, texture, audio, lip-sync, or liquid-cache
/// path across a <see cref="SceneProject"/> in a single atomic <see cref="CompositeCommand"/>.
/// </summary>
public static class ProjectAssetRelinker
{
    public static CompositeCommand? BuildRelinkCommand(
        SceneProject project,
        string brokenPath,
        string replacementPath,
        out int updatedReferenceCount,
        MultiPackAssetResolver? assetResolver = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(brokenPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(replacementPath);

        var commands = new List<IEditCommand>();
        var targetNorm = NormalizePath(brokenPath);
        var normalizedNew = NormalizePath(replacementPath);
        var refsUpdated = 0;

        bool Matches(string? candidate, string? packId = null)
        {
            if (string.IsNullOrWhiteSpace(candidate))
                return false;

            if (string.Equals(candidate, brokenPath, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(NormalizePath(candidate), targetNorm, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (assetResolver is not null &&
                assetResolver.TryResolveFilePath(packId, candidate, out var resolved) &&
                !string.IsNullOrWhiteSpace(resolved) &&
                string.Equals(NormalizePath(resolved), targetNorm, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        // 1. Character tracks
        foreach (var ct in project.CharacterTracks)
        {
            if (Matches(ct.CharacterAssetPath, ct.PackId))
            {
                commands.Add(new UpdateCharacterTrackCommand(project, ct with
                {
                    CharacterAssetPath = normalizedNew,
                    PackId = null
                }));
                refsUpdated++;
            }
        }

        // 2. Props (custom mesh & baked liquid cache)
        foreach (var prop in project.Props)
        {
            var nextProp = prop;
            var changed = false;

            if (Matches(prop.CustomAssetPath))
            {
                nextProp = nextProp with { CustomAssetPath = normalizedNew };
                changed = true;
                refsUpdated++;
            }

            if (prop.Kind == ScenePropKind.LiquidCache &&
                prop.LiquidCache is not null &&
                Matches(prop.LiquidCache.SourcePath))
            {
                nextProp = nextProp with
                {
                    LiquidCache = prop.LiquidCache with { SourcePath = normalizedNew }
                };
                changed = true;
                refsUpdated++;
            }

            if (changed)
                commands.Add(new UpdateScenePropCommand(project, nextProp));
        }

        // 3. Sceneries
        foreach (var sc in project.Sceneries)
        {
            if (Matches(sc.AssetPath, sc.PackId))
            {
                commands.Add(new UpdateSceneSceneryCommand(project, sc with
                {
                    AssetPath = normalizedNew,
                    PackId = null
                }));
                refsUpdated++;
            }
        }

        // 4. Environment Track (custom skybox & Post-FX .cube LUT)
        var env = project.EnvironmentTrack;
        var nextEnv = env;
        var envChanged = false;

        if (Matches(env.CustomSkyboxPath))
        {
            nextEnv = nextEnv with { CustomSkyboxPath = normalizedNew };
            envChanged = true;
            refsUpdated++;
        }

        if (env.PostFx is not null && Matches(env.PostFx.LutFilePath))
        {
            nextEnv = nextEnv with
            {
                PostFx = env.PostFx with { LutFilePath = normalizedNew }
            };
            envChanged = true;
            refsUpdated++;
        }

        if (envChanged)
            commands.Add(new UpdateEnvironmentTrackCommand(project, nextEnv));

        // 5. Environment Cues (skybox & LUT overrides)
        foreach (var cue in env.Cues)
        {
            var nextCue = cue;
            var cueChanged = false;

            if (Matches(cue.CustomSkyboxPathOverride))
            {
                nextCue = nextCue with { CustomSkyboxPathOverride = normalizedNew };
                cueChanged = true;
                refsUpdated++;
            }

            if (Matches(cue.LutFilePathOverride))
            {
                nextCue = nextCue with { LutFilePathOverride = normalizedNew };
                cueChanged = true;
                refsUpdated++;
            }

            if (cueChanged)
                commands.Add(new UpdateEnvironmentCueCommand(project, nextCue));
        }

        // 6. Custom Shaders (.gdshader file & sampler2D texture uniforms)
        foreach (var shader in project.CustomShaders)
        {
            var nextShader = shader;
            var shaderChanged = false;

            if (Matches(shader.ShaderFilePath))
            {
                nextShader = nextShader with { ShaderFilePath = normalizedNew };
                shaderChanged = true;
                refsUpdated++;
            }

            if (shader.UniformValues is { Count: > 0 })
            {
                Dictionary<string, ShaderUniformValue>? updatedUniforms = null;
                foreach (var (uName, uVal) in shader.UniformValues)
                {
                    if (uVal.Type == ShaderUniformType.Sampler2D && Matches(uVal.TexturePath))
                    {
                        updatedUniforms ??= new Dictionary<string, ShaderUniformValue>(shader.UniformValues, StringComparer.Ordinal);
                        updatedUniforms[uName] = uVal with { TexturePath = normalizedNew };
                        refsUpdated++;
                    }
                }

                if (updatedUniforms is not null)
                {
                    nextShader = nextShader with { UniformValues = updatedUniforms };
                    shaderChanged = true;
                }
            }

            if (shaderChanged)
                commands.Add(new UpdateCustomShaderCommand(project, nextShader));
        }

        // 7. Audio Tracks (audio clip & Rhubarb lip-sync JSON)
        foreach (var audioTrack in project.AudioTracks)
        {
            foreach (var clip in audioTrack.Clips)
            {
                var nextClip = clip;
                var clipChanged = false;

                if (Matches(clip.AssetPath, "builtin_starter"))
                {
                    nextClip = nextClip with { AssetPath = normalizedNew };
                    clipChanged = true;
                    refsUpdated++;
                }

                if (Matches(clip.LipSyncDataPath, "builtin_starter"))
                {
                    nextClip = nextClip with { LipSyncDataPath = normalizedNew };
                    clipChanged = true;
                    refsUpdated++;
                }

                if (clipChanged)
                    commands.Add(new UpdateAudioClipCommand(project, audioTrack.TrackId, nextClip));
            }
        }

        updatedReferenceCount = refsUpdated;
        if (commands.Count == 0)
            return null;

        var fileName = Path.GetFileName(normalizedNew);
        return new CompositeCommand($"Relink missing file to '{fileName}'", commands);
    }

    /// <summary>
    /// Suggests Godot <c>FileDialog.Filters</c> entries matching a broken <see cref="ProjectHealthIssue"/>.
    /// </summary>
    public static string[] GetSuggestedFileFilters(ProjectHealthIssue issue)
    {
        ArgumentNullException.ThrowIfNull(issue);

        if (string.Equals(issue.Code, "MISSING_SKYBOX", StringComparison.Ordinal))
            return ["*.hdr, *.exr ; HDRI / EXR Skyboxes", "*.png, *.jpg, *.jpeg ; Equirectangular Images", "* ; All Files"];

        if (string.Equals(issue.Code, "MISSING_LUT", StringComparison.Ordinal))
            return ["*.cube ; Color Grading LUT (.cube)", "* ; All Files"];

        var ext = Path.GetExtension(issue.QuickFixTargetId ?? issue.TargetPathOrId ?? string.Empty).ToLowerInvariant();
        return ext switch
        {
            ".hdr" or ".exr" => ["*.hdr, *.exr ; HDRI / EXR Skyboxes", "*.png, *.jpg, *.jpeg ; Equirectangular Images", "* ; All Files"],
            ".cube" => ["*.cube ; Color Grading LUT (.cube)", "* ; All Files"],
            ".gdshader" => ["*.gdshader ; Godot Shader (.gdshader)", "* ; All Files"],
            ".wav" or ".ogg" or ".mp3" or ".flac" => ["*.wav, *.ogg, *.mp3, *.flac ; Audio Files", "* ; All Files"],
            ".json" => ["*.json ; Lip-Sync / Data JSON", "* ; All Files"],
            ".glb" or ".gltf" or ".vrm" or ".fbx" or ".pmx" or ".pmd" or ".dae" =>
                ["*.glb, *.gltf, *.vrm, *.fbx, *.pmx, *.pmd, *.dae ; 3D Assets", "* ; All Files"],
            ".abc" or ".obj" => ["*.abc, *.glb, *.gltf, *.obj ; Liquid Cache / 3D Mesh", "* ; All Files"],
            ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".tga" =>
                ["*.png, *.jpg, *.jpeg, *.webp, *.bmp, *.tga ; Image Textures", "* ; All Files"],
            _ => ["* ; All Files"]
        };
    }

    private static string NormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path.Trim());
        }
        catch
        {
            return path.Trim();
        }
    }
}
