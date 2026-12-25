using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Numerics;

namespace ModularRender.Core.Export;

/// <summary>
/// Per-pixel and perceptual similarity metrics computed between two RGBA8 images of identical dimensions.
/// </summary>
public readonly record struct ImageComparisonMetrics(
    double MeanAbsoluteError,
    double PsnrDb,
    int PerceptualHashDistance);

/// <summary>
/// Pass/fail thresholds for golden-frame visual regression checks.
/// Defaults tolerate minor cross-driver software-rasterizer rounding (e.g. Mesa llvmpipe versions)
/// while reliably catching shader, lighting, camera, Post-FX, or blank-viewport regressions.
/// </summary>
public sealed record ImageRegressionThresholds(
    double MaxMeanAbsoluteError = 6.0,
    double MinPsnrDb = 28.0,
    int MaxPerceptualHashDistance = 4,
    double MinLumaStdDev = 2.0);

/// <summary>
/// Full result of evaluating an actual rendered frame against a golden reference image.
/// </summary>
public sealed record ImageRegressionReport
{
    public required bool Passed { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required ImageComparisonMetrics Metrics { get; init; }
    public required double ExpectedLumaStdDev { get; init; }
    public required double ActualLumaStdDev { get; init; }
    public required ImageRegressionThresholds Thresholds { get; init; }
    public IReadOnlyList<string> FailureReasons { get; init; } = [];
}

/// <summary>
/// Decoded 8-bit RGBA image buffer produced by <see cref="PngImageLoader"/>.
/// </summary>
public sealed record PngImageData(int Width, int Height, byte[] Rgba8);

/// <summary>
/// Zero-dependency pure-C# PNG decoder supporting standard non-interlaced 8-bit Grayscale, RGB,
/// Grayscale+Alpha, and RGBA PNG images (including all 5 PNG scanline filters and multi-chunk IDAT streams).
/// </summary>
public static class PngImageLoader
{
    private static ReadOnlySpan<byte> PngSignature => [137, 80, 78, 71, 13, 10, 26, 10];

    public static PngImageData LoadRgba8(string pngFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pngFilePath);
        if (!File.Exists(pngFilePath))
            throw new FileNotFoundException($"PNG file not found: '{pngFilePath}'.", pngFilePath);

        return DecodeRgba8(File.ReadAllBytes(pngFilePath));
    }

    public static PngImageData DecodeRgba8(ReadOnlySpan<byte> data)
    {
        if (data.Length < 33 || !data[..8].SequenceEqual(PngSignature))
            throw new InvalidDataException("Invalid PNG signature.");

        var offset = 8;
        var width = 0;
        var height = 0;
        byte bitDepth = 0;
        byte colorType = 0;
        byte interlace = 0;
        var sawIhdr = false;
        var sawIend = false;

        using var idatStream = new MemoryStream();

        while (offset + 12 <= data.Length)
        {
            var chunkLen = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset, 4));
            var chunkType = data.Slice(offset + 4, 4);
            offset += 8;

            if (chunkLen > int.MaxValue || offset + (int)chunkLen + 4 > data.Length)
                throw new InvalidDataException("Truncated PNG chunk.");

            var chunkData = data.Slice(offset, (int)chunkLen);
            offset += (int)chunkLen + 4; // skip payload + CRC

