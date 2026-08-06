using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Q 표효의 왜곡 파면에 맞춰 적을 한 번씩 짧게 기절시킨다.
/// 데미지와 밀치기는 주지 않으며, 화면 왜곡 링의 확장 곡선을 그대로 사용한다.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(610)]
public sealed class DarkKnightRoarCombat : MonoBehaviour
{
    const int HitBufferSize = 64;
    const float VisualRadiusOvershoot = 1.035f;

    [Header("Roar crowd control")]
    [SerializeField, Min(0.05f)] float stunDuration = 2f;
    [SerializeField, Min(0.01f)] float waveBandThickness = 0.3f;

    [Header("Targeting")]
    [SerializeField] LayerMask targetLayers = 1 << 8;

    readonly Collider[] hitBuffer = new Collider[HitBufferSize];
    readonly HashSet<ICrowdControlReceiver> hitEnemies = new();
    readonly HashSet<ICounterWindowReceiver> counterCandidates = new();

    DarkKnightRoarVfx roarVfx;
    DarkKnightGroundScorchVfx groundScorchVfx;
    WebGLTestPlayerController playerController;
    PlayerAugmentStats augmentStats;
    bool subscribed;
    bool waveActive;
    float waveStartedAt;
    float previousRadius;
    Vector3 waveOrigin;
    int triggerCount;
    int hitCount;
    float lastHitWaveRadius;

    public bool IsWaveActive => waveActive;
    public int TriggerCount => triggerCount;
    public int HitCount => hitCount;
    public float CurrentRadius => previousRadius;
    public float LastHitWaveRadius => lastHitWaveRadius;
    public float StunDuration =>
        stunDuration *
        (augmentStats != null ? augmentStats.QStunDurationMultiplier : 1f);
    public float MaximumRadius =>
        (groundScorchVfx != null
            ? groundScorchVfx.RoarImpactDistortionMaximumRadius
            : roarVfx != null
                ? roarVfx.MaximumRadius
                : 5f) *
        VisualRadiusOvershoot;

    void Awake()
    {
        ResolveDependencies();
    }

    void OnEnable()
    {
        ResolveDependencies();
        Subscribe();
    }

    void OnDisable()
    {
        Unsubscribe();
        waveActive = false;
        hitEnemies.Clear();
        ClearHitBuffer();
    }

    void OnValidate()
    {
        stunDuration = Mathf.Max(0.05f, stunDuration);
        waveBandThickness = Mathf.Max(0.01f, waveBandThickness);
    }

    void LateUpdate()
    {
        ResolveDependencies();
        Subscribe();
        UpdateWave();
    }

    void ResolveDependencies()
    {
        if (roarVfx == null)
        {
            roarVfx =
                GetComponent<DarkKnightRoarVfx>() ??
                GetComponentInParent<DarkKnightRoarVfx>();
        }

        if (groundScorchVfx == null)
        {
            groundScorchVfx =
                GetComponent<DarkKnightGroundScorchVfx>() ??
                GetComponentInParent<DarkKnightGroundScorchVfx>();
        }
        if (augmentStats == null)
            augmentStats = FindFirstObjectByType<PlayerAugmentStats>();
        if (playerController == null)
            playerController = GetComponentInParent<WebGLTestPlayerController>();
    }

    void Subscribe()
    {
        if (subscribed || roarVfx == null)
            return;

        roarVfx.EffectStarted += BeginWave;
        if (playerController != null)
            playerController.RoarStarted += ReserveOpenCounterWindow;
        subscribed = true;
    }

    void Unsubscribe()
    {
        if (!subscribed)
            return;

        if (roarVfx != null)
            roarVfx.EffectStarted -= BeginWave;
        if (playerController != null)
            playerController.RoarStarted -= ReserveOpenCounterWindow;
        subscribed = false;
    }

