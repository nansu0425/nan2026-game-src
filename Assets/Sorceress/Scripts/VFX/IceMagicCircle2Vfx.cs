using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Unity Particle System / mesh reconstruction of the Unreal Niagara asset
/// NS_Ice_Magic_Circle2. This component is visual-only: damage, range checks,
/// and the directional freeze applied by Cold-Infused Ice Nova intentionally
/// live outside this class.
/// </summary>
[DisallowMultipleComponent]
public sealed class IceMagicCircle2Vfx : MonoBehaviour
{
    const int MaximumPoolSize = 3;
    const float AuthoredLifetime = 4.05f;
    const string ResourceRoot = "VFX/IceMagic/Circle2/";
    const string PrefabResourcePath =
        ResourceRoot + "NS_Ice_Magic_Circle2_Unity";

    static readonly int OpacityId = Shader.PropertyToID("_Opacity");
    static readonly Queue<IceMagicCircle2Vfx> pool = new();
    static Transform poolRoot;

    [Header("Playback")]
    [SerializeField] bool playOnStart = true;
    [SerializeField] bool destroyAfterPlay = true;
    [SerializeField, Min(0.5f)] float lifetime = 2f;
    [SerializeField, Min(1f)] float effectRadius = 4.25f;

    [Header("Extracted Unreal Assets")]
    [SerializeField] Mesh planeMesh;

    [Header("Unity Reconstruction Materials")]
    [SerializeField] Material runeMaterial;
    [SerializeField] Material frostMaterial;
    [SerializeField] Material mistMaterial;

    readonly List<GroundLayer> groundLayers = new();
    MaterialPropertyBlock propertyBlock;

    Transform runtimeRoot;
    Mesh frostDiscMesh;
    ParticleSystem mistParticles;
    System.Random smokeRandom;
    float smokeSpawnAccumulator;
    float elapsed;
    float playbackSpeed = 1f;
    bool isPlaying;
    bool pooledInstance;

    public bool IsPlaying => isPlaying;
    public bool HasValidAssets =>
        planeMesh != null &&
        runeMaterial != null &&
        frostMaterial != null &&
        mistMaterial != null;
    public float EffectRadius => effectRadius;
    public int PlaybackCount { get; private set; }

    void Awake()
    {
        propertyBlock = new MaterialPropertyBlock();
    }

    void Start()
    {
        if (playOnStart)
            Play();
    }

    void Update()
    {
        if (!isPlaying)
            return;

        // Keep the original Niagara timing relationships while fitting the
        // complete authored 4.05-second sequence into the requested lifetime.
        float timelineDelta = Time.deltaTime * playbackSpeed;
        elapsed += timelineDelta;
        EmitSourceSmoke(timelineDelta);
        AnimateGround();

        if (elapsed + 0.0001f < AuthoredLifetime)
            return;

        isPlaying = false;
        if (pooledInstance)
        {
            ReturnToPool(this);
            return;
        }
        if (destroyAfterPlay)
        {
            Destroy(gameObject);
        }
        else
        {
            if (runtimeRoot != null)
                runtimeRoot.gameObject.SetActive(false);
        }
    }

    void OnDisable()
    {
        isPlaying = false;
    }

    void OnDestroy()
    {
        DestroyUnityObject(frostDiscMesh);
        frostDiscMesh = null;
    }

    /// <summary>Restarts the complete visual timeline at this transform.</summary>
    public void Play()
    {
        ResolveResources();
        if (!HasValidAssets)
        {
            Debug.LogError(
                "[IceMagicCircle2Vfx] Extracted Ice Magic assets or " +
                "reconstruction materials are missing.",
                this);
            return;
        }

        elapsed = 0f;
        playbackSpeed =
            AuthoredLifetime / Mathf.Max(0.5f, lifetime);
        isPlaying = true;
        PlaybackCount++;

        EnsureRuntime();
        if (runtimeRoot == null)
            return;

        runtimeRoot.gameObject.SetActive(true);
        ResetRuntimePlayback();
    }

    /// <summary>
    /// Instantiates and plays the reusable Resources prefab. The forward
    /// direction only determines the rune's initial orientation; this VFX is
    /// radial and contains no gameplay hit logic.
    /// </summary>
    public static IceMagicCircle2Vfx Spawn(
        Vector3 worldPosition,
        Vector3 worldForward)
    {
        IceMagicCircle2Vfx effect = Acquire();
        if (effect == null)
        {
            return null;
        }

        Vector3 flatForward = Vector3.ProjectOnPlane(
            worldForward,
            Vector3.up);
        Quaternion rotation =
            flatForward.sqrMagnitude > 0.0001f
                ? Quaternion.LookRotation(flatForward.normalized, Vector3.up)
                : Quaternion.identity;
        effect.transform.SetParent(null, true);
        effect.transform.SetPositionAndRotation(worldPosition, rotation);
        effect.gameObject.SetActive(true);
        effect.Play();
        return effect;
    }

