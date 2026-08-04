using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// A short, layered Lightning-element bell impact. It combines an authored
/// broken-ring texture with a refractive Fresnel sphere instead of drawing a
/// geometric LineRenderer circle.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("")]
public sealed class MonkTempleBellLightningBurstVfx : MonoBehaviour
{
    const string AdditiveShaderResourcePath =
        "VFX/TempleBell/Shaders/MonkBellVfxAdditive";
    const string ShellShaderResourcePath =
        "VFX/TempleBell/Shaders/MonkBellLightningShockShell";
    const string BrokenRingTextureResourcePath =
        "VFX/TempleBell/Textures/T_MonkBellLightningBrokenRing";
    const string NoiseTextureResourcePath =
        "VFX/GroundImpact/Dark/SourceAssets/Textures/" +
        "ShockwaveDistortion/T_VFX_Easy_Shockwaves_Noise_01";
    const string NormalNoiseTextureResourcePath =
        "VFX/GroundImpact/Dark/SourceAssets/Textures/" +
        "ShockwaveDistortion/T_VFX_Easy_Shockwaves_Noise_01_Normal";
    const float FlashDuration = 0.095f;
    const float ShellDuration = 0.23f;
    const float RingDelay = 0.035f;
    const float RingDuration = 0.22f;
    const float AfterRingDelay = 0.065f;
    const float AfterRingDuration = 0.24f;
    const float TotalDuration = 0.48f;
    static readonly int MainTextureId = Shader.PropertyToID("_MainTex");
    static readonly int TintId = Shader.PropertyToID("_Tint");
    static readonly int UvTransformId = Shader.PropertyToID("_UvTransform");
    static readonly int OpacityId = Shader.PropertyToID("_Opacity");
    static readonly int BrightnessPowerId =
        Shader.PropertyToID("_BrightnessPower");
    static readonly int MonochromeTintId =
        Shader.PropertyToID("_MonochromeTint");
    static readonly int WhiteCoreStrengthId =
        Shader.PropertyToID("_WhiteCoreStrength");
    static readonly int NoiseTextureId = Shader.PropertyToID("_NoiseTex");
    static readonly int NormalNoiseTextureId =
        Shader.PropertyToID("_NormalNoiseTex");
    static readonly int RimPowerId = Shader.PropertyToID("_RimPower");
    static readonly int DistortionStrengthId =
        Shader.PropertyToID("_DistortionStrength");
    static readonly int DissolveId = Shader.PropertyToID("_Dissolve");
    static readonly int NoiseScaleId = Shader.PropertyToID("_NoiseScale");
    static readonly int NoiseOffsetId = Shader.PropertyToID("_NoiseOffset");

    static readonly Color ShellTint = new(0.12f, 1.18f, 1.85f, 1f);
    static readonly Color LightningElementTint = Color.cyan;
    const float LightningWhiteCoreStrength = 0.82f;

    static Shader additiveShader;
    static Shader shellShader;
    static Texture2D brokenRingTexture;
    static Texture2D noiseTexture;
    static Texture2D normalNoiseTexture;
    static bool resourcesLoaded;

    sealed class VfxCard
    {
        public Transform Transform;
        public MeshRenderer Renderer;
        public MaterialPropertyBlock Properties;
    }

    Material additiveMaterial;
    Material shockShellMaterial;
    Mesh quadMesh;
    Transform shockShell;
    Renderer shockShellRenderer;
    VfxCard brokenRingCard;
    VfxCard afterRingCard;
    Light flashLight;
    float maximumRadius;
    float elapsed;
    bool initialized;

    public float MaximumRadius => maximumRadius;

    public static void PreloadAssets()
    {
        EnsureResources();
    }

    public static MonkTempleBellLightningBurstVfx Play(
        Vector3 worldOrigin,
        Quaternion planeRotation,
        float radius)
    {
        if (!EnsureResources())
        {
            Debug.LogWarning(
                "[MonkTempleBellLightningBurstVfx] One or more Temple Bell " +
                "lightning VFX resources could not be loaded.");
            return null;
        }

        GameObject effectObject = new("VFX_MonkBellLightningShockwave")
        {
            hideFlags = HideFlags.DontSave,
        };
        effectObject.transform.SetPositionAndRotation(
            worldOrigin,
            planeRotation);

        MonkTempleBellLightningBurstVfx effect =
            effectObject.AddComponent<MonkTempleBellLightningBurstVfx>();
        effect.Initialize(radius);
        return effect;
    }

