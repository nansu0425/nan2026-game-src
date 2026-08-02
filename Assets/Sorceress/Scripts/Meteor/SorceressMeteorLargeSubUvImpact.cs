using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Remaining sprite-debris portion of the Unreal Niagara system
/// NS_Sub_EXP_Large_001_01. The main explosion SubUV, glow, and
/// velocity-aligned spark emitters are intentionally omitted.
/// The public entry point lives in SorceressMeteorRuntime for import safety.
/// </summary>
public static partial class SorceressMeteorLargeSubUvImpact
{
    const string ResourceRoot =
        "VFX/Meteor/Imported/NS_Sub_EXP_Large_001_01";

    static bool loadAttempted;
    static Shader impactShader;
    static Texture2D debrisTexture;
    static Material debrisMaterial;

    static partial void SpawnInternal(
        Transform root,
        float effectRadius,
        float meteorDiameter)
    {
        if (root == null || !EnsureAssets())
            return;

        float safeRadius = Mathf.Max(0.1f, effectRadius);
        float safeDiameter = Mathf.Max(0.1f, meteorDiameter);
        CreateDebris(root, safeRadius, safeDiameter);
    }

    static bool EnsureAssets()
    {
        if (loadAttempted)
        {
            return impactShader != null &&
                   debrisTexture != null &&
                   debrisMaterial != null;
        }

        loadAttempted = true;
        impactShader = Resources.Load<Shader>(
            ResourceRoot +
            "/Shaders/SorceressMeteorLargeSubUvImpact");
        if (impactShader == null)
        {
            impactShader = Shader.Find(
                "NAN2026/VFX/SorceressMeteorLargeSubUVImpact");
        }

        debrisTexture = LoadTexture("T_Sub_Debris_Glass_001");
        if (impactShader == null ||
            debrisTexture == null)
        {
            Debug.LogWarning(
                "[SorceressMeteorLargeSubUvImpact] Required Niagara " +
                "port assets could not be loaded.");
            return false;
        }

        debrisMaterial = CreateMaterial(
            "M_NS_Sub_EXP_Large_Debris_Unity",
            debrisTexture,
            new Color(1f, 0.48f, 0.13f, 1f),
            new Color(1.35f, 0.13f, 0.006f, 1f),
            new Color(0.04f, 0.008f, 0.004f, 1f),
            1.15f,
            0.58f,
            0.38f,
            1.1f,
            0.82f,
            false,
            BlendMode.One,
            BlendMode.OneMinusSrcAlpha,
            CompareFunction.LessEqual,
            3003);
        return true;
    }

    static Texture2D LoadTexture(string assetName)
    {
        return Resources.Load<Texture2D>(
            ResourceRoot + "/Textures/" + assetName);
    }

    static Material CreateMaterial(
        string materialName,
        Texture texture,
        Color tint,
        Color hotTint,
        Color smokeTint,
        float intensity,
        float heatIntensity,
        float smokeStrength,
        float opacity,
        float alphaPower,
        bool useLuminanceAlpha,
        BlendMode sourceBlend,
        BlendMode destinationBlend,
        CompareFunction zTest,
        int renderQueue)
    {
        Material material = new(impactShader)
        {
            name = materialName,
            hideFlags = HideFlags.HideAndDontSave,
            renderQueue = renderQueue
        };
        material.SetTexture("_MainTex", texture);
        material.SetColor("_Tint", tint);
        material.SetColor("_HotTint", hotTint);
        material.SetColor("_SmokeTint", smokeTint);
        material.SetFloat("_Intensity", intensity);
        material.SetFloat("_HeatIntensity", heatIntensity);
        material.SetFloat("_SmokeStrength", smokeStrength);
        material.SetFloat("_Opacity", opacity);
        material.SetFloat("_AlphaPower", alphaPower);
        material.SetFloat("_UseLuminanceAlpha", useLuminanceAlpha ? 1f : 0f);
        material.SetFloat("_SrcBlend", (float)sourceBlend);
        material.SetFloat("_DstBlend", (float)destinationBlend);
        material.SetFloat("_ZTest", (float)zTest);
        return material;
    }

