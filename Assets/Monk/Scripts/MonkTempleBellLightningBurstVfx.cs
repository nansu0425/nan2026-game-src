using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// A short Lightning-element bell impact. The wave front is assembled from
/// independent atlas-driven beam arcs instead of a flat authored ring card.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("")]
public sealed class MonkTempleBellLightningBurstVfx : MonoBehaviour
{
    const int PrewarmCount = 2;
    const string ArcShaderResourcePath =
        "VFX/ChainLightning/ChainLightningAdditive";
    const string ArcTextureResourcePath =
        "VFX/ChainLightning/Textures/T_ChainLightningAtlas";
    const string ShellShaderResourcePath =
        "VFX/TempleBell/Shaders/MonkBellLightningShockShell";
    const string NoiseTextureResourcePath =
        "VFX/GroundImpact/Dark/SourceAssets/Textures/" +
        "ShockwaveDistortion/T_VFX_Easy_Shockwaves_Noise_01";
    const string NormalNoiseTextureResourcePath =
        "VFX/GroundImpact/Dark/SourceAssets/Textures/" +
        "ShockwaveDistortion/T_VFX_Easy_Shockwaves_Noise_01_Normal";

    const int MinimumArcCount = 12;
    const int MaximumArcCount = 16;
    const int MinimumRadialBoltCount = 10;
    const int MaximumRadialBoltCount = 10;
    const int ArcPointCount = 9;
    const int BoltRoutePointCount = 19;
    const int BoltBranchPointCount = 7;
    const int MinimumBoltArcChunkCount = 3;
    const int MaximumBoltArcChunkCount = 5;
    const int BranchesPerRadialBolt = 3;
    const int ArcAtlasRows = 4;
    const float FlashDuration = 0.095f;
    const float ShellDuration = 0.23f;
    const float ArcRingDelay = 0.035f;
    const float MinimumArcDuration = 0.17f;
    const float MaximumArcDuration = 0.235f;
    const float TotalDuration = 0.56f;

    static readonly int MainTextureId = Shader.PropertyToID("_MainTex");
    static readonly int TintId = Shader.PropertyToID("_Tint");
    static readonly int AtlasStId = Shader.PropertyToID("_AtlasST");
    static readonly int OpacityId = Shader.PropertyToID("_Opacity");
    static readonly int ZTestId = Shader.PropertyToID("_ZTest");
    static readonly int NoiseTextureId = Shader.PropertyToID("_NoiseTex");
    static readonly int NormalNoiseTextureId =
        Shader.PropertyToID("_NormalNoiseTex");
    static readonly int RimPowerId = Shader.PropertyToID("_RimPower");
    static readonly int DistortionStrengthId =
        Shader.PropertyToID("_DistortionStrength");
    static readonly int DissolveId = Shader.PropertyToID("_Dissolve");
    static readonly int NoiseScaleId = Shader.PropertyToID("_NoiseScale");
    static readonly int NoiseOffsetId = Shader.PropertyToID("_NoiseOffset");

    static readonly Color ShellTint = new(0.12f, 1.18f, 1.85f, 1f);
    static readonly Color ArcOuterTint = new(0.08f, 0.38f, 1.55f, 1f);
    static readonly Color ArcMainTint = new(0.28f, 1.1f, 1.45f, 1f);
    static readonly Color ArcCoreTint = new(2.05f, 2.18f, 2.4f, 1f);

    static Shader arcShader;
    static Shader shellShader;
    static Texture2D arcTexture;
    static Texture2D noiseTexture;
    static Texture2D normalNoiseTexture;
    static bool resourcesLoaded;
    static Queue<MonkTempleBellLightningBurstVfx> available = new();
    static List<MonkTempleBellLightningBurstVfx> all = new();

    sealed class ArcLayer
    {
        public LineRenderer Renderer;
        public MaterialPropertyBlock Properties;
        public float WidthScale;
        public float BaseOpacity;
        public int AtlasRowOffset;
    }

    sealed class RingArc
    {
        public Transform Root;
        public readonly Vector3[] Path = new Vector3[ArcPointCount];
        public readonly float[] RadialNoise = new float[ArcPointCount];
        public readonly float[] VerticalNoise = new float[ArcPointCount];
        public readonly AnimationCurve WidthCurve = new();
        public readonly List<ArcLayer> Layers = new();
        public float StartAngle;
        public float EndAngle;
        public float BirthDelay;
        public float Duration;
        public float EndRadiusScale;
        public float BaseWidth;
        public float SpatialFreedom;
        public float NoiseInterval;
        public float NextNoiseAge;
        public float FlickerPhase;
        public float FlickerSpeed;
        public float Brightness;
        public int BaseSeed;
        public int NoiseGeneration;
    }

    sealed class BoltArcChunk
    {
        public readonly Vector3[] FullPath = new Vector3[ArcPointCount];
        public readonly Vector3[] VisiblePath = new Vector3[ArcPointCount];
        public readonly float[] NoiseU = new float[ArcPointCount];
        public readonly float[] NoiseV = new float[ArcPointCount];
        public readonly float[] NoiseForward = new float[ArcPointCount];
        public readonly AnimationCurve WidthCurve = new();
        public readonly List<ArcLayer> Layers = new();
        public float RouteStart;
        public float RouteEnd;
        public float SpawnTime;
        public float GrowDuration;
        public float HoldDuration;
        public float FadeDuration;
        public float BaseWidth;
        public float SpatialFreedom;
        public float NoiseInterval;
        public float NextNoiseAge;
        public float FlickerPhase;
        public float FlickerSpeed;
        public float Brightness;
        public int BaseSeed;
        public int NoiseGeneration;
    }

    sealed class BoltBranch
    {
        public readonly Vector3[] FullPath =
            new Vector3[BoltBranchPointCount];
        public readonly Vector3[] VisiblePath =
            new Vector3[BoltBranchPointCount];
        public readonly float[] NoiseU = new float[BoltBranchPointCount];
        public readonly float[] NoiseV = new float[BoltBranchPointCount];
        public readonly AnimationCurve WidthCurve = new();
        public readonly List<ArcLayer> Layers = new();
        public float AnchorNormalized;
        public float SpawnTime;
        public float GrowDuration;
        public float HoldDuration;
        public float FadeDuration;
        public float BaseWidth;
        public float LengthScale;
        public float NoiseInterval;
        public float NextNoiseAge;
        public float FlickerPhase;
        public float FlickerSpeed;
        public int BaseSeed;
        public int NoiseGeneration;
    }

