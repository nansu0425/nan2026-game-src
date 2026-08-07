using System.Collections;
using UnityEngine;

/// <summary>
/// Converts Sevarog animation events into player damage and readable warnings.
/// All balance values live in SevarogBossDefinition.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(SevarogBossController))]
public sealed class SevarogBossCombat : MonoBehaviour
{
    static readonly Color WarningColor = new(0.78f, 0.12f, 0.08f, 0.95f);

    [Header("Debug visualization")]
    [SerializeField] bool showMeleeComboHitSectors;

    SevarogBossController boss;

    SevarogBossAudio patternAudio;
    SevarogFxController fx;
    PlayerHealth playerHealth;
    ChargePathTelegraph chargeTelegraph;
    SevarogBossAreaTelegraph areaTelegraph;
    Coroutine sequence;
    bool chargeResolved;
    float chargeStartedAt;
    float chargeDuration;
    bool swingTelegraphResolved;
    bool meleeDebugVisible;
    bool counterCastTelegraphVisible;
    bool wasLongChargeMoving;
    Vector3 previousLongChargePosition;

    public int SuccessfulHitCount { get; private set; }
    public int InvulnerableAvoidCount { get; private set; }
    public float LastDamage { get; private set; }

    void Awake()
    {
        boss = GetComponent<SevarogBossController>();

        patternAudio = GetComponent<SevarogBossAudio>();
        fx = GetComponentInChildren<SevarogFxController>(true);
        chargeTelegraph = ChargePathTelegraph.Create(transform, "Charge Telegraph");
        areaTelegraph = SevarogBossAreaTelegraph.Create(transform);
    }

    void OnEnable()
    {
        boss.PatternStarted += OnPatternStarted;
        boss.PatternImpact += OnPatternImpact;
        boss.StateChanged += OnStateChanged;
    }

    void OnDisable()
    {
        boss.PatternStarted -= OnPatternStarted;
        boss.PatternImpact -= OnPatternImpact;
        boss.StateChanged -= OnStateChanged;
        CancelSequence();
    }

    void Update()
    {
        UpdateSwingTelegraph();
        UpdateCounterCastTelegraph();

        if (!IsChargePattern() || boss.State != SevarogBossController.BossState.Acting)
        {
            chargeTelegraph?.Hide();
            return;
        }

        SevarogBossDefinition data = boss.Definition;
        if (data == null)
            return;
        bool preparing = boss.IsLongChargePreparing;
        bool moving = boss.IsLongChargeMoving;
        float progress = preparing
            ? boss.LongChargeWarningProgress
            : chargeDuration > 0f
                ? (Time.time - chargeStartedAt) / chargeDuration
                : 1f;
        float pathLength = data.chargeSpeed * data.chargeDuration;
        if (preparing)
        {
            chargeTelegraph.Show(
                boss.LockedChargeOrigin,
                boss.LockedChargeDirection,
                pathLength,
                data.chargeContactRadius * 2f,
                WarningColor,
                progress);
        }
        else
        {
            // The warning disappearing is the unambiguous charge-start cue.
            chargeTelegraph.Hide();
        }

        if (moving && !wasLongChargeMoving)
            previousLongChargePosition = boss.LockedChargeOrigin;

        if (moving && !chargeResolved && TryGetPlayer(out PlayerHealth health) &&
            DistanceToPlanarSegment(
                health.transform.position,
                previousLongChargePosition,
                transform.position) <= data.chargeContactRadius)
        {
            chargeResolved = true;
            ApplyDamage(
                health, data.longChargeDamage, transform.position, true);
        }
        if (moving)
            previousLongChargePosition = transform.position;
        wasLongChargeMoving = moving;
    }

    void OnPatternStarted(SevarogBossController.Pattern pattern)
    {
        CancelSequence();
        chargeResolved = false;
        wasLongChargeMoving = false;
        swingTelegraphResolved = false;
        counterCastTelegraphVisible = false;
        chargeStartedAt = Time.time;
        SevarogBossDefinition data = boss.Definition;
        chargeDuration = pattern == SevarogBossController.Pattern.LongCharge &&
            data != null
                ? data.chargeDuration
                : 0f;
    }

