using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 소서리스의 찢긴 스커트를 <b>Blender cloth 시뮬 결과에서</b> 조립하고 Unity
/// <see cref="Cloth"/> 로 런타임 물리를 붙인다.
///
/// <para><b>왜 생성 메시를 그대로 쓰지 않는가 (측정).</b> Meshy 출력은 한 덩어리가 아니라
/// 조각들이다 — 원본 GLB 가 128 shell · 열린 모서리 16,938, 감량 후에도 166 shell 이다.
/// 스키닝은 정점마다 본과 가중치만 있으면 되므로 이것이 문제가 안 되지만, Cloth 는
/// <b>메시의 edge 에서 distance·bending constraint 를 만든다.</b> 조각난 메시를 먹이면
/// constraint 섬이 조각 수만큼 생겨 서로를 붙잡지 못하고 파편이 따로 떤다. 그래서 시뮬레이션
/// 대상은 <b>단일 shell · 균일 격자</b>여야 한다.</para>
///
/// <para><b>형상을 절차 생성에서 시뮬로 옮긴 이유 (2026-08-02).</b> 예전 판은 두께 0 의 평면
/// 리본 12장이었고, 주름은 텍스처에 그린 세로 그라디언트가 전부였다. 옆에서 보면 종잇장이고
/// 스트립 사이로 반바지가 그대로 보였다. <b>천으로 안 읽히는 원인은 음영이 아니라 형태다</b> —
/// 주름이 지오메트리로 없으면 어떤 조명에서도 평면으로 렌더된다. 그래서 형상은
/// <c>skirt_sim.py</c>(Blender cloth)가 굽고, 여기서는 <b>조립만</b> 한다.</para>
///
/// <para><b>왜 FBX 가 아니라 JSON 인가.</b> 시뮬 결과를 FBX 로 내보냈더니 Unity 에
/// <b>1/100 스케일 · Z-up</b> 으로 들어왔다 — ASSET_PIPELINE 규칙 17 이 경고하는 축·단위
/// 사고 그대로다. 좌표를 Unity 좌표계로 <b>변환해서 직접 적는</b> 경로에는 importer 의 숨은
/// 변환이 개입할 여지가 없다. 아래 <see cref="SkirtSimData"/> 가 그 계약이고,
/// <c>GateAgainstBody</c> 가 매 실행 대조한다.</para>
///
/// <para>다크나이트 프리팹의 Cloth 2개와 같은 구성이다 — solver 60 Hz(WebGL), 본에 붙인
/// capsule collider, 정점별 maxDistance. 다만 계수를 팩에서 받아오는 대신 여기서 계산한다.</para>
/// </summary>
public static class SorceressSkirtBuilder
{
    const string ModelPath =
        "Assets/Characters/Sorceress/Models/Default/SKM_Sorceress.fbx";
    const string BodyMaterialPath =
        "Assets/Characters/Sorceress/Materials/Default/M_Sorceress_Body.mat";
    const string SkirtMeshPath =
        "Assets/Characters/Sorceress/Models/Default/SM_Sorceress_Skirt.asset";
    const string SkirtMaterialPath =
        "Assets/Characters/Sorceress/Materials/Default/M_Sorceress_Skirt.mat";
    const string SkirtTexturePath =
        "Assets/Characters/Sorceress/Textures/Default/T_Sorceress_Skirt_D.png";
    const string PrefabPath =
        "Assets/Characters/Sorceress/Prefabs/Default/SorceressVisual.prefab";

    /// <summary>Blender cloth 시뮬 산출물. <c>Assets/Characters/Sorceress/Editor/skirt_sim.py</c> 가 만든다.</summary>
    const string SimDataPath =
        "Assets/Characters/Sorceress/Models/Default/SM_Sorceress_Skirt_Sim.json";

    /// <summary>시뮬이 잰 허리 높이와 Unity 가 잰 것의 허용 오차. 넘으면 데이터가 낡았다는 뜻이다.</summary>
    const float SimGateTolerance = 0.003f;

    const string HipsBone = "mixamorig:Hips";
    const string SpineBone = "mixamorig:Spine";
    const string LeftUpLegBone = "mixamorig:LeftUpLeg";
    const string RightUpLegBone = "mixamorig:RightUpLeg";
    const string LeftLegBone = "mixamorig:LeftLeg";
    const string RightLegBone = "mixamorig:RightLeg";

