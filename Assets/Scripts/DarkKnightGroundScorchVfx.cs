using UnityEngine;
using UnityEngine.Rendering;

[DisallowMultipleComponent]
[DefaultExecutionOrder(520)]
public sealed class DarkKnightGroundScorchVfx : MonoBehaviour
{
    const int GroundLayer = 6;
    const string ShaderResourcePath =
        "VFX/GroundImpact/Dark/DarkGroundScorch";
    const string TextureResourceRoot =
        "VFX/GroundImpact/Dark/Textures/";
    const string MaskTextureName = "T_GroundImpact_Mask";
    const string NoiseTextureName = "T_GroundImpact_Noise";
    const float DependencyRetryInterval = 1f;
    const int MaximumRaycastHits = 12;

    static readonly int ProgressProperty =
        Shader.PropertyToID("_Progress");
    static readonly int HotFadeProperty =
        Shader.PropertyToID("_HotFade");
    static readonly int OpacityProperty =
        Shader.PropertyToID("_Opacity");
    static readonly int NoiseOffsetProperty =
        Shader.PropertyToID("_NoiseOffset");

    [Header("AS_HK_JumpAttack2 impact")]
    [SerializeField, Min(0)] int skillAttackIndex = 2;
    [SerializeField, Min(1f)] float skillFrameRate = 30f;
    [SerializeField, Min(0)] int impactFrame = 26;

    [Header("Forward ground footprint")]
    [SerializeField, Min(0.1f)] float forwardLength = 15f;
    [SerializeField, Min(0.05f)] float nearWidth = 0.35f;
    [SerializeField, Min(0.1f)] float farWidth = 8f;
    [SerializeField, Min(0f)] float startOffset = 0.15f;
    [SerializeField, Range(0.2f, 3f)] float widthExponent = 0.85f;
    [SerializeField, Range(3, 17)] int gridColumns = 9;
    [SerializeField, Range(3, 33)] int gridRows = 21;

    [Header("Ground projection")]
    [SerializeField] LayerMask groundLayers = 1 << GroundLayer;
    [SerializeField, Min(0.5f)] float raycastHeight = 5f;
    [SerializeField, Min(1f)] float raycastDistance = 12f;
    [SerializeField, Range(0f, 80f)] float maximumGroundSlope = 55f;
    [SerializeField, Min(0.05f)]
    float maximumTriangleHeightDelta = 0.7f;
    [SerializeField, Range(0.001f, 0.03f)]
    float surfaceOffset = 0.012f;

    [Header("Impact contact")]
    [SerializeField] string swordObjectName = "DarkKnightSword";
    [SerializeField] Vector3 bladeTipLocalPosition =
        new(0f, 0f, 1.14f);
    [SerializeField] bool centerImpactOnForwardAxis = true;
    [SerializeField, Min(0f)] float fallbackForwardOffset = 0.6f;

    [Header("Scorch lifetime")]
    [SerializeField, Min(0.05f)] float growthDuration = 0.4f;
    [SerializeField, Min(0f)] float hotHoldDuration = 0.2f;
    [SerializeField, Min(0f)] float scorchHoldDuration = 2.4f;
    [SerializeField, Min(0.05f)] float fadeDuration = 1f;
    [SerializeField, Range(1, 8)] int maximumActiveScorches = 4;

    [Header("Scorch material")]
    [SerializeField, ColorUsage(true, true)]
    Color hotColor = new(6f, 0.18f, 0.025f, 1f);
    [SerializeField] Color scorchColor =
        new(0.004f, 0.001f, 0.0005f, 1f);
    [SerializeField, Min(0f)] float emissionIntensity = 2.5f;
    [SerializeField, Range(0f, 1f)] float scorchOpacity = 0.5f;
    [SerializeField, Range(0f, 1f)] float crackOpacity = 0.9f;
    [SerializeField, Range(0.001f, 0.2f)]
    float revealSoftness = 0.045f;
    [SerializeField, Range(0f, 0.4f)] float revealJitter = 0.1f;
    [SerializeField, Range(0.01f, 0.4f)]
    float hotFrontWidth = 0.12f;
    [SerializeField, Min(0.1f)] float noiseTiling = 2.2f;

