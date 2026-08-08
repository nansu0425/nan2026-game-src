using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Displays the Dark Knight's post-Q aura as short red atlas arcs that
/// connect animated body bones. The renderers are created once and reused.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(522)]
[AddComponentMenu("NAN2026/VFX/Dark Knight Q Red Lightning Aura")]
public sealed class DarkKnightRightClickRedLightningVfx : MonoBehaviour
{
    [Header("Q Aura")]
    [SerializeField, Min(0.1f)] float auraDuration = 10f;
    [SerializeField, Min(0f)] float fadeInDuration = 0.15f;
    [SerializeField, Min(0f)] float fadeOutDuration = 0.6f;

    [Header("Q Damage Buff")]
    [SerializeField, Min(1f)] float outgoingDamageMultiplier = 1.5f;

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
    [SerializeField, Range(0.05f, 0.6f)]
    float bodyArcNoiseScale = 0.42f;
    [SerializeField, Min(0.01f)] float minimumNoiseInterval = 0.096f;
    [SerializeField, Min(0.01f)] float maximumNoiseInterval = 0.208f;

    [Header("Red Lightning")]
    [SerializeField] Texture2D lightningAtlas;
    [SerializeField, ColorUsage(true, true)]
    Color tint = new(1f, 0.12f, 0.06f, 1f);
    [SerializeField, Range(0f, 8f)] float auraIntensity = 6.2f;
    [SerializeField, Range(0f, 1f)] float whiteCoreStrength = 0.82f;

    const string BodyArcRootName = "VFX_DarkKnightQRedBodyArcs";
    const string LegacyEffectObjectName = "VFX_QRedLightningAura";
    const string OlderLegacyEffectObjectName =
        "VFX_RightClickBodyLightning";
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

    static readonly string[] GenericBodyBoneNames =
    {
        "pelvis",
        "spine_01",
        "spine_02",
        "spine_03",
        "spine_04",
        "spine_05",
        "neck_01",
        "neck_02",
        "head",
        "clavicle_l",
        "clavicle_r",
        "upperarm_l",
        "upperarm_r",
        "lowerarm_l",
        "lowerarm_r",
        "hand_l",
        "hand_r",
        "thigh_l",
        "thigh_r",
        "calf_l",
        "calf_r",
        "foot_l",
        "foot_r",
        "ball_l",
        "ball_r",
    };

    static readonly string[,] GenericBodyBoneLinks =
    {
        { "pelvis", "spine_01" },
        { "spine_01", "spine_02" },
        { "spine_02", "spine_03" },
        { "spine_03", "spine_04" },
        { "spine_04", "spine_05" },
        { "spine_05", "neck_01" },
        { "neck_01", "neck_02" },
        { "neck_02", "head" },
        { "spine_05", "clavicle_l" },
        { "clavicle_l", "upperarm_l" },
        { "upperarm_l", "lowerarm_l" },
        { "lowerarm_l", "hand_l" },
        { "spine_05", "clavicle_r" },
        { "clavicle_r", "upperarm_r" },
        { "upperarm_r", "lowerarm_r" },
        { "lowerarm_r", "hand_r" },
        { "pelvis", "thigh_l" },
        { "thigh_l", "calf_l" },
        { "calf_l", "foot_l" },
        { "foot_l", "ball_l" },
        { "pelvis", "thigh_r" },
        { "thigh_r", "calf_r" },
        { "calf_r", "foot_r" },
        { "foot_r", "ball_r" },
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
        public readonly float[] WidthFactors =
            new float[BodyArcPointCount];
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

    WebGLTestPlayerController playerController;
    Camera targetCamera;
    Animator characterAnimator;
    Transform bodyArcRoot;
    Shader bodyArcShader;
    Texture2D bodyArcTexture;
    Material runtimeBodyArcMaterial;
    readonly List<Transform> bodyBones = new();
    readonly List<BodyBoneLink> bodyBoneLinks = new();
    readonly List<BodyArcState> bodyArcs = new();
    float nextBurstTime;
    float auraStartedAt;
    float auraEndsAt;
    float currentVisibility;
    bool auraActive;
    bool subscribed;
    int activationCount;

    public bool IsSkillActive => auraActive;
    public bool IsAuraActive => auraActive;
    public float ActiveOutgoingDamageMultiplier =>
        auraActive ? Mathf.Max(1f, outgoingDamageMultiplier) : 1f;
    public float CurrentVisibility => currentVisibility;
    public float RemainingDuration =>
        auraActive
            ? Mathf.Max(0f, auraEndsAt - Time.time)
            : 0f;
    public int ActivationCount => activationCount;
    public bool HasBodyAnchor => bodyBoneLinks.Count > 0;
    public int BodyEmitterCount => bodyBoneLinks.Count;
    public int BodyBoneLinkCount => bodyBoneLinks.Count;
    public int BodyArcPoolCount => bodyArcs.Count;
    public int ActiveBodyArcCount => CountActiveBodyArcs();
    public int LiveParticleCount => ActiveBodyArcCount;
    public bool UsesSeparateRedMaterial => runtimeBodyArcMaterial != null;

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
        StopEffect(true);
    }

