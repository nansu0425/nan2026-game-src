using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Code-built target marker used while the meteor is in flight.</summary>
public sealed class SorceressMeteorTelegraph : MonoBehaviour
{
    readonly List<LineRenderer> lines = new();

    MeshRenderer centerGlowRenderer;
    MaterialPropertyBlock centerGlowProperties;
    float radius;
    float warningDuration;
    float elapsed;
    float fadeRemaining;
    bool impactCompleted;

    public float Radius => radius;

    public void Initialize(
        float effectRadius,
        float duration,
        Material lineMaterial,
        Material glowMaterial)
    {
        radius = Mathf.Max(0.1f, effectRadius);
        warningDuration = Mathf.Max(0.1f, duration);

        LineRenderer outer = SorceressMeteorVfxUtility.CreateRing(
            transform,
            "MeteorWarningOuterRing",
            lineMaterial,
            radius,
            72,
            0.085f);
        LineRenderer inner = SorceressMeteorVfxUtility.CreateRing(
            transform,
            "MeteorWarningInnerRing",
            lineMaterial,
            radius * 0.72f,
            64,
            0.045f);
        LineRenderer star = SorceressMeteorVfxUtility.CreateStar(
            transform,
            "MeteorWarningRune",
            lineMaterial,
            radius * 0.63f,
            0.035f);
        lines.Add(outer);
        lines.Add(inner);
        lines.Add(star);
        CreateTicks(lineMaterial);
        CreateCenterGlow(glowMaterial);
        SetLineAlpha(0f);
    }

    void Update()
    {
        elapsed += Time.deltaTime;
        float progress = Mathf.Clamp01(
            elapsed / Mathf.Max(warningDuration, 0.01f));

        if (!impactCompleted)
        {
            float reveal = Mathf.Clamp01(progress / 0.18f);
            float urgentPulse =
                0.74f +
                Mathf.Sin(elapsed * Mathf.Lerp(7f, 18f, progress)) * 0.18f;
            SetLineAlpha(reveal * urgentPulse);
            float scale = Mathf.Lerp(0.82f, 1f, 1f - Mathf.Pow(1f - progress, 3f));
            transform.localScale = Vector3.one * scale;
            transform.Rotate(0f, Time.deltaTime * 34f, 0f, Space.World);
            UpdateCenterGlow(progress, reveal);
            return;
        }

        fadeRemaining -= Time.deltaTime;
        float fade = Mathf.Clamp01(fadeRemaining / 0.18f);
        transform.localScale = Vector3.one * Mathf.Lerp(1.18f, 1f, fade);
        SetLineAlpha(fade);
        UpdateCenterGlow(1f, fade);
        if (fadeRemaining <= 0f)
            Destroy(gameObject);
    }

    public void CompleteImpact()
    {
        impactCompleted = true;
        fadeRemaining = 0.18f;
    }

    public void Cancel()
    {
        if (this != null)
            Destroy(gameObject);
    }

