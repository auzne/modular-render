using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularRender.Core.Settings;

namespace ModularRender.App.UI;

/// <summary>
/// Shared Godot <see cref="Control.ThemeTypeVariation"/> names registered by <see cref="WorkspaceThemeManager"/>.
/// Controls using these variations re-skin automatically whenever the root theme changes.
/// </summary>
public static class WorkspaceThemeVariations
{
    public const string SecondaryLabel = "SecondaryLabel";
    public const string MutedLabel = "MutedLabel";
    public const string AccentLabel = "AccentLabel";
    public const string SectionHeaderLabel = "SectionHeaderLabel";
    public const string WarningLabel = "WarningLabel";
    public const string ErrorLabel = "ErrorLabel";
    public const string SuccessLabel = "SuccessLabel";
    public const string InfoLabel = "InfoLabel";
    public const string ToolbarButton = "ToolbarButton";
    public const string AccentButton = "AccentButton";
    public const string WindowControlButton = "WindowControlButton";
    public const string WindowCloseButton = "WindowCloseButton";
    public const string CardPanel = "CardPanel";
    public const string HeaderPanel = "HeaderPanel";
    public const string TopBarPanel = "TopBarPanel";
    public const string TransportPanel = "TransportPanel";
    public const string WarningBannerPanel = "WarningBannerPanel";
}

