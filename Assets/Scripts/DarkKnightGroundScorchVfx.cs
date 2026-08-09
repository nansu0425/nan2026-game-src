using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

[DisallowMultipleComponent]
[DefaultExecutionOrder(520)]
public sealed class DarkKnightGroundScorchVfx : MonoBehaviour
{
    const int GroundLayer = 6;
    const string ShaderResourcePath =
        "VFX/GroundImpact/Dark/DarkGroundScorch";
    const string RadialShaderResourcePath =
        "VFX/GroundImpact/Dark/DarkRadialLightning";
    const string ImpactFrameShaderResourcePath =
        "VFX/GroundImpact/Dark/DarkImpactFrame";
    const string TextureResourceRoot =
        "VFX/GroundImpact/Dark/Textures/";
    const string MaskTextureName = "T_GroundImpact_BlockMask";
    const string NormalTextureName = "T_GroundImpact_BlockNormal";
    const string NoiseTextureName = "T_GroundImpact_Noise";
    const string RockDebrisAlbedoResourcePath =
        "VFX/GroundImpact/Dark/Textures/T_RockDebris_Gray_Albedo";
    const string RockDebrisNormalResourcePath =
        "VFX/GroundImpact/Dark/Textures/T_RockDebris_Gray_Normal";
    const float DependencyRetryInterval = 1f;
    const int MaximumRaycastHits = 12;

    static readonly int ProgressProperty =
        Shader.PropertyToID("_Progress");
    static readonly int HotFadeProperty =
        Shader.PropertyToID("_HotFade");
    static readonly int OpacityProperty =
        Shader.PropertyToID("_Opacity");
    static readonly int NoiseOffsetProperty =
        Shader.PropertyToID("_NoiseOffset");
    static readonly int RevealProperty =
        Shader.PropertyToID("_Reveal");
    static readonly int AtlasFrameProperty =
        Shader.PropertyToID("_AtlasFrame");
    static readonly int SeedProperty =
        Shader.PropertyToID("_Seed");
    static readonly int ImpactCenterProperty =
        Shader.PropertyToID("_ImpactCenter");
    static readonly int ImpactAspectProperty =
        Shader.PropertyToID("_ImpactAspect");
    static readonly int ImpactFieldScaleProperty =
        Shader.PropertyToID("_ImpactFieldScale");

    [Header("AS_HK_JumpAttack2 impact")]
    [SerializeField, Min(0)] int skillAttackIndex = 2;
    [SerializeField, Min(1f)] float skillFrameRate = 30f;
    [SerializeField, Min(0)] int impactFrame = 26;

    [Header("Legacy forward footprint (combat range reference)")]
    [SerializeField, Min(0.1f)] float forwardLength = 15f;
    [SerializeField, Min(0.05f)] float nearWidth = 0.35f;
    [SerializeField, Min(0.1f)] float farWidth = 8f;
    [SerializeField, Min(0f)] float startOffset = 0.15f;
    [SerializeField, Range(0.2f, 3f)] float widthExponent = 0.85f;
    [Header("Circular ground fracture")]
    [SerializeField] bool enableGroundScorchRendering = true;
    [SerializeField, Min(0.5f)] float circularCrackRadius = 2f;
    [SerializeField, Range(9, 33)] int gridColumns = 25;
    [SerializeField, Range(9, 33)] int gridRows = 25;

    [Header("Circular fracture radial smoke")]
    [SerializeField] bool enableImpactRadialSmoke = true;
    [SerializeField, Min(0.1f)] float impactRadialSmokeRadius = 4.5f;
    [SerializeField, Min(0.1f)]
    float impactRadialSmokeCoreDiameter = 3.2f;
    [SerializeField, Min(0.05f)]
    float impactRadialSmokeLifetime = 2.2f;
    [SerializeField, Min(0f)] float impactRadialSmokeDelay = 0.3f;
    [SerializeField, Min(0f)]
    float impactRadialSmokeSurfaceOffset = 0.025f;

    [Header("Shallow crater mesh")]
    [SerializeField, Range(0f, 0.2f)] float craterRimHeight = 0.16f;
    [SerializeField, Range(0.35f, 0.9f)]
    float craterRimRadiusRatio = 0.7f;
    [SerializeField, Range(0.05f, 0.3f)]
    float craterRimHalfWidthRatio = 0.12f;
    [SerializeField, Range(0f, 0.02f)]
    float craterCenterInset = 0.01f;
    [SerializeField, Range(0f, 1f)] float craterInteriorAo = 0.45f;

    [Header("Impact rock debris")]
    [SerializeField] bool enableImpactDebris = true;
    [SerializeField, Range(4, 32)] int debrisCount = 24;
    [SerializeField, Range(2, 8)] int debrisPerRing = 4;
    [SerializeField, Min(0.01f)] float debrisMinimumSize = 0.1f;
    [SerializeField, Min(0.01f)] float debrisMaximumSize = 0.32f;
    [SerializeField, Min(0f)] float debrisMinimumSpeed = 3f;
    [SerializeField, Min(0f)] float debrisMaximumSpeed = 5.4f;
    [SerializeField, Min(0f)] float debrisOutwardSpeed = 1.35f;
    [SerializeField, Min(0f)] float debrisGravity = 1.15f;
    [SerializeField] Color debrisColor =
        new(0.82f, 0.84f, 0.86f, 1f);

    [Header("Ground projection")]
    [SerializeField] LayerMask groundLayers = 1 << GroundLayer;
    [SerializeField, Min(0.5f)] float raycastHeight = 5f;
    [SerializeField, Min(1f)] float raycastDistance = 12f;
    [SerializeField, Range(0f, 80f)] float maximumGroundSlope = 55f;
    [SerializeField, Min(0.05f)]
    float maximumTriangleHeightDelta = 0.7f;
    // The boss-room sigil is a render-only plate at y + 0.02m, so the
    // crater's 0.01m center inset must still remain above that plate.
    [SerializeField, Range(0.001f, 0.05f)]
    float surfaceOffset = 0.035f;

    [Header("Impact contact")]
    [SerializeField] string swordObjectName = "DarkKnightSword";
    [SerializeField] Vector3 bladeTipLocalPosition =
        new(0f, 0f, 1.14f);
    [SerializeField] bool centerImpactOnForwardAxis = true;
    [SerializeField, Min(0f)] float fallbackForwardOffset = 0.6f;

    [Header("Scorch lifetime")]
    [SerializeField, Min(0.05f)] float growthDuration = 0.4f;
    [SerializeField, Min(0f)] float hotHoldDuration = 0.2f;
    [SerializeField, Min(0f)] float scorchHoldDuration = 2.4f;
    [SerializeField, Min(0.05f)] float fadeDuration = 1f;
    [SerializeField, Range(1, 8)] int maximumActiveScorches = 4;

    [Header("Scorch material")]
    [SerializeField, ColorUsage(true, true)]
    Color hotColor = new(6f, 0.18f, 0.025f, 1f);
    [SerializeField] Color scorchColor =
        new(0.004f, 0.001f, 0.0005f, 1f);
    [SerializeField, Min(0f)] float emissionIntensity = 2.5f;
    [SerializeField, Range(0f, 1f)] float scorchOpacity = 0.65f;
    [SerializeField, Range(0f, 1f)] float crackOpacity = 0.9f;
    [Header("Scorch depth illusion")]
    [SerializeField, Range(0f, 2f)] float cavityDepth = 0.9f;
    [SerializeField, Range(0f, 1f)] float cavityDarkness = 0.72f;
    [SerializeField, Range(0f, 3f)] float rimLightStrength = 0.85f;
    [SerializeField, Range(0.5f, 6f)] float depthSampleRadius = 2.25f;
    [SerializeField, Range(0f, 3f)] float normalStrength = 1.25f;
    [SerializeField] Vector2 depthLightDirection =
        new(-0.65f, 0.76f);
    [SerializeField, Range(0.001f, 0.2f)]
    float revealSoftness = 0.045f;
    [SerializeField, Range(0f, 0.4f)] float revealJitter = 0.1f;
    [SerializeField, Range(0.01f, 0.4f)]
    float hotFrontWidth = 0.12f;
    [SerializeField, Min(0.1f)] float noiseTiling = 2.2f;

    [Header("Vefects radial lightning")]
    [SerializeField] bool enableShockwaveDomeRendering;
    [SerializeField] bool enableRadialGroundBoltRendering = true;
    [SerializeField] Mesh vefectsShockwaveMesh;
    [SerializeField] Texture2D vefectsZapTexture;
    [SerializeField] Texture2D vefectsImpactNoiseTexture;
    [SerializeField] Texture2D vefectsImpactCoreTexture;
    [SerializeField, Min(0.01f)] float shockwaveRadius = 0.2f;
    [SerializeField, Min(0.1f)] float shockwaveMaximumRadius = 4.5f;
    [SerializeField, Min(0.01f)] float shockwaveStartHeight = 0.9f;
    [SerializeField, Min(0.01f)] float shockwaveEndHeight = 0.18f;
    [SerializeField, Min(0.05f)] float shockwaveGrowthDuration = 0.32f;
    [SerializeField, Min(0f)] float shockwaveHoldDuration = 0.06f;
    [SerializeField, Min(0.05f)] float shockwaveFadeDuration = 0.28f;
    [SerializeField, Range(7, 24)] int radialBoltCount = 14;
    [SerializeField, Range(0.1f, 1f)]
    float radialBoltMinimumLengthRatio = 0.68f;
    [SerializeField, Range(0.05f, 1.5f)]
    float radialBoltMinimumWidth = 0.45f;
    [SerializeField, Range(0.05f, 1.5f)]
    float radialBoltMaximumWidth = 0.85f;
    [SerializeField, ColorUsage(true, true)]
    Color shockwaveColor = new(6f, 0.16f, 0.018f, 1f);
    [SerializeField, ColorUsage(true, true)]
    Color radialBoltColor = new(8f, 0.26f, 0.025f, 1f);
    [SerializeField, Min(0f)] float shockwaveEmissionIntensity = 1.35f;
    [SerializeField, Min(0f)] float radialBoltEmissionIntensity = 1.7f;
    [SerializeField, Range(1f, 24f)] float shockwaveAngularTiling = 12f;

    [Header("Vefects impact frame")]
    [SerializeField] bool enableImpactFrame = true;
    [SerializeField, Min(0.05f)] float impactFrameDuration = 0.3f;
    [SerializeField, Range(0f, 1f)] float impactFramePeakOpacity = 1f;
    // The shader always draws a full-screen quad. This value only restores
    // the source particle's polar UV/core scale for the follow camera; it
    // does not control screen coverage.
    [SerializeField, Min(1f)]
    float impactFrameBillboardWorldSize = 100f;

    [Header("Vefects shockwave distortion")]
    [SerializeField] bool enableImpactDistortion = true;
    [SerializeField] Texture2D vefectsDistortionBaseTexture;
    [SerializeField] Texture2D vefectsDistortionIntensityMask;
    [SerializeField] Texture2D vefectsDistortionNormalTexture;
    [SerializeField] Texture2D vefectsDistortionNoiseTexture;
    [SerializeField] Texture2D vefectsDistortionOpacityMask;
    [SerializeField, Min(0f)] float impactDistortionDelay = 0.2f;
    [SerializeField, Min(0.05f)]
    float impactDistortionDuration = 1.5f;
    [SerializeField, Min(0.1f)]
    float impactDistortionMaximumRadius = 5.5f;
    [SerializeField, Range(0.01f, 0.4f)]
    float impactDistortionRingWidth = 0.26f;
    [SerializeField, Range(0f, 0.15f)]
    float impactDistortionStrength = 0.095f;
    [SerializeField] Color refractionHighlightColor =
        new(0.8f, 0.82f, 0.85f, 1f);
    [SerializeField, Range(0f, 0.08f)]
    float refractionHighlightStrength = 0.03f;

    [Header("E linear crevasse distortion")]
    [SerializeField] bool enableLinearCrevasseDistortion = true;
    [SerializeField, Min(0.1f)]
    float linearCrevassePulseSpacing = 1f;
    [SerializeField, Min(0.1f)]
    float linearCrevasseSpreadDistance = 4f;
    [SerializeField, Min(0.05f)]
    float linearCrevassePulseHalfLength = 0.45f;
    [SerializeField, Min(0.05f)]
    float linearCrevasseShellWidth = 0.24f;
    [SerializeField, Min(0.05f)]
    float linearCrevasseTravelDuration = 0.84f;
    [SerializeField, Min(0.05f)]
    float linearCrevassePulseDuration = 0.35f;
    [SerializeField, Range(0f, 0.15f)]
    float linearCrevasseDistortionStrength = 0.08f;

    [Header("Q roar shockwave distortion")]
    [SerializeField] bool enableRoarImpactDistortion = true;
    [SerializeField, Min(0f)] float roarImpactDistortionDelay;
    [SerializeField, Min(0.05f)]
    float roarImpactDistortionDuration = 0.82f;
    [SerializeField, Min(0.1f)]
    float roarImpactDistortionMaximumRadius = 5f;
    [SerializeField, Range(0.01f, 0.4f)]
    float roarImpactDistortionRingWidth = 0.28f;
    [SerializeField, Range(0f, 0.15f)]
    float roarImpactDistortionStrength = 0.1f;

    [Header("Impact screen flash")]
    [SerializeField] bool enableScreenFlash;
    [SerializeField] Color screenFlashColor =
        new(1f, 0.92f, 0.82f, 1f);
    [SerializeField, Range(0f, 0.6f)]
    float screenFlashPeakOpacity = 0.3f;
    [SerializeField, Range(0f, 0.1f)]
    float screenFlashAttackDuration;
    [SerializeField, Min(0f)] float screenFlashHoldDuration = 0.035f;
    [SerializeField, Min(0.01f)] float screenFlashFadeDuration = 0.16f;

    [Header("Impact bloom pulse")]
    [SerializeField] bool enableBloomPulse = true;
    [SerializeField, Range(0f, 8f)] float bloomPulseIntensity = 5f;
    [SerializeField, Min(0f)] float bloomThreshold = 1f;
    [SerializeField, Range(0f, 1f)] float bloomScatter = 0.6f;
    [SerializeField, Range(0f, 2f)] float bloomPostExposure;
    [SerializeField, Min(0f)] float bloomPulseHoldDuration = 0.21f;
    [SerializeField, Min(0.01f)] float bloomPulseFadeDuration = 0.09f;
    [SerializeField, Range(0f, 1f)]
    float impactChromaticAberration = 0.169f;
    [SerializeField, Range(0f, 1f)] float impactVignette = 0.15f;
    [SerializeField] float impactVolumePriority = 1000f;

