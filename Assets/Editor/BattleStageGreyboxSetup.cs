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
/// 안뜰(지상 4구역), 3 은 본성 내부(ㄱ자 사슬)다. 셋이 같은 MedCastle 에셋 세트를 쓰므로
/// 다운로드 비용은 늘지 않는다 — 자세한 근거는 <see cref="BattleStageLayouts"/> 주석.</para>
///
/// <para><b>세 맵 모두 평면이다.</b> 단(Platform)과 경사로(Ramp)를 만드는 코드는 아래에
/// 그대로 있지만 레이아웃이 빈 배열을 주므로 아무것도 만들지 않고,
/// <see cref="PruneChildren"/> 이 옛 오브젝트를 치운다. 평면 전제 자체는
/// <c>BattleStageLayouts.Validate</c> 규칙 ⑧ 이 지킨다.</para>
///
/// <para><b>지면은 mesh 다 — Terrain 이 아니다.</b> 구역마다 built-in Plane 하나에
/// <c>MeshCollider</c> 를 달아 깐다(<c>SampleSceneChanpago</c> 의 <c>Ground</c> 와 같은 구성).
/// 원래는 Terrain 이었고 4-layer splat 으로 길·마모를 칠했는데, <b>이 지면은 완전히 평탄해서</b>
/// heightmap · 조각 · LOD · <c>TerrainCollider</c> 를 하나도 쓰지 않았다. 남는 이점이 splat
/// 페인팅뿐인 데 비해 값은 컸다 — 지면 셰이더를 mesh 용(<c>NAN2026/Lit Crevasse Stencil</c>)과
/// terrain 용 두 벌로 유지해야 했고(둘이 stencil · ground visibility 규약을 각자 구현했다),
/// <see cref="DarkKnightEGroundSlashVfx"/> 처럼 지면을 만지는 코드마다 Terrain 분기가 붙었으며,
/// WebGL 에서 픽셀당 splat 4 + normal 4 샘플과 terrain 전용 키워드 변형을 그냥 냈다.</para>
///
/// <para><b>지면 머티리얼은 <c>NAN2026/Lit Crevasse Stencil</c> 이어야 한다.</b> E 스킬의 직선
/// 균열 절삭은 <see cref="DarkKnightImpactDistortionRendererFeature"/> 가 layer
/// <c>Ground(6)</c> 만 모아 <c>DarkKnightCrevasseGroundVisibility</c> 패스를 그리는 것으로
/// 성립한다 — 평범한 URP/Lit 을 물리면 그 패스가 없어 균열이 지면을 파지 못한다.</para>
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
    const string TextureFolder = "Assets/Environment/MedCastle/Source/Textures";
    const string TerrainTextureFolder =
        "Assets/Environment/MedCastle/Source/Terrain/Textures";
    const string BgmClipPath =
        "Assets/Audio/StableAudio_BattleBgm/Bgm_BattleLoop.wav";
    const string BossBgmClipPath =
        "Assets/Audio/Suno_BossBgm/Bgm_Boss.mp3";

    // 근거는 EnsureBossBgm 주석에 적었다.
    const float BossBgmLoopStart = 48.671f;
    const float BossBgmLoopEnd = 259.763f;

    const string PlayerName = "Basic Character";
    const string AudioListenerName = "Audio Listener";
    const string CameraName = "Main Camera";
    const string LightName = "Directional Light";
    const string VolumeName = "Global Volume";
    const string NavMeshSurfaceName = "NavMesh Surface";
    const string StageAreasName = "Stage Areas";
    const string GameFlowName = "Game Flow";
    const string BgmName = "Battle BGM";
    const string PlayerStartName = "PlayerStart";
    const string GroundObjectName = "Ground";
    const string ZoneSpawnsName = "ZoneSpawns";
    const string PlacedEnemiesName = "PlacedEnemies";
    const string InteractionsName = "Interactions";
    const string StagePortalName = "StagePortal";
    const string HazardPadName = "HazardPad";
    const int GroundLayer = 6;

    /// <summary>
    /// 플레이어 레이어. 물리 매트릭스가 <c>Player(7) ↔ Enemy(8)</c> 만 꺼 두었으므로
    /// 플레이어가 이 레이어에 있지 않으면 <b>적이 물리로 플레이어를 밀어낸다</b>
    /// (2026-07-30 실측 — 실전 씬 플레이어가 Default 였다).
    /// </summary>
    const int PlayerLayer = 7;
    const string CrevasseCuttableLitShaderName =
        "NAN2026/Lit Crevasse Stencil";

    const string LootDropPrefabPath = "Assets/Prefabs/LootDrop_Temp.prefab";

    /// <summary>
    /// 스테이지 출구의 겉모습. <see cref="StagePortalVfxSetup"/> 가 굽는 프리팹이며
    /// <c>Closed</c>(늘 켜지는 바닥 룬 원) · <c>Open</c>(잠금이 풀릴 때 켜지는 소용돌이)
    /// 두 갈래를 갖는다 — 그 갈래가 <see cref="TempStageTrigger"/> 의
    /// <c>unlockedVisual</c> 배선에 그대로 맞물린다.
    /// </summary>
    const string StagePortalVfxPrefabPath = "Assets/VFX/StagePortal/StagePortal.prefab";

    /// <summary>전멸 후에만 켜지는 갈래의 이름. 프리팹 구조와 맞물린 값이다.</summary>
    const string StagePortalOpenName = "Open";

    /// <summary>
    /// 유형별 적 프리팹. <b>유형이 곧 프리팹이다</b> — 세 프리팹이 각자
    /// <c>EnemyDefinition</c> · layer · <c>EnemyLootHolder</c> 까지 자체 완결이라, 배치는
    /// 인스턴스를 놓는 것으로 끝난다(사격형의 화살 풀도 <c>EnemyProjectile</c> 의 static
    /// 이라 씬 셋업이 없다).
    ///
    /// <para>표로 둔 이유는 <see cref="BattleStageLayouts.Zone.Squad"/> 가 유형만 적기
    /// 때문이다 — 레벨 디자인이 파일 경로를 알아야 할 이유가 없다.</para>
    /// </summary>
    static readonly Dictionary<EnemyDefinition.Archetype, string> EnemyPrefabPaths = new()
    {
        [EnemyDefinition.Archetype.Chaser] = "Assets/Prefabs/Enemy_Chaser.prefab",
        [EnemyDefinition.Archetype.Shooter] = "Assets/Prefabs/Enemy_Crossbow.prefab",
        [EnemyDefinition.Archetype.Charger] = "Assets/Prefabs/Enemy_Charger.prefab",
    };

    /// <summary>구역 사이 간격. 카메라 far clip 이 200 이라 서로 절대 안 보인다.</summary>
    const float StageSpacing = 500f;

    /// <summary>
    /// built-in Plane 은 한 변이 10m 다. 지면의 <c>localScale</c> 을 구역 크기에서 구할 때 쓴다.
    /// </summary>
    const float PlaneMeshSize = 10f;

    /// <summary>
    /// 지면 텍스처가 한 번 반복되는 실제 거리(m). 옛 terrain layer 넷이 모두
    /// <c>m_TileSize = 2</c> 였으므로 같은 값을 쓴다 — 단(Platform)의 돌과 이음매가 맞는다.
    /// </summary>
    const float GroundTextureTileSize = 2f;

    /// <summary>
    /// <b>detiled(비반복) 지면 텍스처</b> 굽기 한 벌. 소스를 타일마다 다른 위상·방향으로 섞어
    /// <b>큰 비반복 텍스처 한 장</b>으로 구운 뒤(<see cref="EnsureDetiledGroundTextures"/>),
    /// 맵에는 그것을 몇 번만 깐다.
    ///
    /// <para><b>왜 이 방식인가</b> — 단일 tiling 텍스처는 원리상 같은 무늬가 반복된다. detail
    /// normal(표면 요철)은 조명만 건드려 알베도 반복을 못 가렸고(2026-07-31 실측), 매크로 밝기
    /// 변화도 반복 자체는 남았다. 이 방식만이 반복을 근본에서 없앤다.</para>
    ///
    /// <para><b>값은 구역마다 다르다</b> — 소스 재질에 따라 감당 가능한 텍셀 밀도가 다르기
    /// 때문이다. 커버가 클수록 반복 횟수는 줄지만 밀도가 낮아지는 맞교환이고, 부드러운 흙은
    /// 낮은 밀도를 견디지만 <b>돌 경계가 뚜렷한 자갈은 그러지 못한다.</b> 기준선은 게임 카메라의
    /// 화면 밀도 ~52px/m(높이 13.8m·FOV 45·1080p 실측) 이고, 그 2배쯤을 목표로 잡는다.</para>
    /// </summary>
    readonly struct DetiledBake
    {
        public DetiledBake(
            string key, float bigCoverMeters, int internalRepeat,
            int albedoSize, int normalSize, float brightnessJitter, float tileDominance)
        {
            Key = key;
            BigCoverMeters = bigCoverMeters;
            InternalRepeat = internalRepeat;
            AlbedoSize = albedoSize;
            NormalSize = normalSize;
            BrightnessJitter = brightnessJitter;
            TileDominance = tileDominance;
        }

        /// <summary>구운 파일 이름의 stem. <b>바꾸면 다시 굽는다</b> — 커밋된 PNG 를 그대로
        /// 쓰려면 건드리지 않는다.</summary>
        public string Key { get; }

        /// <summary>구운 텍스처 한 장이 덮는 거리(m).</summary>
        public float BigCoverMeters { get; }

        /// <summary>구운 텍스처 <b>안에서</b> 소스가 반복되는 횟수(=타일 격자 한 변). 소스 한
        /// 장이 <c>BigCoverMeters / InternalRepeat</c> m 마다 나온다. <b>정수여야</b> 결과가
        /// 이음매 없이 tileable 하다.</summary>
        public int InternalRepeat { get; }

        public int AlbedoSize { get; }
        public int NormalSize { get; }

        /// <summary>타일마다 밝기를 흔드는 폭(1.0 = ±50%). 같은 얼룩이 값까지 똑같아 보이지
        /// 않게 한다. <b>돌처럼 면이 또렷한 재질에서는 크면 얼룩덜룩해 보인다.</b></summary>
        public float BrightnessJitter { get; }

        /// <summary>
        /// 이웃 타일을 섞을 때 <b>한 타일이 지배하는 정도</b>(가중치 지수). 클수록 섞이는 띠가
        /// 좁아져 각 자리가 소스를 거의 그대로 보여준다.
        ///
        /// <para><b>이 값이 낮으면 구조가 있는 재질이 죽는다.</b> 지수 2 로 자갈을 구웠더니
        /// 타일 경계의 넓은 영역이 네 장의 평균이 되어 <b>돌 경계가 전부 뭉개지고 모래처럼
        /// 보였다</b>(2026-07-31 실측 — 첫 시도를 버렸다). mud 처럼 원래 무늬가 확률적인
        /// 재질만 낮은 값을 견딘다.</para>
        /// </summary>
        public float TileDominance { get; }

        public string AlbedoPath => $"{MaterialFolder}/T_Ground_{Key}_Detiled.png";
        public string NormalPath => $"{MaterialFolder}/T_Ground_{Key}_Detiled_Normal.png";
    }

    /// <summary>
    /// <b>판석 바닥</b> 굽기 한 벌 — 깔아 만든 실내 바닥이라 <see cref="DetiledBake"/> 와
    /// 목적이 반대다. detiled 는 <b>반복을 지우는</b> 것이고, 이쪽은 <b>규칙적인 격자를 만드는</b>
    /// 것이다. 사람이 깐 바닥은 규칙적인 것이 정상이고, 참고 화면(Path of Exile 2 의 실내)의
    /// 바닥도 큰 사각 판석이 격자로 늘어서 있다.
    ///
    /// <para><b>MedCastle 에 쓸 만한 바닥 텍스처가 없어서 굽는다.</b> 이 팩의 석재 텍스처는
    /// 거의 다 <b>아틀라스</b>(한 장에 벽·창·기둥이 섞여 있다)라 타일로 깔 수가 없고, 타일이
    /// 되는 것은 자갈(실외)과 나무판자, 그리고 균일한 <c>T_Concrete044D</c> 뿐이다. 그 균일한
    /// 돌을 <b>판석 크기로 잘라 줄눈을 넣으면</b> 실내 바닥이 된다.</para>
    ///
    /// <para><b>줄눈은 normal 로도 판다.</b> 색만 어둡게 하면 바닥에 격자를 <b>그려 놓은</b>
    /// 것으로 보인다 — 쿼터뷰는 지면을 43° 로 비스듬히 보므로 줄눈이 실제로 파여야 그림자가
    /// 생기고, 그 그림자가 판석을 <b>개별 돌</b>로 만든다.</para>
    /// </summary>
    readonly struct FlagstoneBake
    {
        public FlagstoneBake(
            string key, float coverMeters, float slabMeters, float groutMeters,
            int size, float shadeJitter, float groutDarkness, float reliefStrength)
        {
            Key = key;
            CoverMeters = coverMeters;
            SlabMeters = slabMeters;
            GroutMeters = groutMeters;
            Size = size;
            ShadeJitter = shadeJitter;
            GroutDarkness = groutDarkness;
            ReliefStrength = reliefStrength;
        }

        /// <summary>구운 파일 이름의 stem. <b>바꾸면 다시 굽는다</b>(커밋된 PNG 를 버린다).</summary>
        public string Key { get; }

        /// <summary>구운 텍스처 한 장이 덮는 거리(m). <c>Cover / Slab</c> 는 <b>정수여야</b>
        /// 격자가 이음매에서 어긋나지 않는다.</summary>
        public float CoverMeters { get; }

        /// <summary>판석 한 장의 한 변(m).</summary>
        public float SlabMeters { get; }

        /// <summary>줄눈 폭(m).</summary>
        public float GroutMeters { get; }

        public int Size { get; }

        /// <summary>판석마다 밝기를 흔드는 폭(1.0 = ±50%). <b>돌은 크게 흔들면 얼룩덜룩해진다</b>
        /// (<see cref="DetiledBake.BrightnessJitter"/> 와 같은 이유).</summary>
        public float ShadeJitter { get; }

        /// <summary>줄눈 바닥의 밝기 배수. 0 에 가까울수록 골이 깊어 보인다.</summary>
        public float GroutDarkness { get; }

        /// <summary>줄눈 골의 normal 세기. 크면 벽면이 가팔라 그림자가 짙어진다.</summary>
        public float ReliefStrength { get; }

        public string AlbedoPath => $"{MaterialFolder}/T_Ground_{Key}_Flagstone.png";
        public string NormalPath => $"{MaterialFolder}/T_Ground_{Key}_Flagstone_Normal.png";
    }

    /// <summary>
    /// 스테이지 3 실내 바닥. 16m 커버 · 2048² 는 128px/m 로 화면 밀도(~52px/m)의 2.5배다.
    /// 판석 2m 는 캐릭터(어깨 폭 ~0.6m)보다 확실히 커서 <b>바닥이 큰 돌로 깔렸다</b>가
    /// 읽히는 크기이고, 8×8 격자라 판석 무늬 64종이 순환한다.
    /// </summary>
    static readonly FlagstoneBake KeepFloorBake =
        new("Keep", 16f, 2f, 0.07f, 2048, 0.16f, 0.30f, 6f);

    /// <summary>
    /// 스테이지 1 흙바닥. 40m 커버 · 2048² 는 ~51px/m 로 화면 밀도와 거의 1:1 이지만, mud 는
    /// 원래 무늬가 부드러워 이 정도로 충분했다. normal 은 512² — 어두운 쿼터뷰에서 relief 가
    /// 거의 안 드러나 빌드 크기를 아꼈다(웹 예산).
    /// <b>커밋된 PNG 가 이 값들로 구워져 있으므로 바꾸지 않는다.</b>
    /// </summary>
    static readonly DetiledBake Stage1MudBake = new("Stage1", 40f, 16, 2048, 512, 0.20f, 2f);

    /// <summary>
    /// 스테이지 2 안뜰 자갈. <b>흙과 같은 값을 쓸 수 없다</b> — 자갈은 돌 경계가 또렷해서
    /// 51px/m 로 구우면 돌이 뭉개진다. 커버를 40 → 20m 로 줄여 밀도를 ~102px/m(화면의 2배)로
    /// 올렸고, 그래도 69m 맵에 3.5회만 깔려 지금의 34.5회와는 비교가 안 된다. 소스가 2m 당
    /// 512px(=256px/m)이라 굽는 쪽이 2.5배 줄이는 셈인데, 화면에서는 여전히 2배 여유다.
    ///
    /// <para>normal 은 1024²(~51px/m) — 흙(12.8px/m)보다 훨씬 높게 잡았다. 자갈은 relief 가
    /// 돌 하나하나의 윤곽을 만들어서, 여기를 아끼면 반복은 사라져도 <b>바닥이 평평해 보인다.</b></para>
    ///
    /// <para>밝기 흔들기는 0.20 → 0.12 로 낮췄다. 흙에서는 얼룩이 자연스럽지만 포장된 돌에서는
    /// 2m 격자마다 밝기가 달라 보이는 것이 오히려 인공적이다.</para>
    ///
    /// <para><b>지배 지수는 2 → 12.</b> 흙의 값(2)으로 자갈을 구웠더니 돌 경계가 통째로
    /// 뭉개져 모래가 됐다(실측). 12 면 섞이는 띠가 타일 경계의 좁은 폭으로 줄어, 대부분의
    /// 자리가 소스를 거의 그대로 보여준다. <see cref="DetiledBake.TileDominance"/> 참조.</para>
    /// </summary>
    static readonly DetiledBake Stage2CobbleBake = new("Stage2", 20f, 10, 2048, 1024, 0.12f, 12f);

    /// <summary>
    /// 옛 정사각 아레나가 남긴 오브젝트들, 그리고 <b>Terrain 시절의 지면</b>. 구역 형태가
    /// 통째로 바뀌었으므로 <b>이 이름 목록에 한해서만</b> 지운다 — 새로 만든 것이나 사람이
    /// 손으로 추가한 것은 건드리지 않는다.
    ///
    /// <para><c>Terrain</c> 이 여기 있는 이유 — mesh 지면은 이름이 <c>Ground</c> 라
    /// 이름으로 찾아 재사용하는 방식으로는 옛 <c>Terrain</c> 오브젝트가 지워지지 않는다.
    /// 남겨 두면 <see cref="TerrainCollider"/> 가 그대로 살아 있어 새 지면과 이중으로
    /// 밟히고 NavMesh 도 그것까지 굽는다.</para>
    /// </summary>
    static readonly string[] LegacyObjectNames =
    {
        "Terrain",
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

    [MenuItem("Tools/NAN2026/Battle Stage/Generate Greybox (Force overwrite)")]
    public static void GenerateForceFromMenu() => Run(GenerateForce, true);

    [MenuItem("Tools/NAN2026/Battle Stage/Validate Layout Data")]
    public static void ValidateLayoutsFromMenu() => Run(ValidateLayouts, true);

    [MenuItem("Tools/NAN2026/Battle Stage/Sync Player From SampleSceneChanpago")]
    public static void SyncPlayerFromMenu() => Run(SyncPlayer, true);

    [MenuItem("Tools/NAN2026/Battle Stage/Bake NavMesh")]
    public static void BakeNavMeshFromMenu() => Run(BakeNavMesh, true);

    public static void GenerateFromBatchMode() => RunBatch(Generate);

    /// <summary>
    /// 덮어쓰기 가드를 건너뛰고 생성한다. <b>merge 로 씬을 통째로 갈아 끼운 뒤</b>처럼
    /// 씬 상태를 의도적으로 버리고 데이터에서 다시 만드는 경우에 쓴다 — 가드는 사람의
    /// 손편집을 지키는 장치이므로, 지킬 손편집이 없는 자리에서는 막을 이유가 없다.
    /// </summary>
    public static void GenerateForceFromBatchMode() => RunBatch(GenerateForce);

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

    static void Generate() => GenerateCore(false);

    /// <summary>
    /// 손편집 가드를 건너뛰고 강제로 재생성한다. 백포트를 마쳤거나, 씬의 손편집을 <b>버릴</b>
    /// 작정일 때 쓴다. 자세한 사정은 <see cref="BattleStageSceneDiff.GuardBeforeOverwrite"/>.
    /// </summary>
    static void GenerateForce() => GenerateCore(true);

    static void GenerateCore(bool force)
    {
        Scene scene = EnsureBattleScene();

        // 덮어쓰기 직전 가드 — 마지막 생성 이후의 손편집이 있으면 여기서 멈춘다(저장 여부 무관:
        // scene 은 편집 중인 in-memory 씬이다). force 는 그 가드를 건너뛴다.
        if (!force)
            BattleStageSceneDiff.GuardBeforeOverwrite(scene, "Generate Greybox");

        EnsureSceneEssentials(scene);
        EnsureBgm(scene);

        GreyboxMaterials materials = EnsureMaterials();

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

            BuildGround(stageRoot.transform, layout);
            BuildWalls(stageRoot.transform, layout, materials);
            BuildWallShell(stageRoot.transform, layout);
            BuildPlatforms(stageRoot.transform, layout, materials);
            BuildCovers(stageRoot.transform, layout, materials);
            BuildRamps(stageRoot.transform, layout, materials);
            BuildZoneSpawns(stageRoot.transform, layout);
            BuildMarkers(stageRoot.transform, layout);
            BuildInteractions(stageRoot.transform, layout, flow, materials);
            BuildPlacedEnemies(stageRoot.transform, layout);
            BuildBoss(stageRoot.transform, layout);

            problemCount += ReportLayout(layout);
        }

        EnsureNavMeshSurfaceObject(scene);
        WireStageAreas(scene);
        WirePlacedEnemies(scene);
        HealthPotionSetup.SyncSceneObjects(
            scene,
            flow,
            FindRoot(scene, PlayerName));

        // 시작점이 옮겨졌으므로 편집 뷰에서도 플레이어·카메라를 거기에 맞춘다. 런타임에는
        // BattleStageAreas 가 다시 잡지만, 씬을 열었을 때 화면이 말이 되게 하려는 것이다.
        PlacePlayerAndCameraAtStart(scene);
        ConfigurePlayerCombatVisuals(scene);

        AssetDatabase.SaveAssets();
        SaveScene(scene);

        // 드레싱을 반드시 이어 돌린다. 위의 EnsureBox 가 박스 렌더러를 <b>전부 켜므로</b>
        // 여기서 멈추면 MedCastle 프리팹이 이미 덮고 있는 자리까지 민짜 박스가 다시 그려진다
        // (BattleStageDressing.ApplyGreyboxVisibility 주석의 788475d 사례). 드레싱은 겉모습만
        // 만지고 콜라이더·NavMesh 는 건드리지 않으므로, 이어 돌려도 위에서 만든 지형의 의미는
        // 그대로다.
        //
        // <b>규칙 위반 예외보다 먼저 돌린다.</b> 위반이 있어도 씬은 이미 저장됐고, 그 상태로
        // 멈추면 되살아난 박스가 그대로 남아 원래 고치려던 문제가 재현된다.
        BattleStageDressing.ApplyFromGenerate();

        if (problemCount > 0)
        {
            throw new InvalidOperationException(
                $"지형은 생성했지만 레이아웃 규칙 위반이 {problemCount}건 있습니다. " +
                "콘솔 경고를 확인하고 BattleStageLayouts.cs 를 고치세요.");
        }

        Debug.Log(
            "NAN2026_BATTLE_STAGE_GENERATE: PASS - " +
            $"{BattleStageLayouts.StageCount}개 구역 생성 후 드레싱까지 적용 ({ScenePath}).");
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
    /// 경계를 폴리곤의 변마다 박스 하나로 세운다. <b>이 박스는 막기만 한다</b> — 이동을
    /// 멈추고 NavMesh 를 자르는 것이 전부이고, 보이는 것은 드레싱이 올리는 성벽·난간이다.
    ///
    /// <para><b>렌더러는 켜 둔 채로 넘긴다.</b> 그래야 드레싱이 덮지 못한 변이 있으면
    /// 회색 상자로 <b>눈에 띄게</b> 남고, <c>BattleStageDressing</c> 의 마지막 검사가 그걸
    /// 실패로 잡는다. 예전에는 반대였다 — 카메라 쪽 변을 여기서 미리 끄고 낮은 턱을
    /// 덧댔는데, 그 턱이 곧 <b>맵마다 텍스처가 12배까지 늘어난 베이지 판때기</b>였고
    /// (72m 짜리 턱에 tiling 6 고정), 성벽과 색도 재질도 맞지 않았다.</para>
    ///
    /// <para>턱을 없앨 수 있는 이유는 그 자리를 <b>성벽 아래 드레싱 밴드</b>가 대신하기
    /// 때문이다. 턱이 하던 일("바닥 끝이 낭떠러지로 읽히지 않게")을 이제 실제 성벽과
    /// 그 앞에 쌓인 물건들이 한다.</para>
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
        }

        // 옛 턱(Curb_NN)은 여기서 자동으로 사라진다 — expected 에 없으므로.
        PruneChildren(wallRoot.transform, expected);
    }

    // ---- 실내 벽 껍질 -------------------------------------------------------

    const string WallShellName = "WallShell";
    const string UnlitShaderName = "Universal Render Pipeline/Unlit";

    /// <summary>
    /// 실내 구역의 <b>벽 바깥면과 윗면을 빛이 닿지 않는 검은 판으로 덮는다.</b>
    ///
    /// <para><b>왜 조명이 아니라 판인가.</b> 등불은 전부 <c>shadows = None</c> 이라(point
    /// light 그림자는 하나당 shadow map 6장이라 켤 수 없다) <b>벽을 그대로 통과해</b>
    /// 바깥면과 윗면을 밝힌다. 실측 2026-08-04: 벽 밖으로 카메라를 내보내면 바깥면이 등불빛을
    /// 정면으로 받고 있었다. 조명 쪽에서 막아 보려고 벽걸이 횃불을 Spot 으로 돌려 봤지만
    /// <b>횃불이 붙은 벽면까지 어두워져</b> 실내 조명이 무너졌고, 통로 랜턴·화로처럼 사방을
    /// 비춰야 하는 광원은 애초에 돌릴 수도 없었다(그 기록은
    /// <see cref="BattleStageDressing.ConfigureLights"/>). 이 판은 광원이 몇 개든 어떤 종류든
    /// <b>항상 검고 방 안 조명을 하나도 건드리지 않는다</b> — 그래서 이쪽만 남겼다.</para>
    ///
    /// <para><b>Unlit 이라 조명 계산에 들어가지 않는다.</b> 그림자도 만들지 않고 받지도
    /// 않으며 라이트맵·프로브에도 참여하지 않는다. 콜라이더가 없으므로 이동·NavMesh·
    /// 레이캐스트도 건드리지 않는다 — 순수하게 보이는 것만 가린다.</para>
    ///
    /// <para><b>실외 구역에서는 컨테이너째 지운다.</b> 스테이지를 실내에서 실외로 되돌렸을 때
    /// 이전 실행이 남긴 껍질이 살아남아 검은 벽으로 남는 것을 막는다(멱등 — 규칙 18 ①).</para>
    /// </summary>
    static void BuildWallShell(Transform root, BattleStageLayouts.Layout layout)
    {
        if (!layout.Indoor)
        {
            DestroyChild(root, WallShellName);
            return;
        }

        GameObject shellRoot = EnsureChild(root, WallShellName);
        ResetLocal(shellRoot.transform);

        Material material = EnsureWallShellMaterial();
        HashSet<string> expected = new();

        float height = BattleStageLayouts.WallShellHeight;
        float thickness = BattleStageLayouts.WallShellThickness;

        // 윗판은 경계선을 가운데 두지 않는다 — 안쪽은 벽 몸통 안에서 끝나고 바깥으로만
        // 길게 뻗어 바깥면 판까지 잇는다. 가운데 두면 그 차이가 방 안 검은 처마가 된다.
        float capInset = BattleStageLayouts.WallShellCapInset;
        float capReach = BattleStageLayouts.WallShellCapReach;
        float capWidth = capInset + capReach;
        float capOffset = (capReach - capInset) * 0.5f;

        for (int i = 0; i < layout.Walls.Length; i++)
        {
            BattleStageLayouts.Wall wall = layout.Walls[i];

            Vector2 delta = wall.B - wall.A;
            float length = delta.magnitude;
            if (length < 0.01f)
                continue;

            Vector2 direction = delta / length;
            Vector2 center = (wall.A + wall.B) * 0.5f;
            Quaternion rotation = Quaternion.LookRotation(
                new Vector3(direction.x, 0f, direction.y), Vector3.up);

            // 끝 연장은 <b>끝마다 따로</b> 정한다 — 방 안으로 들어가는 끝은 깎는다.
            float startExtension = SafeShellOverlap(layout, wall.A, -direction, wall.Outward);
            float endExtension = SafeShellOverlap(layout, wall.B, direction, wall.Outward);
            float span = length + startExtension + endExtension;

            // 한쪽만 늘어나면 중심도 그만큼 따라간다.
            Vector2 spanCenter = center + direction * ((endExtension - startExtension) * 0.5f);

            // ① 바깥면 — 경계선에서 바깥으로 민 자리에 세운다.
            string faceName = $"Shell_{i:00}_Face";
            expected.Add(faceName);
            Vector2 face = spanCenter + wall.Outward * BattleStageLayouts.WallShellOutset;
            GameObject faceBox = EnsureShellBox(shellRoot.transform, faceName, material);
            faceBox.transform.localPosition = new Vector3(face.x, height * 0.5f, face.y);
            faceBox.transform.localRotation = rotation;
            faceBox.transform.localScale = new Vector3(thickness, height, span);

            // ② 윗면 — 벽 몸통 안쪽 면 앞에서 시작해 바깥면 판까지 덮는다.
            string capName = $"Shell_{i:00}_Cap";
            expected.Add(capName);
            Vector2 cap = spanCenter + wall.Outward * capOffset;
            GameObject capBox = EnsureShellBox(shellRoot.transform, capName, material);
            capBox.transform.localPosition =
                new Vector3(cap.x, height + thickness * 0.5f, cap.y);
            capBox.transform.localRotation = rotation;
            capBox.transform.localScale = new Vector3(capWidth, thickness, span);
        }

        PruneChildren(shellRoot.transform, expected);
    }

    /// <summary>
    /// 껍질 한쪽 끝을 <b>방 안으로 들어가지 않는 만큼</b>만 늘린다.
    ///
    /// <para><b>왜 끝마다 다른가.</b> 연장은 모서리에서 이웃 껍질과 만나 틈을 없애려는
    /// 것인데, 폴리곤이 <b>방 쪽으로 꺾이는</b> 모서리에서는 그 연장이 그대로 방 안에 선다 —
    /// 높이 4.06m 검은 판이라 통로 한복판에 검은 기둥이 생긴다(2026-08-09 실측: 55변 중
    /// 28변, 0.31m). 바깥으로 꺾이는 모서리에서는 연장이 밖에 머무니 깎을 이유가 없다.
    /// 그래서 <b>모서리 종류를 판별하는 대신 결과를 직접 본다</b> — 늘린 끝의 가장 안쪽
    /// 모서리(윗판)와 가장 바깥 모서리(바깥면 판)가 둘 다 방에 안 들어가는 최대치를 고른다.</para>
    ///
    /// <para>깎인 끝에는 모서리 틈이 조금 남을 수 있지만, 그 틈은 <b>벽 바깥</b>의 좁은
    /// 쐐기라 방에서는 벽 자신에 가려 보이지 않는다. 방 안에 검은 기둥이 서는 쪽이
    /// 비교할 수 없이 나쁘다.</para>
    /// </summary>
    static float SafeShellOverlap(
        BattleStageLayouts.Layout layout, Vector2 end, Vector2 along, Vector2 outward)
    {
        // 곧게 이어지는 이음매에서는 윗판 안쪽 모서리가 정확히 이 깊이에 있다 —
        // 부동소수 끝자리로 걸리지 않게 여유를 둔다.
        float limit = BattleStageLayouts.WallShellCapInset + 0.01f;
        float faceEdge = BattleStageLayouts.WallShellOutset
            + BattleStageLayouts.WallShellThickness * 0.5f;

        for (float extension = BattleStageLayouts.WallShellCornerOverlap;
            extension > 0.001f; extension -= 0.05f)
        {
            Vector2 tip = end + along * extension;

            if (InsideDepth(layout, tip - outward * BattleStageLayouts.WallShellCapInset) <= limit &&
                InsideDepth(layout, tip + outward * faceEdge) <= limit)
            {
                return extension;
            }
        }

        return 0f;
    }

    /// <summary>
    /// 경계 폴리곤 <b>안쪽</b>으로 얼마나 들어간 점인가. 밖이면 음수다.
    /// <see cref="InsideBoundary"/> 가 안팎만 말하므로 깊이는 여기서 잰다.
    /// </summary>
    static float InsideDepth(BattleStageLayouts.Layout layout, Vector2 point)
    {
        float best = float.MaxValue;

        foreach (BattleStageLayouts.Wall wall in layout.Walls)
        {
            Vector2 ab = wall.B - wall.A;
            float lengthSquared = Vector2.Dot(ab, ab);
            float t = lengthSquared < 1e-6f
                ? 0f
                : Mathf.Clamp01(Vector2.Dot(point - wall.A, ab) / lengthSquared);

            float distance = Vector2.Distance(point, wall.A + ab * t);
            if (distance < best)
                best = distance;
        }

        return InsideBoundary(layout, point) ? best : -best;
    }

    /// <summary>
    /// 껍질 판 하나. <see cref="EnsureBox"/> 와 달리 <b>콜라이더를 붙이지 않고</b>
    /// 그림자·라이트맵·프로브에서 전부 뺀다 — 이 판이 하는 일은 가리는 것뿐이다.
    ///
    /// <para><paramref name="batchingStatic"/> 를 끄는 것은 <b>움직이는 판</b>일 때다
    /// (봉쇄로 솟는 돌문 뚜껑). 정적 배칭은 월드 좌표를 구워 두므로 켜 두면 안 따라 올라온다.</para>
    /// </summary>
    static GameObject EnsureShellBox(
        Transform parent, string name, Material material, bool batchingStatic = true)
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
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

        GameObjectUtility.SetStaticEditorFlags(
            box, batchingStatic ? StaticEditorFlags.BatchingStatic : 0);
        return box;
    }

    /// <summary>
    /// 껍질 머티리얼 — <b>Unlit 검정</b>. 색을 만들 때만 쓰고 다시 대입하지 않는 이유는
    /// <see cref="EnsureGroundMaterial"/> 과 같다(gamma 왕복이 매 실행 diff 를 만든다).
    /// </summary>
    static Material EnsureWallShellMaterial()
    {
        string path = $"{MaterialFolder}/M_WallShell.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null)
            return material;

        Shader shader = Shader.Find(UnlitShaderName);
        if (shader == null)
            throw new InvalidOperationException(UnlitShaderName + " 셰이더를 찾지 못했습니다.");

        EnsureFolder(MaterialFolder);
        material = new Material(shader);
        material.SetColor("_BaseColor", Color.black);
        AssetDatabase.CreateAsset(material, path);
        return material;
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

            // 마커는 <b>실제 배치와 1:1</b> 이다 — 그 구역이 쓰지 않는 자리에까지 마커를
            // 심으면 검증기(V5)가 아무도 서지 않는 좌표까지 "도달 가능한가"를 따진다.
            for (int i = 0; i < zone.Squad.Length; i++)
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
            for (int i = 0; i < zone.Squad.Length; i++)
            {
                // <b>이름에 유형을 넣지 않는다.</b> 자리 번호만 쓰므로 그 자리의 유형을
                // 바꿔도 이름이 그대로이고, 아래 EnsureEnemy 가 프리팹만 갈아끼운다.
                // 이름에 유형이 들어가면 편성을 손볼 때마다 오브젝트가 지워졌다 새로
                // 생겨 씬 fileID 가 통째로 바뀐다(규칙 18 ①).
                string enemyName = $"Enemy_{i + 1:00}";
                expectedEnemies.Add(enemyName);

                Vector3 position = BattleStageLayouts.SpawnPosition(zone, i);
                EnsureEnemy(
                    zoneRoot.transform,
                    enemyName,
                    zone.Squad[i],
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
    /// 인스턴스면 그때만 갈아끼운다 — <b>편성에서 그 자리의 유형이 바뀐 경우</b>가 정확히
    /// 그것이다.
    /// </summary>
    static void EnsureEnemy(
        Transform parent,
        string name,
        EnemyDefinition.Archetype archetype,
        Vector3 localPosition,
        Quaternion localRotation)
    {
        if (!EnemyPrefabPaths.TryGetValue(archetype, out string prefabPath))
        {
            throw new InvalidOperationException(
                $"{archetype} 유형의 프리팹 경로가 EnemyPrefabPaths 에 없습니다.");
        }

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null)
            throw new InvalidOperationException("적 프리팹을 찾지 못했습니다: " + prefabPath);

        Transform existing = parent.Find(name);
        if (existing != null)
        {
            string existingPath =
                PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(existing.gameObject);
            if (existingPath == prefabPath)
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
                "적 프리팹 인스턴스를 만들지 못했습니다: " + prefabPath);
        }

        enemy.name = name;
        enemy.transform.localPosition = localPosition;
        enemy.transform.localRotation = localRotation;
        enemy.transform.localScale = Vector3.one;
    }

    // ---- 보스 ---------------------------------------------------------------

    const string BossContainerName = "Boss";
    const string BossObjectName = "SevarogBoss";

    const string BossPrefabPath =
        "Assets/Characters/Sevarog/Prefabs/Gameplay/SevarogBoss.prefab";

    /// <summary>
    /// 보스가 방에 서서 <b>보는 방향</b>. 문 쪽이다 — 플레이어가 들어오는 곳이고, 봉쇄가
    /// 잠기는 순간 돌문이 올라오는 곳이라 등장 연출과 문이 한 화면에 든다.
    ///
    /// <para>각도를 적지 않고 <b>두 점에서 구한다</b> — 방 중심과 문은 이미 데이터이고
    /// (<c>BossHallCenter</c>·<c>BossHallDoorCenter</c>), 방이 옮겨지면 각도도 따라와야
    /// 한다. 따로 적으면 그때 어긋난다.</para>
    /// </summary>
    static float BossFacingYaw
    {
        get
        {
            Vector2 toDoor = BattleStageLayouts.BossHallDoorCenter
                - BattleStageLayouts.BossHallCenter;
            return Mathf.Atan2(toDoor.x, toDoor.y) * Mathf.Rad2Deg;
        }
    }

    /// <summary>
    /// ⑥ 보스 홀 한가운데에 보스를 <b>꺼진 채로</b> 놓는다. 깨우는 것은 런타임의
    /// <see cref="BossHallEncounter"/> 이고, 그 시점은 봉쇄가 잠기는 순간이다.
    ///
    /// <para><b>자리는 <see cref="BattleStageLayouts.BossHallCenter"/> 다</b> — 그 점이
    /// 원의 중심이자 불기둥 고리의 중심이고, 데이터 주석이 처음부터 "보스가 서는 자리"로
    /// 적어 둔 곳이다. 좌표를 여기에 또 적지 않는다.</para>
    ///
    /// <para><b><c>PlacedEnemies</c> 밖에 두는 것이 요점이다.</b> 그 컨테이너 안에 있으면
    /// <see cref="PlacedEnemyManager"/> 의 수집 대상이 될 여지가 생기고, 그러면 "전멸해야
    /// 보스가 나오는데 보스가 전멸 집계에 든다"는 순환이 된다(BOSS_DESIGN §5 가 구현 시
    /// 필수로 짚은 항목). 컨테이너를 가르면 그 순환이 <b>구조적으로</b> 불가능해진다.</para>
    ///
    /// <para><b>꺼진 채로 두는 이유.</b> 켜 두면 플레이어가 방에 들어서기 전부터 보스가
    /// 서 있는 것이 보이고(원형 방이라 문에서 중심이 그대로 보인다), 등장 연출이 "나타남"이
    /// 아니라 "움직이기 시작함"이 된다. 게다가 <c>CombatHud</c> 가 활성 보스를 찾아 체력바를
    /// 띄우므로 봉쇄 전에 보스 체력바가 먼저 뜬다.</para>
    /// </summary>
    static void BuildBoss(Transform stageRoot, BattleStageLayouts.Layout layout)
    {
        if (layout.Index != BossHallStageIndex)
        {
            // 보스 홀은 한 구역에만 있다. 다른 구역에 남아 있으면 치운다 — 보스 방이
            // 옮겨 갔을 때 옛 자리에 유령이 남지 않게.
            DestroyChild(stageRoot, BossContainerName);
            return;
        }

        GameObject root = EnsureChild(stageRoot, BossContainerName);
        ResetLocal(root.transform);
        EnsureComponent<BossHallEncounter>(root);

        Vector2 center = BattleStageLayouts.BossHallCenter;
        EnsureBoss(
            root.transform,
            BossObjectName,
            new Vector3(center.x, 0f, center.y),
            Quaternion.Euler(0f, BossFacingYaw, 0f));

        PruneChildren(root.transform, new HashSet<string> { BossObjectName });
    }

    /// <summary>
    /// 보스 프리팹 인스턴스를 <b>재사용한다</b> — 이유는 <see cref="EnsureEnemy"/> 와 같다
    /// (매번 새로 만들면 씬 fileID 가 바뀌어 재실행마다 diff 가 난다, 규칙 18 ①).
    /// </summary>
    /// <summary>
    /// 보스를 구역에 배치한다. 위치·회전·비활성만 정하고 <b>스케일은 건드리지 않는다.</b>
    ///
    /// <para><b>왜 스케일을 쓰지 않는가</b> — 프리팹 루트가 <c>1.25</c> 로 저자화돼 있다
    /// (커밋 <c>2ef1e17 tune(boss): 보스를 1.25배로 키우고…</c>). 여기서
    /// <c>localScale = Vector3.one</c> 을 쓰면 그 값을 씬 인스턴스 오버라이드로 덮어
    /// <b>전투 씬의 보스만 1.0 이 된다</b> — 테스트 씬은 오버라이드가 없어 1.25 로 보이므로
    /// 두 씬의 보스 크기가 갈린다(2026-08-09 확인). 크기는 프리팹이 정할 일이다.</para>
    /// </summary>
    static void EnsureBoss(
        Transform parent,
        string name,
        Vector3 localPosition,
        Quaternion localRotation)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BossPrefabPath);
        if (prefab == null)
        {
            throw new InvalidOperationException(
                "보스 프리팹을 찾지 못했습니다: " + BossPrefabPath);
        }

        Transform existing = parent.Find(name);
        if (existing != null)
        {
            string existingPath =
                PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(existing.gameObject);
            if (existingPath == BossPrefabPath)
            {
                existing.localPosition = localPosition;
                existing.localRotation = localRotation;
                existing.gameObject.SetActive(false);
                return;
            }

            UnityEngine.Object.DestroyImmediate(existing.gameObject);
        }

        GameObject boss = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        if (boss == null)
        {
            throw new InvalidOperationException(
                "보스 프리팹 인스턴스를 만들지 못했습니다: " + BossPrefabPath);
        }

        boss.name = name;
        boss.transform.localPosition = localPosition;
        boss.transform.localRotation = localRotation;
        boss.SetActive(false);
    }

    // ---- 지면 ---------------------------------------------------------------

    /// <summary>
    /// 구역마다 지면 하나 — built-in Plane 메시 + <see cref="MeshCollider"/> 다.
    /// <c>SampleSceneChanpago</c> 의 <c>Ground</c> 와 <b>같은 구성</b>인 것이 요점이다.
    /// 플레이어를 그 씬에서 만들어 이 씬으로 옮길 때, 바닥이 서로 다른 물건이면
    /// (Terrain vs mesh, <see cref="TerrainCollider"/> vs <see cref="MeshCollider"/>)
    /// 저쪽에서 되던 것이 이쪽에서 안 되는 일이 생긴다.
    ///
    /// <para><b>완전히 평탄하고, 이제 이 지면이 밟을 수 있는 유일한 층이다.</b> 단과 경사로를
    /// 걷어낸 뒤로 높이차는 어디에도 없다 — 공간을 가르는 일은 1.2m 엄폐물이 대신한다.</para>
    ///
    /// <para><b>layer 는 반드시 <c>Ground(6)</c>.</b>
    /// <c>DarkKnightImpactDistortionRendererFeature</c> 의 균열 스텐실 패스가 이 layer 만
    /// 모아 그린다 — 다른 layer 에 두면 E 스킬의 직선 균열이 지면을 파지 못한다.</para>
    ///
    /// <para><b>그림자를 만들지 않는다.</b> 평탄한 지면이 드리울 그림자가 없는데 shadow pass
    /// 에 지면 전체를 한 번 더 그리는 것은 WebGL 에서 순손실이다.</para>
    /// </summary>
    static void BuildGround(Transform root, BattleStageLayouts.Layout layout)
    {
        GameObject ground = EnsureChild(root, GroundObjectName);
        ground.layer = GroundLayer;
        ground.transform.localRotation = Quaternion.identity;

        Mesh mesh;

        if (layout.Indoor)
        {
            // 실내 — <b>경계 폴리곤 모양으로만</b> 깐다. 메시가 이미 구역 로컬 좌표로
            // 만들어지므로 오브젝트는 원점에 스케일 1 로 둔다.
            ground.transform.localPosition = Vector3.zero;
            ground.transform.localScale = Vector3.one;
            mesh = EnsureIndoorFloorMesh(layout);
        }
        else
        {
            Vector2 size = layout.TerrainSize;
            Vector2 center = (layout.TerrainMin + layout.TerrainMax) * 0.5f;

            ground.transform.localPosition = new Vector3(center.x, 0f, center.y);
            ground.transform.localScale = new Vector3(
                size.x / PlaneMeshSize, 1f, size.y / PlaneMeshSize);
            mesh = GetPrimitiveMesh(PrimitiveType.Plane);
        }

        MeshFilter filter = EnsureComponent<MeshFilter>(ground);
        if (filter.sharedMesh != mesh)
            filter.sharedMesh = mesh;

        Material material = EnsureGroundMaterial(layout);
        MeshRenderer renderer = EnsureComponent<MeshRenderer>(ground);
        if (renderer.sharedMaterial != material)
            renderer.sharedMaterial = material;
        renderer.enabled = true;
        renderer.shadowCastingMode = ShadowCastingMode.Off;

        // 콜라이더도 같은 메시다. 두께가 없어 아래에서는 통과하지만, 지면 아래로 갈 일이
        // 없고 SampleSceneChanpago 도 같은 구성이라 차이를 만들지 않는다.
        MeshCollider collider = EnsureComponent<MeshCollider>(ground);
        if (collider.sharedMesh != mesh)
            collider.sharedMesh = mesh;
        collider.convex = false;

        // <b>실내 바닥은 라이트맵에 넣지 않는다 — 넣으면 엉뚱한 조각을 샘플링한다.</b>
        //
        // <see cref="EnsureIndoorFloorMesh"/> 가 굽는 메시에는 <b>uv2(라이트맵 UV)가 없다.</b>
        // 그러면 Unity 는 uv1 을 대신 쓰는데, 그 uv 는 판석 타일링용이라 −1.75~2.69 처럼
        // 0~1 을 한참 벗어난다(실측). 결과는 라이트맵 아틀라스의 <b>남의 자리</b>를 읽는
        // 것이고, 화면에는 <b>바닥에 뜬금없이 밝은 사각형 조각</b>으로 나타난다
        // (2026-08-04 실제 화면에서 관측). 사각 <c>Plane</c> 은 uv 가 0~1 이라 이 문제가
        // 없어서 실외 두 구역은 그대로 둔다.
        //
        // <b>빼도 잃는 것이 없다.</b> 실내는 태양이 layer 로 빠져 있고 등불도 Realtime 이라
        // (<see cref="BattleStageDressing"/> 의 <c>LanternBakeType</c>) 라이트맵에 담길 빛이
        // 애초에 없다. 실측으로도 등불 웅덩이·판석 질감이 그대로였다. 나중에 이 구역을
        // Baked 로 돌린다면 그때는 uv2 를 함께 구워야 한다.
        //
        // <b>여기서 대입하는 값은 오래가지 못한다.</b> 씬을 다시 열거나 play mode 에 들어가면
        // <c>LightingData</c> 에셋이 오브젝트별 인덱스를 <b>다시 덮어쓴다</b>(실측). 그것까지
        // 없애려면 라이트맵을 다시 구워야 하는데, 이 씬은 지금 설정으로 굽으면 아틀라스가
        // <b>166장·1.7GB</b> 로 불어난다(실측 2026-08-04 — WebGL 예산 55MB 를 통째로 넘긴다).
        // 그래서 굽지 않고, 런타임에는 <see cref="BattleStageIndoorFloorLightmap"/> 이 매번
        // 다시 끊는다. 여기 대입은 <b>편집 중 화면</b>을 위한 것이다.
        if (layout.Indoor)
        {
            renderer.lightmapIndex = -1;
            renderer.lightmapScaleOffset = new Vector4(1f, 1f, 0f, 0f);
            EnsureComponent<BattleStageIndoorFloorLightmap>(ground);
        }
        else
        {
            BattleStageIndoorFloorLightmap stale =
                ground.GetComponent<BattleStageIndoorFloorLightmap>();
            if (stale != null)
                UnityEngine.Object.DestroyImmediate(stale);
        }

        GameObjectUtility.SetStaticEditorFlags(
            ground,
            layout.Indoor
                ? StaticEditorFlags.BatchingStatic
                : StaticEditorFlags.ContributeGI | StaticEditorFlags.BatchingStatic);

        if (layout.Indoor && layout.Index == BossHallStageIndex)
        {
            EnsureBossHallGround(root, layout, material);
            EnsureBossHallSigil(root);
        }
    }

    /// <summary>
    /// 보스 홀 <b>원 안쪽만</b> 덮는 두 번째 바닥. 봉쇄 뒤 바깥을 지우는 마지막 조각이다.
    ///
    /// <para><b>왜 따로 굽는가.</b> 프롭·광원은 렌더러를 꺼서 사라지지만 지면은 구역에
    /// 메시가 하나뿐이라 부분만 끌 수 없다. 벽 너머 다른 방의 <b>바닥이 그대로 남아</b>
    /// 어둡게 깔리는 것이 실제로 화면에 보였다(실측 — 프롭을 다 끈 뒤에도 북서쪽에 판석이
    /// 남았다). 그래서 원 안쪽만 덮는 판을 미리 구워 두고 잠기는 순간 갈아 끼운다.</para>
    ///
    /// <para><b>콜라이더는 만들지 않는다.</b> 원본 <c>Ground</c> 의 <c>MeshCollider</c> 는
    /// 그대로 두고 렌더러만 끄므로, 발밑 판정도 NavMesh 도 아무것도 바뀌지 않는다 —
    /// 이 오브젝트가 하는 일은 <b>그리는 것뿐</b>이다.</para>
    /// </summary>
    static void EnsureBossHallGround(
        Transform root, BattleStageLayouts.Layout layout, Material material)
    {
        GameObject ground = EnsureChild(root, BossHallGroundName);
        ground.layer = GroundLayer;
        ResetLocal(ground.transform);

        Mesh mesh = EnsureIndoorFloorMesh(layout, bossHallOnly: true);

        MeshFilter filter = EnsureComponent<MeshFilter>(ground);
        if (filter.sharedMesh != mesh)
            filter.sharedMesh = mesh;

        MeshRenderer renderer = EnsureComponent<MeshRenderer>(ground);
        if (renderer.sharedMaterial != material)
            renderer.sharedMaterial = material;
        renderer.enabled = false;                     // 봉쇄될 때 런타임이 켠다
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.lightmapIndex = -1;
        renderer.lightmapScaleOffset = new Vector4(1f, 1f, 0f, 0f);
        EnsureComponent<BattleStageIndoorFloorLightmap>(ground);

        GameObjectUtility.SetStaticEditorFlags(ground, StaticEditorFlags.BatchingStatic);
    }

    const string BossHallGroundName = "Ground_BossHall";

    // ---- 보스 홀 바닥 문양 ---------------------------------------------------

    const string BossSigilName = "Ground_BossSigil";

    /// <summary>
    /// 문양 소스 — fal 로 생성한 원형 인장 한 장(2026-08-07, 1024²). 룬이 라임으로 빛나는
    /// 그림이지만 <b>그 빛은 albedo 에서 걷어내고 emission 으로 옮긴다</b>
    /// (<see cref="EnsureBossSigilTextures"/>) — 평소에는 죽어 있어야 봉쇄 때 깨어나는
    /// 것이 사건이 된다.
    /// </summary>
    const string BossSigilSourcePath = MaterialFolder + "/T_BossSigil_Source.png";

    const string BossSigilAlbedoPath = MaterialFolder + "/T_BossSigil.png";
    const string BossSigilNormalPath = MaterialFolder + "/T_BossSigil_Normal.png";
    const string BossSigilEmissionPath = MaterialFolder + "/T_BossSigil_Emission.png";
    const string BossSigilMaterialPath = MaterialFolder + "/M_BossSigil.mat";

    /// <summary>
    /// 문양의 바깥 링이 소스 그림에서 차지하는 반지름(프레임 절반 = 1). 프레임 중심에서
    /// 방사 방향 평균 밝기를 재어 얻었다 — 0.90 부터는 값이 평평해지고 그 바깥은 배경
    /// 판석이다. 이 비율만 잘라 쓰므로 <b>원판 메시 가장자리에 바깥 링이 정확히 닿는다.</b>
    /// </summary>
    const float BossSigilSourceFill = 0.895f;

    /// <summary>
    /// 문양이 방 반지름에서 차지하는 비율.
    ///
    /// <para><b>방을 꽉 채우면 안 된다</b> — 방이 15m 로 넓어진 뒤 문양을 13m 로 두었더니
    /// 카메라에는 <b>가운데 빈 판만</b> 들어차고 룬 띠가 통째로 화면 밖으로 밀렸다
    /// (2026-08-07 play mode 실측). 0.6 이면 방 15m 에서 9m 라 문양 전체가 한 화면에
    /// 들어오고, 바깥에 판석이 남아 <b>"바닥에 놓인 원"</b>으로 읽힌다.</para>
    ///
    /// <para><b>흐림도 이걸로 풀렸다.</b> 텍셀 밀도는 지름에 반비례하므로 1024² 가
    /// 지름 18m 에서 <b>57px/m</b> 다 — 화면 밀도(~52px/m, <see cref="KeepFloorBake"/> 주석)를
    /// 넘는다. 13m 일 때는 39px/m 라 바로 옆 판석(128px/m)보다 3배 낮아 문양만 흐렸다.</para>
    ///
    /// <para>절대 거리가 아니라 비율인 이유는 이 값의 근거가 <b>화면 구도</b>이기 때문이다.
    /// 방이 커지면 카메라가 담는 넓이도 함께 커지므로 문양도 비례해야 한다.</para>
    /// </summary>
    const float BossSigilRadiusRatio = 0.6f;

    /// <summary>
    /// 문양 반지름(m). <b>보스 홀 반지름에서 파생한다 — 좌표를 따로 적지 않는다.</b>
    /// 방 크기가 바뀌어도 <c>Generate</c> 만 다시 돌리면 따라온다.
    /// </summary>
    static float BossSigilRadius =>
        Mathf.Max(1f, BattleStageLayouts.BossHallRadius * BossSigilRadiusRatio);

    /// <summary>바닥 위로 띄우는 높이(m) — z-fighting 만 피하면 되는 최소값이다.</summary>
    const float BossSigilLift = 0.02f;

    /// <summary>
    /// 보스 홀 바닥 문양. 판석 바닥은 그대로 두고 그 <b>위에 원판 하나를 얹는다.</b>
    ///
    /// <para><b>왜 바닥 메시를 가르지 않는가.</b> 실내 바닥은 경계 폴리곤을 칸으로 채워
    /// 굽는 한 덩어리라(<see cref="EnsureIndoorFloorMesh"/>) 원형으로 도려내려면 그
    /// 격자 로직을 통째로 원 대응으로 바꿔야 한다. 얹는 판은 그 전부를 건드리지 않고,
    /// 봉쇄 때 갈아 끼우는 <see cref="EnsureBossHallGround"/> 와도 서로를 모른다.</para>
    ///
    /// <para><b>layer 는 <c>Ground(6)</c>.</b> 균열 스텐실 패스가 이 layer 만 모으므로
    /// (<see cref="BuildGround"/> 주석), 여기 두어야 E 스킬 균열이 문양 위도 갈라 놓는다.
    /// 다른 layer 면 문양 판만 멀쩡히 남아 균열이 그 밑을 지나간 것처럼 보인다.</para>
    ///
    /// <para>콜라이더는 없다 — 발밑 판정은 원본 <c>Ground</c> 가 그대로 한다.</para>
    /// </summary>
    static void EnsureBossHallSigil(Transform root)
    {
        EnsureBossSigilTextures();

        Vector2 center = BattleStageLayouts.BossHallCenter;
        float radius = BossSigilRadius;

        GameObject sigil = EnsureChild(root, BossSigilName);
        sigil.layer = GroundLayer;
        sigil.transform.localPosition = new Vector3(center.x, BossSigilLift, center.y);
        sigil.transform.localRotation = Quaternion.identity;

        // 메시는 반지름 1 의 단위 원판이고 <b>크기는 스케일이 준다.</b> 그래야 방 반지름이
        // 바뀌어도 구운 메시 에셋은 한 바이트도 달라지지 않고 씬의 스케일 한 줄만 바뀐다.
        sigil.transform.localScale = new Vector3(radius, 1f, radius);

        Mesh mesh = EnsureBossSigilMesh();
        MeshFilter filter = EnsureComponent<MeshFilter>(sigil);
        if (filter.sharedMesh != mesh)
            filter.sharedMesh = mesh;

        Material material = EnsureBossSigilMaterial();
        MeshRenderer renderer = EnsureComponent<MeshRenderer>(sigil);
        if (renderer.sharedMaterial != material)
            renderer.sharedMaterial = material;
        renderer.enabled = true;
        renderer.shadowCastingMode = ShadowCastingMode.Off;

        // 실내 바닥과 같은 이유로 라이트맵에서 뺀다 — uv2 가 없어 남의 자리를 샘플한다
        // (<see cref="BuildGround"/> 의 긴 주석).
        renderer.lightmapIndex = -1;
        renderer.lightmapScaleOffset = new Vector4(1f, 1f, 0f, 0f);
        EnsureComponent<BattleStageIndoorFloorLightmap>(sigil);

        GameObjectUtility.SetStaticEditorFlags(sigil, StaticEditorFlags.BatchingStatic);
    }

    const int BossSigilSegments = 64;

    /// <summary>
    /// 반지름 1 의 원판(삼각 팬). UV 는 중심이 (0.5, 0.5) 이고 가장자리가 프레임에
    /// 내접하므로, <see cref="EnsureBossSigilTextures"/> 가 잘라 둔 문양이 판을 꽉 채운다.
    ///
    /// <para>감김은 <see cref="EnsureIndoorFloorMesh"/> 와 같은 규약(위에서 볼 때 각도가
    /// 줄어드는 순서)이라 노멀이 +Y 다.</para>
    /// </summary>
    static Mesh EnsureBossSigilMesh()
    {
        int ring = BossSigilSegments;
        Vector3[] vertices = new Vector3[ring + 1];
        Vector3[] normals = new Vector3[ring + 1];
        Vector2[] uv = new Vector2[ring + 1];
        int[] triangles = new int[ring * 3];

        vertices[0] = Vector3.zero;
        normals[0] = Vector3.up;
        uv[0] = new Vector2(0.5f, 0.5f);

        for (int i = 0; i < ring; i++)
        {
            float angle = Mathf.PI * 2f * i / ring;
            float x = Mathf.Cos(angle);
            float z = Mathf.Sin(angle);

            vertices[i + 1] = new Vector3(x, 0f, z);
            normals[i + 1] = Vector3.up;
            uv[i + 1] = new Vector2(0.5f + x * 0.5f, 0.5f + z * 0.5f);

            int t = i * 3;
            triangles[t + 0] = 0;
            triangles[t + 1] = 1 + (i + 1) % ring;
            triangles[t + 2] = 1 + i;
        }

        string path = $"{SceneDataFolder}/Sigil_BossHall.asset";
        Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        bool created = mesh == null;
        if (created)
        {
            EnsureFolder(SceneDataFolder);
            mesh = new Mesh();
            AssetDatabase.CreateAsset(mesh, path);
        }

        // 같은 데이터면 같은 바이트가 나오도록 매번 통째로 다시 쓴다(규칙 18 ①).
        mesh.Clear();
        mesh.name = "Sigil_BossHall";
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uv;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();

        EditorUtility.SetDirty(mesh);
        return mesh;
    }

    /// <summary>
    /// 문양 머티리얼. 지면과 <b>같은 셰이더</b>를 쓴다 — 균열 스텐실 패스가 이 셰이더의
    /// 것만 잘라내므로 다른 셰이더면 문양 판만 균열을 무시한다.
    ///
    /// <para><b><c>_EmissionColor</c> 는 검은색으로 둔다.</b> 봉쇄 때 켜는 것은
    /// <see cref="BossHallLockdown"/> 이고, 그쪽은 <c>Renderer.material</c> 사본에 쓰므로
    /// 이 에셋은 런타임에 더러워지지 않는다. <b>키워드도 여기서 켜지 않는다</b> — 이유와
    /// 그 대가는 <see cref="EnsureBossSigilMaterial"/> 안의 주석을 볼 것.</para>
    /// </summary>
    static Material EnsureBossSigilMaterial()
    {
        Shader shader = Shader.Find(CrevasseCuttableLitShaderName);
        if (shader == null)
        {
            throw new InvalidOperationException(
                CrevasseCuttableLitShaderName + " 셰이더를 찾지 못했습니다.");
        }

        Material material = AssetDatabase.LoadAssetAtPath<Material>(BossSigilMaterialPath);
        bool created = material == null;
        if (created)
        {
            EnsureFolder(MaterialFolder);
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, BossSigilMaterialPath);
        }
        else if (material.shader != shader)
        {
            material.shader = shader;
        }

        material.SetTexture(
            "_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(BossSigilAlbedoPath));
        material.SetTextureScale("_BaseMap", Vector2.one);

        Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(BossSigilNormalPath);
        if (normal != null)
        {
            material.EnableKeyword("_NORMALMAP");
            material.SetTexture("_BumpMap", normal);
            material.SetTextureScale("_BumpMap", Vector2.one);
        }

        // emission 맵만 걸어 두고 <b>켜는 일은 런타임에 맡긴다.</b> 여기서 <c>_EMISSION</c> 을
        // 켜 봐야 URP 의 머티리얼 후처리가 다음 import 에 도로 끈다(2026-08-07 실측 — 켜서
        // 저장한 직후에는 켜져 있지만 잠시 뒤 다시 꺼져 있었다). 그래서
        // <see cref="BossHallLockdown"/> 이 자기 머티리얼 사본에서 직접 켠다.
        //
        // <b>그 대가는 빌드에 있다.</b> _EMISSION 은 shader_feature_local_fragment 라 빌드에는
        // "머티리얼 에셋이 켜 놓은 키워드 조합"만 들어간다 — 런타임에만 켜는 키워드는 그 수집을
        // 통째로 빠져나간다. 그래서 에디터에서는 멀쩡한데(셰이더를 그때그때 컴파일하므로)
        // 빌드에서만 문양이 죽는다. 2026-08-07 실측: 빌드에 들어간 이 셰이더 variant 200개 중
        // _EMISSION 을 가진 것이 0개였고, WebGL 배포본에서 룬과 중앙 문양만 검게 남았다.
        // 그 조합은 Assets/Settings/BattleShaderVariants.shadervariants 가 붙잡아 둔다
        // (Preloaded Shaders 에 물려 있어 stripping 을 막고 첫 로딩에 미리 컴파일한다).
        // <b>조명 구성을 바꾸면 그 등록도 다시 수집해야 한다</b> — 키워드 조합이 달라지면
        // 등록해 둔 variant 가 빗나가 같은 증상이 돌아온다.
        material.SetTexture(
            "_EmissionMap", AssetDatabase.LoadAssetAtPath<Texture2D>(BossSigilEmissionPath));
        material.SetTextureScale("_EmissionMap", Vector2.one);

        // GI 에는 넣지 않는다 — 이 판은 라이트맵에서 빠져 있고, 색이 런타임에 바뀐다.
        material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;

        material.SetTexture("_DetailAlbedoMap", null);
        material.SetTexture("_DetailNormalMap", null);
        material.DisableKeyword("_DETAIL_MULX2");

        // 색은 만들 때만 넣는다 — URP 가 import 마다 legacy 별칭을 gamma 왕복으로 다시
        // 계산해, 매번 덮어쓰면 실행할 때마다 diff 가 난다(<see cref="EnsureGroundMaterial"/>).
        if (created)
        {
            material.SetColor("_BaseColor", Color.white);
            material.SetColor("_EmissionColor", Color.black);
            material.SetFloat("_Smoothness", 0.12f);
            material.SetFloat("_Metallic", 0f);
        }

        EditorUtility.SetDirty(material);
        AssetDatabase.SaveAssets();
        if (created)
            AssetDatabase.ImportAsset(BossSigilMaterialPath, ImportAssetOptions.ForceUpdate);

        return AssetDatabase.LoadAssetAtPath<Material>(BossSigilMaterialPath);
    }

    const int BossSigilBakeSize = 1024;

    /// <summary>이 아래의 초록기는 발광이 아니라 소스의 색 번짐이다 — 잘라 버린다.</summary>
    const float BossSigilGlowFloor = 0.05f;

    /// <summary>남은 초록기를 발광 마스크로 펴는 배수.</summary>
    const float BossSigilGlowGain = 2.2f;

    /// <summary>문양 홈의 normal 세기. 크면 벽면이 가팔라 그림자가 짙어진다.</summary>
    const float BossSigilReliefStrength = 3f;

    /// <summary>
    /// albedo 를 무채색으로 미는 정도(1 = 완전 회색). <b>초록 채널만 눌러서는 안 된다</b> —
    /// 라임은 파랑이 낮아, 초록을 빨강까지 내리면 남는 것이 <b>노란 룬</b>이다(첫 굽기 실측).
    /// 채도를 통째로 빼야 돌이 된다. 소스 바탕돌이 원래 청회색이라 1 이 아니라 조금 남긴다.
    /// </summary>
    const float BossSigilDesaturate = 0.9f;

    /// <summary>발광이 있던 자리를 albedo 에서 어둡게 하는 배수 — 꺼져 있을 때 <b>파인 홈</b>이 된다.</summary>
    const float BossSigilGrooveDarken = 0.4f;

    /// <summary>
    /// 문양 텍스처 세 장(albedo·normal·emission)을 굽는다 — 없을 때만(멱등·결정적).
    ///
    /// <para><b>소스의 초록 발광을 albedo 에서 emission 으로 옮기는 것이 핵심이다.</b>
    /// 생성 그림은 룬이 이미 라임으로 빛나게 그려져 있어 그대로 깔면 <b>보스가 오기 전부터</b>
    /// 바닥이 빛난다. 그러면 봉쇄 순간에 켤 것이 남지 않는다. 그래서 초록이 나머지 두 채널을
    /// 넘어선 만큼(<c>g − min(r, b)</c>)을 발광 세기로 떼어 내고, albedo 에서는 초록을 두 채널
    /// 중 높은 쪽까지 눌러 <b>파인 자국</b>만 남긴다 — 꺼져 있을 때 룬이 조각된 홈으로 읽힌다.</para>
    ///
    /// <para><b>소스는 <see cref="BossSigilSourceFill"/> 만큼만 잘라 쓴다.</b> 그림에는 문양
    /// 바깥에 배경 판석이 함께 그려져 있는데, 그 배경은 이 씬의 판석과 다르므로 원판 안에
    /// 들어오면 두 종류의 바닥이 겹쳐 보인다. 문양의 바깥 링까지만 잘라 원판에 꽉 채운다.</para>
    ///
    /// <para><b>normal 은 albedo 밝기에서 만든다</b>(판석과 같은 방법 —
    /// <see cref="EnsureFlagstoneGroundTextures"/>). 다만 이쪽은 tileable 이 아니므로 미분이
    /// wrap 하지 않고 <b>가장자리에서 멈춘다</b> — wrap 하면 원판 반대편 무늬가 끌려와
    /// 테두리에 없는 굴곡이 생긴다.</para>
    /// </summary>
    static void EnsureBossSigilTextures()
    {
        if (File.Exists(BossSigilAlbedoPath)
            && File.Exists(BossSigilNormalPath)
            && File.Exists(BossSigilEmissionPath))
        {
            return;
        }

        if (!File.Exists(BossSigilSourcePath))
        {
            throw new InvalidOperationException(
                "보스 문양 소스를 찾지 못했습니다: " + BossSigilSourcePath);
        }

        EnsureFolder(MaterialFolder);

        Color[] src = LoadPngPixels(BossSigilSourcePath, out int sw, out int sh);

        int size = BossSigilBakeSize;
        Color[] albedo = new Color[size * size];
        Color[] emission = new Color[size * size];
        float[] height = new float[size * size];

        for (int py = 0; py < size; py++)
        {
            for (int px = 0; px < size; px++)
            {
                float u = (px + 0.5f) / size;
                float v = (py + 0.5f) / size;

                Color c = SampleBilinearWrapped(
                    src, sw, sh,
                    0.5f + (u - 0.5f) * BossSigilSourceFill,
                    0.5f + (v - 0.5f) * BossSigilSourceFill);

                float raw = c.g - Mathf.Min(c.r, c.b);
                float glow = Mathf.Clamp01((raw - BossSigilGlowFloor) * BossSigilGlowGain);

                // 채도를 빼서 돌로 되돌리고(초록 번짐까지 함께 사라진다), 빛나던 자리는
                // 어둡게 눌러 홈으로 남긴다.
                float lum = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
                float fade = Mathf.Lerp(1f, BossSigilGrooveDarken, glow);
                Color stone = new(
                    Mathf.Lerp(c.r, lum, BossSigilDesaturate) * fade,
                    Mathf.Lerp(c.g, lum, BossSigilDesaturate) * fade,
                    Mathf.Lerp(c.b, lum, BossSigilDesaturate) * fade,
                    1f);

                int i = py * size + px;
                albedo[i] = stone;
                emission[i] = new Color(glow, glow, glow, 1f);
                height[i] = stone.r * 0.299f + stone.g * 0.587f + stone.b * 0.114f;
            }
        }

        Color[] normal = new Color[size * size];
        for (int py = 0; py < size; py++)
        {
            int row = py * size;
            int up = Mathf.Min(py + 1, size - 1) * size;
            int down = Mathf.Max(py - 1, 0) * size;

            for (int px = 0; px < size; px++)
            {
                int right = Mathf.Min(px + 1, size - 1);
                int left = Mathf.Max(px - 1, 0);

                float dx = (height[row + right] - height[row + left]) * BossSigilReliefStrength;
                float dy = (height[up + px] - height[down + px]) * BossSigilReliefStrength;

                Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                normal[row + px] = new Color(
                    n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
            }
        }

        WriteBakedPng(albedo, size, BossSigilAlbedoPath);
        WriteBakedPng(normal, size, BossSigilNormalPath);
        WriteBakedPng(emission, size, BossSigilEmissionPath);

        AssetDatabase.ImportAsset(BossSigilAlbedoPath, ImportAssetOptions.ForceUpdate);
        AssetDatabase.ImportAsset(BossSigilNormalPath, ImportAssetOptions.ForceUpdate);
        AssetDatabase.ImportAsset(BossSigilEmissionPath, ImportAssetOptions.ForceUpdate);

        // 원판 하나를 덮는 텍스처라 <b>반복하지 않는다</b> — Repeat 이면 가장자리 보간이
        // 반대편 픽셀을 물어 테두리에 한 줄이 생긴다.
        ApplySigilImport(BossSigilAlbedoPath, TextureImporterType.Default, size);
        ApplySigilImport(BossSigilNormalPath, TextureImporterType.NormalMap, size / 2);
        ApplySigilImport(BossSigilEmissionPath, TextureImporterType.Default, size);
    }

    static void ApplySigilImport(string path, TextureImporterType type, int maxSize)
    {
        TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(path);
        if (importer == null)
            return;

        importer.textureType = type;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.maxTextureSize = maxSize;
        if (type == TextureImporterType.Default)
            importer.sRGBTexture = true;
        importer.SaveAndReimport();
    }

    /// <summary>
    /// 지면 텍스처 한 장이 덮는 실제 거리(m). 타일링과 실내 UV 굽기가 <b>같은 값</b>을 써야
    /// 두 경로의 바닥이 같은 크기의 판석으로 보인다.
    /// </summary>
    static float GroundCoverMeters(BattleStageLayouts.Layout layout)
    {
        GroundSurface surface = GroundSurfaceFor(layout.BaseLayer);
        return surface.Bake.HasValue
            ? surface.Bake.Value.BigCoverMeters
            : surface.Flagstone.HasValue
                ? surface.Flagstone.Value.CoverMeters
                : surface.BaseTileSize;
    }

    /// <summary>
    /// 실내 바닥 메시. <b>경계 폴리곤 안쪽(+ 벽 밑동 몫)만</b> 덮는 평면 메시를 만들어
    /// 에셋으로 굽는다.
    ///
    /// <para><b>왜 사각 평면이면 안 되는가.</b> 이 씬의 등불은 전부 <c>shadows = None</c>
    /// 이라 벽을 통과한다(<see cref="BattleStageLayouts.Layout.Indoor"/>). 벽 밖에 바닥이
    /// 한 뼘이라도 있으면 그 빛을 받아 <b>벽 너머로 바닥이 이어져 보이고</b>, 그러면
    /// "실내"가 아니라 "개활지에 벽을 세운 것"으로 읽힌다. 빛을 막을 수 없으니 빛이 닿을
    /// 바닥을 없앤다.</para>
    ///
    /// <para><b>삼각분할을 하지 않는다.</b> 경계 폴리곤은 변이 전부 축과 나란하므로
    /// (<c>BuildStage3</c> 의 ring), 꼭짓점 좌표로 격자를 만들어 <b>칸을 채우고 가로로
    /// 합치면</b> 사각형 목록이 그대로 나온다. 일반 폴리곤 삼각분할보다 짧고, 무엇보다
    /// <b>칸이 겹치지 않아</b> 같은 평면이 두 번 그려지는 z-fighting 이 생길 수 없다.</para>
    ///
    /// <para><b>격자 좌표에 ±<see cref="BattleStageLayouts.IndoorFloorOutset"/> 을 함께
    /// 넣는 것이 요점이다.</b> 그래야 칸 경계가 정확히 "벽 밑동까지"에 놓여, 폴리곤 밖으로
    /// 내미는 양이 칸 크기에 좌우되지 않는다.</para>
    ///
    /// <para>UV 는 <b>구역 로컬 좌표를 그대로</b> 텍스처 커버 크기로 나눈 값이다. 그래서
    /// 조각이 몇 개로 갈리든 판석 줄눈이 이어지고, 머티리얼 tiling 은 (1,1) 로 둔다.</para>
    /// </summary>
    static Mesh EnsureIndoorFloorMesh(BattleStageLayouts.Layout layout, bool bossHallOnly = false)
    {
        List<Rect> tiles = BuildIndoorFloorTiles(layout, bossHallOnly);

        if (tiles.Count == 0)
        {
            throw new InvalidOperationException(
                $"Stage {layout.Index}: 실내 바닥으로 덮을 칸이 하나도 없습니다. " +
                "경계 폴리곤(Walls)이 닫혀 있는지 확인하세요.");
        }

        float cover = GroundCoverMeters(layout);

        Vector3[] vertices = new Vector3[tiles.Count * 4];
        Vector3[] normals = new Vector3[tiles.Count * 4];
        Vector2[] uv = new Vector2[tiles.Count * 4];
        int[] triangles = new int[tiles.Count * 6];

        for (int i = 0; i < tiles.Count; i++)
        {
            Rect tile = tiles[i];
            int v = i * 4;

            // 반시계(위에서 볼 때)로 네 귀퉁이 — 노멀이 +Y 를 향한다.
            vertices[v + 0] = new Vector3(tile.xMin, 0f, tile.yMin);
            vertices[v + 1] = new Vector3(tile.xMin, 0f, tile.yMax);
            vertices[v + 2] = new Vector3(tile.xMax, 0f, tile.yMax);
            vertices[v + 3] = new Vector3(tile.xMax, 0f, tile.yMin);

            for (int k = 0; k < 4; k++)
            {
                normals[v + k] = Vector3.up;
                uv[v + k] = new Vector2(vertices[v + k].x, vertices[v + k].z) / cover;
            }

            int t = i * 6;
            triangles[t + 0] = v + 0;
            triangles[t + 1] = v + 1;
            triangles[t + 2] = v + 2;
            triangles[t + 3] = v + 0;
            triangles[t + 4] = v + 2;
            triangles[t + 5] = v + 3;
        }

        string suffix = bossHallOnly ? "_BossHall" : string.Empty;
        string path = $"{SceneDataFolder}/Floor_Stage{layout.Index:00}{suffix}.asset";
        Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        bool created = mesh == null;
        if (created)
        {
            EnsureFolder(SceneDataFolder);
            mesh = new Mesh();
            AssetDatabase.CreateAsset(mesh, path);
        }

        // 같은 데이터면 같은 바이트가 나오도록 매번 통째로 다시 쓴다(규칙 18 ①).
        mesh.Clear();
        mesh.name = $"Floor_Stage{layout.Index:00}{suffix}";
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uv;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        EditorUtility.SetDirty(mesh);

        return mesh;
    }

    /// <summary>
    /// 실내 바닥이 덮을 칸(구역 로컬 좌표계의 축 정렬 사각형) 목록.
    /// <see cref="EnsureIndoorFloorMesh"/> 의 요약에 방법을 적어 두었다.
    /// </summary>
    /// <param name="bossHallOnly">
    /// 보스 홀 원 안쪽만 채운다. <b>칸을 합치기 전에 걸러야 한다</b> — 아래에서 한 행의
    /// 이어진 칸을 하나로 합치므로, 합친 뒤에 거르면 <b>x −28~43 을 통째로 덮는 칸 하나</b>가
    /// 나와 원 안팎을 가를 수 없다(실측 — 그렇게 짰다가 칸이 전부 지워졌다).
    /// </param>
    static List<Rect> BuildIndoorFloorTiles(
        BattleStageLayouts.Layout layout, bool bossHallOnly = false)
    {
        float outset = BattleStageLayouts.IndoorFloorOutset;

        float[] xs = GridCoordinates(layout, outset, horizontal: true);
        float[] zs = GridCoordinates(layout, outset, horizontal: false);

        // 원 밖으로 조금 넘겨 깐다 — 벽 밑동까지 덮여야 바닥과 벽 사이에 틈이 안 보인다.
        Vector2 bossCenter = BattleStageLayouts.BossHallCenter;
        float bossReach = BattleStageLayouts.BossHallRadius + outset;

        int cols = xs.Length - 1;
        int rows = zs.Length - 1;
        bool[,] filled = new bool[cols, rows];

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                Vector2 center = new(
                    (xs[c] + xs[c + 1]) * 0.5f,
                    (zs[r] + zs[r + 1]) * 0.5f);

                filled[c, r] =
                    InsideBoundary(layout, center) ||
                    DistanceToBoundary(layout, center) <= outset;

                if (bossHallOnly && Vector2.Distance(center, bossCenter) > bossReach)
                    filled[c, r] = false;
            }
        }

        // 한 행에서 이어진 칸을 하나로 합친다. 세로까지 합치지 않는 것은 조각 수가 이미
        // 충분히 적고(스테이지 3 기준 수십 개), 합치는 코드가 길어지는 값이 없어서다.
        List<Rect> tiles = new();
        for (int r = 0; r < rows; r++)
        {
            int c = 0;
            while (c < cols)
            {
                if (!filled[c, r])
                {
                    c++;
                    continue;
                }

                int end = c;
                while (end + 1 < cols && filled[end + 1, r])
                    end++;

                tiles.Add(Rect.MinMaxRect(xs[c], zs[r], xs[end + 1], zs[r + 1]));
                c = end + 1;
            }
        }

        // 봉쇄용 바닥은 <b>돌문 바깥면에서 자른다.</b> 다른 변에서는 벽 밑동이 넘긴 몫
        // (<see cref="BattleStageLayouts.IndoorFloorOutset"/> = 1m)을 가려 주지만, 문은 경계
        // 폴리곤의 <b>구멍</b>이라 가릴 벽이 없다 — 실측으로 0.40m 가 돌문 너머로 남아
        // "봉쇄됐는데 바닥이 이어져 보인다"가 됐다. 자르는 자리가 곧 돌문 바깥면이므로
        // 돌문이 그 끝을 덮는다. 문에서 먼 변은 원이 이 평면까지 오지 않아 영향이 없다.
        if (bossHallOnly)
        {
            float cut = BossSealOuterX;
            for (int i = tiles.Count - 1; i >= 0; i--)
            {
                Rect tile = tiles[i];
                if (tile.xMin >= cut)
                    tiles.RemoveAt(i);
                else if (tile.xMax > cut)
                    tiles[i] = Rect.MinMaxRect(tile.xMin, tile.yMin, cut, tile.yMax);
            }
        }

        return tiles;
    }

    /// <summary>
    /// 격자선 좌표. 폴리곤 꼭짓점과 <b>그 ±<paramref name="outset"/></b> 을 모두 넣어
    /// 정렬·중복 제거한다.
    /// </summary>
    static float[] GridCoordinates(
        BattleStageLayouts.Layout layout, float outset, bool horizontal)
    {
        SortedSet<float> values = new();
        foreach (BattleStageLayouts.Wall wall in layout.Walls)
        {
            foreach (Vector2 end in new[] { wall.A, wall.B })
            {
                float value = horizontal ? end.x : end.y;
                foreach (float offset in new[] { -outset, 0f, outset })
                {
                    // 끝자리 흔들림으로 같은 선이 둘로 갈리지 않게 mm 단위로 맞춘다.
                    values.Add(Mathf.Round((value + offset) * 1000f) / 1000f);
                }
            }
        }

        float[] sorted = new float[values.Count];
        values.CopyTo(sorted);
        return sorted;
    }

    /// <summary>경계 폴리곤 안인가(ray casting).</summary>
    static bool InsideBoundary(BattleStageLayouts.Layout layout, Vector2 point)
    {
        BattleStageLayouts.Wall[] walls = layout.Walls;
        bool inside = false;

        for (int i = 0, j = walls.Length - 1; i < walls.Length; j = i++)
        {
            Vector2 a = walls[i].A;
            Vector2 b = walls[j].A;

            if ((a.y > point.y) != (b.y > point.y) &&
                point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    /// <summary>경계 폴리곤의 변까지 가장 가까운 거리.</summary>
    static float DistanceToBoundary(BattleStageLayouts.Layout layout, Vector2 point)
    {
        float best = float.MaxValue;

        foreach (BattleStageLayouts.Wall wall in layout.Walls)
        {
            Vector2 delta = wall.B - wall.A;
            float lengthSquared = delta.sqrMagnitude;
            float t = lengthSquared < 1e-6f
                ? 0f
                : Mathf.Clamp01(Vector2.Dot(point - wall.A, delta) / lengthSquared);

            best = Mathf.Min(best, Vector2.Distance(point, wall.A + delta * t));
        }

        return best;
    }

    /// <summary>
    /// 지면 머티리얼. <b>셰이더는 반드시 <c>NAN2026/Lit Crevasse Stencil</c></b> 이다 —
    /// 평범한 <c>URP/Lit</c> 에는 <c>DarkKnightCrevasseGroundVisibility</c> 패스와
    /// <c>Stencil { Ref 128, Comp NotEqual }</c> 가 없어서, layer 가 맞아도 E 스킬의 직선
    /// 균열이 지면을 파지 못하고 그냥 위에 겹쳐 그려진다.
    ///
    /// <para><b>스테이지마다 하나씩 두는 이유는 타일링 하나뿐이다.</b> built-in Plane 의 UV 는
    /// 오브젝트를 아무리 키워도 0~1 이라, 구역이 44×79 · 66×66 · 88×90 으로 크기가 다른 지금
    /// 머티리얼 하나를 공유하면 텍스처가 구역마다 다르게 늘어난다. 셰이더와 텍스처는 완전히
    /// 공유하고 <c>_BaseMap</c> 의 tiling 만 구역 크기에서 계산한다.</para>
    ///
    /// <para><b>tiling 은 매번 다시 쓰고 색은 만들 때만 쓴다.</b> tiling 은 레이아웃만의
    /// 결정적 함수라 레벨 디자인이 바뀌면 따라가야 하고, 같은 값을 다시 넣는 것은 diff 를
    /// 만들지 않는다. 반면 색은 URP 가 import 마다 legacy 별칭 <c>_Color</c> 를
    /// <c>_BaseColor</c> 에서 다시 계산하므로(gamma 변환이 끼어 미세하게 어긋난다) 매번
    /// 덮어쓰면 실행할 때마다 diff 가 난다(규칙 18 ①). 색을 바꾸려면 에셋을 지우고 다시 돌린다.</para>
    /// </summary>
    static Material EnsureGroundMaterial(BattleStageLayouts.Layout layout)
    {
        GroundSurface surface = GroundSurfaceFor(layout.BaseLayer);
        string path = $"{MaterialFolder}/M_Ground_Stage{layout.Index:00}.mat";

        Shader shader = Shader.Find(CrevasseCuttableLitShaderName);
        if (shader == null)
        {
            throw new InvalidOperationException(
                CrevasseCuttableLitShaderName + " 셰이더를 찾지 못했습니다.");
        }

        Texture2D albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(surface.AlbedoPath);
        if (albedo == null)
        {
            throw new InvalidOperationException(
                "지면 텍스처를 찾지 못했습니다: " + surface.AlbedoPath);
        }

        Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(surface.NormalPath);

        // detiled — 소스를 타일마다 다른 위상·방향으로 섞은 큰 비반복 텍스처로 갈아끼운다.
        // 없으면 한 번 굽는다(멱등·결정적). 이후엔 이 baked 텍스처가 _BaseMap/_BumpMap 이 되고,
        // 맵에는 BigCoverMeters 크기로 몇 번만 깔린다(아래 tiling).
        if (surface.Bake.HasValue)
        {
            (string bakedAlbedo, string bakedNormal) =
                EnsureDetiledGroundTextures(surface.Bake.Value, surface.AlbedoPath, surface.NormalPath);
            Texture2D da = AssetDatabase.LoadAssetAtPath<Texture2D>(bakedAlbedo);
            if (da != null) albedo = da;
            Texture2D dn = AssetDatabase.LoadAssetAtPath<Texture2D>(bakedNormal);
            if (dn != null) normal = dn;
        }

        // 판석 — 소스를 판석 크기로 잘라 줄눈을 넣어 굽는다. normal 은 소스에 없으므로
        // 줄눈 골에서 <b>절차적으로 만든다</b>(실내 바닥은 그 골이 전부다).
        if (surface.Flagstone.HasValue)
        {
            (string slabAlbedo, string slabNormal) =
                EnsureFlagstoneGroundTextures(surface.Flagstone.Value, surface.AlbedoPath);
            Texture2D fa = AssetDatabase.LoadAssetAtPath<Texture2D>(slabAlbedo);
            if (fa != null) albedo = fa;
            Texture2D fn = AssetDatabase.LoadAssetAtPath<Texture2D>(slabNormal);
            if (fn != null) normal = fn;
        }

        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        bool created = material == null;
        if (created)
        {
            EnsureFolder(MaterialFolder);
            material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
        }
        else if (material.shader != shader)
        {
            material.shader = shader;
        }

        // detiled·판석은 큰 텍스처라 그 커버 크기로 몇 번만 깐다. 그 외는 소스 타일 크기대로.
        //
        // <b>실내는 tiling 을 쓰지 않는다.</b> built-in Plane 은 UV 가 0~1 이라 오브젝트
        // 크기를 tiling 으로 되갚아야 하지만, 실내 바닥은 폴리곤 모양 메시라
        // <see cref="EnsureIndoorFloorMesh"/> 가 <b>UV 를 월드 좌표로 직접 굽는다.</b>
        // 여기서 또 곱하면 두 번 적용된다.
        Vector2 tiling = layout.Indoor
            ? Vector2.one
            : layout.TerrainSize / GroundCoverMeters(layout);

        material.SetTexture("_BaseMap", albedo);
        material.SetTextureScale("_BaseMap", tiling);
        if (normal != null)
        {
            material.EnableKeyword("_NORMALMAP");
            material.SetTexture("_BumpMap", normal);
            material.SetTextureScale("_BumpMap", tiling);
        }

        // detail(MULX2) 은 쓰지 않는다 — 반복은 detiled 베이킹이 근본에서 없앤다. 텍스처 참조를
        // <b>명시적으로 비운다</b> — 남겨 두면 URP 머티리얼 검증이 assigned 텍스처를 보고 키워드를
        // 다시 켜고(실측), 옛 매크로 노이즈에 대한 dangling 참조도 남는다.
        material.SetTexture("_DetailAlbedoMap", null);
        material.SetTexture("_DetailNormalMap", null);
        material.DisableKeyword("_DETAIL_MULX2");

        if (created)
        {
            material.SetColor("_BaseColor", surface.Tint);
            material.SetFloat("_Smoothness", 0f);
            material.SetFloat("_Metallic", 0f);
        }

        EditorUtility.SetDirty(material);
        AssetDatabase.SaveAssets();
        if (created)
        {
            // 만든 직후 한 번 다시 import 해 URP 의 별칭 동기화를 이 실행 안에서 끝낸다.
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        }

        return AssetDatabase.LoadAssetAtPath<Material>(path);
    }

    /// <summary>
    /// <b>detiled(비반복) 지면 텍스처</b>(albedo·normal)를 굽는다 — 없을 때만(멱등·결정적).
    /// 소스를 <see cref="DetiledBake.InternalRepeat"/>² 타일 격자로 나눠 <b>타일마다 무작위
    /// 위상으로</b> 샘플하고 이웃 타일과 부드럽게 섞는다(텍스처 bombing). 같은 무늬가 규칙적으로
    /// 반복되지 않아 큰 텍스처 한 장이 사실상 비반복이 되고, 40m 크기로 몇 번만 깔면 top-down
    /// 에서도 격자가 사라진다.
    ///
    /// <para><b>소스는 PNG 바이트에서 직접 읽는다.</b> 노멀맵으로 import 된 텍스처를
    /// <c>GetPixels</c> 하면 플랫폼별 인코딩(DXT5nm swizzle)이라 값이 어긋난다.
    /// <see cref="ImageConversion.LoadImage"/> 로 파일을 열면 저작 당시의 RGB 를 그대로 얻는다.</para>
    ///
    /// <para>구운 뒤 importer 를 맞춘다 — albedo 는 sRGB, normal 은 NormalMap 타입. 그래야
    /// 셰이더가 각각 올바로 디코드한다.</para>
    /// </summary>
    static (string albedoPath, string normalPath) EnsureDetiledGroundTextures(
        DetiledBake bake, string srcAlbedoPath, string srcNormalPath)
    {
        string outAlbedo = bake.AlbedoPath;
        string outNormal = bake.NormalPath;

        if (File.Exists(outAlbedo) && File.Exists(outNormal))
            return (outAlbedo, outNormal);

        EnsureFolder(MaterialFolder);

        Color[] srcAlbedo = LoadPngPixels(srcAlbedoPath, out int aw, out int ah);
        Color[] srcNormal = LoadPngPixels(srcNormalPath, out int nw, out int nh);

        BakeDetiled(bake, srcAlbedo, aw, ah, bake.AlbedoSize, false, outAlbedo);
        BakeDetiled(bake, srcNormal, nw, nh, bake.NormalSize, true, outNormal);

        AssetDatabase.ImportAsset(outAlbedo, ImportAssetOptions.ForceUpdate);
        AssetDatabase.ImportAsset(outNormal, ImportAssetOptions.ForceUpdate);

        TextureImporter impA = (TextureImporter)AssetImporter.GetAtPath(outAlbedo);
        if (impA != null)
        {
            impA.textureType = TextureImporterType.Default;
            impA.sRGBTexture = true;
            impA.wrapMode = TextureWrapMode.Repeat;
            impA.SaveAndReimport();
        }

        TextureImporter impN = (TextureImporter)AssetImporter.GetAtPath(outNormal);
        if (impN != null)
        {
            impN.textureType = TextureImporterType.NormalMap;
            impN.wrapMode = TextureWrapMode.Repeat;
            impN.SaveAndReimport();
        }

        return (outAlbedo, outNormal);
    }

    /// <summary>
    /// <b>판석 바닥 텍스처</b>(albedo·normal)를 굽는다 — 없을 때만(멱등·결정적).
    /// 소스를 판석 한 장 크기로 잘라 격자로 늘어놓고 사이에 줄눈을 판다.
    ///
    /// <para><b><see cref="BakeDetiled"/> 와 목적이 반대다.</b> 그쪽은 타일 경계를 섞어
    /// 반복을 지우지만, 여기서는 경계가 <b>줄눈이라 보여야 한다.</b> 대신 판석 <b>안쪽</b>
    /// 무늬는 판석마다 위상·방향(D4)을 바꿔 뽑으므로, 격자는 규칙적이면서 돌은 제각각이다 —
    /// 그러지 않으면 같은 돌이 8×8 로 늘어서 격자가 두 겹으로 보인다.</para>
    ///
    /// <para><b>normal 은 소스에 없으므로 만든다.</b> 줄눈까지의 거리로 높이를 세우고
    /// 중앙차분으로 미분하면, 판석 안(평평한 곳)에서는 (0,0,1)이 나오고 줄눈 벽면에서만
    /// 기울어진다. 색만 어둡게 하면 <b>바닥에 격자를 그려 놓은 것</b>으로 보인다 — 쿼터뷰는
    /// 지면을 43° 로 비스듬히 보므로 골이 실제로 파여야 그림자가 생기고, 그 그림자가
    /// 판석을 개별 돌로 만든다.</para>
    ///
    /// <para>미분과 소스 샘플 모두 <b>wrap</b> 하므로 구운 텍스처는 이음매 없이 tileable 하다.</para>
    /// </summary>
    static (string albedoPath, string normalPath) EnsureFlagstoneGroundTextures(
        FlagstoneBake bake, string srcAlbedoPath)
    {
        string outAlbedo = bake.AlbedoPath;
        string outNormal = bake.NormalPath;

        if (File.Exists(outAlbedo) && File.Exists(outNormal))
            return (outAlbedo, outNormal);

        EnsureFolder(MaterialFolder);

        Color[] src = LoadPngPixels(srcAlbedoPath, out int sw, out int sh);

        int size = bake.Size;
        int slabs = Mathf.Max(1, Mathf.RoundToInt(bake.CoverMeters / bake.SlabMeters));
        int slabPx = Mathf.Max(2, size / slabs);
        float groutPx = Mathf.Max(1f, bake.GroutMeters * (size / bake.CoverMeters));

        Color[] albedo = new Color[size * size];
        float[] height = new float[size * size];

        for (int py = 0; py < size; py++)
        {
            int cy = py / slabPx;
            int fy = py - cy * slabPx;

            for (int px = 0; px < size; px++)
            {
                int cx = px / slabPx;
                int fx = px - cx * slabPx;

                // 판석 네 변 중 가장 가까운 것까지의 거리 → 골 바닥(0)에서 판석 면(1)으로.
                float edge = Mathf.Min(
                    Mathf.Min(fx, slabPx - 1 - fx),
                    Mathf.Min(fy, slabPx - 1 - fy));
                float lift = SmoothStep01(Mathf.Clamp01(edge / groutPx));

                int orient = Mathf.Min(7, (int)(NoiseHash01(cx, cy, 4) * 8f));
                D4Matrix(orient, out int ma, out int mb, out int mc, out int md);

                float u = fx / (float)slabPx;
                float v = fy / (float)slabPx;
                Color c = SampleBilinearWrapped(
                    src, sw, sh,
                    ma * u + mb * v + NoiseHash01(cx, cy, 1),
                    mc * u + md * v + NoiseHash01(cy, cx, 2));

                float shade = 1f + (NoiseHash01(cx, cy, 3) - 0.5f) * bake.ShadeJitter;
                float dark = Mathf.Lerp(bake.GroutDarkness, 1f, lift) * shade;

                albedo[py * size + px] = new Color(c.r * dark, c.g * dark, c.b * dark, 1f);
                height[py * size + px] = lift;
            }
        }

        Color[] normal = new Color[size * size];
        for (int py = 0; py < size; py++)
        {
            int row = py * size;
            int up = ((py + 1) % size) * size;
            int down = ((py - 1 + size) % size) * size;

            for (int px = 0; px < size; px++)
            {
                int right = (px + 1) % size;
                int left = (px - 1 + size) % size;

                float dx = (height[row + right] - height[row + left]) * bake.ReliefStrength;
                float dy = (height[up + px] - height[down + px]) * bake.ReliefStrength;

                Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                normal[row + px] = new Color(
                    n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
            }
        }

        WriteBakedPng(albedo, size, outAlbedo);
        WriteBakedPng(normal, size, outNormal);

        AssetDatabase.ImportAsset(outAlbedo, ImportAssetOptions.ForceUpdate);
        AssetDatabase.ImportAsset(outNormal, ImportAssetOptions.ForceUpdate);

        TextureImporter impA = (TextureImporter)AssetImporter.GetAtPath(outAlbedo);
        if (impA != null)
        {
            impA.textureType = TextureImporterType.Default;
            impA.sRGBTexture = true;
            impA.wrapMode = TextureWrapMode.Repeat;
            impA.SaveAndReimport();
        }

        TextureImporter impN = (TextureImporter)AssetImporter.GetAtPath(outNormal);
        if (impN != null)
        {
            impN.textureType = TextureImporterType.NormalMap;
            impN.wrapMode = TextureWrapMode.Repeat;
            impN.SaveAndReimport();
        }

        return (outAlbedo, outNormal);
    }

    static void WriteBakedPng(Color[] pixels, int size, string path)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.SetPixels(pixels);
        tex.Apply(false, false);
        File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
    }

    /// <summary>PNG 파일을 열어 <b>저작 당시의 RGB 픽셀</b>을 그대로 읽는다(import 인코딩 우회).</summary>
    static Color[] LoadPngPixels(string assetPath, out int width, out int height)
    {
        byte[] bytes = File.ReadAllBytes(assetPath);
        Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
        ImageConversion.LoadImage(tex, bytes);
        Color[] pixels = tex.GetPixels();
        width = tex.width;
        height = tex.height;
        UnityEngine.Object.DestroyImmediate(tex);
        return pixels;
    }

    /// <summary>
    /// 텍스처 bombing 으로 <paramref name="outSize"/>² 비반복 텍스처를 굽는다. 소스를
    /// <see cref="DetiledBake.InternalRepeat"/> 타일로 나누고, 각 출력 픽셀에서 이웃 네 타일을 각자의
    /// 무작위 위상으로 샘플해 부드러운 가중치로 섞는다. 격자값은 고정 해시라 결정적이다.
    ///
    /// <para><paramref name="isNormal"/> 이면 탄젠트 노멀(±)로 풀어 가중 합 후 정규화한다 —
    /// RGB 를 그냥 섞으면 노멀 길이가 틀어져 조명이 어긋난다.</para>
    ///
    /// <para><b>알베도는 평균이 아니라 분산 보존으로 섞는다.</b> 서로 다른 무늬를 가중 평균하면
    /// 값이 평균 쪽으로 수렴해 <b>대비가 통째로 사라진다</b> — 자갈을 그냥 평균으로 구웠더니
    /// 돌 경계가 없는 모래가 나왔다(2026-07-31 실측). 소스의 평균색을 기준으로 편차만 섞은 뒤
    /// <c>1/√Σw²</c> 로 되키우면, 네 장이 고르게 섞이는 자리에서도 원본만큼의 대비가 남는다.
    /// 한 타일이 지배하는 자리에서는 계수가 1 이 되어 소스 그대로다.</para>
    /// </summary>
    static void BakeDetiled(
        DetiledBake bake, Color[] src, int sw, int sh, int outSize, bool isNormal, string outPath)
    {
        int f = bake.InternalRepeat;
        Color[] outPx = new Color[outSize * outSize];

        // 분산 보존이 기준으로 쓰는 소스 평균색. 노멀에는 쓰지 않는다(정규화가 대신한다).
        float meanR = 0f, meanG = 0f, meanB = 0f;
        if (!isNormal)
        {
            for (int i = 0; i < src.Length; i++)
            {
                meanR += src[i].r;
                meanG += src[i].g;
                meanB += src[i].b;
            }

            float invCount = 1f / src.Length;
            meanR *= invCount;
            meanG *= invCount;
            meanB *= invCount;
        }

        for (int py = 0; py < outSize; py++)
        {
            float v = (py + 0.5f) / outSize;
            for (int px = 0; px < outSize; px++)
            {
                float u = (px + 0.5f) / outSize;

                float pfx = u * f;
                float pfy = v * f;
                int ix = Mathf.FloorToInt(pfx);
                int iy = Mathf.FloorToInt(pfy);
                float fx = pfx - ix;
                float fy = pfy - iy;

                float rSum = 0f, gSum = 0f, bSum = 0f;
                float nx = 0f, ny = 0f, nz = 0f;
                float wSum = 0f, wSqSum = 0f;

                for (int dy = 0; dy < 2; dy++)
                {
                    for (int dx = 0; dx < 2; dx++)
                    {
                        int cwx = (((ix + dx) % f) + f) % f;
                        int cwy = (((iy + dy) % f) + f) % f;

                        // 이 타일만의 <b>위상(offset) + 방향(D4)</b>. 위상만 흔들면 소스의 특징적
                        // 얼룩이 늘 같은 방향으로 나와 "같은 얼룩 반복"으로 읽힌다(2026-07-31 실측).
                        // 방향(90° 회전·플립 8 종)까지 섞으면 얼룩이 여러 방향으로 흩어진다. D4 는
                        // 정수 행렬이라 격자를 보존 → 큰 텍스처가 이음매 없이 tileable 하다.
                        int orient = Mathf.Min(7, (int)(NoiseHash01(cwx, cwy, 4) * 8f));
                        D4Matrix(orient, out int ma, out int mb, out int mc, out int md);
                        float su = ma * pfx + mb * pfy + NoiseHash01(cwx, cwy, 1);
                        float sv = mc * pfx + md * pfy + NoiseHash01(cwy, cwx, 2);
                        Color c = SampleBilinearWrapped(src, sw, sh, su, sv);

                        float wx = dx == 1 ? fx : 1f - fx;
                        float wy = dy == 1 ? fy : 1f - fy;
                        float w = SmoothStep01(wx) * SmoothStep01(wy);

                        // 한 타일을 지배시켜 ghosting 을 줄인다. 지수가 클수록 섞이는 띠가
                        // 좁아진다 — 재질마다 다르다(DetiledBake.TileDominance 참조).
                        w = Mathf.Pow(w, bake.TileDominance) + 1e-5f;

                        if (isNormal)
                        {
                            // 샘플 좌표를 M 으로 돌렸으니 접선 성분(x,y)도 같은 M 으로 돌려야
                            // 조명이 albedo 와 어긋나지 않는다. z 는 그대로.
                            float tnx = c.r * 2f - 1f;
                            float tny = c.g * 2f - 1f;
                            nx += (ma * tnx + mb * tny) * w;
                            ny += (mc * tnx + md * tny) * w;
                            nz += (c.b * 2f - 1f) * w;
                        }
                        else
                        {
                            // 타일마다 밝기를 흔들어 얼룩이 값까지 똑같아 보이지 않게 한다.
                            // 폭은 재질마다 다르다 — DetiledBake.BrightnessJitter 참조.
                            float bj = 1f + (NoiseHash01(cwx, cwy, 3) - 0.5f) * bake.BrightnessJitter;
                            rSum += c.r * bj * w;
                            gSum += c.g * bj * w;
                            bSum += c.b * bj * w;
                        }
                        wSum += w;
                        wSqSum += w * w;
                    }
                }

                Color outC;
                if (isNormal)
                {
                    Vector3 n = new Vector3(nx, ny, nz);
                    n = n.sqrMagnitude > 1e-8f ? n.normalized : new Vector3(0f, 0f, 1f);
                    outC = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
                }
                else
                {
                    float inv = 1f / wSum;

                    // 정규화 가중치의 제곱합 √ 로 나눠 대비를 되돌린다. 한 타일이 지배하면
                    // Σw²/wSum² → 1 이라 계수가 1(소스 그대로), 넷이 고르면 0.25 → 계수 2 다.
                    float gain = 1f / Mathf.Max(1e-4f, Mathf.Sqrt(wSqSum) * inv);
                    outC = new Color(
                        Mathf.Clamp01(meanR + (rSum * inv - meanR) * gain),
                        Mathf.Clamp01(meanG + (gSum * inv - meanG) * gain),
                        Mathf.Clamp01(meanB + (bSum * inv - meanB) * gain),
                        1f);
                }
                outPx[py * outSize + px] = outC;
            }
        }

        Texture2D tex = new Texture2D(outSize, outSize, TextureFormat.RGBA32, false);
        tex.SetPixels(outPx);
        tex.Apply(false, false);
        File.WriteAllBytes(outPath, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
    }

    /// <summary>0..1 UV 를 wrap 해 소스에서 bilinear 로 색을 읽는다.</summary>
    static Color SampleBilinearWrapped(Color[] src, int w, int h, float u, float v)
    {
        u -= Mathf.Floor(u);
        v -= Mathf.Floor(v);
        float x = u * w - 0.5f;
        float y = v * h - 0.5f;
        int x0 = Mathf.FloorToInt(x);
        int y0 = Mathf.FloorToInt(y);
        float tx = x - x0;
        float ty = y - y0;
        int x1 = (((x0 + 1) % w) + w) % w;
        int y1 = (((y0 + 1) % h) + h) % h;
        x0 = ((x0 % w) + w) % w;
        y0 = ((y0 % h) + h) % h;

        Color c00 = src[y0 * w + x0];
        Color c10 = src[y0 * w + x1];
        Color c01 = src[y1 * w + x0];
        Color c11 = src[y1 * w + x1];
        return Color.Lerp(Color.Lerp(c00, c10, tx), Color.Lerp(c01, c11, tx), ty);
    }

    /// <summary>
    /// D4(정사각형 대칭군) 8 종 중 <paramref name="o"/> 번째의 2×2 정수 행렬(회전·플립). 성분이
    /// 정수라 격자를 보존해 <see cref="BakeDetiled"/> 의 큰 텍스처가 이음매 없이 tileable 하다 —
    /// 임의 각도 회전은 이 성질을 깨 40m 마다 이음매가 생긴다.
    /// </summary>
    static void D4Matrix(int o, out int a, out int b, out int c, out int d)
    {
        switch (o)
        {
            default: a = 1; b = 0; c = 0; d = 1; break;    // identity
            case 1: a = 0; b = -1; c = 1; d = 0; break;    // rot90
            case 2: a = -1; b = 0; c = 0; d = -1; break;   // rot180
            case 3: a = 0; b = 1; c = -1; d = 0; break;    // rot270
            case 4: a = -1; b = 0; c = 0; d = 1; break;    // flip X
            case 5: a = 1; b = 0; c = 0; d = -1; break;    // flip Y
            case 6: a = 0; b = 1; c = 1; d = 0; break;     // transpose
            case 7: a = 0; b = -1; c = -1; d = 0; break;   // anti-transpose
        }
    }

    static float SmoothStep01(float t)
    {
        return t * t * (3f - 2f * t);
    }

    static float NoiseHash01(int x, int y, int cells)
    {
        unchecked
        {
            int h = 17;
            h = h * 31 + x;
            h = h * 31 + y;
            h = h * 31 + cells;
            h ^= h >> 13;
            h *= unchecked((int)0x5bd1e995);
            h ^= h >> 15;
            return (h & 0x7fffffff) / (float)int.MaxValue;
        }
    }

    /// <summary>
    /// 지면 바탕 재질 한 벌. 값은 <b>옛 terrain layer 에셋에서 그대로 옮긴 것</b>이다 —
    /// 텍스처는 같은 파일을 가리키고, tint 는 <c>m_DiffuseRemapMax</c>(Grass 0.283,
    /// Cobblestone 0.66)를 옮긴 것이라 terrain 시절과 밝기가 같다.
    /// </summary>
    readonly struct GroundSurface
    {
        public GroundSurface(
            string albedoPath, string normalPath, Color tint,
            float baseTileSize = GroundTextureTileSize, DetiledBake? bake = null,
            FlagstoneBake? flagstone = null)
        {
            AlbedoPath = albedoPath;
            NormalPath = normalPath;
            Tint = tint;
            BaseTileSize = baseTileSize;
            Bake = bake;
            Flagstone = flagstone;
        }

        public string AlbedoPath { get; }
        public string NormalPath { get; }
        public Color Tint { get; }

        /// <summary>
        /// 베이스 텍스처가 한 번 반복되는 거리(m). 기본 2m 는 단(Platform)의 돌과 이음매를 맞춘
        /// 값이다. <b><see cref="Bake"/> 가 있는 구역에는 쓰이지 않는다</b> — 거기 tiling 은
        /// <see cref="DetiledBake.BigCoverMeters"/> 가 정한다.
        /// </summary>
        public float BaseTileSize { get; }

        /// <summary>
        /// detiled 베이킹 설정. 있으면 소스를 타일마다 위상·방향을 섞어 <b>큰 비반복 텍스처로
        /// 구워</b>(<see cref="EnsureDetiledGroundTextures"/>) 정사각 격자 반복을 근본에서 없앤다.
        /// <b>평탄한 mesh 지면을 넓게 까는 구역은 전부 대상이다</b> — 단·경사로가 없어 큰 타일이
        /// 이음매를 깨뜨릴 상대도 없다.
        /// </summary>
        public DetiledBake? Bake { get; }

        /// <summary>
        /// 판석 굽기 설정. 있으면 소스를 <b>판석 크기로 잘라 줄눈을 넣어</b> 굽는다
        /// (<see cref="EnsureFlagstoneGroundTextures"/>). <see cref="Bake"/> 와 <b>동시에 켜지
        /// 않는다</b> — 하나는 반복을 지우고 하나는 격자를 만드는 반대 목적이라, 둘을 겹치면
        /// 애써 만든 격자를 다시 흩뜨린다.
        /// </summary>
        public FlagstoneBake? Flagstone { get; }
    }

    /// <summary>
    /// <see cref="BattleStageLayouts.Layout.BaseLayer"/> 이름을 지면 재질로 옮긴다.
    /// 지금 <b>쓰이는</b> 것은 <c>BrownMud</c>(구역 1)와 <c>Cobblestone</c>(구역 2·3)이고,
    /// <c>Grass</c>·<c>RockyPath</c> 는 <b>팔레트로 남겨 둔 것</b>이라 아무도 안 쓴다.
    /// 모르는 이름이 오면 <b>조용히 넘어가지 않고 던진다</b> — 오타 하나로 지면이 통째로
    /// 다른 재질이 되는 것은 눈으로 알아채기 전에 커밋되기 쉽다.
    /// </summary>
    static GroundSurface GroundSurfaceFor(string baseLayerName)
    {
        switch (baseLayerName)
        {
            case "Grass":
                return new GroundSurface(
                    TerrainTextureFolder + "/T_Grass_Color.png",
                    TerrainTextureFolder + "/T_Grass_NormalDX.png",
                    new Color(0.283f, 0.283f, 0.283f, 1f));

            case "BrownMud":
                // 흙바닥은 detiled — 소스(mud)를 타일마다 위상을 섞어 큰 비반복 텍스처로 구워
                // (파이프라인 생성) 정사각 격자 반복을 근본에서 없앤다. tiling 은 detiled 가 정한다.
                return new GroundSurface(
                    TerrainTextureFolder + "/T_brown_mud_Color.PNG",
                    TerrainTextureFolder + "/T_brown_mud_Normal.PNG",
                    Color.white,
                    bake: Stage1MudBake);

            case "RockyPath":
                // 지금 아무 구역도 쓰지 않는다 — 한때 구역 2 의 바닥이었으나 성벽 안뜰이
                // 흙바닥일 이유가 없어 Cobblestone 으로 갔다. 옛 terrain layer 에 없던
                // 재질이라 물려받을 <c>m_DiffuseRemapMax</c> 가 없고, 흙(1.0)과 자갈(0.66)
                // 사이인 0.85 를 쓴다.
                return new GroundSurface(
                    TerrainTextureFolder + "/T_RockyPath_2k.png",
                    TerrainTextureFolder + "/T_RockyPath_normal.png",
                    new Color(0.85f, 0.85f, 0.85f, 1f));

            case "CourtyardStone":
                // 성벽 안뜰(구역 2). 텍스처는 <c>Cobblestone</c> 과 <b>같은 파일</b>이고
                // 다른 것은 <b>detiled 로 굽는다는 것 하나뿐</b>이다. 2m 짜리 소스를 그대로
                // 깔면 69m 맵에 34.5회 반복돼 <b>정사각 격자 줄무늬가 열린 바닥에 그대로
                // 보인다</b>(실측). 파일 이름의 <c>_2k</c> 는 사실이 아니다 — 소스는 512² 다
                // (PNG 헤더 확인).
                //
                // <b>구역 3 과 이름을 나눈 이유</b> — 3 은 실외 뜰에서 성 내부(실내)로 바뀔
                // 예정이라 바닥이 통째로 갈린다. 같은 이름을 공유하면 2 를 고칠 때마다 3 이
                // 딸려 움직여서, 아직 손대면 안 되는 것이 조용히 바뀐다.
                return new GroundSurface(
                    TextureFolder + "/T_cobblestone_floor_13_diff_2k.png",
                    TextureFolder + "/T_cobblestone_floor_13_nor_dx_2k.png",
                    new Color(0.66f, 0.66f, 0.66f, 1f),
                    bake: Stage2CobbleBake);

            case "Cobblestone":
                // 단(Platform)의 M_Dressing_Stone_Cuttable 과 같은 텍스처다. 같은 것을 쓰는
                // 것이 요점 — 단과 지면이 다른 돌이면 이음매가 눈에 띈다.
                //
                // <b>지금 아무 구역도 쓰지 않는다</b> — 구역 3 이 실내가 되면서
                // <c>KeepFloor</c> 로 갈아탔다. 팔레트로 남겨 둔다.
                return new GroundSurface(
                    TextureFolder + "/T_cobblestone_floor_13_diff_2k.png",
                    TextureFolder + "/T_cobblestone_floor_13_nor_dx_2k.png",
                    new Color(0.66f, 0.66f, 0.66f, 1f));

            case "KeepFloor":
                // 본성 내부(구역 3). <b>깔아 만든 판석 바닥</b>이라 다른 셋과 성질이 다르다 —
                // 나머지는 자연 지면이거나 안뜰이지만 여기는 지붕 아래다.
                //
                // <b>소스가 <c>T_Concrete044D</c> 인 이유는 소거법이다.</b> MedCastle 의 석재
                // 텍스처는 거의 다 아틀라스(한 장에 벽·창·기둥이 섞여 있다)라 바닥에 깔 수가
                // 없고, 타일이 되는 것은 자갈(실외 어휘) · 나무판자 · 이 균일한 돌뿐이다.
                // 균일하다는 것이 여기서는 장점이다 — 무늬가 없어야 판석으로 잘라 줄눈을
                // 넣었을 때 그 격자가 유일한 구조로 읽힌다.
                //
                // normal 소스는 <b>없다</b>(팩에 없다). 그래서 두 번째 인자를 albedo 와 같은
                // 파일로 두고, 실제 normal 은 굽기가 줄눈 골에서 만든다 — 이 자리는
                // <c>EnsureFlagstoneGroundTextures</c> 가 결과로 덮어쓰므로 쓰이지 않는다.
                //
                // tint 는 <c>Cobblestone</c>(0.66)보다 어둡다. 실내는 태양광이 닿지 않아
                // (<c>BattleStageDressing</c> 의 rendering layer) 바닥이 밝으면 <b>어디서
                // 오는지 알 수 없는 빛</b>으로 뜬다.
                return new GroundSurface(
                    TextureFolder + "/T_Concrete044D_2K-PNG_Color.png",
                    TextureFolder + "/T_Concrete044D_2K-PNG_Color.png",
                    new Color(0.52f, 0.52f, 0.55f, 1f),
                    flagstone: KeepFloorBake);

            default:
                throw new InvalidOperationException(
                    $"모르는 지면 바탕 재질입니다: {baseLayerName} " +
                    "(BattleStageLayouts.Layout.BaseLayer)");
        }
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

        HashSet<string> expected = new() { StagePortalName };
        for (int index = 0; index < layout.HealthPotionPickups.Length; index++)
            expected.Add($"HealthPotion_{index + 1:00}");

        EnsurePortal(
            interactions.transform,
            StagePortalName,
            layout.Portal,
            layout.PortalYaw,
            flow);

        // 게임 오버 화면도 걸어서 확인할 수 있게 위험 지대를 둔다. 어느 구역에 두는지는
        // 데이터가 정하고(<c>Hazard</c> 가 null 이면 없다), 여기서는 있는 대로 세운다.
        if (layout.Hazard.HasValue)
        {
            expected.Add(HazardPadName);
            EnsureHazard(
                interactions.transform,
                HazardPadName,
                layout.Hazard.Value,
                flow,
                materials.Hazard);
        }

        // 보스 홀이 있는 구역에만 봉쇄 장치를 둔다.
        if (layout.Index == BossHallStageIndex)
        {
            expected.Add(BossSealName);
            EnsureBossSeal(interactions.transform, materials);
        }

        // 다른 컨테이너와 <b>같은 방식</b>으로 정리한다 — 옛 필드 전리품(Loot_NN)처럼 데이터가
        // 모르는 자식은 여기서 사라지고, 그 사실을 Diff 가 미리 알린다.
        PruneChildren(interactions.transform, expected);
    }

    /// <summary>보스 홀이 있는 구역.</summary>
    const int BossHallStageIndex = 3;

    const string BossSealName = "BossSeal";

    /// <summary>
    /// 봉쇄 돌문의 두께. <b>바닥 메시가 이 값을 함께 쓴다</b> — 문 앞 바닥을 돌문 바깥면에서
    /// 자르기 때문이다(<see cref="BuildIndoorFloorTiles"/>). 두 곳에 따로 적으면 어긋난다.
    /// </summary>
    const float BossSealThickness = 1.2f;

    /// <summary>구역 로컬 기준 돌문 <b>바깥면</b>(통로 쪽)의 x.</summary>
    static float BossSealOuterX =>
        BattleStageLayouts.BossHallDoorCenter.x + BossSealThickness * 0.5f;

    /// <summary>
    /// 돌문의 검은 바깥면을 문 평면에서 얼마나 밀어낼지. <b>돌문 두께로는 모자라다</b> —
    /// 문기둥 dressing(<c>KeepWall_28</c>·<c>KeepWall_45</c>)이 문 평면 밖 <b>1.09m</b>
    /// (끝 x −29.79, 높이 4.05m)까지 나와 있어, 판을 돌문에 붙여 세우면 그 기둥이 판
    /// <b>앞</b>에 서서 봉쇄 뒤에도 환하게 남는다(실측). 기둥 끝보다 바깥에 세워야 덮인다.
    ///
    /// <para>기둥을 <b>끄는</b> 방법은 못 쓴다 — 그 조각은 문 평면에 걸쳐 있어 끄면 방
    /// 안쪽에서 보이는 문기둥까지 사라져 벽에 구멍이 난다.</para>
    /// </summary>
    const float BossSealShellOutset = 1.7f;

    /// <summary>
    /// 돌문 뚜껑의 폭. <b>둘레 벽의 윗판과 값을 따로 쓴다</b> — 둘레 벽은 벽 몸통 안쪽 면
    /// 앞에서 끝나야 하지만(<see cref="BattleStageLayouts.WallShellCapInset"/>), 돌문은
    /// 문기둥 때문에 바깥면 판이 <see cref="BossSealShellOutset"/> 까지 나가 있어 그만큼
    /// 넓은 뚜껑이 필요하다. 예전 둘레 벽과 같던 값(2m)을 그대로 남긴 것이다.
    ///
    /// <para>이 뚜껑도 방 쪽으로 남는 몫이 있지만 <b>봉쇄 중에만 서 있고</b> 문 위라
    /// 둘레 벽의 처마와 성격이 다르다 — 필요해지면 따로 다룬다.</para>
    /// </summary>
    const float BossSealCapWidth = 2f;

    /// <summary>
    /// ⑥ 보스 홀의 <b>봉쇄 장치</b> — 올라오는 돌문과 방 전체를 덮는 진입 트리거를
    /// 한 오브젝트에 담는다.
    ///
    /// <para><b>돌문은 내려간 상태로 만든다.</b> 이 씬에는 천장이 없으므로
    /// (<see cref="BuildWallShell"/> 은 변마다 바깥면과 벽선 위 좁은 뚜껑만 만든다)
    /// 내려오는 벽은 <b>아무것도 없는 검은 허공</b>에서 나온다. 게다가 카메라가 43° 로
    /// 내려다보아 높이 있는 것은 멀수록 화면 위로 밀리므로, 하강 동작의 앞부분이
    /// 화면 밖이라 정작 "내려온다"가 안 보인다. 바닥에서 솟으면 전 구간이 프레임 안이다.</para>
    ///
    /// <para><b>검은 판(Shade)은 두지 않는다 — 방이 서쪽에 있는 지금은 소용이 없다</b>
    /// (2026-08-07). 예전(방이 동쪽·통로가 서쪽)에는 잠긴 뒤에도 통로 바닥이 카메라
    /// 사선에 남아 문 뒤 16m 판이 그것을 막았다. 지금은 통로가 방의 <b>동쪽 = 카메라
    /// 쪽</b>이라 판이 막을 사선 자체가 없고 — 통로 바닥은 바닥 교체
    /// (<c>fullFloor</c>→<c>bossFloor</c>)가 이미 지운다 — 오히려 판이 카메라와
    /// 봉쇄된 문 근처 플레이어 <b>사이</b>에 서서 플레이어를 가린다.
    /// <c>BossHallLockdown.shade</c> 는 null 을 허용한다.</para>
    ///
    /// <para><b>트리거가 방 전체인 이유.</b> 조건이 "플레이어가 방 안에 있을 때"이므로
    /// 문턱만 보면 원거리로 밖에서 정리하고 걸어 들어온 경우를 놓친다.</para>
    /// </summary>
    static void EnsureBossSeal(Transform parent, GreyboxMaterials materials)
    {
        Vector2 door = BattleStageLayouts.BossHallDoorCenter;
        Vector2 center = BattleStageLayouts.BossHallCenter;

        const float slabThickness = BossSealThickness;
        const float slabHeight = 4.4f;

        // 올라온 뒤에도 바닥에 이만큼 박혀 있게 한다 — 밑동에 틈이 보이지 않게.
        const float slabEmbed = 0.1f;

        // 내려간 상태에서는 <b>껍질까지</b> 바닥 밑에 잠겨야 한다. 예전에는 박히는 깊이
        // 0.1m 가 곧 여유의 전부였는데 그 위에 두께 0.1m 짜리 검은 뚜껑이 얹히면서
        // 뚜껑 윗면이 정확히 바닥 높이가 됐다 — 봉쇄 전 문 앞 바닥에 z-fighting 얼룩이
        // 생긴 원인이다. 껍질 두께만큼 더 내리고 그만큼 더 올린다.
        float slabSink = slabEmbed + BattleStageLayouts.WallShellThickness;
        float slabRise = slabHeight + slabEmbed;

        GameObject seal = EnsureChild(parent, BossSealName);
        seal.transform.localPosition = new Vector3(door.x, 0f, door.y);
        seal.transform.localRotation = Quaternion.identity;
        seal.transform.localScale = Vector3.one;

        // 방 전체를 덮는 진입 트리거. center 는 문에서 방 중심까지의 로컬 오프셋이다.
        BoxCollider trigger = EnsureComponent<BoxCollider>(seal);
        trigger.isTrigger = true;
        trigger.center = new Vector3(center.x - door.x, 2f, center.y - door.y);
        trigger.size = new Vector3(
            BattleStageLayouts.BossHallRadius * 1.8f,
            4f,
            BattleStageLayouts.BossHallRadius * 1.8f);

        // 돌문 — 바닥 아래에 숨어 있다가 런타임에 solidHeight 만큼 솟는다.
        // <b>막는 것은 이 박스이고 보이는 것은 그 자식 프리팹이다</b>(엄폐물과 같은 규약).
        GameObject slab = EnsureBox(seal.transform, "Slab", materials.Wall);
        slab.transform.localPosition = new Vector3(0f, -slabHeight * 0.5f - slabSink, 0f);
        slab.transform.localRotation = Quaternion.identity;
        slab.transform.localScale = new Vector3(
            slabThickness, slabHeight, BattleStageLayouts.BossHallDoorWidth + 0.6f);
        slab.GetComponent<MeshRenderer>().enabled = false;

        EnsureSlabVisual(slab.transform);
        EnsureSlabShell(slab.transform);
        EnsureSlabStandoff(slab.transform, slab.transform.localPosition.y + slabRise);

        // 예전 검은 판을 치운다 — 위 주석 참조. 남겨 두면 잠길 때 켜져 플레이어를 가린다.
        DestroyChild(seal.transform, "Shade");

        Transform stageRoot = parent.parent;
        Transform fullGround = stageRoot != null ? stageRoot.Find(GroundObjectName) : null;
        Transform roomGround = stageRoot != null ? stageRoot.Find(BossHallGroundName) : null;
        Transform roomSigil = stageRoot != null ? stageRoot.Find(BossSigilName) : null;

        BossHallLockdown lockdown = EnsureComponent<BossHallLockdown>(seal);
        lockdown.EditorAssign(
            slab.transform,
            null,
            center,
            BattleStageLayouts.BossHallRadius,
            BossSealOuterX,
            slabRise,
            fullGround != null ? fullGround.GetComponent<MeshRenderer>() : null,
            roomGround != null ? roomGround.GetComponent<MeshRenderer>() : null,
            roomSigil != null ? roomSigil.GetComponent<MeshRenderer>() : null);
        EditorUtility.SetDirty(lockdown);
    }

    /// <summary>
    /// 돌문의 <b>검은 껍질</b> — 윗면 뚜껑과 통로 쪽 바깥면. 둘레 벽은
    /// <see cref="BuildWallShell"/> 이 이 둘을 덮는데, 문은 경계 폴리곤의 <b>구멍</b>이라
    /// 그 자리에 벽이 없어 껍질도 없었다. 그래서 봉쇄로 솟은 돌문만 윗면이 환한 성벽
    /// 통로로, 바깥면이 환한 성벽으로 보여 다른 벽과 따로 놀았다.
    ///
    /// <para><b>어느 면이 "바깥"인가.</b> 둘레 벽은 방에서 보면 <b>안쪽 면</b>(석재)이고
    /// 검은 껍질은 반대편이라 눈에 안 띈다. 돌문도 같은 규약을 그대로 쓴다 — 방 쪽은 석재,
    /// 통로 쪽은 검정이다. 플레이어가 방 안쪽에 있으면 카메라도 방 안이라 석재 면을 보고,
    /// 문에 바짝 붙었을 때만 카메라가 통로 쪽으로 넘어가 검은 면을 본다. 둘레 벽 바깥으로
    /// 나갈 수 있었다면 보였을 것과 같은 그림이다.</para>
    ///
    /// <para><b>가림판이 아니다.</b> 이 검은 면은 통로에 있는 물건을 가리지 못한다 — 통로가
    /// 카메라 쪽이라(<see cref="BattleStageLayouts.CameraEye"/> 의 x 가 양수다) 그 물건들이
    /// 이 면보다 앞에 놓이기 때문이다. 예전 <c>Shade</c> 를 없앤 이유가 그것이고, 통로를
    /// 지우는 일은 <see cref="BossHallLockdown"/> 의 렌더러 끄기가 맡는다. 이 면이 하는 일은
    /// <b>돌문 자신</b>을 다른 벽처럼 보이게 하는 것뿐이다.</para>
    ///
    /// <para><b>돌문의 자식</b>이라 함께 솟는다 — 봉쇄 전에는 돌문과 같이 바닥 아래에 있다.
    /// 그래서 정적 배칭을 끈다.</para>
    /// </summary>
    static void EnsureSlabShell(Transform slab)
    {
        Vector3 box = slab.localScale;   // 돌문은 문 크기로 눌린 1×1×1 정육면체다.
        Material material = EnsureWallShellMaterial();
        float thickness = BattleStageLayouts.WallShellThickness;
        float span = box.z + BattleStageLayouts.WallShellCornerOverlap * 2f;

        // ① 윗면 — 정육면체 윗면이 local y 0.5 다. 그 바로 위에 얹는다.
        GameObject cap = EnsureShellBox(slab, "Cap", material, batchingStatic: false);
        cap.transform.localRotation = Quaternion.identity;
        cap.transform.localScale = new Vector3(
            BossSealCapWidth / box.x, thickness / box.y, span / box.z);
        cap.transform.localPosition = new Vector3(
            0f, 0.5f + thickness * 0.5f / box.y, 0f);

        // ② 바깥면 — 통로 쪽(+x)에 세운다. 돌문에 붙이지 않고 문기둥 끝보다 바깥으로
        // 밀어내는 이유는 <see cref="BossSealShellOutset"/> 에 적었다. 높이는 돌문과 같아
        // 기둥(4.05m)을 넘긴다.
        GameObject face = EnsureShellBox(slab, "Face", material, batchingStatic: false);
        face.transform.localRotation = Quaternion.identity;
        face.transform.localScale = new Vector3(thickness / box.x, 1f, span / box.z);
        face.transform.localPosition = new Vector3(BossSealShellOutset / box.x, 0f, 0f);
    }

    /// <summary>
    /// 봉쇄 뒤 <b>돌문 앞을 비우는 낮은 턱</b>. 보이지 않고 <b>막기만</b> 한다 — 메시 없이
    /// 콜라이더뿐이다.
    ///
    /// <para><b>왜 필요한가.</b> 솟은 돌문(4.3m)이 카메라와 플레이어 사이에 서면서 문 안쪽
    /// <b>1.9m</b> 가 사각이 됐다(실측 — 게임 카메라에서 가슴 높이로 raycast). 둘레 벽에
    /// 붙지 못하게 하는 차단 띠(<c>BattleStageLayouts.AddBossHallBand</c>)와 같은 일을
    /// 문 앞에서 한다. 깊이는 그 1.9m 에 플레이어 반경 여유를 더한 값이다.</para>
    ///
    /// <para><b>왜 띠가 아니라 돌문의 자식인가.</b> 띠로 두면 봉쇄 전에도 서 있어 진입로
    /// 6m 를 다시 막는다. 돌문에 매달면 봉쇄 전에는 바닥 아래에 있다가 문과 함께 솟는다 —
    /// <b>막는 시점이 곧 필요해지는 시점</b>이다. 봉쇄는 전멸 뒤에만 걸리므로 적 이동·NavMesh
    /// 와도 무관하다.</para>
    /// </summary>
    static void EnsureSlabStandoff(Transform slab, float raisedCenterY)
    {
        const float depth = 2.2f;
        float height = BattleStageLayouts.CoverHeight;
        Vector3 box = slab.localScale;

        GameObject standoff = EnsureChild(slab, "Standoff");

        // 그리지 않는다 — 이 상자가 하는 일은 막는 것뿐이다. 옛 실행이 남긴 겉모습을 걷어낸다.
        MeshRenderer renderer = standoff.GetComponent<MeshRenderer>();
        if (renderer != null)
            UnityEngine.Object.DestroyImmediate(renderer);
        MeshFilter filter = standoff.GetComponent<MeshFilter>();
        if (filter != null)
            UnityEngine.Object.DestroyImmediate(filter);

        BoxCollider collider = EnsureComponent<BoxCollider>(standoff);
        collider.isTrigger = false;
        collider.center = Vector3.zero;
        collider.size = Vector3.one;

        // 돌문과 함께 움직이므로 정적 배칭을 걸지 않는다.
        GameObjectUtility.SetStaticEditorFlags(standoff, 0);

        standoff.transform.localRotation = Quaternion.identity;
        standoff.transform.localScale = new Vector3(depth / box.x, height / box.y, 1f);
        // 방 쪽(−x) 으로 돌문 안쪽면에 붙이고, <b>올라온 상태에서</b> 밑면이 바닥에 닿게 한다.
        standoff.transform.localPosition = new Vector3(
            -(0.5f + depth * 0.5f / box.x),
            (height * 0.5f - raisedCenterY) / box.y,
            0f);
    }

    /// <summary>
    /// 돌문의 겉모습. 막는 박스는 부모가 갖고 여기는 <b>보이는 것만</b> 맡는다 —
    /// 엄폐물이 <c>Cover</c> 박스와 그 위 프롭으로 갈리는 것과 같은 규약이다.
    ///
    /// <para>부모 박스가 이미 문 크기로 눌려 있으므로 자식은 <b>스케일 1 의 정육면체 안에서
    /// 채워지도록</b> 프리팹 자체 bounds 의 역수로 맞추고, bounds 중심을 원점으로 되돌린다.</para>
    /// </summary>
    static void EnsureSlabVisual(Transform slab)
    {
        const string path = "Assets/Environment/MedCastle/Prefabs/SM_CastleWall.prefab";

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
            return;

        // 크기를 손으로 적어 두지 않는다 — <b>중심</b>도 필요해졌고(피벗 보정), 프리팹이
        // 바뀌면 따라와야 한다. 실측값: 크기 (14.235, 5.904, 4.182) · 중심 (-7.090, 2.910, 1.941).
        if (!TryGetLocalRenderBounds(prefab, out Bounds bounds))
        {
            Debug.LogWarning(
                $"NAN2026_BATTLE_STAGE: {path} 에서 렌더 bounds 를 못 읽어 돌문 겉모습을 " +
                "맞추지 못했습니다.");
            return;
        }

        Transform existing = slab.Find("Visual");
        GameObject visual = existing != null ? existing.gameObject : null;

        if (visual == null)
        {
            visual = (GameObject)PrefabUtility.InstantiatePrefab(prefab, slab);
            visual.name = "Visual";
        }

        // yaw 90 으로 눕히면 프리팹의 긴 축(X)이 문 폭(Z)을 덮는다.
        Quaternion rotation = Quaternion.Euler(0f, 90f, 0f);

        // <b>축을 섞지 않는다.</b> localScale 은 회전 <b>전</b> 자기 축에 적용되므로, yaw 90
        // 뒤의 축 대응을 미리 반영해 x·z 를 맞바꾸면 긴 축과 두께 축이 서로의 배율을 받는다 —
        // 그렇게 해서 두께 0.35m 에 길이 22.5m 인 벽이 문 밖으로 뻗어 나갔다.
        Vector3 scale = new(
            1f / bounds.size.x, 1f / bounds.size.y, 1f / bounds.size.z);

        // <b>피벗이 중심에 없다.</b> SM_CastleWall 은 밑동 모서리가 원점이라 그대로 두면 메시가
        // 부모 한가운데에서 한쪽으로만 뻗는다 — 바닥 위 2.07m 까지 솟아 봉쇄 전에도 보였다.
        // 줄이고 돌린 뒤의 bounds 중심을 원점으로 되돌려야 부모 정육면체에 맞는다.
        visual.transform.localPosition = -(rotation * Vector3.Scale(scale, bounds.center));
        visual.transform.localRotation = rotation;
        visual.transform.localScale = scale;

        foreach (Collider collider in visual.GetComponentsInChildren<Collider>(true))
            collider.enabled = false;
    }

    /// <summary>
    /// 프리팹 <b>루트 기준</b> 렌더 bounds. 크기만이 아니라 <b>중심</b>도 돌려주는 것이 요점이다 —
    /// 피벗이 중심에 없는 에셋은 크기를 맞춰도 자리가 어긋나기 때문이다.
    /// </summary>
    static bool TryGetLocalRenderBounds(GameObject prefabRoot, out Bounds bounds)
    {
        bounds = default;
        bool any = false;
        Matrix4x4 toRoot = prefabRoot.transform.worldToLocalMatrix;

        foreach (MeshFilter filter in prefabRoot.GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh mesh = filter.sharedMesh;
            if (mesh == null)
                continue;

            Matrix4x4 toPrefab = toRoot * filter.transform.localToWorldMatrix;
            Bounds local = mesh.bounds;

            // 자식이 돌아 있을 수 있으므로 여덟 꼭짓점을 옮겨 감싼다.
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 sign = new(
                    (corner & 1) == 0 ? -1f : 1f,
                    (corner & 2) == 0 ? -1f : 1f,
                    (corner & 4) == 0 ? -1f : 1f);
                Vector3 point = toPrefab.MultiplyPoint3x4(
                    local.center + Vector3.Scale(local.extents, sign));

                if (any)
                {
                    bounds.Encapsulate(point);
                }
                else
                {
                    bounds = new Bounds(point, Vector3.zero);
                    any = true;
                }
            }
        }

        return any;
    }

    /// <summary>
    /// 스테이지 출구. <b>적을 전멸시켜야 열린다</b>(§4-3 — "배치된 적 전멸 = 클리어").
    /// 잠긴 동안은 밟아도 발동하지 않고, <see cref="PlacedEnemyManager"/> 의 전멸 판정이
    /// <see cref="TempStageTrigger.Unlock"/> 을 부른다.
    ///
    /// <para><b>바닥 룬 원은 늘 보이고 소용돌이만 나중에 켜진다.</b> 출구가 어디인지는
    /// 처음부터 알아야 동선을 정할 수 있고(§4-3 의 "어느 무리와 언제 싸울지를 플레이어가
    /// 정한다"), 열렸다는 사실은 그와 별개로 눈에 띄어야 하기 때문이다. 소용돌이가
    /// 도는 것이 그 신호다.</para>
    ///
    /// <para><b>겉모습은 <see cref="StagePortalVfxPrefabPath"/> 프리팹이 통째로 갖는다.</b>
    /// 옛 녹색 큐브 <c>Pad</c>/<c>Beacon</c> 이 하던 두 역할이 프리팹의
    /// <c>Closed</c>/<c>Open</c> 갈래로 그대로 옮겨 갔으므로,
    /// <see cref="TempStageTrigger"/> 배선(잠금·<c>unlockedVisual</c>)도 밟는 판정
    /// (트리거 박스)도 바뀌지 않는다 — 바뀐 것은 보이는 것뿐이다.</para>
    ///
    /// <para><b>회전은 자식이 아니라 이 루트가 갖는다.</b> 겉모습만 놓고 보면 어느 쪽이든
    /// 같아 보이지만, 감시·백포트가 <b>컨테이너의 직계 자식 transform 하나</b>를 단위로
    /// 삼기 때문이다(<see cref="BattleStageSceneDiff"/>) — 회전이 <c>Visual</c> 자식에
    /// 있으면 씬에서 포탈을 돌린 손편집을 아무도 보지 못하고 다음 생성에서 조용히
    /// 사라진다. 위치와 회전이 한 transform 에 모여야 엄폐물·프롭과 같은 취급을 받는다.
    /// 트리거는 정육면체(3×3×3)라 돌아도 밟는 판정이 사실상 같다.</para>
    /// </summary>
    static void EnsurePortal(
        Transform parent,
        string name,
        Vector3 groundPosition,
        float yaw,
        GameFlowController flow)
    {
        GameObject portal = EnsureChild(parent, name);
        portal.transform.localPosition = groundPosition;
        portal.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        portal.transform.localScale = Vector3.one;

        BoxCollider trigger = EnsureComponent<BoxCollider>(portal);
        trigger.isTrigger = true;
        trigger.size = new Vector3(3f, 3f, 3f);
        trigger.center = new Vector3(0f, 1.5f, 0f);

        // 옛 큐브 겉모습을 치운다. 남겨 두면 소용돌이 한가운데에 녹색 상자가 박힌다.
        DestroyChild(portal.transform, "Pad");
        DestroyChild(portal.transform, "Beacon");

        GameObject prefab =
            AssetDatabase.LoadAssetAtPath<GameObject>(StagePortalVfxPrefabPath);
        if (prefab == null)
        {
            throw new InvalidOperationException(
                "스테이지 포탈 VFX 프리팹을 찾지 못했습니다: " +
                StagePortalVfxPrefabPath +
                " (메뉴 NAN2026/VFX/스테이지 포탈 생성 이 만듭니다).");
        }

        GameObject visual = EnsureVisualInstance(
            portal.scene,
            portal.transform,
            prefab,
            StagePortalVfxPrefabPath,
            "Visual");
        visual.transform.localPosition = Vector3.zero;
        visual.transform.localRotation = Quaternion.identity;   // 방향은 루트가 갖는다
        visual.transform.localScale = Vector3.one;

        Transform open = visual.transform.Find(StagePortalOpenName);
        if (open == null)
        {
            throw new InvalidOperationException(
                $"{StagePortalVfxPrefabPath} 에 {StagePortalOpenName} 자식이 없습니다. " +
                "열린 포탈을 켤 대상이 없어 배선할 수 없습니다.");
        }

        TempStageTrigger behaviour = EnsureComponent<TempStageTrigger>(portal);
        behaviour.EditorAssign(
            TempStageTrigger.TriggerKind.StageClear,
            flow,
            visualObject: null,
            locksUntilCleared: true,
            unlockedVisualObject: open.gameObject);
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

        // ★ 레이어를 여기서 못 박는다. CopySerialized 는 <b>컴포넌트만</b> 복사하므로
        // GameObject 의 레이어는 따라오지 않고, EnsureRoot 가 새로 만들면 Default(0)
        // 로 생긴다. 그러면 물리 매트릭스에서 꺼 둔 것은 Player(7)↔Enemy(8) 뿐이라
        // <b>Default↔Enemy 가 켜진 채로 남아 적이 플레이어를 밀어낸다</b> —
        // 실전 씬에서 돌진형이 플레이어를 밀어내던 원인이 정확히 이것이었다
        // (2026-07-30). 레이어 배정은 규약이므로 동기화가 지켜야 한다.
        player.layer = PlayerLayer;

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

        // 카메라 값도 CopySerialized 가 원본 씬 것으로 덮어썼다. 그런데 이 씬의 지형은
        // BattleStageLayouts 의 카메라 값을 전제로 생성돼 있으므로(가림 높이·지면 범위가
        // 거기서 나온다) 원본 값이 들어오면 <b>맵과 카메라가 어긋난다</b>. 데이터를 진실로
        // 삼아 다시 대입한다 — 안 그러면 Sync 한 번에 카메라가 조용히 되돌아간다.
        serialized.FindProperty("cameraOffset").vector3Value =
            BattleStageLayouts.CameraOffset;
        serialized.FindProperty("cameraFieldOfView").floatValue =
            BattleStageLayouts.CameraFieldOfView;
        serialized.FindProperty("cameraFramingOffset").floatValue =
            BattleStageLayouts.CameraFramingOffset;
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

        EnsureAudioListenerRig(scene, cameraObject);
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
    ///
    /// <para><b>마커 좌표를 루트에 그대로 넣지 않는다</b> — 마커는 지면 좌표이고 루트는
    /// 캡슐 한가운데다. 그대로 넣으면 캐릭터가 허리까지 바닥에 파묻혀 보인다.
    /// <see cref="PlayerGroundPlacement"/> 참조.</para>
    /// </summary>
    static void PlacePlayerAndCameraAtStart(Scene scene)
    {
        GameObject player = FindRoot(scene, PlayerName);
        Transform start = FindStagePlayerStart(scene, 1);
        if (player == null || start == null)
            return;

        Vector3 rootPosition = PlayerGroundPlacement.RootPositionFor(
            player.GetComponent<CharacterController>(), start.position);
        player.transform.SetPositionAndRotation(rootPosition, start.rotation);

        WebGLTestPlayerController movement =
            player.GetComponent<WebGLTestPlayerController>();
        GameObject cameraObject = FindRoot(scene, CameraName);
        if (movement == null || cameraObject == null)
            return;

        SerializedObject serialized = new(movement);
        Vector3 offset = serialized.FindProperty("cameraOffset").vector3Value;
        if (offset.sqrMagnitude <= 0.0001f)
            return;

        // 프레이밍(플레이어를 화면 중앙보다 위/아래로 놓는 것)까지 같이 재현해야 편집 뷰가
        // 실제 플레이 화면과 같아진다 — 안 그러면 씬에서 맞춘 구도가 플레이에서 어긋난다.
        Quaternion rotation = Quaternion.LookRotation(-offset, Vector3.up);
        float framing = serialized.FindProperty("cameraFramingOffset").floatValue;
        float fieldOfView = serialized.FindProperty("cameraFieldOfView").floatValue;
        Vector3 framingShift = Mathf.Approximately(framing, 0f)
            ? Vector3.zero
            : rotation * Vector3.up *
              (-2f * framing * offset.magnitude *
               Mathf.Tan(fieldOfView * 0.5f * Mathf.Deg2Rad));

        // 카메라의 주시점은 컨트롤러가 쓰는 것과 같아야 한다 — 루트 + 0.8m
        // (WebGLTestPlayerController.SnapCamera). 마커가 아니라 루트를 기준으로 잡는다.
        cameraObject.transform.SetPositionAndRotation(
            rootPosition + Vector3.up * 0.8f + offset + framingShift, rotation);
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
    /// <c>Ground</c> 뿐이다. 지면과 단(Platform)은 <c>Ground(6)</c> 이지만
    /// <b>경사로 · 엄폐물 · 경계는 아직 <c>Default</c></b> 라, 마스크에 <c>Default</c> 를
    /// 더하지 않으면 그 위에서 <b>E 스킬의 그을림과 충격파가 안 나온다.</b></para>
    ///
    /// <para><b>경사로까지 <c>Ground</c> 로 옮기지 않는 이유</b> — 충돌 매트릭스에서
    /// <c>Player(7) × Ground(6)</c> 이 꺼져 있는데 적 프리팹이 layer 7 이다. 옮기면
    /// 적이 그것과 물리 충돌하지 않게 된다.</para>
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
    /// <see cref="MeshCollider"/> 로 잡힌다.</para>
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

        EnsureAudioListenerRig(scene, cameraObject);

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
    /// 배경 음악을 씬에 하나 얹는다. <see cref="BgmPlayer"/> 는 곡을 <b>2D 로</b> 무한
    /// 루프시키므로 소리에 위치가 없고, 그래서 루트에 빈 오브젝트 하나로 둔다.
    ///
    /// <para><b>왜 씬에 손으로 붙이지 않는가</b> — 루트 오브젝트는
    /// <see cref="PruneChildren"/> 범위 밖이라 손으로 붙여도 다음 생성에서 지워지지는
    /// 않지만, 씬을 처음부터 다시 만들면 되살아나지 않는다. 카메라·조명과 같은 취급으로
    /// 생성기가 소유한다.</para>
    ///
    /// <para><b>클립만 매번 대입하고 음량·페이드는 손대지 않는다.</b> 참조가 끊긴 것은
    /// 생성이 고쳐야 하지만, 음량은 귀로 맞추는 값이라 매 생성마다 되돌리면 그 작업이
    /// 계속 날아간다. <see cref="EnsureSceneEssentials"/> 가 이미 있는 카메라 값을
    /// 건드리지 않는 것과 같은 이유다.</para>
    /// </summary>
    static void EnsureBgm(Scene scene)
    {
        GameObject bgmObject = EnsureRoot(scene, BgmName);
        bgmObject.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

        // 나머지 AudioSource 설정(loop·spatialBlend·priority·volume)은 BgmPlayer.Awake 가
        // 런타임에 전부 대입하므로 여기서 적지 않는다 — 두 곳에 적으면 갈라진다.
        // playOnAwake 만 예외로 꺼 둔다: Unity 가 이 플래그를 엔진 쪽에서 처리해서
        // Awake 가 끄기 전에 재생이 시작될 여지를 남기지 않으려는 것이다.
        EnsureComponent<AudioSource>(bgmObject).playOnAwake = false;

        BgmPlayer player = EnsureComponent<BgmPlayer>(bgmObject);

        AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(BgmClipPath);
        if (clip == null)
        {
            Debug.LogWarning(
                $"BGM 클립을 찾지 못해 배경 음악이 무음입니다: {BgmClipPath}", bgmObject);
            return;
        }

        SerializedObject serialized = new(player);
        serialized.FindProperty("clip").objectReferenceValue = clip;
        serialized.ApplyModifiedPropertiesWithoutUndo();

        EnsureBossBgm(bgmObject);
    }

    /// <summary>
    /// 보스곡을 같은 오브젝트의 <see cref="BossBgmDirector"/> 에 물린다. 전환 시점과 정지
    /// 규칙은 그 클래스가 가지고 있고, 여기서는 <b>클립과 루프 구간만</b> 대입한다.
    ///
    /// <para><b>루프 구간 값의 근거</b> — 곡(4분 22초)에서 인트로 48.7초를 지난 지점과 끝
    /// 3초 앞 지점이 정규화 상호상관 0.577 로 가장 닮았고, 두 지점의 RMS 차가 1.1 dB 라
    /// 이었을 때 음량이 튀지 않는다. 상관만 보고 고르면 조용한 브레이크다운을 큰 구간에
    /// 붙여 놓게 된다(첫 탐색이 그렇게 나왔다 — <c>asset-ledger.md</c> 의 보스곡 행).</para>
    ///
    /// <para><b>음량은 대입하지 않는다</b> — 위 <see cref="EnsureBgm"/> 주석과 같은 이유로
    /// 귀로 맞춘 값을 매 생성마다 되돌리지 않는다.</para>
    /// </summary>
    /// <summary>
    /// 귀를 <b>카메라에서 떼어 플레이어 위치로</b> 옮긴다(<see cref="AudioListenerRig"/>).
    ///
    /// <para><b>왜 카메라에 두면 안 되는가</b> — 쿼터뷰 카메라는 플레이어를 오프셋
    /// <c>(8.1, 16.4, -8.1)</c> 로 따라다녀 <b>항상 정확히 20.0m</b> 떨어져 있다. 효과음은
    /// 3D + 선형 감쇠(<c>SfxPlayer</c> 의 min 3m / max 35m)라 20m 에서 음량이 0.47 로
    /// 깎이고, 무엇보다 <b>발밑의 적(20.0m)과 5m 밖의 적(20.6m)이 리스너 기준 4% 차이</b>
    /// 밖에 안 나 거리 감쇠도 좌우 정위도 죽는다. 이 리그는 그 문제를 풀려고 만들어졌지만
    /// 테스트 씬에만 있었고 전투 씬에는 옮겨지지 않았다(2026-08-09 확인).</para>
    ///
    /// <para><b>positionSource 가 비어도 치명적이지 않다</b> — 생성 순서상 카메라가 플레이어보다
    /// 먼저 만들어지므로 완전히 새 씬에서는 여기서 플레이어를 못 찾을 수 있다. 그 경우
    /// <see cref="AudioListenerRig"/> 가 런타임에 스스로 찾아 붙는다.</para>
    /// </summary>
    static void EnsureAudioListenerRig(Scene scene, GameObject cameraObject)
    {
        // 카메라에 붙어 있던 귀를 뗀다. 남겨 두면 리스너가 2개가 되어 Unity 가 경고를
        // 내고 어느 쪽이 쓰이는지 모호해진다.
        AudioListener onCamera = cameraObject.GetComponent<AudioListener>();
        if (onCamera != null)
            UnityEngine.Object.DestroyImmediate(onCamera);

        GameObject rigObject = EnsureRoot(scene, AudioListenerName);
        rigObject.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        EnsureComponent<AudioListener>(rigObject);
        AudioListenerRig rig = EnsureComponent<AudioListenerRig>(rigObject);

        SerializedObject serialized = new(rig);
        serialized.FindProperty("rotationSource").objectReferenceValue =
            cameraObject.transform;

        GameObject player = FindRoot(scene, PlayerName);
        if (player != null)
        {
            serialized.FindProperty("positionSource").objectReferenceValue =
                player.transform;
        }

        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    static void EnsureBossBgm(GameObject bgmObject)
    {
        BossBgmDirector director = EnsureComponent<BossBgmDirector>(bgmObject);

        AudioClip bossClip = AssetDatabase.LoadAssetAtPath<AudioClip>(BossBgmClipPath);
        if (bossClip == null)
        {
            Debug.LogWarning(
                $"보스 BGM 클립을 찾지 못해 보스전 음악이 바뀌지 않습니다: {BossBgmClipPath}",
                bgmObject);
            return;
        }

        director.EditorAssign(bossClip, BossBgmLoopStart, BossBgmLoopEnd);
        EditorUtility.SetDirty(director);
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

            // 조우를 <b>먼저</b> 배선한다 — 매니저가 그 참조를 받아야 "전멸이 출구를 열지
            // 않는다"를 알 수 있고, 조우가 없는 구역에서는 null 이 그대로 넘어간다.
            BossHallEncounter encounter = WireBossEncounter(
                stageRoot, player != null ? player.transform : null, flow);

            PlacedEnemyManager manager =
                EnsureComponent<PlacedEnemyManager>(enemiesRoot.gameObject);
            manager.EditorAssign(
                player != null ? player.transform : null,
                flow,
                layout.LootDropCount,
                lootDrop,
                FindStageExitGate(stageRoot),
                FindBossHallLockdown(stageRoot),
                encounter);
            manager.EditorAssignPotion(
                layout.PotionCarrierIndex,
                HealthPotionSetup.LoadOrCreatePrefab());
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
    /// 보스 조우의 참조를 씬 상태에서 다시 계산해 채운다. 보스가 없는 구역에서는
    /// <c>null</c> 을 돌려주고, 그러면 그 구역은 지금까지와 똑같이 <b>전멸이 곧 출구</b>다.
    ///
    /// <para><b>체력 컴포넌트를 따로 넘긴다</b> — 조우가 죽음을 듣는 대상인데, 보스는 꺼진
    /// 채로 시작해 <c>SevarogBossController.Health</c> 가 아직 null 이기 때문이다
    /// (<c>Awake</c> 가 안 돌았다). 컴포넌트 참조 자체는 꺼진 오브젝트에서도 잡힌다.</para>
    /// </summary>
    static BossHallEncounter WireBossEncounter(
        Transform stageRoot, Transform player, GameFlowController flow)
    {
        Transform root = stageRoot.Find(BossContainerName);
        if (root == null)
            return null;

        Transform bossObject = root.Find(BossObjectName);
        if (bossObject == null)
        {
            Debug.LogWarning(
                $"[BattleStage] {BossContainerName} 안에 {BossObjectName} 이 없습니다 — " +
                "보스 조우를 배선하지 못했습니다.", root);
        }

        BossHallEncounter encounter =
            EnsureComponent<BossHallEncounter>(root.gameObject);
        encounter.EditorAssign(
            FindBossHallLockdown(stageRoot),
            bossObject != null
                ? bossObject.GetComponent<SevarogBossController>()
                : null,
            bossObject != null ? bossObject.GetComponent<EnemyHealth>() : null,
            player,
            FindStageExitGate(stageRoot),
            flow);
        EditorUtility.SetDirty(encounter);
        return encounter;
    }

    /// <summary>보스 홀이 없는 구역에서는 <c>null</c> 이고, 그러면 전멸이 아무것도 무장하지 않는다.</summary>
    static BossHallLockdown FindBossHallLockdown(Transform stageRoot)
    {
        Transform interactions = stageRoot.Find(InteractionsName);
        Transform seal =
            interactions != null ? interactions.Find(BossSealName) : null;
        return seal != null ? seal.GetComponent<BossHallLockdown>() : null;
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

    /// <summary>
    /// 이름이 같은 자식이 있으면 지운다. <b>겉모습을 갈아탈 때 옛것을 치우는 통로</b>다 —
    /// 생성은 멱등이라 옛 오브젝트를 아무도 지워 주지 않는다.
    /// </summary>
    static void DestroyChild(Transform parent, string name)
    {
        Transform stale = parent.Find(name);
        if (stale != null)
            UnityEngine.Object.DestroyImmediate(stale.gameObject);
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
            Material hazard)
        {
            Wall = wall;
            Highground = highground;
            Ramp = ramp;
            Obstacle = obstacle;
            Loot = loot;
            Hazard = hazard;
        }

        public Material Wall { get; }
        public Material Highground { get; }
        public Material Ramp { get; }
        public Material Obstacle { get; }
        public Material Loot { get; }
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
            // 밟아야 하는 것들은 지형과 확실히 구분되는 색으로 둔다. 포탈만 빠진 이유는
            // 겉모습이 greybox 를 졸업하고 VFX 프리팹으로 갔기 때문이다
            // (<see cref="StagePortalVfxPrefabPath"/>).
            EnsureMaterial("M_Greybox_Loot", new Color(0.20f, 0.85f, 0.95f), emissive: true),
            EnsureMaterial("M_Greybox_Hazard", new Color(0.85f, 0.15f, 0.15f), emissive: true));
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
