using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ModularRender.Core.Settings;

/// <summary>
/// File picker selection modes mirrored from Godot's <c>FileDialog.FileModeEnum</c>
/// for engine-agnostic native dialog command construction and testing.
/// </summary>
public enum NativeFileDialogMode
{
    OpenFile,
    OpenFiles,
    OpenDir,
    SaveFile
}

/// <summary>
/// Supported Linux CLI native file picker backends used when XDG Desktop Portals fail or are unavailable.
/// </summary>
public enum LinuxNativeDialogBackend
{
    Zenity,
    KDialog
}

/// <summary>
/// Request payload describing a file or folder picker invocation.
/// </summary>
public sealed record NativeFileDialogRequest(
    string Title,
    NativeFileDialogMode Mode,
    IReadOnlyList<string> Filters,
    string? InitialDirectory = null,
    string? SuggestedFileName = null);

/// <summary>
/// Normalized filter entry extracted from a Godot-style filter string (<c>*.a, *.b ; Label ; mime/type</c>).
/// </summary>
public sealed record ParsedFileDialogFilter(
    IReadOnlyList<string> Patterns,
    string Description,
    IReadOnlyList<string> MimeTypes);

/// <summary>
/// Outcome of an external Linux native dialog (<c>zenity</c>/<c>kdialog</c>) invocation.
/// </summary>
public enum ExternalFileDialogOutcomeKind
{
    Selected,
    Canceled,
    Failed
}

/// <summary>
/// Parsed result from running <c>zenity</c> or <c>kdialog</c>.
/// </summary>
public sealed record ExternalFileDialogResult(
    ExternalFileDialogOutcomeKind Kind,
    IReadOnlyList<string> Paths,
    string? ErrorMessage = null);

/// <summary>
/// Pure C# helper for normalizing Godot file dialog filters, selecting Linux native picker backends
/// (<c>zenity</c>/<c>kdialog</c>), constructing CLI argument vectors, and interpreting process results.
/// </summary>
public static class NativeFileDialogCommandBuilder
{
    /// <summary>
    /// Parses a Godot filter string (<c>*.ext1, *.ext2 ; Description ; mime/a,mime/b</c>) into a structured entry.
    /// Returns <see langword="null"/> when the string contains no usable glob patterns.
    /// </summary>
    public static ParsedFileDialogFilter? ParseGodotFilter(string? rawFilter)
    {
        if (string.IsNullOrWhiteSpace(rawFilter))
            return null;

        var parts = rawFilter.Split(';');
        var patterns = parts[0]
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (patterns.Length == 0)
            return null;

        var description = parts.Length >= 2 && !string.IsNullOrWhiteSpace(parts[1])
            ? parts[1].Trim()
            : string.Join(", ", patterns);

        var mimeTypes = parts.Length >= 3
            ? parts[2]
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(m => !string.IsNullOrWhiteSpace(m))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray()
            : [];

        return new ParsedFileDialogFilter(patterns, description, mimeTypes);
    }

    /// <summary>
    /// Normalizes filter strings for <c>DisplayServer.FileDialogShow</c> by trimming whitespace around
    /// <c>,</c> and <c>;</c> delimiters and removing blank entries.
    /// </summary>
    public static string[] NormalizeGodotFilters(IEnumerable<string>? rawFilters)
    {
        if (rawFilters is null)
            return [];

        var result = new List<string>();
        foreach (var raw in rawFilters)
        {
            var parsed = ParseGodotFilter(raw);
            if (parsed is null)
                continue;

            var patternPart = string.Join(",", parsed.Patterns);
            var entry = parsed.MimeTypes.Count > 0
                ? $"{patternPart};{parsed.Description};{string.Join(",", parsed.MimeTypes)}"
                : $"{patternPart};{parsed.Description}";
            result.Add(entry);
        }

        return [.. result];
    }

    /// <summary>
    /// Returns the preferred probe order for Linux CLI native file dialog tools based on
    /// <c>XDG_CURRENT_DESKTOP</c> / <c>DESKTOP_SESSION</c>.
    /// </summary>
    public static IReadOnlyList<LinuxNativeDialogBackend> GetPreferredLinuxBackends(
        string? xdgCurrentDesktop,
        string? desktopSession)
    {
        var combined = $"{xdgCurrentDesktop} {desktopSession}";
        var isKde = combined.Contains("kde", StringComparison.OrdinalIgnoreCase) ||
                    combined.Contains("plasma", StringComparison.OrdinalIgnoreCase);

        return isKde
            ? [LinuxNativeDialogBackend.KDialog, LinuxNativeDialogBackend.Zenity]
            : [LinuxNativeDialogBackend.Zenity, LinuxNativeDialogBackend.KDialog];
    }

