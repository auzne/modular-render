using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ModularRender.Core.Native;

[StructLayout(LayoutKind.Sequential)]
public struct MrSphConfigNative
{
    public int ParticleCount;
    public int EmitterMode;
    public uint Seed;
    public float DomainWidth;
    public float DomainHeight;
    public float DomainDepth;
    public float SmoothingRadius;
    public float RestDensity;
    public float Stiffness;
    public float Viscosity;
    public float Gravity;
    public float Damping;
    public float FixedDt;
}

[StructLayout(LayoutKind.Sequential)]
public struct MrSphColliderNative
{
    public float X;
    public float Y;
    public float Z;
    public float Radius;
    public float Vx;
    public float Vy;
    public float Vz;
}

[StructLayout(LayoutKind.Sequential)]
public struct MrVideoConfigNative
{
    public IntPtr OutputPathUtf8;
    public IntPtr CodecNameUtf8;
    public IntPtr ContainerFormatUtf8;
    public int Width;
    public int Height;
    public int Fps;
    public int Crf;
    public int BitrateKbps;
}

/// <summary>
/// Runtime discovery and capability summary for the optional C++ GDExtension (<c>modular_render_native</c>).
/// </summary>
public sealed record NativeModuleCapabilities
{
    public bool IsLoaded { get; init; }
    public string? LibraryPath { get; init; }
    public int AbiVersion { get; init; }
    public bool HasSphLiquidSolver { get; init; }
    public bool HasLibavEncoder { get; init; }
    public string LibavVersion { get; init; } = "unavailable";
    public string BuildInfo { get; init; } = "Native C++ GDExtension not loaded (managed C# / FFmpeg CLI fallback active)";

    public static NativeModuleCapabilities Unavailable { get; } = new();
}

/// <summary>
/// Dynamic cross-platform loader and C ABI bridge for the <c>modular_render_native</c> C++ GDExtension library.
/// Uses <see cref="NativeLibrary"/> so the app and tests degrade gracefully when native binaries are absent.
/// </summary>
public static class NativeModuleRuntime
{
    public const int ExpectedAbiVersion = 1;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetIntFn();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CopyStrFn(byte[] buffer, int bufferLen);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr SphCreateFn(ref MrSphConfigNative config);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DestroyHandleFn(IntPtr handle);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SphResetFn(IntPtr handle);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SphStepFn(IntPtr handle, MrSphColliderNative[]? colliders, int colliderCount);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SphEvaluateAtTimeFn(IntPtr handle, float targetTimeSeconds, MrSphColliderNative[]? colliders, int colliderCount);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SphCopyParticlesFn(IntPtr handle, float[] outXyzSpeed, int maxParticles);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate float SphGetTimeFn(IntPtr handle);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SphGetStepCountFn(IntPtr handle);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int LibavHasCodecFn(IntPtr codecNameUtf8);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr LibavCreateFn(
        ref MrVideoConfigNative config,
        byte[] resolvedCodecBuf,
        int resolvedCodecBufLen,
        byte[] errorBuf,
        int errorBufLen);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int LibavWriteRgba8Fn(
        IntPtr handle,
        byte[] rgbaData,
        int byteLength,
        byte[] errorBuf,
        int errorBufLen);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int LibavFinishFn(IntPtr handle, byte[] errorBuf, int errorBufLen);

    private static readonly object Sync = new();
    private static volatile bool _initialized;
    private static IntPtr _libraryHandle = IntPtr.Zero;
    private static NativeModuleCapabilities _capabilities = NativeModuleCapabilities.Unavailable;

    private static SphCreateFn? _sphCreate;
    private static DestroyHandleFn? _sphDestroy;
    private static SphResetFn? _sphReset;
    private static SphStepFn? _sphStep;
    private static SphEvaluateAtTimeFn? _sphEvaluateAtTime;
    private static SphCopyParticlesFn? _sphCopyParticles;
    private static SphGetTimeFn? _sphGetTime;
    private static SphGetStepCountFn? _sphGetStepCount;

    private static LibavHasCodecFn? _libavHasCodec;
    private static LibavCreateFn? _libavCreate;
    private static LibavWriteRgba8Fn? _libavWriteRgba8;
    private static LibavFinishFn? _libavFinish;
    private static DestroyHandleFn? _libavDestroy;

    public static NativeModuleCapabilities Capabilities
    {
        get
        {
            EnsureInitialized();
            return _capabilities;
        }
    }