    MannyMarkerSyncedLocomotion attackSource;
    WebGLTestPlayerController playerController;
    PlayerAugmentStats augmentStats;
    DarkKnightEGroundSlashVfx groundSlashVfx;
    Transform sword;
    Transform runtimeRoot;
    Material runtimeMaterial;
    Material runtimeShockwaveMaterial;
    Material runtimeRadialBoltMaterial;
    Material runtimeImpactFrameMaterial;
    Material runtimeDebrisMaterial;
    Mesh runtimeDebrisMesh;
    ScorchInstance[] scorchInstances;
    readonly RaycastHit[] raycastHits =
        new RaycastHit[MaximumRaycastHits];
    float nextDependencyResolveTime;
    float previousAttackElapsedTime;
    float previousAttackNormalizedTime;
    int previousAttackIndex = -1;
    int spawnCount;
    int shockwaveSpawnCount;
    int radialSmokeSpawnCount;
    float pendingRadialSmokePlayTime;
    Vector3 pendingRadialSmokePosition;
    Vector3 pendingRadialSmokeNormal = Vector3.up;
    bool radialSmokePending;
    int lastSpawnVertexCount;
    int lastSpawnTriangleCount;
    bool wasSkillAttacking;
    bool impactTriggered;
    bool runtimeReady;
    bool missingResourcesLogged;
    Vector3 lastSpawnPosition;
    Vector3 lastSpawnForward;
    Transform lastSpawnTransform;
    Mesh lastSpawnMesh;
    Transform lastShockwaveTransform;
    Mesh lastShockwaveMesh;
    float currentShockwaveRadius;
    float currentShockwaveOpacity;
    Vector3 lastImpactAnchorPosition;
    Vector3 lastImpactAnchorNormal;
    Canvas impactFlashCanvas;
    Image impactFlashImage;
    Volume impactBloomVolume;
    VolumeProfile impactVolumeProfile;
    Bloom impactBloom;
    ColorAdjustments impactColorAdjustments;
    ChromaticAberration impactChromaticAberrationOverride;
    Vignette impactVignetteOverride;
    float impactScreenPulseStartTime;
    float currentScreenFlashOpacity;
    float currentBloomPulseWeight;
    int impactScreenPulseCount;
    bool impactScreenPulseActive;
    GameObject impactFrameObject;
    Mesh impactFrameMesh;
    MeshRenderer impactFrameRenderer;
    Camera lastImpactFrameCamera;
    float impactFramePulseStartTime;
    float currentImpactFrameProgress;
    float currentImpactFrameOpacity;
    Vector3 impactFrameWorldPosition;
    Vector2 currentImpactFrameViewportCenter =
        new(0.5f, 0.5f);
    float currentImpactFrameAspect = 1f;
    float currentImpactFrameFieldScale = 0.05f;
    bool impactFrameCenterVisible;
    bool lastImpactFrameUsedSwordContact;
    int impactFramePulseCount;
    bool impactFrameActive;
    float impactDistortionPulseStartTime;
    float currentImpactDistortionProgress;
    float currentImpactDistortionOpacity;
    float currentImpactDistortionMaximumScreenRadius;
    float impactDistortionSeed;
    int impactDistortionPulseCount;
    int roarImpactDistortionPulseCount;
    float activeImpactDistortionDelay;
    float activeImpactDistortionDuration;
    float activeImpactDistortionMaximumRadius;
    float activeImpactDistortionRingWidth;
    float activeImpactDistortionStrength;
    Vector3 activeImpactDistortionGroundNormal = Vector3.up;
    bool activeLinearCrevasseDistortion;
    Vector3 activeLinearCrevasseForward = Vector3.forward;
    float activeLinearCrevasseLength = 15f;
    float activeLinearCrevasseTravelDuration = 0.42f;
    bool impactDistortionPending;
    bool impactDistortionActive;
    bool activeImpactDistortionIsRoar;

    sealed class ScorchInstance
    {
        public GameObject GameObject;
        public Transform Transform;
        public Mesh Mesh;
        public MeshRenderer Renderer;
        public MaterialPropertyBlock Properties;
        public Vector3[] Vertices;
        public Vector3[] Normals;
        public Vector2[] Uvs;
        public float[] WorldHeights;
        public bool[] ValidVertices;
        public int[] Indices;
        public float SpawnTime;
        public Vector2 NoiseOffset;
        public bool Active;
        public GameObject ShockwaveObject;
        public Transform ShockwaveTransform;
        public MeshRenderer ShockwaveRenderer;
        public MaterialPropertyBlock ShockwaveProperties;
        public GameObject RadialBoltObject;
        public Mesh RadialBoltMesh;
        public MeshRenderer RadialBoltRenderer;
        public MaterialPropertyBlock RadialBoltProperties;
        public Vector3[] RadialBoltVertices;
        public Vector3[] RadialBoltNormals;
        public Vector2[] RadialBoltUvs;
        public Vector2[] RadialBoltRevealUvs;
        public int[] RadialBoltIndices;
        public float RadialSeed;
        public bool ShockwaveActive;
        public ParticleSystem DebrisParticles;
        public int DebrisEmittedCount;
    }

    public bool IsRuntimeReady => runtimeReady;
    public float ImpactTime =>
        Mathf.Max(impactFrame, 0) /
        Mathf.Max(skillFrameRate, 1f);
    public int SkillAttackIndex => skillAttackIndex;
    public int ImpactFrame => impactFrame;
    public float ForwardLength => forwardLength;
    public float FarWidth => farWidth;
    public int GroundLayerMask => groundLayers.value;
    public bool CentersImpactOnForwardAxis =>
        centerImpactOnForwardAxis;
    public int SpawnCount => spawnCount;
    public int ActiveScorchCount
    {
        get
        {
            if (scorchInstances == null)
                return 0;

            int activeCount = 0;
            foreach (ScorchInstance instance in scorchInstances)
            {
                if (instance != null && instance.Active)
                    activeCount++;
            }

            return activeCount;
        }
    }
    public Vector3 LastSpawnPosition => lastSpawnPosition;
    public Vector3 LastSpawnForward => lastSpawnForward;
    public Transform LastSpawnTransform => lastSpawnTransform;
    public Mesh LastSpawnMesh => lastSpawnMesh;
    public int LastSpawnVertexCount => lastSpawnVertexCount;
    public int LastSpawnTriangleCount => lastSpawnTriangleCount;
    public bool HasVefectsRadialAssets =>
        vefectsShockwaveMesh != null &&
        vefectsZapTexture != null;
    public bool HasVefectsImpactFrameAssets =>
        vefectsImpactNoiseTexture != null &&
        vefectsImpactCoreTexture != null;
    public bool HasVefectsImpactDistortionAssets =>
        vefectsDistortionBaseTexture != null &&
        vefectsDistortionIntensityMask != null &&
        vefectsDistortionNormalTexture != null &&
        vefectsDistortionNoiseTexture != null &&
        vefectsDistortionOpacityMask != null;
    public Mesh VefectsShockwaveMesh => vefectsShockwaveMesh;
    public Texture2D VefectsZapTexture => vefectsZapTexture;
    public Texture2D ImpactFrameNoiseTexture =>
        vefectsImpactNoiseTexture;
    public Texture2D ImpactFrameCoreTexture =>
        vefectsImpactCoreTexture;
    public int ShockwaveSpawnCount => shockwaveSpawnCount;
    public int RadialSmokeSpawnCount => radialSmokeSpawnCount;
    public int ActiveShockwaveCount
    {
        get
        {
            if (scorchInstances == null)
                return 0;

            int activeCount = 0;
            foreach (ScorchInstance instance in scorchInstances)
            {
                if (instance != null && instance.ShockwaveActive)
                    activeCount++;
            }

            return activeCount;
        }
    }
    public Transform LastShockwaveTransform => lastShockwaveTransform;
    public Mesh LastShockwaveMesh => lastShockwaveMesh;
    public float ShockwaveRadius => shockwaveRadius;
    public float ShockwaveMaximumRadius => shockwaveMaximumRadius;
    public float CurrentShockwaveRadius => currentShockwaveRadius;
    public float CurrentShockwaveOpacity => currentShockwaveOpacity;
    public float ShockwaveGrowthDuration => shockwaveGrowthDuration;
    public float ShockwaveHoldDuration => shockwaveHoldDuration;
    public float ShockwaveFadeDuration => shockwaveFadeDuration;
    public Vector3 LastImpactAnchorPosition =>
        lastImpactAnchorPosition;
    public Vector3 LastImpactAnchorNormal => lastImpactAnchorNormal;
    public int ImpactScreenPulseCount => impactScreenPulseCount;
    public bool IsImpactScreenPulseActive =>
        impactScreenPulseActive;
    public float CurrentScreenFlashOpacity =>
        currentScreenFlashOpacity;
    public float CurrentBloomPulseWeight =>
        currentBloomPulseWeight;
    public float ScreenFlashPeakOpacity =>
        screenFlashPeakOpacity;
    public float BloomPulseIntensity => bloomPulseIntensity;
    public float ScreenFlashAttackDuration =>
        screenFlashAttackDuration;
    public float ScreenFlashHoldDuration =>
        screenFlashHoldDuration;
    public float ScreenFlashFadeDuration =>
        screenFlashFadeDuration;
    public float BloomPulseHoldDuration =>
        bloomPulseHoldDuration;
    public float BloomPulseFadeDuration =>
        bloomPulseFadeDuration;
    public Canvas ImpactFlashCanvas => impactFlashCanvas;
    public Image ImpactFlashImage => impactFlashImage;
    public Volume ImpactBloomVolume => impactBloomVolume;
    public VolumeProfile ImpactVolumeProfile =>
        impactVolumeProfile;
    public int ImpactFramePulseCount => impactFramePulseCount;
    public bool IsImpactFrameActive => impactFrameActive;
    public float CurrentImpactFrameProgress =>
        currentImpactFrameProgress;
    public float CurrentImpactFrameOpacity =>
        currentImpactFrameOpacity;
    public Vector2 CurrentImpactFrameViewportCenter =>
        currentImpactFrameViewportCenter;
    public Vector3 ImpactFrameWorldPosition =>
        impactFrameWorldPosition;
    public float CurrentImpactFrameAspect =>
        currentImpactFrameAspect;
    public bool IsImpactFrameCenterVisible =>
        impactFrameCenterVisible;
    public bool LastImpactFrameUsedSwordContact =>
        lastImpactFrameUsedSwordContact;
    public float ImpactFrameDuration => impactFrameDuration;
    public float ImpactFrameFieldScale =>
        currentImpactFrameFieldScale;
    public float ImpactFrameBillboardWorldSize =>
        impactFrameBillboardWorldSize;
    public MeshRenderer ImpactFrameRenderer =>
        impactFrameRenderer;
    public Material ImpactFrameMaterial =>
        runtimeImpactFrameMaterial;
    public Camera LastImpactFrameCamera =>
        lastImpactFrameCamera;
    public int ImpactDistortionPulseCount =>
        impactDistortionPulseCount;
    public bool IsImpactDistortionPending =>
        impactDistortionPending;
    public bool IsImpactDistortionActive =>
        impactDistortionActive;
    public float CurrentImpactDistortionProgress =>
        currentImpactDistortionProgress;
    public float CurrentImpactDistortionOpacity =>
        currentImpactDistortionOpacity;
    public float CurrentImpactDistortionMaximumScreenRadius =>
        currentImpactDistortionMaximumScreenRadius;
    public float ImpactDistortionDelay =>
        impactDistortionDelay;
    public float ImpactDistortionDuration =>
        impactDistortionDuration;
    public float ImpactDistortionMaximumRadius =>
        impactDistortionMaximumRadius;
    public float ImpactDistortionRingWidth =>
        impactDistortionRingWidth;
    public float ImpactDistortionStrength =>
        impactDistortionStrength;
    public int RoarImpactDistortionPulseCount =>
        roarImpactDistortionPulseCount;
    public bool IsRoarImpactDistortionActive =>
        activeImpactDistortionIsRoar &&
        (impactDistortionPending || impactDistortionActive);
    public float RoarImpactDistortionDuration =>
        roarImpactDistortionDuration;
    public float RoarImpactDistortionMaximumRadius =>
        roarImpactDistortionMaximumRadius *
        (augmentStats != null ? augmentStats.QStunRadiusMultiplier : 1f);
    public float RoarImpactDistortionStrength =>
        roarImpactDistortionStrength;
    /// <summary>
    /// Q 왜곡 셰이더가 현재 화면에 그리는 링과 같은 월드 반지름을 돌려준다.
    /// 카메라 밖에 있어 렌더 패스가 생략돼도 파면의 시간은 계속 진행한다.
    /// </summary>
    public bool TryGetActiveRoarImpactWave(
        out Vector3 worldOrigin,
        out float worldRadius,
        out float progress)
    {
        worldOrigin = impactFrameWorldPosition;
        worldRadius = 0f;
        progress = 0f;
        if (!activeImpactDistortionIsRoar)
            return false;

        float age = Time.unscaledTime - impactDistortionPulseStartTime;
        float delay = Mathf.Max(0f, activeImpactDistortionDelay);
        float duration = Mathf.Max(
            activeImpactDistortionDuration,
            0.001f);
        if (age < 0f || age > delay + duration)
            return false;

        progress = Mathf.Clamp01((age - delay) / duration);
        float easedProgress =
            Mathf.SmoothStep(0f, 1f, progress);

        // DarkImpactShockwaveDistortion.shader 의 ringRadius 식과 동일하다.
        worldRadius =
            activeImpactDistortionMaximumRadius *
            Mathf.Lerp(0.035f, 1.035f, easedProgress);
        return true;
    }
    public bool IsImpactDistortionRendererFeatureAvailable =>
        DarkKnightImpactDistortionRendererFeature.IsAvailable;
    public int ImpactDistortionRenderedFrameCount =>
        DarkKnightImpactDistortionRuntime.RenderedFrameCount;

    void Awake()
    {
        if (GetComponent<DarkKnightQSkillGroundVfx>() == null)
            gameObject.AddComponent<DarkKnightQSkillGroundVfx>();
        if (GetComponent<DarkKnightRoarVfx>() == null)
            gameObject.AddComponent<DarkKnightRoarVfx>();
        if (GetComponent<DarkKnightRoarCombat>() == null)
            gameObject.AddComponent<DarkKnightRoarCombat>();
        ResolveDependencies();
    }

    void OnEnable()
    {
        if (!Application.isPlaying)
            return;

        ResolveDependencies();
        EnsureRuntimeObjects();
    }

