using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Visual-only reconstruction of NS_Ice_Magic_IceSpike. Its timing follows
/// the source Niagara emitters: short-lived frost planes, four-second crystal
/// meshes with a very fast Z growth, velocity-aligned sparks, and a random
/// terminal crystal burst.
/// </summary>
[DisallowMultipleComponent]
public sealed class MonkIceSpikeVfx : MonoBehaviour
{
    const float CrystalLifetime = 2f;
    const float CrystalGrowDuration = 0.2f;
    const float GroundMinimumLifetime = 1.5f;
    const float GroundMaximumLifetime = 2.5f;
    const float EndpointStagger = 0.12f;
    const float CrystalLengthScale = 2.75f;
    const float MaximumCrystalLength = 3f;
    const float EndpointOuterHalfWidth = 1.225f;
    const float SmokeExtraFullConeAngle = 20f;

    static readonly int VisibilityId =
        Shader.PropertyToID("_Visibility");
    static readonly int OpacityId = Shader.PropertyToID("_Opacity");
    static readonly int SeedId = Shader.PropertyToID("_Seed");

    readonly List<SpikeVisual> spikes = new();
    readonly List<GroundVisual> groundPatches = new();
    readonly List<BurstSheetVisual> burstSheets = new();
    MaterialPropertyBlock propertyBlock;
    Material crystalMaterial;
    Material groundMaterial;
    Material sheetMaterial;
    Material sparkMaterial;
    Mesh groundMesh;
    Mesh burstSheetMesh;
    ParticleSystem sparkParticles;
    ParticleSystem directionalSmokeParticles;
    float directionalSmokeHalfAngle;
    float elapsed;
    float effectLifetime;
    bool initialized;

    public int PrimarySpikeCount { get; private set; }
    public int EndpointSpikeCount { get; private set; }
    public int ActivatedSpikeCount { get; private set; }
    public int GroundPatchCount => groundPatches.Count;
    public int BurstSheetCount => burstSheets.Count;
    public int CrystalRendererCount { get; private set; }
    public int EnabledRendererCount
    {
        get
        {
            int count = 0;
            foreach (SpikeVisual spike in spikes)
            {
                foreach (Renderer renderer in spike.Renderers)
                {
                    if (renderer != null &&
                        renderer.enabled &&
                        renderer.gameObject.activeInHierarchy)
                    {
                        count++;
                    }
                }
            }
            foreach (GroundVisual patch in groundPatches)
            {
                if (patch.Renderer != null &&
                    patch.Renderer.enabled &&
                    patch.Renderer.gameObject.activeInHierarchy)
                {
                    count++;
                }
            }
            foreach (BurstSheetVisual sheet in burstSheets)
            {
                if (sheet.Renderer != null &&
                    sheet.Renderer.enabled &&
                    sheet.Renderer.gameObject.activeInHierarchy)
                {
                    count++;
                }
            }
            return count;
        }
    }
    public int ActiveSparkCount => sparkParticles != null
        ? sparkParticles.particleCount
        : 0;
    public bool IsPlaying => initialized;
    public bool HasValidAssets { get; private set; }

