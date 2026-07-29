using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 세 구역에 <b>어떤 MedCastle 프리팹을 어디에 놓을지</b>의 데이터. 생성 로직
/// (<see cref="BattleStageDressing"/>)과 분리한 이유는 <see cref="BattleStageLayouts"/> 와
/// 같다 — <b>드레싱은 숫자를 계속 고치는 작업</b>이고, 그때마다 생성 로직을 읽을 필요가
/// 없어야 한다.
///
/// <para><b>좌표계는 <see cref="BattleStageLayouts"/> 와 같다</b> — stage root 로컬이고
/// 원점이 맵 중앙, +Z 가 북(화면 안쪽), +X 가 동이다. 카메라는 항상 <b>남동</b>에 있다.</para>
///
/// <para><b>오클루전이 배치를 지배한다.</b> 카메라 offset 이 <c>(9, 12, −9)</c> 로 고정이라
/// <c>높이 &gt; 0.943 × 남동거리</c> 인 것만 플레이어를 가린다
/// (<see cref="BattleStageLayouts.OcclusionSlope"/>). 그래서 높은 것(성벽 5.9m · 타워 32m)은
/// <b>맵의 북쪽·서쪽 가장자리에만</b> 두고, 플레이 영역 안에는 1.2m 안팎의 프롭만 놓는다.
/// 이 규칙 하나가 "무엇을 어디에 놓을 수 있는가"를 거의 다 결정한다.</para>
/// </summary>
public static class BattleStageDressingLayouts
{
    // ---- 프리팹 치수 (Unity 에서 실측 — 배치 계산의 입력) ---------------------

    /// <summary>
    /// <c>SM_CastleWall</c> 한 장이 덮는 길이. pivot 이 <b>+X 끝</b>에 있고 벽이 −X 로 뻗는다.
    /// 두께 4.18m 는 +Z 로 뻗으므로, 회전을 맞추면 <b>두께가 저절로 맵 바깥을 향한다</b>.
    /// </summary>
    const float CastleWallLength = 14.2f;

    /// <summary>
    /// 성벽을 세울 최소 벽 길이. 이보다 짧은 변에 성벽 한 장을 밀어 넣으면 X 스케일이
    /// 0.2 대로 떨어져 <b>돌 무늬가 눈에 띄게 찌그러진다.</b> 짧은 변은 greybox 를 그대로 둔다.
    /// </summary>
    const float MinCastleWallRun = 8f;

    /// <summary>
    /// <c>SM_FenceStoneS</c> 한 장의 길이. 성벽과 달리 pivot 이 <b>−Z 끝</b>이고 +Z 로 뻗는다.
    /// 높이는 1.82m 로 엄폐물 기준(1.2m)보다 높지만, 오클루전 한계가
    /// <c>1.82 / 0.943 = 1.93m</c> 라 <b>담에서 두 걸음만 떨어지면 가리지 않는다.</b>
    /// </summary>
    const float StoneFenceLength = 9.15f;

    /// <summary>
    /// <c>SM_WickerFence</c> 한 장의 길이. 돌 울타리와 달리 <b>pivot 이 가운데</b>이고 높이가
    /// 2.21m 라, 엄폐물(1.2m 기준)을 덮을 때는 Y 를 0.62 로 눌러 쓴다.
    /// </summary>
    const float WickerFenceLength = 2.71f;

    // ---- 진입점 ------------------------------------------------------------

    public static DressingPlan Build(BattleStageLayouts.Layout layout)
    {
        switch (layout.Index)
        {
            case 1: return BuildStage1(layout);
            case 2: return BuildStage2(layout);
            case 3: return BuildStage3(layout);
            default: return new DressingPlan();
        }
    }

    // ---- 스테이지 1 — 성 바깥 진입로 ------------------------------------------

