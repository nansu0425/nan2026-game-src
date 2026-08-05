using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// White variant of the Sorceress meteor's SubUV smoke. The bell uses its
/// radial burst while Monk IceSpike reuses the same authored smoke as a
/// directional trail. Separate runtime materials keep the meteor unchanged.
/// </summary>
public static class MonkTempleBellRadialSmoke
{
    const int PrewarmCountPerVariant = 2;
    const string ShaderResourcePath =
        "VFX/Meteor/Imported/P_Smoke_C/Shaders/" +
        "SorceressMeteorRadialSmoke";
    const string RoundTextureResourcePath =
        "VFX/Meteor/Imported/P_Fire_Big/Textures/T_Smoke_A";
    const string WispTextureResourcePath =
        "VFX/Meteor/Imported/P_Fire_Big/Textures/T_Smoke_Wisp";
    const string NoiseTextureResourcePath =
        "VFX/Meteor/Imported/P_Smoke_C/Textures/T_Smoke_B";
    const int WispParticleCount = 144;
    const int RoundVolumeParticleCount = 48;
    const int NoiseParticleCount = 72;
    const float RadialSpreadMultiplier = 1.5f;
    const float BellSmokeSizeMultiplier = 0.7f;
    const float BellSmokeSpeedMultiplier = 3f;
    const float SpeedCurveDistanceFactor = 0.8204f;
    const float IceParticleCountMultiplier = 1.5f;

    static bool loadAttempted;
    static Shader smokeShader;
    static Texture2D roundSmokeTexture;
    static Texture2D wispSmokeTexture;
    static Texture2D noiseSmokeTexture;
    static Material wispSmokeMaterial;
    static Material roundSmokeMaterial;
    static Material noiseSmokeMaterial;
    static Material iceWispSmokeMaterial;
    static Material iceNoiseSmokeMaterial;
    static Queue<MonkTempleBellRadialSmokePoolItem> availableNeutral = new();
    static Queue<MonkTempleBellRadialSmokePoolItem> availableIce = new();
    static List<MonkTempleBellRadialSmokePoolItem> all = new();

    public static int PoolSize => all.Count;

    public static void PreloadAssets()
    {
        EnsureAssets();
    }

    public static void Prewarm(float effectRadius, float bellDiameter)
    {
        if (!EnsureAssets())
            return;
        EnsurePooledVariant(false, effectRadius, bellDiameter);
        EnsurePooledVariant(true, effectRadius, bellDiameter);
    }

    public static MonkTempleBellRadialSmokePoolItem Play(
        Vector3 worldPosition,
        float effectRadius,
        float bellDiameter,
        bool iceVariant,
        float lifetime)
    {
        if (!EnsureAssets())
            return null;
        MonkTempleBellRadialSmokePoolItem item = Acquire(
            iceVariant,
            effectRadius,
            bellDiameter);
        if (item == null)
            return null;
        item.Restart(worldPosition, lifetime);
        return item;
    }

    static void EnsurePooledVariant(
        bool iceVariant,
        float effectRadius,
        float bellDiameter)
    {
        int variantCount = 0;
        for (int index = 0; index < all.Count; index++)
        {
            if (all[index] != null &&
                all[index].MatchesConfiguration(
                    iceVariant,
                    effectRadius,
                    bellDiameter))
            {
                variantCount++;
            }
        }
        while (variantCount < PrewarmCountPerVariant)
        {
            MonkTempleBellRadialSmokePoolItem item = CreatePooledItem(
                iceVariant,
                effectRadius,
                bellDiameter);
            if (item == null)
                break;
            ReturnToPool(item);
            variantCount++;
        }
    }