    sealed class RadialBolt
    {
        public Transform Root;
        public readonly Vector3[] RoutePath =
            new Vector3[BoltRoutePointCount];
        public readonly float[] RouteNoiseU =
            new float[BoltRoutePointCount];
        public readonly float[] RouteNoiseV =
            new float[BoltRoutePointCount];
        public readonly float[] RouteNoiseForward =
            new float[BoltRoutePointCount];
        public readonly List<BoltArcChunk> MainArcs = new();
        public readonly List<BoltBranch> Branches = new();
        public Vector3 Direction;
        public Vector3 BasisU;
        public Vector3 BasisV;
        public float Length;
        public float BirthDelay;
        public float CurveU;
        public float CurveV;
        public float SpatialFreedom;
        public float RouteNoiseInterval;
        public float NextRouteNoiseAge;
        public int BaseSeed;
        public int RouteNoiseGeneration;
    }

    readonly List<RingArc> ringArcs = new();
    readonly List<RadialBolt> radialBolts = new();
    Material arcMaterial;
    Material shockShellMaterial;
    Transform shockShell;
    Renderer shockShellRenderer;
    Light flashLight;
    float maximumRadius;
    float elapsed;
    bool initialized;

    public float MaximumRadius => maximumRadius;
    public int ArcSegmentCount => ringArcs.Count;
    public int RadialBoltCount => radialBolts.Count;
    public bool UsesBrokenRingTexture => false;
    public static int PoolSize => all.Count;

    public static void PreloadAssets()
    {
        EnsureResources();
    }

    public static void Prewarm(float radius)
    {
        if (!EnsureResources())
            return;
        while (all.Count < PrewarmCount)
        {
            MonkTempleBellLightningBurstVfx effect = CreatePooledEffect();
            if (effect == null)
                break;
            effect.Initialize(radius);
            ReturnToPool(effect);
        }
    }

    public static MonkTempleBellLightningBurstVfx Play(
        Vector3 worldOrigin,
        Quaternion planeRotation,
        float radius)
    {
        if (!EnsureResources())
        {
            Debug.LogWarning(
                "[MonkTempleBellLightningBurstVfx] One or more Temple Bell " +
                "lightning VFX resources could not be loaded.");
            return null;
        }

        MonkTempleBellLightningBurstVfx effect = Acquire();
        if (effect == null)
            return null;
        effect.transform.SetPositionAndRotation(worldOrigin, planeRotation);
        if (effect.initialized)
            effect.Restart(radius);
        else
            effect.Initialize(radius);
        return effect;
    }

    static bool EnsureResources()
    {
        if (resourcesLoaded)
        {
            return arcShader != null &&
                shellShader != null &&
                arcTexture != null &&
                noiseTexture != null &&
                normalNoiseTexture != null;
        }

        resourcesLoaded = true;
        arcShader = Resources.Load<Shader>(ArcShaderResourcePath);
        if (arcShader == null)
        {
            arcShader = Shader.Find(
                "NAN2026/VFX/Chain Lightning Additive");
        }
        shellShader = Resources.Load<Shader>(ShellShaderResourcePath);
        arcTexture = Resources.Load<Texture2D>(ArcTextureResourcePath);
        noiseTexture = Resources.Load<Texture2D>(NoiseTextureResourcePath);
        normalNoiseTexture = Resources.Load<Texture2D>(
            NormalNoiseTextureResourcePath);
        return arcShader != null &&
            shellShader != null &&
            arcTexture != null &&
            noiseTexture != null &&
            normalNoiseTexture != null;
    }

    void Initialize(float radius)
    {
        maximumRadius = Mathf.Max(0.8f, radius);
        arcMaterial = new Material(arcShader)
        {
            name = "M_MonkBellLightningArcRing_Runtime",
            hideFlags = HideFlags.DontSave,
            renderQueue = 3044,
        };
        arcMaterial.SetFloat(ZTestId, (float)CompareFunction.LessEqual);

        CreateArcRing();
        CreateRadialBolts();
        CreateShockShell();
        CreateFlashLight();

        initialized = true;
        UpdateVisuals();
    }

    void Restart(float radius)
    {
        float safeRadius = Mathf.Max(0.8f, radius);
        if (maximumRadius > 0.0001f &&
            !Mathf.Approximately(safeRadius, maximumRadius))
        {
            float scale = safeRadius / maximumRadius;
            for (int arcIndex = 0; arcIndex < ringArcs.Count; arcIndex++)
                ringArcs[arcIndex].BaseWidth *= scale;
            for (int boltIndex = 0; boltIndex < radialBolts.Count; boltIndex++)
            {
                RadialBolt bolt = radialBolts[boltIndex];
                bolt.Length *= scale;
                for (int chunkIndex = 0;
                    chunkIndex < bolt.MainArcs.Count;
                    chunkIndex++)
                {
                    bolt.MainArcs[chunkIndex].BaseWidth *= scale;
                }
                for (int branchIndex = 0;
                    branchIndex < bolt.Branches.Count;
                    branchIndex++)
                {
                    bolt.Branches[branchIndex].BaseWidth *= scale;
                }
            }
        }

        maximumRadius = safeRadius;
        elapsed = 0f;
        if (flashLight != null)
        {
            flashLight.range = maximumRadius * 2.6f;
            flashLight.enabled = true;
        }
        ResetReplayState();
        UpdateVisuals();
    }

    void Update()
    {
        if (!initialized)
            return;

        elapsed += Time.deltaTime;
        UpdateVisuals();
        if (elapsed >= TotalDuration)
            ReturnToPool(this);
    }

