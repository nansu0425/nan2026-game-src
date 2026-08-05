using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Code-built target marker used while the meteor is in flight.</summary>
public sealed class SorceressMeteorTelegraph : MonoBehaviour
{
    const float OuterRuneAngularSpeed = 0.48f;
    const float InnerRuneAngularSpeed = -0.62f;

    MeshRenderer circleRenderer;
    MaterialPropertyBlock circleProperties;
    MeshRenderer centerGlowRenderer;
    MaterialPropertyBlock centerGlowProperties;
    float radius;
    float warningDuration;
    float elapsed;
    float fadeRemaining;
    float outerRuneAngle;
    float innerRuneAngle;
    bool impactCompleted;
    Action<SorceressMeteorTelegraph> releaseCallback;

    public float Radius => radius;

    public void Initialize(
        float effectRadius,
        float duration,
        Material circleMaterial,
        Material glowMaterial,
        Action<SorceressMeteorTelegraph> onRelease = null)
    {
        Prepare(
            effectRadius,
            circleMaterial,
            glowMaterial,
            onRelease);
        warningDuration = Mathf.Max(0.1f, duration);
        elapsed = 0f;
        fadeRemaining = 0f;
        outerRuneAngle = 0f;
        innerRuneAngle = 0f;
        impactCompleted = false;
        transform.localScale = Vector3.one;
        UpdateMagicCircle(0f);
    }

    public void Prepare(
        float effectRadius,
        Material circleMaterial,
        Material glowMaterial,
        Action<SorceressMeteorTelegraph> onRelease)
    {
        radius = Mathf.Max(0.1f, effectRadius);
        releaseCallback = onRelease;
        if (circleRenderer == null)
            CreateMagicCircle(circleMaterial);
        else
        {
            circleRenderer.sharedMaterial = circleMaterial;
            circleRenderer.transform.localScale =
                Vector3.one * radius * 2.17f;
        }
        if (centerGlowRenderer != null)
            centerGlowRenderer.sharedMaterial = glowMaterial;
    }

    void Update()
    {
        elapsed += Time.deltaTime;
        float progress = Mathf.Clamp01(
            elapsed / Mathf.Max(warningDuration, 0.01f));

        if (!impactCompleted)
        {
            outerRuneAngle += Time.deltaTime * OuterRuneAngularSpeed;
            innerRuneAngle += Time.deltaTime * InnerRuneAngularSpeed;
            float reveal = Mathf.Clamp01(progress / 0.18f);
            float urgentPulse =
                0.74f +
                Mathf.Sin(elapsed * Mathf.Lerp(7f, 18f, progress)) * 0.18f;
            UpdateMagicCircle(reveal * urgentPulse);
            float scale = Mathf.Lerp(0.82f, 1f, 1f - Mathf.Pow(1f - progress, 3f));
            transform.localScale = Vector3.one * scale;
            UpdateCenterGlow(progress, reveal);
            return;
        }

        fadeRemaining -= Time.deltaTime;
        float fade = Mathf.Clamp01(fadeRemaining / 0.18f);
        transform.localScale = Vector3.one * Mathf.Lerp(1.18f, 1f, fade);
        UpdateMagicCircle(fade);
        UpdateCenterGlow(1f, fade);
        if (fadeRemaining <= 0f)
            Release();
    }

    public void CompleteImpact()
    {
        impactCompleted = true;
        fadeRemaining = 0.18f;
    }

    public void Cancel()
    {
        if (this != null)
            Release();
    }

    void Release()
    {
        impactCompleted = false;
        if (releaseCallback != null)
            releaseCallback(this);
        else
            Destroy(gameObject);
    }

    void CreateMagicCircle(Material material)
    {
        GameObject circle = GameObject.CreatePrimitive(PrimitiveType.Quad);
        circle.name = "MeteorWarningMagicCircle";
        circle.transform.SetParent(transform, false);
        circle.transform.localPosition = Vector3.up * 0.012f;
        circle.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        circle.transform.localScale = Vector3.one * radius * 2.17f;
        Collider collider = circle.GetComponent<Collider>();
        if (collider != null)
        {
            // Destroy is deferred until the end of the frame. Disable first
            // so the player's CharacterController cannot collide with this
            // purely visual primitive during that frame.
            collider.enabled = false;
            Destroy(collider);
        }
        circleRenderer = circle.GetComponent<MeshRenderer>();
        circleRenderer.sharedMaterial = material;
        circleRenderer.shadowCastingMode = ShadowCastingMode.Off;
        circleRenderer.receiveShadows = false;
        circleProperties = new MaterialPropertyBlock();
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
        {
            // A non-uniformly scaled SphereCollider uses the largest axis,
            // which otherwise creates a large invisible collision sphere.
            collider.enabled = false;
            Destroy(collider);
        }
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

    void UpdateMagicCircle(float alpha)
    {
        if (circleRenderer == null)
            return;

        circleRenderer.GetPropertyBlock(circleProperties);
        circleProperties.SetFloat("_Opacity", Mathf.Clamp01(alpha));
        circleProperties.SetFloat("_OuterAngle", outerRuneAngle);
        circleProperties.SetFloat("_InnerAngle", innerRuneAngle);
        circleRenderer.SetPropertyBlock(circleProperties);
    }
}

/// <summary>
/// Feeds the shared URP distortion pass with meteor-specific screen data.
/// The falling body uses a compact heat haze, while impact uses a
/// ground-projected expanding wave.
/// </summary>
static class SorceressMeteorDistortionUtility
{
    // Disabled temporarily to isolate the meteor's full-screen GPU cost.
    public static readonly bool Enabled = true;

    const float WarriorRoarReferenceRadius = 5f;
    const float MeteorWaveForwardToRightPixelRatio = 0.52f;
    const string DistortionTextureRoot =
        "VFX/GroundImpact/Dark/SourceAssets/Textures/" +
        "ShockwaveDistortion/";

    static Texture baseTexture;
    static Texture intensityMask;
    static Texture normalTexture;
    static Texture noiseTexture;
    static Texture opacityMask;
    static bool texturesLoaded;

    public static void PreloadAssets()
    {
        if (!Enabled)
            return;

        EnsureTextures();
    }

    public static Camera ResolveCamera(Transform preferredTransform)
    {
        Camera camera = null;
        if (preferredTransform != null)
        {
            camera = preferredTransform.GetComponent<Camera>();
            if (camera == null)
            {
                camera = preferredTransform.GetComponentInChildren<Camera>(
                    true);
            }
        }

        return camera != null ? camera : Camera.main;
    }

