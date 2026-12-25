using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using ModularRender.Core.Audio;

namespace ModularRender.Core.Shaders;

/// <summary>
/// How a custom <c>.gdshader</c> attachment is applied during rendering.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CustomShaderPassMode
{
    /// <summary>
    /// Replaces the target's surface material with a runtime-compiled <c>spatial</c> shader.
    /// </summary>
    [JsonStringEnumMemberName("material_override")]
    MaterialOverride,

    /// <summary>
    /// Layers a runtime-compiled <c>spatial</c> shader onto <c>Material.NextPass</c> (preserving base textures/materials).
    /// Ideal for custom ink outlines, Fresnel rim glow, hologram overlays, or wet sheen.
    /// </summary>
    [JsonStringEnumMemberName("next_pass_overlay")]
    NextPassOverlay,

    /// <summary>
    /// Renders a full-screen <c>canvas_item</c> post-processing pass over the viewport using <c>hint_screen_texture</c>.
    /// </summary>
    [JsonStringEnumMemberName("post_process_screen")]
    PostProcessScreen
}

/// <summary>
/// Scene object type targeted by a <see cref="CustomShaderAttachment"/>.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CustomShaderTargetKind
{
    [JsonStringEnumMemberName("character")]
    Character,

    [JsonStringEnumMemberName("prop")]
    Prop,

    [JsonStringEnumMemberName("scenery")]
    Scenery,

    [JsonStringEnumMemberName("environment")]
    Environment
}

/// <summary>
/// Supported Godot Shading Language (<c>.gdshader</c>) uniform parameter types auto-parsed for Inspector controls.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ShaderUniformType
{
    [JsonStringEnumMemberName("float")]
    Float,

    [JsonStringEnumMemberName("int")]
    Int,

    [JsonStringEnumMemberName("bool")]
    Bool,

    [JsonStringEnumMemberName("vec2")]
    Vec2,

    [JsonStringEnumMemberName("vec3")]
    Vec3,

    [JsonStringEnumMemberName("vec4")]
    Vec4,

    [JsonStringEnumMemberName("color")]
    Color,

    [JsonStringEnumMemberName("sampler2d")]
    Sampler2D
}

/// <summary>
/// Serializable value override for a single parsed shader <c>uniform</c>.
/// </summary>
public sealed record ShaderUniformValue
{
    [JsonPropertyName("type")]
    public ShaderUniformType Type { get; init; }

    [JsonPropertyName("float_value")]
    public float? FloatValue { get; init; }

    [JsonPropertyName("int_value")]
    public int? IntValue { get; init; }

    [JsonPropertyName("bool_value")]
    public bool? BoolValue { get; init; }

    [JsonPropertyName("vec_values")]
    public float[]? VecValues { get; init; }

    [JsonPropertyName("texture_path")]
    public string? TexturePath { get; init; }

    public static ShaderUniformValue FromFloat(float v) => new() { Type = ShaderUniformType.Float, FloatValue = v };
    public static ShaderUniformValue FromInt(int v) => new() { Type = ShaderUniformType.Int, IntValue = v };
    public static ShaderUniformValue FromBool(bool v) => new() { Type = ShaderUniformType.Bool, BoolValue = v };
    public static ShaderUniformValue FromVec2(float x, float y) => new() { Type = ShaderUniformType.Vec2, VecValues = [x, y] };
    public static ShaderUniformValue FromVec3(float x, float y, float z) => new() { Type = ShaderUniformType.Vec3, VecValues = [x, y, z] };
    public static ShaderUniformValue FromVec4(float x, float y, float z, float w) => new() { Type = ShaderUniformType.Vec4, VecValues = [x, y, z, w] };
    public static ShaderUniformValue FromColor(float r, float g, float b, float a = 1f) => new() { Type = ShaderUniformType.Color, VecValues = [r, g, b, a] };
    public static ShaderUniformValue FromTexture(string? path) => new() { Type = ShaderUniformType.Sampler2D, TexturePath = path };

    public bool ValueEquals(ShaderUniformValue? other)
    {
        if (other is null || Type != other.Type)
            return false;

        if (FloatValue != other.FloatValue || IntValue != other.IntValue || BoolValue != other.BoolValue)
            return false;

        if (!string.Equals(TexturePath, other.TexturePath, StringComparison.Ordinal))
            return false;

        if (VecValues is null && other.VecValues is null)
            return true;
        if (VecValues is null || other.VecValues is null || VecValues.Length != other.VecValues.Length)
            return false;

        for (var i = 0; i < VecValues.Length; i++)
        {
            if (MathF.Abs(VecValues[i] - other.VecValues[i]) > 1e-6f)
                return false;
        }

        return true;
    }

