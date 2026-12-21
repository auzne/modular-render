namespace ModularRender.Core.Physics;

/// <summary>
/// Generates procedural Godot 4 <c>.gdshader</c> source for deterministic <see cref="ParticleEmitterSettings"/>
/// <c>MultiMeshInstance3D</c> emitters (compatible with both Vulkan Forward+ and OpenGL Compatibility).
/// </summary>
public static class ParticleVfxShaderGenerator
{
    /// <summary>
    /// Builds a procedural particle shader supporting soft circular bokeh/snow/dust (<c>shape_mode = 0</c>),
    /// velocity-aligned streaks for rain/sparks (<c>shape_mode = 1</c>), and layered procedural noise smoke/fog cards
    /// (<c>shape_mode = 2</c>), with optional camera billboarding and additive glow.
    /// </summary>
    public static string BuildParticleShaderCode(bool billboard, bool additiveBlend)
    {
        var blendMode = additiveBlend ? "blend_add" : "blend_mix";
        var vertexBody = billboard
            ? """
    // Camera-facing billboard preserving instance scale & roll angle encoded in INSTANCE_CUSTOM.x.
    float scale_x = length(MODEL_MATRIX[0].xyz);
    float scale_y = length(MODEL_MATRIX[1].xyz);
    float roll = INSTANCE_CUSTOM.x;
    float c = cos(roll);
    float s = sin(roll);

    mat4 mv = VIEW_MATRIX * MODEL_MATRIX;
    mv[0] = vec4( c * scale_x,  s * scale_x, 0.0, 0.0);
    mv[1] = vec4(-s * scale_y,  c * scale_y, 0.0, 0.0);
    mv[2] = vec4( 0.0,          0.0,         1.0, 0.0);
    MODELVIEW_MATRIX = mv;
"""
            : """
    // World-oriented crossed streak geometry (aligned to particle velocity in MultiMesh transform).
""";

        return $$"""
shader_type spatial;
render_mode {{blendMode}}, depth_draw_never, cull_disabled, unshaded;

uniform int shape_mode = 0; // 0 = SoftCircle, 1 = VelocityStreak, 2 = SmokePuff
uniform float emission_strength = 1.0;

varying vec4 v_color;

float hash21(vec2 p) {
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
}

float value_noise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = hash21(i);
    float b = hash21(i + vec2(1.0, 0.0));
    float c = hash21(i + vec2(0.0, 1.0));
    float d = hash21(i + vec2(1.0, 1.0));
    return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

void vertex() {
    v_color = COLOR;
{{vertexBody}}
}

void fragment() {
    vec2 centered = (UV - vec2(0.5)) * 2.0;
    float mask = 0.0;

    if (shape_mode == 1) {
        // Velocity-aligned tapered streak (raindrops / hot sparks)
        float core_x = 1.0 - smoothstep(0.0, 1.0, abs(centered.x));
        float core_y = 1.0 - smoothstep(0.15, 1.0, abs(centered.y));
        mask = pow(core_x, 1.6) * pow(core_y, 1.15);
    } else if (shape_mode == 2) {
        // Soft billowing multi-octave procedural fog/smoke cloud card
        float dist = length(centered);
        float radial = 1.0 - smoothstep(0.18, 0.98, dist);
        float n1 = value_noise(UV * 4.2 + vec2(1.7, 3.1));
        float n2 = value_noise(UV * 8.5 + vec2(5.2, 2.4));
        float fbm = n1 * 0.65 + n2 * 0.35;
        mask = radial * radial * smoothstep(0.16, 0.88, fbm + 0.32);
    } else {
        // Soft circular bokeh / snow / dust mote
        float dist = length(centered);
        mask = 1.0 - smoothstep(0.12, 1.0, dist);
        mask = mask * mask;
    }

    float alpha = clamp(v_color.a * mask, 0.0, 1.0);
    if (alpha < 0.004) {
        discard;
    }

    vec3 rgb = v_color.rgb * (1.0 + max(0.0, emission_strength));
    ALBEDO = rgb;
    ALPHA = alpha;
}
""";
    }
}
