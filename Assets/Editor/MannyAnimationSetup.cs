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
    const string RuntimeAnimationRoot =
        "Assets/Animations/";
    const string AnimationRoot =
        MannyRoot + "Animations/Default/";
    const string ImportMarker = "NAN2026_MANNY_IMPORT_V2";
    const string ModelPath =
        MannyRoot + "Models/Default/SKM_Manny_Simple.fbx";
    const string UncompressedFmcLocomotionRoot =
        AnimationRoot + "FMCBaseLocomotion/";

    void OnPreprocessModel()
    {
        bool isMannyAsset =
            assetPath.StartsWith(MannyRoot, StringComparison.Ordinal);
        bool isRuntimeAnimation =
            assetPath.StartsWith(
                RuntimeAnimationRoot,
                StringComparison.Ordinal) &&
            assetPath.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase);
        if (!isMannyAsset && !isRuntimeAnimation)
            return;

        ModelImporter importer = (ModelImporter)assetImporter;
        importer.animationType = ModelImporterAnimationType.Generic;
        importer.importCameras = false;
        importer.importLights = false;
        importer.importConstraints = false;
        importer.materialImportMode = ModelImporterMaterialImportMode.None;
        importer.userData = ImportMarker;

        bool isMannyAnimation =
            assetPath.StartsWith(AnimationRoot, StringComparison.Ordinal) &&
            assetPath.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase);
        bool isAnimation =
            isMannyAnimation || isRuntimeAnimation;
        importer.importAnimation = isAnimation;

        if (!isAnimation)
        {
            importer.importBlendShapes = false;
            importer.isReadable = false;
            importer.optimizeMeshPolygons = true;
            importer.optimizeMeshVertices = true;
            return;
        }

        importer.animationCompression =
            isRuntimeAnimation ||
            assetPath.StartsWith(
                UncompressedFmcLocomotionRoot,
                StringComparison.Ordinal)
                ? ModelImporterAnimationCompression.Off
                : ModelImporterAnimationCompression.Optimal;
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
                path == ModelPath ||
                (path.StartsWith(
                     RuntimeAnimationRoot,
                     StringComparison.Ordinal) &&
                 path.EndsWith(
                     ".fbx",
                     StringComparison.OrdinalIgnoreCase)) ||
                (path.StartsWith(
                     AnimationRoot,
                     StringComparison.Ordinal) &&
                 path.EndsWith(
                     ".fbx",
                     StringComparison.OrdinalIgnoreCase))))
        {
            MannyAnimationSetup.Schedule();
        }
    }
}