/// <summary>
/// Semantic color palette describing a Modular Render UI theme (IntelliJ New UI / Blender inspired).
/// Every panel, dock, overlay, and custom-drawn canvas consumes tokens from this palette so themes
/// switch cleanly and consistently.
/// </summary>
public sealed record WorkspaceThemePalette
{
    public required string Id { get; init; }
    public required string DisplayNameKey { get; init; }
    public required string DefaultDisplayName { get; init; }
    public string Author { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string BaseThemeId { get; init; } = BuiltInWorkspaceThemes.DarkId;
    public bool IsBuiltIn { get; init; }
    public bool IsLight { get; init; }
    public bool IsHighContrast { get; init; }
    public string? SourceFilePath { get; init; }

    // Surface elevation ladder (BackgroundBase -> SurfaceRail -> SurfacePanel -> SurfaceElevated)
    public required Color BackgroundBase { get; init; }
    public required Color SurfaceRail { get; init; }
    public required Color SurfacePanel { get; init; }
    public required Color SurfaceElevated { get; init; }
    public required Color SurfaceHeader { get; init; }
    public required Color SurfaceInput { get; init; }
    public required Color SurfaceOverlayBackdrop { get; init; }
    public required Color ShadowColor { get; init; }

    // Controls & hover pills
    public required Color ButtonNormal { get; init; }
    public required Color ButtonHover { get; init; }
    public required Color ButtonPressed { get; init; }
    public required Color ButtonDisabled { get; init; }
    public required Color HoverPill { get; init; }
    public required Color PressedPill { get; init; }

    // Hairlines, dividers & focus rings
    public required Color BorderSubtle { get; init; }
    public required Color BorderStrong { get; init; }
    public required Color BorderAccent { get; init; }
    public required Color DividerSubtle { get; init; }

    // Typography
    public required Color TextPrimary { get; init; }
    public required Color TextSecondary { get; init; }
    public required Color TextMuted { get; init; }
    public required Color TextOnAccent { get; init; }

    // Accent & selection
    public required Color AccentPrimary { get; init; }
    public required Color AccentHover { get; init; }
    public required Color AccentSoft { get; init; }
    public required Color SelectionFill { get; init; }
    public required Color SelectionBorder { get; init; }

    // Semantic statuses & badges
    public required Color SeverityError { get; init; }
    public required Color SeverityWarning { get; init; }
    public required Color SeverityInfo { get; init; }
    public required Color SeveritySuccess { get; init; }
    public required Color WarningBannerBg { get; init; }
    public required Color BadgeBackground { get; init; }

    // Slim scrollbars
    public required Color ScrollbarTrack { get; init; }
    public required Color ScrollbarThumb { get; init; }
    public required Color ScrollbarThumbHover { get; init; }

    // Dock drop guides & Viewport HUD
    public required Color DropZoneFill { get; init; }
    public required Color DropZoneFillHover { get; init; }
    public required Color DropZoneBorder { get; init; }
    public required Color DropZoneBorderHover { get; init; }
    public required Color HudOverlayBg { get; init; }
    public required Color HudOverlayBorder { get; init; }

    // Custom-drawn Canvases (Timeline, Scene Flow Graph, Compatibility Map)
    public required Color CanvasBackground { get; init; }
    public required Color CanvasGridMinor { get; init; }
    public required Color CanvasGridMajor { get; init; }

    // Timeline Sequencer
    public required Color TimelineRulerBg { get; init; }
    public required Color TimelineRulerBorder { get; init; }
    public required Color TimelineRulerTickMajor { get; init; }
    public required Color TimelineRulerTickMinor { get; init; }
    public required Color TimelineRulerText { get; init; }
    public required Color TimelineRowEven { get; init; }
    public required Color TimelineRowOdd { get; init; }
    public required Color TimelinePlayhead { get; init; }
    public required Color TimelineEndMarker { get; init; }
    public required Color TimelineSelectionBorder { get; init; }
    public required Color TimelineCrossfadeBar { get; init; }
    public required Color TimelineDropFill { get; init; }
    public required Color TimelineDropBorder { get; init; }

    public required Color TimelineHeaderBgCamera { get; init; }
    public required Color TimelineHeaderBgEnvironment { get; init; }
    public required Color TimelineHeaderBgAudio { get; init; }
    public required Color TimelineHeaderBgScenery { get; init; }
    public required Color TimelineHeaderBgRagdoll { get; init; }
    public required Color TimelineHeaderBgTransform { get; init; }

    public required Color TimelineHeaderTextCamera { get; init; }
    public required Color TimelineHeaderTextEnvironment { get; init; }
    public required Color TimelineHeaderTextAudio { get; init; }
    public required Color TimelineHeaderTextScenery { get; init; }
    public required Color TimelineHeaderTextRagdoll { get; init; }
    public required Color TimelineHeaderTextTransform { get; init; }
    public required Color TimelineHeaderTextParts { get; init; }

    public required Color TimelineClipEnter { get; init; }
    public required Color TimelineClipMain { get; init; }
    public required Color TimelineClipExit { get; init; }
    public required Color TimelineClipBridge { get; init; }
    public required Color TimelineClipCamera { get; init; }
    public required Color TimelineClipCameraDisabled { get; init; }
    public required Color TimelineClipEnvironment { get; init; }
    public required Color TimelineClipAudio { get; init; }
    public required Color TimelineClipAudioMuted { get; init; }
    public required Color TimelineClipRagdoll { get; init; }
    public required Color TimelineClipRagdollDisabled { get; init; }
    public required Color TimelineClipCueBoth { get; init; }
    public required Color TimelineClipCuePhysics { get; init; }
    public required Color TimelineClipCueMesh { get; init; }
    public required Color TimelineClipTransformMove { get; init; }
    public required Color TimelineClipTransformRotate { get; init; }
    public required Color TimelineClipTransformScale { get; init; }
    public required Color TimelineClipTransformMulti { get; init; }
    public required Color TimelineLaneTintScenery { get; init; }
    public required Color TimelineLaneTintTransform { get; init; }
    public required Color TimelineLaneTintCues { get; init; }
    public required Color TimelineLaneTintRagdoll { get; init; }
    public required Color TimelineLaneTintEnvStylized { get; init; }
    public required Color TimelineLaneTintEnvPbr { get; init; }

    // Scene Flow Graph node accent categories (legible on both dark & light canvases)
    public required Color GraphCategoryIdle { get; init; }
    public required Color GraphCategoryLocomotion { get; init; }
    public required Color GraphCategorySit { get; init; }
    public required Color GraphCategoryEmote { get; init; }
    public required Color GraphCategoryBridge { get; init; }
    public required Color GraphCategoryDefault { get; init; }
    public required Color GraphParamText { get; init; }

    // Compatibility Map canvas
    public required Color MapGroupBg { get; init; }
    public required Color MapGroupBridgeBg { get; init; }
    public required Color MapGroupSourceBg { get; init; }
    public required Color MapGroupHopBg { get; init; }
    public required Color MapGroupTargetBg { get; init; }
    public required Color MapGroupBodyBg { get; init; }
    public required Color MapSubNodeBg { get; init; }
    public required Color MapSubNodeHoverBg { get; init; }
    public required Color MapSubNodeSelectedBg { get; init; }
    public required Color MapEdgeDefault { get; init; }
    public required Color MapEdgeParent { get; init; }
    public required Color MapEdgeDirect { get; init; }
    public required Color MapEdgeWarning { get; init; }
    public required Color MapEdgeRoute { get; init; }

    // Community Marketplace Asset Category Colors
    public required Color MarketplacePack { get; init; }
    public required Color MarketplaceModel { get; init; }
    public required Color MarketplaceProp { get; init; }
    public required Color MarketplaceAnimation { get; init; }
    public required Color MarketplaceScene { get; init; }
    public required Color MarketplacePrefab { get; init; }
    public required Color MarketplaceShader { get; init; }
    public required Color MarketplaceLut { get; init; }
    public required Color MarketplaceTheme { get; init; }
    public required Color MarketplaceSkybox { get; init; }
    public required Color MarketplaceAudio { get; init; }

    public static Color ToGodotColor(ThemeRgbaColor c) => new(c.R, c.G, c.B, c.A);
    public static ThemeRgbaColor ToCoreColor(Color c) => new(c.R, c.G, c.B, c.A);

    public static WorkspaceThemePalette FromDefinition(WorkspaceThemeDefinition def)
    {
        ArgumentNullException.ThrowIfNull(def);
        var p = def.Palette;
        return new WorkspaceThemePalette
        {
            Id = def.Id,
            DisplayNameKey = def.DisplayNameKey,
            DefaultDisplayName = def.Name,
            Author = def.Author,
            Description = def.Description,
            BaseThemeId = def.BaseThemeId,
            IsBuiltIn = def.IsBuiltIn,
            IsLight = def.IsLight,
            IsHighContrast = def.IsHighContrast,
            SourceFilePath = def.SourceFilePath,

            BackgroundBase = ToGodotColor(p.BackgroundBase),
            SurfaceRail = ToGodotColor(p.SurfaceRail),
            SurfacePanel = ToGodotColor(p.SurfacePanel),
            SurfaceElevated = ToGodotColor(p.SurfaceElevated),
            SurfaceHeader = ToGodotColor(p.SurfaceHeader),
            SurfaceInput = ToGodotColor(p.SurfaceInput),
            SurfaceOverlayBackdrop = ToGodotColor(p.SurfaceOverlayBackdrop),
            ShadowColor = ToGodotColor(p.ShadowColor),

            ButtonNormal = ToGodotColor(p.ButtonNormal),
            ButtonHover = ToGodotColor(p.ButtonHover),
            ButtonPressed = ToGodotColor(p.ButtonPressed),
            ButtonDisabled = ToGodotColor(p.ButtonDisabled),
            HoverPill = ToGodotColor(p.HoverPill),
            PressedPill = ToGodotColor(p.PressedPill),

            BorderSubtle = ToGodotColor(p.BorderSubtle),
            BorderStrong = ToGodotColor(p.BorderStrong),
            BorderAccent = ToGodotColor(p.BorderAccent),
            DividerSubtle = ToGodotColor(p.DividerSubtle),

            TextPrimary = ToGodotColor(p.TextPrimary),
            TextSecondary = ToGodotColor(p.TextSecondary),
            TextMuted = ToGodotColor(p.TextMuted),
            TextOnAccent = ToGodotColor(p.TextOnAccent),

            AccentPrimary = ToGodotColor(p.AccentPrimary),
            AccentHover = ToGodotColor(p.AccentHover),
            AccentSoft = ToGodotColor(p.AccentSoft),
            SelectionFill = ToGodotColor(p.SelectionFill),
            SelectionBorder = ToGodotColor(p.SelectionBorder),

            SeverityError = ToGodotColor(p.SeverityError),
            SeverityWarning = ToGodotColor(p.SeverityWarning),
            SeverityInfo = ToGodotColor(p.SeverityInfo),
            SeveritySuccess = ToGodotColor(p.SeveritySuccess),
            WarningBannerBg = ToGodotColor(p.WarningBannerBg),
            BadgeBackground = ToGodotColor(p.BadgeBackground),

            ScrollbarTrack = ToGodotColor(p.ScrollbarTrack),
            ScrollbarThumb = ToGodotColor(p.ScrollbarThumb),
            ScrollbarThumbHover = ToGodotColor(p.ScrollbarThumbHover),

            DropZoneFill = ToGodotColor(p.DropZoneFill),
            DropZoneFillHover = ToGodotColor(p.DropZoneFillHover),
            DropZoneBorder = ToGodotColor(p.DropZoneBorder),
            DropZoneBorderHover = ToGodotColor(p.DropZoneBorderHover),
            HudOverlayBg = ToGodotColor(p.HudOverlayBg),
            HudOverlayBorder = ToGodotColor(p.HudOverlayBorder),

            CanvasBackground = ToGodotColor(p.CanvasBackground),
            CanvasGridMinor = ToGodotColor(p.CanvasGridMinor),
            CanvasGridMajor = ToGodotColor(p.CanvasGridMajor),

            TimelineRulerBg = ToGodotColor(p.TimelineRulerBg),
            TimelineRulerBorder = ToGodotColor(p.TimelineRulerBorder),
            TimelineRulerTickMajor = ToGodotColor(p.TimelineRulerTickMajor),
            TimelineRulerTickMinor = ToGodotColor(p.TimelineRulerTickMinor),
            TimelineRulerText = ToGodotColor(p.TimelineRulerText),
            TimelineRowEven = ToGodotColor(p.TimelineRowEven),
            TimelineRowOdd = ToGodotColor(p.TimelineRowOdd),
            TimelinePlayhead = ToGodotColor(p.TimelinePlayhead),
            TimelineEndMarker = ToGodotColor(p.TimelineEndMarker),
            TimelineSelectionBorder = ToGodotColor(p.TimelineSelectionBorder),
            TimelineCrossfadeBar = ToGodotColor(p.TimelineCrossfadeBar),
            TimelineDropFill = ToGodotColor(p.TimelineDropFill),
            TimelineDropBorder = ToGodotColor(p.TimelineDropBorder),

            TimelineHeaderBgCamera = ToGodotColor(p.TimelineHeaderBgCamera),
            TimelineHeaderBgEnvironment = ToGodotColor(p.TimelineHeaderBgEnvironment),
            TimelineHeaderBgAudio = ToGodotColor(p.TimelineHeaderBgAudio),
            TimelineHeaderBgScenery = ToGodotColor(p.TimelineHeaderBgScenery),
            TimelineHeaderBgRagdoll = ToGodotColor(p.TimelineHeaderBgRagdoll),
            TimelineHeaderBgTransform = ToGodotColor(p.TimelineHeaderBgTransform),

            TimelineHeaderTextCamera = ToGodotColor(p.TimelineHeaderTextCamera),
            TimelineHeaderTextEnvironment = ToGodotColor(p.TimelineHeaderTextEnvironment),
            TimelineHeaderTextAudio = ToGodotColor(p.TimelineHeaderTextAudio),
            TimelineHeaderTextScenery = ToGodotColor(p.TimelineHeaderTextScenery),
            TimelineHeaderTextRagdoll = ToGodotColor(p.TimelineHeaderTextRagdoll),
            TimelineHeaderTextTransform = ToGodotColor(p.TimelineHeaderTextTransform),
            TimelineHeaderTextParts = ToGodotColor(p.TimelineHeaderTextParts),

            TimelineClipEnter = ToGodotColor(p.TimelineClipEnter),
            TimelineClipMain = ToGodotColor(p.TimelineClipMain),
            TimelineClipExit = ToGodotColor(p.TimelineClipExit),
            TimelineClipBridge = ToGodotColor(p.TimelineClipBridge),
            TimelineClipCamera = ToGodotColor(p.TimelineClipCamera),
            TimelineClipCameraDisabled = ToGodotColor(p.TimelineClipCameraDisabled),
            TimelineClipEnvironment = ToGodotColor(p.TimelineClipEnvironment),
            TimelineClipAudio = ToGodotColor(p.TimelineClipAudio),
            TimelineClipAudioMuted = ToGodotColor(p.TimelineClipAudioMuted),
            TimelineClipRagdoll = ToGodotColor(p.TimelineClipRagdoll),
            TimelineClipRagdollDisabled = ToGodotColor(p.TimelineClipRagdollDisabled),
            TimelineClipCueBoth = ToGodotColor(p.TimelineClipCueBoth),
            TimelineClipCuePhysics = ToGodotColor(p.TimelineClipCuePhysics),
            TimelineClipCueMesh = ToGodotColor(p.TimelineClipCueMesh),
            TimelineClipTransformMove = ToGodotColor(p.TimelineClipTransformMove),
            TimelineClipTransformRotate = ToGodotColor(p.TimelineClipTransformRotate),
            TimelineClipTransformScale = ToGodotColor(p.TimelineClipTransformScale),
            TimelineClipTransformMulti = ToGodotColor(p.TimelineClipTransformMulti),
            TimelineLaneTintScenery = ToGodotColor(p.TimelineLaneTintScenery),
            TimelineLaneTintTransform = ToGodotColor(p.TimelineLaneTintTransform),
            TimelineLaneTintCues = ToGodotColor(p.TimelineLaneTintCues),
            TimelineLaneTintRagdoll = ToGodotColor(p.TimelineLaneTintRagdoll),
            TimelineLaneTintEnvStylized = ToGodotColor(p.TimelineLaneTintEnvStylized),
            TimelineLaneTintEnvPbr = ToGodotColor(p.TimelineLaneTintEnvPbr),

            GraphCategoryIdle = ToGodotColor(p.GraphCategoryIdle),
            GraphCategoryLocomotion = ToGodotColor(p.GraphCategoryLocomotion),
            GraphCategorySit = ToGodotColor(p.GraphCategorySit),
            GraphCategoryEmote = ToGodotColor(p.GraphCategoryEmote),
            GraphCategoryBridge = ToGodotColor(p.GraphCategoryBridge),
            GraphCategoryDefault = ToGodotColor(p.GraphCategoryDefault),
            GraphParamText = ToGodotColor(p.GraphParamText),

            MapGroupBg = ToGodotColor(p.MapGroupBg),
            MapGroupBridgeBg = ToGodotColor(p.MapGroupBridgeBg),
            MapGroupSourceBg = ToGodotColor(p.MapGroupSourceBg),
            MapGroupHopBg = ToGodotColor(p.MapGroupHopBg),
            MapGroupTargetBg = ToGodotColor(p.MapGroupTargetBg),
            MapGroupBodyBg = ToGodotColor(p.MapGroupBodyBg),
            MapSubNodeBg = ToGodotColor(p.MapSubNodeBg),
            MapSubNodeHoverBg = ToGodotColor(p.MapSubNodeHoverBg),
            MapSubNodeSelectedBg = ToGodotColor(p.MapSubNodeSelectedBg),
            MapEdgeDefault = ToGodotColor(p.MapEdgeDefault),
            MapEdgeParent = ToGodotColor(p.MapEdgeParent),
            MapEdgeDirect = ToGodotColor(p.MapEdgeDirect),
            MapEdgeWarning = ToGodotColor(p.MapEdgeWarning),
            MapEdgeRoute = ToGodotColor(p.MapEdgeRoute),

            MarketplacePack = ToGodotColor(p.MarketplacePack),
            MarketplaceModel = ToGodotColor(p.MarketplaceModel),
            MarketplaceProp = ToGodotColor(p.MarketplaceProp),
            MarketplaceAnimation = ToGodotColor(p.MarketplaceAnimation),
            MarketplaceScene = ToGodotColor(p.MarketplaceScene),
            MarketplacePrefab = ToGodotColor(p.MarketplacePrefab),
            MarketplaceShader = ToGodotColor(p.MarketplaceShader),
            MarketplaceLut = ToGodotColor(p.MarketplaceLut),
            MarketplaceTheme = ToGodotColor(p.MarketplaceTheme),
            MarketplaceSkybox = ToGodotColor(p.MarketplaceSkybox),
            MarketplaceAudio = ToGodotColor(p.MarketplaceAudio)
        };
    }

    public WorkspaceThemeDefinition ToDefinition() => new()
    {
        Id = Id,
        Name = DefaultDisplayName,
        DisplayNameKey = DisplayNameKey,
        Author = Author,
        Description = Description,
        BaseThemeId = BaseThemeId,
        IsBuiltIn = IsBuiltIn,
        IsLight = IsLight,
        IsHighContrast = IsHighContrast,
        SourceFilePath = SourceFilePath,
        Palette = new WorkspaceThemePaletteData
        {
            BackgroundBase = ToCoreColor(BackgroundBase),
            SurfaceRail = ToCoreColor(SurfaceRail),
            SurfacePanel = ToCoreColor(SurfacePanel),
            SurfaceElevated = ToCoreColor(SurfaceElevated),
            SurfaceHeader = ToCoreColor(SurfaceHeader),
            SurfaceInput = ToCoreColor(SurfaceInput),
            SurfaceOverlayBackdrop = ToCoreColor(SurfaceOverlayBackdrop),
            ShadowColor = ToCoreColor(ShadowColor),

            ButtonNormal = ToCoreColor(ButtonNormal),
            ButtonHover = ToCoreColor(ButtonHover),
            ButtonPressed = ToCoreColor(ButtonPressed),
            ButtonDisabled = ToCoreColor(ButtonDisabled),
            HoverPill = ToCoreColor(HoverPill),
            PressedPill = ToCoreColor(PressedPill),

            BorderSubtle = ToCoreColor(BorderSubtle),
            BorderStrong = ToCoreColor(BorderStrong),
            BorderAccent = ToCoreColor(BorderAccent),
            DividerSubtle = ToCoreColor(DividerSubtle),

            TextPrimary = ToCoreColor(TextPrimary),
            TextSecondary = ToCoreColor(TextSecondary),
            TextMuted = ToCoreColor(TextMuted),
            TextOnAccent = ToCoreColor(TextOnAccent),

            AccentPrimary = ToCoreColor(AccentPrimary),
            AccentHover = ToCoreColor(AccentHover),
            AccentSoft = ToCoreColor(AccentSoft),
            SelectionFill = ToCoreColor(SelectionFill),
            SelectionBorder = ToCoreColor(SelectionBorder),

            SeverityError = ToCoreColor(SeverityError),
            SeverityWarning = ToCoreColor(SeverityWarning),
            SeverityInfo = ToCoreColor(SeverityInfo),
            SeveritySuccess = ToCoreColor(SeveritySuccess),
            WarningBannerBg = ToCoreColor(WarningBannerBg),
            BadgeBackground = ToCoreColor(BadgeBackground),

            ScrollbarTrack = ToCoreColor(ScrollbarTrack),
            ScrollbarThumb = ToCoreColor(ScrollbarThumb),
            ScrollbarThumbHover = ToCoreColor(ScrollbarThumbHover),

            DropZoneFill = ToCoreColor(DropZoneFill),
            DropZoneFillHover = ToCoreColor(DropZoneFillHover),
            DropZoneBorder = ToCoreColor(DropZoneBorder),
            DropZoneBorderHover = ToCoreColor(DropZoneBorderHover),
            HudOverlayBg = ToCoreColor(HudOverlayBg),
            HudOverlayBorder = ToCoreColor(HudOverlayBorder),

            CanvasBackground = ToCoreColor(CanvasBackground),
            CanvasGridMinor = ToCoreColor(CanvasGridMinor),
            CanvasGridMajor = ToCoreColor(CanvasGridMajor),

            TimelineRulerBg = ToCoreColor(TimelineRulerBg),
            TimelineRulerBorder = ToCoreColor(TimelineRulerBorder),
            TimelineRulerTickMajor = ToCoreColor(TimelineRulerTickMajor),
            TimelineRulerTickMinor = ToCoreColor(TimelineRulerTickMinor),
            TimelineRulerText = ToCoreColor(TimelineRulerText),
            TimelineRowEven = ToCoreColor(TimelineRowEven),
            TimelineRowOdd = ToCoreColor(TimelineRowOdd),
            TimelinePlayhead = ToCoreColor(TimelinePlayhead),
            TimelineEndMarker = ToCoreColor(TimelineEndMarker),
            TimelineSelectionBorder = ToCoreColor(TimelineSelectionBorder),
            TimelineCrossfadeBar = ToCoreColor(TimelineCrossfadeBar),
            TimelineDropFill = ToCoreColor(TimelineDropFill),
            TimelineDropBorder = ToCoreColor(TimelineDropBorder),

            TimelineHeaderBgCamera = ToCoreColor(TimelineHeaderBgCamera),
            TimelineHeaderBgEnvironment = ToCoreColor(TimelineHeaderBgEnvironment),
            TimelineHeaderBgAudio = ToCoreColor(TimelineHeaderBgAudio),
            TimelineHeaderBgScenery = ToCoreColor(TimelineHeaderBgScenery),
            TimelineHeaderBgRagdoll = ToCoreColor(TimelineHeaderBgRagdoll),
            TimelineHeaderBgTransform = ToCoreColor(TimelineHeaderBgTransform),

            TimelineHeaderTextCamera = ToCoreColor(TimelineHeaderTextCamera),
            TimelineHeaderTextEnvironment = ToCoreColor(TimelineHeaderTextEnvironment),
            TimelineHeaderTextAudio = ToCoreColor(TimelineHeaderTextAudio),
            TimelineHeaderTextScenery = ToCoreColor(TimelineHeaderTextScenery),
            TimelineHeaderTextRagdoll = ToCoreColor(TimelineHeaderTextRagdoll),
            TimelineHeaderTextTransform = ToCoreColor(TimelineHeaderTextTransform),
            TimelineHeaderTextParts = ToCoreColor(TimelineHeaderTextParts),

            TimelineClipEnter = ToCoreColor(TimelineClipEnter),
            TimelineClipMain = ToCoreColor(TimelineClipMain),
            TimelineClipExit = ToCoreColor(TimelineClipExit),
            TimelineClipBridge = ToCoreColor(TimelineClipBridge),
            TimelineClipCamera = ToCoreColor(TimelineClipCamera),
            TimelineClipCameraDisabled = ToCoreColor(TimelineClipCameraDisabled),
            TimelineClipEnvironment = ToCoreColor(TimelineClipEnvironment),
            TimelineClipAudio = ToCoreColor(TimelineClipAudio),
            TimelineClipAudioMuted = ToCoreColor(TimelineClipAudioMuted),
            TimelineClipRagdoll = ToCoreColor(TimelineClipRagdoll),
            TimelineClipRagdollDisabled = ToCoreColor(TimelineClipRagdollDisabled),
            TimelineClipCueBoth = ToCoreColor(TimelineClipCueBoth),
            TimelineClipCuePhysics = ToCoreColor(TimelineClipCuePhysics),
            TimelineClipCueMesh = ToCoreColor(TimelineClipCueMesh),
            TimelineClipTransformMove = ToCoreColor(TimelineClipTransformMove),
            TimelineClipTransformRotate = ToCoreColor(TimelineClipTransformRotate),
            TimelineClipTransformScale = ToCoreColor(TimelineClipTransformScale),
            TimelineClipTransformMulti = ToCoreColor(TimelineClipTransformMulti),
            TimelineLaneTintScenery = ToCoreColor(TimelineLaneTintScenery),
            TimelineLaneTintTransform = ToCoreColor(TimelineLaneTintTransform),
            TimelineLaneTintCues = ToCoreColor(TimelineLaneTintCues),
            TimelineLaneTintRagdoll = ToCoreColor(TimelineLaneTintRagdoll),
            TimelineLaneTintEnvStylized = ToCoreColor(TimelineLaneTintEnvStylized),
            TimelineLaneTintEnvPbr = ToCoreColor(TimelineLaneTintEnvPbr),

            GraphCategoryIdle = ToCoreColor(GraphCategoryIdle),
            GraphCategoryLocomotion = ToCoreColor(GraphCategoryLocomotion),
            GraphCategorySit = ToCoreColor(GraphCategorySit),
            GraphCategoryEmote = ToCoreColor(GraphCategoryEmote),
            GraphCategoryBridge = ToCoreColor(GraphCategoryBridge),
            GraphCategoryDefault = ToCoreColor(GraphCategoryDefault),
            GraphParamText = ToCoreColor(GraphParamText),

            MapGroupBg = ToCoreColor(MapGroupBg),
            MapGroupBridgeBg = ToCoreColor(MapGroupBridgeBg),
            MapGroupSourceBg = ToCoreColor(MapGroupSourceBg),
            MapGroupHopBg = ToCoreColor(MapGroupHopBg),
            MapGroupTargetBg = ToCoreColor(MapGroupTargetBg),
            MapGroupBodyBg = ToCoreColor(MapGroupBodyBg),
            MapSubNodeBg = ToCoreColor(MapSubNodeBg),
            MapSubNodeHoverBg = ToCoreColor(MapSubNodeHoverBg),
            MapSubNodeSelectedBg = ToCoreColor(MapSubNodeSelectedBg),
            MapEdgeDefault = ToCoreColor(MapEdgeDefault),
            MapEdgeParent = ToCoreColor(MapEdgeParent),
            MapEdgeDirect = ToCoreColor(MapEdgeDirect),
            MapEdgeWarning = ToCoreColor(MapEdgeWarning),
            MapEdgeRoute = ToCoreColor(MapEdgeRoute),

            MarketplacePack = ToCoreColor(MarketplacePack),
            MarketplaceModel = ToCoreColor(MarketplaceModel),
            MarketplaceProp = ToCoreColor(MarketplaceProp),
            MarketplaceAnimation = ToCoreColor(MarketplaceAnimation),
            MarketplaceScene = ToCoreColor(MarketplaceScene),
            MarketplacePrefab = ToCoreColor(MarketplacePrefab),
            MarketplaceShader = ToCoreColor(MarketplaceShader),
            MarketplaceLut = ToCoreColor(MarketplaceLut),
            MarketplaceTheme = ToCoreColor(MarketplaceTheme),
            MarketplaceSkybox = ToCoreColor(MarketplaceSkybox),
            MarketplaceAudio = ToCoreColor(MarketplaceAudio)
        }
    };
}

/// <summary>
/// Central theme manager building a cohesive IntelliJ New UI / Blender-inspired Godot <see cref="Theme"/>
/// from the active <see cref="WorkspaceThemePalette"/> (built-in or user-authored JSON themes).
/// </summary>
public static class WorkspaceThemeManager
{
    public const string DarkThemeId = BuiltInWorkspaceThemes.DarkId;
    public const string LightThemeId = BuiltInWorkspaceThemes.LightId;
    public const string HighContrastThemeId = BuiltInWorkspaceThemes.HighContrastId;