    public static void SubmitHeatHaze(
        UnityEngine.Object owner,
        Camera camera,
        Vector3 worldCenter,
        float worldRadius,
        float normalizedFallTime)
    {
        if (!Enabled ||
            !DarkKnightImpactDistortionRendererFeature.IsAvailable ||
            owner == null ||
            camera == null)
        {
            DarkKnightImpactDistortionRuntime.Clear(owner);
            return;
        }

        Vector3 viewportPoint = camera.WorldToViewportPoint(worldCenter);
        float screenRadius = ProjectWorldRadius(
            camera,
            viewportPoint.z,
            worldRadius);
        if (!IsVisible(camera, viewportPoint, screenRadius))
        {
            DarkKnightImpactDistortionRuntime.Clear(owner);
            return;
        }

        EnsureTextures();
        float progress = Mathf.Clamp01(normalizedFallTime);
        float fadeIn = Mathf.SmoothStep(
            0f,
            1f,
            Mathf.Clamp01(progress / 0.1f));
        float opacity = fadeIn * Mathf.Lerp(0.76f, 1f, progress);
        float strength = Mathf.Lerp(0.021f, 0.035f, progress);
        DarkKnightImpactDistortionRuntime.Set(
            new DarkKnightImpactDistortionData
            {
                Owner = owner,
                Camera = camera,
                Center = new Vector2(viewportPoint.x, viewportPoint.y),
                Aspect = GetAspect(camera),
                Progress = progress,
                Opacity = 0f,
                MaximumRadius = 0.001f,
                RingWidth = 0.1f,
                Strength = 0f,
                RefractionHighlightColor = Color.clear,
                RefractionHighlightStrength = 0f,
                HeatHazeEnabled = true,
                HeatHazeOpacity = opacity,
                HeatHazeRadius = Mathf.Clamp(
                    screenRadius * 1.48f,
                    0.03f,
                    0.4f),
                HeatHazeStrength = strength,
                Seed = 0.371f,
                BaseTexture = baseTexture,
                IntensityMask = intensityMask,
                NormalTexture = normalTexture,
                NoiseTexture = noiseTexture,
                OpacityMask = opacityMask
            });
    }

    public static void SubmitImpactWave(
        UnityEngine.Object owner,
        Camera camera,
        Vector3 worldCenter,
        Vector3 projectionReferenceCenter,
        float worldRadius,
        float progress,
        float seed)
    {
        if (!Enabled ||
            !DarkKnightImpactDistortionRendererFeature.IsAvailable ||
            owner == null ||
            camera == null)
        {
            DarkKnightImpactDistortionRuntime.Clear(owner);
            return;
        }

        Vector3 viewportPoint = camera.WorldToViewportPoint(worldCenter);
        float maximumScreenRadius = ProjectWorldRadius(
            camera,
            viewportPoint.z,
            worldRadius);
        if (!IsVisible(camera, viewportPoint, maximumScreenRadius))
        {
            DarkKnightImpactDistortionRuntime.Clear(owner);
            return;
        }

        bool hasGroundProjection = TryBuildGroundProjectionAxes(
            camera,
            projectionReferenceCenter,
            Vector3.up,
            Mathf.Min(worldRadius, WarriorRoarReferenceRadius),
            out Vector2 groundAxisRight,
            out Vector2 groundAxisForward);
        if (hasGroundProjection &&
            worldRadius > WarriorRoarReferenceRadius)
        {
            float radiusScale =
                worldRadius / WarriorRoarReferenceRadius;
            groundAxisRight *= radiusScale;
            groundAxisForward *= radiusScale;
        }
        if (hasGroundProjection)
        {
            SetGroundAxisPixelRatio(
                camera,
                ref groundAxisRight,
                ref groundAxisForward,
                MeteorWaveForwardToRightPixelRatio);
        }
        EnsureTextures();
        float normalized = Mathf.Clamp01(progress);
        DarkKnightImpactDistortionRuntime.Set(
            new DarkKnightImpactDistortionData
            {
                Owner = owner,
                Camera = camera,
                Center = new Vector2(viewportPoint.x, viewportPoint.y),
                Aspect = GetAspect(camera),
                GroundAxisRight = groundAxisRight,
                GroundAxisForward = groundAxisForward,
                UseGroundProjection = hasGroundProjection,
                Progress = normalized,
                Opacity = normalized < 1f ? 1f : 0f,
                MaximumRadius = Mathf.Clamp(
                    maximumScreenRadius,
                    0.001f,
                    2f),
                RingWidth = 0.28f,
                Strength = 0.1f,
                RefractionHighlightColor =
                    new Color(0.8f, 0.82f, 0.85f, 1f),
                RefractionHighlightStrength = 0.03f,
                RenderBeforeTransparents = true,
                HeatHazeEnabled = false,
                LinearEnabled = false,
                Seed = Mathf.Repeat(seed, 1f),
                BaseTexture = baseTexture,
                IntensityMask = intensityMask,
                NormalTexture = normalTexture,
                NoiseTexture = noiseTexture,
                OpacityMask = opacityMask
            });
    }

    public static void Clear(UnityEngine.Object owner)
    {
        DarkKnightImpactDistortionRuntime.Clear(owner);
    }

    static void EnsureTextures()
    {
        if (texturesLoaded)
            return;

        texturesLoaded = true;
        baseTexture = Resources.Load<Texture2D>(
            DistortionTextureRoot +
            "T_VFX_Easy_Shockwaves_Noise_03");
        intensityMask = Resources.Load<Texture2D>(
            DistortionTextureRoot +
            "T_VFX_Easy_Shockwaves_Linear_Mask_01");
        normalTexture = Resources.Load<Texture2D>(
            DistortionTextureRoot +
            "T_VFX_Easy_Shockwaves_Noise_01_Normal");
        noiseTexture = Resources.Load<Texture2D>(
            DistortionTextureRoot +
            "T_VFX_Easy_Shockwaves_Noise_01");
        opacityMask = Resources.Load<Texture2D>(
            DistortionTextureRoot +
            "T_VFX_Linear_Gradient_DT");
    }

