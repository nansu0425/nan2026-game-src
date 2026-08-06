using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Adds a travelling E slash and a depth-masked, progressively revealed
/// crevasse. The circular impact remains owned by DarkKnightGroundScorchVfx.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(540)]
public sealed class DarkKnightEGroundSlashVfx : MonoBehaviour
{
    const float InnerWaveAngle = 12f;
    const float OuterWaveAngle = 24f;
    const float SlashTextureAspect = 941f / 1672f;
    const float SlashBottomRadiusRatio = -0.08f;
    const float SlashTopRadiusRatio = 1.05f;
    const string DepthMaskShaderResourcePath =
        "VFX/GroundImpact/Dark/DarkECrevasseDepthMask";
    const string InteriorShaderResourcePath =
        "VFX/GroundImpact/Dark/DarkECrevasseInterior";
    const string EdgeShaderResourcePath =
        "VFX/GroundImpact/Dark/DarkECrevasseEdge";
    const string SlashShaderResourcePath =
        "VFX/GroundImpact/Dark/DarkEGroundSlash";
    const string HoleMaskResourcePath =
        "VFX/GroundImpact/Dark/Textures/T_ECrevasse_HoleMask";
    const string WallTextureResourcePath =
        "VFX/GroundImpact/Dark/Textures/T_ECrevasse_Wall";
    const string EdgeTextureResourcePath =
        "VFX/GroundImpact/Dark/Textures/T_ECrevasse_EdgeCracks";
    const string NoiseResourcePath =
        "VFX/GroundImpact/Dark/Textures/T_GroundImpact_Noise";
    const string SlashRibbonResourcePath =
        "VFX/SlashTrail/Dark/Textures/T_EGroundSlash_FilledFin";
    const string RockDebrisAlbedoResourcePath =
        "VFX/GroundImpact/Dark/Textures/T_RockDebris_Gray_Albedo";
    const string RockDebrisNormalResourcePath =
        "VFX/GroundImpact/Dark/Textures/T_RockDebris_Gray_Normal";

    const int InteriorRenderQueue = 1998;
    const int DepthMaskRenderQueue = 1999;
    const int EdgeRenderQueue = 2930;
    const int SlashRenderQueue = 3020;
    const int InteriorVerticesPerRow = 6;
    const byte HoleProfileThreshold = 128;

    static readonly int RevealProperty =
        Shader.PropertyToID("_Reveal");
    static readonly int ElapsedProperty =
        Shader.PropertyToID("_Elapsed");
    static readonly int TravelDurationProperty =
        Shader.PropertyToID("_TravelDuration");
    static readonly int HotDurationProperty =
        Shader.PropertyToID("_HotDuration");
    static readonly int HoldDurationProperty =
        Shader.PropertyToID("_HoldDuration");
    static readonly int FadeDurationProperty =
        Shader.PropertyToID("_FadeDuration");
    static readonly int OpacityProperty =
        Shader.PropertyToID("_Opacity");
    static readonly int SeedProperty =
        Shader.PropertyToID("_Seed");
    static readonly int TravelProgressProperty =
        Shader.PropertyToID("_TravelProgress");

    [Header("E animation impact")]
    [SerializeField, Min(0)] int skillAttackIndex = 2;
    [SerializeField, Min(1f)] float skillFrameRate = 30f;
    [SerializeField, Min(0)] int impactFrame = 26;

    [Header("Travelling ground slash")]
    [SerializeField, Min(0.1f)] float travelDistance = 15f;
    [SerializeField, Min(0.05f)] float travelDuration = 0.84f;
    [SerializeField, Min(0.1f)] float slashRadius = 1f;
    [SerializeField, Min(1f)] float slashMaximumScale = 4f;
    [SerializeField, Range(0f, 1f)] float slashCameraFacing = 0.05f;
    [SerializeField, Min(0f)] float slashSurfaceOffset = 0.035f;
    [SerializeField] Vector3 slashBladeBaseLocalPosition =
        new(0f, 0f, 0.2f);
    [SerializeField] Vector3 slashBladeTipLocalPosition =
        new(0f, 0f, 1.2f);
    [SerializeField, Min(0.1f)] float fallbackSlashInitialSize = 1f;
    [SerializeField, Min(0f)] float slashEmissionIntensity = 1.15f;

    [Header("Depth-masked linear crevasse")]
    [SerializeField, Min(0.2f)] float crevasseHalfWidth = 2.15f;
    [SerializeField, Range(5, 17)] int crevasseColumns = 13;
    [SerializeField, Range(25, 97)] int crevasseRows = 49;
    [SerializeField, Min(0.2f)] float crevasseDepth = 2.8f;
    [SerializeField, Range(0.2f, 0.75f)] float wallMidInset = 0.46f;
    [SerializeField, Min(0.015f)] float coreHalfWidth = 0.075f;
    [SerializeField, Min(0.1f)] float wallLengthTiling = 4f;
    [SerializeField, Min(0f)] float surfaceOffset = 0.012f;
    [SerializeField] Color shallowWallColor =
        new(0.15f, 0.018f, 0.01f, 1f);
    [SerializeField] Color deepWallColor =
        new(0.42f, 0.006f, 0.002f, 1f);
    [SerializeField] Color redCoreColor =
        new(8f, 0.12f, 0.012f, 1f);
    [SerializeField, Min(0f)] float interiorEmissionIntensity = 2f;
    [SerializeField, Range(0.25f, 3f)] float wallContrast = 1.35f;
    [SerializeField] Color cooledEdgeColor =
        new(0.11f, 0.004f, 0.0015f, 1f);
    [SerializeField] Color hotEdgeColor =
        new(5.2f, 0.055f, 0.004f, 1f);
    [SerializeField, Min(0f)] float edgeEmissionIntensity = 1.35f;
    [SerializeField, Range(0f, 1f)] float edgeOpacity = 0.86f;
    [SerializeField, Min(0.01f)] float hotDuration = 0.65f;
    [SerializeField, Min(0f)] float holdDuration = 2.2f;
    [SerializeField, Min(0.05f)] float fadeDuration = 1f;
    [SerializeField, Range(1, 6)] int maximumActiveCrevasses = 4;

    [Header("Crevasse rock debris")]
    [SerializeField] bool enableCrevasseDebris = true;
    [SerializeField, Min(0.2f)] float debrisSpacing = 0.6f;
    [SerializeField, Range(1, 4)] int debrisPerStep = 2;
    [SerializeField, Range(0f, 1f)] float debrisLateralMinimum = 0.2f;
    [SerializeField, Range(0f, 1f)] float debrisLateralMaximum = 0.7f;
    [SerializeField, Min(0.01f)] float debrisMinimumSize = 0.09f;
    [SerializeField, Min(0.01f)] float debrisMaximumSize = 0.28f;
    [SerializeField, Min(0f)] float debrisMinimumUpwardSpeed = 2.8f;
    [SerializeField, Min(0f)] float debrisMaximumUpwardSpeed = 5.2f;
    [SerializeField, Min(0f)] float debrisOutwardSpeed = 1.25f;
    [SerializeField, Min(0f)] float debrisGravity = 1.15f;
    [SerializeField] Color debrisColor =
        new(0.82f, 0.84f, 0.86f, 1f);

    [Header("Ground projection")]
    [SerializeField] LayerMask groundLayers = 1 << 6;
    [SerializeField, Min(0.1f)] float raycastHeight = 5f;
    [SerializeField, Min(0.1f)] float raycastDistance = 12f;
    [SerializeField, Range(0f, 89f)] float maximumGroundSlope = 55f;
    [SerializeField, Min(0f)] float fallbackForwardOffset = 0.6f;

    MannyMarkerSyncedLocomotion attackSource;
    WebGLTestPlayerController playerController;
    DarkKnightGroundScorchVfx groundScorchVfx;
    DarkKnightDarkSlashVfx darkSlashVfx;
    PlayerAugmentStats augmentStats;
    Camera visualCamera;

