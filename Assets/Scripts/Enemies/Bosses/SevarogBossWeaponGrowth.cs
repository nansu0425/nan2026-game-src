using System;
using UnityEngine;

/// <summary>
/// Grows Sevarog's hammer during the F2 counter preparation so its blade
/// visually reaches the configured sector radius. Gameplay damage remains
/// owned by <see cref="SevarogBossCombat"/>.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-50)]
public sealed class SevarogBossWeaponGrowth : MonoBehaviour
{
    [Header("Bindings")]
    [SerializeField] Transform weaponRoot;
    [SerializeField] SevarogFxController fx;

    [Header("Counter growth")]
    [SerializeField, Min(1f)] float maximumUniformScale = 2.5f;
    [SerializeField] AnimationCurve growthCurve =
        AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

    [Header("Return to normal")]
    [SerializeField, Min(0.05f)] float postSwingShrinkDuration = 0.34f;
    [SerializeField, Min(0.05f)] float groggyShrinkDuration = 0.58f;
    [SerializeField] AnimationCurve shrinkCurve =
        AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

    Transform radiusOrigin;
    Vector3 baseLocalScale = Vector3.one;
    float growthStartedAt;
    float growthDuration = 1f;
    float targetRadius;
    float targetScale = 1f;
    float currentScale = 1f;
    bool growing;
    bool locked;
    bool shrinking;
    float shrinkStartedAt;
    float shrinkDuration;
    float shrinkStartScale = 1f;

    public float CurrentScale => currentScale;
    public bool IsShrinking => shrinking;

    void Awake()
    {
        ResolveBindings();
        CaptureBaseScale();
    }

    void OnDisable() => ResetGrowth();

    public void BeginGrowth(float duration, float sectorRadius)
    {
        ResolveBindings();
        CaptureBaseScale();
        growthStartedAt = Time.time;
        growthDuration = Mathf.Max(0.01f, duration);
        targetRadius = Mathf.Max(0.1f, sectorRadius);
        targetScale = 1f;
        currentScale = 1f;
        locked = false;
        shrinking = false;
        growing = weaponRoot != null;
        ApplyScale(1f);
    }

    public void LockGrowth()
    {
        if (!growing)
            return;
        targetScale = CalculateRequiredScale();
        locked = true;
        ApplyScale(targetScale);
    }

    public void ResetGrowth()
    {
        growing = false;
        locked = false;
        shrinking = false;
        targetScale = 1f;
        currentScale = 1f;
        if (weaponRoot != null)
            weaponRoot.localScale = baseLocalScale;
        fx?.SetCounterWeaponEffectScale(1f);
    }

    public void BeginPostSwingShrink() =>
        BeginShrink(postSwingShrinkDuration);

    public void BeginGroggyShrink() =>
        BeginShrink(groggyShrinkDuration);

    void BeginShrink(float duration)
    {
        ResolveBindings();
        if (weaponRoot == null || currentScale <= 1.001f)
        {
            ResetGrowth();
            return;
        }

        growing = false;
        locked = false;
        shrinking = true;
        shrinkStartedAt = Time.time;
        shrinkDuration = Mathf.Max(0.05f, duration);
        shrinkStartScale = currentScale;
    }

    void LateUpdate()
    {
        if (weaponRoot == null)
            return;

        if (shrinking)
        {
            float shrinkProgress = Mathf.Clamp01(
                (Time.time - shrinkStartedAt) / shrinkDuration);
            float curved = shrinkCurve != null && shrinkCurve.length > 0
                ? Mathf.Clamp01(shrinkCurve.Evaluate(shrinkProgress))
                : shrinkProgress;
            ApplyScale(Mathf.Lerp(shrinkStartScale, 1f, curved));
            if (shrinkProgress >= 1f)
                ResetGrowth();
            return;
        }
        if (!growing)
            return;

        if (!locked)
            targetScale = CalculateRequiredScale();
        float progress = locked
            ? 1f
            : Mathf.Clamp01((Time.time - growthStartedAt) / growthDuration);
        float curvedProgress = growthCurve != null && growthCurve.length > 0
            ? Mathf.Clamp01(growthCurve.Evaluate(progress))
            : progress;
        ApplyScale(Mathf.LerpUnclamped(1f, targetScale, curvedProgress));
    }

    float CalculateRequiredScale()
    {
        if (weaponRoot == null || radiusOrigin == null)
            return 1f;

        // Read the authored socket at unit weapon scale. This keeps the final
        // blade reach accurate even while the wind-up animation moves the hand.
        weaponRoot.localScale = baseLocalScale;
        if (!SevarogParticleSocketBinding.TryGetWorldSocketPose(
                transform, "Weapon_01", out Vector3 bladeTip, out _))
        {
            return 1f;
        }

        Vector3 pivotOffset = weaponRoot.position - radiusOrigin.position;
        Vector3 bladeVector = bladeTip - weaponRoot.position;
        pivotOffset.y = 0f;
        bladeVector.y = 0f;
        float bladeSqrLength = bladeVector.sqrMagnitude;
        if (bladeSqrLength <= 0.0001f)
            return 1f;

        // Solve |pivot + blade * scale| = radius for the positive scale.
        float pivotDotBlade = Vector3.Dot(pivotOffset, bladeVector);
        float discriminant = pivotDotBlade * pivotDotBlade -
            bladeSqrLength *
            (pivotOffset.sqrMagnitude - targetRadius * targetRadius);
        if (discriminant <= 0f)
            return maximumUniformScale;
        float scale = (-pivotDotBlade + Mathf.Sqrt(discriminant)) /
            bladeSqrLength;
        return Mathf.Clamp(scale, 1f, maximumUniformScale);
    }

    void ApplyScale(float scale)
    {
        currentScale = Mathf.Clamp(scale, 1f, maximumUniformScale);
        if (weaponRoot != null)
            weaponRoot.localScale = baseLocalScale * currentScale;
        fx?.SetCounterWeaponEffectScale(currentScale);
    }

    void ResolveBindings()
    {
        if (radiusOrigin == null)
        {
            SevarogBossController boss =
                GetComponentInParent<SevarogBossController>();
            radiusOrigin = boss != null ? boss.transform : transform;
        }
        if (fx == null)
            fx = GetComponentInChildren<SevarogFxController>(true) ??
                GetComponentInParent<SevarogFxController>();
        if (weaponRoot != null)
            return;
        foreach (Transform candidate in GetComponentsInChildren<Transform>(true))
        {
            if (candidate.name.Equals(
                    "weapon_r", StringComparison.OrdinalIgnoreCase))
            {
                weaponRoot = candidate;
                break;
            }
        }
    }

    void CaptureBaseScale()
    {
        if (weaponRoot != null && !growing)
            baseLocalScale = weaponRoot.localScale;
    }
}
