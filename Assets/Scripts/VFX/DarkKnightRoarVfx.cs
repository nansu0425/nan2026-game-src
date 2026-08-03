using System;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Q 입력에서 애니메이션과 독립적으로 실행되는 다크나이트 포효 연출.
/// 생성형 흑백 마스크를 붉은 HDR 가산 합성으로 렌더링한다.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(540)]
public sealed class DarkKnightRoarVfx : MonoBehaviour
{
    const string ShaderResourcePath =
        "VFX/Roar/Dark/DarkRoarAdditive";
    const string RingTextureResourcePath =
        "VFX/Roar/Dark/Textures/T_DarkRoarRing";
    const string BurstTextureResourcePath =
        "VFX/Roar/Dark/Textures/T_DarkRoarBurst";

    static readonly int OpacityProperty =
        Shader.PropertyToID("_Opacity");

    [Header("Roar footprint")]
    [SerializeField, Min(0.5f)] float maximumRadius = 5f;
    [SerializeField, Min(0f)] float groundOffset = 0.055f;

    [Header("Distortion-first timing")]
    [SerializeField, Min(0f)] float visualDelay = 0.055f;
    [SerializeField, Min(0.05f)] float ringDuration = 0.72f;
    [SerializeField, Min(0.05f)] float burstDuration = 0.16f;
    [SerializeField, Min(0.05f)] float flashDuration = 0.1f;
    [SerializeField, Min(0f)] float echoDelay = 0.11f;

    [Header("Subtle crimson accent")]
    [SerializeField] bool enableCrimsonRings;
    [SerializeField, ColorUsage(true, true)]
    Color ringColor = new(1.65f, 0.006f, 0.001f, 1f);
    [SerializeField, ColorUsage(true, true)]
    Color burstColor = new(1.2f, 0.004f, 0.001f, 1f);
    [SerializeField, Range(0.1f, 12f)] float ringIntensity = 1.35f;
    [SerializeField, Range(0.1f, 12f)] float burstIntensity = 1f;
    [SerializeField, Range(0f, 1f)] float ringPeakOpacity = 0.3f;
    [SerializeField, Range(0f, 1f)] float echoPeakOpacity = 0.08f;
    [SerializeField, Range(0f, 1f)] float burstPeakOpacity = 0.12f;
    [SerializeField, Range(0f, 1f)] float flashPeakOpacity = 0.08f;

    WebGLTestPlayerController playerController;
    PlayerAugmentStats augmentStats;
    DarkKnightGroundScorchVfx groundScorchVfx;
    GameObject runtimeRoot;
    Transform mainRing;
    Transform echoRing;
    Transform groundBurst;
    Transform chestFlash;
    Mesh horizontalQuad;
    Mesh verticalQuad;
    MeshRenderer mainRingRenderer;
    MeshRenderer echoRingRenderer;
    MeshRenderer groundBurstRenderer;
    MeshRenderer chestFlashRenderer;
    Material ringMaterial;
    Material burstMaterial;
    MaterialPropertyBlock propertyBlock;
    float effectStartedAt;
    bool subscribed;
    bool effectActive;
    bool runtimeReady;
    int triggerCount;
    Vector3 lastOrigin;
    bool lastDistortionTriggered;

    public event Action EffectStarted;

    public bool IsEffectActive => effectActive;
    public bool IsRuntimeReady => runtimeReady;
    public int TriggerCount => triggerCount;
    public float MaximumRadius =>
        maximumRadius *
        (augmentStats != null ? augmentStats.QStunRadiusMultiplier : 1f);
    public Vector3 LastOrigin => lastOrigin;
    public bool LastDistortionTriggered => lastDistortionTriggered;

    void Awake()
    {
        ResolveDependencies();
    }

    void OnEnable()
    {
        ResolveDependencies();
        Subscribe();
        if (Application.isPlaying)
            EnsureRuntimeObjects();
    }

    void OnDisable()
    {
        Unsubscribe();
        StopEffect();
    }

    void OnDestroy()
    {
        Unsubscribe();
        DestroyRuntimeObjects();
    }

