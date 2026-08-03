using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Reusable anticipation VFX for the Sorceress's quick casting-hand spells.
/// The short cast is split into three readable beats: a body burst, energy
/// gathering along the arm, and a bright hand focus immediately before fire.
/// All renderers and particle systems are built once and replayed.
/// </summary>
[DisallowMultipleComponent]
public sealed class SorceressHandChargeVfx : MonoBehaviour
{
    enum ChargeStyle
    {
        Fire,
        Lightning,
    }

    const int FireRingCount = 2;
    const int FireRingPointCount = 32;
    const int FireGatherStreakCount = 4;
    const int FireStreakPointCount = 9;
    const int LightningActivationBurstCount = 25;
    const int LightningMaximumParticles = 72;
    const int LightningMaximumBonePathLength = 32;
    const float LightningAnchorJitter = 0.05f;
    const float LightningCameraFacingOffset = 0.14f;
    const float LightningIntensity = 6.2f;
    const float LightningWhiteCoreStrength = 0.9f;
    const float LightningMinimumLifetime = 0.09f;
    const float LightningMaximumLifetime = 0.24f;
    const float LightningMinimumSize = 0.25f;
    const float LightningMaximumSize = 0.6f;
    const string SorceressLightningShaderPath =
        "VFX/LightningCharge/SorceressLightningSprite";
    const string SorceressLightningAtlasPath =
        "VFX/LightningCharge/Textures/SorceressThinLightningAtlas";

    static readonly Color SorceressLightningTint =
        new(0.06f, 0.64f, 1f, 1f);

    static readonly HumanBodyBones[] LightningBodyBoneIds =
    {
        HumanBodyBones.Hips,
        HumanBodyBones.Spine,
        HumanBodyBones.Chest,
        HumanBodyBones.UpperChest,
        HumanBodyBones.Neck,
        HumanBodyBones.Head,
        HumanBodyBones.LeftShoulder,
        HumanBodyBones.RightShoulder,
        HumanBodyBones.LeftUpperArm,
        HumanBodyBones.RightUpperArm,
        HumanBodyBones.LeftLowerArm,
        HumanBodyBones.RightLowerArm,
        HumanBodyBones.LeftHand,
        HumanBodyBones.RightHand,
        HumanBodyBones.LeftUpperLeg,
        HumanBodyBones.RightUpperLeg,
        HumanBodyBones.LeftLowerLeg,
        HumanBodyBones.RightLowerLeg,
        HumanBodyBones.LeftFoot,
        HumanBodyBones.RightFoot,
        HumanBodyBones.LeftToes,
        HumanBodyBones.RightToes,
    };

    readonly List<ParticleSystem> fireParticles = new();
    readonly List<LineRenderer> fireBurstRings = new();
    readonly List<LineRenderer> fireGatherStreaks = new();
    readonly List<Transform> lightningBodyBones = new();
    readonly ParticleSystem.Particle[] lightningParticles =
        new ParticleSystem.Particle[LightningMaximumParticles];
    readonly Transform[] lightningSourceBones =
        new Transform[LightningMaximumParticles];
    readonly Vector3[] lightningSourceLocalOffsets =
        new Vector3[LightningMaximumParticles];
    readonly Transform[,] lightningBonePaths =
        new Transform[
            LightningMaximumParticles,
            LightningMaximumBonePathLength];
    readonly int[] lightningBonePathLengths =
        new int[LightningMaximumParticles];
    readonly List<Transform> lightningSourceAncestors = new(32);
    readonly List<Transform> lightningTargetAncestors = new(32);

    ChargeStyle style;
    Transform hand;
    Transform bodyAnchor;
    Transform orientationRoot;
    Transform fireCore;
    Transform fireShell;
    MeshRenderer fireCoreRenderer;
    MeshRenderer fireShellRenderer;
    ParticleSystem fireBodyGlow;
    ParticleSystem fireBodyFlames;
    ParticleSystem fireGatheringEmbers;
    ParticleSystem fireHandFlames;
    RedLightningSpriteEmitter lightningEmitter;
    Material lightningMaterial;
    Camera targetCamera;
    Vector3 castDirection = Vector3.forward;
    float playbackDuration;
    float elapsed;
    int lightningSequence;
    int activeLightningParticleCount;
    bool playing;

    public bool IsPlaying => playing;

    public static SorceressHandChargeVfx CreateFire(
        Transform rightHand,
        Material coreMaterial,
        Material shellMaterial,
        Material trailMaterial,
        Material flameMaterial,
        Material glowMaterial,
        Material emberMaterial)
    {
        if (rightHand == null ||
            coreMaterial == null ||
            shellMaterial == null)
        {
            return null;
        }

        SorceressHandChargeVfx effect = CreateRoot(
            rightHand,
            "SorceressFireHandCharge_Pooled");
        effect.style = ChargeStyle.Fire;
        effect.BuildFire(
            coreMaterial,
            shellMaterial,
            trailMaterial,
            flameMaterial,
            glowMaterial,
            emberMaterial);
        effect.HideVisuals();
        return effect;
    }

