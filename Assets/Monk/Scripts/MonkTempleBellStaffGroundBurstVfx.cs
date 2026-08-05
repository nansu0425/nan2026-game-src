using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Short gold burst played where the Monk's staff meets the ground during Q.
/// This is independent from the falling bell's landing smoke and gameplay
/// shockwave.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("")]
public sealed class MonkTempleBellStaffGroundBurstVfx : MonoBehaviour
{
    const string AdditiveShaderResourcePath =
        "VFX/TempleBell/Shaders/MonkBellVfxAdditive";
    const float TotalDuration = 0.68f;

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

    static readonly Color GoldTint = new(1.7f, 0.72f, 0.07f, 1f);
    static readonly Color PaleGoldTint = new(2.3f, 1.34f, 0.22f, 1f);
    static Queue<MonkTempleBellStaffGroundBurstVfx> available = new();
    static List<MonkTempleBellStaffGroundBurstVfx> all = new();

    public static int PoolSize => all.Count;
    static Shader cachedShader;

    sealed class BurstCard
    {
        public Transform Transform;
        public MeshRenderer Renderer;
        public MaterialPropertyBlock Properties;
    }

    Material cardMaterial;
    Material flashMaterial;
    Material sparkMaterial;
    Texture2D burstTexture;
    Texture2D ringTexture;
    Texture2D streakTexture;
    Mesh quadMesh;
    BurstCard coreCard;
    BurstCard primaryRing;
    BurstCard secondaryRing;
    Light burstLight;
    ParticleSystem flash;
    ParticleSystem sparks;
    float elapsed;
    float visualRadius;
    bool initialized;

    public static void PreloadAssets()
    {
        if (!EnsureShader() || all.Count > 0)
            return;
        MonkTempleBellStaffGroundBurstVfx effect = CreatePooledEffect();
        if (effect != null)
            ReturnToPool(effect);
    }

    public static MonkTempleBellStaffGroundBurstVfx Play(
        Vector3 groundPosition,
        Vector3 facingDirection,
        float radius = 1.8f)
    {
        if (!EnsureShader())
        {
            Debug.LogWarning(
                "[MonkTempleBellStaffGroundBurstVfx] Additive shader " +
                "could not be loaded.");
            return null;
        }

        facingDirection = Vector3.ProjectOnPlane(
            facingDirection,
            Vector3.up);
        if (facingDirection.sqrMagnitude <= 0.0001f)
            facingDirection = Vector3.forward;

        MonkTempleBellStaffGroundBurstVfx effect = TakeFromPool();
        if (effect == null)
            return null;
        effect.transform.SetPositionAndRotation(
            groundPosition + Vector3.up * 0.035f,
            Quaternion.LookRotation(
                Vector3.up,
                facingDirection.normalized));
        effect.gameObject.SetActive(true);
        effect.Restart(radius);
        return effect;
    }

    void Initialize(float radius)
    {
        visualRadius = Mathf.Max(0.8f, radius);
        quadMesh = CreateQuadMesh();
        burstTexture = CreateBurstTexture(96);
        ringTexture = CreateRingTexture(96);
        streakTexture = CreateStreakTexture(48);

        cardMaterial = CreateMaterial(
            cachedShader,
            "M_MonkBellStaffGroundCards_Runtime",
            Texture2D.whiteTexture,
            PaleGoldTint,
            1f,
            0.62f);
        flashMaterial = CreateMaterial(
            cachedShader,
            "M_MonkBellStaffGroundFlash_Runtime",
            burstTexture,
            PaleGoldTint,
            1.15f,
            0.8f);
        sparkMaterial = CreateMaterial(
            cachedShader,
            "M_MonkBellStaffGroundSparks_Runtime",
            streakTexture,
            GoldTint,
            1.25f,
            0.62f);

        coreCard = CreateCard(
            "GoldGroundBurstCore",
            burstTexture,
            PaleGoldTint,
            0f,
            44);
        primaryRing = CreateCard(
            "GoldGroundBurstRing",
            ringTexture,
            GoldTint,
            -11f,
            42);
        secondaryRing = CreateCard(
            "GoldGroundBurstAfterRing",
            ringTexture,
            PaleGoldTint,
            19f,
            41);

        CreateBurstLight();
        initialized = true;
        Restart(radius);
    }

    void Restart(float radius)
    {
        elapsed = 0f;
        visualRadius = Mathf.Max(0.8f, radius);
        CreateFlashParticles();
        CreateRadialSparks();
        if (burstLight != null)
            burstLight.range = visualRadius * 2.4f;
        UpdateVisuals();
    }