    // ── 형상 ────────────────────────────────────────────────────────────────
    // <b>형상 파라미터는 여기 없다.</b> 스트립 폭·길이·테이퍼·주름은 전부
    // <c>Assets/Characters/Sorceress/Editor/skirt_sim.py</c> 가 갖는다 — 형상을 정하는
    // 것이 cloth 시뮬이므로, 숫자가 시뮬과 떨어져 있으면 둘이 조용히 어긋난다.
    // 여기 남는 것은 <b>Unity 쪽 조립에만 쓰는</b> 값뿐이다.
    const float BeltAboveHips = 0.035f;   // Hips 본 기준 벨트 윗단 높이 — 시뮬과 같은 값이어야 한다
    const int RandomSeed = 20260801;      // 절차 텍스처의 고정 시드 — 재실행이 같은 그림을 낸다

    // ── 절차 텍스처 — 단색 평면이 "색종이"로 보이는 가장 큰 원인이다 ────────
    const int SkirtTextureSize = 256;
    const float ShadowUnderBelt = 0.62f;  // 벨트 바로 아래 접촉 그림자 밝기
    const float TipFade = 0.82f;          // 끝단이 닳아 옅어지는 정도
    const float EdgeDarken = 0.66f;       // 스트립 좌우 가장자리 밝기
    // 주름이 지오메트리로 생긴 뒤로는 <b>그림에 또 그리면 이중</b>이 된다. 예전 판(0.13)은
    // 평면 리본을 천처럼 보이게 하려던 값이라 지금은 과하다.
    const float FoldDepth = 0.045f;       // 세로 주름 음영 세기
    const float WeaveNoise = 0.055f;      // 직조 노이즈 세기

    // ── Cloth ──────────────────────────────────────────────────────────────
    const float WebGLClothSolverFrequency = 60f;   // 다크나이트와 같은 값
    /// <summary>밴드 윗단에서 이 깊이까지를 완전히 고정한다. solidify 로 겹친 안쪽 면도 함께 잡힌다.</summary>
    const float PinnedBandDepth = 0.006f;
    const float BandBottomMaxDistance = 0.010f;
    const float TipMaxDistance = 0.22f;
    const float MaxDistanceCurve = 1.4f;           // 1 보다 크면 허리 쪽이 더 뻣뻣해진다
    const float ThighColliderRadius = 0.085f;
    const float PelvisColliderRadius = 0.115f;

    // ── UV — 몸 텍스처의 천 영역을 재사용한다 ──────────────────────────────
    // 벨트 높이에서 뽑으면 갈색 가죽에 떨어진다(첫 판이 그랬다). 벨트 *아래* 반바지
    // 구간에서 뽑고, 후보 중 주변 픽셀이 가장 균일한 자리를 고른다 — 이음매나 경계에
    // 걸리면 스커트에 엉뚱한 무늬가 박힌다.
    const float UvSampleBelowBelt = 0.03f;   // 벨트 아랫단에서 이만큼 더 내려간 지점부터
    const float UvSampleDepth = 0.12f;       // 그 아래로 이 구간을 표본으로 쓴다
    const float UvPatchSize = 0.010f;
    const int UvPatchProbe = 5;              // 후보마다 5x5 로 균일도를 본다