    void CreateTicks(Material material)
    {
        const int TickCount = 16;
        for (int index = 0; index < TickCount; index++)
        {
            float angle = index / (float)TickCount * Mathf.PI * 2f;
            Vector3 direction = new(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            GameObject tickObject = new($"MeteorRuneTick_{index:00}");
            tickObject.transform.SetParent(transform, false);
            LineRenderer tick = tickObject.AddComponent<LineRenderer>();
            tick.sharedMaterial = material;
            tick.useWorldSpace = false;
            tick.alignment = LineAlignment.View;
            tick.textureMode = LineTextureMode.Stretch;
            tick.positionCount = 2;
            tick.startWidth = index % 4 == 0 ? 0.075f : 0.035f;
            tick.endWidth = 0.018f;
            tick.numCapVertices = 2;
            tick.shadowCastingMode = ShadowCastingMode.Off;
            tick.receiveShadows = false;
            tick.SetPosition(0, direction * radius * 0.78f);
            tick.SetPosition(
                1,
                direction * radius * (index % 4 == 0 ? 0.98f : 0.9f));
            lines.Add(tick);
        }
    }

    void CreateCenterGlow(Material material)
    {
        GameObject glow = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        glow.name = "MeteorTargetGlow";
        glow.transform.SetParent(transform, false);
        glow.transform.localPosition = Vector3.up * 0.06f;
        glow.transform.localScale = new Vector3(
            radius * 0.72f,
            0.035f,
            radius * 0.72f);
        Collider collider = glow.GetComponent<Collider>();
        if (collider != null)
            Destroy(collider);
        centerGlowRenderer = glow.GetComponent<MeshRenderer>();
        centerGlowRenderer.sharedMaterial = material;
        centerGlowRenderer.shadowCastingMode = ShadowCastingMode.Off;
        centerGlowRenderer.receiveShadows = false;
        centerGlowProperties = new MaterialPropertyBlock();
    }

    void UpdateCenterGlow(float progress, float alpha)
    {
        if (centerGlowRenderer == null)
            return;

        centerGlowRenderer.GetPropertyBlock(centerGlowProperties);
        centerGlowProperties.SetFloat(
            "_Opacity",
            alpha * Mathf.Lerp(0.06f, 0.24f, progress));
        centerGlowRenderer.SetPropertyBlock(centerGlowProperties);
    }

    void SetLineAlpha(float alpha)
    {
        Color color = new(1f, 0.12f, 0.008f, Mathf.Clamp01(alpha));
        Color hotColor = new(1f, 0.72f, 0.08f, Mathf.Clamp01(alpha));
        for (int index = 0; index < lines.Count; index++)
        {
            LineRenderer line = lines[index];
            if (line == null)
                continue;
            line.startColor = index == 0 ? hotColor : color;
            line.endColor = color;
        }
    }
}

/// <summary>Accelerating meteor body with a released trail.</summary>
public sealed class SorceressMeteorProjectile : MonoBehaviour
{
    Vector3 startPoint;
    Vector3 targetPoint;
    Vector3 spinAxis;
    float fallDuration;
    float elapsed;
    Action<Vector3> impactCallback;
    TrailRenderer trail;
    ParticleSystem fireTail;
    Transform body;
    float bodyBaseScale = 1f;
    bool active;

    public float NormalizedFallTime =>
        Mathf.Clamp01(elapsed / Mathf.Max(fallDuration, 0.01f));

    public void Initialize(
        Vector3 start,
        Vector3 target,
        float duration,
        float diameter,
        Mesh rockMesh,
        Material rockMaterial,
        Material coreMaterial,
        Material shellMaterial,
        Material trailMaterial,
        Action<Vector3> onImpact)
    {
        startPoint = start;
        targetPoint = target;
        fallDuration = Mathf.Max(0.05f, duration);
        impactCallback = onImpact;
        spinAxis = new Vector3(0.73f, 1f, -0.38f).normalized;
        transform.position = startPoint;
        transform.rotation = Quaternion.LookRotation(
            (targetPoint - startPoint).normalized,
            Vector3.up);
        BuildBody(
            Mathf.Max(0.1f, diameter),
            rockMesh,
            rockMaterial,
            shellMaterial);
        BuildCore(coreMaterial, diameter);
        BuildTrail(trailMaterial, diameter);
        BuildLight();
        active = true;
    }

    void Update()
    {
        if (!active)
            return;

        elapsed += Time.deltaTime;
        float normalized = NormalizedFallTime;
        float accelerated = normalized * normalized;
        transform.position = Vector3.Lerp(
            startPoint,
            targetPoint,
            accelerated);
        body?.Rotate(spinAxis, Time.deltaTime * 240f, Space.Self);
        float arrivalScale = Mathf.Lerp(0.86f, 1.08f, normalized);
        if (body != null)
            body.localScale = Vector3.one * bodyBaseScale * arrivalScale;

        if (normalized >= 1f)
            Impact();
    }

    public void Cancel()
    {
        if (!active)
            return;
        active = false;
        impactCallback = null;
        Destroy(gameObject);
    }

    void Impact()
    {
        if (!active)
            return;
        active = false;
        Vector3 point = targetPoint;
        ReleaseTrail();
        Action<Vector3> callback = impactCallback;
        impactCallback = null;
        callback?.Invoke(point);
        Destroy(gameObject);
    }

