using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Felix Schmidt-style freeze overlay for an arbitrary enemy. A second
/// renderer shares the original skeleton, so the enemy materials remain
/// untouched while a noisy ice shell reveals from the impact side.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(EnemyHealth))]
public sealed class EnemyDirectionalFreezeVfx : MonoBehaviour
{
    const int GroundLayer = 6;
    const string FreezeShellMaterialPath =
        "VFX/Freeze/M_Sorceress_DirectionalFreezeShell";
    const string IcicleMaterialPath =
        "VFX/IceMagic/Circle2/M_IceMagic_Circle2_Crystal";
    const string FrostParticleMaterialPath =
        "VFX/IceMagic/Circle2/M_IceMagic_Circle2_Mist";
    const string FrozenShatterMaterialPath =
        "VFX/Freeze/M_Sorceress_FrozenShatter";

    static readonly int FreezeOriginId =
        Shader.PropertyToID("_FreezeOriginWS");
    static readonly int FreezeDirectionId =
        Shader.PropertyToID("_FreezeDirectionWS");
    static readonly int FreezeDistanceId =
        Shader.PropertyToID("_FreezeDistance");
    static readonly int FreezeProgressId =
        Shader.PropertyToID("_FreezeProgress");
    static readonly int ThawProgressId =
        Shader.PropertyToID("_ThawProgress");
    static readonly int OpacityId = Shader.PropertyToID("_Opacity");

    [Header("Directional freeze")]
    [SerializeField, Min(0.08f)] float freezeInDuration = 0.35f;
    [SerializeField, Min(0.08f)] float thawDuration = 0.35f;
    [SerializeField, Range(8, 24)] int icicleCount = 24;
    [SerializeField, Min(0.02f)] float minimumIcicleHeight = 0.147f;
    [SerializeField, Min(0.04f)] float maximumIcicleHeight = 0.2744f;

    [Header("Icicle drop")]
    [SerializeField, Range(0.05f, 0.4f)] float dropTrigger = 0.16f;
    [SerializeField, Min(0.1f)] float droppedCrystalLifetime = 1.65f;
    [SerializeField, Min(0f)] float dropReleaseSpeed = 0.28f;

    readonly List<ShellBinding> shells = new();
    readonly List<SkinnedMeshRenderer> skinnedSources = new();
    readonly List<IcicleBinding> icicles = new();
    readonly List<DroppedIcicleBinding> droppedIcicles = new();
    readonly List<SurfacePoint> surfacePoints = new();
    readonly List<Renderer> hiddenDeathRenderers = new();

    EnemyHealth health;
    Material freezeShellMaterial;
    Material icicleMaterial;
    Material frostParticleMaterial;
    Material frozenShatterMaterial;
    Mesh icicleMesh;
    Mesh shatterDebrisMesh;
    ParticleSystem frostParticles;
    bool healthSubscribed;
    bool playing;
    bool deathShattered;
    bool icicleDropPlayed;
    float elapsed;
    float totalDuration;
    float resolvedFreezeInDuration;
    float resolvedThawDuration;
    float freezeDistance;
    Vector3 freezeOrigin;
    Vector3 freezeDirection;
    Bounds frozenCapsuleBounds;
    bool hasFrozenCapsuleBounds;

    public bool IsPlaying => playing;
    public float FreezeProgress { get; private set; }
    public float ThawProgress { get; private set; }
    public int PlayCount { get; private set; }
    public int ShellRendererCount => shells.Count;
    public int ActiveIcicleCount => icicles.Count;

    void Awake()
    {
        health = GetComponent<EnemyHealth>();
        ResolveResources();
    }

    void OnEnable()
    {
        RestoreHiddenDeathRenderers();
        SubscribeHealth();
    }

    void OnDisable()
    {
        UnsubscribeHealth();
        StopVisual();
        DestroyDroppedIcicles();
        RestoreHiddenDeathRenderers();
    }

    void OnDestroy()
    {
        UnsubscribeHealth();
        DestroyShells();
        DestroyIcicles();
        DestroyDroppedIcicles();
        DestroyFrostParticles();
        DestroyUnityObject(icicleMesh);
        icicleMesh = null;
        DestroyUnityObject(shatterDebrisMesh);
        shatterDebrisMesh = null;
    }

    void Update()
    {
        UpdateDroppedIcicles();

        if (!playing)
            return;

        if (health == null || health.IsDead)
        {
            StopVisual();
            return;
        }

        elapsed += Time.deltaTime;
        FreezeProgress =
            Mathf.SmoothStep(
                0f,
                1f,
                Mathf.Clamp01(elapsed / resolvedFreezeInDuration));
        float thawStart = totalDuration - resolvedThawDuration;
        ThawProgress =
            elapsed > thawStart
                ? Mathf.SmoothStep(
                    0f,
                    1f,
                    Mathf.Clamp01(
                        (elapsed - thawStart) / resolvedThawDuration))
                : 0f;

        UpdateShells();
        UpdateIcicles();

        if (elapsed + 0.0001f >= totalDuration)
            StopVisual();
    }

    /// <summary>
    /// Reveals ice from hitOrigin in freezeDirection, holds it for duration,
    /// then dissolves it shortly before the crowd-control state ends.
    /// </summary>
    public bool Play(
        float duration,
        Vector3 hitOrigin,
        Vector3 direction)
    {
        RestoreHiddenDeathRenderers();
        deathShattered = false;
        ResolveResources();
        BuildShellsIfNeeded();
        if (freezeShellMaterial == null || shells.Count == 0)
        {
            Debug.LogWarning(
                "[EnemyDirectionalFreezeVfx] No compatible enemy renderer " +
                "or freeze shell material was found.",
                this);
            return false;
        }

        Vector3 safeDirection = direction;
        if (safeDirection.sqrMagnitude <= 0.0001f)
            safeDirection = transform.forward;
        safeDirection.Normalize();

        freezeOrigin = hitOrigin;
        freezeDirection = safeDirection;
        totalDuration = Mathf.Max(0.5f, duration);
        resolvedFreezeInDuration = Mathf.Min(
            Mathf.Max(0.08f, freezeInDuration),
            totalDuration * 0.42f);
        resolvedThawDuration = Mathf.Min(
            Mathf.Max(0.08f, thawDuration),
            totalDuration * 0.35f);
        freezeDistance = CalculateFreezeDistance(
            freezeOrigin,
            freezeDirection);
        CacheFrozenCapsuleBounds();

        elapsed = 0f;
        FreezeProgress = 0f;
        ThawProgress = 0f;
        icicleDropPlayed = false;
        playing = true;
        PlayCount++;

        DestroyIcicles();
        DestroyFrostParticles();
        BuildIcicles();
        BuildFrostParticles();
        SetShellsEnabled(true);
        UpdateShells();
        UpdateIcicles();
        return true;
    }