    void OnValidate()
    {
        maximumRadius = Mathf.Max(0.5f, maximumRadius);
        groundOffset = Mathf.Max(0f, groundOffset);
        visualDelay = Mathf.Max(0f, visualDelay);
        ringDuration = Mathf.Max(0.05f, ringDuration);
        burstDuration = Mathf.Max(0.05f, burstDuration);
        flashDuration = Mathf.Max(0.05f, flashDuration);
        echoDelay = Mathf.Max(0f, echoDelay);
        ringPeakOpacity = Mathf.Clamp01(ringPeakOpacity);
        echoPeakOpacity = Mathf.Clamp01(echoPeakOpacity);
        burstPeakOpacity = Mathf.Clamp01(burstPeakOpacity);
        flashPeakOpacity = Mathf.Clamp01(flashPeakOpacity);
    }

    void LateUpdate()
    {
        if (!Application.isPlaying)
            return;

        if (!runtimeReady)
        {
            ResolveDependencies();
            Subscribe();
            EnsureRuntimeObjects();
        }

        if (!effectActive || !runtimeReady)
            return;

        UpdateEffect(Time.time - effectStartedAt);
    }

    void ResolveDependencies()
    {
        if (playerController == null)
            playerController =
                GetComponentInParent<WebGLTestPlayerController>();
        if (augmentStats == null)
            augmentStats = FindFirstObjectByType<PlayerAugmentStats>();
        if (groundScorchVfx == null)
            groundScorchVfx =
                GetComponent<DarkKnightGroundScorchVfx>() ??
                GetComponentInParent<DarkKnightGroundScorchVfx>();
    }

    void Subscribe()
    {
        if (subscribed || playerController == null)
            return;

        playerController.RoarPerformed += Play;
        subscribed = true;
    }

    void Unsubscribe()
    {
        if (!subscribed)
            return;

        if (playerController != null)
            playerController.RoarPerformed -= Play;
        subscribed = false;
    }

    void EnsureRuntimeObjects()
    {
        if (runtimeReady)
            return;

        Shader shader = Resources.Load<Shader>(ShaderResourcePath);
        Texture2D ringTexture =
            Resources.Load<Texture2D>(RingTextureResourcePath);
        Texture2D burstTexture =
            Resources.Load<Texture2D>(BurstTextureResourcePath);
        if (shader == null || ringTexture == null || burstTexture == null)
        {
            Debug.LogError(
                "Dark roar VFX resources are missing.",
                this);
            return;
        }

        ringMaterial = CreateMaterial(
            shader,
            ringTexture,
            ringColor,
            ringIntensity,
            "MI_DarkRoarRing_Runtime");
        burstMaterial = CreateMaterial(
            shader,
            burstTexture,
            burstColor,
            burstIntensity,
            "MI_DarkRoarBurst_Runtime");
        propertyBlock = new MaterialPropertyBlock();
        horizontalQuad = CreateQuadMesh(false, "DarkRoarHorizontalQuad");
        verticalQuad = CreateQuadMesh(true, "DarkRoarVerticalQuad");

        runtimeRoot = new GameObject("DarkKnightRoarVFX_Runtime")
        {
            hideFlags = HideFlags.DontSave
        };
        mainRing = CreateEffectObject(
            "MainRing",
            horizontalQuad,
            ringMaterial,
            24,
            out mainRingRenderer);
        echoRing = CreateEffectObject(
            "EchoRing",
            horizontalQuad,
            ringMaterial,
            23,
            out echoRingRenderer);
        groundBurst = CreateEffectObject(
            "GroundBurst",
            horizontalQuad,
            burstMaterial,
            25,
            out groundBurstRenderer);
        chestFlash = CreateEffectObject(
            "ChestFlash",
            verticalQuad,
            burstMaterial,
            26,
            out chestFlashRenderer);

        runtimeReady = true;
        SetAllRenderersEnabled(false);
    }

    Material CreateMaterial(
        Shader shader,
        Texture texture,
        Color color,
        float intensity,
        string materialName)
    {
        Material material = new(shader)
        {
            name = materialName,
            renderQueue = 3025
        };
        material.SetTexture("_MainTex", texture);
        material.SetColor("_EmissionColor", color);
        material.SetFloat("_EmissionIntensity", intensity);
        material.SetFloat("_MaskPower", 0.8f);
        material.SetFloat("_Opacity", 0f);
        return material;
    }

