using UnityEngine;

/// <summary>
/// Re-times Sevarog's reconstructed Shadow Swirls particles into a dense,
/// two-layer body smoke bloom. The original dark smoke builds the volume while
/// warmer inner wisps reveal the counter colour. No synthetic rings or streak
/// geometry are used.
/// </summary>
public sealed class SevarogCounterOpeningBurst : MonoBehaviour
{
    static readonly int LightColorId = Shader.PropertyToID("_LightColor");
    static readonly int DarkColorId = Shader.PropertyToID("_DarkColor");
    static readonly int TintId = Shader.PropertyToID("_Tint");
    static readonly int ParticleAlphaScaleId =
        Shader.PropertyToID("_ParticleAlphaScale");
    static readonly int TintColorId = Shader.PropertyToID("_TintColor");
    static readonly int BrightnessId = Shader.PropertyToID("_Brightness");
    static readonly int OpacityId = Shader.PropertyToID("_Opacity");
    static readonly int HeatColorId = Shader.PropertyToID("_HeatColor");
    static readonly int HeatIntensityId = Shader.PropertyToID("_HeatIntensity");
    static readonly int EmbeddedHeatId = Shader.PropertyToID("_EmbeddedHeat");
    static readonly int VolumeLightColorId =
        Shader.PropertyToID("_VolumeLightColor");
    static readonly int VolumeShadowColorId =
        Shader.PropertyToID("_VolumeShadowColor");
    static readonly int ZTestId = Shader.PropertyToID("_ZTest");

    Material darkSmokeMaterial;
    Material goldSmokeMaterial;
    float lifetime;

    public static void PlaySmoke(
        GameObject sourcePrefab,
        Material materialTemplate,
        Bounds bodyBounds,
        Color burstColor,
        float burstDuration,
        float radiusScale,
        int particleCount)
    {
        if (sourcePrefab == null || materialTemplate == null)
            return;

        GameObject instance = Instantiate(
            sourcePrefab, bodyBounds.center, Quaternion.identity);
        instance.name = "Sevarog Gold Counter Smoke";
        instance.AddComponent<SevarogCounterOpeningBurst>().Configure(
            materialTemplate,
            bodyBounds,
            burstColor,
            burstDuration,
            radiusScale,
            particleCount);
    }