    public static SorceressHandChargeVfx CreateLightning(
        Transform castingHand)
    {
        if (castingHand == null)
            return null;

        SorceressHandChargeVfx effect = CreateRoot(
            castingHand,
            "SorceressLightningHandCharge_Pooled");
        effect.style = ChargeStyle.Lightning;
        effect.BuildLightning();
        effect.HideVisuals();
        return effect;
    }

    static SorceressHandChargeVfx CreateRoot(
        Transform rightHand,
        string objectName)
    {
        GameObject root = new(objectName)
        {
            hideFlags = HideFlags.DontSave,
        };
        Animator animator = rightHand.GetComponentInParent<Animator>();
        Transform resolvedBodyAnchor = ResolveBodyAnchor(animator, rightHand);
        Transform resolvedOrientationRoot =
            animator != null ? animator.transform : rightHand.root;
        root.transform.SetParent(resolvedBodyAnchor, false);
        root.transform.localPosition = Vector3.zero;
        root.transform.localRotation = Quaternion.identity;
        root.transform.localScale = Vector3.one;

        SorceressHandChargeVfx effect =
            root.AddComponent<SorceressHandChargeVfx>();
        effect.hand = rightHand;
        effect.bodyAnchor = resolvedBodyAnchor;
        effect.orientationRoot = resolvedOrientationRoot;
        effect.targetCamera = Camera.main;
        effect.ResolveLightningBodyBones(animator);
        return effect;
    }

    static Transform ResolveBodyAnchor(Animator animator, Transform fallback)
    {
        if (animator != null && animator.isHuman)
        {
            Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            if (chest != null)
                return chest;

            Transform spine = animator.GetBoneTransform(HumanBodyBones.Spine);
            if (spine != null)
                return spine;
        }

        if (animator != null)
        {
            Transform[] transforms =
                animator.GetComponentsInChildren<Transform>(true);
            foreach (Transform candidate in transforms)
            {
                if (candidate.name == "mixamorig:Spine2" ||
                    candidate.name == "Spine2")
                {
                    return candidate;
                }
            }
        }

        return fallback;
    }

    void ResolveLightningBodyBones(Animator animator)
    {
        lightningBodyBones.Clear();
        if (animator != null && animator.isHuman)
        {
            foreach (HumanBodyBones boneId in LightningBodyBoneIds)
            {
                Transform bone = animator.GetBoneTransform(boneId);
                AddLightningBodyBone(bone);
            }
        }

        if (lightningBodyBones.Count == 0 && animator != null)
        {
            Transform[] transforms =
                animator.GetComponentsInChildren<Transform>(true);
            foreach (Transform candidate in transforms)
            {
                string lowerName = candidate.name.ToLowerInvariant();
                if (lowerName.Contains("hips") ||
                    lowerName.Contains("spine") ||
                    lowerName.Contains("neck") ||
                    lowerName.Contains("head") ||
                    lowerName.Contains("shoulder") ||
                    lowerName.Contains("arm") ||
                    lowerName.Contains("hand") ||
                    lowerName.Contains("upleg") ||
                    lowerName.Contains("leg") ||
                    lowerName.Contains("foot") ||
                    lowerName.Contains("toe"))
                {
                    AddLightningBodyBone(candidate);
                }
            }
        }

        AddLightningBodyBone(bodyAnchor);
        AddLightningBodyBone(hand);
    }

    void AddLightningBodyBone(Transform bone)
    {
        if (bone != null && !lightningBodyBones.Contains(bone))
            lightningBodyBones.Add(bone);
    }

    public void Play(float duration, Vector3 worldDirection)
    {
        playbackDuration = Mathf.Max(0.05f, duration);
        elapsed = 0f;
        castDirection = Vector3.ProjectOnPlane(worldDirection, Vector3.up);
        if (castDirection.sqrMagnitude <= 0.0001f)
            castDirection = hand != null ? hand.forward : Vector3.forward;
        castDirection.Normalize();
        playing = true;

        UpdateWorldTransform();
        if (style == ChargeStyle.Fire)
        {
            StartFireParticles();
            SetFireRenderersEnabled(true);
            UpdateFire(0f);
            return;
        }

        lightningSequence++;
        StartLightning();
    }

    public void StopImmediately()
    {
        playing = false;
        HideVisuals();
    }

    void Update()
    {
        if (!playing)
            return;
        if (hand == null || bodyAnchor == null)
        {
            StopImmediately();
            return;
        }

        elapsed += Mathf.Max(0f, Time.deltaTime);
        float progress = Mathf.Clamp01(
            elapsed / Mathf.Max(0.05f, playbackDuration));
        UpdateWorldTransform();

        if (style == ChargeStyle.Fire)
            UpdateFire(progress);
        else
            UpdateLightning(progress);

        if (elapsed + 0.0001f >= playbackDuration)
            StopImmediately();
    }