    Transform runtimeRoot;
    Material depthMaskMaterial;
    Material interiorMaterial;
    Material edgeMaterial;
    Material slashMaterial;
    Material debrisMaterial;
    Mesh sharedSlashMesh;
    Mesh sharedDebrisMesh;
    Vector2[] holeProfile;
    SlashInstance[] instances;
    bool runtimeReady;
    bool missingResourcesLogged;

    bool wasSkillAttacking;
    float previousAttackNormalizedTime;
    float previousAttackElapsedTime;
    int previousAttackIndex = -1;
    int scorchSpawnCountAtAttackStart;
    bool impactTriggered;
    int spawnCount;
    int lastCastWaveCount = 1;
    float lastSpawnTravelEndRatio = 1f;
    float lastSpawnInitialSlashSize = 1f;

    sealed class SlashInstance
    {
        public GameObject RootObject;
        public Transform Root;
        public Mesh SurfaceMesh;
        public MeshRenderer DepthMaskRenderer;
        public MaterialPropertyBlock DepthMaskProperties;
        public MeshRenderer EdgeRenderer;
        public MaterialPropertyBlock EdgeProperties;
        public Mesh InteriorMesh;
        public MeshRenderer InteriorRenderer;
        public MaterialPropertyBlock InteriorProperties;
        public GameObject SlashObject;
        public Transform SlashTransform;
        public MeshRenderer SlashRenderer;
        public MaterialPropertyBlock SlashProperties;
        public bool Active;
        public float StartedAt;
        public float Seed;
        public float TravelEndRatio = 1f;
        public float InitialSlashSize = 1f;
        public Vector3 Origin;
        public Vector3 Forward;
        public Vector3 SurfaceNormal;
        public ParticleSystem DebrisParticles;
        public float NextDebrisDistance;
        public int DebrisStepIndex;
    }

    float ImpactTime =>
        impactFrame / Mathf.Max(skillFrameRate, 1f);

    public bool IsRuntimeReady => runtimeReady;
    public int SpawnCount => spawnCount;
    public float TravelDistance => travelDistance;
    public float TravelDuration => travelDuration;
    public float SlashMaximumScale => slashMaximumScale;
    public float SlashVisualHalfWidthPerScale =>
        (SlashTopRadiusRatio - SlashBottomRadiusRatio) *
        SlashTextureAspect *
        0.5f *
        Mathf.Max(0.1f, slashRadius);
    public float LastSpawnTravelEndRatio => lastSpawnTravelEndRatio;
    public float LastSpawnInitialSlashSize => lastSpawnInitialSlashSize;
    public int LastCastWaveCount => lastCastWaveCount;

    public int ActiveInstanceCount
    {
        get
        {
            if (instances == null)
                return 0;

            int count = 0;
            foreach (SlashInstance instance in instances)
            {
                if (instance != null && instance.Active)
                    count++;
            }
            return count;
        }
    }

    void Awake()
    {
        ResolveDependencies();
        EnsureRuntimeResources();
    }

    void OnEnable()
    {
        ResolveDependencies();
        EnsureRuntimeResources();
    }

    void LateUpdate()
    {
        ResolveDependencies();
        EnsureRuntimeResources();
        UpdateSkillTrigger();
        UpdateInstances(Time.time);
    }

    void OnDisable()
    {
        ResetAttackTracking();
        DestroyRuntimeObjects();
    }

    void OnDestroy()
    {
        DestroyRuntimeObjects();
    }

    void OnValidate()
    {
        skillAttackIndex = Mathf.Max(0, skillAttackIndex);
        skillFrameRate = Mathf.Max(1f, skillFrameRate);
        impactFrame = Mathf.Max(0, impactFrame);
        travelDistance = Mathf.Max(0.1f, travelDistance);
        travelDuration = Mathf.Max(0.05f, travelDuration);
        slashRadius = Mathf.Max(0.1f, slashRadius);
        slashMaximumScale = Mathf.Max(1f, slashMaximumScale);
        slashCameraFacing = Mathf.Clamp01(slashCameraFacing);
        slashSurfaceOffset = Mathf.Max(0f, slashSurfaceOffset);
        fallbackSlashInitialSize =
            Mathf.Max(0.1f, fallbackSlashInitialSize);
        slashEmissionIntensity =
            Mathf.Max(0f, slashEmissionIntensity);

        crevasseHalfWidth = Mathf.Max(0.2f, crevasseHalfWidth);
        crevasseColumns = Mathf.Clamp(crevasseColumns, 5, 17);
        if ((crevasseColumns & 1) == 0)
            crevasseColumns++;
        crevasseRows = Mathf.Clamp(crevasseRows, 25, 97);
        crevasseDepth = Mathf.Max(0.2f, crevasseDepth);
        wallMidInset = Mathf.Clamp(wallMidInset, 0.2f, 0.75f);
        coreHalfWidth = Mathf.Clamp(
            coreHalfWidth,
            0.015f,
            crevasseHalfWidth * 0.2f);
        wallLengthTiling = Mathf.Max(0.1f, wallLengthTiling);
        surfaceOffset = Mathf.Max(0f, surfaceOffset);
        interiorEmissionIntensity =
            Mathf.Max(0f, interiorEmissionIntensity);
        wallContrast = Mathf.Clamp(wallContrast, 0.25f, 3f);
        edgeEmissionIntensity =
            Mathf.Max(0f, edgeEmissionIntensity);
        edgeOpacity = Mathf.Clamp01(edgeOpacity);
        hotDuration = Mathf.Max(0.01f, hotDuration);
        holdDuration = Mathf.Max(0f, holdDuration);
        fadeDuration = Mathf.Max(0.05f, fadeDuration);
        maximumActiveCrevasses =
            Mathf.Clamp(maximumActiveCrevasses, 1, 6);

        debrisSpacing = Mathf.Max(0.2f, debrisSpacing);
        debrisPerStep = Mathf.Clamp(debrisPerStep, 1, 4);
        debrisLateralMinimum =
            Mathf.Clamp01(debrisLateralMinimum);
        debrisLateralMaximum = Mathf.Clamp(
            debrisLateralMaximum,
            debrisLateralMinimum,
            1f);
        debrisMinimumSize = Mathf.Max(0.01f, debrisMinimumSize);
        debrisMaximumSize = Mathf.Max(
            debrisMinimumSize,
            debrisMaximumSize);
        debrisMinimumUpwardSpeed =
            Mathf.Max(0f, debrisMinimumUpwardSpeed);
        debrisMaximumUpwardSpeed = Mathf.Max(
            debrisMinimumUpwardSpeed,
            debrisMaximumUpwardSpeed);
        debrisOutwardSpeed = Mathf.Max(0f, debrisOutwardSpeed);
        debrisGravity = Mathf.Max(0f, debrisGravity);

        raycastHeight = Mathf.Max(0.1f, raycastHeight);
        raycastDistance = Mathf.Max(0.1f, raycastDistance);
        maximumGroundSlope =
            Mathf.Clamp(maximumGroundSlope, 0f, 89f);
        fallbackForwardOffset =
            Mathf.Max(0f, fallbackForwardOffset);
    }

    void ResolveDependencies()
    {
        if (attackSource == null)
            attackSource = GetComponent<MannyMarkerSyncedLocomotion>();
        if (playerController == null)
        {
            playerController =
                GetComponentInParent<WebGLTestPlayerController>();
        }
        if (groundScorchVfx == null)
            groundScorchVfx = GetComponent<DarkKnightGroundScorchVfx>();
        if (darkSlashVfx == null)
            darkSlashVfx = GetComponent<DarkKnightDarkSlashVfx>();
        if (augmentStats == null)
            augmentStats = FindFirstObjectByType<PlayerAugmentStats>();
        if (visualCamera == null)
            visualCamera = Camera.main;
    }

