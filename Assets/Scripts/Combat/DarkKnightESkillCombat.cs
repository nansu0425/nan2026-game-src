using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// E attack: an impact-frame forward ground wedge followed by an expanding
/// circular shockwave. The damage shapes mirror the ground-scorch VFX.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(610)]
public sealed class DarkKnightESkillCombat : MonoBehaviour
{
    const int SkillAttackIndex = 2;
    const int HitBufferSize = 64;

    [Header("E animation impact")]
    [SerializeField, Min(1f)] float skillFrameRate = 30f;
    [SerializeField, Min(0)] int impactFrame = 26;

    [Header("Forward ground wedge")]
    [SerializeField, Min(0.1f)] float wedgeLength = 15f;
    [SerializeField, Min(0.01f)] float wedgeNearWidth = 0.35f;
    [SerializeField, Min(0.01f)] float wedgeFarWidth = 8f;
    [SerializeField, Min(0f)] float wedgeDamage = 24f;

    [Header("Expanding ground shockwave")]
    [SerializeField, Min(0.01f)] float shockwaveStartRadius = 0.2f;
    [SerializeField, Min(0.01f)] float shockwaveMaximumRadius = 4.5f;
    [SerializeField, Min(0.05f)] float shockwaveGrowthDuration = 0.32f;
    [SerializeField, Min(0f)] float shockwaveDamage = 16f;
    [SerializeField, Min(0.01f)] float shockwaveBandThickness = 0.3f;

    [Header("Targeting")]
    [SerializeField] LayerMask targetLayers = 1 << 7;

    [Header("PIE debug")]
    [SerializeField] bool showSkillHitboxes = true;
    [SerializeField] Color wedgeDebugColor =
        new(1f, 0.15f, 0.04f, 1f);
    [SerializeField] Color shockwaveDebugColor =
        new(1f, 0.78f, 0.12f, 1f);

    readonly Collider[] hitBuffer = new Collider[HitBufferSize];
    readonly HashSet<EnemyHealth> wedgeHitEnemies = new();
    readonly HashSet<EnemyHealth> shockwaveHitEnemies = new();

    MannyMarkerSyncedLocomotion attackSource;
    WebGLTestPlayerController playerController;
    DarkKnightGroundScorchVfx groundScorchVfx;
    CombatArcDebugRenderer wedgeDebugRenderer;
    CombatArcDebugRenderer shockwaveDebugRenderer;
    bool wasSkillAttacking;
    float previousSkillElapsed;
    bool impactTriggered;
    bool shockwaveActive;
    Vector3 impactOrigin;
    Vector3 impactForward;
    float shockwaveStartedAt;
    float previousShockwaveRadius;
    float wedgeDebugUntil;

    float ImpactTime => impactFrame / Mathf.Max(skillFrameRate, 1f);

    void Awake()
    {
        ResolveDependencies();
    }

    void LateUpdate()
    {
        ResolveDependencies();
        UpdateImpactTrigger();
        UpdateShockwave();
        UpdateDebugVisibility();
    }

    void OnDisable()
    {
        wedgeDebugRenderer?.Hide();
        shockwaveDebugRenderer?.Hide();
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
    }

    void UpdateImpactTrigger()
    {
        if (attackSource == null || playerController == null)
            return;

        bool isSkillAttack =
            attackSource.IsAttacking &&
            attackSource.CurrentAttackIndex == SkillAttackIndex;
        float elapsed = isSkillAttack
            ? attackSource.AttackNormalizedTime *
              attackSource.CurrentAttackDuration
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
        impactForward = playerController.transform.forward;
        impactForward.y = 0f;
        if (impactForward.sqrMagnitude <= 0.0001f)
            impactForward = Vector3.forward;
        impactForward.Normalize();

        impactOrigin = groundScorchVfx != null &&
            groundScorchVfx.SpawnCount > 0
                ? groundScorchVfx.LastSpawnPosition
                : playerController.transform.position + impactForward * 0.6f;
        impactOrigin.y += 0.04f;

        wedgeHitEnemies.Clear();
        shockwaveHitEnemies.Clear();
        ApplyWedgeDamage();

        shockwaveActive = true;
        shockwaveStartedAt = Time.time;
        previousShockwaveRadius = 0f;
        wedgeDebugUntil = Time.time + 0.3f;
        ShowWedgeDebug();
    }

    void ApplyWedgeDamage()
    {
        float queryRadius = Mathf.Sqrt(
            wedgeLength * wedgeLength +
            wedgeFarWidth * wedgeFarWidth) + 0.5f;
        int hitCount = Physics.OverlapSphereNonAlloc(
            impactOrigin + impactForward * (wedgeLength * 0.5f),
            queryRadius * 0.5f,
            hitBuffer,
            targetLayers,
            QueryTriggerInteraction.Ignore);
        Vector3 right = Vector3.Cross(Vector3.up, impactForward);

        for (int index = 0; index < hitCount; index++)
        {
            Collider candidate = hitBuffer[index];
            hitBuffer[index] = null;
            if (candidate == null)
                continue;

            EnemyHealth enemy =
                candidate.GetComponentInParent<EnemyHealth>();
            if (enemy == null || wedgeHitEnemies.Contains(enemy))
                continue;

            Vector3 local = candidate.ClosestPoint(impactOrigin) - impactOrigin;
            float forwardDistance = Vector3.Dot(local, impactForward);
            if (forwardDistance < 0f || forwardDistance > wedgeLength)
                continue;
            float width = Mathf.Lerp(
                wedgeNearWidth,
                wedgeFarWidth,
                forwardDistance / Mathf.Max(wedgeLength, 0.01f));
            if (Mathf.Abs(Vector3.Dot(local, right)) > width * 0.5f)
                continue;

            wedgeHitEnemies.Add(enemy);
            enemy.TakeDamage(
                wedgeDamage,
                new DamageInfo(playerController.gameObject, impactOrigin));
        }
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
            enemy.TakeDamage(
                shockwaveDamage,
                new DamageInfo(playerController.gameObject, impactOrigin));
        }
    }

    void UpdateDebugVisibility()
    {
        if (!showSkillHitboxes ||
            !CombatHitboxDebugSettings.ShowAllCombatHitboxes ||
            Time.time >= wedgeDebugUntil)
        {
            wedgeDebugRenderer?.Hide();
            if (!CombatHitboxDebugSettings.ShowAllCombatHitboxes)
                shockwaveDebugRenderer?.Hide();
        }
    }

    void ShowWedgeDebug()
    {
#if UNITY_EDITOR
        if (!showSkillHitboxes ||
            !CombatHitboxDebugSettings.ShowAllCombatHitboxes)
            return;
        if (wedgeDebugRenderer == null)
        {
            wedgeDebugRenderer = CombatArcDebugRenderer.Create(
                transform,
                "ESkillWedgeHitboxDebug");
        }

        wedgeDebugRenderer.ShowWedge(
            impactOrigin,
            impactForward,
            wedgeLength,
            wedgeNearWidth,
            wedgeFarWidth,
            wedgeDebugColor);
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
