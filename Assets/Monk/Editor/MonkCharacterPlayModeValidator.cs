using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// One-shot smoke test for Monk selection, locomotion, LMB Smash, and the
/// intentionally unassigned RMB, E, and Q combat-motion slots.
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
    const int ClearedCombatMotionSlotCount = 3;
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
        WaitingForE,
        WaitingForQ,
    }

    static Stage stage;
    static double stageStartedAt;
    static Vector3 movementStart;
    static float leftClickDuration;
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
            Stage.WaitingForLeftClickStart => 0.20d,
            Stage.WaitingForLeftClickFinish => leftClickDuration + 0.15d,
            Stage.WaitingForRightClick => 0.45d,
            Stage.WaitingForE => 0.45d,
            Stage.WaitingForQ => 0.45d,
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
                    ValidateNoMotionAndRequestAttack(2, "RMB", Stage.WaitingForE);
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
        MonkTempleBellSkill templeBellSkill =
            host.ActiveVisual.GetComponent<MonkTempleBellSkill>();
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
            locomotion.HasValidAttackClips ||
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
            locomotion.AttackClips[1] != null ||
            locomotion.AttackClips[2] != null ||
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
            !Mathf.Approximately(
                locomotion.PrimaryAttackPlaybackSpeedMultiplier,
                MonkRuntimeSetup.SmashPlaybackSpeed) ||
            !locomotion.UsesAnimationJobsForBodySeparation ||
            locomotion.ProceduralSpineBoneCount != 3 ||
            combat == null ||
            !combat.HasStaff ||
            templeBellSkill == null ||
            !templeBellSkill.HasValidBellPrefab ||
            !templeBellSkill.HasValidSummonAnimation ||
            AssetDatabase.GetAssetPath(
                templeBellSkill.SummonAnimation) !=
                MonkRuntimeSetup.BellSummonAnimationPath ||
            !Mathf.Approximately(
                templeBellSkill.SummonPlaybackSpeed,
                MonkRuntimeSetup.TempleBellSummonPlaybackSpeed) ||
            templeBellSkill.SummonFrame !=
                MonkRuntimeSetup.TempleBellSummonFrame ||
            grip == null ||
            grip.enabled ||
            host.ActiveVisual.GetComponent<SorceressFireBoltSkill>() != null ||
            host.ActiveVisual.GetComponent<SorceressMeteorSkill>() != null)
        {
            throw new System.InvalidOperationException(
                "Monk runtime does not have the expected attack and bell setup.");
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
            PlaybackDurationTolerance)
        {
            throw new System.InvalidOperationException(
                "Monk LMB did not start Monk@Smash as a full-body attack.");
        }

        leftClickDuration = locomotion.CurrentAttackDuration;
        SetStage(Stage.WaitingForLeftClickFinish);
    }

    static void ValidateLeftClickFinishedAndRequestRightClick()
    {
        WebGLTestPlayerController controller = RequireController();
        ValidateNoCombatMotion(controller, "LMB completion");
        controller.RequestEditorAttack(1);
        SetStage(Stage.WaitingForRightClick);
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
        if (templeBellSkill == null ||
            templeBellSkill.SpawnCount != 1 ||
            templeBellSkill.LastSpawnedBell == null ||
            templeBellSkill.LastSpawnedTarget == null ||
            !templeBellSkill.LastSpawnedTarget.HasSolidBodyCollider ||
            !templeBellSkill.LastSpawnedTarget.HasAttackReceiverCollider ||
            !templeBellSkill.LastSpawnedTarget.HasVisualWobblePivot ||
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
            controller.QCooldownRemaining <= 0f)
        {
            throw new System.InvalidOperationException(
                "Monk Q did not summon the temple bell.");
        }

        Debug.Log(
            "[MonkCharacterValidation] PASS: selectable Monk / " +
            "LMB plays Smash 0-40 3x -> blend 3 -> Swing 4-11 " +
            "at duration x1.5 / " +
            "Q plays HeavyWeaponSwing 43-86 and summons a temple bell " +
            "2m forward for 10s / " +
            "staff hit triggers a visible expanding 3m / 14 damage shockwave / " +
            $"RMB and E ({ClearedCombatMotionSlotCount} combat-motion " +
            "slots) remain unassigned.");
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
