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
/// 전투 씬 <c>BattleSceneNanSu.unity</c> 를 primitive 만으로 조립하는 셋업 스크립트.
/// 맵 디자인 에셋이 아직 없는 단계에서 <b>게임플레이를 검증할 수 있는 greybox 아레나</b>를
/// 만드는 것이 목적이다 (GAME_DESIGN.md §7-3 의 레벨 디자인 규칙을 따른다).
///
/// <para><b>자동으로 실행되지 않는다.</b> <c>[InitializeOnLoad]</c> 도 postprocessor 도
/// 달지 않았다 — 프로젝트를 열거나 씬을 열거나 Play 를 눌러도 아무 일도 일어나지 않고,
/// 아래 메뉴를 사람이 누를 때 또는 batchmode 진입점이 불릴 때만 돈다
/// (ASSET_PIPELINE.md 규칙 18 ②).</para>
///
/// <para><b>메뉴가 셋으로 나뉜 이유</b> — 레벨 디자인은 결국 눈으로 보며 손으로
/// 다듬게 되는데, 지형 생성과 플레이어 동기화가 한 덩어리면 "플레이어 최신본을
/// 당겨오려면 지형까지 재생성"이 되어 손질한 배치가 날아간다. 셋을 독립시켜 필요한
/// 것만 돌릴 수 있게 한다.</para>
///
/// <para><b>멱등하다.</b> 이름으로 찾아 없을 때만 만들고 있으면 값만 다시 대입한다.
/// <c>DestroyImmediate</c> 후 재생성을 쓰지 않으므로 두 번 돌려도 fileID 가 새로
/// 발급되지 않는다(규칙 18 ①). 다만 <b>스크립트가 아는 오브젝트는 스크립트 값으로
/// 되돌아간다</b> — 손으로 옮긴 블록은 원위치되고, 사람이 새로 추가한 오브젝트는
/// 스크립트가 모르므로 그대로 남는다.</para>
///
/// <para><b>남의 씬을 쓰지 않는다.</b> 플레이어 동기화는 <c>SampleSceneChanpago.unity</c>
/// 를 additive 로 열어 <b>읽기만</b> 하고 저장 없이 닫는다(규칙 5).</para>
/// </summary>
public static class BattleStageGreyboxSetup
{
    // ---- 경로 --------------------------------------------------------------

    const string ScenePath = "Assets/Scenes/BattleSceneNanSu.unity";
    const string SourceScenePath = "Assets/Scenes/SampleSceneChanpago.unity";
    const string NavMeshFolder = "Assets/Scenes/BattleSceneNanSu";
    const string NavMeshAssetPath =
        NavMeshFolder + "/NavMesh-BattleSceneNanSu.asset";
    const string MaterialFolder = "Assets/Environment/Materials";

    const string PlayerName = "Basic Character";
    const string CameraName = "Main Camera";
    const string LightName = "Directional Light";
    const string VolumeName = "Global Volume";
    const string NavMeshSurfaceName = "NavMesh Surface";
    const string StageAreasName = "Stage Areas";
    const string GameFlowName = "Game Flow";
    const string PlayerStartName = "PlayerStart";

    // ---- 아레나 치수 (여기만 고치면 재생성으로 크기가 바뀐다) ----------------

    /// <summary>바닥 한 변. 경계벽이 안쪽으로 들어오므로 실제 전투 공간은 46m 다.</summary>
    const float FloorSize = 48f;
    const float FloorThickness = 1f;

    /// <summary>경계벽 안쪽 면까지의 거리. 플레이 가능 영역은 46×46m.</summary>
    const float PlayableHalfExtent = 23f;
    const float WallHeight = 3f;
    const float WallThickness = 1f;

    /// <summary>
    /// 카메라 쪽 경계에 덧대는 낮은 턱의 높이. 그쪽 벽은 렌더러를 꺼 콜라이더만 남기는데,
    /// 그러면 바닥 끝이 낭떠러지처럼 보여 "떨어질 수 있나?"로 읽힌다. 0.5m 는 43°로
    /// 내려보는 카메라에서 캐릭터를 가리지 못하면서 경계는 분명하게 보여 준다.
    /// </summary>
    const float NearCurbHeight = 0.5f;

    const float HighgroundHeight = 2.5f;
    const float HighgroundSizeX = 16f;
    const float HighgroundSizeZ = 14f;
    static readonly Vector2 HighgroundCenter = new(-13f, 12f);

