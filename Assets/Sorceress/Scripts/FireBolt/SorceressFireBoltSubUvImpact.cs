using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Unity Particle System reconstruction of the licensed Unreal Niagara system
/// NS_Sub_EXP_Mid_002_02. The original effect is a one-shot 8x8 explosion
/// flipbook layered with a glow, velocity-aligned sparks, and debris.
/// </summary>
public static class SorceressFireBoltSubUvImpact
{
    const int MaximumPoolSize = 8;
    const string ResourceRoot =
        "VFX/FireBolt/Impact/NS_Sub_EXP_Mid_002_02";

    static bool loadAttempted;
    static Shader impactShader;
    static Texture2D explosionTexture;
    static Texture2D debrisTexture;
    static Texture2D glowTexture;
    static Texture2D sparkTexture;
    static Material explosionMaterial;
    static Material debrisMaterial;
    static Material glowMaterial;
    static Material sparkMaterial;
    static readonly Queue<SorceressFireBoltSubUvImpactLifetime> pool = new();
    static Transform poolRoot;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetPoolState()
    {
        pool.Clear();
        poolRoot = null;
        loadAttempted = false;
        impactShader = null;
        explosionTexture = null;
        debrisTexture = null;
        glowTexture = null;
        sparkTexture = null;
        explosionMaterial = null;
        debrisMaterial = null;
        glowMaterial = null;
        sparkMaterial = null;
    }

    public static void Prewarm(int count = 2)
    {
        if (!EnsureAssets())
            return;

        int targetCount = Mathf.Clamp(count, 0, MaximumPoolSize);
        while (pool.Count < targetCount)
        {
            SorceressFireBoltSubUvImpactLifetime instance =
                CreateInstance();
            if (instance == null)
                break;
            ReturnToPool(instance);
        }
    }

    public static void Spawn(Vector3 worldPoint, Vector3 incomingDirection)
    {
        if (!EnsureAssets())
            return;

        SorceressFireBoltSubUvImpactLifetime lifetime = Acquire();
        if (lifetime == null)
            return;

        Transform root = lifetime.transform;
        root.SetParent(null, true);
        root.SetPositionAndRotation(worldPoint, Quaternion.identity);
        ConfigureImpactDirection(root, incomingDirection);
        lifetime.gameObject.SetActive(true);
        lifetime.Play(2f);
    }

    static SorceressFireBoltSubUvImpactLifetime Acquire()
    {
        while (pool.Count > 0)
        {
            SorceressFireBoltSubUvImpactLifetime candidate = pool.Dequeue();
            if (candidate != null)
                return candidate;
        }
        return CreateInstance();
    }

    static SorceressFireBoltSubUvImpactLifetime CreateInstance()
    {
        EnsurePoolRoot();
        GameObject root = new("SorceressFireBoltSubUvImpact_Pooled");
        root.transform.SetParent(poolRoot, false);
        root.SetActive(false);

        CreateExplosion(root.transform);
        CreateGlow(root.transform);
        CreateDebris(root.transform, Vector3.forward);
        CreateSparks(root.transform, Vector3.forward);

        SorceressFireBoltSubUvImpactLifetime lifetime =
            root.AddComponent<SorceressFireBoltSubUvImpactLifetime>();
        lifetime.Prepare(ReturnToPool);
        return lifetime;
    }

    static void ReturnToPool(SorceressFireBoltSubUvImpactLifetime instance)
    {
        if (instance == null)
            return;
        if (pool.Count >= MaximumPoolSize)
        {
            Object.Destroy(instance.gameObject);
            return;
        }

        EnsurePoolRoot();
        instance.gameObject.SetActive(false);
        instance.transform.SetParent(poolRoot, false);
        pool.Enqueue(instance);
    }

    static void EnsurePoolRoot()
    {
        if (poolRoot != null)
            return;
        GameObject root = new("SorceressFireBoltImpactPool");
        root.hideFlags = HideFlags.DontSave;
        poolRoot = root.transform;
    }

    static void ConfigureImpactDirection(
        Transform root,
        Vector3 incomingDirection)
    {
        ConfigureSystemDirection(root.Find("ExplosionDebris"), incomingDirection);
        ConfigureSystemDirection(root.Find("ExplosionSparks"), incomingDirection);
    }

    static void ConfigureSystemDirection(
        Transform systemTransform,
        Vector3 incomingDirection)
    {
        if (systemTransform == null)
            return;
        ParticleSystem particles = systemTransform.GetComponent<ParticleSystem>();
        if (particles == null)
            return;
        ParticleSystem.ShapeModule shape = particles.shape;
        Vector3 planarDirection = Vector3.ProjectOnPlane(
            incomingDirection,
            Vector3.up);
        shape.position = planarDirection.sqrMagnitude > 0.0001f
            ? -planarDirection.normalized * shape.radius * 0.2f
            : Vector3.zero;
    }

