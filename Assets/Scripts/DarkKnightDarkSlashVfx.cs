using UnityEngine;
using UnityEngine.Rendering;

[DisallowMultipleComponent]
[DefaultExecutionOrder(500)]
public sealed class DarkKnightDarkSlashVfx : MonoBehaviour
{
    const string ShaderResourcePath =
        "VFX/SlashTrail/Dark/DarkSlashTrail";
    const string GlowShaderResourcePath =
        "VFX/SlashTrail/Dark/DarkGlowParticle";
    const string SparkShaderResourcePath =
        "VFX/SlashTrail/Dark/DarkSparkParticle";
    const string TextureResourceRoot =
        "VFX/SlashTrail/Dark/Textures/";
    const float SourceSwordEffectDuration = 1.4666667f;
    const float DependencyRetryInterval = 1f;
    const float DefaultAttackAnimationFrameRate = 30f;
    const int RibbonTessellation = 16;
    const float MinimumRibbonSampleMotion = 0.001f;
    const float MaximumRibbonSampleStep = 1.5f;
    const float MaximumRibbonAngularStep = 7.5f;
    const float MinimumVisibleRibbonWidthScale = 0.01f;
    const float MaximumOwnerFrameMotion = 0.75f;
    const int MaximumRibbonSamplesPerFrame = 8;
    const int MaximumAdaptiveRibbonSubdivisions = 24;

    [Header("AS_HK_Combo3 slash frames")]
    [SerializeField, Min(0)] int primaryAttackIndex;
    [SerializeField, Min(1f)] float primaryAttackFrameRate =
        DefaultAttackAnimationFrameRate;
    [SerializeField, Min(0)] int firstSlashStartFrame = 16;
    [SerializeField, Min(1)] int firstSlashEndFrame = 21;
    [SerializeField, Min(0)] int secondSlashStartFrame = 30;
    [SerializeField, Min(1)] int secondSlashEndFrame = 34;

    [Header("Effect systems")]
    [SerializeField] bool enableSwordDark;
    [SerializeField] bool enableSlashEmber;

    [Header("Dark Knight sword")]
    [SerializeField] string swordObjectName = "DarkKnightSword";
    [SerializeField] Vector3 bladeBaseLocalPosition =
        new(0f, 0f, 0.4f);
    [SerializeField] Vector3 bladeTipLocalPosition =
        new(0f, 0f, 1.14f);
    [SerializeField] Vector3 ribbonBaseLocalPosition =
        new(0f, 0f, 0.2f);
    [SerializeField] Vector3 ribbonTipLocalPosition =
        new(0f, 0f, 1.2f);

    [Header("WebGL trail budget")]
    [SerializeField, Min(0.005f)] float ribbonSampleInterval =
        1f / 50f;
    [SerializeField, Min(0.02f)] float ribbonTrailLifetime = 0.33f;
    [SerializeField, Range(8, 64)] int maximumRibbonParticles = 40;

    [Header("Ribbon lifetime shape")]
    [SerializeField, Range(0f, 0.95f)]
    float ribbonWidthShrinkStartNormalizedAge = 0.1f;

    MannyMarkerSyncedLocomotion attackSource;
    Transform sword;
    Transform runtimeRoot;
    ParticleSystem swordEmber;
    ParticleSystem swordSpark;
    ParticleSystem slashEmber;
    Mesh ribbonMesh;
    MeshFilter ribbonMeshFilter;
    MeshRenderer ribbonMeshRenderer;
    Material ribbonMaterial;
    Material emberMaterial;
    Material sparkMaterial;
    Vector3 bladeBaseWorldPosition;
    Vector3 bladeTipWorldPosition;
    Vector3 ribbonBaseWorldPosition;
    Vector3 ribbonTipWorldPosition;
    RibbonPose currentRibbonPose;
    RibbonPose previousRibbonPose;
    RibbonPose previousFrameRibbonPose;
    Vector3 previousOwnerPosition;
    TrailSample[] ribbonSamples;
    Vector3[] ribbonVertices;
    Vector2[] ribbonUvs;
    Vector2[] ribbonAgeUvs;
    Color32[] ribbonColors;
    int[] ribbonIndices;
    float ribbonSampleAccumulator;
    float previousAttackNormalizedTime;
    float previousAttackElapsedTime;
    float lastSlashEmissionAttackTime;
    float maximumAcceptedRibbonSampleStep;
    float maximumAcceptedRibbonAngularStep;
    float maximumAdaptiveArcChordDeviation;
    float nextDependencyResolveTime;
    int ribbonSampleStart;
    int ribbonSampleCount;
    int ribbonSampleSerial;
    int ribbonVertexCount;
    int ribbonIndexCount;
    int ribbonContinuityBreakCount;
    int ribbonAdaptiveSubdivisionCount;
    int ribbonArcInterpolatedSubdivisionCount;
    int ribbonSegmentSerial;
    int activeSlashWindowIndex = -1;
    int activeRibbonSegmentId = -1;
    int previousAttackIndex = -1;
    bool wasAttacking;
    bool swordAuraEmitting;
    bool slashTrailEmitting;
    bool runtimeReady;

    struct RibbonPose
    {
        public Vector3 Pivot;
        public Quaternion Rotation;
        public Vector3 Scale;
        public Vector3 Base;
        public Vector3 Tip;
    }

    struct TrailSample
    {
        public RibbonPose Pose;
        public Vector3 Base;
        public Vector3 Tip;
        public float BirthTime;
        public float PathDistance;
        public float RibbonU;
        public int SegmentId;
    }

    public bool IsRuntimeReady => runtimeReady;
    public bool IsSwordDarkEnabled => enableSwordDark;
    public bool IsSlashEmberEnabled => enableSlashEmber;
    public bool EmitsSlashTrailForFullPrimaryAttack => false;
    public bool IsEffectActive =>
        attackSource != null &&
        attackSource.IsAttacking &&
        attackSource.CurrentAttackIndex ==
        primaryAttackIndex;
    public bool IsSwordAuraEmitting => swordAuraEmitting;
    public bool IsSlashTrailEmitting => slashTrailEmitting;
    public int CurrentAttackIndex =>
        attackSource != null
            ? attackSource.CurrentAttackIndex
            : -1;
    public float CurrentAttackNormalizedTime =>
        attackSource != null
            ? attackSource.AttackNormalizedTime
            : 0f;
    public float CurrentAttackElapsedTime =>
        attackSource != null
            ? attackSource.AttackNormalizedTime *
              attackSource.CurrentAttackDuration
            : 0f;
    public float SlashTrailStartTime => FirstSlashStartTime;
    public float SlashTrailDuration =>
        SecondSlashEndTime - FirstSlashStartTime;
    public float SlashTrailEndTime => SecondSlashEndTime;
    public float PrimaryAttackFrameRate => primaryAttackFrameRate;
    public int FirstSlashStartFrame => firstSlashStartFrame;
    public int FirstSlashEndFrame => firstSlashEndFrame;
    public int SecondSlashStartFrame => secondSlashStartFrame;
    public int SecondSlashEndFrame => secondSlashEndFrame;
    public float FirstSlashStartTime =>
        FrameToAttackTime(firstSlashStartFrame);
    public float FirstSlashEndTime =>
        FrameToAttackTime(firstSlashEndFrame);
    public float SecondSlashStartTime =>
        FrameToAttackTime(secondSlashStartFrame);
    public float SecondSlashEndTime =>
        FrameToAttackTime(secondSlashEndFrame);
    public float SwordEffectDuration =>
        SourceSwordEffectDuration;
    public int PrimaryAttackIndex => primaryAttackIndex;
    public int ActiveRibbonSampleCount => ribbonSampleCount;
    public int ActiveRibbonParticleCount => ribbonSampleCount;
    public int ActiveRibbonVertexCount => ribbonVertexCount;
    public int ActiveRibbonTriangleCount => ribbonIndexCount / 3;
    public int RibbonSampleSerial => ribbonSampleSerial;
    public float LastSlashEmissionAttackTime =>
        lastSlashEmissionAttackTime;
    public float MaximumAcceptedRibbonSampleStep =>
        maximumAcceptedRibbonSampleStep;
    public float MaximumAcceptedRibbonAngularStep =>
        maximumAcceptedRibbonAngularStep;
    public float MaximumAdaptiveArcChordDeviation =>
        maximumAdaptiveArcChordDeviation;
    public int RibbonContinuityBreakCount =>
        ribbonContinuityBreakCount;
    public int RibbonAdaptiveSubdivisionCount =>
        ribbonAdaptiveSubdivisionCount;
    public int RibbonArcInterpolatedSubdivisionCount =>
        ribbonArcInterpolatedSubdivisionCount;
    public float RibbonWidthShrinkStartNormalizedAge =>
        ribbonWidthShrinkStartNormalizedAge;
    public int MaximumRibbonSamples => maximumRibbonParticles;
    public Mesh RibbonMesh => ribbonMesh;
    public MeshRenderer RibbonMeshRenderer => ribbonMeshRenderer;
    public Transform SwordTransform => sword;
    public Vector3 BladeBaseWorldPosition => bladeBaseWorldPosition;
    public Vector3 BladeTipWorldPosition => bladeTipWorldPosition;