    public bool TryGetRuntimeBounds(out Bounds bounds)
    {
        bounds = default;
        bool found = false;
        foreach (SpikeVisual spike in spikes)
        {
            foreach (Renderer renderer in spike.Renderers)
            {
                if (renderer == null ||
                    !renderer.enabled ||
                    !renderer.gameObject.activeInHierarchy)
                {
                    continue;
                }
                if (!found)
                {
                    bounds = renderer.bounds;
                    found = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }
        }
        return found;
    }

    public void Initialize(
        GameObject crystalModel,
        Texture2D noiseTexture,
        Texture2D normalTexture,
        Shader crystalShader,
        Shader groundShader,
        Shader sparkShader,
        Vector3 worldDirection,
        float distance,
        float travelDuration,
        float primarySpacing,
        int endpointCount,
        LayerMask groundLayers,
        float groundOffset)
    {
        HasValidAssets =
            crystalModel != null &&
            noiseTexture != null &&
            normalTexture != null &&
            crystalShader != null &&
            groundShader != null &&
            sparkShader != null;
        if (!HasValidAssets)
        {
            Debug.LogError(
                "[MonkIceSpikeVfx] Extracted IceSpike assets are missing.",
                this);
            Destroy(gameObject);
            return;
        }

        propertyBlock = new MaterialPropertyBlock();
        BuildMaterials(
            noiseTexture,
            normalTexture,
            crystalShader,
            groundShader,
            sparkShader);
        groundMesh = BuildGroundMesh();
        burstSheetMesh = BuildBurstSheetMesh();
        BuildSparkParticles();
        directionalSmokeParticles =
            MonkTempleBellRadialSmoke.CreateDirectionalEmitter(transform);

        Vector3 direction = Vector3.ProjectOnPlane(
            worldDirection,
            Vector3.up);
        if (direction.sqrMagnitude <= 0.0001f)
            direction = transform.forward;
        transform.rotation = Quaternion.LookRotation(
            direction.normalized,
            Vector3.up);

        float safeDistance = Mathf.Max(0.5f, distance);
        directionalSmokeHalfAngle =
            Mathf.Atan2(EndpointOuterHalfWidth, safeDistance) *
            Mathf.Rad2Deg + SmokeExtraFullConeAngle * 0.5f;
        float safeSpacing = Mathf.Max(0.04f, primarySpacing);
        PrimarySpikeCount = Mathf.Max(
            4,
            Mathf.CeilToInt(safeDistance / safeSpacing));
        EndpointSpikeCount = Mathf.Clamp(endpointCount, 2, 10);
        System.Random random = new(
            unchecked(GetInstanceID() * 397 ^
                      Mathf.RoundToInt(transform.position.sqrMagnitude * 73f)));

        for (int index = 0; index < PrimarySpikeCount; index++)
        {
            float lineProgress =
                (index + 1f) / (PrimarySpikeCount + 1f);
            float growthProgress = lineProgress * lineProgress;
            float coneHalfWidth = Mathf.Lerp(
                0.04f,
                1.2f,
                Mathf.Pow(lineProgress, 0.92f));
            float coneSample =
                Mathf.Repeat(index * 0.6180339f, 1f) * 2f - 1f;
            coneSample = Mathf.Lerp(
                coneSample,
                RandomRange(random, -1f, 1f),
                0.72f);
            float lateral = coneHalfWidth * Mathf.Clamp(
                coneSample + RandomRange(random, -0.05f, 0.05f),
                -1f,
                1f);
            float longitudinal = Mathf.Clamp(
                safeDistance * lineProgress +
                    RandomRange(
                        random,
                        -safeSpacing * 0.7f,
                        safeSpacing * 0.7f),
                0.02f,
                safeDistance - safeSpacing * 0.35f);
            Vector3 localPosition = new(
                lateral,
                0f,
                longitudinal);
            Vector3 worldPosition = transform.TransformPoint(localPosition);
            worldPosition = ProjectToGround(
                worldPosition,
                groundLayers,
                groundOffset);
            float size = EvaluateSpikeSize(
                localPosition.z,
                safeDistance);
            float spawnTime = Mathf.Clamp(
                Mathf.Lerp(
                    0.03f,
                    Mathf.Max(0.04f, travelDuration),
                    lineProgress) +
                RandomRange(random, -0.012f, 0.018f),
                0.01f,
                Mathf.Max(0.04f, travelDuration));
            CreateGroundPatch(
                worldPosition,
                spawnTime,
                random,
                Mathf.Lerp(0.35f, 2.45f, growthProgress) *
                    RandomRange(random, 0.9f, 1.08f));
            if (random.NextDouble() < 0.82)
            {
                CreateBurstSheet(
                    worldPosition,
                    spawnTime + RandomRange(random, 0f, 0.035f),
                    random,
                    Mathf.Lerp(0.05f, 0.58f, growthProgress),
                    Mathf.Lerp(0.04f, 2.35f, growthProgress) *
                        RandomRange(random, 0.9f, 1.08f),
                    false);
            }
            CreateSpike(
                crystalModel,
                worldPosition,
                spawnTime,
                size,
                false,
                random);
        }

        int endpointColumns = Mathf.CeilToInt(
            EndpointSpikeCount * 0.5f);
        for (int index = 0; index < EndpointSpikeCount; index++)
        {
            int row = index / endpointColumns;
            int column = index % endpointColumns;
            float columnProgress = endpointColumns <= 1
                ? 0.5f
                : column / (endpointColumns - 1f);
            float rowHalfWidth = row == 0
                ? EndpointOuterHalfWidth
                : 1.025f;
            float lateral = Mathf.Clamp(
                Mathf.Lerp(
                    -rowHalfWidth,
                    rowHalfWidth,
                    columnProgress) +
                    RandomRange(random, -0.14f, 0.14f),
                -rowHalfWidth,
                rowHalfWidth);
            float longitudinal = Mathf.Clamp(
                safeDistance - (row == 0 ? 0f : 0.38f) +
                    RandomRange(random, -0.12f, 0.04f),
                0f,
                safeDistance);
            float endpointGrowth = Mathf.Pow(
                Mathf.Clamp01(longitudinal / safeDistance),
                2f);
            Vector3 worldPosition = ProjectToGround(
                transform.TransformPoint(new Vector3(
                    lateral,
                    0f,
                    longitudinal)),
                groundLayers,
                groundOffset);
            float spawnTime = travelDuration +
                RandomRange(random, 0f, EndpointStagger);
            CreateGroundPatch(
                worldPosition,
                spawnTime,
                random,
                Mathf.Lerp(0.35f, 2.7f, endpointGrowth) *
                    RandomRange(random, 0.94f, 1.06f));
            CreateBurstSheet(
                worldPosition,
                spawnTime + RandomRange(random, 0f, 0.045f),
                random,
                Mathf.Lerp(0.05f, 0.68f, endpointGrowth),
                MaximumCrystalLength * endpointGrowth * 0.85f,
                true);
            CreateSpike(
                crystalModel,
                worldPosition,
                spawnTime,
                EvaluateSpikeSize(longitudinal, safeDistance),
                true,
                random);
        }

        effectLifetime = travelDuration + EndpointStagger +
            CrystalLifetime + 0.05f;
        initialized = true;
    }

    void Update()
    {
        if (!initialized)
            return;

        elapsed += Time.deltaTime;
        AnimateSpikes();
        AnimateGround();
        AnimateBurstSheets();
        if (elapsed >= effectLifetime)
        {
            initialized = false;
            Destroy(gameObject);
        }
    }

    void OnDestroy()
    {
        DestroyUnityObject(crystalMaterial);
        DestroyUnityObject(groundMaterial);
        DestroyUnityObject(sheetMaterial);
        DestroyUnityObject(sparkMaterial);
        DestroyUnityObject(groundMesh);
        DestroyUnityObject(burstSheetMesh);
    }

    void BuildMaterials(
        Texture2D noiseTexture,
        Texture2D normalTexture,
        Shader crystalShader,
        Shader groundShader,
        Shader sparkShader)
    {
        crystalMaterial = new Material(crystalShader)
        {
            name = "MI_Monk_IceSpike_Crystal_Runtime",
        };
        crystalMaterial.SetTexture("_NoiseMap", noiseTexture);
        crystalMaterial.SetTexture("_NormalMap", normalTexture);
        crystalMaterial.SetColor(
            "_SurfaceColor",
            new Color(0.16f, 0.44f, 0.52f, 1f));
        crystalMaterial.SetColor(
            "_DepthColor",
            new Color(0.004f, 0.028f, 0.044f, 1f));
        crystalMaterial.SetColor(
            "_EdgeColor",
            new Color(0.07f, 0.58f, 0.9f, 1f));
        crystalMaterial.SetFloat("_InteriorEmission", 0.18f);
        crystalMaterial.SetFloat("_EdgeEmission", 0.38f);

        groundMaterial = new Material(groundShader)
        {
            name = "MI_Monk_IceSpike_Ground_Runtime",
        };
        groundMaterial.SetTexture("_NoiseMap", noiseTexture);
        groundMaterial.SetColor(
            "_TintColor",
            new Color(0.12f, 0.68f, 1.2f, 1f));
        groundMaterial.SetFloat("_Intensity", 2.8f);

        sheetMaterial = new Material(groundShader)
        {
            name = "MI_Monk_IceSpike_Sheet_Runtime",
        };
        sheetMaterial.SetTexture("_NoiseMap", noiseTexture);
        sheetMaterial.SetColor(
            "_TintColor",
            new Color(0.42f, 0.9f, 1.35f, 1f));
        sheetMaterial.SetFloat("_Intensity", 3.8f);

        sparkMaterial = new Material(sparkShader)
        {
            name = "MI_Monk_IceSpike_Spark_Runtime",
        };
    }

    void CreateSpike(
        GameObject crystalModel,
        Vector3 worldPosition,
        float spawnTime,
        float size,
        bool endpoint,
        System.Random random)
    {
        GameObject spikeObject = new(
            endpoint ? "Stone2_Endpoint" : "Stone1_Line");
        spikeObject.transform.SetParent(transform, true);
        spikeObject.transform.position = worldPosition;
        Quaternion attackFrame = Quaternion.LookRotation(
            transform.forward,
            Vector3.up);
        spikeObject.transform.rotation = attackFrame *
            Quaternion.Euler(
                endpoint
                    ? RandomRange(random, 38f, 56f)
                    : RandomRange(random, 40f, 62f),
                RandomRange(random, -7f, 7f),
                RandomRange(random, -10f, 10f));

        GameObject model = Instantiate(
            crystalModel,
            spikeObject.transform);
        model.name = "SM_Ice_Magic_Crystal3";
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.identity;
        model.transform.localScale = Vector3.one;
        Renderer[] renderers =
            model.GetComponentsInChildren<Renderer>(true);
        foreach (Renderer renderer in renderers)
        {
            renderer.sharedMaterial = crystalMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
            renderer.lightProbeUsage = LightProbeUsage.BlendProbes;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }
        CrystalRendererCount += renderers.Length;

        if (TryGetBounds(renderers, out Bounds bounds))
        {
            model.transform.position +=
                Vector3.up * (worldPosition.y - bounds.min.y);
        }

        // Unreal applies MeshScale=(1.5, 1, 1.5), then grows particle Z
        // from 0.2 to 2.2. After Unity's Z-up to Y-up conversion the visual
        // equivalent starts tall, but this attack drives the crystals forward
        // in a low slash rather than leaving the whole formation upright.
        float width = 1.35f;
        float height = CrystalLengthScale;
        float depth = 0.9f;
        Vector3 finalScale = new(
            width * size,
            height * size,
            depth * size);
        spikeObject.transform.localScale = new Vector3(
            finalScale.x,
            finalScale.y * 0.025f,
            finalScale.z);
        spikeObject.SetActive(false);
        spikes.Add(new SpikeVisual
        {
            Root = spikeObject.transform,
            Renderers = renderers,
            SpawnTime = spawnTime,
            FinalScale = finalScale,
            Seed = RandomRange(random, 0f, 100f),
            Endpoint = endpoint,
        });
    }

    void CreateGroundPatch(
        Vector3 worldPosition,
        float spawnTime,
        System.Random random,
        float size)
    {
        GameObject patchObject = new("Plane_Frost");
        patchObject.transform.SetParent(transform, true);
        patchObject.transform.position = worldPosition +
            Vector3.up * 0.006f;
        patchObject.transform.rotation = Quaternion.Euler(
            0f,
            RandomRange(random, 0f, 360f),
            0f);
        patchObject.transform.localScale = new Vector3(
            size * RandomRange(random, 0.85f, 1.2f),
            1f,
            size * RandomRange(random, 0.72f, 1.08f));

        MeshFilter filter = patchObject.AddComponent<MeshFilter>();
        filter.sharedMesh = groundMesh;
        MeshRenderer renderer = patchObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = groundMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.sortingOrder = 1;
        patchObject.SetActive(false);
        groundPatches.Add(new GroundVisual
        {
            Root = patchObject.transform,
            Renderer = renderer,
            SpawnTime = spawnTime,
            Lifetime = RandomRange(
                random,
                GroundMinimumLifetime,
                GroundMaximumLifetime),
            FinalScale = patchObject.transform.localScale,
            Seed = RandomRange(random, 0f, 100f),
        });
    }

    void CreateBurstSheet(
        Vector3 worldPosition,
        float spawnTime,
        System.Random random,
        float width,
        float height,
        bool endpoint)
    {
        GameObject sheetObject = new(
            endpoint ? "Stone2_IceSheet" : "Sparks_IceSheet");
        sheetObject.transform.SetParent(transform, true);
        sheetObject.transform.position = worldPosition;
        Quaternion attackFrame = Quaternion.LookRotation(
            transform.forward,
            Vector3.up);
        sheetObject.transform.rotation = attackFrame *
            Quaternion.Euler(
                endpoint
                    ? RandomRange(random, 38f, 50f)
                    : RandomRange(random, 44f, 56f),
                RandomRange(random, -13f, 13f),
                RandomRange(random, -8f, 8f));
        Vector3 finalScale = new(width, height, width);
        sheetObject.transform.localScale = new Vector3(
            finalScale.x * 0.12f,
            finalScale.y * 0.04f,
            finalScale.z * 0.12f);

        MeshFilter filter = sheetObject.AddComponent<MeshFilter>();
        filter.sharedMesh = burstSheetMesh;
        MeshRenderer renderer = sheetObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = sheetMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.sortingOrder = endpoint ? 4 : 3;
        sheetObject.SetActive(false);
        burstSheets.Add(new BurstSheetVisual
        {
            Root = sheetObject.transform,
            Renderer = renderer,
            SpawnTime = spawnTime,
            Lifetime = endpoint
                ? RandomRange(random, 0.72f, 1.05f)
                : RandomRange(random, 0.5f, 0.82f),
            FinalScale = finalScale,
            Seed = RandomRange(random, 0f, 100f),
        });
    }

    void AnimateSpikes()
    {
        foreach (SpikeVisual spike in spikes)
        {
            float age = elapsed - spike.SpawnTime;
            if (age < 0f)
                continue;
            if (!spike.Activated)
            {
                spike.Activated = true;
                spike.Root.gameObject.SetActive(true);
                ActivatedSpikeCount++;
                EmitSparks(spike.Root.position, spike.Endpoint);
                MonkTempleBellRadialSmoke.EmitDirectionalPuff(
                    directionalSmokeParticles,
                    spike.Root.position,
                    transform.forward,
                    spike.FinalScale.y / MaximumCrystalLength,
                    spike.Endpoint,
                    directionalSmokeHalfAngle);
            }

            float normalizedAge = Mathf.Clamp01(age / CrystalLifetime);
            float grow = Mathf.Clamp01(age / CrystalGrowDuration);
            grow = 1f - Mathf.Pow(1f - grow, 3f);
            float settle = grow >= 1f
                ? 1f + Mathf.Sin(
                    Mathf.Clamp01((age - CrystalGrowDuration) / 0.16f) *
                    Mathf.PI) * 0.035f
                : grow;
            Vector3 scale = spike.FinalScale;
            scale.x *= Mathf.Lerp(0.12f, 1f, grow);
            scale.y *= Mathf.Lerp(0.025f, settle, grow);
            scale.z *= Mathf.Lerp(0.12f, 1f, grow);
            spike.Root.localScale = scale;

            float visibility = normalizedAge < 0.67f
                ? 1f
                : 1f - Mathf.SmoothStep(
                    0f,
                    1f,
                    Mathf.InverseLerp(0.67f, 1f, normalizedAge));
            propertyBlock.Clear();
            propertyBlock.SetFloat(VisibilityId, visibility);
            propertyBlock.SetFloat(SeedId, spike.Seed);
            foreach (Renderer renderer in spike.Renderers)
            {
                if (renderer != null)
                    renderer.SetPropertyBlock(propertyBlock);
            }

            if (age >= CrystalLifetime)
                spike.Root.gameObject.SetActive(false);
        }
    }

    void AnimateGround()
    {
        foreach (GroundVisual patch in groundPatches)
        {
            float age = elapsed - patch.SpawnTime;
            if (age < 0f)
                continue;
            if (!patch.Activated)
            {
                patch.Activated = true;
                patch.Root.gameObject.SetActive(true);
            }

            float grow = Mathf.SmoothStep(
                0f,
                1f,
                Mathf.Clamp01(age / 0.2f));
            patch.Root.localScale = Vector3.Scale(
                patch.FinalScale,
                new Vector3(
                    Mathf.Lerp(0.15f, 1f, grow),
                    1f,
                    Mathf.Lerp(0.15f, 1f, grow)));
            float fadeStart = Mathf.Max(0.25f, patch.Lifetime - 0.65f);
            float opacity = age < fadeStart
                ? grow * 0.82f
                : Mathf.Lerp(
                    0.82f,
                    0f,
                    Mathf.InverseLerp(fadeStart, patch.Lifetime, age));
            propertyBlock.Clear();
            propertyBlock.SetFloat(OpacityId, opacity);
            propertyBlock.SetFloat(SeedId, patch.Seed);
            patch.Renderer.SetPropertyBlock(propertyBlock);
            if (age >= patch.Lifetime)
                patch.Root.gameObject.SetActive(false);
        }
    }

    void AnimateBurstSheets()
    {
        foreach (BurstSheetVisual sheet in burstSheets)
        {
            float age = elapsed - sheet.SpawnTime;
            if (age < 0f)
                continue;
            if (!sheet.Activated)
            {
                sheet.Activated = true;
                sheet.Root.gameObject.SetActive(true);
            }

            float grow = 1f - Mathf.Pow(
                1f - Mathf.Clamp01(age / 0.13f),
                3f);
            sheet.Root.localScale = Vector3.Scale(
                sheet.FinalScale,
                new Vector3(
                    Mathf.Lerp(0.12f, 1f, grow),
                    Mathf.Lerp(0.04f, 1f, grow),
                    Mathf.Lerp(0.12f, 1f, grow)));
            float fade = 1f - Mathf.SmoothStep(
                0f,
                1f,
                Mathf.InverseLerp(
                    sheet.Lifetime * 0.28f,
                    sheet.Lifetime,
                    age));
            propertyBlock.Clear();
            propertyBlock.SetFloat(OpacityId, grow * fade * 0.88f);
            propertyBlock.SetFloat(SeedId, sheet.Seed);
            sheet.Renderer.SetPropertyBlock(propertyBlock);
            if (age >= sheet.Lifetime)
                sheet.Root.gameObject.SetActive(false);
        }
    }

    void BuildSparkParticles()
    {
        GameObject particleObject = new("Sparks");
        particleObject.transform.SetParent(transform, false);
        sparkParticles = particleObject.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = sparkParticles.main;
        main.loop = false;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = 0.82f;
        main.startSpeed = 0f;
        main.startSize = 0.42f;
        main.maxParticles = 320;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        ParticleSystem.EmissionModule emission = sparkParticles.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = sparkParticles.shape;
        shape.enabled = false;
        ParticleSystem.ColorOverLifetimeModule color =
            sparkParticles.colorOverLifetime;
        color.enabled = true;
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(
                    new Color(0.75f, 0.96f, 1f),
                    0f),
                new GradientColorKey(
                    new Color(0.18f, 0.68f, 1f),
                    1f),
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(1f, 0.18f),
                new GradientAlphaKey(0f, 1f),
            });
        color.color = gradient;
        ParticleSystem.SizeOverLifetimeModule size =
            sparkParticles.sizeOverLifetime;
        size.enabled = true;
        AnimationCurve sizeCurve = new(
            new Keyframe(0f, 0f),
            new Keyframe(0.25f, 1f),
            new Keyframe(1f, 0f));
        size.size = new ParticleSystem.MinMaxCurve(1f, sizeCurve);

