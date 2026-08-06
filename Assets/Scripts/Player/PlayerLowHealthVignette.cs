using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Presents a dark-crimson, irregular screen-edge warning while the player is
/// at low health. Damage below the threshold produces a strong pulse while a
/// quieter breathing edge remains until the player heals above the threshold.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerHealth))]
public sealed class PlayerLowHealthVignette : MonoBehaviour
{
    const string ShaderResourcePath = "UI/PlayerLowHealthVignette";
    const int CanvasSortingOrder = 25000;

    static readonly int IntensityId = Shader.PropertyToID("_Intensity");
    static readonly int SeverityId = Shader.PropertyToID("_Severity");

    [Header("Activation")]
    [SerializeField, Range(0.05f, 0.95f)]
    float healthThreshold = 0.5f;

    [Header("Persistent low-health edge")]
    [SerializeField, Range(0f, 1f)] float thresholdOpacity = 0.08f;
    [SerializeField, Range(0f, 1f)] float criticalOpacity = 0.19f;
    [SerializeField, Min(0.2f)] float breathingPeriod = 2.3f;
    [SerializeField, Range(0f, 0.4f)] float breathingAmount = 0.025f;

    [Header("Damage pulse")]
    [SerializeField, Range(0f, 1f)] float thresholdHitOpacity = 0.24f;
    [SerializeField, Range(0f, 1f)] float criticalHitOpacity = 0.32f;
    [SerializeField, Min(0f)] float pulseAttackDuration = 0.1f;
    [SerializeField, Min(0f)] float pulseHoldDuration = 0.03f;
    [SerializeField, Min(0.01f)] float pulseFadeDuration = 0.65f;
    [SerializeField, Min(0.01f)] float healedFadeDuration = 0.4f;

    PlayerHealth health;
    Canvas vignetteCanvas;
    Image vignetteImage;
    Material runtimeMaterial;
    float healthRatio = 1f;
    float damagePulseStartedAt;
    bool damagePulseActive;

    public bool IsLowHealth { get; private set; }
    public float CurrentIntensity { get; private set; }
    public bool HasOverlay =>
        vignetteCanvas != null &&
        vignetteImage != null &&
        runtimeMaterial != null;

    void Awake()
    {
        health = GetComponent<PlayerHealth>();
        BuildOverlay();
        ApplyIntensity(0f, 0f);
    }

    void OnEnable()
    {
        if (health == null)
            health = GetComponent<PlayerHealth>();
        if (health == null)
            return;

        health.HealthChanged += OnHealthChanged;
        health.Damaged += OnDamaged;
        OnHealthChanged(health.Current, health.Max);
    }

    void OnDisable()
    {
        if (health != null)
        {
            health.HealthChanged -= OnHealthChanged;
            health.Damaged -= OnDamaged;
        }

        damagePulseActive = false;
        CurrentIntensity = 0f;
        if (vignetteCanvas != null)
            vignetteCanvas.enabled = false;
    }

    void OnDestroy()
    {
        if (runtimeMaterial != null)
            Destroy(runtimeMaterial);
        runtimeMaterial = null;
    }

    void Update()
    {
        if (!HasOverlay)
            return;

        float severity = IsLowHealth
            ? Mathf.InverseLerp(healthThreshold, 0.05f, healthRatio)
            : 0f;
        float targetIntensity = 0f;
        if (IsLowHealth)
        {
            float breathingPhase =
                Time.unscaledTime * Mathf.PI * 2f /
                Mathf.Max(0.2f, breathingPeriod);
            float breathing = 0.5f + Mathf.Sin(breathingPhase) * 0.5f;
            float persistentOpacity = Mathf.Lerp(
                thresholdOpacity,
                criticalOpacity,
                severity);
            targetIntensity = persistentOpacity * Mathf.Lerp(
                1f - breathingAmount,
                1f + breathingAmount,
                breathing);
        }

        if (damagePulseActive)
        {
            float age = Time.unscaledTime - damagePulseStartedAt;
            float envelope = EvaluatePulse(age);
            float hitOpacity = Mathf.Lerp(
                thresholdHitOpacity,
                criticalHitOpacity,
                severity);
            targetIntensity = Mathf.Max(
                targetIntensity,
                hitOpacity * envelope);
            if (envelope <= 0f)
                damagePulseActive = false;
        }

        if (!IsLowHealth && !damagePulseActive)
        {
            CurrentIntensity = Mathf.MoveTowards(
                CurrentIntensity,
                0f,
                Time.unscaledDeltaTime /
                Mathf.Max(0.01f, healedFadeDuration));
        }
        else
        {
            CurrentIntensity = targetIntensity;
        }

        ApplyIntensity(CurrentIntensity, severity);
    }