    void OnDisable()
    {
        Unsubscribe();
        StopEffect(true);
    }

    void OnDestroy()
    {
        if (bodyArcRoot != null)
        {
            bodyArcRoot.gameObject.SetActive(false);
            Destroy(bodyArcRoot.gameObject);
        }
        bodyArcRoot = null;
        bodyArcs.Clear();

        if (runtimeBodyArcMaterial != null)
            Destroy(runtimeBodyArcMaterial);
        runtimeBodyArcMaterial = null;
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

        if (Time.time >= auraEndsAt)
        {
            StopEffect(false);
            return;
        }

        float age = Time.time - auraStartedAt;
        float remaining = auraEndsAt - Time.time;
        currentVisibility = CalculateVisibility(age, remaining);
    }

    void LateUpdate()
    {
        if (auraActive)
            UpdateBodyArcs(currentVisibility);
    }

    void OnValidate()
    {
        auraDuration = Mathf.Max(0.1f, auraDuration);
        fadeInDuration = Mathf.Max(0f, fadeInDuration);
        fadeOutDuration = Mathf.Max(0f, fadeOutDuration);
        outgoingDamageMultiplier = Mathf.Max(1f, outgoingDamageMultiplier);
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
        auraIntensity = Mathf.Max(0f, auraIntensity);
        whiteCoreStrength = Mathf.Clamp01(whiteCoreStrength);

        if (Application.isPlaying)
            ReconfigureBodyArcColors();
    }

    void ResolveReferences()
    {
        if (playerController == null)
        {
            playerController =
                GetComponentInParent<WebGLTestPlayerController>();
        }
        if (targetCamera == null)
            targetCamera = Camera.main;
        if (characterAnimator == null)
            characterAnimator = GetComponentInChildren<Animator>();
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

        for (int index = 0; index < GenericBodyBoneNames.Length; index++)
            AddBodyBone(GenericBodyBoneNames[index]);
    }

