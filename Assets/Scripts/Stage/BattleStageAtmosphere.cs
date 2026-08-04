using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 스테이지가 바뀔 때 <b>안개 색과 카메라 배경색</b>을 그 구역에 맞게 갈아 끼운다.
/// 실외 구역은 지금까지 쓰던 어두운 청록을 그대로 쓰고, 실내 구역
/// (<c>BattleStageLayouts.Layout.Indoor</c>)은 <b>검정</b>을 쓴다.
///
/// <para><b>왜 런타임에 바꾸는가.</b> 세 구역이 <b>한 씬에 나란히</b> 있는데
/// (<see cref="BattleStageAreas"/>) <c>RenderSettings</c> 와 카메라 배경은 씬에 하나뿐이라,
/// "3번만 검정"을 에디터 값으로는 만들 수가 없다. 구역을 켜고 끄는 시점이 곧 분위기를
/// 바꿀 시점이므로 같은 이벤트에 붙였다.</para>
///
/// <para><b>흐름이 아니라 구역에 붙는다.</b> 처음에는 <see cref="GameFlowController"/> 의
/// <c>StageStarted</c> 를 구독했는데, <see cref="BattleStageAreas.ActivateStage"/> 를 직접
/// 부르는 경로에서는 흐름이 1인 채 구역만 3으로 바뀌어 <b>실내 구역인데 실외 색</b>이
/// 그대로 남았다(2026-08-04 실제 빌드에서 관측 — HUD 는 "스테이지 1/3"인데 적 28마리인
/// 3번 구역이 떠 있었다). 안개·배경은 "판이 몇 번째인가"가 아니라 <b>"지금 어느 구역이
/// 보이는가"</b>로 정해지므로 <see cref="BattleStageAreas.StageActivated"/> 가 옳은 신호다.</para>
///
/// <para><b>왜 검정이어야 하는가.</b> 실내는 지면을 경계 폴리곤 모양으로만 깔아
/// <b>벽 밖에 아무것도 없다.</b> 그 빈 자리에 보이는 것이 카메라 배경색이고, 그 색이
/// 청록이면 벽 너머가 "어두운 하늘"로 읽혀 실내가 되지 않는다. 안개도 같은 이유다 —
/// 색이 검정이어야 멀리 있는 것이 어둠에 잠긴다.</para>
///
/// <para><b>배경을 검게 칠하는 것만으로는 부족하다 — <c>lift</c> 가 그 검정을 다시
/// 들어올린다.</b> 컬러 그레이딩의 <c>LiftGammaGain</c> 은 셰이더에서
/// <c>color * gain + lift</c> 로 <b>더해지므로</b> 입력이 0이어도 결과가 0이 아니다.
/// 실외에서 쓰는 값(<c>(1, 1, 1.03, 0.01)</c>)은 계산하면 linear 0.038 의 푸른 offset 이라,
/// 화면에서는 <b>어두운 청보라</b>로 나타난다 — 실제 빌드에서 "벽 밖이 이질적인 배경색"으로
/// 보인 것이 이것이었다(2026-08-04). 그 값은 실외에서 <b>그늘의 형태를 살리려고</b> 일부러
/// 넣은 것이므로 지우지 않고, 실내에서만 중립으로 돌린다.</para>
///
/// <para>실내는 등불이 촘촘해 그늘을 들어올릴 이유가 없다. 오히려 들어올리면 <b>있어야 할
/// 어둠</b>이 사라진다.</para>
///
/// <para><b>맵을 몰라도 동작한다.</b> <see cref="areas"/> 가 비어 있으면 <c>Start</c> 에서
/// 1번 구역 기준으로 한 번 맞추고 그대로 있는다 — <see cref="BattleStageAreas"/> 가
/// 같은 규칙을 쓰는 것과 맞춘 것이다.</para>
/// </summary>
public sealed class BattleStageAtmosphere : MonoBehaviour
{
    [Header("Stage Areas (optional)")]
    [Tooltip("비워 두면 시작 구역 기준으로 한 번만 맞춘다.")]
    [SerializeField] BattleStageAreas areas;

    [Header("Targets")]
    [SerializeField] Camera targetCamera;
    [SerializeField] Volume volume;

    [Header("Values")]
    [Tooltip("실내로 다룰 구역 번호(1부터). 0이면 실내 구역이 없다.")]
    [SerializeField] int indoorStage;
    [SerializeField] Color outdoorColor = new(0.172f, 0.221f, 0.226f, 1f);
    [SerializeField] Color indoorColor = Color.black;

