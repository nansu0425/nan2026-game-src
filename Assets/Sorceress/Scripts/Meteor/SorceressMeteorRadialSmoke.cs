using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Stores one radial-smoke emitter's immutable configuration so a pooled
/// meteor impact can clear and replay it without rebuilding components.
/// </summary>
public sealed class SorceressMeteorRadialSmokeEmitter : MonoBehaviour
{
    ParticleSystem particles;
    int particleCount;
    float minimumLifetime;
    float maximumLifetime;
    float minimumSize;
    float maximumSize;
    float minimumSpeed;
    float maximumSpeed;
    float minimumHeight;
    float maximumHeight;
    int seedSalt;

    public void Initialize(
        ParticleSystem configuredParticles,
        int configuredParticleCount,
        float configuredMinimumLifetime,
        float configuredMaximumLifetime,
        float configuredMinimumSize,
        float configuredMaximumSize,
        float configuredMinimumSpeed,
        float configuredMaximumSpeed,
        float configuredMinimumHeight,
        float configuredMaximumHeight,
        int configuredSeedSalt)
    {
        particles = configuredParticles;
        particleCount = configuredParticleCount;
        minimumLifetime = configuredMinimumLifetime;
        maximumLifetime = configuredMaximumLifetime;
        minimumSize = configuredMinimumSize;
        maximumSize = configuredMaximumSize;
        minimumSpeed = configuredMinimumSpeed;
        maximumSpeed = configuredMaximumSpeed;
        minimumHeight = configuredMinimumHeight;
        maximumHeight = configuredMaximumHeight;
        seedSalt = configuredSeedSalt;
    }

    public void PlayEffect(int seed)
    {
        if (particles == null)
            return;

        particles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);
        particles.Play(true);
        SorceressMeteorRadialSmoke.EmitRadialParticles(
            particles,
            particleCount,
            minimumLifetime,
            maximumLifetime,
            minimumSize,
            maximumSize,
            minimumSpeed,
            maximumSpeed,
            minimumHeight,
            maximumHeight,
            seed ^ seedSalt);
    }

    public void StopEffect()
    {
        if (particles != null)
        {
            particles.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
        }
    }
}

/// <summary>
/// Unity port of the two-emitter Unreal Cascade particle P_Smoke_C.
/// Unreal centimetres are converted to Unity metres while preserving the
/// radial cylinder velocity, Drag 2 slowdown, lifetimes, and 8x8 SubUV layer.
/// </summary>
public static class SorceressMeteorRadialSmoke
{
    const string ShaderResourcePath =
        "VFX/Meteor/Imported/P_Smoke_C/Shaders/" +
        "SorceressMeteorRadialSmoke";
    const string AnimatedTextureResourcePath =
        "VFX/Meteor/Imported/P_Fire_Big/Textures/T_Smoke_A";
    const string NoiseTextureResourcePath =
        "VFX/Meteor/Imported/P_Smoke_C/Textures/T_Smoke_B";
    const int AnimatedParticleCount = 48;
    const int NoiseParticleCount = 24;
    const float RadialSpreadMultiplier = 1.5f;

    static bool loadAttempted;
    static Shader smokeShader;
    static Texture2D animatedSmokeTexture;
    static Texture2D noiseSmokeTexture;
    static Material animatedSmokeMaterial;
    static Material noiseSmokeMaterial;

    public static void PreloadAssets()
    {
        EnsureAssets();
    }

    public static void Spawn(
        Transform root,
        float effectRadius,
        float meteorDiameter)
    {
        if (root == null || !EnsureAssets())
            return;

        float safeRadius = Mathf.Max(0.1f, effectRadius);
        float safeDiameter = Mathf.Max(0.1f, meteorDiameter);
        float effectScale = Mathf.Max(
            safeRadius / 4f,
            safeDiameter / 3.2f);
        effectScale = Mathf.Max(0.5f, effectScale);

        CreateEmitter(
            root,
            "P_Smoke_C_SubUV",
            animatedSmokeMaterial,
            AnimatedParticleCount,
            1f,
            2f,
            0.6f * effectScale,
            2f * effectScale,
            6.4f * effectScale * RadialSpreadMultiplier,
            7.6f * effectScale * RadialSpreadMultiplier,
            0.12f * effectScale,
            0.72f * effectScale,
            true,
            0.18f,
            0x5A17);
        CreateEmitter(
            root,
            "P_Smoke_C_Detail",
            noiseSmokeMaterial,
            NoiseParticleCount,
            0.1f,
            1.5f,
            0.56f * effectScale,
            1.56f * effectScale,
            6.6f * effectScale * RadialSpreadMultiplier,
            7.4f * effectScale * RadialSpreadMultiplier,
            0.08f * effectScale,
            0.54f * effectScale,
            false,
            0.06f,
            0x2C91);
    }