    void CollectBodyBoneLinks()
    {
        if (characterAnimator == null)
            return;

        if (characterAnimator.isHuman)
        {
            AddBodyBoneLink(HumanBodyBones.Hips, HumanBodyBones.Spine);
            AddBodyBoneLink(HumanBodyBones.Spine, HumanBodyBones.Chest);
            AddBodyBoneLink(
                HumanBodyBones.Chest,
                HumanBodyBones.UpperChest);
            AddBodyBoneLink(
                HumanBodyBones.UpperChest,
                HumanBodyBones.Neck);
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

        int linkCount = GenericBodyBoneLinks.GetLength(0);
        for (int index = 0; index < linkCount; index++)
        {
            AddNamedBodyBoneLink(
                GenericBodyBoneLinks[index, 0],
                GenericBodyBoneLinks[index, 1]);
        }

        AddNamedBodyBoneLink("clavicle_l", "clavicle_r", true);
        AddNamedBodyBoneLink("spine_05", "pelvis", true);
        AddNamedBodyBoneLink("spine_05", "hand_l", true);
        AddNamedBodyBoneLink("spine_05", "hand_r", true);
        AddNamedBodyBoneLink("pelvis", "foot_l", true);
        AddNamedBodyBoneLink("pelvis", "foot_r", true);
        AddNamedBodyBoneLink("thigh_l", "thigh_r", true);
        AddNamedBodyBoneLink("thigh_l", "foot_r", true);
        AddNamedBodyBoneLink("thigh_r", "foot_l", true);
        AddNamedBodyBoneLink("calf_l", "calf_r", true);
        AddNamedBodyBoneLink("foot_l", "foot_r", true);
        AddNamedBodyBoneLink("pelvis", "calf_l", true);
        AddNamedBodyBoneLink("pelvis", "calf_r", true);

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

    void AddNamedBodyBoneLink(
        string startName,
        string endName,
        bool dramatic = false)
    {
        AddBodyBoneLink(
            FindDescendantByName(characterAnimator.transform, startName),
            FindDescendantByName(characterAnimator.transform, endName),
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
        if (subscribed || playerController == null)
            return;

        playerController.RoarPerformed += BeginEffect;
        subscribed = true;
    }

    void Unsubscribe()
    {
        if (!subscribed)
            return;

        if (playerController != null)
            playerController.RoarPerformed -= BeginEffect;
        subscribed = false;
    }

    void CreateEffects()
    {
        RemoveLegacyBodyEmitters();
        CreateBodyArcPool();
    }

    void RemoveLegacyBodyEmitters()
    {
        Transform[] descendants = GetComponentsInChildren<Transform>(true);
        for (int index = 0; index < descendants.Length; index++)
        {
            Transform candidate = descendants[index];
            if (candidate == null || candidate == transform)
                continue;

            bool isLegacy = candidate.name == LegacyEffectObjectName ||
                candidate.name.StartsWith(LegacyEffectObjectName + "_") ||
                candidate.name == OlderLegacyEffectObjectName ||
                candidate.name.StartsWith(
                    OlderLegacyEffectObjectName + "_");
            if (!isLegacy)
                continue;

            RedLightningSpriteEmitter emitter =
                candidate.GetComponent<RedLightningSpriteEmitter>();
            if (emitter != null)
                emitter.Stop(true);
            candidate.gameObject.SetActive(false);
            Destroy(candidate.gameObject);
        }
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

        arc.Layers.Add(CreateBodyArcLayer(
            arc.Root,
            "RedAtlasOuterGlow",
            3.25f,
            GetBodyArcLayerTint(0),
            0.39f,
            44,
            arcIndex + 1));
        arc.Layers.Add(CreateBodyArcLayer(
            arc.Root,
            "RedAtlasMainCurrent",
            1.35f,
            GetBodyArcLayerTint(1),
            0.925f,
            45,
            arcIndex));
        arc.Layers.Add(CreateBodyArcLayer(
            arc.Root,
            "RedAtlasHotCore",
            0.5f,
            GetBodyArcLayerTint(2),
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
        renderer.sharedMaterial = runtimeBodyArcMaterial;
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

    Color GetBodyArcLayerTint(int layerIndex)
    {
        Color outerTint = new(
            tint.r * 1.35f + 0.05f,
            tint.g * 0.42f,
            tint.b * 0.24f,
            1f);
        Color mainTint = new(
            tint.r * 2.65f + 0.2f,
            tint.g * 0.9f,
            tint.b * 0.55f,
            1f);
        if (layerIndex == 0)
            return outerTint;
        if (layerIndex == 1)
            return mainTint;

        return Color.Lerp(
            mainTint,
            new Color(4f, 1.05f, 0.7f, 1f),
            whiteCoreStrength);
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
                layer.Properties.SetColor(
                    TintId,
                    GetBodyArcLayerTint(layerIndex));
                layer.Renderer.SetPropertyBlock(layer.Properties);
            }
        }
    }

    void BeginEffect()
    {
        ResolveReferences();
        CreateEffects();
        StopAllBodyArcs();

        auraStartedAt = Time.time;
        auraEndsAt = auraStartedAt + Mathf.Max(0.1f, auraDuration);
        nextBurstTime = auraStartedAt;
        auraActive = true;
        currentVisibility = 0f;
        activationCount++;

        int activationArcCount = Mathf.Min(
            Mathf.Clamp(
                maximumActiveBodyArcs,
                minimumActiveBodyArcs,
                bodyArcs.Count),
            bodyBoneLinks.Count);
        for (int index = 0; index < activationArcCount; index++)
            SpawnBodyArc();
    }

    float CalculateVisibility(float age, float remaining)
    {
        float fadeIn = fadeInDuration <= 0f
            ? 1f
            : Mathf.SmoothStep(
                0f,
                1f,
                Mathf.Clamp01(age / fadeInDuration));
        float fadeOut = fadeOutDuration <= 0f
            ? 1f
            : Mathf.SmoothStep(
                0f,
                1f,
                Mathf.Clamp01(remaining / fadeOutDuration));
        return Mathf.Min(fadeIn, fadeOut);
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
                float middleWeight = Mathf.SmoothStep(0.15f, 1f, envelope);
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

    void StopEffect(bool clearParticles)
    {
        auraActive = false;
        auraStartedAt = 0f;
        auraEndsAt = 0f;
        currentVisibility = 0f;
        StopAllBodyArcs();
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
        return ContainsIgnoreCase(boneName, "Leg") ||
            ContainsIgnoreCase(boneName, "Foot") ||
            ContainsIgnoreCase(boneName, "Toe") ||
            ContainsIgnoreCase(boneName, "Thigh") ||
            ContainsIgnoreCase(boneName, "Calf") ||
            ContainsIgnoreCase(boneName, "Ball");
    }

    static bool ContainsIgnoreCase(string value, string fragment)
    {
        return value.IndexOf(
            fragment,
            System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    bool EnsureBodyArcAssets()
    {
        if (runtimeBodyArcMaterial != null && bodyArcTexture != null)
            return true;

        bodyArcShader = Resources.Load<Shader>(
            BodyArcShaderResourcePath);
        if (bodyArcShader == null)
        {
            bodyArcShader = Shader.Find(
                "NAN2026/VFX/Chain Lightning Additive");
        }
        bodyArcTexture = lightningAtlas != null
            ? lightningAtlas
            : Resources.Load<Texture2D>(BodyArcTextureResourcePath);
        if (bodyArcShader == null || bodyArcTexture == null)
        {
            Debug.LogWarning(
                "[DarkKnightRightClickRedLightningVfx] Red body arc " +
                "atlas assets could not be loaded.",
                this);
            return false;
        }

        runtimeBodyArcMaterial = new Material(bodyArcShader)
        {
            name = "M_DarkKnightQRedBodyArc_Runtime",
            hideFlags = HideFlags.HideAndDontSave,
            renderQueue = 3046,
        };
        runtimeBodyArcMaterial.SetTexture(MainTextureId, bodyArcTexture);
        runtimeBodyArcMaterial.SetFloat(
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
