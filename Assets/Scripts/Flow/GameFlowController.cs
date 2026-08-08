using System;
using UnityEngine;

/// <summary>
/// 타이틀 → 스테이지 3개(전투 · 증강 선택) → 엔딩/게임 오버 → 재시작 흐름을 담당하는
/// 상태 머신. GAME_DESIGN.md §3 의 루프와 대응하고, 상태 이름은 §12-2 가 D1 에 확정한
/// <see cref="GameState"/> 를 그대로 쓴다.
///
/// <para><b>씬을 갈아끼우지 않는다.</b> 화면 전환은 <see cref="State"/> 전이일 뿐이며,
/// 각 화면은 <see cref="StateChanged"/> 를 구독해 표시만 바꾼다. 판이 진행되는 동안
/// 전투 씬을 재로드하지 않는 것이 §8-2 의 요구이고(재시작 1초 이내 · 로딩 없음),
/// 스테이지 간 이동도 "화면 전환으로 처리한다"가 §4-3 의 결정이다. <b>단 타이틀에서
/// 전투로 들어갈 때 전투 씬을 한 번 올리는 것은 이 요구와 무관하다</b> — 그 로드는
/// <see cref="StateChanged"/> 를 구독하는 쪽이 처리하며 이 클래스는 알지 않는다.</para>
///
/// <para><b>전이는 전부 메서드 호출로만 일어난다.</b> 이 클래스는 시간을 재거나 입력을
/// 읽지 않는다. 지금은 <see cref="FlowPlaceholderUI"/> 의 버튼이 이 메서드들을 직접
/// 부른다. 전투가 붙으면 판정한 쪽이 부르면 되고(사망은 트랙 A, 웨이브 전멸은 B, 증강
/// 확정은 C), 트랙 사이를 직접 참조하지 않으려면 그때 §12-2 의 <c>GameEvents</c> 버스를
/// 만들어 이 메서드들에 이으면 된다 — <b>이 클래스는 그때도 바뀌지 않는다.</b></para>
///
/// <para>아직 없는 것: 전투 · 적 스폰 · 전리품 사전 배정 · 증강 적용. 흐름상 그것들이
/// 붙을 자리는 <see cref="GameState.Battle"/> 안이고, 이 클래스가 바뀌지 않아도
/// 된다.</para>
/// </summary>
public sealed class GameFlowController : MonoBehaviour
{
    /// <summary>
    /// <see cref="GameState.AugmentPick"/> 에 들어온 이유. <b>나가는 곳이 이것으로
    /// 갈린다</b> — §3 루프에서 증강 선택은 두 경로로 들어오고 각각 다른 곳으로 나간다.
    /// </summary>
    public enum AugmentPickReason
    {
        /// <summary>필드의 전리품을 주웠다(§5-1). 끝나면 <b>같은 스테이지</b>로 돌아간다.</summary>
        LootPickup,

        /// <summary>
        /// 스테이지를 클리어해 받는 확정 보상이다(§5-3). 끝나면 <b>다음 스테이지</b>로 간다.
        /// </summary>
        StageClearReward,
    }

    [Header("Run")]
    [SerializeField, Min(1)] int stageCount = 3;

    /// <summary>상태가 바뀔 때마다 새 상태와 함께 발행된다.</summary>
    public event Action<GameState> StateChanged;

    /// <summary>
    /// 스테이지가 <b>새로 시작</b>될 때 그 번호(1부터)와 함께 발행된다. 전리품을 줍고
    /// 증강 선택에서 돌아오는 것은 새 시작이 아니므로 발행되지 않는다.
    ///
    /// <para><b>§12-2 의 <c>GameEvents</c> 목록에는 이에 해당하는 이름이 없다.</b> 그런데
    /// §5-2 가 "스테이지 시작 시" 전리품을 사전 배정하라고 요구하므로 그 시점을 알리는
    /// 신호는 필요하다. 목록에 이름을 추가하는 것은 D1 인터페이스를 넓히는 일이라
    /// <b>팀 결정 전까지</b> 이 클래스의 자체 이벤트로 둔다.</para>
    /// </summary>
    public event Action<int> StageStarted;

