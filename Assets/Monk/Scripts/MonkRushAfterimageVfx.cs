using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Leaves a rapid sequence of pose-baked Monk silhouettes behind an RMB rush.
/// Each snapshot includes the skinned body and staff, then dissolves as a
/// scan-lined hologram. Captures are deferred to LateUpdate so they record the
/// animation pose evaluated for the frame rather than the previous pose.
/// </summary>
[DisallowMultipleComponent]
public sealed class MonkRushAfterimageVfx : MonoBehaviour
{
    public const string HologramShaderName =
        "NAN2026/VFX/Monk Rush Hologram";

    const string ShaderResourcePath = "VFX/MonkRushAfterimage";
    const string LowPolyMeshResourcePath = "VFX/MonkRushLowPolyMeshes";
    const string LowPolyMeshSuffix = "_MonkRushLowPoly";
    const float MinimumReportedMovement = 0.002f;

    [Header("Pose hologram echoes")]
    [SerializeField] Color hologramColor =
        new(0.12f, 0.72f, 1f, 0.6f);
    [SerializeField, Min(0.02f)] float echoInterval = 0.055f;
    [SerializeField, Min(0.05f)] float echoLifetime = 0.32f;
    [SerializeField, Min(0.05f)] float echoDistanceInterval = 0.46f;
    [SerializeField, Range(2, 8)] int maximumEchoCount = 4;
    [SerializeField, Min(0f)] float backwardDriftSpeed = 0.12f;

    readonly List<HologramSnapshot> holograms = new();
    readonly Queue<HologramSnapshot> availableHolograms = new();
    readonly List<HologramSnapshot> allHolograms = new();
    readonly Dictionary<string, Mesh> lowPolyMeshes = new();
    readonly Dictionary<SkinnedMeshRenderer, SkinnedMeshRenderer>
        lowPolyBakeSources = new();
    readonly List<GameObject> lowPolyBakeProxyObjects = new();

    Material hologramMaterial;
    MaterialPropertyBlock hologramProperties;
    bool rushActive;
    bool warnedMissingShader;
    bool warnedMissingLowPolyMeshes;
    bool hasSpawnedEchoThisRush;
    bool echoSpawnPending;
    bool lowPolyMeshesLoaded;
    float nextEchoTime;
    float distanceSinceEcho;
    Vector3 pendingRushDirection;

    public Color HologramColor => hologramColor;
    public float EchoInterval => Mathf.Max(0.02f, echoInterval);
    public float EchoLifetime => Mathf.Max(0.05f, echoLifetime);
    public float EchoDistanceInterval =>
        Mathf.Max(0.05f, echoDistanceInterval);
    public int MaximumEchoCount => Mathf.Clamp(maximumEchoCount, 2, 8);
    public bool IsRushEffectActive => rushActive;
    public bool UsesPoseBakedHolograms =>
        hologramMaterial != null &&
        hologramMaterial.shader != null &&
        hologramMaterial.shader.name == HologramShaderName;
    public bool IsRuntimeReady => UsesPoseBakedHolograms;
    public Material HologramMaterial => hologramMaterial;
    public int ActiveHologramCount => holograms.Count;
    public int HologramPoolSize => allHolograms.Count;
    public int HologramSpawnCount { get; private set; }
    public int LastCapturedSkinnedMeshCount { get; private set; }
    public int LastCapturedStaffMeshCount { get; private set; }
    public int LastCapturedRendererCount { get; private set; }
    public int LastCapturedVertexCount { get; private set; }
    public int LowPolyBakeProxyCount => lowPolyBakeSources.Count;
    public int OriginalSkinnedVertexCount { get; private set; }
    public int LowPolySkinnedVertexCount { get; private set; }
    public bool UsesLowPolyBakeProxies =>
        LowPolyBakeProxyCount > 0 &&
        LowPolySkinnedVertexCount > 0 &&
        LowPolySkinnedVertexCount < OriginalSkinnedVertexCount;

    // Kept as an alias for diagnostics that were written against the first
    // implementation. The rendered objects are now hologram echoes, not flat
    // translucent ghosts.
    public int GhostSpawnCount => HologramSpawnCount;
    public int ActiveGhostCount => ActiveHologramCount;

