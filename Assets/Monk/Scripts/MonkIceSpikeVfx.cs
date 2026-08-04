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
    const float ShatterParticleMaximumLifetime = 1.05f;
    const float GroundMinimumLifetime = 1.5f;
    const float GroundMaximumLifetime = 2.5f;
    const float EndpointStagger = 0.12f;
    const float MinimumCrystalLength = 0.4f;
    const float MaximumCrystalLength = 1f;
    const float EndpointOuterHalfWidth = 1.225f;
    const float SmokeExtraFullConeAngle = 20f;
    const float GroundPatchVisualScale = 0.5f;

    static readonly int VisibilityId =
        Shader.PropertyToID("_Visibility");
    static readonly int OpacityId = Shader.PropertyToID("_Opacity");
    static readonly int SeedId = Shader.PropertyToID("_Seed");

    readonly List<SpikeVisual> spikes = new();
    readonly List<GroundVisual> groundPatches = new();
    readonly List<BurstSheetVisual> burstSheets = new();
    MaterialPropertyBlock propertyBlock;
    Material crystalMaterial;
    Material shatterMaterial;
    Material groundMaterial;
    Material sheetMaterial;
    Material sparkMaterial;
    Mesh groundMesh;
    Mesh burstSheetMesh;
    Mesh shatterDebrisMesh;
    ParticleSystem sparkParticles;
    ParticleSystem shatterParticles;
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
        shatterDebrisMesh = BuildShatterDebrisMesh();
        BuildSparkParticles();
        BuildShatterParticles();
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
            size = Mathf.Clamp(
                size * RandomRange(random, 0.72f, 1.08f),
                MinimumCrystalLength,
                MaximumCrystalLength);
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
            float endpointLength = Mathf.Clamp(
                EvaluateSpikeSize(longitudinal, safeDistance) *
                    RandomRange(random, 0.78f, 1.06f),
                MinimumCrystalLength,
                MaximumCrystalLength);
            CreateSpike(
                crystalModel,
                worldPosition,
                spawnTime,
                endpointLength,
                true,
                random);
        }

        effectLifetime = travelDuration + EndpointStagger +
            CrystalLifetime + ShatterParticleMaximumLifetime + 0.1f;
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
        DestroyUnityObject(shatterMaterial);
        DestroyUnityObject(groundMaterial);
        DestroyUnityObject(sheetMaterial);
        DestroyUnityObject(sparkMaterial);
        DestroyUnityObject(groundMesh);
        DestroyUnityObject(burstSheetMesh);
        DestroyUnityObject(shatterDebrisMesh);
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
            new Color(0.90625f, 0.960063f, 1f, 1f));
        crystalMaterial.SetColor(
            "_DepthColor",
            new Color(0.054937f, 0.178758f, 0.203125f, 1f));
        crystalMaterial.SetColor(
            "_EdgeColor",
            new Color(0.90625f, 0.960063f, 1f, 1f));
        crystalMaterial.SetFloat("_NoiseScale", 2f);
        crystalMaterial.SetFloat("_NormalStrength", 0.3f);
        crystalMaterial.SetFloat("_HeightRatio", 0.05f);
        crystalMaterial.SetFloat("_BaseReflectFraction", 0.04f);
        crystalMaterial.SetFloat("_GlowContrast", 0.1f);
        crystalMaterial.SetFloat("_InteriorEmission", 0.5f);
        crystalMaterial.SetFloat("_EdgeEmission", 2f);
        crystalMaterial.SetFloat("_Visibility", 1f);

        shatterMaterial = new Material(crystalMaterial)
        {
            name = "MI_Monk_IceSpike_Shatter_Runtime",
        };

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
        sheetMaterial.SetFloat("_Intensity", 1.2f);

        sparkMaterial = new Material(sparkShader)
        {
            name = "MI_Monk_IceSpike_Spark_Runtime",
        };
    }

    void CreateSpike(
        GameObject crystalModel,
        Vector3 worldPosition,
        float spawnTime,
        float targetLength,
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
        float horizontalAngle = endpoint
            ? RandomRange(random, -38f, 38f)
            : RandomRange(random, -30f, 30f);
        spikeObject.transform.rotation =
            Quaternion.AngleAxis(horizontalAngle, Vector3.up) *
            attackFrame;

        GameObject model = Instantiate(
            crystalModel,
            spikeObject.transform);
        model.name = "SM_Ice_Magic_Crystal3";
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation =
            model.transform.localRotation *
            Quaternion.Euler(0f, 0f, 180f);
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

        float sourceLength = TryGetLocalMeshBounds(
            spikeObject.transform,
            out Bounds sourceBounds)
            ? Mathf.Max(
                sourceBounds.size.x,
                sourceBounds.size.y,
                sourceBounds.size.z)
            : 1f;
        float uniformScale = Mathf.Max(0.0001f, targetLength) /
            Mathf.Max(0.0001f, sourceLength);
        Vector3 finalScale = Vector3.one * uniformScale;

        // Keep SM_Ice_Magic_Crystal3's authored bent-spike silhouette. The
        // previous per-axis scale turned it into a different crystal shape.
        spikeObject.transform.localScale = finalScale;
        if (TryGetBounds(renderers, out Bounds bounds))
        {
            spikeObject.transform.position +=
                Vector3.up * (worldPosition.y - bounds.min.y);
        }
        spikeObject.transform.localScale = finalScale * 0.025f;
        spikeObject.SetActive(false);
        spikes.Add(new SpikeVisual
        {
            Root = spikeObject.transform,
            Renderers = renderers,
            SpawnTime = spawnTime,
            FinalScale = finalScale,
            SizeFactor = Mathf.Clamp01(
                targetLength / MaximumCrystalLength),
            GrowDuration = RandomRange(random, 0.14f, 0.25f),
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
        float visualSize = size * GroundPatchVisualScale;
        patchObject.transform.localScale = new Vector3(
            visualSize * RandomRange(random, 0.85f, 1.2f),
            1f,
            visualSize * RandomRange(random, 0.72f, 1.08f));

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
                MonkTempleBellRadialSmoke.EmitDirectionalPuff(
                    directionalSmokeParticles,
                    spike.Root.position,
                    transform.forward,
                    spike.SizeFactor,
                    spike.Endpoint,
                    directionalSmokeHalfAngle);
            }

            if (spike.Shattered)
                continue;
            if (age >= CrystalLifetime)
            {
                ShatterSpike(spike);
                continue;
            }

            float grow = Mathf.Clamp01(age / spike.GrowDuration);
            grow = 1f - Mathf.Pow(1f - grow, 3f);
            float settle = grow >= 1f
                ? 1f + Mathf.Sin(
                    Mathf.Clamp01((age - spike.GrowDuration) / 0.16f) *
                    Mathf.PI) * 0.035f
                : grow;
            spike.Root.localScale = spike.FinalScale *
                Mathf.Lerp(0.025f, settle, grow);

            propertyBlock.Clear();
            propertyBlock.SetFloat(VisibilityId, 1f);
            propertyBlock.SetFloat(SeedId, spike.Seed);
            foreach (Renderer renderer in spike.Renderers)
            {
                if (renderer != null)
                    renderer.SetPropertyBlock(propertyBlock);
            }
        }
    }

    void ShatterSpike(SpikeVisual spike)
    {
        spike.Shattered = true;
        if (shatterParticles == null ||
            !TryGetBounds(spike.Renderers, out Bounds bounds))
        {
            spike.Root.gameObject.SetActive(false);
            return;
        }

        float sizeFactor = spike.SizeFactor;
        int shardCount = spike.Endpoint
            ? Mathf.RoundToInt(Mathf.Lerp(3f, 5f, sizeFactor))
            : Mathf.RoundToInt(Mathf.Lerp(1f, 3f, sizeFactor));
        float fragmentScale = Mathf.Lerp(0.28f, 1f, sizeFactor);
        Vector3 shardAxis = spike.Root.up;
        Vector3 shardRight = spike.Root.right;
        Vector3 shardDepth = spike.Root.forward;
        float axisLength =
            Mathf.Abs(shardAxis.x) * bounds.size.x +
            Mathf.Abs(shardAxis.y) * bounds.size.y +
            Mathf.Abs(shardAxis.z) * bounds.size.z;
        float crossRadius = Mathf.Max(
            0.025f,
            Mathf.Min(bounds.extents.x, bounds.extents.z) * 0.32f);
        Vector3 outward = bounds.center - transform.position;
        outward.y = 0f;
        if (outward.sqrMagnitude <= 0.0001f)
            outward = transform.forward;
        outward.Normalize();

        System.Random random = new(
            unchecked(spike.Root.GetInstanceID() * 48611 ^
                      Mathf.RoundToInt(spike.Seed * 1000f)));
        shatterParticles.Play(false);
        for (int index = 0; index < shardCount; index++)
        {
            Vector3 velocityDirection =
                outward +
                shardRight * RandomRange(random, -0.9f, 0.9f) +
                shardDepth * RandomRange(random, -0.42f, 0.42f);
            velocityDirection.y = 0f;
            if (velocityDirection.sqrMagnitude <= 0.0001f)
                velocityDirection = transform.forward;
            velocityDirection.Normalize();
            Vector3 velocity =
                velocityDirection * RandomRange(random, 0.55f, 1.45f) +
                transform.forward * RandomRange(random, 0.12f, 0.48f) +
                Vector3.up * RandomRange(random, 0.42f, 1.18f);
            float width = RandomRange(random, 0.1f, 0.24f) *
                fragmentScale;
            float height = RandomRange(random, 0.16f, 0.38f) *
                fragmentScale;
            float depth = width * RandomRange(random, 0.68f, 1.15f);
            ParticleSystem.EmitParams emit = new()
            {
                position = bounds.center +
                    shardAxis * RandomRange(
                        random,
                        -axisLength * 0.42f,
                        axisLength * 0.42f) +
                    shardRight * RandomRange(
                        random,
                        -crossRadius,
                        crossRadius) +
                    shardDepth * RandomRange(
                        random,
                        -crossRadius,
                        crossRadius),
                velocity = velocity,
                rotation3D = new Vector3(
                    RandomRange(random, 0f, 360f),
                    RandomRange(random, 0f, 360f),
                    RandomRange(random, 0f, 360f)),
                startLifetime = RandomRange(random, 0.68f, 1.02f),
                startSize3D = new Vector3(width, height, depth),
                startColor = Color.white,
                randomSeed = (uint)(index + 1),
            };
            shatterParticles.Emit(emit, 1);
        }

        spike.Root.gameObject.SetActive(false);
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
            propertyBlock.SetFloat(OpacityId, grow * fade * 0.5f);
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

    void BuildShatterParticles()
    {
        GameObject particleObject = new("Crystal_Shatter");
        particleObject.transform.SetParent(transform, false);
        shatterParticles = particleObject.AddComponent<ParticleSystem>();
        shatterParticles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = shatterParticles.main;
        main.duration = 0.12f;
        main.loop = false;
        main.playOnAwake = false;
        main.startSpeed = 0f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.68f, 1.02f);
        main.startSize3D = true;
        main.startSize = 1f;
        main.startColor = Color.white;
        main.gravityModifier = new ParticleSystem.MinMaxCurve(0.85f, 1.3f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        main.maxParticles = 720;

        ParticleSystem.EmissionModule emission = shatterParticles.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = shatterParticles.shape;
        shape.enabled = false;

        ParticleSystem.SizeOverLifetimeModule size =
            shatterParticles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 0.72f),
                new Keyframe(0.1f, 1f),
                new Keyframe(0.72f, 0.88f),
                new Keyframe(1f, 0f)));

        ParticleSystem.RotationOverLifetimeModule rotation =
            shatterParticles.rotationOverLifetime;
        rotation.enabled = true;
        rotation.separateAxes = true;
        rotation.x = new ParticleSystem.MinMaxCurve(-3f, 3f);
        rotation.y = new ParticleSystem.MinMaxCurve(-4f, 4f);
        rotation.z = new ParticleSystem.MinMaxCurve(-3f, 3f);

        ParticleSystemRenderer renderer =
            particleObject.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Mesh;
        renderer.alignment = ParticleSystemRenderSpace.World;
        renderer.mesh = shatterDebrisMesh;
        renderer.sharedMaterial = shatterMaterial;
        renderer.enableGPUInstancing = true;
        renderer.sortingOrder = 8;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        shatterParticles.Play(false);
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

    static Mesh BuildSharpSpikeMesh()
    {
        const int sideCount = 7;
        float[] baseRadiusX =
        {
            0.5f, 0.43f, 0.57f, 0.47f, 0.54f, 0.41f, 0.55f,
        };
        float[] baseRadiusZ =
        {
            0.44f, 0.53f, 0.4f, 0.56f, 0.45f, 0.51f, 0.47f,
        };
        float[] middleRadiusX =
        {
            0.26f, 0.31f, 0.22f, 0.29f, 0.24f, 0.3f, 0.25f,
        };
        float[] middleRadiusZ =
        {
            0.29f, 0.23f, 0.32f, 0.24f, 0.28f, 0.22f, 0.3f,
        };
        float[] angleOffsets =
        {
            0.03f, -0.07f, 0.09f, -0.04f, 0.06f, -0.08f, 0.02f,
        };
        float[] middleHeightOffsets =
        {
            0.03f, -0.025f, 0.04f, -0.035f, 0.02f, -0.015f, 0.03f,
        };

        Vector3[] baseRing = new Vector3[sideCount];
        Vector3[] middleRing = new Vector3[sideCount];
        for (int index = 0; index < sideCount; index++)
        {
            float baseAngle = Mathf.PI * 2f * index / sideCount +
                angleOffsets[index];
            float middleAngle = baseAngle + 0.14f;
            baseRing[index] = new Vector3(
                Mathf.Cos(baseAngle) * baseRadiusX[index],
                0f,
                Mathf.Sin(baseAngle) * baseRadiusZ[index]);
            middleRing[index] = new Vector3(
                Mathf.Cos(middleAngle) * middleRadiusX[index],
                0.43f + middleHeightOffsets[index],
                Mathf.Sin(middleAngle) * middleRadiusZ[index]);
        }

        Vector3 bottomCenter = new(-0.04f, -0.025f, 0.03f);
        Vector3 tip = new(0.035f, 1f, -0.025f);
        Vector3 insidePoint = new(0f, 0.36f, 0f);
        List<Vector3> vertices = new(sideCount * 12);
        List<Vector3> normals = new(sideCount * 12);
        List<Vector2> uvs = new(sideCount * 12);
        List<int> triangles = new(sideCount * 12);
        for (int index = 0; index < sideCount; index++)
        {
            int next = (index + 1) % sideCount;
            AddSharpSpikeTriangle(
                vertices,
                normals,
                uvs,
                triangles,
                bottomCenter,
                baseRing[next],
                baseRing[index],
                insidePoint);
            if ((index & 1) == 0)
            {
                AddSharpSpikeTriangle(
                    vertices,
                    normals,
                    uvs,
                    triangles,
                    baseRing[index],
                    baseRing[next],
                    middleRing[index],
                    insidePoint);
                AddSharpSpikeTriangle(
                    vertices,
                    normals,
                    uvs,
                    triangles,
                    baseRing[next],
                    middleRing[next],
                    middleRing[index],
                    insidePoint);
            }
            else
            {
                AddSharpSpikeTriangle(
                    vertices,
                    normals,
                    uvs,
                    triangles,
                    baseRing[index],
                    baseRing[next],
                    middleRing[next],
                    insidePoint);
                AddSharpSpikeTriangle(
                    vertices,
                    normals,
                    uvs,
                    triangles,
                    baseRing[index],
                    middleRing[next],
                    middleRing[index],
                    insidePoint);
            }
            AddSharpSpikeTriangle(
                vertices,
                normals,
                uvs,
                triangles,
                middleRing[index],
                middleRing[next],
                tip,
                insidePoint);
        }

        Mesh mesh = new()
        {
            name = "MonkIceSpikeSharpSpike_Runtime",
        };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        return mesh;
    }

    static void AddSharpSpikeTriangle(
        List<Vector3> vertices,
        List<Vector3> normals,
        List<Vector2> uvs,
        List<int> triangles,
        Vector3 a,
        Vector3 b,
        Vector3 c,
        Vector3 insidePoint)
    {
        Vector3 normal = Vector3.Cross(b - a, c - a);
        Vector3 center = (a + b + c) / 3f;
        if (Vector3.Dot(normal, center - insidePoint) < 0f)
        {
            (b, c) = (c, b);
            normal = -normal;
        }
        normal.Normalize();

        Vector2 uvA = CalculateSharpSpikeUv(a);
        Vector2 uvB = CalculateSharpSpikeUv(b);
        Vector2 uvC = CalculateSharpSpikeUv(c);
        float minimumU = Mathf.Min(uvA.x, Mathf.Min(uvB.x, uvC.x));
        float maximumU = Mathf.Max(uvA.x, Mathf.Max(uvB.x, uvC.x));
        if (maximumU - minimumU > 0.5f)
        {
            if (uvA.x < 0.5f)
                uvA.x += 1f;
            if (uvB.x < 0.5f)
                uvB.x += 1f;
            if (uvC.x < 0.5f)
                uvC.x += 1f;
        }
        if (a.y > 0.95f)
            uvA.x = (uvB.x + uvC.x) * 0.5f;
        if (b.y > 0.95f)
            uvB.x = (uvA.x + uvC.x) * 0.5f;
        if (c.y > 0.95f)
            uvC.x = (uvA.x + uvB.x) * 0.5f;

        int vertexStart = vertices.Count;
        vertices.Add(a);
        vertices.Add(b);
        vertices.Add(c);
        normals.Add(normal);
        normals.Add(normal);
        normals.Add(normal);
        uvs.Add(uvA);
        uvs.Add(uvB);
        uvs.Add(uvC);
        triangles.Add(vertexStart);
        triangles.Add(vertexStart + 1);
        triangles.Add(vertexStart + 2);
    }

    static Vector2 CalculateSharpSpikeUv(Vector3 position)
    {
        float u = Mathf.Atan2(position.z, position.x) /
            (Mathf.PI * 2f) + 0.5f;
        return new Vector2(u, Mathf.Clamp01(position.y));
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

    static Mesh BuildShatterDebrisMesh()
    {
        Mesh mesh = new()
        {
            name = "MonkIceSpikeShatterDebris_Runtime",
        };
        const int sideCount = 7;
        float[] lowerRadiusX =
        {
            0.54f, 0.46f, 0.62f, 0.5f, 0.58f, 0.43f, 0.6f,
        };
        float[] lowerRadiusZ =
        {
            0.48f, 0.59f, 0.44f, 0.63f, 0.47f, 0.56f, 0.51f,
        };
        float[] upperRadiusX =
        {
            0.45f, 0.57f, 0.41f, 0.53f, 0.39f, 0.55f, 0.47f,
        };
        float[] upperRadiusZ =
        {
            0.55f, 0.4f, 0.58f, 0.43f, 0.52f, 0.46f, 0.61f,
        };
        float[] lowerAngleOffsets =
        {
            0.04f, -0.08f, 0.11f, -0.03f, 0.07f, -0.1f, 0.02f,
        };
        float[] upperAngleOffsets =
        {
            -0.07f, 0.09f, -0.02f, 0.12f, -0.09f, 0.04f, -0.05f,
        };
        float[] lowerHeightOffsets =
        {
            -0.04f, 0.03f, -0.02f, 0.05f, -0.01f, 0.02f, -0.05f,
        };
        float[] upperHeightOffsets =
        {
            0.04f, -0.03f, 0.02f, -0.05f, 0.01f, -0.02f, 0.05f,
        };

        Vector3[] lowerRing = new Vector3[sideCount];
        Vector3[] upperRing = new Vector3[sideCount];
        for (int index = 0; index < sideCount; index++)
        {
            float baseAngle = Mathf.PI * 2f * index / sideCount;
            float lowerAngle = baseAngle + lowerAngleOffsets[index];
            float upperAngle =
                baseAngle + 0.17f + upperAngleOffsets[index];
            lowerRing[index] = new Vector3(
                Mathf.Cos(lowerAngle) * lowerRadiusX[index],
                -0.23f + lowerHeightOffsets[index],
                Mathf.Sin(lowerAngle) * lowerRadiusZ[index]);
            upperRing[index] = new Vector3(
                Mathf.Cos(upperAngle) * upperRadiusX[index],
                0.24f + upperHeightOffsets[index],
                Mathf.Sin(upperAngle) * upperRadiusZ[index]);
        }

        Vector3 bottom = new(-0.13f, -0.57f, 0.08f);
        Vector3 top = new(0.09f, 0.6f, -0.12f);
        List<Vector3> vertices = new(sideCount * 12);
        List<Vector3> normals = new(sideCount * 12);
        List<Vector2> uvs = new(sideCount * 12);
        List<int> triangles = new(sideCount * 12);
        for (int index = 0; index < sideCount; index++)
        {
            int next = (index + 1) % sideCount;
            AddShatterTriangle(
                vertices,
                normals,
                uvs,
                triangles,
                bottom,
                lowerRing[next],
                lowerRing[index]);
            if ((index & 1) == 0)
            {
                AddShatterTriangle(
                    vertices,
                    normals,
                    uvs,
                    triangles,
                    lowerRing[index],
                    lowerRing[next],
                    upperRing[index]);
                AddShatterTriangle(
                    vertices,
                    normals,
                    uvs,
                    triangles,
                    lowerRing[next],
                    upperRing[next],
                    upperRing[index]);
            }
            else
            {
                AddShatterTriangle(
                    vertices,
                    normals,
                    uvs,
                    triangles,
                    lowerRing[index],
                    lowerRing[next],
                    upperRing[next]);
                AddShatterTriangle(
                    vertices,
                    normals,
                    uvs,
                    triangles,
                    lowerRing[index],
                    upperRing[next],
                    upperRing[index]);
            }
            AddShatterTriangle(
                vertices,
                normals,
                uvs,
                triangles,
                upperRing[index],
                upperRing[next],
                top);
        }

        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        return mesh;
    }

    static void AddShatterTriangle(
        List<Vector3> vertices,
        List<Vector3> normals,
        List<Vector2> uvs,
        List<int> triangles,
        Vector3 a,
        Vector3 b,
        Vector3 c)
    {
        Vector3 normal = Vector3.Cross(b - a, c - a);
        Vector3 center = (a + b + c) / 3f;
        if (Vector3.Dot(normal, center) < 0f)
        {
            (b, c) = (c, b);
            normal = -normal;
        }
        normal.Normalize();

        Vector2 uvA = CalculateShatterUv(a);
        Vector2 uvB = CalculateShatterUv(b);
        Vector2 uvC = CalculateShatterUv(c);
        float minimumU = Mathf.Min(uvA.x, Mathf.Min(uvB.x, uvC.x));
        float maximumU = Mathf.Max(uvA.x, Mathf.Max(uvB.x, uvC.x));
        if (maximumU - minimumU > 0.5f)
        {
            if (uvA.x < 0.5f)
                uvA.x += 1f;
            if (uvB.x < 0.5f)
                uvB.x += 1f;
            if (uvC.x < 0.5f)
                uvC.x += 1f;
        }

        int vertexStart = vertices.Count;
        vertices.Add(a);
        vertices.Add(b);
        vertices.Add(c);
        normals.Add(normal);
        normals.Add(normal);
        normals.Add(normal);
        uvs.Add(uvA);
        uvs.Add(uvB);
        uvs.Add(uvC);
        triangles.Add(vertexStart);
        triangles.Add(vertexStart + 1);
        triangles.Add(vertexStart + 2);
    }

    static Vector2 CalculateShatterUv(Vector3 position)
    {
        float u = Mathf.Atan2(position.z, position.x) /
            (Mathf.PI * 2f) + 0.5f;
        float v = Mathf.InverseLerp(-0.62f, 0.64f, position.y);
        return new Vector2(u, v);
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

    static bool TryGetLocalMeshBounds(
        Transform root,
        out Bounds bounds)
    {
        bounds = default;
        bool found = false;
        Matrix4x4 worldToRoot = root.worldToLocalMatrix;
        MeshFilter[] filters = root.GetComponentsInChildren<MeshFilter>(true);
        foreach (MeshFilter filter in filters)
        {
            Mesh mesh = filter.sharedMesh;
            if (mesh == null)
                continue;

            Bounds meshBounds = mesh.bounds;
            Vector3 center = meshBounds.center;
            Vector3 extents = meshBounds.extents;
            Matrix4x4 meshToRoot =
                worldToRoot * filter.transform.localToWorldMatrix;
            for (int x = -1; x <= 1; x += 2)
            {
                for (int y = -1; y <= 1; y += 2)
                {
                    for (int z = -1; z <= 1; z += 2)
                    {
                        Vector3 corner = center + Vector3.Scale(
                            extents,
                            new Vector3(x, y, z));
                        Vector3 point = meshToRoot.MultiplyPoint3x4(corner);
                        if (!found)
                        {
                            bounds = new Bounds(point, Vector3.zero);
                            found = true;
                        }
                        else
                        {
                            bounds.Encapsulate(point);
                        }
                    }
                }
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
        return Mathf.Lerp(
            MinimumCrystalLength,
            MaximumCrystalLength,
            quadraticGrowth);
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
        public float SizeFactor;
        public float GrowDuration;
        public float Seed;
        public bool Endpoint;
        public bool Activated;
        public bool Shattered;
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