    void Awake()
    {
        ResolveDependencies();
    }

    void OnEnable()
    {
        if (!Application.isPlaying)
            return;

        ResolveDependencies();
        EnsureRuntimeObjects();
    }

    void LateUpdate()
    {
        if (!Application.isPlaying)
            return;

        if (!runtimeReady)
        {
            if (Time.unscaledTime <
                nextDependencyResolveTime)
            {
                return;
            }

            nextDependencyResolveTime =
                Time.unscaledTime +
                DependencyRetryInterval;
            ResolveDependencies();
            EnsureRuntimeObjects();
        }

        if (!runtimeReady ||
            attackSource == null ||
            sword == null)
        {
            if (runtimeReady)
            {
                DestroyRuntimeObjects();
                nextDependencyResolveTime =
                    Time.unscaledTime +
                    DependencyRetryInterval;
            }
            return;
        }

        UpdateBladePose();

        bool attacking = attackSource.IsAttacking;
        int attackIndex = attackSource.CurrentAttackIndex;
        bool supportedAttack =
            attacking &&
            attackIndex == primaryAttackIndex;
        float normalizedTime =
            attackSource.AttackNormalizedTime;
        float attackElapsedTime =
            normalizedTime *
            attackSource.CurrentAttackDuration;
        bool attackRestarted =
            supportedAttack &&
            (!wasAttacking ||
             attackIndex != previousAttackIndex ||
             normalizedTime + 0.001f <
             previousAttackNormalizedTime);

        if (attackRestarted)
        {
            BeginAttack();
            previousAttackElapsedTime = 0f;
        }

        if (supportedAttack)
        {
            SetSwordAuraEmitting(
                attackElapsedTime <=
                SourceSwordEffectDuration + 0.0001f);
            float frameStartTime =
                Mathf.Min(
                    previousAttackElapsedTime,
                    attackElapsedTime);
            ProcessSlashWindow(
                0,
                FirstSlashStartTime,
                FirstSlashEndTime,
                frameStartTime,
                attackElapsedTime);
            ProcessSlashWindow(
                1,
                SecondSlashStartTime,
                SecondSlashEndTime,
                frameStartTime,
                attackElapsedTime);

            if (!IsInsideSlashWindow(attackElapsedTime))
            {
                activeSlashWindowIndex = -1;
                activeRibbonSegmentId = -1;
                SetSlashTrailEmitting(false);
            }
        }
        else
        {
            SetSwordAuraEmitting(false);
            SetSlashTrailEmitting(false);
            activeSlashWindowIndex = -1;
            activeRibbonSegmentId = -1;
        }

        UpdateRibbonMesh(Time.time);
        wasAttacking = supportedAttack;
        previousAttackIndex = attackIndex;
        previousAttackNormalizedTime = normalizedTime;
        previousAttackElapsedTime =
            supportedAttack ? attackElapsedTime : 0f;
        previousFrameRibbonPose = currentRibbonPose;
        previousOwnerPosition = transform.position;
    }

    void OnDisable()
    {
        wasAttacking = false;
        previousAttackIndex = -1;
        previousAttackNormalizedTime = 0f;
        previousAttackElapsedTime = 0f;
        activeSlashWindowIndex = -1;
        activeRibbonSegmentId = -1;
        swordAuraEmitting = false;
        slashTrailEmitting = false;
        DestroyRuntimeObjects();
    }

    void OnDestroy()
    {
        DestroyRuntimeObjects();
    }

    void OnValidate()
    {
        primaryAttackIndex = Mathf.Max(0, primaryAttackIndex);
        primaryAttackFrameRate =
            Mathf.Max(1f, primaryAttackFrameRate);
        firstSlashStartFrame =
            Mathf.Max(0, firstSlashStartFrame);
        firstSlashEndFrame =
            Mathf.Max(
                firstSlashStartFrame + 1,
                firstSlashEndFrame);
        secondSlashStartFrame =
            Mathf.Max(
                firstSlashEndFrame + 1,
                secondSlashStartFrame);
        secondSlashEndFrame =
            Mathf.Max(
                secondSlashStartFrame + 1,
                secondSlashEndFrame);
        ribbonSampleInterval =
            Mathf.Max(0.005f, ribbonSampleInterval);
        ribbonTrailLifetime =
            Mathf.Max(0.02f, ribbonTrailLifetime);
        maximumRibbonParticles =
            Mathf.Clamp(maximumRibbonParticles, 8, 64);
        ribbonWidthShrinkStartNormalizedAge =
            Mathf.Clamp(
                ribbonWidthShrinkStartNormalizedAge,
                0f,
                0.95f);
    }

    void ResolveDependencies()
    {
        if (attackSource == null)
            attackSource = GetComponent<MannyMarkerSyncedLocomotion>();

        if (sword != null)
            return;

        sword = FindDescendantByName(
            transform,
            swordObjectName);
    }

    static Transform FindDescendantByName(
        Transform root,
        string objectName)
    {
        if (root.name == objectName)
            return root;

        for (int index = 0;
             index < root.childCount;
             index++)
        {
            Transform match =
                FindDescendantByName(
                    root.GetChild(index),
                    objectName);
            if (match != null)
                return match;
        }

        return null;
    }