    void ResolveResources()
    {
        freezeShellMaterial ??=
            Resources.Load<Material>(FreezeShellMaterialPath);
        icicleMaterial ??= Resources.Load<Material>(IcicleMaterialPath);
        frostParticleMaterial ??=
            Resources.Load<Material>(FrostParticleMaterialPath);
        frozenShatterMaterial ??=
            Resources.Load<Material>(FrozenShatterMaterialPath);
        icicleMesh ??= CreateStraightIcicleMesh();
        shatterDebrisMesh ??= CreateIceDebrisMesh();
    }

    void BuildShellsIfNeeded()
    {
        if (shells.Count > 0)
            return;

        skinnedSources.Clear();
        SkinnedMeshRenderer[] candidates =
            GetComponentsInChildren<SkinnedMeshRenderer>(true);
        foreach (SkinnedMeshRenderer source in candidates)
        {
            if (!IsEligibleSource(source))
                continue;

            GameObject shellObject = new("FreezeShell_" + source.name);
            shellObject.hideFlags = HideFlags.DontSave;
            shellObject.layer = source.gameObject.layer;
            Transform shellTransform = shellObject.transform;
            CopySiblingTransform(source.transform, shellTransform);

            SkinnedMeshRenderer shell =
                shellObject.AddComponent<SkinnedMeshRenderer>();
            shell.sharedMesh = source.sharedMesh;
            shell.rootBone = source.rootBone;
            shell.bones = source.bones;
            shell.localBounds = source.localBounds;
            shell.quality = source.quality;
            shell.updateWhenOffscreen = true;
            shell.shadowCastingMode = ShadowCastingMode.Off;
            shell.receiveShadows = false;
            shell.lightProbeUsage = LightProbeUsage.Off;
            shell.reflectionProbeUsage = ReflectionProbeUsage.Off;
            shell.renderingLayerMask = source.renderingLayerMask;
            shell.sharedMaterials = CreateMaterialArray(
                freezeShellMaterial,
                source.sharedMesh.subMeshCount);
            shell.enabled = false;

            skinnedSources.Add(source);
            shells.Add(new ShellBinding(source, shell, shellObject));
        }

        if (shells.Count == 0)
            BuildStaticShellFallback();
    }

    void BuildStaticShellFallback()
    {
        MeshRenderer[] candidates =
            GetComponentsInChildren<MeshRenderer>(true);
        foreach (MeshRenderer source in candidates)
        {
            MeshFilter sourceFilter = source.GetComponent<MeshFilter>();
            if (!IsEligibleSource(source) ||
                sourceFilter == null ||
                sourceFilter.sharedMesh == null)
            {
                continue;
            }

            GameObject shellObject = new("FreezeShell_" + source.name);
            shellObject.hideFlags = HideFlags.DontSave;
            shellObject.layer = source.gameObject.layer;
            Transform shellTransform = shellObject.transform;
            CopySiblingTransform(source.transform, shellTransform);

            MeshFilter shellFilter = shellObject.AddComponent<MeshFilter>();
            shellFilter.sharedMesh = sourceFilter.sharedMesh;
            MeshRenderer shell = shellObject.AddComponent<MeshRenderer>();
            shell.shadowCastingMode = ShadowCastingMode.Off;
            shell.receiveShadows = false;
            shell.lightProbeUsage = LightProbeUsage.Off;
            shell.reflectionProbeUsage = ReflectionProbeUsage.Off;
            shell.renderingLayerMask = source.renderingLayerMask;
            shell.sharedMaterials = CreateMaterialArray(
                freezeShellMaterial,
                sourceFilter.sharedMesh.subMeshCount);
            shell.enabled = false;
            shells.Add(new ShellBinding(source, shell, shellObject));
        }
    }

    static bool IsEligibleSource(Renderer source)
    {
        if (source == null || source.sharedMaterial == null)
            return false;

        string objectName = source.gameObject.name;
        return
            !objectName.StartsWith("FreezeShell_", StringComparison.Ordinal) &&
            !objectName.Contains("HealthBar", StringComparison.OrdinalIgnoreCase) &&
            !objectName.Contains("Telegraph", StringComparison.OrdinalIgnoreCase) &&
            !objectName.Contains("Debug", StringComparison.OrdinalIgnoreCase) &&
            source.GetComponent<ParticleSystem>() == null;
    }

    void UpdateShells()
    {
        foreach (ShellBinding binding in shells)
        {
            if (binding.Shell == null)
                continue;

            binding.SynchronizeTransformAndPose();
            bool sourceVisible =
                binding.Source != null &&
                binding.Source.enabled &&
                binding.Source.gameObject.activeInHierarchy;
            binding.Shell.enabled = playing && sourceVisible;
            if (!binding.Shell.enabled)
                continue;

            MaterialPropertyBlock block = binding.PropertyBlock;
            block.Clear();
            block.SetVector(FreezeOriginId, freezeOrigin);
            block.SetVector(FreezeDirectionId, freezeDirection);
            block.SetFloat(FreezeDistanceId, freezeDistance);
            block.SetFloat(FreezeProgressId, FreezeProgress);
            block.SetFloat(ThawProgressId, ThawProgress);
            binding.Shell.SetPropertyBlock(block);
        }
    }

    void BuildIcicles()
    {
        if (icicleMesh == null ||
            icicleMaterial == null)
        {
            return;
        }

        surfacePoints.Clear();
        SampleBodySurfacePoints();
        if (surfacePoints.Count == 0)
            return;

        Bounds bodyBounds = CalculateIcicleBounds();
        List<SurfacePoint> anchors = new(icicleCount);
        AddDirectionalFarSideAnchors(
            bodyBounds,
            icicleCount,
            anchors);
        List<SurfacePoint> selectedPoints = new(icicleCount);
        SnapAnchorsToBodySurface(
            bodyBounds,
            anchors,
            selectedPoints);
        System.Random random = new(
            gameObject.GetInstanceID() ^ (PlayCount * 486187739));

        selectedPoints.Sort((left, right) =>
            left.Projection.CompareTo(right.Projection));
        for (int index = 0; index < selectedPoints.Count; index++)
        {
            SurfacePoint point = selectedPoints[index];
            float sequence =
                selectedPoints.Count <= 1
                    ? 0f
                    : (float)index / (selectedPoints.Count - 1);
            CreateIcicle(
                point,
                0.48f + sequence * 0.34f,
                random,
                index);
        }

        surfacePoints.Clear();
    }

