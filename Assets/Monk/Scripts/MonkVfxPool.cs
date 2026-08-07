using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Loads and warms Monk-only VFX resources when the Monk visual is created,
/// then owns reusable instances for the three E-element presentations.
/// Persistent aura, staff ribbon, and rush components already live on the
/// character and therefore do not need a second object pool.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-120)]
public sealed class MonkVfxPool : MonoBehaviour
{
    const int InitialPoolSize = 1;
    const int InitialEnemyFreezePoolSize =
        EnemyDirectionalFreezeVfx.DefaultConcurrentPoolCapacity;

    readonly Queue<MonkIceSpikeVfx> availableIce = new();
    readonly Queue<MonkElementNoneSmokeVfx> availableNone = new();
    readonly Queue<MonkLightningTripleSweepVfx> availableLightning = new();
    readonly HashSet<MonkIceSpikeVfx> idleIce = new();
    readonly HashSet<MonkElementNoneSmokeVfx> idleNone = new();
    readonly HashSet<MonkLightningTripleSweepVfx> idleLightning = new();
    readonly HashSet<MonkIceSpikeVfx> activeIce = new();
    readonly HashSet<MonkElementNoneSmokeVfx> activeNone = new();
    readonly HashSet<MonkLightningTripleSweepVfx> activeLightning = new();
    readonly List<MonkIceSpikeVfx> allIce = new();
    readonly List<MonkElementNoneSmokeVfx> allNone = new();
    readonly List<MonkLightningTripleSweepVfx> allLightning = new();
    readonly List<Shader> loadedShaders = new();

    GameObject crystalModel;
    Texture2D noiseTexture;
    Texture2D normalTexture;
    Shader crystalShader;
    Shader groundShader;
    Shader sparkShader;
    float maximumDistance;
    float travelDuration;
    float primarySpacing;
    int endpointCount;
    LayerMask groundLayers;
    float groundOffset;
    Transform poolRoot;
    ShaderVariantCollection warmupVariants;
    Coroutine iceShatterRendererPrewarmRoutine;
    MonkIceSpikeVfx iceShatterRendererPrewarmEffect;
    bool configured;
    bool disposing;
    bool iceShatterRendererPrewarmPending;

    public bool IsReady { get; private set; }
    public int IcePoolSize => allIce.Count;
    public int NonePoolSize => allNone.Count;
    public int LightningPoolSize => allLightning.Count;
    public int WarmedShaderCount => loadedShaders.Count;
    public bool HasPrewarmedIceShatterRenderer { get; private set; }
    public bool IsIceShatterRendererPrewarming =>
        iceShatterRendererPrewarmRoutine != null;
    public int IceShatterParticleCapacity => allIce.Count > 0 &&
        allIce[0] != null
            ? allIce[0].ShatterParticleCapacity
            : 0;
    public int EnemyFreezePoolCapacity =>
        EnemyDirectionalFreezeVfx.ConcurrentPoolCapacity;
    public int EnemyFreezePrewarmedTargetCount { get; private set; }

    public void Configure(
        GameObject extractedCrystalModel,
        Texture2D extractedNoiseTexture,
        Texture2D extractedNormalTexture,
        Shader iceCrystalShader,
        Shader iceGroundShader,
        Shader iceSparkShader,
        float castMaximumDistance,
        float waveTravelDuration,
        float spikeSpacing,
        int finalClusterCount,
        LayerMask castGroundLayers,
        float castGroundOffset)
    {
        if (configured)
            return;

        crystalModel = extractedCrystalModel;
        noiseTexture = extractedNoiseTexture;
        normalTexture = extractedNormalTexture;
        crystalShader = iceCrystalShader;
        groundShader = iceGroundShader;
        sparkShader = iceSparkShader;
        maximumDistance = Mathf.Max(0.5f, castMaximumDistance);
        travelDuration = Mathf.Max(0.04f, waveTravelDuration);
        primarySpacing = Mathf.Max(0.04f, spikeSpacing);
        endpointCount = Mathf.Clamp(finalClusterCount, 2, 10);
        groundLayers = castGroundLayers;
        groundOffset = castGroundOffset;
        configured = true;

        EnsurePoolRoot();
        PreloadMonkAssets();
        EnemyFreezePrewarmedTargetCount =
            EnemyDirectionalFreezeVfx.PrewarmActiveEnemies(
                InitialEnemyFreezePoolSize);
        WarmShaders();
        PrewarmEffects();
        iceShatterRendererPrewarmPending = allIce.Count > 0;
        RefreshReadyState();
        TryStartIceShatterRendererPrewarm();
    }