    void BuildBody(
        float diameter,
        Mesh rockMesh,
        Material rockMaterial,
        Material shellMaterial)
    {
        GameObject bodyObject = new("MeteorRockBody");
        bodyObject.transform.SetParent(transform, false);
        body = bodyObject.transform;
        MeshFilter meshFilter = bodyObject.AddComponent<MeshFilter>();
        meshFilter.sharedMesh = rockMesh;
        MeshRenderer renderer = bodyObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = rockMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.On;
        renderer.receiveShadows = true;

        float largestDimension = rockMesh != null
            ? Mathf.Max(
                rockMesh.bounds.size.x,
                Mathf.Max(rockMesh.bounds.size.y, rockMesh.bounds.size.z))
            : 1f;
        bodyBaseScale = diameter / Mathf.Max(largestDimension, 0.01f);
        bodyObject.transform.localScale = Vector3.one * bodyBaseScale;

        GameObject glowShell = new("MeteorGlowShell");
        glowShell.transform.SetParent(bodyObject.transform, false);
        glowShell.transform.localScale = Vector3.one * 1.08f;
        MeshFilter glowFilter = glowShell.AddComponent<MeshFilter>();
        glowFilter.sharedMesh = rockMesh;
        MeshRenderer glowRenderer = glowShell.AddComponent<MeshRenderer>();
        glowRenderer.sharedMaterial = shellMaterial;
        glowRenderer.shadowCastingMode = ShadowCastingMode.Off;
        glowRenderer.receiveShadows = false;
    }

    void BuildCore(Material material, float diameter)
    {
        GameObject core = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        core.name = "MeteorWhiteHotCore";
        core.transform.SetParent(transform, false);
        core.transform.localPosition = Vector3.forward * diameter * 0.23f;
        core.transform.localScale = Vector3.one * diameter * 0.42f;
        Collider collider = core.GetComponent<Collider>();
        if (collider != null)
            Destroy(collider);
        MeshRenderer renderer = core.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    void BuildTrail(Material material, float diameter)
    {
        GameObject trailObject = new("MeteorFlameRibbon");
        trailObject.transform.SetParent(transform, false);
        trail = trailObject.AddComponent<TrailRenderer>();
        trail.sharedMaterial = material;
        trail.time = 0.48f;
        trail.minVertexDistance = 0.035f;
        trail.widthMultiplier = Mathf.Max(0.2f, diameter);
        trail.widthCurve = new AnimationCurve(
            new Keyframe(0f, 0f),
            new Keyframe(0.35f, 0.62f),
            new Keyframe(1f, 1f));
        trail.colorGradient = SorceressMeteorVfxUtility.CreateFireGradient();
        trail.alignment = LineAlignment.View;
        trail.textureMode = LineTextureMode.Stretch;
        trail.numCornerVertices = 3;
        trail.numCapVertices = 3;
        trail.shadowCastingMode = ShadowCastingMode.Off;
        trail.receiveShadows = false;

        GameObject particlesObject = new("MeteorFireTailParticles");
        particlesObject.transform.SetParent(transform, false);
        fireTail = particlesObject.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = fireTail.main;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.58f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.15f, 0.65f);
        main.startSize = new ParticleSystem.MinMaxCurve(
            diameter * 0.12f,
            diameter * 0.36f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(4f, 0.75f, 0.05f, 0.9f),
            new Color(1.3f, 0.015f, 0.001f, 0.55f));
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 160;
        ParticleSystem.EmissionModule emission = fireTail.emission;
        emission.rateOverTime = 82f;
        ParticleSystem.ShapeModule shape = fireTail.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = diameter * 0.22f;
        ParticleSystem.ColorOverLifetimeModule color = fireTail.colorOverLifetime;
        color.enabled = true;
        color.color = SorceressMeteorVfxUtility.CreateFireGradient();
        ParticleSystem.SizeOverLifetimeModule size = fireTail.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 1f),
                new Keyframe(1f, 0f)));
        ParticleSystemRenderer particleRenderer =
            fireTail.GetComponent<ParticleSystemRenderer>();
        particleRenderer.sharedMaterial = material;
        particleRenderer.renderMode = ParticleSystemRenderMode.Billboard;
        particleRenderer.shadowCastingMode = ShadowCastingMode.Off;
        particleRenderer.receiveShadows = false;
        fireTail.Play();
    }

    void BuildLight()
    {
        Light light = gameObject.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(1f, 0.21f, 0.025f);
        light.intensity = 7f;
        light.range = 8f;
        light.shadows = LightShadows.None;
    }

    void ReleaseTrail()
    {
        if (trail != null)
        {
            trail.emitting = false;
            trail.transform.SetParent(null, true);
            Destroy(trail.gameObject, trail.time + 0.08f);
            trail = null;
        }

        if (fireTail != null)
        {
            ParticleSystem.MainModule main = fireTail.main;
            float lifetime = main.startLifetime.constantMax;
            fireTail.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            fireTail.transform.SetParent(null, true);
            Destroy(fireTail.gameObject, lifetime + 0.1f);
            fireTail = null;
        }
    }
}

