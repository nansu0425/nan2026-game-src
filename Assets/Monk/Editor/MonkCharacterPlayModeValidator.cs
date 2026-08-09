using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// One-shot smoke test for Monk selection, locomotion, LMB Smash and slash
/// ribbon, directional and targeted RMB rushes, the forward IceSpike E, and
/// Q temple-bell summon.
/// </summary>
[InitializeOnLoad]
public static class MonkCharacterPlayModeValidator
{
    static readonly string RequestPath = Path.Combine(
        Directory.GetParent(Application.dataPath)!.FullName,
        "Library",
        "MonkCharacterValidation.request");
    const string ScenePath = "Assets/Scenes/SampleSceneChanpago.unity";
    const string StageKey = "NAN2026.MonkValidation.Stage";
    const string OriginalSceneKey = "NAN2026.MonkValidation.OriginalScene";
    const string RushTargetPrefabPath = "Assets/Prefabs/Enemy_Chaser.prefab";
    const string RushTargetName = "MonkRushValidationTarget";
    const float PlaybackDurationTolerance = 0.001f;

    enum Stage
    {
        Idle,
        WaitingForSelection,
        WaitingForRuntime,
        WaitingForMovement,
        WaitingForLeftClickStart,
        WaitingForLeftClickFinish,
        WaitingForRightClick,
        WaitingForRightClickFinish,
        WaitingForLightningLeftClickStart,
        WaitingForLightningLeftClickFinish,
        WaitingForTargetedRightClick,
        WaitingForTargetedRightClickFinish,
        WaitingForE,
        WaitingForQ,
    }

    static Stage stage;
    static double stageStartedAt;
    static Vector3 movementStart;
    static float leftClickDuration;
    static float lightningLeftClickDuration;
    static float rightClickDuration;
    static Vector3 directionalRushStart;
    static Vector3 directionalRushDirection;
    static float initialRushTargetDistance;
    static int rushStartedCountBeforeRightClick;
    static int hologramSpawnCountBeforeRightClick;
    static int slashParticlesBeforeLightningLeftClick;
    static int slashTopEdgeParticlesBeforeLightningLeftClick;
    static int secondSlashTopEdgeParticlesBeforeLightningLeftClick;
    static float iceTargetInitialHealth;
    static EnemyController rushTarget;
    static bool subscribed;

    static MonkCharacterPlayModeValidator()
    {
        stage = (Stage)SessionState.GetInt(StageKey, (int)Stage.Idle);
        if (stage != Stage.Idle)
            Subscribe();
        EditorApplication.delayCall += RunRequestedValidation;
        EditorApplication.update += RunRequestedValidation;
    }

    [MenuItem("NAN2026/Characters/Validate Monk Character")]
    public static void Validate()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            return;

