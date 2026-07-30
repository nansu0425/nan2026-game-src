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

    /// <summary>드레싱이 소유하는 컨테이너. 이 밖은 건드리지 않는다.</summary>
    const string DressingName = "Dressing";

    /// <summary>구역 사이 간격. <see cref="BattleStageGreyboxSetup"/> 와 같은 값이어야 한다.</summary>
    const float StageSpacing = 500f;

    // ---- 분위기 상수 (원본 MedievalCastle.unity 에서 읽음) --------------------

    /// <summary>원본 <c>m_FogColor</c>. 어두운 청록 — 성채의 돌 색과 보색이라 거리감이 난다.</summary>
    static readonly Color FogColor = new(0.107467f, 0.138220f, 0.141509f, 1f);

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
    /// </summary>
    const float FogStart = 30f;

    const float FogEnd = 220f;

    /// <summary>
    /// ambient 삼색. 원본은 Skybox 모드(<c>m_AmbientMode: 0</c>)라 이 값들이 쓰이지 않았지만,
    /// 씬 파일에 <b>원본 제작자가 적어 둔 값</b>이 그대로 남아 있어 그것을 근사에 쓴다.
    /// </summary>
    static readonly Color AmbientSky = new(0.212f, 0.227f, 0.259f, 1f);
    static readonly Color AmbientEquator = new(0.114f, 0.125f, 0.133f, 1f);
    static readonly Color AmbientGround = new(0.047f, 0.043f, 0.035f, 1f);

    /// <summary>
    /// ambient 배율. <b>원본의 1.15 를 그대로 쓰면 화면이 게임으로 못 쓸 만큼 어둡다</b>(실측).
    ///
    /// <para>원본이 그 값으로도 밝았던 이유는 두 가지인데 <b>우리에게는 둘 다 없다</b> —
    /// ① ambient 가 Skybox 모드라 실제 광원이 134MB HDR 이었고(반입 불가),
    /// ② 강도 15~51 짜리 point light 가 횃불·불그릇 형태로 <b>247개</b> 깔려 국소 조명을
    /// 담당했다(<c>SM_CastleTorch1</c> 163 + <c>SM_bowlwfire</c> 84). 우리는 등불 몇 개가
    /// 전부다. 그래서 전역 밝기로 그 몫을 메운다.</para>
    /// </summary>
    const float AmbientIntensity = 2.6f;

    /// <summary>원본 태양. 황금빛이라 차가운 ambient 와 만나 "찬 그늘 · 따뜻한 빛"이 된다.</summary>
    static readonly Color SunColor = new(0.764151f, 0.623470f, 0.457770f, 1f);

    /// <summary>
    /// 원본은 1.0 이지만 <see cref="AmbientIntensity"/> 와 같은 이유로 올린다. 색은 원본
    /// 그대로 두므로 <b>색조는 원본이고 노출만 다르다.</b>
    /// </summary>
    const float SunIntensity = 2f;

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
        }

        AssetDatabase.SaveAssets();
        SaveScene(scene);

        // 방금 만든 상태를 baseline 으로 굳힌다 — 다음 생성이 손편집과 이 상태를 구분하는 기준.
        BattleStageSceneDiff.CaptureBaseline(scene);

        Debug.Log(
            "NAN2026_BATTLE_STAGE_DRESSING: PASS - " +
            $"{BattleStageLayouts.StageCount}개 구역에 프롭 {propCount}개를 배치했습니다.");
    }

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

        VolumeProfile profile = EnsureVolumeProfile();

        GameObject volumeObject = FindRoot(scene, VolumeName);
        if (volumeObject != null)
        {
            Volume volume = volumeObject.GetComponent<Volume>();
            if (volume != null && volume.sharedProfile != profile)
            {
                volume.sharedProfile = profile;
                EditorUtility.SetDirty(volume);
            }
        }
    }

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

        // Bloom — 원본은 threshold 0.36 · intensity 2.78 이지만 <b>그대로 쓰면 화면이 탄다</b>(실측).
        //
        // 원본에서 그 값이 성립한 이유는 번질 대상이 <b>횃불 불꽃</b>이었기 때문이다. 우리 씬에서
        // 가장 밝은 것은 전리품·포탈·위험 지대의 <b>emissive greybox</b> 이고, 낮은 threshold 는
        // 그 큰 색면을 통째로 번지게 해 빨간 사각형 하나가 화면 절반을 태웠다. threshold 를
        // 올려 <b>정말 밝은 것만</b> 걸리게 하고 세기를 낮춘다 — 등불·포탈은 여전히 빛나되
        // 면이 아니라 점으로 번진다.
        Bloom bloom = EnsureOverride<Bloom>(profile);
        SetParam(bloom.threshold, 0.95f);
        SetParam(bloom.intensity, 1.1f);
        SetParam(bloom.scatter, 0.7f);
        SetParam(bloom.highQualityFiltering, true);

        Vignette vignette = EnsureOverride<Vignette>(profile);
        SetParam(vignette.smoothness, 0.171f);

        // Vignette — 화면 가장자리를 눌러 쿼터뷰의 시선을 가운데로 모은다. 원본보다 약하게
        // 잡는다 — 우리 화면은 이미 어둡고, 여기서 더 누르면 <b>구석의 적이 안 보인다.</b>
        SetParam(vignette.intensity, 0.26f);

        // ColorAdjustments — 살짝 푸른 필터가 태양의 황금빛과 대비를 만든다("차가운 그늘 ·
        // 따뜻한 빛").
        //
        // <b>노출이 최종 밝기를 지배한다.</b> ambient 와 태양을 1.5배씩 올리고도 화면이 그대로여서
        // 재 보니, 같은 실행에서 노출을 0.7 → 0.35 로 내려 <b>이득을 그대로 상쇄</b>하고 있었다
        // (2^−0.35 ≈ 0.78). ACES tonemapping 이 중간 밝기를 강하게 눌러 광원 세기만으로는
        // 잘 안 올라오므로, 밝기 조정은 이 값으로 한다.
        ColorAdjustments color = EnsureOverride<ColorAdjustments>(profile);
        SetParam(color.postExposure, 1.15f);
        SetParam(color.colorFilter, new Color(0.835445f, 0.825472f, 1f, 1f));

        // Tonemapping — ACES. 원본과 같고 기존 프로필과도 같다.
        Tonemapping tonemapping = EnsureOverride<Tonemapping>(profile);
        SetParam(tonemapping.mode, TonemappingMode.ACES);

        EditorUtility.SetDirty(profile);
        return profile;
    }

    static T EnsureOverride<T>(VolumeProfile profile) where T : VolumeComponent
    {
        if (profile.TryGet(out T existing))
            return existing;

        return profile.Add<T>(true);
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

            EnsureProp(root.transform, placement);
        }

        PruneChildren(root.transform, expected);
        ApplyGreyboxVisibility(stageRoot, plan);
        ApplyGreyboxMaterials(stageRoot);
        AssertBoundaryCovered(stageRoot, layout);

        return plan.Props.Count;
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
    static void EnsureProp(Transform parent, PropPlacement placement)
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
        ConfigureLights(instance);
        GameObjectUtility.SetStaticEditorFlags(instance, StaticEditorFlags.BatchingStatic);
    }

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
    /// </summary>
    static void ConfigureLights(GameObject instance)
    {
        foreach (Light light in instance.GetComponentsInChildren<Light>(true))
        {
            if (light.type != LightType.Point)
                continue;

            bool changed = false;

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

            if (changed)
                EditorUtility.SetDirty(light);
        }
    }

    const float LanternIntensity = 7f;
    const float LanternRange = 10f;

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
