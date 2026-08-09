using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Keeps the Monk's Lightning element readable with short, independently
/// flickering atlas arcs that follow animated body-bone links. The existing
/// sprite emitter remains dedicated to the Lightning left-click slash.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(523)]
[AddComponentMenu("NAN2026/VFX/Monk Element Lightning Aura")]
public sealed class MonkElementLightningAuraVfx : MonoBehaviour
{
    [Header("Source")]
    [SerializeField] Texture2D lightningAtlas;

    [Header("Lightning")]
    [SerializeField, ColorUsage(true, true)]
    Color tint = Color.cyan;
    [SerializeField, Range(0f, 8f)] float auraIntensity = 5.8f;
    [SerializeField, ColorUsage(true, true)]
    Color lightningSlashTint = new(0.08f, 0.82f, 1f, 0.4f);
    [SerializeField, ColorUsage(true, true)]
    Color lightningSlashSpriteTint = new(0.08f, 0.82f, 1f, 0.4f);
    [SerializeField, Range(0f, 1f)] float whiteCoreStrength = 0.82f;
    [SerializeField, Min(0f)] float fadeInDuration = 0.12f;

    [Header("Body Arc Pool")]
    [SerializeField, Range(4, 12)] int bodyArcPoolSize = 12;
    [SerializeField, Range(1, 12)] int minimumActiveBodyArcs = 10;
    [SerializeField, Range(1, 12)] int maximumActiveBodyArcs = 12;
    [SerializeField, Min(0.01f)] float minimumBurstInterval = 0.025f;
    [SerializeField, Min(0.01f)] float maximumBurstInterval = 0.055f;
    [SerializeField, Range(0f, 1f)]
    float additionalBurstChance = 0.55f;

    [Header("Body Arc Shape")]
    [SerializeField, Min(0f)] float anchorJitter = 0.035f;
    [SerializeField, Min(0f)] float cameraFacingOffset = 0.19f;
    [SerializeField, Min(0.01f)] float minimumLifetime = 0.16f;
    [SerializeField, Min(0.01f)] float maximumLifetime = 0.38f;
    [SerializeField, Min(0.005f)] float minimumBodyArcWidth = 0.025f;
    [SerializeField, Min(0.005f)] float maximumBodyArcWidth = 0.045f;
    [SerializeField, Range(0.05f, 0.6f)] float bodyArcNoiseScale = 0.42f;
    [SerializeField, Min(0.01f)] float minimumNoiseInterval = 0.096f;
    [SerializeField, Min(0.01f)] float maximumNoiseInterval = 0.208f;

    [Header("Lightning Slash")]
    [SerializeField, Range(0f, 8f)] float slashLightningIntensity = 2f;
    [SerializeField, Range(1, 4)] int slashParticlesPerSample = 3;
    [SerializeField, Min(1)] int maximumSlashParticles = 48;
    [SerializeField, Min(0.01f)] float minimumSlashLifetime = 0.08f;
    [SerializeField, Min(0.01f)] float maximumSlashLifetime = 0.16f;
    [SerializeField, Min(0.01f)] float minimumSlashSize = 0.2f;
    [SerializeField, Min(0.01f)] float maximumSlashSize = 0.34f;
    [SerializeField, Range(0f, 0.75f)]
    float slashUpperBandMinimumInset = 0.16f;
    [SerializeField, Range(0f, 0.75f)]
    float slashUpperBandMaximumInset = 0.52f;
    [SerializeField, Range(1f, 4f)] float slashUpperBandBiasPower = 2f;

    const string LegacyEffectObjectName = "VFX_MonkCyanLightningAura";
    const string BodyArcRootName = "VFX_MonkCyanBodyArcs";
    const string SlashEffectObjectName = "VFX_MonkCyanLightningSlash";
    const string BodyArcShaderResourcePath =
        "VFX/ChainLightning/ChainLightningAdditive";
    const string BodyArcTextureResourcePath =
        "VFX/ChainLightning/Textures/T_ChainLightningAtlas";
    const int BodyArcAtlasRows = 4;
    const int BodyArcPointCount = 9;

    static readonly int MainTextureId = Shader.PropertyToID("_MainTex");
    static readonly int TintId = Shader.PropertyToID("_Tint");
    static readonly int AtlasStId = Shader.PropertyToID("_AtlasST");
    static readonly int OpacityId = Shader.PropertyToID("_Opacity");
    static readonly int ZTestId = Shader.PropertyToID("_ZTest");

    static readonly string[] FallbackBodyBoneNames =
    {
        "mixamorig:Hips",
        "mixamorig:Spine",
        "mixamorig:Spine1",
        "mixamorig:Spine2",
        "mixamorig:Neck",
        "mixamorig:Head",
        "mixamorig:LeftShoulder",
        "mixamorig:RightShoulder",
        "mixamorig:LeftArm",
        "mixamorig:RightArm",
        "mixamorig:LeftForeArm",
        "mixamorig:RightForeArm",
        "mixamorig:LeftHand",
        "mixamorig:RightHand",
        "mixamorig:LeftUpLeg",
        "mixamorig:RightUpLeg",
        "mixamorig:LeftLeg",
        "mixamorig:RightLeg",
        "mixamorig:LeftFoot",
        "mixamorig:RightFoot",
        "mixamorig:LeftToeBase",
        "mixamorig:RightToeBase",
    };

    static readonly string[,] FallbackBodyBoneLinks =
    {
        { "mixamorig:Hips", "mixamorig:Spine" },
        { "mixamorig:Spine", "mixamorig:Spine1" },
        { "mixamorig:Spine1", "mixamorig:Spine2" },
        { "mixamorig:Spine2", "mixamorig:Neck" },
        { "mixamorig:Neck", "mixamorig:Head" },
        { "mixamorig:Spine2", "mixamorig:LeftShoulder" },
        { "mixamorig:LeftShoulder", "mixamorig:LeftArm" },
        { "mixamorig:LeftArm", "mixamorig:LeftForeArm" },
        { "mixamorig:LeftForeArm", "mixamorig:LeftHand" },
        { "mixamorig:Spine2", "mixamorig:RightShoulder" },
        { "mixamorig:RightShoulder", "mixamorig:RightArm" },
        { "mixamorig:RightArm", "mixamorig:RightForeArm" },
        { "mixamorig:RightForeArm", "mixamorig:RightHand" },
        { "mixamorig:Hips", "mixamorig:LeftUpLeg" },
        { "mixamorig:LeftUpLeg", "mixamorig:LeftLeg" },
        { "mixamorig:LeftLeg", "mixamorig:LeftFoot" },
        { "mixamorig:LeftFoot", "mixamorig:LeftToeBase" },
        { "mixamorig:Hips", "mixamorig:RightUpLeg" },
        { "mixamorig:RightUpLeg", "mixamorig:RightLeg" },
        { "mixamorig:RightLeg", "mixamorig:RightFoot" },
        { "mixamorig:RightFoot", "mixamorig:RightToeBase" },
    };

    sealed class BodyBoneLink
    {
        public Transform Start;
        public Transform End;
        public bool Dramatic;
    }

    sealed class BodyArcLayer
    {
        public LineRenderer Renderer;
        public MaterialPropertyBlock Properties;
        public float BaseWidthScale;
        public float BaseOpacity;
        public int AtlasRowOffset;
    }