    void UpdateVisuals()
    {
        float flashProgress = Mathf.Clamp01(elapsed / FlashDuration);
        float flashOpacity = 1f - SmoothRange(0.08f, 1f, flashProgress);

        float shellProgress = Mathf.Clamp01(elapsed / ShellDuration);
        float shellEase = EaseOut(shellProgress, 3.2f);
        float shellAttack = SmoothRange(0f, 0.1f, shellProgress);
        float shellFade = 1f - SmoothRange(0.4f, 1f, shellProgress);
        float shellOpacity = shellAttack * shellFade;
        float shellDiameter = Mathf.Lerp(
            maximumRadius * 0.42f,
            maximumRadius * 2.08f,
            shellEase);
        if (shockShell != null)
        {
            shockShell.localScale = Vector3.one * shellDiameter;
            shockShellRenderer.enabled = shellOpacity > 0.002f;
            shockShellMaterial.SetFloat(OpacityId, shellOpacity * 0.92f);
            shockShellMaterial.SetFloat(
                DissolveId,
                Mathf.Lerp(
                    0.16f,
                    0.79f,
                    SmoothRange(0.34f, 1f, shellProgress)));
            shockShellMaterial.SetVector(
                NoiseOffsetId,
                new Vector4(
                    elapsed * 0.38f,
                    -elapsed * 0.27f,
                    0f,
                    0f));
        }

        UpdateArcRing();
        UpdateRadialBolts();

        if (flashLight != null)
        {
            flashLight.intensity =
                flashOpacity * 5.2f + shellOpacity * 1.35f;
            flashLight.enabled = flashLight.intensity > 0.01f;
        }
    }

    void CreateArcRing()
    {
        int arcCount = Random.Range(MinimumArcCount, MaximumArcCount + 1);
        float cellAngle = Mathf.PI * 2f / arcCount;
        int baseSeed = unchecked(
            GetInstanceID() * 48611 ^
            Mathf.RoundToInt(transform.position.sqrMagnitude * 193f));
        System.Random random = new(baseSeed);

        for (int arcIndex = 0; arcIndex < arcCount; arcIndex++)
        {
            float cellStart = arcIndex * cellAngle;
            float gapStart = RandomRange(random, 0.035f, 0.15f) * cellAngle;
            float gapEnd = RandomRange(random, 0.035f, 0.17f) * cellAngle;
            RingArc arc = new()
            {
                StartAngle = cellStart + gapStart,
                EndAngle = cellStart + cellAngle - gapEnd,
                BirthDelay = ArcRingDelay + RandomRange(random, 0f, 0.024f),
                Duration = RandomRange(
                    random,
                    MinimumArcDuration,
                    MaximumArcDuration),
                EndRadiusScale = RandomRange(random, 1.08f, 1.24f),
                BaseWidth = maximumRadius * RandomRange(
                    random,
                    0.021f,
                    0.031f),
                SpatialFreedom = RandomRange(random, 0.72f, 1.48f),
                NoiseInterval = RandomRange(random, 0.028f, 0.052f),
                FlickerPhase = RandomRange(random, 0f, Mathf.PI * 2f),
                FlickerSpeed = RandomRange(random, 42f, 86f),
                Brightness = RandomRange(random, 0.88f, 1.25f),
                BaseSeed = baseSeed + arcIndex * 65537,
            };
            arc.NextNoiseAge = arc.BirthDelay;

            GameObject arcObject = new($"LightningRingArc_{arcIndex:00}")
            {
                hideFlags = HideFlags.DontSave,
            };
            arcObject.transform.SetParent(transform, false);
            arc.Root = arcObject.transform;

            for (int pointIndex = 0;
                 pointIndex < ArcPointCount;
                 pointIndex++)
            {
                arc.WidthCurve.AddKey(new Keyframe(
                    pointIndex / (ArcPointCount - 1f),
                    1f));
            }

            arc.Layers.Add(CreateArcLayer(
                arc.Root,
                "AtlasOuterGlow",
                ArcPointCount,
                2.35f,
                ArcOuterTint,
                0.32f,
                27,
                arcIndex + 1));
            arc.Layers.Add(CreateArcLayer(
                arc.Root,
                "AtlasMainCurrent",
                ArcPointCount,
                1f,
                ArcMainTint,
                1.05f,
                28,
                arcIndex));
            arc.Layers.Add(CreateArcLayer(
                arc.Root,
                "AtlasWhiteCore",
                ArcPointCount,
                0.32f,
                ArcCoreTint,
                1.2f,
                29,
                arcIndex + 2));
            SetArcVisible(arc, false);
            ringArcs.Add(arc);
        }
    }

    void CreateRadialBolts()
    {
        int boltCount = Random.Range(
            MinimumRadialBoltCount,
            MaximumRadialBoltCount + 1);
        int baseSeed = unchecked(
            GetInstanceID() * 92821 ^
            Mathf.RoundToInt(transform.position.sqrMagnitude * 389f));
        System.Random random = new(baseSeed);
        float sphereRotation = RandomRange(random, 0f, Mathf.PI * 2f);

        for (int boltIndex = 0; boltIndex < boltCount; boltIndex++)
        {
            Vector3 direction = CreateSphericalDirection(
                boltIndex,
                boltCount,
                sphereRotation,
                random);
            BuildPerpendicularBasis(
                direction,
                out Vector3 basisU,
                out Vector3 basisV);
            RadialBolt bolt = new()
            {
                Direction = direction,
                BasisU = basisU,
                BasisV = basisV,
                Length = maximumRadius * RandomRange(random, 0.82f, 1.18f),
                BirthDelay = RandomRange(random, 0.008f, 0.038f),
                CurveU = RandomRange(random, -0.18f, 0.18f),
                CurveV = RandomRange(random, -0.15f, 0.22f),
                SpatialFreedom = RandomRange(random, 0.82f, 1.5f),
                RouteNoiseInterval = RandomRange(random, 0.03f, 0.052f),
                BaseSeed = baseSeed + boltIndex * 104729,
            };
            bolt.NextRouteNoiseAge = bolt.BirthDelay;

            GameObject boltObject = new($"LightningRadialBolt_{boltIndex:00}")
            {
                hideFlags = HideFlags.DontSave,
            };
            boltObject.transform.SetParent(transform, false);
            bolt.Root = boltObject.transform;
            CreateBoltMainArcs(bolt, boltIndex, random);
            CreateBoltBranches(bolt, boltIndex, random);
            radialBolts.Add(bolt);
        }
    }

