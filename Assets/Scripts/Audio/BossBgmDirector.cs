using UnityEngine;

/// <summary>
/// 보스 홀이 봉쇄되는 순간 배경 음악을 보스곡으로 갈아타고, 판이 끝나면 되돌린다.
/// <see cref="BgmPlayer"/> 와 같은 오브젝트에 얹는다.
///
/// <para><b>왜 <see cref="BgmPlayer"/> 안에 넣지 않는가</b> — 그쪽은 "곡 하나를 2D 로
/// 루프시키는" 재생 장치이고 게임의 흐름을 알지 않는다. 어느 순간에 어떤 곡으로 갈아탈지는
/// 연출 규칙이라 여기에 둔다.</para>
///
/// <para><b>전환 시점은 <see cref="BossHallLockdown.LockedDown"/> 이다</b> — 문이 올라오기
/// 시작하고 주황 불이 죽고 여섯 화로가 소울파이어로 바뀌는 그 순간이다. 보스가 실제로
/// 일어서는 것은 그로부터 <c>BossHallEncounter.spawnDelaySeconds</c>(0.8초) 뒤인데, 음악은
/// 보스가 아니라 <b>방이 바뀌는 것</b>에 맞춘다.</para>
///
/// <para><b>이 클래스가 존재하는 진짜 이유는 정지 처리다.</b> 화면 전환의 대부분은
/// <c>LoadSceneMode.Single</c> 이라 씬이 통째로 갈리면서 음악도 함께 사라진다(일시정지
/// 메뉴의 재시작·타이틀로, 결과 화면의 타이틀로). <b>그러나 결과 화면의 "다시 시작"은
/// 씬을 다시 로드하지 않는다</b> — §8-2 가 재시작 1초를 요구해서 제자리 초기화다
/// (<c>GameFlowController.Restart</c> → <c>BeginRun</c>). 그 경로에서 아무도 음악을 멈추지
/// 않으면 <b>보스곡이 스테이지 1 로 그대로 넘어간다.</b></para>
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BgmPlayer))]
public sealed class BossBgmDirector : MonoBehaviour
{
    [Header("보스곡")]
    [Tooltip("보스 홀이 봉쇄되는 순간부터 재생할 곡")]
    [SerializeField] AudioClip bossClip;

    [Tooltip("보스곡 음량. 보스 패턴 효과음이 묻히지 않도록 낮게 둔다")]
    [Range(0f, 1f)]
    [SerializeField] float bossVolume = 0.22f;

    [Tooltip("보스곡이 무음에서 올라오는 시간(초)")]
    [SerializeField, Min(0f)] float bossFadeInSeconds = 1.5f;

    [Tooltip("갈아탈 때 이전 곡을 내리는 시간(초). 0 이면 뚝 끊긴다")]
    [SerializeField, Min(0f)] float previousFadeOutSeconds = 1.2f;

    [Header("보스곡 루프 구간")]
    [Tooltip("인트로가 끝나고 되풀이를 시작할 지점(초)")]
    [SerializeField, Min(0f)] float bossLoopStartSeconds = 48.671f;

    [Tooltip("여기에 닿으면 루프 시작으로 돌아간다(초)")]
    [SerializeField, Min(0f)] float bossLoopEndSeconds = 259.763f;

    [Header("판 종료")]
    [Tooltip("엔딩·게임 오버로 갈 때 음악을 내리는 시간(초)")]
    [SerializeField, Min(0f)] float runEndFadeOutSeconds = 1.5f;

    BgmPlayer player;
    GameFlowController flow;
    BossHallLockdown lockdown;
    BossHallEncounter encounter;

    /// <summary>씬에 원래 배선돼 있던 곡과 그 음량 — 되돌릴 때 쓴다.</summary>
    AudioClip defaultClip;
    float defaultVolume;
    float defaultFadeInSeconds;

    /// <summary>판이 끝나 음악을 내렸는가. 다음 스테이지 시작 때 다시 켤지를 이걸로 가른다.</summary>
    bool stoppedForRunEnd;

    void Awake()
    {
        player = GetComponent<BgmPlayer>();

        // 씬에 맞춰 둔 값을 그대로 보존한다. 여기서 상수로 다시 적으면 귀로 맞춘 음량이
        // 이 스크립트를 붙이는 순간 날아간다.
        defaultClip = player.CurrentClip;
        defaultVolume = player.CurrentVolume;
        defaultFadeInSeconds = player.CurrentFadeInSeconds;

        flow = FindFirstObjectByType<GameFlowController>();

        // 봉쇄는 플레이어가 문턱을 밟을 때까지 꺼져 있을 수 있으므로 비활성도 찾는다.
        lockdown = FindFirstObjectByType<BossHallLockdown>(FindObjectsInactive.Include);
        encounter = FindFirstObjectByType<BossHallEncounter>(FindObjectsInactive.Include);
    }

