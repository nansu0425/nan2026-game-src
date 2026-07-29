using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 전투 씬 세 구역의 <b>지형 설계 데이터</b>. 생성 코드(<see cref="BattleStageGreyboxSetup"/>)와
/// 분리해 둔 이유는 하나다 — <b>레벨 디자인은 숫자를 계속 고치는 작업</b>이고, 그때마다
/// 생성 로직을 읽을 필요가 없어야 하기 때문이다. 여기만 고치면 지형이 바뀐다.
///
/// <para><b>세 구역은 같은 성의 다른 깊이다.</b> 스테이지 1은 성 바깥 진입로, 2는 성벽 안뜰,
/// 3은 본성 내부다. GAME_DESIGN.md §7-3 은 "같은 지형 베이스 + 프롭·조명 변형"을 규정하지만
/// 그 근거는 <i>"Addressables 가 없어 에셋이 전부 초기 다운로드에 들어간다"</i>였다. 세 맵이
/// <b>같은 MedCastle 프리팹 세트를 공유하면 다운로드 증가가 0</b>이고(mesh·texture 는 한 벌),
/// 늘어나는 것은 씬의 transform 데이터 수백 KB 와 제작 시간뿐이다. 그래서 레이아웃만
/// 다르게 간다.</para>
///
/// <para><b>모든 좌표는 stage root 로컬</b>이며 원점이 맵 중앙이다. 세 root 는 X 로 500m 씩
/// 떨어져 있어 서로 절대 보이지 않는다.</para>
/// </summary>
public static class BattleStageLayouts
{
    // ---- 측정에서 유도한 상수 (근거는 각주) --------------------------------

    /// <summary>
    /// 인접 구역 중심 사이의 최소 거리.
    ///
    /// <para><c>EnemyDefinition.aggroRange</c> 가 8m 이고 <c>EnemyController</c> 는
    /// <b>평면 거리만</b> 본다(시야·벽 무관). 구역 반경을 9m 로 보면 플레이어가 A 구역의
    /// B 쪽 끝에 섰을 때 B 의 가장 가까운 적까지가 <c>D − 18</c> 이므로, 이것이 8 이상이려면
    /// <c>D ≥ 24</c> 다. 이 값을 지켜야 "어느 무리와 언제 싸울지를 플레이어가 정한다"는
    /// 개정 3 의 전제가 성립한다.</para>
    ///
    /// <para><b>인접 쌍만이 아니라 모든 쌍에 적용된다</b> — 어그로는 연결 관계를 모르고
    /// 거리만 보기 때문이다.</para>
    /// </summary>
    public const float MinZoneSeparation = 24f;

    /// <summary>
    /// 카메라가 플레이어를 가리기 시작하는 기울기.
    ///
    /// <para>카메라 offset 이 <c>(9, 12, −9)</c> 로 고정이므로 카메라의 지면 투영은 플레이어의
    /// 남동쪽 <c>√(81+81) = 12.73m</c> 지점이고 높이는 12m 다. 카메라→플레이어 시선이 남동
    /// 거리 <c>d</c> 에서 갖는 높이는 <c>12 · d / 12.73 = 0.943 d</c> 이므로, 그보다 높은 것이
    /// 그 자리에 있으면 플레이어를 덮는다.</para>
    /// </summary>
    public const float OcclusionSlope = 12f / 12.7279f;

    /// <summary>카메라가 있는 방향(정규화). 남동 = <c>+X / −Z</c>.</summary>
    public static readonly Vector2 CameraDirection = new Vector2(1f, -1f).normalized;

    /// <summary>
    /// 경사로 각도. <c>CharacterController.slopeLimit</c>(50°)와 NavMesh 기본 에이전트의
    /// <c>maxSlope</c>(45°) <b>양쪽 아래</b>여야 사람과 적이 같은 지형을 같게 읽는다.
    /// </summary>
    public const float RampAngleDegrees = 20f;

    /// <summary>경계벽 높이. 카메라 반대편에만 그린다.</summary>
    public const float WallHeight = 4f;

    /// <summary>카메라 쪽 경계에 덧대는 턱. 바닥 끝이 낭떠러지로 읽히지 않게만 한다.</summary>
    public const float CurbHeight = 0.5f;

    public const float WallThickness = 1f;

    // ---- 타입 --------------------------------------------------------------

    public enum WallVisibility
    {
        /// <summary>바깥 법선이 카메라 쪽이면 숨기고 아니면 그린다.</summary>
        Auto,

        /// <summary>낮아서 가릴 수 없는 것(다리 난간 등)은 양쪽 다 그린다.</summary>
        Always,
    }

    public readonly struct Wall
    {
        public Wall(Vector2 a, Vector2 b, float height = WallHeight,
            WallVisibility visibility = WallVisibility.Auto)
        {
            A = a;
            B = b;
            Height = height;
            Visibility = visibility;
        }

        public Vector2 A { get; }
        public Vector2 B { get; }
        public float Height { get; }
        public WallVisibility Visibility { get; }
    }

