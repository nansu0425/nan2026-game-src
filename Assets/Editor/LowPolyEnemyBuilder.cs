using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 적 Visual 프리팹의 <b>저폴리곤 판</b>을 만든다. 원본 프리팹·FBX·아바타·클립·머티리얼을
/// 하나도 건드리지 않고 <b>순수 추가</b>로만 만든다 — 마음에 안 들면 산출물을 지우면 끝이다.
///
/// <para><b>저폴리곤 소스는 없다.</b> 에셋 원본(BookHeadMonster · Skeleton_Knight_Modular)에는
/// 저폴리 메시도 LOD 서브메시도 들어있지 않다. 그래서 Unity 6.3 이 내장한 스킨드 메시 감축기
/// <see cref="MeshLodUtility.GenerateMeshLods"/> 로 <b>여기서 굽는다.</b></para>
///
/// <para><b>왜 LOD 를 켜는 대신 메시를 굽나.</b> FBX importer 의 <c>generateMeshLods</c> 를 켜면
/// 같은 FBX 를 쓰는 <b>기존 프리팹까지</b> 자동 LOD 대상이 된다 — 현행 룩이 조용히 바뀌어
/// A/B 비교가 성립하지 않는다. 감축 결과를 별도 <c>.asset</c> 으로 떼어내면 원본 경로는
/// 그대로고 새 프리팹만 저폴리를 본다.</para>
///
/// <para><b>본은 원본 그대로 쓴다.</b> 구운 메시는 <c>bindposes</c> 와 본 인덱스를 원본에서
/// 그대로 복사하므로, 프리팹의 <c>bones</c> 배열·본 계층·아바타가 바뀌지 않는다. 그래서
/// 애니메이션 리타깃 문제가 생길 여지가 없다 — 교체하는 것은 <c>sharedMesh</c> 하나뿐이다.</para>
///
/// <para><b>저폴리곤이 현재 기본값이다</b>(2026-08-07). <c>Assets/Prefabs/Enemy_*</c> 셋이
/// 저폴리곤 Visual 을 물고 있고, <see cref="BattleStageGreyboxSetup"/> 이 적을 배치할 때
/// 쓰는 것도 그 프리팹이라 씬에 자동으로 따라온다. 원본 Visual 프리팹은 <b>지우지 않았다</b> —
/// <c>Enemy Visual → Default</c> 로 언제든 되돌린다. 지금 어느 쪽인지는 메뉴의 체크로 보인다.</para>
///
/// <para><b>원본 Visual 을 다시 만들면 이쪽도 다시 굽는다.</b> 저폴리곤 프리팹은 원본
/// Visual 프리팹에서 파생되므로, <see cref="ChargerEnemySetup"/> ·
/// <see cref="SkeletonKnightEnemySetup"/> · <see cref="SkeletonCrossbowEnemySetup"/> 가
/// 원본을 다시 생성하면 <see cref="Build()"/> 를 다시 돌려야 변경이 저폴리곤에 반영된다.
/// (그 셋업들은 <c>Enemy_*</c> 배선을 건드리지 않으므로 배선이 조용히 풀리지는 않는다.)</para>
/// </summary>
public static class LowPolyEnemyBuilder
{
    /// <summary>
    /// 감축 레벨. Unity 의 Mesh LOD 는 한 단계마다 삼각형이 대략 절반이 된다
    /// (실측: LOD1 ≈ 51%, LOD2 ≈ 26%, LOD3 ≈ 14%, LOD4 ≈ 8%, LOD5 ≈ 5%).
    ///
    /// <para><b>4 가 바닥이다.</b> 레벨별로 렌더해 눈으로 확인한 파괴 지점(2026-08-07):</para>
    /// <list type="bullet">
    ///   <item>LOD3 — 전부 깨끗.</item>
    ///   <item>LOD4 — 갈비뼈가 뾰족해지고 책머리 모서리가 뭉개진다. 다만 <b>극근접에서만</b>
    ///         보인다. 게임플레이 거리에서 적은 1080p 기준 ~215px 높이라(측정: 620×780
    ///         프레임에서 96×156 ~ 160×216 px) 읽히지 않는다.</item>
    ///   <item>LOD5 — 석궁 활대(<c>kurok 2.001</c>)가 <b>판때기로 붕괴</b>한다. 이건 실루엣이
    ///         바뀌는 것이라 거리와 무관하게 보인다. 그래서 5 는 못 쓴다.</item>
    /// </list>
    ///
    /// <para>레벨을 바꾸면 산출 파일명(<c>…_LOD&lt;N&gt;.asset</c>)이 바뀌므로, 이전 레벨의
    /// 메시는 <see cref="PruneStale"/> 이 지운다 — 안 지우면 안 쓰는 메시가 쌓인다.</para>
    /// </summary>
    const int DefaultLodLevel = 4;