/// <summary>One-shot flash, shockwave, embers, and rock fragments.</summary>
public sealed class SorceressMeteorImpactEffect : MonoBehaviour
{
    MeshRenderer flashRenderer;
    MaterialPropertyBlock flashProperties;
    LineRenderer shockwave;
    float radius;
    float elapsed;
    const float Duration = 0.72f;

    public void Initialize(
        float effectRadius,
        Mesh rockMesh,
        Material rockMaterial,
        Material coreMaterial,
        Material shellMaterial,
        Material trailMaterial)
    {
        radius = Mathf.Max(0.1f, effectRadius);
        CreateFlash(coreMaterial);
        shockwave = SorceressMeteorVfxUtility.CreateRing(
            transform,
            "MeteorImpactShockwave",
            trailMaterial,
            0.12f,
            72,
            0.19f);
        CreateBurstParticles(trailMaterial);
        CreateDebris(rockMesh, rockMaterial);
        CreateRisingFire(trailMaterial);
        Destroy(gameObject, Duration + 1.1f);
    }

    void Update()
    {
        elapsed += Time.deltaTime;
        float normalized = Mathf.Clamp01(elapsed / Duration);
        float expansion = 1f - Mathf.Pow(1f - normalized, 3f);
        float fade = Mathf.Pow(1f - normalized, 2f);

        if (flashRenderer != null)
        {
            flashRenderer.transform.localScale =
                Vector3.one * Mathf.Lerp(0.2f, radius * 1.35f, expansion);
            flashRenderer.GetPropertyBlock(flashProperties);
            flashProperties.SetFloat("_Opacity", fade * 0.92f);
            flashRenderer.SetPropertyBlock(flashProperties);
        }

        if (shockwave != null)
        {
            SorceressMeteorVfxUtility.SetRingRadius(
                shockwave,
                Mathf.Lerp(0.12f, radius * 1.22f, expansion),
                72);
            Color color = new(1f, 0.32f, 0.025f, fade);
            shockwave.startColor = color;
            shockwave.endColor = color;
        }
    }

    void CreateFlash(Material material)
    {
        GameObject flash = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        flash.name = "MeteorImpactFlash";
        flash.transform.SetParent(transform, false);
        flash.transform.localPosition = Vector3.up * 0.18f;
        flash.transform.localScale = Vector3.one * 0.2f;
        Collider collider = flash.GetComponent<Collider>();
        if (collider != null)
            Destroy(collider);
        flashRenderer = flash.GetComponent<MeshRenderer>();
        flashRenderer.sharedMaterial = material;
        flashRenderer.shadowCastingMode = ShadowCastingMode.Off;
        flashRenderer.receiveShadows = false;
        flashProperties = new MaterialPropertyBlock();
    }

