using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class DarkKnightPlayerSetup
{
    const string SetupRequestPath =
        "Library/DarkKnightPlayerSetup.request";
    const string ScenePath =
        "Assets/Scenes/SampleSceneChanpago.unity";
    const string SourceModelPath =
        "Assets/Dark_Knight/Meshes/Male/SKM_DKM_Full.fbx";
    const string MannyVisualPrefabPath =
        "Assets/Characters/Manny/Prefabs/Default/MannyPlayerVisual.prefab";
    const string MannyControllerPath =
        "Assets/Characters/Manny/Controllers/Default/MannyLocomotion.controller";
    const string OutputFolder =
        "Assets/Characters/DarkKnight/Prefabs/Default";
    const string OutputPrefabPath =
        OutputFolder + "/DarkKnightMalePlayerVisual.prefab";
    const string PlayerName = "Basic Character";
    const string VisualName = "DarkKnightMalePlayerVisual";

    static bool scheduled;

    static DarkKnightPlayerSetup()
    {
        if (File.Exists(SetupRequestPath))
            Schedule();
    }

    [MenuItem("Tools/NAN2026/Replace Player Visual With Dark Knight Male")]
    public static void ReplacePlayerVisualFromMenu()
    {
        Run(showDialogOnFailure: true);
    }

    static void Schedule()
    {
        if (scheduled)
            return;

        scheduled = true;
        EditorApplication.delayCall += RunScheduled;
    }

    static void RunScheduled()
    {
        scheduled = false;

        if (!File.Exists(SetupRequestPath))
            return;

        if (EditorApplication.isCompiling ||
            EditorApplication.isUpdating ||
            EditorApplication.isPlayingOrWillChangePlaymode ||
            BuildPipeline.isBuildingPlayer)
        {
            Schedule();
            return;
        }

        Run(showDialogOnFailure: false);
    }

    static void Run(bool showDialogOnFailure)
    {
        try
        {
            GameObject sourceModel =
                AssetDatabase.LoadAssetAtPath<GameObject>(SourceModelPath);
            GameObject mannyVisual =
                AssetDatabase.LoadAssetAtPath<GameObject>(MannyVisualPrefabPath);
            RuntimeAnimatorController controller =
                AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(
                    MannyControllerPath);

            if (sourceModel == null)
                throw new InvalidOperationException(
                    "Dark Knight male full mesh was not found at " +
                    SourceModelPath + ".");
            if (mannyVisual == null)
                throw new InvalidOperationException(
                    "The current Manny player visual prefab was not found.");
            if (controller == null)
                throw new InvalidOperationException(
                    "The current Manny locomotion controller was not found.");

            MannyMarkerSyncedLocomotion sourceLocomotion =
                mannyVisual.GetComponent<MannyMarkerSyncedLocomotion>();
            if (sourceLocomotion == null)
                throw new InvalidOperationException(
                    "MannyPlayerVisual has no marker-synchronized locomotion " +
                    "component to copy.");

            EnsureFolder(OutputFolder);
            GameObject darkKnightVisual = CreateVisualPrefab(
                sourceModel,
                sourceLocomotion,
                controller);

            ReplaceVisualInScene(darkKnightVisual, controller);
            AssetDatabase.SaveAssets();

            if (File.Exists(SetupRequestPath))
                File.Delete(SetupRequestPath);

            Debug.Log(
                "NAN2026_DARK_KNIGHT_SETUP: PASS - Basic Character now uses " +
                "Meshes/Male/SKM_DKM_Full with the existing locomotion and " +
                "player setup.");
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            if (showDialogOnFailure)
            {
                EditorUtility.DisplayDialog(
                    "Dark Knight player setup failed",
                    exception.Message,
                    "OK");
            }
        }
    }

    static GameObject CreateVisualPrefab(
        GameObject sourceModel,
        MannyMarkerSyncedLocomotion sourceLocomotion,
        RuntimeAnimatorController controller)
    {
        Scene previewScene = EditorSceneManager.NewPreviewScene();
        try
        {
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(
                sourceModel,
                previewScene);
            if (instance == null)
                throw new InvalidOperationException(
                    "Failed to instantiate the Dark Knight male model.");

            instance.name = VisualName;
            instance.transform.SetPositionAndRotation(
                Vector3.zero,
                Quaternion.identity);
            instance.transform.localScale = Vector3.one;

            Animator animator = instance.GetComponent<Animator>();
            if (animator == null)
                animator = instance.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;

            MannyMarkerSyncedLocomotion locomotion =
                instance.GetComponent<MannyMarkerSyncedLocomotion>();
            if (locomotion == null)
                locomotion = instance.AddComponent<MannyMarkerSyncedLocomotion>();
            EditorUtility.CopySerialized(sourceLocomotion, locomotion);

            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(
                instance,
                OutputPrefabPath,
                out bool success);
            if (!success || prefab == null)
                throw new InvalidOperationException(
                    "Failed to save " + OutputPrefabPath + ".");

            return prefab;
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(previewScene);
        }
    }

    static void ReplaceVisualInScene(
        GameObject visualPrefab,
        RuntimeAnimatorController controller)
    {
        Scene activeScene = SceneManager.GetActiveScene();
        if (activeScene.IsValid() && activeScene.isDirty)
        {
            throw new InvalidOperationException(
                "The active scene has unsaved changes. Save or discard them, " +
                "then run the Dark Knight setup again.");
        }

        Scene scene = activeScene.path == ScenePath
            ? activeScene
            : EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        GameObject player = GameObject.Find(PlayerName);
        if (player == null)
            throw new InvalidOperationException(
                PlayerName + " was not found in " + ScenePath + ".");

        WebGLTestPlayerController playerController =
            player.GetComponent<WebGLTestPlayerController>();
        if (playerController == null)
            throw new InvalidOperationException(
                "WebGLTestPlayerController was not found on " + PlayerName + ".");

        GameObject visual = (GameObject)PrefabUtility.InstantiatePrefab(
            visualPrefab,
            scene);
        if (visual == null)
            throw new InvalidOperationException(
                "Failed to instantiate the Dark Knight player visual.");

        visual.name = VisualName;
        visual.transform.SetParent(player.transform, false);
        visual.transform.localPosition = Vector3.zero;
        visual.transform.localRotation = Quaternion.identity;
        visual.transform.localScale = Vector3.one;

        Animator animator = visual.GetComponent<Animator>();
        if (animator == null)
        {
            UnityEngine.Object.DestroyImmediate(visual);
            throw new InvalidOperationException(
                "The generated Dark Knight visual has no Animator.");
        }

        animator.runtimeAnimatorController = controller;
        animator.applyRootMotion = false;
        GroundVisual(player, visual);

        Transform oldManny = player.transform.Find("MannyVisual");
        if (oldManny != null)
            UnityEngine.Object.DestroyImmediate(oldManny.gameObject);

        Transform oldDarkKnight =
            FindOtherDirectChild(player.transform, VisualName, visual.transform);
        if (oldDarkKnight != null)
            UnityEngine.Object.DestroyImmediate(oldDarkKnight.gameObject);

        MeshRenderer primitiveRenderer = player.GetComponent<MeshRenderer>();
        if (primitiveRenderer != null)
            UnityEngine.Object.DestroyImmediate(primitiveRenderer);

        MeshFilter primitiveFilter = player.GetComponent<MeshFilter>();
        if (primitiveFilter != null)
            UnityEngine.Object.DestroyImmediate(primitiveFilter);

        playerController.AssignAnimator(animator);
        EditorUtility.SetDirty(playerController);
        EditorSceneManager.MarkSceneDirty(scene);

        if (!EditorSceneManager.SaveScene(scene))
            throw new InvalidOperationException(
                "Failed to save " + ScenePath + ".");
    }

    static Transform FindOtherDirectChild(
        Transform parent,
        string childName,
        Transform excluded)
    {
        for (int index = 0; index < parent.childCount; index++)
        {
            Transform child = parent.GetChild(index);
            if (child != excluded && child.name == childName)
                return child;
        }

        return null;
    }

    static void GroundVisual(GameObject player, GameObject visual)
    {
        CharacterController characterController =
            player.GetComponent<CharacterController>();
        SkinnedMeshRenderer[] renderers =
            visual.GetComponentsInChildren<SkinnedMeshRenderer>(true);

        if (characterController == null || renderers.Length == 0)
            return;

        Bounds bounds = renderers[0].bounds;
        for (int index = 1; index < renderers.Length; index++)
            bounds.Encapsulate(renderers[index].bounds);

        float controllerBottom = player.transform.TransformPoint(
            characterController.center +
            Vector3.down * (characterController.height * 0.5f)).y;
        float scaleY = Mathf.Max(
            Mathf.Abs(player.transform.lossyScale.y),
            0.0001f);
        visual.transform.localPosition +=
            Vector3.up * ((controllerBottom - bounds.min.y) / scaleY);
    }

    static void EnsureFolder(string folderPath)
    {
        string[] parts = folderPath.Split('/');
        string current = parts[0];

        for (int index = 1; index < parts.Length; index++)
        {
            string next = current + "/" + parts[index];
            if (!AssetDatabase.IsValidFolder(next))
                AssetDatabase.CreateFolder(current, parts[index]);
            current = next;
        }
    }
}