    static bool EnsureAssets()
    {
        if (loadAttempted)
        {
            return smokeShader != null &&
                   animatedSmokeTexture != null &&
                   noiseSmokeTexture != null &&
                   animatedSmokeMaterial != null &&
                   noiseSmokeMaterial != null;
        }

        loadAttempted = true;
        smokeShader = Resources.Load<Shader>(ShaderResourcePath);
        if (smokeShader == null)
        {
            smokeShader = Shader.Find(
                "NAN2026/VFX/SorceressMeteorRadialSmoke");
        }
        animatedSmokeTexture = Resources.Load<Texture2D>(
            AnimatedTextureResourcePath);
        noiseSmokeTexture = Resources.Load<Texture2D>(
            NoiseTextureResourcePath);
        if (smokeShader == null ||
            animatedSmokeTexture == null ||
            noiseSmokeTexture == null)
        {
            Debug.LogWarning(
                "[SorceressMeteorRadialSmoke] P_Smoke_C assets " +
                "could not be loaded.");
            return false;
        }

        animatedSmokeMaterial = CreateMaterial(
            "M_P_Smoke_C_SubUV_Unity",
            animatedSmokeTexture,
            new Color(0.34f, 0.3f, 0.28f, 1f),
            1.08f,
            0.36f,
            1.35f,
            8,
            8,
            3005);
        noiseSmokeMaterial = CreateMaterial(
            "M_P_Smoke_A_Detail_Unity",
            noiseSmokeTexture,
            new Color(0.245f, 0.215f, 0.2f, 1f),
            0.72f,
            0.08f,
            1f,
            1,
            1,
            3004);
        return true;
    }

    static Material CreateMaterial(
        string materialName,
        Texture baseTexture,
        Color tint,
        float opacity,
        float noiseStrength,
        float noiseTiling,
        int columns,
        int rows,
        int renderQueue)
    {
        Material material = new(smokeShader)
        {
            name = materialName,
            hideFlags = HideFlags.HideAndDontSave,
            renderQueue = renderQueue
        };
        material.SetTexture("_BaseMap", baseTexture);
        material.SetTexture("_NoiseMap", noiseSmokeTexture);
        material.SetColor("_TintColor", tint);
        material.SetFloat("_Opacity", opacity);
        material.SetFloat("_NoiseStrength", noiseStrength);
        material.SetFloat("_NoiseTiling", noiseTiling);
        material.SetFloat("_EdgeSoftness", 0.075f);
        material.SetFloat("_DepthFadeDistance", 0.62f);
        material.SetFloat("_SheetColumns", columns);
        material.SetFloat("_SheetRows", rows);
        material.SetFloat(
            "_ZTest",
            (float)CompareFunction.LessEqual);
        return material;
    }

    static void CreateEmitter(
        Transform root,
        string objectName,
        Material material,
        int particleCount,
        float minimumLifetime,
        float maximumLifetime,
        float minimumSize,
        float maximumSize,
        float minimumSpeed,
        float maximumSpeed,
        float minimumHeight,
        float maximumHeight,
        bool animateSubUv,
        float sortingFudge,
        int seedSalt)
    {
        GameObject particleObject = new(objectName);
        particleObject.transform.SetParent(root, false);
        particleObject.transform.localPosition = Vector3.up * 0.08f;
        ParticleSystem particles =
            particleObject.AddComponent<ParticleSystem>();
        particles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = particles.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 0.05f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.stopAction = ParticleSystemStopAction.None;
        main.maxParticles = particleCount;
        main.startLifetime = new ParticleSystem.MinMaxCurve(
            minimumLifetime,
            maximumLifetime);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(
            minimumSize,
            maximumSize);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            -Mathf.PI,
            Mathf.PI);
        main.gravityModifier = 0f;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = false;
        emission.rateOverTime = 0f;
        emission.rateOverDistance = 0f;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = false;

        ConfigureLifetimeModules(particles);
        ConfigureTextureSheet(particles, animateSubUv);
        ConfigureRenderer(particles, material, sortingFudge);