    void EnsureRuntimeResources()
    {
        if (runtimeReady)
            return;

        Shader loadedDepthMaskShader =
            Resources.Load<Shader>(DepthMaskShaderResourcePath);
        Shader loadedInteriorShader =
            Resources.Load<Shader>(InteriorShaderResourcePath);
        Shader loadedEdgeShader =
            Resources.Load<Shader>(EdgeShaderResourcePath);
        Shader loadedSlashShader =
            Resources.Load<Shader>(SlashShaderResourcePath);
        Texture2D holeMask =
            Resources.Load<Texture2D>(HoleMaskResourcePath);
        Texture2D wallTexture =
            Resources.Load<Texture2D>(WallTextureResourcePath);
        Texture2D edgeTexture =
            Resources.Load<Texture2D>(EdgeTextureResourcePath);
        Texture2D noiseTexture =
            Resources.Load<Texture2D>(NoiseResourcePath);
        Texture2D slashRibbon =
            Resources.Load<Texture2D>(SlashRibbonResourcePath);

        if (loadedDepthMaskShader == null ||
            loadedInteriorShader == null ||
            loadedEdgeShader == null ||
            loadedSlashShader == null ||
            holeMask == null ||
            wallTexture == null ||
            edgeTexture == null ||
            noiseTexture == null ||
            slashRibbon == null ||
            !TryBuildHoleProfile(holeMask, out holeProfile))
        {
            if (!missingResourcesLogged)
            {
                Debug.LogError(
                    "Dark Knight E crevasse resources are missing or " +
                    "the hole mask is not readable.",
                    this);
                missingResourcesLogged = true;
            }
            return;
        }

        depthMaskMaterial = new Material(loadedDepthMaskShader)
        {
            name = "MI_DarkECrevasseDepthMask_Runtime",
            hideFlags = HideFlags.DontSave,
            renderQueue = DepthMaskRenderQueue
        };
        depthMaskMaterial.SetTexture("_HoleMask", holeMask);
        depthMaskMaterial.SetTexture("_NoiseTex", noiseTexture);

        interiorMaterial = new Material(loadedInteriorShader)
        {
            name = "MI_DarkECrevasseInterior_Runtime",
            hideFlags = HideFlags.DontSave,
            renderQueue = InteriorRenderQueue
        };
        interiorMaterial.SetTexture("_WallTex", wallTexture);
        interiorMaterial.SetTexture("_NoiseTex", noiseTexture);
        interiorMaterial.SetColor(
            "_ShallowColor",
            shallowWallColor);
        interiorMaterial.SetColor("_DeepColor", deepWallColor);
        interiorMaterial.SetColor("_CoreColor", redCoreColor);
        interiorMaterial.SetFloat(
            "_EmissionIntensity",
            interiorEmissionIntensity);
        interiorMaterial.SetFloat("_WallContrast", wallContrast);

        edgeMaterial = new Material(loadedEdgeShader)
        {
            name = "MI_DarkECrevasseTaperedEdge_Runtime",
            hideFlags = HideFlags.DontSave,
            renderQueue = EdgeRenderQueue
        };
        edgeMaterial.SetTexture("_HoleMask", holeMask);
        edgeMaterial.SetTexture("_EdgeTex", edgeTexture);
        edgeMaterial.SetTexture("_NoiseTex", noiseTexture);
        edgeMaterial.SetColor("_EdgeColor", cooledEdgeColor);
        edgeMaterial.SetColor("_HotColor", hotEdgeColor);
        edgeMaterial.SetFloat(
            "_EmissionIntensity",
            edgeEmissionIntensity);
        edgeMaterial.SetFloat("_Opacity", edgeOpacity);

        slashMaterial = new Material(loadedSlashShader)
        {
            name = "MI_DarkEGroundSlash_Runtime",
            hideFlags = HideFlags.DontSave,
            renderQueue = SlashRenderQueue
        };
        slashMaterial.SetTexture("_MainTex", slashRibbon);
        slashMaterial.SetTexture("_NoiseTex", noiseTexture);
        slashMaterial.SetFloat(
            "_EmissionIntensity",
            slashEmissionIntensity);

        if (enableCrevasseDebris)
        {
            Texture2D debrisAlbedo =
                Resources.Load<Texture2D>(
                    RockDebrisAlbedoResourcePath);
            Texture2D debrisNormal =
                Resources.Load<Texture2D>(
                    RockDebrisNormalResourcePath);
            Shader debrisShader = Shader.Find(
                "Universal Render Pipeline/Lit");
            if (debrisShader == null)
            {
                debrisShader = Shader.Find(
                    "Universal Render Pipeline/Simple Lit");
            }
            if (debrisShader != null)
            {
                debrisMaterial = new Material(debrisShader)
                {
                    name = "MI_DarkECrevasseDebris_Runtime",
                    hideFlags = HideFlags.DontSave
                };
                debrisMaterial.SetColor("_BaseColor", debrisColor);
                if (debrisAlbedo != null)
                {
                    debrisMaterial.SetTexture(
                        "_BaseMap",
                        debrisAlbedo);
                }
                if (debrisNormal != null)
                {
                    debrisMaterial.SetTexture(
                        "_BumpMap",
                        debrisNormal);
                    debrisMaterial.SetFloat("_BumpScale", 0.42f);
                    debrisMaterial.EnableKeyword("_NORMALMAP");
                }
                debrisMaterial.SetFloat("_Metallic", 0f);
                debrisMaterial.SetFloat("_Smoothness", 0.14f);
                debrisMaterial.enableInstancing = true;
                sharedDebrisMesh = CreateDebrisMesh();
            }
        }

        sharedSlashMesh = CreateSlashMesh();
        GameObject rootObject =
            new("DarkKnightEGroundSlashVFX");
        rootObject.hideFlags = HideFlags.DontSave;
        runtimeRoot = rootObject.transform;
        runtimeRoot.SetPositionAndRotation(
            Vector3.zero,
            Quaternion.identity);
        runtimeRoot.localScale = Vector3.one;

        instances = new SlashInstance[
            Mathf.Max(maximumActiveCrevasses, 5)];
        for (int index = 0; index < instances.Length; index++)
            instances[index] = CreateInstance(index);

        missingResourcesLogged = false;
        runtimeReady = true;
    }

    SlashInstance CreateInstance(int index)
    {
        GameObject rootObject =
            new($"EGroundSlash_{index}");
        rootObject.hideFlags = HideFlags.DontSave;
        rootObject.layer = gameObject.layer;
        rootObject.transform.SetParent(runtimeRoot, false);

        Mesh surfaceMesh = new()
        {
            name = $"DarkECrevasseSurface_RuntimeMesh_{index}",
            hideFlags = HideFlags.DontSave,
            indexFormat = IndexFormat.UInt16
        };
        surfaceMesh.MarkDynamic();

        MeshRenderer depthMaskRenderer = CreateMeshObject(
            "CrevasseInvisibleDepthMask",
            rootObject.transform,
            surfaceMesh,
            depthMaskMaterial,
            0,
            false,
            out _);
        MeshRenderer edgeRenderer = CreateMeshObject(
            "CrevasseTaperedEdgeCracks",
            rootObject.transform,
            surfaceMesh,
            edgeMaterial,
            8,
            false,
            out _);
        Mesh interiorMesh = new()
        {
            name = $"DarkECrevasseInterior_RuntimeMesh_{index}",
            hideFlags = HideFlags.DontSave,
            indexFormat = IndexFormat.UInt16
        };
        interiorMesh.MarkDynamic();
        MeshRenderer interiorRenderer = CreateMeshObject(
            "CrevasseRedInterior",
            rootObject.transform,
            interiorMesh,
            interiorMaterial,
            -1,
            true,
            out _);

        MeshRenderer slashRenderer = CreateMeshObject(
            "TravellingGroundSlash",
            rootObject.transform,
            sharedSlashMesh,
            slashMaterial,
            10,
            false,
            out Transform slashTransform);
        GameObject slashObject = slashRenderer.gameObject;
        slashObject.SetActive(false);

        ParticleSystem debrisParticles = null;
        if (enableCrevasseDebris &&
            sharedDebrisMesh != null &&
            debrisMaterial != null)
        {
            GameObject debrisObject = new("CrevasseRockDebris");
            debrisObject.hideFlags = HideFlags.DontSave;
            debrisObject.layer = rootObject.layer;
            debrisObject.transform.SetParent(rootObject.transform, false);
            debrisParticles =
                debrisObject.AddComponent<ParticleSystem>();
            ConfigureDebrisParticles(debrisParticles);
        }

        SlashInstance instance = new()
        {
            RootObject = rootObject,
            Root = rootObject.transform,
            SurfaceMesh = surfaceMesh,
            DepthMaskRenderer = depthMaskRenderer,
            DepthMaskProperties = new MaterialPropertyBlock(),
            EdgeRenderer = edgeRenderer,
            EdgeProperties = new MaterialPropertyBlock(),
            InteriorMesh = interiorMesh,
            InteriorRenderer = interiorRenderer,
            InteriorProperties = new MaterialPropertyBlock(),
            SlashObject = slashObject,
            SlashTransform = slashTransform,
            SlashRenderer = slashRenderer,
            SlashProperties = new MaterialPropertyBlock(),
            DebrisParticles = debrisParticles
        };
        rootObject.SetActive(false);
        return instance;
    }

