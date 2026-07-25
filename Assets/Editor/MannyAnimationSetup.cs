using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class MannyAssetPostprocessor : AssetPostprocessor
{
    const string MannyRoot = "Assets/Characters/Manny/";
    const string ImportMarker = "NAN2026_MANNY_IMPORT_V1";
    const string ModelPath =
        MannyRoot + "Models/Default/SKM_Manny_Simple.fbx";
    const string IdlePath =
        MannyRoot + "Animations/Default/MM_Idle.fbx";
    const string RunPath =
        MannyRoot + "Animations/Default/MF_Unarmed_Jog_Fwd.fbx";

    void OnPreprocessModel()
    {
        if (!assetPath.StartsWith(MannyRoot, StringComparison.Ordinal))
            return;

        ModelImporter importer = (ModelImporter)assetImporter;
        importer.animationType = ModelImporterAnimationType.Generic;
        importer.importCameras = false;
        importer.importLights = false;
        importer.importConstraints = false;
        importer.materialImportMode = ModelImporterMaterialImportMode.None;
        importer.userData = ImportMarker;

        bool isAnimation = assetPath == IdlePath || assetPath == RunPath;
        importer.importAnimation = isAnimation;

        if (!isAnimation)
        {
            importer.importBlendShapes = false;
            importer.isReadable = false;
            importer.optimizeMeshPolygons = true;
            importer.optimizeMeshVertices = true;
            return;
        }

        importer.animationCompression = ModelImporterAnimationCompression.Optimal;
        importer.resampleCurves = true;
    }

    void OnPreprocessTexture()
    {
        if (!assetPath.StartsWith(MannyRoot, StringComparison.Ordinal))
            return;

        TextureImporter importer = (TextureImporter)assetImporter;
        importer.maxTextureSize = 2048;
        importer.mipmapEnabled = true;
        importer.userData = ImportMarker;

        if (assetPath.EndsWith("_BN.png", StringComparison.OrdinalIgnoreCase))
            importer.textureType = TextureImporterType.NormalMap;
    }

    static void OnPostprocessAllAssets(
        string[] importedAssets,
        string[] deletedAssets,
        string[] movedAssets,
        string[] movedFromAssetPaths)
    {
        if (importedAssets.Any(path =>
                path == ModelPath || path == IdlePath || path == RunPath))
        {
            MannyAnimationSetup.Schedule();
        }
    }
}

public static class MannyAnimationSetup
{
    const string ImportMarker = "NAN2026_MANNY_IMPORT_V1";
    const string MannyRoot = "Assets/Characters/Manny";
    const string ModelPath =
        MannyRoot + "/Models/Default/SKM_Manny_Simple.fbx";
    const string IdlePath =
        MannyRoot + "/Animations/Default/MM_Idle.fbx";
    const string RunPath =
        MannyRoot + "/Animations/Default/MF_Unarmed_Jog_Fwd.fbx";
    const string Texture01Path =
        MannyRoot + "/Textures/Default/T_Manny_01_D.png";
    const string Normal01Path =
        MannyRoot + "/Textures/Default/T_Manny_01_BN.png";
    const string Texture02Path =
        MannyRoot + "/Textures/Default/T_Manny_02_D.png";
    const string Normal02Path =
        MannyRoot + "/Textures/Default/T_Manny_02_BN.png";
    const string GeneratedIdlePath =
        MannyRoot +
        "/Animations/Default/Generated/Manny_Idle_AxisSafe.anim";
    const string GeneratedRunPath =
        MannyRoot +
        "/Animations/Default/Generated/Manny_Run_InPlace.anim";
    const string Material01Path =
        MannyRoot + "/Materials/Default/Manny_01.mat";
    const string Material02Path =
        MannyRoot + "/Materials/Default/Manny_02.mat";
    const string ControllerPath =
        MannyRoot + "/Controllers/Default/MannyLocomotion.controller";
    const string PrefabPath =
        MannyRoot + "/Prefabs/Default/MannyPlayerVisual.prefab";
    const string ScenePath = "Assets/Scenes/SampleSceneChanpago.unity";
    const string SetupRequestPath = "Library/MannyAnimationSetup.request";
    static readonly string[] ImportedSourcePaths =
    {
        ModelPath,
        IdlePath,
        RunPath,
        Texture01Path,
        Normal01Path,
        Texture02Path,
        Normal02Path
    };

