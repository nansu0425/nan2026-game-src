using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// <c>SevarogBossVisual.prefab</c> 에 <see cref="SpringBoneCloth"/> 를 구성한다.
///
/// <para><b>왜 도구인가.</b> 체인 루트가 18개, 본이 62개다. 인스펙터에서 끌어다 놓으면
/// 한 번은 되지만 다시 맞출 수 없고, 세 명이 각자 맞추면 값이 갈린다. 이름 규칙에서
/// 매번 같은 구성을 만들어 내는 편이 싸다(ASSET_PIPELINE §2-2 와 같은 이유).</para>
///
/// <para><b>이름은 선택 기준이 아니라 확인 대상이다.</b> 아래 목록으로 후보를 고른 뒤
/// <see cref="ValidateChain"/> 가 "그 체인 아래에 다른 신체 본이 없는가"를 실제 계층에서
/// 검사한다. 몸통 본이 섞여 들어오면 그 아래 팔·다리가 통째로 흔들리므로 그때는
/// 구성하지 않고 멈춘다.</para>
///
/// <para>충돌 구의 위치는 좌표를 적어 두지 않고 <b>본 사이를 보간해서</b> 구한다 — UE
/// 스켈레톤의 본 축 방향을 가정하지 않기 위해서다.</para>
/// </summary>
public static class SevarogClothSpringSetup
{
    const string PrefabPath =
        "Assets/Characters/Sevarog/Prefabs/Default/SevarogBossVisual.prefab";

    const string MenuPath = "Tools/NAN2026/Sevarog/Setup Cloth Springs";

    /// <summary>스킨 웨이트·클립 점유·위상 세 신호가 모두 가리킨 62본의 체인 루트다.</summary>
    struct GroupSpec
    {
        public string Name;
        public string[] Roots;
        public float Stiffness;
        public float Drag;
        public float Gravity;
        public float MaxAngle;
        public float Radius;
        public bool CollideWithBody;
    }

    /// <summary>
    /// 그룹을 나눈 근거는 <b>체인 길이와 무엇에 매달렸는가</b>다. 허리에 달린 긴 천과
    /// 머리에 달린 뿔은 같은 값으로 흔들리면 안 된다.
    ///
    /// <para><b>Stiffness 를 눈대중으로 고르지 않는다.</b> 이 스프링은 월드 공간에서
    /// 돌기 때문에 <b>등속으로 달리기만 해도 천이 일정하게 뒤로 끌린다</b>. 그 정상상태
    /// 처짐은 <c>v · dt · drag / stiffness</c> 로 정해진다(v = 이동 속도,
    /// dt = 1/60). 처음에 0.03 을 넣었더니 v=4 에서 처짐이 0.40m — 본 길이만 한 값이라
    /// 걷기만 해도 제한각에 붙박여 천이 수평으로 뻗었다.</para>
    ///
    /// <para>그래서 <b>본 길이의 1/6 쯤 처지는</b> 값을 역산해 넣는다. 기준 속도는
    /// <c>EnemyDefinition.moveSpeed</c> 의 3.5 m/s 다. 아래 각 그룹 주석의 숫자가 그
    /// 계산이고, 캐릭터가 더 빨라지면 같은 식으로 다시 뽑으면 된다.</para>
    ///
    /// <para><b>Drag 는 0.45 안팎으로 크게 잡는다.</b> 천은 몇 번씩 튕기지 않는다 —
    /// 0.16 으로 두었더니 고무 같다는 판정을 받았다. Drag 를 올리면 위 식에 따라 등속
    /// 처짐이 함께 커지므로 Stiffness 도 같이 올려 균형을 맞춘 값들이다.</para>
    ///
    /// <para><b>충돌은 hip flap 에만 켠다.</b> 이유는
    /// <see cref="SpringBoneCloth.ChainGroup.collideWithBody"/> 주석 참조.</para>
    /// </summary>
    static readonly GroupSpec[] Groups =
    {
        new()
        {
            // 앞뒤 tabard. 0.93~1.64m 로 가장 길고 쿼터뷰에서 제일 잘 보인다.
            // 본 길이 ~0.41m, 목표 처짐 0.075m -> k = 3.5 * (1/60) * 0.45 / 0.075 = 0.35
            Name = "Tabard",
            Roots = new[]
            {
                "pelvis_cloth_fr_01", "pelvis_cloth_bk_01",
                "spine_cloth_fr_l_01", "spine_cloth_fr_r_01",
                "spine_cloth_bk_l_01", "spine_cloth_bk_r_01",
            },
            Stiffness = 0.350f, Drag = 0.45f, Gravity = 9.81f,
            MaxAngle = 22f, Radius = 0.06f, CollideWithBody = false,
        },
        new()
        {
            // 골반 옆 판. 다리 바깥에 있어 관통이 실제로 보이므로 유일하게 충돌을 켠다.
            // 본 길이 ~0.30m, 목표 처짐 0.065m -> k = 3.5 * (1/60) * 0.45 / 0.065 = 0.40
            Name = "Hip flaps",
            Roots = new[]
            {
                "hip_cloth_fr_l_01", "hip_cloth_fr_r_01",
                "hip_cloth_bk_l_01", "hip_cloth_bk_r_01",
            },
            Stiffness = 0.400f, Drag = 0.45f, Gravity = 9.81f,
            MaxAngle = 18f, Radius = 0.05f, CollideWithBody = true,
        },
        new()
        {
            // 팔에 매달린 천. 공격 모션에서 팔이 제일 빠르게 움직이므로 감쇠를 더 높인다.
            // 본 길이 ~0.35m, 목표 처짐 0.065m -> k = 3.5 * (1/60) * 0.50 / 0.065 = 0.45
            Name = "Arm drapes",
            Roots = new[]
            {
                "upperarm_cloth_l_01", "upperarm_cloth_r_01",
                "lowerarm_cloth_fr_l_01", "lowerarm_cloth_fr_r_01",
            },
            Stiffness = 0.450f, Drag = 0.50f, Gravity = 9.81f,
            MaxAngle = 18f, Radius = 0.05f, CollideWithBody = false,
        },
        new()
        {
            // 후드 뒤에 늘어진 가는 끈(head_cloth_*). 렌더로 확인한 결과 뿔이 아니라
            // 얇은 끈이라 크게 흔들리는 게 맞다 -- 제한각을 좁힐 대상이 아니다.
            // 처음에 Drag 를 0.20 으로 낮췄더니 감쇠가 모자라 계속 울렸다(실측 15~53도).
            // 본 길이 ~0.18m, 목표 처짐 0.058m -> k = 3.5 * (1/60) * 0.50 / 0.058 = 0.50,
            // 그 처짐이 18.9도 이므로 제한각은 그보다 넉넉한 25도.
            Name = "Hood",
            Roots = new[] { "hood_cloth_l", "hood_cloth_r" },
            Stiffness = 0.500f, Drag = 0.50f, Gravity = 9.81f,
            MaxAngle = 25f, Radius = 0.04f, CollideWithBody = false,
        },
        new()
        {
            // 어깨 옆 짧은 조각(0.28m). 본이 0.14m 로 제일 짧아 같은 처짐도 큰 각도가
            // 되므로 Stiffness 를 최대로 둔다
            // -> 처짐 3.5 * (1/60) * 0.50 / 0.90 = 0.032m ~= 13.4도, 제한각 16도
            Name = "Shoulder tabs",
            Roots = new[] { "spine_cloth_l_01", "spine_cloth_r_01" },
            Stiffness = 0.900f, Drag = 0.50f, Gravity = 9.81f,
            MaxAngle = 16f, Radius = 0.04f, CollideWithBody = false,
        },
    };