    void Update()
    {
        if (!initialized)
            return;

        elapsed += Time.deltaTime;
        UpdateVisuals();
        if (elapsed >= TotalDuration)
            ReturnToPool(this);
    }

    void UpdateVisuals()
    {
        float coreProgress = Mathf.Clamp01(elapsed / 0.2f);
        float coreAttack = SmoothRange(0f, 0.08f, coreProgress);
        float coreFade = 1f - SmoothRange(0.22f, 1f, coreProgress);
        SetCard(
            coreCard,
            Mathf.Lerp(
                visualRadius * 0.32f,
                visualRadius * 1.38f,
                EaseOut(coreProgress, 3.4f)),
            coreAttack * coreFade * 1.2f);

        UpdateRing(
            primaryRing,
            elapsed - 0.015f,
            0.38f,
            visualRadius * 0.3f,
            visualRadius * 2f,
            0.92f);
        UpdateRing(
            secondaryRing,
            elapsed - 0.075f,
            0.46f,
            visualRadius * 0.22f,
            visualRadius * 1.72f,
            0.52f);

        if (burstLight != null)
        {
            float lightProgress = Mathf.Clamp01(elapsed / 0.26f);
            burstLight.intensity =
                (1f - SmoothRange(0.05f, 1f, lightProgress)) * 6.5f;
            burstLight.enabled = burstLight.intensity > 0.01f;
        }
    }

    void UpdateRing(
        BurstCard card,
        float age,
        float duration,
        float startScale,
        float endScale,
        float maximumOpacity)
    {
        if (age < 0f)
        {
            SetCard(card, startScale, 0f);
            return;
        }

        float progress = Mathf.Clamp01(age / duration);
        float attack = SmoothRange(0f, 0.09f, progress);
        float fade = 1f - SmoothRange(0.38f, 1f, progress);
        SetCard(
            card,
            Mathf.Lerp(startScale, endScale, EaseOut(progress, 3f)),
            attack * fade * maximumOpacity);
    }

    BurstCard CreateCard(
        string objectName,
        Texture texture,
        Color tint,
        float rotationDegrees,
        int sortingOrder)
    {
        GameObject cardObject = new(objectName)
        {
            hideFlags = HideFlags.DontSave,
        };
        cardObject.transform.SetParent(transform, false);
        cardObject.transform.localPosition = Vector3.forward * 0.012f;
        cardObject.transform.localRotation =
            Quaternion.AngleAxis(rotationDegrees, Vector3.forward);

        MeshFilter filter = cardObject.AddComponent<MeshFilter>();
        filter.sharedMesh = quadMesh;
        MeshRenderer renderer = cardObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = cardMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
        renderer.sortingOrder = sortingOrder;

        MaterialPropertyBlock properties = new();
        properties.SetTexture(MainTextureId, texture);
        properties.SetColor(TintId, tint);
        properties.SetVector(
            UvTransformId,
            new Vector4(1f, 1f, 0f, 0f));
        properties.SetFloat(OpacityId, 0f);
        properties.SetFloat(BrightnessPowerId, 0.72f);
        properties.SetFloat(MonochromeTintId, 1f);
        properties.SetFloat(WhiteCoreStrengthId, 0.58f);
        renderer.SetPropertyBlock(properties);

        return new BurstCard
        {
            Transform = cardObject.transform,
            Renderer = renderer,
            Properties = properties,
        };
    }

    void SetCard(BurstCard card, float scale, float opacity)
    {
        if (card == null)
            return;
        card.Renderer.enabled = opacity > 0.001f;
        card.Transform.localScale = new Vector3(scale, scale, 1f);
        card.Properties.SetFloat(OpacityId, Mathf.Max(0f, opacity));
        card.Renderer.SetPropertyBlock(card.Properties);
    }

    void CreateFlashParticles()
    {
        if (flash == null)
        {
            flash = CreateParticleSystem(
                "GoldGroundBurstFlash",
                ParticleSystemRenderMode.Billboard,
                flashMaterial,
                46);
        }
        flash.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = flash.main;
        main.startLifetime = 0.14f;
        main.startSize = visualRadius * 0.72f;
        main.maxParticles = 2;

        ParticleSystem.EmitParams emit = new()
        {
            position = transform.position + Vector3.up * 0.18f,
            startLifetime = 0.14f,
            startSize = visualRadius * 0.72f,
            startColor = Color.white,
        };
        flash.Emit(emit, 1);
        flash.Play(false);
    }

    void CreateRadialSparks()
    {
        if (sparks == null)
        {
            sparks = CreateParticleSystem(
                "GoldGroundBurstSparks",
                ParticleSystemRenderMode.Stretch,
                sparkMaterial,
                45);
        }
        sparks.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = sparks.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.42f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.095f);
        main.gravityModifier = 0.72f;
        main.maxParticles = 48;

