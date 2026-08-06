using System;
using UnityEngine;

/// <summary>
/// Lost-Ark-style counter readability for Sevarog. A strong gold flash marks
/// the exact opening frame, then a restrained pulse stays on the visible body
/// and weapon materials until the gameplay counter window closes.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(SevarogBossController))]
public sealed class SevarogCounterWindowFx : MonoBehaviour
{
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int EmissionColorId =
        Shader.PropertyToID("_EmissionColor");

    [Header("Counter color")]
    [SerializeField, ColorUsage(false, false)]
    Color counterColor = new(1f, 0.66f, 0.08f, 1f);

    [Header("Opening flash")]
    [SerializeField, Min(0.01f)] float openingFlashDuration = 0.2f;
    [SerializeField, Min(0f)] float openingFlashEmission = 7.5f;
    [SerializeField, Range(0f, 1f)] float openingFlashTint = 0.82f;

    [Header("Open-window pulse")]
    [SerializeField, Min(0f)] float sustainEmission = 2.2f;
    [SerializeField, Range(0f, 1f)] float sustainTint = 0.24f;
    [SerializeField, Min(0f)] float pulseFrequency = 1.7f;
    [SerializeField, Range(0f, 1f)] float pulseDepth = 0.24f;

    [Header("Opening body burst")]
    [SerializeField] GameObject openingSmokePrefab;
    [SerializeField] Material openingSmokeMaterial;
    [SerializeField, Min(0.1f)] float burstDuration = 0.62f;
    [SerializeField, Min(0.5f)] float burstRadiusScale = 1.85f;
    [SerializeField, Range(10, 100)] int burstParticleCount = 85;

    SevarogBossController boss;
    RendererState[] rendererStates = Array.Empty<RendererState>();
    MaterialPropertyBlock propertyBlock;
    Transform bodySmokeOrigin;
    bool counterOpen;
    float openedAt;

    sealed class RendererState
    {
        public SkinnedMeshRenderer Renderer;
        public SlotState[] Slots;
    }

    struct SlotState
    {
        public bool Supported;
        public Color BaseColor;
        public Color EmissionColor;
    }

    void Awake()
    {
        boss = GetComponent<SevarogBossController>();
        propertyBlock = new MaterialPropertyBlock();
        bodySmokeOrigin = FindBodySmokeOrigin();
        CacheVisibleMaterials();
    }

    void OnEnable()
    {
        if (boss == null)
            boss = GetComponent<SevarogBossController>();
        boss.CounterWindowChanged += SetCounterWindow;
        if (boss.IsCounterWindowOpen)
            SetCounterWindow(true);
    }

    void OnDisable()
    {
        if (boss != null)
            boss.CounterWindowChanged -= SetCounterWindow;
        RestoreOriginalColors();
        counterOpen = false;
    }

    void Update()
    {
        if (!counterOpen)
            return;

        float age = Time.unscaledTime - openedAt;
        if (age < openingFlashDuration)
        {
            float t = Mathf.Clamp01(age / openingFlashDuration);
            float envelope = 1f - t * t;
            ApplyHighlight(
                Mathf.Lerp(sustainTint, openingFlashTint, envelope),
                Mathf.Lerp(sustainEmission, openingFlashEmission, envelope));
            return;
        }

        float wave = 0.5f + 0.5f * Mathf.Sin(
            (age - openingFlashDuration) * pulseFrequency * Mathf.PI * 2f);
        float pulse = Mathf.Lerp(1f - pulseDepth, 1f, wave);
        ApplyHighlight(sustainTint * pulse, sustainEmission * pulse);
    }

    void SetCounterWindow(bool open)
    {
        if (open)
        {
            if (rendererStates.Length == 0)
                CacheVisibleMaterials();
            counterOpen = true;
            openedAt = Time.unscaledTime;
            ApplyHighlight(openingFlashTint, openingFlashEmission);
            PlayOpeningBurst();
            return;
        }

        counterOpen = false;
        RestoreOriginalColors();
    }

