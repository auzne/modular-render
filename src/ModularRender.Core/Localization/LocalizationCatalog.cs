using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace ModularRender.Core.Localization;

/// <summary>
/// Metadata header for a structured JSON localization resource catalog.
/// </summary>
public sealed record LocaleMetadata(
    string LocaleCode,
    string DisplayName,
    int Version = 1);

/// <summary>
/// Engine-agnostic structured JSON localization catalog supporting hierarchical key trees
/// (flattened into dot-separated keys like <c>menu.file.save</c>), fallback resolution, and
/// <see cref="string.Format(IFormatProvider?, string, object?[])"/> placeholder interpolation.
/// </summary>
public sealed class LocalizationCatalog
{
    private readonly Dictionary<string, string> _entries;

    public LocalizationCatalog(LocaleMetadata metadata, IReadOnlyDictionary<string, string> entries)
    {
        Metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
        ArgumentNullException.ThrowIfNull(entries);
        _entries = new Dictionary<string, string>(entries, StringComparer.Ordinal);
    }

    public LocaleMetadata Metadata { get; }

    public IReadOnlyDictionary<string, string> Entries => _entries;

    public int Count => _entries.Count;

    public bool TryGetString(string key, out string value)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            value = string.Empty;
            return false;
        }

        return _entries.TryGetValue(key, out value!);
    }

    public static LocalizationCatalog LoadFromJson(string json, string? fallbackLocaleCode = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });

        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Localization JSON root must be a JSON object.");

        var localeCode = fallbackLocaleCode ?? "en";
        var displayName = localeCode;
        var version = 1;

        if (root.TryGetProperty("meta", out var metaElem) && metaElem.ValueKind == JsonValueKind.Object)
        {
            if (metaElem.TryGetProperty("locale", out var locProp) && locProp.ValueKind == JsonValueKind.String)
            {
                var parsed = locProp.GetString();
                if (!string.IsNullOrWhiteSpace(parsed))
                    localeCode = parsed.Trim();
            }

            if (metaElem.TryGetProperty("display_name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
            {
                var parsed = nameProp.GetString();
                if (!string.IsNullOrWhiteSpace(parsed))
                    displayName = parsed.Trim();
            }

            if (metaElem.TryGetProperty("version", out var verProp) && verProp.TryGetInt32(out var parsedVer))
                version = parsedVer;
        }

        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.TryGetProperty("strings", out var stringsElem) && stringsElem.ValueKind == JsonValueKind.Object)
        {
            FlattenObject(stringsElem, prefix: string.Empty, entries);
        }
        else
        {
            // Also support flat or root-nested dictionaries without a "strings" wrapper.
            foreach (var prop in root.EnumerateObject())
            {
                if (string.Equals(prop.Name, "meta", StringComparison.Ordinal))
                    continue;

                if (prop.Value.ValueKind == JsonValueKind.String)
                    entries[prop.Name] = prop.Value.GetString() ?? string.Empty;
                else if (prop.Value.ValueKind == JsonValueKind.Object)
                    FlattenObject(prop.Value, prop.Name, entries);
            }
        }

        return new LocalizationCatalog(new LocaleMetadata(localeCode, displayName, version), entries);
    }

    public static LocalizationCatalog LoadFromFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var json = File.ReadAllText(filePath);
        var fallbackLocale = Path.GetFileNameWithoutExtension(filePath);
        return LoadFromJson(json, fallbackLocale);
    }

    private static void FlattenObject(JsonElement obj, string prefix, Dictionary<string, string> output)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            var fullKey = string.IsNullOrEmpty(prefix) ? prop.Name : $"{prefix}.{prop.Name}";
            if (prop.Value.ValueKind == JsonValueKind.String)
                output[fullKey] = prop.Value.GetString() ?? string.Empty;
            else if (prop.Value.ValueKind == JsonValueKind.Object)
                FlattenObject(prop.Value, fullKey, output);
        }
    }
}

/// <summary>
/// Resolves localized strings across an active <see cref="LocalizationCatalog"/> with deterministic
/// fallback to a default base catalog (English) and finally an explicit inline fallback or key.
/// </summary>
public sealed class LocalizationRegistry
{
    private readonly Dictionary<string, LocalizationCatalog> _catalogs = new(StringComparer.OrdinalIgnoreCase);

    public LocalizationRegistry(string defaultLocaleCode = "en")
    {
        DefaultLocaleCode = string.IsNullOrWhiteSpace(defaultLocaleCode) ? "en" : defaultLocaleCode.Trim();
        ActiveLocaleCode = DefaultLocaleCode;
    }

    public string DefaultLocaleCode { get; }
    public string ActiveLocaleCode { get; private set; }

    public IReadOnlyCollection<LocaleMetadata> AvailableLocales
    {
        get
        {
            var list = new List<LocaleMetadata>(_catalogs.Count);
            foreach (var cat in _catalogs.Values)
                list.Add(cat.Metadata);
            return list;
        }
    }

    public void RegisterCatalog(LocalizationCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalogs[catalog.Metadata.LocaleCode] = catalog;
    }

    public bool SetActiveLocale(string localeCode)
    {
        if (string.IsNullOrWhiteSpace(localeCode) || !_catalogs.ContainsKey(localeCode.Trim()))
            return false;

        ActiveLocaleCode = localeCode.Trim();
        return true;
    }

    public string Get(string key, string? fallback = null)
    {
        if (_catalogs.TryGetValue(ActiveLocaleCode, out var active) && active.TryGetString(key, out var localized))
            return localized;

        if (!string.Equals(ActiveLocaleCode, DefaultLocaleCode, StringComparison.OrdinalIgnoreCase) &&
            _catalogs.TryGetValue(DefaultLocaleCode, out var baseCatalog) &&
            baseCatalog.TryGetString(key, out var baseValue))
        {
            return baseValue;
        }

        return fallback ?? key;
    }

    public string Format(string key, string? fallback, params object?[] args)
    {
        var template = Get(key, fallback);
        if (args is null || args.Length == 0)
            return template;

        try
        {
            return string.Format(CultureInfo.CurrentCulture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }
}
