using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Ice-only bell response: a ground crack follows the gameplay shockwave.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("")]
public sealed class MonkTempleBellIceBurstVfx : MonoBehaviour
{
    const string CrackShaderResourcePath =
        "VFX/TempleBell/Shaders/MonkBellIceCrackRing";
    const string IceHeightResourcePath =
        "VFX/IceMagic/IceSpike/Textures/T_Ice_Magic_Noise_3_height";

    static readonly int NoiseMapId = Shader.PropertyToID("_NoiseMap");
    static readonly int TintColorId = Shader.PropertyToID("_TintColor");
    static readonly int CoreColorId = Shader.PropertyToID("_CoreColor");
    static readonly int ProgressId = Shader.PropertyToID("_Progress");
    static readonly int OpacityId = Shader.PropertyToID("_Opacity");
    static readonly int RingWidthId = Shader.PropertyToID("_RingWidth");
    static readonly int NoiseScaleId = Shader.PropertyToID("_NoiseScale");
    static readonly int SeedId = Shader.PropertyToID("_Seed");

    static Shader crackShader;
    static Texture2D iceHeightTexture;
    static bool resourcesLoaded;

    Material crackMaterial;
    MaterialPropertyBlock propertyBlock;
    Mesh crackQuad;
    MeshRenderer crackRenderer;
    float maximumRadius;
    float expansionDuration;
    float effectLifetime;
    float elapsed;
    float seed;

    public static void PreloadAssets()
    {
        EnsureResources();
    }

    public static MonkTempleBellIceBurstVfx Play(
        Vector3 worldPosition,
        float radius,
        float duration)
    {
        EnsureResources();
        if (crackShader == null || iceHeightTexture == null)
        {
            Debug.LogWarning(
                "[MonkTempleBellIceBurstVfx] Ice crack resources could " +
                "not be loaded.");
            return null;
        }

        GameObject effectObject = new("MonkTempleBellIceBurstVfx")
        {
            hideFlags = HideFlags.DontSave,
        };
        effectObject.transform.position = worldPosition;
        MonkTempleBellIceBurstVfx effect =
            effectObject.AddComponent<MonkTempleBellIceBurstVfx>();
        effect.Initialize(radius, duration);
        return effect;
    }

    static void EnsureResources()
    {
        if (resourcesLoaded)
            return;

        resourcesLoaded = true;
        crackShader = Resources.Load<Shader>(CrackShaderResourcePath);
        iceHeightTexture = Resources.Load<Texture2D>(
            IceHeightResourcePath);
    }

    void Initialize(float radius, float duration)
    {
        maximumRadius = Mathf.Max(0.1f, radius);
        expansionDuration = Mathf.Max(0.05f, duration);
        effectLifetime = expansionDuration;
        seed = Random.Range(0f, 100f);
        propertyBlock = new MaterialPropertyBlock();
        CreateCrackRing();
        UpdateCrackRing(0f);
    }

    void CreateCrackRing()
    {
        crackMaterial = new Material(crackShader)
        {
            name = "M_MonkBellIceCrackRing_Runtime",
            hideFlags = HideFlags.DontSave,
        };
        crackMaterial.SetTexture(NoiseMapId, iceHeightTexture);
        crackMaterial.SetColor(
            TintColorId,
            new Color(0.28f, 0.62f, 0.78f, 1f));
        crackMaterial.SetColor(
            CoreColorId,
            new Color(0.78f, 0.93f, 1f, 1f));
        crackMaterial.SetFloat(NoiseScaleId, 2.35f);
        crackMaterial.SetFloat(
            RingWidthId,
            Mathf.Clamp(0.17f / maximumRadius, 0.035f, 0.1f));
        crackMaterial.SetFloat(SeedId, seed);

        GameObject ringObject = new("IceCrackRing")
        {
            hideFlags = HideFlags.DontSave,
        };
        ringObject.transform.SetParent(transform, false);
        ringObject.transform.localPosition = Vector3.up * 0.012f;
        ringObject.transform.localScale = new Vector3(
            maximumRadius * 2f,
            1f,
            maximumRadius * 2f);

        crackQuad = CreateGroundQuad();
        MeshFilter filter = ringObject.AddComponent<MeshFilter>();
        filter.sharedMesh = crackQuad;
        crackRenderer = ringObject.AddComponent<MeshRenderer>();
        crackRenderer.sharedMaterial = crackMaterial;
        crackRenderer.shadowCastingMode = ShadowCastingMode.Off;
        crackRenderer.receiveShadows = false;
        crackRenderer.lightProbeUsage = LightProbeUsage.Off;
        crackRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        crackRenderer.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
        crackRenderer.sortingOrder = 105;
    }

    void Update()
    {
        elapsed += Time.deltaTime;
        float progress = Mathf.Clamp01(elapsed / expansionDuration);
        UpdateCrackRing(progress);

        if (elapsed >= effectLifetime)
            Destroy(gameObject);
    }

    void UpdateCrackRing(float progress)
    {
        if (crackRenderer == null)
            return;

        float fadeAge = Mathf.Max(0f, elapsed - expansionDuration);
        float opacity = 0.68f * (1f - Mathf.SmoothStep(
            0f,
            1f,
            fadeAge / 0.72f));
        propertyBlock.Clear();
        propertyBlock.SetFloat(ProgressId, progress);
        propertyBlock.SetFloat(OpacityId, opacity);
        propertyBlock.SetFloat(SeedId, seed);
        crackRenderer.SetPropertyBlock(propertyBlock);
    }

    static Mesh CreateGroundQuad()
    {
        Mesh mesh = new()
        {
            name = "MonkBellIceCrackGroundQuad_Runtime",
            hideFlags = HideFlags.DontSave,
            vertices = new[]
            {
                new Vector3(-0.5f, 0f, -0.5f),
                new Vector3(-0.5f, 0f, 0.5f),
                new Vector3(0.5f, 0f, 0.5f),
                new Vector3(0.5f, 0f, -0.5f),
            },
            uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(1f, 0f),
            },
            triangles = new[] { 0, 1, 2, 0, 2, 3 },
        };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    void OnDestroy()
    {
        DestroyRuntimeObject(crackMaterial);
        DestroyRuntimeObject(crackQuad);
    }

    static void DestroyRuntimeObject(Object target)
    {
        if (target != null)
            Destroy(target);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        crackShader = null;
        iceHeightTexture = null;
        resourcesLoaded = false;
    }
}
