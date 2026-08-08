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
/// <para><b>오클루전이 배치를 지배한다.</b> 카메라 offset 이 <c>(8.1, 16.4, −8.1)</c> 로 고정이라
/// <c>높이 &gt; 1.28 × 남동거리</c> 인 것만 플레이어를 가린다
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
    ///
    /// <para>값 자체는 <see cref="BattleStageLayouts"/> 가 갖는다 — 검증 규칙 ⑨ 가 같은 수를
    /// 알아야 "성벽을 못 세우는 변"을 미리 막을 수 있기 때문이다.</para>
    /// </summary>
    const float CastleWallLength = BattleStageLayouts.CastleWallLength;

    /// <summary>
    /// <c>SM_FenceWoodRopeS</c>(나무기둥에 밧줄) 한 장의 길이. 성벽과 달리 pivot 이
    /// <b>−Z 끝</b>이고 +Z 로 뻗는다 — 담류의 공통 축이라 <see cref="AddFenceRun"/> 을
    /// 그대로 쓴다. 높이 1.03m 라 <b>어디에 서도 플레이어를 가리지 않는다</b>
    /// (오클루전 한계 1.09m — 예전에 쓰던 돌난간 1.82m 는 1.37m 였다).
    /// </summary>
    const float WoodRailingLength = 2.02f;

    /// <summary>
    /// 맵 안쪽 칸막이가 지면 위로 내놓는 높이. <c>Cover</c> 박스 높이와 <b>같아야</b>
    /// 콜라이더와 보이는 것이 어긋나지 않는다.
    /// </summary>
    const float LowWallReveal = BattleStageLayouts.CoverHeight;

    // ---- 진입점 ------------------------------------------------------------

    public static DressingPlan Build(BattleStageLayouts.Layout layout)
    {
        // <b>성벽 몸통을 맨 먼저 구한다.</b> 스테이지별 배치가 <see cref="AddRockCluster"/> 처럼
        // 흩뿌리는 헬퍼를 쓰는데, 그 헬퍼들이 "여기는 벽이 차지한 자리"를 알아야
        // <b>바위가 성벽 면에 박히지 않는다</b>(실측 — 스테이지 2 의 Rock_NorthEast_00·01 은
        // 밑동 9점 중 9·8점이 Rampart_03_01 안이었다).
        List<Corridor> bodies = CollectWallBodies(layout, BuildOffsetPolygon(layout));
        DressingPlan plan;

        switch (layout.Index)
        {
            case 1: plan = BuildStage1(layout, bodies); break;
            case 2: plan = BuildStage2(layout, bodies); break;
            case 3: plan = BuildStage3(layout, bodies); break;
            default: return new DressingPlan();
        }

        // 둘레는 <b>스테이지마다 손으로 적지 않는다.</b> 폴리곤에서 유도하므로 레이아웃을
        // 고치면 성벽이 따라오고, 변 하나를 빠뜨릴 수가 없다 — 예전에 민짜 greybox 가
        // 노출됐던 원인이 정확히 "변마다 손으로 적었고 두 개를 안 적었다"였다.
        AddPerimeter(plan, layout);
        AddInteriorBlockers(plan, layout);

        // 성벽 아래 띠는 <b>안팎에서 재료가 갈린다.</b> 스테이지 2 는 성벽 <b>안</b>이라
        // 들판의 바위·잡초가 놓일 자리가 없다(<see cref="CourtyardApronProps"/>).
        AddRampartApron(
            plan, layout,
            layout.Index == 2 ? CourtyardApronProps : ApronProps,
            layout.Index == 2 ? CourtyardApronKerb : ApronKerb);

        // 바닥 클러터 — <b>Stage 1 흙바닥에만.</b> 반복 타일을 프롭 스캐터로 가린다(PoE 2 와
        // 원본 씬의 공통 기법). <b>둘레까지 다 채운 뒤</b> 부르는 것이 요점이다 — 그래야
        // <see cref="AddGroundLitter"/> 가 성벽·apron·기존 프롭 자리를 전부 알고 겹침을 피한다.
        if (layout.Index == 1)
        {
            AddGroundLitter(plan, layout, bodies);

            // 덤불 넷의 손편집도 <b>여기서</b> 덮어쓴다 — 그것을 만드는
            // <see cref="AddInteriorBlockers"/> 가 <see cref="BuildStage1"/> 뒤에 돌기 때문이다.
            ApplyStage1HandPlaced(plan);
        }

        // <b>맨 마지막에 사람이 잡은 자리를 덮어쓴다.</b> 여기여야 하는 이유는 덮어쓸 대상이
        // <see cref="BuildStage2"/> 안이 아니라 <b>그 뒤</b>에서 생기기 때문이다 —
        // 잔해 띠(<c>Debris_*</c>)와 담에서 굴러 나온 조각(<c>LowWall_*_Fallen_*</c>)은
        // <see cref="AddInteriorBlockers"/> 가 만든다. 스테이지 함수 끝에서 부르면 그 둘이
        // 아직 없어 <b>절반만 먹는다</b>(실측: 표본 6 중 3).
        if (layout.Index == 2)
            ApplyStage2HandPlaced(plan);

        // 스테이지 3 도 같은 이유로 <b>여기서</b>다 — 걷어낼 잔해 띠(<c>Debris_*</c>)를
        // 만드는 것이 <see cref="AddInteriorBlockers"/> 라 <see cref="BuildStage3"/> 끝에서는
        // 아직 존재하지 않는다. 횃불 덮어쓰기는 <see cref="BuildStage3"/> 안에서 끝나도
        // 되지만, 손편집 백포트를 한자리에서 읽히게 여기에 나란히 둔다.
        if (layout.Index == 3)
        {
            ApplyStage3HandRemoved(plan);
            ApplyStage3HandPlaced(plan);
        }

        return plan;
    }

    // ---- 둘레 — 성벽 한 종류로 이어 붙인다 ------------------------------------

    /// <summary>
    /// 경계 폴리곤을 <b>바깥으로 민 폴리곤</b> 위에 성벽을 두른다.
    ///
    /// <para><b>왜 미는가.</b> 카메라가 플레이어의 남동 고정이라 남·동 변에 5.85m 성벽을
    /// 경계선 위에 세우면 그 근처의 플레이어가 벽 뒤로 사라진다. 예전 해법은 <b>그 변만
    /// 안 그리고 0.5m 턱으로 때우는 것</b>이었는데, 그래서 둘레가 "성벽 / 안 그림 / 베이지
    /// 턱"으로 갈렸다. 지금은 반대로 간다 — <b>높이는 한 종류로 두고 벽을 뒤로 물린다.</b>
    /// 물러난 만큼 생기는 띠는 <see cref="AddRampartApron"/> 가 채우고, 플레이어에게는
    /// 그 물건들에 막힌 것으로 보인다.</para>
    ///
    /// <para><b>모서리는 직선 교점으로 푼다.</b> 변마다 따로 밀면 이격이 다른 이웃 사이에
    /// 틈이 생기는데, 민 <b>직선끼리 만나게</b> 하면 폴리곤이 닫힌 채로 남는다. 그 결과
    /// 이격이 0 인 변(카메라 반대쪽)은 이웃이 밀린 만큼 길어질 뿐 끊기지 않는다.</para>
    /// </summary>
    static void AddPerimeter(DressingPlan plan, BattleStageLayouts.Layout layout)
    {
        Vector2[] corners = BuildOffsetPolygon(layout);
        int count = layout.Walls.Length;

        // <b>성벽 몸통을 먼저 다 구해 둔다</b>(꺾여 나가는 팔까지). 바위를 놓기 전에
        // "여기는 벽이 차지한 자리"를 알아야 벽면에서 바위가 튀어나오지 않는다.
        List<Corridor> bodies = CollectWallBodies(layout, corners);

        for (int i = 0; i < count; i++)
        {
            BattleStageLayouts.Wall wall = layout.Walls[i];
            Vector2 a = corners[i];
            Vector2 b = corners[(i + 1) % count];

            // 막는 박스는 무조건 숨긴다. 하나라도 남으면 BattleStageDressing 의 마지막
            // 검사가 실패시킨다 — "둘레가 전부 덮였다"를 사람 눈이 아니라 생성기가 지킨다.
            plan.HiddenGreybox.Add($"Wall_{i:00}");

            // <b>어휘가 바뀌는 이음매</b>인가. 같은 종류끼리 만나는 모서리는 프리팹이 알아서
            // 이어지지만, 다른 종류끼리 만나는 자리는 <b>한쪽이 그냥 끝나 버린다</b> —
            // 성벽이 허공에서 뚝 끊기고 능선이 그 옆에서 갑자기 시작하는 것으로 보였다(실측).
            // 그래서 그 자리를 아는 것부터 시작한다.
            BattleStageLayouts.WallKind previousKind =
                layout.Walls[(i + count - 1) % count].Kind;
            BattleStageLayouts.WallKind nextKind =
                layout.Walls[(i + 1) % count].Kind;
            bool seamAtStart = previousKind != wall.Kind;
            bool seamAtEnd = nextKind != wall.Kind;

            switch (wall.Kind)
            {
                case BattleStageLayouts.WallKind.Railing:
                    // 난간은 <b>밀지 않는다</b>(이격 0). 1m 남짓이라 경계선 위에 그대로 서도
                    // 가리지 않고, 낭떠러지 가장자리는 물러나 있으면 뜻이 흐려진다.
                    //
                    // 그래도 <b>끝점은 오프셋 폴리곤의 것을 쓴다.</b> 이웃한 성벽이 밀려 나갔으면
                    // 난간이 거기까지 이어져야 링이 닫힌다 — 원래 끝점을 쓰면 모서리에
                    // 이격만큼의 틈이 그대로 벌어진다.
                    //
                    // <b>돌기둥+쇠사슬(<c>SM_FenceStoneS</c>)에서 나무기둥+밧줄로 바꿨다.</b>
                    // 난간이 서는 곳은 스테이지 1 의 협곡뿐이고(다른 두 맵은 이 종류를 쓰지
                    // 않는다) 거기는 성 <b>바깥</b>이다. 석재 난간은 성벽과 같은 재질이라
                    // 성 밖 들판에 성의 어휘를 흩뿌리는 셈이었다 — 둘레를 능선·목책으로
                    // 가른 이유(<see cref="BattleStageLayouts.WallKind"/>)와 같은 판단이다.
                    // 덤으로 1.82m → 1.03m 라 다리 위 플레이어와 더 무관해지고, 한 장이
                    // 8506 → 2000 tris 다.
                    AddFenceRun(plan, $"Railing_{i:00}", a, b,
                        0f, "SM_FenceWoodRopeS", WoodRailingLength);
                    break;

                case BattleStageLayouts.WallKind.Crag:
                    AddCragRun(plan, $"Crag_{i:00}", a, b, wall,
                        seamAtStart, seamAtEnd, bodies);
                    break;

                case BattleStageLayouts.WallKind.Woods:
                    AddWoodsRun(plan, $"Woods_{i:00}", a, b, wall);
                    break;

                case BattleStageLayouts.WallKind.Palisade:
                    // 목책은 pivot 축이 돌난간과 같다(−Z 끝에서 +Z 로 뻗는다) — 그래서
                    // 같은 헬퍼를 쓴다. 안쪽 면이 경계선에 붙는 것은
                    // <see cref="BattleStageLayouts.PalisadeOffset"/> 가 이미 맞춰 두었다.
                    AddFenceRun(plan, $"Palisade_{i:00}", a, b,
                        0f, "SM_WallWoodB", BattleStageLayouts.PalisadeLength);
                    break;

                case BattleStageLayouts.WallKind.KeepWall:
                    AddKeepWallRun(plan, $"KeepWall_{i:00}", a, b, $"Wall_{i:00}");
                    break;

                default:
                    // 성벽이 다른 어휘와 만나는 끝은 <b>기둥으로 마감하지 않고 직각으로
                    // 꺾어 내보낸다.</b> 기둥은 "여기가 끝"을 또박또박 말하는 것이라 끊김을
                    // 오히려 강조했고, 같은 직선으로 잇는 것은 능선을 비스듬히 관통했다
                    // (둘 다 실측). 모서리는 "저쪽으로 계속 간다"는 뜻이다.
                    AddRampartRun(plan, $"Rampart_{i:00}", a, b);

                    if (seamAtStart)
                        AddWallReturn(plan, $"Return_{i:00}_A", a, b, true, layout);

                    if (seamAtEnd)
                        AddWallReturn(plan, $"Return_{i:00}_B", a, b, false, layout);
                    break;
            }
        }
    }

    /// <summary>
    /// 둘레 성벽이 다른 어휘와 만나 끝나는 자리에서 <b>직각으로 꺾어</b> 맵 밖으로 내보낸다.
    /// 건축에서 벽이 이렇게 꺾여 나가는 부분을 return 이라 부른다.
    ///
    /// <para><b>왜 직각인가.</b> 앞서 두 가지를 시도해 실패했다. ① 끝에 종단 기둥을 세우기 —
    /// 기둥은 "여기가 끝"을 또박또박 말하는 것이라 끊김을 <b>강조</b>했다. ② 같은 직선으로
    /// 남쪽으로 연장하기 — 스테이지 1 의 두 대상 변(Wall_06 · Wall_10)은 바깥으로 벌어지는
    /// 기울기가 11° 뿐이라 연장선이 이웃 능선의 띠를 <b>비스듬히 12~18m 통째로 관통</b>했고,
    /// 바위와 벽이 서로 뚫고 나왔다. 능선을 피해 멀리서 시작하게 하면 이번엔 부모 벽의
    /// 끝면이 그대로 드러났다(플레이 화면에서 잘린 단면이 보였다).</para>
    ///
    /// <para>직각은 그 셋을 한 번에 해결한다. ① <b>모서리는 끝이 아니다</b> — 벽이 저쪽으로
    /// 계속 간다는 뜻이므로 끊김으로 읽히지 않는다. ② 90° 로 나가면 <b>능선 띠를 즉시
    /// 벗어난다</b>(11° 로 12m 가 걸리던 것이 두께 하나 만큼에 끝난다). ③ 꺾이는 점이
    /// 부모 벽의 끝점 <b>그대로</b>라 이음매에 틈이 없다.</para>
    ///
    /// <para><b>가림은 오히려 좋아진다.</b> 팔은 부모 벽의 바깥 법선으로 나가므로 플레이어에게서
    /// 멀어지기만 한다 — 같은 기준으로 재면 부모 벽 <c>Rampart_06_00</c> 자체가 −4.26m 인데
    /// 팔은 +0.82m 다(실측 스윕).</para>
    ///
    /// <para>이 벽은 <b>경계가 아니다</b> — 막는 일은 greybox 박스가 이미 하고 있고 여기는
    /// 플레이어가 닿을 수 없는 자리다. 그래서 폴리곤에도, 규칙 ⑨ 의 최소 길이 검사에도
    /// 들어가지 않는다. 대신 밑동이 지면 안에 있어야 하므로 <c>TerrainMin/Max</c> 가
    /// 그만큼 넓어야 한다(스테이지 1 의 그 주석 참조).</para>
    ///
    /// <para><b>먼 쪽 끝에는 기둥을 세운다.</b> 거기서는 진짜로 끝나지만 프레임 밖이다 —
    /// 그래도 씬을 위에서 볼 때 잘린 판이 남지 않게 마감한다.</para>
    /// </summary>
    static void AddWallReturn(
        DressingPlan plan, string prefix, Vector2 a, Vector2 b, bool fromStart,
        BattleStageLayouts.Layout layout)
    {
        Vector2 seam = fromStart ? a : b;
        Vector2 armDirection = WallReturnDirection(a, b);
        Vector2 armOutward = new(armDirection.y, -armDirection.x);
        float length = BattleStageLayouts.WallReturnLength;
        Vector2 far = seam + armDirection * length;

        // 규칙 ⑨-b 는 <b>경계 변만</b> 본다(이 벽은 폴리곤에 없다). 그래서 지면을 넘는지
        // 여기서 직접 확인한다 — 예전에 Terrain 을 ±28 로 넓혔는데 동쪽 바깥면이 30.6m 까지
        // 가서 지면 밖이었고, 검증은 통과하는데 <b>성벽 밑동만 허공에 떴다</b>.
        Vector2 outer = far + armOutward * BattleStageLayouts.CastleWallThickness;
        if (outer.x < layout.TerrainMin.x || outer.x > layout.TerrainMax.x ||
            outer.y < layout.TerrainMin.y || outer.y > layout.TerrainMax.y)
        {
            throw new System.InvalidOperationException(
                $"{prefix}: 꺾인 성벽 바깥면이 ({outer.x:0.0}, {outer.y:0.0}) 까지 가는데 " +
                $"Terrain 이 ({layout.TerrainMin.x:0.0}~{layout.TerrainMax.x:0.0}, " +
                $"{layout.TerrainMin.y:0.0}~{layout.TerrainMax.y:0.0}) 뿐이다 — " +
                $"밑동이 허공에 뜬다. TerrainMin/Max 를 넓히거나 " +
                $"WallReturnLength({length}m) 를 줄여라.");
        }

        AddRampartRun(plan, prefix, seam, far, capEnd: true);

        // 꺾이는 자리의 기둥 — <b>모서리를 모서리로 읽히게</b> 한다. 두 벽이 90° 로 만나면
        // 이음매에 세로 선 두 개가 붙어 서는데, 기둥이 그걸 하나의 각으로 묶는다.
        // 이음매 버트레스와 같은 프리팹이라 어휘가 늘지 않는다.
        plan.Props.Add(new PropPlacement(
            $"{prefix}_Corner", "SM_CastleWallSupport",
            new Vector3(seam.x, 0f, seam.y),
            Mathf.Atan2(armDirection.y, -armDirection.x) * Mathf.Rad2Deg + 90f));
    }

    /// <summary>
    /// 꺾여 나가는 방향. 부모 변의 <b>바깥 법선</b>이다 — 그래서 팔이 맵 밖으로 나가고,
    /// 플레이어에게서 멀어지기만 한다.
    ///
    /// <para><see cref="CollectWallBodies"/> 와 <see cref="AddWallReturn"/> 이 같은 값을
    /// 써야 하므로(바위가 피해야 할 자리와 실제로 세우는 자리가 같아야 한다) 여기 하나로 둔다.</para>
    /// </summary>
    static Vector2 WallReturnDirection(Vector2 a, Vector2 b)
    {
        Vector2 direction = (b - a).normalized;
        return new Vector2(direction.y, -direction.x);
    }

    /// <summary>
    /// 둘레 구조물 하나가 <b>평면에서 차지하는 직사각형</b>. 시작점에서 방향으로
    /// <c>Length</c>, 바깥 법선으로 <c>Inner</c>~<c>Outer</c> 사이다.
    ///
    /// <para>성벽은 기준선에서 바깥으로만 두꺼워지므로 <c>Inner = 0</c> 이고, 바위는 pivot 이
    /// 몸통 가운데라 <c>Inner = −반폭</c> 이다.</para>
    /// </summary>
    readonly struct Corridor
    {
        public Corridor(Vector2 from, Vector2 to, float inner, float outer)
        {
            Vector2 delta = to - from;
            Length = delta.magnitude;
            Direction = Length < 0.0001f ? Vector2.up : delta / Length;
            Outward = new Vector2(Direction.y, -Direction.x);
            From = from;
            Inner = inner;
            Outer = outer;
        }

        public Vector2 From { get; }
        public Vector2 Direction { get; }
        public Vector2 Outward { get; }
        public float Length { get; }
        public float Inner { get; }
        public float Outer { get; }

        /// <summary>이 점이 안인가. <paramref name="grow"/> 만큼 넉넉하게 본다.</summary>
        public bool Contains(Vector2 point, float grow)
        {
            Vector2 local = point - From;
            float along = Vector2.Dot(local, Direction);
            if (along < -grow || along > Length + grow)
                return false;

            float depth = Vector2.Dot(local, Outward);
            return depth >= Inner - grow && depth <= Outer + grow;
        }
    }

    /// <summary>
    /// 이 레이아웃이 세울 <b>성벽</b> 전부의 몸통 — 둘레의 성벽 변과, 그 끝에서 직각으로
    /// 꺾여 나가는 팔(<see cref="AddWallReturn"/>)까지.
    ///
    /// <para>바위가 성벽 면에 박히는 것을 막는 데 쓴다(실측 — 스테이지 2 의
    /// Rock_NorthEast_00 은 밑동 9점이 전부 Rampart_03_01 안이었다). 팔의 방향이 능선과
    /// 무관하게 정해지므로(부모 변의 바깥 법선) 여기 넣어도 순환이 생기지 않는다 —
    /// 같은 직선으로 연장하던 때에는 팔의 <b>시작점이 능선에 의존</b>해서 넣을 수 없었다.</para>
    /// </summary>
    static List<Corridor> CollectWallBodies(
        BattleStageLayouts.Layout layout, Vector2[] corners)
    {
        List<Corridor> bodies = new();
        int count = layout.Walls.Length;
        float thickness = BattleStageLayouts.CastleWallThickness;
        float armLength = BattleStageLayouts.WallReturnLength;

        for (int i = 0; i < count; i++)
        {
            if (layout.Walls[i].Kind != BattleStageLayouts.WallKind.Rampart)
                continue;

            Vector2 a = corners[i];
            Vector2 b = corners[(i + 1) % count];
            bodies.Add(new Corridor(a, b, 0f, thickness));

            Vector2 arm = WallReturnDirection(a, b);

            if (layout.Walls[(i + count - 1) % count].Kind != BattleStageLayouts.WallKind.Rampart)
                bodies.Add(new Corridor(a, a + arm * armLength, 0f, thickness));

            if (layout.Walls[(i + 1) % count].Kind != BattleStageLayouts.WallKind.Rampart)
                bodies.Add(new Corridor(b, b + arm * armLength, 0f, thickness));
        }

        return bodies;
    }

    static bool InsideAnyWall(List<Corridor> bodies, Vector2 point, float grow)
    {
        if (bodies == null)
            return false;

        foreach (Corridor body in bodies)
        {
            if (body.Contains(point, grow))
                return true;
        }

        return false;
    }

    /// <summary>
    /// 변마다 <see cref="BattleStageLayouts.RampartOffset"/> 만큼 바깥으로 민 직선들을 만들고,
    /// 이웃한 직선의 교점으로 새 꼭짓점을 구한다.
    /// </summary>
    static Vector2[] BuildOffsetPolygon(BattleStageLayouts.Layout layout)
    {
        int count = layout.Walls.Length;
        Vector2[] origin = new Vector2[count];
        Vector2[] direction = new Vector2[count];

        for (int i = 0; i < count; i++)
        {
            BattleStageLayouts.Wall wall = layout.Walls[i];

            // 이격은 <b>종류가 정한다</b>. 검증(규칙 ⑨-b)도 같은 함수를 쓰므로 여기서
            // 세우는 자리와 검사하는 자리가 어긋날 수 없다.
            float offset = BattleStageLayouts.PerimeterOffset(wall);

            direction[i] = (wall.B - wall.A).normalized;
            origin[i] = wall.A + wall.Outward * offset;
        }

        Vector2[] corners = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            int previous = (i + count - 1) % count;
            corners[i] = IntersectLines(
                origin[previous], direction[previous], origin[i], direction[i]);
        }

        return corners;
    }

    /// <summary>
    /// 두 직선의 교점. <b>거의 평행하면</b> 두 변이 사실상 한 직선이므로 뒤엣것의 시작점을
    /// 그대로 쓴다 — 그 점이 이미 밀린 직선 위에 있다.
    /// </summary>
    static Vector2 IntersectLines(Vector2 p0, Vector2 d0, Vector2 p1, Vector2 d1)
    {
        float cross = d0.x * d1.y - d0.y * d1.x;
        if (Mathf.Abs(cross) < 0.001f)
            return p1;

        Vector2 delta = p1 - p0;
        float t = (delta.x * d1.y - delta.y * d1.x) / cross;
        return p0 + d0 * t;
    }

    // ---- 성벽 아래 이격 밴드 --------------------------------------------------

    /// <summary>
    /// 막는 선(greybox)과 밀어낸 성벽 사이의 띠를 채운다.
    ///
    /// <para><b>이 띠가 있어야 이격이 말이 된다.</b> 비워 두면 "보이지 않는 벽에 막혔다"가
    /// 되지만, 잔해와 짐이 쌓여 있으면 <b>그것에 막힌 것으로 읽힌다.</b> 막는 일 자체는
    /// 여전히 greybox 박스가 한다 — MedCastle 프리팹은 하나가 <c>MeshCollider</c> 를 4~5개
    /// (LOD 마다) 갖고 있어서 그걸 켜면 물리와 NavMesh 가 다섯 겹으로 잡힌다.</para>
    ///
    /// <para><b>높이 상한이 거리에서 자동으로 나온다.</b> 플레이어 중심이 경계선 안쪽
    /// <see cref="BattleStageLayouts.PlayerMinCenterDistance"/> 까지만 오므로, 경계선에서
    /// 바깥으로 <c>d</c> 인 자리의 물건은 <c>k · (1.0 + d)</c> 보다 낮아야 한다. 그래서
    /// <b>성벽에 붙은 것은 높고 안쪽으로 갈수록 낮아지는 쐐기</b>가 저절로 만들어지는데,
    /// 실제 성벽 아래가 정확히 그렇게 생겼다.</para>
    /// </summary>
    /// <param name="props">
    /// 띠를 채울 것들. 스테이지마다 다른 이유는 <b>같은 성벽 아래라도 안팎이 다르기</b>
    /// 때문이다 — 성 밖(스테이지 1)에는 바위와 잡초가 있고, 안뜰(스테이지 2)에는 없다.
    /// </param>
    /// <param name="kerb">막히는 선에 끊기지 않게 까는 것들. 같은 이유로 갈린다.</param>
    static void AddRampartApron(
        DressingPlan plan, BattleStageLayouts.Layout layout,
        (string Prefab, float Height, float Radius, float Scale)[] props,
        (string Prefab, float Scale)[] kerb)
    {
        // <b>자기 변의 성벽만 피하는 것으로는 부족하다.</b> 아래의 반지름 상한은 이 변의
        // 벽면까지 남은 거리만 보는데, 모서리 근처의 물건은 <b>이웃 변의 성벽</b>에 박힌다
        // (실측 — 스테이지 2 의 Apron_02_17 은 Wall_02 의 띠에 놓였지만 Rampart_03_00 안이었고,
        // Apron_00_00 은 Rampart_06_01 안이었다). 그래서 둘레 전체의 몸통을 놓고 본다.
        List<Corridor> bodies = CollectWallBodies(layout, BuildOffsetPolygon(layout));

        for (int i = 0; i < layout.Walls.Length; i++)
        {
            BattleStageLayouts.Wall wall = layout.Walls[i];
            if (wall.Kind != BattleStageLayouts.WallKind.Rampart)
                continue;

            float offset = BattleStageLayouts.RampartOffset(wall);
            if (offset < ApronMinWidth)
                continue;

            float slope = BattleStageLayouts.SightSlopeTowardFace(-wall.Outward);
            Vector2 direction = (wall.B - wall.A).normalized;
            Vector2 outward = wall.Outward;
            float length = wall.Length;

            string prefix = $"Apron_{i:00}";

            // ① 막히는 선 — <b>여기서 멈춘다</b>를 눈에 보이게 하는 줄.
            //
            //    이것이 없으면 플레이어는 <b>이유 없이 멈춘 것</b>으로 느낀다. 성벽은
            //    이격만큼 떨어져 있고 그 사이가 듬성듬성하면 "왜 여기서 막히지"가 되기
            //    때문이다(실측). 그래서 흩뿌리기와 별도로, 경계선 바로 바깥에 낮은 잔해를
            //    <b>끊기지 않게</b> 깐다. 깊이 0.25m 자리의 높이 상한이 1.67m 라
            //    (k·(1.0+0.25)) 아래 목록은 전부 여유 있게 들어간다.
            int kerbCount = Mathf.Max(2, Mathf.RoundToInt(length / KerbSpacing));
            for (int k = 0; k < kerbCount; k++)
            {
                float jitter = Deterministic(prefix + "_kerb", k, 0);
                float turn = Deterministic(prefix + "_kerb", k, 1);
                int kind = Mathf.FloorToInt(Deterministic(prefix + "_kerb", k, 2) * kerb.Length);
                kind = Mathf.Min(kind, kerb.Length - 1);

                float along = (k + 0.15f + jitter * 0.7f) / kerbCount * length;
                float depth = 0.15f + jitter * 0.35f;
                Vector2 spot = wall.A + direction * along + outward * depth;

                if (InsideAnyWall(bodies, spot, 0.6f))
                    continue;

                plan.Props.Add(new PropPlacement(
                    $"{prefix}_Kerb_{k:00}",
                    kerb[kind].Prefab,
                    new Vector3(spot.x, 0f, spot.y),
                    turn * 360f,
                    Vector3.one * kerb[kind].Scale));
            }

            // ② 그 뒤로 성벽까지의 띠 — 깊이에 따라 상한이 커지므로 쐐기가 된다.
            int columns = Mathf.Max(1, Mathf.RoundToInt(length / ApronColumnSpacing));

            for (int column = 0; column < columns; column++)
            {
                for (int row = 0; row < ApronRows; row++)
                {
                    int index = column * ApronRows + row;

                    float alongJitter = Deterministic(prefix, index, 0);
                    float depthJitter = Deterministic(prefix, index, 1);
                    float turn = Deterministic(prefix, index, 2);
                    float pick = Deterministic(prefix, index, 3);

                    // 행마다 깊이대를 나눠 겹치지 않게 하고, 그 안에서만 흔든다.
                    float depth = offset * (row + depthJitter * 0.85f) / ApronRows;
                    float limit = slope *
                        (BattleStageLayouts.PlayerMinCenterDistance + depth);

                    // 성벽 안쪽 면까지 남은 거리. 이보다 굵은 것을 놓으면 <b>벽에 파묻힌다</b>.
                    float radiusLimit = offset - depth;

                    (string prefab, float scale) =
                        PickApronProp(props, limit, radiusLimit, pick);
                    if (prefab == null)
                        continue;

                    float along = (column + alongJitter) / columns * length;
                    Vector2 point = wall.A + direction * along + outward * depth;

                    if (InsideAnyWall(bodies, point, 0.6f))
                        continue;

                    plan.Props.Add(new PropPlacement(
                        $"{prefix}_{index:00}",
                        prefab,
                        new Vector3(point.x, 0f, point.y),
                        turn * 360f,
                        Vector3.one * scale));
                }
            }
        }
    }

    /// <summary>이 띠를 채울 값어치가 있는 최소 폭. 이보다 좁으면 물건이 성벽을 뚫는다.</summary>
    const float ApronMinWidth = 1.5f;

    // ---- 능선 배치 상수 ------------------------------------------------------

    /// <summary>
    /// 바위 한 덩이가 <b>실제로 차지하는</b> 길이의 비율. 1 이면 딱 붙는데, 그러면 같은
    /// 메시가 같은 간격으로 서서 <b>규칙적인 톱니</b>로 보인다. 0.62 면 셋 중 하나 남짓이
    /// 겹쳐 능선이 한 덩어리로 읽힌다.
    /// </summary>
    const float CragOverlap = 0.62f;

    /// <summary>
    /// 덩이를 바깥으로만 흔드는 폭. <b>안쪽(음수)으로는 절대 흔들지 않는다</b> —
    /// 중심선이 가림 한계 그 자체라 안쪽으로 가는 순간 그 변에서 플레이어가 가려진다.
    /// </summary>
    const float CragDepthJitter = 0.8f;

    /// <summary>덩이를 변 방향 기준으로 돌리는 폭(±). 크게 돌리면 능선이 끊긴다.</summary>
    const float CragYawJitter = 45f;

    /// <summary>
    /// 배율을 줄이는 하한. <b>1 을 넘기지 않는 것이 규칙이다</b> —
    /// <see cref="BattleStageLayouts.CragScale"/> 가 정한 값이 곧 높이 상한이다.
    ///
    /// <para><b>0.78 이었는데 올렸다.</b> 그 값이면 배율이 1.21~1.55(높이 4.3~5.5m)까지
    /// 흔들리는데, <see cref="Deterministic"/> 는 이름의 함수라 <b>런마다 뽑히는 값이
    /// 통째로 다르다</b> — 실제로 동쪽 마당은 5.0~5.1m 가 뽑히고 서쪽 마당은 4.1~4.5m 가
    /// 뽑혀서, 같은 z 띠의 같은 능선인데 <b>좌우 높이가 1m 어긋났다</b>(실측). 배율을 한
    /// 값으로 못 박은 이유(<see cref="BattleStageLayouts.CragScale"/>)가 여기서도 그대로
    /// 적용된다 — 흔들림은 <b>덩이 사이</b>를 다르게 하는 것이지 런 사이를 다르게 하는
    /// 것이 아니다. 0.90 이면 4.95~5.50m 라 능선이 한 높이로 읽힌다.</para>
    /// </summary>
    const float CragMinShrink = 0.9f;

    /// <summary>발치 바위를 능선 중심선에서 안쪽으로 되돌리는 거리.</summary>
    const float CragFootInset = 1.6f;

    /// <summary>발치 바위 간격. 큰 덩이보다 촘촘해야 <b>기슭</b>으로 읽힌다.</summary>
    const float CragFootSpacing = 2.6f;

    /// <summary>
    /// 띠를 따라 물건 무리를 놓는 간격.
    ///
    /// <para><b>3.2m 로 잡았다가 늘렸다.</b> 그 값에서는 세 맵 합쳐 282개가 깔렸는데,
    /// 화면에서는 성벽 아래가 아니라 <b>나무 잡동사니로 쌓은 바리케이드</b>로 보였다(실측).
    /// 띠의 일은 "여기서 막힌다"를 말하는 것이지 벽을 가리는 것이 아니다.</para>
    /// </summary>
    const float ApronColumnSpacing = 5f;

    /// <summary>한 무리에서 깊이 방향으로 놓는 개수. 이것이 곧 쐐기의 계단 수다.</summary>
    const int ApronRows = 3;

    /// <summary>
    /// 막히는 선의 잔해 간격. 흩뿌리기(<see cref="ApronColumnSpacing"/>)보다 촘촘해야
    /// <b>줄</b>로 읽힌다 — 듬성듬성하면 그냥 굴러다니는 돌이 된다.
    /// </summary>
    const float KerbSpacing = 2.2f;

    /// <summary>
    /// 띠에 놓을 수 있는 것들. <b>높이가 배치를 결정하므로</b> 높은 것부터 적어 두고,
    /// 상한 아래에서 가장 높은 것 몇 개 중 하나를 고른다 — 낮은 것만 깔리면 띠가
    /// 밋밋해지고, 높은 것만 깔리면 상한에 걸린다.
    ///
    /// <para><b>울타리류는 넣지 않는다.</b> 줄로 이어야 뜻이 사는 것들이라 흩뿌리면
    /// 조각난 담처럼 보인다. 성벽에 붙는 버트레스는 <see cref="AddRampartRun"/> 가
    /// 이음매마다 따로 세운다.</para>
    ///
    /// <para><b>Radius 는 외접 반지름</b>(<c>0.5·√(x²+z²)</c>)이다. 임의 yaw 로 돌려 놓으므로
    /// 어느 방향으로든 이만큼 나갈 수 있고, 그래서 <b>성벽 면까지 남은 거리</b>와 비교할 수
    /// 있는 유일한 값이다. 값은 Unity 에서 실측한 뒤 <c>Scale</c> 을 곱해 적어 두었다
    /// (<c>Height</c> 도 같은 규칙이다).</para>
    /// </summary>
    static readonly (string Prefab, float Height, float Radius, float Scale)[] ApronProps =
    {
        ("SM_StoneBridgeColumns", 3.87f, 2.30f, 1f),
        ("SM_Shelter", 3.61f, 2.80f, 1f),
        ("SM_Rock9", 3.20f, 2.71f, 0.9f),
        ("SM_MedievalLanternBase", 2.72f, 0.20f, 1f),
        ("SM_Rock9", 2.13f, 1.81f, 0.6f),
        ("SM_haywagon", 1.76f, 1.68f, 1f),
        ("SM_BridgeCol", 1.48f, 0.78f, 1f),
        ("SM_Rock9", 1.42f, 1.20f, 0.4f),
        ("SM_BarrelClosed", 1.19f, 0.70f, 1f),
        ("SM_LinenBags", 1.08f, 0.43f, 1f),
        ("SM_TimbersS", 0.95f, 1.96f, 1f),
        ("SM_crate", 0.88f, 0.66f, 1f),
        ("SM_BoxesWithFabricS1", 0.83f, 0.71f, 1f),
        ("SM_Rock9", 0.71f, 0.60f, 0.2f),
        ("SM_WoodenBoxClosed", 0.55f, 0.53f, 1f),
        ("SM_Weed", 0.45f, 0.76f, 1f),
        ("SM_PileOfWoodS1", 0.35f, 0.77f, 1f),
        ("SM_WoodenBars", 0.20f, 2.32f, 1f),
    };

    /// <summary>
    /// 성 <b>안</b>의 성벽 아래 띠(스테이지 2). <see cref="ApronProps"/> 와 <b>같은 자리에
    /// 다른 재료</b>다 — 규칙(높이·반지름 두 상한)은 그대로이고 목록만 갈린다.
    ///
    /// <para><b>바위(<c>SM_Rock9</c>)와 잡초를 뺀 것이 이 표의 전부다.</b> 성벽 <b>바깥</b>
    /// 들판에서는 그 둘이 "여기는 자연"을 말하지만, 포장된 안뜰에서는 <b>안뜰이 아니게
    /// 만든다</b> — 성벽 안쪽에 들판의 바위가 굴러다닐 이유가 없다. 대신 그 부피를
    /// <b>무너진 석재</b>가 맡는다: 버팀 기둥 · 석주 · 돌기둥 · 계단 · 뜯긴 문틀.</para>
    ///
    /// <para><b>천막(<c>SM_Shelter</c>)·짐수레도 뺐다.</b> 그건 성을 치러 온 쪽이 밖에 친
    /// 야영지의 어휘이고(스테이지 1 ⑥), 안뜰에서는 <see cref="BuildStage2"/> 가 <b>자리를
    /// 골라 뒤엎어</b> 놓는다 — 흩뿌려 놓으면 성 안에 야영지가 생긴다.</para>
    ///
    /// <para><c>SM_Floor</c>(뜯긴 포석)를 넣지 않은 것은 뜻이 아니라 <b>pivot</b> 때문이다 —
    /// 이 프리팹만 메시가 pivot 에서 대각으로 2.7m 떨어져 있어(실측 <c>cXZ(−1.96, 1.90)</c>)
    /// 반지름 상한이 자리를 못 지킨다. 성벽에서 떨어진 판은 마당 안에서
    /// <see cref="CourtyardWreckProps"/> 가 놓는다.</para>
    /// </summary>
    static readonly (string Prefab, float Height, float Radius, float Scale)[]
        CourtyardApronProps =
    {
        ("SM_CastleWallSupport", 4.94f, 1.02f, 1f),
        ("SM_CastleWallSupport3", 4.94f, 1.02f, 1f),
        ("SM_StoneBridgeColumns", 3.87f, 2.30f, 1f),
        ("SM_MedievalLanternBase", 2.72f, 0.20f, 1f),
        ("SM_Platform1", 2.56f, 1.75f, 1f),
        ("SM_DoorsFrame", 2.52f, 1.14f, 1f),
        ("SM_StairsMiddle", 2.45f, 3.23f, 1f),
        ("SM_GateFrame", 2.45f, 0.90f, 1f),
        ("SM_DoorsA", 2.12f, 1.22f, 1f),
        ("SM_StoneBridgeColumns", 1.94f, 1.15f, 0.5f),
        ("SM_FenceStoneSingleS", 1.81f, 0.49f, 1f),
        ("SM_BridgeCol", 1.48f, 0.78f, 1f),
        ("SM_BarrelClosed", 1.19f, 0.70f, 1f),
        ("SM_LinenBags", 1.08f, 0.43f, 1f),
        ("SM_TimbersS", 0.95f, 1.96f, 1f),
        ("SM_crate", 0.88f, 0.66f, 1f),
        ("SM_BoxesWithFabricS1", 0.83f, 0.71f, 1f),
        ("SM_WoodenBoxClosed", 0.55f, 0.53f, 1f),
        ("SM_WoodenAngle_B", 0.24f, 1.72f, 1f),
        ("SM_WoodenBars", 0.20f, 2.32f, 1f),
    };

    /// <summary>
    /// 막히는 선의 잔해. 배열로 뽑아 둔 이유는 <see cref="ApronProps"/> 와 같다 —
    /// <b>스테이지마다 재료가 갈리기 때문</b>이다.
    /// </summary>
    static readonly (string Prefab, float Scale)[] ApronKerb =
    {
        ("SM_Rock9", 0.4f), ("SM_TimbersS", 1f), ("SM_WoodenBoxClosed", 1f),
        ("SM_Rock9", 0.25f), ("SM_PileOfWoodS1", 1f), ("SM_crate", 1f),
    };

    /// <summary>안뜰용 — 바위를 <b>무너진 담 조각·기둥 밑동</b>으로 바꾼 것이 전부다.</summary>
    static readonly (string Prefab, float Scale)[] CourtyardApronKerb =
    {
        ("SM_FenceStoneSingleS", 0.62f), ("SM_TimbersS", 1f), ("SM_WoodenBoxClosed", 1f),
        ("SM_BridgeCol", 0.7f), ("SM_FenceStoneSingleS", 0.45f), ("SM_crate", 1f),
    };

    /// <summary>
    /// 상한 아래인 것 <b>전부</b> 중에서 고른다.
    ///
    /// <para>처음에는 "상한 아래 상위 5개"에서 뽑았는데, 성벽에 붙은 행은 상한이 6.4m 라
    /// 늘 천막·짐수레·큰 기둥만 걸려 <b>목재 더미가 벽을 가렸다</b>(실측). 전부에서 뽑으면
    /// 깊은 자리일수록 후보가 많아져 큰 것이 저절로 드물어지고, 얕은 자리에는 낮은 것만
    /// 남아 쐐기가 유지된다.</para>
    ///
    /// <para><b>반지름 상한이 따로 필요하다.</b> 높이만 보면 깊은 행일수록 큰 것이 뽑히는데,
    /// 깊은 행은 <b>성벽 면에 가장 가까운</b> 자리이기도 하다. 그래서 예전에는 천막(반지름
    /// 2.80m)이 이격 3.29m 짜리 변의 깊이 3.13m 자리에 놓여 <b>성벽 안으로 2.6m 파묻혔다</b>
    /// (실측 — Apron_07_02 는 밑동 9점 중 6점이 성벽 몸통 안이었다). 쐐기(높이)와
    /// 벽면 여유(반지름)는 <b>서로 반대 방향으로 작용하므로 둘 다 걸러야</b> 한다 —
    /// 깊은 자리에는 "높지만 가는 것"(돌기둥 · 등불)이 남는다.</para>
    /// </summary>
    static (string Prefab, float Scale) PickApronProp(
        (string Prefab, float Height, float Radius, float Scale)[] props,
        float heightLimit, float radiusLimit, float pick)
    {
        // 두 상한을 모두 만족하는 것을 모은다. 높이 순서를 유지하므로 앞쪽이 큰 것이다.
        int count = 0;
        for (int i = 0; i < props.Length; i++)
        {
            if (props[i].Height <= heightLimit && props[i].Radius <= radiusLimit)
                count++;
        }

        if (count == 0)
            return (null, 1f);

        int target = Mathf.Min(count - 1, Mathf.FloorToInt(pick * count));
        int seen = 0;
        for (int i = 0; i < props.Length; i++)
        {
            if (props[i].Height > heightLimit || props[i].Radius > radiusLimit)
                continue;

            if (seen == target)
                return (props[i].Prefab, props[i].Scale);

            seen++;
        }

        return (null, 1f);
    }

    // ---- 맵 안쪽 칸막이 — 막는 것은 언제나 같은 석벽 ---------------------------

    /// <summary>
    /// <see cref="BattleStageLayouts.Cover"/> 박스를 <b>돌기둥을 겹쳐 이은 낮은 담</b>으로 덮는다.
    ///
    /// <para><b>성벽(<c>SM_CastleWall</c>)을 쓰면 안 된다 — 두 번 틀렸다.</b>
    /// ① 5.85m 성벽을 4.65m 묻어 위 1.2m 만 내놓았더니, 총안 사이 골이 4.92m 라 지면 위로
    /// 0.27m 밖에 안 나와 <b>따로 놓인 돌덩이 여러 개</b>로 보였다. ② 그래서 Y 를 0.205 로
    /// 눌렀더니 이번엔 <b>바닥에 누운 판</b>이 됐다 — 5배로 누르면 총안이 0.2m 로 뭉개지고
    /// 성벽 통로(윗면)만 넓게 남는데, 43° 위에서 보는 화면은 바로 그 윗면을 본다. 두께를
    /// 2.5m 에서 0.9m 로 줄여도 마찬가지였다. <b>높이 6m 짜리 물건을 1.2m 로 만들 방법은
    /// 없다</b>는 것이 결론이다.</para>
    ///
    /// <para>그래서 <b>원래 낮은 것</b>을 쓴다. <c>SM_FenceStoneSingleS</c> 는 1.81m 짜리
    /// 돌기둥 한 짝이라 1.2m 로 만드는 데 0.66배만 누르면 되고, 두께 0.58m 가 높이보다
    /// 얇아 담으로 읽힌다. 한 짝씩 <b>겹쳐 이으면</b> 돌 쌓은 자국이 남는 낮은 석벽이 된다.
    /// (<c>SM_FenceStoneS</c> 는 이름이 비슷하지만 돌기둥에 <b>쇠사슬</b>을 건 것이라
    /// 담이 아니라 출입 통제선으로 보인다 — 예전에 쓰던 것이 이거다.)</para>
    ///
    /// <para>콜라이더는 그대로 <c>Cover</c> 박스가 맡는다. 보이는 높이를 박스 높이와
    /// 정확히 맞췄으므로 눈과 손이 어긋나지 않는다.</para>
    /// </summary>
    /// <param name="reveal">
    /// 지면(또는 <c>cover.Ground</c>) 위로 내놓을 높이. 기본은 <c>Cover</c> 박스와 같은 1.2m 다 —
    /// 눈과 손이 어긋나지 않아야 하기 때문. <b>실내 석벽만 이 값을 올려 쓴다</b>
    /// (<see cref="AddKeepWallRun"/> — 같은 조각을 두 단으로 쌓아 4m 벽을 만든다).
    /// </param>
    /// <param name="ruin">
    /// 이 담이 <b>얼마나 무너졌는가</b>(<see cref="BattleStageLayouts.Layout.WallRuin"/>).
    /// 0 이면 예전 그대로 반듯하게 선다 — 그래서 스테이지 1·3 의 출력은 한 조각도 안 바뀐다.
    ///
    /// <para>0 이 아니면 조각마다 <b>넷</b>이 흔들린다: ① 일부가 <b>통째로 빠지고</b>
    /// (무너져 내린 구간) ② 남은 것이 담 축에서 좌우로 밀리고 ③ 세로로 기울고
    /// ④ 키가 제각각이 된다. 그리고 빠진 자리에는 <b>부러진 돌</b>을 눕혀 둔다.</para>
    ///
    /// <para><b>빠진 자리를 비워 두면 안 된다.</b> 막는 일은 여전히 <c>Cover</c> 박스가
    /// 하므로, 담에 구멍이 뚫린 채로 두면 <b>지나갈 수 있어 보이는데 막힌다</b>가 된다 —
    /// 이 프로젝트가 여러 번 밟은 함정이고(<see cref="AddGroundBand"/> 의 quincunx 주석 ·
    /// <see cref="AddRampartApron"/> 의 kerb 주석) 답도 같다: <b>무너진 돌이 그 자리를
    /// 메워야</b> 막힌 이유가 눈에 보인다.</para>
    /// </param>
    static void AddLowWall(
        DressingPlan plan, string prefix, BattleStageLayouts.Cover cover,
        float reveal = LowWallReveal, float ruin = 0f)
    {
        bool alongX = cover.Size.x >= cover.Size.y;
        float runLength = alongX ? cover.Size.x : cover.Size.y;

        Vector2 direction = alongX ? new Vector2(1f, 0f) : new Vector2(0f, 1f);
        Vector2 across = new(direction.y, -direction.x);

        // 담류는 pivot 이 길이 방향 가운데이고 +Z 로 뻗는다(성벽과 축이 다르다).
        float yaw = Mathf.Atan2(direction.x, direction.y) * Mathf.Rad2Deg;

        // 조각을 <b>겹쳐</b> 놓는다. 조각 길이만큼 벌리면 사이가 떠서 담이 아니라
        // 기둥 여러 개로 읽힌다(실측).
        float step = StonePostLength * StonePostStretch * StonePostOverlap;
        int count = Mathf.Max(1, Mathf.RoundToInt(runLength / step));
        float segment = runLength / count;

        Vector2 start = cover.Center - direction * (runLength * 0.5f);
        bool ruined = ruin > 0.0001f;

        for (int i = 0; i < count; i++)
        {
            Vector2 point = start + direction * (segment * (i + 0.5f));

            if (!ruined)
            {
                plan.Props.Add(new PropPlacement(
                    $"{prefix}_{i:00}",
                    "SM_FenceStoneSingleS",
                    new Vector3(point.x, cover.Ground, point.y),
                    yaw,
                    new Vector3(
                        1f,
                        reveal / StonePostHeight,
                        segment / (StonePostLength * StonePostOverlap))));
                continue;
            }

            // ① 무너져 내린 구간 — <b>조각을 없애지 않고 밑동만 남긴다.</b>
            //
            //    처음에는 통째로 뺐는데, 그러면 담에 <b>사람 하나 지날 구멍</b>이 뚫린 것으로
            //    보였다(렌더 확인). 막는 일은 여전히 <c>Cover</c> 박스가 하므로 그건
            //    "지나갈 수 있어 보이는데 막힌다"가 된다 — 이 프로젝트가 여러 번 밟은 함정이다.
            //    무릎 아래로 주저앉은 밑동에 무너진 돌이 쌓여 있으면 <b>무너졌지만 못 넘는다</b>
            //    가 되어 눈과 손이 어긋나지 않는다.
            //
            //    <b>양 끝은 성하게 둔다.</b> 담이 끝에서 주저앉으면 이웃한 담·성벽과 만나는
            //    이음매가 벌어져, 무너진 것이 아니라 <b>덜 그린 것</b>으로 보인다.
            bool edge = i == 0 || i == count - 1;
            bool collapsed = !edge &&
                Deterministic(prefix + "gap", i, 0) < ruin * WallRuinGapShare;

            if (collapsed)
                AddWallCollapse(plan, $"{prefix}_{i:00}", point, across, cover.Ground, ruin, i);

            // ②③④⑤ 남은 조각 — 밀리고, <b>축에서 돌아가고</b>, 기울고, 키가 다르다.
            //     넷을 각각의 해시에서 뽑으므로 같은 조각이 언제나 같은 모습이다(규칙 18 ①).
            //
            //     <b>넷 중 축 회전(yaw)이 가장 크게 먹힌다.</b> 밀기·기울기·키만 흔들었을 때는
            //     조각이 여전히 <b>한 직선 위에</b> 있어서 "높이가 들쭉날쭉한 담"으로 보였다
            //     (렌더 확인). 조각이 서로 다른 각으로 돌아가야 이음매가 어긋나고, 그제서야
            //     <b>밀려 무너진 담</b>이 된다 — 조각이 37.5% 겹쳐 있어(<see cref="StonePostOverlap"/>)
            //     몇 도만 돌려도 그 겹침이 톱니로 벌어진다.
            float slide = (Deterministic(prefix + "slide", i, 0) - 0.5f) * 2f * ruin *
                WallRuinSlide;
            float twist = (Deterministic(prefix + "twist", i, 0) - 0.5f) * 2f * ruin *
                WallRuinTwist;
            float lean = (Deterministic(prefix + "lean", i, 0) - 0.5f) * 2f * ruin *
                WallRuinLean;
            float shrink = collapsed
                ? WallRuinStub + Deterministic(prefix + "stub", i, 0) * WallRuinStubSpread
                : 1f - Deterministic(prefix + "drop", i, 0) * ruin * WallRuinDrop;

            Vector2 spot = point + across * slide;

            // 기울인 만큼 밑동 한쪽이 잠기므로 되돌린다 — 두께의 절반 × sin(기울기)다.
            float lift = StonePostThickness * 0.5f * Mathf.Sin(lean * Mathf.Deg2Rad);

            plan.Props.Add(new PropPlacement(
                $"{prefix}_{i:00}",
                "SM_FenceStoneSingleS",
                new Vector3(spot.x, cover.Ground + Mathf.Abs(lift), spot.y),
                new Vector3(0f, yaw + twist, lean),
                new Vector3(
                    1f,
                    reveal * shrink / StonePostHeight,
                    segment / (StonePostLength * StonePostOverlap))));
        }

        plan.HiddenGreybox.Add(cover.Name);
    }

    /// <summary>
    /// 담 한 조각이 빠진 자리 — <b>그 돌이 어디로 갔는지</b>를 놓는다. 같은 프리팹을
    /// <c>roll 90°</c> 로 눕혀 담 앞뒤로 굴려 두므로, 서 있는 조각과 <b>같은 돌</b>인 것이
    /// 한눈에 읽힌다(무너진 담을 <c>SM_Rock9</c> 가 아니라 이 돌기둥으로 표현하는 이유 —
    /// <see cref="RubbleProps"/> 주석 ①).
    /// </summary>
    static void AddWallCollapse(
        DressingPlan plan, string name, Vector2 point, Vector2 across, float ground,
        float ruin, int seed)
    {
        int pieces = 2 + Mathf.FloorToInt(Deterministic(name + "heap", seed, 0) * 2.99f);

        for (int p = 0; p < pieces; p++)
        {
            // 담 <b>양쪽</b>으로 흩는다 — 한쪽으로만 쏟아지면 누가 밀어 넘긴 것이 되고,
            // 여기서 무너진 것은 <b>맞고 부서진 것</b>이라 양쪽에 흩어지는 편이 맞다.
            float side = Deterministic(name + "side", p, 0) < 0.5f ? -1f : 1f;
            float away = 0.3f + Deterministic(name + "away", p, 0) * 1.4f;
            float slide = (Deterministic(name + "slip", p, 0) - 0.5f) * 2f;

            Vector2 spot = point + across * (side * away) +
                new Vector2(-across.y, across.x) * slide;

            // 0.6~1.0 — <b>서 있는 조각과 같은 크기</b>여야 "저 담에서 나온 돌"로 읽힌다.
            // 작게 놓으면 담과 무관한 자갈이 된다.
            float scale = 0.6f + Deterministic(name + "size", p, 0) * 0.4f;

            plan.Props.Add(new PropPlacement(
                $"{name}_Fallen_{p}", "SM_FenceStoneSingleS",
                // 눕히면 얇은 쪽(0.58m)이 위로 서므로 반두께 0.29 × 배율만큼 띄운다.
                new Vector3(spot.x, ground + StonePostThickness * 0.5f * scale, spot.y),
                new Vector3(
                    (Deterministic(name + "pitch", p, 0) - 0.5f) * 20f * ruin,
                    Deterministic(name + "yaw", p, 0) * 360f,
                    90f + (Deterministic(name + "roll", p, 0) - 0.5f) * 24f * ruin),
                Vector3.one * scale));
        }
    }

    /// <summary>조각이 주저앉을 확률의 상한. <c>ruin</c> 1 에서 셋 중 하나다.</summary>
    const float WallRuinGapShare = 0.34f;

    /// <summary>주저앉은 조각이 남기는 밑동의 키(전체 대비). 무릎 아래다.</summary>
    const float WallRuinStub = 0.18f;

    /// <summary>밑동 키가 흔들리는 폭. 0.18~0.45 면 같은 자리에 두 번 나오지 않는다.</summary>
    const float WallRuinStubSpread = 0.27f;

    /// <summary>담 축에서 좌우로 밀리는 폭(m, <c>ruin</c> 1 기준). 담 두께(2.5m) 절반 안이다.</summary>
    const float WallRuinSlide = 0.7f;

    /// <summary>
    /// 담 축에서 <b>돌아가는</b> 각(도, <c>ruin</c> 1 기준). <c>ruin</c> 0.55 에서 ±9.6° 다.
    /// 이보다 크게 주면 조각이 담을 가로질러 서서 <b>담이 아니라 널브러진 판</b>이 된다.
    /// </summary>
    const float WallRuinTwist = 17.5f;

    /// <summary>세로로 기우는 각(도, <c>ruin</c> 1 기준). 넘어간 것이 아니라 <b>기운</b> 것이다.</summary>
    const float WallRuinLean = 16f;

    /// <summary>키가 줄어드는 비율의 상한. 0.7 이면 <c>ruin</c> 0.55 에서 0.62~1.0 배로 갈린다.</summary>
    const float WallRuinDrop = 0.7f;

    /// <summary><c>SM_FenceStoneSingleS</c> 의 두께(실측 0.58m). 눕히면 이것이 높이가 된다.</summary>
    const float StonePostThickness = 0.58f;

    // ---- 성 안쪽 둘레 — 실내 석벽 --------------------------------------------

    /// <summary>
    /// 경계 폴리곤의 한 변을 <b>성 내부의 방 벽</b>으로 덮는다
    /// (<see cref="BattleStageLayouts.WallKind.KeepWall"/>).
    ///
    /// <para><b>44 변이 전부 같은 얼굴이다.</b> <see cref="AddLowWall"/> 의 돌기둥을
    /// <see cref="KeepWallTiers"/> 단으로 쌓아 4.07m 벽을 세운다 — 어휘가 하나뿐이라 같은
    /// 방에서 벽·턱·석관이 <b>전부 같은 재질</b>로 읽힌다. (예전에는 카메라 쪽 변만 그
    /// 한 단만 놓아 1.2m 턱으로 두었는데, 그 갈림은 <see cref="BattleStageLayouts.Keep"/>
    /// 에서 없앴다.)</para>
    ///
    /// <para><b>MedCastle 의 실내 벽 패널(<c>SM_Wall1VerVBars*</c>)을 쓰지 않는다 — 세워 보고
    /// 버렸다.</b> 치수는 딱 맞았지만(4.12×4.08m) 그 벽은 석벽이 아니라 <b>하프팀버</b>다 —
    /// 회벽에 X 자 나무 버팀대를 덧댄 민가·창고의 벽이라, 성 가장 깊은 무덤방이 통째로
    /// <b>목조 헛간</b>으로 보였다(실측 — 렌더로 확인하고 갈아탔다). 이 팩에서 넓은 면을
    /// 채울 수 있는 석재는 성벽(5.85m·총안 있음)뿐이고 그건 실외 어휘다.</para>
    ///
    /// <para><b>돌기둥을 늘리는 대신 쌓는 이유</b> — Y 를 2.25배로 늘리면 돌 하나하나가
    /// 세로로 늘어져 <b>석벽이 아니라 늘어난 텍스처</b>가 된다. 두 단으로 쌓으면 무늬가
    /// 원본 비율을 유지하고, 단 사이의 이음매가 오히려 <b>돌을 켜켜이 쌓은 층</b>으로 읽힌다.</para>
    /// </summary>
    /// <param name="greyboxName">
    /// 이 변이 덮는 경계 박스의 이름. <see cref="AddLowWall"/> 은 <c>Cover.Name</c> 을 숨김
    /// 목록에 넣으므로, 프롭 이름(<paramref name="prefix"/>)이 아니라 <b>실제 greybox 이름</b>이
    /// 들어가야 한다.
    /// </param>
    static void AddKeepWallRun(
        DressingPlan plan, string prefix, Vector2 a, Vector2 b, string greyboxName)
    {
        // 축 정렬 변이므로 한 축의 길이는 0 이다. 0 인 쪽을 두께로 채워야
        // <see cref="AddLowWall"/> 의 <c>alongX</c> 판정이 긴 축을 고른다.
        Vector2 span = b - a;
        Vector2 size = new(
            Mathf.Max(Mathf.Abs(span.x), 0.5f),
            Mathf.Max(Mathf.Abs(span.y), 0.5f));
        Vector2 mid = (a + b) * 0.5f;

        float tier = BattleStageLayouts.KeepWallHeight / KeepWallTiers;
        for (int i = 0; i < KeepWallTiers; i++)
        {
            AddLowWall(
                plan, $"{prefix}_Tier{i:00}",
                new BattleStageLayouts.Cover(greyboxName, mid, size, ground: i * tier),
                tier);
        }
    }

    /// <summary>
    /// 실내 석벽을 쌓는 단 수. 2 단이면 한 단이 2.04m 로 돌기둥 원본(1.81m)에 가까워
    /// 무늬가 거의 안 늘어난다. 3 단은 결이 더 곱지만 조각 수가 1.5배가 되고, 이 맵은
    /// 둘레가 44 변이라 그 배수가 그대로 삼각형 수에 실린다.
    /// </summary>
    const int KeepWallTiers = 2;

    /// <summary><c>SM_FenceStoneSingleS</c> 실측 — 두께 0.58m · 높이 1.81m · 길이 0.80m.</summary>
    const float StonePostLength = 0.80f;

    const float StonePostHeight = 1.81f;

    /// <summary>
    /// 조각을 길이 방향으로 늘리는 배수. <b>개수와 모양의 맞교환</b>이다 — 1.0 이면
    /// 저벽 149.8m 를 조각 300개(23.5만 tris)로 채워 가장 곱지만 WebGL 에 무겁고,
    /// 4.5 는 돌 무늬가 늘어나 <b>매끈한 들보</b>처럼 보인다(실측). 3.0 이 균형점으로
    /// 조각 100개 · 7.8만 tris 다.
    /// </summary>
    const float StonePostStretch = 3f;

    /// <summary>놓는 간격의 비율. 0.625 면 앞뒤가 37.5% 겹쳐 이음매가 메워진다.</summary>
    const float StonePostOverlap = 0.625f;

    /// <summary>
    /// 맵 안의 <c>Cover</c> 를 덮는다. <b>무엇으로 덮을지는 스테이지 코드가 아니라
    /// 엄폐물의 모양이 정한다</b> — 고를 수 있게 두었더니 같은 기능이 네 가지 어휘로 갈렸고,
    /// 반대로 전부 석벽으로 통일했더니 <b>뭉툭한 것까지 벽이 되어 바닥에 돌판이 누웠다</b>
    /// (스테이지 3 <c>Cover_InnerBlock</c> 8×12m 가 12×8×1.2m 짜리 판이 됐다 — 실측).
    ///
    /// <para>가르는 기준은 <b>길쭉함</b> 하나다. 긴 쪽이 짧은 쪽의 <see cref="WallAspect"/> 배
    /// 이상이면 그것은 <b>칸막이</b>라 석벽이 되고, 아니면 <b>덩어리</b>라 짐더미가 된다.
    /// 사람이 엄폐물마다 고르는 것이 아니므로 레이아웃을 고쳐도 규칙이 따라온다.</para>
    ///
    /// <para>어느 쪽이든 <b>막는 일은 여전히 <c>Cover</c> 박스가 한다.</b> 여기서 만드는 것은
    /// 그 박스를 눈에 보이게 하는 겉모습뿐이다.</para>
    /// </summary>
    static void AddInteriorBlockers(
        DressingPlan plan, BattleStageLayouts.Layout layout)
    {
        if (layout.Covers == null)
            return;

        Vector2 heart = PolygonHeart(layout);

        foreach (BattleStageLayouts.Cover cover in layout.Covers)
        {
            string suffix = cover.Name.StartsWith("Cover_")
                ? cover.Name.Substring("Cover_".Length)
                : cover.Name;

            switch (cover.Kind)
            {
                case BattleStageLayouts.CoverKind.Palisade:
                    AddCoverPalisade(plan, "Palisade_" + suffix, cover);
                    continue;

                case BattleStageLayouts.CoverKind.Thicket:
                    AddThicket(plan, "Thicket_" + suffix, cover, heart);
                    continue;

                case BattleStageLayouts.CoverKind.Rubble:
                    // 덤불과 <b>같은 배치에 다른 물건</b>이다 — 밀도를 물려받아야 숲을 걷어낸
                    // 자리가 비지 않는다(<see cref="AddRubble"/> 주석).
                    AddRubble(plan, "Rubble_" + suffix, cover, heart);
                    continue;

                case BattleStageLayouts.CoverKind.Debris:
                    // 잔해와 <b>같은 기계에 석재 표</b>를 끼우되, <b>흔드는 폭은 크게 키운다.</b>
                    // 성 밖 잔해 띠는 숲 담에서 밀도를 물려받은 것이라 0.45 로 고르게 깔리는데,
                    // 함락된 안뜰에서는 그 고름이 곧 <b>치워 놓은 것</b>으로 보였다(사용자 지적 —
                    // 담 앞 잔해가 줄을 맞춰 늘어서 있었다). 1.0 은 이웃 칸을 넘나드는 값이고,
                    // 넘나들어 뭉치고 비는 것이 여기서는 <b>목적</b>이다.
                    AddRubble(plan, "Debris_" + suffix, cover, heart, CourtyardRubbleProps,
                        DebrisScatter, DebrisEdgeDrop, shapeDecidesAxis: true);
                    continue;

                case BattleStageLayouts.CoverKind.Tomb:
                    // 석관은 <b>낮은 담과 같은 돌기둥</b>을 짧게 끊은 것이다 — 어휘가 늘지
                    // 않으므로 같은 방에 담과 관이 함께 서도 재질이 어긋나지 않는다.
                    // 종류를 적어야 하는 이유는 모양뿐이다: 2.4×1.2m 는 길쭉함이 2.0 배라
                    // <see cref="WallAspect"/>(2.5) 아래이고, 그대로 두면 덩어리로 판정돼
                    // <b>성 안 무덤방에 나무 궤짝이 쌓인다.</b>
                    AddLowWall(plan, "Tomb_" + suffix, cover);
                    continue;

                case BattleStageLayouts.CoverKind.Bare:
                    // 겉모습은 드레싱의 다른 곳이 이미 세웠다 — 여기서 한 겹 더 얹으면
                    // 한 자리에 물건이 둘이 된다. 박스를 숨기는 일만 남는데, 그것을
                    // 여기서 해야 하는 이유는 나머지 가지가 전부 <see cref="AddLowWall"/>
                    // 같은 생성 함수 안에서 숨김을 등록하기 때문이다.
                    plan.HiddenGreybox.Add(cover.Name);
                    continue;
            }

            float longSide = Mathf.Max(cover.Size.x, cover.Size.y);
            float shortSide = Mathf.Max(0.01f, Mathf.Min(cover.Size.x, cover.Size.y));

            if (longSide / shortSide >= WallAspect)
                AddLowWall(plan, "LowWall_" + suffix, cover, LowWallReveal, layout.WallRuin);
            else
                AddCoverPile(plan, "Pile_" + suffix, cover);
        }
    }

    /// <summary>
    /// 경계 폴리곤 꼭짓점의 평균. <see cref="AddThicket"/> 이 <b>어느 면이 안쪽인지</b>를
    /// 이걸로 정한다 — 덤불 줄은 길을 보는 면에 깔려야 "막히는 선"이 되고, 반대 면에 깔면
    /// 아무도 보지 않는 숲 뒤에 깔린다.
    ///
    /// <para>정확한 무게중심일 필요가 없다 — <b>네 면 중 하나를 고르는 데만</b> 쓰므로
    /// 대략 가운데면 충분하다(스테이지 1 은 −0.5, 실제 대칭축은 −1).</para>
    /// </summary>
    static Vector2 PolygonHeart(BattleStageLayouts.Layout layout)
    {
        Vector2 sum = Vector2.zero;
        foreach (BattleStageLayouts.Wall wall in layout.Walls)
            sum += wall.A;

        return layout.Walls.Length == 0 ? Vector2.zero : sum / layout.Walls.Length;
    }

    /// <summary>
    /// 맵 안쪽 엄폐물을 <b>목책</b>으로 덮는다(<c>SM_WallWoodB</c> — 통나무를 세워 엮고
    /// 버팀목을 댄 방벽). 둘레의 <see cref="BattleStageLayouts.WallKind.Palisade"/> 와 같은
    /// 프리팹이므로 <b>어휘가 늘지 않는다</b> — 성 밖에서 나무로 세운 것은 둘레든 안쪽이든
    /// 같은 물건이다.
    ///
    /// <para><b>왜 돌기둥이 아닌가.</b> 성 <b>바깥</b>의 칸막이이기 때문이다. 석재로 세우면
    /// 성벽과 같은 재질이 성문 앞까지 내려와 "여기부터 성"이라는 선이 흐려지는데, 둘레를
    /// 능선·목책으로 갈라 놓은 이유(<see cref="BattleStageLayouts.WallKind"/>)가 그대로
    /// 적용된다 — 다른 재질이 옆에 서야 성벽이 <b>성</b>으로 읽힌다.</para>
    ///
    /// <para><b>키를 누르지 않는다.</b> 다른 <see cref="BattleStageLayouts.CoverKind"/> 는
    /// 보이는 높이를 <c>Cover</c> 박스(1.2m)에 맞추지만, 4.75m 통나무를 4배로 누르면 결이
    /// 뭉개져 바닥에 누운 판이 된다(<see cref="AddLowWall"/> 이 성벽으로 저벽을 만들려다
    /// 두 번 실패한 것과 같은 이유). 막는 일은 여전히 박스가 하고, <b>보이는 것이 더 높은
    /// 것은 어긋남이 아니다</b> — 어느 쪽 높이로 재도 지나갈 수 없다.</para>
    ///
    /// <para>pivot 이 −Z 끝이라 담류의 공통 축을 그대로 쓴다(<see cref="AddFenceRun"/>).</para>
    /// </summary>
    static void AddCoverPalisade(
        DressingPlan plan, string prefix, BattleStageLayouts.Cover cover)
    {
        bool alongX = cover.Size.x >= cover.Size.y;
        float runLength = alongX ? cover.Size.x : cover.Size.y;
        Vector2 direction = alongX ? new Vector2(1f, 0f) : new Vector2(0f, 1f);

        AddFenceRun(
            plan, prefix,
            cover.Center - direction * (runLength * 0.5f),
            cover.Center + direction * (runLength * 0.5f),
            cover.Ground, "SM_WallWoodB", BattleStageLayouts.PalisadeLength, cover.Name);
    }

    // ---- 숲이 길을 죄는 자리 --------------------------------------------------

    /// <summary>
    /// 엄폐물을 <b>숲의 밑동</b>으로 덮는다 — 덤불·통나무·풀·이끼 낀 돌.
    ///
    /// <para><b>이 함수가 맡는 것은 "막히는 선" 하나다.</b> 위에 서는 나무는
    /// <see cref="AddGrove"/> 가 따로 심는다. 둘을 나눈 이유는 <b>키 제한이 서로 다르기</b>
    /// 때문이다 — 밑동은 <c>Cover</c> 박스와 같은 1.2m 를 넘으면 안 되지만(눈과 손이
    /// 어긋난다), 나무는 카메라와의 거리가 정하는 훨씬 큰 상한을 갖는다.</para>
    ///
    /// <para>선을 깔지 않으면 플레이어는 <b>이유 없이 멈춘 것</b>으로 느낀다 —
    /// <see cref="AddRampartApron"/> 의 kerb 가 성벽 아래에서 하는 일과 같고, 이유도 같다.
    /// 그래서 안쪽 면(길을 보는 면)에는 <b>끊기지 않게</b> 깔고, 박스 안쪽은 나무가
    /// 채우므로 성기게만 둔다.</para>
    ///
    /// <para><b>차례가 정해져 있다.</b> 해시로 종류를 뽑으면 같은 줄에 같은 것이 몰리거나
    /// 비는 자리가 생기는데, 이 선은 <b>산울타리</b>라 고른 반복이 맞다. 자리와 종류는
    /// 규칙적으로 가고 <b>회전만</b> 해시로 흔들어 복제 티를 지운다.</para>
    /// </summary>
    static void AddThicket(
        DressingPlan plan, string prefix, BattleStageLayouts.Cover cover, Vector2 heart)
    {
        AddGroundBand(plan, prefix, cover, heart, ThicketProps);
    }

    /// <summary>
    /// 엄폐물을 <b>잔해</b>로 덮는다 — <see cref="AddThicket"/> 과 <b>같은 기계에 다른 물건</b>이다.
    ///
    /// <para><b>밀도를 그대로 물려받는 것이 요점이다.</b> 마당·숲길의 담 16개는 원래 덤불이었고,
    /// 그 촘촘함(막는 선 0.9m · 앞 띠 1.5m · 속 3.5m)이 곧 그 구간의 시각 밀도였다. 잔해를
    /// 따로 흩뿌리는 함수를 새로 쓰면 <b>같은 자리가 헐거워져</b> 숲을 걷어낸 만큼 화면이
    /// 비어 버린다 — 그래서 배치는 한 글자도 안 바꾸고 <see cref="RubbleProps"/> 만 갈아 끼운다.</para>
    ///
    /// <para><b>기울기가 유일하게 다른 점이다.</b> 덤불은 땅에서 자란 것이라 똑바로 서지만
    /// 잔해는 <b>떨어져 누운 것</b>이라, 조각을 기울여야 "놓았다"가 아니라 "무너졌다"로
    /// 읽힌다. 기울기는 표가 <b>조각마다</b> 갖는다(<see cref="RubbleProps"/>) —
    /// 그 이유는 그 표의 주석에 있다.</para>
    /// </summary>
    /// <param name="props">
    /// 깔 것들. 비우면 <see cref="RubbleProps"/>(성 밖 어휘) — 성 <b>안</b>의 잔해는
    /// <see cref="CourtyardRubbleProps"/> 를 넘긴다
    /// (<see cref="BattleStageLayouts.CoverKind.Debris"/>).
    /// </param>
    /// <param name="scatter">
    /// 격자에서 흔드는 폭(간격 대비). <b>0.45 가 기본인 이유</b>는 그 위로 가면 이웃 칸을
    /// 넘나들어 뭉치는 자리와 비는 자리가 생기고, 그러면 <b>막히는 선</b>이 끊겨 보이기
    /// 때문이다.
    ///
    /// <para><b>안뜰 잔해는 일부러 그 선을 넘긴다.</b> 거기서 뭉치고 비는 것은 결함이 아니라
    /// <b>목적</b>이다 — 0.45 로 깔았더니 담 앞에 잔해가 <b>줄을 맞춰 늘어서</b> 폐허가 아니라
    /// 치워 놓은 것으로 보였다(사용자 지적). 막는 일은 <c>Cover</c> 박스가 하므로 선이
    /// 끊겨 보이는 대가는 여기서만 치를 수 있다.</para>
    /// </param>
    /// <param name="edgeDrop">
    /// 막히는 선의 조각을 <b>이 비율만큼 빼먹는다</b>. 자리를 흔드는 것만으로는 개수가
    /// 그대로라 <b>간격만 들쭉날쭉한 줄</b>이 되는데, 군데군데 빠져야 줄이 아니라 무더기가 된다.
    /// </param>
    static void AddRubble(
        DressingPlan plan, string prefix, BattleStageLayouts.Cover cover, Vector2 heart,
        (string Prefab, float Scale, float Tilt, float Lift)[] props = null,
        float scatter = 0.45f, float edgeDrop = 0f, bool shapeDecidesAxis = false)
    {
        AddGroundBand(plan, prefix, cover, heart, props ?? RubbleProps, scatter, edgeDrop,
            shapeDecidesAxis);
    }

    /// <summary>
    /// 엄폐물의 <b>안쪽 면에서 안으로</b> 물건을 깔아 막히는 선을 만든다.
    /// <see cref="AddThicket"/>·<see cref="AddRubble"/> 의 공통 몸통이다.
    /// </summary>
    /// <param name="props">
    /// 놓을 것들. <c>Tilt</c> 는 그 조각을 앞뒤·좌우로 기울이는 최대 각(도)이고,
    /// <c>Lift</c> 는 그만큼 기울였을 때 <b>아래 모서리가 땅에 묻히는 것을 되돌리는</b> y 보정이다.
    /// 둘은 <b>언제나 한 쌍</b>이다 — 기울기만 주면 조각이 땅에 잠긴다.
    /// </param>
    /// <param name="scatter">
    /// 자리를 흔드는 정도(간격에 대한 비율). <b>0 이면 격자 그대로</b>다.
    ///
    /// <para><b>덤불은 0 이고 잔해는 0 이 아니다 — 그리고 그 차이가 이 인자의 전부다.</b>
    /// 덤불 줄은 <b>산울타리</b>라 고른 반복이 맞다(사람이 심은 것이다). 잔해는 <b>부서져
    /// 떨어진 것</b>이라 규칙적이면 안 되는데, 처음에는 같은 격자를 그대로 썼다.</para>
    ///
    /// <para>그 결과가 빌드에서 드러났다 — 성문 앞 좌우로 <b>돌이 1자로 늘어서</b> 있었다.
    /// 원인은 두 겹이다: ① 자리가 격자라 열 칸이 같은 x 를 반복하고 ② 종류를 순번
    /// (<c>index % length</c>)으로 뽑아 <b>칸마다 같은 프리팹이 같은 자리에</b> 떨어졌다.
    /// 즉 열 칸이 같은 줄을 열 번 그린 것이다.</para>
    ///
    /// <para>그래서 <b>둘 다 흔든다</b>: 자리는 간격의 ±<paramref name="scatter"/> 만큼,
    /// 종류는 <b>엄폐물 이름으로 뽑은 시작 위상</b>만큼 돌려서 — 칸이 달라지면 순환이
    /// 다른 데서 시작하므로 같은 것이 같은 자리에 오지 않는다. 여전히 해시라 재실행이
    /// diff 를 만들지 않는다(규칙 18 ①).</para>
    /// </param>
    static void AddGroundBand(
        DressingPlan plan, string prefix, BattleStageLayouts.Cover cover, Vector2 heart,
        (string Prefab, float Scale, float Tilt, float Lift)[] props, float scatter = 0f,
        float edgeDrop = 0f, bool shapeDecidesAxis = false)
    {
        // 종류 순환의 시작 위상 — 엄폐물마다 다르다(이름에서 뽑으므로 결정적).
        int phase = scatter <= 0.0001f
            ? 0
            : Mathf.FloorToInt(Deterministic(prefix + "phase", 0, 0) * props.Length);

        Vector2 toHeart = heart - cover.Center;
        bool faceAlongX = Mathf.Abs(toHeart.x) >= Mathf.Abs(toHeart.y);

        // <b>납작한 띠는 모양이 방향을 정한다</b>(<paramref name="shapeDecidesAxis"/>).
        // heart 쪽을 보는 축을 그대로 쓰면, 맵 한복판에서 x 로 치우친 가로 띠가 <b>긴 쪽을
        // 깊이로</b> 잡는다 — 그러면 조각이 한쪽 끝면에만 촘촘히 쌓이고 나머지 40m 가 성기게
        // 남는다(실측: 가운데 남띠가 52개/100m² 로 다른 띠 212~230 의 1/4 이었다).
        // <c>depth</c> 는 <b>두께</b>여야 <see cref="ThicketBandDepth"/> 로직이 뜻대로 돈다.
        //
        // 임계 4 는 "누가 봐도 띠"인 것만 걸러 낸다 — 덩어리(1~2)는 예전 판정을 그대로 쓴다.
        //
        // <b>왜 기본값이 아닌가.</b> 이 판정은 <see cref="BattleStageLayouts.CoverKind.Rubble"/>
        // 에도 똑같이 걸리는데, 켜면 스테이지 1 의 잔해 여섯 장(<c>Cover_YardMouth*</c> ·
        // <c>Cover_Breach*</c>)이 함께 움직인다. 같은 버그를 그쪽도 앓고 있을 것이나 그 배치는
        // <b>직전 커밋에서 눈으로 맞춘 것</b>이라, 검증 없이 흔들지 않는다. 스테이지 1 을 손볼
        // 때 함께 켜고 렌더로 확인할 것.
        if (shapeDecidesAxis)
        {
            float longer = Mathf.Max(cover.Size.x, cover.Size.y);
            float shorter = Mathf.Max(0.01f, Mathf.Min(cover.Size.x, cover.Size.y));
            if (longer / shorter >= BandShapeAspect)
                faceAlongX = cover.Size.x < cover.Size.y;
        }

        float sign = faceAlongX
            ? Mathf.Sign(toHeart.x == 0f ? 1f : toHeart.x)
            : Mathf.Sign(toHeart.y == 0f ? 1f : toHeart.y);

        Vector2 normal = faceAlongX ? new Vector2(sign, 0f) : new Vector2(0f, sign);
        Vector2 along = faceAlongX ? new Vector2(0f, 1f) : new Vector2(1f, 0f);

        float depth = faceAlongX ? cover.Size.x : cover.Size.y;
        float runLength = faceAlongX ? cover.Size.y : cover.Size.x;
        Vector2 face = cover.Center + normal * (depth * 0.5f);

        // ① 막히는 선 — 안쪽 면 바로 안쪽에 끊기지 않게.
        int edgeCount = Mathf.Max(2, Mathf.RoundToInt(runLength / ThicketEdgeSpacing));
        for (int i = 0; i < edgeCount; i++)
        {
            // 군데군데 빼먹는다 — 자리만 흔들면 <b>간격이 다른 줄</b>이 될 뿐이다.
            if (edgeDrop > 0.0001f && Deterministic(prefix + "edgeDrop", i, 0) < edgeDrop)
                continue;

            var kind = props[(i + phase) % props.Length];
            float step = runLength / edgeCount;
            Vector2 spot =
                face
                + along * (((i + 0.5f) / edgeCount - 0.5f) * runLength
                    + (Deterministic(prefix + "edgeJ", i, 0) - 0.5f) * 2f * scatter * step)
                - normal * (ThicketEdgeInset
                    + Deterministic(prefix + "edgeJ", i, 1) * scatter * step);

            plan.Props.Add(new PropPlacement(
                $"{prefix}_Edge_{i:00}", kind.Prefab,
                new Vector3(spot.x, cover.Ground + kind.Lift, spot.y),
                BandRotation(prefix + "edge", i, kind.Tilt),
                Vector3.one * kind.Scale));
        }

        // ② 앞 띠 — 안쪽 면에서 <see cref="ThicketBandDepth"/> 까지 <b>촘촘하게.</b>
        //    여기가 플레이어가 실제로 보는 부분이다(그 뒤는 나무 밑동에 가린다). 처음에
        //    깊이 전체를 3m 격자로 고르게 깔았더니 <b>덤불이 띄엄띄엄 놓인 빈 땅</b>이 되어,
        //    막히는 자리가 눈에 보이지 않았다(렌더 확인).
        int fill = 0;
        fill = AddBandPatch(
            plan, prefix, cover, face, normal, along, runLength,
            0f, Mathf.Min(ThicketBandDepth, depth), ThicketBandSpacing, fill, props,
            phase, scatter);

        // ③ 속 — 나머지 깊이는 성기게. 나무가 서고 클러터가 바닥을 메운다.
        if (depth > ThicketBandDepth)
        {
            AddBandPatch(
                plan, prefix, cover, face, normal, along, runLength,
                ThicketBandDepth, depth, ThicketDeepSpacing, fill, props, phase, scatter);
        }

        plan.HiddenGreybox.Add(cover.Name);
    }

    /// <summary>
    /// 한 조각의 회전. yaw 는 언제나 해시로 돌리고, <paramref name="tilt"/> 가 0 이 아니면
    /// <b>앞뒤·좌우로도</b> 기울인다 — 그것이 "자란 것"과 "무너진 것"을 가른다.
    ///
    /// <para><b><paramref name="tilt"/> 가 90 이상이면 "눕힌다"는 뜻이다.</b> 기울기는 ±tilt
    /// 균등이라 90 을 줘도 절반은 거의 선 채로 남는데, <b>벽판·기둥은 서면 안 된다</b> —
    /// 4m 짜리가 길가에 서서 화면을 먹는다. 그래서 90 이상은 <b>90 을 고정으로 주고
    /// 나머지(tilt−90)만 흔드는</b> 것으로 해석한다.</para>
    ///
    /// <para>눕히는 축이 <b>Z</b> 인 것은 이 팩의 벽판이 <b>얇은 쪽이 X</b> 이기 때문이다
    /// (<c>SM_Wall1VerVBarsBricks</c> 가 0.41 × 4.07 × 4.05). Z 로 90° 돌려야 두께가 높이로
    /// 와서 0.41m 가 되고, X 로 돌리면 깊이 4.05m 가 높이가 되어 <b>세운 것과 다를 바 없다</b>.</para>
    ///
    /// <para>기존 어휘의 tilt 는 전부 90 미만(38 · 42 · 14 …)이라 이 규약이 늘어도 예전
    /// 배치는 한 조각도 움직이지 않는다.</para>
    /// </summary>
    static Vector3 BandRotation(string key, int index, float tilt)
    {
        float yaw = Deterministic(key, index, 0) * 360f;
        if (tilt <= 0.0001f)
            return new Vector3(0f, yaw, 0f);

        if (tilt >= 90f)
        {
            float jitter = tilt - 90f;
            return new Vector3(
                (Deterministic(key, index, 1) - 0.5f) * 2f * jitter,
                yaw,
                90f + (Deterministic(key, index, 2) - 0.5f) * 2f * jitter);
        }

        return new Vector3(
            (Deterministic(key, index, 1) - 0.5f) * 2f * tilt,
            yaw,
            (Deterministic(key, index, 2) - 0.5f) * 2f * tilt);
    }

    /// <summary>
    /// 안쪽 면에서 <paramref name="fromDepth"/>~<paramref name="toDepth"/> 사이를 격자로 채운다.
    /// <b>줄을 하나 걸러 반 칸씩 밀어</b> 오점형(quincunx)으로 놓는다 — 정사각 격자 그대로면
    /// 덤불 사이로 곧은 통로가 보여 "지나갈 수 있어 보이는데 막힌다"가 된다.
    /// </summary>
    static int AddBandPatch(
        DressingPlan plan, string prefix, BattleStageLayouts.Cover cover,
        Vector2 face, Vector2 normal, Vector2 along, float runLength,
        float fromDepth, float toDepth, float spacing, int index,
        (string Prefab, float Scale, float Tilt, float Lift)[] props,
        int phase, float scatter)
    {
        int rows = Mathf.Max(1, Mathf.RoundToInt((toDepth - fromDepth) / spacing));
        int columns = Mathf.Max(1, Mathf.RoundToInt(runLength / spacing));
        float columnStep = runLength / columns;
        float rowStep = (toDepth - fromDepth) / rows;

        for (int row = 0; row < rows; row++)
        {
            float depth = fromDepth + (row + 0.5f) / rows * (toDepth - fromDepth);
            float stagger = (row & 1) == 0 ? 0f : 0.5f;

            for (int column = 0; column < columns; column++)
            {
                var kind = props[(index + phase) % props.Length];

                float t = (column + 0.5f + stagger) / columns - 0.5f;
                if (t > 0.5f)
                    t -= 1f;

                // 격자에서 흔든다 — 깊이는 <b>면 밖으로 나가지 않게</b> 반만 흔든다.
                // 앞으로 새면 잔해가 길 위에 놓여 "지나갈 수 있어 보이는데 막힌다"가 된다.
                float slide =
                    (Deterministic(prefix + "fillJ", index, 0) - 0.5f) * 2f * scatter * columnStep;
                float sink =
                    (Deterministic(prefix + "fillJ", index, 1) - 0.5f) * scatter * rowStep;

                Vector2 spot =
                    face + along * (t * runLength + slide) - normal * (depth + sink);

                plan.Props.Add(new PropPlacement(
                    $"{prefix}_Fill_{index:00}", kind.Prefab,
                    new Vector3(spot.x, cover.Ground + kind.Lift, spot.y),
                    BandRotation(prefix + "fill", index, kind.Tilt),
                    Vector3.one * kind.Scale));

                index++;
            }
        }

        return index;
    }

    /// <summary>
    /// 안뜰 잔해(<see cref="BattleStageLayouts.CoverKind.Debris"/>)를 흔드는 폭.
    /// <b>0.5 를 넘기는 유일한 자리다</b> — 이유는 <see cref="AddRubble"/> 의 인자 주석에 있다.
    /// </summary>
    const float DebrisScatter = 1f;

    /// <summary>안뜰 잔해에서 막히는 선을 빼먹는 비율. 셋 중 하나쯤 빈다.</summary>
    const float DebrisEdgeDrop = 0.32f;

    /// <summary>막히는 선의 간격. 촘촘해야 <b>줄</b>로 읽힌다(kerb 와 같은 이유).</summary>
    /// <summary>
    /// 이 이상 길쭉하면 <see cref="AddGroundBand"/> 가 <b>두께를 깊이로</b> 잡는다 —
    /// heart 방향 판정보다 모양이 우선한다. 자세한 이유는 그 함수 안 주석.
    /// </summary>
    const float BandShapeAspect = 4f;

    const float ThicketEdgeSpacing = 0.9f;

    /// <summary>선을 면에서 안으로 물리는 거리. 밖으로 나가면 길 위에 덤불이 놓인다.</summary>
    const float ThicketEdgeInset = 0.35f;

    /// <summary>안쪽 면에서 이 깊이까지가 <b>보이는 부분</b>이라 촘촘히 채운다.</summary>
    const float ThicketBandDepth = 4.5f;

    const float ThicketBandSpacing = 1.5f;

    const float ThicketDeepSpacing = 3.5f;

    /// <summary>
    /// 숲 밑동의 어휘. <b>전부 1.2m 이하</b>가 되도록 배율을 미리 곱해 두었다
    /// (native 높이 × 배율: 잡초 0.45×2.6 = 1.17 · 풀 0.38×2.9 = 1.10 · 삭정이 0.35 · 잔가지 0.21).
    /// <c>Cover</c> 박스 높이를 넘으면 눈에 보이는 것과 막히는 높이가 어긋난다.
    ///
    /// <para><b>돌(<c>SM_Rock9</c>)과 각재(<c>SM_TimbersS</c>)를 뺐다.</b> 처음에는 둘을 섞어
    /// 넣었는데, 렌더해 보니 동쪽 띠가 <b>숲이 아니라 목재 야적장</b>으로 보였다 — 켜켜이
    /// 쌓인 각재는 <b>켜서 쌓은 것</b>이라 사람 손을 말하고, 1.07m 짜리 바위가 줄지어 서면
    /// 채석장이 된다. 이 띠의 일은 "숲이 여기서 막는다"이므로 <b>초록이 지배해야</b> 하고,
    /// 나무 요소는 <b>삭정이</b>(쓰러져 삭은 것)만 남긴다.</para>
    ///
    /// <para>배율이 큰 것은 잡초·풀 프리팹이 원래 <b>발밑 장식용</b>이라 작기 때문이다 —
    /// 2.6~2.9 배로 키워야 사람 허리높이 <b>덤불</b>이 된다.</para>
    /// </summary>
    /// <remarks>
    /// <b>기울기와 y 보정이 전부 0 이다.</b> 여기 있는 것은 <b>땅에서 자란 것</b>이라 똑바로
    /// 서는 것이 맞고(기울어진 풀은 밟힌 것으로 보인다), 그래서 묻힐 일도 없다.
    /// 두 값은 잔해(<see cref="RubbleProps"/>)를 위해 있는 자리다.
    /// </remarks>
    static readonly (string Prefab, float Scale, float Tilt, float Lift)[] ThicketProps =
    {
        ("SM_Weed", 2.6f, 0f, 0f),
        ("SM_Grass22", 2.9f, 0f, 0f),
        ("SM_Weed", 2.1f, 0f, 0f),
        ("SM_Grass22", 2.4f, 0f, 0f),
        ("SM_PileOfWoodS1", 1f, 0f, 0f),
        ("SM_Weed", 2.4f, 0f, 0f),
        ("SM_Grass22", 2.7f, 0f, 0f),
        ("SM_BranchesBig1", 1.5f, 0f, 0f),
    };

    /// <summary>
    /// 잔해 어휘. <see cref="ThicketProps"/> 와 <b>자리를 맞바꾸는 표</b>라, 같은
    /// <see cref="AddGroundBand"/> 가 같은 밀도로 깐다.
    ///
    /// <para><b>새 프리팹이 하나도 없다.</b> 전부 협곡의 "뚫린 방어선"(<c>Ravine_*</c>)이
    /// 이미 쓰던 것이거나 <see cref="ApronProps"/> 에 있던 것이다 — 협곡에서 성문까지가
    /// <b>한 사건</b>으로 읽히려면 같은 물건이 이어져야 한다.</para>
    ///
    /// <para><b>배율은 전부 1.2m 이하가 되게 미리 곱해 두었다</b>(native 높이 × 배율:
    /// 통 1.19×0.95 = 1.13 · 석주 1.81×0.62 = 1.12 · 기둥밑동 1.48×0.7 = 1.04 ·
    /// 자루 1.08×0.9 = 0.97 · 석주 1.81×0.45 = 0.81 · 각재 0.95×0.75 = 0.71 ·
    /// 석주 1.81×0.35 = 0.63 · 나무궤 0.55×1.1 = 0.61 · 널판 0.10×1.3 = 0.13 ·
    /// 격자 0.20×0.55 = 0.11 · 바닥판 0.23×0.5 = 0.12).
    /// <c>Cover</c> 박스 높이를 넘으면 눈에 보이는 것과 막히는 높이가 어긋난다.</para>
    ///
    /// <para><b>납작한 것만으로는 폐허가 안 된다.</b> 처음엔 널판·격자·바닥판·들보처럼
    /// <b>부서진 티가 확실한 것</b> 위주로 열둘을 짰는데, 세워 놓고 보니 성문 앞이
    /// <b>바닥에 잔가지가 흩어진 빈 땅</b>이었다(렌더 확인) — 그 전의 궤짝 더미보다 오히려
    /// 허전했다. 이유는 <b>부피</b>다: 0.1m 짜리 널판은 43° 위에서 보면 <b>바닥 무늬</b>이지
    /// 물건이 아니다.</para>
    ///
    /// <para>그래서 <b>열여섯 중 열을 0.5m 이상</b>으로 채웠다.</para>
    ///
    /// <para><b>그 부피를 처음에는 <c>SM_Rock9</c> 세 크기가 맡았다 — 그게 틀렸다.</b>
    /// "무너진 성벽에서 나온 석재"라는 뜻으로 골랐는데, 빌드로 서서 보니 성문 앞에
    /// <b>바위가 좌우로 줄 맞춰 늘어서</b> 있었다(플레이 확인). 문제가 둘이었다:</para>
    ///
    /// <para>① <b>그 메시는 둘레 능선의 바위다.</b> 같은 것을 성벽 아래에 놓으면 무너진
    /// 석축이 아니라 <b>들판의 바위</b>로 읽힌다 — 성문 앞에 바위가 있을 이유가 없다.
    /// 그래서 <c>SM_FenceStoneSingleS</c> 로 바꿨다. 이것은 <c>AddLowWall</c> 이 낮은 담을
    /// 쌓는 <b>바로 그 돌기둥</b>이라, 부러져 누워 있으면 <b>무너진 담</b>이 된다 —
    /// 이 맵이 이미 쓰는 어휘이므로 재질도 뜻도 어긋나지 않는다. 덤으로 5,732 → 782 tris 다.</para>
    ///
    /// <para>② <b>줄로 선 것은 프리팹이 아니라 배치 탓이었다</b> — 그건
    /// <see cref="AddGroundBand"/> 의 <c>scatter</c> 가 고쳤다.</para>
    ///
    /// <para><b>궤짝·통·자루를 다시 넣은 것은 되돌린 것이 아니다.</b> 예전 문제는 그것들이
    /// <c>AddCoverPile</c> 로 <b>줄 맞춰 반듯하게 쌓여</b> 있던 것이지 존재 자체가 아니었다.
    /// 성이 털렸으면 <b>물자는 쏟아져 있어야</b> 맞고, 여기서는 열여섯 중 셋뿐이며 전부
    /// 잔해와 섞여 기울어 놓인다.</para>
    ///
    /// <para><b>열여섯 중 둘이 잡초다.</b> 잔해만 깔면 방금 부서진 <b>공사장</b>이 되는데,
    /// 사이로 풀이 자라 있으면 <b>버려진 지 오래된 전장</b>이 된다 — 성이 점령당한 것은
    /// 어제가 아니라는 뜻이라, 초록이 폐허를 지우는 것이 아니라 시간을 더한다.</para>
    ///
    /// <para><c>SM_WoodenBar</c>(7.25m)는 0.35 배로 줄여 <b>2.5m 짜리 부러진 들보</b>로 쓴다.
    /// 원래 길이 그대로면 담 하나를 혼자 가로질러 <b>일부러 놓은 난간</b>처럼 보인다.</para>
    ///
    /// <para><b>기울기를 조각마다 따로 갖는 이유 — 한 값으로 줬다가 절반이 땅에 잠겼다.</b>
    /// 처음엔 잔해 전체에 ±15° 를 줬는데, 밑동을 재 보니 33개가 지면 아래로 내려갔고
    /// 최악은 <b>−0.91m</b> 였다(실측). 두께 0.12m 짜리 바닥판이 0.9m 잠기면 <b>통째로
    /// 사라진다</b> — 프롭을 놓고 프레임에서 지운 셈이다.</para>
    ///
    /// <para>원인은 <b>납작하고 넓은 것일수록 기울일 때 더 깊이 잠긴다</b>는 데 있다:
    /// 잠기는 깊이가 <c>바닥면 반대각선 × sin(기울기)</c> 라, 1.97×1.90m 짜리 바닥판은
    /// 15° 만 기울여도 0.35m 가 들어간다. 그런데 <b>납작한 것은 애초에 기울일 필요가 없다</b> —
    /// 바닥에 붙어 누운 널판·격자·들보는 그 자체로 "떨어진 것"이다.</para>
    ///
    /// <para>그래서 <b>기울기는 부피 있는 것에만</b> 준다(돌·궤짝·통·자루·각재·기둥밑동 12°),
    /// 납작한 것과 풀은 0 이다. 그리고 기울인 것에는 <c>Lift</c> 를 함께 적어 잠긴 만큼을
    /// 되돌린다 — <b>둘은 언제나 한 쌍</b>이라 하나만 고치면 다시 잠기거나 뜬다.</para>
    /// </summary>
    /// <remarks>
    /// <b>부러진 석주 둘은 크게 기울여 눕힌다(38° · 42°).</b> 처음에는 다른 것들처럼 14° 만
    /// 줬는데, 그러면 <b>거의 똑바로 서서</b> 화면에 <b>흰 드럼통 무더기</b>로 보였다
    /// (빌드 확인) — 석주는 원래 세로로 서는 물건이라 조금 기울여서는 "선 것"으로 읽힌다.
    /// 크게 기울여야 <b>부러져 넘어진 것</b>이 된다.
    ///
    /// <para>셋에서 <b>둘로 줄인 것</b>도 같은 화면이 시켰다. 열여섯 중 셋이면 좁은 칸에
    /// 두셋이 몰려 <b>기둥을 쌓아 둔 것</b>처럼 보인다. 빠진 자리는 두 번째 크기의 통이
    /// 채운다 — 통은 굴러가는 물건이라 흩어져 있는 것이 자연스럽다.</para>
    ///
    /// <para>tris 도 같이 내려갔다: 열여섯 평균 3,000 → <b>1,135</b>. 비싼 넷
    /// (<c>SM_Rock9</c> 5,732 · <c>SM_PileOfWoodS1</c> 5,312 · <c>SM_crate</c> 4,484 ·
    /// <c>SM_BoxesWithFabricS1</c> 3,444)을 뺀 자리에 782~1,786 짜리가 들어왔기 때문이다.
    /// 이 표는 스테이지 1 에서 400개 넘게 깔리므로 한 개당 tris 가 그대로 예산이다.</para>
    /// </remarks>
    static readonly (string Prefab, float Scale, float Tilt, float Lift)[] RubbleProps =
    {
        ("SM_WoodFromWall", 1.3f, 0f, 0f),
        ("SM_FenceStoneSingleS", 0.62f, 38f, 0.10f),
        ("SM_WoodenBoxClosed", 1.1f, 14f, 0.07f),
        ("SM_WoodenBars", 0.55f, 0f, 0f),
        ("SM_Weed", 1.7f, 0f, 0f),
        ("SM_BarrelClosed", 0.75f, 16f, 0.07f),
        ("SM_Floor", 0.5f, 0f, 0f),
        ("SM_BarrelClosed", 0.95f, 14f, 0.08f),
        ("SM_WoodenBar_1", 1.6f, 0f, 0f),
        ("SM_FenceStoneSingleS", 0.38f, 42f, 0.07f),
        ("SM_WoodenAngle_B", 0.6f, 0f, 0f),
        ("SM_TimbersS", 0.75f, 12f, 0.18f),
        ("SM_Grass22", 1.9f, 0f, 0f),
        ("SM_BridgeCol", 0.7f, 14f, 0.08f),
        ("SM_WoodenBar", 0.35f, 0f, 0f),
        ("SM_LinenBags", 0.9f, 14f, 0.09f),
    };

    /// <summary>
    /// 성 <b>안</b>의 잔해 어휘(<see cref="BattleStageLayouts.CoverKind.Debris"/>).
    /// <see cref="RubbleProps"/> 와 <b>같은 기계에 다른 재료</b>다 — 배치는
    /// <see cref="AddGroundBand"/> 가 똑같이 하고 목록만 갈린다.
    ///
    /// <para><b>열여덟 중 열둘이 석재다</b> — 무너진 성벽 조각 둘 · 넘어진 버팀기둥 넷 ·
    /// 넘어진 석주 둘 · 넘어진 석책 둘 · 부러진 담 조각 셋(과 기둥 밑동 둘). 나머지는
    /// 쏟아진 물자 셋이고, 배열에서 <b>큰 것과 작은 것이 한 칸씩 번갈아</b> 놓여 화면에서
    /// 섞인다.</para>
    ///
    /// <para><b>격자 벽판은 쓰지 않는다 — 이름과 달리 나무다.</b> <c>SM_Wall1VerVBarsBricks</c> ·
    /// <c>…Moss</c> · <c>…PlanksMoss</c> · <c>SM_Wall2WindowBigO</c> · <c>SM_WallDooro</c> 는
    /// 4×4m 짜리라 눕히면 두께 0.41m 로 상한을 지키면서 바닥을 크게 덮는 <b>이상적인 치수</b>지만,
    /// 실제로 세워 보니 다섯 다 <b>나무 창살 틀</b>이었다(렌더 확인). 석조 안뜰에 깔면 폐허가
    /// 아니라 <b>목재 울타리를 쌓아 둔 것</b>으로 읽힌다 — <c>SM_Floor</c> 를 버린 것과 같은
    /// 종류의 실수라 같은 자리에 적어 둔다.</para>
    ///
    /// <para><b>왜 큰 조각이 필요한가 — 여기가 길을 좁히는 자리다.</b> <c>Debris</c> 커버는
    /// <c>HiddenGreybox</c> 로 회색 박스를 <b>끄기 때문에</b>(<see cref="AddGroundBand"/> 끝)
    /// 이 목록이 곧 눈에 보이는 전부다. 예전 어휘는 1m 안팎의 조각뿐이라 막는 높이(1.2m)보다
    /// 보이는 것이 낮았고 — 실측 평균 0.83~1.07m — <b>눈에는 바닥인데 몸이 막히는</b> 투명벽이
    /// 됐다(사용자 지적).</para>
    ///
    /// <para><b>답은 높이가 아니라 면적이다.</b> 높이를 올리면 카메라를 가리므로 못 올린다.
    /// 대신 <b>눕히면</b> 얇은 쪽이 높이로 와서 상한을 지키면서 바닥을 길게 덮는다 —
    /// 버팀기둥 4.94m 짜리가 높이 0.68m · 길이 2.5m 로 눕고, 석책은 높이 0.20m 로 2.7m 를
    /// 덮는다. 낮게 깔린 큰 실루엣이 "무너진 것"으로 읽힌다. 눕히는 방법은
    /// <see cref="BandRotation"/> 의 tilt ≥ 90 규약이다.</para>
    ///
    /// <para><b>길이는 2.7m 를 넘기지 않는다.</b> 띠의 두께가 2.2~4m 인데 그보다 긴 것을
    /// 누이면 <b>복도로 삐져나온다</b> — 드레싱에는 콜라이더가 없으므로 그 자리는 "막힌 것처럼
    /// 보이는데 걸어서 통과"가 된다(<see cref="BattleStageDressing"/> 의 EnsureProp). 배율은
    /// 그 상한에서 거꾸로 잡은 값이다.</para>
    ///
    /// <para>어휘가 <b>성벽 그 자체의 부재</b>(벽판 · 버팀기둥 · 석주)인 것은 이 안뜰이
    /// <b>성이 무너진 자리</b>여서다. 안뜰의 담도 같은 돌기둥으로 서 있으므로
    /// (<see cref="AddLowWall"/>), 그것이 부러져 누워 있으면 곧장 <b>무너진 담</b>으로 읽힌다.</para>
    ///
    /// <para><b>잡초가 없다.</b> 성 밖 폐허에서는 초록이 "버려진 지 오래"를 더하지만
    /// (<see cref="RubbleProps"/> 주석), 포장된 안뜰에서는 <b>포장을 지운다</b> —
    /// 시간을 말하는 몫은 쓰러진 채 남은 석재가 대신 진다.</para>
    ///
    /// <para><b>물자 다섯을 남긴 이유는 성 밖 표와 같다</b> — 성이 털렸으면 물자는 쏟아져
    /// 있어야 맞다. 전부 기울여 놓이고 석재와 섞이므로 "잘 굴러가는 창고"로는 안 읽힌다.</para>
    ///
    /// <para>배율은 전부 <b>1.2m 이하</b>가 되게 미리 곱해 두었다 — <c>Cover</c> 박스 높이를
    /// 넘으면 눈에 보이는 것과 막히는 높이가 어긋난다. 눕힌 것은 <b>두께 × 배율</b>이 높이다
    /// (버팀기둥 1.36×0.5 = 0.68 · 석주 0.89×0.55 = 0.49 · 석책 0.65×0.3 = 0.20), 세운 것은
    /// 예전 그대로다(성벽 조각 5.90×0.2 = 1.18 · 담 조각 1.12 · 통 1.13 · 자루 0.97).
    /// <b>눕히면 높이가 남으므로 배율을 크게 줄 수 있고, 그래서 면적이 커진다</b> — 이 표가
    /// 부피를 버는 방법이 그것이다.</para>
    ///
    /// <para><b><c>SM_Floor</c> 는 쓰지 않는다 — 세워 놓고 보니 석재가 아니었다.</b> 이름과
    /// 달리 <b>붉은 나무 널마루</b>이고(렌더 확인 — 안뜰 한복판에 4×4m 짜리 <b>나무 덱</b>이
    /// 깔렸다), 3.9m 나 되어 한 장이 화면을 먹는다. 스테이지 1 이 이 프리팹을 성문 앞에서
    /// 쓰는 것은 거기가 <b>목조 구조물이 부서진 자리</b>여서다 — 포장된 안뜰에는 해당이 없다.</para>
    /// </summary>
    static readonly (string Prefab, float Scale, float Tilt, float Lift)[]
        CourtyardRubbleProps =
    {
        // 큰 석재 / 작은 조각을 <b>한 칸씩 번갈아</b> 놓는다 — 배치가 배열을 순환하므로
        // (<c>props[(i + phase) % props.Length]</c>) 이 순서가 곧 화면의 섞임이다.
        ("SM_CastleWall", 0.2f, 22f, 0.05f),                   // 무너진 성벽 조각 2.9m
        ("SM_FenceStoneSingleS", 0.62f, 38f, 0.10f),
        ("SM_CastleWallSupport", 0.5f, 100f, 0.07f),           // 넘어진 버팀기둥 2.5m
        ("SM_BarrelClosed", 0.95f, 14f, 0.08f),
        ("SM_StoneBridgeColumns", 0.55f, 100f, 0.08f),         // 넘어진 석주 2.5m
        ("SM_BridgeCol", 0.7f, 14f, 0.08f),
        ("SM_FenceStoneS", 0.3f, 100f, 0.06f),                 // 넘어진 석책 2.7m
        ("SM_FenceStoneSingleS", 0.45f, 42f, 0.08f),
        ("SM_CastleWallSupport2", 0.45f, 100f, 0.07f),         // 넘어진 버팀기둥 2.2m
        ("SM_crate", 1f, 12f, 0.10f),
        ("SM_CastleWall", 0.15f, 28f, 0.05f),                  // 작은 성벽 조각 2.1m
        ("SM_BridgeCol", 0.4f, 20f, 0.06f),
        ("SM_CastleWallSupport3", 0.5f, 100f, 0.07f),          // 넘어진 버팀기둥 2.5m
        ("SM_LinenBags", 0.9f, 14f, 0.09f),
        ("SM_StoneBridgeColumns", 0.4f, 100f, 0.06f),          // 넘어진 석주 1.8m
        ("SM_FenceStoneSingleS", 0.62f, 30f, 0.08f),
        ("SM_FenceStoneS", 0.24f, 100f, 0.06f),                // 넘어진 석책 2.2m
        ("SM_CastleWallSupport4", 0.4f, 100f, 0.07f),          // 넘어진 버팀기둥 2.0m
    };

    /// <summary>
    /// 칸막이로 볼 길쭉함의 기준. 2.5 로 잡으면 마당 담(3×8) · 우물 광장 담(2.5×12) ·
    /// 문턱(2.5×11.4)은 석벽이 되고, 짐더미 자리(3×3) · 회랑 덩어리(8×12) ·
    /// 야영지 수레 자리(4×2.5)는 짐더미가 된다.
    /// </summary>
    const float WallAspect = 2.5f;

    /// <summary>
    /// 뭉툭한 엄폐물을 짐으로 채운다. 넓이에 비례해 개수를 잡되 상한을 둔다 — 8×12m 짜리를
    /// 밀도대로 채우면 상자 열여섯 개가 들어가 <b>짐이 아니라 벽</b>이 된다.
    ///
    /// <para>전부 1.2m 이하라 <c>Cover</c> 높이를 넘지 않는다. 넘으면 눈에 보이는 것과
    /// 실제로 막히는 높이가 어긋난다.</para>
    /// </summary>
    static void AddCoverPile(
        DressingPlan plan, string prefix, BattleStageLayouts.Cover cover)
    {
        string[] kinds =
        {
            "SM_crate", "SM_BarrelClosed", "SM_WoodenBoxClosed",
            "SM_LinenBags", "SM_BoxesWithFabricS1", "SM_TimbersS",
        };

        // 넓이에 비례하되 위아래를 막는다. 아래는 "덩어리로 안 읽히는 것"을, 위는
        // <b>수레·천막처럼 그 자리의 성격을 말하는 큰 소품이 이미 서 있는 것</b>을
        // 감안한 값이다 — 밀도대로 채우면 그 소품이 상자 더미에 파묻힌다.
        float area = cover.Size.x * cover.Size.y;
        int count = Mathf.Clamp(Mathf.RoundToInt(area / 5f), 3, 8);

        // <b>고르기 시작하는 종류를 자리마다 다르게 뽑는다.</b> 예전에는 언제나 <c>kinds[0]</c>
        // 부터였는데, 그러면 <b>개수가 같은 더미는 내용물까지 같아진다</b> — 셋씩 든 더미가
        // 열 개 이어진 성문 앞 물자 띠에서 상자·통·궤짝 세 가지가 열 번 그대로 반복돼
        // 복제한 티가 났다(렌더 확인). 자리 이름에서 시작점을 뽑으면 같은 규칙·같은 개수인
        // 채로 내용물만 갈린다.
        int start = Mathf.FloorToInt(Deterministic(prefix, 0, 3) * kinds.Length);

        for (int i = 0; i < count; i++)
        {
            float spreadX = Deterministic(prefix, i, 0);
            float spreadZ = Deterministic(prefix, i, 1);
            float turn = Deterministic(prefix, i, 2);

            // 가장자리에 딱 붙으면 박스 밖으로 삐져나가므로 한 뼘 안쪽으로만 흩는다.
            Vector2 offset = new(
                (spreadX - 0.5f) * Mathf.Max(0f, cover.Size.x - 1f),
                (spreadZ - 0.5f) * Mathf.Max(0f, cover.Size.y - 1f));

            plan.Props.Add(new PropPlacement(
                $"{prefix}_{i:00}",
                kinds[(start + i) % kinds.Length],
                new Vector3(
                    cover.Center.x + offset.x, cover.Ground, cover.Center.y + offset.y),
                turn * 360f));
        }

        plan.HiddenGreybox.Add(cover.Name);
    }

    // ---- 스테이지 1 — 성 바깥 진입로 ------------------------------------------

    /// <summary>
    /// <b>성을 바깥에서 올려다보는 구역.</b> 플레이어는 남쪽 야영지에서 시작해 다리 목을
    /// 지나 성문 앞까지 올라간다. 따라서 <b>북쪽 끝이 전부 배경</b>이고, 거기에 이 팩에서
    /// 가장 큰 것들(성벽 · 32m 사각 탑)을 몰아 둔다 — 카메라 정반대라 아무것도 가리지 않으면서
    /// "저기가 목적지"를 한눈에 말해 준다.
    ///
    /// <para><b>둘레의 어휘가 남→북으로 바뀐다</b> — 목책(우리 진영) → 난간(협곡) →
    /// 능선(성 밖 들판) → 성벽(성문). 그 배치는 여기가 아니라
    /// <see cref="BattleStageLayouts"/> 의 <c>Walls</c> 가 갖는다(변마다
    /// <see cref="BattleStageLayouts.WallKind"/> 로 적혀 있다). 그래서 이 함수는
    /// <b>둘레에 아무것도 놓지 않는다</b> — <see cref="AddPerimeter"/> 가 폴리곤에서 유도한다.</para>
    /// </summary>
    static DressingPlan BuildStage1(
        BattleStageLayouts.Layout layout, List<Corridor> bodies)
    {
        DressingPlan plan = new();

        // ① 협곡 가장자리의 바위 — 난간 너머에 쌓아 "이 아래는 낭떠러지"로 읽히게 한다.
        //    난간 자체는 AddPerimeter 가 세운다(레이아웃이 그 변들을 Railing 으로 표시했다).
        //
        //    다리 목의 어깨(변 2·14)에 성벽을 세우지 않는 것도 레이아웃이 정한다 — 길이는
        //    10.5m 로 충분하지만 다리 위 플레이어의 남동 5.2m 지점에 오므로, 5.9m 짜리
        //    성벽이면 시선 높이 4.9m 를 넘어 <b>플레이어를 덮는다.</b>
        //    <b>양쪽 어깨 여섯 개가 전부 명시 배치다</b>(씬에서 손으로 잡아 Diff → 백포트).
        //    서쪽이 먼저였고 동쪽은 절차 생성으로 남아 있었는데, 그쪽도 손으로 잡으면서
        //    형식이 하나로 맞았다. 회전·크기는 원래 <see cref="AddRockCluster"/> 가 낸 값
        //    그대로다 — <b>옮긴 것은 위치뿐</b>이라 무리의 크기 분포가 유지된다.
        plan.Props.Add(new PropPlacement(
            "Rock_ShoulderEast_00", "SM_Rock9",
            new Vector3(10.01f, 0f, -17.99f), 284.786f, new Vector3(0.476f, 0.428f, 0.476f)));
        plan.Props.Add(new PropPlacement(
            "Rock_ShoulderEast_01", "SM_Rock9",
            new Vector3(14.33f, 0f, -13.46f), 305.529f, new Vector3(0.587f, 0.529f, 0.587f)));
        plan.Props.Add(new PropPlacement(
            "Rock_ShoulderEast_02", "SM_Rock9",
            new Vector3(12.38f, 0f, -10.47f), 234.871f, new Vector3(0.671f, 0.604f, 0.671f)));

        plan.Props.Add(new PropPlacement(
            "Rock_ShoulderWest_00", "SM_Rock9",
            new Vector3(-9.89f, 0f, -12.06f), 177.552f, new Vector3(0.726f, 0.654f, 0.726f)));
        plan.Props.Add(new PropPlacement(
            "Rock_ShoulderWest_01", "SM_Rock9",
            new Vector3(-9.28f, 0f, -17.08f), 59.594f, new Vector3(0.759f, 0.683f, 0.759f)));
        plan.Props.Add(new PropPlacement(
            "Rock_ShoulderWest_02", "SM_Rock9",
            new Vector3(-12.51f, 0f, -14.52f), 6.446f, new Vector3(0.707f, 0.637f, 0.707f)));

        // ①-b 협곡 양옆 — <b>뚫린 방어선.</b>
        //
        //      <b>여기는 바위와 밧줄 난간뿐이었다.</b> 난간 40개와 바위 27개가 전부라, 길
        //      바깥이 "낭떠러지"로도 "무엇"으로도 안 읽히고 그냥 <b>휑한 맨땅</b>이었다.
        //      낭떠러지 설정을 유지하려면 지면이 실제로 꺼져야 하는데 이 맵은 평면이 전제라
        //      (<c>BattleStageLayouts.Validate</c> 규칙 ⑧) 그 길이 막혀 있다.
        //
        //      그래서 <b>뜻을 바꾼다</b> — 낭떠러지가 아니라 <b>적이 밀고 들어오며 부순 성
        //      바깥 방어선</b>이다. 방책(<c>SM_DefenseFenceTallMossS</c>)이 길과 나란히 줄을
        //      이루다 <b>가운데가 끊기고</b>, 그 틈을 누운 조각과 들보가 메운다. 성벽 버팀
        //      기둥(<c>SM_CastleWallSupport</c>)은 <b>벽이 있었다가 없어진 자리</b>를 말하고,
        //      기울어진 기중기 기둥은 그 벽을 부순 것이 무엇이었는지를 말한다.
        //      막는 일은 여전히 난간이 한다 — 프롭에는 콜라이더가 없다.
        //
        //      <b>좌우가 대칭이 아닌 것은 카메라 때문이다.</b> 서쪽은 카메라 반대편이라
        //      (북서로 걸어 나가도 갈 수 있는 자리가 안 나온다) 높이가 자유롭고, 동쪽은
        //      다리 위 플레이어(x ≤ 4.0)의 남동쪽이라 <c>1.333 × (x − 4)</c> 를 넘으면 덮는다.
        //      그래서 <b>큰 것은 전부 서쪽</b>이고 동쪽은 x 가 클수록만 높아진다.
        //
        //      동쪽에는 조건이 하나 더 있다 — <b>z −10 위로는 마당이 x=10 까지 돌아 나온다</b>
        //      (<c>Cover_YardMouthEast_0</c> 안쪽이 x=10). 그래서 그 띠에서는 상한이 2.7m 로
        //      주저앉는다. 방책(3.47m)을 z ≤ −14 에만 두는 이유다.

        // 방책 줄 — 서쪽. z −13~−10.5 가 <b>부서져 끊긴 구간</b>이다.
        plan.Props.Add(new PropPlacement("Ravine_PalisadeWest_0", "SM_DefenseFenceTallMossS",
            new Vector3(-6.5f, 0f, -19.6f)));
        plan.Props.Add(new PropPlacement("Ravine_PalisadeWest_1", "SM_DefenseFenceTallMossS",
            new Vector3(-6.5f, 0f, -16.9f)));
        // y=0.38 은 <b>기울인 만큼 되돌리는 값</b>이다. 18° 로 눕히면 방책 반폭(0.715m)이
        // 그만큼 땅에 잠기는데, 예전에는 그 보정이 없어 밑동이 −0.38m 에 있었다(실측).
        // 통나무 밑동이 흙에 묻힌 것으로 보여 눈에 안 띄었지만, 같은 결함을 잔해 표에서
        // 고치면서(<see cref="RubbleProps"/> 의 Tilt·Lift) 여기도 함께 맞췄다.
        plan.Props.Add(new PropPlacement("Ravine_PalisadeWest_2", "SM_DefenseFenceTallMossS",
            new Vector3(-6.7f, 0.38f, -14.2f), new Vector3(0f, 0f, 18f), Vector3.one));
        plan.Props.Add(new PropPlacement("Ravine_PalisadeWest_3", "SM_DefenseFenceTallMossS",
            new Vector3(-6.5f, 0f, -9.6f)));

        // 벽이 있었다가 없어진 자리 — 버팀 기둥만 남았다. 4종을 섞어 복제 티를 지운다.
        plan.Props.Add(new PropPlacement("Ravine_SupportWest_0", "SM_CastleWallSupport",
            new Vector3(-11.8f, 0f, -18.4f), 15f));
        plan.Props.Add(new PropPlacement("Ravine_SupportWest_1", "SM_CastleWallSupport3",
            new Vector3(-13.2f, 0f, -14.6f), -40f));
        plan.Props.Add(new PropPlacement("Ravine_SupportWest_2", "SM_CastleWallSupport2",
            new Vector3(-11.4f, 0f, -11.2f), 65f));

        // 초점 — 기울어진 기중기 기둥(7.42m). 서쪽 끝이라 아무것도 안 가리면서
        // 다리를 건너는 내내 화면 왼쪽에 서 있다.
        //
        // <b>y 를 3.92 로 띄우는 이유</b>: 이 프리팹만 pivot 이 <b>기둥 한가운데</b>다
        // (담·벽류는 밑동). y=0 에 기울여 놓았더니 3.92m 가 땅에 묻혀 꼭대기가 3.28m 밖에
        // 안 나왔다(실측). 기울기를 바꾸면 이 값도 같이 바뀐다 — 밑동 y 가 0 인지 확인할 것.
        plan.Props.Add(new PropPlacement("Ravine_CraneWest", "SM_CraneColumn",
            new Vector3(-15.4f, 3.92f, -16.4f), new Vector3(16f, 40f, 0f), Vector3.one));

        // 끊긴 구간을 메우는 잔해 — 전부 바닥에 눕는다(0.1~0.3m).
        plan.Props.Add(new PropPlacement("Ravine_BarsWest", "SM_WoodenBars",
            new Vector3(-7.4f, 0f, -12.4f), 20f));
        plan.Props.Add(new PropPlacement("Ravine_AngleWest", "SM_WoodenAngle_B",
            new Vector3(-5.9f, 0f, -11f), 70f));
        plan.Props.Add(new PropPlacement("Ravine_BeamWest", "SM_WoodenBar",
            new Vector3(-8.8f, 0f, -13.6f), 105f));
        plan.Props.Add(new PropPlacement("Ravine_PlankWest_0", "SM_WoodFromWall",
            new Vector3(-9.4f, 0f, -16.4f), 35f));
        plan.Props.Add(new PropPlacement("Ravine_PlankWest_1", "SM_WoodFromWall",
            new Vector3(-10.6f, 0f, -12.9f), 110f));
        plan.Props.Add(new PropPlacement("Ravine_SlabWest", "SM_Floor",
            new Vector3(-8.6f, 0f, -19.4f), 25f));

        // 동쪽 — 같은 이야기를 <b>낮게</b> 한다. 방책은 z ≤ −14, 버팀 기둥은 x ≥ 8.5.
        plan.Props.Add(new PropPlacement("Ravine_PalisadeEast_0", "SM_DefenseFenceTallMossS",
            new Vector3(7.5f, 0f, -19.5f)));
        plan.Props.Add(new PropPlacement("Ravine_PalisadeEast_1", "SM_DefenseFenceTallMossS",
            new Vector3(7.5f, 0f, -16.8f), new Vector3(0f, 0f, -14f), Vector3.one));
        plan.Props.Add(new PropPlacement("Ravine_PalisadeEast_2", "SM_DefenseFenceTallMossS",
            new Vector3(7.6f, 0f, -14.1f)));
        plan.Props.Add(new PropPlacement("Ravine_SupportEast", "SM_CastleWallSupport4",
            new Vector3(9.8f, 0f, -17f), -25f));

        // 뜯긴 문짝 — "여기 문이 있었다"를 한 조각으로 말한다. 2.12m 라 x ≥ 6.6 이어야 한다.
        // 기울인 만큼 아래 모서리가 땅에 묻히므로 0.42 를 올려 그 모서리를 지면에 얹는다.
        plan.Props.Add(new PropPlacement("Ravine_DoorEast", "SM_DoorsA",
            new Vector3(6.6f, 0.42f, -12.4f), new Vector3(0f, 200f, 20f), Vector3.one));
        plan.Props.Add(new PropPlacement("Ravine_WagonEast", "SM_haywagon",
            new Vector3(6.5f, 0f, -20f), new Vector3(0f, 115f, 15f), Vector3.one));

        plan.Props.Add(new PropPlacement("Ravine_BarsEast", "SM_WoodenBars",
            new Vector3(5.8f, 0f, -11f), 25f));
        plan.Props.Add(new PropPlacement("Ravine_BeamEast", "SM_WoodenBar",
            new Vector3(6.8f, 0f, -9.2f), 80f));
        plan.Props.Add(new PropPlacement("Ravine_AngleEast", "SM_WoodenAngle_B",
            new Vector3(8.4f, 0f, -12.6f), 40f));
        plan.Props.Add(new PropPlacement("Ravine_PlankEast_0", "SM_WoodFromWall",
            new Vector3(5.6f, 0f, -16f), 60f));
        plan.Props.Add(new PropPlacement("Ravine_PlankEast_1", "SM_WoodFromWall",
            new Vector3(8f, 0f, -8.4f), 15f));
        plan.Props.Add(new PropPlacement("Ravine_SlabEast", "SM_Floor",
            new Vector3(7.2f, 0f, -20.6f), 30f));

        // ①-c 마당·길 좌우 — <b>협곡의 방어선이 성문까지 이어진다.</b>
        //
        //      협곡에서 시작한 "적이 밀고 들어오며 부순 방어선"이 다리에서 끊기면, 그 사건은
        //      <b>협곡에서만 있었던 일</b>이 된다. 그래서 같은 어휘를 <b>같은 모양으로</b>
        //      북쪽 24m 에 이어 놓는다 — 방책이 줄을 이루다 끊기고, 성벽 버팀 기둥이
        //      벽이 없어진 자리를 말하고, 기중기 기둥이 그 벽을 부순 것을 말한다.
        //
        //      바닥의 잔해는 <c>Cover_YardMouth*</c>·<c>Cover_Breach*</c> 를
        //      <see cref="AddRubble"/> 이 채운다. 여기서 세우는 것은 그 띠 <b>뒤에 서는 높은 것</b>
        //      뿐이다 — 1.2m 짜리 잔해만 깔면 위가 비어 <b>바닥에 흩어진 쓰레기</b>가 되고
        //      "무너진 <i>구조물</i>"이 되지 않는다.
        //
        //      ---- 좌우가 대칭이 아닌 것은 카메라 때문이다(협곡과 같은 이유) ----
        //
        //      서쪽은 카메라 반대편이라 <b>높이 제한이 없다</b> — 북서로 걸어 나가면 잔해 띠
        //      안쪽이라 설 수 있는 자리가 안 나온다. 동쪽은 길 위 플레이어의 남동쪽이므로
        //      <c>1.333 × (x − 길의 동쪽 끝)</c> 을 넘으면 덮는다. 길의 동쪽 끝은 구간마다
        //      다르다 — 좁은 칸 2.5 · 트인 자리 4.5 · 마당 어귀 5.5~10.
        //
        //        방책 3.47m → 좁은 칸 x ≥ 5.1 · 트인 자리 x ≥ 7.1
        //        버팀 기둥 4.94m → 좁은 칸 x ≥ 6.2 · 트인 자리 x ≥ 8.2
        //
        //      그래서 <b>큰 것은 전부 서쪽</b>이고 동쪽은 x 가 클수록만 높아진다.

        // 서쪽 — 방책 줄이 z 1.5~13.6 에 이어지다 <b>트인 자리(z 3.75~6.75)에서 끊긴다.</b>
        // 매복 넷이 숨는 자리가 곧 <b>방어선이 뚫린 구멍</b>이 되는 것이 이 배치의 요점이다.
        plan.Props.Add(new PropPlacement("Breach_PalisadeWest_0", "SM_DefenseFenceTallMossS",
            new Vector3(-7.2f, 0f, 1.5f)));
        plan.Props.Add(new PropPlacement("Breach_PalisadeWest_1", "SM_DefenseFenceTallMossS",
            new Vector3(-7.4f, 0.32f, 8.4f), new Vector3(0f, 0f, 14f), Vector3.one));
        plan.Props.Add(new PropPlacement("Breach_PalisadeWest_2", "SM_DefenseFenceTallMossS",
            new Vector3(-7.2f, 0f, 11.2f)));
        plan.Props.Add(new PropPlacement("Breach_PalisadeWest_3", "SM_DefenseFenceTallMossS",
            new Vector3(-7.5f, 0f, 14.0f), new Vector3(0f, 0f, -9f), Vector3.one));

        // 벽이 있었다가 없어진 자리 — 4종을 섞어 복제 티를 지운다(협곡과 같은 식).
        plan.Props.Add(new PropPlacement("Breach_SupportWest_0", "SM_CastleWallSupport",
            new Vector3(-10.2f, 0f, 2.6f), 20f));
        plan.Props.Add(new PropPlacement("Breach_SupportWest_1", "SM_CastleWallSupport3",
            new Vector3(-11.6f, 0f, 9.2f), -35f));
        plan.Props.Add(new PropPlacement("Breach_SupportWest_2", "SM_CastleWallSupport2",
            new Vector3(-9.4f, 0f, 14.6f), 62f));

        // 초점 — 기중기 기둥(7.42m). <b>y 를 3.92 로 띄우는 이유</b>는 협곡의
        // <c>Ravine_CraneWest</c> 와 같다: 이 프리팹만 pivot 이 기둥 한가운데라
        // (bounds min y = −4.04) y=0 에 기울여 놓으면 절반이 땅에 묻힌다.
        plan.Props.Add(new PropPlacement("Breach_CraneWest", "SM_CraneColumn",
            new Vector3(-13.6f, 3.92f, 6.4f), new Vector3(14f, 25f, 0f), Vector3.one));

        // 뜯긴 문틀 — "여기 문이 있었다". 2.52m 라 서쪽에서는 제한이 없다.
        // 문틀은 2.16m 폭이라 16° 기울이면 아래 모서리가 0.30m 잠긴다 — 그만큼 올린다.
        plan.Props.Add(new PropPlacement("Breach_FrameWest", "SM_DoorsFrame",
            new Vector3(-9.8f, 0.38f, 5.4f), new Vector3(0f, 105f, 16f), Vector3.one));

        // 마당 어귀(서) — 다리에서 나오자마자 좌우에서 다시 시작된다.
        plan.Props.Add(new PropPlacement("Breach_SupportYardWest", "SM_CastleWallSupport4",
            new Vector3(-13.4f, 0f, -4.6f), -28f));
        plan.Props.Add(new PropPlacement("Breach_PalisadeYardWest", "SM_DefenseFenceTallMossS",
            new Vector3(-11.2f, 0f, -5.9f), new Vector3(0f, 8f, 11f), Vector3.one));
        plan.Props.Add(new PropPlacement("Breach_WagonYardWest", "SM_haywagon",
            new Vector3(-14.8f, 0f, -1.2f), new Vector3(0f, 200f, 18f), Vector3.one));

        // 동쪽 — 같은 이야기를 <b>낮게</b>. 위 계산이 자리를 정했다.
        plan.Props.Add(new PropPlacement("Breach_PalisadeEast_0", "SM_DefenseFenceTallMossS",
            new Vector3(5.8f, 0f, 2.2f)));            // 좁은 칸 · 한도 4.40m
        plan.Props.Add(new PropPlacement("Breach_PalisadeEast_1", "SM_DefenseFenceTallMossS",
            new Vector3(7.5f, 0f, 5.4f), new Vector3(0f, 0f, -12f), Vector3.one));   // 트임 · 한도 4.00m
        plan.Props.Add(new PropPlacement("Breach_PalisadeEast_2", "SM_DefenseFenceTallMossS",
            new Vector3(6.2f, 0f, 13.9f)));           // 좁은 칸 · 한도 4.93m
        plan.Props.Add(new PropPlacement("Breach_SupportEast", "SM_CastleWallSupport4",
            new Vector3(8.8f, 0f, 11.3f), -22f));     // 트임 · 한도 5.73m > 4.94m
        plan.Props.Add(new PropPlacement("Breach_DoorEast", "SM_DoorsB",
            new Vector3(5.4f, 0.42f, 8.6f), new Vector3(0f, 195f, 22f), Vector3.one));

        // 마당 어귀(동) — 어귀는 x 5.5~10 까지 열려 있어 한도가 낮다. 방책은 가장 좁아지는
        // 셋째 칸(x ≤ 5.5)에만, 수레는 첫째 칸 깊숙이(x=12) 둔다.
        plan.Props.Add(new PropPlacement("Breach_PalisadeYardEast", "SM_DefenseFenceTallMossS",
            new Vector3(8.4f, 0f, -1.0f), new Vector3(0f, 0f, 10f), Vector3.one));   // 한도 3.87m
        plan.Props.Add(new PropPlacement("Breach_WagonYardEast", "SM_haywagon",
            new Vector3(12.2f, 0f, -5.6f), new Vector3(0f, 130f, 16f), Vector3.one));  // 한도 2.93m

        // ② 배경 실루엣 — 전부 북쪽·서쪽 끝. 카메라 반대편이라 높이 제한이 없다.
        //
        //    <b>뿌리가 Terrain 안에 있어야 한다.</b> 처음에 감시탑을 x −24 에 세웠다가 지면이
        //    끝나는 −22 를 넘어 <b>공중에 떠 보였다</b>(실측). 캐노피나 지붕이 경계를 넘는 것은
        //    괜찮지만 밑동은 반드시 안쪽이다.
        plan.Props.Add(new PropPlacement(
            "Tower_Keep", "SM_CastleSqareTower", new Vector3(-17f, 0f, 36f), 20f));
        plan.Props.Add(new PropPlacement(
            "Tower_NorthEast", "SM_TowerAHigh2", new Vector3(15f, 0f, 36.5f), -15f));
        // x=−20 이었는데 물렸다 — 서쪽 성문 앞 성벽(Wall_09)의 몸통이 x −15~−19.18 이라
        // 밑동 반지름 1.4m 짜리 탑이 0.58m 파묻혀 있었다(실측).
        plan.Props.Add(new PropPlacement(
            "Tower_Watch", "SM_WatchC", new Vector3(-20.8f, 0f, 24f), 30f));

        // ②-b 숲 어귀 감시탑 <b>한 쌍</b> — 목책을 뺀 뒤 "우리 진영"을 말하는 몫이 여기로
        //     왔다(목책을 뺀 이유는 BattleStageLayouts 의 Wall_15 주석에 있다). 원본 씬도
        //     성 밖에 SM_WatchC 6기를 세웠고, 그 중 몇은 담 없이 암반 위에 그냥 서 있다.
        //
        //     <b>야영지(−22, −27)에 한 기 서 있던 것을 숲 어귀로 옮기고 짝을 채웠다</b>
        //     (씬에서 손으로 잡아 Diff → 백포트). 마당이 끝나고 숲이 시작되는 z≈−3.4 의
        //     좌우에 서서 <b>문설주</b> 노릇을 한다 — 숲길로 들어가는 자리가 지형만이 아니라
        //     구조물로도 표시된다. 이름을 Camp_* 에서 Yard_* 로 바꾼 것은 더 이상 야영지에
        //     서 있지 않기 때문이다(참조하는 코드는 없다).
        //
        //     10.95m 로 높지만 <b>둘 다 안전하다.</b> 서쪽은 카메라 반대편이라 애초에 못
        //     가리고, 동쪽(10.53, −3.3)은 길 축에서 11.5m 라 북서로 그만큼 떨어져야 시선에
        //     드는데 그 자리는 마당(z ≤ 0.75)이 아니라 숲 담 안이다.
        plan.Props.Add(new PropPlacement(
            "Yard_WatchTowerWest", "SM_WatchC", new Vector3(-11.29f, 0f, -3.4f), 340f));
        plan.Props.Add(new PropPlacement(
            "Yard_WatchTowerEast", "SM_WatchC", new Vector3(10.53f, 0f, -3.3f), 295f));

        // ③ 성문 — 포탈이 선 자리에 씌운다. 9.2m 라 통과용으로 쓰면 9.8m 이내를 가리지만,
        //    여기는 맵의 북쪽 끝이고 플레이어가 그 앞에서 다음 구역으로 넘어가므로
        //    <b>가릴 시간이 없다.</b> 문을 지나 들어간다는 그림이 그대로 전환 연출이 된다.
        plan.Props.Add(new PropPlacement(
            "Gate_Main", "SM_Gate", new Vector3(-6f, 0f, 30f), 90f));

        // ③-b <b>성문 위 발코니는 두지 않는다.</b> 원본 씬이 문마다 얹는
        //     <c>SM_CastleGateBalconyC</c> 를 가져와 봤는데 <b>화면에 나오지 않았다</b>(실측).
        //     이 프리팹은 벽 면에 붙는 것이라 성벽 안쪽 면(z=33)에 세워야 하는데, 성문이
        //     9.21m 로 성벽 crest(5.85m)보다 높고 z 27.3~32.7 을 통째로 채우므로 그 뒤에
        //     들어가는 것은 남쪽에서 전부 가려진다. 성문 남쪽 면에 붙이면 보이지만 몸통이
        //     z=24.8 까지 나와 <b>포탈 앞 플레이어를 덮는다.</b>
        //
        //     "여기가 입구"는 성문 자체의 실루엣(총안·코벨)과 아래 깃발이 이미 말한다.

        // ③-c 성문 깃발 — 원본 씬의 SM_Banner4 22장이 하던 일이다.
        //
        //     ---- <b>걸린 것은 걷어내고 떨어진 한 장만 남긴다</b> ----
        //
        //     이 성은 <b>이미 넘어갔다.</b> 그런데 문 위에 깃발이 걸려 있으면 그 색이 <b>아직
        //     지키고 있는 쪽</b>의 색으로 읽힌다 — 문 앞에 널린 잔해와 정면으로 어긋난다.
        //     예전에는 동쪽 한 장을 roll −16° 로 비뚜로 남겨 "한쪽 고정이 뜯겨 곧 떨어진다"로
        //     읽히게 했는데, 그래도 <b>걸려 있는 것</b>이라 씬에서 걷어냈다(백포트).
        //
        //     남은 한 장은 <b>바닥에 눕는다.</b> pitch −90° 면 천이 지면에 깔리고 두께 0.13m 만
        //     남으므로 y=0.07 이 밑면을 지면에 얹는다. <b>pivot 이 천 아래끝보다 1.3m 위</b>라
        //     (실측 bounds min y = −1.30) 눕히면 그 1.3m 가 북쪽으로 뻗으므로 자리를 벽에서
        //     남으로 물려 잡았다.
        plan.Props.Add(new PropPlacement(
            "Gate_BannerFallen", "SM_Banner4", new Vector3(-12.4f, 0.07f, 30.2f),
            new Vector3(-90f, 24f, 0f), Vector3.one));

        // ④ <b>마당 담의 소품은 전부 걷어냈다</b>(통·상자 다섯). 그 소품들은 낮은 석담
        //    옆에 놓여 "여기가 마당이다"를 말하던 것인데, 담이 숲으로 바뀐 지금은 <b>숲
        //    한복판에 놓인 짐</b>이 된다. 자리도 셋은 새 숲 담 안이었다
        //    (Yard_NorthBarrel 은 동쪽 매복 자리에서 0.65m 였다).

        // ⑥ 야영지 — 성을 치러 온 쪽의 진영이다. 짐수레 · 장작 · 천막으로 "여기서 자고
        //    있었다"를 말한다. 천막(3.6m)은 구역 중심의 <b>남서</b>에 둔다 — 카메라 반대편이라
        //    아무리 높아도 가리지 않는 유일한 방향이다.
        // 수레·장작은 엄폐물 <b>위</b>에 둔다 — 뭉툭한 엄폐물은 석벽이 아니라 짐더미로
        // 덮이므로(AddCoverPile), 그 더미 한가운데 서서 "여기가 야영지"를 말하는 쪽이 맞다.
        // <b>야영지가 깔때기가 되면서 여덟 자리를 전부 다시 잡았다</b>
        //    (<c>BattleStageLayouts.CampBay</c>). 옛 자리는 열린 폭이 30m 이던 때 것이라
        //    수레(−12)·수레통(−13.8)·각재(8,−24)·장작(8.2,−21.8) 넷이 <b>새 덤불 안</b>이었다.
        //    엄폐물 <b>위</b>에 둔다는 원칙은 그대로다 — 다만 그 엄폐물이 옮겨 갔다.
        plan.Props.Add(new PropPlacement("Camp_Wagon", "SM_haywagon",
            new Vector3(-7f, 0f, -34.2f), 90f));
        plan.Props.Add(new PropPlacement("Camp_WagonBarrel", "SM_BarrelClosed",
            new Vector3(-6.6f, 0f, -31.4f)));

        // 각재·장작은 <b>깔때기의 허리</b>(셋째 칸 동쪽 담 선)다 — 지나가면서 옆을 스치는
        // 자리라, 여기 물건이 서 있으면 죄어드는 것이 한 번 더 눈에 띈다.
        plan.Props.Add(new PropPlacement("Camp_Timbers", "SM_TimbersS",
            new Vector3(4.8f, 0f, -28.2f)));
        plan.Props.Add(new PropPlacement("Camp_Wood", "SM_PileOfWoodS1",
            new Vector3(4.6f, 0f, -26.2f), 25f));

        // 천막·자루·궤짝·통은 <b>첫 칸</b>(시작점 뒤, 폭 18m)에 남는다 — 시작 화면의 아래쪽
        // 절반이라 길을 막지 않고, 바닥 클러터(<c>CampFloor_*</c>)와 1.2m 이상 띄웠다.
        plan.Props.Add(new PropPlacement("Camp_Shelter", "SM_Shelter",
            new Vector3(-0.81f, 0f, -34.38f), 75f));
        plan.Props.Add(new PropPlacement("Camp_Bags", "SM_LinenBags",
            new Vector3(0.4f, 0f, -33.4f), -30f));
        plan.Props.Add(new PropPlacement("Camp_Crate", "SM_crate",
            new Vector3(3.4f, 0f, -34.9f), 10f));
        plan.Props.Add(new PropPlacement("Camp_Barrel", "SM_BarrelClosed",
            new Vector3(4.6f, 0f, -34.2f)));

        // ⑥-b <b>구석의 큰 소품 셋(천막·수레·각재)은 걷어냈다.</b>
        //
        //     그 셋은 <c>Cover_CampBay*</c> 짐더미 <b>한가운데</b>에 서서 "여기가 진영"을
        //     말하던 것인데, 그 세 자리가 덤불이 된 지금은 <b>수풀 속에 천막이 쳐져 있고
        //     덤불 위에 짐수레가 올라앉은</b> 꼴이 된다. 마당의 담이 숲으로 바뀌면서 그 옆
        //     소품들(통·상자 다섯)을 걷어낸 것과 <b>같은 판단</b>이다(아래 ④ 주석) —
        //     덮는 물건이 바뀌면 그 위에 얹던 것도 뜻을 잃는다.
        //
        //     진영이라는 말은 위 ⑥ 이 통째로 맡는다: 짐수레와 장작은
        //     <c>Cover_CampWagon</c>·<c>Cover_CampWood</c> 위에 그대로 서 있고, 천막·자루·
        //     궤짝·통은 시작점 남쪽 열린 바닥에 있다. 구석에는 대신 <b>나무가 선다</b>(⑨-d).

        // ⑥-c 야영지 <b>바닥</b> — 숲 바닥이 야영지 안까지 들어온다.
        //
        //     구석 셋이 덤불이 되고(<c>Cover_CampBay*</c>) 둘레에 배경 숲이 섰지만
        //     (<c>CampBackdrop*</c>), 그 둘 사이의 <b>열린 바닥</b>은 여전히 맨 BrownMud 다.
        //     시작점(6, −32)이 바로 거기라 <b>플레이어 발밑</b>이 가장 오래 화면에 남는데,
        //     숲이 둘러싸기만 하고 발밑이 흙바닥이면 "숲에서 나왔다"가 아니라 "숲 앞의
        //     공터"가 된다.
        //
        //     <b>흩뿌리지 않고 가장자리에 붙인다.</b> 시작점에서 다리 목(x −4.5~4.5, z −21)
        //     으로 가는 길은 가운데를 지나므로, 클러터는 그 길의 <b>남쪽과 좌우</b>에만 둔다 —
        //     첫 30초가 조작 연습이라 발에 걸리는 것이 보이면 답답해진다(콜라이더는 없지만
        //     <b>보이는 것만으로도</b> 사람은 피해 다닌다).
        //
        //     <b>어휘는 실측이 골랐다.</b> 처음에 잡은 <c>SM_StoneSmall1</c> 은 0.11m 라
        //     화면에서 보이지 않았고, <c>SM_Rock7</c> 은 이름과 달리 <b>6.47m 짜리 바위</b>라
        //     클러터가 아니라 지형이다. 그래서 이끼 낀 돌은 <c>SM_Rock9</c> 를 0.2~0.3 배로
        //     줄여 쓴다 — 둘레 능선과 같은 메시라 재질이 어긋나지 않는다.
        //     전부 1.2m 이하다(잡초 0.45×2.2 = 0.99 · 풀 0.38×2.6 = 0.99 · 돌 3.55×0.28 = 0.99).
        plan.Props.Add(new PropPlacement("CampFloor_BranchesEast", "SM_BranchesBig1",
            new Vector3(9.2f, 0f, -34.6f), 25f));
        plan.Props.Add(new PropPlacement("CampFloor_BranchesWest", "SM_BranchesBig1",
            new Vector3(-3.4f, 0f, -34.8f), 130f));
        plan.Props.Add(new PropPlacement("CampFloor_TwigsEast", "SM_BranchesSmall2",
            new Vector3(7.6f, 0f, -33.4f), 300f));
        plan.Props.Add(new PropPlacement("CampFloor_TwigsSouth", "SM_BranchesSmall1",
            new Vector3(4.8f, 0f, -35.2f), 60f));
        plan.Props.Add(new PropPlacement("CampFloor_TwigsWest", "SM_BranchesSmall4",
            new Vector3(-1.2f, 0f, -33.6f), 200f));
        plan.Props.Add(new PropPlacement("CampFloor_BrushEast", "SM_Weed",
            new Vector3(8.8f, 0f, -31.4f), 15f, Vector3.one * 2.2f));
        plan.Props.Add(new PropPlacement("CampFloor_BrushWest", "SM_Weed",
            new Vector3(-4.8f, 0f, -31.8f), 240f, Vector3.one * 1.9f));
        plan.Props.Add(new PropPlacement("CampFloor_GrassSouth", "SM_Grass22",
            new Vector3(2.2f, 0f, -34.4f), 100f, Vector3.one * 2.6f));
        plan.Props.Add(new PropPlacement("CampFloor_GrassEast", "SM_Grass22",
            new Vector3(9.6f, 0f, -32.2f), 320f, Vector3.one * 2.3f));
        plan.Props.Add(new PropPlacement("CampFloor_StoneSouth", "SM_Rock9",
            new Vector3(0.6f, 0f, -34.6f), 40f, Vector3.one * 0.28f));
        plan.Props.Add(new PropPlacement("CampFloor_StoneWest", "SM_Rock9",
            new Vector3(-6.2f, 0f, -30.4f), 200f, Vector3.one * 0.22f));
        plan.Props.Add(new PropPlacement("CampFloor_Deadfall", "SM_PileOfWoodS1",
            new Vector3(-1.8f, 0f, -30.2f), 75f));

        // ⑦ 성문 앞 좌우의 물자 띠는 <c>AddCoverPile</c> 이 채운다 —
        //    <c>Cover_GateStore*</c> 여덟 칸이 전부 뭉툭해서 덩어리로 판정된다.
        //    옛 <c>Cover_GateCrates</c>(3×3) 하나가 하던 일을 그 띠가 이어받았다.
        //
        // ⑦-b <b>띠 뒤에 갇힌 동쪽 마당(x 5.4~13 · 101m²)을 채운다.</b> 여기는 이제 갈 수 없는
        //      땅이라 길잡이가 아니라 <b>넘겨다보이는 풍경</b>이고, 스테이지 2 가 마당 안
        //      프롭에 쓰는 원칙이 그대로 적용된다. 성문에 붙은 수비대의 살림 — 천막 · 짐수레 ·
        //      석주 · 장작 · 자루 — 이라 성문 앞에 있을 이유가 스스로 설명된다.
        //
        //      <b>높이 상한은 x 하나가 정한다.</b> 플레이어가 설 수 있는 가장 동쪽이 x=2.5
        //      (띠 안쪽 면 x=3 에서 캡슐 반지름만큼)이므로, 남동 대각선 위의 물건은
        //      <c>1.333 × (x − 2.5)</c> 를 넘으면 안 된다. 가장 큰 석주(3.87m)가 x=10.8 에
        //      있어 한도 11.06m 의 3분의 1이다 — 이 마당에서는 <see cref="ApronProps"/> 의
        //      무엇을 놓아도 걸리지 않는다.
        //
        //      ---- <b>서 있던 것을 뒤엎었다</b> ----
        //
        //      천막과 짐수레는 자리를 그대로 두고 <b>기울기만 줬다.</b> 자리를 옮길 이유가
        //      없다 — 여기는 갈 수 없는 마당이고 프롭에는 콜라이더가 없으므로, 무너진 자리와
        //      서 있던 자리가 같은 것이 오히려 맞다(무너진 것은 그 자리에 있던 것이다).
        //
        //      <b>기울인 만큼 y 를 올린다.</b> pivot 이 밑동이라 Z 축으로 θ 만큼 눕히면
        //      한쪽 아래 모서리가 <c>반폭 × sin θ</c> 만큼 땅에 묻힌다 — 천막(반폭 1.48m)을
        //      42° 눕히면 0.99m, 짐수레(반폭 0.97m)를 75° 눕히면 0.94m 다.
        //      <c>Ravine_DoorEast</c> 가 0.42 를 올린 것과 같은 계산이다.
        //      천막과 짐수레는 <b>서쪽으로 물렸다</b> — 옛 자리(9.6, 22)·(8, 26)이 쓰러진
        //      석상(⑦-e)의 몸통 안이다. 한도는 각각 5.2m·5.5m 라 무너진 높이(3m·1.9m)에
        //      여유가 있다.
        plan.Props.Add(new PropPlacement("GateYard_Shelter", "SM_Shelter",
            new Vector3(6.4f, 0.99f, 21.5f), new Vector3(0f, 205f, 42f), Vector3.one));
        plan.Props.Add(new PropPlacement("GateYard_Wagon", "SM_haywagon",
            new Vector3(6.6f, 0.94f, 26.5f), new Vector3(0f, 90f, 75f), Vector3.one));
        // 석주는 x 12.4 로 물렸다 — 옛 자리(10.8, 29.8)가 쓰러진 석상(⑦-e)의 몸통 안이다.
        // 한도는 <c>1.333 × (12.4 − 2.5) = 13.2m</c> 라 3.87m 짜리가 걸릴 일이 없다.
        plan.Props.Add(new PropPlacement("GateYard_Columns", "SM_StoneBridgeColumns",
            new Vector3(12.4f, 0f, 29f)));
        plan.Props.Add(new PropPlacement("GateYard_Timbers", "SM_TimbersS",
            new Vector3(11.8f, 0.1f, 23.4f), new Vector3(7f, 110f, 14f), Vector3.one));
        plan.Props.Add(new PropPlacement("GateYard_Wood", "SM_PileOfWoodS1",
            new Vector3(6.9f, 0f, 22.8f), 30f));
        plan.Props.Add(new PropPlacement("GateYard_Bags", "SM_LinenBags",
            new Vector3(11.6f, 0f, 26.6f), 15f));
        plan.Props.Add(new PropPlacement("GateYard_Crate", "SM_crate",
            new Vector3(6.8f, 0f, 30.2f), -20f));
        plan.Props.Add(new PropPlacement("GateYard_Barrel", "SM_BarrelClosed",
            new Vector3(12.2f, 0f, 32f)));
        plan.Props.Add(new PropPlacement("GateYard_Boxes", "SM_BoxesWithFabricS1",
            new Vector3(9.2f, 0f, 32.2f), 55f));
        plan.Props.Add(new PropPlacement("GateYard_WoodenBox", "SM_WoodenBoxClosed",
            new Vector3(7.2f, 0f, 20.4f), -15f));

        // ⑦-c 서쪽은 띠(2.4m)와 그 뒤 1.9m 를 합쳐도 4.3m 뿐이라 마당이라 할 것이 없다 —
        //      <b>띠 자체가 채워지는 자리</b>다. 그래서 큰 소품을 짐더미 <b>위에</b> 얹는다
        //      (야영지와 같은 식). 길이 2m 짜리 각재·수레는 <b>긴 축을 z 로</b> 돌려야
        //      그 폭 안에 들어간다.
        //      서쪽 짐수레도 뒤엎는다 — 여기는 카메라 반대편이라 기울기가 커도 안전하다.
        plan.Props.Add(new PropPlacement("GateYardWest_Wagon", "SM_haywagon",
            new Vector3(-12.7f, 0.79f, 22.4f), new Vector3(0f, 12f, 55f), Vector3.one));
        plan.Props.Add(new PropPlacement("GateYardWest_Wood", "SM_PileOfWoodS1",
            new Vector3(-12.5f, 0f, 27f), 90f));
        plan.Props.Add(new PropPlacement("GateYardWest_Timbers", "SM_TimbersS",
            new Vector3(-12.8f, 0.12f, 30.6f), new Vector3(9f, 90f, 16f), Vector3.one));

        // ⑦-d 성문이 부서진 자리 — <b>맵의 마지막 화면</b>이다.
        //
        //      플레이어가 이 맵에서 마지막으로 오래 보는 것이 성문 앞이고, 다음 스테이지로
        //      넘어가기 직전에 서 있는 자리다. 그래서 "성이 넘어갔다"를 <b>가장 또박또박</b>
        //      말해야 하는 곳인데, 좌우 잔해 띠(<c>Cover_GateWreck*</c>)만으로는 바닥만 어지럽고
        //      <b>문 자체는 멀쩡했다.</b>
        //
        //      ---- 어디에 무엇을 놓을 수 있는가 ----
        //
        //      차선(x −10.2~2.5)은 플레이어가 걷는 자리라 <b>눕는 것만</b> 놓는다 —
        //      뜯긴 문짝(pitch −88° 로 눕히면 두께 0.20m) · 떨어진 바닥판(0.23m) ·
        //      부러진 들보(0.10m) · 돌무더기(≤1.07m). 전부 1.2m 아래라
        //      <c>1.28 × 거리</c> 규칙에서 남동 0.9m 밖이면 절대 못 가린다.
        //
        //      <b>서 있는 것은 서쪽 띠(x −13.1~−10.7)에만</b> 둔다. 거기는 카메라 반대편이라
        //      높이 제한이 없어 버팀 기둥(4.94m)·문틀(2.45m)·기중기 기둥(7.42m)이 그대로 선다.
        //      동쪽 띠(x 3~5.4)는 차선 동쪽 끝(2.5)에서 겨우 0.5~2.9m 라 한도가
        //      <c>1.333 × 2.9 = 3.87m</c> 이고, 거기에는 이미 잔해 띠가 차 있다.
        //
        //      자리는 <c>Zone3_GateField</c> 배치 지점 셋(−2.48/0.40/−1.04, z 19.8~22.5)과
        //      포탈(−5.94, 28.63)에서 <b>3m 이상</b> 띄웠다 — 프롭은 콜라이더가 없어 검증기가
        //      잡지 못하므로 손으로 검산한다(<see cref="BattleStageLayouts.Stage1EntrySpawns"/>
        //      의 remarks 와 같은 이유).

        // 뜯긴 문짝 둘 — pitch −88° 로 눕는다. "여기 문이 있었다"를 두 조각으로 말한다.
        plan.Props.Add(new PropPlacement("Gate_DoorFallen_0", "SM_DoorsA",
            new Vector3(-8.2f, 0.1f, 26.6f), new Vector3(-88f, 35f, 0f), Vector3.one));
        plan.Props.Add(new PropPlacement("Gate_DoorFallen_1", "SM_DoorsB",
            new Vector3(-3.4f, 0.1f, 25.8f), new Vector3(-84f, 110f, 5f), Vector3.one));

        // 성벽에서 쏟아진 것 — 바닥판과 돌무더기. 벽 아래에서 차선 쪽으로 흘러내린 선이다.
        // 바닥판은 <b>기울이지 않는다</b> — 1.97×1.90m 짜리를 몇 도만 기울여도 아래 모서리가
        // 0.5m 넘게 잠긴다(<see cref="RubbleProps"/> 주석의 계산). 프리팹 자체가 pivot 보다
        // 0.14m 아래로 나가므로 그만큼만 올린다.
        plan.Props.Add(new PropPlacement("Gate_SlabSpill_0", "SM_Floor",
            new Vector3(-8.6f, 0.14f, 31.8f), 25f));
        plan.Props.Add(new PropPlacement("Gate_SlabSpill_1", "SM_Floor",
            new Vector3(-2.2f, 0.14f, 31f), 70f));
        plan.Props.Add(new PropPlacement("Gate_RubbleSpill_0", "SM_Rock9",
            new Vector3(-9.8f, 0f, 24f), 40f, Vector3.one * 0.30f));   // 1.07m
        plan.Props.Add(new PropPlacement("Gate_RubbleSpill_1", "SM_Rock9",
            new Vector3(1.6f, 0f, 24.6f), 210f, Vector3.one * 0.24f));  // 0.85m
        plan.Props.Add(new PropPlacement("Gate_BeamFallen", "SM_WoodenBar",
            new Vector3(-5.6f, 0.05f, 22.4f), 65f, Vector3.one * 0.5f));
        plan.Props.Add(new PropPlacement("Gate_BarsFallen", "SM_WoodenBars",
            new Vector3(-2.8f, 0.05f, 29.4f), 40f));

        // 서쪽 띠 — 서 있는 것. 벽이 있었다가 없어진 자리와 그것을 부순 것.
        plan.Props.Add(new PropPlacement("Gate_SupportWest_0", "SM_CastleWallSupport",
            new Vector3(-12.2f, 0f, 30.5f), 15f));
        plan.Props.Add(new PropPlacement("Gate_SupportWest_1", "SM_CastleWallSupport3",
            new Vector3(-14.52f, 0f, 19.93f), 90f));
        plan.Props.Add(new PropPlacement("Gate_FrameBroken", "SM_GateFrame",
            new Vector3(-12.4f, 0.32f, 24.6f), new Vector3(0f, 75f, 22f), Vector3.one));
        // 기중기 기둥 — 협곡·길과 같은 이유로 y 를 3.92 올린다(pivot 이 기둥 한가운데).
        plan.Props.Add(new PropPlacement("Gate_CraneWest", "SM_CraneColumn",
            new Vector3(-13.2f, 3.92f, 27.4f), new Vector3(15f, 300f, 0f), Vector3.one));

        // 문턱 목책이 뚫린 흔적 — 쓰러진 방책 한 짝. 막는 일은 여전히 <c>Cover</c> 박스가
        // 하므로 게임플레이는 그대로다(협곡의 <c>Ravine_Palisade*</c> 와 같은 수법).
        // Z 로 86° 눕히면 반폭 0.715m 가 묻히므로 y 를 0.7 올린다.
        plan.Props.Add(new PropPlacement("Gate_ThresholdWreck", "SM_DefenseFenceTallMossS",
            new Vector3(-12f, 0.7f, 19.6f), new Vector3(0f, 15f, 86f), Vector3.one));

        // ⑦-e <b>쓰러진 석상</b> — 이 맵에서 "점령당했다"를 가장 크게 말하는 한 조각.
        //
        //      바닥의 잔해는 <b>싸움이 있었다</b>까지만 말한다. 성이 <b>넘어갔다</b>는 것은
        //      그 성이 세워 둔 것이 쓰러져 있을 때 읽힌다 — 그래서 7.75m 짜리 석상 하나를
        //      눕힌다. 잔해 백 개보다 이것 하나가 크다.
        //
        //      <b>자리는 갈 수 없는 동쪽 마당</b>(x 5.4~13)이다. 차선에 두면 7.75m 짜리가
        //      길을 가로막고, 무엇보다 <b>플레이어가 걸어서 통과</b>해 버린다(프롭에는
        //      콜라이더가 없다) — 큰 것일수록 통과가 눈에 띈다.
        //
        //      <b>회전과 y 는 한 쌍이다.</b> roll 88° 로 눕히면 pivot(밑동 가운데)에서
        //      반폭만큼이 땅에 묻히므로 그만큼 올린다. yaw 90° 는 몸통을 <b>+Z(북)로</b> 눕히기
        //      위한 값이다 — 서쪽으로 눕히면 머리 끝이 x≈4.8 까지 나와 차선 동쪽 끝(2.5)에서
        //      3.0m 한도에 걸리는데, 북으로 눕히면 몸통 전체가 x 9.9~13.0 에 남아 한도가 9.9m 다.
        //
        //      <b>y 는 계산이 아니라 실측이다.</b> bounds 반폭(2.79/2 = 1.40)으로 잡았더니
        //      밑면이 지면에서 <b>0.33m 떠 있었다</b> — 석상은 대좌가 몸통보다 넓어서 bounds
        //      가운데가 회전축이 아니기 때문이다. 세워 놓고 재서 1.07 로 내렸다(minY 0.00).
        //
        //      <b>x 는 화면이 정했다.</b> 처음에 11.5 로 뒀더니 문턱을 지난 자리(−1, 22)에서
        //      viewport x = 1.12 로 <b>화면 오른쪽 밖</b>이었다(투영 실측) — 카메라가 플레이어의
        //      동쪽 9m 에 있으므로, 동쪽 마당의 물건은 조금만 밖으로 나가도 프레임을 벗어난다.
        //      9.8 로 당기고 z 도 21 로 내렸다 — <b>화면 오른쪽은 북동</b>이므로 z 를 키우면
        //      x 를 당긴 만큼이 도로 밀려난다(24 로 뒀을 때 vp.x 가 1.05 로 그대로 밖이었다).
        //      한도는 <c>1.333 × (8.3 − 2.5) = 7.7m</c> 라 누운 높이 2.8m 의 두 배 이상이다.
        plan.Props.Add(new PropPlacement("GateYard_StatueFallen", "SM_Statue7",
            new Vector3(9.8f, 1.07f, 21f), new Vector3(0f, 90f, 88f), Vector3.one));

        // 차선에 흩어진 것 몇 개 더 — 전부 눕는 것이라 어디에 놓아도 안전하다.
        // 자리는 Zone3 배치 지점 셋과 포탈에서 3m 이상 띄웠다.
        plan.Props.Add(new PropPlacement("Gate_PlankSpill_0", "SM_WoodFromWall",
            new Vector3(-6.8f, 0.05f, 24.4f), 55f, Vector3.one * 1.4f));
        plan.Props.Add(new PropPlacement("Gate_PlankSpill_1", "SM_WoodFromWall",
            new Vector3(-4.2f, 0.05f, 31.6f), 130f, Vector3.one * 1.4f));
        plan.Props.Add(new PropPlacement("Gate_AngleSpill", "SM_WoodenAngle_B",
            new Vector3(-9.4f, 0.05f, 28.8f), 25f, Vector3.one * 0.7f));

        // ⑦-b 성문 문턱(z=17)의 좌우 목책은 AddInteriorBlockers 가 세운다. 문을 표시하는
        //      불은 <b>바닥 등불에서 벽 횃불로 갈아탔다</b>(씬에서 손으로 잡아 Diff → 백포트).
        //
        //      <b>문턱이 1.2m 울타리에서 4.73m 목책이 된 것이 이유다.</b> 등불
        //      (<c>SM_MedievalLanternBase</c>, 2.72m)은 그 앞에 서면 <b>목책 밑동에 파묻혀</b>
        //      문기둥 노릇을 못 한다 — 불이 벽보다 낮으면 벽을 밝히지 못하고 발치만 밝힌다.
        //      횃불을 목책 <b>끝면 y=2.55</b> 에 걸면 통나무 결이 위아래로 드러나면서
        //      <b>열린 7m 가 빛 두 점 사이</b>로 읽힌다.
        //
        //      x −5.53 · 3.55 는 문이 열린 구간(−4.5~2.5) 바로 <b>바깥</b>, 즉 목책이 시작되는
        //      자리다. 축(−1)에서 4.53m · 4.55m 라 좌우가 2cm 안에서 대칭이다. 회전은 둘 다
        //      270° 로 같다 — 브래킷이 정면에서 좌우 대칭이라 남동 카메라에서는 갈리지 않는다.
        plan.Props.Add(new PropPlacement("Threshold_TorchWest", "SM_CastleTorch1",
            new Vector3(-5.53f, 2.55f, 16.83f), 270f));
        plan.Props.Add(new PropPlacement("Threshold_TorchEast", "SM_CastleTorch1",
            new Vector3(3.55f, 2.55f, 16.83f), 270f));

        // ⑧ 등불 — <b>동선의 마디</b>(다리 양 끝 · 성문)를 맡는다.
        //    2.72m 라 남동 2.9m 밖이면 가리지 않으므로 길 가장자리에 세운다.
        //
        //    <b>다리 등불은 좌우 한 쌍씩이다</b>(씬에서 손으로 잡아 백포트). 한쪽만 있을 때는
        //    빛이 길 한 편에서만 와 다리가 비스듬히 잘려 보였는데, 짝을 채우니 길이 축을 따라
        //    똑바로 읽힌다. 그래서 이름도 <c>...East</c>/<c>...West</c> 짝으로 맞췄다.
        //
        //    <b>야영지 등불은 화로로 갈아탔다</b> — 같은 자리를 ⑧-b 의 <c>Brazier_01</c>·
        //    <c>Brazier_02</c> 가 맡는다. 야영지에는 등불보다 불을 피운 자리가 맞다.
        //
        //    <b>예전에는 이것이 이 팩에서 빛을 내는 유일한 프리팹이었다.</b> 원본 씬의 온기는
        //    횃불 163개에서 나왔지만 그 불꽃 VFX 가 built-in 셰이더라 반입에서 제외됐고, 그래서
        //    등불 몇 개로 그 몫을 흉내 내야 했다. <b>지금은 횃불도 쓴다</b> — 불꽃을 URP 로
        //    이식해 제약을 풀었다(asset-ledger 의 Fire VFX 행). 등불이 못 닿는 어둠은 아래
        //    ⑧-b·⑧-c 가 채운다.
        // <b>다리 남쪽 등불 짝은 목 선(z −21)으로 내렸다.</b> 이 둘이 이 맵에서 <b>시작
        // 화면에 들어오는 유일한 2.72m 짜리 세로 광원</b>이다 — 화로(0.64m)는 바닥 웅덩이만
        // 만들지만 등불은 <b>기둥이 서 있는 것</b>으로 읽혀 8m 앞에서도 문설주가 된다.
        // x ∓5.2 는 열린 폭(±4.5) 바로 <b>바깥</b>, 즉 덤불선 위다 — 지나갈 자리를 막지 않고
        // 문틀만 그린다.
        plan.Props.Add(new PropPlacement("Lantern_BridgeSouthEast", "SM_MedievalLanternBase",
            new Vector3(5.2f, 0f, -21f)));
        plan.Props.Add(new PropPlacement("Lantern_BridgeSouthWest", "SM_MedievalLanternBase",
            new Vector3(-5.2f, 0f, -21f)));
        plan.Props.Add(new PropPlacement("Lantern_BridgeNorthEast", "SM_MedievalLanternBase",
            new Vector3(5.6f, 0f, -8f)));
        plan.Props.Add(new PropPlacement("Lantern_BridgeNorthWest", "SM_MedievalLanternBase",
            new Vector3(-5.45f, 0f, -8f)));
        plan.Props.Add(new PropPlacement("Lantern_Gate", "SM_MedievalLanternBase",
            new Vector3(-9.5f, 0f, 28.5f)));

        // ⑧-b 화로(바닥) — <b>격자에 정렬해서 놓는다.</b> 자리를 눈대중으로 흩뿌리면 "막 놓인"
        //      느낌이 나므로, 스테이지 원점 기준 <b>12m 격자</b>를 깔고 그 격자점 중에서만
        //      고른다. 격자에 맞아 있으니 규칙적으로 읽히고, 좌표가 12의 배수라 나중에
        //      손으로 옮길 때도 기준이 남는다.
        //
        //      고르는 조건은 <b>"어두운 곳"</b>이다 — 기존 광원에서 10m 이상(반경 12m 의 바깥),
        //      전투 지점에서 24m 안쪽(플레이어가 지나지 않는 구석을 빼려고), 적 스폰 자리에서
        //      4.5m 이상, 기존 프롭·엄폐물에서 2m 이상. 그래서 이미 밝은 데 겹쳐 몰리지 않는다.
        //
        //      <b>격자가 잡아 준 자리는 하나뿐이었다</b> — 프롭이 199개로 빽빽해 격자점이 거의
        //      다 막혔다(실측). 그래서 <b>나머지는 씬에서 손으로 잡아 백포트했다</b>.
        //      손으로 정한 자리는 격자 대신 <b>길 축의 좌우 대칭</b>을 규칙으로 삼는다 —
        //      짝을 지어 z 세 줄(−28.3 · −1.4 · +9.5)에 놓여, 야영지에서 성문으로 올라가는
        //      동선을 <b>양쪽에서 사다리처럼</b> 밝힌다.
        //
        //      <b>야영지 줄(01·02)은 라이트맵이 잡고 있다.</b> 한때 −28.4 에서 −22.2 로
        //      올렸다가 z −28.3 으로 <b>되돌렸는데, 조명 판단이 아니라 베이크 때문이다</b> —
        //      그 자리에 이미 라이트 베이킹이 구워져 있어 불을 베이크에 맞추면 다시 굽고
        //      기다리지 않아도 된다(백포트 2026-08-09). <b>이 두 줄을 옮기려면 라이트
        //      베이킹을 다시 돌려야 한다.</b>
        //
        //      원래 판단은 <b>다리 목(z −21, 폭 9m) 바로 앞 문설주</b>였다 — 시작 지점에서
        //      10m 앞에 불 두 점이 좌우 대칭으로 서고 그 사이가 곧 문이며, 다리 등불
        //      (z −20 · −8)이 같은 축으로 이어져 <b>불이 곧 전진 방향</b>이 된다(스테이지 3 의
        //      통로 등불과 같은 규칙). 지금 자리는 그 대신 <b>야영지 한복판</b>이라 나갈 곳을
        //      가리키지 않고, 이 자리를 떠났던 이유인 <b>덤불에 물리는 문제</b>도 그대로여서
        //      <see cref="Stage1HandPlaced"/> 가 덤불 넷을 옆으로 밀어 자리를 냈다.
        //      <b>다시 베이크할 일이 생기면 −22.2 로 되돌리는 것을 먼저 검토한다.</b>
        //
        //      <c>Brazier_07</c> 은 그 대신 <b>모닥불</b>이다 — 문설주가 위로 올라가면서 시작
        //      지점 앞 8m 가 어두워지는데, 야영지에 불 피운 자리가 하나도 없는 편이 더 이상하다.
        plan.Props.Add(new PropPlacement("Brazier_01", "SM_bowlwfire",
            new Vector3(-6.99f, 0f, -28.28f)));
        plan.Props.Add(new PropPlacement("Brazier_02", "SM_bowlwfire",
            new Vector3(7.804f, 0f, -28.391f)));
        plan.Props.Add(new PropPlacement("Brazier_07", "SM_bowlwfire",
            new Vector3(-3f, 0f, -29.6f)));
        plan.Props.Add(new PropPlacement("Brazier_03", "SM_bowlwfire",
            new Vector3(-4.66f, 0f, -3.15f)));
        plan.Props.Add(new PropPlacement("Brazier_04", "SM_bowlwfire",
            new Vector3(3.95f, 0f, -2.65f)));
        //      <b>북쪽 한 쌍(05·06)은 숲길 안으로 옮겼다.</b> 옛 자리(−8.12, 9.87) ·
        //      (7.58, 9.07) 는 지금 숲 담 안이라 덤불에 파묻힌다. 새 자리는 길 축(x=−1)에서
        //      좌우 3m, 가운데 좁은 칸의 한복판(z 8.25)이다 — 숲에 들어선 뒤 <b>두 매복
        //      사이</b>를 밝히므로, 남쪽 두 쌍이 마당에서 하던 "사다리" 리듬이 길 위에서
        //      이어진다. 이 쌍만 좌우가 완전 대칭인 것은 여기부터가 대칭축을 따라가는
        //      길이기 때문이다.
        plan.Props.Add(new PropPlacement("Brazier_05", "SM_bowlwfire",
            new Vector3(-4f, 0f, 8.25f)));
        plan.Props.Add(new PropPlacement("Brazier_06", "SM_bowlwfire",
            new Vector3(2f, 0f, 8.25f)));

        // ⑧-c 벽 횃불 — <b>성벽 모듈이 곧 리듬이다.</b> <c>SM_CastleWall</c> 한 장이 14.23m 라
        //      벽마다 하나씩 붙이면 자동으로 <b>14m 등간격</b>이 되고, 광원 반경 12m 와 맞물려
        //      벽면이 고르게 밝아진다. 간격을 따로 정할 필요가 없다는 것이 요점이다 — 벽이
        //      옮겨지면 횃불도 같이 옮겨진다.
        //
        //      벽 두께 4.18m 의 절반 + 0.18m 만큼 <b>안쪽으로 물려</b> 벽면에 얹고, 회전은
        //      벽에서 안쪽을 보게 맞춘다. 높이 2.6m 는 벽(5.9m)의 중간 아래다.
        //
        //      <b>배경으로 보이는 변에만 붙인다.</b> 카메라가 남동(offset 9, −9)에서 보므로
        //      중심 기준 <c>z &gt; x</c> 인 변이 화면 뒤쪽이고 그 벽면이 화면에 담긴다. 남동쪽
        //      변은 화면 앞을 가리는 쪽이라 greybox 렌더러도 꺼 두는 곳이므로, 거기 붙이면
        //      보이지 않는 것에 광원을 쓰는 셈이 된다. 기존 광원과 8m 안쪽인 벽은 건너뛴다.
        //      <b>남은 네 자리는 위치·회전·높이를 전부 씬에서 손으로 정했다</b>(백포트). 성문 벽
        //      (z 26.9)의 두 짝은 <b>3.78m</b> 로 나머지(2.6m)보다 높다 — 그 벽이 문 위로
        //      더 솟아 있어 같은 높이면 문틀에 묻혔다. 높이가 벽마다 다를 수 있다는 뜻이라
        //      <see cref="PropPlacement"/> 의 y 를 자리마다 따로 적는다.
        //
        //      <b>동쪽 벽(x 14.95)의 두 짝은 걷어냈다</b>(백포트). 번호는 02~05 로 비워 둔 채
        //      둔다 — 씬 오브젝트 이름이 곧 데이터 한 줄이라, 번호를 당기면 다음 백포트
        //      리포트가 엉뚱한 줄을 가리킨다.
        plan.Props.Add(new PropPlacement("WallTorch_02", "SM_CastleTorch1",
            new Vector3(-13.868f, 2.6f, 20.001f), 182f));
        plan.Props.Add(new PropPlacement("WallTorch_03", "SM_CastleTorch1",
            new Vector3(-9.033f, 3.78f, 27.703f), 270f));
        plan.Props.Add(new PropPlacement("WallTorch_04", "SM_CastleTorch1",
            new Vector3(-2.992f, 3.78f, 27.718f), 270f));
        plan.Props.Add(new PropPlacement("WallTorch_05", "SM_CastleTorch1",
            new Vector3(0.08f, 2.6f, 31.878f), 270f));

        // ⑨ 숲 — 성 <b>바깥</b>이라 여기만 나무가 자란다(안뜰·본성은 포장된 땅이다).
        //
        //    <b>예전에는 참나무 세 그루를 손으로 놓았다</b>(Tree_West1·2·South). 그 셋은
        //    "여기가 성 밖"을 말하는 표식이었을 뿐 지형을 만들지 않았고, 자리도 성벽 몸통을
        //    피하느라 경계 바깥으로 밀려 나 있었다. 지금은 <b>숲이 마당에서 성문까지의 길을
        //    직접 만든다</b> — 좌우를 죄는 것이 담이 아니라 나무이므로, 그 나무를 손으로
        //    놓는 것은 (셋이 아니라 마흔 그루라) 유지될 수 없다.
        //
        //    <b>격자 밖 한 그루만 손으로 둔다</b>(옛 Tree_South). 야영지 서쪽(−22, −33)에
        //    있던 것을 <b>협곡 동쪽 능선 너머(25.73, −9.8)로 옮겼다</b>(씬에서 손으로 잡아
        //    Diff → 백포트) — 다리를 건너는 동안 동쪽 화면 끝에 서서 "숲은 계속된다"를
        //    말한다. 이름을 자리에 맞게 바꿨다(참조하는 코드는 없다).
        //
        //    x=25.73 은 동쪽 능선 몸통(16.69~21.89) 바깥이라 바위를 뚫지 않고, 그 능선이
        //    밑동을 가려 주므로 경계 밖이어도 떠 보이지 않는다.
        plan.Props.Add(new PropPlacement("Tree_RavineEast", "SM_TreeOak",
            new Vector3(25.73f, 0f, -9.8f), 120f, new Vector3(0.9f, 1.05f, 0.9f)));

        // ⑨-a 플레이어가 갈 수 있는 자리 — <b>나무 키의 상한을 재는 기준</b>이다
        //      (<see cref="MaxTreeScale"/>). 숲 담이 사방을 닫아 두어 목록이 이만큼 짧다.
        //      <b>여기 없는 곳은 갈 수 없으므로 그쪽 나무는 아무리 커도 된다</b> — 반대로
        //      숲 담에 틈이 하나라도 생기면 이 목록이 커지고 동쪽 나무가 통째로 작아진다.
        //      좌표는 BattleStageLayouts.BuildStage1 의 숲길 상수와 같은 수다.
        //      <b>문턱 담이 막는 z 15.75~18.25 를 빼는 것이 중요하다.</b> 처음에 성문 앞을
        //      z 15.75 부터 폭 전체로 잡았더니, 숲 안쪽 줄까지 "성문 앞 서쪽 끝에 선
        //      플레이어"를 기준으로 재게 되어 <b>서쪽 숲이 통째로 덤불이 됐다</b>. 그 자리는
        //      실제로는 문턱 담(Cover_GateThreshold*) 안이라 설 수 없다.
        //      <b>마당과 성문 앞이 좁아진 만큼 이 목록도 줄어든다.</b> 마당 어귀는 숲이
        //      22 → 18 → 13m 로 죄므로 한 칸이 아니라 <b>세 칸</b>이고, 성문 앞은 좌우 물자
        //      띠(x −10.7 · 3) 사이만 남는다. 여기를 안 줄이면 <b>실제로는 못 가는 자리를
        //      기준으로 나무 키를 재게 되어</b> 동쪽 숲이 이유 없이 작아진다.
        //      <b>야영지가 한 덩어리에서 세 칸으로 쪼개졌다.</b> 예전에는
        //      <c>MinMaxRect(−18.5, −40, 16.5, −7)</c> 하나로 야영지와 다리를 통째로 덮었는데,
        //      구석 셋이 덤불이 된 지금(<c>Cover_CampBay*</c> 의 <c>Thicket</c>) 그 땅은
        //      <b>갈 수 없다.</b> 한 덩어리로 두면 실제로는 못 가는 자리를 기준으로 나무 키를
        //      재게 되어 야영지 안쪽에 나무가 아예 못 선다 — 마당 어귀를 세 칸으로 쪼갠 것과
        //      같은 이유다.
        //
        //      <b>북쪽 끝의 0.5m 주머니는 넣지 않는다.</b> 덤불 셋의 북쪽 면이 z=−21.5 이고
        //      경계벽이 z=−21 이라 그 사이가 열려 보이지만, 플레이어 중심은 엄폐물에서
        //      0.5m·경계벽에서 <see cref="BattleStageLayouts.PlayerMinCenterDistance"/>(1.0m)
        //      떨어져야 하므로 <b>z ≥ −21.0 이면서 z ≤ −22.0</b> 이라는 모순이 된다 — 설 수
        //      있는 점이 하나도 없다. 이 주머니를 넣으면 야영지 동쪽 나무가 통째로 덤불이 된다.
        Rect[] reachable =
        {
            Rect.MinMaxRect(-15f, -36f, 10f, -26.5f),       // 야영지 남쪽 — 시작점이 선 열린 바닥
            Rect.MinMaxRect(-8f, -26.5f, 6.75f, -21f),      // 야영지 목 — 덤불 셋이 죄는 자리
            Rect.MinMaxRect(-4.5f, -21f, 4.5f, -7f),        // 다리
            Rect.MinMaxRect(-12f, -7f, 10f, -4.5f),         // 마당 어귀 — 숲이 죄는 세 칸
            Rect.MinMaxRect(-10f, -4.5f, 8f, -2f),
            Rect.MinMaxRect(-7.5f, -2f, 5.5f, 0.75f),
            Rect.MinMaxRect(-4.5f, 0.75f, 2.5f, 18.25f),    // 좁은 길 — 문턱을 지나 성문 앞까지
            Rect.MinMaxRect(-6.5f, 3.75f, 4.5f, 6.75f),     // 트인 자리 1 (매복)
            Rect.MinMaxRect(-6.5f, 9.75f, 4.5f, 12.75f),    // 트인 자리 2 (매복)
            Rect.MinMaxRect(-10.5f, 18.25f, 3f, 34f),       // 성문 앞 — 물자 띠 사이의 차선
        };

        // ⑨-b 줄 — 길 축(x=−1)에서의 거리로만 적는다. 거리를 고른 근거:
        //
        //        8.5  트인 자리(반폭 7.0) 바로 바깥 — 길가 줄.
        //       12.0  숲 속 한 겹.
        //       15.5  경계선(±16~18) 안쪽 1.5~2.5m. 경계가 좁아지기 시작하는 z=10 에서 끊는다.
        //       24.0  경계 <b>바깥</b>의 배경 숲. 능선 몸통(동 16.7~21.9 · 서 18.0~23.2)을
        //       29.0  피한 값이고, 성벽 팔은 InsideAnyWall 이 걸러 준다. 배경이라 칸을 성기게.
        //
        //      z 칸 간격 3m 는 <b>숲길의 칸 길이와 같다</b> — 담이 바뀌는 자리와 나무가 서는
        //      자리가 같은 격자 위에 있어야 길이 한 리듬으로 읽힌다.
        //
        //      <b>안쪽 두 줄은 남북으로 끊어 각각 두 줄이다.</b> 성문 앞(z 18.25 위)은 사람이
        //      드나드는 마당이라, 거기 선 플레이어를 기준으로 재면 숲의 <b>북쪽 끝</b>이 시선
        //      한계 아래로 떨어진다 — 한 줄로 두면 "한 줄 한 배율"의 min 이 남쪽 큰 나무까지
        //      끌어내린다. 끊고 나면 결과가 오히려 뜻에 맞는다: <b>성 앞으로 갈수록 숲이
        //      낮아진다.</b> 바깥 줄(15.5)은 경계가 좁아지는 z=10 에서 어차피 끝난다.
        //      줄 이름은 <b>거리를 말로 옮긴 것</b>이다 — Edge(길가) · Inner(숲 속) ·
        //      Outer(경계 안쪽) · Backdrop(경계 밖 배경). 남북으로 끊긴 줄은 뒤에 South/North
        //      가 붙는다. 그래서 씬에서 <c>Tree_WestEdgeSouth_00</c> 을 보면 어느 줄의 몇
        //      번째인지가 이름만으로 읽힌다(<see cref="GroveRow.Label"/>).
        //      <b>마당 어귀 줄 둘은 z 간격이 다르다</b>(6m · 3m). 3m 격자를 그대로 쓰면
        //      안쪽 줄(12.5)의 가운데 칸이 z≈−3.75 에 서는데, 거기가 감시탑
        //      (<c>Yard_WatchTower*</c>, z −3.3·−3.4)에서 <b>1.1m</b> 라 줄기가 망루 다리를
        //      뚫는다. 칸을 하나 걸러 놓으면 2.7m 로 벌어져 비껴간다 — 바깥 줄(15.5)은
        //      탑에서 4.0m 라 격자를 지킨다.
        // ---- 안쪽 줄 일곱을 걷어냈다 — 마당·숲길이 전장이 됐다 ----
        //
        // 예전에는 여기에 축에서 8.5m(길가) · 12m(숲 속) · 15.5m(경계 안쪽) 줄이 있었고,
        // 마당 어귀에도 12.5·15.5 짜리 두 줄이 더 있었다. 그 줄들이 <b>마당에서 성문까지
        // 24m 를 숲으로 만들던 것</b>이다.
        //
        // 지금 그 구간은 무너진 방어선이라(<c>Cover_Breach*</c> · <c>Cover_YardMouth*</c> 의
        // <see cref="BattleStageLayouts.CoverKind.Rubble"/>) 참나무가 서 있을 이유가 없다 —
        // 성문 앞 24m 가 손 타지 않은 숲이면 싸움은 성벽 안에서만 있었던 것이 된다.
        //
        // <b>Backdrop·BackdropFar 는 남긴다.</b> 그 둘은 경계(±16~18) <b>밖</b>이라
        // 플레이어가 걷는 땅이 아니라 <b>그 너머의 배경</b>이고, 남아 있어야
        // "숲을 지나 여기 들어왔다"가 프레임 가장자리에 계속 남는다. 전장이 됐다는 것은
        // 성 밖이 아니게 됐다는 뜻이 아니다.
        AddGrove(plan, -1f, new[]
        {
            new GroveRow("Backdrop", 24f, -6f, 24f, 6f),
            new GroveRow("BackdropFar", 29f, -3f, 27f, 6f),

            // ---- 야영지 배경 숲 — <b>플레이어가 처음 보는 화면</b> ----
            //
            // 예전에는 숲이 z −6 위쪽에만 있었고, 그래서 <b>시작 화면에 나무가 한 그루도
            // 없었다</b>(실측 — 시작점 렌더). 바닥은 BrownMud 에 좌우가 궤짝·각재·통이라
            // 성 바깥 진입로가 아니라 채석장으로 읽혔다. 이 맵이 "성 <b>바깥</b>"인 것을
            // 말할 마지막 기회가 시작 화면인데 거기가 가장 헐벗어 있었던 셈이다.
            //
            // <b>기존 Backdrop 줄을 남으로 늘이지 않고 새 줄을 만든다.</b> 한 줄은 한 배율이라
            // (<see cref="AddGrove"/>) 남쪽 칸 하나가 북쪽 줄 전체의 키를 끌어내린다 —
            // 안쪽 줄을 남북으로 끊은 것과 같은 이유이고, 여기서는 이유가 더 강하다:
            // 야영지 동쪽은 <see cref="MaxTreeScale"/> 상한이 걸리는데 성문 앞은 안 걸린다.
            //
            // 둘 다 경계(±15) <b>밖</b>이라 능선 몸통(동 15.68~20.89 · 서 −20.2~−15.0)을
            // 피하고, 그 능선이 밑동을 가려 주므로 경계 밖이어도 떠 보이지 않는다.
            // z 는 남쪽 경계(−36)를 넘어 −40 까지 간다 — 경계까지 간 플레이어의 화면에
            // 남쪽으로 12.2m 가 들어오므로(<see cref="BattleStageLayouts.CameraGroundReach"/>)
            // 거기가 비면 숲이 뚝 끊겨 보인다.
            // <b>야영지 쪽은 줄을 하나만 남겼다 — 나머지는 둘레가 맡는다.</b>
            //
            // 처음에는 여기에 21·24·29m 세 줄을 깔았다. 능선 뒤를 채우려던 것인데, 능선
            // 자체가 숲(<see cref="BattleStageLayouts.WallKind.Woods"/>)이 된 지금은
            // <c>AddWoodsRun</c> 이 <b>경계선에서 0.8·3.8·6.8m</b> 에 세 줄을 세운다 —
            // 월드로 서쪽 −15.8·−18.8·−21.8, 동쪽 19.1·22.1·25.1 이다.
            // 21·24 줄은 그 사이에 1~2m 차로 끼어 <b>줄기가 서로 파고든다.</b>
            //
            // 한 줄만 남긴 것은 그 자리가 <b>가장 바깥 줄에서 겹치지 않을 만큼</b> 떨어져
            // 있어서다. 둘레가 숲을 맡고 이 줄이 그 너머를 맡는 구조라, 경계를 옮기면 앞
            // 네 줄이 따라오고 이 줄만 손으로 맞추면 된다.
            //
            // <b>29 에서 31 로 물렸다</b> — 둘레를 네 줄로 늘리면서 가장 바깥 줄기가
            // 동쪽 27.5m 까지 나와, 29 로 두면 1.5m 차로 줄기가 파고들었다.
            new GroveRow("CampBackdropFar", 31f, -40f, -22f, 6f),
        }, reachable, bodies);

        // ⑨-c <b>길 동쪽의 참나무 셋을 뺐다</b>(옛 <c>Tree_EastPathside_00…02</c>,
        //      x 8.3~8.45 · z 4.7~13.7).
        //
        //      그 셋은 씬에서 사람이 보고 놓은 것이라 백포트로 데이터에 들어왔고, 들어올 때
        //      이미 <b>규칙을 벗어난다는 것이 적혀 있었다</b>: <see cref="AddGrove"/> 의 시선
        //      규칙은 그 자리(축에서 9.3~9.45m)에 배율 0.35 아래만 허용하는데 배율 1.0 으로
        //      서 있어서, 좁은 길 동쪽 가장자리 (2.5, 10.5)·(2.5, 13.5) 에서 <b>플레이어
        //      캡슐이 캐노피에 거의 통째로 가렸다</b>(렌더 확인).
        //
        //      이제 이 구간이 전장이 되어 <b>뺄 이유와 뺄 근거가 같아졌다</b> — 전장 한복판에
        //      다 큰 참나무가 서 있을 이유가 없고, 빼면 그 가림도 함께 사라진다.
        //      <c>Tree_RavineEast</c>(25.73, −9.8)는 경계 밖 배경이라 그대로 둔다.

        // ⑨-d 야영지 구석의 나무 — <b>손으로 놓는다. <see cref="AddGrove"/> 로는 안 된다.</b>
        //
        //      배경 숲(<c>CampBackdrop*</c>)이 야영지를 <b>둘러싸지만</b>, 그것만으로는
        //      "숲 앞의 공터"에 서 있는 것이 된다. 숲 <b>안</b>이 되려면 경계 <b>안쪽</b>에도
        //      나무가 서야 하고, 그 자리는 덤불이 막아 준 구석 셋뿐이다.
        //
        //      <c>AddGrove</c> 를 쓸 수 없는 이유는 그 함수가 <b>축에 대한 대칭 줄</b>만
        //      만들기 때문이다. 야영지의 막힌 구석은 좌우가 다르다 — 서쪽은 z −26.5~−21.5
        //      한 칸뿐이고 동쪽은 z −36~−21.5 로 길다(그 아래 서쪽은 열린 바닥이다).
        //      대칭 줄을 그으면 서쪽 남단이 <b>플레이어가 서는 자리 한복판</b>이 된다.
        //
        //      <b>키가 좌우로 갈리는 것이 정상이다.</b> 서쪽은 카메라 반대편이라 북서로
        //      아무리 걸어 나가도 갈 수 있는 자리가 안 나오므로 상한이 없고(배율 1.0 = 8.24m),
        //      동쪽은 <see cref="MaxTreeScale"/> 와 같은 계산이 상한을 준다. 손으로 검산한
        //      값(북서 광선이 <c>reachable</c> 에 닿기까지의 거리 d → <c>기울기 · d / 11.0</c>):
        //
        //                        상한(0.943)  상한(1.28)   둔 값
        //        (13.6, −22.4)  d 12.87  1.10       1.50      0.95
        //        (13.2, −29.2)  d  9.12  0.78       1.06      0.75
        //        (14.2, −33.6)  d  5.94  0.51       0.69      0.50
        //
        //      <b>둔 값은 카메라를 세우기 전 상한에 맞춰 정한 것이다.</b> 지금 기울기는
        //      1.28 이라 상한이 올라갔으므로 그대로 두면 여유가 더 생길 뿐 안전하다 —
        //      더 키우고 싶으면 오른쪽 열까지 올릴 수 있다.
        //
        //      동쪽 셋이 남으로 갈수록 작아지는 것은 <b>구석이 좁아서가 아니라</b> 야영지
        //      남쪽 바닥(z −36~−26.5)이 x=10 까지 열려 있어 광선이 금방 닿기 때문이다.
        //      그래서 저절로 <b>다리 쪽이 크고 시작점 쪽이 작은</b> 숲 가장자리가 된다.
        plan.Props.Add(new PropPlacement("Tree_CampWest_00", "SM_TreeOak",
            new Vector3(-13.2f, 0f, -22.6f), 35f));
        plan.Props.Add(new PropPlacement("Tree_CampWest_01", "SM_TreeOak",
            new Vector3(-10f, 0f, -25.4f), 215f, Vector3.one * 0.9f));
        plan.Props.Add(new PropPlacement("Tree_CampEast_00", "SM_TreeOak",
            new Vector3(13.6f, 0f, -22.4f), 125f, Vector3.one * 0.95f));
        plan.Props.Add(new PropPlacement("Tree_CampEast_01", "SM_TreeOak",
            new Vector3(13.2f, 0f, -29.2f), 290f, Vector3.one * 0.75f));
        plan.Props.Add(new PropPlacement("Tree_CampEast_02", "SM_TreeOak",
            new Vector3(14.2f, 0f, -33.6f), 70f, Vector3.one * 0.5f));

        // ⑨-e <b>남쪽 능선 발치</b>의 수풀 — 시작 화면 왼쪽에서 할 수 있는 유일한 일이다.
        //
        //      <b>시작 화면의 왼쪽 3분의 1이 맨 암반이다.</b> 처음엔 서쪽 능선 탓인 줄 알고
        //      21m 줄(<c>CampRidge</c>)을 더 깔았는데 그대로였고, 화면에 투영해 재 보니
        //      범인이 달랐다 — 왼쪽을 채운 것은 서쪽(x −18, 카메라에서 37m)이 아니라
        //      <b>남쪽 능선</b>(<c>Crag_00_04</c>, z −39.6)이고 <b>카메라에서 10.9m</b> 라
        //      5m 짜리 바위가 화면 세로를 통째로 먹는다.
        //
        //      <b>그 뒤에는 아무것도 놓을 수 없다.</b> 카메라가 남동 위 고정이라 화면 왼쪽은
        //      언제나 <b>남서</b>인데, 시작점(6, −32)의 카메라는 z=−41 이므로 <b>남쪽 능선보다
        //      더 남쪽</b>에 있다 — 능선 뒤(z &lt; −40)는 카메라 뒤다. 실제로 z −44.5·−47 에
        //      참나무 여덟 그루를 심어 봤더니 야영지 세 지점 전부에서 <b>0/8 이 화면 밖</b>이었다
        //      (viewport 투영 실측: vp.x −0.20 ~ −0.48). 이 능선을 숲으로 덮으려면 경계를
        //      남으로 옮기는 수밖에 없고, 그건 이 작업의 범위가 아니다.
        //
        //      <b>할 수 있는 것은 발치를 덮는 것뿐이다.</b> 바위가 맨 흙에서 솟으면 채석장이고
        //      수풀에서 솟으면 숲의 노두(outcrop)다. 1.2m 이하라 어디에 놓아도 안전하고
        //      (<c>1.28 × 거리</c> 규칙), 자리는 경계벽 박스(z −36.5)와 바위 몸통(z −36.9 부터)
        //      사이의 <b>갈 수 없는 띠</b>라 나무 키 계산과도 무관하다.
        for (int i = 0; i < 14; i++)
        {
            float x = -10f + i * 1.8f;
            float z = -37f - (i % 3) * 0.6f;

            // 초록이 지배하되 삭정이를 섞는다 — ThicketProps 와 같은 판단이다.
            string prefab = (i % 5 == 4) ? "SM_BranchesBig1" : ((i % 2 == 0) ? "SM_Weed" : "SM_Grass22");
            float scale = prefab == "SM_BranchesBig1"
                ? 1.2f + Deterministic("CampRidgeFoot", i, 2) * 0.5f
                : 1.9f + Deterministic("CampRidgeFoot", i, 2) * 0.6f;

            plan.Props.Add(new PropPlacement(
                "CampRidgeFoot_" + i.ToString("00"), prefab,
                new Vector3(x, 0f, z),
                Deterministic("CampRidgeFoot", i, 3) * 360f,
                Vector3.one * scale));
        }

        // 예전 Rock_West 무리(−19.5, −22)는 <b>없앴다.</b> 서쪽 야영지가 능선이 된 뒤로는
        // 같은 자리에 AddCragRun 이 훨씬 큰 덩이를 놓으므로, 작은 무리를 겹쳐 두면
        // 능선 안에 다른 크기의 바위가 박혀 오히려 크기 기준이 흔들린다.
        //
        // <b>Rock_North(−13, 14) 도 뺐다</b> — 지금 그 자리는 서쪽 숲 한복판이고,
        // ±3m 로 흩뿌리는 무리라 줄 맞춰 선 나무 사이에서 혼자 불규칙하게 보인다.
        //
        // <b>협곡 무리는 명시 배치가 됐다</b>(씬에서 손으로 잡아 Diff → 백포트). 셋 중 둘만
        // 옮겨졌지만 <see cref="AddRockCluster"/> 는 무리 단위라 한 개만 따로 뺄 수 없어,
        // 어깨 무리(Rock_Shoulder*)와 같이 세 개 전부를 적는다 — 옮기지 않은 _01 의 값은
        // 절차 생성이 내던 값 그대로다.
        plan.Props.Add(new PropPlacement(
            "Rock_Ravine_00", "SM_Rock9",
            new Vector3(12.21f, 0f, -17.43f), 153.168f, new Vector3(0.75f, 0.675f, 0.75f)));
        plan.Props.Add(new PropPlacement(
            "Rock_Ravine_01", "SM_Rock9",
            new Vector3(9.067f, 0f, -15.762f), 35.209f, new Vector3(0.773f, 0.696f, 0.773f)));
        plan.Props.Add(new PropPlacement(
            "Rock_Ravine_02", "SM_Rock9",
            new Vector3(8.16f, 0f, -11.24f), 53.51f, new Vector3(0.649f, 0.584f, 0.649f)));

        // 협곡 어깨의 능선 바위 넷 — <b>손으로 더 놓았다</b>(Diff → 백포트). 다리 목이
        // 좌우로 열리는 z −11~−16 구간에서 <c>AddCragRun</c> 의 줄이 성기게 나던 자리를
        // 메운다. 배율은 그 줄이 쓰는 값대로라(<see cref="BattleStageLayouts.CragScale"/>
        // 에서 나온 1.24~1.44) 같은 능선으로 읽힌다. 좌우가 짝이다.
        plan.Props.Add(new PropPlacement(
            "Crag_RavineEast_00", "SM_Rock9",
            new Vector3(19.08f, 0f, -15.47f), 11.489f, Vector3.one * 1.401f));
        plan.Props.Add(new PropPlacement(
            "Crag_RavineEast_01", "SM_Rock9",
            new Vector3(17.66f, 0f, -11.94f), 195.949f, Vector3.one * 1.24f));
        plan.Props.Add(new PropPlacement(
            "Crag_RavineWest_00", "SM_Rock9",
            new Vector3(-17.5f, 0f, -15.46f), 326.597f, Vector3.one * 1.24f));
        plan.Props.Add(new PropPlacement(
            "Crag_RavineWest_01", "SM_Rock9",
            new Vector3(-19.35f, 0f, -11.04f), 176.345f, Vector3.one * 1.436f));

        // ⑩ 야영지 <b>열린 바닥</b> — 수풀을 깔아 덮는다.
        //
        //    구석이 덤불이 되고(⑥-b) 둘레·구석에 나무가 섰지만(⑨-d · CampBackdrop*), 그 사이의
        //    <b>열린 바닥 250m²</b> 는 여전히 맨 BrownMud 였다(실측 — A 단계 렌더). 클러터
        //    (<see cref="AddGroundLitter"/>)가 이미 깔려 있는데도 그랬다: 4m 격자에 0.13~0.42m
        //    짜리라 <b>12m 위 43° 에서는 보이지 않는다.</b>
        //
        //    그래서 <b>숲 담과 같은 물건</b>(1m 안팎의 수풀)을 열린 바닥에 성기게 흩는다.
        //    담이 촘촘하고 바닥이 성기므로 <b>가장자리로 갈수록 짙어지는 숲</b>이 저절로 되고,
        //    막는 것과 안 막는 것이 밀도로 구분돼 <b>어디로 갈 수 있는지가 보인다.</b>
        //
        //    범위를 경계(±15 · z −36) <b>밖</b>까지 잡는 것은 능선 발치를 덮기 위해서다 —
        //    거기가 비면 수풀이 벽에서 뚝 끊겨 "심어 놓은 화단"이 된다. 능선 몸통 안은
        //    <c>InsideAnyWall</c> 이 걸러 준다.
        //
        //    <b>간격을 2.4 에서 1.7m 로 좁혔다.</b> 2.4 로 깔았을 때 빌드 화면에서
        //    "숲으로 둘러싸였다고 하기엔 너무 휑하다"는 판정이 나왔다(플레이 확인) —
        //    수풀 사이 간격이 사람 키의 두 배면 <b>드문드문 난 잡초</b>이지 숲 바닥이 아니다.
        //    1.7m 는 덤불 띠(1.5m)에 가까워 <b>담과 바닥의 밀도가 거의 이어진다</b>.
        var campKeepClear = new List<(Vector2 Center, float Radius)>
        {
            // 시작점 — 첫 화면에 플레이어 발밑이 깨끗해야 캐릭터가 읽힌다.
            (new Vector2(layout.PlayerStart.x, layout.PlayerStart.z), 2.2f),
        };
        BattleStageLayouts.Zone campZone = layout.Zones[0];
        for (int i = 0; i < campZone.Squad.Length; i++)
        {
            Vector3 spawn = BattleStageLayouts.SpawnPosition(campZone, i);
            campKeepClear.Add((new Vector2(spawn.x, spawn.z), 2f));
        }

        // ⑩-b <b>동선 회랑은 비운다 — 이것이 길을 그리는 장치다.</b>
        //
        //      ⑩ 이 세운 전제("담은 촘촘하고 바닥은 성기므로 밀도로 구분된다")는 간격을
        //      1.4m 까지 좁히면서 스스로 깨졌다 — 담(1.5m)보다 바닥이 더 촘촘해져
        //      <b>같은 수풀이 같은 밀도로 양쪽에</b> 깔렸고, 그러면 경계가 없다.
        //
        //      회랑 좌표를 여기 적지 않고 <b>깔때기 엄폐물에서 읽는다.</b>
        //      <c>Cover_CampBayWest_n</c>·<c>East_n</c> 의 <b>안쪽 면 사이</b>가 곧 그 칸의
        //      열린 폭이므로, <see cref="BattleStageLayouts"/> 의 <c>CampBay</c> 를 고치면
        //      길이 따라온다 — 숫자를 두 곳에 적어 두면 반드시 어긋난다.
        //
        //      <b>가장자리 0.6m 는 남긴다.</b> 담 선에서 칼로 자른 듯 끊으면 화단이 되고,
        //      수풀이 길가에 조금 걸쳐야 밟아 다져진 길로 읽힌다.
        const float campLaneFringe = 0.6f;
        var campLanes = new List<Rect>();
        for (int band = 0; ; band++)
        {
            BattleStageLayouts.Cover west = default, east = default;
            bool hasWest = false, hasEast = false;
            foreach (BattleStageLayouts.Cover cover in layout.Covers)
            {
                if (cover.Name == $"Cover_CampBayWest_{band}") { west = cover; hasWest = true; }
                else if (cover.Name == $"Cover_CampBayEast_{band}") { east = cover; hasEast = true; }
            }
            if (!hasWest || !hasEast)
                break;

            campLanes.Add(Rect.MinMaxRect(
                west.Center.x + west.Size.x * 0.5f + campLaneFringe,
                west.Center.y - west.Size.y * 0.5f,
                east.Center.x - east.Size.x * 0.5f - campLaneFringe,
                west.Center.y + west.Size.y * 0.5f));
        }

        AddUndergrowth(
            plan, "CampBrush",
            Rect.MinMaxRect(-19f, -40f, 19f, -20f),
            1.4f, 0.6f,
            campKeepClear.ToArray(),
            layout, bodies,
            campLanes.ToArray());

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
    ///
    /// <para><b>문 두 짝이 이 맵의 처음과 끝이다.</b> 남벽의 성문은 <b>스테이지 1 의 출구와
    /// 같은 프리팹·같은 각</b>이라 "방금 저 문으로 들어왔다"가 읽히고, 북벽의 내성 문은
    /// 다음 스테이지의 입구다. 사이의 프롭은 전부 그 사이를 잇는 동선 위에 놓는다 —
    /// 마당 안(들어갈 수 없는 곳)의 프롭은 <b>넘겨다보이는 풍경</b>이지 길잡이가 아니다.</para>
    ///
    /// <para><b>이 안뜰은 함락됐다 — 그리고 예전에는 그게 안 보였다.</b> 적이 서 있는 이유가
    /// "성이 넘어갔다"인데, 프롭이 41개(담·성벽 조각을 뺀 수)뿐이라 화면에는 <b>잘 관리된 빈
    /// 안뜰</b>이 있었다(렌더 확인 — 우물 광장에 우물 하나와 통 하나가 전부였다). 스테이지 1
    /// 이 성 <b>밖</b>에서 이미 "여기서 싸움이 있었다"를 말하고 있으므로, 한 겹 안으로 들어와
    /// 오히려 깨끗해지면 <b>이야기가 뒤로 간다.</b></para>
    ///
    /// <para><b>같은 사건을 말하되 재료가 갈린다.</b> 스테이지 1 의 어휘 — 방책 · 목책 ·
    /// 통나무 · 바위 · 잡초 — 는 전부 성 <b>밖</b>의 것이라 여기 그대로 옮기면 안뜰이
    /// <b>바깥에서 실어 온 물건 창고</b>가 된다. 그래서 여기는 <b>무너진 석재</b>가 말한다:
    /// 부러진 석주 · 기둥 밑동 · 뜯긴 포석 · 무너진 담 조각 · 버팀 기둥. 그 사이에 창고에서
    /// 쏟아진 물자가 섞이고, <b>바위·나무·풀은 한 개도 없다</b>(예전 <c>Rock_StoreYard</c> ·
    /// <c>Rock_StableYard</c> 는 그래서 걷어냈다 — 성벽 안쪽에 들판의 바위가 굴러다닐 이유가
    /// 없다).</para>
    ///
    /// <para><b>채우는 일은 마당 둘이 거의 다 한다.</b> 갈 수 없는 두 마당이 맵 면적의 2/3
    /// (2400m²)인데 프롭이 13개였다 — 여기가 가장 큰 지렛대다. 손으로 놓는 것은 <b>자리를
    /// 정해야 뜻이 사는 것</b>(쓰러진 석상 · 무너진 아케이드 · 끊긴 계단 · 기중기)뿐이고,
    /// 나머지는 <see cref="AddCourtyardWreck"/> 가 자리마다 높이 상한을 재며 흩는다.</para>
    ///
    /// <para><b>동선은 <c>Cover</c> 가 좁힌다.</b> 다리가 18m 라 마당을 아무리 채워도 걷는
    /// 자리가 빈 광장이었는데, 드레싱에는 콜라이더가 없으므로 프롭을 흩어서는 좁힐 수 없다
    /// (막힌 것처럼 보이는데 통과한다). 그 일은 <c>Cover_WestWallDebris</c> ·
    /// <c>Cover_EastWallDebris</c>(<see cref="BattleStageLayouts.CoverKind.Debris"/>)가 한다.</para>
    /// </summary>
    static DressingPlan BuildStage2(
        BattleStageLayouts.Layout layout, List<Corridor> bodies)
    {
        DressingPlan plan = new();

        // ⓪ <b>플레이어가 갈 수 있는 자리</b> — 마당에 놓는 것의 높이 상한을 재는 기준이다
        //    (<see cref="MaxPropHeight"/>). 스테이지 1 의 <c>reachable</c> 과 같은 몫이고,
        //    여기서는 다리 셋이라 목록이 짧다.
        //
        //    <b>일부러 넓게 잡는다 — 잔해 띠가 좁힌 몫을 빼지 않는다.</b> 이 목록이 넓을수록
        //    상한이 <b>빡빡하게</b> 나오므로 안전한 쪽으로 틀리고, 덕분에 띠(Cover)를 옮겨도
        //    이 숫자를 따라 고칠 필요가 없다.
        //
        //    가장자리는 플레이어 <b>중심</b>이 설 수 있는 자리다 — 경계벽에서
        //    <see cref="BattleStageLayouts.PlayerMinCenterDistance"/>(1.0m), 담에서는 담 면
        //    바깥 0.5m.
        //    <b>담을 밀면 이 목록도 따라 움직여야 한다</b> — 다리 셋이 10m 로 죄면서
        //    서쪽은 x −18.5 에서, 동쪽은 x 19.5 에서 끝난다(담 면 바깥 0.5m).
        Rect[] reachable =
        {
            Rect.MinMaxRect(-31f, -37f, -18.5f, 6.5f),   // 서쪽 다리 (성문 → 우물 광장)
            Rect.MinMaxRect(-31f, -6.5f, 31f, 6.5f),     // 가운데 띠 (서 → 동)
            Rect.MinMaxRect(19.5f, -6.5f, 31f, 35f),     // 동쪽 다리 (→ 내성 문)
        };

        // ① 성벽은 AddPerimeter 가 여덟 변 전부에 두른다 — 남쪽·동쪽처럼 카메라 쪽인 변은
        //    뒤로 물러나 서고, 물러난 만큼의 띠를 AddRampartApron 이 채운다.

        // ①-b <b>성문 — 스테이지 1 의 출구가 여기 있다.</b> 같은 프리팹·같은 yaw(90°)·같은
        //      배너 두 장이라 실루엣이 그때와 같고, 플레이어는 그 문을 등지고 북을 본다.
        //
        //      <b>자리가 좁다.</b> 카메라가 플레이어 남동 9m 라, 문이 시작점에서 4.5m 보다
        //      가까우면 카메라→플레이어 선분이 아치를 관통하고 9m 보다 멀면 화면 아래로
        //      잘려 나간다. 시작점(−23,−31) 기준 <b>남 7m · 동 3m</b> 인 지금 자리가 그
        //      사이이고, 정남을 피한 것은 높은 점일수록 화면에서 왼쪽 위로 밀리기 때문이다 —
        //      정남에 두면 아치 꼭대기가 화면 왼쪽 가장자리에 5% 여백으로 걸린다.
        //
        //      <b>경계선(z=−38) 위에 세운다.</b> 남쪽 변은 카메라 쪽이라 성벽이 4.29m 물러나
        //      서므로(RampartClearance), 문은 성벽보다 그만큼 안쪽에 <b>돌출한 문루</b>로
        //      선다. 실제 성의 gatehouse 가 그 모양이고, 물러난 띠는 AddRampartApron 이 채운다.
        plan.Props.Add(new PropPlacement(
            "Gate_Main", "SM_Gate", new Vector3(-20f, 0f, -38f), 90f));

        //      ---- <b>한 장은 비뚤고 한 장은 안뜰 바닥에 떨어져 있다</b> ----
        //
        //      스테이지 1 성문에서 한 판단을 그대로 잇는다: 이 성은 <b>이미 넘어갔는데</b>
        //      깃발 두 장이 좌우 대칭으로 반듯하게 걸려 있으면 그 색이 <b>아직 지키고 있는
        //      쪽</b>의 색으로 읽힌다. 문 안팎에 널린 잔해와 정면으로 어긋난다.
        //
        //      서쪽은 걸린 채 비뚤어지고(roll 14°), 동쪽 것은 <b>문 안쪽 바닥에</b> 떨어져
        //      있다 — 플레이어가 이 맵에서 <b>가장 먼저 보는 바닥</b>이 거기다. pitch −90° 면
        //      천이 지면에 깔리고 두께 0.13m 만 남으므로 y=0.07 이 밑면을 지면에 얹는다.
        //      자리는 서쪽 다리 가장자리(x −26.5)라 걷는 선에서 비껴 있고, 잔해 띠는 z ≥ −29
        //      부터라 여기서는 아직 시작하지 않는다.
        plan.Props.Add(new PropPlacement(
            "Gate_BannerWest", "SM_Banner4", new Vector3(-26f, 3.8f, -39.5f),
            new Vector3(0f, 180f, 14f), Vector3.one));
        plan.Props.Add(new PropPlacement(
            "Gate_BannerFallen", "SM_Banner4", new Vector3(-26.5f, 0.07f, -34.5f),
            new Vector3(-90f, 22f, 0f), Vector3.one));

        // ② 배경 — 본성. <b>성벽 뒤라 Terrain 을 벗어나도 된다.</b> 성벽(5.9m)이 밑동을
        //    가리므로 지면이 없다는 것이 드러나지 않는다.
        //
        //    <b>전부 북쪽·서쪽에만 둔다.</b> 북·서는 카메라 반대편이라 아무리 높아도
        //    플레이어를 못 가린다(<c>along ≤ 0</c>). 예전 <c>Tower_NorthEast</c> 는 (20,26)
        //    이었는데, 북동 마당이 동선이 된 지금 그 자리는 <b>동쪽 마당의 플레이어를 덮는다</b>
        //    (예: 플레이어 (7,19) 에서 허용 높이 4.0m) — 그래서 북으로 물려 세운다.
        plan.Props.Add(new PropPlacement(
            "Keep_Main", "SM_MainTower2Doors", new Vector3(18f, 0f, 50f)));
        plan.Props.Add(new PropPlacement(
            "Tower_NorthWest", "SM_CastleTowerTall", new Vector3(-30f, 0f, 44f)));
        plan.Props.Add(new PropPlacement(
            "Tower_NorthEast", "SM_TowerA", new Vector3(36f, 0f, 46f), -20f));
        plan.Props.Add(new PropPlacement(
            "Tower_West", "SM_CastleSqareTower_RoundTerace", new Vector3(-44f, 0f, -6f)));

        //    <b>서쪽 배경이 탑 하나로 비었다</b> — 마구간 마당(북서)을 채우고 나니 그 너머
        //    성벽 위가 허전했다. <c>SM_MainTowerAngle</c>(15.9×14.0m)은 이 팩에서 유일한
        //    <b>덩어리 건물</b>이라 탑과 실루엣이 갈린다. 마당 <b>안</b>에는 못 넣는다 —
        //    폭이 15.9m 라 어디에 놓아도 마구간 칸막이(<c>Cover_StablePen*</c>)를 삼킨다.
        //    x −46 은 서쪽 성벽 몸통(−36.18~−32) 바깥이고 밑동 x −53.9 도 Terrain(−73) 안이다.
        plan.Props.Add(new PropPlacement(
            "Keep_Annex", "SM_MainTowerAngle", new Vector3(-46f, 0f, 24f), 15f));

        // ③ <b>내성 문 — 이 스테이지의 출구.</b> 포탈(22,32)의 북쪽 4m, 북벽 면에 선다.
        //    북쪽은 카메라 반대편이므로 9.2m 짜리를 그대로 써도 플레이어를 가리지 않는다 —
        //    출구를 크게 세울 수 있는 유일한 변이고, 동선의 종점을 여기로 잡은 이유다.
        //    다음 스테이지(본성 내부)는 이 문 안쪽에서 시작한다.
        plan.Props.Add(new PropPlacement(
            "Gate_Keep", "SM_Gate", new Vector3(22f, 0f, 36f), 90f));
        //    내성 문 배너도 한 장을 비뚤린다(성문과 같은 이유). 여기는 <b>둘 다 걸어 둔다</b> —
        //    다음 스테이지의 입구라 "저기가 목적지"를 색으로 말하는 일이 아직 남아 있고,
        //    한 장이 기울어 있는 것만으로 "지키던 쪽은 여기까지 밀렸다"가 읽힌다.
        plan.Props.Add(new PropPlacement(
            "Gate_KeepBannerWest", "SM_Banner4", new Vector3(16f, 3.8f, 35f)));
        plan.Props.Add(new PropPlacement(
            "Gate_KeepBannerEast", "SM_Banner4", new Vector3(28f, 3.8f, 35f),
            new Vector3(0f, 0f, -13f), Vector3.one));

        // ④ 우물 광장 — 가운데 띠의 이름값이다. 동선이 여기서 북에서 동으로 꺾이므로
        //    <b>꺾이는 자리에 눈에 띄는 단품</b>을 둬 "여기서 돈다"를 말한다. 우물은 2.67m
        //    라 5m 밖이면 가리지 않는다.
        //
        //    <b>물통을 엎었다.</b> 우물은 안뜰이 아직 안뜰이던 시절의 물건이므로 그대로
        //    서 있는 것이 맞지만, 그 곁의 통까지 반듯하면 "여기는 아무 일 없었다"가 된다.
        //    자리는 <b>씬에서 눈으로 잡아 백포트했다</b>(2026-08-06) — 담을 밀어 띠가
        //    좁아진 뒤 옛 자리(−2, 3.5)가 통로 한복판이 됐다. 지금은 <c>Cover_WellTrough</c>
        //    곁이라 우물과 물통이 한 덩어리로 읽힌다.
        plan.Props.Add(new PropPlacement(
            "Well_Center", "SM_Well1", new Vector3(7.62f, 0f, 4.51f), 25f));
        plan.Props.Add(new PropPlacement(
            "Well_Bucket", "SM_BarrelClosed", new Vector3(4.19f, 0.45f, 3f),
            new Vector3(0f, 30f, 68f), Vector3.one));

        // ⑤ 마구간 마당(북서) — <b>담 안이라 들어갈 수 없다.</b> 그래서 여기 프롭은 길잡이가
        //    아니라 넘겨다보이는 풍경이고, 북·서쪽이라 카메라 반대편이므로 <b>높이 제한이
        //    아예 없다</b>(<see cref="MaxPropHeight"/> 의 광선이 갈 수 있는 자리를 못 만난다).
        //    이 맵에서 <b>가장 큰 것을 세울 수 있는 유일한 땅</b>이라, 여기 주인공을 몰아 둔다.
        //
        //    아래 다섯은 <b>자리를 정해야 뜻이 사는 것</b>들이다 — 나머지 바닥은 ⑨ 의
        //    <see cref="AddCourtyardWreck"/> 가 채운다.

        //    <b>쓰러진 석상</b> — 이 맵에서 "점령당했다"를 가장 크게 말하는 한 조각이다
        //    (스테이지 1 의 <c>GateYard_StatueFallen</c> 과 같은 몫). 바닥의 잔해는
        //    <b>싸움이 있었다</b>까지만 말하고, 성이 세워 둔 것이 쓰러져 있을 때 비로소
        //    <b>넘어갔다</b>가 읽힌다.
        //
        //    <b>자리는 우물 광장에서 북으로 넘겨다보이는 첫 줄</b>이다 — 가운데 띠를 걷는
        //    플레이어의 화면은 북으로 16.5m 까지 담으므로(<c>CameraGroundReach</c>) z 15 는
        //    한복판에 들어온다. roll 88° 로 눕히고 yaw 90° 로 몸통을 +Z 로 보내는 것,
        //    y=1.07 로 대좌 몫을 되돌리는 것은 전부 스테이지 1 에서 <b>세워 놓고 재서</b>
        //    얻은 값 그대로다(대좌가 몸통보다 넓어 bounds 가운데가 회전축이 아니다).
        plan.Props.Add(new PropPlacement("Stable_StatueFallen", "SM_Statue7",
            new Vector3(-7f, 1.07f, 15f), new Vector3(0f, 90f, 88f), Vector3.one));

        //    <b>무너진 아케이드</b> — 안뜰을 두르던 회랑이다. <c>SM_ArchedGate2/3</c> 는 이 팩
        //    에서 <b>넓은 면을 석재로 채우는 유일한 실내 어휘</b>고(성벽은 총안이 있어 실외다),
        //    스테이지 1·3 이 안 쓰므로 이 맵의 얼굴이 된다. 21k tris 라 맵당 둘까지만 쓴다.
        //    pivot 이 메시 밖이라(실측 <c>cXZ(2.57, −1.62)</c>) 몸통은 여기서 북동으로
        //    2~3m 밀린 자리에 선다 — 마구간 칸막이(x −3.25~−0.75)를 피해 잡은 값이다.
        //
        //    <b>기울이지 않는다.</b> pivot 이 메시 밖이면 기울기와 y 보정이 한 쌍으로 안
        //    맞는다 — 메시가 pivot 한쪽에만 있어서, 기울이면 <b>전체가 뜨거나 전체가 잠긴다</b>
        //    (한쪽 모서리만 묻히는 보통의 경우와 다르다). 아케이드는 <b>혼자 서 있는 것</b>
        //    만으로 이미 폐허다 — 둘러싸던 건물이 없기 때문이다.
        plan.Props.Add(new PropPlacement("Stable_Arcade", "SM_ArchedGate3",
            new Vector3(2f, 0f, 20f), 15f));

        //    <b>성벽으로 오르는 계단</b> — 끊겨 있다. 수비대가 성벽 위로 오르내리던 자리라
        //    "여기가 방어선이었다"를 구조로 말하고, 6.81m 라 북쪽 성벽(5.85m)과 키가 맞는다.
        //    z 31.5 는 북벽 몸통(36~40.18) 앞 0.75m 다.
        plan.Props.Add(new PropPlacement("Stable_Stair", "SM_StairsForHouse_Roof",
            new Vector3(-13f, 0f, 31.5f), 180f));

        //    <b>기중기 기둥</b> — 성벽을 고치던 장비다. 스테이지 1 이 "벽을 부순 것"으로 쓴
        //    것과 뜻이 뒤집힌다: 여기서는 <b>고치다 만 것</b>이라 함락이 갑작스러웠음을 말한다.
        //    y 를 3.92 올리는 이유는 스테이지 1 과 같다 — 이 프리팹만 pivot 이 기둥 한가운데다
        //    (bounds min y = −4.04).
        plan.Props.Add(new PropPlacement("Stable_Crane", "SM_CraneColumn",
            new Vector3(-22f, 3.92f, 17f), new Vector3(14f, 300f, 0f), Vector3.one));

        //    <b>뒤엎힌 짐수레</b> — 자리는 예전 그대로 두고 기울기만 줬다. 여기는 갈 수 없는
        //    마당이므로 <b>무너진 자리와 서 있던 자리가 같은 것이 오히려 맞다</b>(무너진 것은
        //    그 자리에 있던 것이다 — 스테이지 1 ⑦-b 와 같은 판단). 반폭 0.97m 를 55° 눕히면
        //    0.79m 가 땅에 묻히므로 그만큼 올린다.
        plan.Props.Add(new PropPlacement("Stable_Wagon", "SM_haywagon",
            new Vector3(-24f, 0.79f, 18f), new Vector3(0f, 200f, 55f), Vector3.one));

        //    <b>천막 둘과 위커 울타리는 걷어냈다.</b> <c>SM_Shelter</c> 는 성을 치러 온 쪽이
        //    성 <b>밖</b>에 친 야영지의 어휘이고(스테이지 1 ⑥), <c>SM_WickerFence</c> 는 나뭇가지를
        //    엮은 농가 울타리다 — 둘 다 석조 안뜰에서는 <b>바깥에서 실어 온 물건</b>이 된다.
        //    그 자리는 위 넷과 ⑨ 의 석재 잔해가 대신 채운다(위커 8장을 뺀 것만으로 12만 tris 가
        //    빠져, 새로 까는 잔해의 예산이 여기서 나온다).

        // ⑥ 창고 마당(남동) — 마구간 마당과 달리 <b>카메라 쪽</b>이다. 서쪽 담 바로 뒤는
        //    허용 높이가 3.6m 뿐이고 북쪽 담 뒤도 5~7m 라, <b>키 큰 것은 마당 깊숙이</b>
        //    넣어야 한다. ⑨ 의 흩뿌리기는 그 상한을 자리마다 재므로 저절로 지키지만,
        //    아래 손으로 놓는 것들은 <b>여기 적은 수가 곧 검산</b>이다.
        AddCrateCluster(plan, "Store_Crates", new Vector3(8f, 0f, -20f), 5, 3f);

        //    <b>무너진 아케이드</b>(둘째이자 마지막). 마당 한복판이라 상한이 25m 다.
        //    기울이지 않는 이유는 <c>Stable_Arcade</c> 와 같다(pivot 이 메시 밖이다).
        plan.Props.Add(new PropPlacement("Store_Arcade", "SM_ArchedGate2",
            new Vector3(9f, 0f, -22f), 105f));

        //    <b>기중기 기둥</b>(7.42m) — 상한은 <c>1.28 × 17.0 = 21.7m</c> 다(z −8 까지 12m).
        plan.Props.Add(new PropPlacement("Store_Crane", "SM_CraneColumn",
            new Vector3(24f, 3.92f, -20f), new Vector3(16f, 40f, 0f), Vector3.one));

        //    <b>성벽으로 오르는 계단</b>(6.81m) — 동쪽 성벽 앞. 마당 남동 구석이라 북서로
        //    16m 를 가도 갈 수 있는 자리가 없어 <b>상한이 없다</b>. yaw 90° 로 눕히면 폭이
        //    x 로 7.5m 가 되어 x 24.25~31.75 를 차지하는데, 동쪽 성벽 안쪽 면이 34.13m 라
        //    2.4m 여유가 남는다.
        plan.Props.Add(new PropPlacement("Store_Stair", "SM_StairsForHouse_Roof",
            new Vector3(28f, 0f, -30f), 90f));

        //    <b>뜯긴 성문짝</b> — 담에 비스듬히 기대 있다. 3.22m 이고 자리의 상한이 7.2m 다.
        //    반폭 0.99m 를 22° 기울이면 0.37m 가 묻히므로 그만큼 올린다.
        plan.Props.Add(new PropPlacement("Store_GateLeaf", "SM_CastleGate_B",
            new Vector3(-9f, 0.37f, -12f), new Vector3(0f, 15f, 22f), Vector3.one));

        //    <b>떨어진 성의 문장</b> — 벽에 걸려 있던 것이 바닥에 있다. 배너를 눕힌 것과
        //    같은 말을 <b>석재로</b> 한 번 더 하는 자리다.
        //
        //    <b>눕히는 축이 배너와 다르다.</b> 배너(<c>SM_Banner4</c>)는 얇은 쪽이 Z 라
        //    pitch −90° 로 눕지만, 이 판은 얇은 쪽이 <b>X</b> 다(실측 0.17×4.06×2.24) —
        //    그래서 <b>roll 90°</b> 로 눕혀야 두께 0.17m 가 위로 선다. pitch 로 눕히면 폭
        //    2.24m 가 세로가 되어 <b>모로 선 판</b>이 된다. pivot 이 판의 세로 한가운데라
        //    (실측 min y = −2.00) 눕힌 뒤 y=0.09 가 밑면을 지면에 얹는다.
        plan.Props.Add(new PropPlacement("Store_EmblemFallen", "SM_Emblem",
            new Vector3(-4f, 0.09f, -16f), new Vector3(0f, 35f, 90f), Vector3.one));

        //    <b>창고 서쪽 벽이 무너지고 버팀 기둥만 남았다</b> — 시작점에서 성문을 나와
        //    북으로 걷는 내내 <b>화면 오른쪽에 서 있는 줄</b>이다. 흩뿌리기로는 이 리듬이
        //    안 나온다(무게대로 뽑으면 자리마다 다른 것이 선다) — 같은 것이 같은 간격으로
        //    서야 <b>벽이 있었다</b>가 읽히기 때문이다. 스테이지 1 이 협곡·길에서
        //    <c>Ravine_Support*</c>·<c>Breach_Support*</c> 로 같은 말을 하는 것과 같은 수법이고,
        //    거기처럼 <b>4종을 섞어</b> 복제 티를 지운다.
        //
        //    x=−8 은 담 안쪽 면(−11.5)에서 3.5m 다. 북서 광선이 서쪽 다리(x ≤ −13)에 닿기까지
        //    5m 를 가므로 상한이 <c>1.28 × 5/0.707 = 9.05m</c> — 4.94m 짜리에 여유가 두 배다.
        plan.Props.Add(new PropPlacement("Store_Buttress_0", "SM_CastleWallSupport",
            new Vector3(-8f, 0f, -33f), 12f));
        plan.Props.Add(new PropPlacement("Store_Buttress_1", "SM_CastleWallSupport3",
            new Vector3(-8f, 0f, -28f), -25f));
        plan.Props.Add(new PropPlacement("Store_Buttress_2", "SM_CastleWallSupport2",
            new Vector3(-8f, 0f, -23f), 40f));
        plan.Props.Add(new PropPlacement("Store_Buttress_3", "SM_CastleWallSupport4",
            new Vector3(-8f, 0f, -18f), -8f));

        //    <b>성문 안쪽의 <c>Brazier_10</c>(−6, −26)은 걷어냈다</b> — 사람이 씬에서 지운
        //    것을 받아 적었다(백포트 2026-08-09). 같은 실행에서 ⑧-b 의 <c>Brazier_06</c>·
        //    <c>Brazier_08</c> 과 ⑧-c 의 벽 횃불 여섯도 함께 빠졌다.
        plan.Props.Add(new PropPlacement("Brazier_11", "SM_bowlwfire",
            new Vector3(-14f, 0f, 12f)));

        //    예전 물자 셋 — 자리는 그대로 두고 <b>엎는다</b>(짐수레 반폭 0.97 × sin75 = 0.94).
        //    각재는 긴 축이 Z(3.85m)라 pitch 9° 만으로 1.93 × sin9 = 0.30m 가 잠긴다.
        plan.Props.Add(new PropPlacement("Store_Timbers", "SM_TimbersS",
            new Vector3(-6f, 0.3f, -30f), new Vector3(9f, 15f, 12f), Vector3.one));
        plan.Props.Add(new PropPlacement("Store_Bags", "SM_LinenBags",
            new Vector3(22f, 0.09f, -16f), new Vector3(0f, -40f, 16f), Vector3.one));
        plan.Props.Add(new PropPlacement("Store_Wagon", "SM_haywagon",
            new Vector3(24f, 0.94f, -28f), new Vector3(0f, 20f, 75f), Vector3.one));

        // ⑦ 동선 위의 덩어리(Cover_*Block)는 AddCoverPile 이 채운다(3×3·4×4 덩어리 판정).
        //    다리 가장자리는 <c>Cover_*WallDebris</c> 두 장이 좁히고, 그 겉모습은
        //    <see cref="CourtyardRubbleProps"/> 가 깐다.

        // ⑦-b <b>걷는 자리에 눕는 것만 흩는다.</b> 세 다리 위에도 "여기서 싸웠다"가 있어야
        //      하는데, 드레싱에는 콜라이더가 없으므로 <b>부피 있는 것은 놓을 수 없다</b> —
        //      플레이어가 걸어서 통과하면 그 순간 프롭이 거짓말이 된다. 그래서 스테이지 1 의
        //      성문 차선과 같은 규칙을 쓴다: <b>납작한 것만</b>(0.13~0.23m).
        //
        //      자리는 적 배치 지점 · 포탈 · 시작점에서 <b>3m 이상</b> 띄웠다 — 프롭은
        //      콜라이더가 없어 검증기가 잡지 못하므로 손으로 검산한다.
        //      Zone1(−25~−21, −20.5~−15.5) · Zone2(−9.5~−4.5, −2~2) ·
        //      Zone3(16~21, −1~3.5) · Zone4(22~26, 23.5~28.5) · 포탈(22, 34.61).
        //
        //      <b>부피 몫은 <c>SM_FenceStoneSingleS</c> 를 눕혀서 낸다.</b> roll 90° 로 뉘면
        //      얇은 쪽(0.58m)이 위로 서서 <b>0.4~0.6m 짜리 담돌</b>이 되는데, 걸어서 지나가도
        //      어색하지 않은 유일한 높이대이면서 <b>석재</b>다. 나머지는 부서진 문·수레의
        //      목재 부재(0.13~0.24m)로, 스테이지 1 성문 차선이 쓰는 것과 같다.
        (string Prefab, float X, float Z, float Yaw, float Roll, float Lift, float Scale)[]
            laneWreck =
        {
            // <b>돌 조각 일곱 자리는 씬에서 눈으로 잡아 백포트했다</b>(2026-08-06).
            // 담을 밀어 다리가 10m 로 좁아진 뒤 몇은 통로 한복판에, 몇은 담 속에 있었다.
            // 목재 부재는 손대지 않아 원래 값 그대로다.
            //
            // 성문 안 — 들어서자마자 밟는 바닥. 첫 화면이라 <b>가장 촘촘하다.</b>
            ("SM_FenceStoneSingleS", -12.98f, -30f, 25f, 90f, 0.29f, 1f),
            ("SM_FenceStoneSingleS", -18.27f, -32.77f, 110f, 90f, 0.20f, 0.7f),
            ("SM_WoodenBars", -23f, -27f, 40f, 0f, 0.06f, 0.6f),
            ("SM_WoodFromWall", -20f, -24f, 110f, 0f, 0.05f, 1.3f),
            ("SM_FenceStoneSingleS", -17.86f, -28.05f, 65f, 88f, 0.29f, 1f),
            ("SM_WoodenAngle_B", -26f, -30.5f, 20f, 0f, 0.01f, 0.8f),
            // 서쪽 다리 — 무리와 무리 사이
            ("SM_WoodenAngle_B", -22f, -12f, 55f, 0f, 0.01f, 0.8f),
            ("SM_FenceStoneSingleS", -27.42f, -5.33f, 70f, 90f, 0.29f, 1f),
            // 우물 광장 — 여기가 이 맵의 한복판이다
            ("SM_WoodenBars", -13f, 1f, 15f, 0f, 0.06f, 0.6f),
            ("SM_FenceStoneSingleS", -1.57f, -4.75f, 35f, 88f, 0.29f, 1f),
            ("SM_WoodFromWall", 1f, 4.5f, 80f, 0f, 0.05f, 1.3f),
            // 가운데 띠 동진 구간
            ("SM_WoodenAngle_B", 9f, -4f, 20f, 0f, 0.01f, 0.8f),
            ("SM_FenceStoneSingleS", 9.72f, 4.36f, 60f, 90f, 0.29f, 1f),
            ("SM_WoodenBars", 25f, -3f, 95f, 0f, 0.06f, 0.6f),
            // 동쪽 다리 — 내성 문까지
            // (26, 17) 의 돌 조각은 <b>씬에서 지웠다</b> — 동쪽 복도가 10m 로 좁아지며
            // 지나갈 자리를 깎고 있었다. 지우는 것도 백포트 대상이다.
            ("SM_WoodFromWall", 21f, 9f, 45f, 0f, 0.05f, 1.3f),
            ("SM_WoodenAngle_B", 21f, 20f, 130f, 0f, 0.01f, 0.8f),
            ("SM_WoodenBars", 27f, 31f, 30f, 0f, 0.06f, 0.6f),
            ("SM_FenceStoneSingleS", 19.58f, 27.79f, 50f, 90f, 0.29f, 1f),
        };

        for (int i = 0; i < laneWreck.Length; i++)
        {
            (string prefab, float x, float z, float yaw, float roll, float lift, float scale) =
                laneWreck[i];
            plan.Props.Add(new PropPlacement(
                $"LaneWreck_{i:00}", prefab, new Vector3(x, lift * scale, z),
                new Vector3(0f, yaw, roll), Vector3.one * scale));
        }

        // ⑧ 등불 — <b>동선의 마디마다 하나씩</b>이다(스테이지 1 과 같은 규칙). 성문 안쪽 ·
        //    서쪽 마당 · 우물 광장 · 띠 동단 · 동쪽 마당, 그리고 내성 문 좌우를 문설주처럼
        //    짝으로 세워 <b>지나갈 자리</b>를 가리킨다.
        plan.Props.Add(new PropPlacement("Lantern_Gate", "SM_MedievalLanternBase",
            new Vector3(-25f, 0f, -34f)));
        plan.Props.Add(new PropPlacement("Lantern_WestYard", "SM_MedievalLanternBase",
            new Vector3(-29f, 0f, -12f)));
        plan.Props.Add(new PropPlacement("Lantern_Well", "SM_MedievalLanternBase",
            new Vector3(-4f, 0f, -4f)));
        plan.Props.Add(new PropPlacement("Lantern_BandEast", "SM_MedievalLanternBase",
            new Vector3(12f, 0f, -5f)));
        plan.Props.Add(new PropPlacement("Lantern_EastYard", "SM_MedievalLanternBase",
            new Vector3(29f, 0f, 10f)));
        plan.Props.Add(new PropPlacement("Lantern_KeepGateWest", "SM_MedievalLanternBase",
            new Vector3(20.5f, 0f, 31f)));
        plan.Props.Add(new PropPlacement("Lantern_KeepGateEast", "SM_MedievalLanternBase",
            new Vector3(26f, 0f, 31f)));

        // ⑧-b 화로(바닥) — 등불이 닿지 않는 구간을 메운다. <b>동선 위에는 등불이 이미
        //      마디마다 있으므로</b>, 화로는 그 사이(다리의 중간)와 <b>담 안 마당</b>을 맡는다.
        //      마당은 갈 수 없는 곳이지만 어두운 채로 두면 담 너머가 검은 구멍이 된다.
        plan.Props.Add(new PropPlacement("Brazier_01", "SM_bowlwfire",
            new Vector3(-23f, 0f, -25f)));
        plan.Props.Add(new PropPlacement("Brazier_02", "SM_bowlwfire",
            new Vector3(-18f, 0f, -4f)));
        plan.Props.Add(new PropPlacement("Brazier_03", "SM_bowlwfire",
            new Vector3(6f, 0f, -6f)));
        plan.Props.Add(new PropPlacement("Brazier_04", "SM_bowlwfire",
            new Vector3(20f, 0f, 9f)));
        plan.Props.Add(new PropPlacement("Brazier_05", "SM_bowlwfire",
            new Vector3(27f, 0f, 19f)));
        //      <b><c>Brazier_06</c>(8, −30)·<c>Brazier_08</c>(−8, 28)은 걷어냈다</b>(백포트
        //      2026-08-09). <b>번호는 당기지 않는다</b> — 씬 오브젝트 이름이 곧 데이터 한
        //      줄이라, 당기면 다음 백포트 리포트가 엉뚱한 줄을 가리킨다.
        plan.Props.Add(new PropPlacement("Brazier_07", "SM_bowlwfire",
            new Vector3(24f, 0f, -12f)));
        plan.Props.Add(new PropPlacement("Brazier_09", "SM_bowlwfire",
            new Vector3(-24f, 0f, 12f)));

        // ⑧-c <b>벽 횃불은 전부 걷어냈다</b>(<c>WallTorch_01</c>~<c>WallTorch_06</c>, 백포트
        //      2026-08-09). 북쪽 성벽(z 36)·서쪽 성벽(x −32) 안쪽 면 2.3m 에 걸려 있던
        //      여섯이다. 같은 날 스테이지 3 에서는 같은 프리팹의 벽 횃불이 <b>지워진 것이
        //      아니라 전부 yaw +90 으로 돌아갔다</b> — 벽면 규약이 어긋나 있다는 신호라,
        //      여기에 다시 달 때는 그 각도를 먼저 맞춘다(<see cref="AddWallTorches"/>).

        // ⑨ <b>마당 바닥 — 이 맵에서 가장 큰 몫이다.</b>
        //
        //    갈 수 없는 마당 둘이 2400m²(맵 면적의 2/3)인데, 위 ⑤·⑥ 이 손으로 놓은 것은
        //    열 몇 개뿐이다. 나머지는 여기서 흩는다 — 자리마다 높이 상한을 재므로
        //    (<see cref="AddCourtyardWreck"/>) <b>동선에 가까울수록 낮아지는 쐐기</b>가
        //    저절로 생기고, 그래서 담 너머가 가득 차 있는데도 아무도 안 가린다.
        //
        //    <b>맨 마지막에 부른다.</b> 위에서 놓은 것을 전부 알아야 겹치지 않는다 —
        //    스테이지 1 이 <see cref="AddGroundLitter"/> 를 둘레까지 다 채운 뒤 부르는 것과
        //    같은 이유다.
        //
        //    ---- <b>밀도를 두 단으로 나눈다</b> ----
        //
        //    카메라는 플레이어에게서 서·북으로 16.5m, 동·남으로 12.2m 까지의 지면만 담는다
        //    (<c>CameraGroundReach</c>). 그래서 마당 중 <b>실제로 화면에 드는 것은 동선을
        //    마주보는 두 변의 띠</b>뿐이다 — 창고 마당은 서쪽·북쪽, 마구간 마당은 남쪽·동쪽의
        //    ㄱ자다. 그 띠는 2.2m 격자로 촘촘히 채우고, 그 너머는 4.0m 로 성기게 둬
        //    <b>실루엣만</b> 남긴다. 비우지 않는 이유는 창 비율이나 카메라가 바뀌면 드러나기
        //    때문이고, 촘촘히 채우지 않는 이유는 <b>안 보이는 곳의 tris 는 순손실</b>이라서다.
        //    ---- <b>담 바로 뒤 한 줄이 먼저다</b> ----
        //
        //    첫 판에서 마당을 다 채우고도 동선에서는 여전히 빈 땅으로 보였다(렌더 확인).
        //    원인은 <b>밀도가 아니라 높이</b>였다 — 담이 1.2m 인데 그 뒤에 깔린 것이 1m 안팎
        //    이라, 걸으면서 보는 화면에는 <b>담 윗선 위로 아무것도 올라오지 않았다.</b>
        //
        //    가림 상한은 담 뒤 2m 만 들어가도 3.6m 로 열린다(<see cref="MaxPropHeight"/>).
        //    그 여유를 실제로 쓰려면 무게대로 뽑으면 안 되므로, 담에 붙은 줄에만
        //    <c>minHeight</c> 를 걸어 <b>서 있는 것</b>이 뽑히게 한다. 마구간 마당은 상한이
        //    아예 없으므로 더 높게 요구한다.
        //    <b>흔드는 폭은 칸 반쪽에 가깝게 준다</b>(2.4 칸에 ±1.15). 0.7 로 두면 격자가
        //    그대로 비쳐 <b>줄 맞춰 세운 것</b>으로 보였다 — 겹침은 <c>TooCrowded</c> 가 막으므로
        //    크게 흔들수록 자리가 유기적으로 흩어진다. 아래 마당 흩뿌리기도 같은 값이다.
        //    <b>서쪽 끝은 담을 따라간다</b> — 창고 담이 x −18 로 오면서 마당 안쪽 면이
        //    −15.5 가 됐다. 예전 값(−11)을 두면 새 담 안쪽 4.5m 가 맨바닥으로 남는다.
        AddCourtyardWreck(plan, "StoreFrontRow",
            Rect.MinMaxRect(-15f, -15f, 31f, -10f), 2.4f, 1.15f, layout, bodies, reachable, 1.4f);
        //    서쪽 줄만 <b>2.2m 를 요구한다</b> — 그 담 너머가 <b>시작 화면의 오른쪽 절반</b>
        //    이라 이 맵의 첫인상을 혼자 진다. 상한이 3.6~9.0m 라 여유가 있다.
        //
        //    <b>이 하한이 "선 것만 뽑히는" 원인의 절반이다</b> — 눕힌 자세는 높이가
        //    1.5~1.9m 라 2.2m 문턱에서 통째로 탈락한다. 낮추면 눕힌 것이 섞이지만 담 너머
        //    실루엣이 함께 낮아지므로, <b>여기서는 낮추지 않고</b> 손으로 눕힌 낱개를
        //    <see cref="Stage2HandPlaced"/> 로 덮어쓴다. 그쪽은 문턱을 거치지 않는다.
        AddCourtyardWreck(plan, "StoreFrontRowWest",
            Rect.MinMaxRect(-15f, -37f, -10f, -15f), 2.4f, 1.15f, layout, bodies, reachable, 2.2f);
        AddCourtyardWreck(plan, "StableFrontRow",
            Rect.MinMaxRect(-31f, 10f, 16f, 15f), 2.4f, 1.15f, layout, bodies, reachable, 2.4f);
        AddCourtyardWreck(plan, "StableFrontRowEast",
            Rect.MinMaxRect(11f, 15f, 16f, 35f), 2.4f, 1.15f, layout, bodies, reachable, 2.4f);

        //    ---- 그 뒤를 메운다 ----
        AddCourtyardWreck(plan, "StoreWreckWest",
            Rect.MinMaxRect(-15f, -37f, -6f, -10f), 2.2f, 1.05f, layout, bodies, reachable);
        AddCourtyardWreck(plan, "StoreWreckNorth",
            Rect.MinMaxRect(-2f, -21f, 31f, -10f), 2.2f, 1.05f, layout, bodies, reachable);
        AddCourtyardWreck(plan, "StoreWreckDeep",
            Rect.MinMaxRect(-2f, -37f, 31f, -21f), 4f, 1.9f, layout, bodies, reachable);

        AddCourtyardWreck(plan, "StableWreckSouth",
            Rect.MinMaxRect(-31f, 10f, 11f, 22f), 2.2f, 1.05f, layout, bodies, reachable);
        AddCourtyardWreck(plan, "StableWreckEast",
            Rect.MinMaxRect(-2f, 22f, 16f, 35f), 2.2f, 1.05f, layout, bodies, reachable);
        AddCourtyardWreck(plan, "StableWreckDeep",
            Rect.MinMaxRect(-31f, 22f, -2f, 35f), 4f, 1.9f, layout, bodies, reachable);

        // <b>바위 무리 둘(<c>Rock_StoreYard</c>·<c>Rock_StableYard</c>)은 걷어냈다.</b>
        // <c>SM_Rock9</c> 는 스테이지 1 둘레 능선의 메시다 — 성벽 <b>안</b>에 같은 것을 두면
        // 무너진 석축이 아니라 <b>들판의 바위</b>로 읽힌다(스테이지 1 이 잔해 표에서 이 메시를
        // 버린 것과 같은 이유). 그 부피는 이제 부러진 석주·기둥 밑동이 맡는다.

        // 손편집 덮어쓰기(<see cref="ApplyStage2HandPlaced"/>)는 여기가 아니라
        // <see cref="Build"/> 맨 끝에서 한다 — 덮어쓸 조각의 절반이 그 뒤에 생긴다.

        return plan;
    }

    /// <summary>
    /// 스테이지 1 에서 사람이 씬에서 <b>옆으로 민 덤불</b>(백포트 2026-08-09). 야영지 화로
    /// 둘(<c>Brazier_01</c>·<c>02</c>)이 라이트맵에 맞춰 z −28.3 으로 내려오면서 그 자리를
    /// 물고 있던 넷을 비켰다.
    ///
    /// <para><b>위치만 갖는다</b> — <see cref="Stage3HandPlaced"/> 와 달리 yaw·크기는 표에
    /// 굳히지 않고 생성값을 그대로 쓴다. 덤불의 각도와 크기는 <see cref="AddGroundBand"/> 가
    /// 흩뿌린 값이라, 여기 적어 두면 흩뿌리기를 손볼 때 이 넷만 <b>낡은 값에 묶인다.</b>
    /// 사람이 옮긴 것도 자리뿐이다.</para>
    ///
    /// <para><b>명시 <c>Props.Add</c> 로 옮기지 않는 이유</b>는 무리에서 <b>일부만</b>
    /// 손댔기 때문이다(<c>_Fill_17</c>·<c>_Fill_13</c> 은 수십 개 중 하나다) — 무리를 통째로
    /// 명시로 옮기려면 손대지 않은 형제 전부의 값을 지어내야 한다.</para>
    ///
    /// <para><b>프리팹이 다르면 건너뛴다</b> — <see cref="Stage2HandPlaced"/> 와 같은 가드다.</para>
    /// </summary>
    static readonly (string Name, string Prefab, Vector3 Position)[] Stage1HandPlaced =
    {
        ("Thicket_CampBayEast_1_Edge_00", "SM_Weed", new Vector3(9.074f, 0f, -26.694f)),
        ("Thicket_CampBayEast_1_Fill_00", "SM_Weed", new Vector3(7.723f, 0f, -30.236f)),
        ("Thicket_CampBayEast_2_Fill_13", "SM_Weed", new Vector3(6.71f, 0f, -31.68f)),
        ("Thicket_CampBayWest_2_Fill_17", "SM_Grass22", new Vector3(-6.089f, 0f, -29.272f)),
    };

    static void ApplyStage1HandPlaced(DressingPlan plan)
    {
        for (int i = 0; i < plan.Props.Count; i++)
        {
            PropPlacement prop = plan.Props[i];
            foreach ((string name, string prefab, Vector3 position) in Stage1HandPlaced)
            {
                if (prop.Name != name)
                    continue;

                // 표가 낡았다 — 같은 이름에 다른 조각이 왔으면 손대지 않는다.
                if (prop.Prefab != prefab)
                    break;

                plan.Props[i] = new PropPlacement(
                    prop.Name, prop.Prefab, position, prop.Euler, prop.Scale);
                break;
            }
        }
    }

    /// <summary>
    /// <b>사람이 씬에서 손으로 잡은 자리</b>(백포트, 2026-08-06). 절차 생성기가 만든 조각을
    /// <b>이름으로 찾아 값만 갈아 끼운다.</b>
    ///
    /// <para><b>왜 명시 <c>Props.Add</c> 로 옮기지 않는가.</b> 이 조각들은
    /// <see cref="AddCourtyardWreck"/> · <see cref="AddGroundBand"/> · <see cref="AddLowWall"/>
    /// 가 격자·겹침회피·높이상한을 계산해 만든 것이다. 같은 자리를 <c>Props.Add</c> 로
    /// 따로 넣으면 <b>생성기가 멈추지 않는다</b> — 오히려 기존 <c>plan.Props</c> 를 피해
    /// 놓으므로 그 자리를 비켜 <b>하나를 더</b> 만들고, 이름까지 겹친다. 생성이 끝난 뒤
    /// 덮어쓰면 개수도 이름도 그대로다.</para>
    ///
    /// <para><b>프리팹이 다르면 건너뛴다.</b> 어휘나 격자를 고치면 같은 이름이 다른 조각을
    /// 가리킬 수 있는데, 그때 좌표만 덮어쓰면 엉뚱한 것이 엉뚱한 자리에 선다. 이 표는
    /// <b>그 편집이 유효한 동안만</b> 듣고, 어긋나면 조용히 물러난다 — 그래서 표가 낡아도
    /// 씬이 깨지지 않는다.</para>
    ///
    /// <para>크기는 손대지 않는다(생성값 유지). 사람이 옮긴 것은 자리와 자세뿐이다.</para>
    /// </summary>
    static readonly (string Name, string Prefab, Vector3 Position, Vector3 Euler)[]
        Stage2HandPlaced =
    {
        // 창고 마당 앞줄 — 버팀기둥을 눕히고 석주를 세웠다
        ("StoreFrontRow_012", "SM_CastleWallSupport2",
            new Vector3(19.415f, 0.71f, -13.235f), new Vector3(8.741f, 147.856f, 75.075f)),
        ("StoreFrontRow_015", "SM_CastleWallSupport",
            new Vector3(-14.436f, 0.61f, -10.386f), new Vector3(51.916f, 67.696f, 331.902f)),
        ("StoreFrontRow_016", "SM_StoneBridgeColumns",
            new Vector3(-14.62f, 0f, -13.55f), new Vector3(358.85f, 357.026f, 355.476f)),
        ("StoreFrontRow_018", "SM_StoneBridgeColumns",
            new Vector3(7.756f, 0.34f, -11.095f), new Vector3(345.378f, 78.29f, 355.217f)),
        ("StoreFrontRow_022", "SM_CastleWallSupport",
            new Vector3(26.1f, 0.61f, -14.76f), new Vector3(6.563f, 83.844f, 84.743f)),
        ("StoreFrontRowWest_003", "SM_CastleWallSupport3",
            new Vector3(-3.34f, 0.76f, -34.7f), new Vector3(0.81f, 5.356f, 77.276f)),
        ("StoreFrontRowWest_007", "SM_CastleWallSupport",
            new Vector3(-14.01f, 0.61f, -23.82f), new Vector3(298.72f, 317.972f, 32.899f)),
        ("StoreFrontRowWest_011", "SM_CastleWallSupport",
            new Vector3(-13.872f, 0.61f, -17.178f), new Vector3(3.579f, 278.671f, 26.743f)),

        // 마구간 마당 앞줄
        ("StableFrontRow_006", "SM_CastleWallSupport",
            new Vector3(-6.74f, 0.61f, 10.16f), new Vector3(359.639f, 172.719f, 51.492f)),
        ("StableFrontRow_009", "SM_CastleWallSupport",
            new Vector3(1.599f, 0.61f, 10.64f), new Vector3(0.74f, 175.362f, 84.353f)),
        ("StableFrontRow_011", "SM_CastleWallSupport",
            new Vector3(11.231f, 0.58f, 10.775f), new Vector3(1.753f, 79.499f, 49.378f)),
        ("StableFrontRow_012", "SM_CastleWallSupport",
            new Vector3(15.685f, 0.58f, 11.322f), new Vector3(0.937f, 197.452f, 270.643f)),
        ("StableFrontRow_016", "SM_CastleWallSupport",
            new Vector3(-7.81f, 0.61f, 12.18f), new Vector3(0.389f, 43.208f, 49.439f)),
        ("StableFrontRow_019", "SM_CastleWallSupport",
            new Vector3(13.07f, 0.58f, 13.29f), new Vector3(359.994f, 78.778f, 51.136f)),
        ("StableFrontRowEast_000", "SM_CastleWallSupport",
            new Vector3(15.31f, 0.61f, 13.67f), new Vector3(357.174f, 93.364f, 87.913f)),
        ("StableFrontRowEast_003", "SM_CastleWallSupport",
            new Vector3(14.743f, 0.61f, 20.207f), new Vector3(358.937f, 84.597f, 50.59f)),
        ("StableWreckSouth_009", "SM_FenceStoneSingleS",
            new Vector3(9.16f, 0.29f, 11.17f), new Vector3(357.874f, 345.541f, 88.734f)),

        // 담에서 굴러 나온 조각
        ("LowWall_StableYardSouth_24_Fallen_0", "SM_FenceStoneSingleS",
            new Vector3(9.61f, 0.25f, 9.84f), new Vector3(4.561f, 106.58f, 89.035f)),

        // 성벽 안쪽 잔해 띠
        ("Debris_WestWallDebris_Fill_04", "SM_CastleWallSupport4",
            new Vector3(-28.51f, 0.07f, -22.45f), new Vector3(8.133f, 135.357f, 81.439f)),
        ("Debris_WestWallDebris_Fill_05", "SM_CastleWall",
            new Vector3(-28.23f, 0.05f, -28.84f), new Vector3(7.426f, 254.63f, 357.833f)),
        ("Debris_WestWallDebris_Fill_07", "SM_CastleWallSupport",
            new Vector3(-18.97f, 0.07f, -23.72f), new Vector3(2.876f, 135.949f, 81.471f)),
        ("Debris_WestWallDebris_Fill_15", "SM_CastleWall",
            new Vector3(-19.28f, 0.05f, -20.7f), new Vector3(3.942f, 146.963f, 11.889f)),
        ("Debris_EastWallDebris_Fill_25", "SM_CastleWall",
            new Vector3(29.98f, 0.05f, -2.08f), new Vector3(4.219f, 310.952f, 358.207f)),
        ("Debris_BandSouthDebris_Fill_26", "SM_crate",
            new Vector3(22.426f, 0.1f, -3.921f), new Vector3(358.868f, 298.729f, 354.349f)),
        ("Debris_BandNorthDebris_Edge_18", "SM_CastleWall",
            new Vector3(-12.42f, 0.05f, 5.02f), new Vector3(9.963f, 345.319f, 2.473f)),
    };

    /// <summary>
    /// 사람이 씬에서 <b>지운</b> 조각. 생성기는 매번 다시 만들므로 여기서 걷어낸다 —
    /// 지우는 것도 백포트 대상이다(리포트의 "데이터에는 있으나 씬에 없습니다").
    /// </summary>
    static readonly string[] Stage2HandRemoved =
    {
        "Debris_EastWallDebris_Fill_07",

        // 2026-08-09 백포트 — 마당 잔해 셋
        "StableFrontRow_003",
        "StoreWreckDeep_000",
        "StableWreckSouth_014",
    };

    static void ApplyStage2HandPlaced(DressingPlan plan)
    {
        for (int i = 0; i < plan.Props.Count; i++)
        {
            PropPlacement prop = plan.Props[i];
            foreach ((string name, string prefab, Vector3 position, Vector3 euler)
                in Stage2HandPlaced)
            {
                if (prop.Name != name)
                    continue;

                // 표가 낡았다 — 같은 이름에 다른 조각이 왔으면 손대지 않는다.
                if (prop.Prefab != prefab)
                    break;

                plan.Props[i] = new PropPlacement(
                    prop.Name, prop.Prefab, position, euler, prop.Scale);
                break;
            }
        }

        foreach (string name in Stage2HandRemoved)
            plan.Props.RemoveAll(prop => prop.Name == name);
    }

    /// <summary>
    /// 스테이지 3 에서 사람이 씬에서 <b>지운</b> 잔해 조각(2026-08-06 백포트). 잔해 띠는
    /// <see cref="AddGroundBand"/> 가 매번 다시 만들므로 여기서 이름으로 걷어낸다 —
    /// 지우는 것도 백포트 대상이다(리포트의 "데이터에는 있으나 씬에 없습니다").
    ///
    /// <para><b>31개가 거의 전부 경계벽에서 1m 안쪽에 있었다</b>(대회랑 북띠 z −8.5~−9.2 ·
    /// 벽은 z −8, 보스 홀 북띠 z 43.4~43.8 · 벽은 z 44, 석관실 동띠 x −9.2~−10.1 · 벽은
    /// x −9). 눕힌 조각이 2.5m 안팎이라 벽면을 뚫고 나오는 것들이다. <b>상자 밖으로 나간
    /// 것은 6개뿐이라</b>(최대 0.99m) 띠 자체의 결함은 아니고, 띠를 벽에서 띄우면 이번엔
    /// 벽 밑동이 비어 "두른 선"이 끊긴다 — 그래서 자리를 고치지 않고 이 목록으로 뺀다.</para>
    ///
    /// <para><b>프리팹을 함께 적어 두는 이유</b>는 이 목록이 <b>생성 순번</b>에 걸려 있기
    /// 때문이다. 띠의 크기·자리를 고치면 같은 이름에 다른 조각이 오는데, 그때 이름만 보고
    /// 지우면 <b>엉뚱한 조각이 조용히 사라진다.</b> 프리팹이 다르면 목록이 낡은 것이므로
    /// 건너뛴다 — <see cref="ApplyStage2HandPlaced"/> 의 덮어쓰기 표가 쓰는 것과 같은 가드다.</para>
    /// </summary>
    static readonly (string Name, string Prefab)[] Stage3HandRemoved =
    {
        ("Debris_GateRuinW_Fill_00", "SM_CastleWallSupport"),
        ("Debris_GateRuinW_Fill_02", "SM_StoneBridgeColumns"),
        ("Debris_CloisterRuinN_Edge_19", "SM_StoneBridgeColumns"),
        ("Debris_CloisterRuinN_Fill_01", "SM_StoneBridgeColumns"),
        ("Debris_CloisterRuinN_Fill_07", "SM_CastleWallSupport"),
        ("Debris_CloisterRuinS_Edge_01", "SM_StoneBridgeColumns"),
        ("Debris_CloisterRuinS_Fill_19", "SM_StoneBridgeColumns"),
        ("Debris_CloisterRuinS_Fill_23", "SM_CastleWallSupport2"),
        ("Debris_CloisterRuinSE_Fill_03", "SM_FenceStoneSingleS"),
        ("Debris_CornerRuinNW_Fill_04", "SM_StoneBridgeColumns"),
        ("Debris_CornerRuinNE_Edge_04", "SM_CastleWall"),
        ("Debris_TombRuinSW_Fill_01", "SM_StoneBridgeColumns"),
        ("Debris_TombRuinSW_Fill_02", "SM_BridgeCol"),
        ("Debris_TombRuinSE_Edge_00", "SM_CastleWallSupport3"),
        ("Debris_TombRuinE_Edge_05", "SM_CastleWallSupport"),
        ("Debris_TombRuinE_Fill_02", "SM_CastleWallSupport4"),
        ("Debris_TombRuinE_Fill_03", "SM_CastleWall"),
        ("Debris_TombRuinNE_Edge_05", "SM_StoneBridgeColumns"),
        ("Debris_ChapelRuinSE_Fill_01", "SM_CastleWall"),
        ("Debris_ChapelRuinSE_Fill_03", "SM_CastleWallSupport"),
        ("Debris_ChapelRuinNE_Fill_07", "SM_CastleWallSupport4"),
        ("Debris_BossRuinS_Edge_04", "SM_CastleWallSupport"),
        ("Debris_BossRuinS_Edge_14", "SM_CastleWallSupport3"),
        ("Debris_BossRuinS_Fill_02", "SM_CastleWall"),
        ("Debris_BossRuinSW_Edge_00", "SM_CastleWallSupport4"),
        ("Debris_BossRuinSW_Fill_01", "SM_CastleWall"),
        ("Debris_BossRuinE_Fill_13", "SM_CastleWall"),
        ("Debris_BossRuinE_Fill_21", "SM_CastleWall"),
        ("Debris_BossRuinNW_Edge_05", "SM_CastleWallSupport3"),
        ("Debris_BossRuinNW_Fill_01", "SM_CastleWallSupport2"),
        ("Debris_BossRuinNE_Edge_09", "SM_FenceStoneS"),
    };

    static void ApplyStage3HandRemoved(DressingPlan plan)
    {
        foreach ((string name, string prefab) in Stage3HandRemoved)
            plan.Props.RemoveAll(prop => prop.Name == name && prop.Prefab == prefab);
    }

    /// <summary>
    /// 스테이지 3 에서 사람이 씬에서 <b>옮긴 횃불</b>(백포트 2026-08-09). 자리와 yaw 만
    /// 갈아 끼운다 — 크기는 생성값 그대로다.
    ///
    /// <para><b>왜 명시 <c>Props.Add</c> 로 옮기지 않는가.</b> 보스 홀 여덟(<c>Torch_Boss00</c>~
    /// <c>07</c>) 중 <b>여섯만</b> 손댔다. <see cref="AddBossHallTorches"/> 를 지우고 명시로
    /// 옮기려면 손대지 않은 <c>Torch_Boss05</c>·<c>06</c> 의 값을 리포트 없이 <b>지어내야
    /// 한다.</b> 생성은 그대로 두고 뒤에서 덮어쓰면 개수도 이름도 순서도 그대로다 —
    /// <see cref="Stage2HandPlaced"/> 가 같은 이유로 쓰는 방식이고, 벽 횃불 열여섯도 한 가지
    /// 방식으로 묶기 위해 여기에 함께 둔다.</para>
    ///
    /// <para><b>벽 횃불 열여섯이 예외 없이 yaw +90 이다</b>(북벽 180 → 270 · 서벽 90 → 180,
    /// <c>Torch_Gate_01</c> 만 285). <see cref="AddWallTorches"/> 의 벽면 규약이 90° 어긋나
    /// 있다는 뜻인데, <b>위치는 손드래그 raw float 이라 규칙으로 접히지 않아</b>(같은 북벽에서
    /// z −8.219 ~ −8.259) 여기에는 값 그대로 적는다. 규약을 고치는 것은 별건이다.</para>
    ///
    /// <para><b>프리팹이 다르면 건너뛴다</b> — <see cref="Stage2HandPlaced"/> 와 같은 가드다.</para>
    /// </summary>
    static readonly (string Name, string Prefab, Vector3 Position, float Yaw)[]
        Stage3HandPlaced =
    {
        // 북벽 — 성문 · 대회랑 · 모퉁이
        ("Torch_Gate_00", "SM_CastleTorch1", new Vector3(28f, 2.6f, -8.23f), 270f),
        ("Torch_Gate_01", "SM_CastleTorch1", new Vector3(36f, 2.6f, -8.246f), 285f),
        ("Torch_Cloister_00", "SM_CastleTorch1", new Vector3(2f, 2.6f, -8.259f), 270f),
        ("Torch_Cloister_01", "SM_CastleTorch1", new Vector3(11.208f, 2.6f, -8.219f), 270f),
        ("Torch_Corner_00", "SM_CastleTorch1", new Vector3(-24f, 2.6f, -8.236f), 270f),
        ("Torch_Corner_01", "SM_CastleTorch1", new Vector3(-12f, 2.6f, -8.254f), 270f),

        // 북벽 — 석관실 · 예배당
        ("Torch_Tomb_00", "SM_CastleTorch1", new Vector3(-24f, 2.6f, 15.782f), 270f),
        ("Torch_Tomb_01", "SM_CastleTorch1", new Vector3(-12f, 2.6f, 15.782f), 270f),
        ("Torch_Chapel_00", "SM_CastleTorch1", new Vector3(-22.137f, 2.6f, 39.757f), 270f),
        ("Torch_Chapel_01", "SM_CastleTorch1", new Vector3(-14.1f, 2.6f, 39.585f), 270f),

        // 서벽
        ("Torch_CornerW_00", "SM_CastleTorch1", new Vector3(-26.756f, 2.6f, -13.591f), 180f),
        ("Torch_CornerW_01", "SM_CastleTorch1", new Vector3(-26.724f, 2.6f, -22f), 180f),
        ("Torch_TombW_00", "SM_CastleTorch1", new Vector3(-26.742f, 2.6f, 3f), 180f),
        ("Torch_TombW_01", "SM_CastleTorch1", new Vector3(-26.779f, 2.6f, 11f), 180f),
        ("Torch_ChapelW_00", "SM_CastleTorch1", new Vector3(-26.751f, 2.6f, 25.58f), 180f),
        ("Torch_ChapelW_01", "SM_CastleTorch1", new Vector3(-26.724f, 2.6f, 36.647f), 180f),

        // 보스 홀 호 — 여덟 중 여섯(<c>05</c>·<c>06</c> 은 생성값 그대로)
        ("Torch_Boss00", "SM_CastleTorch1", new Vector3(-38f, 2.6f, 44.049f), 273.75f),
        ("Torch_Boss01", "SM_CastleTorch1", new Vector3(-44.036f, 2.6f, 45.452f), 281.25f),
        ("Torch_Boss02", "SM_CastleTorch1", new Vector3(-48.292f, 2.6f, 44.943f), 273.75f),
        ("Torch_Boss03", "SM_CastleTorch1", new Vector3(-53.571f, 2.6f, 42.479f), 266.25f),
        ("Torch_Boss04", "SM_CastleTorch1", new Vector3(-58.754f, 2.6f, 34.044f), 183.75f),
        ("Torch_Boss07", "SM_CastleTorch1", new Vector3(-58.755f, 2.6f, 27.809f), 176.25f),
    };

    static void ApplyStage3HandPlaced(DressingPlan plan)
    {
        for (int i = 0; i < plan.Props.Count; i++)
        {
            PropPlacement prop = plan.Props[i];
            foreach ((string name, string prefab, Vector3 position, float yaw)
                in Stage3HandPlaced)
            {
                if (prop.Name != name)
                    continue;

                // 표가 낡았다 — 같은 이름에 다른 조각이 왔으면 손대지 않는다.
                if (prop.Prefab != prefab)
                    break;

                plan.Props[i] = new PropPlacement(
                    prop.Name, prop.Prefab, position, yaw, prop.Scale);
                break;
            }
        }
    }

    // ---- 스테이지 3 — 본성 내부 -----------------------------------------------

    /// <summary>
    /// <b>지붕 아래.</b> 앞의 두 맵이 하늘 아래였다면 여기는 방 안이고, 프롭이 하는 일도
    /// 그만큼 달라진다 — 스테이지 1·2 는 <b>넓은 땅을 비어 보이지 않게</b> 채우는 것이
    /// 일이었지만, 여기서는 방이 18×18m 뿐이라 채울 것이 없다. 대신 <b>여기가 실내임을
    /// 말하는 것</b>이 일이다.
    ///
    /// <para><b>실외 어휘를 전부 걷어냈다.</b> 예전 이 맵에는 32m 짜리 배경 탑 넷 ·
    /// 천막 둘 · 목재더미 · 나무 울타리 · 바위 무리가 있었고, 그것들이 이 맵을 성 안이
    /// 아니라 <b>야적장</b>으로 읽히게 한 원인이었다(실측 — 네 지점을 게임 카메라로 찍어
    /// 확인했다). 하늘이 없는 방에 배경 탑을 세울 수 없고, 무덤방에 짐수레를 둘 수 없다.</para>
    ///
    /// <para><b>남는 것은 벽에 붙는 것들이다</b> — 횃불 · 배너 · 기둥. 방이 좁아 바닥에
    /// 놓을 자리가 없고, 카메라가 43° 로 내려다보므로 <b>벽면이 화면의 위쪽 절반</b>을
    /// 차지한다. 그 절반을 비워 두면 아무리 벽을 세워도 실내로 안 읽힌다.</para>
    ///
    /// <para><b>문 두 짝이 이 맵의 처음과 끝이다</b>(스테이지 2 와 같은 규약). 남벽의 성문은
    /// <b>스테이지 2 의 출구와 같은 프리팹·같은 각·같은 배너 두 장</b>이라 "방금 저 문으로
    /// 들어왔다"가 읽히고, 보스 홀 북벽의 문이 이 게임의 마지막 문이다.</para>
    /// </summary>
    static DressingPlan BuildStage3(
        BattleStageLayouts.Layout layout, List<Corridor> bodies)
    {
        DressingPlan plan = new();

        // ① 벽은 AddPerimeter 가 44 변 전부에 두른다 — 어느 변이든 같은 4.07m 실내 석벽
        //    (AddKeepWallRun 이 돌기둥을 두 단으로 쌓는다).

        // ② <b>성문 — 스테이지 2 의 출구가 여기 있다.</b> 같은 프리팹·같은 yaw(90°)·같은
        //    배너 두 장이라 실루엣이 그때와 같고, 플레이어는 그 문을 등지고 북을 본다.
        //    이 한 줄이 두 맵을 잇는다 — 스테이지 1→2 도 정확히 같은 방식이다.
        //
        //    <b>남벽은 원래 벽을 그리지 않는 변인데(카메라 쪽) 문만 예외다.</b> 9.2m 라
        //    자리를 잘못 잡으면 시작 화면을 통째로 덮는다.
        //
        //    <b>시작점의 남 7m · 서 2m 다 — 동쪽이 아니라 서쪽인 것이 핵심이다.</b>
        //    카메라가 플레이어의 <b>남동</b>에 있으므로(offset 9,12,−9) 문을 남동쪽에 두면
        //    카메라와 플레이어 사이에 정확히 들어와 정면으로 가린다. 처음에 동 3m 로 놓고
        //    찍었더니 아치가 화면의 60% 를 먹었다(실측). 서쪽으로 옮기면 같은 거리인데
        //    시선 밖이라 <b>화면 왼쪽 가장자리</b>에 걸릴 뿐이다 — 스테이지 2 의 성문이
        //    시작점 서 2m 에 있는 이유가 이것이고, 여기서는 그 관계를 그대로 옮겼다.
        plan.Props.Add(new PropPlacement(
            "Gate_Entry", "SM_Gate", new Vector3(29f, 0f, -32f), 90f));
        plan.Props.Add(new PropPlacement(
            "Gate_EntryBannerWest", "SM_Banner4", new Vector3(23f, 3.8f, -31f)));
        plan.Props.Add(new PropPlacement(
            "Gate_EntryBannerEast", "SM_Banner4", new Vector3(35f, 3.8f, -31f)));

        //    문 안쪽의 등불 한 쌍 — 시작 지점은 벽 횃불(북벽)에서 가장 먼 자리라 불빛이
        //    닿지 않는다. 도착한 순간 발밑이 어두우면 첫인상이 "안 보인다"가 된다.
        plan.Props.Add(new PropPlacement(
            "Lantern_EntryWest", "SM_MedievalLanternBase", new Vector3(25f, 0f, -29f)));
        plan.Props.Add(new PropPlacement(
            "Lantern_EntryEast", "SM_MedievalLanternBase", new Vector3(34f, 0f, -29f)));

        // ③ <b>본성 문 — 이 게임의 마지막 문.</b> 보스 홀 <b>서벽</b>에 서고 포탈이 그 앞
        //    1m 다. 자리는 데이터가 정한다(<c>BattleStageLayouts.BossHallGateAngle</c> —
        //    불기둥 틈 한가운데, 서벽인 이유는 <c>BossHallCenter</c> 주석). 서벽은 카메라
        //    반대편이라 9.2m 문을 그대로 세워도 아무것도 가리지 않는다 — 스테이지 2 가
        //    출구를 북벽에 둔 이유와 같다. yaw 0 은 통과 축이 동서인 값이다(북·남 벽의
        //    90 에 대응).
        //    <b>배너 두 장은 벽면 규약 그대로</b> — 경계선 안쪽 1.6m, 문 좌우 5.3m. 원의
        //    중심에서 14.4m 라 반지름 15 안이다. 남북 벽이 아니므로 yaw 90 으로 눕힌다.
        plan.Props.Add(new PropPlacement(
            "Gate_Keep", "SM_Gate", new Vector3(-61f, 0f, 31f), 0f));
        plan.Props.Add(new PropPlacement(
            "Gate_KeepBannerSouth", "SM_Banner4", new Vector3(-59.4f, 3.8f, 25.7f), 90f));
        plan.Props.Add(new PropPlacement(
            "Gate_KeepBannerNorth", "SM_Banner4", new Vector3(-59.4f, 3.8f, 36.3f), 90f));

        // ④ 예배당의 동상 — <b>제단(Cover_ChapelAltar) 위에 선다.</b> 이 맵의 유일한 큰
        //    단품이고, 방 북쪽 끝이라 플레이어에게서 언제나 <b>북</b>이다(= 절대 안 가린다).
        //    7.73m 를 그대로 쓸 수 있는 것이 그 덕이다.
        //    yaw 는 사람이 씬에서 잡았다(180 → 90, 백포트 2026-08-09).
        plan.Props.Add(new PropPlacement("Chapel_Statue", "SM_Statue7",
            new Vector3(-18f, 1.2f, 38f), 90f));

        // ⑤ 기둥 — 방이 "홀"로 읽히게 하는 요소다. 3.87m 라 남동 4.1m 안쪽을 가리므로
        //    <b>북·서 벽 앞에만</b> 세운다(플레이어에게서 늘 북서 = 안전). 프리팹이 Z 로
        //    길어(4.52m) 동서 벽 앞에서는 yaw 90 으로 눕힌다.
        //    <b>보스 홀의 기둥 둘은 뺐다.</b> 예전 자리(x −1.5)는 사각형 서벽 앞이었는데
        //    원에서는 반지름 13.5m 로 벽 밖이고, 원형 방의 수직 요소는 아래 불기둥이 맡는다.
        plan.Props.Add(new PropPlacement("Cloister_ColumnW", "SM_StoneBridgeColumns",
            new Vector3(2f, 0f, -9.8f), 90f));
        plan.Props.Add(new PropPlacement("Cloister_ColumnE", "SM_StoneBridgeColumns",
            new Vector3(11f, 0f, -9.8f), 90f));

        // ⑥ 벽 횃불 — <b>이 맵에서 프롭이 가장 많이 하는 일이다.</b> 태양광이 닿지 않으므로
        //    (BattleStageDressing 의 rendering layer) 화면의 밝은 점은 전부 여기서 나온다.
        //
        //    <b>북·서 벽에만 붙는다</b> — 남·동은 1.2m 턱이라 붙일 벽면이 없다. 경계선에서
        //    안쪽 0.6m 가 벽면이고(greybox 두께 1m 의 절반 + 여유), yaw 는 북벽 180 ·
        //    서벽 90 이다(스테이지 1·3 이 쓰던 값과 같다).
        //
        //    <b>여기서 나온 열여섯은 아래 <see cref="Stage3HandPlaced"/> 가 전부 덮어쓴다</b>
        //    (백포트 2026-08-09) — 사람이 씬에서 하나씩 옮기고 yaw 를 +90 했다. 그래서 이
        //    호출들의 좌표·각도는 <b>덮어쓰기 전의 자리</b>일 뿐이다. 규약 자체를 270/180 으로
        //    고치는 것은 별건으로 남겨 뒀다 — 위치는 손드래그 raw float 이라 규칙으로 못 접는다.
        AddWallTorches(plan, "Torch_Gate", true, -8.6f, new[] { 28f, 36f });
        AddWallTorches(plan, "Torch_Cloister", true, -8.6f, new[] { 2f, 11f });
        AddWallTorches(plan, "Torch_Corner", true, -8.6f, new[] { -24f, -12f });
        AddWallTorches(plan, "Torch_CornerW", false, -26.4f, new[] { -14f, -22f });
        AddWallTorches(plan, "Torch_Tomb", true, 15.4f, new[] { -24f, -12f });
        AddWallTorches(plan, "Torch_TombW", false, -26.4f, new[] { 3f, 11f });
        AddWallTorches(plan, "Torch_Chapel", true, 39.4f, new[] { -23f, -13f });
        // ⑤ 서벽은 문(z 28~34)이 뚫려 있어 남·북 벽 구간에만 붙인다.
        AddWallTorches(plan, "Torch_ChapelW", false, -26.4f, new[] { 25f, 37f });
        // 보스 홀은 원이라 축에 나란한 벽이 없다 — 호를 따라 두른다.
        AddBossHallTorches(plan);
        // <c>Torch_GateW_00</c>(서벽 x 22.6 / z −26)은 사람이 씬에서 지웠다 — 그 무리의
        // 유일한 멤버라 호출을 통째로 걷어낸다(백포트 2026-08-09).

        // ⑦ 화로 — 방마다 하나씩. 벽 횃불이 가장자리를 밝히므로 방 한복판이 어둠으로 남는데,
        //    전투가 벌어지는 자리가 바로 거기다. 0.64m 라 어디에 놓아도 가리지 않는 유일한
        //    높이대다.
        //
        //    <b>"가운데"에서 "출구 쪽으로 가장 멀리, 그러나 아직 화면 안"으로 옮겼다.</b>
        //    이 방들은 지나가는 곳이기도 한데 방 한복판의 불은 <b>어느 쪽으로 지나가는지</b>를
        //    말하지 않는다. 출구 쪽으로 밀면 같은 광원 하나가 전투 조명과 <b>디딤돌</b>을 겸한다.
        //
        //    <b>자리는 눈이 아니라 투영으로 잡았다.</b> 방마다 ① 진입 지점과 ② 방 중앙 두 곳
        //    모두에서 <c>WorldToViewportPoint</c> 가 화면 안(여유 0.04~0.93)이면서, 출구를 향한
        //    전진 거리가 최대인 격자점이다. 엄폐물에서 0.6m·배치 지점에서 2.0m 를 띄운다.
        //    <b>눈으로 고르면 반드시 너무 멀리 민다</b> — 처음에 ③ 을 북쪽 문 앞 (−20, −12) 로
        //    잡았는데, 진입 지점에서 재 보니 뷰포트 y 가 1.14 라 <b>화면 위로 벗어나 있었다.</b>
        //    (실측 2026-08-06). 방이 18m 인데 진행 방향으로 화면에 담기는 것은 그 절반뿐이다.
        //
        //    <b>⑤ 의 동상(북벽)을 밝히지 않는 이유가 이것의 뒷면이다</b> — 출구가 서쪽인 방에서
        //    가장 밝은 것이 북쪽이면 불이 <b>출구와 반대</b>를 가리킨다.
        plan.Props.Add(new PropPlacement("Brazier_Gate", "SM_bowlwfire",
            new Vector3(26f, 0f, -22.5f)));
        //    <c>Brazier_Cloister</c> 는 사람이 씬에서 옮겼다((3.5, −19) → (1.74, −17.57),
        //    백포트 2026-08-09).
        plan.Props.Add(new PropPlacement("Brazier_Cloister", "SM_bowlwfire",
            new Vector3(1.74f, 0f, -17.57f)));
        plan.Props.Add(new PropPlacement("Brazier_Corner", "SM_bowlwfire",
            new Vector3(-14f, 0f, -12.5f)));
        plan.Props.Add(new PropPlacement("Brazier_Tomb", "SM_bowlwfire",
            new Vector3(-17f, 0f, 8.5f)));
        plan.Props.Add(new PropPlacement("Brazier_Chapel", "SM_bowlwfire",
            new Vector3(-23.5f, 0f, 31.5f)));

        //    <b>⑥ 만 화로가 바닥에 없다.</b> 방 한복판은 보스가 서는 자리이고, 조명은
        //    아래 불기둥 여섯이 맡는다 — 이 방만 규칙이 다른 이유가 그것이다.
        AddBossHallFires(plan);

        // ⑧ 통로의 문설주 — 등불을 통로 <b>양옆</b>에 짝으로 세워 "지나갈 자리"를 가리킨다.
        //    방이 벽으로 닫혀 있어 다음 방이 안 보이므로, 어디가 문인지는 불이 말해야 한다.
        //    2.17m 라 통로를 지나는 동안에도 시선 아래다.
        //
        //    <b>짝을 통로 한가운데에서 "들어가는 쪽 입구"로 당겼다.</b> 예전에는 다섯 짝이 전부
        //    통로 중앙에 섰는데, 그러면 <b>들어온 문과 나갈 문이 똑같이 생기고</b> 방금 지나온
        //    쪽이 더 가까워 밝으므로 시선이 뒤로 끌린다(실측 2026-08-06 — ③ 모서리 방 화면에서
        //    가장 밝은 것이 ② 로 <b>돌아가는</b> 통로였다). 진행 방향 기준 <b>뒤 방 쪽</b> 입구에
        //    세워야 그 방에 서 있는 동안 나갈 문이 밝고 들어온 문의 불은 통로 안쪽으로 물러난다.
        //    광원 수는 그대로이고 좌표만 바뀐다.
        //
        //    <b>다만 이 등불이 방 안에서 하는 일을 과장하지 말 것 — 등불 자체는 방에서 안 보인다.</b>
        //    방 중앙에서 문까지 9m 이고 등불이 2.17m 라, 뷰포트 y 가 옮기기 전 1.13 · 옮긴 뒤에도
        //    1.04 다(실측). <b>화면 위로 벗어난다.</b> 2.5m 를 당겨도 프레임 안으로 못 들어온다 —
        //    <b>높이가 있는 것은 멀수록 화면 위로 밀리기 때문</b>이고, 이건 자리로 못 고친다.
        //
        //    <b>그래도 옮긴 값은 바닥에서 나온다.</b> 문 앞 <b>지면</b>은 방 중앙에서 뷰포트
        //    y ≈ 0.95 로 아슬하게 화면 안이고(②③④ 실측), 입구로 당긴 등불의 불빛 웅덩이가
        //    거기 깔린다. 화면에 남는 것은 등불이 아니라 <b>문턱에 깔린 빛</b>이다.
        //
        //    그래서 역할이 셋으로 갈린다: 잔해 띠가 문이 <b>어디</b> 있는지를 말하고
        //    (<c>BattleStageLayouts</c> 의 <c>CoverKind.Debris</c> 절), <b>화로</b>가 둘 중
        //    어느 쪽이 앞인지를 말하며(⑦ — 방에서 실제로 보이는 유일한 광원이다), 이 등불은
        //    <b>다가갔을 때</b> 문턱을 확인해 준다.
        AddGateLanterns(plan, "Lantern_GateCloister", new Vector2(21f, -19.5f), new Vector2(21f, -14.5f));
        AddGateLanterns(plan, "Lantern_CloisterCorner", new Vector2(-3.5f, -19.5f), new Vector2(-3.5f, -14.5f));
        AddGateLanterns(plan, "Lantern_CornerTomb", new Vector2(-20.5f, -7.5f), new Vector2(-15.5f, -7.5f));
        AddGateLanterns(plan, "Lantern_TombChapel", new Vector2(-20.5f, 16.5f), new Vector2(-15.5f, 16.5f));
        AddGateLanterns(plan, "Lantern_ChapelBoss", new Vector2(-27.5f, 28.5f), new Vector2(-27.5f, 33.5f));

        //    <b>보스 홀 쪽 문턱에도 한 짝을 더 세운다 — 여기만 짝이 둘이다.</b> 봉쇄가 일어나는
        //    자리라 <b>다가가는 동안</b> 문턱이 크게 밝아야 하고, 안쪽 짝이 방 쪽에서 그 문을
        //    되비춘다. <b>봉쇄 뒤에는 둘 다 없다</b> — 문턱 짝은 돌문 바깥이라 통로와 함께
        //    지워지고(<c>BossHallLockdown.Outside</c>), 안쪽 짝은 방 안의 주황 불이라 꺼진다
        //    (<c>BossHallLockdown.CacheDoused</c>). 그러니까 이 넷이 하는 일은 전부 봉쇄
        //    <b>전</b>에 있다.
        //    자리는 문 기준이다 — 문 중심 x −31.3(BossHallDoorCenter): 문턱 짝은 문
        //    바깥(동) 1.3m, 안쪽 짝은 문 안(서) 2.7m.
        AddGateLanterns(plan, "Lantern_BossThreshold", new Vector2(-30f, 28.6f), new Vector2(-30f, 33.4f));
        plan.Props.Add(new PropPlacement("Lantern_BossInnerS", "SM_MedievalLanternBase",
            new Vector3(-34f, 0f, 28.5f)));
        plan.Props.Add(new PropPlacement("Lantern_BossInnerN", "SM_MedievalLanternBase",
            new Vector3(-34f, 0f, 33.5f)));

        // ⑨ 배너 — 벽면의 위쪽 절반이 비므로 세로 요소를 걸어 리듬을 준다. 북벽은 yaw 0,
        //    서벽은 90 이다(프리팹이 X 로 넓고 Z 로 얇다).
        plan.Props.Add(new PropPlacement("Banner_Cloister", "SM_Banner4",
            new Vector3(7f, 3.8f, -8.5f)));
        plan.Props.Add(new PropPlacement("Banner_Corner", "SM_Banner4",
            new Vector3(-26.5f, 3.8f, -17f), 90f));
        plan.Props.Add(new PropPlacement("Banner_Tomb", "SM_Banner4",
            new Vector3(-26.5f, 3.8f, 7f), 90f));
        plan.Props.Add(new PropPlacement("Banner_ChapelWest", "SM_Banner4",
            new Vector3(-22f, 3.8f, 39.5f)));
        plan.Props.Add(new PropPlacement("Banner_ChapelEast", "SM_Banner4",
            new Vector3(-14f, 3.8f, 39.5f)));
        //    보스 홀 배너는 <b>원의 북·북서 벽면</b> 둘이다. 서벽(180°±20°)은 성문
        //    자리라 피했고, 90°·135° 는 횃불 자리(45°+22.5°k)의 정확히 사이라 겹치지
        //    않는다. yaw 는 벽면 접선에 맞춰 돌린다.
        AddBossHallBanner(plan, "Banner_BossN", 90f);
        AddBossHallBanner(plan, "Banner_BossNW", 135f);

        // ⑩ 문지기 홀의 짐 — <b>여기까지는 사람이 드나든다.</b> 성문 안쪽이 비어 있으면
        //    첫 방부터 무덤이 되어, 뒤의 다섯 방이 쌓을 것이 없어진다. 엄폐물 둘
        //    (Cover_GateCrates · Cover_GateArms)은 AddCoverPile 이 이미 채우므로 여기서는
        //    그 사이를 잇는 것만 놓는다.
        plan.Props.Add(new PropPlacement("Gate_Bags", "SM_LinenBags",
            new Vector3(37f, 0f, -28f), 30f));
        plan.Props.Add(new PropPlacement("Gate_Barrel", "SM_BarrelClosed",
            new Vector3(24f, 0f, -28f)));

        return plan;
    }

    /// <summary>
    /// ⑥ 보스 홀의 <b>원형 벽</b>에 횃불을 두른다.
    ///
    /// <para><see cref="AddWallTorches"/> 는 축에 나란한 벽 전용이라 원에는 못 쓴다.
    /// 규칙은 그대로 물려받는다 — <b>카메라를 보는 면에만 붙인다.</b> 안쪽 면이 카메라를
    /// 향하는 구간은 <c>sinθ &gt; cosθ</c> 인 곳, 즉 <b>45°~225°(북서쪽 절반)</b> 다.
    /// 그 밖(남동쪽 절반)에 붙이면 벽이 카메라를 등지고 있어 화면에 나오지 않는다.</para>
    ///
    /// <para>성문 자리(<see cref="BattleStageLayouts.BossHallGateAngle"/> ±
    /// <see cref="BattleStageLayouts.BossHallGateHalfAngle"/>°)는 비운다 — 정서(180°)는
    /// 이 호 안이라, 안 비우면 횃불이 성문 프리팹을 뚫고 선다.</para>
    /// </summary>
    static void AddBossHallTorches(DressingPlan plan)
    {
        const float faceInset = 0.6f;   // 경계선에서 안쪽으로 — AddWallTorches 와 같은 값
        const int count = 8;            // 45°~225° 를 8 등분한 자리

        float radius = BattleStageLayouts.BossHallRadius - faceInset;
        for (int i = 0; i < count; i++)
        {
            float degrees = 45f + 180f * (i + 0.5f) / count;
            if (Mathf.Abs(Mathf.DeltaAngle(degrees, BattleStageLayouts.BossHallGateAngle))
                <= BattleStageLayouts.BossHallGateHalfAngle)
                continue;

            float radians = degrees * Mathf.Deg2Rad;
            Vector2 outward = new(Mathf.Cos(radians), Mathf.Sin(radians));
            Vector2 spot = BattleStageLayouts.BossHallCenter + outward * radius;

            // 프롭이 바라볼 방향은 벽 안쪽 — 바깥 법선의 반대다.
            float yaw = Mathf.Atan2(-outward.x, -outward.y) * Mathf.Rad2Deg;

            plan.Props.Add(new PropPlacement(
                $"Torch_Boss{i:00}", "SM_CastleTorch1",
                new Vector3(spot.x, WallTorchHeight, spot.y), yaw));
        }
    }

    /// <summary>
    /// ⑥ 보스 홀의 <b>불기둥 여섯</b> — 받침 위에 화로를 올린 것이다.
    ///
    /// <para><b>왜 받침 위인가.</b> 화로(<c>SM_bowlwfire</c>)는 0.66m 라 광원이 거의 바닥에
    /// 붙어 있고, 그러면 <b>7m 떨어진 바닥을 못 밝힌다</b> — 입사각이 누워 <c>N·L</c> 이
    /// 0.1 아래로 떨어지기 때문이다. 예전 이 방의 화로 하나가 방 한복판만 겨우 밝히고
    /// 나머지가 어둠이던 이유가 그것이다. 받침(<c>SM_BridgeCol</c>, 윗면 1.20m)에 올리면
    /// 같은 거리에서 조도가 몇 배가 된다.</para>
    ///
    /// <para><b>자리는 <see cref="BattleStageLayouts.BossHallPedestal"/> 하나가 정한다</b> —
    /// 막는 <c>Cover</c> 도 같은 함수를 보므로 불이 엄폐물에서 어긋날 수 없다.</para>
    ///
    /// <para><b>봉쇄 뒤 방에 남는 불은 이 여섯뿐이다.</b> 이름이 <c>Soul_</c> 로 시작하는 것이
    /// 그 표식이고, 런타임이 그 이름으로 골라 라임으로 보간한다(<c>BossHallLockdown</c>).
    /// 같은 방의 벽 횃불·등불은 <b>꺼진다</b> — 접두사가 없으면 꺼지는 쪽이므로, 이 방에 불을
    /// 하나 더 놓을 때 <b>이름이 곧 "봉쇄 뒤에도 남길 것인가"의 답</b>이 된다.</para>
    ///
    /// <para>바뀌는 것은 <b>광원과 불꽃 둘 다</b>다. 불꽃은 텍스처가 주황이라 파티클 색만
    /// 라임으로 줘서는 곱한 결과가 주황으로 남으므로, 런타임이 렌더러 쪽에서 붉은 채널을
    /// 함께 눌러 준다(<c>BossHallLockdown.ApplySoulFlameTint</c>).</para>
    /// </summary>
    static void AddBossHallFires(DressingPlan plan)
    {
        const float pedestalTop = 1.2f;   // SM_BridgeCol 윗면 (높이 1.48 · pivot −0.28)

        for (int i = 0; i < BattleStageLayouts.BossHallPedestalCount; i++)
        {
            Vector2 spot = BattleStageLayouts.BossHallPedestal(i);
            plan.Props.Add(new PropPlacement(
                $"Boss_Pedestal{i}", "SM_BridgeCol", new Vector3(spot.x, 0f, spot.y)));
            plan.Props.Add(new PropPlacement(
                $"Soul_BossFire{i}", "SM_bowlwfire",
                new Vector3(spot.x, pedestalTop, spot.y)));
        }
    }

    /// <summary>
    /// 원형 벽면에 배너 한 장. <paramref name="degrees"/> 는 중심에서 본 방향이고,
    /// 배너는 <b>벽면에 붙어 안쪽을 본다</b>(프리팹이 X 로 넓고 Z 로 얇다 —
    /// <see cref="AddWallTorches"/> 와 같은 규약).
    /// </summary>
    static void AddBossHallBanner(DressingPlan plan, string name, float degrees)
    {
        const float faceInset = 0.7f;
        const float height = 3.8f;

        float radians = degrees * Mathf.Deg2Rad;
        Vector2 outward = new(Mathf.Cos(radians), Mathf.Sin(radians));
        Vector2 spot = BattleStageLayouts.BossHallCenter
            + outward * (BattleStageLayouts.BossHallRadius - faceInset);

        plan.Props.Add(new PropPlacement(
            name, "SM_Banner4",
            new Vector3(spot.x, height, spot.y),
            Mathf.Atan2(-outward.x, -outward.y) * Mathf.Rad2Deg));
    }

    /// <summary>
    /// 벽 횃불을 한 벽면에 등간격으로 붙인다. <b>북·서 벽 전용이다</b> — 남·동 벽도 같은
    /// 4.07m 로 서지만(<see cref="BattleStageLayouts.WallKind.KeepWall"/>) 그 안쪽 면은
    /// <b>카메라를 등지고</b> 있어, 거기 붙인 횃불은 화면에 나오지 않는다.
    /// </summary>
    /// <param name="northWall">
    /// 북벽인가(아니면 서벽). 벽면의 축과 yaw 가 여기서 갈린다 — 북벽은 <c>z</c> 가 고정이고
    /// 남쪽을 향해(180°) 붙으며, 서벽은 <c>x</c> 가 고정이고 동쪽을 향해(90°) 붙는다.
    /// </param>
    /// <param name="fixedAxis">고정된 좌표(북벽이면 z, 서벽이면 x). 벽면은 경계선에서 안쪽 0.6m 다.</param>
    /// <param name="along">벽을 따라가는 좌표들.</param>
    static void AddWallTorches(
        DressingPlan plan, string prefix, bool northWall, float fixedAxis, float[] along)
    {
        for (int i = 0; i < along.Length; i++)
        {
            Vector3 spot = northWall
                ? new Vector3(along[i], WallTorchHeight, fixedAxis)
                : new Vector3(fixedAxis, WallTorchHeight, along[i]);

            plan.Props.Add(new PropPlacement(
                $"{prefix}_{i:00}", "SM_CastleTorch1", spot, northWall ? 180f : 90f));
        }
    }

    /// <summary>벽 횃불이 붙는 높이. 4.07m 벽의 중간보다 조금 위라 불빛이 바닥까지 퍼진다.</summary>
    const float WallTorchHeight = 2.6f;

    /// <summary>통로 양옆에 등불을 짝으로 세워 <b>지나갈 자리</b>를 가리킨다.</summary>
    static void AddGateLanterns(DressingPlan plan, string prefix, Vector2 a, Vector2 b)
    {
        plan.Props.Add(new PropPlacement(
            prefix + "_A", "SM_MedievalLanternBase", new Vector3(a.x, 0f, a.y)));
        plan.Props.Add(new PropPlacement(
            prefix + "_B", "SM_MedievalLanternBase", new Vector3(b.x, 0f, b.y)));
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
    ///
    /// <para><b>Y 스케일은 언제나 1 이다.</b> 예전에는 스테이지 1 북쪽 벽만 1.5 로 키워
    /// 8.8m 로 세웠는데, 그 한 장 때문에 둘레 높이가 두 종류가 됐다. 목적지를 크게 보이게
    /// 하는 일은 <b>뒤에 세운 탑들</b>이 이미 하고 있으므로 벽은 한 높이로 둔다.</para>
    ///
    /// <para><b>짧으면 조용히 건너뛰지 않고 던진다.</b> 예전에는 건너뛰었고, 그래서 3m 짜리
    /// 변 두 개가 민짜 greybox 로 남아 있는데도 생성은 성공으로 끝났다. 레이아웃 검증
    /// (규칙 ⑨-a)이 먼저 잡지만, 모서리를 밀다가 짧아지는 경우는 여기서만 드러난다.</para>
    /// </summary>
    /// <param name="capStart">
    /// 이 끝에서 <b>어휘가 바뀌는가</b>(이웃이 능선·난간 등 다른 종류인가). 그렇다면 성벽이
    /// 거기서 끝나는 것이 보여야 하므로 <b>종단 기둥</b>을 세운다 — 없으면 14.2m 짜리 판이
    /// 허공에서 잘린 것으로 보인다. 실제 성벽도 끝나는 자리에는 탑이나 두꺼운 기둥이 선다.
    /// </param>
    /// <param name="capEnd">반대쪽 끝. 같은 이유다.</param>
    static void AddRampartRun(
        DressingPlan plan, string prefix, Vector2 a, Vector2 b,
        bool capStart = false, bool capEnd = false)
    {
        Vector2 delta = b - a;
        float length = delta.magnitude;
        if (length < BattleStageLayouts.MinRampartRun)
        {
            throw new System.InvalidOperationException(
                $"{prefix}: 밀어낸 뒤 길이가 {length:0.0}m 로 " +
                $"최소 {BattleStageLayouts.MinRampartRun}m 아래다. " +
                "이웃 변의 이격 차가 너무 커서 모서리가 변을 잡아먹었다 — " +
                "BattleStageLayouts 의 폴리곤을 고쳐라.");
        }

        Vector2 direction = delta / length;
        float yaw = Mathf.Atan2(direction.y, -direction.x) * Mathf.Rad2Deg;

        int count = Mathf.Max(1, Mathf.RoundToInt(length / CastleWallLength));
        float segment = length / count;
        float scaleX = segment / CastleWallLength;

        Vector2 inward = -new Vector2(direction.y, -direction.x);

        for (int i = 0; i < count; i++)
        {
            Vector2 point = a + direction * (segment * i);
            plan.Props.Add(new PropPlacement(
                $"{prefix}_{i:00}",
                "SM_CastleWall",
                new Vector3(point.x, 0f, point.y),
                yaw,
                new Vector3(scaleX, 1f, 1f)));

            // 이음매마다 버트레스를 세워 <b>판이 이어 붙은 자리를 가린다.</b> 같은 팩의
            // 성벽 부속이라 재질이 어긋나지 않고, 일정 간격으로 서면 긴 벽이 길이로
            // 읽힌다. 4.94m 라 이격을 지킨 자리에서는 절대 가리지 못한다(계산).
            //
            // <b>회전은 벽 yaw 그대로가 아니라 +180 이다</b>(예전에는 +90 이었다). 이 프리팹은
            // 평면이 1.35(로컬 X) × 1.50(로컬 Z) 라 <b>로컬 Z 가 튀어나오는 축</b>인데, +90 은
            // 그 긴 축을 <b>벽과 나란히</b> 눕혔다 — 버트레스는 벽에 직각으로 붙어야 벽을
            // 떠받치는 것으로 읽힌다(실측: 스테이지 1 Rampart_08 은 벽이 X 축인데 버트레스
            // 긴 축도 X 였다). 아래 종단 기둥도 같은 이유로 같은 값을 쓴다.
            if (i == 0)
                continue;

            Vector2 seam = point + inward * 0.5f;
            plan.Props.Add(new PropPlacement(
                $"{prefix}_Support_{i:00}",
                "SM_CastleWallSupport",
                new Vector3(seam.x, 0f, seam.y),
                yaw + 180f));
        }

        // 종단 기둥. 이음매 버트레스와 <b>같은 프리팹</b>을 쓰는 것이 중요하다 — 성벽 끝에
        // 다른 물건을 세우면 어휘가 하나 더 늘어난다. 벽 두께의 절반만큼 안으로 넣어
        // 기둥이 벽면에 <b>파묻히지 않고 걸치게</b> 한다.
        if (capStart)
        {
            Vector2 cap = a + inward * 0.5f;
            plan.Props.Add(new PropPlacement(
                $"{prefix}_Cap_Start", "SM_CastleWallSupport",
                new Vector3(cap.x, 0f, cap.y), yaw + 180f));
        }

        if (capEnd)
        {
            Vector2 cap = b + inward * 0.5f;
            plan.Props.Add(new PropPlacement(
                $"{prefix}_Cap_End", "SM_CastleWallSupport",
                new Vector3(cap.x, 0f, cap.y), yaw + 180f));
        }
    }

    /// <summary>
    /// <paramref name="a"/> 에서 <paramref name="b"/> 까지 <b>암반 능선</b>을 이어 붙인다.
    /// 성 밖 변의 둘레이고, 원본 씬이 성 밖에 쓴 어휘가 정확히 이것이다
    /// (<c>SM_Rock9</c> 324개가 성 아래에 있다 — 실측).
    ///
    /// <para><b>바위는 Z 로 길다</b>(4.99m &gt; 3.36m). 그래서 담류와 같은 식으로 yaw 를 잡아
    /// 긴 축을 변 방향에 맞추고, 한 덩이가 덮는 길이의 <see cref="CragOverlap"/> 배마다
    /// 하나씩 놓아 <b>겹치게</b> 한다 — 딱 붙여 놓으면 이음매가 규칙적인 톱니로 보인다.</para>
    ///
    /// <para><b>흔드는 방향이 한쪽뿐인 것이 중요하다.</b> 깊이는 바깥으로만, 배율은 1 아래로만
    /// 흔든다. <see cref="BattleStageLayouts.CragScale"/> 와 기준선이 <b>가림 한계 그 자체</b>라
    /// (규칙 ⑨-d), 안쪽으로 흔들거나 더 키우는 순간 그 변의 플레이어가 바위 뒤로 사라진다.
    /// 흔들림을 양방향으로 두면 그런 프레임이 <b>몇 덩이에서만 드물게</b> 나타나므로
    /// 눈으로 찾기가 매우 어렵다.</para>
    ///
    /// <para><b>덩이를 양 끝점에 정확히 얹는다</b>(<c>t = i/count</c>, 그래서 count+1 개).
    /// 예전에는 칸 가운데에만 놓았는데(<c>t = (i+0.5)/count</c>), 그러면 모서리마다 양쪽 런의
    /// 첫 덩이가 반 칸씩 안으로 들어가 <b>꼭짓점에 빈 자리가 남았다</b> — 능선이 모서리에서
    /// 끊겨 보인 원인이다. 끝점에 얹으면 이웃한 런과 <b>같은 점에 덩이가 겹쳐</b> 모서리가
    /// 오히려 두꺼워지는데, 바위는 불규칙해서 그게 노두로 읽힌다.</para>
    ///
    /// <para>능선 발치에는 작은 바위를 따로 깐다. 이것이 예전 <see cref="AddRampartApron"/> 의
    /// 턱(kerb)이 하던 일을 대신한다 — 큰 덩이만 있으면 능선이 땅에 얹힌 것처럼 보이고,
    /// <b>어디서 막히는지</b>도 흐려진다.</para>
    /// </summary>
    /// <param name="seamAtStart">
    /// 이 끝에서 <b>어휘가 바뀌는가</b>. 그렇다면 능선이 성벽·난간에 그냥 닿는 것이 아니라
    /// <b>파묻히며 끝나야</b> 하므로 덩이를 더 쌓는다. 성벽 쪽은 종단 기둥이 서 있으므로
    /// (<see cref="AddRampartRun"/>) 그 기둥 밑에 바위가 쌓인 그림이 된다.
    /// </param>
    /// <param name="seamAtEnd">반대쪽 끝. 같은 이유다.</param>
    /// <param name="bodies">
    /// 이 레이아웃의 성벽 몸통 전부. 여기 들어가는 자리에는 <b>바위를 놓지 않는다</b> —
    /// 놓으면 벽면에 박혀 튀어나온다. 능선에 구멍이 나는 것이 아니라, 그 자리를
    /// <b>성벽이 대신 채우고 있는 것</b>이다(연장 성벽이 능선의 밴드를 가로질러 빠져나간다).
    /// </param>
    /// <summary>
    /// 한 변을 <b>숲</b>으로 두른다 — <see cref="BattleStageLayouts.WallKind.Woods"/> 의 겉모습.
    ///
    /// <para><b>줄이 셋인 것이 이 함수의 전부다.</b> 능선·성벽은 한 겹이면 끝나지만 숲은
    /// 점의 모임이라 한 줄로는 사이가 비고, 카메라 쪽 변에서는 첫 줄의 키가 시선 한계에
    /// 눌려 <b>관목 울타리</b>가 된다. 뒤로 갈수록 한계가 풀리므로
    /// (<see cref="BattleStageLayouts.WoodsScaleAt"/>) 세 줄을 두면 <b>앞이 낮고 뒤가 높은
    /// 숲 가장자리</b>가 데이터가 아니라 기하에서 나온다.</para>
    ///
    /// <para><b>줄마다 반 칸씩 어긋난다</b>(오점형). 정사각 격자 그대로면 나무 사이로
    /// 곧은 통로가 뚫려 맵 바깥이 보인다 — <c>AddThicketPatch</c> 가 덤불에서 겪은 것과
    /// 같은 문제이고 해법도 같다.</para>
    ///
    /// <para><b>배율이 <c>MinTreeScale</c> 아래면 그 줄은 덤불이 된다.</b> 참나무를 0.45 배
    /// 아래로 줄이면 실루엣은 덤불인데 잎만 참나무라 오히려 눈에 걸린다(<c>AddGrove</c> 와
    /// 같은 판단). 카메라 쪽 변의 첫 줄이 실제로 그 경계 근처라, 변의 방향이 그 줄을
    /// 나무로 만들지 덤불로 만들지까지 정한다.</para>
    ///
    /// <para>맨 앞에는 <b>밑동 수풀</b>을 한 줄 더 깐다. 나무만 세우면 줄기 사이로 지면이
    /// 훤히 보여 <b>기둥이 늘어선 회랑</b>이 되고, 숲은 바닥이 덮여 있어야 숲이다.</para>
    /// </summary>
    static void AddWoodsRun(
        DressingPlan plan,
        string prefix,
        Vector2 a,
        Vector2 b,
        BattleStageLayouts.Wall wall)
    {
        Vector2 delta = b - a;
        float length = delta.magnitude;
        if (length < 0.01f)
            return;

        Vector2 direction = delta / length;
        Vector2 outward = new(direction.y, -direction.x);

        float[] pushes = BattleStageLayouts.WoodsRowPush;
        float spacing = BattleStageLayouts.WoodsSpacing;

        for (int row = 0; row < pushes.Length; row++)
        {
            float scale = BattleStageLayouts.WoodsScaleAt(wall, pushes[row]);

            // 0.05 단위로 끊는다 — 줄마다 소수점 아래가 다르면 같은 규칙에서 나온 값도
            // 제각각으로 보인다(AddGrove 와 같은 처리).
            scale = Mathf.Floor(scale * 20f) / 20f;
            bool treeRow = scale >= MinTreeScale;

            int count = Mathf.Max(2, Mathf.RoundToInt(length / spacing));
            float stagger = (row & 1) == 0 ? 0f : 0.5f;

            for (int i = 0; i <= count; i++)
            {
                float t = (i + stagger) / count;
                if (t > 1f)
                    continue;

                Vector2 spot = a + direction * (t * length) + outward * pushes[row];
                string mark = $"{prefix}_R{row}_{i:00}";

                if (treeRow)
                {
                    plan.Props.Add(new PropPlacement(
                        mark, "SM_TreeOak",
                        new Vector3(spot.x, 0f, spot.y),
                        Deterministic(prefix + row, i, 0) * 360f,
                        Vector3.one * scale));
                    continue;
                }

                // 덤불 줄 — 한 자리에 셋을 흩어 나무 한 그루의 부피를 대신한다.
                for (int k = 0; k < 3; k++)
                {
                    (string prefab, float bushScale, float _, float __) =
                        ThicketProps[(i * 3 + k) % ThicketProps.Length];

                    Vector2 jitter =
                        direction * ((Deterministic(prefix + "bush", i * 3 + k, 0) - 0.5f) * spacing)
                        + outward * ((Deterministic(prefix + "bush", i * 3 + k, 1) - 0.5f) * 1.8f);

                    plan.Props.Add(new PropPlacement(
                        $"{mark}_{k}", prefab,
                        new Vector3(spot.x + jitter.x, 0f, spot.y + jitter.y),
                        Deterministic(prefix + "bush", i * 3 + k, 2) * 360f,
                        Vector3.one * bushScale));
                }
            }
        }

        // 밑동 수풀 — 가장 안쪽 줄보다 <b>더 안쪽</b>에 깐다. 나무만 세우면 줄기 사이로
        // 지면이 훤히 보여 회랑이 된다.
        int skirt = Mathf.Max(3, Mathf.RoundToInt(length / 1.6f));
        for (int i = 0; i <= skirt; i++)
        {
            (string prefab, float bushScale, float _, float __) =
                ThicketProps[i % ThicketProps.Length];

            float slide = (Deterministic(prefix + "skirt", i, 0) - 0.5f) * 1.2f;
            float depth = pushes[0] * Deterministic(prefix + "skirt", i, 1);

            Vector2 spot =
                a + direction * (((float)i / skirt) * length + slide) + outward * depth;

            plan.Props.Add(new PropPlacement(
                $"{prefix}_Skirt_{i:00}", prefab,
                new Vector3(spot.x, 0f, spot.y),
                Deterministic(prefix + "skirt", i, 2) * 360f,
                Vector3.one * bushScale));
        }
    }

    static void AddCragRun(
        DressingPlan plan,
        string prefix,
        Vector2 a,
        Vector2 b,
        BattleStageLayouts.Wall wall,
        bool seamAtStart = false,
        bool seamAtEnd = false,
        List<Corridor> bodies = null)
    {
        Vector2 delta = b - a;
        float length = delta.magnitude;
        if (length < BattleStageLayouts.MinCragRun)
        {
            throw new System.InvalidOperationException(
                $"{prefix}: 밀어낸 뒤 길이가 {length:0.0}m 로 " +
                $"최소 {BattleStageLayouts.MinCragRun}m 아래다 — " +
                "BattleStageLayouts 의 폴리곤을 고쳐라.");
        }

        // 배율은 둘레 전체가 한 값이다. 기준선에서 더 밀어낼 거리만 변마다 다르다 —
        // 이격이 0 인 변에서 몸통이 경계선을 안 넘게 하는 몫이다.
        const float scale = BattleStageLayouts.CragScale;
        float offset = BattleStageLayouts.CragOffset(wall);
        float push = BattleStageLayouts.CragPush(wall);

        Vector2 direction = delta / length;
        // 담류와 같은 축(긴 쪽이 +Z)이라 식도 같다. 성벽은 −X 로 뻗어 식이 다르다.
        float yaw = Mathf.Atan2(direction.x, direction.y) * Mathf.Rad2Deg;
        Vector2 outward = new(direction.y, -direction.x);

        float span = BattleStageLayouts.RockLength * scale * CragOverlap;
        int count = Mathf.Max(1, Mathf.RoundToInt(length / span));

        for (int i = 0; i <= count; i++)
        {
            float turn = Deterministic(prefix, i, 0);
            float shrink = Deterministic(prefix, i, 1);
            float jitterOut = Deterministic(prefix, i, 2);
            float flip = Deterministic(prefix, i, 3);

            Vector2 spot =
                a + direction * ((float)i / count * length) +
                outward * (push + jitterOut * CragDepthJitter);

            // 성벽이 차지한 자리는 건너뛴다 — 능선에 구멍이 나는 것이 아니라 그 자리를
            // 성벽이 대신 메우고 있는 것이다. grow 를 반폭으로 두어 <b>몸통이 스치는</b>
            // 덩이까지 뺀다(중심만 보면 벽면으로 절반이 튀어나온다).
            if (InsideAnyWall(bodies, spot, BattleStageLayouts.CragHalfWidth * 0.7f))
                continue;

            plan.Props.Add(new PropPlacement(
                $"{prefix}_{i:00}",
                "SM_Rock9",
                new Vector3(spot.x, 0f, spot.y),
                yaw + (turn - 0.5f) * CragYawJitter + (flip > 0.5f ? 180f : 0f),
                Vector3.one * (scale * Mathf.Lerp(CragMinShrink, 1f, shrink))));
        }

        // 발치 — 능선 안쪽 기슭. 경계선을 넘지 않도록 밀어낸 자리에서 되돌아오는 깊이를 묶는다.
        float ridgeDepth = offset + push;
        float footDepth = Mathf.Clamp(ridgeDepth - CragFootInset, 0.2f, ridgeDepth);
        int footCount = Mathf.Max(2, Mathf.RoundToInt(length / CragFootSpacing));

        for (int i = 0; i < footCount; i++)
        {
            float turn = Deterministic(prefix + "_foot", i, 0);
            float slide = Deterministic(prefix + "_foot", i, 1);
            float size = Deterministic(prefix + "_foot", i, 2);

            Vector2 spot =
                a + direction * ((i + 0.2f + slide * 0.6f) / footCount * length) +
                outward * footDepth;

            // 발치 바위는 작아서(1.1~1.8m) 벽에 박히면 <b>석축 한복판에서 튀어나온 혹</b>으로
            // 보인다 — 큰 덩이보다 오히려 눈에 띈다.
            if (InsideAnyWall(bodies, spot, 0.6f))
                continue;

            plan.Props.Add(new PropPlacement(
                $"{prefix}_Foot_{i:00}",
                "SM_Rock9",
                new Vector3(spot.x, 0f, spot.y),
                turn * 360f,
                Vector3.one * Mathf.Lerp(0.3f, 0.5f, size)));
        }

        // 이음매 — 어휘가 바뀌는 끝에 덩이를 더 쌓아 <b>파묻히며 끝나게</b> 한다.
        // 끝점을 넘어 이웃 쪽으로 조금 들어가는 것이 요점이다(부호가 +1 · −1).
        if (seamAtStart)
        {
            AddCragSeam(plan, $"{prefix}_Seam_A", a, direction, outward,
                offset, push, scale, 1f, bodies);
        }

        if (seamAtEnd)
        {
            AddCragSeam(plan, $"{prefix}_Seam_B", b, direction, outward,
                offset, push, scale, -1f, bodies);
        }
    }

    /// <summary>
    /// 능선이 다른 어휘에 닿는 자리에 덩이 셋을 쌓는다. 하나는 <b>이웃 쪽으로 넘어가</b>
    /// 두 어휘가 겹치게 하고, 나머지는 그 앞에 크기를 줄여 가며 쌓아 <b>능선이 잦아드는</b>
    /// 모양을 만든다.
    /// </summary>
    static void AddCragSeam(
        DressingPlan plan, string prefix, Vector2 end,
        Vector2 direction, Vector2 outward, float offset, float push, float scale,
        float sign, List<Corridor> bodies)
    {
        // <b>바깥이 아니라 안쪽으로 쌓는다 — 그리고 이것이 이 함수의 요점이다.</b>
        //
        // 처음에는 능선 기준선에서 <b>더 바깥으로</b>(+0.15~0.95m) 쌓았다. 그런데 기준선은
        // 이웃한 성벽의 <b>안쪽 면과 같은 자리</b>(둘 다 이격 offset)이므로, 바깥으로 쌓으면
        // 곧 성벽 몸통 안이다 — 실측으로 Crag_05_Seam_B_00 은 밑동 9점 중 8점이 성벽 안이었고,
        // 화면에서는 석축 한복판에서 바위가 튀어나온 것으로 보였다.
        //
        // 안쪽으로 쌓으면 <b>성벽 밑동 앞에 쌓인 돌</b>이 되어 뜻도 맞고 가려지지도 않는다.
        // 안쪽은 시선이 낮으므로 크기를 그만큼 줄여야 하는데(가림 한계), 여기 값들은
        // 카메라 쪽 변(slope 1.333)에서도 상한 아래다: 4.4m@2.9m · 3.0m@2.3m · 2.6m@1.5m
        // 대비 상한 5.2 · 4.4 · 3.3m.
        //
        // <c>along</c> 은 끝점을 조금 넘어가 두 어휘가 <b>겹쳐 보이게</b> 한다. 넘김을
        // 한 덩이 간격(4.79m)의 절반 안으로 묶는 이유는 그 밖이 능선의 다음 덩이 자리라서다
        // (예전에 step·1.8 을 써서 Crag_05_Seam_A_02 가 Crag_05_01 과 같은 곳에 겹쳤다).
        float step = BattleStageLayouts.RockLength * scale * 0.35f;
        float[] along = { -step * 0.8f, -step * 0.2f, step * 0.55f };
        float[] size = { 0.55f, 0.8f, 0.45f };
        float[] inset = { 1.0f, 0.4f, 1.8f };

        for (int i = 0; i < along.Length; i++)
        {
            float turn = Deterministic(prefix, i, 0);

            // 경계선 안으로는 들어가지 않게 묶는다 — 들어가면 플레이어가 바위 안에서 멈춘다.
            float depth = Mathf.Max(0.5f - offset, push - inset[i]);

            Vector2 spot =
                end + direction * (along[i] * sign) + outward * depth;

            if (InsideAnyWall(bodies, spot, 0.4f))
                continue;

            plan.Props.Add(new PropPlacement(
                $"{prefix}_{i:00}",
                "SM_Rock9",
                new Vector3(spot.x, 0f, spot.y),
                turn * 360f,
                Vector3.one * (scale * size[i])));
        }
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
    static void AddRockCluster(
        DressingPlan plan, string prefix, Vector3 center, int count,
        List<Corridor> bodies = null)
    {
        for (int i = 0; i < count; i++)
        {
            float spreadX = Deterministic(prefix, i, 0);
            float spreadZ = Deterministic(prefix, i, 1);
            float size = Deterministic(prefix, i, 2);
            float turn = Deterministic(prefix, i, 3);

            Vector3 offset = new((spreadX - 0.5f) * 6f, 0f, (spreadZ - 0.5f) * 6f);
            float scale = 0.45f + size * 0.35f;
            Vector3 spot = center + offset;

            // <b>흩뿌린 자리가 성벽 안이면 건너뛴다.</b> 무리의 중심은 손으로 적지만
            // 흔들림이 ±3m 라, 벽 근처에 둔 무리는 몇 개가 벽 안으로 들어간다 —
            // 작은 바위(1.6~2.8m)가 석축 한복판에서 튀어나오면 큰 것보다 더 눈에 띈다.
            if (InsideAnyWall(bodies, new Vector2(spot.x, spot.z), 0.6f))
                continue;

            plan.Props.Add(new PropPlacement(
                $"{prefix}_{i:00}",
                "SM_Rock9",
                spot,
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

    // ---- 숲 -----------------------------------------------------------------

    /// <summary><c>SM_TreeOak</c> 실측 — 높이 8.24m, 캐노피가 줄기에서 −X 로 4.19m 나간다.</summary>
    const float TreeHeight = 8.24f;

    const float TreeCanopyReach = 4.19f;

    /// <summary>
    /// 배율 1 인 나무가 <b>시선에 대해 갖는 유효 두께</b>. 높이만으로 재면 안 된다 —
    /// 카메라 쪽 나무는 <b>캐노피가 줄기보다 먼저</b> 시선에 걸리기 때문이다. 캐노피의 가장
    /// 바깥은 꼭대기보다 낮으므로 그 몫을 2/3 로 깎아 더한다(8.24 + 4.19×0.66 = 11.00).
    /// </summary>
    const float TreeOcclusionMass = TreeHeight + TreeCanopyReach * 0.66f;

    const float TreeRayStep = 0.5f;

    /// <summary>이보다 멀리까지 갈 자리가 없으면 상한이 없는 것으로 본다(배율 1 은 11.7m 면 난다).</summary>
    const float TreeRayReach = 14f;

    /// <summary>
    /// 이보다 작아지면 나무 대신 덤불을 심는다. 0.45배 = 3.7m 이고, 그 아래는 참나무 실루엣이
    /// <b>덤불로 보이는데 잎만 참나무</b>라 오히려 눈에 걸린다.
    /// </summary>
    const float MinTreeScale = 0.45f;

    /// <summary>
    /// 이 자리에 설 수 있는 <b>가장 큰 나무의 배율</b>.
    ///
    /// <para><b>북서로 광선을 쏜다.</b> 카메라가 플레이어의 남동에 고정이므로, 어떤 물건이
    /// 플레이어를 덮으려면 <b>플레이어의 남동쪽</b>에 있어야 한다 — 뒤집으면 이 나무가 덮을
    /// 수 있는 플레이어는 <b>나무의 북서쪽</b>에만 있다. 그래서 그 방향으로 걸어 나가
    /// <b>플레이어가 갈 수 있는 첫 자리</b>까지의 거리 d 를 재면, 그 나무가 절대 아무도 못
    /// 가리는 높이가 <c>1.28 · d</c> 로 바로 나온다.</para>
    ///
    /// <para>그래서 <b>서쪽 숲은 상한이 없다</b> — 북서로 아무리 가도 길이 안 나온다(길은
    /// 동쪽에 있다). 동쪽 숲만 길에서 멀어질수록 커진다. 좌우 대칭인 배치에서 키만 한쪽으로
    /// 기우는 것은 <b>카메라가 한쪽에만 있기 때문</b>이지 배치가 흐트러진 것이 아니다.</para>
    ///
    /// <para>이것은 <see cref="AddRampartApron"/> 이 성벽 아래 띠에서 쓰는 규칙과 같다 —
    /// 거기서도 깊이가 높이 상한을 주어 쐐기가 저절로 만들어진다.</para>
    /// </summary>
    static float MaxTreeScale(Vector2 point, Rect[] reachable)
    {
        Vector2 step = new Vector2(-0.70711f, 0.70711f) * TreeRayStep;
        Vector2 probe = point;

        for (float travelled = 0f; travelled <= TreeRayReach; travelled += TreeRayStep)
        {
            foreach (Rect rect in reachable)
            {
                if (rect.Contains(probe))
                {
                    return travelled * BattleStageLayouts.OcclusionSlope /
                        TreeOcclusionMass;
                }
            }

            probe += step;
        }

        return 1f;
    }

    /// <summary>
    /// 나무 한 줄이 서는 자리. <b>축에서의 거리로만 적는다</b> — 좌우는 부호로 만들므로
    /// 대칭이 데이터에서 보장되고, 한쪽만 고쳐 어긋날 수가 없다.
    /// </summary>
    readonly struct GroveRow
    {
        public GroveRow(string label, float distance, float fromZ, float toZ, float rankStep)
        {
            Label = label;
            Distance = distance;
            FromZ = fromZ;
            ToZ = toZ;
            RankStep = rankStep;
        }

        /// <summary>
        /// 이 줄이 <b>무슨 줄인지</b>. 오브젝트 이름(<c>Tree_WestEdgeSouth_00</c>)과
        /// 회전 해시의 씨앗이 둘 다 여기서 나온다.
        ///
        /// <para><b>번호가 아니라 이름인 이유.</b> 처음에는 배열 첨자를 그대로 써서
        /// <c>Tree_W0_00</c> 같은 이름이 나왔는데, 씬에서 그걸 보고는 <b>어느 줄인지 알 수가
        /// 없다</b> — 사람이 씬에서 나무를 복사해 옮기는 것이 이 프로젝트의 정상 경로인데
        /// (<c>.claude/CLAUDE.md</c> 의 되먹임 경로) 그 사본 이름이 <c>Tree_W0_00 (1)</c> 이
        /// 되면 백포트할 때 무엇의 사본인지도 안 남는다.</para>
        ///
        /// <para>해시 씨앗을 첨자가 아니라 이름으로 삼은 덕에 <b>줄 순서를 바꿔도 회전이
        /// 뒤섞이지 않는다.</b> 좌우는 같은 씨앗을 쓰고 부호만 뒤집어 거울이 유지된다.</para>
        /// </summary>
        public string Label { get; }

        public float Distance { get; }
        public float FromZ { get; }
        public float ToZ { get; }
        public float RankStep { get; }
    }

    /// <summary>
    /// 길 양옆에 <b>줄과 칸을 맞춰</b> 숲을 심는다.
    ///
    /// <para><b>흩뿌리지 않는다.</b> 여기는 성문 앞이고, 성 앞의 땅이 아무렇게나 자란 것으로
    /// 보이면 안 된다. 그래서 자리는 <b>축에서의 거리(줄) × 일정한 z 간격(칸)</b> 이라는
    /// 격자에서만 나오고, 좌우는 축에 대해 완전한 거울이다. 해시로 흔드는 것은 <b>회전
    /// 하나</b>뿐이며, 그것도 좌우가 서로 반대로 돌아 거울을 깨지 않는다.</para>
    ///
    /// <para><b>한 줄은 한 배율이다.</b> 칸마다 <see cref="MaxTreeScale"/> 를 따로 쓰면 같은
    /// 줄 안에서 나무 키가 오르내려 조잡해 보인다 — 둘레 능선의 배율을 한 값으로 못 박은
    /// 이유(<see cref="BattleStageLayouts.CragScale"/>)가 여기에도 그대로 적용된다. 그래서
    /// 그 줄의 <b>가장 빡빡한 칸</b>이 줄 전체의 배율을 정한다. 그 값이
    /// <see cref="MinTreeScale"/> 아래면 그 줄은 나무가 아니라 <b>덤불 줄</b>이 된다 —
    /// 길가에서 시작해 안쪽으로 갈수록 키가 커지는 <b>숲의 가장자리</b>가 그렇게 저절로 생긴다.</para>
    /// </summary>
    static void AddGrove(
        DressingPlan plan,
        float axisX,
        GroveRow[] rows,
        Rect[] reachable,
        List<Corridor> bodies)
    {
        foreach (GroveRow row in rows)
        {
            for (int side = 0; side < 2; side++)
            {
                float sign = side == 0 ? -1f : 1f;
                float x = axisX + sign * row.Distance;

                // 이름은 <b>읽어서 자리를 알 수 있어야</b> 한다 — Tree_WestEdgeSouth_00 은
                // "서쪽 · 길가 줄 · 남쪽 구간의 첫 그루"다(<see cref="GroveRow.Label"/>).
                string mark = (side == 0 ? "West" : "East") + row.Label;

                // ① 줄의 배율 — 가장 빡빡한 칸이 정한다.
                float scale = 1f;
                for (float z = row.FromZ; z <= row.ToZ + 0.001f; z += row.RankStep)
                    scale = Mathf.Min(scale, MaxTreeScale(new Vector2(x, z), reachable));

                // 0.05 단위로 끊는다 — 줄마다 소수점 아래가 다르면 같은 규칙에서 나온 값도
                // 제각각으로 보인다.
                scale = Mathf.Floor(scale * 20f) / 20f;
                bool treeRow = scale >= MinTreeScale;

                // ② 칸마다 심는다. 덤불 줄은 한 칸에 셋이 들어가므로 번호를 따로 센다 —
                //    이름의 마지막 수는 <b>언제나 그 줄 안에서 이어지는 일련번호</b>다.
                int rank = 0;
                int serial = 0;
                for (float z = row.FromZ; z <= row.ToZ + 0.001f; z += row.RankStep, rank++)
                {
                    Vector2 spot = new(x, z);

                    // 성벽 몸통(둘레 + 꺾여 나가는 팔) 안이면 건너뛴다 — 줄기가 석축을
                    // 뚫고 자란다(예전 Tree_West2 가 실제로 그랬다).
                    if (InsideAnyWall(bodies, spot, 1f))
                        continue;

                    float turn = Deterministic("Grove" + row.Label, rank, 0) * 360f;

                    if (treeRow)
                    {
                        plan.Props.Add(new PropPlacement(
                            $"Tree_{mark}_{serial++:00}", "SM_TreeOak",
                            new Vector3(x, 0f, z),
                            sign * turn,               // 좌우가 서로의 거울이다
                            Vector3.one * scale));
                        continue;
                    }

                    // 덤불 줄 — <b>자리는 그대로 두고 심는 것만 바꾼다.</b> 격자를 비우면
                    // 길가만 휑해져 숲이 갑자기 시작하는 것으로 보인다. 이름도 <c>Tree_</c> 가
                    // 아니라 <c>Bush_</c> 로 갈라, 씬에서 하이어라키만 봐도 어느 줄이 나무고
                    // 어느 줄이 덤불인지 알 수 있게 한다.
                    for (int b = 0; b < GroveBushProps.Length; b++)
                    {
                        (string prefab, float bushScale) = GroveBushProps[b];
                        float angle = (b / (float)GroveBushProps.Length + rank * 0.25f) *
                            Mathf.PI * 2f;

                        plan.Props.Add(new PropPlacement(
                            $"Bush_{mark}_{serial++:00}", prefab,
                            new Vector3(
                                x + Mathf.Cos(angle) * GroveBushRadius,
                                0f,
                                z + Mathf.Sin(angle) * GroveBushRadius),
                            sign * turn + b * 90f,
                            Vector3.one * bushScale));
                    }
                }
            }
        }
    }

    /// <summary>
    /// 덤불 줄에서 한 칸을 채우는 것들 — 나무 한 그루 자리를 이 셋이 대신한다.
    /// <see cref="ThicketProps"/> 와 같은 이유로 <b>초록만</b> 쓰고 1.2m 를 넘지 않는다.
    /// </summary>
    static readonly (string Prefab, float Scale)[] GroveBushProps =
    {
        ("SM_Weed", 2.6f),
        ("SM_Grass22", 2.9f),
        ("SM_Weed", 2.2f),
    };

    /// <summary>덤불을 나무 자리에서 흩는 반지름. 격자점이 하나의 덩이로 읽힐 만큼만.</summary>
    const float GroveBushRadius = 0.9f;

    // ---- 바닥 클러터 -------------------------------------------------------

    /// <summary>
    /// 흙바닥(Stage 1) 위에 작은 자연물을 <b>넓게 흩뿌린다.</b> 단일 텍스처가 31×41 로 반복돼
    /// 격자처럼 보이던 것을, 지면을 덮는 불규칙한 클러터로 가린다 — PoE 2 와 원본
    /// <c>MedievalCastle.unity</c>(바위만 361개 스캐터)가 공통으로 쓰는, <b>"타일 반복 은폐의
    /// 가장 큰 기여"</b> 기법이다. 지면 머티리얼(Tier B)이 표면 질감을 거들고 이쪽이 격자 자체를
    /// 가린다.
    ///
    /// <para><b>순수 시각이다.</b> <see cref="BattleStageDressing"/> 의 <c>EnsureProp</c> 가
    /// 콜라이더를 벗기므로 NavMesh·충돌·게임플레이에 영향이 없다. 오클루전도 문제되지 않는다 —
    /// 전부 0.6m 이하라(프리팹 native 치수 실측) 어떤 각도에서도 카메라를 가리지 못한다.</para>
    ///
    /// <para><b>난수를 쓰지 않는다.</b> <see cref="Deterministic"/> 해시로 자리·종류·크기·회전을
    /// 정하므로 재실행이 diff 를 만들지 않는다(규칙 18 ①).</para>
    ///
    /// <para><b>지터드 그리드.</b> 균일 격자의 셀마다 흔들림을 줘 뭉치지 않으면서 고르게 덮는다.
    /// 각 후보는 세 가드를 지난다 — ① 협곡 void 밴드(다리 아래 낭떠러지 연출과 충돌 방지)
    /// ② 성벽 몸통 안(<see cref="InsideAnyWall"/>) ③ 이미 놓인 프롭 밑동 0.9m 안(겹침 방지).
    /// 통과한 자리에만 놓는다. 밀도·자리는 상수로 튜닝한다.</para>
    /// </summary>
    static void AddGroundLitter(
        DressingPlan plan, BattleStageLayouts.Layout layout, List<Corridor> bodies)
    {
        // 협곡 — <b><see cref="BuildStage1"/> 의 ravineFrom(-21)/ravineTo(-7) 와 같은 값이어야
        // 한다.</b> 이 밴드는 다리만 걸치는 낭떠러지라, 클러터가 그 위에 떠 있으면 "이 아래는
        // 절벽" 연출이 깨진다. 여유 1m 씩 넓혀 가장자리도 비운다.
        const float RavineMinZ = -22f;
        const float RavineMaxZ = -6f;

        const float EdgeInset = 6f;      // terrain 가장자리에서 안으로 — 둘레 성벽·능선·apron 을 피한다
        const float Step = 4f;           // 격자 간격 — 작을수록 촘촘. 밀도의 주 손잡이
        const float Jitter = 1.6f;       // 셀 안 흔들림(±). Step/2 미만이라 이웃 셀과 안 넘나든다
        const float PropKeepout = 0.9f;  // 기존 프롭 밑동에서 최소 거리

        // 경계 폴리곤 바깥으로 클러터를 더 까는 폭. 벽 바로 바깥의 좁은 띠는 낮은 능선
        // 너머로 보이므로 덮고, 그보다 멀리는 덮지 않는다.
        const float OutsideBand = 8f;

        // 겹침 검사용 자리 스냅샷. 이 시점에 plan.Props 는 완성돼 있다(Build 가 둘레까지 채운 뒤 부름).
        var occupied = new List<Vector2>(plan.Props.Count);
        foreach (PropPlacement p in plan.Props)
            occupied.Add(new Vector2(p.Position.x, p.Position.z));

        // 덮을 범위는 <b>지면 전체가 아니라 경계 폴리곤 둘레</b>다. 예전에는 terrain 가장자리
        // 에서 6m 안으로만 잡았고, 그때는 terrain 이 경계선보다 5~15m 넓은 정도라 결과가 거의
        // 같았다. 지금 terrain 은 카메라 시야를 덮느라 경계선 밖으로 38m 까지 나가므로
        // (<see cref="BattleStageLayouts.CameraGroundReach"/>) 같은 식을 그대로 쓰면
        // <b>아무도 가지 않고 성벽에 가려 보이지도 않는 땅에 클러터가 301개 더 깔린다</b>
        // (실측 2026-08-02 — 지면을 넓히자 스테이지 1 프롭이 331 → 632개가 됐다).
        //
        // 클러터의 일은 <b>플레이어가 내려다보는 바닥</b>의 타일 반복을 가리는 것이므로,
        // 경계 폴리곤과 그 바로 바깥 띠까지만 깐다. terrain 안쪽이라는 조건은 그대로 둔다.
        Vector2 wallMin = new(float.MaxValue, float.MaxValue);
        Vector2 wallMax = new(float.MinValue, float.MinValue);
        foreach (BattleStageLayouts.Wall wall in layout.Walls)
        {
            wallMin = Vector2.Min(wallMin, Vector2.Min(wall.A, wall.B));
            wallMax = Vector2.Max(wallMax, Vector2.Max(wall.A, wall.B));
        }

        float minX = Mathf.Max(layout.TerrainMin.x + EdgeInset, wallMin.x - OutsideBand);
        float maxX = Mathf.Min(layout.TerrainMax.x - EdgeInset, wallMax.x + OutsideBand);
        float minZ = Mathf.Max(layout.TerrainMin.y + EdgeInset, wallMin.y - OutsideBand);
        float maxZ = Mathf.Min(layout.TerrainMax.y - EdgeInset, wallMax.y + OutsideBand);

        int cols = Mathf.Max(1, Mathf.FloorToInt((maxX - minX) / Step));
        int rows = Mathf.Max(1, Mathf.FloorToInt((maxZ - minZ) / Step));

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                int cell = r * cols + c;

                float x = minX + (c + 0.5f) * Step
                    + (Deterministic("GroundLitter", cell, 0) - 0.5f) * 2f * Jitter;
                float z = minZ + (r + 0.5f) * Step
                    + (Deterministic("GroundLitter", cell, 1) - 0.5f) * 2f * Jitter;

                // ① 협곡 밴드
                if (z > RavineMinZ && z < RavineMaxZ)
                    continue;

                var point = new Vector2(x, z);

                // ② 성벽 몸통 안
                if (InsideAnyWall(bodies, point, 0.5f))
                    continue;

                // ③ 기존 프롭 밑동 겹침
                bool tooClose = false;
                foreach (Vector2 e in occupied)
                {
                    if ((e - point).sqrMagnitude < PropKeepout * PropKeepout)
                    {
                        tooClose = true;
                        break;
                    }
                }
                if (tooClose)
                    continue;

                // 통과 — 종류·크기·회전을 해시로 뽑는다.
                LitterKind kind = LitterKinds[LitterWeightedIndex[Mathf.Min(
                    LitterWeightedIndex.Length - 1,
                    Mathf.FloorToInt(Deterministic("GroundLitter", cell, 2)
                        * LitterWeightedIndex.Length))]];

                float scale = Mathf.Lerp(
                    kind.ScaleMin, kind.ScaleMax, Deterministic("GroundLitter", cell, 3));
                float yaw = Deterministic("GroundLitter", cell, 4) * 360f;

                plan.Props.Add(new PropPlacement(
                    $"Litter_{cell:000}",
                    kind.Prefab,
                    new Vector3(x, 0f, z),
                    yaw,
                    new Vector3(scale, scale, scale)));
            }
        }
    }

    /// <summary>
    /// 한 구역 바닥을 <b>허리높이 수풀</b>로 덮는다. <see cref="AddGroundLitter"/> 와 하는 일이
    /// 겹쳐 보이지만 <b>목적이 다르고, 그 차이가 크기에 그대로 나온다.</b>
    ///
    /// <para>클러터는 지면 <b>타일 반복을 가리는</b> 것이라 작고(0.13~0.42m) 넓게(4m 격자)
    /// 깔린다. 그런데 이 프로젝트의 품질 기준은 <b>게임 플레이 거리</b>이고, 카메라가 12m 위
    /// 43° 에서 내려다보는 화면에서 <b>0.3m 짜리 자갈은 보이지 않는다</b>(실측 — 야영지 렌더에
    /// 클러터가 이미 깔려 있었는데도 바닥이 맨 흙으로 보였다). 그래서 "여기는 숲이다"를 말하는
    /// 일은 클러터가 못 한다.</para>
    ///
    /// <para>이쪽은 <see cref="ThicketProps"/> 와 같은 <b>1m 안팎</b>의 수풀을 쓴다. 숲 담
    /// (<see cref="AddThicket"/>)이 <b>막는 선</b>에 촘촘히 까는 것과 같은 물건을, 막지 않는
    /// <b>열린 바닥</b>에 성기게 흩는 것이다 — 그래서 담과 바닥이 한 숲으로 이어진다.</para>
    ///
    /// <para><b>전부 1.2m 이하다.</b> <c>1.28 × 거리</c> 규칙에서 1.2m 는 남동 0.9m 밖이면
    /// 절대 못 가리므로, <b>동선 한복판에 놓여도 안전한 유일한 높이대</b>다 — 엄폐물 높이를
    /// 1.2m 로 못 박은 이유(<see cref="BattleStageLayouts.CoverHeight"/>)와 같은 계산이다.
    /// 콜라이더도 없으므로(<c>EnsureProp</c>) 튜토리얼 아레나를 좁히지 않는다.</para>
    /// </summary>
    /// <param name="keepClear">
    /// 비워 둘 자리와 반지름. <b>시작점과 적 배치 지점</b>이 여기 들어간다 — 수풀은 못 가리지만
    /// 발밑에 겹쳐 서면 <b>서 있는 것이 무엇인지</b>가 흐려진다(적 배치 자리를 프롭 여유 2m 로
    /// 고른 것과 같은 이유 — <see cref="BattleStageLayouts.Stage1EntrySpawns"/> 의 remarks).
    /// </param>
    /// <param name="keepClearLanes">
    /// 비워 둘 <b>회랑</b>. 원(<paramref name="keepClear"/>)으로는 표현할 수 없어 따로 받는다.
    ///
    /// <para><b>이 인자가 없던 동안 이 함수는 길을 지우고 있었다.</b> 위 요약이 세운 전제는
    /// "담은 촘촘하고 바닥은 성기므로 <b>밀도로</b> 갈 수 있는 곳이 보인다"인데, 바닥이 휑해
    /// 보인다는 판정에 간격을 2.4 → 1.7 → 1.4m 로 좁히면서 <b>담(1.5m)보다 바닥이 더 촘촘해졌다.</b>
    /// 같은 수풀이 같은 밀도로 양쪽에 깔리면 경계가 사라지고, 그러면 엄폐물로 아무리 정확한
    /// 깔때기를 세워도 <b>길이 보이지 않는다</b>(실측 2026-08-05 — 야영지를 4단 깔때기로 다시
    /// 세운 뒤에도 시작 화면에서 좌우 담이 읽히지 않았다).</para>
    ///
    /// <para>그래서 <b>동선 위만 비운다.</b> 지면 재질을 새로 깔지 않고도 좌우는 수풀,
    /// 가운데는 맨 흙이 되어 <b>밟아 다져진 길</b>이 그려진다. 가장자리 여유를 두어 경계가
    /// 칼로 자른 듯 끊기지 않게 하는 것은 부르는 쪽 몫이다.</para>
    /// </param>
    static void AddUndergrowth(
        DressingPlan plan, string prefix, Rect area, float step, float jitter,
        (Vector2 Center, float Radius)[] keepClear,
        BattleStageLayouts.Layout layout, List<Corridor> bodies,
        Rect[] keepClearLanes = null)
    {
        // <b>0.85m 다 — 1.1 에서 내렸다.</b> 간격을 좁혀도 이 값이 크면 후보가 줄줄이
        // 걸러져 <b>밀도가 안 오른다</b>. 여기 놓는 것은 1m 안팎의 수풀이라 0.85m 면
        // 잎이 살짝 겹치는 정도이고, 숲 바닥은 원래 그렇게 겹쳐 있다.
        const float PropKeepout = 0.85f;
        const float CoverMargin = 0.3f;

        var occupied = new List<Vector2>(plan.Props.Count);
        foreach (PropPlacement p in plan.Props)
            occupied.Add(new Vector2(p.Position.x, p.Position.z));

        int cols = Mathf.Max(1, Mathf.FloorToInt(area.width / step));
        int rows = Mathf.Max(1, Mathf.FloorToInt(area.height / step));

        int serial = 0;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                int cell = r * cols + c;

                float x = area.xMin + (c + 0.5f) * step
                    + (Deterministic(prefix, cell, 0) - 0.5f) * 2f * jitter;
                float z = area.yMin + (r + 0.5f) * step
                    + (Deterministic(prefix, cell, 1) - 0.5f) * 2f * jitter;
                var point = new Vector2(x, z);

                // ① 엄폐물 안 — 거기는 AddThicket·AddCoverPile 이 이미 채운다.
                bool onCover = false;
                foreach (BattleStageLayouts.Cover cover in layout.Covers)
                {
                    Vector2 d = point - cover.Center;
                    if (Mathf.Abs(d.x) < cover.Size.x * 0.5f + CoverMargin &&
                        Mathf.Abs(d.y) < cover.Size.y * 0.5f + CoverMargin)
                    {
                        onCover = true;
                        break;
                    }
                }
                if (onCover)
                    continue;

                // ② 비워 두기로 한 자리
                bool cleared = false;
                foreach (var keep in keepClear)
                {
                    if ((keep.Center - point).sqrMagnitude < keep.Radius * keep.Radius)
                    {
                        cleared = true;
                        break;
                    }
                }
                if (cleared)
                    continue;

                // ②-b 동선 회랑 — 여기가 비어 있어야 길이 보인다(위 keepClearLanes 주석).
                if (keepClearLanes != null)
                {
                    bool onLane = false;
                    foreach (Rect lane in keepClearLanes)
                    {
                        if (lane.Contains(point))
                        {
                            onLane = true;
                            break;
                        }
                    }
                    if (onLane)
                        continue;
                }

                // ③ 성벽·능선 몸통 안
                if (InsideAnyWall(bodies, point, 0.4f))
                    continue;

                // ④ 기존 프롭 겹침
                bool tooClose = false;
                foreach (Vector2 e in occupied)
                {
                    if ((e - point).sqrMagnitude < PropKeepout * PropKeepout)
                    {
                        tooClose = true;
                        break;
                    }
                }
                if (tooClose)
                    continue;

                var kind = UndergrowthProps[UndergrowthWeightedIndex[Mathf.Min(
                    UndergrowthWeightedIndex.Length - 1,
                    Mathf.FloorToInt(Deterministic(prefix, cell, 2)
                        * UndergrowthWeightedIndex.Length))]];

                float scale = Mathf.Lerp(kind.Min, kind.Max, Deterministic(prefix, cell, 3));

                plan.Props.Add(new PropPlacement(
                    prefix + "_" + serial.ToString("000"),
                    kind.Prefab,
                    new Vector3(x, 0f, z),
                    Deterministic(prefix, cell, 4) * 360f,
                    Vector3.one * scale));

                occupied.Add(point);
                serial++;
            }
        }
    }

    /// <summary>
    /// 수풀 어휘. <b>native 치수 × 배율이 전부 1.2m 아래</b>여야 한다 — 잡초 0.45×2.4 = 1.08 ·
    /// 풀 0.38×2.7 = 1.03 · 삭정이 0.14×1.6 = 0.22 · 장작 0.35×1.1 = 0.39 · 돌 3.55×0.26 = 0.92.
    ///
    /// <para><b>초록이 지배해야 한다</b>(<see cref="ThicketProps"/> 와 같은 판단). 나무 요소는
    /// 쓰러져 삭은 것만 남기고, 각재처럼 <b>사람이 켜서 쌓은 것</b>은 넣지 않는다 — 야영지에
    /// 그런 것이 필요하면 그건 짐더미(<c>Cover_CampWagon</c>·<c>Cover_CampWood</c>)의 몫이다.</para>
    /// </summary>
    static readonly (string Prefab, float Min, float Max)[] UndergrowthProps =
    {
        ("SM_Weed", 1.6f, 2.4f),
        ("SM_Grass22", 1.8f, 2.7f),
        ("SM_Weed", 1.1f, 1.7f),
        ("SM_Grass22", 1.2f, 1.9f),
        ("SM_BranchesBig1", 1.0f, 1.6f),
        ("SM_PileOfWoodS1", 0.7f, 1.1f),
        ("SM_Rock9", 0.12f, 0.26f),
    };

    /// <summary>가중 추첨용 — 풀·잡초를 3배로 펼쳐 초록이 지배하게 한다.</summary>
    static readonly int[] UndergrowthWeightedIndex =
    { 0, 0, 0, 1, 1, 1, 2, 2, 2, 3, 3, 3, 4, 4, 5, 6 };

    // ---- 함락된 안뜰 — 갈 수 없는 마당 채우기 ---------------------------------

    /// <summary>
    /// 이 자리에 놓을 수 있는 <b>가장 높은 것</b>(m). <see cref="MaxTreeScale"/> 와 <b>같은
    /// 광선</b>을 쓰되 배율이 아니라 높이를 돌려준다 — 숲은 한 종류(참나무)라 "배율 상한"이
    /// 성립했지만, 마당에 놓는 것은 0.2m 널판부터 5m 버팀 기둥까지 섞여 있어 <b>공통 척도가
    /// 높이뿐</b>이다.
    ///
    /// <para>원리는 그대로다: 무엇이 플레이어를 덮으려면 <b>플레이어의 남동쪽</b>에 있어야
    /// 하므로, 이 점에서 <b>북서로 걸어 나가</b> 갈 수 있는 첫 자리까지의 거리 <c>d</c> 를
    /// 재면 절대 아무도 못 가리는 높이가 <c>1.28 · d</c> 다.</para>
    ///
    /// <para><b>사각형을 <see cref="WreckRayMargin"/> 만큼 부풀려 본다.</b> 광선은 점이지만
    /// 놓는 것은 폭이 1~3m 라, 딱 붙여 재면 <b>비스듬히 스치는 시선</b>을 놓친다.
    /// <see cref="MaxTreeScale"/> 이 캐노피 몫을 <c>TreeOcclusionMass</c> 로 더해 같은 여유를
    /// 사는 것과 같은 보정이고, 여기서는 물건이 제각각이라 광선 쪽을 부풀리는 편이 맞다.</para>
    ///
    /// <para>닿는 자리가 <see cref="WreckRayReach"/> 안에 없으면 <b>상한이 없다</b> — 마구간
    /// 마당(북서)이 통째로 그렇다. 거기는 아무리 높아도 플레이어의 북서라 못 가린다.</para>
    /// </summary>
    static float MaxPropHeight(Vector2 point, Rect[] reachable)
    {
        Vector2 step = new Vector2(-0.70711f, 0.70711f) * WreckRayStep;
        Vector2 probe = point;

        for (float travelled = 0f; travelled <= WreckRayReach; travelled += WreckRayStep)
        {
            foreach (Rect rect in reachable)
            {
                if (probe.x >= rect.xMin - WreckRayMargin &&
                    probe.x <= rect.xMax + WreckRayMargin &&
                    probe.y >= rect.yMin - WreckRayMargin &&
                    probe.y <= rect.yMax + WreckRayMargin)
                {
                    return travelled * BattleStageLayouts.OcclusionSlope;
                }
            }

            probe += step;
        }

        return float.MaxValue;
    }

    const float WreckRayStep = 0.5f;

    /// <summary>이보다 멀리까지 갈 자리가 없으면 상한이 없는 것으로 본다(16m = 20.5m 한도).</summary>
    const float WreckRayReach = 16f;

    /// <summary>광선이 사각형을 얼마나 넉넉하게 보는가 — 놓는 물건의 반폭 몫이다.</summary>
    const float WreckRayMargin = 1.5f;

    /// <summary>
    /// 마당 잔해 한 종류. <see cref="ApronProps"/> 가 (높이·반지름) 두 상한으로 고르는 것과
    /// 달리 여기는 <b>가중 추첨 뒤 높이로 거른다</b> — 마당은 상한이 대부분 넉넉하고
    /// (북서 마당은 아예 없다), 그래서 <b>무엇이 흔한가</b>가 상한보다 그림을 더 좌우한다.
    /// </summary>
    readonly struct WreckProp
    {
        public WreckProp(
            string prefab, float height, float radius, float scale,
            float tilt, float lift, int weight, float roll = 0f)
        {
            Prefab = prefab;
            Height = height;
            Radius = radius;
            Scale = scale;
            Tilt = tilt;
            Lift = lift;
            Weight = weight;
            Roll = roll;
        }

        public string Prefab { get; }

        /// <summary>
        /// <see cref="Roll"/> 까지 적용한 뒤의 <b>실제 높이</b>. 가림 상한과 비교하는 값이므로
        /// 눕혀 놓는 것은 <b>눕힌 높이</b>를 적는다(선 높이를 적으면 눕는 조각이 상한에
        /// 걸려 낮은 자리에서 통째로 사라진다).
        /// </summary>
        public float Height { get; }

        /// <summary>밑동이 차지하는 반지름. 이웃과의 최소 거리를 이걸로 잡는다.</summary>
        public float Radius { get; }

        public float Scale { get; }

        /// <summary>흔드는 폭(±). <b>0 이 아니면 <see cref="Lift"/> 와 한 쌍</b>이다.</summary>
        public float Tilt { get; }

        /// <summary>기울인 만큼 아래 모서리가 묻히는 것을 되돌리는 y 보정.</summary>
        public float Lift { get; }

        public int Weight { get; }

        /// <summary>
        /// <b>고정</b> roll(도). <see cref="Tilt"/> 가 <b>해시로 흔드는 것</b>인 데 반해 이것은
        /// 목록이 못 박는 자세다 — 90° 면 그 조각은 <b>언제나 누워 있다.</b>
        ///
        /// <para>둘을 나눈 이유: 눕히는 것을 <c>Tilt</c> 로 시키면 ±90° 사이에서 흔들려
        /// <b>절반은 서 버린다</b>. 부러져 누운 돌기둥은 자세가 뜻의 일부라 흔들리면 안 된다.</para>
        /// </summary>
        public float Roll { get; }
    }

    /// <summary>
    /// <b>함락된 안뜰의 어휘</b>(스테이지 2). 성벽 안에서 무너진 것이라 부재가 전부 돌이고,
    /// 그 사이에 창고에서 쏟아진 물자가 섞인다.
    ///
    /// <para><b>스테이지 1 의 팔레트를 그대로 쓰지 않는다.</b> 저쪽은 성 <b>밖</b>이라
    /// 방책(<c>SM_DefenseFenceTallMossS</c>) · 목책 · 통나무 · 바위 · 잡초가 어울리지만,
    /// 여기는 포장된 안뜰이라 그것들이 전부 <b>바깥에서 실어 온 물건</b>이 된다. 대신
    /// 이 팩에서 스테이지 1 이 <b>쓰지 않는 석재</b>를 앞세운다 — 석주(<c>SM_StoneBridgeColumns</c>) ·
    /// 기둥 밑동(<c>SM_BridgeCol</c>) · 계단(<c>SM_StairsMiddle</c>) · 돌 대좌(<c>SM_Platform1</c>) ·
    /// 뜯긴 문(<c>SM_MedievalDoor2</c>).</para>
    ///
    /// <para><b>거의 전부 기울어 있다.</b> 이 마당들은 "정리된 창고"가 아니라 <b>방어 전투가
    /// 끝난 자리</b>이므로, 똑바로 선 물건이 많으면 아무 일도 없었던 것이 된다. 기울기는
    /// <see cref="RubbleProps"/> 와 같은 규칙을 따른다 — <b>부피 있는 것만</b> 기울이고
    /// (납작한 것은 이미 "떨어진 것"이다) 기울인 것에는 <see cref="WreckProp.Lift"/> 를 함께
    /// 적어 잠긴 만큼을 되돌린다.</para>
    ///
    /// <para><b>무게가 그림을 정한다.</b> 담 조각·기둥 밑동·통·궤짝처럼 <b>낮고 흔한 것</b>이
    /// 바탕을 깔고, 버팀 기둥·석주처럼 <b>높고 드문 것</b>이 그 위로 솟는다. 높은 것을 흔하게
    /// 두면 마당이 <b>기둥 숲</b>이 되어 무너진 것으로 안 읽힌다.</para>
    ///
    /// <para><c>SM_Floor</c> 의 <c>Radius</c> 가 유독 큰 것은 <b>pivot 이 메시 밖에 있어서</b>다
    /// (실측 <c>cXZ(−1.96, 1.90)</c> — pivot 에서 대각으로 2.7m 떨어져 있다). 반지름을 실제
    /// 도달 거리로 적어야 이웃과 겹치지 않는다.</para>
    /// </summary>
    static readonly WreckProp[] CourtyardWreckProps =
    {
        // ---- 솟는 것 — 무너진 구조 부재. 드물어야 한다 ----
        // ---- 쓰러지는 것 — <b>담 너머 실루엣을 이쪽이 맡는다</b> ----
        //
        // <b>왜 필요한가.</b> 마당 줄 넷은 <c>minHeight</c> 를 1.4~2.4m 로 요구한다 — 담이
        // 1.2m 라 그보다 높아야 담 너머로 보이기 때문이다(<see cref="AddCourtyardWreck"/>
        // 호출부). 그런데 <b>눕히면 낮아지므로</b> 누운 것은 그 하한에 걸려 통째로 탈락하고,
        // 남는 것은 선 것뿐이다 — 실측 결과 담 너머 2.5m 이상 부재 113개 중 <b>누운 것이
        // 하나</b>였다(사용자 지적: "큰 돌기둥이 전부 세워져 있다").
        //
        // <b>답은 크게 기울이는 것이다.</b> 45~78° 로 넘어가는 중이면 높이가 2.4~4.2m 로
        // 남아 하한을 넘으면서도 <b>서 있지 않다</b>. 기울인 높이는
        // <c>H·cos θ + W·sin θ</c>, 밑동 반지름은 <c>(H·sin θ + W·cos θ) / 2</c>,
        // <c>Lift</c> 는 회전으로 바닥을 파고드는 만큼인 <c>(W/2)·sin θ</c> 다
        // (<see cref="WreckRotation"/> 이 Roll 에 ±Tilt 를 더하므로 Tilt 는 작게 준다).
        //
        // <b>이 묶음이 표의 맨 앞에 있어야 한다 — 순서가 무게를 이긴다.</b>
        // <see cref="TryPickWreck"/> 은 가중 배열을 <b>시작점에서 순환하며 첫 만족 항목</b>을
        // 집는다. <c>minHeight</c> 를 넘는 항목은 표 앞쪽에만 몰려 있고 나머지 100칸 남짓은
        // 전부 탈락하므로, 시작점이 뒤쪽이면 한 바퀴 돌아 <b>인덱스 0</b> 을 만난다. 그래서
        // 선 기둥을 무게 1 로 낮춰도 담 너머에서 37개나 섰다 — 무게가 아니라 <b>0번 자리</b>가
        // 뽑은 것이다. 자리를 맞바꾸면 같은 논리가 반대로 작동한다.
        // <b>수치는 실측이다</b>(회전시켜 놓고 <c>bounds</c> 를 쟀다) — 높이·반지름·Lift 가
        // 전부 그 결과다. <b>Tilt 를 2 로 낮춘 이유</b>는 최장변이 4.5~5.1m 라 <b>몇 도만
        // 흔들려도 끝이 크게 들리거나 파고들기</b> 때문이다. 대신 Lift 에 0.10 을 얹어
        // 그 몫을 덮는다 — 잔해는 서로 얹혀 있는 것이 자연스러우므로 조금 떠도 무해하지만,
        // 파고들면 모델이 잘려 보인다.
        // <b>수치는 실측이다</b>(회전시켜 놓고 <c>bounds</c> 를 쟀다) — 높이·반지름·Lift 가
        // 전부 그 결과다. <b>Tilt 를 2 로 낮춘 이유</b>는 최장변이 4.5~5.1m 라 <b>몇 도만
        // 흔들려도 끝이 크게 들리거나 파고들기</b> 때문이다. 대신 Lift 에 0.10 을 얹어
        // 그 몫을 덮는다.
        //
        // <b>한때 84~88° 로 올렸다가 물렀다.</b> 손편집이 버팀기둥을 그 각으로 눕히기에
        // 표 전체를 그리로 옮겼는데, 그러면 <b>표가 내는 평균</b>이 바뀔 뿐 사람이 손으로
        // 잡은 그 자리가 되살아나지는 않는다. 손편집은
        // <see cref="Stage2HandPlaced"/> 로 <b>낱개로</b> 되살리는 편이 정확하므로, 이 표는
        // 그 편집이 있기 전의 값으로 되돌렸다.
        new WreckProp("SM_CastleWallSupport", 4.22f, 2.33f, 1f, 2f, 0.61f, 3, 50f),
        new WreckProp("SM_CastleWallSupport2", 3.32f, 2.53f, 1f, 2f, 0.71f, 3, 65f),
        new WreckProp("SM_CastleWallSupport3", 2.35f, 2.56f, 1f, 2f, 0.76f, 3, 78f),
        new WreckProp("SM_StoneBridgeColumns", 3.36f, 2.26f, 1f, 2f, 0.34f, 3, 45f),
        new WreckProp("SM_StoneBridgeColumns", 2.70f, 2.26f, 1f, 2f, 0.44f, 3, 60f),

        // <b>선 것은 소수만, 그리고 뒤에 둔다</b>(각 1). 함락된 안뜰인데 기둥이 줄줄이 서
        // 있으면 <b>성한 주랑</b>으로 보인다. 하나도 없으면 그것대로 어색하므로 남기되,
        // 위 묶음 뒤라 <c>minHeight</c> 가 걸린 자리에서는 좀처럼 차례가 오지 않는다.
        new WreckProp("SM_CastleWallSupport", 4.94f, 1.02f, 1f, 8f, 0.10f, 1),
        new WreckProp("SM_CastleWallSupport2", 4.94f, 1.02f, 1f, 11f, 0.13f, 1),
        new WreckProp("SM_CastleWallSupport3", 4.94f, 1.02f, 1f, 6f, 0.07f, 1),
        new WreckProp("SM_CastleWallSupport4", 4.94f, 1.02f, 1f, 14f, 0.17f, 1),
        new WreckProp("SM_StoneBridgeColumns", 3.87f, 2.26f, 1f, 6f, 0.24f, 2),
        new WreckProp("SM_StoneBridgeColumns", 2.71f, 1.58f, 0.7f, 9f, 0.25f, 2),

        // ---- 아주 누운 것 — 배율을 줄이지 않는다 ----
        // 아래 "눕는 것" 묶음은 0.7~0.9 배라 <b>부스러기 층</b>이 되는데, 그것만으로는
        // 큰 부재가 누운 그림이 안 나온다. 배율 1 로 뉘면 높이는 1.4m 뿐이어도
        // <b>길이가 4.9m</b> 라 바닥에 긴 실루엣이 남는다.
        new WreckProp("SM_CastleWallSupport4", 1.36f, 2.47f, 1f, 2f, 0.78f, 3, 90f),
        new WreckProp("SM_StoneBridgeColumns", 0.89f, 2.26f, 1f, 2f, 0.54f, 3, 90f),
        // <b>성벽 한 장을 조각으로 줄여 세운다.</b> 원본이 14.2×5.9m 라 그대로는 마당을
        // 통째로 덮는데, 0.3 배면 4.3m 짜리 <b>무너지다 만 벽</b>이 되어 담 너머에서 실루엣을
        // 만든다 — 마당이 "빈 땅"이 아니라 "무너진 건물이 있던 자리"로 읽히는 몫이다.
        new WreckProp("SM_CastleWall", 1.77f, 2.13f, 0.3f, 12f, 0f, 2),
        new WreckProp("SM_MedievalLanternBase", 2.72f, 0.20f, 1f, 10f, 0.02f, 1),
        new WreckProp("SM_Platform1", 2.56f, 1.75f, 1f, 0f, 0.15f, 2),
        new WreckProp("SM_DoorsFrame", 2.52f, 1.14f, 1f, 14f, 0.34f, 2),
        new WreckProp("SM_StairsMiddle", 2.45f, 1.80f, 1f, 0f, 0.01f, 3),
        new WreckProp("SM_GateFrame", 2.45f, 0.90f, 1f, 16f, 0.23f, 2),
        new WreckProp("SM_DoorsA", 2.12f, 1.22f, 1f, 18f, 0.19f, 2),
        new WreckProp("SM_DoorsB", 2.10f, 1.24f, 1f, 21f, 0.23f, 2),
        new WreckProp("SM_MedievalDoor2", 2.00f, 0.60f, 1f, 22f, 0.16f, 2),

        // ---- 바탕 — 무너진 담과 쏟아진 물자. 흔해야 한다 ----
        new WreckProp("SM_FenceStoneSingleS", 1.81f, 0.49f, 1f, 0f, 0.02f, 5),
        new WreckProp("SM_FenceStoneSingleS", 1.12f, 0.31f, 0.62f, 38f, 0.10f, 6),
        new WreckProp("SM_FenceStoneSingleS", 0.81f, 0.22f, 0.45f, 42f, 0.08f, 5),
        new WreckProp("SM_BridgeCol", 1.48f, 0.78f, 1f, 14f, 0.12f, 5),
        new WreckProp("SM_BridgeCol", 0.81f, 0.43f, 0.55f, 16f, 0.08f, 4),
        new WreckProp("SM_haywagon", 1.76f, 1.68f, 1f, 55f, 0.79f, 2),
        new WreckProp("SM_BarrelClosed", 1.19f, 0.70f, 1f, 18f, 0.15f, 5),
        new WreckProp("SM_LinenBags", 1.08f, 0.43f, 1f, 16f, 0.08f, 4),
        new WreckProp("SM_TimbersS", 0.95f, 1.96f, 1f, 10f, 0.20f, 3),
        new WreckProp("SM_crate", 0.88f, 0.66f, 1f, 14f, 0.12f, 4),
        new WreckProp("SM_BoxesWithFabricS1", 0.83f, 0.71f, 1f, 12f, 0.11f, 4),
        new WreckProp("SM_WoodenBoxClosed", 0.55f, 0.53f, 1f, 16f, 0.12f, 4),
        new WreckProp("SM_PileOfWoodS1", 0.35f, 0.77f, 1f, 0f, 0.01f, 2),

        // ---- 눕는 것 ----
        //
        // <b>돌기둥 셋은 <c>Roll</c> 로 눕힌다.</b> 90° 로 뉘면 얇은 쪽(0.58m)이 위로 서고
        // 긴 쪽(1.81m)이 바닥에 눕는다 — <b>부러져 굴러 나온 담돌</b>이다. 높이는 배율 × 0.58,
        // y 보정은 배율 × 0.29(뉜 뒤의 반두께)다. 담이 바로 이 조각으로 서 있으므로
        // (<see cref="AddLowWall"/>) 같은 돌이 누워 있는 것이 곧 "담이 무너졌다"가 된다.
        new WreckProp("SM_FenceStoneSingleS", 0.58f, 0.91f, 1f, 6f, 0.29f, 4, 90f),
        new WreckProp("SM_FenceStoneSingleS", 0.41f, 0.63f, 0.7f, 8f, 0.20f, 4, 90f),
        new WreckProp("SM_BridgeCol", 0.56f, 0.56f, 0.5f, 10f, 0.14f, 3, 84f),
        // <b>버팀기둥과 석주도 눕힌다.</b> 마당은 담 너머라 갈 수 없는 땅인데, 선 것만
        // 늘어놓으면 <b>성한 건물이 남은 뜰</b>로 보인다 — 무너진 성이라면 무너진 것이 누워
        // 있어야 한다. 띠(<see cref="CourtyardRubbleProps"/>)가 같은 이유로 눕힌 석재를 절반
        // 넘게 쓰고, 여기서도 같은 부재를 같은 방식으로 뉘어 <b>담 안팎의 어휘를 잇는다</b>.
        // 높이는 뉜 뒤의 두께(배율 × 1.36 · 0.89)이고 <c>Lift</c> 는 그 반이다.
        new WreckProp("SM_CastleWallSupport", 1.09f, 1.98f, 0.8f, 2f, 0.62f, 3, 90f),
        new WreckProp("SM_CastleWallSupport4", 0.95f, 1.73f, 0.7f, 2f, 0.55f, 3, 90f),
        new WreckProp("SM_StoneBridgeColumns", 0.80f, 2.04f, 0.9f, 2f, 0.47f, 3, 90f),
        // 나무 부재는 <b>부서진 문·수레의 잔해</b>다. 그 자체로 이미 "떨어진 것"이라 안 기울인다.
        new WreckProp("SM_WoodenAngle_B", 0.24f, 1.38f, 0.8f, 0f, 0.01f, 2),
        // <b>격자는 0.6배로 줄여 쓴다.</b> 원본 3.71×2.79m 를 그대로 놓으면 살 사이가 벌어져
        // <b>바닥에 뜬 나무 막대 서넛</b>으로 보인다(렌더 확인). 작게 놓으면 살이 촘촘해져
        // 부서진 창살 한 조각으로 읽힌다 — 스테이지 1 잔해 표도 0.55배로 쓴다.
        new WreckProp("SM_WoodenBars", 0.12f, 1.39f, 0.6f, 0f, 0.06f, 2),
        new WreckProp("SM_WoodFromWall", 0.13f, 0.94f, 1.3f, 0f, 0.05f, 2),
        // <b><c>SM_WoodenBar</c> 는 뺐다.</b> 7.25m 짜리 각목이라 0.45배로 줄여도 3.3m 이고
        // 두께가 0.09m 뿐이라, 흩어 놓으면 <b>바닥에 뜬 막대</b> 셋넷이 나란히 눕는다
        // (렌더 확인 — 성문 안쪽에서 갈색 작대기가 평행하게 떠 보였다). 긴 목재는 <b>줄로
        // 놓아야</b> 뜻이 사는 물건이라 흩뿌리기에 안 맞는다.
    };

    /// <summary>
    /// 가중 추첨용 — <see cref="CourtyardWreckProps"/> 를 무게만큼 펼친 인덱스 배열.
    /// <b>선언 순서상 그 표 뒤에 와야 한다</b>(static 필드는 위에서 아래로 초기화된다).
    /// </summary>
    static readonly int[] CourtyardWreckWeighted = BuildWreckWeightedIndex();

    static int[] BuildWreckWeightedIndex()
    {
        var list = new List<int>();
        for (int i = 0; i < CourtyardWreckProps.Length; i++)
            for (int w = 0; w < CourtyardWreckProps[i].Weight; w++)
                list.Add(i);
        return list.ToArray();
    }

    /// <summary>
    /// <b>갈 수 없는 마당 한 구획을 잔해로 채운다.</b> 뼈대는 <see cref="AddUndergrowth"/> 와
    /// 같다(지터드 격자 · 엄폐물/성벽 몸통/기존 프롭 회피) — 다른 것은 두 가지다.
    ///
    /// <para>① <b>높이 상한을 자리마다 잰다</b>(<see cref="MaxPropHeight"/>). 수풀은 전부
    /// 1.2m 아래라 어디에 놓아도 안전했지만, 여기는 5m 짜리 버팀 기둥이 섞여 있어 <b>어디에
    /// 놓느냐가 무엇을 놓을 수 있느냐를 정한다.</b> 그 결과 <b>동선에 가까울수록 낮아지는
    /// 쐐기</b>가 저절로 생기는데, 성벽 아래 띠(<see cref="AddRampartApron"/>)가 같은 규칙에서
    /// 같은 모양을 얻는 것과 같다.</para>
    ///
    /// <para>② <b>무더기를 짓는다.</b> 격자에 하나씩만 놓으면 고르게 흩어져 <b>깔아 놓은
    /// 장식</b>으로 보인다 — 무너진 것은 <b>한 자리에 쏟아져</b> 있어야 한다. 그래서 셋 중
    /// 하나꼴로 곁에 작은 조각을 하나 더 붙인다. 그 조각은 언제나 1.2m 아래라 상한과 무관하다.</para>
    ///
    /// <para><b>콜라이더가 없으므로 여기 놓는 것은 아무것도 막지 않는다</b>
    /// (<c>BattleStageDressing.EnsureProp</c>). 이 함수가 <b>갈 수 없는 마당에만</b> 쓰이는
    /// 이유가 그것이다 — 동선을 좁히는 일은 <see cref="BattleStageLayouts.CoverKind.Debris"/>
    /// 가 <c>Cover</c> 로 한다.</para>
    /// </summary>
    /// <param name="minHeight">
    /// <b>이보다 낮은 것은 되도록 고르지 않는다</b>(상한이 허락하는 한).
    ///
    /// <para>담 바로 뒤 한 줄에 쓴다. 무게대로 뽑으면 낮은 것이 흔해서 <b>1.2m 담 뒤에
    /// 1m 짜리가 깔리고</b>, 그러면 동선에서 볼 때 담 위로 아무것도 안 올라와 마당이
    /// 여전히 빈 땅으로 읽힌다(렌더 확인). 상한은 담 뒤 2m 만 들어가도 3.6m 로 열리므로
    /// (<see cref="MaxPropHeight"/>) 그 여유를 실제로 쓰게 만드는 손잡이다.</para>
    ///
    /// <para>상한이 이 값보다 낮으면 <b>조용히 무시된다</b> — 그 자리는 원래 낮은 것만
    /// 놓을 수 있는 자리이므로 비우는 것보다 낮게라도 채우는 편이 낫다.</para>
    /// </param>
    static void AddCourtyardWreck(
        DressingPlan plan, string prefix, Rect area, float step, float jitter,
        BattleStageLayouts.Layout layout, List<Corridor> bodies, Rect[] reachable,
        float minHeight = 0f)
    {
        const float CoverMargin = 0.4f;

        // <b>0.62 다.</b> 1.0(반지름 합) 이면 물건들이 서로 닿지 않아 <b>일정한 간격</b>으로
        // 늘어서는데, 무너진 더미는 원래 겹쳐 쌓인다. 0.62 면 셋 중 하나쯤이 살짝 물려
        // 한 덩어리로 읽힌다 — 능선을 겹쳐 잇는 <see cref="CragOverlap"/> 과 같은 판단이다.
        const float Pack = 0.62f;

        // 이미 놓인 것들의 밑동. 기존 프롭은 반지름을 모르므로 넉넉하게 1.2m 로 본다 —
        // 손으로 놓은 것은 그 자리의 주인공이라 곁을 비워 두는 편이 맞다.
        var occupied = new List<(Vector2 Point, float Radius)>(plan.Props.Count);
        foreach (PropPlacement p in plan.Props)
            occupied.Add((new Vector2(p.Position.x, p.Position.z), 1.2f));

        int cols = Mathf.Max(1, Mathf.FloorToInt(area.width / step));
        int rows = Mathf.Max(1, Mathf.FloorToInt(area.height / step));

        int serial = 0;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                int cell = r * cols + c;

                float x = area.xMin + (c + 0.5f) * step
                    + (Deterministic(prefix, cell, 0) - 0.5f) * 2f * jitter;
                float z = area.yMin + (r + 0.5f) * step
                    + (Deterministic(prefix, cell, 1) - 0.5f) * 2f * jitter;
                var point = new Vector2(x, z);

                // ① 엄폐물 안 — 거기는 AddLowWall·AddCoverPile 이 이미 채운다.
                bool onCover = false;
                foreach (BattleStageLayouts.Cover cover in layout.Covers)
                {
                    Vector2 d = point - cover.Center;
                    if (Mathf.Abs(d.x) < cover.Size.x * 0.5f + CoverMargin &&
                        Mathf.Abs(d.y) < cover.Size.y * 0.5f + CoverMargin)
                    {
                        onCover = true;
                        break;
                    }
                }
                if (onCover)
                    continue;

                // ② 성벽 몸통 안 — 밑동이 석축을 뚫는다.
                if (InsideAnyWall(bodies, point, 0.8f))
                    continue;

                // ③ 이 자리가 허락하는 높이 안에서 고른다.
                float limit = MaxPropHeight(point, reachable);
                if (!TryPickWreck(prefix, cell, 2, limit, minHeight, out WreckProp kind))
                    continue;

                // ④ 이웃과 겹치는가. 반지름이 제각각이라 <b>둘의 합</b>으로 본다.
                if (TooCrowded(occupied, point, kind.Radius, Pack))
                    continue;

                plan.Props.Add(new PropPlacement(
                    $"{prefix}_{serial:000}", kind.Prefab,
                    new Vector3(x, kind.Lift, z),
                    WreckRotation(prefix + "turn", cell, kind),
                    Vector3.one * kind.Scale));

                occupied.Add((point, kind.Radius));
                serial++;

                // ⑤ 무더기 — 셋 중 하나꼴로 곁에 조각 하나를 더 쏟는다.
                if (Deterministic(prefix + "clump", cell, 0) > 0.34f)
                    continue;

                float angle = Deterministic(prefix + "clump", cell, 1) * Mathf.PI * 2f;
                float reach = kind.Radius + 0.7f
                    + Deterministic(prefix + "clump", cell, 2) * 0.6f;
                var satellite = point + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * reach;

                // 곁가지는 언제나 낮은 것에서 고른다 — 상한과 무관하고, 큰 것이 둘씩 붙으면
                // 무더기가 아니라 <b>쌓아 둔 것</b>으로 보인다.
                if (!TryPickWreck(prefix + "clump", cell, 3, BattleStageLayouts.CoverHeight,
                        0f, out WreckProp small))
                {
                    continue;
                }

                if (InsideAnyWall(bodies, satellite, 0.8f) ||
                    TooCrowded(occupied, satellite, small.Radius, Pack))
                {
                    continue;
                }

                plan.Props.Add(new PropPlacement(
                    $"{prefix}_{serial:000}", small.Prefab,
                    new Vector3(satellite.x, small.Lift, satellite.y),
                    WreckRotation(prefix + "clumpTurn", cell, small),
                    Vector3.one * small.Scale));

                occupied.Add((satellite, small.Radius));
                serial++;
            }
        }
    }

    /// <summary>
    /// 가중 목록을 <b>해시가 정한 자리에서 한 바퀴 훑어</b> 높이 상한에 드는 첫 것을 고른다.
    /// 상한이 넉넉하면 무게 그대로 뽑히고, 빡빡하면 낮은 것만 남는다 — 걸러진 자리에서
    /// 다시 뽑지 않고 <b>목록을 돌리는</b> 것이라 재실행이 같은 값을 낸다(규칙 18 ①).
    /// </summary>
    static bool TryPickWreck(
        string key, int index, int channel, float heightLimit, float minHeight,
        out WreckProp chosen)
    {
        int length = CourtyardWreckWeighted.Length;
        int start = Mathf.Min(
            length - 1, Mathf.FloorToInt(Deterministic(key, index, channel) * length));

        // <b>두 바퀴 돈다.</b> 첫 바퀴는 <paramref name="minHeight"/> 까지 요구하고, 아무것도
        // 없으면 그 요구를 버리고 다시 돈다 — 상한이 낮은 자리에서 <b>비우는 것보다 낮게라도
        // 채우는 편</b>이 낫기 때문이다. 자리를 옮겨 다시 뽑는 것이 아니라 <b>목록만</b>
        // 다시 훑으므로 재실행이 같은 값을 낸다(규칙 18 ①).
        for (int pass = 0; pass < 2; pass++)
        {
            float floor = pass == 0 ? minHeight : 0f;

            for (int i = 0; i < length; i++)
            {
                WreckProp candidate =
                    CourtyardWreckProps[CourtyardWreckWeighted[(start + i) % length]];

                if (candidate.Height <= heightLimit && candidate.Height >= floor)
                {
                    chosen = candidate;
                    return true;
                }
            }

            if (minHeight <= 0.0001f)
                break;
        }

        chosen = default;
        return false;
    }

    /// <summary>
    /// 잔해 한 조각의 회전. yaw 는 언제나 해시로 돌리고, <see cref="WreckProp.Roll"/> 은
    /// 목록이 못 박은 자세에 <see cref="WreckProp.Tilt"/> 만큼의 흔들림만 얹는다 —
    /// <see cref="BandRotation"/> 과 나뉘는 지점이 그것이다.
    /// </summary>
    static Vector3 WreckRotation(string key, int index, WreckProp kind)
    {
        float yaw = Deterministic(key, index, 0) * 360f;
        if (kind.Tilt <= 0.0001f && kind.Roll <= 0.0001f)
            return new Vector3(0f, yaw, 0f);

        return new Vector3(
            (Deterministic(key, index, 1) - 0.5f) * 2f * kind.Tilt,
            yaw,
            kind.Roll + (Deterministic(key, index, 2) - 0.5f) * 2f * kind.Tilt);
    }

    static bool TooCrowded(
        List<(Vector2 Point, float Radius)> occupied, Vector2 point, float radius, float pack)
    {
        foreach ((Vector2 other, float otherRadius) in occupied)
        {
            float gap = (radius + otherRadius) * pack;
            if ((other - point).sqrMagnitude < gap * gap)
                return true;
        }

        return false;
    }

    readonly struct LitterKind
    {
        public LitterKind(string prefab, float scaleMin, float scaleMax, int weight)
        {
            Prefab = prefab;
            ScaleMin = scaleMin;
            ScaleMax = scaleMax;
            Weight = weight;
        }

        public string Prefab { get; }
        public float ScaleMin { get; }
        public float ScaleMax { get; }
        public int Weight { get; }
    }

    /// <summary>
    /// 바닥 클러터 종류와 크기 범위. 크기는 프리팹 native 치수(Unity 실측)에서 역산했다 —
    /// 자갈 <c>SM_StoneSmall1</c> 은 0.13m 라 크게(×1~3), 잡초·목재는 이미 커서 작게 준다.
    /// 무게는 흔한 것(자갈·풀)을 높여 <b>자갈·잡초 바탕에 잔가지·목재 잔해가 드문드문</b> 섞인
    /// 흙길 느낌이 나게 한다. 큰 <c>SM_TimbersS</c>(3.85m·높이 0.95m)는 뺐다 — 클러터로는 너무
    /// 크고, 배경 구조 프롭으로 따로 쓰인다.
    /// </summary>
    static readonly LitterKind[] LitterKinds =
    {
        new LitterKind("SM_StoneSmall1", 1.0f, 3.0f, 6),
        new LitterKind("SM_Grass22", 0.5f, 1.1f, 6),
        new LitterKind("SM_Weed", 0.35f, 0.6f, 4),
        new LitterKind("SM_BranchesSmall1", 0.7f, 1.3f, 2),
        new LitterKind("SM_BranchesSmall2", 0.7f, 1.3f, 2),
        new LitterKind("SM_BranchesSmall4", 0.7f, 1.3f, 2),
        new LitterKind("SM_WoodFromWall", 0.5f, 0.9f, 1),
        new LitterKind("SM_PileOfWoodS1", 0.5f, 0.8f, 1),
        new LitterKind("SM_Rock9", 0.10f, 0.20f, 1),
    };

    /// <summary>
    /// 가중 추첨용 — <see cref="LitterKinds"/> 를 무게만큼 펼친 인덱스 배열.
    /// <b>선언 순서상 <c>LitterKinds</c> 뒤에 와야 한다</b>(static 필드는 위에서 아래로 초기화되고
    /// 이 값이 <c>LitterKinds</c> 를 읽는다).
    /// </summary>
    static readonly int[] LitterWeightedIndex = BuildLitterWeightedIndex();

    static int[] BuildLitterWeightedIndex()
    {
        var list = new List<int>();
        for (int i = 0; i < LitterKinds.Length; i++)
            for (int w = 0; w < LitterKinds[i].Weight; w++)
                list.Add(i);
        return list.ToArray();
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