    public static NativeModuleCapabilities Initialize(string? explicitLibraryPath = null)
    {
        lock (Sync)
        {
            if (_initialized && string.IsNullOrWhiteSpace(explicitLibraryPath))
                return _capabilities;

            TryLoadInternal(explicitLibraryPath);
            _initialized = true;
            return _capabilities;
        }
    }

    public static IReadOnlyList<string> GetCandidateLibraryPaths(string? explicitLibraryPath = null)
    {
        var results = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddCandidate(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;
            var full = Path.GetFullPath(path);
            if (seen.Add(full))
                results.Add(full);
        }

        if (!string.IsNullOrWhiteSpace(explicitLibraryPath))
            AddCandidate(explicitLibraryPath);

        var (platformSubdir, fileName) = GetPlatformLibraryInfo();

        var searchRoots = new List<string>();
        if (!string.IsNullOrWhiteSpace(AppContext.BaseDirectory))
            searchRoots.Add(AppContext.BaseDirectory);

        foreach (var root in searchRoots)
        {
            AddCandidate(Path.Combine(root, fileName));
            AddCandidate(Path.Combine(root, "addons", "modular_render_native", "bin", platformSubdir, fileName));
            AddCandidate(Path.Combine(root, "bin", platformSubdir, fileName));

            // Walk upward to locate repo root or macOS .app bundle Resources
            var dir = new DirectoryInfo(root);
            for (var depth = 0; depth < 7 && dir is not null; depth++, dir = dir.Parent)
            {
                AddCandidate(Path.Combine(dir.FullName, "addons", "modular_render_native", "bin", platformSubdir, fileName));
                AddCandidate(Path.Combine(dir.FullName, "src", "ModularRender.App", "addons", "modular_render_native", "bin", platformSubdir, fileName));
                AddCandidate(Path.Combine(dir.FullName, "Resources", "addons", "modular_render_native", "bin", platformSubdir, fileName));
                AddCandidate(Path.Combine(dir.FullName, "Frameworks", fileName));
            }
        }

        return results;
    }

    public static IntPtr SphCreate(MrSphConfigNative config)
    {
        EnsureInitialized();
        if (!_capabilities.HasSphLiquidSolver || _sphCreate is null)
            return IntPtr.Zero;
        return _sphCreate(ref config);
    }

    public static void SphDestroy(IntPtr handle)
    {
        if (handle != IntPtr.Zero && _sphDestroy is not null)
            _sphDestroy(handle);
    }

    public static bool SphReset(IntPtr handle) =>
        handle != IntPtr.Zero && _sphReset is not null && _sphReset(handle) == 0;

    public static bool SphStep(IntPtr handle, MrSphColliderNative[]? colliders, int colliderCount)
    {
        if (handle == IntPtr.Zero || _sphStep is null || colliderCount < 0)
            return false;
        if (colliderCount > (colliders?.Length ?? 0))
            return false;
        return _sphStep(handle, colliderCount > 0 ? colliders : null, colliderCount) == 0;
    }

    public static bool SphEvaluateAtTime(
        IntPtr handle,
        float targetTimeSeconds,
        MrSphColliderNative[]? colliders,
        int colliderCount)
    {
        if (handle == IntPtr.Zero || _sphEvaluateAtTime is null || colliderCount < 0)
            return false;
        if (colliderCount > (colliders?.Length ?? 0))
            return false;
        return _sphEvaluateAtTime(handle, targetTimeSeconds, colliderCount > 0 ? colliders : null, colliderCount) == 0;
    }

    public static int SphCopyParticles(IntPtr handle, float[] outXyzSpeed, int maxParticles)
    {
        if (handle == IntPtr.Zero || _sphCopyParticles is null || outXyzSpeed is null || maxParticles <= 0)
            return 0;
        var safeMax = Math.Min(maxParticles, outXyzSpeed.Length / 4);
        if (safeMax <= 0)
            return 0;
        return _sphCopyParticles(handle, outXyzSpeed, safeMax);
    }

    public static float SphGetTime(IntPtr handle) =>
        handle != IntPtr.Zero && _sphGetTime is not null ? _sphGetTime(handle) : 0f;

    public static int SphGetStepCount(IntPtr handle) =>
        handle != IntPtr.Zero && _sphGetStepCount is not null ? _sphGetStepCount(handle) : 0;

    public static bool LibavHasCodec(string? codecName)
    {
        EnsureInitialized();
        if (!_capabilities.HasLibavEncoder || _libavHasCodec is null || string.IsNullOrWhiteSpace(codecName))
            return false;

        var ptr = Marshal.StringToCoTaskMemUTF8(codecName.Trim());
        try
        {
            return _libavHasCodec(ptr) != 0;
        }
        finally
        {
            Marshal.FreeCoTaskMem(ptr);
        }
    }