    public static void Prewarm(int count = 1)
    {
        int targetCount = Mathf.Clamp(count, 0, MaximumPoolSize);
        while (CountValidPooledInstances() < targetCount)
        {
            IceMagicCircle2Vfx effect = CreatePooledInstance();
            if (effect == null)
                break;
            ReturnToPool(effect);
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetPoolState()
    {
        pool.Clear();
        poolRoot = null;
    }

    public void Configure(
        Mesh extractedPlaneMesh,
        Material circleRuneMaterial,
        Material groundFrostMaterial,
        Material frostMistMaterial)
    {
        planeMesh = extractedPlaneMesh;
        runeMaterial = circleRuneMaterial;
        frostMaterial = groundFrostMaterial;
        mistMaterial = frostMistMaterial;
    }

    void BuildGroundLayers()
    {
        // Niagara Circle: one 2 m source plane at a uniform scale of 6.2.
        // It is intentionally fixed in place; the source effect does not use
        // the expanding/echoing discs from the earlier approximation.
        CreateGroundLayer(
            "Circle",
            runeMaterial,
            0.022f,
            12.4f,
            12.4f,
            0f,
            0.8f,
            1.9f,
            1.3f,
            0.95f,
            2);
    }

    void CreateGroundLayer(
        string objectName,
        Material material,
        float yOffset,
        float startDiameter,
        float endDiameter,
        float delay,
        float growDuration,
        float holdDuration,
        float fadeDuration,
        float maximumOpacity,
        int sortingOrder,
        Mesh overrideMesh = null)
    {
        Mesh layerMesh = overrideMesh != null ? overrideMesh : planeMesh;
        GameObject layerObject = new(objectName);
        Transform layerTransform = layerObject.transform;
        layerTransform.SetParent(runtimeRoot, false);
        layerTransform.localPosition = Vector3.up * yOffset;
        layerTransform.localRotation = GetHorizontalPlaneRotation(layerMesh);

        MeshFilter filter = layerObject.AddComponent<MeshFilter>();
        filter.sharedMesh = layerMesh;
        MeshRenderer renderer = layerObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.sortingOrder = sortingOrder;

        float meshDiameter = GetPlaneDiameter(layerMesh);
        groundLayers.Add(new GroundLayer
        {
            Transform = layerTransform,
            Renderer = renderer,
            StartScale = startDiameter / meshDiameter,
            EndScale = endDiameter / meshDiameter,
            Delay = delay,
            GrowDuration = growDuration,
            HoldDuration = holdDuration,
            FadeDuration = fadeDuration,
            MaximumOpacity = maximumOpacity
        });
    }

    void BuildGroundFrost()
    {
        // Rendering 200 translucent plane cards exposes their rectangular
        // silhouettes in Unity even when their edge alpha is very small.
        // One world-noise disc produces the same dense frost bed without any
        // card boundaries and is substantially cheaper to render.
        CreateGroundLayer(
            "Plane_FrostDisc",
            frostMaterial,
            0.012f,
            9f,
            9f,
            0f,
            0.2f,
            2.85f,
            0.9f,
            0.72f,
            0,
            GetOrCreateFrostDiscMesh());
    }

    void BuildMistBurst()
    {
        GameObject mistObject = new("Smoke");
        mistObject.transform.SetParent(runtimeRoot, false);
        mistObject.transform.localPosition = Vector3.up * 0.05f;

        mistParticles = mistObject.AddComponent<ParticleSystem>();
        mistParticles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = mistParticles.main;
        main.duration = 2.5f;
        main.loop = false;
        main.playOnAwake = false;
        main.startSpeed = 0f;
        main.startSize = 1f;
        main.startColor = Color.white;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.scalingMode = ParticleSystemScalingMode.Local;
        main.simulationSpeed = playbackSpeed;
        main.maxParticles = 400;
        main.stopAction = ParticleSystemStopAction.None;

        ParticleSystem.EmissionModule emission = mistParticles.emission;
        emission.enabled = false;

        ParticleSystem.ShapeModule shape = mistParticles.shape;
        shape.enabled = false;

        ParticleSystem.SizeOverLifetimeModule size =
            mistParticles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 0.35f),
                new Keyframe(0.25f, 1f),
                new Keyframe(1f, 1.12f)));