public static class MannyAnimationSetup
{
    const string ImportMarker = "NAN2026_MANNY_IMPORT_V2";
    const string MannyRoot = "Assets/Characters/Manny";
    const string ModelPath =
        MannyRoot + "/Models/Default/SKM_Manny_Simple.fbx";
    const string IdlePath =
        MannyRoot + "/Animations/Default/MM_Idle.fbx";
    const string AnimationLibraryRoot = "Assets/Animations";
    const string WalkAnimationFolder =
        AnimationLibraryRoot + "/Walk";
    const string RunAnimationFolder =
        AnimationLibraryRoot + "/Run";
    const string AttackAnimationFolder =
        AnimationLibraryRoot + "/Attack";
    const string Texture01Path =
        MannyRoot + "/Textures/Default/T_Manny_01_D.png";
    const string Normal01Path =
        MannyRoot + "/Textures/Default/T_Manny_01_BN.png";
    const string Texture02Path =
        MannyRoot + "/Textures/Default/T_Manny_02_D.png";
    const string Normal02Path =
        MannyRoot + "/Textures/Default/T_Manny_02_BN.png";
    const string GeneratedIdlePath =
        AnimationLibraryRoot + "/Idle/Manny_Idle_AxisSafe.anim";
    const string GeneratedLocomotionFolder =
        MannyRoot +
        "/Animations/Default/Generated/FMCBaseLocomotion";
    const string GeneratedRollFolder =
        AnimationLibraryRoot + "/Roll";
    const string LocomotionSyncProfilePath =
        GeneratedLocomotionFolder +
        "/MannyLocomotionSyncProfile.asset";
    const string Material01Path =
        MannyRoot + "/Materials/Default/Manny_01.mat";
    const string Material02Path =
        MannyRoot + "/Materials/Default/Manny_02.mat";
    const string ControllerPath =
        MannyRoot + "/Controllers/Default/MannyLocomotion.controller";
    const string PrefabPath =
        MannyRoot + "/Prefabs/Default/MannyPlayerVisual.prefab";
    const string DarkKnightPrefabPath =
        "Assets/Characters/DarkKnight/Prefabs/Default/" +
        "DarkKnightMalePlayerVisual.prefab";
    const string ScenePath = "Assets/Scenes/SampleSceneChanpago.unity";
    const string SetupRequestPath = "Library/MannyAnimationSetup.request";
    // 이 값보다 작은 접지 보정은 무시한다. 재실행 시 부동소수점 오차가
    // localPosition 에 누적돼 씬에 diff 가 남는 것을 막기 위한 임계값.
    const float GroundOffsetEpsilon = 0.0001f;
    static readonly string[] DirectionNames =
    {
        "Fwd",
        "Fwd_Left",
        "Left",
        "Bwd_Left",
        "Bwd",
        "Bwd_Right",
        "Right",
        "Fwd_Right"
    };
    static readonly string[] DarkKnightDirectionSuffixes =
    {
        "Fwd",
        "FwdLeft",
        "Left",
        "BwdLeft",
        "Bwd",
        "BwdRight",
        "Right",
        "FwdRight"
    };
    static readonly string[] RunDirectionNames =
    {
        "Fwd",
        "Fwd_Left",
        "Fwd_Right"
    };
    // BS_Idle_Walk_Run has a duplicated backward sample at both ends so
    // interpolation stays continuous across the -180 / +180 seam.
    static readonly float[] FmcDirectionAngles =
    {
        -180f,
        -135f,
        -90f,
        -45f,
        0f,
        45f,
        90f,
        135f,
        180f
    };
    static readonly int[] FmcDirectionClipIndexes =
    {
        4,
        3,
        2,
        1,
        0,
        7,
        6,
        5,
        4
    };
    static readonly float[] RunDirectionAngles =
    {
        -45f,
        0f,
        45f
    };
    static readonly int[] RunDirectionClipIndexes =
    {
        1,
        0,
        2
    };
    // Normalized planted-foot onset phases measured from the source FBX keys.
    // The directional clips do not all begin on the same planted foot, so
    // using these per-clip phases prevents foot-phase conflicts while
    // blending between directions.
    static readonly Vector2[] WalkContactPhases =
    {
        new(2f / 32f, 18f / 32f),  // F
        new(2f / 32f, 18f / 32f),  // FL
        new(17f / 32f, 30f / 32f), // L
        new(6f / 32f, 22f / 32f),  // BL
        new(4f / 32f, 22f / 32f),  // B
        new(4f / 32f, 22f / 32f),  // BR
        new(16f / 32f, 0f),        // R
        new(2f / 32f, 18f / 32f)   // FR
    };
    static readonly Vector2[] RunContactPhases =
    {
        new(1f / 24f, 12f / 24f), // F
        new(1f / 24f, 12f / 24f), // FL
        new(1f / 24f, 12f / 24f)  // FR
    };
    // Production FMC BlendSpace:
    // Direction -180..180 and Speed 0..600 cm/s.
    // Unity's directional 2D tree represents the same polar samples with
    // radius = Speed / 600.
    const float FmcWalkSpeed = 300f;
    const float FmcJogSpeed = 600f;
    static readonly string[] WalkSourcePaths =
        DarkKnightDirectionSuffixes
            .Select(direction =>
                $"{WalkAnimationFolder}/" +
                $"Anim_DKM_Walk_{direction}.fbx")
            .ToArray();
    static readonly string[] JogSourcePaths =
    {
        RunAnimationFolder + "/Anim_DKM_Run_Alert_Fwd.fbx",
        RunAnimationFolder + "/Anim_DKM_Run_Alert_FwdLeft.fbx",
        RunAnimationFolder + "/Anim_DKM_Run_Alert_FwdRight.fbx"
    };
    static readonly string[] AttackSourcePaths =
    {
        AttackAnimationFolder + "/AS_HK_Combo3.fbx",
        AttackAnimationFolder + "/AS_HK_Combo5.fbx",
        AttackAnimationFolder + "/AS_HK_JumpAttack2.fbx"
    };
    const string RoarClipPath =
        AttackAnimationFolder + "/Roar_Combo1Hands.anim";
    static readonly string[] RollClipPaths =
    {
        GeneratedRollFolder + "/Roll_Combat_F_0_InPlace.anim",
        GeneratedRollFolder +
            "/Roll_Combat_to_Run_F_L_45_InPlace.anim",
        GeneratedRollFolder + "/Roll_Combat_to_Run_L_InPlace.anim",
        GeneratedRollFolder + "/Roll_Combat_B_L_45_InPlace.anim",
        GeneratedRollFolder + "/Roll_Combat_B_180_InPlace.anim",
        GeneratedRollFolder + "/Roll_Combat_B_R_45_InPlace.anim",
        GeneratedRollFolder + "/Roll_Combat_to_Run_R_InPlace.anim",
        GeneratedRollFolder +
            "/Roll_Combat_to_Run_F_R_45_InPlace.anim"
    };
    static readonly string[] DirectionalSourcePaths =
        WalkSourcePaths.Concat(JogSourcePaths).ToArray();
    static readonly string[] ImportedSourcePaths =
    new[]
    {
        ModelPath,
        IdlePath,
        Texture01Path,
        Normal01Path,
        Texture02Path,
        Normal02Path
    }
        .Concat(DirectionalSourcePaths)
        .Concat(AttackSourcePaths)
        .ToArray();

    public static void Schedule()
    {
        EditorApplication.delayCall -= TryAutoSetup;
        EditorApplication.delayCall += TryAutoSetup;
    }