    static bool EnsureAssets()
    {
        if (loadAttempted)
        {
            return impactShader != null &&
                   explosionTexture != null &&
                   debrisTexture != null &&
                   glowTexture != null &&
                   sparkTexture != null;
        }

        loadAttempted = true;
        impactShader = Resources.Load<Shader>(
            ResourceRoot + "/Shaders/SorceressSubUVImpact");
        if (impactShader == null)
            impactShader = Shader.Find("NAN2026/VFX/SorceressSubUVImpact");

        explosionTexture = LoadTexture("T_Sub_EXP_Mid_002_02");
        debrisTexture = LoadTexture("T_Sub_Debris_Glass_001");
        glowTexture = LoadTexture("T_Glow_001");
        sparkTexture = LoadTexture("T_Spark_Round_001");

        if (impactShader == null ||
            explosionTexture == null ||
            debrisTexture == null ||
            glowTexture == null ||
            sparkTexture == null)
        {
            Debug.LogWarning(
                "[SorceressFireBoltSubUvImpact] Required impact assets " +
                "could not be loaded.");
            return false;
        }

        explosionMaterial = CreateMaterial(
            "M_Sub_EXP_Mid_002_02_Unity",
            explosionTexture,
            Color.white,
            1.45f,
            1.2f,
            0.85f);
        debrisMaterial = CreateMaterial(
            "M_Sub_EXP_Debris_Unity",
            debrisTexture,
            new Color(0.72f, 0.3f, 0.08f, 0.82f),
            1.15f,
            1.3f,
            0.7f);
        glowMaterial = CreateMaterial(
            "M_Sub_EXP_Glow_Unity",
            glowTexture,
            new Color(1f, 0.24f, 0.025f, 0.75f),
            3.2f,
            1.25f,
            1.15f);
        sparkMaterial = CreateMaterial(
            "M_Sub_EXP_Spark_Unity",
            sparkTexture,
            new Color(1f, 0.2f, 0.015f, 0.95f),
            2.4f,
            1.4f,
            0.75f);
        SorceressVfxShaderWarmup.WarmMaterials(
            explosionMaterial,
            debrisMaterial,
            glowMaterial,
            sparkMaterial);
        return true;
    }

    static Texture2D LoadTexture(string assetName)
    {
        return Resources.Load<Texture2D>(
            ResourceRoot + "/Textures/" + assetName);
    }

    static Material CreateMaterial(
        string materialName,
        Texture texture,
        Color tint,
        float intensity,
        float opacity,
        float alphaPower)
    {
        Material material = new(impactShader)
        {
            name = materialName,
            hideFlags = HideFlags.HideAndDontSave
        };
        material.SetTexture("_MainTex", texture);
        material.SetColor("_Tint", tint);
        material.SetFloat("_Intensity", intensity);
        material.SetFloat("_Opacity", opacity);
        material.SetFloat("_AlphaPower", alphaPower);
        return material;
    }

    static void CreateExplosion(Transform root)
    {
        ParticleSystem particles = CreateParticleSystem(
            root,
            "SubUVExplosion",
            explosionMaterial);
        ParticleSystem.MainModule main = particles.main;
        main.duration = 0.05f;
        main.startLifetime = 1.5f;
        main.startSpeed = 0f;
        main.startSize = 2.8f;
        main.maxParticles = 1;

        SetBurst(particles, 1);
        ConfigureFlipbook(particles, 8, 8, animate: true);

        ParticleSystemRenderer renderer =
            particles.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.alignment = ParticleSystemRenderSpace.View;
        renderer.sortingFudge = 2f;
    }