    public MonkIceSpikeVfx AcquireIce(
        Vector3 position,
        Quaternion rotation)
    {
        if (!configured)
            return null;

        MonkIceSpikeVfx effect = TakeAvailable(
            availableIce,
            idleIce) ?? CreateIceEffect(prewarm: false);
        if (effect == null)
            return null;

        Activate(effect.transform, position, rotation);
        activeIce.Add(effect);
        return effect;
    }

    public MonkElementNoneSmokeVfx AcquireNone(
        Vector3 position,
        Quaternion rotation)
    {
        if (!configured)
            return null;

        MonkElementNoneSmokeVfx effect = TakeAvailable(
            availableNone,
            idleNone) ?? CreateNoneEffect(prewarm: false);
        if (effect == null)
            return null;

        Activate(effect.transform, position, rotation);
        activeNone.Add(effect);
        return effect;
    }

    public MonkLightningTripleSweepVfx AcquireLightning(
        Vector3 position,
        Quaternion rotation)
    {
        if (!configured)
            return null;

        MonkLightningTripleSweepVfx effect = TakeAvailable(
            availableLightning,
            idleLightning) ?? CreateLightningEffect(prewarm: false);
        if (effect == null)
            return null;

        Activate(effect.transform, position, rotation);
        activeLightning.Add(effect);
        return effect;
    }

    public void Release(MonkIceSpikeVfx effect) => ReturnIce(effect);

    public void Release(MonkElementNoneSmokeVfx effect) => ReturnNone(effect);

    public void Release(MonkLightningTripleSweepVfx effect) =>
        ReturnLightning(effect);

    void PreloadMonkAssets()
    {
        MonkLightningTripleSweepVfx.PreloadAssets();
        MonkTempleBellElementImpactVfx.PreloadAssets();
        MonkTempleBellImpactVfx.PreloadAssets();
        MonkTempleBellStaffGroundBurstVfx.PreloadAssets();
        MonkTempleBellLightningBurstVfx.PreloadAssets();
        MonkTempleBellIceBurstVfx.PreloadAssets();
        MonkTempleBellRadialSmoke.PreloadAssets();
        MonkTempleBellShatterVfx.PreloadAssets();
    }

    void WarmShaders()
    {
        HashSet<Shader> shaders = new();
        AddShader(shaders, crystalShader);
        AddShader(shaders, groundShader);
        AddShader(shaders, sparkShader);
        AddResourceShaders(shaders, "VFX/Elements");
        AddResourceShaders(shaders, "VFX/IceMagic/IceSpike/Shaders");
        AddResourceShaders(shaders, "VFX/TempleBell/Shaders");
        AddResourceShaders(shaders, "VFX/ChainLightning");
        AddResourceShaders(
            shaders,
            "VFX/Meteor/Imported/P_Smoke_C/Shaders");
        AddShader(shaders, Resources.Load<Shader>("VFX/MonkRushAfterimage"));
        AddShader(shaders, Shader.Find("Sprites/Default"));
        AddShader(
            shaders,
            Shader.Find("Universal Render Pipeline/Particles/Unlit"));

        warmupVariants = new ShaderVariantCollection();
        foreach (Shader shader in shaders)
        {
            if (shader == null)
                continue;
            loadedShaders.Add(shader);
            AddWarmupVariant(
                shader,
                PassType.ScriptableRenderPipeline);
            AddWarmupVariant(
                shader,
                PassType.ScriptableRenderPipelineDefaultUnlit);
        }
        if (warmupVariants.variantCount > 0)
            warmupVariants.WarmUp();
    }

    void AddWarmupVariant(Shader shader, PassType passType)
    {
        try
        {
            warmupVariants.Add(
                new ShaderVariantCollection.ShaderVariant(
                    shader,
                    passType));
        }
        catch (ArgumentException)
        {
            // The shader simply does not expose this SRP pass type.
        }
    }

    static void AddResourceShaders(
        HashSet<Shader> shaders,
        string resourcePath)
    {
        foreach (Shader shader in Resources.LoadAll<Shader>(resourcePath))
            AddShader(shaders, shader);
    }

    static void AddShader(HashSet<Shader> shaders, Shader shader)
    {
        if (shader != null)
            shaders.Add(shader);
    }

    void PrewarmEffects()
    {
        while (allIce.Count < InitialPoolSize)
            CreateIceEffect(prewarm: true);
        while (allNone.Count < InitialPoolSize)
            CreateNoneEffect(prewarm: true);
        while (allLightning.Count < InitialPoolSize)
            CreateLightningEffect(prewarm: true);
    }

    void OnEnable()
    {
        if (configured)
            TryStartIceShatterRendererPrewarm();
    }

