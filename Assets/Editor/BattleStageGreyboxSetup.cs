using System;
using System.Collections.Generic;
using System.IO;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// 전투 씬 <c>BattleSceneNanSu.unity</c> 의 지형을 조립하는 셋업 스크립트.
/// <b>형태는 <see cref="BattleStageLayouts"/> 가 정하고 이 파일은 그것을 씬 오브젝트로
/// 옮기기만 한다.</b> 레벨 디자인을 고칠 때 이 파일을 읽을 필요가 없게 하려는 분리다.
///
/// <para><b>세 구역이 서로 다른 맵이다.</b> 스테이지 1 은 성 바깥 진입로(선형), 2 는 성벽
/// 안뜰(지상 3구역 + 성벽 위 순찰로), 3 은 본성 내부(중정 축의 마디-고리)다. 셋이 같은
/// MedCastle 에셋 세트를 쓰므로 다운로드 비용은 늘지 않는다 — 자세한 근거는
/// <see cref="BattleStageLayouts"/> 주석.</para>
///
/// <para><b>지면은 Unity Terrain 이다.</b> 바닥 박스를 깔지 않고 구역마다 Terrain 하나를
/// 두어 MedCastle 의 terrain layer 넷(Grass · BrownMud · RockyPath · Cobblestone)으로 칠한다.
/// layer 를 <b>정확히 4개로 묶은 이유</b>는 URP 의 <c>TerrainLitAdd.shader</c> 가
/// <c>_Control(RGBA)</c> 하나로 <c>_Splat0~3</c> 을 제어하기 때문이다 — 5개부터는 지형을 한 번
/// 더 그리고 height blend 도 깨진다.</para>
///
/// <para><b>자동으로 실행되지 않는다.</b> <c>[InitializeOnLoad]</c> 도 postprocessor 도 달지
/// 않았다 — 아래 메뉴를 사람이 누를 때 또는 batchmode 진입점이 불릴 때만 돈다
/// (ASSET_PIPELINE.md 규칙 18 ②).</para>
///
/// <para><b>멱등하다.</b> 이름으로 찾아 없을 때만 만들고 있으면 값만 다시 대입한다.
/// Terrain 의 높이·splat 도 레이아웃만의 결정적 함수라 두 번 돌려도 같은 바이트가 나온다
/// (규칙 18 ①).</para>
/// </summary>
public static class BattleStageGreyboxSetup
{
    // ---- 경로 --------------------------------------------------------------

    const string ScenePath = "Assets/Scenes/BattleSceneNanSu.unity";
    const string SourceScenePath = "Assets/Scenes/SampleSceneChanpago.unity";
    const string SceneDataFolder = "Assets/Scenes/BattleSceneNanSu";
    const string NavMeshAssetPath =
        SceneDataFolder + "/NavMesh-BattleSceneNanSu.asset";
    const string MaterialFolder = "Assets/Environment/Materials";
    const string TerrainLayerFolder =
        "Assets/Environment/MedCastle/Source/Terrain/TerrainLayers";

    const string PlayerName = "Basic Character";
    const string CameraName = "Main Camera";
    const string LightName = "Directional Light";
    const string VolumeName = "Global Volume";
    const string NavMeshSurfaceName = "NavMesh Surface";
    const string StageAreasName = "Stage Areas";
    const string GameFlowName = "Game Flow";
    const string PlayerStartName = "PlayerStart";
    const string TerrainObjectName = "Terrain";
    const string ZoneSpawnsName = "ZoneSpawns";
    const string PlacedEnemiesName = "PlacedEnemies";
    const string InteractionsName = "Interactions";
    const string StagePortalName = "StagePortal";
    const int GroundLayer = 6;
    const string CrevasseCuttableLitShaderName =
        "NAN2026/Lit Crevasse Stencil";

    const string EnemyPrefabPath = "Assets/Prefabs/Enemy_Chaser.prefab";
    const string LootDropPrefabPath = "Assets/Prefabs/LootDrop_Temp.prefab";

    /// <summary>구역 사이 간격. 카메라 far clip 이 200 이라 서로 절대 안 보인다.</summary>
    const float StageSpacing = 500f;

    /// <summary>
    /// terrain layer 순서. <b>세 구역이 같은 순서로 같은 넷을 등록한다</b> — 그래야
    /// 머티리얼·텍스처가 완전히 공유되고, 스테이지별 차이는 splat 비율만으로 난다.
    /// </summary>
    static readonly string[] TerrainLayerNames =
        { "Grass", "BrownMud", "RockyPath", "Cobblestone" };

    const int LayerGrass = 0;
    const int LayerMud = 1;
    const int LayerRocky = 2;
    const int LayerCobble = 3;

    const int HeightmapResolution = 129;
    const int AlphamapResolution = 256;

    /// <summary>Terrain 의 y 스케일. 지금은 완전 평탄이라 쓰이지 않지만 0 일 수 없다.</summary>
    const float TerrainMaxHeight = 8f;

    /// <summary>
    /// 옛 정사각 아레나가 남긴 오브젝트들. 구역 형태가 통째로 바뀌었으므로 <b>이 이름
    /// 목록에 한해서만</b> 지운다 — 새로 만든 것이나 사람이 손으로 추가한 것은 건드리지 않는다.
    /// </summary>
    static readonly string[] LegacyObjectNames =
    {
        "Floor", "Highground",
        "Wall_Far_West", "Wall_Far_North", "Wall_Near_East", "Wall_Near_South",
        "Curb_Near_East", "Curb_Near_South",
        "Ramp_East", "Ramp_South",
        "Choke_North", "Choke_South",
        "Cover_01", "Cover_02", "Cover_03", "Cover_04",
        "Pillar_West", "Pillar_North",
        "SpawnPoints", "ExitPoint",
    };

    static readonly Dictionary<PrimitiveType, Mesh> primitiveMeshes = new();

    // ---- 메뉴 · batchmode 진입점 --------------------------------------------

    [MenuItem("Tools/NAN2026/Battle Stage/Generate Greybox")]
    public static void GenerateFromMenu() => Run(Generate, true);

    [MenuItem("Tools/NAN2026/Battle Stage/Validate Layout Data")]
    public static void ValidateLayoutsFromMenu() => Run(ValidateLayouts, true);

    [MenuItem("Tools/NAN2026/Battle Stage/Sync Player From SampleSceneChanpago")]
    public static void SyncPlayerFromMenu() => Run(SyncPlayer, true);

    [MenuItem("Tools/NAN2026/Battle Stage/Bake NavMesh")]
    public static void BakeNavMeshFromMenu() => Run(BakeNavMesh, true);

    public static void GenerateFromBatchMode() => RunBatch(Generate);

    public static void SyncPlayerFromBatchMode() => RunBatch(SyncPlayer);

    public static void BakeNavMeshFromBatchMode() => RunBatch(BakeNavMesh);

    static void RunBatch(Action action)
    {
        if (!Run(action, false))
            EditorApplication.Exit(1);
    }

    static bool Run(Action action, bool showDialogOnFailure)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            if (showDialogOnFailure)
            {
                EditorUtility.DisplayDialog(
                    "Battle stage setup failed",
                    exception.Message,
                    "OK");
            }