    public GameState State { get; private set; } = GameState.Title;

    /// <summary>한 판의 전체 스테이지 수. §7-1 기준 3.</summary>
    public int StageCount => stageCount;

    /// <summary>진행 중인 스테이지 번호(1부터). 판이 시작되기 전에는 0.</summary>
    public int CurrentStage { get; private set; }

    /// <summary>현재 스테이지가 마지막인가. 클리어 시 엔딩으로 갈지 판단한다.</summary>
    public bool IsFinalStage => CurrentStage >= stageCount;

    /// <summary>
    /// 지금 열려 있는 증강 선택에 들어온 이유. <see cref="GameState.AugmentPick"/> 이
    /// 아닐 때의 값은 의미가 없다.
    /// </summary>
    public AugmentPickReason PendingAugmentReason { get; private set; }

    /// <summary>
    /// 끝난 판의 요약. <see cref="GameState.Ending"/>·<see cref="GameState.GameOver"/> 에
    /// 들어가는 순간 확정되며, 그 화면이 기록으로 표시한다(§4-5).
    /// </summary>
    public RunSummary Summary { get; private set; }

    float runStartedAt;

    // ---- 전이 --------------------------------------------------------------

    /// <summary>
    /// 타이틀 → 첫 스테이지. 캐릭터가 1종이라 선택 화면을 거치지 않는다(§4-2).
    ///
    /// <para><b>캐릭터가 2종이 되면 여기에 선택 단계가 끼어든다.</b> §12-2 가
    /// <see cref="GameState"/> 에서 <c>CharacterSelect</c> 를 뺐으므로 그때 상태를 하나
    /// 추가하게 되며, 흐름에서 손댈 곳은 이 메서드 하나다.</para>
    /// </summary>
    public void StartGame()
    {
        if (!RequireState(GameState.Title))
            return;

        BeginRun();
    }

    /// <summary>
    /// 전리품을 주웠다 → 증강 3택. 끝나면 같은 스테이지로 돌아온다.
    /// </summary>
    public void PickUpLoot()
    {
        if (!RequireState(GameState.Battle))
            return;

        EnterAugmentPick(AugmentPickReason.LootPickup);
    }

    /// <summary>
    /// 스테이지 클리어. 마지막 스테이지였다면 곧바로 엔딩으로 간다 — 마지막에는 클리어
    /// 보상 증강이 없기 때문이다(§5-3의 표: 스테이지 3의 클리어 보상 칸은 "— (엔딩)").
    /// 그 전이라면 클리어 보상 증강 선택으로 간다.
    /// </summary>
    public void ClearStage()
    {
        if (!RequireState(GameState.Battle))
            return;

        if (IsFinalStage)
        {
            EndRun(cleared: true);
            return;
        }

        EnterAugmentPick(AugmentPickReason.StageClearReward);
    }

    /// <summary>
    /// 증강 한 장을 확정했다. <see cref="PendingAugmentReason"/> 에 따라 같은 스테이지로
    /// 돌아가거나 다음 스테이지로 넘어간다.
    ///
    /// <para><b>스킵이 없다</b>(§4-4) — 그래서 "고르지 않고 나가는" 전이가 없다.</para>
    /// </summary>
    public void ConfirmAugment()
    {
        if (!RequireState(GameState.AugmentPick))
            return;

        if (PendingAugmentReason == AugmentPickReason.StageClearReward)
        {
            BeginStage(CurrentStage + 1);
            return;
        }

        // 전리품으로 들어온 경우: 같은 스테이지를 이어서 한다. 새 스테이지가 아니므로
        // StageStarted 를 발행하지 않는다 — 발행하면 전리품을 주울 때마다 스폰이 다시
        // 배정된다(§5-2).
        Enter(GameState.Battle);
    }

    /// <summary>플레이어 사망 → 게임 오버.</summary>
    public void FailRun()
    {
        if (!RequireState(GameState.Battle))
            return;

        EndRun(cleared: false);
    }

