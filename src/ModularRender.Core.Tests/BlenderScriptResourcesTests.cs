using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using ModularRender.Core.Export;
using ModularRender.Core.Physics;
using Xunit;

namespace ModularRender.Core.Tests;

public sealed class BlenderScriptResourcesTests
{
    [Fact]
    public void AllEmbeddedScripts_LoadFromResourcesAndPassStaticPythonLint()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"mr_py_lint_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            foreach (var name in BlenderScriptResources.AllScriptNames)
            {
                var source = BlenderScriptResources.LoadScript(name);
                Assert.False(string.IsNullOrWhiteSpace(source));
                Assert.Contains("import bpy", source, StringComparison.Ordinal);
                File.WriteAllText(Path.Combine(tempDir, name), source);
            }

            if (!TryDiscoverPython(out var pythonExe))
                return;

            var repoRoot = FindRepoRoot();
            var linterPath = repoRoot is not null ? Path.Combine(repoRoot, "tools", "lint_python.py") : null;
            if (!string.IsNullOrEmpty(linterPath) && File.Exists(linterPath))
            {
                var (exitCode, stdout, stderr) = RunProcess(pythonExe, linterPath, tempDir);
                Assert.True(exitCode == 0, $"lint_python.py failed (exit {exitCode}): {stdout}\n{stderr}");
            }
            else
            {
                foreach (var file in Directory.GetFiles(tempDir, "*.py"))
                {
                    var (exitCode, _, stderr) = RunProcess(pythonExe, "-m", "py_compile", file);
                    Assert.True(exitCode == 0, $"py_compile failed for {file}: {stderr}");
                }
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void EmbeddedBlenderScripts_ExecuteEndToEndWithJsonConfigsUnderMockBpy()
    {
        if (!TryDiscoverPython(out var pythonExe))
            return;

        var tempDir = Path.Combine(Path.GetTempPath(), $"mr_bpy_mock_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // Minimal in-memory bpy mock module allowing full Python execution without Blender installed.
            File.WriteAllText(Path.Combine(tempDir, "bpy.py"), MockBpySource);

            // 1. cycles_probe.py
            var probeScript = Path.Combine(tempDir, "cycles_probe.py");
            File.WriteAllText(probeScript, BlenderCyclesBridge.BuildCapabilitiesProbeScript());
            var (probeExit, probeOut, probeErr) = RunPythonWithMockBpy(pythonExe, tempDir, probeScript);
            Assert.True(probeExit == 0, $"cycles_probe.py failed: {probeErr}\n{probeOut}");
            var caps = BlenderCyclesBridge.ParseCapabilitiesProbeOutput("/usr/bin/blender", probeOut);
            Assert.Equal("Blender 4.3.2 (mock)", caps.BlenderVersion);
            Assert.True(caps.SupportsBackend(CyclesDevicePreference.OptiX));
            Assert.True(caps.SupportsOptiXDenoiser);

            // 2. alembic_to_glb.py with hostile prefix passed via JSON --config (zero code injection)
            var abcScript = Path.Combine(tempDir, "alembic_to_glb.py");
            var abcOutDir = Path.Combine(tempDir, "abc_frames");
            var abcConfigPath = Path.Combine(tempDir, "abc_config.json");
            const string hostilePrefix = "{__import__('os').system('echo PWNED')}_";
            File.WriteAllText(abcScript, BlenderAlembicBridge.GetAlembicToGlbSequenceScriptSource());
            File.WriteAllText(
                abcConfigPath,
                BlenderAlembicBridge.SerializeAlembicConfig(
                    BlenderAlembicBridge.BuildAlembicConfig(
                        maxFrames: 2,
                        filePrefix: hostilePrefix,
                        inputAbcPath: Path.Combine(tempDir, "fluid.abc"),
                        outputDirectory: abcOutDir)));
            var (abcExit, abcOut, abcErr) = RunPythonWithMockBpy(
                pythonExe, tempDir, abcScript, "--", "--config", abcConfigPath);
            Assert.True(abcExit == 0, $"alembic_to_glb.py failed: {abcErr}\n{abcOut}");
            Assert.DoesNotContain("PWNED", abcOut, StringComparison.Ordinal);
            Assert.Contains("[MR_ABC_FRAME] 1/2", abcOut, StringComparison.Ordinal);
            Assert.Contains("[MR_ABC_FRAME] 2/2", abcOut, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(abcOutDir, $"{hostilePrefix}000001.glb")));
            Assert.True(File.Exists(Path.Combine(abcOutDir, $"{hostilePrefix}000002.glb")));

            // 3. export_convert.py via JSON --config
            var convScript = Path.Combine(tempDir, "export_convert.py");
            var convConfigPath = Path.Combine(tempDir, "conv_config.json");
            var convOutFbx = Path.Combine(tempDir, "out", "scene.fbx");
            File.WriteAllText(convScript, BlenderCliExporter.GetConversionScriptSource());
            File.WriteAllText(
                convConfigPath,
                BlenderCliExporter.SerializeConversionConfig(
                    BlenderCliExporter.BuildConversionConfig(
                        new Scene3DExportSettings
                        {
                            OutputPath = convOutFbx,
                            Format = Scene3DExportFormat.Fbx,
                            FramesPerSecond = 24,
                            EmbedTextures = true
                        },
                        Path.Combine(tempDir, "scene.glb"))));
            var (convExit, convOut, convErr) = RunPythonWithMockBpy(
                pythonExe, tempDir, convScript, "--", "--config", convConfigPath);
            Assert.True(convExit == 0, $"export_convert.py failed: {convErr}\n{convOut}");
            Assert.True(File.Exists(convOutFbx));

            // 4. cycles_render.py via JSON --config including particle VFX frame handler & post-fx
            var renderScript = Path.Combine(tempDir, "cycles_render.py");
            var renderConfigPath = Path.Combine(tempDir, "render_config.json");
            var sidecarPath = Path.Combine(tempDir, "scene.mrscene.json");
            var framesDir = Path.Combine(tempDir, "cycles_frames");
            var blendPath = Path.Combine(tempDir, "saved", "shot.blend");

            File.WriteAllText(sidecarPath, JsonSerializer.Serialize(new
            {
                frame_count = 2,
                start_time_seconds = 0.0,
                camera_frames = new[]
                {
                    new { frame = 0, fov_degrees = 45.0, near_clip = 0.05, far_clip = 500.0, dof_enabled = true, focus_distance = 3.5 }
                },
                environment = new
                {
                    Exposure = 1.0,
                    Contrast = 1.2,
                    ActivePreset = "SoftStudioPbr"
                },
                post_fx_frames = new[]
                {
                    new { frame = 0, exposure = 1.1, bloom_intensity = 0.25, bloom_threshold = 0.9, vignette_intensity = 0.2 }
                },
                particle_props = new[]
                {
                    new
                    {
                        prop_id = "rain_1",
                        name = "RainEmitter",
                        settings = new { particle_count = 8, lifetime_seconds = 2.0 }
                    }
                }
            }));

            var renderSettings = new RenderExportSettings
            {
                OutputPath = Path.Combine(framesDir, "shot.exr"),
                OutputKind = RenderOutputKind.ExrSequence,
                Width = 640,
                Height = 360,
                FramesPerSecond = 24,
                RenderEngine = RenderEngineKind.BlenderCycles
            };
            var cyclesSettings = new CyclesRenderSettings
            {
                Samples = 32,
                Device = CyclesDevicePreference.AutoGpu,
                Denoiser = CyclesDenoiserMode.OptiX,
                ColorManagement = CyclesColorManagementMode.AgX,
                SaveBlendFilePath = blendPath
            };

            File.WriteAllText(renderScript, BlenderCyclesBridge.GetRenderScriptSource());
            File.WriteAllText(
                renderConfigPath,
                BlenderCyclesBridge.SerializeRenderConfig(
                    BlenderCyclesBridge.BuildRenderConfig(
                        renderSettings,
                        cyclesSettings,
                        "shot_",
                        Path.Combine(tempDir, "scene.glb"),
                        sidecarPath,
                        framesDir)));

            var (renderExit, renderOut, renderErr) = RunPythonWithMockBpy(
                pythonExe, tempDir, renderScript, "--", "--config", renderConfigPath);
            Assert.True(renderExit == 0, $"cycles_render.py failed: {renderErr}\n{renderOut}");
            Assert.Contains("[MR_CYCLES_DEVICE] OPTIX", renderOut, StringComparison.Ordinal);
            Assert.Contains("[MR_CYCLES_BLEND]", renderOut, StringComparison.Ordinal);
            Assert.Contains("[MR_CYCLES_FRAME] 1/2", renderOut, StringComparison.Ordinal);
            Assert.Contains("[MR_CYCLES_FRAME] 2/2", renderOut, StringComparison.Ordinal);
            Assert.True(File.Exists(blendPath));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    private static bool TryDiscoverPython(out string pythonExe)
    {
        foreach (var candidate in new[] { "python3", "python" })
        {
            try
            {
                var (exitCode, _, _) = RunProcess(candidate, "--version");
                if (exitCode == 0)
                {
                    pythonExe = candidate;
                    return true;
                }
            }
            catch (Exception)
            {
                // Try next candidate.
            }
        }

        pythonExe = string.Empty;
        return false;
    }

    private static string? FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ModularRender.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }

    private static (int ExitCode, string Stdout, string Stderr) RunPythonWithMockBpy(
        string pythonExe,
        string pythonPathDir,
        params string[] args)
    {
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = pythonExe,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }
        };
        proc.StartInfo.Environment["PYTHONPATH"] = pythonPathDir;
        foreach (var arg in args)
            proc.StartInfo.ArgumentList.Add(arg);
        proc.Start();
        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit(15000);
        return (proc.ExitCode, stdout, stderr);
    }

    private static (int ExitCode, string Stdout, string Stderr) RunProcess(string fileName, params string[] args)
    {
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }
        };
        foreach (var arg in args)
            proc.StartInfo.ArgumentList.Add(arg);
        proc.Start();
        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit(15000);
        return (proc.ExitCode, stdout, stderr);
    }

    private const string MockBpySource = """
        import os
        from types import SimpleNamespace


        class _Keyable:
            def keyframe_insert(self, data_path=None, frame=None):
                pass


        class _Socket(_Keyable):
            def __init__(self):
                self.default_value = None


        class _SocketMap(dict):
            def __getitem__(self, key):
                if not super().__contains__(key):
                    self[key] = _Socket()
                return super().__getitem__(key)

            def __contains__(self, key):
                return True


        class _ColorRampElem:
            def __init__(self, pos=0.0):
                self.position = pos
                self.color = (0.0, 0.0, 0.0, 1.0)


        class _ColorRampElems(list):
            def new(self, pos):
                el = _ColorRampElem(pos)
                self.append(el)
                return el


        class _Node:
            def __init__(self, ntype):
                self.type = ntype
                self.inputs = _SocketMap()
                self.outputs = _SocketMap()
                self.color_ramp = SimpleNamespace(
                    interpolation="LINEAR",
                    elements=_ColorRampElems([_ColorRampElem(0.0), _ColorRampElem(1.0)]),
                )


        class _NodeList(list):
            def clear(self):
                super().clear()

            def new(self, ntype):
                node = _Node(ntype)
                self.append(node)
                return node


        class _Links:
            def new(self, a, b):
                pass


        class _NodeTree:
            def __init__(self):
                self.nodes = _NodeList([_Node("BSDF_PRINCIPLED")])
                self.links = _Links()


        class _ColorAttrData:
            def __init__(self):
                self.color = (1.0, 1.0, 1.0, 1.0)


        class _ColorAttr:
            def __init__(self):
                self.data = [_ColorAttrData() for _ in range(256)]


        class _ColorAttrs(dict):
            def new(self, name, type="FLOAT_COLOR", domain="CORNER"):
                attr = _ColorAttr()
                self[name] = attr
                return attr


        class _Mesh:
            def __init__(self, name):
                self.name = name
                self.materials = []
                self.color_attributes = _ColorAttrs()

            def clear_geometry(self):
                pass

            def from_pydata(self, verts, edges, faces):
                self._verts = verts

            def update(self):
                pass


        class _CameraData(_Keyable):
            def __init__(self, name):
                self.name = name
                self.dof = _Keyable()


        class _Obj:
            def __init__(self, name, data):
                self.name = name
                self.data = data
                self.type = "CAMERA" if isinstance(data, _CameraData) else ("MESH" if isinstance(data, _Mesh) else "EMPTY")
                self.children = []
                self.parent = None
                self.location = (0.0, 0.0, 0.0)
                self.rotation_euler = (0.0, 0.0, 0.0)
                self.scale = (1.0, 1.0, 1.0)


        class _NamedStore(list):
            def __init__(self, factory):
                super().__init__()
                self._factory = factory

            def new(self, name, *args):
                item = self._factory(name, *args)
                self.append(item)
                return item


        class _ViewSettings(_Keyable):
            view_transform = "AgX"
            exposure = 0.0
            look = "None"


        class _Scene:
            def __init__(self):
                self.render = SimpleNamespace(
                    fps=30,
                    fps_base=1.0,
                    engine="CYCLES",
                    resolution_x=1920,
                    resolution_y=1080,
                    resolution_percentage=100,
                    film_transparent=False,
                    use_motion_blur=False,
                    motion_blur_shutter=0.5,
                    use_persistent_data=False,
                    use_file_extension=True,
                    filepath="",
                    image_settings=SimpleNamespace(
                        file_format="PNG",
                        color_mode="RGB",
                        color_depth="8",
                        compression=15,
                        exr_codec="ZIP",
                    ),
                )
                self.cycles = SimpleNamespace(
                    samples=64,
                    use_adaptive_sampling=True,
                    adaptive_threshold=0.01,
                    max_bounces=8,
                    diffuse_bounces=4,
                    glossy_bounces=4,
                    transmission_bounces=6,
                    transparent_max_bounces=8,
                    sample_clamp_indirect=10.0,
                    device="CPU",
                    use_auto_tile=True,
                    use_denoising=True,
                    denoiser="OPENIMAGEDENOISE",
                    denoising_use_gpu=False,
                    denoising_input_passes="RGB_ALBEDO_NORMAL",
                    denoising_prefilter="FAST",
                )
                self.frame_start = 1
                self.frame_end = 2
                self.frame_current = 1
                self.collection = SimpleNamespace(objects=SimpleNamespace(link=lambda o: None))
                self.camera = None
                self.world = None
                self.view_settings = _ViewSettings()
                self.use_nodes = False
                self.node_tree = _NodeTree()

            def frame_set(self, f):
                self.frame_current = f


        class _CyclesPrefs:
            def __init__(self):
                self.compute_device_type = "NONE"
                self.devices = [SimpleNamespace(name="Mock RTX 4090", type="OPTIX", use=False)]

            def refresh_devices(self):
                pass

            def get_devices(self):
                return self.devices

            def get_devices_for_type(self, backend):
                return [d for d in self.devices if d.type == backend]


        _scene = _Scene()
        app = SimpleNamespace(
            version_string="4.3.2 (mock)",
            handlers=SimpleNamespace(frame_change_pre=[], render_pre=[], render_post=[]),
        )
        context = SimpleNamespace(
            scene=_scene,
            view_layer=SimpleNamespace(update=lambda: None),
            preferences=SimpleNamespace(
                addons={"cycles": SimpleNamespace(preferences=_CyclesPrefs())}
            ),
        )
        data = SimpleNamespace(
            objects=_NamedStore(lambda n, d=None: _Obj(n, d)),
            cameras=_NamedStore(lambda n: _CameraData(n)),
            meshes=_NamedStore(lambda n: _Mesh(n)),
            materials=_NamedStore(lambda n: SimpleNamespace(name=n, use_nodes=True, node_tree=_NodeTree())),
            worlds=_NamedStore(lambda n: SimpleNamespace(name=n, use_nodes=True, node_tree=_NodeTree())),
            images=SimpleNamespace(load=lambda p, check_existing=True: p),
            actions=[],
        )


        def _touch_file(filepath, **kwargs):
            os.makedirs(os.path.dirname(filepath) or ".", exist_ok=True)
            with open(filepath, "wb") as handle:
                handle.write(b"MOCK")


        def _render(animation=False):
            for f in range(_scene.frame_start, _scene.frame_end + 1):
                _scene.frame_set(f)
                for h in app.handlers.frame_change_pre:
                    h(_scene, None)
                for h in app.handlers.render_pre:
                    h(_scene, None)
                for h in app.handlers.render_post:
                    h(_scene, None)


        ops = SimpleNamespace(
            wm=SimpleNamespace(
                read_factory_settings=lambda use_empty=True: None,
                alembic_import=lambda filepath="", set_frame_range=True: setattr(_scene, "frame_end", 3),
                usd_export=_touch_file,
                save_as_mainfile=_touch_file,
            ),
            import_scene=SimpleNamespace(gltf=lambda filepath="": None),
            export_scene=SimpleNamespace(fbx=_touch_file, gltf=_touch_file),
            file=SimpleNamespace(pack_all=lambda: None),
            render=SimpleNamespace(render=_render),
        )
        """;
}