    void TryStartIceShatterRendererPrewarm()
    {
        if (!iceShatterRendererPrewarmPending ||
            HasPrewarmedIceShatterRenderer ||
            iceShatterRendererPrewarmRoutine != null ||
            !isActiveAndEnabled)
        {
            return;
        }

        MonkIceSpikeVfx effect = TakeAvailable(
            availableIce,
            idleIce);
        if (effect == null)
            return;

        Activate(effect.transform, transform.position, Quaternion.identity);
        activeIce.Add(effect);
        if (!effect.BeginShatterRendererPrewarm())
        {
            ReturnIce(effect);
            iceShatterRendererPrewarmPending = false;
            Debug.LogWarning(
                "[MonkVfxPool] Ice shatter renderer prewarm could not " +
                "fill the particle capacity.",
                this);
            RefreshReadyState();
            return;
        }

        iceShatterRendererPrewarmEffect = effect;
        iceShatterRendererPrewarmRoutine = StartCoroutine(
            CompleteIceShatterRendererPrewarm(effect));
    }

    IEnumerator CompleteIceShatterRendererPrewarm(
        MonkIceSpikeVfx effect)
    {
        // ParticleSystem.ScheduleGeometryJobs runs during the camera render.
        // Keep the invisible maximum-capacity burst alive until that render
        // has completed, then clear it and return the same object to the pool.
        yield return new WaitForEndOfFrame();

        if (disposing || effect == null)
            yield break;

        effect.CompleteShatterRendererPrewarm();
        iceShatterRendererPrewarmEffect = null;
        iceShatterRendererPrewarmRoutine = null;
        HasPrewarmedIceShatterRenderer = true;
        iceShatterRendererPrewarmPending = false;
        ReturnIce(effect);
        RefreshReadyState();
    }

    void CancelIceShatterRendererPrewarm()
    {
        if (iceShatterRendererPrewarmRoutine != null)
            StopCoroutine(iceShatterRendererPrewarmRoutine);
        iceShatterRendererPrewarmRoutine = null;

        MonkIceSpikeVfx effect = iceShatterRendererPrewarmEffect;
        iceShatterRendererPrewarmEffect = null;
        if (effect != null)
        {
            effect.CompleteShatterRendererPrewarm();
            ReturnIce(effect);
        }
    }

    void RefreshReadyState()
    {
        IsReady = allIce.Count >= InitialPoolSize &&
            allNone.Count >= InitialPoolSize &&
            allLightning.Count >= InitialPoolSize &&
            EnemyFreezePoolCapacity >= InitialEnemyFreezePoolSize &&
            HasPrewarmedIceShatterRenderer;
    }

    MonkIceSpikeVfx CreateIceEffect(bool prewarm)
    {
        GameObject effectObject = CreateEffectObject("MonkIceSpikeVfx_Pooled");
        MonkIceSpikeVfx effect =
            effectObject.AddComponent<MonkIceSpikeVfx>();
        effect.SetPoolRelease(ReturnIce);
        allIce.Add(effect);
        if (!effect.Prepare(
                crystalModel,
                noiseTexture,
                normalTexture,
                crystalShader,
                groundShader,
                sparkShader))
        {
            allIce.Remove(effect);
            Destroy(effectObject);
            return null;
        }

        if (prewarm)
        {
            effect.Initialize(
                crystalModel,
                noiseTexture,
                normalTexture,
                crystalShader,
                groundShader,
                sparkShader,
                Vector3.forward,
                maximumDistance,
                travelDuration,
                primarySpacing,
                endpointCount,
                groundLayers,
                groundOffset);
            ReturnIce(effect);
        }
        return effect;
    }

    MonkElementNoneSmokeVfx CreateNoneEffect(bool prewarm)
    {
        GameObject effectObject = CreateEffectObject(
            "MonkElementNoneSmokeVfx_Pooled");
        MonkElementNoneSmokeVfx effect =
            effectObject.AddComponent<MonkElementNoneSmokeVfx>();
        effect.SetPoolRelease(ReturnNone);
        allNone.Add(effect);
        if (!effect.Prepare())
        {
            allNone.Remove(effect);
            Destroy(effectObject);
            return null;
        }

        if (prewarm)
        {
            effect.Initialize(
                Vector3.forward,
                maximumDistance,
                travelDuration,
                primarySpacing,
                endpointCount,
                groundLayers,
                groundOffset);
            ReturnNone(effect);
        }
        return effect;
    }