    private static readonly Dictionary<string, WorkspaceThemeDefinition> Definitions = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, WorkspaceThemePalette> Palettes = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Theme> BuiltThemes = new(StringComparer.OrdinalIgnoreCase);

    private static string _activeThemeId = DarkThemeId;
    private static bool _initialized;
    private static WorkspaceThemePalette? _previewPalette;
    private static Theme? _previewTheme;
    private static WeakReference<Control>? _rootControlRef;
    private static string? _userThemesDirectory;

    public static event Action<WorkspaceThemePalette>? ThemeChanged;
    public static event Action? ThemesListChanged;

    /// <summary>
    /// Refined built-in Dark theme inspired by JetBrains IntelliJ New UI (Islands / Dark) and Blender.
    /// </summary>
    public static WorkspaceThemePalette DarkPalette { get; } = WorkspaceThemePalette.FromDefinition(BuiltInWorkspaceThemes.Dark);

    /// <summary>
    /// Built-in Light theme inspired by JetBrains IntelliJ Light New UI and Blender.
    /// </summary>
    public static WorkspaceThemePalette LightPalette { get; } = WorkspaceThemePalette.FromDefinition(BuiltInWorkspaceThemes.Light);

    /// <summary>
    /// Built-in accessibility High-Contrast theme engineered for WCAG AAA legibility.
    /// </summary>
    public static WorkspaceThemePalette HighContrastPalette { get; } = WorkspaceThemePalette.FromDefinition(BuiltInWorkspaceThemes.HighContrast);

