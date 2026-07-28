using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 사격형(석궁) 스켈레톤의 <b>AnimatorController · Visual 프리팹</b>을 만든다.
/// <see cref="SkeletonKnightEnemySetup"/> 과 같은 멱등 생성 패턴(규칙 18)이며, 다른 것은
/// 셋뿐이다 — <b>파츠 레시피</b>(팩 프리팹 (12)번의 켜진 파츠), <b>무기</b>(석궁),
/// <b>공격 클립</b>(Human Soldier 팩의 Rifle 발사 — Humanoid 리타게팅).
///
/// <para><b>팩 프리팹 (12)를 그대로 쓰지 않는 이유</b>는 기사 셋업과 같다 — 비활성
/// 렌더러도 머티리얼 참조를 유지해 쓰지 않는 갑옷 텍스처가 전부 빌드에 들어온다.
/// (12)는 <b>레시피로만</b> 읽었고, 아래 <see cref="Parts"/> 가 그 결과다.</para>
///
/// <para><b>규칙 18② 준수</b> — 자동 실행하지 않고 메뉴로만 돈다. 씬은 건드리지
/// 않는다.</para>
/// </summary>
public static class SkeletonCrossbowEnemySetup
{
    const string Root = "Assets/Characters/SkeletonKnight/";
    const string ModelPath = Root + "Models/Default/SK_Skeleton_Knight_Modular.fbx";
    const string PackMaterialRoot = "Assets/Skeleton_Knight_Modular/materials/";
    const string CrossbowPrefabPath =
        "Assets/Skeleton_Knight_Modular/prefab/weapon/SK_crossbow.prefab";

    /// <summary>Rifle 클립이 여기 있다 — 클립 검색 루트에 포함해야 찾는다.</summary>
    const string HumanAnimationsRoot = "Assets/Kevin Iglesias";

    const string ControllerPath =
        Root + "Controllers/Default/Enemy_SkeletonCrossbow.controller";
    const string VisualPrefabPath =
        Root + "Prefabs/Default/SkeletonCrossbowEnemyVisual.prefab";

    const string VisualName = "SkeletonCrossbowEnemyVisual";
    const string WeaponSocketName = "RightHandWeaponSocket";
    const string WeaponName = "SkeletonCrossbow";

    /// <summary>
    /// 석궁이 오른손 그립에 오도록 <c>hand.r</c> 기준으로 맞춘 초기값. 검 소켓
    /// (<see cref="SkeletonKnightEnemySetup"/>)에서 출발해 눈으로 보정한다 — 값이
    /// 소켓에 모여 있으므로 재실행으로 반복 조정이 싸다.
    /// </summary>
    static readonly Vector3 WeaponSocketLocalPosition =
        new(0f, 0.0855f, -0.0365f);

    static readonly Quaternion WeaponSocketLocalRotation =
        Quaternion.Euler(80.971f, 0f, 270f);

    /// <summary>걷기 최대 재생 배율 — 기사 셋업과 같은 근거.</summary>
    const float MaxWalkPlaybackRate = 1.8f;

    /// <summary>
    /// 팩 프리팹 <c>(12)</c> 의 켜진 파츠와 머티리얼 (2026-07-28 레시피 추출).
    /// 나머지 파츠는 삭제한다.
    /// </summary>
    static readonly (string part, string materialPath)[] Parts =
    {
        ("head", "skeleton/M_Skeleton.mat"),
        ("spine", "skeleton/M_Skeleton.mat"),
        ("ribs", "skeleton/M_Skeleton.mat"),
        ("arms", "skeleton/M_Skeleton.mat"),
        ("shoulder_01", "skeleton/M_Skeleton.mat"),
        ("shoulder_02", "skeleton/M_Skeleton.mat"),
        ("Helmet_01_02", "1/SKnight_01_armor.mat"),
        ("helmet_02", "2/SKnight_02_armor.mat"),
        ("armor_leg_01", "1/SKnight_01_armor.mat"),
        ("arm_armor_07", "7/SKnight_07_armor.mat"),
        ("gloves_04", "4/SKnight_04_Gloves.mat"),
        ("pants_02", "2/SKnight_02_Pants.mat"),
        ("shoes.002", "2/SKnight_02_Shoes.mat"),
    };

