using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Export;
using ModularRender.Core.Interactions;
using ModularRender.Core.Native;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class NativeModulesTests
{
    [Fact]
    public void SphLiquidSettings_PresetsAndValidationAndScenePropSerialization()
    {
        foreach (var preset in new[]
                 {
                     SphLiquidPreset.DamBreakSplash,
                     SphLiquidPreset.InteractivePool,
                     SphLiquidPreset.FountainStream,
                     SphLiquidPreset.MoltenMagma
                 })
        {
            var settings = SphLiquidSettings.FromPreset(preset);
            Assert.Empty(settings.Validate());
        }

        var invalid = new SphLiquidSettings
        {
            ParticleCount = 2,
            DomainWidth = 0.05f,
            Opacity = 0f
        };
        Assert.NotEmpty(invalid.Validate());

        var prop = SceneProp.CreateSphLiquidVolume(
            "sph_1",
            SphLiquidPreset.FountainStream,
            new SceneTransform(new SceneVec3(1f, 0f, -2f), 0f, 1f));
        Assert.Equal(ScenePropKind.SphLiquidVolume, prop.Kind);
        Assert.NotNull(prop.SphLiquid);
        Assert.Empty(prop.Validate());

        var json = JsonSerializer.Serialize(prop);
        var roundTripped = JsonSerializer.Deserialize<SceneProp>(json);
        Assert.NotNull(roundTripped);
        Assert.Equal(ScenePropKind.SphLiquidVolume, roundTripped!.Kind);
        Assert.Equal(SphLiquidEmitterMode.Fountain, roundTripped.SphLiquid!.EmitterMode);
    }

    [Fact]
    public void SphLiquidSolver_ManagedAndNativeBackends_AreBitDeterministicAcrossScrubbing()
    {
        var settings = SphLiquidSettings.FromPreset(SphLiquidPreset.DamBreakSplash) with
        {
            ParticleCount = 128,
            Seed = 4242u
        };

        // 1. Managed C# fallback determinism (forward -> rewind -> forward = bit-identical)
        var managedA = new float[settings.ParticleCount * 4];
        var managedB = new float[settings.ParticleCount * 4];
        using (var solver = new SphLiquidSolverClient(settings, forceManagedFallback: true))
        {
            Assert.False(solver.IsUsingNativeBackend);
            Assert.Equal(settings.ParticleCount, solver.EvaluateAtTime(0.45f, ReadOnlySpan<SphColliderSphere>.Empty, managedA));
            Assert.True(solver.StepCount > 0);

            // Scrub backward then forward to the exact same timestamp
            solver.EvaluateAtTime(0.10f, ReadOnlySpan<SphColliderSphere>.Empty, managedB);
            solver.EvaluateAtTime(0.45f, ReadOnlySpan<SphColliderSphere>.Empty, managedB);

            Assert.Equal(managedA, managedB);
            AssertParticlesFiniteAndInDomain(managedA, settings);
        }

        // 2. Native C++ GDExtension determinism (when compiled library is present)
        var caps = NativeModuleRuntime.Initialize();
        if (!caps.IsLoaded)
            return;

        Assert.Equal(NativeModuleRuntime.ExpectedAbiVersion, caps.AbiVersion);
        Assert.True(caps.HasSphLiquidSolver);

        var nativeA = new float[settings.ParticleCount * 4];
        var nativeB = new float[settings.ParticleCount * 4];
        using (var nativeSolver = new SphLiquidSolverClient(settings, forceManagedFallback: false))
        {
            Assert.True(nativeSolver.IsUsingNativeBackend);
            Assert.Equal(settings.ParticleCount, nativeSolver.EvaluateAtTime(0.45f, ReadOnlySpan<SphColliderSphere>.Empty, nativeA));
            nativeSolver.EvaluateAtTime(0.10f, ReadOnlySpan<SphColliderSphere>.Empty, nativeB);
            nativeSolver.EvaluateAtTime(0.45f, ReadOnlySpan<SphColliderSphere>.Empty, nativeB);

            Assert.Equal(nativeA, nativeB);
            AssertParticlesFiniteAndInDomain(nativeA, settings);
        }
    }

    [Fact]
    public void SphLiquidSolver_DynamicColliderDisplacesFluidParticles()
    {
        var settings = SphLiquidSettings.FromPreset(SphLiquidPreset.InteractivePool) with
        {
            ParticleCount = 160,
            Seed = 9001u
        };

        var withoutCol = new float[settings.ParticleCount * 4];
        var withCol = new float[settings.ParticleCount * 4];

        using (var s1 = new SphLiquidSolverClient(settings))
            s1.EvaluateAtTime(0.35f, ReadOnlySpan<SphColliderSphere>.Empty, withoutCol);

        var collider = new[] { new SphColliderSphere(0f, 0.25f, 0f, Radius: 0.45f, Vx: 2.5f, Vy: 0.4f, Vz: 0f) };
        using (var s2 = new SphLiquidSolverClient(settings))
            s2.EvaluateAtTime(0.35f, collider, withCol);

        AssertParticlesFiniteAndInDomain(withCol, settings);

        var maxDelta = 0f;
        for (var i = 0; i < withoutCol.Length; i++)
            maxDelta = MathF.Max(maxDelta, MathF.Abs(withoutCol[i] - withCol[i]));

        Assert.True(maxDelta > 0.02f, $"Expected collider to displace fluid particles, maxDelta={maxDelta}");
    }

    [Fact]
    public async Task LibavNativeVideoEncoder_EncodesValidMp4WhenLibavLinked()
    {
        var caps = NativeModuleRuntime.Initialize();
        if (!caps.IsLoaded || !caps.HasLibavEncoder)
            return;

        var tempDir = Path.Combine(Path.GetTempPath(), $"mrender_libav_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var outputPath = Path.Combine(tempDir, "native_test.mp4");
            var videoSettings = new VideoExportSettings(
                OutputPath: outputPath,
                Width: 128,
                Height: 72,
                FramesPerSecond: 24,
                ContainerFormat: "mp4",
                VideoCodec: "libx264",
                Crf: 23);

            Assert.True(LibavNativeVideoEncoder.IsAvailableFor(videoSettings));
            Assert.False(LibavNativeVideoEncoder.IsAvailableFor(videoSettings with { AudioInputPath = "audio.wav" }));
            Assert.False(LibavNativeVideoEncoder.IsAvailableFor(videoSettings with { VideoCodec = "h264_nvenc" }));

            await using var encoder = new LibavNativeVideoEncoder();
            await encoder.BeginAsync(videoSettings);
            Assert.False(string.IsNullOrWhiteSpace(encoder.ResolvedVideoCodec));

            var rgba = new byte[128 * 72 * 4];
            for (var frame = 0; frame < 12; frame++)
            {
                for (var y = 0; y < 72; y++)
                {
                    for (var x = 0; x < 128; x++)
                    {
                        var idx = (y * 128 + x) * 4;
                        rgba[idx + 0] = (byte)((x * 2 + frame * 12) & 0xFF);
                        rgba[idx + 1] = (byte)((y * 3 + frame * 8) & 0xFF);
                        rgba[idx + 2] = (byte)(64 + frame * 10);
                        rgba[idx + 3] = 255;
                    }
                }

                await encoder.WriteRgbaFrameAsync(rgba);
            }

            await encoder.FinishAsync();

            Assert.True(File.Exists(outputPath));
            var bytes = File.ReadAllBytes(outputPath);
            Assert.True(bytes.Length > 512, $"Expected valid non-empty MP4 output, got {bytes.Length} bytes.");
            // Verify standard ISO-BMFF 'ftyp' box header in the first 16 bytes
            var headerAscii = Encoding.ASCII.GetString(bytes, 4, 4);
            Assert.Equal("ftyp", headerAscii);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void AssertParticlesFiniteAndInDomain(float[] xyzSpeed, SphLiquidSettings settings)
    {
        var halfW = settings.DomainWidth * 0.5f + 0.05f;
        var halfD = settings.DomainDepth * 0.5f + 0.05f;
        var maxH = settings.DomainHeight + 0.05f;

        for (var i = 0; i < settings.ParticleCount; i++)
        {
            var b = i * 4;
            var x = xyzSpeed[b];
            var y = xyzSpeed[b + 1];
            var z = xyzSpeed[b + 2];
            var speed = xyzSpeed[b + 3];

            Assert.True(float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z) && float.IsFinite(speed));
            Assert.InRange(x, -halfW, halfW);
            Assert.InRange(y, -0.05f, maxH);
            Assert.InRange(z, -halfD, halfD);
            Assert.InRange(speed, 0f, 15f);
        }
    }
}