    public static string UserThemesDirectory =>
        string.IsNullOrWhiteSpace(_userThemesDirectory)
            ? AppPaths.GetUserThemesDirectory()
            : _userThemesDirectory;

    public static bool IsPreviewActive => _previewPalette is not null;

    public static string CurrentThemeId
    {
        get
        {
            EnsureInitialized();
            return _activeThemeId;
        }
    }

    public static WorkspaceThemePalette CurrentPalette
    {
        get
        {
            EnsureInitialized();
            if (_previewPalette is not null)
                return _previewPalette;
            return Palettes.TryGetValue(_activeThemeId, out var p) ? p : DarkPalette;
        }
    }

    public static Theme CurrentTheme
    {
        get
        {
            EnsureInitialized();
            if (_previewTheme is not null)
                return _previewTheme;

            if (!BuiltThemes.TryGetValue(_activeThemeId, out var theme))
            {
                theme = BuildGodotTheme(CurrentPalette);
                BuiltThemes[_activeThemeId] = theme;
            }

            return theme;
        }
    }

    public static IReadOnlyCollection<WorkspaceThemePalette> AvailableThemes
    {
        get
        {
            EnsureInitialized();
            var ordered = new List<WorkspaceThemePalette>(Palettes.Count);
            foreach (var builtIn in BuiltInWorkspaceThemes.All)
            {
                if (Palettes.TryGetValue(builtIn.Id, out var bp))
                    ordered.Add(bp);
            }

            var custom = Palettes.Values
                .Where(p => !p.IsBuiltIn)
                .OrderBy(p => p.DefaultDisplayName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.Id, StringComparer.OrdinalIgnoreCase);
            ordered.AddRange(custom);
            return ordered;
        }
    }

    public static string GetDisplayName(WorkspaceThemePalette palette)
    {
        ArgumentNullException.ThrowIfNull(palette);
        if (!string.IsNullOrWhiteSpace(palette.DisplayNameKey))
        {
            var localized = Loc.T(palette.DisplayNameKey);
            if (!string.IsNullOrWhiteSpace(localized))
                return localized;
        }

        return palette.DefaultDisplayName;
    }

    public static bool TryGetDefinition(string? themeId, out WorkspaceThemeDefinition definition)
    {
        EnsureInitialized();
        definition = null!;
        if (string.IsNullOrWhiteSpace(themeId))
            return false;

        return Definitions.TryGetValue(themeId.Trim(), out definition!);
    }

    public static bool TryGetPalette(string? themeId, out WorkspaceThemePalette palette)
    {
        EnsureInitialized();
        palette = null!;
        if (string.IsNullOrWhiteSpace(themeId))
            return false;

        return Palettes.TryGetValue(themeId.Trim(), out palette!);
    }

    public static ThemeLibraryLoadResult LoadUserThemes(string? themesDirectory = null)
    {
        EnsureInitialized();
        if (!string.IsNullOrWhiteSpace(themesDirectory))
            _userThemesDirectory = themesDirectory;

        var library = new UserThemeLibrary(UserThemesDirectory);
        var loaded = library.LoadAll();

        // Remove stale custom themes while preserving built-ins.
        var staleIds = Palettes.Values
            .Where(p => !p.IsBuiltIn)
            .Select(p => p.Id)
            .ToList();
        foreach (var id in staleIds)
        {
            Definitions.Remove(id);
            Palettes.Remove(id);
            BuiltThemes.Remove(id);
        }

        foreach (var def in loaded.Themes)
        {
            if (def.IsBuiltIn)
                continue;

            Definitions[def.Id] = def;
            Palettes[def.Id] = WorkspaceThemePalette.FromDefinition(def);
            BuiltThemes.Remove(def.Id);
        }

        if (!Palettes.ContainsKey(_activeThemeId))
            _activeThemeId = DarkThemeId;

        ThemesListChanged?.Invoke();

        // If the currently active custom theme was reloaded from disk, push the refreshed palette live.
        if (_previewPalette is null && Palettes.ContainsKey(_activeThemeId))
            ApplyActiveThemeToRoot(rootControl: null);

        return loaded;
    }

    public static void RegisterTheme(WorkspaceThemeDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        EnsureInitialized();
        Definitions[definition.Id] = definition;
        Palettes[definition.Id] = WorkspaceThemePalette.FromDefinition(definition);
        BuiltThemes.Remove(definition.Id);
        ThemesListChanged?.Invoke();

        if (_previewPalette is null && string.Equals(_activeThemeId, definition.Id, StringComparison.OrdinalIgnoreCase))
            ApplyActiveThemeToRoot(rootControl: null);
    }

    public static void RegisterTheme(WorkspaceThemePalette palette)
    {
        ArgumentNullException.ThrowIfNull(palette);
        EnsureInitialized();
        Definitions[palette.Id] = palette.ToDefinition();
        Palettes[palette.Id] = palette;
        BuiltThemes.Remove(palette.Id);
        ThemesListChanged?.Invoke();
    }

    public static bool UnregisterTheme(string themeId)
    {
        EnsureInitialized();
        if (string.IsNullOrWhiteSpace(themeId) || BuiltInWorkspaceThemes.IsBuiltIn(themeId))
            return false;

        var key = themeId.Trim();
        var removed = Palettes.Remove(key);
        Definitions.Remove(key);
        BuiltThemes.Remove(key);

        if (!removed)
            return false;

        ThemesListChanged?.Invoke();

        if (string.Equals(_activeThemeId, key, StringComparison.OrdinalIgnoreCase))
            SetTheme(DarkThemeId);

        return true;
    }

    public static bool SetTheme(string themeId, Control? rootControl = null)
    {
        EnsureInitialized();
        TrackRootControl(rootControl);

        if (string.IsNullOrWhiteSpace(themeId) || !Palettes.ContainsKey(themeId.Trim()))
            return false;

        _previewPalette = null;
        _previewTheme = null;
        _activeThemeId = Palettes[themeId.Trim()].Id;
        ApplyActiveThemeToRoot(rootControl);
        return true;
    }

    /// <summary>
    /// Temporarily applies an unsaved theme definition across the live workspace without modifying
    /// <see cref="CurrentThemeId"/> or persisting settings. Call <see cref="ClearPreview"/> to revert.
    /// </summary>
    public static void ApplyPreview(WorkspaceThemeDefinition previewDefinition, Control? rootControl = null)
    {
        ArgumentNullException.ThrowIfNull(previewDefinition);
        EnsureInitialized();
        TrackRootControl(rootControl);

        _previewPalette = WorkspaceThemePalette.FromDefinition(previewDefinition);
        _previewTheme = BuildGodotTheme(_previewPalette);
        ApplyPaletteAndTheme(_previewPalette, _previewTheme, rootControl);
    }

    public static void ClearPreview(Control? rootControl = null)
    {
        EnsureInitialized();
        TrackRootControl(rootControl);
        if (_previewPalette is null)
            return;

        _previewPalette = null;
        _previewTheme = null;
        ApplyActiveThemeToRoot(rootControl);
    }

    public static void ApplyTo(Control rootControl)
    {
        ArgumentNullException.ThrowIfNull(rootControl);
        EnsureInitialized();
        TrackRootControl(rootControl);
        RenderingServer.SetDefaultClearColor(CurrentPalette.BackgroundBase);
        rootControl.Theme = CurrentTheme;
    }

    private static void TrackRootControl(Control? rootControl)
    {
        if (rootControl is not null)
            _rootControlRef = new WeakReference<Control>(rootControl);
    }

    private static Control? ResolveRootControl(Control? explicitRoot)
    {
        if (explicitRoot is not null && GodotObject.IsInstanceValid(explicitRoot))
            return explicitRoot;

        if (_rootControlRef is not null &&
            _rootControlRef.TryGetTarget(out var cached) &&
            GodotObject.IsInstanceValid(cached))
        {
            return cached;
        }

        return null;
    }

    private static void ApplyActiveThemeToRoot(Control? rootControl)
    {
        var palette = CurrentPalette;
        var theme = CurrentTheme;
        ApplyPaletteAndTheme(palette, theme, rootControl);
    }

    private static void ApplyPaletteAndTheme(WorkspaceThemePalette palette, Theme theme, Control? rootControl)
    {
        RenderingServer.SetDefaultClearColor(palette.BackgroundBase);
        var target = ResolveRootControl(rootControl);
        if (target is not null)
            target.Theme = theme;

        ThemeChanged?.Invoke(palette);
    }

    /// <summary>
    /// Sets a <see cref="Label"/>'s exact foreground text color via theme override (avoiding
    /// <see cref="CanvasItem.Modulate"/> multiplication against dark/light base <c>font_color</c>).
    /// </summary>
    public static void SetLabelColor(Label label, Color color)
    {
        ArgumentNullException.ThrowIfNull(label);
        label.Modulate = Colors.White;
        label.AddThemeColorOverride("font_color", color);
    }

    public static StyleBoxFlat CreateFlatBox(
        Color bg,
        Color border,
        int borderWidth = 1,
        int cornerRadius = 5,
        int padH = 8,
        int padV = 4) => new()
    {
        BgColor = bg,
        BorderColor = border,
        BorderWidthLeft = borderWidth,
        BorderWidthRight = borderWidth,
        BorderWidthTop = borderWidth,
        BorderWidthBottom = borderWidth,
        CornerRadiusTopLeft = cornerRadius,
        CornerRadiusTopRight = cornerRadius,
        CornerRadiusBottomLeft = cornerRadius,
        CornerRadiusBottomRight = cornerRadius,
        ContentMarginLeft = padH,
        ContentMarginRight = padH,
        ContentMarginTop = padV,
        ContentMarginBottom = padV,
        AntiAliasing = true,
        AntiAliasingSize = 0.75f
    };

    public static StyleBoxFlat CreateFocusBox(Color borderColor, int cornerRadius = 5, int borderWidth = 2) => new()
    {
        BgColor = Colors.Transparent,
        BorderColor = borderColor,
        BorderWidthLeft = borderWidth,
        BorderWidthRight = borderWidth,
        BorderWidthTop = borderWidth,
        BorderWidthBottom = borderWidth,
        CornerRadiusTopLeft = cornerRadius,
        CornerRadiusTopRight = cornerRadius,
        CornerRadiusBottomLeft = cornerRadius,
        CornerRadiusBottomRight = cornerRadius,
        DrawCenter = false,
        ExpandMarginLeft = 1,
        ExpandMarginRight = 1,
        ExpandMarginTop = 1,
        ExpandMarginBottom = 1,
        AntiAliasing = true,
        AntiAliasingSize = 0.75f
    };

