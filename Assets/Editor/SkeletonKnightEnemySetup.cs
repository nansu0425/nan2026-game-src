using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 스켈레톤 기사 적의 <b>머티리얼 · AnimatorController · Visual 프리팹</b>을 만든다.
/// 손으로 만들지 않는 이유는 이 저장소의 이력이다 — <see cref="MannyAnimationSetup"/> 이
/// 이미 멱등 생성 패턴(규칙 18)을 확립해 뒀고, 블렌드 임계값이나 공격 속도 배율처럼
/// <b>클립에서 뽑아 넣어야 하는 값</b>은 손 작업이 오히려 틀리기 쉽다.
///
/// <para><b>규칙 18② 준수</b> — 자동 실행하지 않고 <b>메뉴로만</b> 돈다. 쓰는 곳은
/// <c>Assets/Characters/SkeletonKnight/</c> 와 <c>Assets/Prefabs/</c>(둘 다 트랙 B 소유)
/// 뿐이고 <b>씬은 건드리지 않는다.</b></para>
///
/// <para><b>팩 프리팹을 쓰지 않고 FBX 에서 새로 만드는 이유</b> — 팩의
/// <c>SK_Skeleton_Knight_Modular (N)</c> 프리팹들은 파츠 64개를 전부 담고
/// <c>m_Enabled</c> 로 켜고 끈다. 그런데 <b>비활성 렌더러도 머티리얼 참조는 그대로
/// 유지하므로</b>, 그 프리팹을 씬에 놓는 순간 쓰지도 않는 갑옷 세트 6벌의 텍스처가
/// 빌드에 전부 들어온다. 그래서 <b>쓰는 파츠만 남기고 나머지는 삭제</b>한다.</para>
/// </summary>
public static class SkeletonKnightEnemySetup
{
    const string Root = "Assets/Characters/SkeletonKnight/";
    const string ModelPath = Root + "Models/Default/SK_Skeleton_Knight_Modular.fbx";
    const string WeaponModelPath = Root + "Models/Default/SK_weapon_01.fbx";
    /// <summary>
    /// <b>팩의 원본 머티리얼을 그대로 쓴다.</b> URP/Lit 으로 옮겨 봤지만 색이 눈에
    /// 띄게 나빠졌다 — 원본의 녹색은 Shader Graph 가 곡률·오염 마스크로 여러 톤을
    /// 섞어 만든 것이라 단색 틴트로는 재현되지 않는다.
    ///
    /// <para><b>ASSET_PIPELINE.md §4-3 의 "저장소에 커스텀 셰이더 0개" 가 깨진다.</b>
    /// 근거는 품질이다. 그래프가 끌고 오는 텍스처가 24장이라 §9 의 다운로드 예산에도
    /// 부담이 되지만, <b>줄이는 것은 D6 WebGL 실측에서 실제 수치를 보고 판단한다</b> —
    /// 오늘 미리 줄이려다 소스 텍스처를 망가뜨린 전례가 있다.</para>
    /// </summary>
    const string PackMaterialRoot = "Assets/Skeleton_Knight_Modular/materials/";
    const string PackBoneMaterialPath = PackMaterialRoot + "skeleton/M_Skeleton.mat";
    const string PackArmorMaterialPath = PackMaterialRoot + "7/SKnight_07_armor.mat";
    const string PackSwordMaterialPath = PackMaterialRoot + "weapon/M_Weapon.mat";

    const string ControllerPath =
        Root + "Controllers/Default/Enemy_SkeletonKnight.controller";
    const string VisualPrefabPath =
        Root + "Prefabs/Default/SkeletonKnightEnemyVisual.prefab";

    const string VisualName = "SkeletonKnightEnemyVisual";
    const string WeaponSocketName = "RightHandWeaponSocket";
    const string WeaponName = "SkeletonKnightSword";

