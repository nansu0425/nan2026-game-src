using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Gives the title illustration a restrained animated-splash treatment.
/// Character textures are tightly cropped, then placed in illustration-space
/// coordinates while the common parent handles 16:9 cropping.
/// </summary>
[DisallowMultipleComponent]
public sealed class TitleBackdropAnimator : MonoBehaviour
{
    const string CharacterShaderResource =
        "UI/TitleScreen/Animated/TitleCharacterMotion";
    const string AtmosphereShaderResource =
        "UI/TitleScreen/Animated/TitleBackdropAtmosphere";
    const string LightningShaderResource =
        "UI/TitleScreen/Animated/TitleSorceressLightning";
    const string LightningTextureResource =
        "VFX/LightningCharge/Textures/SorceressThinLightningAtlas";

    static readonly int BoundsId = Shader.PropertyToID("_Bounds");
    static readonly int MotionId = Shader.PropertyToID("_Motion");
    static readonly int SecondaryMotionId =
        Shader.PropertyToID("_SecondaryMotion");
    static readonly int UnscaledTimeId =
        Shader.PropertyToID("_UnscaledTime");
    static readonly int PointerId = Shader.PropertyToID("_Pointer");
    static readonly int FrameId = Shader.PropertyToID("_Frame");
    static readonly int PulseId = Shader.PropertyToID("_Pulse");
    static readonly int IntensityId = Shader.PropertyToID("_Intensity");
    static readonly int TintColorId = Shader.PropertyToID("_TintColor");

    sealed class CharacterLayer
    {
        public RectTransform Rect;
        public Material Material;
        public Vector2 SizeNormalized;
        public Vector2 BaseScale;
        public Vector2 BasePositionNormalized;
        public float Phase;
        public float BreathSpeed;
        public float Parallax;
        public float Rotation;
        public float FloatPixels;
        public float ClothSway;
    }

    sealed class LightningArc
    {
        public RectTransform Rect;
        public Material Material;
        public float BaseRotation;
        public float Phase;
        public float FrameSpeed;
        public float RotationAmount;
        public float PulseAmount;
    }

    readonly List<CharacterLayer> characters = new();
    readonly List<LightningArc> lightningArcs = new();
    readonly List<Material> runtimeMaterials = new();

    RectTransform background;
    Material atmosphereMaterial;
    Vector2 pointer;
    Vector2 pointerVelocity;
    float enabledAt;

    public void Configure(
        RectTransform backgroundRect,
        RawImage sorceress,
        RawImage knight,
        RawImage monk,
        RawImage atmosphere)
    {
        background = backgroundRect;
        characters.Clear();
        lightningArcs.Clear();

        Shader characterShader =
            Resources.Load<Shader>(CharacterShaderResource);

        // Pivots sit at the characters' feet. Scaling from there reads as
        // breathing and weight transfer instead of a floating card zoom.
        AddCharacter(
            sorceress,
            characterShader,
            new Vector2(173f / 308f, 0f),
            new Vector2(308f / 1672f, 539f / 941f),
            new Vector2(0.86f, 0.86f),
            new Vector2(477f / 1672f, -37f / 941f),
            0.35f,
            1.05f,
            8f,
            0.38f,
            7.6f,
            0.014f);

        AddCharacter(
            knight,
            characterShader,
            new Vector2((0.46f * 1672f - 444f) / 623f, 0f),
            new Vector2(623f / 1672f, 580f / 941f),
            new Vector2(0.95f, 0.95f),
            new Vector2(0.46f, 1f / 941f),
            2.15f,
            0.92f,
            11f,
            0.26f,
            5.9f,
            0.009f);

        AddCharacter(
            monk,
            characterShader,
            new Vector2(290f / 541f, 0f),
            new Vector2(541f / 1671f, 578f / 941f),
            new Vector2(0.86f, 0.86f),
            new Vector2(1085f / 1671f, -50f / 941f),
            4.4f,
            1.0f,
            8.5f,
            0.33f,
            6.8f,
            0.012f);

        ConfigureSorceressLightning(sorceress);

        Shader atmosphereShader =
            Resources.Load<Shader>(AtmosphereShaderResource);
        if (atmosphere != null && atmosphereShader != null)
        {
            atmosphereMaterial = new Material(atmosphereShader)
            {
                name = "Title Backdrop Atmosphere (Runtime)",
                hideFlags = HideFlags.DontSave,
            };
            atmosphere.material = atmosphereMaterial;
            runtimeMaterials.Add(atmosphereMaterial);
        }
        else if (atmosphere != null)
        {
            atmosphere.gameObject.SetActive(false);
        }
    }