    private static StyleBoxFlat CreatePillBox(Color bg, int cornerRadius = 5, int padH = 7, int padV = 3) => new()
    {
        BgColor = bg,
        BorderColor = Colors.Transparent,
        BorderWidthLeft = 0,
        BorderWidthRight = 0,
        BorderWidthTop = 0,
        BorderWidthBottom = 0,
        CornerRadiusTopLeft = cornerRadius,
        CornerRadiusTopRight = cornerRadius,
        CornerRadiusBottomLeft = cornerRadius,
        CornerRadiusBottomRight = cornerRadius,
        ContentMarginLeft = padH,
        ContentMarginRight = padH,
        ContentMarginTop = padV,
        ContentMarginBottom = padV,
        AntiAliasing = true,
        AntiAliasingSize = 0.75f
    };

    private static void EnsureInitialized()
    {
        if (_initialized)
            return;

        _initialized = true;
        Definitions[BuiltInWorkspaceThemes.Dark.Id] = BuiltInWorkspaceThemes.Dark;
        Definitions[BuiltInWorkspaceThemes.Light.Id] = BuiltInWorkspaceThemes.Light;
        Definitions[BuiltInWorkspaceThemes.HighContrast.Id] = BuiltInWorkspaceThemes.HighContrast;
        Palettes[DarkPalette.Id] = DarkPalette;
        Palettes[LightPalette.Id] = LightPalette;
        Palettes[HighContrastPalette.Id] = HighContrastPalette;
    }

