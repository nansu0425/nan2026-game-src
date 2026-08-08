using System;
using UnityEngine;

/// <summary>
/// Independent boss state machine. It deliberately does not inherit EnemyController:
/// pattern sequencing, counter windows and groggy are first-class boss states.
/// Damage hitboxes and encounter spawning remain separate follow-up systems.
/// </summary>
[RequireComponent(typeof(EnemyHealth))]
public sealed class SevarogBossController : MonoBehaviour,
    ICrowdControlReceiver,
    ICounterWindowReceiver
{
    public enum BossState
    {
        Dormant,
        Intro,
        Recovering,
        Chasing,
        Acting,
        CounterWindow,
        GroggyStart,
        GroggyLoop,
        GroggyEnd,
        Dead,
    }

    public enum Pattern
    {
        None,
        MeleeCombo,
        DashSwing,
        SoulSiphon,
        LongCharge,
        TripleDonut,
        SummonMinions,
        CounterDash,
        CounterCast,
    }

    enum DistanceBand
    {
        Close,
        Mid,
        Far,
    }

    static readonly int IdleState = Animator.StringToHash("Idle");
    static readonly int JogState = Animator.StringToHash("JogForward");
    static readonly int DashSprintState = Animator.StringToHash("DashSprint");
    static readonly int LongChargePrepState =
        Animator.StringToHash("LongChargePrep");
    static readonly int IntroState = Animator.StringToHash("Intro");
    static readonly int Melee1State = Animator.StringToHash("Melee1");
    static readonly int Melee2State = Animator.StringToHash("Melee2");
    static readonly int Melee3State = Animator.StringToHash("Melee3");
    static readonly int SoulSiphonState = Animator.StringToHash("SoulSiphon");
    static readonly int SoulSiphonHandPulseState =
        Animator.StringToHash("SoulSiphonHandPulse");
    const float SoulSiphonHandPulseClipDuration = 0.90f;
    static readonly int CastRaiseState = Animator.StringToHash("CastRaise");
    static readonly int CastHoldState = Animator.StringToHash("CastHold");
    static readonly int CastSlamState = Animator.StringToHash("CastSlam");
    static readonly int UltimateWindupRaiseState =
        Animator.StringToHash("UltimateWindupRaise");
    static readonly int UltimateWindupState =
        Animator.StringToHash("UltimateWindup");
    static readonly int UltimateReleaseState =
        Animator.StringToHash("UltimateRelease");
    static readonly int GroggyStartState = Animator.StringToHash("GroggyStart");
    static readonly int GroggyLoopState = Animator.StringToHash("GroggyLoop");
    static readonly int GroggyEndState = Animator.StringToHash("GroggyEnd");
    static readonly int DeathState = Animator.StringToHash("Death");
    static readonly int ChargeUpperSwing1State =
        Animator.StringToHash("ChargeUpperSwing1");
    static readonly int ChargeUpperSwing2State =
        Animator.StringToHash("ChargeUpperSwing2");
    static readonly int ChargeUpperSpeedParameter =
        Animator.StringToHash("ChargeUpperSpeed");
    const float ChargeUpperSwingTransitionDuration = 0.06f;
    const float ChargeUpperSwingCompletionTolerance = 0.03f;

    /// <summary>
    /// 다음 휘두름이 이어받는 지점(정규화 시간). 마지막을 뺀 휘두름은 여기까지만
    /// 재생되므로, 전체 시간을 계산할 때 이 비율로 세야 한다.
    /// </summary>
    const float ChargeUpperSwingAdvanceRatio = 0.94f;

    [SerializeField] SevarogBossDefinition definition;
    [SerializeField] Animator animator;
    [SerializeField] MonoBehaviour moverComponent;
    [SerializeField] SevarogFxController fx;
    [SerializeField] SevarogBossWeaponGrowth weaponGrowth;
    [SerializeField, Min(0f)] float deathLingerSeconds = 2f;

    [SerializeField] SevarogBossMinionSummoner minionSummoner;

    public event Action<BossState> StateChanged;
    public event Action<Pattern> PatternStarted;
    public event Action<bool> CounterWindowChanged;

    public event Action<int> LongChargeSwingStarted;
    public event Action WeaponSwingStarted;
    public event Action<Pattern> PatternImpact;
    public event Action PhaseTwoStarted;

    public BossState State { get; private set; } = BossState.Dormant;
    public Pattern CurrentPattern { get; private set; }
    public bool IsCounterWindowOpen => State == BossState.CounterWindow;
    public bool IsPhaseTwo { get; private set; }
    public EnemyHealth Health => health;
    public SevarogBossDefinition Definition => definition;
    public Transform Target => target;
    float MeleeApproachDistance =>
        definition.meleeRange * definition.meleeApproachRatio;
    public int MeleeComboHitIndex => CurrentPattern == Pattern.MeleeCombo
        ? Mathf.Clamp(segment, 0, 2)
        : -1;
    public bool IsLongChargePreparing =>
        CurrentPattern == Pattern.LongCharge && State == BossState.Acting && segment == 0;
    public bool IsLongChargeMoving =>
        CurrentPattern == Pattern.LongCharge && State == BossState.Acting && segment == 1;
    public Vector3 LockedChargeOrigin => lockedChargeOrigin;
    public Vector3 LockedChargeDirection => lockedChargeDirection;
    public Vector3 LockedChargeDestination => lockedChargeDestination;
    public bool IsDashSwingMoving => CurrentPattern == Pattern.DashSwing &&
        State == BossState.Acting && segment == 0;
    public bool IsDashSwingReleasing => CurrentPattern == Pattern.DashSwing &&
        State == BossState.Acting && segment == 1;
    public bool IsCounterDashMoving => CurrentPattern == Pattern.CounterDash &&
        State == BossState.Acting && segment == 0;
    public bool IsCounterDashPreparing => CurrentPattern == Pattern.CounterDash &&
        State == BossState.CounterWindow;
    public bool IsCounterDashReleasing => CurrentPattern == Pattern.CounterDash &&
        State == BossState.Acting && segment == 3;
    public bool IsCounterCastReleasing => CurrentPattern == Pattern.CounterCast &&
        State == BossState.Acting && segment == 2;
    public float CounterWindowProgress
    {
        get
        {
            if (!IsCounterWindowOpen || definition == null)
                return 1f;
            float duration = CurrentPattern == Pattern.CounterCast
                ? definition.castCounterWindow
                : definition.ultimateCounterWindow;
            return duration > 0f
                ? 1f - Mathf.Clamp01((stateEndsAt - Time.time) / duration)
                : 1f;
        }
    }
    public float LongChargeWarningProgress => IsLongChargePreparing &&
        definition != null && definition.chargeWarning > 0f
            ? 1f - Mathf.Clamp01((stateEndsAt - Time.time) / definition.chargeWarning)
            : 1f;
    public Transform CrowdControlTransform => transform;
    public int CounterReservationCount { get; private set; }
    public int CounterSuccessCount { get; private set; }
    public float CrowdControlStunRemaining =>
        State == BossState.GroggyLoop
            ? Mathf.Max(0f, stateEndsAt - Time.time)
            : State == BossState.GroggyStart && definition != null
                ? definition.groggyDuration
                : 0f;

    EnemyHealth health;
    IEnemyMover mover;
    Transform target;
    int segment;
    int patternsSinceCounter;
    Pattern lastPattern;
    DistanceBand distanceBand;
    bool hasDistanceBand;
    float stateEndsAt;
    float nextPatternAt;
    float patternHoldUntil;
    Vector3 lockedChargeOrigin;
    Vector3 lockedChargeDirection;
    Vector3 lockedChargeDestination;
    Vector3 lockedCounterAttackDirection;
    bool counterAttackDirectionLocked;
    SevarogBossChargeTremor chargeTremor;

    bool deathPoseHeld;
    Collider bodyCollider;
    float deathDespawnAt = float.MaxValue;

    Collider[] dashBodyColliders;
    int chargeUpperBodyLayer = -1;
    int chargeUpperSwingIndex;
    bool longChargeSwingPlanned;
    bool meleeSwingFacingLocked;
    bool meleeComboCanReposition;
    bool counterCastImpactRaised;

    void Awake()
    {
        bodyCollider = GetComponent<Collider>();
        health = GetComponent<EnemyHealth>();
        UnityEngine.AI.NavMeshAgent bossAgent =
            GetComponent<UnityEngine.AI.NavMeshAgent>();
        if (bossAgent != null)
            bossAgent.updateRotation = false;
        mover = moverComponent as IEnemyMover;
        if (mover == null)
        {
            foreach (MonoBehaviour candidate in GetComponents<MonoBehaviour>())
            {
                if (!(candidate is IEnemyMover enemyMover))
                    continue;
                moverComponent = candidate;
                mover = enemyMover;
                break;
            }
        }
        if (animator == null)
            animator = GetComponentInChildren<Animator>(true);
        if (fx == null)
            fx = GetComponentInChildren<SevarogFxController>(true);
        if (weaponGrowth == null)
            weaponGrowth =
                GetComponentInChildren<SevarogBossWeaponGrowth>(true);
        if (minionSummoner == null)
            minionSummoner = GetComponent<SevarogBossMinionSummoner>();
        chargeTremor = animator != null
            ? animator.GetComponent<SevarogBossChargeTremor>()
            : null;
        dashBodyColliders = GetComponentsInChildren<Collider>(true);
        chargeUpperBodyLayer = animator != null
            ? animator.GetLayerIndex("Charge Upper Body")
            : -1;
        if (chargeUpperBodyLayer >= 0)
            animator.SetLayerWeight(chargeUpperBodyLayer, 0f);
    }

void OnEnable()
    {
        health.Damaged += OnDamaged;
        health.Died += OnDied;
        if (definition != null)
            health.ResetHealth(definition.maxHealth);
        health.SetDamageTakenMultiplier(1f);
        deathDespawnAt = float.MaxValue;
        deathPoseHeld = false;
        if (bodyCollider != null)
            bodyCollider.enabled = true;
        mover?.SetPositionLocked(false);

        if (definition != null && definition.activateOnEnable)
            Activate(target);
        else
            EnterState(BossState.Dormant);
    }

void OnDisable()
    {
        health.Damaged -= OnDamaged;
        health.Died -= OnDied;
        fx?.EndSubjugateCharge();
        fx?.EndUltimateCharge();
        fx?.EndLongChargePrep();
        weaponGrowth?.ResetGrowth();
        chargeTremor?.SetActive(false);
        SetDashPlayerBlockingExempt(false);
        deathDespawnAt = float.MaxValue;
        deathPoseHeld = false;
        minionSummoner?.ReleaseAll();
    }

public void Initialize(Transform playerTarget)
    {
        target = playerTarget;
        if (definition == null)
        {
            Debug.LogError("[Sevarog] Boss definition is missing.", this);
            return;
        }

        deathDespawnAt = float.MaxValue;
        deathPoseHeld = false;
        if (bodyCollider != null)
            bodyCollider.enabled = true;
        mover?.SetPositionLocked(false);

        health.ResetHealth(definition.maxHealth);
        health.SetDamageTakenMultiplier(1f);
        CounterReservationCount = 0;
        CounterSuccessCount = 0;
        patternsSinceCounter = 0;
        lastPattern = Pattern.None;
        hasDistanceBand = false;
        StopLongChargeUpperBody();
        weaponGrowth?.ResetGrowth();
        fx?.ResetTransientEffects();
        minionSummoner?.ReleaseAll();
        mover?.SetMoveSpeed(definition.moveSpeed);
        mover?.SetDesiredDistance(MeleeApproachDistance);
        mover?.Warp(transform.position);
        EnterState(BossState.Dormant);
    }

    public void Activate(Transform playerTarget = null)
    {
        if (playerTarget != null)
            target = playerTarget;
        if (definition == null || health.IsDead)
            return;

        CurrentPattern = Pattern.None;
        IsPhaseTwo = health.Current / health.Max <=
            definition.phaseTwoHealthRatio;
        mover?.StopMoving();
        StopLongChargeUpperBody();
        weaponGrowth?.ResetGrowth();
        fx?.ResetTransientEffects();
        fx?.PlayIntro();
        Play(IntroState, 0.05f);
        EnterState(BossState.Intro);
    }

    /// <summary>
    /// Boss CC is accepted only during a counter window. A successful counter
    /// cancels the pending release and enters the three-part groggy animation.
    /// </summary>
    public bool TryApplyCrowdControl(float duration)
    {
        if (!IsCounterWindowOpen || health.IsDead)
            return false;

        CounterWindowChanged?.Invoke(false);
        CounterSuccessCount++;
        StopChargeMovement();
        mover?.StopMoving();
        fx?.ResetTransientEffects();
        weaponGrowth?.BeginGroggyShrink();
        chargeTremor?.SetActive(false);
        CurrentPattern = Pattern.None;
        health.SetDamageTakenMultiplier(definition.groggyDamageMultiplier);
        Play(GroggyStartState);
        EnterState(BossState.GroggyStart);
        PlayGroggyStunIndicator();
        return true;
    }

    /// <summary>
    /// 카운터를 건 캐릭터와 무관하게 보스 그로기의 기절 표식을 보장한다.
    /// 기사 Q는 일반 적과 같은 경로에서 이 표식을 재생하지만, 소서리스 Q와
    /// 몽크 Q는 보스를 일반 <see cref="EnemyController"/>로 취급하지 않아 기존에는
    /// 그로기만 적용되고 머리 위 표식은 빠졌다. 그로기 진입은 반드시 이 컨트롤러를
    /// 통하므로 캐릭터별 스킬이 아니라 여기서 한 번 처리한다.
    /// </summary>
    void PlayGroggyStunIndicator()
    {
        EnemyRoarStunVfx indicator = GetComponent<EnemyRoarStunVfx>();
        if (indicator == null)
            indicator = gameObject.AddComponent<EnemyRoarStunVfx>();

        Vector3 sourcePosition = target != null
            ? target.position
            : transform.position - transform.forward;
        indicator.Play(definition.groggyDuration, sourcePosition);
    }

    public bool ApplyCrowdControlStun(
        float duration,
        EnemyCrowdControlMode mode = EnemyCrowdControlMode.Interrupt) =>
        TryApplyCrowdControl(duration);

    public bool TryReserveCounter()
    {
        if (!IsCounterWindowOpen || definition == null || health.IsDead)
            return false;

        stateEndsAt = Mathf.Max(
            stateEndsAt,
            Time.time + definition.counterResolveGrace);
        CounterReservationCount++;
        return true;
    }

    /// <summary>Deterministic pattern entry used by EnemyTestSceneTesh.</summary>
    public bool StartPatternForTesting(Pattern pattern)
    {
        if (definition == null || health == null || health.IsDead ||
            pattern == Pattern.None)
        {
            return false;
        }

        if (IsCounterWindowOpen)
            CounterWindowChanged?.Invoke(false);
        StopChargeMovement();
        mover?.StopMoving();
        fx?.ResetTransientEffects();
        weaponGrowth?.ResetGrowth();
        chargeTremor?.SetActive(false);
        health.SetDamageTakenMultiplier(1f);
        CurrentPattern = Pattern.None;
        BeginPattern(pattern);
        return true;
    }

    public void ResetForTesting(Transform playerTarget)
    {
        Initialize(playerTarget);
        Activate(playerTarget);
    }

    /// <summary>
    /// Keeps an animation-driven pattern alive while delayed combat pulses resolve.
    /// </summary>
    public void HoldCurrentPattern(float duration)
    {
        if (duration > 0f && CurrentPattern != Pattern.None)
            patternHoldUntil = Mathf.Max(patternHoldUntil, Time.time + duration);
    }

    /// <summary>
    /// Replays only the extended left-hand close/open gesture for one F7 mark.
    /// The full-body pose in this state is held at the source clip's extended
    /// frame, so repeated marks never retract the casting arm.
    /// </summary>
    public void PlaySoulSiphonHandPulse(float duration)
    {
        if (CurrentPattern != Pattern.SoulSiphon || animator == null)
            return;

        segment = 1;
        animator.speed = SoulSiphonHandPulseClipDuration /
            Mathf.Max(0.05f, duration);
        animator.CrossFadeInFixedTime(
            SoulSiphonHandPulseState, 0.04f, 0, 0f);
    }

    void Update()
    {
        if (definition == null || animator == null)
            return;
        if (health.IsDead)
        {
            UpdateDeath();
            return;
        }

        FaceTarget();
        switch (State)
        {
            case BossState.Intro:
                if (AnimationFinished(IntroState))
                    BeginRecovery();
                break;
            case BossState.Recovering:
                if (Time.time >= nextPatternAt)
                    EvaluateNextAction();
                break;
            case BossState.Chasing:
                UpdateChase();
                break;
            case BossState.Acting:
                UpdatePattern();
                break;
            case BossState.CounterWindow:
                UpdateCounterWindow();
                break;
            case BossState.GroggyStart:
                if (AnimationFinished(GroggyStartState))
                {
                    Play(GroggyLoopState);
                    stateEndsAt = Time.time + definition.groggyDuration;
                    EnterState(BossState.GroggyLoop);
                }
                break;
            case BossState.GroggyLoop:
                if (Time.time >= stateEndsAt)
                {
                    Play(GroggyEndState);
                    EnterState(BossState.GroggyEnd);
                }
                break;
            case BossState.GroggyEnd:
                if (AnimationFinished(GroggyEndState))
                {
                    health.SetDamageTakenMultiplier(1f);
                    BeginRecovery();
                }
                break;
        }
    }

    void EvaluateNextAction()
    {
        if (target == null)
        {
            Play(IdleState);
            return;
        }

        float distance = PlanarDistanceToTarget();
        BeginPattern(ChoosePattern(distance));
    }

    void UpdateChase()
    {
        if (target == null)
        {
            mover?.StopMoving();
            BeginRecovery();
            return;
        }

        mover?.StopMoving();
        BeginPattern(ChoosePattern(PlanarDistanceToTarget()));
    }

    Pattern ChoosePattern(float distance)
    {
        DistanceBand band = ResolveDistanceBand(distance);
        patternsSinceCounter++;
        if (patternsSinceCounter >= definition.patternsBetweenCounters)
        {
            patternsSinceCounter = 0;
            if (band == DistanceBand.Close)
                return Pattern.CounterCast;
            if (band == DistanceBand.Far)
                return Pattern.CounterDash;

            float dashWeight = definition.midCounterDashWeight;
            float castWeight = definition.midCounterCastWeight;
            float totalCounterWeight = dashWeight + castWeight;
            if (totalCounterWeight <= 0f)
                return Pattern.CounterCast;
            return UnityEngine.Random.value * totalCounterWeight < dashWeight
                ? Pattern.CounterDash
                : Pattern.CounterCast;
        }

        Pattern[] candidates =
        {
            Pattern.MeleeCombo,
            Pattern.DashSwing,
            Pattern.SoulSiphon,
            Pattern.LongCharge,
            Pattern.TripleDonut,
            Pattern.SummonMinions,
        };
        float[] weights = band == DistanceBand.Close
            ? new[]
            {
                distance <= MeleeApproachDistance
                    ? definition.closeMeleeWeight
                    : 0f,
                0f,
                definition.closeSoulSiphonWeight,
                0f,
                definition.closeDonutWeight,
                minionSummoner != null && minionSummoner.CanSummon
                    ? definition.summonWeight
                    : 0f,
            }
            : band == DistanceBand.Mid
                ? new[]
                {
                    0f,
                    definition.midDashSwingWeight,
                    definition.midSoulSiphonWeight,
                    0f,
                    definition.midDonutWeight,
                    minionSummoner != null && minionSummoner.CanSummon
                        ? definition.summonWeight
                        : 0f,
                }
                : new[]
                {
                    0f,
                    definition.farDashSwingWeight,
                    definition.farSoulSiphonWeight,
                    definition.farLongChargeWeight,
                    0f,
                    minionSummoner != null && minionSummoner.CanSummon
                        ? definition.summonWeight
                        : 0f,
                };

        float alternativeWeight = 0f;
        for (int i = 0; i < candidates.Length; i++)
        {
            if (candidates[i] != lastPattern)
                alternativeWeight += weights[i];
        }
        if (alternativeWeight > 0f)
        {
            for (int i = 0; i < candidates.Length; i++)
            {
                if (candidates[i] == lastPattern)
                    weights[i] = 0f;
            }
        }

        float totalWeight = 0f;
        for (int i = 0; i < weights.Length; i++)
            totalWeight += weights[i];
        if (totalWeight <= 0f)
            return Pattern.DashSwing;

        float roll = UnityEngine.Random.value * totalWeight;
        for (int i = 0; i < candidates.Length; i++)
        {
            if (weights[i] <= 0f)
                continue;
            roll -= weights[i];
            if (roll <= 0f)
                return candidates[i];
        }
        return Pattern.DashSwing;
    }

    DistanceBand ResolveDistanceBand(float distance)
    {
        float close = definition.closePatternRange;
        float mid = Mathf.Max(close, definition.midPatternRange);
        float hysteresis = definition.patternRangeHysteresis;
        if (!hasDistanceBand)
        {
            distanceBand = distance <= close
                ? DistanceBand.Close
                : distance <= mid ? DistanceBand.Mid : DistanceBand.Far;
            hasDistanceBand = true;
            return distanceBand;
        }

        if (distanceBand == DistanceBand.Close)
        {
            if (distance > mid + hysteresis)
                distanceBand = DistanceBand.Far;
            else if (distance > close + hysteresis)
                distanceBand = DistanceBand.Mid;
        }
        else if (distanceBand == DistanceBand.Mid)
        {
            if (distance < close - hysteresis)
                distanceBand = DistanceBand.Close;
            else if (distance > mid + hysteresis)
                distanceBand = DistanceBand.Far;
        }
        else if (distanceBand == DistanceBand.Far)
        {
            if (distance < close - hysteresis)
                distanceBand = DistanceBand.Close;
            else if (distance < mid - hysteresis)
                distanceBand = DistanceBand.Mid;
        }
        return distanceBand;
    }

    void BeginPattern(Pattern pattern)
    {
        lastPattern = pattern;
        CurrentPattern = pattern;
        segment = 0;
        counterAttackDirectionLocked = false;
        patternHoldUntil = 0f;
        meleeSwingFacingLocked = false;
        meleeComboCanReposition = false;
        counterCastImpactRaised = false;
        mover?.StopMoving();
        weaponGrowth?.ResetGrowth();
        fx?.SetWeaponTrail(false);
        PatternStarted?.Invoke(pattern);

        switch (pattern)
        {
            case Pattern.MeleeCombo:
                Play(Melee1State);
                EnterState(BossState.Acting);
                break;
            case Pattern.DashSwing:
                BeginCharge(definition.dashSpeed);
                fx?.PlayDash(transform.position, transform.rotation);
                break;
            case Pattern.SoulSiphon:
                fx?.BeginSoulSiphonCast();
                Play(SoulSiphonState);
                EnterState(BossState.Acting);
                break;
            case Pattern.LongCharge:
                lockedChargeOrigin = transform.position;
                lockedChargeDirection = TargetDirection();
                transform.rotation = Quaternion.LookRotation(
                    lockedChargeDirection, Vector3.up);
                PlayTimed(LongChargePrepState, definition.chargeWarning);
                fx?.BeginLongChargePrep();
                stateEndsAt = Time.time + definition.chargeWarning;
                EnterState(BossState.Acting);
                break;
            case Pattern.TripleDonut:
                Play(CastSlamState);
                EnterState(BossState.Acting);
                break;
            case Pattern.SummonMinions:
                if (minionSummoner == null ||
                    !minionSummoner.TryPrepare(
                        target,
                        definition.summonMinimumPlayerRadius,
                        definition.summonMaximumPlayerRadius,
                        definition.summonNavMeshSampleRadius,
                        definition.summonMinimumSeparation,
                        definition.summonPositionAttemptsPerMinion))
                {
                    FinishPattern();
                    break;
                }
                fx?.BeginSummonPortals(minionSummoner.PreparedPositions);
                Play(CastRaiseState);
                EnterState(BossState.Acting);
                break;
            case Pattern.CounterDash:
                fx?.PlayDash(transform.position, transform.rotation);
                BeginCharge(definition.dashSpeed);
                break;
            case Pattern.CounterCast:
                fx?.BeginSubjugateCharge();
                Play(CastRaiseState);
                EnterState(BossState.Acting);
                break;
        }
    }

    void BeginCharge(float speed)
    {
        lockedChargeOrigin = transform.position;
        Vector3 nearestTargetPoint = ClosestTargetPoint(lockedChargeOrigin);
        Vector3 toTarget = nearestTargetPoint - lockedChargeOrigin;
        toTarget.y = 0f;
        lockedChargeDirection = toTarget.sqrMagnitude > 0.0001f
            ? toTarget.normalized
            : TargetDirection();
        float distanceToTarget = toTarget.magnitude;
        float travelDistance = Mathf.Max(
            0f, distanceToTarget - definition.dashStoppingDistance);
        lockedChargeDestination = lockedChargeOrigin +
            lockedChargeDirection * travelDistance;
        FaceLockedChargeDirection();
        SetDashPlayerBlockingExempt(true);
        // 목적지는 플레이어 지점, 도달 반경은 정지 거리 — 사이에 장애물이 있으면
        // NavMesh 경로가 돌아간다.
        mover?.StartChargingTo(
            nearestTargetPoint, speed, definition.dashStoppingDistance,
            ignoreAgents: true);
        Play(DashSprintState);
        EnterState(BossState.Acting);
    }

    Vector3 ClosestTargetPoint(Vector3 origin)
    {
        if (target == null)
            return origin + transform.forward;

        PlayerHealth player = target.GetComponentInParent<PlayerHealth>() ??
            target.GetComponentInChildren<PlayerHealth>(true);
        Transform searchRoot = player != null ? player.transform : target;
        Vector3 closest = target.position;
        float closestSqrDistance = float.PositiveInfinity;
        foreach (Collider body in
                 searchRoot.GetComponentsInChildren<Collider>(true))
        {
            if (body == null || !body.enabled || body.isTrigger ||
                !body.gameObject.activeInHierarchy)
                continue;
            Vector3 point = body.ClosestPoint(origin);
            Vector3 planarOffset = point - origin;
            planarOffset.y = 0f;
            float sqrDistance = planarOffset.sqrMagnitude;
            if (sqrDistance >= closestSqrDistance)
                continue;
            closestSqrDistance = sqrDistance;
            closest = point;
        }
        return closest;
    }

    void UpdatePattern()
    {
        switch (CurrentPattern)
        {
            case Pattern.MeleeCombo:
                UpdateMeleeCombo();
                break;
            case Pattern.DashSwing:
                if (segment == 0)
                    UpdateChargePursuit();
                if (segment == 0 && DashDestinationReached())
                {
                    StopChargeMovement();
                    segment = 1;
                    Play(Melee1State);
                }
                else if (segment == 1 && AnimationFinished(Melee1State))
                    FinishPattern();
                break;
            case Pattern.CounterDash:
                if (segment == 0)
                    UpdateChargePursuit();
                if (segment == 0 && DashDestinationReached())
                {
                    StopChargeMovement();
                    segment = 1;
                    lockedCounterAttackDirection = transform.forward;
                    counterAttackDirectionLocked = false;
                    fx?.BeginUltimateCharge();
                    weaponGrowth?.BeginGrowth(
                        definition.ultimateCounterWindow,
                        definition.counterDashHitRadius);
                    Play(UltimateWindupRaiseState);
                    stateEndsAt = Time.time + definition.ultimateCounterWindow;
                    EnterState(BossState.CounterWindow);
                    CounterWindowChanged?.Invoke(true);
                }
                else if (segment == 3 &&
                         AnimationFinished(UltimateReleaseState))
                {
                    FinishPattern();
                }
                break;
            case Pattern.LongCharge:
                if (segment == 0 && Time.time >= stateEndsAt)
                {
                    segment = 1;
                    fx?.EndLongChargePrep();
                    animator.speed = 1f;
                    SetDashPlayerBlockingExempt(true);
                    mover?.StartCharging(
                        lockedChargeDirection, definition.chargeSpeed,
                        ignoreAgents: true);
                    fx?.PlayDash(transform.position, transform.rotation);
                    Play(JogState, 0f);
                    StartLongChargeUpperBody();
                    stateEndsAt = Time.time + definition.chargeDuration;
                }
                else if (segment == 1 && Time.time >= stateEndsAt)
                {
                    StopChargeMovement();
                    RaisePatternImpact();
                    FinishPattern();
                }
                else if (segment == 1)
                {
                    UpdateLongChargeUpperBody();
                }
                break;
            case Pattern.SoulSiphon:
                if (segment == 0 && AnimationFinished(SoulSiphonState) &&
                    Time.time >= patternHoldUntil)
                    FinishPattern();
                else if (segment == 1 && Time.time >= patternHoldUntil)
                    FinishPattern();
                break;
            case Pattern.TripleDonut:
                if (AnimationFinished(CastSlamState) &&
                    Time.time >= patternHoldUntil)
                    FinishPattern();
                break;
            case Pattern.SummonMinions:
                if (segment == 0 && AnimationFinished(CastRaiseState))
                {
                    segment = 1;
                    Play(CastSlamState);
                }
                else if (segment == 1 && AnimationFinished(CastSlamState))
                {
                    if (minionSummoner != null && minionSummoner.SpawnPrepared(
                            definition.minionEmergenceDuration,
                            definition.minionEmergenceDepth,
                            definition.minionEmergenceEndDepth))
                        fx?.BurstSummonPortals(
                            definition.minionEmergenceDuration);
                    FinishPattern();
                }
                break;
            case Pattern.CounterCast:
                if (segment == 0 && AnimationFinished(CastRaiseState))
                {
                    segment = 1;
                    Play(CastHoldState);
                    stateEndsAt = Time.time + definition.castCounterWindow;
                    EnterState(BossState.CounterWindow);
                    CounterWindowChanged?.Invoke(true);
                }
                break;
        }
    }

    void UpdateMeleeCombo()
    {
        int expected = segment == 0 ? Melee1State :
            segment == 1 ? Melee2State : Melee3State;
        if (!AnimationFinished(expected))
            return;

        if (segment == 0)
        {
            segment = 1;
            Play(Melee2State);
        }
        else if (segment == 1)
        {
            segment = 2;
            Play(Melee3State);
        }
        else
            FinishPattern();
    }

    void UpdateCounterWindow()
    {
        if (CurrentPattern == Pattern.CounterDash && segment == 1 &&
            AnimationFinished(UltimateWindupRaiseState))
        {
            segment = 2;
            animator.Play(UltimateWindupState, 0, 0f);
            animator.Update(0f);
            chargeTremor?.SetActive(true);
        }

        if (Time.time < stateEndsAt)
            return;

        CounterWindowChanged?.Invoke(false);
        if (CurrentPattern == Pattern.CounterDash)
        {
            LockCounterAttackDirection();
            weaponGrowth?.LockGrowth();
            chargeTremor?.SetActive(false);
            fx?.EndUltimateCharge();
            Play(UltimateReleaseState);
            segment = 3;
            EnterState(BossState.Acting);
        }
        else
        {
            fx?.EndSubjugateCharge();
            Play(CastSlamState);
            segment = 2;
            EnterState(BossState.Acting);
        }
    }

    void LateUpdate()
    {
        if (State != BossState.Acting)
            return;

        if (CurrentPattern == Pattern.CounterCast && segment == 2 &&
                 AnimationFinished(CastSlamState))
        {
            FinishPattern();
        }
    }

    /// <summary>Animation-event hook for future hitbox/telegraph components.</summary>
    public void AnimationEventPatternImpact() => RaisePatternImpact();

    public void AnimationEventWeaponSwingStarted()
    {
        WeaponSwingStarted?.Invoke();

        if (CurrentPattern == Pattern.MeleeCombo)
        {
            meleeSwingFacingLocked = true;
            meleeComboCanReposition = false;
            mover?.StopMoving();
        }
    }

    public void AnimationEventWeaponSwingEnded()
    {
        if (CurrentPattern == Pattern.MeleeCombo)
        {
            meleeSwingFacingLocked = false;
            meleeComboCanReposition = segment < 2;
            // Inside the approach ring the ring destination sits behind the
            // boss, so chasing there reads as an unwanted backstep.
            if (meleeComboCanReposition && target != null &&
                PlanarDistanceToTarget() > MeleeApproachDistance)
                mover?.StartChasing(target);
        }
        else if (CurrentPattern == Pattern.CounterDash && segment == 3)
            weaponGrowth?.BeginPostSwingShrink();
    }

    void RaisePatternImpact()
    {
        if (CurrentPattern == Pattern.CounterCast)
        {
            if (counterCastImpactRaised)
                return;
            counterCastImpactRaised = true;
        }

        switch (CurrentPattern)
        {
            case Pattern.MeleeCombo:
            case Pattern.DashSwing:
                break;
            case Pattern.SoulSiphon:
                break;
            case Pattern.TripleDonut:
                break;
            case Pattern.CounterCast:
                fx?.PlayCounterCastArea(
                    transform.position,
                    definition.counterCastHitRadius);
                break;
            case Pattern.CounterDash:
                break;
            case Pattern.SummonMinions:
                if (minionSummoner != null && minionSummoner.SpawnPrepared(
                        definition.minionEmergenceDuration,
                        definition.minionEmergenceDepth,
                        definition.minionEmergenceEndDepth))
                    fx?.BurstSummonPortals(
                        definition.minionEmergenceDuration);
                break;
        }
        PatternImpact?.Invoke(CurrentPattern);
    }

    void FinishPattern()
    {
        StopChargeMovement();
        fx?.EndSoulSiphonCast();
        fx?.EndSubjugateCharge();
        fx?.EndUltimateCharge();
        fx?.EndLongChargePrep();
        fx?.SetWeaponTrail(false);
        minionSummoner?.CancelPrepared();
        fx?.CancelSummonPortals();
        if (CurrentPattern == Pattern.CounterDash)
        {
            if (weaponGrowth != null && !weaponGrowth.IsShrinking)
                weaponGrowth.BeginPostSwingShrink();
        }
        else
            weaponGrowth?.ResetGrowth();
        chargeTremor?.SetActive(false);
        CurrentPattern = Pattern.None;
        BeginRecovery();
    }

    void BeginRecovery()
    {
        Play(IdleState);
        nextPatternAt = Time.time + definition.patternRecovery;
        EnterState(BossState.Recovering);
    }

    void OnDamaged(EnemyHealth _, DamageInfo __)
    {
        if (!IsPhaseTwo && health.Current / health.Max <=
            definition.phaseTwoHealthRatio)
        {
            IsPhaseTwo = true;
            PhaseTwoStarted?.Invoke();
        }
    }

void OnDied(EnemyHealth _, DamageInfo __)
    {
        CounterWindowChanged?.Invoke(false);
        StopChargeMovement();
        mover?.StopMoving();
        mover?.SetPositionLocked(true);
        fx?.ResetTransientEffects();
        weaponGrowth?.ResetGrowth();
        chargeTremor?.SetActive(false);
        health.SetDamageTakenMultiplier(1f);
        minionSummoner?.ReleaseAll();
        fx?.CancelSummonPortals();
        CurrentPattern = Pattern.None;
        if (bodyCollider != null)
            bodyCollider.enabled = false;
        deathPoseHeld = false;
        deathDespawnAt = float.MaxValue;
        Play(DeathState, 0.05f);
        EnterState(BossState.Dead);
    }

void UpdateDeath()
    {
        if (State != BossState.Dead)
            return;

        if (!deathPoseHeld)
        {
            if (!AnimationFinished(DeathState))
                return;
            deathPoseHeld = true;
            deathDespawnAt = Time.time + deathLingerSeconds;
        }

        if (Time.time < deathDespawnAt)
            return;

        deathDespawnAt = float.MaxValue;
        gameObject.SetActive(false);
    }




    void FaceTarget()
    {
        if (target == null || State == BossState.Dead ||
            State == BossState.Dormant || State == BossState.Intro ||
            State == BossState.GroggyStart || State == BossState.GroggyLoop ||
            State == BossState.GroggyEnd)
            return;

        if (CurrentPattern == Pattern.LongCharge)
        {
            // 예비 중에는 돌진형 적과 같은 문법으로 계속 겨눈다. 마지막
            // chargeAimFreezeSeconds 동안은 조준을 놓아, 멈춘 텔레그래프가
            // "이 선으로 온다"는 확정 신호가 된다. 발사 후에는 방향이 얼어붙는다.
            if (IsLongChargePreparing &&
                stateEndsAt - Time.time > definition.chargeAimFreezeSeconds)
            {
                RotateTowardsTarget(definition.chargeTrackingTurnSpeed);
                Vector3 aim = transform.forward;
                aim.y = 0f;
                if (aim.sqrMagnitude > 0.0001f)
                    lockedChargeDirection = aim.normalized;
            }
            return;
        }

        if (CurrentPattern == Pattern.CounterDash)
        {
            if (IsCounterDashMoving)
            {
                FaceLockedChargeDirection();
                return;
            }
            if (IsCounterDashReleasing)
            {
                FaceLockedCounterDirection();
                return;
            }
            if (IsCounterDashPreparing)
            {
                if (stateEndsAt - Time.time <=
                    definition.counterDirectionLockLeadTime)
                {
                    LockCounterAttackDirection();
                    FaceLockedCounterDirection();
                    return;
                }

                RotateTowardsTarget(definition.counterTrackingTurnSpeed);
                return;
            }
        }

        if (CurrentPattern == Pattern.MeleeCombo)
        {
            if (meleeSwingFacingLocked)
                return;
            RotateTowardsTarget(definition.meleeComboReaimTurnSpeed);
            return;
        }

        if (IsDashSwingMoving)
        {
            // 경로가 장애물을 돌아 곡선이 될 수 있으므로 회전은 NavMeshAgent
            // 조향에 맡긴다. 여기서 직선 방향을 강제하면 몸이 진행 방향과 어긋난다.
            return;
        }

        RotateTowardsTarget(definition.turnSpeed);
    }

    void StopChargeMovement()
    {
        mover?.StopCharging();
        SetDashPlayerBlockingExempt(false);
        StopLongChargeUpperBody();
    }

    bool DashDestinationReached() =>
        mover == null || mover.HasReachedChargeDestination;

    /// <summary>추적 돌진: 돌진 중에도 목적지를 플레이어의 현재 지점으로 갱신한다.
    /// 재탐색 비용 통제는 무버가 맡는다.</summary>
    void UpdateChargePursuit()
    {
        if (target == null)
            return;
        mover?.UpdateChargeDestination(
            ClosestTargetPoint(transform.position));
    }

    void StartLongChargeUpperBody()
    {
        if (chargeUpperBodyLayer < 0)
            return;
        chargeUpperSwingIndex = 0;
        longChargeSwingPlanned = false;
        animator.SetFloat(
            ChargeUpperSpeedParameter,
            definition.chargeUpperBodyAnimationSpeed);
        animator.SetLayerWeight(chargeUpperBodyLayer, 1f);

        LongChargeSwingStarted?.Invoke(0);
        animator.Play(ChargeUpperSwing1State, chargeUpperBodyLayer, 0f);
    }

    /// <summary>
    /// 휘두르기 <b>정수 번</b>이 돌진 시간을 정확히 채우도록 재생 속도를 맞춘다.
    ///
    /// <para>속도를 그대로 두면 돌진 시간이 휘두르기 길이의 배수가 아닌 한 끝에
    /// 자투리가 남아, <b>마지막 휘두름이 끝난 뒤 보스가 그냥 미끄러진다.</b>
    /// 기획 값에서 가장 가까운 횟수를 고르고 그만큼만 속도를 늘리거나 줄인다 —
    /// 횟수를 반올림으로 고르므로 속도 변화는 ±15% 안쪽이다.</para>
    /// </summary>
    void PlanLongChargeSwingSpeed(float swingDuration)
    {
        longChargeSwingPlanned = true;
        float remaining = stateEndsAt - Time.time;
        if (swingDuration <= 0.01f || remaining <= 0.01f)
            return;

        // 올림이라 기획 속도보다 항상 빠르거나 같다 — 느리게 끌리는 쪽보다
        // 몰아치는 쪽이 돌진에 어울린다(1.6초 / 0.458초 → 4회).
        int swingCount = Mathf.Max(
            1, Mathf.CeilToInt(remaining / swingDuration));

        // ⚠ 마지막을 뺀 휘두름은 <b>끝까지 재생되지 않는다</b> — 다음 휘두름이
        // 94% 지점에서 이어받으므로 실제로 소비하는 시간은 그만큼 짧다. 이걸
        // 빼먹으면 휘두르기가 돌진보다 매번 조금씩 일찍 끝난다.
        float consumedSwings =
            (swingCount - 1) * ChargeUpperSwingAdvanceRatio + 1f;
        float targetDuration = remaining / consumedSwings;
        float speedFactor = swingDuration / targetDuration;
        animator.SetFloat(
            ChargeUpperSpeedParameter,
            Mathf.Max(
                0.01f,
                definition.chargeUpperBodyAnimationSpeed * speedFactor));
    }

    void EnsureBaseStatePlaying(int stateHash)
    {
        animator.speed = 1f;
        if (chargeUpperBodyLayer >= 0 &&
            animator.GetLayerWeight(chargeUpperBodyLayer) > 0f)
        {
            animator.SetLayerWeight(chargeUpperBodyLayer, 0f);
        }
        AnimatorStateInfo current = animator.GetCurrentAnimatorStateInfo(0);
        if (current.shortNameHash == stateHash)
            return;
        if (animator.IsInTransition(0) &&
            animator.GetNextAnimatorStateInfo(0).shortNameHash == stateHash)
            return;
        animator.CrossFadeInFixedTime(stateHash, 0.1f, 0, 0f);
    }

    void UpdateLongChargeUpperBody()
    {
        if (chargeUpperBodyLayer < 0 ||
            animator.GetLayerWeight(chargeUpperBodyLayer) <= 0f ||
            animator.IsInTransition(chargeUpperBodyLayer))
            return;
        AnimatorStateInfo state =
            animator.GetCurrentAnimatorStateInfo(chargeUpperBodyLayer);
        // 첫 프레임에 실제 재생 길이를 읽어(속도 배율이 반영된 값이다) 남은
        // 돌진 시간에 딱 맞는 횟수와 속도를 정한다.
        if (!longChargeSwingPlanned && state.length > 0.01f)
            PlanLongChargeSwingSpeed(state.length);
        if (state.normalizedTime < ChargeUpperSwingAdvanceRatio)
            return;

        float remainingChargeTime = stateEndsAt - Time.time;
        // The fixed cross-fade overlaps the next clip instead of extending it.
        // Only begin another swing when that clip itself can finish before
        // the charge ends, so the final strike lands with the movement stop.
        float nextSwingDuration = state.length;
        if (remainingChargeTime + ChargeUpperSwingCompletionTolerance <
            nextSwingDuration)
            return;

        chargeUpperSwingIndex = 1 - chargeUpperSwingIndex;
        int next = chargeUpperSwingIndex == 0
            ? ChargeUpperSwing1State
            : ChargeUpperSwing2State;

        LongChargeSwingStarted?.Invoke(chargeUpperSwingIndex);
        animator.CrossFadeInFixedTime(
            next,
            ChargeUpperSwingTransitionDuration,
            chargeUpperBodyLayer,
            0f);
    }

    void StopLongChargeUpperBody()
    {
        if (chargeUpperBodyLayer >= 0)
            animator.SetLayerWeight(chargeUpperBodyLayer, 0f);
        fx?.SetWeaponTrail(false);
    }

void SetDashPlayerBlockingExempt(bool exempt)
    {
        if (dashBodyColliders == null || dashBodyColliders.Length == 0)
            dashBodyColliders = GetComponentsInChildren<Collider>(true);
        foreach (Collider bossBody in dashBodyColliders)
        {
            if (bossBody == null || bossBody.isTrigger)
                continue;
            PlayerBlockerExemptions.Set(bossBody, exempt);
        }
    }

    void RotateTowardsTarget(float turnSpeed)
    {
        if (target == null)
            return;

        Vector3 direction = TargetDirection();
        if (direction.sqrMagnitude <= 0.0001f)
            return;
        Quaternion desired = Quaternion.LookRotation(direction, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(
            transform.rotation,
            desired,
            turnSpeed * Time.deltaTime);
    }

    void LockCounterAttackDirection()
    {
        if (counterAttackDirectionLocked)
            return;
        lockedCounterAttackDirection = transform.forward;
        lockedCounterAttackDirection.y = 0f;
        if (lockedCounterAttackDirection.sqrMagnitude <= 0.0001f)
            lockedCounterAttackDirection = Vector3.forward;
        else
            lockedCounterAttackDirection.Normalize();
        counterAttackDirectionLocked = true;
    }

    void FaceLockedCounterDirection()
    {
        if (!counterAttackDirectionLocked)
            LockCounterAttackDirection();
        transform.rotation = Quaternion.LookRotation(
            lockedCounterAttackDirection, Vector3.up);
    }

    void FaceLockedChargeDirection()
    {
        if (lockedChargeDirection.sqrMagnitude <= 0.0001f)
            return;
        transform.rotation = Quaternion.LookRotation(
            lockedChargeDirection, Vector3.up);
    }

    Vector3 TargetDirection()
    {
        if (target == null)
            return transform.forward;
        Vector3 direction = target.position - transform.position;
        direction.y = 0f;
        return direction.sqrMagnitude > 0.0001f
            ? direction.normalized
            : transform.forward;
    }

    float PlanarDistanceToTarget()
    {
        Vector3 offset = target.position - transform.position;
        offset.y = 0f;
        return offset.magnitude;
    }

    bool AnimationFinished(int stateHash)
    {
        if (animator.IsInTransition(0))
            return false;
        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
        return state.shortNameHash == stateHash && state.normalizedTime >= 0.98f;
    }

    void Play(int stateHash, float fade = 0.1f)
    {
        animator.speed = 1f;
        animator.CrossFadeInFixedTime(stateHash, fade, 0, 0f);
    }

    void PlayTimed(int stateHash, float duration)
    {
        animator.speed = 1f;
        animator.Play(stateHash, 0, 0f);
        animator.Update(0f);
        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
        animator.speed = state.shortNameHash == stateHash && duration > 0f
            ? state.length / duration
            : 1f;
    }

    void EnterState(BossState next)
    {
        if (State == next)
            return;
        State = next;
        StateChanged?.Invoke(next);
    }
}