    void CreateBoltMainArcs(
        RadialBolt bolt,
        int boltIndex,
        System.Random random)
    {
        int chunkCount = random.Next(
            MinimumBoltArcChunkCount,
            MaximumBoltArcChunkCount + 1);
        for (int chunkIndex = 0;
             chunkIndex < chunkCount;
             chunkIndex++)
        {
            float nominalStart = chunkIndex / (float)chunkCount;
            float nominalEnd = (chunkIndex + 1f) / chunkCount;
            float leftGap = chunkIndex == 0
                ? 0f
                : RandomRange(random, 0.012f, 0.04f);
            float rightGap = chunkIndex == chunkCount - 1
                ? 0f
                : RandomRange(random, 0.012f, 0.04f);
            BoltArcChunk chunk = new()
            {
                RouteStart = nominalStart + leftGap,
                RouteEnd = nominalEnd - rightGap,
                SpawnTime = bolt.BirthDelay + nominalStart * 0.11f +
                    RandomRange(random, 0f, 0.024f),
                GrowDuration = RandomRange(random, 0.042f, 0.095f),
                HoldDuration = RandomRange(random, 0.04f, 0.105f),
                FadeDuration = RandomRange(random, 0.065f, 0.135f),
                BaseWidth = maximumRadius * RandomRange(
                    random,
                    0.022f,
                    0.032f),
                SpatialFreedom = RandomRange(random, 0.72f, 1.45f),
                NoiseInterval = RandomRange(random, 0.021f, 0.052f),
                FlickerPhase = RandomRange(random, 0f, Mathf.PI * 2f),
                FlickerSpeed = RandomRange(random, 83f, 157f),
                Brightness = RandomRange(random, 0.88f, 1.22f),
                BaseSeed = bolt.BaseSeed + chunkIndex * 48611,
            };
            chunk.NextNoiseAge = chunk.SpawnTime;
            InitializeWidthCurve(chunk.WidthCurve, ArcPointCount);

            chunk.Layers.Add(CreateArcLayer(
                bolt.Root,
                $"Arc{chunkIndex}_AtlasOuterGlow",
                ArcPointCount,
                2.25f,
                ArcOuterTint,
                0.24f,
                30,
                boltIndex + chunkIndex + 1));
            chunk.Layers.Add(CreateArcLayer(
                bolt.Root,
                $"Arc{chunkIndex}_AtlasMainCurrent",
                ArcPointCount,
                1.2f,
                ArcMainTint,
                0.92f,
                31,
                boltIndex + chunkIndex));
            chunk.Layers.Add(CreateArcLayer(
                bolt.Root,
                $"Arc{chunkIndex}_AtlasWhiteCore",
                ArcPointCount,
                0.4f,
                ArcCoreTint,
                1.16f,
                32,
                boltIndex + chunkIndex + 2));
            SetLayersVisible(chunk.Layers, false);
            bolt.MainArcs.Add(chunk);
        }
    }

    void CreateBoltBranches(
        RadialBolt bolt,
        int boltIndex,
        System.Random random)
    {
        for (int branchIndex = 0;
             branchIndex < BranchesPerRadialBolt;
             branchIndex++)
        {
            BoltBranch branch = new()
            {
                AnchorNormalized = Mathf.Clamp(
                    Mathf.Lerp(
                        0.18f,
                        0.88f,
                        (branchIndex + 0.5f) / BranchesPerRadialBolt) +
                    RandomRange(random, -0.08f, 0.08f),
                    0.12f,
                    0.92f),
                GrowDuration = RandomRange(random, 0.03f, 0.075f),
                HoldDuration = RandomRange(random, 0.025f, 0.082f),
                FadeDuration = RandomRange(random, 0.045f, 0.105f),
                BaseWidth = maximumRadius * RandomRange(
                    random,
                    0.009f,
                    0.015f),
                LengthScale = RandomRange(random, 0.1f, 0.22f),
                NoiseInterval = RandomRange(random, 0.018f, 0.048f),
                FlickerPhase = RandomRange(random, 0f, Mathf.PI * 2f),
                FlickerSpeed = RandomRange(random, 72f, 128f),
                BaseSeed = bolt.BaseSeed + branchIndex * 3571 + 977,
            };
            branch.SpawnTime = bolt.BirthDelay +
                branch.AnchorNormalized * 0.1f +
                RandomRange(random, 0.005f, 0.04f);
            branch.NextNoiseAge = branch.SpawnTime;
            InitializeWidthCurve(
                branch.WidthCurve,
                BoltBranchPointCount);

            branch.Layers.Add(CreateArcLayer(
                bolt.Root,
                $"Branch{branchIndex}_AtlasGlow",
                BoltBranchPointCount,
                2f,
                ArcOuterTint,
                0.2f,
                29,
                boltIndex + branchIndex + 1));
            branch.Layers.Add(CreateArcLayer(
                bolt.Root,
                $"Branch{branchIndex}_AtlasCore",
                BoltBranchPointCount,
                0.72f,
                ArcCoreTint,
                0.74f,
                33,
                boltIndex + branchIndex));
            SetLayersVisible(branch.Layers, false);
            bolt.Branches.Add(branch);
        }
    }

    ArcLayer CreateArcLayer(
        Transform parent,
        string objectName,
        int pointCount,
        float widthScale,
        Color tint,
        float opacity,
        int sortingOrder,
        int atlasRow)
    {
        GameObject layerObject = new(objectName)
        {
            hideFlags = HideFlags.DontSave,
        };
        layerObject.transform.SetParent(parent, false);
        LineRenderer renderer = layerObject.AddComponent<LineRenderer>();
        renderer.sharedMaterial = arcMaterial;
        renderer.useWorldSpace = false;
        renderer.positionCount = pointCount;
        renderer.alignment = LineAlignment.View;
        renderer.textureMode = LineTextureMode.Stretch;
        renderer.numCapVertices = 0;
        renderer.numCornerVertices = 0;
        ConfigureRenderer(renderer, sortingOrder);

        MaterialPropertyBlock properties = new();
        properties.SetTexture(MainTextureId, arcTexture);
        properties.SetColor(TintId, tint);
        properties.SetFloat(OpacityId, 0f);
        ConfigureAtlasRow(properties, atlasRow);
        renderer.SetPropertyBlock(properties);
        return new ArcLayer
        {
            Renderer = renderer,
            Properties = properties,
            WidthScale = widthScale,
            BaseOpacity = opacity,
            AtlasRowOffset = atlasRow,
        };
    }

