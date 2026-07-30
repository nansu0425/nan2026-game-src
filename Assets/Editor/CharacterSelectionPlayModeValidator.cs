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
    const string StageSessionKey =
        "NAN2026.CharacterSelectionValidation.Stage";

    enum Stage
    {
        Idle,
        WaitingForSelectionScreen,
        WaitingForScreenshot,
        WaitingAfterSelection,
    }

    static Stage stage;
    static double stageStartedAt;
    static bool subscribed;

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
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            return;

        EditorSceneManager.OpenScene(ScenePath);
        Subscribe();
        SetStage(Stage.WaitingForSelectionScreen);
        EditorApplication.isPlaying = true;
    }

    static void RunRequestedValidation()
    {
        if (!File.Exists(RequestPath))
            return;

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
                SelectWarriorCard();
                return;
            }

            if (stage == Stage.WaitingAfterSelection)
                ValidateSelectedWarrior();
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
            screen.InteractableCardCount != 1)
        {
            throw new System.InvalidOperationException(
                $"Expected four cards and one selectable card, got " +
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

        Directory.CreateDirectory("Logs");
        ScreenCapture.CaptureScreenshot(ScreenshotPath);
        SetStage(Stage.WaitingForScreenshot);
    }

    static void SelectWarriorCard()
    {
        CharacterSelectionScreen screen =
            Object.FindFirstObjectByType<CharacterSelectionScreen>();
        if (screen == null || !screen.IsVisible)
            throw new MissingReferenceException(
                "Character selection screen disappeared before click.");

        Button[] buttons =
            screen.GetComponentsInChildren<Button>(true);
        Button selectableButton = null;
        int selectableCount = 0;
        for (int index = 0; index < buttons.Length; index++)
        {
            if (!buttons[index].interactable)
                continue;

            selectableButton = buttons[index];
            selectableCount++;
        }

        if (buttons.Length != 4 ||
            selectableCount != 1 ||
            selectableButton == null)
        {
            throw new System.InvalidOperationException(
                "Character card Button wiring is invalid.");
        }

        selectableButton.onClick.Invoke();
        SetStage(Stage.WaitingAfterSelection);
    }

    static void ValidateSelectedWarrior()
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
            host.ActiveCharacter.Id != PlayerCharacterId.Warrior)
        {
            throw new System.InvalidOperationException(
                "Warrior was not activated after clicking its card.");
        }
        if (controller.IsExternalInputBlocked)
            throw new System.InvalidOperationException(
                "Gameplay input remained locked after selection.");
        if (!Mathf.Approximately(Time.timeScale, 1f))
            throw new System.InvalidOperationException(
                "Time scale was not restored after selection.");

        Debug.Log(
            "[CharacterSelectionValidation] PASS: " +
            "4 cards / 1 selectable / Warrior activation / input unlock.");
        Finish(true);
    }

    static void Finish(bool passed)
    {
        if (!passed)
        {
            Debug.LogError(
                "[CharacterSelectionValidation] FAILED.");
        }

        SessionState.EraseInt(StageSessionKey);
        Unsubscribe();
        if (EditorApplication.isPlaying)
            EditorApplication.isPlaying = false;
    }

    static void SetStage(Stage next)
    {
        stage = next;
        stageStartedAt = EditorApplication.timeSinceStartup;
        SessionState.SetInt(StageSessionKey, (int)next);
    }
}
