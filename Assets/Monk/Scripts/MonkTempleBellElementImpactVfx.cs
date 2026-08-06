using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Element-specific contact effects for striking the Monk's Temple Bell.
/// The neutral metal impact remains in MonkTempleBellImpactVfx.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("")]
public sealed class MonkTempleBellElementImpactVfx : MonoBehaviour
{
    const float ContactVisualScale = 1f;
    const int PrewarmCount = 2;

    const string AdditiveShaderResourcePath =
        "VFX/TempleBell/Shaders/MonkBellVfxAdditive";
    const string LightningExplosionTextureResourcePath =
        "VFX/TempleBell/Textures/T_MonkBellLightningImpactExplosion";
    const string IceNoiseResourcePath =
        "VFX/IceMagic/IceSpike/Textures/T_Ice_Magic_Noise2";
    const string IceNormalResourcePath =
        "VFX/IceMagic/IceSpike/Textures/T_Ice_Magic_Noise2_Normal";
    const string IceCrystalResourcePath =
        "VFX/IceMagic/IceSpike/Mesh/SM_Ice_Magic_Crystal3";
    const string IceCrystalShaderResourcePath =
        "VFX/IceMagic/IceSpike/Shaders/MonkIceSpikeCrystal";
    const string IceSparkShaderResourcePath =
        "VFX/IceMagic/IceSpike/Shaders/MonkIceSpikeSpark";
    const string IceMistShaderResourcePath =
        "VFX/IceMagic/IceSpike/Shaders/MonkIceElementMist";

    static readonly int MainTextureId = Shader.PropertyToID("_MainTex");
    static readonly int TintId = Shader.PropertyToID("_Tint");
    static readonly int UvTransformId = Shader.PropertyToID("_UvTransform");
    static readonly int OpacityId = Shader.PropertyToID("_Opacity");
    static readonly int BrightnessPowerId =
        Shader.PropertyToID("_BrightnessPower");
    static readonly int MonochromeTintId =
        Shader.PropertyToID("_MonochromeTint");
    static readonly int WhiteCoreStrengthId =
        Shader.PropertyToID("_WhiteCoreStrength");

    static Shader additiveShader;
    static Shader iceCrystalShader;
    static Shader iceSparkShader;
    static Shader iceMistShader;
    static Texture2D lightningExplosionTexture;
    static Texture2D iceNoiseTexture;
    static Texture2D iceNormalTexture;
    static GameObject iceCrystalModel;
    static Mesh iceShardMesh;
    static bool resourcesLoaded;
    static Queue<MonkTempleBellElementImpactVfx> available = new();
    static List<MonkTempleBellElementImpactVfx> all = new();

    Material flashMaterial;
    Material lightningExplosionMaterial;
    Material iceCrystalMaterial;
    Material iceSparkMaterial;
    Material iceMistMaterial;
    Texture2D flashTexture;
    Light flashLight;
    ParticleSystem contactFlash;
    ParticleSystem lightningExplosion;
    readonly List<ParticleSystem> particleSystems = new();
    bool contactFlashConfigured;
    bool lightningExplosionConfigured;
    float lightDuration;
    float initialLightIntensity;
    float effectLifetime;
    float elapsed;

    public static int PoolSize => all.Count;

    public static void PreloadAssets()
    {
        EnsureResources();
        if (additiveShader == null)
            return;
        while (all.Count < PrewarmCount)
        {
            MonkTempleBellElementImpactVfx effect = CreatePooledEffect();
            if (effect == null)
                break;
            effect.Initialize(Vector3.forward, MonkElement.Lightning);
            ReturnToPool(effect);
        }
    }

    public static MonkTempleBellElementImpactVfx Play(
        Vector3 worldPosition,
        Vector3 hitDirection,
        MonkElement element)
    {
        if (element != MonkElement.Lightning)
            return null;

        EnsureResources();
        MonkTempleBellElementImpactVfx effect = Acquire();
        if (effect == null)
            return null;
        effect.transform.position = worldPosition;
        effect.Initialize(hitDirection, element);
        return effect;
    }

