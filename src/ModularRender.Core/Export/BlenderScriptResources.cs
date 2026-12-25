using System;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Text.Json;

namespace ModularRender.Core.Export;

/// <summary>
/// Loads embedded headless Blender Python scripts from <c>ModularRender.Core</c> assembly resources
/// so scripts are authored, versioned, and linted as standalone <c>.py</c> files instead of C# string builders.
/// </summary>
public static class BlenderScriptResources
{
    public const string CyclesProbeScriptName = "cycles_probe.py";
    public const string CyclesRenderScriptName = "cycles_render.py";
    public const string ExportConvertScriptName = "export_convert.py";
    public const string AlembicToGlbScriptName = "alembic_to_glb.py";

    private const string ResourcePrefix = "ModularRender.Core.Export.BlenderScripts.";
    private const string DefaultConfigPlaceholder = "DEFAULT_CONFIG_JSON = \"{}\"";

    private static readonly ConcurrentDictionary<string, string> ScriptCache = new(StringComparer.Ordinal);

    /// <summary>
    /// All embedded Blender script file names shipped inside <c>ModularRender.Core</c>.
    /// </summary>
    public static readonly string[] AllScriptNames =
    [
        CyclesProbeScriptName,
        CyclesRenderScriptName,
        ExportConvertScriptName,
        AlembicToGlbScriptName
    ];

    /// <summary>
    /// Returns the unmodified UTF-8 source of an embedded Blender Python script.
    /// </summary>
    public static string LoadScript(string scriptFileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptFileName);

        return ScriptCache.GetOrAdd(scriptFileName, static name =>
        {
            var assembly = typeof(BlenderScriptResources).Assembly;
            var resourceName = ResourcePrefix + name;
            using var stream = assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException(
                    $"Embedded Blender Python script resource '{resourceName}' was not found in assembly '{assembly.GetName().Name}'.");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        });
    }

    /// <summary>
    /// Embeds a JSON-serialized default configuration safely into <c>DEFAULT_CONFIG_JSON</c>
    /// via a double-JSON-encoded Python string literal (zero code-interpolation risk), preserving
    /// standalone compatibility for callers invoking legacy <c>Build*Script</c> helpers without a config file.
    /// </summary>
    internal static string WithDefaultConfigJson(string scriptSource, string configJson)
    {
        ArgumentNullException.ThrowIfNull(scriptSource);
        ArgumentNullException.ThrowIfNull(configJson);

        var safeJsonLiteral = JsonSerializer.Serialize(configJson);
        return scriptSource.Replace(
            DefaultConfigPlaceholder,
            $"DEFAULT_CONFIG_JSON = {safeJsonLiteral}",
            StringComparison.Ordinal);
    }
}