    void EnsureRuntimeObjects()
    {
        if (runtimeReady ||
            attackSource == null ||
            sword == null)
        {
            return;
        }

        Shader shader =
            Resources.Load<Shader>(ShaderResourcePath);
        if (shader == null)
            shader = Shader.Find("NAN2026/VFX/Dark Slash Trail");
        if (shader == null)
        {
            Debug.LogError(
                "Dark slash shader was not found at Resources/" +
                ShaderResourcePath + ".",
                this);
            return;
        }
        Shader glowShader =
            Resources.Load<Shader>(GlowShaderResourcePath);
        Shader sparkShader =
            Resources.Load<Shader>(SparkShaderResourcePath);
        if (glowShader == null ||
            sparkShader == null)
        {
            Debug.LogError(
                "Dark slash particle shaders were not found under " +
                "Resources/VFX/SlashTrail/Dark.",
                this);
            return;
        }

        Texture2D ribbonTexture =
            LoadTexture("T_slash_Ribbon");
        Texture2D ribbonDetailTexture =
            LoadTexture("T_slash_Ribbon_01");
        Texture2D noiseTexture =
            LoadTexture("T_tiled_subsD");
        Texture2D colorCurveLut =
            LoadTexture("CC_DarkSlash_LUT");
        Texture2D emberTexture =
            LoadTexture("T_CloudBlur_M");
        Texture2D emberDetailTexture =
            LoadTexture("T_Cloud_Blur_M");
        Texture2D smokeTexture =
            LoadTexture("T_SmokeCircle_00_512pix");
        Texture2D sparkTexture =
            LoadTexture("T_Spark_M");
        Texture2D particleNoiseTexture =
            LoadTexture("T_CloudTiled_03_M");

        ribbonMaterial = CreateMaterial(
            shader,
            "MI_SlashTrail_Dark_Runtime",
            Color.white,
            1f,
            BlendMode.SrcAlpha,
            BlendMode.OneMinusSrcAlpha,
            ribbonTexture,
            ribbonDetailTexture,
            noiseTexture,
            colorCurveLut,
            0f);
        ribbonMaterial.SetFloat("_MeshRibbon", 1f);
        ribbonMaterial.SetFloat(
            "_UseColorCurveLut",
            colorCurveLut != null &&
            SystemInfo.SupportsTextureFormat(
                TextureFormat.RGBAHalf)
                ? 1f
                : 0f);
        ribbonMaterial.renderQueue = 2950;
        ribbonMaterial.SetFloat("_SecondaryStrength", 0.62f);
        ribbonMaterial.SetFloat("_NoiseStrength", 0.18f);
        ribbonMaterial.SetFloat("_NoiseTiling", 1.35f);
        ribbonMaterial.SetVector(
            "_NoiseScroll",
            new Vector4(0.08f, -0.03f, 0f, 0f));
        ribbonMaterial.SetFloat("_EdgePower", 0.75f);
        emberMaterial = CreateGlowMaterial(
            glowShader,
            emberTexture,
            smokeTexture,
            emberDetailTexture,
            "M_Glow_Dark_Runtime");
        sparkMaterial = CreateSparkMaterial(
            sparkShader,
            sparkTexture,
            emberDetailTexture,
            particleNoiseTexture);

        GameObject rootObject =
            new("DarkSwordVFX");
        rootObject.hideFlags = HideFlags.DontSave;
        runtimeRoot = rootObject.transform;
        runtimeRoot.SetParent(transform, false);

        swordEmber = CreateSwordEmberSystem(
            "SwordEmber",
            emberMaterial);
        swordSpark = CreateSwordSparkSystem(
            "SwordSpark",
            sparkMaterial);
        CreateRibbonMesh();
        slashEmber = CreateSlashEmberSystem(
            "SlashEmber",
            emberMaterial);

        runtimeReady = true;
        UpdateBladePose();
        previousRibbonPose = currentRibbonPose;
        previousFrameRibbonPose = currentRibbonPose;
        previousOwnerPosition = transform.position;
        SetSwordAuraEmitting(false);
        SetSlashTrailEmitting(false);
        UpdateRibbonMesh(Time.time);
    }

    void BeginAttack()
    {
        ribbonSampleAccumulator = 0f;
        lastSlashEmissionAttackTime = 0f;
        maximumAcceptedRibbonSampleStep = 0f;
        maximumAcceptedRibbonAngularStep = 0f;
        maximumAdaptiveArcChordDeviation = 0f;
        ribbonContinuityBreakCount = 0;
        ribbonAdaptiveSubdivisionCount = 0;
        ribbonArcInterpolatedSubdivisionCount = 0;
        ribbonSegmentSerial = 0;
        activeSlashWindowIndex = -1;
        activeRibbonSegmentId = -1;
        previousRibbonPose = currentRibbonPose;
        previousOwnerPosition = transform.position;

        swordAuraEmitting = false;
        slashTrailEmitting = false;
        ClearRibbonSamples();
        SetSwordAuraEmitting(true);
        SetSlashTrailEmitting(false);
    }

    float FrameToAttackTime(int frame)
    {
        return Mathf.Max(frame, 0) /
               Mathf.Max(primaryAttackFrameRate, 1f);
    }

    bool IsInsideSlashWindow(float attackTime)
    {
        return
            (attackTime >= FirstSlashStartTime &&
             attackTime < FirstSlashEndTime) ||
            (attackTime >= SecondSlashStartTime &&
             attackTime < SecondSlashEndTime);
    }

    void ProcessSlashWindow(
        int windowIndex,
        float windowStartTime,
        float windowEndTime,
        float frameStartTime,
        float frameEndTime)
    {
        if (frameEndTime <= windowStartTime ||
            frameStartTime >= windowEndTime ||
            windowEndTime <= windowStartTime)
        {
            return;
        }

        float overlapStartTime =
            Mathf.Max(frameStartTime, windowStartTime);
        float overlapEndTime =
            Mathf.Min(frameEndTime, windowEndTime);
        if (overlapEndTime <= overlapStartTime)
            return;

        float startInterpolation =
            GetFrameInterpolation(
                overlapStartTime,
                frameStartTime,
                frameEndTime);
        float endInterpolation =
            GetFrameInterpolation(
                overlapEndTime,
                frameStartTime,
                frameEndTime);
        RibbonPose overlapStartPose =
            InterpolateRibbonPose(
                previousFrameRibbonPose,
                currentRibbonPose,
                startInterpolation);
        RibbonPose overlapEndPose =
            InterpolateRibbonPose(
                previousFrameRibbonPose,
                currentRibbonPose,
                endInterpolation);

        if (activeSlashWindowIndex != windowIndex ||
            activeRibbonSegmentId < 0)
        {
            activeSlashWindowIndex = windowIndex;
            activeRibbonSegmentId =
                BeginRibbonSegment(
                    overlapStartPose,
                    Time.time -
                    Mathf.Max(
                        frameEndTime - overlapStartTime,
                        0f),
                    Mathf.InverseLerp(
                        windowStartTime,
                        windowEndTime,
                        overlapStartTime));
            SetSlashTrailEmitting(true);
        }

        activeRibbonSegmentId =
            EmitRibbonSamples(
                overlapEndPose,
                overlapEndTime - overlapStartTime,
                Mathf.Max(
                    frameEndTime - overlapEndTime,
                    0f),
                overlapEndTime,
                windowStartTime,
                windowEndTime,
                activeRibbonSegmentId);
        lastSlashEmissionAttackTime = overlapEndTime;

        if (frameEndTime + 0.00001f < windowEndTime)
            return;

        activeRibbonSegmentId =
            AddRibbonSample(
                overlapEndPose,
                Time.time -
                Mathf.Max(
                    frameEndTime - windowEndTime,
                    0f),
                activeRibbonSegmentId,
                1f,
                true);
        previousRibbonPose = overlapEndPose;
        ribbonSampleAccumulator = 0f;
        activeSlashWindowIndex = -1;
        activeRibbonSegmentId = -1;
        SetSlashTrailEmitting(false);
    }

    static float GetFrameInterpolation(
        float sampleTime,
        float frameStartTime,
        float frameEndTime)
    {
        float frameDuration =
            frameEndTime - frameStartTime;
        if (frameDuration <= 0.000001f)
            return 1f;

        return Mathf.Clamp01(
            (sampleTime - frameStartTime) /
            frameDuration);
    }

    int BeginRibbonSegment(
        RibbonPose samplePose,
        float birthTime,
        float ribbonU)
    {
        ribbonSampleAccumulator = 0f;
        previousRibbonPose = samplePose;
        int segmentId = ++ribbonSegmentSerial;
        return AddRibbonSample(
            samplePose,
            birthTime,
            segmentId,
            ribbonU,
            true);
    }

