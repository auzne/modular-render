using System;
using System.Collections.Generic;
using ModularRender.Core.Abstractions;
using ModularRender.Core.Interactions;
using ModularRender.Core.Physics;
using ModularRender.Core.SceneGraph;
using ModularRender.Core.Timeline;

namespace ModularRender.Core.Packaging;

/// <summary>
/// Curated zero-external-asset built-in Scene Prefabs, Shot Presets, and Character Pose Presets
/// shipped directly inside the Asset Browser's Prefabs tab.
/// </summary>
public static class BuiltInScenePrefabs
{
    private static readonly IReadOnlyList<ScenePrefabDocument> Catalog = BuildCatalog();

    public static IReadOnlyList<ScenePrefabDocument> All => Catalog;

    public static ScenePrefabDocument? TryGetById(string? prefabId)
    {
        if (string.IsNullOrWhiteSpace(prefabId))
            return null;

        for (var i = 0; i < Catalog.Count; i++)
        {
            if (string.Equals(Catalog[i].PrefabId, prefabId, StringComparison.Ordinal))
                return Catalog[i];
        }

        return null;
    }

    private static IReadOnlyList<ScenePrefabDocument> BuildCatalog() =>
    [
        // --- Scene Layouts (Lighting + Camera + Prop Bundles) ---
        new ScenePrefabDocument
        {
            PrefabId = "builtin_prefab_studio_3pt",
            Name = "Three-Point Portrait Studio",
            Description = "Balanced Soft Studio PBR lighting with warm key softbox, cool fill softbox, crisp back-rim spotlight, and medium + close-up portrait camera cuts.",
            Kind = ScenePrefabKind.SceneLayout,
            Category = "Studio",
            Tags = ["studio", "lighting", "three-point", "portrait", "pbr"],
            IsBuiltIn = true,
            SceneLayout = new SceneLayoutPrefabPayload
            {
                IncludeEnvironment = true,
                EnvironmentTrack = new EnvironmentTrack
                {
                    DefaultPreset = LookbookPresetId.SoftStudioPbr
                },
                IncludeLights = true,
                Lights =
                [
                    SceneLight.CreatePreset("light_key_softbox", SceneLightKind.Area, new SceneVec3(2.2f, 2.5f, 2.2f), "Key Softbox") with
                    {
                        Transform = new SceneTransform(new SceneVec3(2.2f, 2.5f, 2.2f), yawDegrees: 42f, scale: 1f, pitchDegrees: -26f),
                        Color = new SceneColor(1.0f, 0.95f, 0.88f, 1.0f),
                        Energy = 3.8f,
                        AreaWidth = 1.8f,
                        AreaHeight = 1.2f
                    },
                    SceneLight.CreatePreset("light_fill_softbox", SceneLightKind.Area, new SceneVec3(-2.5f, 2.0f, 1.9f), "Cool Fill Softbox") with
                    {
                        Transform = new SceneTransform(new SceneVec3(-2.5f, 2.0f, 1.9f), yawDegrees: -48f, scale: 1f, pitchDegrees: -16f),
                        Color = new SceneColor(0.84f, 0.92f, 1.0f, 1.0f),
                        Energy = 1.8f,
                        CastShadows = false,
                        AreaWidth = 2.0f,
                        AreaHeight = 1.4f
                    },
                    SceneLight.CreatePreset("light_rim_spot", SceneLightKind.Spot, new SceneVec3(-1.4f, 2.9f, -2.3f), "Back Rim Spot") with
                    {
                        Transform = new SceneTransform(new SceneVec3(-1.4f, 2.9f, -2.3f), yawDegrees: -148f, scale: 1f, pitchDegrees: -32f),
                        Color = new SceneColor(0.95f, 0.98f, 1.0f, 1.0f),
                        Energy = 5.0f,
                        SpotAngleDegrees = 32f
                    }
                ],
                IncludeCamera = true,
                CameraShots =
                [
                    new CameraShot
                    {
                        ShotId = "shot_medium",
                        Label = "Medium Tracking",
                        StartTime = 0f,
                        DurationSeconds = 3.5f,
                        Preset = DirectorShotPreset.MediumTracking,
                        TargetBone = HumanoidBone.Chest,
                        Framing = FramingRuleOfThirds.Center,
                        FovDegreesOverride = 44f
                    },
                    new CameraShot
                    {
                        ShotId = "shot_portrait",
                        Label = "Close-Up Portrait",
                        StartTime = 3.5f,
                        DurationSeconds = 3.5f,
                        Preset = DirectorShotPreset.CloseUpPortrait,
                        TargetBone = HumanoidBone.Head,
                        Framing = FramingRuleOfThirds.LeftThird,
                        FovDegreesOverride = 36f,
                        DepthOfFieldEnabled = true
                    }
                ]
            }
        },
        new ScenePrefabDocument
        {
            PrefabId = "builtin_prefab_cozy_lounge",
            Name = "Cozy Lounge Interview",
            Description = "Golden Hour Rim studio look with a deformable plush couch, accent chair, coffee table, warm practical lamp, softbox key light, and establishing + over-the-shoulder shots.",
            Kind = ScenePrefabKind.SceneLayout,
            Category = "Interior",
            Tags = ["lounge", "couch", "chair", "interview", "golden-hour", "furniture"],
            IsBuiltIn = true,
            SceneLayout = new SceneLayoutPrefabPayload
            {
                IncludeEnvironment = true,
                EnvironmentTrack = new EnvironmentTrack
                {
                    DefaultPreset = LookbookPresetId.GoldenHourRim
                },
                IncludeLights = true,
                Lights =
                [
                    SceneLight.CreatePreset("light_warm_lamp", SceneLightKind.Point, new SceneVec3(1.9f, 1.65f, -0.7f), "Warm Floor Lamp") with
                    {
                        Color = new SceneColor(1.0f, 0.84f, 0.62f, 1.0f),
                        Energy = 2.8f,
                        Range = 9.0f
                    },
                    SceneLight.CreatePreset("light_window_key", SceneLightKind.Area, new SceneVec3(-2.6f, 2.4f, 2.2f), "Window Softbox") with
                    {
                        Transform = new SceneTransform(new SceneVec3(-2.6f, 2.4f, 2.2f), yawDegrees: -46f, scale: 1f, pitchDegrees: -22f),
                        Color = new SceneColor(1.0f, 0.92f, 0.80f, 1.0f),
                        Energy = 3.4f,
                        AreaWidth = 2.2f,
                        AreaHeight = 1.6f
                    }
                ],
                IncludeProps = true,
                Props =
                [
                    SceneProp.CreatePreset("prop_lounge_couch", ScenePropKind.Couch, new SceneTransform(new SceneVec3(0f, 0f, -1.15f), yawDegrees: 0f, scale: 1.0f), "Plush Lounge Couch"),
                    SceneProp.CreatePreset("prop_coffee_table", ScenePropKind.Table, new SceneTransform(new SceneVec3(0f, 0f, 0.35f), yawDegrees: 0f, scale: 0.78f), "Coffee Table"),
                    SceneProp.CreatePreset("prop_accent_chair", ScenePropKind.Chair, new SceneTransform(new SceneVec3(1.65f, 0f, 0.15f), yawDegrees: -58f, scale: 1.0f), "Accent Chair")
                ],
                IncludeCamera = true,
                CameraShots =
                [
                    new CameraShot
                    {
                        ShotId = "shot_lounge_wide",
                        Label = "Lounge Wide",
                        StartTime = 0f,
                        DurationSeconds = 4.0f,
                        Preset = DirectorShotPreset.EstablishingWide,
                        TargetBone = HumanoidBone.Chest,
                        FovDegreesOverride = 48f
                    },
                    new CameraShot
                    {
                        ShotId = "shot_lounge_ots",
                        Label = "Interview OTS",
                        StartTime = 4.0f,
                        DurationSeconds = 4.0f,
                        Preset = DirectorShotPreset.OverTheShoulder,
                        TargetBone = HumanoidBone.Head,
                        Framing = FramingRuleOfThirds.RightThird,
                        FovDegreesOverride = 40f,
                        DepthOfFieldEnabled = true
                    }
                ]
            }
        },
        new ScenePrefabDocument
        {
            PrefabId = "builtin_prefab_noir_stage",
            Name = "Dramatic Noir Spotlight",
            Description = "High-Contrast Noir mood with an overhead dramatic spotlight, subtle cyan back-rim spot, bar stool centerpiece, and slow Hero Orbit camera.",
            Kind = ScenePrefabKind.SceneLayout,
            Category = "Cinematic",
            Tags = ["noir", "dramatic", "spotlight", "monochrome", "orbit"],
            IsBuiltIn = true,
            SceneLayout = new SceneLayoutPrefabPayload
            {
                IncludeEnvironment = true,
                EnvironmentTrack = new EnvironmentTrack
                {
                    DefaultPreset = LookbookPresetId.HighContrastNoir
                },
                IncludeLights = true,
                Lights =
                [
                    SceneLight.CreatePreset("light_noir_top", SceneLightKind.Spot, new SceneVec3(0.55f, 3.8f, 0.9f), "Overhead Key Spot") with
                    {
                        Transform = new SceneTransform(new SceneVec3(0.55f, 3.8f, 0.9f), yawDegrees: 24f, scale: 1f, pitchDegrees: -72f),
                        Color = new SceneColor(1.0f, 0.97f, 0.92f, 1.0f),
                        Energy = 7.2f,
                        Range = 16.0f,
                        SpotAngleDegrees = 28f,
                        SpotAttenuation = 1.6f
                    },
                    SceneLight.CreatePreset("light_noir_rim", SceneLightKind.Spot, new SceneVec3(-1.8f, 2.3f, -2.4f), "Edge Rim Spot") with
                    {
                        Transform = new SceneTransform(new SceneVec3(-1.8f, 2.3f, -2.4f), yawDegrees: -144f, scale: 1f, pitchDegrees: -24f),
                        Color = new SceneColor(0.70f, 0.84f, 1.0f, 1.0f),
                        Energy = 4.2f,
                        SpotAngleDegrees = 36f
                    }
                ],
                IncludeProps = true,
                Props =
                [
                    SceneProp.CreatePreset("prop_noir_stool", ScenePropKind.Stool, new SceneTransform(new SceneVec3(0f, 0f, -0.35f), yawDegrees: 0f, scale: 1.0f), "Stage Stool")
                ],
                IncludeCamera = true,
                CameraShots =
                [
                    new CameraShot
                    {
                        ShotId = "shot_noir_orbit",
                        Label = "Noir Hero Orbit",
                        StartTime = 0f,
                        DurationSeconds = 5.0f,
                        Preset = DirectorShotPreset.HeroOrbit,
                        TargetBone = HumanoidBone.Chest,
                        OrbitSpeedDegreesPerSecond = 22f,
                        FovDegreesOverride = 38f,
                        DepthOfFieldEnabled = true
                    }
                ]
            }
        },
        new ScenePrefabDocument
        {
            PrefabId = "builtin_prefab_anime_reflection",
            Name = "Anime Cel Reflection Stage",
            Description = "Stylized Anime Cel + Ink Outlines preset with an interactive stylized water reflection pool, bright key softbox, and wide + hero orbit shots.",
            Kind = ScenePrefabKind.SceneLayout,
            Category = "Stylized",
            Tags = ["anime", "cel", "stylized", "water", "reflection", "pool"],
            IsBuiltIn = true,
            SceneLayout = new SceneLayoutPrefabPayload
            {
                IncludeEnvironment = true,
                EnvironmentTrack = new EnvironmentTrack
                {
                    DefaultPreset = LookbookPresetId.AnimeCelInkOutlines
                },
                IncludeLights = true,
                Lights =
                [
                    SceneLight.CreatePreset("light_cel_key", SceneLightKind.Area, new SceneVec3(2.4f, 3.0f, 2.6f), "Cel Key Softbox") with
                    {
                        Transform = new SceneTransform(new SceneVec3(2.4f, 3.0f, 2.6f), yawDegrees: 40f, scale: 1f, pitchDegrees: -32f),
                        Color = new SceneColor(1.0f, 0.98f, 0.94f, 1.0f),
                        Energy = 3.2f,
                        AreaWidth = 2.0f,
                        AreaHeight = 1.4f
                    }
                ],
                IncludeProps = true,
                Props =
                [
                    SceneProp.CreateLiquidSurface(
                        "prop_anime_pool",
                        LiquidSurfacePreset.StylizedAnimeWater,
                        new SceneTransform(new SceneVec3(0f, 0.02f, 0f), yawDegrees: 0f, scale: 1.0f),
                        "Reflection Pool")
                ],
                IncludeCamera = true,
                CameraShots =
                [
                    new CameraShot
                    {
                        ShotId = "shot_cel_wide",
                        Label = "Reflection Establishing",
                        StartTime = 0f,
                        DurationSeconds = 3.0f,
                        Preset = DirectorShotPreset.EstablishingWide,
                        TargetBone = HumanoidBone.Chest,
                        FovDegreesOverride = 46f
                    },
                    new CameraShot
                    {
                        ShotId = "shot_cel_orbit",
                        Label = "Stylized Orbit",
                        StartTime = 3.0f,
                        DurationSeconds = 4.0f,
                        Preset = DirectorShotPreset.HeroOrbit,
                        TargetBone = HumanoidBone.Chest,
                        OrbitSpeedDegreesPerSecond = 26f,
                        FovDegreesOverride = 42f
                    }
                ]
            }
        },
        new ScenePrefabDocument
        {
            PrefabId = "builtin_prefab_bedroom_set",
            Name = "Soft Bedroom Relaxation Set",
            Description = "Deformable studio bed and memory-foam floor cushion lit by a warm bedside point lamp and soft cool window fill.",
            Kind = ScenePrefabKind.SceneLayout,
            Category = "Interior",
            Tags = ["bedroom", "bed", "cushion", "deformable", "interior"],
            IsBuiltIn = true,
            SceneLayout = new SceneLayoutPrefabPayload
            {
                IncludeEnvironment = true,
                EnvironmentTrack = new EnvironmentTrack
                {
                    DefaultPreset = LookbookPresetId.SoftStudioPbr
                },
                IncludeLights = true,
                Lights =
                [
                    SceneLight.CreatePreset("light_bedside", SceneLightKind.Point, new SceneVec3(-1.45f, 1.15f, -1.2f), "Bedside Lamp") with
                    {
                        Color = new SceneColor(1.0f, 0.85f, 0.64f, 1.0f),
                        Energy = 2.4f,
                        Range = 8.0f
                    },
                    SceneLight.CreatePreset("light_moon_window", SceneLightKind.Area, new SceneVec3(2.8f, 2.5f, 1.4f), "Window Fill") with
                    {
                        Transform = new SceneTransform(new SceneVec3(2.8f, 2.5f, 1.4f), yawDegrees: 62f, scale: 1f, pitchDegrees: -24f),
                        Color = new SceneColor(0.84f, 0.91f, 1.0f, 1.0f),
                        Energy = 2.2f,
                        AreaWidth = 2.0f,
                        AreaHeight = 1.5f
                    }
                ],
                IncludeProps = true,
                Props =
                [
                    SceneProp.CreatePreset("prop_bed", ScenePropKind.Bed, new SceneTransform(new SceneVec3(0f, 0f, -1.35f), yawDegrees: 0f, scale: 1.0f), "Studio Bed"),
                    SceneProp.CreatePreset("prop_floor_cushion", ScenePropKind.Cushion, new SceneTransform(new SceneVec3(1.1f, 0f, 0.55f), yawDegrees: -25f, scale: 1.0f), "Floor Cushion")
                ],
                IncludeCamera = true,
                CameraShots =
                [
                    new CameraShot
                    {
                        ShotId = "shot_bedroom_wide",
                        Label = "Bedroom Establishing",
                        StartTime = 0f,
                        DurationSeconds = 4.0f,
                        Preset = DirectorShotPreset.EstablishingWide,
                        TargetBone = HumanoidBone.Chest,
                        FovDegreesOverride = 48f
                    }
                ]
            }
        },

        // --- Shot Presets (Camera + Optional Mood) ---
        new ScenePrefabDocument
        {
            PrefabId = "builtin_prefab_shot_hero_orbit",
            Name = "Hero Orbit Showcase",
            Description = "Smooth 4s cinematic orbit around the active character's chest at 42° FOV with subtle depth-of-field.",
            Kind = ScenePrefabKind.ShotPreset,
            Category = "Camera Shots",
            Tags = ["camera", "orbit", "hero", "showcase", "dof"],
            IsBuiltIn = true,
            ShotPreset = new ShotPresetPrefabPayload
            {
                Shot = new CameraShot
                {
                    ShotId = "shot_preset_hero_orbit",
                    Label = "Hero Orbit Showcase",
                    StartTime = 0f,
                    DurationSeconds = 4.0f,
                    Preset = DirectorShotPreset.HeroOrbit,
                    TargetBone = HumanoidBone.Chest,
                    Framing = FramingRuleOfThirds.Center,
                    OrbitSpeedDegreesPerSecond = 30f,
                    FovDegreesOverride = 42f,
                    SmoothingSeconds = 0.20f,
                    DepthOfFieldEnabled = true
                }
            }
        },
        new ScenePrefabDocument
        {
            PrefabId = "builtin_prefab_shot_portrait_closeup",
            Name = "Cinematic Portrait Close-Up",
            Description = "3s telephoto close-up targeting the character's head with Left-Third composition, 35° lens, and shallow depth-of-field.",
            Kind = ScenePrefabKind.ShotPreset,
            Category = "Camera Shots",
            Tags = ["camera", "portrait", "closeup", "head", "telephoto", "dof"],
            IsBuiltIn = true,
            ShotPreset = new ShotPresetPrefabPayload
            {
                Shot = new CameraShot
                {
                    ShotId = "shot_preset_portrait",
                    Label = "Portrait Close-Up",
                    StartTime = 0f,
                    DurationSeconds = 3.0f,
                    Preset = DirectorShotPreset.CloseUpPortrait,
                    TargetBone = HumanoidBone.Head,
                    Framing = FramingRuleOfThirds.LeftThird,
                    FovDegreesOverride = 35f,
                    SmoothingSeconds = 0.25f,
                    DepthOfFieldEnabled = true
                }
            }
        },
        new ScenePrefabDocument
        {
            PrefabId = "builtin_prefab_shot_crane_dolly",
            Name = "Sweeping Crane Dolly",
            Description = "4s 3D curved crane/dolly path sweeping from a low front-left angle up to a high sweeping right vista while tracking the active character.",
            Kind = ScenePrefabKind.ShotPreset,
            Category = "Camera Shots",
            Tags = ["camera", "dolly", "crane", "spline", "cinematic"],
            IsBuiltIn = true,
            ShotPreset = new ShotPresetPrefabPayload
            {
                Shot = new CameraShot
                {
                    ShotId = "shot_preset_crane",
                    Label = "Sweeping Crane Dolly",
                    StartTime = 0f,
                    DurationSeconds = 4.0f,
                    Preset = DirectorShotPreset.DollyPath,
                    TargetBone = HumanoidBone.Chest,
                    FovDegreesOverride = 45f,
                    SmoothingSeconds = 0.18f,
                    DollyLookAtMode = CameraDollyLookAtMode.TargetActor,
                    DollyPath = new MotionPathSpline
                    {
                        PathId = "path_preset_crane",
                        Label = "Crane Dolly Path",
                        Enabled = true,
                        StartTime = 0f,
                        DurationSeconds = 4.0f,
                        CurveKind = PathSplineCurveKind.CatmullRom,
                        Easing = PathEasingKind.EaseInOut,
                        OrientToPath = false,
                        Waypoints =
                        [
                            new PathSplineWaypoint { Position = new SceneVec3(-2.6f, 1.0f, 3.2f) },
                            new PathSplineWaypoint { Position = new SceneVec3(0.0f, 2.0f, 3.8f) },
                            new PathSplineWaypoint { Position = new SceneVec3(2.8f, 3.1f, 2.4f) }
                        ]
                    }
                }
            }
        },
        new ScenePrefabDocument
        {
            PrefabId = "builtin_prefab_shot_ots_dialogue",
            Name = "Over-the-Shoulder Dialogue",
            Description = "3s Over-the-Shoulder framing aligned to Right-Third for conversational two-shots with a 40° lens.",
            Kind = ScenePrefabKind.ShotPreset,
            Category = "Camera Shots",
            Tags = ["camera", "dialogue", "ots", "over-the-shoulder"],
            IsBuiltIn = true,
            ShotPreset = new ShotPresetPrefabPayload
            {
                Shot = new CameraShot
                {
                    ShotId = "shot_preset_ots",
                    Label = "Over-the-Shoulder",
                    StartTime = 0f,
                    DurationSeconds = 3.0f,
                    Preset = DirectorShotPreset.OverTheShoulder,
                    TargetBone = HumanoidBone.Head,
                    Framing = FramingRuleOfThirds.RightThird,
                    FovDegreesOverride = 40f,
                    SmoothingSeconds = 0.22f,
                    DepthOfFieldEnabled = true
                }
            }
        },

        // --- Character Pose Presets (Animation + Expression + Gaze) ---
        new ScenePrefabDocument
        {
            PrefabId = "builtin_prefab_pose_friendly_greeting",
            Name = "Friendly Greeting Wave",
            Description = "Warm wave greeting animation paired with a Happy facial expression, natural auto-blink, and Eye Look-At Camera.",
            Kind = ScenePrefabKind.CharacterPosePreset,
            Category = "Character Poses",
            Tags = ["pose", "wave", "greeting", "happy", "camera-gaze"],
            IsBuiltIn = true,
            CharacterPose = new CharacterPosePrefabPayload
            {
                IncludeGraph = true,
                AnimationId = "builtin_starter/emote:wave_hello",
                NodeParameters = new NodeParameters { LoopCount = 2, Speed = 1.0f },
                IncludeExpression = true,
                ExpressionSettings = new CharacterExpressionSettings
                {
                    DefaultExpression = FacialExpressionPreset.Happy,
                    DefaultIntensity = 0.85f,
                    AutoBlinkEnabled = true,
                    DefaultLookAtMode = EyeLookAtTargetKind.Camera,
                    LookAtHeadFollowWeight = 0.4f
                }
            }
        },
        new ScenePrefabDocument
        {
            PrefabId = "builtin_prefab_pose_relaxed_sit",
            Name = "Relaxed Seated Conversation",
            Description = "Seated idle posture paired with a Relaxed expression, gentle auto-blink, and Camera eye contact.",
            Kind = ScenePrefabKind.CharacterPosePreset,
            Category = "Character Poses",
            Tags = ["pose", "sit", "seated", "relaxed", "chair"],
            IsBuiltIn = true,
            CharacterPose = new CharacterPosePrefabPayload
            {
                IncludeGraph = true,
                AnimationId = "builtin_starter/chair_sit:sit_idle",
                NodeParameters = new NodeParameters { DurationSeconds = 4.0f, Speed = 1.0f },
                IncludeExpression = true,
                ExpressionSettings = new CharacterExpressionSettings
                {
                    DefaultExpression = FacialExpressionPreset.Relaxed,
                    DefaultIntensity = 0.75f,
                    AutoBlinkEnabled = true,
                    DefaultLookAtMode = EyeLookAtTargetKind.Camera,
                    LookAtHeadFollowWeight = 0.3f
                }
            }
        },
        new ScenePrefabDocument
        {
            PrefabId = "builtin_prefab_pose_ponder",
            Name = "Deep Thought / Ponder",
            Description = "Thoughtful chin-resting idle pose with neutral expression and natural auto-blink.",
            Kind = ScenePrefabKind.CharacterPosePreset,
            Category = "Character Poses",
            Tags = ["pose", "think", "ponder", "idle", "expressive"],
            IsBuiltIn = true,
            CharacterPose = new CharacterPosePrefabPayload
            {
                IncludeGraph = true,
                AnimationId = "builtin_expressive/idle:think_ponder",
                NodeParameters = new NodeParameters { DurationSeconds = 3.5f, Speed = 1.0f },
                IncludeExpression = true,
                ExpressionSettings = new CharacterExpressionSettings
                {
                    DefaultExpression = FacialExpressionPreset.Neutral,
                    DefaultIntensity = 1.0f,
                    AutoBlinkEnabled = true,
                    DefaultLookAtMode = EyeLookAtTargetKind.None
                }
            }
        },
        new ScenePrefabDocument
        {
            PrefabId = "builtin_prefab_pose_celebrate",
            Name = "Celebration Cheer",
            Description = "Energetic celebratory cheer animation paired with a joyful Happy expression and Camera eye contact.",
            Kind = ScenePrefabKind.CharacterPosePreset,
            Category = "Character Poses",
            Tags = ["pose", "cheer", "celebrate", "happy", "emote"],
            IsBuiltIn = true,
            CharacterPose = new CharacterPosePrefabPayload
            {
                IncludeGraph = true,
                AnimationId = "builtin_expressive/emote:cheer_celebrate",
                NodeParameters = new NodeParameters { LoopCount = 2, Speed = 1.0f },
                IncludeExpression = true,
                ExpressionSettings = new CharacterExpressionSettings
                {
                    DefaultExpression = FacialExpressionPreset.Happy,
                    DefaultIntensity = 1.0f,
                    AutoBlinkEnabled = true,
                    DefaultLookAtMode = EyeLookAtTargetKind.Camera,
                    LookAtHeadFollowWeight = 0.45f
                }
            }
        }
    ];
}