    /// <summary>
    /// <b>성을 바깥에서 올려다보는 구역.</b> 플레이어는 남쪽 야영지에서 시작해 다리 목을
    /// 지나 성문 앞까지 올라간다. 따라서 <b>북쪽 끝이 전부 배경</b>이고, 거기에 이 팩에서
    /// 가장 큰 것들(성벽 · 32m 사각 탑)을 몰아 둔다 — 카메라 정반대라 아무것도 가리지 않으면서
    /// "저기가 목적지"를 한눈에 말해 준다.
    /// </summary>
    static DressingPlan BuildStage1(BattleStageLayouts.Layout layout)
    {
        DressingPlan plan = new();

        // ① 성벽 — 보이는 변 중 긴 것에만 세운다.
        //
        //    다리 목의 어깨(변 2·14)는 <b>일부러 제외한다.</b> 길이는 10.5m 로 충분하지만
        //    다리 위 플레이어의 남동 5.2m 지점에 오므로, 5.9m 짜리 성벽을 세우면
        //    시선 높이 4.9m 를 넘어 <b>플레이어를 덮는다.</b> 여기는 greybox 를 그대로 둔다.
        AddCastleWall(plan, "Wall_North", new Vector2(13f, 33f), new Vector2(-15f, 33f),
            0f, 1.5f, "Wall_08");
        AddCastleWall(plan, "Wall_WestUpper", new Vector2(-15f, 33f), new Vector2(-15f, 16f),
            0f, 1f, "Wall_09");
        AddCastleWall(plan, "Wall_WestYard", new Vector2(-18f, 16f), new Vector2(-18f, -7f),
            0f, 1f, "Wall_11");
        AddCastleWall(plan, "Wall_WestCamp", new Vector2(-15f, -21f), new Vector2(-15f, -36f),
            0f, 1f, "Wall_15");

        // ①-b 다리 목의 어깨 — 성벽을 못 세우는 자리라 <b>낮은 돌담 + 바위</b>로 처리한다.
        //     여기가 협곡의 가장자리라는 설정이므로 담 너머에 바위를 쌓아 "이 아래는 낭떠러지"로
        //     읽히게 한다. 담은 1.82m 라 다리 위 시선을 막지 않는다.
        AddFenceRun(plan, "Shoulder_East", new Vector2(15f, -21f), new Vector2(4.5f, -21f),
            0f, "SM_FenceStoneS", StoneFenceLength, "Wall_02");
        AddFenceRun(plan, "Shoulder_West", new Vector2(-4.5f, -21f), new Vector2(-15f, -21f),
            0f, "SM_FenceStoneS", StoneFenceLength, "Wall_14");
        AddRockCluster(plan, "Rock_ShoulderEast", new Vector3(11f, 0f, -18.5f), 3);
        AddRockCluster(plan, "Rock_ShoulderWest", new Vector3(-11f, 0f, -18.5f), 3);

        // ② 배경 실루엣 — 전부 북쪽·서쪽 끝. 카메라 반대편이라 높이 제한이 없다.
        //
        //    <b>뿌리가 Terrain 안에 있어야 한다.</b> 처음에 감시탑을 x −24 에 세웠다가 지면이
        //    끝나는 −22 를 넘어 <b>공중에 떠 보였다</b>(실측). 캐노피나 지붕이 경계를 넘는 것은
        //    괜찮지만 밑동은 반드시 안쪽이다.
        plan.Props.Add(new PropPlacement(
            "Tower_Keep", "SM_CastleSqareTower", new Vector3(-17f, 0f, 36f), 20f));
        plan.Props.Add(new PropPlacement(
            "Tower_NorthEast", "SM_TowerAHigh2", new Vector3(15f, 0f, 36.5f), -15f));
        plan.Props.Add(new PropPlacement(
            "Tower_Watch", "SM_WatchC", new Vector3(-20f, 0f, 24f), 30f));

        // ③ 성문 — 포탈이 선 자리에 씌운다. 9.2m 라 통과용으로 쓰면 9.8m 이내를 가리지만,
        //    여기는 맵의 북쪽 끝이고 플레이어가 그 앞에서 다음 구역으로 넘어가므로
        //    <b>가릴 시간이 없다.</b> 문을 지나 들어간다는 그림이 그대로 전환 연출이 된다.
        plan.Props.Add(new PropPlacement(
            "Gate_Main", "SM_Gate", new Vector3(-6f, 0f, 30f), 90f));

        // ④ 다리 난간 — 레이아웃이 1.2m 로 잡아 둔 변(Always 로 양쪽 다 그린다)을 돌난간으로
        //    바꾼다. 돌난간은 1.82m 라 조금 높지만, 다리 한가운데 선 플레이어에게 난간은
        //    남동 3.2m 지점이고 그 자리의 시선 높이는 3.0m 라 <b>가리지 못한다.</b>
        AddFenceRun(plan, "Rail_East", new Vector2(4.5f, -21f), new Vector2(4.5f, -7f),
            0f, "SM_FenceStoneS", StoneFenceLength, "Wall_03");
        AddFenceRun(plan, "Rail_West", new Vector2(-4.5f, -7f), new Vector2(-4.5f, -21f),
            0f, "SM_FenceStoneS", StoneFenceLength, "Wall_13");

        // ⑤ 마당의 낮은 담 — 엄폐물 세 개를 돌담으로 바꾼다. 담은 두께가 0.65m 뿐이라
        //    3m 짜리 엄폐 박스를 채우지 못하므로, <b>양 끝에 통·상자를 붙여 폭을 메운다.</b>
        //    콜리전은 그대로 박스이고 담은 그 경계를 눈에 보이게 하는 표시다.
        AddFenceRun(plan, "Fence_YardWest", new Vector2(-12f, -1f), new Vector2(-12f, 7f),
            0f, "SM_FenceStoneS", StoneFenceLength, "Cover_YardWest");
        plan.Props.Add(new PropPlacement("Yard_WestBarrel", "SM_BarrelClosed",
            new Vector3(-11.6f, 0f, -1.6f)));
        plan.Props.Add(new PropPlacement("Yard_WestCrate", "SM_crate",
            new Vector3(-12.4f, 0f, 7.4f), 22f));

        AddFenceRun(plan, "Fence_YardEast", new Vector2(12f, -5.5f), new Vector2(12f, 1.5f),
            0f, "SM_FenceStoneS", StoneFenceLength, "Cover_YardEast");
        plan.Props.Add(new PropPlacement("Yard_EastCrate", "SM_crate",
            new Vector3(11.6f, 0f, -5.9f), -15f));
        plan.Props.Add(new PropPlacement("Yard_EastBox", "SM_WoodenBoxClosed",
            new Vector3(12.3f, 0f, 1.9f), 35f));

        AddFenceRun(plan, "Fence_YardNorth", new Vector2(4.5f, 11f), new Vector2(11.5f, 11f),
            0f, "SM_FenceStoneS", StoneFenceLength, "Cover_YardNorth");
        plan.Props.Add(new PropPlacement("Yard_NorthBarrel", "SM_BarrelClosed",
            new Vector3(4.2f, 0f, 11.4f)));

        // ⑥ 야영지 — 성을 치러 온 쪽의 진영이다. 짐수레 · 장작 · 천막으로 "여기서 자고
        //    있었다"를 말한다. 천막(3.6m)은 구역 중심의 <b>남서</b>에 둔다 — 카메라 반대편이라
        //    아무리 높아도 가리지 않는 유일한 방향이다.
        plan.Props.Add(new PropPlacement("Camp_Wagon", "SM_haywagon",
            new Vector3(-12f, 0f, -31f), 90f));
        plan.HiddenGreybox.Add("Cover_CampWagon");
        plan.Props.Add(new PropPlacement("Camp_WagonBarrel", "SM_BarrelClosed",
            new Vector3(-13.8f, 0f, -29.4f)));

        plan.Props.Add(new PropPlacement("Camp_Timbers", "SM_TimbersS",
            new Vector3(8f, 0f, -24f)));
        plan.Props.Add(new PropPlacement("Camp_Wood", "SM_PileOfWoodS1",
            new Vector3(8.2f, 0f, -21.8f), 25f));
        plan.HiddenGreybox.Add("Cover_CampWood");

        plan.Props.Add(new PropPlacement("Camp_Shelter", "SM_Shelter",
            new Vector3(-9f, 0f, -33.5f), 15f));
        plan.Props.Add(new PropPlacement("Camp_Bags", "SM_LinenBags",
            new Vector3(-6.6f, 0f, -33f), -30f));
        plan.Props.Add(new PropPlacement("Camp_Crate", "SM_crate",
            new Vector3(3f, 0f, -33.4f), 10f));
        plan.Props.Add(new PropPlacement("Camp_Barrel", "SM_BarrelClosed",
            new Vector3(4.2f, 0f, -32.6f)));

        // ⑦ 성문 앞 짐더미 — 3×3 엄폐물이라 통·상자를 모아 채운다.
        plan.Props.Add(new PropPlacement("Gate_Crate", "SM_crate",
            new Vector3(5.2f, 0f, 29.4f), 15f));
        plan.Props.Add(new PropPlacement("Gate_Barrel", "SM_BarrelClosed",
            new Vector3(6.7f, 0f, 29.1f)));
        plan.Props.Add(new PropPlacement("Gate_Box", "SM_WoodenBoxClosed",
            new Vector3(5.6f, 0f, 30.7f), 40f));
        plan.Props.Add(new PropPlacement("Gate_Bags", "SM_LinenBags",
            new Vector3(6.9f, 0f, 30.6f), -20f));
        plan.HiddenGreybox.Add("Cover_GateCrates");

        // ⑦-b 성문 문턱 — 마당을 끊는 좌우 담(z=17)을 돌담으로 바꾼다. <b>여기가 이 맵의
        //      진입 연출</b>이라 담을 그냥 두면 greybox 박스 두 개가 길을 막은 것으로 보인다.
        //      담은 1.82m 로 엄폐물(1.2m)보다 높지만, 문 앞에 선 플레이어에게 이것은 남동
        //      2m 안쪽이 아니라 <b>좌우로 뻗은 선</b>이라 시선을 덮지 않는다.
        AddFenceRun(plan, "Threshold_West", new Vector2(-15f, 17f), new Vector2(-4.5f, 17f),
            0f, "SM_FenceStoneS", StoneFenceLength, "Cover_GateThresholdWest");
        AddFenceRun(plan, "Threshold_East", new Vector2(2.5f, 17f), new Vector2(13f, 17f),
            0f, "SM_FenceStoneS", StoneFenceLength, "Cover_GateThresholdEast");

        //      문기둥 등불은 <b>서쪽 한 짝만</b> 세운다. 2.72m 라 양쪽에 세우면 문을 지나는
        //      플레이어의 남동 3m 안에 동쪽 것이 들어와 아슬아슬하게 걸리는데(계산 2.97m),
        //      서쪽 것은 카메라 반대편이라 거리와 무관하게 절대 가리지 못한다.
        plan.Props.Add(new PropPlacement("Threshold_Lantern", "SM_MedievalLanternBase",
            new Vector3(-4.2f, 0f, 17f)));

        // ⑧ 등불 — <b>이 팩에서 빛을 내는 유일한 프리팹</b>이다
        //    (<c>SM_MedievalLanternBase</c> 안에 Point Light 가 들어 있다). 원본 씬의 온기는
        //    횃불 163개에서 나왔는데 그건 built-in 셰이더라 반입되지 않았으므로, 등불을
        //    <b>동선의 마디</b>(다리 양 끝 · 성문 · 야영지)에만 놓아 적은 수로 그 몫을 흉내 낸다.
        //    2.72m 라 남동 2.9m 밖이면 가리지 않으므로 길 가장자리에 세운다.
        plan.Props.Add(new PropPlacement("Lantern_BridgeSouth", "SM_MedievalLanternBase",
            new Vector3(5.6f, 0f, -20f)));
        plan.Props.Add(new PropPlacement("Lantern_BridgeNorth", "SM_MedievalLanternBase",
            new Vector3(5.6f, 0f, -8f)));
        plan.Props.Add(new PropPlacement("Lantern_Camp", "SM_MedievalLanternBase",
            new Vector3(-5.5f, 0f, -30.5f)));
        plan.Props.Add(new PropPlacement("Lantern_Gate", "SM_MedievalLanternBase",
            new Vector3(-9.5f, 0f, 28.5f)));

        // ⑨ 자연물 — 성 <b>바깥</b>이라 여기만 나무가 자란다(안뜰·본성은 포장된 땅이다).
        //    나무는 8.2m 로 높으므로 전부 서쪽 경계 바깥에 세운다. 캐노피가 성벽을 넘어
        //    걸치는 것은 오히려 자연스럽고, 뿌리는 terrain 안에 있어 떠 보이지 않는다.
        plan.Props.Add(new PropPlacement("Tree_West1", "SM_TreeOak",
            new Vector3(-20f, 0f, -12f), 40f));
        plan.Props.Add(new PropPlacement("Tree_West2", "SM_TreeOak",
            new Vector3(-19.5f, 0f, 6f), -70f, new Vector3(0.85f, 0.9f, 0.85f)));
        plan.Props.Add(new PropPlacement("Tree_South", "SM_TreeOak",
            new Vector3(-18f, 0f, -34f), 120f, new Vector3(0.9f, 1.05f, 0.9f)));

        AddRockCluster(plan, "Rock_West", new Vector3(-19.5f, 0f, -22f), 3);
        AddRockCluster(plan, "Rock_Ravine", new Vector3(9f, 0f, -14f), 3);
        AddRockCluster(plan, "Rock_North", new Vector3(-13f, 0f, 14f), 2);

        return plan;
    }