    /// <summary>LOD 체인을 몇 단계까지 생성할지. <see cref="LodLevel"/> 보다 넉넉하면 된다.</summary>
    const int LodLimit = 8;

    /// <summary>
    /// 이 미만인 메시는 감축하지 않고 <b>원본 메시를 그대로 참조</b>한다. 눈알(608)·밧줄(20)·
    /// 검(650) 같은 것들은 줄일 폴리곤이 애초에 없고 실루엣만 무너진다.
    /// </summary>
    const int MinTriangles = 1000;

    sealed class Target
    {
        public string SourcePrefab;
        public string OutputPrefab;
        public string MeshFolder;
        public string RootName;

        /// <summary>이 Visual 을 자식으로 물고 있는 적 프리팹. 교체 토글이 쓴다.</summary>
        public string EnemyPrefab;
    }

    static readonly Target[] Targets =
    {
        new Target
        {
            SourcePrefab = "Assets/Characters/BookHeadMonster/Prefabs/ChargerEnemyVisual.prefab",
            OutputPrefab = "Assets/Characters/BookHeadMonster/Prefabs/LowPoly/ChargerEnemyVisual_LowPoly.prefab",
            MeshFolder = "Assets/Characters/BookHeadMonster/Models/LowPoly",
            RootName = "ChargerEnemyVisual_LowPoly",
            EnemyPrefab = "Assets/Prefabs/Enemy_Charger.prefab",
        },
        new Target
        {
            SourcePrefab = "Assets/Characters/SkeletonKnight/Prefabs/Default/SkeletonKnightEnemyVisual.prefab",
            OutputPrefab = "Assets/Characters/SkeletonKnight/Prefabs/LowPoly/SkeletonKnightEnemyVisual_LowPoly.prefab",
            MeshFolder = "Assets/Characters/SkeletonKnight/Models/LowPoly",
            RootName = "SkeletonKnightEnemyVisual_LowPoly",
            EnemyPrefab = "Assets/Prefabs/Enemy_Chaser.prefab",
        },
        new Target
        {
            SourcePrefab = "Assets/Characters/SkeletonKnight/Prefabs/Default/SkeletonCrossbowEnemyVisual.prefab",
            OutputPrefab = "Assets/Characters/SkeletonKnight/Prefabs/LowPoly/SkeletonCrossbowEnemyVisual_LowPoly.prefab",
            MeshFolder = "Assets/Characters/SkeletonKnight/Models/LowPoly",
            RootName = "SkeletonCrossbowEnemyVisual_LowPoly",
            EnemyPrefab = "Assets/Prefabs/Enemy_Crossbow.prefab",
        },
    };

    [MenuItem("NAN2026/Characters/Build Low-Poly Enemy Prefabs")]
    public static void Build()
    {
        Build(DefaultLodLevel);
    }

    /// <summary>레벨을 지정해 다시 굽는다. 레벨 비교 렌더가 이쪽을 부른다.</summary>
    public static void Build(int lodLevel)
    {
        // 같은 메시를 두 프리팹이 공유한다(해골 기사 · 석궁병의 spine·head·arms…).
        // 한 번만 굽고 양쪽이 같은 .asset 을 보게 한다.
        var baked = new Dictionary<Mesh, Mesh>();
        var produced = new HashSet<string>();
        var report = new StringBuilder();
        report.AppendLine($"[LowPolyEnemyBuilder] LOD{lodLevel} · {MinTriangles} tris 미만은 원본 유지");

        foreach (var target in Targets)
            BuildOne(target, lodLevel, baked, produced, report);

        PruneStale(produced, report);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log(report.ToString());
    }

    const string LowPolyMenu = "NAN2026/Characters/Enemy Visual → LowPoly";
    const string DefaultMenu = "NAN2026/Characters/Enemy Visual → Default";

    [MenuItem(LowPolyMenu)]
    public static void SwitchEnemyVisualsToLowPoly()
    {
        SwitchEnemyVisuals(true);
    }