    /// <summary>
    /// 결과 화면 → 새 판. 캐릭터 선택도 확인 팝업도 없이 곧바로 스테이지 1로 간다 —
    /// §8-2 가 "조작 1회"를 요구한다.
    /// </summary>
    public void Restart()
    {
        if (!RequireState(GameState.Ending, GameState.GameOver))
            return;

        BeginRun();
    }

    /// <summary>결과 화면 → 타이틀.</summary>
    public void ReturnToTitle()
    {
        if (!RequireState(GameState.Ending, GameState.GameOver))
            return;

        ResetRun();
        Enter(GameState.Title);
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    /// <summary>
    /// 디버그용으로 지정한 스테이지를 즉시 시작한다. 구역만 바꾸지 않고
    /// <see cref="StageStarted"/> 를 정상 발행해 적·보스 방·HUD도 같은 스테이지로 맞춘다.
    /// </summary>
    public bool DebugBeginStage(int stage)
    {
        if (State != GameState.Battle)
            return false;

        BeginStage(stage);
        return true;
    }
#endif

    // ---- 내부 --------------------------------------------------------------

    void BeginRun()
    {
        ResetRun();
        runStartedAt = Time.time;
        BeginStage(1);
    }

    /// <summary>
    /// 한 판의 진행 상태를 전부 지운다. 로그라이크라 판 사이에 남는 것이 없다(§8-1).
    ///
    /// <para><b>전투·증강이 붙으면 그 초기화도 여기에 모은다.</b> §8-2 가 재시작 시
    /// 초기화할 것으로 나열한 것은 오브젝트 풀 반환 · 스탯 리셋 · <b>증강·스킬 강화 목록
    /// 비우기</b> · 웨이브 카운터 0 · NavMeshAgent 재배치다. 전부 이 한 곳을 거쳐야
    /// 재시작이 1초 안에 끝난다 — 씬을 다시 로드하는 방식으로 초기화하면 그 요구를 못
    /// 지킨다.</para>
    /// </summary>
    void ResetRun()
    {
        CurrentStage = 0;
        Summary = default;
    }

    void BeginStage(int stage)
    {
        CurrentStage = Mathf.Clamp(stage, 1, stageCount);
        Enter(GameState.Battle);
        StageStarted?.Invoke(CurrentStage);
    }

    void EnterAugmentPick(AugmentPickReason reason)
    {
        PendingAugmentReason = reason;
        Enter(GameState.AugmentPick);
    }

    /// <summary>
    /// 판을 끝내고 요약을 확정한다. 엔딩과 게임 오버는 같은 화면의 두 헤더이므로(§4-5)
    /// 여기서 함께 처리한다.
    /// </summary>
    void EndRun(bool cleared)
    {
        Summary = new RunSummary(
            cleared: cleared,
            reachedStage: CurrentStage,
            stageCount: stageCount,
            elapsedSeconds: Time.time - runStartedAt);
        Enter(cleared ? GameState.Ending : GameState.GameOver);
    }

    void Enter(GameState next)
    {
        if (State == next)
            return;

        State = next;
        StateChanged?.Invoke(State);
    }

    /// <summary>
    /// 현재 상태가 허용 목록에 있는지 확인한다. 없으면 경고만 남기고 전이를 무시한다 —
    /// 잘못 연결된 버튼 하나가 게임을 죽이는 것보다 낫고, 경고가 남아 있으면 배선
    /// 실수를 바로 찾을 수 있다.
    ///
    /// <para>전투가 붙으면 전이를 부르는 쪽이 트랙마다 달라지므로(§12-2) 순서가 어긋난
    /// 호출이 실제로 생길 수 있다 — 예: 사망 판정과 마지막 적 처치가 같은 프레임에
    /// 겹치는 경우. 그때 먼저 도착한 쪽이 이기고 나중 것은 여기서 무시된다.</para>
    /// </summary>
    bool RequireState(params GameState[] allowed)
    {
        if (Array.IndexOf(allowed, State) >= 0)
            return true;

        Debug.LogWarning(
            $"[GameFlow] {State} 상태에서는 이 전이를 할 수 없습니다. " +
            $"(허용: {string.Join(", ", allowed)})",
            this);
        return false;
    }
}
