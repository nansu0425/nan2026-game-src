using UnityEngine;

/// <summary>
/// Submits the bell's ground-projected radial wave to the same URP
/// post-processing distortion pass used by the Dark Knight impact skills.
/// </summary>
public static class MonkTempleBellDistortion
{
    const string TextureRoot =
        "VFX/GroundImpact/Dark/SourceAssets/Textures/" +
        "ShockwaveDistortion/";

    static Texture baseTexture;
    static Texture intensityMask;
    static Texture normalTexture;
    static Texture noiseTexture;
    static Texture opacityMask;
    static bool texturesLoaded;

    public static void Submit(
        Object owner,
        Camera camera,
        Vector3 worldCenter,
        float worldRadius,
        float progress,
        float seed)
    {
        if (owner == null ||
            camera == null ||
            !DarkKnightImpactDistortionRendererFeature.IsAvailable)
        {
            DarkKnightImpactDistortionRuntime.Clear(owner);
            return;
        }

        EnsureTextures();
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
            worldCenter,
            Vector3.up,
            worldRadius,
            out Vector2 groundAxisRight,
            out Vector2 groundAxisForward);
        float normalizedProgress = Mathf.Clamp01(progress);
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
                Progress = normalizedProgress,
                Opacity = normalizedProgress < 1f ? 1f : 0f,
                MaximumRadius = Mathf.Clamp(
                    maximumScreenRadius,
                    0.001f,
                    2f),
                RingWidth = 0.36f,
                Strength = 0.15f,
                RefractionHighlightColor =
                    new Color(1f, 0.55f, 0.06f, 1f),
                RefractionHighlightStrength = 0.075f,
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

    public static void Clear(Object owner)
    {
        if (owner != null)
            DarkKnightImpactDistortionRuntime.Clear(owner);
    }

    static void EnsureTextures()
    {
        if (texturesLoaded)
            return;

        texturesLoaded = true;
        baseTexture = Resources.Load<Texture2D>(
            TextureRoot + "T_VFX_Easy_Shockwaves_Noise_03");
        intensityMask = Resources.Load<Texture2D>(
            TextureRoot + "T_VFX_Easy_Shockwaves_Linear_Mask_01");
        normalTexture = Resources.Load<Texture2D>(
            TextureRoot + "T_VFX_Easy_Shockwaves_Noise_01_Normal");
        noiseTexture = Resources.Load<Texture2D>(
            TextureRoot + "T_VFX_Easy_Shockwaves_Noise_01");
        opacityMask = Resources.Load<Texture2D>(
            TextureRoot + "T_VFX_Linear_Gradient_DT");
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

        float padding = Mathf.Clamp(
            supportRadius * 1.5f,
            0.02f,
            0.5f);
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
        return rightAxis.sqrMagnitude > 0.0000001f &&
               forwardAxis.sqrMagnitude > 0.0000001f &&
               Mathf.Abs(determinant) > 0.0000001f;
    }

    static bool IsUsableProjection(
        Camera camera,
        Vector3 viewportPoint) =>
        viewportPoint.z >= camera.nearClipPlane &&
        viewportPoint.z <= camera.farClipPlane &&
        IsFinite(viewportPoint.x) &&
        IsFinite(viewportPoint.y);

    static bool IsFinite(float value) =>
        !float.IsNaN(value) && !float.IsInfinity(value);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        baseTexture = null;
        intensityMask = null;
        normalTexture = null;
        noiseTexture = null;
        opacityMask = null;
        texturesLoaded = false;
    }
}
