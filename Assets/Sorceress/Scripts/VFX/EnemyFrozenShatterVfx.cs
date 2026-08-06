using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Shared, grow-on-demand pool for the mesh particles emitted when an enemy
/// dies while frozen. The first four instances are normally prepared when the
/// Monk is selected; concurrent overflow creates one more reusable instance.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(ParticleSystem))]
public sealed class EnemyFrozenShatterVfx : MonoBehaviour
{
    static Stack<EnemyFrozenShatterVfx> available = new();
    static List<EnemyFrozenShatterVfx> all = new();
    static Transform poolRoot;

    ParticleSystem particles;
    ParticleSystemRenderer particleRenderer;
    float releaseAt;
    bool inPool = true;

    public static int PoolSize => all.Count;
    public ParticleSystem Particles => particles;

    void Awake()
    {
        particles = GetComponent<ParticleSystem>();
        particleRenderer = GetComponent<ParticleSystemRenderer>();
        ConfigureParticleSystem();
    }

    void Update()
    {
        if (!inPool && Time.time >= releaseAt)
            ReturnToPool(this);
    }

    public static void Prewarm(
        int capacity,
        Mesh particleMesh,
        Material particleMaterial)
    {
        int safeCapacity = Mathf.Max(0, capacity);
        EnsurePoolRoot();
        while (all.Count < safeCapacity)
            CreatePooledEffect(particleMesh, particleMaterial);

        foreach (EnemyFrozenShatterVfx effect in all)
            effect?.SetRendererAssets(particleMesh, particleMaterial);
    }

    public static ParticleSystem Play(
        int layer,
        Mesh particleMesh,
        Material particleMaterial,
        float lifetime)
    {
        if (particleMesh == null || particleMaterial == null)
            return null;

        EnsurePoolRoot();
        EnemyFrozenShatterVfx effect = TakeFromPool(
            particleMesh,
            particleMaterial);
        effect.gameObject.layer = layer;
        effect.gameObject.SetActive(true);
        effect.inPool = false;
        effect.releaseAt = Time.time + Mathf.Max(0.1f, lifetime);
        effect.particles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);
        effect.particles.Play(false);
        return effect.particles;
    }

    static EnemyFrozenShatterVfx TakeFromPool(
        Mesh particleMesh,
        Material particleMaterial)
    {
        while (available.Count > 0)
        {
            EnemyFrozenShatterVfx candidate = available.Pop();
            if (candidate == null)
                continue;
            candidate.SetRendererAssets(particleMesh, particleMaterial);
            return candidate;
        }
        return CreatePooledEffect(particleMesh, particleMaterial, false);
    }

    static EnemyFrozenShatterVfx CreatePooledEffect(
        Mesh particleMesh,
        Material particleMaterial,
        bool enqueue = true)
    {
        EnsurePoolRoot();
        GameObject effectObject = new("FrozenEnemyShatter_Pooled");
        effectObject.hideFlags = HideFlags.DontSave;
        effectObject.transform.SetParent(poolRoot, false);
        effectObject.AddComponent<ParticleSystem>();
        EnemyFrozenShatterVfx effect =
            effectObject.AddComponent<EnemyFrozenShatterVfx>();
        effect.SetRendererAssets(particleMesh, particleMaterial);
        effect.inPool = enqueue;
        all.Add(effect);
        if (enqueue)
        {
            effectObject.SetActive(false);
            available.Push(effect);
        }
        return effect;
    }

    static void ReturnToPool(EnemyFrozenShatterVfx effect)
    {
        if (effect == null || effect.inPool)
            return;

        effect.inPool = true;
        effect.releaseAt = 0f;
        effect.particles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);
        effect.transform.SetParent(poolRoot, false);
        effect.transform.localPosition = Vector3.zero;
        effect.transform.localRotation = Quaternion.identity;
        effect.gameObject.SetActive(false);
        available.Push(effect);
    }

    void ConfigureParticleSystem()
    {
        particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = particles.main;
        main.duration = 0.12f;
        main.loop = false;
        main.playOnAwake = false;
        main.startSpeed = 0f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.45f);
        main.startSize3D = true;
        main.startSize = 1f;
        main.startColor = Color.white;
        main.gravityModifier = new ParticleSystem.MinMaxCurve(0.85f, 1.3f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        main.maxParticles = 56;
        main.stopAction = ParticleSystemStopAction.None;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = false;

        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        color.color = new ParticleSystem.MinMaxGradient(
            CreateShatterAlphaGradient());

        ParticleSystem.SizeOverLifetimeModule size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 0.72f),
                new Keyframe(0.12f, 1f),
                new Keyframe(0.72f, 0.88f),
                new Keyframe(1f, 0f)));

        ParticleSystem.RotationOverLifetimeModule rotation =
            particles.rotationOverLifetime;
        rotation.enabled = true;
        rotation.separateAxes = true;
        rotation.x = new ParticleSystem.MinMaxCurve(-3f, 3f);
        rotation.y = new ParticleSystem.MinMaxCurve(-4f, 4f);
        rotation.z = new ParticleSystem.MinMaxCurve(-3f, 3f);

        particleRenderer.renderMode = ParticleSystemRenderMode.Mesh;
        particleRenderer.alignment = ParticleSystemRenderSpace.World;
        particleRenderer.enableGPUInstancing = true;
        particleRenderer.sortingOrder = 12;
        particleRenderer.shadowCastingMode = ShadowCastingMode.Off;
        particleRenderer.receiveShadows = false;
        particleRenderer.lightProbeUsage = LightProbeUsage.Off;
        particleRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    void SetRendererAssets(Mesh particleMesh, Material particleMaterial)
    {
        if (particleRenderer == null)
            particleRenderer = GetComponent<ParticleSystemRenderer>();
        particleRenderer.mesh = particleMesh;
        particleRenderer.sharedMaterial = particleMaterial;
    }

    static Gradient CreateShatterAlphaGradient()
    {
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(new Color(0.56f, 0.9f, 1f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(1f, 0.72f),
                new GradientAlphaKey(0f, 1f)
            });
        return gradient;
    }

    static void EnsurePoolRoot()
    {
        if (poolRoot != null)
            return;
        GameObject rootObject = new("EnemyFrozenShatterVfxPool");
        rootObject.hideFlags = HideFlags.DontSave;
        DontDestroyOnLoad(rootObject);
        poolRoot = rootObject.transform;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        available = new Stack<EnemyFrozenShatterVfx>();
        all = new List<EnemyFrozenShatterVfx>();
        poolRoot = null;
    }
}
