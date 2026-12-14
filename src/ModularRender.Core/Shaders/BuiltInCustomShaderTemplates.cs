using System;
using System.Collections.Generic;

namespace ModularRender.Core.Shaders;

/// <summary>
/// Built-in starter <c>.gdshader</c> template descriptor.
/// </summary>
public sealed record BuiltInShaderTemplate(
    string TemplateId,
    string DisplayName,
    CustomShaderPassMode DefaultPassMode,
    bool IsEnvironmentPostProcess,
    string ShaderCode);

/// <summary>
/// Curated built-in Godot 4 <c>.gdshader</c> templates for immediate authoring of custom outlines,
/// Fresnel rim lighting, holograms, deterministic animated liquid surfaces (foundation for Step 4.6),
/// and full-screen post-processing effects.
/// </summary>
public static class BuiltInCustomShaderTemplates
{
    public static IReadOnlyList<BuiltInShaderTemplate> All { get; } =
    [
        new BuiltInShaderTemplate(
            "fresnel_rim",
            "Fresnel Rim Glow",
            CustomShaderPassMode.NextPassOverlay,
            IsEnvironmentPostProcess: false,
            ShaderCode: """
                shader_type spatial;
                render_mode blend_add, depth_draw_never, unshaded, cull_back;

                uniform vec4 rim_color : source_color = vec4(0.30, 0.80, 1.0, 1.0);
                uniform float rim_power : hint_range(0.5, 8.0, 0.1) = 3.0;
                uniform float rim_intensity : hint_range(0.0, 4.0, 0.05) = 1.15;
                uniform float pulse_speed : hint_range(0.0, 10.0, 0.1) = 0.0;
                uniform float u_time = 0.0;

                void fragment() {
                    float ndotv = clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0);
                    float fresnel = pow(1.0 - ndotv, rim_power);
                    float pulse = pulse_speed > 0.01 ? (0.75 + 0.25 * sin(u_time * pulse_speed)) : 1.0;
                    ALBEDO = rim_color.rgb * rim_intensity * pulse;
                    ALPHA = clamp(fresnel * rim_color.a, 0.0, 1.0);
                }
                """),
        new BuiltInShaderTemplate(
            "ink_outline",
            "Custom Ink Outline",
            CustomShaderPassMode.NextPassOverlay,
            IsEnvironmentPostProcess: false,
            ShaderCode: """
                shader_type spatial;
                render_mode cull_front, unshaded;

                uniform vec4 outline_color : source_color = vec4(0.05, 0.05, 0.08, 1.0);
                uniform float outline_width : hint_range(0.0, 0.08, 0.001) = 0.012;

                void vertex() {
                    VERTEX += NORMAL * outline_width;
                }

                void fragment() {
                    ALBEDO = outline_color.rgb;
                    ALPHA = outline_color.a;
                }
                """),
        new BuiltInShaderTemplate(
            "hologram",
            "Hologram Scanlines",
            CustomShaderPassMode.MaterialOverride,
            IsEnvironmentPostProcess: false,
            ShaderCode: """
                shader_type spatial;
                render_mode blend_add, depth_draw_opaque, unshaded, cull_disabled;

                uniform vec4 holo_color : source_color = vec4(0.18, 0.88, 1.0, 0.85);
                uniform float scanline_density : hint_range(5.0, 120.0, 1.0) = 42.0;
                uniform float scanline_speed : hint_range(-10.0, 10.0, 0.1) = 2.5;
                uniform float fresnel_power : hint_range(0.5, 6.0, 0.1) = 2.2;
                uniform float brightness : hint_range(0.2, 4.0, 0.05) = 1.4;
                uniform float u_time = 0.0;

                varying vec3 world_pos;

                void vertex() {
                    world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
                }

                void fragment() {
                    float ndotv = abs(dot(normalize(NORMAL), normalize(VIEW)));
                    float edge = pow(1.0 - clamp(ndotv, 0.0, 1.0), fresnel_power);
                    float scan = 0.55 + 0.45 * sin((world_pos.y * scanline_density) - (u_time * scanline_speed * 4.0));
                    ALBEDO = holo_color.rgb * brightness * (0.45 + edge * 1.25);
                    ALPHA = clamp((0.25 + edge * 0.75) * scan * holo_color.a, 0.0, 1.0);
                }
                """),
        new BuiltInShaderTemplate(
            "liquid_water",
            "Animated Water / Liquid",
            CustomShaderPassMode.MaterialOverride,
            IsEnvironmentPostProcess: false,
            ShaderCode: """
                shader_type spatial;
                render_mode depth_draw_opaque, cull_back;

                uniform vec4 shallow_color : source_color = vec4(0.14, 0.62, 0.74, 0.88);
                uniform vec4 deep_color : source_color = vec4(0.03, 0.22, 0.38, 0.96);
                uniform float wave_amplitude : hint_range(0.0, 0.25, 0.005) = 0.035;
                uniform float wave_frequency : hint_range(0.5, 20.0, 0.25) = 4.5;
                uniform float wave_speed : hint_range(0.0, 8.0, 0.1) = 1.8;
                uniform float roughness : hint_range(0.02, 1.0, 0.02) = 0.08;
                uniform float u_time = 0.0;

                varying float v_wave_height;

                void vertex() {
                    float w1 = sin(VERTEX.x * wave_frequency + u_time * wave_speed);
                    float w2 = cos(VERTEX.z * wave_frequency * 1.15 - u_time * wave_speed * 0.85);
                    float h = (w1 + w2) * 0.5 * wave_amplitude;
                    VERTEX.y += h;
                    v_wave_height = h;
                }

                void fragment() {
                    float ndotv = clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0);
                    float fresnel = pow(1.0 - ndotv, 3.0);
                    float crest = clamp((v_wave_height / max(wave_amplitude, 0.001)) * 0.5 + 0.5, 0.0, 1.0);
                    vec3 base_col = mix(deep_color.rgb, shallow_color.rgb, clamp(crest * 0.65 + fresnel * 0.5, 0.0, 1.0));
                    ALBEDO = mix(base_col, vec3(0.92, 0.97, 1.0), smoothstep(0.82, 0.98, crest) * 0.35);
                    ROUGHNESS = roughness;
                    METALLIC = 0.05;
                    ALPHA = mix(deep_color.a, shallow_color.a, fresnel);
                }
                """),
        new BuiltInShaderTemplate(
            "post_vignette_grade",
            "Cinematic Vignette & Grade",
            CustomShaderPassMode.PostProcessScreen,
            IsEnvironmentPostProcess: true,
            ShaderCode: """
                shader_type canvas_item;

                uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_linear_mipmap;
                uniform float vignette_strength : hint_range(0.0, 1.5, 0.05) = 0.45;
                uniform float vignette_softness : hint_range(0.1, 1.5, 0.05) = 0.65;
                uniform float saturation : hint_range(0.0, 2.0, 0.05) = 1.08;
                uniform float contrast : hint_range(0.5, 2.0, 0.05) = 1.05;
                uniform vec4 tint_color : source_color = vec4(1.0, 0.98, 0.95, 1.0);

                void fragment() {
                    vec4 col = texture(screen_texture, SCREEN_UV);
                    vec3 rgb = col.rgb;
                    float luma = dot(rgb, vec3(0.2126, 0.7152, 0.0722));
                    rgb = mix(vec3(luma), rgb, saturation);
                    rgb = ((rgb - 0.5) * contrast) + 0.5;
                    rgb *= tint_color.rgb;
                    vec2 centered = SCREEN_UV - vec2(0.5);
                    float vig = smoothstep(0.75, 0.75 - vignette_softness, length(centered));
                    rgb *= mix(1.0 - clamp(vignette_strength, 0.0, 1.0), 1.0, vig);
                    COLOR = vec4(clamp(rgb, 0.0, 1.0), col.a);
                }
                """),
        new BuiltInShaderTemplate(
            "post_chromatic_grain",
            "Chromatic Aberration & Grain",
            CustomShaderPassMode.PostProcessScreen,
            IsEnvironmentPostProcess: true,
            ShaderCode: """
                shader_type canvas_item;

                uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_linear_mipmap;
                uniform float aberration_amount : hint_range(0.0, 0.02, 0.0005) = 0.003;
                uniform float grain_intensity : hint_range(0.0, 0.25, 0.005) = 0.04;
                uniform float u_time = 0.0;

                float hash12(vec2 p) {
                    vec3 p3 = fract(vec3(p.xyx) * 0.1031);
                    p3 += dot(p3, p3.yzx + 33.33);
                    return fract((p3.x + p3.y) * p3.z);
                }

                void fragment() {
                    vec2 dir = SCREEN_UV - vec2(0.5);
                    float r = texture(screen_texture, SCREEN_UV + dir * aberration_amount).r;
                    float g = texture(screen_texture, SCREEN_UV).g;
                    float b = texture(screen_texture, SCREEN_UV - dir * aberration_amount).b;
                    vec3 rgb = vec3(r, g, b);
                    float noise = (hash12(SCREEN_UV * 1024.0 + vec2(u_time * 37.0, u_time * 19.0)) - 0.5) * 2.0;
                    rgb += noise * grain_intensity;
                    COLOR = vec4(clamp(rgb, 0.0, 1.0), 1.0);
                }
                """),
        new BuiltInShaderTemplate(
            "post_posterize_crt",
            "Stylized Posterize / Scanlines",
            CustomShaderPassMode.PostProcessScreen,
            IsEnvironmentPostProcess: true,
            ShaderCode: """
                shader_type canvas_item;

                uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_linear_mipmap;
                uniform float color_levels : hint_range(2.0, 32.0, 1.0) = 8.0;
                uniform float scanline_strength : hint_range(0.0, 0.6, 0.02) = 0.15;
                uniform float scanline_count : hint_range(60.0, 720.0, 10.0) = 240.0;

                void fragment() {
                    vec4 col = texture(screen_texture, SCREEN_UV);
                    float lv = max(2.0, floor(color_levels));
                    vec3 rgb = floor(col.rgb * lv + 0.5) / lv;
                    float scan = 1.0 - (scanline_strength * (0.5 + 0.5 * sin(SCREEN_UV.y * scanline_count * 3.14159)));
                    COLOR = vec4(rgb * scan, col.a);
                }
                """)
    ];

    public static IReadOnlyList<BuiltInShaderTemplate> GetForTarget(CustomShaderTargetKind targetKind)
    {
        var wantPost = targetKind == CustomShaderTargetKind.Environment;
        var list = new List<BuiltInShaderTemplate>();
        for (var i = 0; i < All.Count; i++)
        {
            if (All[i].IsEnvironmentPostProcess == wantPost)
                list.Add(All[i]);
        }

        return list;
    }

    public static BuiltInShaderTemplate? FindById(string? templateId)
    {
        if (string.IsNullOrWhiteSpace(templateId))
            return null;

        for (var i = 0; i < All.Count; i++)
        {
            if (string.Equals(All[i].TemplateId, templateId, StringComparison.OrdinalIgnoreCase))
                return All[i];
        }

        return null;
    }
}