        SorceressMeteorRadialSmokeEmitter pooledEmitter =
            particleObject.AddComponent<SorceressMeteorRadialSmokeEmitter>();
        pooledEmitter.Initialize(
            particles,
            particleCount,
            minimumLifetime,
            maximumLifetime,
            minimumSize,
            maximumSize,
            minimumSpeed,
            maximumSpeed,
            minimumHeight,
            maximumHeight,
            seedSalt);
        pooledEmitter.PlayEffect(root.GetInstanceID());
    }

    static void ConfigureLifetimeModules(ParticleSystem particles)
    {
        ParticleSystem.SizeOverLifetimeModule size =
            particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 1f),
                new Keyframe(0.25f, 1.45f),
                new Keyframe(0.6f, 2.25f),
                new Keyframe(0.88f, 3f),
                new Keyframe(1f, 3f)));

        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(new Color(0.9f, 0.84f, 0.8f), 0.7f),
                new GradientColorKey(new Color(0.65f, 0.58f, 0.54f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(0.84f, 0.065f),
                new GradientAlphaKey(0.72f, 0.5f),
                new GradientAlphaKey(0f, 1f)
            });
        color.color = new ParticleSystem.MinMaxGradient(gradient);

        // Cascade's constant Drag 2 is approximated as exponential velocity
        // decay over normalized lifetime: exp(-2t).
        ParticleSystem.VelocityOverLifetimeModule velocity =
            particles.velocityOverLifetime;
        velocity.enabled = true;
        velocity.speedModifier = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 1f),
                new Keyframe(0.25f, 0.61f),
                new Keyframe(0.5f, 0.37f),
                new Keyframe(0.75f, 0.22f),
                new Keyframe(1f, 0.135f)));
    }

    static void ConfigureTextureSheet(
        ParticleSystem particles,
        bool animateSubUv)
    {
        ParticleSystem.TextureSheetAnimationModule sheet =
            particles.textureSheetAnimation;
        sheet.enabled = animateSubUv;
        if (!animateSubUv)
            return;

        sheet.mode = ParticleSystemAnimationMode.Grid;
        sheet.numTilesX = 8;
        sheet.numTilesY = 8;
        sheet.animation = ParticleSystemAnimationType.WholeSheet;
        sheet.timeMode = ParticleSystemAnimationTimeMode.Lifetime;
        sheet.cycleCount = 1;
        sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.08f);
        sheet.frameOverTime = new ParticleSystem.MinMaxCurve(
            1f,
            AnimationCurve.Linear(0f, 0f, 1f, 0.999f));
    }

    static void ConfigureRenderer(
        ParticleSystem particles,
        Material material,
        float sortingFudge)
    {
        ParticleSystemRenderer renderer =
            particles.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.alignment = ParticleSystemRenderSpace.View;
        renderer.sortMode = ParticleSystemSortMode.Distance;
        renderer.sortingFudge = sortingFudge;
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    internal static void EmitRadialParticles(
        ParticleSystem particles,
        int particleCount,
        float minimumLifetime,
        float maximumLifetime,
        float minimumSize,
        float maximumSize,
        float minimumSpeed,
        float maximumSpeed,
        float minimumHeight,
        float maximumHeight,
        int seed)
    {
        DeterministicRandom random = new(seed);
        Vector3 center = particles.transform.position;
        float angleStep = Mathf.PI * 2f / Mathf.Max(1, particleCount);
        for (int index = 0; index < particleCount; index++)
        {
            // Preserve a readable circular shock front. A small amount of
            // angular variation keeps the smoke organic without opening
            // visible gaps or turning the wave into scattered puffs.
            float jitter = NextRange(ref random, -0.08f, 0.08f);
            float angle = (index + jitter) * angleStep;
            Vector3 direction = new(
                Mathf.Cos(angle),
                0f,
                Mathf.Sin(angle));
            float speedRange = maximumSpeed - minimumSpeed;
            float speed = NextRange(
                ref random,
                minimumSpeed + speedRange * 0.35f,
                minimumSpeed + speedRange * 0.65f);
            float height = NextRange(
                ref random,
                minimumHeight,
                maximumHeight);
            float upwardSpeed = NextRange(
                ref random,
                0.22f,
                0.48f);

            ParticleSystem.EmitParams emit = new()
            {
                position = center + Vector3.up * height,
                velocity = direction * speed + Vector3.up * upwardSpeed,
                startLifetime = NextRange(
                    ref random,
                    minimumLifetime,
                    maximumLifetime),
                startSize = NextRange(
                    ref random,
                    minimumSize,
                    maximumSize),
                startColor = Color.white
            };
            particles.Emit(emit, 1);
        }
    }

    static float NextRange(
        ref DeterministicRandom random,
        float minimum,
        float maximum)
    {
        return Mathf.Lerp(
            minimum,
            maximum,
            random.Next01());
    }

    struct DeterministicRandom
    {
        uint state;

        public DeterministicRandom(int seed)
        {
            state = unchecked((uint)seed);
            if (state == 0u)
                state = 0x6D2B79F5u;
        }

        public float Next01()
        {
            uint value = state;
            value ^= value << 13;
            value ^= value >> 17;
            value ^= value << 5;
            state = value;
            return (value & 0x00FFFFFFu) / 16777216f;
        }
    }
}
