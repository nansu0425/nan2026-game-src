using UnityEngine;
using UnityEngine.Rendering;

public interface IWeaponSweepSegmentSource
{
    bool TryGetWeaponSweepSegment(
        out Vector3 segmentBase,
        out Vector3 segmentTip);
}

[DisallowMultipleComponent]
[DefaultExecutionOrder(500)]
public sealed class DarkKnightDarkSlashVfx : MonoBehaviour
{
    const string ShaderResourcePath =
        "VFX/SlashTrail/Dark/DarkSlashTrail";
    const string DefaultTextureResourceRoot =
        "VFX/SlashTrail/Dark/Textures/";
    const string DefaultRuntimeEffectName = "DarkSwordVFX";
    const string DefaultRuntimeMaterialName =
        "MI_SlashTrail_Dark_Runtime";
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

    [Header("AS_HK_Combo5 right-click normalized slash window")]
    [SerializeField] bool enableSecondaryAttackRibbon = true;
    [SerializeField, Min(0)] int qAttackIndex = 1;
    [SerializeField, Range(0f, 0.99f)]
    float qSlashStartNormalized = 28f / 70f;
    [SerializeField, Range(0.01f, 1f)]
    float qSlashEndNormalized = 46f / 70f;

    [Header("Dark Knight sword")]
    [SerializeField] string swordObjectName = "DarkKnightSword";
    [SerializeField] Vector3 ribbonBaseLocalPosition =
        new(0f, 0f, 0.2f);
    [SerializeField] Vector3 ribbonTipLocalPosition =
        new(0f, 0f, 1.2f);
    [SerializeField, Min(1f)] float primaryRibbonTipScale = 2f;
    [SerializeField, Min(1f)] float qRibbonTipScale = 3f;
    [SerializeField] bool matchCombatSweepSegment;
    [SerializeField] bool reverseSecondPrimarySlashDirection;

    [Header("Runtime resources")]
    [SerializeField] string textureResourceRoot =
        DefaultTextureResourceRoot;
    [SerializeField] bool useRibbonTextureColor;
    [SerializeField, ColorUsage(true, true)] Color ribbonTint = Color.white;
    [SerializeField, Range(0f, 8f)] float ribbonEmissionIntensity = 1f;
    [SerializeField] string runtimeEffectName =
        DefaultRuntimeEffectName;
    [SerializeField] string runtimeMaterialName =
        DefaultRuntimeMaterialName;

    [Header("WebGL trail budget")]
    [SerializeField, Min(0.005f)] float ribbonSampleInterval =
        1f / 50f;
    [SerializeField, Min(0.02f)] float ribbonTrailLifetime = 0.33f;
    [SerializeField, Range(0.001f, 0.1f)]
    float qRibbonSampleIntervalNormalized = 0.02f / (70f / 30f);
    [SerializeField, Range(0.01f, 1f)]
    float qRibbonTrailLifetimeNormalized = 0.33f / (70f / 30f);
    [SerializeField, Range(8, 64)] int maximumRibbonParticles = 40;

    [Header("Ribbon lifetime shape")]
    [SerializeField, Range(0f, 0.95f)]
    float ribbonWidthShrinkStartNormalizedAge = 0.1f;