    sealed class BodyArcState
    {
        public Transform Root;
        public BodyBoneLink Link;
        public readonly Vector3[] Path = new Vector3[BodyArcPointCount];
        public readonly float[] LateralNoise =
            new float[BodyArcPointCount];
        public readonly float[] DepthNoise =
            new float[BodyArcPointCount];
        public readonly float[] WidthFactors = new float[BodyArcPointCount];
        public readonly List<BodyArcLayer> Layers = new();
        public readonly AnimationCurve WidthCurve = new();
        public Vector3 StartOffset;
        public Vector3 EndOffset;
        public float SpawnedAt;
        public float Lifetime;
        public float Width;
        public float NoiseInterval;
        public float NextNoiseAt;
        public float ArchAmplitude;
        public float SpatialFreedom;
        public float FlickerPhase;
        public float FlickerSpeed;
        public float Brightness;
        public int BaseSeed;
        public int NoiseGeneration;
        public bool Active;
    }

    static bool bodyArcAssetsLoadAttempted;
    static Shader bodyArcShader;
    static Texture2D bodyArcTexture;
    static Material sharedBodyArcMaterial;

    MonkElementSelection elementSelection;
    DarkKnightDarkSlashVfx slashVfx;
    Animator characterAnimator;
    Camera targetCamera;
    Transform bodyArcRoot;
    GameObject slashEffectObject;
    RedLightningSpriteEmitter slashEmitter;
    readonly List<Transform> bodyBones = new();
    readonly List<BodyBoneLink> bodyBoneLinks = new();
    readonly List<BodyArcState> bodyArcs = new();
    float activatedAt;
    float nextBurstTime;
    float currentVisibility;
    bool auraActive;
    bool subscribed;
    int lastObservedSlashSampleSerial = -1;

    public Texture2D LightningAtlas => lightningAtlas;
    public Color Tint => tint;
    public float AuraIntensity => auraIntensity;
    public Color LightningSlashTint => lightningSlashTint;
    public Color LightningSlashSpriteTint => lightningSlashSpriteTint;
    public Color CurrentSlashTint => slashVfx != null
        ? slashVfx.RibbonTint
        : Color.white;
    public float SlashLightningIntensity => slashLightningIntensity;
    public int SlashParticlesPerSample => slashParticlesPerSample;
    public int MaximumSlashParticles => maximumSlashParticles;
    public float SlashUpperBandMinimumInset => slashUpperBandMinimumInset;
    public float SlashUpperBandMaximumInset => slashUpperBandMaximumInset;
    public float SlashUpperBandBiasPower => slashUpperBandBiasPower;
    public bool HasSlashLightningEmitter => slashEmitter != null;
    public bool UsesWorldSpaceSlashParticles =>
        slashEmitter != null &&
        slashEmitter.SimulationSpace ==
            ParticleSystemSimulationSpace.World &&
        slashEmitter.ParticleSystem != null &&
        slashEmitter.ParticleSystem.main.simulationSpace ==
            ParticleSystemSimulationSpace.World;
    public int LiveSlashParticleCount =>
        slashEmitter != null && slashEmitter.ParticleSystem != null
            ? slashEmitter.ParticleSystem.particleCount
            : 0;
    public int SlashParticleEmissionCount { get; private set; }
    public int SlashTrajectoryAlignedEmissionCount { get; private set; }
    public int SlashRibbonTopEdgeEmissionCount { get; private set; }
    public int SecondSlashRibbonTopEdgeEmissionCount { get; private set; }
    public Vector3 LastSlashTrajectoryDirection { get; private set; }
    public float LastSlashParticleRotationDegrees { get; private set; }
    public bool IsAuraActive => auraActive;
    public float CurrentVisibility => currentVisibility;
    public int ActivationCount { get; private set; }
    public int BodyArcPoolCount => bodyArcs.Count;
    public int BodyBoneLinkCount => bodyBoneLinks.Count;
    public int ActiveBodyArcCount => CountActiveBodyArcs();
    // Retained for the existing play-mode validator: body links are the new
    // candidate emitter locations, while BodyArcPoolCount reports the pool.
    public int BodyEmitterCount => BodyBoneLinkCount;
    public float MinimumBodyEmitterWorldScale =>
        GetBodyArcWorldScaleRange().x;
    public float MaximumBodyEmitterWorldScale =>
        GetBodyArcWorldScaleRange().y;
    public bool IsRuntimeReady =>
        elementSelection != null &&
        slashVfx != null &&
        characterAnimator != null &&
        lightningAtlas != null &&
        bodyArcTexture != null &&
        sharedBodyArcMaterial != null &&
        bodyBoneLinks.Count > 0 &&
        bodyArcs.Count > 0 &&
        slashEmitter != null;
    public int LiveParticleCount => ActiveBodyArcCount;

    public void Configure(
        Texture2D atlas,
        Color auraTint,
        float intensity,
        Color slashTint)
    {
        lightningAtlas = atlas;
        tint = auraTint;
        auraIntensity = Mathf.Max(0f, intensity);
        lightningSlashTint = slashTint;
        lightningSlashSpriteTint = slashTint;

        if (Application.isPlaying)
        {
            ReconfigureBodyArcColors();
            CreateSlashEmitter();
            ApplySelectedElement();
        }
    }

    public void ConfigureSlashLightning(
        float intensity,
        int particlesPerSample,
        int particleLimit,
        float lifetimeMinimum,
        float lifetimeMaximum,
        float sizeMinimum,
        float sizeMaximum,
        float upperBandMinimumInset,
        float upperBandMaximumInset,
        float upperBandBiasPower)
    {
        slashLightningIntensity = Mathf.Max(0f, intensity);
        slashParticlesPerSample = Mathf.Clamp(particlesPerSample, 1, 4);
        maximumSlashParticles = Mathf.Max(1, particleLimit);
        minimumSlashLifetime = Mathf.Max(0.01f, lifetimeMinimum);
        maximumSlashLifetime = Mathf.Max(
            minimumSlashLifetime,
            lifetimeMaximum);
        minimumSlashSize = Mathf.Max(0.01f, sizeMinimum);
        maximumSlashSize = Mathf.Max(minimumSlashSize, sizeMaximum);
        slashUpperBandMinimumInset = Mathf.Clamp(
            upperBandMinimumInset,
            0f,
            0.75f);
        slashUpperBandMaximumInset = Mathf.Clamp(
            upperBandMaximumInset,
            slashUpperBandMinimumInset,
            0.75f);
        slashUpperBandBiasPower = Mathf.Clamp(
            upperBandBiasPower,
            1f,
            4f);

        if (Application.isPlaying)
            CreateSlashEmitter();
    }

    void Awake()
    {
        ResolveReferences();
        CreateEffects();
    }

    void OnEnable()
    {
        ResolveReferences();
        Subscribe();
        CreateEffects();
        ApplySelectedElement();
    }

    void OnDisable()
    {
        ApplySlashTint(MonkElement.None);
        Unsubscribe();
        Deactivate(true);
    }