    void OnDisable()
    {
        playing = false;
        HideVisuals();
    }

    void OnDestroy()
    {
        if (lightningMaterial == null)
            return;

        if (Application.isPlaying)
            Destroy(lightningMaterial);
        else
            DestroyImmediate(lightningMaterial);
        lightningMaterial = null;
    }

    void UpdateWorldTransform()
    {
        if (hand == null || bodyAnchor == null)
            return;

        transform.position = bodyAnchor.position;
        transform.rotation = orientationRoot != null
            ? orientationRoot.rotation
            : Quaternion.identity;
        Vector3 inheritedScale = bodyAnchor.lossyScale;
        transform.localScale = new Vector3(
            SafeInverseScale(inheritedScale.x),
            SafeInverseScale(inheritedScale.y),
            SafeInverseScale(inheritedScale.z));
    }

    void BuildFire(
        Material coreMaterial,
        Material shellMaterial,
        Material trailMaterial,
        Material flameMaterial,
        Material glowMaterial,
        Material emberMaterial)
    {
        fireCoreRenderer = CreateSphere(
            "FireChargeCore",
            coreMaterial,
            out fireCore,
            43);
        fireShellRenderer = CreateSphere(
            "FireChargeShell",
            shellMaterial,
            out fireShell,
            42);

        if (trailMaterial != null)
        {
            BuildFireBurstRings(trailMaterial);
            BuildFireGatherStreaks(trailMaterial);
        }

        if (glowMaterial != null)
        {
            fireBodyGlow = CreateFireBodyGlow(glowMaterial);
            fireParticles.Add(fireBodyGlow);
        }
        if (flameMaterial != null)
        {
            fireBodyFlames = CreateFireBodyFlames(flameMaterial);
            fireHandFlames = CreateFireHandFlames(flameMaterial);
            fireParticles.Add(fireBodyFlames);
            fireParticles.Add(fireHandFlames);
        }
        if (emberMaterial != null)
        {
            fireGatheringEmbers = CreateGatheringEmbers(emberMaterial);
            fireParticles.Add(fireGatheringEmbers);
        }
    }

    void BuildFireBurstRings(Material material)
    {
        for (int index = 0; index < FireRingCount; index++)
        {
            LineRenderer renderer = CreateLineRenderer(
                $"FireBodyBurst_{index:00}",
                material,
                FireRingPointCount,
                30 + index);
            renderer.loop = true;
            renderer.widthCurve = new AnimationCurve(
                new Keyframe(0f, 0.35f),
                new Keyframe(0.5f, 1f),
                new Keyframe(1f, 0.35f));
            renderer.colorGradient = CreateFireBurstGradient(index);
            fireBurstRings.Add(renderer);
        }
    }

    void BuildFireGatherStreaks(Material material)
    {
        for (int index = 0; index < FireGatherStreakCount; index++)
        {
            LineRenderer renderer = CreateLineRenderer(
                $"FireGatherStreak_{index:00}",
                material,
                FireStreakPointCount,
                34 + index);
            renderer.widthCurve = new AnimationCurve(
                new Keyframe(0f, 0f),
                new Keyframe(0.16f, 1f),
                new Keyframe(0.72f, 0.78f),
                new Keyframe(1f, 0f));
            renderer.colorGradient = CreateFireGatherGradient(index);
            fireGatherStreaks.Add(renderer);
        }
    }