    void CreateBurstParticles(Material material)
    {
        ParticleSystem particles = gameObject.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = particles.main;
        main.loop = false;
        main.duration = 0.12f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.28f, 0.72f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(3.5f, 9f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.22f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(5f, 0.9f, 0.08f, 1f),
            new Color(1.2f, 0.01f, 0.001f, 0.7f));
        main.gravityModifier = 0.4f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 96;
        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 72) });
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Hemisphere;
        shape.radius = 0.3f;
        ParticleSystem.ColorOverLifetimeModule color = particles.colorOverLifetime;
        color.enabled = true;
        color.color = SorceressMeteorVfxUtility.CreateFireGradient();
        ParticleSystemRenderer renderer =
            particles.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        particles.Play();
    }

    void CreateDebris(Mesh rockMesh, Material rockMaterial)
    {
        GameObject debrisObject = new("MeteorRockFragments");
        debrisObject.transform.SetParent(transform, false);
        ParticleSystem debris = debrisObject.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = debris.main;
        main.loop = false;
        main.duration = 0.1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 1.05f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2.2f, 6.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.2f);
        main.startRotation3D = true;
        main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.gravityModifier = 1.8f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 32;
        ParticleSystem.EmissionModule emission = debris.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 24) });
        ParticleSystem.ShapeModule shape = debris.shape;
        shape.shapeType = ParticleSystemShapeType.Hemisphere;
        shape.radius = 0.35f;
        ParticleSystem.RotationOverLifetimeModule rotation =
            debris.rotationOverLifetime;
        rotation.enabled = true;
        rotation.x = new ParticleSystem.MinMaxCurve(-5f, 5f);
        rotation.y = new ParticleSystem.MinMaxCurve(-5f, 5f);
        rotation.z = new ParticleSystem.MinMaxCurve(-5f, 5f);
        ParticleSystemRenderer renderer =
            debris.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Mesh;
        renderer.mesh = rockMesh;
        renderer.sharedMaterial = rockMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        debris.Play();
    }

    void CreateRisingFire(Material material)
    {
        GameObject fireObject = new("MeteorImpactFireColumn");
        fireObject.transform.SetParent(transform, false);
        ParticleSystem fire = fireObject.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = fire.main;
        main.loop = false;
        main.duration = 0.32f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.28f, 0.62f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2f, 5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.55f, 1.4f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(3f, 0.25f, 0.01f, 0.8f),
            new Color(1.2f, 0.015f, 0.001f, 0.45f));
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 72;
        ParticleSystem.EmissionModule emission = fire.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 52) });
        ParticleSystem.ShapeModule shape = fire.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.radius = radius * 0.42f;
        shape.angle = 16f;
        ParticleSystemRenderer renderer =
            fire.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        fire.Play();
    }
}

/// <summary>Lingering fire field and repeated damage ticks.</summary>
public sealed class SorceressBurningGround : MonoBehaviour
{
    const int HitBufferSize = 96;
    readonly Collider[] hitBuffer = new Collider[HitBufferSize];
    readonly HashSet<EnemyHealth> tickHitEnemies = new();

    GameObject instigator;
    LayerMask enemyLayers;
    float radius;
    float duration;
    float tickInterval;
    float tickDamage;
    float startedAt;
    float nextTickAt;
    MeshRenderer groundRenderer;
    MaterialPropertyBlock groundProperties;
    LineRenderer edgeRing;
    ParticleSystem flames;

    public int DamageTickCount { get; private set; }
    public float Radius => radius;
    public float Duration => duration;

    public void Initialize(
        GameObject source,
        float effectRadius,
        float effectDuration,
        float damageInterval,
        float damagePerTick,
        LayerMask damageableLayers,
        Material groundMaterial,
        Material coreMaterial,
        Material shellMaterial,
        Material particleMaterial)
    {
        instigator = source;
        radius = Mathf.Max(0.1f, effectRadius);
        duration = Mathf.Max(0.1f, effectDuration);
        tickInterval = Mathf.Max(0.05f, damageInterval);
        tickDamage = Mathf.Max(0f, damagePerTick);
        enemyLayers = damageableLayers;
        startedAt = Time.time;
        nextTickAt = startedAt + tickInterval;

        CreateGroundDisc(groundMaterial, shellMaterial);
        edgeRing = SorceressMeteorVfxUtility.CreateRing(
            transform,
            "BurningGroundEdge",
            particleMaterial,
            radius,
            72,
            0.08f);
        CreateFlames(particleMaterial);
        CreateHotSpots(coreMaterial);
        Destroy(gameObject, duration + 0.35f);
    }

