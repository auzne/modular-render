using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularRender.Core.Animations;
using ModularRender.Core.Compiler;
using ModularRender.Core.Packs;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Packaging;

public enum ProjectHealthSeverity
{
    Info = 0,
    Warning = 1,
    Error = 2
}

/// <summary>
/// Actionable one-click quick-fix kind surfaced on issue cards inside <c>ProjectDoctorDialog</c>.
/// </summary>
public enum ProjectHealthQuickFixKind
{
    None = 0,
    RelinkFile = 1,
    InstallMissingPack = 2
}

public sealed record ProjectHealthIssue
{
    public required ProjectHealthSeverity Severity { get; init; }
    public required string Code { get; init; }
    public required string Category { get; init; }
    public required string Message { get; init; }
    public string? TargetPathOrId { get; init; }
    public string? SuggestedFix { get; init; }
    public ProjectHealthQuickFixKind QuickFixKind { get; init; } = ProjectHealthQuickFixKind.None;
    public string? QuickFixTargetId { get; init; }
}

public sealed record ProjectHealthReport
{
    public required string ProjectId { get; init; }
    public required string ProjectName { get; init; }
    public required float TotalDurationSeconds { get; init; }
    public required int TotalTrackedFiles { get; init; }
    public required int MissingFileCount { get; init; }
    public required IReadOnlyList<string> MissingPackIds { get; init; }
    public required IReadOnlyList<ProjectHealthIssue> Issues { get; init; }

    public int ErrorCount => Issues.Count(i => i.Severity == ProjectHealthSeverity.Error);
    public int WarningCount => Issues.Count(i => i.Severity == ProjectHealthSeverity.Warning);
    public bool IsHealthy => ErrorCount == 0 && MissingFileCount == 0 && MissingPackIds.Count == 0;
}