    static bool EnsureResources()
    {
        if (resourcesLoaded)
        {
            return additiveShader != null &&
                shellShader != null &&
                brokenRingTexture != null &&
                noiseTexture != null &&
                normalNoiseTexture != null;
        }

        resourcesLoaded = true;
        additiveShader = Resources.Load<Shader>(
            AdditiveShaderResourcePath);
        shellShader = Resources.Load<Shader>(ShellShaderResourcePath);
        brokenRingTexture = Resources.Load<Texture2D>(
            BrokenRingTextureResourcePath);
        noiseTexture = Resources.Load<Texture2D>(NoiseTextureResourcePath);
        normalNoiseTexture = Resources.Load<Texture2D>(
            NormalNoiseTextureResourcePath);
        return additiveShader != null &&
            shellShader != null &&
            brokenRingTexture != null &&
            noiseTexture != null &&
            normalNoiseTexture != null;
    }

    void Initialize(float radius)
    {
        maximumRadius = Mathf.Max(0.8f, radius);
        quadMesh = CreateQuadMesh();

        additiveMaterial = new Material(additiveShader)
        {
            name = "M_MonkBellLightningCards_Runtime",
            hideFlags = HideFlags.DontSave,
        };
        brokenRingCard = CreateCard(
            "LightningBrokenRing",
            brokenRingTexture,
            LightningElementTint,
            -8f,
            2.35f,
            true,
            LightningWhiteCoreStrength,
            28);
        afterRingCard = CreateCard(
            "LightningBrokenRingAfterglow",
            brokenRingTexture,
            LightningElementTint,
            17f,
            2.7f,
            true,
            LightningWhiteCoreStrength,
            27);

        CreateShockShell();
        CreateFlashLight();

        initialized = true;
        UpdateVisuals();
    }

    void Update()
    {
        if (!initialized)
            return;

        elapsed += Time.deltaTime;
        UpdateVisuals();
        if (elapsed >= TotalDuration)
            Destroy(gameObject);
    }

    void UpdateVisuals()
    {
        float flashProgress = Mathf.Clamp01(elapsed / FlashDuration);
        float flashOpacity = 1f - SmoothRange(0.08f, 1f, flashProgress);

        float shellProgress = Mathf.Clamp01(elapsed / ShellDuration);
        float shellEase = EaseOut(shellProgress, 3.2f);
        float shellAttack = SmoothRange(0f, 0.1f, shellProgress);
        float shellFade = 1f - SmoothRange(0.4f, 1f, shellProgress);
        float shellOpacity = shellAttack * shellFade;
        float shellDiameter = Mathf.Lerp(
            maximumRadius * 0.42f,
            maximumRadius * 2.08f,
            shellEase);
        if (shockShell != null)
        {
            shockShell.localScale = Vector3.one * shellDiameter;
            shockShellRenderer.enabled = shellOpacity > 0.002f;
            shockShellMaterial.SetFloat(OpacityId, shellOpacity * 0.92f);
            shockShellMaterial.SetFloat(
                DissolveId,
                Mathf.Lerp(
                    0.16f,
                    0.79f,
                    SmoothRange(0.34f, 1f, shellProgress)));
            shockShellMaterial.SetVector(
                NoiseOffsetId,
                new Vector4(
                    elapsed * 0.38f,
                    -elapsed * 0.27f,
                    0f,
                    0f));
        }

        UpdateRingCard(
            brokenRingCard,
            elapsed - RingDelay,
            RingDuration,
            maximumRadius * 0.72f,
            maximumRadius * 2.42f,
            0.78f);
        UpdateRingCard(
            afterRingCard,
            elapsed - AfterRingDelay,
            AfterRingDuration,
            maximumRadius * 0.58f,
            maximumRadius * 2.22f,
            0.3f);

        if (flashLight != null)
        {
            flashLight.intensity =
                flashOpacity * 5.2f + shellOpacity * 1.35f;
            flashLight.enabled = flashLight.intensity > 0.01f;
        }
    }

    void UpdateRingCard(
        VfxCard card,
        float age,
        float duration,
        float startScale,
        float endScale,
        float maximumOpacity)
    {
        if (age < 0f)
        {
            SetCard(card, startScale, 0f);
            return;
        }

        float progress = Mathf.Clamp01(age / duration);
        float attack = SmoothRange(0f, 0.1f, progress);
        float fade = 1f - SmoothRange(0.43f, 1f, progress);
        float scale = Mathf.Lerp(
            startScale,
            endScale,
            EaseOut(progress, 2.75f));
        SetCard(card, scale, attack * fade * maximumOpacity);
    }

    void OnDestroy()
    {
        if (additiveMaterial != null)
            Destroy(additiveMaterial);
        if (shockShellMaterial != null)
            Destroy(shockShellMaterial);
        if (quadMesh != null)
            Destroy(quadMesh);
    }