    void Update()
    {
        if (!subscribed)
        {
            ResolveReferences();
            Subscribe();
        }

        if (!auraActive)
            return;

        currentVisibility = fadeInDuration <= 0f
            ? 1f
            : Mathf.SmoothStep(
                0f,
                1f,
                Mathf.Clamp01(
                    (Time.time - activatedAt) / fadeInDuration));
    }

    void LateUpdate()
    {
        if (!auraActive)
            return;

        UpdateBodyArcs(currentVisibility);
        UpdateSlashLightning();
    }

    void OnValidate()
    {
        auraIntensity = Mathf.Max(0f, auraIntensity);
        whiteCoreStrength = Mathf.Clamp01(whiteCoreStrength);
        fadeInDuration = Mathf.Max(0f, fadeInDuration);
        bodyArcPoolSize = Mathf.Clamp(bodyArcPoolSize, 4, 12);
        minimumActiveBodyArcs = Mathf.Clamp(
            minimumActiveBodyArcs,
            1,
            bodyArcPoolSize);
        maximumActiveBodyArcs = Mathf.Clamp(
            maximumActiveBodyArcs,
            minimumActiveBodyArcs,
            bodyArcPoolSize);
        minimumBurstInterval = Mathf.Max(0.01f, minimumBurstInterval);
        maximumBurstInterval = Mathf.Max(
            minimumBurstInterval,
            maximumBurstInterval);
        minimumLifetime = Mathf.Max(0.01f, minimumLifetime);
        maximumLifetime = Mathf.Max(minimumLifetime, maximumLifetime);
        minimumBodyArcWidth = Mathf.Max(0.005f, minimumBodyArcWidth);
        maximumBodyArcWidth = Mathf.Max(
            minimumBodyArcWidth,
            maximumBodyArcWidth);
        bodyArcNoiseScale = Mathf.Clamp(bodyArcNoiseScale, 0.05f, 0.6f);
        minimumNoiseInterval = Mathf.Max(0.01f, minimumNoiseInterval);
        maximumNoiseInterval = Mathf.Max(
            minimumNoiseInterval,
            maximumNoiseInterval);
        slashLightningIntensity = Mathf.Max(0f, slashLightningIntensity);
        slashParticlesPerSample = Mathf.Clamp(slashParticlesPerSample, 1, 4);
        maximumSlashParticles = Mathf.Max(1, maximumSlashParticles);
        minimumSlashLifetime = Mathf.Max(0.01f, minimumSlashLifetime);
        maximumSlashLifetime = Mathf.Max(
            minimumSlashLifetime,
            maximumSlashLifetime);
        minimumSlashSize = Mathf.Max(0.01f, minimumSlashSize);
        maximumSlashSize = Mathf.Max(minimumSlashSize, maximumSlashSize);
        slashUpperBandMinimumInset = Mathf.Clamp(
            slashUpperBandMinimumInset,
            0f,
            0.75f);
        slashUpperBandMaximumInset = Mathf.Clamp(
            slashUpperBandMaximumInset,
            slashUpperBandMinimumInset,
            0.75f);
        slashUpperBandBiasPower = Mathf.Clamp(
            slashUpperBandBiasPower,
            1f,
            4f);
    }

    void ResolveReferences()
    {
        if (elementSelection == null)
            elementSelection = GetComponent<MonkElementSelection>();
        if (slashVfx == null)
            slashVfx = GetComponent<DarkKnightDarkSlashVfx>();
        if (characterAnimator == null)
            characterAnimator = GetComponentInChildren<Animator>();
        if (targetCamera == null)
            targetCamera = Camera.main;
        if (bodyBones.Count == 0)
            CollectBodyBones();
        if (bodyBoneLinks.Count == 0)
            CollectBodyBoneLinks();
    }

    void CollectBodyBones()
    {
        if (characterAnimator == null)
            return;

        if (characterAnimator.isHuman)
        {
            AddBodyBone(HumanBodyBones.Hips);
            AddBodyBone(HumanBodyBones.Spine);
            AddBodyBone(HumanBodyBones.Chest);
            AddBodyBone(HumanBodyBones.UpperChest);
            AddBodyBone(HumanBodyBones.Neck);
            AddBodyBone(HumanBodyBones.Head);
            AddBodyBone(HumanBodyBones.LeftShoulder);
            AddBodyBone(HumanBodyBones.RightShoulder);
            AddBodyBone(HumanBodyBones.LeftUpperArm);
            AddBodyBone(HumanBodyBones.RightUpperArm);
            AddBodyBone(HumanBodyBones.LeftLowerArm);
            AddBodyBone(HumanBodyBones.RightLowerArm);
            AddBodyBone(HumanBodyBones.LeftHand);
            AddBodyBone(HumanBodyBones.RightHand);
            AddBodyBone(HumanBodyBones.LeftUpperLeg);
            AddBodyBone(HumanBodyBones.RightUpperLeg);
            AddBodyBone(HumanBodyBones.LeftLowerLeg);
            AddBodyBone(HumanBodyBones.RightLowerLeg);
            AddBodyBone(HumanBodyBones.LeftFoot);
            AddBodyBone(HumanBodyBones.RightFoot);
            AddBodyBone(HumanBodyBones.LeftToes);
            AddBodyBone(HumanBodyBones.RightToes);
        }

        for (int index = 0; index < FallbackBodyBoneNames.Length; index++)
            AddBodyBone(FallbackBodyBoneNames[index]);
    }