    /// <summary>
    /// 적 한 무리가 배치되는 영역(개정 3 의 "배치 구역"). 중심 사이 거리가
    /// <see cref="MinZoneSeparation"/> 이상이어야 무리 단위 어그로가 성립한다.
    /// </summary>
    public readonly struct Zone
    {
        public Zone(string name, Vector2 center, Vector2 size, float height = 0f)
        {
            Name = name;
            Center = center;
            Size = size;
            Height = height;
        }

        public string Name { get; }
        public Vector2 Center { get; }
        public Vector2 Size { get; }

        /// <summary>이 구역 바닥의 y. 고지대 구역은 0 이 아니다.</summary>
        public float Height { get; }
    }

    /// <summary>지면보다 올라간 단. 윗면이 <see cref="Height"/> 다.</summary>
    public readonly struct Platform
    {
        public Platform(string name, Vector2 center, Vector2 size, float height)
        {
            Name = name;
            Center = center;
            Size = size;
            Height = height;
        }

        public string Name { get; }
        public Vector2 Center { get; }
        public Vector2 Size { get; }
        public float Height { get; }
    }

    /// <summary>
    /// 낮은 엄폐물·칸막이. <b>구역의 경계를 눈에 보이게 만드는 것이 주 임무</b>다 — 어그로는
    /// 거리로만 걸리므로 시야를 끊을 필요가 없고(<c>EnemyController</c>), 따라서 높은 벽 대신
    /// 낮은 것으로 "여기가 다른 마당"이라고만 말하면 된다.
    ///
    /// <para>높이를 1.2m 로 고정한 이유는 오클루전이다 — <c>0.943 × 거리</c> 규칙에서 1.2m 는
    /// 남동 1.3m 밖이면 절대 못 가린다. 즉 <b>어디에 놓아도 안전한 유일한 높이대</b>이고,
    /// 그래서 지상 구조는 전부 이 높이로 만든다.</para>
    /// </summary>
    public readonly struct Cover
    {
        public Cover(string name, Vector2 center, Vector2 size, float ground = 0f)
        {
            Name = name;
            Center = center;
            Size = size;
            Ground = ground;
        }

        public string Name { get; }
        public Vector2 Center { get; }
        public Vector2 Size { get; }

        /// <summary>이 엄폐물이 서 있는 바닥의 y. 고지대 위에 놓으면 0 이 아니다.</summary>
        public float Ground { get; }
    }

    public const float CoverHeight = 1.2f;

    /// <summary>
    /// 구역 안 적 배치 지점의 상대 위치(구역 크기에 대한 비율). <b>레이아웃 데이터로 둔 이유</b>는
    /// 검증이 이걸 알아야 하기 때문이다 — 엄폐물이 배치 지점을 덮으면 적이 벽 안에 갇히는데,
    /// 그건 눈으로 보이지 않고 NavMesh 를 구운 뒤에야 드러난다.
    /// </summary>
    public static readonly Vector2[] SpawnPattern =
    {
        new(-0.26f, -0.20f),
        new(0.26f, -0.08f),
        new(0.02f, 0.27f),
    };

    /// <summary>구역 안 <paramref name="index"/> 번째 배치 지점의 로컬 좌표.</summary>
    public static Vector3 SpawnPosition(Zone zone, int index)
    {
        Vector2 offset = SpawnPattern[index];
        return new Vector3(
            zone.Center.x + offset.x * zone.Size.x,
            zone.Height,
            zone.Center.y + offset.y * zone.Size.y);
    }

    public readonly struct Ramp
    {
        public Ramp(string name, Vector3 low, Vector3 high, float width = 5f)
        {
            Name = name;
            Low = low;
            High = high;
            Width = width;
        }

        public string Name { get; }
        public Vector3 Low { get; }
        public Vector3 High { get; }
        public float Width { get; }
    }

    public sealed class Layout
    {
        public int Index;
        public string Title;

        /// <summary>Terrain 이 덮는 범위(맵 경계보다 약간 넓게).</summary>
        public Vector2 TerrainMin;
        public Vector2 TerrainMax;

        public Wall[] Walls;
        public Zone[] Zones;
        public Platform[] Platforms;
        public Cover[] Covers;
        public Ramp[] Ramps;

        /// <summary>
        /// 구역 사이 이동 경로. 지면이 Terrain 이던 동안에는 이 선분을 따라 흙길 splat 을
        /// 칠했지만, 지면이 mesh 가 되면서 <b>그리는 쪽은 사라졌다.</b> 값은 설계 데이터로
        /// 남겨 둔다 — 어느 구역이 어느 구역과 이어지는지가 레벨 디자인의 전제다.
        /// </summary>
        public (int From, int To)[] Paths;

        public Vector3 PlayerStart;
        public float PlayerStartYaw;
        public Vector3 Portal;