    /// <summary>
    /// <see cref="SetupRequestPath"/> 요청 파일이 있을 때만 셋업을 예약한다.
    ///
    /// <para>요청 파일이 없으면 즉시 빠져나가므로, 프로젝트를 여는 것만으로
    /// 이 경로가 도는 일은 없다. 에셋 import 시의 자동 실행은
    /// <c>MannyAssetPostprocessor.OnPostprocessAllAssets</c> 가 따로 건다.</para>
    ///
    /// <para><b>Play Mode 를 끄는 이유</b> — 셋업은 에셋을 다시 생성하는데, Play Mode
    /// 중에는 그 반영이 보장되지 않는다. 그래서 <see cref="TryAutoSetup"/> 이 재생 중이면
    /// 재생을 멈추고 편집 모드로 돌아온 뒤에 처리한다. 요청 파일은 <c>Library/</c> 에
    /// 있어 커밋되지 않으며, 셋업이 성공하면 지워진다.</para>
    ///
    /// <para>짝이 되는 장치로 <c>MannyAnimationPlayModeValidator</c> 가 있다. 그쪽은
    /// 반대로 Play Mode 를 <b>켜서</b> 런타임 동작을 검증한다.</para>
    /// </summary>
    [InitializeOnLoadMethod]
    static void ScheduleRequestedSetup()
    {
        bool explicitlyRequested =
            File.Exists(SetupRequestPath);
        bool attackSetupRequired =
            AttackSetupRequiresUpdate();
        if (!explicitlyRequested && !attackSetupRequired)
            return;

        Debug.Log(
            "NAN2026_MANNY_SETUP: queued " +
            $"(attackSetup={attackSetupRequired}, " +
            $"playMode={EditorApplication.isPlayingOrWillChangePlaymode}).");
        EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        Schedule();
    }