    void CollectBodyBoneLinks()
    {
        if (characterAnimator == null)
            return;

        if (characterAnimator.isHuman)
        {
            AddBodyBoneLink(HumanBodyBones.Hips, HumanBodyBones.Spine);
            AddBodyBoneLink(HumanBodyBones.Spine, HumanBodyBones.Chest);
            AddBodyBoneLink(HumanBodyBones.Chest, HumanBodyBones.UpperChest);
            AddBodyBoneLink(HumanBodyBones.UpperChest, HumanBodyBones.Neck);
            AddBodyBoneLink(HumanBodyBones.Neck, HumanBodyBones.Head);
            AddBodyBoneLink(
                HumanBodyBones.UpperChest,
                HumanBodyBones.LeftShoulder);
            AddBodyBoneLink(
                HumanBodyBones.LeftShoulder,
                HumanBodyBones.LeftUpperArm);
            AddBodyBoneLink(
                HumanBodyBones.LeftUpperArm,
                HumanBodyBones.LeftLowerArm);
            AddBodyBoneLink(
                HumanBodyBones.LeftLowerArm,
                HumanBodyBones.LeftHand);
            AddBodyBoneLink(
                HumanBodyBones.UpperChest,
                HumanBodyBones.RightShoulder);
            AddBodyBoneLink(
                HumanBodyBones.RightShoulder,
                HumanBodyBones.RightUpperArm);
            AddBodyBoneLink(
                HumanBodyBones.RightUpperArm,
                HumanBodyBones.RightLowerArm);
            AddBodyBoneLink(
                HumanBodyBones.RightLowerArm,
                HumanBodyBones.RightHand);
            AddBodyBoneLink(
                HumanBodyBones.Hips,
                HumanBodyBones.LeftUpperLeg);
            AddBodyBoneLink(
                HumanBodyBones.LeftUpperLeg,
                HumanBodyBones.LeftLowerLeg);
            AddBodyBoneLink(
                HumanBodyBones.LeftLowerLeg,
                HumanBodyBones.LeftFoot);
            AddBodyBoneLink(
                HumanBodyBones.LeftFoot,
                HumanBodyBones.LeftToes);
            AddBodyBoneLink(
                HumanBodyBones.Hips,
                HumanBodyBones.RightUpperLeg);
            AddBodyBoneLink(
                HumanBodyBones.RightUpperLeg,
                HumanBodyBones.RightLowerLeg);
            AddBodyBoneLink(
                HumanBodyBones.RightLowerLeg,
                HumanBodyBones.RightFoot);
            AddBodyBoneLink(
                HumanBodyBones.RightFoot,
                HumanBodyBones.RightToes);

            AddBodyBoneLink(
                HumanBodyBones.LeftShoulder,
                HumanBodyBones.RightShoulder,
                true);
            AddBodyBoneLink(
                HumanBodyBones.UpperChest,
                HumanBodyBones.Hips,
                true);
            AddBodyBoneLink(
                HumanBodyBones.UpperChest,
                HumanBodyBones.LeftHand,
                true);
            AddBodyBoneLink(
                HumanBodyBones.UpperChest,
                HumanBodyBones.RightHand,
                true);
            AddBodyBoneLink(
                HumanBodyBones.Hips,
                HumanBodyBones.LeftFoot,
                true);
            AddBodyBoneLink(
                HumanBodyBones.Hips,
                HumanBodyBones.RightFoot,
                true);
            AddBodyBoneLink(
                HumanBodyBones.LeftUpperLeg,
                HumanBodyBones.RightUpperLeg,
                true);
            AddBodyBoneLink(
                HumanBodyBones.LeftUpperLeg,
                HumanBodyBones.RightFoot,
                true);
            AddBodyBoneLink(
                HumanBodyBones.RightUpperLeg,
                HumanBodyBones.LeftFoot,
                true);
            AddBodyBoneLink(
                HumanBodyBones.LeftLowerLeg,
                HumanBodyBones.RightLowerLeg,
                true);
            AddBodyBoneLink(
                HumanBodyBones.LeftFoot,
                HumanBodyBones.RightFoot,
                true);
            AddBodyBoneLink(
                HumanBodyBones.Hips,
                HumanBodyBones.LeftLowerLeg,
                true);
            AddBodyBoneLink(
                HumanBodyBones.Hips,
                HumanBodyBones.RightLowerLeg,
                true);
        }

        int fallbackLinkCount = FallbackBodyBoneLinks.GetLength(0);
        for (int index = 0; index < fallbackLinkCount; index++)
        {
            AddBodyBoneLink(
                FindDescendantByName(
                    characterAnimator.transform,
                    FallbackBodyBoneLinks[index, 0]),
                FindDescendantByName(
                    characterAnimator.transform,
                    FallbackBodyBoneLinks[index, 1]));
        }

        AddBodyBoneLink(
            FindDescendantByName(
                characterAnimator.transform,
                "mixamorig:LeftShoulder"),
            FindDescendantByName(
                characterAnimator.transform,
                "mixamorig:RightShoulder"),
            true);
        AddBodyBoneLink(
            FindDescendantByName(
                characterAnimator.transform,
                "mixamorig:Spine2"),
            FindDescendantByName(
                characterAnimator.transform,
                "mixamorig:Hips"),
            true);
        AddBodyBoneLink(
            FindDescendantByName(
                characterAnimator.transform,
                "mixamorig:Spine2"),
            FindDescendantByName(
                characterAnimator.transform,
                "mixamorig:LeftHand"),
            true);
        AddBodyBoneLink(
            FindDescendantByName(
                characterAnimator.transform,
                "mixamorig:Spine2"),
            FindDescendantByName(
                characterAnimator.transform,
                "mixamorig:RightHand"),
            true);
        AddBodyBoneLink(
            FindDescendantByName(
                characterAnimator.transform,
                "mixamorig:LeftUpLeg"),
            FindDescendantByName(
                characterAnimator.transform,
                "mixamorig:RightUpLeg"),
            true);
        AddBodyBoneLink(
            FindDescendantByName(
                characterAnimator.transform,
                "mixamorig:LeftUpLeg"),
            FindDescendantByName(
                characterAnimator.transform,
                "mixamorig:RightFoot"),
            true);
        AddBodyBoneLink(
            FindDescendantByName(
                characterAnimator.transform,
                "mixamorig:RightUpLeg"),
            FindDescendantByName(
                characterAnimator.transform,
                "mixamorig:LeftFoot"),
            true);
        AddBodyBoneLink(
            FindDescendantByName(
                characterAnimator.transform,
                "mixamorig:LeftLeg"),
            FindDescendantByName(
                characterAnimator.transform,
                "mixamorig:RightLeg"),
            true);
        AddBodyBoneLink(
            FindDescendantByName(
                characterAnimator.transform,
                "mixamorig:LeftFoot"),
            FindDescendantByName(
                characterAnimator.transform,
                "mixamorig:RightFoot"),
            true);

        if (bodyBoneLinks.Count == 0)
        {
            for (int index = 1; index < bodyBones.Count; index++)
                AddBodyBoneLink(bodyBones[index - 1], bodyBones[index]);
        }
    }

    void AddBodyBone(HumanBodyBones boneId)
    {
        Transform bone = characterAnimator.GetBoneTransform(boneId);
        if (bone != null && !bodyBones.Contains(bone))
            bodyBones.Add(bone);
    }

    void AddBodyBone(string boneName)
    {
        Transform bone = FindDescendantByName(
            characterAnimator.transform,
            boneName);
        if (bone != null && !bodyBones.Contains(bone))
            bodyBones.Add(bone);
    }

    void AddBodyBoneLink(HumanBodyBones startId, HumanBodyBones endId)
    {
        AddBodyBoneLink(
            characterAnimator.GetBoneTransform(startId),
            characterAnimator.GetBoneTransform(endId));
    }

    void AddBodyBoneLink(
        HumanBodyBones startId,
        HumanBodyBones endId,
        bool dramatic)
    {
        AddBodyBoneLink(
            characterAnimator.GetBoneTransform(startId),
            characterAnimator.GetBoneTransform(endId),
            dramatic);
    }

    void AddBodyBoneLink(Transform start, Transform end)
    {
        AddBodyBoneLink(start, end, false);
    }

    void AddBodyBoneLink(
        Transform start,
        Transform end,
        bool dramatic)
    {
        if (start == null || end == null || start == end)
            return;

        for (int index = 0; index < bodyBoneLinks.Count; index++)
        {
            BodyBoneLink existing = bodyBoneLinks[index];
            if ((existing.Start == start && existing.End == end) ||
                (existing.Start == end && existing.End == start))
            {
                existing.Dramatic |= dramatic;
                return;
            }
        }

        bodyBoneLinks.Add(new BodyBoneLink
        {
            Start = start,
            End = end,
            Dramatic = dramatic,
        });
    }

    void Subscribe()
    {
        if (subscribed || elementSelection == null)
            return;

        elementSelection.ElementChanged += HandleElementChanged;
        subscribed = true;
    }

    void Unsubscribe()
    {
        if (!subscribed)
            return;

        if (elementSelection != null)
            elementSelection.ElementChanged -= HandleElementChanged;
        subscribed = false;
    }