    static MonkTempleBellRadialSmokePoolItem Acquire(
        bool iceVariant,
        float effectRadius,
        float bellDiameter)
    {
        Queue<MonkTempleBellRadialSmokePoolItem> queue = iceVariant
            ? availableIce
            : availableNeutral;
        int availableCount = queue.Count;
        for (int index = 0; index < availableCount; index++)
        {
            MonkTempleBellRadialSmokePoolItem item = queue.Dequeue();
            if (item == null)
                continue;
            if (!item.MatchesConfiguration(
                    iceVariant,
                    effectRadius,
                    bellDiameter))
            {
                queue.Enqueue(item);
                continue;
            }
            item.gameObject.SetActive(true);
            return item;
        }

        MonkTempleBellRadialSmokePoolItem created = CreatePooledItem(
            iceVariant,
            effectRadius,
            bellDiameter);
        if (created != null)
            created.gameObject.SetActive(true);
        return created;
    }

    static MonkTempleBellRadialSmokePoolItem CreatePooledItem(
        bool iceVariant,
        float effectRadius,
        float bellDiameter)
    {
        GameObject root = new(
            iceVariant
                ? "MonkTempleBellIceRadialSmoke_Pooled"
                : "MonkTempleBellRadialSmoke_Pooled")
        {
            hideFlags = HideFlags.DontSave,
        };
        UnityEngine.Object.DontDestroyOnLoad(root);
        MonkTempleBellRadialSmokePoolItem item =
            root.AddComponent<MonkTempleBellRadialSmokePoolItem>();
        item.Prepare(iceVariant, effectRadius, bellDiameter);
        all.Add(item);
        return item;
    }

    internal static void ReturnToPool(
        MonkTempleBellRadialSmokePoolItem item)
    {
        if (item == null || !item.gameObject.activeSelf)
            return;
        item.StopForPool();
        item.gameObject.SetActive(false);
        (item.IceVariant ? availableIce : availableNeutral).Enqueue(item);
    }

    public static ParticleSystem CreateDirectionalEmitter(Transform root)
    {
        if (root == null || !EnsureAssets())
            return null;

        GameObject particleObject = new("BellSmoke_IceSpikeDirectional");
        particleObject.transform.SetParent(root, false);
        ParticleSystem particles =
            particleObject.AddComponent<ParticleSystem>();
        particles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = particles.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 0.05f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.stopAction = ParticleSystemStopAction.None;
        main.maxParticles = 1024;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.42f, 0.9f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.32f, 0.9f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            -Mathf.PI,
            Mathf.PI);
        main.startColor = Color.white;
        main.gravityModifier = 0f;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = false;
        emission.rateOverTime = 0f;
        emission.rateOverDistance = 0f;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = false;