    void UpdateArcRing()
    {
        for (int arcIndex = 0; arcIndex < ringArcs.Count; arcIndex++)
        {
            RingArc arc = ringArcs[arcIndex];
            float age = elapsed - arc.BirthDelay;
            if (age < 0f || age >= arc.Duration)
            {
                SetArcVisible(arc, false);
                continue;
            }

            SetArcVisible(arc, true);
            float progress = Mathf.Clamp01(age / arc.Duration);
            float radiusProgress = EaseOut(progress, 2.75f);
            float radius = Mathf.Lerp(
                maximumRadius * 0.035f,
                maximumRadius * arc.EndRadiusScale,
                radiusProgress);

            bool refreshNoise = false;
            while (elapsed + 0.0001f >= arc.NextNoiseAge)
            {
                arc.NoiseGeneration++;
                arc.NextNoiseAge += arc.NoiseInterval;
                refreshNoise = true;
            }
            RebuildArcPath(arc, radius, progress, refreshNoise);

            float attack = SmoothRange(0f, 0.08f, progress);
            float fade = 1f - SmoothRange(0.43f, 1f, progress);
            float flicker = Mathf.Lerp(
                0.62f,
                1f,
                Mathf.Abs(Mathf.Sin(
                    elapsed * arc.FlickerSpeed + arc.FlickerPhase)));
            float opacity = attack * fade * flicker * arc.Brightness;
            float widthFade = Mathf.Lerp(
                1.15f,
                0.34f,
                SmoothRange(0.18f, 1f, progress));

            for (int layerIndex = 0;
                 layerIndex < arc.Layers.Count;
                 layerIndex++)
            {
                ArcLayer layer = arc.Layers[layerIndex];
                layer.Renderer.widthMultiplier =
                    arc.BaseWidth * layer.WidthScale * widthFade;
                layer.Properties.SetFloat(
                    OpacityId,
                    layer.BaseOpacity * opacity);
                layer.Renderer.SetPropertyBlock(layer.Properties);
            }
        }
    }

    void UpdateRadialBolts()
    {
        for (int boltIndex = 0; boltIndex < radialBolts.Count; boltIndex++)
        {
            RadialBolt bolt = radialBolts[boltIndex];
            if (elapsed < bolt.BirthDelay)
            {
                SetBoltLayersVisible(bolt, false);
                continue;
            }

            bool refreshRoute = false;
            while (elapsed + 0.0001f >= bolt.NextRouteNoiseAge)
            {
                bolt.RouteNoiseGeneration++;
                bolt.NextRouteNoiseAge += bolt.RouteNoiseInterval;
                refreshRoute = true;
            }
            if (refreshRoute)
                GenerateRadialBoltRoute(bolt);

            for (int chunkIndex = 0;
                 chunkIndex < bolt.MainArcs.Count;
                 chunkIndex++)
            {
                UpdateBoltArcChunk(
                    bolt,
                    bolt.MainArcs[chunkIndex],
                    chunkIndex,
                    refreshRoute);
            }
            for (int branchIndex = 0;
                 branchIndex < bolt.Branches.Count;
                 branchIndex++)
            {
                UpdateBoltBranch(
                    bolt,
                    bolt.Branches[branchIndex],
                    branchIndex,
                    refreshRoute);
            }
        }
    }

    void ResetReplayState()
    {
        for (int index = 0; index < ringArcs.Count; index++)
        {
            RingArc arc = ringArcs[index];
            arc.NextNoiseAge = arc.BirthDelay;
            SetArcVisible(arc, false);
        }

        for (int boltIndex = 0;
             boltIndex < radialBolts.Count;
             boltIndex++)
        {
            RadialBolt bolt = radialBolts[boltIndex];
            bolt.NextRouteNoiseAge = bolt.BirthDelay;
            for (int chunkIndex = 0;
                 chunkIndex < bolt.MainArcs.Count;
                 chunkIndex++)
            {
                BoltArcChunk chunk = bolt.MainArcs[chunkIndex];
                chunk.NextNoiseAge = chunk.SpawnTime;
            }
            for (int branchIndex = 0;
                 branchIndex < bolt.Branches.Count;
                 branchIndex++)
            {
                BoltBranch branch = bolt.Branches[branchIndex];
                branch.NextNoiseAge = branch.SpawnTime;
            }
            SetBoltLayersVisible(bolt, false);
        }
    }

    void GenerateRadialBoltRoute(RadialBolt bolt)
    {
        System.Random random = new(
            bolt.BaseSeed + bolt.RouteNoiseGeneration * 104729);
        BuildMidpointNoise(bolt.RouteNoiseU, random, 1f);
        BuildMidpointNoise(bolt.RouteNoiseV, random, 0.82f);
        BuildMidpointNoise(bolt.RouteNoiseForward, random, 0.5f);
        float noiseAmplitude = bolt.Length * 0.085f * bolt.SpatialFreedom;
        for (int index = 0; index < BoltRoutePointCount; index++)
        {
            float t = index / (BoltRoutePointCount - 1f);
            float envelope = Mathf.Sin(t * Mathf.PI);
            float distance = bolt.Length * Mathf.Pow(t, 0.92f);
            Vector3 point = bolt.Direction *
                    (distance +
                     bolt.RouteNoiseForward[index] *
                     noiseAmplitude * 0.34f) +
                bolt.BasisU *
                    (bolt.RouteNoiseU[index] * noiseAmplitude +
                     bolt.Length * bolt.CurveU * envelope) +
                bolt.BasisV *
                    (bolt.RouteNoiseV[index] * noiseAmplitude +
                     bolt.Length * bolt.CurveV * envelope);
            bolt.RoutePath[index] = index == 0
                ? Vector3.zero
                : index == BoltRoutePointCount - 1
                    ? bolt.Direction * bolt.Length
                    : point;
        }
    }