    public void Configure(
        Color echoColor,
        float spawnInterval,
        float lifetime,
        float distanceInterval,
        int maxEchoes,
        float driftSpeed)
    {
        hologramColor = echoColor;
        echoInterval = Mathf.Max(0.02f, spawnInterval);
        echoLifetime = Mathf.Max(0.05f, lifetime);
        echoDistanceInterval = Mathf.Max(0.05f, distanceInterval);
        maximumEchoCount = Mathf.Clamp(maxEchoes, 2, 8);
        backwardDriftSpeed = Mathf.Max(0f, driftSpeed);
        PrewarmHolograms();
    }

    public void BeginRush(Vector3 initialRushDirection)
    {
        if (!EnsureRuntime())
            return;

        initialRushDirection.y = 0f;
        if (initialRushDirection.sqrMagnitude > 0.0001f)
            pendingRushDirection = initialRushDirection.normalized;
        rushActive = true;
        hasSpawnedEchoThisRush = false;
        echoSpawnPending = false;
        nextEchoTime = Time.time;
        distanceSinceEcho = 0f;
    }

    public void ReportMovement(Vector3 appliedPlanarDisplacement)
    {
        if (!rushActive || !EnsureRuntime())
            return;

        appliedPlanarDisplacement.y = 0f;
        float distance = appliedPlanarDisplacement.magnitude;
        if (distance < MinimumReportedMovement)
            return;

        pendingRushDirection = appliedPlanarDisplacement / distance;
        distanceSinceEcho += distance;
        bool reachedDistance =
            distanceSinceEcho >= EchoDistanceInterval;
        bool reachedTimedMinimum =
            Time.time >= nextEchoTime &&
            distanceSinceEcho >= EchoDistanceInterval * 0.55f;
        if (hasSpawnedEchoThisRush &&
            !reachedDistance &&
            !reachedTimedMinimum)
        {
            return;
        }

        // The player movement is calculated in Update. Deferring the actual
        // BakeMesh call records this frame's evaluated SlashAdvance pose.
        echoSpawnPending = true;
        hasSpawnedEchoThisRush = true;
        nextEchoTime = Time.time + EchoInterval;
        distanceSinceEcho = 0f;
    }

    public void EndRush()
    {
        rushActive = false;
        echoSpawnPending = false;
    }

    void Awake()
    {
        if (EnsureRuntime())
            PrewarmHolograms();
    }

    void LateUpdate()
    {
        UpdateHolograms();
        if (rushActive && echoSpawnPending)
        {
            echoSpawnPending = false;
            SpawnHologram(pendingRushDirection);
        }
    }

    void OnDisable()
    {
        EndRush();
        DestroyAllHolograms();
    }

    void OnDestroy()
    {
        DisposeAllHolograms();
        DisposeLowPolyBakeProxies();
        DestroyRuntimeObject(hologramMaterial);
    }

    void OnValidate()
    {
        echoInterval = Mathf.Max(0.02f, echoInterval);
        echoLifetime = Mathf.Max(0.05f, echoLifetime);
        echoDistanceInterval = Mathf.Max(0.05f, echoDistanceInterval);
        maximumEchoCount = Mathf.Clamp(maximumEchoCount, 2, 8);
        backwardDriftSpeed = Mathf.Max(0f, backwardDriftSpeed);
    }

