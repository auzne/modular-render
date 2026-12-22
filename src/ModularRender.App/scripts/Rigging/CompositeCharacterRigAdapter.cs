using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.Core.Abstractions;

namespace ModularRender.App.Rigging;

/// <summary>
/// Composite <see cref="IGodotCharacterRigAdapter"/> routing character loading and inspection across
/// multiple format-specific adapters (glTF 2.0 / VRM + native MMD <c>.pmx</c>/<c>.pmd</c>).
/// </summary>
public sealed class CompositeCharacterRigAdapter : IGodotCharacterRigAdapter
{
    private readonly IReadOnlyList<IGodotCharacterRigAdapter> _adapters;
    private readonly IGodotCharacterRigAdapter _clipAdapter;

    public CompositeCharacterRigAdapter(
        IGodotCharacterRigAdapter clipAdapter,
        params IGodotCharacterRigAdapter[] adapters)
    {
        _clipAdapter = clipAdapter ?? throw new ArgumentNullException(nameof(clipAdapter));
        ArgumentNullException.ThrowIfNull(adapters);

        var list = new List<IGodotCharacterRigAdapter> { clipAdapter };
        foreach (var adapter in adapters)
        {
            if (adapter is not null && !list.Contains(adapter))
                list.Add(adapter);
        }

        _adapters = list;
        SupportedExtensions = _adapters
            .SelectMany(a => a.SupportedExtensions)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public string FormatName => "glTF 2.0 / VRM / FBX / MMD (.pmx/.pmd) / COLLADA (.dae)";

    public IReadOnlyList<string> SupportedExtensions { get; }

    public bool CanLoad(string filePath) => ResolveAdapter(filePath) is not null;

    public RigBoneMapping InspectRig(string filePath)
        => InspectRig(filePath, boneMappingOverrides: null);

    public RigBoneMapping InspectRig(
        string filePath,
        IReadOnlyDictionary<HumanoidBone, string>? boneMappingOverrides)
    {
        var adapter = ResolveAdapter(filePath)
            ?? throw new NotSupportedException($"Unsupported character rig format for '{filePath}'.");
        return adapter.InspectRig(filePath, boneMappingOverrides);
    }

    public LoadedCharacterRig LoadCharacter(string filePath)
        => LoadCharacter(filePath, boneMappingOverrides: null);

    public LoadedCharacterRig LoadCharacter(
        string filePath,
        IReadOnlyDictionary<HumanoidBone, string>? boneMappingOverrides)
    {
        var adapter = ResolveAdapter(filePath)
            ?? throw new NotSupportedException($"Unsupported character rig format for '{filePath}'.");
        return adapter.LoadCharacter(filePath, boneMappingOverrides);
    }

    public Animation? LoadAndRetargetClip(
        string clipFilePath,
        string clipName,
        LoadedCharacterRig targetRig,
        bool mirror = false)
    {
        return _clipAdapter.LoadAndRetargetClip(clipFilePath, clipName, targetRig, mirror);
    }

    private IGodotCharacterRigAdapter? ResolveAdapter(string filePath)
    {
        for (var i = 0; i < _adapters.Count; i++)
        {
            if (_adapters[i].CanLoad(filePath))
                return _adapters[i];
        }

        return null;
    }
}
