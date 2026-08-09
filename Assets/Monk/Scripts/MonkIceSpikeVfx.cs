using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Visual-only reconstruction of NS_Ice_Magic_IceSpike. All crystals are
/// packed into one runtime mesh, while per-crystal growth and visibility are
/// evaluated in the vertex shader. Terminal crystal bursts stay CPU-driven.
/// </summary>
[DisallowMultipleComponent]
public sealed class MonkIceSpikeVfx : MonoBehaviour
{
    public const float PrimarySpikeScatterRadius = 0.3f;
    public const float EndpointSpikeScatterRadius = 1f;

    const float CrystalLifetime = 2f;
    const float ShatterParticleMaximumLifetime = 1.05f;
    const float EndpointStagger = 0.12f;
    const float MinimumVisualSpacing = 0.135f;
    const float Stone1UniformScaleMinimum = 0.8f;
    const float Stone1UniformScaleMaximum = 1.6f;
    const float Stone2UniformScaleMinimum = 1.5f;
    const float Stone2UniformScaleMaximum = 3f;
    const float RotationVectorTiltTurns = 0.1f;
    const float RotationVectorYawTurns = 1f;
    const float EndpointOuterHalfWidth = EndpointSpikeScatterRadius;
    const float SmokeExtraFullConeAngle = 20f;
    const int GroundSampleWallHitCapacity = 16;
    const float GroundSampleWallProbeHeight = 0.24f;
    const float GroundSampleWallProbeRadius = 0.04f;
    const float GroundSampleWallStopPadding = 0.05f;
    const float GroundSampleWallNormalUpLimit = 0.65f;

    static readonly int VisibilityId =
        Shader.PropertyToID("_Visibility");
    static readonly int OpacityId = Shader.PropertyToID("_Opacity");
    static readonly int SeedId = Shader.PropertyToID("_Seed");
    static readonly int EffectTimeId = Shader.PropertyToID("_EffectTime");
    static readonly int CrystalLifetimeId =
        Shader.PropertyToID("_CrystalLifetime");
    static readonly int CombinedAnimationId =
        Shader.PropertyToID("_UseCombinedAnimation");
    static readonly RaycastHit[] GroundSampleWallHits =
        new RaycastHit[GroundSampleWallHitCapacity];

    readonly List<SpikeVisual> spikes = new();
    readonly List<BurstSheetVisual> burstSheets = new();
    readonly List<Vector3> combinedVertices = new();
    readonly List<Vector3> combinedNormals = new();
    readonly List<Vector4> combinedTangents = new();
    readonly List<Vector2> combinedUvs = new();
    readonly List<Vector4> combinedAnimationData0 = new();
    readonly List<Vector4> combinedAnimationData1 = new();
    readonly List<int> combinedTriangles = new();
    MaterialPropertyBlock propertyBlock;
    Material crystalMaterial;
    Material shatterMaterial;
    Material sheetMaterial;
    Material sparkMaterial;
    Mesh combinedCrystalMesh;
    Mesh burstSheetMesh;
    Mesh shatterDebrisMesh;
    ParticleSystem sparkParticles;
    ParticleSystem shatterParticles;
    ParticleSystem directionalSmokeParticles;
    MeshRenderer combinedCrystalRenderer;
    CrystalSourceGeometry crystalSourceGeometry;
    Action<MonkIceSpikeVfx> releaseToPool;
    float directionalSmokeHalfAngle;
    float elapsed;
    float effectLifetime;
    int activeSpikeVisualCount;
    bool prepared;
    bool initialized;
    bool shatterRendererPrewarming;