        /// <summary>
        /// 이 구역에서 전리품을 들고 있는 적의 수(§7-1 — 3 / 3 / 4). 필드에 미리
        /// 깔아 두던 <c>Loot[]</c> 좌표를 <b>대체한다</b> — §5-2 의 사전 배정은 원래
        /// "몬스터가 죽으며 떨군다"이고, 필드 배치는 적이 없던 동안의 임시였다.
        /// 어느 적이 드는지는 <see cref="PlacedEnemyManager"/> 가 스테이지 시작 시
        /// 무작위로 뽑으므로 여기서는 개수만 정한다.
        /// </summary>
        public int LootDropCount;

        /// <summary>
        /// 이 구역에 배치되는 적의 총 수. 구역마다
        /// <see cref="SpawnPattern"/> 자리가 하나씩 차므로 구역 수의 배수다.
        /// </summary>
        public int EnemyCount => Zones.Length * SpawnPattern.Length;

        /// <summary>
        /// 이 구역 지면의 재질 이름 — <c>Grass</c> 또는 <c>Cobblestone</c>.
        /// <c>BattleStageGreyboxSetup.GroundSurfaceFor</c> 가 텍스처와 밝기로 옮긴다.
        /// (Terrain 시절 terrain layer 이름이었고, 값은 그대로 이어받았다.)
        /// </summary>
        public string BaseLayer;

        public Vector2 TerrainSize => TerrainMax - TerrainMin;
    }

    // ---- 스테이지 1 — 성 바깥 진입로 ----------------------------------------

    /// <summary>
    /// <b>선형이라 길을 잃지 않는다 = 튜토리얼.</b> 구역 3개가 남→북 일렬이고 사이를 돌다리와
    /// 언덕길이 잇는다. 적이 길목에서 일렬로 오므로 지진 파동(스킬 3)의 자리가 자연히 생긴다.
    ///
    /// <para>북쪽 끝은 <b>닫힌 성문</b>이다 — <c>SM_Gate</c> 가 9.2m 라 통과용으로 쓰면
    /// 9.8m 이내를 가리지만, 맵 끝에 두고 지나가지 않으면 배경 실루엣으로만 작동한다.</para>
    /// </summary>
    static Layout BuildStage1()
    {
        const float ravineFrom = -21f;   // 다리가 걸치는 구간
        const float ravineTo = -7f;
        const float bridgeHalfWidth = 4.5f;
        const float gateFieldHeight = 2.5f;

        return new Layout
        {
            Index = 1,
            Title = "성 바깥 진입로",
            TerrainMin = new Vector2(-22f, -41f),
            TerrainMax = new Vector2(22f, 38f),

            // Terrain 이던 동안 이 값은 <b>길 밑에 깔린 바탕</b>이었고, 실제로 화면을 채운
            // 것은 그 위에 칠한 흙길과 자갈 얼룩이었다. 지면이 mesh 가 되며 재질이 한 장으로
            // 줄었으므로, 바탕이 아니라 <b>실제로 보이던 쪽</b>인 흙을 고른다 —
            // Grass(밝기 0.283)를 그대로 쓰면 성 바깥이 디테일 없는 검은 바닥이 된다.
            BaseLayer = "BrownMud",

            // 경계는 사각형이 아니라 다리 목에서 9m 로 좁아지는 폴리곤이다.
            // 시계 반대 방향으로 돌며, 바깥 법선이 카메라 쪽(+X/−Z)이면 자동으로 숨는다.
            Walls = new[]
            {
                // 남쪽(카메라 뒤) — 야영지 아래
                new Wall(new Vector2(-15f, -36f), new Vector2(15f, -36f)),
                // 동쪽 야영지 구간
                new Wall(new Vector2(15f, -36f), new Vector2(15f, ravineFrom)),
                // 다리 목으로 좁아지는 어깨
                new Wall(new Vector2(15f, ravineFrom), new Vector2(bridgeHalfWidth, ravineFrom)),
                // 다리 난간(동) — 1.2m 라 6.4m 밖이면 못 가린다. 양쪽 다 그린다.
                new Wall(new Vector2(bridgeHalfWidth, ravineFrom), new Vector2(bridgeHalfWidth, ravineTo),
                    1.2f, WallVisibility.Always),
                new Wall(new Vector2(bridgeHalfWidth, ravineTo), new Vector2(16f, ravineTo)),
                // 동쪽 외곽 마당 구간
                new Wall(new Vector2(16f, ravineTo), new Vector2(16f, 16f)),
                new Wall(new Vector2(16f, 16f), new Vector2(13f, 16f)),
                new Wall(new Vector2(13f, 16f), new Vector2(13f, 33f)),
                // 북쪽 — 성문·성벽이 서는 자리
                new Wall(new Vector2(13f, 33f), new Vector2(-15f, 33f)),
                // 서쪽으로 돌아 내려온다
                new Wall(new Vector2(-15f, 33f), new Vector2(-15f, 16f)),
                new Wall(new Vector2(-15f, 16f), new Vector2(-18f, 16f)),
                new Wall(new Vector2(-18f, 16f), new Vector2(-18f, ravineTo)),
                new Wall(new Vector2(-18f, ravineTo), new Vector2(-bridgeHalfWidth, ravineTo)),
                new Wall(new Vector2(-bridgeHalfWidth, ravineTo), new Vector2(-bridgeHalfWidth, ravineFrom),
                    1.2f, WallVisibility.Always),
                new Wall(new Vector2(-bridgeHalfWidth, ravineFrom), new Vector2(-15f, ravineFrom)),
                new Wall(new Vector2(-15f, ravineFrom), new Vector2(-15f, -36f)),
            },

            Zones = new[]
            {
                new Zone("Zone1_Camp", new Vector2(0f, -28f), new Vector2(26f, 14f)),
                new Zone("Zone2_OuterYard", new Vector2(0f, 0f), new Vector2(30f, 14f)),
                new Zone("Zone3_GateField", new Vector2(-2f, 24f), new Vector2(24f, 14f), gateFieldHeight),
            },

            Platforms = new[]
            {
                // 성문 앞 단 — 성문이 높은 자리에 있어 마지막에 한 번 올라간다.
                new Platform("Plat_GateField", new Vector2(-1f, 25f), new Vector2(26f, 16f), gateFieldHeight),
            },

            // 야영지의 짐더미와 마당의 낮은 담. 튜토리얼 구역이라 <b>일부러 성기게</b> 둔다 —
            // 첫 30초에 조작을 익혀야 하는데 장애물이 많으면 이동이 답답해진다.
            Covers = new[]
            {
                new Cover("Cover_CampWagon", new Vector2(-12f, -31f), new Vector2(4f, 2.5f)),
                new Cover("Cover_CampWood", new Vector2(8f, -24f), new Vector2(2.5f, 5f)),
                new Cover("Cover_YardWest", new Vector2(-12f, 3f), new Vector2(3f, 8f)),
                new Cover("Cover_YardEast", new Vector2(12f, -2f), new Vector2(3f, 7f)),
                new Cover("Cover_YardNorth", new Vector2(8f, 11f), new Vector2(7f, 2.5f)),
                new Cover("Cover_GateCrates", new Vector2(6f, 30f), new Vector2(3f, 3f), gateFieldHeight),
            },

            Ramps = new[]
            {
                // 2.5m / tan20° = 6.87m
                new Ramp("Ramp_GateField",
                    new Vector3(-1f, 0f, 10.1f), new Vector3(-1f, gateFieldHeight, 17f), 7f),
            },

            Paths = new[] { (0, 1), (1, 2) },

            PlayerStart = new Vector3(6f, 0f, -32f),
            PlayerStartYaw = 0f,   // 북(+Z)을 본다 = 화면 안쪽
            Portal = new Vector3(-6f, gateFieldHeight, 29f),
            LootDropCount = 3,
        };
    }