    void UpdateBoltArcChunk(
        RadialBolt bolt,
        BoltArcChunk chunk,
        int chunkIndex,
        bool forceGeometry)
    {
        float opacity = EvaluateArcLife(
            elapsed,
            chunk.SpawnTime,
            chunk.GrowDuration,
            chunk.HoldDuration,
            chunk.FadeDuration,
            out float growth);
        if (opacity <= 0f)
        {
            SetLayersVisible(chunk.Layers, false);
            return;
        }

        SetLayersVisible(chunk.Layers, true);
        bool refreshGeometry = forceGeometry;
        while (elapsed + 0.0001f >= chunk.NextNoiseAge)
        {
            chunk.NoiseGeneration++;
            chunk.NextNoiseAge += chunk.NoiseInterval;
            refreshGeometry = true;
        }
        if (refreshGeometry)
            GenerateBoltArcChunkPath(bolt, chunk);
        BuildVisiblePath(chunk.FullPath, chunk.VisiblePath, growth);

        float flicker = Mathf.Lerp(
            0.48f,
            1f,
            Mathf.Abs(Mathf.Sin(
                elapsed * chunk.FlickerSpeed + chunk.FlickerPhase)));
        float routeCenter = (chunk.RouteStart + chunk.RouteEnd) * 0.5f;
        float distanceWidth = Mathf.Lerp(
            2f,
            0.58f,
            Mathf.SmoothStep(0f, 1f, routeCenter));
        float ageWidth = Mathf.Lerp(1.28f, 0.8f, growth);
        float widthScale = distanceWidth * ageWidth;
        for (int layerIndex = 0;
             layerIndex < chunk.Layers.Count;
             layerIndex++)
        {
            ArcLayer layer = chunk.Layers[layerIndex];
            layer.Renderer.SetPositions(chunk.VisiblePath);
            layer.Renderer.widthMultiplier =
                chunk.BaseWidth * layer.WidthScale * widthScale;
            layer.Properties.SetFloat(
                OpacityId,
                layer.BaseOpacity * opacity * flicker * chunk.Brightness);
            layer.Renderer.SetPropertyBlock(layer.Properties);
        }
    }

    void GenerateBoltArcChunkPath(
        RadialBolt bolt,
        BoltArcChunk chunk)
    {
        Vector3 start = SamplePath(bolt.RoutePath, chunk.RouteStart);
        Vector3 end = SamplePath(bolt.RoutePath, chunk.RouteEnd);
        Vector3 direction = (end - start).normalized;
        BuildPerpendicularBasis(
            direction,
            out Vector3 basisU,
            out Vector3 basisV);
        System.Random random = new(
            chunk.BaseSeed + chunk.NoiseGeneration * 65537 +
            bolt.RouteNoiseGeneration * 12289);
        BuildMidpointNoise(chunk.NoiseU, random, 1f);
        BuildMidpointNoise(chunk.NoiseV, random, 0.78f);
        BuildMidpointNoise(chunk.NoiseForward, random, 0.4f);
        float amplitude = Vector3.Distance(start, end) *
            0.18f * chunk.SpatialFreedom;

        for (int index = 0; index < ArcPointCount; index++)
        {
            float t = index / (ArcPointCount - 1f);
            float envelope = Mathf.Sin(t * Mathf.PI);
            chunk.FullPath[index] = Vector3.Lerp(start, end, t) +
                basisU * chunk.NoiseU[index] * amplitude +
                basisV * chunk.NoiseV[index] * amplitude +
                direction * chunk.NoiseForward[index] *
                    amplitude * 0.35f;
            float middleWeight = Mathf.SmoothStep(0.22f, 1f, envelope);
            float longitudinalTaper = Mathf.Lerp(1.18f, 0.58f, t);
            float width = longitudinalTaper * Mathf.Lerp(
                0.46f,
                RandomRange(random, 0.62f, 1.24f),
                middleWeight);
            chunk.WidthCurve.MoveKey(index, new Keyframe(t, width));
        }
        chunk.FullPath[0] = start;
        chunk.FullPath[ArcPointCount - 1] = end;

        for (int layerIndex = 0;
             layerIndex < chunk.Layers.Count;
             layerIndex++)
        {
            ArcLayer layer = chunk.Layers[layerIndex];
            layer.Renderer.widthCurve = chunk.WidthCurve;
            ConfigureAtlasRow(
                layer.Properties,
                chunk.BaseSeed + chunk.NoiseGeneration +
                layer.AtlasRowOffset);
        }
    }