    void OnPatternImpact(SevarogBossController.Pattern pattern)
    {
        if (pattern == SevarogBossController.Pattern.DashSwing ||
            pattern == SevarogBossController.Pattern.CounterDash ||
            pattern == SevarogBossController.Pattern.CounterCast)
        {
            swingTelegraphResolved = true;
            areaTelegraph?.Hide();
            counterCastTelegraphVisible = false;
        }

        if (!TryGetPlayer(out PlayerHealth health) || boss.Definition == null)
            return;
        SevarogBossDefinition data = boss.Definition;
        switch (pattern)
        {
            case SevarogBossController.Pattern.MeleeCombo:
                bool finisher = boss.MeleeComboHitIndex == 2;
                TryArcDamage(
                    health,
                    data.meleeDamage,
                    finisher
                        ? data.meleeFinisherHitRadius
                        : data.meleeHitRadius,
                    finisher
                        ? data.meleeFinisherHitAngle
                        : data.meleeHitAngle);
                break;
            case SevarogBossController.Pattern.DashSwing:
                if (!chargeResolved)
                {
                    chargeResolved = TryArcDamage(health, data.dashDamage,
                        data.dashHitRadius, data.dashHitAngle);
                }
                break;
            case SevarogBossController.Pattern.SoulSiphon:
                StartSequence(SoulSiphonSequence());
                break;
            case SevarogBossController.Pattern.TripleDonut:
                StartSequence(TripleDonutSequence());
                break;
            case SevarogBossController.Pattern.CounterDash:
                TryArcDamage(health, data.counterDashDamage,
                    data.counterDashHitRadius, data.counterDashHitAngle);
                break;
            case SevarogBossController.Pattern.CounterCast:
                TryRadiusDamage(health, transform.position, 0f,
                    data.counterCastHitRadius, data.counterCastDamage);
                break;
        }
    }

    IEnumerator SoulSiphonSequence()
    {
        SevarogBossDefinition data = boss.Definition;
        float total = data.soulSiphonPulseCount * data.soulSiphonWarning +
            Mathf.Max(0, data.soulSiphonPulseCount - 1) *
            data.soulSiphonPulseInterval;
        boss.HoldCurrentPattern(total + 0.05f);
        for (int pulse = 0; pulse < data.soulSiphonPulseCount; pulse++)
        {
            boss.PlaySoulSiphonHandPulse(data.soulSiphonWarning);
            Vector3 center = boss.Target != null
                ? boss.Target.position
                : transform.position;
            patternAudio?.PlayBlackSmokeFall(center);
            fx?.PlaySoulFallingStrike(
                center,
                data.soulSiphonStrikeHeight,
                data.soulSiphonWarning,
                data.soulSiphonRadius);
            yield return WarnArea(
                center,
                0f,
                data.soulSiphonRadius,
                data.soulSiphonWarning);
            patternAudio?.PlayBlackSmokeImpact(center);
            fx?.PlaySoulSiphonImpact(center, Quaternion.identity);
            if (TryGetPlayer(out PlayerHealth health))
            {
                TryRadiusDamage(
                    health,
                    center,
                    0f,
                    data.soulSiphonRadius,
                    data.soulSiphonDamage);
            }
            if (pulse + 1 < data.soulSiphonPulseCount &&
                data.soulSiphonPulseInterval > 0f)
            {
                yield return new WaitForSeconds(data.soulSiphonPulseInterval);
            }
        }
        areaTelegraph.Hide();
        sequence = null;
    }

    void UpdateSwingTelegraph()
    {
        if (swingTelegraphResolved || boss.Definition == null)
            return;

        SevarogBossDefinition data = boss.Definition;
        bool meleeCombo = showMeleeComboHitSectors &&
            boss.CurrentPattern == SevarogBossController.Pattern.MeleeCombo &&
            boss.State == SevarogBossController.BossState.Acting;
        if (meleeCombo)
        {
            bool finisher = boss.MeleeComboHitIndex == 2;
            areaTelegraph.ShowSector(
                transform.position,
                transform.forward,
                finisher
                    ? data.meleeFinisherHitRadius
                    : data.meleeHitRadius,
                finisher
                    ? data.meleeFinisherHitAngle
                    : data.meleeHitAngle,
                WarningColor,
                1f);
            meleeDebugVisible = true;
            return;
        }
        if (meleeDebugVisible)
        {
            areaTelegraph?.Hide();
            meleeDebugVisible = false;
        }

        bool dashSwing = boss.CurrentPattern ==
            SevarogBossController.Pattern.DashSwing;
        bool counterDash = boss.CurrentPattern ==
            SevarogBossController.Pattern.CounterDash;
        if (!dashSwing && !counterDash)
            return;

        bool warning = dashSwing
            ? boss.IsDashSwingReleasing
            : boss.IsCounterDashPreparing || boss.IsCounterDashReleasing;
        if (!warning)
        {
            areaTelegraph?.Hide();
            return;
        }

        Vector3 center = transform.position;
        Vector3 forward = transform.forward;
        float radius = dashSwing
            ? data.dashHitRadius
            : data.counterDashHitRadius;
        float angle = dashSwing
            ? data.dashHitAngle
            : data.counterDashHitAngle;
        areaTelegraph.ShowSector(
            center, forward, radius, angle, WarningColor, 1f);
    }