    MannyMarkerSyncedLocomotion attackSource;
    IWeaponSweepSegmentSource combatSweepSource;
    Transform sword;
    Transform runtimeRoot;
    Mesh ribbonMesh;
    MeshFilter ribbonMeshFilter;
    MeshRenderer ribbonMeshRenderer;
    Material ribbonMaterial;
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
    bool reversedSecondPrimarySlashEndpoints;
    float activeRibbonSampleInterval = 1f / 50f;
    float activeRibbonTrailLifetime = 0.33f;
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
        public float Lifetime;
        public float PathDistance;
        public float RibbonU;
        public int SegmentId;
    }

    public bool IsRuntimeReady => runtimeReady;
    public bool EmitsSlashTrailForFullPrimaryAttack => false;
    public bool IsEffectActive =>
        attackSource != null &&
        attackSource.IsAttacking &&
        (attackSource.CurrentAttackIndex == primaryAttackIndex ||
         (enableSecondaryAttackRibbon &&
          attackSource.CurrentAttackIndex == qAttackIndex));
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
            ? attackSource.CurrentAttackSourceTime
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
    public int PrimaryAttackIndex => primaryAttackIndex;
    public bool SecondaryAttackRibbonEnabled =>
        enableSecondaryAttackRibbon;
    public int QAttackIndex => qAttackIndex;
    public float QSlashStartNormalized =>
        qSlashStartNormalized;
    public float QSlashEndNormalized =>
        qSlashEndNormalized;
    public int ActiveRibbonSampleCount => ribbonSampleCount;
    public int ActiveRibbonParticleCount => ribbonSampleCount;
    public int ActiveRibbonVertexCount => ribbonVertexCount;
    public int ActiveRibbonTriangleCount => ribbonIndexCount / 3;
    public int RibbonSampleSerial => ribbonSampleSerial;
    public int ActiveSlashWindowIndex => activeSlashWindowIndex;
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
    public float QRibbonSampleIntervalNormalized =>
        qRibbonSampleIntervalNormalized;
    public float QRibbonTrailLifetimeNormalized =>
        qRibbonTrailLifetimeNormalized;
    public Mesh RibbonMesh => ribbonMesh;
    public MeshRenderer RibbonMeshRenderer => ribbonMeshRenderer;
    public Transform SwordTransform => sword;
    public string WeaponObjectName => swordObjectName;
    public string TextureResourceRoot => textureResourceRoot;
    public bool UsesRibbonTextureColor => useRibbonTextureColor;
    public Color RibbonTint => ribbonTint;
    public float RibbonEmissionIntensity => ribbonEmissionIntensity;
    public float RibbonTrailLifetime => ribbonTrailLifetime;
    public Vector3 RibbonBaseLocalPosition => ribbonBaseLocalPosition;
    public Vector3 RibbonTipLocalPosition => ribbonTipLocalPosition;
    public float PrimaryRibbonTipScale => primaryRibbonTipScale;
    public bool MatchesCombatSweepSegment => matchCombatSweepSegment;
    public bool ReversesSecondPrimarySlashDirection =>
        reverseSecondPrimarySlashDirection;
    public float CurrentRibbonSpan => Vector3.Distance(
        ribbonBaseWorldPosition,
        ribbonTipWorldPosition);
    public bool ReversedSecondPrimarySlashEndpoints =>
        reversedSecondPrimarySlashEndpoints;

    /// <summary>
    /// Samples one of the newest rendered ribbon sections along its UV-top
    /// edge. This uses the stored ribbon samples after any per-attack endpoint
    /// reversal, so callers follow the same edge that the mesh renders.
    /// </summary>
    public bool TrySampleRecentRibbonTopEdge(
        int segmentOffsetFromNewest,
        float interpolation,
        float normalizedInsetFromTopEdge,
        out Vector3 worldPosition,
        out Vector3 worldTrajectory)
    {
        worldPosition = Vector3.zero;
        worldTrajectory = Vector3.zero;
        if (ribbonSamples == null ||
            ribbonSampleCount < 2 ||
            segmentOffsetFromNewest < 0)
        {
            return false;
        }

        int toIndex =
            ribbonSampleCount - 1 - segmentOffsetFromNewest;
        int fromIndex = toIndex - 1;
        if (fromIndex < 0 || toIndex >= ribbonSampleCount)
            return false;

        TrailSample from = GetRibbonSample(fromIndex);
        TrailSample to = GetRibbonSample(toIndex);
        if (from.SegmentId != to.SegmentId)
            return false;

        TrailSample before = from;
        if (fromIndex > 0)
        {
            TrailSample candidate = GetRibbonSample(fromIndex - 1);
            if (candidate.SegmentId == from.SegmentId)
                before = candidate;
        }

        TrailSample after = to;
        if (toIndex + 1 < ribbonSampleCount)
        {
            TrailSample candidate = GetRibbonSample(toIndex + 1);
            if (candidate.SegmentId == to.SegmentId)
                after = candidate;
        }

        float sampleInterpolation = Mathf.Clamp01(interpolation);
        worldPosition = EvaluateRibbonTopEdge(
            before,
            from,
            to,
            after,
            sampleInterpolation,
            normalizedInsetFromTopEdge,
            Time.time);
        const float TangentSampleStep = 1f / RibbonTessellation;
        float tangentStart = Mathf.Max(
            0f,
            sampleInterpolation - TangentSampleStep);
        float tangentEnd = Mathf.Min(
            1f,
            sampleInterpolation + TangentSampleStep);
        Vector3 startPoint = EvaluateRibbonTopEdge(
            before,
            from,
            to,
            after,
            tangentStart,
            normalizedInsetFromTopEdge,
            Time.time);
        Vector3 endPoint = EvaluateRibbonTopEdge(
            before,
            from,
            to,
            after,
            tangentEnd,
            normalizedInsetFromTopEdge,
            Time.time);
        worldTrajectory = endPoint - startPoint;
        if (worldTrajectory.sqrMagnitude <= 0.000001f)
        {
            Vector3 fromPoint = EvaluateRibbonTopEdge(
                from,
                from,
                from,
                from,
                0f,
                normalizedInsetFromTopEdge,
                Time.time);
            Vector3 toPoint = EvaluateRibbonTopEdge(
                to,
                to,
                to,
                to,
                0f,
                normalizedInsetFromTopEdge,
                Time.time);
            worldTrajectory = toPoint - fromPoint;
        }

        return IsFinite(worldPosition) &&
               IsFinite(worldTrajectory) &&
               worldTrajectory.sqrMagnitude > 0.000001f;
    }

    public void SetRibbonTint(Color tint)
    {
        ribbonTint = tint;
        if (ribbonMaterial != null)
            ribbonMaterial.SetColor("_Color", ribbonTint);
    }

    public void ConfigurePrimaryAttackRibbon(
        string weaponName,
        string textureRoot,
        string effectName,
        string materialName,
        float frameRate,
        Vector2Int firstSlashFrames,
        Vector2Int secondSlashFrames,
        Vector3 ribbonBase,
        Vector3 ribbonTip,
        float ribbonTipScale,
        bool useTextureColor,
        float emissionIntensity,
        float trailLifetime,
        bool matchCombatSweep,
        bool reverseSecondSlashDirection)
    {
        swordObjectName = string.IsNullOrWhiteSpace(weaponName)
            ? "DarkKnightSword"
            : weaponName;
        textureResourceRoot =
            NormalizeTextureResourceRoot(textureRoot);
        runtimeEffectName = NormalizeRuntimeName(
            effectName,
            DefaultRuntimeEffectName);
        runtimeMaterialName = NormalizeRuntimeName(
            materialName,
            DefaultRuntimeMaterialName);
        primaryAttackIndex = 0;
        enableSecondaryAttackRibbon = false;
        primaryAttackFrameRate = Mathf.Max(1f, frameRate);
        firstSlashStartFrame = Mathf.Max(0, firstSlashFrames.x);
        firstSlashEndFrame = Mathf.Max(
            firstSlashStartFrame + 1,
            firstSlashFrames.y);
        secondSlashStartFrame = Mathf.Max(
            firstSlashEndFrame + 1,
            secondSlashFrames.x);
        secondSlashEndFrame = Mathf.Max(
            secondSlashStartFrame + 1,
            secondSlashFrames.y);
        ribbonBaseLocalPosition = ribbonBase;
        ribbonTipLocalPosition = ribbonTip;
        primaryRibbonTipScale = Mathf.Max(1f, ribbonTipScale);
        useRibbonTextureColor = useTextureColor;
        ribbonEmissionIntensity = Mathf.Clamp(emissionIntensity, 0f, 8f);
        ribbonTrailLifetime = Mathf.Max(0.02f, trailLifetime);
        matchCombatSweepSegment = matchCombatSweep;
        reverseSecondPrimarySlashDirection =
            reverseSecondSlashDirection;
        sword = null;
        combatSweepSource = null;

        if (!Application.isPlaying)
            return;

        DestroyRuntimeObjects();
        ResolveDependencies();
        EnsureRuntimeObjects();
    }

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
        bool primaryAttack =
            attacking && attackIndex == primaryAttackIndex;
        bool qAttack =
            attacking &&
            enableSecondaryAttackRibbon &&
            attackIndex == qAttackIndex;
        bool supportedAttack =
            primaryAttack || qAttack;
        float normalizedTime =
            attackSource.AttackNormalizedTime;
        float attackElapsedTime = attackSource.CurrentAttackSourceTime;
        bool attackRestarted =
            supportedAttack &&
            (!wasAttacking ||
             attackIndex != previousAttackIndex ||
             normalizedTime + 0.001f <
             previousAttackNormalizedTime);

        if (attackRestarted)
        {
            BeginAttack(attackIndex);
            previousAttackElapsedTime = 0f;
        }

        if (supportedAttack)
        {
            float frameStartTime =
                Mathf.Min(
                    previousAttackElapsedTime,
                    attackElapsedTime);
            if (primaryAttack)
            {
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
            }
            else
            {
                ProcessSlashWindow(
                    2,
                    QSlashStartTime,
                    QSlashEndTime,
                    frameStartTime,
                    attackElapsedTime);
            }

            if (!IsInsideSlashWindow(attackIndex, attackElapsedTime))
            {
                activeSlashWindowIndex = -1;
                activeRibbonSegmentId = -1;
                SetSlashTrailEmitting(false);
            }
        }
        else
        {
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
        qAttackIndex = Mathf.Max(0, qAttackIndex);
        qSlashStartNormalized =
            Mathf.Clamp(
                qSlashStartNormalized,
                0f,
                0.99f);
        qSlashEndNormalized =
            Mathf.Clamp(
                qSlashEndNormalized,
                qSlashStartNormalized + 0.001f,
                1f);
        qRibbonSampleIntervalNormalized =
            Mathf.Clamp(
                qRibbonSampleIntervalNormalized,
                0.001f,
                0.1f);
        qRibbonTrailLifetimeNormalized =
            Mathf.Clamp(
                qRibbonTrailLifetimeNormalized,
                0.01f,
                1f);
        primaryRibbonTipScale = Mathf.Max(1f, primaryRibbonTipScale);
        qRibbonTipScale = Mathf.Max(1f, qRibbonTipScale);
        ribbonEmissionIntensity = Mathf.Clamp(
            ribbonEmissionIntensity,
            0f,
            8f);
        textureResourceRoot =
            NormalizeTextureResourceRoot(textureResourceRoot);
        runtimeEffectName = NormalizeRuntimeName(
            runtimeEffectName,
            DefaultRuntimeEffectName);
        runtimeMaterialName = NormalizeRuntimeName(
            runtimeMaterialName,
            DefaultRuntimeMaterialName);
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

        if (matchCombatSweepSegment && combatSweepSource == null)
        {
            MonoBehaviour[] components = GetComponents<MonoBehaviour>();
            foreach (MonoBehaviour component in components)
            {
                if (component is IWeaponSweepSegmentSource source)
                {
                    combatSweepSource = source;
                    break;
                }
            }
        }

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

        textureResourceRoot =
            NormalizeTextureResourceRoot(textureResourceRoot);
        runtimeEffectName = NormalizeRuntimeName(
            runtimeEffectName,
            DefaultRuntimeEffectName);
        runtimeMaterialName = NormalizeRuntimeName(
            runtimeMaterialName,
            DefaultRuntimeMaterialName);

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
        Texture2D ribbonTexture =
            LoadTexture("T_slash_Ribbon");
        Texture2D ribbonDetailTexture =
            LoadTexture("T_slash_Ribbon_01");
        Texture2D noiseTexture =
            LoadTexture("T_tiled_subsD");
        Texture2D colorCurveLut =
            LoadTexture("CC_DarkSlash_LUT");

        ribbonMaterial = CreateMaterial(
            shader,
            runtimeMaterialName,
            ribbonTint,
            ribbonEmissionIntensity,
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
        ribbonMaterial.SetFloat(
            "_UseRibbonTextureColor",
            useRibbonTextureColor ? 1f : 0f);
        ribbonMaterial.renderQueue = 2950;
        ribbonMaterial.SetFloat("_SecondaryStrength", 0.62f);
        ribbonMaterial.SetFloat("_NoiseStrength", 0.18f);
        ribbonMaterial.SetFloat("_NoiseTiling", 1.35f);
        ribbonMaterial.SetVector(
            "_NoiseScroll",
            new Vector4(0.08f, -0.03f, 0f, 0f));
        ribbonMaterial.SetFloat("_EdgePower", 0.75f);

        GameObject rootObject =
            new(runtimeEffectName);
        rootObject.hideFlags = HideFlags.DontSave;
        runtimeRoot = rootObject.transform;
        runtimeRoot.SetParent(transform, false);

        CreateRibbonMesh();

        runtimeReady = true;
        UpdateBladePose();
        previousRibbonPose = currentRibbonPose;
        previousFrameRibbonPose = currentRibbonPose;
        previousOwnerPosition = transform.position;
        SetSlashTrailEmitting(false);
        UpdateRibbonMesh(Time.time);
    }

    void BeginAttack(int attackIndex)
    {
        float actionDuration =
            Mathf.Max(
                attackSource != null
                    ? attackSource.CurrentAttackDuration
                    : 0f,
                0.01f);
        if (attackIndex == qAttackIndex)
        {
            activeRibbonSampleInterval =
                qRibbonSampleIntervalNormalized * actionDuration;
            activeRibbonTrailLifetime =
                qRibbonTrailLifetimeNormalized * actionDuration;
        }
        else
        {
            activeRibbonSampleInterval = ribbonSampleInterval;
            activeRibbonTrailLifetime = ribbonTrailLifetime;
        }
        ribbonSampleAccumulator = 0f;
        lastSlashEmissionAttackTime = 0f;
        reversedSecondPrimarySlashEndpoints = false;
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

        slashTrailEmitting = false;
        ClearRibbonSamples();
        SetSlashTrailEmitting(false);
    }

    float FrameToAttackTime(int frame)
    {
        return Mathf.Max(frame, 0) /
               Mathf.Max(primaryAttackFrameRate, 1f);
    }

    float QSlashStartTime =>
        qSlashStartNormalized *
        Mathf.Max(
            attackSource != null
                ? attackSource.CurrentAttackSourceDuration
                : 0f,
            0.01f);
    float QSlashEndTime =>
        qSlashEndNormalized *
        Mathf.Max(
            attackSource != null
                ? attackSource.CurrentAttackSourceDuration
                : 0f,
            0.01f);
    bool IsInsideSlashWindow(int attackIndex, float attackTime)
    {
        if (attackIndex == qAttackIndex)
        {
            return attackTime >= QSlashStartTime &&
                   attackTime < QSlashEndTime;
        }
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
        bool reverseRibbonAcrossBlade =
            reverseSecondPrimarySlashDirection &&
            windowIndex == 1;
        if (reverseRibbonAcrossBlade)
        {
            ReverseRibbonPoseEndpoints(ref overlapStartPose);
            ReverseRibbonPoseEndpoints(ref overlapEndPose);
            reversedSecondPrimarySlashEndpoints = true;
        }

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

    static void ReverseRibbonPoseEndpoints(ref RibbonPose pose)
    {
        (pose.Base, pose.Tip) = (pose.Tip, pose.Base);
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
        bool matchedCombatSweep =
            matchCombatSweepSegment &&
            combatSweepSource != null &&
            combatSweepSource.TryGetWeaponSweepSegment(
                out ribbonBaseWorldPosition,
                out ribbonTipWorldPosition);
        if (!matchedCombatSweep)
        {
            Vector3 currentTipLocalPosition =
                GetCurrentRibbonTipLocalPosition();
            ribbonBaseWorldPosition =
                sword.TransformPoint(ribbonBaseLocalPosition);
            ribbonTipWorldPosition =
                sword.TransformPoint(currentTipLocalPosition);
        }

        currentRibbonPose =
            new RibbonPose
            {
                Pivot = sword.position,
                Rotation = sword.rotation,
                Scale = sword.lossyScale,
                Base = ribbonBaseWorldPosition,
                Tip = ribbonTipWorldPosition
            };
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
        if (matchCombatSweepSegment)
        {
            pose.Base = Vector3.Lerp(
                from.Base,
                to.Base,
                interpolation);
            pose.Tip = Vector3.Lerp(
                from.Tip,
                to.Tip,
                interpolation);
        }
        else
        {
            pose.Base =
                TransformRibbonPoint(
                    pose,
                    ribbonBaseLocalPosition);
            pose.Tip =
                TransformRibbonPoint(
                    pose,
                    GetCurrentRibbonTipLocalPosition());
        }
        return pose;
    }

    Vector3 GetCurrentRibbonTipLocalPosition()
    {
        bool qAttackActive =
            attackSource != null &&
            attackSource.IsAttacking &&
            enableSecondaryAttackRibbon &&
            attackSource.CurrentAttackIndex == qAttackIndex;
        if (qAttackActive)
            return ribbonTipLocalPosition * Mathf.Max(1f, qRibbonTipScale);

        bool primaryAttackActive =
            attackSource != null &&
            attackSource.IsAttacking &&
            attackSource.CurrentAttackIndex == primaryAttackIndex;
        return primaryAttackActive
            ? ribbonTipLocalPosition * Mathf.Max(1f, primaryRibbonTipScale)
            : ribbonTipLocalPosition;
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

    void SetSlashTrailEmitting(bool shouldEmit)
    {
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
            Mathf.Max(activeRibbonSampleInterval, 0.005f);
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
            name = runtimeEffectName + "_RuntimeMesh",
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
                previous.Lifetime =
                    Mathf.Max(
                        activeRibbonTrailLifetime,
                        0.02f);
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
                Lifetime =
                    Mathf.Max(
                        activeRibbonTrailLifetime,
                        0.02f),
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
                Mathf.Max(
                    Mathf.Lerp(
                        from.Lifetime,
                        to.Lifetime,
                        interpolation),
                    0.02f));
        float shrinkInterpolation =
            Mathf.InverseLerp(
                ribbonWidthShrinkStartNormalizedAge,
                1f,
                normalizedAge);
        float smoothShrink =
            shrinkInterpolation *
            shrinkInterpolation *
            (3f - 2f * shrinkInterpolation);
        float sourceHalfWidth = matchCombatSweepSegment
            ? Mathf.Max(
                Vector3.Distance(curvedBase, curvedTip) *
                0.5f *
                Mathf.Max(1f, primaryRibbonTipScale),
                0.0005f)
            : 0.5f;
        float halfWidth =
            sourceHalfWidth *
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

    Vector3 EvaluateRibbonTopEdge(
        TrailSample before,
        TrailSample from,
        TrailSample to,
        TrailSample after,
        float interpolation,
        float normalizedInsetFromTopEdge,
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
        Vector3 worldCenter = (curvedBase + curvedTip) * 0.5f;
        Vector3 ribbonDirection = (curvedTip - curvedBase).normalized;
        if (ribbonDirection.sqrMagnitude < 0.99f)
            ribbonDirection = (from.Tip - from.Base).normalized;

        float birthTime = Mathf.Lerp(
            from.BirthTime,
            to.BirthTime,
            interpolation);
        float lifetime = Mathf.Max(
            Mathf.Lerp(from.Lifetime, to.Lifetime, interpolation),
            0.02f);
        float normalizedAge = Mathf.Clamp01(
            (currentTime - birthTime) / lifetime);
        float shrinkInterpolation = Mathf.InverseLerp(
            ribbonWidthShrinkStartNormalizedAge,
            1f,
            normalizedAge);
        float smoothShrink =
            shrinkInterpolation *
            shrinkInterpolation *
            (3f - 2f * shrinkInterpolation);
        float sourceHalfWidth = matchCombatSweepSegment
            ? Mathf.Max(
                Vector3.Distance(curvedBase, curvedTip) *
                0.5f *
                Mathf.Max(1f, primaryRibbonTipScale),
                0.0005f)
            : 0.5f;
        float halfWidth = sourceHalfWidth * Mathf.Max(
            1f - smoothShrink,
            MinimumVisibleRibbonWidthScale);
        float edgeScale = 1f - Mathf.Clamp01(normalizedInsetFromTopEdge);
        return worldCenter + ribbonDirection * halfWidth * edgeScale;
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

        while (ribbonSampleCount > 0)
        {
            TrailSample oldest =
                GetRibbonSample(0);
            if (currentTime - oldest.BirthTime <
                Mathf.Max(oldest.Lifetime, 0.02f))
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

    Texture2D LoadTexture(string textureName)
    {
        return Resources.Load<Texture2D>(
            NormalizeTextureResourceRoot(textureResourceRoot) +
            textureName);
    }

    static string NormalizeTextureResourceRoot(string resourceRoot)
    {
        if (string.IsNullOrWhiteSpace(resourceRoot))
            return DefaultTextureResourceRoot;

        string normalized =
            resourceRoot.Replace('\\', '/').Trim('/');
        return normalized.Length > 0
            ? normalized + "/"
            : DefaultTextureResourceRoot;
    }

    static string NormalizeRuntimeName(
        string value,
        string fallback)
    {
        return string.IsNullOrWhiteSpace(value)
            ? fallback
            : value.Trim();
    }

    void DestroyRuntimeObjects()
    {
        runtimeReady = false;
        wasAttacking = false;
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
        ribbonMaterial = null;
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