    // ---- 스테이지 2 — 성벽 안뜰 ---------------------------------------------

    /// <summary>
    /// <b>여기서 처음 고지대가 등장한다.</b> 지상 구역 셋에 <b>성벽 위 순찰로</b> 하나가
    /// 얹혀 배치 구역이 넷이 된다. §7-1 의 "스테이지 2 = 사격형 + 엘리트 1"과 대응하며,
    /// 사격형을 순찰로에 올려 두면 "먼저 올라가 정리할 것인가"라는 판단이 생겨
    /// <b>도약 강타(스킬 2)의 존재 이유가 증명된다</b>(§7-3).
    ///
    /// <para>순찰로는 ㄱ자(서+북)이고 <b>양 끝에 경사로가 하나씩</b> 있어 막다른 길이 아니다.
    /// 성벽 자체는 5.9m 라 순찰로(3.5m)보다 2.4m 높아 흉벽 역할을 한다 — 실제 성의
    /// wall-walk 구조와 같다.</para>
    /// </summary>
    static Layout BuildStage2()
    {
        const float rampartHeight = 3.5f;
        const float wellHeight = 1.2f;
        const float run = rampartHeight / 0.36397f;   // tan20° = 0.36397 → 9.62m

        return new Layout
        {
            Index = 2,
            Title = "성벽 안뜰",
            TerrainMin = new Vector2(-34f, -34f),
            TerrainMax = new Vector2(32f, 32f),
            BaseLayer = "Cobblestone",

            // 사다리꼴 칠각형 — 성문 쪽(남)이 30m 로 좁고 본성 쪽(북)이 46m 로 넓다.
            // <b>좁아졌다 넓어지는 압축→해방</b>이 진입 연출이 되고, 네 모서리를 대각으로
            // 자른 것은 실제 성의 모서리 타워 자리를 흉내 낸 것이다. 사각형 상자로 보이던
            // 문제가 여기서 사라진다.
            Walls = new[]
            {
                new Wall(new Vector2(-14f, -28f), new Vector2(16f, -28f)),   // 남 (카메라 뒤)
                new Wall(new Vector2(16f, -28f), new Vector2(26f, -16f)),    // 남동 모서리
                new Wall(new Vector2(26f, -16f), new Vector2(26f, 12f)),     // 동 (카메라 쪽)
                new Wall(new Vector2(26f, 12f), new Vector2(18f, 26f)),      // 북동 모서리
                new Wall(new Vector2(18f, 26f), new Vector2(-28f, 26f)),     // 북 (보인다)
                new Wall(new Vector2(-28f, 26f), new Vector2(-28f, -18f)),   // 서 (보인다)
                new Wall(new Vector2(-28f, -18f), new Vector2(-14f, -28f)),  // 남서 모서리
            },

            Zones = new[]
            {
                new Zone("Zone1_InnerGate", new Vector2(14f, -14f), new Vector2(18f, 16f)),
                new Zone("Zone2_Stable", new Vector2(14f, 12f), new Vector2(18f, 16f)),
                new Zone("Zone3_Storehouse", new Vector2(-12f, -12f), new Vector2(18f, 16f)),
                // 순찰로 서쪽 팔 — 사격형 자리
                new Zone("Zone4_Rampart", new Vector2(-25.5f, 14f), new Vector2(5f, 20f), rampartHeight),
            },

            Platforms = new[]
            {
                // ㄱ자 순찰로. 서쪽 팔과 북쪽 팔이 모서리에서 만난다.
                new Platform("Plat_RampartWest", new Vector2(-25.5f, 11f), new Vector2(5f, 30f), rampartHeight),
                new Platform("Plat_RampartNorth", new Vector2(-12f, 23.5f), new Vector2(32f, 5f), rampartHeight),
                // 중앙 우물 광장 — 낮은 단이라 가리지 않으면서 동선을 갈라 고리를 만든다.
                new Platform("Plat_WellCourt", new Vector2(0f, 0f), new Vector2(12f, 12f), wellHeight),
            },

            // 마구간·창고의 낮은 담. 구역 셋의 경계를 눈에 보이게 만들되 <b>양 끝을 터 둬</b>
            // 어느 쪽으로도 돌아갈 수 있게 한다(§7-3 "막다른 길 금지"의 지상판).
            Covers = new[]
            {
                new Cover("Cover_StableRow", new Vector2(19f, 2f), new Vector2(2.5f, 10f)),
                new Cover("Cover_StablePen", new Vector2(4f, 17f), new Vector2(12f, 2.5f)),
                new Cover("Cover_StoreRow", new Vector2(-17f, -4f), new Vector2(2.5f, 12f)),
                new Cover("Cover_StoreCrates", new Vector2(-7f, -19f), new Vector2(10f, 2.5f)),
                new Cover("Cover_GateBarrels", new Vector2(12f, -22f), new Vector2(3f, 3f)),
                new Cover("Cover_WellEast", new Vector2(9f, -6f), new Vector2(2.5f, 6f)),
                new Cover("Cover_WellWest", new Vector2(-9f, 6f), new Vector2(2.5f, 6f)),
            },

            Ramps = new[]
            {
                // 서쪽 팔 남단 — 지상에서 올라간다
                new Ramp("Ramp_RampartSouth",
                    new Vector3(-25.5f, 0f, -4f - run), new Vector3(-25.5f, rampartHeight, -4f)),
                // 북쪽 팔 동단 — 반대편 출구
                new Ramp("Ramp_RampartEast",
                    new Vector3(4f + run, 0f, 23.5f), new Vector3(4f, rampartHeight, 23.5f)),
                // 우물 광장 오르내림 (1.2m / tan20° = 3.3m)
                new Ramp("Ramp_WellSouth",
                    new Vector3(0f, 0f, -9.3f), new Vector3(0f, wellHeight, -6f), 6f),
                new Ramp("Ramp_WellNorth",
                    new Vector3(0f, 0f, 9.3f), new Vector3(0f, wellHeight, 6f), 6f),
            },

            Paths = new[] { (0, 1), (0, 2), (1, 3), (2, 3) },

            // 경계에 바짝 붙이면 카메라가 턱만 비추므로 한 걸음 안쪽에서 시작한다.
            PlayerStart = new Vector3(16f, 0f, -17f),
            PlayerStartYaw = 315f,   // 북서를 본다
            // 포탈을 순찰로 북쪽 팔 서단에 둬 반드시 성벽을 한 번 오르게 만든다.
            Portal = new Vector3(-25.5f, rampartHeight, 23.5f),
            LootDropCount = 3,
        };
    }

