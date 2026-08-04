using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 소서리스의 보라 망토를 <b>Blender cloth 시뮬 결과에서</b> 조립하고 Unity
/// <see cref="Cloth"/> 로 런타임 물리를 붙인다. 스커트를 대체한다.
///
/// <para><b>스커트와 같은 구조, 다른 판단.</b> 계약(JSON) · 스키닝 · 게이트는
/// <see cref="SorceressSkirtBuilder"/> 와 같다. 다른 것은 <b>어디에 힘을 쓰느냐</b>다.
/// 다크나이트 망토를 실측해 보니 <c>SKM_DKM_Cloak</c> 은 <b>520 정점</b>이고(우리 스커트는
/// 2,020), 같은 지오메트리에서 normal map 만 끄면 우리 스커트와 같은 매끈한 판이 된다 —
/// 즉 그 품질은 형태가 아니라 <b>맵</b>에 있었다. 그래서 런타임 메시는 일부러 성기게 두고
/// (1,178 정점) 주름은 고해상도 시뮬에서 구운 normal 로 옮겼다.</para>
///
/// <para><b>망토는 등에만 걸친다.</b> 호가 150°(등 중심 ±75°)라 정면에서 팔·몸통·다리가
/// 그대로 보인다. 처음에는 앞까지 감싸는 298° 였는데 그러면 팔이 천 속에 들어가고
/// (측정: 팔 정점의 59.2%가 가려짐) 공격 애니메이션마다 천을 밀어낸다. 다크나이트 망토가
/// 폭 0.36 m 로 등만 덮는 것과 같은 이유다.</para>
///
/// <para><b>부품이 셋이다.</b> 천(Cloth) · 어깨 띠(요크, 정적) · 클래스프와 체인(정적).
/// 천만 시뮬하고 나머지는 <c>mixamorig:Spine2</c> 에 강체로 붙는다 — 요크가 없으면 천의
/// 고정 줄이 <b>맨 어깨에서 그냥 끝나</b> 무엇이 무엇을 붙잡는지 보이지 않는다.</para>
/// </summary>
public static class SorceressCloakBuilder
{
    const string ModelPath =
        "Assets/Characters/Sorceress/Models/Default/SKM_Sorceress.fbx";
    const string PrefabPath =
        "Assets/Characters/Sorceress/Prefabs/Default/SorceressVisual.prefab";

    const string SimCloakPath =
        "Assets/Characters/Sorceress/Models/Default/SM_Sorceress_Cloak_Sim_low.json";
    const string SimYokePath =
        "Assets/Characters/Sorceress/Models/Default/SM_Sorceress_Cloak_Sim_yoke.json";
    const string SimGoldPath =
        "Assets/Characters/Sorceress/Models/Default/SM_Sorceress_Cloak_Sim_gold.json";

    const string MeshCloakPath =
        "Assets/Characters/Sorceress/Models/Default/SM_Sorceress_Cloak.asset";
    const string MeshYokePath =
        "Assets/Characters/Sorceress/Models/Default/SM_Sorceress_Cloak_Yoke.asset";
    const string MeshGoldPath =
        "Assets/Characters/Sorceress/Models/Default/SM_Sorceress_Cloak_Gold.asset";

    const string MatCloakPath =
        "Assets/Characters/Sorceress/Materials/Default/M_Sorceress_Cloak.mat";
    const string MatYokePath =
        "Assets/Characters/Sorceress/Materials/Default/M_Sorceress_Cloak_Yoke.mat";
    const string MatGoldPath =
        "Assets/Characters/Sorceress/Materials/Default/M_Sorceress_Cloak_Gold.mat";

    const string TexBase =
        "Assets/Characters/Sorceress/Textures/Default/T_Sorceress_Cloak_D.png";
    const string TexNormal =
        "Assets/Characters/Sorceress/Textures/Default/T_Sorceress_Cloak_BN.png";
    const string TexMask =
        "Assets/Characters/Sorceress/Textures/Default/T_Sorceress_Cloak_MS.png";
    const string TexDetail =
        "Assets/Characters/Sorceress/Textures/Default/T_Sorceress_Cloak_Detail_BN.png";

    const string SkirtObjectName = "Skirt";

