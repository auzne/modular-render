using System;
using System.Numerics;
using Xunit;

namespace ModularRender.Core.Tests;

public readonly record struct ImageComparisonMetrics(
    double MeanAbsoluteError,
    double PsnrDb,
    int PerceptualHashDistance);

/// <summary>
/// Zero-dependency RGBA8 image comparison harness (MAE, PSNR, and 8x8 dHash Hamming distance)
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
}

public sealed class ImageRegressionComparerTests
{
    [Fact]
    public void CompareRgba8_IdenticalVsShiftedImages_ReportsExpectedMetrics()
    {
        const int w = 32;
        const int h = 32;
        var imgA = new byte[w * h * 4];
        var imgB = new byte[w * h * 4];
        var imgC = new byte[w * h * 4];

        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = ((y * w) + x) * 4;
                var v = (byte)(x * 7);
                imgA[i] = v;
                imgA[i + 1] = (byte)(y * 7);
                imgA[i + 2] = 128;
                imgA[i + 3] = 255;

                // Tiny 1-LSB perturbation
                imgB[i] = (byte)Math.Min(255, v + 1);
                imgB[i + 1] = imgA[i + 1];
                imgB[i + 2] = 128;
                imgB[i + 3] = 255;

                // Inverted gradient (completely different visual structure)
                imgC[i] = (byte)(255 - v);
                imgC[i + 1] = (byte)(255 - (y * 7));
                imgC[i + 2] = 128;
                imgC[i + 3] = 255;
            }
        }

        var exact = ImageRegressionComparer.CompareRgba8(imgA, imgA, w, h);
        Assert.Equal(0.0, exact.MeanAbsoluteError);
        Assert.True(double.IsPositiveInfinity(exact.PsnrDb));
        Assert.Equal(0, exact.PerceptualHashDistance);

        var near = ImageRegressionComparer.CompareRgba8(imgA, imgB, w, h);
        Assert.True(near.MeanAbsoluteError < 1.0);
        Assert.True(near.PsnrDb > 45.0);
        Assert.Equal(0, near.PerceptualHashDistance);

        var diff = ImageRegressionComparer.CompareRgba8(imgA, imgC, w, h);
        Assert.True(diff.MeanAbsoluteError > 40.0);
        Assert.True(diff.PerceptualHashDistance >= 32);
    }
}