    static void CreateGlow(Transform root)
    {
        ParticleSystem particles = CreateParticleSystem(
            root,
            "ExplosionGlow",
            glowMaterial);
        ParticleSystem.MainModule main = particles.main;
        main.duration = 0.04f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.1f, 0.16f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(2.4f, 3f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.maxParticles = 3;

        SetBurst(particles, 3);

        ParticleSystem.SizeOverLifetimeModule size =
            particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 0.18f),
                new Keyframe(0.22f, 1f),
                new Keyframe(1f, 0.35f)));

        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        color.color = CreateFadeGradient(
            new Color(1f, 0.32f, 0.04f, 0.78f),
            new Color(1f, 0.04f, 0.005f, 0f));
    }

    static void CreateDebris(
        Transform root,
        Vector3 incomingDirection)
    {
        ParticleSystem particles = CreateParticleSystem(
            root,
            "ExplosionDebris",
            debrisMaterial);
        ParticleSystem.MainModule main = particles.main;
        main.duration = 0.05f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.4f, 1.6f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 12f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.15f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.gravityModifier = 1f;
        main.maxParticles = 15;

        SetBurst(particles, 15);
        ConfigureUpwardCone(particles, incomingDirection, 0.5f, 65f);
        ConfigureFlipbook(particles, 3, 3, animate: false);

        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        color.color = CreateFadeGradient(
            new Color(1f, 0.42f, 0.08f, 0.85f),
            new Color(0.18f, 0.025f, 0.005f, 0f));

        ParticleSystemRenderer renderer =
            particles.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.alignment = ParticleSystemRenderSpace.View;
    }

    static void CreateSparks(
        Transform root,
        Vector3 incomingDirection)
    {
        ParticleSystem particles = CreateParticleSystem(
            root,
            "ExplosionSparks",
            sparkMaterial);
        ParticleSystem.MainModule main = particles.main;
        main.duration = 0.05f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.4f, 1.6f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 1f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.018f, 0.04f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(1f, 0.65f, 0.16f, 1f),
            new Color(1f, 0.04f, 0.005f, 0.92f));
        main.gravityModifier = 0.2f;
        main.maxParticles = 30;

        SetBurst(particles, 30);
        ConfigureUpwardCone(particles, incomingDirection, 0.12f, 68f);

        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        color.color = CreateFadeGradient(
            new Color(1f, 0.5f, 0.08f, 1f),
            new Color(0.9f, 0.01f, 0.001f, 0f));

        ParticleSystem.LimitVelocityOverLifetimeModule limit =
            particles.limitVelocityOverLifetime;
        limit.enabled = true;
        limit.limit = 10f;
        limit.dampen = 0.18f;

        ParticleSystemRenderer renderer =
            particles.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.lengthScale = 3.4f;
        renderer.velocityScale = 0.11f;
        renderer.cameraVelocityScale = 0f;
        renderer.alignment = ParticleSystemRenderSpace.View;
    }

    static ParticleSystem CreateParticleSystem(
        Transform parent,
        string objectName,
        Material material)
    {
        GameObject particleObject = new(objectName);
        particleObject.transform.SetParent(parent, false);
        ParticleSystem particles =
            particleObject.AddComponent<ParticleSystem>();
        particles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = particles.main;
        main.loop = false;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.stopAction = ParticleSystemStopAction.None;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 0f;
        emission.rateOverDistance = 0f;

        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = false;

        ParticleSystemRenderer renderer =
            particleObject.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return particles;
    }

    static void SetBurst(ParticleSystem particles, short count)
    {
        ParticleSystem.EmissionModule emission = particles.emission;
        emission.SetBursts(
            new[]
            {
                new ParticleSystem.Burst(0f, count)
            });
    }

    static void ConfigureFlipbook(
        ParticleSystem particles,
        int columns,
        int rows,
        bool animate)
    {
        ParticleSystem.TextureSheetAnimationModule sheet =
            particles.textureSheetAnimation;
        sheet.enabled = true;
        sheet.mode = ParticleSystemAnimationMode.Grid;
        sheet.numTilesX = columns;
        sheet.numTilesY = rows;
        sheet.animation = ParticleSystemAnimationType.WholeSheet;
        sheet.cycleCount = 1;

        if (animate)
        {
            sheet.startFrame = new ParticleSystem.MinMaxCurve(0f);
            sheet.frameOverTime = new ParticleSystem.MinMaxCurve(
                1f,
                AnimationCurve.Linear(0f, 0f, 1f, 0.999f));
            return;
        }

        sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.999f);
        sheet.frameOverTime = new ParticleSystem.MinMaxCurve(0f);
    }

    static void ConfigureUpwardCone(
        ParticleSystem particles,
        Vector3 incomingDirection,
        float radius,
        float angle)
    {
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.radius = radius;
        shape.radiusThickness = 1f;
        shape.angle = angle;
        shape.rotation = new Vector3(-90f, 0f, 0f);

        Vector3 planarDirection = Vector3.ProjectOnPlane(
            incomingDirection,
            Vector3.up);
        if (planarDirection.sqrMagnitude > 0.0001f)
        {
            shape.position = -planarDirection.normalized * radius * 0.2f;
        }
    }

    static ParticleSystem.MinMaxGradient CreateFadeGradient(
        Color start,
        Color end)
    {
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(start, 0f),
                new GradientColorKey(end, 1f)
            },
            new[]
            {
                new GradientAlphaKey(start.a, 0f),
                new GradientAlphaKey(start.a, 0.55f),
                new GradientAlphaKey(0f, 1f)
            });
        return new ParticleSystem.MinMaxGradient(gradient);
    }
}

sealed class SorceressFireBoltSubUvImpactLifetime : MonoBehaviour
{
    System.Action<SorceressFireBoltSubUvImpactLifetime> release;
    ParticleSystem[] particleSystems;
    float releaseAt;
    bool playing;

    public void Prepare(
        System.Action<SorceressFireBoltSubUvImpactLifetime> onRelease)
    {
        release = onRelease;
        particleSystems = GetComponentsInChildren<ParticleSystem>(true);
    }

    public void Play(float lifetime)
    {
        particleSystems ??= GetComponentsInChildren<ParticleSystem>(true);
        foreach (ParticleSystem particles in particleSystems)
        {
            if (particles == null)
                continue;
            particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            particles.Play(true);
        }
        releaseAt = Time.time + Mathf.Max(0.1f, lifetime);
        playing = true;
    }

    void Update()
    {
        if (!playing || Time.time < releaseAt)
            return;
        playing = false;
        release?.Invoke(this);
    }

    void OnDisable()
    {
        playing = false;
    }
}