    /// <summary>
    /// 칼자루가 손아귀에 오도록 <c>hand.r</c> 기준으로 눈으로 맞춘 값 (2026-07-28).
    /// 보정이 소켓에 모여 있어야 무기를 바꿔도 소켓만 재사용한다 —
    /// <see cref="DarkKnightPlayerSetup"/> 의 SwordSocket 상수와 같은 방식.
    /// </summary>
    static readonly Vector3 WeaponSocketLocalPosition =
        new(0f, 0.0855f, -0.0365f);

    static readonly Quaternion WeaponSocketLocalRotation =
        Quaternion.Euler(80.971f, 0f, 270f);

    /// <summary>
    /// 걷기 클립의 최대 재생 배율. <c>EnemyDefinition.moveSpeed</c> 3.5 를 유지하기로
    /// 했으므로(2026-07-27 팀 결정) 필요한 배율은 2.3~2.9 지만, 그대로 두면 만화처럼
    /// 종종거린다. 1.8 에서 자르고 <b>나머지 차이는 발 미끄럼으로 수용</b>한다 —
    /// 쿼터뷰 카메라 거리에서는 생각보다 덜 보인다.
    /// </summary>
    const float MaxWalkPlaybackRate = 1.8f;

    /// <summary>
    /// 이 프리셋이 켜는 파츠. 팩 프리팹 <c>(2)</c>(갑옷 7세트)를 <b>레시피로만</b> 읽어
    /// 뽑은 목록이다. 나머지 52개는 삭제한다.
    ///
    /// <para><c>Tors0 07</c> 은 팩의 오타(o 가 아니라 숫자 0)이고 이름에 공백이 있다.
    /// 그대로 써야 한다.</para>
    /// </summary>
    static readonly string[] BoneParts =
    {
        "head", "spine", "arms", "hands.001",
    };

    static readonly string[] ArmorParts =
    {
        "helmet_07Close", "helmet_07_02", "Tors0 07", "Tors0 07_arms",
        "arm_armor_07", "gloves_07", "pants_07", "shoes_07",
    };

    [MenuItem("NAN2026/Skeleton Knight/3. 컨트롤러 · Visual 프리팹 생성")]
    public static void Run()
    {
        try
        {
            Material bone = LoadPackMaterial(PackBoneMaterialPath);
            Material armor = LoadPackMaterial(PackArmorMaterialPath);
            Material sword = LoadPackMaterial(PackSwordMaterialPath);

            AnimatorController controller = CreateController();

            // ★ 프리팹을 저장하기 전에 위 에셋들을 디스크로 확정한다.
            //
            // 한 실행 안에서 머티리얼·컨트롤러를 만들고 곧바로 그것들을 참조하는
            // 프리팹을 저장하면, 참조가 AssetDatabase 에 등록되기 전의 상태로 굳어
            // <b>프리팹 인스펙터에 Missing 으로 뜬다</b>(파일은 디스크에 멀쩡히
            // 있는데도). 프리팹 프리뷰 썸네일은 저장 시점의 메모리 객체로 구워지므로
            // 정상으로 보여서 더 헷갈린다. 에디터를 재시작하면 풀리지만, 애초에
            // 여기서 한 번 확정하면 생기지 않는다.
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            GameObject visual = CreateVisualPrefab(bone, armor, sword, controller);

            AssetDatabase.SaveAssets();
            Selection.activeObject = visual;
            EditorGUIUtility.PingObject(visual);

            Debug.Log(
                "[SkeletonKnight] 셋업 완료.\n" +
                $"  머티리얼:   팩 원본 사용 ({PackMaterialRoot})\n" +
                $"  컨트롤러:   {ControllerPath}\n" +
                $"  Visual:     {VisualPrefabPath}");
        }
        catch (Exception exception)
        {
            Debug.LogError($"[SkeletonKnight] 셋업 실패: {exception}");
            throw;
        }
    }