    void OnEnable()
    {
        enabledAt = Time.unscaledTime;
        pointer = Vector2.zero;
        pointerVelocity = Vector2.zero;
    }

    void Update()
    {
        float deltaTime = Mathf.Max(Time.unscaledDeltaTime, 0.0001f);
        float time = Time.unscaledTime - enabledAt;

        Vector2 pointerTarget = ReadPointer();
        pointer = Vector2.SmoothDamp(
            pointer,
            pointerTarget,
            ref pointerVelocity,
            0.28f,
            Mathf.Infinity,
            deltaTime);

        if (background != null)
        {
            float zoom = 1.032f + Mathf.Sin(time * 0.21f) * 0.002f;
            background.localScale = new Vector3(zoom, zoom, 1f);
            background.anchoredPosition =
                new Vector2(-pointer.x * 5.5f, -pointer.y * 3.2f);
        }

        for (int index = 0; index < characters.Count; index++)
            Animate(characters[index], time);

        for (int index = 0; index < lightningArcs.Count; index++)
            AnimateLightning(lightningArcs[index], time);

        if (atmosphereMaterial != null)
        {
            atmosphereMaterial.SetFloat(UnscaledTimeId, time);
            atmosphereMaterial.SetVector(PointerId, pointer);
        }
    }

    void OnDestroy()
    {
        for (int index = 0; index < runtimeMaterials.Count; index++)
        {
            Material material = runtimeMaterials[index];
            if (material == null)
                continue;

            if (Application.isPlaying)
                Destroy(material);
            else
                DestroyImmediate(material);
        }

        runtimeMaterials.Clear();
    }

    void ConfigureSorceressLightning(RawImage sorceress)
    {
        if (sorceress == null)
            return;

        Texture2D atlas = Resources.Load<Texture2D>(
            LightningTextureResource);
        Shader shader = Resources.Load<Shader>(LightningShaderResource);
        if (atlas == null || shader == null)
            return;

        // The cluster stays compact around the original outstretched hand.
        // Three independently cycling thin arcs recreate the source image's
        // branching silhouette without bringing back the chunky cyan blob.
        Vector2 handCenter = new(74f / 308f, 340f / 539f);
        AddLightningArc(
            sorceress.rectTransform,
            atlas,
            shader,
            "LightningArcPrimary",
            handCenter,
            new Vector2(142f / 308f, 142f / 539f),
            14f,
            0.1f,
            5.7f,
            2.2f,
            0.14f,
            1.45f,
            0.92f);
        AddLightningArc(
            sorceress.rectTransform,
            atlas,
            shader,
            "LightningArcSecondary",
            handCenter + new Vector2(-7f / 308f, 5f / 539f),
            new Vector2(118f / 308f, 118f / 539f),
            128f,
            1.35f,
            6.4f,
            2.8f,
            0.18f,
            1.25f,
            0.72f);
        AddLightningArc(
            sorceress.rectTransform,
            atlas,
            shader,
            "LightningArcTertiary",
            handCenter + new Vector2(3f / 308f, -4f / 539f),
            new Vector2(102f / 308f, 102f / 539f),
            238f,
            2.7f,
            7.1f,
            3.4f,
            0.22f,
            1.1f,
            0.58f);
    }