    static float ProjectWorldRadius(
        Camera camera,
        float depth,
        float worldRadius)
    {
        float projectedHalfHeight = camera.orthographic
            ? camera.orthographicSize
            : depth * Mathf.Tan(
                camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
        return Mathf.Max(worldRadius, 0.01f) /
               Mathf.Max(2f * projectedHalfHeight, 0.001f);
    }

    static float GetAspect(Camera camera)
    {
        Rect pixelRect = camera.pixelRect;
        return Mathf.Max(
            pixelRect.width / Mathf.Max(pixelRect.height, 1f),
            0.0001f);
    }

    static bool IsVisible(
        Camera camera,
        Vector3 viewportPoint,
        float supportRadius)
    {
        if (viewportPoint.z < camera.nearClipPlane ||
            viewportPoint.z > camera.farClipPlane ||
            !IsFinite(viewportPoint.x) ||
            !IsFinite(viewportPoint.y) ||
            !IsFinite(supportRadius))
        {
            return false;
        }

        float padding = Mathf.Clamp(supportRadius * 1.5f, 0.02f, 0.5f);
        return viewportPoint.x >= -padding &&
               viewportPoint.x <= 1f + padding &&
               viewportPoint.y >= -padding &&
               viewportPoint.y <= 1f + padding;
    }

    static bool TryBuildGroundProjectionAxes(
        Camera camera,
        Vector3 center,
        Vector3 groundNormal,
        float worldRadius,
        out Vector2 rightAxis,
        out Vector2 forwardAxis)
    {
        rightAxis = Vector2.zero;
        forwardAxis = Vector2.zero;
        if (camera == null ||
            worldRadius <= 0f ||
            groundNormal.sqrMagnitude <= 0.0001f)
        {
            return false;
        }

        groundNormal.Normalize();
        Vector3 groundRight = Vector3.ProjectOnPlane(
            camera.transform.right,
            groundNormal);
        if (groundRight.sqrMagnitude <= 0.0001f)
        {
            groundRight = Vector3.Cross(
                groundNormal,
                camera.transform.forward);
        }
        if (groundRight.sqrMagnitude <= 0.0001f)
            return false;
        groundRight.Normalize();

        Vector3 groundForward =
            Vector3.Cross(groundNormal, groundRight);
        if (groundForward.sqrMagnitude <= 0.0001f)
            return false;
        groundForward.Normalize();

        Vector3 rightPositive = camera.WorldToViewportPoint(
            center + groundRight * worldRadius);
        Vector3 rightNegative = camera.WorldToViewportPoint(
            center - groundRight * worldRadius);
        Vector3 forwardPositive = camera.WorldToViewportPoint(
            center + groundForward * worldRadius);
        Vector3 forwardNegative = camera.WorldToViewportPoint(
            center - groundForward * worldRadius);
        if (!IsUsableProjection(camera, rightPositive) ||
            !IsUsableProjection(camera, rightNegative) ||
            !IsUsableProjection(camera, forwardPositive) ||
            !IsUsableProjection(camera, forwardNegative))
        {
            return false;
        }

        rightAxis = new Vector2(
            rightPositive.x - rightNegative.x,
            rightPositive.y - rightNegative.y) * 0.5f;
        forwardAxis = new Vector2(
            forwardPositive.x - forwardNegative.x,
            forwardPositive.y - forwardNegative.y) * 0.5f;

        float determinant =
            rightAxis.x * forwardAxis.y -
            forwardAxis.x * rightAxis.y;
        return IsFinite(rightAxis.x) &&
               IsFinite(rightAxis.y) &&
               IsFinite(forwardAxis.x) &&
               IsFinite(forwardAxis.y) &&
               rightAxis.sqrMagnitude > 0.0000001f &&
               forwardAxis.sqrMagnitude > 0.0000001f &&
               Mathf.Abs(determinant) > 0.0000001f;
    }

    static bool IsUsableProjection(
        Camera camera,
        Vector3 viewportPoint)
    {
        return viewportPoint.z >= camera.nearClipPlane &&
               viewportPoint.z <= camera.farClipPlane &&
               IsFinite(viewportPoint.x) &&
               IsFinite(viewportPoint.y);
    }

    static void SetGroundAxisPixelRatio(
        Camera camera,
        ref Vector2 rightAxis,
        ref Vector2 forwardAxis,
        float forwardToRightRatio)
    {
        Rect pixelRect = camera.pixelRect;
        Vector2 pixelScale = new(
            Mathf.Max(pixelRect.width, 1f),
            Mathf.Max(pixelRect.height, 1f));
        float rightPixelLength =
            Vector2.Scale(rightAxis, pixelScale).magnitude;
        float forwardPixelLength =
            Vector2.Scale(forwardAxis, pixelScale).magnitude;
        if (rightPixelLength <= 0.0001f ||
            forwardPixelLength <= 0.0001f)
        {
            return;
        }

        float targetForwardPixelLength =
            rightPixelLength * Mathf.Clamp(
                forwardToRightRatio,
                0.1f,
                1f);
        forwardAxis *=
            targetForwardPixelLength / forwardPixelLength;
    }

    static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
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
    const string SmokeTrailShaderResourcePath =
        "VFX/Meteor/Shaders/SorceressMeteorSmokeTrail";

    static Mesh cachedMeteorBodyMesh;
    static Shader smokeTrailShader;
    static Material outerSmokeTrailMaterial;

    Vector3 startPoint;
    Vector3 targetPoint;
    Vector3 spinAxis;
    float fallDuration;
    float elapsed;
    Action<Vector3> impactCallback;
    readonly List<ParticleSystem> fallParticles = new();
    readonly List<ParticleSystem> hotSmokeVariants = new();
    readonly List<TrailRenderer> smokeRibbons = new();
    readonly List<Material> projectileRenderMaterials = new();
    ParticleSystem denseSmoke;
    ParticleSystem foregroundSmoke;
    Camera distortionCamera;
    Transform body;
    float bodyBaseScale = 1f;
    float visualDiameter = 1f;
    float smokeSpacing;
    float distanceUntilNextSmoke;
    int emittedSmokeGroups;
    bool active;
    bool visualsBuilt;
    bool retiring;
    float returnToPoolAt;
    Transform coreVisual;
    Light meteorLight;
    Action<SorceressMeteorProjectile> releaseCallback;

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
        Camera effectCamera,
        Action<Vector3> onImpact,
        Action<SorceressMeteorProjectile> onRelease = null)
    {
        Prepare(
            diameter,
            rockMesh,
            rockMaterial,
            coreMaterial,
            shellMaterial,
            smokeMaterial,
            fireMaterial,
            emberMaterial,
            onRelease);
        startPoint = start;
        targetPoint = target;
        fallDuration = Mathf.Max(0.05f, duration);
        visualDiameter = Mathf.Max(0.1f, diameter);
        distortionCamera = effectCamera;
        impactCallback = onImpact;
        elapsed = 0f;
        retiring = false;
        spinAxis = new Vector3(0.73f, 1f, -0.38f).normalized;
        transform.position = startPoint;
        transform.rotation = Quaternion.LookRotation(
            (targetPoint - startPoint).normalized,
            Vector3.up);
        smokeSpacing = Mathf.Max(0.32f, visualDiameter * 0.2f);
        distanceUntilNextSmoke = 0f;
        emittedSmokeGroups = 0;
        if (body != null)
        {
            body.gameObject.SetActive(true);
            body.localRotation = Quaternion.identity;
            body.localScale = Vector3.one * bodyBaseScale * 0.86f;
        }
        if (coreVisual != null)
            coreVisual.gameObject.SetActive(true);
        if (meteorLight != null)
            meteorLight.enabled = true;
        RestartFallEffects();
        active = true;
        UpdateHeatHaze(0f);
    }