        string activeScenePath = SceneManager.GetActiveScene().path;
        SessionState.SetString(OriginalSceneKey, activeScenePath);
        if (activeScenePath != ScenePath)
            EditorSceneManager.OpenScene(ScenePath);
        Subscribe();
        SetStage(Stage.WaitingForSelection);
        EditorApplication.isPlaying = true;
    }

    static void Update()
    {
        if (!EditorApplication.isPlaying)
        {
            if (stage != Stage.WaitingForSelection)
                Finish(false);
            return;
        }

        double requiredDelay = stage switch
        {
            Stage.WaitingForSelection => 0.6d,
            Stage.WaitingForRuntime => 0.5d,
            Stage.WaitingForMovement => 0.8d,
            Stage.WaitingForLeftClickStart => 0.35d,
            Stage.WaitingForLeftClickFinish => leftClickDuration + 0.15d,
            Stage.WaitingForRightClick => 0.20d,
            Stage.WaitingForRightClickFinish =>
                rightClickDuration + 0.15d,
            Stage.WaitingForLightningLeftClickStart => 0.35d,
            Stage.WaitingForLightningLeftClickFinish =>
                lightningLeftClickDuration + 0.15d,
            Stage.WaitingForTargetedRightClick => 0.20d,
            Stage.WaitingForTargetedRightClickFinish =>
                rightClickDuration + 0.15d,
            Stage.WaitingForE => 1.35d,
            Stage.WaitingForQ => 1.25d,
            _ => 0d,
        };
        if (EditorApplication.timeSinceStartup - stageStartedAt < requiredDelay)
            return;

        try
        {
            switch (stage)
            {
                case Stage.WaitingForSelection:
                    SelectMonk();
                    break;
                case Stage.WaitingForRuntime:
                    ValidateRuntimeAndMove();
                    break;
                case Stage.WaitingForMovement:
                    ValidateMovementAndRequestLeftClick();
                    break;
                case Stage.WaitingForLeftClickStart:
                    ValidateLeftClickStarted();
                    break;
                case Stage.WaitingForLeftClickFinish:
                    ValidateLeftClickFinishedAndRequestRightClick();
                    break;
                case Stage.WaitingForRightClick:
                    ValidateRightClickStarted();
                    break;
                case Stage.WaitingForRightClickFinish:
                    ValidateDirectionalRightClickFinishedAndRequestLightningLeftClick();
                    break;
                case Stage.WaitingForLightningLeftClickStart:
                    ValidateLightningLeftClickStarted();
                    break;
                case Stage.WaitingForLightningLeftClickFinish:
                    ValidateLightningLeftClickFinishedAndRequestTargeted();
                    break;
                case Stage.WaitingForTargetedRightClick:
                    ValidateTargetedRightClickStarted();
                    break;
                case Stage.WaitingForTargetedRightClickFinish:
                    ValidateTargetedRightClickFinishedAndRequestE();
                    break;
                case Stage.WaitingForE:
                    ValidateNoMotionAndRequestQ();
                    break;
                case Stage.WaitingForQ:
                    ValidateNoMotionAndFinish();
                    break;
            }
        }
        catch (System.Exception exception)
        {
            Debug.LogException(exception);
            Finish(false);
        }
    }

    static void SelectMonk()
    {
        CharacterSelectionScreen screen =
            Object.FindFirstObjectByType<CharacterSelectionScreen>();
        PlayerCharacterHost host =
            Object.FindFirstObjectByType<PlayerCharacterHost>();
        bool selected = screen != null && screen.IsVisible
            ? screen.TrySelect(PlayerCharacterId.Monk)
            : host != null && host.TrySelect(PlayerCharacterId.Monk);
        if (!selected)
        {
            throw new System.InvalidOperationException(
                "Monk could not be selected from the character roster.");
        }

        SetStage(Stage.WaitingForRuntime);
    }

    static void ValidateRuntimeAndMove()
    {
        PlayerCharacterHost host =
            Object.FindFirstObjectByType<PlayerCharacterHost>();
        WebGLTestPlayerController controller =
            Object.FindFirstObjectByType<WebGLTestPlayerController>();
        if (host == null || controller == null ||
            host.ActiveCharacter == null ||
            host.ActiveCharacter.Id != PlayerCharacterId.Monk ||
            host.ActiveVisual == null ||
            host.ActiveVisual.name != "MonkVisual")
        {
            throw new System.InvalidOperationException(
                "The selected runtime visual is not MonkVisual.");
        }

        MannyMarkerSyncedLocomotion locomotion =
            controller.MarkerSyncedLocomotion;
        MonkStaffCombat combat =
            host.ActiveVisual.GetComponent<MonkStaffCombat>();
        MonkTargetRushSkill targetRush =
            host.ActiveVisual.GetComponent<MonkTargetRushSkill>();
        MonkElementSelection elementSelection =
            host.ActiveVisual.GetComponent<MonkElementSelection>();
        MonkElementLightningAuraVfx lightningAura =
            host.ActiveVisual.GetComponent<MonkElementLightningAuraVfx>();
        MonkElementIceAuraVfx iceAura =
            host.ActiveVisual.GetComponent<MonkElementIceAuraVfx>();
        MonkRushAfterimageVfx rushAfterimageVfx =
            host.ActiveVisual.GetComponent<MonkRushAfterimageVfx>();
        DarkKnightDarkSlashVfx slashVfx =
            host.ActiveVisual.GetComponent<DarkKnightDarkSlashVfx>();
        MonkIceSpikeSkill iceSpikeSkill =
            host.ActiveVisual.GetComponent<MonkIceSpikeSkill>();
        MonkVfxPool vfxPool =
            host.ActiveVisual.GetComponent<MonkVfxPool>();
        MonkTempleBellSkill templeBellSkill =
            host.ActiveVisual.GetComponent<MonkTempleBellSkill>();
        MonkDamageVoiceAudio damageVoiceAudio =
            host.ActiveVisual.GetComponent<MonkDamageVoiceAudio>();
        TwoHandWeaponGrip grip =
            host.ActiveVisual.GetComponent<TwoHandWeaponGrip>();
        if (locomotion == null ||
            !locomotion.IsGraphReady ||
            !locomotion.HasValidSyncProfile ||
            !Mathf.Approximately(
                locomotion.WorldMovementDistanceScale,
                MonkRuntimeSetup.WorldMovementDistanceScale) ||
            !locomotion.HasDirectionalWorldMovementDistanceScales ||
            !locomotion.HasValidRollClips ||
            !locomotion.HasValidAttackClips ||
            !locomotion.HasAnyValidAttackClip ||
            locomotion.HasValidBasicAttackFollowUpClip ||
            !locomotion.HasValidRoarClip ||
            locomotion.HasValidUpperBodyAttackClip ||
            !Mathf.Approximately(
                locomotion.UpperBodyIdlePlaybackSpeed,
                MonkRuntimeSetup.UpperBodyIdlePlaybackSpeed) ||
            locomotion.AttackClips.Length != 3 ||
            AssetDatabase.GetAssetPath(locomotion.AttackClips[0]) !=
                MonkRuntimeSetup.SmashPath ||
            AssetDatabase.GetAssetPath(locomotion.AttackClips[1]) !=
                MonkRuntimeSetup.RightClickAnimationPath ||
            AssetDatabase.GetAssetPath(locomotion.AttackClips[2]) !=
                MonkRuntimeSetup.IceSpikeAnimationPath ||
            locomotion.BasicAttackFollowUpClip != null ||
            AssetDatabase.GetAssetPath(locomotion.RoarClip) !=
                MonkRuntimeSetup.BellSummonAnimationPath ||
            locomotion.UsesUpperBodyBasicAttacks ||
            !Mathf.Approximately(
                locomotion.UpperBodyBasicAttackPelvisWeight,
                0f) ||
            locomotion.BasicAttackSourceFrameRange !=
                MonkRuntimeSetup.BasicAttackSourceFrames ||
            locomotion.BasicAttackFollowUpSourceFrameRange !=
                MonkRuntimeSetup.BasicAttackFollowUpSourceFrames ||
            locomotion.SkillAttackSourceFrameRange !=
                MonkRuntimeSetup.IceSpikeSourceFrames ||
            !Mathf.Approximately(
                locomotion.PrimaryAttackPlaybackSpeedMultiplier,
                MonkRuntimeSetup.SmashPlaybackSpeed) ||
            !Mathf.Approximately(
                locomotion.SecondaryAttackPlaybackDuration,
                MonkRuntimeSetup.RightClickPlaybackDuration) ||
            !locomotion.UsesAnimationJobsForBodySeparation ||
            locomotion.ProceduralSpineBoneCount != 3 ||
            combat == null ||
            !combat.HasStaff ||
            !combat.HasValidPrimarySwingClips ||
            AssetDatabase.GetAssetPath(combat.FirstSwingClip) !=
                MonkRuntimeSetup.PrimaryFirstSwingSfxPath ||
            AssetDatabase.GetAssetPath(combat.SecondSwingClip) !=
                MonkRuntimeSetup.PrimarySecondSwingSfxPath ||
            !combat.HasValidPrimaryImpactClips ||
            AssetDatabase.GetAssetPath(combat.ImpactClip) !=
                MonkRuntimeSetup.PrimaryFirstImpactSfxPath ||
            AssetDatabase.GetAssetPath(combat.AlternateImpactClip) !=
                MonkRuntimeSetup.PrimarySecondImpactSfxPath ||
            !Mathf.Approximately(
                combat.ImpactVolume,
                MonkRuntimeSetup.PrimaryImpactSfxVolume) ||
            elementSelection == null ||
            elementSelection.CurrentElement != MonkElement.None ||
            elementSelection.SelectionCount != 0 ||
            lightningAura == null ||
            !lightningAura.IsRuntimeReady ||
            lightningAura.IsAuraActive ||
            lightningAura.LightningAtlas == null ||
            AssetDatabase.GetAssetPath(lightningAura.LightningAtlas) !=
                MonkRuntimeSetup.CyanLightningAtlasPath ||
            lightningAura.Tint != MonkRuntimeSetup.LightningAuraColor ||
            lightningAura.LightningSlashTint !=
                MonkRuntimeSetup.LightningSlashColor ||
            lightningAura.LightningSlashSpriteTint !=
                MonkRuntimeSetup.LightningSlashColor ||
            !Mathf.Approximately(
                lightningAura.SlashLightningIntensity,
                MonkRuntimeSetup.LightningSlashParticleIntensity) ||
            lightningAura.SlashParticlesPerSample !=
                MonkRuntimeSetup.LightningSlashParticlesPerSample ||
            lightningAura.MaximumSlashParticles !=
                MonkRuntimeSetup.LightningSlashMaximumParticles ||
            !Mathf.Approximately(
                lightningAura.SlashUpperBandMinimumInset,
                MonkRuntimeSetup.LightningSlashUpperBandMinimumInset) ||
            !Mathf.Approximately(
                lightningAura.SlashUpperBandMaximumInset,
                MonkRuntimeSetup.LightningSlashUpperBandMaximumInset) ||
            !Mathf.Approximately(
                lightningAura.SlashUpperBandBiasPower,
                MonkRuntimeSetup.LightningSlashUpperBandBiasPower) ||
            !lightningAura.HasSlashLightningEmitter ||
            !lightningAura.UsesWorldSpaceSlashParticles ||
            lightningAura.LiveSlashParticleCount != 0 ||
            lightningAura.SlashParticleEmissionCount != 0 ||
            lightningAura.SlashTrajectoryAlignedEmissionCount != 0 ||
            lightningAura.SlashRibbonTopEdgeEmissionCount != 0 ||
            lightningAura.SecondSlashRibbonTopEdgeEmissionCount != 0 ||
            iceAura == null ||
            !iceAura.IsRuntimeReady ||
            iceAura.IsAuraActive ||
            iceAura.VisibleFrostShellCount != 0 ||
            iceAura.FrostShader == null ||
            AssetDatabase.GetAssetPath(iceAura.FrostShader) !=
                MonkRuntimeSetup.IceElementPartialFrostShaderPath ||
            iceAura.MistShader == null ||
            AssetDatabase.GetAssetPath(iceAura.MistShader) !=
                MonkRuntimeSetup.IceElementMistShaderPath ||
            slashVfx == null ||
            slashVfx.RibbonTint != MonkRuntimeSetup.PrimarySlashColor ||
            targetRush == null ||
            !targetRush.HasValidRushAnimation ||
            AssetDatabase.GetAssetPath(targetRush.RushAnimation) !=
                MonkRuntimeSetup.RightClickAnimationPath ||
            !targetRush.HasValidRushClip ||
            AssetDatabase.GetAssetPath(targetRush.RushClip) !=
                MonkRuntimeSetup.RightClickRushSfxPath ||
            !Mathf.Approximately(
                targetRush.UntargetedTravelDistance,
                MonkRuntimeSetup.RightClickUntargetedTravelDistance) ||
            rushAfterimageVfx == null ||
            !rushAfterimageVfx.IsRuntimeReady ||
            rushAfterimageVfx.HologramPoolSize <
                rushAfterimageVfx.MaximumEchoCount ||
            !rushAfterimageVfx.UsesPoseBakedHolograms ||
            !rushAfterimageVfx.UsesLowPolyBakeProxies ||
            rushAfterimageVfx.LowPolySkinnedVertexCount >=
                rushAfterimageVfx.OriginalSkinnedVertexCount ||
            rushAfterimageVfx.HologramMaterial == null ||
            rushAfterimageVfx.HologramMaterial.shader == null ||
            rushAfterimageVfx.HologramMaterial.shader.name !=
                MonkRushAfterimageVfx.HologramShaderName ||
            !rushAfterimageVfx.HologramMaterial.HasProperty("_Age") ||
            !rushAfterimageVfx.HologramMaterial.HasProperty("_ScanFrequency") ||
            !rushAfterimageVfx.HologramMaterial.HasProperty("_GlitchStrength") ||
            !rushAfterimageVfx.HologramMaterial.HasProperty(
                "_RushDirectionWS") ||
            !slashVfx.IsRuntimeReady ||
            slashVfx.SwordTransform == null ||
            slashVfx.WeaponObjectName != "MonkStaff" ||
            slashVfx.TextureResourceRoot !=
                MonkRuntimeSetup.PrimarySlashTextureResourceRoot ||
            !slashVfx.UsesRibbonTextureColor ||
            !Mathf.Approximately(
                slashVfx.RibbonEmissionIntensity,
                MonkRuntimeSetup.PrimarySlashEmissionIntensity) ||
            !Mathf.Approximately(
                slashVfx.RibbonTrailLifetime,
                MonkRuntimeSetup.PrimarySlashTrailLifetime) ||
            !slashVfx.MatchesCombatSweepSegment ||
            !slashVfx.ReversesSecondPrimarySlashDirection ||
            slashVfx.SecondaryAttackRibbonEnabled ||
            slashVfx.RibbonMeshRenderer == null ||
            slashVfx.RibbonMeshRenderer.sharedMaterial == null ||
            !slashVfx.RibbonMeshRenderer.sharedMaterial.HasProperty(
                "_UseRibbonTextureColor") ||
            slashVfx.RibbonMeshRenderer.sharedMaterial.GetFloat(
                "_UseRibbonTextureColor") < 0.5f ||
            !slashVfx.RibbonMeshRenderer.sharedMaterial.HasProperty(
                "_Intensity") ||
            !Mathf.Approximately(
                slashVfx.RibbonMeshRenderer.sharedMaterial.GetFloat(
                    "_Intensity"),
                MonkRuntimeSetup.PrimarySlashEmissionIntensity) ||
            AssetDatabase.GetAssetPath(
                slashVfx.RibbonMeshRenderer.sharedMaterial.GetTexture(
                    "_MainTex")) !=
                MonkRuntimeSetup.PrimarySlashRibbonTexturePath ||
            iceSpikeSkill == null ||
            !iceSpikeSkill.HasValidAssets ||
            vfxPool == null ||
            !vfxPool.IsReady ||
            !vfxPool.HasPrewarmedIceShatterRenderer ||
            vfxPool.IsIceShatterRendererPrewarming ||
            vfxPool.IceShatterParticleCapacity < 720 ||
            vfxPool.EnemyFreezePoolCapacity <
                EnemyDirectionalFreezeVfx.DefaultConcurrentPoolCapacity ||
            vfxPool.IcePoolSize < 1 ||
            vfxPool.NonePoolSize < 1 ||
            vfxPool.LightningPoolSize < 1 ||
            vfxPool.WarmedShaderCount < 1 ||
            !Mathf.Approximately(
                iceSpikeSkill.MaximumRange,
                MonkRuntimeSetup.IceSpikeMaximumRange) ||
            !Mathf.Approximately(
                iceSpikeSkill.TravelDuration,
                MonkRuntimeSetup.IceSpikeTravelDuration) ||
            !iceSpikeSkill.HasValidElementAudio ||
            AssetDatabase.GetAssetPath(
                iceSpikeSkill.LightningCastClip) !=
                MonkRuntimeSetup.LightningElementSkillSfxPath ||
            AssetDatabase.GetAssetPath(iceSpikeSkill.IceCastClip) !=
                MonkRuntimeSetup.IceElementSkillSfxPath ||
             templeBellSkill == null ||
             !templeBellSkill.HasValidBellPrefab ||
             !templeBellSkill.HasValidSummonAnimation ||
             !templeBellSkill.HasValidBellStrikeClip ||
             AssetDatabase.GetAssetPath(
                 templeBellSkill.BellStrikeClip) !=
                 MonkRuntimeSetup.TempleBellStrikeSfxPath ||
             !templeBellSkill.HasValidElementalStrikeClips ||
             AssetDatabase.GetAssetPath(
                 templeBellSkill.BellLightningStrikeClip) !=
                 MonkRuntimeSetup.TempleBellLightningStrikeSfxPath ||
             AssetDatabase.GetAssetPath(
                 templeBellSkill.BellIceStrikeClip) !=
                 MonkRuntimeSetup.TempleBellIceStrikeSfxPath ||
             !templeBellSkill.HasValidBellDropImpactClip ||
             AssetDatabase.GetAssetPath(
                 templeBellSkill.BellDropImpactClip) !=
                 MonkRuntimeSetup.TempleBellDropImpactSfxPath ||
             templeBellSkill.BellPoolSize < 2 ||
             !templeBellSkill.HasPrewarmedBellEffects ||
             MonkTempleBellImpactVfx.PoolSize < 1 ||
             MonkTempleBellElementImpactVfx.PoolSize < 2 ||
             MonkTempleBellLightningBurstVfx.PoolSize < 2 ||
             MonkTempleBellIceBurstVfx.PoolSize < 2 ||
             MonkTempleBellRadialSmoke.PoolSize < 4 ||
             MonkTempleBellShatterVfx.FragmentPoolSize < 1 ||
             MonkTempleBellStaffGroundBurstVfx.PoolSize < 1 ||
             AssetDatabase.GetAssetPath(
                templeBellSkill.SummonAnimation) !=
                MonkRuntimeSetup.BellSummonAnimationPath ||
            !Mathf.Approximately(
                templeBellSkill.SummonPlaybackSpeed,
                MonkRuntimeSetup.TempleBellSummonPlaybackSpeed) ||
            templeBellSkill.SummonFrame !=
                MonkRuntimeSetup.TempleBellSummonFrame ||
            damageVoiceAudio == null ||
            damageVoiceAudio.Sfx == null ||
            AssetDatabase.GetAssetPath(damageVoiceAudio.Sfx) !=
                MonkRuntimeSetup.PlayerSfxPath ||
            grip == null ||
            grip.enabled ||
            host.ActiveVisual.GetComponent<SorceressFireBoltSkill>() != null ||
            host.ActiveVisual.GetComponent<SorceressMeteorSkill>() != null)
        {
            throw new System.InvalidOperationException(
                "Monk runtime does not have the expected attack and bell " +
                "setup. " +
                $"lightningReady={lightningAura?.IsRuntimeReady}, " +
                $"slashEmitter={lightningAura?.HasSlashLightningEmitter}, " +
                $"slashParticles=" +
                $"{lightningAura?.LiveSlashParticleCount}/" +
                $"{lightningAura?.SlashParticleEmissionCount}, " +
                 $"slashConfig={lightningAura?.SlashLightningIntensity:F2}/" +
                 $"{lightningAura?.SlashParticlesPerSample}/" +
                 $"{lightningAura?.MaximumSlashParticles}, " +
                 $"slashTint={slashVfx?.RibbonTint}, " +
                 $"enemyFreezePool={vfxPool?.EnemyFreezePoolCapacity}/" +
                 $"{EnemyDirectionalFreezeVfx.DefaultConcurrentPoolCapacity}.");
        }

        movementStart = host.transform.position;
        controller.SetEditorAimDirectionOverride(Vector3.forward);
        controller.SetEditorMovementOverride(Vector2.up);
        SetStage(Stage.WaitingForMovement);
    }

    static void ValidateMovementAndRequestLeftClick()
    {
        PlayerCharacterHost host =
            Object.FindFirstObjectByType<PlayerCharacterHost>();
        WebGLTestPlayerController controller =
            Object.FindFirstObjectByType<WebGLTestPlayerController>();
        if (host == null || controller == null)
            throw new MissingReferenceException("Monk runtime objects disappeared.");

        controller.SetEditorMovementOverride(null);
        Vector3 movement = host.transform.position - movementStart;
        movement.y = 0f;
        if (movement.magnitude < 0.2f)
        {
            throw new System.InvalidOperationException(
                $"Monk did not move ({movement.magnitude:F3} m).");
        }

        controller.RequestEditorAttack(0);
        SetStage(Stage.WaitingForLeftClickStart);
    }

    static void ValidateLeftClickStarted()
    {
        WebGLTestPlayerController controller = RequireController();
        MannyMarkerSyncedLocomotion locomotion =
            controller.MarkerSyncedLocomotion;
        DarkKnightDarkSlashVfx slashVfx =
            locomotion != null
                ? locomotion.GetComponent<DarkKnightDarkSlashVfx>()
                : null;
        MonkStaffCombat combat = locomotion != null
            ? locomotion.GetComponent<MonkStaffCombat>()
            : null;
        if (locomotion == null ||
            !controller.IsAttacking ||
            controller.CurrentAttackIndex != 0 ||
            !locomotion.IsAttacking ||
            locomotion.CurrentAttackIndex != 0 ||
            locomotion.FullBodyActionWeight < 0.5f ||
            locomotion.IsCurrentAttackUpperBodyOnly ||
            locomotion.IsPlayingUpperBodyAttack ||
            locomotion.AttackNormalizedTime <= 0f ||
            Mathf.Abs(
                locomotion.CurrentAttackDuration -
                locomotion.CurrentAttackSourceDuration /
                (locomotion.ActionSpeedMultiplier *
                 MonkRuntimeSetup.SmashPlaybackSpeed)) >
            PlaybackDurationTolerance ||
            slashVfx == null ||
            !slashVfx.IsSlashTrailEmitting ||
            slashVfx.RibbonSampleSerial <= 0 ||
            combat == null ||
            Mathf.Abs(
                slashVfx.CurrentRibbonSpan -
                combat.PrimaryAttackStaffLength) > 0.02f ||
            slashVfx.RibbonMeshRenderer == null ||
            !slashVfx.RibbonMeshRenderer.enabled)
        {
            throw new System.InvalidOperationException(
                "Monk LMB did not start Smash with its staff slash ribbon.");
        }

        leftClickDuration = locomotion.CurrentAttackDuration;
        SetStage(Stage.WaitingForLeftClickFinish);
    }

    static void ValidateLeftClickFinishedAndRequestRightClick()
    {
        WebGLTestPlayerController controller = RequireController();
        ValidateNoCombatMotion(controller, "LMB completion");
        MannyMarkerSyncedLocomotion locomotion =
            controller.MarkerSyncedLocomotion;
        DarkKnightDarkSlashVfx slashVfx = locomotion != null
            ? locomotion.GetComponent<DarkKnightDarkSlashVfx>()
            : null;
        if (slashVfx == null ||
            !slashVfx.ReversedSecondPrimarySlashEndpoints)
        {
            throw new System.InvalidOperationException(
                "Monk second LMB slash did not reverse its ribbon endpoints.");
        }

        MonkTargetRushSkill targetRush = locomotion != null
            ? locomotion.GetComponent<MonkTargetRushSkill>()
            : null;
        MonkRushAfterimageVfx rushAfterimageVfx = locomotion != null
            ? locomotion.GetComponent<MonkRushAfterimageVfx>()
            : null;
        if (targetRush == null || rushAfterimageVfx == null)
        {
            throw new MissingComponentException(
                "Monk RMB rush or hologram VFX component is missing.");
        }

        directionalRushDirection = Vector3.right;
        directionalRushStart = controller.transform.position;
        controller.SetEditorAimDirectionOverride(directionalRushDirection);
        controller.SetEditorMovementOverride(
            GetMovementInputForWorldDirection(
                controller,
                Vector3.forward));
        rushStartedCountBeforeRightClick =
            targetRush.RushStartedCount;
        hologramSpawnCountBeforeRightClick =
            rushAfterimageVfx.HologramSpawnCount;
        controller.RequestEditorAttack(1);
        SetStage(Stage.WaitingForRightClick);
    }

    static void ValidateRightClickStarted()
    {
        WebGLTestPlayerController controller = RequireController();
        MannyMarkerSyncedLocomotion locomotion =
            controller.MarkerSyncedLocomotion;
        MonkTargetRushSkill targetRush = locomotion != null
            ? locomotion.GetComponent<MonkTargetRushSkill>()
            : null;
        MonkElementSelection elementSelection = locomotion != null
            ? locomotion.GetComponent<MonkElementSelection>()
            : null;
        MonkElementLightningAuraVfx lightningAura = locomotion != null
            ? locomotion.GetComponent<MonkElementLightningAuraVfx>()
            : null;
        MonkElementIceAuraVfx iceAura = locomotion != null
            ? locomotion.GetComponent<MonkElementIceAuraVfx>()
            : null;
        MonkRushAfterimageVfx rushAfterimageVfx = locomotion != null
            ? locomotion.GetComponent<MonkRushAfterimageVfx>()
            : null;
        DarkKnightDarkSlashVfx slashVfx = locomotion != null
            ? locomotion.GetComponent<DarkKnightDarkSlashVfx>()
            : null;
        if (locomotion == null ||
            targetRush == null ||
            !controller.IsAttacking ||
            controller.CurrentAttackIndex !=
                MonkTargetRushSkill.RushAttackIndex ||
            !locomotion.IsAttacking ||
            locomotion.CurrentAttackIndex !=
                MonkTargetRushSkill.RushAttackIndex ||
            !controller.IsCurrentAttackMovementControllable ||
            !targetRush.IsRushing ||
            targetRush.SelectedElement != MonkElement.Lightning ||
            elementSelection == null ||
            elementSelection.CurrentElement != MonkElement.Lightning ||
            elementSelection.NextElement != MonkElement.Ice ||
            elementSelection.SelectionCount != 1 ||
            lightningAura == null ||
            !lightningAura.IsAuraActive ||
            lightningAura.ActivationCount != 1 ||
            lightningAura.CurrentVisibility < 0.5f ||
            lightningAura.BodyEmitterCount < 12 ||
            lightningAura.MinimumBodyEmitterWorldScale < 0.25f ||
            lightningAura.MaximumBodyEmitterWorldScale > 3f ||
            lightningAura.LiveParticleCount <= 0 ||
            iceAura == null ||
            iceAura.IsAuraActive ||
            iceAura.VisibleFrostShellCount != 0 ||
            lightningAura.CurrentSlashTint !=
                MonkRuntimeSetup.LightningSlashColor ||
            lightningAura.CurrentSlashTint != slashVfx.RibbonTint ||
            slashVfx.RibbonMeshRenderer == null ||
            slashVfx.RibbonMeshRenderer.sharedMaterial == null ||
            !slashVfx.RibbonMeshRenderer.sharedMaterial.HasProperty("_Color") ||
            slashVfx.RibbonMeshRenderer.sharedMaterial.GetColor("_Color") !=
                MonkRuntimeSetup.LightningSlashColor ||
            !targetRush.IsDirectionalRush ||
            targetRush.ActiveTarget != null ||
            Vector3.Dot(
                targetRush.RushDirection,
                directionalRushDirection) < 0.98f ||
            !Mathf.Approximately(
                targetRush.PlannedTravelDistance,
                MonkRuntimeSetup.RightClickUntargetedTravelDistance) ||
            rushAfterimageVfx == null ||
            !rushAfterimageVfx.IsRushEffectActive ||
            !rushAfterimageVfx.UsesPoseBakedHolograms ||
            !rushAfterimageVfx.UsesLowPolyBakeProxies ||
            rushAfterimageVfx.HologramSpawnCount <=
                hologramSpawnCountBeforeRightClick ||
            rushAfterimageVfx.LastCapturedSkinnedMeshCount <= 0 ||
            rushAfterimageVfx.LastCapturedStaffMeshCount <= 0 ||
            rushAfterimageVfx.LastCapturedRendererCount < 2 ||
            rushAfterimageVfx.LastCapturedVertexCount < 1000 ||
            targetRush.RushStartedCount !=
                rushStartedCountBeforeRightClick + 1 ||
            targetRush.LastRushTravelDistance <= 0.05f ||
            Mathf.Abs(
                locomotion.CurrentAttackDuration -
                MonkRuntimeSetup.RightClickPlaybackDuration /
                locomotion.ActionSpeedMultiplier) >
            PlaybackDurationTolerance)
        {
            throw new System.InvalidOperationException(
                "Monk untargeted RMB did not rush toward the cursor with a " +
                "pose-baked body/staff hologram. " +
                $"controllerAttack={controller.IsAttacking}/" +
                $"{controller.CurrentAttackIndex}, " +
                $"locomotionAttack={locomotion?.IsAttacking}/" +
                $"{locomotion?.CurrentAttackIndex}, " +
                $"rush={targetRush?.IsRushing}, " +
                $"element={elementSelection?.CurrentElement}, " +
                $"aura={lightningAura?.IsAuraActive}/" +
                $"{lightningAura?.LiveParticleCount}, " +
                $"auraScale=" +
                $"{lightningAura?.MinimumBodyEmitterWorldScale:F2}-" +
                $"{lightningAura?.MaximumBodyEmitterWorldScale:F2}, " +
                $"directional={targetRush?.IsDirectionalRush}, " +
                $"holograms={rushAfterimageVfx?.HologramSpawnCount}, " +
                 $"body/staff={rushAfterimageVfx?.LastCapturedSkinnedMeshCount}/" +
                 $"{rushAfterimageVfx?.LastCapturedStaffMeshCount}, " +
                 $"lowPolyVertices=" +
                 $"{rushAfterimageVfx?.LowPolySkinnedVertexCount}/" +
                 $"{rushAfterimageVfx?.OriginalSkinnedVertexCount}, " +
                $"starts={rushStartedCountBeforeRightClick}->" +
                $"{targetRush?.RushStartedCount}, " +
                $"travel={targetRush?.LastRushTravelDistance:F3}.");
        }

        rightClickDuration = locomotion.CurrentAttackDuration;
        SetStage(Stage.WaitingForRightClickFinish);
    }

    static void ValidateDirectionalRightClickFinishedAndRequestLightningLeftClick()
    {
        WebGLTestPlayerController controller = RequireController();
        controller.SetEditorMovementOverride(null);
        ValidateNoCombatMotion(controller, "untargeted RMB completion");
        PlayerCharacterHost host =
            Object.FindFirstObjectByType<PlayerCharacterHost>();
        MonkTargetRushSkill targetRush = host != null &&
            host.ActiveVisual != null
                ? host.ActiveVisual.GetComponent<MonkTargetRushSkill>()
                : null;
        MonkRushAfterimageVfx rushAfterimageVfx = host != null &&
            host.ActiveVisual != null
                ? host.ActiveVisual.GetComponent<MonkRushAfterimageVfx>()
                : null;
        Vector3 directionalTravel =
            controller.transform.position - directionalRushStart;
        directionalTravel.y = 0f;
        float forwardTravel = Vector3.Dot(
            directionalTravel,
            directionalRushDirection);
        float lateralTravel =
            (directionalTravel -
             directionalRushDirection * forwardTravel).magnitude;
        if (targetRush == null ||
            targetRush.IsRushing ||
            rushAfterimageVfx == null ||
            rushAfterimageVfx.IsRushEffectActive ||
            rushAfterimageVfx.HologramSpawnCount <
                hologramSpawnCountBeforeRightClick + 3 ||
            targetRush.LastRushTravelDistance <
                MonkRuntimeSetup.RightClickUntargetedTravelDistance - 0.2f ||
            forwardTravel <
                MonkRuntimeSetup.RightClickUntargetedTravelDistance - 0.2f ||
            lateralTravel < 0.35f)
        {
            throw new System.InvalidOperationException(
                "Monk untargeted RMB did not combine its directional rush " +
                "with WASD steering. " +
                $"travel={targetRush?.LastRushTravelDistance:F3}, " +
                $"forward/lateral={forwardTravel:F3}/{lateralTravel:F3}, " +
                $"holograms={rushAfterimageVfx?.HologramSpawnCount}.");
        }

        MonkElementSelection elementSelection = host != null &&
            host.ActiveVisual != null
                ? host.ActiveVisual.GetComponent<MonkElementSelection>()
                : null;
        MonkElementLightningAuraVfx lightningAura = host != null &&
            host.ActiveVisual != null
                ? host.ActiveVisual.GetComponent<MonkElementLightningAuraVfx>()
                : null;
        if (elementSelection == null ||
            elementSelection.CurrentElement != MonkElement.Lightning ||
            lightningAura == null ||
            !lightningAura.IsAuraActive)
        {
            throw new System.InvalidOperationException(
                "Monk lost Lightning before its empowered LMB validation.");
        }

        slashParticlesBeforeLightningLeftClick =
            lightningAura.SlashParticleEmissionCount;
        slashTopEdgeParticlesBeforeLightningLeftClick =
            lightningAura.SlashRibbonTopEdgeEmissionCount;
        secondSlashTopEdgeParticlesBeforeLightningLeftClick =
            lightningAura.SecondSlashRibbonTopEdgeEmissionCount;
        controller.SetEditorAimDirectionOverride(Vector3.forward);
        controller.RequestEditorAttack(0);
        SetStage(Stage.WaitingForLightningLeftClickStart);
    }

    static void ValidateLightningLeftClickStarted()
    {
        WebGLTestPlayerController controller = RequireController();
        MannyMarkerSyncedLocomotion locomotion =
            controller.MarkerSyncedLocomotion;
        MonkElementSelection elementSelection = locomotion != null
            ? locomotion.GetComponent<MonkElementSelection>()
            : null;
        MonkElementLightningAuraVfx lightningAura = locomotion != null
            ? locomotion.GetComponent<MonkElementLightningAuraVfx>()
            : null;
        DarkKnightDarkSlashVfx slashVfx = locomotion != null
            ? locomotion.GetComponent<DarkKnightDarkSlashVfx>()
            : null;
        if (locomotion == null ||
            !controller.IsAttacking ||
            controller.CurrentAttackIndex != 0 ||
            !locomotion.IsAttacking ||
            locomotion.CurrentAttackIndex != 0 ||
            elementSelection == null ||
            elementSelection.CurrentElement != MonkElement.Lightning ||
            lightningAura == null ||
            !lightningAura.IsAuraActive ||
            !lightningAura.HasSlashLightningEmitter ||
            lightningAura.SlashParticleEmissionCount <=
                slashParticlesBeforeLightningLeftClick ||
            lightningAura.SlashTrajectoryAlignedEmissionCount <=
                slashParticlesBeforeLightningLeftClick ||
            lightningAura.SlashRibbonTopEdgeEmissionCount <=
                slashTopEdgeParticlesBeforeLightningLeftClick ||
            lightningAura.LastSlashTrajectoryDirection.sqrMagnitude < 0.99f ||
            lightningAura.LiveSlashParticleCount <= 0 ||
            slashVfx == null ||
            !slashVfx.IsSlashTrailEmitting ||
            slashVfx.RibbonTint != MonkRuntimeSetup.LightningSlashColor)
        {
            throw new System.InvalidOperationException(
                "Monk Lightning LMB did not emit trajectory-aligned cyan " +
                "lightning from the ribbon top edge. " +
                $"element={elementSelection?.CurrentElement}, " +
                $"slash={slashVfx?.IsSlashTrailEmitting}, " +
                $"emitted/live={lightningAura?.SlashParticleEmissionCount}/" +
                $"{lightningAura?.LiveSlashParticleCount}.");
        }

        lightningLeftClickDuration = locomotion.CurrentAttackDuration;
        SetStage(Stage.WaitingForLightningLeftClickFinish);
    }

    static void ValidateLightningLeftClickFinishedAndRequestTargeted()
    {
        WebGLTestPlayerController controller = RequireController();
        ValidateNoCombatMotion(controller, "Lightning LMB completion");
        PlayerCharacterHost host =
            Object.FindFirstObjectByType<PlayerCharacterHost>();
        MonkTargetRushSkill targetRush = host != null &&
            host.ActiveVisual != null
                ? host.ActiveVisual.GetComponent<MonkTargetRushSkill>()
                : null;
        MonkRushAfterimageVfx rushAfterimageVfx = host != null &&
            host.ActiveVisual != null
                ? host.ActiveVisual.GetComponent<MonkRushAfterimageVfx>()
                : null;
        MonkElementLightningAuraVfx lightningAura = host != null &&
            host.ActiveVisual != null
                ? host.ActiveVisual.GetComponent<MonkElementLightningAuraVfx>()
                : null;
        if (targetRush == null ||
            rushAfterimageVfx == null ||
            lightningAura == null ||
            lightningAura.SlashParticleEmissionCount <=
                slashParticlesBeforeLightningLeftClick ||
            lightningAura.SlashRibbonTopEdgeEmissionCount <=
                slashTopEdgeParticlesBeforeLightningLeftClick ||
            lightningAura.SecondSlashRibbonTopEdgeEmissionCount <=
                secondSlashTopEdgeParticlesBeforeLightningLeftClick)
        {
            throw new System.InvalidOperationException(
                "Monk Lightning LMB did not complete with top-edge " +
                "lightning on both slash windows.");
        }

        controller.SetEditorAimDirectionOverride(Vector3.forward);
        rushTarget = SpawnRushTarget(controller);
        initialRushTargetDistance = PlanarDistance(
            controller.transform.position,
            rushTarget.transform.position);
        rushStartedCountBeforeRightClick = targetRush.RushStartedCount;
        hologramSpawnCountBeforeRightClick =
            rushAfterimageVfx.HologramSpawnCount;
        controller.RequestEditorAttack(1, rushTarget);
        SetStage(Stage.WaitingForTargetedRightClick);
    }

    static void ValidateTargetedRightClickStarted()
    {
        WebGLTestPlayerController controller = RequireController();
        MannyMarkerSyncedLocomotion locomotion =
            controller.MarkerSyncedLocomotion;
        MonkTargetRushSkill targetRush = locomotion != null
            ? locomotion.GetComponent<MonkTargetRushSkill>()
            : null;
        MonkElementSelection elementSelection = locomotion != null
            ? locomotion.GetComponent<MonkElementSelection>()
            : null;
        MonkElementLightningAuraVfx lightningAura = locomotion != null
            ? locomotion.GetComponent<MonkElementLightningAuraVfx>()
            : null;
        MonkElementIceAuraVfx iceAura = locomotion != null
            ? locomotion.GetComponent<MonkElementIceAuraVfx>()
            : null;
        MonkRushAfterimageVfx rushAfterimageVfx = locomotion != null
            ? locomotion.GetComponent<MonkRushAfterimageVfx>()
            : null;
        float currentTargetDistance = rushTarget != null
            ? PlanarDistance(
                controller.transform.position,
                rushTarget.transform.position)
            : float.PositiveInfinity;
        if (locomotion == null ||
            targetRush == null ||
            rushTarget == null ||
            !controller.IsAttacking ||
            controller.CurrentAttackIndex !=
                MonkTargetRushSkill.RushAttackIndex ||
            !locomotion.IsAttacking ||
            locomotion.CurrentAttackIndex !=
                MonkTargetRushSkill.RushAttackIndex ||
            !targetRush.IsRushing ||
            targetRush.SelectedElement != MonkElement.Ice ||
            elementSelection == null ||
            elementSelection.CurrentElement != MonkElement.Ice ||
            elementSelection.NextElement != MonkElement.Lightning ||
            elementSelection.SelectionCount != 2 ||
            lightningAura == null ||
            lightningAura.IsAuraActive ||
            lightningAura.LiveParticleCount != 0 ||
            lightningAura.CurrentSlashTint !=
                MonkRuntimeSetup.PrimarySlashColor ||
            iceAura == null ||
            !iceAura.IsAuraActive ||
            iceAura.ActivationCount != 1 ||
            iceAura.FrostShellRendererCount <= 0 ||
            iceAura.VisibleFrostShellCount <= 0 ||
            iceAura.MoteParticleCount <= 0 ||
            targetRush.IsDirectionalRush ||
            targetRush.ActiveTarget != rushTarget ||
            rushAfterimageVfx == null ||
            !rushAfterimageVfx.IsRushEffectActive ||
            rushAfterimageVfx.HologramSpawnCount <=
                hologramSpawnCountBeforeRightClick ||
            targetRush.RushStartedCount !=
                rushStartedCountBeforeRightClick + 1 ||
            targetRush.LastRushTravelDistance <= 0.05f ||
            currentTargetDistance + 0.05f >=
                initialRushTargetDistance)
        {
            throw new System.InvalidOperationException(
                "Monk targeted RMB did not approach its selected target " +
                "with pose holograms or alternate Lightning to Ice. " +
                $"element={elementSelection?.CurrentElement}, " +
                $"selections={elementSelection?.SelectionCount}, " +
                $"lightningAura={lightningAura?.IsAuraActive}, " +
                $"iceAura={iceAura?.IsAuraActive}, " +
                $"iceVisuals={iceAura?.VisibleFrostShellCount}/" +
                $"{iceAura?.MoteParticleCount}.");
        }

        rightClickDuration = locomotion.CurrentAttackDuration;
        SetStage(Stage.WaitingForTargetedRightClickFinish);
    }

    static void ValidateTargetedRightClickFinishedAndRequestE()
    {
        WebGLTestPlayerController controller = RequireController();
        ValidateNoCombatMotion(controller, "targeted RMB completion");
        PlayerCharacterHost host =
            Object.FindFirstObjectByType<PlayerCharacterHost>();
        MonkTargetRushSkill targetRush = host != null &&
            host.ActiveVisual != null
                ? host.ActiveVisual.GetComponent<MonkTargetRushSkill>()
                : null;
        MonkRushAfterimageVfx rushAfterimageVfx = host != null &&
            host.ActiveVisual != null
                ? host.ActiveVisual.GetComponent<MonkRushAfterimageVfx>()
                : null;
        float finalTargetDistance = rushTarget != null
            ? PlanarDistance(
                controller.transform.position,
                rushTarget.transform.position)
            : float.PositiveInfinity;
        if (targetRush == null ||
            targetRush.IsRushing ||
            rushAfterimageVfx == null ||
            rushAfterimageVfx.IsRushEffectActive ||
            rushAfterimageVfx.HologramSpawnCount <
                hologramSpawnCountBeforeRightClick + 2 ||
            targetRush.LastRushTravelDistance < 0.5f ||
            finalTargetDistance + 0.5f >= initialRushTargetDistance)
        {
            throw new System.InvalidOperationException(
                "Monk targeted RMB did not finish closer to its target.");
        }

        DestroyRushTarget();
        controller.SetEditorAimDirectionOverride(Vector3.forward);
        rushTarget = SpawnRushTarget(controller);
        iceTargetInitialHealth = rushTarget.Health.Current;
        controller.RequestEditorAttack(2, rushTarget);
        SetStage(Stage.WaitingForE);
    }

    static void ValidateNoMotionAndRequestAttack(
        int nextAttackIndex,
        string completedInput,
        Stage nextStage)
    {
        WebGLTestPlayerController controller = RequireController();
        ValidateNoCombatMotion(controller, completedInput);
        controller.RequestEditorAttack(nextAttackIndex);
        SetStage(nextStage);
    }

    static void ValidateNoMotionAndRequestQ()
    {
        WebGLTestPlayerController controller = RequireController();
        ValidateNoCombatMotion(controller, "E");
        PlayerCharacterHost host =
            Object.FindFirstObjectByType<PlayerCharacterHost>();
        MonkIceSpikeSkill iceSpikeSkill = host != null &&
            host.ActiveVisual != null
                ? host.ActiveVisual.GetComponent<MonkIceSpikeSkill>()
                : null;
        MonkIceSpikeVfx effect = iceSpikeSkill != null
            ? iceSpikeSkill.LastEffect
            : null;
        float targetHealth = rushTarget != null && rushTarget.Health != null
            ? rushTarget.Health.Current
            : float.PositiveInfinity;
        if (iceSpikeSkill == null ||
            iceSpikeSkill.CastCount != 1 ||
            iceSpikeSkill.EffectSpawnCount != 1 ||
            iceSpikeSkill.LastHitCount < 1 ||
            iceSpikeSkill.LastFreezeAppliedCount < 1 ||
            iceSpikeSkill.LastPrimarySpikeCount < 4 ||
            iceSpikeSkill.LastEndpointSpikeCount !=
                MonkRuntimeSetup.IceSpikeEndpointCount ||
            effect == null ||
            !effect.HasValidAssets ||
            !effect.IsPlaying ||
            effect.CrystalRendererCount != 1 ||
            effect.GroundPatchCount != 0 ||
            effect.BurstSheetCount < effect.EndpointSpikeCount ||
            effect.ActivatedSpikeCount !=
                effect.PrimarySpikeCount + effect.EndpointSpikeCount ||
            rushTarget == null ||
            targetHealth >= iceTargetInitialHealth - 0.01f ||
            rushTarget.GetComponent<EnemyDirectionalFreezeVfx>() == null ||
            !controller.SkillCooldownsDisabled ||
            controller.ECooldownRemaining > 0f)
        {
            throw new System.InvalidOperationException(
                "Monk E did not create the IceSpike chain, endpoint burst, " +
                "damage, and directional freeze. " +
                $"casts/effects={iceSpikeSkill?.CastCount}/" +
                $"{iceSpikeSkill?.EffectSpawnCount}, " +
                $"hits/freezes/visuals={iceSpikeSkill?.LastHitCount}/" +
                $"{iceSpikeSkill?.LastFreezeAppliedCount}/" +
                $"{iceSpikeSkill?.LastFreezeVisualPlayCount}, " +
                $"spikes={effect?.ActivatedSpikeCount}/" +
                $"{effect?.PrimarySpikeCount}+" +
                $"{effect?.EndpointSpikeCount}, " +
                $"combinedRenderer/ground={effect?.CrystalRendererCount}/" +
                $"{effect?.GroundPatchCount}, " +
                $"sheets={effect?.BurstSheetCount}, " +
                $"freezeVfx=" +
                $"{(rushTarget != null && rushTarget.GetComponent<EnemyDirectionalFreezeVfx>() != null)}, " +
                $"eCooldown={controller.ECooldownRemaining:F2}, " +
                $"health={iceTargetInitialHealth:F1}->{targetHealth:F1}.");
        }

        DestroyRushTarget();
        controller.RequestEditorRoar();
        SetStage(Stage.WaitingForQ);
    }

    static void ValidateNoMotionAndFinish()
    {
        WebGLTestPlayerController controller = RequireController();
        ValidateNoCombatMotion(controller, "Q");
        PlayerCharacterHost host =
            Object.FindFirstObjectByType<PlayerCharacterHost>();
        MonkTempleBellSkill templeBellSkill = host != null &&
            host.ActiveVisual != null
                ? host.ActiveVisual.GetComponent<MonkTempleBellSkill>()
                : null;
        MonkTempleBellSummonVfx summonVfx =
            templeBellSkill != null &&
            templeBellSkill.LastSpawnedBell != null
                ? templeBellSkill.LastSpawnedBell
                    .GetComponent<MonkTempleBellSummonVfx>()
                : null;
        MonkTempleBellShatterVfx shatterVfx =
            templeBellSkill != null &&
            templeBellSkill.LastSpawnedBell != null
                ? templeBellSkill.LastSpawnedBell
                    .GetComponent<MonkTempleBellShatterVfx>()
                : null;
        if (templeBellSkill == null ||
            templeBellSkill.SpawnCount != 1 ||
            templeBellSkill.StaffGroundBurstCount != 1 ||
            templeBellSkill.LastSpawnedBell == null ||
            templeBellSkill.LastSpawnedTarget == null ||
            templeBellSkill.LastSpawnedTarget.IsSummoning ||
            !templeBellSkill.LastSpawnedTarget.LandingStunTriggered ||
            !templeBellSkill.LastSpawnedTarget.AggroActive ||
            !Mathf.Approximately(
                templeBellSkill.LastSpawnedTarget.AggroRadius,
                MonkRuntimeSetup.TempleBellAggroRadius) ||
            !templeBellSkill.LastSpawnedTarget.HasSolidBodyCollider ||
            !templeBellSkill.LastSpawnedTarget.HasAttackReceiverCollider ||
            !templeBellSkill.LastSpawnedTarget.HasVisualWobblePivot ||
            summonVfx == null ||
            !summonVfx.HasLanded ||
            !Mathf.Approximately(
                summonVfx.DropAudioStartTime,
                MonkRuntimeSetup.TempleBellDropImpactTime -
                    MonkTempleBellSummonVfx.DropDuration) ||
            shatterVfx == null ||
            !shatterVfx.IsArmed ||
            !shatterVfx.HasFragmentPrefab ||
            !Mathf.Approximately(
                templeBellSkill.LastSpawnedTarget.ShockwaveRadius,
                MonkRuntimeSetup.TempleBellShockwaveRadius) ||
            !Mathf.Approximately(
                templeBellSkill.LastSpawnedTarget.ShockwaveDamage,
                MonkRuntimeSetup.TempleBellShockwaveDamage) ||
            !Mathf.Approximately(
                templeBellSkill.LastSpawnedTarget
                    .ShockwaveExpansionDuration,
                MonkRuntimeSetup.TempleBellShockwaveExpansionDuration) ||
            !Mathf.Approximately(
                templeBellSkill.LastSpawnedTarget
                    .ElementalCrowdControlChance,
                MonkRuntimeSetup.TempleBellElementCrowdControlChance) ||
            !Mathf.Approximately(
                templeBellSkill.LastSpawnedTarget.LightningStunDuration,
                MonkRuntimeSetup.TempleBellLightningStunDuration) ||
            !Mathf.Approximately(
                templeBellSkill.LastSpawnedTarget.IceFreezeDuration,
                MonkRuntimeSetup.TempleBellIceFreezeDuration) ||
            !controller.SkillCooldownsDisabled ||
            controller.QCooldownRemaining > 0f)
        {
            throw new System.InvalidOperationException(
                "Monk Q did not summon the temple bell.");
        }

        Debug.Log(
            "[MonkCharacterValidation] PASS: selectable Monk / " +
            "LMB plays Smash 0-40 3x -> blend 3 -> Swing 4-11 " +
            "at duration x1.5 with a Monk-owned Dark Knight ribbon / " +
            "RMB plays SlashAdvance and rushes toward the cursor without a " +
            "target or tracks a selected enemy, leaving pose-baked body/staff " +
            "scan-line hologram echoes, alternating Lightning and Ice, and " +
            "showing cyan body lightning and emitting trajectory-aligned " +
            "cyan lightning along the slash ribbon's upper edge during " +
            "Lightning LMB or " +
            "partial body frost and frost motes while Ice is " +
            "selected / " +
            "E raises the Ice Magic IceSpike frost chain and endpoint " +
            "cluster, then deals 28 damage and freezes on wave contact / " +
            "Q plays HeavyWeaponSwing 43-86 with a gold staff-ground burst " +
            "and drops a temple bell from overhead 2m forward with aligned " +
            "fall-and-impact audio and a 3m " +
            "landing stun and an 8m enemy taunt, keeping it active for " +
            "10s before its mesh " +
            "breaks into physical fragments / " +
            "staff hit plays the temple bell SFX and triggers a visible " +
            "expanding 3m / 14 damage shockwave.");
        Finish(true);
    }

    static WebGLTestPlayerController RequireController()
    {
        WebGLTestPlayerController controller =
            Object.FindFirstObjectByType<WebGLTestPlayerController>();
        if (controller == null)
            throw new MissingReferenceException("Monk controller disappeared.");
        return controller;
    }

    static Vector2 GetMovementInputForWorldDirection(
        WebGLTestPlayerController controller,
        Vector3 worldDirection)
    {
        Transform cameraTransform = controller.FollowCamera;
        Vector3 forward = cameraTransform != null
            ? cameraTransform.forward
            : Vector3.forward;
        Vector3 right = cameraTransform != null
            ? cameraTransform.right
            : Vector3.right;
        forward.y = 0f;
        right.y = 0f;
        forward.Normalize();
        right.Normalize();

        worldDirection.y = 0f;
        worldDirection.Normalize();
        return Vector2.ClampMagnitude(
            new Vector2(
                Vector3.Dot(worldDirection, right),
                Vector3.Dot(worldDirection, forward)),
            1f);
    }

    static void ValidateNoCombatMotion(
        WebGLTestPlayerController controller,
        string inputName)
    {
        MannyMarkerSyncedLocomotion locomotion =
            controller.MarkerSyncedLocomotion;
        if (locomotion == null ||
            controller.IsAttacking ||
            controller.IsRoaring ||
            controller.CurrentAttackIndex >= 0 ||
            controller.HasBufferedAction ||
            locomotion.IsAttacking ||
            locomotion.IsRoaring ||
            locomotion.FullBodyActionWeight > 0.0001f)
        {
            throw new System.InvalidOperationException(
                $"Monk {inputName} still started a combat motion.");
        }
    }

    static void Finish(bool passed)
    {
        DestroyRushTarget();
        WebGLTestPlayerController controller =
            Object.FindFirstObjectByType<WebGLTestPlayerController>();
        if (controller != null)
        {
            controller.SetEditorMovementOverride(null);
            controller.SetEditorAimDirectionOverride(null);
        }
        if (!passed)
            Debug.LogError("[MonkCharacterValidation] FAILED.");

        SessionState.EraseInt(StageKey);
        Unsubscribe();
        if (EditorApplication.isPlaying)
        {
            EditorApplication.playModeStateChanged +=
                RestoreSceneAfterPlayMode;
            EditorApplication.isPlaying = false;
        }
        else
        {
            RestoreOriginalScene();
        }
    }

    static EnemyController SpawnRushTarget(
        WebGLTestPlayerController controller)
    {
        GameObject prefab =
            AssetDatabase.LoadAssetAtPath<GameObject>(
                RushTargetPrefabPath);
        if (prefab == null)
        {
            throw new MissingReferenceException(
                "Monk rush validation target prefab is missing.");
        }

        Vector3 forward = controller.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude <= 0.0001f)
            forward = Vector3.forward;

        GameObject spawnRoot = new GameObject(
            "MonkRushValidationSpawnRoot");
        spawnRoot.SetActive(false);
        GameObject instance = Object.Instantiate(
            prefab,
            spawnRoot.transform);
        instance.transform.SetPositionAndRotation(
            controller.transform.position + forward.normalized * 4f,
            Quaternion.LookRotation(-forward.normalized, Vector3.up));
        instance.name = RushTargetName;

        UnityEngine.AI.NavMeshAgent navMeshAgent =
            instance.GetComponent<UnityEngine.AI.NavMeshAgent>();
        if (navMeshAgent != null)
            navMeshAgent.enabled = false;

        EnemyController target = instance.GetComponent<EnemyController>();
        if (target == null)
        {
            Object.Destroy(spawnRoot);
            throw new MissingComponentException(
                "Monk rush validation prefab has no EnemyController.");
        }

        EnemyHealth health = instance.GetComponent<EnemyHealth>();
        if (health == null)
        {
            Object.Destroy(spawnRoot);
            throw new MissingComponentException(
                "Monk rush validation prefab has no EnemyHealth.");
        }

        instance.transform.SetParent(null, true);
        Object.Destroy(spawnRoot);
        health.ResetHealth(100f);
        SetEnemyIdleForValidation(target);
        target.ApplyCrowdControlStun(10f);
        return target;
    }

    static void SetEnemyIdleForValidation(EnemyController target)
    {
        System.Reflection.FieldInfo stateField =
            typeof(EnemyController).GetField(
                "state",
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic);
        if (stateField == null)
        {
            throw new System.MissingFieldException(
                "EnemyController validation state field is missing.");
        }

        object idleState = System.Enum.Parse(
            stateField.FieldType,
            "Idle");
        stateField.SetValue(target, idleState);
    }

    static void DestroyRushTarget()
    {
        GameObject targetObject = rushTarget != null
            ? rushTarget.gameObject
            : GameObject.Find(RushTargetName);
        rushTarget = null;
        if (targetObject != null)
            Object.Destroy(targetObject);
    }

    static float PlanarDistance(Vector3 from, Vector3 to)
    {
        Vector3 offset = to - from;
        offset.y = 0f;
        return offset.magnitude;
    }

    static void RestoreSceneAfterPlayMode(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredEditMode)
            return;

        EditorApplication.playModeStateChanged -=
            RestoreSceneAfterPlayMode;
        EditorApplication.delayCall += RestoreOriginalScene;
    }

    static void SetStage(Stage next)
    {
        stage = next;
        stageStartedAt = EditorApplication.timeSinceStartup;
        SessionState.SetInt(StageKey, (int)next);
    }

    static void Subscribe()
    {
        if (subscribed)
            return;
        EditorApplication.update += Update;
        subscribed = true;
    }

    static void Unsubscribe()
    {
        if (!subscribed)
            return;
        EditorApplication.update -= Update;
        subscribed = false;
        stage = Stage.Idle;
    }

    static void RunRequestedValidation()
    {
        if (!File.Exists(RequestPath))
            return;

        if (EditorApplication.isPlayingOrWillChangePlaymode)
            return;

        File.Delete(RequestPath);
        Validate();
    }

    static void RestoreOriginalScene()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorApplication.delayCall += RestoreOriginalScene;
            return;
        }

        string original = SessionState.GetString(OriginalSceneKey, string.Empty);
        SessionState.EraseString(OriginalSceneKey);
        if (!string.IsNullOrEmpty(original) &&
            File.Exists(original) &&
            SceneManager.GetActiveScene().path != original)
        {
            EditorSceneManager.OpenScene(original);
        }
    }
}
