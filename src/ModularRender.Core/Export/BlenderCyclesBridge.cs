using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ModularRender.Core.Export;

/// <summary>
/// Pure-C# bridge driving headless <b>Blender Cycles</b> for offline photorealistic path-traced
/// renders from Step 4.4's baked <c>.glb</c> scene + <c>*.mrscene.json</c> sidecar manifest.
/// Preserves multi-layer skeletal animation, Contact IK, SpringBone hair/cloth, Soft-Tissue
/// squash-and-stretch, Ragdoll, Contact Physics, BlendShapes, Lookbook lighting/sky, camera FOV/DOF,
/// and optional <c>.blend</c> scene export.
/// </summary>
public static partial class BlenderCyclesBridge
{
    public const string FrameMarkerPrefix = "[MR_CYCLES_FRAME]";
    public const string DeviceMarkerPrefix = "[MR_CYCLES_DEVICE]";
    public const string BlendSavedMarkerPrefix = "[MR_CYCLES_BLEND]";
    public const string CapabilitiesMarkerPrefix = "[MR_CYCLES_CAPS]";

    private static readonly ConcurrentDictionary<string, CyclesHardwareCapabilities> CapabilitiesCache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Returns cached Cycles GPU &amp; version capabilities for <paramref name="blenderPath"/> if already probed.
    /// </summary>
    public static bool TryGetCachedCapabilities(string? blenderPath, out CyclesHardwareCapabilities? capabilities)
    {
        capabilities = null;
        if (string.IsNullOrWhiteSpace(blenderPath))
            return false;

        return CapabilitiesCache.TryGetValue(Path.GetFullPath(blenderPath), out capabilities);
    }

    /// <summary>
    /// Builds a lightweight Blender Python probe script that inspects <c>bpy.app.version_string</c>
    /// and every supported Cycles GPU compute backend (<c>OPTIX</c>, <c>CUDA</c>, <c>HIP</c>,
    /// <c>ONEAPI</c>, <c>METAL</c>) on the local machine.
    /// </summary>
    public static string BuildCapabilitiesProbeScript() => """
        import json, bpy
        result = {"version": "Blender " + bpy.app.version_string, "backends": {}}
        try:
            addon = bpy.context.preferences.addons.get("cycles")
            if addon is not None:
                prefs = addon.preferences
                for backend in ("OPTIX", "CUDA", "HIP", "ONEAPI", "METAL"):
                    try:
                        prefs.compute_device_type = backend
                        if hasattr(prefs, "refresh_devices"):
                            prefs.refresh_devices()
                        prefs.get_devices()
                        devs = prefs.get_devices_for_type(backend) if hasattr(prefs, "get_devices_for_type") else prefs.devices
                        names = [d.name for d in devs if getattr(d, "type", "CPU") == backend]
                        if not names:
                            names = [d.name for d in prefs.devices if getattr(d, "type", "CPU") == backend]
                        if names:
                            result["backends"][backend] = names
                    except Exception:
                        continue
        except Exception:
            pass
        print("[MR_CYCLES_CAPS] " + json.dumps(result), flush=True)
        """;

    /// <summary>
    /// Parses the <c>[MR_CYCLES_CAPS]</c> JSON payload emitted by <see cref="BuildCapabilitiesProbeScript"/>.
    /// </summary>
    public static CyclesHardwareCapabilities ParseCapabilitiesProbeOutput(string blenderPath, string? stdout)
    {
        var backends = new List<CyclesGpuBackendInfo>();
        string? version = null;

        if (!string.IsNullOrWhiteSpace(stdout))
        {
            using var reader = new StringReader(stdout);
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                var trimmed = line.Trim();
                if (!trimmed.StartsWith(CapabilitiesMarkerPrefix, StringComparison.Ordinal))
                    continue;

                var json = trimmed[CapabilitiesMarkerPrefix.Length..].Trim();
                try
                {
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("version", out var verEl) && verEl.ValueKind == JsonValueKind.String)
                        version = verEl.GetString();

                    if (doc.RootElement.TryGetProperty("backends", out var backendsEl) && backendsEl.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var prop in backendsEl.EnumerateObject())
                        {
                            var code = prop.Name.Trim().ToUpperInvariant();
                            var mapped = code switch
                            {
                                "OPTIX" => (CyclesDevicePreference?)CyclesDevicePreference.OptiX,
                                "CUDA" => CyclesDevicePreference.Cuda,
                                "HIP" => CyclesDevicePreference.Hip,
                                "ONEAPI" => CyclesDevicePreference.OneApi,
                                "METAL" => CyclesDevicePreference.Metal,
                                _ => null
                            };
                            if (mapped is null || prop.Value.ValueKind != JsonValueKind.Array)
                                continue;

                            var names = new List<string>();
                            foreach (var item in prop.Value.EnumerateArray())
                            {
                                var n = item.GetString()?.Trim();
                                if (!string.IsNullOrEmpty(n))
                                    names.Add(n);
                            }

                            if (names.Count > 0)
                                backends.Add(new CyclesGpuBackendInfo(mapped.Value, code, names));
                        }
                    }
                }
                catch (Exception)
                {
                    // Ignore malformed probe output and fall back to CPU-only list.
                }