    void HandleElementChanged(MonkElement previous, MonkElement current)
    {
        ApplySlashTint(current);
        if (current == MonkElement.Lightning)
            Activate();
        else
            Deactivate(true);
    }

    void ApplySelectedElement()
    {
        MonkElement current = elementSelection != null
            ? elementSelection.CurrentElement
            : MonkElement.None;
        ApplySlashTint(current);
        if (current == MonkElement.Lightning)
            Activate();
        else
            Deactivate(true);
    }

    void ApplySlashTint(MonkElement element)
    {
        if (slashVfx == null)
            slashVfx = GetComponent<DarkKnightDarkSlashVfx>();
        if (slashVfx == null)
            return;

        Color slashTint = element == MonkElement.Lightning
            ? lightningSlashTint
            : new Color(1f, 1f, 1f, lightningSlashTint.a);
        slashVfx.SetRibbonTint(slashTint);
    }

    void CreateEffects()
    {
        CreateSlashEmitter();
        RemoveLegacyBodyEmitters();
        CreateBodyArcPool();
    }

    void CreateBodyArcPool()
    {
        if (bodyArcs.Count > 0 || !EnsureBodyArcAssets())
            return;

        Transform existing = transform.Find(BodyArcRootName);
        if (existing != null)
        {
            existing.gameObject.SetActive(false);
            Destroy(existing.gameObject);
        }

        GameObject rootObject = new(BodyArcRootName);
        rootObject.transform.SetParent(transform, false);
        rootObject.transform.localPosition = Vector3.zero;
        rootObject.transform.localRotation = Quaternion.identity;
        rootObject.transform.localScale = Vector3.one;
        bodyArcRoot = rootObject.transform;

        int poolCount = Mathf.Clamp(bodyArcPoolSize, 4, 12);
        for (int index = 0; index < poolCount; index++)
            bodyArcs.Add(CreateBodyArc(index));
    }

    BodyArcState CreateBodyArc(int arcIndex)
    {
        GameObject arcObject = new($"BodyArc_{arcIndex:00}");
        arcObject.transform.SetParent(bodyArcRoot, false);
        BodyArcState arc = new()
        {
            Root = arcObject.transform,
        };
        for (int index = 0; index < BodyArcPointCount; index++)
        {
            arc.WidthCurve.AddKey(new Keyframe(
                index / (BodyArcPointCount - 1f),
                1f));
        }

        Color outerTint = new(
            tint.r * 0.34f + 0.055f,
            tint.g * 1.08f,
            tint.b * 2.65f,
            1f);
        Color mainTint = new(
            tint.r * 1.05f + 0.05f,
            tint.g * 2.1f,
            tint.b * 2.7f,
            1f);
        Color coreTint = Color.Lerp(
            mainTint,
            new Color(3.25f, 3.5f, 3.9f, 1f),
            whiteCoreStrength);

        arc.Layers.Add(CreateBodyArcLayer(
            arc.Root,
            "AtlasOuterGlow",
            3.25f,
            outerTint,
            0.39f,
            44,
            arcIndex + 1));
        arc.Layers.Add(CreateBodyArcLayer(
            arc.Root,
            "AtlasMainCurrent",
            1.35f,
            mainTint,
            0.925f,
            45,
            arcIndex));
        arc.Layers.Add(CreateBodyArcLayer(
            arc.Root,
            "AtlasWhiteCore",
            0.5f,
            coreTint,
            1.1f,
            46,
            arcIndex + 2));
        SetBodyArcVisible(arc, false);
        return arc;
    }

    BodyArcLayer CreateBodyArcLayer(
        Transform parent,
        string objectName,
        float widthScale,
        Color layerTint,
        float opacity,
        int sortingOrder,
        int atlasRow)
    {
        GameObject layerObject = new(objectName);
        layerObject.transform.SetParent(parent, false);
        LineRenderer renderer = layerObject.AddComponent<LineRenderer>();
        renderer.sharedMaterial = sharedBodyArcMaterial;
        renderer.useWorldSpace = true;
        renderer.positionCount = BodyArcPointCount;
        renderer.alignment = LineAlignment.View;
        renderer.textureMode = LineTextureMode.Stretch;
        renderer.numCapVertices = 0;
        renderer.numCornerVertices = 0;
        ConfigureRenderer(renderer, sortingOrder);

        MaterialPropertyBlock properties = new();
        properties.SetTexture(MainTextureId, bodyArcTexture);
        properties.SetColor(TintId, layerTint);
        properties.SetFloat(OpacityId, 0f);
        ConfigureBodyArcAtlasRow(properties, atlasRow);
        renderer.SetPropertyBlock(properties);
        return new BodyArcLayer
        {
            Renderer = renderer,
            Properties = properties,
            BaseWidthScale = widthScale,
            BaseOpacity = opacity,
            AtlasRowOffset = atlasRow,
        };
    }

    void ReconfigureBodyArcColors()
    {
        for (int arcIndex = 0; arcIndex < bodyArcs.Count; arcIndex++)
        {
            BodyArcState arc = bodyArcs[arcIndex];
            for (int layerIndex = 0;
                 layerIndex < arc.Layers.Count;
                 layerIndex++)
            {
                BodyArcLayer layer = arc.Layers[layerIndex];
                Color layerTint;
                if (layerIndex == 0)
                {
                    layerTint = new Color(
                        tint.r * 0.34f + 0.055f,
                        tint.g * 1.08f,
                        tint.b * 2.65f,
                        1f);
                }
                else if (layerIndex == 1)
                {
                    layerTint = new Color(
                        tint.r * 1.05f + 0.05f,
                        tint.g * 2.1f,
                        tint.b * 2.7f,
                        1f);
                }
                else
                {
                    Color mainTint = new(
                        tint.r * 1.05f + 0.05f,
                        tint.g * 2.1f,
                        tint.b * 2.7f,
                        1f);
                    layerTint = Color.Lerp(
                        mainTint,
                        new Color(3.25f, 3.5f, 3.9f, 1f),
                        whiteCoreStrength);
                }
                layer.Properties.SetColor(TintId, layerTint);
                layer.Renderer.SetPropertyBlock(layer.Properties);
            }
        }
    }

    void CreateSlashEmitter()
    {
        if (slashEffectObject == null)
        {
            Transform existing = transform.Find(SlashEffectObjectName);
            slashEffectObject = existing != null
                ? existing.gameObject
                : null;
        }

        bool activateAfterConfiguration = slashEffectObject == null;
        if (slashEffectObject == null)
        {
            slashEffectObject = new GameObject(SlashEffectObjectName);
            slashEffectObject.SetActive(false);
            slashEffectObject.transform.SetParent(transform, false);
            slashEffectObject.AddComponent<ParticleSystem>();
        }

        slashEffectObject.transform.SetParent(transform, false);
        slashEffectObject.transform.localPosition = Vector3.zero;
        slashEffectObject.transform.localRotation = Quaternion.identity;
        slashEffectObject.transform.localScale = Vector3.one;
        if (slashEmitter == null)
        {
            slashEmitter =
                slashEffectObject.GetComponent<RedLightningSpriteEmitter>();
        }
        if (slashEmitter == null)
        {
            slashEmitter =
                slashEffectObject.AddComponent<RedLightningSpriteEmitter>();
        }

        slashEmitter.ConfigureAura(
            Vector3.zero,
            Vector3.one * 0.01f,
            lightningSlashSpriteTint,
            slashLightningIntensity,
            0f,
            maximumSlashParticles,
            minimumSlashLifetime,
            maximumSlashLifetime,
            minimumSlashSize,
            maximumSlashSize,
            false,
            whiteCoreStrength);
        slashEmitter.SetSimulationSpace(
            ParticleSystemSimulationSpace.World);
        slashEmitter.SetAtlasOverride(lightningAtlas);

        if (activateAfterConfiguration)
            slashEffectObject.SetActive(true);
    }