            if (chunkType.SequenceEqual("IHDR"u8))
            {
                if (chunkData.Length != 13)
                    throw new InvalidDataException("Invalid PNG IHDR chunk length.");

                width = BinaryPrimitives.ReadInt32BigEndian(chunkData.Slice(0, 4));
                height = BinaryPrimitives.ReadInt32BigEndian(chunkData.Slice(4, 4));
                bitDepth = chunkData[8];
                colorType = chunkData[9];
                var compression = chunkData[10];
                var filterMethod = chunkData[11];
                interlace = chunkData[12];

                if (width <= 0 || height <= 0)
                    throw new InvalidDataException($"Invalid PNG dimensions {width}x{height}.");
                if (compression != 0 || filterMethod != 0)
                    throw new InvalidDataException("Unsupported PNG compression or filter method.");
                if (interlace != 0)
                    throw new NotSupportedException("Interlaced PNG images are not supported by PngImageLoader.");
                if (bitDepth != 8)
                    throw new NotSupportedException($"Unsupported PNG bit depth {bitDepth} (expected 8-bit).");

                sawIhdr = true;
            }
            else if (chunkType.SequenceEqual("IDAT"u8))
            {
                idatStream.Write(chunkData);
            }
            else if (chunkType.SequenceEqual("IEND"u8))
            {
                sawIend = true;
                break;
            }
        }

        if (!sawIhdr || !sawIend || idatStream.Length == 0)
            throw new InvalidDataException("Incomplete PNG file (missing IHDR, IDAT, or IEND).");

        var channels = colorType switch
        {
            0 => 1, // Grayscale
            2 => 3, // RGB
            4 => 2, // Grayscale + Alpha
            6 => 4, // RGBA
            _ => throw new NotSupportedException($"Unsupported PNG color type {colorType} (expected 0, 2, 4, or 6).")
        };

        var stride = checked(width * channels);
        var expectedRawLen = checked((stride + 1) * height);
        var raw = new byte[expectedRawLen];

        idatStream.Position = 0;
        using (var zlib = new ZLibStream(idatStream, CompressionMode.Decompress, leaveOpen: true))
        {
            var totalRead = 0;
            while (totalRead < expectedRawLen)
            {
                var n = zlib.Read(raw, totalRead, expectedRawLen - totalRead);
                if (n <= 0)
                    break;
                totalRead += n;
            }

            if (totalRead < expectedRawLen)
                throw new InvalidDataException($"Truncated PNG zlib stream: expected {expectedRawLen} bytes, got {totalRead}.");
        }

        // Reconstruct filtered scanlines into raw channel rows.
        var recon = new byte[checked(stride * height)];
        for (var y = 0; y < height; y++)
        {
            var srcRow = y * (stride + 1);
            var filter = raw[srcRow];
            var dstRow = y * stride;

            for (var x = 0; x < stride; x++)
            {
                var rawByte = raw[srcRow + 1 + x];
                var a = x >= channels ? recon[dstRow + x - channels] : 0;
                var b = y > 0 ? recon[dstRow - stride + x] : 0;
                var c = (x >= channels && y > 0) ? recon[dstRow - stride + x - channels] : 0;

                var val = filter switch
                {
                    0 => rawByte,
                    1 => (rawByte + a) & 0xFF,
                    2 => (rawByte + b) & 0xFF,
                    3 => (rawByte + ((a + b) >> 1)) & 0xFF,
                    4 => (rawByte + PaethPredictor(a, b, c)) & 0xFF,
                    _ => throw new InvalidDataException($"Unknown PNG scanline filter type {filter} at row {y}.")
                };
                recon[dstRow + x] = (byte)val;
            }
        }

        if (channels == 4)
            return new PngImageData(width, height, recon);

        // Expand Gray/RGB/GrayAlpha to canonical RGBA8.
        var rgba = new byte[checked(width * height * 4)];
        for (var i = 0; i < width * height; i++)
        {
            var dst = i * 4;
            switch (channels)
            {
                case 1:
                    var g = recon[i];
                    rgba[dst] = g;
                    rgba[dst + 1] = g;
                    rgba[dst + 2] = g;
                    rgba[dst + 3] = 255;
                    break;
                case 2:
                    var ga = recon[i * 2];
                    rgba[dst] = ga;
                    rgba[dst + 1] = ga;
                    rgba[dst + 2] = ga;
                    rgba[dst + 3] = recon[(i * 2) + 1];
                    break;
                case 3:
                    var s = i * 3;
                    rgba[dst] = recon[s];
                    rgba[dst + 1] = recon[s + 1];
                    rgba[dst + 2] = recon[s + 2];
                    rgba[dst + 3] = 255;
                    break;
            }
        }

        return new PngImageData(width, height, rgba);
    }

    private static int PaethPredictor(int a, int b, int c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc)
            return a;
        return pb <= pc ? b : c;
    }
}

/// <summary>
/// Zero-dependency RGBA8 image comparison harness (MAE, PSNR, 8x8 dHash Hamming distance, and luma variance)
/// for deterministic golden-frame visual regression testing.
/// </summary>
public static class ImageRegressionComparer
{
    public static ImageComparisonMetrics CompareRgba8(
        ReadOnlySpan<byte> expected,
        ReadOnlySpan<byte> actual,
        int width,
        int height)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        var expectedLen = checked(width * height * 4);
        if (expected.Length < expectedLen || actual.Length < expectedLen)
            throw new ArgumentException("RGBA8 buffer smaller than width*height*4.");

        double absSum = 0;
        double sqSum = 0;
        for (var i = 0; i < expectedLen; i++)
        {
            var diff = expected[i] - actual[i];
            absSum += Math.Abs(diff);
            sqSum += diff * diff;
        }

        var mae = absSum / expectedLen;
        var mse = sqSum / expectedLen;
        var psnr = mse <= 1e-12 ? double.PositiveInfinity : 10.0 * Math.Log10((255.0 * 255.0) / mse);

        var hashA = ComputeDifferenceHash64(expected, width, height);
        var hashB = ComputeDifferenceHash64(actual, width, height);
        var hamming = BitOperations.PopCount(hashA ^ hashB);

