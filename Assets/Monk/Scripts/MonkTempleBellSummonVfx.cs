using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Drops the Temple Bell from overhead. The descent uses restrained neutral
/// speed streaks and a warm bell glow. Landing restores the original bell
/// materials and plays only the reused radial air/smoke spread; the separate
/// gold ground burst belongs to the Monk's staff contact during Q.
/// </summary>
[DisallowMultipleComponent]
public sealed class MonkTempleBellSummonVfx : MonoBehaviour
{
    const string AdditiveShaderResourcePath =
        "VFX/TempleBell/Shaders/MonkBellVfxAdditive";
    const float DropHeightValue = 6.5f;
    const float DropDurationValue = 0.48f;
    const float FallStreakInterval = 0.025f;

    static readonly int MainTextureId = Shader.PropertyToID("_MainTex");
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int EmissionColorId =
        Shader.PropertyToID("_EmissionColor");
    static readonly int TintId = Shader.PropertyToID("_Tint");
    static readonly int UvTransformId = Shader.PropertyToID("_UvTransform");
    static readonly int OpacityId = Shader.PropertyToID("_Opacity");
    static readonly int BrightnessPowerId =
        Shader.PropertyToID("_BrightnessPower");
    static readonly int MonochromeTintId =
        Shader.PropertyToID("_MonochromeTint");
    static readonly int WhiteCoreStrengthId =
        Shader.PropertyToID("_WhiteCoreStrength");

    MonkTempleBellTarget bellTarget;
    Vector3 groundPosition;
    Vector3 dropStartPosition;
    float bellDiameter = 1f;
    float bellHeight = 1f;
    float elapsed;
    float fallStreakAccumulator;
    bool initialized;
    bool landed;
    bool prepared;
    ParticleSystem fallStreaks;
    Material streakMaterial;
    Texture2D softStreakTexture;
    Renderer[] glowRenderers;
    Material[][] originalBellMaterials;
    Material[][] fallingGlowRendererMaterials;
    readonly List<Material> fallingGlowMaterials = new();
    AudioSource dropAudioSource;

    public const float DropDuration = DropDurationValue;
    public float DropHeight => DropHeightValue;
    public bool HasLanded => landed;
    public float DropAudioStartTime { get; private set; }

    public void Initialize(
        MonkTempleBellTarget target,
        Vector3 settledPosition,
        AudioClip dropImpactClip,
        float dropImpactVolume,
        float impactTimeInClip)
    {
        bellTarget = target;
        groundPosition = settledPosition;
        Prepare(target);
        elapsed = 0f;
        fallStreakAccumulator = 0f;
        landed = false;
        ApplyFallingGlow();
        if (fallStreaks != null)
        {
            fallStreaks.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
            fallStreaks.Play(false);
        }

        dropStartPosition = groundPosition + Vector3.up * DropHeightValue;
        transform.position = dropStartPosition;
        bellTarget?.SetSummoning(true);
        PlayDropImpactAudio(
            dropImpactClip,
            dropImpactVolume,
            impactTimeInClip);
        initialized = true;
    }

    public void Prepare(MonkTempleBellTarget target)
    {
        bellTarget = target;
        if (prepared)
            return;
        MeasureBell();
        PrepareFallingGlowResources();
        PrepareFallStreakResources();
        CreateFallStreaks();
        prepared = true;
    }

    public void StopForPool()
    {
        initialized = false;
        landed = false;
        elapsed = 0f;
        fallStreakAccumulator = 0f;
        RemoveFallingGlow();
        if (dropAudioSource != null)
        {
            dropAudioSource.Stop();
            dropAudioSource.clip = null;
        }
        DropAudioStartTime = 0f;
        if (fallStreaks != null)
        {
            fallStreaks.Stop(
                true,
                ParticleSystemStopBehavior.StopEmittingAndClear);
        }
    }

