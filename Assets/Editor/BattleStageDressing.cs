using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// greybox 위에 <b>MedCastle 에셋을 입히는</b> 단계. 형태는
/// <see cref="BattleStageLayouts"/> 가 이미 정했고 <see cref="BattleStageGreyboxSetup"/> 이
/// 박스로 세워 두었으므로, 여기서 하는 일은 두 가지뿐이다 — <b>겉모습</b>과 <b>분위기</b>.
///
/// <para><b>충돌·NavMesh 는 greybox 가 계속 담당한다.</b> MedCastle 프리팹은 하나가
/// <c>MeshCollider</c> 를 4~5개 갖는다(LOD0~3 각각 + 루트). 그대로 심으면 같은 벽이
/// 다섯 겹으로 물리에 잡히고 NavMesh 도 그걸 굽는다. 그래서 <b>배치할 때 콜라이더를 전부
/// 끄고</b>, 막는 일은 이미 검증을 통과한 greybox 박스에 맡긴다. 이 분리 덕분에
/// 레벨 디자인 검증 결과(구역 이격·경사 각도·NavMesh 도달성)가 드레싱과 무관하게 유지된다.</para>
///
/// <para><b>분위기는 원본 <c>MedievalCastle.unity</c> 에서 값을 그대로 읽어 왔다.</b>
/// 다만 스카이박스만은 옮기지 못한다 — <c>T_Sky.HDR</c> 이 134MB 로 사이트 예산
/// (PAGES_SIZE_BUDGET.md §4 목표선 55MB)을 혼자 넘긴다. 대신 ambient 를 Trilight 로 두고
/// 원본이 적어 둔 sky/equator/ground 색을 직접 넣는다. <b>쿼터뷰 카메라는 하늘을 화면에
/// 담지 않으므로</b>(offset (9,12,−9) = 43° 내려봄, FOV 45° → 화면 위 끝도 20° 아래)
/// 스카이박스가 하던 일은 ambient 광원뿐이고, 그 몫은 색값으로 대체된다.</para>
///
/// <para><b>자동으로 실행되지 않는다.</b> 메뉴를 사람이 누를 때만 돈다
/// (ASSET_PIPELINE.md 규칙 18 ②).</para>
///
/// <para><b>멱등하다.</b> 이름으로 찾아 없을 때만 만들고 있으면 transform 만 다시 대입한다
/// (규칙 18 ①). 흩뿌리는 것들도 고정 시드의 결정적 함수라 재실행이 diff 를 만들지 않는다.</para>
/// </summary>
public static class BattleStageDressing
{
    // ---- 경로 --------------------------------------------------------------

    const string ScenePath = "Assets/Scenes/BattleSceneNanSu.unity";
    const string SceneDataFolder = "Assets/Scenes/BattleSceneNanSu";
    const string PrefabFolder = "Assets/Environment/MedCastle/Prefabs";

    /// <summary>
    /// 전투 씬 <b>전용</b> post-processing 프로필.
    ///
    /// <para><c>Assets/Settings/SampleSceneProfile.asset</c> 를 고치지 않는 이유는
    /// <b>세 씬이 그것을 공유하기 때문</b>이다(<c>BattleSceneNanSu</c> ·
    /// <c>EnemyTestSceneTesh</c> · <c>SampleSceneChanpago</c>). 규칙 5 가 파일을 1인 1소유로
    /// 묶었는데 공유 프로필의 Bloom 을 2.78 로 올리면 <b>남의 씬 화면이 같이 바뀐다.</b></para>
    /// </summary>
    const string VolumeProfilePath = SceneDataFolder + "/BattleSceneProfile.asset";

    const string StageAreasName = "Stage Areas";
    const string CameraName = "Main Camera";
    const string LightName = "Directional Light";
    const string VolumeName = "Global Volume";

    /// <summary><see cref="BattleStageGreyboxSetup"/> 와 같은 이름이어야 한다.</summary>
    const string PlayerName = "Basic Character";

    /// <summary>플레이어에 붙는 광원의 이름. 이름으로 찾아 재사용하므로 멱등하다(규칙 18 ①).</summary>
    const string HeroLightName = "Hero Light";

    /// <summary>드레싱이 소유하는 컨테이너. 이 밖은 건드리지 않는다.</summary>
    const string DressingName = "Dressing";

    /// <summary>구역 사이 간격. <see cref="BattleStageGreyboxSetup"/> 와 같은 값이어야 한다.</summary>
    const float StageSpacing = 500f;

    // ---- 분위기 상수 (원본 MedievalCastle.unity 에서 읽음) --------------------

    /// <summary>
    /// 원본 <c>m_FogColor</c> 계열의 어두운 청록 — 성채의 돌 색과 보색이라 거리감이 난다.
    ///
    /// <para><b>원본값(0.107, 0.138, 0.142)에서 밝기만 1.6배 올렸다(색상은 그대로).</b> 안개는
    /// 어두울수록 화면을 어둡게 만드는 것이 아니라 <b>원경의 물체를 배경에 묻는다</b> — 원본값은
    /// 명도가 어두운 성벽·탑과 거의 같아서 실루엣이 배경과 한 덩어리가 됐다. 안개를 물체보다
    /// 밝게 두면 어두운 물체가 <b>밝은 안개 앞에 실루엣으로 떠올라</b> 오히려 잘 읽힌다.
    /// 실루엣 대비로 가시성을 사는 것이라 <b>전역 밝기를 올리지 않는다.</b></para>
    ///
    /// <para><b>가까운 화면은 이 값에 거의 반응하지 않는다</b>(실측 — 전투 구도에서 원본값과
    /// 1.6배가 구분되지 않았다). 효과는 원경 구도에서만 났으므로, 이 값을 더 올려 근경까지
    /// 뿌옇게 만들 이유가 없다. 처음에 근경이 뿌옇게 보였던 것은 안개가 아니라
    /// <c>LiftGammaGain</c> 의 lift 를 0.022 로 잡았던 탓이다(<see cref="EnsureVolumeProfile"/>
    /// 의 lift 주석) — 안개를 원본값으로 되돌려도 뿌연 것이 그대로여서 원인이 갈렸다.</para>
    ///
    /// <para>카메라 배경색도 이 값을 쓴다(아래 <see cref="ApplyAtmosphere"/> 참조) — 맵 밖이
    /// 같이 밝아지는 것은 의도한 것이다. 지평선에서 배경과 원경이 계속 같은 색이어야 띠가
    /// 안 생긴다.</para>
    /// </summary>
    static readonly Color FogColor = new(0.172f, 0.221f, 0.226f, 1f);

    /// <summary>
    /// fog 가 시작·끝나는 거리.
    ///
    /// <para><b>원본의 0~300 을 그대로 쓰지 않는다.</b> 원본은 훨씬 큰 씬이라 300m 가
    /// 의미가 있지만, 우리 맵은 가장 큰 스테이지 3 이 88×90m 라 대각선이 126m 다. 그렇다고
    /// 짧게 잡으면 반대 사고가 난다 — 처음에 20~150 으로 뒀더니 <b>배경 실루엣이 통째로
    /// 안개에 먹혀</b> 32m 짜리 탑을 세운 의미가 사라졌다(실측).</para>
    ///
    /// <para>그래서 시작을 카메라 거리(17.5m) 밖으로 밀어 <b>플레이어와 적은 안개가 전혀
    /// 닿지 않게</b> 하고, 끝은 카메라 far clip(200m)보다 <b>멀리</b> 둔다. 이렇게 하면 화면에
    /// 들어오는 가장 먼 것(약 100m)이 37% 정도만 잠겨 <b>거리감은 생기되 형태는 남는다.</b></para>
    ///
    /// <para>시작을 30 에서 20 으로 당긴 것은 음산함을 위해서다 — 카메라 거리(17.5m)보다는
    /// 여전히 멀어 <b>플레이어·적은 그대로 안개 밖</b>이지만, 중경부터 옅게 잠기기 시작해
    /// 화면 안쪽과 바깥의 거리감이 커진다.</para>
    /// </summary>
    const float FogStart = 20f;

    const float FogEnd = 220f;

    /// <summary>
    /// ambient 삼색. 출발점은 원본이 씬 파일에 적어 둔 값이지만(원본은 Skybox 모드라 실제로
    /// 쓰이지는 않았다) <b>거기서 파랑 쪽으로 밀었다.</b>
    ///
    /// <para>다크 판타지 화면은 <b>밝기만 낮춰서는 나오지 않는다 — 음영의 색이 결정한다.</b>
    /// 원본 값(0.212, 0.227, 0.259)을 그대로 쓰면 지면 텍스처인 붉은 갈색 cobblestone 이
    /// ambient 를 이겨 <b>그늘까지 따뜻한 갈색</b>이 되고, 그러면 등불의 주황과 색이 겹쳐
    /// 대비가 서지 않는다 — 어두워지기만 하고 음산해지지는 않았다(실측). 파랑을 섞으면
    /// "찬 그늘 · 따뜻한 불빛"의 두 색이 갈라져 화면에 깊이가 생긴다.</para>
    /// </summary>
    static readonly Color AmbientSky = new(0.150f, 0.185f, 0.265f, 1f);
    static readonly Color AmbientEquator = new(0.088f, 0.105f, 0.140f, 1f);
    static readonly Color AmbientGround = new(0.040f, 0.042f, 0.050f, 1f);

    /// <summary>
    /// ambient 배율. <b>2.6 에서 내렸다.</b>
    ///
    /// <para>2.6 은 원본의 1.15 로는 화면이 게임으로 못 쓸 만큼 어두워서 <b>전역 밝기로
    /// 메운</b> 값이었다. 대가가 컸다 — ambient 가 그만큼 세면 <b>그림자가 아예 생기지 않아</b>
    /// 화면이 한낮처럼 평평했다. 원본이 1.15 로 버틴 힘은 두 가지였고 우리에겐 둘 다 없다 —
    /// ① ambient 가 Skybox 모드라 실제 광원이 134MB HDR 이었고(반입 불가),
    /// ② 강도 15~51 짜리 point light 가 횃불·불그릇으로 <b>247개</b> 깔려 국소 조명을
    /// 담당했다(<c>SM_CastleTorch1</c> 163 + <c>SM_bowlwfire</c> 84).</para>
    ///
    /// <para>그래서 이제 <b>전역을 내리고 국소를 올린다</b> — 씬의 등불 19개 세기를 두 배로
    /// 키워(<see cref="LanternIntensity"/>) 그 몫을 넘겼다. 1.5 는 "등불에서 먼 적도 실루엣으로
    /// 읽히는" 하한이다. 더 내리면 <b>구석의 적이 안 보인다</b>(실측 — 1.15 에서 화면 중앙
    /// 아래 적이 어둠에 묻혔다).</para>
    /// </summary>
    const float AmbientIntensity = 1.5f;

    /// <summary>
    /// 태양. <b>원본의 황금빛(0.76, 0.62, 0.46)에서 창백한 청색으로 바꿨다.</b>
    ///
    /// <para>원본은 낮의 성채라 황금빛이 맞았지만 우리가 노리는 화면은 <b>해가 없는 시간</b>이다.
    /// 전역광이 따뜻하면 등불도 따뜻해 <b>둘이 구분되지 않는다.</b> 전역을 달빛으로 식히면
    /// 불빛이 화면에서 <b>유일한 온기</b>가 되어 등불 하나하나가 산다.</para>
    /// </summary>
    static readonly Color SunColor = new(0.62f, 0.66f, 0.80f, 1f);

    /// <summary>
    /// 원본은 1.0. <see cref="AmbientIntensity"/> 와 같은 이유로 조금 올리되 <b>예전 2.0 에서는
    /// 내렸다</b> — 그 값은 전역을 밝히려던 것이고, 지금은 밝기를 등불이 담당한다.
    /// </summary>
    const float SunIntensity = 1.35f;

    /// <summary>원본 <c>m_Strength</c>. 그림자를 절반만 넣어 어두운 곳도 형태가 읽힌다.</summary>
    const float SunShadowStrength = 0.502f;

    /// <summary>원본 <c>m_LocalEulerAnglesHint</c>. 기존 (50, 330, 0) 과 거의 같다.</summary>
    static readonly Vector3 SunEuler = new(51.354f, 343.545f, 8.943f);

    // ---- 메뉴 진입점 --------------------------------------------------------

    [MenuItem("Tools/NAN2026/Battle Stage/Apply MedCastle Dressing")]
    public static void ApplyFromMenu() => Run(Apply, true);

    [MenuItem("Tools/NAN2026/Battle Stage/Apply MedCastle Dressing (Force overwrite)")]
    public static void ApplyForceFromMenu() => Run(ApplyForce, true);

    [MenuItem("Tools/NAN2026/Battle Stage/Apply Atmosphere Only")]
    public static void ApplyAtmosphereFromMenu() => Run(ApplyAtmosphereOnly, true);

    public static void ApplyFromBatchMode() => RunBatch(Apply);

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
                EditorUtility.DisplayDialog("MedCastle dressing failed", exception.Message, "OK");

