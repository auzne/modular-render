using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModularRender.Core.Animations;

/// <summary>
/// Supported data types for creator-defined modular animation parameters.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AnimationParameterType
{
    [JsonStringEnumMemberName("float")]
    Float,

    [JsonStringEnumMemberName("bool")]
    Bool,

    [JsonStringEnumMemberName("enum")]
    Enum
}

/// <summary>
/// Immutable typed value for a creator-defined animation parameter (<c>float</c>, <c>bool</c>, or <c>enum</c> string).
/// Serializes naturally in JSON as a number, boolean, or string.
/// </summary>
[JsonConverter(typeof(ParameterValueJsonConverter))]
public sealed class ParameterValue : IEquatable<ParameterValue>
{
    private ParameterValue(AnimationParameterType type, float floatVal, bool boolVal, string? enumVal)
    {
        Type = type;
        FloatValue = floatVal;
        BoolValue = boolVal;
        EnumValue = enumVal;
    }

    public AnimationParameterType Type { get; }
    public float FloatValue { get; }
    public bool BoolValue { get; }
    public string? EnumValue { get; }

    public static ParameterValue FromFloat(float value) => new(AnimationParameterType.Float, value, false, null);

    public static ParameterValue FromBool(bool value) => new(AnimationParameterType.Bool, 0f, value, null);

    public static ParameterValue FromEnum(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return new ParameterValue(AnimationParameterType.Enum, 0f, false, value);
    }

    public bool Equals(ParameterValue? other)
    {
        if (other is null || Type != other.Type)
            return false;

        return Type switch
        {
            AnimationParameterType.Float => FloatValue.Equals(other.FloatValue),
            AnimationParameterType.Bool => BoolValue == other.BoolValue,
            AnimationParameterType.Enum => string.Equals(EnumValue, other.EnumValue, StringComparison.Ordinal),
            _ => false
        };
    }

    public override bool Equals(object? obj) => Equals(obj as ParameterValue);

    public override int GetHashCode() => Type switch
    {
        AnimationParameterType.Float => HashCode.Combine(Type, FloatValue),
        AnimationParameterType.Bool => HashCode.Combine(Type, BoolValue),
        AnimationParameterType.Enum => HashCode.Combine(Type, EnumValue),
        _ => (int)Type
    };

    public static bool operator ==(ParameterValue? left, ParameterValue? right)
        => ReferenceEquals(left, right) || (left is not null && left.Equals(right));

    public static bool operator !=(ParameterValue? left, ParameterValue? right)
        => !(left == right);

    public override string ToString() => Type switch
    {
        AnimationParameterType.Float => FloatValue.ToString("0.##", CultureInfo.InvariantCulture),
        AnimationParameterType.Bool => BoolValue ? "true" : "false",
        AnimationParameterType.Enum => EnumValue ?? string.Empty,
        _ => string.Empty
    };
}

/// <summary>
/// Reads and writes <see cref="ParameterValue"/> directly as native JSON primitives (number, boolean, string).
/// </summary>
public sealed class ParameterValueJsonConverter : JsonConverter<ParameterValue>
{
    public override ParameterValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Number => ParameterValue.FromFloat(reader.GetSingle()),
            JsonTokenType.True => ParameterValue.FromBool(true),
            JsonTokenType.False => ParameterValue.FromBool(false),
            JsonTokenType.String => ParameterValue.FromEnum(
                reader.GetString() ?? throw new JsonException("Enum parameter value must not be null.")),
            _ => throw new JsonException($"Unsupported JSON token '{reader.TokenType}' for ParameterValue.")
        };
    }

    public override void Write(Utf8JsonWriter writer, ParameterValue value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);

        switch (value.Type)
        {
            case AnimationParameterType.Float:
                writer.WriteNumberValue(value.FloatValue);
                break;
            case AnimationParameterType.Bool:
                writer.WriteBooleanValue(value.BoolValue);
                break;
            case AnimationParameterType.Enum:
                writer.WriteStringValue(value.EnumValue ?? string.Empty);
                break;
            default:
                throw new JsonException($"Unsupported AnimationParameterType '{value.Type}'.");
        }
    }
}