    bool EnsureRuntime()
    {
        if (IsRuntimeReady)
            return true;

        Shader shader = Resources.Load<Shader>(ShaderResourcePath);
        if (shader == null)
            shader = Shader.Find(HologramShaderName);
        if (shader == null)
        {
            if (!warnedMissingShader)
            {
                Debug.LogWarning(
                    "[MonkRushAfterimageVfx] Rush hologram shader is missing.",
                    this);
                warnedMissingShader = true;
            }
            return false;
        }

        hologramMaterial = new Material(shader)
        {
            name = "MonkRushPoseHologram_Runtime",
            hideFlags = HideFlags.DontSave,
            renderQueue = 3020,
            enableInstancing = true,
        };
        hologramMaterial.SetColor("_Tint", hologramColor);
        hologramMaterial.SetColor(
            "_CoreColor",
            Color.Lerp(Color.white, hologramColor, 0.55f));
        hologramMaterial.SetFloat("_Alpha", 1f);
        hologramMaterial.SetFloat("_Intensity", 1.35f);
        hologramMaterial.SetFloat("_RimPower", 1.65f);
        hologramMaterial.SetFloat("_RimStrength", 1f);
        hologramMaterial.SetFloat("_FillStrength", 0.2f);
        hologramMaterial.SetFloat("_ScanFrequency", 54f);
        hologramMaterial.SetFloat("_ScanSpeed", 7.5f);
        hologramMaterial.SetFloat("_ScanStrength", 0.72f);
        hologramMaterial.SetFloat("_GlitchStrength", 0.055f);
        return IsRuntimeReady;
    }

    void PrewarmHolograms()
    {
        if (!IsRuntimeReady)
            return;

        while (allHolograms.Count < MaximumEchoCount)
        {
            HologramSnapshot snapshot = CreateHologramShell();
            if (snapshot == null)
                break;
            snapshot.Root.SetActive(false);
            allHolograms.Add(snapshot);
            availableHolograms.Enqueue(snapshot);
        }
    }

    HologramSnapshot AcquireHologram()
    {
        PrewarmHolograms();
        while (availableHolograms.Count > 0)
        {
            HologramSnapshot snapshot = availableHolograms.Dequeue();
            if (snapshot?.Root != null)
                return snapshot;
        }

        HologramSnapshot created = CreateHologramShell();
        if (created != null)
            allHolograms.Add(created);
        return created;
    }

    HologramSnapshot CreateHologramShell()
    {
        GameObject root = new("MonkRushHologram_Pooled")
        {
            hideFlags = HideFlags.DontSave,
        };
        HologramSnapshot snapshot = new(root);
        CaptureSkinnedMeshes(snapshot);
        CaptureStaffMeshes(snapshot);
        if (snapshot.Renderers.Count > 0)
            return snapshot;

        foreach (Mesh mesh in snapshot.OwnedMeshes)
            DestroyRuntimeObject(mesh);
        DestroyRuntimeObject(root);
        return null;
    }

    static void RefreshHologram(HologramSnapshot snapshot)
    {
        foreach (HologramBinding binding in snapshot.Bindings)
        {
            Renderer source = binding.Source;
            bool visible = CanCapture(source);
            binding.Renderer.enabled = visible;
            if (!visible)
                continue;

            if (binding.OwnsMesh &&
                source is SkinnedMeshRenderer skinnedSource)
            {
                SkinnedMeshRenderer bakeSource =
                    binding.BakeSource != null
                        ? binding.BakeSource
                        : skinnedSource;
                SynchronizeBakeSource(skinnedSource, bakeSource);
                bakeSource.BakeMesh(binding.Mesh, false);
            }
            else
            {
                MeshFilter sourceFilter = source.GetComponent<MeshFilter>();
                if (sourceFilter != null && sourceFilter.sharedMesh != null)
                {
                    binding.Mesh = sourceFilter.sharedMesh;
                    binding.Filter.sharedMesh = binding.Mesh;
                }
            }

            binding.Transform.SetPositionAndRotation(
                source.transform.position,
                source.transform.rotation);
            binding.Transform.localScale = binding.OwnsMesh
                ? Vector3.one
                : source.transform.lossyScale;
            binding.Renderer.sortingOrder = 50 + snapshot.Sequence;
        }
    }

