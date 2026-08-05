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
        LayerMask targetLayers,
        bool showShockwaveDebug,
        Action<MonkTempleBellShockwave> releaseAction = null)
    {
        owner = skillOwner;
        maximumRadius = Mathf.Max(0.01f, radius);
        damage = Mathf.Max(0f, shockwaveDamage);
        expansionDuration = Mathf.Max(0.01f, duration);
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
        }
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