    /// <summary>
    /// 경사로 각도. CharacterController 의 <c>slopeLimit</c>(50°)와 NavMesh 기본
    /// 에이전트의 <c>maxSlope</c>(45°) <b>양쪽 아래</b>여야 사람과 적이 같은 지형을
    /// 같게 읽는다.
    /// </summary>
    const float RampAngleDegrees = 20f;
    const float RampWidth = 5f;
    const float RampThickness = 0.5f;

    /// <summary>경사로를 축 방향으로 늘려 바닥·고지대에 묻는 길이(틈 방지).</summary>
    const float RampEmbed = 0.6f;

    /// <summary>
    /// 엄폐물·통로 블록의 높이. 카메라가 43° 내려보는 고정 쿼터뷰라 이보다 높은 것을
    /// 카메라 쪽에 두면 캐릭터를 가린다(§7-3 "카메라 오클루전 회피").
    /// </summary>
    const float LowBlockHeight = 1.2f;
    const float PillarHeight = 5f;

    /// <summary>구역 사이 간격. 카메라 far clip 이 200 이라 서로 절대 안 보인다.</summary>
    const float StageSpacing = 500f;

    const int StageCount = 3;

    static readonly Dictionary<PrimitiveType, Mesh> primitiveMeshes = new();

    // ---- 메뉴 · batchmode 진입점 --------------------------------------------

    [MenuItem("Tools/NAN2026/Battle Stage/Generate Greybox")]
    public static void GenerateFromMenu() => Run(Generate, true);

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

    // ---- ① 지형 생성 --------------------------------------------------------

    static void Generate()
    {
        Scene scene = EnsureBattleScene();
        EnsureSceneEssentials(scene);

        GreyboxMaterials materials = EnsureMaterials();

        GameObject stageAreas = EnsureRoot(scene, StageAreasName);
        stageAreas.transform.SetPositionAndRotation(
            Vector3.zero,
            Quaternion.identity);

        for (int stage = 1; stage <= StageCount; stage++)
        {
            GameObject stageRoot = EnsureChild(
                stageAreas.transform,
                StageRootName(stage));
            stageRoot.transform.localPosition =
                new Vector3(StageSpacing * (stage - 1), 0f, 0f);
            stageRoot.transform.localRotation = Quaternion.identity;
            stageRoot.transform.localScale = Vector3.one;
            stageRoot.SetActive(true);

            BuildArenaShell(stageRoot.transform, materials);

            if (stage == 1)
                BuildStageOneDetail(stageRoot.transform, materials);
            else
                EnsureMarker(stageRoot.transform, PlayerStartName, Vector3.zero, Quaternion.identity);
        }

        GameObject flowObject = EnsureGameFlow(scene);
        GameFlowController flow = flowObject.GetComponent<GameFlowController>();
        for (int stage = 1; stage <= StageCount; stage++)
        {
            Transform stageRoot =
                EnsureRoot(scene, StageAreasName).transform.Find(
                    StageRootName(stage));
            BuildStageInteractions(stageRoot, stage, flow, materials);
        }

        EnsureNavMeshSurfaceObject(scene);
        WireStageAreas(scene);

        SaveScene(scene);
        Debug.Log(
            "NAN2026_BATTLE_STAGE_GENERATE: PASS - " +
            $"{StageCount}개 구역, Stage_01 greybox 완성 ({ScenePath}).");
    }

    /// <summary>
    /// 모든 구역이 공유하는 껍데기 — 바닥 + 경계벽 4개.
    ///
    /// <para><b>카메라 쪽 벽 둘은 렌더러를 끈다.</b> 고정 쿼터뷰라 카메라는 항상
    /// 플레이어의 +X/−Z 위쪽에 있으므로, 그쪽 벽을 그리면 플레이어가 아레나 가장자리에
    /// 붙었을 때 벽 뒤로 숨는다. 콜라이더만 남기면 낙사도 막고(§7-3) 가리지도 않는다.</para>
    /// </summary>
    static void BuildArenaShell(Transform root, GreyboxMaterials materials)
    {
        GameObject floor = EnsureBox(root, "Floor", materials.Floor);
        floor.transform.localPosition = new Vector3(0f, -FloorThickness * 0.5f, 0f);
        floor.transform.localRotation = Quaternion.identity;
        floor.transform.localScale =
            new Vector3(FloorSize, FloorThickness, FloorSize);

        float wallCenter = PlayableHalfExtent + WallThickness * 0.5f;
        float wallSpan = FloorSize;
        float wallY = WallHeight * 0.5f;

        EnsureWall(
            root, "Wall_Far_West", materials.Wall,
            new Vector3(-wallCenter, wallY, 0f),
            new Vector3(WallThickness, WallHeight, wallSpan),
            visible: true);
        EnsureWall(
            root, "Wall_Far_North", materials.Wall,
            new Vector3(0f, wallY, wallCenter),
            new Vector3(wallSpan, WallHeight, WallThickness),
            visible: true);
        EnsureWall(
            root, "Wall_Near_East", materials.Wall,
            new Vector3(wallCenter, wallY, 0f),
            new Vector3(WallThickness, WallHeight, wallSpan),
            visible: false);
        EnsureWall(
            root, "Wall_Near_South", materials.Wall,
            new Vector3(0f, wallY, -wallCenter),
            new Vector3(wallSpan, WallHeight, WallThickness),
            visible: false);

        // 보이지 않는 벽 자리에 낮은 턱을 덧대 바닥 끝이 낭떠러지로 읽히지 않게 한다.
        // 턱은 벽과 같은 자리를 차지하므로 이동을 더 막지 않는다.
        float curbY = NearCurbHeight * 0.5f;
        EnsureWall(
            root, "Curb_Near_East", materials.Wall,
            new Vector3(wallCenter, curbY, 0f),
            new Vector3(WallThickness, NearCurbHeight, wallSpan),
            visible: true);
        EnsureWall(
            root, "Curb_Near_South", materials.Wall,
            new Vector3(0f, curbY, -wallCenter),
            new Vector3(wallSpan, NearCurbHeight, WallThickness),
            visible: true);
    }