    MonkLightningTripleSweepVfx CreateLightningEffect(bool prewarm)
    {
        GameObject effectObject = CreateEffectObject(
            "MonkLightningTripleSweepVfx_Pooled");
        MonkLightningTripleSweepVfx effect =
            effectObject.AddComponent<MonkLightningTripleSweepVfx>();
        effect.SetPoolRelease(ReturnLightning);
        allLightning.Add(effect);
        if (prewarm && !effect.Initialize(
                Vector3.forward,
                maximumDistance,
                groundLayers,
                groundOffset))
        {
            allLightning.Remove(effect);
            Destroy(effectObject);
            return null;
        }
        if (prewarm)
            ReturnLightning(effect);
        return effect;
    }

    GameObject CreateEffectObject(string objectName)
    {
        GameObject effectObject = new(objectName)
        {
            hideFlags = HideFlags.DontSave,
        };
        effectObject.transform.SetPositionAndRotation(
            transform.position,
            Quaternion.identity);
        return effectObject;
    }

    void ReturnIce(MonkIceSpikeVfx effect)
    {
        if (effect == null || disposing || !idleIce.Add(effect))
            return;
        activeIce.Remove(effect);
        effect.StopForPool();
        Deactivate(effect.transform);
        availableIce.Enqueue(effect);
    }

    void ReturnNone(MonkElementNoneSmokeVfx effect)
    {
        if (effect == null || disposing || !idleNone.Add(effect))
            return;
        activeNone.Remove(effect);
        effect.StopForPool();
        Deactivate(effect.transform);
        availableNone.Enqueue(effect);
    }

    void ReturnLightning(MonkLightningTripleSweepVfx effect)
    {
        if (effect == null || disposing || !idleLightning.Add(effect))
            return;
        activeLightning.Remove(effect);
        effect.StopForPool();
        Deactivate(effect.transform);
        availableLightning.Enqueue(effect);
    }

    static T TakeAvailable<T>(Queue<T> available, HashSet<T> idle)
        where T : Component
    {
        while (available.Count > 0)
        {
            T candidate = available.Dequeue();
            idle.Remove(candidate);
            if (candidate != null)
                return candidate;
        }
        return null;
    }

    static void Activate(
        Transform effect,
        Vector3 position,
        Quaternion rotation)
    {
        effect.SetParent(null, false);
        effect.SetPositionAndRotation(position, rotation);
        effect.localScale = Vector3.one;
        effect.gameObject.SetActive(true);
    }

    void Deactivate(Transform effect)
    {
        effect.gameObject.SetActive(false);
        effect.SetParent(poolRoot, false);
    }

    void EnsurePoolRoot()
    {
        if (poolRoot != null)
            return;
        GameObject rootObject = new($"MonkVfxPool_{GetInstanceID()}")
        {
            hideFlags = HideFlags.DontSave,
        };
        poolRoot = rootObject.transform;
    }

    void OnDisable()
    {
        if (disposing)
            return;
        CancelIceShatterRendererPrewarm();
        ReturnAllActive();
    }

    void ReturnAllActive()
    {
        MonkIceSpikeVfx[] ice = new MonkIceSpikeVfx[activeIce.Count];
        activeIce.CopyTo(ice);
        foreach (MonkIceSpikeVfx effect in ice)
            ReturnIce(effect);

        MonkElementNoneSmokeVfx[] none =
            new MonkElementNoneSmokeVfx[activeNone.Count];
        activeNone.CopyTo(none);
        foreach (MonkElementNoneSmokeVfx effect in none)
            ReturnNone(effect);

        MonkLightningTripleSweepVfx[] lightning =
            new MonkLightningTripleSweepVfx[activeLightning.Count];
        activeLightning.CopyTo(lightning);
        foreach (MonkLightningTripleSweepVfx effect in lightning)
            ReturnLightning(effect);
    }

    void OnDestroy()
    {
        if (iceShatterRendererPrewarmRoutine != null)
            StopCoroutine(iceShatterRendererPrewarmRoutine);
        iceShatterRendererPrewarmRoutine = null;
        iceShatterRendererPrewarmEffect = null;
        disposing = true;
        DestroyEffects(allIce, effect => effect.SetPoolRelease(null));
        DestroyEffects(allNone, effect => effect.SetPoolRelease(null));
        DestroyEffects(
            allLightning,
            effect => effect.SetPoolRelease(null));
        if (poolRoot != null)
            Destroy(poolRoot.gameObject);
        if (warmupVariants != null)
            Destroy(warmupVariants);
    }

    static void DestroyEffects<T>(
        List<T> effects,
        Action<T> detach)
        where T : Component
    {
        foreach (T effect in effects)
        {
            if (effect == null)
                continue;
            detach(effect);
            Destroy(effect.gameObject);
        }
        effects.Clear();
    }
}
