using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Swept projectile with a code-built Firebolt VFX. The collision logic stays
/// independent while its travelling flames and impact reuse Vefects materials.
/// </summary>
public sealed class SorceressFireBoltProjectile : MonoBehaviour
{
    const float ImpactVisualDuration = 0.38f;
    const float BurnDuration = 5f;
    const float BurnDamagePerTick = 2f;
    const float BurnTickInterval = 1f;

    readonly RaycastHit[] hitBuffer = new RaycastHit[16];
    readonly Collider[] overlapBuffer = new Collider[48];
    readonly HashSet<EnemyHealth> damagedEnemies = new();

    GameObject instigator;
    Vector3 direction;
    float speed;
    float maximumRange;
    float collisionRadius;
    float directDamage;
    float splashDamage;
    float splashRadius;
    LayerMask collisionLayers;
    LayerMask enemyLayers;
    Material coreMaterial;
    Material shellMaterial;
    Material trailMaterial;
    GameObject burningHitPrefab;
    Material flameParticleMaterial;
    Material glowParticleMaterial;
    Material emberParticleMaterial;
    Material smokeParticleMaterial;
    SorceressSfxSet sfx;
    Transform travellingParticlesRoot;
    GameObject fireHead;
    SorceressFireBoltBillboard fireHeadBillboard;
    ParticleSystem[] travellingParticleSystems;
    TrailRenderer[] travellingTrails;
    Action<SorceressFireBoltProjectile> releaseCallback;
    float travelledDistance;
    float returnToPoolAt;
    bool initialized;
    bool visualsBuilt;
    bool returningToPool;