    const string Spine2Bone = "mixamorig:Spine2";
    const string SpineBone = "mixamorig:Spine";
    const string NeckBone = "mixamorig:Neck";
    const string HipsBone = "mixamorig:Hips";
    const string LeftArmBone = "mixamorig:LeftArm";
    const string RightArmBone = "mixamorig:RightArm";
    const string LeftForeArmBone = "mixamorig:LeftForeArm";
    const string RightForeArmBone = "mixamorig:RightForeArm";
    const string LeftUpLegBone = "mixamorig:LeftUpLeg";
    const string RightUpLegBone = "mixamorig:RightUpLeg";
    const string LeftLegBone = "mixamorig:LeftLeg";
    const string RightLegBone = "mixamorig:RightLeg";
    const string LeftFootBone = "mixamorig:LeftFoot";
    const string RightFootBone = "mixamorig:RightFoot";

    /// <summary>시뮬이 잰 목 높이·축과 지금 씬의 몸이 이만큼 이상 어긋나면 데이터가 낡았다.</summary>
    const float SimGateTolerance = 0.003f;

    // ── Cloth ──────────────────────────────────────────────────────────────
    const float WebGLClothSolverFrequency = 60f;   // 다크나이트·스커트와 같은 값
    /// <summary>UV v 가 이 위로면 완전히 고정한다. 칼라 줄과 그 바로 아래 한 줄.</summary>
    const float PinnedV = 0.93f;
    // <b>목줄이 짧으면 콜라이더가 이기지 못한다.</b> 0.45 · 지수 1.35 로 두었더니 허벅지
    // 높이(v≈0.5)에서 허용 이동이 0.16 m 뿐이라, 걷는 다리가 그보다 크게 움직이면 캡슐이
    // 밀어내려 해도 maxDistance 구속이 이겨 <b>다리가 천을 그냥 통과했다</b>(play mode 증상).
    // 다크나이트 망토는 길이 0.73 m 에 maxDistance 0.80 — 길이 대비 1.10 인데 우리는
    // 0.45/1.38 = 0.33 으로 3.3배 짧았다. 지수도 1 로 내려 중간 높이를 풀어 준다.
    const float HemMaxDistance = 0.90f;
    const float MaxDistanceCurve = 1.0f;           // 1 보다 크면 어깨 쪽이 더 뻣뻣해진다
    // <b>캡슐은 몸보다 가늘어야 한다.</b> 처음에 몸통을 0.125 로 잡았더니 등 표면(척추축에서
    // 0.10)보다 뚱뚱해서 천이 <b>시작부터 캡슐 안에</b> 들어가 있었고(실측 −17 mm),
    // 그 상태에서는 Cloth 가 밀어내는 대신 서로 싸운다. 망토가 닿는 것은 등·엉덩이·다리
    // <b>뒷면</b>이므로 앞뒤 두께를 기준으로 잡는다.
    const float TorsoColliderRadius = 0.100f;
    const float UpperArmColliderRadius = 0.044f;   // 0.050 은 A-pose 에서 칼라를 5.5 mm 삼켰다
    const float ThighColliderRadius = 0.070f;
    const float CalfColliderRadius = 0.052f;

    // ── 머티리얼 ───────────────────────────────────────────────────────────
    // 직조 detail 맵의 타일 크기. 망토는 UV 0~1 이 약 0.95 x 1.39 m 이므로
    // 4 cm 타일이면 (24, 35) 다. 이 층이 고주파를 전담한다 — §3-6 참조.
    static readonly Vector2 DetailTiling = new Vector2(24f, 35f);
    const float DetailNormalScale = 0.9f;
    static readonly Color LeatherColour = new Color(0.24f, 0.135f, 0.075f, 1f);
    static readonly Color GoldColour = new Color(0.83f, 0.66f, 0.28f, 1f);

    [MenuItem("Tools/NAN2026/Characters/Build Sorceress Cloak")]
    public static void Build()
    {
        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (model == null)
        {
            Debug.LogError("SorceressCloakBuilder: 모델을 찾지 못했다 — " + ModelPath);
            return;
        }

        // 열려 있는 씬을 건드리지 않는다 — 전투 씬 가드가 in-memory 씬을 baseline 과
        // 대조하므로 임시 오브젝트도 노이즈가 된다(스커트 빌더와 같은 이유).
        UnityEngine.SceneManagement.Scene preview =
            UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
        GameObject root = (GameObject)PrefabUtility.InstantiatePrefab(model, preview);
        root.name = "SorceressVisual";
        root.transform.position = Vector3.zero;
        root.transform.rotation = Quaternion.identity;

        try
        {
            BuildInto(root);
        }
        finally
        {
            Object.DestroyImmediate(root);
            UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(preview);
        }
    }