    private static Theme BuildGodotTheme(WorkspaceThemePalette p)
    {
        var theme = new Theme();
        var focusBorderWidth = p.IsHighContrast ? 2 : 1;
        var emptyFocus = CreateFocusBox(p.BorderAccent, cornerRadius: 5, borderWidth: focusBorderWidth);
        var noBox = new StyleBoxEmpty();

        // 1. Base Panels & Chrome
        theme.SetStylebox("panel", "PanelContainer", CreateFlatBox(p.SurfacePanel, p.BorderSubtle, borderWidth: 1, cornerRadius: 4, padH: 6, padV: 5));
        theme.SetStylebox("panel", "Panel", CreateFlatBox(p.SurfacePanel, p.BorderSubtle, borderWidth: 1, cornerRadius: 4, padH: 6, padV: 5));

        // 2. Buttons (IntelliJ New UI 5px radius, crisp 1px hairline, calm focus outline)
        var btnNormal = CreateFlatBox(p.ButtonNormal, p.BorderSubtle, borderWidth: 1, cornerRadius: 5, padH: 9, padV: 4);
        var btnHover = CreateFlatBox(p.ButtonHover, p.BorderStrong, borderWidth: 1, cornerRadius: 5, padH: 9, padV: 4);
        var btnPressed = CreateFlatBox(p.ButtonPressed, p.BorderAccent, borderWidth: focusBorderWidth, cornerRadius: 5, padH: 9, padV: 4);
        var btnDisabled = CreateFlatBox(p.ButtonDisabled, p.BorderSubtle, borderWidth: 1, cornerRadius: 5, padH: 9, padV: 4);

        var pressedButtonText = p.IsLight
            ? p.TextPrimary
            : PickContrastingColor(p.ButtonPressed, p.TextPrimary, p.TextOnAccent);
        var pressedButtonIcon = p.IsLight
            ? p.AccentPrimary
            : PickContrastingColor(p.ButtonPressed, p.TextPrimary, p.TextOnAccent);

        theme.SetStylebox("normal", "Button", btnNormal);
        theme.SetStylebox("hover", "Button", btnHover);
        theme.SetStylebox("pressed", "Button", btnPressed);
        theme.SetStylebox("hover_pressed", "Button", btnPressed);
        theme.SetStylebox("disabled", "Button", btnDisabled);
        theme.SetStylebox("focus", "Button", emptyFocus);
        theme.SetColor("font_color", "Button", p.TextPrimary);
        theme.SetColor("font_hover_color", "Button", p.TextPrimary);
        theme.SetColor("font_pressed_color", "Button", pressedButtonText);
        theme.SetColor("font_hover_pressed_color", "Button", pressedButtonText);
        theme.SetColor("font_focus_color", "Button", p.TextPrimary);
        theme.SetColor("font_disabled_color", "Button", p.TextMuted);
        theme.SetColor("icon_normal_color", "Button", p.TextPrimary);
        theme.SetColor("icon_hover_color", "Button", p.TextPrimary);
        theme.SetColor("icon_pressed_color", "Button", pressedButtonIcon);
        theme.SetColor("icon_disabled_color", "Button", p.TextMuted);
        theme.SetConstant("h_separation", "Button", 6);

        // 3. OptionButton & MenuButton
        theme.SetStylebox("normal", "OptionButton", btnNormal);
        theme.SetStylebox("hover", "OptionButton", btnHover);
        theme.SetStylebox("pressed", "OptionButton", btnPressed);
        theme.SetStylebox("disabled", "OptionButton", btnDisabled);
        theme.SetStylebox("focus", "OptionButton", emptyFocus);
        theme.SetColor("font_color", "OptionButton", p.TextPrimary);
        theme.SetColor("font_hover_color", "OptionButton", p.TextPrimary);
        theme.SetColor("font_pressed_color", "OptionButton", pressedButtonText);
        theme.SetColor("font_focus_color", "OptionButton", p.TextPrimary);
        theme.SetColor("font_disabled_color", "OptionButton", p.TextMuted);
        theme.SetConstant("h_separation", "OptionButton", 6);
        theme.SetConstant("arrow_margin", "OptionButton", 6);
        theme.SetConstant("modulate_arrow", "OptionButton", 1);

        theme.SetStylebox("normal", "MenuButton", CreatePillBox(Colors.Transparent, cornerRadius: 5, padH: 10, padV: 4));
        theme.SetStylebox("hover", "MenuButton", CreatePillBox(p.HoverPill, cornerRadius: 5, padH: 10, padV: 4));
        theme.SetStylebox("pressed", "MenuButton", CreatePillBox(p.PressedPill, cornerRadius: 5, padH: 10, padV: 4));
        theme.SetStylebox("hover_pressed", "MenuButton", CreatePillBox(p.PressedPill, cornerRadius: 5, padH: 10, padV: 4));
        theme.SetStylebox("disabled", "MenuButton", CreatePillBox(Colors.Transparent, cornerRadius: 5, padH: 10, padV: 4));
        theme.SetStylebox("focus", "MenuButton", emptyFocus);
        theme.SetColor("font_color", "MenuButton", p.TextPrimary);
        theme.SetColor("font_hover_color", "MenuButton", p.TextPrimary);
        theme.SetColor("font_pressed_color", "MenuButton", p.TextPrimary);
        theme.SetColor("font_focus_color", "MenuButton", p.TextPrimary);
        theme.SetColor("font_disabled_color", "MenuButton", p.TextMuted);

        // 4. ColorPickerButton
        theme.SetStylebox("normal", "ColorPickerButton", btnNormal);
        theme.SetStylebox("hover", "ColorPickerButton", btnHover);
        theme.SetStylebox("pressed", "ColorPickerButton", btnPressed);
        theme.SetStylebox("disabled", "ColorPickerButton", btnDisabled);
        theme.SetStylebox("focus", "ColorPickerButton", emptyFocus);

        // 5. LineEdit, TextEdit, CodeEdit & SpinBox
        var inputNormal = CreateFlatBox(p.SurfaceInput, p.BorderSubtle, borderWidth: 1, cornerRadius: 5, padH: 8, padV: 4);
        var inputFocus = CreateFlatBox(p.SurfaceInput, p.BorderAccent, borderWidth: focusBorderWidth, cornerRadius: 5, padH: 8, padV: 4);
        var inputReadOnly = CreateFlatBox(p.ButtonDisabled, p.BorderSubtle, borderWidth: 1, cornerRadius: 5, padH: 8, padV: 4);

        theme.SetStylebox("normal", "LineEdit", inputNormal);
        theme.SetStylebox("focus", "LineEdit", inputFocus);
        theme.SetStylebox("read_only", "LineEdit", inputReadOnly);
        theme.SetColor("font_color", "LineEdit", p.TextPrimary);
        theme.SetColor("font_uneditable_color", "LineEdit", p.TextMuted);
        theme.SetColor("font_placeholder_color", "LineEdit", p.TextMuted);
        theme.SetColor("font_selected_color", "LineEdit", p.TextPrimary);
        theme.SetColor("caret_color", "LineEdit", p.AccentHover);
        theme.SetColor("selection_color", "LineEdit", p.SelectionFill);
        theme.SetColor("clear_button_color", "LineEdit", p.TextMuted);
        theme.SetColor("clear_button_color_pressed", "LineEdit", p.TextPrimary);

        foreach (var textType in new[] { "TextEdit", "CodeEdit" })
        {
            theme.SetStylebox("normal", textType, inputNormal);
            theme.SetStylebox("focus", textType, inputFocus);
            theme.SetStylebox("read_only", textType, inputReadOnly);
            theme.SetColor("font_color", textType, p.TextPrimary);
            theme.SetColor("font_readonly_color", textType, p.TextMuted);
            theme.SetColor("font_placeholder_color", textType, p.TextMuted);
            theme.SetColor("caret_color", textType, p.AccentHover);
            theme.SetColor("selection_color", textType, p.SelectionFill);
            theme.SetColor("background_color", textType, p.SurfaceInput);
            theme.SetColor("current_line_color", textType, p.HoverPill);
        }

        theme.SetColor("up_icon_modulate", "SpinBox", p.TextSecondary);
        theme.SetColor("down_icon_modulate", "SpinBox", p.TextSecondary);
        theme.SetColor("up_hover_icon_modulate", "SpinBox", p.TextPrimary);
        theme.SetColor("down_hover_icon_modulate", "SpinBox", p.TextPrimary);
        theme.SetColor("up_pressed_icon_modulate", "SpinBox", p.AccentHover);
        theme.SetColor("down_pressed_icon_modulate", "SpinBox", p.AccentHover);
        theme.SetColor("up_disabled_icon_modulate", "SpinBox", p.TextMuted);
        theme.SetColor("down_disabled_icon_modulate", "SpinBox", p.TextMuted);

        // 6. CheckBox & CheckButton (crisp vector SVG checkmarks)
        var checkedIcon = WorkspaceIcons.Get(WorkspaceIconKind.CheckBoxChecked, p.AccentPrimary, 15, p.TextOnAccent);
        var uncheckedIcon = WorkspaceIcons.Get(WorkspaceIconKind.CheckBoxUnchecked, p.BorderStrong, 15, p.SurfaceInput);
        var checkedDisabledIcon = WorkspaceIcons.Get(WorkspaceIconKind.CheckBoxChecked, p.TextMuted, 15, p.SurfacePanel);
        var uncheckedDisabledIcon = WorkspaceIcons.Get(WorkspaceIconKind.CheckBoxUnchecked, p.BorderSubtle, 15, p.ButtonDisabled);

        theme.SetIcon("checked", "CheckBox", checkedIcon);
        theme.SetIcon("unchecked", "CheckBox", uncheckedIcon);
        theme.SetIcon("checked_disabled", "CheckBox", checkedDisabledIcon);
        theme.SetIcon("unchecked_disabled", "CheckBox", uncheckedDisabledIcon);
        theme.SetStylebox("normal", "CheckBox", noBox);
        theme.SetStylebox("hover", "CheckBox", CreatePillBox(p.HoverPill, cornerRadius: 4, padH: 4, padV: 2));
        theme.SetStylebox("pressed", "CheckBox", noBox);
        theme.SetStylebox("hover_pressed", "CheckBox", CreatePillBox(p.HoverPill, cornerRadius: 4, padH: 4, padV: 2));
        theme.SetStylebox("disabled", "CheckBox", noBox);
        theme.SetStylebox("focus", "CheckBox", emptyFocus);
        theme.SetColor("font_color", "CheckBox", p.TextPrimary);
        theme.SetColor("font_hover_color", "CheckBox", p.TextPrimary);
        theme.SetColor("font_pressed_color", "CheckBox", p.TextPrimary);
        theme.SetColor("font_hover_pressed_color", "CheckBox", p.TextPrimary);
        theme.SetColor("font_focus_color", "CheckBox", p.TextPrimary);
        theme.SetColor("font_disabled_color", "CheckBox", p.TextMuted);
        theme.SetConstant("h_separation", "CheckBox", 7);

        theme.SetColor("font_color", "CheckButton", p.TextPrimary);
        theme.SetColor("font_hover_color", "CheckButton", p.TextPrimary);
        theme.SetColor("font_pressed_color", "CheckButton", p.TextPrimary);
        theme.SetColor("font_focus_color", "CheckButton", p.TextPrimary);
        theme.SetColor("font_disabled_color", "CheckButton", p.TextMuted);
        theme.SetStylebox("focus", "CheckButton", emptyFocus);

        // 7. Labels & RichTextLabel
        theme.SetColor("font_color", "Label", p.TextPrimary);
        theme.SetColor("default_color", "RichTextLabel", p.TextPrimary);

        // 8. TabBar & TabContainer (clean underline indicator tab style)
        var tabSelected = new StyleBoxFlat
        {
            BgColor = p.SurfacePanel,
            BorderColor = p.AccentPrimary,
            BorderWidthBottom = 2,
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            ContentMarginLeft = 10,
            ContentMarginRight = 10,
            ContentMarginTop = 5,
            ContentMarginBottom = 5
        };
        var tabUnselected = CreatePillBox(Colors.Transparent, cornerRadius: 4, padH: 10, padV: 5);
        var tabHovered = CreatePillBox(p.HoverPill, cornerRadius: 4, padH: 10, padV: 5);
        var tabDisabled = CreatePillBox(Colors.Transparent, cornerRadius: 4, padH: 10, padV: 5);

        foreach (var tabType in new[] { "TabBar", "TabContainer" })
        {
            theme.SetStylebox("tab_selected", tabType, tabSelected);
            theme.SetStylebox("tab_unselected", tabType, tabUnselected);
            theme.SetStylebox("tab_hovered", tabType, tabHovered);
            theme.SetStylebox("tab_disabled", tabType, tabDisabled);
            theme.SetStylebox("tab_focus", tabType, emptyFocus);
            theme.SetColor("font_selected_color", tabType, p.TextPrimary);
            theme.SetColor("font_unselected_color", tabType, p.TextSecondary);
            theme.SetColor("font_hovered_color", tabType, p.TextPrimary);
            theme.SetColor("font_disabled_color", tabType, p.TextMuted);
        }
        theme.SetStylebox("panel", "TabContainer", CreateFlatBox(p.SurfacePanel, p.BorderSubtle, borderWidth: 1, cornerRadius: 5, padH: 8, padV: 8));
        theme.SetStylebox("tabbar_background", "TabContainer", CreateFlatBox(p.SurfaceHeader, p.BorderSubtle, borderWidth: 0, cornerRadius: 0, padH: 4, padV: 0));

        // 9. Tree & ItemList
        var treePanel = CreateFlatBox(p.SurfaceInput, p.BorderSubtle, borderWidth: 1, cornerRadius: 5, padH: 4, padV: 4);
        var treeHovered = CreatePillBox(p.HoverPill, cornerRadius: 4, padH: 4, padV: 2);
        var treeSelected = CreateFlatBox(p.SelectionFill, p.BorderAccent, borderWidth: 1, cornerRadius: 4, padH: 4, padV: 2);
        var treeHoveredSelected = CreateFlatBox(p.PressedPill, p.BorderAccent, borderWidth: 1, cornerRadius: 4, padH: 4, padV: 2);
        var treeTitle = new StyleBoxFlat
        {
            BgColor = p.SurfaceHeader,
            BorderColor = p.BorderSubtle,
            BorderWidthBottom = 1,
            BorderWidthRight = 1,
            ContentMarginLeft = 6,
            ContentMarginRight = 6,
            ContentMarginTop = 4,
            ContentMarginBottom = 4
        };
        var treeTitleHover = new StyleBoxFlat
        {
            BgColor = p.ButtonHover,
            BorderColor = p.BorderSubtle,
            BorderWidthBottom = 1,
            BorderWidthRight = 1,
            ContentMarginLeft = 6,
            ContentMarginRight = 6,
            ContentMarginTop = 4,
            ContentMarginBottom = 4
        };

        theme.SetStylebox("panel", "Tree", treePanel);
        theme.SetStylebox("focus", "Tree", emptyFocus);
        theme.SetStylebox("hovered", "Tree", treeHovered);
        theme.SetStylebox("hovered_dimmed", "Tree", treeHovered);
        theme.SetStylebox("hovered_selected", "Tree", treeHoveredSelected);
        theme.SetStylebox("hovered_selected_focus", "Tree", treeHoveredSelected);
        theme.SetStylebox("selected", "Tree", treeSelected);
        theme.SetStylebox("selected_focus", "Tree", treeSelected);
        theme.SetStylebox("cursor", "Tree", emptyFocus);
        theme.SetStylebox("cursor_unfocused", "Tree", noBox);
        theme.SetStylebox("button_hover", "Tree", treeHovered);
        theme.SetStylebox("button_pressed", "Tree", treeSelected);
        theme.SetStylebox("title_button_normal", "Tree", treeTitle);
        theme.SetStylebox("title_button_hover", "Tree", treeTitleHover);
        theme.SetStylebox("title_button_pressed", "Tree", treeTitleHover);
        theme.SetColor("font_color", "Tree", p.TextPrimary);
        theme.SetColor("font_hovered_color", "Tree", p.TextPrimary);
        theme.SetColor("font_hovered_dimmed_color", "Tree", p.TextPrimary);
        theme.SetColor("font_hovered_selected_color", "Tree", p.TextPrimary);
        theme.SetColor("font_selected_color", "Tree", p.TextPrimary);
        theme.SetColor("font_disabled_color", "Tree", p.TextMuted);
        theme.SetColor("custom_button_font_highlight", "Tree", p.AccentHover);
        theme.SetColor("title_button_color", "Tree", p.TextSecondary);
        theme.SetColor("guide_color", "Tree", p.DividerSubtle);
        theme.SetColor("relationship_line_color", "Tree", p.BorderSubtle);
        theme.SetColor("drop_position_color", "Tree", p.AccentPrimary);
        theme.SetIcon("checked", "Tree", checkedIcon);
        theme.SetIcon("unchecked", "Tree", uncheckedIcon);
        theme.SetIcon("checked_disabled", "Tree", checkedDisabledIcon);
        theme.SetIcon("unchecked_disabled", "Tree", uncheckedDisabledIcon);
        theme.SetConstant("v_separation", "Tree", 4);
        theme.SetConstant("item_margin", "Tree", 14);

        theme.SetStylebox("panel", "ItemList", treePanel);
        theme.SetStylebox("focus", "ItemList", emptyFocus);
        theme.SetStylebox("hovered", "ItemList", treeHovered);
        theme.SetStylebox("hovered_selected", "ItemList", treeHoveredSelected);
        theme.SetStylebox("hovered_selected_focus", "ItemList", treeHoveredSelected);
        theme.SetStylebox("selected", "ItemList", treeSelected);
        theme.SetStylebox("selected_focus", "ItemList", treeSelected);
        theme.SetColor("font_color", "ItemList", p.TextPrimary);
        theme.SetColor("font_hovered_color", "ItemList", p.TextPrimary);
        theme.SetColor("font_hovered_selected_color", "ItemList", p.TextPrimary);
        theme.SetColor("font_selected_color", "ItemList", p.TextPrimary);
        theme.SetColor("font_disabled_color", "ItemList", p.TextMuted);
        theme.SetColor("font_disabled_hovered_color", "ItemList", p.TextMuted);
        theme.SetColor("guide_color", "ItemList", p.DividerSubtle);

        // 10. PopupMenu, PopupPanel & Dialog Windows
        // Note: PopupMenu / PopupPanel are borderless subwindows sized strictly to their panel box,
        // so keeping shadow_size = 0 avoids clipped bottom-edge shadow strips below context menus.
        var popupPanel = CreateFlatBox(p.SurfaceElevated, p.BorderStrong, borderWidth: 1, cornerRadius: 5, padH: 5, padV: 5);
        var popupHover = CreatePillBox(p.SelectionFill, cornerRadius: 4, padH: 6, padV: 4);
        var popupSep = new StyleBoxLine
        {
            Color = p.DividerSubtle,
            Thickness = 1,
            GrowBegin = -4,
            GrowEnd = -4
        };

        var radioCheckedIcon = WorkspaceIcons.Get(WorkspaceIconKind.RadioChecked, p.AccentPrimary, 14, p.TextOnAccent);
        var radioUncheckedIcon = WorkspaceIcons.Get(WorkspaceIconKind.RadioUnchecked, p.BorderStrong, 14, p.SurfaceInput);
        var submenuIcon = WorkspaceIcons.Get(WorkspaceIconKind.SubmenuArrow, p.TextSecondary, 13);

        theme.SetStylebox("panel", "PopupMenu", popupPanel);
        theme.SetStylebox("hover", "PopupMenu", popupHover);
        theme.SetStylebox("separator", "PopupMenu", popupSep);
        theme.SetStylebox("labeled_separator_left", "PopupMenu", popupSep);
        theme.SetStylebox("labeled_separator_right", "PopupMenu", popupSep);
        theme.SetColor("font_color", "PopupMenu", p.TextPrimary);
        theme.SetColor("font_hover_color", "PopupMenu", p.TextPrimary);
        theme.SetColor("font_disabled_color", "PopupMenu", p.TextMuted);
        theme.SetColor("font_accelerator_color", "PopupMenu", p.TextMuted);
        theme.SetColor("font_separator_color", "PopupMenu", p.TextMuted);
        theme.SetIcon("checked", "PopupMenu", checkedIcon);
        theme.SetIcon("unchecked", "PopupMenu", uncheckedIcon);
        theme.SetIcon("checked_disabled", "PopupMenu", checkedDisabledIcon);
        theme.SetIcon("unchecked_disabled", "PopupMenu", uncheckedDisabledIcon);
        theme.SetIcon("radio_checked", "PopupMenu", radioCheckedIcon);
        theme.SetIcon("radio_unchecked", "PopupMenu", radioUncheckedIcon);
        theme.SetIcon("submenu", "PopupMenu", submenuIcon);
        theme.SetConstant("v_separation", "PopupMenu", 5);
        theme.SetConstant("item_start_padding", "PopupMenu", 6);
        theme.SetConstant("item_end_padding", "PopupMenu", 8);

        theme.SetStylebox("panel", "PopupPanel", popupPanel);

        var dialogPanel = CreateFlatBox(p.SurfacePanel, p.BorderStrong, borderWidth: 1, cornerRadius: 6, padH: 14, padV: 12);
        theme.SetStylebox("panel", "AcceptDialog", dialogPanel);
        theme.SetStylebox("panel", "ConfirmationDialog", dialogPanel);
        theme.SetStylebox("panel", "FileDialog", dialogPanel);
        theme.SetColor("title_color", "Window", p.TextPrimary);
        theme.SetColor("title_outline_modulate", "Window", Colors.Transparent);
        var winBorderFocused = CreateFlatBox(p.SurfaceHeader, p.BorderStrong, borderWidth: 1, cornerRadius: 6, padH: 8, padV: 6);
        winBorderFocused.ExpandMarginLeft = 8;
        winBorderFocused.ExpandMarginTop = 32;
        winBorderFocused.ExpandMarginRight = 8;
        winBorderFocused.ExpandMarginBottom = 6;
        var winBorderUnfocused = CreateFlatBox(p.SurfaceRail, p.BorderSubtle, borderWidth: 1, cornerRadius: 6, padH: 8, padV: 6);
        winBorderUnfocused.ExpandMarginLeft = 8;
        winBorderUnfocused.ExpandMarginTop = 32;
        winBorderUnfocused.ExpandMarginRight = 8;
        winBorderUnfocused.ExpandMarginBottom = 6;
        theme.SetStylebox("embedded_border", "Window", winBorderFocused);
        theme.SetStylebox("embedded_unfocused_border", "Window", winBorderUnfocused);

        // 11. Separators
        theme.SetStylebox("separator", "HSeparator", new StyleBoxLine { Color = p.DividerSubtle, Thickness = 1 });
        theme.SetStylebox("separator", "VSeparator", new StyleBoxLine { Color = p.DividerSubtle, Thickness = 1, Vertical = true });
        theme.SetConstant("separation", "HSeparator", 6);
        theme.SetConstant("separation", "VSeparator", 6);

        // 12. Sliders (Blender/IntelliJ sleek scrubber & parameter track)
        var sliderTrack = CreateFlatBox(p.SurfaceInput, p.BorderSubtle, borderWidth: 1, cornerRadius: 3, padH: 0, padV: 2);
        var sliderFill = CreatePillBox(p.AccentPrimary, cornerRadius: 3, padH: 0, padV: 2);
        var sliderFillHover = CreatePillBox(p.AccentHover, cornerRadius: 3, padH: 0, padV: 2);
        var grabber = WorkspaceIcons.Get(WorkspaceIconKind.SliderGrabber, p.TextOnAccent, 14, p.AccentPrimary);
        var grabberHover = WorkspaceIcons.Get(WorkspaceIconKind.SliderGrabberHover, p.TextOnAccent, 14, p.AccentHover);
        var grabberDisabled = WorkspaceIcons.Get(WorkspaceIconKind.SliderGrabberDisabled, p.TextMuted, 14, p.BorderSubtle);

        theme.SetStylebox("slider", "HSlider", sliderTrack);
        theme.SetStylebox("grabber_area", "HSlider", sliderFill);
        theme.SetStylebox("grabber_area_highlight", "HSlider", sliderFillHover);
        theme.SetIcon("grabber", "HSlider", grabber);
        theme.SetIcon("grabber_highlight", "HSlider", grabberHover);
        theme.SetIcon("grabber_disabled", "HSlider", grabberDisabled);

        theme.SetStylebox("slider", "VSlider", sliderTrack);
        theme.SetStylebox("grabber_area", "VSlider", sliderFill);
        theme.SetStylebox("grabber_area_highlight", "VSlider", sliderFillHover);
        theme.SetIcon("grabber", "VSlider", grabber);
        theme.SetIcon("grabber_highlight", "VSlider", grabberHover);
        theme.SetIcon("grabber_disabled", "VSlider", grabberDisabled);

        // 13. ProgressBar
        theme.SetStylebox("background", "ProgressBar", CreateFlatBox(p.SurfaceInput, p.BorderSubtle, borderWidth: 1, cornerRadius: 4, padH: 0, padV: 0));
        theme.SetStylebox("fill", "ProgressBar", CreatePillBox(p.AccentPrimary, cornerRadius: 4, padH: 0, padV: 0));
        theme.SetColor("font_color", "ProgressBar", p.TextPrimary);

        // 14. Slim Modern ScrollBars (IntelliJ-style rounded grabbers)
        var hScrollTrack = CreatePillBox(p.ScrollbarTrack, cornerRadius: 0, padH: 0, padV: 3);
        var vScrollTrack = CreatePillBox(p.ScrollbarTrack, cornerRadius: 0, padH: 3, padV: 0);
        var scrollGrabber = CreatePillBox(p.ScrollbarThumb, cornerRadius: 4, padH: 3, padV: 3);
        var scrollGrabberHover = CreatePillBox(p.ScrollbarThumbHover, cornerRadius: 4, padH: 3, padV: 3);
        var scrollGrabberPressed = CreatePillBox(p.AccentPrimary, cornerRadius: 4, padH: 3, padV: 3);

        theme.SetStylebox("scroll", "HScrollBar", hScrollTrack);
        theme.SetStylebox("scroll_focus", "HScrollBar", hScrollTrack);
        theme.SetStylebox("grabber", "HScrollBar", scrollGrabber);
        theme.SetStylebox("grabber_highlight", "HScrollBar", scrollGrabberHover);
        theme.SetStylebox("grabber_pressed", "HScrollBar", scrollGrabberPressed);

        theme.SetStylebox("scroll", "VScrollBar", vScrollTrack);
        theme.SetStylebox("scroll_focus", "VScrollBar", vScrollTrack);
        theme.SetStylebox("grabber", "VScrollBar", scrollGrabber);
        theme.SetStylebox("grabber_highlight", "VScrollBar", scrollGrabberHover);
        theme.SetStylebox("grabber_pressed", "VScrollBar", scrollGrabberPressed);

        // 15. Tooltips
        var tooltipBox = CreateFlatBox(p.SurfaceElevated, p.BorderStrong, borderWidth: 1, cornerRadius: 5, padH: 9, padV: 6);
        tooltipBox.ShadowSize = 8;
        tooltipBox.ShadowColor = p.ShadowColor;
        theme.SetStylebox("panel", "TooltipPanel", tooltipBox);
        theme.SetColor("font_color", "TooltipLabel", p.TextPrimary);

        // 16. GraphNode fallback styling
        theme.SetStylebox("panel", "GraphNode", CreateGraphNodeBodyBox(p.SurfacePanel, p.BorderSubtle, borderWidth: 1, glowColor: null));
        theme.SetStylebox("panel_selected", "GraphNode", CreateGraphNodeBodyBox(
            p.SurfaceElevated,
            p.AccentHover,
            borderWidth: 2,
            glowColor: new Color(p.AccentPrimary.R, p.AccentPrimary.G, p.AccentPrimary.B, 0.30f)));
        theme.SetStylebox("titlebar", "GraphNode", CreateGraphNodeTitleBox(p.SurfaceHeader, p.BorderSubtle, borderWidth: 1, glowColor: null));
        theme.SetStylebox("titlebar_selected", "GraphNode", CreateGraphNodeTitleBox(
            p.ButtonPressed,
            p.AccentHover,
            borderWidth: 2,
            glowColor: new Color(p.AccentPrimary.R, p.AccentPrimary.G, p.AccentPrimary.B, 0.30f)));
        theme.SetColor("font_color", "GraphNodeTitleLabel", p.TextPrimary);

        // 17. Reusable Theme Type Variations (auto-retheme via Godot Theme propagation!)
        RegisterTypeVariations(theme, p, emptyFocus);

        return theme;
    }