    void Configure(
        Material materialTemplate,
        Bounds bodyBounds,
        Color burstColor,
        float burstDuration,
        float radiusScale,
        int particleCount)
    {
        float emissionDuration = Mathf.Max(0.12f, burstDuration);
        lifetime = emissionDuration + 0.95f;
        transform.localScale =
            Vector3.one * Mathf.Max(0.5f, radiusScale);

        darkSmokeMaterial = new Material(materialTemplate)
        {
            name = "Sevarog Counter Dense Dark Smoke (Runtime)",
            hideFlags = HideFlags.HideAndDontSave,
        };
        goldSmokeMaterial = new Material(materialTemplate)
        {
            name = "Sevarog Counter Inner Gold Smoke (Runtime)",
            hideFlags = HideFlags.HideAndDontSave,
        };
        Color light = burstColor * 2.35f;
        light.a = 1f;
        Color dark = new(
            burstColor.r * 0.24f,
            burstColor.g * 0.13f,
            burstColor.b * 0.035f,
            1f);
        if (goldSmokeMaterial.HasProperty(LightColorId))
            goldSmokeMaterial.SetColor(LightColorId, light);
        if (goldSmokeMaterial.HasProperty(DarkColorId))
            goldSmokeMaterial.SetColor(DarkColorId, dark);
        if (goldSmokeMaterial.HasProperty(TintId))
            goldSmokeMaterial.SetColor(
                TintId, new Color(1.65f, 0.72f, 0.055f, 0.9f));
        if (goldSmokeMaterial.HasProperty(ParticleAlphaScaleId))
            goldSmokeMaterial.SetFloat(ParticleAlphaScaleId, 1.2f);
        ConfigureMeteorSmokeMaterial(
            darkSmokeMaterial,
            new Color(0.24f, 0.21f, 0.17f, 1f),
            0.78f,
            0.76f,
            Color.black,
            0f,
            new Color(0.24f, 0.16f, 0.055f, 1f),
            new Color(0.012f, 0.01f, 0.008f, 1f));
        ConfigureMeteorSmokeMaterial(
            goldSmokeMaterial,
            new Color(1.6f, 0.74f, 0.075f, 1f),
            1.3f,
            0.72f,
            new Color(2.1f, 0.68f, 0.035f, 1f),
            0.95f,
            new Color(1.9f, 0.64f, 0.045f, 1f),
            new Color(0.16f, 0.055f, 0.012f, 1f));

        ParticleSystem[] systems =
            GetComponentsInChildren<ParticleSystem>(true);
        int burstPerSystem = Mathf.Max(
            2, Mathf.CeilToInt(particleCount / (float)systems.Length));
        float bodyRadius = Mathf.Max(
            0.45f,
            Mathf.Min(bodyBounds.extents.x, bodyBounds.extents.z) * 0.78f);

        for (int systemIndex = 0; systemIndex < systems.Length; systemIndex++)
        {
            ParticleSystem system = systems[systemIndex];
            bool isDarkOuterLayer = systemIndex < 3;
            system.Stop(
                true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = system.main;
            main.duration = emissionDuration;
            main.loop = false;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startDelay = 0f;
            main.startLifetime = isDarkOuterLayer
                ? new ParticleSystem.MinMaxCurve(0.62f, 0.96f)
                : new ParticleSystem.MinMaxCurve(0.46f, 0.74f);
            main.startSpeed = isDarkOuterLayer
                ? new ParticleSystem.MinMaxCurve(0.04f, 0.16f)
                : new ParticleSystem.MinMaxCurve(0.1f, 0.26f);
            main.startSize = isDarkOuterLayer
                ? new ParticleSystem.MinMaxCurve(0.82f, 1.42f)
                : new ParticleSystem.MinMaxCurve(0.62f, 1.02f);
            main.startRotation = new ParticleSystem.MinMaxCurve(
                0f, Mathf.PI * 2f);
            main.startColor = Color.white;
            main.maxParticles = Mathf.Max(32, burstPerSystem * 3);

            ParticleSystem.EmissionModule emission = system.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.SetBursts(System.Array.Empty<ParticleSystem.Burst>());

            ParticleSystem.ShapeModule shape = system.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = bodyRadius * (isDarkOuterLayer ? 0.9f : 0.72f);
            shape.radiusThickness = isDarkOuterLayer ? 0.82f : 0.48f;
            shape.randomDirectionAmount = isDarkOuterLayer ? 0.12f : 0.08f;
            shape.sphericalDirectionAmount = isDarkOuterLayer ? 0.18f : 0.28f;

            ParticleSystem.SizeOverLifetimeModule sizeOverLifetime =
                system.sizeOverLifetime;
            sizeOverLifetime.enabled = true;
            sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(
                1f,
                new AnimationCurve(
                    new Keyframe(0f, isDarkOuterLayer ? 0.3f : 0.42f),
                    new Keyframe(0.24f, 1f),
                    new Keyframe(1f, isDarkOuterLayer ? 1.35f : 1.22f)));

            ParticleSystem.ColorOverLifetimeModule colorOverLifetime =
                system.colorOverLifetime;
            colorOverLifetime.enabled = true;
            Gradient fade = BuildLayerGradient(isDarkOuterLayer);
            colorOverLifetime.color = fade;

            ParticleSystem.NoiseModule noise = system.noise;
            noise.enabled = true;
            noise.quality = ParticleSystemNoiseQuality.High;
            noise.strength = new ParticleSystem.MinMaxCurve(0.22f, 0.46f);
            noise.frequency = 0.58f;
            noise.scrollSpeed = 0.24f;
            noise.damping = true;

            ParticleSystem.RotationOverLifetimeModule rotation =
                system.rotationOverLifetime;
            rotation.enabled = true;
            rotation.z = new ParticleSystem.MinMaxCurve(-1.4f, 1.4f);

            ParticleSystem.VelocityOverLifetimeModule velocity =
                system.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.World;
            velocity.y = new ParticleSystem.MinMaxCurve(0.12f, 0.34f);

            ParticleSystem.TextureSheetAnimationModule sheet =
                system.textureSheetAnimation;
            sheet.enabled = true;
            sheet.mode = ParticleSystemAnimationMode.Grid;
            sheet.numTilesX = 8;
            sheet.numTilesY = 8;
            sheet.animation = ParticleSystemAnimationType.WholeSheet;
            sheet.timeMode = ParticleSystemAnimationTimeMode.Lifetime;
            sheet.cycleCount = 1;
            sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.08f);
            sheet.frameOverTime = new ParticleSystem.MinMaxCurve(
                1f, AnimationCurve.Linear(0f, 0f, 1f, 0.999f));

            ParticleSystemRenderer renderer =
                system.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = isDarkOuterLayer
                    ? darkSmokeMaterial
                    : goldSmokeMaterial;
                renderer.renderMode = ParticleSystemRenderMode.Billboard;
                renderer.alignment =
                    ParticleSystemRenderSpace.View;
                renderer.sortingFudge = 0.25f;
                MaterialPropertyBlock block = new();
                renderer.GetPropertyBlock(block);
                block.SetFloat(
                    ParticleAlphaScaleId, isDarkOuterLayer ? 1.55f : 1.2f);
                renderer.SetPropertyBlock(block);
            }

            SevarogParticleMaterialProperties materialProperties =
                system.GetComponent<SevarogParticleMaterialProperties>();
            if (materialProperties != null)
            {
                materialProperties.Configure(
                    isDarkOuterLayer ? 1.55f : 1.2f,
                    isDarkOuterLayer
                        ? new Vector3(0.2f, 0.22f, 0.18f)
                        : new Vector3(1f, 0.66f, 0.2f));
            }
            system.Play(true);
            // Imported Cascade emitters are not guaranteed to preserve their
            // time-zero burst after runtime module replacement. Emit the body
            // bloom explicitly so the opening flash is deterministic.
            system.Emit(burstPerSystem);
        }
    }

    static Gradient BuildLayerGradient(bool darkOuterLayer)
    {
        Gradient gradient = new();
        gradient.SetKeys(
            darkOuterLayer
                ? new[]
                {
                    new GradientColorKey(new Color(0.34f, 0.35f, 0.31f), 0f),
                    new GradientColorKey(new Color(0.16f, 0.17f, 0.15f), 0.58f),
                    new GradientColorKey(new Color(0.07f, 0.065f, 0.055f), 1f),
                }
                : new[]
                {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(new Color(1f, 0.76f, 0.28f), 0.62f),
                    new GradientColorKey(new Color(0.8f, 0.34f, 0.045f), 1f),
                },
            darkOuterLayer
                ? new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(0.82f, 0.1f),
                    new GradientAlphaKey(0.62f, 0.58f),
                    new GradientAlphaKey(0f, 1f),
                }
                : new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(0.94f, 0.08f),
                    new GradientAlphaKey(0.58f, 0.52f),
                    new GradientAlphaKey(0f, 1f),
                });
        return gradient;
    }

    static void ConfigureMeteorSmokeMaterial(
        Material material,
        Color tint,
        float brightness,
        float opacity,
        Color heatColor,
        float heatIntensity,
        Color volumeLight,
        Color volumeShadow)
    {
        if (material.HasProperty(TintColorId))
            material.SetColor(TintColorId, tint);
        if (material.HasProperty(BrightnessId))
            material.SetFloat(BrightnessId, brightness);
        if (material.HasProperty(OpacityId))
            material.SetFloat(OpacityId, opacity);
        if (material.HasProperty(HeatColorId))
            material.SetColor(HeatColorId, heatColor);
        if (material.HasProperty(HeatIntensityId))
            material.SetFloat(HeatIntensityId, heatIntensity);
        if (material.HasProperty(EmbeddedHeatId))
            material.SetFloat(EmbeddedHeatId, heatIntensity > 0f ? 0.18f : 0f);
        if (material.HasProperty(VolumeLightColorId))
            material.SetColor(VolumeLightColorId, volumeLight);
        if (material.HasProperty(VolumeShadowColorId))
            material.SetColor(VolumeShadowColorId, volumeShadow);
        if (material.HasProperty(ZTestId))
            material.SetFloat(
                ZTestId, heatIntensity > 0f ? 8f : 4f);
    }

    void Update()
    {
        lifetime -= Time.deltaTime;
        if (lifetime <= 0f)
            Destroy(gameObject);
    }

    void OnDestroy()
    {
        if (darkSmokeMaterial != null)
            Destroy(darkSmokeMaterial);
        if (goldSmokeMaterial != null)
            Destroy(goldSmokeMaterial);
    }
}