    static void BuildInto(GameObject root)
    {
        Transform spine2 = FindBone(root.transform, Spine2Bone);
        Transform spine = FindBone(root.transform, SpineBone);
        Transform neck = FindBone(root.transform, NeckBone);
        Transform hips = FindBone(root.transform, HipsBone);
        if (spine2 == null || spine == null || neck == null || hips == null)
        {
            Debug.LogError(
                "SorceressCloakBuilder: mixamorig 본을 찾지 못했다. " +
                "Mixamo Standard Skeleton 으로 리깅했는지 확인할 것.");
            return;
        }

        CloakSimData cloak = LoadSim(SimCloakPath);
        CloakSimData yoke = LoadSim(SimYokePath);
        CloakSimData gold = LoadSim(SimGoldPath);
        if (cloak == null || yoke == null || gold == null)
            return;
        if (!GateAgainstBody(cloak, neck, spine2))
            return;

        ConfigureTextures();

        // 스커트를 걷어낸다. 망토가 그 자리를 대신한다 — 둘을 같이 두면 Cloth 정점이
        // 두 배가 되고, 무엇보다 §3-6 이 "종이"로 판정한 물건이 그대로 남는다.
        Transform skirt = root.transform.Find(SkirtObjectName);
        if (skirt != null)
        {
            Debug.Log("SorceressCloakBuilder: 기존 스커트를 제거한다 — " + SkirtObjectName);
            Object.DestroyImmediate(skirt.gameObject);
        }

        Material cloakMaterial = BuildCloakMaterial();
        Material yokeMaterial = BuildSolidMaterial(
            MatYokePath, LeatherColour, 0f, 0.18f);
        Material goldMaterial = BuildSolidMaterial(
            MatGoldPath, GoldColour, 1f, 0.62f);

        SkinnedMeshRenderer cloakRenderer = AttachPart(
            root, spine2, cloak, "Cloak", MeshCloakPath, cloakMaterial);
        AttachPart(root, spine2, yoke, "CloakYoke", MeshYokePath, yokeMaterial);
        AttachPart(root, spine2, gold, "CloakGold", MeshGoldPath, goldMaterial);

        // <b>망토가 닿는 구간을 빠짐없이 덮어야 한다.</b> 처음에는 몸통·상완·허벅지 5개만
        // 두었는데, 그러면 가슴 위(y 1.37~1.45)와 <b>무릎 아래 전부</b>가 비어 밑단이 어떤
        // 캡슐에서도 0.25~0.42 m 떨어져 있었다 — 걷고 뛸 때 다리가 가장 크게 움직이는
        // 구간이 통째로 빈 것이라 다리가 천을 그냥 통과했다.
        Cloth cloth = cloakRenderer.gameObject.AddComponent<Cloth>();
        ConfigureCloth(cloth, cloakRenderer.sharedMesh,
            // Spine2→Neck 캡슐은 두지 않는다. 목 반경은 0.043 인데 캡슐을 0.10 으로 두면
            // 칼라 정점 40개를 51 mm 까지 삼키고, <b>그 구간은 어차피 핀으로 고정</b>돼
            // 있어 콜라이더가 할 일이 없다. Hips→Spine2 캡슐의 끝 반구가 y 1.47 까지
            // 덮으므로 등 위쪽도 비지 않는다.
            BoneCapsule(hips, spine2, TorsoColliderRadius),
            BoneCapsule(FindBone(root.transform, LeftArmBone),
                        FindBone(root.transform, LeftForeArmBone),
                        UpperArmColliderRadius),
            BoneCapsule(FindBone(root.transform, RightArmBone),
                        FindBone(root.transform, RightForeArmBone),
                        UpperArmColliderRadius),
            BoneCapsule(FindBone(root.transform, LeftUpLegBone),
                        FindBone(root.transform, LeftLegBone),
                        ThighColliderRadius),
            BoneCapsule(FindBone(root.transform, RightUpLegBone),
                        FindBone(root.transform, RightLegBone),
                        ThighColliderRadius),
            BoneCapsule(FindBone(root.transform, LeftLegBone),
                        FindBone(root.transform, LeftFootBone),
                        CalfColliderRadius),
            BoneCapsule(FindBone(root.transform, RightLegBone),
                        FindBone(root.transform, RightFootBone),
                        CalfColliderRadius));

        SorceressRuntimeSetup.Configure(root);

        System.IO.Directory.CreateDirectory(
            System.IO.Path.GetDirectoryName(PrefabPath));
        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        AssetDatabase.SaveAssets();

        Debug.Log(string.Format(
            "SorceressCloakBuilder: 망토 {0} verts / {1} tris · 요크 {2} · 금 {3} · " +
            "칼라 y={4:F3} · 목 y={5:F3} -> {6}",
            cloakRenderer.sharedMesh.vertexCount,
            cloakRenderer.sharedMesh.triangles.Length / 3,
            yoke.vertices.Length / 3, gold.vertices.Length / 3,
            cloak.collarTopY, cloak.neckY, PrefabPath));
    }

