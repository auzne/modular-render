using System;
using System.Collections.Generic;
using Godot;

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
    public bool IsLight { get; init; }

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
}

/// <summary>
/// Central theme manager building a cohesive IntelliJ New UI / Blender-inspired Godot <see cref="Theme"/>
/// from the active <see cref="WorkspaceThemePalette"/>.
/// </summary>
public static class WorkspaceThemeManager
{
    public const string DarkThemeId = "dark";
    public const string LightThemeId = "light";

    private static readonly Dictionary<string, WorkspaceThemePalette> Palettes = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Theme> BuiltThemes = new(StringComparer.OrdinalIgnoreCase);

    private static string _activeThemeId = DarkThemeId;
    private static bool _initialized;

    public static event Action<WorkspaceThemePalette>? ThemeChanged;

    /// <summary>
    /// Refined built-in Dark theme inspired by JetBrains IntelliJ New UI (Islands / Dark) and Blender.
    /// </summary>
    public static WorkspaceThemePalette DarkPalette { get; } = new()
    {
        Id = DarkThemeId,
        DisplayNameKey = "theme.dark",
        DefaultDisplayName = "Dark Studio",
        IsLight = false,

        // Surface elevation stepping
        BackgroundBase = new Color(0.118f, 0.122f, 0.133f, 1f),      // #1E1F22
        SurfaceRail = new Color(0.169f, 0.176f, 0.188f, 1f),         // #2B2D30
        SurfacePanel = new Color(0.141f, 0.149f, 0.165f, 1f),        // #24262A
        SurfaceElevated = new Color(0.176f, 0.188f, 0.212f, 1f),     // #2D3036
        SurfaceHeader = new Color(0.169f, 0.176f, 0.188f, 1f),       // #2B2D30
        SurfaceInput = new Color(0.106f, 0.114f, 0.125f, 1f),        // #1B1D20
        SurfaceOverlayBackdrop = new Color(0.04f, 0.05f, 0.07f, 0.76f),
        ShadowColor = new Color(0f, 0f, 0f, 0.42f),

        // Controls & hover pills
        ButtonNormal = new Color(0.204f, 0.216f, 0.243f, 1f),        // #34373E
        ButtonHover = new Color(0.247f, 0.263f, 0.298f, 1f),         // #3F434C
        ButtonPressed = new Color(0.180f, 0.263f, 0.431f, 1f),       // #2E436E
        ButtonDisabled = new Color(0.157f, 0.165f, 0.184f, 0.72f),
        HoverPill = new Color(1f, 1f, 1f, 0.08f),
        PressedPill = new Color(0.208f, 0.455f, 0.941f, 0.28f),

        // Crisp 1px hairlines & focus rings
        BorderSubtle = new Color(0.224f, 0.231f, 0.251f, 1f),        // #393B40
        BorderStrong = new Color(0.306f, 0.318f, 0.345f, 1f),        // #4E5158
        BorderAccent = new Color(0.275f, 0.498f, 0.949f, 0.95f),     // #467FF2
        DividerSubtle = new Color(0.196f, 0.208f, 0.227f, 1f),       // #32353A

        // Typography
        TextPrimary = new Color(0.875f, 0.886f, 0.906f, 1f),         // #DFE2E7
        TextSecondary = new Color(0.659f, 0.682f, 0.741f, 1f),       // #A8AEBD
        TextMuted = new Color(0.478f, 0.498f, 0.533f, 1f),           // #7A7F88
        TextOnAccent = new Color(0.98f, 0.99f, 1.0f, 1f),

        // Accents & selection
        AccentPrimary = new Color(0.208f, 0.455f, 0.941f, 1f),       // #3574F0
        AccentHover = new Color(0.329f, 0.541f, 0.969f, 1f),         // #548AF7
        AccentSoft = new Color(0.208f, 0.455f, 0.941f, 0.22f),
        SelectionFill = new Color(0.208f, 0.455f, 0.941f, 0.24f),
        SelectionBorder = new Color(0.329f, 0.541f, 0.969f, 0.95f),

        // Semantic statuses
        SeverityError = new Color(0.969f, 0.329f, 0.392f, 1f),       // #F75464
        SeverityWarning = new Color(0.910f, 0.686f, 0.275f, 1f),     // #E8AF46
        SeverityInfo = new Color(0.337f, 0.659f, 0.961f, 1f),        // #56A8F5
        SeveritySuccess = new Color(0.373f, 0.722f, 0.478f, 1f),     // #5FB87A
        WarningBannerBg = new Color(0.227f, 0.180f, 0.086f, 1f),
        BadgeBackground = new Color(0.235f, 0.251f, 0.286f, 1f),

        // Slim scrollbars
        ScrollbarTrack = new Color(0f, 0f, 0f, 0f),
        ScrollbarThumb = new Color(0.42f, 0.44f, 0.49f, 0.52f),
        ScrollbarThumbHover = new Color(0.56f, 0.59f, 0.66f, 0.85f),

        // Drop guides & viewport HUD
        DropZoneFill = new Color(0.208f, 0.455f, 0.941f, 0.16f),
        DropZoneFillHover = new Color(0.208f, 0.455f, 0.941f, 0.34f),
        DropZoneBorder = new Color(0.329f, 0.541f, 0.969f, 0.72f),
        DropZoneBorderHover = new Color(0.45f, 0.68f, 1.0f, 0.98f),
        HudOverlayBg = new Color(0.118f, 0.125f, 0.145f, 0.90f),
        HudOverlayBorder = new Color(0.329f, 0.541f, 0.969f, 0.88f),

        // Canvases
        CanvasBackground = new Color(0.106f, 0.114f, 0.125f, 1f),    // #1B1D20
        CanvasGridMinor = new Color(0.224f, 0.235f, 0.263f, 0.30f),
        CanvasGridMajor = new Color(0.255f, 0.271f, 0.306f, 0.58f),

        // Timeline Sequencer
        TimelineRulerBg = new Color(0.157f, 0.165f, 0.184f, 1f),     // #282A2F
        TimelineRulerBorder = new Color(0.267f, 0.282f, 0.314f, 1f),
        TimelineRulerTickMajor = new Color(0.52f, 0.56f, 0.63f, 0.90f),
        TimelineRulerTickMinor = new Color(0.35f, 0.38f, 0.44f, 0.70f),
        TimelineRulerText = new Color(0.75f, 0.78f, 0.84f, 1f),
        TimelineRowEven = new Color(0f, 0f, 0f, 0f),
        TimelineRowOdd = new Color(1f, 1f, 1f, 0.025f),
        TimelinePlayhead = new Color(0.95f, 0.36f, 0.36f, 1f),
        TimelineEndMarker = new Color(0.91f, 0.65f, 0.27f, 0.72f),
        TimelineSelectionBorder = new Color(0.98f, 0.84f, 0.34f, 1f),
        TimelineCrossfadeBar = new Color(0.98f, 0.88f, 0.42f, 0.88f),
        TimelineDropFill = new Color(0.208f, 0.455f, 0.941f, 0.20f),
        TimelineDropBorder = new Color(0.38f, 0.72f, 1.0f, 0.92f),

        TimelineHeaderBgCamera = new Color(0.165f, 0.155f, 0.205f, 1f),
        TimelineHeaderBgEnvironment = new Color(0.180f, 0.172f, 0.145f, 1f),
        TimelineHeaderBgAudio = new Color(0.137f, 0.176f, 0.172f, 1f),
        TimelineHeaderBgScenery = new Color(0.137f, 0.180f, 0.157f, 1f),
        TimelineHeaderBgRagdoll = new Color(0.196f, 0.153f, 0.141f, 1f),
        TimelineHeaderBgTransform = new Color(0.137f, 0.176f, 0.216f, 1f),

        TimelineHeaderTextCamera = new Color(0.84f, 0.72f, 0.96f, 1f),
        TimelineHeaderTextEnvironment = new Color(0.94f, 0.82f, 0.48f, 1f),
        TimelineHeaderTextAudio = new Color(0.52f, 0.88f, 0.80f, 1f),
        TimelineHeaderTextScenery = new Color(0.52f, 0.88f, 0.66f, 1f),
        TimelineHeaderTextRagdoll = new Color(0.95f, 0.65f, 0.42f, 1f),
        TimelineHeaderTextTransform = new Color(0.52f, 0.82f, 0.96f, 1f),
        TimelineHeaderTextParts = new Color(0.50f, 0.84f, 0.80f, 1f),

        TimelineClipEnter = new Color(0.22f, 0.45f, 0.66f, 0.92f),
        TimelineClipMain = new Color(0.22f, 0.53f, 0.40f, 0.92f),
        TimelineClipExit = new Color(0.64f, 0.42f, 0.24f, 0.92f),
        TimelineClipBridge = new Color(0.47f, 0.33f, 0.68f, 0.92f),
        TimelineClipCamera = new Color(0.44f, 0.29f, 0.60f, 0.92f),
        TimelineClipCameraDisabled = new Color(0.26f, 0.25f, 0.30f, 0.72f),
        TimelineClipEnvironment = new Color(0.62f, 0.47f, 0.20f, 0.88f),
        TimelineClipAudio = new Color(0.18f, 0.47f, 0.44f, 0.90f),
        TimelineClipAudioMuted = new Color(0.23f, 0.26f, 0.27f, 0.72f),
        TimelineClipRagdoll = new Color(0.72f, 0.35f, 0.22f, 0.90f),
        TimelineClipRagdollDisabled = new Color(0.32f, 0.28f, 0.28f, 0.68f),
        TimelineClipCueBoth = new Color(0.24f, 0.48f, 0.56f, 0.92f),
        TimelineClipCuePhysics = new Color(0.25f, 0.52f, 0.40f, 0.92f),
        TimelineClipCueMesh = new Color(0.32f, 0.43f, 0.64f, 0.92f),
        TimelineClipTransformMove = new Color(0.22f, 0.46f, 0.70f, 0.92f),
        TimelineClipTransformRotate = new Color(0.25f, 0.52f, 0.38f, 0.92f),
        TimelineClipTransformScale = new Color(0.62f, 0.42f, 0.22f, 0.92f),
        TimelineClipTransformMulti = new Color(0.24f, 0.50f, 0.66f, 0.92f),
        TimelineLaneTintScenery = new Color(0.18f, 0.56f, 0.42f, 0.26f),
        TimelineLaneTintTransform = new Color(0.16f, 0.30f, 0.42f, 0.28f),
        TimelineLaneTintCues = new Color(0.16f, 0.30f, 0.32f, 0.28f),
        TimelineLaneTintRagdoll = new Color(0.34f, 0.18f, 0.14f, 0.28f),
        TimelineLaneTintEnvStylized = new Color(0.20f, 0.36f, 0.50f, 0.32f),
        TimelineLaneTintEnvPbr = new Color(0.40f, 0.30f, 0.16f, 0.32f),

        // Scene Flow Graph category accents
        GraphCategoryIdle = new Color(0.38f, 0.70f, 0.96f, 1f),
        GraphCategoryLocomotion = new Color(0.34f, 0.78f, 0.58f, 1f),
        GraphCategorySit = new Color(0.92f, 0.68f, 0.30f, 1f),
        GraphCategoryEmote = new Color(0.92f, 0.46f, 0.56f, 1f),
        GraphCategoryBridge = new Color(0.72f, 0.52f, 0.96f, 1f),
        GraphCategoryDefault = new Color(0.58f, 0.72f, 0.86f, 1f),
        GraphParamText = new Color(0.56f, 0.84f, 0.72f, 1f),

        // Compatibility Map canvas
        MapGroupBg = new Color(0.173f, 0.200f, 0.247f, 0.96f),
        MapGroupBridgeBg = new Color(0.255f, 0.196f, 0.345f, 0.96f),
        MapGroupSourceBg = new Color(0.176f, 0.345f, 0.529f, 0.98f),
        MapGroupHopBg = new Color(0.451f, 0.345f, 0.145f, 0.96f),
        MapGroupTargetBg = new Color(0.176f, 0.400f, 0.314f, 0.96f),
        MapGroupBodyBg = new Color(0.125f, 0.137f, 0.161f, 0.92f),
        MapSubNodeBg = new Color(0.161f, 0.180f, 0.216f, 0.96f),
        MapSubNodeHoverBg = new Color(0.224f, 0.255f, 0.314f, 0.98f),
        MapSubNodeSelectedBg = new Color(0.188f, 0.369f, 0.569f, 0.98f),
        MapEdgeDefault = new Color(0.46f, 0.52f, 0.60f, 0.38f),
        MapEdgeParent = new Color(0.36f, 0.62f, 0.86f, 0.50f),
        MapEdgeDirect = new Color(0.36f, 0.86f, 0.70f, 0.90f),
        MapEdgeWarning = new Color(0.93f, 0.64f, 0.26f, 0.82f),
        MapEdgeRoute = new Color(0.98f, 0.82f, 0.30f, 0.98f)
    };

