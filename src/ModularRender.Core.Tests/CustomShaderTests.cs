using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularRender.Core.Commands;
using ModularRender.Core.Packaging;
using ModularRender.Core.Packs;
using ModularRender.Core.Shaders;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class CustomShaderTests
{
    [Fact]
    public void GdShaderUniformParser_ParsesTypesHintsDefaultsCommentsAndPassCompatibility()
    {
        const string source = """
            // Leading comment with fake uniform float ignored_a = 1.0;
            shader_type spatial;
            /* Block comment
               uniform vec4 ignored_b : source_color = vec4(1.0);
            */
            uniform vec4 tint : source_color = vec4(0.2, 0.5, 0.8, 0.9);
            uniform vec3 rim_rgb : source_color = vec3(0.75);
            uniform float intensity : hint_range(0.0, 5.0, 0.1) = 1.5;
            uniform int steps : hint_range(1, 16) = 4;
            uniform bool invert = true;
            uniform vec2 tiling = vec2(2.0, -3.5);
            uniform vec3 offset_dir = vec3(0.0, 1.0, 0.0);
            uniform vec4 weights = vec4(1.0, 2.0, 3.0, 4.0);
            uniform sampler2D detail_tex : source_color, filter_linear_mipmap;
            uniform sampler2D screen_tex : hint_screen_texture;
            uniform float u_time = 0.0;

            void fragment() {}
            """;

        var parsed = GdShaderUniformParser.Parse(source);
        Assert.Equal("spatial", parsed.ShaderType);
        Assert.True(parsed.IsSpatial);
        Assert.False(parsed.IsCanvasItem);
        Assert.Empty(parsed.Warnings);
        Assert.Null(GdShaderUniformParser.ValidatePassModeCompatibility(parsed, CustomShaderPassMode.MaterialOverride));
        Assert.Null(GdShaderUniformParser.ValidatePassModeCompatibility(parsed, CustomShaderPassMode.NextPassOverlay));
        Assert.NotNull(GdShaderUniformParser.ValidatePassModeCompatibility(parsed, CustomShaderPassMode.PostProcessScreen));

        Assert.DoesNotContain(parsed.Uniforms, u => u.Name is "ignored_a" or "ignored_b");
        Assert.Equal(11, parsed.Uniforms.Count);

        var tint = parsed.Uniforms.Single(u => u.Name == "tint");
        Assert.Equal(ShaderUniformType.Color, tint.Type);
        Assert.Equal([0.2f, 0.5f, 0.8f, 0.9f], tint.DefaultValue!.VecValues!);

        var rimRgb = parsed.Uniforms.Single(u => u.Name == "rim_rgb");
        Assert.Equal(ShaderUniformType.Color, rimRgb.Type);
        Assert.Equal([0.75f, 0.75f, 0.75f, 1.0f], rimRgb.DefaultValue!.VecValues!);

        var intensity = parsed.Uniforms.Single(u => u.Name == "intensity");
        Assert.Equal(ShaderUniformType.Float, intensity.Type);
        Assert.Equal(0.0f, intensity.RangeMin);
        Assert.Equal(5.0f, intensity.RangeMax);
        Assert.Equal(0.1f, intensity.RangeStep);
        Assert.Equal(1.5f, intensity.DefaultValue!.FloatValue);

        var steps = parsed.Uniforms.Single(u => u.Name == "steps");
        Assert.Equal(ShaderUniformType.Int, steps.Type);
        Assert.Equal(4, steps.DefaultValue!.IntValue);

        var invert = parsed.Uniforms.Single(u => u.Name == "invert");
        Assert.Equal(ShaderUniformType.Bool, invert.Type);
        Assert.True(invert.DefaultValue!.BoolValue);

        var tiling = parsed.Uniforms.Single(u => u.Name == "tiling");
        Assert.Equal(ShaderUniformType.Vec2, tiling.Type);
        Assert.Equal([2.0f, -3.5f], tiling.DefaultValue!.VecValues!);

        var detailTex = parsed.Uniforms.Single(u => u.Name == "detail_tex");
        Assert.Equal(ShaderUniformType.Sampler2D, detailTex.Type);
        Assert.False(detailTex.IsEngineScreenTexture);

        var screenTex = parsed.Uniforms.Single(u => u.Name == "screen_tex");
        Assert.True(screenTex.IsEngineScreenTexture);

        var uTime = parsed.Uniforms.Single(u => u.Name == "u_time");
        Assert.True(uTime.IsTimelineTime);
    }

    [Fact]
    public void BuiltInCustomShaderTemplates_AllParseCleanlyAndMatchDefaultPassModes()
    {
        Assert.True(BuiltInCustomShaderTemplates.All.Count >= 6);
        Assert.NotEmpty(BuiltInCustomShaderTemplates.GetForTarget(CustomShaderTargetKind.Character));
        Assert.NotEmpty(BuiltInCustomShaderTemplates.GetForTarget(CustomShaderTargetKind.Environment));

        foreach (var tpl in BuiltInCustomShaderTemplates.All)
        {
            var doc = GdShaderUniformParser.Parse(tpl.ShaderCode);
            Assert.Empty(doc.Warnings);
            Assert.Null(GdShaderUniformParser.ValidatePassModeCompatibility(doc, tpl.DefaultPassMode));
            Assert.NotEmpty(doc.Uniforms);
        }
    }

    [Fact]
    public void CustomShaders_JsonRoundTripValidationAndUndoRedoCommandsWork()
    {
        var project = new SceneProject("shader_proj", "Shader Test");
        var history = new CommandHistory();

        var rimTpl = BuiltInCustomShaderTemplates.FindById("fresnel_rim")!;
        var postTpl = BuiltInCustomShaderTemplates.FindById("post_vignette_grade")!;

        var charShader = new CustomShaderAttachment
        {
            ShaderId = "sh_char_1",
            DisplayName = "Hair Rim",
            TargetKind = CustomShaderTargetKind.Character,
            TargetId = "char_lead",
            TargetMeshPart = "Hair",
            PassMode = CustomShaderPassMode.NextPassOverlay,
            Enabled = true,
            InlineShaderCode = rimTpl.ShaderCode,
            UniformValues = new Dictionary<string, ShaderUniformValue>(StringComparer.Ordinal)
            {
                ["rim_intensity"] = ShaderUniformValue.FromFloat(2.4f),
                ["rim_color"] = ShaderUniformValue.FromColor(1f, 0.25f, 0.6f, 1f)
            }
        };

        var postShader = new CustomShaderAttachment
        {
            ShaderId = "sh_env_1",
            DisplayName = "Cinematic Grade",
            TargetKind = CustomShaderTargetKind.Environment,
            TargetId = "environment",
            PassMode = CustomShaderPassMode.PostProcessScreen,
            Enabled = true,
            InlineShaderCode = postTpl.ShaderCode,
            UniformValues = new Dictionary<string, ShaderUniformValue>(StringComparer.Ordinal)
            {
                ["vignette_strength"] = ShaderUniformValue.FromFloat(0.65f)
            }
        };

        history.Execute(new AddCustomShaderCommand(project, charShader), allowMerge: false);
        history.Execute(new AddCustomShaderCommand(project, postShader), allowMerge: false);
        Assert.Equal(2, project.CustomShaders.Count);
        Assert.Single(project.GetCustomShadersForTarget(CustomShaderTargetKind.Character, "char_lead"));
        Assert.Single(project.GetCustomShadersForTarget(CustomShaderTargetKind.Environment, "environment"));
        Assert.Empty(project.Validate());

        // Coalesced UpdateCustomShaderCommand
        history.Execute(new UpdateCustomShaderCommand(project, charShader with { DisplayName = "Hair Rim v2" }), allowMerge: true);
        history.Execute(new UpdateCustomShaderCommand(project, charShader with { DisplayName = "Hair Rim v3" }), allowMerge: true);
        Assert.Equal("Hair Rim v3", project.TryGetCustomShader("sh_char_1")!.DisplayName);

        history.Undo();
        Assert.Equal("Hair Rim", project.TryGetCustomShader("sh_char_1")!.DisplayName);
        history.Redo();
        Assert.Equal("Hair Rim v3", project.TryGetCustomShader("sh_char_1")!.DisplayName);

        // JSON round-trip
        var restored = SceneProject.FromJson(project.ToJson());
        Assert.Equal(2, restored.CustomShaders.Count);
        var restoredChar = restored.TryGetCustomShader("sh_char_1");
        Assert.NotNull(restoredChar);
        Assert.Equal("Hair", restoredChar!.TargetMeshPart);
        Assert.Equal(2.4f, restoredChar.UniformValues["rim_intensity"].FloatValue!.Value, precision: 3);
        Assert.Equal([1f, 0.25f, 0.6f, 1f], restoredChar.UniformValues["rim_color"].VecValues!);

        // Remove + Undo
        history.Execute(new RemoveCustomShaderCommand(project, "sh_env_1"), allowMerge: false);
        Assert.Single(project.CustomShaders);
        history.Undo();
        Assert.Equal(2, project.CustomShaders.Count);

        // Invalid attachment caught by Validate
        var invalid = charShader with { TargetKind = CustomShaderTargetKind.Environment, PassMode = CustomShaderPassMode.MaterialOverride };
        Assert.NotEmpty(invalid.Validate());
    }

    [Fact]
    public void ProjectPackager_BundlesAndRemapsExternalGdShaderAndSampler2DTexture_AndFilesInventoryListsThem()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"mr_shader_pkg_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            var shaderFile = Path.Combine(tempRoot, "custom_glow.gdshader");
            var texFile = Path.Combine(tempRoot, "noise_mask.png");
            var archiveFile = Path.Combine(tempRoot, "scene_with_shaders.mrender");
            var extractCache = Path.Combine(tempRoot, "extract");

            File.WriteAllText(shaderFile, """
                shader_type spatial;
                uniform sampler2D mask_tex : source_color;
                uniform float strength = 1.0;
                void fragment() { ALBEDO = texture(mask_tex, UV).rgb * strength; }
                """);
            File.WriteAllBytes(texFile, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

            var project = new SceneProject("pkg_shader_scene", "Shader Bundling Test");
            project.AddCustomShader(new CustomShaderAttachment
            {
                ShaderId = "sh_ext_1",
                DisplayName = "Custom Glow",
                TargetKind = CustomShaderTargetKind.Prop,
                TargetId = "prop_1",
                PassMode = CustomShaderPassMode.MaterialOverride,
                ShaderFilePath = shaderFile,
                UniformValues = new Dictionary<string, ShaderUniformValue>(StringComparer.Ordinal)
                {
                    ["mask_tex"] = ShaderUniformValue.FromTexture(texFile)
                }
            });

            var library = new AnimationLibrary();
            var resolver = new MultiPackAssetResolver();

            // Verify ProjectFileInventory lists both shader & texture under Shaders category
            var inventory = ProjectFileInventory.Collect(project, library, resolver, archiveFile);
            var shaderEntries = inventory.GetByCategory(ProjectFileCategory.Shaders);
            Assert.Equal(2, shaderEntries.Count);
            Assert.All(shaderEntries, e => Assert.True(e.Exists));

            // Save .mrender archive
            var saveResult = ProjectPackager.SaveToArchive(project, archiveFile, library, resolver);
            Assert.Contains(saveResult.PackageManifest.EmbeddedAssets, a => a.AssetKind == "shaders");
            Assert.Contains(saveResult.PackageManifest.EmbeddedAssets, a => a.AssetKind == "shader_textures");

            // Delete original external files to verify self-contained extraction + path remapping
            File.Delete(shaderFile);
            File.Delete(texFile);

            var loadResult = ProjectPackager.LoadFromArchive(archiveFile, library, resolver, extractCache);
            Assert.True(loadResult.IsSuccess);
            var loadedShader = loadResult.Project!.TryGetCustomShader("sh_ext_1");
            Assert.NotNull(loadedShader);
            Assert.NotEqual(shaderFile, loadedShader!.ShaderFilePath);
            Assert.True(File.Exists(loadedShader.ShaderFilePath));
            Assert.Contains("uniform sampler2D mask_tex", File.ReadAllText(loadedShader.ShaderFilePath!));

            var remappedTex = loadedShader.UniformValues["mask_tex"].TexturePath;
            Assert.NotEqual(texFile, remappedTex);
            Assert.True(File.Exists(remappedTex));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }
}
