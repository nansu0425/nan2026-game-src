using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Cyan version of the Dark Knight Q body-lightning treatment. It uses a
/// Monk-owned recolored copy of the same four-sprite atlas and remains active
/// while Lightning is the selected element.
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
    Color lightningSlashTint = Color.cyan;
    [SerializeField, Range(0f, 1f)] float whiteCoreStrength = 0.82f;
    [SerializeField, Min(0f)] float fadeInDuration = 0.12f;

    [Header("Burst Timing")]
    [SerializeField, Min(0.01f)] float minimumBurstInterval = 0.04f;
    [SerializeField, Min(0.01f)] float maximumBurstInterval = 0.08f;
    [SerializeField, Range(0f, 1f)]
    float additionalBurstChance = 0.55f;
    [SerializeField, Range(1, 32)] int activationBurstCount = 24;

    [Header("Placement")]
    [SerializeField, Min(0f)] float anchorJitter = 0.045f;
    [SerializeField, Min(0f)] float cameraFacingOffset = 0.13f;
    [SerializeField, Min(0.01f)] float minimumLifetime = 0.09f;
    [SerializeField, Min(0.01f)] float maximumLifetime = 0.23f;
    [SerializeField, Min(0.01f)] float minimumSize = 0.24f;
    [SerializeField, Min(0.01f)] float maximumSize = 0.58f;
    [SerializeField, Min(1)] int maximumParticlesPerBone = 6;

    [Header("Lightning Slash")]
    [SerializeField, Range(0f, 8f)] float slashLightningIntensity = 6.2f;
    [SerializeField, Range(1, 4)] int slashParticlesPerSample = 3;
    [SerializeField, Min(1)] int maximumSlashParticles = 48;
    [SerializeField, Min(0.01f)] float minimumSlashLifetime = 0.08f;
    [SerializeField, Min(0.01f)] float maximumSlashLifetime = 0.16f;
    [SerializeField, Min(0.01f)] float minimumSlashSize = 0.2f;
    [SerializeField, Min(0.01f)] float maximumSlashSize = 0.34f;
    [SerializeField, Min(0f)] float slashPositionJitter = 0.045f;
    [SerializeField, Range(0f, 1f)] float slashTopBandStart = 0.82f;
    [SerializeField, Range(0f, 1f)] float slashTopBandEnd = 1f;

    const string EffectObjectName = "VFX_MonkCyanLightningAura";
    const string SlashEffectObjectName = "VFX_MonkCyanLightningSlash";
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

    sealed class BoneEmitterState
    {
        public Transform Bone;
        public GameObject EffectObject;
        public RedLightningSpriteEmitter Emitter;
    }

    MonkElementSelection elementSelection;
    DarkKnightDarkSlashVfx slashVfx;
    MonkStaffCombat staffCombat;
    Animator characterAnimator;
    Camera targetCamera;
    GameObject slashEffectObject;
    RedLightningSpriteEmitter slashEmitter;
    readonly List<Transform> bodyBones = new();
    readonly List<BoneEmitterState> boneEmitters = new();
    float activatedAt;
    float nextBurstTime;
    float currentVisibility;
    bool auraActive;
    bool subscribed;
    int lastObservedSlashSampleSerial = -1;
    bool hasPreviousSlashVisualSegment;
    Vector3 previousSlashVisualBase;
    Vector3 previousSlashVisualTip;

    public Texture2D LightningAtlas => lightningAtlas;
    public Color Tint => tint;
    public float AuraIntensity => auraIntensity;
    public Color LightningSlashTint => lightningSlashTint;
    public Color CurrentSlashTint => slashVfx != null
        ? slashVfx.RibbonTint
        : Color.white;
    public float SlashLightningIntensity => slashLightningIntensity;
    public int SlashParticlesPerSample => slashParticlesPerSample;
    public int MaximumSlashParticles => maximumSlashParticles;
    public float SlashTopBandStart => slashTopBandStart;
    public float SlashTopBandEnd => slashTopBandEnd;
    public bool HasSlashLightningEmitter => slashEmitter != null;
    public int LiveSlashParticleCount =>
        slashEmitter != null && slashEmitter.ParticleSystem != null
            ? slashEmitter.ParticleSystem.particleCount
            : 0;
    public int SlashParticleEmissionCount { get; private set; }
    public int SlashTrajectoryAlignedEmissionCount { get; private set; }
    public Vector3 LastSlashTrajectoryDirection { get; private set; }
    public float LastSlashParticleRotationDegrees { get; private set; }
    public bool IsAuraActive => auraActive;
    public float CurrentVisibility => currentVisibility;
    public int ActivationCount { get; private set; }
    public int BodyEmitterCount => boneEmitters.Count;
    public float MinimumBodyEmitterWorldScale =>
        GetEmitterWorldScaleRange().x;
    public float MaximumBodyEmitterWorldScale =>
        GetEmitterWorldScaleRange().y;
    public bool IsRuntimeReady =>
        elementSelection != null &&
        slashVfx != null &&
        staffCombat != null &&
        characterAnimator != null &&
        lightningAtlas != null &&
        boneEmitters.Count > 0 &&
        slashEmitter != null;
    public int LiveParticleCount
    {
        get
        {
            int count = 0;
            for (int index = 0; index < boneEmitters.Count; index++)
            {
                RedLightningSpriteEmitter emitter =
                    boneEmitters[index].Emitter;
                if (emitter != null && emitter.ParticleSystem != null)
                    count += emitter.ParticleSystem.particleCount;
            }

            return count;
        }
    }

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

        if (Application.isPlaying)
            ApplySelectedElement();
    }

    public void ConfigureSlashLightning(
        float intensity,
        int particlesPerSample,
        int particleLimit,
        float lifetimeMinimum,
        float lifetimeMaximum,
        float sizeMinimum,
        float sizeMaximum,
        float positionJitter,
        float topBandStart,
        float topBandEnd)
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
        slashPositionJitter = Mathf.Max(0f, positionJitter);
        slashTopBandStart = Mathf.Clamp01(topBandStart);
        slashTopBandEnd = Mathf.Clamp(
            topBandEnd,
            slashTopBandStart,
            1f);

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

        float visibility = fadeInDuration <= 0f
            ? 1f
            : Mathf.SmoothStep(
                0f,
                1f,
                Mathf.Clamp01(
                    (Time.time - activatedAt) / fadeInDuration));
        currentVisibility = visibility;
        float visibleIntensity = auraIntensity * visibility;
        for (int index = 0; index < boneEmitters.Count; index++)
        {
            boneEmitters[index].Emitter.SetEmissionIntensity(
                visibleIntensity);
        }

        UpdateBursts(visibility);
    }

    void LateUpdate()
    {
        if (auraActive)
            UpdateSlashLightning();
    }

    void OnValidate()
    {
        auraIntensity = Mathf.Max(0f, auraIntensity);
        whiteCoreStrength = Mathf.Clamp01(whiteCoreStrength);
        fadeInDuration = Mathf.Max(0f, fadeInDuration);
        minimumBurstInterval = Mathf.Max(0.01f, minimumBurstInterval);
        maximumBurstInterval = Mathf.Max(
            minimumBurstInterval,
            maximumBurstInterval);
        activationBurstCount = Mathf.Max(1, activationBurstCount);
        minimumLifetime = Mathf.Max(0.01f, minimumLifetime);
        maximumLifetime = Mathf.Max(minimumLifetime, maximumLifetime);
        minimumSize = Mathf.Max(0.01f, minimumSize);
        maximumSize = Mathf.Max(minimumSize, maximumSize);
        maximumParticlesPerBone = Mathf.Max(1, maximumParticlesPerBone);
        slashLightningIntensity = Mathf.Max(0f, slashLightningIntensity);
        slashParticlesPerSample = Mathf.Clamp(slashParticlesPerSample, 1, 4);
        maximumSlashParticles = Mathf.Max(1, maximumSlashParticles);
        minimumSlashLifetime = Mathf.Max(0.01f, minimumSlashLifetime);
        maximumSlashLifetime = Mathf.Max(
            minimumSlashLifetime,
            maximumSlashLifetime);
        minimumSlashSize = Mathf.Max(0.01f, minimumSlashSize);
        maximumSlashSize = Mathf.Max(minimumSlashSize, maximumSlashSize);
        slashPositionJitter = Mathf.Max(0f, slashPositionJitter);
        slashTopBandStart = Mathf.Clamp01(slashTopBandStart);
        slashTopBandEnd = Mathf.Clamp(
            slashTopBandEnd,
            slashTopBandStart,
            1f);
    }

    void ResolveReferences()
    {
        if (elementSelection == null)
            elementSelection = GetComponent<MonkElementSelection>();
        if (slashVfx == null)
            slashVfx = GetComponent<DarkKnightDarkSlashVfx>();
        if (staffCombat == null)
            staffCombat = GetComponent<MonkStaffCombat>();
        if (characterAnimator == null)
            characterAnimator = GetComponentInChildren<Animator>();
        if (targetCamera == null)
            targetCamera = Camera.main;
        if (bodyBones.Count == 0)
            CollectBodyBones();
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
        {
            Activate();
        }
        else
        {
            Deactivate(true);
        }
    }

    void ApplySlashTint(MonkElement element)
    {
        if (slashVfx == null)
            slashVfx = GetComponent<DarkKnightDarkSlashVfx>();
        if (slashVfx == null)
            return;

        slashVfx.SetRibbonTint(
            element == MonkElement.Lightning
                ? lightningSlashTint
                : Color.white);
    }

    void CreateEffects()
    {
        CreateSlashEmitter();
        RemoveInvalidEmitterStates();
        for (int index = 0; index < bodyBones.Count; index++)
        {
            Transform bone = bodyBones[index];
            if (bone == null || HasEmitterForBone(bone))
                continue;

            boneEmitters.Add(CreateEmitterForBone(bone));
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
            lightningSlashTint,
            slashLightningIntensity,
            0f,
            maximumSlashParticles,
            minimumSlashLifetime,
            maximumSlashLifetime,
            minimumSlashSize,
            maximumSlashSize,
            false,
            whiteCoreStrength);
        slashEmitter.SetAtlasOverride(lightningAtlas);

        if (activateAfterConfiguration)
            slashEffectObject.SetActive(true);
    }

    BoneEmitterState CreateEmitterForBone(Transform bone)
    {
        string objectName = $"{EffectObjectName}_{bone.name}";
        Transform existing = bone.Find(objectName);
        bool activateAfterConfiguration = existing == null;
        GameObject effectObject;
        RedLightningSpriteEmitter emitter;
        if (existing != null)
        {
            effectObject = existing.gameObject;
            emitter = effectObject.GetComponent<RedLightningSpriteEmitter>();
        }
        else
        {
            effectObject = new GameObject(objectName);
            effectObject.SetActive(false);
            effectObject.transform.SetParent(bone, false);
            effectObject.AddComponent<ParticleSystem>();
            emitter = effectObject.AddComponent<RedLightningSpriteEmitter>();
        }

        if (emitter == null)
            emitter = effectObject.AddComponent<RedLightningSpriteEmitter>();

        effectObject.transform.SetParent(bone, false);
        effectObject.transform.localPosition = Vector3.zero;
        effectObject.transform.localRotation = Quaternion.identity;
        effectObject.transform.localScale = Vector3.one;
        emitter.ConfigureAura(
            Vector3.zero,
            Vector3.one * 0.01f,
            tint,
            auraIntensity,
            0f,
            maximumParticlesPerBone,
            minimumLifetime,
            maximumLifetime,
            minimumSize,
            maximumSize,
            false,
            whiteCoreStrength);
        emitter.SetAtlasOverride(lightningAtlas);

        if (activateAfterConfiguration)
            effectObject.SetActive(true);

        return new BoneEmitterState
        {
            Bone = bone,
            EffectObject = effectObject,
            Emitter = emitter,
        };
    }

    void Activate()
    {
        CreateEffects();
        if (auraActive)
            return;

        for (int index = 0; index < boneEmitters.Count; index++)
        {
            RedLightningSpriteEmitter emitter =
                boneEmitters[index].Emitter;
            emitter.Play();
            emitter.SetEmissionIntensity(0f);
        }
        slashEmitter?.Play();
        lastObservedSlashSampleSerial =
            slashVfx != null ? slashVfx.RibbonSampleSerial : -1;
        hasPreviousSlashVisualSegment = false;

        auraActive = true;
        activatedAt = Time.time;
        nextBurstTime = activatedAt;
        currentVisibility = 0f;
        ActivationCount++;
        EmitActivationBurst();
    }

    void Deactivate(bool clearParticles)
    {
        auraActive = false;
        currentVisibility = 0f;
        for (int index = 0; index < boneEmitters.Count; index++)
        {
            RedLightningSpriteEmitter emitter =
                boneEmitters[index].Emitter;
            if (emitter != null)
                emitter.Stop(clearParticles);
        }
        slashEmitter?.Stop(clearParticles);
        lastObservedSlashSampleSerial = -1;
        hasPreviousSlashVisualSegment = false;
    }

    void UpdateSlashLightning()
    {
        if (slashEmitter == null ||
            slashVfx == null ||
            staffCombat == null ||
            !slashVfx.IsSlashTrailEmitting)
        {
            lastObservedSlashSampleSerial = -1;
            hasPreviousSlashVisualSegment = false;
            return;
        }

        int sampleSerial = slashVfx.RibbonSampleSerial;
        if (sampleSerial <= 0 ||
            sampleSerial == lastObservedSlashSampleSerial)
        {
            return;
        }

        if (!staffCombat.TryGetWeaponSweepSegment(
                out Vector3 staffBase,
                out Vector3 staffTip))
        {
            return;
        }

        float visualScale = Mathf.Max(1f, slashVfx.PrimaryRibbonTipScale);
        Vector3 centre = (staffBase + staffTip) * 0.5f;
        Vector3 halfSegment = (staffTip - staffBase) * 0.5f * visualScale;
        Vector3 visualBase = centre - halfSegment;
        Vector3 visualTip = centre + halfSegment;
        OrderSlashVisualSegmentBottomToTop(ref visualBase, ref visualTip);
        lastObservedSlashSampleSerial = sampleSerial;
        if (!hasPreviousSlashVisualSegment)
        {
            previousSlashVisualBase = visualBase;
            previousSlashVisualTip = visualTip;
            hasPreviousSlashVisualSegment = true;
            return;
        }

        Vector3 previousCentre =
            (previousSlashVisualBase + previousSlashVisualTip) * 0.5f;
        Vector3 centreTrajectory = centre - previousCentre;
        for (int index = 0; index < slashParticlesPerSample; index++)
        {
            float bandProgress =
                (index + Random.value) / slashParticlesPerSample;
            float alongSegment = Mathf.Lerp(
                slashTopBandStart,
                slashTopBandEnd,
                bandProgress);
            Vector3 previousPoint = Vector3.Lerp(
                previousSlashVisualBase,
                previousSlashVisualTip,
                alongSegment);
            Vector3 currentPoint = Vector3.Lerp(
                visualBase,
                visualTip,
                alongSegment);
            Vector3 trajectory = currentPoint - previousPoint;
            if (trajectory.sqrMagnitude <= 0.000001f)
                trajectory = centreTrajectory;
            if (trajectory.sqrMagnitude <= 0.000001f)
                continue;

            Vector3 worldPosition = Vector3.Lerp(
                previousPoint,
                currentPoint,
                Random.value);
            worldPosition += Random.insideUnitSphere * slashPositionJitter;
            Vector3 localPosition =
                slashEffectObject.transform.InverseTransformPoint(
                    worldPosition);
            float rotationDegrees =
                CalculateSlashBillboardRotationDegrees(trajectory);
            slashEmitter.EmitAtLocalPositionAndRotation(
                localPosition,
                rotationDegrees,
                Random.Range(0.85f, 1.15f));
            SlashParticleEmissionCount++;
            SlashTrajectoryAlignedEmissionCount++;
            LastSlashTrajectoryDirection = trajectory.normalized;
            LastSlashParticleRotationDegrees = rotationDegrees;
        }

        previousSlashVisualBase = visualBase;
        previousSlashVisualTip = visualTip;
    }

    void OrderSlashVisualSegmentBottomToTop(
        ref Vector3 visualBase,
        ref Vector3 visualTip)
    {
        if (targetCamera == null)
            targetCamera = Camera.main;
        Vector3 screenUp = targetCamera != null
            ? targetCamera.transform.up
            : Vector3.up;
        if (Vector3.Dot(visualTip - visualBase, screenUp) >= 0f)
            return;

        (visualBase, visualTip) = (visualTip, visualBase);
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

    void UpdateBursts(float visibility)
    {
        if (boneEmitters.Count == 0 || Time.time < nextBurstTime)
            return;

        int count = Random.value < additionalBurstChance * visibility
            ? 2
            : 1;
        for (int index = 0; index < count; index++)
            EmitAtRandomBone(Mathf.Lerp(0.82f, 1f, visibility));

        nextBurstTime = Time.time + Random.Range(
            Mathf.Min(minimumBurstInterval, maximumBurstInterval),
            Mathf.Max(minimumBurstInterval, maximumBurstInterval));
    }

    void EmitActivationBurst()
    {
        if (boneEmitters.Count == 0)
            return;

        for (int index = 0; index < activationBurstCount; index++)
            EmitAtBone(boneEmitters[index % boneEmitters.Count], 1f);
    }

    void EmitAtRandomBone(float sizeMultiplier)
    {
        if (boneEmitters.Count == 0)
            return;

        EmitAtBone(
            boneEmitters[Random.Range(0, boneEmitters.Count)],
            sizeMultiplier);
    }

    void EmitAtBone(BoneEmitterState state, float sizeMultiplier)
    {
        if (state == null ||
            state.Bone == null ||
            state.EffectObject == null ||
            state.Emitter == null)
        {
            return;
        }

        Vector3 worldPosition =
            state.Bone.position + Random.insideUnitSphere * anchorJitter;
        if (targetCamera == null)
            targetCamera = Camera.main;
        if (targetCamera != null)
        {
            Vector3 towardCamera =
                targetCamera.transform.position - worldPosition;
            if (towardCamera.sqrMagnitude > 0.0001f)
            {
                worldPosition +=
                    towardCamera.normalized * cameraFacingOffset;
            }
        }

        Vector3 localPosition =
            state.EffectObject.transform.InverseTransformPoint(
                worldPosition);
        state.Emitter.EmitAtLocalPosition(localPosition, sizeMultiplier);
    }

    bool HasEmitterForBone(Transform bone)
    {
        for (int index = 0; index < boneEmitters.Count; index++)
        {
            if (boneEmitters[index].Bone == bone)
                return true;
        }

        return false;
    }

    void RemoveInvalidEmitterStates()
    {
        for (int index = boneEmitters.Count - 1; index >= 0; index--)
        {
            BoneEmitterState state = boneEmitters[index];
            if (state == null ||
                state.Bone == null ||
                state.EffectObject == null ||
                state.Emitter == null)
            {
                boneEmitters.RemoveAt(index);
            }
        }
    }

    Vector2 GetEmitterWorldScaleRange()
    {
        float minimum = float.PositiveInfinity;
        float maximum = 0f;
        for (int index = 0; index < boneEmitters.Count; index++)
        {
            GameObject effectObject = boneEmitters[index].EffectObject;
            if (effectObject == null)
                continue;

            Vector3 scale = effectObject.transform.lossyScale;
            float smallestAxis = Mathf.Min(
                Mathf.Abs(scale.x),
                Mathf.Abs(scale.y),
                Mathf.Abs(scale.z));
            float largestAxis = Mathf.Max(
                Mathf.Abs(scale.x),
                Mathf.Abs(scale.y),
                Mathf.Abs(scale.z));
            minimum = Mathf.Min(minimum, smallestAxis);
            maximum = Mathf.Max(maximum, largestAxis);
        }

        if (float.IsPositiveInfinity(minimum))
            minimum = 0f;
        return new Vector2(minimum, maximum);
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
