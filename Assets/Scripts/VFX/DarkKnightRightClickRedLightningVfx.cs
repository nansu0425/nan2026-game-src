using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
[DefaultExecutionOrder(522)]
[AddComponentMenu("NAN2026/VFX/Dark Knight Q Red Lightning Aura")]
public sealed class DarkKnightRightClickRedLightningVfx : MonoBehaviour
{
    [Header("Q Aura")]
    [SerializeField, Min(0.1f)] float auraDuration = 10f;
    [SerializeField, Min(0f)] float fadeInDuration = 0.15f;
    [SerializeField, Min(0f)] float fadeOutDuration = 0.6f;

    [Header("Burst Timing")]
    [SerializeField, Min(0.01f)] float minimumBurstInterval = 0.035f;
    [SerializeField, Min(0.01f)] float maximumBurstInterval = 0.07f;
    [SerializeField, Range(0f, 1f)]
    float additionalBurstChance = 0.65f;
    [SerializeField, Range(1, 32)] int activationBurstCount = 25;
    [SerializeField, Min(0f)] float anchorJitter = 0.05f;
    [SerializeField, Min(0f)] float cameraFacingOffset = 0.14f;

    [Header("Lightning")]
    [SerializeField, ColorUsage(true, true)]
    Color tint = new(1f, 0.12f, 0.06f, 1f);
    [SerializeField, Range(0f, 8f)] float auraIntensity = 6.2f;
    [SerializeField, Range(0f, 1f)] float whiteCoreStrength = 0.9f;
    [SerializeField, Min(0.01f)] float minimumLifetime = 0.09f;
    [SerializeField, Min(0.01f)] float maximumLifetime = 0.24f;
    [SerializeField, Min(0.01f)] float minimumSize = 0.25f;
    [SerializeField, Min(0.01f)] float maximumSize = 0.6f;
    [SerializeField, Min(1)] int maximumParticlesPerBone = 6;

