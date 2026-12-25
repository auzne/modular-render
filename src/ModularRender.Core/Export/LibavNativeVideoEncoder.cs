using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Native;

namespace ModularRender.Core.Export;

/// <summary>
/// Direct in-process C++ <c>libavcodec</c>/<c>libavformat</c>/<c>libswscale</c> implementation of
/// <see cref="IVideoEncoder"/> backed by the <c>modular_render_native</c> GDExtension.
/// Eliminates subprocess stdin piping overhead for supported software codecs when available.
/// </summary>
public sealed class LibavNativeVideoEncoder : IVideoEncoder
{
    private IntPtr _handle = IntPtr.Zero;
    private int _expectedFrameBytes;
    private byte[]? _copyScratch;
    private bool _finished;
    private bool _disposed;

    public string? ResolvedVideoCodec { get; private set; }

    /// <summary>
    /// Returns <c>true</c> when the native C++ <c>libav</c> encoder is loaded and suitable for
    /// <paramref name="settings"/> (no external audio muxing and non-GPU-CLI hardware codec).
    /// </summary>
    public static bool IsAvailableFor(VideoExportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!NativeModuleRuntime.Capabilities.HasLibavEncoder)
            return false;

        // Audio track muxing and GPU hardware CLI pipelines remain handled by FfmpegCliVideoEncoder.
        if (!string.IsNullOrWhiteSpace(settings.AudioInputPath))
            return false;
        if (FfmpegHardwareEncoders.IsHardwareCodec(settings.VideoCodec))
            return false;
        if (settings.PixelFormat != VideoPixelFormat.Rgba8)
            return false;
        if ((settings.Width % 2) != 0 || (settings.Height % 2) != 0)
            return false;

        if (!string.IsNullOrWhiteSpace(settings.VideoCodec) &&
            !NativeModuleRuntime.LibavHasCodec(settings.VideoCodec))
        {
            return false;
        }

        return true;
    }

    public ValueTask BeginAsync(VideoExportSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        cancellationToken.ThrowIfCancellationRequested();

        if (_disposed)
            throw new ObjectDisposedException(nameof(LibavNativeVideoEncoder));
        if (_handle != IntPtr.Zero)
            throw new InvalidOperationException("LibavNativeVideoEncoder session is already active.");

        if (!NativeModuleRuntime.Capabilities.HasLibavEncoder)
            throw new InvalidOperationException("Native libav video encoder is not available in this build.");

        var dir = Path.GetDirectoryName(Path.GetFullPath(settings.OutputPath));
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        _handle = NativeModuleRuntime.LibavEncoderCreate(
            outputPath: settings.OutputPath,
            codecName: settings.VideoCodec,
            containerFormat: settings.ContainerFormat,
            width: settings.Width,
            height: settings.Height,
            fps: settings.FramesPerSecond,
            crf: settings.Crf,
            bitrateKbps: 0,
            out var resolvedCodec,
            out var error);

        if (_handle == IntPtr.Zero)
            throw new InvalidOperationException($"Native libav encoder failed to initialize: {error}");

        ResolvedVideoCodec = string.IsNullOrWhiteSpace(resolvedCodec) ? settings.VideoCodec : resolvedCodec;
        _expectedFrameBytes = settings.Width * settings.Height * 4;
        _finished = false;
        return ValueTask.CompletedTask;
    }

    public ValueTask WriteRgbaFrameAsync(ReadOnlyMemory<byte> rgbaFrameData, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_handle == IntPtr.Zero || _finished)
            throw new InvalidOperationException("LibavNativeVideoEncoder is not open.");
        if (rgbaFrameData.Length < _expectedFrameBytes)
            throw new ArgumentException($"Expected at least {_expectedFrameBytes} RGBA8 bytes, got {rgbaFrameData.Length}.", nameof(rgbaFrameData));

        byte[] buffer;
        if (MemoryMarshal.TryGetArray(rgbaFrameData, out var segment) && segment.Array is not null && segment.Offset == 0)
        {
            buffer = segment.Array;
        }
        else
        {
            if (_copyScratch is null || _copyScratch.Length < _expectedFrameBytes)
                _copyScratch = new byte[_expectedFrameBytes];
            rgbaFrameData.Span[.._expectedFrameBytes].CopyTo(_copyScratch);
            buffer = _copyScratch;
        }

        if (!NativeModuleRuntime.LibavEncoderWriteRgba8(_handle, buffer, _expectedFrameBytes, out var error))
            throw new IOException($"Native libav frame encode failed: {error}");

        return ValueTask.CompletedTask;
    }

    public ValueTask FinishAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_handle == IntPtr.Zero || _finished)
            return ValueTask.CompletedTask;

        _finished = true;
        var ok = NativeModuleRuntime.LibavEncoderFinish(_handle, out var error);
        NativeModuleRuntime.LibavEncoderDestroy(_handle);
        _handle = IntPtr.Zero;

        if (!ok)
            throw new IOException($"Native libav finish failed: {error}");

        return ValueTask.CompletedTask;
    }

    ~LibavNativeVideoEncoder()
    {
        ReleaseNativeHandle();
    }

    public ValueTask DisposeAsync()
    {
        if (_disposed)
            return ValueTask.CompletedTask;

        _disposed = true;
        ReleaseNativeHandle();
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    private void ReleaseNativeHandle()
    {
        var handle = System.Threading.Interlocked.Exchange(ref _handle, IntPtr.Zero);
        if (handle != IntPtr.Zero)
            NativeModuleRuntime.LibavEncoderDestroy(handle);
    }
}
