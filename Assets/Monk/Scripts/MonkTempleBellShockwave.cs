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
    Camera distortionCamera;
    float distortionSeed;

    public void Configure(
        WebGLTestPlayerController skillOwner,
        float radius,
        float shockwaveDamage,
        float duration,
        LayerMask targetLayers,
        bool showShockwaveDebug)
    {
        owner = skillOwner;
        maximumRadius = Mathf.Max(0.01f, radius);
        damage = Mathf.Max(0f, shockwaveDamage);
        expansionDuration = Mathf.Max(0.01f, duration);
        enemyLayers = targetLayers;
        showDebug = showShockwaveDebug;
        age = 0f;
        previousRadius = 0f;
        distortionCamera = Camera.main;
        distortionSeed = Mathf.Repeat(
            Mathf.Abs(GetInstanceID()) * 0.6180339f,
            1f);
        DarkKnightImpactDistortionRuntime.RequestWarmup(distortionCamera);
        ShowDebugRange(0.01f);
    }

    void Update()
    {
        age += Time.deltaTime;
        float progress = Mathf.Clamp01(age / expansionDuration);
        float currentRadius = maximumRadius * progress;
        ApplyExpandingRingDamage(previousRadius, currentRadius);
        SubmitDistortion(progress);
        ShowDebugRange(currentRadius);
        previousRadius = currentRadius;

        if (progress >= 1f)
            Destroy(gameObject);
    }

    void SubmitDistortion(float progress)
    {
        if (distortionCamera == null)
            distortionCamera = Camera.main;
        MonkTempleBellDistortion.Submit(
            this,
            distortionCamera,
            transform.position,
            maximumRadius,
            progress,
            distortionSeed);
    }

    void OnDestroy()
    {
        MonkTempleBellDistortion.Clear(this);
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
                    owner != null ? owner.gameObject : gameObject,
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
