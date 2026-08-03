using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// One-shot smoke test for Monk selection, calibrated Mixamo locomotion,
/// attack playback, and the animated staff hit shape.
/// </summary>
[InitializeOnLoad]
public static class MonkCharacterPlayModeValidator
{
    const string RequestPath = "Library/MonkCharacterValidation.request";
    const string ScenePath = "Assets/Scenes/SampleSceneChanpago.unity";
    const string StageKey = "NAN2026.MonkValidation.Stage";
    const string OriginalSceneKey = "NAN2026.MonkValidation.OriginalScene";

    enum Stage
    {
        Idle,
        WaitingForSelection,
        WaitingForRuntime,
        WaitingForMovement,
        WaitingForAttack,
    }

    static Stage stage;
    static double stageStartedAt;
    static Vector3 movementStart;
    static EnemyHealth target;
    static bool subscribed;

    static MonkCharacterPlayModeValidator()
    {
        stage = (Stage)SessionState.GetInt(StageKey, (int)Stage.Idle);
        if (stage != Stage.Idle)
            Subscribe();
        EditorApplication.delayCall += RunRequestedValidation;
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
            Stage.WaitingForAttack => 1.0d,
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
                    ValidateMovementAndAttack();
                    break;
                case Stage.WaitingForAttack:
                    ValidateAttack();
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
        if (screen == null || !screen.IsVisible ||
            screen.CardCount != 4 ||
            screen.InteractableCardCount != 3 ||
            !screen.TrySelect(PlayerCharacterId.Monk))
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
            !locomotion.HasValidRoarClip ||
            !locomotion.CanPlayAttack ||
            !locomotion.UsesAnimationJobsForBodySeparation ||
            locomotion.ProceduralSpineBoneCount != 3 ||
            !locomotion.UsesInPlaceAttackRoot ||
            combat == null ||
            !combat.HasStaff ||
            grip == null ||
            grip.enabled ||
            host.ActiveVisual.GetComponent<SorceressFireBoltSkill>() != null ||
            host.ActiveVisual.GetComponent<SorceressMeteorSkill>() != null)
        {
            throw new System.InvalidOperationException(
                "Monk runtime animation or combat configuration is invalid " +
                "(forward stride scale " +
                $"{locomotion?.GetWorldMovementDistanceScale(0f):F2}).");
        }

        movementStart = host.transform.position;
        controller.SetEditorAimDirectionOverride(Vector3.forward);
        controller.SetEditorMovementOverride(Vector2.up);
        SetStage(Stage.WaitingForMovement);
    }

    static void ValidateMovementAndAttack()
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

        GameObject dummy = new("MonkStaffValidationTarget");
        dummy.layer = 8;
        dummy.transform.position =
            host.transform.position + host.transform.forward * 0.9f +
            Vector3.up * 0.8f;
        SphereCollider collider = dummy.AddComponent<SphereCollider>();
        collider.radius = 0.65f;
        target = dummy.AddComponent<EnemyHealth>();
        target.ResetHealth(100f);

        controller.RequestEditorAttack(0);
        SetStage(Stage.WaitingForAttack);
    }

    static void ValidateAttack()
    {
        PlayerCharacterHost host =
            Object.FindFirstObjectByType<PlayerCharacterHost>();
        WebGLTestPlayerController controller =
            Object.FindFirstObjectByType<WebGLTestPlayerController>();
        MonkStaffCombat combat = host != null && host.ActiveVisual != null
            ? host.ActiveVisual.GetComponent<MonkStaffCombat>()
            : null;
        if (host == null || controller == null || combat == null ||
            target == null || target.Current >= target.Max ||
            combat.HitCount < 1 || controller.IsAttacking)
        {
            throw new System.InvalidOperationException(
                "Monk attack did not complete with an animated staff hit.");
        }

        float damage = target.Max - target.Current;
        float strideScale =
            controller.MarkerSyncedLocomotion
                .GetWorldMovementDistanceScale(0f);
        float movement = Vector3.Distance(
            new Vector3(movementStart.x, 0f, movementStart.z),
            new Vector3(host.transform.position.x, 0f, host.transform.position.z));
        Debug.Log(
            "[MonkCharacterValidation] PASS: selectable Monk / " +
            $"movement {movement:F3} m / attack damage {damage:F1} / " +
            $"{strideScale:P0} stride calibration / " +
            "Mixamo 3-spine body separation / " +
            "Mixamo Hips in-place attack pipeline.");
        Finish(true);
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
        if (target != null)
        {
            Object.Destroy(target.gameObject);
            target = null;
        }
        if (!passed)
            Debug.LogError("[MonkCharacterValidation] FAILED.");

        SessionState.EraseInt(StageKey);
        Unsubscribe();
        if (EditorApplication.isPlaying)
        {
            EditorApplication.isPlaying = false;
            EditorApplication.delayCall += RestoreOriginalScene;
        }
        else
        {
            RestoreOriginalScene();
        }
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
        {
            EditorApplication.delayCall += RunRequestedValidation;
            return;
        }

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