    // ---- 스테이지 2 — 성벽 안뜰 -----------------------------------------------

    /// <summary>
    /// <b>성벽 안으로 들어왔다.</b> 그래서 여기부터는 나무가 없고 땅이 포장돼 있으며, 프롭이
    /// 자연물에서 <b>사람이 쓰는 것</b>(마구간 · 창고 · 우물)으로 바뀐다. 스테이지 1 과의 이
    /// 대비가 "안으로 한 겹 들어왔다"를 말한다.
    ///
    /// <para><b>성벽이 온전히 5.9m 로 선다.</b> 예전에는 이 벽이 y=3.5 순찰로의 흉벽 노릇을
    /// 해서 위로 2.4m 만 나왔는데, 순찰로를 걷어낸 지금은 <b>지면에서 5.9m 가 통째로</b>
    /// 보인다 — 안뜰이 더 깊이 둘러싸인 것으로 읽히므로 오히려 이 구역의 성격에 맞는다.
    /// 스케일은 여전히 건드리지 않는다.</para>
    /// </summary>
    static DressingPlan BuildStage2(BattleStageLayouts.Layout layout)
    {
        DressingPlan plan = new();

        // ① 성벽 — 보이는 네 변 전부. 서쪽 변은 초소 회랑의 등을 받치므로 특히 중요하다.
        AddCastleWall(plan, "Wall_North", new Vector2(18f, 26f), new Vector2(-28f, 26f),
            0f, 1f, "Wall_04");
        AddCastleWall(plan, "Wall_West", new Vector2(-28f, 26f), new Vector2(-28f, -18f),
            0f, 1f, "Wall_05");
        AddCastleWall(plan, "Wall_NorthEast", new Vector2(26f, 12f), new Vector2(18f, 26f),
            0f, 1f, "Wall_03");
        AddCastleWall(plan, "Wall_SouthWest", new Vector2(-28f, -18f), new Vector2(-14f, -28f),
            0f, 1f, "Wall_06");

        // ② 배경 — 본성. <b>성벽 뒤라 Terrain 을 벗어나도 된다.</b> 성벽(5.9m)이 밑동을
        //    가리므로 지면이 없다는 것이 드러나지 않는다. 스테이지 1 의 감시탑이 떠 보였던
        //    것은 <b>앞을 가려 주는 것이 없는</b> 서쪽 허공이었기 때문이고, 여기는 조건이 다르다.
        plan.Props.Add(new PropPlacement(
            "Keep_Main", "SM_MainTower2Doors", new Vector3(-6f, 0f, 38f)));
        plan.Props.Add(new PropPlacement(
            "Tower_NorthWest", "SM_CastleTowerTall", new Vector3(-29f, 0f, 27.5f)));
        plan.Props.Add(new PropPlacement(
            "Tower_NorthEast", "SM_TowerA", new Vector3(20f, 0f, 26f), -20f));
        plan.Props.Add(new PropPlacement(
            "Tower_SouthWest", "SM_CastleSqareTower_RoundTerace", new Vector3(-27f, 0f, -19f)));

        // ③ <b>남쪽 경계에는 아무것도 세우지 않는다.</b> 여기에 아치문을 놓았다가 물렸다 —
        //    시작 지점이 남동(16, −17)이고 카메라는 그보다 더 남동(25, −26)에 있어서, 남쪽
        //    경계의 구조물은 <b>카메라와 플레이어 사이</b>에 들어와 화면 아래 절반을 먹었다(실측).
        //    레이아웃이 이 변의 greybox 벽을 아예 안 그리는 것과 같은 이유다.

        // ④ 우물 광장 — 좌우 담이 동선을 갈라 고리를 만드는 자리다. 우물은 <b>정중앙에서
        //    북으로 비켜</b> 놓은 자리를 그대로 둔다. 단(1.2m)이 없어져 우물 꼭대기가
        //    3.87m → 2.67m 로 내려왔으므로 옛 오클루전 여유가 그만큼 늘었을 뿐이고,
        //    비켜 놓은 배치 자체는 광장 한가운데를 비워 두는 편이 나아서 유지한다.
        plan.Props.Add(new PropPlacement(
            "Well_Center", "SM_Well1", new Vector3(-1f, 0f, 2.5f), 25f));
        plan.Props.Add(new PropPlacement(
            "Well_Bucket", "SM_BarrelClosed", new Vector3(1.6f, 0f, 1.4f)));
        plan.Props.Add(new PropPlacement(
            "Well_Trough", "SM_TimbersS", new Vector3(-3.4f, 0f, 0.6f), 70f));

        // ⑤ 마구간(동북) — 나무 울타리로 칸을 나눈다. <c>SM_WickerFence</c> 는 2.21m 라
        //    엄폐물 기준(1.2m)보다 높으므로 0.62 로 눌러 1.37m 로 맞춘다.
        AddFenceRun(plan, "Stable_Row", new Vector2(19f, -3f), new Vector2(19f, 7f),
            0f, "SM_WickerFence", WickerFenceLength, "Cover_StableRow", true, 0.62f);
        AddFenceRun(plan, "Stable_Pen", new Vector2(-2f, 17f), new Vector2(10f, 17f),
            0f, "SM_WickerFence", WickerFenceLength, "Cover_StablePen", true, 0.62f);
        plan.Props.Add(new PropPlacement("Stable_Wagon", "SM_haywagon",
            new Vector3(12f, 0f, 8f), 200f));
        plan.Props.Add(new PropPlacement("Stable_Hay", "SM_PileOfWoodS1",
            new Vector3(16.5f, 0f, 14f), 40f));
        plan.Props.Add(new PropPlacement("Stable_Shelter", "SM_Shelter",
            new Vector3(21f, 0f, 18f), -25f));

        // ⑥ 창고(서남) — 통과 상자. 담 대신 짐을 쌓아 "여기는 물건 두는 곳"으로 읽히게 한다.
        AddFenceRun(plan, "Store_Row", new Vector2(-17f, -10f), new Vector2(-17f, 2f),
            0f, "SM_FenceStoneS", StoneFenceLength, "Cover_StoreRow");
        AddCrateCluster(plan, "Store_Crates", new Vector3(-7f, 0f, -19f), 6, 4.5f);
        plan.HiddenGreybox.Add("Cover_StoreCrates");
        plan.Props.Add(new PropPlacement("Store_Timbers", "SM_TimbersS",
            new Vector3(-20f, 0f, -14f), 15f));
        plan.Props.Add(new PropPlacement("Store_Bags", "SM_LinenBags",
            new Vector3(-14f, 0f, -20f), -40f));

        // ⑦ 남은 엄폐물 — 성문 안쪽 통과 우물 광장 좌우.
        AddCrateCluster(plan, "Gate_Barrels", new Vector3(12f, 0f, -22f), 4, 1.4f);
        plan.HiddenGreybox.Add("Cover_GateBarrels");

        //    우물 광장의 좌우 담 — 옛 단(1.2m)을 대신하는 엄폐물이라 <b>돌담으로 덮어야</b>
        //    광장을 두른 낮은 담으로 읽힌다. 그냥 두면 greybox 박스 두 장이 된다.
        AddFenceRun(plan, "Well_FenceEast", new Vector2(6f, -6f), new Vector2(6f, 6f),
            0f, "SM_FenceStoneS", StoneFenceLength, "Cover_WellCourtEast");
        AddFenceRun(plan, "Well_FenceWest", new Vector2(-6f, 6f), new Vector2(-6f, -6f),
            0f, "SM_FenceStoneS", StoneFenceLength, "Cover_WellCourtWest");

        //    초소 회랑을 안뜰에서 끊는 담.
        AddFenceRun(plan, "GuardWalk_Fence", new Vector2(-18f, 7f), new Vector2(-18f, 21f),
            0f, "SM_FenceStoneS", StoneFenceLength, "Cover_GuardWalkDivider");

        // ⑧ 등불 — 초소 회랑에 둘, 지상 동선에 둘. 회랑은 사격형이 서는 자리라
        //    <b>거기가 밝아야 그쪽을 먼저 칠지 고를 이유가 생긴다.</b>
        plan.Props.Add(new PropPlacement("Lantern_GuardWalkSouth", "SM_MedievalLanternBase",
            new Vector3(-26f, 0f, 4f)));
        plan.Props.Add(new PropPlacement("Lantern_GuardWalkNorth", "SM_MedievalLanternBase",
            new Vector3(-26f, 0f, 22f)));
        plan.Props.Add(new PropPlacement("Lantern_Well", "SM_MedievalLanternBase",
            new Vector3(3.2f, 0f, -4f)));
        plan.Props.Add(new PropPlacement("Lantern_Gate", "SM_MedievalLanternBase",
            new Vector3(18f, 0f, -24f)));
        plan.Props.Add(new PropPlacement("Lantern_Stable", "SM_MedievalLanternBase",
            new Vector3(13f, 0f, 15f)));

        // ⑨ 자연물 — 성 안이라 <b>거의 없다.</b> 구석에 잡초와 깨진 돌만 둔다.
        AddRockCluster(plan, "Rock_SouthWest", new Vector3(-24f, 0f, -24f), 2);
        AddRockCluster(plan, "Rock_NorthEast", new Vector3(23f, 0f, 21f), 2);

        return plan;
    }