    /// <summary>
    /// Stage 1 의 실제 지형. §7-3 의 규칙 다섯 개를 지킨다 — 낙사 없음 · 높은 것은
    /// 카메라 반대편(−X/+Z)에만 · 높이차는 경사로로 연결 · 고지대 진입로 2개 이상 ·
    /// 아레나 하나를 재사용.
    /// </summary>
    static void BuildStageOneDetail(Transform root, GreyboxMaterials materials)
    {
        // 고지대 — 사격형을 올려 두면 "먼저 올라가 정리할 것인가"라는 판단이 생긴다.
        GameObject highground =
            EnsureBox(root, "Highground", materials.Highground);
        highground.transform.localPosition = new Vector3(
            HighgroundCenter.x,
            HighgroundHeight * 0.5f,
            HighgroundCenter.y);
        highground.transform.localRotation = Quaternion.identity;
        highground.transform.localScale = new Vector3(
            HighgroundSizeX,
            HighgroundHeight,
            HighgroundSizeZ);

        float run =
            HighgroundHeight /
            Mathf.Tan(RampAngleDegrees * Mathf.Deg2Rad);
        float southEdge = HighgroundCenter.y - HighgroundSizeZ * 0.5f;
        float eastEdge = HighgroundCenter.x + HighgroundSizeX * 0.5f;

        // 진입로 2개 — 서로 다른 면에서 올라간다(§7-3 "막다른 길 금지").
        EnsureRamp(
            root, "Ramp_South", materials.Ramp,
            low: new Vector3(-15f, 0f, southEdge - run),
            high: new Vector3(-15f, HighgroundHeight, southEdge));
        EnsureRamp(
            root, "Ramp_East", materials.Ramp,
            low: new Vector3(eastEdge + run, 0f, 12f),
            high: new Vector3(eastEdge, HighgroundHeight, 12f));

        // 입구에서 중앙으로 가는 폭 6m 통로 — 좁아졌다 넓어지는 흐름을 만든다.
        EnsureLowBlock(
            root, "Choke_South", materials.Obstacle,
            new Vector3(13f, 0f, -4f), new Vector2(8f, 6f));
        EnsureLowBlock(
            root, "Choke_North", materials.Obstacle,
            new Vector3(13f, 0f, 8f), new Vector2(8f, 6f));

        // 낮은 엄폐물 — NavMesh 우회, 지진 파동 관통, 회전 베기 반경의 체감 대상.
        EnsureLowBlock(
            root, "Cover_01", materials.Obstacle,
            new Vector3(4f, 0f, -9f), new Vector2(4f, 4f));
        EnsureLowBlock(
            root, "Cover_02", materials.Obstacle,
            new Vector3(-3f, 0f, 4f), new Vector2(3f, 7f));
        EnsureLowBlock(
            root, "Cover_03", materials.Obstacle,
            new Vector3(-8f, 0f, -8f), new Vector2(7f, 3f));
        EnsureLowBlock(
            root, "Cover_04", materials.Obstacle,
            new Vector3(7f, 0f, 14f), new Vector2(3f, 3f));

        // 시선을 끊는 기둥 — 카메라 반대편(−X / +Z)에만 둔다.
        EnsurePillar(
            root, "Pillar_West", materials.Wall, new Vector3(-19.5f, 0f, 1f));
        EnsurePillar(
            root, "Pillar_North", materials.Wall, new Vector3(-2f, 0f, 18f));

        // 입구는 카메라 쪽. 플레이어가 화면 안쪽(−X)으로 진행하게 된다.
        EnsureMarker(
            root, PlayerStartName,
            new Vector3(18f, 0f, 0f),
            Quaternion.LookRotation(Vector3.left, Vector3.up));
        EnsureMarker(
            root, "ExitPoint",
            new Vector3(-18f, HighgroundHeight, 16f),
            Quaternion.identity);

        // 스폰 포인트 — 웨이브식(중앙에 몰림)과 진행식(구역별 활성) 둘 다 얹을 수 있게
        // 중앙 · 고지대 · 통로에 나눠 심는다. 고지대 둘은 사격형 자리다.
        GameObject spawnRoot = EnsureChild(root, "SpawnPoints");
        spawnRoot.transform.localPosition = Vector3.zero;
        spawnRoot.transform.localRotation = Quaternion.identity;
        spawnRoot.transform.localScale = Vector3.one;

        Vector3[] spawnPositions =
        {
            new(2f, 0f, -2f),
            new(-6f, 0f, -3f),
            new(0f, 0f, -14f),
            new(-14f, 0f, -12f),
            new(-16f, HighgroundHeight, 10f),
            new(-8f, HighgroundHeight, 15f),
            new(13f, 0f, 2f),
            new(16f, 0f, -12f),
        };

        for (int i = 0; i < spawnPositions.Length; i++)
        {
            EnsureMarker(
                spawnRoot.transform,
                $"SpawnPoint_{i + 1:00}",
                spawnPositions[i],
                Quaternion.identity);
        }
    }