    void ConfigureDebrisParticles(ParticleSystem particles)
    {
        particles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = particles.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = Mathf.Max(1f, travelDuration + 0.1f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = Mathf.Clamp(
            Mathf.CeilToInt(travelDistance / debrisSpacing) *
            debrisPerStep + 8,
            16,
            128);
        main.startLifetime =
            new ParticleSystem.MinMaxCurve(0.58f, 1.08f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(
            debrisMinimumSize,
            debrisMaximumSize);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.gravityModifier = debrisGravity;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = false;

        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = false;

        ParticleSystem.RotationOverLifetimeModule rotation =
            particles.rotationOverLifetime;
        rotation.enabled = true;
        rotation.separateAxes = true;
        rotation.x = new ParticleSystem.MinMaxCurve(-5f, 5f);
        rotation.y = new ParticleSystem.MinMaxCurve(-7f, 7f);
        rotation.z = new ParticleSystem.MinMaxCurve(-6f, 6f);

        ParticleSystemRenderer renderer =
            particles.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Mesh;
        renderer.mesh = sharedDebrisMesh;
        renderer.sharedMaterial = debrisMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    static Mesh CreateDebrisMesh()
    {
        Mesh mesh = new()
        {
            name = "DarkECrevasseDebris_RuntimeMesh",
            hideFlags = HideFlags.DontSave
        };
        Vector3[] corners =
        {
            new Vector3(-0.62f, -0.34f, -0.48f),
            new Vector3(0.53f, -0.29f, -0.57f),
            new Vector3(0.68f, -0.22f, 0.41f),
            new Vector3(-0.49f, -0.31f, 0.59f),
            new Vector3(-0.38f, 0.43f, -0.32f),
            new Vector3(0.41f, 0.51f, -0.35f),
            new Vector3(0.47f, 0.38f, 0.34f),
            new Vector3(-0.31f, 0.47f, 0.39f)
        };
        int[] faceCorners =
        {
            0, 3, 2, 1,
            4, 5, 6, 7,
            0, 1, 5, 4,
            1, 2, 6, 5,
            2, 3, 7, 6,
            3, 0, 4, 7
        };
        Vector2[] faceUvs =
        {
            new(0f, 0f),
            new(0f, 1f),
            new(1f, 1f),
            new(1f, 0f)
        };
        Vector3[] vertices = new Vector3[24];
        Vector2[] uvs = new Vector2[24];
        int[] triangles = new int[36];
        for (int face = 0; face < 6; face++)
        {
            int vertexStart = face * 4;
            int triangleStart = face * 6;
            for (int corner = 0; corner < 4; corner++)
            {
                vertices[vertexStart + corner] =
                    corners[faceCorners[vertexStart + corner]];
                uvs[vertexStart + corner] = faceUvs[corner];
            }
            triangles[triangleStart] = vertexStart;
            triangles[triangleStart + 1] = vertexStart + 1;
            triangles[triangleStart + 2] = vertexStart + 2;
            triangles[triangleStart + 3] = vertexStart;
            triangles[triangleStart + 4] = vertexStart + 2;
            triangles[triangleStart + 5] = vertexStart + 3;
        }
        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        return mesh;
    }

    static MeshRenderer CreateMeshObject(
        string objectName,
        Transform parent,
        Mesh mesh,
        Material material,
        int sortingOrder,
        bool receiveShadows,
        out Transform objectTransform)
    {
        GameObject child = new(objectName);
        child.hideFlags = HideFlags.DontSave;
        child.layer = parent.gameObject.layer;
        child.transform.SetParent(parent, false);
        objectTransform = child.transform;

        MeshFilter filter = child.AddComponent<MeshFilter>();
        filter.sharedMesh = mesh;
        MeshRenderer renderer =
            child.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.sortingOrder = sortingOrder;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = receiveShadows;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage =
            ReflectionProbeUsage.Off;
        renderer.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
        renderer.allowOcclusionWhenDynamic = false;
        return renderer;
    }

    Mesh CreateSlashMesh()
    {
        // The silhouette now comes entirely from the texture alpha. This
        // is a plain vertical card with no curved or extruded geometry.
        float bottom = SlashBottomRadiusRatio * slashRadius;
        float top = SlashTopRadiusRatio * slashRadius;
        float halfWidth =
            (top - bottom) *
            SlashTextureAspect *
            0.5f;
        Vector3[] vertices =
        {
            new(-halfWidth, bottom, 0f),
            new(halfWidth, bottom, 0f),
            new(-halfWidth, top, 0f),
            new(halfWidth, top, 0f)
        };
        Vector3[] normals =
        {
            Vector3.back,
            Vector3.back,
            Vector3.back,
            Vector3.back
        };
        Vector2[] uvs =
        {
            new(0f, 0f),
            new(1f, 0f),
            new(0f, 1f),
            new(1f, 1f)
        };
        int[] indices =
        {
            0, 1, 2,
            1, 3, 2
        };
        Mesh mesh = new()
        {
            name = "DarkEGroundSlash_RuntimeCard",
            hideFlags = HideFlags.DontSave,
        };
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.triangles = indices;
        mesh.RecalculateBounds();
        return mesh;
    }

    bool TryBuildHoleProfile(
        Texture2D holeMask,
        out Vector2[] profile)
    {
        profile = null;
        if (holeMask == null ||
            holeMask.width < 2 ||
            holeMask.height < 2)
        {
            return false;
        }

        Color32[] pixels;
        try
        {
            pixels = holeMask.GetPixels32();
        }
        catch (UnityException exception)
        {
            Debug.LogError(
                "T_ECrevasse_HoleMask must keep Read/Write enabled. " +
                exception.Message,
                this);
            return false;
        }

        int sampleCount =
            Mathf.Clamp(holeMask.height, 64, 256);
        Vector2[] sampledProfile = new Vector2[sampleCount];
        for (int sample = 0; sample < sampleCount; sample++)
        {
            float t = sample / (float)(sampleCount - 1);
            int y = Mathf.RoundToInt(
                t * (holeMask.height - 1));
            int left = -1;
            int right = -1;
            int rowStart = y * holeMask.width;
            for (int x = 0; x < holeMask.width; x++)
            {
                Color32 pixel = pixels[rowStart + x];
                int intensity = Mathf.Max(
                    pixel.r,
                    Mathf.Max(pixel.g, pixel.b));
                if (intensity < HoleProfileThreshold)
                    continue;
                if (left < 0)
                    left = x;
                right = x;
            }

            if (left < 0 || right < left)
                return false;

            float leftUv =
                (left + 0.5f) / holeMask.width;
            float rightUv =
                (right + 0.5f) / holeMask.width;
            const float MinimumNormalizedWidth = 0.018f;
            if (rightUv - leftUv < MinimumNormalizedWidth)
            {
                float center = (leftUv + rightUv) * 0.5f;
                leftUv = center - MinimumNormalizedWidth * 0.5f;
                rightUv = center + MinimumNormalizedWidth * 0.5f;
            }
            sampledProfile[sample] = new Vector2(
                Mathf.Clamp01(leftUv),
                Mathf.Clamp01(rightUv));
        }

        profile = sampledProfile;
        return true;
    }

    Vector2 EvaluateHoleBounds(float t)
    {
        if (holeProfile == null || holeProfile.Length == 0)
            return new Vector2(0.46f, 0.54f);
        if (holeProfile.Length == 1)
            return holeProfile[0];

        float position =
            Mathf.Clamp01(t) * (holeProfile.Length - 1);
        int lower = Mathf.FloorToInt(position);
        int upper = Mathf.Min(lower + 1, holeProfile.Length - 1);
        return Vector2.Lerp(
            holeProfile[lower],
            holeProfile[upper],
            position - lower);
    }

    void UpdateSkillTrigger()
    {
        if (attackSource == null || playerController == null)
            return;

        bool supportedAttack =
            attackSource.IsAttacking &&
            attackSource.CurrentAttackIndex == skillAttackIndex;
        float normalizedTime = supportedAttack
            ? attackSource.AttackNormalizedTime
            : 0f;
        float elapsedTime = supportedAttack
            ? attackSource.CurrentAttackSourceTime
            : 0f;
        bool attackRestarted =
            supportedAttack &&
            (!wasSkillAttacking ||
             previousAttackIndex != skillAttackIndex ||
             normalizedTime + 0.001f <
             previousAttackNormalizedTime);

        if (attackRestarted)
        {
            impactTriggered = false;
            previousAttackElapsedTime = 0f;
            scorchSpawnCountAtAttackStart =
                groundScorchVfx != null
                    ? groundScorchVfx.SpawnCount
                    : 0;
        }

        if (supportedAttack &&
            !impactTriggered &&
            elapsedTime + 0.0001f >= ImpactTime &&
            (attackRestarted ||
             previousAttackElapsedTime < ImpactTime))
        {
            impactTriggered = true;
            SpawnGroundSlash();
        }

        if (!supportedAttack)
        {
            impactTriggered = false;
            previousAttackElapsedTime = 0f;
        }
        else
        {
            previousAttackElapsedTime = elapsedTime;
        }

        wasSkillAttacking = supportedAttack;
        previousAttackIndex =
            supportedAttack ? skillAttackIndex : -1;
        previousAttackNormalizedTime = normalizedTime;
    }

    void SpawnGroundSlash()
    {
        int waveCount = augmentStats != null
            ? Mathf.Clamp(augmentStats.EWaveCount, 1, 5)
            : 1;
        lastCastWaveCount = 0;

        if (waveCount >= 5)
        {
            SpawnGroundSlashAtAngle(-OuterWaveAngle);
            SpawnGroundSlashAtAngle(OuterWaveAngle);
        }
        if (waveCount >= 3)
        {
            SpawnGroundSlashAtAngle(-InnerWaveAngle);
            SpawnGroundSlashAtAngle(InnerWaveAngle);
        }
        SpawnGroundSlashAtAngle(0f);
    }

    bool SpawnGroundSlashAtAngle(float angle)
    {
        if (!runtimeReady || instances == null)
            return false;

        Vector3 forward = playerController.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude <= 0.0001f)
            forward = transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude <= 0.0001f)
            return false;
        forward.Normalize();
        forward =
            (Quaternion.AngleAxis(angle, Vector3.up) * forward).normalized;

        Vector3 probe =
            playerController.transform.position +
            forward * fallbackForwardOffset;
        if (groundScorchVfx != null &&
            groundScorchVfx.SpawnCount >
            scorchSpawnCountAtAttackStart)
        {
            probe = groundScorchVfx.LastSpawnPosition;
        }

        if (!TryProjectToGround(probe, out RaycastHit anchor))
            return false;

        Vector3 surfaceForward =
            Vector3.ProjectOnPlane(forward, anchor.normal);
        if (surfaceForward.sqrMagnitude <= 0.0001f)
            return false;
        surfaceForward.Normalize();

        SlashInstance instance = GetAvailableInstance();
        if (instance == null)
            return false;

        DeactivateInstance(instance);
        Quaternion rotation =
            Quaternion.LookRotation(
                surfaceForward,
                anchor.normal);
        instance.Root.SetPositionAndRotation(
            anchor.point,
            rotation);
        instance.Root.localScale = Vector3.one;

        spawnCount++;
        float seed =
            Mathf.Repeat(spawnCount * 0.6180339f, 1f);
        if (!BuildInteriorMesh(
                instance,
                anchor.point,
                surfaceForward,
                anchor.normal,
                seed,
                out float travelEndRatio) ||
            !BuildProjectedSurfaceMesh(
                instance,
                anchor.point,
                surfaceForward,
                anchor.normal,
                travelEndRatio))
        {
            DeactivateInstance(instance);
            return false;
        }

        instance.Origin = anchor.point;
        instance.Forward = surfaceForward;
        instance.SurfaceNormal = anchor.normal;
        instance.Seed = seed;
        instance.TravelEndRatio = travelEndRatio;
        instance.InitialSlashSize = ResolveInitialSlashSize();
        lastSpawnTravelEndRatio = travelEndRatio;
        lastSpawnInitialSlashSize = instance.InitialSlashSize;
        instance.StartedAt = Time.time;
        instance.Active = true;
        instance.RootObject.SetActive(true);
        instance.SlashObject.SetActive(true);
        BeginCrevasseDebris(instance);
        ApplyCrevasseProperties(instance, 0f, 0f);
        ApplySlashProperties(instance, 1f, 0f);
        UpdateSlashTransform(instance, 0f);
        if (Mathf.Abs(angle) <= 0.001f && groundScorchVfx != null)
        {
            groundScorchVfx.ScheduleImpactRadialSmoke(
                instance.Origin,
                instance.SurfaceNormal);
        }
        lastCastWaveCount++;
        return true;
    }

    float ResolveInitialSlashSize()
    {
        Transform sword =
            darkSlashVfx != null
                ? darkSlashVfx.SwordTransform
                : null;
        if (sword != null)
        {
            Vector3 bladeBase =
                sword.TransformPoint(slashBladeBaseLocalPosition);
            Vector3 bladeTip =
                sword.TransformPoint(slashBladeTipLocalPosition);
            float bladeLength = Vector3.Distance(bladeBase, bladeTip);
            if (!float.IsNaN(bladeLength) &&
                !float.IsInfinity(bladeLength) &&
                bladeLength > 0.1f)
            {
                return bladeLength;
            }
        }

        return Mathf.Max(0.1f, fallbackSlashInitialSize);
    }

    bool BuildProjectedSurfaceMesh(
        SlashInstance instance,
        Vector3 origin,
        Vector3 forward,
        Vector3 surfaceNormal,
        float travelEndRatio)
    {
        int rows = Mathf.Max(crevasseRows, 2);
        int columns = Mathf.Max(crevasseColumns, 2);
        int vertexCount = rows * columns;
        Vector3[] vertices = new Vector3[vertexCount];
        Vector3[] normals = new Vector3[vertexCount];
        Vector2[] uvs = new Vector2[vertexCount];
        bool[] valid = new bool[vertexCount];
        List<int> indices = new(
            (rows - 1) * (columns - 1) * 6);
        Vector3 right =
            Vector3.Cross(surfaceNormal, forward).normalized;
        float maximumRowT = Mathf.Clamp01(travelEndRatio);

        int vertexIndex = 0;
        for (int row = 0; row < rows; row++)
        {
            float rowT = row / (float)(rows - 1);
            for (int column = 0;
                 column < columns;
                 column++)
            {
                float columnT =
                    column / (float)(columns - 1);
                float lateral =
                    Mathf.Lerp(
                        -crevasseHalfWidth,
                        crevasseHalfWidth,
                        columnT);
                Vector3 probe =
                    origin +
                    forward * (rowT * travelDistance) +
                    right * lateral;
                if (rowT <= maximumRowT + 0.0001f &&
                    TryProjectToGround(
                        probe,
                        out RaycastHit hit))
                {
                    Vector3 worldPosition =
                        hit.point +
                        hit.normal * surfaceOffset;
                    vertices[vertexIndex] =
                        instance.Root.InverseTransformPoint(
                            worldPosition);
                    normals[vertexIndex] =
                        instance.Root.InverseTransformDirection(
                            hit.normal).normalized;
                    valid[vertexIndex] = true;
                }
                else
                {
                    vertices[vertexIndex] =
                        new Vector3(
                            lateral,
                            surfaceOffset,
                            rowT * travelDistance);
                    normals[vertexIndex] = Vector3.up;
                }
                uvs[vertexIndex] =
                    new Vector2(columnT, rowT);
                vertexIndex++;
            }
        }

        for (int row = 0; row < rows - 1; row++)
        {
            for (int column = 0;
                 column < columns - 1;
                 column++)
            {
                int nearLeft = row * columns + column;
                int nearRight = nearLeft + 1;
                int farLeft = nearLeft + columns;
                int farRight = farLeft + 1;
                AddProjectedQuad(
                    indices,
                    valid,
                    nearLeft,
                    nearRight,
                    farLeft,
                    farRight);
            }
        }

        if (indices.Count < 3)
            return false;

        Mesh mesh = instance.SurfaceMesh;
        mesh.Clear(false);
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.SetTriangles(indices, 0, true);
        mesh.RecalculateBounds();
        return true;
    }

    bool BuildInteriorMesh(
        SlashInstance instance,
        Vector3 origin,
        Vector3 forward,
        Vector3 surfaceNormal,
        float seed,
        out float travelEndRatio)
    {
        travelEndRatio = 0f;
        int rows = Mathf.Max(crevasseRows, 2);
        int vertexCount = rows * InteriorVerticesPerRow;
        Vector3[] vertices = new Vector3[vertexCount];
        Vector2[] wallUvs = new Vector2[vertexCount];
        Vector2[] flowUvs = new Vector2[vertexCount];
        Color[] colors = new Color[vertexCount];
        bool[] validRows = new bool[rows];
        List<int> indices = new(
            (rows - 1) * 5 * 6 + 24);
        Vector3 right =
            Vector3.Cross(surfaceNormal, forward).normalized;
        float[] depthCoordinates =
            { 0f, 0.46f, 1f, 1f, 0.46f, 0f };
        float[] coreWeights =
            { 0f, 0.08f, 1f, 1f, 0.08f, 0f };

        for (int row = 0; row < rows; row++)
        {
            float rowT = row / (float)(rows - 1);
            Vector2 bounds = EvaluateHoleBounds(rowT);
            float leftLateral = Mathf.Lerp(
                -crevasseHalfWidth,
                crevasseHalfWidth,
                bounds.x);
            float rightLateral = Mathf.Lerp(
                -crevasseHalfWidth,
                crevasseHalfWidth,
                bounds.y);
            Vector3 leftProbe =
                origin +
                forward * (rowT * travelDistance) +
                right * leftLateral;
            Vector3 rightProbe =
                origin +
                forward * (rowT * travelDistance) +
                right * rightLateral;

            if (!TryProjectToGround(
                    leftProbe,
                    out RaycastHit leftHit) ||
                !TryProjectToGround(
                    rightProbe,
                    out RaycastHit rightHit))
            {
                continue;
            }

            Vector3 groundUp =
                (leftHit.normal +
                 rightHit.normal +
                 surfaceNormal).normalized;
            if (groundUp.sqrMagnitude <= 0.0001f)
                groundUp = surfaceNormal;
            Vector3 rowRight =
                Vector3.ProjectOnPlane(right, groundUp).normalized;
            if (rowRight.sqrMagnitude <= 0.0001f)
                rowRight = right;

            Vector3 leftTop =
                leftHit.point - leftHit.normal * 0.008f;
            Vector3 rightTop =
                rightHit.point - rightHit.normal * 0.008f;
            Vector3 topCenter = (leftTop + rightTop) * 0.5f;
            float taper = Mathf.Lerp(
                0.72f,
                1f,
                EvaluateEndTaper(rowT));
            float depthNoise = Mathf.Lerp(
                0.84f,
                1.12f,
                Mathf.PerlinNoise(
                    seed * 14.7f + 2.3f,
                    rowT * 5.1f));
            float rowDepth =
                crevasseDepth * taper * depthNoise;
            float openingWidth =
                Vector3.Distance(leftTop, rightTop);
            float rowCoreHalfWidth = Mathf.Min(
                coreHalfWidth,
                Mathf.Max(0.015f, openingWidth * 0.22f));
            Vector3 bottomCenter =
                topCenter - groundUp * rowDepth;
            Vector3 bottomLeft =
                bottomCenter - rowRight * rowCoreHalfWidth;
            Vector3 bottomRight =
                bottomCenter + rowRight * rowCoreHalfWidth;
            Vector3 leftMid =
                Vector3.Lerp(
                    leftTop,
                    bottomLeft,
                    wallMidInset);
            Vector3 rightMid =
                Vector3.Lerp(
                    rightTop,
                    bottomRight,
                    wallMidInset);
            Vector3[] rowPositions =
            {
                leftTop,
                leftMid,
                bottomLeft,
                bottomRight,
                rightMid,
                rightTop
            };

            int rowStart = row * InteriorVerticesPerRow;
            for (int band = 0;
                 band < InteriorVerticesPerRow;
                 band++)
            {
                int vertex = rowStart + band;
                vertices[vertex] =
                    instance.Root.InverseTransformPoint(
                        rowPositions[band]);
                wallUvs[vertex] = new Vector2(
                    rowT * wallLengthTiling +
                    (band >= 3 ? 0.17f : 0f),
                    depthCoordinates[band]);
                flowUvs[vertex] =
                    new Vector2(rowT, depthCoordinates[band]);
                colors[vertex] =
                    new Color(coreWeights[band], 0f, 0f, 1f);
            }
            validRows[row] = true;
        }

        int firstValidRow = -1;
        for (int row = 0; row < rows; row++)
        {
            if (validRows[row])
            {
                firstValidRow = row;
                break;
            }
        }

        if (firstValidRow < 0)
            return false;

        int lastValidRow = firstValidRow;
        while (lastValidRow + 1 < rows &&
               validRows[lastValidRow + 1])
        {
            lastValidRow++;
        }

        if (lastValidRow <= firstValidRow)
            return false;

        travelEndRatio =
            lastValidRow / (float)(rows - 1);

        for (int row = firstValidRow;
             row < lastValidRow;
             row++)
        {
            int nearStart = row * InteriorVerticesPerRow;
            int farStart =
                (row + 1) * InteriorVerticesPerRow;
            for (int band = 0;
                 band < InteriorVerticesPerRow - 1;
                 band++)
            {
                int nearLeft = nearStart + band;
                int nearRight = nearLeft + 1;
                int farLeft = farStart + band;
                int farRight = farLeft + 1;
                indices.Add(nearLeft);
                indices.Add(farLeft);
                indices.Add(nearRight);
                indices.Add(nearRight);
                indices.Add(farLeft);
                indices.Add(farRight);
            }
        }

        AddInteriorEndCap(
            indices,
            validRows,
            firstValidRow,
            false);
        AddInteriorEndCap(
            indices,
            validRows,
            lastValidRow,
            true);

        if (indices.Count < 3)
            return false;

        Mesh mesh = instance.InteriorMesh;
        mesh.Clear(false);
        mesh.vertices = vertices;
        mesh.uv = wallUvs;
        mesh.uv2 = flowUvs;
        mesh.colors = colors;
        mesh.SetTriangles(indices, 0, true);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return true;
    }

    static void AddInteriorEndCap(
        List<int> indices,
        bool[] validRows,
        int row,
        bool reverse)
    {
        if (row < 0 ||
            row >= validRows.Length ||
            !validRows[row])
        {
            return;
        }

        int start = row * InteriorVerticesPerRow;
        for (int band = 1;
             band < InteriorVerticesPerRow - 1;
             band++)
        {
            if (reverse)
            {
                indices.Add(start);
                indices.Add(start + band);
                indices.Add(start + band + 1);
            }
            else
            {
                indices.Add(start);
                indices.Add(start + band + 1);
                indices.Add(start + band);
            }
        }
    }

    static void AddProjectedQuad(
        List<int> indices,
        bool[] valid,
        int nearLeft,
        int nearRight,
        int farLeft,
        int farRight)
    {
        if (!valid[nearLeft] ||
            !valid[nearRight] ||
            !valid[farLeft] ||
            !valid[farRight])
        {
            return;
        }

        indices.Add(nearLeft);
        indices.Add(farLeft);
        indices.Add(nearRight);
        indices.Add(nearRight);
        indices.Add(farLeft);
        indices.Add(farRight);
    }

    static float EvaluateEndTaper(float t)
    {
        float start = Mathf.SmoothStep(
            0f,
            1f,
            Mathf.InverseLerp(0f, 0.1f, t));
        float end = Mathf.SmoothStep(
            0f,
            1f,
            Mathf.InverseLerp(1f, 0.88f, t));
        return start * end;
    }

    bool TryProjectToGround(
        Vector3 probe,
        out RaycastHit hit)
    {
        Vector3 origin = probe + Vector3.up * raycastHeight;
        float distance = raycastHeight + raycastDistance;
        if (!Physics.Raycast(
                origin,
                Vector3.down,
                out hit,
                distance,
                groundLayers,
                QueryTriggerInteraction.Ignore))
        {
            return false;
        }

        float minimumNormalY =
            Mathf.Cos(maximumGroundSlope * Mathf.Deg2Rad);
        return hit.normal.y >= minimumNormalY;
    }

    SlashInstance GetAvailableInstance()
    {
        if (instances == null || instances.Length == 0)
            return null;

        SlashInstance oldest = instances[0];
        foreach (SlashInstance instance in instances)
        {
            if (!instance.Active)
                return instance;
            if (instance.StartedAt < oldest.StartedAt)
                oldest = instance;
        }
        return oldest;
    }

    void UpdateInstances(float now)
    {
        if (instances == null)
            return;

        foreach (SlashInstance instance in instances)
        {
            if (instance == null || !instance.Active)
                continue;

            float elapsed = Mathf.Max(
                0f,
                now - instance.StartedAt);
            float travelEndRatio =
                Mathf.Clamp01(instance.TravelEndRatio);
            float effectiveTravelDuration = Mathf.Max(
                0.01f,
                travelDuration * travelEndRatio);
            float travelProgress = Mathf.Clamp01(
                elapsed / effectiveTravelDuration);
            float reveal =
                travelEndRatio * travelProgress;
            ApplyCrevasseProperties(
                instance,
                elapsed,
                reveal);
            UpdateCrevasseDebris(instance, reveal);

            if (elapsed <= effectiveTravelDuration)
            {
                instance.SlashObject.SetActive(true);
                float fadeProgress = Mathf.Clamp01(
                    (travelProgress - 0.5f) * 2f);
                float slashOpacity =
                    1f - fadeProgress * fadeProgress;
                ApplySlashProperties(
                    instance,
                    slashOpacity,
                    travelProgress);
                UpdateSlashTransform(
                    instance,
                    travelProgress);
            }
            else
            {
                instance.SlashObject.SetActive(false);
            }

            float lifetime =
                effectiveTravelDuration +
                holdDuration +
                fadeDuration;
            if (elapsed >= lifetime)
                DeactivateInstance(instance);
        }
    }

    void ApplyCrevasseProperties(
        SlashInstance instance,
        float elapsed,
        float reveal)
    {
        ApplyCommonProperties(
            instance.DepthMaskProperties,
            elapsed,
            reveal,
            instance.Seed);
        instance.DepthMaskRenderer.SetPropertyBlock(
            instance.DepthMaskProperties);

        ApplyCommonProperties(
            instance.InteriorProperties,
            elapsed,
            reveal,
            instance.Seed);
        instance.InteriorRenderer.SetPropertyBlock(
            instance.InteriorProperties);

        ApplyCommonProperties(
            instance.EdgeProperties,
            elapsed,
            reveal,
            instance.Seed);
        instance.EdgeProperties.SetFloat(
            OpacityProperty,
            edgeOpacity);
        instance.EdgeRenderer.SetPropertyBlock(
            instance.EdgeProperties);
    }

    void ApplyCommonProperties(
        MaterialPropertyBlock properties,
        float elapsed,
        float reveal,
        float seed)
    {
        properties.Clear();
        properties.SetFloat(RevealProperty, reveal);
        properties.SetFloat(ElapsedProperty, elapsed);
        properties.SetFloat(
            TravelDurationProperty,
            travelDuration);
        properties.SetFloat(HotDurationProperty, hotDuration);
        properties.SetFloat(HoldDurationProperty, holdDuration);
        properties.SetFloat(FadeDurationProperty, fadeDuration);
        properties.SetFloat(SeedProperty, seed);
    }

    void ApplySlashProperties(
        SlashInstance instance,
        float opacity,
        float travelProgress)
    {
        MaterialPropertyBlock slash =
            instance.SlashProperties;
        slash.Clear();
        slash.SetFloat(OpacityProperty, opacity);
        slash.SetFloat(SeedProperty, instance.Seed);
        slash.SetFloat(
            TravelProgressProperty,
            Mathf.Clamp01(travelProgress));
        instance.SlashRenderer.SetPropertyBlock(slash);
    }

    void UpdateSlashTransform(
        SlashInstance instance,
        float travelProgress)
    {
        float easedReveal =
            travelProgress *
            travelProgress *
            (3f - 2f * travelProgress);
        float distanceRatio =
            Mathf.Clamp01(instance.TravelEndRatio) *
            easedReveal;
        Vector3 probe =
            instance.Origin +
            instance.Forward *
            (travelDistance * distanceRatio);
        Vector3 position =
            probe +
            instance.SurfaceNormal * slashSurfaceOffset;
        Vector3 normal = instance.SurfaceNormal;
        if (TryProjectToGround(probe, out RaycastHit hit))
        {
            position =
                hit.point +
                hit.normal * slashSurfaceOffset;
            normal = hit.normal;
        }

        Vector3 surfaceForward =
            Vector3.ProjectOnPlane(instance.Forward, normal);
        if (surfaceForward.sqrMagnitude <= 0.0001f)
            surfaceForward = instance.Forward;
        surfaceForward.Normalize();

        Vector3 visualNormal =
            Vector3.Cross(surfaceForward, normal);
        if (visualNormal.sqrMagnitude <= 0.0001f)
            visualNormal = Vector3.right;
        visualNormal.Normalize();
        if (visualCamera == null)
            visualCamera = Camera.main;
        if (visualCamera != null && slashCameraFacing > 0f)
        {
            Vector3 cameraDirection = Vector3.ProjectOnPlane(
                visualCamera.transform.position - position,
                normal);
            if (cameraDirection.sqrMagnitude > 0.0001f)
            {
                cameraDirection.Normalize();
                if (Vector3.Dot(cameraDirection, visualNormal) < 0f)
                    cameraDirection = -cameraDirection;
                visualNormal = Vector3.Slerp(
                    visualNormal,
                    cameraDirection,
                    slashCameraFacing).normalized;
            }
        }

        instance.SlashTransform.SetPositionAndRotation(
            position,
            Quaternion.LookRotation(
                visualNormal,
                normal));
        float scale =
            Mathf.Max(0.1f, instance.InitialSlashSize) *
            Mathf.Lerp(
                1f,
                slashMaximumScale,
                Mathf.Clamp01(travelProgress));
        instance.SlashTransform.localScale =
            Vector3.one * scale;
    }

    void BeginCrevasseDebris(SlashInstance instance)
    {
        instance.NextDebrisDistance =
            Mathf.Max(0.1f, debrisSpacing * 0.45f);
        instance.DebrisStepIndex = 0;
        if (!enableCrevasseDebris ||
            instance.DebrisParticles == null)
        {
            return;
        }

        instance.DebrisParticles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);
        instance.DebrisParticles.Play();
    }