    [MenuItem("Tools/NAN2026/Characters/Build Sorceress Skirt")]
    public static void Build()
    {
        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (model == null)
        {
            Debug.LogError(
                "SorceressSkirtBuilder: 모델을 찾지 못했다 — " + ModelPath);
            return;
        }

        // 열려 있는 씬을 건드리지 않는다 — 다른 사람이 씬을 편집 중일 수 있고,
        // 전투 씬 가드는 in-memory 씬을 baseline 과 대조하므로 임시 오브젝트도 노이즈가 된다.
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
        SkinnedMeshRenderer body = root.GetComponentInChildren<SkinnedMeshRenderer>();
        if (body == null)
        {
            Debug.LogError("SorceressSkirtBuilder: 몸 SkinnedMeshRenderer 가 없다.");
            return;
        }

        Transform hips = FindBone(root.transform, HipsBone);
        Transform spine = FindBone(root.transform, SpineBone);
        Transform leftUpLeg = FindBone(root.transform, LeftUpLegBone);
        Transform rightUpLeg = FindBone(root.transform, RightUpLegBone);
        Transform leftLeg = FindBone(root.transform, LeftLegBone);
        Transform rightLeg = FindBone(root.transform, RightLegBone);
        if (hips == null || spine == null ||
            leftUpLeg == null || rightUpLeg == null ||
            leftLeg == null || rightLeg == null)
        {
            Debug.LogError(
                "SorceressSkirtBuilder: mixamorig 본을 찾지 못했다. " +
                "Standard Skeleton(65본) 으로 리깅했는지 확인할 것.");
            return;
        }

        // 몸을 reference pose 그대로 구워 월드 좌표를 얻는다.
        //
        // <b>스케일 규약은 실측으로 정했다 (2026-08-01).</b> 이 프로젝트의 Mixamo FBX 는
        // Mesh_0 가 lossyScale 100 · 회전 (270,0,0) 으로 들어온다. 그 위에서 재면:
        //   BakeMesh(useScale:false) + TRS(pos, rot, 1)   -> 1.707 x 1.800 x 0.286 m  (맞다)
        //   BakeMesh(useScale:false) + localToWorldMatrix -> 170.7 x 180.0 x 28.6 m   (100배)
        //   BakeMesh(useScale:true)  + localToWorldMatrix -> 1.707 x 1.800 x 0.286 m  (맞다)
        // 즉 useScale:false 는 이미 미터 단위로 구워 주므로 스케일을 다시 곱하면 안 되고,
        // 회전만 통과시켜야 한다. 아래 높이 검사가 이 조합이 틀어지면 즉시 잡는다.
        Mesh baked = new Mesh();
        body.BakeMesh(baked, false);
        Vector3[] localVerts = baked.vertices;
        Vector2[] bodyUvs = baked.uv;
        Matrix4x4 toWorld = Matrix4x4.TRS(
            body.transform.position, body.transform.rotation, Vector3.one);
        Vector3[] worldVerts = new Vector3[localVerts.Length];
        float minY = float.MaxValue;
        float maxY = float.MinValue;
        for (int i = 0; i < localVerts.Length; i++)
        {
            Vector3 w = toWorld.MultiplyPoint3x4(localVerts[i]);
            worldVerts[i] = w;
            minY = Mathf.Min(minY, w.y);
            maxY = Mathf.Max(maxY, w.y);
        }

        float measuredHeight = maxY - minY;
        if (measuredHeight < 1.4f || measuredHeight > 2.3f)
        {
            Debug.LogError(string.Format(
                "SorceressSkirtBuilder: 구운 몸 높이가 {0:F3} m 다 — 단위가 어긋났다. " +
                "BakeMesh 의 useScale 과 적용 행렬 조합을 확인할 것.", measuredHeight));
            return;
        }

        float beltTopY = hips.position.y + BeltAboveHips;

        SkirtSimData sim = LoadSimData();
        if (sim == null)
            return;
        if (!GateAgainstBody(sim, hips, beltTopY))
            return;

        float beltBottomY = sim.beltBottomY;
        Vector3 axis = new Vector3(sim.axisX, 0f, sim.axisZ);

        Material bodyMaterial = body.sharedMaterial;
        Texture2D readable = LoadReadableCopy(
            bodyMaterial != null && bodyMaterial.HasProperty("_BaseMap")
                ? bodyMaterial.GetTexture("_BaseMap")
                : null);
        Color patchColour;
        Vector2 uvCentre = FindClothUv(
            worldVerts, bodyUvs,
            beltBottomY - UvSampleBelowBelt - UvSampleDepth,
            beltBottomY - UvSampleBelowBelt,
            readable, out patchColour);
        if (readable != null)
            Object.DestroyImmediate(readable);

        Mesh skirt = BuildMeshFromSim(sim);
        skirt.name = "SM_Sorceress_Skirt";

        // <b>winding 이 법선과 맞는지</b> 수치로 확인한다. 눈으로 보면 "어둡다"까지만 알 수
        // 있고 그것이 조명 탓인지 winding 탓인지 갈리지 않는다.
        //
        // <para>예전 판은 "법선이 바깥(반경 방향)을 보는가"로 쟀는데, 그것은 <b>두께 없는
        // 단층 메시</b>의 기준이다. solidify 로 안쪽 면이 생긴 지금은 안쪽 법선이 설계상
        // 안을 보므로 평균이 0 근처에서 상쇄되고, 정상 메시도 실패로 찍힌다 (실제로 그렇게
        // 찍혔다: 평균 dot -0.010). 껍질 모양과 무관한 기준으로 바꾼다 — 삼각형 winding 이
        // 만든 면 법선이 그 삼각형의 정점 법선과 같은 쪽을 보는가.</para>
        float windingAgreement = WindingAgreement(skirt);
        if (windingAgreement < 0.5f)
        {
            Debug.LogError(string.Format(
                "SorceressSkirtBuilder: 삼각형 winding 이 법선과 어긋난다 (일치도 {0:F3}). " +
                "skirt_sim.py 의 winding 변환을 확인할 것 — 뒤집히면 천이 검게 렌더된다.",
                windingAgreement));
            return;
        }

        GameObject skirtGo = new GameObject("Skirt");
        skirtGo.transform.SetParent(root.transform, false);

        SkinnedMeshRenderer smr = skirtGo.AddComponent<SkinnedMeshRenderer>();
        smr.bones = new[] { hips };
        smr.rootBone = hips;
        Matrix4x4 bindpose = hips.worldToLocalMatrix * skirtGo.transform.localToWorldMatrix;
        skirt.bindposes = new[] { bindpose };
        BoneWeight[] weights = new BoneWeight[skirt.vertexCount];
        for (int i = 0; i < weights.Length; i++)
            weights[i] = new BoneWeight { boneIndex0 = 0, weight0 = 1f };
        skirt.boneWeights = weights;
        skirt.RecalculateBounds();

        SaveAsset(skirt, SkirtMeshPath);
        smr.sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(SkirtMeshPath);
        smr.updateWhenOffscreen = true;
        smr.sharedMaterial = BuildSkirtMaterial(patchColour);

        Cloth cloth = skirtGo.AddComponent<Cloth>();
        ConfigureCloth(cloth, smr.sharedMesh,
            AddBoneCapsule(leftUpLeg, leftLeg, ThighColliderRadius),
            AddBoneCapsule(rightUpLeg, rightLeg, ThighColliderRadius),
            AddBoneCapsule(hips, spine, PelvisColliderRadius));

        SorceressRuntimeSetup.Configure(root);

        System.IO.Directory.CreateDirectory(
            System.IO.Path.GetDirectoryName(PrefabPath));
        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        AssetDatabase.SaveAssets();

        Debug.Log(string.Format(
            "SorceressSkirtBuilder: 스커트 {0} verts / {1} tris (Cloth 가 정점마다 시뮬한다) · " +
            "몸 높이 {2:F3} m · 벨트 y={3:F3} m · 허리 반경 {4:F3}~{5:F3} m · " +
            "UV ({6:F3}, {7:F3}) 패치색 RGB({8:F2}, {9:F2}, {10:F2}) · " +
            "winding 일치도 {11:F2} -> {12}",
            skirt.vertexCount, skirt.triangles.Length / 3, measuredHeight, beltTopY,
            sim.radiusMin, sim.radiusMax, uvCentre.x, uvCentre.y,
            patchColour.r, patchColour.g, patchColour.b, windingAgreement, PrefabPath));
    }