    void SpawnHologram(Vector3 rushDirection)
    {
        while (holograms.Count >= MaximumEchoCount)
            ReleaseHologramAt(0);

        rushDirection.y = 0f;
        if (rushDirection.sqrMagnitude <= 0.0001f)
            rushDirection = transform.forward;
        rushDirection.Normalize();

        HologramSnapshot snapshot = AcquireHologram();
        if (snapshot == null)
            return;
        snapshot.Reset(rushDirection, HologramSpawnCount);
        snapshot.Root.name =
            $"MonkRushHologram_{HologramSpawnCount + 1}";
        RefreshHologram(snapshot);
        snapshot.Root.SetActive(true);

        LastCapturedSkinnedMeshCount = 0;
        LastCapturedStaffMeshCount = 0;
        LastCapturedRendererCount = 0;
        LastCapturedVertexCount = 0;
        foreach (HologramBinding binding in snapshot.Bindings)
        {
            if (binding.OwnsMesh)
                LastCapturedSkinnedMeshCount++;
            else
                LastCapturedStaffMeshCount++;
            LastCapturedVertexCount += binding.Mesh != null
                ? binding.Mesh.vertexCount
                : 0;
        }
        if (snapshot.Renderers.Count == 0)
        {
            snapshot.Root.SetActive(false);
            availableHolograms.Enqueue(snapshot);
            return;
        }

        LastCapturedRendererCount = snapshot.Renderers.Count;
        holograms.Add(snapshot);
        HologramSpawnCount++;
        ApplyHologramProperties(snapshot, 0f, 1f);
    }

    void CaptureSkinnedMeshes(HologramSnapshot snapshot)
    {
        SkinnedMeshRenderer[] sources =
            GetComponentsInChildren<SkinnedMeshRenderer>(true);
        foreach (SkinnedMeshRenderer source in sources)
        {
            if (!CanCapture(source))
                continue;

            Mesh bakedMesh = new()
            {
                name = $"{source.name}_RushPoseHologramMesh",
                hideFlags = HideFlags.DontSave,
            };
            SkinnedMeshRenderer bakeSource = ResolveBakeSource(source);
            SynchronizeBakeSource(source, bakeSource);
            bakeSource.BakeMesh(bakedMesh, false);
            CreateHologramRenderer(
                snapshot,
                source,
                bakedMesh,
                true,
                Vector3.one,
                bakeSource);
            LastCapturedSkinnedMeshCount++;
            LastCapturedVertexCount += bakedMesh.vertexCount;
        }
    }

    void CaptureStaffMeshes(HologramSnapshot snapshot)
    {
        MeshFilter[] filters = GetComponentsInChildren<MeshFilter>(true);
        foreach (MeshFilter filter in filters)
        {
            MeshRenderer source = filter.GetComponent<MeshRenderer>();
            Mesh mesh = filter.sharedMesh;
            if (source == null ||
                mesh == null ||
                !CanCapture(source) ||
                !IsStaffMesh(filter))
            {
                continue;
            }

            CreateHologramRenderer(
                snapshot,
                source,
                mesh,
                false,
                source.transform.lossyScale,
                null);
            LastCapturedStaffMeshCount++;
            LastCapturedVertexCount += mesh.vertexCount;
        }
    }

    SkinnedMeshRenderer ResolveBakeSource(SkinnedMeshRenderer source)
    {
        if (source == null || source.sharedMesh == null)
            return source;
        if (lowPolyBakeSources.TryGetValue(
                source,
                out SkinnedMeshRenderer cached))
        {
            return cached != null ? cached : source;
        }

        LoadLowPolyMeshes();
        lowPolyMeshes.TryGetValue(
            source.sharedMesh.name,
            out Mesh lowPolyMesh);
        if (lowPolyMesh == null && lowPolyMeshes.Count == 1)
        {
            foreach (Mesh onlyMesh in lowPolyMeshes.Values)
            {
                lowPolyMesh = onlyMesh;
                break;
            }
        }
        if (lowPolyMesh == null)
        {
            if (!warnedMissingLowPolyMeshes)
            {
                Debug.LogWarning(
                    "[MonkRushAfterimageVfx] The low-poly rush hologram " +
                    "mesh asset is missing or does not match the Monk mesh. " +
                    "Falling back to the full character mesh.",
                    this);
                warnedMissingLowPolyMeshes = true;
            }
            lowPolyBakeSources[source] = source;
            return source;
        }

        GameObject proxyObject = new(
            source.name + "_RushLowPolyBakeProxy")
        {
            hideFlags = HideFlags.HideAndDontSave,
            layer = source.gameObject.layer,
        };
        Transform proxyTransform = proxyObject.transform;
        proxyTransform.SetParent(source.transform.parent, false);
        proxyTransform.localPosition = source.transform.localPosition;
        proxyTransform.localRotation = source.transform.localRotation;
        proxyTransform.localScale = source.transform.localScale;

        SkinnedMeshRenderer proxy =
            proxyObject.AddComponent<SkinnedMeshRenderer>();
        proxy.sharedMesh = lowPolyMesh;
        proxy.rootBone = source.rootBone;
        proxy.bones = source.bones;
        proxy.localBounds = source.localBounds;
        proxy.quality = source.quality;
        proxy.updateWhenOffscreen = true;
        proxy.shadowCastingMode = ShadowCastingMode.Off;
        proxy.receiveShadows = false;
        proxy.lightProbeUsage = LightProbeUsage.Off;
        proxy.reflectionProbeUsage = ReflectionProbeUsage.Off;
        proxy.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
        proxy.enabled = false;

        lowPolyBakeSources[source] = proxy;
        lowPolyBakeProxyObjects.Add(proxyObject);
        OriginalSkinnedVertexCount += source.sharedMesh.vertexCount;
        LowPolySkinnedVertexCount += lowPolyMesh.vertexCount;
        return proxy;
    }