    /// <summary>
    /// 부품 하나를 <c>Spine2</c> 에 강체로 스킨해 붙인다.
    ///
    /// <para><b>왜 셋 다 <see cref="SkinnedMeshRenderer"/> 인가.</b> 요크·금 부품은
    /// 시뮬하지 않으므로 본에 <see cref="MeshRenderer"/> 로 붙여도 될 것 같지만, 이 FBX 는
    /// 메시가 스케일 100 이고 아마추어가 0.01 로 되돌리는 구성이라 본의 <c>lossyScale</c> 이
    /// 1 이 아니다. bindpose 행렬을 쓰면 그 보정이 한 번에 들어가므로 스케일 사고가 없다
    /// (스커트가 같은 이유로 이 방식이다).</para>
    /// </summary>
    static SkinnedMeshRenderer AttachPart(
        GameObject root, Transform bone, CloakSimData sim,
        string objectName, string meshPath, Material material)
    {
        Transform existing = root.transform.Find(objectName);
        if (existing != null)
            Object.DestroyImmediate(existing.gameObject);

        GameObject go = new GameObject(objectName);
        go.transform.SetParent(root.transform, false);

        Mesh mesh = BuildMesh(sim, objectName);
        SkinnedMeshRenderer smr = go.AddComponent<SkinnedMeshRenderer>();
        smr.bones = new[] { bone };
        smr.rootBone = bone;
        mesh.bindposes = new[] { bone.worldToLocalMatrix * go.transform.localToWorldMatrix };
        BoneWeight[] weights = new BoneWeight[mesh.vertexCount];
        for (int i = 0; i < weights.Length; i++)
            weights[i] = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
        mesh.boneWeights = weights;
        mesh.RecalculateBounds();

        SaveMesh(mesh, meshPath);
        smr.sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
        smr.updateWhenOffscreen = true;
        smr.sharedMaterial = material;
        return smr;
    }

    /// <summary>
    /// Unity <see cref="Cloth"/> 를 설정한다. 고정은 인덱스가 아니라 <b>UV</b> 로 판정한다 —
    /// 시뮬이 <c>v=1</c> 을 칼라로 두고 내려오므로 그것이 생성 순서와 무관한 기준이다.
    /// (스커트는 높이로 판정했는데, 망토는 칼라가 각도마다 높이가 달라 높이로는 안 된다.)
    /// </summary>
    static void ConfigureCloth(Cloth cloth, Mesh mesh, params CapsuleCollider[] colliders)
    {
        cloth.clothSolverFrequency = WebGLClothSolverFrequency;
        cloth.useGravity = true;
        cloth.damping = 0.4f;
        cloth.stretchingStiffness = 1f;
        cloth.bendingStiffness = 0.35f;   // 스커트(0.45)보다 낮다 — 큰 판은 더 접혀야 한다
        cloth.worldVelocityScale = 0.4f;
        cloth.worldAccelerationScale = 0.4f;
        cloth.friction = 0.5f;
        cloth.collisionMassScale = 0f;
        cloth.useTethers = true;
        cloth.useVirtualParticles = 1f;
        cloth.selfCollisionDistance = 0f;   // 끄면 싸다. 쿼터뷰 135 px 에서 관통은 안 보인다
        cloth.sleepThreshold = 0.1f;

        List<CapsuleCollider> kept = new List<CapsuleCollider>();
        foreach (CapsuleCollider c in colliders)
        {
            if (c != null)
                kept.Add(c);
        }

        cloth.capsuleColliders = kept.ToArray();
        cloth.sphereColliders = new ClothSphereColliderPair[0];
        ReportColliderCoverage(mesh, kept);

        Vector2[] uv = mesh.uv;
        int vertexCount = mesh.vertexCount;
        ClothSkinningCoefficient[] coefficients =
            new ClothSkinningCoefficient[vertexCount];
        int pinned = 0;
        for (int i = 0; i < vertexCount; i++)
        {
            float v = uv[i].y;                 // 1 = 칼라, 0 = 밑단
            bool onCollar = v >= PinnedV;
            if (onCollar)
                pinned++;

            float drop = Mathf.Clamp01((PinnedV - v) / PinnedV);
            coefficients[i] = new ClothSkinningCoefficient
            {
                maxDistance = onCollar
                    ? 0f
                    : HemMaxDistance * Mathf.Pow(drop, MaxDistanceCurve),
                collisionSphereDistance = float.MaxValue,
            };
        }

        if (pinned == 0)
        {
            Debug.LogError(
                "SorceressCloakBuilder: 칼라에 고정된 정점이 0 개다 — " +
                "PinnedV 가 UV 범위를 벗어났다. 망토가 흘러내린다.");
        }
        else
        {
            Debug.Log(string.Format(
                "SorceressCloakBuilder: Cloth 고정 {0} / {1} 정점 (v >= {2:F2}) · 캡슐 {3}",
                pinned, vertexCount, PinnedV, kept.Count));
        }

        cloth.coefficients = coefficients;
    }

