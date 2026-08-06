using UnityEngine;

/// <summary>
/// Drives the Monk RMB rush while the common attack slot plays the authored
/// SlashAdvance clip. A valid hovered enemy is tracked up to the configured
/// range; otherwise the Monk still performs a shorter directional rush toward
/// the cursor. The player controller continues to own collision and action
/// state.
/// </summary>
[DisallowMultipleComponent]
public sealed class MonkTargetRushSkill : MonoBehaviour
{
    public const int RushAttackIndex = 1;

    [Header("Animation")]
    [SerializeField] AnimationClip rushAnimation;

    [Header("Audio")]
    [SerializeField] AudioClip rushClip;
    [SerializeField, Range(0f, 1f)] float rushVolume = 0.9f;

    [Header("Rush travel")]
    [SerializeField, Min(0.1f)] float maximumTargetRange = 7f;
    [SerializeField, Min(0.1f)] float untargetedTravelDistance = 2.6f;
    [SerializeField, Min(0f)] float stoppingDistance = 0.7f;
    [SerializeField, Range(0f, 0.95f)]
    float travelStartNormalized = 0.06f;
    [SerializeField, Range(0.05f, 1f)]
    float travelEndNormalized = 0.55f;

    EnemyController activeTarget;
    MonkRushAfterimageVfx rushAfterimageVfx;
    MonkElementSelection elementSelection;
    Vector3 rushDirection;
    float previousTravelProgress;
    float plannedTravelDistance;
    float requestedTravelDistance;
    bool movementBlocked;
    bool rushSoundPlayed;

    public AnimationClip RushAnimation => rushAnimation;
    public MonkRushAfterimageVfx RushAfterimageVfx =>
        ResolveRushAfterimageVfx();
    public MonkElementSelection ElementSelection =>
        ResolveElementSelection();
    public MonkElement SelectedElement =>
        ResolveElementSelection() != null
            ? elementSelection.CurrentElement
            : MonkElement.None;
    public bool HasValidRushAnimation => rushAnimation != null;
    public bool HasValidRushClip => rushClip != null;
    public AudioClip RushClip => rushClip;
    public float RushVolume => Mathf.Clamp01(rushVolume);
    public float MaximumTargetRange =>
        Mathf.Max(0.1f, maximumTargetRange);
    public float UntargetedTravelDistance =>
        Mathf.Max(0.1f, untargetedTravelDistance);
    public float StoppingDistance => Mathf.Max(0f, stoppingDistance);
    public float TravelStartNormalized =>
        Mathf.Clamp(travelStartNormalized, 0f, 0.95f);
    public float TravelEndNormalized => Mathf.Clamp(
        travelEndNormalized,
        TravelStartNormalized + 0.01f,
        1f);
    public bool IsRushing { get; private set; }
    public bool IsDirectionalRush => IsRushing && ActiveTarget == null;
    public bool WasMovementBlocked => movementBlocked;
    public EnemyController ActiveTarget =>
        EnemyHoverTargetRuntime.IsTargetable(activeTarget)
            ? activeTarget
            : null;
    public int RushStartedCount { get; private set; }
    public float LastRushRequestedDistance { get; private set; }
    public float LastRushTravelDistance { get; private set; }
    public Vector3 LastRushStartPosition { get; private set; }
    public Vector3 RushDirection => rushDirection;
    public float PlannedTravelDistance => plannedTravelDistance;

    public void Configure(
        AnimationClip animation,
        float targetRange,
        float directionalTravelDistance,
        float targetStoppingDistance,
        float travelStart,
        float travelEnd,
        AudioClip movementClip,
        float movementVolume)
    {
        rushAnimation = animation;
        maximumTargetRange = Mathf.Max(0.1f, targetRange);
        untargetedTravelDistance = Mathf.Max(
            0.1f,
            directionalTravelDistance);
        stoppingDistance = Mathf.Max(0f, targetStoppingDistance);
        travelStartNormalized = Mathf.Clamp(travelStart, 0f, 0.95f);
        travelEndNormalized = Mathf.Clamp(
            travelEnd,
            travelStartNormalized + 0.01f,
            1f);
        rushClip = movementClip;
        rushVolume = Mathf.Clamp01(movementVolume);
    }