        ConfigureLifetimeModules(particles, false);
        ConfigureTextureSheet(particles, true);
        ConfigureRenderer(
            particles,
            wispSmokeMaterial,
            false,
            0.2f);
        ParticleSystemRenderer renderer =
            particles.GetComponent<ParticleSystemRenderer>();
        renderer.sortingOrder = 5;
        particles.Play(true);
        return particles;
    }

    public static void EmitDirectionalPuff(
        ParticleSystem particles,
        Vector3 position,
        Vector3 direction,
        float growth,
        bool endpoint,
        float coneHalfAngle)
    {
        if (particles == null)
            return;

        Vector3 forward = Vector3.ProjectOnPlane(direction, Vector3.up);
        if (forward.sqrMagnitude <= 0.0001f)
            forward = Vector3.forward;
        forward.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
        float visualScale = Mathf.Lerp(0.8f, 1.45f, Mathf.Clamp01(growth));
        int particleCount = endpoint ? 14 : 5;
        float safeConeHalfAngle = Mathf.Clamp(coneHalfAngle, 0f, 85f);
        int seed = unchecked(
            particles.GetInstanceID() * 397 ^
            Mathf.RoundToInt(position.sqrMagnitude * 131f) ^
            particles.particleCount * 17);
        DeterministicRandom random = new(seed);

        for (int index = 0; index < particleCount; index++)
        {
            float coneProgress = particleCount <= 1
                ? 0.5f
                : index / (particleCount - 1f);
            float coneAngle = Mathf.Lerp(
                -safeConeHalfAngle,
                safeConeHalfAngle,
                coneProgress) +
                NextRange(ref random, -4f, 4f);
            Vector3 coneDirection = Quaternion.AngleAxis(
                coneAngle,
                Vector3.up) * forward;
            float forwardSpeed = NextRange(ref random, 2.2f, 4.4f);
            float upwardSpeed = NextRange(ref random, 0.38f, 1.1f);
            ParticleSystem.EmitParams emit = new()
            {
                position = position +
                    right * NextRange(ref random, -0.14f, 0.14f) +
                    forward * NextRange(ref random, -0.06f, 0.14f) +
                    Vector3.up * NextRange(ref random, 0.05f, 0.25f),
                velocity = coneDirection * forwardSpeed +
                    Vector3.up * upwardSpeed,
                startLifetime = NextRange(ref random, 0.42f, 0.9f),
                startSize = NextRange(ref random, 0.32f, 0.9f) *
                    visualScale,
                startColor = Color.white
            };
            particles.Emit(emit, 1);
        }
    }

    public static void Spawn(
        Transform root,
        float effectRadius,
        float bellDiameter,
        bool iceVariant = false)
    {
        if (root == null || !EnsureAssets())
            return;

        float safeRadius = Mathf.Max(0.1f, effectRadius);
        float safeDiameter = Mathf.Max(0.1f, bellDiameter);
        float movementScale = Mathf.Max(
            safeRadius / 4f,
            safeDiameter / 3.2f);
        movementScale = Mathf.Max(0.5f, movementScale);
        float visualScale = Mathf.Max(
            Mathf.Min(safeRadius, 3f) / 4f,
            safeDiameter / 3.2f);
        visualScale = Mathf.Max(0.5f, visualScale);
        float countMultiplier = iceVariant
            ? IceParticleCountMultiplier
            : 1f;
        int wispCount = Mathf.RoundToInt(
            WispParticleCount * countMultiplier);
        int roundCount = Mathf.RoundToInt(
            RoundVolumeParticleCount * countMultiplier);
        int noiseCount = Mathf.RoundToInt(
            NoiseParticleCount * countMultiplier);

        CreateEmitter(
            root,
            "BellSmoke_RadialWisp_SubUV",
            iceVariant ? iceWispSmokeMaterial : wispSmokeMaterial,
            wispCount,
            1f / BellSmokeSpeedMultiplier,
            2f / BellSmokeSpeedMultiplier,
            0.6f * visualScale * BellSmokeSizeMultiplier,
            2f * visualScale * BellSmokeSizeMultiplier,
            6.4f * movementScale * RadialSpreadMultiplier,
            7.6f * movementScale * RadialSpreadMultiplier,
            0.12f * visualScale,
            0.72f * visualScale,
            safeRadius,
            true,
            true,
            0.18f,
            iceVariant,
            0x5A17);
        if (!iceVariant)
        {
            CreateEmitter(
                root,
                "BellSmoke_InnerVolume_SubUV",
                roundSmokeMaterial,
                roundCount,
                0.7f / BellSmokeSpeedMultiplier,
                1.3f / BellSmokeSpeedMultiplier,
                0.45f * visualScale * BellSmokeSizeMultiplier,
                1.25f * visualScale * BellSmokeSizeMultiplier,
                5.8f * movementScale * RadialSpreadMultiplier,
                6.8f * movementScale * RadialSpreadMultiplier,
                0.08f * visualScale,
                0.45f * visualScale,
                safeRadius * 0.55f,
                true,
                false,
                0.12f,
                false,
                0x41D3);
        }
        CreateEmitter(
            root,
            "BellSmoke_Detail",
            iceVariant ? iceNoiseSmokeMaterial : noiseSmokeMaterial,
            noiseCount,
            0.1f / BellSmokeSpeedMultiplier,
            1.5f / BellSmokeSpeedMultiplier,
            0.56f * visualScale * BellSmokeSizeMultiplier,
            1.56f * visualScale * BellSmokeSizeMultiplier,
            6.6f * movementScale * RadialSpreadMultiplier,
            7.4f * movementScale * RadialSpreadMultiplier,
            0.08f * visualScale,
            0.54f * visualScale,
            safeRadius,
            false,
            false,
            0.06f,
            iceVariant,
            0x2C91);
    }

    static bool EnsureAssets()
    {
        if (loadAttempted)
        {
            return smokeShader != null &&
                   roundSmokeTexture != null &&
                   wispSmokeTexture != null &&
                   noiseSmokeTexture != null &&
                   wispSmokeMaterial != null &&
                   roundSmokeMaterial != null &&
                   noiseSmokeMaterial != null &&
                   iceWispSmokeMaterial != null &&
                   iceNoiseSmokeMaterial != null;
        }

        loadAttempted = true;
        smokeShader = Resources.Load<Shader>(ShaderResourcePath);
        if (smokeShader == null)
        {
            smokeShader = Shader.Find(
                "NAN2026/VFX/SorceressMeteorRadialSmoke");
        }
        roundSmokeTexture = Resources.Load<Texture2D>(
            RoundTextureResourcePath);
        wispSmokeTexture = Resources.Load<Texture2D>(
            WispTextureResourcePath);
        noiseSmokeTexture = Resources.Load<Texture2D>(
            NoiseTextureResourcePath);
        if (smokeShader == null ||
            roundSmokeTexture == null ||
            wispSmokeTexture == null ||
            noiseSmokeTexture == null)
        {
            Debug.LogWarning(
                "[MonkTempleBellRadialSmoke] Smoke assets could not " +
                "be loaded.");
            return false;
        }

        wispSmokeMaterial = CreateMaterial(
            "M_MonkTempleBellSmoke_Wisp_SubUV_Runtime",
            wispSmokeTexture,
            new Color(0.76f, 0.77f, 0.78f, 1f),
            1f,
            0.18f,
            1.35f,
            8,
            8,
            3005);
        roundSmokeMaterial = CreateMaterial(
            "M_MonkTempleBellSmoke_InnerVolume_Runtime",
            roundSmokeTexture,
            new Color(0.72f, 0.73f, 0.74f, 1f),
            0.42f,
            0.22f,
            1.25f,
            8,
            8,
            3004);
        noiseSmokeMaterial = CreateMaterial(
            "M_MonkTempleBellSmoke_Detail_Runtime",
            noiseSmokeTexture,
            new Color(0.62f, 0.63f, 0.64f, 1f),
            0.72f,
            0.06f,
            1f,
            1,
            1,
            3004);
        iceWispSmokeMaterial = CreateMaterial(
            "M_MonkTempleBellIceSmoke_Wisp_SubUV_Runtime",
            wispSmokeTexture,
            new Color(0.98f, 0.99f, 1f, 1f),
            1f,
            0.18f,
            1.35f,
            8,
            8,
            3005);
        iceNoiseSmokeMaterial = CreateMaterial(
            "M_MonkTempleBellIceSmoke_Detail_Runtime",
            noiseSmokeTexture,
            new Color(0.92f, 0.96f, 1f, 1f),
            0.78f,
            0.06f,
            1f,
            1,
            1,
            3004);
        return true;
    }

    static Material CreateMaterial(
        string materialName,
        Texture baseTexture,
        Color tint,
        float opacity,
        float noiseStrength,
        float noiseTiling,
        int columns,
        int rows,
        int renderQueue)
    {
        Material material = new(smokeShader)
        {
            name = materialName,
            hideFlags = HideFlags.HideAndDontSave,
            renderQueue = renderQueue
        };
        material.SetTexture("_BaseMap", baseTexture);
        material.SetTexture("_NoiseMap", noiseSmokeTexture);
        material.SetColor("_TintColor", tint);
        material.SetFloat("_Opacity", opacity);
        material.SetFloat("_NoiseStrength", noiseStrength);
        material.SetFloat("_NoiseTiling", noiseTiling);
        material.SetFloat("_EdgeSoftness", 0.075f);
        material.SetFloat("_DepthFadeDistance", 0.62f);
        material.SetFloat("_SheetColumns", columns);
        material.SetFloat("_SheetRows", rows);
        material.SetFloat(
            "_ZTest",
            (float)CompareFunction.LessEqual);
        return material;
    }

    static void CreateEmitter(
        Transform root,
        string objectName,
        Material material,
        int particleCount,
        float minimumLifetime,
        float maximumLifetime,
        float minimumSize,
        float maximumSize,
        float minimumSpeed,
        float maximumSpeed,
        float minimumHeight,
        float maximumHeight,
        float maximumTravelRadius,
        bool animateSubUv,
        bool stretchAlongVelocity,
        float sortingFudge,
        bool brightWhite,
        int seedSalt)
    {
        GameObject particleObject = new(objectName);
        particleObject.transform.SetParent(root, false);
        particleObject.transform.localPosition = Vector3.up * 0.08f;
        ParticleSystem particles =
            particleObject.AddComponent<ParticleSystem>();
        particles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = particles.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 0.05f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.stopAction = ParticleSystemStopAction.None;
        main.maxParticles = particleCount;
        main.startLifetime = new ParticleSystem.MinMaxCurve(
            minimumLifetime,
            maximumLifetime);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(
            minimumSize,
            maximumSize);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            -Mathf.PI,
            Mathf.PI);
        main.gravityModifier = 0f;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = false;
        emission.rateOverTime = 0f;
        emission.rateOverDistance = 0f;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = false;

        ConfigureLifetimeModules(particles, brightWhite);
        ConfigureTextureSheet(particles, animateSubUv);
        ConfigureRenderer(
            particles,
            material,
            stretchAlongVelocity,
            sortingFudge);

        particles.Play(true);
        EmitRadialParticles(
            particles,
            particleCount,
            minimumLifetime,
            maximumLifetime,
            minimumSize,
            maximumSize,
            minimumSpeed,
            maximumSpeed,
            minimumHeight,
            maximumHeight,
            maximumTravelRadius,
            root.GetInstanceID() ^ seedSalt);
    }

    static void EmitRadialParticles(
        ParticleSystem particles,
        int particleCount,
        float minimumLifetime,
        float maximumLifetime,
        float minimumSize,
        float maximumSize,
        float minimumSpeed,
        float maximumSpeed,
        float minimumHeight,
        float maximumHeight,
        float maximumTravelRadius,
        int seed)
    {
        DeterministicRandom random = new(seed);
        Vector3 center = particles.transform.position;
        float angleStep = Mathf.PI * 2f / Mathf.Max(1, particleCount);
        float safeTravelRadius = Mathf.Max(0.1f, maximumTravelRadius);
        for (int index = 0; index < particleCount; index++)
        {
            float jitter = NextRange(ref random, -0.035f, 0.035f);
            float angle = (index + jitter) * angleStep;
            Vector3 direction = new(
                Mathf.Cos(angle),
                0f,
                Mathf.Sin(angle));
            float lifetime = NextRange(
                ref random,
                minimumLifetime,
                maximumLifetime);
            float authoredSpeedRange = maximumSpeed - minimumSpeed;
            float authoredSpeed = NextRange(
                ref random,
                minimumSpeed + authoredSpeedRange * 0.35f,
                minimumSpeed + authoredSpeedRange * 0.65f);
            float particleSize = NextRange(
                ref random,
                minimumSize,
                maximumSize);
            float finalParticleRadius = particleSize * 1.5f;
            float availableCenterDistance = Mathf.Max(
                0.05f,
                safeTravelRadius - finalParticleRadius);
            float targetDistance = availableCenterDistance * NextRange(
                ref random,
                0.95f,
                1f);
            float radiusLimitedSpeed = targetDistance /
                Mathf.Max(
                    lifetime * SpeedCurveDistanceFactor,
                    0.0001f);
            float speed = Mathf.Min(authoredSpeed, radiusLimitedSpeed);
            float height = NextRange(
                ref random,
                minimumHeight,
                maximumHeight);
            float upwardSpeed = NextRange(
                ref random,
                0.22f,
                0.48f);

            ParticleSystem.EmitParams emit = new()
            {
                position = center + Vector3.up * height,
                velocity = direction * speed + Vector3.up * upwardSpeed,
                startLifetime = lifetime,
                startSize = particleSize,
                startColor = Color.white
            };
            particles.Emit(emit, 1);
        }
    }

    static float NextRange(
        ref DeterministicRandom random,
        float minimum,
        float maximum)
    {
        return Mathf.Lerp(minimum, maximum, random.Next01());
    }

    struct DeterministicRandom
    {
        uint state;

        public DeterministicRandom(int seed)
        {
            state = unchecked((uint)seed);
            if (state == 0u)
                state = 0x6D2B79F5u;
        }

        public float Next01()
        {
            uint value = state;
            value ^= value << 13;
            value ^= value >> 17;
            value ^= value << 5;
            state = value;
            return (value & 0x00FFFFFFu) / 16777216f;
        }
    }

    static void ConfigureLifetimeModules(
        ParticleSystem particles,
        bool brightWhite)
    {
        ParticleSystem.SizeOverLifetimeModule size =
            particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 1f),
                new Keyframe(0.25f, 1.45f),
                new Keyframe(0.6f, 2.25f),
                new Keyframe(0.88f, 3f),
                new Keyframe(1f, 3f)));

        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        Gradient gradient = new();
        GradientColorKey[] colorKeys = brightWhite
            ? new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(
                    new Color(0.98f, 0.99f, 1f),
                    0.7f),
                new GradientColorKey(
                    new Color(0.92f, 0.96f, 1f),
                    1f),
            }
            : new[]
            {
                new GradientColorKey(
                    new Color(0.96f, 0.97f, 0.98f),
                    0f),
                new GradientColorKey(
                    new Color(0.88f, 0.89f, 0.9f),
                    0.7f),
                new GradientColorKey(
                    new Color(0.76f, 0.77f, 0.78f),
                    1f),
            };
        gradient.SetKeys(
            colorKeys,
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(0.84f, 0.065f),
                new GradientAlphaKey(0.72f, 0.5f),
                new GradientAlphaKey(0f, 1f)
            });
        color.color = new ParticleSystem.MinMaxGradient(gradient);

        ParticleSystem.VelocityOverLifetimeModule velocity =
            particles.velocityOverLifetime;
        velocity.enabled = true;
        velocity.speedModifier = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 1f),
                new Keyframe(0.35f, 1f),
                new Keyframe(0.65f, 0.96f),
                new Keyframe(0.82f, 0.48f),
                new Keyframe(1f, 0.12f)));
    }

    static void ConfigureTextureSheet(
        ParticleSystem particles,
        bool animateSubUv)
    {
        ParticleSystem.TextureSheetAnimationModule sheet =
            particles.textureSheetAnimation;
        sheet.enabled = animateSubUv;
        if (!animateSubUv)
            return;

        sheet.mode = ParticleSystemAnimationMode.Grid;
        sheet.numTilesX = 8;
        sheet.numTilesY = 8;
        sheet.animation = ParticleSystemAnimationType.WholeSheet;
        sheet.timeMode = ParticleSystemAnimationTimeMode.Lifetime;
        sheet.cycleCount = 1;
        sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.08f);
        sheet.frameOverTime = new ParticleSystem.MinMaxCurve(
            1f,
            AnimationCurve.Linear(0f, 0f, 1f, 0.999f));
    }

    static void ConfigureRenderer(
        ParticleSystem particles,
        Material material,
        bool stretchAlongVelocity,
        float sortingFudge)
    {
        ParticleSystemRenderer renderer =
            particles.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = stretchAlongVelocity
            ? ParticleSystemRenderMode.Stretch
            : ParticleSystemRenderMode.Billboard;
        if (stretchAlongVelocity)
        {
            renderer.lengthScale = 0.9f;
            renderer.velocityScale = 0.045f;
            renderer.cameraVelocityScale = 0f;
        }
        renderer.alignment = ParticleSystemRenderSpace.View;
        renderer.sortMode = ParticleSystemSortMode.Distance;
        renderer.sortingFudge = sortingFudge;
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        loadAttempted = false;
        smokeShader = null;
        roundSmokeTexture = null;
        wispSmokeTexture = null;
        noiseSmokeTexture = null;
        wispSmokeMaterial = null;
        roundSmokeMaterial = null;
        noiseSmokeMaterial = null;
        iceWispSmokeMaterial = null;
        iceNoiseSmokeMaterial = null;
        availableNeutral = new Queue<MonkTempleBellRadialSmokePoolItem>();
        availableIce = new Queue<MonkTempleBellRadialSmokePoolItem>();
        all = new List<MonkTempleBellRadialSmokePoolItem>();
    }
}