    void PlayOpeningBurst()
    {
        Collider bodyCollider = GetComponent<Collider>();
        Bounds bounds = bodyCollider != null
            ? bodyCollider.bounds
            : default;
        bool hasBounds = bodyCollider != null;
        if (!hasBounds)
        {
            foreach (RendererState state in rendererStates)
            {
                if (state?.Renderer == null)
                    continue;
                if (!hasBounds)
                {
                    bounds = state.Renderer.bounds;
                    hasBounds = true;
                }
                else
                    bounds.Encapsulate(state.Renderer.bounds);
            }
        }
        if (!hasBounds)
            return;
        // Collider bounds stay upright while the counter animation crouches.
        // Emitting from the animated spine keeps the bloom attached to the
        // visible torso throughout the preparation pose.
        if (bodySmokeOrigin != null)
            bounds.center = bodySmokeOrigin.position;

        SevarogCounterOpeningBurst.PlaySmoke(
            openingSmokePrefab,
            openingSmokeMaterial,
            bounds,
            counterColor,
            burstDuration,
            burstRadiusScale,
            burstParticleCount);
    }

    Transform FindBodySmokeOrigin()
    {
        foreach (Transform child in GetComponentsInChildren<Transform>(true))
        {
            if (child.name.Equals(
                    "spine_02", StringComparison.OrdinalIgnoreCase))
                return child;
        }
        return transform;
    }

    void CacheVisibleMaterials()
    {
        SkinnedMeshRenderer[] renderers =
            GetComponentsInChildren<SkinnedMeshRenderer>(true);
        rendererStates = new RendererState[renderers.Length];
        for (int rendererIndex = 0;
             rendererIndex < renderers.Length;
             rendererIndex++)
        {
            SkinnedMeshRenderer renderer = renderers[rendererIndex];
            Material[] materials = renderer.sharedMaterials;
            SlotState[] slots = new SlotState[materials.Length];
            for (int slot = 0; slot < materials.Length; slot++)
            {
                Material material = materials[slot];
                // The invisible helper material deliberately has no emission;
                // tinting it would reveal hidden source geometry.
                if (material == null ||
                    !material.HasProperty(BaseColorId) ||
                    !material.HasProperty(EmissionColorId))
                {
                    continue;
                }

                slots[slot] = new SlotState
                {
                    Supported = true,
                    BaseColor = material.GetColor(BaseColorId),
                    EmissionColor = material.GetColor(EmissionColorId),
                };
            }
            rendererStates[rendererIndex] = new RendererState
            {
                Renderer = renderer,
                Slots = slots,
            };
        }
    }

    void ApplyHighlight(float tint, float emission)
    {
        propertyBlock ??= new MaterialPropertyBlock();
        Color glow = counterColor * Mathf.Max(0f, emission);
        foreach (RendererState state in rendererStates)
        {
            if (state?.Renderer == null)
                continue;
            for (int slot = 0; slot < state.Slots.Length; slot++)
            {
                SlotState source = state.Slots[slot];
                if (!source.Supported)
                    continue;
                state.Renderer.GetPropertyBlock(propertyBlock, slot);
                propertyBlock.SetColor(
                    BaseColorId,
                    Color.Lerp(source.BaseColor, counterColor,
                        Mathf.Clamp01(tint)));
                propertyBlock.SetColor(
                    EmissionColorId,
                    source.EmissionColor + glow);
                state.Renderer.SetPropertyBlock(propertyBlock, slot);
                propertyBlock.Clear();
            }
        }
    }

    void RestoreOriginalColors()
    {
        propertyBlock ??= new MaterialPropertyBlock();
        foreach (RendererState state in rendererStates)
        {
            if (state?.Renderer == null)
                continue;
            for (int slot = 0; slot < state.Slots.Length; slot++)
            {
                SlotState source = state.Slots[slot];
                if (!source.Supported)
                    continue;
                state.Renderer.GetPropertyBlock(propertyBlock, slot);
                propertyBlock.SetColor(BaseColorId, source.BaseColor);
                propertyBlock.SetColor(
                    EmissionColorId, source.EmissionColor);
                state.Renderer.SetPropertyBlock(propertyBlock, slot);
                propertyBlock.Clear();
            }
        }
    }
}