    public bool CanRushTarget(
        EnemyController target,
        Vector3 playerPosition)
    {
        return
            isActiveAndEnabled &&
            rushAnimation != null &&
            TryGetTargetMetrics(
                target,
                playerPosition,
                out _,
                out float surfaceDistance) &&
            surfaceDistance <= MaximumTargetRange + 0.0001f;
    }

    public bool CanBeginRush(
        EnemyController target,
        Vector3 playerPosition,
        Vector3 requestedDirection)
    {
        if (!isActiveAndEnabled || rushAnimation == null)
            return false;

        if (CanRushTarget(target, playerPosition))
            return true;

        requestedDirection.y = 0f;
        if (requestedDirection.sqrMagnitude > 0.0001f)
            return true;

        Vector3 fallbackDirection = transform.forward;
        fallbackDirection.y = 0f;
        return fallbackDirection.sqrMagnitude > 0.0001f;
    }

    public bool TryBeginRush(
        EnemyController target,
        Vector3 playerPosition,
        Vector3 requestedDirection)
    {
        if (!CanBeginRush(
                target,
                playerPosition,
                requestedDirection))
        {
            return false;
        }

        bool hasTarget =
            TryGetTargetMetrics(
                target,
                playerPosition,
                out Vector3 targetDirection,
                out float surfaceDistance) &&
            surfaceDistance <= MaximumTargetRange + 0.0001f;
        if (hasTarget)
        {
            activeTarget = target;
            rushDirection = targetDirection;
            plannedTravelDistance = Mathf.Min(
                MaximumTargetRange,
                Mathf.Max(0f, surfaceDistance - StoppingDistance));
        }
        else
        {
            activeTarget = null;
            requestedDirection.y = 0f;
            if (requestedDirection.sqrMagnitude <= 0.0001f)
            {
                requestedDirection = transform.forward;
                requestedDirection.y = 0f;
            }

            rushDirection = requestedDirection.normalized;
            plannedTravelDistance = UntargetedTravelDistance;
        }

        previousTravelProgress = 0f;
        requestedTravelDistance = 0f;
        movementBlocked = false;
        rushSoundPlayed = false;
        IsRushing = true;
        RushStartedCount++;
        LastRushRequestedDistance = 0f;
        LastRushTravelDistance = 0f;
        LastRushStartPosition = playerPosition;
        ResolveElementSelection()?.SelectNextElement();
        ResolveRushAfterimageVfx()?.BeginRush(rushDirection);
        return true;
    }

    public Vector3 GetPlanarDisplacement(
        Vector3 playerPosition,
        float attackNormalizedTime)
    {
        if (!IsRushing || movementBlocked)
            return Vector3.zero;

        if (!rushSoundPlayed &&
            attackNormalizedTime + 0.0001f >= TravelStartNormalized)
        {
            rushSoundPlayed = true;
            PlayRushSound(playerPosition);
        }

        float travelProgress = EvaluateTravelProgress(
            attackNormalizedTime);
        float progressDelta = Mathf.Max(
            0f,
            travelProgress - previousTravelProgress);
        previousTravelProgress = Mathf.Max(
            previousTravelProgress,
            travelProgress);
        if (progressDelta <= 0f)
            return Vector3.zero;

        float remainingTravelBudget = Mathf.Max(
            0f,
            plannedTravelDistance - requestedTravelDistance);
        if (remainingTravelBudget <= 0.0001f)
            return Vector3.zero;

        float remainingToDestination = remainingTravelBudget;
        if (TryGetTargetMetrics(
                activeTarget,
                playerPosition,
                out Vector3 targetDirection,
                out float surfaceDistance))
        {
            rushDirection = targetDirection;
            remainingToDestination = Mathf.Max(
                0f,
                surfaceDistance - StoppingDistance);
        }

        float curveBudget = plannedTravelDistance * progressDelta;
        float distance = Mathf.Min(
            remainingToDestination,
            remainingTravelBudget,
            curveBudget);
        if (distance <= 0.0001f ||
            rushDirection.sqrMagnitude <= 0.0001f)
        {
            return Vector3.zero;
        }

        requestedTravelDistance += distance;
        LastRushRequestedDistance = requestedTravelDistance;
        return rushDirection * distance;
    }