    void OnHealthChanged(float current, float maximum)
    {
        healthRatio = maximum > 0f
            ? Mathf.Clamp01(current / maximum)
            : 0f;
        IsLowHealth =
            current > 0f &&
            healthRatio <= healthThreshold;
        if (!IsLowHealth)
            damagePulseActive = false;
    }

    void OnDamaged(PlayerHealth _, DamageInfo __)
    {
        if (!IsLowHealth)
            return;

        damagePulseStartedAt = Time.unscaledTime;
        damagePulseActive = true;
    }

    float EvaluatePulse(float age)
    {
        float safeAttack = Mathf.Max(0f, pulseAttackDuration);
        float safeHold = Mathf.Max(0f, pulseHoldDuration);
        float safeFade = Mathf.Max(0.01f, pulseFadeDuration);
        if (safeAttack > 0f && age < safeAttack)
            return Mathf.SmoothStep(0f, 1f, age / safeAttack);

        float fadeAge = age - safeAttack - safeHold;
        if (fadeAge <= 0f)
            return 1f;
        if (fadeAge >= safeFade)
            return 0f;
        return 1f - Mathf.SmoothStep(0f, 1f, fadeAge / safeFade);
    }

    void BuildOverlay()
    {
        Shader shader = Resources.Load<Shader>(ShaderResourcePath);
        if (shader == null)
        {
            Debug.LogWarning(
                "[PlayerLowHealthVignette] Vignette shader was not found " +
                $"at Resources/{ShaderResourcePath}.",
                this);
            return;
        }

        runtimeMaterial = new Material(shader)
        {
            name = "PlayerLowHealthVignette_Runtime",
            hideFlags = HideFlags.HideAndDontSave
        };

        GameObject canvasObject = new(
            "PlayerLowHealthVignetteCanvas",
            typeof(RectTransform),
            typeof(Canvas));
        canvasObject.hideFlags = HideFlags.DontSave;
        canvasObject.transform.SetParent(transform, false);
        vignetteCanvas = canvasObject.GetComponent<Canvas>();
        vignetteCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        vignetteCanvas.sortingOrder = CanvasSortingOrder;
        vignetteCanvas.pixelPerfect = false;

        GameObject imageObject = new(
            "DarkCrimsonVignette",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image));
        imageObject.hideFlags = HideFlags.DontSave;
        imageObject.transform.SetParent(canvasObject.transform, false);
        RectTransform imageRect = imageObject.GetComponent<RectTransform>();
        imageRect.anchorMin = Vector2.zero;
        imageRect.anchorMax = Vector2.one;
        imageRect.offsetMin = Vector2.zero;
        imageRect.offsetMax = Vector2.zero;

        vignetteImage = imageObject.GetComponent<Image>();
        vignetteImage.raycastTarget = false;
        vignetteImage.maskable = false;
        vignetteImage.color = Color.white;
        vignetteImage.material = runtimeMaterial;
        vignetteCanvas.enabled = false;
    }

    void ApplyIntensity(float intensity, float severity)
    {
        if (runtimeMaterial == null)
            return;

        float safeIntensity = Mathf.Clamp01(intensity);
        runtimeMaterial.SetFloat(IntensityId, safeIntensity);
        runtimeMaterial.SetFloat(SeverityId, Mathf.Clamp01(severity));
        if (vignetteCanvas != null)
            vignetteCanvas.enabled = safeIntensity > 0.001f;
    }
}
