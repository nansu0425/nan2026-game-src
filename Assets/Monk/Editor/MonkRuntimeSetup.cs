using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

/// <summary>
/// Turns the authored Mixamo Monk visual into a selectable character.
/// The Sorceress visual supplies only the common locomotion component and
/// Animator controller; class-specific spell components are never copied.
/// </summary>
[InitializeOnLoad]
public static class MonkRuntimeSetup
{
    public const string RootFolder = "Assets/Monk";
    public const string DefinitionFolder = RootFolder + "/Definitions";
    public const string DefinitionPath =
        DefinitionFolder + "/Character_Monk.asset";
    public const string VisualPrefabPath =
        RootFolder + "/Prefabs/Default/MonkVisual.prefab";
    public const float WorldMovementDistanceScale = 0.5f;
    public const float BasicAttackPelvisWeight = 0f;
    public const float SmashPlaybackSpeed = 1f;
    public const float UpperBodyIdlePlaybackSpeed = 0.1f;
    public const float PrimaryAttackHitFrameRate = 60f;
    public const float PrimaryFirstHitDamage = 14f;
    public const float PrimarySecondHitDamage = 14f;
    public const float PrimarySwingSfxVolume = 0.8f;
    public const float PrimaryImpactSfxVolume = 0.45f;
    public const float WalkFootstepSfxVolume = 0.18f;
    public const float RunFootstepSfxVolume = 0.24f;
    public const float DodgeSfxVolume = 0.25f;
    public const float HurtVocalSfxVolume = 0.55f;
    public const float DeathVocalSfxVolume = 0.7f;
    public const string PrimarySlashTextureResourceRoot =
        "VFX/SlashTrail/Monk/Textures/";
    public const string PrimarySlashRibbonTexturePath =
        "Assets/Resources/VFX/SlashTrail/Monk/Textures/" +
        "T_slash_Ribbon.png";
    public const string PrimarySlashEffectName = "MonkStaffVFX";
    public const string PrimarySlashMaterialName =
        "MI_SlashTrail_Monk_Runtime";
    public const float PrimarySlashRibbonTipScale = 1.25f;
    public const float PrimarySlashEmissionIntensity = 1f;
    public const float PrimarySlashOpacity = 0.4f;
    public const float PrimarySlashTrailLifetime = 0.22f;
    public const float RightClickPlaybackDuration = 0.78f;
    public const float RightClickRushSfxVolume = 0.9f;
    public const float RightClickMaximumTargetRange = 7f;
    public const float RightClickUntargetedTravelDistance = 2.6f;
    public const float RightClickStoppingDistance = 0.7f;
    public const float RightClickTravelStartNormalized = 0.06f;
    public const float RightClickTravelEndNormalized = 0.55f;
    public const float RightClickHologramInterval = 0.055f;
    public const float RightClickHologramLifetime = 0.32f;
    public const float RightClickHologramDistanceInterval = 0.46f;
    public const int RightClickMaximumHologramCount = 4;
    public const float RightClickHologramBackwardDriftSpeed = 0.12f;
    public const float LightningAuraIntensity = 5.8f;
    public const float LightningSlashParticleIntensity = 2f;
    public const int LightningSlashParticlesPerSample = 3;
    public const int LightningSlashMaximumParticles = 48;
    public const float LightningSlashMinimumLifetime = 0.08f;
    public const float LightningSlashMaximumLifetime = 0.16f;
    public const float LightningSlashMinimumSize = 0.2f;
    public const float LightningSlashMaximumSize = 0.34f;
    public const float LightningSlashUpperBandMinimumInset = 0.16f;
    public const float LightningSlashUpperBandMaximumInset = 0.52f;
    public const float LightningSlashUpperBandBiasPower = 2f;
    public const float IceSpikeMaximumRange = 7f;
    public const float IceSpikeMinimumRange = 7f;
    public const float IceSpikeTravelDuration = 0.3f;
    public const float IceSpikePrimarySpacing = 0.05f;
    public const int IceSpikeEndpointCount = 10;
    public const float IceSpikeLineHitRadius = 0.9f;
    public const float IceSpikeEndpointHitRadius = 1.65f;
    public const float IceSpikeDamage = 28f;
    public const float IceSpikeFreezeDuration = 2.25f;
    public const float ElementSkillSfxVolume = 0.9f;
    public const int IceSpikeReleaseFrame = MonkIceSpikeSkill.ReleaseFrame;
    public const float TempleBellForwardDistance = 2f;
    public const float TempleBellLifetime = 10f;
    public const float TempleBellAggroRadius = 8f;
    public const float TempleBellSummonPlaybackSpeed = 3f;
    public const int TempleBellSummonFrame = 40;
    public const float TempleBellShockwaveRadius = 3f;
    public const float TempleBellShockwaveDamage = 14f;
    public const float TempleBellShockwaveExpansionDuration = 0.3f;
    public const float TempleBellElementCrowdControlChance = 0.2f;
    public const float TempleBellLightningStunDuration = 1.5f;
    public const float TempleBellIceFreezeDuration = 2.25f;
    public const float TempleBellStrikeSfxVolume = 0.375f;
    public const float TempleBellElementStrikeSfxVolume = 0.75f;
    public const float TempleBellDropImpactSfxVolume = 0.9f;
    public const float TempleBellDropImpactTime = 1.35f;
    public static readonly Vector2Int PrimaryFirstHitFrames =
        new(11, 26);
    public static readonly Vector2Int PrimarySecondHitFrames =
        new(31, 46);
    public static readonly Vector2Int PrimaryFirstSlashFrames =
        new(11, 24);
    public static readonly Vector2Int PrimarySecondSlashFrames =
        new(31, 46);
    public static readonly Vector3 PrimarySlashRibbonBase =
        new(0f, -0.68f, 0f);
    public static readonly Vector3 PrimarySlashRibbonTip =
        new(0f, 1.05f, 0f);
    public static readonly Color PrimarySlashColor =
        new(1f, 1f, 1f, PrimarySlashOpacity);
    public static readonly Color RightClickHologramColor =
        new(0.12f, 0.72f, 1f, 0.6f);
    public static readonly Color LightningAuraColor = Color.cyan;
    public static readonly Color LightningSlashColor =
        new(0.08f, 0.82f, 1f, PrimarySlashOpacity);
    public static readonly Vector2Int BasicAttackSourceFrames =
        new(-1, -1);
    public static readonly Vector2Int BasicAttackFollowUpSourceFrames =
        new(-1, -1);
    public static readonly Vector2Int IceSpikeSourceFrames = new(0, 15);
    static readonly float[] LocomotionDirectionAngles =
    {
        0f,
        -45f,
        -90f,
        -135f,
        180f,
        135f,
        90f,
        45f,
    };
    static readonly float[] DirectionalMovementDistanceScales =
    {
        0.7f,
        0.7f,
        0.5f,
        0.5f,
        0.5f,
        0.5f,
        0.5f,
        0.7f,
    };

