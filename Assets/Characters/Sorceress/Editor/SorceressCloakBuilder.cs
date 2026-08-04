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
    const string Spine1Bone = "mixamorig:Spine1";
    const string SpineBone = "mixamorig:Spine";
    const string NeckBone = "mixamorig:Neck";
    const string HipsBone = "mixamorig:Hips";
    const string LeftArmBone = "mixamorig:LeftArm";
    const string RightArmBone = "mixamorig:RightArm";
    const string LeftForeArmBone = "mixamorig:LeftForeArm";
    const string RightForeArmBone = "mixamorig:RightForeArm";
    const string LeftHandBone = "mixamorig:LeftHand";
    const string RightHandBone = "mixamorig:RightHand";
    const string LeftUpLegBone = "mixamorig:LeftUpLeg";
    const string RightUpLegBone = "mixamorig:RightUpLeg";
    const string LeftLegBone = "mixamorig:LeftLeg";
    const string RightLegBone = "mixamorig:RightLeg";
    const string LeftFootBone = "mixamorig:LeftFoot";
    const string RightFootBone = "mixamorig:RightFoot";
    const string LeftToeBaseBone = "mixamorig:LeftToeBase";
    const string RightToeBaseBone = "mixamorig:RightToeBase";

    /// <summary>시뮬이 잰 목 높이·축과 지금 씬의 몸이 이만큼 이상 어긋나면 데이터가 낡았다.</summary>
    const float SimGateTolerance = 0.003f;

    // ── Cloth ──────────────────────────────────────────────────────────────
    /// <summary>
    /// <b>이 값이 "몸이 망토를 통과한다"의 주범이었다.</b> 60 은 다크나이트·스커트에서 물려온
    /// 값인데(Unity 기본은 120), 걷는 속도에서 solver 가 몸을 따라잡지 못한다. 전투 씬에서
    /// 뒤로 걸으며 <b>다리 부피 안으로 들어간 천 정점 수</b>를 재면(300프레임 평균, 2라운드):
    /// <code>
    ///   옛 캡슐 + 60  →  37.0      옛 캡슐 + 240  →  19.5
    ///   새 캡슐 + 60  →  48.4      새 캡슐 + 240  →   9.3
    /// </code>
    /// 두 가지를 말해 준다. ① 주된 변수는 캡슐이 아니라 이 주파수다. ② solver 가 밀리는
    /// 상태에서 캡슐만 키우면 <b>오히려 나빠진다</b> — 더 크게 밀어내다 더 크게 튄다.
    /// 그래서 캡슐 실측 수정과 이 값은 <b>같이 가야</b> 한다.
    ///
    /// <para>비용: 에디터 총 프레임시간으로는 60/120/240 이 8.9/9.7/9.4 ms 로 노이즈(±1 ms)에
    /// 묻혀 구분되지 않았다. <b>WebGL 실측은 하지 않았다</b> — 거기서 예산을 넘으면 120 으로
    /// 내린다(위 표에서 침투가 절반쯤으로 돌아간다).</para>
    /// </summary>
    const float ClothSolverFrequency = 240f;
    /// <summary>UV v 가 이 위로면 완전히 고정한다. 칼라 줄과 그 바로 아래 한 줄.</summary>
    const float PinnedV = 0.93f;
    // <b>목줄이 짧으면 콜라이더가 이기지 못한다.</b> 0.45 · 지수 1.35 로 두었더니 허벅지
    // 높이(v≈0.5)에서 허용 이동이 0.16 m 뿐이라, 걷는 다리가 그보다 크게 움직이면 캡슐이
    // 밀어내려 해도 maxDistance 구속이 이겨 <b>다리가 천을 그냥 통과했다</b>(play mode 증상).
    // 다크나이트 망토는 길이 0.73 m 에 maxDistance 0.80 — 길이 대비 1.10 인데 우리는
    // 0.45/1.38 = 0.33 으로 3.3배 짧았다. 지수도 1 로 내려 중간 높이를 풀어 준다.
    // (그 뒤 밑단을 올려 망토가 1.38 → 1.24 m 가 됐다. 비율은 0.65 → 0.72 로 오히려 넉넉해져
    //  그대로 둔다 — 다크나이트 1.10 보다는 여전히 조이는 쪽이다.)
    const float HemMaxDistance = 0.90f;
    const float MaxDistanceCurve = 1.0f;           // 1 보다 크면 어깨 쪽이 더 뻣뻣해진다

    // ── 캡슐 콜라이더: 반경을 상수로 두지 않는다 ───────────────────────────
    // <b>여기서 한 번 실패했다.</b> "천이 캡슐 안에서 시작하면 안 된다"는 게이트를 만족시키려
    // 반경을 상수로 계속 깎았고(몸통 0.125→0.100 · 허벅지 0.085→0.070 · 상완 0.055→0.044),
    // 게이트는 통과했지만 <b>몸이 망토를 통과하는 원래 증상은 그대로였다</b>. play mode 로
    // 재보니 이유가 분명했다 — Cloth 충돌은 정상이라 천이 캡슐을 파고든 깊이는 0.000 m 인데,
    // 그 캡슐이 살갗보다 2~7 cm 안쪽에 들어앉아 있었다(허벅지 −6.7 cm · 등 위 −3.6 cm).
    // 전완·손·발에는 캡슐이 아예 없었다. 즉 <b>충돌 볼륨이 몸이 아니었다.</b>
    //
    // 상수를 다시 고르는 대신 제약을 그대로 적는다. 셋이고 모두 메시에서 잰다:
    //   ① 캡슐은 몸보다 뚱뚱하면 안 된다 — 그 본에 실린 몸 정점의 반경 백분위가 상한
    //   ② 고정 정점을 삼키면 안 된다     — 못 움직이는 정점이라 영원히 캡슐과 싸운다 (hard)
    //   ③ 자유 정점은 조금 잠겨도 된다   — solver 가 첫 프레임에 밀어낸다 (예산)
    // ③을 0 으로 두는 것이 이전 실패의 정체다. 정점 하나가 반경 전체를 지배해 버린다.

    /// <summary>
    /// 몸 반경으로 삼을 백분위. <b>후하게 잡아도 안전하다</b> — 실루엣을 지키는 것은 이 값이
    /// 아니라 제약 ③(정지 망토를 삼키지 않기)이고, 몸통·허벅지는 어차피 ③에 먼저 걸린다.
    /// 반대로 발·종아리·전완처럼 <b>가는 말단</b>은 ①에만 걸리는데, 거기서는 조금 뚱뚱한
    /// 편이 싸다: 밑단이 발목에서 1~2 cm 떠 있는 것은 안 보이지만 맨발이 천을 뚫고 나온 것은
    /// 바로 보인다. 0.80 에서는 발이 단면(10.2 x 14.5 cm)의 절반밖에 안 덮여 계속 뚫렸다.
    /// </summary>
    const float BodyRadiusPercentile = 0.95f;
    /// <summary>
    /// 캡슐 <b>길이</b>를 정할 때 쓸 백분위(양끝). 반경만 재고 길이를 본 구간(u 0~1)으로 두면
    /// <b>본보다 뒤로 튀어나온 살</b>이 통째로 빈다 — 실측: 발은 발목 뒤로 u −0.17(뒤꿈치),
    /// 골반은 Hips 본 아래로 u −0.37. 뒤로 걸을 때 천을 먼저 만나는 것이 바로 그 뒤꿈치라
    /// solver 를 올린 뒤에도 발만 계속 뚫렸다.
    /// </summary>
    const float BodyExtentPercentile = 0.02f;
    /// <summary>시작부터 캡슐에 잠기는 것을 허용할 자유 정점 비율.</summary>
    const float ClothOverlapBudget = 0.01f;
    /// <summary>고정 정점과 캡슐 표면 사이에 남길 여유.</summary>
    const float PinnedClearance = 0.005f;
    /// <summary>이보다 가는 캡슐은 몸을 대변하지 못한다 — 데이터가 이상하다는 뜻이다.</summary>
    const float MinColliderRadius = 0.020f;

    // 게이트 한도. 반경을 푸는 <see cref="ClothOverlapBudget"/> 는 캡슐 <b>하나</b> 기준이고,
    // 아래 둘은 캡슐 12개의 <b>합집합</b>을 본다.
    const float ClothOverlapGate = 0.05f;        // 자유 정점의 5% 까지 — 첫 프레임에 정리된다
    const float ClothOverlapDepthGate = 0.03f;   // 이보다 깊으면 정리되는 대신 실루엣이 부푼다
    /// <summary>
    /// 망토 사정권 몸 표면이 캡슐 밖으로 나온 두께(p95)의 한도. 이 두께만큼 몸이 천을 통과한다.
    /// 4 cm 는 쿼터뷰 거리에서 팔다리가 망토를 뚫고 나온 것이 보이기 시작하는 지점이다.
    /// 실측 기준선: 고치기 전 0.047 m(실패) · 고친 뒤 0.029 m(통과).
    /// </summary>
    const float BodyExposureGate = 0.040f;

    /// <summary>
    /// 캡슐 하나가 덮을 뼈 구간. <c>mirror</c> 가 같은 것끼리는 <b>둘 중 작은 반경</b>으로
    /// 맞춘다 — 시뮬로 구운 망토의 좌우 드레이프가 미세하게 달라 그대로 두면 왼쪽과 오른쪽
    /// 다리의 물리가 달라진다.
    /// </summary>
    struct CapsuleSpec
    {
        public readonly string Bone;
        public readonly string Child;
        public readonly string Mirror;

        public CapsuleSpec(string bone, string child, string mirror)
        {
            Bone = bone; Child = child; Mirror = mirror;
        }
    }

    // <b>망토가 닿는 구간을 빠짐없이 덮어야 한다.</b> 밑단이 y 0.07 까지 내려오므로 발까지 필요하고,
    // 공격 애니메이션에서 천을 가르는 것은 상완이 아니라 전완·손이다.
    // Spine2→Neck 만 일부러 뺀다 — 칼라 고정 정점이 목축에서 0.049 라 제약 ②가 반경을 0.044
    // 까지 깎는데, 그 굵기는 목(실측 0.043)을 겨우 채울 뿐이고 그 구간은 어차피 핀으로 고정돼
    // 있다. 등 위쪽은 Spine1→Spine2 캡슐의 끝 반구가 y 1.46 까지 덮는다.
    static readonly CapsuleSpec[] CapsuleSpecs =
    {
        new CapsuleSpec(HipsBone,         Spine1Bone,       null),
        new CapsuleSpec(Spine1Bone,       Spine2Bone,       null),
        new CapsuleSpec(LeftArmBone,      LeftForeArmBone,  "arm"),
        new CapsuleSpec(RightArmBone,     RightForeArmBone, "arm"),
        new CapsuleSpec(LeftForeArmBone,  LeftHandBone,     "forearm"),
        new CapsuleSpec(RightForeArmBone, RightHandBone,    "forearm"),
        new CapsuleSpec(LeftUpLegBone,    LeftLegBone,      "thigh"),
        new CapsuleSpec(RightUpLegBone,   RightLegBone,     "thigh"),
        new CapsuleSpec(LeftLegBone,      LeftFootBone,     "calf"),
        new CapsuleSpec(RightLegBone,     RightFootBone,    "calf"),
        new CapsuleSpec(LeftFootBone,     LeftToeBaseBone,  "foot"),
        new CapsuleSpec(RightFootBone,    RightToeBaseBone, "foot"),
    };

    // ── 머티리얼 ───────────────────────────────────────────────────────────
    /// <summary>
    /// 직조 detail 맵 한 칸의 실제 크기. 타일 수는 상수로 두지 않고 <b>메시에서 재서</b>
    /// 나눈다 — 예전에는 (24, 35) 라는 상수였는데 그것은 UV 0~1 이 0.95 x 1.39 m 이던
    /// 시절의 값이고, 밑단을 올려 망토가 짧아지자(1.08 x 1.21 m) 직조가 세로로 늘어난다.
    /// 이 층이 고주파를 전담한다 — §3-6 참조.
    /// </summary>
    const float DetailTileMetres = 0.04f;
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

        Material cloakMaterial = BuildCloakMaterial(cloak);
        Material yokeMaterial = BuildSolidMaterial(
            MatYokePath, LeatherColour, 0f, 0.18f);
        Material goldMaterial = BuildSolidMaterial(
            MatGoldPath, GoldColour, 1f, 0.62f);

        SkinnedMeshRenderer cloakRenderer = AttachPart(
            root, spine2, cloak, "Cloak", MeshCloakPath, cloakMaterial);
        AttachPart(root, spine2, yoke, "CloakYoke", MeshYokePath, yokeMaterial);
        AttachPart(root, spine2, gold, "CloakGold", MeshGoldPath, goldMaterial);

        Cloth cloth = cloakRenderer.gameObject.AddComponent<Cloth>();
        ConfigureCloth(cloth, cloakRenderer.sharedMesh,
            BuildBodyCapsules(root, cloakRenderer.sharedMesh));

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
        cloth.clothSolverFrequency = ClothSolverFrequency;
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
    /// 몸을 대변할 캡슐을 세운다. 반경은 상수가 아니라 <see cref="CapsuleSpecs"/> 위 주석의
    /// 제약 ①②③을 몸 메시·망토 메시에서 직접 풀어 정한다.
    /// </summary>
    static CapsuleCollider[] BuildBodyCapsules(GameObject root, Mesh cloakMesh)
    {
        SkinnedMeshRenderer body = FindBodyRenderer(root);
        if (body == null)
        {
            Debug.LogError(
                "SorceressCloakBuilder: 몸 SkinnedMeshRenderer 를 찾지 못했다 — " +
                "캡슐 반경을 잴 수 없다. 천이 몸을 통과한다.");
            return new CapsuleCollider[0];
        }

        Transform[] bodyBones = body.bones;
        BoneWeight[] bodyWeights = body.sharedMesh.boneWeights;
        Vector3[] bodyWorld = BindPoseWorldVertices(body);
        Vector3[] cloakVerts = cloakMesh.vertices;   // 망토 메시는 월드 공간으로 저작돼 있다
        Vector2[] cloakUv = cloakMesh.uv;

        float[] radii = new float[CapsuleSpecs.Length];
        float[] uMin = new float[CapsuleSpecs.Length];
        float[] uMax = new float[CapsuleSpecs.Length];
        Dictionary<string, float> mirrored = new Dictionary<string, float>();
        Dictionary<string, Vector2> mirroredSpan = new Dictionary<string, Vector2>();
        System.Text.StringBuilder log = new System.Text.StringBuilder();
        log.AppendLine("SorceressCloakBuilder: 캡슐 실측 (반경 = 몸/고정정점/자유정점 중 최소, 길이 = 몸 범위)");

        for (int i = 0; i < CapsuleSpecs.Length; i++)
        {
            CapsuleSpec spec = CapsuleSpecs[i];
            Transform bone = FindBone(root.transform, spec.Bone);
            Transform child = FindBone(root.transform, spec.Child);
            if (bone == null || child == null)
            {
                radii[i] = -1f;
                Debug.LogError(
                    "SorceressCloakBuilder: 본이 없어 캡슐을 세우지 못한다 — " +
                    spec.Bone + " → " + spec.Child + ". 그 구간은 몸이 천을 통과한다.");
                continue;
            }

            // 길이를 먼저 정한다 — 반경 제약은 이 구간을 기준으로 재야 앞뒤가 맞는다
            FitSegment(bone, child, bodyBones, bodyWorld, bodyWeights, out uMin[i], out uMax[i]);
            Vector3 axis = child.position - bone.position;
            float fromBody, fromPinned, fromFree;
            radii[i] = FitRadius(
                bone.position + axis * uMin[i], bone.position + axis * uMax[i],
                bone, bodyBones, bodyWorld, bodyWeights, cloakVerts, cloakUv,
                out fromBody, out fromPinned, out fromFree);

            log.AppendLine(string.Format(
                "  {0,-16} u {1:F2}~{2:F2} · 반경: 몸 {3:F3} · 고정 {4:F3} · 자유 {5:F3} -> {6:F3}",
                spec.Bone.Replace("mixamorig:", ""), uMin[i], uMax[i],
                fromBody, fromPinned, fromFree, radii[i]));

            if (spec.Mirror == null)
                continue;
            float other;
            mirrored[spec.Mirror] = mirrored.TryGetValue(spec.Mirror, out other)
                ? Mathf.Min(other, radii[i])
                : radii[i];
            Vector2 span;
            mirroredSpan[spec.Mirror] = mirroredSpan.TryGetValue(spec.Mirror, out span)
                ? new Vector2(Mathf.Min(span.x, uMin[i]), Mathf.Max(span.y, uMax[i]))
                : new Vector2(uMin[i], uMax[i]);
        }

        List<CapsuleCollider> built = new List<CapsuleCollider>();
        for (int i = 0; i < CapsuleSpecs.Length; i++)
        {
            if (radii[i] < 0f)
                continue;

            CapsuleSpec spec = CapsuleSpecs[i];
            float radius = radii[i];
            float lo = uMin[i], hi = uMax[i];
            if (spec.Mirror != null)
            {
                radius = mirrored[spec.Mirror];
                Vector2 span = mirroredSpan[spec.Mirror];
                lo = span.x; hi = span.y;
            }

            if (radius < MinColliderRadius)
            {
                Debug.LogError(string.Format(
                    "SorceressCloakBuilder: {0} 캡슐 반경이 {1:F3} m 로 몸을 대변하지 못한다 — " +
                    "망토 정지 형상이 그 본에 너무 붙어 있다. 시뮬 결과를 확인할 것.",
                    spec.Bone.Replace("mixamorig:", ""), radius));
                continue;
            }

            CapsuleCollider capsule = BoneCapsule(
                FindBone(root.transform, spec.Bone),
                FindBone(root.transform, spec.Child),
                radius, lo, hi);
            if (capsule != null)
                built.Add(capsule);
        }

        Debug.Log(log.ToString().TrimEnd());
        GateColliderFit(cloakMesh, bodyWorld, built);
        return built.ToArray();
    }

    /// <summary>
    /// 캡슐이 덮을 <b>구간</b>을 본에 실린 살갗의 축 방향 범위로 정한다. 본→자식을 1 로 본
    /// 비율이라 <c>0~1</c> 밖으로 나갈 수 있다 — 나가야 맞는다. 발은 뒤꿈치가 발목보다 뒤에,
    /// 골반은 살이 Hips 본보다 아래에 있다.
    /// </summary>
    static void FitSegment(
        Transform bone, Transform child,
        Transform[] bodyBones, Vector3[] bodyWorld, BoneWeight[] bodyWeights,
        out float uMin, out float uMax)
    {
        uMin = 0f;
        uMax = 1f;

        int boneIndex = System.Array.IndexOf(bodyBones, bone);
        if (boneIndex < 0)
            return;

        Vector3 axis = child.position - bone.position;
        float length2 = axis.sqrMagnitude;
        if (length2 < 1e-8f)
            return;

        List<float> us = new List<float>();
        for (int i = 0; i < bodyWorld.Length; i++)
        {
            if (BoneWeightOf(bodyWeights[i], boneIndex) < 0.5f)
                continue;
            us.Add(Vector3.Dot(bodyWorld[i] - bone.position, axis) / length2);
        }

        if (us.Count < 20)
            return;

        uMin = Mathf.Min(0f, Percentile(us, BodyExtentPercentile));
        uMax = Mathf.Max(1f, Percentile(us, 1f - BodyExtentPercentile));
    }

    /// <summary>
    /// 한 구간의 캡슐 반경을 푼다. 세 상한 중 가장 작은 것이 답이다 — 각각
    /// <see cref="CapsuleSpecs"/> 위 주석의 제약 ①②③이다.
    /// </summary>
    static float FitRadius(
        Vector3 a, Vector3 b, Transform bone,
        Transform[] bodyBones, Vector3[] bodyWorld, BoneWeight[] bodyWeights,
        Vector3[] cloakVerts, Vector2[] cloakUv,
        out float fromBody, out float fromPinned, out float fromFree)
    {
        // ① 몸보다 뚱뚱하면 안 된다 — 이 본에 실린 살갗까지의 반경
        int boneIndex = System.Array.IndexOf(bodyBones, bone);
        List<float> bodyRadii = new List<float>();
        if (boneIndex >= 0)
        {
            for (int i = 0; i < bodyWorld.Length; i++)
            {
                if (BoneWeightOf(bodyWeights[i], boneIndex) < 0.5f)
                    continue;
                bodyRadii.Add(DistanceToSegment(a, b, bodyWorld[i]));
            }
        }

        // ②③ 고정 정점은 하나도 삼키면 안 되고, 자유 정점은 예산만큼 잠겨도 된다
        List<float> free = new List<float>();
        float nearestPinned = float.MaxValue;
        for (int i = 0; i < cloakVerts.Length; i++)
        {
            float d = DistanceToSegment(a, b, cloakVerts[i]);
            if (cloakUv[i].y >= PinnedV)
                nearestPinned = Mathf.Min(nearestPinned, d);
            else
                free.Add(d);
        }

        fromBody = bodyRadii.Count >= 20 ? Percentile(bodyRadii, BodyRadiusPercentile) : float.MaxValue;
        fromPinned = nearestPinned - PinnedClearance;
        fromFree = free.Count > 0 ? Percentile(free, ClothOverlapBudget) : float.MaxValue;
        return Mathf.Min(fromBody, Mathf.Min(fromPinned, fromFree));
    }

    /// <summary>
    /// 캡슐 집합이 쓸 만한지 정적으로 검사한다.
    ///
    /// <para><b>기준을 바꿨다.</b> 예전 게이트는 "천이 캡슐 안에서 시작하는가"만 봤고 그것을
    /// 0 으로 만들려다 캡슐이 몸보다 한참 가늘어졌는데, 그 상태에서도 게이트는 통과했다 —
    /// <b>증상을 못 보는 게이트였다.</b> 정작 재야 할 것은 반대쪽이다: <b>몸 표면이 캡슐
    /// 밖으로 얼마나 나와 있는가.</b> 나와 있는 만큼이 몸이 천을 통과하는 두께다.</para>
    /// </summary>
    static void GateColliderFit(Mesh cloakMesh, Vector3[] bodyWorld, List<CapsuleCollider> capsules)
    {
        if (capsules.Count == 0)
        {
            Debug.LogError("SorceressCloakBuilder: 캡슐 콜라이더가 0 개다 — 천이 몸을 통과한다.");
            return;
        }

        Vector3[] cloakVerts = cloakMesh.vertices;
        Vector2[] cloakUv = cloakMesh.uv;

        int pinnedInside = 0;
        float pinnedDeepest = 0f;
        List<float> freeGaps = new List<float>();
        for (int i = 0; i < cloakVerts.Length; i++)
        {
            float gap = GapToCapsules(cloakVerts[i], capsules);
            if (cloakUv[i].y >= PinnedV)
            {
                if (gap < 0f)
                {
                    pinnedInside++;
                    pinnedDeepest = Mathf.Max(pinnedDeepest, -gap);
                }
            }
            else
            {
                freeGaps.Add(gap);
            }
        }

        // 망토가 <b>닿을 수 있는</b> 몸 표면만 본다. 둘로 거른다:
        //   · 자유 정점에서 CloakReach 이내 — 고정 정점 기준으로 재면 등에만 걸치는 망토(호 150°)가
        //     영영 못 가는 <b>가슴 앞면</b>이 표본에 들어와 p95 를 0.23 m 로 부풀렸다.
        //   · 자유 정점 최고 높이 이하 — 그 위는 핀이라 애초에 움직이지 못한다.
        float freeTop = float.MinValue;
        List<Vector3> freeVerts = new List<Vector3>();
        for (int i = 0; i < cloakVerts.Length; i++)
        {
            if (cloakUv[i].y >= PinnedV)
                continue;
            freeVerts.Add(cloakVerts[i]);
            freeTop = Mathf.Max(freeTop, cloakVerts[i].y);
        }

        List<float> bodyGaps = new List<float>();
        for (int i = 0; i < bodyWorld.Length; i += 2)
        {
            if (bodyWorld[i].y > freeTop || !WithinCloakReach(bodyWorld[i], freeVerts))
                continue;
            bodyGaps.Add(GapToCapsules(bodyWorld[i], capsules));
        }

        int freeInside = 0;
        float freeDeepest = 0f;
        foreach (float g in freeGaps)
        {
            if (g >= 0f)
                continue;
            freeInside++;
            freeDeepest = Mathf.Max(freeDeepest, -g);
        }

        float bodyP95 = bodyGaps.Count > 0 ? Percentile(bodyGaps, 0.95f) : 0f;
        float bodyP50 = bodyGaps.Count > 0 ? Percentile(bodyGaps, 0.50f) : 0f;
        Debug.Log(string.Format(
            "SorceressCloakBuilder: 캡슐 {0}개 · 몸 표면이 캡슐 밖으로 나온 양 p50 {1:F3} p95 {2:F3} m " +
            "(망토 사정권 {3}점) · 캡슐 안에서 시작하는 자유 정점 {4}/{5} (최대 {6:F3} m) · 고정 정점 {7}",
            capsules.Count, bodyP50, bodyP95, bodyGaps.Count,
            freeInside, freeGaps.Count, freeDeepest, pinnedInside));

        // 고정 정점은 못 움직인다 — 캡슐 안에 갇히면 영원히 밀려나지 못하고 떤다.
        if (pinnedInside > 0)
        {
            Debug.LogError(string.Format(
                "SorceressCloakBuilder: <b>고정</b> 정점 {0}개가 캡슐 안에 있다 (최대 {1:F3} m) — " +
                "핀은 움직일 수 없어 캡슐과 영원히 싸운다.", pinnedInside, pinnedDeepest));
        }

        // 자유 정점은 solver 가 첫 프레임에 밀어낸다. 반경을 푸는 예산은 캡슐마다 1% 지만
        // 캡슐이 12개라 합집합은 그보다 크다 — 여기서 보는 것은 합집합이므로 별도 한도를 쓴다.
        if (freeInside > freeGaps.Count * ClothOverlapGate || freeDeepest > ClothOverlapDepthGate)
        {
            Debug.LogError(string.Format(
                "SorceressCloakBuilder: 자유 정점 {0}개가 캡슐 안에서 시작한다 (최대 {1:F3} m) — " +
                "한도({2:P0} · {3:F3} m)를 넘었다. 캡슐이 정지 형상을 밀어내 실루엣이 부푼다.",
                freeInside, freeDeepest, ClothOverlapGate, ClothOverlapDepthGate));
        }

        // <b>이 게이트가 원래 결함을 잡는다.</b> 몸 표면이 캡슐 밖으로 나온 두께가 곧
        // 몸이 천을 통과하는 두께다. 실측: 고치기 전 p95 0.047 m → 고친 뒤 0.029 m.
        if (bodyP95 > BodyExposureGate)
        {
            Debug.LogError(string.Format(
                "SorceressCloakBuilder: 망토 사정권 몸 표면의 5%가 캡슐 밖 {0:F3} m 에 있다 — " +
                "그 두께만큼 몸이 천을 통과한다. 덮이지 않은 본을 확인할 것.", bodyP95));
        }
    }

    /// <summary>점에서 가장 가까운 캡슐 표면까지의 거리. 음수면 캡슐 안이다.</summary>
    static float GapToCapsules(Vector3 point, List<CapsuleCollider> capsules)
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
            float d = DistanceToSegment(a, b, point) - cc.radius;
            if (d < best)
                best = d;
        }
        return best;
    }

    /// <summary>정지 형상에서 이만큼 안쪽이면 움직일 때 천이 눌리는 몸이다 — 손 한 뼘.</summary>
    const float CloakReach = 0.15f;

    static bool WithinCloakReach(Vector3 point, List<Vector3> freeCloakVerts)
    {
        float reach2 = CloakReach * CloakReach;
        for (int i = 0; i < freeCloakVerts.Count; i += 3)
        {
            if ((freeCloakVerts[i] - point).sqrMagnitude <= reach2)
                return true;
        }
        return false;
    }

    /// <summary>몸 메시(본이 여럿인 쪽). 망토 세 부품은 모두 본이 하나다.</summary>
    static SkinnedMeshRenderer FindBodyRenderer(GameObject root)
    {
        foreach (SkinnedMeshRenderer smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (smr.sharedMesh != null && smr.bones != null && smr.bones.Length > 1)
                return smr;
        }
        return null;
    }

    /// <summary>바인드 자세의 몸 정점을 월드 좌표로 편다. bindpose 가 메시 스케일 100 을 함께 푼다.</summary>
    static Vector3[] BindPoseWorldVertices(SkinnedMeshRenderer smr)
    {
        Mesh mesh = smr.sharedMesh;
        Transform[] bones = smr.bones;
        Matrix4x4[] bind = mesh.bindposes;
        BoneWeight[] weights = mesh.boneWeights;
        Vector3[] verts = mesh.vertices;

        Matrix4x4[] skin = new Matrix4x4[bones.Length];
        for (int i = 0; i < bones.Length; i++)
            skin[i] = bones[i].localToWorldMatrix * bind[i];

        Vector3[] world = new Vector3[verts.Length];
        for (int i = 0; i < verts.Length; i++)
        {
            BoneWeight w = weights[i];
            Vector3 p = skin[w.boneIndex0].MultiplyPoint3x4(verts[i]) * w.weight0;
            if (w.weight1 > 0f) p += skin[w.boneIndex1].MultiplyPoint3x4(verts[i]) * w.weight1;
            if (w.weight2 > 0f) p += skin[w.boneIndex2].MultiplyPoint3x4(verts[i]) * w.weight2;
            if (w.weight3 > 0f) p += skin[w.boneIndex3].MultiplyPoint3x4(verts[i]) * w.weight3;
            world[i] = p;
        }
        return world;
    }

    static float BoneWeightOf(BoneWeight w, int boneIndex)
    {
        float total = 0f;
        if (w.boneIndex0 == boneIndex) total += w.weight0;
        if (w.boneIndex1 == boneIndex) total += w.weight1;
        if (w.boneIndex2 == boneIndex) total += w.weight2;
        if (w.boneIndex3 == boneIndex) total += w.weight3;
        return total;
    }

    static float DistanceToSegment(Vector3 a, Vector3 b, Vector3 p)
    {
        Vector3 ab = b - a;
        float len2 = ab.sqrMagnitude;
        float u = len2 < 1e-8f ? 0f : Mathf.Clamp01(Vector3.Dot(p - a, ab) / len2);
        return Vector3.Distance(p, a + ab * u);
    }

    /// <summary>정렬해서 백분위를 읽는다. 인자 리스트는 정렬된다.</summary>
    static float Percentile(List<float> values, float fraction)
    {
        values.Sort();
        int index = Mathf.Clamp(Mathf.RoundToInt((values.Count - 1) * fraction), 0, values.Count - 1);
        return values[index];
    }

    /// <summary>
    /// 본을 따라 캡슐 콜라이더를 세운다. 축은 자식 본 방향에서, 덮을 구간은
    /// <see cref="FitSegment"/> 가 잰 <c>uMin~uMax</c> 에서 읽는다.
    ///
    /// <para><see cref="CapsuleCollider"/> 는 축을 로컬 X/Y/Z 중 하나로만 잡을 수 있어
    /// 본→자식 방향에서 가장 큰 성분을 쓴다. mixamo 본은 로컬 Y 가 본을 따라 있어 오차가
    /// 거의 없고, 남는 오차는 캡슐이 축 방향으로 <b>조금 길어지는</b> 쪽이라 커버리지에는
    /// 안전한 방향이다.</para>
    /// </summary>
    static CapsuleCollider BoneCapsule(
        Transform bone, Transform child, float radius, float uMin, float uMax)
    {
        if (bone == null || child == null)
            return null;

        CapsuleCollider capsule = bone.GetComponent<CapsuleCollider>();
        if (capsule == null)
            capsule = bone.gameObject.AddComponent<CapsuleCollider>();

        Vector3 local = bone.InverseTransformPoint(child.position);
        int direction = 0;
        float abs = Mathf.Abs(local.x);
        if (Mathf.Abs(local.y) > abs) { direction = 1; abs = Mathf.Abs(local.y); }
        if (Mathf.Abs(local.z) > abs) { direction = 2; }

        Vector3 a = local * uMin;
        Vector3 b = local * uMax;

        capsule.direction = direction;
        capsule.center = (a + b) * 0.5f;
        capsule.height = (b - a).magnitude + radius * 2f;
        capsule.radius = radius;

        // <b>이 캡슐은 천을 밀기 위한 것이지 게임플레이 지오메트리가 아니다.</b> 본은 layer 0
        // (Default)인데 플레이어 루트만 layer 7 이라, 캡슐을 그냥 두면 "플레이어를 빼고 쏘는"
        // 질의에 <b>플레이어의 팔다리가 걸린다</b>. 실제로 파이어볼트가 그렇게 죽었다 —
        // 투사체는 오른손 앞 0.08 m 에서 반경 0.14 로 태어나는데 ForeArm(0.044)·UpLeg(0.107)
        // 캡슐과 처음부터 겹쳐(거리 0.000) 스폰과 동시에 Impact 했다.
        // Cloth 는 이 배열을 직접 읽으므로 트리거 여부를 보지 않고(실측: 다리 관통 0.67 vs 0.74,
        // 노이즈 범위), 프로젝트의 물리 질의 22곳은 전부 QueryTriggerInteraction.Ignore 다.
        capsule.isTrigger = true;
        return capsule;
    }

    /// <summary>
    /// 직조 detail 을 <see cref="DetailTileMetres"/> 크기로 깔려면 UV 를 몇 번 반복해야 하는지
    /// 시뮬 메시에서 잰다. 간선을 u 쪽/v 쪽으로 갈라 "UV 1 단위가 몇 m 인가"를 구한다.
    /// </summary>
    static Vector2 MeasureDetailTiling(CloakSimData cloak)
    {
        double sumU = 0, countU = 0, sumV = 0, countV = 0;
        for (int i = 0; i < cloak.triangles.Length; i += 3)
        {
            for (int k = 0; k < 3; k++)
            {
                int a = cloak.triangles[i + k];
                int b = cloak.triangles[i + (k + 1) % 3];
                Vector3 pa = new Vector3(cloak.vertices[a * 3], cloak.vertices[a * 3 + 1], cloak.vertices[a * 3 + 2]);
                Vector3 pb = new Vector3(cloak.vertices[b * 3], cloak.vertices[b * 3 + 1], cloak.vertices[b * 3 + 2]);
                float span = (pb - pa).magnitude;
                if (span < 1e-6f)
                    continue;

                float du = Mathf.Abs(cloak.uvs[b * 2] - cloak.uvs[a * 2]);
                float dv = Mathf.Abs(cloak.uvs[b * 2 + 1] - cloak.uvs[a * 2 + 1]);
                // 대각선 간선은 어느 축의 척도도 못 준다 — 한쪽으로 확실히 기운 것만 쓴다
                if (du > dv * 6f && du > 1e-5f) { sumU += span / du; countU++; }
                else if (dv > du * 6f && dv > 1e-5f) { sumV += span / dv; countV++; }
            }
        }

        if (countU < 10 || countV < 10)
        {
            Debug.LogWarning("SorceressCloakBuilder: UV 척도를 재지 못해 detail 타일링을 1 로 둔다.");
            return Vector2.one;
        }

        Vector2 tiling = new Vector2(
            Mathf.Round((float)(sumU / countU) / DetailTileMetres),
            Mathf.Round((float)(sumV / countV) / DetailTileMetres));
        Debug.Log(string.Format(
            "SorceressCloakBuilder: UV 1 단위 = {0:F3} x {1:F3} m · {2:F0} mm 타일 -> detail 타일링 {3}",
            sumU / countU, sumV / countV, DetailTileMetres * 1000f, tiling));
        return tiling;
    }

    static Material BuildCloakMaterial(CloakSimData cloak)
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
        Vector2 tiling = MeasureDetailTiling(cloak);
        material.SetTextureScale("_DetailAlbedoMap", tiling);   // URP 는 이 _ST 를 공유한다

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