        ParticleSystemRenderer renderer =
            sparks.GetComponent<ParticleSystemRenderer>();
        renderer.lengthScale = 1.5f;
        renderer.velocityScale = 0.22f;
        renderer.cameraVelocityScale = 0f;

        const int SparkCount = 34;
        for (int index = 0; index < SparkCount; index++)
        {
            float angle = index * (360f / SparkCount) +
                Random.Range(-4.5f, 4.5f);
            Vector3 direction = Quaternion.AngleAxis(
                angle,
                Vector3.up) * Vector3.forward;
            Vector3 velocity = direction * Random.Range(3.6f, 7.8f) +
                Vector3.up * Random.Range(0.35f, 2.1f);
            ParticleSystem.EmitParams emit = new()
            {
                position = transform.position +
                    Vector3.up * Random.Range(0.035f, 0.13f),
                velocity = velocity,
                startLifetime = Random.Range(0.18f, 0.42f),
                startSize = Random.Range(0.035f, 0.095f),
                startColor = Color.Lerp(
                    new Color(1f, 0.42f, 0.015f, 1f),
                    new Color(1f, 0.96f, 0.42f, 1f),
                    Random.value),
            };
            sparks.Emit(emit, 1);
        }
        sparks.Play(false);
    }

    ParticleSystem CreateParticleSystem(
        string objectName,
        ParticleSystemRenderMode renderMode,
        Material material,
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
        main.duration = 0.05f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startSpeed = 0f;
        main.stopAction = ParticleSystemStopAction.None;
        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = false;

        ParticleSystem.ColorOverLifetimeModule color =
            particles.colorOverLifetime;
        color.enabled = true;
        color.color = new ParticleSystem.MinMaxGradient(
            new Gradient
            {
                colorKeys = new[]
                {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(
                        new Color(1f, 0.62f, 0.08f, 1f),
                        1f),
                },
                alphaKeys = new[]
                {
                    new GradientAlphaKey(1f, 0f),
                    new GradientAlphaKey(0.9f, 0.32f),
                    new GradientAlphaKey(0f, 1f),
                },
            });

        ParticleSystemRenderer renderer =
            particleObject.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = renderMode;
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.sortingOrder = sortingOrder;
        return particles;
    }

    void CreateBurstLight()
    {
        GameObject lightObject = new("GoldGroundBurstLight")
        {
            hideFlags = HideFlags.DontSave,
        };
        lightObject.transform.SetParent(transform, false);
        lightObject.transform.localPosition = Vector3.forward * 0.22f;
        burstLight = lightObject.AddComponent<Light>();
        burstLight.type = LightType.Point;
        burstLight.color = new Color(1f, 0.62f, 0.1f, 1f);
        burstLight.range = visualRadius * 2.4f;
        burstLight.intensity = 0f;
        burstLight.shadows = LightShadows.None;
        burstLight.renderMode = LightRenderMode.ForcePixel;
        burstLight.bounceIntensity = 0f;
    }

    void OnDestroy()
    {
        if (cardMaterial != null)
            Destroy(cardMaterial);
        if (flashMaterial != null)
            Destroy(flashMaterial);
        if (sparkMaterial != null)
            Destroy(sparkMaterial);
        if (burstTexture != null)
            Destroy(burstTexture);
        if (ringTexture != null)
            Destroy(ringTexture);
        if (streakTexture != null)
            Destroy(streakTexture);
        if (quadMesh != null)
            Destroy(quadMesh);
    }

    static bool EnsureShader()
    {
        if (cachedShader != null)
            return true;
        cachedShader = Resources.Load<Shader>(AdditiveShaderResourcePath);
        if (cachedShader == null)
        {
            cachedShader = Shader.Find(
                "NAN2026/VFX/Monk Bell Additive");
        }
        return cachedShader != null;
    }

    static MonkTempleBellStaffGroundBurstVfx TakeFromPool()
    {
        while (available.Count > 0)
        {
            MonkTempleBellStaffGroundBurstVfx effect = available.Dequeue();
            if (effect != null)
                return effect;
        }
        return CreatePooledEffect();
    }

    static MonkTempleBellStaffGroundBurstVfx CreatePooledEffect()
    {
        if (!EnsureShader())
            return null;
        GameObject effectObject = new(
            "MonkTempleBellStaffGroundBurstVfx_Pooled")
        {
            hideFlags = HideFlags.DontSave,
        };
        DontDestroyOnLoad(effectObject);
        MonkTempleBellStaffGroundBurstVfx effect =
            effectObject.AddComponent<MonkTempleBellStaffGroundBurstVfx>();
        effect.Initialize(1.8f);
        all.Add(effect);
        return effect;
    }

    static void ReturnToPool(MonkTempleBellStaffGroundBurstVfx effect)
    {
        if (effect == null || !effect.gameObject.activeSelf)
            return;
        if (effect.flash != null)
        {
            effect.flash.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        if (effect.sparks != null)
        {
            effect.sparks.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        if (effect.burstLight != null)
            effect.burstLight.enabled = false;
        effect.gameObject.SetActive(false);
        available.Enqueue(effect);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        available = new Queue<MonkTempleBellStaffGroundBurstVfx>();
        all = new List<MonkTempleBellStaffGroundBurstVfx>();
        cachedShader = null;
    }

    static Material CreateMaterial(
        Shader shader,
        string materialName,
        Texture texture,
        Color tint,
        float opacity,
        float whiteCoreStrength)
    {
        Material material = new(shader)
        {
            name = materialName,
            hideFlags = HideFlags.DontSave,
        };
        material.SetTexture(MainTextureId, texture);
        material.SetColor(TintId, tint);
        material.SetVector(
            UvTransformId,
            new Vector4(1f, 1f, 0f, 0f));
        material.SetFloat(OpacityId, opacity);
        material.SetFloat(BrightnessPowerId, 0.72f);
        material.SetFloat(MonochromeTintId, 1f);
        material.SetFloat(WhiteCoreStrengthId, whiteCoreStrength);
        return material;
    }

    static Mesh CreateQuadMesh()
    {
        Mesh mesh = new()
        {
            name = "MonkBellStaffGroundBurstQuad_Runtime",
            hideFlags = HideFlags.DontSave,
            vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f),
            },
            uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f),
            },
            colors = new[]
            {
                Color.white,
                Color.white,
                Color.white,
                Color.white,
            },
            triangles = new[] { 0, 2, 1, 0, 3, 2 },
        };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    static Texture2D CreateBurstTexture(int size)
    {
        return CreateProceduralTexture(
            "T_MonkBellStaffGroundBurst_Runtime",
            size,
            (radius, angle) =>
            {
                float core = Mathf.Pow(Mathf.Clamp01(1f - radius), 3.2f);
                float rays = Mathf.Pow(
                    Mathf.Abs(Mathf.Cos(angle * 6f)),
                    22f) * Mathf.Pow(Mathf.Clamp01(1f - radius), 1.35f);
                float fineRays = Mathf.Pow(
                    Mathf.Abs(Mathf.Cos(angle * 11f + 0.4f)),
                    36f) * Mathf.Pow(Mathf.Clamp01(1f - radius), 2f);
                return Mathf.Clamp01(core * 1.25f + rays + fineRays * 0.7f);
            });
    }

    static Texture2D CreateRingTexture(int size)
    {
        return CreateProceduralTexture(
            "T_MonkBellStaffGroundRing_Runtime",
            size,
            (radius, angle) =>
            {
                float ring = Mathf.Clamp01(
                    1f - Mathf.Abs(radius - 0.68f) / 0.105f);
                ring = Mathf.Pow(ring, 1.4f);
                float angularBreak = Mathf.Lerp(
                    0.5f,
                    1f,
                    Mathf.Pow(Mathf.Abs(Mathf.Sin(angle * 5.5f)), 0.45f));
                return ring * angularBreak;
            });
    }

    static Texture2D CreateStreakTexture(int size)
    {
        return CreateProceduralTexture(
            "T_MonkBellStaffGroundStreak_Runtime",
            size,
            (radius, _) => Mathf.Pow(Mathf.Clamp01(1f - radius), 1.6f));
    }

    static Texture2D CreateProceduralTexture(
        string textureName,
        int size,
        System.Func<float, float, float> sample)
    {
        Texture2D texture = new(
            size,
            size,
            TextureFormat.RGBA32,
            false,
            true)
        {
            name = textureName,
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
                float brightness = sample(
                    point.magnitude,
                    Mathf.Atan2(point.y, point.x));
                pixels[y * size + x] = new Color(
                    brightness,
                    brightness,
                    brightness,
                    1f);
            }
        }
        texture.SetPixels(pixels);
        texture.Apply(false, true);
        return texture;
    }

    static float EaseOut(float progress, float power) =>
        1f - Mathf.Pow(1f - Mathf.Clamp01(progress), power);

    static float SmoothRange(float start, float end, float value)
    {
        float progress = Mathf.InverseLerp(start, end, value);
        return progress * progress * (3f - 2f * progress);
    }
}
