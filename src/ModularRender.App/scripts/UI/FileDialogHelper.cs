using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularRender.Core.Settings;

namespace ModularRender.App.UI;

/// <summary>
/// Unified file and folder picker service for the entire desktop app.
/// <para>
/// Honors <see cref="GlobalUseNativeFileDialogsProvider"/> (backed by <c>AppSettings.UseNativeFileDialogs</c>)
/// across every workspace modal and inspector panel, and implements a resilient 3-tier strategy on Linux:
/// <list type="number">
/// <item>Godot's OS native portal (<see cref="DisplayServer.FileDialogShow"/>)</item>
/// <item>Direct Linux CLI native file pickers (<c>zenity</c> with <c>GTK_USE_PORTAL=0</c>, or <c>kdialog</c>)
/// when XDG Desktop Portals are unavailable, error out, fast-fail, or silently hang (e.g. Wayland compositors
/// such as Niri without a working portal backend)</item>
/// <item>Godot's built-in <see cref="FileDialog"/> (<c>UseNativeDialog = false</c>) with <c>Escape</c>-to-close</item>
/// </list>
/// </para>
/// </summary>
public static class FileDialogHelper
{
    private const double LinuxPortalFastFailThresholdMs = 400.0;
    private const double LinuxPortalSilentHangThresholdMs = 1000.0;

    private static string? _lastUsedDirectory;
    private static bool _linuxPortalUnavailableThisSession;
    private static int _linuxPortalFastFailureCount;
    private static int _pendingPortalCount;
    private static long _lastPortalStartTimestamp;

    /// <summary>
    /// Global provider wired by <see cref="MainWorkspace"/> to read <c>AppSettings.UseNativeFileDialogs</c>
    /// dynamically for every file/folder picker in the application.
    /// </summary>
    public static Func<bool>? GlobalUseNativeFileDialogsProvider { get; set; }

    /// <summary>
    /// Resets session-level portal failure tracking (e.g. after toggling native file dialogs in Settings).
    /// </summary>
    public static void ResetSessionPortalState()
    {
        _linuxPortalUnavailableThisSession = false;
        _linuxPortalFastFailureCount = 0;
        _pendingPortalCount = 0;
    }

    /// <summary>
    /// Returns the effective native-dialog preference for the current runtime environment.
    /// </summary>
    public static bool ShouldUseNativeDialogs(bool? overridePreference = null)
    {
        if (IsHeadlessDisplay())
            return false;

        return overridePreference ?? (GlobalUseNativeFileDialogsProvider?.Invoke() ?? true);
    }