    static void CreateDebris(
        Transform root,
        float effectRadius,
        float meteorDiameter)
    {
        ParticleSystem particles = CreateParticleSystem(
            root,
            "NSLarge_ExplosionDebris",
            debrisMaterial,
            Vector3.up * 0.12f);
        ParticleSystem.MainModule main = particles.main;
        main.duration = 0.05f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 1.55f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(5f, 12.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(
            Mathf.Max(0.08f, meteorDiameter * 0.032f),
            Mathf.Max(0.22f, meteorDiameter * 0.09f));
        main.startRotation = new ParticleSystem.MinMaxCurve(
            0f,
            Mathf.PI * 2f);
        main.gravityModifier = 0.95f;
        main.maxParticles = 24;

        SetBurst(particles, 24);
        ConfigureUpwardCone(
            particles,
            Mathf.Max(effectRadius * 0.12f, meteorDiameter * 0.14f),
            70f);
        ConfigureFlipbook(particles, 3, 3, animate: false);
        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        color.color = CreateFadeGradient(
            new Color(1f, 0.58f, 0.16f, 0.9f),
            new Color(0.16f, 0.018f, 0.004f, 0f),
            0.62f);
        particles.Play(true);
    }

    static ParticleSystem CreateParticleSystem(
        Transform parent,
        string objectName,
        Material material,
        Vector3 localPosition)
    {
        GameObject particleObject = new(objectName);
        particleObject.transform.SetParent(parent, false);
        particleObject.transform.localPosition = localPosition;
        ParticleSystem particles =
            particleObject.AddComponent<ParticleSystem>();
        particles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = particles.main;
        main.loop = false;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.stopAction = ParticleSystemStopAction.None;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 0f;
        emission.rateOverDistance = 0f;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = false;

        ParticleSystemRenderer renderer =
            particleObject.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        return particles;
    }

    static void SetBurst(ParticleSystem particles, short count)
    {
        ParticleSystem.EmissionModule emission = particles.emission;
        emission.SetBursts(
            new[] { new ParticleSystem.Burst(0f, count) });
    }

    static void ConfigureFlipbook(
        ParticleSystem particles,
        int columns,
        int rows,
        bool animate)
    {
        ParticleSystem.TextureSheetAnimationModule sheet =
            particles.textureSheetAnimation;
        sheet.enabled = true;
        sheet.mode = ParticleSystemAnimationMode.Grid;
        sheet.numTilesX = columns;
        sheet.numTilesY = rows;
        sheet.animation = ParticleSystemAnimationType.WholeSheet;
        sheet.timeMode = ParticleSystemAnimationTimeMode.Lifetime;
        sheet.cycleCount = 1;

        if (animate)
        {
            sheet.startFrame = new ParticleSystem.MinMaxCurve(0f);
            sheet.frameOverTime = new ParticleSystem.MinMaxCurve(
                1f,
                AnimationCurve.Linear(0f, 0f, 1f, 0.999f));
            return;
        }

        sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.999f);
        sheet.frameOverTime = new ParticleSystem.MinMaxCurve(0f);
    }

    static void ConfigureUpwardCone(
        ParticleSystem particles,
        float radius,
        float angle)
    {
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.radius = radius;
        shape.radiusThickness = 1f;
        shape.angle = angle;
        shape.rotation = new Vector3(-90f, 0f, 0f);
    }

    static ParticleSystem.MinMaxGradient CreateFadeGradient(
        Color start,
        Color end,
        float holdUntil)
    {
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(start, 0f),
                new GradientColorKey(start, Mathf.Clamp01(holdUntil)),
                new GradientColorKey(end, 1f)
            },
            new[]
            {
                new GradientAlphaKey(start.a, 0f),
                new GradientAlphaKey(
                    start.a,
                    Mathf.Clamp01(holdUntil)),
                new GradientAlphaKey(0f, 1f)
            });
        return new ParticleSystem.MinMaxGradient(gradient);
    }
}
