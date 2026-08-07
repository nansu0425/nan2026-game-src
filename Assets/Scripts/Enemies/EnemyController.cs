using System;
using UnityEngine;

public enum EnemyCrowdControlMode
{
    Interrupt,
    Freeze,
}

/// <summary>
/// 적 한 마리의 행동. 가벼운 enum 상태 머신(대기 → 추격 → 공격 → 사망)으로,
/// <see cref="EnemyDefinition"/> 의 수치를 읽어 움직인다 — 적 종류(§6-3)는 클래스가
/// 아니라 데이터로 갈린다는 것이 이 구조의 전제다.
///
/// <para><b>추격형(Chaser)·사격형(Shooter)이 구현돼 있다.</b> 두 유형의 차이는
/// <b>사거리(<see cref="EnemyDefinition.attackRange"/>)와 타격의 전달 방식</b>
/// (<see cref="DeliverAttack"/> — 근접 즉시 판정 vs 투사체 발사)뿐이고, 접근·자리
/// 잡기·공격 커밋·사망·풀 반환 골격은 공유한다. 돌진형이 붙을 자리는
/// <see cref="UpdateChase"/>/<see cref="UpdateAttack"/> 의 archetype 분기다.</para>
///
/// <para><b>이동은 <see cref="IEnemyMover"/> 만 본다.</b> NavMesh 를 쓰는지(§6-5·§14-2)는
/// 이 클래스가 알지 않는다 — 같은 GameObject 에 붙은 Mover 구현체를 Awake 에서 찾는다.</para>
/// </summary>
[RequireComponent(typeof(EnemyHealth))]
public sealed class EnemyController : MonoBehaviour, IPoolable,
    ICrowdControlReceiver
{
    enum State
    {
        /// <summary>
        /// 제자리 대기 — 대상이 인식 반경(<see cref="EnemyDefinition.aggroRange"/>)
        /// 안에 들어오면 추격으로 전이한다. 사전 배치 방식(2026-07-28 결정)의 시작
        /// 상태다.
        /// </summary>
        Idle,

        /// <summary>대상을 향해 이동 중.</summary>
        Chase,

        /// <summary>사거리 안 — 멈춰서 주기적으로 때린다.</summary>
        Attack,

        /// <summary>
        /// 돌진 예비 동작 — 제자리에서 겨누며 지면에 경로를 그린다. <b>이 시간이 곧
        /// 플레이어가 읽고 비킬 시간</b>이므로 중간에 끊기지 않는다(§6-3).
        /// </summary>
        ChargeWindup,

        /// <summary>
        /// 직선 돌진 중. <b>여기서는 절대 <see cref="FaceTarget"/> 을 부르지 않는다</b> —
        /// 방향은 예비 동작이 끝난 순간의 스냅샷이 전부다.
        /// </summary>
        Charging,

        /// <summary>돌진 후딜 — 무방비. 플레이어의 반격 창이다.</summary>
        ChargeRecover,

        /// <summary>지하에서 등장하는 동안 이동·공격·피격이 잠긴 상태.</summary>
        Spawning,

        /// <summary>죽었다. 풀로 돌아가기를 기다린다.</summary>
        Dead,
    }

    [SerializeField] EnemyDefinition definition;

    [Tooltip("공격 중 대상을 바라보는 회전 속도(도/초). 사격형에서는 이것이 곧 " +
             "명중률이다 — 화살이 바라보는 방향으로 나가므로(FireProjectile), 값이 " +
             "낮을수록 옆으로 도는 플레이어를 놓친다. 참고: 7m 거리에서 플레이어의 " +
             "각속도는 달리기 49°/s · 걷기 25°/s 이므로, 이 값이 그보다 충분히 크면 " +
             "옆걸음으로는 조준을 벗어나지 못한다")]
    [SerializeField, Min(0f)] float attackFacingTurnSpeed = 540f;

    [Tooltip("멈춰 설 거리를 공격 사거리의 몇 배로 잡는가. 1보다 작아야 도착과 동시에 " +
             "사거리 안에 들어온다 — 1이면 경계에 서서 조금만 밀려도 사거리를 벗어난다")]
    [SerializeField, Range(0.5f, 1f)] float approachDistanceRatio = 0.85f;

    [Tooltip("공격 모션이 시작된 뒤 조준을 고정할지. <b>사격형에 켠다</b> — 발사 " +
             "직전까지 몸이 계속 돌면 조준이 플레이어를 따라다녀 옆으로 빠져도 " +
             "맞는다. 고정하면 '겨눈 곳으로 쏜다'가 되어, 사격형이 여럿일 때 그 " +
             "사이를 파고들 여지가 생긴다. 근접형은 꺼 둔다 — 휘두르는 동안 " +
             "놓치기 시작하면 교전 템포(2026-07-28 조정)가 무너진다")]
    [SerializeField] bool lockFacingDuringAttack;

    [Tooltip("사망 클립이 끝난 뒤 시체가 추가로 남는 시간(초). 사라지는 순간이 클립 " +
             "끝과 정확히 겹치면 뚝 끊겨 보인다")]
    [SerializeField, Min(0f)] float deathLingerSeconds = 0.3f;

    [Tooltip("피격 경직을 피격 클립 길이의 몇 배로 잡는가. 1 이면 클립이 끝날 때까지 " +
             "멈춘다. 기본값 0.85 는 컨트롤러의 복귀 전이가 시작되는 지점과 맞춰 둔 " +
             "것으로, 경직이 풀리는 순간과 모션이 빠지는 순간이 겹쳐 이어져 보인다")]
    [SerializeField, Range(0f, 1f)] float hitStunClipRatio = 0.85f;

    [Tooltip("경직이 풀린 뒤 <b>다시 경직되지 않는</b> 시간(초). 이 값이 곧 포이즈다 — " +
             "0 으로 두면 플레이어가 계속 때려서 적을 영구히 무력화할 수 있다. 피격 " +
             "클립이 0.53~0.87초이므로, 0.8 이면 아무리 두들겨 맞아도 적은 시간의 " +
             "절반 이상을 자유롭게 쓴다")]
    [SerializeField, Min(0f)] float poiseRecoverySeconds = 0.8f;

    [Tooltip("자리를 잡은 뒤 첫 타격까지의 대기 — 공격 주기에 대한 비율. 플레이어가 " +
             "반응(회피)할 틈이되, 길면 적이 우물쭈물해 보인다")]
    [SerializeField, Range(0f, 1f)] float firstAttackDelayRatio = 0.25f;

    [Tooltip("돌진 예비 동작이 끝나기 <b>몇 초 전에 조준을 멈출지</b>. 이 시간 동안 " +
             "장판이 그 자리에 얼어붙고, 플레이어는 <b>어디로 오는지 확정된 것을 보고</b> " +
             "비킬 수 있다.\n\n" +
             "조준 자체를 느리게 하는 방법도 있지만 그러면 적이 굼떠 보이고 어디를 " +
             "노리는지도 흐려진다. 끝까지 빠르게 따라붙되 <b>마지막에 딱 멈추는</b> " +
             "편이 읽기 쉽다 — 멈추는 순간이 곧 '지금 비켜라'는 신호가 된다.\n\n" +
             "예비 시간(chargeWindupSeconds)보다 크면 예비 내내 조준하지 않는다")]
    [SerializeField, Min(0f)] float chargeAimFreezeSeconds = 0.3f;

    [Header("돌진 경로 표시 (Charger — 디버그가 아니라 게임의 일부)")]
    [Tooltip("보스 예고 장판(F2 스타일)과 통일된 경고색.")]
    [SerializeField] Color chargeTelegraphColor =
        new(0.78f, 0.12f, 0.08f, 0.95f);

    [Header("PIE attack hitbox debug")]
    [SerializeField] bool showAttackHitbox = true;
    [SerializeField] Color attackHitboxColor =
        new(1f, 0.18f, 0.08f, 1f);

    /// <summary>
    /// 죽는 <b>순간</b> 1회 발행 — 전리품 드롭(§5-2 — <see cref="EnemyLootHolder.HasLoot"/>
    /// 확인)·웨이브 카운트·점수처럼 <b>즉시</b> 일어나야 하는 일이 여기 붙는다.
    ///
    /// <para><see cref="Despawned"/> 와 나눈 이유 — 사망 연출이 붙으면서 "죽었다"와
    /// "회수해도 된다" 사이에 클립 길이만큼 시간이 생겼다. 하나의 이벤트로 겸하면
    /// 전리품과 웨이브 카운트까지 1초 늦거나, 반대로 시체가 연출 중에 회수된다.</para>
    /// </summary>
    public event Action<EnemyController> Died;

    /// <summary>
    /// 사망 연출이 끝나 <b>풀로 돌려보내도 되는</b> 시점에 1회 발행. 풀 반환 전용이다.
    /// </summary>
    public event Action<EnemyController> Despawned;

    /// <summary>
    /// 대기 중이던 적이 <b>플레이어를 인식해 추격을 시작하는 순간</b> 1회 발행.
    /// 어그로 포효(발견 발성)가 여기 붙는다. <see cref="State.Idle"/> → 추격 전이에서만
    /// 나가므로, 이미 쫓는 중에는 다시 울지 않는다.
    /// </summary>
    public event Action<EnemyController> Aggroed;

    /// <summary>
    /// 근접 공격 <b>모션이 시작될 때</b> 발행. 타격이 아니라 휘두르기 시작이다 —
    /// 스윙 소리가 맞는 순간에 나면 회피할 시간이 없다.
    /// </summary>
    public event Action<EnemyController> AttackStarted;

    /// <summary>화살이 떠나는 순간 발행(사격형).</summary>
    public event Action<EnemyController> ProjectileFired;

    /// <summary>돌진 예비 동작에 들어갈 때 발행(돌진형).</summary>
    public event Action<EnemyController> ChargeWindupStarted;

    /// <summary>
    /// 예비가 끝나고 <b>실제 돌진(질주)이 시작되는 순간</b> 발행(돌진형). 팔 휘젓는
    /// 소리가 여기 붙는다 — 예비의 포효(<see cref="ChargeWindupStarted"/>)와는 다른
    /// 시점이다.
    /// </summary>
    public event Action<EnemyController> ChargeStarted;

    /// <summary>돌진이 대상에 적중한 순간 발행(돌진형). 빗나가면 안 나간다.</summary>
    public event Action<EnemyController> ChargeHit;

    public EnemyDefinition Definition => definition;
    public EnemyHealth Health { get; private set; }
    public bool IsCrowdControlStunned =>
        Time.time < crowdControlStunUntil;
    public Transform CrowdControlTransform => transform;
    public float CrowdControlStunRemaining =>
        Mathf.Max(0f, crowdControlStunUntil - Time.time);
    public int CrowdControlStunAppliedCount =>
        crowdControlStunAppliedCount;
    public bool IsMovementSlowed => Time.time < movementSlowUntil;
    public float MovementSlowRemaining =>
        Mathf.Max(0f, movementSlowUntil - Time.time);
    public float MovementSlowPercent => IsMovementSlowed
        ? 1f - movementSpeedMultiplier
        : 0f;
    public bool IsAttackSpeedSlowed => Time.time < attackSpeedSlowUntil;
    public float AttackSpeedSlowRemaining =>
        Mathf.Max(0f, attackSpeedSlowUntil - Time.time);
    public float AttackSpeedSlowPercent => IsAttackSpeedSlowed
        ? 1f - attackSpeedMultiplier
        : 0f;
    public bool HasTemporaryTarget => temporaryTargetOwner != null;
    public bool IsSpawning => state == State.Spawning;
    public Collider[] CachedColliders
    {
        get
        {
            ResolveComponents();
            return cachedColliders;
        }
    }
    public Renderer[] CachedRenderers
    {
        get
        {
            ResolveComponents();
            return cachedRenderers;
        }
    }

    /// <summary>
    /// 지금 <b>교전 중인</b>(추격·공격) 대상. 대기 중이거나 살아 있지 않으면
    /// <c>null</c> — <see cref="EnemySeparation"/> 이 이 값의 유무로 포위 슬롯을
    /// 배정하므로, 아직 어그로가 끌리지 않은 적이 자리를 점유하면 안 된다.
    /// </summary>
    public Transform Target =>
        state == State.Chase || state == State.Attack ? target : null;

    bool componentsResolved;
    IEnemyMover mover;
    EnemyAnimator enemyAnimator;
    Collider bodyCollider;
    Collider[] cachedColliders = Array.Empty<Collider>();
    Renderer[] cachedRenderers = Array.Empty<Renderer>();
    Transform target;
    IDamageable targetDamageable;
    Transform primaryTarget;
    IDamageable primaryTargetDamageable;
    UnityEngine.Object temporaryTargetOwner;
    State state = State.Dead;
    float nextAttackAt;
    float movementSlowUntil;
    float movementSpeedMultiplier = 1f;
    float attackSpeedSlowUntil;
    float attackSpeedMultiplier = 1f;

    /// <summary>공격 Animation Event 가 아직 실제 판정을 전달해야 하는가.</summary>
    bool attackImpactPending;

    /// <summary>
    /// 공격 모션이 재생 중이다 — 트리거부터 클립이 끝날 때까지. <b>타격이 나간
    /// 뒤에도 끝까지 참이다</b>: 화살이 떠난 순간 고정을 풀면, 쏘는 자세를 유지한
    /// 채로 몸만 돌아가는 그림이 된다.
    /// </summary>
    bool IsAttackMotionPlaying => Time.time < attackRecoverAt;

    /// <summary>휘두르기가 끝나는 시각. 이 전에는 추격으로 복귀하지 않는다(공격 커밋).</summary>
    float attackRecoverAt;

    /// <summary>사망 연출이 끝나 <see cref="Despawned"/> 를 발행할 시각.</summary>
    float despawnAt = float.MaxValue;

    /// <summary>
    /// 다시 경직될 수 있는 가장 이른 시각(포이즈). 경직이 <b>끝나는</b> 시각에서부터
    /// <see cref="poiseRecoverySeconds"/> 뒤로 잡으므로, 경직과 경직 사이에 적이
    /// 반드시 그만큼의 자유 시간을 얻는다 — 연타로 영구히 묶이지 않는 근거다.
    /// </summary>
    float nextDamageReactionAt;

    /// <summary>피격 경직이 풀리는 시각.</summary>
    float hitStunUntil;

    /// <summary>
    /// 경직이 <b>끝나는 순간</b>을 한 번만 처리하기 위한 표시. 추격 중에 경직됐다면
    /// 멈춰 세운 이동을 다시 켜 줘야 하는데, 그 복귀를 매 프레임 부르면 안 된다.
    /// </summary>
    bool hitStunActive;

    bool IsHitStunned => Time.time < hitStunUntil;
    float crowdControlStunUntil;
    bool crowdControlStunActive;
    bool crowdControlPreservesState;
    float crowdControlStartedAt;
    int crowdControlStunAppliedCount;
    Transform spawnVisualRoot;
    Vector3 spawnVisualBaseLocalPosition;
    float spawnStartedAt;
    float spawnEndsAt;
    float spawnDepth;
    float spawnEndDepth;

    CombatArcDebugRenderer attackDebugRenderer;

    // ---- 돌진(Charger) -----------------------------------------------------

    /// <summary>
    /// 예비 동작이 끝나는 순간 얼어붙는 진행 방향. <b>이후 갱신되지 않는 것이
    /// 이 유형의 전부다</b> — 유도하는 순간 옆으로 비키는 것이 대응이 아니게 되고,
    /// 예비 동작·후딜이 전부 무의미해진다.
    /// </summary>
    Vector3 chargeDirection;

    /// <summary>돌진을 시작한 자리. 여기서부터 잰 거리로 종료를 판정한다.</summary>
    Vector3 chargeStartPosition;

    /// <summary>
    /// 직전 프레임의 위치. 충돌 판정을 <b>점</b>이 아니라 <b>이번 프레임에 지나온
    /// 선분</b>으로 하기 위해 남긴다 — 초속 12m 면 프레임 사이를 건너뛴다.
    /// </summary>
    Vector3 chargePreviousPosition;

    float chargeWindupEndsAt;
    float chargeRecoverEndsAt;

    /// <summary>
    /// 거리로 종료를 못 재는 경우의 안전장치. 벽에 정면으로 박히면 <b>이동 거리가
    /// 영영 늘지 않아</b> 돌진이 끝나지 않는다.
    /// </summary>
    float chargeTimeoutAt;

    /// <summary>이번 돌진에서 이미 때렸는가. <b>한 번의 돌진에 데미지는 1회.</b></summary>
    bool chargeHitApplied;

    /// <summary>다음 돌진이 가능해지는 시각(쿨다운).</summary>
    float nextChargeAt;

    ChargePathTelegraph chargeTelegraph;

    /// <summary>
    /// 이동 거리로 재는 종료 판정이 실패했을 때 시간으로 끊기까지의 여유 배수.
    /// 1 보다 커야 정상적인 돌진이 벽 판정에 먼저 걸리지 않는다.
    /// </summary>
    const float ChargeTimeoutMultiplier = 1.5f;

    /// <summary>
    /// 사거리 판정에 쓰는 여유 배수. 사거리 경계에서 추격↔공격이 매 프레임 튀지 않게
    /// 나갈 때는 이 배수를 곱한 거리를 쓴다(히스테리시스).
    /// </summary>
    const float AttackRangeExitMultiplier = 1.35f;

    /// <summary>
    /// 근접 공격을 커밋하기 전에 대상을 향해야 하는 최대 각도(도). 이보다 많이
    /// 틀어져 있으면 <see cref="FaceTarget"/> 으로 <b>돌면서 기다렸다가</b>, 정면에
    /// 들어오면 그때 휘두른다 — 즉시 스냅해서 "휙 돌아 때리는" 인상을 없앤다. 부채꼴
    /// 반각(<see cref="EnemyDefinition.attackArcDegrees"/> 의 절반, 기본 55°)보다
    /// 작아야 스윙이 대상을 확실히 담는다.
    /// </summary>
    const float MeleeCommitAngle = 15f;

    /// <summary>
    /// 공격 중일 때의 회피 우선순위. 낮을수록 남들이 비켜 준다 — <b>자리를 잡고 때리는
    /// 적은 그 자리의 주인이다.</b>
    /// </summary>
    const int AttackingAvoidancePriority = 10;

    /// <summary>추격 중일 때. 공격 중인 적보다 잘 비켜서 빈 자리로 돌아간다.</summary>
    const int ChasingAvoidancePriority = 60;

    /// <summary>시체. 산 적에게 자리를 전부 내준다.</summary>
    const int DeadAvoidancePriority = 99;

    void Awake()
    {
        ResolveComponents();
    }

    /// <summary>
    /// 이웃 컴포넌트를 붙잡는다. <b><see cref="Awake"/> 만으로는 부족하다</b> —
    /// <see cref="PlacedEnemyManager"/> 는 스테이지 루트가 켜지는 <b>그 프레임</b>에
    /// <see cref="Initialize"/> 를 부르는데, 그때 이 컴포넌트의 <c>Awake</c> 가 아직
    /// 돌지 않았을 수 있다. 매니저는 켜지는 계층의 <b>위쪽</b>에 있어서 그쪽
    /// <c>OnEnable</c> 이 먼저 오기 때문이다.
    ///
    /// <para>실제로 스테이지 3 의 적 15마리가 이 순서에 걸려
    /// <c>Health.ResetHealth</c> 에서 <c>NullReferenceException</c> 을 냈고, 예외가
    /// <c>SetActive</c> 경계를 넘어 <c>BattleStageAreas</c> 로 보고되는 바람에 증상이
    /// "구역 전환이 깨진다"로 보였다(2026-07-29).</para>
    ///
    /// <para>두 번 불려도 안전하다 — <see cref="componentsResolved"/> 로 한 번만 돈다.
    /// 이 가드가 없으면 <see cref="EnemyHealth.Died"/> 를 이중 구독해 사망 처리가 두 번
    /// 일어난다.</para>
    /// </summary>
    void ResolveComponents()
    {
        if (componentsResolved)
            return;

        componentsResolved = true;

        // Cache the enemy's authored hierarchy before runtime-only health bars,
        // hit feedback, or freeze shells are attached. Combat skills and VFX
        // can then reuse these arrays without scanning the hierarchy on hit.
        cachedColliders = GetComponentsInChildren<Collider>(true);
        cachedRenderers = GetComponentsInChildren<Renderer>(true);

        Health = GetComponent<EnemyHealth>();
        Health.Died += OnDied;
        Health.Damaged += OnDamaged;
        if (!TryGetComponent<EnemyHealthBar>(out _))
            gameObject.AddComponent<EnemyHealthBar>();

        // 플래시·히트스톱. 자세를 건드리지 않으므로 공격 중에도 나가며, 그래서
        // 피격 모션을 생략하는 창(OnDamaged)에서도 "맞았다"가 보인다.
        if (!TryGetComponent<EnemyHitFeedback>(out _))
            gameObject.AddComponent<EnemyHitFeedback>();

        // 효과음. 여기서 붙이므로 위 이벤트들의 구독이 <b>이 Awake 안에서</b>
        // 끝난다 — 첫 프레임의 공격도 놓치지 않는다.
        if (!TryGetComponent<EnemyAudio>(out _))
            gameObject.AddComponent<EnemyAudio>();

        // 없어도 동작한다 — 캡슐 placeholder(대조군)는 애니메이션이 없다.
        enemyAnimator = GetComponent<EnemyAnimator>();

        bodyCollider = GetComponent<Collider>();

        mover = GetComponent<IEnemyMover>();
        if (mover == null)
        {
            Debug.LogError(
                "[Enemy] IEnemyMover 구현체가 없습니다. " +
                "NavMeshEnemyMover 를 함께 붙이세요.",
                this);
        }
    }

    public Collider GetActiveBodyCollider()
    {
        ResolveComponents();
        if (IsActiveBodyCollider(bodyCollider))
            return bodyCollider;

        foreach (Collider candidate in cachedColliders)
        {
            if (IsActiveBodyCollider(candidate))
                return candidate;
        }
        return null;
    }

    static bool IsActiveBodyCollider(Collider candidate)
    {
        return
            candidate != null &&
            candidate.enabled &&
            !candidate.isTrigger &&
            candidate.gameObject.activeInHierarchy;
    }

    /// <summary>
    /// 스테이지 시작 시 매니저가 호출한다. 대상은 씬 검색이 아니라 주입으로 받는다 —
    /// 매니저만 대상을 알면 되고, 적이 씬 구조를 뒤지지 않는다.
    ///
    /// <para><b>주입 즉시 쫓지 않는다.</b> 대기 상태로 시작해 대상이 인식 반경
    /// (<see cref="EnemyDefinition.aggroRange"/>) 안에 들어와야 추격으로 전이한다 —
    /// 사전 배치 방식(2026-07-28 결정)에서 교전 시작 시점은 플레이어의 접근이 정한다.</para>
    /// </summary>
    public void Initialize(Transform chaseTarget)
    {
        // 매니저가 스테이지 루트를 켜는 그 프레임에 부를 수 있다 — 그때는 Awake 가
        // 아직 돌지 않았을 수 있으므로 여기서 보장한다.
        ResolveComponents();

        if (definition == null)
        {
            Debug.LogError("[Enemy] EnemyDefinition 이 비어 있습니다.", this);
            return;
        }

        primaryTarget = chaseTarget;
        primaryTargetDamageable = chaseTarget != null
            ? chaseTarget.GetComponentInParent<IDamageable>()
            : null;
        temporaryTargetOwner = null;
        target = primaryTarget;
        targetDamageable = primaryTargetDamageable;

        Health.ResetHealth(definition.maxHealth);
        mover?.SetPositionLocked(false);
        mover?.SetMoveSpeed(definition.moveSpeed);
        mover?.SetDesiredDistance(
            definition.attackRange * approachDistanceRatio);
        mover?.SetAvoidancePriority(ChasingAvoidancePriority);
        mover?.Warp(transform.position);
        enemyAnimator?.SetAttackInterval(definition.attackInterval);
        ClearCrowdControlStun(false);
        ClearMovementSlow();
        ClearAttackSpeedSlow();
        crowdControlStunAppliedCount = 0;
        state = State.Idle;
    }

    public bool TrySetTemporaryTarget(
        UnityEngine.Object targetOwner,
        Transform temporaryTarget,
        IDamageable temporaryDamageable = null)
    {
        ResolveComponents();
        if (targetOwner == null ||
            temporaryTarget == null ||
            state == State.Dead ||
            Health == null ||
            Health.IsDead)
        {
            return false;
        }

        if (temporaryTargetOwner != null &&
            temporaryTargetOwner != targetOwner)
        {
            return false;
        }

        if (temporaryTargetOwner == targetOwner && target == temporaryTarget)
            return true;

        bool wasIdle = state == State.Idle;
        temporaryTargetOwner = targetOwner;
        SetCombatTarget(
            temporaryTarget,
            temporaryDamageable ??
                temporaryTarget.GetComponentInParent<IDamageable>());
        ForceChaseCurrentTarget();
        if (wasIdle)
            Aggroed?.Invoke(this);
        return true;
    }

    public void ClearTemporaryTarget(UnityEngine.Object targetOwner)
    {
        if (targetOwner == null || temporaryTargetOwner != targetOwner)
            return;

        temporaryTargetOwner = null;
        SetCombatTarget(primaryTarget, primaryTargetDamageable);
        if (state != State.Dead)
            ForceChaseCurrentTarget();
    }

    void SetCombatTarget(Transform combatTarget, IDamageable damageable)
    {
        target = combatTarget;
        targetDamageable = damageable;
    }

    void ForceChaseCurrentTarget()
    {
        attackImpactPending = false;
        attackRecoverAt = 0f;
        if (state == State.ChargeWindup ||
            state == State.Charging ||
            state == State.ChargeRecover)
        {
            SetChargeBlockerExempt(false);
            mover?.StopCharging();
            enemyAnimator?.StopCharge();
            HideChargeTelegraph();
        }

        if (target == null)
        {
            mover?.StopMoving();
            state = State.Idle;
            return;
        }

        mover?.SetAvoidancePriority(ChasingAvoidancePriority);
        mover?.StartChasing(target);
        if (!IsCrowdControlStunned)
            mover?.ResumeMoving();
        state = State.Chase;
    }

    void Update()
    {
        // Dead 를 target 검사보다 먼저 본다. 사망 시 target 을 비우므로(시체가
        // EnemySeparation 의 포위 슬롯을 점유하지 않게 — CollectEngaged 가
        // Target != null 만 본다), 순서가 반대면 사망 타이머가 영영 돌지 않아
        // 적이 풀로 돌아오지 못한다.
        if (state == State.Dead)
        {
            UpdateDead();
            return;
        }

        UpdateMovementSlow();
        UpdateAttackSpeedSlow();

        if (state == State.Spawning)
        {
            UpdateSpawnEntrance();
            return;
        }

        // 타깃이 없어도 스턴 종료 처리는 반드시 탄다. 이 순서가 뒤집히면 풀에서
        // 대기하는 적에게 걸린 스턴의 Animator.speed 가 영구히 0으로 남는다.
        if (IsCrowdControlStunned)
        {
            HideAttackHitboxDebug();
            return;
        }

        if (crowdControlStunActive)
            ClearCrowdControlStun(true);

        if (target == null)
            return;

        // 실제 이동 속도를 로코모션 블렌드에 공급한다. 공격 중에도 계속 넣는다 —
        // 0 으로 내려가는 감쇠가 있어야 걷다 멈추는 전환이 부드럽다.
        enemyAnimator?.SetLocomotionSpeed(mover?.CurrentPlanarSpeed ?? 0f);

        // 피격 경직 — 맞는 동안은 이동도 공격도 없다. 이 창이 없으면 피격 클립이
        // 재생되는 내내 적이 계속 걸어오고 타이머가 차는 대로 휘둘러서, 모션만
        // 나오고 <b>맞았다는 사실이 행동에 전혀 반영되지 않는다.</b>
        if (IsHitStunned)
        {
            HideAttackHitboxDebug();
            return;
        }

        if (hitStunActive)
        {
            hitStunActive = false;

            // 공격 상태는 원래 멈춰 있는 것이 정상이므로 되살리지 않는다 —
            // 여기서 켜면 사거리 안에서 자리를 잡은 적이 다시 걷기 시작한다.
            // 돌진 후딜도 같다: 무방비로 서 있는 것이 그 상태의 정의다.
            if (state == State.Chase)
                mover?.ResumeMoving();
        }

        switch (state)
        {
            case State.Idle:
                UpdateIdle();
                break;
            case State.Chase:
                UpdateChase();
                break;
            case State.Attack:
                UpdateAttack();
                break;
            case State.ChargeWindup:
                UpdateChargeWindup();
                break;
            case State.Charging:
                UpdateCharging();
                break;
            case State.ChargeRecover:
                UpdateChargeRecover();
                break;
        }

        if (state != State.ChargeWindup)
            HideChargeTelegraph();

        if (state != State.Attack)
            HideAttackHitboxDebug();
    }

    public void BeginSpawnEntrance(float duration, float depth, float endDepth)
    {
        ResolveComponents();
        duration = Mathf.Max(0.05f, duration);
        spawnVisualRoot = enemyAnimator != null
            ? enemyAnimator.VisualRoot
            : null;
        if (spawnVisualRoot != null)
        {
            spawnVisualBaseLocalPosition = spawnVisualRoot.localPosition;
            spawnDepth = Mathf.Max(0f, depth);
            spawnEndDepth = Mathf.Clamp(endDepth, 0f, spawnDepth);
            spawnVisualRoot.localPosition = spawnVisualBaseLocalPosition -
                Vector3.up * spawnDepth;
        }

        attackImpactPending = false;
        mover?.StopMoving();
        mover?.SetPositionLocked(true);
        if (bodyCollider != null)
            bodyCollider.enabled = false;
        Health?.SetInvulnerable(true);
        enemyAnimator?.PlaySpawn(duration);
        spawnStartedAt = Time.time;
        spawnEndsAt = Time.time + duration;
        state = State.Spawning;
    }

    void UpdateSpawnEntrance()
    {
        float duration = Mathf.Max(0.0001f, spawnEndsAt - spawnStartedAt);
        float t = Mathf.Clamp01((Time.time - spawnStartedAt) / duration);
        t = t * t * (3f - 2f * t);
        if (spawnVisualRoot != null)
        {
            float currentDepth = Mathf.Lerp(spawnDepth, spawnEndDepth, t);
            spawnVisualRoot.localPosition = spawnVisualBaseLocalPosition -
                Vector3.up * currentDepth;
        }
        if (Time.time < spawnEndsAt)
            return;

        EndSpawnEntrance(true);
    }

    void EndSpawnEntrance(bool enterCombat)
    {
        if (spawnVisualRoot != null)
            spawnVisualRoot.localPosition = spawnVisualBaseLocalPosition;
        spawnVisualRoot = null;
        spawnStartedAt = 0f;
        spawnEndsAt = 0f;
        spawnDepth = 0f;
        spawnEndDepth = 0f;
        Health?.SetInvulnerable(false);
        if (bodyCollider != null)
            bodyCollider.enabled = true;
        mover?.SetPositionLocked(false);

        if (!enterCombat || target == null)
        {
            state = State.Idle;
            return;
        }

        enemyAnimator?.CompleteSpawn();
        ForceChaseCurrentTarget();
        Aggroed?.Invoke(this);
    }

    /// <summary>
    /// 대상이 인식 반경 안에 들어오면 추격을 시작한다. 평면 거리 비교뿐이라 배치된
    /// 수십 마리가 매 프레임 돌아도 싸다 — 시야(가림) 판정은 필요해질 때 붙인다.
    /// </summary>
    void UpdateIdle()
    {
        if (PlanarDistanceToTarget() > definition.aggroRange)
            return;

        BeginAggro();
    }

    /// <summary>
    /// 대기 → 추격 전이(어그로). <b>두 경로가 공유한다</b> — 인식 반경 진입
    /// (<see cref="UpdateIdle"/>)과 <b>피격</b>(<see cref="OnDamaged"/>). 어느 쪽이든
    /// 이 순간이 "플레이어를 인식한" 시점이므로 <see cref="Aggroed"/> 를 발행한다
    /// (발견 발성). 대상이 없으면(초기화 전) 아무 일도 하지 않는다.
    /// </summary>
    void BeginAggro()
    {
        if (target == null)
            return;

        mover?.StartChasing(target);
        state = State.Chase;
        Aggroed?.Invoke(this);
    }

    /// <summary>
    /// 사거리에 들어오면 <b>즉시 멈추고 때린다.</b> 자리 잡기(빈 각도 찾기)는 접근
    /// 중에만 한다 — <see cref="EnemySeparation"/> 의 슬롯 배정이 접근 방향을 이미
    /// 흩뜨려 놓고, 멈춘 적 주위는 에이전트 회피(공격 10/추격 60 우선순위)가 뒷줄을
    /// 돌려보낸다.
    ///
    /// <para>처음에는 자기 슬롯 각도에 올 때까지 공격을 미루는 게이트가 있었다
    /// (캡슐 시절 "앞줄이 굳어 뒤가 줄서는" 문제의 안전장치). 회피 전환 후에는
    /// 중복 장치가 됐고, 대가가 더 컸다 — <b>사거리 안인데도 옆으로 도는 적은
    /// 때리지 않으므로 위협이 없고, 포위만 빨라져 카이팅이 성립하지 않는다</b>
    /// (2026-07-28 플레이 확인으로 제거).</para>
    /// </summary>
    void UpdateChase()
    {
        // 돌진은 사거리 판정보다 먼저 본다 — 돌진 거리(7)가 근접 사거리(1.6)보다
        // 훨씬 머므로, 순서가 반대여도 결과는 같지만 "붙기 전에 건다"는 의도가
        // 코드에 남지 않는다.
        if (TryBeginChargeWindup())
            return;

        if (PlanarDistanceToTarget() > definition.attackRange)
            return;

        mover?.StopMoving();
        mover?.SetAvoidancePriority(AttackingAvoidancePriority);
        state = State.Attack;

        // 도착하자마자 즉시 때리지 않는다 — 첫 타격 전에 짧은 틈을 줘서
        // 플레이어가 반응(회피)할 수 있게 한다.
        nextAttackAt = Time.time +
            EffectiveAttackInterval * firstAttackDelayRatio;
    }

    void UpdateAttack()
    {
        // 조준 고정(사격형) — 공격 모션이 재생되는 <b>동안 내내</b> 겨눈 방향을
        // 유지한다. 이 창이 없으면 발사 직전까지 조준이 따라붙어 <b>옆으로 빠지는
        // 것으로는 절대 피할 수 없고</b>, 사격형이 여럿인 구역에 접근할 방법이
        // 사라진다. 화살이 떠난 뒤에도 클립이 끝날 때까지 유지하는 이유는
        // <see cref="IsAttackMotionPlaying"/> 참조.
        if (!lockFacingDuringAttack || !IsAttackMotionPlaying)
            FaceTarget();

        ShowAttackHitboxDebug();
        // 공격 커밋 — 휘두르기 시작했으면 끝날 때까지 움직이지 않는다. 대상이
        // 빠져나가도 모션을 마저 마치고(빗나감은 타격 시점의 거리 검사가 처리),
        // 그 다음에야 추격으로 복귀한다.
        if (IsAttackMotionPlaying)
            return;

        if (PlanarDistanceToTarget() >
            definition.attackRange * AttackRangeExitMultiplier)
        {
            mover?.ResumeMoving();
            mover?.SetAvoidancePriority(ChasingAvoidancePriority);
            state = State.Chase;
            return;
        }

        if (Time.time < nextAttackAt)
            return;

        // 근접 공격은 대상을 향해 충분히 <b>돈 뒤에야</b> 커밋한다 — 위의 FaceTarget 이
        // 대상 쪽으로 돌리는 동안 정면(±<see cref="MeleeCommitAngle"/>)에 들어올 때까지
        // 기다렸다가 휘두른다. 즉시 스냅은 "휙 돌아 때리는" 인상이라 뺐다. 이렇게 하면
        // "회전 후 공격"이 되고, 사거리 안·부채꼴 밖 대상도 돌아서 맞힌다. 사격형은
        // 제외 — 유한 회전(attackFacingTurnSpeed)이 명중률 손잡이라 따로 대기시키지
        // 않는다(원을 그리며 접근하는 회피가 사라지지 않게).
        if (UsesMeleeArc && AngleToTargetForward() > MeleeCommitAngle)
            return;

        nextAttackAt = Time.time + EffectiveAttackInterval;
        attackImpactPending = true;
        enemyAnimator?.PlayAttack();

        // 사격형도 여기를 지난다 — 이 이벤트는 "때린다"가 아니라 "공격 모션을
        // 시작했다"다. 구독자(EnemyAudio)가 유형을 보고 스윙인지 조준인지 가른다.
        AttackStarted?.Invoke(this);
        attackRecoverAt = Time.time +
            (enemyAnimator != null ? enemyAnimator.AttackDuration : 0f);

        // 실제 타격 시점은 공격 클립의 Animation Event 가 전달한다. Animator 나
        // 공격 클립이 없는 placeholder 만 기존처럼 즉시 판정한다.
        if (enemyAnimator == null ||
            !enemyAnimator.HasAnimator ||
            enemyAnimator.AttackDuration <= 0f)
        {
            NotifyAttackImpactAnimationEvent();
        }
    }

    // ---- 돌진 -------------------------------------------------------------

    /// <summary>
    /// 돌진을 걸 수 있으면 예비 동작으로 들어간다. 돌진형이 아니거나 쿨다운 중이면
    /// 아무 일도 없고, 그동안 이 적은 <b>추격형과 똑같이</b> 행동한다 — 쿨다운마다
    /// 굳어 서 있으면 코앞의 플레이어를 두고 3초를 버리게 된다.
    /// </summary>
    bool TryBeginChargeWindup()
    {
        if (definition.archetype != EnemyDefinition.Archetype.Charger)
            return false;

        if (Time.time < nextChargeAt)
            return false;

        if (PlanarDistanceToTarget() > definition.chargeTriggerRange)
            return false;

        mover?.StopMoving();
        mover?.SetAvoidancePriority(AttackingAvoidancePriority);

        chargeWindupEndsAt = Time.time + definition.chargeWindupSeconds;

        // ★ 예비 동작 + 돌진 전체를 "공격 모션 재생 중"으로 잡는다. 이 한 줄이
        // OnDamaged 의 "휘두르는 동안은 경직 없음" 을 그대로 재사용해 <b>돌진이
        // 연타에 끊기지 않는 것</b>을 보장한다 — 끊기면 예비 동작을 본 플레이어가
        // 비키는 대신 때려서 지우는 것이 정답이 되어 유형이 무의미해진다.
        // 후딜은 일부러 제외한다: 거기서 맞는 것이 반격 창의 보상이다.
        attackRecoverAt = chargeWindupEndsAt + ChargeDuration();

        enemyAnimator?.PlayChargeWindup(definition.chargeWindupSeconds);
        ChargeWindupStarted?.Invoke(this);
        state = State.ChargeWindup;
        return true;
    }

    /// <summary>
    /// 예비 동작. <b>여기서는 계속 겨눈다</b> — 플레이어가 읽고 비켜야 하는 대상이
    /// 바로 이 회전이며, 돌진이 시작되는 순간 그대로 얼어붙는다.
    /// </summary>
    void UpdateChargeWindup()
    {
        // ★ 마지막 chargeAimFreezeSeconds 동안은 조준을 놓는다 — 여기서 장판이
        // 멈추고, 그 멈춘 장판이 "이 선으로 온다"는 확정 신호가 된다. 발사 직전까지
        // 따라붙으면 옆으로 도는 것이 대응이 되지 못한다.
        if (Time.time < chargeWindupEndsAt - chargeAimFreezeSeconds)
            FaceTarget();

        ShowChargeTelegraph();

        if (Time.time < chargeWindupEndsAt)
            return;

        BeginCharging();
    }

    void BeginCharging()
    {
        Vector3 direction = transform.forward;
        direction.y = 0f;

        if (direction.sqrMagnitude <= 0.0001f)
        {
            // 방향이 없으면 돌진 자체가 성립하지 않는다. 후딜로 흘려보내
            // 상태가 끼이지 않게 한다.
            EndCharge();
            return;
        }

        chargeDirection = direction.normalized;
        chargeStartPosition = transform.position;
        chargePreviousPosition = transform.position;
        chargeHitApplied = false;
        chargeTimeoutAt = Time.time + ChargeDuration();

        SetChargeBlockerExempt(true);
        mover?.StartCharging(chargeDirection, definition.chargeSpeed);
        enemyAnimator?.PlayCharge();
        HideChargeTelegraph();
        ChargeStarted?.Invoke(this);
        state = State.Charging;
    }

    /// <summary>
    /// 돌진 중. <b>명중해도 멈추지 않는다</b>(2026-07-29 결정) — 맞은 자리에 서 버리면
    /// 적이 플레이어 코앞에서 후딜에 들어가, 피하지 못한 쪽이 오히려 때리기 쉬워진다.
    /// </summary>
    void UpdateCharging()
    {
        Vector3 previous = chargePreviousPosition;
        Vector3 current = transform.position;
        chargePreviousPosition = current;

        TryApplyChargeHit(previous, current);

        Vector3 travelled = current - chargeStartPosition;
        travelled.y = 0f;

        if (travelled.magnitude < definition.chargeDistance &&
            Time.time < chargeTimeoutAt)
        {
            return;
        }

        EndCharge();
    }

    /// <summary>
    /// 돌진 중에는 <b>플레이어를 밀어내지 않는다</b>(2026-07-29 결정).
    ///
    /// <para>밀리는 것 자체는 타격감이 되지만, 밀리는 방향·거리가 접근 각도와 프레임에
    /// 따라 매번 달라 <b>맞은 뒤 어디에 서 있을지 예측할 수 없고</b> 벽 쪽에서는 끼여
    /// 들어간다. 데미지는 우리 판정(<see cref="TryApplyChargeHit"/>)이 주므로 밀어내기는
    /// 없어도 된다.</para>
    ///
    /// <para>⚠ <b>미는 주체는 물리가 아니다.</b> Player × Enemy 레이어 충돌은 원래
    /// 꺼져 있고, 미는 것은 <c>PlayerEnemyBlocker</c> 다 — 겹침을 <b>플레이어를
    /// 물러나게 해서</b> 푸는 컴포넌트이며, 그래야 포위 대형이 통과 한 번에 무너지지
    /// 않는다. 그래서 <c>Physics.IgnoreCollision</c> 으로는 아무것도 바뀌지 않는다.</para>
    /// </summary>
    void SetChargeBlockerExempt(bool exempt) =>
        PlayerBlockerExemptions.Set(bodyCollider, exempt);

    void EndCharge()
    {
        SetChargeBlockerExempt(false);
        mover?.StopCharging();
        enemyAnimator?.StopCharge();

        chargeRecoverEndsAt = Time.time + definition.chargeRecoverSeconds;
        nextChargeAt = Time.time + definition.chargeCooldownSeconds;

        // 후딜부터는 경직이 걸린다 — 무방비란 곧 맞는다는 뜻이다.
        attackRecoverAt = Time.time;

        state = State.ChargeRecover;
    }

    void UpdateChargeRecover()
    {
        if (Time.time < chargeRecoverEndsAt)
            return;

        mover?.ResumeMoving();
        mover?.SetAvoidancePriority(ChasingAvoidancePriority);
        state = State.Chase;
    }

    /// <summary>
    /// 돌진 판정. 부채꼴(<see cref="IsTargetInsideAttackArc"/>)은 쓸 수 없다 —
    /// 그것은 <b>제자리에서 앞을 쓸는</b> 판정이고, 돌진은 <b>지나가며 스치는</b> 판정이다.
    ///
    /// <para>이번 프레임에 지나온 <b>선분</b>과의 거리로 잰다. 점(현재 위치)으로 재면
    /// 초속 12m 에서 프레임당 0.2m 씩 건너뛰므로, 낮은 프레임률에서 대상을 그냥
    /// 통과해 버린다.</para>
    /// </summary>
    void TryApplyChargeHit(Vector3 from, Vector3 to)
    {
        if (chargeHitApplied || target == null)
            return;

        float radius = definition.chargeWidth * 0.5f;
        if (PlanarDistanceToSegment(target.position, from, to) > radius)
            return;
        // 회피 중에는 접촉 자체가 빗나간 것이다. 아래 플래그와 이벤트를 건드리면
        // 피해는 없어도 돌진 충돌음이 나고, 이후 경로에서 다시 판정할 수도 없다.
        if (IsTargetInvulnerable())
            return;

        chargeHitApplied = true;
        targetDamageable?.TakeDamage(
            definition.attackDamage,
            new DamageInfo(gameObject, transform.position));

        ChargeHit?.Invoke(this);
    }

    /// <summary>
    /// 돌진이 <b>정상적으로</b> 걸리는 시간. 벽에 막혀 거리가 늘지 않는 경우를
    /// 끊는 시한으로도 쓴다.
    /// </summary>
    float ChargeDuration() =>
        definition.chargeDistance /
        Mathf.Max(0.01f, definition.chargeSpeed) * ChargeTimeoutMultiplier;

    public void NotifyAttackImpactAnimationEvent()
    {
        if (!attackImpactPending ||
            state != State.Attack ||
            IsCrowdControlStunned)
        {
            return;
        }

        attackImpactPending = false;
        DeliverAttack();
    }

    /// <summary>
    /// 근접 부채꼴 판정(<see cref="IsTargetInsideAttackArc"/>)으로 때리는 유형인가.
    /// 사격형은 투사체로 때리므로 부채꼴 자체가 없다.
    ///
    /// <para><b>타격 전달과 디버그 표시가 같은 값을 본다.</b> 둘이 갈라지면 화면에는
    /// 부채꼴이 그려지는데 실제 판정은 다른 경로로 도는 상태가 되어, 히트박스 디버그가
    /// 거짓말을 하게 된다.</para>
    ///
    /// <para><b>유형을 하나씩 세는 형태로 적는다</b>(<c>!= Shooter</c> 가 아니라).
    /// 부정형이면 유형이 늘어날 때마다 <b>아무도 결정하지 않은 채</b> 근접 부채꼴이
    /// 켜진다. 돌진형이 여기 포함되는 것은 판단의 결과다 — 돌진 쿨다운 중에는 근접
    /// 공격으로 싸우므로 부채꼴이 필요하다. <b>돌진 자체의 판정은 부채꼴이 아니라
    /// <see cref="TryApplyChargeHit"/> 의 선분 판정이다.</b></para>
    /// </summary>
    bool UsesMeleeArc =>
        definition != null &&
        (definition.archetype == EnemyDefinition.Archetype.Chaser ||
         definition.archetype == EnemyDefinition.Archetype.Charger);

    /// <summary>타격의 전달 — 유형이 갈리는 유일한 지점.</summary>
    void DeliverAttack()
    {
        if (UsesMeleeArc)
        {
            ApplyDamage();
            return;
        }

        FireProjectile();
    }

    /// <summary>
    /// <b>지금 바라보는 방향</b>으로 화살을 놓는다. 근접의 거리 재검사
    /// (<see cref="ApplyDamage"/>)에 해당하는 것이 사격형에는 없다 — 빗나감은
    /// 화살이 직진하는 동안 대상이 조준선을 벗어나는 것으로 판정된다
    /// (<see cref="EnemyProjectile"/> — 유도 없음).
    ///
    /// <para><b>대상 위치를 다시 계산하지 않는 것이 중요하다.</b> 그러면 몸은 아직
    /// 옆을 보는데 화살만 플레이어를 향해 나가, <b>석궁에서 비스듬히 튀어나오는
    /// 그림</b>이 된다. 조준(회전)이 곧 명중이 되게 묶어 두면
    /// <see cref="attackFacingTurnSpeed"/> 가 사격형의 명중률 손잡이가 된다 —
    /// 값이 낮을수록 옆으로 도는 플레이어를 놓친다.</para>
    /// </summary>
    void FireProjectile()
    {
        if (target == null)
            return;

        Vector3 muzzle = transform.position +
            Vector3.up * 1.2f + transform.forward * 0.4f;
        EnemyProjectile.Fire(
            definition.projectilePrefab,
            muzzle,
            muzzle + transform.forward,
            definition.projectileSpeed,
            definition.attackDamage,
            target,
            targetDamageable,
            gameObject);

        ProjectileFired?.Invoke(this);
    }

    /// <summary>
    /// 타격 시점에 거리를 다시 잰다 — 공격 커밋 동안은 추격 복귀가 없으므로, 휘두르는
    /// 사이 대상이 빠져나간 경우의 <b>빗나감</b>은 여기서 판정한다. 회피(대시)가
    /// 실제로 타격을 피할 수 있어야 §6-1 의 대시가 의미를 갖는다.
    /// </summary>
    void ApplyDamage()
    {
        // 근접 스윙 소리는 공격 동작이므로 그대로 두되, 회피 중에는 명중과
        // PlayerHealth.Damaged(피격 음성)의 발생을 모두 막는다.
        if (!IsTargetInsideAttackArc() || IsTargetInvulnerable())
        {
            return;
        }

        targetDamageable?.TakeDamage(
            definition.attackDamage,
            new DamageInfo(gameObject, transform.position));
    }

    bool IsTargetInvulnerable() =>
        targetDamageable is IDamageImmunity immunity &&
        immunity.IsInvulnerable;

    /// <summary>
    /// 살아남은 피격의 반응. <b>휘두르는 동안에는 재생하지 않는다</b>(2026-07-29 결정).
    ///
    /// <para>공격 커밋(<see cref="attackRecoverAt"/>)을 끊지 않기로 한 결정이다 —
    /// 끊게 하면 플레이어가 계속 때려서 적을 <b>영구히 무력화</b>할 수 있고, 그러면
    /// 교전이 성립하지 않는다. 대신 커밋 로직 자체는 손대지 않으므로 확정된 교전
    /// 수치(2026-07-28)를 재검증할 필요도 없다.</para>
    ///
    /// <para>막는 창을 <see cref="State.Attack"/> <b>전체</b>가 아니라 모션이 재생되는
    /// 동안으로 좁힌 이유 — 사거리 안에 서서 다음 휘두르기를 기다리는 시간이 공격
    /// 주기의 대부분이다. 상태 전체를 막으면 <b>코앞의 적이 대부분의 시간 동안
    /// 무반응</b>이 되어, 이 작업이 없애려던 증상이 그대로 남는다.</para>
    /// </summary>
    /// <summary>
    /// 데미지 없는 군중제어. 기사 기절은 현재 행동을 취소하고, 마법사 빙결은
    /// 현재 행동·공격 이벤트·애니메이션 진행도를 보존한 채 멈춘다.
    /// 같은 제어가 다시 들어오면 남은 시간보다 길 때만 연장한다.
    /// </summary>
    public bool ApplyMovementSlow(float slowPercent, float duration)
    {
        ResolveComponents();
        slowPercent = Mathf.Clamp(slowPercent, 0f, 0.95f);
        duration = Mathf.Max(0f, duration);
        if (slowPercent <= 0f ||
            duration <= 0f ||
            definition == null ||
            Health == null ||
            Health.IsDead ||
            state == State.Dead)
        {
            return false;
        }

        float nextMultiplier = 1f - slowPercent;
        if (!IsMovementSlowed)
            movementSpeedMultiplier = nextMultiplier;
        else
            movementSpeedMultiplier = Mathf.Min(
                movementSpeedMultiplier,
                nextMultiplier);

        movementSlowUntil = Mathf.Max(
            movementSlowUntil,
            Time.time + duration);
        ApplyMovementSpeedMultiplier();
        return true;
    }

    public bool ApplyAttackSpeedSlow(float slowPercent, float duration)
    {
        ResolveComponents();
        slowPercent = Mathf.Clamp(slowPercent, 0f, 0.9f);
        duration = Mathf.Max(0f, duration);
        if (slowPercent <= 0f ||
            duration <= 0f ||
            definition == null ||
            Health == null ||
            Health.IsDead ||
            state == State.Dead)
        {
            return false;
        }

        float previousMultiplier = IsAttackSpeedSlowed
            ? attackSpeedMultiplier
            : 1f;
        float nextMultiplier = Mathf.Min(
            previousMultiplier,
            1f - slowPercent);
        RescalePendingAttackTimes(previousMultiplier, nextMultiplier);
        attackSpeedMultiplier = nextMultiplier;
        attackSpeedSlowUntil = Mathf.Max(
            attackSpeedSlowUntil,
            Time.time + duration);
        ApplyAttackSpeedMultiplier();
        return true;
    }

    void UpdateMovementSlow()
    {
        if (movementSlowUntil <= 0f || IsMovementSlowed)
            return;

        ClearMovementSlow();
    }

    void ClearMovementSlow()
    {
        movementSlowUntil = 0f;
        movementSpeedMultiplier = 1f;
        ApplyMovementSpeedMultiplier();
    }

    void ApplyMovementSpeedMultiplier()
    {
        if (definition == null)
            return;

        mover?.SetMoveSpeed(
            Mathf.Max(0f, definition.moveSpeed) * movementSpeedMultiplier);
    }

    void UpdateAttackSpeedSlow()
    {
        if (attackSpeedSlowUntil <= 0f || IsAttackSpeedSlowed)
            return;

        ClearAttackSpeedSlow();
    }

    void ClearAttackSpeedSlow()
    {
        float previousMultiplier = attackSpeedMultiplier;
        attackSpeedSlowUntil = 0f;
        attackSpeedMultiplier = 1f;
        RescalePendingAttackTimes(previousMultiplier, attackSpeedMultiplier);
        ApplyAttackSpeedMultiplier();
    }

    void ApplyAttackSpeedMultiplier()
    {
        enemyAnimator?.SetAttackSpeedMultiplier(attackSpeedMultiplier);
    }

    void RescalePendingAttackTimes(
        float previousMultiplier,
        float nextMultiplier)
    {
        previousMultiplier = Mathf.Max(0.1f, previousMultiplier);
        nextMultiplier = Mathf.Max(0.1f, nextMultiplier);
        float scale = previousMultiplier / nextMultiplier;
        if (nextAttackAt > Time.time)
        {
            nextAttackAt = Time.time +
                (nextAttackAt - Time.time) * scale;
        }
        if (attackRecoverAt > Time.time)
        {
            attackRecoverAt = Time.time +
                (attackRecoverAt - Time.time) * scale;
        }
    }

    float EffectiveAttackInterval => definition != null
        ? Mathf.Max(0.1f, definition.attackInterval) /
          Mathf.Max(0.1f, attackSpeedMultiplier)
        : 0.1f;

    public bool ApplyCrowdControlStun(
        float duration,
        EnemyCrowdControlMode mode = EnemyCrowdControlMode.Interrupt)
    {
        ResolveComponents();
        duration = Mathf.Max(0f, duration);
        if (duration <= 0f ||
            Health == null ||
            Health.IsDead ||
            (state == State.Dead || state == State.Spawning))
        {
            return false;
        }

        bool wasStunned = IsCrowdControlStunned;
        bool preserveState =
            mode == EnemyCrowdControlMode.Freeze &&
            (!wasStunned || crowdControlPreservesState);

        if (!wasStunned)
        {
            crowdControlStartedAt = Time.time;
            crowdControlPreservesState = preserveState;
        }

        crowdControlStunUntil = Mathf.Max(
            crowdControlStunUntil,
            Time.time + duration);
        crowdControlStunActive = true;
        HideAttackHitboxDebug();

        if (!preserveState)
        {
            crowdControlPreservesState = false;
            CancelCombatForCrowdControl();
            nextAttackAt = Mathf.Max(
                nextAttackAt,
                crowdControlStunUntil + 0.1f);
        }
        else if (state == State.Charging)
        {
            // 얼어붙은 적이 플레이어를 계속 막거나 밀지 않게 한다. 해제할 때
            // 같은 방향의 돌진을 다시 이어 붙인다.
            SetChargeBlockerExempt(false);
        }

        mover?.SetPositionLocked(true);

        if (!wasStunned)
        {
            crowdControlStunAppliedCount++;
            enemyAnimator?.SetCrowdControlStunned(true);
        }

        return true;
    }

    void CancelCombatForCrowdControl()
    {
        // 이미 예약된 근접 타격·투사체 발사와 돌진을 모두 취소한다.
        attackImpactPending = false;
        attackRecoverAt = 0f;
        chargeWindupEndsAt = 0f;
        chargeRecoverEndsAt = 0f;
        chargeTimeoutAt = 0f;
        HideChargeTelegraph();
        SetChargeBlockerExempt(false);
        mover?.StopCharging();
        enemyAnimator?.StopCharge();
        enemyAnimator?.CancelCombatMotionForCrowdControl();

        state = target != null ? State.Chase : State.Idle;
        mover?.SetAvoidancePriority(ChasingAvoidancePriority);
    }

    void ClearCrowdControlStun(bool resumeMovement)
    {
        bool resumePreservedCharge =
            crowdControlPreservesState && state == State.Charging;
        if (crowdControlPreservesState)
            ShiftPreservedCombatTimers(Time.time - crowdControlStartedAt);

        crowdControlStunUntil = 0f;
        crowdControlStunActive = false;
        crowdControlPreservesState = false;
        crowdControlStartedAt = 0f;
        enemyAnimator?.SetCrowdControlStunned(false);
        mover?.SetPositionLocked(false);

        if (resumePreservedCharge)
        {
            chargePreviousPosition = transform.position;
            SetChargeBlockerExempt(true);
            mover?.StartCharging(chargeDirection, definition.chargeSpeed);
            enemyAnimator?.PlayCharge();
            return;
        }

        if (resumeMovement &&
            target != null &&
            state == State.Chase)
        {
            mover?.ResumeMoving();
        }
    }

    void ShiftPreservedCombatTimers(float pausedSeconds)
    {
        if (pausedSeconds <= 0f)
            return;

        switch (state)
        {
            case State.Attack:
                ShiftTimer(ref attackRecoverAt, pausedSeconds);
                ShiftTimer(ref nextAttackAt, pausedSeconds);
                break;
            case State.ChargeWindup:
                ShiftTimer(ref chargeWindupEndsAt, pausedSeconds);
                ShiftTimer(ref attackRecoverAt, pausedSeconds);
                break;
            case State.Charging:
                ShiftTimer(ref chargeTimeoutAt, pausedSeconds);
                ShiftTimer(ref attackRecoverAt, pausedSeconds);
                break;
            case State.ChargeRecover:
                ShiftTimer(ref chargeRecoverEndsAt, pausedSeconds);
                ShiftTimer(ref nextChargeAt, pausedSeconds);
                break;
        }
    }

    static void ShiftTimer(ref float timer, float seconds)
    {
        if (timer > 0f && timer < float.MaxValue)
            timer += seconds;
    }

    void OnDamaged(EnemyHealth _, DamageInfo info)
    {
        if (temporaryTargetOwner != null &&
            IsDamageFromPrimaryTarget(info.Instigator))
        {
            UnityEngine.Object consumedTargetOwner = temporaryTargetOwner;
            ClearTemporaryTarget(consumedTargetOwner);
        }

        // 어그로 범위 밖이어도 맞으면 즉시 추격을 건다 — 원거리·기습으로 때렸는데
        // 적이 가만히 서 있으면 이상하다. 대기 상태에서만 (이미 교전 중이면 무의미).
        // 경직 판정보다 먼저 — 경직이 쿨다운이거나 CC 중이어도 어그로는 걸려야 한다.
        if (state == State.Idle)
            BeginAggro();

        if (info.SuppressHitReaction)
            return;

        if (IsCrowdControlStunned)
            return;

        if (IsAttackMotionPlaying)
            return;

        if (Time.time < nextDamageReactionAt)
            return;

        float clipLength = enemyAnimator != null ? enemyAnimator.PlayDamage() : 0f;
        if (clipLength <= 0f)
        {
            // 재생할 피격 모션이 없다(캡슐 placeholder 등). 경직도 걸지 않는다 —
            // 아무 표현 없이 멈춰 서기만 하면 버그로 보인다.
            nextDamageReactionAt = Time.time + poiseRecoverySeconds;
            return;
        }

        hitStunUntil = Time.time + clipLength * hitStunClipRatio;
        hitStunActive = true;

        // ★ 포이즈는 경직이 <b>끝나는</b> 시각에서부터 잰다. 시작 시각에서 재면
        // 경직보다 짧은 회복 시간이 허용돼 다시 경직이 걸리고, 그 반복이 곧
        // 영구 무력화다.
        nextDamageReactionAt = hitStunUntil + poiseRecoverySeconds;

        // 경직이 풀리자마자 때리지 않는다 — 맞고 바로 반격하면 경직이 없던 것과
        // 같아 보인다.
        nextAttackAt = Mathf.Max(nextAttackAt, hitStunUntil);

        mover?.StopMoving();
    }

    bool IsDamageFromPrimaryTarget(GameObject instigator)
    {
        if (instigator == null || primaryTarget == null)
            return false;

        Transform instigatorTransform = instigator.transform;
        return instigatorTransform == primaryTarget ||
               instigatorTransform.IsChildOf(primaryTarget) ||
               primaryTarget.IsChildOf(instigatorTransform);
    }

    void OnDied(EnemyHealth _, DamageInfo info)
    {
        state = State.Dead;
        ClearCrowdControlStun(false);
        ClearMovementSlow();
        ClearAttackSpeedSlow();

        // 시체는 포위 슬롯을 점유하지 않고(EnemySeparation 은 Target 유무를 본다),
        // 예약된 타격도 무효다.
        target = null;
        targetDamageable = null;
        temporaryTargetOwner = null;
        attackImpactPending = false;

        mover?.SetPositionLocked(true);
        mover?.SetAvoidancePriority(DeadAvoidancePriority);

        // 예비 동작 중에 죽었으면 오지 않을 돌진의 경로가 지면에 남는다.
        HideChargeTelegraph();

        // 돌진 중에 죽으면 EndCharge 를 타지 않는다. 여기서 안 내리면 시체가
        // 영영 안 밀리는 콜라이더로 남는다.
        SetChargeBlockerExempt(false);

        // 시체는 때릴 수도 없고 플레이어를 막지도 않는다.
        if (bodyCollider != null)
            bodyCollider.enabled = false;

        // ① 즉시 — 전리품·웨이브 카운트가 여기 붙는다.
        Died?.Invoke(this);

        // ② 연출 후 — UpdateDead 가 시간이 되면 Despawned 를 발행한다.
        float clipLength = enemyAnimator != null ? enemyAnimator.PlayDeath() : 0f;
        despawnAt = Time.time + clipLength + deathLingerSeconds;
    }

    void UpdateDead()
    {
        if (Time.time < despawnAt)
            return;

        despawnAt = float.MaxValue; // 중복 발행 방지
        Despawned?.Invoke(this);
    }

    // ---- IPoolable ---------------------------------------------------------

    public void OnTakenFromPool()
    {
        // Initialize 와 같은 이유로 여기서도 보장한다 — 배치 복원은 이 호출이 먼저다.
        ResolveComponents();
        EndSpawnEntrance(false);

        // 실제 초기화는 Initialize 가 한다 — 풀은 대상을 모른다. 여기서는 죽으면서
        // 꺼 둔 것들만 되살린다.
        if (bodyCollider != null)
            bodyCollider.enabled = true;

        despawnAt = float.MaxValue;
        attackImpactPending = false;
        attackRecoverAt = 0f;
        nextDamageReactionAt = 0f;
        hitStunUntil = 0f;
        hitStunActive = false;
        crowdControlStunUntil = 0f;
        crowdControlStunActive = false;
        crowdControlPreservesState = false;
        crowdControlStartedAt = 0f;
        crowdControlStunAppliedCount = 0;
        movementSlowUntil = 0f;
        movementSpeedMultiplier = 1f;
        ApplyMovementSpeedMultiplier();
        attackSpeedSlowUntil = 0f;
        attackSpeedMultiplier = 1f;
        ApplyAttackSpeedMultiplier();
        enemyAnimator?.SetCrowdControlStunned(false);

        // 돌진 — 스테이지 재시작이 이 경로를 탄다. 쿨다운이 남아 있으면 부활한
        // 적이 첫 접근에서 돌진을 걸지 않고, 명중 표시가 남아 있으면 다음 돌진이
        // 통째로 무해해진다.
        nextChargeAt = 0f;
        chargeWindupEndsAt = 0f;
        chargeRecoverEndsAt = 0f;
        chargeTimeoutAt = 0f;
        chargeHitApplied = false;
        SetChargeBlockerExempt(false);
        HideChargeTelegraph();

        // Rebind 로 시체 포즈·Dead 파라미터를 지운다. 이게 없으면 부활한 적이 한
        // 프레임 죽은 자세로 서 있다.
        enemyAnimator?.ResetForPool();
    }

    public void OnReturnedToPool()
    {
        EndSpawnEntrance(false);
        ClearCrowdControlStun(false);
        ClearMovementSlow();
        ClearAttackSpeedSlow();
        target = null;
        targetDamageable = null;
        primaryTarget = null;
        primaryTargetDamageable = null;
        temporaryTargetOwner = null;
        state = State.Dead;
        despawnAt = float.MaxValue;
    }

    // ---- 유틸 --------------------------------------------------------------

    bool IsTargetInsideAttackArc()
    {
        if (target == null || definition == null)
            return false;

        Vector3 offset = target.position - transform.position;
        offset.y = 0f;
        float range = Mathf.Max(0.01f, definition.attackRange);
        if (offset.sqrMagnitude > range * range)
            return false;
        if (offset.sqrMagnitude <= 0.0001f)
            return true;

        float halfAngle = Mathf.Clamp(
            definition.attackArcDegrees,
            1f,
            360f) * 0.5f;
        return Vector3.Angle(
            transform.forward,
            offset.normalized) <= halfAngle;
    }

    void ShowAttackHitboxDebug()
    {
#if UNITY_EDITOR
        // UsesMeleeArc 가 definition null 도 함께 걸러 준다. 사격형에서 꺼지는 것이
        // 핵심이다 — 부채꼴을 그려 봐야 그 유형은 그 판정으로 때리지 않는다.
        if (!showAttackHitbox ||
            !UsesMeleeArc ||
            !CombatHitboxDebugSettings.ShowAllCombatHitboxes)
        {
            HideAttackHitboxDebug();
            return;
        }

        if (attackDebugRenderer == null)
        {
            attackDebugRenderer = CombatArcDebugRenderer.Create(
                transform,
                "EnemyAttackHitboxDebug");
        }

        attackDebugRenderer.Show(
            GetAttackDebugOrigin(),
            transform.forward,
            definition.attackRange,
            definition.attackArcDegrees,
            attackHitboxColor);
#endif
    }

    void HideAttackHitboxDebug()
    {
        attackDebugRenderer?.Hide();
    }

    /// <summary>
    /// 돌진 경로 표시. <b>디버그가 아니라 게임의 일부다</b> — 이것이 보이지 않으면
    /// 돌진은 피할 수 없는 공격이 되므로 <see cref="showAttackHitbox"/> 같은 스위치에
    /// 묶지 않는다.
    /// </summary>
    void ShowChargeTelegraph()
    {
        if (chargeTelegraph == null)
        {
            chargeTelegraph = ChargePathTelegraph.Create(
                transform,
                "EnemyChargeTelegraph");
        }

        float progress = definition.chargeWindupSeconds <= 0f
            ? 1f
            : 1f - Mathf.Clamp01(
                (chargeWindupEndsAt - Time.time) /
                definition.chargeWindupSeconds);

        chargeTelegraph.Show(
            GetAttackDebugOrigin(),
            transform.forward,
            definition.chargeDistance,
            definition.chargeWidth,
            chargeTelegraphColor,
            progress);
    }

    void HideChargeTelegraph()
    {
        chargeTelegraph?.Hide();
    }

    Vector3 GetAttackDebugOrigin()
    {
        Vector3 origin = transform.position;
        if (bodyCollider != null)
            origin.y = bodyCollider.bounds.min.y + 0.035f;
        else
            origin.y += 0.035f;
        return origin;
    }

    /// <summary>점에서 선분까지의 평면 거리. 선분이 한 점이면 그 점까지의 거리.</summary>
    static float PlanarDistanceToSegment(Vector3 point, Vector3 from, Vector3 to)
    {
        point.y = 0f;
        from.y = 0f;
        to.y = 0f;

        Vector3 segment = to - from;
        float lengthSquared = segment.sqrMagnitude;
        if (lengthSquared <= 0.000001f)
            return Vector3.Distance(point, from);

        float t = Mathf.Clamp01(
            Vector3.Dot(point - from, segment) / lengthSquared);
        return Vector3.Distance(point, from + segment * t);
    }

    float PlanarDistanceToTarget()
    {
        Vector3 delta = target.position - transform.position;
        delta.y = 0f;
        return delta.magnitude;
    }

    void FaceTarget() => FaceTarget(attackFacingTurnSpeed);

    void FaceTarget(float turnSpeed)
    {
        Vector3 direction = target.position - transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.0001f)
            return;

        Quaternion look = Quaternion.LookRotation(
            direction.normalized, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(
            transform.rotation,
            look,
            turnSpeed * Time.deltaTime);
    }

    /// <summary>
    /// 정면(<c>transform.forward</c>)과 대상 방향 사이의 각도(도, 평면). 근접 공격을
    /// 커밋해도 될 만큼(<see cref="MeleeCommitAngle"/>) 대상을 향했는지 판정한다 —
    /// <b>회전을 고정한 채 헛치는 것</b>을 막고, 돌아서 조준한 뒤에 휘두르게 한다.
    /// </summary>
    float AngleToTargetForward()
    {
        Vector3 direction = target.position - transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.0001f)
            return 0f;

        return Vector3.Angle(transform.forward, direction.normalized);
    }
}
