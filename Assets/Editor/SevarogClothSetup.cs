using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Sevarog 의 천(Dress 섹션)을 <b>Unity <see cref="Cloth"/> 로 시뮬레이션</b>하도록
/// 프리팹을 구성한다. 메뉴 <c>Tools/NAN2026/Sevarog/Setup Cloth</c>.
///
/// <para><b>왜 이 방식인가.</b> Paragon 팩에는 cloth 데이터가 없다 — Epic 이 무료 배포에서
/// APEX 데이터를 뺐다(Grux 는 <c>Grux_APEX.apx</c> 참조만 남고 파일이 없고, Sevarog 는
/// 참조조차 없다). UE 쪽 튜토리얼이 하나같이 가르치는 해법은 <b>직접 clothing data 를
/// 만드는 것</b>이고, 그 UE 절차(머티리얼 섹션 하나를 골라 정점별 max distance 를 칠한다)의
/// Unity 등가물이 정확히 이 컴포넌트다. 본 스프링(<see cref="SpringBoneCloth"/>)은 UE 의
/// AnimDynamics 계열이라 천이 아니라 안테나처럼 보였다.</para>
///
/// <para><b>정점 예산.</b> <see cref="Cloth"/> 는 렌더 메시의 정점을 그대로 푼다. Dark Knight
/// 의 작동하는 cloth 는 520·1,064 정점인데 Sevarog 의 Dress 는 LOD0 에서 7,543 이라 7배다.
/// 그래서 메시를 UE LOD2 로 내렸고 Dress 는 <b>2,651 정점</b>이 됐다(실측). 이 숫자가
/// 이 셋업이 성립하는 근거다.</para>
///
/// <para><b>max distance 를 붓으로 칠하지 않는다.</b> 어느 정점이 고정인지는 <b>cloth 본
/// 가중치와 절단 경계가 이미 알고 있고</b>, 자유 정점의 한계는 <b>고정점까지의 geodesic
/// 거리</b>에서 나온다(<see cref="GeodesicSlack"/> 참조). 둘 다 메시에서 계산하므로
/// 재실행해도 같은 결과가 나온다.</para>
/// </summary>
public static class SevarogClothSetup
{
    const string ModelPath =
        "Assets/Characters/Sevarog/Models/Default/SKM_Sevarog.fbx";
    const string PrefabPath =
        "Assets/Characters/Sevarog/Prefabs/Default/SevarogBossVisual.prefab";
    const string GeneratedDir =
        "Assets/Characters/Sevarog/Models/Generated";
    const string MaterialDir =
        "Assets/Characters/Sevarog/Materials/Default";

    const string DressObjectName = "SevarogDress";
    const string ColliderPrefix = "ClothCollider_";

    /// <summary>
    /// 삼각형을 천으로 볼 기준 — 세 정점의 cloth 본 가중치 평균.
    ///
    /// <para><b>머티리얼 섹션으로는 천이 갈라지지 않는다.</b> UE 튜토리얼은 섹션 하나를
    /// 골라 cloth 로 만들라고 하지만, Sevarog 는 섹션이 그렇게 나뉘어 있지 않다 —
    /// <c>M_Sevarog_Dress</c> 섹션은 가운데 앞치마 패널뿐이고, 길게 늘어진 가닥들은
    /// <c>Arms(=BackCloth)</c> 와 <c>Torso</c> 에 흩어져 있다(실측: 천 삼각형이
    /// Torso 654 · BackCloth 1,446 · Dress 1,682 · Invis 43 로 4개 섹션에 걸쳐 있다).
    /// 그래서 섹션이 아니라 <b>cloth 본이 지배하는가</b>로 자른다. 갈라진 뒤에도 양쪽 모두
    /// 원래 머티리얼 구성을 서브메시로 유지하므로 겉모습은 바뀌지 않는다.</para>
    /// </summary>
    const float ClothTriangleThreshold = 0.5f;

    /// <summary>슬롯 순서는 UE 의 M00~M06 과 같다. FBX 를 다시 뽑아도 순서는 유지된다.</summary>
    static readonly string[] MaterialsBySlot =
    {
        "M_Sevarog_Torso", "M_Sevarog_Shoulders", "M_Sevarog_Arms",
        "M_Sevarog_Dress", "M_Sevarog_Hammer", "M_Sevarog_Invis",
    };

    /// <summary>
    /// 자유 정점의 <c>maxDistance</c> = 고정점까지의 geodesic 거리 × 이 배율 (상한
    /// <see cref="GeodesicCap"/>).
    ///
    /// <para><b>왜 거리 비례인가.</b> 모든 클립이 cloth 본 62개를 <b>고정 reference 포즈</b>로
    /// 굽는다(실측: Idle 과 Stun_Loop 의 cloth 본 델타가 동일한 상수 커브). 그래서 스킨
    /// 타깃은 몸통이 기울면 통째로 같이 기우는 강체 날이고, maxDistance 는 그 타깃에서
    /// 중력이 가닥을 늘어뜨릴 반경 전부를 감당해야 한다. 처음의 깊이 사다리
    /// {0.03..0.20} 은 가닥을 타깃 주변 20cm 에 가둬 수평으로 뻗친 채 꺾여 보였고, 이를
    /// ×6 한 사다리도 <b>밴드 경계마다 처짐 한계가 계단으로 바뀌어 Z자 꺾임</b>을 남겼다
    /// (play mode 같은 포즈 A/B 실측). 고정점에서의 geodesic 거리는 "이 정점이 부착부를
    /// 축으로 어디까지 돌 수 있나"의 정확한 반경이라 연속적이고 — 계단이 원천적으로 없고 —
    /// 뿌리(후드·가닥 상단)는 팽팽하게, 끝은 자유롭게 남는다. 배율 1.15 는 완전히 늘어진
    /// 위치에서 관성으로 조금 더 흔들릴 여유다.</para>
    /// </summary>
    const float GeodesicSlack = 1.15f;