    /// <summary>
    /// 걸어가서 밟는 임시 오브젝트를 놓는다 — 전리품 · 스테이지 이동 포탈 · 위험 지대.
    /// 상시 버튼 패널 대신 이것들이 흐름을 움직이므로, 전투 화면이 가려지지 않고
    /// <b>맵을 실제로 돌아다녀야</b> 한 판이 끝난다.
    ///
    /// <para>전리품 개수는 §7-1 의 스테이지별 표(3 / 3 / 4)를 그대로 따른다. 스테이지 1 은
    /// 하나를 고지대에 올려 <b>경사로를 반드시 한 번 오르게</b> 만든다.</para>
    /// </summary>
    static void BuildStageInteractions(
        Transform stageRoot,
        int stage,
        GameFlowController flow,
        GreyboxMaterials materials)
    {
        if (stageRoot == null)
            return;

        GameObject interactions = EnsureChild(stageRoot, "Interactions");
        interactions.transform.localPosition = Vector3.zero;
        interactions.transform.localRotation = Quaternion.identity;
        interactions.transform.localScale = Vector3.one;

        Vector3[] lootPositions = GetLootPositions(stage);
        for (int i = 0; i < lootPositions.Length; i++)
        {
            EnsureLoot(
                interactions.transform,
                $"Loot_{i + 1:00}",
                lootPositions[i],
                flow,
                materials.Loot);
        }

        EnsurePortal(
            interactions.transform,
            "StagePortal",
            GetPortalPosition(stage),
            flow,
            materials.Portal);

        // 게임 오버 화면도 걸어서 확인할 수 있게 위험 지대를 하나 둔다. 첫 구역에만
        // 두면 충분하고, 지우고 싶으면 이 호출만 지우면 된다.
        if (stage == 1)
        {
            EnsureHazard(
                interactions.transform,
                "HazardPad",
                new Vector3(17f, 0f, -15f),
                flow,
                materials.Hazard);
        }
    }

    static Vector3[] GetLootPositions(int stage)
    {
        return stage switch
        {
            // 통로 직후 · 중앙 엄폐물 옆 · 고지대 위(경사로를 오르게 만드는 자리)
            1 => new Vector3[]
            {
                new(9f, 0f, 2f),
                new(-1f, 0f, -7f),
                new(-14f, HighgroundHeight, 12f),
            },
            2 => new Vector3[]
            {
                new(8f, 0f, 8f),
                new(-8f, 0f, 3f),
                new(0f, 0f, -11f),
            },
            _ => new Vector3[]
            {
                new(10f, 0f, 1f),
                new(-6f, 0f, 10f),
                new(3f, 0f, -12f),
                new(-13f, 0f, -7f),
            },
        };
    }

    /// <summary>
    /// 포탈 자리. 스테이지 1 은 <b>고지대 위</b>에 둔다 — 전리품을 줍고 경사로를 올라야
    /// 스테이지가 끝나므로 지형 전체를 한 번 훑게 된다.
    /// </summary>
    static Vector3 GetPortalPosition(int stage)
    {
        return stage == 1
            ? new Vector3(-18f, HighgroundHeight, 16f)
            : new Vector3(-17f, 0f, 17f);
    }