    void SampleBodySurfacePoints()
    {
        foreach (ShellBinding binding in shells)
        {
            Renderer source = binding.Source;
            if (source == null ||
                !source.enabled ||
                !source.gameObject.activeInHierarchy ||
                IsWeaponRenderer(source))
            {
                continue;
            }

            if (source is SkinnedMeshRenderer skinnedSource)
            {
                if (skinnedSource.sharedMesh == null)
                    continue;
                Mesh bakedMesh = new() { name = "FreezeSurfaceSample" };
                skinnedSource.BakeMesh(bakedMesh);
                AddMeshSurfacePoints(bakedMesh, skinnedSource.transform);
                DestroyUnityObject(bakedMesh);
                continue;
            }

            MeshFilter filter = source.GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh != null)
            {
                AddMeshSurfacePoints(
                    filter.sharedMesh,
                    source.transform);
            }
        }
    }

    void AddMeshSurfacePoints(Mesh mesh, Transform meshTransform)
    {
        Vector3[] vertices = mesh.vertices;
        Vector3[] normals = mesh.normals;
        int stride = Mathf.Max(1, vertices.Length / 256);
        for (int index = 0; index < vertices.Length; index += stride)
        {
            Vector3 localNormal =
                normals.Length == vertices.Length
                    ? normals[index]
                    : (vertices[index] - mesh.bounds.center).normalized;
            AddSurfacePoint(
                meshTransform.TransformPoint(vertices[index]),
                meshTransform.TransformDirection(localNormal).normalized);
        }
    }

    void AddSurfacePoint(Vector3 worldPosition, Vector3 worldNormal)
    {
        float projection = Vector3.Dot(
            worldPosition - freezeOrigin,
            freezeDirection);
        surfacePoints.Add(new SurfacePoint(
            worldPosition,
            worldNormal,
            projection));
    }

    void AddDirectionalFarSideAnchors(
        Bounds bounds,
        int anchorCount,
        List<SurfacePoint> anchors)
    {
        Vector3 direction = freezeDirection;
        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.0001f)
            direction = transform.forward;
        direction.Normalize();

        Vector3 side = Vector3.Cross(Vector3.up, direction).normalized;
        Vector3 extents = bounds.extents;
        float forwardExtent = Mathf.Max(
            0.2f,
            Mathf.Abs(direction.x) * extents.x +
            Mathf.Abs(direction.z) * extents.z);
        float sideExtent = Mathf.Max(
            0.16f,
            Mathf.Abs(side.x) * extents.x +
            Mathf.Abs(side.z) * extents.z);
        float verticalExtent = Mathf.Max(0.45f, extents.y);
        int count = Mathf.Max(1, anchorCount);
        float goldenAngle = Mathf.PI * (3f - Mathf.Sqrt(5f));

        for (int index = 0; index < count; index++)
        {
            // A sunflower pattern avoids a visible grid while covering the
            // enemy's back-facing silhouette from feet to shoulders.
            float radius = Mathf.Lerp(
                0.48f,
                0.88f,
                Mathf.Sqrt((index + 0.5f) / count));
            float angle = index * goldenAngle;
            float sideUnit = Mathf.Cos(angle) * radius;
            float verticalUnit = Mathf.Sin(angle) * radius;
            float forwardUnit = Mathf.Sqrt(Mathf.Max(
                0.05f,
                1f - sideUnit * sideUnit -
                verticalUnit * verticalUnit));
            Vector3 worldPosition =
                bounds.center +
                direction * (forwardExtent * forwardUnit) +
                side * (sideExtent * sideUnit) +
                Vector3.up * (verticalExtent * verticalUnit);
            Vector3 worldNormal =
                direction * (forwardUnit / forwardExtent) +
                side * (sideUnit / sideExtent) +
                Vector3.up * (verticalUnit / verticalExtent);
            float projection = Vector3.Dot(
                worldPosition - freezeOrigin,
                freezeDirection);
            anchors.Add(new SurfacePoint(
                worldPosition,
                worldNormal.normalized,
                projection));
        }
    }

    void SnapAnchorsToBodySurface(
        Bounds bodyBounds,
        List<SurfacePoint> anchors,
        List<SurfacePoint> selectedPoints)
    {
        HashSet<int> usedIndices = new();
        float centerProjection = Vector3.Dot(
            bodyBounds.center - freezeOrigin,
            freezeDirection);
        float bodyWidth = Mathf.Max(
            0.25f,
            Mathf.Min(bodyBounds.size.x, bodyBounds.size.z));
        float minimumSpacingSqr =
            Mathf.Pow(bodyWidth * 0.075f, 2f);

        foreach (SurfacePoint anchor in anchors)
        {
            int bestIndex = -1;
            float bestCost = float.PositiveInfinity;

            // Pass 0 keeps spacing, pass 1 relaxes spacing, and the last pass
            // relaxes the far-half preference. A real mesh vertex is always
            // selected, so an icicle can never remain floating on the bounds.
            for (int pass = 0; pass < 3 && bestIndex < 0; pass++)
            {
                bool enforceSpacing = pass == 0;
                bool requireFarHalf = pass < 2;
                for (int index = 0; index < surfacePoints.Count; index++)
                {
                    if (usedIndices.Contains(index))
                        continue;

                    SurfacePoint candidate = surfacePoints[index];
                    if (requireFarHalf &&
                        candidate.Projection < centerProjection)
                    {
                        continue;
                    }

                    if (enforceSpacing &&
                        IsTooClose(
                            candidate.WorldPosition,
                            selectedPoints,
                            minimumSpacingSqr))
                    {
                        continue;
                    }

                    float cost = (candidate.WorldPosition -
                        anchor.WorldPosition).sqrMagnitude;
                    float normalAlignment = Mathf.Clamp01(
                        (Vector3.Dot(
                            candidate.WorldNormal,
                            freezeDirection) + 1f) * 0.5f);
                    cost += (1f - normalAlignment) * 0.02f;
                    if (cost >= bestCost)
                        continue;
                    bestCost = cost;
                    bestIndex = index;
                }
            }

            if (bestIndex < 0)
                continue;
            usedIndices.Add(bestIndex);
            selectedPoints.Add(surfacePoints[bestIndex]);
        }
    }

    static bool IsTooClose(
        Vector3 position,
        List<SurfacePoint> selectedPoints,
        float minimumSpacingSqr)
    {
        foreach (SurfacePoint selected in selectedPoints)
        {
            if ((selected.WorldPosition - position).sqrMagnitude <
                minimumSpacingSqr)
            {
                return true;
            }
        }
        return false;
    }

    void CreateIcicle(
        SurfacePoint point,
        float startProgress,
        System.Random random,
        int index)
    {
        GameObject icicleObject = new("FreezeIcicle_" + index.ToString("00"));
        icicleObject.hideFlags = HideFlags.DontSave;
        icicleObject.layer = gameObject.layer;
        Transform icicleTransform = icicleObject.transform;
        icicleTransform.SetParent(transform, false);

        // Every shard follows the single cast-to-enemy vector. Surface
        // normals must not fan the shards out in unrelated radial directions.
        Vector3 growthDirection = freezeDirection;
        // Sink the root slightly into the sampled animated surface so the
        // crystal reads as growing through the armour instead of hovering.
        icicleTransform.position =
            point.WorldPosition - growthDirection * 0.025f;
        Quaternion alignToSurface =
            Quaternion.FromToRotation(Vector3.up, growthDirection);
        Quaternion surfaceRoll =
            Quaternion.AngleAxis(
                Range(random, 0f, 360f),
                growthDirection);
        icicleTransform.rotation = surfaceRoll * alignToSurface;

        MeshFilter filter = icicleObject.AddComponent<MeshFilter>();
        filter.sharedMesh = icicleMesh;
        MeshRenderer renderer = icicleObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = icicleMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.sortingOrder = 14;

        float meshHeight = Mathf.Max(
            0.001f,
            Mathf.Max(
                icicleMesh.bounds.size.x,
                Mathf.Max(
                    icicleMesh.bounds.size.y,
                    icicleMesh.bounds.size.z)));
        float targetHeight = Range(
            random,
            minimumIcicleHeight,
            Mathf.Max(minimumIcicleHeight, maximumIcicleHeight));
        float uniformScale = targetHeight / meshHeight;
        Vector3 targetScale = new(
            uniformScale * Range(random, 0.58f, 0.78f),
            uniformScale * Range(random, 0.9f, 1.16f),
            uniformScale * Range(random, 0.58f, 0.78f));
        icicleTransform.localScale = Vector3.zero;
        icicles.Add(new IcicleBinding(
            icicleObject,
            icicleTransform,
            renderer,
            targetScale,
            startProgress));
    }

    static bool IsWeaponRenderer(Renderer renderer)
    {
        for (Transform current = renderer.transform;
             current != null;
             current = current.parent)
        {
            string objectName = current.gameObject.name;
            if (objectName.Contains(
                    "weapon",
                    StringComparison.OrdinalIgnoreCase) ||
                objectName.Contains(
                    "sword",
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    void UpdateIcicles()
    {
        float safeDropTrigger = Mathf.Max(0.05f, dropTrigger);
        if (!icicleDropPlayed && ThawProgress >= safeDropTrigger)
        {
            DropIcicles();
            return;
        }

        foreach (IcicleBinding icicle in icicles)
        {
            if (icicle.Transform == null)
                continue;

            float grow = Mathf.InverseLerp(
                icicle.StartProgress,
                Mathf.Min(1f, icicle.StartProgress + 0.18f),
                FreezeProgress);
            float easedGrow = 1f - Mathf.Pow(1f - grow, 3f);
            float releaseAnticipation =
                ThawProgress > 0f
                    ? Mathf.Sin(
                        Mathf.Clamp01(
                            ThawProgress / safeDropTrigger) *
                        Mathf.PI) * 0.05f
                    : 0f;
            icicle.Transform.localScale =
                icicle.TargetScale *
                easedGrow *
                (1f + releaseAnticipation);

            MaterialPropertyBlock block = icicle.PropertyBlock;
            block.Clear();
            block.SetFloat(OpacityId, Mathf.Clamp01(easedGrow));
            icicle.Renderer.SetPropertyBlock(block);
        }
    }

    void DropIcicles()
    {
        icicleDropPlayed = true;
        Bounds bodyBounds = CalculateIcicleBounds();
        System.Random random = new(
            gameObject.GetInstanceID() ^ (PlayCount * 48611));
        foreach (IcicleBinding icicle in icicles)
        {
            if (icicle.GameObject == null ||
                icicle.Transform == null ||
                icicle.Renderer == null)
            {
                continue;
            }

            Vector3 radial =
                icicle.Transform.position - bodyBounds.center;
            radial.y = 0f;
            if (radial.sqrMagnitude <= 0.0001f)
                radial = freezeDirection;
            radial.Normalize();
            Vector3 velocity =
                radial * Range(
                    random,
                    dropReleaseSpeed * 0.35f,
                    dropReleaseSpeed) +
                Vector3.up * Range(random, 0.04f, 0.14f);

            // Detach the exact renderer that was attached to the body. No
            // particle conversion means its mesh, material and property block
            // remain byte-for-byte identical while it falls.
            icicle.Transform.SetParent(null, true);
            icicle.GameObject.name += "_Dropped";
            droppedIcicles.Add(new DroppedIcicleBinding(
                icicle.GameObject,
                icicle.Transform,
                velocity,
                new Vector3(
                    Range(random, -220f, 220f),
                    Range(random, -280f, 280f),
                    Range(random, -220f, 220f)),
                Range(
                    random,
                    droppedCrystalLifetime * 0.9f,
                    droppedCrystalLifetime * 1.12f)));
        }

        icicles.Clear();
    }

    void BuildFrostParticles()
    {
        if (frostParticleMaterial == null)
            return;

        GameObject particleObject = new("DirectionalFreezeFrost");
        particleObject.transform.SetParent(transform, false);
        frostParticles = particleObject.AddComponent<ParticleSystem>();
        frostParticles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = frostParticles.main;
        main.duration = 0.7f;
        main.loop = false;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 0.95f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.05f, 0.18f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.3f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            -Mathf.PI,
            Mathf.PI);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(0.65f, 0.9f, 1f, 0.28f),
            new Color(0.92f, 0.98f, 1f, 0.56f));
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 28;

        ParticleSystem.EmissionModule emission = frostParticles.emission;
        emission.enabled = true;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[]
        {
            new ParticleSystem.Burst(0.05f, (short)18)
        });

        ParticleSystem.ShapeModule shape = frostParticles.shape;
        shape.enabled = true;
        SkinnedMeshRenderer source = FindLargestSkinnedSource();
        if (source != null)
        {
            shape.shapeType = ParticleSystemShapeType.SkinnedMeshRenderer;
            shape.skinnedMeshRenderer = source;
            shape.meshShapeType = ParticleSystemMeshShapeType.Vertex;
        }
        else
        {
            Bounds bounds = CalculateSourceBounds();
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = bounds.size;
            particleObject.transform.position = bounds.center;
        }

        ParticleSystem.SizeOverLifetimeModule size =
            frostParticles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 0.25f),
                new Keyframe(0.22f, 1f),
                new Keyframe(1f, 0.35f)));

        ParticleSystem.ColorOverLifetimeModule color =
            frostParticles.colorOverLifetime;
        color.enabled = true;
        Gradient fade = new();
        fade.SetKeys(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(new Color(0.52f, 0.84f, 1f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(0.72f, 0.16f),
                new GradientAlphaKey(0f, 1f)
            });
        color.color = new ParticleSystem.MinMaxGradient(fade);

        ParticleSystem.TextureSheetAnimationModule sheet =
            frostParticles.textureSheetAnimation;
        sheet.enabled = true;
        sheet.mode = ParticleSystemAnimationMode.Grid;
        sheet.numTilesX = 4;
        sheet.numTilesY = 4;
        sheet.animation = ParticleSystemAnimationType.WholeSheet;
        sheet.frameOverTime = new ParticleSystem.MinMaxCurve(
            1f,
            AnimationCurve.Linear(0f, 0f, 1f, 1f));

        ParticleSystemRenderer renderer =
            particleObject.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = frostParticleMaterial;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.sortingOrder = 15;
        frostParticles.Play(true);
    }

    float CalculateFreezeDistance(Vector3 origin, Vector3 direction)
    {
        Bounds bounds = CalculateSourceBounds();
        Vector3 extents = bounds.extents;
        float directionExtent =
            Mathf.Abs(direction.x) * extents.x +
            Mathf.Abs(direction.y) * extents.y +
            Mathf.Abs(direction.z) * extents.z;
        float centerDistance = Vector3.Dot(
            bounds.center - origin,
            direction);
        return Mathf.Max(0.5f, centerDistance + directionExtent + 0.2f);
    }

    Bounds CalculateSourceBounds()
    {
        bool initialized = false;
        Bounds bounds = new(transform.position, Vector3.one * 0.5f);
        foreach (ShellBinding binding in shells)
        {
            if (binding.Source == null)
                continue;
            if (!initialized)
            {
                bounds = binding.Source.bounds;
                initialized = true;
            }
            else
            {
                bounds.Encapsulate(binding.Source.bounds);
            }
        }
        return bounds;
    }

    Bounds CalculateIcicleBounds()
    {
        bool initialized = false;
        Bounds bounds = new(transform.position, Vector3.one * 0.5f);
        foreach (ShellBinding binding in shells)
        {
            Renderer source = binding.Source;
            if (source == null || IsWeaponRenderer(source))
                continue;

            if (!initialized)
            {
                bounds = source.bounds;
                initialized = true;
            }
            else
            {
                bounds.Encapsulate(source.bounds);
            }
        }
        return initialized ? bounds : CalculateSourceBounds();
    }

    SkinnedMeshRenderer FindLargestSkinnedSource()
    {
        SkinnedMeshRenderer largest = null;
        float largestVolume = 0f;
        foreach (SkinnedMeshRenderer source in skinnedSources)
        {
            if (source == null || source.sharedMesh == null)
                continue;
            Vector3 size = source.bounds.size;
            float volume = size.x * size.y * size.z;
            if (largest == null || volume > largestVolume)
            {
                largest = source;
                largestVolume = volume;
            }
        }
        return largest;
    }

    void StopVisual()
    {
        playing = false;
        FreezeProgress = 0f;
        ThawProgress = 0f;
        SetShellsEnabled(false);
        DestroyIcicles();
        DestroyFrostParticles();
    }

    void SetShellsEnabled(bool enabled)
    {
        foreach (ShellBinding binding in shells)
        {
            if (binding.Shell != null)
                binding.Shell.enabled = enabled;
        }
    }

    void DestroyShells()
    {
        foreach (ShellBinding binding in shells)
            DestroyUnityObject(binding.GameObject);
        shells.Clear();
        skinnedSources.Clear();
    }

    void DestroyIcicles()
    {
        foreach (IcicleBinding icicle in icicles)
        {
            if (icicle.GameObject != null)
            {
                icicle.GameObject.SetActive(false);
                DestroyUnityObject(icicle.GameObject);
            }
        }
        icicles.Clear();
    }

    void UpdateDroppedIcicles()
    {
        float deltaTime = Time.deltaTime;
        if (deltaTime <= 0f || droppedIcicles.Count == 0)
            return;

        for (int index = droppedIcicles.Count - 1; index >= 0; index--)
        {
            DroppedIcicleBinding dropped = droppedIcicles[index];
            if (dropped.GameObject == null || dropped.Transform == null)
            {
                droppedIcicles.RemoveAt(index);
                continue;
            }

            dropped.RemainingLifetime -= deltaTime;
            if (dropped.RemainingLifetime <= 0f)
            {
                DestroyUnityObject(dropped.GameObject);
                droppedIcicles.RemoveAt(index);
                continue;
            }
            if (dropped.Grounded)
                continue;

            dropped.Velocity += Physics.gravity * deltaTime;
            Vector3 displacement = dropped.Velocity * deltaTime;
            float travelDistance = displacement.magnitude;
            RaycastHit hit = default;
            bool hitGround =
                travelDistance > 0.0001f &&
                Physics.Raycast(
                    dropped.Transform.position,
                    displacement / travelDistance,
                    out hit,
                    travelDistance + 0.025f,
                    1 << GroundLayer,
                    QueryTriggerInteraction.Ignore);
            if (hitGround)
            {
                dropped.Transform.position =
                    hit.point + hit.normal * 0.018f;
                dropped.Velocity =
                    Vector3.Reflect(dropped.Velocity, hit.normal) * 0.24f;
                dropped.AngularVelocity *= 0.52f;
                if (dropped.Velocity.sqrMagnitude < 0.12f)
                {
                    dropped.Velocity = Vector3.zero;
                    dropped.AngularVelocity = Vector3.zero;
                    dropped.Grounded = true;
                }
            }
            else
            {
                dropped.Transform.position += displacement;
            }

            if (!dropped.Grounded)
            {
                dropped.Transform.Rotate(
                    dropped.AngularVelocity * deltaTime,
                    Space.World);
            }
        }
    }

    void DestroyDroppedIcicles()
    {
        foreach (DroppedIcicleBinding dropped in droppedIcicles)
        {
            if (dropped.GameObject != null)
                DestroyUnityObject(dropped.GameObject);
        }
        droppedIcicles.Clear();
    }

    void DestroyFrostParticles()
    {
        if (frostParticles == null)
            return;
        GameObject particleObject = frostParticles.gameObject;
        frostParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        frostParticles = null;
        particleObject.SetActive(false);
        DestroyUnityObject(particleObject);
    }

    void SubscribeHealth()
    {
        if (healthSubscribed)
            return;
        health ??= GetComponent<EnemyHealth>();
        if (health == null)
            return;
        health.Died += OnEnemyDied;
        healthSubscribed = true;
    }

    void UnsubscribeHealth()
    {
        if (!healthSubscribed)
            return;
        if (health != null)
            health.Died -= OnEnemyDied;
        healthSubscribed = false;
    }

    void OnEnemyDied(EnemyHealth _, DamageInfo info)
    {
        if (playing && !deathShattered)
        {
            deathShattered = true;
            PlayFrozenShatter(info);
        }
        StopVisual();
    }

    void CacheFrozenCapsuleBounds()
    {
        Collider bodyCollider = GetComponent<Collider>();
        if (bodyCollider != null &&
            bodyCollider.gameObject.activeInHierarchy &&
            bodyCollider.enabled &&
            bodyCollider.bounds.size.sqrMagnitude > 0.0001f)
        {
            frozenCapsuleBounds = bodyCollider.bounds;
            hasFrozenCapsuleBounds = true;
            return;
        }

        frozenCapsuleBounds = CalculateIcicleBounds();
        hasFrozenCapsuleBounds =
            frozenCapsuleBounds.size.sqrMagnitude > 0.0001f;
    }

    static Vector3 SampleCapsuleOffset(
        System.Random random,
        Bounds capsuleBounds)
    {
        Vector3 extents = capsuleBounds.extents;
        float radius = Mathf.Max(
            0.05f,
            Mathf.Min(extents.x, extents.z));
        float halfHeight = Mathf.Max(radius, extents.y);
        float cylinderHalfHeight = Mathf.Max(0f, halfHeight - radius);
        float y = Range(random, -halfHeight, halfHeight);
        float distanceIntoCap = Mathf.Max(
            0f,
            Mathf.Abs(y) - cylinderHalfHeight);
        float crossSectionRadius = Mathf.Sqrt(Mathf.Max(
            0f,
            radius * radius - distanceIntoCap * distanceIntoCap));
        float radialDistance =
            Mathf.Sqrt(Range(random, 0f, 1f)) * crossSectionRadius;
        float angle = Range(random, 0f, Mathf.PI * 2f);
        return new Vector3(
            Mathf.Cos(angle) * radialDistance,
            y,
            Mathf.Sin(angle) * radialDistance);
    }

    void PlayFrozenShatter(DamageInfo info)
    {
        ResolveResources();
        Bounds bounds = hasFrozenCapsuleBounds
            ? frozenCapsuleBounds
            : CalculateIcicleBounds();
        HideFrozenBody();

        Material shatterMaterial = frozenShatterMaterial != null
            ? frozenShatterMaterial
            : icicleMaterial;
        if (shatterDebrisMesh == null || shatterMaterial == null)
            return;

        GameObject shatterObject = new("FrozenEnemyShatter");
        shatterObject.hideFlags = HideFlags.DontSave;
        shatterObject.layer = gameObject.layer;
        ParticleSystem particles =
            shatterObject.AddComponent<ParticleSystem>();
        particles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = particles.main;
        main.duration = 0.12f;
        main.loop = false;
        main.playOnAwake = false;
        main.startSpeed = 0f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.45f);
        main.startSize3D = true;
        main.startSize = 1f;
        main.startColor = Color.white;
        main.gravityModifier = new ParticleSystem.MinMaxCurve(0.85f, 1.3f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        main.maxParticles = 56;
        main.stopAction = ParticleSystemStopAction.Destroy;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = false;

        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        color.color = new ParticleSystem.MinMaxGradient(
            CreateShatterAlphaGradient());

        ParticleSystem.SizeOverLifetimeModule size =
            particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 0.72f),
                new Keyframe(0.12f, 1f),
                new Keyframe(0.72f, 0.88f),
                new Keyframe(1f, 0f)));

        ParticleSystem.RotationOverLifetimeModule rotation =
            particles.rotationOverLifetime;
        rotation.enabled = true;
        rotation.separateAxes = true;
        rotation.x = new ParticleSystem.MinMaxCurve(-3f, 3f);
        rotation.y = new ParticleSystem.MinMaxCurve(-4f, 4f);
        rotation.z = new ParticleSystem.MinMaxCurve(-3f, 3f);

        ParticleSystemRenderer particleRenderer =
            shatterObject.GetComponent<ParticleSystemRenderer>();
        particleRenderer.renderMode = ParticleSystemRenderMode.Mesh;
        particleRenderer.alignment = ParticleSystemRenderSpace.World;
        particleRenderer.mesh = shatterDebrisMesh;
        particleRenderer.sharedMaterial = shatterMaterial;
        particleRenderer.enableGPUInstancing = true;
        particleRenderer.sortingOrder = 12;
        particleRenderer.shadowCastingMode = ShadowCastingMode.Off;
        particleRenderer.receiveShadows = false;
        particleRenderer.lightProbeUsage = LightProbeUsage.Off;
        particleRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        Vector3 hitDirection = info.HitDirection;
        if (hitDirection.sqrMagnitude <= 0.0001f)
            hitDirection = freezeDirection;
        hitDirection.y = Mathf.Max(0.08f, hitDirection.y);
        hitDirection.Normalize();

        float bodyScale = Mathf.Clamp(
            bounds.size.y / 2f,
            0.72f,
            1.35f);
        int shardCount = Mathf.Clamp(
            Mathf.RoundToInt(bounds.size.y * 15f),
            28,
            42);
        System.Random random = new(
            gameObject.GetInstanceID() ^ (PlayCount * 92821));

        particles.Play(false);
        for (int index = 0; index < shardCount; index++)
        {
            Vector3 offset = SampleCapsuleOffset(random, bounds);
            Vector3 radial = new(offset.x, 0f, offset.z);
            if (radial.sqrMagnitude <= 0.0001f)
            {
                float fallbackAngle =
                    Range(random, 0f, Mathf.PI * 2f);
                radial = new Vector3(
                    Mathf.Cos(fallbackAngle),
                    0f,
                    Mathf.Sin(fallbackAngle));
            }
            else
            {
                radial.Normalize();
            }
            Vector3 velocity =
                radial * Range(random, 0.7f, 1.65f) +
                hitDirection * Range(random, 0.18f, 0.5f) +
                Vector3.up * Range(random, 0.3f, 0.82f);
            float width = Range(random, 0.14f, 0.28f) * bodyScale;
            float height = Range(random, 0.18f, 0.38f) * bodyScale;
            float depth = width * Range(random, 0.68f, 1.12f);
            ParticleSystem.EmitParams emit = new()
            {
                position = bounds.center + offset,
                velocity = velocity,
                rotation3D = new Vector3(
                    Range(random, 0f, 360f),
                    Range(random, 0f, 360f),
                    Range(random, 0f, 360f)),
                startLifetime = Range(random, 0.9f, 1.45f),
                startSize3D = new Vector3(width, height, depth),
                startColor = Color.white,
                randomSeed = (uint)(index + 1)
            };
            particles.Emit(emit, 1);
        }

        // StopAction.Destroy normally removes this object after the last
        // shard dies. This is a fallback for an interrupted simulation.
        Destroy(shatterObject, 1.9f);
    }

    void HideFrozenBody()
    {
        hiddenDeathRenderers.Clear();
        foreach (ShellBinding binding in shells)
        {
            Renderer source = binding.Source;
            if (source == null || !source.enabled)
                continue;
            hiddenDeathRenderers.Add(source);
            source.enabled = false;
        }
    }

    void RestoreHiddenDeathRenderers()
    {
        foreach (Renderer source in hiddenDeathRenderers)
        {
            if (source != null)
                source.enabled = true;
        }
        hiddenDeathRenderers.Clear();
        deathShattered = false;
    }

    static Gradient CreateShatterAlphaGradient()
    {
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(
                    new Color(0.56f, 0.9f, 1f),
                    1f)
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(1f, 0.72f),
                new GradientAlphaKey(0f, 1f)
            });
        return gradient;
    }

    static Material[] CreateMaterialArray(Material material, int count)
    {
        int safeCount = Mathf.Max(1, count);
        Material[] materials = new Material[safeCount];
        for (int index = 0; index < safeCount; index++)
            materials[index] = material;
        return materials;
    }

    static Mesh CreateIceDebrisMesh()
    {
        // Reuse the chunky, uneven silhouette authored for the Dark Knight's
        // ground-impact rocks. The Sorceress ice material supplies the ice
        // noise, normal detail and emissive Fresnel, so these read as broken
        // frozen body chunks instead of thin flying icicles.
        Mesh mesh = new()
        {
            name = "FrozenEnemyDebris_RuntimeMesh",
            hideFlags = HideFlags.DontSave
        };
        Vector3[] corners =
        {
            new(-0.62f, -0.34f, -0.48f),
            new(0.53f, -0.29f, -0.57f),
            new(0.68f, -0.22f, 0.41f),
            new(-0.49f, -0.31f, 0.59f),
            new(-0.38f, 0.43f, -0.32f),
            new(0.41f, 0.51f, -0.35f),
            new(0.47f, 0.38f, 0.34f),
            new(-0.31f, 0.47f, 0.39f)
        };
        int[] faceCorners =
        {
            0, 3, 2, 1,
            4, 5, 6, 7,
            0, 1, 5, 4,
            1, 2, 6, 5,
            2, 3, 7, 6,
            3, 0, 4, 7
        };
        Vector2[] faceUvs =
        {
            new(0f, 0f),
            new(0f, 1f),
            new(1f, 1f),
            new(1f, 0f)
        };
        Vector3[] vertices = new Vector3[24];
        Vector2[] uvs = new Vector2[24];
        int[] triangles = new int[36];
        for (int face = 0; face < 6; face++)
        {
            int vertexStart = face * 4;
            int triangleStart = face * 6;
            for (int corner = 0; corner < 4; corner++)
            {
                vertices[vertexStart + corner] =
                    corners[faceCorners[vertexStart + corner]];
                uvs[vertexStart + corner] = faceUvs[corner];
            }
            triangles[triangleStart] = vertexStart;
            triangles[triangleStart + 1] = vertexStart + 1;
            triangles[triangleStart + 2] = vertexStart + 2;
            triangles[triangleStart + 3] = vertexStart;
            triangles[triangleStart + 4] = vertexStart + 2;
            triangles[triangleStart + 5] = vertexStart + 3;
        }
        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        return mesh;
    }

    static Mesh CreateStraightIcicleMesh()
    {
        const int sideCount = 7;
        const float baseRadius = 0.18f;
        const float shoulderRadius = 0.13f;
        const float shoulderHeight = 0.72f;

        List<Vector3> vertices = new(sideCount * 12);
        List<int> triangles = new(sideCount * 12);
        List<Vector2> uvs = new(sideCount * 12);
        List<Color> colors = new(sideCount * 12);
        Vector3 tip = new(0f, 1f, 0f);
        Vector3 bottomCenter = Vector3.zero;

        for (int side = 0; side < sideCount; side++)
        {
            float angle0 = side * Mathf.PI * 2f / sideCount;
            float angle1 = (side + 1) * Mathf.PI * 2f / sideCount;
            Vector3 base0 = new(
                Mathf.Cos(angle0) * baseRadius,
                0f,
                Mathf.Sin(angle0) * baseRadius);
            Vector3 base1 = new(
                Mathf.Cos(angle1) * baseRadius,
                0f,
                Mathf.Sin(angle1) * baseRadius);
            Vector3 shoulder0 = new(
                Mathf.Cos(angle0) * shoulderRadius,
                shoulderHeight,
                Mathf.Sin(angle0) * shoulderRadius);
            Vector3 shoulder1 = new(
                Mathf.Cos(angle1) * shoulderRadius,
                shoulderHeight,
                Mathf.Sin(angle1) * shoulderRadius);
            float u0 = (float)side / sideCount;
            float u1 = (float)(side + 1) / sideCount;

            AddMeshTriangle(
                vertices,
                triangles,
                uvs,
                colors,
                base0,
                shoulder1,
                base1,
                new Vector2(u0, 0f),
                new Vector2(u1, shoulderHeight),
                new Vector2(u1, 0f));
            AddMeshTriangle(
                vertices,
                triangles,
                uvs,
                colors,
                base0,
                shoulder0,
                shoulder1,
                new Vector2(u0, 0f),
                new Vector2(u0, shoulderHeight),
                new Vector2(u1, shoulderHeight));
            AddMeshTriangle(
                vertices,
                triangles,
                uvs,
                colors,
                shoulder0,
                tip,
                shoulder1,
                new Vector2(u0, shoulderHeight),
                new Vector2((u0 + u1) * 0.5f, 1f),
                new Vector2(u1, shoulderHeight));
            AddMeshTriangle(
                vertices,
                triangles,
                uvs,
                colors,
                bottomCenter,
                base0,
                base1,
                new Vector2(0.5f, 0.5f),
                Vector2.zero,
                new Vector2(1f, 1f));
        }

        Mesh mesh = new()
        {
            name = "ProceduralStraightFreezeCrystal",
            hideFlags = HideFlags.DontSave
        };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.SetUVs(0, uvs);
        mesh.SetColors(colors);
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        mesh.UploadMeshData(false);
        return mesh;
    }

    static void AddMeshTriangle(
        List<Vector3> vertices,
        List<int> triangles,
        List<Vector2> uvs,
        List<Color> colors,
        Vector3 point0,
        Vector3 point1,
        Vector3 point2,
        Vector2 uv0,
        Vector2 uv1,
        Vector2 uv2)
    {
        int firstVertex = vertices.Count;
        vertices.Add(point0);
        vertices.Add(point1);
        vertices.Add(point2);
        uvs.Add(uv0);
        uvs.Add(uv1);
        uvs.Add(uv2);
        colors.Add(Color.white);
        colors.Add(Color.white);
        colors.Add(Color.white);
        triangles.Add(firstVertex);
        triangles.Add(firstVertex + 1);
        triangles.Add(firstVertex + 2);
    }

    static void CopySiblingTransform(Transform source, Transform target)
    {
        target.SetParent(source.parent, false);
        target.localPosition = source.localPosition;
        target.localRotation = source.localRotation;
        target.localScale = source.localScale;
    }

    static float Range(
        System.Random random,
        float minimum,
        float maximum)
    {
        return Mathf.Lerp(minimum, maximum, (float)random.NextDouble());
    }

    static void DestroyUnityObject(UnityEngine.Object target)
    {
        if (target == null)
            return;
        if (Application.isPlaying)
            Destroy(target);
        else
            DestroyImmediate(target);
    }

    sealed class ShellBinding
    {
        public ShellBinding(
            Renderer source,
            Renderer shell,
            GameObject gameObject)
        {
            Source = source;
            Shell = shell;
            GameObject = gameObject;
            PropertyBlock = new MaterialPropertyBlock();
        }

        public Renderer Source { get; }
        public Renderer Shell { get; }
        public GameObject GameObject { get; }
        public MaterialPropertyBlock PropertyBlock { get; }

        public void SynchronizeTransformAndPose()
        {
            if (Source == null || Shell == null)
                return;

            Transform sourceTransform = Source.transform;
            Transform shellTransform = Shell.transform;
            if (shellTransform.parent != sourceTransform.parent)
                shellTransform.SetParent(sourceTransform.parent, false);
            shellTransform.localPosition = sourceTransform.localPosition;
            shellTransform.localRotation = sourceTransform.localRotation;
            shellTransform.localScale = sourceTransform.localScale;

            if (Source is not SkinnedMeshRenderer sourceSkinned ||
                Shell is not SkinnedMeshRenderer shellSkinned ||
                sourceSkinned.sharedMesh == null)
            {
                return;
            }

            int blendShapeCount = sourceSkinned.sharedMesh.blendShapeCount;
            for (int index = 0; index < blendShapeCount; index++)
            {
                shellSkinned.SetBlendShapeWeight(
                    index,
                    sourceSkinned.GetBlendShapeWeight(index));
            }
        }
    }

    sealed class IcicleBinding
    {
        public IcicleBinding(
            GameObject gameObject,
            Transform transform,
            MeshRenderer renderer,
            Vector3 targetScale,
            float startProgress)
        {
            GameObject = gameObject;
            Transform = transform;
            Renderer = renderer;
            TargetScale = targetScale;
            StartProgress = startProgress;
            PropertyBlock = new MaterialPropertyBlock();
        }

        public GameObject GameObject { get; }
        public Transform Transform { get; }
        public MeshRenderer Renderer { get; }
        public Vector3 TargetScale { get; }
        public float StartProgress { get; }
        public MaterialPropertyBlock PropertyBlock { get; }
    }

    sealed class DroppedIcicleBinding
    {
        public DroppedIcicleBinding(
            GameObject gameObject,
            Transform transform,
            Vector3 velocity,
            Vector3 angularVelocity,
            float remainingLifetime)
        {
            GameObject = gameObject;
            Transform = transform;
            Velocity = velocity;
            AngularVelocity = angularVelocity;
            RemainingLifetime = remainingLifetime;
        }

        public GameObject GameObject { get; }
        public Transform Transform { get; }
        public Vector3 Velocity { get; set; }
        public Vector3 AngularVelocity { get; set; }
        public float RemainingLifetime { get; set; }
        public bool Grounded { get; set; }
    }

    readonly struct SurfacePoint
    {
        public SurfacePoint(
            Vector3 worldPosition,
            Vector3 worldNormal,
            float projection)
        {
            WorldPosition = worldPosition;
            WorldNormal = worldNormal;
            Projection = projection;
        }

        public Vector3 WorldPosition { get; }
        public Vector3 WorldNormal { get; }
        public float Projection { get; }
    }
}