    /// <summary>
    /// Blender cloth 시뮬 산출물(JSON)을 읽는다.
    ///
    /// <para>좌표는 <b>이미 Unity 좌표계</b>다 — <c>skirt_sim.py</c> 가
    /// <c>unity(x,y,z) = blender(x,z,-y)</c> 로 변환해서 적는다. 그 매핑은 추정이 아니라
    /// 같은 FBX 의 <c>mixamorig:Hips</c> 를 양쪽에서 재서 확인한 값이다.</para>
    /// </summary>
    static SkirtSimData LoadSimData()
    {
        TextAsset json = AssetDatabase.LoadAssetAtPath<TextAsset>(SimDataPath);
        if (json == null)
        {
            Debug.LogError(
                "SorceressSkirtBuilder: 시뮬 데이터가 없다 — " + SimDataPath +
                "\nBlender 로 다시 구울 것: blender --background --python " +
                "Assets/Characters/Sorceress/Editor/skirt_sim.py -- " +
                "<SKM_Sorceress.fbx> <출력폴더> 70");
            return null;
        }

        SkirtSimData data = JsonUtility.FromJson<SkirtSimData>(json.text);
        if (data == null || data.vertices == null || data.vertices.Length == 0 ||
            data.triangles == null || data.triangles.Length == 0)
        {
            Debug.LogError("SorceressSkirtBuilder: 시뮬 데이터를 파싱하지 못했다 — " + SimDataPath);
            return null;
        }

        if (data.vertices.Length % 3 != 0 || data.normals.Length != data.vertices.Length ||
            data.uvs.Length / 2 != data.vertices.Length / 3 || data.triangles.Length % 3 != 0)
        {
            Debug.LogError(string.Format(
                "SorceressSkirtBuilder: 시뮬 데이터 길이가 어긋난다 — " +
                "vertices={0} normals={1} uvs={2} triangles={3}",
                data.vertices.Length, data.normals.Length, data.uvs.Length,
                data.triangles.Length));
            return null;
        }

        return data;
    }