[DisallowMultipleComponent]
[AddComponentMenu("")]
public sealed class MonkTempleBellRadialSmokePoolItem : MonoBehaviour
{
    sealed class ParticleSnapshot
    {
        public ParticleSystem System;
        public ParticleSystem.Particle[] Template;
        public ParticleSystem.Particle[] Replay;
        public int Count;
    }

    readonly List<ParticleSnapshot> snapshots = new();
    float elapsed;
    float lifetime;
    bool prepared;

    public bool IceVariant { get; private set; }
    public float EffectRadius { get; private set; }
    public float BellDiameter { get; private set; }

    public bool MatchesConfiguration(
        bool iceVariant,
        float effectRadius,
        float bellDiameter)
    {
        return IceVariant == iceVariant &&
               Mathf.Approximately(
                   EffectRadius,
                   Mathf.Max(0.1f, effectRadius)) &&
               Mathf.Approximately(
                   BellDiameter,
                   Mathf.Max(0.1f, bellDiameter));
    }

    public void Prepare(
        bool iceVariant,
        float effectRadius,
        float bellDiameter)
    {
        if (prepared)
            return;

        IceVariant = iceVariant;
        EffectRadius = Mathf.Max(0.1f, effectRadius);
        BellDiameter = Mathf.Max(0.1f, bellDiameter);
        MonkTempleBellRadialSmoke.Spawn(
            transform,
            EffectRadius,
            BellDiameter,
            iceVariant);
        ParticleSystem[] systems =
            GetComponentsInChildren<ParticleSystem>(true);
        for (int systemIndex = 0;
            systemIndex < systems.Length;
            systemIndex++)
        {
            ParticleSystem particles = systems[systemIndex];
            int count = particles.particleCount;
            ParticleSystem.Particle[] template =
                new ParticleSystem.Particle[Mathf.Max(1, count)];
            count = particles.GetParticles(template);
            for (int particleIndex = 0;
                particleIndex < count;
                particleIndex++)
            {
                ParticleSystem.Particle particle = template[particleIndex];
                particle.position = particles.transform.InverseTransformPoint(
                    particle.position);
                particle.velocity = particles.transform.InverseTransformDirection(
                    particle.velocity);
                template[particleIndex] = particle;
            }

            ParticleSystem.MainModule main = particles.main;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            particles.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
            snapshots.Add(new ParticleSnapshot
            {
                System = particles,
                Template = template,
                Replay = new ParticleSystem.Particle[template.Length],
                Count = count,
            });
        }
        prepared = true;
    }

    public void Restart(Vector3 worldPosition, float effectLifetime)
    {
        transform.position = worldPosition;
        elapsed = 0f;
        lifetime = Mathf.Max(0.05f, effectLifetime);
        for (int snapshotIndex = 0;
            snapshotIndex < snapshots.Count;
            snapshotIndex++)
        {
            ParticleSnapshot snapshot = snapshots[snapshotIndex];
            if (snapshot.System == null)
                continue;
            snapshot.System.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
            Array.Copy(
                snapshot.Template,
                snapshot.Replay,
                snapshot.Count);
            snapshot.System.SetParticles(snapshot.Replay, snapshot.Count);
            snapshot.System.Play(false);
        }
    }

    void Update()
    {
        elapsed += Time.deltaTime;
        if (elapsed >= lifetime)
            MonkTempleBellRadialSmoke.ReturnToPool(this);
    }

    public void StopForPool()
    {
        elapsed = 0f;
        for (int index = 0; index < snapshots.Count; index++)
        {
            snapshots[index].System?.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
        }
    }
}