    VfxCard CreateCard(
        string objectName,
        Texture texture,
        Color tint,
        float rotationDegrees,
        float brightnessPower,
        bool monochromeTint,
        float whiteCoreStrength,
        int sortingOrder)
    {
        GameObject cardObject = new(objectName)
        {
            hideFlags = HideFlags.DontSave,
        };
        cardObject.transform.SetParent(transform, false);
        cardObject.transform.localRotation =
            Quaternion.AngleAxis(rotationDegrees, Vector3.forward);

        MeshFilter filter = cardObject.AddComponent<MeshFilter>();
        filter.sharedMesh = quadMesh;

        MeshRenderer renderer = cardObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = additiveMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
        renderer.sortingOrder = sortingOrder;

        MaterialPropertyBlock properties = new();
        properties.SetTexture(MainTextureId, texture);
        properties.SetColor(TintId, tint);
        properties.SetVector(
            UvTransformId,
            new Vector4(1f, 1f, 0f, 0f));
        properties.SetFloat(OpacityId, 0f);
        properties.SetFloat(BrightnessPowerId, brightnessPower);
        properties.SetFloat(MonochromeTintId, monochromeTint ? 1f : 0f);
        properties.SetFloat(WhiteCoreStrengthId, whiteCoreStrength);
        renderer.SetPropertyBlock(properties);

        return new VfxCard
        {
            Transform = cardObject.transform,
            Renderer = renderer,
            Properties = properties,
        };
    }

    void SetCard(VfxCard card, float scale, float opacity)
    {
        if (card == null)
            return;

        card.Renderer.enabled = opacity > 0.001f;
        card.Transform.localScale = new Vector3(scale, scale, 1f);

        card.Properties.SetFloat(OpacityId, Mathf.Max(0f, opacity));
        card.Renderer.SetPropertyBlock(card.Properties);
    }

    void CreateShockShell()
    {
        GameObject shellObject = GameObject.CreatePrimitive(
            PrimitiveType.Sphere);
        shellObject.name = "LightningRefractiveShockShell";
        shellObject.hideFlags = HideFlags.DontSave;
        shellObject.transform.SetParent(transform, false);
        shockShell = shellObject.transform;

        Collider shellCollider = shellObject.GetComponent<Collider>();
        if (shellCollider != null)
        {
            shellCollider.enabled = false;
            Destroy(shellCollider);
        }

        shockShellMaterial = new Material(shellShader)
        {
            name = "M_MonkBellLightningShockShell_Runtime",
            hideFlags = HideFlags.DontSave,
        };
        shockShellMaterial.SetTexture(NoiseTextureId, noiseTexture);
        shockShellMaterial.SetTexture(
            NormalNoiseTextureId,
            normalNoiseTexture);
        shockShellMaterial.SetColor(TintId, ShellTint);
        shockShellMaterial.SetFloat(RimPowerId, 3.7f);
        shockShellMaterial.SetFloat(DistortionStrengthId, 0.017f);
        shockShellMaterial.SetFloat(NoiseScaleId, 2.8f);
        shockShellMaterial.SetFloat(OpacityId, 0f);

        shockShellRenderer = shellObject.GetComponent<Renderer>();
        shockShellRenderer.sharedMaterial = shockShellMaterial;
        shockShellRenderer.shadowCastingMode = ShadowCastingMode.Off;
        shockShellRenderer.receiveShadows = false;
        shockShellRenderer.lightProbeUsage = LightProbeUsage.Off;
        shockShellRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        shockShellRenderer.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
        shockShellRenderer.sortingOrder = 20;
    }

    void CreateFlashLight()
    {
        GameObject lightObject = new("LightningImpactLight")
        {
            hideFlags = HideFlags.DontSave,
        };
        lightObject.transform.SetParent(transform, false);
        flashLight = lightObject.AddComponent<Light>();
        flashLight.type = LightType.Point;
        flashLight.color = new Color(0.35f, 0.84f, 1f, 1f);
        flashLight.range = maximumRadius * 2.6f;
        flashLight.intensity = 0f;
        flashLight.shadows = LightShadows.None;
        flashLight.renderMode = LightRenderMode.ForcePixel;
        flashLight.bounceIntensity = 0f;
    }

    static Mesh CreateQuadMesh()
    {
        Mesh mesh = new()
        {
            name = "MonkBellLightningCardQuad",
            hideFlags = HideFlags.DontSave,
            vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f),
            },
            uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f),
            },
            colors = new[]
            {
                Color.white,
                Color.white,
                Color.white,
                Color.white,
            },
            triangles = new[]
            {
                0, 2, 1,
                0, 3, 2,
            },
        };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    static float EaseOut(float progress, float power)
    {
        return 1f - Mathf.Pow(1f - Mathf.Clamp01(progress), power);
    }

    static float SmoothRange(float start, float end, float value)
    {
        float progress = Mathf.InverseLerp(start, end, value);
        return progress * progress * (3f - 2f * progress);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        additiveShader = null;
        shellShader = null;
        brokenRingTexture = null;
        noiseTexture = null;
        normalNoiseTexture = null;
        resourcesLoaded = false;
    }
}