    /// <summary>maxDistance 상한(m). 가장 긴 가닥도 이 이상 벗어날 일이 없다.</summary>
    const float GeodesicCap = 2.0f;

    /// <summary>
    /// cloth 본 가중치 합이 이 미만인 정점은 몸이 끌고 가는 부착부로 보고 고정한다.
    /// 그 위의 자유 정점은 위의 geodesic 규칙으로 maxDistance 를 받는다.
    /// </summary>
    const float FreeWeightThreshold = 0.25f;

    struct CapsuleSpec
    {
        public string Bone;
        public string To;
        public float Radius;
    }

    /// <summary>
    /// 충돌은 <b>pelvis 하나뿐</b>이다.
    ///
    /// <para><b>Sevarog 에게는 다리가 없다.</b> 본체 메시는 y=0.90 에서 끝나고(실측:
    /// 정점 12,397개의 y 범위가 [0.90, 3.26]), 무릎 아래부터 바닥까지 보이는 것은 전부
    /// 이 천이다 — 떠다니는 망령이다. 그런데 처음 셋업은 "로브 밑에 다리가 있다"를 가정해
    /// thigh·calf 본에 캡슐 4개를 세웠다. 감쌀 몸이 없으니 그 캡슐들은 <b>천이 있어야 할
    /// 자리를 차지</b>했고, 천 정점의 25.6%(534/2,086)가 캡슐 안에서 시작해 첫 프레임에
    /// 바깥으로 밀려나 그대로 굳었다. 이것이 "시작부터 깨져 보이고 떨리지는 않는" 증상의
    /// 정체였다.</para>
    ///
    /// <para><b>줄이는 것으로는 못 고친다.</b> 전 클립을 훑어 캡슐 축에서 천까지의 최소
    /// 거리를 재면 thigh 0.004~0.007 m, calf 0.006~0.021 m 다. 침투 0 을 만들려면 반지름을
    /// 5 mm 로 잡아야 하는데 그건 다리가 아니다. 그래서 삭제한다.</para>
    ///
    /// <para><b>pelvis 는 남긴다.</b> 몸이 실제로 있는 유일한 자리이고(몸 표면 ≈0.221 m),
    /// A/B 에서 "pelvis 하나"가 "전부 제거"와 같은 개선을 내면서 <c>Ultimate_Swing</c> 의
    /// 과도한 벌어짐은 억제했다(바깥으로 밀린 양 p95: 전부제거 0.252 vs pelvis만 0.108).
    /// 반지름은 0.26 → 0.20 으로 줄인다 — 0.26 에서 31개가 침투했고 0.20 에서는 거의 없다.</para>
    /// </summary>
    static readonly CapsuleSpec[] Capsules =
    {
        new() { Bone = "pelvis", To = "spine_01", Radius = 0.20f },
    };