    /// <summary>
    /// Shows a file or directory picker using the 3-tier native/fallback pipeline.
    /// </summary>
    public static void Show(
        Node parent,
        string title,
        FileDialog.FileModeEnum fileMode,
        string[]? filters = null,
        string? currentDir = null,
        string? currentFile = null,
        Action<string>? onFileSelected = null,
        Action<string[]>? onFilesSelected = null,
        Action<string>? onDirSelected = null,
        Action? onCanceled = null,
        Vector2I? size = null,
        bool? useNativeOverride = null)
    {
        ArgumentNullException.ThrowIfNull(parent);
        if (!GodotObject.IsInstanceValid(parent))
            return;

        var isHeadless = IsHeadlessDisplay();
        var useNative = !isHeadless && (useNativeOverride ?? (GlobalUseNativeFileDialogsProvider?.Invoke() ?? true));
        var normalizedFilters = fileMode == FileDialog.FileModeEnum.OpenDir
            ? []
            : NativeFileDialogCommandBuilder.NormalizeGodotFilters(filters);
        var effectiveDir = ResolveInitialDirectory(currentDir);
        var effectiveFile = fileMode == FileDialog.FileModeEnum.SaveFile
            ? (currentFile ?? string.Empty).Trim()
            : string.Empty;

        if (!useNative)
        {
            ShowGodotBuiltInDialog(
                parent,
                title,
                fileMode,
                normalizedFilters,
                effectiveDir,
                effectiveFile,
                onFileSelected,
                onFilesSelected,
                onDirSelected,
                onCanceled,
                size);
            return;
        }

        // If a previous Linux XDG portal call never returned a callback after >1s and the user
        // had to click Browse again, assume the desktop portal is silently dropping requests.
        if (OperatingSystem.IsLinux() &&
            !_linuxPortalUnavailableThisSession &&
            _pendingPortalCount > 0 &&
            Stopwatch.GetElapsedTime(_lastPortalStartTimestamp).TotalMilliseconds >= LinuxPortalSilentHangThresholdMs)
        {
            _linuxPortalUnavailableThisSession = true;
            _pendingPortalCount = 0;
            GD.PushWarning("[FileDialogHelper] XDG desktop portal did not respond to a previous request; falling back to zenity/kdialog or Godot built-in dialog for this session.");
        }

        // Tier 1: Godot DisplayServer native dialog (Windows/macOS/Linux XDG portal).
        if (DisplayServer.HasFeature(DisplayServer.Feature.NativeDialogFile) &&
            !(OperatingSystem.IsLinux() && _linuxPortalUnavailableThisSession))
        {
            var displayMode = MapDisplayServerMode(fileMode);
            var startedAt = Stopwatch.GetTimestamp();
            _pendingPortalCount++;
            _lastPortalStartTimestamp = startedAt;

            var callback = Callable.From<bool, string[], int>((status, selectedPaths, _) =>
            {
                if (_pendingPortalCount > 0)
                    _pendingPortalCount--;

                if (!GodotObject.IsInstanceValid(parent))
                    return;

                if (status && selectedPaths is { Length: > 0 })
                {
                    _linuxPortalFastFailureCount = 0;
                    DispatchSelection(fileMode, selectedPaths, onFileSelected, onFilesSelected, onDirSelected);
                    return;
                }

                // On Linux, if the XDG portal rejects the call immediately (e.g. broken portal backend,
                // missing Nautilus under xdg-desktop-portal-gnome on Niri, or D-Bus activation error),
                // Godot invokes the callback with status=false almost instantaneously (<350 ms).
                var elapsedMs = Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
                if (OperatingSystem.IsLinux() && elapsedMs <= LinuxPortalFastFailThresholdMs)
                {
                    _linuxPortalFastFailureCount++;
                    if (_linuxPortalFastFailureCount >= 2)
                        _linuxPortalUnavailableThisSession = true;

                    GD.PushWarning($"[FileDialogHelper] Linux XDG portal closed immediately ({elapsedMs:F0} ms); trying zenity/kdialog fallback.");
                    ShowLinuxCliOrGodotFallback(
                        parent,
                        title,
                        fileMode,
                        normalizedFilters,
                        effectiveDir,
                        effectiveFile,
                        onFileSelected,
                        onFilesSelected,
                        onDirSelected,
                        onCanceled,
                        size);
                    return;
                }

                onCanceled?.Invoke();
            });

            var err = DisplayServer.FileDialogShow(
                title,
                effectiveDir,
                effectiveFile,
                showHidden: false,
                displayMode,
                normalizedFilters,
                callback);

            if (err == Error.Ok)
                return;

            if (_pendingPortalCount > 0)
                _pendingPortalCount--;

            if (OperatingSystem.IsLinux())
                _linuxPortalUnavailableThisSession = true;

            GD.PushWarning($"[FileDialogHelper] DisplayServer.FileDialogShow failed ({err}); falling back.");
        }

        // Tier 2 (Linux): zenity / kdialog -> Tier 3: Godot built-in FileDialog.
        if (OperatingSystem.IsLinux())
        {
            ShowLinuxCliOrGodotFallback(
                parent,
                title,
                fileMode,
                normalizedFilters,
                effectiveDir,
                effectiveFile,
                onFileSelected,
                onFilesSelected,
                onDirSelected,
                onCanceled,
                size);
            return;
        }

        // Tier 3 (Windows/macOS fallback when DisplayServer native dialog is unavailable).
        ShowGodotBuiltInDialog(
            parent,
            title,
            fileMode,
            normalizedFilters,
            effectiveDir,
            effectiveFile,
            onFileSelected,
            onFilesSelected,
            onDirSelected,
            onCanceled,
            size);
    }