/// <summary>
/// Deterministic "Project Doctor" analyzer inspecting a <see cref="SceneProject"/> for missing packs,
/// broken asset/shader/audio/LUT/skybox paths, timeline/graph compilation errors, and scene authoring issues.
/// </summary>
public static class ProjectHealthChecker
{
    public static ProjectHealthReport Inspect(
        SceneProject project,
        AnimationLibrary library,
        MultiPackAssetResolver assetResolver,
        string? projectPath = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(assetResolver);

        var issues = new List<ProjectHealthIssue>();
        var missingPacks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Check referenced packs against installed AnimationLibrary (character tracks, sceneries, and graph nodes).
        foreach (var charTrack in project.CharacterTracks)
        {
            if (!string.IsNullOrWhiteSpace(charTrack.PackId) && !library.Packs.ContainsKey(charTrack.PackId))
            {
                if (missingPacks.Add(charTrack.PackId))
                {
                    issues.Add(new ProjectHealthIssue
                    {
                        Severity = ProjectHealthSeverity.Error,
                        Code = "MISSING_PACK",
                        Category = "Packs",
                        Message = $"Character track '{charTrack.DisplayName}' references uninstalled pack '{charTrack.PackId}'.",
                        TargetPathOrId = charTrack.PackId,
                        SuggestedFix = $"Install pack '{charTrack.PackId}' from the Community Marketplace or import its .mrpack file.",
                        QuickFixKind = ProjectHealthQuickFixKind.InstallMissingPack,
                        QuickFixTargetId = charTrack.PackId
                    });
                }
            }
        }

        foreach (var scenery in project.Sceneries)
        {
            if (!string.IsNullOrWhiteSpace(scenery.PackId) && !library.Packs.ContainsKey(scenery.PackId))
            {
                if (missingPacks.Add(scenery.PackId))
                {
                    issues.Add(new ProjectHealthIssue
                    {
                        Severity = ProjectHealthSeverity.Error,
                        Code = "MISSING_PACK",
                        Category = "Packs",
                        Message = $"Scenery '{scenery.DisplayName}' references uninstalled pack '{scenery.PackId}'.",
                        TargetPathOrId = scenery.PackId,
                        SuggestedFix = $"Install pack '{scenery.PackId}' from the Community Marketplace or import its .mrpack file.",
                        QuickFixKind = ProjectHealthQuickFixKind.InstallMissingPack,
                        QuickFixTargetId = scenery.PackId
                    });
                }
            }
        }

        foreach (var graph in project.CharacterGraphs.Values)
        {
            foreach (var node in graph.Nodes.Values)
            {
                var slash = node.AnimationId.IndexOf('/');
                if (slash <= 0)
                    continue;
                var packId = node.AnimationId[..slash];
                if (string.IsNullOrWhiteSpace(packId) ||
                    string.Equals(packId, "user_motions", StringComparison.OrdinalIgnoreCase) ||
                    library.Packs.ContainsKey(packId))
                {
                    continue;
                }

                if (missingPacks.Add(packId))
                {
                    issues.Add(new ProjectHealthIssue
                    {
                        Severity = ProjectHealthSeverity.Error,
                        Code = "MISSING_PACK",
                        Category = "Packs",
                        Message = $"Animation node '{node.Label}' references uninstalled pack '{packId}'.",
                        TargetPathOrId = packId,
                        SuggestedFix = $"Install pack '{packId}' from the Community Marketplace or import its .mrpack file.",
                        QuickFixKind = ProjectHealthQuickFixKind.InstallMissingPack,
                        QuickFixTargetId = packId
                    });
                }
            }
        }

        // 2. Collect full file inventory and flag missing files / broken references.
        var inventory = ProjectFileInventory.Collect(project, library, assetResolver, projectPath);
        foreach (var entry in inventory.Entries)
        {
            if (!entry.Exists)
            {
                var isUninstalledPack = !string.IsNullOrWhiteSpace(entry.PackId) && !library.Packs.ContainsKey(entry.PackId);
                if (entry.Category == ProjectFileCategory.Packs && !string.IsNullOrWhiteSpace(entry.PackId))
                    missingPacks.Add(entry.PackId);

                issues.Add(new ProjectHealthIssue
                {
                    Severity = ProjectHealthSeverity.Error,
                    Code = "MISSING_ASSET",
                    Category = entry.Category.ToString(),
                    Message = $"Missing {entry.Category} file '{entry.Label}' at '{entry.AbsolutePath}'.",
                    TargetPathOrId = entry.AbsolutePath,
                    SuggestedFix = !string.IsNullOrWhiteSpace(entry.PackId)
                        ? $"Install or enable pack '{entry.PackId}' from the Community Marketplace."
                        : "Relink the missing file or re-import the asset.",
                    QuickFixKind = isUninstalledPack
                        ? ProjectHealthQuickFixKind.InstallMissingPack
                        : (entry.Category != ProjectFileCategory.Packs ? ProjectHealthQuickFixKind.RelinkFile : ProjectHealthQuickFixKind.None),
                    QuickFixTargetId = isUninstalledPack
                        ? entry.PackId
                        : (entry.Category != ProjectFileCategory.Packs ? entry.AbsolutePath : null)
                });
            }

            foreach (var rel in entry.RelatedFiles)
            {
                if (!rel.Exists)
                {
                    issues.Add(new ProjectHealthIssue
                    {
                        Severity = ProjectHealthSeverity.Warning,
                        Code = "MISSING_RELATED_FILE",
                        Category = entry.Category.ToString(),
                        Message = $"Asset '{entry.Label}' is missing related file '{rel.Label}' ({rel.AbsolutePath}).",
                        TargetPathOrId = rel.AbsolutePath,
                        SuggestedFix = "Restore the missing sibling texture or cache file next to the parent asset."
                    });
                }
            }
        }

        // 3. Check custom skybox HDRI and color-grading LUT paths if specified.
        var skyboxPath = project.EnvironmentTrack?.CustomSkyboxPath;
        if (!string.IsNullOrWhiteSpace(skyboxPath) && !File.Exists(skyboxPath))
        {
            issues.Add(new ProjectHealthIssue
            {
                Severity = ProjectHealthSeverity.Warning,
                Code = "MISSING_SKYBOX",
                Category = "Environment",
                Message = $"Custom skybox file not found: '{skyboxPath}'.",
                TargetPathOrId = skyboxPath,
                SuggestedFix = "Select an existing .hdr/.exr skybox or switch back to the procedural sky.",
                QuickFixKind = ProjectHealthQuickFixKind.RelinkFile,
                QuickFixTargetId = skyboxPath
            });
        }

        var lutPath = project.EnvironmentTrack?.PostFx?.LutFilePath;
        if (!string.IsNullOrWhiteSpace(lutPath) && !File.Exists(lutPath))
        {
            issues.Add(new ProjectHealthIssue
            {
                Severity = ProjectHealthSeverity.Warning,
                Code = "MISSING_LUT",
                Category = "Environment",
                Message = $"Custom color-grading LUT file not found: '{lutPath}'.",
                TargetPathOrId = lutPath,
                SuggestedFix = "Relink the .cube LUT file or switch to a built-in LUT.",
                QuickFixKind = ProjectHealthQuickFixKind.RelinkFile,
                QuickFixTargetId = lutPath
            });
        }

        // 4. Compile timeline & graph to surface animation/transition diagnostics.
        var compiled = TimelineCompiler.Compile(project, library);
        foreach (var diag in compiled.Diagnostics)
        {
            var sev = diag.Severity switch
            {
                DiagnosticSeverity.Error => ProjectHealthSeverity.Error,
                DiagnosticSeverity.Warning => ProjectHealthSeverity.Warning,
                _ => ProjectHealthSeverity.Info
            };

            issues.Add(new ProjectHealthIssue
            {
                Severity = sev,
                Code = "COMPILE_DIAGNOSTIC",
                Category = "Timeline",
                Message = diag.Message,
                TargetPathOrId = diag.NodeId ?? diag.LinkId,
                SuggestedFix = sev == ProjectHealthSeverity.Error
                    ? "Inspect the referenced animation node or install its animation pack."
                    : null
            });
        }

        // 5. High-level scene authoring advisories.
        if (project.CharacterTracks.Count == 0 && project.Props.Count == 0 && project.Sceneries.Count == 0)
        {
            issues.Add(new ProjectHealthIssue
            {
                Severity = ProjectHealthSeverity.Info,
                Code = "EMPTY_SCENE",
                Category = "Scene",
                Message = "Scene has no characters, props, or scenery.",
                SuggestedFix = "Add a character track, prop, or scenery from the Asset Browser or Community Marketplace."
            });
        }

        if (compiled.TotalDuration <= 0.001f)
        {
            issues.Add(new ProjectHealthIssue
            {
                Severity = ProjectHealthSeverity.Warning,
                Code = "ZERO_DURATION",
                Category = "Timeline",
                Message = "Compiled timeline duration is 0 seconds; video export will produce no frames.",
                SuggestedFix = "Add at least one animation node or timed shot to the timeline."
            });
        }

        return new ProjectHealthReport
        {
            ProjectId = project.ProjectId,
            ProjectName = project.Name,
            TotalDurationSeconds = compiled.TotalDuration,
            TotalTrackedFiles = inventory.TotalCount,
            MissingFileCount = inventory.MissingCount,
            MissingPackIds = missingPacks.OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToArray(),
            Issues = issues
        };
    }
}