    // ---- 스테이지 3 — 본성 내부 ---------------------------------------------

    /// <summary>
    /// <b>ㄱ자로 꺾어 들어가는 성채.</b> 남쪽 회랑을 서쪽 끝까지 걸어간 뒤 모서리에서 북으로
    /// 꺾어 본성 앞까지 올라간다. 구역 다섯이 사슬처럼 24~26m 간격으로 이어져 있어
    /// <b>순회 동선이 가장 짧고</b>(정사각 배치의 절반), 가장 깊은 곳이 물리적으로도 가장 먼
    /// 곳이 된다.
    ///
    /// <para><b>선형이지만 막다른 길은 아니다.</b> 남쪽 회랑 한가운데에 통과 불가 덩어리
    /// (<c>Cover_InnerBlock</c>)를 두어 그 위아래로 <b>두 갈래</b>가 생긴다. 다수 적에게 몰릴 때
    /// 빠져나갈 길이 있어야 높이차와 좁은 길이 함정이 아니라 재미가 된다(§7-3).</para>
    ///
    /// <para>서쪽 팔 전체가 <b>y=+3 의 상단</b>이라 진입로(경사로) 둘을 남쪽 입구에 나란히 둔다.
    /// 최심부(⑤)가 <b>북서 끝</b>이라 카메라 정반대다 — 32m 짜리 <c>SM_CastleSqareTower</c> 를
    /// 그 뒤에 세워도 절대 가리지 않고 배경 실루엣이 된다.</para>
    /// </summary>
    static Layout BuildStage3()
    {
        const float upperHeight = 3f;
        const float run = upperHeight / 0.36397f;   // 8.24m
        const float upperEdge = -2f;                // 상단이 시작하는 z

        return new Layout
        {
            Index = 3,
            Title = "본성 내부",
            TerrainMin = new Vector2(-38f, -38f),
            TerrainMax = new Vector2(50f, 52f),
            BaseLayer = "Cobblestone",

            // ㄱ자 — 남쪽 팔(z −30~−4)과 서쪽 팔(x −30~−4)이 모서리에서 만난다.
            // 안쪽 모서리 바깥(x −4~42, z −4~44)은 플레이 영역이 아니다.
            Walls = new[]
            {
                new Wall(new Vector2(-30f, -30f), new Vector2(42f, -30f)),   // 남 (카메라 뒤)
                new Wall(new Vector2(42f, -30f), new Vector2(42f, -4f)),     // 동 (카메라 쪽)
                new Wall(new Vector2(42f, -4f), new Vector2(-4f, -4f)),      // 남쪽 팔 북벽 (보인다)
                new Wall(new Vector2(-4f, -4f), new Vector2(-4f, 44f)),      // 서쪽 팔 동벽 (카메라 쪽)
                new Wall(new Vector2(-4f, 44f), new Vector2(-30f, 44f)),     // 북 (보인다)
                new Wall(new Vector2(-30f, 44f), new Vector2(-30f, -30f)),   // 서 (보인다)
            },

            Zones = new[]
            {
                new Zone("Zone1_EntryHall", new Vector2(32f, -17f), new Vector2(16f, 16f)),
                new Zone("Zone2_SouthCloister", new Vector2(6f, -17f), new Vector2(16f, 16f)),
                new Zone("Zone3_CornerCourt", new Vector2(-18f, -17f), new Vector2(16f, 16f)),
                new Zone("Zone4_WestUpper", new Vector2(-18f, 7f), new Vector2(16f, 16f), upperHeight),
                new Zone("Zone5_KeepPlaza", new Vector2(-18f, 31f), new Vector2(16f, 16f), upperHeight),
            },

            Platforms = new[]
            {
                // 서쪽 팔 전체가 상단이다. ④ 와 ⑤ 가 같은 단 위에 있으므로 그 사이에는
                // 높이 장벽이 없고, 대신 24m 라는 거리가 무리를 갈라 놓는다.
                new Platform("Plat_WestUpper", new Vector2(-17f, 21f), new Vector2(26f, 46f), upperHeight),
            },

            Covers = new[]
            {
                // 남쪽 회랑을 두 갈래로 가르는 덩어리 — 이것이 이 맵의 유일한 고리다.
                new Cover("Cover_InnerBlock", new Vector2(-6f, -18f), new Vector2(8f, 12f)),
                // ① 입구 ↔ ② 남쪽 회랑 칸막이. 북쪽에 폭 10m 문을 남긴다.
                new Cover("Cover_EntryDivider", new Vector2(19f, -21f), new Vector2(2.5f, 14f)),
                // 모서리 중정의 엄폐
                new Cover("Cover_CornerBox", new Vector2(-24f, -17f), new Vector2(3f, 3f)),
                // 고지대 위 엄폐 — 사격형이 숨을 자리
                new Cover("Cover_UpperBox", new Vector2(-24f, 16f), new Vector2(3f, 5f), upperHeight),
                new Cover("Cover_KeepStatue", new Vector2(-10f, 26f), new Vector2(3f, 3f), upperHeight),
            },

            Ramps = new[]
            {
                // 상단 진입로 둘. 나란히 두되 16m 떨어뜨려 한쪽이 막혀도 다른 쪽이 산다.
                new Ramp("Ramp_UpperWest",
                    new Vector3(-25f, 0f, upperEdge - run), new Vector3(-25f, upperHeight, upperEdge)),
                new Ramp("Ramp_UpperEast",
                    new Vector3(-13f, 0f, upperEdge - run), new Vector3(-13f, upperHeight, upperEdge)),
            },

            Paths = new[] { (0, 1), (1, 2), (2, 3), (3, 4) },

            PlayerStart = new Vector3(36f, 0f, -22f),
            PlayerStartYaw = 270f,   // 서(−X)를 본다 = 회랑 안쪽
            Portal = new Vector3(-24f, upperHeight, 38f),
            LootDropCount = 4,
        };
    }