    void AddLightningArc(
        RectTransform parent,
        Texture texture,
        Shader shader,
        string objectName,
        Vector2 center,
        Vector2 normalizedSize,
        float rotation,
        float phase,
        float frameSpeed,
        float rotationAmount,
        float pulseAmount,
        float intensity,
        float opacity)
    {
        GameObject arcObject = new(
            objectName,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(RawImage));
        arcObject.transform.SetParent(parent, false);

        RectTransform rect = arcObject.GetComponent<RectTransform>();
        Vector2 halfSize = normalizedSize * 0.5f;
        rect.anchorMin = center - halfSize;
        rect.anchorMax = center + halfSize;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.localRotation = Quaternion.Euler(0f, 0f, rotation);

        RawImage image = arcObject.GetComponent<RawImage>();
        image.texture = texture;
        image.color = new Color(1f, 1f, 1f, opacity);
        image.raycastTarget = false;

        Material material = new(shader)
        {
            name = $"{objectName} (Runtime)",
            hideFlags = HideFlags.DontSave,
        };
        material.SetColor(
            TintColorId,
            new Color(0.07f, 0.58f, 1f, 1f));
        material.SetFloat(IntensityId, intensity);
        image.material = material;
        runtimeMaterials.Add(material);

        lightningArcs.Add(new LightningArc
        {
            Rect = rect,
            Material = material,
            BaseRotation = rotation,
            Phase = phase,
            FrameSpeed = frameSpeed,
            RotationAmount = rotationAmount,
            PulseAmount = pulseAmount,
        });
    }

    void AddCharacter(
        RawImage image,
        Shader shader,
        Vector2 pivot,
        Vector2 sizeNormalized,
        Vector2 baseScale,
        Vector2 basePositionNormalized,
        float phase,
        float breathSpeed,
        float parallax,
        float rotation,
        float floatPixels,
        float clothSway)
    {
        if (image == null)
            return;

        RectTransform rect = image.rectTransform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.zero;
        rect.pivot = pivot;

        Material material = null;
        if (shader != null)
        {
            material = new Material(shader)
            {
                name = $"{image.name} Motion (Runtime)",
                hideFlags = HideFlags.DontSave,
            };
            material.SetVector(BoundsId, new Vector4(0f, 0f, 1f, 1f));
            image.material = material;
            runtimeMaterials.Add(material);
        }

        characters.Add(new CharacterLayer
        {
            Rect = rect,
            Material = material,
            SizeNormalized = sizeNormalized,
            BaseScale = baseScale,
            BasePositionNormalized = basePositionNormalized,
            Phase = phase,
            BreathSpeed = breathSpeed,
            Parallax = parallax,
            Rotation = rotation,
            FloatPixels = floatPixels,
            ClothSway = clothSway,
        });
    }