    /// <summary>
    /// 캡슐이 <b>망토가 닿는 구간을 덮는가</b>를 정적으로 검사한다.
    ///
    /// <para>이 실패는 play mode 에서야 드러났다 — 몸이 망토를 그냥 통과했다. 원인은 둘이었고
    /// 둘 다 여기서 잡힌다: ① 캡슐이 몸보다 뚱뚱해 천이 <b>시작부터 캡슐 안에</b> 있었고
    /// (그 상태에서는 Cloth 가 밀어내는 대신 서로 싸운다) ② 무릎 아래가 통째로 비어
    /// 밑단이 어떤 캡슐에서도 0.4 m 넘게 떨어져 있었다. 렌더로는 둘 다 안 보인다.</para>
    /// </summary>
    static void ReportColliderCoverage(Mesh mesh, List<CapsuleCollider> capsules)
    {
        if (capsules.Count == 0)
        {
            Debug.LogError("SorceressCloakBuilder: 캡슐 콜라이더가 0 개다 — 천이 몸을 통과한다.");
            return;
        }

        Vector3[] verts = mesh.vertices;
        List<float> gaps = new List<float>(verts.Length);
        int inside = 0;
        float deepest = 0f;
        for (int i = 0; i < verts.Length; i++)
        {
            float best = float.MaxValue;
            foreach (CapsuleCollider cc in capsules)
            {
                Transform t = cc.transform;
                Vector3 axis = cc.direction == 0 ? Vector3.right
                    : (cc.direction == 1 ? Vector3.up : Vector3.forward);
                float half = Mathf.Max(0f, cc.height * 0.5f - cc.radius);
                Vector3 a = t.TransformPoint(cc.center - axis * half);
                Vector3 b = t.TransformPoint(cc.center + axis * half);
                Vector3 ab = b - a;
                float len2 = ab.sqrMagnitude;
                float u = len2 < 1e-8f
                    ? 0f
                    : Mathf.Clamp01(Vector3.Dot(verts[i] - a, ab) / len2);
                float d = Vector3.Distance(verts[i], a + ab * u) - cc.radius;
                if (d < best)
                    best = d;
            }

            gaps.Add(best);
            if (best < 0f)
            {
                inside++;
                deepest = Mathf.Max(deepest, -best);
            }
        }

        gaps.Sort();
        float p95 = gaps[Mathf.Min(gaps.Count - 1, gaps.Count * 19 / 20)];
        Debug.Log(string.Format(
            "SorceressCloakBuilder: 캡슐 {0}개 · 천→캡슐 거리 p50 {1:F3} p95 {2:F3} 최대 {3:F3} m · " +
            "캡슐 안에서 시작하는 정점 {4}",
            capsules.Count, gaps[gaps.Count / 2], p95, gaps[gaps.Count - 1], inside));

        // 천 두께(4.5 mm)의 절반보다 얕게 걸치는 것은 실화가 아니다 — 그 정도는 solidify 로
        // 생긴 안쪽 껍질이 캡슐 표면을 스치는 것이고 Cloth 가 첫 프레임에 정리한다.
        if (deepest > 0.005f)
        {
            Debug.LogError(string.Format(
                "SorceressCloakBuilder: 천 정점 {0}개가 캡슐 <b>안</b>에서 시작한다 (최대 {1:F3} m) — " +
                "캡슐 반경이 몸보다 크다. Cloth 가 밀어내지 못하고 떨린다.", inside, deepest));
        }

        if (p95 > 0.25f)
        {
            Debug.LogError(string.Format(
                "SorceressCloakBuilder: 천의 5%가 어떤 캡슐에서도 {0:F3} m 넘게 떨어져 있다 — " +
                "그 구간은 몸이 천을 그냥 통과한다. 덮이지 않은 본을 확인할 것.", p95));
        }
    }

