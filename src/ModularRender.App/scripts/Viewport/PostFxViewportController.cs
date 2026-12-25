using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using ModularRender.Core.Timeline;

namespace ModularRender.App.Viewport;

/// <summary>
/// GPU post-processing viewport controller applying standard <c>.cube</c> / built-in film 3D LUT
/// color grading (trilinear horizontal-slice texture sampling) and smooth cinema vignette across
/// both the live 3D viewport and offscreen deterministic export viewports.
/// </summary>
public sealed class PostFxViewportController : IDisposable
{
    private const string PostFxShaderCode = """
        shader_type canvas_item;
        render_mode unshaded;

        uniform sampler2D screen_tex : hint_screen_texture, repeat_disable, filter_linear;
        uniform sampler2D lut_tex : repeat_disable, filter_linear;
        uniform float u_lut_enabled = 0.0;
        uniform float u_lut_size = 17.0;
        uniform float u_lut_intensity = 0.0;
        uniform vec3 u_domain_min = vec3(0.0);
        uniform vec3 u_domain_max = vec3(1.0);
        uniform float u_vignette_intensity = 0.0;
        uniform float u_vignette_softness = 0.48;
        uniform vec3 u_vignette_color = vec3(0.02, 0.02, 0.04);

        vec3 sample_lut_3d(vec3 rgb, float size) {
            vec3 denom = max(u_domain_max - u_domain_min, vec3(0.0001));
            vec3 c = clamp((rgb - u_domain_min) / denom, vec3(0.0), vec3(1.0));
            float max_idx = size - 1.0;
            float b_scaled = c.b * max_idx;
            float b0 = floor(b_scaled);
            float b1 = min(b0 + 1.0, max_idx);
            float b_frac = b_scaled - b0;

            float width = size * size;
            float u_r = (0.5 + c.r * max_idx) / width;
            float v_g = (0.5 + c.g * max_idx) / size;

            vec2 uv0 = vec2(u_r + (b0 / size), v_g);
            vec2 uv1 = vec2(u_r + (b1 / size), v_g);
            vec3 s0 = texture(lut_tex, uv0).rgb;
            vec3 s1 = texture(lut_tex, uv1).rgb;
            return mix(s0, s1, b_frac);
        }

        void fragment() {
            vec4 src = texture(screen_tex, SCREEN_UV);
            vec3 col = src.rgb;

            if (u_lut_enabled > 0.5 && u_lut_intensity > 0.0005) {
                vec3 graded = sample_lut_3d(col, u_lut_size);
                col = mix(col, graded, clamp(u_lut_intensity, 0.0, 1.0));
            }

            if (u_vignette_intensity > 0.0005) {
                vec2 centered = (SCREEN_UV - vec2(0.5)) * vec2(2.0);
                float dist = length(centered);
                float soft = clamp(u_vignette_softness, 0.05, 1.0);
                float edge0 = max(0.0, 1.38 - (soft * 1.15));
                float edge1 = max(edge0 + 0.05, 1.48);
                float vig = smoothstep(edge0, edge1, dist) * clamp(u_vignette_intensity, 0.0, 1.0);
                col = mix(col, u_vignette_color, vig);
            }

            COLOR = vec4(col, src.a);
        }
        """;

    private sealed record CachedLutEntry(
        ImageTexture Texture,
        int CubeSize,
        SceneVec3 DomainMin,
        SceneVec3 DomainMax,
        string Summary);

    private readonly SubViewport _subViewport;
    private readonly CanvasLayer _layer;
    private readonly ColorRect _rect;
    private readonly ShaderMaterial _material;
    private readonly bool _isHeadless;
    private readonly Dictionary<BuiltInLutPresetId, CachedLutEntry> _builtInCache = [];

    private string? _cachedFilePath;
    private DateTime _cachedFileWriteUtc;
    private CachedLutEntry? _cachedFileEntry;
    private string? _lastError;
    private bool _isPassActive;

    public PostFxViewportController(SubViewport subViewport)
    {
        _subViewport = subViewport ?? throw new ArgumentNullException(nameof(subViewport));
        _isHeadless = string.Equals(DisplayServer.GetName(), "headless", StringComparison.OrdinalIgnoreCase);

        _layer = new CanvasLayer
        {
            Name = "PostFxColorGradingLayer",
            Layer = 9
        };
        _subViewport.AddChild(_layer);

        var shader = new Shader { Code = PostFxShaderCode };
        _material = new ShaderMaterial { Shader = shader };

        _rect = new ColorRect
        {
            Name = "PostFxColorGradingRect",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Color = Colors.White,
            Material = _material,
            Visible = false
        };
        _rect.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _layer.AddChild(_rect);
    }

    public event Action<string>? LutLoadWarning;

    public string? ActiveLutSummary { get; private set; }
    public string? ActiveLutError => _lastError;

