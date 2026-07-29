using System;
using UnityEngine;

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
public sealed class EnemyController : MonoBehaviour, IPoolable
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

    public EnemyDefinition Definition => definition;
    public EnemyHealth Health { get; private set; }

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
    Transform target;
    IDamageable targetDamageable;
    State state = State.Dead;
    float nextAttackAt;

    /// <summary>예약된 타격이 실제로 들어가는 시각. 없으면 <see cref="float.MaxValue"/>.</summary>
    float impactAt = float.MaxValue;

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

    CombatArcDebugRenderer attackDebugRenderer;

    /// <summary>
    /// 사거리 판정에 쓰는 여유 배수. 사거리 경계에서 추격↔공격이 매 프레임 튀지 않게
    /// 나갈 때는 이 배수를 곱한 거리를 쓴다(히스테리시스).
    /// </summary>
    const float AttackRangeExitMultiplier = 1.35f;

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

        Health = GetComponent<EnemyHealth>();
        Health.Died += OnDied;
        Health.Damaged += OnDamaged;
        if (!TryGetComponent<EnemyHealthBar>(out _))
            gameObject.AddComponent<EnemyHealthBar>();

        // 플래시·히트스톱. 자세를 건드리지 않으므로 공격 중에도 나가며, 그래서
        // 피격 모션을 생략하는 창(OnDamaged)에서도 "맞았다"가 보인다.
        if (!TryGetComponent<EnemyHitFeedback>(out _))
            gameObject.AddComponent<EnemyHitFeedback>();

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

        target = chaseTarget;
        targetDamageable = chaseTarget != null
            ? chaseTarget.GetComponentInParent<IDamageable>()
            : null;

        Health.ResetHealth(definition.maxHealth);
        mover?.SetMoveSpeed(definition.moveSpeed);
        mover?.SetDesiredDistance(
            definition.attackRange * approachDistanceRatio);
        mover?.SetAvoidancePriority(ChasingAvoidancePriority);
        mover?.Warp(transform.position);
        enemyAnimator?.SetAttackInterval(definition.attackInterval);
        state = State.Idle;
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
        }

        if (state != State.Attack)
            HideAttackHitboxDebug();
    }

    /// <summary>
    /// 대상이 인식 반경 안에 들어오면 추격을 시작한다. 평면 거리 비교뿐이라 배치된
    /// 수십 마리가 매 프레임 돌아도 싸다 — 시야(가림) 판정은 필요해질 때 붙인다.
    /// </summary>
    void UpdateIdle()
    {
        if (PlanarDistanceToTarget() > definition.aggroRange)
            return;

        mover?.StartChasing(target);
        state = State.Chase;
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
        if (PlanarDistanceToTarget() > definition.attackRange)
            return;

        mover?.StopMoving();
        mover?.SetAvoidancePriority(AttackingAvoidancePriority);
        state = State.Attack;

        // 도착하자마자 즉시 때리지 않는다 — 첫 타격 전에 짧은 틈을 줘서
        // 플레이어가 반응(회피)할 수 있게 한다.
        nextAttackAt = Time.time +
            definition.attackInterval * firstAttackDelayRatio;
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
        DeliverPendingImpact();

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

        nextAttackAt = Time.time + definition.attackInterval;
        enemyAnimator?.PlayAttack();
        attackRecoverAt = Time.time +
            (enemyAnimator != null ? enemyAnimator.AttackDuration : 0f);

        // 트리거 즉시 피를 깎으면 칼이 움직이기 전에 맞는 것처럼 보인다. 클립의
        // 접촉 프레임만큼 늦춘다. Animator 가 없으면 지연 0 — 즉시 타격(캡슐 시절
        // 동작 그대로).
        float delay = enemyAnimator != null ? enemyAnimator.AttackImpactDelay : 0f;
        if (delay <= 0f)
            DeliverAttack();
        else
            impactAt = Time.time + delay;
    }

    void DeliverPendingImpact()
    {
        if (Time.time < impactAt)
            return;

        impactAt = float.MaxValue;
        DeliverAttack();
    }

    /// <summary>
    /// 근접 부채꼴 판정(<see cref="IsTargetInsideAttackArc"/>)으로 때리는 유형인가.
    /// 사격형은 투사체로 때리므로 부채꼴 자체가 없다.
    ///
    /// <para><b>타격 전달과 디버그 표시가 같은 값을 본다.</b> 둘이 갈라지면 화면에는
    /// 부채꼴이 그려지는데 실제 판정은 다른 경로로 도는 상태가 되어, 히트박스 디버그가
    /// 거짓말을 하게 된다.</para>
    /// </summary>
    bool UsesMeleeArc =>
        definition != null &&
        definition.archetype != EnemyDefinition.Archetype.Shooter;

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
    }

    /// <summary>
    /// 타격 시점에 거리를 다시 잰다 — 공격 커밋 동안은 추격 복귀가 없으므로, 휘두르는
    /// 사이 대상이 빠져나간 경우의 <b>빗나감</b>은 여기서 판정한다. 회피(대시)가
    /// 실제로 타격을 피할 수 있어야 §6-1 의 대시가 의미를 갖는다.
    /// </summary>
    void ApplyDamage()
    {
        if (!IsTargetInsideAttackArc())
        {
            return;
        }

        targetDamageable?.TakeDamage(
            definition.attackDamage,
            new DamageInfo(gameObject, transform.position));
    }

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
    void OnDamaged(EnemyHealth _, DamageInfo info)
    {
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

    void OnDied(EnemyHealth _, DamageInfo info)
    {
        state = State.Dead;

        // 시체는 포위 슬롯을 점유하지 않고(EnemySeparation 은 Target 유무를 본다),
        // 예약된 타격도 무효다.
        target = null;
        targetDamageable = null;
        impactAt = float.MaxValue;

        mover?.StopMoving();
        mover?.SetAvoidancePriority(DeadAvoidancePriority);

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

        // 실제 초기화는 Initialize 가 한다 — 풀은 대상을 모른다. 여기서는 죽으면서
        // 꺼 둔 것들만 되살린다.
        if (bodyCollider != null)
            bodyCollider.enabled = true;

        despawnAt = float.MaxValue;
        impactAt = float.MaxValue;
        attackRecoverAt = 0f;
        nextDamageReactionAt = 0f;
        hitStunUntil = 0f;
        hitStunActive = false;

        // Rebind 로 시체 포즈·Dead 파라미터를 지운다. 이게 없으면 부활한 적이 한
        // 프레임 죽은 자세로 서 있다.
        enemyAnimator?.ResetForPool();
    }

    public void OnReturnedToPool()
    {
        target = null;
        targetDamageable = null;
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

    Vector3 GetAttackDebugOrigin()
    {
        Vector3 origin = transform.position;
        if (bodyCollider != null)
            origin.y = bodyCollider.bounds.min.y + 0.035f;
        else
            origin.y += 0.035f;
        return origin;
    }

    float PlanarDistanceToTarget()
    {
        Vector3 delta = target.position - transform.position;
        delta.y = 0f;
        return delta.magnitude;
    }

    void FaceTarget()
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
            attackFacingTurnSpeed * Time.deltaTime);
    }
}