    // ---- 스테이지 3 — 본성 내부 -----------------------------------------------

    /// <summary>
    /// <b>가장 안쪽.</b> ㄱ자로 꺾어 들어가 북서 끝의 본성 앞에서 끝난다. 최심부가 카메라
    /// 정반대(북서)라 32m 짜리 <c>SM_CastleSqareTower</c> 를 그 뒤에 세워도 아무것도 가리지
    /// 않으면서 <b>"저기가 끝"</b>을 화면 내내 말해 준다.
    ///
    /// <para>스테이지 2 보다 프롭이 <b>적다.</b> 마구간·창고는 사람이 사는 곳이지만 여기는
    /// 본성 안이라 회랑과 광장이고, 비어 있는 것이 오히려 격을 만든다. 대신 동상·성문 같은
    /// 큰 단품을 축에 놓는다.</para>
    /// </summary>
    static DressingPlan BuildStage3(BattleStageLayouts.Layout layout)
    {
        DressingPlan plan = new();

        // ① 성벽 — 남쪽 회랑의 북벽 · 북쪽 끝 · 서쪽 74m.
        AddCastleWall(plan, "Wall_Cloister", new Vector2(42f, -4f), new Vector2(-4f, -4f),
            0f, 1f, "Wall_02");
        AddCastleWall(plan, "Wall_North", new Vector2(-4f, 44f), new Vector2(-30f, 44f),
            0f, 1f, "Wall_04");
        AddCastleWall(plan, "Wall_West", new Vector2(-30f, 44f), new Vector2(-30f, -30f),
            0f, 1f, "Wall_05");

        // ② 배경 — 본성과 큰 탑. 전부 성벽 뒤라 밑동이 가려진다.
        plan.Props.Add(new PropPlacement(
            "Keep_Tower", "SM_CastleSqareTower", new Vector3(-24f, 0f, 49f)));
        plan.Props.Add(new PropPlacement(
            "Keep_Main", "SM_MainTowerAngle", new Vector3(-8f, 0f, 50f), -25f));
        plan.Props.Add(new PropPlacement(
            "Tower_WestMid", "SM_CastleTowerTall", new Vector3(-31f, 0f, 8f)));
        plan.Props.Add(new PropPlacement(
            "Tower_SouthWest", "SM_TowerAHigh2", new Vector3(-31f, 0f, -27f)));

        // ③ 본성 문 — 포탈이 선 자리. 여기를 지나면 게임이 끝난다.
        plan.Props.Add(new PropPlacement(
            "Gate_Keep", "SM_Gate", new Vector3(-24f, 0f, 39.5f), 180f));

        // ③-b 서쪽 뜰 문턱(z=−2) — 옛 상단 경사로 둘을 대신하는 좁은 문이다. 좌우 담을
        //      돌담으로 덮고 문기둥 등불로 <b>여기가 문</b>이라고 말한다.
        //
        //      <b>여기에는 <c>SM_Gate</c> 를 쓰지 않는다.</b> 9.2m 짜리라 지나간 직후
        //      남동 9.8m 동안 플레이어를 덮는데(스테이지 1 ③ 의 계산), 성문과 달리 이
        //      문턱은 <b>지나가는 문</b>이라 그 시간이 그대로 발생한다. 등불(2.72m)은 문을
        //      지나는 순간에도 남동 3.3m 지점이라 시선 높이 3.13m 아래에 들어온다.
        AddFenceRun(plan, "InnerGate_West", new Vector2(-30f, -2f), new Vector2(-23f, -2f),
            0f, "SM_FenceStoneS", StoneFenceLength, "Cover_InnerGateWest");
        AddFenceRun(plan, "InnerGate_East", new Vector2(-13f, -2f), new Vector2(-4f, -2f),
            0f, "SM_FenceStoneS", StoneFenceLength, "Cover_InnerGateEast");

        // ④ 남쪽 회랑을 두 갈래로 가르는 덩어리 — 이 맵의 유일한 고리다. 8×12m 라 프리팹
        //    하나로는 안 채워지고, <b>성벽으로 두르면 두께 4.18m 가 밖으로 나가</b> 위아래
        //    통로를 2m 로 좁혀 버린다(계산). 그래서 천막 세 채를 모아 "막힌 구역"으로 만든다.
        plan.Props.Add(new PropPlacement("Block_Shelter1", "SM_Shelter",
            new Vector3(-6f, 0f, -22f), 10f));
        plan.Props.Add(new PropPlacement("Block_Shelter2", "SM_Shelter",
            new Vector3(-6.5f, 0f, -15f), 195f));
        plan.Props.Add(new PropPlacement("Block_Timbers", "SM_TimbersS",
            new Vector3(-3f, 0f, -18.5f), 5f));
        AddCrateCluster(plan, "Block_Crates", new Vector3(-8.5f, 0f, -18.5f), 4, 2.2f);
        plan.HiddenGreybox.Add("Cover_InnerBlock");

        // ⑤ 입구 ↔ 회랑 칸막이 — 북쪽에 폭 10m 문을 남겨 둔 벽이다.
        AddFenceRun(plan, "Entry_Divider", new Vector2(19f, -28f), new Vector2(19f, -14f),
            0f, "SM_WickerFence", WickerFenceLength, "Cover_EntryDivider", true, 0.62f);

        // ⑥ 나머지 엄폐물.
        AddCrateCluster(plan, "Corner_Boxes", new Vector3(-24f, 0f, -17f), 4, 1.4f);
        plan.HiddenGreybox.Add("Cover_CornerBox");

        AddCrateCluster(plan, "West_Boxes", new Vector3(-24f, 0f, 16f), 5, 1.8f);
        plan.HiddenGreybox.Add("Cover_WestBox");

        // 동상 — <b>축소를 되돌려 원본 크기로 세운다.</b> 0.55 로 줄였던 것은 3m 단 위에
        // 올린 총 높이 10.75m 가 최심부 광장의 시선 높이 8.68m 를 넘었기 때문이고, 그때
        // 통과한 실루엣 높이가 <b>7.65m</b>였다. 단이 사라진 지금 원본 7.75m 가 그 값과
        // 사실상 같으므로 줄일 이유가 없어졌다 — 오히려 최심부의 유일한 큰 단품이라
        // 작아진 채로 두면 광장이 허전해진다.
        plan.Props.Add(new PropPlacement("Keep_Statue", "SM_Statue7",
            new Vector3(-10f, 0f, 26f), 200f));
        plan.HiddenGreybox.Add("Cover_KeepStatue");

        // ⑦ 서쪽 뜰 문턱의 문기둥 — 열린 폭(x −23~−13)의 양 끝을 밝혀 <b>지나갈 자리</b>를
        //    가리킨다. 옛 경사로 초입을 밝히던 등불 둘이 그대로 이 자리로 옮겨 왔다.
        plan.Props.Add(new PropPlacement("Lantern_InnerGateWest", "SM_MedievalLanternBase",
            new Vector3(-22.7f, 0f, -2f)));
        plan.Props.Add(new PropPlacement("Lantern_InnerGateEast", "SM_MedievalLanternBase",
            new Vector3(-13.3f, 0f, -2f)));
        plan.Props.Add(new PropPlacement("Lantern_Entry", "SM_MedievalLanternBase",
            new Vector3(33f, 0f, -8f)));
        plan.Props.Add(new PropPlacement("Lantern_Cloister", "SM_MedievalLanternBase",
            new Vector3(8f, 0f, -7f)));
        plan.Props.Add(new PropPlacement("Lantern_Plaza", "SM_MedievalLanternBase",
            new Vector3(-13f, 0f, 33f)));

        // ⑦-b 회랑의 기둥 열 — <b>"회랑"이라는 이름값을 하는 유일한 요소다.</b> 프롭을 아껴
        //     격을 만들려던 의도가 실제로는 <b>포장 바닥만 남은 빈 마당</b>이 됐다(실측).
        //     기둥은 1.48m 라 어디에 놓아도 안 가리고, 일정 간격으로 서면 넓이가 오히려
        //     길이로 읽힌다. 북벽 앞 4m 줄에 세워 배치 구역(z −25~−9)을 비켜 간다.
        for (int i = 0; i < 5; i++)
        {
            plan.Props.Add(new PropPlacement(
                $"Cloister_Column_{i:00}", "SM_BridgeCol",
                new Vector3(2f + i * 8f, 0f, -8f)));
        }

        // 입구 홀의 짐 — 시작 지점 주변이 비면 "아직 아무 일도 안 일어난 곳"으로 읽힌다.
        AddCrateCluster(plan, "Entry_Crates", new Vector3(38f, 0f, -10f), 4, 2f);
        plan.Props.Add(new PropPlacement("Entry_Timbers", "SM_TimbersS",
            new Vector3(28f, 0f, -27f), 80f));
        plan.Props.Add(new PropPlacement("Entry_Bags", "SM_LinenBags",
            new Vector3(39f, 0f, -25f), 30f));

        // ⑧ 회랑의 배너 — 벽면이 길게 비므로 세로 요소를 걸어 리듬을 준다.
        plan.Props.Add(new PropPlacement("Banner_Cloister1", "SM_Banner4",
            new Vector3(24f, 0f, -5.2f), 180f));
        plan.Props.Add(new PropPlacement("Banner_Cloister2", "SM_Banner4",
            new Vector3(10f, 0f, -5.2f), 180f));
        plan.Props.Add(new PropPlacement("Banner_West", "SM_Banner4",
            new Vector3(-29f, 0f, 30f), 90f));

        AddRockCluster(plan, "Rock_Corner", new Vector3(-26f, 0f, -26f), 2);

        return plan;
    }