    private static void RegisterTypeVariations(Theme theme, WorkspaceThemePalette p, StyleBoxFlat focusBox)
    {
        // Labels
        theme.SetTypeVariation(WorkspaceThemeVariations.SecondaryLabel, "Label");
        theme.SetColor("font_color", WorkspaceThemeVariations.SecondaryLabel, p.TextSecondary);

        theme.SetTypeVariation(WorkspaceThemeVariations.MutedLabel, "Label");
        theme.SetColor("font_color", WorkspaceThemeVariations.MutedLabel, p.TextMuted);

        theme.SetTypeVariation(WorkspaceThemeVariations.AccentLabel, "Label");
        theme.SetColor("font_color", WorkspaceThemeVariations.AccentLabel, p.AccentHover);

        theme.SetTypeVariation(WorkspaceThemeVariations.SectionHeaderLabel, "Label");
        theme.SetColor("font_color", WorkspaceThemeVariations.SectionHeaderLabel, p.AccentHover);

        theme.SetTypeVariation(WorkspaceThemeVariations.WarningLabel, "Label");
        theme.SetColor("font_color", WorkspaceThemeVariations.WarningLabel, p.SeverityWarning);

        theme.SetTypeVariation(WorkspaceThemeVariations.ErrorLabel, "Label");
        theme.SetColor("font_color", WorkspaceThemeVariations.ErrorLabel, p.SeverityError);

        theme.SetTypeVariation(WorkspaceThemeVariations.SuccessLabel, "Label");
        theme.SetColor("font_color", WorkspaceThemeVariations.SuccessLabel, p.SeveritySuccess);

        theme.SetTypeVariation(WorkspaceThemeVariations.InfoLabel, "Label");
        theme.SetColor("font_color", WorkspaceThemeVariations.InfoLabel, p.SeverityInfo);

        // Flat pill toolbar / dock header button
        var toolbarPressedBg = p.SurfaceHeader.Blend(p.PressedPill);
        var toolbarPressedText = p.IsLight
            ? p.AccentPrimary
            : PickContrastingColor(toolbarPressedBg, p.TextPrimary, p.TextOnAccent);
        theme.SetTypeVariation(WorkspaceThemeVariations.ToolbarButton, "Button");
        theme.SetStylebox("normal", WorkspaceThemeVariations.ToolbarButton, CreatePillBox(Colors.Transparent, cornerRadius: 5, padH: 7, padV: 3));
        theme.SetStylebox("hover", WorkspaceThemeVariations.ToolbarButton, CreatePillBox(p.HoverPill, cornerRadius: 5, padH: 7, padV: 3));
        theme.SetStylebox("pressed", WorkspaceThemeVariations.ToolbarButton, p.IsHighContrast
            ? CreateFlatBox(toolbarPressedBg, p.BorderAccent, borderWidth: 1, cornerRadius: 5, padH: 7, padV: 3)
            : CreatePillBox(p.PressedPill, cornerRadius: 5, padH: 7, padV: 3));
        theme.SetStylebox("hover_pressed", WorkspaceThemeVariations.ToolbarButton, p.IsHighContrast
            ? CreateFlatBox(toolbarPressedBg, p.BorderAccent, borderWidth: 1, cornerRadius: 5, padH: 7, padV: 3)
            : CreatePillBox(p.PressedPill, cornerRadius: 5, padH: 7, padV: 3));
        theme.SetStylebox("disabled", WorkspaceThemeVariations.ToolbarButton, CreatePillBox(Colors.Transparent, cornerRadius: 5, padH: 7, padV: 3));
        theme.SetStylebox("focus", WorkspaceThemeVariations.ToolbarButton, focusBox);
        theme.SetColor("font_color", WorkspaceThemeVariations.ToolbarButton, p.TextPrimary);
        theme.SetColor("font_hover_color", WorkspaceThemeVariations.ToolbarButton, p.TextPrimary);
        theme.SetColor("font_pressed_color", WorkspaceThemeVariations.ToolbarButton, toolbarPressedText);
        theme.SetColor("font_disabled_color", WorkspaceThemeVariations.ToolbarButton, p.TextMuted);

        // Primary Accent CTA button
        theme.SetTypeVariation(WorkspaceThemeVariations.AccentButton, "Button");
        theme.SetStylebox("normal", WorkspaceThemeVariations.AccentButton, CreateFlatBox(p.AccentPrimary, p.AccentPrimary, borderWidth: 1, cornerRadius: 5, padH: 10, padV: 4));
        theme.SetStylebox("hover", WorkspaceThemeVariations.AccentButton, CreateFlatBox(p.AccentHover, p.AccentHover, borderWidth: 1, cornerRadius: 5, padH: 10, padV: 4));
        theme.SetStylebox("pressed", WorkspaceThemeVariations.AccentButton, CreateFlatBox(p.AccentPrimary.Darkened(0.12f), p.AccentHover, borderWidth: 1, cornerRadius: 5, padH: 10, padV: 4));
        theme.SetStylebox("disabled", WorkspaceThemeVariations.AccentButton, CreateFlatBox(p.ButtonDisabled, p.BorderSubtle, borderWidth: 1, cornerRadius: 5, padH: 10, padV: 4));
        theme.SetStylebox("focus", WorkspaceThemeVariations.AccentButton, focusBox);
        theme.SetColor("font_color", WorkspaceThemeVariations.AccentButton, p.TextOnAccent);
        theme.SetColor("font_hover_color", WorkspaceThemeVariations.AccentButton, p.TextOnAccent);
        theme.SetColor("font_pressed_color", WorkspaceThemeVariations.AccentButton, p.TextOnAccent);
        theme.SetColor("font_disabled_color", WorkspaceThemeVariations.AccentButton, p.TextMuted);

        // Integrated window chrome buttons (Minimize / Maximize / Restore / Close)
        theme.SetTypeVariation(WorkspaceThemeVariations.WindowControlButton, "Button");
        theme.SetStylebox("normal", WorkspaceThemeVariations.WindowControlButton, CreatePillBox(Colors.Transparent, cornerRadius: 4, padH: 9, padV: 4));
        theme.SetStylebox("hover", WorkspaceThemeVariations.WindowControlButton, CreatePillBox(p.HoverPill, cornerRadius: 4, padH: 9, padV: 4));
        theme.SetStylebox("pressed", WorkspaceThemeVariations.WindowControlButton, CreatePillBox(p.PressedPill, cornerRadius: 4, padH: 9, padV: 4));
        theme.SetStylebox("disabled", WorkspaceThemeVariations.WindowControlButton, CreatePillBox(Colors.Transparent, cornerRadius: 4, padH: 9, padV: 4));
        theme.SetStylebox("focus", WorkspaceThemeVariations.WindowControlButton, new StyleBoxEmpty());
        theme.SetColor("icon_normal_color", WorkspaceThemeVariations.WindowControlButton, p.TextSecondary);
        theme.SetColor("icon_hover_color", WorkspaceThemeVariations.WindowControlButton, p.TextPrimary);
        theme.SetColor("icon_pressed_color", WorkspaceThemeVariations.WindowControlButton, p.TextPrimary);
        theme.SetColor("icon_disabled_color", WorkspaceThemeVariations.WindowControlButton, p.TextMuted);

        theme.SetTypeVariation(WorkspaceThemeVariations.WindowCloseButton, "Button");
        theme.SetStylebox("normal", WorkspaceThemeVariations.WindowCloseButton, CreatePillBox(Colors.Transparent, cornerRadius: 4, padH: 9, padV: 4));
        theme.SetStylebox("hover", WorkspaceThemeVariations.WindowCloseButton, CreatePillBox(p.SeverityError, cornerRadius: 4, padH: 9, padV: 4));
        theme.SetStylebox("pressed", WorkspaceThemeVariations.WindowCloseButton, CreatePillBox(p.SeverityError.Darkened(0.16f), cornerRadius: 4, padH: 9, padV: 4));
        theme.SetStylebox("disabled", WorkspaceThemeVariations.WindowCloseButton, CreatePillBox(Colors.Transparent, cornerRadius: 4, padH: 9, padV: 4));
        theme.SetStylebox("focus", WorkspaceThemeVariations.WindowCloseButton, new StyleBoxEmpty());
        theme.SetColor("icon_normal_color", WorkspaceThemeVariations.WindowCloseButton, p.TextSecondary);
        theme.SetColor("icon_hover_color", WorkspaceThemeVariations.WindowCloseButton, Colors.White);
        theme.SetColor("icon_pressed_color", WorkspaceThemeVariations.WindowCloseButton, Colors.White);
        theme.SetColor("icon_disabled_color", WorkspaceThemeVariations.WindowCloseButton, p.TextMuted);

        // Card / Header / TopBar / Transport / Warning Banner panels
        theme.SetTypeVariation(WorkspaceThemeVariations.CardPanel, "PanelContainer");
        theme.SetStylebox("panel", WorkspaceThemeVariations.CardPanel, CreateFlatBox(p.SurfaceElevated, p.BorderSubtle, borderWidth: 1, cornerRadius: 6, padH: 10, padV: 8));

        theme.SetTypeVariation(WorkspaceThemeVariations.HeaderPanel, "PanelContainer");
        var headerStyle = new StyleBoxFlat
        {
            BgColor = p.SurfaceHeader,
            BorderColor = p.BorderSubtle,
            BorderWidthBottom = 1,
            ContentMarginLeft = 6,
            ContentMarginRight = 4,
            ContentMarginTop = 3,
            ContentMarginBottom = 3
        };
        theme.SetStylebox("panel", WorkspaceThemeVariations.HeaderPanel, headerStyle);

        theme.SetTypeVariation(WorkspaceThemeVariations.TopBarPanel, "PanelContainer");
        var topBarStyle = new StyleBoxFlat
        {
            BgColor = p.SurfaceHeader,
            BorderColor = p.BorderSubtle,
            BorderWidthBottom = 1,
            ContentMarginLeft = 10,
            ContentMarginRight = 10,
            ContentMarginTop = 5,
            ContentMarginBottom = 5
        };
        theme.SetStylebox("panel", WorkspaceThemeVariations.TopBarPanel, topBarStyle);

        theme.SetTypeVariation(WorkspaceThemeVariations.TransportPanel, "PanelContainer");
        var transportStyle = new StyleBoxFlat
        {
            BgColor = p.SurfaceHeader,
            BorderColor = p.BorderSubtle,
            BorderWidthTop = 1,
            ContentMarginLeft = 10,
            ContentMarginRight = 10,
            ContentMarginTop = 6,
            ContentMarginBottom = 6
        };
        theme.SetStylebox("panel", WorkspaceThemeVariations.TransportPanel, transportStyle);

        theme.SetTypeVariation(WorkspaceThemeVariations.WarningBannerPanel, "PanelContainer");
        theme.SetStylebox("panel", WorkspaceThemeVariations.WarningBannerPanel, CreateFlatBox(p.WarningBannerBg, p.SeverityWarning, borderWidth: 1, cornerRadius: 6, padH: 12, padV: 8));
    }

