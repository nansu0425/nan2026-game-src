using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// E attack: a moving vertical slash box followed by an expanding circular
/// shockwave. The moving query is independent from the camera-facing VFX.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(610)]
public sealed class DarkKnightESkillCombat : MonoBehaviour
{
    const int SkillAttackIndex = 2;
    const int HitBufferSize = 64;
    const float InnerWaveAngle = 12f;
    const float OuterWaveAngle = 24f;

    [Header("E animation impact")]
    [SerializeField, Min(1f)] float skillFrameRate = 30f;
    [SerializeField, Min(0)] int impactFrame = 26;

    [Header("Travelling vertical slash sweep")]
    [SerializeField, Min(0.1f)] float waveFallbackTravelDistance = 15f;
    [SerializeField, Min(0.05f)] float waveFallbackTravelDuration = 0.84f;
    [SerializeField, Min(0.1f)] float waveFallbackInitialRadius = 1f;
    [SerializeField, Min(1f)] float waveFallbackMaximumScale = 4f;
    [SerializeField, Min(0f)] float waveFallbackVisualHalfWidthPerScale = 0.32f;
    [SerializeField, Min(0.05f)] float waveHalfWidth = 0.3f;
    [SerializeField, Min(0.05f)] float waveMaximumSweepStep = 0.35f;
    [SerializeField, Min(0f)] float waveDamage = 24f;

    [Header("Expanding ground shockwave")]
    [SerializeField, Min(0.01f)] float shockwaveStartRadius = 0.2f;
    [SerializeField, Min(0.01f)] float shockwaveMaximumRadius = 4.5f;
    [SerializeField, Min(0.05f)] float shockwaveGrowthDuration = 0.32f;
    [SerializeField, Min(0f)] float shockwaveDamage = 16f;
    [SerializeField, Min(0.01f)] float shockwaveBandThickness = 0.3f;
    [SerializeField, Min(0.05f)] float shockwaveStunDuration = 1.5f;

    [Header("Targeting")]
    [SerializeField] LayerMask targetLayers = 1 << 8;

    [Header("PIE debug")]
    [SerializeField] bool showSkillHitboxes = true;
    [SerializeField] Color waveDebugColor =
        new(1f, 0.15f, 0.04f, 1f);
    [SerializeField] Color shockwaveDebugColor =
        new(1f, 0.78f, 0.12f, 1f);

    readonly Collider[] hitBuffer = new Collider[HitBufferSize];
    readonly HashSet<int> waveHitTargetIds = new();
    readonly HashSet<EnemyHealth> shockwaveHitEnemies = new();
    readonly Vector3[] activeWaveForwards = new Vector3[5];

    MannyMarkerSyncedLocomotion attackSource;
    WebGLTestPlayerController playerController;
    DarkKnightGroundScorchVfx groundScorchVfx;
    DarkKnightEGroundSlashVfx groundSlashVfx;
    PlayerAugmentStats augmentStats;
    CombatArcDebugRenderer waveDebugRenderer;
    CombatArcDebugRenderer shockwaveDebugRenderer;
    bool wasSkillAttacking;
    float previousSkillElapsed;
    bool impactTriggered;
    bool shockwaveActive;
    bool waveActive;
    Vector3 impactOrigin;
    Vector3 impactForward;
    float waveStartedAt;
    float waveTravelDistance;
    float waveTravelDuration;
    float waveInitialRadius;
    float waveMaximumScale;
    float waveVisualHalfWidthPerScale;
    float previousWaveProgress;
    float shockwaveStartedAt;
    float previousShockwaveRadius;
    float waveDebugUntil;
    int activeWaveCount = 1;
    int lastTriggeredWaveCount = 1;

    /// <summary>
    /// E 도약 공격이 실제로 지면을 내려찍는 프레임에 발행된다.
    /// </summary>
    public event Action ImpactTriggered;

    public int ActiveWaveCount => activeWaveCount;
    public int LastTriggeredWaveCount => lastTriggeredWaveCount;

    float ImpactTime => impactFrame / Mathf.Max(skillFrameRate, 1f);

    void Awake()
    {
        ResolveDependencies();
    }

    void OnValidate()
    {
        shockwaveStunDuration =
            Mathf.Max(0.05f, shockwaveStunDuration);
    }

    void LateUpdate()
    {
        ResolveDependencies();
        UpdateImpactTrigger();
        UpdateWave();
        UpdateShockwave();
        UpdateDebugVisibility();
    }

    void OnDisable()
    {
        waveDebugRenderer?.Hide();
        shockwaveDebugRenderer?.Hide();
        waveActive = false;
        shockwaveActive = false;
    }

