using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Lightning-element Monk E. Three atlas-driven beam emitters connect the
/// cast origin to moving arched endpoints with flickering branches and light.
/// </summary>
[DisallowMultipleComponent]
public sealed class MonkLightningTripleSweepVfx : MonoBehaviour
{
    const string MainBeamShaderResourcePath =
        "VFX/ChainLightning/ChainLightningAdditive";
    const string MainBeamTextureResourcePath =
        "VFX/ChainLightning/Textures/T_ChainLightningAtlas";
    const string ProceduralBeamShaderResourcePath =
        "VFX/Elements/Lightning/MonkLightningBeamVolume";
    const string ImpactShaderResourcePath =
        "VFX/Elements/Lightning/MonkLightningGroundRibbon";
    const string ImpactTextureResourcePath =
        "VFX/ChainLightning/Textures/T_ChainLightningImpactAtlas";
    const string GroundTrenchDepthMaskShaderResourcePath =
        "VFX/Elements/Lightning/MonkLightningGroundTrenchDepthMask";
    const string GroundTrenchInteriorShaderResourcePath =
        "VFX/Elements/Lightning/MonkLightningGroundTrenchInterior";
    const string GroundTrenchInteriorTextureResourcePath =
        "VFX/Elements/Lightning/Textures/T_MonkLightningTrenchInterior_v8";
    const string GroundTrenchEmissionMaskResourcePath =
        "VFX/Elements/Lightning/Textures/T_MonkLightningTrenchEmissionMask_v2";
    const string GroundTrenchSmokeShaderResourcePath =
        "VFX/Meteor/Imported/P_Smoke_C/Shaders/" +
        "SorceressMeteorRadialSmoke";
    const string GroundTrenchSmokeTextureResourcePath =
        "VFX/Meteor/Imported/P_Fire_Big/Textures/T_Smoke_Wisp";
    const string GroundTrenchSmokeNoiseResourcePath =
        "VFX/Meteor/Imported/P_Smoke_C/Textures/T_Smoke_B";
    const int LaneCount = 3;
    const int MainBeamAtlasRows = 4;
    const int BranchesPerLane = 6;
    const int ImpactAtlasColumns = 4;
    const int ImpactAtlasRows = 4;
    const int MinimumPathPointCount = 19;
    const float PathPointSpacing = 0.34f;
    const float MaximumLaneHalfWidth = 2.05f;
    const float RevealDuration = 0.14f;
    const float HoldDuration = 0.045f;
    const float FadeDuration = 0.14f;
    const float ImpactLifetime = 0.15f;
    const float NoiseRefreshInterval = 0.036f;
    const float GroundTrenchMinimumPointSpacing = 0.11f;
    const float GroundTrenchMaximumPointSpacing = 0.25f;
    const float GroundTrenchLateralJitter = 0.075f;
    const int GroundTrenchCurveSubdivisions = 2;
    const float GroundTrenchCurveBlend = 0.78f;
    const float GroundTrenchPinchChance = 0.14f;
    const float GroundTrenchAfterglowDuration = 6f;
    const float GroundTrenchFinalFadeDuration = 0.65f;
    const float GroundTrenchInitialEmissionStrength = 3.2f;
    const int GroundTrenchMinimumInitialSmokeCount = 7;
    const int GroundTrenchMaximumInitialSmokeCount = 9;
    const float GroundTrenchSmokeMinimumSpawnInterval = 0.035f;
    const float GroundTrenchSmokeMaximumSpawnInterval = 0.2f;
    const int GroundTrenchSurfaceColumnCount = 11;
    const int GroundTrenchCornerSegmentCount = 6;
    const int GroundTrenchInteriorColumnCount =
        GroundTrenchCornerSegmentCount * 2 + 4;
    const float GroundTrenchMaximumDepth = 0.2f;
    const float GroundTrenchCornerRadius = 0.05f;
    const float GroundTrenchWidthReductionPerSide = 0.05f;
    const float GroundTrenchTextureLengthTilesPerMeter = 0.6f;
    const float GroundTrenchTextureProfileTilesPerMeter = 1.3f;
    const int GroundPathWallHitCapacity = 32;
    const int GroundPathWallOverlapCapacity = 12;
    const float GroundPathWallProbeHeight = 0.24f;
    const float GroundPathWallProbeRadius = 0.09f;
    const float GroundPathWallStopPadding = 0.08f;
    const float GroundPathMinimumStopDistance = 0.12f;
    const float GroundPathWallNormalUpLimit = 0.65f;

    static readonly int MainTextureId = Shader.PropertyToID("_MainTex");
    static readonly int TintId = Shader.PropertyToID("_Tint");
    static readonly int AtlasStId = Shader.PropertyToID("_AtlasST");
    static readonly int OpacityId = Shader.PropertyToID("_Opacity");
    static readonly int EmissionStrengthId =
        Shader.PropertyToID("_EmissionStrength");
    static readonly int RevealId = Shader.PropertyToID("_Reveal");
    static readonly int RevealSoftnessId =
        Shader.PropertyToID("_RevealSoftness");
    static readonly int HeadIntensityId =
        Shader.PropertyToID("_HeadIntensity");
    static readonly int SeedId = Shader.PropertyToID("_Seed");
    static readonly int EdgePowerId = Shader.PropertyToID("_EdgePower");
    static readonly int BreakupId = Shader.PropertyToID("_Breakup");

    static bool loadAttempted;
    static Shader mainBeamShader;
    static Shader proceduralBeamShader;
    static Shader impactShader;
    static Shader groundTrenchDepthMaskShader;
    static Shader groundTrenchInteriorShader;
    static Shader groundTrenchSmokeShader;
    static Texture2D mainBeamTexture;
    static Texture2D impactTexture;
    static Texture2D groundTrenchInteriorTexture;
    static Texture2D groundTrenchEmissionMask;
    static Texture2D groundTrenchSmokeTexture;
    static Texture2D groundTrenchSmokeNoise;
    static Material sharedMainBeamMaterial;
    static Material sharedBeamMaterial;
    static Material sharedImpactMaterial;
    static Material sharedGroundTrenchDepthMaskMaterial;
    static Material sharedGroundTrenchInteriorMaterial;
    static Material sharedGroundTrenchSmokeMaterial;
    static readonly RaycastHit[] GroundPathWallHits =
        new RaycastHit[GroundPathWallHitCapacity];
    static readonly Collider[] GroundPathWallOverlaps =
        new Collider[GroundPathWallOverlapCapacity];

    readonly List<BeamLane> lanes = new();
    readonly List<Mesh> runtimeMeshes = new();
    float elapsed;
    float effectLifetime;
    float growthEndTime;
    float nextNoiseRefreshTime;
    int noiseGeneration;
    int baseSeed;
    float castDistance;
    float sharedWallStopDistance;
    LayerMask groundLayers;
    float groundOffset;
    System.Action<MonkLightningTripleSweepVfx> releaseToPool;
    bool initialized;
    bool groundTrenchSmokeBurstScheduled;
    int groundTrenchSmokeBurstCount;
    int groundTrenchSmokeEmittedCount;
    readonly float[] groundTrenchSmokeSpawnTimes =
        new float[GroundTrenchMaximumInitialSmokeCount];
    readonly int[] groundTrenchSmokeLaneIndices =
        new int[GroundTrenchMaximumInitialSmokeCount];

    public int LaneCountBuilt => lanes.Count;
    public int IndependentArcCount { get; private set; }
    public int MainBeamLayerCount { get; private set; }
    public int BranchBeamCount { get; private set; }
    public int ImpactCount { get; private set; }
    public int NoiseRegenerationCount { get; private set; }
    public bool IsPlaying => initialized;
    public bool DamageWindowComplete =>
        !initialized || elapsed > growthEndTime + HoldDuration;
    public bool UsesVolumetricTubeBeams => false;
    public bool UsesCrossRibbonBeams => false;
    public bool UsesAtlasLineBeams => true;
    public bool HasValidAssets =>
        mainBeamShader != null &&
        proceduralBeamShader != null &&
        impactShader != null &&
        groundTrenchDepthMaskShader != null &&
        groundTrenchInteriorShader != null &&
        groundTrenchSmokeShader != null &&
        mainBeamTexture != null &&
        impactTexture != null &&
        groundTrenchInteriorTexture != null &&
        groundTrenchEmissionMask != null &&
        groundTrenchSmokeTexture != null &&
        groundTrenchSmokeNoise != null &&
        sharedMainBeamMaterial != null &&
        sharedBeamMaterial != null &&
        sharedImpactMaterial != null &&
        sharedGroundTrenchDepthMaskMaterial != null &&
        sharedGroundTrenchInteriorMaterial != null &&
        sharedGroundTrenchSmokeMaterial != null;

    public static void PreloadAssets() => EnsureAssets();

    public void SetPoolRelease(
        System.Action<MonkLightningTripleSweepVfx> releaseAction)
    {
        releaseToPool = releaseAction;
    }