    [MenuItem("NAN2026/Skeleton Knight/4. 석궁병 컨트롤러 · Visual 프리팹 생성")]
    public static void Run()
    {
        try
        {
            AnimatorController controller = CreateController();

            // 프리팹 저장 전에 컨트롤러를 디스크로 확정한다 — 기사 셋업과 같은
            // Missing 참조 함정.
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            GameObject visual = CreateVisualPrefab(controller);

            AssetDatabase.SaveAssets();
            Selection.activeObject = visual;
            EditorGUIUtility.PingObject(visual);

            Debug.Log(
                "[SkeletonCrossbow] 셋업 완료.\n" +
                $"  컨트롤러:   {ControllerPath}\n" +
                $"  Visual:     {VisualPrefabPath}");
        }
        catch (Exception exception)
        {
            Debug.LogError($"[SkeletonCrossbow] 셋업 실패: {exception}");
            throw;
        }
    }

    // ---- AnimatorController ------------------------------------------------

    /// <summary>
    /// 내용만 갈아끼운다 — 에셋 파일과 GUID 는 유지한다. 파라미터 계약은 기사
    /// 컨트롤러와 동일(<see cref="EnemyAnimator"/> 가 하나의 계약을 공유).
    /// </summary>
    static AnimatorController CreateController()
    {
        EnsureFolder(ControllerPath[..ControllerPath.LastIndexOf('/')]);

        AnimatorController controller =
            AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);

        if (controller == null)
        {
            controller =
                AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
        }
        else
        {
            foreach (UnityEngine.Object sub in
                     AssetDatabase.LoadAllAssetsAtPath(ControllerPath))
            {
                if (sub != controller && sub != null)
                    UnityEngine.Object.DestroyImmediate(sub, allowDestroyingAssets: true);
            }

            controller.parameters = Array.Empty<AnimatorControllerParameter>();
            controller.layers = Array.Empty<AnimatorControllerLayer>();
            controller.AddLayer("Base Layer");
        }

        controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
        controller.AddParameter(
            "AttackSpeed", AnimatorControllerParameterType.Float);
        controller.AddParameter("Attack", AnimatorControllerParameterType.Trigger);
        controller.AddParameter("Dead", AnimatorControllerParameterType.Bool);
        controller.AddParameter(
            "DeathVariant", AnimatorControllerParameterType.Int);

        AnimatorStateMachine machine = controller.layers[0].stateMachine;

        AnimatorState locomotion = CreateLocomotionState(controller, machine);
        machine.defaultState = locomotion;

        CreateAttackState(machine, locomotion);
        CreateDeathStates(machine);