    // ---- 배치 헬퍼 ----------------------------------------------------------

    /// <summary>
    /// <paramref name="a"/> 에서 <paramref name="b"/> 까지 <c>SM_CastleWall</c> 을 이어 붙인다.
    ///
    /// <para><b>회전 하나로 세 가지가 동시에 맞는다.</b> 프리팹은 pivot 에서 −X 로 뻗고
    /// 두께가 +Z 로 붙는데, <c>yaw = atan2(d.z, −d.x)</c> 로 돌리면 ① 벽이 a→b 방향으로 뻗고
    /// ② 두께가 폴리곤 바깥(CCW 기준 <c>(d.z, −d.x)</c>)으로 나가며 ③ 시작점이 정확히
    /// <paramref name="a"/> 에 온다. 부호를 손으로 맞출 일이 없다.</para>
    ///
    /// <para>길이가 <see cref="CastleWallLength"/> 의 배수가 아니면 X 스케일로 흡수한다 —
    /// 벽을 잘라 낼 수는 없고, 남기면 이음매에 틈이 보이기 때문이다.</para>
    /// </summary>
    /// <param name="heightScale">
    /// Y 스케일. 단(Platform) 위에 서는 벽은 지면에 세우면 위로 나오는 부분이 짧아져
    /// 성벽으로 안 읽히므로, 그만큼 키운다.
    /// </param>
    /// <param name="greyboxName">이 성벽이 대신 그려 주는 greybox 벽의 이름.</param>
    static void AddCastleWall(
        DressingPlan plan,
        string prefix,
        Vector2 a,
        Vector2 b,
        float groundY,
        float heightScale,
        string greyboxName)
    {
        Vector2 delta = b - a;
        float length = delta.magnitude;
        if (length < MinCastleWallRun)
            return;

        Vector2 direction = delta / length;
        float yaw = Mathf.Atan2(direction.y, -direction.x) * Mathf.Rad2Deg;

        int count = Mathf.Max(1, Mathf.RoundToInt(length / CastleWallLength));
        float segment = length / count;
        float scaleX = segment / CastleWallLength;

        for (int i = 0; i < count; i++)
        {
            Vector2 point = a + direction * (segment * i);
            plan.Props.Add(new PropPlacement(
                $"{prefix}_{i:00}",
                "SM_CastleWall",
                new Vector3(point.x, groundY, point.y),
                yaw,
                new Vector3(scaleX, heightScale, 1f)));
        }

        plan.HiddenGreybox.Add(greyboxName);
    }