    void Activate()
    {
        CreateEffects();
        if (auraActive)
            return;

        StopAllBodyArcs();
        slashEmitter?.Play();
        lastObservedSlashSampleSerial =
            slashVfx != null ? slashVfx.RibbonSampleSerial : -1;

        auraActive = true;
        activatedAt = Time.time;
        nextBurstTime = activatedAt;
        currentVisibility = 0f;
        ActivationCount++;

        int activationArcCount = Mathf.Min(
            Mathf.Clamp(
                maximumActiveBodyArcs,
                minimumActiveBodyArcs,
                bodyArcs.Count),
            bodyBoneLinks.Count);
        for (int index = 0; index < activationArcCount; index++)
            SpawnBodyArc();
    }

    void Deactivate(bool clearParticles)
    {
        auraActive = false;
        currentVisibility = 0f;
        StopAllBodyArcs();
        slashEmitter?.Stop(clearParticles);
        lastObservedSlashSampleSerial = -1;
    }

    void UpdateBodyArcs(float visibility)
    {
        float now = Time.time;
        for (int index = 0; index < bodyArcs.Count; index++)
        {
            BodyArcState arc = bodyArcs[index];
            if (!arc.Active)
                continue;

            if (arc.Link == null ||
                arc.Link.Start == null ||
                arc.Link.End == null ||
                now - arc.SpawnedAt >= arc.Lifetime)
            {
                ReleaseBodyArc(arc);
                continue;
            }

            bool refreshNoise = false;
            while (now + 0.0001f >= arc.NextNoiseAt)
            {
                arc.NoiseGeneration++;
                arc.NextNoiseAt += arc.NoiseInterval;
                refreshNoise = true;
            }
            UpdateBodyArcGeometry(arc, refreshNoise);
            UpdateBodyArcOpacity(arc, now, visibility);
        }

        int minimumActive = Mathf.Min(
            Mathf.Clamp(minimumActiveBodyArcs, 1, bodyArcs.Count),
            bodyBoneLinks.Count);
        int activeCount = CountActiveBodyArcs();
        while (activeCount < minimumActive && SpawnBodyArc())
            activeCount++;

        int maximumActive = Mathf.Min(
            Mathf.Clamp(
                maximumActiveBodyArcs,
                minimumActive,
                bodyArcs.Count),
            bodyBoneLinks.Count);
        if (now < nextBurstTime)
            return;

        if (activeCount < maximumActive &&
            Random.value <= additionalBurstChance)
        {
            int spawnCount = Random.value < additionalBurstChance * 0.45f
                ? 2
                : 1;
            while (spawnCount-- > 0 &&
                   activeCount < maximumActive &&
                   SpawnBodyArc())
            {
                activeCount++;
            }
        }
        nextBurstTime = now + Random.Range(
            Mathf.Min(minimumBurstInterval, maximumBurstInterval),
            Mathf.Max(minimumBurstInterval, maximumBurstInterval));
    }

    bool SpawnBodyArc()
    {
        if (bodyBoneLinks.Count == 0)
            return false;

        BodyArcState arc = null;
        for (int index = 0; index < bodyArcs.Count; index++)
        {
            if (!bodyArcs[index].Active)
            {
                arc = bodyArcs[index];
                break;
            }
        }
        if (arc == null)
            return false;

        int startIndex = Random.Range(0, bodyBoneLinks.Count);
        bool preferDramaticArc = Random.value < 0.72f;
        GetActiveBodyRegionCounts(
            out int activeUpperBodyArcs,
            out int activeLowerBodyArcs);
        bool preferUpperBody = activeUpperBodyArcs < activeLowerBodyArcs ||
            (activeUpperBodyArcs == activeLowerBodyArcs &&
             Random.value < 0.5f);
        BodyBoneLink link = preferDramaticArc
            ? FindAvailableBodyLink(
                startIndex,
                preferUpperBody,
                !preferUpperBody,
                true)
            : null;
        if (link == null)
        {
            link = FindAvailableBodyLink(
                startIndex,
                preferUpperBody,
                !preferUpperBody,
                false);
        }
        if (link == null)
        {
            link = FindAvailableBodyLink(
                startIndex,
                !preferUpperBody,
                preferUpperBody,
                preferDramaticArc);
        }
        if (link == null)
            link = FindAvailableBodyLink(startIndex, false, false, false);
        if (link == null)
            return false;

        arc.Link = link;
        arc.StartOffset = Random.insideUnitSphere * anchorJitter;
        arc.EndOffset = Random.insideUnitSphere * anchorJitter;
        arc.SpawnedAt = Time.time;
        arc.Lifetime = Random.Range(
            Mathf.Min(minimumLifetime, maximumLifetime),
            Mathf.Max(minimumLifetime, maximumLifetime));
        arc.Width = Random.Range(
            Mathf.Min(minimumBodyArcWidth, maximumBodyArcWidth),
            Mathf.Max(minimumBodyArcWidth, maximumBodyArcWidth));
        arc.NoiseInterval = Random.Range(
            Mathf.Min(minimumNoiseInterval, maximumNoiseInterval),
            Mathf.Max(minimumNoiseInterval, maximumNoiseInterval));
        arc.NextNoiseAt = arc.SpawnedAt;
        arc.ArchAmplitude = Random.Range(-0.5f, 0.5f);
        arc.SpatialFreedom = Random.Range(0.9f, 1.75f);
        arc.FlickerPhase = Random.Range(0f, Mathf.PI * 2f);
        arc.FlickerSpeed = Random.Range(19.5f, 38.5f);
        arc.Brightness = Random.Range(1.35f, 2f);
        arc.BaseSeed = Random.Range(1, int.MaxValue / 2);
        arc.NoiseGeneration = 0;
        arc.Active = true;
        SetBodyArcVisible(arc, true);
        UpdateBodyArcGeometry(arc, true);
        UpdateBodyArcOpacity(arc, Time.time, currentVisibility);
        return true;
    }

