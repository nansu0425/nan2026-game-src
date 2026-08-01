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
    const int MeteorBodySubdivisions = 4;
    const string SmokeGMaterialResourcePath =
        "VFX/Meteor/Materials/M_SorceressMeteor_Smoke_G";
    const string SmokeWispMaterialResourcePath =
        "VFX/Meteor/Materials/M_SorceressMeteor_Smoke_Wisp";

    static Mesh cachedMeteorBodyMesh;

    Vector3 startPoint;
    Vector3 targetPoint;
    Vector3 spinAxis;
    float fallDuration;
    float elapsed;
    Action<Vector3> impactCallback;
    readonly List<ParticleSystem> fallParticles = new();
    readonly List<ParticleSystem> hotSmokeVariants = new();
    ParticleSystem denseSmoke;
    Transform body;
    float bodyBaseScale = 1f;
    float visualDiameter = 1f;
    float smokeSpacing;
    float distanceUntilNextSmoke;
    int emittedSmokeGroups;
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
        Material smokeMaterial,
        Material fireMaterial,
        Material emberMaterial,
        Action<Vector3> onImpact)
    {
        startPoint = start;
        targetPoint = target;
        fallDuration = Mathf.Max(0.05f, duration);
        visualDiameter = Mathf.Max(0.1f, diameter);
        impactCallback = onImpact;
        spinAxis = new Vector3(0.73f, 1f, -0.38f).normalized;
        transform.position = startPoint;
        transform.rotation = Quaternion.LookRotation(
            (targetPoint - startPoint).normalized,
            Vector3.up);
        BuildBody(
            visualDiameter,
            rockMesh,
            rockMaterial,
            shellMaterial);
        BuildCore(coreMaterial, visualDiameter);
        BuildFallEffects(
            smokeMaterial,
            fireMaterial,
            emberMaterial,
            visualDiameter);
        smokeSpacing = Mathf.Max(0.42f, visualDiameter * 0.42f);
        distanceUntilNextSmoke = 0f;
        emittedSmokeGroups = 0;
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
        Vector3 previousPosition = transform.position;
        Vector3 nextPosition = Vector3.Lerp(
            startPoint,
            targetPoint,
            accelerated);
        EmitLayeredSmoke(previousPosition, nextPosition);
        transform.position = nextPosition;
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
        ReleaseFallEffects();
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
        Mesh visualMesh = GetOrCreateMeteorBodyMesh();
        if (visualMesh == null)
            visualMesh = rockMesh;

        GameObject bodyObject = new("MeteorRockBody");
        bodyObject.transform.SetParent(transform, false);
        body = bodyObject.transform;
        MeshFilter meshFilter = bodyObject.AddComponent<MeshFilter>();
        meshFilter.sharedMesh = visualMesh;
        MeshRenderer renderer = bodyObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = rockMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.On;
        renderer.receiveShadows = true;

        float largestDimension = visualMesh != null
            ? Mathf.Max(
                visualMesh.bounds.size.x,
                Mathf.Max(
                    visualMesh.bounds.size.y,
                    visualMesh.bounds.size.z))
            : 1f;
        bodyBaseScale = diameter / Mathf.Max(largestDimension, 0.01f);
        bodyObject.transform.localScale = Vector3.one * bodyBaseScale;

        GameObject glowShell = new("MeteorGlowShell");
        glowShell.transform.SetParent(bodyObject.transform, false);
        glowShell.transform.localScale = Vector3.one * 1.018f;
        MeshFilter glowFilter = glowShell.AddComponent<MeshFilter>();
        glowFilter.sharedMesh = visualMesh;
        MeshRenderer glowRenderer = glowShell.AddComponent<MeshRenderer>();
        glowRenderer.sharedMaterial = shellMaterial;
        glowRenderer.shadowCastingMode = ShadowCastingMode.Off;
        glowRenderer.receiveShadows = false;
    }

    static Mesh GetOrCreateMeteorBodyMesh()
    {
        if (cachedMeteorBodyMesh != null)
            return cachedMeteorBodyMesh;

        List<Vector3> sphereVertices = CreateIcosahedronVertices();
        List<int> sphereTriangles = CreateIcosahedronTriangles();
        for (int level = 0; level < MeteorBodySubdivisions; level++)
        {
            Dictionary<ulong, int> midpointCache = new();
            List<int> subdivided = new(sphereTriangles.Count * 4);
            for (int index = 0; index < sphereTriangles.Count; index += 3)
            {
                int a = sphereTriangles[index];
                int b = sphereTriangles[index + 1];
                int c = sphereTriangles[index + 2];
                int ab = GetMidpointIndex(
                    a,
                    b,
                    sphereVertices,
                    midpointCache);
                int bc = GetMidpointIndex(
                    b,
                    c,
                    sphereVertices,
                    midpointCache);
                int ca = GetMidpointIndex(
                    c,
                    a,
                    sphereVertices,
                    midpointCache);

                AddTriangle(subdivided, a, ab, ca);
                AddTriangle(subdivided, b, bc, ab);
                AddTriangle(subdivided, c, ca, bc);
                AddTriangle(subdivided, ab, bc, ca);
            }
            sphereTriangles = subdivided;
        }

        List<Vector3> vertices = new(sphereTriangles.Count);
        List<Vector3> normals = new(sphereTriangles.Count);
        List<Vector2> uvs = new(sphereTriangles.Count);
        List<int> triangles = new(sphereTriangles.Count);
        for (int index = 0; index < sphereTriangles.Count; index += 3)
        {
            Vector3 directionA =
                sphereVertices[sphereTriangles[index]].normalized;
            Vector3 directionB =
                sphereVertices[sphereTriangles[index + 1]].normalized;
            Vector3 directionC =
                sphereVertices[sphereTriangles[index + 2]].normalized;
            Vector2 uvA = CreateSphericalUv(directionA);
            Vector2 uvB = CreateSphericalUv(directionB);
            Vector2 uvC = CreateSphericalUv(directionC);
            UnwrapTriangleSeam(ref uvA, ref uvB, ref uvC);

            AddMeteorVertex(vertices, normals, uvs, directionA, uvA);
            AddMeteorVertex(vertices, normals, uvs, directionB, uvB);
            AddMeteorVertex(vertices, normals, uvs, directionC, uvC);
            int first = vertices.Count - 3;
            AddTriangle(triangles, first, first + 1, first + 2);
        }

        Mesh mesh = new()
        {
            name = "SorceressMeteor_IrregularSphere_Runtime",
            hideFlags = HideFlags.DontSave,
        };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(triangles, 0, true);
        mesh.RecalculateBounds();
        mesh.UploadMeshData(true);
        cachedMeteorBodyMesh = mesh;
        return cachedMeteorBodyMesh;
    }

    static List<Vector3> CreateIcosahedronVertices()
    {
        float goldenRatio = (1f + Mathf.Sqrt(5f)) * 0.5f;
        List<Vector3> vertices = new()
        {
            new Vector3(-1f, goldenRatio, 0f),
            new Vector3(1f, goldenRatio, 0f),
            new Vector3(-1f, -goldenRatio, 0f),
            new Vector3(1f, -goldenRatio, 0f),
            new Vector3(0f, -1f, goldenRatio),
            new Vector3(0f, 1f, goldenRatio),
            new Vector3(0f, -1f, -goldenRatio),
            new Vector3(0f, 1f, -goldenRatio),
            new Vector3(goldenRatio, 0f, -1f),
            new Vector3(goldenRatio, 0f, 1f),
            new Vector3(-goldenRatio, 0f, -1f),
            new Vector3(-goldenRatio, 0f, 1f),
        };
        for (int index = 0; index < vertices.Count; index++)
            vertices[index] = vertices[index].normalized;
        return vertices;
    }

    static List<int> CreateIcosahedronTriangles()
    {
        return new List<int>
        {
            0, 11, 5,
            0, 5, 1,
            0, 1, 7,
            0, 7, 10,
            0, 10, 11,
            1, 5, 9,
            5, 11, 4,
            11, 10, 2,
            10, 7, 6,
            7, 1, 8,
            3, 9, 4,
            3, 4, 2,
            3, 2, 6,
            3, 6, 8,
            3, 8, 9,
            4, 9, 5,
            2, 4, 11,
            6, 2, 10,
            8, 6, 7,
            9, 8, 1,
        };
    }

    static int GetMidpointIndex(
        int first,
        int second,
        List<Vector3> vertices,
        Dictionary<ulong, int> cache)
    {
        uint smaller = (uint)Mathf.Min(first, second);
        uint larger = (uint)Mathf.Max(first, second);
        ulong key = ((ulong)smaller << 32) | larger;
        if (cache.TryGetValue(key, out int cachedIndex))
            return cachedIndex;

        Vector3 midpoint =
            ((vertices[first] + vertices[second]) * 0.5f).normalized;
        int index = vertices.Count;
        vertices.Add(midpoint);
        cache.Add(key, index);
        return index;
    }

    static void AddTriangle(
        List<int> triangles,
        int first,
        int second,
        int third)
    {
        triangles.Add(first);
        triangles.Add(second);
        triangles.Add(third);
    }

    static void AddMeteorVertex(
        List<Vector3> vertices,
        List<Vector3> normals,
        List<Vector2> uvs,
        Vector3 direction,
        Vector2 uv)
    {
        Vector3 position = CreateMeteorPosition(direction);
        vertices.Add(position);
        normals.Add(CreateMeteorNormal(direction, position));
        uvs.Add(uv);
    }

    static Vector3 CreateMeteorPosition(Vector3 direction)
    {
        float radius = CreateMeteorRadius(direction);
        return Vector3.Scale(
            direction * radius,
            new Vector3(1f, 0.94f, 0.9f));
    }

    static Vector3 CreateMeteorNormal(
        Vector3 direction,
        Vector3 position)
    {
        Vector3 reference = Mathf.Abs(direction.y) < 0.92f
            ? Vector3.up
            : Vector3.right;
        Vector3 tangent = Vector3.Cross(reference, direction).normalized;
        Vector3 bitangent = Vector3.Cross(direction, tangent).normalized;
        const float NormalSampleStep = 0.008f;
        Vector3 tangentPoint = CreateMeteorPosition(
            (direction + tangent * NormalSampleStep).normalized);
        Vector3 bitangentPoint = CreateMeteorPosition(
            (direction + bitangent * NormalSampleStep).normalized);
        Vector3 normal = Vector3.Cross(
            tangentPoint - position,
            bitangentPoint - position).normalized;
        if (Vector3.Dot(normal, direction) < 0f)
            normal = -normal;
        return normal;
    }

    static float CreateMeteorRadius(Vector3 direction)
    {
        float broadNoise = Mathf.Sin(
            direction.x * 4.73f +
            direction.y * 7.19f -
            direction.z * 5.41f);
        float mediumNoise = Mathf.Sin(
            direction.x * 11.17f -
            direction.y * 8.63f +
            direction.z * 13.37f);
        float fineNoise = Mathf.Cos(
            direction.x * 19.31f +
            direction.y * 17.53f +
            direction.z * 15.79f);
        float radius =
            1f +
            broadNoise * 0.075f +
            mediumNoise * 0.038f +
            fineNoise * 0.018f;

        radius -= CreateCrater(
            direction,
            new Vector3(0.42f, 0.22f, 0.88f).normalized,
            0.055f,
            0.065f);
        radius -= CreateCrater(
            direction,
            new Vector3(-0.68f, 0.62f, -0.39f).normalized,
            0.038f,
            0.045f);
        return radius;
    }

    static float CreateCrater(
        Vector3 direction,
        Vector3 center,
        float angularSize,
        float depth)
    {
        float distance = 1f - Vector3.Dot(direction, center);
        float normalized = Mathf.Clamp01(distance / angularSize);
        float bowl = 1f - Mathf.SmoothStep(0f, 1f, normalized);
        return bowl * bowl * depth;
    }

    static Vector2 CreateSphericalUv(Vector3 direction)
    {
        return new Vector2(
            Mathf.Atan2(direction.z, direction.x) /
                (Mathf.PI * 2f) + 0.5f,
            Mathf.Asin(Mathf.Clamp(direction.y, -1f, 1f)) /
                Mathf.PI + 0.5f);
    }

    static void UnwrapTriangleSeam(
        ref Vector2 first,
        ref Vector2 second,
        ref Vector2 third)
    {
        float minimum = Mathf.Min(first.x, Mathf.Min(second.x, third.x));
        float maximum = Mathf.Max(first.x, Mathf.Max(second.x, third.x));
        if (maximum - minimum <= 0.5f)
            return;
        if (first.x < 0.5f)
            first.x += 1f;
        if (second.x < 0.5f)
            second.x += 1f;
        if (third.x < 0.5f)
            third.x += 1f;
    }

    void BuildCore(Material material, float diameter)
    {
        GameObject core = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        core.name = "MeteorWhiteHotCore";
        core.transform.SetParent(transform, false);
        core.transform.localPosition = Vector3.forward * diameter * 0.23f;
        core.transform.localScale = Vector3.one * diameter * 0.32f;
        Collider collider = core.GetComponent<Collider>();
        if (collider != null)
            Destroy(collider);
        MeshRenderer renderer = core.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    void BuildFallEffects(
        Material smokeMaterial,
        Material fireMaterial,
        Material emberMaterial,
        float diameter)
    {
        CreateLeadingFire(fireMaterial, diameter);
        CreateDenseSmoke(smokeMaterial, diameter);
        CreateHotSmokeVariants(smokeMaterial, diameter);
        CreateFireWake(fireMaterial, diameter);
        CreateEmbers(emberMaterial, diameter);
    }

    void CreateLeadingFire(Material material, float diameter)
    {
        ParticleSystem particles = CreateFallParticleSystem(
            "MeteorLeadingFire",
            material,
            Vector3.forward * diameter * 0.34f,
            sortingFudge: -3f);
        ParticleSystem.MainModule main = particles.main;
        main.loop = true;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.09f, 0.16f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0f, 0.16f);
        main.startSize = new ParticleSystem.MinMaxCurve(
            diameter * 0.72f,
            diameter * 1.02f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.startColor = Color.white;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.maxParticles = 12;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 26f;
        emission.rateOverDistance = 0f;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = diameter * 0.13f;
        shape.radiusThickness = 1f;
        ParticleSystem.SizeOverLifetimeModule size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 0.72f),
                new Keyframe(0.3f, 1f),
                new Keyframe(1f, 0.45f)));
        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        color.color = CreateFireFadeGradient(1f);
        ConfigureTextureSheetAnimation(
            particles,
            columns: 6,
            rows: 6,
            frameTravel: 0.42f);
        particles.Play();
    }

    void CreateDenseSmoke(Material material, float diameter)
    {
        denseSmoke = CreateFallParticleSystem(
            "MeteorDenseSmokeClumps",
            material,
            -Vector3.forward * diameter * 0.18f,
            sortingFudge: 1.5f);
        ParticleSystem particles = denseSmoke;
        ParticleSystem.MainModule main = particles.main;
        main.loop = true;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.95f, 1.45f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.04f, 0.22f);
        main.startSize = new ParticleSystem.MinMaxCurve(
            diameter * 1.2f,
            diameter * 1.72f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.startColor = Color.white;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 72;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 0f;
        emission.rateOverDistance = 0f;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = diameter * 0.14f;
        shape.radiusThickness = 1f;

        ParticleSystem.SizeOverLifetimeModule size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 0.82f),
                new Keyframe(0.28f, 1.24f),
                new Keyframe(1f, 1.72f)));
        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        color.color = CreateSmokeGradient();
        ParticleSystem.NoiseModule noise = particles.noise;
        noise.enabled = true;
        noise.quality = ParticleSystemNoiseQuality.Low;
        noise.strength = new ParticleSystem.MinMaxCurve(
            diameter * 0.12f,
            diameter * 0.27f);
        noise.frequency = 0.72f;
        noise.scrollSpeed = 0.34f;
        noise.damping = true;
        ParticleSystem.VelocityOverLifetimeModule velocity =
            particles.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.x = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f);
        velocity.y = new ParticleSystem.MinMaxCurve(0.2f, 0.68f);
        velocity.z = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f);
        ParticleSystem.RotationOverLifetimeModule rotation =
            particles.rotationOverLifetime;
        rotation.enabled = true;
        rotation.z = new ParticleSystem.MinMaxCurve(-0.58f, 0.58f);
        ConfigureTextureSheetAnimation(
            particles,
            columns: 8,
            rows: 8,
            frameTravel: 0.94f);
        particles.Play();
    }

    void CreateHotSmokeVariants(Material material, float diameter)
    {
        hotSmokeVariants.Clear();
        hotSmokeVariants.Add(CreateHotSmoke(
            "MeteorHotSmoke_A",
            material,
            diameter,
            sizeScale: 1f,
            lifetimeScale: 1f,
            frameTravel: 0.8f,
            colorStyle: 0,
            sortingFudge: -2.5f));
        TryAddHotSmokeVariant(
            "MeteorHotSmoke_G",
            SmokeGMaterialResourcePath,
            diameter,
            sizeScale: 1.08f,
            lifetimeScale: 1.08f,
            frameTravel: 0.92f,
            colorStyle: 1,
            sortingFudge: -2.58f);
        TryAddHotSmokeVariant(
            "MeteorHotSmoke_Wisp",
            SmokeWispMaterialResourcePath,
            diameter,
            sizeScale: 0.82f,
            lifetimeScale: 1.18f,
            frameTravel: 0.7f,
            colorStyle: 2,
            sortingFudge: -2.66f);
    }

    void TryAddHotSmokeVariant(
        string objectName,
        string materialResourcePath,
        float diameter,
        float sizeScale,
        float lifetimeScale,
        float frameTravel,
        int colorStyle,
        float sortingFudge)
    {
        Material material = Resources.Load<Material>(materialResourcePath);
        if (material == null)
            return;
        hotSmokeVariants.Add(CreateHotSmoke(
            objectName,
            material,
            diameter,
            sizeScale,
            lifetimeScale,
            frameTravel,
            colorStyle,
            sortingFudge));
    }

    ParticleSystem CreateHotSmoke(
        string objectName,
        Material material,
        float diameter,
        float sizeScale,
        float lifetimeScale,
        float frameTravel,
        int colorStyle,
        float sortingFudge)
    {
        ParticleSystem particles = CreateFallParticleSystem(
            objectName,
            material,
            -Vector3.forward * diameter * 0.08f,
            sortingFudge);
        ParticleSystem.MainModule main = particles.main;
        main.loop = true;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(
            0.72f * lifetimeScale,
            1.12f * lifetimeScale);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.03f, 0.24f);
        main.startSize = new ParticleSystem.MinMaxCurve(
            diameter * 0.72f * sizeScale,
            diameter * 1.08f * sizeScale);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.startColor = Color.white;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 28;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 0f;
        emission.rateOverDistance = 0f;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = diameter * 0.11f;
        shape.radiusThickness = 1f;
        ParticleSystem.SizeOverLifetimeModule size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 0.76f),
                new Keyframe(0.28f, 1.18f),
                new Keyframe(1f, 1.58f)));
        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        color.color = CreateHotSmokeGradient(colorStyle);
        ParticleSystem.NoiseModule noise = particles.noise;
        noise.enabled = true;
        noise.quality = ParticleSystemNoiseQuality.Low;
        noise.strength = diameter * 0.15f;
        noise.frequency = 1.1f;
        ParticleSystem.VelocityOverLifetimeModule velocity =
            particles.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.x = new ParticleSystem.MinMaxCurve(-0.18f, 0.18f);
        velocity.y = new ParticleSystem.MinMaxCurve(0.14f, 0.46f);
        velocity.z = new ParticleSystem.MinMaxCurve(-0.18f, 0.18f);
        ParticleSystem.RotationOverLifetimeModule rotation =
            particles.rotationOverLifetime;
        rotation.enabled = true;
        rotation.z = new ParticleSystem.MinMaxCurve(-0.42f, 0.42f);
        ConfigureTextureSheetAnimation(
            particles,
            columns: 8,
            rows: 8,
            frameTravel: frameTravel);
        particles.Play();
        return particles;
    }

    void CreateFireWake(Material material, float diameter)
    {
        ParticleSystem particles = CreateFallParticleSystem(
            "MeteorFireWake",
            material,
            -Vector3.forward * diameter * 0.05f,
            sortingFudge: -2f);
        ParticleSystem.MainModule main = particles.main;
        main.loop = true;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.2f, 0.38f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.05f, 0.3f);
        main.startSize = new ParticleSystem.MinMaxCurve(
            diameter * 0.16f,
            diameter * 0.28f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.startColor = Color.white;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 28;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 0f;
        emission.rateOverDistance = 0.18f;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = diameter * 0.16f;
        shape.radiusThickness = 1f;
        ParticleSystem.SizeOverLifetimeModule size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 0.5f),
                new Keyframe(0.25f, 1f),
                new Keyframe(1f, 0.2f)));
        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        color.color = CreateFireFadeGradient(0.82f);
        ConfigureTextureSheetAnimation(
            particles,
            columns: 6,
            rows: 6,
            frameTravel: 0.68f);
        particles.Play();
    }

    void CreateEmbers(Material material, float diameter)
    {
        ParticleSystem particles = CreateFallParticleSystem(
            "MeteorEmbers",
            material,
            -Vector3.forward * diameter * 0.04f,
            sortingFudge: -4f);
        ParticleSystem.MainModule main = particles.main;
        main.loop = true;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.32f, 0.78f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.45f, 1.45f);
        main.startSize = new ParticleSystem.MinMaxCurve(
            diameter * 0.008f,
            diameter * 0.028f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(1.8f, 0.72f, 0.09f, 1f),
            new Color(1.2f, 0.045f, 0.004f, 0.85f));
        main.gravityModifier = 0.28f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 96;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 1.5f;
        emission.rateOverDistance = 2.8f;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = diameter * 0.22f;
        shape.radiusThickness = 1f;
        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        color.color = CreateEmberGradient();
        ParticleSystem.NoiseModule noise = particles.noise;
        noise.enabled = true;
        noise.quality = ParticleSystemNoiseQuality.Low;
        noise.strength = new ParticleSystem.MinMaxCurve(0.18f, 0.52f);
        noise.frequency = 1.25f;
        particles.Play();
    }

    void EmitLayeredSmoke(Vector3 from, Vector3 to)
    {
        if (denseSmoke == null || hotSmokeVariants.Count == 0)
            return;

        Vector3 delta = to - from;
        float distance = delta.magnitude;
        if (distance <= 0.0001f)
            return;

        Vector3 direction = delta / distance;
        int safety = 0;
        while (distanceUntilNextSmoke <= distance && safety++ < 16)
        {
            Vector3 center =
                from + direction * distanceUntilNextSmoke;
            float angle = emittedSmokeGroups * 2.399963f;
            Vector3 lobeOffset =
                (transform.right * Mathf.Cos(angle) +
                 transform.up * Mathf.Sin(angle)) *
                visualDiameter * 0.11f;

            EmitSmokeAt(denseSmoke, center + lobeOffset);
            EmitSmokeAt(denseSmoke, center - lobeOffset * 0.52f);

            float redEmissionRoll = SmokeHash01(
                emittedSmokeGroups * 7 + 3);
            if (redEmissionRoll < 0.78f)
            {
                int variantIndex = Mathf.Min(
                    hotSmokeVariants.Count - 1,
                    Mathf.FloorToInt(
                        SmokeHash01(emittedSmokeGroups * 11 + 5) *
                        hotSmokeVariants.Count));
                float offsetDirection = Mathf.Lerp(
                    -0.28f,
                    0.3f,
                    SmokeHash01(emittedSmokeGroups * 13 + 7));
                EmitSmokeAt(
                    hotSmokeVariants[variantIndex],
                    center + lobeOffset * offsetDirection);

                if (hotSmokeVariants.Count > 1 &&
                    SmokeHash01(emittedSmokeGroups * 17 + 9) < 0.2f)
                {
                    int secondVariant =
                        (variantIndex + 1 + emittedSmokeGroups) %
                        hotSmokeVariants.Count;
                    EmitSmokeAt(
                        hotSmokeVariants[secondVariant],
                        center - lobeOffset * 0.24f);
                }
            }

            emittedSmokeGroups++;
            distanceUntilNextSmoke += smokeSpacing;
        }

        distanceUntilNextSmoke -= distance;
    }

    static void EmitSmokeAt(
        ParticleSystem particles,
        Vector3 worldPosition)
    {
        ParticleSystem.EmitParams parameters = new();
        parameters.position = worldPosition;
        particles.Emit(parameters, 1);
    }

    static float SmokeHash01(int value)
    {
        unchecked
        {
            uint hash = (uint)value + 0x9E3779B9u;
            hash ^= hash >> 16;
            hash *= 0x7FEB352Du;
            hash ^= hash >> 15;
            hash *= 0x846CA68Bu;
            hash ^= hash >> 16;
            return (hash & 0x00FFFFFFu) / 16777216f;
        }
    }

    ParticleSystem CreateFallParticleSystem(
        string objectName,
        Material material,
        Vector3 localPosition,
        float sortingFudge)
    {
        GameObject particlesObject = new(objectName);
        particlesObject.transform.SetParent(transform, false);
        particlesObject.transform.localPosition = localPosition;
        ParticleSystem particles =
            particlesObject.AddComponent<ParticleSystem>();
        particles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystemRenderer renderer =
            particles.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.sortMode = ParticleSystemSortMode.Distance;
        renderer.sortingFudge = sortingFudge;
        fallParticles.Add(particles);
        return particles;
    }

    static void ConfigureTextureSheetAnimation(
        ParticleSystem particles,
        int columns,
        int rows,
        float frameTravel)
    {
        ParticleSystem.TextureSheetAnimationModule sheet =
            particles.textureSheetAnimation;
        sheet.enabled = true;
        sheet.mode = ParticleSystemAnimationMode.Grid;
        sheet.animation = ParticleSystemAnimationType.WholeSheet;
        sheet.timeMode = ParticleSystemAnimationTimeMode.Lifetime;
        sheet.numTilesX = Mathf.Max(1, columns);
        sheet.numTilesY = Mathf.Max(1, rows);
        sheet.cycleCount = 1;
        sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.98f);
        sheet.frameOverTime = new ParticleSystem.MinMaxCurve(
            1f,
            AnimationCurve.Linear(
                0f,
                0f,
                1f,
                Mathf.Clamp01(frameTravel)));
    }

    static Gradient CreateSmokeGradient()
    {
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(
                    new Color(0.22f, 0.16f, 0.15f),
                    0f),
                new GradientColorKey(
                    new Color(0.12f, 0.075f, 0.07f),
                    0.22f),
                new GradientColorKey(
                    new Color(0.052f, 0.036f, 0.038f),
                    0.62f),
                new GradientColorKey(
                    new Color(0.022f, 0.02f, 0.024f),
                    1f),
            },
            new[]
            {
                new GradientAlphaKey(0.88f, 0f),
                new GradientAlphaKey(0.96f, 0.18f),
                new GradientAlphaKey(0.8f, 0.72f),
                new GradientAlphaKey(0f, 1f),
            });
        return gradient;
    }

    static Gradient CreateHotSmokeGradient(int style)
    {
        Color startColor;
        Color middleColor;
        Color coolingColor;
        switch (style)
        {
            case 1:
                startColor = new Color(1.35f, 0.038f, 0.005f);
                middleColor = new Color(0.92f, 0.018f, 0.003f);
                coolingColor = new Color(0.2f, 0.04f, 0.018f);
                break;
            case 2:
                startColor = new Color(1.25f, 0.13f, 0.012f);
                middleColor = new Color(0.86f, 0.052f, 0.006f);
                coolingColor = new Color(0.16f, 0.045f, 0.025f);
                break;
            case 3:
                startColor = new Color(1.5f, 0.025f, 0.012f);
                middleColor = new Color(0.78f, 0.012f, 0.008f);
                coolingColor = new Color(0.24f, 0.028f, 0.03f);
                break;
            default:
                startColor = new Color(1.6f, 0.065f, 0.008f);
                middleColor = new Color(1.15f, 0.025f, 0.004f);
                coolingColor = new Color(0.26f, 0.055f, 0.027f);
                break;
        }

        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(startColor, 0f),
                new GradientColorKey(middleColor, 0.28f),
                new GradientColorKey(coolingColor, 0.72f),
                new GradientColorKey(
                    new Color(0.045f, 0.024f, 0.024f),
                    1f),
            },
            new[]
            {
                new GradientAlphaKey(0.98f, 0f),
                new GradientAlphaKey(0.94f, 0.3f),
                new GradientAlphaKey(0.62f, 0.78f),
                new GradientAlphaKey(0f, 1f),
            });
        return gradient;
    }

    static Gradient CreateFireFadeGradient(float startingAlpha)
    {
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(
                    new Color(1.45f, 0.42f, 0.035f),
                    0.38f),
                new GradientColorKey(
                    new Color(0.9f, 0.025f, 0.003f),
                    1f),
            },
            new[]
            {
                new GradientAlphaKey(startingAlpha, 0f),
                new GradientAlphaKey(startingAlpha * 0.72f, 0.62f),
                new GradientAlphaKey(0f, 1f),
            });
        return gradient;
    }

    static Gradient CreateEmberGradient()
    {
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(
                    new Color(1.7f, 0.24f, 0.018f),
                    0.45f),
                new GradientColorKey(
                    new Color(0.8f, 0.012f, 0.001f),
                    1f),
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(0.82f, 0.52f),
                new GradientAlphaKey(0f, 1f),
            });
        return gradient;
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

    void ReleaseFallEffects()
    {
        foreach (ParticleSystem particles in fallParticles)
        {
            if (particles == null)
                continue;
            ParticleSystem.MainModule main = particles.main;
            float lifetime = main.startLifetime.constantMax;
            particles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            particles.transform.SetParent(null, true);
            Destroy(particles.gameObject, lifetime + 0.12f);
        }
        fallParticles.Clear();
        denseSmoke = null;
        hotSmokeVariants.Clear();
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