        ParticleSystem.ColorOverLifetimeModule color =
            mistParticles.colorOverLifetime;
        color.enabled = true;
        Gradient fade = new();
        fade.SetKeys(
            new[]
            {
                new GradientColorKey(
                    new Color(0.42898f, 0.859179f, 1f),
                    0f),
                new GradientColorKey(Color.white, 1f)
            },
            new[]
            {
                new GradientAlphaKey(0.8f, 0f),
                new GradientAlphaKey(0.2f, 1f)
            });
        color.color = new ParticleSystem.MinMaxGradient(fade);

        ParticleSystem.RotationOverLifetimeModule rotation =
            mistParticles.rotationOverLifetime;
        rotation.enabled = true;
        rotation.z = new ParticleSystem.MinMaxCurve(-0.42f, 0.42f);

        ParticleSystem.TextureSheetAnimationModule sheet =
            mistParticles.textureSheetAnimation;
        sheet.enabled = true;
        sheet.mode = ParticleSystemAnimationMode.Grid;
        sheet.numTilesX = 4;
        sheet.numTilesY = 4;
        sheet.animation = ParticleSystemAnimationType.WholeSheet;
        sheet.frameOverTime = new ParticleSystem.MinMaxCurve(
            1f,
            AnimationCurve.Linear(0f, 0f, 1f, 1f));
        sheet.cycleCount = 1;