    /// <summary>
    /// Builds the command-line argument list for <c>zenity</c> (compatible with Zenity 3.x and GTK4 Zenity 4.x).
    /// </summary>
    public static IReadOnlyList<string> BuildZenityArguments(NativeFileDialogRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var args = new List<string> { "--file-selection" };

        if (!string.IsNullOrWhiteSpace(request.Title))
            args.Add($"--title={request.Title.Trim()}");

        switch (request.Mode)
        {
            case NativeFileDialogMode.OpenFiles:
                args.Add("--multiple");
                args.Add("--separator=\n");
                break;
            case NativeFileDialogMode.OpenDir:
                args.Add("--directory");
                break;
            case NativeFileDialogMode.SaveFile:
                args.Add("--save");
                break;
        }

        var initialPath = BuildInitialFilePath(request, ensureTrailingSeparatorForDirectory: true);
        if (!string.IsNullOrEmpty(initialPath))
            args.Add($"--filename={initialPath}");

        if (request.Mode != NativeFileDialogMode.OpenDir && request.Filters.Count > 0)
        {
            var hasWildcardAll = false;
            foreach (var raw in request.Filters)
            {
                var parsed = ParseGodotFilter(raw);
                if (parsed is null)
                    continue;

                if (parsed.Patterns.Any(p => p is "*" or "*.*"))
                    hasWildcardAll = true;

                // Zenity uses '|' to split display label and space-separated globs.
                var safeLabel = parsed.Description.Replace('|', '/');
                var patterns = ExpandLinuxCaseInsensitivePatterns(parsed.Patterns);
                args.Add($"--file-filter={safeLabel} | {string.Join(" ", patterns)}");
            }

            if (!hasWildcardAll)
                args.Add("--file-filter=All Files | *");
        }

        return args;
    }

    /// <summary>
    /// Builds the command-line argument list for <c>kdialog</c> (KDE Frameworks 5/6).
    /// </summary>
    public static IReadOnlyList<string> BuildKDialogArguments(NativeFileDialogRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var args = new List<string>();
        if (!string.IsNullOrWhiteSpace(request.Title))
        {
            args.Add("--title");
            args.Add(request.Title.Trim());
        }

        var startPath = BuildInitialFilePath(request, ensureTrailingSeparatorForDirectory: false);
        if (string.IsNullOrEmpty(startPath))
            startPath = ".";

        switch (request.Mode)
        {
            case NativeFileDialogMode.OpenDir:
                args.Add("--getexistingdirectory");
                args.Add(startPath);
                break;

            case NativeFileDialogMode.SaveFile:
                args.Add("--getsavefilename");
                args.Add(startPath);
                var saveFilter = BuildKDialogFilterString(request.Filters);
                if (!string.IsNullOrEmpty(saveFilter))
                    args.Add(saveFilter);
                break;

            case NativeFileDialogMode.OpenFiles:
                args.Add("--multiple");
                args.Add("--separate-output");
                args.Add("--getopenfilename");
                args.Add(startPath);
                var multiFilter = BuildKDialogFilterString(request.Filters);
                if (!string.IsNullOrEmpty(multiFilter))
                    args.Add(multiFilter);
                break;

            default:
                args.Add("--getopenfilename");
                args.Add(startPath);
                var openFilter = BuildKDialogFilterString(request.Filters);
                if (!string.IsNullOrEmpty(openFilter))
                    args.Add(openFilter);
                break;
        }

        return args;
    }

