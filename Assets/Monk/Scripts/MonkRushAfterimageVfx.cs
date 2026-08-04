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

    Material hologramMaterial;
    MaterialPropertyBlock hologramProperties;
    bool rushActive;
    bool warnedMissingShader;
    bool hasSpawnedEchoThisRush;
    bool echoSpawnPending;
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
    public int HologramSpawnCount { get; private set; }
    public int LastCapturedSkinnedMeshCount { get; private set; }
    public int LastCapturedStaffMeshCount { get; private set; }
    public int LastCapturedRendererCount { get; private set; }
    public int LastCapturedVertexCount { get; private set; }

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

    void Awake() => EnsureRuntime();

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
        DestroyAllHolograms();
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

    void SpawnHologram(Vector3 rushDirection)
    {
        while (holograms.Count >= MaximumEchoCount)
            DestroyHologramAt(0);

        rushDirection.y = 0f;
        if (rushDirection.sqrMagnitude <= 0.0001f)
            rushDirection = transform.forward;
        rushDirection.Normalize();

        GameObject root = new($"MonkRushHologram_{HologramSpawnCount + 1}")
        {
            hideFlags = HideFlags.DontSave,
        };
        HologramSnapshot snapshot = new(
            root,
            rushDirection,
            HologramSpawnCount);

        LastCapturedSkinnedMeshCount = 0;
        LastCapturedStaffMeshCount = 0;
        LastCapturedRendererCount = 0;
        LastCapturedVertexCount = 0;
        CaptureSkinnedMeshes(snapshot);
        CaptureStaffMeshes(snapshot);
        if (snapshot.Renderers.Count == 0)
        {
            DestroyRuntimeObject(root);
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
            source.BakeMesh(bakedMesh, false);
            CreateHologramRenderer(
                snapshot,
                source,
                bakedMesh,
                true,
                Vector3.one);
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
                source.transform.lossyScale);
            LastCapturedStaffMeshCount++;
            LastCapturedVertexCount += mesh.vertexCount;
        }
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
        Vector3 worldScale)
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
                DestroyHologramAt(index);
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
            DestroyHologramAt(index);
    }

    void DestroyHologramAt(int index)
    {
        HologramSnapshot hologram = holograms[index];
        holograms.RemoveAt(index);
        foreach (Mesh mesh in hologram.OwnedMeshes)
            DestroyRuntimeObject(mesh);
        DestroyRuntimeObject(hologram.Root);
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
        public readonly Vector3 RushDirection;
        public readonly float Seed;
        public readonly int Sequence;
        public readonly List<MeshRenderer> Renderers = new();
        public readonly List<Mesh> OwnedMeshes = new();
        public float Age;

        public HologramSnapshot(
            GameObject root,
            Vector3 rushDirection,
            int sequence)
        {
            Root = root;
            RushDirection = rushDirection;
            Sequence = sequence;
            Seed = Random.value * 17f + sequence * 0.731f;
        }
    }
}