    private static void ShowLinuxCliOrGodotFallback(
        Node parent,
        string title,
        FileDialog.FileModeEnum fileMode,
        string[] normalizedFilters,
        string effectiveDir,
        string effectiveFile,
        Action<string>? onFileSelected,
        Action<string[]>? onFilesSelected,
        Action<string>? onDirSelected,
        Action? onCanceled,
        Vector2I? size)
    {
        var backends = DiscoverAvailableLinuxBackends();
        if (backends.Count == 0)
        {
            ShowGodotBuiltInDialog(
                parent,
                title,
                fileMode,
                normalizedFilters,
                effectiveDir,
                effectiveFile,
                onFileSelected,
                onFilesSelected,
                onDirSelected,
                onCanceled,
                size);
            return;
        }

        var nativeMode = MapNativeMode(fileMode);
        var request = new NativeFileDialogRequest(
            Title: title,
            Mode: nativeMode,
            Filters: normalizedFilters,
            InitialDirectory: effectiveDir,
            SuggestedFileName: effectiveFile);

        _ = Task.Run(async () =>
        {
            ExternalFileDialogResult finalResult = new(ExternalFileDialogOutcomeKind.Failed, [], "No Linux native picker succeeded.");
            foreach (var (backend, executablePath) in backends)
            {
                finalResult = await RunLinuxCliBackendAsync(backend, executablePath, request).ConfigureAwait(false);
                if (finalResult.Kind != ExternalFileDialogOutcomeKind.Failed)
                    break;

                GD.PushWarning($"[FileDialogHelper] {backend} fallback failed: {finalResult.ErrorMessage}");
            }

            Callable.From(() =>
            {
                if (!GodotObject.IsInstanceValid(parent))
                    return;

                switch (finalResult.Kind)
                {
                    case ExternalFileDialogOutcomeKind.Selected when finalResult.Paths.Count > 0:
                        DispatchSelection(
                            fileMode,
                            finalResult.Paths.ToArray(),
                            onFileSelected,
                            onFilesSelected,
                            onDirSelected);
                        break;

                    case ExternalFileDialogOutcomeKind.Canceled:
                        onCanceled?.Invoke();
                        break;

                    default:
                        ShowGodotBuiltInDialog(
                            parent,
                            title,
                            fileMode,
                            normalizedFilters,
                            effectiveDir,
                            effectiveFile,
                            onFileSelected,
                            onFilesSelected,
                            onDirSelected,
                            onCanceled,
                            size);
                        break;
                }
            }).CallDeferred();
        });
    }

    private static async Task<ExternalFileDialogResult> RunLinuxCliBackendAsync(
        LinuxNativeDialogBackend backend,
        string executablePath,
        NativeFileDialogRequest request)
    {
        try
        {
            var args = backend == LinuxNativeDialogBackend.Zenity
                ? NativeFileDialogCommandBuilder.BuildZenityArguments(request)
                : NativeFileDialogCommandBuilder.BuildKDialogArguments(request);

            var psi = new ProcessStartInfo
            {
                FileName = executablePath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            // Bypass broken XDG portals when falling back to GTK Zenity so it opens directly
            // on Wayland/X11 (e.g. Niri/Hyprland/Sway) instead of re-entering the failed portal.
            if (backend == LinuxNativeDialogBackend.Zenity)
                psi.Environment["GTK_USE_PORTAL"] = "0";

            foreach (var arg in args)
                psi.ArgumentList.Add(arg);

            using var process = Process.Start(psi);
            if (process is null)
                return new ExternalFileDialogResult(ExternalFileDialogOutcomeKind.Failed, [], $"Could not start {executablePath}.");

            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync().ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);

            return NativeFileDialogCommandBuilder.ParseExternalProcessResult(
                backend,
                process.ExitCode,
                stdout,
                stderr,
                request.Mode);
        }
        catch (Exception ex)
        {
            return new ExternalFileDialogResult(ExternalFileDialogOutcomeKind.Failed, [], ex.Message);
        }
    }

    private static void ShowGodotBuiltInDialog(
        Node parent,
        string title,
        FileDialog.FileModeEnum fileMode,
        string[] normalizedFilters,
        string effectiveDir,
        string effectiveFile,
        Action<string>? onFileSelected,
        Action<string[]>? onFilesSelected,
        Action<string>? onDirSelected,
        Action? onCanceled,
        Vector2I? size)
    {
        if (!GodotObject.IsInstanceValid(parent))
            return;

        var requestedSize = size ?? new Vector2I(780, 520);
        var dialog = new FileDialog
        {
            Title = title,
            FileMode = fileMode,
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = false,
            Exclusive = true,
            Transient = true,
            Size = requestedSize,
            MinSize = new Vector2I(420, 300)
        };

        if (normalizedFilters.Length > 0)
            dialog.Filters = normalizedFilters;

        if (!string.IsNullOrWhiteSpace(effectiveDir) && Directory.Exists(effectiveDir))
            dialog.CurrentDir = effectiveDir;

        if (fileMode == FileDialog.FileModeEnum.SaveFile && !string.IsNullOrWhiteSpace(effectiveFile))
            dialog.CurrentFile = effectiveFile;

        var completed = false;
        void Finish(Action? callback)
        {
            if (completed)
                return;
            completed = true;
            if (GodotObject.IsInstanceValid(dialog))
                dialog.QueueFree();
            callback?.Invoke();
        }

        dialog.FileSelected += path => Finish(() =>
            DispatchSelection(fileMode, [path], onFileSelected, onFilesSelected, onDirSelected));
        dialog.FilesSelected += paths => Finish(() =>
            DispatchSelection(fileMode, paths, onFileSelected, onFilesSelected, onDirSelected));
        dialog.DirSelected += dir => Finish(() =>
            DispatchSelection(fileMode, [dir], onFileSelected, onFilesSelected, onDirSelected));
        dialog.Canceled += () => Finish(onCanceled);

        DialogEscapeHelper.Attach(dialog);
        parent.AddChild(dialog);
        dialog.PopupCenteredClamped(requestedSize, 0.9f);
    }

