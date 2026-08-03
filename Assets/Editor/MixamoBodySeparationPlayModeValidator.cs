using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Focused runtime smoke test for Mixamo three-spine body separation.
/// It intentionally ignores unrelated combat and training-dummy scene state.
/// </summary>
[InitializeOnLoad]
public static class MixamoBodySeparationPlayModeValidator
{
    const string RequestPath =
        "Library/MixamoBodySeparationValidation.request";
    const string ScenePath =
        "Assets/Scenes/SampleSceneChanpago.unity";
    const string StageKey =
        "NAN2026.MixamoBodySeparationValidation.Stage";
    const string OriginalSceneKey =
        "NAN2026.MixamoBodySeparationValidation.OriginalScene";
    const string BatchKey =
        "NAN2026.MixamoBodySeparationValidation.Batch";
    const string CompletionKey =
        "NAN2026.MixamoBodySeparationValidation.Completion";
    const string PassedKey =
        "NAN2026.MixamoBodySeparationValidation.Passed";
    const int ExpectedMixamoSpineCount = 3;
    const float ValidationAimYaw = 36f;

    enum Stage
    {
        Idle,
        WaitingForSelection,
        WaitingForRuntime,
    }

    static Stage stage;
    static double stageStartedAt;
    static bool subscribed;

    static MixamoBodySeparationPlayModeValidator()
    {
        stage = (Stage)SessionState.GetInt(StageKey, (int)Stage.Idle);
        if (stage != Stage.Idle)
            Subscribe();
        if (SessionState.GetBool(CompletionKey, false))
            EditorApplication.delayCall += CompleteAfterPlayMode;
        EditorApplication.delayCall += RunRequestedValidation;
    }

    [MenuItem("NAN2026/Characters/Validate Mixamo Body Separation")]
    public static void Validate()
    {
        SessionState.SetBool(BatchKey, false);
        StartValidation();
    }

    public static void ValidateBatch()
    {
        SessionState.SetBool(BatchKey, true);
        StartValidation();
    }

    static void StartValidation()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            return;

        SessionState.SetString(
            OriginalSceneKey,
            SceneManager.GetActiveScene().path);
        if (SceneManager.GetActiveScene().path != ScenePath)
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

        double delay = stage == Stage.WaitingForSelection ? 0.6d : 0.5d;
        if (EditorApplication.timeSinceStartup - stageStartedAt < delay)
            return;

        try
        {
            if (stage == Stage.WaitingForSelection)
                SelectSorceress();
            else if (stage == Stage.WaitingForRuntime)
                ValidateSorceressPipeline();
        }
        catch (System.Exception exception)
        {
            Debug.LogException(exception);
            Finish(false);
        }
    }

    static void SelectSorceress()
    {
        CharacterSelectionScreen screen =
            Object.FindFirstObjectByType<CharacterSelectionScreen>();
        if (screen == null ||
            !screen.IsVisible ||
            !screen.TrySelect(PlayerCharacterId.Sorceress))
        {
            throw new System.InvalidOperationException(
                "Sorceress could not be selected for Mixamo body validation.");
        }

        SetStage(Stage.WaitingForRuntime);
    }

    static void ValidateSorceressPipeline()
    {
        PlayerCharacterHost host =
            Object.FindFirstObjectByType<PlayerCharacterHost>();
        WebGLTestPlayerController controller =
            Object.FindFirstObjectByType<WebGLTestPlayerController>();
        MannyMarkerSyncedLocomotion locomotion =
            controller != null ? controller.MarkerSyncedLocomotion : null;
        if (host == null ||
            controller == null ||
            host.ActiveCharacter == null ||
            host.ActiveCharacter.Id != PlayerCharacterId.Sorceress ||
            host.ActiveVisual == null ||
            locomotion == null ||
            !locomotion.IsGraphReady ||
            !locomotion.UsesAnimationJobsForBodySeparation ||
            locomotion.ProceduralSpineBoneCount !=
                ExpectedMixamoSpineCount ||
            FindDescendant(
                host.ActiveVisual.transform,
                "mixamorig:Spine") == null ||
            FindDescendant(
                host.ActiveVisual.transform,
                "mixamorig:Spine1") == null ||
            FindDescendant(
                host.ActiveVisual.transform,
                "mixamorig:Spine2") == null)
        {
            throw new System.InvalidOperationException(
                "Sorceress Mixamo body-separation graph is invalid.");
        }

        locomotion.SetUpperBodyAim(ValidationAimYaw, 1f);
        if (!Mathf.Approximately(
                locomotion.CurrentLocomotionBranchUpperBodyAimYaw,
                ValidationAimYaw))
        {
            throw new System.InvalidOperationException(
                "Sorceress upper-body aim yaw did not reach the animation job.");
        }

        Debug.Log(
            "[MixamoBodySeparationValidation] PASS: Sorceress / " +
            "Mixamo Spine + Spine1 + Spine2 / lower-body orientation warp / " +
            $"upper-body aim {ValidationAimYaw:F0} degrees.");
        Finish(true);
    }

    static Transform FindDescendant(Transform root, string objectName)
    {
        if (root.name == objectName)
            return root;
        for (int index = 0; index < root.childCount; index++)
        {
            Transform result =
                FindDescendant(root.GetChild(index), objectName);
            if (result != null)
                return result;
        }
        return null;
    }

    static void Finish(bool passed)
    {
        if (!passed)
            Debug.LogError("[MixamoBodySeparationValidation] FAILED.");

        SessionState.EraseInt(StageKey);
        SessionState.SetBool(PassedKey, passed);
        SessionState.SetBool(CompletionKey, true);
        Unsubscribe();
        if (EditorApplication.isPlaying)
            EditorApplication.isPlaying = false;
        EditorApplication.delayCall += CompleteAfterPlayMode;
    }

    static void CompleteAfterPlayMode()
    {
        if (!SessionState.GetBool(CompletionKey, false))
            return;
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorApplication.delayCall += CompleteAfterPlayMode;
            return;
        }

        bool passed = SessionState.GetBool(PassedKey, false);
        bool batch =
            Application.isBatchMode &&
            SessionState.GetBool(BatchKey, false);
        string originalScene =
            SessionState.GetString(OriginalSceneKey, string.Empty);
        SessionState.EraseBool(CompletionKey);
        SessionState.EraseBool(PassedKey);
        SessionState.EraseBool(BatchKey);
        SessionState.EraseString(OriginalSceneKey);

        if (batch)
        {
            EditorApplication.Exit(passed ? 0 : 1);
            return;
        }

        if (!string.IsNullOrEmpty(originalScene) &&
            File.Exists(originalScene) &&
            SceneManager.GetActiveScene().path != originalScene)
        {
            EditorSceneManager.OpenScene(originalScene);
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
}