    public static IntPtr LibavEncoderCreate(
        string outputPath,
        string? codecName,
        string? containerFormat,
        int width,
        int height,
        int fps,
        int crf,
        int bitrateKbps,
        out string resolvedCodec,
        out string error)
    {
        EnsureInitialized();
        resolvedCodec = string.Empty;
        error = string.Empty;

        if (!_capabilities.HasLibavEncoder || _libavCreate is null)
        {
            error = "Native libav video encoder is not available.";
            return IntPtr.Zero;
        }

        IntPtr pathPtr = IntPtr.Zero;
        IntPtr codecPtr = IntPtr.Zero;
        IntPtr fmtPtr = IntPtr.Zero;
        try
        {
            pathPtr = Marshal.StringToCoTaskMemUTF8(outputPath);
            codecPtr = string.IsNullOrWhiteSpace(codecName) ? IntPtr.Zero : Marshal.StringToCoTaskMemUTF8(codecName.Trim());
            fmtPtr = string.IsNullOrWhiteSpace(containerFormat) ? IntPtr.Zero : Marshal.StringToCoTaskMemUTF8(containerFormat.Trim());
            var cfg = new MrVideoConfigNative
            {
                OutputPathUtf8 = pathPtr,
                CodecNameUtf8 = codecPtr,
                ContainerFormatUtf8 = fmtPtr,
                Width = width,
                Height = height,
                Fps = fps,
                Crf = crf,
                BitrateKbps = bitrateKbps
            };

            var codecBuf = new byte[128];
            var errBuf = new byte[512];
            var handle = _libavCreate(ref cfg, codecBuf, codecBuf.Length, errBuf, errBuf.Length);
            resolvedCodec = DecodeUtf8Z(codecBuf);
            error = DecodeUtf8Z(errBuf);
            return handle;
        }
        finally
        {
            if (pathPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(pathPtr);
            if (codecPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(codecPtr);
            if (fmtPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(fmtPtr);
        }
    }

    public static bool LibavEncoderWriteRgba8(IntPtr handle, byte[] rgbaData, int byteLength, out string error)
    {
        error = string.Empty;
        if (handle == IntPtr.Zero || _libavWriteRgba8 is null)
        {
            error = "Native libav encoder handle is not open.";
            return false;
        }

        if (rgbaData is null || byteLength < 0 || byteLength > rgbaData.Length)
        {
            error = "Invalid RGBA frame buffer or byte length.";
            return false;
        }

        var errBuf = new byte[512];
        var status = _libavWriteRgba8(handle, rgbaData, byteLength, errBuf, errBuf.Length);
        if (status != 0)
        {
            error = DecodeUtf8Z(errBuf);
            return false;
        }

        return true;
    }

    public static bool LibavEncoderFinish(IntPtr handle, out string error)
    {
        error = string.Empty;
        if (handle == IntPtr.Zero || _libavFinish is null)
            return true;

        var errBuf = new byte[512];
        var status = _libavFinish(handle, errBuf, errBuf.Length);
        if (status != 0)
        {
            error = DecodeUtf8Z(errBuf);
            return false;
        }

        return true;
    }

    public static void LibavEncoderDestroy(IntPtr handle)
    {
        if (handle != IntPtr.Zero && _libavDestroy is not null)
            _libavDestroy(handle);
    }

    private static void EnsureInitialized()
    {
        if (_initialized)
            return;

        Initialize();
    }

    private static void TryLoadInternal(string? explicitLibraryPath)
    {
        if (_libraryHandle != IntPtr.Zero && string.IsNullOrWhiteSpace(explicitLibraryPath))
            return;

        if (_libraryHandle != IntPtr.Zero)
        {
            NativeLibrary.Free(_libraryHandle);
            _libraryHandle = IntPtr.Zero;
            ClearDelegates();
        }

        foreach (var candidate in GetCandidateLibraryPaths(explicitLibraryPath))
        {
            if (!File.Exists(candidate))
                continue;

            if (!NativeLibrary.TryLoad(candidate, out var handle))
                continue;

            if (!BindExports(handle, candidate))
            {
                NativeLibrary.Free(handle);
                continue;
            }

            _libraryHandle = handle;
            return;
        }

        ClearDelegates();
        _capabilities = NativeModuleCapabilities.Unavailable;
    }

    private static void ClearDelegates()
    {
        _sphCreate = null;
        _sphDestroy = null;
        _sphReset = null;
        _sphStep = null;
        _sphEvaluateAtTime = null;
        _sphCopyParticles = null;
        _sphGetTime = null;
        _sphGetStepCount = null;
        _libavHasCodec = null;
        _libavCreate = null;
        _libavWriteRgba8 = null;
        _libavFinish = null;
        _libavDestroy = null;
    }

    private static bool BindExports(IntPtr handle, string loadedPath)
    {
        var getAbi = TryGetDelegate<GetIntFn>(handle, "mr_native_get_abi_version");
        if (getAbi is null)
            return false;

        var abi = getAbi();
        if (abi != ExpectedAbiVersion)
            return false;

        var hasSphFn = TryGetDelegate<GetIntFn>(handle, "mr_native_has_sph_solver");
        var hasLibavFn = TryGetDelegate<GetIntFn>(handle, "mr_native_has_libav_encoder");
        var getLibavVer = TryGetDelegate<CopyStrFn>(handle, "mr_native_get_libav_version");
        var getBuildInfo = TryGetDelegate<CopyStrFn>(handle, "mr_native_get_build_info");

        _sphCreate = TryGetDelegate<SphCreateFn>(handle, "mr_sph_create");
        _sphDestroy = TryGetDelegate<DestroyHandleFn>(handle, "mr_sph_destroy");
        _sphReset = TryGetDelegate<SphResetFn>(handle, "mr_sph_reset");
        _sphStep = TryGetDelegate<SphStepFn>(handle, "mr_sph_step");
        _sphEvaluateAtTime = TryGetDelegate<SphEvaluateAtTimeFn>(handle, "mr_sph_evaluate_at_time");
        _sphCopyParticles = TryGetDelegate<SphCopyParticlesFn>(handle, "mr_sph_copy_particles");
        _sphGetTime = TryGetDelegate<SphGetTimeFn>(handle, "mr_sph_get_time");
        _sphGetStepCount = TryGetDelegate<SphGetStepCountFn>(handle, "mr_sph_get_step_count");

        _libavHasCodec = TryGetDelegate<LibavHasCodecFn>(handle, "mr_libav_has_codec");
        _libavCreate = TryGetDelegate<LibavCreateFn>(handle, "mr_libav_encoder_create");
        _libavWriteRgba8 = TryGetDelegate<LibavWriteRgba8Fn>(handle, "mr_libav_encoder_write_rgba8");
        _libavFinish = TryGetDelegate<LibavFinishFn>(handle, "mr_libav_encoder_finish");
        _libavDestroy = TryGetDelegate<DestroyHandleFn>(handle, "mr_libav_encoder_destroy");

        var hasSph = hasSphFn is not null && hasSphFn() != 0 &&
                     _sphCreate is not null && _sphDestroy is not null &&
                     _sphEvaluateAtTime is not null && _sphCopyParticles is not null;

        var hasLibav = hasLibavFn is not null && hasLibavFn() != 0 &&
                       _libavCreate is not null && _libavWriteRgba8 is not null &&
                       _libavFinish is not null && _libavDestroy is not null;

        var libavBuf = new byte[128];
        if (getLibavVer is not null)
            getLibavVer(libavBuf, libavBuf.Length);

        var infoBuf = new byte[256];
        if (getBuildInfo is not null)
            getBuildInfo(infoBuf, infoBuf.Length);

        _capabilities = new NativeModuleCapabilities
        {
            IsLoaded = true,
            LibraryPath = loadedPath,
            AbiVersion = abi,
            HasSphLiquidSolver = hasSph,
            HasLibavEncoder = hasLibav,
            LibavVersion = DecodeUtf8Z(libavBuf),
            BuildInfo = DecodeUtf8Z(infoBuf)
        };

        return true;
    }

    private static T? TryGetDelegate<T>(IntPtr handle, string exportName) where T : Delegate
    {
        return NativeLibrary.TryGetExport(handle, exportName, out var symbol)
            ? Marshal.GetDelegateForFunctionPointer<T>(symbol)
            : null;
    }

    private static (string Subdir, string FileName) GetPlatformLibraryInfo()
    {
        if (OperatingSystem.IsWindows())
            return ("windows", "modular_render_native.dll");
        if (OperatingSystem.IsMacOS())
            return ("macos", "libmodular_render_native.dylib");
        return ("linux", "libmodular_render_native.so");
    }

    private static string DecodeUtf8Z(byte[] buf)
    {
        var len = Array.IndexOf(buf, (byte)0);
        if (len < 0)
            len = buf.Length;
        return len == 0 ? string.Empty : Encoding.UTF8.GetString(buf, 0, len);
    }
}