    void ResolveDependencies()
    {
        if (attackSource == null)
            attackSource = GetComponent<MannyMarkerSyncedLocomotion>();
        if (playerController == null)
            playerController =
                GetComponentInParent<WebGLTestPlayerController>();
        if (groundScorchVfx == null)
            groundScorchVfx = GetComponent<DarkKnightGroundScorchVfx>();
        if (groundSlashVfx == null)
            groundSlashVfx = GetComponent<DarkKnightEGroundSlashVfx>();
        if (augmentStats == null)
            augmentStats = FindFirstObjectByType<PlayerAugmentStats>();
    }

    void UpdateImpactTrigger()
    {
        if (attackSource == null || playerController == null)
            return;

        bool isSkillAttack =
            attackSource.IsAttacking &&
            attackSource.CurrentAttackIndex == SkillAttackIndex;
        float elapsed = isSkillAttack
            ? attackSource.CurrentAttackSourceTime
            : 0f;
        bool restarted = isSkillAttack &&
            (!wasSkillAttacking || elapsed + 0.0001f < previousSkillElapsed);
        if (restarted)
            impactTriggered = false;

        if (isSkillAttack && !impactTriggered &&
            elapsed + 0.0001f >= ImpactTime &&
            (restarted || previousSkillElapsed < ImpactTime))
        {
            TriggerImpact();
        }

        wasSkillAttacking = isSkillAttack;
        previousSkillElapsed = isSkillAttack ? elapsed : 0f;
    }

    void TriggerImpact()
    {
        impactTriggered = true;
        ImpactTriggered?.Invoke();
        impactForward = playerController.transform.forward;
        impactForward.y = 0f;
        if (impactForward.sqrMagnitude <= 0.0001f)
            impactForward = Vector3.forward;
        impactForward.Normalize();
        ConfigureWaveDirections();

        impactOrigin = groundScorchVfx != null &&
            groundScorchVfx.SpawnCount > 0
                ? groundScorchVfx.LastSpawnPosition
                : playerController.transform.position + impactForward * 0.6f;
        impactOrigin.y += 0.04f;

        waveHitTargetIds.Clear();
        shockwaveHitEnemies.Clear();

        float travelEndRatio = groundSlashVfx != null
            ? groundSlashVfx.LastSpawnTravelEndRatio
            : 1f;
        waveTravelDistance =
            (groundSlashVfx != null
                ? groundSlashVfx.TravelDistance
                : waveFallbackTravelDistance) *
            Mathf.Clamp01(travelEndRatio);
        waveTravelDuration =
            (groundSlashVfx != null
                ? groundSlashVfx.TravelDuration
                : waveFallbackTravelDuration) *
            Mathf.Clamp01(travelEndRatio);
        waveTravelDuration = Mathf.Max(0.01f, waveTravelDuration);
        waveInitialRadius = groundSlashVfx != null
            ? groundSlashVfx.LastSpawnInitialSlashSize
            : waveFallbackInitialRadius;
        waveInitialRadius = Mathf.Max(0.1f, waveInitialRadius);
        waveMaximumScale = groundSlashVfx != null
            ? groundSlashVfx.SlashMaximumScale
            : waveFallbackMaximumScale;
        waveMaximumScale = Mathf.Max(1f, waveMaximumScale);
        waveVisualHalfWidthPerScale = groundSlashVfx != null
            ? groundSlashVfx.SlashVisualHalfWidthPerScale
            : waveFallbackVisualHalfWidthPerScale;
        waveVisualHalfWidthPerScale = Mathf.Max(
            0f,
            waveVisualHalfWidthPerScale);
        waveActive = true;
        waveStartedAt = Time.time;
        previousWaveProgress = 0f;
        ApplyWaveSweep(0f, 0f);

        shockwaveActive = true;
        shockwaveStartedAt = Time.time;
        previousShockwaveRadius = 0f;
        waveDebugUntil = Time.time + 0.3f;
    }

    void UpdateWave()
    {
        if (!waveActive)
            return;

        float age = Mathf.Max(0f, Time.time - waveStartedAt);
        float currentProgress = Mathf.Clamp01(
            age / Mathf.Max(waveTravelDuration, 0.01f));
        ApplyWaveSweep(previousWaveProgress, currentProgress);
        previousWaveProgress = currentProgress;
        waveDebugUntil = Time.time + 0.3f;

        if (currentProgress >= 1f)
        {
            waveActive = false;
        }
    }