    [MenuItem("Tools/NAN2026/Sevarog/Setup Cloth")]
    public static void Setup()
    {
        StringBuilder report = new();
        if (!EnsureFolder())
        {
            Debug.LogError("[SevarogClothSetup] 생성 폴더를 만들 수 없다: " + GeneratedDir);
            return;
        }

        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        SkinnedMeshRenderer source = model != null
            ? model.GetComponentInChildren<SkinnedMeshRenderer>()
            : null;
        if (source == null || source.sharedMesh == null)
        {
            Debug.LogError("[SevarogClothSetup] 모델을 읽을 수 없다: " + ModelPath);
            return;
        }

        Mesh sourceMesh = source.sharedMesh;
        float[] clothWeight = ClothWeightPerVertex(sourceMesh, source.bones);

        Mesh body = BuildSplit(sourceMesh, clothWeight, false, "SKM_Sevarog_Body",
            out int[] bodySlots, out int[] bodySource);
        Mesh dress = BuildSplit(sourceMesh, clothWeight, true, "SKM_Sevarog_Dress",
            out int[] dressSlots, out int[] dressSource);

        // 자를 때 경계의 정점은 양쪽 메시에 모두 복제된다. 그 교집합이 곧
        // "천이 몸에 붙어 있는 자리"이고, 거기가 고정점이 되어야 천이 떨어지지 않는다.
        HashSet<int> bodyVertices = new(bodySource);
        bool[] seam = new bool[dressSource.Length];
        int seamCount = 0;
        for (int i = 0; i < dressSource.Length; i++)
        {
            seam[i] = bodyVertices.Contains(dressSource[i]);
            if (seam[i])
                seamCount++;
        }

        SaveMesh(body);
        SaveMesh(dress);
        report.AppendLine(
            $"  body  verts={body.vertexCount} sub={body.subMeshCount} " +
            $"slots=[{string.Join(",", bodySlots)}]");
        report.AppendLine(
            $"  dress verts={dress.vertexCount} sub={dress.subMeshCount} " +
            $"slots=[{string.Join(",", dressSlots)}] seam={seamCount}");

        // 지우고 새로 만든 에셋은 같은 호출 안에서 AssetDatabase 가 아직 옛 상태를
        // 들고 있어, 프리팹에 물려도 다음 로드에서 null 로 보인다. 강제 재임포트로
        // 캐시를 맞춘 뒤에 프리팹을 건드린다.
        AssetDatabase.ImportAsset($"{GeneratedDir}/SKM_Sevarog_Body.asset",
            ImportAssetOptions.ForceUpdate);
        AssetDatabase.ImportAsset($"{GeneratedDir}/SKM_Sevarog_Dress.asset",
            ImportAssetOptions.ForceUpdate);

        // 저장된 결과를 다시 읽어 검증한다. 프리팹을 건드리기 전에 멈추기 위해서다.
        Mesh savedBody = AssetDatabase.LoadAssetAtPath<Mesh>(
            $"{GeneratedDir}/SKM_Sevarog_Body.asset");
        Mesh savedDress = AssetDatabase.LoadAssetAtPath<Mesh>(
            $"{GeneratedDir}/SKM_Sevarog_Dress.asset");
        if (savedBody == null || savedDress == null ||
            !Validate(savedBody, source.bones.Length, report) ||
            !Validate(savedDress, source.bones.Length, report))
        {
            Debug.LogError("[SevarogClothSetup] 메시 검증 실패. " + report);
            return;
        }

        GameObject contents = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            if (!Wire(contents, bodySlots, dressSlots, seam, report))
            {
                Debug.LogError($"[SevarogClothSetup] 구성하지 않았다.\n{report}");
                return;
            }

            PrefabUtility.SaveAsPrefabAsset(contents, PrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }

        ApplyCoefficientsThroughInstance(seam, report);

        AssetDatabase.SaveAssets();
        Debug.Log($"[SevarogClothSetup] 완료.\n{report}");
    }