    [Tooltip("실외 구역의 LiftGammaGain.lift. 생성 시 Volume 프로파일에서 읽어 온다.")]
    [SerializeField] Vector4 outdoorLift = new(1f, 1f, 1f, 0f);

    [Tooltip("실내 구역의 lift. 중립(1,1,1,0)이라야 검정이 검정으로 남는다.")]
    [SerializeField] Vector4 indoorLift = new(1f, 1f, 1f, 0f);

    /// <summary>마지막으로 적용한 구역 번호. 아직 아무것도 적용하지 않았으면 0.</summary>
    public int AppliedStage { get; private set; }

    void OnEnable()
    {
        if (areas != null)
            areas.StageActivated += Apply;
    }

    void OnDisable()
    {
        if (areas != null)
            areas.StageActivated -= Apply;
    }

    /// <summary>
    /// <b>Awake 가 아니라 Start 다.</b> <see cref="BattleStageAreas"/> 는 자기 <c>Awake</c>
    /// 에서 1번 구역을 켜는데, 그 시점에 이 컴포넌트가 아직 구독하지 않았을 수 있다
    /// (같은 오브젝트라도 <c>Awake</c>/<c>OnEnable</c> 순서는 보장되지 않는다). <c>Start</c>
    /// 는 모든 <c>Awake</c> 뒤이므로 <b>놓친 첫 전환을 여기서 따라잡는다.</b>
    /// </summary>
    void Start() =>
        Apply(areas != null && areas.ActiveStage > 0 ? areas.ActiveStage : 1);

    /// <summary>
    /// <paramref name="stage"/> 번 구역의 분위기를 대입한다.
    ///
    /// <para><b>안개와 배경을 같은 색으로 둔다.</b> 배경은 "무한히 먼 곳"이고 안개는
    /// "먼 것이 수렴하는 색"이라, 둘이 다르면 가장 먼 물체와 배경 사이에 <b>색이 어긋난
    /// 띠</b>가 생긴다(<c>BattleStageDressing.ApplyAtmosphere</c> 가 실외에서 같은 이유로
    /// 배경을 안개 색으로 칠한다).</para>
    /// </summary>
    public void Apply(int stage)
    {
        bool indoor = stage == indoorStage;
        Color color = indoor ? indoorColor : outdoorColor;

        RenderSettings.fogColor = color;
        if (targetCamera != null)
            targetCamera.backgroundColor = color;

        ApplyLift(indoor);

        AppliedStage = stage;
    }

    /// <summary>
    /// 컬러 그레이딩의 <c>lift</c> 를 구역에 맞게 바꾼다.
    ///
    /// <para><b>런타임에서만 만진다.</b> <see cref="Volume.profile"/> 은 처음 읽는 순간
    /// 프로파일 <b>에셋의 복사본</b>을 만들어 그 뒤로는 복사본을 쓴다. 런타임에는 그것이
    /// 정확히 원하는 동작이지만(에셋이 더러워지지 않는다), 에디터에서 같은 프로퍼티를
    /// 건드리면 씬이 <b>에셋 대신 복사본을 참조한 채로 저장</b>될 수 있다. 그래서
    /// 재생 중이 아니면 아무것도 하지 않는다 — 에디터에서 보는 값은 프로파일 에셋 그대로다.
    /// </para>
    /// </summary>
    void ApplyLift(bool indoor)
    {
        if (!Application.isPlaying || volume == null)
            return;

        if (volume.profile != null &&
            volume.profile.TryGet(out LiftGammaGain liftGammaGain))
        {
            liftGammaGain.lift.value = indoor ? indoorLift : outdoorLift;
        }
    }

#if UNITY_EDITOR
    /// <summary>
    /// 에디터 셋업 스크립트가 참조와 값을 채워 넣는 통로. 같은 값을 다시 대입해도
    /// 직렬화 결과가 같으므로 재실행이 diff 를 만들지 않는다(ASSET_PIPELINE.md 규칙 18 ①).
    /// </summary>
    public void EditorAssign(
        BattleStageAreas stageAreas,
        Camera camera,
        Volume globalVolume,
        int indoorStageIndex,
        Color outdoor,
        Color indoor,
        Vector4 outdoorLiftValue,
        Vector4 indoorLiftValue)
    {
        areas = stageAreas;
        targetCamera = camera;
        volume = globalVolume;
        indoorStage = indoorStageIndex;
        outdoorColor = outdoor;
        indoorColor = indoor;
        outdoorLift = outdoorLiftValue;
        indoorLift = indoorLiftValue;
    }
#endif
}
