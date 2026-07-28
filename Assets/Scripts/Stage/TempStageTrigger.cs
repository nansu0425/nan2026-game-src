using UnityEngine;

/// <summary>
/// 필드에 놓아 두고 <b>플레이어가 밟으면 게임 흐름을 한 칸 움직이는</b> 임시 오브젝트.
/// 전리품 · 스테이지 이동 포탈 · 위험 지대 셋을 한 컴포넌트로 처리한다.
///
/// <para><b>전부 임시다.</b> 본 게임에서는 이것들이 각각 다른 것으로 대체된다 —
/// 전리품은 <b>몬스터가 죽으며 떨구고</b>(GAME_DESIGN.md §5-2 의 사전 배정),
/// 스테이지 클리어는 <b>마지막 웨이브 전멸</b>로 판정하며(§4-3), 사망은 적의 공격으로
/// 일어난다. 지금은 적도 전투도 없으므로 그 자리를 필드 오브젝트가 대신 채운다.
/// 그때가 오면 이 파일과 씬의 오브젝트를 지우면 된다.</para>
///
/// <para><b>왜 버튼이 아니라 필드 오브젝트인가</b> — 화면에 상시 떠 있는 버튼 패널은
/// 전투 화면을 가리는 데다, 무엇보다 §5-1 이 정한 전리품의 성격("필드에 떨어진 것을
/// 밟으면 즉시 증강 3택")을 검증하지 못한다. 걸어가서 밟아야 <b>맵이 그 흐름을 담을 수
/// 있는지</b>가 드러난다.</para>
/// </summary>
public sealed class TempStageTrigger : MonoBehaviour
{
    public enum TriggerKind
    {
        /// <summary>밟으면 증강 3택. 끝나면 <b>같은 스테이지</b>로 돌아온다(§5-3).</summary>
        Loot,

        /// <summary>
        /// 밟으면 스테이지 클리어. 마지막 스테이지가 아니면 클리어 보상 증강을 거쳐 다음
        /// 구역으로, 마지막이면 곧바로 엔딩으로 간다 — 그 분기는
        /// <see cref="GameFlowController.ClearStage"/> 가 이미 갖고 있다.
        /// </summary>
        StageClear,

        /// <summary>밟으면 사망. 게임 오버 화면을 걸어서 확인하기 위한 자리다.</summary>
        Hazard,
    }

    [SerializeField] TriggerKind kind = TriggerKind.Loot;
    [SerializeField] GameFlowController flow;

    [Tooltip("먹으면 사라지는 겉모습. 전리품에만 쓴다.")]
    [SerializeField] GameObject visual;

    /// <summary>
    /// 잠긴 채로 시작할 것인가. <see cref="TriggerKind.StageClear"/> 출구에 쓴다 —
    /// GAME_DESIGN.md §4-3 이 <b>"배치된 적 전멸 = 클리어"</b> 로 정하므로, 출구는
    /// 전멸 전에는 발동하면 안 된다. 잠금을 푸는 것은
    /// <see cref="PlacedEnemyManager"/> 의 전멸 판정이다.
    /// </summary>
    [Tooltip("잠긴 채로 시작한다. 적 전멸이 Unlock() 을 부를 때까지 발동하지 않는다")]
    [SerializeField] bool startsLocked;

    [Tooltip("잠금이 풀렸을 때만 켜지는 겉모습. 출구가 열렸다는 표시다")]
    [SerializeField] GameObject unlockedVisual;

    /// <summary>한 번 발동하면 잠근다. 새 판·새 스테이지가 시작될 때 풀린다.</summary>
    bool consumed;

    /// <summary>아직 열리지 않았는가. <see cref="startsLocked"/> 가 아니면 늘 false.</summary>
    bool locked;

    public TriggerKind Kind => kind;
    public bool Consumed => consumed;

    /// <summary>지금 잠겨 있는가. 자동 검증이 게이트 상태를 확인할 수 있게 열어 둔다.</summary>
    public bool Locked => locked;

    void OnEnable()
    {
        if (flow != null)
            flow.StageStarted += OnStageStarted;

        Rearm();
    }

    void OnDisable()
    {
        if (flow != null)
            flow.StageStarted -= OnStageStarted;
    }

    /// <summary>
    /// 스테이지가 새로 시작되면 되살아난다. 어느 스테이지인지 따지지 않는 이유는,
    /// 자기 구역이 아닌 스테이지가 시작돼 되살아나도 해가 없고(그 구역은 꺼져 있다)
    /// 대신 <b>재시작이 저절로 처리되기</b> 때문이다 — 판을 다시 시작하면 스테이지 1이
    /// 새로 시작되므로 먹었던 전리품이 전부 돌아온다(§8-2 의 "증강·진행 초기화").
    /// </summary>
    void OnStageStarted(int stage) => Rearm();

    public void Rearm()
    {
        consumed = false;
        if (visual != null)
            visual.SetActive(true);

        locked = startsLocked;
        if (unlockedVisual != null)
            unlockedVisual.SetActive(!locked);
    }

    /// <summary>
    /// 잠금을 푼다 — 적 전멸이 부른다. 이미 열려 있으면 아무 일도 하지 않으므로
    /// 중복 호출이 안전하다.
    /// </summary>
    public void Unlock()
    {
        if (!locked)
            return;

        locked = false;
        if (unlockedVisual != null)
            unlockedVisual.SetActive(true);
    }

    void OnTriggerEnter(Collider other) => TryFire(other);

    // 되살아난 순간 이미 겹쳐 있는 경우(재시작 직후 등)를 Enter 만으로는 잡지 못한다.
    void OnTriggerStay(Collider other) => TryFire(other);

    void TryFire(Collider other)
    {
        if (consumed || locked || flow == null)
            return;

        // 전투 중일 때만 반응한다. 증강 선택 중이거나 결과 화면에서 밟히는 것을
        // 흐름이 경고로 거절하므로, 여기서 미리 걸러 경고를 만들지 않는다.
        if (flow.State != GameState.Battle)
            return;

        if (other.GetComponentInParent<WebGLTestPlayerController>() == null)
            return;

        consumed = true;

        switch (kind)
        {
            case TriggerKind.Loot:
                if (visual != null)
                    visual.SetActive(false);
                flow.PickUpLoot();
                break;

            case TriggerKind.StageClear:
                flow.ClearStage();
                break;

            case TriggerKind.Hazard:
                flow.FailRun();
                break;
        }
    }

    /// <summary>
    /// 런타임 스폰이 참조를 채워 넣는 통로 — 적이 죽으며 전리품(§5-2 사전 배정)을
    /// 떨굴 때 <see cref="PlacedEnemyManager"/> 가 프리팹 인스턴스에 부른다. 프리팹은
    /// 씬의 흐름을 미리 알 수 없으므로 스폰하는 쪽이 주입한다.
    /// </summary>
    public void RuntimeAssign(GameFlowController flowController)
    {
        flow = flowController;
    }

#if UNITY_EDITOR
    /// <summary>에디터 셋업 스크립트가 참조를 채워 넣는 통로.</summary>
    public void EditorAssign(
        TriggerKind triggerKind,
        GameFlowController flowController,
        GameObject visualObject,
        bool locksUntilCleared = false,
        GameObject unlockedVisualObject = null)
    {
        kind = triggerKind;
        flow = flowController;
        visual = visualObject;
        startsLocked = locksUntilCleared;
        unlockedVisual = unlockedVisualObject;
    }
#endif
}