    void UpdateBladePose()
    {
        bladeBaseWorldPosition =
            sword.TransformPoint(bladeBaseLocalPosition);
        bladeTipWorldPosition =
            sword.TransformPoint(bladeTipLocalPosition);
        ribbonBaseWorldPosition =
            sword.TransformPoint(ribbonBaseLocalPosition);
        ribbonTipWorldPosition =
            sword.TransformPoint(ribbonTipLocalPosition);
        currentRibbonPose =
            new RibbonPose
            {
                Pivot = sword.position,
                Rotation = sword.rotation,
                Scale = sword.lossyScale,
                Base = ribbonBaseWorldPosition,
                Tip = ribbonTipWorldPosition
            };
        UpdateParticleSystemPose(
            swordEmber,
            sword.position,
            sword.rotation);
        UpdateParticleSystemPose(
            swordSpark,
            sword.position,
            sword.rotation);
        UpdateParticleSystemPose(
            slashEmber,
            sword.TransformPoint(
                new Vector3(0f, 0f, 1.3f)),
            sword.rotation);

    }

    RibbonPose InterpolateRibbonPose(
        RibbonPose from,
        RibbonPose to,
        float interpolation)
    {
        interpolation = Mathf.Clamp01(interpolation);
        if (interpolation <= 0.000001f)
            return from;
        if (interpolation >= 0.999999f)
            return to;

        RibbonPose pose =
            new()
            {
                Pivot =
                    Vector3.Lerp(
                        from.Pivot,
                        to.Pivot,
                        interpolation),
                Rotation =
                    Quaternion.Slerp(
                        from.Rotation,
                        to.Rotation,
                        interpolation),
                Scale =
                    Vector3.Lerp(
                        from.Scale,
                        to.Scale,
                        interpolation)
            };
        pose.Base =
            TransformRibbonPoint(
                pose,
                ribbonBaseLocalPosition);
        pose.Tip =
            TransformRibbonPoint(
                pose,
                ribbonTipLocalPosition);
        return pose;
    }

    static Vector3 TransformRibbonPoint(
        RibbonPose pose,
        Vector3 localPoint)
    {
        return
            pose.Pivot +
            pose.Rotation *
            Vector3.Scale(
                pose.Scale,
                localPoint);
    }

    void SetSwordAuraEmitting(bool shouldEmit)
    {
        shouldEmit &= enableSwordDark;

        if (swordAuraEmitting == shouldEmit)
            return;

        swordAuraEmitting = shouldEmit;
        SetSystemEmission(swordEmber, shouldEmit);
        SetSystemEmission(swordSpark, shouldEmit);
    }

    void SetSlashTrailEmitting(bool shouldEmit)
    {
        SetSystemEmission(
            slashEmber,
            shouldEmit && enableSlashEmber);

        if (slashTrailEmitting == shouldEmit)
            return;

        slashTrailEmitting = shouldEmit;
    }

    int EmitRibbonSamples(
        RibbonPose bladePose,
        float simulationDelta,
        float sampleAgeOffset,
        float emissionEndAttackTime,
        float windowStartTime,
        float windowEndTime,
        int segmentId)
    {
        float ownerFrameMotion =
            Vector3.Distance(
                previousOwnerPosition,
                transform.position);
        if (ownerFrameMotion > MaximumOwnerFrameMotion)
        {
            ribbonContinuityBreakCount++;
            ribbonSampleAccumulator = 0f;
            previousRibbonPose = bladePose;
            segmentId = ++ribbonSegmentSerial;
            segmentId =
                AddRibbonSample(
                bladePose,
                Time.time - sampleAgeOffset,
                segmentId,
                Mathf.InverseLerp(
                    windowStartTime,
                    windowEndTime,
                    emissionEndAttackTime),
                true);
            return segmentId;
        }

        simulationDelta =
            Mathf.Max(simulationDelta, 0f);
        float accumulatorBefore =
            ribbonSampleAccumulator;
        ribbonSampleAccumulator += simulationDelta;
        float interval =
            Mathf.Max(ribbonSampleInterval, 0.005f);
        int samplesToEmit =
            Mathf.FloorToInt(
                ribbonSampleAccumulator / interval);
        if (samplesToEmit <= 0)
        {
            previousRibbonPose = bladePose;
            return segmentId;
        }

        bool spreadSamples =
            samplesToEmit >
            MaximumRibbonSamplesPerFrame;
        if (samplesToEmit >
            MaximumRibbonSamplesPerFrame)
        {
            samplesToEmit =
                MaximumRibbonSamplesPerFrame;
            ribbonSampleAccumulator = 0f;
        }
        else
        {
            ribbonSampleAccumulator -=
                samplesToEmit * interval;
        }

        for (int index = 1;
             index <= samplesToEmit;
             index++)
        {
            float sampleOffset =
                spreadSamples
                    ? simulationDelta *
                      index / samplesToEmit
                    : interval -
                      accumulatorBefore +
                      (index - 1) * interval;
            sampleOffset =
                Mathf.Clamp(
                    sampleOffset,
                    0f,
                    simulationDelta);
            float interpolation =
                simulationDelta > 0.000001f
                    ? sampleOffset /
                      simulationDelta
                    : 1f;
            RibbonPose samplePose =
                InterpolateRibbonPose(
                    previousRibbonPose,
                    bladePose,
                    interpolation);
            float sampleTime =
                Time.time -
                sampleAgeOffset -
                (simulationDelta - sampleOffset);
            float sampleAttackTime =
                Mathf.Clamp(
                    emissionEndAttackTime -
                    (simulationDelta - sampleOffset),
                    windowStartTime,
                    windowEndTime);
            segmentId =
                AddRibbonSample(
                samplePose,
                sampleTime,
                segmentId,
                Mathf.InverseLerp(
                    windowStartTime,
                    windowEndTime,
                    sampleAttackTime));
        }

        previousRibbonPose = bladePose;
        return segmentId;
    }

    ParticleSystem CreateSwordEmberSystem(
        string objectName,
        Material material)
    {
        ParticleSystem system =
            CreateParticleSystem(objectName);
        ParticleSystem.MainModule main = system.main;
        main.loop = true;
        main.maxParticles = 384;
        main.startLifetime =
            new ParticleSystem.MinMaxCurve(0.6f, 1f);
        main.startSpeed =
            new ParticleSystem.MinMaxCurve(
                4.615593f,
                9.035906f);
        ConfigureNonUniformStartSize(
            main,
            0.024f,
            0.04f);
        main.startRotation =
            new ParticleSystem.MinMaxCurve(
                0f,
                Mathf.PI * 2f);
        main.startColor = Color.white;

        ParticleSystem.EmissionModule emission =
            system.emission;
        emission.enabled = true;
        emission.rateOverTime = 208f;

        ConfigureSwordCylinder(system);
        ConfigureNiagaraNoiseAndDrag(
            system,
            12.213666f / 25f,
            14f,
            25f,
            25f);
        ConfigureNormalizedAgeColor(system);
        ConfigureParticleRenderer(
            system,
            material,
            20,
            false);
        return system;
    }

    ParticleSystem CreateSwordSparkSystem(
        string objectName,
        Material material)
    {
        ParticleSystem system =
            CreateParticleSystem(objectName);
        ParticleSystem.MainModule main = system.main;
        main.loop = true;
        main.maxParticles = 96;
        main.startLifetime =
            new ParticleSystem.MinMaxCurve(
                0.242674f,
                0.485348f);
        main.startSpeed =
            new ParticleSystem.MinMaxCurve(
                4.615593f,
                6.923389f);
        ConfigureUniformStartSize(
            main,
            0.0055f,
            0.01f);
        main.startColor = Color.white;
        main.gravityModifier = 1f;

        ParticleSystem.EmissionModule emission =
            system.emission;
        emission.enabled = true;
        emission.rateOverTime = 87f;

        ConfigureSwordCylinder(system);
        ConfigureNiagaraNoiseAndDrag(
            system,
            25.55f / 8.5f,
            22f,
            8f,
            9f);
        ConfigureSparkSize(system);
        ConfigureNormalizedAgeColor(system);
        ConfigureParticleRenderer(
            system,
            material,
            23,
            true);
        return system;
    }