    void PlayDropImpactAudio(
        AudioClip clip,
        float volume,
        float impactTimeInClip)
    {
        if (clip == null || volume <= 0f)
            return;

        if (dropAudioSource == null)
            dropAudioSource = GetComponent<AudioSource>();
        if (dropAudioSource == null)
            dropAudioSource = gameObject.AddComponent<AudioSource>();

        dropAudioSource.Stop();
        dropAudioSource.playOnAwake = false;
        dropAudioSource.loop = false;
        dropAudioSource.spatialBlend = 1f;
        dropAudioSource.rolloffMode = AudioRolloffMode.Linear;
        dropAudioSource.minDistance = 3f;
        dropAudioSource.maxDistance = 35f;
        dropAudioSource.dopplerLevel = 0f;
        dropAudioSource.clip = clip;
        dropAudioSource.volume = Mathf.Clamp01(volume);
        dropAudioSource.pitch = 1f;

        float latestStartTime = Mathf.Max(0f, clip.length - 0.001f);
        DropAudioStartTime = Mathf.Clamp(
            Mathf.Max(0f, impactTimeInClip) - DropDurationValue,
            0f,
            latestStartTime);
        dropAudioSource.time = DropAudioStartTime;
        dropAudioSource.Play();
    }

    void Update()
    {
        if (!initialized || landed)
            return;

        elapsed += Time.deltaTime;
        float progress = Mathf.Clamp01(elapsed / DropDurationValue);
        float acceleratedProgress = Mathf.Pow(progress, 2.65f);
        transform.position = Vector3.LerpUnclamped(
            dropStartPosition,
            groundPosition,
            acceleratedProgress);
        EmitFallStreaks(Time.deltaTime, progress);

        if (progress < 1f)
            return;

        transform.position = groundPosition;
        landed = true;
        RemoveFallingGlow();
        if (fallStreaks != null)
        {
            fallStreaks.Stop(
                true,
                ParticleSystemStopBehavior.StopEmitting);
        }
        bellTarget?.SetSummoning(false);
        bellTarget?.PlayRadialSmoke();
        bellTarget?.ApplyLandingStun();
        bellTarget?.ActivateAggro();
    }

    void PrepareFallingGlowResources()
    {
        if (glowRenderers != null &&
            originalBellMaterials != null &&
            fallingGlowRendererMaterials != null)
        {
            return;
        }

        Transform visualRoot = bellTarget != null
            ? bellTarget.VisualPivot
            : null;
        glowRenderers = visualRoot != null
            ? visualRoot.GetComponentsInChildren<Renderer>(true)
            : GetComponentsInChildren<Renderer>(true);
        originalBellMaterials = new Material[glowRenderers.Length][];
        fallingGlowRendererMaterials =
            new Material[glowRenderers.Length][];

        for (int rendererIndex = 0;
            rendererIndex < glowRenderers.Length;
            rendererIndex++)
        {
            Renderer bellRenderer = glowRenderers[rendererIndex];
            if (bellRenderer == null ||
                bellRenderer is ParticleSystemRenderer)
            {
                continue;
            }

            Material[] originals = bellRenderer.sharedMaterials;
            originalBellMaterials[rendererIndex] = originals;
            Material[] glowingMaterials = new Material[originals.Length];
            for (int materialIndex = 0;
                materialIndex < originals.Length;
                materialIndex++)
            {
                Material original = originals[materialIndex];
                if (original == null)
                    continue;

                Material glowing = new(original)
                {
                    name = original.name + "_FallingGlow_Runtime",
                    hideFlags = HideFlags.DontSave,
                };
                ApplyYellowGlow(glowing);
                glowingMaterials[materialIndex] = glowing;
                fallingGlowMaterials.Add(glowing);
            }
            fallingGlowRendererMaterials[rendererIndex] = glowingMaterials;
        }
    }