    void LateUpdate()
    {
        if (!Application.isPlaying)
            return;

        float currentUnscaledTime = Time.unscaledTime;
        UpdateImpactScreenPulse(currentUnscaledTime);
        UpdateImpactFrame(currentUnscaledTime);
        UpdateImpactDistortion(currentUnscaledTime);
        UpdatePendingImpactRadialSmoke(Time.time);

        if (!runtimeReady)
        {
            if (Time.unscaledTime < nextDependencyResolveTime)
                return;

            nextDependencyResolveTime =
                Time.unscaledTime + DependencyRetryInterval;
            ResolveDependencies();
            EnsureRuntimeObjects();
        }

        if (!runtimeReady || attackSource == null)
            return;

        UpdateScorchInstances(Time.time);
        UpdateSkillImpactTrigger();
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
        forwardLength = Mathf.Max(0.1f, forwardLength);
        nearWidth = Mathf.Max(0.05f, nearWidth);
        farWidth = Mathf.Max(nearWidth, farWidth);
        startOffset = Mathf.Clamp(startOffset, 0f, forwardLength);
        widthExponent = Mathf.Clamp(widthExponent, 0.2f, 3f);
        circularCrackRadius = Mathf.Max(0.5f, circularCrackRadius);
        gridColumns = Mathf.Clamp(gridColumns, 9, 33);
        gridRows = Mathf.Clamp(gridRows, 9, 33);
        impactRadialSmokeRadius =
            Mathf.Max(0.1f, impactRadialSmokeRadius);
        impactRadialSmokeCoreDiameter =
            Mathf.Max(0.1f, impactRadialSmokeCoreDiameter);
        impactRadialSmokeLifetime =
            Mathf.Max(0.05f, impactRadialSmokeLifetime);
        impactRadialSmokeDelay =
            Mathf.Max(0f, impactRadialSmokeDelay);
        impactRadialSmokeSurfaceOffset =
            Mathf.Max(0f, impactRadialSmokeSurfaceOffset);
        craterRimHeight = Mathf.Clamp(craterRimHeight, 0f, 0.2f);
        craterRimRadiusRatio = Mathf.Clamp(
            craterRimRadiusRatio,
            0.35f,
            0.9f);
        craterRimHalfWidthRatio = Mathf.Clamp(
            craterRimHalfWidthRatio,
            0.05f,
            Mathf.Min(0.3f, 1f - craterRimRadiusRatio));
        debrisCount = Mathf.Clamp(debrisCount, 4, 32);
        debrisPerRing = Mathf.Clamp(debrisPerRing, 2, 8);
        debrisMinimumSize = Mathf.Max(0.01f, debrisMinimumSize);
        debrisMaximumSize = Mathf.Max(
            debrisMinimumSize,
            debrisMaximumSize);
        debrisMinimumSpeed = Mathf.Max(0f, debrisMinimumSpeed);
        debrisMaximumSpeed = Mathf.Max(
            debrisMinimumSpeed,
            debrisMaximumSpeed);
        debrisOutwardSpeed = Mathf.Max(0f, debrisOutwardSpeed);
        debrisGravity = Mathf.Max(0f, debrisGravity);
        raycastHeight = Mathf.Max(0.5f, raycastHeight);
        raycastDistance = Mathf.Max(
            raycastHeight + 0.5f,
            raycastDistance);
        maximumGroundSlope =
            Mathf.Clamp(maximumGroundSlope, 0f, 80f);
        maximumTriangleHeightDelta =
            Mathf.Max(0.05f, maximumTriangleHeightDelta);
        surfaceOffset = Mathf.Clamp(surfaceOffset, 0.001f, 0.05f);
        craterCenterInset = Mathf.Clamp(
            craterCenterInset,
            0f,
            Mathf.Max(0f, surfaceOffset - 0.002f));
        craterInteriorAo = Mathf.Clamp01(craterInteriorAo);
        fallbackForwardOffset = Mathf.Max(0f, fallbackForwardOffset);
        growthDuration = Mathf.Max(0.05f, growthDuration);
        hotHoldDuration = Mathf.Max(0f, hotHoldDuration);
        scorchHoldDuration = Mathf.Max(0f, scorchHoldDuration);
        fadeDuration = Mathf.Max(0.05f, fadeDuration);
        maximumActiveScorches =
            Mathf.Clamp(maximumActiveScorches, 1, 8);
        emissionIntensity = Mathf.Max(0f, emissionIntensity);
        scorchOpacity = Mathf.Clamp01(scorchOpacity);
        crackOpacity = Mathf.Clamp01(crackOpacity);
        cavityDepth = Mathf.Clamp(cavityDepth, 0f, 2f);
        cavityDarkness = Mathf.Clamp01(cavityDarkness);
        rimLightStrength = Mathf.Clamp(rimLightStrength, 0f, 3f);
        depthSampleRadius = Mathf.Clamp(
            depthSampleRadius,
            0.5f,
            6f);
        normalStrength = Mathf.Clamp(normalStrength, 0f, 3f);
        if (depthLightDirection.sqrMagnitude < 0.0001f)
            depthLightDirection = new Vector2(-0.65f, 0.76f);
        else
            depthLightDirection.Normalize();
        revealSoftness = Mathf.Clamp(
            revealSoftness,
            0.001f,
            0.2f);
        revealJitter = Mathf.Clamp(revealJitter, 0f, 0.4f);
        hotFrontWidth = Mathf.Clamp(
            hotFrontWidth,
            0.01f,
            0.4f);
        noiseTiling = Mathf.Max(0.1f, noiseTiling);
        shockwaveRadius = Mathf.Max(0.01f, shockwaveRadius);
        shockwaveMaximumRadius = Mathf.Max(
            shockwaveRadius,
            shockwaveMaximumRadius);
        shockwaveStartHeight = Mathf.Max(0.01f, shockwaveStartHeight);
        shockwaveEndHeight = Mathf.Max(0.01f, shockwaveEndHeight);
        shockwaveGrowthDuration =
            Mathf.Max(0.05f, shockwaveGrowthDuration);
        shockwaveHoldDuration =
            Mathf.Max(0f, shockwaveHoldDuration);
        shockwaveFadeDuration =
            Mathf.Max(0.05f, shockwaveFadeDuration);
        radialBoltCount = Mathf.Clamp(radialBoltCount, 7, 24);
        radialBoltMinimumLengthRatio = Mathf.Clamp(
            radialBoltMinimumLengthRatio,
            0.1f,
            1f);
        radialBoltMinimumWidth = Mathf.Clamp(
            radialBoltMinimumWidth,
            0.05f,
            1.5f);
        radialBoltMaximumWidth = Mathf.Clamp(
            radialBoltMaximumWidth,
            radialBoltMinimumWidth,
            1.5f);
        shockwaveEmissionIntensity =
            Mathf.Max(0f, shockwaveEmissionIntensity);
        radialBoltEmissionIntensity =
            Mathf.Max(0f, radialBoltEmissionIntensity);
        shockwaveAngularTiling = Mathf.Clamp(
            shockwaveAngularTiling,
            1f,
            24f);
        impactFrameDuration =
            Mathf.Max(0.05f, impactFrameDuration);
        impactFramePeakOpacity =
            Mathf.Clamp01(impactFramePeakOpacity);
        impactFrameBillboardWorldSize =
            Mathf.Max(1f, impactFrameBillboardWorldSize);
        impactDistortionDelay =
            Mathf.Max(0f, impactDistortionDelay);
        impactDistortionDuration =
            Mathf.Max(0.05f, impactDistortionDuration);
        impactDistortionMaximumRadius =
            Mathf.Max(0.1f, impactDistortionMaximumRadius);
        impactDistortionRingWidth =
            Mathf.Clamp(
                impactDistortionRingWidth,
                0.01f,
                0.4f);
        impactDistortionStrength =
            Mathf.Clamp(
                impactDistortionStrength,
                0f,
                0.15f);
        refractionHighlightStrength =
            Mathf.Clamp(refractionHighlightStrength, 0f, 0.08f);
        linearCrevassePulseSpacing =
            Mathf.Max(0.1f, linearCrevassePulseSpacing);
        linearCrevasseSpreadDistance =
            Mathf.Max(0.1f, linearCrevasseSpreadDistance);
        linearCrevassePulseHalfLength =
            Mathf.Max(0.05f, linearCrevassePulseHalfLength);
        linearCrevasseShellWidth =
            Mathf.Max(0.05f, linearCrevasseShellWidth);
        linearCrevasseTravelDuration =
            Mathf.Max(0.05f, linearCrevasseTravelDuration);
        linearCrevassePulseDuration =
            Mathf.Max(0.05f, linearCrevassePulseDuration);
        linearCrevasseDistortionStrength =
            Mathf.Clamp(
                linearCrevasseDistortionStrength,
                0f,
                0.15f);
        roarImpactDistortionDelay =
            Mathf.Max(0f, roarImpactDistortionDelay);
        roarImpactDistortionDuration =
            Mathf.Max(0.05f, roarImpactDistortionDuration);
        roarImpactDistortionMaximumRadius =
            Mathf.Max(0.1f, roarImpactDistortionMaximumRadius);
        roarImpactDistortionRingWidth =
            Mathf.Clamp(
                roarImpactDistortionRingWidth,
                0.01f,
                0.4f);
        roarImpactDistortionStrength =
            Mathf.Clamp(
                roarImpactDistortionStrength,
                0f,
                0.15f);
        screenFlashPeakOpacity =
            Mathf.Clamp(screenFlashPeakOpacity, 0f, 0.6f);
        screenFlashAttackDuration =
            Mathf.Clamp(screenFlashAttackDuration, 0f, 0.1f);
        screenFlashHoldDuration =
            Mathf.Max(0f, screenFlashHoldDuration);
        screenFlashFadeDuration =
            Mathf.Max(0.01f, screenFlashFadeDuration);
        bloomPulseIntensity = Mathf.Clamp(
            bloomPulseIntensity,
            0f,
            8f);
        bloomThreshold = Mathf.Max(0f, bloomThreshold);
        bloomScatter = Mathf.Clamp01(bloomScatter);
        bloomPostExposure = Mathf.Clamp(
            bloomPostExposure,
            0f,
            2f);
        bloomPulseHoldDuration =
            Mathf.Max(0f, bloomPulseHoldDuration);
        bloomPulseFadeDuration =
            Mathf.Max(0.01f, bloomPulseFadeDuration);
        impactChromaticAberration =
            Mathf.Clamp01(impactChromaticAberration);
        impactVignette = Mathf.Clamp01(impactVignette);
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
        if (augmentStats == null)
            augmentStats = FindFirstObjectByType<PlayerAugmentStats>();
        if (groundSlashVfx == null)
            groundSlashVfx =
                GetComponent<DarkKnightEGroundSlashVfx>();
        if (sword == null)
            sword = FindDescendantByName(transform, swordObjectName);
    }

    static Transform FindDescendantByName(
        Transform root,
        string objectName)
    {
        if (root == null || string.IsNullOrEmpty(objectName))
            return null;
        if (root.name == objectName)
            return root;

        for (int childIndex = 0;
             childIndex < root.childCount;
             childIndex++)
        {
            Transform match = FindDescendantByName(
                root.GetChild(childIndex),
                objectName);
            if (match != null)
                return match;
        }

        return null;
    }