    ParticleSystem CreateSlashEmberSystem(
        string objectName,
        Material material)
    {
        ParticleSystem system =
            CreateParticleSystem(objectName);
        ParticleSystem.MainModule main = system.main;
        main.loop = true;
        main.maxParticles = 384;
        main.startLifetime =
            new ParticleSystem.MinMaxCurve(1.2f, 2f);
        main.startSpeed =
            new ParticleSystem.MinMaxCurve(
                4.615593f,
                9.035906f);
        ConfigureNonUniformStartSize(
            main,
            0.03f,
            0.05f);
        main.startRotation =
            new ParticleSystem.MinMaxCurve(
                0f,
                Mathf.PI * 2f);
        main.startColor = Color.white;

        ParticleSystem.EmissionModule emission =
            system.emission;
        emission.enabled = true;
        emission.rateOverTime = 217f;
        emission.rateOverDistance = 9.238888f;

        ConfigurePointShape(system);
        ConfigureNiagaraNoiseAndDrag(
            system,
            40.491428f / 25f,
            14f,
            25f,
            25f);
        ConfigureNormalizedAgeColor(system);
        ConfigureParticleRenderer(
            system,
            material,
            19,
            false);
        return system;
    }

    void CreateRibbonMesh()
    {
        GameObject meshObject =
            new("SlashRibbonMesh");
        meshObject.hideFlags = HideFlags.DontSave;
        meshObject.transform.SetParent(runtimeRoot, false);

        ribbonMeshFilter =
            meshObject.AddComponent<MeshFilter>();
        ribbonMeshRenderer =
            meshObject.AddComponent<MeshRenderer>();
        ribbonMesh = new Mesh
        {
            name = "NS_SlashTrail_Dark_RuntimeMesh",
            hideFlags = HideFlags.DontSave,
            indexFormat = IndexFormat.UInt16
        };
        ribbonMesh.MarkDynamic();
        ribbonMeshFilter.sharedMesh = ribbonMesh;
        ribbonMeshRenderer.sharedMaterial = ribbonMaterial;
        ribbonMeshRenderer.sortingOrder = 18;
        ribbonMeshRenderer.shadowCastingMode =
            ShadowCastingMode.Off;
        ribbonMeshRenderer.receiveShadows = false;
        ribbonMeshRenderer.lightProbeUsage =
            LightProbeUsage.Off;
        ribbonMeshRenderer.reflectionProbeUsage =
            ReflectionProbeUsage.Off;
        ribbonMeshRenderer.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
        ribbonMeshRenderer.enabled = false;

        ribbonSamples =
            new TrailSample[maximumRibbonParticles];
        int maximumRows =
            (maximumRibbonParticles - 1) *
            RibbonTessellation +
            1;
        ribbonVertices = new Vector3[maximumRows * 2];
        ribbonUvs = new Vector2[maximumRows * 2];
        ribbonAgeUvs = new Vector2[maximumRows * 2];
        ribbonColors = new Color32[maximumRows * 2];
        ribbonIndices =
            new int[(maximumRows - 1) * 6];
        ClearRibbonSamples();
    }

    int AddRibbonSample(
        RibbonPose samplePose,
        float birthTime,
        int segmentId,
        float ribbonU,
        bool forceSample = false)
    {
        Vector3 sampleBase = samplePose.Base;
        Vector3 sampleTip = samplePose.Tip;
        if (ribbonSamples == null ||
            ribbonSamples.Length == 0 ||
            !IsFinite(samplePose.Pivot) ||
            !IsFinite(samplePose.Rotation) ||
            !IsFinite(samplePose.Scale) ||
            !IsFinite(sampleBase) ||
            !IsFinite(sampleTip) ||
            !IsFinite(birthTime) ||
            !IsFinite(ribbonU))
        {
            return segmentId;
        }

        ribbonU = Mathf.Clamp01(ribbonU);
        if (ribbonSampleCount == 0)
        {
            AppendRibbonSample(
                samplePose,
                birthTime,
                segmentId,
                ribbonU);
            return segmentId;
        }

        TrailSample previous =
            GetRibbonSample(ribbonSampleCount - 1);
        if (previous.SegmentId != segmentId)
        {
            AppendRibbonSample(
                samplePose,
                birthTime,
                segmentId,
                ribbonU);
            return segmentId;
        }

        float baseMotion =
            Vector3.Distance(previous.Base, sampleBase);
        float tipMotion =
            Vector3.Distance(previous.Tip, sampleTip);
        if (baseMotion < MinimumRibbonSampleMotion &&
            tipMotion < MinimumRibbonSampleMotion)
        {
            if (forceSample)
            {
                int previousIndex =
                    (ribbonSampleStart +
                     ribbonSampleCount - 1) %
                    ribbonSamples.Length;
                previous.Pose = samplePose;
                previous.Base = sampleBase;
                previous.Tip = sampleTip;
                previous.BirthTime =
                    Mathf.Max(
                        birthTime,
                        previous.BirthTime + 0.00001f);
                previous.RibbonU = ribbonU;
                ribbonSamples[previousIndex] = previous;
            }

            return segmentId;
        }

        float sampleStep =
            Mathf.Max(baseMotion, tipMotion);
        Vector3 previousBlade =
            previous.Tip - previous.Base;
        Vector3 sampleBlade =
            sampleTip - sampleBase;
        float bladeAngle =
            previousBlade.sqrMagnitude > 0.000001f &&
            sampleBlade.sqrMagnitude > 0.000001f
                ? Vector3.Angle(
                    previousBlade,
                    sampleBlade)
                : 0f;
        float poseRotationAngle =
            Quaternion.Angle(
                previous.Pose.Rotation,
                samplePose.Rotation);
        int distanceSubdivisionCount =
            Mathf.Max(
                1,
                Mathf.CeilToInt(
                    sampleStep /
                    MaximumRibbonSampleStep));
        int angularSubdivisionCount =
            Mathf.Max(
                1,
                Mathf.CeilToInt(
                    Mathf.Max(
                        bladeAngle,
                        poseRotationAngle) /
                    MaximumRibbonAngularStep));
        int subdivisionCount =
            Mathf.Max(
                distanceSubdivisionCount,
                angularSubdivisionCount);
        if (subdivisionCount >
            MaximumAdaptiveRibbonSubdivisions)
        {
            ribbonContinuityBreakCount++;
            segmentId = ++ribbonSegmentSerial;
            AppendRibbonSample(
                samplePose,
                birthTime,
                segmentId,
                ribbonU);
            return segmentId;
        }

        if (subdivisionCount > 1)
        {
            ribbonAdaptiveSubdivisionCount +=
                subdivisionCount - 1;
        }

        float targetBirthTime =
            Mathf.Max(
                birthTime,
                previous.BirthTime +
                0.00001f * subdivisionCount);
        RibbonPose acceptedPreviousPose = previous.Pose;
        for (int subdivision = 1;
             subdivision <= subdivisionCount;
             subdivision++)
        {
            float interpolation =
                subdivision /
                (float)subdivisionCount;
            bool isTarget =
                subdivision == subdivisionCount;
            RibbonPose interpolatedPose =
                isTarget
                    ? samplePose
                    : InterpolateRibbonPose(
                        previous.Pose,
                        samplePose,
                        interpolation);
            if (!isTarget)
            {
                Vector3 arcCenter =
                    (interpolatedPose.Base +
                     interpolatedPose.Tip) * 0.5f;
                Vector3 chordCenter =
                    Vector3.Lerp(
                        (previous.Base +
                         previous.Tip) * 0.5f,
                        (sampleBase +
                         sampleTip) * 0.5f,
                        interpolation);
                float arcChordDeviation =
                    Vector3.Distance(
                        arcCenter,
                        chordCenter);
                maximumAdaptiveArcChordDeviation =
                    Mathf.Max(
                        maximumAdaptiveArcChordDeviation,
                        arcChordDeviation);
                if (arcChordDeviation > 0.0001f)
                {
                    ribbonArcInterpolatedSubdivisionCount++;
                }
            }

            float acceptedStep =
                Mathf.Max(
                    Vector3.Distance(
                        acceptedPreviousPose.Base,
                        interpolatedPose.Base),
                    Vector3.Distance(
                        acceptedPreviousPose.Tip,
                        interpolatedPose.Tip));
            maximumAcceptedRibbonSampleStep =
                Mathf.Max(
                    maximumAcceptedRibbonSampleStep,
                    acceptedStep);
            Vector3 acceptedPreviousBlade =
                acceptedPreviousPose.Tip -
                acceptedPreviousPose.Base;
            Vector3 acceptedBlade =
                interpolatedPose.Tip -
                interpolatedPose.Base;
            if (acceptedPreviousBlade.sqrMagnitude >
                    0.000001f &&
                acceptedBlade.sqrMagnitude >
                    0.000001f)
            {
                maximumAcceptedRibbonAngularStep =
                    Mathf.Max(
                        maximumAcceptedRibbonAngularStep,
                        Vector3.Angle(
                            acceptedPreviousBlade,
                            acceptedBlade));
            }

            AppendRibbonSample(
                interpolatedPose,
                isTarget
                    ? targetBirthTime
                    : Mathf.Lerp(
                        previous.BirthTime,
                        targetBirthTime,
                        interpolation),
                segmentId,
                isTarget
                    ? ribbonU
                    : Mathf.Lerp(
                        previous.RibbonU,
                        ribbonU,
                        interpolation));
            acceptedPreviousPose = interpolatedPose;
        }

        return segmentId;
    }

