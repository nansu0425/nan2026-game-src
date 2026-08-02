using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Expanding meteor impact hemisphere. A stable mesh supplies the core dome,
/// while a second copy at 125 percent scale supplies only a soft HDR Fresnel
/// halo so Bloom hides the geometric edge without a screen-space ray pass.
/// </summary>
public sealed class SorceressMeteorExplosionDome : MonoBehaviour
{
    public const float EffectDuration = 0.5f;

    const int SegmentCount = 48;
    const int RingCount = 18;
    const float OuterGlowScale = 1.25f;
    const string ShaderResourcePath =
        "VFX/Meteor/Shaders/SorceressMeteorExplosionDome";

    static bool loadAttempted;
    static Shader domeShader;
    static Material coreMaterial;
    static Material outerGlowMaterial;
    static Mesh domeMesh;

    MeshRenderer coreRenderer;
    MeshRenderer outerGlowRenderer;
    MaterialPropertyBlock coreProperties;
    MaterialPropertyBlock outerGlowProperties;
    Volume bloomVolume;
    VolumeProfile bloomProfile;
    Bloom bloomOverride;
    float startRadius;
    float targetRadius;
    float elapsed;
    float seed;

    public static void Spawn(
        Transform root,
        float effectRadius,
        float meteorDiameter)
    {
        if (root == null || !EnsureAssets())
            return;

        GameObject domeObject = new("MeteorExplosionDome");
        domeObject.transform.SetParent(root, false);
        domeObject.transform.localPosition = Vector3.up * 0.018f;
        SorceressMeteorExplosionDome dome =
            domeObject.AddComponent<SorceressMeteorExplosionDome>();
        dome.Initialize(effectRadius, meteorDiameter);
    }

    static bool EnsureAssets()
    {
        if (loadAttempted)
        {
            return domeShader != null &&
                   coreMaterial != null &&
                   outerGlowMaterial != null &&
                   domeMesh != null;
        }

        loadAttempted = true;
        domeShader = Resources.Load<Shader>(ShaderResourcePath);
        if (domeShader == null)
        {
            domeShader = Shader.Find(
                "NAN2026/VFX/Sorceress Meteor Explosion Dome Mesh");
        }
        if (domeShader == null)
        {
            Debug.LogWarning(
                "[SorceressMeteorExplosionDome] Dome shader could not " +
                "be loaded.");
            return false;
        }

        coreMaterial = CreateMaterial(
            "M_SorceressMeteor_ExplosionDomeCore_Runtime",
            0f,
            0.46f,
            3007);
        outerGlowMaterial = CreateMaterial(
            "M_SorceressMeteor_ExplosionDomeOuterGlow_Runtime",
            1f,
            0f,
            3006);
        domeMesh = CreateHemisphereMesh();
        return coreMaterial != null &&
               outerGlowMaterial != null &&
               domeMesh != null;
    }

    static Material CreateMaterial(
        string materialName,
        float layerMode,
        float surfaceContribution,
        int renderQueue)
    {
        Material material = new(domeShader)
        {
            name = materialName,
            hideFlags = HideFlags.HideAndDontSave,
            renderQueue = renderQueue
        };
        material.SetColor(
            "_HotColor",
            new Color(8.2f, 2.35f, 0.12f, 1f));
        material.SetColor(
            "_WarmColor",
            new Color(4.1f, 0.42f, 0.018f, 1f));
        material.SetColor(
            "_DeepColor",
            new Color(1.25f, 0.028f, 0.001f, 1f));
        material.SetFloat("_LayerMode", layerMode);
        material.SetFloat(
            "_SurfaceContribution",
            surfaceContribution);
        material.SetFloat(
            "_ZTest",
            (float)CompareFunction.LessEqual);
        return material;
    }

    void Initialize(float effectRadius, float meteorDiameter)
    {
        float safeRadius = Mathf.Max(0.1f, effectRadius);
        float safeDiameter = Mathf.Max(0.1f, meteorDiameter);
        startRadius = Mathf.Max(0.18f, safeDiameter * 0.075f);
        targetRadius = Mathf.Max(
            safeRadius * 1.25f,
            safeDiameter * 1.45f);
        seed = Mathf.Repeat(
            Time.unscaledTime * 0.7548777f +
            transform.position.x * 0.071f +
            transform.position.z * 0.113f,
            1f);

        coreRenderer = CreateDomeRenderer(
            gameObject,
            coreMaterial);

        GameObject outerGlowObject = new(
            "MeteorExplosionDomeOuterGlow25");
        outerGlowObject.transform.SetParent(transform, false);
        outerGlowObject.transform.localScale =
            Vector3.one * OuterGlowScale;
        outerGlowRenderer = CreateDomeRenderer(
            outerGlowObject,
            outerGlowMaterial);

        coreProperties = new MaterialPropertyBlock();
        outerGlowProperties = new MaterialPropertyBlock();
        CreateBloomPulse();
        UpdateVisual(0f);
    }

    static MeshRenderer CreateDomeRenderer(
        GameObject target,
        Material material)
    {
        MeshFilter meshFilter = target.AddComponent<MeshFilter>();
        meshFilter.sharedMesh = domeMesh;
        MeshRenderer renderer = target.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        return renderer;
    }