    /// <summary>
    /// <paramref name="a"/> 에서 <paramref name="b"/> 까지 울타리·난간을 이어 붙인다.
    ///
    /// <para>성벽과 <b>pivot 축이 다르다</b> — 담류는 pivot 이 −Z 끝이고 +Z 로 뻗으므로
    /// <c>yaw = atan2(d.x, d.z)</c> 로 돌린다(성벽은 −X 로 뻗어 식이 다르다). 축을 헷갈리면
    /// 담이 90° 돌아 벽을 뚫고 나가므로 헬퍼를 따로 둔다.</para>
    /// </summary>
    /// <param name="pivotCentered">
    /// 프리팹의 pivot 이 길이 방향 <b>가운데</b>에 있으면 true. MedCastle 은 이게 프리팹마다
    /// 다르다 — <c>SM_FenceStoneS</c> 는 −Z 끝이고 <c>SM_WickerFence</c> 는 가운데다. 틀리면
    /// 울타리가 <b>반 칸씩 밀려</b> 첫 장이 벽을 뚫고 마지막 장 자리가 빈다.
    /// </param>
    /// <param name="heightScale">
    /// Y 스케일. 엄폐물을 덮을 때 프리팹이 1.2m 기준보다 높으면 여기서 눌러 맞춘다.
    /// </param>
    static void AddFenceRun(
        DressingPlan plan,
        string prefix,
        Vector2 a,
        Vector2 b,
        float groundY,
        string prefab,
        float prefabLength,
        string greyboxName = null,
        bool pivotCentered = false,
        float heightScale = 1f)
    {
        Vector2 delta = b - a;
        float length = delta.magnitude;
        if (length < 0.5f)
            return;

        Vector2 direction = delta / length;
        float yaw = Mathf.Atan2(direction.x, direction.y) * Mathf.Rad2Deg;

        int count = Mathf.Max(1, Mathf.RoundToInt(length / prefabLength));
        float segment = length / count;
        float scaleZ = segment / prefabLength;
        float lead = pivotCentered ? 0.5f : 0f;

        for (int i = 0; i < count; i++)
        {
            Vector2 point = a + direction * (segment * (i + lead));
            plan.Props.Add(new PropPlacement(
                $"{prefix}_{i:00}",
                prefab,
                new Vector3(point.x, groundY, point.y),
                yaw,
                new Vector3(1f, heightScale, scaleZ)));
        }

        if (!string.IsNullOrEmpty(greyboxName))
            plan.HiddenGreybox.Add(greyboxName);
    }

