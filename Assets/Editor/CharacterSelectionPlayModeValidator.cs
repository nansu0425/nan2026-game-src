using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// One-shot runtime validation for the SampleSceneChanpago character picker.
/// </summary>
[InitializeOnLoad]
public static class CharacterSelectionPlayModeValidator
{
    const string RequestPath =
        "Library/CharacterSelectionValidation.request";
    const string ScenePath =
        "Assets/Scenes/SampleSceneChanpago.unity";
    const string ScreenshotPath =
        "Logs/CharacterSelection_UI.png";
    const string MeteorScreenshotPath =
        "Logs/SorceressMeteor_E.png";
    const string StageSessionKey =
        "NAN2026.CharacterSelectionValidation.Stage";
    const string BatchExitSessionKey =
        "NAN2026.CharacterSelectionValidation.BatchExit";

    enum Stage
    {
        Idle,
        WaitingForSelectionScreen,
        WaitingForScreenshot,
        WaitingAfterSorceressSelection,
        WaitingForMovement,
        WaitingForFireBoltImpact,
        WaitingForMeteorImpact,
        WaitingForMeteorBurnTick,
    }

    static Stage stage;
    static double stageStartedAt;
    static bool subscribed;
    static Vector3 movementStartPosition;
    static float validatedMovementDistance;
    static EnemyHealth fireBoltDummy;
    static int fireBoltFiredCountBeforeTest;
    static EnemyHealth meteorDummy;
    static int meteorImpactCountBeforeTest;
    static float meteorHealthAfterImpact;
    static StationaryEnemyDummy sceneTrainingDummy;
    static Vector3 sceneTrainingDummyStartPosition;
    static int sceneTrainingDummyAttackCount;

    static CharacterSelectionPlayModeValidator()
    {
        stage =
            (Stage)SessionState.GetInt(
                StageSessionKey,
                (int)Stage.Idle);
        if (stage != Stage.Idle)
        {
            stageStartedAt = EditorApplication.timeSinceStartup;
            Subscribe();
        }

        EditorApplication.delayCall += RunRequestedValidation;
    }

    [MenuItem("NAN2026/Characters/Validate Character Selection")]
    public static void Validate()
    {
        SessionState.EraseBool(BatchExitSessionKey);
        StartValidation();
    }

    static void StartValidation()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            return;