    Transform CreateEffectObject(
        string objectName,
        Mesh mesh,
        Material material,
        int sortingOrder,
        out MeshRenderer meshRenderer)
    {
        GameObject effectObject = new(objectName)
        {
            hideFlags = HideFlags.DontSave
        };
        Transform effectTransform = effectObject.transform;
        effectTransform.SetParent(runtimeRoot.transform, false);

        MeshFilter meshFilter = effectObject.AddComponent<MeshFilter>();
        meshFilter.sharedMesh = mesh;
        meshRenderer = effectObject.AddComponent<MeshRenderer>();
        meshRenderer.sharedMaterial = material;
        meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
        meshRenderer.receiveShadows = false;
        meshRenderer.lightProbeUsage = LightProbeUsage.Off;
        meshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        meshRenderer.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
        meshRenderer.sortingOrder = sortingOrder;
        meshRenderer.enabled = false;
        return effectTransform;
    }

    public void Play()
    {
        if (!Application.isPlaying)
            return;

        EnsureRuntimeObjects();
        if (!runtimeReady || playerController == null)
            return;

        lastOrigin =
            playerController.transform.position +
            Vector3.up * groundOffset;
        lastDistortionTriggered =
            groundScorchVfx != null &&
            groundScorchVfx.PlayRoarImpactDistortion(lastOrigin);
        runtimeRoot.transform.SetPositionAndRotation(
            lastOrigin,
            Quaternion.identity);
        mainRing.localPosition = Vector3.zero;
        echoRing.localPosition = Vector3.up * 0.012f;
        groundBurst.localPosition = Vector3.up * 0.024f;
        chestFlash.localPosition =
            Vector3.up * Mathf.Max(0.7f, MaximumRadius * 0.28f);
        mainRing.localRotation = Quaternion.identity;
        echoRing.localRotation =
            Quaternion.Euler(0f, triggerCount * 43f, 0f);
        groundBurst.localRotation =
            Quaternion.Euler(0f, triggerCount * -29f, 0f);

        effectStartedAt = Time.time;
        triggerCount++;
        effectActive = true;
        SetAllRenderersEnabled(true);
        UpdateEffect(0f);
        EffectStarted?.Invoke();
    }

    void UpdateEffect(float age)
    {
        float visualAge = age - visualDelay;
        if (visualAge < 0f)
        {
            SetAllRenderersEnabled(false);
            return;
        }

        float ringProgress =
            Mathf.Clamp01(visualAge / ringDuration);
        float ringRadius =
            Mathf.Lerp(
                0.25f,
                MaximumRadius,
                Mathf.SmoothStep(0f, 1f, ringProgress));
        mainRing.localScale =
            Vector3.one * ringRadius * 2f;
        float ringOpacity =
            enableCrimsonRings
                ? SmoothAppear(ringProgress, 0.075f) *
                  (1f - Mathf.SmoothStep(0.62f, 1f, ringProgress)) *
                  ringPeakOpacity
                : 0f;
        SetOpacity(mainRingRenderer, ringOpacity);

        float echoAge = visualAge - echoDelay;
        float echoProgress =
            Mathf.Clamp01(
                echoAge / Mathf.Max(ringDuration - echoDelay, 0.05f));
        float echoRadius =
            Mathf.Lerp(
                0.3f,
                MaximumRadius * 1.03f,
                Mathf.SmoothStep(0f, 1f, echoProgress));
        echoRing.localScale =
            Vector3.one * echoRadius * 2f;
        float echoOpacity =
            enableCrimsonRings && echoAge >= 0f
                ? SmoothAppear(echoProgress, 0.09f) *
                  (1f - Mathf.SmoothStep(0.52f, 1f, echoProgress)) *
                  echoPeakOpacity
                : 0f;
        SetOpacity(echoRingRenderer, echoOpacity);

        float burstProgress =
            Mathf.Clamp01(visualAge / burstDuration);
        float burstRadius =
            Mathf.Lerp(
                0.45f,
                MaximumRadius * 0.32f,
                EaseOutCubic(burstProgress));
        groundBurst.localScale =
            Vector3.one * burstRadius * 2f;
        groundBurst.localRotation *=
            Quaternion.Euler(0f, Time.deltaTime * 22f, 0f);
        float burstOpacity =
            SmoothAppear(burstProgress, 0.035f) *
            Mathf.Pow(1f - burstProgress, 2.2f) *
            burstPeakOpacity;
        SetOpacity(groundBurstRenderer, burstOpacity);

        float flashProgress =
            Mathf.Clamp01(visualAge / flashDuration);
        float flashSize =
            Mathf.Lerp(
                MaximumRadius * 0.12f,
                MaximumRadius * 0.28f,
                EaseOutCubic(flashProgress));
        chestFlash.localScale =
            Vector3.one * flashSize;
        FaceFlashTowardCamera();
        float flashOpacity =
            SmoothAppear(flashProgress, 0.04f) *
            Mathf.Pow(1f - flashProgress, 2.2f) *
            flashPeakOpacity;
        SetOpacity(chestFlashRenderer, flashOpacity);

        if (age >=
            visualDelay +
            Mathf.Max(ringDuration, echoDelay + ringDuration))
        {
            StopEffect();
        }
    }