    [MenuItem(DefaultMenu)]
    public static void SwitchEnemyVisualsToDefault()
    {
        SwitchEnemyVisuals(false);
    }

    // 지금 어느 쪽이 물려 있는지 메뉴에 체크로 보여 준다. 프리팹을 열어 자식의 소스를
    // 확인해야만 알 수 있으면, 저폴리곤을 쓰는 중인지 아닌지가 눈에 안 보인다.
    [MenuItem(LowPolyMenu, true)]
    static bool ValidateSwitchToLowPoly()
    {
        Menu.SetChecked(LowPolyMenu, IsUsingLowPoly());
        return true;
    }

    [MenuItem(DefaultMenu, true)]
    static bool ValidateSwitchToDefault()
    {
        Menu.SetChecked(DefaultMenu, !IsUsingLowPoly());
        return true;
    }

    /// <summary>적 프리팹 <b>셋 다</b> 저폴리곤 Visual 을 물고 있는가.</summary>
    static bool IsUsingLowPoly()
    {
        foreach (var target in Targets)
        {
            bool found = false;
            foreach (var dependency in AssetDatabase.GetDependencies(target.EnemyPrefab, false))
            {
                if (dependency != target.OutputPrefab) continue;
                found = true;
                break;
            }
            if (!found) return false;
        }
        return true;
    }