    static void EnsureLoot(
        Transform parent,
        string name,
        Vector3 groundPosition,
        GameFlowController flow,
        Material material)
    {
        GameObject loot = EnsureChild(parent, name);
        loot.transform.localPosition = groundPosition;
        loot.transform.localRotation = Quaternion.identity;
        loot.transform.localScale = Vector3.one;

        // 트리거는 부모(스케일 1)에 두고 겉모습만 자식에서 키운다. 스케일이 걸린
        // 오브젝트에 콜라이더를 붙이면 반경이 스케일에 딸려가 다루기 나빠진다.
        SphereCollider trigger = EnsureComponent<SphereCollider>(loot);
        trigger.isTrigger = true;
        trigger.radius = 1.3f;
        trigger.center = new Vector3(0f, 0.8f, 0f);

        // 겉모습은 구슬 + 얇은 기둥. §5-1 이 "멀리서도 보이도록 상승 광선"을 요구하는데,
        // 파티클 없이 같은 목적을 내는 가장 싼 방법이다. 구슬만 두면 46m 아레나에서
        // 어디 있는지 찾지 못한다.
        GameObject visual = EnsureChild(loot.transform, "Visual");
        visual.transform.localPosition = Vector3.zero;
        visual.transform.localRotation = Quaternion.identity;
        visual.transform.localScale = Vector3.one;

        GameObject orb = EnsureVisual(
            visual.transform, "Orb", PrimitiveType.Sphere, material);
        orb.transform.localPosition = new Vector3(0f, 0.8f, 0f);
        orb.transform.localScale = Vector3.one * 0.8f;

        GameObject beam = EnsureVisual(
            visual.transform, "Beam", PrimitiveType.Cube, material);
        beam.transform.localPosition = new Vector3(0f, 2.2f, 0f);
        beam.transform.localScale = new Vector3(0.18f, 4.4f, 0.18f);

        TempStageTrigger behaviour = EnsureComponent<TempStageTrigger>(loot);
        behaviour.EditorAssign(
            TempStageTrigger.TriggerKind.Loot, flow, visual);
        EditorUtility.SetDirty(behaviour);
    }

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
        GameObject beacon = EnsureVisual(
            portal.transform, "Beacon", PrimitiveType.Cube, material);
        beacon.transform.localPosition = new Vector3(0f, 2f, 0f);
        beacon.transform.localScale = new Vector3(0.5f, 4f, 0.5f);