    /// <summary>
    /// 천이 파고들면 안 되는 몸. <c>from</c> 과 <c>to</c> 사이를 <c>t</c> 로 보간한 지점에
    /// 반지름 <c>r</c> 인 구를 둔다. <c>to</c> 가 비면 <c>from</c> 자리에 그대로 둔다.
    /// </summary>
    struct SphereSpec
    {
        public string From;
        public string To;
        public float T;
        public float Radius;
    }

    static readonly SphereSpec[] Spheres =
    {
        // 이제 hip flap 만 충돌하므로 다리만 남기고, 반지름도 "눈에 보이는 관통만
        // 잡는" 크기로 줄인다. 크게 잡으면 가만히 서 있어도 천을 계속 밀어낸다.
        new() { From = "thigh_l", To = "calf_l", T = 0.45f, Radius = 0.15f },
        new() { From = "thigh_r", To = "calf_r", T = 0.45f, Radius = 0.15f },
        new() { From = "calf_l", To = "foot_l", T = 0.40f, Radius = 0.11f },
        new() { From = "calf_r", To = "foot_r", T = 0.40f, Radius = 0.11f },
    };

    [MenuItem(MenuPath)]
    public static void Setup()
    {
        GameObject contents = PrefabUtility.LoadPrefabContents(PrefabPath);
        if (contents == null)
        {
            Debug.LogError($"[SevarogClothSpringSetup] 프리팹을 열 수 없다: {PrefabPath}");
            return;
        }

        try
        {
            StringBuilder report = new();
            if (!Configure(contents, report))
            {
                Debug.LogError(
                    $"[SevarogClothSpringSetup] 구성하지 않았다.\n{report}");
                return;
            }

            PrefabUtility.SaveAsPrefabAsset(contents, PrefabPath);
            Debug.Log($"[SevarogClothSpringSetup] 완료.\n{report}");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    static bool Configure(GameObject root, StringBuilder report)
    {
        Dictionary<string, Transform> bones = CollectBones(root);

        SpringBoneCloth cloth = root.GetComponent<SpringBoneCloth>();
        if (cloth == null)
            cloth = root.AddComponent<SpringBoneCloth>();

        SerializedObject serialized = new(cloth);
        SerializedProperty groupsProperty = serialized.FindProperty("groups");
        groupsProperty.arraySize = Groups.Length;

        int totalBones = 0;
        bool valid = true;

        for (int i = 0; i < Groups.Length; i++)
        {
            GroupSpec spec = Groups[i];
            SerializedProperty group = groupsProperty.GetArrayElementAtIndex(i);
            group.FindPropertyRelative("name").stringValue = spec.Name;
            group.FindPropertyRelative("stiffness").floatValue = spec.Stiffness;
            group.FindPropertyRelative("drag").floatValue = spec.Drag;
            group.FindPropertyRelative("gravity").floatValue = spec.Gravity;
            group.FindPropertyRelative("maxAngle").floatValue = spec.MaxAngle;
            group.FindPropertyRelative("radius").floatValue = spec.Radius;
            group.FindPropertyRelative("collideWithBody").boolValue = spec.CollideWithBody;

            SerializedProperty roots = group.FindPropertyRelative("roots");
            roots.arraySize = spec.Roots.Length;

            int groupBones = 0;
            for (int r = 0; r < spec.Roots.Length; r++)
            {
                string name = spec.Roots[r];
                if (!bones.TryGetValue(name, out Transform bone))
                {
                    report.AppendLine($"  [없음] {name}");
                    valid = false;
                    roots.GetArrayElementAtIndex(r).objectReferenceValue = null;
                    continue;
                }

                if (!ValidateChain(bone, report))
                    valid = false;

                roots.GetArrayElementAtIndex(r).objectReferenceValue = bone;
                groupBones += CountSubtree(bone);
            }

            totalBones += groupBones;
            report.AppendLine(
                $"  {spec.Name,-14} roots={spec.Roots.Length} bones={groupBones}");
        }

        SerializedProperty spheresProperty = serialized.FindProperty("bodySpheres");
        spheresProperty.arraySize = Spheres.Length;
        for (int i = 0; i < Spheres.Length; i++)
        {
            SphereSpec spec = Spheres[i];
            SerializedProperty sphere = spheresProperty.GetArrayElementAtIndex(i);

            if (!bones.TryGetValue(spec.From, out Transform from))
            {
                report.AppendLine($"  [없음] 충돌 구 기준 본 {spec.From}");
                valid = false;
                continue;
            }

            // 로컬 오프셋을 숫자로 적지 않는다 — 본의 축 방향을 가정하지 않기 위해
            // 실제 두 본의 월드 좌표에서 역산한다.
            Vector3 worldCenter = from.position;
            if (!string.IsNullOrEmpty(spec.To))
            {
                if (!bones.TryGetValue(spec.To, out Transform to))
                {
                    report.AppendLine($"  [없음] 충돌 구 끝 본 {spec.To}");
                    valid = false;
                    continue;
                }

                worldCenter = Vector3.Lerp(from.position, to.position, spec.T);
            }

            sphere.FindPropertyRelative("bone").objectReferenceValue = from;
            sphere.FindPropertyRelative("localOffset").vector3Value =
                from.InverseTransformPoint(worldCenter);
            sphere.FindPropertyRelative("radius").floatValue = spec.Radius;
        }

        serialized.ApplyModifiedPropertiesWithoutUndo();
        report.AppendLine($"  합계 {totalBones} 본 / 충돌 구 {Spheres.Length} 개");

        return valid;
    }

    /// <summary>
    /// 체인 아래에 <b>천이 아닌 본이 섞여 있지 않은지</b> 확인한다. 섞여 있다면 그 본에
    /// 달린 신체 부위가 통째로 흔들린다는 뜻이라 스프링을 걸면 안 된다.
    /// </summary>
    static bool ValidateChain(Transform bone, StringBuilder report)
    {
        string name = bone.name.ToLowerInvariant();
        if (!name.Contains("cloth") && !name.Contains("hood"))
        {
            report.AppendLine(
                $"  [경고] 체인에 천이 아닌 본이 들어 있다: {GetPath(bone)}");
            return false;
        }

        bool valid = true;
        for (int i = 0; i < bone.childCount; i++)
        {
            if (!ValidateChain(bone.GetChild(i), report))
                valid = false;
        }

        return valid;
    }

    static int CountSubtree(Transform bone)
    {
        int count = 1;
        for (int i = 0; i < bone.childCount; i++)
            count += CountSubtree(bone.GetChild(i));

        return count;
    }

    static Dictionary<string, Transform> CollectBones(GameObject root)
    {
        Dictionary<string, Transform> bones = new();
        foreach (Transform bone in root.GetComponentsInChildren<Transform>(true))
            bones[bone.name] = bone;

        return bones;
    }

    static string GetPath(Transform bone)
    {
        string path = bone.name;
        Transform current = bone.parent;
        while (current != null)
        {
            path = $"{current.name}/{path}";
            current = current.parent;
        }

        return path;
    }
}