    void FaceFlashTowardCamera()
    {
        Camera targetCamera = Camera.main;
        if (targetCamera == null || chestFlash == null)
            return;

        Vector3 toCamera =
            targetCamera.transform.position - chestFlash.position;
        if (toCamera.sqrMagnitude <= 0.0001f)
            return;
        chestFlash.rotation =
            Quaternion.LookRotation(toCamera.normalized, Vector3.up);
    }

    void SetOpacity(MeshRenderer renderer, float opacity)
    {
        if (renderer == null || propertyBlock == null)
            return;

        propertyBlock.Clear();
        propertyBlock.SetFloat(
            OpacityProperty,
            Mathf.Clamp01(opacity));
        renderer.SetPropertyBlock(propertyBlock);
        renderer.enabled = opacity > 0.001f;
    }

    void StopEffect()
    {
        effectActive = false;
        SetAllRenderersEnabled(false);
    }

    void SetAllRenderersEnabled(bool enabled)
    {
        if (mainRingRenderer != null)
            mainRingRenderer.enabled =
                enabled && enableCrimsonRings;
        if (echoRingRenderer != null)
            echoRingRenderer.enabled =
                enabled && enableCrimsonRings;
        if (groundBurstRenderer != null)
            groundBurstRenderer.enabled = enabled;
        if (chestFlashRenderer != null)
            chestFlashRenderer.enabled = enabled;
    }

    void DestroyRuntimeObjects()
    {
        if (runtimeRoot != null)
            Destroy(runtimeRoot);
        if (ringMaterial != null)
            Destroy(ringMaterial);
        if (burstMaterial != null)
            Destroy(burstMaterial);
        if (horizontalQuad != null)
            Destroy(horizontalQuad);
        if (verticalQuad != null)
            Destroy(verticalQuad);

        runtimeRoot = null;
        ringMaterial = null;
        burstMaterial = null;
        horizontalQuad = null;
        verticalQuad = null;
        runtimeReady = false;
    }

    static Mesh CreateQuadMesh(bool vertical, string meshName)
    {
        Vector3[] vertices = vertical
            ? new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f)
            }
            : new[]
            {
                new Vector3(-0.5f, 0f, -0.5f),
                new Vector3(0.5f, 0f, -0.5f),
                new Vector3(0.5f, 0f, 0.5f),
                new Vector3(-0.5f, 0f, 0.5f)
            };
        Mesh mesh = new()
        {
            name = meshName,
            vertices = vertices,
            uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f)
            },
            triangles = new[] { 0, 2, 1, 0, 3, 2 }
        };
        mesh.RecalculateBounds();
        return mesh;
    }

    static float EaseOutCubic(float value)
    {
        value = Mathf.Clamp01(value);
        float inverse = 1f - value;
        return 1f - inverse * inverse * inverse;
    }

    static float SmoothAppear(float progress, float end)
    {
        return Mathf.SmoothStep(
            0f,
            1f,
            Mathf.InverseLerp(0f, Mathf.Max(end, 0.001f), progress));
    }
}