    public int PrimarySpikeCount { get; private set; }
    public int EndpointSpikeCount { get; private set; }
    public int ActivatedSpikeCount { get; private set; }
    public int GroundPatchCount => 0;
    public int BurstSheetCount => burstSheets.Count;
    public int CrystalRendererCount { get; private set; }
    public int EnabledRendererCount
    {
        get
        {
            int count = 0;
            if (combinedCrystalRenderer != null &&
                combinedCrystalRenderer.enabled &&
                combinedCrystalRenderer.gameObject.activeInHierarchy)
            {
                count++;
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
    public bool IsPrepared => prepared;
    public bool HasValidAssets { get; private set; }
    public bool IsShatterRendererPrewarming =>
        shatterRendererPrewarming;
    public int ShatterParticleCapacity => shatterParticles != null
        ? shatterParticles.main.maxParticles
        : 0;

    public void SetPoolRelease(Action<MonkIceSpikeVfx> releaseAction)
    {
        releaseToPool = releaseAction;
    }

    public void StopForPool()
    {
        initialized = false;
        if (sparkParticles != null)
        {
            sparkParticles.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        if (shatterParticles != null)
        {
            shatterParticles.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        RestoreShatterRendererAfterPrewarm();
        if (directionalSmokeParticles != null)
        {
            directionalSmokeParticles.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        if (combinedCrystalRenderer != null)
            combinedCrystalRenderer.enabled = false;
    }

    /// <summary>
    /// Submits the shatter renderer at its maximum particle capacity for one
    /// rendered frame. Object pooling prepares the ParticleSystem object, but
    /// D3D/WebGL geometry buffers are not grown until particles actually reach
    /// the camera render path. The material clips every warmup fragment, so
    /// the allocation happens without flashing the effect on screen.
    /// </summary>
    public bool BeginShatterRendererPrewarm()
    {
        if (!prepared ||
            shatterParticles == null ||
            shatterMaterial == null)
        {
            return false;
        }

        StopForPool();
        shatterRendererPrewarming = true;
        shatterMaterial.SetFloat(VisibilityId, 0f);

        ParticleSystem.MainModule main = shatterParticles.main;
        int particleCapacity = Mathf.Max(1, main.maxParticles);
        ParticleSystem.EmitParams warmupParticle = new()
        {
            position = transform.position,
            velocity = Vector3.zero,
            rotation3D = Vector3.zero,
            startLifetime = 1f,
            startSize3D = Vector3.one * 0.01f,
            startColor = Color.white,
            randomSeed = 1u,
        };
        shatterParticles.Play(false);
        shatterParticles.Emit(warmupParticle, particleCapacity);
        return shatterParticles.particleCount >= particleCapacity;
    }

    public void CompleteShatterRendererPrewarm()
    {
        if (shatterParticles != null)
        {
            shatterParticles.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        RestoreShatterRendererAfterPrewarm();
    }

    void RestoreShatterRendererAfterPrewarm()
    {
        if (shatterMaterial != null)
            shatterMaterial.SetFloat(VisibilityId, 1f);
        shatterRendererPrewarming = false;
    }

    public bool Prepare(
        GameObject crystalModel,
        Texture2D noiseTexture,
        Texture2D normalTexture,
        Shader crystalShader,
        Shader groundShader,
        Shader sparkShader)
    {
        if (prepared)
            return HasValidAssets;

        HasValidAssets =
            crystalModel != null &&
            noiseTexture != null &&
            normalTexture != null &&
            crystalShader != null &&
            groundShader != null &&
            sparkShader != null;
        if (!HasValidAssets)
            return false;

        if (!TryBuildCrystalSourceGeometry(
                crystalModel,
                out crystalSourceGeometry))
        {
            Debug.LogError(
                "[MonkIceSpikeVfx] The crystal model has no readable mesh " +
                "geometry.",
                this);
            HasValidAssets = false;
            return false;
        }

        propertyBlock = new MaterialPropertyBlock();
        BuildMaterials(
            noiseTexture,
            normalTexture,
            crystalShader,
            groundShader,
            sparkShader);
        burstSheetMesh = BuildBurstSheetMesh();
        shatterDebrisMesh = BuildShatterDebrisMesh();
        BuildSparkParticles();
        BuildShatterParticles();
        directionalSmokeParticles =
            MonkTempleBellRadialSmoke.CreateDirectionalEmitter(transform);
        EnsureCombinedCrystalRenderer();
        prepared = directionalSmokeParticles != null;
        HasValidAssets = prepared;
        return prepared;
    }

    public bool TryGetRuntimeBounds(out Bounds bounds)
    {
        if (combinedCrystalRenderer != null &&
            combinedCrystalRenderer.enabled &&
            combinedCrystalRenderer.gameObject.activeInHierarchy)
        {
            bounds = combinedCrystalRenderer.bounds;
            return true;
        }

        bounds = default;
        return false;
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
        if (!Prepare(
                crystalModel,
                noiseTexture,
                normalTexture,
                crystalShader,
                groundShader,
                sparkShader))
        {
            Debug.LogError(
                "[MonkIceSpikeVfx] Extracted IceSpike assets are missing.",
                this);
            FinishEffect();
            return;
        }

        ResetForPlay();

        Vector3 direction = Vector3.ProjectOnPlane(
            worldDirection,
            Vector3.up);
        if (direction.sqrMagnitude <= 0.0001f)
            direction = transform.forward;
        transform.rotation = Quaternion.LookRotation(
            direction.normalized,
            Vector3.up);

        float safeDistance = Mathf.Max(0.12f, distance);
        directionalSmokeHalfAngle =
            Mathf.Atan2(EndpointOuterHalfWidth, safeDistance) *
            Mathf.Rad2Deg + SmokeExtraFullConeAngle * 0.5f;
        // The authored spacing is also used by older prefab data and is much
        // denser than this silhouette needs. Keep the gameplay configuration
        // intact, but cap the visual density to a readable crystal chain.
        float safeSpacing = Mathf.Max(
            MinimumVisualSpacing,
            primarySpacing);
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
            // NS_Ice_Magic_IceSpike's Stone1 emitter samples a random point
            // from a 30 cm disc around every REF location event. The radius
            // is fixed along the whole path; it is not a widening cone.
            Vector2 discOffset = RandomPointInDisc(
                random,
                PrimarySpikeScatterRadius);
            Vector3 localPosition = new(
                discOffset.x,
                0f,
                safeDistance * lineProgress + discOffset.y);
            Vector3 worldPosition = transform.TransformPoint(localPosition);
            Vector3 lineCenter = transform.TransformPoint(
                new Vector3(0f, 0f, safeDistance * lineProgress));
            worldPosition = ClampGroundSampleToWalls(
                lineCenter,
                worldPosition,
                groundLayers);
            worldPosition = ProjectToGround(
                worldPosition,
                groundLayers,
                groundOffset);
            float uniformScale = RandomRange(
                random,
                Stone1UniformScaleMinimum,
                Stone1UniformScaleMaximum);
            float spawnTime = Mathf.Clamp(
                Mathf.Lerp(
                    0.03f,
                    Mathf.Max(0.04f, travelDuration),
                    lineProgress) +
                RandomRange(random, -0.012f, 0.018f),
                0.01f,
                Mathf.Max(0.04f, travelDuration));
            RegisterSpike(
                crystalSourceGeometry.Bounds,
                worldPosition,
                spawnTime,
                uniformScale,
                false,
                random);
        }

        Vector3 endpointCenter = transform.TransformPoint(
            new Vector3(0f, 0f, safeDistance));
        for (int index = 0; index < EndpointSpikeCount; index++)
        {
            // Stone2 receives the REF death event and samples its terminal
            // crystals from a separate one-metre disc.
            Vector2 discOffset = RandomPointInDisc(
                random,
                EndpointSpikeScatterRadius);
            Vector3 endpointSample = transform.TransformPoint(new Vector3(
                discOffset.x,
                0f,
                safeDistance + discOffset.y));
            endpointSample = ClampGroundSampleToWalls(
                endpointCenter,
                endpointSample,
                groundLayers);
            Vector3 worldPosition = ProjectToGround(
                endpointSample,
                groundLayers,
                groundOffset);
            float spawnTime = travelDuration +
                RandomRange(random, 0f, EndpointStagger);
            float uniformScale = RandomRange(
                random,
                Stone2UniformScaleMinimum,
                Stone2UniformScaleMaximum);
            RegisterSpike(
                crystalSourceGeometry.Bounds,
                worldPosition,
                spawnTime,
                uniformScale,
                true,
                random);
        }

        BuildCombinedCrystalMesh(crystalSourceGeometry);

        effectLifetime = travelDuration + EndpointStagger +
            CrystalLifetime + ShatterParticleMaximumLifetime + 0.1f;
        initialized = true;
    }

    Vector3 ClampGroundSampleToWalls(
        Vector3 sampleCenter,
        Vector3 groundSample,
        LayerMask layers)
    {
        float sampleY = groundSample.y;
        float probeY = transform.position.y + GroundSampleWallProbeHeight;
        sampleCenter.y = probeY;
        groundSample.y = probeY;
        Vector3 sampleOffset = groundSample - sampleCenter;
        float sampleDistance = sampleOffset.magnitude;
        if (sampleDistance <= 0.0001f)
        {
            groundSample.y = sampleY;
            return groundSample;
        }

        Vector3 sampleDirection = sampleOffset / sampleDistance;
        int hitCount = Physics.SphereCastNonAlloc(
            sampleCenter,
            GroundSampleWallProbeRadius,
            sampleDirection,
            GroundSampleWallHits,
            sampleDistance,
            layers,
            QueryTriggerInteraction.Ignore);
        float closestWallDistance = sampleDistance;
        for (int index = 0; index < hitCount; index++)
        {
            RaycastHit hit = GroundSampleWallHits[index];
            if (hit.collider == null ||
                Mathf.Abs(Vector3.Dot(hit.normal, Vector3.up)) >
                GroundSampleWallNormalUpLimit)
            {
                continue;
            }

            closestWallDistance = Mathf.Min(
                closestWallDistance,
                hit.distance);
        }

        if (closestWallDistance >= sampleDistance)
        {
            groundSample.y = sampleY;
            return groundSample;
        }

        Vector3 clampedSample = sampleCenter + sampleDirection * Mathf.Max(
            0f,
            closestWallDistance - GroundSampleWallStopPadding);
        clampedSample.y = sampleY;
        return clampedSample;
    }

    void Update()
    {
        if (!initialized)
            return;

        elapsed += Time.deltaTime;
        AnimateSpikes();
        AnimateBurstSheets();
        if (elapsed >= effectLifetime)
            FinishEffect();
    }

    void ResetForPlay()
    {
        RestoreShatterRendererAfterPrewarm();
        initialized = false;
        elapsed = 0f;
        effectLifetime = 0f;
        PrimarySpikeCount = 0;
        EndpointSpikeCount = 0;
        ActivatedSpikeCount = 0;
        activeSpikeVisualCount = 0;
        sparkParticles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);
        shatterParticles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);
        directionalSmokeParticles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);
        directionalSmokeParticles.Play(true);
        combinedCrystalRenderer.enabled = true;
    }

    void FinishEffect()
    {
        initialized = false;
        if (releaseToPool != null)
        {
            releaseToPool(this);
            return;
        }

        Destroy(gameObject);
    }

    void OnDestroy()
    {
        DestroyUnityObject(crystalMaterial);
        DestroyUnityObject(shatterMaterial);
        DestroyUnityObject(sheetMaterial);
        DestroyUnityObject(sparkMaterial);
        DestroyUnityObject(combinedCrystalMesh);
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
        crystalMaterial.SetFloat(CombinedAnimationId, 1f);
        crystalMaterial.SetFloat(CrystalLifetimeId, CrystalLifetime);

        shatterMaterial = new Material(crystalMaterial)
        {
            name = "MI_Monk_IceSpike_Shatter_Runtime",
        };
        shatterMaterial.SetFloat(CombinedAnimationId, 0f);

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

    void RegisterSpike(
        Bounds sourceBounds,
        Vector3 worldPosition,
        float spawnTime,
        float authoredUniformScale,
        bool endpoint,
        System.Random random)
    {
        Vector3 localGrowthPivot = transform.InverseTransformPoint(
            worldPosition);
        Quaternion localRotation = RandomNiagaraRotation(random);

        // Unreal's authored Mesh Scale is (1.5, 1.0, 1.5). Map its
        // Z-up mesh axes into Unity's Y-up mesh axes, then apply the
        // emitter's Random Uniform scale range.
        Vector3 localScale = new(
            authoredUniformScale * 1.5f,
            authoredUniformScale * 1.5f,
            authoredUniformScale);
        Matrix4x4 surfaceMatrix = Matrix4x4.TRS(
            localGrowthPivot,
            localRotation,
            localScale);
        float highestBaseY = CalculateHighestBaseY(
            sourceBounds,
            surfaceMatrix);
        float embedDepth = endpoint ? 0.12f : 0.07f;
        float verticalCorrection =
            localGrowthPivot.y - embedDepth - highestBaseY;
        Vector3 localPosition = localGrowthPivot +
            Vector3.up * verticalCorrection;
        Bounds localBounds = TransformBounds(
            sourceBounds,
            Matrix4x4.TRS(
                localPosition,
                localRotation,
                localScale));
        Bounds worldBounds = TransformBounds(
            localBounds,
            transform.localToWorldMatrix);
        SpikeVisual spike;
        if (activeSpikeVisualCount < spikes.Count)
        {
            spike = spikes[activeSpikeVisualCount];
        }
        else
        {
            spike = new SpikeVisual();
            spikes.Add(spike);
        }
        spike.Index = activeSpikeVisualCount;
        spike.LocalPosition = localPosition;
        spike.LocalGrowthPivot = localGrowthPivot;
        spike.LocalRotation = localRotation;
        spike.LocalScale = localScale;
        spike.WorldBounds = worldBounds;
        spike.SpawnTime = spawnTime;
        spike.SizeFactor = Mathf.InverseLerp(
            endpoint
                ? Stone2UniformScaleMinimum
                : Stone1UniformScaleMinimum,
            endpoint
                ? Stone2UniformScaleMaximum
                : Stone1UniformScaleMaximum,
            authoredUniformScale);
        spike.GrowDuration = RandomRange(random, 0.14f, 0.25f);
        spike.Seed = RandomRange(random, 0f, 100f);
        spike.Endpoint = endpoint;
        spike.Activated = false;
        spike.Shattered = false;
        activeSpikeVisualCount++;
    }

    void BuildCombinedCrystalMesh(CrystalSourceGeometry source)
    {
        int sourceVertexCount = source.Vertices.Length;
        int combinedVertexCount =
            sourceVertexCount * activeSpikeVisualCount;
        EnsureCapacity(combinedVertices, combinedVertexCount);
        EnsureCapacity(combinedNormals, combinedVertexCount);
        EnsureCapacity(combinedTangents, combinedVertexCount);
        EnsureCapacity(combinedUvs, combinedVertexCount);
        EnsureCapacity(combinedAnimationData0, combinedVertexCount);
        EnsureCapacity(combinedAnimationData1, combinedVertexCount);
        EnsureCapacity(
            combinedTriangles,
            source.Triangles.Length * activeSpikeVisualCount);
        combinedVertices.Clear();
        combinedNormals.Clear();
        combinedTangents.Clear();
        combinedUvs.Clear();
        combinedAnimationData0.Clear();
        combinedAnimationData1.Clear();
        combinedTriangles.Clear();

        for (int spikeIndex = 0;
             spikeIndex < activeSpikeVisualCount;
             spikeIndex++)
        {
            SpikeVisual spike = spikes[spikeIndex];
            int vertexOffset = combinedVertices.Count;
            Matrix4x4 crystalToEffect = Matrix4x4.TRS(
                spike.LocalPosition,
                spike.LocalRotation,
                spike.LocalScale);
            Matrix4x4 normalMatrix = crystalToEffect.inverse.transpose;
            float handedness = crystalToEffect.determinant < 0f ? -1f : 1f;
            Vector4 packedData0 = new(
                spike.LocalGrowthPivot.x,
                spike.LocalGrowthPivot.y,
                spike.LocalGrowthPivot.z,
                spike.SpawnTime);
            Vector4 packedData1 = new(
                spike.GrowDuration,
                spike.Seed,
                0f,
                0f);

            for (int index = 0; index < sourceVertexCount; index++)
            {
                combinedVertices.Add(crystalToEffect.MultiplyPoint3x4(
                    source.Vertices[index]));
                combinedNormals.Add(normalMatrix.MultiplyVector(
                    source.Normals[index]).normalized);
                Vector4 sourceTangent = source.Tangents[index];
                Vector3 tangent = crystalToEffect.MultiplyVector(
                    new Vector3(
                        sourceTangent.x,
                        sourceTangent.y,
                        sourceTangent.z)).normalized;
                combinedTangents.Add(new Vector4(
                    tangent.x,
                    tangent.y,
                    tangent.z,
                    sourceTangent.w * handedness));
                combinedUvs.Add(source.Uvs[index]);
                combinedAnimationData0.Add(packedData0);
                combinedAnimationData1.Add(packedData1);
            }

            foreach (int triangle in source.Triangles)
                combinedTriangles.Add(vertexOffset + triangle);
        }

        IndexFormat requiredIndexFormat =
            combinedVertexCount > ushort.MaxValue
                ? IndexFormat.UInt32
                : IndexFormat.UInt16;
        if (combinedCrystalMesh.indexFormat != requiredIndexFormat)
        {
            combinedCrystalMesh.Clear(false);
            combinedCrystalMesh.indexFormat = requiredIndexFormat;
        }
        else
        {
            combinedCrystalMesh.Clear(false);
        }
        combinedCrystalMesh.SetVertices(combinedVertices);
        combinedCrystalMesh.SetNormals(combinedNormals);
        combinedCrystalMesh.SetTangents(combinedTangents);
        combinedCrystalMesh.SetUVs(0, combinedUvs);
        combinedCrystalMesh.SetUVs(1, combinedAnimationData0);
        combinedCrystalMesh.SetUVs(2, combinedAnimationData1);
        combinedCrystalMesh.SetTriangles(combinedTriangles, 0, true);
        Bounds animatedBounds = combinedCrystalMesh.bounds;
        animatedBounds.Expand(animatedBounds.size * 0.04f);
        combinedCrystalMesh.bounds = animatedBounds;

        propertyBlock.Clear();
        propertyBlock.SetFloat(VisibilityId, 1f);
        propertyBlock.SetFloat(EffectTimeId, 0f);
        combinedCrystalRenderer.SetPropertyBlock(propertyBlock);
    }

    void EnsureCombinedCrystalRenderer()
    {
        combinedCrystalMesh = new Mesh
        {
            name = "MonkIceSpikeCrystals_Combined_Runtime",
        };
        combinedCrystalMesh.MarkDynamic();
        MeshFilter filter = gameObject.AddComponent<MeshFilter>();
        filter.sharedMesh = combinedCrystalMesh;
        combinedCrystalRenderer = gameObject.AddComponent<MeshRenderer>();
        combinedCrystalRenderer.sharedMaterial = crystalMaterial;
        combinedCrystalRenderer.shadowCastingMode = ShadowCastingMode.On;
        combinedCrystalRenderer.receiveShadows = true;
        combinedCrystalRenderer.lightProbeUsage =
            LightProbeUsage.BlendProbes;
        combinedCrystalRenderer.reflectionProbeUsage =
            ReflectionProbeUsage.Off;
        CrystalRendererCount = 1;
    }

    static void EnsureCapacity<T>(List<T> values, int capacity)
    {
        if (values.Capacity < capacity)
            values.Capacity = capacity;
    }

    static bool TryBuildCrystalSourceGeometry(
        GameObject crystalModel,
        out CrystalSourceGeometry geometry)
    {
        List<Vector3> vertices = new();
        List<Vector3> normals = new();
        List<Vector4> tangents = new();
        List<Vector2> uvs = new();
        List<int> triangles = new();
        bool foundBounds = false;
        Bounds bounds = default;
        Quaternion modelRotation = crystalModel.transform.localRotation *
            Quaternion.Euler(0f, 0f, 180f);
        Matrix4x4 modelToSpike = Matrix4x4.TRS(
            Vector3.zero,
            modelRotation,
            crystalModel.transform.localScale);
        Matrix4x4 worldToModel = crystalModel.transform.worldToLocalMatrix;

        foreach (MeshFilter filter in
                 crystalModel.GetComponentsInChildren<MeshFilter>(true))
        {
            Mesh mesh = filter.sharedMesh;
            if (mesh == null)
                continue;

            int vertexOffset = vertices.Count;
            Matrix4x4 meshToSpike = modelToSpike * worldToModel *
                filter.transform.localToWorldMatrix;
            Matrix4x4 normalMatrix = meshToSpike.inverse.transpose;
            float handedness = meshToSpike.determinant < 0f ? -1f : 1f;
            Vector3[] sourceVertices;
            Vector3[] sourceNormals;
            Vector4[] sourceTangents;
            Vector2[] sourceUvs;
            try
            {
                sourceVertices = mesh.vertices;
                sourceNormals = mesh.normals;
                sourceTangents = mesh.tangents;
                sourceUvs = mesh.uv;
            }
            catch (UnityException)
            {
                geometry = null;
                return false;
            }

            for (int index = 0; index < sourceVertices.Length; index++)
            {
                Vector3 position = meshToSpike.MultiplyPoint3x4(
                    sourceVertices[index]);
                vertices.Add(position);
                if (!foundBounds)
                {
                    bounds = new Bounds(position, Vector3.zero);
                    foundBounds = true;
                }
                else
                {
                    bounds.Encapsulate(position);
                }

                Vector3 normal = index < sourceNormals.Length
                    ? normalMatrix.MultiplyVector(
                        sourceNormals[index]).normalized
                    : Vector3.up;
                normals.Add(normal);
                Vector4 sourceTangent = index < sourceTangents.Length
                    ? sourceTangents[index]
                    : new Vector4(1f, 0f, 0f, 1f);
                Vector3 tangent = meshToSpike.MultiplyVector(
                    new Vector3(
                        sourceTangent.x,
                        sourceTangent.y,
                        sourceTangent.z)).normalized;
                tangents.Add(new Vector4(
                    tangent.x,
                    tangent.y,
                    tangent.z,
                    sourceTangent.w * handedness));
                uvs.Add(index < sourceUvs.Length
                    ? sourceUvs[index]
                    : Vector2.zero);
            }

            for (int subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
            {
                int[] sourceTriangles = mesh.GetTriangles(subMesh);
                foreach (int triangle in sourceTriangles)
                    triangles.Add(vertexOffset + triangle);
            }
        }

        if (!foundBounds || vertices.Count == 0 || triangles.Count == 0)
        {
            geometry = null;
            return false;
        }

        geometry = new CrystalSourceGeometry
        {
            Vertices = vertices.ToArray(),
            Normals = normals.ToArray(),
            Tangents = tangents.ToArray(),
            Uvs = uvs.ToArray(),
            Triangles = triangles.ToArray(),
            Bounds = bounds,
        };
        return true;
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
        if (combinedCrystalRenderer != null)
        {
            propertyBlock.Clear();
            propertyBlock.SetFloat(VisibilityId, 1f);
            propertyBlock.SetFloat(EffectTimeId, elapsed);
            combinedCrystalRenderer.SetPropertyBlock(propertyBlock);
        }

        for (int spikeIndex = 0;
             spikeIndex < activeSpikeVisualCount;
             spikeIndex++)
        {
            SpikeVisual spike = spikes[spikeIndex];
            float age = elapsed - spike.SpawnTime;
            if (age < 0f)
                continue;
            if (!spike.Activated)
            {
                spike.Activated = true;
                ActivatedSpikeCount++;
                MonkTempleBellRadialSmoke.EmitDirectionalPuff(
                    directionalSmokeParticles,
                    transform.TransformPoint(spike.LocalGrowthPivot),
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
        }
    }

    void ShatterSpike(SpikeVisual spike)
    {
        spike.Shattered = true;
        if (shatterParticles == null)
            return;

        Bounds bounds = spike.WorldBounds;

        float sizeFactor = spike.SizeFactor;
        int shardCount = spike.Endpoint
            ? Mathf.RoundToInt(Mathf.Lerp(3f, 5f, sizeFactor))
            : Mathf.RoundToInt(Mathf.Lerp(1f, 3f, sizeFactor));
        float fragmentScale = Mathf.Lerp(0.28f, 1f, sizeFactor);
        Quaternion worldRotation = transform.rotation * spike.LocalRotation;
        Vector3 shardAxis = worldRotation * Vector3.up;
        Vector3 shardRight = worldRotation * Vector3.right;
        Vector3 shardDepth = worldRotation * Vector3.forward;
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
            unchecked((spike.Index + 1) * 48611 ^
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

    static Bounds TransformBounds(Bounds source, Matrix4x4 matrix)
    {
        Vector3 center = source.center;
        Vector3 extents = source.extents;
        Bounds result = default;
        bool found = false;
        for (int x = -1; x <= 1; x += 2)
        {
            for (int y = -1; y <= 1; y += 2)
            {
                for (int z = -1; z <= 1; z += 2)
                {
                    Vector3 corner = center + Vector3.Scale(
                        extents,
                        new Vector3(x, y, z));
                    Vector3 point = matrix.MultiplyPoint3x4(corner);
                    if (!found)
                    {
                        result = new Bounds(point, Vector3.zero);
                        found = true;
                    }
                    else
                    {
                        result.Encapsulate(point);
                    }
                }
            }
        }
        return result;
    }

    static float CalculateHighestBaseY(
        Bounds source,
        Matrix4x4 matrix)
    {
        float highestBaseY = float.NegativeInfinity;
        for (int x = -1; x <= 1; x += 2)
        {
            for (int z = -1; z <= 1; z += 2)
            {
                Vector3 baseCorner = new(
                    source.center.x + source.extents.x * x,
                    source.min.y,
                    source.center.z + source.extents.z * z);
                highestBaseY = Mathf.Max(
                    highestBaseY,
                    matrix.MultiplyPoint3x4(baseCorner).y);
            }
        }
        return highestBaseY;
    }

    static Vector2 RandomPointInDisc(
        System.Random random,
        float radius)
    {
        float angle = RandomRange(random, 0f, Mathf.PI * 2f);
        float distance = Mathf.Sqrt((float)random.NextDouble()) * radius;
        return new Vector2(
            Mathf.Cos(angle) * distance,
            Mathf.Sin(angle) * distance);
    }

    static Quaternion RandomNiagaraRotation(System.Random random)
    {
        // InitialMeshOrientation consumes this as a rotation vector: its
        // direction is the rotation axis and its magnitude is measured in
        // turns. For this imported mesh UE X stays Unity X, UE Y maps to
        // Unity Z, and UE Z maps to Unity Y.
        Vector3 unrealRotationVector = new(
            RandomRange(
                random,
                -RotationVectorTiltTurns,
                RotationVectorTiltTurns),
            RandomRange(
                random,
                -RotationVectorTiltTurns,
                RotationVectorTiltTurns),
            RandomRange(
                random,
                -RotationVectorYawTurns,
                RotationVectorYawTurns));
        Vector3 unityRotationVector = new(
            unrealRotationVector.x,
            unrealRotationVector.z,
            unrealRotationVector.y);
        float turns = unityRotationVector.magnitude;
        if (turns <= 0.00001f)
            return Quaternion.identity;
        return Quaternion.AngleAxis(
            turns * 360f,
            unityRotationVector / turns);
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
        public int Index;
        public Vector3 LocalPosition;
        public Vector3 LocalGrowthPivot;
        public Quaternion LocalRotation;
        public Vector3 LocalScale;
        public Bounds WorldBounds;
        public float SpawnTime;
        public float SizeFactor;
        public float GrowDuration;
        public float Seed;
        public bool Endpoint;
        public bool Activated;
        public bool Shattered;
    }

    sealed class CrystalSourceGeometry
    {
        public Vector3[] Vertices;
        public Vector3[] Normals;
        public Vector4[] Tangents;
        public Vector2[] Uvs;
        public int[] Triangles;
        public Bounds Bounds;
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