    MannyMarkerSyncedLocomotion attackSource;
    WebGLTestPlayerController playerController;
    Transform sword;
    Transform runtimeRoot;
    Material runtimeMaterial;
    ScorchInstance[] scorchInstances;
    readonly RaycastHit[] raycastHits =
        new RaycastHit[MaximumRaycastHits];
    float nextDependencyResolveTime;
    float previousAttackElapsedTime;
    float previousAttackNormalizedTime;
    int previousAttackIndex = -1;
    int spawnCount;
    int lastSpawnVertexCount;
    int lastSpawnTriangleCount;
    bool wasSkillAttacking;
    bool impactTriggered;
    bool runtimeReady;
    bool missingResourcesLogged;
    Vector3 lastSpawnPosition;
    Vector3 lastSpawnForward;
    Transform lastSpawnTransform;
    Mesh lastSpawnMesh;

    sealed class ScorchInstance
    {
        public GameObject GameObject;
        public Transform Transform;
        public Mesh Mesh;
        public MeshRenderer Renderer;
        public MaterialPropertyBlock Properties;
        public Vector3[] Vertices;
        public Vector3[] Normals;
        public Vector2[] Uvs;
        public float[] WorldHeights;
        public bool[] ValidVertices;
        public int[] Indices;
        public float SpawnTime;
        public Vector2 NoiseOffset;
        public bool Active;
    }

    public bool IsRuntimeReady => runtimeReady;
    public float ImpactTime =>
        Mathf.Max(impactFrame, 0) /
        Mathf.Max(skillFrameRate, 1f);
    public int SkillAttackIndex => skillAttackIndex;
    public int ImpactFrame => impactFrame;
    public float ForwardLength => forwardLength;
    public float FarWidth => farWidth;
    public int GroundLayerMask => groundLayers.value;
    public bool CentersImpactOnForwardAxis =>
        centerImpactOnForwardAxis;
    public int SpawnCount => spawnCount;
    public int ActiveScorchCount
    {
        get
        {
            if (scorchInstances == null)
                return 0;

            int activeCount = 0;
            foreach (ScorchInstance instance in scorchInstances)
            {
                if (instance != null && instance.Active)
                    activeCount++;
            }

            return activeCount;
        }
    }
    public Vector3 LastSpawnPosition => lastSpawnPosition;
    public Vector3 LastSpawnForward => lastSpawnForward;
    public Transform LastSpawnTransform => lastSpawnTransform;
    public Mesh LastSpawnMesh => lastSpawnMesh;
    public int LastSpawnVertexCount => lastSpawnVertexCount;
    public int LastSpawnTriangleCount => lastSpawnTriangleCount;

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
            if (Time.unscaledTime < nextDependencyResolveTime)
                return;