    /// <summary>
    /// 시뮬이 잰 허리 위치를 <b>지금 씬의 몸</b>과 대조한다.
    ///
    /// <para>모델이 바뀌었는데 JSON 을 다시 굽지 않으면 스커트가 허공이나 몸 속에 생긴다.
    /// 그 실패는 조용하고(에러 없이 프리팹이 저장된다) 눈으로만 보이므로 여기서 막는다.</para>
    /// </summary>
    static bool GateAgainstBody(SkirtSimData sim, Transform hips, float beltTopY)
    {
        float dHips = Mathf.Abs(sim.hipsY - hips.position.y);
        float dBelt = Mathf.Abs(sim.beltTopY - beltTopY);
        float dAxis = Vector2.Distance(
            new Vector2(sim.axisX, sim.axisZ),
            new Vector2(hips.position.x, hips.position.z));

        if (dHips <= SimGateTolerance && dBelt <= SimGateTolerance &&
            dAxis <= SimGateTolerance)
            return true;

        Debug.LogError(string.Format(
            "SorceressSkirtBuilder: 시뮬 데이터가 지금 몸과 안 맞는다 (허용 {0:F3} m) — " +
            "hips Δ{1:F4} · 벨트 Δ{2:F4} · 축 Δ{3:F4}. " +
            "모델이 바뀌었으면 skirt_sim.py 를 다시 돌릴 것.",
            SimGateTolerance, dHips, dBelt, dAxis));
        return false;
    }

    /// <summary>
    /// 삼각형 winding 이 만든 면 법선과 그 삼각형의 정점 법선이 같은 쪽을 보는 비율.
    /// 1 에 가까우면 정상, 0 에 가까우면 winding 이 뒤집힌 것이다. 껍질이 열렸든 닫혔든,
    /// 두께가 있든 없든 성립하는 기준이라 solidify 여부에 흔들리지 않는다.
    /// </summary>
    static float WindingAgreement(Mesh mesh)
    {
        Vector3[] verts = mesh.vertices;
        Vector3[] normals = mesh.normals;
        int[] tris = mesh.triangles;
        int agree = 0;
        int counted = 0;
        for (int i = 0; i < tris.Length; i += 3)
        {
            Vector3 a = verts[tris[i]];
            Vector3 b = verts[tris[i + 1]];
            Vector3 c = verts[tris[i + 2]];
            Vector3 faceNormal = Vector3.Cross(b - a, c - a);
            if (faceNormal.sqrMagnitude < 1e-12f)
                continue;

            Vector3 vertexNormal =
                normals[tris[i]] + normals[tris[i + 1]] + normals[tris[i + 2]];
            counted++;
            if (Vector3.Dot(faceNormal.normalized, vertexNormal.normalized) > 0f)
                agree++;
        }

        return counted == 0 ? 0f : (float)agree / counted;
    }

    /// <summary>평탄 배열을 <see cref="Mesh"/> 로 조립한다. 법선은 시뮬 것을 쓴다 — 다시 계산하면 주름이 뭉갠다.</summary>
    static Mesh BuildMeshFromSim(SkirtSimData sim)
    {
        int count = sim.vertices.Length / 3;
        Vector3[] verts = new Vector3[count];
        Vector3[] normals = new Vector3[count];
        Vector2[] uvs = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            verts[i] = new Vector3(
                sim.vertices[i * 3], sim.vertices[i * 3 + 1], sim.vertices[i * 3 + 2]);
            normals[i] = new Vector3(
                sim.normals[i * 3], sim.normals[i * 3 + 1], sim.normals[i * 3 + 2]);
            uvs[i] = new Vector2(sim.uvs[i * 2], sim.uvs[i * 2 + 1]);
        }

        Mesh mesh = new Mesh();
        mesh.SetVertices(new List<Vector3>(verts));
        mesh.SetNormals(new List<Vector3>(normals));
        mesh.SetUVs(0, new List<Vector2>(uvs));
        mesh.SetTriangles(sim.triangles, 0);
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>
    /// <c>skirt_sim.py</c> 와의 계약. <see cref="JsonUtility"/> 는 중첩 배열을 못 읽으므로
    /// 좌표는 전부 평탄 배열이다 (vertices = x,y,z,x,y,z…).
    /// </summary>
    [System.Serializable]
    sealed class SkirtSimData
    {
        public string source;
        public string axisMap;
        public float beltTopY;
        public float beltBottomY;
        public float hipsY;
        public float axisX;
        public float axisZ;
        public float radiusMin;
        public float radiusMax;
        public float[] vertices;
        public float[] normals;
        public float[] uvs;
        public int[] triangles;
    }

