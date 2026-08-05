using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// One expanding bell shockwave. Damage follows the visible ring from the
/// origin to the configured radius instead of hitting the full area at once.
/// </summary>
[DisallowMultipleComponent]
public sealed class MonkTempleBellShockwave : MonoBehaviour
{
    const int HitBufferSize = 64;
    const float RingThickness = 0.18f;

    readonly Collider[] hitBuffer = new Collider[HitBufferSize];
    readonly HashSet<EnemyHealth> hitEnemies = new();

    WebGLTestPlayerController owner;
    LayerMask enemyLayers;
    float maximumRadius;
    float damage;
    float expansionDuration;
    MonkElement strikeElement;
    float crowdControlChance;
    float lightningStunDuration;
    float iceFreezeDuration;
    float age;
    float previousRadius;
    bool showDebug;
    CombatArcDebugRenderer debugRenderer;
    Action<MonkTempleBellShockwave> releaseToPool;

    public void Configure(
        WebGLTestPlayerController skillOwner,
        float radius,
        float shockwaveDamage,
        float duration,
        MonkElement element,
        float elementalCrowdControlChance,
        float elementalLightningStunDuration,
        float elementalIceFreezeDuration,
        LayerMask targetLayers,
        bool showShockwaveDebug,
        Action<MonkTempleBellShockwave> releaseAction = null)
    {
        owner = skillOwner;
        maximumRadius = Mathf.Max(0.01f, radius);
        damage = Mathf.Max(0f, shockwaveDamage);
        expansionDuration = Mathf.Max(0.01f, duration);
        strikeElement = element;
        crowdControlChance = Mathf.Clamp01(
            elementalCrowdControlChance);
        lightningStunDuration = Mathf.Max(
            0.05f,
            elementalLightningStunDuration);
        iceFreezeDuration = Mathf.Max(
            0.5f,
            elementalIceFreezeDuration);
        enemyLayers = targetLayers;
        showDebug = showShockwaveDebug;
        releaseToPool = releaseAction;
        age = 0f;
        previousRadius = 0f;
        hitEnemies.Clear();
        for (int index = 0; index < hitBuffer.Length; index++)
            hitBuffer[index] = null;
        ShowDebugRange(0.01f);
    }

    void Update()
    {
        age += Time.deltaTime;
        float progress = Mathf.Clamp01(age / expansionDuration);
        float currentRadius = maximumRadius * progress;
        ApplyExpandingRingDamage(previousRadius, currentRadius);
        ShowDebugRange(currentRadius);
        previousRadius = currentRadius;

        if (progress >= 1f)
        {
            if (releaseToPool != null)
                releaseToPool(this);
            else
                Destroy(gameObject);
        }
    }

    void ApplyExpandingRingDamage(float innerRadius, float outerRadius)
    {
        Vector3 origin = transform.position;
        int hitCount = Physics.OverlapSphereNonAlloc(
            origin,
            maximumRadius + RingThickness,
            hitBuffer,
            enemyLayers,
            QueryTriggerInteraction.Ignore);

        for (int index = 0; index < hitCount; index++)
        {
            Collider candidate = hitBuffer[index];
            hitBuffer[index] = null;
            if (candidate == null ||
                (owner != null &&
                 candidate.transform.IsChildOf(owner.transform)))
            {
                continue;
            }

            EnemyHealth enemy =
                candidate.GetComponentInParent<EnemyHealth>();
            if (enemy == null || hitEnemies.Contains(enemy))
                continue;
            EnemyController enemyController =
                candidate.GetComponentInParent<EnemyController>();

            Vector3 contact = candidate.ClosestPoint(origin);
            Vector3 offset = contact - origin;
            offset.y = 0f;
            float distance = offset.magnitude;
            if (distance < innerRadius - RingThickness ||
                distance > outerRadius + RingThickness)
            {
                continue;
            }

            hitEnemies.Add(enemy);
            float scaledDamage = owner != null
                ? owner.ScaleOutgoingDamage(damage)
                : damage;
            enemy.TakeDamage(
                scaledDamage,
                new DamageInfo(
                    gameObject,
                    origin,
                    contact,
                    offset));
            TryApplyElementalCrowdControl(
                enemyController,
                origin,
                contact,
                offset);
        }
    }

    void TryApplyElementalCrowdControl(
        EnemyController enemy,
        Vector3 waveOrigin,
        Vector3 hitPoint,
        Vector3 hitDirection)
    {
        if ((strikeElement != MonkElement.Lightning &&
            strikeElement != MonkElement.Ice) ||
            enemy == null ||
            crowdControlChance <= 0f ||
            UnityEngine.Random.value > crowdControlChance)
        {
            return;
        }

        Vector3 direction = hitDirection;
        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.0001f)
            direction = enemy.transform.forward;
        direction.Normalize();

        if (strikeElement == MonkElement.Lightning)
        {
            if (!enemy.ApplyCrowdControlStun(lightningStunDuration))
                return;
            EnemyRoarStunVfx stunVfx =
                enemy.GetComponent<EnemyRoarStunVfx>();
            if (stunVfx == null)
                stunVfx = enemy.gameObject.AddComponent<EnemyRoarStunVfx>();
            stunVfx.Play(lightningStunDuration, waveOrigin);
            return;
        }

        if (strikeElement != MonkElement.Ice ||
            !enemy.ApplyCrowdControlStun(
                iceFreezeDuration,
                EnemyCrowdControlMode.Freeze))
        {
            return;
        }

        EnemyDirectionalFreezeVfx freezeVfx =
            enemy.GetComponent<EnemyDirectionalFreezeVfx>();
        if (freezeVfx == null)
        {
            freezeVfx = enemy.gameObject.AddComponent<
                EnemyDirectionalFreezeVfx>();
        }
        freezeVfx.Play(iceFreezeDuration, hitPoint, direction);
    }

    void ShowDebugRange(float radius)
    {
#if UNITY_EDITOR
        if (!showDebug)
            return;

        if (debugRenderer == null)
        {
            debugRenderer = CombatArcDebugRenderer.Create(
                transform,
                "MonkTempleBellShockwaveRangeDebug");
        }

        debugRenderer.ShowCircle(
            transform.position,
            Mathf.Max(0.01f, radius),
            new Color(0.1f, 0.9f, 1f, 0.85f));
#endif
    }
}
