using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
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

            SkeletonEnemyControllerBuilder builder = new()
            {
                ControllerPath = ControllerPath,
                LogTag = "SkeletonKnight",
                AttackClipName = "Skeleton@Attack01",
            };
            builder.Build();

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

            GameObject visual = CreateVisualPrefab(bone, armor, sword, builder);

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

    // ---- Visual 프리팹 -----------------------------------------------------

    static GameObject CreateVisualPrefab(
        Material bone,
        Material armor,
        Material sword,
        SkeletonEnemyControllerBuilder builder)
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
            builder.ConfigureVisual(instance);
            AttachWeapon(instance, sword, previewScene);
            SkeletonEnemySetupShared.ValidateFiniteSkinnedMeshBounds(instance);

            SkeletonEnemySetupShared.EnsureParentFolder(VisualPrefabPath);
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
}