    /// <summary>
    /// 스커트가 쓸 UV 자리를 고른다. 벨트 아래(반바지 천) 정점들의 UV 를 후보로 놓고,
    /// 각 후보 주변을 텍스처에서 실제로 읽어 <b>가장 균일한 자리</b>를 고른다.
    /// 균일도로 고르는 이유는 UV 섬 경계나 이음매에 걸리면 스커트에 엉뚱한 무늬가 박히기 때문이다.
    /// 고른 자리의 평균 색은 호출부가 로그로 남긴다 — 색이 틀리면 그 줄에서 바로 드러난다.
    /// </summary>
    static Vector2 FindClothUv(
        Vector3[] worldVerts, Vector2[] uvs, float yMin, float yMax,
        Texture2D readable, out Color patchColour)
    {
        patchColour = Color.magenta;
        if (uvs == null || uvs.Length != worldVerts.Length)
            return new Vector2(0.5f, 0.5f);

        List<Vector2> candidates = new List<Vector2>();
        for (int i = 0; i < worldVerts.Length; i++)
        {
            if (worldVerts[i].y >= yMin && worldVerts[i].y <= yMax)
                candidates.Add(uvs[i]);
        }

        if (candidates.Count == 0)
            return new Vector2(0.5f, 0.5f);

        if (readable == null)
            return candidates[candidates.Count / 2];

        // 분산만으로 고르면 천의 <b>그림자진 곳</b>이 이긴다 — 첫 판이 RGB(0.22,0.00,0.23) 로
        // 거의 검게 나왔다. 균일한 후보들만 남긴 뒤 그중 가장 밝은 자리를 쓴다.
        List<Vector2> uvsKept = new List<Vector2>();
        List<float> variances = new List<float>();
        List<Color> means = new List<Color>();
        int step = Mathf.Max(1, candidates.Count / 400);
        for (int i = 0; i < candidates.Count; i += step)
        {
            Vector2 uv = candidates[i];
            Color mean = Color.black;
            int taken = 0;
            Color[] samples = new Color[UvPatchProbe * UvPatchProbe];
            for (int x = 0; x < UvPatchProbe; x++)
            {
                for (int y = 0; y < UvPatchProbe; y++)
                {
                    float fx = uv.x + ((float)x / (UvPatchProbe - 1) - 0.5f) * UvPatchSize;
                    float fy = uv.y + ((float)y / (UvPatchProbe - 1) - 0.5f) * UvPatchSize;
                    Color c = readable.GetPixelBilinear(fx, fy);
                    samples[taken++] = c;
                    mean += c;
                }
            }

            mean /= taken;
            float variance = 0f;
            for (int s = 0; s < taken; s++)
            {
                variance += (samples[s].r - mean.r) * (samples[s].r - mean.r)
                          + (samples[s].g - mean.g) * (samples[s].g - mean.g)
                          + (samples[s].b - mean.b) * (samples[s].b - mean.b);
            }

            variance /= taken;
            uvsKept.Add(uv);
            variances.Add(variance);
            means.Add(mean);
        }

        if (uvsKept.Count == 0)
            return candidates[candidates.Count / 2];

        float minVariance = float.MaxValue;
        for (int i = 0; i < variances.Count; i++)
            minVariance = Mathf.Min(minVariance, variances[i]);

        float uniformEnough = Mathf.Max(minVariance * 4f, 1e-5f);
        float bestLuminance = -1f;
        Vector2 best = uvsKept[0];
        patchColour = means[0];
        for (int i = 0; i < uvsKept.Count; i++)
        {
            if (variances[i] > uniformEnough)
                continue;

            Color c = means[i];
            float luminance = c.r * 0.2126f + c.g * 0.7152f + c.b * 0.0722f;
            if (luminance <= bestLuminance)
                continue;

            bestLuminance = luminance;
            best = uvsKept[i];
            patchColour = c;
        }

        return best;
    }

