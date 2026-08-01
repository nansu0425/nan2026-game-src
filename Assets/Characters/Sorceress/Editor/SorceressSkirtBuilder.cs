using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 소서리스의 찢긴 스커트를 절차 생성하고 Unity <see cref="Cloth"/> 로 물리를 붙인다.
///
/// <para><b>왜 생성 메시를 그대로 쓰지 않는가 (측정).</b> Meshy 출력은 한 덩어리가 아니라
/// 조각들이다 — 원본 GLB 가 128 shell · 열린 모서리 16,938, 감량 후에도 166 shell 이다.
/// 스키닝은 정점마다 본과 가중치만 있으면 되므로 이것이 문제가 안 되지만, Cloth 는
/// <b>메시의 edge 에서 distance·bending constraint 를 만든다.</b> 조각난 메시를 먹이면
/// constraint 섬이 조각 수만큼 생겨 서로를 붙잡지 못하고 파편이 따로 떤다. 그래서 시뮬레이션
/// 대상은 여기서 만든 <b>단일 shell · 단층 · 균일 격자</b>여야 한다.</para>
///
/// <para><b>왜 FBX 를 다시 내보내지 않는가.</b> 스커트를 Hips 하나에 100% 로 매달면 되므로
/// bindpose 를 코드로 만들 수 있다. Mixamo 원본 FBX 를 Blender 로 왕복시키지 않아도 되고,
/// 그러면 규칙 17 의 축·단위 사고(ASSET_PIPELINE §3-5) 노출면이 아예 없다.</para>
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

    const string HipsBone = "mixamorig:Hips";
    const string SpineBone = "mixamorig:Spine";
    const string LeftUpLegBone = "mixamorig:LeftUpLeg";
    const string RightUpLegBone = "mixamorig:RightUpLeg";
    const string LeftLegBone = "mixamorig:LeftLeg";
    const string RightLegBone = "mixamorig:RightLeg";

    // ── 형상 — 숫자는 여기만 만진다 ─────────────────────────────────────────
    const int StripCount = 12;        // 링 분할 수를 정하는 기준값 (실제 스트립 수는 아래에서 불규칙하게 정해진다)
    const int StripSegments = 3;      // 평균 스트립 폭 (분할 단위)
    const int GapSegments = 2;        // 평균 간격 (분할 단위)
    const int StripWidthMin = 2;      // 스트립 폭을 분할 단위로 흔든다 — 폭이 다 같으면 기계로 찍은 것처럼 보인다
    const int StripWidthMax = 4;
    const int StripGapMin = 1;
    const int StripGapMax = 2;
    const float CrossCurl = 0.011f;   // 폭 방향으로 말린 단면 — 평평한 판이 아니게 보이는 값
    const float HemWave = 0.009f;     // 밴드 밑단이 일직선이 아니게
    const int StripRows = 8;          // 스트립 세로 분할 — 적으면 굽을 때 각지게 꺾인다
    const float BeltAboveHips = 0.035f;   // Hips 본 기준 벨트 윗단 높이
    const float BandHeight = 0.032f;      // 벨트 밴드 세로 길이 — 몸의 가죽 벨트 아래 살짝만 걸친다
    const float SurfaceOffset = 0.014f;   // 몸 표면에서 띄우는 거리
    const float StripLengthMin = 0.30f;
    const float StripLengthMax = 0.50f;
    const float StripFlare = 0.05f;       // 끝단이 바깥으로 벌어지는 양
    const float StripTaperMin = 0.15f;    // 스트립마다 다른 테이퍼 — 폭이 다 같으면 기계로 찍은 것처럼 보인다
    const float StripTaperMax = 0.55f;
    const float StripTwist = 0.35f;       // 내려가며 좌우로 도는 정도 (분할 단위)
    const int RandomSeed = 20260801;      // 고정 — 재실행이 같은 스커트를 낸다

    // ── 절차 텍스처 — 단색 평면이 "색종이"로 보이는 가장 큰 원인이다 ────────
    const int SkirtTextureSize = 256;
    const float ShadowUnderBelt = 0.62f;  // 벨트 바로 아래 접촉 그림자 밝기
    const float TipFade = 0.82f;          // 끝단이 닳아 옅어지는 정도
    const float EdgeDarken = 0.66f;       // 스트립 좌우 가장자리 밝기
    const float FoldDepth = 0.13f;        // 세로 주름 음영 세기
    const float WeaveNoise = 0.055f;      // 직조 노이즈 세기

    // ── Cloth ──────────────────────────────────────────────────────────────
    const float WebGLClothSolverFrequency = 60f;   // 다크나이트와 같은 값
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
        float beltBottomY = beltTopY - BandHeight;

        int segments = StripCount * (StripSegments + GapSegments);
        Vector3 axis = new Vector3(hips.position.x, 0f, hips.position.z);
        float[] radii = MeasureRadii(worldVerts, axis, beltBottomY, beltTopY, segments);
        if (radii == null)
        {
            Debug.LogError(
                "SorceressSkirtBuilder: 벨트 높이에서 몸 단면을 못 쟀다. " +
                "BeltAboveHips 를 확인할 것.");
            return;
        }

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

        Mesh skirt = BuildSkirtMesh(axis, radii, beltTopY, beltBottomY, segments, uvCentre);
        skirt.name = "SM_Sorceress_Skirt";

        // 법선이 바깥을 보는지 수치로 확인한다. 눈으로 보면 "어둡다"까지만 알 수 있고
        // 그것이 조명 탓인지 winding 탓인지 갈리지 않는다.
        Vector3[] skirtVerts = skirt.vertices;
        Vector3[] skirtNormals = skirt.normals;
        float outwardDot = 0f;
        for (int i = 0; i < skirtVerts.Length; i++)
        {
            Vector3 radial = skirtVerts[i] - new Vector3(axis.x, skirtVerts[i].y, axis.z);
            if (radial.sqrMagnitude > 1e-8f)
                outwardDot += Vector3.Dot(skirtNormals[i], radial.normalized);
        }

        outwardDot /= Mathf.Max(skirtVerts.Length, 1);
        if (outwardDot < 0.2f)
        {
            Debug.LogError(string.Format(
                "SorceressSkirtBuilder: 법선이 바깥을 보지 않는다 (평균 dot {0:F3}). " +
                "삼각형 winding 을 확인할 것 — 뒤집히면 천이 검게 렌더된다.", outwardDot));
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
        ConfigureCloth(cloth, smr.sharedMesh, segments,
            AddBoneCapsule(leftUpLeg, leftLeg, ThighColliderRadius),
            AddBoneCapsule(rightUpLeg, rightLeg, ThighColliderRadius),
            AddBoneCapsule(hips, spine, PelvisColliderRadius));

        System.IO.Directory.CreateDirectory(
            System.IO.Path.GetDirectoryName(PrefabPath));
        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        AssetDatabase.SaveAssets();

        float minRadius = float.MaxValue;
        float maxRadius = 0f;
        for (int s = 0; s < segments; s++)
        {
            minRadius = Mathf.Min(minRadius, radii[s]);
            maxRadius = Mathf.Max(maxRadius, radii[s]);
        }

        Debug.Log(string.Format(
            "SorceressSkirtBuilder: 스커트 {0} verts / {1} tris · 몸 높이 {2:F3} m · " +
            "벨트 y={3:F3} m · 허리 반경 {4:F3}~{5:F3} m · UV ({6:F3}, {7:F3}) " +
            "패치색 RGB({8:F2}, {9:F2}, {10:F2}) · 법선 바깥 dot {11:F2} -> {12}",
            skirt.vertexCount, skirt.triangles.Length / 3, measuredHeight, beltTopY,
            minRadius, maxRadius, uvCentre.x, uvCentre.y,
            patchColour.r, patchColour.g, patchColour.b, outwardDot, PrefabPath));
    }

    /// <summary>벨트 높이의 몸 단면을 각도 구간마다 재서, 링이 실제 몸을 따라가게 한다.</summary>
    static float[] MeasureRadii(
        Vector3[] worldVerts, Vector3 axis, float yMin, float yMax, int segments)
    {
        float[] radii = new float[segments];
        int[] hits = new int[segments];
        for (int i = 0; i < worldVerts.Length; i++)
        {
            Vector3 v = worldVerts[i];
            if (v.y < yMin || v.y > yMax)
                continue;

            float dx = v.x - axis.x;
            float dz = v.z - axis.z;
            float r = Mathf.Sqrt(dx * dx + dz * dz);
            float angle = Mathf.Atan2(dz, dx);
            if (angle < 0f)
                angle += Mathf.PI * 2f;

            int s = Mathf.Clamp(
                Mathf.FloorToInt(angle / (Mathf.PI * 2f) * segments), 0, segments - 1);
            if (r > radii[s])
                radii[s] = r;
            hits[s]++;
        }

        // 빈 구간은 이웃에서 채운다 — 단면이 원이 아니어도 링이 끊기지 않게.
        for (int pass = 0; pass < segments; pass++)
        {
            bool filled = true;
            for (int s = 0; s < segments; s++)
            {
                if (hits[s] > 0)
                    continue;
                filled = false;
                int prev = (s - 1 + segments) % segments;
                int next = (s + 1) % segments;
                if (hits[prev] > 0 || hits[next] > 0)
                {
                    radii[s] = Mathf.Max(radii[prev], radii[next]);
                    hits[s] = 1;
                }
            }

            if (filled)
                break;
        }

        for (int s = 0; s < segments; s++)
        {
            if (hits[s] == 0)
                return null;
        }

        return radii;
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

    static Mesh BuildSkirtMesh(
        Vector3 axis, float[] radii, float topY, float bottomY, int segments,
        Vector2 uvCentre)
    {
        System.Random rng = new System.Random(RandomSeed);
        List<Vector3> verts = new List<Vector3>();
        List<Vector2> uvs = new List<Vector2>();
        List<int> tris = new List<int>();

        Vector3 Ring(int s, float y, float extra)
        {
            float angle = (float)s / segments * Mathf.PI * 2f;
            float r = radii[((s % segments) + segments) % segments] + SurfaceOffset + extra;
            return new Vector3(
                axis.x + Mathf.Cos(angle) * r, y, axis.z + Mathf.Sin(angle) * r);
        }

        // UV 는 스트립 전체를 덮는다 (u = 폭 방향, v = 1 이 허리 · 0 이 끝단).
        // 예전 판은 아틀라스의 1 cm 패치에 전부 몰아넣어 단색이 됐고, 그래서 천이 아니라
        // 색종이로 보였다. 음영·주름·가장자리는 아래 절차 텍스처에 구워져 있다.
        int stride = StripSegments + GapSegments;
        void Uv(float u, float v)
        {
            uvs.Add(new Vector2(u, v));
        }

        float BandU(int s)
        {
            return (float)(((s % stride) + stride) % stride) / StripSegments;
        }

        // 벨트 밴드 — 두 줄, 링을 한 바퀴 돈다. 스커트 전체가 여기 매달린다.
        int bandTop = 0;
        for (int s = 0; s < segments; s++)
        {
            verts.Add(Ring(s, topY, 0f));
            Uv(BandU(s), 1f);
        }

        int bandBottom = verts.Count;
        for (int s = 0; s < segments; s++)
        {
            // 밑단을 물결지게 — 자로 자른 직선이 남아 있으면 천으로 안 보인다.
            float wave = Mathf.Sin(s * 1.7f) * 0.6f + Mathf.Sin(s * 0.53f) * 0.4f;
            Vector3 p = Ring(s, bottomY, 0f);
            p.y -= HemWave * wave;
            verts.Add(p);
            Uv(BandU(s), 0.93f);
        }

        // winding 은 바깥을 향해야 한다. (top[s], bottom[s], bottom[s+1]) 순서로 감으면
        // 법선이 몸 안쪽(-반경 방향)을 보고, URP Lit 은 양면이어도 뒷면 법선을 뒤집지
        // 않으므로 천이 검게 렌더된다 — 첫 판이 그랬다.
        for (int s = 0; s < segments; s++)
        {
            int n = (s + 1) % segments;
            tris.Add(bandTop + s); tris.Add(bandBottom + n); tris.Add(bandBottom + s);
            tris.Add(bandTop + s); tris.Add(bandTop + n); tris.Add(bandBottom + n);
        }

        // 스트립 배치 — 폭과 간격을 분할 단위로 흔들어 링을 한 바퀴 채운다.
        List<int[]> spans = new List<int[]>();
        int cursor = 0;
        while (cursor < segments - StripWidthMin)
        {
            int width = StripWidthMin + rng.Next(StripWidthMax - StripWidthMin + 1);
            int gap = StripGapMin + rng.Next(StripGapMax - StripGapMin + 1);
            if (cursor + width + gap > segments)
                break;

            spans.Add(new[] { cursor, width });
            cursor += width + gap;
        }

        // 찢긴 스트립 — 밴드 아랫줄에서 이어져 내려간다.
        for (int k = 0; k < spans.Count; k++)
        {
            float length = Mathf.Lerp(
                StripLengthMin, StripLengthMax, (float)rng.NextDouble());
            // 스트립마다 테이퍼·비틀림·끝 모양을 다르게 준다. 전부 같으면 폭이 균일한
            // 직사각형 12장이 되고, 그게 "오려 붙인 색종이"로 읽히는 형태적 원인이다.
            float taper = Mathf.Lerp(
                StripTaperMin, StripTaperMax, (float)rng.NextDouble());
            float twist = ((float)rng.NextDouble() * 2f - 1f) * StripTwist;
            int tipStyle = rng.Next(3);
            int first = spans[k][0];
            int width = spans[k][1];
            int cols = width + 1;

            int[] prevRow = new int[cols];
            for (int c = 0; c < cols; c++)
                prevRow[c] = bandBottom + ((first + c) % segments);

            for (int r = 1; r <= StripRows; r++)
            {
                float t = (float)r / StripRows;
                float ease = t * t * (3f - 2f * t);   // 벨트 쪽은 잡혀 있고 아래로 갈수록 풀린다
                int[] row = new int[cols];
                for (int c = 0; c < cols; c++)
                {
                    float across = cols == 1 ? 0.5f : (float)c / (cols - 1);
                    float centred = (across - 0.5f) * (1f - taper * t) + 0.5f;
                    float segPos = first + centred * width + twist * ease;
                    int s0 = Mathf.FloorToInt(segPos);
                    float frac = segPos - s0;

                    // 바깥으로 완만히 휘고(flare), 폭 방향으로도 살짝 말린다(curl).
                    // curl 이 없으면 어느 각도에서 봐도 빛이 균일해 종잇장으로 읽힌다.
                    float flare = StripFlare * Mathf.Sin(t * Mathf.PI * 0.75f);
                    float curl = CrossCurl * Mathf.Sin(across * Mathf.PI) * (0.35f + ease);
                    Vector3 a = Ring(s0, topY, flare + curl);
                    Vector3 b = Ring(s0 + 1, topY, flare + curl);
                    Vector3 p = Vector3.Lerp(a, b, frac);

                    float edge = Mathf.Abs(across - 0.5f) * 2f;
                    float jitter = 1f - Hash01(k * 7919 + c * 104729 + r * 15485863) * 0.06f;
                    float ragged =
                        tipStyle == 0 ? 1f - edge * edge * 0.26f * t :      // 뾰족하게 찢김
                        tipStyle == 1 ? 1f - (1f - across) * 0.22f * t :    // 비스듬히 잘림
                                        1f - edge * 0.09f * t;              // 뭉툭
                    p.y = bottomY - length * t * ragged * jitter;

                    row[c] = verts.Count;
                    verts.Add(p);
                    Uv(across, Mathf.Lerp(0.93f, 0f, t));
                }

                for (int c = 0; c < cols - 1; c++)
                {
                    tris.Add(prevRow[c]); tris.Add(row[c + 1]); tris.Add(row[c]);
                    tris.Add(prevRow[c]); tris.Add(prevRow[c + 1]); tris.Add(row[c + 1]);
                }

                prevRow = row;
            }
        }

        Mesh mesh = new Mesh();
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        return mesh;
    }

    static void ConfigureCloth(
        Cloth cloth, Mesh mesh, int segments, params CapsuleCollider[] colliders)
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
        for (int i = 0; i < vertexCount; i++)
        {
            float drop = Mathf.Clamp01((bandTopY - verts[i].y) / span);
            float maxDistance =
                i < segments
                    ? 0f
                    : Mathf.Lerp(
                        BandBottomMaxDistance,
                        TipMaxDistance,
                        Mathf.Pow(drop, MaxDistanceCurve));

            coefficients[i] = new ClothSkinningCoefficient
            {
                maxDistance = maxDistance,
                collisionSphereDistance = float.MaxValue,
            };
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
        material.SetFloat("_Smoothness", 0.12f);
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
        existing.SetUVs(0, new List<Vector2>(mesh.uv));
        existing.SetTriangles(mesh.triangles, 0);
        existing.bindposes = mesh.bindposes;
        existing.boneWeights = mesh.boneWeights;
        existing.RecalculateNormals();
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