    void LoadLowPolyMeshes()
    {
        if (lowPolyMeshesLoaded)
            return;
        lowPolyMeshesLoaded = true;
        foreach (Mesh mesh in Resources.LoadAll<Mesh>(LowPolyMeshResourcePath))
        {
            if (mesh == null)
                continue;
            string sourceName = mesh.name.EndsWith(LowPolyMeshSuffix)
                ? mesh.name.Substring(
                    0,
                    mesh.name.Length - LowPolyMeshSuffix.Length)
                : mesh.name;
            lowPolyMeshes[sourceName] = mesh;
        }
    }

    static void SynchronizeBakeSource(
        SkinnedMeshRenderer source,
        SkinnedMeshRenderer bakeSource)
    {
        if (source == null || bakeSource == null || source == bakeSource)
            return;

        Transform sourceTransform = source.transform;
        Transform bakeTransform = bakeSource.transform;
        if (bakeTransform.parent != sourceTransform.parent)
            bakeTransform.SetParent(sourceTransform.parent, false);
        bakeTransform.localPosition = sourceTransform.localPosition;
        bakeTransform.localRotation = sourceTransform.localRotation;
        bakeTransform.localScale = sourceTransform.localScale;
    }

    void DisposeLowPolyBakeProxies()
    {
        lowPolyBakeSources.Clear();
        foreach (GameObject proxyObject in lowPolyBakeProxyObjects)
            DestroyRuntimeObject(proxyObject);
        lowPolyBakeProxyObjects.Clear();
        lowPolyMeshes.Clear();
    }

    static bool CanCapture(Renderer source)
    {
        return
            source != null &&
            source.enabled &&
            source.gameObject.activeInHierarchy;
    }

    static bool IsStaffMesh(MeshFilter filter)
    {
        return
            filter.name.Contains("MonkStaff") ||
            (filter.sharedMesh != null &&
             filter.sharedMesh.name.Contains("MonkStaff"));
    }

    void CreateHologramRenderer(
        HologramSnapshot snapshot,
        Renderer source,
        Mesh mesh,
        bool ownsMesh,
        Vector3 worldScale,
        SkinnedMeshRenderer bakeSource)
    {
        GameObject fragment = new($"{source.name}_PoseHologram")
        {
            hideFlags = HideFlags.DontSave,
            layer = source.gameObject.layer,
        };
        fragment.transform.SetParent(snapshot.Root.transform, false);
        fragment.transform.SetPositionAndRotation(
            source.transform.position,
            source.transform.rotation);
        fragment.transform.localScale = worldScale;

        MeshFilter filter = fragment.AddComponent<MeshFilter>();
        filter.sharedMesh = mesh;
        MeshRenderer renderer = fragment.AddComponent<MeshRenderer>();
        int materialCount = Mathf.Max(1, mesh.subMeshCount);
        Material[] materials = new Material[materialCount];
        for (int index = 0; index < materials.Length; index++)
            materials[index] = hologramMaterial;
        renderer.sharedMaterials = materials;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
        renderer.sortingOrder = 50 + snapshot.Sequence;
        snapshot.Renderers.Add(renderer);
        snapshot.Bindings.Add(new HologramBinding
        {
            Source = source,
            Transform = fragment.transform,
            Filter = filter,
            Renderer = renderer,
            Mesh = mesh,
            OwnsMesh = ownsMesh,
            BakeSource = bakeSource,
        });
        if (ownsMesh)
            snapshot.OwnedMeshes.Add(mesh);
    }

