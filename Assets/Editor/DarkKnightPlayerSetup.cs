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
        "Assets/Dark_Knight/Prefabs/Male/SKM_DKM_Full.prefab";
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
    const float WebGLClothSolverFrequency = 60f;
    const float Spine05ClothColliderRadius = 0.165f;

    static bool scheduled;

    static DarkKnightPlayerSetup()
    {
        if (File.Exists(SetupRequestPath))
            Schedule();
    }

    [MenuItem(
        "Tools/NAN2026/Replace Player Visual With Cloth-Ready Dark Knight Male")]
    public static void ReplacePlayerVisualFromMenu()
    {
        Run(showDialogOnFailure: true);
    }

    public static void ReplacePlayerVisualFromBatchMode()
    {
        if (!Run(showDialogOnFailure: false))
            EditorApplication.Exit(1);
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

    static bool Run(bool showDialogOnFailure)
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
                    "The cloth-ready Dark Knight male prefab was not found at " +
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

            ValidateClothReadyVisual(darkKnightVisual);
            ReplaceVisualInScene(darkKnightVisual, controller);
            AssetDatabase.SaveAssets();

            if (File.Exists(SetupRequestPath))
                File.Delete(SetupRequestPath);

            Debug.Log(
                "NAN2026_DARK_KNIGHT_SETUP: PASS - Basic Character now uses " +
                "the cloth-ready male Full prefab with two Cloth components, " +
                "seven body colliders, a 0.165 spine_05 radius, and a " +
                "roll-aware cloak profile.");
            return true;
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

            return false;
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
                    "Failed to instantiate the cloth-ready Dark Knight male " +
                    "prefab.");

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
            PrefabUtility.RecordPrefabInstancePropertyModifications(animator);

            MannyMarkerSyncedLocomotion locomotion =
                instance.GetComponent<MannyMarkerSyncedLocomotion>();
            if (locomotion == null)
                locomotion = instance.AddComponent<MannyMarkerSyncedLocomotion>();
            EditorUtility.CopySerialized(sourceLocomotion, locomotion);
            PrefabUtility.RecordPrefabInstancePropertyModifications(locomotion);

            Cloth cloak = FindCloth(instance, "SKM_DKM_Cloak");
            if (cloak == null)
                throw new InvalidOperationException(
                    "SKM_DKM_Cloak Cloth was not found.");
            if (cloak.GetComponent<DarkKnightRollClothController>() == null)
                cloak.gameObject.AddComponent<DarkKnightRollClothController>();

            ConfigureClothForWebGL(instance);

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

    static void ConfigureClothForWebGL(GameObject visual)
    {
        Cloth[] clothComponents =
            visual.GetComponentsInChildren<Cloth>(true);

        foreach (Cloth clothComponent in clothComponents)
        {
            clothComponent.enabled = true;
            clothComponent.clothSolverFrequency =
                WebGLClothSolverFrequency;
            PrefabUtility.RecordPrefabInstancePropertyModifications(
                clothComponent);
        }

        CapsuleCollider spine05Collider =
            FindCapsuleCollider(visual, "spine_05");
        if (spine05Collider == null)
        {
            throw new InvalidOperationException(
                "The spine_05 cloth collider was not found.");
        }

        spine05Collider.radius = Spine05ClothColliderRadius;
        PrefabUtility.RecordPrefabInstancePropertyModifications(
            spine05Collider);

        ValidateClothConfiguration(visual);
    }

    static void ValidateClothConfiguration(GameObject visual)
    {
        Cloth[] clothComponents =
            visual.GetComponentsInChildren<Cloth>(true);
        CapsuleCollider[] capsuleColliders =
            visual.GetComponentsInChildren<CapsuleCollider>(true);

        if (clothComponents.Length != 2)
        {
            throw new InvalidOperationException(
                "Expected two Cloth components on the Dark Knight visual, " +
                "but found " + clothComponents.Length + ".");
        }

        if (capsuleColliders.Length != 7)
        {
            throw new InvalidOperationException(
                "Expected seven cloth body colliders on the Dark Knight " +
                "visual, but found " + capsuleColliders.Length + ".");
        }

        CapsuleCollider spine05Collider =
            FindCapsuleCollider(visual, "spine_05");
        if (spine05Collider == null ||
            !Mathf.Approximately(
                spine05Collider.radius,
                Spine05ClothColliderRadius))
        {
            throw new InvalidOperationException(
                "The spine_05 cloth collider does not have the expected " +
                Spine05ClothColliderRadius + " radius.");
        }

        bool hasCloak = false;
        bool hasCloth = false;

        foreach (Cloth clothComponent in clothComponents)
        {
            string meshName = clothComponent.gameObject.name;
            hasCloak |= meshName == "SKM_DKM_Cloak";
            hasCloth |= meshName == "SKM_DKM_Cloth";

            int expectedCoefficientCount =
                meshName == "SKM_DKM_Cloak" ? 520 :
                meshName == "SKM_DKM_Cloth" ? 1064 :
                -1;
            int expectedColliderCount =
                meshName == "SKM_DKM_Cloak" ? 4 :
                meshName == "SKM_DKM_Cloth" ? 3 :
                -1;

            ClothSkinningCoefficient[] coefficients =
                clothComponent.coefficients;
            if (expectedCoefficientCount < 0 ||
                coefficients == null ||
                coefficients.Length != expectedCoefficientCount)
            {
                throw new InvalidOperationException(
                    meshName + " has an unexpected Cloth coefficient map.");
            }

            if (!clothComponent.enabled ||
                !Mathf.Approximately(
                    clothComponent.clothSolverFrequency,
                    WebGLClothSolverFrequency))
            {
                throw new InvalidOperationException(
                    clothComponent.gameObject.name +
                    " does not have the expected enabled 60 Hz cloth setup.");
            }

            CapsuleCollider[] assignedColliders =
                clothComponent.capsuleColliders;
            if (assignedColliders == null ||
                assignedColliders.Length != expectedColliderCount)
            {
                throw new InvalidOperationException(
                    meshName +
                    " has an unexpected cloth collision capsule set.");
            }

            foreach (CapsuleCollider collider in assignedColliders)
            {
                if (collider == null)
                {
                    throw new InvalidOperationException(
                        clothComponent.gameObject.name +
                        " has a missing cloth collision capsule.");
                }
            }
        }

        if (!hasCloak || !hasCloth)
        {
            throw new InvalidOperationException(
                "The expected SKM_DKM_Cloak and SKM_DKM_Cloth simulation " +
                "meshes were not both found.");
        }
    }

    static void ValidateClothReadyVisual(GameObject visual)
    {
        ValidateClothConfiguration(visual);

        Animator animator = visual.GetComponent<Animator>();
        if (animator == null || animator.runtimeAnimatorController == null)
        {
            throw new InvalidOperationException(
                "The generated Dark Knight visual has no locomotion " +
                "Animator/controller.");
        }

        if (visual.GetComponent<MannyMarkerSyncedLocomotion>() == null)
        {
            throw new InvalidOperationException(
                "The generated Dark Knight visual has no marker-synchronized " +
                "locomotion component.");
        }

        DarkKnightRollClothController[] rollClothControllers =
            visual.GetComponentsInChildren<DarkKnightRollClothController>(
                true);
        if (rollClothControllers.Length != 1 ||
            rollClothControllers[0].gameObject.name != "SKM_DKM_Cloak" ||
            rollClothControllers[0].GetComponent<Cloth>() == null)
        {
            throw new InvalidOperationException(
                "The generated Dark Knight visual does not have exactly one " +
                "roll-aware controller on SKM_DKM_Cloak.");
        }
    }

    static Cloth FindCloth(GameObject visual, string objectName)
    {
        Cloth[] clothComponents =
            visual.GetComponentsInChildren<Cloth>(true);
        foreach (Cloth clothComponent in clothComponents)
        {
            if (clothComponent.gameObject.name == objectName)
                return clothComponent;
        }

        return null;
    }

    static CapsuleCollider FindCapsuleCollider(
        GameObject visual,
        string objectName)
    {
        CapsuleCollider[] colliders =
            visual.GetComponentsInChildren<CapsuleCollider>(true);
        foreach (CapsuleCollider collider in colliders)
        {
            if (collider.gameObject.name == objectName)
                return collider;
        }

        return null;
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