    /// <summary>
    /// 계수는 <b>씬에 놓인 인스턴스에서</b> 계산해 프리팹에 써 넣는다.
    ///
    /// <para><see cref="PrefabUtility.LoadPrefabContents"/> 로 연 계층에서는
    /// <see cref="SkinnedMeshRenderer.BakeMesh(Mesh)"/> 와 <see cref="Cloth.vertices"/> 가
    /// 쓸 수 있는 값을 주지 않아 위치 대응이 <b>하나도</b> 맞지 않는다(실측: 미대응
    /// 2086/2086 → 전 정점이 고정되어 천이 아예 움직이지 않았다). 실제 씬에 잠깐
    /// 인스턴스를 놓으면 둘 다 정상이므로 거기서 계산하고, 결과 배열만 프리팹 에셋의
    /// <see cref="Cloth"/> 에 대입한다.</para>
    /// </summary>
    static void ApplyCoefficientsThroughInstance(bool[] seam, StringBuilder report)
    {
        // 방금 저장한 프리팹도 캐시를 맞춰 줘야 한다. 안 그러면 인스턴스의
        // sharedMesh 가 null 로 올라온다(메시 에셋을 지우고 새로 만든 직후라서).
        AssetDatabase.ImportAsset(PrefabPath, ImportAssetOptions.ForceUpdate);

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null)
        {
            report.AppendLine("  [실패] 계수: 프리팹을 읽지 못했다");
            return;
        }

        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        try
        {
            Cloth cloth = instance.GetComponentInChildren<Cloth>(true);
            SkinnedMeshRenderer dressRenderer =
                cloth != null ? cloth.GetComponent<SkinnedMeshRenderer>() : null;
            if (cloth == null || dressRenderer == null)
            {
                report.AppendLine("  [실패] 계수: 인스턴스에서 Cloth 를 찾지 못했다");
                return;
            }

            int anchored = ApplyCoefficients(
                cloth, dressRenderer.sharedMesh, dressRenderer, seam);

            Cloth prefabCloth = prefab.GetComponentInChildren<Cloth>(true);
            prefabCloth.coefficients = cloth.coefficients;
            EditorUtility.SetDirty(prefabCloth);

            report.AppendLine(
                $"  계수 Cloth정점={LastClothVertexCount} 고정={anchored} " +
                $"미대응={LastUnmatched} 고립고정={LastIsolatedPinned} " +
                $"도달불가고정={LastUnreachablePinned}");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(instance);
        }
    }

    static bool EnsureFolder()
    {
        if (AssetDatabase.IsValidFolder(GeneratedDir))
            return true;

        AssetDatabase.CreateFolder(
            "Assets/Characters/Sevarog/Models", "Generated");
        return AssetDatabase.IsValidFolder(GeneratedDir);
    }

    /// <summary>정점마다 cloth 본에서 온 가중치의 합.</summary>
    static float[] ClothWeightPerVertex(Mesh mesh, Transform[] bones)
    {
        bool[] isCloth = new bool[bones.Length];
        for (int i = 0; i < bones.Length; i++)
        {
            string name = bones[i].name.ToLowerInvariant();
            isCloth[i] = name.Contains("cloth") || name.Contains("hood");
        }

        BoneWeight[] weights = mesh.boneWeights;
        float[] result = new float[mesh.vertexCount];
        for (int v = 0; v < result.Length; v++)
        {
            BoneWeight w = weights[v];
            float c = 0f;
            if (isCloth[w.boneIndex0]) c += w.weight0;
            if (isCloth[w.boneIndex1]) c += w.weight1;
            if (isCloth[w.boneIndex2]) c += w.weight2;
            if (isCloth[w.boneIndex3]) c += w.weight3;
            result[v] = c;
        }

        return result;
    }

    /// <summary>
    /// cloth 본이 지배하는 삼각형만(또는 그 나머지만) 남긴 새 메시를 만든다.
    /// 본 배열과 bindpose 는 그대로 두므로 두 메시가 <b>같은 본을 공유</b>한다 —
    /// 그래야 몸과 천이 어긋나지 않는다.
    ///
    /// <para><paramref name="materialSlots"/> 는 만들어진 서브메시가 원래 몇 번 슬롯에서
    /// 왔는지를 돌려준다. 한쪽에만 있는 섹션이 생기므로 슬롯 번호를 그대로 쓸 수 없다.</para>
    /// </summary>
    static Mesh BuildSplit(
        Mesh source, float[] clothWeight, bool wantCloth, string name,
        out int[] materialSlots, out int[] sourceIndex)
    {
        Vector3[] vertices = source.vertices;
        Vector3[] normals = source.normals;
        Vector4[] tangents = source.tangents;
        Vector2[] uv = source.uv;
        Vector2[] uv2 = source.uv2;
        Color[] colors = source.colors;
        BoneWeight[] weights = source.boneWeights;

        Dictionary<int, int> remap = new();
        List<int> order = new();
        List<int[]> triangleSets = new();
        List<int> slots = new();

        for (int sub = 0; sub < source.subMeshCount; sub++)
        {
            int[] tris = source.GetTriangles(sub);
            List<int> kept = new();
            for (int i = 0; i < tris.Length; i += 3)
            {
                float average =
                    (clothWeight[tris[i]] +
                     clothWeight[tris[i + 1]] +
                     clothWeight[tris[i + 2]]) / 3f;
                if (average > ClothTriangleThreshold != wantCloth)
                    continue;

                for (int k = 0; k < 3; k++)
                {
                    int v = tris[i + k];
                    if (!remap.TryGetValue(v, out int to))
                    {
                        to = order.Count;
                        remap[v] = to;
                        order.Add(v);
                    }

                    kept.Add(to);
                }
            }

            if (kept.Count == 0)
                continue;

            triangleSets.Add(kept.ToArray());
            slots.Add(sub);
        }

        materialSlots = slots.ToArray();
        sourceIndex = order.ToArray();

        int count = order.Count;
        Vector3[] newVertices = new Vector3[count];
        Vector3[] newNormals = normals.Length == vertices.Length ? new Vector3[count] : null;
        Vector4[] newTangents = tangents.Length == vertices.Length ? new Vector4[count] : null;
        Vector2[] newUv = uv.Length == vertices.Length ? new Vector2[count] : null;
        Vector2[] newUv2 = uv2.Length == vertices.Length ? new Vector2[count] : null;
        Color[] newColors = colors.Length == vertices.Length ? new Color[count] : null;
        BoneWeight[] newWeights = weights.Length == vertices.Length ? new BoneWeight[count] : null;

        for (int i = 0; i < count; i++)
        {
            int from = order[i];
            newVertices[i] = vertices[from];
            if (newNormals != null) newNormals[i] = normals[from];
            if (newTangents != null) newTangents[i] = tangents[from];
            if (newUv != null) newUv[i] = uv[from];
            if (newUv2 != null) newUv2[i] = uv2[from];
            if (newColors != null) newColors[i] = colors[from];
            if (newWeights != null) newWeights[i] = weights[from];
        }

        Mesh mesh = new()
        {
            name = name,
            indexFormat = count > 65000
                ? UnityEngine.Rendering.IndexFormat.UInt32
                : UnityEngine.Rendering.IndexFormat.UInt16,
            vertices = newVertices,
        };

        if (newNormals != null) mesh.normals = newNormals;
        if (newTangents != null) mesh.tangents = newTangents;
        if (newUv != null) mesh.uv = newUv;
        if (newUv2 != null) mesh.uv2 = newUv2;
        if (newColors != null) mesh.colors = newColors;
        if (newWeights != null) mesh.boneWeights = newWeights;
        mesh.bindposes = source.bindposes;

        mesh.subMeshCount = triangleSets.Count;
        for (int i = 0; i < triangleSets.Count; i++)
            mesh.SetTriangles(triangleSets[i], i);

        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>
    /// 메시를 에셋으로 쓴다. <b><see cref="EditorUtility.CopySerialized"/> 로 갈아 끼우면
    /// 안 된다</b> — Mesh 는 직렬화되지 않는 런타임 버퍼를 갖고 있어서, 그렇게 덮어쓴
    /// 에셋은 play mode 에서 <i>"does not match the expected mesh data size and vertex
    /// stride"</i> 로 렌더링이 멈춘다(첫 실행은 CreateAsset 이라 멀쩡했고 재실행부터
    /// 깨졌다). 지우고 새로 만들면 GUID 가 바뀌지만, <see cref="Wire"/> 가 매 실행
    /// 렌더러의 메시를 다시 물려 주므로 참조는 끊기지 않는다.
    /// </summary>
    static void SaveMesh(Mesh mesh)
    {
        string path = $"{GeneratedDir}/{mesh.name}.asset";
        if (AssetDatabase.LoadAssetAtPath<Mesh>(path) != null)
            AssetDatabase.DeleteAsset(path);

        AssetDatabase.CreateAsset(mesh, path);
    }

    /// <summary>
    /// 저장한 메시가 스키닝에 필요한 채널을 온전히 갖고 있는지 확인한다.
    /// 위의 stride 오류는 play mode 에 들어가야 나오므로, 여기서 미리 잡는다.
    /// </summary>
    static bool Validate(Mesh mesh, int boneCount, StringBuilder report)
    {
        bool ok = true;
        if (mesh.boneWeights.Length != mesh.vertexCount)
        {
            report.AppendLine(
                $"  [실패] {mesh.name} boneWeights={mesh.boneWeights.Length} " +
                $"!= verts={mesh.vertexCount}");
            ok = false;
        }

        if (mesh.bindposes.Length != boneCount)
        {
            report.AppendLine(
                $"  [실패] {mesh.name} bindposes={mesh.bindposes.Length} " +
                $"!= bones={boneCount}");
            ok = false;
        }

        if (mesh.normals.Length != mesh.vertexCount)
        {
            report.AppendLine(
                $"  [실패] {mesh.name} normals={mesh.normals.Length} " +
                $"!= verts={mesh.vertexCount}");
            ok = false;
        }

        return ok;
    }

    static bool Wire(
        GameObject root, int[] bodySlots, int[] dressSlots, bool[] seam,
        StringBuilder report)
    {
        Mesh bodyAsset = AssetDatabase.LoadAssetAtPath<Mesh>(
            $"{GeneratedDir}/SKM_Sevarog_Body.asset");
        Mesh dressAsset = AssetDatabase.LoadAssetAtPath<Mesh>(
            $"{GeneratedDir}/SKM_Sevarog_Dress.asset");
        if (bodyAsset == null || dressAsset == null)
        {
            report.AppendLine("  [실패] 생성한 메시 에셋을 다시 읽지 못했다");
            return false;
        }

        SkinnedMeshRenderer bodyRenderer = null;
        foreach (SkinnedMeshRenderer r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (r.gameObject.name == DressObjectName)
                continue;

            bodyRenderer = r;
            break;
        }

        if (bodyRenderer == null)
        {
            report.AppendLine("  [실패] 본체 SkinnedMeshRenderer 를 찾지 못했다");
            return false;
        }

        // 본체: Dress 를 뺀 5개 섹션
        bodyRenderer.sharedMesh = bodyAsset;
        bodyRenderer.sharedMaterials = LoadMaterials(bodySlots, report);

        // 천: 별도 렌더러. 본과 rootBone 을 본체와 공유해야 같은 포즈로 스킨된다.
        Transform existing = root.transform.Find(DressObjectName);
        GameObject dressObject = existing != null
            ? existing.gameObject
            : new GameObject(DressObjectName);
        dressObject.transform.SetParent(root.transform, false);

        SkinnedMeshRenderer dressRenderer =
            dressObject.GetComponent<SkinnedMeshRenderer>();
        if (dressRenderer == null)
            dressRenderer = dressObject.AddComponent<SkinnedMeshRenderer>();

        dressRenderer.sharedMesh = dressAsset;
        dressRenderer.bones = bodyRenderer.bones;
        dressRenderer.rootBone = bodyRenderer.rootBone;
        dressRenderer.sharedMaterials = LoadMaterials(dressSlots, report);
        dressRenderer.updateWhenOffscreen = false;
        dressRenderer.localBounds = bodyRenderer.localBounds;

        Cloth cloth = dressObject.GetComponent<Cloth>();
        if (cloth == null)
            cloth = dressObject.AddComponent<Cloth>();

        cloth.capsuleColliders = BuildCapsules(root, bodyRenderer, report);

        // Dark Knight 의 값에서 출발한다 — 같은 솔버, 같은 프로젝트 기준.
        //
        // bendingStiffness 만은 예외로 크게 올린다. 기본값 0 은 굽힘 저항이 전혀
        // 없다는 뜻이라, 얇은 리본 모양인 이 천이 아무 모서리에서나 접혀 <b>꺾이고
        // 뾰족하게 깨져 보인다</b>. Dark Knight 의 망토는 폭이 넓어 문제가 덜했다.
        cloth.bendingStiffness = 0.8f;
        cloth.stretchingStiffness = 1f;
        cloth.damping = 0.5f;
        cloth.worldVelocityScale = 0.5f;
        cloth.worldAccelerationScale = 1f;
        cloth.useTethers = true;
        cloth.stiffnessFrequency = 10f;
        cloth.friction = 0.5f;
        cloth.useGravity = true;

        // maxDistance 를 키워 이동 거리가 커진 만큼 솔버도 Dark Knight 와 같게 올린다.
        cloth.clothSolverFrequency = 240f;

        // 가닥은 앞·뒷면 두 겹 셸이다(실측: 668/2086 정점이 반대 노멀 상대와 평균
        // 17.5mm 간격). 벌려줄 힘이 없으면 단면이 무너져 구겨지고, 가닥끼리도 엉킨다.
        // 8mm 는 그 간격보다 작아 휴지 상태를 건드리지 않으면서 붕괴·엉킴만 막는다
        // (play mode 라이브에서 떨림·NaN 없음 확인).
        cloth.selfCollisionDistance = 0.008f;
        cloth.selfCollisionStiffness = 0.5f;

        // 본 스프링과 천이 같은 정점을 두고 다투면 안 된다. Dress 는 이제 Cloth 가
        // 소유하므로 스프링은 꺼 둔다 (후드 끈처럼 Cloth 밖에 있는 것은 별도 판단).
        SpringBoneCloth spring = root.GetComponent<SpringBoneCloth>();
        if (spring != null)
            spring.enabled = false;

        report.AppendLine(
            $"  cloth 메시정점={dressAsset.vertexCount} 캡슐={cloth.capsuleColliders.Length}");
        report.AppendLine($"  SpringBoneCloth 비활성화={spring != null}");
        return true;
    }

    static Material[] LoadMaterials(int[] slots, StringBuilder report)
    {
        Material[] result = new Material[slots.Length];
        for (int i = 0; i < slots.Length; i++)
        {
            string path = $"{MaterialDir}/{MaterialsBySlot[slots[i]]}.mat";
            result[i] = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (result[i] == null)
                report.AppendLine($"  [없음] 머티리얼 {path}");
        }

        return result;
    }

    /// <summary>
    /// 정점별 <c>maxDistance</c>. 부착부(cloth 본 가중치가 약한 정점·경계 정점·고립
    /// 정점)는 고정(0)하고, 자유 정점은 <b>고정점까지의 geodesic 거리 × 배율</b>을 받는다
    /// (<see cref="GeodesicSlack"/> 참조 — 깊이 사다리의 계단 꺾임을 없앤 이유가 거기 있다).
    /// </summary>
    static int ApplyCoefficients(
        Cloth cloth, Mesh mesh, SkinnedMeshRenderer skin, bool[] seam)
    {
        Transform[] bones = skin.bones;
        bool[] isClothBone = new bool[bones.Length];
        for (int i = 0; i < bones.Length; i++)
        {
            string name = bones[i].name.ToLowerInvariant();
            isClothBone[i] = name.Contains("cloth") || name.Contains("hood");
        }

        // 메시 정점을 자유/고정으로만 분류한다. 자유 정점의 값은 아래 geodesic 단계가 정한다.
        BoneWeight[] weights = mesh.boneWeights;
        bool[] freePerMeshVertex = new bool[mesh.vertexCount];
        for (int v = 0; v < freePerMeshVertex.Length; v++)
        {
            BoneWeight w = weights[v];
            float blend = 0f;
            if (isClothBone[w.boneIndex0]) blend += w.weight0;
            if (isClothBone[w.boneIndex1]) blend += w.weight1;
            if (isClothBone[w.boneIndex2]) blend += w.weight2;
            if (isClothBone[w.boneIndex3]) blend += w.weight3;

            bool free = blend >= FreeWeightThreshold;

            // 경계 정점은 무조건 고정한다. 본 가중치만으로 판단하면, LOD2 에서
            // 사라진 체인 루트 본(46/62 만 남았다) 때문에 어떤 가닥은 고정점을
            // 하나도 못 얻어 통째로 떨어져 나간다.
            if (seam != null && v < seam.Length && seam[v])
                free = false;

            freePerMeshVertex[v] = free;
        }

        // <b>계수는 메시 정점이 아니라 Cloth 정점 순서를 따른다.</b> Unity 는 같은
        // 위치의 정점(UV·노멀 이음매 때문에 갈라져 있던 것들)을 하나로 합쳐
        // 시뮬레이션하므로 개수가 다르다 — 여기서는 메시 3,008 -> Cloth 2,086.
        // 메시 개수로 배열을 넘기면 계수가 엉뚱한 정점에 붙어, 고정돼야 할 자리가
        // 자유가 되고 그 반대도 되면서 <b>천이 찢어지고 뾰족해진다</b>.
        //
        // 대응은 위치로 찾되, 두 가지를 맞춰야 한다.
        //  ① <see cref="Cloth.vertices"/> 는 <b>스킨된 포즈</b>의 좌표다 — 메시의
        //     bind pose 정점과 직접 비교하면 하나도 안 맞는다. 그래서 BakeMesh 로
        //     같은 포즈를 만들어 비교한다(정점 순서는 메시와 같다).
        //  ② 그 좌표는 렌더러가 아니라 <b>rootBone 로컬 공간</b>이다(실측: 이 리그에서
        //     축이 치환돼 보이는 이유). 아래 행렬로 옮기면 오차 0 으로 일치한다.
        Mesh baked = new();
        skin.BakeMesh(baked, true);
        Vector3[] bakedVertices = baked.vertices;
        Matrix4x4 clothToSkin = skin.rootBone != null
            ? skin.transform.worldToLocalMatrix * skin.rootBone.localToWorldMatrix
            : Matrix4x4.identity;

        // 0.5mm 격자 해시. 행렬 곱 뒤의 부동소수 오차 때문에 정확 일치만으로는 샌다.
        const float cell = 0.0005f;
        Dictionary<Vector3Int, List<int>> grid = new();
        for (int v = 0; v < bakedVertices.Length && v < freePerMeshVertex.Length; v++)
        {
            Vector3Int key = Cell(bakedVertices[v], cell);
            if (!grid.TryGetValue(key, out List<int> bucket))
                grid[key] = bucket = new List<int>();

            bucket.Add(v);
        }

        Vector3[] clothVertices = cloth.vertices;
        Vector3[] clothInSkin = new Vector3[clothVertices.Length];
        bool[] freeCloth = new bool[clothVertices.Length];
        int unmatched = 0;
        for (int i = 0; i < clothVertices.Length; i++)
        {
            Vector3 probe = clothToSkin.MultiplyPoint3x4(clothVertices[i]);
            clothInSkin[i] = probe;
            float best = float.MaxValue;
            bool free = false;
            Vector3Int origin = Cell(probe, cell);
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dz = -1; dz <= 1; dz++)
            {
                Vector3Int key = new(origin.x + dx, origin.y + dy, origin.z + dz);
                if (!grid.TryGetValue(key, out List<int> bucket))
                    continue;

                foreach (int v in bucket)
                {
                    float d = (bakedVertices[v] - probe).sqrMagnitude;
                    if (d >= best)
                        continue;

                    best = d;
                    free = freePerMeshVertex[v];
                }
            }

            if (best == float.MaxValue)
            {
                // 대응을 못 찾으면 고정한다 — 자유롭게 두면 그 정점만 날아간다.
                free = false;
                unmatched++;
            }

            freeCloth[i] = free;
        }

        // 이웃 없는 고립 cloth 정점은 고정한다. 병합으로 퇴화한 삼각형에만 걸친 정점
        // (실측: 후드 앞 장식 11개)은 어느 모서리 제약도 받지 않아 maxDistance 만큼
        // 홀로 떠돌며 렌더 삼각형을 찢는다. 연결 여부는 렌더 삼각형을 cloth 정점으로
        // 사상해 판정한다 — 두 꼭짓점이 서로 다른 cloth 정점이면 그 둘은 이어져 있다.
        Dictionary<Vector3Int, List<int>> clothGrid = new();
        for (int i = 0; i < clothVertices.Length; i++)
        {
            Vector3Int key = Cell(clothInSkin[i], cell);
            if (!clothGrid.TryGetValue(key, out List<int> bucket))
                clothGrid[key] = bucket = new List<int>();

            bucket.Add(i);
        }

        int[] meshToCloth = new int[bakedVertices.Length];
        for (int v = 0; v < bakedVertices.Length; v++)
        {
            float best = float.MaxValue;
            meshToCloth[v] = -1;
            Vector3Int origin = Cell(bakedVertices[v], cell);
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dz = -1; dz <= 1; dz++)
            {
                Vector3Int key = new(origin.x + dx, origin.y + dy, origin.z + dz);
                if (!clothGrid.TryGetValue(key, out List<int> bucket))
                    continue;

                foreach (int i in bucket)
                {
                    float d = (clothInSkin[i] - bakedVertices[v]).sqrMagnitude;
                    if (d >= best)
                        continue;

                    best = d;
                    meshToCloth[v] = i;
                }
            }
        }

        // cloth 공간 모서리(고유)와 길이. 고립 판정과 geodesic 이 같은 그래프를 쓴다.
        List<int>[] adjacency = new List<int>[clothVertices.Length];
        List<float>[] adjacencyLength = new List<float>[clothVertices.Length];
        for (int i = 0; i < clothVertices.Length; i++)
        {
            adjacency[i] = new List<int>();
            adjacencyLength[i] = new List<float>();
        }

        HashSet<long> seenEdges = new();
        for (int s = 0; s < mesh.subMeshCount; s++)
        {
            int[] tris = mesh.GetTriangles(s);
            for (int i = 0; i < tris.Length; i += 3)
            {
                int a = meshToCloth[tris[i]];
                int b = meshToCloth[tris[i + 1]];
                int c = meshToCloth[tris[i + 2]];
                if (a < 0 || b < 0 || c < 0)
                    continue;

                AddEdge(a, b, clothInSkin, seenEdges, adjacency, adjacencyLength);
                AddEdge(b, c, clothInSkin, seenEdges, adjacency, adjacencyLength);
                AddEdge(a, c, clothInSkin, seenEdges, adjacency, adjacencyLength);
            }
        }

        int isolatedPinned = 0;
        for (int i = 0; i < clothVertices.Length; i++)
        {
            if (adjacency[i].Count > 0 || !freeCloth[i])
                continue;

            freeCloth[i] = false;
            isolatedPinned++;
        }

        // 고정점들에서의 geodesic 거리(모서리 길이는 스킨 포즈 기준 ≈ 휴지 길이).
        // 정점 2,086개라 O(V²) 다익스트라로 충분하다.
        float[] geodesic = new float[clothVertices.Length];
        bool[] visited = new bool[clothVertices.Length];
        for (int i = 0; i < geodesic.Length; i++)
            geodesic[i] = freeCloth[i] ? float.PositiveInfinity : 0f;

        for (int iteration = 0; iteration < geodesic.Length; iteration++)
        {
            int u = -1;
            float best = float.PositiveInfinity;
            for (int i = 0; i < geodesic.Length; i++)
            {
                if (visited[i] || geodesic[i] >= best)
                    continue;

                best = geodesic[i];
                u = i;
            }

            if (u < 0)
                break;

            visited[u] = true;
            for (int k = 0; k < adjacency[u].Count; k++)
            {
                int w = adjacency[u][k];
                float candidate = geodesic[u] + adjacencyLength[u][k];
                if (candidate < geodesic[w])
                    geodesic[w] = candidate;
            }
        }

        ClothSkinningCoefficient[] coefficients =
            new ClothSkinningCoefficient[clothVertices.Length];
        int anchored = 0;
        int unreachablePinned = 0;
        for (int i = 0; i < coefficients.Length; i++)
        {
            float distance;
            if (!freeCloth[i])
            {
                distance = 0f;
            }
            else if (float.IsPositiveInfinity(geodesic[i]))
            {
                // 고정점과 이어지지 않은 자유 정점은 지지대가 없다 — 고정이 안전하다.
                distance = 0f;
                unreachablePinned++;
            }
            else
            {
                distance = Mathf.Min(geodesic[i] * GeodesicSlack, GeodesicCap);
            }

            coefficients[i].maxDistance = distance;
            coefficients[i].collisionSphereDistance = float.MaxValue;
            if (distance <= 0.001f)
                anchored++;
        }

        cloth.coefficients = coefficients;
        UnityEngine.Object.DestroyImmediate(baked);
        LastUnmatched = unmatched;
        LastIsolatedPinned = isolatedPinned;
        LastUnreachablePinned = unreachablePinned;
        LastClothVertexCount = clothVertices.Length;
        return anchored;
    }

    static void AddEdge(
        int u, int v, Vector3[] positions, HashSet<long> seen,
        List<int>[] adjacency, List<float>[] adjacencyLength)
    {
        if (u == v)
            return;

        long key = u < v ? ((long)u << 32) | (uint)v : ((long)v << 32) | (uint)u;
        if (!seen.Add(key))
            return;

        float length = (positions[u] - positions[v]).magnitude;
        adjacency[u].Add(v);
        adjacencyLength[u].Add(length);
        adjacency[v].Add(u);
        adjacencyLength[v].Add(length);
    }

    static Vector3Int Cell(Vector3 p, float size) => new(
        Mathf.RoundToInt(p.x / size),
        Mathf.RoundToInt(p.y / size),
        Mathf.RoundToInt(p.z / size));

    static int LastUnmatched;
    static int LastIsolatedPinned;
    static int LastUnreachablePinned;
    static int LastClothVertexCount;

    static CapsuleCollider[] BuildCapsules(
        GameObject root, SkinnedMeshRenderer skin, StringBuilder report)
    {
        Dictionary<string, Transform> bones = new();
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            bones[t.name] = t;

        List<CapsuleCollider> result = new();
        foreach (CapsuleSpec spec in Capsules)
        {
            if (!bones.TryGetValue(spec.Bone, out Transform bone) ||
                !bones.TryGetValue(spec.To, out Transform to))
            {
                report.AppendLine($"  [없음] 캡슐 본 {spec.Bone} 또는 {spec.To}");
                continue;
            }

            string name = ColliderPrefix + spec.Bone;
            Transform existing = bone.Find(name);
            GameObject go = existing != null ? existing.gameObject : new GameObject(name);
            go.transform.SetParent(bone, false);

            CapsuleCollider capsule = go.GetComponent<CapsuleCollider>();
            if (capsule == null)
                capsule = go.AddComponent<CapsuleCollider>();

            // 좌표를 적어 두지 않고 두 본 사이에서 역산한다 — UE 스켈레톤의 본 축
            // 방향을 가정하지 않기 위해서다(SevarogClothSpringSetup 과 같은 이유).
            Vector3 localTo = bone.InverseTransformPoint(to.position);
            float length = localTo.magnitude;
            capsule.center = localTo * 0.5f;
            capsule.height = length + spec.Radius * 2f;
            capsule.radius = spec.Radius;
            capsule.direction = LongestAxis(localTo);

            // 천 전용이다. 게임플레이 물리(공격 판정·NavMesh)에 끼어들면 안 된다.
            capsule.isTrigger = true;
            result.Add(capsule);
        }

        // 목록에서 빠진 캡슐은 지운다. 만들기만 하고 지우지 않으면, 다리 캡슐을 뺀 뒤에도
        // 프리팹에 유령 오브젝트가 남아 다음 사람이 데이터와 씬을 대조할 때 어긋난다.
        HashSet<string> wanted = new();
        foreach (CapsuleSpec spec in Capsules)
            wanted.Add(ColliderPrefix + spec.Bone);

        List<Transform> stale = new();
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name.StartsWith(ColliderPrefix) && !wanted.Contains(t.name))
                stale.Add(t);

        foreach (Transform t in stale)
        {
            report.AppendLine($"  [제거] 쓰지 않는 캡슐 {t.name}");
            UnityEngine.Object.DestroyImmediate(t.gameObject);
        }

        return result.ToArray();
    }

    static int LongestAxis(Vector3 v)
    {
        float x = Mathf.Abs(v.x), y = Mathf.Abs(v.y), z = Mathf.Abs(v.z);
        if (x >= y && x >= z)
            return 0;

        return y >= z ? 1 : 2;
    }
}