    public void Apply(EvaluatedEnvironmentState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        CachedLutEntry? activeLut = null;
        _lastError = null;
        ActiveLutSummary = null;

        if (state.LutPreset == BuiltInLutPresetId.CustomCubeFile)
        {
            if (!string.IsNullOrWhiteSpace(state.LutFilePath))
                activeLut = TryLoadCustomLut(state.LutFilePath);
        }
        else if (state.LutPreset != BuiltInLutPresetId.None)
        {
            activeLut = GetOrBuildBuiltInLut(state.LutPreset);
        }

        if (activeLut is not null)
            ActiveLutSummary = activeLut.Summary;

        var lutActive = activeLut is not null && state.LutIntensity > 0.0005f;
        var vigActive = state.VignetteIntensity > 0.0005f;
        _isPassActive = !_isHeadless && (lutActive || vigActive);

        _rect.Visible = _isPassActive;
        if (!_isPassActive)
            return;

        _material.SetShaderParameter("u_lut_enabled", lutActive ? 1.0f : 0.0f);
        _material.SetShaderParameter("u_lut_intensity", lutActive ? Math.Clamp(state.LutIntensity, 0f, 1f) : 0.0f);
        if (lutActive && activeLut is not null)
        {
            _material.SetShaderParameter("lut_tex", activeLut.Texture);
            _material.SetShaderParameter("u_lut_size", (float)activeLut.CubeSize);
            _material.SetShaderParameter("u_domain_min", new Vector3(activeLut.DomainMin.X, activeLut.DomainMin.Y, activeLut.DomainMin.Z));
            _material.SetShaderParameter("u_domain_max", new Vector3(activeLut.DomainMax.X, activeLut.DomainMax.Y, activeLut.DomainMax.Z));
        }

        _material.SetShaderParameter("u_vignette_intensity", Math.Clamp(state.VignetteIntensity, 0f, 1f));
        _material.SetShaderParameter("u_vignette_softness", Math.Clamp(state.VignetteSoftness, 0.05f, 1f));
        _material.SetShaderParameter("u_vignette_color", new Vector3(
            state.VignetteColor.R,
            state.VignetteColor.G,
            state.VignetteColor.B));
    }

    public void SyncToExternalViewport(SubViewport targetViewport)
    {
        ArgumentNullException.ThrowIfNull(targetViewport);

        const string exportLayerName = "ExportPostFxColorGradingLayer";
        var existingLayer = targetViewport.GetNodeOrNull<CanvasLayer>(exportLayerName);
        if (!_isPassActive)
        {
            if (existingLayer is not null)
            {
                targetViewport.RemoveChild(existingLayer);
                existingLayer.QueueFree();
            }

            return;
        }

        if (existingLayer is null)
        {
            existingLayer = new CanvasLayer { Name = exportLayerName, Layer = 9 };
            targetViewport.AddChild(existingLayer);

            var rect = new ColorRect
            {
                Name = "ExportPostFxRect",
                MouseFilter = Control.MouseFilterEnum.Ignore,
                Color = Colors.White,
                Material = _material
            };
            rect.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            existingLayer.AddChild(rect);
        }
    }

    private CachedLutEntry? GetOrBuildBuiltInLut(BuiltInLutPresetId preset)
    {
        if (_builtInCache.TryGetValue(preset, out var cached))
            return cached;

        var doc = BuiltInLutCatalog.TryGetBuiltInLut(preset);
        if (doc is null)
            return null;

        var entry = BakeToCachedEntry(doc);
        _builtInCache[preset] = entry;
        return entry;
    }

    private CachedLutEntry? TryLoadCustomLut(string filePath)
    {
        var fullPath = filePath.Trim();
        try
        {
            fullPath = Path.GetFullPath(fullPath);
        }
        catch (Exception)
        {
            // Keep original string for warning reporting.
        }

        if (!File.Exists(fullPath))
        {
            var err = $"LUT file not found: '{Path.GetFileName(fullPath)}'";
            if (!string.Equals(_lastError, err, StringComparison.Ordinal))
                LutLoadWarning?.Invoke(err);
            _lastError = err;
            return null;
        }

        var writeUtc = File.GetLastWriteTimeUtc(fullPath);
        if (_cachedFileEntry is not null &&
            string.Equals(_cachedFilePath, fullPath, StringComparison.OrdinalIgnoreCase) &&
            _cachedFileWriteUtc == writeUtc)
        {
            return _cachedFileEntry;
        }

        if (!CubeLutParser.TryParseFile(fullPath, out var doc, out var parseErr) || doc is null)
        {
            var err = $"Failed to parse .cube LUT '{Path.GetFileName(fullPath)}': {parseErr}";
            LutLoadWarning?.Invoke(err);
            _lastError = err;
            return null;
        }

        _cachedFilePath = fullPath;
        _cachedFileWriteUtc = writeUtc;
        _cachedFileEntry = BakeToCachedEntry(doc);
        return _cachedFileEntry;
    }

    private static CachedLutEntry BakeToCachedEntry(CubeLutDocument doc)
    {
        var rgba = doc.BakeToHorizontalStripRgba8(out var width, out var height, out var cubeSize);
        using var image = Image.CreateFromData(width, height, useMipmaps: false, Image.Format.Rgba8, rgba);
        var tex = ImageTexture.CreateFromImage(image);
        return new CachedLutEntry(tex, cubeSize, doc.DomainMin, doc.DomainMax, doc.FormatSummary);
    }

    public void Dispose()
    {
        if (GodotObject.IsInstanceValid(_rect))
            _rect.Material = null;

        foreach (var entry in _builtInCache.Values)
            entry.Texture.Dispose();
        _builtInCache.Clear();

        _cachedFileEntry?.Texture.Dispose();
        _cachedFileEntry = null;

        _material.Shader = null;
        _material.Dispose();
    }
}
