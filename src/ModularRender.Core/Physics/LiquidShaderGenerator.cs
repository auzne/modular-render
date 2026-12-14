namespace ModularRender.Core.Physics;

/// <summary>
/// Generates the deterministic Godot 4 <c>spatial</c> <c>.gdshader</c> powering Step 4.6
/// <see cref="LiquidSurfaceSettings"/> props: 4-wave directional Gerstner displacement with
/// analytical surface normals, deterministic character-proximity expanding wake ripples,
/// Fresnel shallow/deep absorption, crest whitecap foam, stylized cel shading mode, and magma emission.
/// </summary>
public static class LiquidShaderGenerator
{
    public const int MaxRippleSources = 8;

    public static string BuildLiquidSurfaceShaderCode() => """
        shader_type spatial;
        render_mode cull_disabled, depth_draw_opaque, blend_mix;

        uniform float u_time = 0.0;
        uniform float wave_amplitude : hint_range(0.0, 2.0, 0.005) = 0.045;
        uniform float wave_frequency : hint_range(0.1, 20.0, 0.05) = 2.4;
        uniform float wave_speed : hint_range(0.0, 10.0, 0.05) = 1.45;
        uniform float wave_steepness : hint_range(0.0, 1.0, 0.02) = 0.32;

        uniform vec4 shallow_color : source_color = vec4(0.24, 0.76, 0.88, 0.78);
        uniform vec4 deep_color : source_color = vec4(0.05, 0.28, 0.48, 0.92);
        uniform vec4 foam_color : source_color = vec4(0.92, 0.97, 1.0, 1.0);

        uniform float opacity : hint_range(0.05, 1.0, 0.01) = 0.84;
        uniform float roughness_value : hint_range(0.0, 1.0, 0.01) = 0.08;
        uniform float foam_threshold : hint_range(0.0, 1.0, 0.01) = 0.68;
        uniform float foam_intensity : hint_range(0.0, 1.5, 0.02) = 0.50;
        uniform float emission_strength : hint_range(0.0, 20.0, 0.05) = 0.0;
        uniform bool stylized_cel = false;
        uniform bool clay_override = false;

        uniform bool ripples_enabled = true;
        uniform float ripple_strength : hint_range(0.0, 0.5, 0.005) = 0.045;
        uniform float ripple_radius : hint_range(0.1, 5.0, 0.05) = 0.90;
        uniform int ripple_count = 0;
        uniform vec4 ripple_points[8];

        varying float v_crest;
        varying float v_ripple_foam;

        vec3 eval_gerstner(vec2 xz, vec2 dir, float freq, float amp, float steep, float spd, float t, inout vec3 tangent, inout vec3 binormal) {
            float k = freq;
            float phase = dot(dir, xz) * k + t * spd;
            float s = sin(phase);
            float c = cos(phase);
            float q = clamp(steep, 0.0, 0.95) / max(k * max(amp, 0.0001) * 4.0, 0.25);
            float qa = q * amp;

            tangent += vec3(
                -dir.x * dir.x * (qa * k * s),
                dir.x * (amp * k * c),
                -dir.x * dir.y * (qa * k * s)
            );
            binormal += vec3(
                -dir.x * dir.y * (qa * k * s),
                dir.y * (amp * k * c),
                -dir.y * dir.y * (qa * k * s)
            );
            return vec3(dir.x * qa * c, amp * s, dir.y * qa * c);
        }

        void vertex() {
            vec3 world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
            vec2 p = world_pos.xz;
            vec3 tangent = vec3(1.0, 0.0, 0.0);
            vec3 binormal = vec3(0.0, 0.0, 1.0);
            vec3 disp = vec3(0.0);

            if (wave_amplitude > 0.0001) {
                disp += eval_gerstner(p, normalize(vec2(1.0, 0.35)), wave_frequency * 1.00, wave_amplitude * 0.44, wave_steepness, wave_speed * 1.00, u_time, tangent, binormal);
                disp += eval_gerstner(p, normalize(vec2(-0.62, 0.78)), wave_frequency * 1.37, wave_amplitude * 0.28, wave_steepness * 0.85, wave_speed * 1.24, u_time, tangent, binormal);
                disp += eval_gerstner(p, normalize(vec2(0.28, -0.96)), wave_frequency * 2.05, wave_amplitude * 0.17, wave_steepness * 0.70, wave_speed * 1.62, u_time, tangent, binormal);
                disp += eval_gerstner(p, normalize(vec2(-0.88, -0.46)), wave_frequency * 3.15, wave_amplitude * 0.11, wave_steepness * 0.50, wave_speed * 2.05, u_time, tangent, binormal);
            }

            float ripple_h = 0.0;
            float ripple_foam_acc = 0.0;
            if (ripples_enabled && ripple_count > 0 && ripple_strength > 0.0001) {
                float rad = max(ripple_radius, 0.1);
                for (int i = 0; i < 8; i++) {
                    if (i >= ripple_count) {
                        break;
                    }
                    vec4 rp = ripple_points[i];
                    float dy = abs(world_pos.y - rp.y);
                    float y_atten = clamp(1.0 - (dy / 1.35), 0.0, 1.0);
                    if (y_atten <= 0.001) {
                        continue;
                    }
                    vec2 diff = p - rp.xz;
                    float dist = length(diff);
                    float falloff = exp(-dist / rad) * y_atten * rp.w;
                    float r_phase = (dist * 11.5) - (u_time * max(wave_speed * 3.2, 2.5));
                    float wave_v = sin(r_phase) * ripple_strength * falloff;
                    ripple_h += wave_v;
                    ripple_foam_acc += smoothstep(0.22, 0.85, falloff) * (0.5 + 0.5 * cos(r_phase));

                    if (dist > 0.001) {
                        vec2 dir2 = diff / dist;
                        float slope = cos(r_phase) * 11.5 * ripple_strength * falloff;
                        tangent.y += dir2.x * slope * 0.45;
                        binormal.y += dir2.y * slope * 0.45;
                    }
                }
            }

            VERTEX.x += disp.x;
            VERTEX.y += disp.y + ripple_h;
            VERTEX.z += disp.z;
            NORMAL = normalize(cross(binormal, tangent));

            float max_amp = max(wave_amplitude, 0.001);
            v_crest = clamp(((disp.y + ripple_h) / max_amp) * 0.5 + 0.5, 0.0, 1.0);
            v_ripple_foam = clamp(ripple_foam_acc, 0.0, 1.0);
        }

        void fragment() {
            if (clay_override) {
                ALBEDO = vec3(0.76, 0.74, 0.71);
                ROUGHNESS = 0.85;
                METALLIC = 0.0;
                ALPHA = 1.0;
            } else {
                vec3 n = normalize(NORMAL);
                vec3 v = normalize(VIEW);
                float ndotv = clamp(dot(n, v), 0.0, 1.0);
                float fresnel = pow(1.0 - ndotv, 3.2);

                float blend_t = clamp(v_crest * 0.55 + fresnel * 0.65, 0.0, 1.0);
                if (stylized_cel) {
                    blend_t = floor(blend_t * 3.0 + 0.35) / 3.0;
                }

                vec3 water_col = mix(deep_color.rgb, shallow_color.rgb, blend_t);
                float foam_mask = smoothstep(foam_threshold, min(1.0, foam_threshold + 0.22), v_crest);
                foam_mask = clamp(max(foam_mask, v_ripple_foam * 0.85) * foam_intensity, 0.0, 1.0);
                if (stylized_cel) {
                    foam_mask = step(0.42, foam_mask) * 0.92;
                }

                vec3 final_col = mix(water_col, foam_color.rgb, foam_mask);
                ALBEDO = final_col;
                ROUGHNESS = mix(roughness_value, 0.45, foam_mask);
                METALLIC = 0.04;
                SPECULAR = stylized_cel ? 0.35 : 0.72;
                ALPHA = clamp(mix(opacity, 1.0, max(fresnel * 0.45, foam_mask)), 0.05, 1.0);

                if (emission_strength > 0.001) {
                    float hot = clamp(max(v_crest, foam_mask), 0.0, 1.0);
                    EMISSION = mix(shallow_color.rgb, foam_color.rgb, foam_mask) * (emission_strength * (0.35 + 0.85 * hot));
                }
            }
        }
        """;
}
