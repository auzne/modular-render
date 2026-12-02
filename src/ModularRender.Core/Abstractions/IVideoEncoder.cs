using System;
using System.Threading;
using System.Threading.Tasks;

namespace ModularRender.Core.Abstractions;

public enum VideoPixelFormat
{
    Rgba8,
    RgbaHalf
}

public sealed record VideoExportSettings(
    string OutputPath,
    int Width,
    int Height,
    int FramesPerSecond,
    string ContainerFormat = "mp4",
    string VideoCodec = "libx264",
    int Crf = 18,
    VideoPixelFormat PixelFormat = VideoPixelFormat.Rgba8,
    string? AudioInputPath = null,
    string AudioCodec = "aac"
);

/// <summary>
/// Abstraction over deterministic frame-by-frame video encoding.
/// Phase 2 starts with an FFmpeg CLI stdin raw-frame piping implementation,
/// and allows adding a native C++ libav GDExtension backend later.
/// </summary>
public interface IVideoEncoder : IAsyncDisposable
{
    ValueTask BeginAsync(VideoExportSettings settings, CancellationToken cancellationToken = default);
    ValueTask WriteRgbaFrameAsync(ReadOnlyMemory<byte> rgbaFrameData, CancellationToken cancellationToken = default);
    ValueTask FinishAsync(CancellationToken cancellationToken = default);
}