    void EnsureRuntimeObjects()
    {
        if (runtimeReady || attackSource == null)
            return;

        Shader shader = Resources.Load<Shader>(ShaderResourcePath);
        if (shader == null)
            shader = Shader.Find("NAN2026/VFX/Dark Ground Scorch");
        Shader radialShader = Resources.Load<Shader>(
            RadialShaderResourcePath);
        if (radialShader == null)
        {
            radialShader = Shader.Find(
                "NAN2026/VFX/Dark Radial Lightning");
        }
        Shader impactFrameShader = Resources.Load<Shader>(
            ImpactFrameShaderResourcePath);
        if (impactFrameShader == null)
        {
            impactFrameShader = Shader.Find(
                "NAN2026/VFX/Dark Impact Frame");
        }
        Texture2D packedMask = Resources.Load<Texture2D>(
            TextureResourceRoot + MaskTextureName);
        Texture2D normalTexture = Resources.Load<Texture2D>(
            TextureResourceRoot + NormalTextureName);
        Texture2D noiseTexture = Resources.Load<Texture2D>(
            TextureResourceRoot + NoiseTextureName);
        bool hasDistortionResources =
            (!enableImpactDistortion &&
             !enableRoarImpactDistortion) ||
            HasVefectsImpactDistortionAssets;
        if (shader == null ||
            radialShader == null ||
            impactFrameShader == null ||
            packedMask == null ||
            normalTexture == null ||
            noiseTexture == null ||
            vefectsShockwaveMesh == null ||
            vefectsZapTexture == null ||
            vefectsImpactNoiseTexture == null ||
            vefectsImpactCoreTexture == null ||
            !hasDistortionResources)
        {
            if (!missingResourcesLogged)
            {
                Debug.LogError(
                    "Dark ground impact resources are incomplete. The " +
                    "Resources mask/normal shaders and textures plus the " +
                    "serialized Vefects " +
                    "Depth_02 mesh, zap texture, blue-noise texture, and " +
                    "radial-core LUT plus shockwave-distortion textures are " +
                    "required.",
                    this);
                missingResourcesLogged = true;
            }
            return;
        }

        runtimeMaterial = new Material(shader)
        {
            name = "MI_DarkGroundScorch_Runtime",
            hideFlags = HideFlags.DontSave,
            renderQueue = 2900
        };
        runtimeMaterial.SetTexture("_PackedMask", packedMask);
        runtimeMaterial.SetTexture("_NormalMap", normalTexture);
        runtimeMaterial.SetTexture("_NoiseTex", noiseTexture);
        runtimeMaterial.SetFloat("_NormalStrength", normalStrength);
        runtimeMaterial.SetColor("_HotColor", hotColor);
        runtimeMaterial.SetColor("_ScorchColor", scorchColor);
        runtimeMaterial.SetFloat(
            "_EmissionIntensity",
            emissionIntensity);
        runtimeMaterial.SetFloat("_ScorchOpacity", scorchOpacity);
        runtimeMaterial.SetFloat("_CrackOpacity", crackOpacity);
        runtimeMaterial.SetFloat(
            "_CraterRimRadiusRatio",
            craterRimRadiusRatio);
        runtimeMaterial.SetFloat(
            "_CraterRimHalfWidthRatio",
            craterRimHalfWidthRatio);
        runtimeMaterial.SetFloat(
            "_CraterInteriorAO",
            craterInteriorAo);
        runtimeMaterial.SetFloat("_CavityDepth", cavityDepth);
        runtimeMaterial.SetFloat("_CavityDarkness", cavityDarkness);
        runtimeMaterial.SetFloat(
            "_RimLightStrength",
            rimLightStrength);
        runtimeMaterial.SetFloat(
            "_DepthSampleRadius",
            depthSampleRadius);
        runtimeMaterial.SetVector(
            "_DepthLightDirection",
            new Vector4(
                depthLightDirection.x,
                depthLightDirection.y,
                0f,
                0f));
        runtimeMaterial.SetFloat("_RevealSoftness", revealSoftness);
        runtimeMaterial.SetFloat("_RevealJitter", revealJitter);
        runtimeMaterial.SetFloat("_HotFrontWidth", hotFrontWidth);
        runtimeMaterial.SetFloat("_NoiseTiling", noiseTiling);

        runtimeShockwaveMaterial = new Material(radialShader)
        {
            name = "MI_DarkShockwave_Runtime",
            hideFlags = HideFlags.DontSave,
            renderQueue = 3020
        };
        runtimeShockwaveMaterial.SetTexture(
            "_ZapTex",
            vefectsZapTexture);
        runtimeShockwaveMaterial.SetColor(
            "_TintColor",
            shockwaveColor);
        runtimeShockwaveMaterial.SetFloat(
            "_EmissionIntensity",
            shockwaveEmissionIntensity);
        runtimeShockwaveMaterial.SetFloat("_ProjectionMode", 1f);
        runtimeShockwaveMaterial.SetFloat(
            "_AngularTiling",
            shockwaveAngularTiling);
        runtimeShockwaveMaterial.SetFloat("_FresnelStrength", 0.72f);
        runtimeShockwaveMaterial.SetFloat("_RevealSoftness", 0.09f);

        runtimeRadialBoltMaterial = new Material(radialShader)
        {
            name = "MI_DarkRadialBolts_Runtime",
            hideFlags = HideFlags.DontSave,
            renderQueue = 3030
        };
        runtimeRadialBoltMaterial.SetTexture(
            "_ZapTex",
            vefectsZapTexture);
        runtimeRadialBoltMaterial.SetColor(
            "_TintColor",
            radialBoltColor);
        runtimeRadialBoltMaterial.SetFloat(
            "_EmissionIntensity",
            radialBoltEmissionIntensity);
        runtimeRadialBoltMaterial.SetFloat("_ProjectionMode", 0f);
        runtimeRadialBoltMaterial.SetFloat(
            "_FresnelStrength",
            0f);
        runtimeRadialBoltMaterial.SetFloat(
            "_RevealSoftness",
            0.075f);

        runtimeImpactFrameMaterial = new Material(impactFrameShader)
        {
            name = "MI_DarkImpactFrame_Runtime",
            hideFlags = HideFlags.DontSave,
            renderQueue = 3000
        };
        runtimeImpactFrameMaterial.SetTexture(
            "_NoiseTex",
            vefectsImpactNoiseTexture);
        runtimeImpactFrameMaterial.SetTexture(
            "_CoreLUT",
            vefectsImpactCoreTexture);
        runtimeImpactFrameMaterial.SetFloat(ProgressProperty, 0f);
        runtimeImpactFrameMaterial.SetFloat(OpacityProperty, 0f);
        runtimeImpactFrameMaterial.SetVector(
            ImpactCenterProperty,
            new Vector4(0.5f, 0.5f, 0f, 0f));
        runtimeImpactFrameMaterial.SetFloat(
            ImpactAspectProperty,
            1f);
        runtimeImpactFrameMaterial.SetFloat(
            ImpactFieldScaleProperty,
            currentImpactFrameFieldScale);

        if (enableImpactDebris)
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
                runtimeDebrisMaterial = new Material(debrisShader)
                {
                    name = "MI_DarkImpactDebris_Runtime",
                    hideFlags = HideFlags.DontSave
                };
                runtimeDebrisMaterial.SetColor(
                    "_BaseColor",
                    debrisColor);
                if (debrisAlbedo != null)
                {
                    runtimeDebrisMaterial.SetTexture(
                        "_BaseMap",
                        debrisAlbedo);
                }
                if (debrisNormal != null)
                {
                    runtimeDebrisMaterial.SetTexture(
                        "_BumpMap",
                        debrisNormal);
                    runtimeDebrisMaterial.SetFloat(
                        "_BumpScale",
                        0.42f);
                    runtimeDebrisMaterial.EnableKeyword(
                        "_NORMALMAP");
                }
                runtimeDebrisMaterial.SetFloat("_Metallic", 0f);
                runtimeDebrisMaterial.SetFloat(
                    "_Smoothness",
                    0.14f);
                runtimeDebrisMaterial.enableInstancing = true;
            }
            runtimeDebrisMesh = CreateDebrisMesh();
        }

        GameObject rootObject = new("DarkGroundScorchVFX");
        rootObject.hideFlags = HideFlags.DontSave;
        rootObject.layer = 0;
        rootObject.SetActive(false);
        runtimeRoot = rootObject.transform;
        runtimeRoot.SetPositionAndRotation(
            Vector3.zero,
            Quaternion.identity);
        runtimeRoot.localScale = Vector3.one;
        CreateImpactScreenObjects(rootObject);
        CreateImpactFrameObject();

        int poolSize = Mathf.Clamp(maximumActiveScorches, 1, 8);
        scorchInstances = new ScorchInstance[poolSize];
        for (int index = 0; index < poolSize; index++)
            scorchInstances[index] = CreateScorchInstance(index);

        rootObject.SetActive(true);
        missingResourcesLogged = false;
        runtimeReady = true;
    }

    void CreateImpactScreenObjects(GameObject rootObject)
    {
        impactVolumeProfile =
            ScriptableObject.CreateInstance<VolumeProfile>();
        impactVolumeProfile.name =
            "DarkKnightImpactVolume_Runtime";
        impactVolumeProfile.hideFlags = HideFlags.DontSave;

        impactBloom = impactVolumeProfile.Add<Bloom>(true);
        impactBloom.active = true;
        impactBloom.threshold.value = bloomThreshold;
        impactBloom.intensity.value = bloomPulseIntensity;
        impactBloom.scatter.value = bloomScatter;
        impactBloom.highQualityFiltering.value = false;
        impactBloom.downscale.value = BloomDownscaleMode.Quarter;
        impactBloom.maxIterations.value = 4;

        impactColorAdjustments =
            impactVolumeProfile.Add<ColorAdjustments>(true);
        impactColorAdjustments.active = true;
        impactColorAdjustments.postExposure.value =
            bloomPostExposure;
        impactColorAdjustments.colorFilter.value = Color.white;

        impactChromaticAberrationOverride =
            impactVolumeProfile.Add<ChromaticAberration>(true);
        impactChromaticAberrationOverride.active = true;
        impactChromaticAberrationOverride.intensity.value =
            impactChromaticAberration;

        impactVignetteOverride =
            impactVolumeProfile.Add<Vignette>(true);
        impactVignetteOverride.active = true;
        impactVignetteOverride.color.value = Color.black;
        impactVignetteOverride.intensity.value = impactVignette;
        impactVignetteOverride.smoothness.value = 0.2f;

        impactBloomVolume = rootObject.AddComponent<Volume>();
        impactBloomVolume.isGlobal = true;
        impactBloomVolume.priority = impactVolumePriority;
        impactBloomVolume.blendDistance = 0f;
        impactBloomVolume.weight = 0f;
        impactBloomVolume.profile = impactVolumeProfile;

        GameObject canvasObject = new(
            "DarkKnightImpactFlashCanvas",
            typeof(RectTransform),
            typeof(Canvas));
        canvasObject.hideFlags = HideFlags.DontSave;
        canvasObject.layer = 0;
        canvasObject.transform.SetParent(runtimeRoot, false);
        impactFlashCanvas = canvasObject.GetComponent<Canvas>();
        impactFlashCanvas.renderMode =
            RenderMode.ScreenSpaceOverlay;
        impactFlashCanvas.sortingOrder = 32700;
        impactFlashCanvas.pixelPerfect = false;

        GameObject imageObject = new(
            "ImpactFlash",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image));
        imageObject.hideFlags = HideFlags.DontSave;
        imageObject.layer = 0;
        imageObject.transform.SetParent(
            canvasObject.transform,
            false);
        RectTransform imageTransform =
            imageObject.GetComponent<RectTransform>();
        imageTransform.anchorMin = Vector2.zero;
        imageTransform.anchorMax = Vector2.one;
        imageTransform.offsetMin = Vector2.zero;
        imageTransform.offsetMax = Vector2.zero;

        impactFlashImage = imageObject.GetComponent<Image>();
        impactFlashImage.raycastTarget = false;
        impactFlashImage.maskable = false;
        impactFlashImage.color = new Color(
            screenFlashColor.r,
            screenFlashColor.g,
            screenFlashColor.b,
            0f);
        impactFlashCanvas.enabled = false;
    }

    void CreateImpactFrameObject()
    {
        impactFrameMesh = new Mesh
        {
            name = "DarkImpactFrame_RuntimeMesh",
            hideFlags = HideFlags.DontSave
        };
        impactFrameMesh.vertices =
        new[]
        {
            new Vector3(-1f, -1f, 0f),
            new Vector3(1f, -1f, 0f),
            new Vector3(1f, 1f, 0f),
            new Vector3(-1f, 1f, 0f)
        };
        impactFrameMesh.uv =
        new[]
        {
            new Vector2(0f, 0f),
            new Vector2(1f, 0f),
            new Vector2(1f, 1f),
            new Vector2(0f, 1f)
        };
        impactFrameMesh.triangles =
            new[] { 0, 1, 2, 0, 2, 3 };
        impactFrameMesh.bounds =
            new Bounds(Vector3.zero, Vector3.one * 10f);

        impactFrameObject = new GameObject(
            "DarkKnightImpactFrame",
            typeof(MeshFilter),
            typeof(MeshRenderer));
        impactFrameObject.hideFlags = HideFlags.DontSave;
        impactFrameObject.layer = 0;
        impactFrameObject.transform.SetParent(runtimeRoot, false);

        MeshFilter meshFilter =
            impactFrameObject.GetComponent<MeshFilter>();
        meshFilter.sharedMesh = impactFrameMesh;

        impactFrameRenderer =
            impactFrameObject.GetComponent<MeshRenderer>();
        impactFrameRenderer.sharedMaterial =
            runtimeImpactFrameMaterial;
        impactFrameRenderer.shadowCastingMode =
            ShadowCastingMode.Off;
        impactFrameRenderer.receiveShadows = false;
        impactFrameRenderer.lightProbeUsage =
            LightProbeUsage.Off;
        impactFrameRenderer.reflectionProbeUsage =
            ReflectionProbeUsage.Off;
        impactFrameRenderer.allowOcclusionWhenDynamic = false;
        // Draw after the ground scorch (4), but before the red shockwave
        // and bolts (6/7), so the opaque-texture frame cannot erase them.
        impactFrameRenderer.sortingOrder = 5;
        impactFrameRenderer.enabled = false;

        SyncImpactFrameCamera();
    }

    void SyncImpactFrameCamera()
    {
        if (impactFrameObject == null)
            return;

        Camera camera = Camera.main;
        if (camera == null)
            camera = FindFirstObjectByType<Camera>();
        if (camera == null)
            return;

        Transform frameTransform = impactFrameObject.transform;
        if (frameTransform.parent != camera.transform)
            frameTransform.SetParent(camera.transform, false);

        frameTransform.localPosition = new Vector3(
            0f,
            0f,
            Mathf.Max(camera.nearClipPlane + 0.05f, 0.1f));
        frameTransform.localRotation = Quaternion.identity;
        frameTransform.localScale = Vector3.one;
        lastImpactFrameCamera = camera;
    }

    ScorchInstance CreateScorchInstance(int index)
    {
        GameObject scorchObject = new($"GroundScorch_{index}");
        scorchObject.hideFlags = HideFlags.DontSave;
        scorchObject.layer = gameObject.layer;
        scorchObject.transform.SetParent(runtimeRoot, false);

        MeshFilter meshFilter = scorchObject.AddComponent<MeshFilter>();
        MeshRenderer meshRenderer =
            scorchObject.AddComponent<MeshRenderer>();
        Mesh mesh = new()
        {
            name = $"DarkGroundScorch_RuntimeMesh_{index}",
            hideFlags = HideFlags.DontSave,
            indexFormat = IndexFormat.UInt16
        };
        mesh.MarkDynamic();
        meshFilter.sharedMesh = mesh;
        meshRenderer.sharedMaterial = runtimeMaterial;
        ConfigureEffectRenderer(meshRenderer, 4);

        GameObject shockwaveObject = new("VefectsShockwaveDome");
        shockwaveObject.hideFlags = HideFlags.DontSave;
        shockwaveObject.layer = gameObject.layer;
        shockwaveObject.transform.SetParent(
            scorchObject.transform,
            false);
        MeshFilter shockwaveFilter =
            shockwaveObject.AddComponent<MeshFilter>();
        MeshRenderer shockwaveRenderer =
            shockwaveObject.AddComponent<MeshRenderer>();
        shockwaveFilter.sharedMesh = vefectsShockwaveMesh;
        shockwaveRenderer.sharedMaterial = runtimeShockwaveMaterial;
        ConfigureEffectRenderer(shockwaveRenderer, 6);
        shockwaveRenderer.enabled = false;

        GameObject radialBoltObject =
            new("VefectsRadialGroundBolts");
        radialBoltObject.hideFlags = HideFlags.DontSave;
        radialBoltObject.layer = gameObject.layer;
        radialBoltObject.transform.SetParent(
            scorchObject.transform,
            false);
        MeshFilter radialBoltFilter =
            radialBoltObject.AddComponent<MeshFilter>();
        MeshRenderer radialBoltRenderer =
            radialBoltObject.AddComponent<MeshRenderer>();
        Mesh radialBoltMesh = new()
        {
            name = $"DarkRadialBolts_RuntimeMesh_{index}",
            hideFlags = HideFlags.DontSave,
            indexFormat = IndexFormat.UInt16
        };
        radialBoltMesh.MarkDynamic();
        radialBoltFilter.sharedMesh = radialBoltMesh;
        radialBoltRenderer.sharedMaterial = runtimeRadialBoltMaterial;
        ConfigureEffectRenderer(radialBoltRenderer, 7);
        radialBoltRenderer.enabled = false;

        ParticleSystem debrisParticles = null;
        if (enableImpactDebris)
        {
            GameObject debrisObject = new("ImpactRockDebris");
            debrisObject.hideFlags = HideFlags.DontSave;
            debrisObject.layer = gameObject.layer;
            debrisObject.transform.SetParent(
                scorchObject.transform,
                false);
            debrisObject.transform.localPosition =
                Vector3.up * 0.04f;
            debrisParticles =
                debrisObject.AddComponent<ParticleSystem>();
            ConfigureDebrisParticles(debrisParticles);
        }

        int vertexCount = gridColumns * gridRows;
        int maximumIndexCount =
            (gridColumns - 1) * (gridRows - 1) * 6;
        ScorchInstance instance = new()
        {
            GameObject = scorchObject,
            Transform = scorchObject.transform,
            Mesh = mesh,
            Renderer = meshRenderer,
            Properties = new MaterialPropertyBlock(),
            Vertices = new Vector3[vertexCount],
            Normals = new Vector3[vertexCount],
            Uvs = new Vector2[vertexCount],
            WorldHeights = new float[vertexCount],
            ValidVertices = new bool[vertexCount],
            Indices = new int[maximumIndexCount],
            ShockwaveObject = shockwaveObject,
            ShockwaveTransform = shockwaveObject.transform,
            ShockwaveRenderer = shockwaveRenderer,
            ShockwaveProperties = new MaterialPropertyBlock(),
            RadialBoltObject = radialBoltObject,
            RadialBoltMesh = radialBoltMesh,
            RadialBoltRenderer = radialBoltRenderer,
            RadialBoltProperties = new MaterialPropertyBlock(),
            RadialBoltVertices =
                new Vector3[radialBoltCount * 4],
            RadialBoltNormals =
                new Vector3[radialBoltCount * 4],
            RadialBoltUvs =
                new Vector2[radialBoltCount * 4],
            RadialBoltRevealUvs =
                new Vector2[radialBoltCount * 4],
            RadialBoltIndices =
                new int[radialBoltCount * 6],
            DebrisParticles = debrisParticles
        };
        scorchObject.SetActive(false);
        return instance;
    }

    static void ConfigureEffectRenderer(
        MeshRenderer renderer,
        int sortingOrder)
    {
        renderer.sortingOrder = sortingOrder;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
        renderer.allowOcclusionWhenDynamic = false;
    }

    void ConfigureDebrisParticles(ParticleSystem particles)
    {
        ParticleSystem.MainModule main = particles.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = Mathf.Max(1f, growthDuration + 0.1f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 32;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 1.05f);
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
        renderer.mesh = runtimeDebrisMesh;
        renderer.sharedMaterial = runtimeDebrisMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    static Mesh CreateDebrisMesh()
    {
        Mesh mesh = new()
        {
            name = "DarkImpactDebris_RuntimeMesh",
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

    void BeginImpactDebris(ScorchInstance instance)
    {
        if (!enableImpactDebris ||
            instance?.DebrisParticles == null ||
            runtimeDebrisMesh == null ||
            runtimeDebrisMaterial == null)
        {
            return;
        }

        instance.DebrisParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        instance.DebrisEmittedCount = 0;
        instance.DebrisParticles.Play();
    }

    void UpdateImpactDebris(
        ScorchInstance instance,
        float age)
    {
        if (!enableImpactDebris ||
            instance?.DebrisParticles == null ||
            instance.DebrisEmittedCount >= debrisCount)
        {
            return;
        }

        int particlesPerRing = Mathf.Clamp(debrisPerRing, 2, 8);
        int ringCount = Mathf.CeilToInt(
            debrisCount / (float)particlesPerRing);
        float progress = Mathf.SmoothStep(
            0f,
            1f,
            Mathf.Clamp01(age / Mathf.Max(growthDuration, 0.01f)));
        int revealedRingCount = Mathf.Min(
            ringCount,
            Mathf.FloorToInt(progress * ringCount + 0.0001f));
        int targetParticleCount = Mathf.Min(
            debrisCount,
            revealedRingCount * particlesPerRing);

        Transform ownerRoot =
            playerController != null
                ? playerController.transform
                : transform.root;
        int seed = Mathf.RoundToInt(instance.RadialSeed * 10000f);
        while (instance.DebrisEmittedCount < targetParticleCount)
        {
            int particleIndex = instance.DebrisEmittedCount++;
            int ringIndex = particleIndex / particlesPerRing;
            int particleInRing = particleIndex % particlesPerRing;
            float ringProgress =
                (ringIndex + 1f) / Mathf.Max(ringCount, 1);
            float ringRotation =
                Hash01(ringIndex, seed, 11) * Mathf.PI * 2f;
            float angle =
                ringRotation +
                particleInRing *
                (Mathf.PI * 2f / particlesPerRing) +
                (Hash01(particleIndex, seed, 12) - 0.5f) * 0.35f;
            Vector3 radialDirection =
                instance.Transform.right * Mathf.Cos(angle) +
                instance.Transform.forward * Mathf.Sin(angle);
            radialDirection.Normalize();
            float radiusJitter = Mathf.Lerp(
                0.88f,
                1.08f,
                Hash01(particleIndex, seed, 13));
            Vector3 probe =
                instance.Transform.position +
                radialDirection *
                (circularCrackRadius * ringProgress * radiusJitter);

            Vector3 position =
                probe + instance.Transform.up * (surfaceOffset + 0.025f);
            Vector3 normal = instance.Transform.up;
            if (TryFindGroundHit(probe, ownerRoot, out RaycastHit hit))
            {
                position =
                    hit.point + hit.normal * (surfaceOffset + 0.025f);
                normal = hit.normal;
                radialDirection = Vector3.ProjectOnPlane(
                    radialDirection,
                    normal).normalized;
            }

            float upwardSpeed = Mathf.Lerp(
                debrisMinimumSpeed,
                debrisMaximumSpeed,
                Hash01(particleIndex, seed, 14));
            float outwardSpeed =
                debrisOutwardSpeed *
                Mathf.Lerp(
                    0.65f,
                    1.25f,
                    Hash01(particleIndex, seed, 15));
            ParticleSystem.EmitParams emitParams = new()
            {
                position = position,
                velocity =
                    normal * upwardSpeed +
                    radialDirection * outwardSpeed,
                startLifetime = Mathf.Lerp(
                    0.62f,
                    1.05f,
                    Hash01(particleIndex, seed, 16)),
                startSize = Mathf.Lerp(
                    debrisMinimumSize,
                    debrisMaximumSize,
                    Hash01(particleIndex, seed, 17)),
                rotation =
                    Hash01(particleIndex, seed, 18) *
                    Mathf.PI * 2f,
                startColor = Color.white,
                applyShapeToPosition = false
            };
            instance.DebrisParticles.Emit(emitParams, 1);
        }
    }

    void UpdateSkillImpactTrigger()
    {
        bool supportedAttack =
            attackSource.IsAttacking &&
            attackSource.CurrentAttackIndex == skillAttackIndex;
        float normalizedTime =
            supportedAttack
                ? attackSource.AttackNormalizedTime
                : 0f;
        float elapsedTime =
            supportedAttack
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
        }

        if (supportedAttack &&
            !impactTriggered &&
            elapsedTime + 0.0001f >= ImpactTime &&
            (attackRestarted ||
             previousAttackElapsedTime < ImpactTime))
        {
            impactTriggered = true;
            SpawnGroundScorch();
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

    void SpawnGroundScorch()
    {
        Transform ownerRoot =
            playerController != null
                ? playerController.transform
                : transform.root;
        Vector3 forward = ownerRoot.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude <= 0.0001f)
        {
            forward = transform.forward;
            forward.y = 0f;
        }
        if (forward.sqrMagnitude <= 0.0001f)
            return;
        forward.Normalize();

        Vector3 fallbackProbe =
            ownerRoot.position +
            forward * fallbackForwardOffset;
        Vector3 contactProbe = fallbackProbe;
        Vector3 swordTip = fallbackProbe;
        bool hasSwordTip = false;
        if (sword != null)
        {
            swordTip = sword.TransformPoint(bladeTipLocalPosition);
            hasSwordTip = true;
            if (centerImpactOnForwardAxis)
            {
                float forwardDistance = Vector3.Dot(
                    swordTip - ownerRoot.position,
                    forward);
                contactProbe =
                    ownerRoot.position +
                    forward * forwardDistance;
                contactProbe.y = swordTip.y;
            }
            else
            {
                contactProbe = swordTip;
            }
        }
        if (!TryFindGroundHit(contactProbe, ownerRoot, out RaycastHit anchor) &&
            !TryFindGroundHit(fallbackProbe, ownerRoot, out anchor))
        {
            return;
        }

        Vector3 frameWorldPosition = anchor.point;
        bool usedSwordContact = false;
        if (hasSwordTip &&
            TryFindGroundHit(
                swordTip,
                ownerRoot,
                out RaycastHit swordContact))
        {
            frameWorldPosition = swordContact.point;
            usedSwordContact = true;
        }

        Vector3 surfaceForward =
            Vector3.ProjectOnPlane(forward, anchor.normal);
        if (surfaceForward.sqrMagnitude <= 0.0001f)
            surfaceForward = forward;
        surfaceForward.Normalize();

        ScorchInstance instance = GetAvailableInstance();
        if (instance == null)
            return;
        if (!BuildGroundMesh(
                instance,
                anchor,
                surfaceForward,
                ownerRoot,
                out int triangleCount))
        {
            DeactivateInstance(instance);
            return;
        }

        spawnCount++;
        shockwaveSpawnCount++;
        instance.SpawnTime = Time.time;
        instance.NoiseOffset = new Vector2(
            Mathf.Repeat(spawnCount * 0.6180339f, 1f),
            Mathf.Repeat(spawnCount * 0.381966f, 1f));
        instance.RadialSeed =
            Mathf.Repeat(shockwaveSpawnCount * 0.7548777f, 1f);
        BuildRadialBoltMesh(instance, shockwaveSpawnCount);
        instance.Active = true;
        instance.ShockwaveActive = true;
        instance.GameObject.SetActive(true);
        instance.Renderer.enabled = enableGroundScorchRendering;
        instance.ShockwaveObject.SetActive(true);
        instance.ShockwaveRenderer.enabled =
            enableShockwaveDomeRendering;
        instance.RadialBoltObject.SetActive(true);
        instance.RadialBoltRenderer.enabled =
            enableRadialGroundBoltRendering;
        BeginImpactDebris(instance);
        ApplyInstanceProperties(instance, 0f);
        ApplyShockwaveProperties(instance, 0f);

        lastSpawnPosition = instance.Transform.position;
        lastSpawnForward = instance.Transform.forward;
        lastSpawnTransform = instance.Transform;
        lastSpawnMesh = instance.Mesh;
        lastSpawnVertexCount = instance.Vertices.Length;
        lastSpawnTriangleCount = triangleCount;
        lastShockwaveTransform = instance.ShockwaveTransform;
        lastShockwaveMesh = vefectsShockwaveMesh;
        currentShockwaveRadius = shockwaveRadius;
        currentShockwaveOpacity = 1f;
        lastImpactAnchorPosition = anchor.point;
        lastImpactAnchorNormal = anchor.normal;
        impactFrameWorldPosition = frameWorldPosition;
        lastImpactFrameUsedSwordContact = usedSwordContact;
        PlayImpactScreenPulse();
    }

    public void ScheduleImpactRadialSmoke(
        Vector3 worldPosition,
        Vector3 surfaceNormal)
    {
        if (!enableImpactRadialSmoke)
            return;

        pendingRadialSmokePosition = worldPosition;
        pendingRadialSmokeNormal = surfaceNormal.sqrMagnitude > 0.0001f
            ? surfaceNormal.normalized
            : Vector3.up;
        pendingRadialSmokePlayTime =
            Time.time + impactRadialSmokeDelay;
        radialSmokePending = true;
    }

    void UpdatePendingImpactRadialSmoke(float currentTime)
    {
        if (!radialSmokePending ||
            currentTime + 0.0001f < pendingRadialSmokePlayTime)
        {
            return;
        }

        radialSmokePending = false;
        MonkTempleBellRadialSmokePoolItem smoke =
            MonkTempleBellRadialSmoke.Play(
                pendingRadialSmokePosition +
                    pendingRadialSmokeNormal *
                    impactRadialSmokeSurfaceOffset,
                impactRadialSmokeRadius,
                impactRadialSmokeCoreDiameter,
                false,
                impactRadialSmokeLifetime);
        if (smoke != null)
            radialSmokeSpawnCount++;
    }

    void PlayImpactScreenPulse()
    {
        float currentTime = Time.unscaledTime;

        if (enableScreenFlash || enableBloomPulse)
        {
            impactScreenPulseCount++;
            impactScreenPulseStartTime = currentTime;
            impactScreenPulseActive = true;
            ApplyImpactScreenPulse(
                screenFlashAttackDuration > 0f ? 0f : 1f,
                1f);
        }

        if (enableImpactFrame)
            PlayImpactFrame(currentTime);
        if (enableImpactDistortion)
            PlayImpactDistortion(currentTime);
    }

    void UpdateImpactScreenPulse(float currentTime)
    {
        if (!impactScreenPulseActive)
            return;

        float age = Mathf.Max(
            0f,
            currentTime - impactScreenPulseStartTime);
        float flashEnvelope = EvaluateImpactPulse(
            age,
            screenFlashAttackDuration,
            screenFlashHoldDuration,
            screenFlashFadeDuration);
        float bloomEnvelope = EvaluateImpactPulse(
            age,
            0f,
            bloomPulseHoldDuration,
            bloomPulseFadeDuration);
        ApplyImpactScreenPulse(flashEnvelope, bloomEnvelope);

        if (flashEnvelope > 0f || bloomEnvelope > 0f)
            return;

        impactScreenPulseActive = false;
        if (impactFlashCanvas != null)
            impactFlashCanvas.enabled = false;
    }

    static float EvaluateImpactPulse(
        float age,
        float attackDuration,
        float holdDuration,
        float fadeDuration)
    {
        attackDuration = Mathf.Max(0f, attackDuration);
        holdDuration = Mathf.Max(0f, holdDuration);
        fadeDuration = Mathf.Max(0.001f, fadeDuration);

        if (attackDuration > 0f && age < attackDuration)
        {
            return Mathf.SmoothStep(
                0f,
                1f,
                age / attackDuration);
        }

        float fadeAge = age - attackDuration - holdDuration;
        if (fadeAge <= 0f)
            return 1f;
        if (fadeAge >= fadeDuration)
            return 0f;

        return 1f - Mathf.SmoothStep(
            0f,
            1f,
            fadeAge / fadeDuration);
    }

    void ApplyImpactScreenPulse(
        float flashEnvelope,
        float bloomEnvelope)
    {
        currentScreenFlashOpacity =
            enableScreenFlash
                ? screenFlashPeakOpacity *
                  Mathf.Clamp01(flashEnvelope)
                : 0f;
        currentBloomPulseWeight =
            enableBloomPulse
                ? Mathf.Clamp01(bloomEnvelope)
                : 0f;

        if (impactFlashImage != null)
        {
            impactFlashImage.color = new Color(
                screenFlashColor.r,
                screenFlashColor.g,
                screenFlashColor.b,
                screenFlashColor.a *
                currentScreenFlashOpacity);
        }
        if (impactFlashCanvas != null)
        {
            impactFlashCanvas.enabled =
                currentScreenFlashOpacity > 0.0001f;
        }
        if (impactBloomVolume != null)
            impactBloomVolume.weight = currentBloomPulseWeight;
    }

    void StopImpactScreenPulse()
    {
        impactScreenPulseActive = false;
        currentScreenFlashOpacity = 0f;
        currentBloomPulseWeight = 0f;

        if (impactFlashImage != null)
        {
            Color color = impactFlashImage.color;
            color.a = 0f;
            impactFlashImage.color = color;
        }
        if (impactFlashCanvas != null)
            impactFlashCanvas.enabled = false;
        if (impactBloomVolume != null)
            impactBloomVolume.weight = 0f;
    }

    void PlayImpactFrame(float currentTime)
    {
        if (runtimeImpactFrameMaterial == null ||
            impactFrameRenderer == null)
        {
            return;
        }

        SyncImpactFrameCamera();
        UpdateImpactFrameViewportCenter();
        impactFramePulseCount++;
        impactFramePulseStartTime = currentTime;
        impactFrameActive = true;
        ApplyImpactFrame(0f, impactFramePeakOpacity);
    }

    void UpdateImpactFrame(float currentTime)
    {
        if (!impactFrameActive)
            return;

        if (lastImpactFrameCamera == null ||
            impactFrameObject == null ||
            impactFrameObject.transform.parent !=
            lastImpactFrameCamera.transform)
        {
            SyncImpactFrameCamera();
        }
        UpdateImpactFrameViewportCenter();

        float age = Mathf.Max(
            0f,
            currentTime - impactFramePulseStartTime);
        float progress = Mathf.Clamp01(
            age / Mathf.Max(impactFrameDuration, 0.001f));
        float fadeEnvelope = progress <= 0.7f
            ? 1f
            : 1f - Mathf.InverseLerp(0.7f, 1f, progress);
        ApplyImpactFrame(
            progress,
            impactFramePeakOpacity * fadeEnvelope);

        if (progress < 1f)
            return;

        impactFrameActive = false;
        if (impactFrameRenderer != null)
            impactFrameRenderer.enabled = false;
    }

    void ApplyImpactFrame(float progress, float opacity)
    {
        currentImpactFrameProgress = Mathf.Clamp01(progress);
        currentImpactFrameOpacity = Mathf.Clamp01(opacity);

        if (runtimeImpactFrameMaterial != null)
        {
            runtimeImpactFrameMaterial.SetFloat(
                ProgressProperty,
                currentImpactFrameProgress);
            runtimeImpactFrameMaterial.SetFloat(
                OpacityProperty,
                currentImpactFrameOpacity);
        }
        if (impactFrameRenderer != null)
        {
            impactFrameRenderer.enabled =
                currentImpactFrameOpacity > 0.0001f &&
                impactFrameCenterVisible;
        }
    }

    void UpdateImpactFrameViewportCenter()
    {
        Vector2 viewportCenter = new(0.5f, 0.5f);
        float aspect = 1f;
        float fieldScale = 0.05f;
        bool centerVisible = false;
        Camera camera = lastImpactFrameCamera;
        if (camera != null)
        {
            Rect pixelRect = camera.pixelRect;
            aspect = Mathf.Max(
                pixelRect.width /
                Mathf.Max(pixelRect.height, 1f),
                0.0001f);
            Vector3 viewportPoint =
                camera.WorldToViewportPoint(
                    impactFrameWorldPosition);
            if (viewportPoint.z >= camera.nearClipPlane &&
                viewportPoint.z <= camera.farClipPlane &&
                IsFinite(viewportPoint.x) &&
                IsFinite(viewportPoint.y))
            {
                float projectedHalfHeight = camera.orthographic
                    ? camera.orthographicSize
                    : viewportPoint.z * Mathf.Tan(
                        camera.fieldOfView *
                        0.5f *
                        Mathf.Deg2Rad);
                fieldScale = Mathf.Max(
                    4f * projectedHalfHeight /
                    Mathf.Max(impactFrameBillboardWorldSize, 1f),
                    0.0001f);
                viewportCenter = new Vector2(
                    viewportPoint.x,
                    viewportPoint.y);
                Vector2 closestViewportPoint = new(
                    Mathf.Clamp01(viewportPoint.x),
                    Mathf.Clamp01(viewportPoint.y));
                Vector2 supportDelta =
                    viewportCenter - closestViewportPoint;
                Vector2 supportOffset = Vector2.Scale(
                    supportDelta,
                    new Vector2(aspect, 1f)) *
                    fieldScale;
                centerVisible =
                    supportOffset.sqrMagnitude < 1f;
            }
        }

        currentImpactFrameViewportCenter = viewportCenter;
        currentImpactFrameAspect = aspect;
        currentImpactFrameFieldScale = fieldScale;
        impactFrameCenterVisible = centerVisible;
        if (runtimeImpactFrameMaterial != null)
        {
            runtimeImpactFrameMaterial.SetVector(
                ImpactCenterProperty,
                new Vector4(
                    viewportCenter.x,
                    viewportCenter.y,
                    0f,
                    0f));
            runtimeImpactFrameMaterial.SetFloat(
                ImpactAspectProperty,
                aspect);
            runtimeImpactFrameMaterial.SetFloat(
                ImpactFieldScaleProperty,
                fieldScale);
        }
    }

    void StopImpactFrame()
    {
        impactFrameActive = false;
        currentImpactFrameProgress = 0f;
        currentImpactFrameOpacity = 0f;
        currentImpactFrameViewportCenter =
            new Vector2(0.5f, 0.5f);
        currentImpactFrameAspect = 1f;
        currentImpactFrameFieldScale = 0.05f;
        impactFrameCenterVisible = false;

        if (runtimeImpactFrameMaterial != null)
        {
            runtimeImpactFrameMaterial.SetFloat(
                ProgressProperty,
                0f);
            runtimeImpactFrameMaterial.SetFloat(
                OpacityProperty,
                0f);
            runtimeImpactFrameMaterial.SetVector(
                ImpactCenterProperty,
                new Vector4(0.5f, 0.5f, 0f, 0f));
            runtimeImpactFrameMaterial.SetFloat(
                ImpactAspectProperty,
                1f);
            runtimeImpactFrameMaterial.SetFloat(
                ImpactFieldScaleProperty,
                currentImpactFrameFieldScale);
        }
        if (impactFrameRenderer != null)
            impactFrameRenderer.enabled = false;
    }

    void PlayImpactDistortion(float currentTime)
    {
        PlayImpactDistortion(
            currentTime,
            impactDistortionDelay,
            impactDistortionDuration,
            impactDistortionMaximumRadius,
            impactDistortionRingWidth,
            impactDistortionStrength,
            false,
            lastImpactAnchorNormal);
    }

    public bool PlayRoarImpactDistortion(Vector3 worldPosition)
    {
        if (!Application.isPlaying ||
            !enableRoarImpactDistortion ||
            !HasVefectsImpactDistortionAssets)
        {
            return false;
        }

        if (!runtimeReady)
        {
            ResolveDependencies();
            EnsureRuntimeObjects();
        }
        if (!runtimeReady)
            return false;

        impactFrameWorldPosition = worldPosition;
        lastImpactFrameUsedSwordContact = false;
        Vector3 groundNormal = Vector3.up;
        Transform ownerRoot =
            playerController != null
                ? playerController.transform
                : transform.root;
        if (TryFindGroundHit(
                worldPosition,
                ownerRoot,
                out RaycastHit groundHit))
        {
            groundNormal = groundHit.normal;
        }
        PlayImpactDistortion(
            Time.unscaledTime,
            roarImpactDistortionDelay,
            roarImpactDistortionDuration,
            RoarImpactDistortionMaximumRadius,
            roarImpactDistortionRingWidth,
            roarImpactDistortionStrength,
            true,
            groundNormal);
        return impactDistortionPending || impactDistortionActive;
    }

    void PlayImpactDistortion(
        float currentTime,
        float delay,
        float duration,
        float maximumRadius,
        float ringWidth,
        float strength,
        bool isRoar,
        Vector3 groundNormal)
    {
        if (!HasVefectsImpactDistortionAssets)
            return;

        SyncImpactFrameCamera();
        UpdateImpactFrameViewportCenter();
        DarkKnightImpactDistortionRuntime.Clear(this);
        impactDistortionPulseCount++;
        if (isRoar)
            roarImpactDistortionPulseCount++;
        impactDistortionPulseStartTime = currentTime;
        impactDistortionSeed = Mathf.Repeat(
            impactDistortionPulseCount * 0.6180339f,
            1f);
        activeImpactDistortionDelay = Mathf.Max(0f, delay);
        activeImpactDistortionDuration = Mathf.Max(0.05f, duration);
        activeImpactDistortionMaximumRadius =
            Mathf.Max(0.1f, maximumRadius);
        activeImpactDistortionRingWidth =
            Mathf.Clamp(ringWidth, 0.01f, 0.4f);
        activeImpactDistortionStrength =
            Mathf.Clamp(strength, 0f, 0.15f);
        activeImpactDistortionIsRoar = isRoar;
        activeImpactDistortionGroundNormal =
            groundNormal.sqrMagnitude > 0.0001f
                ? groundNormal.normalized
                : Vector3.up;
        activeLinearCrevasseDistortion =
            !isRoar && enableLinearCrevasseDistortion;
        Vector3 linearForward = Vector3.ProjectOnPlane(
            lastSpawnForward,
            activeImpactDistortionGroundNormal);
        if (linearForward.sqrMagnitude <= 0.0001f &&
            playerController != null)
        {
            linearForward = Vector3.ProjectOnPlane(
                playerController.transform.forward,
                activeImpactDistortionGroundNormal);
        }
        activeLinearCrevasseForward =
            linearForward.sqrMagnitude > 0.0001f
                ? linearForward.normalized
                : Vector3.forward;
        activeLinearCrevasseLength =
            groundSlashVfx != null
                ? groundSlashVfx.TravelDistance
                : forwardLength;
        activeLinearCrevasseTravelDuration =
            groundSlashVfx != null
                ? groundSlashVfx.TravelDuration
                : linearCrevasseTravelDuration;
        currentImpactDistortionProgress = 0f;
        currentImpactDistortionOpacity = 0f;
        currentImpactDistortionMaximumScreenRadius = 0f;
        impactDistortionPending = true;
        impactDistortionActive = false;
    }

    void UpdateImpactDistortion(float currentTime)
    {
        if (!impactDistortionPending &&
            !impactDistortionActive)
        {
            return;
        }

        float age = Mathf.Max(
            0f,
            currentTime - impactDistortionPulseStartTime);
        float linearTravelDuration = Mathf.Max(
            0.05f,
            activeLinearCrevasseTravelDuration);
        float linearAge = Mathf.Max(
            0f,
            age - activeImpactDistortionDelay);
        float linearTotalDuration =
            linearTravelDuration +
            Mathf.Max(0.05f, linearCrevassePulseDuration);
        bool linearRunning =
            activeLinearCrevasseDistortion &&
            age >= activeImpactDistortionDelay &&
            linearAge < linearTotalDuration;
        float linearTimeline =
            linearAge / linearTravelDuration;
        float linearOpacity = linearRunning ? 1f : 0f;

        bool circularStarted =
            age >= activeImpactDistortionDelay;
        float progress = circularStarted
            ? Mathf.Clamp01(
                (age - activeImpactDistortionDelay) /
                Mathf.Max(activeImpactDistortionDuration, 0.001f))
            : 0f;
        bool circularRunning =
            circularStarted && progress < 1f;
        float circularOpacity = circularRunning ? 1f : 0f;
        if (!circularStarted && !linearRunning)
        {
            currentImpactDistortionProgress = 0f;
            currentImpactDistortionOpacity = 0f;
            impactDistortionPending = true;
            impactDistortionActive = false;
            DarkKnightImpactDistortionRuntime.Clear(this);
            return;
        }
        if (!circularRunning && !linearRunning)
        {
            StopImpactDistortion();
            return;
        }

        if (lastImpactFrameCamera == null ||
            impactFrameObject == null ||
            impactFrameObject.transform.parent !=
            lastImpactFrameCamera.transform)
        {
            SyncImpactFrameCamera();
        }
        UpdateImpactFrameViewportCenter();

        Camera camera = lastImpactFrameCamera;
        if (camera == null)
        {
            impactDistortionPending = false;
            impactDistortionActive = false;
            DarkKnightImpactDistortionRuntime.Clear(this);
            return;
        }

        Vector3 viewportPoint =
            camera.WorldToViewportPoint(
                impactFrameWorldPosition);
        float projectedHalfHeight = camera.orthographic
            ? camera.orthographicSize
            : viewportPoint.z * Mathf.Tan(
                camera.fieldOfView *
                0.5f *
                Mathf.Deg2Rad);
        float maximumScreenRadius =
            activeImpactDistortionMaximumRadius /
            Mathf.Max(2f * projectedHalfHeight, 0.001f);
        maximumScreenRadius = Mathf.Clamp(
            maximumScreenRadius,
            0.001f,
            2f);
        bool hasGroundProjection =
            TryBuildGroundProjectionAxes(
                camera,
                impactFrameWorldPosition,
                activeImpactDistortionGroundNormal,
                activeImpactDistortionMaximumRadius,
                out Vector2 groundAxisRight,
                out Vector2 groundAxisForward,
                out Vector3 groundWorldRight,
                out Vector3 groundWorldForward);
        Vector2 linearDirection = Vector2.up;
        if (hasGroundProjection &&
            activeLinearCrevasseDistortion)
        {
            linearDirection = new Vector2(
                Vector3.Dot(
                    activeLinearCrevasseForward,
                    groundWorldRight),
                Vector3.Dot(
                    activeLinearCrevasseForward,
                    groundWorldForward));
            if (linearDirection.sqrMagnitude > 0.0001f)
                linearDirection.Normalize();
            else
                linearDirection = Vector2.up;
        }
        float supportRadius = maximumScreenRadius;
        if (hasGroundProjection)
        {
            Vector2 aspectScale =
                new(currentImpactFrameAspect, 1f);
            supportRadius = Mathf.Max(
                Vector2.Scale(
                    groundAxisRight,
                    aspectScale).magnitude,
                Vector2.Scale(
                    groundAxisForward,
                    aspectScale).magnitude);
            if (activeLinearCrevasseDistortion)
            {
                float linearLengthRatio =
                    activeLinearCrevasseLength /
                    Mathf.Max(
                        activeImpactDistortionMaximumRadius,
                        0.1f);
                supportRadius *= Mathf.Max(
                    1f,
                    linearLengthRatio +
                    linearCrevasseSpreadDistance /
                    Mathf.Max(
                        activeImpactDistortionMaximumRadius,
                        0.1f));
            }
        }

        Vector2 closestViewportPoint = new(
            Mathf.Clamp01(currentImpactFrameViewportCenter.x),
            Mathf.Clamp01(currentImpactFrameViewportCenter.y));
        Vector2 supportDelta =
            currentImpactFrameViewportCenter -
            closestViewportPoint;
        Vector2 aspectSupportDelta = Vector2.Scale(
            supportDelta,
            new Vector2(currentImpactFrameAspect, 1f));
        bool visible =
            viewportPoint.z >= camera.nearClipPlane &&
            viewportPoint.z <= camera.farClipPlane &&
            IsFinite(supportRadius) &&
            aspectSupportDelta.sqrMagnitude <=
            supportRadius * supportRadius;

        currentImpactDistortionProgress = progress;
        currentImpactDistortionOpacity =
            Mathf.Max(
                circularRunning ? 1f - progress : 0f,
                linearOpacity);
        currentImpactDistortionMaximumScreenRadius =
            supportRadius;
        impactDistortionPending = false;
        impactDistortionActive = visible;
        if (!visible)
        {
            DarkKnightImpactDistortionRuntime.Clear(this);
            return;
        }

        DarkKnightImpactDistortionRuntime.Set(
            new DarkKnightImpactDistortionData
            {
                Owner = this,
                Camera = camera,
                Center = currentImpactFrameViewportCenter,
                Aspect = currentImpactFrameAspect,
                GroundAxisRight = groundAxisRight,
                GroundAxisForward = groundAxisForward,
                UseGroundProjection = hasGroundProjection,
                Progress = progress,
                Opacity = circularOpacity,
                MaximumRadius = maximumScreenRadius,
                RingWidth = activeImpactDistortionRingWidth,
                Strength = activeImpactDistortionStrength,
                RefractionHighlightColor =
                    refractionHighlightColor,
                RefractionHighlightStrength =
                    refractionHighlightStrength,
                LinearEnabled =
                    hasGroundProjection &&
                    activeLinearCrevasseDistortion,
                LinearDirection = linearDirection,
                LinearProgress = linearTimeline,
                LinearOpacity = linearOpacity,
                LinearLengthRatio =
                    activeLinearCrevasseLength /
                    Mathf.Max(
                        activeImpactDistortionMaximumRadius,
                        0.1f),
                LinearPulseSpacingRatio =
                    linearCrevassePulseSpacing /
                    Mathf.Max(
                        activeImpactDistortionMaximumRadius,
                        0.1f),
                LinearSpreadRatio =
                    linearCrevasseSpreadDistance /
                    Mathf.Max(
                        activeImpactDistortionMaximumRadius,
                        0.1f),
                LinearPulseHalfLengthRatio =
                    linearCrevassePulseHalfLength /
                    Mathf.Max(
                        activeImpactDistortionMaximumRadius,
                        0.1f),
                LinearShellWidthRatio =
                    linearCrevasseShellWidth /
                    Mathf.Max(
                        activeImpactDistortionMaximumRadius,
                        0.1f),
                LinearPulseDurationRatio =
                    linearCrevassePulseDuration /
                    linearTravelDuration,
                LinearStrength =
                    linearCrevasseDistortionStrength,
                Seed = impactDistortionSeed,
                BaseTexture =
                    vefectsDistortionBaseTexture,
                IntensityMask =
                    vefectsDistortionIntensityMask,
                NormalTexture =
                    vefectsDistortionNormalTexture,
                NoiseTexture =
                    vefectsDistortionNoiseTexture,
                OpacityMask =
                    vefectsDistortionOpacityMask
            });
    }

    static bool TryBuildGroundProjectionAxes(
        Camera camera,
        Vector3 center,
        Vector3 groundNormal,
        float worldRadius,
        out Vector2 rightAxis,
        out Vector2 forwardAxis,
        out Vector3 worldRight,
        out Vector3 worldForward)
    {
        rightAxis = Vector2.zero;
        forwardAxis = Vector2.zero;
        worldRight = Vector3.right;
        worldForward = Vector3.forward;
        if (camera == null ||
            worldRadius <= 0f ||
            groundNormal.sqrMagnitude <= 0.0001f)
        {
            return false;
        }

        groundNormal.Normalize();
        Vector3 groundRight = Vector3.ProjectOnPlane(
            camera.transform.right,
            groundNormal);
        if (groundRight.sqrMagnitude <= 0.0001f)
        {
            groundRight = Vector3.Cross(
                groundNormal,
                camera.transform.forward);
        }
        if (groundRight.sqrMagnitude <= 0.0001f)
            return false;
        groundRight.Normalize();

        Vector3 groundForward =
            Vector3.Cross(groundNormal, groundRight);
        if (groundForward.sqrMagnitude <= 0.0001f)
            return false;
        groundForward.Normalize();
        worldRight = groundRight;
        worldForward = groundForward;

        Vector3 rightPositive = camera.WorldToViewportPoint(
            center + groundRight * worldRadius);
        Vector3 rightNegative = camera.WorldToViewportPoint(
            center - groundRight * worldRadius);
        Vector3 forwardPositive = camera.WorldToViewportPoint(
            center + groundForward * worldRadius);
        Vector3 forwardNegative = camera.WorldToViewportPoint(
            center - groundForward * worldRadius);
        if (!IsUsableProjection(rightPositive, camera) ||
            !IsUsableProjection(rightNegative, camera) ||
            !IsUsableProjection(forwardPositive, camera) ||
            !IsUsableProjection(forwardNegative, camera))
        {
            return false;
        }

        rightAxis = new Vector2(
            rightPositive.x - rightNegative.x,
            rightPositive.y - rightNegative.y) * 0.5f;
        forwardAxis = new Vector2(
            forwardPositive.x - forwardNegative.x,
            forwardPositive.y - forwardNegative.y) * 0.5f;
        float determinant =
            rightAxis.x * forwardAxis.y -
            forwardAxis.x * rightAxis.y;
        return IsFinite(rightAxis.x) &&
               IsFinite(rightAxis.y) &&
               IsFinite(forwardAxis.x) &&
               IsFinite(forwardAxis.y) &&
               rightAxis.sqrMagnitude > 0.0000001f &&
               forwardAxis.sqrMagnitude > 0.0000001f &&
               Mathf.Abs(determinant) > 0.0000001f;
    }

    static bool IsUsableProjection(
        Vector3 viewportPoint,
        Camera camera)
    {
        return viewportPoint.z >= camera.nearClipPlane &&
               viewportPoint.z <= camera.farClipPlane &&
               IsFinite(viewportPoint.x) &&
               IsFinite(viewportPoint.y);
    }

    void StopImpactDistortion()
    {
        DarkKnightImpactDistortionRuntime.Clear(this);
        impactDistortionPending = false;
        impactDistortionActive = false;
        activeLinearCrevasseDistortion = false;
        currentImpactDistortionProgress = 0f;
        currentImpactDistortionOpacity = 0f;
        currentImpactDistortionMaximumScreenRadius = 0f;
    }

    void BuildRadialBoltMesh(
        ScorchInstance instance,
        int seed)
    {
        float angleStep = Mathf.PI * 2f / radialBoltCount;
        float atlasInset = 0.5f / 256f;

        for (int boltIndex = 0;
             boltIndex < radialBoltCount;
             boltIndex++)
        {
            float angleJitter =
                (Hash01(boltIndex, seed, 0) - 0.5f) *
                angleStep *
                0.68f;
            float angle = boltIndex * angleStep + angleJitter;
            Vector3 direction = new(
                Mathf.Sin(angle),
                0f,
                Mathf.Cos(angle));
            Vector3 tangent = new(
                direction.z,
                0f,
                -direction.x);

            float startRadius =
                Mathf.Lerp(
                    0.12f,
                    0.48f,
                    Hash01(boltIndex, seed, 1));
            float endRatio = Mathf.Lerp(
                radialBoltMinimumLengthRatio,
                1f,
                Hash01(boltIndex, seed, 2));
            float endRadius =
                shockwaveMaximumRadius * endRatio;
            float width = Mathf.Lerp(
                radialBoltMinimumWidth,
                radialBoltMaximumWidth,
                Hash01(boltIndex, seed, 3));
            float halfWidth = width * 0.5f;

            Vector3 nearCenter = direction * startRadius;
            Vector3 farCenter = direction * endRadius;
            int vertex = boltIndex * 4;
            float height = surfaceOffset * 1.5f;
            instance.RadialBoltVertices[vertex] =
                nearCenter - tangent * halfWidth +
                Vector3.up * height;
            instance.RadialBoltVertices[vertex + 1] =
                nearCenter + tangent * halfWidth +
                Vector3.up * height;
            instance.RadialBoltVertices[vertex + 2] =
                farCenter - tangent * halfWidth +
                Vector3.up * height;
            instance.RadialBoltVertices[vertex + 3] =
                farCenter + tangent * halfWidth +
                Vector3.up * height;

            for (int offset = 0; offset < 4; offset++)
                instance.RadialBoltNormals[vertex + offset] = Vector3.up;

            int atlasFrame =
                Mathf.FloorToInt(
                    Hash01(boltIndex, seed, 4) * 3.999f);
            float uMinimum =
                atlasFrame * 0.25f + atlasInset;
            float uMaximum =
                (atlasFrame + 1) * 0.25f - atlasInset;
            bool flipHorizontal =
                Hash01(boltIndex, seed, 5) > 0.5f;
            if (flipHorizontal)
                (uMinimum, uMaximum) = (uMaximum, uMinimum);
            bool flipLongitudinal =
                Hash01(boltIndex, seed, 6) > 0.5f;
            float nearV = flipLongitudinal ? 1f : 0f;
            float farV = flipLongitudinal ? 0f : 1f;
            instance.RadialBoltUvs[vertex] =
                new Vector2(uMinimum, nearV);
            instance.RadialBoltUvs[vertex + 1] =
                new Vector2(uMaximum, nearV);
            instance.RadialBoltUvs[vertex + 2] =
                new Vector2(uMinimum, farV);
            instance.RadialBoltUvs[vertex + 3] =
                new Vector2(uMaximum, farV);

            float nearReveal =
                startRadius / shockwaveMaximumRadius;
            float farReveal =
                endRadius / shockwaveMaximumRadius;
            instance.RadialBoltRevealUvs[vertex] =
                new Vector2(nearReveal, 0f);
            instance.RadialBoltRevealUvs[vertex + 1] =
                new Vector2(nearReveal, 0f);
            instance.RadialBoltRevealUvs[vertex + 2] =
                new Vector2(farReveal, 0f);
            instance.RadialBoltRevealUvs[vertex + 3] =
                new Vector2(farReveal, 0f);

            int triangle = boltIndex * 6;
            instance.RadialBoltIndices[triangle] = vertex;
            instance.RadialBoltIndices[triangle + 1] = vertex + 2;
            instance.RadialBoltIndices[triangle + 2] = vertex + 1;
            instance.RadialBoltIndices[triangle + 3] = vertex + 1;
            instance.RadialBoltIndices[triangle + 4] = vertex + 2;
            instance.RadialBoltIndices[triangle + 5] = vertex + 3;
        }

        instance.RadialBoltMesh.Clear(false);
        instance.RadialBoltMesh.vertices =
            instance.RadialBoltVertices;
        instance.RadialBoltMesh.normals =
            instance.RadialBoltNormals;
        instance.RadialBoltMesh.uv = instance.RadialBoltUvs;
        instance.RadialBoltMesh.uv2 =
            instance.RadialBoltRevealUvs;
        instance.RadialBoltMesh.triangles =
            instance.RadialBoltIndices;
        instance.RadialBoltMesh.RecalculateBounds();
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

    ScorchInstance GetAvailableInstance()
    {
        if (scorchInstances == null || scorchInstances.Length == 0)
            return null;

        ScorchInstance oldest = scorchInstances[0];
        foreach (ScorchInstance instance in scorchInstances)
        {
            if (!instance.Active)
                return instance;
            if (instance.SpawnTime < oldest.SpawnTime)
                oldest = instance;
        }

        DeactivateInstance(oldest);
        return oldest;
    }

    bool BuildGroundMesh(
        ScorchInstance instance,
        RaycastHit anchor,
        Vector3 forward,
        Transform ownerRoot,
        out int triangleCount)
    {
        triangleCount = 0;
        Quaternion rotation =
            Quaternion.LookRotation(forward, anchor.normal);
        instance.Transform.SetPositionAndRotation(
            anchor.point,
            rotation);
        instance.Transform.localScale = Vector3.one;

        Vector3 right = instance.Transform.right;
        float diameter = circularCrackRadius * 2f;
        int vertexIndex = 0;
        for (int row = 0; row < gridRows; row++)
        {
            float rowT = row / (float)(gridRows - 1);
            float forwardDistance =
                (rowT - 0.5f) * diameter;

            for (int column = 0;
                 column < gridColumns;
                 column++)
            {
                float columnT =
                    column / (float)(gridColumns - 1);
                float lateral =
                    (columnT - 0.5f) * diameter;
                float normalizedLateral =
                    (columnT - 0.5f) * 2f;
                float normalizedForward =
                    (rowT - 0.5f) * 2f;
                float normalizedRadius = Mathf.Sqrt(
                    normalizedLateral * normalizedLateral +
                    normalizedForward * normalizedForward);
                float craterHeight =
                    EvaluateCraterHeight(normalizedRadius);
                Vector3 probe =
                    anchor.point +
                    forward * forwardDistance +
                    right * lateral;
                if (TryFindGroundHit(
                        probe,
                        ownerRoot,
                        out RaycastHit groundHit))
                {
                    Vector3 worldPosition =
                        groundHit.point +
                        groundHit.normal *
                        (surfaceOffset + craterHeight);
                    instance.Vertices[vertexIndex] =
                        instance.Transform.InverseTransformPoint(
                            worldPosition);
                    instance.Normals[vertexIndex] =
                        instance.Transform.InverseTransformDirection(
                            groundHit.normal).normalized;
                    instance.WorldHeights[vertexIndex] =
                        worldPosition.y;
                    instance.ValidVertices[vertexIndex] = true;
                }
                else
                {
                    instance.Vertices[vertexIndex] =
                        new Vector3(lateral, 0f, forwardDistance);
                    instance.Normals[vertexIndex] = Vector3.up;
                    instance.WorldHeights[vertexIndex] =
                        float.PositiveInfinity;
                    instance.ValidVertices[vertexIndex] = false;
                }

                instance.Uvs[vertexIndex] =
                    new Vector2(columnT, rowT);
                vertexIndex++;
            }
        }

        int indexCount = 0;
        for (int row = 0; row < gridRows - 1; row++)
        {
            for (int column = 0;
                 column < gridColumns - 1;
                 column++)
            {
                int nearLeft = row * gridColumns + column;
                int nearRight = nearLeft + 1;
                int farLeft = nearLeft + gridColumns;
                int farRight = farLeft + 1;
                TryAddTriangle(
                    instance,
                    nearLeft,
                    farLeft,
                    nearRight,
                    ref indexCount);
                TryAddTriangle(
                    instance,
                    nearRight,
                    farLeft,
                    farRight,
                    ref indexCount);
            }
        }

        if (indexCount < 3)
            return false;

        instance.Mesh.Clear(false);
        instance.Mesh.vertices = instance.Vertices;
        instance.Mesh.normals = instance.Normals;
        instance.Mesh.uv = instance.Uvs;
        instance.Mesh.SetIndices(
            instance.Indices,
            0,
            indexCount,
            MeshTopology.Triangles,
            0,
            true);
        instance.Mesh.RecalculateNormals();
        instance.Mesh.RecalculateBounds();
        triangleCount = indexCount / 3;
        return true;
    }

    float EvaluateCraterHeight(float normalizedRadius)
    {
        float innerRimRadius = Mathf.Max(
            0f,
            craterRimRadiusRatio - craterRimHalfWidthRatio);
        float outerRimRadius = Mathf.Min(
            1f,
            craterRimRadiusRatio + craterRimHalfWidthRatio);
        float innerRise = Mathf.SmoothStep(
            0f,
            1f,
            Mathf.InverseLerp(
                innerRimRadius,
                craterRimRadiusRatio,
                normalizedRadius));
        float outerFall = 1f - Mathf.SmoothStep(
            0f,
            1f,
            Mathf.InverseLerp(
                craterRimRadiusRatio,
                outerRimRadius,
                normalizedRadius));
        float rim = innerRise * outerFall;
        float center = 1f - Mathf.SmoothStep(
            0f,
            1f,
            Mathf.InverseLerp(
                0f,
                Mathf.Max(innerRimRadius, 0.001f),
                normalizedRadius));
        return rim * craterRimHeight -
               center * craterCenterInset;
    }

    void TryAddTriangle(
        ScorchInstance instance,
        int first,
        int second,
        int third,
        ref int indexCount)
    {
        if (!instance.ValidVertices[first] ||
            !instance.ValidVertices[second] ||
            !instance.ValidVertices[third])
        {
            return;
        }

        float minimumHeight = Mathf.Min(
            instance.WorldHeights[first],
            instance.WorldHeights[second],
            instance.WorldHeights[third]);
        float maximumHeight = Mathf.Max(
            instance.WorldHeights[first],
            instance.WorldHeights[second],
            instance.WorldHeights[third]);
        if (maximumHeight - minimumHeight >
            maximumTriangleHeightDelta)
        {
            return;
        }

        instance.Indices[indexCount++] = first;
        instance.Indices[indexCount++] = second;
        instance.Indices[indexCount++] = third;
    }

    bool TryFindGroundHit(
        Vector3 probe,
        Transform ownerRoot,
        out RaycastHit bestHit)
    {
        Vector3 origin = probe + Vector3.up * raycastHeight;
        int hitCount = Physics.RaycastNonAlloc(
            origin,
            Vector3.down,
            raycastHits,
            raycastDistance,
            groundLayers,
            QueryTriggerInteraction.Ignore);
        float bestDistance = float.PositiveInfinity;
        bestHit = default;
        bool found = false;

        for (int index = 0; index < hitCount; index++)
        {
            RaycastHit candidate = raycastHits[index];
            if (candidate.collider == null)
                continue;
            Transform candidateTransform =
                candidate.collider.transform;
            if (ownerRoot != null &&
                (candidateTransform == ownerRoot ||
                 candidateTransform.IsChildOf(ownerRoot)))
            {
                continue;
            }
            if (Vector3.Angle(candidate.normal, Vector3.up) >
                maximumGroundSlope)
            {
                continue;
            }
            if (candidate.distance >= bestDistance)
                continue;

            bestDistance = candidate.distance;
            bestHit = candidate;
            found = true;
        }

        return found;
    }

    void UpdateScorchInstances(float currentTime)
    {
        if (scorchInstances == null)
            return;

        float lifetime =
            growthDuration +
            scorchHoldDuration +
            fadeDuration;
        foreach (ScorchInstance instance in scorchInstances)
        {
            if (!instance.Active)
                continue;

            float age = Mathf.Max(0f, currentTime - instance.SpawnTime);
            if (age >= lifetime)
            {
                DeactivateInstance(instance);
                continue;
            }

            ApplyInstanceProperties(instance, age);
            UpdateShockwaveInstance(instance, age);
            UpdateImpactDebris(instance, age);
        }
    }

    void UpdateShockwaveInstance(
        ScorchInstance instance,
        float age)
    {
        if (!instance.ShockwaveActive)
            return;

        float lifetime =
            shockwaveGrowthDuration +
            shockwaveHoldDuration +
            shockwaveFadeDuration;
        if (age >= lifetime)
        {
            DeactivateShockwave(instance);
            return;
        }

        ApplyShockwaveProperties(instance, age);
    }

    void ApplyShockwaveProperties(
        ScorchInstance instance,
        float age)
    {
        float growthT = Mathf.Clamp01(
            age / Mathf.Max(shockwaveGrowthDuration, 0.001f));
        float easedGrowth =
            1f - Mathf.Pow(1f - growthT, 3f);
        float radius = Mathf.Lerp(
            shockwaveRadius,
            shockwaveMaximumRadius,
            easedGrowth);
        float height = Mathf.Lerp(
            shockwaveStartHeight,
            shockwaveEndHeight,
            easedGrowth);
        ApplyShockwaveTransform(
            instance.ShockwaveTransform,
            radius,
            height);

        float fadeStart =
            shockwaveGrowthDuration + shockwaveHoldDuration;
        float opacity = 1f - Mathf.SmoothStep(
            0f,
            1f,
            Mathf.InverseLerp(
                fadeStart,
                fadeStart + shockwaveFadeDuration,
                age));
        float reveal = Mathf.SmoothStep(
            0f,
            1f,
            Mathf.Clamp01(growthT * 1.08f));
        int frame =
            Mathf.FloorToInt(instance.RadialSeed * 3.999f);

        instance.ShockwaveProperties.Clear();
        instance.ShockwaveProperties.SetFloat(
            RevealProperty,
            reveal);
        instance.ShockwaveProperties.SetFloat(
            OpacityProperty,
            opacity);
        instance.ShockwaveProperties.SetFloat(
            AtlasFrameProperty,
            frame);
        instance.ShockwaveProperties.SetFloat(
            SeedProperty,
            instance.RadialSeed);
        instance.ShockwaveRenderer.SetPropertyBlock(
            instance.ShockwaveProperties);

        float boltFlicker =
            0.84f +
            0.16f *
            Mathf.Sin(age * 92f + instance.RadialSeed * 17f);
        instance.RadialBoltProperties.Clear();
        instance.RadialBoltProperties.SetFloat(
            RevealProperty,
            reveal);
        instance.RadialBoltProperties.SetFloat(
            OpacityProperty,
            opacity * boltFlicker);
        instance.RadialBoltProperties.SetFloat(
            SeedProperty,
            instance.RadialSeed);
        instance.RadialBoltRenderer.SetPropertyBlock(
            instance.RadialBoltProperties);

        if (lastShockwaveTransform == instance.ShockwaveTransform)
        {
            currentShockwaveRadius = radius;
            currentShockwaveOpacity = opacity;
        }
    }

    void ApplyShockwaveTransform(
        Transform shockwaveTransform,
        float radius,
        float height)
    {
        Bounds bounds = vefectsShockwaveMesh.bounds;
        float horizontalRadius = Mathf.Max(
            Mathf.Abs(bounds.min.x),
            Mathf.Abs(bounds.max.x),
            Mathf.Abs(bounds.min.z),
            Mathf.Abs(bounds.max.z),
            0.001f);
        float verticalSize = Mathf.Max(bounds.size.y, 0.001f);
        float horizontalScale = radius / horizontalRadius;
        float verticalScale = height / verticalSize;

        shockwaveTransform.localRotation = Quaternion.identity;
        shockwaveTransform.localScale = new Vector3(
            horizontalScale,
            verticalScale,
            horizontalScale);
        shockwaveTransform.localPosition = new Vector3(
            -bounds.center.x * horizontalScale,
            surfaceOffset - bounds.min.y * verticalScale,
            -bounds.center.z * horizontalScale);
    }

    void DeactivateShockwave(ScorchInstance instance)
    {
        instance.ShockwaveActive = false;
        if (instance.ShockwaveRenderer != null)
            instance.ShockwaveRenderer.enabled = false;
        if (instance.RadialBoltRenderer != null)
            instance.RadialBoltRenderer.enabled = false;
        if (instance.ShockwaveObject != null)
            instance.ShockwaveObject.SetActive(false);
        if (instance.RadialBoltObject != null)
            instance.RadialBoltObject.SetActive(false);

        if (lastShockwaveTransform == instance.ShockwaveTransform)
        {
            currentShockwaveRadius = 0f;
            currentShockwaveOpacity = 0f;
        }
    }

    void ApplyInstanceProperties(
        ScorchInstance instance,
        float age)
    {
        float progress = Mathf.Clamp01(
            age / Mathf.Max(growthDuration, 0.001f));
        float fadeStart = growthDuration + scorchHoldDuration;
        float opacity = 1f - Mathf.SmoothStep(
            0f,
            1f,
            Mathf.InverseLerp(
                fadeStart,
                fadeStart + fadeDuration,
                age));

        instance.Properties.Clear();
        instance.Properties.SetFloat(ProgressProperty, progress);
        instance.Properties.SetFloat(HotFadeProperty, 1f);
        instance.Properties.SetFloat(OpacityProperty, opacity);
        instance.Properties.SetVector(
            NoiseOffsetProperty,
            new Vector4(
                instance.NoiseOffset.x,
                instance.NoiseOffset.y,
                0f,
                0f));
        instance.Renderer.SetPropertyBlock(instance.Properties);
    }

    void DeactivateInstance(ScorchInstance instance)
    {
        if (instance == null)
            return;

        DeactivateShockwave(instance);
        if (instance.DebrisParticles != null)
        {
            instance.DebrisParticles.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        instance.Active = false;
        instance.DebrisEmittedCount = 0;
        if (instance.Renderer != null)
            instance.Renderer.enabled = false;
        if (instance.GameObject != null)
            instance.GameObject.SetActive(false);
    }

    void ResetAttackTracking()
    {
        wasSkillAttacking = false;
        impactTriggered = false;
        radialSmokePending = false;
        previousAttackIndex = -1;
        previousAttackNormalizedTime = 0f;
        previousAttackElapsedTime = 0f;
    }

    void DestroyRuntimeObjects()
    {
        runtimeReady = false;
        ResetAttackTracking();
        StopImpactScreenPulse();
        StopImpactFrame();
        StopImpactDistortion();
        if (scorchInstances != null)
        {
            foreach (ScorchInstance instance in scorchInstances)
            {
                if (instance == null)
                    continue;

                DestroyRuntimeObject(instance.Mesh);
                instance.Mesh = null;
                DestroyRuntimeObject(instance.RadialBoltMesh);
                instance.RadialBoltMesh = null;
            }
        }
        scorchInstances = null;

        if (impactBloomVolume != null)
            impactBloomVolume.profile = null;
        if (impactVolumeProfile != null)
        {
            foreach (VolumeComponent component
                     in impactVolumeProfile.components)
            {
                DestroyRuntimeObject(component);
            }
            impactVolumeProfile.components.Clear();
            DestroyRuntimeObject(impactVolumeProfile);
        }
        impactVolumeProfile = null;
        impactBloom = null;
        impactColorAdjustments = null;
        impactChromaticAberrationOverride = null;
        impactVignetteOverride = null;
        impactBloomVolume = null;
        impactFlashCanvas = null;
        impactFlashImage = null;

        if (impactFrameRenderer != null)
            impactFrameRenderer.sharedMaterial = null;
        if (impactFrameObject != null)
            DestroyRuntimeObject(impactFrameObject);
        impactFrameObject = null;
        impactFrameRenderer = null;
        lastImpactFrameCamera = null;
        DestroyRuntimeObject(impactFrameMesh);
        impactFrameMesh = null;

        if (runtimeRoot != null)
        {
            DestroyRuntimeObject(runtimeRoot.gameObject);
            runtimeRoot = null;
        }
        DestroyRuntimeObject(runtimeMaterial);
        runtimeMaterial = null;
        DestroyRuntimeObject(runtimeShockwaveMaterial);
        runtimeShockwaveMaterial = null;
        DestroyRuntimeObject(runtimeRadialBoltMaterial);
        runtimeRadialBoltMaterial = null;
        DestroyRuntimeObject(runtimeImpactFrameMaterial);
        runtimeImpactFrameMaterial = null;
        DestroyRuntimeObject(runtimeDebrisMaterial);
        runtimeDebrisMaterial = null;
        DestroyRuntimeObject(runtimeDebrisMesh);
        runtimeDebrisMesh = null;
        lastSpawnTransform = null;
        lastSpawnMesh = null;
        lastShockwaveTransform = null;
        lastShockwaveMesh = null;
        currentShockwaveRadius = 0f;
        currentShockwaveOpacity = 0f;
        impactFrameWorldPosition = Vector3.zero;
        lastImpactFrameUsedSwordContact = false;
        lastSpawnVertexCount = 0;
        lastSpawnTriangleCount = 0;
    }

    static bool IsFinite(float value)
    {
        return !float.IsNaN(value) &&
               !float.IsInfinity(value);
    }

    static void DestroyRuntimeObject(Object target)
    {
        if (target == null)
            return;

        if (Application.isPlaying)
            Destroy(target);
        else
            DestroyImmediate(target);
    }
}