    static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredEditMode &&
            (File.Exists(SetupRequestPath) ||
             AttackSetupRequiresUpdate()))
        {
            Schedule();
        }
    }

    static bool AttackSetupRequiresUpdate()
    {
        if (!AttackSourcePaths.All(path =>
                LoadAnimationClip(path) != null) ||
            LoadAnimationClip(RoarClipPath) == null)
        {
            return false;
        }

        if (!AttackAnimationClipsAreConfigured())
            return true;

        AnimationClip[] attackClips =
            AttackSourcePaths
                .Select(LoadAnimationClip)
                .ToArray();
        if (attackClips.Any(clip => clip == null))
            return true;
        AnimationClip roarClip =
            LoadAnimationClip(RoarClipPath);
        if (roarClip == null)
            return true;

        if (!PrefabUsesFullBodyActionClips(
                PrefabPath,
                attackClips,
                roarClip))
        {
            return true;
        }

        return
            AssetDatabase.LoadAssetAtPath<GameObject>(
                DarkKnightPrefabPath) != null &&
            !PrefabUsesFullBodyActionClips(
                DarkKnightPrefabPath,
                attackClips,
                roarClip);
    }

    static bool PrefabUsesFullBodyActionClips(
        string prefabPath,
        AnimationClip[] expectedAttackClips,
        AnimationClip expectedRoarClip)
    {
        GameObject prefab =
            AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        MannyMarkerSyncedLocomotion locomotion =
            prefab != null
                ? prefab.GetComponent<MannyMarkerSyncedLocomotion>()
                : null;
        AnimationClip[] configuredClips =
            locomotion != null
                ? locomotion.AttackClips
                : null;
        return configuredClips != null &&
               configuredClips.Length == expectedAttackClips.Length &&
               configuredClips
                   .Zip(
                       expectedAttackClips,
                       (configured, expected) =>
                           configured == expected)
                   .All(matches => matches) &&
               locomotion.RoarClip == expectedRoarClip;
    }

    [MenuItem("Tools/Nan2026/Setup Manny Animation Test")]
    public static void SetupFromMenu()
    {
        AssetDatabase.Refresh(
            ImportAssetOptions.ForceSynchronousImport |
            ImportAssetOptions.ForceUpdate);
        if (!ImportSettingsAreConfigured())
            ReimportSourceAssets();
        if (!AnimationClipsAreConfigured())
            ConfigureAllAnimationClips();
        if (SceneManager.GetActiveScene().path != ScenePath)
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        Setup(showDialogOnFailure: true, applySceneChanges: true);
    }

    public static void SetupLocomotionFromBatchMode()
    {
        AssetDatabase.Refresh(
            ImportAssetOptions.ForceSynchronousImport |
            ImportAssetOptions.ForceUpdate);
        if (!ImportSettingsAreConfigured())
            ReimportSourceAssets();
        if (!AnimationClipsAreConfigured())
            ConfigureAllAnimationClips();
        if (!Setup(
                showDialogOnFailure: false,
                applySceneChanges: false))
        {
            throw new InvalidOperationException(
                "Dark Knight locomotion setup failed.");
        }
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
            ConfigureAllAnimationClips();
            Schedule();
            return;
        }

        Setup(showDialogOnFailure: false, applySceneChanges: false);
    }

    /// <param name="applySceneChanges">
    /// 씬(<see cref="ScenePath"/>)과 Build Settings 를 갱신할지 여부.
    ///
    /// <b>자동 실행에서는 반드시 false 여야 한다.</b> 이 스크립트가 만드는 다른
    /// 산출물(머티리얼·clip·controller·prefab)은 전부
    /// <c>Assets/Characters/Manny/</c> 아래의 이 스크립트 소유물이지만, 씬과
    /// Build Settings 는 팀이 함께 쓰는 파일이다. 프로젝트를 열기만 해도 공유
    /// 파일이 바뀌면 전원의 작업 트리에 잡음이 쌓이고, 팀이 씬을 직접 구성한
    /// 뒤에는 그 구성과 충돌한다.
    /// </param>
    static bool Setup(bool showDialogOnFailure, bool applySceneChanges)
    {
        if (!RequiredAssetsExist())
            return false;

        try
        {
            EnsureFolder(MannyRoot + "/Models/Default");
            EnsureFolder(MannyRoot + "/Textures/Default");
            EnsureFolder(MannyRoot + "/Materials/Default");
            EnsureFolder(MannyRoot + "/Controllers/Default");
            EnsureFolder(MannyRoot + "/Prefabs/Default");
            EnsureFolder(MannyRoot + "/Animations/Default/Generated");
            EnsureFolder(GeneratedLocomotionFolder);

            Material material01 = CreateOrUpdateMaterial(
                Material01Path,
                Texture01Path,
                Normal01Path);
            Material material02 = CreateOrUpdateMaterial(
                Material02Path,
                Texture02Path,
                Normal02Path);
            AnimatorController animatorController = CreateAnimatorController(
                out AnimationClip idle,
                out AnimationClip[] walks,
                out AnimationClip[] jogs);
            MannyLocomotionSyncProfile locomotionSyncProfile =
                CreateOrUpdateLocomotionSyncProfile(
                    idle,
                    walks,
                    jogs);
            AnimationClip[] rollClips =
                RollClipPaths
                    .Select(LoadAnimationClip)
                    .ToArray();
            if (rollClips.Any(clip => clip == null))
            {
                throw new InvalidOperationException(
                    "All eight generated in-place roll clips are required.");
            }
            AnimationClip[] attackClips =
                AttackSourcePaths
                    .Select(LoadAnimationClip)
                    .ToArray();
            if (attackClips.Any(clip => clip == null))
            {
                throw new InvalidOperationException(
                    "All three HandsomeKatana attack clips are required.");
            }
            AnimationClip roarClip =
                LoadAnimationClip(RoarClipPath);
            if (roarClip == null)
            {
                throw new InvalidOperationException(
                    "The generated Dark Knight roar clip is required.");
            }
            GameObject visualPrefab = CreateVisualPrefab(
                animatorController,
                locomotionSyncProfile,
                rollClips,
                attackClips,
                roarClip,
                material01,
                material02);
            ConfigureExistingVisualAttacks(
                DarkKnightPrefabPath,
                attackClips,
                roarClip);

            // 씬과 빌드 설정은 팀 공유 파일이므로 자동 실행에서는 건드리지 않는다.
            // 메뉴로 명시적으로 실행했을 때만 반영한다(→ Setup 의 주석).
            if (applySceneChanges)
            {
                AddMannyToScene(visualPrefab, animatorController);
                UpdateBuildSettings();
            }

            AssetDatabase.SaveAssets();
            if (File.Exists(SetupRequestPath))
                File.Delete(SetupRequestPath);
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            Debug.Log(
                "NAN2026_MANNY_SETUP: PASS - Dark Knight eight-direction " +
                "walk plus F/FL/FR run locomotion and the unchanged " +
                "full-body roll action slot, plus three runtime-in-place " +
                "HandsomeKatana attacks are configured" +
                (applySceneChanges
                    ? ", including scene and build settings."
                    : ". (씬·빌드 설정은 건너뜀 — 메뉴에서 실행할 때만 반영됩니다.)"));
            return true;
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

            return false;
        }
    }

    static bool RequiredAssetsExist()
    {
        return AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath) != null &&
               LoadAnimationClip(IdlePath) != null &&
               DirectionalSourcePaths.All(path =>
                   LoadAnimationClip(path) != null) &&
               AttackSourcePaths.All(path =>
                   LoadAnimationClip(path) != null) &&
               LoadAnimationClip(RoarClipPath) != null &&
               RollClipPaths.All(path =>
                   LoadAnimationClip(path) != null);
    }

    static bool ImportSettingsAreConfigured()
    {
        bool markersConfigured =
            ImportedSourcePaths.All(path =>
            {
                AssetImporter importer = AssetImporter.GetAtPath(path);
                return importer != null &&
                       importer.userData == ImportMarker;
            });
        bool locomotionConfigured =
            DirectionalSourcePaths.All(path =>
            {
                ModelImporter importer =
                    AssetImporter.GetAtPath(path) as ModelImporter;
                return importer != null &&
                       importer.importAnimation &&
                       importer.animationType ==
                           ModelImporterAnimationType.Generic &&
                       importer.animationCompression ==
                           ModelImporterAnimationCompression.Off &&
                       importer.resampleCurves;
            });
        bool attacksConfigured =
            AttackSourcePaths.All(path =>
            {
                ModelImporter importer =
                    AssetImporter.GetAtPath(path) as ModelImporter;
                return importer != null &&
                       importer.importAnimation &&
                       importer.animationType ==
                           ModelImporterAnimationType.Generic &&
                       importer.animationCompression ==
                           ModelImporterAnimationCompression.Off &&
                       importer.resampleCurves;
            });
        return
            markersConfigured &&
            locomotionConfigured &&
            attacksConfigured;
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
        if (!AnimationClipIsConfigured(
                IdlePath,
                "Idle",
                lockRootRotation: true))
        {
            return false;
        }

        return
            DirectionalSourcePaths.All(path =>
                AnimationClipIsConfigured(
                    path,
                    Path.GetFileNameWithoutExtension(path),
                    lockRootRotation: false)) &&
            AttackAnimationClipsAreConfigured();
    }

    static bool AttackAnimationClipsAreConfigured()
    {
        return AttackSourcePaths.All(path =>
            AttackAnimationClipIsConfigured(
                path,
                Path.GetFileNameWithoutExtension(path)));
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

    static bool AttackAnimationClipIsConfigured(
        string path,
        string clipName)
    {
        ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
        if (importer == null || importer.clipAnimations.Length == 0)
            return false;

        return importer.clipAnimations.All(clip =>
            clip.name == clipName &&
            !clip.loopTime &&
            !clip.loopPose &&
            !clip.lockRootRotation &&
            !clip.lockRootHeightY &&
            !clip.lockRootPositionXZ);
    }

    static void ConfigureAttackAnimationClip(
        string path,
        string clipName)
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
            clip.loopTime = false;
            clip.loopPose = false;
            clip.lockRootRotation = false;
            clip.lockRootHeightY = false;
            clip.lockRootPositionXZ = false;
        }

        importer.clipAnimations = clips;
        importer.SaveAndReimport();
    }

    static void ConfigureAllAnimationClips()
    {
        if (!AnimationClipIsConfigured(
                IdlePath,
                "Idle",
                lockRootRotation: true))
        {
            ConfigureAnimationClip(
                IdlePath,
                "Idle",
                lockRootRotation: true);
        }

        foreach (string path in DirectionalSourcePaths)
        {
            string clipName = Path.GetFileNameWithoutExtension(path);
            if (AnimationClipIsConfigured(
                    path,
                    clipName,
                    lockRootRotation: false))
            {
                continue;
            }

            ConfigureAnimationClip(
                path,
                clipName,
                lockRootRotation: false);
        }

        foreach (string path in AttackSourcePaths)
        {
            string clipName = Path.GetFileNameWithoutExtension(path);
            if (AttackAnimationClipIsConfigured(
                    path,
                    clipName))
            {
                continue;
            }

            ConfigureAttackAnimationClip(
                path,
                clipName);
        }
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

    static AnimatorController CreateAnimatorController(
        out AnimationClip idle,
        out AnimationClip[] walks,
        out AnimationClip[] jogs)
    {
        idle = CreateOrUpdateAxisSafeClip(
            IdlePath,
            GeneratedIdlePath,
            "Manny Idle Axis Safe");
        walks = LoadDirectionalClips(WalkSourcePaths);
        jogs = LoadDirectionalClips(JogSourcePaths);
        if (idle == null ||
            walks.Any(clip => clip == null) ||
            jogs.Any(clip => clip == null))
        {
            throw new InvalidOperationException(
                "Idle or directional locomotion clip was not imported.");
        }

        AnimatorController controller =
            AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (controller == null)
        {
            controller =
                AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
        }

        EnsureFloatParameter(controller, "Direction");
        EnsureFloatParameter(controller, "GroundSpeed");
        EnsureBoolParameter(controller, "ShouldMove");
        EnsureFloatParameter(controller, "AimYaw");
        RemoveParameterIfPresent(controller, "MoveX");
        RemoveParameterIfPresent(controller, "MoveY");
        RemoveLayerIfPresent(controller, "Upper Body Aim");
        RemoveParameterIfPresent(controller, "UpperBodyMove");

        BlendTree locomotion = GetOrCreateBlendTree(
            controller,
            "FMC Base Locomotion 2D",
            "Directional Locomotion 2D");
        locomotion.blendType = BlendTreeType.FreeformCartesian2D;
        locomotion.blendParameter = "Direction";
        locomotion.blendParameterY = "GroundSpeed";
        locomotion.useAutomaticThresholds = false;
        ChildMotion[] locomotionChildren =
            new ChildMotion[
                FmcDirectionAngles.Length * 2 +
                RunDirectionAngles.Length];
        for (int sampleIndex = 0;
             sampleIndex < FmcDirectionAngles.Length;
             sampleIndex++)
        {
            float direction = FmcDirectionAngles[sampleIndex];
            int clipIndex = FmcDirectionClipIndexes[sampleIndex];
            locomotionChildren[sampleIndex] =
                new ChildMotion
                {
                    motion = idle,
                    position = new Vector2(direction, 0f),
                    timeScale = 1f,
                    cycleOffset = 0f
                };
            locomotionChildren[
                FmcDirectionAngles.Length + sampleIndex] =
                new ChildMotion
                {
                    motion = walks[clipIndex],
                    position = new Vector2(direction, FmcWalkSpeed),
                    timeScale = 1f,
                    cycleOffset = 0f
                };
        }

        int runSampleOffset =
            FmcDirectionAngles.Length * 2;
        for (int sampleIndex = 0;
             sampleIndex < RunDirectionAngles.Length;
             sampleIndex++)
        {
            locomotionChildren[runSampleOffset + sampleIndex] =
                new ChildMotion
                {
                    motion = jogs[RunDirectionClipIndexes[sampleIndex]],
                    position = new Vector2(
                        RunDirectionAngles[sampleIndex],
                        FmcJogSpeed),
                    timeScale = 1f,
                    cycleOffset = 0f
                };
        }
        locomotion.children = locomotionChildren;

        AnimatorStateMachine baseStateMachine =
            controller.layers[0].stateMachine;
        AnimatorState idleState = baseStateMachine.states
            .Select(child => child.state)
            .FirstOrDefault(state => state.name == "Idle");
        if (idleState == null)
        {
            idleState = baseStateMachine.AddState(
                "Idle",
                new Vector3(100f, 100f));
        }
        idleState.motion = idle;

        AnimatorState locomotionState = baseStateMachine.states
            .Select(child => child.state)
            .FirstOrDefault(state =>
                state.name == "FMC Base Locomotion" ||
                state.name == "Directional Locomotion" ||
                state.name == "Idle / Run");
        if (locomotionState == null)
        {
            locomotionState =
                baseStateMachine.AddState(
                    "FMC Base Locomotion",
                    new Vector3(360f, 100f));
        }

        locomotionState.name = "FMC Base Locomotion";
        locomotionState.motion = locomotion;
        baseStateMachine.defaultState = idleState;

        AnimatorStateTransition beginMoving = EnsureTransition(
            idleState,
            locomotionState,
            0.2f,
            AnimatorConditionMode.If,
            "ShouldMove");
        AnimatorStateTransition stopMoving = EnsureTransition(
            locomotionState,
            idleState,
            0.3f,
            AnimatorConditionMode.IfNot,
            "ShouldMove");

        RemoveTransitionsExcept(idleState, beginMoving);
        RemoveTransitionsExcept(locomotionState, stopMoving);

        EditorUtility.SetDirty(idleState);
        EditorUtility.SetDirty(locomotionState);
        EditorUtility.SetDirty(beginMoving);
        EditorUtility.SetDirty(stopMoving);
        EditorUtility.SetDirty(controller);
        EditorUtility.SetDirty(locomotion);
        return controller;
    }

    /// <summary>
    /// from → to 전이를 <b>재사용</b>하고, 없을 때만 새로 만든다.
    ///
    /// 이 함수가 존재하는 이유는 멱등성이다. RemoveTransition 후 AddTransition 으로
    /// 다시 만들면 내용이 똑같아도 <see cref="AnimatorStateTransition"/> 이 새 객체가
    /// 되어 fileID 가 새로 발급되고, .controller 에 의미 없는 diff 가 남는다. 팀원마다
    /// 다른 fileID 로 갈리므로 병합 충돌의 원인이 된다.
    ///
    /// 반대로 이미 있는 전이에 <b>같은 값을 다시 대입하는 것은 안전하다</b> — 직렬화
    /// 결과가 동일해 diff 가 생기지 않는다. conditions 도 fileID 없는 struct 배열이라
    /// 통째로 갈아끼워도 무방하다.
    /// </summary>
    static AnimatorStateTransition EnsureTransition(
        AnimatorState from,
        AnimatorState to,
        float duration,
        AnimatorConditionMode mode,
        string parameter)
    {
        AnimatorStateTransition transition = from.transitions
            .FirstOrDefault(candidate => candidate.destinationState == to);
        if (transition == null)
            transition = from.AddTransition(to);

        transition.hasExitTime = false;
        transition.hasFixedDuration = true;
        transition.duration = duration;
        transition.conditions = new[]
        {
            new AnimatorCondition
            {
                mode = mode,
                parameter = parameter,
                threshold = 0f
            }
        };
        return transition;
    }

    /// <summary>
    /// 의도한 전이 하나만 남기고 나머지를 제거한다. 원래의 "전부 지우고 다시 만들기"가
    /// 보장하던 정리 효과를 유지하되, 살릴 전이의 fileID 는 건드리지 않는다.
    /// </summary>
    static void RemoveTransitionsExcept(
        AnimatorState state,
        AnimatorStateTransition keep)
    {
        foreach (AnimatorStateTransition transition in state.transitions.ToArray())
        {
            if (transition != keep)
                state.RemoveTransition(transition);
        }
    }

    static MannyLocomotionSyncProfile CreateOrUpdateLocomotionSyncProfile(
        AnimationClip idle,
        AnimationClip[] walks,
        AnimationClip[] jogs)
    {
        if (idle == null ||
            walks == null ||
            jogs == null ||
            walks.Length != DirectionNames.Length ||
            jogs.Length != RunDirectionNames.Length)
        {
            throw new InvalidOperationException(
                "Dark Knight locomotion requires eight walk clips and " +
                "three forward run clips.");
        }

        MannyLocomotionSyncProfile profile =
            AssetDatabase.LoadAssetAtPath<MannyLocomotionSyncProfile>(
                LocomotionSyncProfilePath);
        if (profile == null)
        {
            profile =
                ScriptableObject.CreateInstance<MannyLocomotionSyncProfile>();
            profile.name = "Manny Locomotion Sync Profile";
            AssetDatabase.CreateAsset(profile, LocomotionSyncProfilePath);
        }

        profile.Configure(
            idle,
            CreateSyncProfileEntries(
                WalkSourcePaths,
                walks,
                WalkContactPhases),
            CreateSyncProfileEntries(
                JogSourcePaths,
                jogs,
                RunContactPhases));
        if (!profile.IsValid)
        {
            throw new InvalidOperationException(
                "Generated Manny locomotion sync profile is invalid.");
        }

        EditorUtility.SetDirty(profile);
        return profile;
    }

    static MannyLocomotionSyncClip[] CreateSyncProfileEntries(
        string[] sourcePaths,
        AnimationClip[] clips,
        Vector2[] contactPhases)
    {
        if (sourcePaths == null ||
            clips == null ||
            contactPhases == null ||
            sourcePaths.Length != clips.Length ||
            sourcePaths.Length != contactPhases.Length)
        {
            throw new InvalidOperationException(
                "Locomotion source paths and clips do not match.");
        }

        MannyLocomotionSyncClip[] entries =
            new MannyLocomotionSyncClip[sourcePaths.Length];
        for (int index = 0; index < entries.Length; index++)
        {
            AnimationClip clip = clips[index];
            if (clip == null)
            {
                throw new InvalidOperationException(
                    "Missing locomotion clip: " +
                    sourcePaths[index]);
            }

            MannyFootSyncMarker[] markers =
                CreateSyncMarkers(
                    clip,
                    contactPhases[index]);

            MannyLocomotionSyncClip entry =
                new MannyLocomotionSyncClip();
            entry.Configure(
                Path.GetFileNameWithoutExtension(sourcePaths[index]),
                clip,
                markers.ToArray());
            entries[index] = entry;
        }

        return entries;
    }

    static MannyFootSyncMarker[] CreateSyncMarkers(
        AnimationClip clip,
        Vector2 contactPhases)
    {
        float duration = Mathf.Max(clip.length, 0.01f);
        return new[]
        {
            new MannyFootSyncMarker(
                MannyFootSide.Left,
                Mathf.Repeat(contactPhases.x, 1f) * duration),
            new MannyFootSyncMarker(
                MannyFootSide.Right,
                Mathf.Repeat(contactPhases.y, 1f) * duration)
        };
    }

    static AnimationClip[] LoadDirectionalClips(string[] sourcePaths)
    {
        return sourcePaths
            .Select(LoadAnimationClip)
            .ToArray();
    }

    static void EnsureFloatParameter(
        AnimatorController controller,
        string parameterName)
    {
        if (!controller.parameters.Any(parameter =>
                parameter.name == parameterName))
        {
            controller.AddParameter(
                parameterName,
                AnimatorControllerParameterType.Float);
        }
    }

    static void EnsureBoolParameter(
        AnimatorController controller,
        string parameterName)
    {
        if (!controller.parameters.Any(parameter =>
                parameter.name == parameterName))
        {
            controller.AddParameter(
                parameterName,
                AnimatorControllerParameterType.Bool);
        }
    }

    static void RemoveParameterIfPresent(
        AnimatorController controller,
        string parameterName)
    {
        AnimatorControllerParameter parameter =
            controller.parameters.FirstOrDefault(candidate =>
                candidate.name == parameterName);
        if (parameter != null)
            controller.RemoveParameter(parameter);
    }

    static void RemoveLayerIfPresent(
        AnimatorController controller,
        string layerName)
    {
        int layerIndex = Array.FindIndex(
            controller.layers,
            layer => layer.name == layerName);
        if (layerIndex > 0)
            controller.RemoveLayer(layerIndex);
    }

    static BlendTree GetOrCreateBlendTree(
        AnimatorController controller,
        string treeName,
        string legacyName)
    {
        BlendTree[] trees = AssetDatabase
            .LoadAllAssetsAtPath(ControllerPath)
            .OfType<BlendTree>()
            .ToArray();
        BlendTree tree = trees.FirstOrDefault(candidate =>
            candidate.name == treeName);
        if (tree == null && !string.IsNullOrEmpty(legacyName))
        {
            tree = trees.FirstOrDefault(candidate =>
                candidate.name == legacyName);
        }

        if (tree == null)
        {
            tree = new BlendTree();
            AssetDatabase.AddObjectToAsset(tree, controller);
        }

        tree.name = treeName;
        return tree;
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

            AnimationCurve sourceCurve =
                AnimationUtility.GetEditorCurve(source, binding);
            AnimationCurve copiedCurve =
                new(sourceCurve.keys)
                {
                    preWrapMode = sourceCurve.preWrapMode,
                    postWrapMode = sourceCurve.postWrapMode
                };
            AnimationUtility.SetEditorCurve(
                generated,
                binding,
                copiedCurve);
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

    static void ConfigureExistingVisualAttacks(
        string prefabPath,
        AnimationClip[] attackClips,
        AnimationClip roarClip)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) == null ||
            PrefabUsesFullBodyActionClips(
                prefabPath,
                attackClips,
                roarClip))
        {
            return;
        }

        GameObject contents =
            PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            MannyMarkerSyncedLocomotion locomotion =
                contents.GetComponent<MannyMarkerSyncedLocomotion>();
            if (locomotion == null)
            {
                throw new InvalidOperationException(
                    $"{prefabPath} has no marker-synchronized locomotion.");
            }

            locomotion.Configure(
                locomotion.SyncProfile,
                locomotion.RollClips,
                attackClips,
                roarClip);
            EditorUtility.SetDirty(locomotion);
            PrefabUtility.SaveAsPrefabAsset(
                contents,
                prefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    static GameObject CreateVisualPrefab(
        RuntimeAnimatorController animatorController,
        MannyLocomotionSyncProfile locomotionSyncProfile,
        AnimationClip[] rollClips,
        AnimationClip[] attackClips,
        AnimationClip roarClip,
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
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        MannyMarkerSyncedLocomotion markerSyncedLocomotion =
            instance.GetComponent<MannyMarkerSyncedLocomotion>();
        if (markerSyncedLocomotion == null)
        {
            markerSyncedLocomotion =
                instance.AddComponent<MannyMarkerSyncedLocomotion>();
        }
        markerSyncedLocomotion.Configure(
            locomotionSyncProfile,
            rollClips,
            attackClips,
            roarClip);
        EditorUtility.SetDirty(markerSyncedLocomotion);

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

        bool changed = false;

        Transform oldVisual = player.transform.Find("MannyVisual");

        // 팀이 다른 캐릭터로 씬을 구성했으면 개입하지 않는다.
        //
        // 이 스크립트의 씬 배치는 최초 부트스트랩용이다. 그런데 InstantiatePrefab
        // 은 조건 없이 호출되므로, "MannyVisual" 이 없다는 이유만으로 Manny 를
        // 새로 붙이면 이미 있는 다른 캐릭터 옆에 중복으로 쌓인다. 실제로 씬이
        // DarkKnight 로 교체된 뒤 플레이어에 메시가 두 개 붙는 일이 있었다.
        if (oldVisual == null)
        {
            Animator existingVisual = player.GetComponentInChildren<Animator>(true);
            if (existingVisual != null)
            {
                Debug.Log(
                    "NAN2026_MANNY_SETUP: 플레이어에 이미 다른 캐릭터 비주얼" +
                    $"('{existingVisual.gameObject.name}')이 있어 씬 배치를 " +
                    "건너뜁니다. Manny 로 되돌리려면 그 자식을 먼저 제거하세요.");
                return;
            }
        }

        // 이미 올바른 프리팹 인스턴스면 그대로 쓴다. 무조건 파괴 후 재생성하면
        // 씬 안의 fileID 가 전부 새로 발급돼, 아무것도 안 바뀌었는데도 .unity 에
        // diff 가 남는다(참조하는 쪽 — 예: playerController 의 animator 필드 —
        // 까지 따라 바뀐다).
        bool oldVisualIsCurrent =
            oldVisual != null &&
            PrefabUtility.GetCorrespondingObjectFromSource(oldVisual.gameObject) ==
                visualPrefab;

        GameObject visual;
        if (oldVisualIsCurrent)
        {
            visual = oldVisual.gameObject;
        }
        else
        {
            if (oldVisual != null)
                UnityEngine.Object.DestroyImmediate(oldVisual.gameObject);

            visual = (GameObject)PrefabUtility.InstantiatePrefab(
                visualPrefab,
                scene);
            visual.name = "MannyVisual";
            visual.transform.SetParent(player.transform, false);
            changed = true;
        }

        Animator animator = visual.GetComponent<Animator>();
        animator.runtimeAnimatorController = animatorController;
        animator.applyRootMotion = false;

        changed |= GroundVisual(player, visual);

        MeshRenderer primitiveRenderer = player.GetComponent<MeshRenderer>();
        if (primitiveRenderer != null)
        {
            UnityEngine.Object.DestroyImmediate(primitiveRenderer);
            changed = true;
        }

        MeshFilter primitiveFilter = player.GetComponent<MeshFilter>();
        if (primitiveFilter != null)
        {
            UnityEngine.Object.DestroyImmediate(primitiveFilter);
            changed = true;
        }

        WebGLTestPlayerController playerController =
            player.GetComponent<WebGLTestPlayerController>();
        if (playerController == null)
            throw new InvalidOperationException(
                "WebGLTestPlayerController was not found on Basic Character.");

        playerController.AssignAnimator(animator);
        EditorUtility.SetDirty(playerController);

        // 바뀐 게 없으면 저장하지 않는다. 무조건 저장하면 작업자가 편집 중이던
        // 씬을 대신 저장해 버리고, Unity 의 재직렬화 잡음까지 파일에 얹힌다.
        if (changed)
        {
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }
    }

    /// <summary>
    /// 발바닥을 CharacterController 바닥에 맞춘다. 이미 맞아 있으면 아무것도 하지
    /// 않는다 — 보정량이 <see cref="GroundOffsetEpsilon"/> 미만이면 건너뛰어,
    /// 재실행마다 부동소수점 오차가 localPosition 에 누적되는 것을 막는다.
    /// </summary>
    /// <returns>실제로 위치를 옮겼으면 true.</returns>
    static bool GroundVisual(GameObject player, GameObject visual)
    {
        CharacterController characterController =
            player.GetComponent<CharacterController>();
        SkinnedMeshRenderer[] renderers =
            visual.GetComponentsInChildren<SkinnedMeshRenderer>(true);

        if (characterController == null || renderers.Length == 0)
            return false;

        Bounds bounds = renderers[0].bounds;
        for (int index = 1; index < renderers.Length; index++)
            bounds.Encapsulate(renderers[index].bounds);

        float controllerBottom = player.transform.TransformPoint(
            characterController.center +
            Vector3.down * (characterController.height * 0.5f)).y;
        float scaleY = Mathf.Max(Mathf.Abs(player.transform.lossyScale.y), 0.0001f);
        float offset = (controllerBottom - bounds.min.y) / scaleY;

        if (Mathf.Abs(offset) < GroundOffsetEpsilon)
            return false;

        visual.transform.localPosition += Vector3.up * offset;
        return true;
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