    public void ReportMovement(
        Vector3 requestedDisplacement,
        Vector3 appliedDisplacement,
        CollisionFlags collisionFlags)
    {
        if (!IsRushing || requestedDisplacement.sqrMagnitude <= 0f)
            return;

        Vector3 requestedDirection = requestedDisplacement.normalized;
        float appliedForwardDistance = Mathf.Clamp(
            Vector3.Dot(appliedDisplacement, requestedDirection),
            0f,
            requestedDisplacement.magnitude);
        LastRushTravelDistance += appliedForwardDistance;
        ResolveRushAfterimageVfx()?.ReportMovement(
            requestedDirection * appliedForwardDistance);

        if ((collisionFlags & CollisionFlags.Sides) != 0 &&
            appliedForwardDistance + 0.01f <
            requestedDisplacement.magnitude * 0.5f)
        {
            movementBlocked = true;
        }
    }

    public void EndRush()
    {
        ResolveRushAfterimageVfx()?.EndRush();
        IsRushing = false;
        activeTarget = null;
        rushDirection = Vector3.zero;
        previousTravelProgress = 0f;
        plannedTravelDistance = 0f;
        requestedTravelDistance = 0f;
        movementBlocked = false;
        rushSoundPlayed = false;
    }

    void Awake()
    {
        ResolveRushAfterimageVfx();
        ResolveElementSelection();
    }

    void OnDisable() => EndRush();

    void OnValidate()
    {
        maximumTargetRange = Mathf.Max(0.1f, maximumTargetRange);
        untargetedTravelDistance = Mathf.Max(
            0.1f,
            untargetedTravelDistance);
        stoppingDistance = Mathf.Max(0f, stoppingDistance);
        travelStartNormalized = Mathf.Clamp(
            travelStartNormalized,
            0f,
            0.95f);
        travelEndNormalized = Mathf.Clamp(
            travelEndNormalized,
            travelStartNormalized + 0.01f,
            1f);
        rushVolume = Mathf.Clamp01(rushVolume);
    }

    void PlayRushSound(Vector3 position)
    {
        if (rushClip == null || RushVolume <= 0f)
            return;

        SfxPlayer.Play(
            rushClip,
            position,
            SfxCategory.Action,
            RushVolume,
            1f,
            0.015f,
            gameObject.GetInstanceID());
    }

    float EvaluateTravelProgress(float attackNormalizedTime)
    {
        float linear = Mathf.InverseLerp(
            TravelStartNormalized,
            TravelEndNormalized,
            Mathf.Clamp01(attackNormalizedTime));
        return Mathf.SmoothStep(0f, 1f, linear);
    }

    MonkRushAfterimageVfx ResolveRushAfterimageVfx()
    {
        if (rushAfterimageVfx == null)
            rushAfterimageVfx = GetComponent<MonkRushAfterimageVfx>();
        return rushAfterimageVfx;
    }

    MonkElementSelection ResolveElementSelection()
    {
        if (elementSelection == null)
            elementSelection = GetComponent<MonkElementSelection>();
        return elementSelection;
    }

    static bool TryGetTargetMetrics(
        EnemyController target,
        Vector3 playerPosition,
        out Vector3 direction,
        out float surfaceDistance)
    {
        direction = Vector3.zero;
        surfaceDistance = 0f;
        if (!EnemyHoverTargetRuntime.IsTargetable(target))
            return false;

        Collider targetCollider = target.GetComponent<Collider>();
        targetCollider ??= target.GetComponentInChildren<Collider>();
        Vector3 targetCenter = targetCollider != null
            ? targetCollider.bounds.center
            : target.transform.position;
        Vector3 offset = targetCenter - playerPosition;
        offset.y = 0f;
        float centerDistance = offset.magnitude;
        if (centerDistance <= 0.0001f)
            return false;

        direction = offset / centerDistance;
        float targetRadius = 0f;
        if (targetCollider != null)
        {
            Vector3 extents = targetCollider.bounds.extents;
            targetRadius =
                Mathf.Abs(direction.x) * extents.x +
                Mathf.Abs(direction.z) * extents.z;
        }

        surfaceDistance = Mathf.Max(0f, centerDistance - targetRadius);
        return true;
    }
}