    void UpdateCounterCastTelegraph()
    {
        if (boss.Definition == null)
            return;

        bool warning = boss.CurrentPattern ==
                SevarogBossController.Pattern.CounterCast &&
            !swingTelegraphResolved &&
            (boss.IsCounterWindowOpen || boss.IsCounterCastReleasing);
        if (!warning)
        {
            if (counterCastTelegraphVisible)
                areaTelegraph?.Hide();
            counterCastTelegraphVisible = false;
            return;
        }

        float progress = boss.IsCounterWindowOpen
            ? boss.CounterWindowProgress
            : 1f;
        areaTelegraph.Show(
            transform.position,
            0f,
            boss.Definition.counterCastHitRadius,
            WarningColor,
            progress);
        counterCastTelegraphVisible = true;
    }

    IEnumerator TripleDonutSequence()
    {
        patternAudio?.BeginTripleDonutCharge();
        SevarogBossDefinition data = boss.Definition;
        float total = data.donutWarning * 3f + data.donutRingInterval * 2f;
        boss.HoldCurrentPattern(total + 0.05f);
        float[] radii =
        {
            0f, data.donutInnerRadius,
            data.donutMiddleRadius, data.donutOuterRadius,
        };
        for (int ring = 0; ring < 3; ring++)
        {
            Vector3 center = transform.position;
            yield return WarnArea(
                center,
                radii[ring],
                radii[ring + 1],
                data.donutWarning);
            patternAudio?.PlayDonutBurst(ring);
            fx?.PlayDonutWave(center, radii[ring], radii[ring + 1]);
            if (TryGetPlayer(out PlayerHealth health))
            {
                TryRadiusDamage(
                    health,
                    center,
                    radii[ring],
                    radii[ring + 1],
                    data.tripleDonutDamage);
            }
            if (ring < 2 && data.donutRingInterval > 0f)
                yield return new WaitForSeconds(data.donutRingInterval);
        }
        areaTelegraph.Hide();
        sequence = null;
    }

    IEnumerator WarnArea(Vector3 center, float innerRadius, float outerRadius,
        float duration)
    {
        float startedAt = Time.time;
        while (Time.time - startedAt < duration)
        {
            areaTelegraph.Show(center, innerRadius, outerRadius, WarningColor,
                (Time.time - startedAt) / duration);
            yield return null;
        }
    }

    bool TryArcDamage(PlayerHealth health, float damage, float radius,
        float angle)
    {
        Vector3 origin = transform.position;
        Vector3 forward = transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude <= 0.0001f)
            forward = Vector3.forward;
        else
            forward.Normalize();

        bool foundBodyCollider = false;
        foreach (Collider body in
                 health.GetComponentsInChildren<Collider>(true))
        {
            if (body == null || !body.enabled || body.isTrigger ||
                !body.gameObject.activeInHierarchy)
                continue;
            foundBodyCollider = true;
            if (!ArcOverlapsCollider(
                    body, origin, forward, radius, angle * 0.5f))
                continue;

            ApplyDamage(health, damage, origin, true);
            return true;
        }

        if (foundBodyCollider || !PointInsideArc(
                health.transform.position, origin, forward, radius,
                angle * 0.5f))
            return false;