    void Animate(CharacterLayer layer, float time)
    {
        if (layer.Rect == null)
            return;

        // A held inhale and a short rest keep the idle from reading as a
        // mechanical sine wave. The tiny phase drift prevents exact loops.
        float breathClock =
            time * layer.BreathSpeed +
            layer.Phase +
            Mathf.Sin(time * 0.17f + layer.Phase * 1.7f) * 0.1f;
        float breath = EvaluateBreath(breathClock);
        float delayedBreath = EvaluateBreath(breathClock - 0.16f);

        // Weight transfer is deliberately slower than breathing. A delayed
        // copy drives the head and cloth so they settle after the torso.
        float weightShift = EvaluateWeightShift(time, layer.Phase);
        float delayedWeight = EvaluateWeightShift(
            time - 0.55f,
            layer.Phase);

        // Keep the character's feet and overall size fixed. All breathing is
        // applied to localized regions by the material below.
        layer.Rect.localScale = new Vector3(
            layer.BaseScale.x,
            layer.BaseScale.y,
            1f);
        layer.Rect.localRotation =
            Quaternion.Euler(0f, 0f, weightShift * layer.Rotation);

        RectTransform parent = layer.Rect.parent as RectTransform;
        Vector2 parentSize = parent != null
            ? parent.rect.size
            : new Vector2(1672f, 941f);
        layer.Rect.sizeDelta = Vector2.Scale(
            layer.SizeNormalized,
            parentSize);
        Vector2 basePosition = Vector2.Scale(
            layer.BasePositionNormalized,
            parentSize);
        layer.Rect.anchoredPosition =
            basePosition +
            new Vector2(
                pointer.x * layer.Parallax + weightShift * 0.85f,
                pointer.y * layer.Parallax * 0.55f);

        if (layer.Material != null)
        {
            float layerHeight = Mathf.Max(layer.Rect.rect.height, 1f);
            float breathUv = breath * layer.FloatPixels / layerHeight;
            float delayedBreathUv =
                delayedBreath * layer.FloatPixels / layerHeight;
            float upperSway = weightShift * 0.0042f;
            float headCorrection =
                (delayedWeight - weightShift) * 0.0042f;
            float shoulderRollUv =
                delayedWeight * layer.FloatPixels * 0.32f /
                layerHeight;
            float clothSettleUv =
                (delayedBreath - breath) *
                layer.FloatPixels * 0.18f /
                layerHeight;

            layer.Material.SetVector(
                MotionId,
                new Vector4(
                    breathUv,
                    upperSway,
                    delayedWeight * layer.ClothSway,
                    0f));
            layer.Material.SetVector(
                SecondaryMotionId,
                new Vector4(
                    headCorrection,
                    delayedBreathUv * 0.32f,
                    shoulderRollUv,
                    clothSettleUv));
        }
    }

    static float EvaluateBreath(float clock)
    {
        float cycle = Mathf.Repeat(clock / (Mathf.PI * 2f), 1f);
        if (cycle < 0.32f)
            return Mathf.SmoothStep(0f, 1f, cycle / 0.32f);
        if (cycle < 0.42f)
            return 1f;
        if (cycle < 0.82f)
        {
            return 1f - Mathf.SmoothStep(
                0f,
                1f,
                (cycle - 0.42f) / 0.4f);
        }

        return 0f;
    }

    static float EvaluateWeightShift(float time, float phase)
    {
        return
            Mathf.Sin(time * 0.44f + phase * 1.37f) * 0.68f +
            Mathf.Sin(time * 0.19f + phase * 0.73f) * 0.32f;
    }

    void AnimateLightning(LightningArc arc, float time)
    {
        if (arc.Rect == null || arc.Material == null)
            return;

        float cycle = time * arc.FrameSpeed + arc.Phase;
        float pulse = 1f + Mathf.Sin(cycle * 1.17f) * arc.PulseAmount;
        arc.Material.SetFloat(FrameId, Mathf.Floor(cycle) % 4f);
        arc.Material.SetFloat(PulseId, pulse);

        float scale = 1f + Mathf.Sin(cycle * 0.73f) * 0.035f;
        arc.Rect.localScale = new Vector3(scale, scale, 1f);
        arc.Rect.localRotation = Quaternion.Euler(
            0f,
            0f,
            arc.BaseRotation +
            Mathf.Sin(cycle * 0.41f) * arc.RotationAmount);
    }

    static Vector2 ReadPointer()
    {
        if (Pointer.current == null ||
            Screen.width <= 0 || Screen.height <= 0)
        {
            return Vector2.zero;
        }

        Vector2 position = Pointer.current.position.ReadValue();
        Vector2 normalized = new(
            position.x / Screen.width * 2f - 1f,
            position.y / Screen.height * 2f - 1f);
        return Vector2.ClampMagnitude(normalized, 1f);
    }
}