    void ApplyWaveSweep(float fromProgress, float toProgress)
    {
        float fromDistance =
            waveTravelDistance * SmoothTravel(fromProgress);
        float toDistance =
            waveTravelDistance * SmoothTravel(toProgress);
        float distanceDelta = Mathf.Abs(toDistance - fromDistance);
        int stepCount = Mathf.Max(
            1,
            Mathf.CeilToInt(
                distanceDelta /
                Mathf.Max(waveMaximumSweepStep, 0.05f)));
        for (int step = 0; step <= stepCount; step++)
        {
            float interpolation = step / (float)stepCount;
            float progress = Mathf.Lerp(
                fromProgress,
                toProgress,
                interpolation);
            float distance = Mathf.Lerp(
                fromDistance,
                toDistance,
                interpolation);
            float radius =
                waveInitialRadius *
                Mathf.Lerp(1f, waveMaximumScale, progress);
            float halfHeight = Mathf.Max(0.15f, radius);
            float visualHalfWidth =
                radius * waveVisualHalfWidthPerScale;
            Vector3 halfExtents = new(
                radius,
                halfHeight,
                Mathf.Max(0.05f, waveHalfWidth, visualHalfWidth));
            for (int waveIndex = 0;
                 waveIndex < activeWaveCount;
                 waveIndex++)
            {
                Vector3 waveForward = activeWaveForwards[waveIndex];
                Quaternion queryRotation =
                    Quaternion.LookRotation(waveForward, Vector3.up) *
                    Quaternion.Euler(0f, 90f, 0f);
                Vector3 queryCenter =
                    impactOrigin + waveForward * distance;
                float laneDamageMultiplier = waveIndex == 0
                    ? 1f
                    : augmentStats != null
                        ? augmentStats.EAuxiliaryWaveDamageMultiplier
                        : 0.65f;

                ApplyWaveBoxDamage(
                    queryCenter,
                    halfExtents,
                    queryRotation,
                    laneDamageMultiplier);

                if (step == stepCount && waveIndex == 0)
                {
                    ShowWaveDebug(
                        queryCenter,
                        halfExtents,
                        queryRotation);
                }
            }
        }
    }

    void ApplyWaveBoxDamage(
        Vector3 center,
        Vector3 halfExtents,
        Quaternion rotation,
        float laneDamageMultiplier)
    {
        int hitCount = Physics.OverlapBoxNonAlloc(
            center,
            halfExtents,
            hitBuffer,
            rotation,
            targetLayers,
            QueryTriggerInteraction.Ignore);

        for (int index = 0; index < hitCount; index++)
        {
            Collider candidate = hitBuffer[index];
            hitBuffer[index] = null;
            if (candidate == null)
                continue;

            EnemyHealth enemy =
                candidate.GetComponentInParent<EnemyHealth>();
            if (enemy == null)
                continue;

            EnemyController logicalEnemy =
                enemy.GetComponentInParent<EnemyController>();
            int targetId = logicalEnemy != null
                ? logicalEnemy.GetInstanceID()
                : enemy.GetInstanceID();
            if (!waveHitTargetIds.Add(targetId))
                continue;

            // 광역기는 모든 적에게 같은 기준점(파동 중심)을 넘긴다 — 그대로 두면
            // 여러 마리를 때려도 타격 이펙트가 전부 한 점에서 튄다. 각자 맞은
            // 자리와, 파동이 나아간 방향을 함께 넘긴다.
            enemy.TakeDamage(
                playerController.ScaleOutgoingDamage(
                    waveDamage * laneDamageMultiplier),
                new DamageInfo(
                    playerController.gameObject,
                    center,
                    candidate.ClosestPoint(center),
                    rotation * Vector3.forward));
        }
    }

    static float SmoothTravel(float progress)
    {
        progress = Mathf.Clamp01(progress);
        return progress * progress * (3f - 2f * progress);
    }

    void ConfigureWaveDirections()
    {
        activeWaveCount = augmentStats != null
            ? Mathf.Clamp(augmentStats.EWaveCount, 1, 5)
            : 1;
        lastTriggeredWaveCount = activeWaveCount;
        activeWaveForwards[0] = impactForward;

        if (activeWaveCount >= 3)
        {
            activeWaveForwards[1] = RotateForward(-InnerWaveAngle);
            activeWaveForwards[2] = RotateForward(InnerWaveAngle);
        }
        if (activeWaveCount >= 5)
        {
            activeWaveForwards[3] = RotateForward(-OuterWaveAngle);
            activeWaveForwards[4] = RotateForward(OuterWaveAngle);
        }
    }

    Vector3 RotateForward(float angle)
    {
        return (Quaternion.AngleAxis(angle, Vector3.up) * impactForward)
            .normalized;
    }