        EditorUtility.SetDirty(controller);
        return controller;
    }

    static AnimatorState CreateLocomotionState(
        AnimatorController controller, AnimatorStateMachine machine)
    {
        AnimationClip idle = FindRequiredClip("Skeleton@Idle01");
        AnimationClip walk = FindRequiredClip("Skeleton@Walk01 - Forward");

        float walkSpeed = Mathf.Abs(walk.apparentSpeed);
        if (walkSpeed < 0.05f)
            walkSpeed = 1.3f;

        AnimatorState state = machine.AddState("Locomotion");
        BlendTree tree = new()
        {
            name = "Locomotion",
            blendType = BlendTreeType.Simple1D,
            blendParameter = "Speed",
            useAutomaticThresholds = false,
        };
        AssetDatabase.AddObjectToAsset(tree, controller);

        tree.children = new[]
        {
            new ChildMotion { motion = idle, threshold = 0f, timeScale = 1f },
            new ChildMotion
            {
                motion = walk, threshold = walkSpeed, timeScale = 1f,
            },
            new ChildMotion
            {
                motion = walk,
                threshold = walkSpeed * MaxWalkPlaybackRate,
                timeScale = MaxWalkPlaybackRate,
            },
        };

        state.motion = tree;
        return state;
    }

    /// <summary>
    /// 발사 클립은 Human Soldier 팩의 Rifle 발사(0.8초)다 — Humanoid 리타게팅이라
    /// 스켈레톤에 그대로 얹힌다. <see cref="EnemyAnimator"/> 는 클립 이름의 "Shoot" 로
    /// 이것을 공격 클립으로 인식한다.
    /// </summary>
    static void CreateAttackState(
        AnimatorStateMachine machine, AnimatorState locomotion)
    {
        AnimatorState attack = machine.AddState("Attack");
        attack.motion = FindRequiredClip("HumanM@Rifle_Aim01_Shoot01");
        attack.speedParameterActive = true;
        attack.speedParameter = "AttackSpeed";

        AnimatorStateTransition enter = locomotion.AddTransition(attack);
        enter.hasExitTime = false;
        enter.duration = 0.08f;
        enter.AddCondition(AnimatorConditionMode.If, 0f, "Attack");

        AnimatorStateTransition exit = attack.AddTransition(locomotion);
        exit.hasExitTime = true;
        exit.exitTime = 0.85f;
        exit.duration = 0.12f;
    }

    static void CreateDeathStates(AnimatorStateMachine machine)
    {
        string[] variants = { "_A", "_B", "_C" };

        for (int index = 0; index < variants.Length; index++)
        {
            AnimationClip clip =
                FindRequiredClip($"Skeleton@Death01{variants[index]}");

            AnimatorState state = machine.AddState($"Death{variants[index]}");
            state.motion = clip;

            AnimatorStateTransition transition =
                machine.AddAnyStateTransition(state);
            transition.hasExitTime = false;
            transition.duration = 0.05f;
            transition.canTransitionToSelf = false;
            transition.AddCondition(AnimatorConditionMode.If, 0f, "Dead");
            transition.AddCondition(
                AnimatorConditionMode.Equals, index, "DeathVariant");
        }
    }

    static AnimationClip FindRequiredClip(string clipName)
    {
        List<string> available = new();

        foreach (string guid in AssetDatabase.FindAssets(
                     "t:AnimationClip",
                     new[] { Root.TrimEnd('/'), HumanAnimationsRoot }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            foreach (UnityEngine.Object asset in
                     AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (asset is not AnimationClip clip ||
                    clip.name.StartsWith("__preview__", StringComparison.Ordinal))
                {
                    continue;
                }

                if (string.Equals(clip.name, clipName, StringComparison.Ordinal))
                    return clip;

                available.Add(clip.name);
            }
        }

        throw new InvalidOperationException(
            $"클립 '{clipName}' 을 찾지 못했습니다. 존재하는 클립: " +
            string.Join(", ", available.Distinct().OrderBy(n => n)));
    }

    // ---- Visual 프리팹 -----------------------------------------------------

    static GameObject CreateVisualPrefab(AnimatorController controller)
    {
        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (model == null)
            throw new InvalidOperationException($"{ModelPath} 를 찾지 못했습니다.");

        Scene previewScene = EditorSceneManager.NewPreviewScene();
        try
        {
            GameObject instance =
                (GameObject)PrefabUtility.InstantiatePrefab(model, previewScene);
            instance.name = VisualName;
            instance.transform.SetPositionAndRotation(
                Vector3.zero, Quaternion.identity);
            instance.transform.localScale = Vector3.one;

            PrefabUtility.UnpackPrefabInstance(
                instance,
                PrefabUnpackMode.Completely,
                InteractionMode.AutomatedAction);

            StripToRecipe(instance);
            ConfigureAnimator(instance, controller);
            AttachCrossbow(instance, previewScene);
            ValidateFiniteSkinnedMeshBounds(instance);

            EnsureFolder(VisualPrefabPath[..VisualPrefabPath.LastIndexOf('/')]);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(
                instance, VisualPrefabPath, out bool success);
            if (!success || prefab == null)
                throw new InvalidOperationException(
                    $"{VisualPrefabPath} 저장에 실패했습니다.");

            return prefab;
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(previewScene);
        }
    }

    static void StripToRecipe(GameObject instance)
    {
        Dictionary<string, Material> recipe = new(StringComparer.Ordinal);
        foreach ((string part, string materialPath) in Parts)
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(
                PackMaterialRoot + materialPath);
            if (material == null)
            {
                throw new InvalidOperationException(
                    $"{PackMaterialRoot + materialPath} 를 찾지 못했습니다.");
            }

            recipe.Add(part, material);
        }

        List<string> found = new();
        foreach (SkinnedMeshRenderer renderer in
                 instance.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                     .ToArray())
        {
            string partName = renderer.gameObject.name;
            if (recipe.TryGetValue(partName, out Material material))
            {
                renderer.sharedMaterials = new[] { material };
                renderer.enabled = true;
                found.Add(partName);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(renderer.gameObject);
            }
        }

        if (found.Count != Parts.Length)
        {
            IEnumerable<string> missing = recipe.Keys
                .Except(found, StringComparer.Ordinal);
            throw new InvalidOperationException(
                $"파츠를 {found.Count}/{Parts.Length} 개만 찾았습니다. " +
                $"없는 것: {string.Join(", ", missing)}");
        }
    }

    static void ConfigureAnimator(
        GameObject instance, AnimatorController controller)
    {
        Animator animator = instance.GetComponent<Animator>();
        if (animator == null)
            animator = instance.AddComponent<Animator>();

        animator.runtimeAnimatorController = controller;
        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
        animator.updateMode = AnimatorUpdateMode.Normal;
    }

    /// <summary>
    /// 오른손 본 아래 소켓을 만들고 석궁 프리팹을 붙인다. 석궁 프리팹은 팩의
    /// 것을 그대로 인스턴스한다 — 머티리얼(M_Crossbow)이 이미 연결돼 있다.
    /// </summary>
    static void AttachCrossbow(GameObject instance, Scene previewScene)
    {
        Animator animator = instance.GetComponent<Animator>();
        Transform rightHand =
            animator.GetBoneTransform(HumanBodyBones.RightHand);
        if (rightHand == null)
        {
            throw new InvalidOperationException(
                "오른손 본을 찾지 못했습니다. Humanoid 아바타 매핑을 확인하세요.");
        }

        GameObject socketObject = new(WeaponSocketName);
        SceneManager.MoveGameObjectToScene(socketObject, previewScene);
        Transform socket = socketObject.transform;
        socket.SetParent(rightHand, false);
        socket.localPosition = WeaponSocketLocalPosition;
        socket.localRotation = WeaponSocketLocalRotation;
        socket.localScale = Vector3.one;

        GameObject crossbowPrefab =
            AssetDatabase.LoadAssetAtPath<GameObject>(CrossbowPrefabPath);
        if (crossbowPrefab == null)
            throw new InvalidOperationException(
                $"{CrossbowPrefabPath} 를 찾지 못했습니다.");

        GameObject crossbow =
            (GameObject)PrefabUtility.InstantiatePrefab(crossbowPrefab, socket);
        PrefabUtility.UnpackPrefabInstance(
            crossbow,
            PrefabUnpackMode.Completely,
            InteractionMode.AutomatedAction);

        crossbow.name = WeaponName;
        crossbow.transform.localPosition = Vector3.zero;
        crossbow.transform.localRotation = Quaternion.identity;
        crossbow.transform.localScale = Vector3.one;

        if (crossbow.GetComponentsInChildren<Renderer>(true).Length == 0)
            throw new InvalidOperationException("석궁에 Renderer 가 없습니다.");
    }

    static void ValidateFiniteSkinnedMeshBounds(GameObject visual)
    {
        foreach (SkinnedMeshRenderer renderer in
                 visual.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            Bounds bounds = renderer.localBounds;
            if (IsFinite(bounds.center) && IsFinite(bounds.extents))
                continue;

            throw new InvalidOperationException(
                $"{renderer.gameObject.name} 의 bounds 가 유한하지 않습니다.");
        }
    }

    static bool IsFinite(Vector3 value) =>
        !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
        !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
        !float.IsNaN(value.z) && !float.IsInfinity(value.z);

    static void EnsureFolder(string folderPath)
    {
        if (AssetDatabase.IsValidFolder(folderPath))
            return;

        string[] parts = folderPath.Split('/');
        string current = parts[0];

        for (int index = 1; index < parts.Length; index++)
        {
            string next = $"{current}/{parts[index]}";
            if (!AssetDatabase.IsValidFolder(next))
                AssetDatabase.CreateFolder(current, parts[index]);
            current = next;
        }
    }
}
