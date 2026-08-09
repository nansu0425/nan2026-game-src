using UnityEngine;
using UnityEngine.Rendering;

[DisallowMultipleComponent]
[RequireComponent(typeof(ParticleSystem))]
[AddComponentMenu("NAN2026/VFX/Red Lightning Sprite Emitter")]
public sealed class RedLightningSpriteEmitter : MonoBehaviour
{
    const string AtlasResourcePath =
        "VFX/RedLightning/Textures/RedLightningAtlas";
    const string ShaderResourcePath =
        "VFX/RedLightning/RedLightningSprite";

    static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    static readonly int TintColorId = Shader.PropertyToID("_TintColor");
    static readonly int EmissionIntensityId =
        Shader.PropertyToID("_EmissionIntensity");
    static readonly int WhiteCoreStrengthId =
        Shader.PropertyToID("_WhiteCoreStrength");

    [Header("Playback")]
    [SerializeField] bool playOnEnable = true;
    [SerializeField] bool loop = true;
    [SerializeField, Min(0.05f)] float duration = 1f;
    [SerializeField, Min(0f)] float emissionRate = 18f;
    [SerializeField, Min(1)] int defaultBurstCount = 6;
    [SerializeField, Min(1)] int maximumParticles = 24;

    [Header("Lifetime")]
    [SerializeField, Min(0.01f)] float minimumLifetime = 0.2f;
    [SerializeField, Min(0.01f)] float maximumLifetime = 0.5f;
    [SerializeField] Gradient colorOverLifetime =
        CreateDefaultColorOverLifetime();
    [SerializeField] AnimationCurve sizeOverLifetime =
        CreateDefaultSizeOverLifetime();

    [Header("Placement")]
    [SerializeField] Vector3 boxCenter = new(0f, 0.8f, 0f);
    [SerializeField] Vector3 boxSize = new(1.2f, 1.6f, 0.8f);
    [SerializeField, Min(0.01f)] float minimumSize = 0.65f;
    [SerializeField, Min(0.01f)] float maximumSize = 1.25f;
    [SerializeField] ParticleSystemSimulationSpace simulationSpace =
        ParticleSystemSimulationSpace.Local;

    [Header("Rendering")]
    [SerializeField] Texture2D lightningAtlas;
    [SerializeField] Material materialOverride;
    [SerializeField, ColorUsage(true, true)] Color tintColor = Color.white;
    [SerializeField, Range(0f, 8f)] float emissionIntensity = 2.2f;
    [SerializeField, Range(0f, 1f)] float whiteCoreStrength = 0.75f;
    [SerializeField] int sortingOrder = 20;

    ParticleSystem particles;
    ParticleSystemRenderer particleRenderer;
    Material runtimeMaterial;
    MaterialPropertyBlock propertyBlock;

    public bool IsPlaying => particles != null && particles.isPlaying;
    public ParticleSystem ParticleSystem => particles;
    public ParticleSystemSimulationSpace SimulationSpace => simulationSpace;

    public void ConfigureAura(
        Vector3 center,
        Vector3 size,
        Color tint,
        float intensity,
        float rate,
        int particleLimit,
        float lifetimeMinimum,
        float lifetimeMaximum,
        float sizeMinimum,
        float sizeMaximum,
        bool automaticPlayback = true,
        float coreStrength = 0.75f)
    {
        boxCenter = center;
        boxSize = size;
        tintColor = tint;
        emissionIntensity = Mathf.Max(0f, intensity);
        emissionRate = Mathf.Max(0f, rate);
        maximumParticles = Mathf.Max(1, particleLimit);
        minimumLifetime = Mathf.Max(0.01f, lifetimeMinimum);
        maximumLifetime = Mathf.Max(minimumLifetime, lifetimeMaximum);
        minimumSize = Mathf.Max(0.01f, sizeMinimum);
        maximumSize = Mathf.Max(minimumSize, sizeMaximum);
        playOnEnable = automaticPlayback;
        whiteCoreStrength = Mathf.Clamp01(coreStrength);
        ApplySettings();
    }

    public void EmitAtLocalPosition(
        Vector3 localPosition,
        float sizeMultiplier = 1f)
    {
        EmitAtLocalPositionAndRotation(
            localPosition,
            Random.Range(0f, Mathf.PI * 2f),
            sizeMultiplier);
    }

    public void EmitAtLocalPositionAndRotation(
        Vector3 localPosition,
        float rotationDegrees,
        float sizeMultiplier = 1f)
    {
        EmitAtSimulationPositionAndRotation(
            localPosition,
            rotationDegrees,
            sizeMultiplier);
    }

    public void EmitAtWorldPositionAndRotation(
        Vector3 worldPosition,
        float rotationDegrees,
        float sizeMultiplier = 1f)
    {
        Vector3 simulationPosition =
            simulationSpace == ParticleSystemSimulationSpace.World
                ? worldPosition
                : transform.InverseTransformPoint(worldPosition);
        EmitAtSimulationPositionAndRotation(
            simulationPosition,
            rotationDegrees,
            sizeMultiplier);
    }

