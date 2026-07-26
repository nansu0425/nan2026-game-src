using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(Cloth))]
[DefaultExecutionOrder(1000)]
public sealed class DarkKnightRollClothController : MonoBehaviour
{
    const float UnlimitedDistanceThreshold = float.MaxValue * 0.5f;

    [Header("Roll constraint")]
    [SerializeField, Range(0.05f, 1f)]
    float rollMaxDistanceScale = 0.25f;
    [SerializeField, Range(0f, 1f)]
    float rollDamping = 0.9f;
    [SerializeField, Range(0f, 1f)]
    float rollWorldVelocityScale = 0.05f;
    [SerializeField, Range(0f, 1f)]
    float rollWorldAccelerationScale = 0.05f;
    [SerializeField, Min(0f)]
    float recoveryDuration = 0.2f;
    [SerializeField]
    bool clearTransformMotionDuringRoll = true;

    Cloth targetCloth;
    WebGLTestPlayerController playerController;
    MannyMarkerSyncedLocomotion locomotion;
    ClothSkinningCoefficient[] baselineCoefficients;
    ClothSkinningCoefficient[] workingCoefficients;
    float baselineDamping;
    float baselineWorldVelocityScale;
    float baselineWorldAccelerationScale;
    float recoveryElapsed;
    float currentMaxDistanceScale = 1f;
    bool baselineCaptured;
    bool wasRolling;
    bool recovering;

    public Cloth TargetCloth => targetCloth;
    public bool IsRollConstraintActive => wasRolling || recovering;
    public bool IsAtRollProfile =>
        wasRolling &&
        Mathf.Approximately(
            currentMaxDistanceScale,
            rollMaxDistanceScale);
    public float CurrentMaxDistanceScale => currentMaxDistanceScale;
    public float RollMaxDistanceScale => rollMaxDistanceScale;
    public float RecoveryDuration => recoveryDuration;

    void Awake()
    {
        targetCloth = GetComponent<Cloth>();
        ResolveRollSource();
        CaptureBaseline();
    }

    void OnEnable()
    {
        if (targetCloth == null)
            targetCloth = GetComponent<Cloth>();

        ResolveRollSource();
        CaptureBaseline();
    }

    void LateUpdate()
    {
        if (!EnsureReady())
            return;

        bool rolling = IsRolling();
        if (rolling)
        {
            if (!wasRolling)
                EnterRollProfile();

            if (clearTransformMotionDuringRoll)
                targetCloth.ClearTransformMotion();
        }
        else
        {
            if (wasRolling)
                BeginRecovery();

            if (recovering)
                UpdateRecovery(Time.deltaTime);
        }

        wasRolling = rolling;
    }

    void OnDisable()
    {
        if (baselineCaptured)
            RestoreBaseline();

        wasRolling = false;
        recovering = false;
        recoveryElapsed = 0f;
    }

    void ResolveRollSource()
    {
        if (playerController == null)
            playerController =
                GetComponentInParent<WebGLTestPlayerController>();
        if (locomotion == null)
            locomotion =
                GetComponentInParent<MannyMarkerSyncedLocomotion>();
    }

    bool EnsureReady()
    {
        if (targetCloth == null)
            targetCloth = GetComponent<Cloth>();
        if (playerController == null && locomotion == null)
            ResolveRollSource();
        if (!baselineCaptured)
            CaptureBaseline();

        return targetCloth != null &&
               baselineCaptured &&
               (playerController != null || locomotion != null);
    }

    bool IsRolling()
    {
        if (playerController != null)
            return playerController.IsRolling;

        return locomotion != null && locomotion.IsRolling;
    }

    void CaptureBaseline()
    {
        if (baselineCaptured || targetCloth == null)
            return;

        ClothSkinningCoefficient[] coefficients =
            targetCloth.coefficients;
        if (coefficients == null || coefficients.Length == 0)
            return;

        baselineCoefficients =
            (ClothSkinningCoefficient[])coefficients.Clone();
        workingCoefficients =
            new ClothSkinningCoefficient[baselineCoefficients.Length];
        baselineDamping = targetCloth.damping;
        baselineWorldVelocityScale = targetCloth.worldVelocityScale;
        baselineWorldAccelerationScale =
            targetCloth.worldAccelerationScale;
        baselineCaptured = true;
        currentMaxDistanceScale = 1f;
    }

    void EnterRollProfile()
    {
        recovering = false;
        recoveryElapsed = 0f;
        ApplyProfile(
            rollMaxDistanceScale,
            rollDamping,
            rollWorldVelocityScale,
            rollWorldAccelerationScale);
    }

    void BeginRecovery()
    {
        recovering = true;
        recoveryElapsed = 0f;

        if (recoveryDuration <= 0f)
        {
            RestoreBaseline();
            recovering = false;
        }
    }

    void UpdateRecovery(float deltaTime)
    {
        recoveryElapsed += Mathf.Max(0f, deltaTime);
        float linearProgress = Mathf.Clamp01(
            recoveryElapsed / Mathf.Max(recoveryDuration, 0.0001f));
        float easedProgress =
            linearProgress * linearProgress * (3f - 2f * linearProgress);

        ApplyProfile(
            Mathf.Lerp(
                rollMaxDistanceScale,
                1f,
                easedProgress),
            Mathf.Lerp(
                rollDamping,
                baselineDamping,
                easedProgress),
            Mathf.Lerp(
                rollWorldVelocityScale,
                baselineWorldVelocityScale,
                easedProgress),
            Mathf.Lerp(
                rollWorldAccelerationScale,
                baselineWorldAccelerationScale,
                easedProgress));

        if (linearProgress < 1f)
            return;

        RestoreBaseline();
        recovering = false;
    }

    void ApplyProfile(
        float maxDistanceScale,
        float damping,
        float worldVelocityScale,
        float worldAccelerationScale)
    {
        if (!baselineCaptured || targetCloth == null)
            return;

        float safeScale = Mathf.Clamp01(maxDistanceScale);
        for (int index = 0;
             index < baselineCoefficients.Length;
             index++)
        {
            ClothSkinningCoefficient coefficient =
                baselineCoefficients[index];
            float maxDistance = coefficient.maxDistance;
            if (maxDistance > 0f &&
                maxDistance < UnlimitedDistanceThreshold)
            {
                coefficient.maxDistance = maxDistance * safeScale;
            }

            workingCoefficients[index] = coefficient;
        }

        targetCloth.coefficients = workingCoefficients;
        targetCloth.damping = Mathf.Clamp01(damping);
        targetCloth.worldVelocityScale =
            Mathf.Clamp01(worldVelocityScale);
        targetCloth.worldAccelerationScale =
            Mathf.Clamp01(worldAccelerationScale);
        currentMaxDistanceScale = safeScale;
    }

    void RestoreBaseline()
    {
        if (!baselineCaptured || targetCloth == null)
            return;

        targetCloth.coefficients = baselineCoefficients;
        targetCloth.damping = baselineDamping;
        targetCloth.worldVelocityScale =
            baselineWorldVelocityScale;
        targetCloth.worldAccelerationScale =
            baselineWorldAccelerationScale;
        currentMaxDistanceScale = 1f;
    }
}