    void CreateBloomPulse()
    {
        bloomProfile = ScriptableObject.CreateInstance<VolumeProfile>();
        bloomProfile.name =
            "SorceressMeteorExplosionDomeBloom_Runtime";
        bloomProfile.hideFlags = HideFlags.HideAndDontSave;

        bloomOverride = bloomProfile.Add<Bloom>(true);
        bloomOverride.active = true;
        bloomOverride.threshold.value = 0.45f;
        bloomOverride.intensity.value = 6.5f;
        bloomOverride.scatter.value = 0.78f;
        bloomOverride.highQualityFiltering.value = false;
        bloomOverride.downscale.value = BloomDownscaleMode.Quarter;
        bloomOverride.maxIterations.value = 4;

        bloomVolume = gameObject.AddComponent<Volume>();
        bloomVolume.isGlobal = true;
        bloomVolume.priority = 1100f;
        bloomVolume.blendDistance = 0f;
        bloomVolume.weight = 0f;
        bloomVolume.profile = bloomProfile;
    }

    void Update()
    {
        elapsed += Time.unscaledDeltaTime;
        float progress = Mathf.Clamp01(elapsed / EffectDuration);
        UpdateVisual(progress);
        if (progress >= 1f)
            Destroy(gameObject);
    }

    void UpdateVisual(float progress)
    {
        if (coreRenderer == null ||
            outerGlowRenderer == null ||
            coreProperties == null ||
            outerGlowProperties == null)
        {
            return;
        }

        float expansion = 1f - Mathf.Pow(1f - progress, 4.4f);
        float radius = Mathf.Lerp(startRadius, targetRadius, expansion);
        float heightRatio = Mathf.Lerp(0.82f, 0.68f, progress);
        transform.localScale = new Vector3(
            radius,
            radius * heightRatio,
            radius);

        float reveal = Mathf.SmoothStep(
            0f,
            1f,
            Mathf.Clamp01(progress / 0.045f));
        float fade = 1f - Mathf.SmoothStep(0.62f, 1f, progress);
        float opacity = reveal * fade;
        bool visible = opacity > 0.002f && progress < 1f;
        coreRenderer.enabled = visible;
        outerGlowRenderer.enabled = visible;

        if (bloomVolume != null)
            bloomVolume.weight = Mathf.Clamp01(opacity * 1.18f);
        if (!visible)
            return;

        ApplyVisualProperties(
            coreRenderer,
            coreProperties,
            progress,
            opacity,
            7.4f);
        ApplyVisualProperties(
            outerGlowRenderer,
            outerGlowProperties,
            progress,
            opacity,
            6.8f);
    }

    void ApplyVisualProperties(
        MeshRenderer renderer,
        MaterialPropertyBlock properties,
        float progress,
        float opacity,
        float intensity)
    {
        properties.SetFloat("_Progress", progress);
        properties.SetFloat("_Opacity", opacity);
        properties.SetFloat("_Seed", seed);
        properties.SetFloat("_NoiseScale", 5.4f);
        properties.SetFloat(
            "_Erosion",
            Mathf.Lerp(0.16f, 0.73f, progress));
        properties.SetFloat("_EdgeSoftness", 0.16f);
        properties.SetFloat("_FresnelPower", 1.45f);
        properties.SetFloat("_RimIntensity", 2.05f);
        properties.SetFloat("_Intensity", intensity);
        renderer.SetPropertyBlock(properties);
    }

    void OnDisable()
    {
        if (bloomVolume != null)
            bloomVolume.weight = 0f;
    }

    void OnDestroy()
    {
        if (bloomVolume != null)
            bloomVolume.profile = null;
        if (bloomProfile == null)
            return;

        foreach (VolumeComponent component in bloomProfile.components)
        {
            if (component != null)
                Destroy(component);
        }
        bloomProfile.components.Clear();
        Destroy(bloomProfile);
        bloomProfile = null;
        bloomOverride = null;
    }

    static Mesh CreateHemisphereMesh()
    {
        int verticesPerRing = SegmentCount + 1;
        List<Vector3> vertices = new(
            (RingCount + 1) * verticesPerRing);
        List<Vector3> normals = new(
            (RingCount + 1) * verticesPerRing);
        List<Vector2> uvs = new(
            (RingCount + 1) * verticesPerRing);
        List<int> triangles = new(
            RingCount * SegmentCount * 6);

        for (int ring = 0; ring <= RingCount; ring++)
        {
            float ringProgress = ring / (float)RingCount;
            float elevation = ringProgress * Mathf.PI * 0.5f;
            float radial = Mathf.Sin(elevation);
            float height = Mathf.Cos(elevation);
            for (int segment = 0; segment <= SegmentCount; segment++)
            {
                float segmentProgress = segment / (float)SegmentCount;
                float angle = segmentProgress * Mathf.PI * 2f;
                Vector3 normal = new(
                    Mathf.Cos(angle) * radial,
                    height,
                    Mathf.Sin(angle) * radial);
                vertices.Add(normal);
                normals.Add(normal.normalized);
                uvs.Add(new Vector2(segmentProgress, ringProgress));
            }
        }

        for (int ring = 0; ring < RingCount; ring++)
        {
            int ringStart = ring * verticesPerRing;
            int nextRingStart = (ring + 1) * verticesPerRing;
            for (int segment = 0; segment < SegmentCount; segment++)
            {
                int topLeft = ringStart + segment;
                int topRight = topLeft + 1;
                int bottomLeft = nextRingStart + segment;
                int bottomRight = bottomLeft + 1;
                triangles.Add(topLeft);
                triangles.Add(topRight);
                triangles.Add(bottomLeft);
                triangles.Add(topRight);
                triangles.Add(bottomRight);
                triangles.Add(bottomLeft);
            }
        }

        Mesh mesh = new()
        {
            name = "SorceressMeteorExplosionHemisphere",
            hideFlags = HideFlags.HideAndDontSave
        };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(triangles, 0, true);
        mesh.RecalculateBounds();
        return mesh;
    }
}