    void UpdateBodyArcGeometry(BodyArcState arc, bool refreshNoise)
    {
        Transform startBone = arc.Link.Start;
        Transform endBone = arc.Link.End;
        Vector3 start = startBone.position +
            startBone.TransformDirection(arc.StartOffset);
        Vector3 end = endBone.position +
            endBone.TransformDirection(arc.EndOffset);
        Vector3 midpoint = (start + end) * 0.5f;

        if (targetCamera == null)
            targetCamera = Camera.main;
        Vector3 viewDirection = targetCamera != null
            ? (targetCamera.transform.position - midpoint).normalized
            : -transform.forward;
        if (viewDirection.sqrMagnitude <= 0.0001f)
            viewDirection = Vector3.back;
        start += viewDirection * cameraFacingOffset;
        end += viewDirection * cameraFacingOffset;

        Vector3 direction = end - start;
        float length = direction.magnitude;
        if (length <= 0.0001f)
            direction = transform.up * 0.01f;
        else
            direction /= length;

        Vector3 side = Vector3.Cross(viewDirection, direction).normalized;
        if (side.sqrMagnitude <= 0.0001f)
            side = Vector3.Cross(transform.up, direction).normalized;
        if (side.sqrMagnitude <= 0.0001f)
            side = transform.right;
        Vector3 depth = Vector3.Cross(direction, side).normalized;

        float amplitude = Mathf.Clamp(
            length * bodyArcNoiseScale * arc.SpatialFreedom,
            0.018f,
            0.26f);

        if (refreshNoise)
        {
            System.Random random = new(
                arc.BaseSeed + arc.NoiseGeneration * 65537);
            BuildMidpointNoise(arc.LateralNoise, random, 1f);
            BuildMidpointNoise(arc.DepthNoise, random, 0.58f);
            for (int index = 0; index < BodyArcPointCount; index++)
            {
                float t = index / (BodyArcPointCount - 1f);
                float envelope = Mathf.Sin(t * Mathf.PI);
                float middleWeight = Mathf.SmoothStep(
                    0.15f,
                    1f,
                    envelope);
                float longitudinalTaper = Mathf.Lerp(1.05f, 0.7f, t);
                arc.WidthFactors[index] = longitudinalTaper * Mathf.Lerp(
                    0.55f,
                    RandomRange(random, 0.72f, 1.18f),
                    middleWeight);
                arc.WidthCurve.MoveKey(index, new Keyframe(
                    t,
                    arc.WidthFactors[index]));
            }
        }

        for (int index = 0; index < BodyArcPointCount; index++)
        {
            float t = index / (BodyArcPointCount - 1f);
            float envelope = Mathf.Sin(t * Mathf.PI);
            Vector3 point = Vector3.Lerp(start, end, t) +
                side * (arc.LateralNoise[index] * amplitude) +
                depth *
                    (arc.DepthNoise[index] * amplitude +
                     length * arc.ArchAmplitude * envelope);
            arc.Path[index] = index == 0
                ? start
                : index == BodyArcPointCount - 1
                    ? end
                    : point;

        }

        for (int index = 0; index < arc.Layers.Count; index++)
        {
            BodyArcLayer layer = arc.Layers[index];
            layer.Renderer.SetPositions(arc.Path);
            layer.Renderer.widthMultiplier =
                arc.Width * layer.BaseWidthScale;
            if (refreshNoise)
            {
                layer.Renderer.widthCurve = arc.WidthCurve;
                ConfigureBodyArcAtlasRow(
                    layer.Properties,
                    arc.BaseSeed + arc.NoiseGeneration +
                    layer.AtlasRowOffset);
            }
        }
    }

    void UpdateBodyArcOpacity(
        BodyArcState arc,
        float now,
        float visibility)
    {
        float age = now - arc.SpawnedAt;
        float normalizedAge = Mathf.Clamp01(age / arc.Lifetime);
        float fadeIn = Mathf.SmoothStep(
            0f,
            1f,
            Mathf.Clamp01(age / 0.018f));
        float fadeOut = 1f - Mathf.SmoothStep(0.7f, 1f, normalizedAge);
        float flicker = Mathf.Lerp(
            0.76f,
            1f,
            Mathf.Abs(Mathf.Sin(
                now * arc.FlickerSpeed + arc.FlickerPhase)));
        float surge = 1f + 0.425f * Mathf.Pow(
            Mathf.Abs(Mathf.Sin(
                now * 10.5f + arc.FlickerPhase * 0.37f)),
            10f);
        float intensityScale = Mathf.Clamp(auraIntensity / 2.4f, 0f, 3f);
        float opacity = fadeIn * fadeOut * flicker *
            surge * arc.Brightness * Mathf.Clamp01(visibility) *
            intensityScale;

        for (int index = 0; index < arc.Layers.Count; index++)
        {
            BodyArcLayer layer = arc.Layers[index];
            layer.Properties.SetFloat(
                OpacityId,
                layer.BaseOpacity * opacity);
            layer.Renderer.SetPropertyBlock(layer.Properties);
        }
    }

    void ReleaseBodyArc(BodyArcState arc)
    {
        arc.Active = false;
        arc.Link = null;
        SetBodyArcVisible(arc, false);
    }

    void StopAllBodyArcs()
    {
        for (int index = 0; index < bodyArcs.Count; index++)
            ReleaseBodyArc(bodyArcs[index]);
    }

    static void SetBodyArcVisible(BodyArcState arc, bool visible)
    {
        for (int index = 0; index < arc.Layers.Count; index++)
            arc.Layers[index].Renderer.enabled = visible;
    }

    int CountActiveBodyArcs()
    {
        int count = 0;
        for (int index = 0; index < bodyArcs.Count; index++)
        {
            if (bodyArcs[index].Active)
                count++;
        }
        return count;
    }

    bool IsBodyLinkActive(BodyBoneLink link)
    {
        for (int index = 0; index < bodyArcs.Count; index++)
        {
            if (bodyArcs[index].Active && bodyArcs[index].Link == link)
                return true;
        }
        return false;
    }

    BodyBoneLink FindAvailableBodyLink(
        int startIndex,
        bool requireUpperBody,
        bool requireLowerBody,
        bool requireDramatic)
    {
        for (int offset = 0; offset < bodyBoneLinks.Count; offset++)
        {
            BodyBoneLink candidate =
                bodyBoneLinks[(startIndex + offset) % bodyBoneLinks.Count];
            if (candidate.Start == null ||
                candidate.End == null ||
                IsBodyLinkActive(candidate) ||
                (requireDramatic && !candidate.Dramatic) ||
                (requireUpperBody && !IsUpperBodyLink(candidate)) ||
                (requireLowerBody && IsUpperBodyLink(candidate)))
            {
                continue;
            }
            return candidate;
        }
        return null;
    }

    void GetActiveBodyRegionCounts(
        out int upperBodyCount,
        out int lowerBodyCount)
    {
        upperBodyCount = 0;
        lowerBodyCount = 0;
        for (int index = 0; index < bodyArcs.Count; index++)
        {
            BodyArcState arc = bodyArcs[index];
            if (!arc.Active || arc.Link == null)
                continue;
            if (IsUpperBodyLink(arc.Link))
                upperBodyCount++;
            else
                lowerBodyCount++;
        }
    }

    static bool IsUpperBodyLink(BodyBoneLink link)
    {
        return !IsLowerBodyBoneName(link.Start.name) &&
            !IsLowerBodyBoneName(link.End.name);
    }