    static void EnsureResources()
    {
        if (resourcesLoaded)
            return;

        resourcesLoaded = true;
        additiveShader = Resources.Load<Shader>(
            AdditiveShaderResourcePath);
        lightningExplosionTexture = Resources.Load<Texture2D>(
            LightningExplosionTextureResourcePath);
        iceNoiseTexture = Resources.Load<Texture2D>(
            IceNoiseResourcePath);
        iceNormalTexture = Resources.Load<Texture2D>(
            IceNormalResourcePath);
        iceCrystalShader = Resources.Load<Shader>(
            IceCrystalShaderResourcePath);
        iceSparkShader = Resources.Load<Shader>(
            IceSparkShaderResourcePath);
        iceMistShader = Resources.Load<Shader>(IceMistShaderResourcePath);
        iceCrystalModel = Resources.Load<GameObject>(
            IceCrystalResourcePath);
        if (iceCrystalModel != null)
        {
            MeshFilter meshFilter =
                iceCrystalModel.GetComponentInChildren<MeshFilter>(true);
            if (meshFilter != null)
                iceShardMesh = meshFilter.sharedMesh;
        }
    }

    void Initialize(Vector3 hitDirection, MonkElement element)
    {
        elapsed = 0f;
        hitDirection = ResolveHitDirection(hitDirection);
        CreateFlashMaterial();

        if (element == MonkElement.Lightning)
        {
            effectLifetime = 0.58f;
            CreateContactFlash(
                new Color(0.32f, 1f, 1f, 1f),
                0.62f * ContactVisualScale,
                0.11f);
            CreateLightningExplosion();
            CreateFlashLight(
                new Color(0f, 1f, 1f, 1f),
                2.6f * ContactVisualScale,
                5.8f,
                0.16f);
            return;
        }

        effectLifetime = 1.05f;
        CreateContactFlash(
            new Color(0.72f, 0.94f, 1f, 1f),
            0.7f * ContactVisualScale,
            0.14f);
        CreateIceMaterials();
        CreateIceShards(hitDirection);
        CreateIceStreaks(hitDirection);
        CreateIceMist(hitDirection);
        CreateFlashLight(
            new Color(0.48f, 0.86f, 1f, 1f),
            2.25f * ContactVisualScale,
            4.2f,
            0.2f);
    }

    void Update()
    {
        elapsed += Time.deltaTime;
        if (flashLight != null)
        {
            float lightProgress = Mathf.Clamp01(
                elapsed / Mathf.Max(0.01f, lightDuration));
            flashLight.intensity = initialLightIntensity *
                (1f - lightProgress) * (1f - lightProgress);
            flashLight.enabled = flashLight.intensity > 0.01f;
        }

        if (elapsed >= effectLifetime)
            ReturnToPool(this);
    }

    void CreateFlashMaterial()
    {
        if (additiveShader == null || flashMaterial != null)
            return;

        flashTexture = CreateSoftFlashTexture();
        flashMaterial = new Material(additiveShader)
        {
            name = "M_MonkBellElementContactFlash_Runtime",
            hideFlags = HideFlags.DontSave,
        };
        flashMaterial.SetTexture(MainTextureId, flashTexture);
        flashMaterial.SetColor(TintId, Color.white);
        flashMaterial.SetVector(
            UvTransformId,
            new Vector4(1f, 1f, 0f, 0f));
        flashMaterial.SetFloat(OpacityId, 1f);
        flashMaterial.SetFloat(BrightnessPowerId, 1f);
        flashMaterial.SetFloat(MonochromeTintId, 0f);
        flashMaterial.SetFloat(WhiteCoreStrengthId, 0f);
    }

    void CreateContactFlash(Color color, float size, float lifetime)
    {
        if (flashMaterial == null)
            return;

        if (contactFlash == null)
        {
            contactFlash = CreateParticleSystem(
                "ElementContactFlash",
                flashMaterial,
                ParticleSystemRenderMode.Billboard,
                ParticleSystemSimulationSpace.Local,
                110);
        }
        ParticleSystem particles = contactFlash;
        particles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);
        if (!contactFlashConfigured)
        {
            ParticleSystem.MainModule main = particles.main;
            main.startLifetime = lifetime;
            main.startSize = size;
            main.startColor = color;
            main.maxParticles = 2;

            ParticleSystem.SizeOverLifetimeModule sizeOverLifetime =
                particles.sizeOverLifetime;
            sizeOverLifetime.enabled = true;
            sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(
                1f,
                new AnimationCurve(
                    new Keyframe(0f, 0.42f),
                    new Keyframe(0.14f, 1f),
                    new Keyframe(1f, 1.22f)));
            contactFlashConfigured = true;
        }

