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
    const string SwordModelPath =
        "Assets/Dark_Knight/Meshes/SM_DKM_Sword.fbx";
    const string SwordMaterialPath =
        "Assets/Dark_Knight/Materials/M_DKM_Sword.mat";
    const string DeathClipPath =
        "Assets/Dark_Knight/Animations/Male/Anim_DKM_Death.fbx";
    const string GroundImpactSourceAssetRoot =
        "Assets/Resources/VFX/GroundImpact/Dark/SourceAssets/";
    const string VefectsShockwaveMeshPath =
        GroundImpactSourceAssetRoot + "Meshes/" +
        "SM_VFX_Cyl_In_Out_Floor_Depth_02.fbx";
    const string VefectsZapTexturePath =
        GroundImpactSourceAssetRoot + "Textures/RadialLightning/" +
        "T_VFX_Zap_Lightning_01_Opti.tga";
    const string VefectsImpactNoiseTexturePath =
        GroundImpactSourceAssetRoot + "Textures/ImpactFrame/" +
        "T_VFX_Blue_Noise_01_1024px.tga";
    const string VefectsImpactCoreTexturePath =
        GroundImpactSourceAssetRoot + "Textures/ImpactFrame/" +
        "T_VFX_Radial_Core_LUT_01_End.tga";
    const string VefectsDistortionTextureRoot =
        GroundImpactSourceAssetRoot + "Textures/ShockwaveDistortion/";
    const string VefectsDistortionBaseTexturePath =
        VefectsDistortionTextureRoot +
        "T_VFX_Easy_Shockwaves_Noise_03.tga";
    const string VefectsDistortionIntensityMaskPath =
        VefectsDistortionTextureRoot +
        "T_VFX_Easy_Shockwaves_Linear_Mask_01.tga";
    const string VefectsDistortionNormalTexturePath =
        VefectsDistortionTextureRoot +
        "T_VFX_Easy_Shockwaves_Noise_01_Normal.tga";
    const string VefectsDistortionNoiseTexturePath =
        VefectsDistortionTextureRoot +
        "T_VFX_Easy_Shockwaves_Noise_01.tga";
    const string VefectsDistortionOpacityMaskPath =
        VefectsDistortionTextureRoot +
        "T_VFX_Linear_Gradient_DT.tga";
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
    const string SwordName = "DarkKnightSword";
    const string SwordSocketName = "RightHandSwordSocket";
    const float DarkKnightWorldMovementDistanceScale = 0.7f;
    const float WebGLClothSolverFrequency = 60f;
    const float Spine05ClothColliderRadius = 0.165f;
    static readonly float[] DarkKnightDirectionAngles =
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
    static readonly float[] DarkKnightDirectionalMovementDistanceScales =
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
    static readonly Vector3 SwordSocketLocalPosition =
        new Vector3(0.055f, -0.025f, 0f);
    static readonly Quaternion SwordSocketLocalRotation =
        Quaternion.Euler(0f, 0f, 90f);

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
            GameObject swordModel =
                AssetDatabase.LoadAssetAtPath<GameObject>(SwordModelPath);
            Material swordMaterial =
                AssetDatabase.LoadAssetAtPath<Material>(SwordMaterialPath);
            Mesh vefectsShockwaveMesh =
                AssetDatabase.LoadAssetAtPath<Mesh>(
                    VefectsShockwaveMeshPath);
            Texture2D vefectsZapTexture =
                AssetDatabase.LoadAssetAtPath<Texture2D>(
                    VefectsZapTexturePath);
            Texture2D vefectsImpactNoiseTexture =
                AssetDatabase.LoadAssetAtPath<Texture2D>(
                    VefectsImpactNoiseTexturePath);
            Texture2D vefectsImpactCoreTexture =
                AssetDatabase.LoadAssetAtPath<Texture2D>(
                    VefectsImpactCoreTexturePath);
            Texture2D vefectsDistortionBaseTexture =
                AssetDatabase.LoadAssetAtPath<Texture2D>(
                    VefectsDistortionBaseTexturePath);
            Texture2D vefectsDistortionIntensityMask =
                AssetDatabase.LoadAssetAtPath<Texture2D>(
                    VefectsDistortionIntensityMaskPath);
            Texture2D vefectsDistortionNormalTexture =
                AssetDatabase.LoadAssetAtPath<Texture2D>(
                    VefectsDistortionNormalTexturePath);
            Texture2D vefectsDistortionNoiseTexture =
                AssetDatabase.LoadAssetAtPath<Texture2D>(
                    VefectsDistortionNoiseTexturePath);
            Texture2D vefectsDistortionOpacityMask =
                AssetDatabase.LoadAssetAtPath<Texture2D>(
                    VefectsDistortionOpacityMaskPath);
            GameObject mannyVisual =
                AssetDatabase.LoadAssetAtPath<GameObject>(MannyVisualPrefabPath);
            RuntimeAnimatorController controller =
                AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(
                    MannyControllerPath);
            AnimationClip deathClip = LoadAnimationClip(DeathClipPath);

            if (sourceModel == null)
                throw new InvalidOperationException(
                    "The cloth-ready Dark Knight male prefab was not found at " +
                    SourceModelPath + ".");
            if (swordModel == null)
                throw new InvalidOperationException(
                    "The Dark Knight sword model was not found at " +
                    SwordModelPath + ".");
            if (swordMaterial == null)
                throw new InvalidOperationException(
                    "The Dark Knight sword material was not found at " +
                    SwordMaterialPath + ".");
            if (vefectsShockwaveMesh == null)
                throw new InvalidOperationException(
                    "The Vefects Depth_02 shockwave mesh was not found at " +
                    VefectsShockwaveMeshPath + ".");
            if (vefectsZapTexture == null)
                throw new InvalidOperationException(
                    "The Vefects optimized zap atlas was not found at " +
                    VefectsZapTexturePath + ".");
            if (vefectsImpactNoiseTexture == null)
                throw new InvalidOperationException(
                    "The Vefects impact-frame blue-noise texture was not " +
                    "found at " +
                    VefectsImpactNoiseTexturePath + ".");
            if (vefectsImpactCoreTexture == null)
                throw new InvalidOperationException(
                    "The Vefects impact-frame radial-core LUT was not found " +
                    "at " +
                    VefectsImpactCoreTexturePath + ".");
            if (vefectsDistortionBaseTexture == null ||
                vefectsDistortionIntensityMask == null ||
                vefectsDistortionNormalTexture == null ||
                vefectsDistortionNoiseTexture == null ||
                vefectsDistortionOpacityMask == null)
            {
                throw new InvalidOperationException(
                    "One or more Vefects shockwave-distortion textures were " +
                    "not found under " +
                    VefectsDistortionTextureRoot + ".");
            }
            if (mannyVisual == null)
                throw new InvalidOperationException(
                    "The current Manny player visual prefab was not found.");
            if (controller == null)
                throw new InvalidOperationException(
                    "The current Manny locomotion controller was not found.");
            if (deathClip == null)
                throw new InvalidOperationException(
                    "The Dark Knight death animation was not found at " +
                    DeathClipPath + ".");

            MannyMarkerSyncedLocomotion sourceLocomotion =
                mannyVisual.GetComponent<MannyMarkerSyncedLocomotion>();
            if (sourceLocomotion == null)
                throw new InvalidOperationException(
                    "MannyPlayerVisual has no marker-synchronized locomotion " +
                    "component to copy.");

            EnsureFolder(OutputFolder);
            ConfigureSwordMaterialForUrp(swordMaterial);
            GameObject darkKnightVisual = CreateVisualPrefab(
                sourceModel,
                swordModel,
                swordMaterial,
                vefectsShockwaveMesh,
                vefectsZapTexture,
                vefectsImpactNoiseTexture,
                vefectsImpactCoreTexture,
                vefectsDistortionBaseTexture,
                vefectsDistortionIntensityMask,
                vefectsDistortionNormalTexture,
                vefectsDistortionNoiseTexture,
                vefectsDistortionOpacityMask,
                sourceLocomotion,
                controller,
                deathClip);

            ValidateClothReadyVisual(darkKnightVisual, swordMaterial);
            ReplaceVisualInScene(darkKnightVisual, controller);
            AssetDatabase.SaveAssets();

            if (File.Exists(SetupRequestPath))
                File.Delete(SetupRequestPath);

            Debug.Log(
                "NAN2026_DARK_KNIGHT_SETUP: PASS - Basic Character now uses " +
                "the cloth-ready male Full prefab with two Cloth components, " +
                "seven body colliders, a 0.165 spine_05 radius, and a " +
                "roll-aware cloak profile. The Dark Knight sword is attached " +
                "to hand_r through RightHandSwordSocket, with the sound-free " +
                "Dark Sword, Dark SlashTrail, forward ground scorch, and " +
                "Vefects-based radial lightning plus WebGL impact-frame VFX " +
                "drivers enabled.");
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
        GameObject swordModel,
        Material swordMaterial,
        Mesh vefectsShockwaveMesh,
        Texture2D vefectsZapTexture,
        Texture2D vefectsImpactNoiseTexture,
        Texture2D vefectsImpactCoreTexture,
        Texture2D vefectsDistortionBaseTexture,
        Texture2D vefectsDistortionIntensityMask,
        Texture2D vefectsDistortionNormalTexture,
        Texture2D vefectsDistortionNoiseTexture,
        Texture2D vefectsDistortionOpacityMask,
        MannyMarkerSyncedLocomotion sourceLocomotion,
        RuntimeAnimatorController controller,
        AnimationClip deathClip)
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
            locomotion.ConfigureWorldMovementDistanceScale(
                DarkKnightWorldMovementDistanceScale);
            locomotion.ConfigureDirectionalWorldMovementDistanceScales(
                DarkKnightDirectionalMovementDistanceScales);
            PrefabUtility.RecordPrefabInstancePropertyModifications(locomotion);

            Cloth cloak = FindCloth(instance, "SKM_DKM_Cloak");
            if (cloak == null)
                throw new InvalidOperationException(
                    "SKM_DKM_Cloak Cloth was not found.");
            if (cloak.GetComponent<DarkKnightRollClothController>() == null)
                cloak.gameObject.AddComponent<DarkKnightRollClothController>();

            AttachSword(
                instance,
                swordModel,
                swordMaterial,
                previewScene);
            DarkKnightDeathPresentation deathPresentation =
                instance.GetComponent<DarkKnightDeathPresentation>();
            if (deathPresentation == null)
            {
                deathPresentation =
                    instance.AddComponent<DarkKnightDeathPresentation>();
            }
            deathPresentation.Configure(deathClip);
            if (instance.GetComponent<DarkKnightDarkSlashVfx>() == null)
                instance.AddComponent<DarkKnightDarkSlashVfx>();
            DarkKnightGroundScorchVfx groundImpactVfx =
                instance.GetComponent<DarkKnightGroundScorchVfx>();
            if (groundImpactVfx == null)
            {
                groundImpactVfx =
                    instance.AddComponent<DarkKnightGroundScorchVfx>();
            }
            if (instance.GetComponent<DarkKnightEGroundSlashVfx>() == null)
                instance.AddComponent<DarkKnightEGroundSlashVfx>();
            ConfigureGroundImpactVefectsAssets(
                groundImpactVfx,
                vefectsShockwaveMesh,
                vefectsZapTexture,
                vefectsImpactNoiseTexture,
                vefectsImpactCoreTexture,
                vefectsDistortionBaseTexture,
                vefectsDistortionIntensityMask,
                vefectsDistortionNormalTexture,
                vefectsDistortionNoiseTexture,
                vefectsDistortionOpacityMask);
            ConfigureClothForWebGL(instance);
            RestoreInvalidSkinnedMeshBounds(instance, sourceModel);
            ValidateFiniteSkinnedMeshBounds(instance);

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

    static void ConfigureGroundImpactVefectsAssets(
        DarkKnightGroundScorchVfx groundImpactVfx,
        Mesh shockwaveMesh,
        Texture2D zapTexture,
        Texture2D impactNoiseTexture,
        Texture2D impactCoreTexture,
        Texture2D distortionBaseTexture,
        Texture2D distortionIntensityMask,
        Texture2D distortionNormalTexture,
        Texture2D distortionNoiseTexture,
        Texture2D distortionOpacityMask)
    {
        SerializedObject serializedVfx =
            new SerializedObject(groundImpactVfx);
        SerializedProperty meshProperty =
            serializedVfx.FindProperty("vefectsShockwaveMesh");
        SerializedProperty textureProperty =
            serializedVfx.FindProperty("vefectsZapTexture");
        SerializedProperty impactNoiseProperty =
            serializedVfx.FindProperty("vefectsImpactNoiseTexture");
        SerializedProperty impactCoreProperty =
            serializedVfx.FindProperty("vefectsImpactCoreTexture");
        SerializedProperty distortionBaseProperty =
            serializedVfx.FindProperty(
                "vefectsDistortionBaseTexture");
        SerializedProperty distortionIntensityProperty =
            serializedVfx.FindProperty(
                "vefectsDistortionIntensityMask");
        SerializedProperty distortionNormalProperty =
            serializedVfx.FindProperty(
                "vefectsDistortionNormalTexture");
        SerializedProperty distortionNoiseProperty =
            serializedVfx.FindProperty(
                "vefectsDistortionNoiseTexture");
        SerializedProperty distortionOpacityProperty =
            serializedVfx.FindProperty(
                "vefectsDistortionOpacityMask");
        if (meshProperty == null ||
            textureProperty == null ||
            impactNoiseProperty == null ||
            impactCoreProperty == null ||
            distortionBaseProperty == null ||
            distortionIntensityProperty == null ||
            distortionNormalProperty == null ||
            distortionNoiseProperty == null ||
            distortionOpacityProperty == null)
        {
            throw new InvalidOperationException(
                "The DarkKnightGroundScorchVfx Vefects asset fields " +
                "could not be serialized.");
        }

        meshProperty.objectReferenceValue = shockwaveMesh;
        textureProperty.objectReferenceValue = zapTexture;
        impactNoiseProperty.objectReferenceValue = impactNoiseTexture;
        impactCoreProperty.objectReferenceValue = impactCoreTexture;
        distortionBaseProperty.objectReferenceValue =
            distortionBaseTexture;
        distortionIntensityProperty.objectReferenceValue =
            distortionIntensityMask;
        distortionNormalProperty.objectReferenceValue =
            distortionNormalTexture;
        distortionNoiseProperty.objectReferenceValue =
            distortionNoiseTexture;
        distortionOpacityProperty.objectReferenceValue =
            distortionOpacityMask;
        serializedVfx.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(
            groundImpactVfx);
    }

    static void ConfigureSwordMaterialForUrp(Material swordMaterial)
    {
        Texture baseMap = swordMaterial.HasProperty("_BaseMap")
            ? swordMaterial.GetTexture("_BaseMap")
            : null;
        if (baseMap == null && swordMaterial.HasProperty("_MainTex"))
            baseMap = swordMaterial.GetTexture("_MainTex");

        Texture normalMap = swordMaterial.HasProperty("_BumpMap")
            ? swordMaterial.GetTexture("_BumpMap")
            : null;
        Texture metallicSmoothnessMap =
            swordMaterial.HasProperty("_MetallicGlossMap")
                ? swordMaterial.GetTexture("_MetallicGlossMap")
                : null;
        Color baseColor = swordMaterial.HasProperty("_BaseColor")
            ? swordMaterial.GetColor("_BaseColor")
            : swordMaterial.HasProperty("_Color")
                ? swordMaterial.GetColor("_Color")
                : Color.white;

        Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
        if (urpLit == null)
        {
            throw new InvalidOperationException(
                "Universal Render Pipeline/Lit shader was not found.");
        }

        swordMaterial.shader = urpLit;
        swordMaterial.SetTexture("_BaseMap", baseMap);
        swordMaterial.SetColor("_BaseColor", baseColor);
        swordMaterial.SetTexture("_BumpMap", normalMap);
        swordMaterial.SetFloat("_BumpScale", 1f);
        swordMaterial.SetTexture(
            "_MetallicGlossMap",
            metallicSmoothnessMap);
        swordMaterial.SetFloat("_Smoothness", 1f);
        swordMaterial.SetFloat("_Surface", 0f);
        swordMaterial.SetFloat("_AlphaClip", 0f);
        swordMaterial.SetFloat("_Cull", 2f);
        swordMaterial.renderQueue = -1;
        swordMaterial.DisableKeyword("_ALPHATEST_ON");

        if (normalMap != null)
            swordMaterial.EnableKeyword("_NORMALMAP");
        else
            swordMaterial.DisableKeyword("_NORMALMAP");

        if (metallicSmoothnessMap != null)
            swordMaterial.EnableKeyword("_METALLICSPECGLOSSMAP");
        else
            swordMaterial.DisableKeyword("_METALLICSPECGLOSSMAP");

        EditorUtility.SetDirty(swordMaterial);
    }

    static void AttachSword(
        GameObject visual,
        GameObject swordModel,
        Material swordMaterial,
        Scene previewScene)
    {
        Transform rightHand = FindTransform(visual, "hand_r");
        if (rightHand == null)
        {
            throw new InvalidOperationException(
                "The hand_r bone was not found on the Dark Knight visual.");
        }

        GameObject socketObject = new GameObject(SwordSocketName);
        SceneManager.MoveGameObjectToScene(socketObject, previewScene);
        Transform socket = socketObject.transform;
        socket.SetParent(rightHand, false);
        socket.localPosition = SwordSocketLocalPosition;
        socket.localRotation = SwordSocketLocalRotation;
        socket.localScale = Vector3.one;

        GameObject sword = (GameObject)PrefabUtility.InstantiatePrefab(
            swordModel,
            socket);
        if (sword == null)
        {
            throw new InvalidOperationException(
                "Failed to instantiate the Dark Knight sword.");
        }

        sword.name = SwordName;
        sword.transform.localPosition = Vector3.zero;
        sword.transform.localRotation = Quaternion.identity;
        sword.transform.localScale = Vector3.one;

        Renderer[] renderers =
            sword.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
        {
            throw new InvalidOperationException(
                "The Dark Knight sword has no Renderer.");
        }

        foreach (Renderer renderer in renderers)
        {
            Material[] materials = renderer.sharedMaterials;
            if (materials.Length == 0)
                materials = new Material[1];

            for (int index = 0; index < materials.Length; index++)
                materials[index] = swordMaterial;

            renderer.sharedMaterials = materials;
            PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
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

    static void ValidateClothReadyVisual(
        GameObject visual,
        Material swordMaterial)
    {
        ValidateFiniteSkinnedMeshBounds(visual);
        ValidateClothConfiguration(visual);
        ValidateSwordConfiguration(visual, swordMaterial);

        Animator animator = visual.GetComponent<Animator>();
        if (animator == null || animator.runtimeAnimatorController == null)
        {
            throw new InvalidOperationException(
                "The generated Dark Knight visual has no locomotion " +
                "Animator/controller.");
        }

        MannyMarkerSyncedLocomotion locomotion =
            visual.GetComponent<MannyMarkerSyncedLocomotion>();
        if (locomotion == null)
        {
            throw new InvalidOperationException(
                "The generated Dark Knight visual has no marker-synchronized " +
                "locomotion component.");
        }
        if (!Mathf.Approximately(
                locomotion.WorldMovementDistanceScale,
                DarkKnightWorldMovementDistanceScale))
        {
            throw new InvalidOperationException(
                "The generated Dark Knight visual has an unexpected world " +
                "movement distance scale.");
        }
        if (!locomotion.HasDirectionalWorldMovementDistanceScales)
        {
            throw new InvalidOperationException(
                "The generated Dark Knight visual has no directional world " +
                "movement distance scales.");
        }
        for (int index = 0;
             index < DarkKnightDirectionAngles.Length;
             index++)
        {
            float actualScale = locomotion.GetWorldMovementDistanceScale(
                DarkKnightDirectionAngles[index]);
            if (!Mathf.Approximately(
                    actualScale,
                    DarkKnightDirectionalMovementDistanceScales[index]))
            {
                throw new InvalidOperationException(
                    "The generated Dark Knight visual has an unexpected " +
                    $"movement distance scale at " +
                    $"{DarkKnightDirectionAngles[index]} degrees.");
            }
        }

        DarkKnightDeathPresentation deathPresentation =
            visual.GetComponent<DarkKnightDeathPresentation>();
        if (deathPresentation == null ||
            !deathPresentation.HasValidDeathClip ||
            deathPresentation.DeathClip == null)
        {
            throw new InvalidOperationException(
                "The generated Dark Knight visual has no valid death " +
                "animation presentation.");
        }

        DarkKnightDarkSlashVfx[] darkSlashVfx =
            visual.GetComponents<DarkKnightDarkSlashVfx>();
        if (darkSlashVfx.Length != 1)
        {
            throw new InvalidOperationException(
                "The generated Dark Knight visual must have exactly one " +
                "sound-free DarkKnightDarkSlashVfx component.");
        }

        DarkKnightGroundScorchVfx[] groundScorchVfx =
            visual.GetComponents<DarkKnightGroundScorchVfx>();
        if (groundScorchVfx.Length != 1)
        {
            throw new InvalidOperationException(
                "The generated Dark Knight visual must have exactly one " +
                "DarkKnightGroundScorchVfx component.");
        }
        if (!groundScorchVfx[0].HasVefectsRadialAssets)
        {
            throw new InvalidOperationException(
                "The generated Dark Knight ground impact driver does not " +
                "reference the Vefects Depth_02 mesh and optimized zap " +
                "texture.");
        }

        DarkKnightEGroundSlashVfx[] groundSlashVfx =
            visual.GetComponents<DarkKnightEGroundSlashVfx>();
        if (groundSlashVfx.Length != 1)
        {
            throw new InvalidOperationException(
                "The generated Dark Knight visual must have exactly one " +
                "DarkKnightEGroundSlashVfx component.");
        }
        if (!groundScorchVfx[0].HasVefectsImpactFrameAssets)
        {
            throw new InvalidOperationException(
                "The generated Dark Knight ground impact driver does not " +
                "reference the Vefects blue-noise and radial-core LUT " +
                "textures.");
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

    static void RestoreInvalidSkinnedMeshBounds(
        GameObject visual,
        GameObject sourceModel)
    {
        foreach (SkinnedMeshRenderer renderer in
                 visual.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (IsFinite(renderer.localBounds))
                continue;

            string relativePath =
                AnimationUtility.CalculateTransformPath(
                    renderer.transform,
                    visual.transform);
            Transform sourceTransform =
                string.IsNullOrEmpty(relativePath)
                    ? sourceModel.transform
                    : sourceModel.transform.Find(relativePath);
            SkinnedMeshRenderer sourceRenderer =
                sourceTransform != null
                    ? sourceTransform.GetComponent<SkinnedMeshRenderer>()
                    : null;
            if (sourceRenderer == null ||
                !IsFinite(sourceRenderer.localBounds))
            {
                throw new InvalidOperationException(
                    "Could not restore finite source bounds for " +
                    renderer.gameObject.name + ".");
            }

            renderer.localBounds = sourceRenderer.localBounds;
            PrefabUtility.RecordPrefabInstancePropertyModifications(
                renderer);
        }
    }

    static void ValidateFiniteSkinnedMeshBounds(GameObject visual)
    {
        foreach (SkinnedMeshRenderer renderer in
                 visual.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (!IsFinite(renderer.localBounds))
            {
                throw new InvalidOperationException(
                    renderer.gameObject.name +
                    " has non-finite SkinnedMeshRenderer bounds.");
            }
        }
    }

    static bool IsFinite(Bounds bounds)
    {
        return IsFinite(bounds.center) &&
               IsFinite(bounds.extents);
    }

    static bool IsFinite(Vector3 value)
    {
        return IsFinite(value.x) &&
               IsFinite(value.y) &&
               IsFinite(value.z);
    }

    static bool IsFinite(float value)
    {
        return !float.IsNaN(value) &&
               !float.IsInfinity(value);
    }

    static void ValidateSwordConfiguration(
        GameObject visual,
        Material swordMaterial)
    {
        Transform rightHand = FindTransform(visual, "hand_r");
        Transform socket = FindTransform(visual, SwordSocketName);
        if (rightHand == null ||
            socket == null ||
            socket.parent != rightHand)
        {
            throw new InvalidOperationException(
                "RightHandSwordSocket is not parented directly to hand_r.");
        }

        if (socket.childCount != 1 ||
            socket.GetChild(0).name != SwordName)
        {
            throw new InvalidOperationException(
                "RightHandSwordSocket does not contain exactly one " +
                SwordName + " instance.");
        }

        if ((socket.localPosition - SwordSocketLocalPosition).sqrMagnitude >
                0.000001f ||
            Quaternion.Angle(
                socket.localRotation,
                SwordSocketLocalRotation) > 0.01f ||
            (socket.localScale - Vector3.one).sqrMagnitude > 0.000001f)
        {
            throw new InvalidOperationException(
                "RightHandSwordSocket has an unexpected local transform.");
        }

        Renderer[] renderers =
            socket.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
        {
            throw new InvalidOperationException(
                "The attached Dark Knight sword has no Renderer.");
        }

        foreach (Renderer renderer in renderers)
        {
            Material[] materials = renderer.sharedMaterials;
            if (materials.Length == 0)
            {
                throw new InvalidOperationException(
                    "The attached Dark Knight sword has no material.");
            }

            foreach (Material material in materials)
            {
                if (material != swordMaterial)
                {
                    throw new InvalidOperationException(
                        "The attached Dark Knight sword does not use " +
                        SwordMaterialPath + ".");
                }
            }
        }

        if (swordMaterial.shader == null ||
            swordMaterial.shader.name !=
                "Universal Render Pipeline/Lit")
        {
            throw new InvalidOperationException(
                "The Dark Knight sword material is not using URP/Lit.");
        }
    }

    static Transform FindTransform(GameObject root, string objectName)
    {
        Transform[] transforms =
            root.GetComponentsInChildren<Transform>(true);
        foreach (Transform transform in transforms)
        {
            if (transform.name == objectName)
                return transform;
        }

        return null;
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

    static AnimationClip LoadAnimationClip(string assetPath)
    {
        UnityEngine.Object[] assets =
            AssetDatabase.LoadAllAssetsAtPath(assetPath);
        for (int index = 0; index < assets.Length; index++)
        {
            if (assets[index] is AnimationClip clip &&
                !clip.name.StartsWith("__preview__"))
            {
                return clip;
            }
        }

        return null;
    }
}