        TempStageTrigger behaviour = EnsureComponent<TempStageTrigger>(portal);
        behaviour.EditorAssign(
            TempStageTrigger.TriggerKind.StageClear, flow, null);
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
        behaviour.EditorAssign(
            TempStageTrigger.TriggerKind.Hazard, flow, null);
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
            SourceScenePath,
            OpenSceneMode.Additive);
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
        WireStageAreas(scene);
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
                sourceController,
                EnsureComponent<CharacterController>(player));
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
            PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(
                sourceVisual.gameObject);
        GameObject visualPrefab =
            AssetDatabase.LoadAssetAtPath<GameObject>(visualPrefabPath);
        if (visualPrefab == null)
        {
            throw new InvalidOperationException(
                "비주얼 prefab 을 로드하지 못했습니다: " + visualPrefabPath);
        }

        GameObject visual = EnsureVisualInstance(
            scene,
            player.transform,
            visualPrefab,
            visualPrefabPath,
            sourceVisual.gameObject.name);
        visual.transform.localPosition = sourceVisual.localPosition;
        visual.transform.localRotation = sourceVisual.localRotation;
        visual.transform.localScale = sourceVisual.localScale;

        // CopySerialized 가 followCamera·animator 까지 복사했는데 그 참조는 원본 씬의
        // 오브젝트를 가리켜 무효다. 이 씬의 것으로 다시 붙인다. 컴포넌트의 Assign*
        // 메서드는 애니메이션 그래프를 건드리므로 편집 모드에서는 직렬화만 고친다.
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
                PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(
                    existing.gameObject);
            if (existingPath == visualPrefabPath)
                return existing.gameObject;

            // 원본이 다른 비주얼로 갈아탄 경우에만 교체한다. 이 실행에서만 diff 가
            // 나고 다음 실행부터는 다시 조용해진다.
            UnityEngine.Object.DestroyImmediate(existing.gameObject);
        }

        GameObject visual = (GameObject)PrefabUtility.InstantiatePrefab(
            visualPrefab,
            scene);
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
                sourceCamera,
                EnsureComponent<Camera>(cameraObject));
        }

        UniversalAdditionalCameraData sourceData =
            sourceCameraObject.GetComponent<UniversalAdditionalCameraData>();
        if (sourceData != null)
        {
            EditorUtility.CopySerialized(
                sourceData,
                EnsureComponent<UniversalAdditionalCameraData>(cameraObject));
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
                sourceLight,
                EnsureComponent<Light>(lightObject));
        }

        UniversalAdditionalLightData sourceData =
            sourceLightObject.GetComponent<UniversalAdditionalLightData>();
        if (sourceData != null)
        {
            EditorUtility.CopySerialized(
                sourceData,
                EnsureComponent<UniversalAdditionalLightData>(lightObject));
        }

        lightObject.transform.SetPositionAndRotation(
            sourceLightObject.transform.position,
            sourceLightObject.transform.rotation);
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
        Vector3 offset =
            serialized.FindProperty("cameraOffset").vector3Value;
        if (offset.sqrMagnitude <= 0.0001f)
            return;

        cameraObject.transform.SetPositionAndRotation(
            start.position + Vector3.up * 0.8f + offset,
            Quaternion.LookRotation(-offset, Vector3.up));
    }

    // ---- ③ NavMesh 베이크 ---------------------------------------------------

    /// <summary>
    /// 세 구역을 한 번에 굽는다.
    ///
    /// <para><b>수집 기준을 콜라이더로 둔다.</b> 경계벽 둘은 렌더러를 꺼 뒀으므로
    /// 렌더 메시로 수집하면 그 벽이 NavMesh 에서 빠져 적이 아레나 밖으로 나간다.
    /// 콜라이더 기준이면 플레이어가 부딪히는 것과 적이 피하는 것이 정확히 같아진다.</para>
    ///
    /// <para><b>NavMeshData 는 있으면 덮어쓴다.</b> 에셋을 지우고 다시 만들면 GUID 가
    /// 새로 발급돼 씬의 참조가 통째로 바뀐다(규칙 18 ①). 같은 자리에 값만 덮어써서
    /// GUID 를 지킨다.</para>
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
                        child.gameObject,
                        child.gameObject.activeSelf));
                child.gameObject.SetActive(true);
            }
        }

        try
        {
            surface.BuildNavMesh();
        }
        finally
        {
            foreach (KeyValuePair<GameObject, bool> entry in previousActive)
                entry.Key.SetActive(entry.Value);
        }

        NavMeshData baked = surface.navMeshData;
        if (baked == null)
        {
            throw new InvalidOperationException(
                "NavMesh 베이크 결과가 비었습니다. 지형이 생성됐는지 확인하세요.");
        }

        NavMeshData stored =
            AssetDatabase.LoadAssetAtPath<NavMeshData>(NavMeshAssetPath);
        if (stored == null)
        {
            // 빈 데이터를 먼저 만들어 두고 아래 CopySerialized 로 채운다. 갓 구운
            // 객체를 CreateAsset 으로 바로 저장하면 그 결과가 CopySerialized 경로와
            // 미세하게 달라, 첫 베이크와 두 번째 베이크 사이에 한 번 diff 가 뜬다.
            // 두 경로를 하나로 합쳐 처음부터 같은 바이트가 나오게 한다.
            EnsureFolder(NavMeshFolder);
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
        surfaceObject.transform.SetPositionAndRotation(
            Vector3.zero,
            Quaternion.identity);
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
            NewSceneSetup.EmptyScene,
            NewSceneMode.Single);
        EnsureFolder("Assets/Scenes");
        if (!EditorSceneManager.SaveScene(created, ScenePath))
        {
            throw new InvalidOperationException(
                ScenePath + " 를 만들지 못했습니다.");
        }

        return created;
    }

    /// <summary>
    /// 카메라·조명·Volume 이 <b>없을 때만</b> 기본값으로 만든다. 이미 있으면 값을
    /// 건드리지 않는다 — 플레이어 동기화가 채워 넣은 값을 지형 생성이 되돌리면
    /// 안 되기 때문이다.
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
    /// 흐름 상태 머신을 씬에 얹는다. <c>FlowPlaceholderUI</c> 는 IMGUI 버튼으로
    /// 전이를 눌러 볼 수 있게 하는 임시 화면이며, 실제 UI 가 붙으면 이 컴포넌트만
    /// 지우면 된다.
    /// </summary>
    static GameObject EnsureGameFlow(Scene scene)
    {
        GameObject flowObject = EnsureRoot(scene, GameFlowName);
        flowObject.transform.SetPositionAndRotation(
            Vector3.zero,
            Quaternion.identity);

        GameFlowController flow = EnsureComponent<GameFlowController>(flowObject);
        SerializedObject serialized = new(flow);
        serialized.FindProperty("stageCount").intValue = StageCount;
        serialized.ApplyModifiedPropertiesWithoutUndo();

        // 이 씬에서는 필드의 전리품과 포탈이 흐름을 움직이므로 전투 중 버튼이 필요 없다.
        // 버튼을 끄면 전투 화면을 가리는 것도 함께 사라진다. 증강 선택·엔딩·게임 오버는
        // 이 값과 무관하게 화면 중앙 모달로 그대로 뜬다.
        FlowPlaceholderUI placeholderUI =
            EnsureComponent<FlowPlaceholderUI>(flowObject);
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
    /// 플레이어 동기화 어느 쪽을 돌려도 마지막에 이걸 부르므로, 두 메뉴를 어떤 순서로
    /// 돌리든 배선이 맞는다.
    /// </summary>
    static void WireStageAreas(Scene scene)
    {
        GameObject stageAreasObject = FindRoot(scene, StageAreasName);
        if (stageAreasObject == null)
            return;

        BattleStageAreas areas =
            EnsureComponent<BattleStageAreas>(stageAreasObject);

        Transform[] roots = new Transform[StageCount];
        Transform[] starts = new Transform[StageCount];
        for (int stage = 1; stage <= StageCount; stage++)
        {
            Transform root =
                stageAreasObject.transform.Find(StageRootName(stage));
            roots[stage - 1] = root;
            starts[stage - 1] =
                root != null ? root.Find(PlayerStartName) : null;
        }

        GameObject player = FindRoot(scene, PlayerName);
        GameObject flowObject = FindRoot(scene, GameFlowName);

        areas.EditorAssign(
            roots,
            starts,
            player != null ? player.transform : null,
            flowObject != null
                ? flowObject.GetComponent<GameFlowController>()
                : null);
        EditorUtility.SetDirty(areas);
    }

    static string StageRootName(int stage) => $"Stage_{stage:00}";

    static Transform FindStagePlayerStart(Scene scene, int stage)
    {
        GameObject stageAreasObject = FindRoot(scene, StageAreasName);
        Transform root =
            stageAreasObject != null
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

    static GameObject EnsureBox(
        Transform parent,
        string name,
        Material material)
    {
        GameObject box = EnsureChild(parent, name);

        MeshFilter filter = EnsureComponent<MeshFilter>(box);
        Mesh cube = GetCubeMesh();
        if (filter.sharedMesh != cube)
            filter.sharedMesh = cube;

        MeshRenderer renderer = EnsureComponent<MeshRenderer>(box);
        if (renderer.sharedMaterial != material)
            renderer.sharedMaterial = material;
        renderer.enabled = true;

        EnsureComponent<BoxCollider>(box);
        GameObjectUtility.SetStaticEditorFlags(
            box,
            StaticEditorFlags.BatchingStatic);
        return box;
    }

    static void EnsureWall(
        Transform parent,
        string name,
        Material material,
        Vector3 localPosition,
        Vector3 localScale,
        bool visible)
    {
        GameObject wall = EnsureBox(parent, name, material);
        wall.transform.localPosition = localPosition;
        wall.transform.localRotation = Quaternion.identity;
        wall.transform.localScale = localScale;
        wall.GetComponent<MeshRenderer>().enabled = visible;
    }

    static void EnsureLowBlock(
        Transform parent,
        string name,
        Material material,
        Vector3 groundPosition,
        Vector2 footprint)
    {
        GameObject block = EnsureBox(parent, name, material);
        block.transform.localPosition = new Vector3(
            groundPosition.x,
            LowBlockHeight * 0.5f,
            groundPosition.z);
        block.transform.localRotation = Quaternion.identity;
        block.transform.localScale =
            new Vector3(footprint.x, LowBlockHeight, footprint.y);
    }

    static void EnsurePillar(
        Transform parent,
        string name,
        Material material,
        Vector3 groundPosition)
    {
        GameObject pillar = EnsureBox(parent, name, material);
        pillar.transform.localPosition = new Vector3(
            groundPosition.x,
            PillarHeight * 0.5f,
            groundPosition.z);
        pillar.transform.localRotation = Quaternion.identity;
        pillar.transform.localScale = new Vector3(2f, PillarHeight, 2f);
    }

    /// <summary>
    /// 낮은 지점과 높은 지점을 잇는 경사로를 놓는다. 회전은 두 점을 잇는 방향으로
    /// <c>LookRotation</c> 을 써서 구하므로 부호를 손으로 맞출 일이 없고, 큐브의 윗면이
    /// 두 점을 지나도록 두께의 절반만큼 아래로 내린다.
    /// </summary>
    static void EnsureRamp(
        Transform parent,
        string name,
        Material material,
        Vector3 low,
        Vector3 high)
    {
        GameObject ramp = EnsureBox(parent, name, material);

        Vector3 delta = high - low;
        float length = delta.magnitude;
        Quaternion rotation =
            Quaternion.LookRotation(delta / length, Vector3.up);

        ramp.transform.localRotation = rotation;
        ramp.transform.localPosition =
            (low + high) * 0.5f -
            rotation * Vector3.up * (RampThickness * 0.5f);
        ramp.transform.localScale = new Vector3(
            RampWidth,
            RampThickness,
            length + RampEmbed * 2f);
    }

    static void EnsureMarker(
        Transform parent,
        string name,
        Vector3 localPosition,
        Quaternion localRotation)
    {
        GameObject marker = EnsureChild(parent, name);
        marker.transform.localPosition = localPosition;
        marker.transform.localRotation = localRotation;
        marker.transform.localScale = Vector3.one;
    }

    static Mesh GetCubeMesh() => GetPrimitiveMesh(PrimitiveType.Cube);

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
        Transform parent,
        string name,
        PrimitiveType type,
        Material material)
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
            Material floor,
            Material wall,
            Material highground,
            Material ramp,
            Material obstacle,
            Material loot,
            Material portal,
            Material hazard)
        {
            Floor = floor;
            Wall = wall;
            Highground = highground;
            Ramp = ramp;
            Obstacle = obstacle;
            Loot = loot;
            Portal = portal;
            Hazard = hazard;
        }

        public Material Floor { get; }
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
            EnsureMaterial("M_Greybox_Floor", new Color(0.40f, 0.41f, 0.44f)),
            EnsureMaterial("M_Greybox_Wall", new Color(0.24f, 0.25f, 0.29f)),
            EnsureMaterial(
                "M_Greybox_Highground", new Color(0.52f, 0.50f, 0.45f)),
            // 경사로만 눈에 띄는 색을 준다 — 올라갈 수 있는 곳을 한눈에 읽게 한다.
            EnsureMaterial("M_Greybox_Ramp", new Color(0.70f, 0.56f, 0.26f)),
            EnsureMaterial(
                "M_Greybox_Obstacle", new Color(0.31f, 0.35f, 0.42f)),
            // 밟아야 하는 것 셋은 지형과 확실히 구분되는 색으로 둔다. 색만 보고
            // "주울 것 / 나가는 곳 / 위험"을 알 수 있어야 한다.
            EnsureMaterial(
                "M_Greybox_Loot", new Color(0.20f, 0.85f, 0.95f), emissive: true),
            EnsureMaterial(
                "M_Greybox_Portal", new Color(0.35f, 0.90f, 0.45f), emissive: true),
            EnsureMaterial(
                "M_Greybox_Hazard", new Color(0.85f, 0.15f, 0.15f), emissive: true));
    }

    static Material EnsureMaterial(
        string name,
        Color color,
        bool emissive = false)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
        {
            throw new InvalidOperationException(
                "Universal Render Pipeline/Lit 셰이더를 찾지 못했습니다.");
        }

        string path = MaterialFolder + "/" + name + ".mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null)
        {
            // 이미 있으면 값을 다시 쓰지 않는다. URP 는 import 때마다 legacy 별칭
            // _Color 를 _BaseColor 에서 다시 계산하는데(gamma 변환이 끼어 0.26 ↔
            // 0.25999996 처럼 미세하게 어긋난다), 우리가 매번 덮어쓰면 두 값이 서로를
            // 밀어내며 실행할 때마다 diff 가 난다(규칙 18 ①). 색을 바꾸고 싶으면
            // .mat 을 지우고 다시 생성하면 된다 — greybox 색은 사람이 손으로 조정할
            // 여지를 남기는 편이 낫기도 하다.
            return material;
        }

        EnsureFolder(MaterialFolder);
        material = new Material(shader);
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", 0.1f);
        material.SetFloat("_Metallic", 0f);

        if (emissive)
        {
            // 밟아야 하는 오브젝트는 조명과 무관하게 눈에 띄어야 멀리서도 찾아간다.
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags =
                MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            material.SetColor("_EmissionColor", color * 1.2f);
        }

        AssetDatabase.CreateAsset(material, path);

        // 만든 직후 한 번 다시 import 해 URP 의 별칭 동기화를 이 실행 안에서 끝낸다.
        // 그러지 않으면 다음 실행에서야 값이 정착해 diff 가 한 번 뜬다.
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