    void AppendRibbonSample(
        RibbonPose samplePose,
        float birthTime,
        int segmentId,
        float ribbonU)
    {
        Vector3 sampleBase = samplePose.Base;
        Vector3 sampleTip = samplePose.Tip;
        float pathDistance = 0f;
        if (ribbonSampleCount > 0)
        {
            TrailSample previous =
                GetRibbonSample(ribbonSampleCount - 1);
            birthTime =
                Mathf.Max(
                    birthTime,
                    previous.BirthTime + 0.00001f);
            if (previous.SegmentId == segmentId)
            {
                Vector3 previousCenter =
                    (previous.Base + previous.Tip) * 0.5f;
                Vector3 sampleCenter =
                    (sampleBase + sampleTip) * 0.5f;
                pathDistance =
                    previous.PathDistance +
                    Vector3.Distance(
                        previousCenter,
                        sampleCenter);
            }
        }

        if (ribbonSampleCount ==
            ribbonSamples.Length)
        {
            ribbonSampleStart =
                (ribbonSampleStart + 1) %
                ribbonSamples.Length;
            ribbonSampleCount--;
        }

        int writeIndex =
            (ribbonSampleStart + ribbonSampleCount) %
            ribbonSamples.Length;
        ribbonSamples[writeIndex] =
            new TrailSample
            {
                Pose = samplePose,
                Base = sampleBase,
                Tip = sampleTip,
                BirthTime = birthTime,
                PathDistance = pathDistance,
                RibbonU = Mathf.Clamp01(ribbonU),
                SegmentId = segmentId
            };
        ribbonSampleCount++;
        ribbonSampleSerial++;
    }

    void UpdateRibbonMesh(float currentTime)
    {
        if (ribbonMesh == null ||
            ribbonMeshRenderer == null)
        {
            return;
        }

        PruneExpiredRibbonSamples(currentTime);
        if (ribbonSampleCount < 2)
        {
            ClearRibbonGeometry();
            return;
        }

        int row = 0;
        int triangleIndex = 0;
        int segmentStart = 0;
        while (segmentStart < ribbonSampleCount)
        {
            int segmentId =
                GetRibbonSample(segmentStart).SegmentId;
            int segmentEnd = segmentStart;
            while (segmentEnd + 1 < ribbonSampleCount &&
                   GetRibbonSample(segmentEnd + 1).SegmentId ==
                   segmentId)
            {
                segmentEnd++;
            }

            if (segmentEnd > segmentStart)
            {
                int firstSegmentRow = row;
                for (int sampleIndex = segmentStart;
                     sampleIndex < segmentEnd;
                     sampleIndex++)
                {
                    TrailSample before =
                        GetRibbonSample(
                            Mathf.Max(
                                sampleIndex - 1,
                                segmentStart));
                    TrailSample from =
                        GetRibbonSample(sampleIndex);
                    TrailSample to =
                        GetRibbonSample(sampleIndex + 1);
                    TrailSample after =
                        GetRibbonSample(
                            Mathf.Min(
                                sampleIndex + 2,
                                segmentEnd));
                    for (int step = 0;
                         step < RibbonTessellation;
                         step++)
                    {
                        float interpolation =
                            step /
                            (float)RibbonTessellation;
                        WriteRibbonRow(
                            row++,
                            before,
                            from,
                            to,
                            after,
                            interpolation,
                            currentTime);
                    }
                }

                TrailSample lastSample =
                    GetRibbonSample(segmentEnd);
                WriteRibbonRow(
                    row++,
                    lastSample,
                    lastSample,
                    lastSample,
                    lastSample,
                    0f,
                    currentTime);

                for (int rowIndex = firstSegmentRow;
                     rowIndex < row - 1;
                     rowIndex++)
                {
                    int vertex = rowIndex * 2;
                    ribbonIndices[triangleIndex++] = vertex;
                    ribbonIndices[triangleIndex++] = vertex + 2;
                    ribbonIndices[triangleIndex++] = vertex + 1;
                    ribbonIndices[triangleIndex++] = vertex + 1;
                    ribbonIndices[triangleIndex++] = vertex + 2;
                    ribbonIndices[triangleIndex++] = vertex + 3;
                }
            }

            segmentStart = segmentEnd + 1;
        }

        if (triangleIndex == 0)
        {
            ClearRibbonGeometry();
            return;
        }

        ribbonVertexCount = row * 2;
        ribbonIndexCount = triangleIndex;
        MeshUpdateFlags updateFlags =
            MeshUpdateFlags.DontRecalculateBounds |
            MeshUpdateFlags.DontValidateIndices |
            MeshUpdateFlags.DontNotifyMeshUsers;
        ribbonMesh.Clear(false);
        ribbonMesh.SetVertices(
            ribbonVertices,
            0,
            ribbonVertexCount,
            updateFlags);
        ribbonMesh.SetUVs(
            0,
            ribbonUvs,
            0,
            ribbonVertexCount,
            updateFlags);
        ribbonMesh.SetUVs(
            1,
            ribbonAgeUvs,
            0,
            ribbonVertexCount,
            updateFlags);
        ribbonMesh.SetColors(
            ribbonColors,
            0,
            ribbonVertexCount,
            updateFlags);
        ribbonMesh.SetIndices(
            ribbonIndices,
            0,
            ribbonIndexCount,
            MeshTopology.Triangles,
            0,
            false);
        ribbonMesh.RecalculateBounds();
        ribbonMeshRenderer.enabled =
            ribbonMesh.bounds.size.sqrMagnitude > 0.000001f;
    }