        ParticleSystemRenderer renderer =
            mistObject.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = mistMaterial;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.alignment = ParticleSystemRenderSpace.View;
        renderer.sortMode = ParticleSystemSortMode.YoungestInFront;
        renderer.sortingOrder = 6;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        smokeRandom = new System.Random(0x534D4F4B);
        smokeSpawnAccumulator = 0f;
    }

    void EnsureRuntime()
    {
        if (runtimeRoot != null)
            return;

        runtimeRoot = new GameObject("Circle2_Runtime").transform;
        runtimeRoot.SetParent(transform, false);
        BuildGroundLayers();
        BuildGroundFrost();
        BuildMistBurst();
    }

    void ResetRuntimePlayback()
    {
        foreach (GroundLayer layer in groundLayers)
        {
            if (layer?.Transform == null || layer.Renderer == null)
                continue;
            layer.Transform.localScale = Vector3.zero;
            SetOpacity(layer.Renderer, 0f);
        }

        smokeRandom = new System.Random(0x534D4F4B);
        smokeSpawnAccumulator = 0f;
        if (mistParticles == null)
            return;
        mistParticles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = mistParticles.main;
        main.simulationSpeed = playbackSpeed;
        mistParticles.Play(false);
    }

    static IceMagicCircle2Vfx Acquire()
    {
        while (pool.Count > 0)
        {
            IceMagicCircle2Vfx candidate = pool.Dequeue();
            if (candidate != null)
                return candidate;
        }
        return CreatePooledInstance();
    }

    static IceMagicCircle2Vfx CreatePooledInstance()
    {
        IceMagicCircle2Vfx prefab =
            Resources.Load<IceMagicCircle2Vfx>(PrefabResourcePath);
        if (prefab == null)
        {
            Debug.LogError(
                "[IceMagicCircle2Vfx] Prefab was not found at Resources/" +
                PrefabResourcePath + ".");
            return null;
        }

        EnsurePoolRoot();
        IceMagicCircle2Vfx effect = Instantiate(prefab, poolRoot);
        effect.name = "IceMagicCircle2Vfx_Pooled";
        effect.playOnStart = false;
        effect.destroyAfterPlay = false;
        effect.pooledInstance = true;
        effect.ResolveResources();
        SorceressVfxShaderWarmup.WarmMaterials(
            effect.runeMaterial,
            effect.frostMaterial,
            effect.mistMaterial);
        if (effect.HasValidAssets)
            effect.EnsureRuntime();
        effect.gameObject.SetActive(false);
        return effect;
    }

    static void ReturnToPool(IceMagicCircle2Vfx effect)
    {
        if (effect == null)
            return;
        if (pool.Count >= MaximumPoolSize)
        {
            Destroy(effect.gameObject);
            return;
        }

        EnsurePoolRoot();
        effect.isPlaying = false;
        effect.gameObject.SetActive(false);
        effect.transform.SetParent(poolRoot, false);
        pool.Enqueue(effect);
    }

    static int CountValidPooledInstances()
    {
        int count = 0;
        foreach (IceMagicCircle2Vfx effect in pool)
        {
            if (effect != null)
                count++;
        }
        return count;
    }

    static void EnsurePoolRoot()
    {
        if (poolRoot != null)
            return;
        GameObject root = new("SorceressIceMagicCirclePool");
        root.hideFlags = HideFlags.DontSave;
        poolRoot = root.transform;
    }

    void EmitSourceSmoke(float deltaTime)
    {
        if (mistParticles == null || elapsed > 2.5f)
            return;

        // Niagara Smoke: 150 particles/s, R=4 m with Disc Coverage=.8,
        // which maps to an annulus whose inner radius is sqrt(.2) * R.
        smokeSpawnAccumulator += deltaTime * 150f;
        int spawnCount = Mathf.FloorToInt(smokeSpawnAccumulator);
        smokeSpawnAccumulator -= spawnCount;
        for (int index = 0; index < spawnCount; index++)
        {
            float angle = Range(smokeRandom, 0f, Mathf.PI * 2f);
            float radius = 4f * Mathf.Sqrt(Range(smokeRandom, 0.2f, 1f));
            Vector3 outward = new(
                Mathf.Sin(angle),
                0f,
                Mathf.Cos(angle));
            ParticleSystem.EmitParams emit = new()
            {
                position = outward * radius,
                velocity = outward * Range(smokeRandom, 1f, 2f) +
                    Vector3.up * Range(smokeRandom, 0.05f, 0.25f),
                rotation = Range(smokeRandom, -Mathf.PI, Mathf.PI),
                startLifetime = Range(smokeRandom, 1f, 1.5f),
                startSize = Range(smokeRandom, 2f, 4f),
                startColor = Color.white,
                randomSeed = (uint)smokeRandom.Next(1, int.MaxValue)
            };
            mistParticles.Emit(emit, 1);
        }
    }

    void AnimateGround()
    {
        foreach (GroundLayer layer in groundLayers)
        {
            float age = elapsed - layer.Delay;
            if (age < 0f)
            {
                layer.Transform.localScale = Vector3.zero;
                SetOpacity(layer.Renderer, 0f);
                continue;
            }

            float grow = Mathf.Clamp01(age / layer.GrowDuration);
            float easedGrow = 1f - Mathf.Pow(1f - grow, 3f);
            float scale = Mathf.Lerp(
                layer.StartScale,
                layer.EndScale,
                easedGrow);
            layer.Transform.localScale = Vector3.one * scale;

            float fadeStart = layer.GrowDuration + layer.HoldDuration;
            float opacity = layer.MaximumOpacity;
            if (age < layer.GrowDuration)
                opacity *= Mathf.SmoothStep(0f, 1f, grow);
            else if (age > fadeStart)
                opacity *= 1f - Mathf.Clamp01(
                    (age - fadeStart) / layer.FadeDuration);
            SetOpacity(layer.Renderer, opacity);
        }
    }

    void SetOpacity(Renderer renderer, float opacity)
    {
        propertyBlock ??= new MaterialPropertyBlock();
        renderer.GetPropertyBlock(propertyBlock);
        propertyBlock.SetFloat(OpacityId, Mathf.Clamp01(opacity));
        renderer.SetPropertyBlock(propertyBlock);
        propertyBlock.Clear();
    }

    void ResolveResources()
    {
        if (planeMesh == null)
            planeMesh = LoadMesh(ResourceRoot + "Mesh/SM_Ice_Magic_Plane1");

        runeMaterial ??= Resources.Load<Material>(
            ResourceRoot + "M_IceMagic_Circle2_Rune");
        frostMaterial ??= Resources.Load<Material>(
            ResourceRoot + "M_IceMagic_Circle2_Frost");
        mistMaterial ??= Resources.Load<Material>(
            ResourceRoot + "M_IceMagic_Circle2_Mist");
    }

    static Mesh LoadMesh(string resourcePath)
    {
        GameObject model = Resources.Load<GameObject>(resourcePath);
        MeshFilter filter =
            model != null
                ? model.GetComponentInChildren<MeshFilter>(true)
                : null;
        return filter != null ? filter.sharedMesh : null;
    }

    void ClearRuntime()
    {
        groundLayers.Clear();
        mistParticles = null;
        smokeRandom = null;
        smokeSpawnAccumulator = 0f;

        if (runtimeRoot == null)
            return;

        if (Application.isPlaying)
            Destroy(runtimeRoot.gameObject);
        else
            DestroyImmediate(runtimeRoot.gameObject);
        runtimeRoot = null;
    }

    Mesh GetOrCreateFrostDiscMesh()
    {
        if (frostDiscMesh != null)
            return frostDiscMesh;

        const int segmentCount = 64;
        Vector3[] vertices = new Vector3[segmentCount + 1];
        Vector3[] normals = new Vector3[segmentCount + 1];
        Vector2[] uvs = new Vector2[segmentCount + 1];
        int[] triangles = new int[segmentCount * 3];
        vertices[0] = Vector3.zero;
        normals[0] = Vector3.up;
        uvs[0] = new Vector2(0.5f, 0.5f);

        for (int index = 0; index < segmentCount; index++)
        {
            float angle = index * Mathf.PI * 2f / segmentCount;
            float x = Mathf.Sin(angle);
            float z = Mathf.Cos(angle);
            vertices[index + 1] = new Vector3(x, 0f, z);
            normals[index + 1] = Vector3.up;
            uvs[index + 1] = new Vector2(x * 0.5f + 0.5f, z * 0.5f + 0.5f);

            int triangle = index * 3;
            triangles[triangle] = 0;
            triangles[triangle + 1] = index + 1;
            triangles[triangle + 2] = (index + 1) % segmentCount + 1;
        }

        frostDiscMesh = new Mesh
        {
            name = "IceMagicFrostDisc_Runtime",
            hideFlags = HideFlags.DontSave
        };
        frostDiscMesh.vertices = vertices;
        frostDiscMesh.normals = normals;
        frostDiscMesh.uv = uvs;
        frostDiscMesh.triangles = triangles;
        frostDiscMesh.RecalculateBounds();
        frostDiscMesh.UploadMeshData(true);
        return frostDiscMesh;
    }

    static void DestroyUnityObject(UnityEngine.Object target)
    {
        if (target == null)
            return;
        if (Application.isPlaying)
            Destroy(target);
        else
            DestroyImmediate(target);
    }

    static Quaternion GetHorizontalPlaneRotation(Mesh mesh)
    {
        Vector3 size = mesh.bounds.size;
        // Unreal's XY plane normally arrives as Unity XZ. This fallback keeps
        // the effect horizontal if an FBX importer preserves it as XY.
        return size.z + 0.0001f < size.y
            ? Quaternion.Euler(90f, 0f, 0f)
            : Quaternion.identity;
    }

    static float GetPlaneDiameter(Mesh mesh)
    {
        Vector3 size = mesh.bounds.size;
        return Mathf.Max(0.0001f, Mathf.Max(size.x, Mathf.Max(size.y, size.z)));
    }

    static float Range(System.Random random, float minimum, float maximum)
    {
        return Mathf.Lerp(minimum, maximum, (float)random.NextDouble());
    }

    [Serializable]
    sealed class GroundLayer
    {
        public Transform Transform;
        public MeshRenderer Renderer;
        public float StartScale;
        public float EndScale;
        public float Delay;
        public float GrowDuration;
        public float HoldDuration;
        public float FadeDuration;
        public float MaximumOpacity;
    }

}