    public string ComputeFingerprint()
    {
        return Type switch
        {
            ShaderUniformType.Float => string.Format(CultureInfo.InvariantCulture, "f:{0:F5}", FloatValue ?? 0f),
            ShaderUniformType.Int => string.Format(CultureInfo.InvariantCulture, "i:{0}", IntValue ?? 0),
            ShaderUniformType.Bool => BoolValue == true ? "b:1" : "b:0",
            ShaderUniformType.Sampler2D => $"t:{TexturePath ?? string.Empty}",
            _ => VecValues is { Length: > 0 }
                ? $"{(int)Type}:{string.Join(",", VecValues.Select(v => v.ToString("F4", CultureInfo.InvariantCulture)))}"
                : $"{(int)Type}:"
        };
    }
}

/// <summary>
/// Auto-parsed declaration of a single <c>uniform</c> extracted from Godot Shading Language (<c>.gdshader</c>) source.
/// </summary>
public sealed record ParsedShaderUniform(
    string Name,
    ShaderUniformType Type,
    string? Hint = null,
    float? RangeMin = null,
    float? RangeMax = null,
    float? RangeStep = null,
    ShaderUniformValue? DefaultValue = null,
    bool IsEngineScreenTexture = false,
    bool IsTimelineTime = false);

/// <summary>
/// Result of pure-C# static inspection of a <c>.gdshader</c> source string.
/// </summary>
public sealed record ParsedGdShaderDocument(
    string? ShaderType,
    IReadOnlyList<ParsedShaderUniform> Uniforms,
    IReadOnlyList<string> Warnings)
{
    public bool IsSpatial => string.Equals(ShaderType, "spatial", StringComparison.OrdinalIgnoreCase);
    public bool IsCanvasItem => string.Equals(ShaderType, "canvas_item", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Persistent custom <c>.gdshader</c> attachment bound to a Character (whole or specific Mesh Part),
/// Prop, Scenery, or Scene Environment inside a <see cref="Timeline.SceneProject"/>.
/// </summary>
public sealed record CustomShaderAttachment
{
    [JsonPropertyName("shader_id")]
    public required string ShaderId { get; init; }

    [JsonPropertyName("display_name")]
    public required string DisplayName { get; init; }

    [JsonPropertyName("target_kind")]
    public CustomShaderTargetKind TargetKind { get; init; } = CustomShaderTargetKind.Character;

    /// <summary>
    /// Target track/prop/scenery ID (empty or <c>"environment"</c> for Scene Environment post-processing).
    /// </summary>
    [JsonPropertyName("target_id")]
    public string TargetId { get; init; } = string.Empty;

    /// <summary>
    /// Optional mesh part name on a <see cref="CustomShaderTargetKind.Character"/> target
    /// (<c>null</c> or empty applies to the entire character).
    /// </summary>
    [JsonPropertyName("target_mesh_part")]
    public string? TargetMeshPart { get; init; }

    [JsonPropertyName("pass_mode")]
    public CustomShaderPassMode PassMode { get; init; } = CustomShaderPassMode.NextPassOverlay;

    [JsonPropertyName("enabled")]
    public bool Enabled { get; init; } = true;

    /// <summary>
    /// Optional path to an external <c>.gdshader</c> file on disk (bundled automatically inside <c>.mrender</c>).
    /// </summary>
    [JsonPropertyName("shader_file_path")]
    public string? ShaderFilePath { get; init; }

    /// <summary>
    /// Optional inline <c>.gdshader</c> source code (used for built-in templates or in-app edited shaders;
    /// when both <see cref="ShaderFilePath"/> and <see cref="InlineShaderCode"/> are set, <see cref="InlineShaderCode"/>
    /// acts as the editable override/fallback).
    /// </summary>
    [JsonPropertyName("inline_shader_code")]
    public string? InlineShaderCode { get; init; }

    /// <summary>
    /// User-configured uniform overrides keyed by exact GLSL/GDShader uniform identifier.
    /// </summary>
    [JsonPropertyName("uniform_values")]
    public IReadOnlyDictionary<string, ShaderUniformValue> UniformValues { get; init; } =
        new Dictionary<string, ShaderUniformValue>(StringComparer.Ordinal);

    /// <summary>
    /// Optional per-uniform audio-reactive modulation bindings keyed by exact GLSL/GDShader uniform identifier.
    /// Adds deterministic waveform/beat modulation onto scalar (<c>float</c>, <c>int</c>), vector, or color uniforms.
    /// </summary>
    [JsonPropertyName("audio_reactive_uniforms")]
    public IReadOnlyDictionary<string, AudioReactiveBinding> AudioReactiveUniforms { get; init; } =
        new Dictionary<string, AudioReactiveBinding>(StringComparer.Ordinal);

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(ShaderId))
            errors.Add("CustomShaderAttachment shader_id must not be empty.");
        if (string.IsNullOrWhiteSpace(DisplayName))
            errors.Add($"CustomShaderAttachment '{ShaderId}' display_name must not be empty.");
        if (string.IsNullOrWhiteSpace(ShaderFilePath) && string.IsNullOrWhiteSpace(InlineShaderCode))
            errors.Add($"CustomShaderAttachment '{ShaderId}' must specify either shader_file_path or inline_shader_code.");
        if (TargetKind != CustomShaderTargetKind.Environment && string.IsNullOrWhiteSpace(TargetId))
            errors.Add($"CustomShaderAttachment '{ShaderId}' targeting {TargetKind} must specify target_id.");
        if (TargetKind == CustomShaderTargetKind.Environment && PassMode != CustomShaderPassMode.PostProcessScreen)
            errors.Add($"CustomShaderAttachment '{ShaderId}' targeting Environment must use post_process_screen pass_mode.");
        if (TargetKind != CustomShaderTargetKind.Environment && PassMode == CustomShaderPassMode.PostProcessScreen)
            errors.Add($"CustomShaderAttachment '{ShaderId}' with post_process_screen pass_mode must target Environment.");
        if (AudioReactiveUniforms is { Count: > 0 })
        {
            foreach (var (uName, binding) in AudioReactiveUniforms)
            {
                if (string.IsNullOrWhiteSpace(uName))
                    errors.Add($"CustomShaderAttachment '{ShaderId}' has an audio-reactive binding with an empty uniform name.");
                if (binding is not null)
                    errors.AddRange(binding.Validate($"CustomShaderAttachment '{ShaderId}' audio_reactive_uniforms['{uName}']"));
            }
        }
        return errors;
    }

    public string ComputeUniformsFingerprint()
    {
        var hasUniforms = UniformValues is { Count: > 0 };
        var hasAudio = AudioReactiveUniforms is { Count: > 0 };
        if (!hasUniforms && !hasAudio)
            return string.Empty;

        var sb = new StringBuilder(128);
        if (hasUniforms)
        {
            foreach (var kv in UniformValues.OrderBy(k => k.Key, StringComparer.Ordinal))
                sb.Append(kv.Key).Append('=').Append(kv.Value.ComputeFingerprint()).Append(';');
        }

        if (hasAudio)
        {
            sb.Append("|ar:");
            foreach (var kv in AudioReactiveUniforms.OrderBy(k => k.Key, StringComparer.Ordinal))
                sb.Append(kv.Key).Append('=').Append(kv.Value.ComputeFingerprint()).Append(';');
        }

        return sb.ToString();
    }
}