        EditorSceneManager.OpenScene(ScenePath);
        Subscribe();
        SetStage(Stage.WaitingForSelectionScreen);
        EditorApplication.isPlaying = true;
    }

    public static void ValidateBatch()
    {
        SessionState.SetBool(BatchExitSessionKey, true);
        StartValidation();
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

    static void Update()
    {
        if (!EditorApplication.isPlaying)
        {
            if (stage != Stage.WaitingForSelectionScreen)
                Unsubscribe();
            return;
        }

        if (EditorApplication.timeSinceStartup - stageStartedAt < 0.5d)
            return;

        try
        {
            if (stage == Stage.WaitingForSelectionScreen)
            {
                ValidateSelectionScreen();
                return;
            }

            if (stage == Stage.WaitingForScreenshot)
            {
                SelectSorceressCard();
                return;
            }

            if (stage == Stage.WaitingAfterSorceressSelection)
            {
                ValidateSelectedSorceress();
                return;
            }

            if (stage == Stage.WaitingForMovement)
            {
                ValidateSorceressMovement();
                return;
            }

            if (stage == Stage.WaitingForFireBoltImpact)
            {
                ValidateFireBoltImpact();
                return;
            }

            if (stage == Stage.WaitingForMeteorImpact)
            {
                ValidateMeteorImpact();
                return;
            }

            if (stage == Stage.WaitingForMeteorBurnTick)
                ValidateMeteorBurnTick();
        }
        catch (System.Exception exception)
        {
            Debug.LogException(exception);
            Finish(false);
        }
    }

    static void ValidateSelectionScreen()
    {
        CharacterSelectionScreen screen =
            Object.FindFirstObjectByType<CharacterSelectionScreen>();
        PlayerCharacterHost host =
            Object.FindFirstObjectByType<PlayerCharacterHost>();
        WebGLTestPlayerController controller =
            Object.FindFirstObjectByType<WebGLTestPlayerController>();

        if (screen == null || host == null || controller == null)
            throw new MissingReferenceException(
                "Character selection runtime components are missing.");
        if (!screen.IsVisible)
            throw new System.InvalidOperationException(
                "Character selection screen is not visible on scene start.");
        if (screen.CardCount != 4 ||
            screen.InteractableCardCount != 3)
        {
            throw new System.InvalidOperationException(
                $"Expected four cards and three selectable cards, got " +
                $"{screen.CardCount} and {screen.InteractableCardCount}.");
        }
        if (!host.IsSelectionPending ||
            host.HasActiveVisual ||
            !controller.IsExternalInputBlocked)
        {
            throw new System.InvalidOperationException(
                "The player was not correctly locked before selection.");
        }
        if (!Mathf.Approximately(Time.timeScale, 0f))
            throw new System.InvalidOperationException(
                "The scene is not paused while the picker is open.");

        StationaryEnemyDummy[] sceneDummies =
            Object.FindObjectsByType<StationaryEnemyDummy>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None);
        if (sceneDummies.Length != 1 ||
            sceneDummies[0].Controller == null ||
            sceneDummies[0].Health == null ||
            !sceneDummies[0].HasMovementDisabled ||
            !sceneDummies[0].HasCombatDisabled)
        {
            throw new System.InvalidOperationException(
                "Expected exactly one initialized stationary training dummy.");
        }

        sceneTrainingDummy = sceneDummies[0];
        sceneTrainingDummyStartPosition =
            sceneTrainingDummy.transform.position;
        sceneTrainingDummyAttackCount = 0;
        sceneTrainingDummy.Controller.AttackStarted +=
            CountSceneTrainingDummyAttack;

        Directory.CreateDirectory("Logs");
        ScreenCapture.CaptureScreenshot(ScreenshotPath);
        SetStage(Stage.WaitingForScreenshot);
    }

    static void SelectSorceressCard()
    {
        CharacterSelectionScreen screen =
            Object.FindFirstObjectByType<CharacterSelectionScreen>();
        if (screen == null || !screen.IsVisible)
            throw new MissingReferenceException(
                "Character selection screen disappeared before click.");

        Button[] buttons =
            screen.GetComponentsInChildren<Button>(true);
        Button sorceressButton = null;
        int selectableCount = 0;
        for (int index = 0; index < buttons.Length; index++)
        {
            if (!buttons[index].interactable)
                continue;

            selectableCount++;
            if (buttons[index].gameObject.name == "Card_Sorceress")
                sorceressButton = buttons[index];
        }

        if (buttons.Length != 4 ||
            selectableCount != 3 ||
            sorceressButton == null)
        {
            throw new System.InvalidOperationException(
                "Character card Button wiring is invalid.");
        }

        sorceressButton.onClick.Invoke();
        SetStage(Stage.WaitingAfterSorceressSelection);
    }

    static void ValidateSelectedSorceress()
    {
        CharacterSelectionScreen screen =
            Object.FindFirstObjectByType<CharacterSelectionScreen>();
        PlayerCharacterHost host =
            Object.FindFirstObjectByType<PlayerCharacterHost>();
        WebGLTestPlayerController controller =
            Object.FindFirstObjectByType<WebGLTestPlayerController>();

        if (screen == null || host == null || controller == null)
            throw new MissingReferenceException(
                "Runtime components disappeared after selection.");
        if (screen.IsVisible)
            throw new System.InvalidOperationException(
                "Character selection screen did not close.");
        if (host.IsSelectionPending ||
            !host.HasActiveVisual ||
            host.ActiveCharacter == null ||
            host.ActiveCharacter.Id != PlayerCharacterId.Sorceress)
        {
            throw new System.InvalidOperationException(
                "Sorceress was not activated after clicking its card.");
        }
        if (controller.IsExternalInputBlocked)
            throw new System.InvalidOperationException(
                "Gameplay input remained locked after selection.");
        if (!Mathf.Approximately(Time.timeScale, 1f))
            throw new System.InvalidOperationException(
                "Time scale was not restored after selection.");

        MannyMarkerSyncedLocomotion locomotion =
            controller.MarkerSyncedLocomotion;
        SorceressFireBoltSkill fireBolt =
            host.ActiveVisual.GetComponent<SorceressFireBoltSkill>();
        SorceressMeteorSkill meteor =
            host.ActiveVisual.GetComponent<SorceressMeteorSkill>();
        if (locomotion == null ||
            !locomotion.IsGraphReady ||
            !locomotion.HasValidRollClips ||
            locomotion.HasValidAttackClips ||
            !locomotion.HasValidRoarClip ||
            !locomotion.HasValidUpperBodyAttackClip ||
            !locomotion.UsesUpperBodyAttackLayer ||
            !locomotion.UsesAnimationJobsForBodySeparation ||
            locomotion.ProceduralSpineBoneCount != 3 ||
            !UsesSorceressMixamoLocomotion(locomotion) ||
            fireBolt == null ||
            !fireBolt.HasValidVisuals ||
            meteor == null ||
            !meteor.HasValidVisuals ||
            host.ActiveVisual.name != "SorceressVisual" ||
            !ContainsNamedTransform(
                host.ActiveVisual.transform,
                "mixamorig:Hips") ||
            !ContainsNamedTransform(
                host.ActiveVisual.transform,
                "mixamorig:Spine") ||
            ContainsNamedTransform(
                host.ActiveVisual.transform,
                "DarkKnightSword"))
        {
            throw new System.InvalidOperationException(
                "Sorceress visual asset or its gameplay setup is invalid.");
        }

        MonoBehaviour[] behaviours =
            host.ActiveVisual.GetComponentsInChildren<MonoBehaviour>(true);
        for (int index = 0; index < behaviours.Length; index++)
        {
            MonoBehaviour behaviour = behaviours[index];
            if (behaviour == null ||
                behaviour is DarkKnightRollClothController)
            {
                continue;
            }

            if (behaviour.GetType().Name.StartsWith("DarkKnight"))
            {
                throw new System.InvalidOperationException(
                    $"Warrior component remained on Sorceress: " +
                    $"{behaviour.GetType().Name}.");
            }
        }

        movementStartPosition = host.transform.position;
        controller.SetEditorMovementOverride(Vector2.up);
        SetStage(Stage.WaitingForMovement);
    }

    static bool UsesSorceressMixamoLocomotion(
        MannyMarkerSyncedLocomotion locomotion)
    {
        const string mixamoRoot = "Assets/Animations/Mixamo/";
        const string profilePath =
            "Assets/Characters/Sorceress/Animations/Default/Generated/" +
            "SorceressLocomotionSyncProfile.asset";
        const string castPath =
            "Assets/Characters/Sorceress/Animations/Default/" +
            "Sorceress@MagicAreaAttack2H01.fbx";
        const string upperBodyAttackPath =
            "Assets/Characters/Sorceress/Animations/Default/Generated/" +
            "SorceressMagicAttack1H01_UpperBody.anim";

        if (locomotion.SyncProfile == null ||
            AssetDatabase.GetAssetPath(locomotion.SyncProfile) != profilePath ||
            AssetDatabase.GetAssetPath(locomotion.RoarClip) != castPath ||
            AssetDatabase.GetAssetPath(locomotion.UpperBodyAttackClip) !=
                upperBodyAttackPath ||
            !UsesOnlyMixamoClips(
                locomotion.SyncProfile.WalkClips,
                mixamoRoot) ||
            !UsesOnlyMixamoClips(
                locomotion.SyncProfile.JogClips,
                mixamoRoot))
        {
            return false;
        }

        AnimationClip[] rollClips = locomotion.RollClips;
        for (int index = 0; index < rollClips.Length; index++)
        {
            if (!AssetDatabase.GetAssetPath(rollClips[index]).StartsWith(
                    mixamoRoot,
                    System.StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    static bool UsesOnlyMixamoClips(
        MannyLocomotionSyncClip[] clips,
        string mixamoRoot)
    {
        for (int index = 0; index < clips.Length; index++)
        {
            if (clips[index] == null ||
                clips[index].Clip == null ||
                !AssetDatabase.GetAssetPath(clips[index].Clip).StartsWith(
                    mixamoRoot,
                    System.StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    static void ValidateSorceressMovement()
    {
        PlayerCharacterHost host =
            Object.FindFirstObjectByType<PlayerCharacterHost>();
        WebGLTestPlayerController controller =
            Object.FindFirstObjectByType<WebGLTestPlayerController>();
        if (host == null || controller == null)
        {
            throw new MissingReferenceException(
                "Runtime components disappeared during movement validation.");
        }

        controller.SetEditorMovementOverride(null);
        Vector3 displacement = host.transform.position - movementStartPosition;
        displacement.y = 0f;
        if (displacement.magnitude < 0.25f)
        {
            throw new System.InvalidOperationException(
                "Sorceress player root did not move after directional input " +
                $"({displacement.magnitude:F3}m).");
        }

        validatedMovementDistance = displacement.magnitude;
        SorceressFireBoltSkill fireBolt =
            host.ActiveVisual.GetComponent<SorceressFireBoltSkill>();
        if (fireBolt == null)
            throw new MissingReferenceException(
                "Sorceress Firebolt disappeared during movement validation.");

        GameObject dummy = new("SorceressFireBoltValidationTarget");
        dummy.layer = 8;
        dummy.transform.position =
            host.transform.position +
            Vector3.up * 0.8f +
            Vector3.forward * 4f;
        SphereCollider collider = dummy.AddComponent<SphereCollider>();
        collider.radius = 0.5f;
        fireBoltDummy = dummy.AddComponent<EnemyHealth>();
        fireBoltDummy.ResetHealth(100f);

        fireBoltFiredCountBeforeTest = fireBolt.FiredCount;
        fireBolt.FireForValidation(Vector3.forward);
        SetStage(Stage.WaitingForFireBoltImpact);
    }

    static void ValidateFireBoltImpact()
    {
        PlayerCharacterHost host =
            Object.FindFirstObjectByType<PlayerCharacterHost>();
        if (host == null || host.ActiveVisual == null || fireBoltDummy == null)
        {
            throw new MissingReferenceException(
                "Firebolt validation objects disappeared before impact.");
        }

        SorceressFireBoltSkill fireBolt =
            host.ActiveVisual.GetComponent<SorceressFireBoltSkill>();
        if (fireBolt == null ||
            fireBolt.FiredCount != fireBoltFiredCountBeforeTest + 1)
        {
            throw new System.InvalidOperationException(
                "Firebolt was not spawned exactly once.");
        }
        if (fireBoltDummy.Current >= fireBoltDummy.Max)
        {
            throw new System.InvalidOperationException(
                "Firebolt did not damage the enemy target.");
        }

        float dealtDamage = fireBoltDummy.Max - fireBoltDummy.Current;
        Object.Destroy(fireBoltDummy.gameObject);
        fireBoltDummy = null;

        SorceressMeteorSkill meteor =
            host.ActiveVisual.GetComponent<SorceressMeteorSkill>();
        if (meteor == null)
            throw new MissingReferenceException(
                "Sorceress Meteor disappeared during validation.");

        GameObject dummy = new("SorceressMeteorValidationTarget");
        dummy.layer = 8;
        dummy.transform.position =
            host.transform.position + Vector3.forward * 5f + Vector3.up * 0.5f;
        SphereCollider collider = dummy.AddComponent<SphereCollider>();
        collider.radius = 0.5f;
        meteorDummy = dummy.AddComponent<EnemyHealth>();
        meteorDummy.ResetHealth(200f);
        meteorImpactCountBeforeTest = meteor.ImpactCount;
        if (!meteor.CastForValidation(dummy.transform.position))
        {
            throw new System.InvalidOperationException(
                "Sorceress Meteor validation cast was rejected.");
        }

        Debug.Log(
            "[CharacterSelectionValidation] Firebolt subtest PASS: " +
            $"damage {dealtDamage:F1}.");
        SetStage(Stage.WaitingForMeteorImpact);
    }

    static void ValidateMeteorImpact()
    {
        PlayerCharacterHost host =
            Object.FindFirstObjectByType<PlayerCharacterHost>();
        if (host == null || host.ActiveVisual == null || meteorDummy == null)
        {
            throw new MissingReferenceException(
                "Meteor validation objects disappeared before impact.");
        }

        SorceressMeteorSkill meteor =
            host.ActiveVisual.GetComponent<SorceressMeteorSkill>();
        if (meteor == null)
            throw new MissingReferenceException(
                "Sorceress Meteor component disappeared before impact.");

        if (meteor.ImpactCount == meteorImpactCountBeforeTest)
        {
            if (EditorApplication.timeSinceStartup - stageStartedAt < 3d)
                return;
            throw new System.TimeoutException(
                "Sorceress Meteor did not impact within three seconds.");
        }
        if (meteor.ImpactCount != meteorImpactCountBeforeTest + 1 ||
            meteorDummy.Current >= meteorDummy.Max ||
            meteor.LastBurningGround == null)
        {
            throw new System.InvalidOperationException(
                "Meteor impact damage or burning ground was not created.");
        }

        meteorHealthAfterImpact = meteorDummy.Current;
        CaptureMeteorScreenshot();
        SetStage(Stage.WaitingForMeteorBurnTick);
    }

    static void ValidateMeteorBurnTick()
    {
        PlayerCharacterHost host =
            Object.FindFirstObjectByType<PlayerCharacterHost>();
        WebGLTestPlayerController controller =
            Object.FindFirstObjectByType<WebGLTestPlayerController>();
        if (host == null ||
            host.ActiveVisual == null ||
            controller == null ||
            meteorDummy == null)
        {
            throw new MissingReferenceException(
                "Meteor validation objects disappeared before burn tick.");
        }

        SorceressMeteorSkill meteor =
            host.ActiveVisual.GetComponent<SorceressMeteorSkill>();
        if (meteor == null ||
            meteor.LastBurningGround == null ||
            meteor.LastBurningGround.DamageTickCount < 1 ||
            meteorDummy.Current >= meteorHealthAfterImpact ||
            meteor.IsCasting ||
            controller.IsPerformingScriptedAction)
        {
            throw new System.InvalidOperationException(
                "Meteor burn damage or cast recovery did not complete.");
        }

        float impactDamage = meteorDummy.Max - meteorHealthAfterImpact;
        float burnDamage = meteorHealthAfterImpact - meteorDummy.Current;
        if (sceneTrainingDummy == null ||
            !sceneTrainingDummy.HasMovementDisabled ||
            !sceneTrainingDummy.HasCombatDisabled ||
            sceneTrainingDummyAttackCount != 0 ||
            Vector3.Distance(
                sceneTrainingDummy.transform.position,
                sceneTrainingDummyStartPosition) > 0.001f)
        {
            throw new System.InvalidOperationException(
                "The scene training dummy moved or attempted to attack.");
        }

        Object.Destroy(meteorDummy.gameObject);
        meteorDummy = null;
        Debug.Log(
            "[CharacterSelectionValidation] PASS: " +
            "4 cards / 3 selectable / authored Sorceress visual / " +
            $"WASD root movement {validatedMovementDistance:F3}m / " +
            "Mixamo 3-spine body separation / " +
            $"Meteor impact {impactDamage:F1} / burn {burnDamage:F1} / " +
            "stationary dummy stable.");
        Finish(true);
    }

    static void Finish(bool passed)
    {
        WebGLTestPlayerController controller =
            Object.FindFirstObjectByType<WebGLTestPlayerController>();
        if (controller != null)
            controller.SetEditorMovementOverride(null);
        if (fireBoltDummy != null)
        {
            Object.Destroy(fireBoltDummy.gameObject);
            fireBoltDummy = null;
        }
        if (meteorDummy != null)
        {
            Object.Destroy(meteorDummy.gameObject);
            meteorDummy = null;
        }
        if (sceneTrainingDummy != null &&
            sceneTrainingDummy.Controller != null)
        {
            sceneTrainingDummy.Controller.AttackStarted -=
                CountSceneTrainingDummyAttack;
            sceneTrainingDummy = null;
        }

        if (!passed)
        {
            Debug.LogError(
                "[CharacterSelectionValidation] FAILED.");
        }

        SessionState.EraseInt(StageSessionKey);
        Unsubscribe();
        if (EditorApplication.isPlaying)
            EditorApplication.isPlaying = false;

        if (Application.isBatchMode &&
            SessionState.GetBool(BatchExitSessionKey, false))
        {
            SessionState.EraseBool(BatchExitSessionKey);
            EditorApplication.delayCall +=
                () => EditorApplication.Exit(passed ? 0 : 1);
        }
        else
        {
            SessionState.EraseBool(BatchExitSessionKey);
        }
    }

    static void SetStage(Stage next)
    {
        stage = next;
        stageStartedAt = EditorApplication.timeSinceStartup;
        SessionState.SetInt(StageSessionKey, (int)next);
    }

    static void CountSceneTrainingDummyAttack(EnemyController _)
    {
        sceneTrainingDummyAttackCount++;
    }

    static void CaptureMeteorScreenshot()
    {
        WebGLTestPlayerController controller =
            Object.FindFirstObjectByType<WebGLTestPlayerController>();
        Camera camera =
            controller != null && controller.FollowCamera != null
                ? controller.FollowCamera.GetComponent<Camera>()
                : null;
        if (camera == null)
            return;

        const int Width = 960;
        const int Height = 540;
        RenderTexture target = RenderTexture.GetTemporary(
            Width,
            Height,
            24,
            RenderTextureFormat.ARGB32);
        RenderTexture previousTarget = camera.targetTexture;
        RenderTexture previousActive = RenderTexture.active;
        Texture2D screenshot = new(Width, Height, TextureFormat.RGB24, false);
        try
        {
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            screenshot.ReadPixels(new Rect(0f, 0f, Width, Height), 0, 0);
            screenshot.Apply();
            File.WriteAllBytes(
                MeteorScreenshotPath,
                screenshot.EncodeToPNG());
        }
        finally
        {
            camera.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(target);
            Object.DestroyImmediate(screenshot);
        }
    }

    static bool ContainsNamedTransform(Transform root, string objectName)
    {
        if (root.name == objectName)
            return true;

        for (int index = 0; index < root.childCount; index++)
        {
            if (ContainsNamedTransform(root.GetChild(index), objectName))
                return true;
        }

        return false;
    }
}
