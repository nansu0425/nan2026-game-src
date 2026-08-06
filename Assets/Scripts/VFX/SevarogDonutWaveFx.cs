using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Impact visual for one band of Sevarog's triple-donut pattern. The entire
/// gameplay annulus flashes, then dark smoke and soul embers rise from points
/// distributed across the same inner/outer radii.
/// </summary>
public sealed class SevarogDonutWaveFx : MonoBehaviour
{
    static readonly int TintColorId = Shader.PropertyToID("_TintColor");
    static readonly int TintId = Shader.PropertyToID("_Tint");
    static readonly int BrightnessId = Shader.PropertyToID("_Brightness");
    static readonly int OpacityId = Shader.PropertyToID("_Opacity");
    static readonly int HeatColorId = Shader.PropertyToID("_HeatColor");
    static readonly int HeatIntensityId = Shader.PropertyToID("_HeatIntensity");
    static readonly int EmbeddedHeatId = Shader.PropertyToID("_EmbeddedHeat");
    static readonly int IntensityId = Shader.PropertyToID("_Intensity");
    static readonly int ParticleAlphaScaleId =
        Shader.PropertyToID("_ParticleAlphaScale");

    Material smokeMaterial;
    Material emberMaterial;
    readonly List<DecalProjector> groundDecals = new();
    readonly List<ParticleSystem> originalF7SmokeSystems = new();
    readonly List<ParticleSystemRenderer> originalF7SmokeRenderers = new();
    readonly List<float> originalF7SmokeDelays = new();
    float age;
    bool originalF7SmokeStopped;
    const float GroundFlashDuration = 1.72f;
    const float SmokeInitialOpacity = 0.58f;
    const float SmokeFadeInDuration = 0.08f;
    const float SmokeEmissionStopTime = 0.92f;
    const float SmokeFadeOutStart = 0.92f;
    const float SmokeFadeOutEnd = 1.72f;
    const float Lifetime = 1.82f;

    public static GameObject Play(
        Vector3 center,
        float innerRadius,
        float outerRadius,
        Material groundDecalTemplate,
        Material smokeTemplate,
        Material emberTemplate,
        GameObject fallingSmokePrefab,
        GameObject impactPrefab)
    {
        GameObject root = new("Sevarog Donut Soul Eruption");
        root.transform.position = center + Vector3.up * 0.035f;
        SevarogDonutWaveFx effect = root.AddComponent<SevarogDonutWaveFx>();
        effect.Configure(
            Mathf.Max(0f, innerRadius),
            Mathf.Max(innerRadius + 0.1f, outerRadius),
            groundDecalTemplate,
            smokeTemplate,
            emberTemplate,
            fallingSmokePrefab,
            impactPrefab);
        return root;
    }

    void Configure(
        float innerRadius,
        float outerRadius,
        Material groundDecalTemplate,
        Material smokeTemplate,
        Material emberTemplate,
        GameObject fallingSmokePrefab,
        GameObject impactPrefab)
    {
        CreateGroundDecals(innerRadius, outerRadius, groundDecalTemplate);

        float areaWidth = outerRadius - innerRadius;
        int smokeCount = Mathf.Clamp(
            Mathf.CeilToInt(outerRadius * 10f + areaWidth * 10f), 64, 132);
        int boundarySmokeCount = Mathf.Clamp(
            Mathf.CeilToInt(outerRadius * 30f + innerRadius * 16f), 120, 300);
        int emberCount = Mathf.Clamp(
            Mathf.CeilToInt(outerRadius * 2.4f + areaWidth * 2f), 16, 36);

        if (fallingSmokePrefab != null)
        {
            CreateExactF7SmokeCircle(
                fallingSmokePrefab, innerRadius, outerRadius);
        }
        else if (smokeTemplate != null)
        {
            smokeMaterial = new Material(smokeTemplate)
            {
                name = "Sevarog Donut Dark Soul Smoke (Runtime)",
                hideFlags = HideFlags.HideAndDontSave,
            };
            ConfigureSmokeMaterial(smokeMaterial);
            CreateLayer(
                "Dark Smoke Ring",
                smokeMaterial,
                smokeCount,
                innerRadius,
                outerRadius,
                true,
                false);
            CreateLayer(
                "Black Smoke Boundary",
                smokeMaterial,
                boundarySmokeCount,
                innerRadius,
                outerRadius,
                true,
                true);
        }

        if (impactPrefab != null)
            CreateImpactRing(impactPrefab, innerRadius, outerRadius);

        if (emberTemplate != null && impactPrefab == null)
        {
            Shader soulMoteShader = Shader.Find(
                "NAN2026/VFX/Sevarog Soul Mote");
            emberMaterial = soulMoteShader != null
                ? new Material(soulMoteShader)
                : new Material(emberTemplate);
            emberMaterial.name = "Sevarog Donut Soul Embers (Runtime)";
            emberMaterial.hideFlags = HideFlags.HideAndDontSave;
            ConfigureEmberMaterial(emberMaterial);
            CreateLayer(
                "Green Soul Ember Ring",
                emberMaterial,
                emberCount,
                innerRadius,
                outerRadius,
                false,
                false);
        }
    }