    void UpdateHolograms()
    {
        for (int index = holograms.Count - 1; index >= 0; index--)
        {
            HologramSnapshot hologram = holograms[index];
            hologram.Age += Time.deltaTime;
            if (hologram.Age >= EchoLifetime)
            {
                ReleaseHologramAt(index);
                continue;
            }

            hologram.Root.transform.position -=
                hologram.RushDirection *
                (backwardDriftSpeed * Time.deltaTime);
            float normalizedAge = hologram.Age / EchoLifetime;
            float alpha = 1f - Mathf.SmoothStep(0f, 1f, normalizedAge);
            ApplyHologramProperties(hologram, normalizedAge, alpha);
        }
    }

    void ApplyHologramProperties(
        HologramSnapshot hologram,
        float normalizedAge,
        float alpha)
    {
        hologramProperties ??= new MaterialPropertyBlock();
        hologramProperties.Clear();
        hologramProperties.SetFloat("_Alpha", alpha);
        hologramProperties.SetFloat("_Age", normalizedAge);
        hologramProperties.SetFloat("_Seed", hologram.Seed);
        hologramProperties.SetFloat(
            "_EchoIndex",
            Mathf.Repeat(hologram.Sequence * 0.37f, 1f));
        hologramProperties.SetVector(
            "_RushDirectionWS",
            hologram.RushDirection);
        foreach (MeshRenderer renderer in hologram.Renderers)
        {
            if (renderer != null)
                renderer.SetPropertyBlock(hologramProperties);
        }
    }

    void DestroyAllHolograms()
    {
        for (int index = holograms.Count - 1; index >= 0; index--)
            ReleaseHologramAt(index);
    }

    void ReleaseHologramAt(int index)
    {
        HologramSnapshot hologram = holograms[index];
        holograms.RemoveAt(index);
        hologram.Root.SetActive(false);
        availableHolograms.Enqueue(hologram);
    }

    void DisposeAllHolograms()
    {
        holograms.Clear();
        availableHolograms.Clear();
        foreach (HologramSnapshot hologram in allHolograms)
        {
            if (hologram == null)
                continue;
            foreach (Mesh mesh in hologram.OwnedMeshes)
                DestroyRuntimeObject(mesh);
            DestroyRuntimeObject(hologram.Root);
        }
        allHolograms.Clear();
    }

    static void DestroyRuntimeObject(Object value)
    {
        if (value == null)
            return;
        if (Application.isPlaying)
            Destroy(value);
        else
            DestroyImmediate(value);
    }

    sealed class HologramSnapshot
    {
        public readonly GameObject Root;
        public readonly List<MeshRenderer> Renderers = new();
        public readonly List<Mesh> OwnedMeshes = new();
        public readonly List<HologramBinding> Bindings = new();
        public Vector3 RushDirection;
        public float Seed;
        public int Sequence;
        public float Age;

        public HologramSnapshot(GameObject root)
        {
            Root = root;
        }

        public void Reset(Vector3 rushDirection, int sequence)
        {
            RushDirection = rushDirection;
            Sequence = sequence;
            Seed = Random.value * 17f + sequence * 0.731f;
            Age = 0f;
        }
    }

    sealed class HologramBinding
    {
        public Renderer Source;
        public Transform Transform;
        public MeshFilter Filter;
        public MeshRenderer Renderer;
        public SkinnedMeshRenderer BakeSource;
        public Mesh Mesh;
        public bool OwnsMesh;
    }
}