        particles.Emit(new ParticleSystem.EmitParams
        {
            position = Vector3.zero,
            startLifetime = lifetime,
            startSize = size,
            startColor = color,
        }, 1);
        particles.Play(false);
    }

    void CreateLightningExplosion()
    {
        if (lightningExplosionTexture == null || additiveShader == null)
        {
            Debug.LogWarning(
                "[MonkTempleBellElementImpactVfx] Lightning impact " +
                "explosion texture could not be loaded.",
                this);
            return;
        }

        if (lightningExplosionMaterial == null)
        {
            lightningExplosionMaterial = new Material(additiveShader)
            {
                name = "M_MonkBellLightningImpactExplosion_Runtime",
                hideFlags = HideFlags.DontSave,
            };
            lightningExplosionMaterial.SetTexture(
                MainTextureId,
                lightningExplosionTexture);
            lightningExplosionMaterial.SetColor(TintId, Color.cyan);
            lightningExplosionMaterial.SetVector(
                UvTransformId,
                new Vector4(1f, 1f, 0f, 0f));
            lightningExplosionMaterial.SetFloat(OpacityId, 1f);
            lightningExplosionMaterial.SetFloat(BrightnessPowerId, 1.15f);
            lightningExplosionMaterial.SetFloat(MonochromeTintId, 1f);
            lightningExplosionMaterial.SetFloat(WhiteCoreStrengthId, 0.82f);
        }

        if (lightningExplosion == null)
        {
            lightningExplosion = CreateParticleSystem(
                "LightningContactExplosion",
                lightningExplosionMaterial,
                ParticleSystemRenderMode.Billboard,
                ParticleSystemSimulationSpace.Local,
                112);
        }
        ParticleSystem particles = lightningExplosion;
        particles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);
        if (!lightningExplosionConfigured)
        {
            ParticleSystem.MainModule main = particles.main;
            main.startLifetime = 0.17f;
            main.startSize = 1.45f * ContactVisualScale;
            main.startColor = Color.white;
            main.maxParticles = 2;

            ParticleSystem.SizeOverLifetimeModule sizeOverLifetime =
                particles.sizeOverLifetime;
            sizeOverLifetime.enabled = true;
            sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(
                1f,
                new AnimationCurve(
                    new Keyframe(0f, 0.3f),
                    new Keyframe(0.08f, 0.78f),
                    new Keyframe(0.28f, 1f),
                    new Keyframe(1f, 1.18f)));

            ParticleSystem.ColorOverLifetimeModule colorOverLifetime =
                particles.colorOverLifetime;
            colorOverLifetime.enabled = true;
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
                    new GradientAlphaKey(1f, 0.035f),
                    new GradientAlphaKey(0.82f, 0.34f),
                    new GradientAlphaKey(0f, 1f),
                });
            colorOverLifetime.color = gradient;
            lightningExplosionConfigured = true;
        }

        particles.Emit(new ParticleSystem.EmitParams
        {
            position = Vector3.zero,
            rotation = Random.Range(-0.18f, 0.18f),
            startLifetime = 0.17f,
            startSize = 1.45f * ContactVisualScale,
            startColor = Color.white,
        }, 1);
        particles.Play(false);
    }

    void CreateIceMaterials()
    {
        if (iceCrystalShader != null)
        {
            iceCrystalMaterial = new Material(iceCrystalShader)
            {
                name = "M_MonkBellIceImpactShards_Runtime",
                hideFlags = HideFlags.DontSave,
            };
            iceCrystalMaterial.SetTexture("_NoiseMap", iceNoiseTexture);
            iceCrystalMaterial.SetTexture("_NormalMap", iceNormalTexture);
            iceCrystalMaterial.SetColor(
                "_SurfaceColor",
                new Color(0.82f, 0.96f, 1f, 1f));
            iceCrystalMaterial.SetColor(
                "_DepthColor",
                new Color(0.05f, 0.24f, 0.34f, 1f));
            iceCrystalMaterial.SetColor(
                "_EdgeColor",
                new Color(0.9f, 1.15f, 1.45f, 1f));
            iceCrystalMaterial.SetFloat("_NoiseScale", 2.4f);
            iceCrystalMaterial.SetFloat("_NormalStrength", 0.35f);
            iceCrystalMaterial.SetFloat("_HeightRatio", 0.08f);
            iceCrystalMaterial.SetFloat("_BaseReflectFraction", 0.04f);
            iceCrystalMaterial.SetFloat("_GlowContrast", 0.1f);
            iceCrystalMaterial.SetFloat("_InteriorEmission", 0.62f);
            iceCrystalMaterial.SetFloat("_EdgeEmission", 2.4f);
            iceCrystalMaterial.SetFloat("_Visibility", 1f);
        }

        if (iceSparkShader != null)
        {
            iceSparkMaterial = new Material(iceSparkShader)
            {
                name = "M_MonkBellIceImpactStreaks_Runtime",
                hideFlags = HideFlags.DontSave,
            };
            iceSparkMaterial.SetColor(
                "_TintColor",
                new Color(0.3f, 0.88f, 1.45f, 1f));
            iceSparkMaterial.SetFloat("_Intensity", 3.4f);
        }

        if (iceMistShader != null)
        {
            iceMistMaterial = new Material(iceMistShader)
            {
                name = "M_MonkBellIceImpactMist_Runtime",
                hideFlags = HideFlags.DontSave,
            };
            iceMistMaterial.SetTexture("_NoiseMap", iceNoiseTexture);
            iceMistMaterial.SetColor(
                "_TintColor",
                new Color(0.58f, 0.9f, 1.15f, 1f));
            iceMistMaterial.SetFloat("_Intensity", 1.35f);
            iceMistMaterial.SetFloat("_Opacity", 0.48f);
        }
    }

    void CreateIceShards(Vector3 hitDirection)
    {
        if (iceShardMesh == null || iceCrystalMaterial == null)
        {
            Debug.LogWarning(
                "[MonkTempleBellElementImpactVfx] Ice shard mesh or " +
                "material could not be loaded.",
                this);
            return;
        }

        ParticleSystem particles = CreateParticleSystem(
            "IceContactShards",
            iceCrystalMaterial,
            ParticleSystemRenderMode.Mesh,
            ParticleSystemSimulationSpace.World,
            106);
        ParticleSystem.MainModule main = particles.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.58f, 0.92f);
        main.startSize3D = true;
        main.startSize = 1f;
        main.gravityModifier = new ParticleSystem.MinMaxCurve(0.72f, 1.12f);
        main.maxParticles = 24;

        ParticleSystem.SizeOverLifetimeModule sizeOverLifetime =
            particles.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(
            1f,
            new AnimationCurve(
                new Keyframe(0f, 0.55f),
                new Keyframe(0.12f, 1f),
                new Keyframe(0.78f, 0.86f),
                new Keyframe(1f, 0f)));

        ParticleSystem.RotationOverLifetimeModule rotation =
            particles.rotationOverLifetime;
        rotation.enabled = true;
        rotation.separateAxes = true;
        rotation.x = new ParticleSystem.MinMaxCurve(-3.4f, 3.4f);
        rotation.y = new ParticleSystem.MinMaxCurve(-4.6f, 4.6f);
        rotation.z = new ParticleSystem.MinMaxCurve(-3.4f, 3.4f);

        ParticleSystemRenderer renderer =
            particles.GetComponent<ParticleSystemRenderer>();
        renderer.mesh = iceShardMesh;
        renderer.alignment = ParticleSystemRenderSpace.World;
        renderer.enableGPUInstancing = true;

        float meshSize = Mathf.Max(
            iceShardMesh.bounds.size.x,
            Mathf.Max(
                iceShardMesh.bounds.size.y,
                iceShardMesh.bounds.size.z));
        float inverseMeshSize = 1f / Mathf.Max(0.001f, meshSize);
        for (int index = 0; index < 14; index++)
        {
            Vector3 randomDirection = Random.onUnitSphere;
            randomDirection.y = Mathf.Abs(randomDirection.y) + 0.18f;
            Vector3 direction =
                (randomDirection + hitDirection * 0.45f).normalized;
            float shardSize = Random.Range(0.12f, 0.28f) *
                ContactVisualScale * inverseMeshSize;
            particles.Emit(new ParticleSystem.EmitParams
            {
                position = transform.position +
                    Random.insideUnitSphere * 0.08f,
                velocity = direction * Random.Range(2.1f, 4.9f),
                startLifetime = Random.Range(0.58f, 0.92f),
                startSize3D = Vector3.one * shardSize,
                rotation3D = new Vector3(
                    Random.Range(0f, 360f),
                    Random.Range(0f, 360f),
                    Random.Range(0f, 360f)),
                startColor = Color.white,
            }, 1);
        }
        particles.Play(false);
    }

    void CreateIceStreaks(Vector3 hitDirection)
    {
        if (iceSparkMaterial == null)
            return;

        ParticleSystem particles = CreateParticleSystem(
            "IceContactStreaks",
            iceSparkMaterial,
            ParticleSystemRenderMode.Stretch,
            ParticleSystemSimulationSpace.World,
            108);
        ParticleSystem.MainModule main = particles.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.16f, 0.34f);
        main.startSize = new ParticleSystem.MinMaxCurve(
            0.045f * ContactVisualScale,
            0.1f * ContactVisualScale);
        main.gravityModifier = 0.18f;
        main.maxParticles = 32;

        ParticleSystem.ColorOverLifetimeModule colorOverLifetime =
            particles.colorOverLifetime;
        colorOverLifetime.enabled = true;
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(new Color(0.44f, 0.9f, 1f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(1f, 0.08f),
                new GradientAlphaKey(0f, 1f),
            });
        colorOverLifetime.color = gradient;

        ParticleSystemRenderer renderer =
            particles.GetComponent<ParticleSystemRenderer>();
        renderer.lengthScale = 4.4f;
        renderer.velocityScale = 0.28f;
        renderer.cameraVelocityScale = 0f;

        for (int index = 0; index < 18; index++)
        {
            Vector3 randomDirection = Random.onUnitSphere;
            randomDirection.y = Mathf.Abs(randomDirection.y) * 0.7f + 0.1f;
            Vector3 direction =
                (randomDirection + hitDirection * 0.32f).normalized;
            particles.Emit(new ParticleSystem.EmitParams
            {
                position = transform.position,
                velocity = direction * Random.Range(3.2f, 6.5f),
                startLifetime = Random.Range(0.16f, 0.34f),
                startSize = Random.Range(0.045f, 0.1f) *
                    ContactVisualScale,
                startColor = Color.white,
            }, 1);
        }
        particles.Play(false);
    }

    void CreateIceMist(Vector3 hitDirection)
    {
        if (iceMistMaterial == null)
            return;

        ParticleSystem particles = CreateParticleSystem(
            "IceContactMist",
            iceMistMaterial,
            ParticleSystemRenderMode.Billboard,
            ParticleSystemSimulationSpace.World,
            104);
        ParticleSystem.MainModule main = particles.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.36f, 0.68f);
        main.startSize = new ParticleSystem.MinMaxCurve(
            0.28f * ContactVisualScale,
            0.62f * ContactVisualScale);
        main.startRotation = new ParticleSystem.MinMaxCurve(
            -Mathf.PI,
            Mathf.PI);
        main.maxParticles = 16;

        ParticleSystem.ColorOverLifetimeModule colorOverLifetime =
            particles.colorOverLifetime;
        colorOverLifetime.enabled = true;
        Gradient gradient = new();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(new Color(0.58f, 0.9f, 1f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(0.7f, 0.14f),
                new GradientAlphaKey(0f, 1f),
            });
        colorOverLifetime.color = gradient;

        for (int index = 0; index < 8; index++)
        {
            Vector3 drift = Random.insideUnitSphere * 0.5f;
            drift.y = Mathf.Abs(drift.y) * 0.45f + 0.08f;
            drift += hitDirection * Random.Range(0.08f, 0.3f);
            particles.Emit(new ParticleSystem.EmitParams
            {
                position = transform.position +
                    Random.insideUnitSphere *
                    (0.12f * ContactVisualScale),
                velocity = drift,
                startLifetime = Random.Range(0.36f, 0.68f),
                startSize = Random.Range(0.28f, 0.62f) *
                    ContactVisualScale,
                startColor = Color.white,
            }, 1);
        }
        particles.Play(false);
    }

    void CreateFlashLight(
        Color color,
        float range,
        float intensity,
        float duration)
    {
        if (flashLight == null)
        {
            GameObject lightObject = new("ElementContactLight")
            {
                hideFlags = HideFlags.DontSave,
            };
            lightObject.transform.SetParent(transform, false);
            flashLight = lightObject.AddComponent<Light>();
        }
        flashLight.type = LightType.Point;
        flashLight.color = color;
        flashLight.range = range;
        flashLight.intensity = intensity;
        flashLight.shadows = LightShadows.None;
        flashLight.renderMode = LightRenderMode.ForcePixel;
        flashLight.bounceIntensity = 0f;
        initialLightIntensity = intensity;
        lightDuration = duration;
    }

    ParticleSystem CreateParticleSystem(
        string objectName,
        Material material,
        ParticleSystemRenderMode renderMode,
        ParticleSystemSimulationSpace simulationSpace,
        int sortingOrder)
    {
        GameObject particleObject = new(objectName)
        {
            hideFlags = HideFlags.DontSave,
        };
        particleObject.transform.SetParent(transform, false);
        ParticleSystem particles =
            particleObject.AddComponent<ParticleSystem>();
        particles.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = particles.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 0.12f;
        main.startSpeed = 0f;
        main.startColor = Color.white;
        main.simulationSpace = simulationSpace;
        main.stopAction = ParticleSystemStopAction.None;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = false;

        ParticleSystemRenderer renderer =
            particleObject.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.renderMode = renderMode;
        renderer.sortingOrder = sortingOrder;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
        particleSystems.Add(particles);
        return particles;
    }

    static MonkTempleBellElementImpactVfx Acquire()
    {
        while (available.Count > 0)
        {
            MonkTempleBellElementImpactVfx effect = available.Dequeue();
            if (effect == null)
                continue;
            effect.gameObject.SetActive(true);
            return effect;
        }

        MonkTempleBellElementImpactVfx created = CreatePooledEffect();
        if (created != null)
            created.gameObject.SetActive(true);
        return created;
    }

    static MonkTempleBellElementImpactVfx CreatePooledEffect()
    {
        if (additiveShader == null)
            return null;
        GameObject effectObject = new("MonkTempleBellElementImpactVfx_Pooled")
        {
            hideFlags = HideFlags.DontSave,
        };
        DontDestroyOnLoad(effectObject);
        MonkTempleBellElementImpactVfx effect =
            effectObject.AddComponent<MonkTempleBellElementImpactVfx>();
        all.Add(effect);
        return effect;
    }

    static void ReturnToPool(MonkTempleBellElementImpactVfx effect)
    {
        if (effect == null || !effect.gameObject.activeSelf)
            return;
        for (int index = 0; index < effect.particleSystems.Count; index++)
        {
            effect.particleSystems[index]?.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        if (effect.flashLight != null)
            effect.flashLight.enabled = false;
        effect.elapsed = 0f;
        effect.gameObject.SetActive(false);
        available.Enqueue(effect);
    }

    void OnDestroy()
    {
        DestroyRuntimeObject(flashMaterial);
        DestroyRuntimeObject(lightningExplosionMaterial);
        DestroyRuntimeObject(iceCrystalMaterial);
        DestroyRuntimeObject(iceSparkMaterial);
        DestroyRuntimeObject(iceMistMaterial);
        DestroyRuntimeObject(flashTexture);
    }

    static void DestroyRuntimeObject(Object target)
    {
        if (target != null)
            Destroy(target);
    }

    static Vector3 ResolveHitDirection(Vector3 hitDirection)
    {
        if (hitDirection.sqrMagnitude <= 0.0001f)
            return Vector3.forward;
        return hitDirection.normalized;
    }

    static Texture2D CreateSoftFlashTexture()
    {
        const int size = 48;
        Texture2D texture = new(
            size,
            size,
            TextureFormat.RGBA32,
            false,
            true)
        {
            name = "T_MonkBellElementContactFlash_Runtime",
            hideFlags = HideFlags.DontSave,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };
        Color[] pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 point = new(
                    (x + 0.5f) / size * 2f - 1f,
                    (y + 0.5f) / size * 2f - 1f);
                float radial = Mathf.Clamp01(1f - point.magnitude);
                float core = Mathf.Pow(radial, 2.1f);
                pixels[y * size + x] = new Color(core, core, core, radial);
            }
        }
        texture.SetPixels(pixels);
        texture.Apply(false, true);
        return texture;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        additiveShader = null;
        iceCrystalShader = null;
        iceSparkShader = null;
        iceMistShader = null;
        lightningExplosionTexture = null;
        iceNoiseTexture = null;
        iceNormalTexture = null;
        iceCrystalModel = null;
        iceShardMesh = null;
        resourcesLoaded = false;
        available = new Queue<MonkTempleBellElementImpactVfx>();
        all = new List<MonkTempleBellElementImpactVfx>();
    }
}