    void ReserveOpenCounterWindow()
    {
        int overlapCount = Physics.OverlapSphereNonAlloc(
            transform.position,
            MaximumRadius + waveBandThickness,
            hitBuffer,
            targetLayers,
            QueryTriggerInteraction.Ignore);
        counterCandidates.Clear();
        for (int index = 0; index < overlapCount; index++)
        {
            Collider candidate = hitBuffer[index];
            hitBuffer[index] = null;
            if (candidate == null)
                continue;

            ICounterWindowReceiver receiver =
                candidate.GetComponentInParent<ICounterWindowReceiver>();
            if (receiver == null || !counterCandidates.Add(receiver))
                continue;
            receiver.TryReserveCounter();
        }
        for (int index = overlapCount; index < hitBuffer.Length; index++)
        {
            if (hitBuffer[index] == null)
                break;
            hitBuffer[index] = null;
        }
    }

    void BeginWave()
    {
        waveOrigin = roarVfx != null
            ? roarVfx.LastOrigin
            : transform.position;
        waveStartedAt = Time.unscaledTime;
        previousRadius = 0f;
        lastHitWaveRadius = 0f;
        hitCount = 0;
        triggerCount++;
        hitEnemies.Clear();
        ClearHitBuffer();
        waveActive = true;
        UpdateWave();
    }

    void UpdateWave()
    {
        if (!waveActive)
            return;

        float progress;
        float currentRadius;
        if (groundScorchVfx != null &&
            groundScorchVfx.TryGetActiveRoarImpactWave(
                out Vector3 visualOrigin,
                out float visualRadius,
                out float visualProgress))
        {
            waveOrigin = visualOrigin;
            currentRadius = visualRadius;
            progress = visualProgress;
        }
        else
        {
            float duration = groundScorchVfx != null
                ? groundScorchVfx.RoarImpactDistortionDuration
                : 0.82f;
            progress = Mathf.Clamp01(
                (Time.unscaledTime - waveStartedAt) /
                Mathf.Max(duration, 0.001f));
            float easedProgress =
                Mathf.SmoothStep(0f, 1f, progress);
            currentRadius =
                MaximumRadius *
                Mathf.Lerp(
                    0.035f / VisualRadiusOvershoot,
                    1f,
                    easedProgress);
        }

        currentRadius = Mathf.Max(previousRadius, currentRadius);
        ApplyStun(previousRadius, currentRadius);
        previousRadius = currentRadius;

        if (progress < 1f)
            return;

        waveActive = false;
        ClearHitBuffer();
    }

    void ApplyStun(float fromRadius, float toRadius)
    {
        int overlapCount = Physics.OverlapSphereNonAlloc(
            waveOrigin,
            toRadius + waveBandThickness,
            hitBuffer,
            targetLayers,
            QueryTriggerInteraction.Ignore);
        float innerRadius =
            Mathf.Max(0f, fromRadius - waveBandThickness);
        float outerRadius = toRadius + waveBandThickness;

        for (int index = 0; index < overlapCount; index++)
        {
            Collider candidate = hitBuffer[index];
            hitBuffer[index] = null;
            if (candidate == null)
                continue;

            ICrowdControlReceiver enemy =
                candidate.GetComponentInParent<ICrowdControlReceiver>();
            if (enemy == null || hitEnemies.Contains(enemy))
                continue;

            Vector3 sampleOrigin = waveOrigin;
            sampleOrigin.y = candidate.bounds.center.y;
            Vector3 offset =
                candidate.ClosestPoint(sampleOrigin) - sampleOrigin;
            offset.y = 0f;
            float distance = offset.magnitude;
            if (distance < innerRadius || distance > outerRadius)
                continue;

            hitEnemies.Add(enemy);
            if (!enemy.ApplyCrowdControlStun(StunDuration))
                continue;

            EnemyRoarStunVfx feedback =
                enemy.CrowdControlTransform.GetComponent<EnemyRoarStunVfx>();
            if (feedback == null)
            {
                feedback = enemy.CrowdControlTransform.gameObject.AddComponent<
                    EnemyRoarStunVfx>();
            }
            feedback.Play(StunDuration, waveOrigin);

            hitCount++;
            lastHitWaveRadius = toRadius;
        }

        for (int index = overlapCount; index < hitBuffer.Length; index++)
        {
            if (hitBuffer[index] == null)
                break;
            hitBuffer[index] = null;
        }
    }

    void ClearHitBuffer()
    {
        for (int index = 0; index < hitBuffer.Length; index++)
            hitBuffer[index] = null;
    }
}