        ParticleSystemRenderer renderer =
            particleObject.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = sparkMaterial;
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.lengthScale = 5.8f;
        renderer.velocityScale = 0.34f;
        renderer.cameraVelocityScale = 0f;
        renderer.sortingOrder = 4;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        sparkParticles.Play(false);
    }

    void EmitSparks(Vector3 position, bool endpoint)
    {
        if (sparkParticles == null)
            return;
        int count = endpoint ? 16 : 5;
        for (int index = 0; index < count; index++)
        {
            Vector3 radial = transform.forward * 1.15f +
                Vector3.up * 0.58f +
                UnityEngine.Random.insideUnitSphere * 0.34f;
            radial.y = Mathf.Max(0.22f, radial.y);
            radial.Normalize();
            ParticleSystem.EmitParams emit = new()
            {
                position = position + Vector3.up * 0.12f,
                velocity = radial * UnityEngine.Random.Range(
                    endpoint ? 4.8f : 3.1f,
                    endpoint ? 8.4f : 5.8f),
                startLifetime = UnityEngine.Random.Range(0.48f, 0.9f),
                startSize = UnityEngine.Random.Range(0.26f, 0.58f),
                startColor = new Color(0.48f, 0.88f, 1f, 1f),
            };
            sparkParticles.Emit(emit, 1);
        }
    }

    static Vector3 ProjectToGround(
        Vector3 worldPosition,
        LayerMask layers,
        float offset)
    {
        Ray ray = new(worldPosition + Vector3.up * 8f, Vector3.down);
        if (Physics.Raycast(
                ray,
                out RaycastHit hit,
                16f,
                layers,
                QueryTriggerInteraction.Ignore))
        {
            return hit.point + hit.normal * offset;
        }
        return worldPosition;
    }

    static Mesh BuildGroundMesh()
    {
        Mesh mesh = new()
        {
            name = "MonkIceSpikeGroundQuad_Runtime",
        };
        mesh.vertices = new[]
        {
            new Vector3(-0.5f, 0f, -0.5f),
            new Vector3(-0.5f, 0f, 0.5f),
            new Vector3(0.5f, 0f, 0.5f),
            new Vector3(0.5f, 0f, -0.5f),
        };
        mesh.normals = new[]
        {
            Vector3.up,
            Vector3.up,
            Vector3.up,
            Vector3.up,
        };
        mesh.uv = new[]
        {
            new Vector2(0f, 0f),
            new Vector2(0f, 1f),
            new Vector2(1f, 1f),
            new Vector2(1f, 0f),
        };
        mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        mesh.RecalculateBounds();
        return mesh;
    }

    static Mesh BuildBurstSheetMesh()
    {
        Mesh mesh = new()
        {
            name = "MonkIceSpikeBurstSheets_Runtime",
        };
        mesh.vertices = new[]
        {
            new Vector3(-0.5f, 0f, 0f),
            new Vector3(-0.5f, 1f, 0f),
            new Vector3(0.5f, 1f, 0f),
            new Vector3(0.5f, 0f, 0f),
            new Vector3(0f, 0f, -0.5f),
            new Vector3(0f, 1f, -0.5f),
            new Vector3(0f, 1f, 0.5f),
            new Vector3(0f, 0f, 0.5f),
        };
        mesh.normals = new[]
        {
            Vector3.forward,
            Vector3.forward,
            Vector3.forward,
            Vector3.forward,
            Vector3.right,
            Vector3.right,
            Vector3.right,
            Vector3.right,
        };
        mesh.uv = new[]
        {
            new Vector2(0f, 0f),
            new Vector2(0f, 1f),
            new Vector2(1f, 1f),
            new Vector2(1f, 0f),
            new Vector2(0f, 0f),
            new Vector2(0f, 1f),
            new Vector2(1f, 1f),
            new Vector2(1f, 0f),
        };
        mesh.triangles = new[]
        {
            0, 1, 2,
            0, 2, 3,
            4, 5, 6,
            4, 6, 7,
        };
        mesh.RecalculateBounds();
        return mesh;
    }

    static bool TryGetBounds(Renderer[] renderers, out Bounds bounds)
    {
        bounds = default;
        bool found = false;
        foreach (Renderer renderer in renderers)
        {
            if (renderer == null)
                continue;
            if (!found)
            {
                bounds = renderer.bounds;
                found = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }
        return found;
    }

    static float EvaluateSpikeSize(
        float distance,
        float maximumDistance)
    {
        float normalizedDistance = Mathf.Clamp01(
            distance / Mathf.Max(0.01f, maximumDistance));
        float quadraticGrowth = normalizedDistance * normalizedDistance;
        return MaximumCrystalLength * quadraticGrowth /
            CrystalLengthScale;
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

    static void DestroyUnityObject(UnityEngine.Object value)
    {
        if (value == null)
            return;
        if (Application.isPlaying)
            Destroy(value);
        else
            DestroyImmediate(value);
    }

    sealed class SpikeVisual
    {
        public Transform Root;
        public Renderer[] Renderers;
        public float SpawnTime;
        public Vector3 FinalScale;
        public float Seed;
        public bool Endpoint;
        public bool Activated;
    }

    sealed class GroundVisual
    {
        public Transform Root;
        public MeshRenderer Renderer;
        public float SpawnTime;
        public float Lifetime;
        public Vector3 FinalScale;
        public float Seed;
        public bool Activated;
    }

    sealed class BurstSheetVisual
    {
        public Transform Root;
        public MeshRenderer Renderer;
        public float SpawnTime;
        public float Lifetime;
        public Vector3 FinalScale;
        public float Seed;
        public bool Activated;
    }
}
