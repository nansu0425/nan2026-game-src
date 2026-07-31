using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Q 표효에 맞은 적에게 접촉 섬광과 짧게 유지되는 암적색 전기 링을 표시한다.
/// 런타임 공유 메시와 머티리얼을 사용하므로 적마다 별도 에셋을 만들지 않는다.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(620)]
public sealed class EnemyRoarStunVfx : MonoBehaviour
{
    const string ShaderResourcePath =
        "VFX/Roar/Dark/DarkRoarAdditive";
    const string RingTextureResourcePath =
        "VFX/Roar/Dark/Textures/T_DarkRoarRing";
    const string BurstTextureResourcePath =
        "VFX/Roar/Dark/Textures/T_DarkRoarBurst";
    const float ContactDuration = 0.2f;

    static readonly int OpacityProperty =
        Shader.PropertyToID("_Opacity");

    static Mesh sharedHorizontalQuad;
    static Mesh sharedVerticalQuad;
    static Material sharedRingMaterial;
    static Material sharedBurstMaterial;
    static bool missingResourcesLogged;

    EnemyHealth health;
    Collider bodyCollider;
    GameObject runtimeRoot;
    Transform outerRing;
    Transform innerRing;
    Transform contactBurst;
    Transform statusSpark;
    MeshRenderer outerRingRenderer;
    MeshRenderer innerRingRenderer;
    MeshRenderer contactBurstRenderer;
    MeshRenderer statusSparkRenderer;
    MaterialPropertyBlock propertyBlock;
    bool runtimeReady;
    bool active;
    float startedAt;
    float activeUntil;
    float lastDuration;
    float rotationSeed;
    int playCount;

    public bool IsActive => active;
    public bool IsRuntimeReady => runtimeReady;
    public int PlayCount => playCount;
    public float LastDuration => lastDuration;
    public int VisibleRendererCount =>
        (outerRingRenderer != null && outerRingRenderer.enabled ? 1 : 0) +
        (innerRingRenderer != null && innerRingRenderer.enabled ? 1 : 0) +
        (contactBurstRenderer != null && contactBurstRenderer.enabled ? 1 : 0) +
        (statusSparkRenderer != null && statusSparkRenderer.enabled ? 1 : 0);

    void Awake()
    {
        ResolveDependencies();
    }

    void OnDisable()
    {
        Stop();
    }

    void OnDestroy()
    {
        if (runtimeRoot != null)
            Destroy(runtimeRoot);
        runtimeRoot = null;
        runtimeReady = false;
    }

    void LateUpdate()
    {
        if (!active)
            return;

        if (health != null && health.IsDead)
        {
            Stop();
            return;
        }

        if (Time.time >= activeUntil)
        {
            Stop();
            return;
        }

        UpdateVisuals();
    }

    public void Play(float duration, Vector3 waveOrigin)
    {
        duration = Mathf.Max(0.05f, duration);
        ResolveDependencies();
        EnsureRuntimeObjects();
        if (!runtimeReady)
            return;

        Bounds bounds = GetVisualBounds();
        Vector3 sourceDirection = bounds.center - waveOrigin;
        sourceDirection.y = 0f;
        if (sourceDirection.sqrMagnitude <= 0.0001f)
            sourceDirection = transform.forward;
        sourceDirection.Normalize();

        float bodyRadius = Mathf.Max(
            bounds.extents.x,
            bounds.extents.z);
        Vector3 contactPoint =
            bounds.center -
            sourceDirection * Mathf.Max(bodyRadius * 0.62f, 0.12f);
        contactBurst.position = contactPoint;

        startedAt = Time.time;
        activeUntil = Mathf.Max(activeUntil, Time.time + duration);
        lastDuration = activeUntil - startedAt;
        rotationSeed = Mathf.Repeat(
            playCount * 71f + transform.GetInstanceID() * 0.17f,
            360f);
        playCount++;
        active = true;
        runtimeRoot.SetActive(true);
        UpdateVisuals();
    }

    void ResolveDependencies()
    {
        if (health == null)
            health = GetComponent<EnemyHealth>();
        if (bodyCollider == null)
        {
            Collider[] colliders =
                GetComponentsInChildren<Collider>(true);
            foreach (Collider candidate in colliders)
            {
                if (candidate == null || candidate.isTrigger)
                    continue;
                bodyCollider = candidate;
                break;
            }
        }
    }

    void EnsureRuntimeObjects()
    {
        if (runtimeReady)
            return;
        if (!EnsureSharedResources())
            return;

        propertyBlock = new MaterialPropertyBlock();
        runtimeRoot = new GameObject("RoarStunVFX_Runtime")
        {
            hideFlags = HideFlags.DontSave
        };
        runtimeRoot.transform.SetParent(transform, false);
        runtimeRoot.AddComponent<EnemyHoverOutlineExclude>();

        outerRing = CreateEffectObject(
            "OuterElectricRing",
            sharedHorizontalQuad,
            sharedRingMaterial,
            42,
            out outerRingRenderer);
        innerRing = CreateEffectObject(
            "InnerElectricRing",
            sharedHorizontalQuad,
            sharedRingMaterial,
            43,
            out innerRingRenderer);
        contactBurst = CreateEffectObject(
            "ContactBurst",
            sharedVerticalQuad,
            sharedBurstMaterial,
            45,
            out contactBurstRenderer);
        statusSpark = CreateEffectObject(
            "StatusSpark",
            sharedVerticalQuad,
            sharedBurstMaterial,
            44,
            out statusSparkRenderer);

        runtimeReady = true;
        runtimeRoot.SetActive(false);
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
        effectObject.transform.SetParent(runtimeRoot.transform, false);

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
        return effectObject.transform;
    }