    /// <summary>
    /// 바위 몇 개를 한 곳에 흩뿌린다. 원본 씬이 <c>SM_Rock9</c> 를 <b>349개</b> 쓴 이유가
    /// 이것이다 — 직선으로 떨어지는 인공 구조물 사이에 불규칙한 덩어리가 섞여야 지형이
    /// "만들어진 것"으로 안 읽힌다.
    ///
    /// <para><b>난수를 쓰지 않는다.</b> <see cref="Deterministic"/> 는 이름과 첨자만의 함수라
    /// 몇 번을 다시 돌려도 같은 좌표가 나온다(규칙 18 ①). <c>Random</c> 을 쓰면 실행할 때마다
    /// 씬 전체에 diff 가 난다.</para>
    ///
    /// <para>스케일을 0.45~0.8 로 낮춰 <b>최대 2.8m</b> 로 묶는다. 원본 크기(3.55m)는 남동
    /// 3.8m 안쪽을 가릴 수 있어 플레이 영역에 두기 위험하다.</para>
    /// </summary>
    static void AddRockCluster(DressingPlan plan, string prefix, Vector3 center, int count)
    {
        for (int i = 0; i < count; i++)
        {
            float spreadX = Deterministic(prefix, i, 0);
            float spreadZ = Deterministic(prefix, i, 1);
            float size = Deterministic(prefix, i, 2);
            float turn = Deterministic(prefix, i, 3);

            Vector3 offset = new((spreadX - 0.5f) * 6f, 0f, (spreadZ - 0.5f) * 6f);
            float scale = 0.45f + size * 0.35f;

            plan.Props.Add(new PropPlacement(
                $"{prefix}_{i:00}",
                "SM_Rock9",
                center + offset,
                turn * 360f,
                new Vector3(scale, scale * 0.9f, scale)));
        }
    }