    const string RuntimeTemplatePath =
        "Assets/Characters/Sorceress/Prefabs/Default/SorceressVisual.prefab";
    public const string SmashPath =
        RootFolder + "/Animations/Default/Generated/" +
        "Monk@Smash_0_40_3x_Swing4_11_Blend3.anim";
    public const string UpperBodyIdlePath =
        RootFolder + "/Animations/Default/Generated/" +
        "Monk@Smash_0_10_UpperBodyIdle.anim";
    public const string RightClickAnimationPath =
        RootFolder + "/Animations/Default/Monk@SlashAdvance.fbx";
    public const string IceSpikeAnimationPath =
        RootFolder + "/Animations/Default/Generated/" +
        "Monk@PrimaryMeleeCSlow.anim";
    public const string RedLightningAtlasSourcePath =
        "Assets/Resources/VFX/RedLightning/Textures/" +
        "RedLightningAtlas.png";
    public const string CyanLightningAtlasPath =
        RootFolder + "/Resources/VFX/Elements/Lightning/Textures/" +
        "CyanLightningAtlas.png";
    public const string BellSummonAnimationPath =
        RootFolder + "/Animations/Default/Generated/" +
        "Monk@HeavyWeaponSwing_43_86_BellSummon.anim";
    public const string TempleBellModelPath =
        RootFolder + "/Models/Default/SM_TempleBell.fbx";
    public const string TempleBellStrikeSfxPath =
        "Assets/Audio/Monk/temple_bell_hit.wav";
    public const string PrimaryFirstSwingSfxPath =
        "Assets/Audio/Monk/lmb2.wav";
    public const string PrimarySecondSwingSfxPath =
        "Assets/Audio/Monk/lmb2.wav";
    public const string PrimaryFirstImpactSfxPath =
        "Assets/Audio/Monk/Skills/Monk_Hit_01.mp3";
    public const string PrimarySecondImpactSfxPath =
        "Assets/Audio/Monk/Skills/Monk_Hit_02.wav";
    public const string RightClickRushSfxPath =
        "Assets/Audio/Monk/Skills/Monk_RMB_Rush.wav";
    public const string TempleBellLightningStrikeSfxPath =
        "Assets/Audio/Monk/Skills/Monk_Bell_Lightning.wav";
    public const string TempleBellIceStrikeSfxPath =
        "Assets/Audio/Monk/Skills/Monk_Bell_Ice.wav";
    public const string LightningElementSkillSfxPath =
        "Assets/Audio/Monk/Skills/Monk_E_Lightning.wav";
    public const string IceElementSkillSfxPath =
        "Assets/Audio/Monk/Skills/Monk_E_Ice.wav";
    public const string TempleBellDropImpactSfxPath =
        "Assets/Audio/Monk/large_bell_10m_drop_impact.wav";
    public const string PlayerSfxPath =
        "Assets/Data/Player/PlayerSfx_Monk.asset";
    public static readonly string[] FootstepSfxPaths =
    {
        "Assets/Audio/Monk/Movement/Monk_Footstep_01.wav",
        "Assets/Audio/Monk/Movement/Monk_Footstep_02.wav",
        "Assets/Audio/Monk/Movement/Monk_Footstep_03.wav",
        "Assets/Audio/Monk/Movement/Monk_Footstep_04.wav",
    };
    public static readonly string[] DodgeSfxPaths =
    {
        "Assets/Audio/Monk/roll1.WAV",
        "Assets/Audio/Monk/roll2.WAV",
    };
    public static readonly string[] HurtVocalSfxPaths =
    {
        "Assets/Audio/Monk/hit1.WAV",
        "Assets/Audio/Monk/hit2.WAV",
    };
    public static readonly string[] DeathVocalSfxPaths =
    {
        "Assets/Audio/Monk/die.WAV",
    };
    public const string IceSpikeCrystalModelPath =
        RootFolder + "/Resources/VFX/IceMagic/IceSpike/Mesh/" +
        "SM_Ice_Magic_Crystal3.fbx";
    public const string IceSpikeNoiseTexturePath =
        RootFolder + "/Resources/VFX/IceMagic/IceSpike/Textures/" +
        "T_Ice_Magic_Noise_3_height.png";
    public const string IceSpikeNormalTexturePath =
        RootFolder + "/Resources/VFX/IceMagic/IceSpike/Textures/" +
        "T_Ice_Magic_Noise_3_normal.png";
    public const string IceElementNoiseTexturePath =
        RootFolder + "/Resources/VFX/IceMagic/IceSpike/Textures/" +
        "T_Ice_Magic_Noise2.png";
    public const string IceSpikeCrystalShaderPath =
        RootFolder + "/Resources/VFX/IceMagic/IceSpike/Shaders/" +
        "MonkIceSpikeCrystal.shader";
    public const string IceSpikeGroundShaderPath =
        RootFolder + "/Resources/VFX/IceMagic/IceSpike/Shaders/" +
        "MonkIceSpikeGround.shader";
    public const string IceSpikeSparkShaderPath =
        RootFolder + "/Resources/VFX/IceMagic/IceSpike/Shaders/" +
        "MonkIceSpikeSpark.shader";
    public const string IceElementMistShaderPath =
        RootFolder + "/Resources/VFX/IceMagic/IceSpike/Shaders/" +
        "MonkIceElementMist.shader";
    public const string IceElementPartialFrostShaderPath =
        RootFolder + "/Resources/VFX/IceMagic/IceSpike/Shaders/" +
        "MonkIceElementPartialFrost.shader";
    static readonly string RequestPath = Path.Combine(
        Directory.GetParent(Application.dataPath)!.FullName,
        "Library",
        "MonkRuntimeSetup.request");
    const float VisualGroundOffset = -0.96445894f;

    static MonkRuntimeSetup()
    {
        EditorApplication.delayCall += RunRequestedSetup;
        EditorApplication.update -= RunRequestedSetup;
        EditorApplication.update += RunRequestedSetup;
    }