    void WriteRibbonRow(
        int row,
        TrailSample before,
        TrailSample from,
        TrailSample to,
        TrailSample after,
        float interpolation,
        float currentTime)
    {
        Vector3 curvedBase =
            CatmullRom(
                before.Base,
                from.Base,
                to.Base,
                after.Base,
                interpolation);
        Vector3 curvedTip =
            CatmullRom(
                before.Tip,
                from.Tip,
                to.Tip,
                after.Tip,
                interpolation);
        Vector3 worldCenter =
            (curvedBase + curvedTip) * 0.5f;
        Vector3 ribbonDirection =
            (curvedTip - curvedBase).normalized;
        if (ribbonDirection.sqrMagnitude < 0.99f)
        {
            ribbonDirection =
                (from.Tip - from.Base).normalized;
        }
        float birthTime =
            Mathf.Lerp(
                from.BirthTime,
                to.BirthTime,
                interpolation);
        float normalizedAge =
            Mathf.Clamp01(
                (currentTime - birthTime) /
                Mathf.Max(ribbonTrailLifetime, 0.02f));
        float shrinkInterpolation =
            Mathf.InverseLerp(
                ribbonWidthShrinkStartNormalizedAge,
                1f,
                normalizedAge);
        float smoothShrink =
            shrinkInterpolation *
            shrinkInterpolation *
            (3f - 2f * shrinkInterpolation);
        float halfWidth =
            0.5f *
            Mathf.Max(
                1f - smoothShrink,
                MinimumVisibleRibbonWidthScale);
        Vector3 worldBase =
            worldCenter -
            ribbonDirection * halfWidth;
        Vector3 worldTip =
            worldCenter +
            ribbonDirection * halfWidth;
        int vertex = row * 2;
        ribbonVertices[vertex] =
            runtimeRoot.InverseTransformPoint(worldBase);
        ribbonVertices[vertex + 1] =
            runtimeRoot.InverseTransformPoint(worldTip);
        float ribbonU =
            Mathf.Clamp01(
                Mathf.Lerp(
                    from.RibbonU,
                    to.RibbonU,
                    interpolation));
        ribbonUvs[vertex] =
            new Vector2(ribbonU, 0f);
        ribbonUvs[vertex + 1] =
            new Vector2(ribbonU, 1f);
        ribbonAgeUvs[vertex] =
            new Vector2(normalizedAge, 0f);
        ribbonAgeUvs[vertex + 1] =
            new Vector2(normalizedAge, 1f);
        Color32 color =
            new(
                255,
                255,
                255,
                255);
        ribbonColors[vertex] = color;
        ribbonColors[vertex + 1] = color;
    }

    static Vector3 CatmullRom(
        Vector3 before,
        Vector3 from,
        Vector3 to,
        Vector3 after,
        float interpolation)
    {
        float squared =
            interpolation * interpolation;
        float cubed =
            squared * interpolation;
        return 0.5f *
            (2f * from +
             (-before + to) * interpolation +
             (2f * before -
              5f * from +
              4f * to -
              after) * squared +
             (-before +
              3f * from -
              3f * to +
              after) * cubed);
    }

    void PruneExpiredRibbonSamples(float currentTime)
    {
        if (ribbonSamples == null)
            return;

        float lifetime =
            Mathf.Max(ribbonTrailLifetime, 0.02f);
        while (ribbonSampleCount > 0)
        {
            TrailSample oldest =
                GetRibbonSample(0);
            if (currentTime - oldest.BirthTime <
                lifetime)
            {
                break;
            }

            ribbonSampleStart =
                (ribbonSampleStart + 1) %
                ribbonSamples.Length;
            ribbonSampleCount--;
        }
    }

    TrailSample GetRibbonSample(int logicalIndex)
    {
        return ribbonSamples[
            (ribbonSampleStart + logicalIndex) %
            ribbonSamples.Length];
    }

    void ClearRibbonSamples()
    {
        ribbonSampleStart = 0;
        ribbonSampleCount = 0;
        ribbonSampleSerial = 0;
        ClearRibbonGeometry();
    }

    void ClearRibbonGeometry()
    {
        bool alreadyEmpty =
            ribbonVertexCount == 0 &&
            ribbonIndexCount == 0 &&
            (ribbonMesh == null ||
             ribbonMesh.vertexCount == 0) &&
            (ribbonMeshRenderer == null ||
             !ribbonMeshRenderer.enabled);
        if (alreadyEmpty)
            return;

        ribbonVertexCount = 0;
        ribbonIndexCount = 0;
        if (ribbonMesh != null)
            ribbonMesh.Clear(false);
        if (ribbonMeshRenderer != null)
            ribbonMeshRenderer.enabled = false;
    }

    static bool IsFinite(Vector3 value)
    {
        return IsFinite(value.x) &&
               IsFinite(value.y) &&
               IsFinite(value.z);
    }

    static bool IsFinite(Quaternion value)
    {
        float squaredMagnitude =
            value.x * value.x +
            value.y * value.y +
            value.z * value.z +
            value.w * value.w;
        return IsFinite(value.x) &&
               IsFinite(value.y) &&
               IsFinite(value.z) &&
               IsFinite(value.w) &&
               squaredMagnitude > 0.000001f;
    }

    static bool IsFinite(float value)
    {
        return !float.IsNaN(value) &&
               !float.IsInfinity(value);
    }