    /// <summary>
    /// <c>Enemy_*</c> 프리팹이 물고 있는 Visual nested prefab 을 저폴리곤 판 ↔ 원본으로 갈아끼운다.
    ///
    /// <para>메시만 오버라이드하지 않고 <b>nested prefab 자체를 교체</b>하는 이유: 오버라이드로
    /// 하면 SkinnedMeshRenderer 마다 override 가 쌓여 어느 쪽을 보고 있는지 읽기 어렵고,
    /// Visual 프리팹 구조가 바뀌면 조용히 어긋난다. 교체는 한 줄로 끝나고 되돌리기도 대칭이다.</para>
    ///
    /// <para><b>루트 → Visual 참조를 다시 잇는다.</b> <c>Enemy_Crossbow</c> 의
    /// <c>EnemyAnimator.animator</c> 처럼 루트 컴포넌트가 Visual 안을 가리키는 참조가 있는데,
    /// 교체하면 옛 인스턴스를 가리킨 채 남는다. 교체 전에 <b>Visual 기준 상대 경로 + 타입</b>으로
    /// 적어 두었다가 교체 후 같은 경로에서 다시 찾아 꽂는다.</para>
    /// </summary>
    static void SwitchEnemyVisuals(bool lowPoly)
    {
        var report = new StringBuilder();
        report.AppendLine($"[LowPolyEnemyBuilder] Enemy Visual → {(lowPoly ? "LowPoly" : "Default")}");

        foreach (var target in Targets)
        {
            var wantedPath = lowPoly ? target.OutputPrefab : target.SourcePrefab;
            var wanted = AssetDatabase.LoadAssetAtPath<GameObject>(wantedPath);
            if (wanted == null)
            {
                Debug.LogError($"[LowPolyEnemyBuilder] Visual 프리팹 없음: {wantedPath}");
                continue;
            }

            var contents = PrefabUtility.LoadPrefabContents(target.EnemyPrefab);
            try
            {
                GameObject instance = null;
                foreach (Transform child in contents.transform)
                {
                    var source = PrefabUtility.GetCorrespondingObjectFromSource(child.gameObject);
                    if (source == null) continue;
                    var sourcePath = AssetDatabase.GetAssetPath(source);
                    if (sourcePath == target.SourcePrefab || sourcePath == target.OutputPrefab)
                    {
                        instance = child.gameObject;
                        break;
                    }
                }

                if (instance == null)
                {
                    Debug.LogError($"[LowPolyEnemyBuilder] {target.EnemyPrefab} 에서 Visual 인스턴스를 못 찾았다");
                    continue;
                }

                var currentPath = AssetDatabase.GetAssetPath(
                    PrefabUtility.GetCorrespondingObjectFromSource(instance));
                if (currentPath == wantedPath)
                {
                    report.AppendLine($"  이미 {wanted.name} — 건너뜀");
                    continue;
                }

                var links = CaptureVisualLinks(contents, instance.transform);
                PrefabUtility.ReplacePrefabAssetOfPrefabInstance(
                    instance, wanted, new PrefabReplacingSettings(), InteractionMode.AutomatedAction);

                // 교체 후 인스턴스는 새 오브젝트다. 같은 자리(첫 자식 아님 — 소스로 재탐색)를 다시 찾는다.
                GameObject replaced = null;
                foreach (Transform child in contents.transform)
                {
                    var source = PrefabUtility.GetCorrespondingObjectFromSource(child.gameObject);
                    if (source != null && AssetDatabase.GetAssetPath(source) == wantedPath)
                    {
                        replaced = child.gameObject;
                        break;
                    }
                }
                int relinked = replaced != null ? RestoreVisualLinks(links, replaced.transform) : -1;

                PrefabUtility.SaveAsPrefabAsset(contents, target.EnemyPrefab);
                report.AppendLine(
                    $"  {System.IO.Path.GetFileNameWithoutExtension(target.EnemyPrefab)}: "
                    + $"{System.IO.Path.GetFileNameWithoutExtension(currentPath)} → {wanted.name}"
                    + $" (참조 재연결 {relinked}/{links.Count})");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log(report.ToString());
    }

    /// <summary>루트 컴포넌트가 Visual 안을 가리키는 참조를 (컴포넌트, 프로퍼티, 상대경로, 타입)으로 적어 둔다.</summary>
    static List<VisualLink> CaptureVisualLinks(GameObject root, Transform visual)
    {
        var links = new List<VisualLink>();
        foreach (var component in root.GetComponents<Component>())
        {
            if (component == null) continue;
            var serialized = new SerializedObject(component);
            var iterator = serialized.GetIterator();
            bool enterChildren = true;
            while (iterator.NextVisible(enterChildren))
            {
                enterChildren = false;
                if (iterator.propertyType != SerializedPropertyType.ObjectReference) continue;
                var value = iterator.objectReferenceValue;
                if (value == null) continue;

                Transform owner = value is GameObject
                    ? ((GameObject)value).transform
                    : value is Component ? ((Component)value).transform : null;
                if (owner == null || !owner.IsChildOf(visual)) continue;

                links.Add(new VisualLink
                {
                    Component = component,
                    PropertyPath = iterator.propertyPath,
                    RelativePath = AnimationUtility.CalculateTransformPath(owner, visual),
                    IsGameObject = value is GameObject,
                    ComponentType = value is Component ? value.GetType() : null,
                });
            }
        }
        return links;
    }

    static int RestoreVisualLinks(List<VisualLink> links, Transform visual)
    {
        int restored = 0;
        foreach (var link in links)
        {
            var owner = string.IsNullOrEmpty(link.RelativePath) ? visual : visual.Find(link.RelativePath);
            if (owner == null) continue;

            Object value = link.IsGameObject
                ? (Object)owner.gameObject
                : owner.GetComponent(link.ComponentType);
            if (value == null) continue;

            var serialized = new SerializedObject(link.Component);
            var property = serialized.FindProperty(link.PropertyPath);
            if (property == null) continue;
            property.objectReferenceValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            restored++;
        }
        return restored;
    }

    struct VisualLink
    {
        public Component Component;
        public string PropertyPath;
        public string RelativePath;
        public bool IsGameObject;
        public System.Type ComponentType;
    }

    static void BuildOne(
        Target target, int lodLevel, Dictionary<Mesh, Mesh> baked, HashSet<string> produced, StringBuilder report)
    {
        var source = AssetDatabase.LoadAssetAtPath<GameObject>(target.SourcePrefab);
        if (source == null)
        {
            Debug.LogError($"[LowPolyEnemyBuilder] 원본 프리팹 없음: {target.SourcePrefab}");
            return;
        }

        var meshFolder = target.MeshFolder;
        EnsureFolder(meshFolder);
        EnsureFolder(ParentFolder(target.OutputPrefab));

        // 원본 프리팹의 사본을 임시 씬에 펼친다. UnloadPrefabContents 로 버리므로
        // 여기서 무엇을 바꾸든 원본 프리팹에는 닿지 않는다.
        var contents = PrefabUtility.LoadPrefabContents(target.SourcePrefab);
        try
        {
            contents.name = target.RootName;

            int before = 0, after = 0;
            report.AppendLine($"  {target.RootName}");

            foreach (var smr in contents.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var src = smr.sharedMesh;
                if (src == null) continue;

                int srcTris = TriangleCount(src);
                before += srcTris;

                if (srcTris < MinTriangles)
                {
                    after += srcTris;
                    report.AppendLine($"    {src.name,-22} {srcTris,7} → {srcTris,7}  (원본 유지)");
                    continue;
                }

                if (!baked.TryGetValue(src, out var low))
                {
                    low = BakeLowPoly(src, meshFolder, lodLevel);
                    baked[src] = low;
                    produced.Add(AssetDatabase.GetAssetPath(low));
                }

                smr.sharedMesh = low;
                int lowTris = TriangleCount(low);
                after += lowTris;
                report.AppendLine(
                    $"    {src.name,-22} {srcTris,7} → {lowTris,7}  ({100f * lowTris / srcTris:F1}%)");
            }

            // 같은 경로에 이미 프리팹이 있으면 SaveAsPrefabAsset 이 GUID 를 지키며 덮어쓴다.
            // 재실행해도 이 프리팹을 참조하던 배선이 끊기지 않는다.
            PrefabUtility.SaveAsPrefabAsset(contents, target.OutputPrefab);
            report.AppendLine(
                $"    합계 {before} → {after} tris ({100f * after / before:F1}%)  →  {target.OutputPrefab}");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    /// <summary>
    /// 원본 메시를 <see cref="LodLevel"/> 로 감축해 <paramref name="folder"/> 아래 <c>.asset</c> 으로 굽는다.
    /// 이미 있으면 <b>그 오브젝트 안에 덮어써서</b> GUID 를 지킨다.
    /// </summary>
    static Mesh BakeLowPoly(Mesh src, string folder, int lodLevel)
    {
        var sourceFbx = System.IO.Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(src));
        var path = $"{folder}/{Sanitize(sourceFbx)}_{Sanitize(src.name)}_LOD{lodLevel}.asset";

        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        var dst = existing != null ? existing : new Mesh();
        Decimate(src, dst, lodLevel);

        if (existing == null)
            AssetDatabase.CreateAsset(dst, path);
        else
            EditorUtility.SetDirty(dst);

        return dst;
    }

    /// <summary>
    /// <see cref="MeshLodUtility.GenerateMeshLods"/> 로 LOD 체인을 만든 뒤 원하는 레벨의
    /// 인덱스만 뽑고, <b>거기서 실제로 쓰인 정점만 남겨</b> 새 메시로 압축한다.
    ///
    /// <para>정점 압축이 필요한 이유: Unity 의 Mesh LOD 는 정점 버퍼를 <b>그대로 공유</b>하고
    /// 인덱스 범위만 레벨별로 나눈다(실측: LOD2 인덱스가 여전히 전체 정점의 99.9% 범위를
    /// 훑는다). 인덱스만 복사하면 삼각형만 줄고 정점은 하나도 안 줄어든다.</para>
    /// </summary>
    public static void Decimate(Mesh src, Mesh dst, int lodLevel)
    {
        var work = Object.Instantiate(src);
        try
        {
            MeshLodUtility.GenerateMeshLods(work, LodLimit);
            int lod = Mathf.Clamp(lodLevel, 0, work.lodCount - 1);

            // 남길 정점을 등장 순서대로 모으고 옛 인덱스 → 새 인덱스 표를 만든다.
            var remap = new Dictionary<int, int>(work.vertexCount);
            var kept = new List<int>(work.vertexCount);
            var subIndices = new int[work.subMeshCount][];

            for (int s = 0; s < work.subMeshCount; s++)
            {
                var indices = work.GetIndices(s, lod, true);
                subIndices[s] = indices;
                for (int i = 0; i < indices.Length; i++)
                {
                    if (remap.ContainsKey(indices[i])) continue;
                    remap[indices[i]] = kept.Count;
                    kept.Add(indices[i]);
                }
            }

            dst.Clear();
            dst.name = src.name;
            dst.indexFormat = kept.Count > 65534 ? IndexFormat.UInt32 : IndexFormat.UInt16;

            dst.vertices = Gather(work.vertices, kept);
            AssignIfPresent(work.normals, kept, work.vertexCount, v => dst.normals = v);
            AssignIfPresent(work.tangents, kept, work.vertexCount, v => dst.tangents = v);
            AssignIfPresent(work.uv, kept, work.vertexCount, v => dst.uv = v);
            AssignIfPresent(work.uv2, kept, work.vertexCount, v => dst.uv2 = v);
            AssignIfPresent(work.uv3, kept, work.vertexCount, v => dst.uv3 = v);
            AssignIfPresent(work.uv4, kept, work.vertexCount, v => dst.uv4 = v);
            AssignIfPresent(work.colors, kept, work.vertexCount, v => dst.colors = v);

            CopySkin(work, dst, kept);
            dst.bindposes = work.bindposes;

            dst.subMeshCount = subIndices.Length;
            for (int s = 0; s < subIndices.Length; s++)
            {
                var indices = subIndices[s];
                var remapped = new int[indices.Length];
                for (int i = 0; i < indices.Length; i++) remapped[i] = remap[indices[i]];
                dst.SetTriangles(remapped, s, false);
            }

            dst.RecalculateBounds();
        }
        finally
        {
            Object.DestroyImmediate(work);
        }
    }

    /// <summary>
    /// 본 가중치를 옮긴다. 정점당 본 개수가 가변(최대 4)이라 <c>bonesPerVertex</c> 로 구간을
    /// 잘라 옮겨야 한다 — 레거시 <c>boneWeights</c> 는 4개로 잘라버린다.
    /// 본 인덱스는 손대지 않는다: <c>bindposes</c> 와 프리팹의 <c>bones</c> 배열이 그대로이기 때문.
    /// </summary>
    static void CopySkin(Mesh work, Mesh dst, List<int> kept)
    {
        var bonesPerVertex = work.GetBonesPerVertex();
        if (bonesPerVertex.Length != work.vertexCount) return;

        var allWeights = work.GetAllBoneWeights();

        var offsets = new int[work.vertexCount];
        int running = 0;
        for (int v = 0; v < work.vertexCount; v++)
        {
            offsets[v] = running;
            running += bonesPerVertex[v];
        }

        var newBonesPerVertex = new NativeArray<byte>(kept.Count, Allocator.Temp);
        var newWeights = new List<BoneWeight1>(kept.Count * 4);
        for (int k = 0; k < kept.Count; k++)
        {
            int v = kept[k];
            byte count = bonesPerVertex[v];
            newBonesPerVertex[k] = count;
            for (int j = 0; j < count; j++) newWeights.Add(allWeights[offsets[v] + j]);
        }

        var weightArray = new NativeArray<BoneWeight1>(newWeights.ToArray(), Allocator.Temp);
        try
        {
            dst.SetBoneWeights(newBonesPerVertex, weightArray);
        }
        finally
        {
            newBonesPerVertex.Dispose();
            weightArray.Dispose();
        }
    }

    /// <summary>
    /// 이번 실행이 만들지 않은 메시를 <c>Models/LowPoly</c> 에서 지운다. 감축 레벨을 바꾸면
    /// 파일명이 달라져 옛 레벨 메시가 남는데, 아무도 참조하지 않으면서 repo 만 불린다.
    /// </summary>
    static void PruneStale(HashSet<string> produced, StringBuilder report)
    {
        var folders = new HashSet<string>();
        foreach (var target in Targets) folders.Add(target.MeshFolder);

        foreach (var folder in folders)
        {
            if (!AssetDatabase.IsValidFolder(folder)) continue;
            foreach (var guid in AssetDatabase.FindAssets("t:Mesh", new[] { folder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (produced.Contains(path)) continue;
                AssetDatabase.DeleteAsset(path);
                report.AppendLine($"  버림(레벨 변경) {path}");
            }
        }
    }

    static void AssignIfPresent<T>(T[] source, List<int> kept, int vertexCount, System.Action<T[]> assign)
    {
        if (source == null || source.Length != vertexCount) return;
        assign(Gather(source, kept));
    }

    static T[] Gather<T>(T[] source, List<int> kept)
    {
        var result = new T[kept.Count];
        for (int i = 0; i < kept.Count; i++) result[i] = source[kept[i]];
        return result;
    }

    static int TriangleCount(Mesh mesh)
    {
        int total = 0;
        for (int s = 0; s < mesh.subMeshCount; s++) total += (int)(mesh.GetIndexCount(s) / 3);
        return total;
    }

    static string Sanitize(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
            sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.' ? c : '_');
        return sb.ToString();
    }

    static string ParentFolder(string assetPath)
    {
        int slash = assetPath.LastIndexOf('/');
        return slash < 0 ? assetPath : assetPath.Substring(0, slash);
    }

    static void EnsureFolder(string folder)
    {
        if (AssetDatabase.IsValidFolder(folder)) return;
        var parent = ParentFolder(folder);
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, folder.Substring(parent.Length + 1));
    }
}