    /// <summary>본을 따라 캡슐 콜라이더를 세운다. 축과 길이는 자식 본 위치에서 읽는다.</summary>
    static CapsuleCollider BoneCapsule(Transform bone, Transform child, float radius)
    {
        if (bone == null || child == null)
            return null;

        CapsuleCollider capsule = bone.GetComponent<CapsuleCollider>();
        if (capsule == null)
            capsule = bone.gameObject.AddComponent<CapsuleCollider>();

        Vector3 local = bone.InverseTransformPoint(child.position);
        float length = local.magnitude;
        int direction = 0;
        float abs = Mathf.Abs(local.x);
        if (Mathf.Abs(local.y) > abs) { direction = 1; abs = Mathf.Abs(local.y); }
        if (Mathf.Abs(local.z) > abs) { direction = 2; }

        capsule.direction = direction;
        capsule.center = local * 0.5f;
        capsule.height = length + radius * 2f;
        capsule.radius = radius;
        return capsule;
    }

    static Material BuildCloakMaterial()
    {
        Material material = LoadOrCreate(MatCloakPath);
        material.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(TexBase));
        material.SetColor("_BaseColor", Color.white);
        material.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(TexNormal));

        // _MS 한 장을 metallic/smoothness 와 occlusion 에 함께 물린다 — 몸 머티리얼과 같은 구성.
        Texture2D mask = AssetDatabase.LoadAssetAtPath<Texture2D>(TexMask);
        material.SetTexture("_MetallicGlossMap", mask);
        material.SetTexture("_OcclusionMap", mask);
        material.SetFloat("_Smoothness", 1f);        // 실제 값은 맵의 알파에 있다
        material.SetFloat("_OcclusionStrength", 1f);

        material.SetTexture("_DetailNormalMap",
            AssetDatabase.LoadAssetAtPath<Texture2D>(TexDetail));
        material.SetFloat("_DetailNormalMapScale", DetailNormalScale);
        material.SetTextureScale("_DetailAlbedoMap", DetailTiling);   // URP 는 이 _ST 를 공유한다

        // ⚠ 텍스처만 대입하면 URP 는 무시한다 — 셰이더 분기를 여는 키워드를 켜야 한다
        // (CHARACTER_PIPELINE §3-5 가 몸 작업에서 같은 함정을 기록했다).
        material.EnableKeyword("_NORMALMAP");
        material.EnableKeyword("_METALLICSPECGLOSSMAP");
        material.EnableKeyword("_OCCLUSIONMAP");
        material.EnableKeyword("_DETAIL_MULX2");

        // 천은 뒤집히면 뒷면이 보인다. 양면으로 두지 않으면 펄럭일 때 사라진다.
        material.SetFloat("_Cull", 0f);
        material.doubleSidedGI = true;
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material BuildSolidMaterial(string path, Color colour, float metallic, float smoothness)
    {
        Material material = LoadOrCreate(path);
        material.SetTexture("_BaseMap", null);
        material.SetColor("_BaseColor", colour);
        material.SetFloat("_Metallic", metallic);
        material.SetFloat("_Smoothness", smoothness);
        material.SetFloat("_Cull", 2f);            // 두께가 있으므로 뒷면을 그릴 이유가 없다
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material LoadOrCreate(string path)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null)
            return material;

        material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    /// <summary>
    /// import 설정을 코드가 강제한다(규칙 2-2). 특히 <b>normal 은 반드시
    /// <see cref="TextureImporterType.NormalMap"/></b> 이어야 하고 <c>_MS</c> 는
    /// <b>sRGB 가 아니어야</b> 한다 — 둘 다 틀려도 임포트는 조용히 성공한다.
    /// </summary>
    static void ConfigureTextures()
    {
        // 규칙 10 — 고정 상한 대신 <b>정한 값과 근거</b>를 남긴다. 소스는 전부 1024/256 로
        // 두고 import 에서만 낮춘다(규칙 10-1) — 재베이크 없이 되돌릴 수 있다.
        //  _D  512 : 트림을 뺀 뒤 albedo 에 남은 것은 <b>저주파 얼룩</b>뿐이다. 1024 로 둘
        //            이유가 없다(몸은 gutter 0 인 아틀라스라 1024 가 필요했지만 여기는 아니다)
        //  _BN  512: 주름이 이 맵의 존재 이유지만 <b>주름은 cm 규모</b>다. 512 면 이 망토
        //            (단면 1.4 m²)에서 435 texels/m = 2.3 mm/텍셀이고, 쿼터뷰 요구 밀도
        //            75 px/m 의 5.8배다. 1024 는 2.71 MB, 512 는 0.71 MB — 2 MB 차이를
        //            낼 만한 근거가 없다(몸은 얼굴·손 같은 mm 규모 형상이 있어 1024 였다)
        //  _MS  512: 재질 존과 AO 는 저주파다 — 몸에서 같은 판단을 이미 했다(§3-5)
        //  detail 256: 타일링이라 화면 밀도는 타일 수가 정한다
        SetTexture(TexBase, TextureImporterType.Default, true, 512, TextureWrapMode.Clamp);
        SetTexture(TexNormal, TextureImporterType.NormalMap, false, 512, TextureWrapMode.Clamp);
        SetTexture(TexMask, TextureImporterType.Default, false, 512, TextureWrapMode.Clamp);
        SetTexture(TexDetail, TextureImporterType.NormalMap, false, 256, TextureWrapMode.Repeat);
    }

    static void SetTexture(
        string path, TextureImporterType type, bool srgb, int maxSize, TextureWrapMode wrap)
    {
        TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(path);
        if (importer == null)
        {
            Debug.LogError("SorceressCloakBuilder: 텍스처가 없다 — " + path);
            return;
        }

        bool dirty =
            importer.textureType != type ||
            importer.sRGBTexture != srgb ||
            importer.maxTextureSize != maxSize ||
            importer.wrapMode != wrap ||
            importer.alphaSource != TextureImporterAlphaSource.FromInput;
        if (!dirty)
            return;      // 규칙 18 — 같은 설정이면 재임포트하지 않는다

        importer.textureType = type;
        importer.sRGBTexture = srgb;
        importer.maxTextureSize = maxSize;
        importer.wrapMode = wrap;
        importer.alphaSource = TextureImporterAlphaSource.FromInput;
        importer.alphaIsTransparency = false;
        importer.SaveAndReimport();
    }

    /// <summary>
    /// <c>cloak_sim.py</c> 와의 계약. <see cref="JsonUtility"/> 는 중첩 배열을 못 읽으므로
    /// 좌표는 전부 평탄 배열이다 (vertices = x,y,z,x,y,z…). 좌표는 <b>이미 Unity 좌표계</b>다 —
    /// 스크립트가 <c>unity(x,y,z) = blender(x,z,-y)</c> 로 변환해서 적는다.
    /// </summary>
    [System.Serializable]
    sealed class CloakSimData
    {
        public string source;
        public string axisMap;
        public string resolution;
        public float collarTopY;
        public float collarBottomY;
        public float neckY;
        public float hemY;
        public float axisX;
        public float axisZ;
        public float radiusMin;
        public float radiusMax;
        public float surfaceArea;
        public float[] vertices;
        public float[] normals;
        public float[] uvs;
        public int[] triangles;
    }

    static CloakSimData LoadSim(string path)
    {
        TextAsset json = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
        if (json == null)
        {
            Debug.LogError(
                "SorceressCloakBuilder: 시뮬 데이터가 없다 — " + path +
                "\nBlender 로 다시 구울 것: blender -b --factory-startup --python " +
                "Assets/Characters/Sorceress/Editor/cloak_sim.py -- " +
                "<SKM_Sorceress.fbx> <출력폴더> 220");
            return null;
        }

        CloakSimData data = JsonUtility.FromJson<CloakSimData>(json.text);
        if (data == null || data.vertices == null || data.vertices.Length == 0 ||
            data.triangles == null || data.triangles.Length == 0)
        {
            Debug.LogError("SorceressCloakBuilder: 시뮬 데이터를 파싱하지 못했다 — " + path);
            return null;
        }

        if (data.vertices.Length % 3 != 0 || data.normals.Length != data.vertices.Length ||
            data.uvs.Length / 2 != data.vertices.Length / 3 || data.triangles.Length % 3 != 0)
        {
            Debug.LogError(string.Format(
                "SorceressCloakBuilder: 시뮬 데이터 길이가 어긋난다 ({0}) — " +
                "vertices={1} normals={2} uvs={3} triangles={4}",
                path, data.vertices.Length, data.normals.Length,
                data.uvs.Length, data.triangles.Length));
            return null;
        }

        return data;
    }

    /// <summary>
    /// 시뮬이 잰 몸과 <b>지금 씬의 몸</b>을 대조한다. 모델이 바뀌었는데 JSON 을 다시 굽지
    /// 않으면 망토가 허공이나 몸 속에 생기고, 그 실패는 조용하다(에러 없이 프리팹이 저장된다).
    /// </summary>
    static bool GateAgainstBody(CloakSimData sim, Transform neck, Transform spine2)
    {
        float dNeck = Mathf.Abs(sim.neckY - neck.position.y);
        float dAxis = Vector2.Distance(
            new Vector2(sim.axisX, sim.axisZ),
            new Vector2(spine2.position.x, spine2.position.z));

        if (dNeck <= SimGateTolerance && dAxis <= SimGateTolerance)
            return true;

        Debug.LogError(string.Format(
            "SorceressCloakBuilder: 시뮬 데이터가 지금 몸과 안 맞는다 (허용 {0:F3} m) — " +
            "목 Δ{1:F4} · 축 Δ{2:F4}. 모델이 바뀌었으면 cloak_sim.py 를 다시 돌릴 것.",
            SimGateTolerance, dNeck, dAxis));
        return false;
    }

    /// <summary>평탄 배열을 <see cref="Mesh"/> 로 조립한다. 법선은 시뮬 것을 쓴다 — 다시 계산하면 주름이 뭉갠다.</summary>
    static Mesh BuildMesh(CloakSimData sim, string name)
    {
        int count = sim.vertices.Length / 3;
        List<Vector3> verts = new List<Vector3>(count);
        List<Vector3> normals = new List<Vector3>(count);
        List<Vector2> uvs = new List<Vector2>(count);
        for (int i = 0; i < count; i++)
        {
            verts.Add(new Vector3(
                sim.vertices[i * 3], sim.vertices[i * 3 + 1], sim.vertices[i * 3 + 2]));
            normals.Add(new Vector3(
                sim.normals[i * 3], sim.normals[i * 3 + 1], sim.normals[i * 3 + 2]));
            uvs.Add(new Vector2(sim.uvs[i * 2], sim.uvs[i * 2 + 1]));
        }

        Mesh mesh = new Mesh();
        mesh.name = name;
        mesh.SetVertices(verts);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(sim.triangles, 0);
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        return mesh;
    }

    static void SaveMesh(Mesh mesh, string path)
    {
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
        Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing == null)
        {
            AssetDatabase.CreateAsset(mesh, path);
            return;
        }

        existing.Clear();
        existing.SetVertices(new List<Vector3>(mesh.vertices));
        // 법선은 <b>받아쓴다</b>. RecalculateNormals 를 부르면 solidify 로 생긴 얇은 rim 을
        // 이웃 면과 평균 내 버려 밑단이 둥글게 뭉개지고 시뮬이 만든 주름도 옅어진다.
        existing.SetNormals(new List<Vector3>(mesh.normals));
        existing.SetUVs(0, new List<Vector2>(mesh.uv));
        existing.SetTriangles(mesh.triangles, 0);
        existing.bindposes = mesh.bindposes;
        existing.boneWeights = mesh.boneWeights;
        existing.RecalculateTangents();
        existing.RecalculateBounds();
        EditorUtility.SetDirty(existing);
    }

    static Transform FindBone(Transform root, string name)
    {
        if (root.name == name)
            return root;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform found = FindBone(root.GetChild(i), name);
            if (found != null)
                return found;
        }

        return null;
    }
}