    ParticleSystem CreateParticleSystem(string objectName)
    {
        GameObject systemObject = new(objectName);
        systemObject.hideFlags = HideFlags.DontSave;
        systemObject.transform.SetParent(runtimeRoot, false);
        ParticleSystem system =
            systemObject.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = system.main;
        main.playOnAwake = false;
        main.simulationSpace =
            ParticleSystemSimulationSpace.World;
        main.scalingMode =
            ParticleSystemScalingMode.Hierarchy;
        main.stopAction =
            ParticleSystemStopAction.None;
        main.cullingMode =
            ParticleSystemCullingMode.AlwaysSimulate;
        system.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);
        return system;
    }

    static void ConfigureUniformStartSize(
        ParticleSystem.MainModule main,
        float minimum,
        float maximum)
    {
        main.startSize3D = false;
        main.startSize =
            new ParticleSystem.MinMaxCurve(
                minimum,
                maximum);
    }

    static void ConfigureNonUniformStartSize(
        ParticleSystem.MainModule main,
        float minimum,
        float maximum)
    {
        ParticleSystem.MinMaxCurve size =
            new(minimum, maximum);
        main.startSize3D = true;
        main.startSizeX = size;
        main.startSizeY = size;
        main.startSizeZ = size;
    }

    static void ConfigureSwordCylinder(
        ParticleSystem system)
    {
        ParticleSystem.ShapeModule shape = system.shape;
        shape.enabled = true;
        shape.shapeType =
            ParticleSystemShapeType.ConeVolume;
        shape.angle = 0f;
        shape.radius = 0.03f;
        shape.radiusThickness = 1f;
        shape.length = 1.2f;
        shape.randomDirectionAmount = 0f;
        shape.sphericalDirectionAmount = 1f;
    }

    static void ConfigurePointShape(
        ParticleSystem system)
    {
        ParticleSystem.ShapeModule shape = system.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.001f;
        shape.radiusThickness = 1f;
        shape.randomDirectionAmount = 0f;
        shape.sphericalDirectionAmount = 1f;
    }

    static void ConfigureNiagaraNoiseAndDrag(
        ParticleSystem system,
        float noiseStrength,
        float noiseFrequency,
        float minimumDrag,
        float maximumDrag)
    {
        ParticleSystem.NoiseModule noise = system.noise;
        noise.enabled = true;
        noise.quality = ParticleSystemNoiseQuality.Medium;
        noise.strength = noiseStrength;
        noise.frequency = noiseFrequency;
        noise.scrollSpeed = 1f;
        noise.damping = false;

        ParticleSystem.LimitVelocityOverLifetimeModule limit =
            system.limitVelocityOverLifetime;
        limit.enabled = true;
        limit.separateAxes = false;
        limit.limit = 1000f;
        limit.dampen = 0f;
        limit.drag =
            new ParticleSystem.MinMaxCurve(
                minimumDrag,
                maximumDrag);
        limit.multiplyDragByParticleSize = false;
        limit.multiplyDragByParticleVelocity = false;
    }

    static void ConfigureNormalizedAgeColor(
        ParticleSystem system)
    {
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(
                    Color.white,
                    0f),
                new GradientColorKey(
                    Color.white,
                    1f)
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(1f, 1f)
            });
        ParticleSystem.ColorOverLifetimeModule color =
            system.colorOverLifetime;
        color.enabled = true;
        color.color =
            new ParticleSystem.MinMaxGradient(gradient);
    }

    static void ConfigureSparkSize(
        ParticleSystem system)
    {
        ParticleSystem.SizeOverLifetimeModule size =
            system.sizeOverLifetime;
        size.enabled = true;
        size.separateAxes = true;
        size.x =
            new ParticleSystem.MinMaxCurve(
                1f,
                AnimationCurve.Linear(
                    0f,
                    1f,
                    1f,
                    0.5f));
        size.y =
            new ParticleSystem.MinMaxCurve(
                1f,
                new AnimationCurve(
                    new Keyframe(0f, 11f),
                    new Keyframe(0.2684449f, 3f),
                    new Keyframe(1f, 0f)));
        size.z =
            new ParticleSystem.MinMaxCurve(1f);
    }

    static void ConfigureParticleRenderer(
        ParticleSystem system,
        Material material,
        int sortingOrder,
        bool velocityAligned)
    {
        ParticleSystemRenderer renderer =
            system.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode =
            ParticleSystemRenderMode.Billboard;
        renderer.alignment =
            velocityAligned
                ? ParticleSystemRenderSpace.Velocity
                : ParticleSystemRenderSpace.View;
        renderer.sharedMaterial = material;
        renderer.sortingOrder = sortingOrder;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
    }

    static Material CreateMaterial(
        Shader shader,
        string materialName,
        Color color,
        float intensity,
        BlendMode sourceBlend,
        BlendMode destinationBlend,
        Texture mainTexture,
        Texture secondaryTexture,
        Texture noiseTexture,
        Texture colorCurveLut,
        float radialMask)
    {
        Material material = new(shader)
        {
            name = materialName,
            hideFlags = HideFlags.DontSave,
            renderQueue = (int)RenderQueue.Transparent,
            enableInstancing = true
        };
        material.SetColor("_Color", color);
        material.SetFloat("_Intensity", intensity);
        material.SetFloat("_SrcBlend", (float)sourceBlend);
        material.SetFloat("_DstBlend", (float)destinationBlend);
        material.SetFloat("_SecondaryStrength", 0.42f);
        material.SetFloat("_NoiseStrength", 0.38f);
        material.SetFloat("_NoiseTiling", 2.2f);
        material.SetVector(
            "_NoiseScroll",
            new Vector4(0.38f, -0.17f, 0f, 0f));
        material.SetFloat("_EdgePower", 0.4f);
        material.SetFloat("_MeshRibbon", 0f);
        material.SetFloat(
            "_RadialMask",
            Mathf.Clamp01(radialMask));
        material.SetTexture(
            "_MainTex",
            mainTexture != null
                ? mainTexture
                : Texture2D.whiteTexture);
        material.SetTexture(
            "_SecondaryTex",
            secondaryTexture != null
                ? secondaryTexture
                : Texture2D.whiteTexture);
        material.SetTexture(
            "_NoiseTex",
            noiseTexture != null
                ? noiseTexture
                : Texture2D.grayTexture);
        material.SetTexture(
            "_ColorCurveLut",
            colorCurveLut != null
                ? colorCurveLut
                : Texture2D.blackTexture);
        return material;
    }

    static Material CreateGlowMaterial(
        Shader shader,
        Texture distortionTexture,
        Texture smokeTexture,
        Texture detailTexture,
        string materialName)
    {
        Material material = new(shader)
        {
            name = materialName,
            hideFlags = HideFlags.DontSave,
            renderQueue = (int)RenderQueue.AlphaTest,
            enableInstancing = true
        };
        material.SetTexture(
            "_DistortionTex",
            distortionTexture != null
                ? distortionTexture
                : Texture2D.grayTexture);
        material.SetTexture(
            "_SmokeTex",
            smokeTexture != null
                ? smokeTexture
                : Texture2D.whiteTexture);
        material.SetTexture(
            "_DetailTex",
            detailTexture != null
                ? detailTexture
                : Texture2D.whiteTexture);
        return material;
    }

    static Material CreateSparkMaterial(
        Shader shader,
        Texture sparkTexture,
        Texture noiseTexture,
        Texture detailTexture)
    {
        Material material = new(shader)
        {
            name = "MI_spark_Runtime",
            hideFlags = HideFlags.DontSave,
            renderQueue = (int)RenderQueue.AlphaTest,
            enableInstancing = true
        };
        material.SetTexture(
            "_MainTex",
            sparkTexture != null
                ? sparkTexture
                : Texture2D.whiteTexture);
        material.SetTexture(
            "_NoiseTex",
            noiseTexture != null
                ? noiseTexture
                : Texture2D.grayTexture);
        material.SetTexture(
            "_DetailTex",
            detailTexture != null
                ? detailTexture
                : Texture2D.whiteTexture);
        material.SetColor(
            "_SparkColor",
            new Color(
                30331.626f,
                0f,
                202.21084f,
                1f));
        return material;
    }

    static Texture2D LoadTexture(string textureName)
    {
        return Resources.Load<Texture2D>(
            TextureResourceRoot + textureName);
    }

    static void UpdateParticleSystemPose(
        ParticleSystem system,
        Vector3 worldPosition,
        Quaternion worldRotation)
    {
        if (system == null)
            return;

        system.transform.SetPositionAndRotation(
            worldPosition,
            worldRotation);
        system.transform.localScale = Vector3.one;
    }

    static void SetSystemEmission(
        ParticleSystem system,
        bool shouldEmit)
    {
        if (system == null)
            return;

        if (shouldEmit)
            PlaySystem(system);
        else
            StopEmitting(system);
    }

    static void PlaySystem(ParticleSystem system)
    {
        if (system == null || system.isEmitting)
            return;

        system.Play(true);
    }

    static void StopEmitting(ParticleSystem system)
    {
        if (system == null || system.isStopped)
            return;

        system.Stop(
            true,
            ParticleSystemStopBehavior.StopEmitting);
    }

    void DestroyRuntimeObjects()
    {
        runtimeReady = false;
        wasAttacking = false;
        swordAuraEmitting = false;
        slashTrailEmitting = false;
        activeSlashWindowIndex = -1;
        activeRibbonSegmentId = -1;
        ribbonSegmentSerial = 0;
        ribbonSampleAccumulator = 0f;
        maximumAcceptedRibbonSampleStep = 0f;
        maximumAcceptedRibbonAngularStep = 0f;
        maximumAdaptiveArcChordDeviation = 0f;
        ribbonContinuityBreakCount = 0;
        ribbonAdaptiveSubdivisionCount = 0;
        ribbonArcInterpolatedSubdivisionCount = 0;
        swordEmber = null;
        swordSpark = null;
        slashEmber = null;
        Mesh meshToDestroy = ribbonMesh;
        ribbonMesh = null;
        ribbonMeshFilter = null;
        ribbonMeshRenderer = null;
        ribbonSamples = null;
        ribbonVertices = null;
        ribbonUvs = null;
        ribbonAgeUvs = null;
        ribbonColors = null;
        ribbonIndices = null;
        ribbonSampleStart = 0;
        ribbonSampleCount = 0;
        ribbonVertexCount = 0;
        ribbonIndexCount = 0;

        if (runtimeRoot != null)
        {
            DestroyRuntimeObject(runtimeRoot.gameObject);
            runtimeRoot = null;
        }

        DestroyRuntimeObject(meshToDestroy);
        DestroyRuntimeObject(ribbonMaterial);
        DestroyRuntimeObject(emberMaterial);
        DestroyRuntimeObject(sparkMaterial);
        ribbonMaterial = null;
        emberMaterial = null;
        sparkMaterial = null;
    }

    static void DestroyRuntimeObject(Object target)
    {
        if (target == null)
            return;

        if (Application.isPlaying)
            Destroy(target);
        else
            DestroyImmediate(target);
    }
}