    void ApplyFallingGlow()
    {
        PrepareFallingGlowResources();
        if (glowRenderers == null || fallingGlowRendererMaterials == null)
            return;
        int count = Mathf.Min(
            glowRenderers.Length,
            fallingGlowRendererMaterials.Length);
        for (int index = 0; index < count; index++)
        {
            if (glowRenderers[index] != null &&
                fallingGlowRendererMaterials[index] != null)
            {
                glowRenderers[index].sharedMaterials =
                    fallingGlowRendererMaterials[index];
            }
        }
    }

    static void ApplyYellowGlow(Material material)
    {
        Color warmGold = new(2.35f, 1.28f, 0.16f, 1f);
        if (material.HasProperty(BaseColorId))
            material.SetColor(BaseColorId, warmGold);
        if (material.HasProperty(ColorId))
            material.SetColor(ColorId, warmGold);
        if (!material.HasProperty(EmissionColorId))
            return;

        material.EnableKeyword("_EMISSION");
        material.SetColor(
            EmissionColorId,
            new Color(6.2f, 2.75f, 0.28f, 1f));
    }

    void RemoveFallingGlow()
    {
        if (glowRenderers != null && originalBellMaterials != null)
        {
            int count = Mathf.Min(
                glowRenderers.Length,
                originalBellMaterials.Length);
            for (int index = 0; index < count; index++)
            {
                if (glowRenderers[index] != null &&
                    originalBellMaterials[index] != null)
                {
                    glowRenderers[index].sharedMaterials =
                        originalBellMaterials[index];
                }
            }
        }

    }

    void MeasureBell()
    {
        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
        bool hasBounds = false;
        Bounds combinedBounds = default;
        for (int index = 0; index < renderers.Length; index++)
        {
            Renderer renderer = renderers[index];
            if (renderer == null || renderer is ParticleSystemRenderer)
                continue;
            if (!hasBounds)
            {
                combinedBounds = renderer.bounds;
                hasBounds = true;
            }
            else
            {
                combinedBounds.Encapsulate(renderer.bounds);
            }
        }

        if (!hasBounds)
            return;
        bellDiameter = Mathf.Max(
            0.5f,
            Mathf.Max(combinedBounds.size.x, combinedBounds.size.z));
        bellHeight = Mathf.Max(0.5f, combinedBounds.size.y);
    }

    void PrepareFallStreakResources()
    {
        if (streakMaterial != null)
            return;
        Shader additiveShader = Resources.Load<Shader>(
            AdditiveShaderResourcePath);
        if (additiveShader == null)
        {
            additiveShader = Shader.Find(
                "NAN2026/VFX/Monk Bell Additive");
        }
        if (additiveShader == null)
            return;

        softStreakTexture = CreateSoftStreakTexture();
        streakMaterial = new Material(additiveShader)
        {
            name = "M_MonkBellNeutralFallStreak_Runtime",
            hideFlags = HideFlags.DontSave,
        };
        streakMaterial.SetTexture(MainTextureId, softStreakTexture);
        streakMaterial.SetColor(
            TintId,
            new Color(0.72f, 0.8f, 0.88f, 1f));
        streakMaterial.SetVector(
            UvTransformId,
            new Vector4(1f, 1f, 0f, 0f));
        streakMaterial.SetFloat(OpacityId, 0.62f);
        streakMaterial.SetFloat(BrightnessPowerId, 0.9f);
        streakMaterial.SetFloat(MonochromeTintId, 1f);
        streakMaterial.SetFloat(WhiteCoreStrengthId, 0.35f);
    }