    public static void Schedule()
    {
        EditorApplication.delayCall -= TryAutoSetup;
        EditorApplication.delayCall += TryAutoSetup;
    }

    [InitializeOnLoadMethod]
    static void ScheduleRequestedSetup()
    {
        if (!File.Exists(SetupRequestPath))
            return;

        Debug.Log(
            "NAN2026_MANNY_SETUP: queued " +
            $"(playMode={EditorApplication.isPlayingOrWillChangePlaymode}).");
        EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        Schedule();
    }

    static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredEditMode &&
            File.Exists(SetupRequestPath))
        {
            Schedule();
        }
    }

    [MenuItem("Tools/Nan2026/Setup Manny Animation Test")]
    public static void SetupFromMenu()
    {
        Setup(showDialogOnFailure: true);
    }

    static void TryAutoSetup()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            Schedule();
            return;
        }

        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            if (File.Exists(SetupRequestPath) &&
                EditorApplication.isPlaying)
            {
                Debug.Log(
                    "NAN2026_MANNY_SETUP: exiting Play Mode to apply assets.");
                EditorApplication.isPlaying = false;
            }
            return;
        }

        if (!ImportSettingsAreConfigured())
        {
            ReimportSourceAssets();
            return;
        }

        if (!AnimationClipsAreConfigured())
        {
            ConfigureAnimationClip(
                IdlePath,
                "Idle",
                lockRootRotation: true);
            ConfigureAnimationClip(
                RunPath,
                "Run",
                lockRootRotation: false);
            Schedule();
            return;
        }

        Setup(showDialogOnFailure: false);
    }

    static void Setup(bool showDialogOnFailure)
    {
        if (!RequiredAssetsExist())
            return;

        try
        {
            EnsureFolder(MannyRoot + "/Models/Default");
            EnsureFolder(MannyRoot + "/Textures/Default");
            EnsureFolder(MannyRoot + "/Materials/Default");
            EnsureFolder(MannyRoot + "/Controllers/Default");
            EnsureFolder(MannyRoot + "/Prefabs/Default");
            EnsureFolder(MannyRoot + "/Animations/Default/Generated");

            Material material01 = CreateOrUpdateMaterial(
                Material01Path,
                Texture01Path,
                Normal01Path);
            Material material02 = CreateOrUpdateMaterial(
                Material02Path,
                Texture02Path,
                Normal02Path);
            AnimatorController animatorController = CreateAnimatorController();
            GameObject visualPrefab = CreateVisualPrefab(
                animatorController,
                material01,
                material02);

            AddMannyToScene(visualPrefab, animatorController);
            UpdateBuildSettings();

            AssetDatabase.SaveAssets();
            if (File.Exists(SetupRequestPath))
                File.Delete(SetupRequestPath);
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            Debug.Log(
                "NAN2026_MANNY_SETUP: PASS - Manny visual, Idle/Run " +
                "Blend Tree, materials, scene, and build settings are configured.");
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            if (showDialogOnFailure)
            {
                EditorUtility.DisplayDialog(
                    "Manny setup failed",
                    exception.Message,
                    "OK");
            }
        }
    }

    static bool RequiredAssetsExist()
    {
        return AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath) != null &&
               LoadAnimationClip(IdlePath) != null &&
               LoadAnimationClip(RunPath) != null;
    }

    static bool ImportSettingsAreConfigured()
    {
        return ImportedSourcePaths.All(path =>
        {
            AssetImporter importer = AssetImporter.GetAtPath(path);
            return importer != null && importer.userData == ImportMarker;
        });
    }

    static void ReimportSourceAssets()
    {
        foreach (string path in ImportedSourcePaths)
        {
            if (File.Exists(Path.GetFullPath(path)))
            {
                AssetDatabase.ImportAsset(
                    path,
                    ImportAssetOptions.ForceSynchronousImport |
                    ImportAssetOptions.ForceUpdate);
            }
        }

        Schedule();
    }

    static bool AnimationClipsAreConfigured()
    {
        return AnimationClipIsConfigured(
                   IdlePath,
                   "Idle",
                   lockRootRotation: true) &&
               AnimationClipIsConfigured(
                   RunPath,
                   "Run",
                   lockRootRotation: false);
    }

    static bool AnimationClipIsConfigured(
        string path,
        string clipName,
        bool lockRootRotation)
    {
        ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
        if (importer == null || importer.clipAnimations.Length == 0)
            return false;

        return importer.clipAnimations.All(clip =>
            clip.name == clipName &&
            clip.loopTime &&
            clip.loopPose &&
            clip.lockRootRotation == lockRootRotation &&
            clip.lockRootHeightY &&
            clip.lockRootPositionXZ);
    }

    static void ConfigureAnimationClip(
        string path,
        string clipName,
        bool lockRootRotation)
    {
        ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
        if (importer == null)
            throw new InvalidOperationException($"Missing model importer: {path}");

        ModelImporterClipAnimation[] clips = importer.defaultClipAnimations;
        if (clips.Length == 0)
            clips = importer.clipAnimations;
        if (clips.Length == 0)
            throw new InvalidOperationException($"No animation clips found in {path}");

        foreach (ModelImporterClipAnimation clip in clips)
        {
            clip.name = clipName;
            clip.loopTime = true;
            clip.loopPose = true;
            clip.lockRootRotation = lockRootRotation;
            clip.lockRootHeightY = true;
            clip.lockRootPositionXZ = true;
        }

        importer.clipAnimations = clips;
        importer.SaveAndReimport();
    }

    static Material CreateOrUpdateMaterial(
        string materialPath,
        string texturePath,
        string normalPath)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (material == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                throw new InvalidOperationException("URP Lit shader was not found.");

            material = new Material(shader);
            AssetDatabase.CreateAsset(material, materialPath);
        }

        Texture2D baseTexture =
            AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
        Texture2D normalTexture =
            AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath);

        material.SetTexture("_BaseMap", baseTexture);
        material.SetColor("_BaseColor", Color.white);
        material.SetFloat("_Metallic", 0f);
        material.SetFloat("_Smoothness", 0.42f);

        if (normalTexture != null)
        {
            material.SetTexture("_BumpMap", normalTexture);
            material.EnableKeyword("_NORMALMAP");
        }

        EditorUtility.SetDirty(material);
        return material;
    }

    static AnimatorController CreateAnimatorController()
    {
        AnimationClip idle = CreateOrUpdateAxisSafeClip(
            IdlePath,
            GeneratedIdlePath,
            "Manny Idle Axis Safe");
        AnimationClip run = CreateOrUpdateAxisSafeClip(
            RunPath,
            GeneratedRunPath,
            "Manny Run In Place");
        if (idle == null || run == null)
            throw new InvalidOperationException("Idle or Run clip was not imported.");

        AnimatorController controller =
            AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (controller == null)
        {
            controller =
                AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
        }

        if (!controller.parameters.Any(parameter => parameter.name == "Speed"))
            controller.AddParameter("Speed", AnimatorControllerParameterType.Float);

        BlendTree locomotion = AssetDatabase.LoadAllAssetsAtPath(ControllerPath)
            .OfType<BlendTree>()
            .FirstOrDefault(tree => tree.name == "Idle Run Locomotion");
        if (locomotion == null)
        {
            locomotion = new BlendTree
            {
                name = "Idle Run Locomotion"
            };
            AssetDatabase.AddObjectToAsset(locomotion, controller);
        }

        locomotion.blendType = BlendTreeType.Simple1D;
        locomotion.blendParameter = "Speed";
        locomotion.useAutomaticThresholds = false;
        locomotion.children = new[]
        {
            new ChildMotion
            {
                motion = idle,
                threshold = 0f,
                timeScale = 1f
            },
            new ChildMotion
            {
                motion = run,
                threshold = 1f,
                timeScale = 1f
            }
        };

        AnimatorStateMachine stateMachine = controller.layers[0].stateMachine;
        AnimatorState locomotionState = stateMachine.states
            .Select(child => child.state)
            .FirstOrDefault(state => state.name == "Idle / Run");
        if (locomotionState == null)
        {
            locomotionState =
                stateMachine.AddState("Idle / Run", new Vector3(300f, 100f));
        }

        locomotionState.motion = locomotion;
        stateMachine.defaultState = locomotionState;

        EditorUtility.SetDirty(controller);
        EditorUtility.SetDirty(locomotion);
        return controller;
    }

    static AnimationClip CreateOrUpdateAxisSafeClip(
        string sourcePath,
        string generatedPath,
        string generatedName)
    {
        AnimationClip source = LoadAnimationClip(sourcePath);
        if (source == null)
            throw new InvalidOperationException(
                $"Animation source clip was not imported: {sourcePath}");

        AnimationClip generated =
            AssetDatabase.LoadAssetAtPath<AnimationClip>(generatedPath);
        if (generated == null)
        {
            generated = new AnimationClip
            {
                name = generatedName
            };
            AssetDatabase.CreateAsset(generated, generatedPath);
        }
        else
        {
            generated.name = generatedName;
        }

        generated.ClearCurves();
        generated.frameRate = source.frameRate;
        generated.wrapMode = WrapMode.Loop;

        foreach (EditorCurveBinding binding in
                 AnimationUtility.GetCurveBindings(source))
        {
            if (IsRootTransformCurve(binding))
                continue;

            AnimationUtility.SetEditorCurve(
                generated,
                binding,
                AnimationUtility.GetEditorCurve(source, binding));
        }

        foreach (EditorCurveBinding binding in
                 AnimationUtility.GetObjectReferenceCurveBindings(source))
        {
            AnimationUtility.SetObjectReferenceCurve(
                generated,
                binding,
                AnimationUtility.GetObjectReferenceCurve(source, binding));
        }

        AnimationUtility.SetAnimationEvents(
            generated,
            AnimationUtility.GetAnimationEvents(source));
        AnimationClipSettings settings =
            AnimationUtility.GetAnimationClipSettings(source);
        settings.loopTime = true;
        settings.loopBlend = true;
        AnimationUtility.SetAnimationClipSettings(generated, settings);
        generated.EnsureQuaternionContinuity();
        EditorUtility.SetDirty(generated);
        return generated;
    }

    static bool IsRootTransformCurve(EditorCurveBinding binding)
    {
        string leafName = binding.path
            .Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries)
            .LastOrDefault();
        bool isRootPath =
            string.IsNullOrEmpty(binding.path) ||
            string.Equals(leafName, "root", StringComparison.OrdinalIgnoreCase);
        if (!isRootPath)
            return false;

        string property = binding.propertyName;
        bool isTransformCurve =
            binding.type == typeof(Transform) &&
            (property.StartsWith("m_LocalPosition", StringComparison.Ordinal) ||
             property.StartsWith("m_LocalRotation", StringComparison.Ordinal) ||
             property.StartsWith("localEulerAngles", StringComparison.Ordinal));
        bool isAnimatorRootMotionCurve =
            binding.type == typeof(Animator) &&
            (property.StartsWith("RootT", StringComparison.Ordinal) ||
             property.StartsWith("RootQ", StringComparison.Ordinal) ||
             property.StartsWith("MotionT", StringComparison.Ordinal) ||
             property.StartsWith("MotionQ", StringComparison.Ordinal));
        return isTransformCurve || isAnimatorRootMotionCurve;
    }

    static AnimationClip LoadAnimationClip(string path)
    {
        return AssetDatabase.LoadAllAssetsAtPath(path)
            .OfType<AnimationClip>()
            .FirstOrDefault(clip => !clip.name.StartsWith("__preview__"));
    }

    static GameObject CreateVisualPrefab(
        RuntimeAnimatorController animatorController,
        Material material01,
        Material material02)
    {
        GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (source == null)
            throw new InvalidOperationException("Manny model was not imported.");

        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(source);
        instance.name = "MannyVisual";

        Animator animator = instance.GetComponent<Animator>();
        if (animator == null)
            animator = instance.AddComponent<Animator>();

        animator.runtimeAnimatorController = animatorController;
        animator.applyRootMotion = false;
        animator.updateMode = AnimatorUpdateMode.Normal;
        animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;

        foreach (SkinnedMeshRenderer renderer in
                 instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            int materialCount = Math.Max(
                renderer.sharedMesh != null
                    ? renderer.sharedMesh.subMeshCount
                    : renderer.sharedMaterials.Length,
                1);
            Material[] materials = new Material[materialCount];
            for (int index = 0; index < materials.Length; index++)
                materials[index] = index == 1 ? material02 : material01;
            renderer.sharedMaterials = materials;
        }

        GameObject prefab =
            PrefabUtility.SaveAsPrefabAsset(instance, PrefabPath);
        UnityEngine.Object.DestroyImmediate(instance);

        if (prefab == null)
            throw new InvalidOperationException("Failed to create Manny visual prefab.");

        return prefab;
    }

    static void AddMannyToScene(
        GameObject visualPrefab,
        RuntimeAnimatorController animatorController)
    {
        Scene scene = SceneManager.GetActiveScene();
        if (scene.path != ScenePath)
            return;

        GameObject player = GameObject.Find("Basic Character");
        if (player == null)
            throw new InvalidOperationException(
                "Basic Character was not found in SampleSceneChanpago.");

        Transform oldVisual = player.transform.Find("MannyVisual");
        if (oldVisual != null)
            UnityEngine.Object.DestroyImmediate(oldVisual.gameObject);

        GameObject visual = (GameObject)PrefabUtility.InstantiatePrefab(
            visualPrefab,
            scene);
        visual.name = "MannyVisual";
        visual.transform.SetParent(player.transform, false);

        Animator animator = visual.GetComponent<Animator>();
        animator.runtimeAnimatorController = animatorController;
        animator.applyRootMotion = false;

        GroundVisual(player, visual);

        MeshRenderer primitiveRenderer = player.GetComponent<MeshRenderer>();
        if (primitiveRenderer != null)
            UnityEngine.Object.DestroyImmediate(primitiveRenderer);

        MeshFilter primitiveFilter = player.GetComponent<MeshFilter>();
        if (primitiveFilter != null)
            UnityEngine.Object.DestroyImmediate(primitiveFilter);

        WebGLTestPlayerController playerController =
            player.GetComponent<WebGLTestPlayerController>();
        if (playerController == null)
            throw new InvalidOperationException(
                "WebGLTestPlayerController was not found on Basic Character.");

        playerController.AssignAnimator(animator);
        EditorUtility.SetDirty(playerController);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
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
        float scaleY = Mathf.Max(Mathf.Abs(player.transform.lossyScale.y), 0.0001f);
        visual.transform.localPosition +=
            Vector3.up * ((controllerBottom - bounds.min.y) / scaleY);
    }

    static void UpdateBuildSettings()
    {
        EditorBuildSettingsScene[] scenes = EditorBuildSettings.scenes;
        bool found = false;

        for (int index = 0; index < scenes.Length; index++)
        {
            if (scenes[index].path == "Assets/Scenes/SampleScene.unity" ||
                scenes[index].guid.ToString() ==
                AssetDatabase.AssetPathToGUID(ScenePath))
            {
                scenes[index] = new EditorBuildSettingsScene(ScenePath, true);
                found = true;
            }
        }

        if (!found)
        {
            Array.Resize(ref scenes, scenes.Length + 1);
            scenes[^1] = new EditorBuildSettingsScene(ScenePath, true);
        }

        EditorBuildSettings.scenes = scenes;
    }

    static void EnsureFolder(string path)
    {
        string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
        string folderName = Path.GetFileName(path);

        if (AssetDatabase.IsValidFolder(path))
            return;
        if (string.IsNullOrEmpty(parent))
            throw new InvalidOperationException($"Invalid asset folder: {path}");

        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, folderName);
    }
}