    void UpdateCrevasseDebris(
        SlashInstance instance,
        float reveal)
    {
        if (!enableCrevasseDebris ||
            instance?.DebrisParticles == null)
        {
            return;
        }

        float maximumDistance =
            travelDistance *
            Mathf.Clamp01(instance.TravelEndRatio);
        float revealedDistance =
            travelDistance *
            Mathf.Clamp(reveal, 0f, instance.TravelEndRatio);
        int seed = Mathf.RoundToInt(instance.Seed * 10000f);
        while (instance.NextDebrisDistance <=
               revealedDistance + 0.0001f &&
               instance.NextDebrisDistance <=
               maximumDistance + 0.0001f)
        {
            EmitCrevasseDebrisStep(
                instance,
                instance.NextDebrisDistance,
                instance.DebrisStepIndex,
                seed);
            instance.DebrisStepIndex++;
            instance.NextDebrisDistance += debrisSpacing;
        }
    }

    void EmitCrevasseDebrisStep(
        SlashInstance instance,
        float distance,
        int stepIndex,
        int seed)
    {
        Vector3 right = Vector3.Cross(
            instance.SurfaceNormal,
            instance.Forward);
        if (right.sqrMagnitude <= 0.0001f)
            right = instance.Root.right;
        right.Normalize();

        float distanceRatio = Mathf.Clamp01(
            distance / Mathf.Max(travelDistance, 0.01f));
        float taper = Mathf.Max(0.2f, EvaluateEndTaper(distanceRatio));
        int count = Mathf.Clamp(debrisPerStep, 1, 4);
        for (int particle = 0; particle < count; particle++)
        {
            int hashIndex = stepIndex * 4 + particle;
            float side;
            if (count == 1)
            {
                side =
                    Hash01(hashIndex, seed, 21) < 0.5f
                        ? -1f
                        : 1f;
            }
            else
            {
                side = (particle & 1) == 0 ? -1f : 1f;
            }

            float lateralRatio = Mathf.Lerp(
                debrisLateralMinimum,
                debrisLateralMaximum,
                Hash01(hashIndex, seed, 22));
            float lateral =
                crevasseHalfWidth *
                taper *
                lateralRatio *
                side;
            float longitudinalJitter =
                (Hash01(hashIndex, seed, 23) - 0.5f) *
                debrisSpacing *
                0.55f;
            Vector3 probe =
                instance.Origin +
                instance.Forward *
                Mathf.Clamp(
                    distance + longitudinalJitter,
                    0f,
                    travelDistance *
                    Mathf.Clamp01(instance.TravelEndRatio)) +
                right * lateral;

            Vector3 normal = instance.SurfaceNormal;
            Vector3 position =
                probe + normal * (surfaceOffset + 0.025f);
            if (TryProjectToGround(probe, out RaycastHit hit))
            {
                normal = hit.normal;
                position =
                    hit.point + normal * (surfaceOffset + 0.025f);
            }

            Vector3 lateralVelocity =
                Vector3.ProjectOnPlane(right * side, normal);
            if (lateralVelocity.sqrMagnitude <= 0.0001f)
                lateralVelocity = right * side;
            lateralVelocity.Normalize();
            float upwardSpeed = Mathf.Lerp(
                debrisMinimumUpwardSpeed,
                debrisMaximumUpwardSpeed,
                Hash01(hashIndex, seed, 24));
            float outwardSpeed =
                debrisOutwardSpeed *
                Mathf.Lerp(
                    0.65f,
                    1.25f,
                    Hash01(hashIndex, seed, 25));
            Vector3 forwardScatter =
                Vector3.ProjectOnPlane(instance.Forward, normal) *
                Mathf.Lerp(
                    -0.35f,
                    0.55f,
                    Hash01(hashIndex, seed, 26));

            ParticleSystem.EmitParams emitParams = new()
            {
                position = position,
                velocity =
                    normal * upwardSpeed +
                    lateralVelocity * outwardSpeed +
                    forwardScatter,
                startLifetime = Mathf.Lerp(
                    0.6f,
                    1.08f,
                    Hash01(hashIndex, seed, 27)),
                startSize = Mathf.Lerp(
                    debrisMinimumSize,
                    debrisMaximumSize,
                    Hash01(hashIndex, seed, 28)),
                rotation =
                    Hash01(hashIndex, seed, 29) *
                    Mathf.PI * 2f,
                startColor = Color.white,
                applyShapeToPosition = false
            };
            instance.DebrisParticles.Emit(emitParams, 1);
        }
    }