    [MenuItem("NAN2026/Characters/Apply Monk Runtime Setup")]
    public static void Apply()
    {
        PlayerSfxSet playerSfx = EnsurePlayerSfxSet();
        GameObject template =
            AssetDatabase.LoadAssetAtPath<GameObject>(RuntimeTemplatePath);
        if (template == null)
        {
            throw new FileNotFoundException(
                "Sorceress runtime template was not found.",
                RuntimeTemplatePath);
        }

        MannyMarkerSyncedLocomotion templateLocomotion =
            template.GetComponent<MannyMarkerSyncedLocomotion>();
        Animator templateAnimator = template.GetComponent<Animator>();
        if (templateLocomotion == null ||
            templateAnimator == null ||
            !templateLocomotion.HasValidSyncProfile ||
            !templateLocomotion.HasValidRollClips)
        {
            throw new InvalidOperationException(
                "Sorceress runtime template has no reusable locomotion setup.");
        }

        AnimationClip smashClip = LoadAnimationClip(SmashPath);
        AnimationClip upperBodyIdleClip =
            LoadAnimationClip(UpperBodyIdlePath);
        AnimationClip rightClickClip =
            LoadAnimationClip(RightClickAnimationPath);
        AnimationClip bellSummonClip =
            LoadAnimationClip(BellSummonAnimationPath);
        AnimationClip iceSpikeClip =
            LoadAnimationClip(IceSpikeAnimationPath);
        AudioClip templeBellStrikeClip =
            AssetDatabase.LoadAssetAtPath<AudioClip>(
                TempleBellStrikeSfxPath);
        AudioClip primaryFirstSwingClip =
            AssetDatabase.LoadAssetAtPath<AudioClip>(
                PrimaryFirstSwingSfxPath);
        AudioClip primarySecondSwingClip =
            AssetDatabase.LoadAssetAtPath<AudioClip>(
                PrimarySecondSwingSfxPath);
        AudioClip primaryFirstImpactClip =
            AssetDatabase.LoadAssetAtPath<AudioClip>(
                PrimaryFirstImpactSfxPath);
        AudioClip primarySecondImpactClip =
            AssetDatabase.LoadAssetAtPath<AudioClip>(
                PrimarySecondImpactSfxPath);
        AudioClip rightClickRushClip =
            AssetDatabase.LoadAssetAtPath<AudioClip>(
                RightClickRushSfxPath);
        AudioClip templeBellLightningStrikeClip =
            AssetDatabase.LoadAssetAtPath<AudioClip>(
                TempleBellLightningStrikeSfxPath);
        AudioClip templeBellIceStrikeClip =
            AssetDatabase.LoadAssetAtPath<AudioClip>(
                TempleBellIceStrikeSfxPath);
        AudioClip lightningElementSkillClip =
            AssetDatabase.LoadAssetAtPath<AudioClip>(
                LightningElementSkillSfxPath);
        AudioClip iceElementSkillClip =
            AssetDatabase.LoadAssetAtPath<AudioClip>(
                IceElementSkillSfxPath);
        AudioClip templeBellDropImpactClip =
            AssetDatabase.LoadAssetAtPath<AudioClip>(
                TempleBellDropImpactSfxPath);
        if (smashClip == null ||
            upperBodyIdleClip == null ||
            rightClickClip == null ||
            bellSummonClip == null ||
            iceSpikeClip == null ||
            templeBellStrikeClip == null ||
            primaryFirstSwingClip == null ||
            primarySecondSwingClip == null ||
            primaryFirstImpactClip == null ||
            primarySecondImpactClip == null ||
            rightClickRushClip == null ||
            templeBellLightningStrikeClip == null ||
            templeBellIceStrikeClip == null ||
            lightningElementSkillClip == null ||
            iceElementSkillClip == null ||
            templeBellDropImpactClip == null)
        {
            throw new MissingReferenceException(
                "A Monk attack, idle, rush, bell animation, or bell " +
                "strike/drop SFX is missing.");
        }
        AnimationClip[] attackClips =
            { smashClip, rightClickClip, iceSpikeClip };
        EnsureCyanLightningAtlas();
        Texture2D cyanLightningAtlas =
            AssetDatabase.LoadAssetAtPath<Texture2D>(
                CyanLightningAtlasPath);
        GameObject templeBellModel =
            AssetDatabase.LoadAssetAtPath<GameObject>(TempleBellModelPath);
        GameObject iceSpikeCrystalModel =
            AssetDatabase.LoadAssetAtPath<GameObject>(
                IceSpikeCrystalModelPath);
        Texture2D iceSpikeNoise =
            AssetDatabase.LoadAssetAtPath<Texture2D>(
                IceSpikeNoiseTexturePath);
        Texture2D iceSpikeNormal =
            AssetDatabase.LoadAssetAtPath<Texture2D>(
                IceSpikeNormalTexturePath);
        Texture2D iceElementNoise =
            AssetDatabase.LoadAssetAtPath<Texture2D>(
                IceElementNoiseTexturePath);
        Shader iceSpikeCrystalShader =
            AssetDatabase.LoadAssetAtPath<Shader>(
                IceSpikeCrystalShaderPath);
        Shader iceSpikeGroundShader =
            AssetDatabase.LoadAssetAtPath<Shader>(
                IceSpikeGroundShaderPath);
        Shader iceSpikeSparkShader =
            AssetDatabase.LoadAssetAtPath<Shader>(
                IceSpikeSparkShaderPath);
        Shader iceElementMistShader =
            AssetDatabase.LoadAssetAtPath<Shader>(
                IceElementMistShaderPath);
        Shader iceElementPartialFrostShader =
            AssetDatabase.LoadAssetAtPath<Shader>(
                IceElementPartialFrostShaderPath);
        if (cyanLightningAtlas == null ||
            templeBellModel == null ||
            iceSpikeCrystalModel == null ||
            iceSpikeNoise == null ||
            iceSpikeNormal == null ||
            iceElementNoise == null ||
            iceSpikeCrystalShader == null ||
            iceSpikeGroundShader == null ||
            iceSpikeSparkShader == null ||
            iceElementMistShader == null ||
            iceElementPartialFrostShader == null)
        {
            throw new MissingReferenceException(
                "A Monk lightning, temple bell, or extracted IceSpike " +
                "asset is missing.");
        }

        GameObject root = PrefabUtility.LoadPrefabContents(VisualPrefabPath);
        if (root == null)
            throw new FileNotFoundException("Monk visual prefab is missing.", VisualPrefabPath);

        try
        {
            Animator animator = root.GetComponent<Animator>();
            if (animator == null)
                animator = root.AddComponent<Animator>();
            animator.runtimeAnimatorController =
                templateAnimator.runtimeAnimatorController;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            CopyComponent(
                template,
                root,
                typeof(MannyMarkerSyncedLocomotion));
            MannyMarkerSyncedLocomotion locomotion =
                root.GetComponent<MannyMarkerSyncedLocomotion>();
            if (locomotion == null)
            {
                throw new MissingComponentException(
                    "Could not add Monk marker-synced locomotion.");
            }

            locomotion.Configure(
                templateLocomotion.SyncProfile,
                templateLocomotion.RollClips,
                attackClips,
                fullBodyRoarClip: bellSummonClip,
                optionalUpperBodyAttackClip: null);
            locomotion.ConfigureBasicAttackFollowUp(null);
            locomotion.ConfigureUpperBodyIdle(upperBodyIdleClip);
            locomotion.ConfigureUpperBodyIdlePlaybackSpeed(
                UpperBodyIdlePlaybackSpeed);
            locomotion.ConfigureBasicAttackSourceFrameRanges(
                BasicAttackSourceFrames,
                BasicAttackFollowUpSourceFrames);
            locomotion.ConfigureSkillAttackSourceFrameRange(
                IceSpikeSourceFrames);
            locomotion.ConfigurePrimaryAttackPlaybackSpeed(
                SmashPlaybackSpeed);
            locomotion.ConfigureSecondaryAttackPlaybackDuration(
                RightClickPlaybackDuration);
            locomotion.ConfigureAttackInPlaceRoot(false);
            locomotion.ConfigureBasicAttacksAsUpperBody(false);
            locomotion.ConfigureUpperBodyBasicAttackPelvisWeight(
                BasicAttackPelvisWeight);
            locomotion.ConfigureWorldMovementDistanceScale(
                WorldMovementDistanceScale);
            locomotion.ConfigureDirectionalWorldMovementDistanceScales(
                DirectionalMovementDistanceScales);
            PlayerFootstepAudio footstepAudio =
                root.GetComponent<PlayerFootstepAudio>();
            if (footstepAudio == null)
                footstepAudio = root.AddComponent<PlayerFootstepAudio>();
            footstepAudio.ConfigureAudio(playerSfx);
            EditorUtility.SetDirty(footstepAudio);
            MonkDamageVoiceAudio damageVoiceAudio =
                root.GetComponent<MonkDamageVoiceAudio>();
            if (damageVoiceAudio == null)
            {
                damageVoiceAudio =
                    root.AddComponent<MonkDamageVoiceAudio>();
            }
            damageVoiceAudio.ConfigureAudio(playerSfx);
            EditorUtility.SetDirty(damageVoiceAudio);
            MixamoPlayerDeathSetup.Configure(root);
            SerializedObject serializedLocomotion = new(locomotion);
            serializedLocomotion.FindProperty(
                "combo3PlaybackEndNormalized").floatValue = 1f;
            serializedLocomotion.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(locomotion);

            MonkStaffCombat combat = root.GetComponent<MonkStaffCombat>();
            if (combat == null)
                combat = root.AddComponent<MonkStaffCombat>();
            combat.ConfigurePrimaryAttackHitFrames(
                PrimaryAttackHitFrameRate,
                PrimaryFirstHitFrames,
                PrimarySecondHitFrames,
                PrimaryFirstHitDamage,
                PrimarySecondHitDamage);
            combat.ConfigurePrimaryAttackAudio(
                primaryFirstSwingClip,
                primarySecondSwingClip,
                PrimarySwingSfxVolume);
            combat.ConfigurePrimaryAttackImpactAudio(
                primaryFirstImpactClip,
                primarySecondImpactClip,
                PrimaryImpactSfxVolume);
            combat.ConfigureBasicAttackFollowUp(
                new Vector2(0.33f, 0.78f),
                16f);
            EditorUtility.SetDirty(combat);

            MonkElementSelection elementSelection =
                root.GetComponent<MonkElementSelection>();
            if (elementSelection == null)
                elementSelection = root.AddComponent<MonkElementSelection>();
            EditorUtility.SetDirty(elementSelection);

            MonkElementLightningAuraVfx lightningAura =
                root.GetComponent<MonkElementLightningAuraVfx>();
            if (lightningAura == null)
            {
                lightningAura =
                    root.AddComponent<MonkElementLightningAuraVfx>();
            }
            lightningAura.Configure(
                cyanLightningAtlas,
                LightningAuraColor,
                LightningAuraIntensity,
                LightningSlashColor);
            lightningAura.ConfigureSlashLightning(
                LightningSlashParticleIntensity,
                LightningSlashParticlesPerSample,
                LightningSlashMaximumParticles,
                LightningSlashMinimumLifetime,
                LightningSlashMaximumLifetime,
                LightningSlashMinimumSize,
                LightningSlashMaximumSize,
                LightningSlashUpperBandMinimumInset,
                LightningSlashUpperBandMaximumInset,
                LightningSlashUpperBandBiasPower);
            EditorUtility.SetDirty(lightningAura);

            MonkElementIceAuraVfx iceAura =
                root.GetComponent<MonkElementIceAuraVfx>();
            if (iceAura == null)
                iceAura = root.AddComponent<MonkElementIceAuraVfx>();
            iceAura.Configure(
                iceElementNoise,
                iceElementPartialFrostShader,
                iceElementMistShader,
                iceSpikeSparkShader);
            EditorUtility.SetDirty(iceAura);

            MonkTargetRushSkill targetRush =
                root.GetComponent<MonkTargetRushSkill>();
            if (targetRush == null)
                targetRush = root.AddComponent<MonkTargetRushSkill>();
            targetRush.Configure(
                rightClickClip,
                RightClickMaximumTargetRange,
                RightClickUntargetedTravelDistance,
                RightClickStoppingDistance,
                RightClickTravelStartNormalized,
                RightClickTravelEndNormalized,
                rightClickRushClip,
                RightClickRushSfxVolume);
            EditorUtility.SetDirty(targetRush);

            MonkRushAfterimageVfx rushAfterimageVfx =
                root.GetComponent<MonkRushAfterimageVfx>();
            if (rushAfterimageVfx == null)
            {
                rushAfterimageVfx =
                    root.AddComponent<MonkRushAfterimageVfx>();
            }
            rushAfterimageVfx.Configure(
                RightClickHologramColor,
                RightClickHologramInterval,
                RightClickHologramLifetime,
                RightClickHologramDistanceInterval,
                RightClickMaximumHologramCount,
                RightClickHologramBackwardDriftSpeed);
            EditorUtility.SetDirty(rushAfterimageVfx);

            DarkKnightDarkSlashVfx slashVfx =
                root.GetComponent<DarkKnightDarkSlashVfx>();
            if (slashVfx == null)
                slashVfx = root.AddComponent<DarkKnightDarkSlashVfx>();
            slashVfx.ConfigurePrimaryAttackRibbon(
                "MonkStaff",
                PrimarySlashTextureResourceRoot,
                PrimarySlashEffectName,
                PrimarySlashMaterialName,
                PrimaryAttackHitFrameRate,
                PrimaryFirstSlashFrames,
                PrimarySecondSlashFrames,
                PrimarySlashRibbonBase,
                PrimarySlashRibbonTip,
                PrimarySlashRibbonTipScale,
                true,
                PrimarySlashEmissionIntensity,
                PrimarySlashTrailLifetime,
                true,
                true);
            slashVfx.SetRibbonTint(PrimarySlashColor);
            EditorUtility.SetDirty(slashVfx);

            MonkIceSpikeSkill iceSpikeSkill =
                root.GetComponent<MonkIceSpikeSkill>();
            if (iceSpikeSkill == null)
                iceSpikeSkill = root.AddComponent<MonkIceSpikeSkill>();
            iceSpikeSkill.Configure(
                iceSpikeCrystalModel,
                iceSpikeNoise,
                iceSpikeNormal,
                iceSpikeCrystalShader,
                iceSpikeGroundShader,
                iceSpikeSparkShader,
                IceSpikeMaximumRange,
                IceSpikeMinimumRange,
                IceSpikeTravelDuration,
                IceSpikePrimarySpacing,
                IceSpikeEndpointCount,
                IceSpikeLineHitRadius,
                IceSpikeEndpointHitRadius,
                IceSpikeDamage,
                IceSpikeFreezeDuration);
            iceSpikeSkill.ConfigureAudio(
                lightningElementSkillClip,
                ElementSkillSfxVolume,
                iceElementSkillClip,
                ElementSkillSfxVolume);
            EditorUtility.SetDirty(iceSpikeSkill);

            MonkTempleBellSkill templeBellSkill =
                root.GetComponent<MonkTempleBellSkill>();
            if (templeBellSkill == null)
                templeBellSkill = root.AddComponent<MonkTempleBellSkill>();
            templeBellSkill.Configure(
                templeBellModel,
                bellSummonClip,
                TempleBellSummonPlaybackSpeed,
                TempleBellSummonFrame,
                TempleBellForwardDistance,
                TempleBellLifetime,
                TempleBellAggroRadius,
                TempleBellShockwaveRadius,
                TempleBellShockwaveDamage,
                TempleBellShockwaveExpansionDuration,
                TempleBellElementCrowdControlChance,
                TempleBellLightningStunDuration,
                TempleBellIceFreezeDuration,
                templeBellStrikeClip,
                TempleBellStrikeSfxVolume,
                templeBellLightningStrikeClip,
                templeBellIceStrikeClip,
                TempleBellElementStrikeSfxVolume,
                templeBellDropImpactClip,
                TempleBellDropImpactSfxVolume,
                TempleBellDropImpactTime);
            EditorUtility.SetDirty(templeBellSkill);

            // This optional LateUpdate solver was authored for the existing
            // Mixamo clips and changes the newly retargeted UE swing. The pure
            // animation is the runtime default; the staff remains parented to
            // the right-hand socket either way.
            TwoHandWeaponGrip grip = root.GetComponent<TwoHandWeaponGrip>();
            if (grip != null)
            {
                grip.enabled = false;
                EditorUtility.SetDirty(grip);
            }

            PrefabUtility.SaveAsPrefabAsset(root, VisualPrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        GameObject visualPrefab =
            AssetDatabase.LoadAssetAtPath<GameObject>(VisualPrefabPath);
        CharacterDefinition definition =
            AssetDatabase.LoadAssetAtPath<CharacterDefinition>(DefinitionPath);
        if (visualPrefab == null || definition == null)
        {
            throw new MissingReferenceException(
                "Monk visual prefab or character definition is missing.");
        }

        SerializedObject serializedDefinition = new(definition);
        serializedDefinition.FindProperty("implemented").boolValue = true;
        serializedDefinition.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(definition);

        // 프리팹·배치 값은 CharacterVisualLibrary 가 소유한다. CharacterDefinition 은
        // 타이틀 씬의 캐릭터 선택 UI 가 참조하므로, 거기에 프리팹이 붙어 있으면
        // 몽크 에셋 전부가 첫 로딩에 딸려 들어온다.
        CharacterVisualLibrarySetup.SetEntry(
            PlayerCharacterId.Monk,
            visualPrefab,
            new Vector3(0f, VisualGroundOffset, 0f));

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        ValidateVisualPrefab(visualPrefab);
        if (!definition.IsSelectable ||
            definition.Id != PlayerCharacterId.Monk ||
            CharacterVisualLibrarySetup.GetPrefab(PlayerCharacterId.Monk) !=
                visualPrefab)
        {
            throw new InvalidOperationException(
                "Character_Monk was not made selectable.");
        }

        Debug.Log(
            "[MonkRuntimeSetup] PASS: selectable Monk / Mixamo locomotion / " +
            "50% stride calibration / 8-way roll / " +
            "upper-body idle Smash frames 0-10 / " +
            "LMB trimmed 0-11 / Smash 12-40 3x -> blend 3 -> " +
            "Swing 4-11 / hit and slash frames 11-26 + 31-46 / " +
            "Dark Knight ribbon with Monk-owned textures / " +
            "duration x1.5 / " +
            "RMB rushes toward the cursor without a target or tracks an " +
            "enemy within 7m with pose-baked body/staff hologram echoes, " +
            "alternates Lightning/Ice, and uses a cyan body-lightning aura " +
            "plus slash-ribbon lightning for Lightning LMB or partial " +
            "body frost and frost motes for Ice / " +
            "E plays PrimaryMeleeCSlow frames 0-15; frame 9 emits only the " +
            "triangular SubUV smoke for None, three atlas-driven cyan beams " +
            "built from independent arc emitters with curvature-driven " +
            "topology breaks, thick-to-thin propagation, per-arc " +
            "growth/flicker/fade, dynamic lights, " +
            "endpoint flares, and " +
            "sparks for Lightning, or " +
            "IceSpike as a frost chain " +
            "with a ten-crystal endpoint burst, 28 damage, and freeze / " +
            "Q plays HeavyWeaponSwing 43-86 and summons a temple bell " +
            "2m forward for 10s / " +
            "staff hit triggers a visible expanding 3m / 14 damage shockwave.");
    }

    public static void ApplyBatch() => Apply();

    static void ValidateVisualPrefab(GameObject visualPrefab)
    {
        Animator animator = visualPrefab.GetComponent<Animator>();
        MannyMarkerSyncedLocomotion locomotion =
            visualPrefab.GetComponent<MannyMarkerSyncedLocomotion>();
        MonkStaffCombat combat = visualPrefab.GetComponent<MonkStaffCombat>();
        MonkElementSelection elementSelection =
            visualPrefab.GetComponent<MonkElementSelection>();
        MonkElementLightningAuraVfx lightningAura =
            visualPrefab.GetComponent<MonkElementLightningAuraVfx>();
        MonkElementIceAuraVfx iceAura =
            visualPrefab.GetComponent<MonkElementIceAuraVfx>();
        MonkTargetRushSkill targetRush =
            visualPrefab.GetComponent<MonkTargetRushSkill>();
        MonkRushAfterimageVfx rushAfterimageVfx =
            visualPrefab.GetComponent<MonkRushAfterimageVfx>();
        DarkKnightDarkSlashVfx slashVfx =
            visualPrefab.GetComponent<DarkKnightDarkSlashVfx>();
        MonkIceSpikeSkill iceSpikeSkill =
            visualPrefab.GetComponent<MonkIceSpikeSkill>();
        MonkTempleBellSkill templeBellSkill =
            visualPrefab.GetComponent<MonkTempleBellSkill>();
        PlayerFootstepAudio footstepAudio =
            visualPrefab.GetComponent<PlayerFootstepAudio>();
        MonkDamageVoiceAudio damageVoiceAudio =
            visualPrefab.GetComponent<MonkDamageVoiceAudio>();
        PlayerSfxSet expectedPlayerSfx =
            AssetDatabase.LoadAssetAtPath<PlayerSfxSet>(PlayerSfxPath);
        UnityEngine.Object configuredPlayerSfx = null;
        if (footstepAudio != null)
        {
            SerializedObject serializedFootstepAudio = new(footstepAudio);
            configuredPlayerSfx = serializedFootstepAudio.FindProperty(
                "sfx").objectReferenceValue;
        }
        TwoHandWeaponGrip grip = visualPrefab.GetComponent<TwoHandWeaponGrip>();
        if (animator == null ||
            visualPrefab.GetComponentInChildren<SkinnedMeshRenderer>(true) == null ||
            FindDescendant(visualPrefab.transform, "mixamorig:Hips") == null ||
            FindDescendant(visualPrefab.transform, "mixamorig:Spine") == null ||
            FindDescendant(visualPrefab.transform, "mixamorig:Spine1") == null ||
            FindDescendant(visualPrefab.transform, "mixamorig:Spine2") == null ||
            FindDescendant(visualPrefab.transform, "MonkStaff") == null ||
            locomotion == null ||
            !locomotion.HasValidSyncProfile ||
            !Mathf.Approximately(
                locomotion.WorldMovementDistanceScale,
                WorldMovementDistanceScale) ||
            !locomotion.HasDirectionalWorldMovementDistanceScales ||
            !locomotion.HasValidRollClips ||
            !locomotion.HasValidAttackClips ||
            !locomotion.HasAnyValidAttackClip ||
            locomotion.HasValidBasicAttackFollowUpClip ||
            !locomotion.HasValidRoarClip ||
            locomotion.HasValidUpperBodyAttackClip ||
            !locomotion.HasValidUpperBodyIdleClip ||
            !Mathf.Approximately(
                locomotion.UpperBodyIdlePlaybackSpeed,
                UpperBodyIdlePlaybackSpeed) ||
            locomotion.UsesUpperBodyBasicAttacks ||
            locomotion.AttackClips.Length != 3 ||
            AssetDatabase.GetAssetPath(locomotion.AttackClips[0]) !=
                SmashPath ||
            AssetDatabase.GetAssetPath(locomotion.AttackClips[1]) !=
                RightClickAnimationPath ||
            AssetDatabase.GetAssetPath(locomotion.AttackClips[2]) !=
                IceSpikeAnimationPath ||
            AssetDatabase.GetAssetPath(locomotion.UpperBodyIdleClip) !=
                UpperBodyIdlePath ||
            AssetDatabase.GetAssetPath(locomotion.RoarClip) !=
                BellSummonAnimationPath ||
            locomotion.BasicAttackSourceFrameRange !=
                BasicAttackSourceFrames ||
            locomotion.BasicAttackFollowUpSourceFrameRange !=
                BasicAttackFollowUpSourceFrames ||
            locomotion.SkillAttackSourceFrameRange !=
                IceSpikeSourceFrames ||
            !Mathf.Approximately(
                locomotion.PrimaryAttackPlaybackSpeedMultiplier,
                SmashPlaybackSpeed) ||
            !Mathf.Approximately(
                locomotion.SecondaryAttackPlaybackDuration,
                RightClickPlaybackDuration) ||
            locomotion.UsesInPlaceAttackRoot ||
            combat == null ||
            !combat.HasStaff ||
            combat.AttackProfileCount <= 0 ||
            !Mathf.Approximately(
                combat.PrimaryAttackFrameRate,
                PrimaryAttackHitFrameRate) ||
            combat.FirstHitFrames != PrimaryFirstHitFrames ||
            combat.SecondHitFrames != PrimarySecondHitFrames ||
            !Mathf.Approximately(
                combat.FirstHitDamage,
                PrimaryFirstHitDamage) ||
            !Mathf.Approximately(
                combat.SecondHitDamage,
                PrimarySecondHitDamage) ||
            !combat.HasValidPrimarySwingClips ||
            AssetDatabase.GetAssetPath(combat.FirstSwingClip) !=
                PrimaryFirstSwingSfxPath ||
            AssetDatabase.GetAssetPath(combat.SecondSwingClip) !=
                PrimarySecondSwingSfxPath ||
            !Mathf.Approximately(
                combat.SwingVolume,
                PrimarySwingSfxVolume) ||
            !combat.HasValidPrimaryImpactClips ||
            AssetDatabase.GetAssetPath(combat.ImpactClip) !=
                PrimaryFirstImpactSfxPath ||
            AssetDatabase.GetAssetPath(combat.AlternateImpactClip) !=
                PrimarySecondImpactSfxPath ||
            !Mathf.Approximately(
                combat.ImpactVolume,
                PrimaryImpactSfxVolume) ||
            elementSelection == null ||
            lightningAura == null ||
            lightningAura.LightningAtlas == null ||
            AssetDatabase.GetAssetPath(lightningAura.LightningAtlas) !=
                CyanLightningAtlasPath ||
            lightningAura.Tint != LightningAuraColor ||
            lightningAura.LightningSlashTint != LightningSlashColor ||
            lightningAura.LightningSlashSpriteTint !=
                LightningSlashColor ||
            !Mathf.Approximately(
                lightningAura.SlashLightningIntensity,
                LightningSlashParticleIntensity) ||
            lightningAura.SlashParticlesPerSample !=
                LightningSlashParticlesPerSample ||
            lightningAura.MaximumSlashParticles !=
                LightningSlashMaximumParticles ||
            !Mathf.Approximately(
                lightningAura.SlashUpperBandMinimumInset,
                LightningSlashUpperBandMinimumInset) ||
            !Mathf.Approximately(
                lightningAura.SlashUpperBandMaximumInset,
                LightningSlashUpperBandMaximumInset) ||
            !Mathf.Approximately(
                lightningAura.SlashUpperBandBiasPower,
                LightningSlashUpperBandBiasPower) ||
            !Mathf.Approximately(
                lightningAura.AuraIntensity,
                LightningAuraIntensity) ||
            iceAura == null ||
            !iceAura.HasValidAssets ||
            AssetDatabase.GetAssetPath(iceAura.NoiseTexture) !=
                IceElementNoiseTexturePath ||
            AssetDatabase.GetAssetPath(iceAura.FrostShader) !=
                IceElementPartialFrostShaderPath ||
            AssetDatabase.GetAssetPath(iceAura.MistShader) !=
                IceElementMistShaderPath ||
            AssetDatabase.GetAssetPath(iceAura.SparkShader) !=
                IceSpikeSparkShaderPath ||
            targetRush == null ||
            !targetRush.HasValidRushAnimation ||
            AssetDatabase.GetAssetPath(targetRush.RushAnimation) !=
                RightClickAnimationPath ||
            !Mathf.Approximately(
                targetRush.MaximumTargetRange,
                RightClickMaximumTargetRange) ||
            !Mathf.Approximately(
                targetRush.UntargetedTravelDistance,
                RightClickUntargetedTravelDistance) ||
            !Mathf.Approximately(
                targetRush.StoppingDistance,
                RightClickStoppingDistance) ||
            !Mathf.Approximately(
                targetRush.TravelStartNormalized,
                RightClickTravelStartNormalized) ||
            !Mathf.Approximately(
                targetRush.TravelEndNormalized,
                RightClickTravelEndNormalized) ||
            !targetRush.HasValidRushClip ||
            AssetDatabase.GetAssetPath(targetRush.RushClip) !=
                RightClickRushSfxPath ||
            !Mathf.Approximately(
                targetRush.RushVolume,
                RightClickRushSfxVolume) ||
            rushAfterimageVfx == null ||
            rushAfterimageVfx.HologramColor != RightClickHologramColor ||
            !Mathf.Approximately(
                rushAfterimageVfx.EchoInterval,
                RightClickHologramInterval) ||
            !Mathf.Approximately(
                rushAfterimageVfx.EchoLifetime,
                RightClickHologramLifetime) ||
            !Mathf.Approximately(
                rushAfterimageVfx.EchoDistanceInterval,
                RightClickHologramDistanceInterval) ||
            rushAfterimageVfx.MaximumEchoCount !=
                RightClickMaximumHologramCount ||
            slashVfx == null ||
            slashVfx.WeaponObjectName != "MonkStaff" ||
            slashVfx.TextureResourceRoot !=
                PrimarySlashTextureResourceRoot ||
            !slashVfx.UsesRibbonTextureColor ||
            !Mathf.Approximately(
                slashVfx.RibbonEmissionIntensity,
                PrimarySlashEmissionIntensity) ||
            slashVfx.RibbonTint != PrimarySlashColor ||
            !Mathf.Approximately(
                slashVfx.RibbonTrailLifetime,
                PrimarySlashTrailLifetime) ||
            !slashVfx.MatchesCombatSweepSegment ||
            !slashVfx.ReversesSecondPrimarySlashDirection ||
            slashVfx.PrimaryAttackIndex != 0 ||
            slashVfx.SecondaryAttackRibbonEnabled ||
            !Mathf.Approximately(
                slashVfx.PrimaryAttackFrameRate,
                PrimaryAttackHitFrameRate) ||
            slashVfx.FirstSlashStartFrame !=
                PrimaryFirstSlashFrames.x ||
            slashVfx.FirstSlashEndFrame !=
                PrimaryFirstSlashFrames.y ||
            slashVfx.SecondSlashStartFrame !=
                PrimarySecondSlashFrames.x ||
            slashVfx.SecondSlashEndFrame !=
                PrimarySecondSlashFrames.y ||
            slashVfx.RibbonBaseLocalPosition !=
                PrimarySlashRibbonBase ||
            slashVfx.RibbonTipLocalPosition !=
                PrimarySlashRibbonTip ||
            !Mathf.Approximately(
                slashVfx.PrimaryRibbonTipScale,
                PrimarySlashRibbonTipScale) ||
            iceSpikeSkill == null ||
            !iceSpikeSkill.HasValidAssets ||
            !Mathf.Approximately(
                iceSpikeSkill.MaximumRange,
                IceSpikeMaximumRange) ||
            !Mathf.Approximately(
                iceSpikeSkill.TravelDuration,
                IceSpikeTravelDuration) ||
            !Mathf.Approximately(
                iceSpikeSkill.Damage,
                IceSpikeDamage) ||
            !Mathf.Approximately(
                iceSpikeSkill.FreezeDuration,
                IceSpikeFreezeDuration) ||
            !iceSpikeSkill.HasValidElementAudio ||
            AssetDatabase.GetAssetPath(
                iceSpikeSkill.LightningCastClip) !=
                LightningElementSkillSfxPath ||
            AssetDatabase.GetAssetPath(iceSpikeSkill.IceCastClip) !=
                IceElementSkillSfxPath ||
            !Mathf.Approximately(
                iceSpikeSkill.LightningCastVolume,
                ElementSkillSfxVolume) ||
            !Mathf.Approximately(
                iceSpikeSkill.IceCastVolume,
                ElementSkillSfxVolume) ||
            templeBellSkill == null ||
            !templeBellSkill.HasValidBellPrefab ||
            !templeBellSkill.HasValidSummonAnimation ||
            !templeBellSkill.HasValidBellStrikeClip ||
            AssetDatabase.GetAssetPath(templeBellSkill.BellStrikeClip) !=
                TempleBellStrikeSfxPath ||
            !Mathf.Approximately(
                templeBellSkill.BellStrikeVolume,
                TempleBellStrikeSfxVolume) ||
            !templeBellSkill.HasValidElementalStrikeClips ||
            AssetDatabase.GetAssetPath(
                templeBellSkill.BellLightningStrikeClip) !=
                TempleBellLightningStrikeSfxPath ||
            AssetDatabase.GetAssetPath(
                templeBellSkill.BellIceStrikeClip) !=
                TempleBellIceStrikeSfxPath ||
            !Mathf.Approximately(
                templeBellSkill.BellElementalStrikeVolume,
                TempleBellElementStrikeSfxVolume) ||
            !templeBellSkill.HasValidBellDropImpactClip ||
            AssetDatabase.GetAssetPath(
                templeBellSkill.BellDropImpactClip) !=
                TempleBellDropImpactSfxPath ||
            !Mathf.Approximately(
                templeBellSkill.BellDropImpactVolume,
                TempleBellDropImpactSfxVolume) ||
            !Mathf.Approximately(
                templeBellSkill.BellDropImpactTime,
                TempleBellDropImpactTime) ||
            AssetDatabase.GetAssetPath(
                templeBellSkill.SummonAnimation) !=
                BellSummonAnimationPath ||
            !Mathf.Approximately(
                templeBellSkill.SummonPlaybackSpeed,
                TempleBellSummonPlaybackSpeed) ||
            templeBellSkill.SummonFrame != TempleBellSummonFrame ||
            !Mathf.Approximately(
                templeBellSkill.ForwardDistance,
                TempleBellForwardDistance) ||
            !Mathf.Approximately(
                templeBellSkill.Lifetime,
                TempleBellLifetime) ||
            !Mathf.Approximately(
                templeBellSkill.AggroRadius,
                TempleBellAggroRadius) ||
            !Mathf.Approximately(
                templeBellSkill.ShockwaveRadius,
                TempleBellShockwaveRadius) ||
            !Mathf.Approximately(
                templeBellSkill.ShockwaveDamage,
                TempleBellShockwaveDamage) ||
            !Mathf.Approximately(
                templeBellSkill.ShockwaveExpansionDuration,
                TempleBellShockwaveExpansionDuration) ||
            !Mathf.Approximately(
                templeBellSkill.ElementalCrowdControlChance,
                TempleBellElementCrowdControlChance) ||
            !Mathf.Approximately(
                templeBellSkill.LightningStunDuration,
                TempleBellLightningStunDuration) ||
            !Mathf.Approximately(
                templeBellSkill.IceFreezeDuration,
                TempleBellIceFreezeDuration) ||
            footstepAudio == null ||
            damageVoiceAudio == null ||
            expectedPlayerSfx == null ||
            configuredPlayerSfx != expectedPlayerSfx ||
            damageVoiceAudio.Sfx != expectedPlayerSfx ||
            grip == null ||
            grip.enabled)
        {
            throw new InvalidOperationException(
                "MonkVisual runtime configuration is invalid.");
        }

        for (int index = 0;
             index < LocomotionDirectionAngles.Length;
             index++)
        {
            float actualScale = locomotion.GetWorldMovementDistanceScale(
                LocomotionDirectionAngles[index]);
            if (!Mathf.Approximately(
                    actualScale,
                    DirectionalMovementDistanceScales[index]))
            {
                throw new InvalidOperationException(
                    "MonkVisual has an unexpected directional movement " +
                    "distance scale.");
            }
        }

        Type[] forbiddenTypes =
        {
            typeof(SorceressFireBoltSkill),
            typeof(SorceressMeteorSkill),
            typeof(SorceressChainLightningCombat),
            typeof(SorceressIceNovaSkill),
        };
        if (forbiddenTypes.Any(type => visualPrefab.GetComponent(type) != null))
        {
            throw new InvalidOperationException(
                "A Sorceress-only skill was copied onto MonkVisual.");
        }

        ValidateClipBindings(
            visualPrefab,
            locomotion.SyncProfile.IdleClip,
            "idle");
        ValidateClipBindings(
            visualPrefab,
            locomotion.UpperBodyIdleClip,
            "upper-body idle");
        ValidateClipBindings(
            visualPrefab,
            locomotion.SyncProfile.WalkClips[0].Clip,
            "forward walk");
        ValidateClipBindings(
            visualPrefab,
            locomotion.SyncProfile.JogClips[0].Clip,
            "forward run");
        ValidateClipBindings(
            visualPrefab,
            locomotion.AttackClips[0],
            "LMB Smash");
        ValidateClipBindings(
            visualPrefab,
            locomotion.AttackClips[1],
            "RMB target rush");
        ValidateClipBindings(
            visualPrefab,
            locomotion.AttackClips[2],
            "E IceSpike cast");
        ValidateClipBindings(
            visualPrefab,
            locomotion.RoarClip,
            "Q bell summon");
    }

    static void ValidateClipBindings(
        GameObject visualPrefab,
        AnimationClip clip,
        string label)
    {
        if (clip == null)
            throw new MissingReferenceException($"Monk {label} clip is missing.");

        HashSet<string> paths = new(StringComparer.Ordinal);
        CollectTransformPaths(visualPrefab.transform, string.Empty, paths);
        EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
        int matching = 0;
        bool hips = false;
        bool leftHand = false;
        bool rightHand = false;
        for (int index = 0; index < bindings.Length; index++)
        {
            string path = bindings[index].path;
            if (!paths.Contains(path))
                continue;

            matching++;
            hips |= path == "mixamorig:Hips";
            leftHand |= path.EndsWith(
                "/mixamorig:LeftHand",
                StringComparison.Ordinal);
            rightHand |= path.EndsWith(
                "/mixamorig:RightHand",
                StringComparison.Ordinal);
        }

        if (matching < 12 || !hips || !leftHand || !rightHand)
        {
            throw new InvalidOperationException(
                $"Monk {label} clip does not bind to the Monk rig.");
        }
    }

    static AnimationClip LoadAnimationClip(string path)
    {
        AnimationClip direct =
            AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (direct != null &&
            !direct.name.StartsWith("__preview__", StringComparison.Ordinal))
        {
            return direct;
        }

        return AssetDatabase.LoadAllAssetsAtPath(path)
            .OfType<AnimationClip>()
            .FirstOrDefault(clip =>
                !clip.name.StartsWith("__preview__", StringComparison.Ordinal));
    }

    static PlayerSfxSet EnsurePlayerSfxSet()
    {
        PlayerSfxSet playerSfx =
            AssetDatabase.LoadAssetAtPath<PlayerSfxSet>(PlayerSfxPath);
        if (playerSfx == null)
        {
            playerSfx = ScriptableObject.CreateInstance<PlayerSfxSet>();
            playerSfx.name = "PlayerSfx_Monk";
            AssetDatabase.CreateAsset(playerSfx, PlayerSfxPath);
        }

        AudioClip[] footsteps = FootstepSfxPaths
            .Select(AssetDatabase.LoadAssetAtPath<AudioClip>)
            .ToArray();
        AudioClip[] dodges = DodgeSfxPaths
            .Select(AssetDatabase.LoadAssetAtPath<AudioClip>)
            .ToArray();
        AudioClip[] hurtVocals = HurtVocalSfxPaths
            .Select(AssetDatabase.LoadAssetAtPath<AudioClip>)
            .ToArray();
        AudioClip[] deathVocals = DeathVocalSfxPaths
            .Select(AssetDatabase.LoadAssetAtPath<AudioClip>)
            .ToArray();
        if (footsteps.Any(clip => clip == null) ||
            dodges.Any(clip => clip == null) ||
            hurtVocals.Any(clip => clip == null) ||
            deathVocals.Any(clip => clip == null))
        {
            throw new MissingReferenceException(
                "One or more Monk movement or voice clips are missing.");
        }

        playerSfx.dodge.clips = dodges;
        playerSfx.dodge.volume = DodgeSfxVolume;
        playerSfx.dodge.pitch = 1f;
        playerSfx.dodge.pitchJitter = 0.025f;
        playerSfx.dodge.chance = 1f;
        playerSfx.hurtVocal.clips = hurtVocals;
        playerSfx.hurtVocal.volume = HurtVocalSfxVolume;
        playerSfx.hurtVocal.pitch = 1f;
        playerSfx.hurtVocal.pitchJitter = 0.02f;
        playerSfx.hurtVocal.chance = 1f;
        playerSfx.deathVocal.clips = deathVocals;
        playerSfx.deathVocal.volume = DeathVocalSfxVolume;
        playerSfx.deathVocal.pitch = 1f;
        playerSfx.deathVocal.pitchJitter = 0.01f;
        playerSfx.deathVocal.chance = 1f;
        playerSfx.walkFootstep.clips = footsteps;
        playerSfx.walkFootstep.volume = WalkFootstepSfxVolume;
        playerSfx.walkFootstep.pitch = 1f;
        playerSfx.walkFootstep.pitchJitter = 0.025f;
        playerSfx.walkFootstep.chance = 1f;
        playerSfx.runFootstep.clips = footsteps;
        playerSfx.runFootstep.volume = RunFootstepSfxVolume;
        playerSfx.runFootstep.pitch = 1.02f;
        playerSfx.runFootstep.pitchJitter = 0.025f;
        playerSfx.runFootstep.chance = 1f;
        EditorUtility.SetDirty(playerSfx);
        AssetDatabase.SaveAssets();
        return playerSfx;
    }

    static void EnsureCyanLightningAtlas()
    {
        if (!File.Exists(RedLightningAtlasSourcePath))
        {
            throw new FileNotFoundException(
                "Dark Knight red-lightning atlas is missing.",
                RedLightningAtlasSourcePath);
        }

        string targetFolder = Path.GetDirectoryName(
            CyanLightningAtlasPath)!.Replace('\\', '/');
        EnsureAssetFolder(targetFolder);
        if (!File.Exists(CyanLightningAtlasPath) &&
            !AssetDatabase.CopyAsset(
                RedLightningAtlasSourcePath,
                CyanLightningAtlasPath))
        {
            throw new IOException(
                "Could not copy the Dark Knight lightning atlas for Monk.");
        }

        Texture2D recolored = new(2, 2, TextureFormat.RGBA32, false);
        try
        {
            byte[] sourceBytes = File.ReadAllBytes(
                RedLightningAtlasSourcePath);
            if (!ImageConversion.LoadImage(recolored, sourceBytes, false))
            {
                throw new InvalidOperationException(
                    "Could not decode the Dark Knight lightning atlas.");
            }

            Color32[] pixels = recolored.GetPixels32();
            for (int index = 0; index < pixels.Length; index++)
            {
                Color32 source = pixels[index];
                byte brightness = Math.Max(
                    source.r,
                    Math.Max(source.g, source.b));
                pixels[index] = new Color32(
                    0,
                    brightness,
                    brightness,
                    source.a);
            }

            recolored.SetPixels32(pixels);
            recolored.Apply(false, false);
            string projectRoot =
                Directory.GetParent(Application.dataPath)!.FullName;
            string targetAbsolutePath = Path.Combine(
                projectRoot,
                CyanLightningAtlasPath);
            File.WriteAllBytes(
                targetAbsolutePath,
                recolored.EncodeToPNG());
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(recolored);
        }

        AssetDatabase.ImportAsset(
            CyanLightningAtlasPath,
            ImportAssetOptions.ForceUpdate);
    }

    static void EnsureAssetFolder(string assetFolderPath)
    {
        string[] parts = assetFolderPath.Split('/');
        string current = parts[0];
        for (int index = 1; index < parts.Length; index++)
        {
            string next = current + "/" + parts[index];
            if (!AssetDatabase.IsValidFolder(next))
                AssetDatabase.CreateFolder(current, parts[index]);
            current = next;
        }
    }

    static void CopyComponent(
        GameObject source,
        GameObject destination,
        Type componentType)
    {
        Component sourceComponent = source.GetComponent(componentType);
        if (sourceComponent == null ||
            !ComponentUtility.CopyComponent(sourceComponent))
        {
            throw new MissingComponentException(
                $"Runtime template is missing {componentType.Name}.");
        }

        Component destinationComponent = destination.GetComponent(componentType);
        bool pasted = destinationComponent == null
            ? ComponentUtility.PasteComponentAsNew(destination)
            : ComponentUtility.PasteComponentValues(destinationComponent);
        if (!pasted)
        {
            throw new InvalidOperationException(
                $"Could not apply {componentType.Name} to MonkVisual.");
        }
    }

    static void CollectTransformPaths(
        Transform root,
        string rootPath,
        HashSet<string> paths)
    {
        for (int index = 0; index < root.childCount; index++)
        {
            Transform child = root.GetChild(index);
            string path = string.IsNullOrEmpty(rootPath)
                ? child.name
                : rootPath + "/" + child.name;
            paths.Add(path);
            CollectTransformPaths(child, path, paths);
        }
    }

    static Transform FindDescendant(Transform root, string objectName)
    {
        if (root.name == objectName)
            return root;
        for (int index = 0; index < root.childCount; index++)
        {
            Transform found = FindDescendant(root.GetChild(index), objectName);
            if (found != null)
                return found;
        }
        return null;
    }

    static void RunRequestedSetup()
    {
        if (!File.Exists(RequestPath))
            return;

        File.Delete(RequestPath);
        try
        {
            Apply();
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }
}