    public void Prepare(
        float diameter,
        Mesh rockMesh,
        Material rockMaterial,
        Material coreMaterial,
        Material shellMaterial,
        Material smokeMaterial,
        Material fireMaterial,
        Material emberMaterial,
        Action<SorceressMeteorProjectile> onRelease)
    {
        if (onRelease != null)
            releaseCallback = onRelease;
        if (visualsBuilt)
            return;

        visualDiameter = Mathf.Max(0.1f, diameter);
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
        BuildLight();
        visualsBuilt = true;
        StopFallEffectsImmediately();
        if (body != null)
            body.gameObject.SetActive(false);
        if (coreVisual != null)
            coreVisual.gameObject.SetActive(false);
        if (meteorLight != null)
            meteorLight.enabled = false;
    }

    void Update()
    {
        if (retiring)
        {
            if (Time.time + 0.0001f >= returnToPoolAt)
                CompletePoolReturn();
            return;
        }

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
        UpdateHeatHaze(normalized);

        if (normalized >= 1f)
            Impact();
    }

    public void Cancel()
    {
        if (!active && !retiring)
            return;
        active = false;
        retiring = false;
        SorceressMeteorDistortionUtility.Clear(this);
        impactCallback = null;
        StopFallEffectsImmediately();
        if (releaseCallback != null)
            releaseCallback(this);
        else
            Destroy(gameObject);
    }

    void Impact()
    {
        if (!active)
            return;
        active = false;
        SorceressMeteorDistortionUtility.Clear(this);
        Vector3 point = targetPoint;
        ReleaseFallEffects();
        if (body != null)
            body.gameObject.SetActive(false);
        if (coreVisual != null)
            coreVisual.gameObject.SetActive(false);
        if (meteorLight != null)
            meteorLight.enabled = false;
        Action<Vector3> callback = impactCallback;
        impactCallback = null;
        callback?.Invoke(point);
        if (releaseCallback != null)
        {
            retiring = true;
            returnToPoolAt = Time.time + 1.75f;
        }
        else
        {
            Destroy(gameObject, 1.75f);
        }
    }

    void OnDisable()
    {
        SorceressMeteorDistortionUtility.Clear(this);
    }

    void OnDestroy()
    {
        for (int index = 0; index < projectileRenderMaterials.Count; index++)
        {
            Material material = projectileRenderMaterials[index];
            if (material != null)
                Destroy(material);
        }
        projectileRenderMaterials.Clear();
    }

    void UpdateHeatHaze(float normalized)
    {
        SorceressMeteorDistortionUtility.SubmitHeatHaze(
            this,
            distortionCamera,
            transform.position,
            visualDiameter * 1.28f,
            normalized);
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
        renderer.sharedMaterial = CreateProjectileRenderMaterial(
            rockMaterial,
            "M_SorceressMeteor_Rock_Front_Runtime",
            3024);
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
        glowRenderer.sharedMaterial = CreateProjectileRenderMaterial(
            shellMaterial,
            "M_SorceressMeteor_Shell_Front_Runtime",
            3026);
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
            new Vector3(1f, 0.975f, 0.955f));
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
        const float NormalSampleStep = 0.018f;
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
            broadNoise * 0.034f +
            mediumNoise * 0.015f +
            fineNoise * 0.006f;

        radius -= CreateCrater(
            direction,
            new Vector3(0.42f, 0.22f, 0.88f).normalized,
            0.08f,
            0.026f);
        radius -= CreateCrater(
            direction,
            new Vector3(-0.68f, 0.62f, -0.39f).normalized,
            0.06f,
            0.018f);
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
        coreVisual = core.transform;
        core.transform.SetParent(transform, false);
        core.transform.localPosition = Vector3.forward * diameter * 0.23f;
        core.transform.localScale = Vector3.one * diameter * 0.32f;
        Collider collider = core.GetComponent<Collider>();
        if (collider != null)
        {
            collider.enabled = false;
            Destroy(collider);
        }
        MeshRenderer renderer = core.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = CreateProjectileRenderMaterial(
            material,
            "M_SorceressMeteor_Core_Front_Runtime",
            3027);
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    Material CreateProjectileRenderMaterial(
        Material source,
        string materialName,
        int renderQueue)
    {
        if (source == null)
            return null;

        Material material = new(source)
        {
            name = materialName,
            hideFlags = HideFlags.HideAndDontSave,
            // Falling smoke ends at queue 3005. Rendering the meteor body
            // afterward guarantees that no billboard can paint over it even
            // when the billboard plane happens to be closer to the camera.
            renderQueue = renderQueue
        };
        projectileRenderMaterials.Add(material);
        return material;
    }

    void BuildFallEffects(
        Material smokeMaterial,
        Material fireMaterial,
        Material emberMaterial,
        float diameter)
    {
        CreateLeadingFire(fireMaterial, diameter);
        CreateSmokeRibbons(diameter);
        CreateDenseSmoke(smokeMaterial, diameter);
        CreateHotSmokeVariants(smokeMaterial, diameter);
        CreateFireWake(fireMaterial, diameter);
        CreateEmbers(emberMaterial, diameter);
    }

    void CreateSmokeRibbons(float diameter)
    {
        if (!EnsureSmokeTrailMaterials())
            return;

        smokeRibbons.Clear();
        smokeRibbons.Add(CreateSmokeRibbon(
            "MeteorSmokeRibbonOuter",
            outerSmokeTrailMaterial,
            diameter * 0.82f,
            0.32f,
            0));
    }

    TrailRenderer CreateSmokeRibbon(
        string objectName,
        Material material,
        float width,
        float lifetime,
        int sortingOrder)
    {
        GameObject ribbonObject = new(objectName);
        ribbonObject.transform.SetParent(transform, false);
        ribbonObject.transform.localPosition =
            -Vector3.forward * visualDiameter * 0.24f;

        TrailRenderer trail = ribbonObject.AddComponent<TrailRenderer>();
        trail.sharedMaterial = material;
        trail.time = lifetime;
        trail.minVertexDistance = Mathf.Max(
            0.12f,
            visualDiameter * 0.055f);
        trail.widthMultiplier = width;
        trail.widthCurve = new AnimationCurve(
            new Keyframe(0f, 0.08f),
            new Keyframe(0.16f, 0.68f),
            new Keyframe(0.58f, 1f),
            new Keyframe(1f, 0.62f));
        trail.colorGradient = CreateSmokeRibbonGradient();
        trail.alignment = LineAlignment.View;
        trail.textureMode = LineTextureMode.Stretch;
        trail.numCornerVertices = 2;
        trail.numCapVertices = 3;
        trail.generateLightingData = false;
        trail.shadowCastingMode = ShadowCastingMode.Off;
        trail.receiveShadows = false;
        trail.sortingOrder = sortingOrder;
        trail.autodestruct = false;
        trail.Clear();
        trail.emitting = true;
        return trail;
    }