    void UpdateVisuals()
    {
        Bounds bounds = GetVisualBounds();
        float age = Mathf.Max(0f, Time.time - startedAt);
        float remaining = Mathf.Max(0f, activeUntil - Time.time);
        float duration = Mathf.Max(lastDuration, 0.05f);
        float normalizedAge = Mathf.Clamp01(age / duration);

        float bodyRadius = Mathf.Clamp(
            Mathf.Max(bounds.extents.x, bounds.extents.z),
            0.35f,
            0.82f);
        Vector3 crownPosition = bounds.center;
        crownPosition.y = bounds.max.y + bodyRadius * 0.28f;

        outerRing.position = crownPosition;
        innerRing.position =
            crownPosition + Vector3.up * bodyRadius * 0.07f;
        float pulse =
            1f + Mathf.Sin(age * 24f + rotationSeed) * 0.035f;
        outerRing.localScale =
            Vector3.one * bodyRadius * 2.15f * pulse;
        innerRing.localScale =
            Vector3.one * bodyRadius * 1.48f *
            (2f - pulse);
        outerRing.rotation = Quaternion.Euler(
            0f,
            rotationSeed + age * 95f,
            0f);
        innerRing.rotation = Quaternion.Euler(
            0f,
            -rotationSeed - age * 142f,
            0f);

        float fadeIn = Mathf.SmoothStep(
            0f,
            1f,
            Mathf.InverseLerp(0f, 0.07f, age));
        float fadeOut = Mathf.SmoothStep(
            0f,
            1f,
            Mathf.InverseLerp(0f, 0.18f, remaining));
        float flicker =
            0.88f + Mathf.Sin(age * 31f + rotationSeed) * 0.12f;
        float statusOpacity = fadeIn * fadeOut * flicker;
        SetOpacity(outerRingRenderer, statusOpacity * 0.46f);
        SetOpacity(innerRingRenderer, statusOpacity * 0.26f);

        statusSpark.position =
            crownPosition + Vector3.up * bodyRadius * 0.08f;
        statusSpark.localScale =
            Vector3.one *
            bodyRadius *
            Mathf.Lerp(0.72f, 0.52f, normalizedAge);
        FaceTowardCamera(statusSpark);
        SetOpacity(
            statusSparkRenderer,
            statusOpacity *
            (0.08f + Mathf.Abs(Mathf.Sin(age * 37f)) * 0.08f));

        float contactProgress =
            Mathf.Clamp01(age / ContactDuration);
        float contactScale =
            bodyRadius *
            Mathf.Lerp(
                0.85f,
                2.45f,
                EaseOutCubic(contactProgress));
        contactBurst.localScale = Vector3.one * contactScale;
        FaceTowardCamera(contactBurst);
        SetOpacity(
            contactBurstRenderer,
            Mathf.Pow(1f - contactProgress, 2.1f) * 0.58f);
    }

    Bounds GetVisualBounds()
    {
        if (bodyCollider != null)
            return bodyCollider.bounds;

        return new Bounds(
            transform.position + Vector3.up * 0.9f,
            new Vector3(0.8f, 1.8f, 0.8f));
    }

    void FaceTowardCamera(Transform target)
    {
        Camera targetCamera = Camera.main;
        if (targetCamera == null || target == null)
            return;

        Vector3 toCamera =
            targetCamera.transform.position - target.position;
        if (toCamera.sqrMagnitude <= 0.0001f)
            return;

        target.rotation =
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

    void Stop()
    {
        active = false;
        activeUntil = 0f;
        if (runtimeRoot != null)
            runtimeRoot.SetActive(false);
    }

    static bool EnsureSharedResources()
    {
        if (sharedHorizontalQuad != null &&
            sharedVerticalQuad != null &&
            sharedRingMaterial != null &&
            sharedBurstMaterial != null)
        {
            return true;
        }

        Shader shader = Resources.Load<Shader>(ShaderResourcePath);
        Texture2D ringTexture =
            Resources.Load<Texture2D>(RingTextureResourcePath);
        Texture2D burstTexture =
            Resources.Load<Texture2D>(BurstTextureResourcePath);
        if (shader == null || ringTexture == null || burstTexture == null)
        {
            if (!missingResourcesLogged)
            {
                Debug.LogError(
                    "Roar stun VFX resources are missing.");
                missingResourcesLogged = true;
            }
            return false;
        }

        sharedHorizontalQuad = CreateQuadMesh(
            false,
            "RoarStunHorizontalQuad");
        sharedVerticalQuad = CreateQuadMesh(
            true,
            "RoarStunVerticalQuad");
        sharedRingMaterial = CreateSharedMaterial(
            shader,
            ringTexture,
            new Color(1.15f, 0.002f, 0f, 1f),
            1.25f,
            "MI_RoarStunRing_Runtime");
        sharedBurstMaterial = CreateSharedMaterial(
            shader,
            burstTexture,
            new Color(1.45f, 0.003f, 0f, 1f),
            1.15f,
            "MI_RoarStunBurst_Runtime");
        return true;
    }

    static Material CreateSharedMaterial(
        Shader shader,
        Texture texture,
        Color color,
        float intensity,
        string materialName)
    {
        Material material = new(shader)
        {
            name = materialName,
            hideFlags = HideFlags.HideAndDontSave,
            renderQueue = 3028
        };
        material.SetTexture("_MainTex", texture);
        material.SetColor("_EmissionColor", color);
        material.SetFloat("_EmissionIntensity", intensity);
        material.SetFloat("_MaskPower", 0.78f);
        material.SetFloat("_Opacity", 0f);
        return material;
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
            hideFlags = HideFlags.HideAndDontSave,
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
}