    static AudioClip previousImpactClip;
    static readonly Dictionary<Mesh, bool[]> weightedBoneUsageByMesh = new();
    static readonly string[] burnAnchorFallbackNames =
    {
        "spine_01",
        "spine_01.x",
        "spine"
    };
    static readonly HashSet<string> sevarogRandomBurnAnchorNames =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "neck_01",
            "clavicle_l",
            "clavicle_r",
            "upperarm_l",
            "upperarm_r"
        };
    static readonly string[] sevarogBurnAnchorFallbackNames =
    {
        "spine_03"
    };

    public bool HasImpacted { get; private set; }
    public Vector3 Direction => direction;

    public void Initialize(
        GameObject source,
        Vector3 worldDirection,
        float projectileSpeed,
        float range,
        float radius,
        float hitDamage,
        float areaDamage,
        float areaRadius,
        LayerMask projectileCollisionLayers,
        LayerMask damageableLayers,
        Material fireCoreMaterial,
        Material fireShellMaterial,
        Material fireTrailMaterial,
        GameObject fireBurningHitPrefab,
        Material fireFlameParticleMaterial,
        Material fireGlowParticleMaterial,
        Material fireEmberParticleMaterial,
        Material fireSmokeParticleMaterial,
        SorceressSfxSet sorceressSfx,
        Action<SorceressFireBoltProjectile> onRelease = null)
    {
        instigator = source;
        direction = worldDirection.normalized;
        speed = Mathf.Max(0.1f, projectileSpeed);
        maximumRange = Mathf.Max(0.5f, range);
        collisionRadius = Mathf.Max(0.01f, radius);
        directDamage = Mathf.Max(0f, hitDamage);
        splashDamage = Mathf.Max(0f, areaDamage);
        splashRadius = Mathf.Max(0f, areaRadius);
        collisionLayers = projectileCollisionLayers;
        enemyLayers = damageableLayers;
        PrepareVisuals(
            fireCoreMaterial,
            fireShellMaterial,
            fireTrailMaterial,
            fireBurningHitPrefab,
            fireFlameParticleMaterial,
            fireGlowParticleMaterial,
            fireEmberParticleMaterial,
            fireSmokeParticleMaterial,
            sorceressSfx,
            onRelease);

        travelledDistance = 0f;
        HasImpacted = false;
        returningToPool = false;
        initialized = true;
        ResetTravellingVisuals();
    }

    public void PrepareVisuals(
        Material fireCoreMaterial,
        Material fireShellMaterial,
        Material fireTrailMaterial,
        GameObject fireBurningHitPrefab,
        Material fireFlameParticleMaterial,
        Material fireGlowParticleMaterial,
        Material fireEmberParticleMaterial,
        Material fireSmokeParticleMaterial,
        SorceressSfxSet sorceressSfx,
        Action<SorceressFireBoltProjectile> onRelease)
    {
        coreMaterial = fireCoreMaterial;
        shellMaterial = fireShellMaterial;
        trailMaterial = fireTrailMaterial;
        burningHitPrefab = fireBurningHitPrefab;
        flameParticleMaterial = fireFlameParticleMaterial;
        glowParticleMaterial = fireGlowParticleMaterial;
        emberParticleMaterial = fireEmberParticleMaterial;
        smokeParticleMaterial = fireSmokeParticleMaterial;
        sfx = sorceressSfx;
        releaseCallback = onRelease;

        if (visualsBuilt)
            return;
        try
        {
            BuildVisuals();
            travellingParticleSystems =
                travellingParticlesRoot != null
                    ? travellingParticlesRoot.GetComponentsInChildren<ParticleSystem>(true)
                    : Array.Empty<ParticleSystem>();
            travellingTrails =
                travellingParticlesRoot != null
                    ? travellingParticlesRoot.GetComponentsInChildren<TrailRenderer>(true)
                    : Array.Empty<TrailRenderer>();
            visualsBuilt = true;
            StopTravellingVisualsImmediately();
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }
    }

    void Update()
    {
        if (returningToPool)
        {
            if (Time.time + 0.0001f >= returnToPoolAt)
                CompletePoolReturn();
            return;
        }

        if (!initialized || HasImpacted)
            return;

        float step = speed * Time.deltaTime;
        if (step <= 0f)
            return;

        if (TrySweep(step, out RaycastHit hit))
        {
            transform.position = hit.point;
            Impact(hit.point, hit.collider);
            return;
        }

        transform.position += direction * step;
        travelledDistance += step;
        if (travelledDistance >= maximumRange)
            Fizzle(transform.position);
    }

    bool TrySweep(float distance, out RaycastHit nearestHit)
    {
        int hitCount = Physics.SphereCastNonAlloc(
            transform.position,
            collisionRadius,
            direction,
            hitBuffer,
            distance,
            collisionLayers,
            QueryTriggerInteraction.Ignore);

        nearestHit = default;
        float nearestDistance = float.PositiveInfinity;
        bool found = false;
        for (int index = 0; index < hitCount; index++)
        {
            RaycastHit candidate = hitBuffer[index];
            if (candidate.collider == null ||
                candidate.collider.transform.IsChildOf(transform))
            {
                continue;
            }

            if (candidate.distance >= nearestDistance)
                continue;

            nearestDistance = candidate.distance;
            nearestHit = candidate;
            found = true;
        }

        return found;
    }

    void Impact(Vector3 point, Collider directCollider)
    {
        HasImpacted = true;
        damagedEnemies.Clear();

        EnemyHealth directTarget =
            directCollider != null
                ? directCollider.GetComponentInParent<EnemyHealth>()
                : null;
        if (directTarget != null && !directTarget.IsDead)
        {
            damagedEnemies.Add(directTarget);
            directTarget.TakeDamage(
                directDamage,
                new DamageInfo(
                    instigator,
                    transform.position,
                    point,
                    direction,
                    DamageType.Fire));
            CreateAttachedBurningVisual(
                directTarget,
                point);
        }

        if (splashRadius > 0f && splashDamage > 0f)
        {
            int overlapCount = Physics.OverlapSphereNonAlloc(
                point,
                splashRadius,
                overlapBuffer,
                enemyLayers,
                QueryTriggerInteraction.Ignore);
            for (int index = 0; index < overlapCount; index++)
            {
                Collider candidate = overlapBuffer[index];
                overlapBuffer[index] = null;
                if (candidate == null)
                    continue;

                EnemyHealth enemy =
                    candidate.GetComponentInParent<EnemyHealth>();
                if (enemy == null ||
                    enemy.IsDead ||
                    !damagedEnemies.Add(enemy))
                {
                    continue;
                }

                Vector3 splashHitPoint = candidate.ClosestPoint(point);
                enemy.TakeDamage(
                    splashDamage,
                    new DamageInfo(
                        instigator,
                        transform.position,
                        splashHitPoint,
                        direction,
                        DamageType.Fire));
                CreateAttachedBurningVisual(
                    enemy,
                    splashHitPoint);
            }
        }

        if (damagedEnemies.Count > 0)
            PlayImpactSound(point);

        SorceressFireBoltSubUvImpact.Spawn(point, direction);
        ReleaseTravellingParticles();
    }

    void CreateAttachedBurningVisual(
        EnemyHealth target,
        Vector3 worldHitPoint)
    {
        if (burningHitPrefab == null || target == null)
            return;

        Transform anchor = FindClosestBurnAnchor(
            target,
            worldHitPoint,
            out Vector3 anchorLocalPosition);
        SorceressAttachedBurningVfx.Spawn(
            burningHitPrefab,
            target,
            instigator,
            direction,
            anchor,
            anchorLocalPosition,
            BurnDuration,
            BurnDamagePerTick,
            BurnTickInterval);
    }

    void PlayImpactSound(Vector3 position)
    {
        SorceressSfxSet.Entry entry = sfx?.lmbImpact;
        AudioClip clip = entry?.PickExcluding(previousImpactClip);
        if (clip == null)
            return;

        previousImpactClip = clip;
        SfxPlayer.Play(
            clip,
            position,
            SfxCategory.Impact,
            entry.volume,
            entry.pitch,
            entry.pitchJitter);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetAudioHistory()
    {
        previousImpactClip = null;
        weightedBoneUsageByMesh.Clear();
    }

    static Transform FindClosestBurnAnchor(
        EnemyHealth target,
        Vector3 worldHitPoint,
        out Vector3 anchorLocalPosition)
    {
        anchorLocalPosition = Vector3.zero;
        EnemyController controller =
            target.GetComponentInParent<EnemyController>();
        Transform searchRoot = controller != null
            ? controller.transform
            : target.transform;
        bool useSevarogRandomAnchors =
            target.GetComponentInParent<SevarogBossController>() != null;
        if (useSevarogRandomAnchors)
        {
            Transform randomAnchor = FindRandomSevarogBurnAnchor(searchRoot);
            if (randomAnchor != null)
                return randomAnchor;

            Transform sevarogFallback = FindNamedBurnAnchorFallback(
                searchRoot,
                sevarogBurnAnchorFallbackNames);
            if (sevarogFallback != null)
                return sevarogFallback;

            anchorLocalPosition = GetRootTorsoLocalPosition(searchRoot);
            return searchRoot;
        }

        Transform closest = null;
        float closestDistance = float.PositiveInfinity;

        SkinnedMeshRenderer[] skins =
            searchRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        foreach (SkinnedMeshRenderer skin in skins)
        {
            if (skin == null ||
                skin.GetComponent<Cloth>() != null ||
                IsWeaponAnchor(skin.transform, searchRoot))
            {
                continue;
            }

            Transform[] bones = skin.bones;
            for (int boneIndex = 0; boneIndex < bones.Length; boneIndex++)
            {
                Transform bone = bones[boneIndex];
                if (bone == null ||
                    !HasWeightedVertices(skin, boneIndex) ||
                    IsWeaponAnchor(bone, searchRoot))
                {
                    continue;
                }

                float distance =
                    (bone.position - worldHitPoint).sqrMagnitude;
                if (distance >= closestDistance)
                    continue;

                closest = bone;
                closestDistance = distance;
            }
        }

        if (closest != null)
            return closest;

        Transform namedFallback = FindNamedBurnAnchorFallback(
            searchRoot,
            burnAnchorFallbackNames);
        if (namedFallback != null)
            return namedFallback;

        anchorLocalPosition = GetRootTorsoLocalPosition(searchRoot);
        return searchRoot;
    }

    static Transform FindRandomSevarogBurnAnchor(Transform searchRoot)
    {
        if (searchRoot == null)
            return null;

        Transform[] descendants =
            searchRoot.GetComponentsInChildren<Transform>(true);
        List<Transform> candidates = new(5);
        foreach (Transform candidate in descendants)
        {
            if (candidate != null &&
                sevarogRandomBurnAnchorNames.Contains(candidate.name))
            {
                candidates.Add(candidate);
            }
        }

        if (candidates.Count == 0)
            return null;

        return candidates[UnityEngine.Random.Range(0, candidates.Count)];
    }

    static Transform FindNamedBurnAnchorFallback(
        Transform searchRoot,
        string[] fallbackNames)
    {
        if (searchRoot == null || fallbackNames == null)
            return null;

        Transform[] descendants =
            searchRoot.GetComponentsInChildren<Transform>(true);
        foreach (string fallbackName in fallbackNames)
        {
            foreach (Transform candidate in descendants)
            {
                if (candidate != null &&
                    string.Equals(
                        candidate.name,
                        fallbackName,
                        StringComparison.OrdinalIgnoreCase) &&
                    !IsWeaponAnchor(candidate, searchRoot))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    static Vector3 GetRootTorsoLocalPosition(Transform searchRoot)
    {
        if (searchRoot == null)
            return Vector3.zero;

        CapsuleCollider capsule = searchRoot.GetComponent<CapsuleCollider>();
        if (capsule != null && capsule.enabled)
            return capsule.center;

        Collider rootCollider = searchRoot.GetComponent<Collider>();
        if (rootCollider != null && rootCollider.enabled)
        {
            return searchRoot.InverseTransformPoint(
                rootCollider.bounds.center);
        }

        return Vector3.up * 0.9f;
    }

    static bool HasWeightedVertices(
        SkinnedMeshRenderer skin,
        int boneIndex)
    {
        Mesh mesh = skin != null ? skin.sharedMesh : null;
        if (mesh == null || boneIndex < 0)
            return false;

        if (!weightedBoneUsageByMesh.TryGetValue(
                mesh,
                out bool[] weightedBones))
        {
            weightedBones = BuildWeightedBoneUsage(mesh);
            weightedBoneUsageByMesh.Add(mesh, weightedBones);
        }

        // A null entry means Unity could not expose the imported weight data.
        // Preserve the previous candidate behavior instead of losing all
        // attachment anchors for that renderer.
        return weightedBones == null ||
               boneIndex < weightedBones.Length && weightedBones[boneIndex];
    }

    static bool[] BuildWeightedBoneUsage(Mesh mesh)
    {
        try
        {
            var allBoneWeights = mesh.GetAllBoneWeights();
            int maximumBoneIndex = -1;
            for (int index = 0; index < allBoneWeights.Length; index++)
            {
                BoneWeight1 weight = allBoneWeights[index];
                if (weight.weight > 0f)
                {
                    maximumBoneIndex = Mathf.Max(
                        maximumBoneIndex,
                        weight.boneIndex);
                }
            }

            if (maximumBoneIndex < 0)
                return Array.Empty<bool>();

            bool[] weightedBones = new bool[maximumBoneIndex + 1];
            for (int index = 0; index < allBoneWeights.Length; index++)
            {
                BoneWeight1 weight = allBoneWeights[index];
                if (weight.weight > 0f)
                    weightedBones[weight.boneIndex] = true;
            }
            return weightedBones;
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                $"[SorceressFireBolt] Could not inspect bone weights for " +
                $"'{mesh.name}'. Existing bone candidates will be used. " +
                exception.Message);
            return null;
        }
    }

    static bool IsWeaponAnchor(Transform candidate, Transform searchRoot)
    {
        for (Transform current = candidate;
             current != null && current != searchRoot;
             current = current.parent)
        {
            string objectName = current.name;
            if (objectName.Contains(
                    "weapon",
                    StringComparison.OrdinalIgnoreCase) ||
                objectName.Contains(
                    "sword",
                    StringComparison.OrdinalIgnoreCase) ||
                objectName.Contains(
                    "blade",
                    StringComparison.OrdinalIgnoreCase) ||
                objectName.Contains(
                    "katana",
                    StringComparison.OrdinalIgnoreCase) ||
                objectName.Contains(
                    "dagger",
                    StringComparison.OrdinalIgnoreCase) ||
                objectName.Contains(
                    "knife",
                    StringComparison.OrdinalIgnoreCase) ||
                objectName.Contains(
                    "spear",
                    StringComparison.OrdinalIgnoreCase) ||
                objectName.Contains(
                    "staff",
                    StringComparison.OrdinalIgnoreCase) ||
                objectName.Contains(
                    "mace",
                    StringComparison.OrdinalIgnoreCase) ||
                objectName.Contains(
                    "axe",
                    StringComparison.OrdinalIgnoreCase) ||
                objectName.Contains(
                    "crossbow",
                    StringComparison.OrdinalIgnoreCase) ||
                objectName.Contains(
                    "shield",
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    void Fizzle(Vector3 point)
    {
        HasImpacted = true;
        CreateImpactVisual(point, fullImpact: false);
        ReleaseTravellingParticles();
    }

    void BuildVisuals()
    {
        CreateTexturedFireHead();
        CreateVefectsTravellingParticles();
    }

    void CreateTexturedFireHead()
    {
        GameObject head = GameObject.CreatePrimitive(PrimitiveType.Quad);
        fireHead = head;
        head.name = "FireBoltTexturedHead";
        head.transform.SetParent(transform, false);
        head.transform.localScale = new Vector3(0.3f, 0.19f, 1f);

        Collider headCollider = head.GetComponent<Collider>();
        if (headCollider != null)
            Destroy(headCollider);

        MeshRenderer renderer = head.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = trailMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.sortingOrder = 2;

        MaterialPropertyBlock properties = new();
        properties.SetVector(
            "_UvRect",
            new Vector4(0.22f, 0.44f, 0f, 0.28f));
        properties.SetColor(
            "_Color",
            new Color(1.32f, 0.92f, 0.56f, 1f));
        properties.SetFloat("_Intensity", 1.15f);
        properties.SetFloat("_Distortion", 0.34f);
        properties.SetFloat("_Erosion", 0.075f);
        properties.SetFloat("_FlowSpeed", 0.38f);
        properties.SetFloat("_FlowStrength", 0.16f);
        renderer.SetPropertyBlock(properties);

        SorceressFireBoltBillboard billboard =
            head.AddComponent<SorceressFireBoltBillboard>();
        fireHeadBillboard = billboard;
        billboard.Initialize(direction);
    }

    void CreateVefectsTravellingParticles()
    {
        GameObject root = new("FireBoltVefectsParticles");
        root.transform.SetParent(transform, false);
        travellingParticlesRoot = root.transform;

        CreateLayeredFlameTrails(root.transform);
        CreateTravellingGlow(root.transform);
        CreateTravellingEmbers(root.transform);
    }

    void CreateLayeredFlameTrails(Transform parent)
    {
        CreateFlameTrail(
            "FireBoltOuterFlameTrail",
            parent,
            0.34f,
            0.25f,
            new Color(1.05f, 0.52f, 0.22f, 1f),
            1.1f,
            0);
        CreateFlameTrail(
            "FireBoltHotCoreTrail",
            parent,
            0.14f,
            0.18f,
            new Color(1.4f, 1f, 0.62f, 1f),
            1.35f,
            1);
    }

    void CreateFlameTrail(
        string objectName,
        Transform parent,
        float headWidth,
        float trailLifetime,
        Color color,
        float intensity,
        int sortingOrder)
    {
        GameObject trailObject = new(objectName);
        trailObject.transform.SetParent(parent, false);

        TrailRenderer trail = trailObject.AddComponent<TrailRenderer>();
        trail.sharedMaterial = trailMaterial;
        trail.time = trailLifetime;
        trail.minVertexDistance = 0.045f;
        trail.widthMultiplier = headWidth;
        trail.widthCurve = new AnimationCurve(
            new Keyframe(0f, 1f),
            new Keyframe(0.3f, 0.96f),
            new Keyframe(0.72f, 0.42f),
            new Keyframe(1f, 0f));
        trail.colorGradient = CreateTrailGradient();
        trail.textureMode = LineTextureMode.Stretch;
        trail.alignment = LineAlignment.View;
        trail.numCornerVertices = 2;
        trail.numCapVertices = 2;
        trail.shadowCastingMode = ShadowCastingMode.Off;
        trail.receiveShadows = false;
        trail.generateLightingData = false;
        trail.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        trail.sortingOrder = sortingOrder;

        MaterialPropertyBlock properties = new();
        properties.SetVector(
            "_UvRect",
            new Vector4(1f, 0.52f, 0f, 0.24f));
        properties.SetColor("_Color", color);
        properties.SetFloat("_Intensity", intensity);
        properties.SetFloat(
            "_Distortion",
            sortingOrder == 0 ? 0.78f : 0.42f);
        properties.SetFloat(
            "_Erosion",
            sortingOrder == 0 ? 0.13f : 0.085f);
        properties.SetFloat(
            "_FlowSpeed",
            sortingOrder == 0 ? 0.74f : 1.05f);
        properties.SetFloat(
            "_FlowTiling",
            sortingOrder == 0 ? 1.55f : 2.05f);
        properties.SetFloat(
            "_FlowStrength",
            sortingOrder == 0 ? 0.9f : 0.72f);
        trail.SetPropertyBlock(properties);
        trail.Clear();
        trail.emitting = true;
    }

    static Gradient CreateTrailGradient()
    {
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(new Color(1f, 0.72f, 0.52f), 0.42f),
                new GradientColorKey(new Color(0.85f, 0.18f, 0.035f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(0.72f, 0.48f),
                new GradientAlphaKey(0f, 1f)
            });
        return gradient;
    }

    void CreateTravellingGlow(Transform parent)
    {
        ParticleSystem particles = CreateParticleSystem(
            "VefectsGlowCore",
            parent,
            glowParticleMaterial);
        ParticleSystem.MainModule main = particles.main;
        main.loop = true;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.1f, 0.16f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.34f, 0.46f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.startColor = new Color(1f, 0.42f, 0.05f, 0.62f);
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.maxParticles = 6;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 16f;

        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = false;

        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        color.color = CreateAlphaGradient(0.75f);
        particles.Play();
    }

    void CreateTravellingEmbers(Transform parent)
    {
        ParticleSystem particles = CreateParticleSystem(
            "VefectsEmberTail",
            parent,
            emberParticleMaterial);
        ParticleSystem.MainModule main = particles.main;
        main.loop = true;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.42f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.65f, 1.6f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.018f, 0.052f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(1f, 0.58f, 0.08f, 1f),
            new Color(1f, 0.07f, 0.006f, 0.8f));
        main.gravityModifier = -0.08f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 28;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 18f;
        emission.rateOverDistance = 1.2f;

        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 10f;
        shape.radius = 0.065f;
        shape.radiusThickness = 1f;
        particles.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);

        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        color.color = CreateAlphaGradient(1f);

        ParticleSystem.NoiseModule noise = particles.noise;
        noise.enabled = true;
        noise.quality = ParticleSystemNoiseQuality.Low;
        noise.strength = new ParticleSystem.MinMaxCurve(0.08f, 0.2f);
        noise.frequency = 1.2f;
        particles.Play();
    }

    static ParticleSystem CreateParticleSystem(
        string objectName,
        Transform parent,
        Material material)
    {
        GameObject particleObject = new(objectName);
        particleObject.transform.SetParent(parent, false);
        ParticleSystem particles =
            particleObject.AddComponent<ParticleSystem>();
        particles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystemRenderer renderer =
            particles.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.alignment = ParticleSystemRenderSpace.View;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.maxParticleSize = 0.45f;
        return particles;
    }

    static Gradient CreateAlphaGradient(float startingAlpha)
    {
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(Color.white, 1f)
            },
            new[]
            {
                new GradientAlphaKey(startingAlpha, 0f),
                new GradientAlphaKey(startingAlpha * 0.8f, 0.45f),
                new GradientAlphaKey(0f, 1f)
            });
        return gradient;
    }

    void ReleaseTravellingParticles()
    {
        initialized = false;
        if (fireHead != null)
            fireHead.SetActive(false);

        travellingParticleSystems ??= Array.Empty<ParticleSystem>();
        foreach (ParticleSystem system in travellingParticleSystems)
        {
            if (system == null)
                continue;
            system.Stop(
                true,
                ParticleSystemStopBehavior.StopEmitting);
        }

        travellingTrails ??= Array.Empty<TrailRenderer>();
        foreach (TrailRenderer trail in travellingTrails)
        {
            if (trail != null)
                trail.emitting = false;
        }

        if (releaseCallback == null)
        {
            Destroy(gameObject, 0.75f);
            return;
        }

        returningToPool = true;
        returnToPoolAt = Time.time + 0.75f;
    }

    public void StopImmediately()
    {
        initialized = false;
        HasImpacted = true;
        returningToPool = false;
        StopTravellingVisualsImmediately();
        if (releaseCallback != null)
            releaseCallback(this);
        else
            Destroy(gameObject);
    }

    void ResetTravellingVisuals()
    {
        if (fireHead != null)
            fireHead.SetActive(true);
        fireHeadBillboard?.Initialize(direction);

        travellingParticleSystems ??= Array.Empty<ParticleSystem>();
        foreach (ParticleSystem system in travellingParticleSystems)
        {
            if (system == null || !system.gameObject.activeInHierarchy)
                continue;
            system.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
            system.Play(true);
        }

        travellingTrails ??= Array.Empty<TrailRenderer>();
        foreach (TrailRenderer trail in travellingTrails)
        {
            if (trail == null)
                continue;
            trail.Clear();
            trail.emitting = true;
        }
    }

    void StopTravellingVisualsImmediately()
    {
        if (fireHead != null)
            fireHead.SetActive(false);
        travellingParticleSystems ??= Array.Empty<ParticleSystem>();
        foreach (ParticleSystem system in travellingParticleSystems)
        {
            if (system != null)
            {
                system.Stop(
                    true,
                    ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }
        travellingTrails ??= Array.Empty<TrailRenderer>();
        foreach (TrailRenderer trail in travellingTrails)
        {
            if (trail == null)
                continue;
            trail.emitting = false;
            trail.Clear();
        }
    }

    void CompletePoolReturn()
    {
        returningToPool = false;
        StopTravellingVisualsImmediately();
        releaseCallback?.Invoke(this);
    }

    void CreateImpactVisual(Vector3 point, bool fullImpact)
    {
        GameObject impact = new("SorceressFireBoltImpact");
        impact.transform.position = point;
        SorceressFireBoltImpact effect =
            impact.AddComponent<SorceressFireBoltImpact>();
        effect.Initialize(
            coreMaterial,
            flameParticleMaterial,
            glowParticleMaterial,
            emberParticleMaterial,
            smokeParticleMaterial,
            fullImpact ? splashRadius : 0.35f,
            fullImpact ? ImpactVisualDuration : 0.18f,
            fullImpact);
    }

}

/// <summary>
/// Keeps the textured FireBolt head camera-facing while its long axis follows
/// the projectile direction on screen. This avoids the hard ring produced by
/// a transparent sphere without making the head rotate independently.
/// </summary>
sealed class SorceressFireBoltBillboard : MonoBehaviour
{
    Vector3 worldDirection;
    Camera targetCamera;

    public void Initialize(Vector3 direction)
    {
        worldDirection = direction.sqrMagnitude > 0.0001f
            ? direction.normalized
            : Vector3.forward;
        FaceCamera();
    }

    void LateUpdate()
    {
        FaceCamera();
    }

    void FaceCamera()
    {
        if (targetCamera == null || !targetCamera.isActiveAndEnabled)
            targetCamera = Camera.main;
        if (targetCamera == null)
            return;

        Vector3 viewNormal = transform.position -
                             targetCamera.transform.position;
        if (viewNormal.sqrMagnitude <= 0.0001f)
            return;
        viewNormal.Normalize();

        Vector3 screenDirection = Vector3.ProjectOnPlane(
            worldDirection,
            viewNormal);
        if (screenDirection.sqrMagnitude <= 0.0001f)
            screenDirection = targetCamera.transform.right;
        screenDirection.Normalize();

        Vector3 screenUp = Vector3.Cross(
            viewNormal,
            screenDirection).normalized;
        transform.rotation = Quaternion.LookRotation(viewNormal, screenUp);
    }
}

/// <summary>
/// Keeps the short-lived attached flame upright while its position follows an
/// animated enemy bone. The source Vefects prefab was authored as world-up
/// fire, so inheriting a rotating limb would otherwise turn it sideways.
/// </summary>
sealed class SorceressAttachedBurningVfx : MonoBehaviour
{
    const int MaximumPoolSize = 16;

    static readonly Queue<SorceressAttachedBurningVfx> pool = new();
    static Transform poolRoot;

    EnemyHealth target;
    GameObject instigator;
    Vector3 hitDirection;
    float damagePerTick;
    float tickInterval;
    float nextTickAt;
    float expiresAt;
    int remainingTicks;
    ParticleSystem[] particleSystems;
    bool playing;
    bool inPool;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetPoolState()
    {
        pool.Clear();
        poolRoot = null;
    }

    public static void Prewarm(GameObject prefab, int count)
    {
        if (prefab == null)
            return;
        int targetCount = Mathf.Clamp(count, 0, MaximumPoolSize);
        while (CountValidPoolEntries() < targetCount)
        {
            SorceressAttachedBurningVfx instance = CreateInstance(prefab);
            if (instance == null)
                break;
            ReturnToPool(instance);
        }
    }

    public static SorceressAttachedBurningVfx Spawn(
        GameObject prefab,
        EnemyHealth burnTarget,
        GameObject damageInstigator,
        Vector3 damageDirection,
        Transform anchor,
        Vector3 anchorLocalPosition,
        float lifetime,
        float tickDamage,
        float damageInterval)
    {
        if (prefab == null || burnTarget == null)
            return null;

        SorceressAttachedBurningVfx instance = Acquire(prefab);
        if (instance == null)
            return null;
        instance.inPool = false;
        Transform effectTransform = instance.transform;
        effectTransform.SetParent(null, false);
        effectTransform.localScale = Vector3.one * 0.68f;
        Vector3 attachedWorldPosition = anchorLocalPosition;
        if (anchor != null)
            attachedWorldPosition = anchor.TransformPoint(anchorLocalPosition);
        effectTransform.SetPositionAndRotation(
            attachedWorldPosition,
            Quaternion.identity);
        if (anchor != null)
        {
            effectTransform.SetParent(anchor, true);
            effectTransform.localPosition = anchorLocalPosition;
        }
        instance.gameObject.SetActive(true);
        instance.Initialize(
            burnTarget,
            damageInstigator,
            damageDirection,
            lifetime,
            tickDamage,
            damageInterval);
        return instance;
    }

    static SorceressAttachedBurningVfx Acquire(GameObject prefab)
    {
        while (pool.Count > 0)
        {
            SorceressAttachedBurningVfx candidate = pool.Dequeue();
            if (candidate != null)
                return candidate;
        }
        return CreateInstance(prefab);
    }

    static SorceressAttachedBurningVfx CreateInstance(GameObject prefab)
    {
        EnsurePoolRoot();
        GameObject burning = Instantiate(prefab, poolRoot, false);
        burning.name = "SorceressFireBoltAttachedBurn_Pooled";

        foreach (Transform descendant in
                 burning.GetComponentsInChildren<Transform>(true))
        {
            string lowerName = descendant.name.ToLowerInvariant();
            if (lowerName.Contains("distortion") ||
                lowerName == "light" ||
                lowerName == "lights")
            {
                descendant.gameObject.SetActive(false);
            }
        }

        foreach (Light light in burning.GetComponentsInChildren<Light>(true))
            light.enabled = false;
        foreach (AudioSource audioSource in
                 burning.GetComponentsInChildren<AudioSource>(true))
        {
            audioSource.enabled = false;
        }

        SorceressAttachedBurningVfx lifetime =
            burning.GetComponent<SorceressAttachedBurningVfx>() ??
            burning.AddComponent<SorceressAttachedBurningVfx>();
        lifetime.particleSystems =
            burning.GetComponentsInChildren<ParticleSystem>(true);
        foreach (ParticleSystem system in lifetime.particleSystems)
        {
            system.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
            ParticleSystem.MainModule main = system.main;
            main.loop = false;
            main.playOnAwake = false;
            main.duration = 3.65f;
            main.startLifetime =
                new ParticleSystem.MinMaxCurve(0.74f, 1.35f);
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.stopAction = ParticleSystemStopAction.None;

            ParticleSystemRenderer renderer =
                system.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
            {
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
        }
        burning.SetActive(false);
        return lifetime;
    }

    public void Initialize(
        EnemyHealth burnTarget,
        GameObject damageInstigator,
        Vector3 damageDirection,
        float lifetime,
        float tickDamage,
        float damageInterval)
    {
        target = burnTarget;
        instigator = damageInstigator;
        hitDirection = damageDirection;
        damagePerTick = Mathf.Max(0f, tickDamage);
        tickInterval = Mathf.Max(0.05f, damageInterval);
        remainingTicks = Mathf.Max(
            1,
            Mathf.FloorToInt(Mathf.Max(0.1f, lifetime) / tickInterval));
        nextTickAt = Time.time + tickInterval;
        expiresAt = Time.time + Mathf.Max(0.1f, lifetime) + 0.1f;
        transform.rotation = Quaternion.identity;
        playing = true;
        particleSystems ??= GetComponentsInChildren<ParticleSystem>(true);
        foreach (ParticleSystem system in particleSystems)
        {
            if (system == null || !system.gameObject.activeInHierarchy)
                continue;
            system.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
            system.Play(false);
        }
    }

    void Update()
    {
        if (!playing)
            return;
        if (target == null || target.IsDead || Time.time >= expiresAt)
        {
            ReturnToPool(this);
            return;
        }

        while (remainingTicks > 0 && Time.time >= nextTickAt)
        {
            Vector3 point = transform.position;
            target.TakeDamage(
                damagePerTick,
                new DamageInfo(
                    instigator,
                    point,
                    point,
                    hitDirection,
                    DamageType.Fire,
                    suppressHitAudio: false,
                    suppressHitVocal: false,
                    suppressHitReaction: true));
            remainingTicks--;
            nextTickAt += tickInterval;

            if (target.IsDead || remainingTicks <= 0)
            {
                ReturnToPool(this);
                return;
            }
        }
    }

    void LateUpdate()
    {
        if (playing)
            transform.rotation = Quaternion.identity;
    }

    static void ReturnToPool(SorceressAttachedBurningVfx instance)
    {
        if (instance == null || instance.inPool)
            return;

        instance.inPool = true;
        instance.playing = false;
        instance.target = null;
        if (instance.particleSystems != null)
        {
            foreach (ParticleSystem system in instance.particleSystems)
            {
                if (system != null)
                {
                    system.Stop(
                        true,
                        ParticleSystemStopBehavior.StopEmittingAndClear);
                }
            }
        }

        if (pool.Count >= MaximumPoolSize)
        {
            Destroy(instance.gameObject);
            return;
        }
        EnsurePoolRoot();
        instance.gameObject.SetActive(false);
        instance.transform.SetParent(poolRoot, false);
        pool.Enqueue(instance);
    }

    static int CountValidPoolEntries()
    {
        int count = 0;
        foreach (SorceressAttachedBurningVfx instance in pool)
        {
            if (instance != null)
                count++;
        }
        return count;
    }

    static void EnsurePoolRoot()
    {
        if (poolRoot != null)
            return;
        GameObject root = new("SorceressAttachedBurnPool");
        root.hideFlags = HideFlags.DontSave;
        root.SetActive(false);
        poolRoot = root.transform;
    }
}

/// <summary>
/// Short collision flash built from the imported Vefects fire, glow, ash, and
/// smoke materials. The source pack contains looping fires, so the projectile
/// converts those materials into a compact one-shot ARPG impact.
/// </summary>
sealed class SorceressFireBoltImpact : MonoBehaviour
{
    MeshRenderer flashRenderer;
    MaterialPropertyBlock propertyBlock;
    float maximumDiameter;
    float duration;
    float elapsed;

    public void Initialize(
        Material flashMaterial,
        Material flameMaterial,
        Material glowMaterial,
        Material emberMaterial,
        Material smokeMaterial,
        float effectRadius,
        float effectDuration,
        bool fullImpact)
    {
        maximumDiameter = Mathf.Max(0.25f, effectRadius * 1.35f);
        duration = Mathf.Max(0.08f, effectDuration);

        GameObject flash = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        flash.name = "FireBoltImpactFlash";
        flash.transform.SetParent(transform, false);
        flash.transform.localScale = Vector3.one * 0.08f;
        Collider collider = flash.GetComponent<Collider>();
        if (collider != null)
            Destroy(collider);
        flashRenderer = flash.GetComponent<MeshRenderer>();
        flashRenderer.sharedMaterial = flashMaterial;
        flashRenderer.shadowCastingMode = ShadowCastingMode.Off;
        flashRenderer.receiveShadows = false;
        propertyBlock = new MaterialPropertyBlock();

        CreateFireBurst(flameMaterial, fullImpact);
        CreateGlowBurst(glowMaterial, fullImpact);
        CreateEmbers(emberMaterial, fullImpact ? 24 : 8, fullImpact);
        CreateSmoke(smokeMaterial, fullImpact);
        Destroy(gameObject, duration + (fullImpact ? 0.85f : 0.45f));
    }

    void Update()
    {
        if (flashRenderer == null)
            return;

        elapsed += Time.deltaTime;
        float normalized = Mathf.Clamp01(elapsed / duration);
        float expansion = 1f - Mathf.Pow(1f - normalized, 3f);
        flashRenderer.transform.localScale =
            Vector3.one * Mathf.Lerp(0.08f, maximumDiameter, expansion);
        flashRenderer.GetPropertyBlock(propertyBlock);
        propertyBlock.SetFloat(
            "_Opacity",
            Mathf.Pow(1f - normalized, 2f) * 0.72f);
        flashRenderer.SetPropertyBlock(propertyBlock);
    }

    void CreateFireBurst(Material material, bool fullImpact)
    {
        ParticleSystem particles = CreateImpactParticleSystem(
            "VefectsImpactFlames",
            material);
        ParticleSystem.MainModule main = particles.main;
        main.duration = 0.12f;
        main.startLifetime = fullImpact
            ? new ParticleSystem.MinMaxCurve(0.24f, 0.48f)
            : new ParticleSystem.MinMaxCurve(0.12f, 0.24f);
        main.startSpeed = fullImpact
            ? new ParticleSystem.MinMaxCurve(1.1f, 4.2f)
            : new ParticleSystem.MinMaxCurve(0.35f, 1.25f);
        main.startSize = fullImpact
            ? new ParticleSystem.MinMaxCurve(0.28f, 0.72f)
            : new ParticleSystem.MinMaxCurve(0.12f, 0.3f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(1f, 0.7f, 0.2f, 1f),
            new Color(1f, 0.16f, 0.015f, 0.9f));
        main.maxParticles = fullImpact ? 24 : 10;

        SetBurst(particles, fullImpact ? 20 : 7);
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = fullImpact ? 0.16f : 0.06f;
        shape.radiusThickness = 1f;

        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        color.color = CreateFireFadeGradient();

        ParticleSystem.SizeOverLifetimeModule size =
            particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 0.35f),
                new Keyframe(0.28f, 1f),
                new Keyframe(1f, 0.12f)));

        ParticleSystem.NoiseModule noise = particles.noise;
        noise.enabled = true;
        noise.quality = ParticleSystemNoiseQuality.Low;
        noise.strength = fullImpact ? 0.22f : 0.08f;
        noise.frequency = 1.8f;
        particles.Play();
    }

    void CreateGlowBurst(Material material, bool fullImpact)
    {
        ParticleSystem particles = CreateImpactParticleSystem(
            "VefectsImpactGlow",
            material);
        ParticleSystem.MainModule main = particles.main;
        main.duration = 0.08f;
        main.startLifetime = fullImpact
            ? new ParticleSystem.MinMaxCurve(0.12f, 0.24f)
            : new ParticleSystem.MinMaxCurve(0.08f, 0.14f);
        main.startSpeed = fullImpact
            ? new ParticleSystem.MinMaxCurve(0.3f, 1.5f)
            : new ParticleSystem.MinMaxCurve(0.1f, 0.4f);
        main.startSize = fullImpact
            ? new ParticleSystem.MinMaxCurve(0.45f, 1.05f)
            : new ParticleSystem.MinMaxCurve(0.2f, 0.42f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.startColor = new Color(1f, 0.38f, 0.04f, 0.7f);
        main.maxParticles = 6;

        SetBurst(particles, fullImpact ? 4 : 2);
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.04f;

        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        color.color = CreateAlphaGradient(0.7f);
        particles.Play();
    }

    void CreateEmbers(Material material, int emberCount, bool fullImpact)
    {
        ParticleSystem particles = CreateImpactParticleSystem(
            "VefectsImpactEmbers",
            material);
        ParticleSystem.MainModule main = particles.main;
        main.duration = 0.1f;
        main.startLifetime = fullImpact
            ? new ParticleSystem.MinMaxCurve(0.28f, 0.7f)
            : new ParticleSystem.MinMaxCurve(0.16f, 0.35f);
        main.startSpeed = fullImpact
            ? new ParticleSystem.MinMaxCurve(1.5f, 5.2f)
            : new ParticleSystem.MinMaxCurve(0.6f, 1.8f);
        main.startSize = fullImpact
            ? new ParticleSystem.MinMaxCurve(0.022f, 0.075f)
            : new ParticleSystem.MinMaxCurve(0.015f, 0.04f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(1f, 0.62f, 0.08f, 1f),
            new Color(1f, 0.06f, 0.004f, 0.85f));
        main.gravityModifier = 0.35f;
        main.maxParticles = Mathf.Max(emberCount, 8);

        SetBurst(particles, emberCount);
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Hemisphere;
        shape.radius = 0.12f;
        shape.radiusThickness = 1f;

        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        color.color = CreateAlphaGradient(1f);

        ParticleSystem.NoiseModule noise = particles.noise;
        noise.enabled = true;
        noise.quality = ParticleSystemNoiseQuality.Low;
        noise.strength = fullImpact ? 0.3f : 0.1f;
        noise.frequency = 1.1f;
        particles.Play();
    }

    void CreateSmoke(Material material, bool fullImpact)
    {
        ParticleSystem particles = CreateImpactParticleSystem(
            "VefectsImpactSmoke",
            material);
        ParticleSystem.MainModule main = particles.main;
        main.duration = 0.1f;
        main.startLifetime = fullImpact
            ? new ParticleSystem.MinMaxCurve(0.38f, 0.78f)
            : new ParticleSystem.MinMaxCurve(0.2f, 0.38f);
        main.startSpeed = fullImpact
            ? new ParticleSystem.MinMaxCurve(0.45f, 1.4f)
            : new ParticleSystem.MinMaxCurve(0.15f, 0.5f);
        main.startSize = fullImpact
            ? new ParticleSystem.MinMaxCurve(0.28f, 0.68f)
            : new ParticleSystem.MinMaxCurve(0.12f, 0.28f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(0.18f, 0.13f, 0.11f, 0.32f),
            new Color(0.06f, 0.045f, 0.04f, 0.18f));
        main.gravityModifier = -0.08f;
        main.maxParticles = 8;

        SetBurst(particles, fullImpact ? 6 : 2);
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Hemisphere;
        shape.radius = fullImpact ? 0.18f : 0.06f;

        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        color.color = CreateAlphaGradient(0.32f);

        ParticleSystem.SizeOverLifetimeModule size =
            particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 0.45f),
                new Keyframe(1f, 1.35f)));
        particles.Play();
    }

    ParticleSystem CreateImpactParticleSystem(
        string objectName,
        Material material)
    {
        GameObject particleObject = new(objectName);
        particleObject.transform.SetParent(transform, false);
        ParticleSystem particles =
            particleObject.AddComponent<ParticleSystem>();
        particles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = particles.main;
        main.loop = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        ParticleSystemRenderer renderer =
            particles.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.alignment = ParticleSystemRenderSpace.View;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.maxParticleSize = 0.65f;
        return particles;
    }

    static void SetBurst(ParticleSystem particles, int particleCount)
    {
        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(
            new[]
            {
                new ParticleSystem.Burst(
                    0f,
                    (short)Mathf.Clamp(particleCount, 1, short.MaxValue))
            });
    }

    static Gradient CreateFireFadeGradient()
    {
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(new Color(1f, 0.42f, 0.06f), 0.48f),
                new GradientColorKey(new Color(0.55f, 0.015f, 0f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(0.82f, 0.5f),
                new GradientAlphaKey(0f, 1f)
            });
        return gradient;
    }

    static Gradient CreateAlphaGradient(float startingAlpha)
    {
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(Color.white, 1f)
            },
            new[]
            {
                new GradientAlphaKey(startingAlpha, 0f),
                new GradientAlphaKey(startingAlpha * 0.72f, 0.45f),
                new GradientAlphaKey(0f, 1f)
            });
        return gradient;
    }
}
