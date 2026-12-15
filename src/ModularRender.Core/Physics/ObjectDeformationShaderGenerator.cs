namespace ModularRender.Core.Physics;

/// <summary>
/// Generates the deterministic Godot 4 <c>spatial</c> <c>.gdshader</c> powering Step 5.2
/// vertex-displacement object deformation (couches, beds, cushions, and custom furniture props):
/// Gaussian crater indentation + volume-preserving surrounding rim bulge + analytical normal
/// perturbation, while preserving authored PBR textures, alpha cutout/blend, double-sided culling,
/// and Lookbook toon/clay styling.
/// </summary>
public static class ObjectDeformationShaderGenerator
{
    public const int MaxContactPoints = ObjectDeformationSettings.MaxShaderContactPoints;

    public static string BuildDeformationShaderCode(
        bool cullDisabled = false,
        bool alphaScissor = false,
        bool alphaBlend = false)
    {
        var renderModes = "diffuse_burley, specular_schlick_ggx";
        if (cullDisabled)
            renderModes += ", cull_disabled";

        var alphaSnippet = alphaScissor
            ? "\n    ALPHA = albedo.a;\n    ALPHA_SCISSOR_THRESHOLD = u_alpha_scissor_threshold;"
            : (alphaBlend ? "\n    ALPHA = albedo.a;" : string.Empty);

        return $$"""
            shader_type spatial;
            render_mode {{renderModes}};

            uniform vec4 u_albedo_color : source_color = vec4(0.55, 0.48, 0.44, 1.0);
            uniform bool u_has_albedo_texture = false;
            uniform sampler2D u_albedo_texture : source_color, filter_linear_mipmap, repeat_enable;
            uniform bool u_vertex_color_as_albedo = false;
            uniform vec3 u_uv1_scale = vec3(1.0);
            uniform vec3 u_uv1_offset = vec3(0.0);

            uniform float u_roughness : hint_range(0.0, 1.0) = 0.78;
            uniform bool u_has_roughness_texture = false;
            uniform sampler2D u_roughness_texture : hint_roughness_g, filter_linear_mipmap, repeat_enable;
            uniform vec4 u_roughness_channel = vec4(0.0, 1.0, 0.0, 0.0);

            uniform float u_metallic : hint_range(0.0, 1.0) = 0.02;
            uniform bool u_has_metallic_texture = false;
            uniform sampler2D u_metallic_texture : hint_default_white, filter_linear_mipmap, repeat_enable;
            uniform vec4 u_metallic_channel = vec4(0.0, 0.0, 1.0, 0.0);

            uniform bool u_has_normal_texture = false;
            uniform sampler2D u_normal_texture : hint_normal, filter_linear_mipmap, repeat_enable;
            uniform float u_normal_scale = 1.0;

            uniform bool u_emission_enabled = false;
            uniform vec4 u_emission_color : source_color = vec4(0.0, 0.0, 0.0, 1.0);
            uniform float u_emission_energy = 1.0;

            uniform float u_alpha_scissor_threshold = 0.5;
            uniform bool u_use_toon = false;
            uniform bool u_clay_override = false;

            uniform int u_contact_count = 0;
            uniform vec3 u_deform_dir = vec3(0.0, -1.0, 0.0);
            uniform float u_min_deform_height = 0.05;
            uniform float u_max_deform_height = 0.44;
            uniform vec4 u_contact_pos_depth[8];
            uniform vec4 u_contact_rad_bulge[8];

            void vertex() {
                if (u_contact_count > 0) {
                    vec3 down = normalize(u_deform_dir);
                    vec3 up = -down;
                    float h = dot(VERTEX, up);
                    float height_mask = smoothstep(u_min_deform_height, u_max_deform_height, h);

                    if (height_mask > 0.0001) {
                        float total_indent = 0.0;
                        vec3 normal_tilt = vec3(0.0);

                        for (int i = 0; i < 8; i++) {
                            if (i >= u_contact_count) {
                                break;
                            }
                            vec4 pd = u_contact_pos_depth[i];
                            vec4 rb = u_contact_rad_bulge[i];
                            float depth = pd.w;
                            if (depth <= 0.00001) {
                                continue;
                            }

                            vec3 rel = VERTEX - pd.xyz;
                            float axial = dot(rel, down);
                            vec3 radial = rel - down * axial;
                            float r_dist = length(radial);
                            float rad = max(rb.x, 0.02);
                            float u = r_dist / rad;
                            if (u >= 3.2) {
                                continue;
                            }

                            float crater = exp(-1.6 * u * u);
                            float rim_diff = (u - 1.35) / 0.40;
                            float rim = exp(-0.5 * rim_diff * rim_diff) * clamp(rb.y, 0.0, 1.0) * 0.42;
                            total_indent += (crater - rim) * depth * height_mask;

                            if (r_dist > 0.0001) {
                                vec3 r_dir = radial / r_dist;
                                float d_crater_dr = (-3.2 * u / rad) * crater;
                                float d_rim_dr = (-rim_diff / (0.40 * rad)) * rim;
                                float d_indent_dr = (d_crater_dr - d_rim_dr) * depth * height_mask;
                                normal_tilt += r_dir * (d_indent_dr * 0.70);
                            }
                        }

                        VERTEX += down * total_indent;
                        vec3 n = NORMAL + normal_tilt;
                        float n_len = length(n);
                        if (n_len > 0.0001) {
                            NORMAL = n / n_len;
                        }
                    }
                }
            }

            void fragment() {
                if (u_clay_override) {
                    ALBEDO = vec3(0.76, 0.74, 0.71);
                    ROUGHNESS = 0.86;
                    METALLIC = 0.0;
                } else {
                    vec2 base_uv = UV * u_uv1_scale.xy + u_uv1_offset.xy;
                    vec4 tex = u_has_albedo_texture ? texture(u_albedo_texture, base_uv) : vec4(1.0);
                    vec4 albedo = u_albedo_color * tex;
                    if (u_vertex_color_as_albedo) {
                        albedo *= COLOR;
                    }
                    ALBEDO = albedo.rgb;{{alphaSnippet}}

                    float rough_tex = u_has_roughness_texture ? dot(texture(u_roughness_texture, base_uv), u_roughness_channel) : 1.0;
                    ROUGHNESS = u_use_toon ? 0.92 : (u_roughness * rough_tex);
                    float metal_tex = u_has_metallic_texture ? dot(texture(u_metallic_texture, base_uv), u_metallic_channel) : 1.0;
                    METALLIC = u_use_toon ? 0.0 : (u_metallic * metal_tex);

                    if (u_has_normal_texture) {
                        NORMAL_MAP = texture(u_normal_texture, base_uv).rgb;
                        NORMAL_MAP_DEPTH = u_normal_scale;
                    }

                    if (u_emission_enabled) {
                        EMISSION = u_emission_color.rgb * u_emission_energy;
                    }
                }
            }

            void light() {
                float ndotl = max(dot(NORMAL, LIGHT), 0.0);
                if (u_use_toon) {
                    float band = smoothstep(0.08, 0.12, ndotl) * 0.65 + smoothstep(0.55, 0.60, ndotl) * 0.35;
                    DIFFUSE_LIGHT += ALBEDO * LIGHT_COLOR * ATTENUATION * (0.25 + 0.75 * band) / PI;
                } else {
                    DIFFUSE_LIGHT += ALBEDO * LIGHT_COLOR * ATTENUATION * ndotl / PI;
                }
            }
            """;
    }
}