            return false;
        }
    }

    static void ApplyAtmosphereOnly()
    {
        Scene scene = OpenBattleScene();
        ApplyAtmosphere(scene);
        SaveScene(scene);
        Debug.Log("NAN2026_BATTLE_STAGE_ATMOSPHERE: PASS - 분위기만 적용했습니다.");
    }

    /// <summary>
    /// <b><see cref="BattleStageGreyboxSetup"/> 가 greybox 를 다시 만든 직후에도 부른다.</b>
    /// greybox 생성은 자기가 만든 박스의 렌더러를 전부 켜므로 <b>드레싱이 꺼 둔 것까지 되살린다</b> —
    /// 그래서 둘은 사실상 한 파이프라인이고, 사람이 순서를 기억해야만 성립하는 구조를 없앤다.
    /// 자세한 사정은 <see cref="ApplyGreyboxVisibility"/> 주석.
    /// </summary>
    public static void Apply()
    {
        Scene scene = OpenBattleScene();
        BattleStageSceneDiff.GuardBeforeOverwrite(scene, "Apply MedCastle Dressing");
        ApplyToScene(scene);
    }

    /// <summary>
    /// <see cref="BattleStageGreyboxSetup"/> 이 greybox 를 다시 만든 직후 이어 부르는 진입점.
    /// <b>손편집 가드를 건너뛴다</b> — Generate 상단에서 이미 가드했고, 그 뒤 지형을 데이터대로
    /// 다시 썼으므로 여기서 또 검사하면 (아직 안 입힌) 프롭이 낡았다고 오탐한다.
    /// </summary>
    public static void ApplyFromGenerate()
    {
        ApplyToScene(OpenBattleScene());
    }

    /// <summary>
    /// 손편집 가드를 건너뛰고 강제로 드레싱을 다시 입힌다. 백포트를 마쳤거나 씬의 손편집을
    /// <b>버릴</b> 작정일 때 쓴다. 자세한 사정은 <see cref="BattleStageSceneDiff.GuardBeforeOverwrite"/>.
    /// </summary>
    static void ApplyForce()
    {
        ApplyToScene(OpenBattleScene());
    }

    static void ApplyToScene(Scene scene)
    {
        ApplyAtmosphere(scene);

        GameObject stageAreas = FindRoot(scene, StageAreasName);
        if (stageAreas == null)
        {
            throw new InvalidOperationException(
                $"'{StageAreasName}' 루트가 없습니다. 먼저 Generate Greybox 를 실행하세요.");
        }

        int propCount = 0;

        foreach (BattleStageLayouts.Layout layout in BattleStageLayouts.All)
        {
            Transform stageRoot = stageAreas.transform.Find($"Stage_{layout.Index:00}");
            if (stageRoot == null)
            {
                throw new InvalidOperationException(
                    $"Stage_{layout.Index:00} 루트가 없습니다. 먼저 Generate Greybox 를 실행하세요.");
            }

            propCount += BuildDressing(stageRoot, layout);
            ApplyInteriorLightLayer(stageRoot, layout);
            EnsureLightProbes(stageRoot, layout);
            ConfigureGroundLightmapScale(stageRoot, layout);
        }

        AssetDatabase.SaveAssets();
        SaveScene(scene);

        // 방금 만든 상태를 baseline 으로 굳힌다 — 다음 생성이 손편집과 이 상태를 구분하는 기준.
        BattleStageSceneDiff.CaptureBaseline(scene);

        Debug.Log(
            "NAN2026_BATTLE_STAGE_DRESSING: PASS - " +
            $"{BattleStageLayouts.StageCount}개 구역에 프롭 {propCount}개를 배치했습니다.");
    }

    // ---- ①-b 실내 조명 — 스테이지 3 만 태양이 들지 않는다 ----------------------

    /// <summary>
    /// 스테이지 3 <b>배경</b>이 쓰는 rendering layer 비트. 태양(<see cref="LightName"/>)의
    /// 마스크에서 이 비트를 빼면 그 구역에는 햇빛이 닿지 않는다.
    ///
    /// <para><b>ambient 는 씬 하나에 하나뿐이라 이 방법밖에 없다.</b> fog·ambient·태양은
    /// <c>RenderSettings</c> 의 전역 값이고 세 구역이 한 씬에 있으므로, "스테이지 3 만
    /// 어둡게"를 그쪽에서 만들 수가 없다. URP 의 rendering layer 는 <b>광원별로</b>
    /// 대상을 가르므로 전역 값을 건드리지 않고 한 구역만 뺄 수 있다
    /// (<c>PC_RPAsset</c> 의 <c>m_SupportsLightLayers</c> 가 켜져 있다 — 실측).</para>
    /// </summary>
    const uint InteriorRenderingLayer = 1u << 1;

    /// <summary>실외 두 구역이 쓰는 기본 비트. Unity 의 기본값이라 되돌리는 값이기도 하다.</summary>
    const uint DefaultRenderingLayer = 1u;

    /// <summary>
    /// 등불·hero light 가 쓰는 마스크 — <b>전부</b>. 태양만이 layer 를 가르고
    /// (<see cref="InteriorRenderingLayer"/>) 나머지 광원은 어느 구역이든 비춘다.
    /// </summary>
    const int AllRenderingLayers = -1;

    /// <summary>
    /// 광원의 rendering layer 를 설정한다.
    ///
    /// <para><b><c>Light.renderingLayerMask</c> 만 쓰면 URP 에서 아무 일도 일어나지 않는다.</b>
    /// URP 는 자기 쪽 컴포넌트(<see cref="UniversalAdditionalLightData"/>)의
    /// <c>m_RenderingLayers</c> 를 읽고, 그 값은 built-in 필드와 <b>따로 논다</b> —
    /// 프리팹이 준 기본값 1 이 그대로 남아 있었다(실측).</para>
    ///
    /// <para>이걸 모르고 built-in 쪽만 고쳤을 때 <b>우연히 절반만 맞는 상태</b>가 나왔다:
    /// 모든 광원의 URP 마스크가 1(=layer 0)이라 실내 배경(layer 1)은 태양도 등불도 못
    /// 비췄고, 그래서 "태양을 뺐다"는 의도한 결과가 <b>등불까지 함께 꺼진 채로</b>
    /// 나타났다. 화면은 캄캄했지만 원인은 내가 쓴 코드가 아니었다.</para>
    ///
    /// <para>둘 다 대입한다 — URP 가 읽는 것은 아래쪽이지만, built-in 필드가 어긋난 채
    /// 남아 있으면 인스펙터에서 보이는 값과 실제 동작이 갈린다.</para>
    /// </summary>
    static void SetLightRenderingLayers(Light light, int layers)
    {
        if (light.renderingLayerMask != layers)
        {
            light.renderingLayerMask = layers;
            EditorUtility.SetDirty(light);
        }

        UniversalAdditionalLightData data =
            light.GetComponent<UniversalAdditionalLightData>();
        if (data == null)
            return;

        bool changed = false;

        if ((int)data.renderingLayers != layers)
        {
            data.renderingLayers = layers;
            changed = true;
        }

        // 그림자 layer 는 <c>customShadowLayers</c> 가 꺼져 있으면 쓰이지 않지만, 값을
        // 맞춰 두지 않으면 나중에 그 스위치를 켜는 순간 조명과 그림자가 갈린다.
        if ((int)data.shadowRenderingLayers != layers)
        {
            data.shadowRenderingLayers = layers;
            changed = true;
        }

        if (changed)
            EditorUtility.SetDirty(data);
    }

    /// <summary>
    /// 이 구역의 <b>배경</b> 렌더러를 실내 layer 로 옮긴다(스테이지 3 만).
    ///
    /// <para><b>적은 옮기지 않는다 — 그리고 그것이 이 함수의 요점이다.</b> 배경만 태양에서
    /// 빼면 방은 어둠에 잠기지만 적과 플레이어는 계속 햇빛을 받아 <b>어두운 배경 앞에
    /// 밝은 실루엣</b>으로 뜬다. 참고 화면(Path of Exile 2 의 실내)도 정확히 그 상태이고,
    /// 게임 쪽 요구와도 맞는다 — 음산함을 위해 적이 안 보이면 그건 그냥 버그다.</para>
    ///
    /// <para>실외 두 구역에는 기본값을 <b>다시 대입한다.</b> 값을 안 건드리면 될 것 같지만,
    /// 스테이지를 실내에서 실외로 되돌렸을 때 이전 실행이 남긴 비트가 그대로 살아 있어
    /// <b>이유를 알 수 없이 어두운 구역</b>이 된다(멱등성 — 규칙 18 ①).</para>
    /// </summary>
    static void ApplyInteriorLightLayer(
        Transform stageRoot, BattleStageLayouts.Layout layout)
    {
        uint mask = layout.Indoor
            ? InteriorRenderingLayer
            : DefaultRenderingLayer;

        foreach (Transform container in stageRoot)
        {
            // 적은 배경이 아니다. 어둠에 묻히면 안 되는 유일한 것이므로 태양 아래 남긴다.
            if (container.name == PlacedEnemiesName)
                continue;

            foreach (Renderer renderer in container.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.renderingLayerMask == mask)
                    continue;

                renderer.renderingLayerMask = mask;
                EditorUtility.SetDirty(renderer);
            }
        }
    }

    /// <summary><see cref="BattleStageGreyboxSetup"/> 가 적을 담는 컨테이너 이름.</summary>
    const string PlacedEnemiesName = "PlacedEnemies";

    // ---- ① 분위기 -----------------------------------------------------------

    /// <summary>
    /// 원본 씬의 렌더 설정을 이 씬에 옮긴다. <b>여기는 "없을 때만"이 아니라 항상 대입한다</b> —
    /// 분위기는 이 스크립트가 소유하는 값이고, 손으로 고친 것이 남아 있으면 원본과 어긋나기
    /// 때문이다. 같은 값을 다시 대입하는 것은 직렬화가 같으므로 멱등하다(규칙 18 ①).
    /// </summary>
    static void ApplyAtmosphere(Scene scene)
    {
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = FogColor;
        RenderSettings.fogStartDistance = FogStart;
        RenderSettings.fogEndDistance = FogEnd;

        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = AmbientSky * AmbientIntensity;
        RenderSettings.ambientEquatorColor = AmbientEquator * AmbientIntensity;
        RenderSettings.ambientGroundColor = AmbientGround * AmbientIntensity;

        // <b>환경 반사를 끈다.</b> ambient 를 Trilight 로 바꿀 때 <b>반사 소스는 손대지 않아</b>
        // 기본값 <c>Skybox</c>(Default-Skybox, 밝은 회색)가 그대로 남아 있었다. 그 결과 광원이
        // <b>하나도 닿지 않는 표면까지</b> 회색으로 들어올려졌다 — 실측 2026-08-04: 스테이지 3
        // 에서 태양을 layer 로 빼고 ambient 를 0 으로 만들고 등불 44개를 전부 끈 뒤 안개만
        // 걷어 보니 바닥이 <b>밝은 회색</b>이었다. "빛이 반사되는 것처럼 보인다"는 인상의 정체다.
        //
        // 실외 두 구역도 잃는 것이 없다 — 스카이박스를 광원으로 쓰지 않기로 한 씬이고
        // (<see cref="AmbientSky"/> 주석), 스테이지 1 을 A/B 로 찍어 봐도 차이가 눈에 띄지
        // 않았다. 대신 어두운 판타지 화면이 의도한 만큼 어두워진다.
        RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
        RenderSettings.customReflectionTexture = null;
        RenderSettings.reflectionIntensity = 0f;

        GameObject lightObject = FindRoot(scene, LightName);
        if (lightObject != null)
        {
            Light light = lightObject.GetComponent<Light>();
            if (light != null)
            {
                light.color = SunColor;
                light.intensity = SunIntensity;
                light.shadows = LightShadows.Soft;
                light.shadowStrength = SunShadowStrength;
                lightObject.transform.rotation = Quaternion.Euler(SunEuler);

                // <b>실내(스테이지 3)를 뺀 전부를 비춘다.</b> 이 한 줄이 "성 안에 들어왔다"의
                // 절반을 만든다 — 나머지 절반은 벽이 하고, 그 둘이 같이 있어야 실내가 된다.
                // 자세한 사정은 <see cref="InteriorRenderingLayer"/>.
                SetLightRenderingLayers(light, unchecked((int)~InteriorRenderingLayer));

                EditorUtility.SetDirty(light);
            }
        }

        // 카메라 배경을 fog 색과 같은 단색으로 둔다.
        //
        // <b>스카이박스를 못 옮긴 것의 뒤처리다.</b> 기본 Procedural 스카이박스를 그대로 두면
        // 맵 밖이 회색으로 보여, 안개에 잠긴 배경 실루엣과 <b>색이 어긋난 띠</b>가 지평선에
        // 생긴다(실측). 배경을 fog 색으로 칠하면 가장 먼 것이 배경으로 자연스럽게 녹는다.
        //
        // ambient 는 이미 Trilight 라 스카이박스를 광원으로 쓰지 않으므로, 이 변경이 조명에
        // 주는 영향은 없다.
        GameObject cameraObject = FindRoot(scene, CameraName);
        if (cameraObject != null)
        {
            Camera camera = cameraObject.GetComponent<Camera>();
            if (camera != null)
            {
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = FogColor;
                EditorUtility.SetDirty(camera);
            }
        }

        EnsureHeroLight(scene);

        VolumeProfile profile = EnsureVolumeProfile();

        GameObject volumeObject = FindRoot(scene, VolumeName);
        Volume globalVolume = null;
        if (volumeObject != null)
        {
            globalVolume = volumeObject.GetComponent<Volume>();
            if (globalVolume != null && globalVolume.sharedProfile != profile)
            {
                globalVolume.sharedProfile = profile;
                EditorUtility.SetDirty(globalVolume);
            }
        }

        // <b>Volume 이 정해진 뒤에 배선한다</b> — 실내 전환이 안개·배경뿐 아니라 그레이딩의
        // lift 까지 건드리므로 그 참조가 필요하다.
        EnsureAtmosphereController(scene, globalVolume, profile);
    }

    /// <summary>실내 구역에서 쓸 안개·배경색. <b>완전한 검정</b>이라야 벽 밖이 어둠이 된다.</summary>
    static readonly Color IndoorFogColor = Color.black;

    /// <summary>
    /// 실내 구역의 <c>LiftGammaGain.lift</c> — <b>중립</b>. 실외 값
    /// (<see cref="EnsureVolumeProfile"/> 이 넣는 <c>(1, 1, 1.03, 0.01)</c>)은 셰이더에서
    /// <b>더해지므로</b> 검정 픽셀까지 linear 0.038 의 푸른빛으로 들어올린다. 실외에서는
    /// 그늘의 형태를 살리는 값이지만 실내에서는 <b>벽 밖의 어둠을 지운다</b> — 실제 빌드에서
    /// "벽 밖이 이질적인 배경색"으로 보인 원인이 이것이었다(2026-08-04).
    /// </summary>
    static readonly Vector4 IndoorLift = new(1f, 1f, 1f, 0f);

    /// <summary>
    /// <see cref="BattleStageAtmosphere"/> 를 씬에 두고 값을 채운다 — <b>실내 구역만 안개·배경을
    /// 검정으로</b> 바꾸는 런타임 스위치다.
    ///
    /// <para><b>왜 여기서 못 끝내는가.</b> <c>RenderSettings</c> 와 카메라 배경은 씬에 하나뿐인데
    /// 세 구역이 한 씬에 있다. 그래서 이 함수가 대입하는 것은 <b>실외 값</b>이고(위
    /// <see cref="ApplyAtmosphere"/> 가 이미 그렇게 한다), 구역이 3번으로 넘어가는 순간의 전환은
    /// 런타임 컴포넌트가 맡는다. 여기서는 그 컴포넌트에 <b>어느 구역이 실내이고 두 색이
    /// 무엇인지</b>만 알려 준다.</para>
    ///
    /// <para><b>구독 대상은 <see cref="BattleStageAreas"/> 다</b>(흐름이 아니라) — 안개·배경은
    /// "지금 어느 구역이 보이는가"로 정해지기 때문이고, 그 둘이 갈라진 실제 화면이 있었다.
    /// 사정은 <see cref="BattleStageAreas.StageActivated"/> 주석에 적어 두었다.</para>
    /// </summary>
    static void EnsureAtmosphereController(
        Scene scene, Volume globalVolume, VolumeProfile profile)
    {
        GameObject stageAreas = FindRoot(scene, StageAreasName);
        if (stageAreas == null)
            return;

        BattleStageAtmosphere atmosphere =
            stageAreas.GetComponent<BattleStageAtmosphere>();
        if (atmosphere == null)
            atmosphere = stageAreas.AddComponent<BattleStageAtmosphere>();

        // 실내 구역 번호는 데이터에서 찾는다 — 3 을 여기 적으면 레이아웃을 고쳤을 때
        // 조용히 어긋난다.
        int indoorStage = 0;
        foreach (BattleStageLayouts.Layout layout in BattleStageLayouts.All)
        {
            if (layout.Indoor)
                indoorStage = layout.Index;
        }

        GameObject cameraObject = FindRoot(scene, CameraName);

        // 실외 lift 는 <b>프로파일에서 읽는다</b> — 값을 여기 또 적으면 프로파일을 손봤을 때
        // 조용히 어긋난다. 실내는 중립이다(그 이유는 BattleStageAtmosphere 요약 참조).
        Vector4 outdoorLift = IndoorLift;
        if (profile != null && profile.TryGet(out LiftGammaGain liftGammaGain))
            outdoorLift = liftGammaGain.lift.value;

        atmosphere.EditorAssign(
            stageAreas.GetComponent<BattleStageAreas>(),
            cameraObject != null ? cameraObject.GetComponent<Camera>() : null,
            globalVolume,
            indoorStage,
            FogColor,
            IndoorFogColor,
            outdoorLift,
            IndoorLift);
        EditorUtility.SetDirty(atmosphere);
    }

    /// <summary>
    /// 플레이어에 <b>따라다니는 약한 광원</b>을 붙인다 — 쿼터뷰 ARPG 의 hero light.
    ///
    /// <para><b>왜 등불을 더 놓지 않고 이것을 쓰나.</b> 문제는 "빛이 부족하다"가 아니라
    /// <b>"플레이어가 서 있는 곳이 어두울 수 있다"</b> 이다. 등불을 촘촘히 깔아 그것을 막으면
    /// 웅덩이가 균질해져 <see cref="LanternIntensity"/> 주석이 세운 "어두운 바닥에 불빛 웅덩이"
    /// 라는 대비가 무너진다. 반대로 광원 하나를 플레이어에 묶으면 <b>어둠은 그대로 두고
    /// 최소 시야만 보장</b>된다 — 맵의 몇 %가 밝은지와 무관하게 항상 성립하므로, 앞으로 지형이
    /// 늘어도 가시성 검증을 다시 하지 않아도 된다.</para>
    ///
    /// <para><b>출처를 설명할 필요가 없다.</b> 등불·횃불은 "왜 여기가 밝은가"를 화면에서
    /// 보여야 하지만(그래서 <see cref="EnsureFlames"/> 가 불꽃을 키운다), 플레이어 주변
    /// 광량은 ARPG 의 관습이라 광원으로 읽히지 않는다.</para>
    ///
    /// <para><b>웅덩이의 넓이는 세기가 아니라 높이가 정한다.</b> 지면 조도는
    /// <c>I·h/(h²+r²)^1.5</c> 라 <b>특징 폭이 h 에 비례</b>한다 — 처음에 h=2.2m·I=3.2 으로
    /// 잡았더니 반경 4m 에서 이미 조도가 0.074 로 ambient(0.060)에 닿아 <b>웅덩이가 4m 안에서
    /// 끝났고</b>, 가장 밝은 중심은 캐릭터 몸에 가려 쿼터뷰에서 보이지도 않았다. 그래서 화면에
    /// 남는 것은 "캐릭터만 밝다"였고 <b>주변이 밝다고 인지되지 않았다</b>(실측 — 광원에서
    /// 35.7m 떨어진 지점에서 켜고 끈 A/B). 벽 근처에서만 광원이 티가 났던 것은 수직면이
    /// 가까이서 정면으로 받기 때문이다.</para>
    ///
    /// <para>그래서 <b>높이를 2.5배 올리고 세기를 그에 맞춰 키웠다.</b> h·I 를 같이 올리지
    /// 않으면(<c>1/h²</c>) 중심만 어두워지고 웅덩이는 여전히 안 보인다 — 실제로 h=5·I=6.5 로
    /// 높이만 올렸을 때가 그랬다.</para>
    ///
    /// <para><b>색은 차갑게.</b> 등불의 주황(<see cref="LanternColor"/>)을 쓰면 플레이어가
    /// 걸어다니는 횃불이 되어 화면에서 등불과 구분되지 않는다. <see cref="SunColor"/> 쪽
    /// 창백한 청색으로 두면 "달빛이 이 사람만 비춘다"로 읽혀 온기는 여전히 등불의 것으로
    /// 남는다.</para>
    ///
    /// <para><b>그림자는 끈다</b> — point light 그림자는 큐브맵이라 하나가 shadow map 6장을
    /// 쓴다(<see cref="ConfigureLights"/> 주석). 플레이어에 붙어 매 프레임 움직이므로 비용이
    /// 가장 나쁜 자리이고, 태양이 이미 캐릭터 그림자를 만든다.</para>
    ///
    /// <para><b>Generate 가 지우지 않는다.</b> <c>PruneChildren</c> 은 <c>Stage Areas</c> 안의
    /// 컨테이너만 훑고 <see cref="PlayerName"/> 의 자식은 건드리지 않는다(확인). 이름으로 찾아
    /// 없을 때만 만들므로 재실행이 diff 를 만들지 않는다(규칙 18 ①).</para>
    /// </summary>
    static void EnsureHeroLight(Scene scene)
    {
        GameObject player = FindRoot(scene, PlayerName);
        if (player == null)
        {
            // 플레이어가 아직 없는 것은 실패가 아니다 — Generate 전에 분위기만 돌릴 수 있다.
            Debug.LogWarning(
                $"[BattleStage] '{PlayerName}' 를 찾지 못해 hero light 를 붙이지 못했습니다. " +
                "Generate Greybox 또는 Sync Player 를 먼저 실행하세요.");
            return;
        }

        Transform existing = player.transform.Find(HeroLightName);
        GameObject lightObject = existing != null ? existing.gameObject : null;
        if (lightObject == null)
        {
            lightObject = new GameObject(HeroLightName);
            lightObject.transform.SetParent(player.transform, false);
        }

        lightObject.SetActive(true);
        lightObject.transform.localPosition = HeroLightOffset;
        lightObject.transform.localRotation = Quaternion.identity;
        lightObject.transform.localScale = Vector3.one;

        Light light = lightObject.GetComponent<Light>();
        if (light == null)
            light = lightObject.AddComponent<Light>();

        light.type = LightType.Point;
        light.color = HeroLightColor;
        light.intensity = HeroLightIntensity;
        light.range = HeroLightRange;
        light.shadows = LightShadows.None;

        // 등불과 같은 이유로 모든 layer 를 비춘다 — 실내에서 플레이어 발밑이 어두우면
        // 이 광원이 존재하는 이유("플레이어가 선 곳의 최소 시야")가 그대로 사라진다.
        SetLightRenderingLayers(light, AllRenderingLayers);

        EditorUtility.SetDirty(light);
    }

    /// <summary>
    /// hero light 세기. <b><see cref="LanternIntensity"/>(14)와 거의 같게 두는 것이 상한이다.</b>
    /// 여기서 더 올리면 플레이어가 화면에서 가장 밝은 것이 되어 <b>불빛 웅덩이가 시선을 끄는
    /// 구조</b>가 뒤집힌다. 같은 세기라도 hero 쪽이 <see cref="HeroLightOffset"/> 만큼 높아
    /// 퍼지므로 국소 최대 밝기는 등불이 계속 가져간다(실측 — 화로 옆 구도에서 화로가 여전히
    /// 가장 밝다).
    ///
    /// <para><b>그 실측은 <see cref="HeroLightOffset"/> 이 5.5m 이던 때 것이다.</b> 지금은
    /// 2.32m 라 hero 쪽 국소 최대가 더 높다 — 화로 옆에서 역전이 보이면 내릴 값은 이것이다.</para>
    /// </summary>
    const float HeroLightIntensity = 15f;

    /// <summary>
    /// 조도가 ambient 로 수렴하는 반경(약 10m)보다 넉넉히 크게 둔다. URP 의 range 는 감쇠를
    /// <b>잘라내는 창</b>이라, 조도가 아직 남은 자리에서 끊기면 <b>웅덩이 가장자리에 원형 경계가
    /// 보인다.</b> 밝기를 정하는 것은 range 가 아니라 세기와 높이다.
    /// </summary>
    const float HeroLightRange = 18f;

    /// <summary>
    /// <b>웅덩이의 넓이를 정하는 값이다</b>(위 <see cref="EnsureHeroLight"/> 요약 참조).
    /// 낮출수록 웅덩이가 좁아지고 진해진다. 2.32m 는 씬에서 눈으로 정해 백포트한 값이다
    /// (이전 5.5m 는 반경 4m 까지 지면이 읽히고 10m 에서 ambient 로 수렴하는 선이었다 —
    /// 지금은 그보다 <b>좁고 진한 웅덩이</b>를 택한 것이다).
    ///
    /// <para><b>이 값은 <see cref="HeroLightIntensity"/> 와 묶여 있다.</b> 낮추면 국소 최대
    /// 밝기가 올라가므로, 등불보다 플레이어가 밝아 보이면 손댈 곳은 여기가 아니라 세기다.</para>
    ///
    /// <para><b>수평 오프셋을 주지 않는다.</b> 이 오브젝트는 플레이어의 자식이라 수평으로
    /// 밀면 <b>플레이어가 회전할 때 웅덩이가 같이 돈다.</b> 순수 수직이면 회전과 무관하다.</para>
    ///
    /// <para><b>여기가 유일한 자리다.</b> 이 오브젝트는 <c>Basic Character</c> 의 자식이라
    /// <see cref="BattleStageSceneDiff"/> 의 감시 컨테이너 밖이다 — 씬에서 손으로 옮겨도
    /// diff 에 안 잡히고 가드도 안 막으며, 다음 <see cref="Apply"/> 가 이 값으로 되돌린다.</para>
    /// </summary>
    static readonly Vector3 HeroLightOffset = new(0f, 2.32f, 0f);

    /// <summary>창백한 청색. <see cref="SunColor"/> 와 같은 계열이다(위 요약 참조).</summary>
    static readonly Color HeroLightColor = new(0.68f, 0.76f, 0.95f, 1f);

    /// <summary>
    /// 전투 씬 전용 프로필을 만들거나 값을 다시 맞춘다. 값은 원본
    /// <c>MedievalCastle.unity</c> 가 쓰던 <c>SampleSceneProfile</c> 에서 읽어 왔다.
    /// </summary>
    static VolumeProfile EnsureVolumeProfile()
    {
        VolumeProfile profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath);
        if (profile == null)
        {
            EnsureFolder(SceneDataFolder);
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, VolumeProfilePath);
        }

        // <b>널 항목을 먼저 걷어낸다.</b> 서브에셋으로 붙이지 않고 저장된 예전 프로필에는
        // 갈 곳 없는 참조가 <c>{fileID: 0}</c> 로 남아 있다(이 파일에 4개 있었다). 그대로 두면
        // 아래 TryGet 이 널을 훑고, 고친 뒤에도 빈 슬롯이 계속 따라다닌다.
        int removed = profile.components.RemoveAll(component => component == null);
        if (removed > 0)
            EditorUtility.SetDirty(profile);

        // Bloom — 원본은 threshold 0.36 · intensity 2.78 이지만 <b>그대로 쓰면 화면이 탄다</b>(실측).
        //
        // 원본에서 그 값이 성립한 이유는 번질 대상이 <b>횃불 불꽃</b>이었기 때문이다. 우리 씬에서
        // 가장 밝은 것은 전리품·포탈·위험 지대의 <b>emissive greybox</b> 이고, 낮은 threshold 는
        // 그 큰 색면을 통째로 번지게 해 빨간 사각형 하나가 화면 절반을 태웠다. threshold 를
        // 올려 <b>정말 밝은 것만</b> 걸리게 하고 세기를 낮춘다 — 등불·포탈은 여전히 빛나되
        // 면이 아니라 점으로 번진다.
        Bloom bloom = EnsureOverride<Bloom>(profile);
        SetParam(bloom.threshold, 0.95f);
        SetParam(bloom.intensity, 1.4f);
        SetParam(bloom.scatter, 0.7f);
        SetParam(bloom.highQualityFiltering, true);

        Vignette vignette = EnsureOverride<Vignette>(profile);
        SetParam(vignette.smoothness, 0.171f);

        // Vignette — 화면 가장자리를 눌러 쿼터뷰의 시선을 가운데로 모은다. 0.26 에서 올려
        // 원본(0.384)과 거의 같게 두었다 — 눌린 네 귀퉁이가 화면을 "들여다보는" 느낌을 만들고
        // 이것이 다크 판타지 화면의 큰 몫이다. 구석의 적 가시성은 이 값보다 노출·ambient 가
        // 지배하므로, 그쪽을 플레이 가능선에 맞춘 지금은 여기서 눌러도 안전하다.
        SetParam(vignette.intensity, 0.38f);

        // ColorAdjustments — 다크 판타지 톤을 만드는 네 값이 여기 모여 있다.
        //
        // <b>노출이 최종 밝기를 지배한다.</b> ambient 와 태양을 1.5배씩 올리고도 화면이 그대로여서
        // 재 보니, 같은 실행에서 노출을 0.7 → 0.35 로 내려 <b>이득을 그대로 상쇄</b>하고 있었다
        // (2^−0.35 ≈ 0.78). ACES tonemapping 이 중간 밝기를 강하게 눌러 광원 세기만으로는
        // 잘 안 올라오므로, 밝기 조정은 이 값으로 한다. 1.15 에서 0.95 로 내렸다 — 이 한 값이
        // 화면 전체를 "한낮"에서 "해가 진 뒤"로 옮긴다.
        //
        // <b>contrast 와 saturation 이 나머지를 한다.</b> 노출만 내리면 화면이 어두워지되
        // <b>그냥 흐려지고</b>, 참고한 Path of Exile 2 화면의 특징인 "거의 검은 그림자 ↔ 밝은
        // 불빛"의 punchy 한 대비가 나지 않는다. contrast 를 올려 그 간격을 벌리고, saturation 을
        // 내려 지면의 붉은 갈색을 탈색해 grim 한 톤으로 만든다. colorFilter 도 원본보다 파랑을
        // 더 실어 창백한 전역광을 돕는다.
        //
        // <b>contrast 를 24 에서 내렸다.</b> 24 는 ACES 의 가파른 shadow toe 위에 얹혀 저조도
        // 구간을 통째로 눌렀고, 그 결과 어두운 영역의 값들이 <b>전부 검정 근처로 뭉쳐</b>
        // 명암 차이 = 실루엣이 소멸했다(실측 — 좌하단 암벽이 형태 없는 검은 면이 됐다).
        // "너무 어두워 안 보인다"의 원인은 빛의 양이 아니라 여기다. 대비는 아래 lift 가
        // <b>검정의 하한선</b>을 만들어 준 뒤에도 충분히 남는다.
        ColorAdjustments color = EnsureOverride<ColorAdjustments>(profile);
        SetParam(color.postExposure, 0.95f);
        SetParam(color.contrast, 21f);
        SetParam(color.saturation, -22f);
        SetParam(color.colorFilter, new Color(0.72f, 0.80f, 1f, 1f));

        // LiftGammaGain — <b>이 씬 가시성 문제의 핵심 도구다.</b>
        //
        // lift 는 셰이더에서 <c>color * gain + lift</c> 로 <b>더해지므로</b>, 곱셈인 ambient·
        // 광원 세기와 달리 <b>0에 가까운 값도 들어올린다.</b> 그래서 하이라이트(등불·불꽃)를
        // 건드리지 않고 <b>검정 근처만</b> 밀어올릴 수 있다 — 등불 웅덩이의 대비는 그대로 두고
        // 어둠 속 실루엣만 되살리는, 이 문제에 정확히 맞는 손잡이다. 전역 밝기를 올리는
        // (ambient·노출) 방법은 반대로 밝은 곳까지 같이 올려 화면을 평평하게 만든다.
        //
        // <b>파랑 쪽으로 기울인다.</b> 트랙볼 색은 셰이더로 갈 때 자기 휘도를 빼고 오프셋(w)을
        // 더하므로, (1,1,1) 이 중립이고 파랑을 조금 올리면 <b>들어올려진 어둠이 차갑게</b>
        // 된다. <see cref="SunColor"/> 를 창백한 청색으로 잡은 것과 같은 방향이라, 밝아지면서도
        // 등불의 주황과 색이 갈려 음산함은 유지된다.
        //
        // <b>오프셋(w)이 이 파일에서 가장 예민한 값이다 — 0.022 는 과했다.</b> lift 는 밝은 곳에도
        // 똑같이 더해지는데, 이 씬의 밝은 지면이 선형 0.15 언저리라 0.022 는 그 15% 를 얹는
        // 셈이었다. 그 결과 화면 전체가 <b>라벤더로 뜨고 지면의 온기가 빠져</b> "밝아지되
        // 흐려졌다"(실측). 안개를 원본값으로 되돌려도 그대로여서 원인이 여기로 좁혀졌다.
        // 0.010 은 어둠 속 실루엣이 읽히면서 지면의 갈색이 남는 선이다 — <b>올릴 때는 0.002씩</b>
        // 올려 보고 붉은 위험 지대의 채도가 빠지는지를 기준으로 삼는다(가장 먼저 무너진다).
        LiftGammaGain liftGammaGain = EnsureOverride<LiftGammaGain>(profile);
        SetParam(liftGammaGain.lift, new Vector4(1f, 1f, 1.03f, 0.010f));

        // Tonemapping — ACES. 원본과 같고 기존 프로필과도 같다.
        Tonemapping tonemapping = EnsureOverride<Tonemapping>(profile);
        SetParam(tonemapping.mode, TonemappingMode.ACES);

        EditorUtility.SetDirty(profile);

        // 서브에셋 추가는 저장해야 파일에 들어간다 — 여기서 끝내지 않으면 "고쳤는데 다음 실행에
        // 또 널"이 된다.
        AssetDatabase.SaveAssets();
        return profile;
    }

    /// <summary>
    /// override 를 가져오거나 만든다. <b>만든 것을 반드시 프로필 파일의 서브에셋으로 붙인다</b>
    /// (<see cref="AssetDatabase.AddObjectToAsset(UnityEngine.Object, UnityEngine.Object)"/>).
    ///
    /// <para><b>이게 빠져 있어서 색보정이 최초 커밋(<c>b9446e4</c>)부터 한 번도 적용되지
    /// 않았다.</b> <see cref="VolumeProfile.Add{T}"/> 는 <c>ScriptableObject</c> 를 메모리에
    /// 만들어 <c>components</c> 에 넣을 뿐 <b>에셋 파일에 넣지는 않는다.</b> 그래서 저장하면
    /// 참조가 갈 곳이 없어 <c>{fileID: 0}</c>(널)로 직렬화되고, 도메인 리로드 뒤 프로필은
    /// <b>널 4개짜리 빈 껍데기</b>가 된다 — 카메라의 <c>renderPostProcessing</c> 도
    /// <c>volumeLayerMask</c> 도 멀쩡한데 실릴 내용물만 없는 상태였다(실측).</para>
    ///
    /// <para>기존 것이 파일에 안 붙어 있으면 지금 붙인다 — 그 상태로 저장된 프로필을 다시
    /// 돌렸을 때 스스로 복구되게 한다. <b>붙었는지는 <see cref="AssetDatabase.GetAssetPath"/> 가
    /// 비었는지로 본다.</b> <c>IsSubAsset</c> 은 못 쓴다 — 아래에서 다는 <c>HideInInspector</c>
    /// 때문에 <b>제대로 붙은 것에도 False</b> 를 돌려주고(실측), 그걸 믿으면 매 실행 재부착을
    /// 시도해 멱등성이 깨진다(규칙 18 ①).</para>
    /// </summary>
    static T EnsureOverride<T>(VolumeProfile profile) where T : VolumeComponent
    {
        if (profile.TryGet(out T existing))
        {
            if (existing != null && string.IsNullOrEmpty(AssetDatabase.GetAssetPath(existing)))
                AttachToProfileAsset(existing, profile);
            return existing;
        }

        T created = profile.Add<T>(true);
        AttachToProfileAsset(created, profile);
        return created;
    }

    /// <summary>
    /// <see cref="VolumeComponent"/> 를 프로필 에셋의 서브에셋으로 붙인다. hideFlags 는 URP 의
    /// <c>VolumeProfileFactory</c> 와 같게 둬서, 프로젝트 창에서 프로필을 펼쳤을 때 손으로 만든
    /// 프로필과 같은 모양이 되게 한다.
    /// </summary>
    static void AttachToProfileAsset(VolumeComponent component, VolumeProfile profile)
    {
        if (component == null || !AssetDatabase.Contains(profile))
            return;

        component.name = component.GetType().Name;
        component.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
        AssetDatabase.AddObjectToAsset(component, profile);
    }

    /// <summary>
    /// override 를 켜고 값을 넣는다. <c>overrideState</c> 를 켜지 않으면 프로필에 값이 있어도
    /// 적용되지 않는다 — Volume 시스템은 켜진 것만 합성한다.
    /// </summary>
    static void SetParam<T>(VolumeParameter<T> parameter, T value)
    {
        parameter.overrideState = true;
        parameter.value = value;
    }

    // ---- ② 드레싱 -----------------------------------------------------------

    /// <summary>
    /// 한 구역에 프롭을 놓는다. 컨테이너 하나(<see cref="DressingName"/>) 안에서만 만들고
    /// 지우므로, 사람이 손으로 씬에 추가한 것은 건드리지 않는다.
    /// </summary>
    /// <returns>배치한 프롭 수.</returns>
    static int BuildDressing(Transform stageRoot, BattleStageLayouts.Layout layout)
    {
        GameObject root = EnsureChild(stageRoot, DressingName);
        ResetLocal(root.transform);

        DressingPlan plan = BattleStageDressingLayouts.Build(layout);

        HashSet<string> expected = new();
        foreach (PropPlacement placement in plan.Props)
        {
            string name = placement.Name;

            // 같은 이름이 두 번 나오면 뒤엣것이 앞엣것을 덮어써 조용히 사라진다.
            // 배치 데이터를 손으로 늘리다 보면 반드시 생기는 사고라 여기서 막는다.
            if (!expected.Add(name))
            {
                throw new InvalidOperationException(
                    $"Stage {layout.Index}: 프롭 이름이 겹칩니다 — {name}");
            }

            EnsureProp(root.transform, placement, LanternBakeType(layout.Index));
        }

        PruneChildren(root.transform, expected);
        ApplyGreyboxVisibility(stageRoot, plan);
        ApplyGreyboxMaterials(stageRoot);
        AssertBoundaryCovered(stageRoot, layout);

        return plan.Props.Count;
    }

    /// <summary>구운 스테이지에 까는 light probe 격자.</summary>
    const string LightProbesName = "LightProbes";

    /// <summary>
    /// probe 격자 간격(m). 4m 는 <b>등불 반경 12m 를 세 칸으로 나누는</b> 값이라, 웅덩이의
    /// 중심과 가장자리가 서로 다른 probe 를 잡는다. 더 촘촘히 해도 프롭이 probe 하나를
    /// 통째로 쓰므로(오브젝트당 SH 하나) 얻는 것이 빨리 사라진다.
    /// </summary>
    const float ProbeSpacing = 4f;

    /// <summary>
    /// probe 를 놓는 높이. 바닥 가까이(0.6) · 캐릭터 가슴(3.5) · 나무 캐노피(7.0) 다.
    /// 렌더러는 <b>바운즈 중심에서</b> probe 를 고르므로, 8m 짜리 참나무의 잎을 제대로
    /// 물리려면 위쪽 층이 있어야 한다.
    /// </summary>
    static readonly float[] ProbeHeights = { 0.6f, 3.5f, 7f };

    /// <summary>
    /// 라이트맵에 들어가지 <b>않는</b> 것들 — 프롭·식생·플레이어·적 — 이 구운 등불 빛을
    /// 받게 하는 유일한 통로다.
    ///
    /// <para><b>왜 필요한가.</b> Baked 광원은 정적 라이트맵에만 들어간다. probe 가 없으면
    /// 이들은 등불을 <b>전혀</b> 못 받아, 플레이어가 횃불 웅덩이 한가운데 서도 어둡다.
    /// 지금 씬에는 <c>LightProbeGroup</c> 이 <b>하나도 없다</b>(확인).</para>
    ///
    /// <para><b>굽는 스테이지에만 둔다.</b> 2·3번은 등불이 Realtime 이라
    /// (<see cref="LanternBakeType"/>) probe 가 담을 것이 없다 — 깔아 봐야 베이크 시간만 든다.
    /// 나중에 그쪽을 Baked 로 넘기면 이 함수가 자동으로 같이 깔아 준다.</para>
    ///
    /// <para>격자는 <see cref="BattleStageLayouts.Layout.TerrainMin"/>~<c>TerrainMax</c> 를
    /// 덮는다. 위치는 stage 로컬 좌표라 <c>Ground</c> 와 같은 기준이다.</para>
    /// </summary>
    static void EnsureLightProbes(Transform stageRoot, BattleStageLayouts.Layout layout)
    {
        Transform existing = stageRoot.Find(LightProbesName);

        if (LanternBakeType(layout.Index) != LightmapBakeType.Baked)
        {
            // Realtime 으로 되돌린 스테이지에 옛 격자가 남아 있으면 치운다.
            if (existing != null)
                UnityEngine.Object.DestroyImmediate(existing.gameObject);
            return;
        }

        GameObject host = EnsureChild(stageRoot, LightProbesName);
        ResetLocal(host.transform);

        LightProbeGroup group = host.GetComponent<LightProbeGroup>();
        if (group == null)
            group = host.AddComponent<LightProbeGroup>();

        Vector2 min = layout.TerrainMin;
        Vector2 max = layout.TerrainMax;

        List<Vector3> positions = new();
        for (float x = min.x; x <= max.x + 0.001f; x += ProbeSpacing)
        {
            for (float z = min.y; z <= max.y + 0.001f; z += ProbeSpacing)
            {
                foreach (float y in ProbeHeights)
                    positions.Add(new Vector3(x, y, z));
            }
        }

        group.probePositions = positions.ToArray();
    }

    /// <summary>
    /// 구운 스테이지 지면의 라이트맵 텍셀 배율. 전역 해상도 6 과 곱해 <b>12 texels/unit</b> 이
    /// 된다 — 등불 웅덩이 하나가 100 텍셀 넘게 걸쳐 부드럽게 떨어진다.
    /// </summary>
    const float BakedGroundLightmapScale = 2f;

    /// <summary>굽지 않는 스테이지 지면의 배율.</summary>
    const float UnbakedGroundLightmapScale = 0.5f;

    /// <summary>
    /// <b>지면만</b> 라이트맵 텍셀을 촘촘하게 준다.
    ///
    /// <para><b>전역 해상도를 올리면 안 된다.</b> <c>ContributeGI</c> 를 가진 렌더러가
    /// 2,697개(프리팹에서 물려받은 것)라, 개략 면적 25.9만 m² 다. 전역을 10 texels/unit 로
    /// 올리면 <b>약 2,600만 텍셀 = 1024² 아틀라스 25장</b>이 되어 WebGL 메모리로 감당이 안 된다
    /// (실측 계산). 반대로 낮게만 두면 <b>등불 웅덩이가 뭉개진다</b> — 웅덩이가 필요한 곳은
    /// 바닥뿐이므로, 전역은 낮게 두고 지면 렌더러에만 배율을 준다.</para>
    ///
    /// <para>굽지 않는 스테이지의 지면은 실시간 광원만 받으므로 라이트맵에 담길 것이
    /// 주변광뿐이다. 거기에 텍셀을 쓰면 베이크 시간만 늘어 <b>배율을 오히려 내린다.</b></para>
    /// </summary>
    static void ConfigureGroundLightmapScale(
        Transform stageRoot,
        BattleStageLayouts.Layout layout)
    {
        // 이름은 BattleStageGreyboxSetup.GroundObjectName 과 짝이다.
        Transform ground = stageRoot.Find("Ground");
        if (ground == null)
            return;

        MeshRenderer renderer = ground.GetComponent<MeshRenderer>();
        if (renderer == null)
            return;

        // 실내 바닥은 라이트맵에서 아예 빠져 있으므로 배율이 의미가 없다 — 그리고 여기서
        // 건드리면 <c>BuildGround</c> 가 끊어 둔 참조를 되살릴 여지를 준다(그쪽 주석 참조).
        if (layout.Indoor)
            return;

        float scale = LanternBakeType(layout.Index) == LightmapBakeType.Baked
            ? BakedGroundLightmapScale
            : UnbakedGroundLightmapScale;

        if (Mathf.Approximately(renderer.scaleInLightmap, scale))
            return;

        renderer.scaleInLightmap = scale;
        EditorUtility.SetDirty(renderer);
    }

    /// <summary>
    /// <b>경계에 그려지는 greybox 가 하나도 남지 않았는지</b> 확인한다.
    ///
    /// <para>이 검사가 이 작업의 핵심이다. 예전에는 "이 변은 성벽으로 덮고 저 변은 두고"를
    /// 사람이 변마다 골랐고, 고르다 빠뜨린 두 변이 <b>민짜 상자로 노출된 채</b> 생성이
    /// 성공으로 끝났다. 지금은 둘레를 폴리곤에서 유도하므로 빠뜨릴 수 없지만, 그 전제가
    /// 깨지는 순간(레이아웃에 변을 늘렸는데 드레싱이 못 따라가는 등) 조용히 회귀하지 않도록
    /// <b>기계가 확인한다.</b></para>
    ///
    /// <para>실패했을 때 무엇을 고쳐야 하는지 알 수 있도록 남은 오브젝트 이름을 그대로 싣는다.</para>
    /// </summary>
    static void AssertBoundaryCovered(
        Transform stageRoot, BattleStageLayouts.Layout layout)
    {
        Transform boundary = stageRoot.Find("Boundary");
        if (boundary == null)
            return;

        List<string> visible = new();
        foreach (Transform child in boundary)
        {
            foreach (MeshRenderer renderer in child.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!renderer.enabled)
                    continue;

                visible.Add(child.name);
                break;
            }
        }

        if (visible.Count == 0)
            return;

        throw new InvalidOperationException(
            $"Stage {layout.Index}: 경계 greybox 가 {visible.Count}개 그대로 보인다 " +
            $"({string.Join(", ", visible)}). 둘레는 성벽·난간이 전부 덮어야 한다 — " +
            "BattleStageDressingLayouts.AddPerimeter 가 그 변을 건너뛰지 않았는지 확인하라.");
    }

    /// <summary>
    /// 프리팹으로 덮을 수 없어 <b>계속 보이는 greybox</b> 에 MedCastle 톤을 입힌다.
    ///
    /// <para>남은 대상은 단(Platform)과 경사로(Ramp) 둘이고, <b>지금은 어느 맵도 쓰지
    /// 않는다</b>(평면 전제 — <c>BattleStageLayouts.Validate</c> 규칙 ⑧). 되돌릴 여지를
    /// 없애지 않으려고 코드만 남겨 둔다.</para>
    ///
    /// <para><b>경계(Boundary)는 여기서 빠졌다.</b> 예전에는 카메라 쪽 경계의 턱을
    /// <c>M_Dressing_Stone</c> 으로 칠했는데, Unity 기본 Cube 는 <b>면마다 UV 가 0~1</b> 이라
    /// tiling 이 고정(6×6)이면 오브젝트 크기에 따라 텍스처 밀도가 통째로 달라진다 —
    /// 72m 짜리 턱은 한 타일이 12m, 3m 짜리 벽은 0.5m 로 <b>24배</b> 차이가 났고, 그래서
    /// 긴 것은 무늬 없는 베이지 판때기로 보였다. 게다가 바탕이 cobblestone <b>바닥</b>
    /// 텍스처라 성벽의 차가운 석재와 색 계열도 어긋났다. 지금은 경계 박스가 하나도
    /// 그려지지 않으므로(전부 성벽·난간이 덮는다) 칠할 이유 자체가 없다.</para>
    ///
    /// <para>UV 에 관한 주의: 위와 같은 이유로 단의 <b>윗면만 실제로 보이므로</b> 윗면 기준으로
    /// 잡고 측면의 왜곡은 감수한다.</para>
    /// </summary>
    static void ApplyGreyboxMaterials(Transform stageRoot)
    {
        Material cuttableStone = EnsureTexturedMaterial(
            "M_Dressing_Stone_Cuttable",
            new Vector2(6f, 6f),
            new Color(0.72f, 0.70f, 0.66f, 1f),
            "NAN2026/Lit Crevasse Stencil");
        Material ramp = EnsureTexturedMaterial(
            "M_Dressing_Ramp", new Vector2(3f, 3f), new Color(1f, 0.93f, 0.80f, 1f));

        SetMaterial(stageRoot.Find("Platforms"), cuttableStone);
        SetMaterial(stageRoot.Find("Ramps"), ramp);
    }

    static void SetMaterial(Transform container, Material material)
    {
        if (container == null)
            return;

        foreach (MeshRenderer renderer in container.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (renderer.sharedMaterial == material)
                continue;

            renderer.sharedMaterial = material;
            EditorUtility.SetDirty(renderer);
        }
    }

    /// <summary>
    /// cobblestone 텍스처를 입힌 URP/Lit 머티리얼. <b>이미 있으면 값을 다시 쓰지 않는다</b> —
    /// URP 가 import 때마다 legacy 별칭 <c>_Color</c> 를 <c>_BaseColor</c> 에서 다시 계산하는데
    /// (gamma 변환이 끼어 미세하게 어긋난다) 매번 덮어쓰면 두 값이 서로를 밀어내며 실행할
    /// 때마다 diff 가 난다(규칙 18 ①). 값을 바꾸려면 에셋을 지우고 다시 실행한다.
    /// </summary>
    static Material EnsureTexturedMaterial(
        string name,
        Vector2 tiling,
        Color tint,
        string shaderName = "Universal Render Pipeline/Lit")
    {
        string path = MaterialFolder + "/" + name + ".mat";

        Shader shader = Shader.Find(shaderName);
        if (shader == null)
            throw new InvalidOperationException(shaderName + " 셰이더를 찾지 못했습니다.");

        Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing != null)
        {
            if (existing.shader != shader)
            {
                existing.shader = shader;
                EditorUtility.SetDirty(existing);
            }

            return existing;
        }

        Texture2D albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(CobblestoneAlbedoPath);
        Texture2D normal = AssetDatabase.LoadAssetAtPath<Texture2D>(CobblestoneNormalPath);
        if (albedo == null)
            throw new InvalidOperationException("텍스처를 찾지 못했습니다: " + CobblestoneAlbedoPath);

        EnsureFolder(MaterialFolder);

        Material material = new(shader);
        material.SetTexture("_BaseMap", albedo);
        material.SetTextureScale("_BaseMap", tiling);
        material.SetColor("_BaseColor", tint);
        material.SetFloat("_Smoothness", 0.08f);
        material.SetFloat("_Metallic", 0f);

        if (normal != null)
        {
            material.EnableKeyword("_NORMALMAP");
            material.SetTexture("_BumpMap", normal);
            material.SetTextureScale("_BumpMap", tiling);
        }

        AssetDatabase.CreateAsset(material, path);
        AssetDatabase.SaveAssets();
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        return AssetDatabase.LoadAssetAtPath<Material>(path);
    }

    const string MaterialFolder = "Assets/Environment/Materials";

    /// <summary>
    /// 지면 terrain layer <c>Cobblestone</c> 이 쓰는 것과 <b>같은 텍스처</b>다. 같은 것을 쓰는
    /// 것이 요점이다 — 단과 지면이 다른 돌이면 이음매가 눈에 띈다.
    /// </summary>
    const string CobblestoneAlbedoPath =
        "Assets/Environment/MedCastle/Source/Textures/T_cobblestone_floor_13_diff_2k.png";

    const string CobblestoneNormalPath =
        "Assets/Environment/MedCastle/Source/Textures/T_cobblestone_floor_13_nor_dx_2k.png";

    /// <summary>
    /// MedCastle 프리팹이 대신 그려 주는 greybox 박스의 렌더러를 끈다.
    ///
    /// <para><b>끄기만 하고 켜지는 않는다.</b> 처음에는 "덮지 않은 것은 다시 켠다"로 짰다가
    /// 회귀를 만들었다 — <see cref="BattleStageGreyboxSetup.BuildWalls"/> 는 <b>카메라 쪽
    /// 경계벽의 렌더러를 일부러 꺼 둔다</b>(그쪽을 그리면 플레이어가 벽 뒤로 숨는다). 그걸
    /// 모르고 전부 켜자 화면 앞을 검은 벽이 가로막았다(실측). 가시성의 <b>기본값은 greybox
    /// 생성 로직이 소유</b>하고, 드레싱은 자기가 덮은 것만 끈다.</para>
    ///
    /// <para>콜라이더는 건드리지 않는다 — 이동·NavMesh 는 계속 greybox 가 담당한다. 그래서
    /// 드레싱을 아무리 고쳐도 레벨 디자인 검증 결과가 흔들리지 않는다.</para>
    ///
    /// <para><b>단(Platform)과 경사로는 애초에 대상이 아니다.</b> 크기가 레이아웃마다 임의라
    /// 고정 크기 프리팹으로 덮을 수 없고, 밟는 면이라 안 보이면 게임이 성립하지 않는다.
    /// 이쪽은 머티리얼 교체로 처리한다.</para>
    ///
    /// <para><see cref="BattleStageGreyboxSetup"/> 의 <c>EnsureBox</c> 가 렌더러를 항상 켜므로,
    /// <b>Generate Greybox 를 돌리면 여기서 꺼 둔 것이 전부 되살아난다.</b> 반대로 배치를
    /// 물렸을 때 꺼진 채 남은 박스를 되살리는 것도 Generate Greybox 의 몫이다.</para>
    ///
    /// <para><b>그래서 <see cref="BattleStageGreyboxSetup.Generate"/> 가 끝에서 이 드레싱을
    /// 이어 돌린다.</b> 예전에는 "greybox 를 돌렸으면 드레싱도 돌려라"를 사람이 기억해야 했고,
    /// 실제로 커밋 <c>788475d</c> 에서 놓쳤다 — 시작 좌표만 고치려고 greybox 를 다시 돌린
    /// 결과로 <b>박스 38개가 되살아나 성벽·엄폐물 프리팹 앞을 민짜 면으로 가렸다.</b>
    /// 씬 파일의 꺼진 렌더러 수가 50/74 에서 12/74 로 떨어진 것이 그 흔적이다.</para>
    /// </summary>
    static void ApplyGreyboxVisibility(Transform stageRoot, DressingPlan plan)
    {
        foreach (string container in GreyboxContainers)
        {
            Transform parent = stageRoot.Find(container);
            if (parent == null)
                continue;

            foreach (Transform child in parent)
            {
                if (!plan.HiddenGreybox.Contains(child.name))
                    continue;

                foreach (MeshRenderer renderer in child.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (!renderer.enabled)
                        continue;

                    renderer.enabled = false;
                    EditorUtility.SetDirty(renderer);
                }
            }
        }
    }

    /// <summary>드레싱이 렌더러를 켜고 끌 수 있는 greybox 컨테이너.</summary>
    static readonly string[] GreyboxContainers = { "Boundary", "Covers" };

    /// <summary>
    /// 프리팹 인스턴스를 <b>재사용한다.</b> 매번 새로 만들면 씬 안의 fileID 가 통째로 바뀌어
    /// 재실행마다 거대한 diff 가 난다(규칙 18 ①).
    /// </summary>
    static void EnsureProp(
        Transform parent,
        PropPlacement placement,
        LightmapBakeType lanternBake)
    {
        string prefabPath = $"{PrefabFolder}/{placement.Prefab}.prefab";

        Transform existing = parent.Find(placement.Name);
        GameObject instance = null;

        if (existing != null)
        {
            string existingPath =
                PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(existing.gameObject);
            if (existingPath == prefabPath)
                instance = existing.gameObject;
            else
                UnityEngine.Object.DestroyImmediate(existing.gameObject);
        }

        if (instance == null)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
                throw new InvalidOperationException("프리팹을 찾지 못했습니다: " + prefabPath);

            instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            if (instance == null)
                throw new InvalidOperationException("프리팹 인스턴스를 만들지 못했습니다: " + prefabPath);

            instance.name = placement.Name;
        }

        instance.transform.localPosition = placement.Position;
        instance.transform.localRotation = Quaternion.Euler(placement.Euler);
        instance.transform.localScale = placement.Scale;

        StripColliders(instance);
        ConfigureLights(instance, lanternBake);
        ConfigurePropGI(instance);
        EnsureFlames(instance, placement.Prefab);

        // 불꽃보다 <b>뒤에</b> 둔다 — 이 호출은 지정한 오브젝트에만 적용되므로 방금 심은
        // 불꽃(자식)은 static 플래그를 받지 않는다. 파티클은 매 프레임 움직이므로 그래야 맞다.
        GameObjectUtility.SetStaticEditorFlags(instance, StaticEditorFlags.BatchingStatic);
    }

    /// <summary>
    /// <b>광원을 품은 프롭</b>의 라이트맵 텍셀 배율.
    ///
    /// <para><b>왜 이것만 따로 올리는가.</b> 횃불·등불은 <b>자기 광원이 표면에서 0.5m 안</b>에
    /// 붙어 있다(<c>SM_CastleTorch1</c> 는 높이 0.97m 에 광원이 0.75m 위·0.44m 옆). 역제곱
    /// 감쇠 때문에 불꽃 근처 조도가 극단적으로 큰데, 배율 1 로 구우면 이 메시가 받는 텍셀이
    /// <b>가로 2 × 세로 2, 총 4개</b>뿐이다(실측). 그 4개에 불꽃 근처 값이 평균되고 dilation 이
    /// 번지면서 <b>횃불 전체가 흰 덩어리로 발광한다.</b> 굽기 전에는 실시간 조명이 픽셀마다
    /// N·L 과 거리를 계산해 아래쪽 브래킷이 제대로 어두웠다.</para>
    ///
    /// <para>4 를 곱하면 1m 짜리 횃불이 세로 20~30 텍셀을 받아 불꽃 쪽만 밝고 손잡이는
    /// 어두운 <b>기울기</b>가 생긴다. 대상이 프롭 수십 개뿐이라 아틀라스 비용은 무시할 만하다.</para>
    /// </summary>
    const float LightFixtureLightmapScale = 4f;

    /// <summary>
    /// 프롭 렌더러의 GI 참여 방식을 정한다. <b>LOD1 이상을 라이트맵에서 빼는 것이 핵심이다.</b>
    ///
    /// <para>MedCastle 프리팹의 자식 렌더러들은 static 플래그가 <c>Everything</c> 으로 박혀
    /// 있어 <b>LOD1·2·3 까지 전부 라이트맵 자리를 차지한다.</b> 실측으로 <c>ContributeGI</c>
    /// 렌더러 2,697개 중 <b>1,986개(74%)가 LOD1 이상</b>이었다. 그런데 이 씬은
    /// <c>lodBias=2</c> 에 <c>SM_TreeOak</c> 기준 LOD0 이 약 250m 까지 유지되고 카메라 far 는
    /// 200m 라, <b>LOD1 이상은 사실상 화면에 나오지 않는다.</b> 아틀라스의 3/4 를 안 보이는
    /// 것에 쓰고 있었던 셈이다.</para>
    ///
    /// <para>빼면 같은 메모리로 <b>해상도를 올릴 수 있고</b>, LOD1+ 는 light probe 로 받으므로
    /// 혹시 전환되더라도 검게 나오지 않는다.</para>
    /// </summary>
    static void ConfigurePropGI(GameObject instance)
    {
        // 프롭 안에 광원이 있으면 그 프롭 전체가 점광원 근접 조명을 받는다.
        bool hasOwnLight = instance.GetComponentInChildren<Light>(true) != null;

        foreach (MeshRenderer renderer in instance.GetComponentsInChildren<MeshRenderer>(true))
        {
            GameObject target = renderer.gameObject;
            string name = target.name;

            // "_LOD0" 은 남기고 "_LOD1"·"_LOD2"·… 를 뺀다. LOD 가 없는 메시도 남긴다.
            bool isHighLod = name.Contains("_LOD") && !name.EndsWith("_LOD0");

            // <b>광원을 품은 프롭은 LOD1+ 도 라이트맵에 남긴다.</b> 빼 봤더니 등불이
            // <b>일정 거리에서 꺼졌다</b> — <c>SM_MedievalLantern</c>(램프 머리)은 기둥과 별개로
            // <b>자체 LODGroup</b> 을 갖는데 size 가 0.586 으로 유독 작아 <b>LOD0 이 23.2m 에서
            // 끝난다</b>(실측). 그 순간 머리가 라이트맵에서 light probe 로 갈아타는데, probe 는
            // 4m 격자라 <b>자기 광원 바로 옆의 밝기를 담지 못해</b> 불이 꺼진 것처럼 보였다.
            // 다른 광원이 멀쩡했던 것도 같은 숫자로 설명된다 — WallTorch 는 size 1.02 로 73.9m,
            // 등불 기둥은 2.19 로 78.9m, Brazier 는 LODGroup 자체가 없다.
            //
            // <para>대상이 광원 프롭 수십 개뿐이고 메시도 작아 아틀라스 비용은 무시할 만하다.
            // LOD1+ 를 빼서 얻는 이득(74% 감소)은 <b>광원 없는 프롭에서 거의 다 나온다.</b></para>
            bool dropFromGI = isHighLod && !hasOwnLight;

            StaticEditorFlags flags = GameObjectUtility.GetStaticEditorFlags(target);
            StaticEditorFlags wanted = dropFromGI
                ? flags & ~StaticEditorFlags.ContributeGI
                : flags | StaticEditorFlags.ContributeGI;

            if (flags != wanted)
                GameObjectUtility.SetStaticEditorFlags(target, wanted);

            float scale = hasOwnLight ? LightFixtureLightmapScale : 1f;
            if (!Mathf.Approximately(renderer.scaleInLightmap, scale))
            {
                renderer.scaleInLightmap = scale;
                EditorUtility.SetDirty(renderer);
            }
        }
    }

    /// <summary>
    /// 등불의 <see cref="LightmapBakeType"/>. <b>스테이지마다 다르다.</b>
    ///
    /// <para><b>왜 1번만 굽는가.</b> 실시간 point light 의 비용은 alpha-test 식생이 겹친
    /// 화면에서만 문제가 된다. 잎 셰이더 렌더러가 <b>스테이지 1 은 444개인데 2번은 4개,
    /// 3번은 9개뿐이다.</b> 실측(2560×1600)으로도 숲 시점만 14.0ms 고 성벽 시점은 3.4ms 로
    /// 개활지와 같다. 그 숲에서 실시간 point light 20개를 끄면 <b>3.65ms 가 준다</b> —
    /// 굽는 값이 있는 곳은 1번뿐이다.</para>
    ///
    /// <para><b>2·3번을 Realtime 으로 두는 것은 작업 속도 때문이다.</b> 라이트맵 베이크는
    /// <b>씬 단위</b>라 스테이지를 나눠 부분만 구울 수 없다. 2·3번 등불을 Baked 로 두면 그쪽
    /// 배치를 손볼 때마다 <b>1번까지 통째로 다시 구워야 한다.</b> 실시간 광원은 베이크에
    /// 참여하지 않으므로, Realtime 으로 두면 2·3번은 얼마든지 고쳐도 재베이크가 필요 없다.
    /// 배치가 확정되면 그때 이 함수만 고쳐 Baked 로 넘긴다.</para>
    ///
    /// <para><b>Mixed 는 쓰지 않는다.</b> Shadowmask 든 Baked Indirect 든 <b>직접광은 여전히
    /// 매 픽셀 실시간</b>이라, 구워도 위의 3.65ms 를 돌려받지 못한다.</para>
    /// </summary>
    static LightmapBakeType LanternBakeType(int stageIndex) =>
        stageIndex == 1 ? LightmapBakeType.Baked : LightmapBakeType.Realtime;

    /// <summary>
    /// 프리팹에 딸려 온 광원을 이 씬에 맞게 고친다. <b>프리팹 에셋은 건드리지 않고 인스턴스에서만
    /// 덮어쓴다</b> — 프리팹은 다른 씬도 쓸 수 있는 공유 파일이다(규칙 5).
    ///
    /// <para><b>그림자를 끄는 것이 핵심이다.</b> <c>SM_MedievalLanternBase</c> 의 point light 는
    /// 기본이 Soft shadow 인데, point light 의 그림자는 큐브맵이라 <b>하나당 shadow map 6장</b>을
    /// 쓴다. 등불 4개를 놓자마자 24장이 되어 2048² atlas 가 넘쳤고 URP 가 해상도를 4분의 1로
    /// 깎았다는 경고를 냈다(실측). 등불은 반경 9m 짜리 장식 광원이라 그림자가 만들 정보가
    /// 거의 없는 반면 비용은 씬에서 가장 비싸므로, <b>WebGL 에서는 끄는 것이 맞다.</b></para>
    ///
    /// <para>대신 세기와 반경을 올린다. 프리팹 기본값(강도 1 · 반경 5m)은 밝은 씬 기준이라
    /// 우리 어두운 화면에서는 <b>있는지도 모를 만큼 약하다.</b> 원본 씬이 횃불에 15~51 을
    /// 쓴 것을 감안해 그 아래쪽으로 잡았다.</para>
    ///
    /// <para><b>실내에서도 Spot 으로 돌리지 않는다 — 시도했고 되돌렸다.</b> 이 씬의 광원은
    /// 그림자를 만들지 않아 <b>벽을 통과해</b> 바깥면을 밝히므로, 벽걸이 횃불
    /// (<c>SM_CastleTorch1</c>) 25개를 프롭 forward 방향의 150° 원뿔로 바꿔 그 누출을 원천에서
    /// 막아 봤다. 누출은 실제로 크게 줄었지만 <b>횃불이 붙은 벽면 자체가 원뿔 밖으로 밀려나</b>
    /// 방 안이 통째로 어두워졌다(실측 2026-08-04 A/B). 이 씬에서 벽면의 불빛 얼룩은 실내
    /// 조명의 거의 전부라 잃을 수 없는 것이었다.</para>
    ///
    /// <para>바깥으로 새는 빛은 <see cref="BattleStageGreyboxSetup"/> 의 <c>BuildWallShell</c>
    /// 이 씌우는 검은 껍질이 대신 가린다 — 그쪽은 광원 종류와 무관하게 항상 검고,
    /// <b>방 안 조명을 하나도 건드리지 않는다.</b> 같은 A/B 에서 Point 로 되돌려도 벽 밖은
    /// 그대로 검은 것을 확인했다.</para>
    /// </summary>
    static void ConfigureLights(GameObject instance, LightmapBakeType lanternBake)
    {
        foreach (Light light in instance.GetComponentsInChildren<Light>(true))
        {
            // <b>Spot 도 함께 받는다.</b> 지금 씬의 광원은 전부 Point 다 —
            // <c>SM_CastleTorch1</c> 의 광원은 오브젝트 <b>이름</b>이 "Spot Light" 인데
            // 타입은 Point 이므로(확인) 이름만 보면 오판한다. 종류를 넓게 받는 이유는
            // 이 메서드의 핵심인 <b>그림자 끄기</b>가 종류 때문에 건너뛰어지면 shadow atlas 가
            // 조용히 넘치기 때문이다(아래 참조). 놓쳐서 비싼 쪽으로 실패하지 않게 한다.
            if (light.type != LightType.Point && light.type != LightType.Spot)
                continue;

            bool changed = false;

            // bake type 은 <see cref="LanternBakeType"/> 이 스테이지별로 정한다. 지금까지는
            // <b>아무도 정하지 않아</b> MedCastle 프리팹이 준 값이 그대로 남았고, 그 결과 등불
            // 59개가 <b>Baked 39 · Mixed 20 으로 갈려 있었다 — 누가 고른 값이 아니다</b>(실측).
            // 라이트맵을 한 번도 굽지 않았으므로 그 Baked 39개는 런타임에 아무것도 하지 않는다.
            // <b>등불의 3분의 2가 사실상 꺼져 있었다.</b>
            if (light.lightmapBakeType != lanternBake)
            {
                light.lightmapBakeType = lanternBake;
                changed = true;
            }

            if (light.shadows != LightShadows.None)
            {
                light.shadows = LightShadows.None;
                changed = true;
            }

            if (!Mathf.Approximately(light.intensity, LanternIntensity))
            {
                light.intensity = LanternIntensity;
                changed = true;
            }

            if (!Mathf.Approximately(light.range, LanternRange))
            {
                light.range = LanternRange;
                changed = true;
            }

            if (light.color != LanternColor)
            {
                light.color = LanternColor;
                changed = true;
            }

            // <b>모든 rendering layer 를 비춘다.</b> 태양은 실내를 빼지만
            // (<see cref="InteriorRenderingLayer"/>) 등불은 그 반대여야 한다 — 실내에서
            // 화면의 밝은 점은 전부 여기서 나오기 때문이다.
            //
            // <b>이 한 줄이 없으면 스테이지 3 이 통째로 캄캄해진다.</b> 프리팹 기본
            // 마스크는 layer 0 뿐이라, 배경을 실내 layer 로 옮기는 순간 등불도 그 배경을
            // 비추지 못한다 — 태양을 뺀 자리에 아무것도 안 들어와 바닥·벽이 ambient 만
            // 받는다(실측: 고치기 전 화면에는 불빛이 하나도 없었다).
            SetLightRenderingLayers(light, AllRenderingLayers);

            if (changed)
                EditorUtility.SetDirty(light);
        }
    }

    /// <summary>
    /// 등불 세기. <b>7 에서 두 배로 올렸다가, 라이트맵을 구운 뒤 10 으로 내렸다.</b>
    /// <see cref="AmbientIntensity"/> 를 2.6 → 1.5 로 내리며 전역 조명이 하던 몫을 이쪽으로
    /// 넘긴 것이 14 의 근거였다 — 그래야 밝기 총량은 지키면서 <b>"어두운 바닥에 불빛 웅덩이"</b>
    /// 라는 대비가 생긴다. 원본이 횃불에 15~51 을 쓴 것을 감안하면 여전히 아래쪽이다.
    ///
    /// <para><b>왜 다시 내렸나.</b> 실시간일 때는 14 가 맞았는데, 구우면 <b>간접광(bounce)이
    /// 더해져 같은 값이 더 밝게 나온다.</b> 등불·횃불이 과하게 밝다는 판단이 나와 10 으로
    /// 낮췄다. 이 값을 만지면 <b>재베이크가 필요하다</b>(스테이지 1 만 Baked, 실측 172초).</para>
    /// </summary>
    const float LanternIntensity = 10f;

    const float LanternRange = 12f;

    /// <summary>
    /// 등불 색. <b>값을 여기에 고정하는 것이 목적이고, 색을 바꾸는 것이 아니다</b> —
    /// <c>SM_MedievalLanternBase</c> 의 기본값이 이미 거의 같은 주황
    /// (0.972, 0.506, 0.289)이다(확인).
    ///
    /// <para>그래도 명시하는 이유는 <b>이 씬의 분위기가 이 색에 의존하기 때문</b>이다. 창백한
    /// 전역광(<see cref="SunColor"/>) 아래서 온기가 있는 지점은 등불뿐이라, 프리팹이 갱신되며
    /// 색이 중립으로 바뀌면 화면 의도가 조용히 무너진다. 광원을 품은 프롭이 늘어날 때
    /// <b>종류마다 색이 갈리지 않게</b> 묶는 역할도 한다.</para>
    /// </summary>
    static readonly Color LanternColor = new(1f, 0.62f, 0.30f, 1f);

    /// <summary>
    /// 프리팹이 물고 있는 불꽃을 <b>이 씬의 쿼터뷰에 맞춘다.</b> 인스턴스에서만 고친다(규칙 5).
    ///
    /// <para><b>불 없는 광원에 불을 심던 일을 그만두고, 심어 둔 것을 걷어낸다.</b> 등불
    /// (<c>SM_MedievalLanternBase</c>)은 <c>Light</c> 만 갖고 파티클이 없어서, 예전 판은 여기서
    /// 광원 자식에 <c>LargeFlames</c> 를 심어 "빛의 출처"를 만들어 줬다. 그런데 등불은
    /// <b>갓 안에 든 불</b>이라 화면에서는 갓 안의 흰 덩어리로만 보인다 — 불로 읽히지 않고
    /// 등불이 더러워 보이기만 했다(실측). 잔해로 쓰러뜨린 등불
    /// (<see cref="BattleStageDressingLayouts"/> 의 <c>CourtyardWreckProps</c>)에도 불이 서
    /// 있어 더 어색했다. 등불의 출처는 <b>갓 자체가 밝은 것</b>으로 충분하다.</para>
    ///
    /// <para><b>대신 원래 불을 가진 프롭의 불꽃을 키운다 — 손잡이는 밝기가 아니라 크기다.</b>
    /// play mode A/B 로 확인한 것: 불그릇의 몸통 파티클을 <b>꺼도 화면이 그대로였다.</b>
    /// 그릇 안쪽은 라이트맵에 하얗게 구워져 있고, 불꽃(평균 0.55m)은 그 그릇
    /// (지름 0.94m · 높이 0.66m) <b>안에 파묻혀</b> 테두리에 가려져 있었다. 그릇 메시만 숨기자
    /// <b>선명한 주황 불꽃이 그대로 드러났다</b> — 불꽃이 어두운 것이 아니라 <b>가려진</b>
    /// 것이었다. 그래서 emission 을 올리는 길은 <b>역효과다</b>: 이미 흰 그릇 위에 더 흰 것을
    /// 얹는 셈이라 대비가 생기지 않는다. 값은 <see cref="BrazierFlameScale"/> ·
    /// <see cref="BrazierFlameHeight"/> 를 보라.</para>
    ///
    /// <para><b>키우면 자리가 어긋난다 — 그래서 세우는 일이 따라온다.</b> 이 파티클의 pivot 은
    /// <b>크기에 비례하는</b> 화면 공간 오프셋이라, 크게 만든 만큼 불꽃이 그릇 밖으로 밀려
    /// 나갔다. <see cref="StandFlameUpright"/> 가 빌보드를 월드 수직으로 세워 그 오프셋을
    /// 제자리로 돌린다 — <b>크기와 정렬은 한 벌로 움직인다.</b></para>
    /// </summary>
    static void EnsureFlames(GameObject instance, string prefab)
    {
        RemovePlantedFlames(instance);

        // 불을 원래 갖고 있지 않은 프롭은 여기서 끝이다 — 이제 아무것도 심지 않는다.
        if (!TryGetFlameTuning(prefab, out float bodyScale, out float bodyHeight))
            return;

        foreach (ParticleSystem system in instance.GetComponentsInChildren<ParticleSystem>(true))
        {
            string name = system.gameObject.name;

            if (name == FlameBodyName)
                TuneFlameBody(system, bodyScale, bodyHeight);
            else if (name == EmberSystemName)
                TuneFlameEmbers(system);
        }
    }

    /// <summary>
    /// 예전 판이 광원 자식으로 심어 둔 불꽃을 지운다.
    ///
    /// <para><b>이름이 표식이다.</b> 심을 때 <c>Flame</c> 으로 갈아 뒀으므로, 프리팹이 원래
    /// 물고 있는 <c>LargeFlames</c> 와 섞이지 않는다.</para>
    ///
    /// <para><b>지우는 코드가 없으면 그대로 남는다</b> — <see cref="EnsureProp"/> 이 프리팹
    /// 인스턴스를 재사용하기 때문이다(씬에 34개 있었다). 다 걷어낸 뒤에는 이 순회가 매번
    /// 빈손으로 끝나므로 재실행이 diff 를 만들지 않는다(규칙 18 ①).</para>
    /// </summary>
    static void RemovePlantedFlames(GameObject instance)
    {
        List<GameObject> planted = null;

        foreach (Transform child in instance.GetComponentsInChildren<Transform>(true))
        {
            if (child.name != PlantedFlameName)
                continue;

            planted ??= new List<GameObject>();
            planted.Add(child.gameObject);
        }

        if (planted == null)
            return;

        // 모아서 지운다 — 순회 중에 지우면 뒤따르는 항목이 파괴된 자식일 수 있다.
        foreach (GameObject flame in planted)
            UnityEngine.Object.DestroyImmediate(flame);
    }

    /// <summary>
    /// 프롭 종류별 불꽃 크기·높이. <b>불을 원래 가진 프롭에만 값이 있다.</b>
    ///
    /// <para>프리팹 이름으로 가르는 이유는 같은 불꽃 프리팹이 <b>프롭마다 다른 크기로</b>
    /// 물려 있기 때문이다(불그릇 0.275 · 벽 횃불 0.09 — 확인). 한 값으로 덮으면 한쪽이
    /// 반드시 어긋난다.</para>
    /// </summary>
    static bool TryGetFlameTuning(string prefab, out float scale, out float height)
    {
        switch (prefab)
        {
            case BrazierPrefab:
                scale = BrazierFlameScale;
                height = BrazierFlameHeight;
                return true;

            case WallTorchPrefab:
                scale = WallTorchFlameScale;
                height = WallTorchFlameHeight;
                return true;

            default:
                scale = 0f;
                height = 0f;
                return false;
        }
    }

    /// <summary>
    /// 불꽃 몸통을 프롭 위로 <b>키워 올리고, 똑바로 세운다.</b> 크기 근거는
    /// <see cref="EnsureFlames"/> 요약에, 세우는 근거는 <see cref="StandFlameUpright"/> 에 있다.
    /// </summary>
    static void TuneFlameBody(ParticleSystem system, float scale, float height)
    {
        Transform body = system.transform;

        StandFlameUpright(system);

        Vector3 wantedScale = Vector3.one * scale;
        if (body.localScale != wantedScale)
        {
            body.localScale = wantedScale;
            EditorUtility.SetDirty(body);
        }

        // <b>x·z 는 프리팹 값을 지킨다.</b> 그 둘은 그릇·브래킷 위 심지의 자리라 프롭마다
        // 다르고(불그릇 −0.085 · 횃불 −0.465), 여기서 정할 성질의 값이 아니다.
        Vector3 local = body.localPosition;
        if (!Mathf.Approximately(local.y, height))
        {
            body.localPosition = new Vector3(local.x, height, local.z);
            EditorUtility.SetDirty(body);
        }

        ParticleSystem.EmissionModule emission = system.emission;
        if (!Mathf.Approximately(emission.rateOverTime.constant, FlameBodyRate))
        {
            emission.rateOverTime = FlameBodyRate;
            EditorUtility.SetDirty(system);
        }

        NarrowFlameSizeSpread(system);
    }

    /// <summary>
    /// 파티클 크기의 <b>편차를 좁힌다</b> — 원본 <c>startSize</c> 는 1~3 으로 <b>세 배</b>다.
    ///
    /// <para><b>"불꽃이 프롭을 벗어난다"의 나머지 절반이 이 편차다.</b> 평균 크기를 프롭에 맞춰
    /// 놓아도, 3 이 뜬 파티클 하나가 그릇 너비의 두 배로 부풀어 <b>혼자 튀어나온다.</b> 어쩌다
    /// 한 번이 아니라 상시 16개가 떠 있으므로(<see cref="FlameBodyRate"/>) 그런 파티클은 늘
    /// 화면에 있다. 크기를 통째로 줄여 이것을 잡으려 하면 <b>작은 쪽이 먼저 그릇에 묻혀</b>
    /// 안 보이던 상태로 돌아간다 — 평균이 아니라 <b>상한</b>을 눌러야 하는 문제다.</para>
    ///
    /// <para>1~2 로 좁히면 상한이 <b>3분의 1 줄고</b>, 그 상한이 프롭 크기와 맞아떨어진다 —
    /// 불그릇은 최대 0.96m 로 <b>그릇 지름(0.94m)과 같고</b>, 그래서 불이 그릇 밖으로 넘치지
    /// 않으면서 그릇을 가득 채운다. 흔들림은 <c>sizeOverLifetime</c> 과 flipbook 이 이미
    /// 만들고 있으므로, 시작 크기까지 넓게 흩을 이유가 없다.</para>
    /// </summary>
    static void NarrowFlameSizeSpread(ParticleSystem system)
    {
        ParticleSystem.MainModule main = system.main;
        ParticleSystem.MinMaxCurve size = main.startSize;

        if (size.mode == ParticleSystemCurveMode.TwoConstants
            && Mathf.Approximately(size.constantMin, FlameSizeMin)
            && Mathf.Approximately(size.constantMax, FlameSizeMax))
        {
            return;
        }

        main.startSize = new ParticleSystem.MinMaxCurve(FlameSizeMin, FlameSizeMax);
        EditorUtility.SetDirty(system);
    }

    /// <summary>
    /// 불꽃을 <b>월드 수직으로 세우고</b> 좌우 pivot 을 없앤다.
    ///
    /// <para><b>불꽃이 그릇 밖으로 흘러나가 보이던 원인이 여기다.</b> 이 파티클 렌더러는
    /// <c>pivot</c> 이 <c>(−0.1, 0.45, 0)</c> 인데, Unity 의 pivot 은 <b>파티클 크기의
    /// 배수</b>다. 그래서 <see cref="BrazierFlameScale"/> 로 크기를 키우자 <b>오프셋도 같은
    /// 배로 커졌다</b> — 크기를 올린 만큼 불꽃이 자리에서 밀려난 것이다.</para>
    ///
    /// <para><b>게다가 그 오프셋은 빌보드 공간 기준이다.</b> 기본 <c>Billboard</c> 는 화면에
    /// 정렬되므로 pivot 의 "위"가 <b>월드 위가 아니라 화면 위</b>가 된다. 쿼터뷰에서 화면 위는
    /// 지면 기준으로 <b>비스듬히 뒤쪽</b>이라, 불꽃이 그릇에서 <b>옆으로 미끄러져</b> 나갔다.
    /// 카메라를 돌리면 새는 방향까지 따라 도는, 자리에 매이지 않은 불이었다.</para>
    ///
    /// <para><c>VerticalBillboard</c> 는 <b>월드 Y 를 지키고 카메라 쪽으로 y 회전만</b> 한다.
    /// 그러면 pivot 의 "위"가 진짜 위가 되어 <b>불이 심지에서 곧게 타오르고</b>, 어느 각도에서
    /// 봐도 그릇 위에 머문다(실측 A/B). x 는 0 으로 지운다 — 좌우 오프셋은 어느 축을 기준으로
    /// 삼든 <b>불꽃을 그릇 밖으로 미는 일만</b> 한다.</para>
    ///
    /// <para>대가는 크기다. 세운 빌보드는 내려다보는 각도만큼 세로가 눌려
    /// (<c>sin 55° ≈ 0.82</c>) 같은 값이 더 작아 보인다 — <see cref="BrazierFlameScale"/> 이
    /// 그만큼 큰 값인 이유다.</para>
    /// </summary>
    static void StandFlameUpright(ParticleSystem system)
    {
        ParticleSystemRenderer renderer = system.GetComponent<ParticleSystemRenderer>();
        if (renderer == null)
            return;

        if (renderer.renderMode != ParticleSystemRenderMode.VerticalBillboard)
        {
            renderer.renderMode = ParticleSystemRenderMode.VerticalBillboard;
            EditorUtility.SetDirty(renderer);
        }

        // y 는 남긴다 — 그것이 <b>"불꽃이 심지에서 위로 뻗는다"</b> 를 만드는 값이다.
        Vector3 pivot = renderer.pivot;
        if (!Mathf.Approximately(pivot.x, 0f) || !Mathf.Approximately(pivot.z, 0f))
        {
            renderer.pivot = new Vector3(0f, pivot.y, 0f);
            EditorUtility.SetDirty(renderer);
        }
    }

    /// <summary>
    /// 불씨 방출량을 이 씬 규모로 낮춘다. <b>인스턴스에서만 고친다</b>(규칙 5).
    ///
    /// <para>원본은 초당 60개를 뿜는데 수명이 3초라 하나당 180개가 상주한다. 이 씬의 광원 수를
    /// 곱하면 수천 개가 되고, WebGL 에서 그것은 불씨 하나가 화면에 기여하는 몫에 비해 명백히
    /// 과하다. 원본이 그래도 됐던 이유는 데모 씬의 불그릇이 <b>화면을 채우는 주역</b>이었기
    /// 때문이고, 우리 불그릇은 배경이다.</para>
    /// </summary>
    static void TuneFlameEmbers(ParticleSystem system)
    {
        ParticleSystem.EmissionModule emission = system.emission;
        if (Mathf.Approximately(emission.rateOverTime.constant, FlameEmberRate))
            return;

        emission.rateOverTime = FlameEmberRate;
        EditorUtility.SetDirty(system);
    }

    /// <summary>불을 원래 갖고 있는 프롭 — 불그릇·화로.</summary>
    const string BrazierPrefab = "SM_bowlwfire";

    /// <summary>불을 원래 갖고 있는 프롭 — 벽걸이 횃불.</summary>
    const string WallTorchPrefab = "SM_CastleTorch1";

    /// <summary>
    /// 불그릇 불꽃의 크기. <b>프리팹 값 0.275 에서 올렸다.</b>
    ///
    /// <para><see cref="NarrowFlameSizeSpread"/> 가 <c>startSize</c> 를 1~2 로 좁히므로 실제
    /// 불꽃은 <b>0.48~0.96m</b> 가 된다(0.275 일 때는 0.28~0.83m). 상한이 그릇 지름 0.94m 와
    /// 맞아 <b>그릇을 가득 채우되 넘치지 않는다.</b> 예전 값은 불꽃이 그릇을 넘지 못해
    /// 테두리에 가려졌다 — 안 보이던 원인의 절반이다.</para>
    ///
    /// <para><b>물리적 크기로 읽지 말 것.</b> <see cref="StandFlameUpright"/> 가 세운 빌보드는
    /// 쿼터뷰에서 세로가 눌려 보이므로, 화면에서의 높이는 이 값이 말하는 것보다 작다. 값을
    /// 만질 때는 <b>play mode 게임 화면</b>에서 보고 정한다 — 0.62 는 확대해서 보면 알맞았지만
    /// 게임플레이 화면에서 <b>그릇을 벗어나 보였다</b>(실측).</para>
    /// </summary>
    const float BrazierFlameScale = 0.48f;

    /// <summary>
    /// 불그릇 불꽃의 높이(프롭 로컬). <b>프리팹 값 0.198 에서 올렸다.</b>
    ///
    /// <para>빌보드는 <b>파티클 위치를 기준으로</b> 그려지므로, 원점이 그릇 바닥 근처면 불꽃이
    /// 그릇 속에 잠긴다. 그릇 높이(0.66m)의 중턱으로 올리면 같은 크기로도 불꽃이 그릇
    /// <b>위에 선다.</b></para>
    ///
    /// <para><b>크기와 둘 다 필요하다</b> — 하나만 올리면 각각 "그릇 속의 큰 불꽃"과
    /// "공중에 뜬 작은 불꽃"이 된다(실측 A/B). <see cref="StandFlameUpright"/> 가 남기는
    /// pivot.y 가 크기에 비례해 불꽃을 더 밀어 올리므로, <b>크기를 올리면 이 값은 내려야</b>
    /// 밑동이 그릇에 붙는다 — 0.45 → 0.35 로 내린 것이 그 몫이다.</para>
    /// </summary>
    const float BrazierFlameHeight = 0.35f;

    /// <summary>
    /// 벽걸이 횃불 불꽃의 크기. 프리팹 값 0.09 에서 올려 실제 <b>0.32~0.64m</b> 가 된다
    /// (<see cref="NarrowFlameSizeSpread"/> 가 좁힌 1~2 기준).
    ///
    /// <para>불그릇보다 작게 두는 것이 맞다 — 브래킷이 지름 0.2m 남짓이라 같은 배율로 키우면
    /// <b>횃불이 아니라 모닥불</b>이 된다.</para>
    ///
    /// <para><b>여기가 하한이다.</b> 0.22 로 내려 봤더니 게임플레이 거리(약 19m)에서 <b>불꽃이
    /// 사라졌다</b>(실측) — 브래킷 자체가 라이트맵에 하얗게 구워져 있어서, 불꽃이 브래킷보다
    /// 확실히 크지 않으면 그 흰 덩어리에 묻힌다. 브래킷보다 큰 것이 어색해 보이지 않는 이유는
    /// <b>실제 횃불도 불꽃이 심지보다 크기 때문</b>이다.</para>
    /// </summary>
    const float WallTorchFlameScale = 0.32f;

    /// <summary>벽걸이 횃불 불꽃의 높이(프롭 로컬). 프리팹 값 0.593 에서 브래킷 위로 올렸다.</summary>
    const float WallTorchFlameHeight = 0.60f;

    /// <summary>
    /// 몸통 불꽃의 방출량(초당). <b>원본 1 에서 올렸다.</b>
    ///
    /// <para>수명이 4초라 1 이면 <b>상주 4개</b>뿐이고, 빌보드 사이가 벌어져 불이
    /// <b>깜박이는 조각</b>으로 보인다. 4 면 16개가 겹쳐 연속된 불꽃이 된다. 불씨
    /// (<see cref="FlameEmberRate"/> 8 × 수명 3초 = 24개)보다 여전히 적어 WebGL 비용은
    /// 불씨 쪽이 지배한다.</para>
    /// </summary>
    const float FlameBodyRate = 4f;

    /// <summary>몸통 파티클의 시작 크기 하한. 근거는 <see cref="NarrowFlameSizeSpread"/>.</summary>
    const float FlameSizeMin = 1f;

    /// <summary>
    /// 몸통 파티클의 시작 크기 상한. <b>원본 3 에서 좁혔다</b> — 근거는
    /// <see cref="NarrowFlameSizeSpread"/>. 이 값이 <see cref="BrazierFlameScale"/> 과 곱해져
    /// <b>불꽃의 최대 크기</b>를 정하므로, 프롭 크기를 넘기지 않는지 함께 보고 정한다.
    /// </summary>
    const float FlameSizeMax = 2f;

    /// <summary>불씨 방출량(초당). 원본 60 에서 낮춘 값 — 근거는 <see cref="TuneFlameEmbers"/>.</summary>
    const float FlameEmberRate = 8f;

    /// <summary>불꽃 프리팹 안에서 <b>몸통</b>을 담당하는 파티클의 이름. 프리팹 루트와 같다.</summary>
    const string FlameBodyName = "LargeFlames";

    /// <summary>불꽃 프리팹 안에서 <b>불씨</b>를 담당하는 파티클의 이름.</summary>
    const string EmberSystemName = "FireEmbers";

    /// <summary>예전 판이 광원 자식으로 심던 불꽃의 이름. 이제는 <b>지울 대상의 표식</b>이다.</summary>
    const string PlantedFlameName = "Flame";

    /// <summary>
    /// 인스턴스의 콜라이더를 전부 끈다.
    ///
    /// <para><b>지우지 않고 끄는 이유</b>는 프리팹 인스턴스이기 때문이다. 컴포넌트를 지우면
    /// 프리팹과의 차이가 <c>m_RemovedComponents</c> 로 씬에 쌓이고, 프리팹이 갱신될 때마다
    /// 어긋난다. <c>enabled = false</c> 는 값 하나짜리 override 라 훨씬 싸다.</para>
    ///
    /// <para>끄는 것으로 충분한 근거: NavMesh 베이크는 <c>NavMeshSurface</c> 가 수집할 때
    /// <b>비활성 콜라이더를 제외</b>하고, 물리도 꺼진 콜라이더에는 부딪히지 않는다.</para>
    /// </summary>
    static void StripColliders(GameObject instance)
    {
        foreach (Collider collider in instance.GetComponentsInChildren<Collider>(true))
        {
            if (collider.enabled)
            {
                collider.enabled = false;
                EditorUtility.SetDirty(collider);
            }
        }
    }

    // ---- 헬퍼 ---------------------------------------------------------------

    static Scene OpenBattleScene()
    {
        Scene active = SceneManager.GetActiveScene();
        if (active.IsValid() && active.path == ScenePath)
            return active;

        if (active.IsValid() && active.isDirty)
        {
            throw new InvalidOperationException(
                "열려 있는 씬에 저장하지 않은 변경이 있습니다. 저장하거나 되돌린 뒤 다시 실행하세요.");
        }

        return EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
    }

    static void SaveScene(Scene scene)
    {
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene))
            throw new InvalidOperationException(ScenePath + " 저장에 실패했습니다.");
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

    static void PruneChildren(Transform container, HashSet<string> expected)
    {
        for (int i = container.childCount - 1; i >= 0; i--)
        {
            Transform child = container.GetChild(i);
            if (!expected.Contains(child.name))
                UnityEngine.Object.DestroyImmediate(child.gameObject);
        }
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

/// <summary>
/// 프롭 하나의 배치. 좌표는 전부 <b>stage root 로컬</b>이며 원점이 맵 중앙이다
/// (<see cref="BattleStageLayouts"/> 와 같은 좌표계).
/// </summary>
public readonly struct PropPlacement
{
    public PropPlacement(
        string name, string prefab, Vector3 position, float yaw = 0f, Vector3 scale = default)
    {
        Name = name;
        Prefab = prefab;
        Position = position;
        Euler = new Vector3(0f, yaw, 0f);
        Scale = scale == default ? Vector3.one : scale;
    }

    public PropPlacement(
        string name, string prefab, Vector3 position, Vector3 euler, Vector3 scale)
    {
        Name = name;
        Prefab = prefab;
        Position = position;
        Euler = euler;
        Scale = scale == default ? Vector3.one : scale;
    }

    /// <summary>씬 안에서의 이름. <b>구역 안에서 유일해야 한다</b> — 멱등 재사용의 열쇠다.</summary>
    public string Name { get; }

    /// <summary><c>Assets/Environment/MedCastle/Prefabs/</c> 아래의 파일 이름(확장자 없이).</summary>
    public string Prefab { get; }

    public Vector3 Position { get; }
    public Vector3 Euler { get; }
    public Vector3 Scale { get; }
}