    const string EffectObjectName = "VFX_QRedLightningAura";
    const string LegacyEffectObjectName =
        "VFX_RightClickBodyLightning";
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
        "ball_r"
    };

    sealed class BoneEmitterState
    {
        public Transform Bone;
        public GameObject EffectObject;
        public RedLightningSpriteEmitter Emitter;
    }

    WebGLTestPlayerController playerController;
    Camera targetCamera;
    Animator characterAnimator;
    readonly List<Transform> bodyBones = new();
    readonly List<BoneEmitterState> boneEmitters = new();
    float nextBurstTime;
    float auraStartedAt;
    float auraEndsAt;
    float currentVisibility;
    bool auraActive;
    bool subscribed;
    int activationCount;

    public bool IsSkillActive => auraActive;
    public bool IsAuraActive => auraActive;
    public float CurrentVisibility => currentVisibility;
    public float RemainingDuration =>
        auraActive
            ? Mathf.Max(0f, auraEndsAt - Time.time)
            : 0f;
    public int ActivationCount => activationCount;
    public bool HasBodyAnchor => bodyBones.Count > 0;
    public int BodyEmitterCount => boneEmitters.Count;
    public int LiveParticleCount
    {
        get
        {
            int particleCount = 0;
            for (int index = 0; index < boneEmitters.Count; index++)
            {
                RedLightningSpriteEmitter boneEmitter =
                    boneEmitters[index].Emitter;
                if (boneEmitter != null &&
                    boneEmitter.ParticleSystem != null)
                {
                    particleCount +=
                        boneEmitter.ParticleSystem.particleCount;
                }
            }

            return particleCount;
        }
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
        StopEffect(true);
    }

    void OnDisable()
    {
        Unsubscribe();
        StopEffect(true);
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

        UpdateEffect();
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
        {
            if (characterAnimator != null && characterAnimator.isHuman)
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

            if (characterAnimator != null)
            {
                for (int index = 0;
                    index < GenericBodyBoneNames.Length;
                    index++)
                {
                    AddBodyBone(
                        GenericBodyBoneNames[index]);
                }
            }
        }

        DisableLegacyRootEmitter();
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

    void AddBodyBone(HumanBodyBones humanBodyBone)
    {
        Transform bone =
            characterAnimator.GetBoneTransform(humanBodyBone);
        if (bone != null && !bodyBones.Contains(bone))
            bodyBones.Add(bone);
    }

    void AddBodyBone(string boneName)
    {
        Transform bone =
            FindDescendantByName(
                characterAnimator.transform,
                boneName);
        if (bone != null && !bodyBones.Contains(bone))
            bodyBones.Add(bone);
    }

    void DisableLegacyRootEmitter()
    {
        if (characterAnimator == null ||
            bodyBones.Contains(characterAnimator.transform))
        {
            return;
        }

        DisableLegacyEmitter(
            characterAnimator.transform.Find(
                LegacyEffectObjectName));
        DisableLegacyEmitter(
            characterAnimator.transform.Find(
                $"{LegacyEffectObjectName}_" +
                characterAnimator.transform.name));
    }

    static void DisableLegacyEmitter(Transform legacyEffect)
    {
        if (legacyEffect == null)
            return;

        RedLightningSpriteEmitter legacyEmitter =
            legacyEffect.GetComponent<RedLightningSpriteEmitter>();
        if (legacyEmitter != null)
            legacyEmitter.Stop(true);
        legacyEffect.gameObject.SetActive(false);
    }

    void CreateEffects()
    {
        RemoveInvalidEmitterStates();

        for (int index = 0; index < bodyBones.Count; index++)
        {
            Transform bone = bodyBones[index];
            if (bone == null || HasEmitterForBone(bone))
                continue;

            boneEmitters.Add(CreateEmitterForBone(bone));
        }
    }

    BoneEmitterState CreateEmitterForBone(Transform bone)
    {
        string objectName = $"{EffectObjectName}_{bone.name}";
        bool activateAfterConfiguration = false;
        Transform existing = bone.Find(objectName);
        if (existing == null)
        {
            existing = bone.Find(
                $"{LegacyEffectObjectName}_{bone.name}");
            if (existing != null)
                existing.name = objectName;
        }
        GameObject effectObject;
        RedLightningSpriteEmitter emitter;

        if (existing != null)
        {
            effectObject = existing.gameObject;
            emitter =
                effectObject.GetComponent<RedLightningSpriteEmitter>();
        }
        else
        {
            effectObject = new GameObject(EffectObjectName);
            effectObject.name = objectName;
            effectObject.SetActive(false);
            effectObject.transform.SetParent(bone, false);
            effectObject.AddComponent<ParticleSystem>();
            emitter =
                effectObject.AddComponent<RedLightningSpriteEmitter>();
            activateAfterConfiguration = true;
        }

        if (emitter == null)
            emitter = effectObject.AddComponent<RedLightningSpriteEmitter>();

        Transform effectTransform = effectObject.transform;
        if (effectTransform.parent != bone)
            effectTransform.SetParent(bone, false);
        effectTransform.localPosition = Vector3.zero;
        effectTransform.localRotation = Quaternion.identity;
        effectTransform.localScale = Vector3.one;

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

        if (activateAfterConfiguration)
            effectObject.SetActive(true);

        return new BoneEmitterState
        {
            Bone = bone,
            EffectObject = effectObject,
            Emitter = emitter
        };
    }

    void BeginEffect()
    {
        CreateEffects();
        for (int index = 0; index < boneEmitters.Count; index++)
        {
            RedLightningSpriteEmitter boneEmitter =
                boneEmitters[index].Emitter;
            boneEmitter.Play();
            boneEmitter.SetEmissionIntensity(0f);
        }

        auraStartedAt = Time.time;
        auraEndsAt = auraStartedAt + Mathf.Max(0.1f, auraDuration);
        nextBurstTime = auraStartedAt;
        auraActive = true;
        currentVisibility = 0f;
        activationCount++;
        EmitActivationBurst();
    }

    void UpdateEffect()
    {
        float age = Time.time - auraStartedAt;
        float remaining = auraEndsAt - Time.time;
        float visibility =
            CalculateVisibility(age, remaining);
        currentVisibility = visibility;
        float intensity = auraIntensity * visibility;
        for (int index = 0; index < boneEmitters.Count; index++)
        {
            boneEmitters[index].Emitter.SetEmissionIntensity(intensity);
        }

        UpdateBursts(visibility);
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

    void UpdateBursts(float visibility)
    {
        if (boneEmitters.Count == 0 ||
            Time.time < nextBurstTime)
        {
            return;
        }

        int burstCount = 1 + Mathf.FloorToInt(visibility * 1.1f);
        if (Random.value < additionalBurstChance * visibility)
        {
            burstCount++;
        }

        float sizeMultiplier =
            Mathf.Lerp(0.8f, 1f, visibility);
        for (int index = 0; index < burstCount; index++)
            EmitAtRandomBone(sizeMultiplier);

        float minimumInterval =
            Mathf.Min(minimumBurstInterval, maximumBurstInterval);
        float maximumInterval =
            Mathf.Max(minimumBurstInterval, maximumBurstInterval);
        nextBurstTime =
            Time.time +
            Random.Range(
                Mathf.Min(minimumInterval, maximumInterval),
                Mathf.Max(minimumInterval, maximumInterval));
    }

    void EmitActivationBurst()
    {
        if (boneEmitters.Count == 0)
            return;

        for (int index = 0; index < activationBurstCount; index++)
        {
            BoneEmitterState state =
                boneEmitters[index % boneEmitters.Count];
            EmitAtBone(state, 1f);
        }
    }

    void EmitAtRandomBone(float sizeMultiplier)
    {
        if (boneEmitters.Count == 0)
            return;

        EmitAtBone(
            boneEmitters[Random.Range(0, boneEmitters.Count)],
            sizeMultiplier);
    }

    void EmitAtBone(
        BoneEmitterState state,
        float sizeMultiplier)
    {
        if (state == null ||
            state.Bone == null ||
            state.EffectObject == null ||
            state.Emitter == null)
        {
            return;
        }

        Vector3 worldPosition =
            state.Bone.position +
            Random.insideUnitSphere * anchorJitter;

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
        state.Emitter.EmitAtLocalPosition(
            localPosition,
            sizeMultiplier);
    }

    void StopEffect(bool clearParticles)
    {
        auraActive = false;
        auraStartedAt = 0f;
        auraEndsAt = 0f;
        currentVisibility = 0f;
        for (int index = 0; index < boneEmitters.Count; index++)
        {
            RedLightningSpriteEmitter boneEmitter =
                boneEmitters[index].Emitter;
            if (boneEmitter != null)
                boneEmitter.Stop(clearParticles);
        }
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