        ApplyDamage(health, damage, origin, true);
        return true;
    }

    static bool ArcOverlapsCollider(
        Collider body,
        Vector3 origin,
        Vector3 forward,
        float radius,
        float halfAngle)
    {
        Vector3 center = body.bounds.center;
        center.y = origin.y;
        Vector3 toCenter = center - origin;
        float signedAngle = toCenter.sqrMagnitude > 0.0001f
            ? Vector3.SignedAngle(forward, toCenter, Vector3.up)
            : 0f;
        float clampedAngle = Mathf.Clamp(
            signedAngle, -halfAngle, halfAngle);
        Vector3 boundaryDirection =
            Quaternion.AngleAxis(clampedAngle, Vector3.up) * forward;
        float distanceAlongBoundary = Mathf.Clamp(
            Vector3.Dot(toCenter, boundaryDirection), 0f, radius);
        Vector3 nearestSectorPoint = origin +
            boundaryDirection * distanceAlongBoundary;
        nearestSectorPoint.y = body.bounds.center.y;

        Vector3 closestBodyPoint = body.ClosestPoint(nearestSectorPoint);
        return PointInsideArc(
            closestBodyPoint, origin, forward, radius, halfAngle);
    }

    static bool PointInsideArc(
        Vector3 point,
        Vector3 origin,
        Vector3 forward,
        float radius,
        float halfAngle)
    {
        Vector3 offset = point - origin;
        offset.y = 0f;
        if (offset.sqrMagnitude > radius * radius)
            return false;
        return offset.sqrMagnitude <= 0.0001f ||
            Vector3.Angle(forward, offset) <= halfAngle;
    }

    bool TryRadiusDamage(PlayerHealth health, Vector3 center, float innerRadius,
        float outerRadius, float damage)
    {
        float distance = PlanarDistance(center, health.transform.position);
        if (distance < innerRadius || distance > outerRadius)
            return false;
        // 장판은 "밖으로 나가는 것"만이 대응이다 — 구르기 무적으로 장판 위에서
        // 흘리는 것은 허용하지 않는다.
        ApplyDamage(health, damage, center,
            ignoreDodgeInvulnerability: true);
        return true;
    }

    void ApplyDamage(
        PlayerHealth health,
        float damage,
        Vector3 source,
        bool showWeaponImpact = false,
        bool ignoreDodgeInvulnerability = false)
    {
        if (health.IsInvulnerable && !ignoreDodgeInvulnerability)
        {
            InvulnerableAvoidCount++;
            return;
        }
        Vector3 direction = health.transform.position - source;
        direction.y = 0f;
        float before = health.Current;
        health.TakeDamage(damage, new DamageInfo(gameObject, source,
            health.transform.position, direction, DamageType.Physical),
            ignoreDodgeInvulnerability);
        if (health.Current < before)
        {
            SuccessfulHitCount++;
            LastDamage = before - health.Current;
            if (showWeaponImpact)
            {
                Vector3 hitPosition = health.transform.position + Vector3.up;
                Quaternion hitRotation = direction.sqrMagnitude > 0.0001f
                    ? Quaternion.LookRotation(-direction.normalized, Vector3.up)
                    : Quaternion.identity;
                fx?.PlayMeleeImpact(hitPosition, hitRotation);
            }
        }
    }

    void OnStateChanged(SevarogBossController.BossState state)
    {
        if (state == SevarogBossController.BossState.GroggyStart ||
            state == SevarogBossController.BossState.Dead ||
            state == SevarogBossController.BossState.Dormant)
        {
            CancelSequence();
        }
    }

    void StartSequence(IEnumerator routine)
    {
        CancelSequence();
        sequence = StartCoroutine(routine);
    }

    void CancelSequence()
    {
        if (sequence != null)
            StopCoroutine(sequence);
        sequence = null;
        chargeTelegraph?.Hide();
        areaTelegraph?.Hide();
        counterCastTelegraphVisible = false;
    }

    bool IsChargePattern() =>
        boss.CurrentPattern == SevarogBossController.Pattern.LongCharge;

    bool TryGetPlayer(out PlayerHealth health)
    {
        health = playerHealth;
        if (health != null && health.transform.gameObject.activeInHierarchy)
            return true;
        Transform target = boss.Target;
        if (target != null)
        {
            playerHealth = target.GetComponentInParent<PlayerHealth>() ??
                target.GetComponentInChildren<PlayerHealth>(true);
        }
        health = playerHealth;
        return health != null;
    }

    static float PlanarDistance(Vector3 first, Vector3 second)
    {
        Vector3 offset = second - first;
        offset.y = 0f;
        return offset.magnitude;
    }

    static float DistanceToPlanarSegment(
        Vector3 point, Vector3 segmentStart, Vector3 segmentEnd)
    {
        point.y = 0f;
        segmentStart.y = 0f;
        segmentEnd.y = 0f;
        Vector3 segment = segmentEnd - segmentStart;
        if (segment.sqrMagnitude <= 0.0001f)
            return Vector3.Distance(point, segmentStart);
        float t = Mathf.Clamp01(
            Vector3.Dot(point - segmentStart, segment) / segment.sqrMagnitude);
        return Vector3.Distance(point, segmentStart + segment * t);
    }
}