    static Gradient CreateFireBurstGradient(int index)
    {
        Gradient gradient = new();
        Color edge = index == 0
            ? new Color(1f, 0.16f, 0.01f)
            : new Color(1f, 0.48f, 0.04f);
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(edge, 0f),
                new GradientColorKey(new Color(1f, 0.9f, 0.35f), 0.5f),
                new GradientColorKey(edge, 1f),
            },
            new[]
            {
                new GradientAlphaKey(0.2f, 0f),
                new GradientAlphaKey(1f, 0.15f),
                new GradientAlphaKey(1f, 0.85f),
                new GradientAlphaKey(0.2f, 1f),
            });
        return gradient;
    }

    static Gradient CreateFireGatherGradient(int index)
    {
        Gradient gradient = new();
        Color start = index % 2 == 0
            ? new Color(1f, 0.08f, 0.005f)
            : new Color(1f, 0.34f, 0.015f);
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(start, 0f),
                new GradientColorKey(new Color(1f, 0.58f, 0.06f), 0.58f),
                new GradientColorKey(Color.white, 1f),
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(0.92f, 0.2f),
                new GradientAlphaKey(1f, 0.78f),
                new GradientAlphaKey(0.25f, 1f),
            });
        return gradient;
    }

    LineRenderer CreateLineRenderer(
        string objectName,
        Material material,
        int pointCount,
        int sortingOrder)
    {
        GameObject lineObject = new(objectName)
        {
            hideFlags = HideFlags.DontSave,
        };
        lineObject.transform.SetParent(transform, false);

        LineRenderer renderer = lineObject.AddComponent<LineRenderer>();
        renderer.sharedMaterial = material;
        renderer.useWorldSpace = true;
        renderer.positionCount = pointCount;
        renderer.alignment = LineAlignment.View;
        renderer.textureMode = LineTextureMode.Stretch;
        renderer.numCapVertices = 1;
        renderer.numCornerVertices = 2;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
        renderer.sortingOrder = sortingOrder;
        return renderer;
    }

    MeshRenderer CreateSphere(
        string objectName,
        Material material,
        out Transform sphereTransform,
        int sortingOrder)
    {
        GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.name = objectName;
        sphere.hideFlags = HideFlags.DontSave;
        sphere.transform.SetParent(transform, false);
        sphere.transform.localPosition = Vector3.zero;
        sphere.transform.localRotation = Quaternion.identity;
        sphere.transform.localScale = Vector3.zero;
        sphereTransform = sphere.transform;

        Collider sphereCollider = sphere.GetComponent<Collider>();
        if (sphereCollider != null)
        {
            sphereCollider.enabled = false;
            Destroy(sphereCollider);
        }

        MeshRenderer renderer = sphere.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
        renderer.sortingOrder = sortingOrder;
        return renderer;
    }

    ParticleSystem CreateFireBodyGlow(Material material)
    {
        ParticleSystem particles = CreateParticleSystem(
            "FireBodyBurstGlow",
            material,
            31);
        ParticleSystem.MainModule main = particles.main;
        main.loop = false;
        main.duration = 0.12f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.1f, 0.18f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.25f, 0.6f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.5f, 0.9f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.startColor = new Color(1f, 0.42f, 0.035f, 0.72f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 12;

        ConfigureBurst(particles, 7);
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.42f;
        shape.radiusThickness = 1f;
        ConfigureFade(particles, 0.8f);
        return particles;
    }

    ParticleSystem CreateFireBodyFlames(Material material)
    {
        ParticleSystem particles = CreateParticleSystem(
            "FireBodyBurstFlames",
            material,
            32);
        ParticleSystem.MainModule main = particles.main;
        main.loop = false;
        main.duration = 0.14f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.14f, 0.24f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.45f, 1.05f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.2f, 0.42f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(1f, 0.82f, 0.25f, 0.9f),
            new Color(1f, 0.12f, 0.01f, 0.76f));
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 24;

        ConfigureBurst(particles, 16);
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.52f;
        shape.radiusThickness = 1f;
        ConfigureFade(particles, 1f);
        return particles;
    }

    ParticleSystem CreateGatheringEmbers(Material material)
    {
        ParticleSystem particles = CreateParticleSystem(
            "FireGatheringEmbers",
            material,
            39);
        ParticleSystem.MainModule main = particles.main;
        main.loop = true;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.15f, 0.28f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(-2.1f, -1.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.085f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(1f, 0.92f, 0.35f, 1f),
            new Color(1f, 0.12f, 0.01f, 0.9f));
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 38;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 115f;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.82f;
        shape.radiusThickness = 1f;

        ParticleSystem.NoiseModule noise = particles.noise;
        noise.enabled = true;
        noise.quality = ParticleSystemNoiseQuality.Low;
        noise.strength = new ParticleSystem.MinMaxCurve(0.03f, 0.08f);
        noise.frequency = 1.6f;
        ConfigureFade(particles, 1f);
        return particles;
    }

    ParticleSystem CreateFireHandFlames(Material material)
    {
        ParticleSystem particles = CreateParticleSystem(
            "FireHandFocusFlames",
            material,
            41);
        ParticleSystem.MainModule main = particles.main;
        main.loop = true;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.07f, 0.13f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.02f, 0.18f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.13f, 0.28f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            Color.white,
            new Color(1f, 0.32f, 0.02f, 0.9f));
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 18;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 70f;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.12f;
        shape.radiusThickness = 1f;
        ConfigureFade(particles, 1f);
        return particles;
    }

    ParticleSystem CreateParticleSystem(
        string objectName,
        Material material,
        int sortingOrder)
    {
        GameObject particleObject = new(objectName)
        {
            hideFlags = HideFlags.DontSave,
        };
        particleObject.transform.SetParent(transform, false);
        ParticleSystem particles =
            particleObject.AddComponent<ParticleSystem>();
        particles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystemRenderer renderer =
            particles.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.alignment = ParticleSystemRenderSpace.View;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
        renderer.maxParticleSize = 0.65f;
        renderer.sortingOrder = sortingOrder;
        return particles;
    }

    static void ConfigureBurst(ParticleSystem particles, short count)
    {
        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[]
        {
            new ParticleSystem.Burst(0f, count),
        });
    }

    static void ConfigureFade(ParticleSystem particles, float alpha)
    {
        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(Color.white, 1f),
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(alpha, 0.12f),
                new GradientAlphaKey(alpha * 0.8f, 0.62f),
                new GradientAlphaKey(0f, 1f),
            });
        color.color = gradient;
    }

    void StartFireParticles()
    {
        foreach (ParticleSystem particles in fireParticles)
        {
            if (particles == null)
                continue;

            particles.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
            particles.Play(true);
        }
    }

    void UpdateFire(float progress)
    {
        Vector3 handTarget = GetHandTarget();
        PositionFireParticleEmitters(handTarget);

        float burstProgress = Mathf.Clamp01(progress / 0.34f);
        float burstEnvelope = Mathf.Sin(burstProgress * Mathf.PI);
        UpdateFireBurstRings(burstProgress, burstEnvelope);

        float focus = Mathf.SmoothStep(
            0f,
            1f,
            Mathf.InverseLerp(0.36f, 1f, progress));
        float pulse = 1f + Mathf.Sin(elapsed * 62f) * 0.055f;
        UpdateFireCore(handTarget, focus, pulse);
        UpdateFireGatherStreaks(progress);

        if (fireGatheringEmbers != null)
        {
            ParticleSystem.EmissionModule emission =
                fireGatheringEmbers.emission;
            emission.enabled = progress >= 0.08f && progress <= 0.9f;
        }
        if (fireHandFlames != null)
        {
            ParticleSystem.EmissionModule emission = fireHandFlames.emission;
            emission.enabled = progress >= 0.4f;
        }
    }

    void PositionFireParticleEmitters(Vector3 handTarget)
    {
        if (fireBodyGlow != null)
            fireBodyGlow.transform.position = bodyAnchor.position;
        if (fireBodyFlames != null)
            fireBodyFlames.transform.position = bodyAnchor.position;
        if (fireGatheringEmbers != null)
            fireGatheringEmbers.transform.position = handTarget;
        if (fireHandFlames != null)
            fireHandFlames.transform.position = handTarget;
    }

    void UpdateFireCore(Vector3 handTarget, float focus, float pulse)
    {
        float sharpFocus = focus * focus;
        if (fireCore != null)
        {
            fireCore.position = handTarget;
            fireCore.localScale = Vector3.one *
                Mathf.Lerp(0.035f, 0.28f, sharpFocus) * pulse;
            fireCore.localRotation = Quaternion.Euler(
                elapsed * 120f,
                elapsed * 180f,
                0f);
        }
        if (fireShell != null)
        {
            fireShell.position = handTarget;
            fireShell.localScale = Vector3.one *
                Mathf.Lerp(0.06f, 0.43f, sharpFocus) * pulse;
            fireShell.localRotation = Quaternion.Euler(
                -elapsed * 95f,
                elapsed * 145f,
                elapsed * 60f);
        }
    }

    void UpdateFireBurstRings(float burstProgress, float burstEnvelope)
    {
        GetAxes(out Vector3 right, out Vector3 up, out Vector3 forward);
        Vector3 center = bodyAnchor.position;
        for (int ringIndex = 0;
             ringIndex < fireBurstRings.Count;
             ringIndex++)
        {
            LineRenderer ring = fireBurstRings[ringIndex];
            ring.enabled = burstEnvelope > 0.015f;
            ring.widthMultiplier =
                Mathf.Lerp(0.22f, 0.035f, burstProgress) * burstEnvelope;

            float radius = Mathf.Lerp(
                ringIndex == 0 ? 0.34f : 0.3f,
                ringIndex == 0 ? 0.98f : 0.82f,
                burstProgress);
            Vector3 ringCenter = center +
                (ringIndex == 0
                    ? up * Mathf.Lerp(-0.5f, -0.3f, burstProgress)
                    : up * -0.02f);
            Vector3 axisA = right;
            Vector3 axisB = ringIndex == 0
                ? forward * 0.72f
                : (up * 0.95f + forward * 0.22f).normalized;

            for (int pointIndex = 0;
                 pointIndex < FireRingPointCount;
                 pointIndex++)
            {
                float angle = pointIndex /
                    (float)FireRingPointCount * Mathf.PI * 2f;
                Vector3 point = ringCenter +
                    axisA * (Mathf.Cos(angle) * radius) +
                    axisB * (Mathf.Sin(angle) * radius);
                ring.SetPosition(pointIndex, point);
            }
        }
    }

    void UpdateFireGatherStreaks(float progress)
    {
        for (int streakIndex = 0;
             streakIndex < fireGatherStreaks.Count;
             streakIndex++)
        {
            float startTime = 0.1f + streakIndex * 0.035f;
            float localProgress = Mathf.Clamp01(
                Mathf.InverseLerp(startTime, 0.9f, progress));
            float envelope = Mathf.Sin(localProgress * Mathf.PI);
            LineRenderer streak = fireGatherStreaks[streakIndex];
            streak.enabled = envelope > 0.02f;
            streak.widthMultiplier =
                Mathf.Lerp(0.24f, 0.13f, localProgress) * envelope;

            float segmentCenter = Mathf.SmoothStep(0f, 1f, localProgress);
            float segmentStart = Mathf.Clamp01(segmentCenter - 0.32f);
            float segmentEnd = Mathf.Clamp01(segmentCenter + 0.18f);
            Vector3 source = GetBodySource(streakIndex);
            Vector3 target = GetHandTarget();
            Vector3 control = GetGatherControl(source, target, streakIndex);

            for (int pointIndex = 0;
                 pointIndex < FireStreakPointCount;
                 pointIndex++)
            {
                float pointT = pointIndex / (FireStreakPointCount - 1f);
                float curveT = Mathf.Lerp(segmentStart, segmentEnd, pointT);
                streak.SetPosition(
                    pointIndex,
                    EvaluateQuadratic(source, control, target, curveT));
            }
        }
    }

    void BuildLightning()
    {
        Shader shader = Resources.Load<Shader>(
            SorceressLightningShaderPath);
        if (shader == null)
        {
            shader = Shader.Find(
                "NAN2026/VFX/Sorceress Lightning Sprite");
        }
        if (shader == null)
        {
            Debug.LogWarning(
                "[SorceressLightningCharge] 소서리스 번개 셰이더를 " +
                "찾지 못했습니다.",
                this);
            return;
        }

        lightningMaterial = new Material(shader)
        {
            name = "SorceressLightningCharge_Runtime",
            hideFlags = HideFlags.DontSave,
        };

        GameObject emitterObject = new("SorceressLightningChargeSprites")
        {
            hideFlags = HideFlags.DontSave,
        };
        emitterObject.SetActive(false);
        emitterObject.transform.SetParent(transform, false);
        emitterObject.AddComponent<ParticleSystem>();
        lightningEmitter =
            emitterObject.AddComponent<RedLightningSpriteEmitter>();
        lightningEmitter.SetMaterialOverride(lightningMaterial);
        Texture2D lightningAtlas = Resources.Load<Texture2D>(
            SorceressLightningAtlasPath);
        if (lightningAtlas != null)
            lightningEmitter.SetAtlasOverride(lightningAtlas);
        ConfigureLightningEmitter(
            LightningMinimumLifetime,
            LightningMaximumLifetime);
        emitterObject.SetActive(true);
        lightningEmitter.Stop(true);
    }

    void ConfigureLightningEmitter(
        float minimumLifetime,
        float maximumLifetime)
    {
        lightningEmitter?.ConfigureAura(
            Vector3.zero,
            Vector3.one * 0.01f,
            SorceressLightningTint,
            LightningIntensity,
            0f,
            LightningMaximumParticles,
            minimumLifetime,
            maximumLifetime,
            LightningMinimumSize,
            LightningMaximumSize,
            false,
            LightningWhiteCoreStrength);
    }

    void StartLightning()
    {
        if (lightningEmitter == null)
            return;

        float movingParticleLifetime = Mathf.Max(
            LightningMaximumLifetime,
            playbackDuration + 0.14f);
        ConfigureLightningEmitter(
            movingParticleLifetime,
            movingParticleLifetime);
        lightningEmitter.Play();
        lightningEmitter.SetEmissionIntensity(LightningIntensity);
        EmitLightningActivationBurst();
        CaptureLightningParticlePaths();
    }

    void EmitLightningActivationBurst()
    {
        if (lightningEmitter == null || lightningBodyBones.Count == 0)
            return;

        for (int index = 0;
             index < LightningActivationBurstCount;
             index++)
        {
            Transform bone = GetLightningBodyBone(
                lightningSequence * 7 + index);
            lightningSourceBones[index] = bone;
            Vector3 worldPosition = bone.position +
                Random.insideUnitSphere * LightningAnchorJitter;
            EmitLightningAtWorldPosition(worldPosition);
        }
    }

    void CaptureLightningParticlePaths()
    {
        ParticleSystem particles = lightningEmitter?.ParticleSystem;
        if (particles == null)
        {
            activeLightningParticleCount = 0;
            return;
        }

        activeLightningParticleCount = particles.GetParticles(
            lightningParticles);
        for (int index = 0;
             index < activeLightningParticleCount;
             index++)
        {
            Vector3 worldStart =
                lightningEmitter.transform.TransformPoint(
                    lightningParticles[index].position);
            Transform sourceBone = index < LightningActivationBurstCount
                ? lightningSourceBones[index]
                : bodyAnchor;
            lightningSourceBones[index] = sourceBone;
            lightningSourceLocalOffsets[index] = sourceBone != null
                ? sourceBone.InverseTransformPoint(worldStart)
                : Vector3.zero;
            BuildLightningBonePath(index, sourceBone, hand);

            // The atlas artwork is authored vertically. Particle rotation is
            // stored in degrees, so zero keeps every bolt upright at birth.
            lightningParticles[index].rotation = 0f;
        }

        particles.SetParticles(
            lightningParticles,
            activeLightningParticleCount);
    }

    void UpdateLightning(float progress)
    {
        ParticleSystem particles = lightningEmitter?.ParticleSystem;
        if (particles == null || activeLightningParticleCount <= 0)
        {
            return;
        }

        int particleCount = Mathf.Min(
            particles.GetParticles(lightningParticles),
            activeLightningParticleCount);
        if (particleCount <= 0)
            return;

        // These are the same particles that were emitted on the body at cast
        // start. They stay vertical briefly, then travel through the live
        // skeleton hierarchy to the selected casting hand.
        float travel = Mathf.SmoothStep(
            0f,
            1f,
            Mathf.InverseLerp(0.17f, 0.86f, progress));
        float nextTravel = Mathf.Min(1f, travel + 0.025f);
        for (int index = 0; index < particleCount; index++)
        {
            Vector3 currentWorld = EvaluateLightningBonePath(
                index,
                travel);
            lightningParticles[index].position =
                lightningEmitter.transform.InverseTransformPoint(
                    currentWorld);

            if (travel <= 0.0001f)
            {
                lightningParticles[index].rotation = 0f;
                continue;
            }

            if (targetCamera != null)
            {
                Vector3 nextWorld = EvaluateLightningBonePath(
                    index,
                    nextTravel);
                Vector3 worldDirection =
                    nextWorld - currentWorld;
                if (worldDirection.sqrMagnitude > 0.000001f)
                {
                    float screenX = Vector3.Dot(
                        worldDirection,
                        targetCamera.transform.right);
                    float screenY = Vector3.Dot(
                        worldDirection,
                        targetCamera.transform.up);
                    lightningParticles[index].rotation =
                        -Mathf.Atan2(screenX, screenY) * Mathf.Rad2Deg;
                }
            }
        }

        particles.SetParticles(lightningParticles, particleCount);
    }

    void BuildLightningBonePath(
        int particleIndex,
        Transform sourceBone,
        Transform targetBone)
    {
        lightningBonePathLengths[particleIndex] = 0;
        if (sourceBone == null || targetBone == null)
            return;

        lightningSourceAncestors.Clear();
        lightningTargetAncestors.Clear();
        for (Transform current = sourceBone;
             current != null;
             current = current.parent)
        {
            lightningSourceAncestors.Add(current);
        }
        for (Transform current = targetBone;
             current != null;
             current = current.parent)
        {
            lightningTargetAncestors.Add(current);
        }

        int sourceCommonIndex = -1;
        int targetCommonIndex = -1;
        for (int sourceIndex = 0;
             sourceIndex < lightningSourceAncestors.Count;
             sourceIndex++)
        {
            int targetIndex = lightningTargetAncestors.IndexOf(
                lightningSourceAncestors[sourceIndex]);
            if (targetIndex < 0)
                continue;

            sourceCommonIndex = sourceIndex;
            targetCommonIndex = targetIndex;
            break;
        }

        if (sourceCommonIndex < 0)
        {
            AppendLightningBonePath(particleIndex, sourceBone);
            AppendLightningBonePath(particleIndex, targetBone);
            return;
        }

        for (int index = 0; index <= sourceCommonIndex; index++)
        {
            AppendLightningBonePath(
                particleIndex,
                lightningSourceAncestors[index]);
        }
        for (int index = targetCommonIndex - 1; index >= 0; index--)
        {
            AppendLightningBonePath(
                particleIndex,
                lightningTargetAncestors[index]);
        }
    }

    void AppendLightningBonePath(int particleIndex, Transform bone)
    {
        int pathLength = lightningBonePathLengths[particleIndex];
        if (bone == null ||
            pathLength >= LightningMaximumBonePathLength ||
            pathLength > 0 &&
            lightningBonePaths[particleIndex, pathLength - 1] == bone)
        {
            return;
        }

        lightningBonePaths[particleIndex, pathLength] = bone;
        lightningBonePathLengths[particleIndex] = pathLength + 1;
    }

    Vector3 EvaluateLightningBonePath(int particleIndex, float progress)
    {
        int pathLength = lightningBonePathLengths[particleIndex];
        if (pathLength <= 0)
            return GetHandTarget();
        if (pathLength == 1)
        {
            return Vector3.Lerp(
                GetLightningBonePathPoint(particleIndex, 0),
                GetHandTarget(),
                Mathf.Clamp01(progress));
        }

        float totalDistance = 0f;
        Vector3 previous = GetLightningBonePathPoint(particleIndex, 0);
        for (int index = 1; index < pathLength; index++)
        {
            Vector3 current =
                GetLightningBonePathPoint(particleIndex, index);
            totalDistance += Vector3.Distance(previous, current);
            previous = current;
        }
        if (totalDistance <= 0.0001f)
            return previous;

        float remainingDistance =
            Mathf.Clamp01(progress) * totalDistance;
        previous = GetLightningBonePathPoint(particleIndex, 0);
        for (int index = 1; index < pathLength; index++)
        {
            Vector3 current =
                GetLightningBonePathPoint(particleIndex, index);
            float segmentDistance = Vector3.Distance(previous, current);
            if (remainingDistance <= segmentDistance ||
                index == pathLength - 1)
            {
                float segmentProgress = segmentDistance > 0.0001f
                    ? remainingDistance / segmentDistance
                    : 1f;
                return Vector3.LerpUnclamped(
                    previous,
                    current,
                    Mathf.Clamp01(segmentProgress));
            }

            remainingDistance -= segmentDistance;
            previous = current;
        }

        return previous;
    }

    Vector3 GetLightningBonePathPoint(
        int particleIndex,
        int pathIndex)
    {
        int pathLength = lightningBonePathLengths[particleIndex];
        Transform bone = lightningBonePaths[particleIndex, pathIndex];
        if (bone == null)
            return GetHandTarget();

        if (pathIndex == 0 && bone == lightningSourceBones[particleIndex])
        {
            return bone.TransformPoint(
                lightningSourceLocalOffsets[particleIndex]);
        }
        if (pathIndex == pathLength - 1 && bone == hand)
            return GetHandTarget();

        return OffsetLightningTowardCamera(bone.position);
    }

    Transform GetLightningBodyBone(int index)
    {
        return lightningBodyBones[
            PositiveModulo(index, lightningBodyBones.Count)];
    }

    void EmitLightningAtWorldPosition(Vector3 worldPosition)
    {
        if (lightningEmitter == null)
            return;

        worldPosition = OffsetLightningTowardCamera(worldPosition);

        Vector3 localPosition =
            lightningEmitter.transform.InverseTransformPoint(worldPosition);
        lightningEmitter.EmitAtLocalPosition(localPosition);
    }

    Vector3 OffsetLightningTowardCamera(Vector3 worldPosition)
    {
        if (targetCamera == null)
            targetCamera = Camera.main;
        if (targetCamera == null)
            return worldPosition;

        Vector3 towardCamera =
            targetCamera.transform.position - worldPosition;
        if (towardCamera.sqrMagnitude <= 0.0001f)
            return worldPosition;

        return worldPosition +
            towardCamera.normalized * LightningCameraFacingOffset;
    }

    Vector3 GetBodySource(int index)
    {
        GetAxes(out Vector3 right, out Vector3 up, out Vector3 forward);
        Vector3 center = bodyAnchor.position;
        switch (PositiveModulo(index, 4))
        {
            case 0:
                return center - right * 0.55f - up * 0.56f - forward * 0.08f;
            case 1:
                return center + right * 0.52f - up * 0.42f + forward * 0.12f;
            case 2:
                return center - right * 0.58f + up * 0.16f + forward * 0.08f;
            default:
                return center + right * 0.34f + up * 0.34f - forward * 0.14f;
        }
    }

    Vector3 GetGatherControl(Vector3 source, Vector3 target, int index)
    {
        GetAxes(out Vector3 right, out Vector3 up, out Vector3 forward);
        int patternIndex = PositiveModulo(index, 4);
        float side = patternIndex % 2 == 0 ? -1f : 1f;
        return Vector3.Lerp(source, target, 0.48f) +
            up * (0.18f + patternIndex * 0.035f) +
            right * side * 0.16f +
            forward * ((patternIndex - 1.5f) * 0.055f);
    }

    static Vector3 EvaluateQuadratic(
        Vector3 start,
        Vector3 control,
        Vector3 end,
        float t)
    {
        float inverse = 1f - t;
        return inverse * inverse * start +
               2f * inverse * t * control +
               t * t * end;
    }

    Vector3 GetHandTarget()
    {
        return hand != null
            ? hand.position + castDirection * 0.1f
            : transform.position;
    }

    void GetAxes(out Vector3 right, out Vector3 up, out Vector3 forward)
    {
        Transform axesRoot = orientationRoot != null
            ? orientationRoot
            : bodyAnchor;
        right = axesRoot != null ? axesRoot.right.normalized : Vector3.right;
        up = axesRoot != null ? axesRoot.up.normalized : Vector3.up;
        forward = axesRoot != null
            ? axesRoot.forward.normalized
            : Vector3.forward;
    }

    void HideVisuals()
    {
        SetFireRenderersEnabled(false);
        foreach (ParticleSystem particles in fireParticles)
        {
            if (particles == null)
                continue;

            particles.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        lightningEmitter?.Stop(true);
        activeLightningParticleCount = 0;
    }

    void SetFireRenderersEnabled(bool visible)
    {
        if (fireCoreRenderer != null)
            fireCoreRenderer.enabled = visible;
        if (fireShellRenderer != null)
            fireShellRenderer.enabled = visible;
        foreach (LineRenderer ring in fireBurstRings)
        {
            if (ring != null)
                ring.enabled = visible;
        }
        foreach (LineRenderer streak in fireGatherStreaks)
        {
            if (streak != null)
                streak.enabled = visible;
        }
    }

    static int PositiveModulo(int value, int modulus)
    {
        int result = value % modulus;
        return result < 0 ? result + modulus : result;
    }

    static float SafeInverseScale(float scale)
    {
        float magnitude = Mathf.Abs(scale);
        return magnitude > 0.0001f ? 1f / magnitude : 1f;
    }
}