    static bool IsLowerBodyBoneName(string boneName)
    {
        return boneName.IndexOf(
                   "Leg",
                   System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            boneName.IndexOf(
                "Foot",
                System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            boneName.IndexOf(
                "Toe",
                System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    void RemoveLegacyBodyEmitters()
    {
        Transform[] descendants = GetComponentsInChildren<Transform>(true);
        string legacyPrefix = LegacyEffectObjectName + "_";
        for (int index = 0; index < descendants.Length; index++)
        {
            Transform candidate = descendants[index];
            if (candidate == null ||
                !candidate.name.StartsWith(legacyPrefix))
            {
                continue;
            }
            candidate.gameObject.SetActive(false);
            Destroy(candidate.gameObject);
        }
    }

    void UpdateSlashLightning()
    {
        if (slashEmitter == null ||
            slashVfx == null ||
            !slashVfx.IsSlashTrailEmitting)
        {
            lastObservedSlashSampleSerial = -1;
            return;
        }

        int sampleSerial = slashVfx.RibbonSampleSerial;
        if (sampleSerial <= 0 ||
            sampleSerial == lastObservedSlashSampleSerial)
        {
            return;
        }

        int newSampleCount = lastObservedSlashSampleSerial >= 0 &&
            sampleSerial > lastObservedSlashSampleSerial
                ? sampleSerial - lastObservedSlashSampleSerial
                : 1;
        lastObservedSlashSampleSerial = sampleSerial;
        int recentSegmentCount = Mathf.Min(
            newSampleCount,
            Mathf.Max(0, slashVfx.ActiveRibbonSampleCount - 1));
        for (int segmentOffset = recentSegmentCount - 1;
             segmentOffset >= 0;
             segmentOffset--)
        {
            for (int index = 0; index < slashParticlesPerSample; index++)
            {
                float edgeProgress =
                    (index + Random.value) / slashParticlesPerSample;
                float upperBandProgress = Mathf.Pow(
                    Random.value,
                    slashUpperBandBiasPower);
                float ribbonInset = Mathf.Lerp(
                    slashUpperBandMinimumInset,
                    slashUpperBandMaximumInset,
                    upperBandProgress);
                if (!slashVfx.TrySampleRecentRibbonTopEdge(
                        segmentOffset,
                        edgeProgress,
                        ribbonInset,
                        out Vector3 worldPosition,
                        out Vector3 trajectory))
                {
                    continue;
                }

                float rotationDegrees =
                    CalculateSlashBillboardRotationDegrees(trajectory);
                slashEmitter.EmitAtWorldPositionAndRotation(
                    worldPosition,
                    rotationDegrees,
                    Random.Range(0.85f, 1.15f));
                SlashParticleEmissionCount++;
                SlashTrajectoryAlignedEmissionCount++;
                SlashRibbonTopEdgeEmissionCount++;
                if (slashVfx.ActiveSlashWindowIndex == 1)
                    SecondSlashRibbonTopEdgeEmissionCount++;
                LastSlashTrajectoryDirection = trajectory.normalized;
                LastSlashParticleRotationDegrees = rotationDegrees;
            }
        }
    }

    float CalculateSlashBillboardRotationDegrees(Vector3 trajectory)
    {
        if (targetCamera == null)
            targetCamera = Camera.main;
        if (targetCamera == null)
            return 90f;

        Vector3 direction = trajectory.normalized;
        float screenRight = Vector3.Dot(
            direction,
            targetCamera.transform.right);
        float screenUp = Vector3.Dot(
            direction,
            targetCamera.transform.up);
        if (screenRight * screenRight + screenUp * screenUp <= 0.000001f)
            return 90f;

        return Mathf.Atan2(screenRight, screenUp) * Mathf.Rad2Deg;
    }

    Vector2 GetBodyArcWorldScaleRange()
    {
        if (bodyArcRoot == null)
            return Vector2.zero;

        Vector3 scale = bodyArcRoot.lossyScale;
        float minimum = Mathf.Min(
            Mathf.Abs(scale.x),
            Mathf.Abs(scale.y),
            Mathf.Abs(scale.z));
        float maximum = Mathf.Max(
            Mathf.Abs(scale.x),
            Mathf.Abs(scale.y),
            Mathf.Abs(scale.z));
        return new Vector2(minimum, maximum);
    }

    static bool EnsureBodyArcAssets()
    {
        if (bodyArcAssetsLoadAttempted)
        {
            return bodyArcTexture != null &&
                sharedBodyArcMaterial != null;
        }

        bodyArcAssetsLoadAttempted = true;
        bodyArcShader = Resources.Load<Shader>(
            BodyArcShaderResourcePath);
        if (bodyArcShader == null)
        {
            bodyArcShader = Shader.Find(
                "NAN2026/VFX/Chain Lightning Additive");
        }
        bodyArcTexture = Resources.Load<Texture2D>(
            BodyArcTextureResourcePath);
        if (bodyArcShader == null || bodyArcTexture == null)
        {
            Debug.LogWarning(
                "[MonkElementLightningAuraVfx] Body arc atlas assets " +
                "could not be loaded.");
            return false;
        }

        sharedBodyArcMaterial = new Material(bodyArcShader)
        {
            name = "M_MonkLightningBodyArc_Runtime",
            hideFlags = HideFlags.HideAndDontSave,
            renderQueue = 3046,
        };
        sharedBodyArcMaterial.SetFloat(
            ZTestId,
            (float)CompareFunction.LessEqual);
        return true;
    }

    static void ConfigureBodyArcAtlasRow(
        MaterialPropertyBlock properties,
        int rowSeed)
    {
        int row = PositiveModulo(rowSeed, BodyArcAtlasRows);
        float tileHeight = 1f / BodyArcAtlasRows;
        properties.SetVector(
            AtlasStId,
            new Vector4(
                1f,
                tileHeight,
                0f,
                (BodyArcAtlasRows - 1 - row) * tileHeight));
    }

    static void BuildMidpointNoise(
        float[] values,
        System.Random random,
        float amplitude)
    {
        System.Array.Clear(values, 0, values.Length);
        SubdivideNoise(
            values,
            0,
            values.Length - 1,
            random,
            amplitude);
    }

    static void SubdivideNoise(
        float[] values,
        int start,
        int end,
        System.Random random,
        float amplitude)
    {
        if (end - start <= 1)
            return;

        int middle = (start + end) / 2;
        values[middle] =
            (values[start] + values[end]) * 0.5f +
            RandomRange(random, -amplitude, amplitude);
        float nextAmplitude = amplitude * 0.56f;
        SubdivideNoise(values, start, middle, random, nextAmplitude);
        SubdivideNoise(values, middle, end, random, nextAmplitude);
    }

    static void ConfigureRenderer(Renderer renderer, int sortingOrder)
    {
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
        renderer.sortingOrder = sortingOrder;
    }

    static float RandomRange(
        System.Random random,
        float minimum,
        float maximum)
    {
        return Mathf.Lerp(
            minimum,
            maximum,
            (float)random.NextDouble());
    }

    static int PositiveModulo(int value, int modulus)
    {
        int result = value % modulus;
        return result < 0 ? result + modulus : result;
    }

    static Transform FindDescendantByName(
        Transform root,
        string objectName)
    {
        if (root == null)
            return null;

        Transform[] descendants =
            root.GetComponentsInChildren<Transform>(true);
        for (int index = 0; index < descendants.Length; index++)
        {
            if (descendants[index].name == objectName)
                return descendants[index];
        }

        return null;
    }
}