/// <summary>
/// Pure-C# deterministic helper applying an evaluated scalar audio-reactive delta onto a
/// <see cref="ShaderUniformValue"/> across scalar, vector, color, and boolean uniform types.
/// </summary>
public static class ShaderUniformAudioModulator
{
    public static ShaderUniformValue Apply(ShaderUniformType type, ShaderUniformValue? baseValue, float delta)
    {
        if (!float.IsFinite(delta))
            delta = 0f;

        return type switch
        {
            ShaderUniformType.Float => ShaderUniformValue.FromFloat((baseValue?.FloatValue ?? 0f) + delta),
            ShaderUniformType.Int => ShaderUniformValue.FromInt((int)MathF.Round((baseValue?.IntValue ?? 0) + delta)),
            ShaderUniformType.Bool => ShaderUniformValue.FromBool((baseValue?.BoolValue ?? false) || delta > 0.5f),
            ShaderUniformType.Color => ApplyColorModulation(baseValue, delta),
            ShaderUniformType.Vec2 => ApplyVecModulation(ShaderUniformType.Vec2, baseValue, 2, delta),
            ShaderUniformType.Vec3 => ApplyVecModulation(ShaderUniformType.Vec3, baseValue, 3, delta),
            ShaderUniformType.Vec4 => ApplyVecModulation(ShaderUniformType.Vec4, baseValue, 4, delta),
            _ => baseValue ?? ShaderUniformValue.FromTexture(null)
        };
    }

    private static ShaderUniformValue ApplyColorModulation(ShaderUniformValue? baseValue, float delta)
    {
        var v = baseValue?.VecValues;
        var r = v is { Length: >= 1 } ? v[0] : 1f;
        var g = v is { Length: >= 2 } ? v[1] : 1f;
        var b = v is { Length: >= 3 } ? v[2] : 1f;
        var a = v is { Length: >= 4 } ? v[3] : 1f;
        var scale = MathF.Max(0f, 1f + delta);
        return ShaderUniformValue.FromColor(r * scale, g * scale, b * scale, a);
    }

    private static ShaderUniformValue ApplyVecModulation(ShaderUniformType type, ShaderUniformValue? baseValue, int count, float delta)
    {
        var src = baseValue?.VecValues;
        var dst = new float[count];
        for (var i = 0; i < count; i++)
        {
            var baseComp = src is not null && i < src.Length ? src[i] : (i == 3 ? 1f : 0f);
            dst[i] = baseComp + delta;
        }

        return new ShaderUniformValue { Type = type, VecValues = dst };
    }
}