    public void StopForPool()
    {
        initialized = false;
        foreach (BeamLane lane in lanes)
        {
            if (lane?.Impact?.Sparks != null)
            {
                lane.Impact.Sparks.Stop(
                    true,
                    ParticleSystemStopBehavior.StopEmittingAndClear);
            }
            if (lane?.GroundTrench?.SmokeParticles != null)
            {
                lane.GroundTrench.SmokeParticles.Stop(
                    true,
                    ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }
    }

    /// <summary>
    /// Finds the nearest point on the currently revealed main lightning lanes.
    /// Gameplay damage uses the same paths as the visible strike, while branch
    /// arcs remain cosmetic.
    /// </summary>
    public bool TryGetDamageContact(
        Vector3 worldPoint,
        float hitRadius,
        out Vector3 sourcePoint,
        out Vector3 hitDirection)
    {
        sourcePoint = Vector3.zero;
        hitDirection = Vector3.zero;
        if (!initialized || lanes.Count == 0)
            return false;

        float radiusSquared =
            Mathf.Max(0.01f, hitRadius) * Mathf.Max(0.01f, hitRadius);
        float closestDistanceSquared = float.PositiveInfinity;
        foreach (BeamLane lane in lanes)
        {
            if (lane?.Path == null || lane.Path.Length < 2)
                continue;

            for (int index = 1; index < lane.Path.Length; index++)
            {
                Vector3 segmentStart =
                    transform.TransformPoint(lane.Path[index - 1]);
                Vector3 segmentEnd =
                    transform.TransformPoint(lane.Path[index]);
                Vector3 flatSegment = segmentEnd - segmentStart;
                flatSegment.y = 0f;
                float segmentLengthSquared = flatSegment.sqrMagnitude;
                if (segmentLengthSquared <= 0.0001f)
                    continue;

                Vector3 toPoint = worldPoint - segmentStart;
                toPoint.y = 0f;
                float interpolation = Mathf.Clamp01(
                    Vector3.Dot(toPoint, flatSegment) /
                    segmentLengthSquared);
                Vector3 candidate = Vector3.Lerp(
                    segmentStart,
                    segmentEnd,
                    interpolation);
                Vector3 separation = worldPoint - candidate;
                separation.y = 0f;
                float distanceSquared = separation.sqrMagnitude;
                if (distanceSquared >= closestDistanceSquared)
                    continue;

                closestDistanceSquared = distanceSquared;
                sourcePoint = candidate;
                hitDirection = flatSegment.normalized;
            }
        }

        return closestDistanceSquared <= radiusSquared;
    }

    public bool Initialize(
        Vector3 worldDirection,
        float distance,
        LayerMask castGroundLayers,
        float castGroundOffset)
    {
        if (!EnsureAssets())
            return false;

        initialized = false;
        elapsed = 0f;
        effectLifetime = 0f;
        growthEndTime = 0f;
        nextNoiseRefreshTime = 0f;
        noiseGeneration = 0;
        NoiseRegenerationCount = 0;
        sharedWallStopDistance = float.PositiveInfinity;
        groundTrenchSmokeBurstScheduled = false;
        groundTrenchSmokeBurstCount = 0;
        groundTrenchSmokeEmittedCount = 0;

        Vector3 direction = Vector3.ProjectOnPlane(
            worldDirection,
            Vector3.up);
        if (direction.sqrMagnitude <= 0.0001f)
            direction = transform.forward;
        if (direction.sqrMagnitude <= 0.0001f)
            direction = Vector3.forward;
        direction.Normalize();
        transform.rotation = Quaternion.LookRotation(direction, Vector3.up);

        castDistance = Mathf.Max(0.12f, distance);
        groundLayers = castGroundLayers;
        groundOffset = castGroundOffset;
        baseSeed = unchecked(
            GetInstanceID() * 48611 ^
            Mathf.RoundToInt(transform.position.sqrMagnitude * 97f));
        int pointCount = Mathf.Max(
            MinimumPathPointCount,
            Mathf.CeilToInt(castDistance / PathPointSpacing) + 1);

        if (lanes.Count == 0)
        {
            for (int laneIndex = 0; laneIndex < LaneCount; laneIndex++)
                lanes.Add(CreateLane(laneIndex, pointCount));
        }
        else
        {
            ResetForReplay(pointCount);
        }

        growthEndTime = RevealDuration;
        foreach (BeamLane lane in lanes)
        {
            growthEndTime = Mathf.Max(
                growthEndTime,
                lane.CompletionTime);
        }
        RebuildBeamPaths(true);
        effectLifetime = growthEndTime + HoldDuration + FadeDuration;
        foreach (BeamLane lane in lanes)
        {
            foreach (IndependentArc arc in lane.MainArcs)
            {
                effectLifetime = Mathf.Max(
                    effectLifetime,
                    arc.SpawnTime + arc.GrowDuration +
                    arc.HoldDuration + arc.FadeDuration);
            }
            foreach (BranchBeam branch in lane.Branches)
            {
                effectLifetime = Mathf.Max(
                    effectLifetime,
                    branch.SpawnTime + branch.GrowDuration +
                    branch.HoldDuration + branch.FadeDuration);
            }
        }
        effectLifetime = Mathf.Max(
            effectLifetime,
            growthEndTime + GroundTrenchAfterglowDuration);
        nextNoiseRefreshTime = NoiseRefreshInterval;
        initialized = true;
        UpdateIndependentBeams(0f, true);
        UpdateVisuals(0f);
        return true;
    }

    void Update()
    {
        if (!initialized)
            return;

        float deltaTime = Time.deltaTime;
        float previousElapsed = elapsed;
        elapsed += deltaTime;
        foreach (BeamLane lane in lanes)
        {
            float laneAge = Mathf.Max(0f, elapsed - lane.ReachDelay);
            lane.CurrentReach = Mathf.Max(
                0.012f,
                Mathf.SmoothStep(
                    0f,
                    1f,
                    Mathf.Clamp01(
                        laneAge /
                        (RevealDuration * lane.ReachDurationScale))));
        }
        bool refreshNoise = false;
        if (elapsed <= growthEndTime + HoldDuration &&
            elapsed + 0.0001f >= nextNoiseRefreshTime)
        {
            refreshNoise = true;
            while (elapsed + 0.0001f >= nextNoiseRefreshTime)
                nextNoiseRefreshTime += NoiseRefreshInterval;
        }
        if (elapsed <= growthEndTime ||
            previousElapsed <= growthEndTime ||
            refreshNoise)
        {
            RebuildBeamPaths(refreshNoise);
        }

        UpdateGroundTrenchSmoke();
        UpdateIndependentBeams(elapsed, false);
        UpdateVisuals(elapsed);
        if (elapsed < effectLifetime)
            return;

        initialized = false;
        if (releaseToPool != null)
            releaseToPool(this);
        else
            Destroy(gameObject);
    }

    void ResetForReplay(int pointCount)
    {
        foreach (BeamLane lane in lanes)
        {
            lane.CurrentReach = 0.012f;
            if (lane.Path == null || lane.Path.Length != pointCount)
            {
                lane.Path = new Vector3[pointCount];
                lane.WidthFactors = new float[pointCount];
            }

            foreach (IndependentArc arc in lane.MainArcs)
            {
                arc.NextNoiseTime = 0f;
                arc.NoiseGeneration = 0;
                arc.BaseSeed = baseSeed + lane.Index * 48611 +
                    arc.Index * 12289;
                SetLayersVisible(arc.Layers, false);
            }
            for (int branchIndex = 0;
                 branchIndex < lane.Branches.Count;
                 branchIndex++)
            {
                BranchBeam branch = lane.Branches[branchIndex];
                branch.NextNoiseTime = 0f;
                branch.NoiseGeneration = 0;
                branch.BaseSeed = baseSeed + lane.Index * 3571 +
                    branchIndex * 1223;
                SetLayersVisible(branch.Layers, false);
            }

            lane.MidpointLight.intensity = 0f;
            lane.Impact.SparksTriggered = false;
            lane.Impact.SparkSeed = baseSeed + lane.Index * 3571;
            lane.Impact.Sparks.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
            GroundTrenchVisual trench = lane.GroundTrench;
            int trenchSeed = baseSeed + lane.Index * 65537;
            trench.Seed = trenchSeed;
            trench.TextureOffset = new Vector2(
                PositiveModulo(trenchSeed, 1009) / 1009f,
                PositiveModulo(trenchSeed, 1013) / 1013f);
            trench.Random = new System.Random(trenchSeed);
            trench.SmokeRandom = new System.Random(
                unchecked(trenchSeed ^ 0x4A51B7D));
            trench.StablePoints.Clear();
            trench.LeftWidthFactors.Clear();
            trench.RightWidthFactors.Clear();
            trench.DepthFactors.Clear();
            trench.LastPointWasPinched = false;
            trench.NextPointSpacing = RandomRange(
                trench.Random,
                GroundTrenchMinimumPointSpacing,
                GroundTrenchMaximumPointSpacing);
            trench.StartTaperFraction = RandomRange(
                trench.Random,
                0.055f,
                0.145f);
            trench.EndTaperStart = RandomRange(
                trench.Random,
                0.82f,
                0.94f);
            trench.SmokeParticles.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
            trench.SmokeParticles.Play(true);
        }
    }

    void OnDestroy()
    {
        foreach (Mesh mesh in runtimeMeshes)
        {
            if (mesh != null)
                Destroy(mesh);
        }
        runtimeMeshes.Clear();
    }

    BeamLane CreateLane(int laneIndex, int pointCount)
    {
        int lane = laneIndex - 1;
        GameObject laneObject = new($"LightningBeamLane_{laneIndex}");
        laneObject.transform.SetParent(transform, false);
        System.Random laneRandom = new(
            baseSeed + laneIndex * 92821 + 1733);
        BeamLane result = new()
        {
            Index = laneIndex,
            LaneOffset = lane,
            Root = laneObject.transform,
            Path = new Vector3[pointCount],
            WidthFactors = new float[pointCount],
            CurrentReach = 0.012f,
            ReachDelay = RandomRange(laneRandom, 0f, 0.038f),
            ReachDurationScale = RandomRange(laneRandom, 0.76f, 1.24f),
            DistanceScale = RandomRange(laneRandom, 0.78f, 1.08f),
            SpreadScale = RandomRange(laneRandom, 0.66f, 1.38f),
            EndpointLateralJitter =
                RandomRange(laneRandom, -0.48f, 0.48f),
            ArchHeightScale = RandomRange(laneRandom, 0.52f, 1.48f),
            ArchApex = RandomRange(laneRandom, 0.31f, 0.7f),
            ArchSecondaryAmplitude =
                RandomRange(laneRandom, -0.24f, 0.24f),
            NoiseScale = RandomRange(laneRandom, 0.72f, 1.62f),
            ForwardCurvePower = RandomRange(laneRandom, 0.82f, 1.2f),
            LateralCurvePower = RandomRange(laneRandom, 0.62f, 1.32f),
            EndpointHeight = RandomRange(laneRandom, 0.14f, 0.24f),
            CurvatureBreakAngle = RandomRange(laneRandom, 18f, 32f),
        };
        result.CompletionTime =
            result.ReachDelay +
            RevealDuration * result.ReachDurationScale;

        float laneWidthScale = lane == 0 ? 1f : 0.9f;
        int segmentCount = laneRandom.Next(3, 6);
        for (int segmentIndex = 0;
             segmentIndex < segmentCount;
             segmentIndex++)
        {
            float nominalStart = segmentIndex / (float)segmentCount;
            float nominalEnd = (segmentIndex + 1f) / segmentCount;
            IndependentArc arc = new()
            {
                Index = segmentIndex,
                FullPath = new Vector3[9],
                VisiblePath = new Vector3[9],
                WidthFactors = new float[9],
                RouteStart = nominalStart,
                RouteEnd = nominalEnd,
                SpawnTime = result.ReachDelay +
                    nominalStart * RevealDuration *
                    result.ReachDurationScale * 0.72f +
                    RandomRange(laneRandom, 0f, 0.028f),
                GrowDuration = RandomRange(laneRandom, 0.042f, 0.095f),
                HoldDuration = RandomRange(laneRandom, 0.04f, 0.11f),
                FadeDuration = RandomRange(laneRandom, 0.065f, 0.14f),
                NoiseInterval = RandomRange(laneRandom, 0.021f, 0.052f),
                BaseSeed = baseSeed +
                    laneIndex * 48611 + segmentIndex * 12289,
                ArchAmplitude = RandomRange(laneRandom, -0.16f, 0.32f),
                SpatialFreedom = RandomRange(laneRandom, 0.72f, 1.45f),
                FlickerPhase = RandomRange(
                    laneRandom,
                    0f,
                    Mathf.PI * 2f),
                FlickerSpeed = RandomRange(laneRandom, 83f, 157f),
            };
            float widthVariation = RandomRange(laneRandom, 0.82f, 1.18f);
            arc.Layers.Add(CreateMainBeamLayer(
                result.Root,
                $"Arc{segmentIndex}_AtlasOuterGlow",
                arc.FullPath.Length,
                1.32f * laneWidthScale * widthVariation,
                new Color(0.08f, 0.38f, 1.55f, 1f),
                0.16f,
                20,
                laneIndex + segmentIndex + 1));
            arc.Layers.Add(CreateMainBeamLayer(
                result.Root,
                $"Arc{segmentIndex}_AtlasMainCurrent",
                arc.FullPath.Length,
                0.74f * laneWidthScale * widthVariation,
                new Color(0.28f, 1.1f, 1.45f, 1f),
                0.84f,
                21,
                laneIndex + segmentIndex));
            arc.Layers.Add(CreateMainBeamLayer(
                result.Root,
                $"Arc{segmentIndex}_AtlasWhiteCore",
                arc.FullPath.Length,
                0.255f * laneWidthScale * widthVariation,
                new Color(2.05f, 2.18f, 2.4f, 1f),
                1.1f,
                22,
                laneIndex + segmentIndex));
            result.MainArcs.Add(arc);
            IndependentArcCount++;
            MainBeamLayerCount += arc.Layers.Count;
        }

        result.MidpointLight = CreateBeamLight(
            result.Root,
            "MidpointLight",
            new Color(0.18f, 0.62f, 1f, 1f),
            2.8f);

        for (int branchIndex = 0;
             branchIndex < BranchesPerLane;
             branchIndex++)
        {
            BranchBeam branch = new()
            {
                Path = new Vector3[7],
                VisiblePath = new Vector3[7],
                WidthFactors = new float[7],
                AnchorNormalized = Mathf.Clamp(
                    Mathf.Lerp(
                        0.14f,
                        0.9f,
                        (branchIndex + 0.5f) / BranchesPerLane) +
                    RandomRange(laneRandom, -0.08f, 0.08f),
                    0.1f,
                    0.92f),
                FlickerPhase =
                    laneIndex * 2.17f + branchIndex * 1.37f,
                FlickerSpeed = 73f + branchIndex * 11f,
                GrowDuration = RandomRange(laneRandom, 0.03f, 0.075f),
                HoldDuration = RandomRange(laneRandom, 0.025f, 0.085f),
                FadeDuration = RandomRange(laneRandom, 0.045f, 0.105f),
                NoiseInterval = RandomRange(laneRandom, 0.018f, 0.048f),
                BaseSeed = baseSeed + laneIndex * 3571 +
                    branchIndex * 1223,
            };
            branch.SpawnTime = result.ReachDelay +
                branch.AnchorNormalized * RevealDuration *
                result.ReachDurationScale * 0.7f +
                RandomRange(laneRandom, 0.005f, 0.05f);
            branch.Layers.Add(CreateMainBeamLayer(
                result.Root,
                $"Branch{branchIndex}_AtlasGlow",
                branch.Path.Length,
                0.34f,
                new Color(0.08f, 0.48f, 1.45f, 1f),
                0.2f,
                19,
                laneIndex + branchIndex + 1));
            branch.Layers.Add(CreateMainBeamLayer(
                result.Root,
                $"Branch{branchIndex}_AtlasCore",
                branch.Path.Length,
                0.14f,
                new Color(1.1f, 1.65f, 2.15f, 1f),
                0.72f,
                23,
                laneIndex + branchIndex));
            result.Branches.Add(branch);
            BranchBeamCount++;
        }

        result.Impact = CreateEndpointImpact(
            result.Root,
            laneIndex,
            baseSeed + laneIndex * 3571);
        result.GroundTrench = CreateGroundTrench(
            result.Root,
            laneIndex,
            laneWidthScale,
            baseSeed + laneIndex * 65537);
        ImpactCount++;
        return result;
    }

    GroundTrenchVisual CreateGroundTrench(
        Transform parent,
        int laneIndex,
        float laneWidthScale,
        int seed)
    {
        GameObject trenchObject = new($"Lane{laneIndex}_GroundTrench");
        trenchObject.transform.SetParent(parent, false);
        Mesh surfaceMesh = new()
        {
            name = $"Lane{laneIndex}_GroundTrenchSurface_Runtime",
        };
        surfaceMesh.MarkDynamic();
        runtimeMeshes.Add(surfaceMesh);
        Mesh interiorMesh = new()
        {
            name = $"Lane{laneIndex}_GroundTrenchInterior_Runtime",
        };
        interiorMesh.MarkDynamic();
        runtimeMeshes.Add(interiorMesh);

        MeshRenderer depthMaskRenderer = CreateGroundTrenchRenderer(
            "ShallowTrenchDepthMask",
            trenchObject.transform,
            surfaceMesh,
            sharedGroundTrenchDepthMaskMaterial,
            0,
            false);
        MeshRenderer interiorRenderer = CreateGroundTrenchRenderer(
            "ShallowTrenchInterior",
            trenchObject.transform,
            interiorMesh,
            sharedGroundTrenchInteriorMaterial,
            -1,
            true);

        MaterialPropertyBlock depthMaskProperties = new();
        depthMaskProperties.SetFloat(OpacityId, 0f);
        depthMaskRenderer.SetPropertyBlock(depthMaskProperties);

        MaterialPropertyBlock interiorProperties = new();
        interiorProperties.SetFloat(OpacityId, 0f);
        interiorRenderer.SetPropertyBlock(interiorProperties);
        ParticleSystem smokeParticles = CreateGroundTrenchSmokeEmitter(
            trenchObject.transform,
            laneIndex,
            "Wisp",
            sharedGroundTrenchSmokeMaterial);
        System.Random smokeRandom = new(unchecked(seed ^ 0x4A51B7D));

        System.Random geometryRandom = new(seed);
        GroundTrenchVisual trench = new()
        {
            Root = trenchObject.transform,
            SurfaceMesh = surfaceMesh,
            InteriorMesh = interiorMesh,
            DepthMaskRenderer = depthMaskRenderer,
            DepthMaskProperties = depthMaskProperties,
            InteriorRenderer = interiorRenderer,
            InteriorProperties = interiorProperties,
            OpeningHalfWidth =
                0.195f * laneWidthScale -
                GroundTrenchWidthReductionPerSide,
            Seed = seed,
            TextureOffset = new Vector2(
                PositiveModulo(seed, 1009) / 1009f,
                PositiveModulo(seed, 1013) / 1013f),
            Random = geometryRandom,
            SmokeParticles = smokeParticles,
            SmokeRandom = smokeRandom,
        };
        trench.NextPointSpacing = RandomRange(
            geometryRandom,
            GroundTrenchMinimumPointSpacing,
            GroundTrenchMaximumPointSpacing);
        trench.StartTaperFraction = RandomRange(
            geometryRandom,
            0.055f,
            0.145f);
        trench.EndTaperStart = RandomRange(
            geometryRandom,
            0.82f,
            0.94f);
        return trench;
    }

    static MeshRenderer CreateGroundTrenchRenderer(
        string objectName,
        Transform parent,
        Mesh mesh,
        Material material,
        int sortingOrder,
        bool receiveLighting)
    {
        GameObject rendererObject = new(objectName);
        rendererObject.transform.SetParent(parent, false);
        MeshFilter filter = rendererObject.AddComponent<MeshFilter>();
        filter.sharedMesh = mesh;
        MeshRenderer renderer = rendererObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        ConfigureRenderer(renderer, sortingOrder);
        if (receiveLighting)
        {
            renderer.receiveShadows = true;
            renderer.lightProbeUsage = LightProbeUsage.BlendProbes;
        }
        return renderer;
    }

    static ParticleSystem CreateGroundTrenchSmokeEmitter(
        Transform parent,
        int laneIndex,
        string variantName,
        Material material)
    {
        GameObject smokeObject = new(
            $"Lane{laneIndex}_GroundTrenchSmoke_{variantName}_SubUV");
        smokeObject.transform.SetParent(parent, false);
        ParticleSystem particles =
            smokeObject.AddComponent<ParticleSystem>();
        particles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = particles.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration =
            GroundTrenchMaximumInitialSmokeCount *
            GroundTrenchSmokeMaximumSpawnInterval;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        main.stopAction = ParticleSystemStopAction.None;
        main.maxParticles = 192;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.15f, 1.9f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.66f, 1.38f);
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

        ParticleSystem.SizeOverLifetimeModule size =
            particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 0.55f),
                new Keyframe(0.28f, 0.9f),
                new Keyframe(0.72f, 1.28f),
                new Keyframe(1f, 1.48f)));

        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        Gradient smokeGradient = new();
        smokeGradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.92f, 0.92f, 0.92f), 0f),
                new GradientColorKey(new Color(0.72f, 0.72f, 0.72f), 0.58f),
                new GradientColorKey(new Color(0.48f, 0.48f, 0.48f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(0.76f, 0.12f),
                new GradientAlphaKey(0.58f, 0.62f),
                new GradientAlphaKey(0f, 1f),
            });
        color.color = new ParticleSystem.MinMaxGradient(smokeGradient);

        ParticleSystem.VelocityOverLifetimeModule velocity =
            particles.velocityOverLifetime;
        velocity.enabled = true;
        velocity.speedModifier = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 1f),
                new Keyframe(0.45f, 0.82f),
                new Keyframe(1f, 0.46f)));

        ParticleSystem.RotationOverLifetimeModule rotation =
            particles.rotationOverLifetime;
        rotation.enabled = true;
        rotation.z = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f);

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
            1f,
            AnimationCurve.Linear(0f, 0f, 1f, 0.999f));

        ParticleSystemRenderer renderer =
            particles.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.alignment = ParticleSystemRenderSpace.View;
        renderer.sortMode = ParticleSystemSortMode.Distance;
        renderer.sortingFudge = 0.12f;
        renderer.sortingOrder = 7;
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

        particles.Play(true);
        return particles;
    }

    TexturedBeamLayer CreateMainBeamLayer(
        Transform parent,
        string objectName,
        int pointCount,
        float width,
        Color tint,
        float opacity,
        int sortingOrder,
        int atlasRow)
    {
        GameObject layerObject = new(objectName);
        layerObject.transform.SetParent(parent, false);
        LineRenderer renderer = layerObject.AddComponent<LineRenderer>();
        renderer.sharedMaterial = sharedMainBeamMaterial;
        renderer.useWorldSpace = false;
        renderer.positionCount = pointCount;
        renderer.alignment = LineAlignment.View;
        renderer.textureMode = LineTextureMode.Stretch;
        renderer.numCapVertices = 0;
        renderer.numCornerVertices = 0;
        ConfigureRenderer(renderer, sortingOrder);

        MaterialPropertyBlock properties = new();
        properties.SetTexture(MainTextureId, mainBeamTexture);
        properties.SetColor(TintId, tint);
        properties.SetFloat(OpacityId, 0f);
        ConfigureMainBeamAtlasRow(
            renderer,
            properties,
            atlasRow);
        return new TexturedBeamLayer
        {
            Renderer = renderer,
            Properties = properties,
            BaseWidth = width,
            BaseOpacity = opacity,
            AtlasRowOffset = atlasRow,
        };
    }

    static Light CreateBeamLight(
        Transform parent,
        string objectName,
        Color color,
        float range)
    {
        GameObject lightObject = new(objectName);
        lightObject.transform.SetParent(parent, false);
        Light light = lightObject.AddComponent<Light>();
        light.type = LightType.Point;
        light.shadows = LightShadows.None;
        light.renderMode = LightRenderMode.ForcePixel;
        light.bounceIntensity = 0f;
        light.color = color;
        light.range = range;
        light.intensity = 0f;
        return light;
    }

    ImpactVisual CreateEndpointImpact(
        Transform parent,
        int laneIndex,
        int seed)
    {
        GameObject impactObject = new($"Lane{laneIndex}_EndpointImpact");
        impactObject.transform.SetParent(parent, false);
        MeshFilter filter = impactObject.AddComponent<MeshFilter>();
        Mesh mesh = BuildEndpointImpactMesh(1.05f, impactObject.name);
        filter.sharedMesh = mesh;
        runtimeMeshes.Add(mesh);

        MeshRenderer renderer = impactObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = sharedImpactMaterial;
        ConfigureRenderer(renderer, 25);

        int frame = PositiveModulo(seed, ImpactAtlasColumns * ImpactAtlasRows);
        int column = frame % ImpactAtlasColumns;
        int row = frame / ImpactAtlasColumns;
        MaterialPropertyBlock properties = new();
        properties.SetTexture(MainTextureId, impactTexture);
        properties.SetColor(
            TintId,
            new Color(0.1f, 1.15f, 1.7f, 1f));
        properties.SetVector(
            AtlasStId,
            new Vector4(
                1f / ImpactAtlasColumns,
                1f / ImpactAtlasRows,
                column / (float)ImpactAtlasColumns,
                (ImpactAtlasRows - 1 - row) /
                (float)ImpactAtlasRows));
        properties.SetFloat(OpacityId, 0f);
        properties.SetFloat(RevealId, 1f);
        properties.SetFloat(RevealSoftnessId, 0.01f);
        properties.SetFloat(HeadIntensityId, 0f);
        renderer.SetPropertyBlock(properties);
        ParticleSystem sparks = CreateEndpointSparks(
            impactObject.transform,
            laneIndex);
        return new ImpactVisual
        {
            Root = impactObject.transform,
            Renderer = renderer,
            Properties = properties,
            Sparks = sparks,
            SparkSeed = seed,
        };
    }

    ParticleSystem CreateEndpointSparks(
        Transform parent,
        int laneIndex)
    {
        GameObject sparkObject = new($"Lane{laneIndex}_EndpointSparks");
        sparkObject.transform.SetParent(parent, false);
        ParticleSystem particles = sparkObject.AddComponent<ParticleSystem>();
        particles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = particles.main;
        main.duration = ImpactLifetime;
        main.loop = false;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 24;
        main.startLifetime = ImpactLifetime;
        main.startSpeed = 0f;
        main.startSize = 0.035f;
        main.gravityModifier = 0.18f;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = false;

        ParticleSystemRenderer renderer =
            sparkObject.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = sharedBeamMaterial;
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.velocityScale = 0.12f;
        renderer.lengthScale = 3.2f;
        ConfigureRenderer(renderer, 27);

        MaterialPropertyBlock properties = new();
        properties.SetColor(
            TintId,
            new Color(0.62f, 1.55f, 1.95f, 1f));
        properties.SetFloat(OpacityId, 0.9f);
        properties.SetFloat(RevealId, 1f);
        properties.SetFloat(RevealSoftnessId, 0.02f);
        properties.SetFloat(HeadIntensityId, 0.35f);
        properties.SetFloat(SeedId, laneIndex * 13.7f);
        properties.SetFloat(EdgePowerId, 2.6f);
        properties.SetFloat(BreakupId, 0.22f);
        renderer.SetPropertyBlock(properties);
        return particles;
    }

    void RebuildBeamPaths(bool refreshNoise)
    {
        if (refreshNoise)
        {
            noiseGeneration++;
            NoiseRegenerationCount++;
        }
        foreach (BeamLane lane in lanes)
        {
            GenerateMainPath(
                lane,
                baseSeed +
                noiseGeneration * 104729 +
                lane.Index * 7919);
        }

        ResolveSharedWallStopDistance();
        if (!float.IsPositiveInfinity(sharedWallStopDistance))
        {
            foreach (BeamLane lane in lanes)
                ClampLanePathToWallStop(lane, sharedWallStopDistance);
        }

        foreach (BeamLane lane in lanes)
        {
            if (refreshNoise)
            {
                UpdateArcRangesFromCurvature(
                    lane,
                    baseSeed + noiseGeneration * 8191 +
                    lane.Index * 131071);
            }

            UpdateGroundTrenchGeometry(lane);
            lane.Impact.Root.localPosition =
                lane.Path[^1] + Vector3.up * 0.025f;
            lane.MidpointLight.transform.localPosition =
                lane.Path[lane.Path.Length / 2];
        }
    }

    void ResolveSharedWallStopDistance()
    {
        float nearestStopDistance = sharedWallStopDistance;
        foreach (BeamLane lane in lanes)
        {
            if (!TryResolveLaneWallStopDistance(
                    lane,
                    out float laneStopDistance))
            {
                continue;
            }

            nearestStopDistance = Mathf.Min(
                nearestStopDistance,
                laneStopDistance);
        }

        sharedWallStopDistance = nearestStopDistance;
    }

    bool TryResolveLaneWallStopDistance(
        BeamLane lane,
        out float stopDistance)
    {
        stopDistance = float.PositiveInfinity;
        if (lane?.Path == null || lane.Path.Length < 2)
            return false;

        float probeY = transform.position.y + GroundPathWallProbeHeight;
        Vector3 castForward = transform.forward;
        castForward.y = 0f;
        if (castForward.sqrMagnitude <= 0.0001f)
            castForward = Vector3.forward;
        else
            castForward.Normalize();

        Vector3 firstProbe = transform.TransformPoint(lane.Path[0]);
        firstProbe.y = probeY;
        if (IsGroundPathWallOverlap(firstProbe))
        {
            stopDistance = GroundPathMinimumStopDistance;
            return true;
        }

        for (int index = 1; index < lane.Path.Length; index++)
        {
            Vector3 segmentStart =
                transform.TransformPoint(lane.Path[index - 1]);
            Vector3 segmentEnd = transform.TransformPoint(lane.Path[index]);
            segmentStart.y = probeY;
            segmentEnd.y = probeY;

            Vector3 segment = segmentEnd - segmentStart;
            float segmentLength = segment.magnitude;
            if (segmentLength <= 0.0001f)
                continue;

            Vector3 segmentDirection = segment / segmentLength;
            int hitCount = Physics.SphereCastNonAlloc(
                segmentStart,
                GroundPathWallProbeRadius,
                segmentDirection,
                GroundPathWallHits,
                segmentLength,
                groundLayers,
                QueryTriggerInteraction.Ignore);
            for (int hitIndex = 0; hitIndex < hitCount; hitIndex++)
            {
                RaycastHit hit = GroundPathWallHits[hitIndex];
                if (hit.collider == null ||
                    Mathf.Abs(Vector3.Dot(hit.normal, Vector3.up)) >
                    GroundPathWallNormalUpLimit)
                {
                    continue;
                }

                float safeTravel = Mathf.Max(
                    0f,
                    hit.distance - GroundPathWallStopPadding);
                Vector3 safePoint =
                    segmentStart + segmentDirection * safeTravel;
                float hitStopDistance = Vector3.Dot(
                    safePoint - transform.position,
                    castForward);
                stopDistance = Mathf.Min(
                    stopDistance,
                    Mathf.Max(
                        GroundPathMinimumStopDistance,
                        hitStopDistance));
            }
        }

        return !float.IsPositiveInfinity(stopDistance);
    }

    bool IsGroundPathWallOverlap(Vector3 probeCenter)
    {
        int overlapCount = Physics.OverlapSphereNonAlloc(
            probeCenter,
            GroundPathWallProbeRadius,
            GroundPathWallOverlaps,
            groundLayers,
            QueryTriggerInteraction.Ignore);
        for (int index = 0; index < overlapCount; index++)
        {
            Collider overlap = GroundPathWallOverlaps[index];
            if (overlap == null)
                continue;

            Vector3 closestPoint = overlap.ClosestPoint(probeCenter);
            Vector3 surfaceDirection = probeCenter - closestPoint;
            if (surfaceDirection.sqrMagnitude <= 0.000001f)
                return true;
            if (Mathf.Abs(Vector3.Dot(
                    surfaceDirection.normalized,
                    Vector3.up)) <= GroundPathWallNormalUpLimit)
            {
                return true;
            }
        }

        return false;
    }

    void ClampLanePathToWallStop(BeamLane lane, float stopDistance)
    {
        if (lane?.Path == null || lane.Path.Length < 2)
            return;

        int crossingIndex = -1;
        for (int index = 1; index < lane.Path.Length; index++)
        {
            if (lane.Path[index].z + 0.0001f < stopDistance)
                continue;

            crossingIndex = index;
            break;
        }
        if (crossingIndex < 0)
            return;

        Vector3 previous = lane.Path[crossingIndex - 1];
        Vector3 current = lane.Path[crossingIndex];
        float forwardDelta = current.z - previous.z;
        float interpolation = Mathf.Abs(forwardDelta) <= 0.0001f
            ? 0f
            : Mathf.Clamp01(
                (stopDistance - previous.z) / forwardDelta);
        Vector3 stopLocal = Vector3.Lerp(previous, current, interpolation);
        Vector3 stopWorld = transform.TransformPoint(stopLocal);
        stopWorld = ProjectToGround(
            stopWorld,
            groundLayers,
            groundOffset) + Vector3.up * lane.EndpointHeight;
        stopLocal = transform.InverseTransformPoint(stopWorld);

        for (int index = crossingIndex; index < lane.Path.Length; index++)
            lane.Path[index] = stopLocal;
    }

    void UpdateGroundTrenchGeometry(BeamLane lane)
    {
        GroundTrenchVisual trench = lane.GroundTrench;
        Vector3 endpointWorld = transform.TransformPoint(lane.Path[^1]);
        endpointWorld = ProjectToGround(
            endpointWorld,
            groundLayers,
            groundOffset + 0.008f);
        Vector3 endpointLocal = trench.Root.InverseTransformPoint(endpointWorld);

        if (trench.StablePoints.Count == 0)
        {
            Vector3 startWorld = transform.TransformPoint(lane.Path[0]);
            startWorld = ProjectToGround(
                startWorld,
                groundLayers,
                groundOffset + 0.008f);
            AppendGroundTrenchControlPoint(
                trench,
                trench.Root.InverseTransformPoint(startWorld));
        }

        Vector3 stablePoint = trench.StablePoints[^1];
        Vector3 toEndpoint = endpointLocal - stablePoint;
        while (toEndpoint.magnitude > trench.NextPointSpacing)
        {
            Vector3 direction = toEndpoint.normalized;
            Vector3 side = Vector3.Cross(Vector3.up, direction);
            if (side.sqrMagnitude <= 0.0001f)
                side = Vector3.right;
            else
                side.Normalize();

            float lateralJitter = RandomRange(
                trench.Random,
                -GroundTrenchLateralJitter,
                GroundTrenchLateralJitter);
            Vector3 nextPoint =
                stablePoint + direction * trench.NextPointSpacing +
                side * lateralJitter;
            Vector3 nextPointWorld = trench.Root.TransformPoint(nextPoint);
            nextPointWorld = ProjectToGround(
                nextPointWorld,
                groundLayers,
                groundOffset + 0.008f);
            nextPoint = trench.Root.InverseTransformPoint(nextPointWorld);

            AppendGroundTrenchControlPoint(trench, nextPoint);
            trench.NextPointSpacing = RandomRange(
                trench.Random,
                GroundTrenchMinimumPointSpacing,
                GroundTrenchMaximumPointSpacing);
            stablePoint = nextPoint;
            toEndpoint = endpointLocal - stablePoint;
        }

        RebuildGroundTrenchMesh(trench, endpointLocal);
    }

    static void AppendGroundTrenchControlPoint(
        GroundTrenchVisual trench,
        Vector3 localPoint)
    {
        int pointIndex = trench.StablePoints.Count;
        trench.StablePoints.Add(localPoint);

        if (pointIndex == 0)
        {
            trench.LeftWidthFactors.Add(RandomRange(
                trench.Random,
                0.68f,
                0.96f));
            trench.RightWidthFactors.Add(RandomRange(
                trench.Random,
                0.68f,
                0.96f));
            trench.DepthFactors.Add(RandomRange(
                trench.Random,
                0.66f,
                0.9f));
            return;
        }

        bool pinch = pointIndex > 2 &&
            !trench.LastPointWasPinched &&
            trench.Random.NextDouble() < GroundTrenchPinchChance;
        float sharedWidthTarget = pinch
            ? RandomRange(trench.Random, 0.28f, 0.54f)
            : RandomRange(trench.Random, 0.66f, 1.38f);
        float leftTarget = sharedWidthTarget * RandomRange(
            trench.Random,
            0.7f,
            1.3f);
        float rightTarget = sharedWidthTarget * RandomRange(
            trench.Random,
            0.7f,
            1.3f);
        float widthResponse = pinch
            ? RandomRange(trench.Random, 0.72f, 0.9f)
            : RandomRange(trench.Random, 0.38f, 0.68f);

        trench.LeftWidthFactors.Add(Mathf.Clamp(
            Mathf.Lerp(
                trench.LeftWidthFactors[^1],
                leftTarget,
                widthResponse),
            0.24f,
            1.52f));
        trench.RightWidthFactors.Add(Mathf.Clamp(
            Mathf.Lerp(
                trench.RightWidthFactors[^1],
                rightTarget,
                widthResponse),
            0.24f,
            1.52f));

        float depthTarget = pinch
            ? RandomRange(trench.Random, 0.48f, 0.72f)
            : RandomRange(trench.Random, 0.68f, 1.18f);
        trench.DepthFactors.Add(Mathf.Clamp(
            Mathf.Lerp(
                trench.DepthFactors[^1],
                depthTarget,
                RandomRange(trench.Random, 0.42f, 0.72f)),
            0.46f,
            1.2f));
        trench.LastPointWasPinched = pinch;
    }

    static Vector3 EvaluateCatmullRom(
        Vector3 previous,
        Vector3 start,
        Vector3 end,
        Vector3 next,
        float t)
    {
        float tSquared = t * t;
        float tCubed = tSquared * t;
        return 0.5f *
            (2f * start +
             (-previous + end) * t +
             (2f * previous - 5f * start + 4f * end - next) *
                tSquared +
             (-previous + 3f * start - 3f * end + next) * tCubed);
    }

    void UpdateGroundTrenchSmoke()
    {
        if (lanes.Count == 0)
            return;
        if (groundTrenchSmokeBurstScheduled &&
            groundTrenchSmokeEmittedCount >=
                groundTrenchSmokeBurstCount)
        {
            return;
        }

        if (!groundTrenchSmokeBurstScheduled)
        {
            foreach (BeamLane lane in lanes)
            {
                GroundTrenchVisual trench = lane.GroundTrench;
                if (trench.SmokeParticles == null ||
                    trench.StablePoints.Count < 2 ||
                    elapsed < lane.CompletionTime)
                {
                    return;
                }
            }

            ScheduleGroundTrenchSmokeBurst();
        }

        while (groundTrenchSmokeEmittedCount <
                   groundTrenchSmokeBurstCount &&
               elapsed + 0.0001f >= groundTrenchSmokeSpawnTimes[
                   groundTrenchSmokeEmittedCount])
        {
            int laneIndex = groundTrenchSmokeLaneIndices[
                groundTrenchSmokeEmittedCount];
            EmitGroundTrenchSmoke(lanes[laneIndex].GroundTrench, 1);
            groundTrenchSmokeEmittedCount++;
        }
    }

    void ScheduleGroundTrenchSmokeBurst()
    {
        System.Random burstRandom = new(unchecked(baseSeed ^ 0x6B13A5D));
        groundTrenchSmokeBurstCount = burstRandom.Next(
            GroundTrenchMinimumInitialSmokeCount,
            GroundTrenchMaximumInitialSmokeCount + 1);
        float nextSpawnTime = elapsed + RandomRange(
            burstRandom,
            0f,
            0.06f);
        for (int index = 0;
             index < groundTrenchSmokeBurstCount;
             index++)
        {
            groundTrenchSmokeSpawnTimes[index] = nextSpawnTime;
            groundTrenchSmokeLaneIndices[index] =
                burstRandom.Next(0, lanes.Count);
            if (index + 1 < groundTrenchSmokeBurstCount)
            {
                nextSpawnTime += RandomRange(
                    burstRandom,
                    GroundTrenchSmokeMinimumSpawnInterval,
                    GroundTrenchSmokeMaximumSpawnInterval);
            }
        }
        groundTrenchSmokeBurstScheduled = true;
    }

    static void EmitGroundTrenchSmoke(
        GroundTrenchVisual trench,
        int particleCount)
    {
        for (int index = 0; index < particleCount; index++)
        {
            int pathIndex = trench.SmokeRandom.Next(
                1,
                trench.StablePoints.Count);
            Vector3 pathPosition = trench.Root.TransformPoint(
                trench.StablePoints[pathIndex]);
            int previousPathIndex = Mathf.Max(0, pathIndex - 1);
            int nextPathIndex = Mathf.Min(
                trench.StablePoints.Count - 1,
                pathIndex + 1);
            Vector3 pathDirection = trench.Root.TransformDirection(
                trench.StablePoints[nextPathIndex] -
                trench.StablePoints[previousPathIndex]);
            pathDirection.y = 0f;
            if (pathDirection.sqrMagnitude <= 0.0001f)
                pathDirection = trench.Root.forward;
            pathDirection.Normalize();
            Vector3 pathSide = Vector3.Cross(
                Vector3.up,
                pathDirection).normalized;
            float angle = RandomRange(
                trench.SmokeRandom,
                0f,
                Mathf.PI * 2f);
            Vector3 driftDirection = new(
                Mathf.Cos(angle),
                0f,
                Mathf.Sin(angle));
            float spawnRadius = RandomRange(
                trench.SmokeRandom,
                0f,
                trench.OpeningHalfWidth * 0.62f);
            float forwardSpeed = RandomRange(
                trench.SmokeRandom,
                0.72f,
                1.38f);
            float sideSpeed = RandomRange(
                trench.SmokeRandom,
                -0.28f,
                0.28f);

            ParticleSystem.EmitParams emit = new()
            {
                position =
                    pathPosition +
                    driftDirection * spawnRadius +
                    Vector3.up * RandomRange(
                        trench.SmokeRandom,
                        0.025f,
                        0.07f),
                velocity =
                    Vector3.up * RandomRange(
                        trench.SmokeRandom,
                        1.02f,
                        1.68f) +
                    pathDirection * forwardSpeed +
                    pathSide * sideSpeed,
                startLifetime = RandomRange(
                    trench.SmokeRandom,
                    1.15f,
                    1.9f),
                startSize = RandomRange(
                    trench.SmokeRandom,
                    0.66f,
                    1.38f),
                rotation = RandomRange(
                    trench.SmokeRandom,
                    -Mathf.PI,
                    Mathf.PI),
                startColor = new Color(
                    0.92f,
                    0.92f,
                    0.92f,
                    RandomRange(
                        trench.SmokeRandom,
                        0.72f,
                        0.94f)),
                randomSeed = (uint)trench.SmokeRandom.Next(
                    1,
                    int.MaxValue),
            };
            trench.SmokeParticles.Emit(emit, 1);
        }
    }

    void RebuildGroundTrenchMesh(
        GroundTrenchVisual trench,
        Vector3 endpointLocal)
    {
        int stableCount = trench.StablePoints.Count;
        bool appendEndpoint = stableCount == 0 ||
            Vector3.Distance(trench.StablePoints[^1], endpointLocal) > 0.01f;
        int controlPointCount = stableCount + (appendEndpoint ? 1 : 0);
        if (controlPointCount < 2)
        {
            trench.SurfaceMesh.Clear();
            trench.InteriorMesh.Clear();
            return;
        }

        Vector3[] controlCenters = new Vector3[controlPointCount];
        float[] controlLeftWidths = new float[controlPointCount];
        float[] controlRightWidths = new float[controlPointCount];
        float[] controlDepths = new float[controlPointCount];
        for (int index = 0; index < stableCount; index++)
        {
            controlCenters[index] = trench.StablePoints[index];
            controlLeftWidths[index] = trench.LeftWidthFactors[index];
            controlRightWidths[index] = trench.RightWidthFactors[index];
            controlDepths[index] = trench.DepthFactors[index];
        }
        if (appendEndpoint)
        {
            controlCenters[^1] = endpointLocal;
            controlLeftWidths[^1] = stableCount > 0
                ? trench.LeftWidthFactors[^1]
                : 0.84f;
            controlRightWidths[^1] = stableCount > 0
                ? trench.RightWidthFactors[^1]
                : 0.84f;
            controlDepths[^1] = stableCount > 0
                ? trench.DepthFactors[^1]
                : 0.78f;
        }

        int sampleCapacity =
            (controlPointCount - 1) * GroundTrenchCurveSubdivisions + 1;
        List<Vector3> centers = new(sampleCapacity);
        List<float> leftWidthFactors = new(sampleCapacity);
        List<float> rightWidthFactors = new(sampleCapacity);
        List<float> depthFactors = new(sampleCapacity);
        for (int segmentIndex = 0;
             segmentIndex < controlPointCount - 1;
             segmentIndex++)
        {
            Vector3 previous = controlCenters[
                Mathf.Max(0, segmentIndex - 1)];
            Vector3 start = controlCenters[segmentIndex];
            Vector3 end = controlCenters[segmentIndex + 1];
            Vector3 next = controlCenters[
                Mathf.Min(controlPointCount - 1, segmentIndex + 2)];

            for (int subdivision = 0;
                 subdivision < GroundTrenchCurveSubdivisions;
                 subdivision++)
            {
                float t = subdivision /
                    (float)GroundTrenchCurveSubdivisions;
                Vector3 linearCenter = Vector3.Lerp(start, end, t);
                Vector3 curvedCenter = EvaluateCatmullRom(
                    previous,
                    start,
                    end,
                    next,
                    t);
                centers.Add(Vector3.Lerp(
                    linearCenter,
                    curvedCenter,
                    GroundTrenchCurveBlend));

                float profileT = Mathf.SmoothStep(0f, 1f, t);
                leftWidthFactors.Add(Mathf.Lerp(
                    controlLeftWidths[segmentIndex],
                    controlLeftWidths[segmentIndex + 1],
                    profileT));
                rightWidthFactors.Add(Mathf.Lerp(
                    controlRightWidths[segmentIndex],
                    controlRightWidths[segmentIndex + 1],
                    profileT));
                depthFactors.Add(Mathf.Lerp(
                    controlDepths[segmentIndex],
                    controlDepths[segmentIndex + 1],
                    profileT));
            }
        }
        centers.Add(controlCenters[^1]);
        leftWidthFactors.Add(controlLeftWidths[^1]);
        rightWidthFactors.Add(controlRightWidths[^1]);
        depthFactors.Add(controlDepths[^1]);

        int pointCount = centers.Count;

        Vector3[] centerWorlds = new Vector3[pointCount];
        Vector3[] sideWorlds = new Vector3[pointCount];
        float[] leftOpeningWidths = new float[pointCount];
        float[] rightOpeningWidths = new float[pointCount];
        float[] distances = new float[pointCount];

        float travelledDistance = 0f;
        for (int pointIndex = 0; pointIndex < pointCount; pointIndex++)
        {
            if (pointIndex > 0)
            {
                travelledDistance += Vector3.Distance(
                    centers[pointIndex - 1],
                    centers[pointIndex]);
            }
            distances[pointIndex] = travelledDistance;

            Vector3 tangent;
            if (pointIndex == 0)
                tangent = centers[1] - centers[0];
            else if (pointIndex == pointCount - 1)
                tangent = centers[^1] - centers[^2];
            else
                tangent = centers[pointIndex + 1] - centers[pointIndex - 1];

            Vector3 centerProbe = trench.Root.TransformPoint(
                centers[pointIndex]);
            Vector3 centerWorld = ProjectToGroundWithNormal(
                centerProbe,
                groundLayers,
                0f,
                out Vector3 groundNormal);
            Vector3 tangentWorld = trench.Root.TransformDirection(tangent);
            tangentWorld = Vector3.ProjectOnPlane(
                tangentWorld,
                groundNormal);
            if (tangentWorld.sqrMagnitude <= 0.0001f)
            {
                tangentWorld = Vector3.ProjectOnPlane(
                    transform.forward,
                    groundNormal);
            }
            if (tangentWorld.sqrMagnitude <= 0.0001f)
                tangentWorld = Vector3.forward;
            tangentWorld.Normalize();

            Vector3 sideWorld =
                Vector3.Cross(groundNormal, tangentWorld).normalized;
            float pathT = pointIndex / (pointCount - 1f);
            float endTaper =
                Mathf.SmoothStep(
                    0f,
                    1f,
                    Mathf.InverseLerp(
                        0f,
                        trench.StartTaperFraction,
                        pathT)) *
                Mathf.SmoothStep(
                    0f,
                    1f,
                    Mathf.InverseLerp(
                        1f,
                        trench.EndTaperStart,
                        pathT));
            float widthTaper = Mathf.Lerp(0.36f, 1f, endTaper);
            float leftNoise = Mathf.Lerp(
                0.84f,
                1.18f,
                Mathf.PerlinNoise(
                    trench.Seed * 0.00017f + 1.7f,
                    distances[pointIndex] * 0.83f));
            float rightNoise = Mathf.Lerp(
                0.82f,
                1.16f,
                Mathf.PerlinNoise(
                    trench.Seed * 0.00017f + 8.3f,
                    distances[pointIndex] * 1.07f));

            centerWorlds[pointIndex] = centerWorld;
            sideWorlds[pointIndex] = sideWorld;
            leftOpeningWidths[pointIndex] =
                trench.OpeningHalfWidth *
                leftWidthFactors[pointIndex] * widthTaper * leftNoise;
            rightOpeningWidths[pointIndex] =
                trench.OpeningHalfWidth *
                rightWidthFactors[pointIndex] * widthTaper * rightNoise;
        }

        List<Vector3> surfaceVertices = new(
            pointCount * GroundTrenchSurfaceColumnCount);
        List<Vector3> surfaceNormals = new(surfaceVertices.Capacity);
        List<Vector2> surfaceUvs = new(surfaceVertices.Capacity);
        List<int> surfaceTriangles = new(
            (pointCount - 1) *
            (GroundTrenchSurfaceColumnCount - 1) * 6);
        for (int pointIndex = 0; pointIndex < pointCount; pointIndex++)
        {
            for (int column = 0;
                 column < GroundTrenchSurfaceColumnCount;
                 column++)
            {
                float columnT =
                    column / (GroundTrenchSurfaceColumnCount - 1f);
                float cross = Mathf.Lerp(-1f, 1f, columnT);
                float sideWidth = cross < 0f
                    ? leftOpeningWidths[pointIndex]
                    : rightOpeningWidths[pointIndex];
                Vector3 probe =
                    centerWorlds[pointIndex] +
                    sideWorlds[pointIndex] *
                    (Mathf.Abs(cross) * sideWidth * Mathf.Sign(cross));
                Vector3 worldPosition = ProjectToGroundWithNormal(
                    probe,
                    groundLayers,
                    groundOffset + 0.003f,
                    out Vector3 normal);
                surfaceVertices.Add(
                    trench.Root.InverseTransformPoint(worldPosition));
                surfaceNormals.Add(
                    trench.Root.InverseTransformDirection(normal).normalized);
                surfaceUvs.Add(new Vector2(
                    columnT,
                    distances[pointIndex]));
            }
        }
        AddGroundTrenchGridTriangles(
            surfaceTriangles,
            pointCount,
            GroundTrenchSurfaceColumnCount);

        List<Vector3> interiorVertices = new(
            pointCount * GroundTrenchInteriorColumnCount);
        List<Vector3> interiorNormals = new(interiorVertices.Capacity);
        List<Vector2> interiorUvs = new(interiorVertices.Capacity);
        List<Vector2> interiorFlowUvs = new(interiorVertices.Capacity);
        List<Color> interiorColors = new(interiorVertices.Capacity);
        List<int> interiorTriangles = new(
            (pointCount - 1) *
            (GroundTrenchInteriorColumnCount - 1) * 6);

        for (int pointIndex = 0; pointIndex < pointCount; pointIndex++)
        {
            float rowDepth = GroundTrenchMaximumDepth *
                depthFactors[pointIndex];
            float leftCornerRadius = Mathf.Min(
                GroundTrenchCornerRadius,
                rowDepth * 0.45f,
                leftOpeningWidths[pointIndex] * 0.45f);
            float rightCornerRadius = Mathf.Min(
                GroundTrenchCornerRadius,
                rowDepth * 0.45f,
                rightOpeningWidths[pointIndex] * 0.45f);
            float leftWallLength = rowDepth - leftCornerRadius;
            float leftArcLength = leftCornerRadius * Mathf.PI * 0.5f;
            float floorLength = Mathf.Max(
                0.001f,
                leftOpeningWidths[pointIndex] +
                rightOpeningWidths[pointIndex] -
                leftCornerRadius -
                rightCornerRadius);
            float rightArcLength = rightCornerRadius * Mathf.PI * 0.5f;
            float rightWallLength = rowDepth - rightCornerRadius;
            float profileLength =
                leftWallLength +
                leftArcLength +
                floorLength +
                rightArcLength +
                rightWallLength;

            for (int column = 0;
                 column < GroundTrenchInteriorColumnCount;
                 column++)
            {
                float columnT =
                    column / (GroundTrenchInteriorColumnCount - 1f);
                float lateralOffset;
                float vertexDepth;
                float lateralNormalSign;
                float lateralNormalWeight;
                float upNormalWeight;
                float profileDistance;

                int rightArcStart = GroundTrenchCornerSegmentCount + 2;
                if (column == 0)
                {
                    lateralOffset = -leftOpeningWidths[pointIndex];
                    vertexDepth = 0f;
                    lateralNormalSign = 1f;
                    lateralNormalWeight = 1f;
                    upNormalWeight = 0f;
                    profileDistance = 0f;
                }
                else if (column <= GroundTrenchCornerSegmentCount + 1)
                {
                    float arcProgress =
                        (column - 1f) / GroundTrenchCornerSegmentCount;
                    float angle = arcProgress * Mathf.PI * 0.5f;
                    lateralOffset =
                        -leftOpeningWidths[pointIndex] +
                        leftCornerRadius * (1f - Mathf.Cos(angle));
                    vertexDepth =
                        rowDepth - leftCornerRadius +
                        leftCornerRadius * Mathf.Sin(angle);
                    lateralNormalSign = 1f;
                    lateralNormalWeight = Mathf.Cos(angle);
                    upNormalWeight = Mathf.Sin(angle);
                    profileDistance =
                        leftWallLength +
                        leftArcLength * arcProgress;
                }
                else if (column < GroundTrenchInteriorColumnCount - 1)
                {
                    float arcProgress = 1f -
                        (column - rightArcStart) /
                        (float)GroundTrenchCornerSegmentCount;
                    float angle = arcProgress * Mathf.PI * 0.5f;
                    lateralOffset =
                        rightOpeningWidths[pointIndex] -
                        rightCornerRadius * (1f - Mathf.Cos(angle));
                    vertexDepth =
                        rowDepth - rightCornerRadius +
                        rightCornerRadius * Mathf.Sin(angle);
                    lateralNormalSign = -1f;
                    lateralNormalWeight = Mathf.Cos(angle);
                    upNormalWeight = Mathf.Sin(angle);
                    profileDistance =
                        leftWallLength +
                        leftArcLength +
                        floorLength +
                        rightArcLength * (1f - arcProgress);
                }
                else
                {
                    lateralOffset = rightOpeningWidths[pointIndex];
                    vertexDepth = 0f;
                    lateralNormalSign = -1f;
                    lateralNormalWeight = 1f;
                    upNormalWeight = 0f;
                    profileDistance = profileLength;
                }

                float depthProfile = vertexDepth / rowDepth;
                Vector3 probe =
                    centerWorlds[pointIndex] +
                    sideWorlds[pointIndex] * lateralOffset;
                Vector3 surfacePosition = ProjectToGroundWithNormal(
                    probe,
                    groundLayers,
                    -0.003f,
                    out Vector3 surfaceNormal);
                Vector3 worldPosition =
                    surfacePosition -
                    surfaceNormal * vertexDepth;
                interiorVertices.Add(
                    trench.Root.InverseTransformPoint(worldPosition));
                Vector3 worldNormal =
                    sideWorlds[pointIndex] *
                        (lateralNormalSign * lateralNormalWeight) +
                    surfaceNormal * upNormalWeight;
                interiorNormals.Add(
                    trench.Root.InverseTransformDirection(
                        worldNormal).normalized);
                interiorUvs.Add(new Vector2(
                    distances[pointIndex] *
                        GroundTrenchTextureLengthTilesPerMeter +
                        trench.TextureOffset.x,
                    profileDistance *
                        GroundTrenchTextureProfileTilesPerMeter +
                        trench.TextureOffset.y));
                interiorFlowUvs.Add(new Vector2(
                    distances[pointIndex],
                    columnT));
                interiorColors.Add(new Color(
                    Mathf.Clamp01(depthProfile),
                    0f,
                    0f,
                    1f));
            }
        }
        AddGroundTrenchGridTriangles(
            interiorTriangles,
            pointCount,
            GroundTrenchInteriorColumnCount);
        AddGroundTrenchEndCap(
            interiorTriangles,
            0,
            GroundTrenchInteriorColumnCount,
            false);
        AddGroundTrenchEndCap(
            interiorTriangles,
            pointCount - 1,
            GroundTrenchInteriorColumnCount,
            true);

        trench.SurfaceMesh.Clear(false);
        trench.SurfaceMesh.SetVertices(surfaceVertices);
        trench.SurfaceMesh.SetNormals(surfaceNormals);
        trench.SurfaceMesh.SetUVs(0, surfaceUvs);
        trench.SurfaceMesh.SetTriangles(surfaceTriangles, 0, true);
        trench.SurfaceMesh.RecalculateBounds();

        trench.InteriorMesh.Clear(false);
        trench.InteriorMesh.SetVertices(interiorVertices);
        trench.InteriorMesh.SetNormals(interiorNormals);
        trench.InteriorMesh.SetUVs(0, interiorUvs);
        trench.InteriorMesh.SetUVs(1, interiorFlowUvs);
        trench.InteriorMesh.SetColors(interiorColors);
        trench.InteriorMesh.SetTriangles(interiorTriangles, 0, true);
        trench.InteriorMesh.RecalculateBounds();
    }

    static void AddGroundTrenchGridTriangles(
        List<int> triangles,
        int rowCount,
        int columnCount)
    {
        for (int row = 0; row < rowCount - 1; row++)
        {
            for (int column = 0; column < columnCount - 1; column++)
            {
                int nearLeft = row * columnCount + column;
                int nearRight = nearLeft + 1;
                int farLeft = nearLeft + columnCount;
                int farRight = farLeft + 1;
                triangles.Add(nearLeft);
                triangles.Add(farLeft);
                triangles.Add(nearRight);
                triangles.Add(nearRight);
                triangles.Add(farLeft);
                triangles.Add(farRight);
            }
        }
    }

    static void AddGroundTrenchEndCap(
        List<int> triangles,
        int row,
        int columnCount,
        bool reverse)
    {
        int rowStart = row * columnCount;
        for (int column = 1; column < columnCount - 1; column++)
        {
            if (reverse)
            {
                triangles.Add(rowStart);
                triangles.Add(rowStart + column);
                triangles.Add(rowStart + column + 1);
            }
            else
            {
                triangles.Add(rowStart);
                triangles.Add(rowStart + column + 1);
                triangles.Add(rowStart + column);
            }
        }
    }
    void UpdateArcRangesFromCurvature(BeamLane lane, int seed)
    {
        System.Random random = new(seed);
        int boundaryCount = Mathf.Max(0, lane.MainArcs.Count - 1);
        List<CurvaturePoint> candidates = new();
        for (int index = 2; index < lane.Path.Length - 2; index++)
        {
            Vector3 incoming = lane.Path[index] - lane.Path[index - 1];
            Vector3 outgoing = lane.Path[index + 1] - lane.Path[index];
            if (incoming.sqrMagnitude <= 0.0001f ||
                outgoing.sqrMagnitude <= 0.0001f)
            {
                continue;
            }

            float angle = Vector3.Angle(incoming, outgoing);
            if (angle < lane.CurvatureBreakAngle)
                continue;
            candidates.Add(new CurvaturePoint
            {
                Progress = index / (lane.Path.Length - 1f),
                Angle = angle,
            });
        }
        candidates.Sort((left, right) =>
            right.Angle.CompareTo(left.Angle));

        List<float> boundaries = new(boundaryCount);
        foreach (CurvaturePoint candidate in candidates)
        {
            bool tooClose = false;
            foreach (float boundary in boundaries)
            {
                if (Mathf.Abs(boundary - candidate.Progress) < 0.11f)
                {
                    tooClose = true;
                    break;
                }
            }
            if (tooClose)
                continue;
            boundaries.Add(candidate.Progress);
            if (boundaries.Count >= boundaryCount)
                break;
        }

        while (boundaries.Count < boundaryCount)
        {
            int missingIndex = boundaries.Count + 1;
            float fallback =
                missingIndex / (float)(boundaryCount + 1) +
                RandomRange(random, -0.065f, 0.065f);
            boundaries.Add(Mathf.Clamp(fallback, 0.13f, 0.87f));
        }
        boundaries.Sort();
        for (int index = 0; index < boundaries.Count; index++)
        {
            float minimum = index == 0
                ? 0.12f
                : boundaries[index - 1] + 0.1f;
            float maximum =
                0.88f - (boundaries.Count - 1 - index) * 0.1f;
            boundaries[index] = Mathf.Clamp(
                boundaries[index],
                minimum,
                maximum);
        }

        for (int index = 0; index < lane.MainArcs.Count; index++)
        {
            float leftBoundary = index == 0 ? 0f : boundaries[index - 1];
            float rightBoundary = index == lane.MainArcs.Count - 1
                ? 1f
                : boundaries[index];
            float leftGap = index == 0
                ? 0f
                : RandomRange(random, 0.012f, 0.04f);
            float rightGap = index == lane.MainArcs.Count - 1
                ? 0f
                : RandomRange(random, 0.012f, 0.04f);
            IndependentArc arc = lane.MainArcs[index];
            arc.RouteStart = Mathf.Clamp01(leftBoundary + leftGap);
            arc.RouteEnd = Mathf.Clamp(
                rightBoundary - rightGap,
                arc.RouteStart + 0.055f,
                1f);
        }
    }

    void UpdateIndependentBeams(float age, bool forceNoise)
    {
        foreach (BeamLane lane in lanes)
        {
            foreach (IndependentArc arc in lane.MainArcs)
                UpdateIndependentArc(lane, arc, age, forceNoise);

            for (int branchIndex = 0;
                 branchIndex < lane.Branches.Count;
                 branchIndex++)
            {
                UpdateIndependentBranch(
                    lane,
                    lane.Branches[branchIndex],
                    branchIndex,
                    age,
                    forceNoise);
            }
        }
    }

    void UpdateIndependentArc(
        BeamLane lane,
        IndependentArc arc,
        float age,
        bool forceNoise)
    {
        float opacity = EvaluateArcLife(
            age,
            arc.SpawnTime,
            arc.GrowDuration,
            arc.HoldDuration,
            arc.FadeDuration,
            out float growth);
        if (opacity <= 0f)
        {
            SetLayersVisible(arc.Layers, false);
            return;
        }

        SetLayersVisible(arc.Layers, true);
        if (forceNoise || arc.NextNoiseTime <= 0f)
            arc.NextNoiseTime = arc.SpawnTime;
        while (age + 0.0001f >= arc.NextNoiseTime)
        {
            arc.NoiseGeneration++;
            arc.NextNoiseTime += arc.NoiseInterval;
        }
        GenerateIndependentArcPath(
            lane,
            arc,
            arc.BaseSeed + arc.NoiseGeneration * 65537);
        BuildVisiblePath(arc.FullPath, arc.VisiblePath, growth);

        float flicker = Mathf.Lerp(
            0.48f,
            1f,
            Mathf.Abs(Mathf.Sin(
                age * arc.FlickerSpeed + arc.FlickerPhase)));
        float routeCenter = (arc.RouteStart + arc.RouteEnd) * 0.5f;
        float distanceWidth = Mathf.Lerp(
            2f,
            0.58f,
            Mathf.SmoothStep(0f, 1f, routeCenter));
        float ageWidth = Mathf.Lerp(1.28f, 0.8f, growth);
        float widthScale = distanceWidth * ageWidth;
        foreach (TexturedBeamLayer layer in arc.Layers)
        {
            RebuildMainBeamLayer(
                layer,
                arc.VisiblePath,
                arc.WidthFactors,
                arc.NoiseGeneration + arc.Index * 5,
                widthScale);
            UpdateMainBeamLayer(layer, opacity * flicker);
        }
    }

    void UpdateIndependentBranch(
        BeamLane lane,
        BranchBeam branch,
        int branchIndex,
        float age,
        bool forceNoise)
    {
        float opacity = EvaluateArcLife(
            age,
            branch.SpawnTime,
            branch.GrowDuration,
            branch.HoldDuration,
            branch.FadeDuration,
            out float growth);
        if (opacity <= 0f)
        {
            SetLayersVisible(branch.Layers, false);
            return;
        }

        SetLayersVisible(branch.Layers, true);
        if (forceNoise || branch.NextNoiseTime <= 0f)
            branch.NextNoiseTime = branch.SpawnTime;
        while (age + 0.0001f >= branch.NextNoiseTime)
        {
            branch.NoiseGeneration++;
            branch.NextNoiseTime += branch.NoiseInterval;
        }
        GenerateBranchPath(
            lane,
            branch,
            branchIndex,
            branch.BaseSeed + branch.NoiseGeneration * 104729);
        BuildVisiblePath(branch.Path, branch.VisiblePath, growth);

        float flicker = Mathf.Lerp(
            0.28f,
            1f,
            Mathf.Abs(Mathf.Sin(
                age * branch.FlickerSpeed + branch.FlickerPhase)));
        float distanceWidth = Mathf.Lerp(
            1.16f,
            0.54f,
            Mathf.SmoothStep(
                0f,
                1f,
                branch.AnchorNormalized));
        float ageWidth = Mathf.Lerp(1.2f, 0.72f, growth);
        float widthScale = distanceWidth * ageWidth;
        foreach (TexturedBeamLayer layer in branch.Layers)
        {
            RebuildMainBeamLayer(
                layer,
                branch.VisiblePath,
                branch.WidthFactors,
                branch.NoiseGeneration + branchIndex * 7,
                widthScale);
            UpdateMainBeamLayer(layer, opacity * flicker);
        }
    }

    void GenerateIndependentArcPath(
        BeamLane lane,
        IndependentArc arc,
        int seed)
    {
        System.Random random = new(seed);
        Vector3 start = SamplePath(lane.Path, arc.RouteStart);
        Vector3 end = SamplePath(lane.Path, arc.RouteEnd);
        float startFreedom = arc.RouteStart <= 0.001f ? 0f : 1f;
        float endFreedom = arc.RouteEnd >= 0.999f ? 0.16f : 1f;
        start += new Vector3(
            RandomRange(random, -0.11f, 0.11f) *
                arc.SpatialFreedom * startFreedom,
            RandomRange(random, -0.075f, 0.13f) *
                arc.SpatialFreedom * startFreedom,
            RandomRange(random, -0.055f, 0.055f) * startFreedom);
        end += new Vector3(
            RandomRange(random, -0.18f, 0.18f) *
                arc.SpatialFreedom * endFreedom,
            RandomRange(random, -0.11f, 0.2f) *
                arc.SpatialFreedom * endFreedom,
            RandomRange(random, -0.1f, 0.1f) * endFreedom);

        int count = arc.FullPath.Length;
        float[] lateralNoise = new float[count];
        float[] verticalNoise = new float[count];
        float[] forwardNoise = new float[count];
        BuildMidpointNoise(
            lateralNoise,
            random,
            0.18f * arc.SpatialFreedom);
        BuildMidpointNoise(
            verticalNoise,
            random,
            0.14f * arc.SpatialFreedom);
        BuildMidpointNoise(
            forwardNoise,
            random,
            0.085f * arc.SpatialFreedom);

        for (int index = 0; index < count; index++)
        {
            float t = index / (count - 1f);
            float envelope = Mathf.Sin(t * Mathf.PI);
            Vector3 point = Vector3.Lerp(start, end, t) +
                Vector3.right * lateralNoise[index] +
                Vector3.up *
                    (verticalNoise[index] +
                     arc.ArchAmplitude * envelope) +
                Vector3.forward * forwardNoise[index];
            arc.FullPath[index] = index == 0
                ? start
                : index == count - 1
                    ? end
                    : point;
            float taper = Mathf.SmoothStep(
                0.22f,
                1f,
                Mathf.Sin(t * Mathf.PI));
            float longitudinalTaper = Mathf.Lerp(1.18f, 0.58f, t);
            arc.WidthFactors[index] = longitudinalTaper * Mathf.Lerp(
                0.46f,
                RandomRange(random, 0.62f, 1.24f),
                taper);
        }
    }

    static void BuildVisiblePath(
        Vector3[] fullPath,
        Vector3[] visiblePath,
        float growth)
    {
        float scaledHead =
            Mathf.Clamp01(growth) * (fullPath.Length - 1);
        int lower = Mathf.FloorToInt(scaledHead);
        int upper = Mathf.Min(fullPath.Length - 1, lower + 1);
        Vector3 head = Vector3.Lerp(
            fullPath[lower],
            fullPath[upper],
            scaledHead - lower);
        for (int index = 0; index < visiblePath.Length; index++)
            visiblePath[index] = index <= lower ? fullPath[index] : head;
    }

    static Vector3 SamplePath(Vector3[] path, float normalized)
    {
        float scaled = Mathf.Clamp01(normalized) * (path.Length - 1);
        int lower = Mathf.FloorToInt(scaled);
        int upper = Mathf.Min(path.Length - 1, lower + 1);
        return Vector3.Lerp(path[lower], path[upper], scaled - lower);
    }

    static float EvaluateArcLife(
        float age,
        float spawnTime,
        float growDuration,
        float holdDuration,
        float fadeDuration,
        out float growth)
    {
        float localAge = age - spawnTime;
        if (localAge < 0f)
        {
            growth = 0f;
            return 0f;
        }

        growth = Mathf.SmoothStep(
            0f,
            1f,
            Mathf.Clamp01(localAge / Mathf.Max(0.001f, growDuration)));
        float fadeAge = localAge - growDuration - holdDuration;
        if (fadeAge <= 0f)
            return 1f;
        return 1f - Mathf.SmoothStep(
            0f,
            1f,
            Mathf.Clamp01(fadeAge / Mathf.Max(0.001f, fadeDuration)));
    }

    static void SetLayersVisible(
        List<TexturedBeamLayer> layers,
        bool visible)
    {
        foreach (TexturedBeamLayer layer in layers)
            layer.Renderer.enabled = visible;
    }

    static void RebuildMainBeamLayer(
        TexturedBeamLayer layer,
        Vector3[] path,
        float[] widthFactors,
        int frameSeed,
        float widthScale = 1f)
    {
        layer.Renderer.positionCount = path.Length;
        layer.Renderer.SetPositions(path);
        layer.Renderer.widthMultiplier =
            layer.BaseWidth * Mathf.Max(0.01f, widthScale);

        AnimationCurve widthCurve = new();
        for (int index = 0; index < widthFactors.Length; index++)
        {
            float t = index / (widthFactors.Length - 1f);
            widthCurve.AddKey(new Keyframe(t, widthFactors[index]));
        }
        layer.Renderer.widthCurve = widthCurve;
        ConfigureMainBeamAtlasRow(
            layer.Renderer,
            layer.Properties,
            frameSeed + layer.AtlasRowOffset);
    }

    static void ConfigureMainBeamAtlasRow(
        LineRenderer renderer,
        MaterialPropertyBlock properties,
        int rowSeed)
    {
        int row = PositiveModulo(rowSeed, MainBeamAtlasRows);
        float tileHeight = 1f / MainBeamAtlasRows;
        properties.SetVector(
            AtlasStId,
            new Vector4(
                1f,
                tileHeight,
                0f,
                (MainBeamAtlasRows - 1 - row) * tileHeight));
        renderer.SetPropertyBlock(properties);
    }

    void GenerateMainPath(BeamLane lane, int seed)
    {
        System.Random random = new(seed);
        int count = lane.Path.Length;
        float laneReach = lane.CurrentReach;
        float reachedDistance = Mathf.Min(
            castDistance,
            castDistance * lane.DistanceScale) * laneReach;
        float reachedLaneWidth =
            MaximumLaneHalfWidth * lane.SpreadScale * laneReach;
        float reachedEndpointJitter =
            lane.EndpointLateralJitter * laneReach;
        float archHeight = Mathf.Lerp(
            0.06f,
            0.86f * lane.ArchHeightScale,
            Mathf.SmoothStep(0f, 1f, laneReach));
        float noiseScale =
            Mathf.Lerp(0.16f, 1f, laneReach) * lane.NoiseScale;
        float[] lateralNoise = new float[count];
        float[] verticalNoise = new float[count];
        float[] forwardNoise = new float[count];
        BuildMidpointNoise(
            lateralNoise,
            random,
            0.34f * noiseScale);
        BuildMidpointNoise(
            verticalNoise,
            random,
            0.21f * noiseScale);
        BuildMidpointNoise(
            forwardNoise,
            random,
            0.085f * noiseScale);
        for (int index = 0; index < count; index++)
        {
            float t = index / (count - 1f);
            float archTime = t <= lane.ArchApex
                ? 0.5f * t / Mathf.Max(0.01f, lane.ArchApex)
                : 0.5f +
                  0.5f * (t - lane.ArchApex) /
                  Mathf.Max(0.01f, 1f - lane.ArchApex);
            float archEnvelope = Mathf.Sin(archTime * Mathf.PI);
            float secondaryCurve =
                lane.ArchSecondaryAmplitude *
                Mathf.Sin(t * Mathf.PI * 2f) *
                Mathf.Sin(t * Mathf.PI);
            float separation = Mathf.SmoothStep(
                0f,
                1f,
                Mathf.InverseLerp(0.025f, 0.78f, t));
            float lateral =
                lane.LaneOffset * reachedLaneWidth *
                Mathf.Pow(t, lane.LateralCurvePower) * separation +
                reachedEndpointJitter * t +
                lateralNoise[index];
            float forward =
                reachedDistance * Mathf.Pow(
                    t,
                    lane.ForwardCurvePower) +
                forwardNoise[index];
            float beamHeight =
                lane.EndpointHeight +
                archHeight * Mathf.Max(0f, archEnvelope + secondaryCurve) +
                verticalNoise[index];
            if (index == 0)
            {
                lateral = 0f;
                forward = 0f;
                beamHeight = lane.EndpointHeight;
            }
            else if (index == count - 1)
            {
                lateral =
                    lane.LaneOffset * reachedLaneWidth +
                    reachedEndpointJitter;
                forward = reachedDistance;
                beamHeight = lane.EndpointHeight;
            }

            Vector3 worldPoint = transform.TransformPoint(
                new Vector3(lateral, 0f, forward));
            Vector3 groundPoint = ProjectToGround(
                worldPoint,
                groundLayers,
                groundOffset);
            worldPoint = groundPoint + Vector3.up * beamHeight;
            lane.Path[index] = transform.InverseTransformPoint(worldPoint);

            float endpointTaper = Mathf.SmoothStep(
                0.28f,
                1f,
                Mathf.Sin(t * Mathf.PI));
            float irregularWidth = RandomRange(random, 0.58f, 1.22f);
            if (RandomRange(random, 0f, 1f) < 0.12f)
                irregularWidth *= RandomRange(random, 0.28f, 0.5f);
            lane.WidthFactors[index] = Mathf.Lerp(
                0.3f,
                irregularWidth,
                endpointTaper);
        }

    }

    void GenerateBranchPath(
        BeamLane lane,
        BranchBeam branch,
        int branchIndex,
        int seed)
    {
        System.Random random = new(seed);
        float anchorProgress = branch.AnchorNormalized;
        int anchorIndex = Mathf.Clamp(
            Mathf.RoundToInt(anchorProgress * (lane.Path.Length - 1)),
            2,
            lane.Path.Length - 3);
        Vector3 anchor = lane.Path[anchorIndex];
        float side = RandomRange(random, 0f, 1f) < 0.5f ? -1f : 1f;
        float branchLength = RandomRange(random, 0.38f, 1.15f);
        float forwardLength = RandomRange(random, -0.08f, 0.58f);
        float verticalLength = RandomRange(random, -0.22f, 0.16f);
        int pointCount = branch.Path.Length;
        float[] sideNoise = new float[pointCount];
        float[] forwardNoise = new float[pointCount];
        float[] verticalNoise = new float[pointCount];
        BuildMidpointNoise(sideNoise, random, 0.16f);
        BuildMidpointNoise(forwardNoise, random, 0.1f);
        BuildMidpointNoise(verticalNoise, random, 0.14f);

        for (int index = 0; index < pointCount; index++)
        {
            float t = index / (pointCount - 1f);
            float jitterEnvelope = Mathf.Sin(t * Mathf.PI);
            Vector3 localPoint =
                anchor +
                Vector3.right *
                    (side * branchLength * Mathf.Pow(t, 0.86f) +
                     sideNoise[index]) +
                Vector3.forward *
                    (forwardLength * t + forwardNoise[index]) +
                Vector3.up *
                    (verticalLength * t +
                     0.12f * jitterEnvelope +
                     verticalNoise[index]);
            branch.Path[index] = index == 0
                ? anchor
                : localPoint;
            float taper = Mathf.Pow(1f - t, 0.68f);
            branch.WidthFactors[index] = Mathf.Max(
                0.045f,
                taper * RandomRange(random, 0.62f, 1.18f));
        }
    }

    void UpdateVisuals(float age)
    {
        float fadeStart = growthEndTime + HoldDuration;
        float fade = age <= fadeStart
            ? 1f
            : 1f - Mathf.SmoothStep(
                0f,
                1f,
                Mathf.InverseLerp(
                    fadeStart,
                    fadeStart + FadeDuration,
                    age));
        float flicker = Mathf.Lerp(
            0.72f,
            1f,
            Mathf.Abs(Mathf.Sin(age * 211f)));
        float trenchAftergrowthAge = Mathf.Max(0f, age - growthEndTime);
        float trenchFormation = Mathf.SmoothStep(
            0f,
            1f,
            Mathf.Clamp01(age / 0.045f));
        float trenchFadeStart =
            GroundTrenchAfterglowDuration -
            GroundTrenchFinalFadeDuration;
        float trenchOpacity = trenchFormation *
            (1f - Mathf.SmoothStep(
                0f,
                1f,
                Mathf.InverseLerp(
                    trenchFadeStart,
                    GroundTrenchAfterglowDuration,
                    trenchAftergrowthAge)));
        float trenchEmissionStrength =
            GroundTrenchInitialEmissionStrength *
            (1f - Mathf.SmoothStep(
                0f,
                1f,
                Mathf.InverseLerp(
                    0f,
                    GroundTrenchAfterglowDuration,
                    trenchAftergrowthAge)));
        foreach (BeamLane lane in lanes)
        {
            float laneSpawnFade = Mathf.SmoothStep(
                0f,
                1f,
                Mathf.Clamp01(
                    (age - lane.ReachDelay) / 0.025f));
            float illumination = fade * laneSpawnFade * Mathf.Lerp(
                0.68f,
                1f,
                Mathf.Abs(Mathf.Sin(
                    age * 137f + lane.Index * 1.9f)));
            lane.MidpointLight.intensity = 3.4f * illumination;
            GroundTrenchVisual trench = lane.GroundTrench;
            trench.DepthMaskProperties.SetFloat(
                OpacityId,
                trenchOpacity);
            trench.DepthMaskRenderer.SetPropertyBlock(
                trench.DepthMaskProperties);

            trench.InteriorProperties.SetFloat(
                OpacityId,
                trenchOpacity);
            trench.InteriorProperties.SetFloat(
                EmissionStrengthId,
                trenchEmissionStrength);
            trench.InteriorRenderer.SetPropertyBlock(
                trench.InteriorProperties);
        }

        foreach (BeamLane lane in lanes)
        {
            float impactAge = age - lane.CompletionTime;
            if (impactAge >= 0f && !lane.Impact.SparksTriggered)
            {
                lane.Impact.SparksTriggered = true;
                EmitEndpointSparks(lane.Impact);
            }
            float impactOpacity = impactAge < 0f
                ? 0f
                : 1f - Mathf.SmoothStep(
                    0f,
                    1f,
                    Mathf.Clamp01(impactAge / ImpactLifetime));
            float impactScale = impactAge < 0f
                ? 0.62f
                : Mathf.Lerp(
                    0.62f,
                    1.18f,
                    Mathf.Clamp01(impactAge / ImpactLifetime));
            lane.Impact.Root.localScale = Vector3.one * impactScale;
            lane.Impact.Properties.SetFloat(
                OpacityId,
                impactOpacity * 1.2f);
            lane.Impact.Renderer.SetPropertyBlock(
                lane.Impact.Properties);
        }
    }

    static void UpdateMainBeamLayer(
        TexturedBeamLayer layer,
        float opacityMultiplier)
    {
        layer.Properties.SetFloat(
            OpacityId,
            layer.BaseOpacity * opacityMultiplier);
        layer.Renderer.SetPropertyBlock(layer.Properties);
    }

    static void EmitEndpointSparks(ImpactVisual impact)
    {
        System.Random random = new(impact.SparkSeed);
        for (int index = 0; index < 18; index++)
        {
            float angle = RandomRange(
                random,
                0f,
                Mathf.PI * 2f);
            float horizontalSpeed = RandomRange(random, 1.4f, 4.2f);
            Vector3 velocity = new(
                Mathf.Cos(angle) * horizontalSpeed,
                RandomRange(random, 0.45f, 2.4f),
                Mathf.Sin(angle) * horizontalSpeed);
            ParticleSystem.EmitParams emit = new()
            {
                position = impact.Root.position +
                    Vector3.up * RandomRange(random, 0f, 0.12f),
                velocity = velocity,
                startLifetime = RandomRange(random, 0.07f, 0.15f),
                startSize = RandomRange(random, 0.018f, 0.045f),
            };
            impact.Sparks.Emit(emit, 1);
        }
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
        SubdivideNoise(
            values,
            start,
            middle,
            random,
            nextAmplitude);
        SubdivideNoise(
            values,
            middle,
            end,
            random,
            nextAmplitude);
    }

    static Mesh BuildEndpointImpactMesh(float size, string meshName)
    {
        float half = Mathf.Max(0.01f, size) * 0.5f;
        const int verticalPlaneCount = 3;
        Vector3[] vertices = new Vector3[4 + verticalPlaneCount * 4];
        Vector2[] uvs = new Vector2[vertices.Length];
        int[] triangles = new int[(1 + verticalPlaneCount) * 6];

        vertices[0] = new Vector3(-half, 0f, -half);
        vertices[1] = new Vector3(half, 0f, -half);
        vertices[2] = new Vector3(half, 0f, half);
        vertices[3] = new Vector3(-half, 0f, half);
        SetQuadUvs(uvs, 0);
        SetQuadTriangles(triangles, 0, 0);

        float verticalHalfWidth = half * 0.72f;
        float bottom = -half * 0.38f;
        float top = half * 0.84f;
        for (int planeIndex = 0;
             planeIndex < verticalPlaneCount;
             planeIndex++)
        {
            float angle = Mathf.PI * planeIndex / verticalPlaneCount;
            Vector3 side = new(
                Mathf.Cos(angle),
                0f,
                Mathf.Sin(angle));
            int vertexStart = 4 + planeIndex * 4;
            vertices[vertexStart] =
                -side * verticalHalfWidth + Vector3.up * bottom;
            vertices[vertexStart + 1] =
                side * verticalHalfWidth + Vector3.up * bottom;
            vertices[vertexStart + 2] =
                side * verticalHalfWidth + Vector3.up * top;
            vertices[vertexStart + 3] =
                -side * verticalHalfWidth + Vector3.up * top;
            SetQuadUvs(uvs, vertexStart);
            SetQuadTriangles(
                triangles,
                (planeIndex + 1) * 6,
                vertexStart);
        }

        Mesh mesh = new()
        {
            name = $"{meshName}_Runtime",
            vertices = vertices,
            uv = uvs,
            triangles = triangles,
        };
        mesh.RecalculateBounds();
        return mesh;
    }

    static void SetQuadUvs(Vector2[] uvs, int vertexStart)
    {
        uvs[vertexStart] = new Vector2(0f, 0f);
        uvs[vertexStart + 1] = new Vector2(1f, 0f);
        uvs[vertexStart + 2] = new Vector2(1f, 1f);
        uvs[vertexStart + 3] = new Vector2(0f, 1f);
    }

    static void SetQuadTriangles(
        int[] triangles,
        int triangleStart,
        int vertexStart)
    {
        triangles[triangleStart] = vertexStart;
        triangles[triangleStart + 1] = vertexStart + 2;
        triangles[triangleStart + 2] = vertexStart + 1;
        triangles[triangleStart + 3] = vertexStart;
        triangles[triangleStart + 4] = vertexStart + 3;
        triangles[triangleStart + 5] = vertexStart + 2;
    }

    static void ConfigureRenderer(
        Renderer renderer,
        int sortingOrder)
    {
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
        renderer.sortingOrder = sortingOrder;
    }

    static Vector3 ProjectToGround(
        Vector3 worldPosition,
        LayerMask layers,
        float offset)
    {
        return ProjectToGroundWithNormal(
            worldPosition,
            layers,
            offset,
            out _);
    }

    static Vector3 ProjectToGroundWithNormal(
        Vector3 worldPosition,
        LayerMask layers,
        float offset,
        out Vector3 groundNormal)
    {
        Ray ray = new(worldPosition + Vector3.up * 8f, Vector3.down);
        if (Physics.Raycast(
                ray,
                out RaycastHit hit,
                16f,
                layers,
                QueryTriggerInteraction.Ignore))
        {
            groundNormal = hit.normal;
            return hit.point + hit.normal * offset;
        }
        groundNormal = Vector3.up;
        return worldPosition;
    }

    static bool EnsureAssets()
    {
        if (loadAttempted)
        {
            return
                sharedMainBeamMaterial != null &&
                sharedBeamMaterial != null &&
                sharedImpactMaterial != null &&
                sharedGroundTrenchDepthMaskMaterial != null &&
                sharedGroundTrenchInteriorMaterial != null &&
                sharedGroundTrenchSmokeMaterial != null;
        }

        loadAttempted = true;
        mainBeamShader = Resources.Load<Shader>(
            MainBeamShaderResourcePath);
        if (mainBeamShader == null)
        {
            mainBeamShader = Shader.Find(
                "NAN2026/VFX/Chain Lightning Additive");
        }
        proceduralBeamShader = Resources.Load<Shader>(
            ProceduralBeamShaderResourcePath);
        if (proceduralBeamShader == null)
        {
            proceduralBeamShader = Shader.Find(
                "NAN2026/VFX/Monk Lightning Beam Volume");
        }
        impactShader = Resources.Load<Shader>(ImpactShaderResourcePath);
        if (impactShader == null)
        {
            impactShader = Shader.Find(
                "NAN2026/VFX/Monk Lightning Ground Ribbon");
        }
        groundTrenchDepthMaskShader = Resources.Load<Shader>(
            GroundTrenchDepthMaskShaderResourcePath);
        if (groundTrenchDepthMaskShader == null)
        {
            groundTrenchDepthMaskShader = Shader.Find(
                "NAN2026/VFX/Monk Lightning Ground Trench Depth Mask");
        }
        groundTrenchInteriorShader = Resources.Load<Shader>(
            GroundTrenchInteriorShaderResourcePath);
        if (groundTrenchInteriorShader == null)
        {
            groundTrenchInteriorShader = Shader.Find(
                "NAN2026/VFX/Monk Lightning Ground Trench Interior");
        }
        groundTrenchSmokeShader = Resources.Load<Shader>(
            GroundTrenchSmokeShaderResourcePath);
        if (groundTrenchSmokeShader == null)
        {
            groundTrenchSmokeShader = Shader.Find(
                "NAN2026/VFX/SorceressMeteorRadialSmoke");
        }
        mainBeamTexture = Resources.Load<Texture2D>(
            MainBeamTextureResourcePath);
        impactTexture = Resources.Load<Texture2D>(
            ImpactTextureResourcePath);
        groundTrenchInteriorTexture = Resources.Load<Texture2D>(
            GroundTrenchInteriorTextureResourcePath);
        groundTrenchEmissionMask = Resources.Load<Texture2D>(
            GroundTrenchEmissionMaskResourcePath);
        groundTrenchSmokeTexture = Resources.Load<Texture2D>(
            GroundTrenchSmokeTextureResourcePath);
        groundTrenchSmokeNoise = Resources.Load<Texture2D>(
            GroundTrenchSmokeNoiseResourcePath);
        if (mainBeamShader == null ||
            proceduralBeamShader == null ||
            impactShader == null ||
            groundTrenchDepthMaskShader == null ||
            groundTrenchInteriorShader == null ||
            groundTrenchSmokeShader == null ||
            mainBeamTexture == null ||
            impactTexture == null ||
            groundTrenchInteriorTexture == null ||
            groundTrenchEmissionMask == null ||
            groundTrenchSmokeTexture == null ||
            groundTrenchSmokeNoise == null)
        {
            Debug.LogWarning(
                "[MonkLightningTripleSweepVfx] Atlas beam assets " +
                "could not be loaded.");
            return false;
        }

        sharedMainBeamMaterial = new Material(mainBeamShader)
        {
            name = "M_MonkLightningAtlasBeam_Runtime",
            hideFlags = HideFlags.HideAndDontSave,
            renderQueue = 3044,
        };
        sharedBeamMaterial = new Material(proceduralBeamShader)
        {
            name = "M_MonkLightningBranchBeam_Runtime",
            hideFlags = HideFlags.HideAndDontSave,
            renderQueue = 3045,
        };
        sharedImpactMaterial = new Material(impactShader)
        {
            name = "M_MonkLightningEndpointImpact_Runtime",
            hideFlags = HideFlags.HideAndDontSave,
            renderQueue = 3047,
        };
        sharedGroundTrenchInteriorMaterial = new Material(
            groundTrenchInteriorShader)
        {
            name = "M_MonkLightningTrenchInterior_Runtime",
            hideFlags = HideFlags.HideAndDontSave,
            renderQueue = 1998,
        };
        sharedGroundTrenchInteriorMaterial.SetTexture(
            "_InteriorTex",
            groundTrenchInteriorTexture);
        sharedGroundTrenchInteriorMaterial.SetTexture(
            "_EmissionMask",
            groundTrenchEmissionMask);
        sharedGroundTrenchDepthMaskMaterial = new Material(
            groundTrenchDepthMaskShader)
        {
            name = "M_MonkLightningTexturelessTrenchDepthMask_Runtime",
            hideFlags = HideFlags.HideAndDontSave,
            renderQueue = 1999,
        };
        sharedGroundTrenchSmokeMaterial = CreateGroundTrenchSmokeMaterial(
            "M_MonkLightningGroundTrenchSmoke_Wisp_SubUV_Runtime",
            groundTrenchSmokeTexture);
        return true;
    }

    static Material CreateGroundTrenchSmokeMaterial(
        string materialName,
        Texture2D smokeTexture)
    {
        Material material = new(groundTrenchSmokeShader)
        {
            name = materialName,
            hideFlags = HideFlags.HideAndDontSave,
            renderQueue = 3006,
        };
        material.SetTexture("_BaseMap", smokeTexture);
        material.SetTexture("_NoiseMap", groundTrenchSmokeNoise);
        material.SetColor("_TintColor", Color.white);
        material.SetFloat("_Opacity", 1.08f);
        material.SetFloat("_NoiseStrength", 0.38f);
        material.SetFloat("_NoiseTiling", 1.4f);
        material.SetVector(
            "_NoiseScroll",
            new Vector4(0.055f, -0.035f, 0f, 0f));
        material.SetFloat("_EdgeSoftness", 0.07f);
        material.SetFloat("_DepthFadeDistance", 0.32f);
        material.SetFloat("_SheetColumns", 8f);
        material.SetFloat("_SheetRows", 8f);
        material.SetFloat("_ZTest", (float)CompareFunction.LessEqual);
        return material;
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

    sealed class BeamLane
    {
        public int Index;
        public int LaneOffset;
        public Transform Root;
        public Vector3[] Path;
        public float[] WidthFactors;
        public float CurrentReach;
        public float ReachDelay;
        public float ReachDurationScale;
        public float CompletionTime;
        public float DistanceScale;
        public float SpreadScale;
        public float EndpointLateralJitter;
        public float ArchHeightScale;
        public float ArchApex;
        public float ArchSecondaryAmplitude;
        public float NoiseScale;
        public float ForwardCurvePower;
        public float LateralCurvePower;
        public float EndpointHeight;
        public float CurvatureBreakAngle;
        public readonly List<IndependentArc> MainArcs = new();
        public readonly List<BranchBeam> Branches = new();
        public Light MidpointLight;
        public ImpactVisual Impact;
        public GroundTrenchVisual GroundTrench;
    }

    sealed class GroundTrenchVisual
    {
        public Transform Root;
        public Mesh SurfaceMesh;
        public Mesh InteriorMesh;
        public MeshRenderer DepthMaskRenderer;
        public MaterialPropertyBlock DepthMaskProperties;
        public MeshRenderer InteriorRenderer;
        public MaterialPropertyBlock InteriorProperties;
        public float OpeningHalfWidth;
        public int Seed;
        public Vector2 TextureOffset;
        public System.Random Random;
        public ParticleSystem SmokeParticles;
        public System.Random SmokeRandom;
        public float NextPointSpacing;
        public float StartTaperFraction;
        public float EndTaperStart;
        public bool LastPointWasPinched;
        public readonly List<Vector3> StablePoints = new();
        public readonly List<float> LeftWidthFactors = new();
        public readonly List<float> RightWidthFactors = new();
        public readonly List<float> DepthFactors = new();
    }

    sealed class IndependentArc
    {
        public int Index;
        public Vector3[] FullPath;
        public Vector3[] VisiblePath;
        public float[] WidthFactors;
        public float RouteStart;
        public float RouteEnd;
        public float SpawnTime;
        public float GrowDuration;
        public float HoldDuration;
        public float FadeDuration;
        public float NoiseInterval;
        public float NextNoiseTime;
        public int NoiseGeneration;
        public int BaseSeed;
        public float ArchAmplitude;
        public float SpatialFreedom;
        public float FlickerPhase;
        public float FlickerSpeed;
        public readonly List<TexturedBeamLayer> Layers = new();
    }

    sealed class TexturedBeamLayer
    {
        public LineRenderer Renderer;
        public MaterialPropertyBlock Properties;
        public float BaseWidth;
        public float BaseOpacity;
        public int AtlasRowOffset;
    }

    sealed class BranchBeam
    {
        public Vector3[] Path;
        public Vector3[] VisiblePath;
        public float[] WidthFactors;
        public float AnchorNormalized;
        public float SpawnTime;
        public float GrowDuration;
        public float HoldDuration;
        public float FadeDuration;
        public float NoiseInterval;
        public float NextNoiseTime;
        public int NoiseGeneration;
        public int BaseSeed;
        public float FlickerPhase;
        public float FlickerSpeed;
        public readonly List<TexturedBeamLayer> Layers = new();
    }

    struct CurvaturePoint
    {
        public float Progress;
        public float Angle;
    }

    sealed class ImpactVisual
    {
        public Transform Root;
        public MeshRenderer Renderer;
        public MaterialPropertyBlock Properties;
        public ParticleSystem Sparks;
        public int SparkSeed;
        public bool SparksTriggered;
    }
}