        return new ImageComparisonMetrics(mae, psnr, hamming);
    }

    public static double ComputeLumaStdDev(ReadOnlySpan<byte> rgba, int width, int height)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        var pixelCount = checked(width * height);
        if (rgba.Length < checked(pixelCount * 4))
            throw new ArgumentException("RGBA8 buffer smaller than width*height*4.");

        double sum = 0;
        double sumSq = 0;
        for (var i = 0; i < pixelCount; i++)
        {
            var o = i * 4;
            var luma = (0.299 * rgba[o]) + (0.587 * rgba[o + 1]) + (0.114 * rgba[o + 2]);
            sum += luma;
            sumSq += luma * luma;
        }

        var mean = sum / pixelCount;
        var variance = Math.Max(0.0, (sumSq / pixelCount) - (mean * mean));
        return Math.Sqrt(variance);
    }

    public static ulong ComputeDifferenceHash64(ReadOnlySpan<byte> rgba, int width, int height)
    {
        // Sample 9x8 grayscale grid and compare adjacent horizontal cells -> 64-bit dHash.
        Span<float> luma = stackalloc float[9 * 8];
        for (var y = 0; y < 8; y++)
        {
            var sy = Math.Clamp((int)((y + 0.5) * height / 8.0), 0, height - 1);
            for (var x = 0; x < 9; x++)
            {
                var sx = Math.Clamp((int)((x + 0.5) * width / 9.0), 0, width - 1);
                var offset = ((sy * width) + sx) * 4;
                luma[(y * 9) + x] = (0.299f * rgba[offset]) + (0.587f * rgba[offset + 1]) + (0.114f * rgba[offset + 2]);
            }
        }

        ulong hash = 0;
        var bit = 0;
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                if (luma[(y * 9) + x] > luma[(y * 9) + x + 1])
                    hash |= 1UL << bit;
                bit++;
            }
        }

        return hash;
    }

    public static ImageRegressionReport EvaluateRgba8(
        ReadOnlySpan<byte> expected,
        ReadOnlySpan<byte> actual,
        int width,
        int height,
        ImageRegressionThresholds? thresholds = null)
    {
        var limits = thresholds ?? new ImageRegressionThresholds();
        var metrics = CompareRgba8(expected, actual, width, height);
        var expectedStd = ComputeLumaStdDev(expected, width, height);
        var actualStd = ComputeLumaStdDev(actual, width, height);

        var failures = new List<string>();
        if (metrics.MeanAbsoluteError > limits.MaxMeanAbsoluteError)
        {
            failures.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"MAE {metrics.MeanAbsoluteError:0.000} exceeds max {limits.MaxMeanAbsoluteError:0.000}."));
        }

        if (metrics.PsnrDb < limits.MinPsnrDb)
        {
            failures.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"PSNR {metrics.PsnrDb:0.00} dB is below min {limits.MinPsnrDb:0.00} dB."));
        }

        if (metrics.PerceptualHashDistance > limits.MaxPerceptualHashDistance)
        {
            failures.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"dHash distance {metrics.PerceptualHashDistance} exceeds max {limits.MaxPerceptualHashDistance}."));
        }

        if (actualStd < limits.MinLumaStdDev)
        {
            failures.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"Actual frame luma stddev {actualStd:0.00} is below min {limits.MinLumaStdDev:0.00} (possible blank/solid framebuffer)."));
        }

        return new ImageRegressionReport
        {
            Passed = failures.Count == 0,
            Width = width,
            Height = height,
            Metrics = metrics,
            ExpectedLumaStdDev = expectedStd,
            ActualLumaStdDev = actualStd,
            Thresholds = limits,
            FailureReasons = failures
        };
    }

    public static ImageRegressionReport EvaluatePngFiles(
        string expectedPngPath,
        string actualPngPath,
        ImageRegressionThresholds? thresholds = null)
    {
        var expected = PngImageLoader.LoadRgba8(expectedPngPath);
        var actual = PngImageLoader.LoadRgba8(actualPngPath);
        if (expected.Width != actual.Width || expected.Height != actual.Height)
        {
            var limits = thresholds ?? new ImageRegressionThresholds();
            return new ImageRegressionReport
            {
                Passed = false,
                Width = actual.Width,
                Height = actual.Height,
                Metrics = new ImageComparisonMetrics(double.NaN, 0.0, 64),
                ExpectedLumaStdDev = ComputeLumaStdDev(expected.Rgba8, expected.Width, expected.Height),
                ActualLumaStdDev = ComputeLumaStdDev(actual.Rgba8, actual.Width, actual.Height),
                Thresholds = limits,
                FailureReasons =
                [
                    $"Dimension mismatch: expected {expected.Width}x{expected.Height}, actual {actual.Width}x{actual.Height}."
                ]
            };
        }

        return EvaluateRgba8(expected.Rgba8, actual.Rgba8, expected.Width, expected.Height, thresholds);
    }
}