    void UpdateBoltBranch(
        RadialBolt bolt,
        BoltBranch branch,
        int branchIndex,
        bool forceGeometry)
    {
        float opacity = EvaluateArcLife(
            elapsed,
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
        bool refreshGeometry = forceGeometry;
        while (elapsed + 0.0001f >= branch.NextNoiseAge)
        {
            branch.NoiseGeneration++;
            branch.NextNoiseAge += branch.NoiseInterval;
            refreshGeometry = true;
        }
        if (refreshGeometry)
            GenerateBoltBranchPath(bolt, branch, branchIndex);
        BuildVisiblePath(branch.FullPath, branch.VisiblePath, growth);

        float flicker = Mathf.Lerp(
            0.28f,
            1f,
            Mathf.Abs(Mathf.Sin(
                elapsed * branch.FlickerSpeed + branch.FlickerPhase)));
        float distanceWidth = Mathf.Lerp(
            1.16f,
            0.54f,
            Mathf.SmoothStep(0f, 1f, branch.AnchorNormalized));
        float widthScale = distanceWidth * Mathf.Lerp(1.2f, 0.72f, growth);
        for (int layerIndex = 0;
             layerIndex < branch.Layers.Count;
             layerIndex++)
        {
            ArcLayer layer = branch.Layers[layerIndex];
            layer.Renderer.SetPositions(branch.VisiblePath);
            layer.Renderer.widthMultiplier =
                branch.BaseWidth * layer.WidthScale * widthScale;
            layer.Properties.SetFloat(
                OpacityId,
                layer.BaseOpacity * opacity * flicker);
            layer.Renderer.SetPropertyBlock(layer.Properties);
        }
    }

    void GenerateBoltBranchPath(
        RadialBolt bolt,
        BoltBranch branch,
        int branchIndex)
    {
        Vector3 anchor = SamplePath(
            bolt.RoutePath,
            branch.AnchorNormalized);
        Vector3 routeTangent = (
            SamplePath(
                bolt.RoutePath,
                Mathf.Min(1f, branch.AnchorNormalized + 0.035f)) -
            SamplePath(
                bolt.RoutePath,
                Mathf.Max(0f, branch.AnchorNormalized - 0.035f))).normalized;
        BuildPerpendicularBasis(
            routeTangent,
            out Vector3 basisU,
            out Vector3 basisV);
        System.Random random = new(
            branch.BaseSeed + branch.NoiseGeneration * 104729 +
            bolt.RouteNoiseGeneration * 3571);
        Vector3 branchDirection = (
            basisU * RandomRange(random, -1f, 1f) +
            basisV * RandomRange(random, -1f, 1f) +
            bolt.Direction * RandomRange(random, 0.18f, 0.55f)).normalized;
        float branchLength = bolt.Length * branch.LengthScale;
        Vector3 end = anchor + branchDirection * branchLength;
        BuildMidpointNoise(branch.NoiseU, random, 1f);
        BuildMidpointNoise(branch.NoiseV, random, 0.68f);
        float amplitude = branchLength * 0.24f;

        for (int index = 0; index < BoltBranchPointCount; index++)
        {
            float t = index / (BoltBranchPointCount - 1f);
            float envelope = Mathf.Sin(t * Mathf.PI);
            branch.FullPath[index] = Vector3.Lerp(anchor, end, t) +
                basisU * branch.NoiseU[index] * amplitude +
                basisV * branch.NoiseV[index] * amplitude;
            float taper = Mathf.SmoothStep(0.12f, 1f, envelope);
            float width = Mathf.Lerp(1.1f, 0.24f, t) * Mathf.Lerp(
                0.52f,
                RandomRange(random, 0.68f, 1.14f),
                taper);
            branch.WidthCurve.MoveKey(index, new Keyframe(t, width));
        }
        branch.FullPath[0] = anchor;
        branch.FullPath[BoltBranchPointCount - 1] = end;

        for (int layerIndex = 0;
             layerIndex < branch.Layers.Count;
             layerIndex++)
        {
            ArcLayer layer = branch.Layers[layerIndex];
            layer.Renderer.widthCurve = branch.WidthCurve;
            ConfigureAtlasRow(
                layer.Properties,
                branch.BaseSeed + branch.NoiseGeneration +
                branchIndex * 7 + layer.AtlasRowOffset);
        }
    }

    static void BuildVisiblePath(
        Vector3[] fullPath,
        Vector3[] visiblePath,
        float growth)
    {
        float scaledHead = Mathf.Clamp01(growth) * (fullPath.Length - 1);
        int lower = Mathf.FloorToInt(scaledHead);
        int upper = Mathf.Min(fullPath.Length - 1, lower + 1);
        Vector3 head = Vector3.Lerp(
            fullPath[lower],
            fullPath[upper],
            scaledHead - lower);
        for (int index = 0; index < visiblePath.Length; index++)
            visiblePath[index] = index <= lower ? fullPath[index] : head;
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

    static Vector3 SamplePath(Vector3[] path, float normalized)
    {
        float scaled = Mathf.Clamp01(normalized) * (path.Length - 1);
        int lower = Mathf.FloorToInt(scaled);
        int upper = Mathf.Min(path.Length - 1, lower + 1);
        return Vector3.Lerp(path[lower], path[upper], scaled - lower);
    }

    static Vector3 CreateSphericalDirection(
        int index,
        int count,
        float rotation,
        System.Random random)
    {
        const float goldenAngle = 2.39996323f;
        float vertical = 1f - 2f * (index + 0.5f) / count;
        vertical = Mathf.Clamp(
            vertical + RandomRange(random, -0.11f, 0.11f),
            -0.38f,
            0.92f);
        float horizontalRadius = Mathf.Sqrt(
            Mathf.Max(0f, 1f - vertical * vertical));
        float angle = rotation + index * goldenAngle +
            RandomRange(random, -0.22f, 0.22f);
        return new Vector3(
            Mathf.Cos(angle) * horizontalRadius,
            Mathf.Sin(angle) * horizontalRadius,
            vertical).normalized;
    }

    static void BuildPerpendicularBasis(
        Vector3 direction,
        out Vector3 basisU,
        out Vector3 basisV)
    {
        if (direction.sqrMagnitude <= 0.0001f)
            direction = Vector3.right;
        direction.Normalize();
        Vector3 reference = Mathf.Abs(
            Vector3.Dot(direction, Vector3.forward)) > 0.88f
                ? Vector3.up
                : Vector3.forward;
        basisU = Vector3.Cross(reference, direction).normalized;
        basisV = Vector3.Cross(direction, basisU).normalized;
    }

    static void InitializeWidthCurve(
        AnimationCurve curve,
        int pointCount)
    {
        for (int index = 0; index < pointCount; index++)
        {
            curve.AddKey(new Keyframe(
                index / (pointCount - 1f),
                1f));
        }
    }

    void RebuildArcPath(
        RingArc arc,
        float radius,
        float progress,
        bool refreshNoise)
    {
        if (refreshNoise)
        {
            System.Random random = new(
                arc.BaseSeed + arc.NoiseGeneration * 104729);
            BuildMidpointNoise(arc.RadialNoise, random, 1f);
            BuildMidpointNoise(arc.VerticalNoise, random, 0.48f);
            for (int index = 0; index < ArcPointCount; index++)
            {
                float t = index / (ArcPointCount - 1f);
                float envelope = Mathf.Sin(t * Mathf.PI);
                float taper = Mathf.SmoothStep(0.08f, 1f, envelope);
                float width = Mathf.Lerp(
                    0.24f,
                    RandomRange(random, 0.72f, 1.18f),
                    taper);
                arc.WidthCurve.MoveKey(index, new Keyframe(t, width));
            }
        }

        float noiseAmplitude = Mathf.Lerp(
            radius * 0.05f,
            radius * 0.015f,
            progress) * arc.SpatialFreedom;
        for (int index = 0; index < ArcPointCount; index++)
        {
            float t = index / (ArcPointCount - 1f);
            float angle = Mathf.Lerp(arc.StartAngle, arc.EndAngle, t);
            Vector3 radial = new(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
            float noisyRadius = radius +
                arc.RadialNoise[index] * noiseAmplitude;
            arc.Path[index] = radial * noisyRadius +
                Vector3.forward *
                    (0.025f +
                     arc.VerticalNoise[index] * noiseAmplitude * 0.38f);
        }

        for (int layerIndex = 0;
             layerIndex < arc.Layers.Count;
             layerIndex++)
        {
            ArcLayer layer = arc.Layers[layerIndex];
            layer.Renderer.SetPositions(arc.Path);
            if (!refreshNoise)
                continue;
            layer.Renderer.widthCurve = arc.WidthCurve;
            ConfigureAtlasRow(
                layer.Properties,
                arc.BaseSeed + arc.NoiseGeneration +
                layer.AtlasRowOffset);
        }
    }

    static void SetArcVisible(RingArc arc, bool visible)
    {
        for (int index = 0; index < arc.Layers.Count; index++)
            arc.Layers[index].Renderer.enabled = visible;
    }

    static void SetLayersVisible(
        List<ArcLayer> layers,
        bool visible)
    {
        for (int index = 0; index < layers.Count; index++)
            layers[index].Renderer.enabled = visible;
    }

    static void SetBoltLayersVisible(RadialBolt bolt, bool visible)
    {
        for (int index = 0; index < bolt.MainArcs.Count; index++)
            SetLayersVisible(bolt.MainArcs[index].Layers, visible);
        for (int index = 0; index < bolt.Branches.Count; index++)
            SetLayersVisible(bolt.Branches[index].Layers, visible);
    }

    static MonkTempleBellLightningBurstVfx Acquire()
    {
        while (available.Count > 0)
        {
            MonkTempleBellLightningBurstVfx effect = available.Dequeue();
            if (effect == null)
                continue;
            effect.gameObject.SetActive(true);
            return effect;
        }

        MonkTempleBellLightningBurstVfx created = CreatePooledEffect();
        if (created != null)
            created.gameObject.SetActive(true);
        return created;
    }

    static MonkTempleBellLightningBurstVfx CreatePooledEffect()
    {
        if (!EnsureResources())
            return null;
        GameObject effectObject = new("VFX_MonkBellLightningShockwave_Pooled")
        {
            hideFlags = HideFlags.DontSave,
        };
        DontDestroyOnLoad(effectObject);
        MonkTempleBellLightningBurstVfx effect =
            effectObject.AddComponent<MonkTempleBellLightningBurstVfx>();
        all.Add(effect);
        return effect;
    }

    static void ReturnToPool(MonkTempleBellLightningBurstVfx effect)
    {
        if (effect == null || !effect.gameObject.activeSelf)
            return;
        effect.elapsed = 0f;
        if (effect.flashLight != null)
            effect.flashLight.enabled = false;
        effect.gameObject.SetActive(false);
        available.Enqueue(effect);
    }

    void OnDestroy()
    {
        if (arcMaterial != null)
            Destroy(arcMaterial);
        if (shockShellMaterial != null)
            Destroy(shockShellMaterial);
    }

    void CreateShockShell()
    {
        GameObject shellObject = GameObject.CreatePrimitive(
            PrimitiveType.Sphere);
        shellObject.name = "LightningRefractiveShockShell";
        shellObject.hideFlags = HideFlags.DontSave;
        shellObject.transform.SetParent(transform, false);
        shockShell = shellObject.transform;

        Collider shellCollider = shellObject.GetComponent<Collider>();
        if (shellCollider != null)
        {
            shellCollider.enabled = false;
            Destroy(shellCollider);
        }

        shockShellMaterial = new Material(shellShader)
        {
            name = "M_MonkBellLightningShockShell_Runtime",
            hideFlags = HideFlags.DontSave,
        };
        shockShellMaterial.SetTexture(NoiseTextureId, noiseTexture);
        shockShellMaterial.SetTexture(
            NormalNoiseTextureId,
            normalNoiseTexture);
        shockShellMaterial.SetColor(TintId, ShellTint);
        shockShellMaterial.SetFloat(RimPowerId, 3.7f);
        shockShellMaterial.SetFloat(DistortionStrengthId, 0.017f);
        shockShellMaterial.SetFloat(NoiseScaleId, 2.8f);
        shockShellMaterial.SetFloat(OpacityId, 0f);

        shockShellRenderer = shellObject.GetComponent<Renderer>();
        shockShellRenderer.sharedMaterial = shockShellMaterial;
        ConfigureRenderer(shockShellRenderer, 20);
    }

    void CreateFlashLight()
    {
        GameObject lightObject = new("LightningImpactLight")
        {
            hideFlags = HideFlags.DontSave,
        };
        lightObject.transform.SetParent(transform, false);
        flashLight = lightObject.AddComponent<Light>();
        flashLight.type = LightType.Point;
        flashLight.color = new Color(0.35f, 0.84f, 1f, 1f);
        flashLight.range = maximumRadius * 2.6f;
        flashLight.intensity = 0f;
        flashLight.shadows = LightShadows.None;
        flashLight.renderMode = LightRenderMode.ForcePixel;
        flashLight.bounceIntensity = 0f;
    }

    static void ConfigureAtlasRow(
        MaterialPropertyBlock properties,
        int rowSeed)
    {
        int row = PositiveModulo(rowSeed, ArcAtlasRows);
        float tileHeight = 1f / ArcAtlasRows;
        properties.SetVector(
            AtlasStId,
            new Vector4(
                1f,
                tileHeight,
                0f,
                (ArcAtlasRows - 1 - row) * tileHeight));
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

    static float EaseOut(float progress, float power)
    {
        return 1f - Mathf.Pow(1f - Mathf.Clamp01(progress), power);
    }

    static float SmoothRange(float start, float end, float value)
    {
        float progress = Mathf.InverseLerp(start, end, value);
        return progress * progress * (3f - 2f * progress);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        arcShader = null;
        shellShader = null;
        arcTexture = null;
        noiseTexture = null;
        normalNoiseTexture = null;
        resourcesLoaded = false;
        available = new Queue<MonkTempleBellLightningBurstVfx>();
        all = new List<MonkTempleBellLightningBurstVfx>();
    }
}