    void Update()
    {
        float age = Mathf.Max(0f, Time.time - startedAt);
        float normalized = Mathf.Clamp01(age / Mathf.Max(duration, 0.01f));
        float fade = normalized < 0.78f
            ? 1f
            : Mathf.Clamp01((1f - normalized) / 0.22f);
        float pulse = 0.72f + Mathf.Sin(age * 9f) * 0.12f;

        if (groundRenderer != null)
        {
            groundRenderer.GetPropertyBlock(groundProperties);
            groundProperties.SetFloat("_Opacity", fade * 0.32f * pulse);
            groundRenderer.SetPropertyBlock(groundProperties);
        }
        if (edgeRing != null)
        {
            Color color = new(1f, 0.14f, 0.005f, fade * pulse);
            edgeRing.startColor = color;
            edgeRing.endColor = color;
            edgeRing.transform.Rotate(0f, Time.deltaTime * -12f, 0f);
        }

        while (Time.time + 0.0001f >= nextTickAt &&
               nextTickAt <= startedAt + duration + 0.0001f)
        {
            ApplyDamageTick();
            nextTickAt += tickInterval;
        }

        if (normalized >= 1f && flames != null && flames.isEmitting)
            flames.Stop(true, ParticleSystemStopBehavior.StopEmitting);
    }

    void ApplyDamageTick()
    {
        DamageTickCount++;
        if (tickDamage <= 0f)
            return;

        tickHitEnemies.Clear();
        int hitCount = Physics.OverlapSphereNonAlloc(
            transform.position,
            radius,
            hitBuffer,
            enemyLayers,
            QueryTriggerInteraction.Ignore);
        for (int index = 0; index < hitCount; index++)
        {
            Collider candidate = hitBuffer[index];
            hitBuffer[index] = null;
            if (candidate == null)
                continue;
            EnemyHealth enemy =
                candidate.GetComponentInParent<EnemyHealth>();
            if (enemy == null ||
                enemy.IsDead ||
                !tickHitEnemies.Add(enemy))
            {
                continue;
            }

            Vector3 hitPoint = candidate.ClosestPoint(transform.position);
            Vector3 direction = hitPoint - transform.position;
            direction.y = 0f;
            enemy.TakeDamage(
                tickDamage,
                new DamageInfo(
                    instigator,
                    transform.position,
                    hitPoint,
                    direction));
        }
    }

    void CreateGroundDisc(Material groundMaterial, Material glowMaterial)
    {
        GameObject disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        disc.name = "MeteorScorchedGround";
        disc.transform.SetParent(transform, false);
        disc.transform.localPosition = Vector3.up * 0.025f;
        disc.transform.localScale = new Vector3(radius * 2f, 0.012f, radius * 2f);
        Collider collider = disc.GetComponent<Collider>();
        if (collider != null)
            Destroy(collider);
        groundRenderer = disc.GetComponent<MeshRenderer>();
        // The source rock material is intentionally not used on the flat disc:
        // its tiled stone texture reads as a solid platform from quarter view.
        groundRenderer.sharedMaterial = glowMaterial;
        groundRenderer.shadowCastingMode = ShadowCastingMode.Off;
        groundRenderer.receiveShadows = false;
        groundProperties = new MaterialPropertyBlock();
    }

    void CreateFlames(Material material)
    {
        GameObject flamesObject = new("BurningGroundFlames");
        flamesObject.transform.SetParent(transform, false);
        flames = flamesObject.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = flames.main;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.24f, 0.68f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.35f, 1.35f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.16f, 0.58f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(3.5f, 0.45f, 0.025f, 0.85f),
            new Color(1.2f, 0.012f, 0.001f, 0.45f));
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 160;
        ParticleSystem.EmissionModule emission = flames.emission;
        emission.rateOverTime = Mathf.Lerp(30f, 56f, Mathf.Clamp01(radius / 4f));
        ParticleSystem.ShapeModule shape = flames.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = radius * 0.88f;
        ParticleSystem.VelocityOverLifetimeModule velocity =
            flames.velocityOverLifetime;
        velocity.enabled = true;
        // Unity requires all three velocity axes to use the same curve mode.
        velocity.x = new ParticleSystem.MinMaxCurve(0f, 0f);
        velocity.y = new ParticleSystem.MinMaxCurve(0.45f, 1.5f);
        velocity.z = new ParticleSystem.MinMaxCurve(0f, 0f);
        ParticleSystem.ColorOverLifetimeModule color = flames.colorOverLifetime;
        color.enabled = true;
        color.color = SorceressMeteorVfxUtility.CreateFireGradient();
        ParticleSystem.SizeOverLifetimeModule size = flames.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 0.2f),
                new Keyframe(0.35f, 1f),
                new Keyframe(1f, 0f)));
        ParticleSystemRenderer renderer =
            flames.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        flames.Play();
    }

    void CreateHotSpots(Material material)
    {
        const int HotSpotCount = 7;
        for (int index = 0; index < HotSpotCount; index++)
        {
            float angle = index / (float)HotSpotCount * Mathf.PI * 2f + 0.37f;
            float distance = radius * (0.18f + 0.09f * (index % 4));
            GameObject hotSpot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            hotSpot.name = $"BurningGroundHotSpot_{index:00}";
            hotSpot.transform.SetParent(transform, false);
            hotSpot.transform.localPosition = new Vector3(
                Mathf.Cos(angle) * distance,
                0.045f,
                Mathf.Sin(angle) * distance);
            float size = radius * (0.08f + 0.018f * (index % 3));
            hotSpot.transform.localScale = new Vector3(size, 0.028f, size);
            Collider collider = hotSpot.GetComponent<Collider>();
            if (collider != null)
                Destroy(collider);
            MeshRenderer renderer = hotSpot.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
    }
}