    /// <summary>
    /// Parses the exit code, stdout, and stderr of a completed <c>zenity</c> or <c>kdialog</c> process.
    /// </summary>
    public static ExternalFileDialogResult ParseExternalProcessResult(
        LinuxNativeDialogBackend backend,
        int exitCode,
        string? stdout,
        string? stderr,
        NativeFileDialogMode mode)
    {
        if (exitCode == 0)
        {
            var rawLines = (stdout ?? string.Empty)
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .ToArray();

            if (rawLines.Length == 0)
                return new ExternalFileDialogResult(ExternalFileDialogOutcomeKind.Canceled, []);

            if (mode == NativeFileDialogMode.OpenFiles)
                return new ExternalFileDialogResult(ExternalFileDialogOutcomeKind.Selected, rawLines);

            return new ExternalFileDialogResult(ExternalFileDialogOutcomeKind.Selected, [rawLines[0]]);
        }

        var trimmedErr = (stderr ?? string.Empty).Trim();

        // Exit code 1 means user canceled in both zenity and kdialog — UNLESS stderr indicates
        // the toolkit itself failed to connect to a display or crashed before showing a dialog.
        if (exitCode == 1 && !LooksLikeFatalToolkitError(trimmedErr))
            return new ExternalFileDialogResult(ExternalFileDialogOutcomeKind.Canceled, []);

        var errMsg = string.IsNullOrEmpty(trimmedErr)
            ? $"{backend} exited with code {exitCode}."
            : trimmedErr;
        return new ExternalFileDialogResult(ExternalFileDialogOutcomeKind.Failed, [], errMsg);
    }

    private static bool LooksLikeFatalToolkitError(string stderr)
    {
        if (string.IsNullOrWhiteSpace(stderr))
            return false;

        return stderr.Contains("cannot open display", StringComparison.OrdinalIgnoreCase) ||
               stderr.Contains("failed to open display", StringComparison.OrdinalIgnoreCase) ||
               stderr.Contains("could not connect to display", StringComparison.OrdinalIgnoreCase) ||
               stderr.Contains("could not load the qt platform plugin", StringComparison.OrdinalIgnoreCase) ||
               stderr.Contains("no protocol specified", StringComparison.OrdinalIgnoreCase) ||
               stderr.Contains("unknown option", StringComparison.OrdinalIgnoreCase) ||
               stderr.Contains("segmentation fault", StringComparison.OrdinalIgnoreCase);
    }

    private static string BuildInitialFilePath(
        NativeFileDialogRequest request,
        bool ensureTrailingSeparatorForDirectory)
    {
        var dir = string.IsNullOrWhiteSpace(request.InitialDirectory)
            ? null
            : request.InitialDirectory.Trim();
        var file = string.IsNullOrWhiteSpace(request.SuggestedFileName)
            ? null
            : Path.GetFileName(request.SuggestedFileName.Trim());

        if (request.Mode == NativeFileDialogMode.SaveFile && !string.IsNullOrEmpty(file))
        {
            if (string.IsNullOrEmpty(dir))
                return file;

            var trimmedDir = dir.TrimEnd('/', '\\');
            return string.IsNullOrEmpty(trimmedDir)
                ? "/" + file
                : trimmedDir + "/" + file;
        }

        if (string.IsNullOrEmpty(dir))
            return string.Empty;

        if (ensureTrailingSeparatorForDirectory &&
            !dir.EndsWith('/') &&
            !dir.EndsWith('\\'))
        {
            return dir + "/";
        }

        return dir;
    }

    private static string BuildKDialogFilterString(IReadOnlyList<string> rawFilters)
    {
        if (rawFilters.Count == 0)
            return string.Empty;

        var segments = new List<string>();
        var hasWildcardAll = false;
        foreach (var raw in rawFilters)
        {
            var parsed = ParseGodotFilter(raw);
            if (parsed is null)
                continue;

            if (parsed.Patterns.Any(p => p is "*" or "*.*"))
                hasWildcardAll = true;

            var safeDesc = parsed.Description.Replace(";;", " - ", StringComparison.Ordinal);
            segments.Add($"{safeDesc} ({string.Join(" ", parsed.Patterns)})");
        }

        if (segments.Count == 0)
            return string.Empty;

        if (!hasWildcardAll)
            segments.Add("All Files (*)");

        return string.Join(";;", segments);
    }

    /// <summary>
    /// Adds uppercase variants for simple lowercase extension globs (e.g. <c>*.glb</c> -> <c>*.glb *.GLB</c>)
    /// so case-sensitive Linux GTK file choosers display files with uppercase extensions too.
    /// </summary>
    private static IReadOnlyList<string> ExpandLinuxCaseInsensitivePatterns(IReadOnlyList<string> patterns)
    {
        var expanded = new List<string>(patterns.Count * 2);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pattern in patterns)
        {
            if (seen.Add(pattern))
                expanded.Add(pattern);

            if (pattern.StartsWith("*.", StringComparison.Ordinal) && pattern.Length > 2)
            {
                var upper = "*." + pattern[2..].ToUpperInvariant();
                if (seen.Add(upper))
                    expanded.Add(upper);
            }
        }

        return expanded;
    }
}