    public void SetSimulationSpace(
        ParticleSystemSimulationSpace space)
    {
        simulationSpace = space;
        ResolveComponents();
        if (particles == null)
            return;

        ParticleSystem.MainModule main = particles.main;
        main.simulationSpace = simulationSpace;
    }

    void EmitAtSimulationPositionAndRotation(
        Vector3 simulationPosition,
        float rotationDegrees,
        float sizeMultiplier)
    {
        ResolveComponents();
        if (particles == null || !gameObject.activeInHierarchy)
            return;

        ParticleSystem.EmitParams emitParams =
            new()
            {
                position = simulationPosition,
                applyShapeToPosition = false,
                startLifetime =
                    Random.Range(minimumLifetime, maximumLifetime),
                startSize =
                    Random.Range(minimumSize, maximumSize) *
                    Mathf.Max(0.01f, sizeMultiplier),
                rotation = rotationDegrees
            };
        particles.Emit(emitParams, 1);
    }

    public void SetEmissionIntensity(float intensity)
    {
        emissionIntensity = Mathf.Max(0f, intensity);
        ResolveComponents();
        if (particleRenderer == null)
            return;

        if (propertyBlock == null)
            propertyBlock = new MaterialPropertyBlock();
        particleRenderer.GetPropertyBlock(propertyBlock);
        propertyBlock.SetFloat(
            EmissionIntensityId,
            emissionIntensity);
        particleRenderer.SetPropertyBlock(propertyBlock);
    }

    public void SetMaterialOverride(Material material)
    {
        materialOverride = material;
        ApplySettings();
    }

    public void SetAtlasOverride(Texture2D atlas)
    {
        if (atlas == null)
            return;

        lightningAtlas = atlas;
        ApplySettings();
    }

    void Awake()
    {
        ApplySettings();
    }

    void OnEnable()
    {
        ApplySettings();

        if (Application.isPlaying && playOnEnable)
            Play();
    }

    void OnValidate()
    {
        duration = Mathf.Max(0.05f, duration);
        emissionRate = Mathf.Max(0f, emissionRate);
        defaultBurstCount = Mathf.Max(1, defaultBurstCount);
        maximumParticles = Mathf.Max(1, maximumParticles);
        minimumLifetime = Mathf.Max(0.01f, minimumLifetime);
        maximumLifetime = Mathf.Max(minimumLifetime, maximumLifetime);
        minimumSize = Mathf.Max(0.01f, minimumSize);
        maximumSize = Mathf.Max(minimumSize, maximumSize);
        boxSize.x = Mathf.Max(0.01f, boxSize.x);
        boxSize.y = Mathf.Max(0.01f, boxSize.y);
        boxSize.z = Mathf.Max(0.01f, boxSize.z);
        emissionIntensity = Mathf.Max(0f, emissionIntensity);
        whiteCoreStrength = Mathf.Clamp01(whiteCoreStrength);

        ApplySettings();
    }

    void OnDestroy()
    {
        DestroyRuntimeMaterial();
    }

    public void ApplySettings()
    {
        ResolveComponents();
        ResolveResources();

        if (particles == null || particleRenderer == null)
            return;

        ConfigureMainModule();
        ConfigureEmissionModule();
        ConfigureShapeModule();
        ConfigureLifetimeModules();
        ConfigureTextureSheetModule();
        ConfigureRenderer();
    }