                break;
            }
        }

        return new CyclesHardwareCapabilities
        {
            BlenderPath = blenderPath,
            BlenderVersion = version,
            AvailableGpuBackends = backends
        };
    }

    /// <summary>
    /// Probes the local Blender installation once (cached by executable path) to discover its version
    /// and verified compatible Cycles GPU compute backends &amp; OptiX denoiser support.
    /// </summary>
    public static async Task<CyclesHardwareCapabilities?> ProbeCapabilitiesAsync(
        string? configuredOverridePath = null,
        CancellationToken cancellationToken = default)
    {
        var blenderPath = BlenderCliExporter.DiscoverBlenderPath(configuredOverridePath);
        if (string.IsNullOrWhiteSpace(blenderPath))
            return null;

        var fullPath = Path.GetFullPath(blenderPath);
        if (CapabilitiesCache.TryGetValue(fullPath, out var cached))
            return cached;

        var probeScriptPath = Path.Combine(Path.GetTempPath(), $"mr_cycles_probe_{Guid.NewGuid():N}.py");
        try
        {
            await File.WriteAllTextAsync(probeScriptPath, BuildCapabilitiesProbeScript(), cancellationToken).ConfigureAwait(false);

            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = fullPath,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };
            proc.StartInfo.ArgumentList.Add("--background");
            proc.StartInfo.ArgumentList.Add("--factory-startup");
            proc.StartInfo.ArgumentList.Add("--python");
            proc.StartInfo.ArgumentList.Add(probeScriptPath);

            if (!proc.Start())
                return null;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));
            using var killReg = timeoutCts.Token.Register(() =>
            {
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch (Exception) { }
            });

            var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            _ = await stderrTask.ConfigureAwait(false);

            var caps = ParseCapabilitiesProbeOutput(fullPath, stdout);
            if (string.IsNullOrWhiteSpace(caps.BlenderVersion))
            {
                var fallbackVer = await BlenderCliExporter.ProbeVersionAsync(fullPath, cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(fallbackVer))
                    caps = caps with { BlenderVersion = fallbackVer };
            }

            CapabilitiesCache[fullPath] = caps;
            return caps;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            try
            {
                if (File.Exists(probeScriptPath))
                    File.Delete(probeScriptPath);
            }
            catch (Exception)
            {
                // Ignore temp cleanup failure.
            }
        }
    }

    [GeneratedRegex(@"Fra:(\d+).*?(?:Sample\s+(\d+)/(\d+))", RegexOptions.Compiled)]
    private static partial Regex NativeCyclesSampleRegex();

    [GeneratedRegex(@"^Fra:(\d+)\b", RegexOptions.Compiled)]
    private static partial Regex NativeCyclesFrameRegex();

    /// <summary>
    /// Generates a self-contained Blender 3.6–5.x Python script that imports a baked <c>.glb</c> scene,
    /// applies the sibling <c>*.mrscene.json</c> sidecar (Lookbook sky/tonemapping, camera vertical FOV &amp;
    /// DOF curves, directional light color/energy/shadow curves), configures Cycles GPU/CPU &amp; denoising,
    /// optionally saves a packed <c>.blend</c> copy, and renders all frames deterministically.
    /// </summary>
    public static string BuildRenderScript(
        RenderExportSettings renderSettings,
        CyclesRenderSettings cyclesSettings,
        string outputFilenamePrefix = "frame_")
    {
        ArgumentNullException.ThrowIfNull(renderSettings);
        ArgumentNullException.ThrowIfNull(cyclesSettings);

        var width = Math.Clamp(renderSettings.Width, 16, 7680);
        var height = Math.Clamp(renderSettings.Height, 16, 4320);
        var fps = Math.Clamp(renderSettings.FramesPerSecond, 1, 240);
        var isExr = renderSettings.OutputKind == RenderOutputKind.ExrSequence;
        var samples = Math.Clamp(cyclesSettings.Samples, 1, 16384);
        var adaptive = cyclesSettings.UseAdaptiveSampling ? "True" : "False";
        var adaptiveThreshold = Math.Clamp(cyclesSettings.AdaptiveThreshold, 0.0001f, 1.0f);
        var maxBounces = Math.Clamp(cyclesSettings.MaxBounces, 0, 64);
        var diffuseBounces = Math.Clamp(cyclesSettings.DiffuseBounces, 0, 64);
        var glossyBounces = Math.Clamp(cyclesSettings.GlossyBounces, 0, 64);
        var transmissionBounces = Math.Clamp(cyclesSettings.TransmissionBounces, 0, 64);
        var transparentBounces = Math.Clamp(cyclesSettings.TransparentMaxBounces, 0, 64);
        var useDof = cyclesSettings.UseDepthOfField ? "True" : "False";
        var dofFStop = Math.Clamp(cyclesSettings.DofFStop, 0.1f, 128f);
        var useMotionBlur = cyclesSettings.UseMotionBlur ? "True" : "False";
        var motionShutter = Math.Clamp(cyclesSettings.MotionBlurShutter, 0.01f, 2.0f);
        var transparentBg = cyclesSettings.UseTransparentBackground ? "True" : "False";

        var devicePref = cyclesSettings.Device switch
        {
            CyclesDevicePreference.Cpu => "CPU",
            CyclesDevicePreference.Cuda => "CUDA",
            CyclesDevicePreference.OptiX => "OPTIX",
            CyclesDevicePreference.Hip => "HIP",
            CyclesDevicePreference.OneApi => "ONEAPI",
            CyclesDevicePreference.Metal => "METAL",
            _ => "AUTO"
        };

        var denoiserPref = cyclesSettings.Denoiser switch
        {
            CyclesDenoiserMode.OptiX => "OPTIX",
            CyclesDenoiserMode.None => "NONE",
            _ => "OPENIMAGEDENOISE"
        };

        var colorMgmt = cyclesSettings.ColorManagement switch
        {
            CyclesColorManagementMode.Filmic => "Filmic",
            CyclesColorManagementMode.Standard => "Standard",
            _ => "AgX"
        };

        var safePrefix = EscapePythonString(string.IsNullOrWhiteSpace(outputFilenamePrefix) ? "frame_" : outputFilenamePrefix);

        var sb = new StringBuilder();
        sb.AppendLine("# Auto-generated by Modular Render (Step 4.5 Offline Photorealistic Render Bridge - Blender Cycles)");
        sb.AppendLine("import json, math, os, sys, bpy");
        sb.AppendLine();
        sb.AppendLine("argv = sys.argv");
        sb.AppendLine("if '--' not in argv:");
        sb.AppendLine("    raise RuntimeError('Expected -- <input_glb> <sidecar_json> <output_dir> [save_blend_path]')");
        sb.AppendLine("idx = argv.index('--')");
        sb.AppendLine("if len(argv) < idx + 4:");
        sb.AppendLine("    raise RuntimeError('Expected -- <input_glb> <sidecar_json> <output_dir> [save_blend_path]')");
        sb.AppendLine();
        sb.AppendLine("input_glb = os.path.abspath(argv[idx + 1])");
        sb.AppendLine("sidecar_path = os.path.abspath(argv[idx + 2])");
        sb.AppendLine("output_dir = os.path.abspath(argv[idx + 3])");
        sb.AppendLine("save_blend_path = os.path.abspath(argv[idx + 4]) if len(argv) > idx + 4 and argv[idx + 4].strip() else ''");
        sb.AppendLine("os.makedirs(output_dir, exist_ok=True)");
        sb.AppendLine();
        sb.AppendLine("with open(sidecar_path, 'r', encoding='utf-8') as f:");
        sb.AppendLine("    sidecar = json.load(f)");
        sb.AppendLine();
        sb.AppendLine("bpy.ops.wm.read_factory_settings(use_empty=True)");
        sb.AppendLine("scene = bpy.context.scene");
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"scene.render.fps = {fps}"));
        sb.AppendLine("scene.render.fps_base = 1.0");
        sb.AppendLine("scene.frame_start = 1");
        sb.AppendLine();
        sb.AppendLine("# Import baked GLB containing skeletons, ragdoll/contact/SpringBone/soft-tissue poses, blendshapes, props, scenery, camera, and lights");
        sb.AppendLine("bpy.ops.import_scene.gltf(filepath=input_glb)");
        sb.AppendLine();
        sb.AppendLine("frame_count = max(1, int(sidecar.get('frame_count', 1)))");
        sb.AppendLine("base_frame = 1");
        sb.AppendLine("scene.frame_start = base_frame");
        sb.AppendLine("scene.frame_end = base_frame + frame_count - 1");
        sb.AppendLine("scene.frame_set(base_frame)");
        sb.AppendLine();
        sb.AppendLine("# --- Configure Cycles Render Engine & Compute Device ---");
        sb.AppendLine("scene.render.engine = 'CYCLES'");
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"scene.render.resolution_x = {width}"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"scene.render.resolution_y = {height}"));
        sb.AppendLine("scene.render.resolution_percentage = 100");
        sb.AppendLine($"scene.render.film_transparent = {transparentBg}");
        sb.AppendLine($"scene.render.use_motion_blur = {useMotionBlur}");
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"scene.render.motion_blur_shutter = {motionShutter:0.###}"));
        sb.AppendLine();
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"scene.cycles.samples = {samples}"));
        sb.AppendLine($"scene.cycles.use_adaptive_sampling = {adaptive}");
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"scene.cycles.adaptive_threshold = {adaptiveThreshold:0.####}"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"scene.cycles.max_bounces = {maxBounces}"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"scene.cycles.diffuse_bounces = {diffuseBounces}"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"scene.cycles.glossy_bounces = {glossyBounces}"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"scene.cycles.transmission_bounces = {transmissionBounces}"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"scene.cycles.transparent_max_bounces = {transparentBounces}"));
        sb.AppendLine("scene.cycles.sample_clamp_indirect = 10.0");
        sb.AppendLine("# Keep textures, shaders, and static BVH resident in GPU VRAM across animation frames");
        sb.AppendLine("if hasattr(scene.render, 'use_persistent_data'):");
        sb.AppendLine("    scene.render.use_persistent_data = True");
        sb.AppendLine();
        sb.AppendLine("def configure_cycles_device(pref):");
        sb.AppendLine("    if pref == 'CPU':");
        sb.AppendLine("        scene.cycles.device = 'CPU'");
        sb.AppendLine("        return 'CPU'");
        sb.AppendLine("    try:");
        sb.AppendLine("        addon = bpy.context.preferences.addons.get('cycles')");
        sb.AppendLine("        if addon is None:");
        sb.AppendLine("            scene.cycles.device = 'CPU'");
        sb.AppendLine("            return 'CPU'");
        sb.AppendLine("        prefs = addon.preferences");
        sb.AppendLine("        candidates = ['OPTIX', 'CUDA', 'HIP', 'ONEAPI', 'METAL'] if pref == 'AUTO' else [pref]");
        sb.AppendLine("        for backend in candidates:");
        sb.AppendLine("            try:");
        sb.AppendLine("                prefs.compute_device_type = backend");
        sb.AppendLine("                if hasattr(prefs, 'refresh_devices'):");
        sb.AppendLine("                    prefs.refresh_devices()");
        sb.AppendLine("                prefs.get_devices()");
        sb.AppendLine("                gpu_found = False");
        sb.AppendLine("                for dev in prefs.devices:");
        sb.AppendLine("                    is_target_gpu = (getattr(dev, 'type', 'CPU') == backend)");
        sb.AppendLine("                    dev.use = is_target_gpu");
        sb.AppendLine("                    if is_target_gpu:");
        sb.AppendLine("                        gpu_found = True");
        sb.AppendLine("                if gpu_found:");
        sb.AppendLine("                    scene.cycles.device = 'GPU'");
        sb.AppendLine("                    return backend");
        sb.AppendLine("            except Exception:");
        sb.AppendLine("                continue");
        sb.AppendLine("    except Exception:");
        sb.AppendLine("        pass");
        sb.AppendLine("    scene.cycles.device = 'CPU'");
        sb.AppendLine("    return 'CPU'");
        sb.AppendLine();
        sb.AppendLine($"resolved_device = configure_cycles_device('{devicePref}')");
        sb.AppendLine("if resolved_device != 'CPU' and hasattr(scene.cycles, 'use_auto_tile'):");
        sb.AppendLine("    if scene.render.resolution_x * scene.render.resolution_y <= 3840 * 2160:");
        sb.AppendLine("        scene.cycles.use_auto_tile = False");
        sb.AppendLine($"print('{DeviceMarkerPrefix} ' + resolved_device, flush=True)");
        sb.AppendLine();
        sb.AppendLine($"denoiser_pref = '{denoiserPref}'");
        sb.AppendLine("if denoiser_pref == 'NONE':");
        sb.AppendLine("    scene.cycles.use_denoising = False");
        sb.AppendLine("else:");
        sb.AppendLine("    scene.cycles.use_denoising = True");
        sb.AppendLine("    try:");
        sb.AppendLine("        if denoiser_pref == 'OPTIX' and resolved_device == 'OPTIX':");
        sb.AppendLine("            scene.cycles.denoiser = 'OPTIX'");
        sb.AppendLine("        else:");
        sb.AppendLine("            scene.cycles.denoiser = 'OPENIMAGEDENOISE'");
        sb.AppendLine("    except Exception:");
        sb.AppendLine("        try:");
        sb.AppendLine("            scene.cycles.denoiser = 'OPENIMAGEDENOISE'");
        sb.AppendLine("        except Exception:");
        sb.AppendLine("            scene.cycles.use_denoising = False");
        sb.AppendLine("    # Run OpenImageDenoise on GPU (Blender 4.1+) when rendering on GPU to eliminate CPU spikes between frames");
        sb.AppendLine("    try:");
        sb.AppendLine("        if hasattr(scene.cycles, 'denoising_use_gpu'):");
        sb.AppendLine("            scene.cycles.denoising_use_gpu = (resolved_device != 'CPU')");
        sb.AppendLine("        if hasattr(scene.cycles, 'denoising_input_passes'):");
        sb.AppendLine("            scene.cycles.denoising_input_passes = 'RGB_ALBEDO_NORMAL'");
        sb.AppendLine("        if hasattr(scene.cycles, 'denoising_prefilter'):");
        sb.AppendLine($"            scene.cycles.denoising_prefilter = '{(samples <= 128 ? "FAST" : "ACCURATE")}'");
        sb.AppendLine("    except Exception:");
        sb.AppendLine("        pass");
        sb.AppendLine();
        sb.AppendLine("# --- Sync Camera (Vertical FOV, Clips, Animated DOF) from Sidecar ---");
        sb.AppendLine("cam_obj = next((o for o in bpy.data.objects if o.type == 'CAMERA' and 'MainCamera' in o.name), None)");
        sb.AppendLine("if cam_obj is None:");
        sb.AppendLine("    cam_obj = next((o for o in bpy.data.objects if o.type == 'CAMERA'), None)");
        sb.AppendLine("if cam_obj is None:");
        sb.AppendLine("    cam_data = bpy.data.cameras.new('MainCamera')");
        sb.AppendLine("    cam_obj = bpy.data.objects.new('MainCamera', cam_data)");
        sb.AppendLine("    scene.collection.objects.link(cam_obj)");
        sb.AppendLine("    cam_obj.location = (0.0, -4.0, 1.5)");
        sb.AppendLine("    cam_obj.rotation_euler = (math.radians(85.0), 0.0, 0.0)");
        sb.AppendLine("scene.camera = cam_obj");
        sb.AppendLine("cam_data = cam_obj.data");
        sb.AppendLine("cam_data.sensor_fit = 'VERTICAL'");
        sb.AppendLine("cam_data.lens_unit = 'FOV'");
        sb.AppendLine($"use_dof_setting = {useDof}");
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"cam_data.dof.aperture_fstop = {dofFStop:0.###}"));
        sb.AppendLine();
        sb.AppendLine("for cf in sidecar.get('camera_frames', []):");
        sb.AppendLine("    f_num = base_frame + int(cf.get('frame', 0))");
        sb.AppendLine("    fov_deg = max(5.0, min(160.0, float(cf.get('fov_degrees', 45.0))))");
        sb.AppendLine("    cam_data.angle = math.radians(fov_deg)");
        sb.AppendLine("    cam_data.clip_start = max(0.005, float(cf.get('near_clip', 0.05)))");
        sb.AppendLine("    cam_data.clip_end = max(10.0, float(cf.get('far_clip', 500.0)))");
        sb.AppendLine("    cam_data.keyframe_insert(data_path='lens', frame=f_num)");
        sb.AppendLine("    cam_data.keyframe_insert(data_path='clip_start', frame=f_num)");
        sb.AppendLine("    cam_data.keyframe_insert(data_path='clip_end', frame=f_num)");
        sb.AppendLine("    if use_dof_setting:");
        sb.AppendLine("        dof_on = bool(cf.get('dof_enabled', False))");
        sb.AppendLine("        focus_dist = max(0.1, float(cf.get('focus_distance', 4.0)))");
        sb.AppendLine("        cam_data.dof.use_dof = dof_on");
        sb.AppendLine("        cam_data.dof.focus_distance = focus_dist");
        sb.AppendLine("        cam_data.dof.keyframe_insert(data_path='use_dof', frame=f_num)");
        sb.AppendLine("        cam_data.dof.keyframe_insert(data_path='focus_distance', frame=f_num)");
        sb.AppendLine("    else:");
        sb.AppendLine("        cam_data.dof.use_dof = False");
        sb.AppendLine();
        sb.AppendLine("# --- Sync Studio Directional & Placeable Point/Spot/Area Lights ---");
        sb.AppendLine("def find_light_object(target_name):");
        sb.AppendLine("    exact = next((o for o in bpy.data.objects if o.type == 'LIGHT' and o.name == target_name), None)");
        sb.AppendLine("    if exact is not None:");
        sb.AppendLine("        return exact");
        sb.AppendLine("    lowered = target_name.lower()");
        sb.AppendLine("    return next((o for o in bpy.data.objects if o.type == 'LIGHT' and lowered in o.name.lower()), None)");
        sb.AppendLine();
        sb.AppendLine("_light_kind_by_int = {0: 'directional', 1: 'point', 2: 'spot', 3: 'area'}");
        sb.AppendLine("env_meta = sidecar.get('environment') or {}");
        sb.AppendLine("shadows_enabled = bool(env_meta.get('ShadowsEnabled', env_meta.get('shadows_enabled', True)))");
        sb.AppendLine("for light_entry in sidecar.get('lights', []):");
        sb.AppendLine("    lname = str(light_entry.get('name', ''))");
        sb.AppendLine("    lobj = find_light_object(lname)");
        sb.AppendLine("    if lobj is None:");
        sb.AppendLine("        continue");
        sb.AppendLine("    ldata = lobj.data");
        sb.AppendLine("    raw_kind = light_entry.get('kind', 0)");
        sb.AppendLine("    lkind = _light_kind_by_int.get(raw_kind, str(raw_kind).lower()) if isinstance(raw_kind, int) else str(raw_kind).lower()");
        sb.AppendLine("    default_casts = bool(light_entry.get('casts_shadows', False))");
        sb.AppendLine("    shadow_radius = max(0.0, float(light_entry.get('shadow_radius', 0.15)))");
        sb.AppendLine("    if lkind == 'point':");
        sb.AppendLine("        ldata.type = 'POINT'");
        sb.AppendLine("        if hasattr(ldata, 'shadow_soft_size'):");
        sb.AppendLine("            ldata.shadow_soft_size = shadow_radius");
        sb.AppendLine("    elif lkind == 'spot':");
        sb.AppendLine("        ldata.type = 'SPOT'");
        sb.AppendLine("        if hasattr(ldata, 'shadow_soft_size'):");
        sb.AppendLine("            ldata.shadow_soft_size = shadow_radius");
        sb.AppendLine("        if hasattr(ldata, 'spot_size'):");
        sb.AppendLine("            ldata.spot_size = math.radians(max(4.0, min(178.0, float(light_entry.get('spot_angle_degrees', 38.0)) * 2.0)))");
        sb.AppendLine("        if hasattr(ldata, 'spot_blend'):");
        sb.AppendLine("            ldata.spot_blend = 0.28");
        sb.AppendLine("    elif lkind == 'area':");
        sb.AppendLine("        ldata.type = 'AREA'");
        sb.AppendLine("        if hasattr(ldata, 'shape'):");
        sb.AppendLine("            ldata.shape = 'RECTANGLE'");
        sb.AppendLine("        if hasattr(ldata, 'size'):");
        sb.AppendLine("            ldata.size = max(0.05, float(light_entry.get('area_width', 1.5)))");
        sb.AppendLine("        if hasattr(ldata, 'size_y'):");
        sb.AppendLine("            ldata.size_y = max(0.05, float(light_entry.get('area_height', 1.0)))");
        sb.AppendLine("    else:");
        sb.AppendLine("        ldata.type = 'SUN'");
        sb.AppendLine("        if hasattr(ldata, 'angle'):");
        sb.AppendLine("            ldata.angle = math.radians(2.2 if (default_casts and shadows_enabled) else 14.0)");
        sb.AppendLine("    if hasattr(ldata, 'use_shadow'):");
        sb.AppendLine("        ldata.use_shadow = default_casts if lkind != 'directional' else (default_casts and shadows_enabled)");
        sb.AppendLine("    energy_scale = 2.8 if lkind == 'directional' else (95.0 if lkind == 'area' else 65.0)");
        sb.AppendLine("    for lf in light_entry.get('frames', []):");
        sb.AppendLine("        f_num = base_frame + int(lf.get('frame', 0))");
        sb.AppendLine("        col = lf.get('color') or {}");
        sb.AppendLine("        r = float(col.get('R', col.get('r', 1.0)))");
        sb.AppendLine("        g = float(col.get('G', col.get('g', 1.0)))");
        sb.AppendLine("        b = float(col.get('B', col.get('b', 1.0)))");
        sb.AppendLine("        lf_enabled = bool(lf.get('enabled', True))");
        sb.AppendLine("        energy = (max(0.0, float(lf.get('energy', 1.0))) * energy_scale) if lf_enabled else 0.0");
        sb.AppendLine("        ldata.color = (r, g, b)");
        sb.AppendLine("        ldata.energy = energy");
        sb.AppendLine("        ldata.keyframe_insert(data_path='color', frame=f_num)");
        sb.AppendLine("        ldata.keyframe_insert(data_path='energy', frame=f_num)");
        sb.AppendLine("        lf_shadows = lf.get('casts_shadows', None)");
        sb.AppendLine("        if lf_shadows is not None and hasattr(ldata, 'use_shadow'):");
        sb.AppendLine("            ldata.use_shadow = bool(lf_shadows)");
        sb.AppendLine("            ldata.keyframe_insert(data_path='use_shadow', frame=f_num)");
        sb.AppendLine("        lf_spot = lf.get('spot_angle_degrees', None)");
        sb.AppendLine("        if lkind == 'spot' and lf_spot is not None and hasattr(ldata, 'spot_size'):");
        sb.AppendLine("            ldata.spot_size = math.radians(max(4.0, min(178.0, float(lf_spot) * 2.0)))");
        sb.AppendLine("            ldata.keyframe_insert(data_path='spot_size', frame=f_num)");
        sb.AppendLine();
        sb.AppendLine("# --- Build Lookbook World Sky Gradient & Color Management ---");
        sb.AppendLine("def read_rgb(d, key_pascal, key_snake, fallback):");
        sb.AppendLine("    c = d.get(key_pascal) or d.get(key_snake)");
        sb.AppendLine("    if not isinstance(c, dict):");
        sb.AppendLine("        return fallback");
        sb.AppendLine("    return (float(c.get('R', c.get('r', fallback[0]))), float(c.get('G', c.get('g', fallback[1]))), float(c.get('B', c.get('b', fallback[2]))))");
        sb.AppendLine();
        sb.AppendLine("sky_top = read_rgb(env_meta, 'SkyTopColor', 'sky_top_color', (0.18, 0.24, 0.36))");
        sb.AppendLine("sky_horizon = read_rgb(env_meta, 'SkyHorizonColor', 'sky_horizon_color', (0.45, 0.50, 0.58))");
        sb.AppendLine("sky_ground = read_rgb(env_meta, 'GroundColor', 'ground_color', (0.12, 0.13, 0.15))");
        sb.AppendLine("ambient_energy = max(0.05, float(env_meta.get('AmbientEnergy', env_meta.get('ambient_energy', 0.65))))");
        sb.AppendLine("lookbook_exposure = max(0.05, float(env_meta.get('Exposure', env_meta.get('exposure', 1.0))))");
        sb.AppendLine("lookbook_contrast = float(env_meta.get('Contrast', env_meta.get('contrast', 1.0)))");
        sb.AppendLine("active_preset_raw = env_meta.get('ActivePreset', env_meta.get('active_preset', 'SoftStudioPbr'))");
        sb.AppendLine("_preset_by_int = {0: 'softstudiopbr', 1: 'goldenhourrim', 2: 'highcontrastnoir', 3: 'animecelinkoutlines', 4: 'claymannequin'}");
        sb.AppendLine("active_preset = _preset_by_int.get(active_preset_raw, str(active_preset_raw).lower().replace('_', '')) if isinstance(active_preset_raw, int) else str(active_preset_raw).lower().replace('_', '')");
        sb.AppendLine();
        sb.AppendLine("world = bpy.data.worlds.new('ModularRenderWorld')");
        sb.AppendLine("scene.world = world");
        sb.AppendLine("world.use_nodes = True");
        sb.AppendLine("wnodes = world.node_tree.nodes");
        sb.AppendLine("wlinks = world.node_tree.links");
        sb.AppendLine("wnodes.clear()");
        sb.AppendLine("custom_skybox_path = str(env_meta.get('CustomSkyboxPath', env_meta.get('custom_skybox_path', '')) or '').strip()");
        sb.AppendLine("custom_skybox_rot = float(env_meta.get('CustomSkyboxRotationDegrees', env_meta.get('custom_skybox_rotation_degrees', 0.0)) or 0.0)");
        sb.AppendLine("custom_skybox_energy = max(0.0, float(env_meta.get('CustomSkyboxEnergy', env_meta.get('custom_skybox_energy', 1.0)) or 1.0))");
        sb.AppendLine("n_bg = wnodes.new('ShaderNodeBackground')");
        sb.AppendLine("n_out = wnodes.new('ShaderNodeOutputWorld')");
        sb.AppendLine("used_hdri = False");
        sb.AppendLine("if custom_skybox_path and os.path.isfile(custom_skybox_path):");
        sb.AppendLine("    try:");
        sb.AppendLine("        n_tc = wnodes.new('ShaderNodeTexCoord')");
        sb.AppendLine("        n_mapping = wnodes.new('ShaderNodeMapping')");
        sb.AppendLine("        n_mapping.inputs['Rotation'].default_value = (0.0, 0.0, math.radians(custom_skybox_rot))");
        sb.AppendLine("        n_env = wnodes.new('ShaderNodeTexEnvironment')");
        sb.AppendLine("        n_env.image = bpy.data.images.load(os.path.abspath(custom_skybox_path), check_existing=True)");
        sb.AppendLine("        n_bg.inputs['Strength'].default_value = ambient_energy * custom_skybox_energy");
        sb.AppendLine("        wlinks.new(n_tc.outputs['Generated'], n_mapping.inputs['Vector'])");
        sb.AppendLine("        wlinks.new(n_mapping.outputs['Vector'], n_env.inputs['Vector'])");
        sb.AppendLine("        wlinks.new(n_env.outputs['Color'], n_bg.inputs['Color'])");
        sb.AppendLine("        wlinks.new(n_bg.outputs['Background'], n_out.inputs['Surface'])");
        sb.AppendLine("        used_hdri = True");
        sb.AppendLine("    except Exception as sky_ex:");
        sb.AppendLine("        print('Warning: Failed to load custom HDRI skybox: ' + str(sky_ex), flush=True)");
        sb.AppendLine("if not used_hdri:");
        sb.AppendLine("    n_texcoord = wnodes.new('ShaderNodeTexCoord')");
        sb.AppendLine("    n_sep = wnodes.new('ShaderNodeSeparateXYZ')");
        sb.AppendLine("    n_map = wnodes.new('ShaderNodeMapRange')");
        sb.AppendLine("    n_map.inputs['From Min'].default_value = -0.35");
        sb.AppendLine("    n_map.inputs['From Max'].default_value = 0.85");
        sb.AppendLine("    n_ramp = wnodes.new('ShaderNodeValToRGB')");
        sb.AppendLine("    n_ramp.color_ramp.interpolation = 'LINEAR'");
        sb.AppendLine("    n_ramp.color_ramp.elements[0].position = 0.0");
        sb.AppendLine("    n_ramp.color_ramp.elements[0].color = (sky_ground[0], sky_ground[1], sky_ground[2], 1.0)");
        sb.AppendLine("    mid_el = n_ramp.color_ramp.elements.new(0.45)");
        sb.AppendLine("    mid_el.color = (sky_horizon[0], sky_horizon[1], sky_horizon[2], 1.0)");
        sb.AppendLine("    n_ramp.color_ramp.elements[2].position = 1.0");
        sb.AppendLine("    n_ramp.color_ramp.elements[2].color = (sky_top[0], sky_top[1], sky_top[2], 1.0)");
        sb.AppendLine("    n_bg.inputs['Strength'].default_value = ambient_energy * 0.85");
        sb.AppendLine("    wlinks.new(n_texcoord.outputs['Generated'], n_sep.inputs['Vector'])");
        sb.AppendLine("    wlinks.new(n_sep.outputs['Z'], n_map.inputs['Value'])");
        sb.AppendLine("    wlinks.new(n_map.outputs['Result'], n_ramp.inputs['Fac'])");
        sb.AppendLine("    wlinks.new(n_ramp.outputs['Color'], n_bg.inputs['Color'])");
        sb.AppendLine("    wlinks.new(n_bg.outputs['Background'], n_out.inputs['Surface'])");
        sb.AppendLine();
        sb.AppendLine("# --- Upgrade Liquid Surface Shaders & Import Native Alembic (.abc) Liquid Caches (Step 4.6) ---");
        sb.AppendLine("def build_cycles_liquid_material(mat_name, col_rgb, roughness, ior, transmission, emission_strength, wave_freq, wave_amp, wave_speed):");
        sb.AppendLine("    mat = bpy.data.materials.new(mat_name)");
        sb.AppendLine("    mat.use_nodes = True");
        sb.AppendLine("    nt = mat.node_tree");
        sb.AppendLine("    bsdf = next((n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED'), None)");
        sb.AppendLine("    if bsdf is None:");
        sb.AppendLine("        return mat");
        sb.AppendLine("    bsdf.inputs['Base Color'].default_value = (col_rgb[0], col_rgb[1], col_rgb[2], 1.0)");
        sb.AppendLine("    bsdf.inputs['Roughness'].default_value = max(0.01, min(1.0, roughness))");
        sb.AppendLine("    if 'IOR' in bsdf.inputs:");
        sb.AppendLine("        bsdf.inputs['IOR'].default_value = max(1.0, min(2.5, ior))");
        sb.AppendLine("    for trans_key in ('Transmission Weight', 'Transmission'):");
        sb.AppendLine("        if trans_key in bsdf.inputs:");
        sb.AppendLine("            bsdf.inputs[trans_key].default_value = max(0.0, min(1.0, transmission))");
        sb.AppendLine("            break");
        sb.AppendLine("    if emission_strength > 0.001:");
        sb.AppendLine("        for em_key in ('Emission Color', 'Emission'):");
        sb.AppendLine("            if em_key in bsdf.inputs:");
        sb.AppendLine("                bsdf.inputs[em_key].default_value = (col_rgb[0], col_rgb[1], col_rgb[2], 1.0)");
        sb.AppendLine("                break");
        sb.AppendLine("        if 'Emission Strength' in bsdf.inputs:");
        sb.AppendLine("            bsdf.inputs['Emission Strength'].default_value = emission_strength");
        sb.AppendLine("    if wave_amp > 0.0005:");
        sb.AppendLine("        tc = nt.nodes.new('ShaderNodeTexCoord')");
        sb.AppendLine("        noise = nt.nodes.new('ShaderNodeTexNoise')");
        sb.AppendLine("        noise.noise_dimensions = '4D'");
        sb.AppendLine("        noise.inputs['Scale'].default_value = max(0.5, wave_freq * 1.4)");
        sb.AppendLine("        noise.inputs['Detail'].default_value = 5.0");
        sb.AppendLine("        noise.inputs['Roughness'].default_value = 0.45");
        sb.AppendLine("        bump = nt.nodes.new('ShaderNodeBump')");
        sb.AppendLine("        bump.inputs['Strength'].default_value = min(1.0, wave_amp * 4.5)");
        sb.AppendLine("        bump.inputs['Distance'].default_value = max(0.02, wave_amp)");
        sb.AppendLine("        nt.links.new(tc.outputs['Object'], noise.inputs['Vector'])");
        sb.AppendLine("        nt.links.new(noise.outputs['Fac'], bump.inputs['Height'])");
        sb.AppendLine("        nt.links.new(bump.outputs['Normal'], bsdf.inputs['Normal'])");
        sb.AppendLine("        noise.inputs['W'].default_value = 0.0");
        sb.AppendLine("        noise.inputs['W'].keyframe_insert(data_path='default_value', frame=base_frame)");
        sb.AppendLine("        end_w = (max(1, frame_count - 1) / max(1.0, float(scene.render.fps))) * max(0.1, wave_speed) * 0.45");
        sb.AppendLine("        noise.inputs['W'].default_value = end_w");
        sb.AppendLine("        noise.inputs['W'].keyframe_insert(data_path='default_value', frame=base_frame + max(1, frame_count - 1))");
        sb.AppendLine("    return mat");
        sb.AppendLine();
        sb.AppendLine("def collect_descendant_meshes(root_obj):");
        sb.AppendLine("    meshes = []");
        sb.AppendLine("    stack = [root_obj]");
        sb.AppendLine("    while stack:");
        sb.AppendLine("        cur = stack.pop()");
        sb.AppendLine("        if cur.type == 'MESH':");
        sb.AppendLine("            meshes.append(cur)");
        sb.AppendLine("        stack.extend(cur.children)");
        sb.AppendLine("    return meshes");
        sb.AppendLine();
        sb.AppendLine("for lp in sidecar.get('liquid_props', []):");
        sb.AppendLine("    lp_kind = str(lp.get('Kind', lp.get('kind', ''))).lower()");
        sb.AppendLine("    lp_name = str(lp.get('Name', lp.get('name', 'Liquid')))");
        sb.AppendLine("    if lp_kind == 'liquidsurface' or lp_kind == 'liquid_surface':");
        sb.AppendLine("        ls = lp.get('LiquidSurface') or lp.get('liquid_surface') or {}");
        sb.AppendLine("        col = read_rgb(ls, 'ShallowColor', 'shallow_color', (0.24, 0.76, 0.88))");
        sb.AppendLine("        rough = float(ls.get('Roughness', ls.get('roughness', 0.08)))");
        sb.AppendLine("        ior = float(ls.get('RefractionIor', ls.get('refraction_ior', 1.333)))");
        sb.AppendLine("        em = float(ls.get('EmissionStrength', ls.get('emission_strength', 0.0)))");
        sb.AppendLine("        wf = float(ls.get('WaveFrequency', ls.get('wave_frequency', 2.4)))");
        sb.AppendLine("        wa = float(ls.get('WaveAmplitude', ls.get('wave_amplitude', 0.045)))");
        sb.AppendLine("        ws = float(ls.get('WaveSpeed', ls.get('wave_speed', 1.45)))");
        sb.AppendLine("        trans = 0.0 if em > 0.1 else 0.92");
        sb.AppendLine("        lmat = build_cycles_liquid_material(f'MR_Liquid_{lp_name}', col, rough, ior, trans, em, wf, wa, ws)");
        sb.AppendLine("        target_obj = next((o for o in bpy.data.objects if lp_name.lower() in o.name.lower()), None)");
        sb.AppendLine("        if target_obj is not None:");
        sb.AppendLine("            for m_obj in collect_descendant_meshes(target_obj):");
        sb.AppendLine("                m_obj.data.materials.clear()");
        sb.AppendLine("                m_obj.data.materials.append(lmat)");
        sb.AppendLine("    elif lp_kind == 'liquidcache' or lp_kind == 'liquid_cache':");
        sb.AppendLine("        lc = lp.get('LiquidCache') or lp.get('liquid_cache') or {}");
        sb.AppendLine("        src_path = str(lc.get('SourcePath', lc.get('source_path', ''))).strip()");
        sb.AppendLine("        if src_path.lower().endswith('.abc') and os.path.isfile(src_path):");
        sb.AppendLine("            existing_proxy = next((o for o in bpy.data.objects if lp_name.lower() in o.name.lower()), None)");
        sb.AppendLine("            proxy_loc = tuple(existing_proxy.location) if existing_proxy is not None else (0.0, 0.0, 0.0)");
        sb.AppendLine("            proxy_rot = tuple(existing_proxy.rotation_euler) if existing_proxy is not None else (0.0, 0.0, 0.0)");
        sb.AppendLine("            proxy_scl = tuple(existing_proxy.scale) if existing_proxy is not None else (1.0, 1.0, 1.0)");
        sb.AppendLine("            if existing_proxy is not None:");
        sb.AppendLine("                for m_obj in collect_descendant_meshes(existing_proxy):");
        sb.AppendLine("                    m_obj.hide_render = True");
        sb.AppendLine("                    m_obj.hide_viewport = True");
        sb.AppendLine("            before_objs = set(bpy.data.objects)");
        sb.AppendLine("            bpy.ops.wm.alembic_import(filepath=os.path.abspath(src_path), set_frame_range=False)");
        sb.AppendLine("            new_objs = [o for o in bpy.data.objects if o not in before_objs]");
        sb.AppendLine("            mat_preset = str(lc.get('MaterialPreset', lc.get('material_preset', 'clear_water'))).lower()");
        sb.AppendLine("            lmat = None");
        sb.AppendLine("            if mat_preset not in ('source', 'keepsourcematerial'):");
        sb.AppendLine("                col = read_rgb(lc, 'TintColor', 'tint_color', (0.24, 0.74, 0.90))");
        sb.AppendLine("                rough = float(lc.get('Roughness', lc.get('roughness', 0.06)))");
        sb.AppendLine("                ior = float(lc.get('RefractionIor', lc.get('refraction_ior', 1.333)))");
        sb.AppendLine("                em = 2.0 if 'lava' in mat_preset else 0.0");
        sb.AppendLine("                trans = 0.0 if em > 0.1 else 0.94");
        sb.AppendLine("                lmat = build_cycles_liquid_material(f'MR_LiquidCache_{lp_name}', col, rough, ior, trans, em, 0.0, 0.0, 0.0)");
        sb.AppendLine("            abc_parent = bpy.data.objects.new(f'MR_Alembic_{lp_name}', None)");
        sb.AppendLine("            scene.collection.objects.link(abc_parent)");
        sb.AppendLine("            abc_parent.location = proxy_loc");
        sb.AppendLine("            abc_parent.rotation_euler = proxy_rot");
        sb.AppendLine("            abc_parent.scale = proxy_scl");
        sb.AppendLine("            for no in new_objs:");
        sb.AppendLine("                if no.parent is None:");
        sb.AppendLine("                    no.parent = abc_parent");
        sb.AppendLine("                if lmat is not None and no.type == 'MESH':");
        sb.AppendLine("                    no.data.materials.clear()");
        sb.AppendLine("                    no.data.materials.append(lmat)");
        sb.AppendLine();
        sb.AppendLine("""
# Step 6.11: Deterministic per-frame animated Particle / VFX props in Cycles
particle_props = sidecar.get('particle_props', [])
mr_particle_runtimes = []
if particle_props:
    def _mr_hash01(seed_u, idx_u, ch_u):
        h = (seed_u ^ ((idx_u * 0x9E3779B9) & 0xFFFFFFFF) ^ ((ch_u * 0x85EBCA6B) & 0xFFFFFFFF)) & 0xFFFFFFFF
        h = (h ^ (h >> 16)) & 0xFFFFFFFF
        h = (h * 0x7FEB352D) & 0xFFFFFFFF
        h = (h ^ (h >> 15)) & 0xFFFFFFFF
        h = (h * 0x846CA68B) & 0xFFFFFFFF
        h = (h ^ (h >> 16)) & 0xFFFFFFFF
        return (h & 0x00FFFFFF) / 16777216.0

    def _mr_smoothstep(e0, e1, x):
        if e1 <= e0:
            return 1.0 if x >= e1 else 0.0
        t = max(0.0, min(1.0, (x - e0) / (e1 - e0)))
        return t * t * (3.0 - 2.0 * t)

    def _mr_build_particle_material(mat_name, emission_strength, opacity, additive):
        mat = bpy.data.materials.new(mat_name)
        mat.use_nodes = True
        nt = mat.node_tree
        nt.nodes.clear()
        out_n = nt.nodes.new('ShaderNodeOutputMaterial')
        attr_n = nt.nodes.new('ShaderNodeAttribute')
        attr_n.attribute_name = 'Col'
        trans_n = nt.nodes.new('ShaderNodeBsdfTransparent')
        em_n = nt.nodes.new('ShaderNodeEmission')
        em_n.inputs['Strength'].default_value = max(0.25, 1.0 + float(emission_strength))
        nt.links.new(attr_n.outputs['Color'], em_n.inputs['Color'])
        if additive:
            add_n = nt.nodes.new('ShaderNodeAddShader')
            mul_n = nt.nodes.new('ShaderNodeMath')
            mul_n.operation = 'MULTIPLY'
            mul_n.inputs[1].default_value = max(0.05, min(1.0, float(opacity)))
            nt.links.new(attr_n.outputs['Alpha'], mul_n.inputs[0])
            mix_em = nt.nodes.new('ShaderNodeMixShader')
            nt.links.new(mul_n.outputs['Value'], mix_em.inputs['Fac'])
            nt.links.new(trans_n.outputs['BSDF'], mix_em.inputs[1])
            nt.links.new(em_n.outputs['Emission'], mix_em.inputs[2])
            nt.links.new(trans_n.outputs['BSDF'], add_n.inputs[0])
            nt.links.new(mix_em.outputs['Shader'], add_n.inputs[1])
            nt.links.new(add_n.outputs['Shader'], out_n.inputs['Surface'])
        else:
            mix_n = nt.nodes.new('ShaderNodeMixShader')
            nt.links.new(attr_n.outputs['Alpha'], mix_n.inputs['Fac'])
            nt.links.new(trans_n.outputs['BSDF'], mix_n.inputs[1])
            nt.links.new(em_n.outputs['Emission'], mix_n.inputs[2])
            nt.links.new(mix_n.outputs['Shader'], out_n.inputs['Surface'])
        return mat

    def _mr_update_particle_mesh(rt, t_sec):
        ps = rt['settings']
        mesh = rt['mesh']
        count = max(1, min(2000, int(ps.get('particle_count', ps.get('ParticleCount', 180)))))
        start_t = max(0.0, float(ps.get('start_time_seconds', ps.get('StartTimeSeconds', 0.0))))
        end_t = ps.get('end_time_seconds', ps.get('EndTimeSeconds', None))
        loop_on = bool(ps.get('loop', ps.get('Loop', True)))
        prewarm = bool(ps.get('prewarm', ps.get('Prewarm', True)))
        elapsed = t_sec - start_t
        verts = []
        faces = []
        vcols = []
        if elapsed >= 0.0:
            seed_u = int(ps.get('seed', ps.get('Seed', 1337))) & 0xFFFFFFFF
            base_life = max(0.05, float(ps.get('lifetime_seconds', ps.get('LifetimeSeconds', 4.5))))
            life_rand = max(0.0, min(0.85, float(ps.get('lifetime_randomness', ps.get('LifetimeRandomness', 0.35)))))
            size_base = max(0.002, float(ps.get('particle_size', ps.get('ParticleSize', 0.055))))
            size_rand = max(0.0, min(0.9, float(ps.get('size_randomness', ps.get('SizeRandomness', 0.45)))))
            s_scale = float(ps.get('start_scale', ps.get('StartScale', 0.7)))
            e_scale = float(ps.get('end_scale', ps.get('EndScale', 1.1)))
            stretch = max(0.2, float(ps.get('stretch_factor', ps.get('StretchFactor', 1.0))))
            opacity = max(0.0, min(1.0, float(ps.get('opacity', ps.get('Opacity', 0.75)))))
            fade_in_f = float(ps.get('fade_in_fraction', ps.get('FadeInFraction', 0.2)))
            fade_out_f = float(ps.get('fade_out_fraction', ps.get('FadeOutFraction', 0.25)))
            em_sz = ps.get('emitter_size', ps.get('EmitterSize', {})) or {}
            ex = max(0.02, float(em_sz.get('x', em_sz.get('X', 4.0))))
            ey = max(0.02, float(em_sz.get('y', em_sz.get('Y', 2.6))))
            ez = max(0.02, float(em_sz.get('z', em_sz.get('Z', 4.0))))
            bv = ps.get('base_velocity', ps.get('BaseVelocity', {})) or {}
            bvx = float(bv.get('x', bv.get('X', 0.0)))
            bvy = float(bv.get('y', bv.get('Y', 0.08)))
            bvz = float(bv.get('z', bv.get('Z', 0.0)))
            spread = max(0.0, float(ps.get('velocity_spread', ps.get('VelocitySpread', 0.16))))
            grav = float(ps.get('gravity', ps.get('Gravity', 0.0)))
            wd = ps.get('wind', ps.get('Wind', {})) or {}
            ax = float(wd.get('x', wd.get('X', 0.0)))
            ay = grav + float(wd.get('y', wd.get('Y', 0.0)))
            az = float(wd.get('z', wd.get('Z', 0.0)))
            turb_s = max(0.0, float(ps.get('turbulence_strength', ps.get('TurbulenceStrength', 0.2))))
            turb_f = max(0.05, float(ps.get('turbulence_frequency', ps.get('TurbulenceFrequency', 0.85))))
            floor_col = bool(ps.get('floor_collision', ps.get('FloorCollision', False)))
            floor_bnc = bool(ps.get('floor_bounce', ps.get('FloorBounce', False)))
            floor_y = float(ps.get('floor_y', ps.get('FloorY', 0.0)))
            rest = max(0.0, min(0.95, float(ps.get('bounce_restitution', ps.get('BounceRestitution', 0.4)))))
            shape_str = str(ps.get('emitter_shape', ps.get('EmitterShape', 'box_volume'))).lower()
            rshape_str = str(ps.get('render_shape', ps.get('RenderShape', 'soft_circle'))).lower()
            is_streak = 'streak' in rshape_str
            sc = ps.get('start_color', ps.get('StartColor', {})) or {}
            ec = ps.get('end_color', ps.get('EndColor', {})) or {}
            sc_rgba = (float(sc.get('r', sc.get('R', 1.0))), float(sc.get('g', sc.get('G', 1.0))), float(sc.get('b', sc.get('B', 1.0))), float(sc.get('a', sc.get('A', 1.0))))
            ec_rgba = (float(ec.get('r', ec.get('R', 1.0))), float(ec.get('g', ec.get('G', 1.0))), float(ec.get('b', ec.get('B', 1.0))), float(ec.get('a', ec.get('A', 0.5))))
            for i in range(count):
                phase = ((i + _mr_hash01(seed_u, i, 0)) / count) % 1.0
                life = max(0.05, base_life * (1.0 + (_mr_hash01(seed_u, i, 1) * 2.0 - 1.0) * life_rand))
                if loop_on:
                    shifted = elapsed + phase * life if prewarm else elapsed - phase * life
                    if shifted < 0.0:
                        continue
                    cyc_i = int(math.floor(shifted / life))
                    age = shifted - cyc_i * life
                    cyc = (cyc_i + 1024) & 0xFFFFFFFF
                    if end_t is not None and (t_sec - age) > float(end_t) + 1e-4:
                        continue
                else:
                    spawn_t = start_t + (0.0 if prewarm else phase * min(life * 0.5, 1.5))
                    if end_t is not None and spawn_t > float(end_t) + 1e-4:
                        continue
                    age = t_sec - spawn_t
                    if age < 0.0 or age > life:
                        continue
                    cyc = 0
                u = max(0.0, min(1.0, age / life))
                r0 = _mr_hash01(seed_u, i, cyc * 17 + 3)
                r1 = _mr_hash01(seed_u, i, cyc * 17 + 4)
                r2 = _mr_hash01(seed_u, i, cyc * 17 + 5)
                r3 = _mr_hash01(seed_u, i, cyc * 17 + 6)
                r4 = _mr_hash01(seed_u, i, cyc * 17 + 7)
                r5 = _mr_hash01(seed_u, i, cyc * 17 + 8)
                r6 = _mr_hash01(seed_u, i, cyc * 17 + 9)
                r7 = _mr_hash01(seed_u, i, cyc * 17 + 10)
                if 'sphere' in shape_str:
                    zu = r0 * 2.0 - 1.0
                    th = r1 * math.tau
                    rr = math.sqrt(max(0.0, 1.0 - zu * zu))
                    rs = (max(0.0, min(1.0, r2))) ** (1.0 / 3.0)
                    px, py, pz = rr * math.cos(th) * (ex * 0.5) * rs, (ey * 0.5) + zu * (ey * 0.5) * rs, rr * math.sin(th) * (ez * 0.5) * rs
                elif 'cone' in shape_str:
                    ang = r0 * math.tau
                    rad = math.sqrt(max(0.0, min(1.0, r1)))
                    px, py, pz = math.cos(ang) * (ex * 0.5) * rad, r2 * (ey * 0.4), math.sin(ang) * (ez * 0.5) * rad
                else:
                    px, py, pz = (r0 - 0.5) * ex, r1 * ey, (r2 - 0.5) * ez
                if 'cone' in shape_str:
                    ang = r3 * math.tau
                    rad = math.sqrt(max(0.0, min(1.0, r4))) * spread
                    vx, vy, vz = bvx + math.cos(ang) * rad, bvy * (0.65 + 0.70 * r5), bvz + math.sin(ang) * rad
                else:
                    zu = r3 * 2.0 - 1.0
                    th = r4 * math.tau
                    rr = math.sqrt(max(0.0, 1.0 - zu * zu))
                    sp = spread * (0.35 + 0.65 * r5)
                    vx, vy, vz = bvx + rr * math.cos(th) * sp, bvy + zu * sp, bvz + rr * math.sin(th) * sp
                x = px + vx * age + 0.5 * ax * age * age
                y = py + vy * age + 0.5 * ay * age * age
                z = pz + vz * age + 0.5 * az * age * age
                cvx, cvy, cvz = vx + ax * age, vy + ay * age, vz + az * age
                if turb_s > 1e-5:
                    wt = turb_f * math.tau * age
                    ramp = min(1.0, age / 0.25)
                    x += math.sin(wt + r6 * math.tau) * turb_s * ramp
                    y += math.cos(wt * 0.83 + r7 * math.tau) * (turb_s * 0.45) * ramp
                    z += math.cos(wt * 0.91 + (r6 + r7) * math.pi) * turb_s * ramp
                if floor_col and y < floor_y:
                    if not floor_bnc or rest <= 0.01:
                        continue
                    y = floor_y + abs(floor_y - y) * rest
                    cvy = abs(cvy) * rest
                fi = _mr_smoothstep(0.0, fade_in_f, u) if fade_in_f > 1e-4 else 1.0
                fo = 1.0 - _mr_smoothstep(1.0 - fade_out_f, 1.0, u) if fade_out_f > 1e-4 else 1.0
                cr = sc_rgba[0] + (ec_rgba[0] - sc_rgba[0]) * u
                cg = sc_rgba[1] + (ec_rgba[1] - sc_rgba[1]) * u
                cb = sc_rgba[2] + (ec_rgba[2] - sc_rgba[2]) * u
                ca = max(0.0, min(1.0, (sc_rgba[3] + (ec_rgba[3] - sc_rgba[3]) * u) * fi * fo * opacity))
                if ca <= 0.004:
                    continue
                sz = max(0.002, size_base * (1.0 + (r6 * 2.0 - 1.0) * size_rand) * (s_scale + (e_scale - s_scale) * u))
                hw = sz * 0.5
                hh = max(hw, sz * stretch * 0.5) if is_streak else hw
                bx, by, bz = x, -z, y
                if is_streak:
                    ux, uy, uz = cvx, -cvz, cvy
                    ulen = math.sqrt(ux * ux + uy * uy + uz * uz)
                    if ulen > 1e-5:
                        ux, uy, uz = ux / ulen, uy / ulen, uz / ulen
                    else:
                        ux, uy, uz = 0.0, 0.0, 1.0
                    ref = (1.0, 0.0, 0.0) if abs(ux) < 0.9 else (0.0, 1.0, 0.0)
                    rx = ref[1] * uz - ref[2] * uy
                    ry = ref[2] * ux - ref[0] * uz
                    rz = ref[0] * uy - ref[1] * ux
                    rlen = math.sqrt(rx * rx + ry * ry + rz * rz) or 1.0
                    rx, ry, rz = rx / rlen, ry / rlen, rz / rlen
                    fx = uy * rz - uz * ry
                    fy = uz * rx - ux * rz
                    fz = ux * ry - uy * rx
                else:
                    rx, ry, rz = 1.0, 0.0, 0.0
                    fx, fy, fz = 0.0, 1.0, 0.0
                    ux, uy, uz = 0.0, 0.0, 1.0
                for ax_r in ((rx, ry, rz), (fx, fy, fz)):
                    bidx = len(verts)
                    verts.append((bx - ax_r[0] * hw - ux * hh, by - ax_r[1] * hw - uy * hh, bz - ax_r[2] * hw - uz * hh))
                    verts.append((bx + ax_r[0] * hw - ux * hh, by + ax_r[1] * hw - uy * hh, bz + ax_r[2] * hw - uz * hh))
                    verts.append((bx + ax_r[0] * hw + ux * hh, by + ax_r[1] * hw + uy * hh, bz + ax_r[2] * hw + uz * hh))
                    verts.append((bx - ax_r[0] * hw + ux * hh, by - ax_r[1] * hw + uy * hh, bz - ax_r[2] * hw + uz * hh))
                    faces.append((bidx, bidx + 1, bidx + 2, bidx + 3))
                    vcols.extend(((cr, cg, cb, ca),) * 4)
        mesh.clear_geometry()
        if verts:
            mesh.from_pydata(verts, [], faces)
            mesh.update()
            col_attr = mesh.color_attributes.get('Col') or mesh.color_attributes.new(name='Col', type='FLOAT_COLOR', domain='CORNER')
            for idx_c, rgba in enumerate(vcols):
                if idx_c < len(col_attr.data):
                    col_attr.data[idx_c].color = rgba

    for pp in particle_props:
        pp_id = str(pp.get('PropId', pp.get('prop_id', 'vfx')))
        pp_name = str(pp.get('Name', pp.get('name', 'Particles')))
        ps = pp.get('Settings') or pp.get('settings') or {}
        parent_obj = next((o for o in bpy.data.objects if pp_name.lower() in o.name.lower()), None)
        for snap_o in list(bpy.data.objects):
            if snap_o.type == 'MESH' and f'particlevfx_{pp_id}'.lower() in snap_o.name.lower():
                snap_o.hide_render = True
                snap_o.hide_viewport = True
        pmesh = bpy.data.meshes.new(f'MR_ParticlesMesh_{pp_id}')
        pobj = bpy.data.objects.new(f'MR_Particles_{pp_id}', pmesh)
        scene.collection.objects.link(pobj)
        if parent_obj is not None:
            pobj.parent = parent_obj
        else:
            tr = pp.get('Transform') or pp.get('transform') or {}
            pos_d = tr.get('position') or tr.get('Position') or {}
            pobj.location = (float(pos_d.get('x', pos_d.get('X', 0.0))), -float(pos_d.get('z', pos_d.get('Z', 0.0))), float(pos_d.get('y', pos_d.get('Y', 0.0))))
        pmat = _mr_build_particle_material(
            f'MR_ParticlesMat_{pp_id}',
            ps.get('emission_strength', ps.get('EmissionStrength', 1.0)),
            ps.get('opacity', ps.get('Opacity', 0.75)),
            bool(ps.get('additive_blend', ps.get('AdditiveBlend', False))))
        pmesh.materials.append(pmat)
        rt = {'obj': pobj, 'mesh': pmesh, 'settings': ps}
        mr_particle_runtimes.append(rt)
        _mr_update_particle_mesh(rt, float(sidecar.get('start_time_seconds', 0.0)))

    def _mr_on_frame_particles(scn, depsgraph=None):
        t_cur = float(sidecar.get('start_time_seconds', 0.0)) + ((scn.frame_current - base_frame) / max(1.0, float(fps)))
        for rt in mr_particle_runtimes:
            _mr_update_particle_mesh(rt, t_cur)

    bpy.app.handlers.frame_change_pre.append(_mr_on_frame_particles)
    bpy.app.handlers.render_pre.append(_mr_on_frame_particles)
""");
        sb.AppendLine();
        sb.AppendLine("# Apply Clay Mannequin material override cleanly if that Lookbook preset is active");
        sb.AppendLine("if active_preset == 'claymannequin':");
        sb.AppendLine("    clay_mat = bpy.data.materials.new('MR_ClayMannequin')");
        sb.AppendLine("    clay_mat.use_nodes = True");
        sb.AppendLine("    bsdf = next((n for n in clay_mat.node_tree.nodes if n.type == 'BSDF_PRINCIPLED'), None)");
        sb.AppendLine("    if bsdf is not None:");
        sb.AppendLine("        bsdf.inputs['Base Color'].default_value = (0.76, 0.74, 0.71, 1.0)");
        sb.AppendLine("        bsdf.inputs['Roughness'].default_value = 0.82");
        sb.AppendLine("    for obj in bpy.data.objects:");
        sb.AppendLine("        if obj.type == 'MESH' and obj.name != 'ReferenceFloor' and not obj.name.startswith('MR_Particles_'):");
        sb.AppendLine("            obj.data.materials.clear()");
        sb.AppendLine("            obj.data.materials.append(clay_mat)");
        sb.AppendLine();
        sb.AppendLine("# Color Management (AgX -> Filmic -> Standard fallback)");
        sb.AppendLine($"desired_vt = '{colorMgmt}'");
        sb.AppendLine("vt_order = [desired_vt, 'Filmic', 'Standard'] if desired_vt == 'AgX' else [desired_vt, 'Standard']");
        sb.AppendLine("chosen_vt = 'Standard'");
        sb.AppendLine("for vt in vt_order:");
        sb.AppendLine("    try:");
        sb.AppendLine("        scene.view_settings.view_transform = vt");
        sb.AppendLine("        chosen_vt = vt");
        sb.AppendLine("        break");
        sb.AppendLine("    except Exception:");
        sb.AppendLine("        continue");
        sb.AppendLine("scene.view_settings.exposure = max(-4.0, min(4.0, math.log2(lookbook_exposure)))");
        sb.AppendLine("post_fx_frames = sidecar.get('post_fx_frames', [])");
        sb.AppendLine("if post_fx_frames:");
        sb.AppendLine("    for pf in post_fx_frames:");
        sb.AppendLine("        pf_idx = int(pf.get('frame', 0)) + base_frame");
        sb.AppendLine("        pf_exp = max(0.05, float(pf.get('exposure', lookbook_exposure)))");
        sb.AppendLine("        scene.view_settings.exposure = max(-4.0, min(4.0, math.log2(pf_exp)))");
        sb.AppendLine("        scene.view_settings.keyframe_insert(data_path='exposure', frame=pf_idx)");
        sb.AppendLine("    max_bloom = max((float(pf.get('bloom_intensity', 0.0)) for pf in post_fx_frames), default=0.0)");
        sb.AppendLine("    max_vig = max((float(pf.get('vignette_intensity', 0.0)) for pf in post_fx_frames), default=0.0)");
        sb.AppendLine("    if max_bloom > 0.05 or max_vig > 0.01:");
        sb.AppendLine("        try:");
        sb.AppendLine("            scene.use_nodes = True");
        sb.AppendLine("            ct = scene.node_tree");
        sb.AppendLine("            c_rl = next((n for n in ct.nodes if n.type == 'R_LAYERS'), None) or ct.nodes.new('CompositorNodeRLayers')");
        sb.AppendLine("            c_out = next((n for n in ct.nodes if n.type == 'COMPOSITE'), None) or ct.nodes.new('CompositorNodeComposite')");
        sb.AppendLine("            cur_sock = c_rl.outputs['Image']");
        sb.AppendLine("            if max_bloom > 0.05:");
        sb.AppendLine("                c_glare = ct.nodes.new('CompositorNodeGlare')");
        sb.AppendLine("                c_glare.glare_type = 'FOG_GLOW'");
        sb.AppendLine("                c_glare.quality = 'HIGH'");
        sb.AppendLine("                c_glare.threshold = float(post_fx_frames[0].get('bloom_threshold', 0.95))");
        sb.AppendLine("                c_glare.mix = max(-1.0, min(1.0, (max_bloom * 0.45) - 0.65))");
        sb.AppendLine("                ct.links.new(cur_sock, c_glare.inputs['Image'])");
        sb.AppendLine("                cur_sock = c_glare.outputs['Image']");
        sb.AppendLine("            if max_vig > 0.01:");
        sb.AppendLine("                c_mask = ct.nodes.new('CompositorNodeEllipseMask')");
        sb.AppendLine("                c_mask.width = 0.82");
        sb.AppendLine("                c_mask.height = 0.82");
        sb.AppendLine("                c_blur = ct.nodes.new('CompositorNodeBlur')");
        sb.AppendLine("                c_blur.use_relative = True");
        sb.AppendLine("                c_blur.factor_x = 28.0");
        sb.AppendLine("                c_blur.factor_y = 28.0");
        sb.AppendLine("                c_mix = ct.nodes.new('CompositorNodeMixRGB')");
        sb.AppendLine("                c_mix.blend_type = 'MULTIPLY'");
        sb.AppendLine("                ct.links.new(c_mask.outputs['Mask'], c_blur.inputs['Image'])");
        sb.AppendLine("                ct.links.new(cur_sock, c_mix.inputs[1])");
        sb.AppendLine("                ct.links.new(c_blur.outputs['Image'], c_mix.inputs[2])");
        sb.AppendLine("                for pf in post_fx_frames:");
        sb.AppendLine("                    pf_idx = int(pf.get('frame', 0)) + base_frame");
        sb.AppendLine("                    c_mix.inputs['Fac'].default_value = max(0.0, min(1.0, float(pf.get('vignette_intensity', 0.0))))");
        sb.AppendLine("                    c_mix.inputs['Fac'].keyframe_insert(data_path='default_value', frame=pf_idx)");
        sb.AppendLine("                cur_sock = c_mix.outputs['Image']");
        sb.AppendLine("            ct.links.new(cur_sock, c_out.inputs['Image'])");
        sb.AppendLine("        except Exception as comp_ex:");
        sb.AppendLine("            print('Warning: Cycles Post-FX compositor setup skipped: ' + str(comp_ex), flush=True)");
        sb.AppendLine("if lookbook_contrast >= 1.15 or active_preset == 'highcontrastnoir':");
        sb.AppendLine("    for look_name in (f'{chosen_vt} - High Contrast', 'High Contrast', 'AgX - Medium High Contrast', 'None'):");
        sb.AppendLine("        try:");
        sb.AppendLine("            scene.view_settings.look = look_name");
        sb.AppendLine("            break");
        sb.AppendLine("        except Exception:");
        sb.AppendLine("            continue");
        sb.AppendLine();
        sb.AppendLine("# --- Configure Output Format (OpenEXR HDR or Lossless PNG) ---");
        if (isExr)
        {
            sb.AppendLine("scene.render.image_settings.file_format = 'OPEN_EXR'");
            sb.AppendLine("scene.render.image_settings.color_mode = 'RGBA' if scene.render.film_transparent else 'RGB'");
            sb.AppendLine("scene.render.image_settings.color_depth = '16'");
            sb.AppendLine("scene.render.image_settings.exr_codec = 'ZIP'");
        }
        else
        {
            sb.AppendLine("scene.render.image_settings.file_format = 'PNG'");
            sb.AppendLine("scene.render.image_settings.color_mode = 'RGBA' if scene.render.film_transparent else 'RGB'");
            sb.AppendLine("scene.render.image_settings.color_depth = '8'");
            // Zero-compression fast PNG write for temporary video-staging frames eliminates CPU zlib stalls between frames.
            sb.AppendLine(renderSettings.IsVideo
                ? "scene.render.image_settings.compression = 0"
                : "scene.render.image_settings.compression = 15");
        }
        sb.AppendLine("scene.render.use_file_extension = True");
        sb.AppendLine($"scene.render.filepath = os.path.join(output_dir, '{safePrefix}######')");
        sb.AppendLine();
        sb.AppendLine("# Optional packed .blend output for manual artist inspection/tweaking");
        sb.AppendLine("if save_blend_path:");
        sb.AppendLine("    os.makedirs(os.path.dirname(save_blend_path) or '.', exist_ok=True)");
        sb.AppendLine("    try:");
        sb.AppendLine("        bpy.ops.file.pack_all()");
        sb.AppendLine("    except Exception:");
        sb.AppendLine("        pass");
        sb.AppendLine("    bpy.ops.wm.save_as_mainfile(filepath=save_blend_path)");
        sb.AppendLine($"    print('{BlendSavedMarkerPrefix} ' + save_blend_path, flush=True)");
        sb.AppendLine();
        sb.AppendLine("# Emit deterministic per-frame progress markers for Modular Render UI & CLI");
        sb.AppendLine("completed_frames = 0");
        sb.AppendLine("def on_frame_rendered(scn, depsgraph=None):");
        sb.AppendLine("    global completed_frames");
        sb.AppendLine("    completed_frames += 1");
        sb.AppendLine($"    print(f'{FrameMarkerPrefix} {{completed_frames}}/{{frame_count}}', flush=True)");
        sb.AppendLine();
        sb.AppendLine("bpy.app.handlers.render_post.append(on_frame_rendered)");
        sb.AppendLine("bpy.ops.render.render(animation=True)");

        return sb.ToString();
    }

    /// <summary>
    /// Parses a single line of headless Blender Cycles stdout into a structured <see cref="CyclesProgressEvent"/>.
    /// Recognizes Modular Render's <c>[MR_CYCLES_FRAME]</c>/<c>[MR_CYCLES_DEVICE]</c> markers as well as
    /// Blender's native <c>Fra:X ... | Sample Y/Z</c> progress lines.
    /// </summary>
    public static bool TryParseProgressLine(
        string? line,
        int totalFrames,
        int totalSamples,
        ref int lastCompletedFrames,
        ref string? resolvedDevice,
        out CyclesProgressEvent progressEvent)
    {
        progressEvent = default;
        if (string.IsNullOrWhiteSpace(line))
            return false;

        var trimmed = line.Trim();
        var safeTotalFrames = Math.Max(1, totalFrames);
        var safeTotalSamples = Math.Max(1, totalSamples);

        if (trimmed.StartsWith(DeviceMarkerPrefix, StringComparison.Ordinal))
        {
            var dev = trimmed[DeviceMarkerPrefix.Length..].Trim();
            if (!string.IsNullOrEmpty(dev))
                resolvedDevice = dev;

            progressEvent = new CyclesProgressEvent(
                CompletedFrames: lastCompletedFrames,
                TotalFrames: safeTotalFrames,
                CurrentFrame: Math.Clamp(lastCompletedFrames + 1, 1, safeTotalFrames),
                CurrentSample: 0,
                TotalSamples: safeTotalSamples,
                ResolvedDevice: resolvedDevice,
                StageMessage: $"Cycles compute device: {resolvedDevice ?? "CPU"}");
            return true;
        }

        if (trimmed.StartsWith(FrameMarkerPrefix, StringComparison.Ordinal))
        {
            var payload = trimmed[FrameMarkerPrefix.Length..].Trim();
            var slash = payload.IndexOf('/');
            if (slash > 0 &&
                int.TryParse(payload[..slash], NumberStyles.Integer, CultureInfo.InvariantCulture, out var done) &&
                int.TryParse(payload[(slash + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var total))
            {
                lastCompletedFrames = Math.Max(lastCompletedFrames, Math.Clamp(done, 0, Math.Max(1, total)));
                progressEvent = new CyclesProgressEvent(
                    CompletedFrames: lastCompletedFrames,
                    TotalFrames: Math.Max(1, total),
                    CurrentFrame: Math.Clamp(lastCompletedFrames, 1, Math.Max(1, total)),
                    CurrentSample: safeTotalSamples,
                    TotalSamples: safeTotalSamples,
                    ResolvedDevice: resolvedDevice,
                    StageMessage: $"Rendered frame {lastCompletedFrames}/{Math.Max(1, total)}");
                return true;
            }
        }

        var sampleMatch = NativeCyclesSampleRegex().Match(trimmed);
        if (sampleMatch.Success &&
            int.TryParse(sampleMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var frameNum) &&
            int.TryParse(sampleMatch.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var curSample) &&
            int.TryParse(sampleMatch.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var maxSample))
        {
            var clampedFrame = Math.Clamp(frameNum, 1, safeTotalFrames);
            var clampedTotalSamples = Math.Max(1, maxSample);
            progressEvent = new CyclesProgressEvent(
                CompletedFrames: Math.Max(lastCompletedFrames, clampedFrame - 1),
                TotalFrames: safeTotalFrames,
                CurrentFrame: clampedFrame,
                CurrentSample: Math.Clamp(curSample, 0, clampedTotalSamples),
                TotalSamples: clampedTotalSamples,
                ResolvedDevice: resolvedDevice,
                StageMessage: $"Frame {clampedFrame}/{safeTotalFrames} · Sample {curSample}/{clampedTotalSamples}");
            return true;
        }

        var frameMatch = NativeCyclesFrameRegex().Match(trimmed);
        if (frameMatch.Success &&
            trimmed.Contains("Synchronizing", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(frameMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var syncFrame))
        {
            var clampedFrame = Math.Clamp(syncFrame, 1, safeTotalFrames);
            progressEvent = new CyclesProgressEvent(
                CompletedFrames: Math.Max(lastCompletedFrames, clampedFrame - 1),
                TotalFrames: safeTotalFrames,
                CurrentFrame: clampedFrame,
                CurrentSample: 0,
                TotalSamples: safeTotalSamples,
                ResolvedDevice: resolvedDevice,
                StageMessage: $"Synchronizing frame {clampedFrame}/{safeTotalFrames}...");
            return true;
        }

        return false;
    }

    /// <summary>
    /// Resolves the output directory and filename prefix (without frame digits or extension) used by Blender
    /// so <c>PNG</c>/<c>EXR</c> sequences match <see cref="RenderExportSettings.ResolveSequenceFramePath"/>.
    /// </summary>
    public static (string OutputDirectory, string FilenamePrefix) ResolveSequenceOutputDirectoryAndPrefix(
        RenderExportSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var firstFrame = settings.ResolveSequenceFramePath(1);
        var dir = Path.GetDirectoryName(firstFrame);
        if (string.IsNullOrEmpty(dir))
            dir = Environment.CurrentDirectory;

        var fileNameNoExt = Path.GetFileNameWithoutExtension(firstFrame);
        // ResolveSequenceFramePath ends with "_000001"; strip the 6 frame digits so Blender appends ######.
        var prefix = fileNameNoExt.EndsWith("000001", StringComparison.Ordinal)
            ? fileNameNoExt[..^6]
            : $"{fileNameNoExt}_";
        return (dir, prefix);
    }

    /// <summary>
    /// Executes headless Blender Cycles on a baked <c>.glb</c> scene + <c>*.mrscene.json</c> sidecar,
    /// streaming parsed progress events and supporting clean process-tree cancellation.
    /// </summary>
    public static async Task<BlenderCyclesRunResult> RenderFramesAsync(
        string inputGlbPath,
        string sidecarManifestPath,
        string outputFramesDirectory,
        string outputFilenamePrefix,
        int expectedFrameCount,
        RenderExportSettings renderSettings,
        CyclesRenderSettings cyclesSettings,
        Action<CyclesProgressEvent>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputGlbPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(sidecarManifestPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputFramesDirectory);
        ArgumentNullException.ThrowIfNull(renderSettings);
        ArgumentNullException.ThrowIfNull(cyclesSettings);

        var blenderPath = BlenderCliExporter.DiscoverBlenderPath(cyclesSettings.BlenderExecutablePath);
        if (string.IsNullOrWhiteSpace(blenderPath))
        {
            return new BlenderCyclesRunResult
            {
                Succeeded = false,
                Cancelled = false,
                FramesRendered = 0,
                ErrorMessage = "Blender executable was not found. Install Blender 3.6+ and configure Blender Path in Settings (or set MODULAR_RENDER_BLENDER)."
            };
        }

        if (!File.Exists(inputGlbPath))
        {
            return new BlenderCyclesRunResult
            {
                Succeeded = false,
                Cancelled = false,
                FramesRendered = 0,
                BlenderPath = blenderPath,
                ErrorMessage = $"Baked GLB scene not found: {inputGlbPath}"
            };
        }

        if (!File.Exists(sidecarManifestPath))
        {
            return new BlenderCyclesRunResult
            {
                Succeeded = false,
                Cancelled = false,
                FramesRendered = 0,
                BlenderPath = blenderPath,
                ErrorMessage = $"Scene sidecar manifest not found: {sidecarManifestPath}"
            };
        }

        Directory.CreateDirectory(outputFramesDirectory);
        var scriptPath = Path.Combine(Path.GetTempPath(), $"mr_cycles_render_{Guid.NewGuid():N}.py");
        var completedFrames = 0;
        string? resolvedDevice = null;
        string? savedBlendPath = null;
        var stdoutBuffer = new StringBuilder();
        var stderrBuffer = new StringBuilder();

        try
        {
            var scriptSource = BuildRenderScript(renderSettings, cyclesSettings, outputFilenamePrefix);
            await File.WriteAllTextAsync(scriptPath, scriptSource, cancellationToken);

            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = blenderPath,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };
            proc.StartInfo.ArgumentList.Add("--background");
            proc.StartInfo.ArgumentList.Add("--factory-startup");
            proc.StartInfo.ArgumentList.Add("--python-exit-code");
            proc.StartInfo.ArgumentList.Add("1");
            proc.StartInfo.ArgumentList.Add("--python");
            proc.StartInfo.ArgumentList.Add(scriptPath);
            proc.StartInfo.ArgumentList.Add("--");
            proc.StartInfo.ArgumentList.Add(Path.GetFullPath(inputGlbPath));
            proc.StartInfo.ArgumentList.Add(Path.GetFullPath(sidecarManifestPath));
            proc.StartInfo.ArgumentList.Add(Path.GetFullPath(outputFramesDirectory));
            if (!string.IsNullOrWhiteSpace(cyclesSettings.SaveBlendFilePath))
                proc.StartInfo.ArgumentList.Add(Path.GetFullPath(cyclesSettings.SaveBlendFilePath.Trim()));

            if (!proc.Start())
            {
                return new BlenderCyclesRunResult
                {
                    Succeeded = false,
                    Cancelled = false,
                    FramesRendered = 0,
                    BlenderPath = blenderPath,
                    ErrorMessage = "Failed to start headless Blender Cycles process."
                };
            }

            using var cancelReg = cancellationToken.Register(() =>
            {
                try
                {
                    if (!proc.HasExited)
                        proc.Kill(entireProcessTree: true);
                }
                catch (Exception)
                {
                    // Process already exited.
                }
            });

            var stdoutTask = Task.Run(async () =>
            {
                string? line;
                while ((line = await proc.StandardOutput.ReadLineAsync(CancellationToken.None)) is not null)
                {
                    lock (stdoutBuffer)
                    {
                        if (stdoutBuffer.Length < 65536)
                            stdoutBuffer.AppendLine(line);
                    }

                    if (line.TrimStart().StartsWith(BlendSavedMarkerPrefix, StringComparison.Ordinal))
                    {
                        savedBlendPath = line.TrimStart()[BlendSavedMarkerPrefix.Length..].Trim();
                        continue;
                    }

                    if (TryParseProgressLine(
                            line,
                            expectedFrameCount,
                            cyclesSettings.Samples,
                            ref completedFrames,
                            ref resolvedDevice,
                            out var progressEvent))
                    {
                        onProgress?.Invoke(progressEvent);
                    }
                }
            }, CancellationToken.None);

            var stderrTask = Task.Run(async () =>
            {
                string? line;
                while ((line = await proc.StandardError.ReadLineAsync(CancellationToken.None)) is not null)
                {
                    lock (stderrBuffer)
                    {
                        if (stderrBuffer.Length < 32768)
                            stderrBuffer.AppendLine(line);
                    }
                }
            }, CancellationToken.None);

            await proc.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(stdoutTask, stderrTask);

            if (cancellationToken.IsCancellationRequested)
            {
                return new BlenderCyclesRunResult
                {
                    Succeeded = false,
                    Cancelled = true,
                    FramesRendered = completedFrames,
                    BlenderPath = blenderPath,
                    ResolvedDevice = resolvedDevice,
                    SavedBlendPath = savedBlendPath,
                    ErrorMessage = "Cycles render cancelled by user."
                };
            }

            if (proc.ExitCode != 0)
            {
                var errText = stderrBuffer.ToString().Trim();
                if (string.IsNullOrWhiteSpace(errText))
                    errText = stdoutBuffer.ToString().Trim();
                if (errText.Length > 700)
                    errText = errText[^700..];

                return new BlenderCyclesRunResult
                {
                    Succeeded = false,
                    Cancelled = false,
                    FramesRendered = completedFrames,
                    BlenderPath = blenderPath,
                    ResolvedDevice = resolvedDevice,
                    SavedBlendPath = savedBlendPath,
                    ErrorMessage = $"Blender Cycles exited with code {proc.ExitCode}. {errText}",
                    StandardOutput = stdoutBuffer.ToString()
                };
            }

            return new BlenderCyclesRunResult
            {
                Succeeded = true,
                Cancelled = false,
                FramesRendered = Math.Max(completedFrames, expectedFrameCount),
                BlenderPath = blenderPath,
                ResolvedDevice = resolvedDevice ?? "CPU",
                SavedBlendPath = savedBlendPath,
                StandardOutput = stdoutBuffer.ToString()
            };
        }
        catch (OperationCanceledException)
        {
            return new BlenderCyclesRunResult
            {
                Succeeded = false,
                Cancelled = true,
                FramesRendered = completedFrames,
                BlenderPath = blenderPath,
                ResolvedDevice = resolvedDevice,
                SavedBlendPath = savedBlendPath,
                ErrorMessage = "Cycles render cancelled by user."
            };
        }
        catch (Exception ex)
        {
            return new BlenderCyclesRunResult
            {
                Succeeded = false,
                Cancelled = false,
                FramesRendered = completedFrames,
                BlenderPath = blenderPath,
                ResolvedDevice = resolvedDevice,
                SavedBlendPath = savedBlendPath,
                ErrorMessage = ex.Message
            };
        }
        finally
        {
            try
            {
                if (!cyclesSettings.KeepIntermediateFiles && File.Exists(scriptPath))
                    File.Delete(scriptPath);
            }
            catch (Exception)
            {
                // Ignore temp cleanup failures.
            }
        }
    }

    private static string EscapePythonString(string raw)
    {
        return raw
            .Replace("\0", string.Empty, StringComparison.Ordinal)
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("'", "\\'", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);
    }
}
