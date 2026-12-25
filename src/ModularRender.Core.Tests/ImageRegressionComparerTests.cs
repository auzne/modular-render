using System;
using System.IO;
using ModularRender.Core.Export;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class ImageRegressionComparerTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ModularRender.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate ModularRender.sln above test base directory.");
    }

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

    [Fact]
    public void EvaluateRgba8_DetectsBlankFramebufferAndVisualDrift()
    {
        const int w = 32;
        const int h = 18;
        var gradient = new byte[w * h * 4];
        var solidGrey = new byte[w * h * 4];

        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = ((y * w) + x) * 4;
                gradient[i] = (byte)(x * 8);
                gradient[i + 1] = (byte)(y * 12);
                gradient[i + 2] = 96;
                gradient[i + 3] = 255;

                solidGrey[i] = 128;
                solidGrey[i + 1] = 128;
                solidGrey[i + 2] = 128;
                solidGrey[i + 3] = 255;
            }
        }

        var ok = ImageRegressionComparer.EvaluateRgba8(gradient, gradient, w, h);
        Assert.True(ok.Passed);
        Assert.Empty(ok.FailureReasons);
        Assert.True(ok.ActualLumaStdDev > 15.0);

        // Comparing solid grey against solid grey still fails the blank-framebuffer luma stddev guard.
        var blankReport = ImageRegressionComparer.EvaluateRgba8(solidGrey, solidGrey, w, h);
        Assert.False(blankReport.Passed);
        Assert.Contains(blankReport.FailureReasons, r => r.Contains("luma stddev", StringComparison.OrdinalIgnoreCase));

        // Comparing gradient against solid grey fails MAE, PSNR, and luma stddev checks.
        var driftReport = ImageRegressionComparer.EvaluateRgba8(gradient, solidGrey, w, h);
        Assert.False(driftReport.Passed);
        Assert.True(driftReport.FailureReasons.Count >= 2);
    }

    [Fact]
    public void CommittedGoldenFixturePng_DecodesCleanlyAt320x180WithRichVisualContrast()
    {
        var goldenPath = Path.Combine(
            FindRepoRoot(),
            "src",
            "ModularRender.Core.Tests",
            "Fixtures",
            "Golden",
            "golden_frame_000001.png");

        Assert.True(File.Exists(goldenPath), $"Missing committed golden fixture at {goldenPath}");

        var decoded = PngImageLoader.LoadRgba8(goldenPath);
        Assert.Equal(320, decoded.Width);
        Assert.Equal(180, decoded.Height);
        Assert.Equal(320 * 180 * 4, decoded.Rgba8.Length);

        var selfReport = ImageRegressionComparer.EvaluatePngFiles(
            goldenPath,
            goldenPath,
            new ImageRegressionThresholds(MaxMeanAbsoluteError: 6.0, MinPsnrDb: 28.0, MaxPerceptualHashDistance: 4, MinLumaStdDev: 20.0));

        Assert.True(selfReport.Passed);
        Assert.Equal(0.0, selfReport.Metrics.MeanAbsoluteError);
        Assert.True(double.IsPositiveInfinity(selfReport.Metrics.PsnrDb));
        Assert.Equal(0, selfReport.Metrics.PerceptualHashDistance);
        Assert.True(selfReport.ActualLumaStdDev > 30.0);
    }
}