    void UpdateShockwave()
    {
        if (!shockwaveActive)
            return;

        float age = Mathf.Max(0f, Time.time - shockwaveStartedAt);
        float growth = Mathf.Clamp01(
            age / Mathf.Max(shockwaveGrowthDuration, 0.001f));
        float easedGrowth = 1f - Mathf.Pow(1f - growth, 3f);
        float currentRadius = Mathf.Lerp(
            shockwaveStartRadius,
            shockwaveMaximumRadius,
            easedGrowth);
        ApplyShockwaveDamage(previousShockwaveRadius, currentRadius);
        previousShockwaveRadius = currentRadius;
        ShowShockwaveDebug(currentRadius);

        if (growth >= 1f)
        {
            shockwaveActive = false;
            shockwaveDebugRenderer?.Hide();
        }
    }

    void ApplyShockwaveDamage(float previousRadius, float currentRadius)
    {
        int hitCount = Physics.OverlapSphereNonAlloc(
            impactOrigin,
            currentRadius + shockwaveBandThickness,
            hitBuffer,
            targetLayers,
            QueryTriggerInteraction.Ignore);
        float innerRadius = Mathf.Max(
            0f,
            previousRadius - shockwaveBandThickness);
        float outerRadius = currentRadius + shockwaveBandThickness;

        for (int index = 0; index < hitCount; index++)
        {
            Collider candidate = hitBuffer[index];
            hitBuffer[index] = null;
            if (candidate == null)
                continue;

            EnemyHealth enemy =
                candidate.GetComponentInParent<EnemyHealth>();
            if (enemy == null || shockwaveHitEnemies.Contains(enemy))
                continue;

            Vector3 offset = candidate.ClosestPoint(impactOrigin) - impactOrigin;
            offset.y = 0f;
            float distance = offset.magnitude;
            if (distance < innerRadius || distance > outerRadius)
                continue;

            shockwaveHitEnemies.Add(enemy);

            // Knight E may stun regular enemies, but it is not a boss counter.
            // Counter windows are intentionally reserved for explicit counter CC
            // such as Knight Q.
            EnemyController enemyController =
                enemy.GetComponent<EnemyController>();
            bool stunApplied =
                enemyController != null &&
                enemyController.ApplyCrowdControlStun(
                    shockwaveStunDuration);

            // 충격파는 원점에서 바깥으로 퍼지므로 그 방향이 곧 타격 방향이다.
            // offset 은 위에서 이미 원점 → 표면점으로 구해 둔 것을 재사용한다.
            enemy.TakeDamage(
                playerController.ScaleOutgoingDamage(shockwaveDamage),
                new DamageInfo(
                    playerController.gameObject,
                    impactOrigin,
                    candidate.ClosestPoint(impactOrigin),
                    offset));

            if (!stunApplied || enemy.IsDead)
                continue;

            EnemyRoarStunVfx feedback =
                enemy.GetComponent<EnemyRoarStunVfx>();
            if (feedback == null)
            {
                feedback =
                    enemy.gameObject.AddComponent<EnemyRoarStunVfx>();
            }
            feedback.Play(
                enemyController.CrowdControlStunRemaining,
                impactOrigin);
        }
    }

    void UpdateDebugVisibility()
    {
        if (!showSkillHitboxes ||
            !CombatHitboxDebugSettings.ShowAllCombatHitboxes ||
            Time.time >= waveDebugUntil)
        {
            waveDebugRenderer?.Hide();
            if (!CombatHitboxDebugSettings.ShowAllCombatHitboxes)
                shockwaveDebugRenderer?.Hide();
        }
    }

    void ShowWaveDebug(
        Vector3 center,
        Vector3 halfExtents,
        Quaternion rotation)
    {
#if UNITY_EDITOR
        if (!showSkillHitboxes ||
            !CombatHitboxDebugSettings.ShowAllCombatHitboxes)
            return;
        if (waveDebugRenderer == null)
        {
            waveDebugRenderer = CombatArcDebugRenderer.Create(
                transform,
                "ESkillTravellingBoxHitboxDebug");
        }

        waveDebugRenderer.ShowBox(
            center,
            rotation,
            halfExtents,
            waveDebugColor);
#endif
    }

    void ShowShockwaveDebug(float radius)
    {
#if UNITY_EDITOR
        if (!showSkillHitboxes ||
            !CombatHitboxDebugSettings.ShowAllCombatHitboxes)
            return;
        if (shockwaveDebugRenderer == null)
        {
            shockwaveDebugRenderer = CombatArcDebugRenderer.Create(
                transform,
                "ESkillShockwaveHitboxDebug");
        }

        shockwaveDebugRenderer.ShowCircle(
            impactOrigin,
            radius,
            shockwaveDebugColor);
#endif
    }
}