    void CreateFallStreaks()
    {
        if (streakMaterial == null || fallStreaks != null)
            return;
        GameObject particleObject = new("BellSummonFallStreaks")
        {
            hideFlags = HideFlags.DontSave,
        };
        particleObject.transform.SetParent(transform, false);
        fallStreaks = particleObject.AddComponent<ParticleSystem>();
        fallStreaks.Stop(
            true,
            ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = fallStreaks.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 0.2f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.stopAction = ParticleSystemStopAction.None;
        main.maxParticles = 96;
        main.startSpeed = 0f;
        main.startLifetime = 0.2f;
        main.startSize = 0.05f;
        main.startColor = Color.white;

        ParticleSystem.EmissionModule emission = fallStreaks.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = fallStreaks.shape;
        shape.enabled = false;
        ParticleSystem.ColorOverLifetimeModule colorOverLifetime =
            fallStreaks.colorOverLifetime;
        colorOverLifetime.enabled = true;
        colorOverLifetime.color = new ParticleSystem.MinMaxGradient(
            new Gradient
            {
                colorKeys = new[]
                {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(
                        new Color(0.68f, 0.76f, 0.84f, 1f),
                        1f),
                },
                alphaKeys = new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(0.82f, 0.12f),
                    new GradientAlphaKey(0f, 1f),
                },
            });

        ParticleSystemRenderer particleRenderer =
            particleObject.GetComponent<ParticleSystemRenderer>();
        particleRenderer.renderMode = ParticleSystemRenderMode.Stretch;
        particleRenderer.sharedMaterial = streakMaterial;
        particleRenderer.lengthScale = 1.15f;
        particleRenderer.velocityScale = 0.3f;
        particleRenderer.shadowCastingMode = ShadowCastingMode.Off;
        particleRenderer.receiveShadows = false;
        particleRenderer.sortingOrder = 38;
        fallStreaks.Play(false);
    }

    void EmitFallStreaks(float deltaTime, float progress)
    {
        if (fallStreaks == null)
            return;

        fallStreakAccumulator += deltaTime;
        while (fallStreakAccumulator >= FallStreakInterval)
        {
            fallStreakAccumulator -= FallStreakInterval;
            int count = progress > 0.62f ? 3 : 2;
            for (int index = 0; index < count; index++)
            {
                Vector2 radial =
                    Random.insideUnitCircle * bellDiameter * 0.34f;
                Vector3 position = transform.position +
                    Vector3.up * Random.Range(
                        bellHeight * 0.12f,
                        bellHeight) +
                    new Vector3(radial.x, 0f, radial.y);
                Vector3 velocity = Vector3.up * Random.Range(3.2f, 5.4f) +
                    new Vector3(
                        Random.Range(-0.2f, 0.2f),
                        0f,
                        Random.Range(-0.2f, 0.2f));
                ParticleSystem.EmitParams emit = new()
                {
                    position = position,
                    velocity = velocity,
                    startLifetime = Random.Range(0.12f, 0.22f),
                    startSize = Random.Range(0.022f, 0.058f),
                    startColor = Color.white,
                };
                fallStreaks.Emit(emit, 1);
            }
        }
    }

    void OnDestroy()
    {
        RemoveFallingGlow();
        for (int index = 0; index < fallingGlowMaterials.Count; index++)
        {
            if (fallingGlowMaterials[index] != null)
                Destroy(fallingGlowMaterials[index]);
        }
        fallingGlowMaterials.Clear();
        if (streakMaterial != null)
            Destroy(streakMaterial);
        if (softStreakTexture != null)
            Destroy(softStreakTexture);
    }

    void OnDisable()
    {
        StopForPool();
    }

    static Texture2D CreateSoftStreakTexture()
    {
        const int TextureSize = 48;
        Texture2D texture = new(
            TextureSize,
            TextureSize,
            TextureFormat.RGBA32,
            false,
            true)
        {
            name = "T_MonkBellNeutralFallStreak_Runtime",
            hideFlags = HideFlags.DontSave,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };
        Color[] pixels = new Color[TextureSize * TextureSize];
        for (int y = 0; y < TextureSize; y++)
        {
            for (int x = 0; x < TextureSize; x++)
            {
                Vector2 point = new(
                    (x + 0.5f) / TextureSize * 2f - 1f,
                    (y + 0.5f) / TextureSize * 2f - 1f);
                float brightness = Mathf.Pow(
                    Mathf.Clamp01(1f - point.magnitude),
                    1.65f);
                pixels[y * TextureSize + x] = new Color(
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
}