    /// <summary>
    /// Built-in Light theme inspired by JetBrains IntelliJ Light New UI and Blender.
    /// </summary>
    public static WorkspaceThemePalette LightPalette { get; } = new()
    {
        Id = LightThemeId,
        DisplayNameKey = "theme.light",
        DefaultDisplayName = "Light Studio",
        IsLight = true,

        // Surface elevation stepping (soft neutral cool-gray chrome -> crisp white elevated cards/inputs)
        BackgroundBase = new Color(0.918f, 0.925f, 0.941f, 1f),      // #EAECEF
        SurfaceRail = new Color(0.957f, 0.961f, 0.973f, 1f),         // #F4F5F8
        SurfacePanel = new Color(0.969f, 0.973f, 0.980f, 1f),        // #F7F8FA
        SurfaceElevated = new Color(1.000f, 1.000f, 1.000f, 1f),     // #FFFFFF
        SurfaceHeader = new Color(0.941f, 0.945f, 0.961f, 1f),       // #F0F1F5
        SurfaceInput = new Color(1.000f, 1.000f, 1.000f, 1f),        // #FFFFFF
        SurfaceOverlayBackdrop = new Color(0.10f, 0.12f, 0.16f, 0.44f),
        ShadowColor = new Color(0.08f, 0.11f, 0.18f, 0.16f),

        // Controls & hover pills
        ButtonNormal = new Color(1.000f, 1.000f, 1.000f, 1f),        // #FFFFFF
        ButtonHover = new Color(0.937f, 0.945f, 0.965f, 1f),         // #EFF1F6
        ButtonPressed = new Color(0.831f, 0.886f, 0.996f, 1f),       // #D4E2FE
        ButtonDisabled = new Color(0.945f, 0.949f, 0.961f, 0.85f),
        HoverPill = new Color(0.10f, 0.14f, 0.24f, 0.065f),
        PressedPill = new Color(0.208f, 0.455f, 0.941f, 0.17f),

        // Crisp 1px hairlines (#D3D5DB-style) & calm focus ring
        BorderSubtle = new Color(0.827f, 0.835f, 0.859f, 1f),        // #D3D5DB
        BorderStrong = new Color(0.714f, 0.733f, 0.776f, 1f),        // #B6BBC6
        BorderAccent = new Color(0.208f, 0.455f, 0.941f, 0.95f),     // #3574F0
        DividerSubtle = new Color(0.867f, 0.875f, 0.898f, 1f),       // #DDDFE5

        // Typography (high-contrast dark slate)
        TextPrimary = new Color(0.114f, 0.125f, 0.149f, 1f),         // #1D2026
        TextSecondary = new Color(0.302f, 0.325f, 0.380f, 1f),       // #4D5361
        TextMuted = new Color(0.455f, 0.482f, 0.541f, 1f),           // #747B8A
        TextOnAccent = new Color(1.00f, 1.00f, 1.00f, 1f),

        // Accents & selection
        AccentPrimary = new Color(0.208f, 0.455f, 0.941f, 1f),       // #3574F0
        AccentHover = new Color(0.141f, 0.373f, 0.839f, 1f),         // #245FD6
        AccentSoft = new Color(0.208f, 0.455f, 0.941f, 0.13f),
        SelectionFill = new Color(0.208f, 0.455f, 0.941f, 0.16f),
        SelectionBorder = new Color(0.208f, 0.455f, 0.941f, 0.95f),

        // Legible high-contrast semantic statuses
        SeverityError = new Color(0.788f, 0.165f, 0.216f, 1f),       // #C92A37
        SeverityWarning = new Color(0.659f, 0.408f, 0.000f, 1f),     // #A86800
        SeverityInfo = new Color(0.106f, 0.431f, 0.761f, 1f),        // #1B6EC2
        SeveritySuccess = new Color(0.122f, 0.478f, 0.243f, 1f),     // #1F7A3E
        WarningBannerBg = new Color(1.000f, 0.961f, 0.871f, 1f),     // #FFF5DE
        BadgeBackground = new Color(0.898f, 0.910f, 0.933f, 1f),

        // Slim scrollbars
        ScrollbarTrack = new Color(0f, 0f, 0f, 0f),
        ScrollbarThumb = new Color(0.45f, 0.48f, 0.55f, 0.38f),
        ScrollbarThumbHover = new Color(0.32f, 0.36f, 0.44f, 0.68f),

        // Drop guides & viewport HUD
        DropZoneFill = new Color(0.208f, 0.455f, 0.941f, 0.12f),
        DropZoneFillHover = new Color(0.208f, 0.455f, 0.941f, 0.26f),
        DropZoneBorder = new Color(0.208f, 0.455f, 0.941f, 0.68f),
        DropZoneBorderHover = new Color(0.141f, 0.373f, 0.839f, 0.98f),
        HudOverlayBg = new Color(0.988f, 0.992f, 1.000f, 0.94f),
        HudOverlayBorder = new Color(0.208f, 0.455f, 0.941f, 0.88f),

        // Custom Canvases
        CanvasBackground = new Color(0.937f, 0.945f, 0.961f, 1f),    // #EFF1F5
        CanvasGridMinor = new Color(0.710f, 0.737f, 0.792f, 0.40f),
        CanvasGridMajor = new Color(0.588f, 0.624f, 0.698f, 0.56f),

        // Timeline Sequencer
        TimelineRulerBg = new Color(0.898f, 0.910f, 0.933f, 1f),     // #E5E8EE
        TimelineRulerBorder = new Color(0.769f, 0.788f, 0.827f, 1f),
        TimelineRulerTickMajor = new Color(0.36f, 0.39f, 0.45f, 0.90f),
        TimelineRulerTickMinor = new Color(0.55f, 0.58f, 0.65f, 0.72f),
        TimelineRulerText = new Color(0.22f, 0.24f, 0.29f, 1f),
        TimelineRowEven = new Color(1.00f, 1.00f, 1.00f, 0.38f),
        TimelineRowOdd = new Color(0.84f, 0.86f, 0.91f, 0.24f),
        TimelinePlayhead = new Color(0.863f, 0.208f, 0.271f, 1f),    // #DC3545
        TimelineEndMarker = new Color(0.78f, 0.47f, 0.06f, 0.82f),
        TimelineSelectionBorder = new Color(0.87f, 0.53f, 0.00f, 1f),
        TimelineCrossfadeBar = new Color(0.94f, 0.70f, 0.14f, 0.92f),
        TimelineDropFill = new Color(0.208f, 0.455f, 0.941f, 0.15f),
        TimelineDropBorder = new Color(0.141f, 0.373f, 0.839f, 0.95f),

        TimelineHeaderBgCamera = new Color(0.937f, 0.918f, 0.973f, 1f),
        TimelineHeaderBgEnvironment = new Color(0.973f, 0.953f, 0.894f, 1f),
        TimelineHeaderBgAudio = new Color(0.902f, 0.957f, 0.949f, 1f),
        TimelineHeaderBgScenery = new Color(0.906f, 0.961f, 0.925f, 1f),
        TimelineHeaderBgRagdoll = new Color(0.976f, 0.925f, 0.910f, 1f),
        TimelineHeaderBgTransform = new Color(0.902f, 0.945f, 0.980f, 1f),

        TimelineHeaderTextCamera = new Color(0.38f, 0.21f, 0.62f, 1f),
        TimelineHeaderTextEnvironment = new Color(0.55f, 0.36f, 0.04f, 1f),
        TimelineHeaderTextAudio = new Color(0.08f, 0.43f, 0.39f, 1f),
        TimelineHeaderTextScenery = new Color(0.11f, 0.45f, 0.27f, 1f),
        TimelineHeaderTextRagdoll = new Color(0.65f, 0.24f, 0.11f, 1f),
        TimelineHeaderTextTransform = new Color(0.10f, 0.38f, 0.62f, 1f),
        TimelineHeaderTextParts = new Color(0.08f, 0.44f, 0.42f, 1f),

        TimelineClipEnter = new Color(0.18f, 0.46f, 0.72f, 0.94f),
        TimelineClipMain = new Color(0.18f, 0.54f, 0.38f, 0.94f),
        TimelineClipExit = new Color(0.72f, 0.43f, 0.18f, 0.94f),
        TimelineClipBridge = new Color(0.49f, 0.32f, 0.74f, 0.94f),
        TimelineClipCamera = new Color(0.46f, 0.29f, 0.66f, 0.94f),
        TimelineClipCameraDisabled = new Color(0.62f, 0.61f, 0.67f, 0.80f),
        TimelineClipEnvironment = new Color(0.72f, 0.50f, 0.12f, 0.92f),
        TimelineClipAudio = new Color(0.14f, 0.50f, 0.46f, 0.92f),
        TimelineClipAudioMuted = new Color(0.60f, 0.64f, 0.65f, 0.80f),
        TimelineClipRagdoll = new Color(0.76f, 0.33f, 0.19f, 0.94f),
        TimelineClipRagdollDisabled = new Color(0.65f, 0.60f, 0.60f, 0.78f),
        TimelineClipCueBoth = new Color(0.19f, 0.48f, 0.58f, 0.94f),
        TimelineClipCuePhysics = new Color(0.20f, 0.54f, 0.39f, 0.94f),
        TimelineClipCueMesh = new Color(0.29f, 0.42f, 0.68f, 0.94f),
        TimelineClipTransformMove = new Color(0.19f, 0.46f, 0.74f, 0.94f),
        TimelineClipTransformRotate = new Color(0.20f, 0.54f, 0.36f, 0.94f),
        TimelineClipTransformScale = new Color(0.70f, 0.43f, 0.18f, 0.94f),
        TimelineClipTransformMulti = new Color(0.20f, 0.51f, 0.68f, 0.94f),
        TimelineLaneTintScenery = new Color(0.15f, 0.58f, 0.38f, 0.14f),
        TimelineLaneTintTransform = new Color(0.16f, 0.45f, 0.75f, 0.13f),
        TimelineLaneTintCues = new Color(0.13f, 0.50f, 0.50f, 0.13f),
        TimelineLaneTintRagdoll = new Color(0.76f, 0.32f, 0.18f, 0.14f),
        TimelineLaneTintEnvStylized = new Color(0.18f, 0.48f, 0.74f, 0.15f),
        TimelineLaneTintEnvPbr = new Color(0.74f, 0.50f, 0.14f, 0.15f),

        // Scene Flow Graph category accents (vibrant yet balanced on light cards)
        GraphCategoryIdle = new Color(0.16f, 0.52f, 0.84f, 1f),
        GraphCategoryLocomotion = new Color(0.14f, 0.58f, 0.38f, 1f),
        GraphCategorySit = new Color(0.80f, 0.48f, 0.10f, 1f),
        GraphCategoryEmote = new Color(0.82f, 0.25f, 0.39f, 1f),
        GraphCategoryBridge = new Color(0.54f, 0.31f, 0.82f, 1f),
        GraphCategoryDefault = new Color(0.32f, 0.48f, 0.66f, 1f),
        GraphParamText = new Color(0.12f, 0.48f, 0.34f, 1f),

        // Compatibility Map canvas
        MapGroupBg = new Color(0.99f, 0.99f, 1.00f, 0.98f),
        MapGroupBridgeBg = new Color(0.94f, 0.90f, 0.99f, 0.98f),
        MapGroupSourceBg = new Color(0.21f, 0.45f, 0.88f, 0.98f),
        MapGroupHopBg = new Color(0.78f, 0.52f, 0.10f, 0.96f),
        MapGroupTargetBg = new Color(0.15f, 0.54f, 0.36f, 0.96f),
        MapGroupBodyBg = new Color(0.965f, 0.973f, 0.988f, 0.95f),
        MapSubNodeBg = new Color(1.00f, 1.00f, 1.00f, 0.98f),
        MapSubNodeHoverBg = new Color(0.91f, 0.94f, 0.99f, 0.98f),
        MapSubNodeSelectedBg = new Color(0.21f, 0.45f, 0.88f, 0.98f),
        MapEdgeDefault = new Color(0.45f, 0.50f, 0.59f, 0.48f),
        MapEdgeParent = new Color(0.18f, 0.48f, 0.82f, 0.64f),
        MapEdgeDirect = new Color(0.12f, 0.58f, 0.40f, 0.92f),
        MapEdgeWarning = new Color(0.80f, 0.45f, 0.08f, 0.88f),
        MapEdgeRoute = new Color(0.86f, 0.54f, 0.04f, 0.98f)
    };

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
            return Palettes.TryGetValue(_activeThemeId, out var p) ? p : DarkPalette;
        }
    }

    public static Theme CurrentTheme
    {
        get
        {
            EnsureInitialized();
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
            return Palettes.Values;
        }
    }

    public static void RegisterTheme(WorkspaceThemePalette palette)
    {
        ArgumentNullException.ThrowIfNull(palette);
        EnsureInitialized();
        Palettes[palette.Id] = palette;
        BuiltThemes.Remove(palette.Id);
    }

    public static bool SetTheme(string themeId, Control? rootControl = null)
    {
        EnsureInitialized();
        if (string.IsNullOrWhiteSpace(themeId) || !Palettes.ContainsKey(themeId.Trim()))
            return false;

        _activeThemeId = themeId.Trim();
        RenderingServer.SetDefaultClearColor(CurrentPalette.BackgroundBase);
        if (rootControl is not null)
            rootControl.Theme = CurrentTheme;

        ThemeChanged?.Invoke(CurrentPalette);
        return true;
    }

    public static void ApplyTo(Control rootControl)
    {
        ArgumentNullException.ThrowIfNull(rootControl);
        EnsureInitialized();
        RenderingServer.SetDefaultClearColor(CurrentPalette.BackgroundBase);
        rootControl.Theme = CurrentTheme;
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
        Palettes[DarkPalette.Id] = DarkPalette;
        Palettes[LightPalette.Id] = LightPalette;
    }

    private static Theme BuildGodotTheme(WorkspaceThemePalette p)
    {
        var theme = new Theme();
        var emptyFocus = CreateFocusBox(p.BorderAccent, cornerRadius: 5, borderWidth: 1);
        var noBox = new StyleBoxEmpty();

        // 1. Base Panels & Chrome
        theme.SetStylebox("panel", "PanelContainer", CreateFlatBox(p.SurfacePanel, p.BorderSubtle, borderWidth: 1, cornerRadius: 4, padH: 6, padV: 5));
        theme.SetStylebox("panel", "Panel", CreateFlatBox(p.SurfacePanel, p.BorderSubtle, borderWidth: 1, cornerRadius: 4, padH: 6, padV: 5));

        // 2. Buttons (IntelliJ New UI 5px radius, crisp 1px hairline, calm focus outline)
        var btnNormal = CreateFlatBox(p.ButtonNormal, p.BorderSubtle, borderWidth: 1, cornerRadius: 5, padH: 9, padV: 4);
        var btnHover = CreateFlatBox(p.ButtonHover, p.BorderStrong, borderWidth: 1, cornerRadius: 5, padH: 9, padV: 4);
        var btnPressed = CreateFlatBox(p.ButtonPressed, p.BorderAccent, borderWidth: 1, cornerRadius: 5, padH: 9, padV: 4);
        var btnDisabled = CreateFlatBox(p.ButtonDisabled, p.BorderSubtle, borderWidth: 1, cornerRadius: 5, padH: 9, padV: 4);

        theme.SetStylebox("normal", "Button", btnNormal);
        theme.SetStylebox("hover", "Button", btnHover);
        theme.SetStylebox("pressed", "Button", btnPressed);
        theme.SetStylebox("hover_pressed", "Button", btnPressed);
        theme.SetStylebox("disabled", "Button", btnDisabled);
        theme.SetStylebox("focus", "Button", emptyFocus);
        theme.SetColor("font_color", "Button", p.TextPrimary);
        theme.SetColor("font_hover_color", "Button", p.TextPrimary);
        theme.SetColor("font_pressed_color", "Button", p.IsLight ? p.TextPrimary : p.TextOnAccent);
        theme.SetColor("font_hover_pressed_color", "Button", p.IsLight ? p.TextPrimary : p.TextOnAccent);
        theme.SetColor("font_focus_color", "Button", p.TextPrimary);
        theme.SetColor("font_disabled_color", "Button", p.TextMuted);
        theme.SetColor("icon_normal_color", "Button", p.TextPrimary);
        theme.SetColor("icon_hover_color", "Button", p.TextPrimary);
        theme.SetColor("icon_pressed_color", "Button", p.IsLight ? p.AccentPrimary : p.TextOnAccent);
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
        theme.SetColor("font_pressed_color", "OptionButton", p.IsLight ? p.TextPrimary : p.TextOnAccent);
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
        var inputFocus = CreateFlatBox(p.SurfaceInput, p.BorderAccent, borderWidth: 1, cornerRadius: 5, padH: 8, padV: 4);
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
        theme.SetTypeVariation(WorkspaceThemeVariations.ToolbarButton, "Button");
        theme.SetStylebox("normal", WorkspaceThemeVariations.ToolbarButton, CreatePillBox(Colors.Transparent, cornerRadius: 5, padH: 7, padV: 3));
        theme.SetStylebox("hover", WorkspaceThemeVariations.ToolbarButton, CreatePillBox(p.HoverPill, cornerRadius: 5, padH: 7, padV: 3));
        theme.SetStylebox("pressed", WorkspaceThemeVariations.ToolbarButton, CreatePillBox(p.PressedPill, cornerRadius: 5, padH: 7, padV: 3));
        theme.SetStylebox("hover_pressed", WorkspaceThemeVariations.ToolbarButton, CreatePillBox(p.PressedPill, cornerRadius: 5, padH: 7, padV: 3));
        theme.SetStylebox("disabled", WorkspaceThemeVariations.ToolbarButton, CreatePillBox(Colors.Transparent, cornerRadius: 5, padH: 7, padV: 3));
        theme.SetStylebox("focus", WorkspaceThemeVariations.ToolbarButton, focusBox);
        theme.SetColor("font_color", WorkspaceThemeVariations.ToolbarButton, p.TextPrimary);
        theme.SetColor("font_hover_color", WorkspaceThemeVariations.ToolbarButton, p.TextPrimary);
        theme.SetColor("font_pressed_color", WorkspaceThemeVariations.ToolbarButton, p.IsLight ? p.AccentPrimary : p.TextOnAccent);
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