    private static Color PickContrastingColor(Color background, Color candidateA, Color candidateB)
    {
        var bg = WorkspaceThemePalette.ToCoreColor(background);
        var ratioA = bg.ContrastRatio(WorkspaceThemePalette.ToCoreColor(candidateA));
        var ratioB = bg.ContrastRatio(WorkspaceThemePalette.ToCoreColor(candidateB));
        return ratioA >= ratioB ? candidateA : candidateB;
    }

    private static StyleBoxFlat CreateGraphNodeBodyBox(Color bg, Color border, int borderWidth, Color? glowColor) => new()
    {
        BgColor = bg,
        BorderColor = border,
        BorderWidthLeft = borderWidth,
        BorderWidthRight = borderWidth,
        BorderWidthTop = 0,
        BorderWidthBottom = borderWidth,
        CornerRadiusTopLeft = 0,
        CornerRadiusTopRight = 0,
        CornerRadiusBottomLeft = 6,
        CornerRadiusBottomRight = 6,
        ContentMarginLeft = 10,
        ContentMarginRight = 10,
        ContentMarginTop = 6,
        ContentMarginBottom = 7,
        ShadowColor = glowColor ?? Colors.Transparent,
        ShadowSize = glowColor.HasValue ? 4 : 0
    };

    private static StyleBoxFlat CreateGraphNodeTitleBox(Color bg, Color border, int borderWidth, Color? glowColor) => new()
    {
        BgColor = bg,
        BorderColor = border,
        BorderWidthLeft = borderWidth,
        BorderWidthRight = borderWidth,
        BorderWidthTop = borderWidth,
        BorderWidthBottom = 1,
        CornerRadiusTopLeft = 6,
        CornerRadiusTopRight = 6,
        CornerRadiusBottomLeft = 0,
        CornerRadiusBottomRight = 0,
        ContentMarginLeft = 10,
        ContentMarginRight = 10,
        ContentMarginTop = 5,
        ContentMarginBottom = 5,
        ShadowColor = glowColor ?? Colors.Transparent,
        ShadowSize = glowColor.HasValue ? 4 : 0
    };
}