    public void Play()
    {
        ResolveComponents();
        if (particles == null || !gameObject.activeInHierarchy)
            return;

        particles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);
        ApplySettings();
        particles.Play(true);
    }

    public void Stop(bool clearParticles = true)
    {
        ResolveComponents();
        if (particles == null)
            return;

        ParticleSystemStopBehavior stopBehavior =
            clearParticles
                ? ParticleSystemStopBehavior.StopEmittingAndClear
                : ParticleSystemStopBehavior.StopEmitting;
        particles.Stop(true, stopBehavior);
    }

    public void EmitBurst()
    {
        EmitBurst(defaultBurstCount);
    }

    public void EmitBurst(int count)
    {
        ApplySettings();
        if (particles == null || !gameObject.activeInHierarchy)
            return;

        particles.Emit(Mathf.Max(1, count));
    }

    void ResolveComponents()
    {
        if (particles == null)
            particles = GetComponent<ParticleSystem>();
        if (particleRenderer == null)
            particleRenderer = GetComponent<ParticleSystemRenderer>();
    }

    void ResolveResources()
    {
        if (lightningAtlas == null)
        {
            lightningAtlas =
                Resources.Load<Texture2D>(AtlasResourcePath);
        }
    }

    void ConfigureMainModule()
    {
        ParticleSystem.MainModule main = particles.main;
        main.duration = duration;
        main.loop = loop;
        main.playOnAwake = playOnEnable;
        main.startLifetime = new ParticleSystem.MinMaxCurve(
            minimumLifetime,
            maximumLifetime);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(
            minimumSize,
            maximumSize);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.startColor = Color.white;
        main.simulationSpace = simulationSpace;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.maxParticles = maximumParticles;
        main.stopAction = ParticleSystemStopAction.None;
        main.cullingMode = ParticleSystemCullingMode.Automatic;
    }

    void ConfigureEmissionModule()
    {
        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = true;
        emission.rateOverTime = emissionRate;
    }

    void ConfigureShapeModule()
    {
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.position = boxCenter;
        shape.scale = boxSize;
    }

    void ConfigureLifetimeModules()
    {
        ParticleSystem.ColorOverLifetimeModule colorModule =
            particles.colorOverLifetime;
        colorModule.enabled = true;
        colorModule.color = colorOverLifetime;

        ParticleSystem.SizeOverLifetimeModule sizeModule =
            particles.sizeOverLifetime;
        sizeModule.enabled = true;
        sizeModule.separateAxes = false;
        sizeModule.size = new ParticleSystem.MinMaxCurve(
            1f,
            sizeOverLifetime);

        ParticleSystem.VelocityOverLifetimeModule velocityModule =
            particles.velocityOverLifetime;
        velocityModule.enabled = false;

        ParticleSystem.NoiseModule noiseModule = particles.noise;
        noiseModule.enabled = false;

        ParticleSystem.TrailModule trailModule = particles.trails;
        trailModule.enabled = false;
    }

    void ConfigureTextureSheetModule()
    {
        ParticleSystem.TextureSheetAnimationModule textureSheet =
            particles.textureSheetAnimation;
        textureSheet.enabled = true;
        textureSheet.mode = ParticleSystemAnimationMode.Grid;
        textureSheet.numTilesX = 1;
        textureSheet.numTilesY = 4;
        textureSheet.animation = ParticleSystemAnimationType.SingleRow;
        textureSheet.rowMode = ParticleSystemAnimationRowMode.Random;
        textureSheet.frameOverTime =
            new ParticleSystem.MinMaxCurve(0f);
        textureSheet.startFrame =
            new ParticleSystem.MinMaxCurve(0f);
        textureSheet.cycleCount = 1;
    }

    void ConfigureRenderer()
    {
        particleRenderer.renderMode =
            ParticleSystemRenderMode.Billboard;
        particleRenderer.alignment =
            ParticleSystemRenderSpace.View;
        particleRenderer.sortMode =
            ParticleSystemSortMode.YoungestInFront;
        particleRenderer.sortingOrder = sortingOrder;
        particleRenderer.shadowCastingMode = ShadowCastingMode.Off;
        particleRenderer.receiveShadows = false;
        particleRenderer.lightProbeUsage = LightProbeUsage.Off;
        particleRenderer.reflectionProbeUsage =
            ReflectionProbeUsage.Off;

        Material material = materialOverride;
        if (material == null)
            material = EnsureRuntimeMaterial();
        if (material != null)
            particleRenderer.sharedMaterial = material;

        if (propertyBlock == null)
            propertyBlock = new MaterialPropertyBlock();

        particleRenderer.GetPropertyBlock(propertyBlock);
        if (lightningAtlas != null)
            propertyBlock.SetTexture(BaseMapId, lightningAtlas);
        propertyBlock.SetColor(TintColorId, tintColor);
        propertyBlock.SetFloat(
            EmissionIntensityId,
            emissionIntensity);
        propertyBlock.SetFloat(
            WhiteCoreStrengthId,
            whiteCoreStrength);
        particleRenderer.SetPropertyBlock(propertyBlock);
    }

    Material EnsureRuntimeMaterial()
    {
        if (runtimeMaterial != null)
            return runtimeMaterial;

        Shader shader = Resources.Load<Shader>(ShaderResourcePath);
        if (shader == null)
            shader = Shader.Find("NAN2026/VFX/Red Lightning Sprite");
        if (shader == null)
            return null;

        runtimeMaterial = new Material(shader)
        {
            name = "RedLightningSprite_Runtime",
            hideFlags = HideFlags.DontSave
        };
        return runtimeMaterial;
    }

    void DestroyRuntimeMaterial()
    {
        if (runtimeMaterial == null)
            return;

        if (Application.isPlaying)
            Destroy(runtimeMaterial);
        else
            DestroyImmediate(runtimeMaterial);
        runtimeMaterial = null;
    }

    static Gradient CreateDefaultColorOverLifetime()
    {
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(
                    new Color(1f, 0.72f, 0.58f),
                    1f)
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(1f, 0.04f),
                new GradientAlphaKey(0.72f, 0.35f),
                new GradientAlphaKey(1f, 0.5f),
                new GradientAlphaKey(0.45f, 0.82f),
                new GradientAlphaKey(0f, 1f)
            });
        return gradient;
    }

    static AnimationCurve CreateDefaultSizeOverLifetime()
    {
        return new AnimationCurve(
            new Keyframe(0f, 0.82f),
            new Keyframe(0.06f, 1f),
            new Keyframe(0.78f, 1f),
            new Keyframe(1f, 0.88f));
    }
}