    static Material LoadPackMaterial(string path)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            throw new InvalidOperationException(
                $"{path} 를 찾지 못했습니다. Skeleton_Knight_Modular 팩이 " +
                "임포트돼 있는지 확인하세요.");
        }

        return material;
    }

    // ---- AnimatorController ------------------------------------------------

    /// <summary>
    /// 컨트롤러의 <b>내용만 갈아끼운다 — 에셋 파일과 GUID 는 유지한다.</b>
    ///
    /// <para>처음에는 <c>DeleteAsset</c> 후 재생성했는데, 그러면 재실행마다 GUID 가
    /// 바뀐다. 디스크는 같은 실행에서 Visual 프리팹도 다시 저장하므로 일관되지만,
    /// <b>에디터 메모리에는 옛 GUID 를 문 참조가 남아</b> 실행 중인 인스턴스가
    /// 컨트롤러를 잃고 전원 T포즈가 된다(재시작 전까지). GUID 를 보존하면 이 문제
    /// 자체가 없다.</para>
    ///
    /// <para>고아 하위 에셋(옛 상태·블렌드트리)은 재구축 전에 직접 걷어낸다 —
    /// 안 걷어내면 재실행마다 파일 안에 쓰레기가 쌓인다.</para>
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
            // 하위 에셋(상태 머신·상태·전이·블렌드트리)을 전부 걷어내고 빈 껍데기로
            // 되돌린다. 컨트롤러 본체는 남으므로 GUID 가 유지된다.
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

        AnimatorState locomotion =
            CreateLocomotionState(controller, machine);
        machine.defaultState = locomotion;

        CreateAttackState(controller, machine, locomotion);
        CreateDeathStates(controller, machine);

        EditorUtility.SetDirty(controller);
        return controller;
    }

    /// <summary>
    /// Idle 과 Walk 를 <c>Speed</c>(m/s)로 섞는다. 같은 걷기 클립을 배율 1 과
    /// <see cref="MaxWalkPlaybackRate"/> 로 두 번 넣어 가감속이 부드럽게 이어지게
    /// 한다 — 한 클립을 통째로 빠르게 돌리는 것보다 낫다.
    /// </summary>
    static AnimatorState CreateLocomotionState(
        AnimatorController controller, AnimatorStateMachine machine)
    {
        AnimationClip idle = FindRequiredClip("Skeleton@Idle01");

        // ⚠ 팩의 걷기 클립 이름에는 공백과 하이픈이 있다. "Skeleton@Walk01" 로 찾으면
        // 조용히 null 이 되어 블렌드트리의 걷기 슬롯이 비고, 어느 속도에서도 Idle 만
        // 재생된다 — 실제로 그 증상으로 원인을 찾았다.
        AnimationClip walk = FindRequiredClip("Skeleton@Walk01 - Forward");

        float walkSpeed = Mathf.Abs(walk.apparentSpeed);
        if (walkSpeed < 0.05f)
        {
            // 제자리걸음 클립이면 apparentSpeed 를 못 믿는다. 사람 걷기 속도로 둔다.
            walkSpeed = 1.3f;
            Debug.LogWarning(
                "[SkeletonKnight] 걷기 클립의 apparentSpeed 를 읽지 못해 " +
                $"{walkSpeed} m/s 로 가정합니다. 블렌드 임계값을 확인하세요.");
        }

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
            new ChildMotion
            {
                motion = idle, threshold = 0f, timeScale = 1f,
            },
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

        Debug.Log(
            $"[SkeletonKnight] 걷기 원속도 {walkSpeed:0.000} m/s · " +
            $"블렌드 임계값 0 / {walkSpeed:0.00} / " +
            $"{walkSpeed * MaxWalkPlaybackRate:0.00} · " +
            $"moveSpeed 3.5 에서 미끄럼 " +
            $"{Mathf.Max(0f, 3.5f - walkSpeed * MaxWalkPlaybackRate):0.00} m/s");

        return state;
    }

    /// <summary>
    /// 공격 클립은 <c>attackInterval</c> 보다 길 수 있어 <c>AttackSpeed</c> 파라미터로
    /// 압축한다 — <b>데이터가 애니메이션을 지배</b>해야 밸런스를 고쳐도 따라온다.
    /// </summary>
    static void CreateAttackState(
        AnimatorController controller,
        AnimatorStateMachine machine,
        AnimatorState locomotion)
    {
        AnimatorState attack = machine.AddState("Attack");
        attack.motion = FindRequiredClip("Skeleton@Attack01");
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

        // 표적이 사거리를 벗어나 다시 걷기 시작하면 공격이 끝나기를 기다리지 않는다.
        AnimatorStateTransition interrupt = attack.AddTransition(locomotion);
        interrupt.hasExitTime = false;
        interrupt.duration = 0.15f;
        interrupt.AddCondition(AnimatorConditionMode.Greater, 0.2f, "Speed");
    }

    /// <summary>
    /// 죽음 3종. <c>Dead</c> 를 Trigger 가 아니라 <b>Bool</b> 로 둔 이유는 죽은 뒤
    /// 트리거가 다시 밟히지 않게 하기 위함이고, <c>DeathVariant</c> 는 <b>사망
    /// 순간</b>에 뽑는다 — 스폰 시에 뽑으면 풀에서 재사용되는 같은 인스턴스가 늘 같은
    /// 죽음을 보인다.
    /// </summary>
    static void CreateDeathStates(
        AnimatorController controller, AnimatorStateMachine machine)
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

    /// <summary>
    /// 이름이 정확히 일치하는 클립을 찾고, <b>없으면 던진다.</b> 조용히 null 을
    /// 돌려주면 블렌드트리 슬롯이 빈 채로 저장되고, 증상("걷기만 안 나온다")에서
    /// 원인(클립 이름 오타)까지 거리가 멀어진다. 못 찾을 때는 실제 존재하는 이름
    /// 목록을 함께 보여줘 오타를 바로 잡을 수 있게 한다.
    /// </summary>
    static AnimationClip FindRequiredClip(string clipName)
    {
        List<string> available = new();

        foreach (string guid in AssetDatabase.FindAssets(
                     "t:AnimationClip", new[] { Root.TrimEnd('/') }))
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

    static GameObject CreateVisualPrefab(
        Material bone,
        Material armor,
        Material sword,
        AnimatorController controller)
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

            // 프리팹 인스턴스인 채로는 자식을 지울 수 없다.
            PrefabUtility.UnpackPrefabInstance(
                instance,
                PrefabUnpackMode.Completely,
                InteractionMode.AutomatedAction);

            StripUnusedParts(instance, bone, armor);
            ConfigureAnimator(instance, controller);
            AttachWeapon(instance, sword, previewScene);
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

    /// <summary>
    /// 쓰는 파츠만 남기고 나머지 렌더러를 <b>삭제</b>한다. 비활성화로는 부족하다 —
    /// <c>m_Enabled: 0</c> 인 렌더러도 머티리얼 참조를 들고 있어 빌드에 텍스처가
    /// 따라온다.
    /// </summary>
    static void StripUnusedParts(
        GameObject instance, Material bone, Material armor)
    {
        HashSet<string> boneSet = new(BoneParts, StringComparer.Ordinal);
        HashSet<string> armorSet = new(ArmorParts, StringComparer.Ordinal);
        List<string> found = new();

        foreach (SkinnedMeshRenderer renderer in
                 instance.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                     .ToArray())
        {
            string partName = renderer.gameObject.name;

            if (boneSet.Contains(partName))
            {
                renderer.sharedMaterials = new[] { bone };
                renderer.enabled = true;
                found.Add(partName);
            }
            else if (armorSet.Contains(partName))
            {
                renderer.sharedMaterials = new[] { armor };
                renderer.enabled = true;
                found.Add(partName);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(renderer.gameObject);
            }
        }

        int expected = BoneParts.Length + ArmorParts.Length;
        if (found.Count != expected)
        {
            IEnumerable<string> missing = boneSet.Concat(armorSet)
                .Except(found, StringComparer.Ordinal);
            throw new InvalidOperationException(
                $"파츠를 {found.Count}/{expected} 개만 찾았습니다. " +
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

        // NavMeshAgent 가 이동을 담당한다. 켜져 있으면 둘 다 transform 을 옮겨
        // 적이 목적지를 지나쳐 흘러가는데, 이 증상은 "AI 가 이상하다"로 오진하기 쉽다.
        animator.applyRootMotion = false;

        // 화면 밖 적은 본 트랜스폼을 갱신하지 않는다 — 동시 40마리(§6-5)에서 유효하다.
        animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
        animator.updateMode = AnimatorUpdateMode.Normal;
    }

    /// <summary>
    /// 오른손 본 아래 소켓을 만들고 무기를 붙인다. 본 이름(<c>hand.r</c>)을 직접
    /// 찾지 않고 <see cref="Animator.GetBoneTransform"/> 을 쓰는 이유는 이 모델이
    /// Humanoid 라 아바타에 매핑이 있기 때문이다 — 이름 하드코딩은 리깅 도구의
    /// 명명 규칙(Auto-Rig Pro 의 <c>.r</c>/<c>.l</c>)에 묶인다.
    ///
    /// <para><b>무기 프리팹 루트를 통째로 넣는다.</b> 무기는 본 하나짜리 스킨드
    /// 메시라 그 본을 지우면 렌더링이 깨진다.</para>
    /// </summary>
    static void AttachWeapon(
        GameObject instance, Material swordMaterial, Scene previewScene)
    {
        Animator animator = instance.GetComponent<Animator>();
        Transform rightHand =
            animator.GetBoneTransform(HumanBodyBones.RightHand);
        if (rightHand == null)
        {
            throw new InvalidOperationException(
                "오른손 본을 찾지 못했습니다. 모델의 Humanoid 아바타 매핑을 " +
                "확인하세요.");
        }

        GameObject socketObject = new(WeaponSocketName);
        SceneManager.MoveGameObjectToScene(socketObject, previewScene);
        Transform socket = socketObject.transform;
        socket.SetParent(rightHand, false);
        socket.localPosition = WeaponSocketLocalPosition;
        socket.localRotation = WeaponSocketLocalRotation;
        socket.localScale = Vector3.one;

        GameObject weaponModel =
            AssetDatabase.LoadAssetAtPath<GameObject>(WeaponModelPath);
        if (weaponModel == null)
            throw new InvalidOperationException(
                $"{WeaponModelPath} 를 찾지 못했습니다.");

        GameObject weapon =
            (GameObject)PrefabUtility.InstantiatePrefab(weaponModel, socket);
        PrefabUtility.UnpackPrefabInstance(
            weapon,
            PrefabUnpackMode.Completely,
            InteractionMode.AutomatedAction);

        weapon.name = WeaponName;
        weapon.transform.localPosition = Vector3.zero;
        weapon.transform.localRotation = Quaternion.identity;
        weapon.transform.localScale = Vector3.one;

        Renderer[] renderers = weapon.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            throw new InvalidOperationException("무기에 Renderer 가 없습니다.");

        foreach (Renderer renderer in renderers)
            renderer.sharedMaterials = new[] { swordMaterial };
    }

    /// <summary>
    /// 프리뷰 씬에서 프리팹을 저장할 때 스킨드 메시의 bounds 가 NaN 이 되는 사례가
    /// 이 저장소에 기록돼 있다(<see cref="DarkKnightPlayerSetup"/>). 저장 직전에
    /// 막는다 — NaN bounds 는 컬링을 망가뜨려 적이 통째로 안 보인다.
    /// </summary>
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