            return false;
        }
    }

    // ---- ⓪ 레이아웃 자기 검증 ------------------------------------------------

    /// <summary>
    /// 씬을 만들지 않고 <b>설계 숫자만</b> 검사한다. 좌표를 고친 직후 바로 돌려 보라는 용도다.
    /// </summary>
    static void ValidateLayouts()
    {
        int total = 0;
        foreach (BattleStageLayouts.Layout layout in BattleStageLayouts.All)
            total += ReportLayout(layout);

        if (total > 0)
        {
            throw new InvalidOperationException(
                $"레이아웃 규칙 위반 {total}건. 콘솔의 경고를 확인하세요.");
        }

        Debug.Log("NAN2026_BATTLE_STAGE_VALIDATE: PASS - 세 구역 모두 규칙을 지킵니다.");
    }

    /// <summary>
    /// 한 구역의 검사 결과를 콘솔에 낸다. 통과해도 <b>구역 간 거리 표를 함께 찍는다</b> —
    /// "위반 없음"만으로는 얼마나 여유가 있는지 알 수 없고, 그 여유가 곧 배치 자유도이기 때문이다.
    /// </summary>
    static int ReportLayout(BattleStageLayouts.Layout layout)
    {
        System.Text.StringBuilder report = new();
        report.AppendLine(
            $"[Stage {layout.Index}] {layout.Title} — " +
            $"{layout.TerrainSize.x:0}×{layout.TerrainSize.y:0}m, " +
            $"구역 {layout.Zones.Length}개, 적 {layout.EnemyCount}마리, " +
            $"전리품 {layout.LootDropCount}개");

        for (int i = 0; i < layout.Zones.Length; i++)
        {
            for (int j = i + 1; j < layout.Zones.Length; j++)
            {
                float distance = Vector2.Distance(
                    layout.Zones[i].Center, layout.Zones[j].Center);
                string mark = distance < BattleStageLayouts.MinZoneSeparation ? " ❌" : "";
                report.AppendLine(
                    $"    {layout.Zones[i].Name} ↔ {layout.Zones[j].Name}: {distance:0.0}m{mark}");
            }
        }

        List<string> problems = BattleStageLayouts.Validate(layout);
        if (problems.Count == 0)
        {
            Debug.Log(report.ToString().TrimEnd());
            return 0;
        }

        foreach (string problem in problems)
            report.AppendLine("    ⚠ " + problem);

        Debug.LogWarning(report.ToString().TrimEnd());
        return problems.Count;
    }

    // ---- ① 지형 생성 --------------------------------------------------------

    static void Generate()
    {
        Scene scene = EnsureBattleScene();
        EnsureSceneEssentials(scene);

        GreyboxMaterials materials = EnsureMaterials();
        TerrainLayer[] layers = LoadTerrainLayers();

        GameObject stageAreas = EnsureRoot(scene, StageAreasName);
        stageAreas.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

        GameObject flowObject = EnsureGameFlow(scene);
        GameFlowController flow = flowObject.GetComponent<GameFlowController>();

        int problemCount = 0;

        foreach (BattleStageLayouts.Layout layout in BattleStageLayouts.All)
        {
            GameObject stageRoot = EnsureChild(
                stageAreas.transform, StageRootName(layout.Index));
            stageRoot.transform.localPosition =
                new Vector3(StageSpacing * (layout.Index - 1), 0f, 0f);
            stageRoot.transform.localRotation = Quaternion.identity;
            stageRoot.transform.localScale = Vector3.one;
            stageRoot.SetActive(true);

            RemoveLegacyObjects(stageRoot.transform);

            BuildTerrain(stageRoot.transform, layout, layers);
            BuildWalls(stageRoot.transform, layout, materials);
            BuildPlatforms(stageRoot.transform, layout, materials);
            BuildCovers(stageRoot.transform, layout, materials);
            BuildRamps(stageRoot.transform, layout, materials);
            BuildZoneSpawns(stageRoot.transform, layout);
            BuildMarkers(stageRoot.transform, layout);
            BuildInteractions(stageRoot.transform, layout, flow, materials);
            BuildPlacedEnemies(stageRoot.transform, layout);

            problemCount += ReportLayout(layout);
        }

        EnsureNavMeshSurfaceObject(scene);
        WireStageAreas(scene);
        WirePlacedEnemies(scene);

        // 시작점이 옮겨졌으므로 편집 뷰에서도 플레이어·카메라를 거기에 맞춘다. 런타임에는
        // BattleStageAreas 가 다시 잡지만, 씬을 열었을 때 화면이 말이 되게 하려는 것이다.
        PlacePlayerAndCameraAtStart(scene);
        ConfigurePlayerCombatVisuals(scene);

        AssetDatabase.SaveAssets();
        SaveScene(scene);

        if (problemCount > 0)
        {
            throw new InvalidOperationException(
                $"지형은 생성했지만 레이아웃 규칙 위반이 {problemCount}건 있습니다. " +
                "콘솔 경고를 확인하고 BattleStageLayouts.cs 를 고치세요.");
        }

        Debug.Log(
            "NAN2026_BATTLE_STAGE_GENERATE: PASS - " +
            $"{BattleStageLayouts.StageCount}개 구역 생성 ({ScenePath}).");
    }

    /// <summary>
    /// 옛 정사각 아레나의 잔재를 지운다. 이름 목록에 든 것만 지우므로, 새 이름 체계로 만든
    /// 오브젝트와 사람이 손으로 추가한 것은 남는다.
    /// </summary>
    static void RemoveLegacyObjects(Transform stageRoot)
    {
        foreach (string name in LegacyObjectNames)
        {
            Transform legacy = stageRoot.Find(name);
            if (legacy != null)
                UnityEngine.Object.DestroyImmediate(legacy.gameObject);
        }
    }

    /// <summary>
    /// 컨테이너 안에서 <b>이번 레이아웃이 만들지 않은 자식을 지운다.</b>
    ///
    /// <para>레벨 디자인을 고치면 구역·단·경사로의 <b>이름 자체가 바뀐다</b> — 스테이지 3 이
    /// 정사각형에서 ㄱ자가 될 때 <c>Plat_UpperTerrace</c> 같은 것이 통째로 사라졌다. 이름으로
    /// 찾아 없을 때만 만드는 멱등 방식은 <b>사라진 것을 치우지 못하므로</b>, 옛 오브젝트가
    /// 유령처럼 남아 NavMesh 를 막는다. 여기서 그걸 막는다.</para>
    ///
    /// <para>지우는 범위를 <b>스크립트가 소유한 컨테이너 안으로만</b> 한정하는 것이 중요하다 —
    /// 사람이 손으로 씬에 추가한 것은 이 컨테이너 밖에 있으므로 건드리지 않는다.</para>
    /// </summary>
    static void PruneChildren(Transform container, HashSet<string> expected)
    {
        for (int i = container.childCount - 1; i >= 0; i--)
        {
            Transform child = container.GetChild(i);
            if (!expected.Contains(child.name))
                UnityEngine.Object.DestroyImmediate(child.gameObject);
        }
    }

    // ---- 경계벽 -------------------------------------------------------------

    /// <summary>
    /// 경계를 폴리곤의 변마다 하나씩 세운다.
    ///
    /// <para><b>카메라 쪽 변은 렌더러를 끄고 낮은 턱만 남긴다.</b> 고정 쿼터뷰라 카메라는 항상
    /// 플레이어의 남동쪽에 있으므로, 그쪽 벽을 그리면 플레이어가 가장자리에 붙었을 때 벽 뒤로
    /// 숨는다. 어느 변이 카메라 쪽인지는 <b>바깥 법선으로 계산</b>한다 — 손으로 지정하면
    /// 폴리곤을 고칠 때마다 틀린다.</para>
    /// </summary>
    static void BuildWalls(
        Transform root,
        BattleStageLayouts.Layout layout,
        GreyboxMaterials materials)
    {
        GameObject wallRoot = EnsureChild(root, "Boundary");
        ResetLocal(wallRoot.transform);

        HashSet<string> expected = new();

        for (int i = 0; i < layout.Walls.Length; i++)
        {
            BattleStageLayouts.Wall wall = layout.Walls[i];

            Vector2 delta = wall.B - wall.A;
            float length = delta.magnitude;
            if (length < 0.01f)
                continue;

            Vector2 direction = delta / length;

            // 폴리곤이 시계 반대 방향이므로 바깥 법선은 진행 방향을 −90° 돌린 것이다.
            Vector2 outward = new(direction.y, -direction.x);
            bool cameraSide =
                Vector2.Dot(outward, BattleStageLayouts.CameraDirection) > 0.3f;
            bool visible =
                wall.Visibility == BattleStageLayouts.WallVisibility.Always || !cameraSide;

            Vector2 center = (wall.A + wall.B) * 0.5f;
            Quaternion rotation = Quaternion.LookRotation(
                new Vector3(direction.x, 0f, direction.y), Vector3.up);

            string wallName = $"Wall_{i:00}";
            expected.Add(wallName);
            GameObject box = EnsureBox(wallRoot.transform, wallName, materials.Wall);
            box.transform.localPosition =
                new Vector3(center.x, wall.Height * 0.5f, center.y);
            box.transform.localRotation = rotation;
            box.transform.localScale = new Vector3(
                BattleStageLayouts.WallThickness, wall.Height, length);
            box.GetComponent<MeshRenderer>().enabled = visible;

            // 보이지 않는 벽 자리에는 턱을 덧대 바닥 끝이 낭떠러지로 읽히지 않게 한다.
            // 턱은 벽과 같은 자리를 차지하므로 이동을 더 막지 않는다.
            string curbName = $"Curb_{i:00}";
            if (visible)
            {
                Transform staleCurb = wallRoot.transform.Find(curbName);
                if (staleCurb != null)
                    UnityEngine.Object.DestroyImmediate(staleCurb.gameObject);
                continue;
            }

            GameObject curb = EnsureBox(wallRoot.transform, curbName, materials.Wall);
            curb.transform.localPosition = new Vector3(
                center.x, BattleStageLayouts.CurbHeight * 0.5f, center.y);
            curb.transform.localRotation = rotation;
            curb.transform.localScale = new Vector3(
                BattleStageLayouts.WallThickness, BattleStageLayouts.CurbHeight, length);
            expected.Add(curbName);
        }

        PruneChildren(wallRoot.transform, expected);
    }

    // ---- 단 · 경사로 --------------------------------------------------------

    static void BuildPlatforms(
        Transform root,
        BattleStageLayouts.Layout layout,
        GreyboxMaterials materials)
    {
        GameObject platformRoot = EnsureChild(root, "Platforms");
        ResetLocal(platformRoot.transform);

        HashSet<string> expected = new();

        foreach (BattleStageLayouts.Platform platform in layout.Platforms)
        {
            expected.Add(platform.Name);
            GameObject box = EnsureBox(
                platformRoot.transform, platform.Name, materials.Highground);
            box.layer = GroundLayer;
            box.transform.localPosition = new Vector3(
                platform.Center.x, platform.Height * 0.5f, platform.Center.y);
            box.transform.localRotation = Quaternion.identity;
            box.transform.localScale = new Vector3(
                platform.Size.x, platform.Height, platform.Size.y);
        }

        PruneChildren(platformRoot.transform, expected);
    }

    /// <summary>
    /// 낮은 엄폐물·칸막이. 높이가 1.2m 로 고정이라 <b>어디에 놓아도 카메라를 가리지 않는</b>
    /// 유일한 구조물이고, 그래서 지상의 공간 분할을 전부 이것으로 한다.
    /// </summary>
    static void BuildCovers(
        Transform root,
        BattleStageLayouts.Layout layout,
        GreyboxMaterials materials)
    {
        GameObject coverRoot = EnsureChild(root, "Covers");
        ResetLocal(coverRoot.transform);

        HashSet<string> expected = new();

        if (layout.Covers != null)
        {
            foreach (BattleStageLayouts.Cover cover in layout.Covers)
            {
                expected.Add(cover.Name);
                GameObject box = EnsureBox(coverRoot.transform, cover.Name, materials.Obstacle);
                box.transform.localPosition = new Vector3(
                    cover.Center.x,
                    cover.Ground + BattleStageLayouts.CoverHeight * 0.5f,
                    cover.Center.y);
                box.transform.localRotation = Quaternion.identity;
                box.transform.localScale = new Vector3(
                    cover.Size.x, BattleStageLayouts.CoverHeight, cover.Size.y);
            }
        }

        PruneChildren(coverRoot.transform, expected);
    }

    static void BuildRamps(
        Transform root,
        BattleStageLayouts.Layout layout,
        GreyboxMaterials materials)
    {
        GameObject rampRoot = EnsureChild(root, "Ramps");
        ResetLocal(rampRoot.transform);

        HashSet<string> expected = new();

        foreach (BattleStageLayouts.Ramp ramp in layout.Ramps)
        {
            expected.Add(ramp.Name);
            EnsureRamp(rampRoot.transform, ramp, materials.Ramp);
        }

        PruneChildren(rampRoot.transform, expected);
    }

    // ---- 구역 마커 ----------------------------------------------------------

    /// <summary>
    /// 구역마다 배치 지점 셋을 심는다. 개정 3 의 사전 배치가 이 지점을 쓴다 —
    /// 무리 하나가 구역 하나이고, 구역 사이 거리가 어그로 반경보다 크므로 각개격파가 성립한다.
    /// </summary>
    static void BuildZoneSpawns(Transform root, BattleStageLayouts.Layout layout)
    {
        GameObject spawnRoot = EnsureChild(root, ZoneSpawnsName);
        ResetLocal(spawnRoot.transform);

        // 패턴은 BattleStageLayouts 가 갖는다 — 검증기가 "엄폐물이 배치 지점을 덮는가"를
        // 보려면 같은 값을 알아야 하기 때문이다. 무작위를 쓰지 않아 재실행이 diff 를 만들지 않는다.
        HashSet<string> expectedZones = new();

        foreach (BattleStageLayouts.Zone zone in layout.Zones)
        {
            expectedZones.Add(zone.Name);
            GameObject zoneRoot = EnsureChild(spawnRoot.transform, zone.Name);
            zoneRoot.transform.localPosition =
                new Vector3(zone.Center.x, zone.Height, zone.Center.y);
            zoneRoot.transform.localRotation = Quaternion.identity;
            zoneRoot.transform.localScale = Vector3.one;

            HashSet<string> expectedSpawns = new();
            for (int i = 0; i < BattleStageLayouts.SpawnPattern.Length; i++)
            {
                string spawnName = $"Spawn_{i + 1:00}";
                expectedSpawns.Add(spawnName);
                Vector3 world = BattleStageLayouts.SpawnPosition(zone, i);
                EnsureMarker(
                    zoneRoot.transform,
                    spawnName,
                    world - zoneRoot.transform.localPosition,
                    Quaternion.identity);
            }

            PruneChildren(zoneRoot.transform, expectedSpawns);
        }

        PruneChildren(spawnRoot.transform, expectedZones);
    }

    static void BuildMarkers(Transform root, BattleStageLayouts.Layout layout)
    {
        EnsureMarker(
            root, PlayerStartName,
            layout.PlayerStart,
            Quaternion.Euler(0f, layout.PlayerStartYaw, 0f));
    }

    // ---- 적 사전 배치 --------------------------------------------------------

    /// <summary>
    /// 구역마다 적 무리를 놓는다(개정 3 의 사전 배치). 좌표는
    /// <see cref="BuildZoneSpawns"/> 가 심는 마커와 <b>같은</b>
    /// <see cref="BattleStageLayouts.SpawnPosition"/> 이다 — 마커는 설계 데이터로 남겨
    /// 두고(검증기 ③ 이 "엄폐물이 배치 지점을 덮는가"를 그걸로 본다) 적은 별도 컨테이너에
    /// 둔다. 그래야 적을 통째로 지웠다 다시 만들어도 설계가 남는다.
    ///
    /// <para><b>매니저를 스테이지 루트마다 하나씩</b> 둔다(§7-3 — "각 맵 루트가 자기 적
    /// 사전 배치 그룹을 포함한다"). 씬 전체에 하나만 두면 꺼져 있는 다른 구역의 적까지
    /// 한 집합이 되어, 스테이지 1 클리어에 갈 수도 없는 구역의 적이 필요해진다.</para>
    /// </summary>
    static void BuildPlacedEnemies(
        Transform stageRoot, BattleStageLayouts.Layout layout)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(EnemyPrefabPath);
        if (prefab == null)
        {
            throw new InvalidOperationException(
                "적 프리팹을 찾지 못했습니다: " + EnemyPrefabPath);
        }

        GameObject root = EnsureChild(stageRoot, PlacedEnemiesName);
        ResetLocal(root.transform);
        EnsureComponent<PlacedEnemyManager>(root);

        HashSet<string> expectedZones = new();

        foreach (BattleStageLayouts.Zone zone in layout.Zones)
        {
            expectedZones.Add(zone.Name);
            GameObject zoneRoot = EnsureChild(root.transform, zone.Name);
            ResetLocal(zoneRoot.transform);

            HashSet<string> expectedEnemies = new();
            for (int i = 0; i < BattleStageLayouts.SpawnPattern.Length; i++)
            {
                string enemyName = $"Enemy_{i + 1:00}";
                expectedEnemies.Add(enemyName);

                Vector3 position = BattleStageLayouts.SpawnPosition(zone, i);
                EnsureEnemy(
                    zoneRoot.transform,
                    enemyName,
                    prefab,
                    position,
                    FacingPlayerStart(position, layout));
            }

            PruneChildren(zoneRoot.transform, expectedEnemies);
        }

        PruneChildren(root.transform, expectedZones);
    }

    /// <summary>
    /// 적이 대기 중에 보는 방향 — 플레이어가 들어오는 쪽이다. 어그로가 걸리면 어차피
    /// 돌아서지만, 무리가 전부 같은 데를 보고 있어야 배치가 "지키고 있다"로 읽힌다.
    /// </summary>
    static Quaternion FacingPlayerStart(
        Vector3 position, BattleStageLayouts.Layout layout)
    {
        Vector3 toStart = layout.PlayerStart - position;
        toStart.y = 0f;
        return toStart.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(toStart, Vector3.up)
            : Quaternion.identity;
    }

    /// <summary>
    /// 프리팹 인스턴스를 <b>재사용한다.</b> 매번 새로 만들면 씬 안의 fileID 가 통째로
    /// 바뀌어 재실행마다 거대한 diff 가 난다(규칙 18 ①). 이름은 같은데 다른 프리팹의
    /// 인스턴스면 그때만 갈아끼운다.
    /// </summary>
    static void EnsureEnemy(
        Transform parent,
        string name,
        GameObject prefab,
        Vector3 localPosition,
        Quaternion localRotation)
    {
        Transform existing = parent.Find(name);
        if (existing != null)
        {
            string existingPath =
                PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(existing.gameObject);
            if (existingPath == EnemyPrefabPath)
            {
                existing.localPosition = localPosition;
                existing.localRotation = localRotation;
                existing.localScale = Vector3.one;
                existing.gameObject.SetActive(true);
                return;
            }

            UnityEngine.Object.DestroyImmediate(existing.gameObject);
        }

        GameObject enemy = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        if (enemy == null)
        {
            throw new InvalidOperationException(
                "적 프리팹 인스턴스를 만들지 못했습니다: " + EnemyPrefabPath);
        }

        enemy.name = name;
        enemy.transform.localPosition = localPosition;
        enemy.transform.localRotation = localRotation;
        enemy.transform.localScale = Vector3.one;
    }

    // ---- 지면 (Terrain) -----------------------------------------------------

    static TerrainLayer[] LoadTerrainLayers()
    {
        TerrainLayer[] layers = new TerrainLayer[TerrainLayerNames.Length];
        for (int i = 0; i < TerrainLayerNames.Length; i++)
        {
            string path = $"{TerrainLayerFolder}/{TerrainLayerNames[i]}.terrainlayer";
            layers[i] = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
            if (layers[i] == null)
            {
                throw new InvalidOperationException(
                    "terrain layer 를 찾지 못했습니다: " + path);
            }
        }

        return layers;
    }

    /// <summary>
    /// 구역마다 Terrain 하나. <b>완전히 평탄하다</b> — 높이차는 전부 단(Platform)과
    /// 경사로가 만든다. heightmap 은 수직 벽을 표현하지 못하고, 지면이 울퉁불퉁하면
    /// 이동 감각이 나빠지고 NavMesh 도 지저분해지기 때문이다.
    ///
    /// <para><b>그림자를 만들지 않는다.</b> 평탄한 지면이 드리울 그림자가 없는데 shadow pass
    /// 에 지형 전체를 한 번 더 그리는 것은 WebGL 에서 순손실이다.</para>
    /// </summary>
    static void BuildTerrain(
        Transform root,
        BattleStageLayouts.Layout layout,
        TerrainLayer[] layers)
    {
        EnsureFolder(SceneDataFolder);
        string dataPath = $"{SceneDataFolder}/Terrain-Stage{layout.Index:00}.asset";

        TerrainData data = AssetDatabase.LoadAssetAtPath<TerrainData>(dataPath);
        if (data == null)
        {
            data = new TerrainData();
            AssetDatabase.CreateAsset(data, dataPath);
        }

        data.heightmapResolution = HeightmapResolution;
        data.size = new Vector3(
            layout.TerrainSize.x, TerrainMaxHeight, layout.TerrainSize.y);

        // 완전 평탄. 0 을 쓰면 지면이 정확히 오브젝트의 y=0 과 같은 높이가 된다.
        int heightRes = data.heightmapResolution;
        float[,] heights = new float[heightRes, heightRes];
        data.SetHeights(0, 0, heights);

        data.terrainLayers = layers;
        data.alphamapResolution = AlphamapResolution;
        data.SetAlphamaps(0, 0, PaintSplat(layout));

        EditorUtility.SetDirty(data);

        GameObject terrainObject = EnsureChild(root, TerrainObjectName);
        terrainObject.transform.localPosition =
            new Vector3(layout.TerrainMin.x, 0f, layout.TerrainMin.y);
        terrainObject.transform.localRotation = Quaternion.identity;
        terrainObject.transform.localScale = Vector3.one;

        Terrain terrain = EnsureComponent<Terrain>(terrainObject);
        terrain.terrainData = data;
        // 머티리얼을 비워 두면 built-in 기본 terrain 셰이더로 떨어져 URP 에서 마젠타로
        // 그려진다. 우리 머티리얼을 명시적으로 물려 두면 그 사고가 없고, 세 구역이 하나를
        // 공유하므로 나중에 색조를 손볼 자리도 한 군데로 모인다.
        terrain.materialTemplate = EnsureTerrainMaterial();
        terrain.shadowCastingMode = ShadowCastingMode.Off;
        terrain.drawTreesAndFoliage = false;
        terrain.detailObjectDistance = 0f;
        terrain.treeDistance = 0f;
        // 카메라가 17.5m 거리라 이보다 멀리서 basemap 으로 떨어져도 보이지 않는다.
        terrain.basemapDistance = 120f;
        terrain.heightmapPixelError = 5f;

        TerrainCollider collider = EnsureComponent<TerrainCollider>(terrainObject);
        collider.terrainData = data;

        GameObjectUtility.SetStaticEditorFlags(
            terrainObject, StaticEditorFlags.ContributeGI);
    }

    /// <summary>
    /// splat 을 코드로 칠한다. <b>레이아웃만의 결정적 함수</b>라 두 번 돌려도 같은 결과가
    /// 나오고(규칙 18 ①), 동선이 바뀌면 길도 따라 바뀐다.
    ///
    /// <para>바탕 한 겹 위에 ① 구역을 잇는 <b>길</b>, ② 길 가장자리와 큰 얼룩의 <b>자갈</b>,
    /// ③ 경계 근처의 <b>가장자리 재질</b>을 얹고 정규화한다. 최종 룩은 브러시로 덧칠해
    /// 다듬는 것을 전제로 하며, 여기서는 "어디가 길인지 읽히는 상태"까지만 만든다.</para>
    /// </summary>
    static float[,,] PaintSplat(BattleStageLayouts.Layout layout)
    {
        int resolution = AlphamapResolution;
        int layerCount = TerrainLayerNames.Length;
        float[,,] map = new float[resolution, resolution, layerCount];

        int baseLayer = Array.IndexOf(TerrainLayerNames, layout.BaseLayer);
        if (baseLayer < 0)
            baseLayer = LayerGrass;
        int patchLayer = baseLayer == LayerGrass ? LayerCobble : LayerGrass;

        Vector2 size = layout.TerrainSize;
        Vector2 min = layout.TerrainMin;

        // 구역을 잇는 경로 선분. 여기서 멀어질수록 길이 옅어진다.
        List<(Vector2 A, Vector2 B)> segments = new();
        foreach ((int from, int to) in layout.Paths)
        {
            if (from < 0 || from >= layout.Zones.Length) continue;
            if (to < 0 || to >= layout.Zones.Length) continue;
            segments.Add((layout.Zones[from].Center, layout.Zones[to].Center));
        }

        for (int zi = 0; zi < resolution; zi++)
        {
            float worldZ = min.y + (zi + 0.5f) / resolution * size.y;

            for (int xi = 0; xi < resolution; xi++)
            {
                float worldX = min.x + (xi + 0.5f) / resolution * size.x;
                Vector2 point = new(worldX, worldZ);

                float[] weight = new float[layerCount];
                weight[baseLayer] = 1f;

                // ① 길 — 경로까지의 거리에 노이즈로 폭을 흔들어 직선으로 보이지 않게 한다.
                float distance = float.MaxValue;
                foreach ((Vector2 a, Vector2 b) in segments)
                    distance = Mathf.Min(distance, DistanceToSegment(point, a, b));

                float wobble =
                    Mathf.PerlinNoise(worldX * 0.14f + 3.3f, worldZ * 0.14f + 7.7f) - 0.5f;
                float pathWidth = 2.4f + wobble * 1.8f;
                const float pathFade = 3.0f;
                float pathWeight =
                    Mathf.Clamp01((pathWidth + pathFade - distance) / pathFade);
                // 제곱해서 가장자리를 빨리 죽인다. 선형이면 길이 번져 맵 전체가 흙이 된다.
                weight[LayerMud] += pathWeight * pathWeight * 2.2f;

                // ② 자갈 — 길 바로 바깥에 얇게 얹히고, 큰 저주파 얼룩으로 지면을 깬다.
                float edge = Mathf.Clamp01(
                    1f - Mathf.Abs(distance - (pathWidth + 1.6f)) / 2.6f);
                float blob = Mathf.Clamp01(
                    (Mathf.PerlinNoise(worldX * 0.045f + 31.7f, worldZ * 0.045f + 11.3f)
                        - 0.60f) * 5f);
                weight[LayerRocky] += edge * 0.35f + blob * 0.85f;

                // ③ 가장자리 재질 — 경계에 가까울수록, 그리고 노이즈가 허락할 때만.
                float toEdge = Mathf.Min(
                    Mathf.Min(worldX - min.x, min.x + size.x - worldX),
                    Mathf.Min(worldZ - min.y, min.y + size.y - worldZ));
                float rim = Mathf.Clamp01((9f - toEdge) / 9f);
                float rimNoise = Mathf.Clamp01(
                    (Mathf.PerlinNoise(worldX * 0.09f + 17.1f, worldZ * 0.09f + 23.9f)
                        - 0.42f) * 4f);
                weight[patchLayer] += rim * rimNoise * 1.6f;

                float total = 0f;
                for (int i = 0; i < layerCount; i++)
                    total += weight[i];
                if (total <= 0.0001f)
                {
                    weight[baseLayer] = 1f;
                    total = 1f;
                }

                for (int i = 0; i < layerCount; i++)
                    map[zi, xi, i] = weight[i] / total;
            }
        }

        return map;
    }

    static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float lengthSquared = ab.sqrMagnitude;
        if (lengthSquared <= 0.0001f)
            return Vector2.Distance(point, a);

        float t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / lengthSquared);
        return Vector2.Distance(point, a + ab * t);
    }

    // ---- 밟는 것들 ----------------------------------------------------------

    /// <summary>
    /// 걸어가서 밟는 임시 오브젝트 — 스테이지 출구와 위험 지대. 상시 버튼 패널 대신
    /// 이것들이 흐름을 움직이므로 전투 화면이 가려지지 않고, <b>맵을 실제로 돌아다녀야</b>
    /// 한 판이 끝난다.
    ///
    /// <para><b>필드 전리품은 더 이상 만들지 않는다.</b> §5-2 의 전리품은 원래
    /// <b>몬스터가 죽으며 떨구는 것</b>이고, 바닥에 미리 깔아 두던 <c>Loot_NN</c> 은 적이
    /// 없던 동안의 임시였다. 적이 배치된 지금은 <see cref="PlacedEnemyManager"/> 가
    /// 스테이지 시작 시 <see cref="BattleStageLayouts.Layout.LootDropCount"/> 마리를 뽑아
    /// 표시하고, 그 적이 죽는 자리에 떨군다. 남아 있던 옛 오브젝트는 아래에서 치운다.</para>
    /// </summary>
    static void BuildInteractions(
        Transform stageRoot,
        BattleStageLayouts.Layout layout,
        GameFlowController flow,
        GreyboxMaterials materials)
    {
        GameObject interactions = EnsureChild(stageRoot, InteractionsName);
        ResetLocal(interactions.transform);

        // 옛 필드 전리품을 치운다. 이름으로만 지우므로 사람이 추가한 것은 남는다.
        for (int i = 0; i < 8; i++)
        {
            Transform stale = interactions.transform.Find($"Loot_{i + 1:00}");
            if (stale != null)
                UnityEngine.Object.DestroyImmediate(stale.gameObject);
        }

        EnsurePortal(
            interactions.transform, StagePortalName, layout.Portal, flow, materials.Portal);

        // 게임 오버 화면도 걸어서 확인할 수 있게 위험 지대를 하나 둔다. 첫 구역에만 두면
        // 충분하고, 지우고 싶으면 이 호출만 지우면 된다.
        if (layout.Index == 1)
        {
            EnsureHazard(
                interactions.transform,
                "HazardPad",
                new Vector3(11f, 0f, -32f),
                flow,
                materials.Hazard);
        }
    }

    /// <summary>
    /// 스테이지 출구. <b>적을 전멸시켜야 열린다</b>(§4-3 — "배치된 적 전멸 = 클리어").
    /// 잠긴 동안은 밟아도 발동하지 않고, <see cref="PlacedEnemyManager"/> 의 전멸 판정이
    /// <see cref="TempStageTrigger.Unlock"/> 을 부른다.
    ///
    /// <para><b>Pad 는 늘 보이고 Beacon 만 나중에 켜진다.</b> 출구가 어디인지는 처음부터
    /// 알아야 동선을 정할 수 있고(§4-3 의 "어느 무리와 언제 싸울지를 플레이어가 정한다"),
    /// 열렸다는 사실은 그와 별개로 눈에 띄어야 하기 때문이다. 기둥이 솟는 것이 그 신호다.</para>
    /// </summary>
    static void EnsurePortal(
        Transform parent,
        string name,
        Vector3 groundPosition,
        GameFlowController flow,
        Material material)
    {
        GameObject portal = EnsureChild(parent, name);
        portal.transform.localPosition = groundPosition;
        portal.transform.localRotation = Quaternion.identity;
        portal.transform.localScale = Vector3.one;

        BoxCollider trigger = EnsureComponent<BoxCollider>(portal);
        trigger.isTrigger = true;
        trigger.size = new Vector3(3f, 3f, 3f);
        trigger.center = new Vector3(0f, 1.5f, 0f);

        GameObject pad = EnsureVisual(
            portal.transform, "Pad", PrimitiveType.Cube, material);
        pad.transform.localPosition = new Vector3(0f, 0.1f, 0f);
        pad.transform.localScale = new Vector3(3f, 0.2f, 3f);

        // 멀리서도 보이도록 기둥을 세운다. 포탈은 −X/+Z 쪽에 있어 캐릭터를 가리지 않는다.
        // 전멸 전에는 꺼져 있으므로 이 기둥이 곧 "열렸다"는 신호다.
        GameObject beacon = EnsureVisual(
            portal.transform, "Beacon", PrimitiveType.Cube, material);
        beacon.transform.localPosition = new Vector3(0f, 2f, 0f);
        beacon.transform.localScale = new Vector3(0.5f, 4f, 0.5f);

        TempStageTrigger behaviour = EnsureComponent<TempStageTrigger>(portal);
        behaviour.EditorAssign(
            TempStageTrigger.TriggerKind.StageClear,
            flow,
            visualObject: null,
            locksUntilCleared: true,
            unlockedVisualObject: beacon);
        EditorUtility.SetDirty(behaviour);
    }

    static void EnsureHazard(
        Transform parent,
        string name,
        Vector3 groundPosition,
        GameFlowController flow,
        Material material)
    {
        GameObject hazard = EnsureChild(parent, name);
        hazard.transform.localPosition = groundPosition;
        hazard.transform.localRotation = Quaternion.identity;
        hazard.transform.localScale = Vector3.one;

        BoxCollider trigger = EnsureComponent<BoxCollider>(hazard);
        trigger.isTrigger = true;
        trigger.size = new Vector3(4f, 3f, 4f);
        trigger.center = new Vector3(0f, 1.5f, 0f);

        GameObject pad = EnsureVisual(
            hazard.transform, "Pad", PrimitiveType.Cube, material);
        pad.transform.localPosition = new Vector3(0f, 0.06f, 0f);
        pad.transform.localScale = new Vector3(4f, 0.12f, 4f);

        TempStageTrigger behaviour = EnsureComponent<TempStageTrigger>(hazard);
        behaviour.EditorAssign(TempStageTrigger.TriggerKind.Hazard, flow, null);
        EditorUtility.SetDirty(behaviour);
    }

    // ---- ② 플레이어 동기화 --------------------------------------------------

    /// <summary>
    /// 플레이어·카메라·조명·Volume 을 <c>SampleSceneChanpago.unity</c> 에서 복사한다.
    /// 플레이어가 아직 개발 중이고 그 씬 안에서 만들어지고 있으므로, 값을 이쪽에 새로
    /// 적지 않고 <b>필요할 때 당겨온다.</b>
    ///
    /// <para><b>실시간 링크가 아니다.</b> 이 메뉴를 돌릴 때 한 번 당겨오는 동기화다.
    /// 근본 해결은 GAME_DESIGN.md §12-1 이 트랙 A 소유로 둔 <c>Player.prefab</c> 이며,
    /// 그게 생기면 이 함수는 prefab 인스턴스 한 줄로 줄어든다.</para>
    /// </summary>
    static void SyncPlayer()
    {
        Scene scene = EnsureBattleScene();
        EnsureSceneEssentials(scene);

        if (!File.Exists(SourceScenePath))
        {
            throw new InvalidOperationException(
                SourceScenePath + " 를 찾을 수 없어 플레이어를 동기화할 수 없습니다.");
        }

        Scene source = EditorSceneManager.OpenScene(
            SourceScenePath, OpenSceneMode.Additive);
        try
        {
            GameObject sourcePlayer = FindInScene(source, PlayerName);
            if (sourcePlayer == null)
            {
                throw new InvalidOperationException(
                    $"{SourceScenePath} 에서 '{PlayerName}' 를 찾지 못했습니다. " +
                    "원본 씬에서 플레이어 오브젝트 이름이 바뀐 것 같습니다.");
            }

            CopyPlayer(scene, sourcePlayer);
            CopyCamera(scene, FindInScene(source, CameraName));
            CopyLight(scene, FindInScene(source, LightName));
            CopyVolume(scene, FindInScene(source, VolumeName));
        }
        finally
        {
            // 남의 씬은 읽기만 한다 — 저장하지 않고 닫는다(규칙 5).
            if (source.IsValid() && source.isLoaded)
                EditorSceneManager.CloseScene(source, true);
        }

        PlacePlayerAndCameraAtStart(scene);
        ConfigurePlayerCombatVisuals(scene);
        WireStageAreas(scene);

        // 적 매니저의 추격 대상도 방금 복사한 플레이어를 가리켜야 한다 — 안 하면
        // 옛 참조가 남아 적이 대상을 잃는다.
        WirePlacedEnemies(scene);
        SaveScene(scene);

        Debug.Log(
            "NAN2026_BATTLE_STAGE_SYNC: PASS - 플레이어·카메라·조명·Volume 을 " +
            SourceScenePath + " 에서 복사했습니다(원본은 저장하지 않음).");
    }

    static void CopyPlayer(Scene scene, GameObject sourcePlayer)
    {
        GameObject player = EnsureRoot(scene, PlayerName);

        CharacterController sourceController =
            sourcePlayer.GetComponent<CharacterController>();
        if (sourceController != null)
        {
            EditorUtility.CopySerialized(
                sourceController, EnsureComponent<CharacterController>(player));
        }

        WebGLTestPlayerController sourceMovement =
            sourcePlayer.GetComponent<WebGLTestPlayerController>();
        if (sourceMovement == null)
        {
            throw new InvalidOperationException(
                "원본 플레이어에 WebGLTestPlayerController 가 없습니다.");
        }

        WebGLTestPlayerController movement =
            EnsureComponent<WebGLTestPlayerController>(player);
        EditorUtility.CopySerialized(sourceMovement, movement);

        WarnAboutUncopiedComponents(sourcePlayer);

        Transform sourceVisual = FindPrefabInstanceChild(sourcePlayer.transform);
        if (sourceVisual == null)
        {
            throw new InvalidOperationException(
                "원본 플레이어 밑에서 비주얼 prefab 인스턴스를 찾지 못했습니다.");
        }

        string visualPrefabPath =
            PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(sourceVisual.gameObject);
        GameObject visualPrefab =
            AssetDatabase.LoadAssetAtPath<GameObject>(visualPrefabPath);
        if (visualPrefab == null)
        {
            throw new InvalidOperationException(
                "비주얼 prefab 을 로드하지 못했습니다: " + visualPrefabPath);
        }

        GameObject visual = EnsureVisualInstance(
            scene, player.transform, visualPrefab, visualPrefabPath,
            sourceVisual.gameObject.name);
        visual.transform.localPosition = sourceVisual.localPosition;
        visual.transform.localRotation = sourceVisual.localRotation;
        visual.transform.localScale = sourceVisual.localScale;

        // CopySerialized 가 followCamera·animator 까지 복사했는데 그 참조는 원본 씬의
        // 오브젝트를 가리켜 무효다. 이 씬의 것으로 다시 붙인다.
        SerializedObject serialized = new(movement);
        serialized.FindProperty("followCamera").objectReferenceValue =
            EnsureRoot(scene, CameraName).transform;
        serialized.FindProperty("animator").objectReferenceValue =
            visual.GetComponent<Animator>();
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>
    /// 복사 규칙이 없는 컴포넌트가 원본 루트에 붙어 있으면 알린다. 조용히 빠뜨리면
    /// Battle 씬의 플레이어가 원본과 다르게 동작하는데 아무도 모른다.
    /// </summary>
    static void WarnAboutUncopiedComponents(GameObject sourcePlayer)
    {
        foreach (Component component in sourcePlayer.GetComponents<Component>())
        {
            if (component == null ||
                component is Transform ||
                component is CharacterController ||
                component is WebGLTestPlayerController)
            {
                continue;
            }

            Debug.LogWarning(
                "[BattleStage] 원본 플레이어 루트에 복사 규칙이 없는 컴포넌트가 " +
                $"있습니다: {component.GetType().Name}. Battle 씬에는 반영되지 " +
                "않았으니 필요하면 이 스크립트에 복사 규칙을 추가하세요.");
        }
    }

    static GameObject EnsureVisualInstance(
        Scene scene,
        Transform parent,
        GameObject visualPrefab,
        string visualPrefabPath,
        string visualName)
    {
        Transform existing = parent.Find(visualName);
        if (existing != null)
        {
            string existingPath =
                PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(existing.gameObject);
            if (existingPath == visualPrefabPath)
                return existing.gameObject;

            UnityEngine.Object.DestroyImmediate(existing.gameObject);
        }

        GameObject visual =
            (GameObject)PrefabUtility.InstantiatePrefab(visualPrefab, scene);
        if (visual == null)
        {
            throw new InvalidOperationException(
                "비주얼 prefab 인스턴스를 만들지 못했습니다: " + visualPrefabPath);
        }

        visual.name = visualName;
        visual.transform.SetParent(parent, false);
        return visual;
    }

    static void CopyCamera(Scene scene, GameObject sourceCameraObject)
    {
        if (sourceCameraObject == null)
            return;

        GameObject cameraObject = EnsureRoot(scene, CameraName);
        cameraObject.tag = "MainCamera";

        Camera sourceCamera = sourceCameraObject.GetComponent<Camera>();
        if (sourceCamera != null)
        {
            EditorUtility.CopySerialized(
                sourceCamera, EnsureComponent<Camera>(cameraObject));
        }

        UniversalAdditionalCameraData sourceData =
            sourceCameraObject.GetComponent<UniversalAdditionalCameraData>();
        if (sourceData != null)
        {
            EditorUtility.CopySerialized(
                sourceData, EnsureComponent<UniversalAdditionalCameraData>(cameraObject));
        }

        EnsureComponent<AudioListener>(cameraObject);
    }

    static void CopyLight(Scene scene, GameObject sourceLightObject)
    {
        if (sourceLightObject == null)
            return;

        GameObject lightObject = EnsureRoot(scene, LightName);

        Light sourceLight = sourceLightObject.GetComponent<Light>();
        if (sourceLight != null)
        {
            EditorUtility.CopySerialized(
                sourceLight, EnsureComponent<Light>(lightObject));
        }

        UniversalAdditionalLightData sourceData =
            sourceLightObject.GetComponent<UniversalAdditionalLightData>();
        if (sourceData != null)
        {
            EditorUtility.CopySerialized(
                sourceData, EnsureComponent<UniversalAdditionalLightData>(lightObject));
        }

        lightObject.transform.SetPositionAndRotation(
            sourceLightObject.transform.position, sourceLightObject.transform.rotation);
    }

    static void CopyVolume(Scene scene, GameObject sourceVolumeObject)
    {
        if (sourceVolumeObject == null)
            return;

        Volume sourceVolume = sourceVolumeObject.GetComponent<Volume>();
        if (sourceVolume == null)
            return;

        GameObject volumeObject = EnsureRoot(scene, VolumeName);
        Volume volume = EnsureComponent<Volume>(volumeObject);
        volume.isGlobal = sourceVolume.isGlobal;
        volume.priority = sourceVolume.priority;
        volume.blendDistance = sourceVolume.blendDistance;
        volume.weight = sourceVolume.weight;
        volume.sharedProfile = sourceVolume.sharedProfile;
        EditorUtility.SetDirty(volume);
    }

    /// <summary>
    /// 편집 모드에서 씬을 열었을 때도 화면이 말이 되게 플레이어와 카메라를 Stage 1
    /// 시작점에 맞춰 둔다. 런타임에는 <c>BattleStageAreas</c> 와 컨트롤러가 다시 잡는다.
    /// </summary>
    static void PlacePlayerAndCameraAtStart(Scene scene)
    {
        GameObject player = FindRoot(scene, PlayerName);
        Transform start = FindStagePlayerStart(scene, 1);
        if (player == null || start == null)
            return;

        player.transform.SetPositionAndRotation(start.position, start.rotation);

        WebGLTestPlayerController movement =
            player.GetComponent<WebGLTestPlayerController>();
        GameObject cameraObject = FindRoot(scene, CameraName);
        if (movement == null || cameraObject == null)
            return;

        SerializedObject serialized = new(movement);
        Vector3 offset = serialized.FindProperty("cameraOffset").vector3Value;
        if (offset.sqrMagnitude <= 0.0001f)
            return;

        cameraObject.transform.SetPositionAndRotation(
            start.position + Vector3.up * 0.8f + offset,
            Quaternion.LookRotation(-offset, Vector3.up));
    }

    /// <summary>
    /// 이 씬에서 플레이어의 전투 <b>비주얼</b>이 제대로 보이도록 맞춘다.
    ///
    /// <para><b>① 판정 디버그 선을 끈다.</b> <see cref="CombatHitboxDebugSettings"/> 는
    /// 기본값이 켬이라, 플레이어의 공격 부채꼴 · E 스킬의 쐐기와 충격파 · 적의 공격 부채꼴이
    /// 전부 <b>빨간 선</b>으로 그려진다. 판정을 눈으로 맞추던 동안에는 그게 목적이었지만,
    /// 지금 이 씬은 실제 이펙트가 보여야 하는 화면이고 디버그 선이 그 위를 덮는다.
    /// 컴포넌트를 지우지는 않는다 — 판정을 다시 봐야 할 때 Inspector 체크박스 하나로
    /// 되돌릴 수 있어야 한다.</para>
    ///
    /// <para><b>② 그을림 VFX 가 이 씬의 지면을 보게 한다.</b>
    /// <see cref="DarkKnightGroundScorchVfx"/> 는 지면을 레이캐스트로 찾는데 기본 마스크가
    /// <c>Ground</c> 뿐이다. 그런데 이 씬의 Terrain · 단 · 경사로는 전부 <c>Default</c> 라
    /// 레이캐스트가 실패해 <b>E 스킬의 그을림과 충격파가 통째로 안 나온다.</b></para>
    ///
    /// <para><b>지형을 <c>Ground</c> 로 옮기지 않는 이유</b> — 충돌 매트릭스에서
    /// <c>Player(7) × Ground(6)</c> 이 꺼져 있는데 적 프리팹이 layer 7 이다. 지형을 옮기면
    /// 적이 지형과 물리 충돌하지 않게 된다.</para>
    ///
    /// <para><b>프리팹이 아니라 씬 인스턴스에 쓰는 이유</b> — <c>DarkKnightMalePlayerVisual</c>
    /// 은 이 씬만의 것이 아니다. 프리팹을 고치면 <c>SampleSceneChanpago</c> 의 동작까지
    /// 바뀌고(거기 <c>Test Box</c> 들이 Default 라 없던 그을림이 생긴다), 저장할 때마다
    /// 재직렬화 부산물이 남아 남의 작업과 충돌한다. 씬 override 로 두면 <b>이 씬 안에서만</b>
    /// 달라진다.</para>
    /// </summary>
    static void ConfigurePlayerCombatVisuals(Scene scene)
    {
        GameObject player = FindRoot(scene, PlayerName);
        if (player == null)
            return;

        CombatHitboxDebugSettings settings =
            EnsureComponent<CombatHitboxDebugSettings>(player);
        SerializedObject serialized = new(settings);
        serialized.FindProperty("showAllCombatHitboxes").boolValue = false;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(settings);

        DarkKnightGroundScorchVfx scorch =
            player.GetComponentInChildren<DarkKnightGroundScorchVfx>(true);
        if (scorch == null)
        {
            Debug.LogWarning(
                "[BattleStage] 플레이어 밑에서 DarkKnightGroundScorchVfx 를 찾지 못했습니다. " +
                "E 스킬 그을림이 나오지 않을 수 있습니다.");
            return;
        }

        SerializedObject scorchSerialized = new(scorch);
        SerializedProperty mask = scorchSerialized.FindProperty("groundLayers");
        int desired = mask.intValue | (1 << 0);   // + Default
        if (mask.intValue == desired)
            return;

        mask.intValue = desired;
        scorchSerialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(scorch);
    }

    // ---- ③ NavMesh 베이크 ---------------------------------------------------

    /// <summary>
    /// 세 구역을 한 번에 굽는다.
    ///
    /// <para><b>수집 기준을 콜라이더로 둔다.</b> 경계벽 일부는 렌더러를 꺼 뒀으므로 렌더
    /// 메시로 수집하면 그 벽이 NavMesh 에서 빠져 적이 아레나 밖으로 나간다. 콜라이더
    /// 기준이면 플레이어가 부딪히는 것과 적이 피하는 것이 정확히 같아진다. 지면은
    /// <c>TerrainCollider</c> 로 잡힌다.</para>
    ///
    /// <para><b>NavMeshData 는 있으면 덮어쓴다.</b> 에셋을 지우고 다시 만들면 GUID 가 새로
    /// 발급돼 씬의 참조가 통째로 바뀐다(규칙 18 ①).</para>
    /// </summary>
    static void BakeNavMesh()
    {
        Scene scene = EnsureBattleScene();
        GameObject surfaceObject = EnsureNavMeshSurfaceObject(scene);
        NavMeshSurface surface = EnsureComponent<NavMeshSurface>(surfaceObject);

        GameObject stageAreas = FindRoot(scene, StageAreasName);
        List<KeyValuePair<GameObject, bool>> previousActive = new();
        if (stageAreas != null)
        {
            foreach (Transform child in stageAreas.transform)
            {
                previousActive.Add(
                    new KeyValuePair<GameObject, bool>(
                        child.gameObject, child.gameObject.activeSelf));
                child.gameObject.SetActive(true);

                // ★ 적은 빼고 굽는다. 수집 기준이 콜라이더인데(useGeometry =
                // PhysicsColliders, layerMask = ~0) 적에게도 CapsuleCollider 가 있어,
                // 켜 둔 채로 구우면 배치 자리마다 NavMesh 에 구멍이 뚫린다. 그러면
                // 적이 자기 자리에서 NavMesh 에 올라가지 못하는데, 이 증상은
                // "길찾기가 이상하다"로 오진하기 쉽다.
                Transform enemies = child.Find(PlacedEnemiesName);
                if (enemies == null)
                    continue;

                previousActive.Add(
                    new KeyValuePair<GameObject, bool>(
                        enemies.gameObject, enemies.gameObject.activeSelf));
                enemies.gameObject.SetActive(false);
            }
        }

        try
        {
            surface.BuildNavMesh();
        }
        finally
        {
            // 역순으로 되돌린다. 스테이지 루트를 먼저 켠 뒤 그 안의 적 컨테이너를
            // 껐으므로, 복원도 안쪽부터 해야 순서가 맞는다.
            for (int i = previousActive.Count - 1; i >= 0; i--)
                previousActive[i].Key.SetActive(previousActive[i].Value);
        }

        NavMeshData baked = surface.navMeshData;
        if (baked == null)
        {
            throw new InvalidOperationException(
                "NavMesh 베이크 결과가 비었습니다. 지형이 생성됐는지 확인하세요.");
        }

        NavMeshData stored = AssetDatabase.LoadAssetAtPath<NavMeshData>(NavMeshAssetPath);
        if (stored == null)
        {
            // 빈 데이터를 먼저 만들어 두고 CopySerialized 로 채운다. 갓 구운 객체를
            // CreateAsset 으로 바로 저장하면 그 결과가 CopySerialized 경로와 미세하게
            // 달라 첫 베이크와 두 번째 베이크 사이에 한 번 diff 가 뜬다.
            EnsureFolder(SceneDataFolder);
            stored = new NavMeshData();
            AssetDatabase.CreateAsset(stored, NavMeshAssetPath);
        }

        EditorUtility.CopySerialized(baked, stored);
        EditorUtility.SetDirty(stored);
        surface.RemoveData();
        surface.navMeshData = stored;
        surface.AddData();

        AssetDatabase.SaveAssets();
        SaveScene(scene);

        Bounds bounds = stored.sourceBounds;
        Debug.Log(
            "NAN2026_BATTLE_STAGE_BAKE: PASS - " +
            $"{NavMeshAssetPath} 갱신. sourceBounds size=" +
            $"({bounds.size.x:0.0}, {bounds.size.y:0.0}, {bounds.size.z:0.0}).");
    }

    static GameObject EnsureNavMeshSurfaceObject(Scene scene)
    {
        GameObject surfaceObject = EnsureRoot(scene, NavMeshSurfaceName);
        surfaceObject.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        surfaceObject.transform.localScale = Vector3.one;

        NavMeshSurface surface = EnsureComponent<NavMeshSurface>(surfaceObject);
        surface.collectObjects = CollectObjects.All;
        surface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;
        surface.layerMask = ~0;
        EditorUtility.SetDirty(surface);
        return surfaceObject;
    }

    // ---- 씬 · 오브젝트 헬퍼 -------------------------------------------------

    static Scene EnsureBattleScene()
    {
        Scene active = SceneManager.GetActiveScene();
        if (active.IsValid() && active.path == ScenePath)
            return active;

        if (active.IsValid() && active.isDirty)
        {
            throw new InvalidOperationException(
                "열려 있는 씬에 저장하지 않은 변경이 있습니다. 저장하거나 되돌린 뒤 " +
                "다시 실행하세요.");
        }

        if (File.Exists(ScenePath))
            return EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        Scene created = EditorSceneManager.NewScene(
            NewSceneSetup.EmptyScene, NewSceneMode.Single);
        EnsureFolder("Assets/Scenes");
        if (!EditorSceneManager.SaveScene(created, ScenePath))
            throw new InvalidOperationException(ScenePath + " 를 만들지 못했습니다.");

        return created;
    }

    /// <summary>
    /// 카메라·조명·Volume 이 <b>없을 때만</b> 기본값으로 만든다. 이미 있으면 값을 건드리지
    /// 않는다 — 플레이어 동기화가 채워 넣은 값을 지형 생성이 되돌리면 안 되기 때문이다.
    /// </summary>
    static void EnsureSceneEssentials(Scene scene)
    {
        GameObject cameraObject = EnsureRoot(scene, CameraName);
        cameraObject.tag = "MainCamera";
        if (cameraObject.GetComponent<Camera>() == null)
        {
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = 45f;
            camera.nearClipPlane = 0.2f;
            camera.farClipPlane = 200f;
            cameraObject.AddComponent<UniversalAdditionalCameraData>();
        }

        EnsureComponent<AudioListener>(cameraObject);

        GameObject lightObject = EnsureRoot(scene, LightName);
        if (lightObject.GetComponent<Light>() == null)
        {
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.shadows = LightShadows.Soft;
            lightObject.AddComponent<UniversalAdditionalLightData>();
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        }

        GameObject volumeObject = EnsureRoot(scene, VolumeName);
        if (volumeObject.GetComponent<Volume>() == null)
            volumeObject.AddComponent<Volume>().isGlobal = true;
    }

    /// <summary>
    /// 흐름 상태 머신을 씬에 얹는다. <c>FlowPlaceholderUI</c> 는 IMGUI 버튼으로 전이를
    /// 눌러 볼 수 있게 하는 임시 화면이며, 실제 UI 가 붙으면 이 컴포넌트만 지우면 된다.
    /// </summary>
    static GameObject EnsureGameFlow(Scene scene)
    {
        GameObject flowObject = EnsureRoot(scene, GameFlowName);
        flowObject.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

        GameFlowController flow = EnsureComponent<GameFlowController>(flowObject);
        SerializedObject serialized = new(flow);
        serialized.FindProperty("stageCount").intValue = BattleStageLayouts.StageCount;
        serialized.ApplyModifiedPropertiesWithoutUndo();

        // 이 씬에서는 필드의 전리품과 포탈이 흐름을 움직이므로 전투 중 버튼이 필요 없다.
        FlowPlaceholderUI placeholderUI = EnsureComponent<FlowPlaceholderUI>(flowObject);
        SerializedObject placeholderSerialized = new(placeholderUI);
        placeholderSerialized.FindProperty("showBattleButtons").boolValue = false;
        placeholderSerialized.ApplyModifiedPropertiesWithoutUndo();

        FlowTimeScaleDriver timeScaleDriver =
            EnsureComponent<FlowTimeScaleDriver>(flowObject);
        timeScaleDriver.EditorAssign(flow);
        EditorUtility.SetDirty(timeScaleDriver);

        return flowObject;
    }

    /// <summary>
    /// <c>BattleStageAreas</c> 의 참조를 씬 상태에서 다시 계산해 채운다. 지형 생성과
    /// 플레이어 동기화 어느 쪽을 돌려도 마지막에 이걸 부르므로 배선이 맞는다.
    /// </summary>
    static void WireStageAreas(Scene scene)
    {
        GameObject stageAreasObject = FindRoot(scene, StageAreasName);
        if (stageAreasObject == null)
            return;

        BattleStageAreas areas = EnsureComponent<BattleStageAreas>(stageAreasObject);

        int count = BattleStageLayouts.StageCount;
        Transform[] roots = new Transform[count];
        Transform[] starts = new Transform[count];
        for (int stage = 1; stage <= count; stage++)
        {
            Transform root = stageAreasObject.transform.Find(StageRootName(stage));
            roots[stage - 1] = root;
            starts[stage - 1] = root != null ? root.Find(PlayerStartName) : null;
        }

        GameObject player = FindRoot(scene, PlayerName);
        GameObject flowObject = FindRoot(scene, GameFlowName);

        areas.EditorAssign(
            roots,
            starts,
            player != null ? player.transform : null,
            flowObject != null ? flowObject.GetComponent<GameFlowController>() : null);
        EditorUtility.SetDirty(areas);
    }

    /// <summary>
    /// 스테이지마다 놓인 <see cref="PlacedEnemyManager"/> 의 참조를 씬 상태에서 다시
    /// 계산해 채운다. <see cref="WireStageAreas"/> 와 같은 이유로 분리돼 있다 — 지형
    /// 생성과 플레이어 동기화 어느 쪽을 돌려도 마지막에 부르면 배선이 맞는다.
    /// </summary>
    static void WirePlacedEnemies(Scene scene)
    {
        GameObject stageAreasObject = FindRoot(scene, StageAreasName);
        if (stageAreasObject == null)
            return;

        GameObject player = FindRoot(scene, PlayerName);
        GameObject flowObject = FindRoot(scene, GameFlowName);
        GameFlowController flow = flowObject != null
            ? flowObject.GetComponent<GameFlowController>()
            : null;
        TempStageTrigger lootDrop = LoadLootDropPrefab();

        foreach (BattleStageLayouts.Layout layout in BattleStageLayouts.All)
        {
            Transform stageRoot =
                stageAreasObject.transform.Find(StageRootName(layout.Index));
            if (stageRoot == null)
                continue;

            Transform enemiesRoot = stageRoot.Find(PlacedEnemiesName);
            if (enemiesRoot == null)
                continue;

            PlacedEnemyManager manager =
                EnsureComponent<PlacedEnemyManager>(enemiesRoot.gameObject);
            manager.EditorAssign(
                player != null ? player.transform : null,
                flow,
                layout.LootDropCount,
                lootDrop,
                FindStageExitGate(stageRoot));
            EditorUtility.SetDirty(manager);
        }
    }

    static TempStageTrigger FindStageExitGate(Transform stageRoot)
    {
        Transform interactions = stageRoot.Find(InteractionsName);
        Transform portal =
            interactions != null ? interactions.Find(StagePortalName) : null;
        return portal != null ? portal.GetComponent<TempStageTrigger>() : null;
    }

    /// <summary>
    /// 적이 죽는 자리에 놓을 전리품 프리팹. 없으면 <see cref="PlacedEnemyManager"/> 가
    /// 로그로 대신하므로 <b>치명적이지 않다</b> — 경고만 남기고 넘어간다.
    /// </summary>
    static TempStageTrigger LoadLootDropPrefab()
    {
        GameObject prefab =
            AssetDatabase.LoadAssetAtPath<GameObject>(LootDropPrefabPath);
        if (prefab == null)
        {
            Debug.LogWarning(
                $"[BattleStage] {LootDropPrefabPath} 를 찾지 못했습니다. " +
                "전리품 드롭이 로그로만 남습니다.");
            return null;
        }

        TempStageTrigger trigger = prefab.GetComponent<TempStageTrigger>();
        if (trigger == null)
        {
            Debug.LogWarning(
                $"[BattleStage] {LootDropPrefabPath} 에 TempStageTrigger 가 없습니다. " +
                "전리품 드롭이 로그로만 남습니다.");
        }

        return trigger;
    }

    static string StageRootName(int stage) => $"Stage_{stage:00}";

    static Transform FindStagePlayerStart(Scene scene, int stage)
    {
        GameObject stageAreasObject = FindRoot(scene, StageAreasName);
        Transform root = stageAreasObject != null
            ? stageAreasObject.transform.Find(StageRootName(stage))
            : null;
        return root != null ? root.Find(PlayerStartName) : null;
    }

    static void SaveScene(Scene scene)
    {
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene))
            throw new InvalidOperationException(scene.path + " 저장에 실패했습니다.");
    }

    static GameObject FindRoot(Scene scene, string name)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == name)
                return root;
        }

        return null;
    }

    static GameObject EnsureRoot(Scene scene, string name)
    {
        GameObject existing = FindRoot(scene, name);
        if (existing != null)
            return existing;

        GameObject created = new(name);
        SceneManager.MoveGameObjectToScene(created, scene);
        return created;
    }

    static GameObject EnsureChild(Transform parent, string name)
    {
        Transform existing = parent.Find(name);
        if (existing != null)
            return existing.gameObject;

        GameObject created = new(name);
        created.transform.SetParent(parent, false);
        return created;
    }

    static void ResetLocal(Transform target)
    {
        target.localPosition = Vector3.zero;
        target.localRotation = Quaternion.identity;
        target.localScale = Vector3.one;
    }

    static T EnsureComponent<T>(GameObject target) where T : Component
    {
        T component = target.GetComponent<T>();
        return component != null ? component : target.AddComponent<T>();
    }

    static GameObject FindInScene(Scene scene, string name)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            GameObject found = FindInHierarchy(root.transform, name);
            if (found != null)
                return found;
        }

        return null;
    }

    static GameObject FindInHierarchy(Transform current, string name)
    {
        if (current.name == name)
            return current.gameObject;

        for (int i = 0; i < current.childCount; i++)
        {
            GameObject found = FindInHierarchy(current.GetChild(i), name);
            if (found != null)
                return found;
        }

        return null;
    }

    static Transform FindPrefabInstanceChild(Transform parent)
    {
        for (int i = 0; i < parent.childCount; i++)
        {
            Transform child = parent.GetChild(i);
            if (PrefabUtility.IsAnyPrefabInstanceRoot(child.gameObject))
                return child;
        }

        return null;
    }

    // ---- primitive 헬퍼 -----------------------------------------------------

    static GameObject EnsureBox(Transform parent, string name, Material material)
    {
        GameObject box = EnsureChild(parent, name);

        MeshFilter filter = EnsureComponent<MeshFilter>(box);
        Mesh cube = GetPrimitiveMesh(PrimitiveType.Cube);
        if (filter.sharedMesh != cube)
            filter.sharedMesh = cube;

        MeshRenderer renderer = EnsureComponent<MeshRenderer>(box);
        if (renderer.sharedMaterial != material)
            renderer.sharedMaterial = material;
        renderer.enabled = true;

        EnsureComponent<BoxCollider>(box);
        GameObjectUtility.SetStaticEditorFlags(box, StaticEditorFlags.BatchingStatic);
        return box;
    }

    /// <summary>
    /// 낮은 지점과 높은 지점을 잇는 경사로를 놓는다. 회전은 두 점을 잇는 방향으로
    /// <c>LookRotation</c> 을 써서 구하므로 부호를 손으로 맞출 일이 없고, 큐브의 윗면이
    /// 두 점을 지나도록 두께의 절반만큼 아래로 내린다.
    /// </summary>
    static void EnsureRamp(
        Transform parent, BattleStageLayouts.Ramp definition, Material material)
    {
        const float thickness = 0.5f;
        const float embed = 0.6f;   // 축 방향으로 늘려 바닥·단에 묻는 길이(틈 방지)

        GameObject ramp = EnsureBox(parent, definition.Name, material);

        Vector3 delta = definition.High - definition.Low;
        float length = delta.magnitude;
        if (length < 0.01f)
            return;

        Quaternion rotation = Quaternion.LookRotation(delta / length, Vector3.up);

        ramp.transform.localRotation = rotation;
        ramp.transform.localPosition =
            (definition.Low + definition.High) * 0.5f -
            rotation * Vector3.up * (thickness * 0.5f);
        ramp.transform.localScale = new Vector3(
            definition.Width, thickness, length + embed * 2f);
    }

    static void EnsureMarker(
        Transform parent, string name, Vector3 localPosition, Quaternion localRotation)
    {
        GameObject marker = EnsureChild(parent, name);
        marker.transform.localPosition = localPosition;
        marker.transform.localRotation = localRotation;
        marker.transform.localScale = Vector3.one;
    }

    static Mesh GetPrimitiveMesh(PrimitiveType type)
    {
        if (primitiveMeshes.TryGetValue(type, out Mesh cached) && cached != null)
            return cached;

        GameObject temporary = GameObject.CreatePrimitive(type);
        Mesh mesh = temporary.GetComponent<MeshFilter>().sharedMesh;
        UnityEngine.Object.DestroyImmediate(temporary);
        primitiveMeshes[type] = mesh;
        return mesh;
    }

    /// <summary>
    /// 겉모습만 담당하는 자식 오브젝트. 콜라이더를 붙이지 않는다 — 밟는 판정은 부모의
    /// 트리거가 하고, NavMesh 는 콜라이더 기준으로 굽기 때문에 여기에 콜라이더가 있으면
    /// 전리품이 적의 길을 막는 장애물이 되어 버린다.
    /// </summary>
    static GameObject EnsureVisual(
        Transform parent, string name, PrimitiveType type, Material material)
    {
        GameObject visual = EnsureChild(parent, name);

        MeshFilter filter = EnsureComponent<MeshFilter>(visual);
        Mesh mesh = GetPrimitiveMesh(type);
        if (filter.sharedMesh != mesh)
            filter.sharedMesh = mesh;

        MeshRenderer renderer = EnsureComponent<MeshRenderer>(visual);
        if (renderer.sharedMaterial != material)
            renderer.sharedMaterial = material;
        renderer.enabled = true;

        visual.transform.localRotation = Quaternion.identity;
        return visual;
    }

    // ---- 머티리얼 -----------------------------------------------------------

    readonly struct GreyboxMaterials
    {
        public GreyboxMaterials(
            Material wall,
            Material highground,
            Material ramp,
            Material obstacle,
            Material loot,
            Material portal,
            Material hazard)
        {
            Wall = wall;
            Highground = highground;
            Ramp = ramp;
            Obstacle = obstacle;
            Loot = loot;
            Portal = portal;
            Hazard = hazard;
        }

        public Material Wall { get; }
        public Material Highground { get; }
        public Material Ramp { get; }
        public Material Obstacle { get; }
        public Material Loot { get; }
        public Material Portal { get; }
        public Material Hazard { get; }
    }

    static GreyboxMaterials EnsureMaterials()
    {
        return new GreyboxMaterials(
            EnsureMaterial("M_Greybox_Wall", new Color(0.24f, 0.25f, 0.29f)),
            EnsureMaterial(
                "M_Greybox_Highground",
                new Color(0.52f, 0.50f, 0.45f),
                shaderName: CrevasseCuttableLitShaderName),
            // 경사로만 눈에 띄는 색을 준다 — 올라갈 수 있는 곳을 한눈에 읽게 한다.
            EnsureMaterial("M_Greybox_Ramp", new Color(0.70f, 0.56f, 0.26f)),
            EnsureMaterial("M_Greybox_Obstacle", new Color(0.31f, 0.35f, 0.42f)),
            // 밟아야 하는 것 셋은 지형과 확실히 구분되는 색으로 둔다.
            EnsureMaterial("M_Greybox_Loot", new Color(0.20f, 0.85f, 0.95f), emissive: true),
            EnsureMaterial("M_Greybox_Portal", new Color(0.35f, 0.90f, 0.45f), emissive: true),
            EnsureMaterial("M_Greybox_Hazard", new Color(0.85f, 0.15f, 0.15f), emissive: true));
    }

    /// <summary>
    /// 세 구역이 공유하는 지면 머티리얼. terrain layer 는 <c>TerrainData</c> 쪽에 있으므로
    /// 이 머티리얼은 셰이더만 지정하면 되고, 구역마다 따로 만들 이유가 없다.
    /// </summary>
    static Material EnsureTerrainMaterial()
    {
        const string path = MaterialFolder + "/M_Terrain_MedCastle.mat";

        Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing != null)
            return existing;

        Shader shader = Shader.Find("Universal Render Pipeline/Terrain/Lit");
        if (shader == null)
        {
            throw new InvalidOperationException(
                "Universal Render Pipeline/Terrain/Lit 셰이더를 찾지 못했습니다.");
        }

        EnsureFolder(MaterialFolder);
        Material material = new(shader);
        AssetDatabase.CreateAsset(material, path);
        AssetDatabase.SaveAssets();
        return AssetDatabase.LoadAssetAtPath<Material>(path);
    }

    static Material EnsureMaterial(
        string name,
        Color color,
        bool emissive = false,
        string shaderName = "Universal Render Pipeline/Lit")
    {
        Shader shader = Shader.Find(shaderName);
        if (shader == null)
        {
            throw new InvalidOperationException(
                shaderName + " 셰이더를 찾지 못했습니다.");
        }

        string path = MaterialFolder + "/" + name + ".mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null)
        {
            if (material.shader != shader)
            {
                material.shader = shader;
                EditorUtility.SetDirty(material);
            }

            // 이미 있으면 값을 다시 쓰지 않는다. URP 는 import 때마다 legacy 별칭 _Color 를
            // _BaseColor 에서 다시 계산하는데(gamma 변환이 끼어 미세하게 어긋난다), 우리가
            // 매번 덮어쓰면 두 값이 서로를 밀어내며 실행할 때마다 diff 가 난다(규칙 18 ①).
            return material;
        }

        EnsureFolder(MaterialFolder);
        material = new Material(shader);
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", 0.1f);
        material.SetFloat("_Metallic", 0f);

        if (emissive)
        {
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags =
                MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            material.SetColor("_EmissionColor", color * 1.2f);
        }

        AssetDatabase.CreateAsset(material, path);

        // 만든 직후 한 번 다시 import 해 URP 의 별칭 동기화를 이 실행 안에서 끝낸다.
        AssetDatabase.SaveAssets();
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        return AssetDatabase.LoadAssetAtPath<Material>(path);
    }

    static void EnsureFolder(string folderPath)
    {
        string[] parts = folderPath.Split('/');
        string current = parts[0];

        for (int index = 1; index < parts.Length; index++)
        {
            string next = current + "/" + parts[index];
            if (!AssetDatabase.IsValidFolder(next))
                AssetDatabase.CreateFolder(current, parts[index]);
            current = next;
        }
    }
}