    /// <summary>
    /// import 설정을 건드리지 않고 텍스처를 읽을 수 있게 만든다 — 원본 PNG 를 그대로 디코드한다.
    /// (에셋의 <c>isReadable</c> 을 켜면 프로젝트 설정이 바뀌고 재임포트가 두 번 돈다.)
    /// </summary>
    static Texture2D LoadReadableCopy(Texture texture)
    {
        if (texture == null)
            return null;

        string path = AssetDatabase.GetAssetPath(texture);
        if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path))
            return null;

        Texture2D copy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        return copy.LoadImage(System.IO.File.ReadAllBytes(path)) ? copy : null;
    }

    /// <summary>
    /// Unity <see cref="Cloth"/> 를 설정한다.
    ///
    /// <para><b>고정은 인덱스가 아니라 높이로 판정한다.</b> 예전 판은 "앞 <c>segments</c> 개가
    /// 밴드 윗줄"이라는 생성 순서를 전제했는데, 형상이 Blender 시뮬로 옮겨가면서 그 순서가
    /// 사라졌다. 순서를 믿으면 엉뚱한 정점이 고정되고 <b>스커트가 통째로 흘러내린다</b> —
    /// 에러 없이. 높이로 잡으면 solidify 로 안팎이 겹쳐도 윗줄 두 겹이 함께 고정된다.</para>
    /// </summary>
    static void ConfigureCloth(
        Cloth cloth, Mesh mesh, params CapsuleCollider[] colliders)
    {
        cloth.clothSolverFrequency = WebGLClothSolverFrequency;
        cloth.useGravity = true;
        cloth.damping = 0.35f;
        cloth.stretchingStiffness = 1f;
        cloth.bendingStiffness = 0.45f;
        cloth.worldVelocityScale = 0.4f;
        cloth.worldAccelerationScale = 0.4f;
        cloth.friction = 0.5f;
        cloth.collisionMassScale = 0f;
        cloth.useTethers = true;
        cloth.useVirtualParticles = 1f;   // 삼각형마다 가상 입자 1개 — 충돌이 안정된다
        cloth.selfCollisionDistance = 0f;   // 끄면 싸다. 쿼터뷰 135 px 에서 관통은 안 보인다
        cloth.sleepThreshold = 0.1f;
        cloth.capsuleColliders = colliders;
        cloth.sphereColliders = new ClothSphereColliderPair[0];

        // 허리(밴드 윗줄)는 완전히 고정하고, 아래로 갈수록 자유롭게 푼다.
        int vertexCount = mesh.vertexCount;
        ClothSkinningCoefficient[] coefficients =
            new ClothSkinningCoefficient[vertexCount];
        Vector3[] verts = mesh.vertices;
        float bandTopY = float.MinValue;
        float lowestY = float.MaxValue;
        for (int i = 0; i < vertexCount; i++)
        {
            bandTopY = Mathf.Max(bandTopY, verts[i].y);
            lowestY = Mathf.Min(lowestY, verts[i].y);
        }

        float span = Mathf.Max(bandTopY - lowestY, 1e-4f);
        int pinned = 0;
        for (int i = 0; i < vertexCount; i++)
        {
            float below = bandTopY - verts[i].y;
            float drop = Mathf.Clamp01(below / span);
            bool onBandTop = below <= PinnedBandDepth;
            if (onBandTop)
                pinned++;

            coefficients[i] = new ClothSkinningCoefficient
            {
                maxDistance = onBandTop
                    ? 0f
                    : Mathf.Lerp(
                        BandBottomMaxDistance,
                        TipMaxDistance,
                        Mathf.Pow(drop, MaxDistanceCurve)),
                collisionSphereDistance = float.MaxValue,
            };
        }

        // 고정된 정점이 하나도 없으면 스커트가 그대로 떨어진다. 조용히 넘기지 않는다.
        if (pinned == 0)
        {
            Debug.LogError(
                "SorceressSkirtBuilder: 허리에 고정된 정점이 0 개다 — " +
                "PinnedBandDepth 가 밴드 두께보다 작다. 스커트가 흘러내린다.");
        }
        else
        {
            Debug.Log(string.Format(
                "SorceressSkirtBuilder: Cloth 고정 {0} / {1} 정점 (밴드 윗줄 {2:F3} m 이내)",
                pinned, vertexCount, PinnedBandDepth));
        }

        cloth.coefficients = coefficients;
    }

    /// <summary>본을 따라 캡슐 콜라이더를 세운다. 축과 길이는 자식 본 위치에서 읽는다.</summary>
    static CapsuleCollider AddBoneCapsule(Transform bone, Transform child, float radius)
    {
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

    /// <summary>
    /// 스커트 전용 텍스처를 굽는다. 몸 아틀라스의 천 색을 기준으로 <b>벨트 아래 접촉 그림자 ·
    /// 좌우 가장자리 감쇠 · 세로 주름 · 미세 직조 노이즈 · 끝단 마모</b>를 넣는다.
    ///
    /// <para>이것이 없으면 스커트가 단색 평면이 되고, 그 상태가 사람 눈에는 천이 아니라
    /// 오려 붙인 색종이로 읽힌다 — 실제로 첫 판이 그렇게 나왔다. 형태를 아무리 손봐도
    /// 음영이 없으면 같은 인상이 남는다.</para>
    /// </summary>
    static Texture2D BuildSkirtTexture(Color sampled)
    {
        // 아틀라스에서 뽑은 값은 몸의 <b>둥근</b> 표면이 받은 빛이 이미 섞인 색이다.
        // 평평한 천에 그대로 쓰면 같은 조명에서 더 어둡게 보이므로 조금 올려서 굽는다.
        Color baseColour = sampled * 1.45f;
        baseColour.a = 1f;
        int size = SkirtTextureSize;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Color[] pixels = new Color[size * size];

        for (int y = 0; y < size; y++)
        {
            float v = (float)y / (size - 1);        // 1 = 허리, 0 = 끝단
            // 벨트 바로 아래가 가장 어둡고(접촉 그림자), 중간이 밝고, 끝은 닳아 옅어진다.
            float alongBrightness =
                v > 0.86f
                    ? Mathf.Lerp(1f, ShadowUnderBelt, (v - 0.86f) / 0.14f)
                    : Mathf.Lerp(TipFade, 1f, Mathf.SmoothStep(0f, 1f, v / 0.86f));

            for (int x = 0; x < size; x++)
            {
                float u = (float)x / (size - 1);

                // 좌우 가장자리는 접혀 있어 어둡다.
                float edge = Mathf.Min(u, 1f - u);
                float edgeBrightness =
                    Mathf.Lerp(EdgeDarken, 1f, Mathf.SmoothStep(0f, 0.11f, edge));

                // 폭 방향으로 흐르는 완만한 주름 두어 개.
                float fold =
                    1f + FoldDepth * (Mathf.Sin(u * Mathf.PI * 3.3f + 0.7f) * 0.6f
                                    + Mathf.Sin(u * Mathf.PI * 7.1f) * 0.25f) * 0.5f;

                // 직조 — 고정 시드 해시라 재실행이 같은 그림을 낸다.
                float n = Hash01(x * 73856093 ^ y * 19349663 ^ RandomSeed);
                float weave =
                    1f + (n - 0.5f) * 2f * WeaveNoise
                       + Mathf.Sin(y * 1.7f) * 0.012f;

                float shade = alongBrightness * edgeBrightness * fold * weave;
                Color c = baseColour * shade;
                // 어두운 쪽으로 갈수록 살짝 푸르게 — 물 빠진 천의 그림자가 그렇게 보인다.
                c.b += (1f - Mathf.Clamp01(shade)) * 0.05f;
                c.a = 1f;
                pixels[y * size + x] = c;
            }
        }

        texture.SetPixels(pixels);
        texture.Apply();

        System.IO.Directory.CreateDirectory(
            System.IO.Path.GetDirectoryName(SkirtTexturePath));
        System.IO.File.WriteAllBytes(SkirtTexturePath, texture.EncodeToPNG());
        Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(
            SkirtTexturePath, ImportAssetOptions.ForceUpdate);

        TextureImporter importer =
            (TextureImporter)AssetImporter.GetAtPath(SkirtTexturePath);
        if (importer != null)
        {
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = true;
            importer.maxTextureSize = SkirtTextureSize;   // 규칙 10 — 반입 시점에 잡는다
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.SaveAndReimport();
        }

        return AssetDatabase.LoadAssetAtPath<Texture2D>(SkirtTexturePath);
    }

    static float Hash01(int value)
    {
        unchecked
        {
            value = (value ^ 61) ^ (value >> 16);
            value = value + (value << 3);
            value = value ^ (value >> 4);
            value = value * 0x27d4eb2d;
            value = value ^ (value >> 15);
            return (value & 0xFFFFFF) / (float)0xFFFFFF;
        }
    }

    static Material BuildSkirtMaterial(Color baseColour)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(SkirtMaterialPath);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            System.IO.Directory.CreateDirectory(
                System.IO.Path.GetDirectoryName(SkirtMaterialPath));
            AssetDatabase.CreateAsset(material, SkirtMaterialPath);
        }

        material.SetTexture("_BaseMap", BuildSkirtTexture(baseColour));

        // 천은 뒤집히면 뒷면이 보인다. 양면으로 두지 않으면 펄럭일 때 사라진다.
        material.SetFloat("_Cull", 0f);
        material.doubleSidedGI = true;
        // 몸 머티리얼의 '천' 존과 같은 값. 다르면 같은 옷인데 재질이 갈려 보인다.
        material.SetFloat("_Smoothness", 0.14f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static void SaveAsset(Mesh mesh, string path)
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
        // 이웃 면과 평균 내 버려서 밑단이 둥글게 뭉개지고, 시뮬이 만든 주름도 함께 옅어진다.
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