    static Gradient CreateSmokeRibbonGradient()
    {
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(Color.white, 1f),
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(0.72f, 0.14f),
                new GradientAlphaKey(1f, 0.58f),
                new GradientAlphaKey(0.76f, 1f),
            });
        return gradient;
    }

    static bool EnsureSmokeTrailMaterials()
    {
        if (outerSmokeTrailMaterial != null)
        {
            return true;
        }

        smokeTrailShader = Resources.Load<Shader>(
            SmokeTrailShaderResourcePath);
        if (smokeTrailShader == null)
        {
            smokeTrailShader = Shader.Find(
                "NAN2026/VFX/SorceressMeteorSmokeTrail");
        }
        if (smokeTrailShader == null)
        {
            Debug.LogWarning(
                "[SorceressMeteorProjectile] Smoke trail shader " +
                "could not be loaded.");
            return false;
        }

        outerSmokeTrailMaterial = CreateSmokeTrailMaterial(
            "M_SorceressMeteor_SmokeTrailOuter_Runtime",
            new Color(0.065f, 0.01f, 0.014f, 1f),
            0.3f,
            1.08f,
            0.58f,
            1.28f,
            3.7f,
            3003);
        return true;
    }

    static Material CreateSmokeTrailMaterial(
        string materialName,
        Color tint,
        float opacity,
        float noiseScale,
        float flowSpeed,
        float edgePower,
        float seed,
        int renderQueue)
    {
        Material material = new(smokeTrailShader)
        {
            name = materialName,
            hideFlags = HideFlags.HideAndDontSave,
            renderQueue = renderQueue
        };
        material.SetColor("_TintColor", tint);
        material.SetFloat("_Opacity", opacity);
        material.SetFloat("_NoiseScale", noiseScale);
        material.SetFloat("_FlowSpeed", flowSpeed);
        material.SetFloat("_EdgePower", edgePower);
        material.SetFloat("_DepthFadeDistance", 0.8f);
        material.SetFloat("_LayerSeed", seed);
        return material;
    }

    void CreateLeadingFire(Material material, float diameter)
    {
        ParticleSystem particles = CreateFallParticleSystem(
            "MeteorRearFireCorona",
            material,
            -Vector3.forward * diameter * 0.44f,
            sortingFudge: -3f);
        ParticleSystem.MainModule main = particles.main;
        main.loop = true;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.1f, 0.18f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0f, 0.16f);
        main.startSize = new ParticleSystem.MinMaxCurve(
            diameter * 0.56f,
            diameter * 0.8f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.startColor = Color.white;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.maxParticles = 12;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 30f;
        emission.rateOverDistance = 0f;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = diameter * 0.09f;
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
        denseSmoke = CreateDenseSmokeLayer(
            "MeteorDenseSmokeBack",
            material,
            diameter,
            sizeScale: 1.1f,
            lifetimeScale: 1.02f,
            sortingFudge: 1.8f,
            volumeLightResponse: 0.58f,
            volumeShadowStrength: 1.08f,
            continuousHeatStrength: 0.18f);
        foregroundSmoke = CreateDenseSmokeLayer(
            "MeteorDenseSmokeFront",
            material,
            diameter,
            sizeScale: 0.84f,
            lifetimeScale: 0.82f,
            sortingFudge: -3.1f,
            volumeLightResponse: 0.42f,
            volumeShadowStrength: 1.2f,
            continuousHeatStrength: 0.12f);
    }

    ParticleSystem CreateDenseSmokeLayer(
        string objectName,
        Material material,
        float diameter,
        float sizeScale,
        float lifetimeScale,
        float sortingFudge,
        float volumeLightResponse,
        float volumeShadowStrength,
        float continuousHeatStrength)
    {
        ParticleSystem particles = CreateFallParticleSystem(
            objectName,
            material,
            -Vector3.forward * diameter * 0.18f,
            sortingFudge);
        ParticleSystem.MainModule main = particles.main;
        main.loop = true;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(
            0.46f * lifetimeScale,
            0.68f * lifetimeScale);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.04f, 0.22f);
        main.startSize = new ParticleSystem.MinMaxCurve(
            diameter * 1.2f * sizeScale,
            diameter * 1.72f * sizeScale);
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
                new Keyframe(0.28f, 1.12f),
                new Keyframe(1f, 1.35f)));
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
        ConfigureSmokeVolumeLighting(
            particles,
            volumeLightResponse,
            volumeShadowStrength,
            continuousHeatStrength);
        particles.Play();
        return particles;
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
            lifetimeScale: 1f,
            frameTravel: 0.92f,
            colorStyle: 1,
            sortingFudge: -2.58f);
        TryAddHotSmokeVariant(
            "MeteorHotSmoke_Wisp",
            SmokeWispMaterialResourcePath,
            diameter,
            sizeScale: 0.82f,
            lifetimeScale: 1.05f,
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
            0.4f * lifetimeScale,
            0.58f * lifetimeScale);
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
                new Keyframe(0.28f, 1.08f),
                new Keyframe(1f, 1.3f)));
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
        ConfigureSmokeVolumeLighting(
            particles,
            lightResponse: 1f,
            shadowStrength: 0.82f,
            continuousHeatStrength: 1f);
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
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.3f, 0.54f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.05f, 0.3f);
        main.startSize = new ParticleSystem.MinMaxCurve(
            diameter * 0.38f,
            diameter * 0.66f);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.startColor = Color.white;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 72;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 0f;
        emission.rateOverDistance = 3.6f;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = diameter * 0.12f;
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
        if (denseSmoke == null ||
            foregroundSmoke == null ||
            hotSmokeVariants.Count == 0)
            return;

        Vector3 delta = to - from;
        float distance = delta.magnitude;
        if (distance <= 0.0001f)
            return;

        Vector3 direction = delta / distance;
        int safety = 0;
        while (distanceUntilNextSmoke <= distance && safety++ < 32)
        {
            Vector3 center =
                from + direction * distanceUntilNextSmoke;
            float angle = emittedSmokeGroups * 2.399963f;
            Vector3 lobeOffset =
                (transform.right * Mathf.Cos(angle) +
                 transform.up * Mathf.Sin(angle)) *
                visualDiameter * 0.075f;
            Vector3 cameraDepthDirection = GetCameraDepthDirection(center);
            float depthSpread = visualDiameter * Mathf.Lerp(
                0.12f,
                0.2f,
                SmokeHash01(emittedSmokeGroups * 19 + 1));

            // Keep both dark layers behind the opaque meteor. They still use
            // different depth bands for volume, but neither layer is pulled
            // toward the camera far enough to paint over the rock body.
            EmitSmokeAt(
                denseSmoke,
                center + cameraDepthDirection * depthSpread + lobeOffset);
            EmitSmokeAt(
                foregroundSmoke,
                center + cameraDepthDirection * depthSpread * 0.18f -
                    lobeOffset * 0.52f);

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

    Vector3 GetCameraDepthDirection(Vector3 worldPosition)
    {
        if (distortionCamera != null)
        {
            Vector3 cameraToSmoke =
                worldPosition - distortionCamera.transform.position;
            if (cameraToSmoke.sqrMagnitude > 0.0001f)
                return cameraToSmoke.normalized;
        }

        return transform.forward;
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

    void ConfigureSmokeVolumeLighting(
        ParticleSystem particles,
        float lightResponse,
        float shadowStrength,
        float continuousHeatStrength)
    {
        if (particles == null)
            return;

        ParticleSystemRenderer renderer =
            particles.GetComponent<ParticleSystemRenderer>();
        if (renderer == null)
            return;

        Vector3 smokeToMeteorDirection = targetPoint - startPoint;
        if (smokeToMeteorDirection.sqrMagnitude <= 0.0001f)
            smokeToMeteorDirection = transform.forward;
        smokeToMeteorDirection.Normalize();

        MaterialPropertyBlock properties = new();
        renderer.GetPropertyBlock(properties);
        properties.SetVector(
            "_MeteorLightDirectionWS",
            smokeToMeteorDirection);
        properties.SetFloat(
            "_VolumeLightResponse",
            Mathf.Max(0f, lightResponse));
        properties.SetFloat(
            "_VolumeShadowStrength",
            Mathf.Max(0f, shadowStrength));
        properties.SetFloat(
            "_ContinuousHeatStrength",
            Mathf.Max(0f, continuousHeatStrength));
        renderer.SetPropertyBlock(properties);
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
                startColor = new Color(1.95f, 0.28f, 0.018f);
                middleColor = new Color(1.34f, 0.12f, 0.008f);
                coolingColor = new Color(0.28f, 0.055f, 0.018f);
                break;
            case 2:
                startColor = new Color(2.1f, 0.48f, 0.038f);
                middleColor = new Color(1.42f, 0.22f, 0.016f);
                coolingColor = new Color(0.24f, 0.065f, 0.026f);
                break;
            case 3:
                startColor = new Color(2.15f, 0.24f, 0.018f);
                middleColor = new Color(1.3f, 0.095f, 0.01f);
                coolingColor = new Color(0.3f, 0.045f, 0.026f);
                break;
            default:
                startColor = new Color(2.25f, 0.38f, 0.026f);
                middleColor = new Color(1.55f, 0.16f, 0.01f);
                coolingColor = new Color(0.34f, 0.07f, 0.024f);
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
                    new Color(1.85f, 1.08f, 0.2f),
                    0.38f),
                new GradientColorKey(
                    new Color(1.18f, 0.18f, 0.012f),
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
        meteorLight = light;
        light.type = LightType.Point;
        light.color = new Color(1f, 0.42f, 0.075f);
        light.intensity = 10f;
        light.range = 10f;
        light.shadows = LightShadows.None;
    }

    void ReleaseFallEffects()
    {
        foreach (ParticleSystem particles in fallParticles)
        {
            if (particles == null)
                continue;
            particles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        foreach (TrailRenderer trail in smokeRibbons)
        {
            if (trail == null)
                continue;
            trail.emitting = false;
        }
    }

    void RestartFallEffects()
    {
        foreach (ParticleSystem particles in fallParticles)
        {
            if (particles == null || !particles.gameObject.activeInHierarchy)
                continue;
            particles.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
            particles.Play(true);
        }
        foreach (TrailRenderer trail in smokeRibbons)
        {
            if (trail == null)
                continue;
            trail.Clear();
            trail.emitting = true;
        }
    }

    void StopFallEffectsImmediately()
    {
        foreach (ParticleSystem particles in fallParticles)
        {
            if (particles != null)
            {
                particles.Stop(
                    true,
                    ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }
        foreach (TrailRenderer trail in smokeRibbons)
        {
            if (trail == null)
                continue;
            trail.emitting = false;
            trail.Clear();
        }
    }

    void CompletePoolReturn()
    {
        retiring = false;
        StopFallEffectsImmediately();
        releaseCallback?.Invoke(this);
    }
}

/// <summary>
/// Stable entry point for the imported Niagara reconstruction. Keeping the
/// entry point in the established meteor compilation unit prevents a newly
/// added implementation file from breaking Unity's first Safe Mode compile
/// while its asset metadata is still being imported.
/// </summary>
public static partial class SorceressMeteorLargeSubUvImpact
{
    public static void PreloadAssets()
    {
        EnsureAssets();
    }

    public static void Spawn(
        Transform root,
        float effectRadius,
        float meteorDiameter)
    {
        SpawnInternal(root, effectRadius, meteorDiameter);
    }

    static partial void SpawnInternal(
        Transform root,
        float effectRadius,
        float meteorDiameter);
}

/// <summary>
/// Meteor impact distortion wave and rock fragments.
/// </summary>
public sealed class SorceressMeteorImpactEffect : MonoBehaviour
{
    // Disabled temporarily to isolate mesh-rock particle cost at impact.
    static readonly bool ImpactRocksEnabled = true;
    // The imported SubUV system emits 24 debris sprites that also read as
    // flying rocks, so keep those disabled for the same isolation test.
    static readonly bool ImpactDebrisEnabled = true;

    const float ImpactVisualDuration = 3.4f;
    const float DistortionDuration = 0.82f;
    const float FragmentMinimumLifetime = 0.9f;
    const float FragmentMaximumLifetime = 1.7f;
    const int FragmentCount = 14;
    const int LargeRimRockCount = 7;

    Action<SorceressMeteorImpactEffect> releaseHandler;
    SorceressMeteorExplosionDome explosionDome;
    SorceressMeteorRadialSmokeEmitter[] radialSmokeEmitters =
        Array.Empty<SorceressMeteorRadialSmokeEmitter>();
    ParticleSystem[] replayableParticles = Array.Empty<ParticleSystem>();
    Material rockOccluderMaterial;
    Camera distortionCamera;
    Vector3 distortionProjectionReferenceCenter;
    float maximumDistortionRadius;
    float distortionElapsed;
    float visualElapsed;
    float distortionSeed;
    int playSequence;
    bool prepared;
    bool playing;
    public float MaximumDistortionRadius => maximumDistortionRadius;
    public int RockFragmentCount => FragmentCount;
    public bool IsPlaying => playing;

    public void Prepare(
        float effectRadius,
        float meteorDiameter,
        Mesh largeRockMesh,
        Mesh fragmentRockMesh,
        Material rockMaterial,
        Action<SorceressMeteorImpactEffect> onReleased)
    {
        if (prepared)
            return;

        float safeRadius = Mathf.Max(0.1f, effectRadius);
        float safeDiameter = Mathf.Max(0.1f, meteorDiameter);
        maximumDistortionRadius = Mathf.Max(
            safeRadius * 3.3f,
            safeDiameter * 4f);
        releaseHandler = onReleased;

        explosionDome = SorceressMeteorExplosionDome.Spawn(
            transform,
            safeRadius,
            safeDiameter);
        SorceressMeteorRadialSmoke.Spawn(
            transform,
            safeRadius,
            safeDiameter);
        if (ImpactDebrisEnabled)
        {
            SorceressMeteorLargeSubUvImpact.Spawn(
                transform,
                safeRadius,
                safeDiameter);
        }
        if (ImpactRocksEnabled)
        {
            rockOccluderMaterial = CreateRockOccluderMaterial(
                rockMaterial);
            CreateLargeRimRocks(
                largeRockMesh,
                rockOccluderMaterial,
                safeRadius,
                safeDiameter);
            CreateRockFragments(
                fragmentRockMesh,
                rockOccluderMaterial,
                safeRadius,
                safeDiameter);
        }

        radialSmokeEmitters =
            GetComponentsInChildren<SorceressMeteorRadialSmokeEmitter>(
                true);
        ParticleSystem[] allParticles =
            GetComponentsInChildren<ParticleSystem>(true);
        List<ParticleSystem> replayable = new(allParticles.Length);
        foreach (ParticleSystem particles in allParticles)
        {
            if (particles == null ||
                particles.GetComponent<SorceressMeteorRadialSmokeEmitter>() !=
                    null)
            {
                continue;
            }

            replayable.Add(particles);
        }
        replayableParticles = replayable.ToArray();
        prepared = true;
        StopVisuals();
    }

    public void PlayImpact(
        Vector3 worldPosition,
        Camera effectCamera,
        Vector3 projectionReferenceCenter)
    {
        if (!prepared)
            return;

        transform.position = worldPosition;
        distortionCamera = effectCamera;
        distortionProjectionReferenceCenter =
            projectionReferenceCenter;
        distortionElapsed = 0f;
        visualElapsed = 0f;
        distortionSeed = Mathf.Repeat(
            Time.unscaledTime * 0.6180339f,
            1f);
        playSequence++;
        playing = true;
        gameObject.SetActive(true);

        explosionDome?.PlayEffect();
        int emissionSeed =
            gameObject.GetInstanceID() ^ playSequence * 486187739;
        foreach (SorceressMeteorRadialSmokeEmitter emitter in
                 radialSmokeEmitters)
        {
            emitter?.PlayEffect(emissionSeed);
        }
        foreach (ParticleSystem particles in replayableParticles)
        {
            if (particles == null)
                continue;
            particles.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
            particles.Play(true);
        }
        UpdateDistortionWave(0f);
    }

    void Update()
    {
        if (!playing)
            return;

        visualElapsed += Time.unscaledDeltaTime;
        distortionElapsed += Time.unscaledDeltaTime;
        if (distortionElapsed <= DistortionDuration)
        {
            float progress = Mathf.Clamp01(
                distortionElapsed / DistortionDuration);
            UpdateDistortionWave(progress);
        }
        if (visualElapsed >= ImpactVisualDuration)
            ReleaseToPool();
    }

    void OnDisable()
    {
        SorceressMeteorDistortionUtility.Clear(this);
    }

    void OnDestroy()
    {
        SorceressMeteorDistortionUtility.Clear(this);
        if (rockOccluderMaterial != null)
            Destroy(rockOccluderMaterial);
    }

    public void StopImmediately()
    {
        ReleaseToPool();
    }

    void ReleaseToPool()
    {
        if (!playing)
            return;

        playing = false;
        SorceressMeteorDistortionUtility.Clear(this);
        StopVisuals();
        if (releaseHandler != null)
            releaseHandler(this);
        else
            gameObject.SetActive(false);
    }

    void StopVisuals()
    {
        explosionDome?.StopEffect();
        foreach (SorceressMeteorRadialSmokeEmitter emitter in
                 radialSmokeEmitters)
        {
            emitter?.StopEffect();
        }
        foreach (ParticleSystem particles in replayableParticles)
        {
            if (particles == null)
                continue;
            particles.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
        }
    }

    void UpdateDistortionWave(float progress)
    {
        SorceressMeteorDistortionUtility.SubmitImpactWave(
            this,
            distortionCamera,
            transform.position + Vector3.up * 0.08f,
            distortionProjectionReferenceCenter,
            maximumDistortionRadius,
            progress,
            distortionSeed);
    }

    static Material CreateRockOccluderMaterial(Material sourceMaterial)
    {
        if (sourceMaterial == null)
            return null;

        Material material = new(sourceMaterial)
        {
            name = sourceMaterial.name + "_MeteorLateOccluder",
            hideFlags = HideFlags.HideAndDontSave,
            // The main SubUV ignores ground depth at queue 3002. Draw real
            // rock geometry later so it still masks the 2D explosion volume.
            renderQueue = 3020
        };
        return material;
    }

    void CreateLargeRimRocks(
        Mesh rockMesh,
        Material rockMaterial,
        float effectRadius,
        float meteorDiameter)
    {
        if (rockMesh == null || rockMaterial == null)
            return;

        GameObject rockObject = new("MeteorImpactRimLargeRocks");
        rockObject.transform.SetParent(transform, false);
        rockObject.transform.localPosition = Vector3.up * 0.1f;
        rockObject.transform.localRotation =
            Quaternion.Euler(-90f, 0f, 0f);

        ParticleSystem rocks = rockObject.AddComponent<ParticleSystem>();
        rocks.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);

        float meshSize = Mathf.Max(
            rockMesh.bounds.size.x,
            Mathf.Max(
                rockMesh.bounds.size.y,
                rockMesh.bounds.size.z));
        float minimumWorldSize = Mathf.Max(
            0.52f,
            meteorDiameter * 0.18f);
        float maximumWorldSize = Mathf.Max(
            0.92f,
            meteorDiameter * 0.31f);

        ParticleSystem.MainModule main = rocks.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 0.14f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = LargeRimRockCount;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.42f, 1.82f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(3.8f, 7.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(
            minimumWorldSize / Mathf.Max(meshSize, 0.01f),
            maximumWorldSize / Mathf.Max(meshSize, 0.01f));
        main.startRotation3D = true;
        main.startRotationX = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.startRotationY = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.startRotationZ = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.gravityModifier = 1.08f;

        ParticleSystem.EmissionModule emission = rocks.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(
            new[]
            {
                new ParticleSystem.Burst(
                    0f,
                    (short)(LargeRimRockCount - 4)),
                new ParticleSystem.Burst(0.12f, 4)
            });

        ParticleSystem.ShapeModule shape = rocks.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 43f;
        shape.radius = Mathf.Max(
            effectRadius * 0.86f,
            meteorDiameter * 0.5f);
        shape.radiusThickness = 0.06f;

        ParticleSystem.RotationOverLifetimeModule rotation =
            rocks.rotationOverLifetime;
        rotation.enabled = true;
        rotation.separateAxes = true;
        rotation.x = new ParticleSystem.MinMaxCurve(-3.8f, 3.8f);
        rotation.y = new ParticleSystem.MinMaxCurve(-4.6f, 4.6f);
        rotation.z = new ParticleSystem.MinMaxCurve(-4.1f, 4.1f);

        ParticleSystem.SizeOverLifetimeModule size =
            rocks.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 0.58f),
                new Keyframe(0.12f, 1f),
                new Keyframe(0.78f, 0.94f),
                new Keyframe(1f, 0.5f)));

        ParticleSystemRenderer renderer =
            rocks.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Mesh;
        renderer.mesh = rockMesh;
        renderer.sharedMaterial = rockMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.enableGPUInstancing = true;
        rocks.Play();
    }

    void CreateRockFragments(
        Mesh rockMesh,
        Material rockMaterial,
        float effectRadius,
        float meteorDiameter)
    {
        if (rockMesh == null || rockMaterial == null)
            return;

        GameObject fragmentObject = new("MeteorRockFragments");
        fragmentObject.transform.SetParent(transform, false);
        fragmentObject.transform.localPosition = Vector3.up * 0.08f;
        fragmentObject.transform.localRotation =
            Quaternion.Euler(-90f, 0f, 0f);

        ParticleSystem fragments =
            fragmentObject.AddComponent<ParticleSystem>();
        fragments.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);

        float meshSize = Mathf.Max(
            rockMesh.bounds.size.x,
            Mathf.Max(
                rockMesh.bounds.size.y,
                rockMesh.bounds.size.z));
        float minimumWorldSize = Mathf.Max(
            0.28f,
            meteorDiameter * 0.09f);
        float maximumWorldSize = Mathf.Max(
            0.62f,
            meteorDiameter * 0.19f);

        ParticleSystem.MainModule main = fragments.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 0.1f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = FragmentCount;
        main.startLifetime = new ParticleSystem.MinMaxCurve(
            FragmentMinimumLifetime,
            FragmentMaximumLifetime);
        main.startSpeed = new ParticleSystem.MinMaxCurve(6f, 11.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(
            minimumWorldSize / Mathf.Max(meshSize, 0.01f),
            maximumWorldSize / Mathf.Max(meshSize, 0.01f));
        main.startRotation3D = true;
        main.startRotationX = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.startRotationY = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.startRotationZ = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.gravityModifier = 1.15f;

        ParticleSystem.EmissionModule emission = fragments.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(
            new[] { new ParticleSystem.Burst(0f, FragmentCount) });

        ParticleSystem.ShapeModule shape = fragments.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 52f;
        shape.radius = Mathf.Max(
            effectRadius * 0.86f,
            meteorDiameter * 0.5f);
        shape.radiusThickness = 0.06f;

        ParticleSystem.RotationOverLifetimeModule rotation =
            fragments.rotationOverLifetime;
        rotation.enabled = true;
        rotation.separateAxes = true;
        rotation.x = new ParticleSystem.MinMaxCurve(-4.5f, 4.5f);
        rotation.y = new ParticleSystem.MinMaxCurve(-5.5f, 5.5f);
        rotation.z = new ParticleSystem.MinMaxCurve(-4.8f, 4.8f);

        ParticleSystem.SizeOverLifetimeModule size =
            fragments.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 1f),
                new Keyframe(0.72f, 0.92f),
                new Keyframe(1f, 0.45f)));

        ParticleSystemRenderer renderer =
            fragments.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Mesh;
        renderer.mesh = rockMesh;
        renderer.sharedMaterial = rockMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.enableGPUInstancing = true;
        fragments.Play();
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
    float releaseAt;
    AudioSource emberAudioSource;
    SorceressVefectsFireGroundVfx fireGroundVfx;
    Action<SorceressBurningGround> releaseCallback;
    bool active;

    public int DamageTickCount { get; private set; }
    public float Radius => radius;
    public float Duration => duration;

    public void Prepare(
        float effectRadius,
        Action<SorceressBurningGround> onRelease)
    {
        releaseCallback = onRelease;
        fireGroundVfx ??=
            GetComponent<SorceressVefectsFireGroundVfx>() ??
            gameObject.AddComponent<SorceressVefectsFireGroundVfx>();
        fireGroundVfx.Prepare(effectRadius);
        fireGroundVfx.StopImmediately();
    }

    public void Initialize(
        GameObject source,
        float effectRadius,
        float effectDuration,
        float damageInterval,
        float damagePerTick,
        LayerMask damageableLayers,
        SorceressSfxSet.Entry emberAudio = null,
        Action<SorceressBurningGround> onRelease = null)
    {
        if (onRelease != null)
            releaseCallback = onRelease;
        instigator = source;
        radius = Mathf.Max(0.1f, effectRadius);
        duration = Mathf.Max(0.1f, effectDuration);
        tickInterval = Mathf.Max(0.05f, damageInterval);
        tickDamage = Mathf.Max(0f, damagePerTick);
        enemyLayers = damageableLayers;
        startedAt = Time.time;
        nextTickAt = startedAt + tickInterval;
        releaseAt = startedAt + duration +
            SorceressVefectsFireGroundVfx.TailDuration + 0.05f;
        DamageTickCount = 0;
        active = true;
        if (emberAudioSource != null)
            emberAudioSource.Stop();
        emberAudioSource = SorceressSpatialAudio.PlayAttached(
            gameObject,
            emberAudio,
            null,
            loop: true,
            out _);
        fireGroundVfx ??=
            GetComponent<SorceressVefectsFireGroundVfx>() ??
            gameObject.AddComponent<SorceressVefectsFireGroundVfx>();
        fireGroundVfx.Prepare(radius);
        fireGroundVfx.Play(duration);
    }

    void Update()
    {
        if (!active)
            return;

        if (emberAudioSource != null &&
            Time.time + 0.0001f >= startedAt + duration)
        {
            emberAudioSource.Stop();
            emberAudioSource = null;
        }

        while (Time.time + 0.0001f >= nextTickAt &&
               nextTickAt <= startedAt + duration + 0.0001f)
        {
            ApplyDamageTick();
            nextTickAt += tickInterval;
        }

        if (Time.time + 0.0001f >= releaseAt)
            Release();
    }

    public void StopImmediately()
    {
        if (!active && !gameObject.activeSelf)
            return;
        Release();
    }

    void Release()
    {
        active = false;
        if (emberAudioSource != null)
        {
            emberAudioSource.Stop();
            emberAudioSource = null;
        }
        fireGroundVfx?.StopImmediately();
        if (releaseCallback != null)
            releaseCallback(this);
        else
            Destroy(gameObject);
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
                    direction,
                    DamageType.Fire));
        }
    }

}