    private static void DispatchSelection(
        FileDialog.FileModeEnum fileMode,
        string[] selectedPaths,
        Action<string>? onFileSelected,
        Action<string[]>? onFilesSelected,
        Action<string>? onDirSelected)
    {
        if (selectedPaths is null || selectedPaths.Length == 0)
            return;

        RememberDirectory(fileMode, selectedPaths[0]);

        switch (fileMode)
        {
            case FileDialog.FileModeEnum.OpenDir:
                onDirSelected?.Invoke(selectedPaths[0]);
                break;

            case FileDialog.FileModeEnum.OpenFiles:
                if (onFilesSelected is not null)
                    onFilesSelected(selectedPaths);
                else
                    onFileSelected?.Invoke(selectedPaths[0]);
                break;

            default:
                onFileSelected?.Invoke(selectedPaths[0]);
                break;
        }
    }

    private static void RememberDirectory(FileDialog.FileModeEnum fileMode, string selectedPath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(selectedPath))
                return;

            var dir = fileMode == FileDialog.FileModeEnum.OpenDir
                ? selectedPath
                : Path.GetDirectoryName(selectedPath);

            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                _lastUsedDirectory = Path.GetFullPath(dir);
        }
        catch (Exception)
        {
            // Ignore malformed paths.
        }
    }

    private static string ResolveInitialDirectory(string? requestedDir)
    {
        if (!string.IsNullOrWhiteSpace(requestedDir) && Directory.Exists(requestedDir))
            return Path.GetFullPath(requestedDir);

        if (!string.IsNullOrWhiteSpace(_lastUsedDirectory) && Directory.Exists(_lastUsedDirectory))
            return _lastUsedDirectory;

        try
        {
            var docs = OS.GetSystemDir(OS.SystemDir.Documents);
            if (!string.IsNullOrWhiteSpace(docs) && Directory.Exists(docs))
                return Path.GetFullPath(docs);
        }
        catch (Exception)
        {
            // Ignore OS dir errors in constrained environments.
        }

        var home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(home) && Directory.Exists(home))
            return Path.GetFullPath(home);

        return Directory.GetCurrentDirectory();
    }

    private static List<(LinuxNativeDialogBackend Backend, string Path)> DiscoverAvailableLinuxBackends()
    {
        var order = NativeFileDialogCommandBuilder.GetPreferredLinuxBackends(
            System.Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP"),
            System.Environment.GetEnvironmentVariable("DESKTOP_SESSION"));

        var found = new List<(LinuxNativeDialogBackend, string)>();
        foreach (var backend in order)
        {
            var exeName = backend == LinuxNativeDialogBackend.Zenity ? "zenity" : "kdialog";
            var path = FindExecutableOnPath(exeName);
            if (!string.IsNullOrEmpty(path))
                found.Add((backend, path));
        }

        return found;
    }

    private static string? FindExecutableOnPath(string binaryName)
    {
        var pathEnv = System.Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
            return null;

        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var candidate = Path.Combine(dir, binaryName);
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    private static bool IsHeadlessDisplay() =>
        string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);

    private static DisplayServer.FileDialogMode MapDisplayServerMode(FileDialog.FileModeEnum mode) => mode switch
    {
        FileDialog.FileModeEnum.OpenFiles => DisplayServer.FileDialogMode.OpenFiles,
        FileDialog.FileModeEnum.OpenDir => DisplayServer.FileDialogMode.OpenDir,
        FileDialog.FileModeEnum.OpenAny => DisplayServer.FileDialogMode.OpenAny,
        FileDialog.FileModeEnum.SaveFile => DisplayServer.FileDialogMode.SaveFile,
        _ => DisplayServer.FileDialogMode.OpenFile
    };

    private static NativeFileDialogMode MapNativeMode(FileDialog.FileModeEnum mode) => mode switch
    {
        FileDialog.FileModeEnum.OpenFiles => NativeFileDialogMode.OpenFiles,
        FileDialog.FileModeEnum.OpenDir => NativeFileDialogMode.OpenDir,
        FileDialog.FileModeEnum.SaveFile => NativeFileDialogMode.SaveFile,
        _ => NativeFileDialogMode.OpenFile
    };
}
