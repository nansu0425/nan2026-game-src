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
        CounterDash,
        CounterCast,
    }

    static readonly int IdleState = Animator.StringToHash("Idle");
    static readonly int JogState = Animator.StringToHash("JogForward");
    static readonly int DashSprintState = Animator.StringToHash("DashSprint");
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

    [SerializeField] SevarogBossDefinition definition;
    [SerializeField] Animator animator;
    [SerializeField] MonoBehaviour moverComponent;
    [SerializeField] SevarogFxController fx;
    [SerializeField] SevarogBossWeaponGrowth weaponGrowth;

    public event Action<BossState> StateChanged;
    public event Action<Pattern> PatternStarted;
    public event Action<bool> CounterWindowChanged;
    public event Action<Pattern> PatternImpact;
    public event Action PhaseTwoStarted;

    public BossState State { get; private set; } = BossState.Dormant;
    public Pattern CurrentPattern { get; private set; }
    public bool IsCounterWindowOpen => State == BossState.CounterWindow;
    public bool IsPhaseTwo { get; private set; }
    public EnemyHealth Health => health;
    public SevarogBossDefinition Definition => definition;
    public Transform Target => target;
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
    int patternCursor;
    int patternsSinceCounter;
    float stateEndsAt;
    float nextPatternAt;
    float patternHoldUntil;
    Vector3 lockedChargeOrigin;
    Vector3 lockedChargeDirection;
    Vector3 lockedChargeDestination;
    Vector3 lockedCounterAttackDirection;
    bool counterAttackDirectionLocked;
    SevarogBossChargeTremor chargeTremor;
    Collider[] dashBodyColliders;
    int chargeUpperBodyLayer = -1;
    int chargeUpperSwingIndex;
    bool meleeSwingFacingLocked;

    void Awake()
    {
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
    }

    public void Initialize(Transform playerTarget)
    {
        target = playerTarget;
        if (definition == null)
        {
            Debug.LogError("[Sevarog] Boss definition is missing.", this);
            return;
        }

        health.ResetHealth(definition.maxHealth);
        health.SetDamageTakenMultiplier(1f);
        CounterReservationCount = 0;
        CounterSuccessCount = 0;
        StopLongChargeUpperBody();
        weaponGrowth?.ResetGrowth();
        fx?.ResetTransientEffects();
        mover?.SetMoveSpeed(definition.moveSpeed);
        mover?.SetDesiredDistance(definition.meleeRange * 0.82f);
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
        return true;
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
        if (definition == null || animator == null || health.IsDead)
            return;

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
        if (distance > definition.meleeRange * 1.2f)
        {
            mover?.StartChasing(target);
            mover?.ResumeMoving();
            Play(JogState);
            EnterState(BossState.Chasing);
            return;
        }

        BeginPattern(ChoosePattern());
    }

    void UpdateChase()
    {
        if (target == null)
        {
            mover?.StopMoving();
            BeginRecovery();
            return;
        }

        EnsureBaseStatePlaying(JogState);

        if (PlanarDistanceToTarget() <= definition.meleeRange)
        {
            mover?.StopMoving();
            BeginPattern(ChoosePattern());
        }
    }

    Pattern ChoosePattern()
    {
        patternsSinceCounter++;
        if (patternsSinceCounter >= definition.patternsBetweenCounters)
        {
            patternsSinceCounter = 0;
            return IsPhaseTwo ? Pattern.CounterCast : Pattern.CounterDash;
        }

        Pattern[] phaseOne =
        {
            Pattern.MeleeCombo,
            Pattern.DashSwing,
            Pattern.SoulSiphon,
            Pattern.TripleDonut,
        };
        Pattern[] phaseTwo =
        {
            Pattern.MeleeCombo,
            Pattern.DashSwing,
            Pattern.SoulSiphon,
            Pattern.LongCharge,
            Pattern.TripleDonut,
        };
        Pattern[] source = IsPhaseTwo ? phaseTwo : phaseOne;
        Pattern result = source[patternCursor % source.Length];
        patternCursor++;
        return result;
    }

    void BeginPattern(Pattern pattern)
    {
        CurrentPattern = pattern;
        segment = 0;
        counterAttackDirectionLocked = false;
        patternHoldUntil = 0f;
        meleeSwingFacingLocked = false;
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
                // Freeze on a forward-loaded jog pose while the locked path is shown.
                animator.Play(JogState, 0, 0.18f);
                animator.Update(0f);
                animator.speed = 0f;
                fx?.BeginLongChargePrep();
                stateEndsAt = Time.time + definition.chargeWarning;
                EnterState(BossState.Acting);
                break;
            case Pattern.TripleDonut:
                Play(CastSlamState);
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
        mover?.StartChargingTo(lockedChargeDestination, speed);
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
                        lockedChargeDirection, definition.chargeSpeed);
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
        if (CurrentPattern == Pattern.MeleeCombo)
            meleeSwingFacingLocked = true;
    }

    public void AnimationEventWeaponSwingEnded()
    {
        if (CurrentPattern == Pattern.MeleeCombo)
            meleeSwingFacingLocked = false;
        else if (CurrentPattern == Pattern.CounterDash && segment == 3)
            weaponGrowth?.BeginPostSwingShrink();
    }

    void RaisePatternImpact()
    {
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
                fx?.PlaySubjugate(transform.position, transform.rotation);
                break;
            case Pattern.CounterDash:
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
        CurrentPattern = Pattern.None;
        Play(DeathState, 0.05f);
        EnterState(BossState.Dead);
    }

    void FaceTarget()
    {
        if (target == null || State == BossState.Dead ||
            State == BossState.GroggyStart || State == BossState.GroggyLoop ||
            State == BossState.GroggyEnd ||
            CurrentPattern == Pattern.LongCharge)
            return;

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
            FaceLockedChargeDirection();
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

    void StartLongChargeUpperBody()
    {
        if (chargeUpperBodyLayer < 0)
            return;
        chargeUpperSwingIndex = 0;
        animator.SetFloat(
            ChargeUpperSpeedParameter,
            definition.chargeUpperBodyAnimationSpeed);
        animator.SetLayerWeight(chargeUpperBodyLayer, 1f);
        animator.Play(ChargeUpperSwing1State, chargeUpperBodyLayer, 0f);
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
        if (state.normalizedTime < 0.94f)
            return;
        chargeUpperSwingIndex = 1 - chargeUpperSwingIndex;
        int next = chargeUpperSwingIndex == 0
            ? ChargeUpperSwing1State
            : ChargeUpperSwing2State;
        animator.CrossFadeInFixedTime(
            next, 0.06f, chargeUpperBodyLayer, 0f);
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

    void EnterState(BossState next)
    {
        if (State == next)
            return;
        State = next;
        StateChanged?.Invoke(next);
    }
}
