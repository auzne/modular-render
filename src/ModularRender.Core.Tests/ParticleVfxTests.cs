using System;
using System.Collections.Generic;
using ModularRender.Core.Export;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.Timeline;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class ParticleVfxTests
{
    [Fact]
    public void AllPresets_ValidateCleanlyAndProduceActiveParticles()
    {
        ParticleVfxPreset[] presets =
        [
            ParticleVfxPreset.Rain,
            ParticleVfxPreset.Snow,
            ParticleVfxPreset.DustMotes,
            ParticleVfxPreset.Sparks,
            ParticleVfxPreset.FogSmokeCards
        ];

        var buffer = new List<EvaluatedParticle>();
        foreach (var preset in presets)
        {
            var settings = ParticleEmitterSettings.FromPreset(preset);
            Assert.Empty(settings.Validate($"vfx_{preset}"));

            var atZero = ParticleVfxEvaluator.Evaluate(settings, 0.0f, buffer);
            Assert.True(atZero > 0, $"Prewarmed preset {preset} should have active particles at t=0.");

            var atMid = ParticleVfxEvaluator.Evaluate(settings, 2.5f, buffer);
            Assert.True(atMid > 0, $"Preset {preset} should have active particles at t=2.5s.");
        }
    }

    [Fact]
    public void Evaluator_ScrubsDeterministicallyForwardAndBackwardWithBitExactResults()
    {
        var settings = ParticleEmitterSettings.FromPreset(ParticleVfxPreset.Sparks);

        var direct = new List<EvaluatedParticle>();
        ParticleVfxEvaluator.Evaluate(settings, 1.75f, direct);

        // Simulate forward stepping then backward scrub back to 1.75s.
        var scrub = new List<EvaluatedParticle>();
        ParticleVfxEvaluator.Evaluate(settings, 0.0f, scrub);
        ParticleVfxEvaluator.Evaluate(settings, 4.2f, scrub);
        ParticleVfxEvaluator.Evaluate(settings, 1.75f, scrub);

        Assert.Equal(direct.Count, scrub.Count);
        Assert.NotEmpty(direct);

        for (var i = 0; i < direct.Count; i++)
        {
            Assert.Equal(direct[i].ParticleIndex, scrub[i].ParticleIndex);
            Assert.Equal(direct[i].LocalPosition, scrub[i].LocalPosition);
            Assert.Equal(direct[i].LocalVelocity, scrub[i].LocalVelocity);
            Assert.Equal(direct[i].Size, scrub[i].Size);
            Assert.Equal(direct[i].Color, scrub[i].Color);
        }

        // Changing seed produces distinct deterministic positions.
        var altSeed = new List<EvaluatedParticle>();
        ParticleVfxEvaluator.Evaluate(settings with { Seed = settings.Seed + 99 }, 1.75f, altSeed);
        Assert.NotEmpty(altSeed);
        Assert.NotEqual(direct[0].LocalPosition, altSeed[0].LocalPosition);
    }

    [Fact]
    public void Evaluator_RespectsStartEndTimeOneShotAndFloorCollisionBounce()
    {
        var timed = ParticleEmitterSettings.FromPreset(ParticleVfxPreset.DustMotes) with
        {
            StartTimeSeconds = 2.0f,
            EndTimeSeconds = 4.0f,
            LifetimeSeconds = 1.0f,
            LifetimeRandomness = 0.0f,
            Prewarm = false,
            Loop = true
        };

        var buf = new List<EvaluatedParticle>();
        Assert.Equal(0, ParticleVfxEvaluator.Evaluate(timed, 1.5f, buf));
        Assert.True(ParticleVfxEvaluator.Evaluate(timed, 3.0f, buf) > 0);
        // After EndTimeSeconds + LifetimeSeconds, all spawned cycles have expired.
        Assert.Equal(0, ParticleVfxEvaluator.Evaluate(timed, 5.5f, buf));

        // One-shot burst stops cleanly after lifetime.
        var burst = ParticleEmitterSettings.FromPreset(ParticleVfxPreset.Sparks) with
        {
            Loop = false,
            Prewarm = true,
            StartTimeSeconds = 1.0f,
            LifetimeSeconds = 0.8f,
            LifetimeRandomness = 0.0f
        };
        Assert.Equal(0, ParticleVfxEvaluator.Evaluate(burst, 0.5f, buf));
        Assert.True(ParticleVfxEvaluator.Evaluate(burst, 1.3f, buf) > 0);
        Assert.Equal(0, ParticleVfxEvaluator.Evaluate(burst, 2.2f, buf));

        // Rain terminates cleanly above FloorY (never penetrates below FloorY).
        var rain = ParticleEmitterSettings.FromPreset(ParticleVfxPreset.Rain) with
        {
            FloorCollision = true,
            FloorBounce = false,
            FloorY = 0.25f
        };
        ParticleVfxEvaluator.Evaluate(rain, 1.4f, buf);
        Assert.NotEmpty(buf);
        foreach (var p in buf)
            Assert.True(p.LocalPosition.Y >= 0.25f - 1e-4f);

        // Sparks with FloorBounce stay at or above FloorY.
        var sparks = ParticleEmitterSettings.FromPreset(ParticleVfxPreset.Sparks) with
        {
            FloorCollision = true,
            FloorBounce = true,
            FloorY = 0.0f,
            BounceRestitution = 0.5f
        };
        ParticleVfxEvaluator.Evaluate(sparks, 1.2f, buf);
        Assert.NotEmpty(buf);
        foreach (var p in buf)
            Assert.True(p.LocalPosition.Y >= -1e-4f);
    }

    [Fact]
    public void SceneProp_ParticleEmitter_RoundTripsJsonExcludesCollidersAndGeneratesShadersAndCyclesSidecar()
    {
        var project = new SceneProject("vfx_scene", "VFX Studio Test", frameRate: 30);
        var rainProp = SceneProp.CreateParticleEmitter(
            "vfx_rain_1",
            ParticleVfxPreset.Rain,
            new SceneTransform(new SceneVec3(1.5f, 0f, -2.0f), yawDegrees: 15f, scale: 1.0f));
        project.AddProp(rainProp);

        // 1. JSON serialization round-trip
        var json = project.ToJson();
        var reloaded = SceneProject.FromJson(json);
        var restored = Assert.Single(reloaded.Props);
        Assert.Equal(ScenePropKind.ParticleEmitter, restored.Kind);
        Assert.NotNull(restored.ParticleEmitter);
        Assert.Equal(ParticleVfxPreset.Rain, restored.ParticleEmitter!.Preset);
        Assert.Equal(rainProp.ParticleEmitter!.Seed, restored.ParticleEmitter.Seed);
        Assert.Equal(rainProp.ParticleEmitter.ParticleCount, restored.ParticleEmitter.ParticleCount);
        Assert.Empty(restored.Validate());

        // 2. Non-solid: excluded from ragdoll/contact colliders
        var colliders = ScenePropColliderExtractor.ExtractPropColliders(reloaded.Props);
        Assert.Empty(colliders);

        // 3. Procedural Godot shader generator produces valid spatial shaders for billboard/streak x alpha/additive
        foreach (var billboard in new[] { false, true })
        {
            foreach (var additive in new[] { false, true })
            {
                var code = ParticleVfxShaderGenerator.BuildParticleShaderCode(billboard, additive);
                Assert.Contains("shader_type spatial;", code, StringComparison.Ordinal);
                Assert.Contains(additive ? "blend_add" : "blend_mix", code, StringComparison.Ordinal);
                Assert.Contains("uniform int shape_mode", code, StringComparison.Ordinal);
            }
        }

        // 4. Sidecar manifest & Cycles script carry particle_props cleanly
        var exportDoc = new SceneExportDocument
        {
            SceneName = "VFX Studio Test",
            FramesPerSecond = 30,
            StartTimeSeconds = 0f,
            EndTimeSeconds = 2f,
            FrameTimes = [0f, 1f, 2f],
            ParticleProps =
            [
                new ExportParticlePropRef(
                    restored.PropId,
                    restored.DisplayName,
                    restored.Transform,
                    restored.ParticleEmitter!)
            ]
        };
        var exportSettings = new Scene3DExportSettings
        {
            OutputPath = "/tmp/vfx_test.glb",
            Format = Scene3DExportFormat.Glb
        };
        var manifest = SceneExportSidecarWriter.BuildManifest(exportDoc, exportSettings);
        var sidecarJson = SceneExportSidecarWriter.Serialize(manifest);
        var parsedManifest = SceneExportSidecarWriter.Deserialize(sidecarJson);
        Assert.NotNull(parsedManifest);
        Assert.Single(parsedManifest!.ParticleProps);
        Assert.Equal("vfx_rain_1", parsedManifest.ParticleProps[0].PropId);

        var cyclesScript = BlenderCyclesBridge.BuildRenderScript(
            new RenderExportSettings { OutputPath = "/tmp/frames", Width = 640, Height = 360, FramesPerSecond = 30 },
            new CyclesRenderSettings());
        Assert.Contains("sidecar.get(\"particle_props\", [])", cyclesScript, StringComparison.Ordinal);
        Assert.Contains("_mr_on_frame_particles", cyclesScript, StringComparison.Ordinal);
    }
}