/// <summary>
/// Warms the common URP passes for Sorceress-only VFX shaders while the
/// selected character is being prepared, before a combat cast needs them.
/// </summary>
public static class SorceressVfxShaderWarmup
{
    static readonly HashSet<int> warmedShaderIds = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetState()
    {
        warmedShaderIds.Clear();
    }

    public static void WarmMaterials(params Material[] materials)
    {
        if (materials == null)
            return;
        foreach (Material material in materials)
        {
            if (material != null)
                WarmShader(material.shader);
        }
    }

    public static void WarmRendererMaterials(GameObject root)
    {
        if (root == null)
            return;
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null)
                continue;
            foreach (Material material in renderer.sharedMaterials)
            {
                if (material != null)
                    WarmShader(material.shader);
            }
        }
    }

    public static void WarmShader(Shader shader)
    {
        if (shader == null || !warmedShaderIds.Add(shader.GetInstanceID()))
            return;

        ShaderVariantCollection variants = new();
        TryAddVariant(
            variants,
            shader,
            PassType.ScriptableRenderPipeline);
        TryAddVariant(
            variants,
            shader,
            PassType.ScriptableRenderPipelineDefaultUnlit);
        if (variants.variantCount > 0)
            variants.WarmUp();
    }

    static void TryAddVariant(
        ShaderVariantCollection variants,
        Shader shader,
        PassType passType)
    {
        try
        {
            variants.Add(
                new ShaderVariantCollection.ShaderVariant(
                    shader,
                    passType));
        }
        catch (ArgumentException)
        {
            // Some shaders do not expose both SRP pass types.
        }
    }
}
