using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ModularRender.Core.Audio;

namespace ModularRender.Core.Shaders;

/// <summary>
/// Pure-C# Godot Shading Language (<c>.gdshader</c>) static parser extracting <c>shader_type</c>
/// and every <c>uniform</c> declaration (type, hints such as <c>source_color</c> / <c>hint_range</c> /
/// <c>hint_screen_texture</c>, and literal default values) to drive auto-generated Inspector UI controls.
/// </summary>
public static class GdShaderUniformParser
{
    private static readonly Regex ShaderTypeRegex = new(
        @"\bshader_type\s+([a-zA-Z_][a-zA-Z0-9_]*)\s*;",
        RegexOptions.Compiled);

    private static readonly Regex UniformRegex = new(
        @"\buniform\s+(?:(?:lowp|mediump|highp)\s+)?(float|int|bool|vec2|vec3|vec4|sampler2D)\s+([a-zA-Z_][a-zA-Z0-9_]*)\s*(?::\s*([^=;]+))?(?:=\s*([^;]+))?;",
        RegexOptions.Compiled);

    private static readonly Regex HintRangeRegex = new(
        @"\bhint_range\s*\(\s*([^)]+)\)",
        RegexOptions.Compiled);

    private static readonly Regex VecCtorRegex = new(
        @"^vec([234])\s*\(\s*([^)]+)\)$",
        RegexOptions.Compiled);

    public static ParsedGdShaderDocument Parse(string? sourceCode)
    {
        if (string.IsNullOrWhiteSpace(sourceCode))
        {
            return new ParsedGdShaderDocument(
                ShaderType: null,
                Uniforms: [],
                Warnings: ["Shader source is empty."]);
        }

        var cleaned = StripComments(sourceCode);
        var warnings = new List<string>();

        string? shaderType = null;
        var typeMatch = ShaderTypeRegex.Match(cleaned);
        if (typeMatch.Success)
            shaderType = typeMatch.Groups[1].Value.Trim();
        else
            warnings.Add("Missing 'shader_type' declaration (expected 'shader_type spatial;' or 'shader_type canvas_item;').");

        var uniforms = new List<ParsedShaderUniform>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (Match match in UniformRegex.Matches(cleaned))
        {
            var rawType = match.Groups[1].Value.Trim();
            var name = match.Groups[2].Value.Trim();
            if (!seen.Add(name))
                continue;

            var hintsText = match.Groups[3].Success ? match.Groups[3].Value.Trim() : null;
            var defaultText = match.Groups[4].Success ? match.Groups[4].Value.Trim() : null;

            var isSourceColor = !string.IsNullOrEmpty(hintsText) &&
                                hintsText.Contains("source_color", StringComparison.OrdinalIgnoreCase);
            var isEngineScreenTex = !string.IsNullOrEmpty(hintsText) &&
                                    (hintsText.Contains("hint_screen_texture", StringComparison.OrdinalIgnoreCase) ||
                                     hintsText.Contains("hint_depth_texture", StringComparison.OrdinalIgnoreCase) ||
                                     hintsText.Contains("hint_normal_roughness_texture", StringComparison.OrdinalIgnoreCase));

            var uniformType = rawType switch
            {
                "float" => ShaderUniformType.Float,
                "int" => ShaderUniformType.Int,
                "bool" => ShaderUniformType.Bool,
                "vec2" => ShaderUniformType.Vec2,
                "vec3" => isSourceColor ? ShaderUniformType.Color : ShaderUniformType.Vec3,
                "vec4" => isSourceColor ? ShaderUniformType.Color : ShaderUniformType.Vec4,
                "sampler2D" => ShaderUniformType.Sampler2D,
                _ => ShaderUniformType.Float
            };

            float? rangeMin = null;
            float? rangeMax = null;
            float? rangeStep = null;
            if (!string.IsNullOrEmpty(hintsText))
            {
                var rangeMatch = HintRangeRegex.Match(hintsText);
                if (rangeMatch.Success)
                {
                    var parts = rangeMatch.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2 &&
                        TryParseFloat(parts[0], out var minV) &&
                        TryParseFloat(parts[1], out var maxV))
                    {
                        rangeMin = minV;
                        rangeMax = maxV;
                        if (parts.Length >= 3 && TryParseFloat(parts[2], out var stepV) && stepV > 0f)
                            rangeStep = stepV;
                    }
                }
            }

            var defaultValue = ParseDefaultValue(uniformType, rawType, defaultText);
            var isTimelineTime = uniformType == ShaderUniformType.Float &&
                                 string.Equals(name, "u_time", StringComparison.Ordinal);

            uniforms.Add(new ParsedShaderUniform(
                Name: name,
                Type: uniformType,
                Hint: hintsText,
                RangeMin: rangeMin,
                RangeMax: rangeMax,
                RangeStep: rangeStep,
                DefaultValue: defaultValue,
                IsEngineScreenTexture: isEngineScreenTex,
                IsTimelineTime: isTimelineTime));
        }