    // ---- 접근자 ------------------------------------------------------------

    static Layout[] cached;

    public static Layout[] All
    {
        get
        {
            cached ??= new[] { BuildStage1(), BuildStage2(), BuildStage3() };
            return cached;
        }
    }

    public static Layout Get(int stage) => All[Mathf.Clamp(stage, 1, All.Length) - 1];

    public static int StageCount => All.Length;

    // ---- 자기 검증 ---------------------------------------------------------

    /// <summary>
    /// 설계가 스스로 정한 규칙을 지키는지 검사한다. <b>눈으로 재지 않고 기계가 확인한다</b> —
    /// 좌표를 손으로 옮길 때마다 24m 이격과 오클루전을 다시 계산하는 것은 사람이 못 한다.
    /// </summary>
    /// <returns>위반 목록. 비어 있으면 통과.</returns>
    public static List<string> Validate(Layout layout)
    {
        List<string> problems = new();

        // ① 모든 구역 쌍이 24m 이상 떨어져 있는가.
        //    인접 쌍만이 아니라 모든 쌍이다 — 어그로는 연결 관계를 모르고 거리만 본다.
        for (int i = 0; i < layout.Zones.Length; i++)
        {
            for (int j = i + 1; j < layout.Zones.Length; j++)
            {
                float distance = Vector2.Distance(
                    layout.Zones[i].Center, layout.Zones[j].Center);
                if (distance < MinZoneSeparation)
                {
                    problems.Add(
                        $"구역 이격 미달: {layout.Zones[i].Name} ↔ {layout.Zones[j].Name} " +
                        $"= {distance:0.0}m (최소 {MinZoneSeparation}m). " +
                        "어그로가 연쇄로 터져 각개격파 판단이 사라진다.");
                }
            }
        }

        // ② 구역 중심에서 남동쪽으로 볼 때, 시선을 덮는 구조물이 있는가.
        //    검사 대상은 사람이 올라가는 단(Platform)과 경계벽이다.
        foreach (Zone zone in layout.Zones)
        {
            Vector3 eye = new(zone.Center.x, zone.Height, zone.Center.y);

            foreach (Platform platform in layout.Platforms)
            {
                // 구역 자신을 떠받치는 단은 건너뛴다.
                if (Mathf.Approximately(platform.Height, zone.Height) &&
                    Contains(platform, zone.Center))
                {
                    continue;
                }

                float clearance = OcclusionClearance(
                    eye, platform.Center, platform.Size, platform.Height);
                if (clearance < 0f)
                {
                    problems.Add(
                        $"오클루전: {zone.Name} 에서 {platform.Name} 이(가) 카메라 시선을 " +
                        $"{-clearance:0.0}m 만큼 덮는다.");
                }
            }
        }

        // ③ 엄폐물이 적 배치 지점을 덮지 않는가.
        //    덮으면 그 적은 블록 안에서 시작해 NavMesh 에 올라가지 못하고, 그 사실은
        //    베이크한 뒤 경로를 계산해 봐야만 드러난다. 여기서 미리 막는다.
        if (layout.Covers != null)
        {
            const float clearance = 1.2f;   // 에이전트 반지름(0.5) + 여유

            foreach (Zone zone in layout.Zones)
            {
                for (int i = 0; i < SpawnPattern.Length; i++)
                {
                    Vector3 spawn = SpawnPosition(zone, i);
                    Vector2 flat = new(spawn.x, spawn.z);

                    foreach (Cover cover in layout.Covers)
                    {
                        // 다른 층에 있으면 겹칠 수 없다.
                        if (!Mathf.Approximately(cover.Ground, zone.Height))
                            continue;

                        Vector2 delta = flat - cover.Center;
                        float overlapX = cover.Size.x * 0.5f + clearance - Mathf.Abs(delta.x);
                        float overlapZ = cover.Size.y * 0.5f + clearance - Mathf.Abs(delta.y);
                        if (overlapX > 0f && overlapZ > 0f)
                        {
                            problems.Add(
                                $"배치 지점 막힘: {cover.Name} 이(가) {zone.Name}/Spawn_{i + 1:00} " +
                                $"({flat.x:0.0}, {flat.y:0.0}) 을 덮는다. " +
                                "그 적은 NavMesh 에 올라가지 못한다.");
                        }
                    }
                }
            }
        }

        // ④ 엄폐물이 경사로를 막지 않는가. 경사로가 막히면 고지대가 통째로 닫혀
        //    "진입로 2개 이상"(§7-3)이 무너지는데, 이것도 베이크 뒤에야 드러난다.
        if (layout.Covers != null)
        {
            foreach (Ramp ramp in layout.Ramps)
            {
                Vector2 low = new(ramp.Low.x, ramp.Low.z);
                Vector2 high = new(ramp.High.x, ramp.High.z);

                foreach (Cover cover in layout.Covers)
                {
                    // 경사로를 따라 조밀하게 짚어 가며 엄폐물 사각형과 겹치는지 본다.
                    const int steps = 24;
                    bool blocked = false;
                    for (int s = 0; s <= steps && !blocked; s++)
                    {
                        Vector2 point = Vector2.Lerp(low, high, s / (float)steps);
                        Vector2 delta = point - cover.Center;
                        blocked =
                            Mathf.Abs(delta.x) < cover.Size.x * 0.5f + ramp.Width * 0.5f &&
                            Mathf.Abs(delta.y) < cover.Size.y * 0.5f + ramp.Width * 0.5f;
                    }

                    if (blocked)
                    {
                        problems.Add(
                            $"경사로 막힘: {cover.Name} 이(가) {ramp.Name} 위에 걸친다. " +
                            "고지대 진입로가 닫힌다.");
                    }
                }
            }
        }

        // ⑤ 전리품 수가 배치 수를 넘지 않는가. 넘으면 그 스테이지에서 §7-1 이 정한
        //    개수를 못 채우고, 증강 획득 횟수(§5-3 의 한 판 12회)가 조용히 줄어든다.
        if (layout.LootDropCount > layout.EnemyCount)
        {
            problems.Add(
                $"전리품 수({layout.LootDropCount})가 배치 수({layout.EnemyCount})보다 " +
                "많다. 그만큼 획득 기회가 사라진다.");
        }

        // ⑥ 포탈·시작점이 경계 안에 있는가 (대충이라도 벗어나면 즉시 안다).
        Bounds bounds = new(
            new Vector3(
                (layout.TerrainMin.x + layout.TerrainMax.x) * 0.5f, 0f,
                (layout.TerrainMin.y + layout.TerrainMax.y) * 0.5f),
            new Vector3(layout.TerrainSize.x, 100f, layout.TerrainSize.y));

        if (!bounds.Contains(new Vector3(layout.PlayerStart.x, 0f, layout.PlayerStart.z)))
            problems.Add("PlayerStart 가 Terrain 범위 밖이다.");
        if (!bounds.Contains(new Vector3(layout.Portal.x, 0f, layout.Portal.z)))
            problems.Add("Portal 이 Terrain 범위 밖이다.");

        // ⑦ 경사로 각도가 CharacterController·NavMesh 양쪽 아래인가.
        foreach (Ramp ramp in layout.Ramps)
        {
            Vector3 delta = ramp.High - ramp.Low;
            float horizontal = new Vector2(delta.x, delta.z).magnitude;
            if (horizontal <= 0.01f)
            {
                problems.Add($"{ramp.Name}: 수평 이동이 없어 경사로가 아니라 벽이다.");
                continue;
            }

            float angle = Mathf.Atan2(delta.y, horizontal) * Mathf.Rad2Deg;
            if (angle > 44f)
            {
                problems.Add(
                    $"{ramp.Name}: 경사 {angle:0.0}° — NavMesh maxSlope(45°)를 넘어 " +
                    "적이 오르지 못한다.");
            }
        }

        return problems;
    }