/// <summary>
/// Creator-defined custom parameter schema declared on a <see cref="ModularAnimation"/>
/// enabling the Node Graph Inspector to auto-generate sliders, toggles, and dropdowns without scripting.
/// </summary>
public sealed record AnimationParameterDefinition
{
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("display_name")]
    public string? DisplayName { get; init; }

    [JsonPropertyName("type")]
    public required AnimationParameterType Type { get; init; }

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("min")]
    public float? Min { get; init; }

    [JsonPropertyName("max")]
    public float? Max { get; init; }

    [JsonPropertyName("step")]
    public float? Step { get; init; }

    [JsonPropertyName("default_float")]
    public float? DefaultFloat { get; init; }

    [JsonPropertyName("default_bool")]
    public bool? DefaultBool { get; init; }

    [JsonPropertyName("options")]
    public IReadOnlyList<string>? Options { get; init; }

    [JsonPropertyName("default_enum")]
    public string? DefaultEnum { get; init; }

    [JsonIgnore]
    public string EffectiveDisplayName => string.IsNullOrWhiteSpace(DisplayName) ? Name : DisplayName;

    [JsonIgnore]
    public float EffectiveMin => Min ?? 0f;

    [JsonIgnore]
    public float EffectiveMax => Max ?? 1f;

    [JsonIgnore]
    public float EffectiveStep => Step is > 0f ? Step.Value : 0.05f;

    public ParameterValue GetDefaultValue() => Type switch
    {
        AnimationParameterType.Float => ParameterValue.FromFloat(
            DefaultFloat ?? Math.Clamp(0f, EffectiveMin, EffectiveMax)),
        AnimationParameterType.Bool => ParameterValue.FromBool(DefaultBool ?? false),
        AnimationParameterType.Enum => ParameterValue.FromEnum(
            !string.IsNullOrWhiteSpace(DefaultEnum)
                ? DefaultEnum
                : (Options is { Count: > 0 } && !string.IsNullOrWhiteSpace(Options[0]) ? Options[0] : "default")),
        _ => ParameterValue.FromFloat(0f)
    };

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        ModularAnimation.ValidateIdentifier(Name, "parameter.name", errors);

        switch (Type)
        {
            case AnimationParameterType.Float:
            {
                var min = EffectiveMin;
                var max = EffectiveMax;
                if (!float.IsFinite(min) || !float.IsFinite(max) || min > max)
                    errors.Add($"parameter '{Name}' float bounds [{min}, {max}] are invalid (expected finite min <= max).");

                if (Step is float step && (!float.IsFinite(step) || step <= 0f))
                    errors.Add($"parameter '{Name}' step must be finite and > 0 when specified.");

                if (DefaultFloat is float def && (!float.IsFinite(def) || def < min || def > max))
                    errors.Add($"parameter '{Name}' default_float ({def}) must be within [{min}, {max}].");

                break;
            }

            case AnimationParameterType.Bool:
                break;

            case AnimationParameterType.Enum:
            {
                if (Options is null || Options.Count == 0)
                {
                    errors.Add($"parameter '{Name}' of type 'enum' must declare at least one option.");
                    break;
                }

                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var opt in Options)
                {
                    if (string.IsNullOrWhiteSpace(opt))
                        errors.Add($"parameter '{Name}' options must not contain empty strings.");
                    else if (!seen.Add(opt))
                        errors.Add($"parameter '{Name}' options contains duplicate choice '{opt}'.");
                }

                if (DefaultEnum is not null && !seen.Contains(DefaultEnum))
                    errors.Add($"parameter '{Name}' default_enum '{DefaultEnum}' is not present in options.");

                break;
            }
        }

        return errors;
    }

    public bool ValidateValue(ParameterValue value, out string? error)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (value.Type != Type)
        {
            error = $"Parameter '{Name}' expects type '{Type}' but received '{value.Type}'.";
            return false;
        }

        switch (Type)
        {
            case AnimationParameterType.Float:
                if (!float.IsFinite(value.FloatValue) ||
                    value.FloatValue < EffectiveMin - 1e-4f ||
                    value.FloatValue > EffectiveMax + 1e-4f)
                {
                    error = $"Parameter '{Name}' value {value.FloatValue} is outside [{EffectiveMin}, {EffectiveMax}].";
                    return false;
                }

                break;

            case AnimationParameterType.Enum:
                if (Options is null ||
                    value.EnumValue is null ||
                    !Options.Contains(value.EnumValue, StringComparer.Ordinal))
                {
                    error = $"Parameter '{Name}' value '{value.EnumValue}' is not one of [{string.Join(", ", Options ?? [])}].";
                    return false;
                }

                break;
        }

        error = null;
        return true;
    }
}