    void OnEnable()
    {
        if (lockdown != null)
            lockdown.LockedDown += OnLockedDown;
        if (encounter != null)
            encounter.BossDefeated += OnBossDefeated;

        if (flow != null)
        {
            flow.StateChanged += OnStateChanged;
            flow.StageStarted += OnStageStarted;
        }
    }

    void OnDisable()
    {
        if (lockdown != null)
            lockdown.LockedDown -= OnLockedDown;
        if (encounter != null)
            encounter.BossDefeated -= OnBossDefeated;

        if (flow != null)
        {
            flow.StateChanged -= OnStateChanged;
            flow.StageStarted -= OnStageStarted;
        }
    }

    void OnLockedDown()
    {
        if (bossClip == null || player == null)
            return;

        if (player.CurrentClip == bossClip && !stoppedForRunEnd)
            return;

        stoppedForRunEnd = false;

        // 전투곡을 내린 뒤 올린다. 곧바로 대입하면 이전 곡이 뚝 끊겨서, 방이 바뀌는
        // 연출이 "소리가 사라진 사고"처럼 들린다(2026-08-09 실기동에서 확인).
        player.SwitchTo(
            bossClip,
            bossVolume,
            bossFadeInSeconds,
            previousFadeOutSeconds,
            bossLoopStartSeconds,
            bossLoopEndSeconds);
    }

    void OnBossDefeated()
    {
        if (player == null || defaultClip == null || stoppedForRunEnd)
            return;

        if (player.CurrentClip == defaultClip)
            return;

        player.SwitchTo(
            defaultClip,
            defaultVolume,
            defaultFadeInSeconds,
            previousFadeOutSeconds,
            0f,
            0f);
    }

    /// <summary>
    /// 새 스테이지가 시작됐다 → 원래 곡으로 되돌린다. 재시작이 씬을 다시 로드하지 않으므로
    /// 이 신호가 "보스곡을 물리는" 유일한 지점이다.
    ///
    /// <para>이미 원래 곡이 돌고 있으면 아무것도 하지 않는다 — 스테이지 2·3 으로 넘어갈
    /// 때마다 곡을 처음으로 되감으면 안 된다. 전리품 증강(<c>AugmentPick</c> → <c>Battle</c>)은
    /// <c>StageStarted</c> 를 발행하지 않으므로 여기에 걸리지 않는다.</para>
    /// </summary>
    void OnStageStarted(int stage)
    {
        if (player == null || defaultClip == null)
            return;

        if (player.CurrentClip == defaultClip && !stoppedForRunEnd)
            return;

        stoppedForRunEnd = false;

        // 보스곡이 돌고 있는 중에 스테이지가 바뀌는 경우(디버그 스테이지 점프 등)도
        // 뚝 끊기지 않게 같은 경로로 되돌린다. 판이 끝나 이미 내려가 있으면
        // SwitchTo 가 곧바로 새 곡을 올린다.
        player.SwitchTo(
            defaultClip,
            defaultVolume,
            defaultFadeInSeconds,
            previousFadeOutSeconds,
            0f,
            0f);
    }

    void OnStateChanged(GameState state)
    {
        if (state != GameState.Ending &&
            state != GameState.GameOver &&
            state != GameState.Title)
        {
            return;
        }

        if (player == null || stoppedForRunEnd)
            return;

        stoppedForRunEnd = true;
        player.FadeOutAndStop(runEndFadeOutSeconds);
    }

#if UNITY_EDITOR
    /// <summary>
    /// 인스펙터에서 음량을 끌면 재생 중에도 곧바로 반영한다. 지금 어느 곡이 돌고 있는지에
    /// 따라 보스곡 음량과 원래 곡 음량 중 맞는 쪽을 밀어 준다.
    /// </summary>
    void OnValidate()
    {
        bossVolume = Mathf.Clamp01(bossVolume);
        if (player == null || !Application.isPlaying || stoppedForRunEnd)
            return;

        if (bossClip != null && player.CurrentClip == bossClip)
            player.SetVolume(bossVolume);
    }

    /// <summary>에디터 셋업 스크립트가 참조를 채워 넣는 통로.</summary>
    public void EditorAssign(AudioClip clip, float loopStart, float loopEnd)
    {
        bossClip = clip;
        bossLoopStartSeconds = loopStart;
        bossLoopEndSeconds = loopEnd;
    }
#endif
}