            nextDependencyResolveTime =
                Time.unscaledTime + DependencyRetryInterval;
            ResolveDependencies();
            EnsureRuntimeObjects();
        }

        if (!runtimeReady || attackSource == null)
            return;

        UpdateScorchInstances(Time.time);
        UpdateSkillImpactTrigger();
    }

    void OnDisable()
    {
        ResetAttackTracking();
        DestroyRuntimeObjects();
    }

    void OnDestroy()
    {
        DestroyRuntimeObjects();
    }

    void OnValidate()
    {
        skillAttackIndex = Mathf.Max(0, skillAttackIndex);
        skillFrameRate = Mathf.Max(1f, skillFrameRate);
        impactFrame = Mathf.Max(0, impactFrame);
        forwardLength = Mathf.Max(0.1f, forwardLength);
        nearWidth = Mathf.Max(0.05f, nearWidth);
        farWidth = Mathf.Max(nearWidth, farWidth);
        startOffset = Mathf.Clamp(startOffset, 0f, forwardLength);
        widthExponent = Mathf.Clamp(widthExponent, 0.2f, 3f);
        gridColumns = Mathf.Clamp(gridColumns, 3, 17);
        gridRows = Mathf.Clamp(gridRows, 3, 33);
        raycastHeight = Mathf.Max(0.5f, raycastHeight);
        raycastDistance = Mathf.Max(
            raycastHeight + 0.5f,
            raycastDistance);
        maximumGroundSlope =
            Mathf.Clamp(maximumGroundSlope, 0f, 80f);
        maximumTriangleHeightDelta =
            Mathf.Max(0.05f, maximumTriangleHeightDelta);
        surfaceOffset = Mathf.Clamp(surfaceOffset, 0.001f, 0.03f);
        fallbackForwardOffset = Mathf.Max(0f, fallbackForwardOffset);
        growthDuration = Mathf.Max(0.05f, growthDuration);
        hotHoldDuration = Mathf.Max(0f, hotHoldDuration);
        scorchHoldDuration = Mathf.Max(0f, scorchHoldDuration);
        fadeDuration = Mathf.Max(0.05f, fadeDuration);
        maximumActiveScorches =
            Mathf.Clamp(maximumActiveScorches, 1, 8);
        emissionIntensity = Mathf.Max(0f, emissionIntensity);
        scorchOpacity = Mathf.Clamp01(scorchOpacity);
        crackOpacity = Mathf.Clamp01(crackOpacity);
        revealSoftness = Mathf.Clamp(
            revealSoftness,
            0.001f,
            0.2f);
        revealJitter = Mathf.Clamp(revealJitter, 0f, 0.4f);
        hotFrontWidth = Mathf.Clamp(
            hotFrontWidth,
            0.01f,
            0.4f);
        noiseTiling = Mathf.Max(0.1f, noiseTiling);
    }

    void ResolveDependencies()
    {
        if (attackSource == null)
            attackSource = GetComponent<MannyMarkerSyncedLocomotion>();
        if (playerController == null)
        {
            playerController =
                GetComponentInParent<WebGLTestPlayerController>();
        }
        if (sword == null)
            sword = FindDescendantByName(transform, swordObjectName);
    }

    static Transform FindDescendantByName(
        Transform root,
        string objectName)
    {
        if (root == null || string.IsNullOrEmpty(objectName))
            return null;
        if (root.name == objectName)
            return root;

        for (int childIndex = 0;
             childIndex < root.childCount;
             childIndex++)
        {
            Transform match = FindDescendantByName(
                root.GetChild(childIndex),
                objectName);
            if (match != null)
                return match;
        }

        return null;
    }

    void EnsureRuntimeObjects()
    {
        if (runtimeReady || attackSource == null)
            return;

        Shader shader = Resources.Load<Shader>(ShaderResourcePath);
        if (shader == null)
            shader = Shader.Find("NAN2026/VFX/Dark Ground Scorch");
        Texture2D packedMask = Resources.Load<Texture2D>(
            TextureResourceRoot + MaskTextureName);
        Texture2D noiseTexture = Resources.Load<Texture2D>(
            TextureResourceRoot + NoiseTextureName);
        if (shader == null ||
            packedMask == null ||
            noiseTexture == null)
        {
            if (!missingResourcesLogged)
            {
                Debug.LogError(
                    "Dark ground scorch resources were not found under " +
                    "Resources/VFX/GroundImpact/Dark.",
                    this);
                missingResourcesLogged = true;
            }
            return;
        }

        runtimeMaterial = new Material(shader)
        {
            name = "MI_DarkGroundScorch_Runtime",
            hideFlags = HideFlags.DontSave,
            renderQueue = 2900
        };
        runtimeMaterial.SetTexture("_PackedMask", packedMask);
        runtimeMaterial.SetTexture("_NoiseTex", noiseTexture);
        runtimeMaterial.SetColor("_HotColor", hotColor);
        runtimeMaterial.SetColor("_ScorchColor", scorchColor);
        runtimeMaterial.SetFloat(
            "_EmissionIntensity",
            emissionIntensity);
        runtimeMaterial.SetFloat("_ScorchOpacity", scorchOpacity);
        runtimeMaterial.SetFloat("_CrackOpacity", crackOpacity);
        runtimeMaterial.SetFloat("_RevealSoftness", revealSoftness);
        runtimeMaterial.SetFloat("_RevealJitter", revealJitter);
        runtimeMaterial.SetFloat("_HotFrontWidth", hotFrontWidth);
        runtimeMaterial.SetFloat("_NoiseTiling", noiseTiling);

        GameObject rootObject = new("DarkGroundScorchVFX");
        rootObject.hideFlags = HideFlags.DontSave;
        runtimeRoot = rootObject.transform;
        runtimeRoot.SetPositionAndRotation(
            Vector3.zero,
            Quaternion.identity);
        runtimeRoot.localScale = Vector3.one;

        int poolSize = Mathf.Clamp(maximumActiveScorches, 1, 8);
        scorchInstances = new ScorchInstance[poolSize];
        for (int index = 0; index < poolSize; index++)
            scorchInstances[index] = CreateScorchInstance(index);

        missingResourcesLogged = false;
        runtimeReady = true;
    }

    ScorchInstance CreateScorchInstance(int index)
    {
        GameObject scorchObject = new($"GroundScorch_{index}");
        scorchObject.hideFlags = HideFlags.DontSave;
        scorchObject.layer = gameObject.layer;
        scorchObject.transform.SetParent(runtimeRoot, false);

        MeshFilter meshFilter = scorchObject.AddComponent<MeshFilter>();
        MeshRenderer meshRenderer =
            scorchObject.AddComponent<MeshRenderer>();
        Mesh mesh = new()
        {
            name = $"DarkGroundScorch_RuntimeMesh_{index}",
            hideFlags = HideFlags.DontSave,
            indexFormat = IndexFormat.UInt16
        };
        mesh.MarkDynamic();
        meshFilter.sharedMesh = mesh;
        meshRenderer.sharedMaterial = runtimeMaterial;
        meshRenderer.sortingOrder = 4;
        meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
        meshRenderer.receiveShadows = false;
        meshRenderer.lightProbeUsage = LightProbeUsage.Off;
        meshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        meshRenderer.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
        meshRenderer.allowOcclusionWhenDynamic = false;

        int vertexCount = gridColumns * gridRows;
        int maximumIndexCount =
            (gridColumns - 1) * (gridRows - 1) * 6;
        ScorchInstance instance = new()
        {
            GameObject = scorchObject,
            Transform = scorchObject.transform,
            Mesh = mesh,
            Renderer = meshRenderer,
            Properties = new MaterialPropertyBlock(),
            Vertices = new Vector3[vertexCount],
            Normals = new Vector3[vertexCount],
            Uvs = new Vector2[vertexCount],
            WorldHeights = new float[vertexCount],
            ValidVertices = new bool[vertexCount],
            Indices = new int[maximumIndexCount]
        };
        scorchObject.SetActive(false);
        return instance;
    }

    void UpdateSkillImpactTrigger()
    {
        bool supportedAttack =
            attackSource.IsAttacking &&
            attackSource.CurrentAttackIndex == skillAttackIndex;
        float normalizedTime =
            supportedAttack
                ? attackSource.AttackNormalizedTime
                : 0f;
        float elapsedTime =
            supportedAttack
                ? normalizedTime *
                  attackSource.CurrentAttackDuration
                : 0f;
        bool attackRestarted =
            supportedAttack &&
            (!wasSkillAttacking ||
             previousAttackIndex != skillAttackIndex ||
             normalizedTime + 0.001f <
             previousAttackNormalizedTime);

        if (attackRestarted)
        {
            impactTriggered = false;
            previousAttackElapsedTime = 0f;
        }

        if (supportedAttack &&
            !impactTriggered &&
            elapsedTime + 0.0001f >= ImpactTime &&
            (attackRestarted ||
             previousAttackElapsedTime < ImpactTime))
        {
            impactTriggered = true;
            SpawnGroundScorch();
        }

        if (!supportedAttack)
        {
            impactTriggered = false;
            previousAttackElapsedTime = 0f;
        }
        else
        {
            previousAttackElapsedTime = elapsedTime;
        }

        wasSkillAttacking = supportedAttack;
        previousAttackIndex =
            supportedAttack ? skillAttackIndex : -1;
        previousAttackNormalizedTime = normalizedTime;
    }

    void SpawnGroundScorch()
    {
        Transform ownerRoot =
            playerController != null
                ? playerController.transform
                : transform.root;
        Vector3 forward = ownerRoot.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude <= 0.0001f)
        {
            forward = transform.forward;
            forward.y = 0f;
        }
        if (forward.sqrMagnitude <= 0.0001f)
            return;
        forward.Normalize();

        Vector3 fallbackProbe =
            ownerRoot.position +
            forward * fallbackForwardOffset;
        Vector3 contactProbe = fallbackProbe;
        if (sword != null)
        {
            Vector3 swordTip =
                sword.TransformPoint(bladeTipLocalPosition);
            if (centerImpactOnForwardAxis)
            {
                float forwardDistance = Vector3.Dot(
                    swordTip - ownerRoot.position,
                    forward);
                contactProbe =
                    ownerRoot.position +
                    forward * forwardDistance;
                contactProbe.y = swordTip.y;
            }
            else
            {
                contactProbe = swordTip;
            }
        }
        if (!TryFindGroundHit(contactProbe, ownerRoot, out RaycastHit anchor) &&
            !TryFindGroundHit(fallbackProbe, ownerRoot, out anchor))
        {
            return;
        }

        Vector3 surfaceForward =
            Vector3.ProjectOnPlane(forward, anchor.normal);
        if (surfaceForward.sqrMagnitude <= 0.0001f)
            surfaceForward = forward;
        surfaceForward.Normalize();

        ScorchInstance instance = GetAvailableInstance();
        if (instance == null)
            return;
        if (!BuildGroundMesh(
                instance,
                anchor,
                surfaceForward,
                ownerRoot,
                out int triangleCount))
        {
            DeactivateInstance(instance);
            return;
        }

        spawnCount++;
        instance.SpawnTime = Time.time;
        instance.NoiseOffset = new Vector2(
            Mathf.Repeat(spawnCount * 0.6180339f, 1f),
            Mathf.Repeat(spawnCount * 0.381966f, 1f));
        instance.Active = true;
        instance.GameObject.SetActive(true);
        instance.Renderer.enabled = true;
        ApplyInstanceProperties(instance, 0f);

        lastSpawnPosition = instance.Transform.position;
        lastSpawnForward = instance.Transform.forward;
        lastSpawnTransform = instance.Transform;
        lastSpawnMesh = instance.Mesh;
        lastSpawnVertexCount = instance.Vertices.Length;
        lastSpawnTriangleCount = triangleCount;
    }

    ScorchInstance GetAvailableInstance()
    {
        if (scorchInstances == null || scorchInstances.Length == 0)
            return null;

        ScorchInstance oldest = scorchInstances[0];
        foreach (ScorchInstance instance in scorchInstances)
        {
            if (!instance.Active)
                return instance;
            if (instance.SpawnTime < oldest.SpawnTime)
                oldest = instance;
        }

        DeactivateInstance(oldest);
        return oldest;
    }

    bool BuildGroundMesh(
        ScorchInstance instance,
        RaycastHit anchor,
        Vector3 forward,
        Transform ownerRoot,
        out int triangleCount)
    {
        triangleCount = 0;
        Quaternion rotation =
            Quaternion.LookRotation(forward, anchor.normal);
        instance.Transform.SetPositionAndRotation(
            anchor.point,
            rotation);
        instance.Transform.localScale = Vector3.one;

        Vector3 right = instance.Transform.right;
        int vertexIndex = 0;
        for (int row = 0; row < gridRows; row++)
        {
            float rowT = row / (float)(gridRows - 1);
            float distance = Mathf.Lerp(
                Mathf.Min(startOffset, forwardLength),
                forwardLength,
                rowT);
            float widthT = Mathf.Pow(rowT, widthExponent);
            float halfWidth =
                Mathf.Lerp(nearWidth, farWidth, widthT) * 0.5f;

            for (int column = 0;
                 column < gridColumns;
                 column++)
            {
                float columnT =
                    column / (float)(gridColumns - 1);
                float lateral =
                    Mathf.Lerp(-halfWidth, halfWidth, columnT);
                Vector3 probe =
                    anchor.point +
                    forward * distance +
                    right * lateral;
                if (TryFindGroundHit(
                        probe,
                        ownerRoot,
                        out RaycastHit groundHit))
                {
                    Vector3 worldPosition =
                        groundHit.point +
                        groundHit.normal * surfaceOffset;
                    instance.Vertices[vertexIndex] =
                        instance.Transform.InverseTransformPoint(
                            worldPosition);
                    instance.Normals[vertexIndex] =
                        instance.Transform.InverseTransformDirection(
                            groundHit.normal).normalized;
                    instance.WorldHeights[vertexIndex] =
                        worldPosition.y;
                    instance.ValidVertices[vertexIndex] = true;
                }
                else
                {
                    instance.Vertices[vertexIndex] =
                        new Vector3(lateral, 0f, distance);
                    instance.Normals[vertexIndex] = Vector3.up;
                    instance.WorldHeights[vertexIndex] =
                        float.PositiveInfinity;
                    instance.ValidVertices[vertexIndex] = false;
                }

                instance.Uvs[vertexIndex] =
                    new Vector2(columnT, 0.5f + rowT * 0.5f);
                vertexIndex++;
            }
        }

        int indexCount = 0;
        for (int row = 0; row < gridRows - 1; row++)
        {
            for (int column = 0;
                 column < gridColumns - 1;
                 column++)
            {
                int nearLeft = row * gridColumns + column;
                int nearRight = nearLeft + 1;
                int farLeft = nearLeft + gridColumns;
                int farRight = farLeft + 1;
                TryAddTriangle(
                    instance,
                    nearLeft,
                    farLeft,
                    nearRight,
                    ref indexCount);
                TryAddTriangle(
                    instance,
                    nearRight,
                    farLeft,
                    farRight,
                    ref indexCount);
            }
        }

        if (indexCount < 3)
            return false;

        instance.Mesh.Clear(false);
        instance.Mesh.vertices = instance.Vertices;
        instance.Mesh.normals = instance.Normals;
        instance.Mesh.uv = instance.Uvs;
        instance.Mesh.SetIndices(
            instance.Indices,
            0,
            indexCount,
            MeshTopology.Triangles,
            0,
            true);
        instance.Mesh.RecalculateBounds();
        triangleCount = indexCount / 3;
        return true;
    }

    void TryAddTriangle(
        ScorchInstance instance,
        int first,
        int second,
        int third,
        ref int indexCount)
    {
        if (!instance.ValidVertices[first] ||
            !instance.ValidVertices[second] ||
            !instance.ValidVertices[third])
        {
            return;
        }

        float minimumHeight = Mathf.Min(
            instance.WorldHeights[first],
            instance.WorldHeights[second],
            instance.WorldHeights[third]);
        float maximumHeight = Mathf.Max(
            instance.WorldHeights[first],
            instance.WorldHeights[second],
            instance.WorldHeights[third]);
        if (maximumHeight - minimumHeight >
            maximumTriangleHeightDelta)
        {
            return;
        }

        instance.Indices[indexCount++] = first;
        instance.Indices[indexCount++] = second;
        instance.Indices[indexCount++] = third;
    }

    bool TryFindGroundHit(
        Vector3 probe,
        Transform ownerRoot,
        out RaycastHit bestHit)
    {
        Vector3 origin = probe + Vector3.up * raycastHeight;
        int hitCount = Physics.RaycastNonAlloc(
            origin,
            Vector3.down,
            raycastHits,
            raycastDistance,
            groundLayers,
            QueryTriggerInteraction.Ignore);
        float bestDistance = float.PositiveInfinity;
        bestHit = default;
        bool found = false;

        for (int index = 0; index < hitCount; index++)
        {
            RaycastHit candidate = raycastHits[index];
            if (candidate.collider == null)
                continue;
            Transform candidateTransform =
                candidate.collider.transform;
            if (ownerRoot != null &&
                (candidateTransform == ownerRoot ||
                 candidateTransform.IsChildOf(ownerRoot)))
            {
                continue;
            }
            if (Vector3.Angle(candidate.normal, Vector3.up) >
                maximumGroundSlope)
            {
                continue;
            }
            if (candidate.distance >= bestDistance)
                continue;

            bestDistance = candidate.distance;
            bestHit = candidate;
            found = true;
        }

        return found;
    }

    void UpdateScorchInstances(float currentTime)
    {
        if (scorchInstances == null)
            return;

        float lifetime =
            growthDuration +
            scorchHoldDuration +
            fadeDuration;
        foreach (ScorchInstance instance in scorchInstances)
        {
            if (!instance.Active)
                continue;

            float age = Mathf.Max(0f, currentTime - instance.SpawnTime);
            if (age >= lifetime)
            {
                DeactivateInstance(instance);
                continue;
            }

            ApplyInstanceProperties(instance, age);
        }
    }

    void ApplyInstanceProperties(
        ScorchInstance instance,
        float age)
    {
        float progress = Mathf.Clamp01(
            age / Mathf.Max(growthDuration, 0.001f));
        float hotFadeStart = growthDuration * 0.55f;
        float hotFadeEnd =
            Mathf.Max(
                hotFadeStart + 0.001f,
                growthDuration + hotHoldDuration);
        float hotFade = 1f - Mathf.SmoothStep(
            0f,
            1f,
            Mathf.InverseLerp(
                hotFadeStart,
                hotFadeEnd,
                age));
        float fadeStart = growthDuration + scorchHoldDuration;
        float opacity = 1f - Mathf.SmoothStep(
            0f,
            1f,
            Mathf.InverseLerp(
                fadeStart,
                fadeStart + fadeDuration,
                age));

        instance.Properties.Clear();
        instance.Properties.SetFloat(ProgressProperty, progress);
        instance.Properties.SetFloat(HotFadeProperty, hotFade);
        instance.Properties.SetFloat(OpacityProperty, opacity);
        instance.Properties.SetVector(
            NoiseOffsetProperty,
            new Vector4(
                instance.NoiseOffset.x,
                instance.NoiseOffset.y,
                0f,
                0f));
        instance.Renderer.SetPropertyBlock(instance.Properties);
    }

    static void DeactivateInstance(ScorchInstance instance)
    {
        if (instance == null)
            return;

        instance.Active = false;
        if (instance.Renderer != null)
            instance.Renderer.enabled = false;
        if (instance.GameObject != null)
            instance.GameObject.SetActive(false);
    }

    void ResetAttackTracking()
    {
        wasSkillAttacking = false;
        impactTriggered = false;
        previousAttackIndex = -1;
        previousAttackNormalizedTime = 0f;
        previousAttackElapsedTime = 0f;
    }

    void DestroyRuntimeObjects()
    {
        runtimeReady = false;
        ResetAttackTracking();
        if (scorchInstances != null)
        {
            foreach (ScorchInstance instance in scorchInstances)
            {
                if (instance == null)
                    continue;

                DestroyRuntimeObject(instance.Mesh);
                instance.Mesh = null;
            }
        }
        scorchInstances = null;

        if (runtimeRoot != null)
        {
            DestroyRuntimeObject(runtimeRoot.gameObject);
            runtimeRoot = null;
        }
        DestroyRuntimeObject(runtimeMaterial);
        runtimeMaterial = null;
        lastSpawnTransform = null;
        lastSpawnMesh = null;
        lastSpawnVertexCount = 0;
        lastSpawnTriangleCount = 0;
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