    static bool Contains(Platform platform, Vector2 point)
    {
        Vector2 delta = point - platform.Center;
        return Mathf.Abs(delta.x) <= platform.Size.x * 0.5f &&
               Mathf.Abs(delta.y) <= platform.Size.y * 0.5f;
    }

    /// <summary>
    /// 구조물이 시선 아래로 얼마나 여유를 두는지. 음수면 그만큼 덮는다.
    ///
    /// <para>구조물의 <b>가장 카메라 쪽 모서리</b>를 기준으로 본다 — 그 지점이 시선에 가장
    /// 가깝기 때문이다. 눈보다 남동쪽에 있지 않으면(= 카메라 반대편이면) 애초에 가릴 수 없다.</para>
    /// </summary>
    static float OcclusionClearance(Vector3 eye, Vector2 center, Vector2 size, float height)
    {
        // 구조물의 네 모서리 중 카메라 방향으로 가장 먼(= 시선에 가장 가까운) 것을 찾는다.
        float best = float.NegativeInfinity;
        Vector2 half = size * 0.5f;

        for (int sx = -1; sx <= 1; sx += 2)
        {
            for (int sz = -1; sz <= 1; sz += 2)
            {
                Vector2 corner = center + new Vector2(half.x * sx, half.y * sz);
                Vector2 toCorner = corner - new Vector2(eye.x, eye.z);
                float along = Vector2.Dot(toCorner, CameraDirection);
                if (along > best)
                    best = along;
            }
        }

        // 카메라 반대편이면 시선 밖이라 가릴 수 없다.
        if (best <= 0.01f)
            return float.PositiveInfinity;

        float sightHeight = eye.y + OcclusionSlope * best;
        return sightHeight - height;
    }
}