    static float Hash01(
        int index,
        int seed,
        int channel)
    {
        float value = Mathf.Sin(
            (index + 1) * 12.9898f +
            (seed + 1) * 78.233f +
            channel * 37.719f) *
            43758.5453f;
        return Mathf.Repeat(value, 1f);
    }

    void DeactivateInstance(SlashInstance instance)
    {
        if (instance == null)
            return;

        instance.Active = false;
        instance.TravelEndRatio = 1f;
        instance.InitialSlashSize = 1f;
        instance.NextDebrisDistance = 0f;
        instance.DebrisStepIndex = 0;
        if (instance.DebrisParticles != null)
        {
            instance.DebrisParticles.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        if (instance.SlashObject != null)
            instance.SlashObject.SetActive(false);
        if (instance.RootObject != null)
            instance.RootObject.SetActive(false);
    }

    void ResetAttackTracking()
    {
        wasSkillAttacking = false;
        previousAttackNormalizedTime = 0f;
        previousAttackElapsedTime = 0f;
        previousAttackIndex = -1;
        impactTriggered = false;
        scorchSpawnCountAtAttackStart = 0;
    }

    void DestroyRuntimeObjects()
    {
        runtimeReady = false;
        holeProfile = null;

        if (instances != null)
        {
            foreach (SlashInstance instance in instances)
            {
                if (instance == null)
                    continue;
                DestroyRuntimeObject(instance.SurfaceMesh);
                instance.SurfaceMesh = null;
                DestroyRuntimeObject(instance.InteriorMesh);
                instance.InteriorMesh = null;
            }
        }
        instances = null;

        if (runtimeRoot != null)
        {
            DestroyRuntimeObject(runtimeRoot.gameObject);
            runtimeRoot = null;
        }
        DestroyRuntimeObject(sharedSlashMesh);
        sharedSlashMesh = null;
        DestroyRuntimeObject(depthMaskMaterial);
        depthMaskMaterial = null;
        DestroyRuntimeObject(interiorMaterial);
        interiorMaterial = null;
        DestroyRuntimeObject(edgeMaterial);
        edgeMaterial = null;
        DestroyRuntimeObject(slashMaterial);
        slashMaterial = null;
        DestroyRuntimeObject(debrisMaterial);
        debrisMaterial = null;
        DestroyRuntimeObject(sharedDebrisMesh);
        sharedDebrisMesh = null;
    }

    static void DestroyRuntimeObject(UnityEngine.Object target)
    {
        if (target == null)
            return;

        if (Application.isPlaying)
            Destroy(target);
        else
            DestroyImmediate(target);
    }
}