        return new ParsedGdShaderDocument(shaderType, uniforms, warnings);
    }

    /// <summary>
    /// Validates whether a parsed shader document's <c>shader_type</c> matches the requested <paramref name="passMode"/>.
    /// </summary>
    public static string? ValidatePassModeCompatibility(ParsedGdShaderDocument doc, CustomShaderPassMode passMode)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (string.IsNullOrWhiteSpace(doc.ShaderType))
            return "Shader is missing a 'shader_type' declaration.";

        if (passMode == CustomShaderPassMode.PostProcessScreen && !doc.IsCanvasItem)
            return $"Post-Process shaders must declare 'shader_type canvas_item;' (found '{doc.ShaderType}').";

        if (passMode != CustomShaderPassMode.PostProcessScreen && !doc.IsSpatial)
            return $"3D Material/Overlay shaders must declare 'shader_type spatial;' (found '{doc.ShaderType}').";

        return null;
    }

    /// <summary>
    /// Recognizes built-in automatic audio uniform identifiers (<c>u_audio_rms</c>, <c>u_audio_peak</c>,
    /// <c>u_audio_beat</c>) that receive deterministic normalized audio levels automatically every frame.
    /// </summary>
    public static bool TryGetAutoAudioChannel(string uniformName, out AudioReactiveMode mode)
    {
        if (string.Equals(uniformName, "u_audio_rms", StringComparison.Ordinal))
        {
            mode = AudioReactiveMode.RmsEnvelope;
            return true;
        }

        if (string.Equals(uniformName, "u_audio_peak", StringComparison.Ordinal))
        {
            mode = AudioReactiveMode.PeakAmplitude;
            return true;
        }

        if (string.Equals(uniformName, "u_audio_beat", StringComparison.Ordinal))
        {
            mode = AudioReactiveMode.BeatPulse;
            return true;
        }

        mode = AudioReactiveMode.RmsEnvelope;
        return false;
    }

    private static ShaderUniformValue? ParseDefaultValue(ShaderUniformType type, string rawType, string? expr)
    {
        if (string.IsNullOrWhiteSpace(expr))
        {
            return type switch
            {
                ShaderUniformType.Float => ShaderUniformValue.FromFloat(0f),
                ShaderUniformType.Int => ShaderUniformValue.FromInt(0),
                ShaderUniformType.Bool => ShaderUniformValue.FromBool(false),
                ShaderUniformType.Vec2 => ShaderUniformValue.FromVec2(0f, 0f),
                ShaderUniformType.Vec3 => ShaderUniformValue.FromVec3(0f, 0f, 0f),
                ShaderUniformType.Vec4 => ShaderUniformValue.FromVec4(0f, 0f, 0f, 1f),
                ShaderUniformType.Color => ShaderUniformValue.FromColor(1f, 1f, 1f, 1f),
                ShaderUniformType.Sampler2D => ShaderUniformValue.FromTexture(null),
                _ => null
            };
        }

        var trimmed = expr.Trim();
        switch (type)
        {
            case ShaderUniformType.Float:
                return TryParseFloat(trimmed, out var fv) ? ShaderUniformValue.FromFloat(fv) : ShaderUniformValue.FromFloat(0f);

            case ShaderUniformType.Int:
                return int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var iv)
                    ? ShaderUniformValue.FromInt(iv)
                    : ShaderUniformValue.FromInt(0);

            case ShaderUniformType.Bool:
                return bool.TryParse(trimmed, out var bv)
                    ? ShaderUniformValue.FromBool(bv)
                    : ShaderUniformValue.FromBool(false);

            case ShaderUniformType.Vec2:
            case ShaderUniformType.Vec3:
            case ShaderUniformType.Vec4:
            case ShaderUniformType.Color:
            {
                var vecMatch = VecCtorRegex.Match(trimmed);
                if (vecMatch.Success)
                {
                    var parts = vecMatch.Groups[2].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    var parsed = new List<float>(4);
                    for (var i = 0; i < parts.Length; i++)
                    {
                        if (TryParseFloat(parts[i], out var c))
                            parsed.Add(c);
                    }

                    if (parsed.Count == 1)
                    {
                        var s = parsed[0];
                        return type switch
                        {
                            ShaderUniformType.Vec2 => ShaderUniformValue.FromVec2(s, s),
                            ShaderUniformType.Vec3 => ShaderUniformValue.FromVec3(s, s, s),
                            ShaderUniformType.Vec4 => ShaderUniformValue.FromVec4(s, s, s, s),
                            ShaderUniformType.Color => ShaderUniformValue.FromColor(s, s, s, rawType == "vec3" ? 1f : s),
                            _ => null
                        };
                    }

                    if (type == ShaderUniformType.Vec2 && parsed.Count >= 2)
                        return ShaderUniformValue.FromVec2(parsed[0], parsed[1]);
                    if (type == ShaderUniformType.Vec3 && parsed.Count >= 3)
                        return ShaderUniformValue.FromVec3(parsed[0], parsed[1], parsed[2]);
                    if (type == ShaderUniformType.Vec4 && parsed.Count >= 4)
                        return ShaderUniformValue.FromVec4(parsed[0], parsed[1], parsed[2], parsed[3]);
                    if (type == ShaderUniformType.Color && parsed.Count >= 3)
                        return ShaderUniformValue.FromColor(parsed[0], parsed[1], parsed[2], parsed.Count >= 4 ? parsed[3] : 1f);
                }

                return type switch
                {
                    ShaderUniformType.Vec2 => ShaderUniformValue.FromVec2(0f, 0f),
                    ShaderUniformType.Vec3 => ShaderUniformValue.FromVec3(0f, 0f, 0f),
                    ShaderUniformType.Vec4 => ShaderUniformValue.FromVec4(0f, 0f, 0f, 1f),
                    _ => ShaderUniformValue.FromColor(1f, 1f, 1f, 1f)
                };
            }

            case ShaderUniformType.Sampler2D:
                return ShaderUniformValue.FromTexture(null);

            default:
                return null;
        }
    }

    private static bool TryParseFloat(string s, out float value)
    {
        var clean = s.Trim();
        if (clean.EndsWith('f') || clean.EndsWith('F'))
            clean = clean[..^1];
        return float.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);
    }

    private static string StripComments(string source)
    {
        var sb = new StringBuilder(source.Length);
        var i = 0;
        var len = source.Length;
        while (i < len)
        {
            if (i + 1 < len && source[i] == '/' && source[i + 1] == '/')
            {
                i += 2;
                while (i < len && source[i] != '\n')
                    i++;
            }
            else if (i + 1 < len && source[i] == '/' && source[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < len && !(source[i] == '*' && source[i + 1] == '/'))
                    i++;
                i = Math.Min(len, i + 2);
                sb.Append(' ');
            }
            else
            {
                sb.Append(source[i]);
                i++;
            }
        }

        return sb.ToString();
    }
}