static class SorceressMeteorVfxUtility
{
    public static LineRenderer CreateRing(
        Transform parent,
        string objectName,
        Material material,
        float radius,
        int segmentCount,
        float width)
    {
        GameObject ringObject = new(objectName);
        ringObject.transform.SetParent(parent, false);
        LineRenderer ring = ringObject.AddComponent<LineRenderer>();
        ring.sharedMaterial = material;
        ring.useWorldSpace = false;
        ring.loop = true;
        ring.alignment = LineAlignment.View;
        ring.textureMode = LineTextureMode.Stretch;
        ring.startWidth = width;
        ring.endWidth = width;
        ring.numCornerVertices = 2;
        ring.numCapVertices = 2;
        ring.shadowCastingMode = ShadowCastingMode.Off;
        ring.receiveShadows = false;
        SetRingRadius(ring, radius, segmentCount);
        return ring;
    }

    public static void SetRingRadius(
        LineRenderer ring,
        float radius,
        int segmentCount)
    {
        if (ring == null)
            return;
        int count = Mathf.Max(12, segmentCount);
        ring.positionCount = count;
        for (int index = 0; index < count; index++)
        {
            float angle = index / (float)count * Mathf.PI * 2f;
            ring.SetPosition(
                index,
                new Vector3(
                    Mathf.Cos(angle) * radius,
                    0f,
                    Mathf.Sin(angle) * radius));
        }
    }

    public static LineRenderer CreateStar(
        Transform parent,
        string objectName,
        Material material,
        float radius,
        float width)
    {
        GameObject starObject = new(objectName);
        starObject.transform.SetParent(parent, false);
        LineRenderer star = starObject.AddComponent<LineRenderer>();
        star.sharedMaterial = material;
        star.useWorldSpace = false;
        star.loop = false;
        star.alignment = LineAlignment.View;
        star.textureMode = LineTextureMode.Stretch;
        star.startWidth = width;
        star.endWidth = width;
        star.numCornerVertices = 2;
        star.numCapVertices = 2;
        star.shadowCastingMode = ShadowCastingMode.Off;
        star.receiveShadows = false;
        star.positionCount = 6;
        int[] order = { 0, 2, 4, 1, 3, 0 };
        for (int index = 0; index < order.Length; index++)
        {
            float angle =
                order[index] / 5f * Mathf.PI * 2f - Mathf.PI * 0.5f;
            star.SetPosition(
                index,
                new Vector3(
                    Mathf.Cos(angle) * radius,
                    0.006f,
                    Mathf.Sin(angle) * radius));
        }
        return star;
    }

    public static Gradient CreateFireGradient()
    {
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(5f, 1.1f, 0.15f), 0f),
                new GradientColorKey(new Color(3f, 0.3f, 0.018f), 0.45f),
                new GradientColorKey(new Color(0.45f, 0.005f, 0.001f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(0.78f, 0.42f),
                new GradientAlphaKey(0f, 1f),
            });
        return gradient;
    }
}