    /// <summary>
    /// 짐(상자·통·자루)을 한 곳에 모아 쌓는다. 엄폐물 박스를 <b>담 하나로는 못 채우는</b>
    /// 정사각형 자리에 쓴다 — 3×3m 짜리에 9m 담을 밀어 넣을 수는 없기 때문이다.
    ///
    /// <para>네 종류를 번갈아 쓰는 것은 같은 상자만 놓이면 복제해 붙인 티가 나기 때문이고,
    /// 전부 1.2m 이하라 <b>어디에 놓아도 카메라를 가리지 않는다.</b></para>
    /// </summary>
    static void AddCrateCluster(
        DressingPlan plan, string prefix, Vector3 center, int count, float radius)
    {
        string[] kinds = { "SM_crate", "SM_BarrelClosed", "SM_WoodenBoxClosed", "SM_LinenBags" };

        for (int i = 0; i < count; i++)
        {
            float spreadX = Deterministic(prefix, i, 0);
            float spreadZ = Deterministic(prefix, i, 1);
            float turn = Deterministic(prefix, i, 2);

            Vector3 offset = new(
                (spreadX - 0.5f) * radius * 2f, 0f, (spreadZ - 0.5f) * radius * 2f);

            plan.Props.Add(new PropPlacement(
                $"{prefix}_{i:00}",
                kinds[i % kinds.Length],
                center + offset,
                turn * 360f));
        }
    }

    /// <summary>
    /// 이름·첨자·채널만으로 0~1 을 만드는 결정적 해시. <b>같은 입력에 같은 출력</b>이라는
    /// 것이 전부이고, 통계적 품질은 필요 없다 — 프롭 몇 개를 흩는 데 쓰는 값이다.
    /// </summary>
    static float Deterministic(string key, int index, int channel)
    {
        unchecked
        {
            int hash = 17;
            foreach (char character in key)
                hash = hash * 31 + character;

            hash = hash * 31 + index;
            hash = hash * 31 + channel;

            hash ^= hash >> 13;
            hash *= 0x5bd1e995;
            hash ^= hash >> 15;

            return (hash & 0x7fffffff) / (float)int.MaxValue;
        }
    }
}

/// <summary>
/// 한 구역의 드레싱 결과. 프롭 목록과 <b>그 프롭이 대신 그려 주는 greybox 오브젝트 이름</b>을
/// 함께 갖는다.
///
/// <para>둘을 한 곳에 둔 이유: greybox 렌더러를 끄는 판단은 <b>무엇을 덮었는지 아는 쪽</b>만
/// 할 수 있다. 컨테이너 단위로 일괄로 끄면 아직 안 덮은 벽까지 사라져 맵에 구멍이 뚫린다.</para>
/// </summary>
public sealed class DressingPlan
{
    public List<PropPlacement> Props { get; } = new();

    /// <summary>렌더러를 끌 greybox 오브젝트 이름(<c>Wall_08</c> · <c>Cover_YardWest</c> 등).</summary>
    public HashSet<string> HiddenGreybox { get; } = new();
}