    void CreateExactF7SmokeCircle(
        GameObject prefab,
        float innerRadius,
        float outerRadius)
    {
        float width = outerRadius - innerRadius;
        float middle = (innerRadius + outerRadius) * 0.5f;
        float clusterScale = Mathf.Clamp(width * 0.22f, 0.48f, 0.76f);
        int clusterCount = Mathf.Clamp(
            Mathf.CeilToInt(Mathf.PI * 2f * Mathf.Max(1f, middle) /
                (clusterScale * 1.55f)),
            10,
            22);

        for (int index = 0; index < clusterCount; index++)
        {
            float random = Hash01(index, 17.31f);
            float angle = (index + random * 0.34f) * Mathf.PI * 2f /
                clusterCount;
            float radius = middle + Mathf.Lerp(
                -width * 0.13f,
                width * 0.13f,
                Hash01(index, 41.73f));
            Vector3 radial = new(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            GameObject smoke = Instantiate(
                prefab,
                transform.position + radial * radius,
                Quaternion.Euler(0f, random * 360f, 0f),
                transform);
            smoke.name = "F7 Original Black Smoke";
            smoke.transform.localScale = Vector3.one * clusterScale *
                Mathf.Lerp(0.88f, 1.14f, Hash01(index, 73.19f));

            float phase = Mathf.Lerp(0.68f, 0.92f, Hash01(index, 8.57f));
            foreach (ParticleSystem particles in
                     smoke.GetComponentsInChildren<ParticleSystem>(true))
            {
                particles.gameObject.SetActive(true);
                ParticleSystem.MainModule main = particles.main;
                main.loop = true;
                particles.Clear(true);
                particles.Play(true);
                particles.Simulate(phase, true, false, true);
                int particleCount = particles.particleCount;
                if (particleCount > 0)
                {
                    ParticleSystem.Particle[] values =
                        new ParticleSystem.Particle[particleCount];
                    particles.GetParticles(values);
                    for (int particleIndex = 0;
                         particleIndex < particleCount;
                         particleIndex++)
                    {
                        float preservedLifetime = Mathf.Lerp(
                            1.9f,
                            2.16f,
                            Hash01(
                                index * 37 + particleIndex,
                                22.41f));
                        ParticleSystem.Particle value = values[particleIndex];
                        value.velocity *= 0.2f;
                        value.startLifetime = Mathf.Max(
                            value.startLifetime,
                            preservedLifetime);
                        value.remainingLifetime = preservedLifetime;
                        values[particleIndex] = value;
                    }
                    ParticleSystem.EmissionModule emission = particles.emission;
                    emission.enabled = false;
                    main.loop = false;
                    main.maxParticles = Mathf.Max(
                        main.maxParticles,
                        particleCount + 4);
                    particles.SetParticles(values, particleCount);
                    particles.Play(false);
                }
                originalF7SmokeSystems.Add(particles);
                ParticleSystemRenderer renderer =
                    particles.GetComponent<ParticleSystemRenderer>();
                if (renderer == null || renderer.sharedMaterial == null ||
                    !renderer.sharedMaterial.HasProperty(ParticleAlphaScaleId))
                    continue;
                originalF7SmokeRenderers.Add(renderer);
                originalF7SmokeDelays.Add(Mathf.Lerp(
                    0f,
                    0.025f,
                    Hash01(index + originalF7SmokeRenderers.Count * 7, 31.17f)));
                SetSmokeOpacity(renderer, SmokeInitialOpacity);
            }
        }
    }

    static void SetSmokeOpacity(
        ParticleSystemRenderer renderer,
        float opacity)
    {
        MaterialPropertyBlock block = new();
        renderer.GetPropertyBlock(block);
        block.SetFloat(ParticleAlphaScaleId, Mathf.Max(0f, opacity) * 2f);
        renderer.SetPropertyBlock(block);
    }

    void UpdateOriginalF7SmokeEnvelope()
    {
        if (!originalF7SmokeStopped && age >= SmokeEmissionStopTime)
        {
            originalF7SmokeStopped = true;
            foreach (ParticleSystem particles in originalF7SmokeSystems)
            {
                if (particles != null)
                {
                    ParticleSystem.MainModule main = particles.main;
                    main.loop = false;
                    particles.Stop(
                        true,
                        ParticleSystemStopBehavior.StopEmitting);
                }
            }
        }

        for (int index = 0; index < originalF7SmokeRenderers.Count; index++)
        {
            ParticleSystemRenderer renderer = originalF7SmokeRenderers[index];
            if (renderer == null)
                continue;
            float delay = originalF7SmokeDelays[index];
            float fadeIn = Mathf.Lerp(
                SmokeInitialOpacity,
                1f,
                Mathf.SmoothStep(
                    0f,
                    1f,
                    Mathf.Clamp01((age - delay) / SmokeFadeInDuration)));
            float fadeOut = 1f - Mathf.SmoothStep(
                0f,
                1f,
                Mathf.Clamp01((age - SmokeFadeOutStart - delay * 0.35f) /
                    (SmokeFadeOutEnd - SmokeFadeOutStart)));
            SetSmokeOpacity(renderer, fadeIn * fadeOut);
        }
    }

    void CreateFallingSmokeRing(
        GameObject prefab,
        float innerRadius,
        float outerRadius)
    {
        float width = outerRadius - innerRadius;
        float middle = (innerRadius + outerRadius) * 0.5f;
        float clusterScale = Mathf.Clamp(width * 0.25f, 0.54f, 0.86f);
        int clusterCount = Mathf.Clamp(
            Mathf.CeilToInt(Mathf.PI * 2f * Mathf.Max(1f, middle) /
                (clusterScale * 1.75f)),
            9,
            18);

        GameObject smokeRoot = Instantiate(
            prefab,
            transform.position,
            Quaternion.identity,
            transform);
        smokeRoot.name = "F7 Black Fog Ring";
        ParticleSystem[] systems =
            smokeRoot.GetComponentsInChildren<ParticleSystem>(true);
        for (int systemIndex = 0; systemIndex < systems.Length; systemIndex++)
        {
            ParticleSystem particles = systems[systemIndex];
            particles.gameObject.SetActive(true);
            particles.transform.position = transform.position;
            particles.transform.rotation = Quaternion.identity;
            particles.transform.localScale = Vector3.one;
            ParticleSystem.MainModule main = particles.main;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            particles.Clear(true);
            particles.Play(true);
            float phase = Mathf.Lerp(
                0.22f,
                0.46f,
                Hash01(systemIndex, 8.57f));
            particles.Simulate(phase, true, false, true);

            int sourceCount = particles.particleCount;
            if (sourceCount <= 0)
            {
                particles.gameObject.SetActive(false);
                continue;
            }

            ParticleSystem.Particle[] source =
                new ParticleSystem.Particle[sourceCount];
            particles.GetParticles(source);
            ParticleSystem.Particle[] ring =
                new ParticleSystem.Particle[sourceCount * clusterCount * 2];
            int destination = 0;
            for (int cluster = 0; cluster < clusterCount; cluster++)
            {
                for (int particleIndex = 0;
                     particleIndex < sourceCount;
                     particleIndex++)
                {
                    int distributionIndex =
                        cluster * sourceCount + particleIndex;
                    float random = Hash01(
                        distributionIndex + systemIndex * 131,
                        17.31f);
                    float angle = random * Mathf.PI * 2f;
                    float radius = Mathf.Sqrt(Mathf.Lerp(
                        innerRadius * innerRadius,
                        outerRadius * outerRadius,
                        Hash01(
                            distributionIndex + systemIndex * 67,
                            41.73f)));
                    Vector3 radial = new(
                        Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                    Quaternion rotation = Quaternion.Euler(
                        0f,
                        angle * Mathf.Rad2Deg +
                            Hash01(distributionIndex, 33.91f) * 180f,
                        0f);
                    float scale = clusterScale * Mathf.Lerp(
                        0.72f,
                        1.32f,
                        Hash01(
                            distributionIndex + systemIndex * 43,
                            73.19f));
                    ParticleSystem.Particle value = source[particleIndex];
                    float jitter = Mathf.Lerp(
                        -0.32f,
                        0.32f,
                        Hash01(
                            distributionIndex + systemIndex * 19,
                            27.41f));
                    value.position = radial * (radius + jitter) +
                        rotation * (value.position * scale);
                    value.velocity = rotation * (value.velocity * scale);
                    value.startSize *= scale * 1.1f;
                    value.remainingLifetime *= Mathf.Lerp(
                        0.88f,
                        1.12f,
                        Hash01(distributionIndex, 51.17f));
                    value.randomSeed = (uint)(
                        1 + cluster * 977 + particleIndex * 37 +
                        systemIndex * 7919);
                    value.startColor = new Color(
                        0.38f,
                        0.46f,
                        Hash01(distributionIndex, 19.37f),
                        1f);
                    ring[destination++] = value;

                    ParticleSystem.Particle groundSmoke = value;
                    Vector3 groundPosition = groundSmoke.position;
                    groundPosition.y = Mathf.Lerp(
                        0.04f,
                        0.22f,
                        Hash01(distributionIndex, 12.83f));
                    groundSmoke.position = groundPosition;
                    Vector3 groundVelocity = groundSmoke.velocity;
                    groundVelocity.y *= 0.32f;
                    groundSmoke.velocity = groundVelocity;
                    groundSmoke.startSize *= 1.25f;
                    groundSmoke.remainingLifetime *= 1.16f;
                    groundSmoke.randomSeed += 104729u;
                    ring[destination++] = groundSmoke;
                }
            }

            ParticleSystem.EmissionModule emission = particles.emission;
            emission.enabled = false;
            main.maxParticles = Mathf.Max(main.maxParticles, destination + 8);
            ParticleSystemRenderer smokeRenderer =
                particles.GetComponent<ParticleSystemRenderer>();
            if (smokeRenderer != null && smokeRenderer.sharedMaterial != null &&
                smokeRenderer.sharedMaterial.HasProperty(ParticleAlphaScaleId))
            {
                MaterialPropertyBlock block = new();
                smokeRenderer.GetPropertyBlock(block);
                block.SetFloat(ParticleAlphaScaleId, 1.7f);
                smokeRenderer.SetPropertyBlock(block);
            }
            particles.SetParticles(ring, destination);
        }
    }

    void CreateImpactRing(
        GameObject prefab,
        float innerRadius,
        float outerRadius)
    {
        float width = outerRadius - innerRadius;
        float middle = (innerRadius + outerRadius) * 0.5f;
        float smokeClusterScale = Mathf.Clamp(
            width * 0.22f, 0.48f, 0.76f);
        int burstCount = Mathf.Clamp(
            Mathf.CeilToInt(Mathf.PI * 2f * Mathf.Max(1f, middle) /
                (smokeClusterScale * 1.55f)),
            10,
            22);
        float scale = Mathf.Clamp(width * 0.16f, 0.34f, 0.56f);

        for (int index = 0; index < burstCount; index++)
        {
            float random = Hash01(index, 17.31f);
            float angle = (index + random * 0.34f) * Mathf.PI * 2f /
                burstCount;
            float radius = middle + Mathf.Lerp(
                -width * 0.13f,
                width * 0.13f,
                Hash01(index, 41.73f));
            Vector3 radial = new(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            GameObject burst = Instantiate(
                prefab,
                transform.position + radial * radius,
                Quaternion.Euler(0f, random * 360f, 0f),
                transform);
            burst.name = "F7 Ground Impact Burst";
            burst.transform.localScale = Vector3.one * scale *
                Mathf.Lerp(0.82f, 1.16f, Hash01(index, 61.03f));
            foreach (ParticleSystem particles in
                     burst.GetComponentsInChildren<ParticleSystem>(true))
            {
                ParticleSystemRenderer renderer =
                    particles.GetComponent<ParticleSystemRenderer>();
                string materialName = renderer != null &&
                    renderer.sharedMaterial != null
                        ? renderer.sharedMaterial.name
                        : string.Empty;
                bool keepLayer = materialName.Contains("ShadowSwirls") ||
                    materialName.Contains("hardSpark");
                if (!keepLayer)
                {
                    particles.gameObject.SetActive(false);
                    continue;
                }
                particles.gameObject.SetActive(true);
                ParticleSystem.MainModule main = particles.main;
                main.loop = false;
                particles.Clear(true);
                particles.Play(true);
            }
        }
    }

    static float Hash01(int value, float salt) =>
        Mathf.Repeat(Mathf.Sin((value + 1) * salt) * 43758.5453f, 1f);

    void CreateGroundDecals(
        float innerRadius,
        float outerRadius,
        Material groundDecalTemplate)
    {
        if (groundDecalTemplate == null)
            return;

        float width = outerRadius - innerRadius;
        float middle = (innerRadius + outerRadius) * 0.5f;
        float patchSize = Mathf.Max(1.25f, width * 1.18f);
        int patchCount = innerRadius <= 0.05f
            ? 1
            : Mathf.Clamp(
                Mathf.CeilToInt(Mathf.PI * 2f * middle /
                    (patchSize * 0.82f)),
                7,
                18);

        for (int index = 0; index < patchCount; index++)
        {
            float random = Hash01(index, 52.73f);
            float angle = patchCount == 1
                ? 0f
                : (index + random * 0.3f) * 360f / patchCount;
            float radius = patchCount == 1
                ? 0f
                : middle + Mathf.Lerp(
                    -width * 0.08f,
                    width * 0.08f,
                    Hash01(index, 19.31f));
            float radians = angle * Mathf.Deg2Rad;

            GameObject decalObject = new($"Cracked Ground Decal {index + 1}");
            decalObject.transform.SetParent(transform, false);
            decalObject.transform.localPosition = new Vector3(
                Mathf.Cos(radians) * radius,
                0.11f,
                Mathf.Sin(radians) * radius);
            decalObject.transform.localRotation = Quaternion.Euler(
                90f,
                0f,
                random * 360f);

            DecalProjector projector = decalObject.AddComponent<DecalProjector>();
            float variedSize = patchSize * Mathf.Lerp(
                0.88f,
                1.08f,
                Hash01(index, 87.19f));
            projector.material = groundDecalTemplate;
            projector.size = new Vector3(variedSize, variedSize, 0.22f);
            projector.pivot = Vector3.zero;
            projector.drawDistance = 55f;
            projector.startAngleFade = 75f;
            projector.endAngleFade = 90f;
            projector.fadeFactor = 1f;
            groundDecals.Add(projector);
        }
    }

    void CreateLayer(
        string objectName,
        Material material,
        int count,
        float innerRadius,
        float outerRadius,
        bool smoke,
        bool boundarySmoke)
    {
        GameObject host = new(objectName);
        host.transform.SetParent(transform, false);
        ParticleSystem particles = host.AddComponent<ParticleSystem>();
        particles.Stop(
            true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = particles.main;
        main.playOnAwake = false;
        main.loop = false;
        main.duration = 0.8f;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.maxParticles = count + 8;
        main.startLifetime = smoke
            ? (boundarySmoke
                ? new ParticleSystem.MinMaxCurve(0.98f, 1.45f)
                : new ParticleSystem.MinMaxCurve(0.78f, 1.14f))
            : new ParticleSystem.MinMaxCurve(0.5f, 0.82f);
        main.startSize = smoke
            ? (boundarySmoke
                ? new ParticleSystem.MinMaxCurve(1.7f, 3.1f)
                : new ParticleSystem.MinMaxCurve(1.05f, 1.85f))
            : new ParticleSystem.MinMaxCurve(0.24f, 0.58f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = Color.white;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = false;

        ParticleSystem.SizeOverLifetimeModule size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, smoke ? 0.35f : 0.55f),
                new Keyframe(smoke ? 0.12f : 0.18f, 1f),
                new Keyframe(1f,
                    smoke ? (boundarySmoke ? 1.48f : 1.35f) : 0.42f)));

        ParticleSystem.ColorOverLifetimeModule color = particles.colorOverLifetime;
        color.enabled = true;
        color.color = BuildParticleGradient(smoke);

        ParticleSystem.NoiseModule noise = particles.noise;
        noise.enabled = true;
        noise.quality = ParticleSystemNoiseQuality.High;
        noise.strength = smoke
            ? new ParticleSystem.MinMaxCurve(0.18f, 0.42f)
            : new ParticleSystem.MinMaxCurve(0.08f, 0.2f);
        noise.frequency = smoke ? 0.55f : 0.9f;
        noise.scrollSpeed = 0.26f;

        if (smoke)
            ConfigureSmokeSheet(particles);

        ParticleSystemRenderer renderer =
            particles.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = smoke
            ? ParticleSystemRenderMode.Billboard
            : ParticleSystemRenderMode.Stretch;
        renderer.alignment = ParticleSystemRenderSpace.View;
        renderer.sortMode = ParticleSystemSortMode.Distance;
        renderer.sortingFudge = smoke
            ? (boundarySmoke ? 0.22f : 0.12f)
            : 0.3f;
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode =
            UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        if (!smoke)
        {
            renderer.velocityScale = 0.34f;
            renderer.lengthScale = 1.55f;
        }

        particles.Play(false);
        ParticleSystem.Particle[] values =
            BuildParticles(
                count,
                innerRadius,
                outerRadius,
                smoke,
                boundarySmoke);
        particles.SetParticles(values, values.Length);
    }

    static ParticleSystem.Particle[] BuildParticles(
        int count,
        float innerRadius,
        float outerRadius,
        bool smoke,
        bool boundarySmoke)
    {
        ParticleSystem.Particle[] result = new ParticleSystem.Particle[count];
        float innerSquared = innerRadius * innerRadius;
        float outerSquared = outerRadius * outerRadius;
        for (int index = 0; index < count; index++)
        {
            float angleNoise = Mathf.Repeat(
                Mathf.Sin((index + 1) * 91.731f) * 43758.5453f, 1f);
            float angle = angleNoise * Mathf.PI * 2f;
            float scrambled = Mathf.PerlinNoise(
                index * 0.317f + 0.13f,
                index * 0.731f + 1.91f);
            float radius;
            if (boundarySmoke)
            {
                bool useOuter = innerRadius <= 0.05f || (index & 1) == 0;
                float edge = useOuter ? outerRadius : innerRadius;
                float jitter = Mathf.Lerp(-0.42f, 0.42f, scrambled);
                radius = Mathf.Max(0f, edge + jitter);
            }
            else
            {
                radius = Mathf.Sqrt(Mathf.Lerp(
                    innerSquared, outerSquared, scrambled));
            }
            Vector3 radial = new(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            float lifetime = smoke
                ? (boundarySmoke
                    ? Mathf.Lerp(0.98f, 1.45f, scrambled)
                    : Mathf.Lerp(0.78f, 1.14f, scrambled))
                : Mathf.Lerp(0.5f, 0.82f, Mathf.Repeat(index * 0.43f, 1f));
            result[index] = new ParticleSystem.Particle
            {
                position = radial * radius + Vector3.up *
                    (smoke ? Mathf.Lerp(0.04f, 0.28f, scrambled) : 0.035f),
                velocity = radial * (smoke
                        ? (boundarySmoke ? 0.1f : 0.08f)
                        : 0.72f) +
                    Vector3.up * (smoke
                        ? (boundarySmoke
                            ? Mathf.Lerp(0.48f, 1.12f, scrambled)
                            : Mathf.Lerp(0.36f, 0.78f, scrambled))
                        : Mathf.Lerp(1.5f, 3f, scrambled)),
                startLifetime = lifetime,
                remainingLifetime = lifetime,
                startSize = smoke
                    ? (boundarySmoke
                        ? Mathf.Lerp(1.7f, 3.1f, scrambled)
                        : Mathf.Lerp(1.05f, 1.85f, scrambled))
                    : Mathf.Lerp(0.24f, 0.58f, scrambled),
                startColor = Color.white,
                rotation = angle * Mathf.Rad2Deg,
                angularVelocity = smoke ? Mathf.Lerp(-40f, 40f, scrambled) : 0f,
            };
        }
        return result;
    }

    static ParticleSystem.MinMaxGradient BuildParticleGradient(bool smoke)
    {
        Gradient gradient = new();
        gradient.SetKeys(
            smoke
                ? new[]
                {
                    new GradientColorKey(new Color(0.34f, 0.4f, 0.27f), 0f),
                    new GradientColorKey(new Color(0.09f, 0.105f, 0.075f), 0.45f),
                    new GradientColorKey(new Color(0.018f, 0.022f, 0.016f), 1f),
                }
                : new[]
                {
                    new GradientColorKey(new Color(0.62f, 1f, 0.28f), 0f),
                    new GradientColorKey(new Color(0.08f, 0.78f, 0.24f), 0.62f),
                    new GradientColorKey(new Color(0.025f, 0.2f, 0.07f), 1f),
                },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(smoke ? 0.94f : 1f, 0.08f),
                new GradientAlphaKey(smoke ? 0.72f : 0.72f, 0.6f),
                new GradientAlphaKey(0f, 1f),
            });
        return new ParticleSystem.MinMaxGradient(gradient);
    }

    static void ConfigureSmokeSheet(ParticleSystem particles)
    {
        ParticleSystem.TextureSheetAnimationModule sheet =
            particles.textureSheetAnimation;
        sheet.enabled = true;
        sheet.mode = ParticleSystemAnimationMode.Grid;
        sheet.numTilesX = 8;
        sheet.numTilesY = 8;
        sheet.animation = ParticleSystemAnimationType.WholeSheet;
        sheet.timeMode = ParticleSystemAnimationTimeMode.Lifetime;
        sheet.cycleCount = 1;
        sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.08f);
        sheet.frameOverTime = new ParticleSystem.MinMaxCurve(
            1f, AnimationCurve.Linear(0f, 0f, 1f, 0.999f));
    }

    static void ConfigureSmokeMaterial(Material material)
    {
        SetColor(material, TintColorId, new Color(0.035f, 0.041f, 0.031f, 1f));
        SetFloat(material, BrightnessId, 0.72f);
        SetFloat(material, OpacityId, 1f);
        SetColor(material, HeatColorId, new Color(0.06f, 0.48f, 0.12f, 1f));
        SetFloat(material, HeatIntensityId, 0.16f);
        SetFloat(material, EmbeddedHeatId, 0.035f);
    }

    static void ConfigureEmberMaterial(Material material)
    {
        SetColor(material, TintId, new Color(0.055f, 1.45f, 0.34f, 0.92f));
        SetColor(material, TintColorId, new Color(0.055f, 1.45f, 0.34f, 0.92f));
        SetFloat(material, IntensityId, 2.35f);
    }

    static void SetColor(Material material, int property, Color value)
    {
        if (material.HasProperty(property))
            material.SetColor(property, value);
    }

    static void SetFloat(Material material, int property, float value)
    {
        if (material.HasProperty(property))
            material.SetFloat(property, value);
    }

    void Update()
    {
        age += Time.deltaTime;
        UpdateOriginalF7SmokeEnvelope();
        if (groundDecals.Count > 0)
        {
            float t = Mathf.Clamp01(age / GroundFlashDuration);
            float fade = 1f - Mathf.SmoothStep(0.48f, 1f, t);
            foreach (DecalProjector decal in groundDecals)
            {
                if (decal != null)
                    decal.fadeFactor = fade;
            }
        }
        if (age >= Lifetime)
            Destroy(gameObject);
    }

    void OnDestroy()
    {
        if (smokeMaterial != null) Destroy(smokeMaterial);
        if (emberMaterial != null) Destroy(emberMaterial);
    }
}
