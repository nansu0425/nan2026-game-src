using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Restrained 2.5D idle motion for a layered character-selection portrait.
/// The game is paused while this UI is open, so every channel uses unscaled
/// time. Selection amplifies the motion without stopping the other portraits.
/// </summary>
[DisallowMultipleComponent]
public sealed class SelectionPortraitAnimator : MonoBehaviour,
    ISelectHandler,
    IDeselectHandler
{
    const string MotionShaderResource =
        "UI/CharacterSelection/Animated/SelectionPortraitMotion";

    static readonly int MotionId = Shader.PropertyToID("_Motion");
    static readonly int SecondaryMotionId =
        Shader.PropertyToID("_SecondaryMotion");
    static readonly int FocusId = Shader.PropertyToID("_Focus");

    readonly struct MotionProfile
    {
        public readonly float Phase;
        public readonly float BreathSpeed;
        public readonly float BreathUv;
        public readonly float Rotation;
        public readonly float ClothSway;

        public MotionProfile(
            float phase,
            float breathSpeed,
            float breathUv,
            float rotation,
            float clothSway)
        {
            Phase = phase;
            BreathSpeed = breathSpeed;
            BreathUv = breathUv;
            Rotation = rotation;
            ClothSway = clothSway;
        }
    }

    RectTransform backgroundRect;
    RectTransform glowRect;
    RectTransform characterRect;
    RawImage glowImage;
    Material motionMaterial;
    MotionProfile profile;
    Color themeColor;
    Vector2 pointer;
    Vector2 pointerVelocity;
    bool selected;
    float focusAmount;
    float enabledAt;

    public void Configure(
        PlayerCharacterId id,
        RawImage background,
        RawImage glow,
        RawImage character,
        Color theme)
    {
        backgroundRect = background != null
            ? background.rectTransform
            : null;
        glowRect = glow != null ? glow.rectTransform : null;
        characterRect = character != null
            ? character.rectTransform
            : null;
        glowImage = glow;
        themeColor = theme;
        profile = GetProfile(id);

        if (backgroundRect != null)
            backgroundRect.localScale = Vector3.one * 1.038f;

        Shader shader = Resources.Load<Shader>(MotionShaderResource);
        if (character != null && shader != null)
        {
            motionMaterial = new Material(shader)
            {
                name = $"{id} Selection Portrait Motion (Runtime)",
                hideFlags = HideFlags.DontSave,
            };
            character.material = motionMaterial;
        }

        selected = EventSystem.current != null &&
            EventSystem.current.currentSelectedGameObject == gameObject;
        focusAmount = selected ? 1f : 0f;
        ResetTransforms();
    }

    void OnEnable()
    {
        enabledAt = Time.unscaledTime;
        pointer = Vector2.zero;
        pointerVelocity = Vector2.zero;
    }

    void Update()
    {
        if (EventSystem.current != null)
        {
            selected =
                EventSystem.current.currentSelectedGameObject == gameObject;
        }

        float deltaTime = Mathf.Max(Time.unscaledDeltaTime, 0.0001f);
        float targetFocus = selected ? 1f : 0f;
        focusAmount = Mathf.MoveTowards(
            focusAmount,
            targetFocus,
            deltaTime / 0.2f);
        float focus = Mathf.SmoothStep(0f, 1f, focusAmount);
        float intensity = Mathf.Lerp(0.42f, 1f, focus);
        float time = Time.unscaledTime - enabledAt;

        Vector2 pointerTarget = ReadPointer();
        pointer = Vector2.SmoothDamp(
            pointer,
            pointerTarget,
            ref pointerVelocity,
            0.24f,
            Mathf.Infinity,
            deltaTime);

        float breathClock =
            time * profile.BreathSpeed +
            profile.Phase +
            Mathf.Sin(time * 0.16f + profile.Phase) * 0.1f;
        float breath = EvaluateBreath(breathClock);
        float delayedBreath = EvaluateBreath(breathClock - 0.17f);
        float weight = EvaluateWeight(time, profile.Phase);
        float delayedWeight = EvaluateWeight(
            time - 0.5f,
            profile.Phase);

        AnimateBackground(time, focus);
        AnimateCharacter(
            breath,
            delayedBreath,
            weight,
            delayedWeight,
            intensity,
            focus);
    }

    public void OnSelect(BaseEventData eventData)
    {
        selected = true;
    }

    public void OnDeselect(BaseEventData eventData)
    {
        selected = false;
    }

    void OnDisable()
    {
        selected = false;
        focusAmount = 0f;
        ResetTransforms();
    }

    void OnDestroy()
    {
        if (motionMaterial == null)
            return;

        if (Application.isPlaying)
            Destroy(motionMaterial);
        else
            DestroyImmediate(motionMaterial);
    }

    void AnimateBackground(float time, float focus)
    {
        if (backgroundRect == null)
            return;

        float drift = Mathf.Sin(time * 0.19f + profile.Phase);
        float zoom =
            1.038f +
            focus * 0.006f +
            Mathf.Sin(time * 0.17f + profile.Phase) * 0.0015f;
        backgroundRect.localScale = Vector3.one * zoom;
        backgroundRect.anchoredPosition = new Vector2(
            -pointer.x * Mathf.Lerp(0.6f, 2.3f, focus) + drift * 0.35f,
            -pointer.y * Mathf.Lerp(0.4f, 1.5f, focus));
    }

    void AnimateCharacter(
        float breath,
        float delayedBreath,
        float weight,
        float delayedWeight,
        float intensity,
        float focus)
    {
        if (characterRect == null)
            return;

        Vector2 characterPosition = new(
            pointer.x * Mathf.Lerp(0.35f, 3.1f, focus) +
                weight * 0.55f * intensity,
            pointer.y * Mathf.Lerp(0.2f, 1.8f, focus));
        Quaternion characterRotation = Quaternion.Euler(
            0f,
            0f,
            weight * profile.Rotation * intensity);

        characterRect.anchoredPosition = characterPosition;
        characterRect.localRotation = characterRotation;
        characterRect.localScale = Vector3.one;

        if (glowRect != null)
        {
            glowRect.anchoredPosition = characterPosition;
            glowRect.localRotation = characterRotation;
            glowRect.localScale = Vector3.one * Mathf.Lerp(
                1.002f,
                1.012f,
                focus);
        }

        if (glowImage != null)
        {
            float pulse =
                0.5f + Mathf.Sin(Time.unscaledTime * 3.4f) * 0.5f;
            float alpha = focus * Mathf.Lerp(0.045f, 0.095f, pulse);
            glowImage.color = new Color(
                themeColor.r,
                themeColor.g,
                themeColor.b,
                alpha);
        }

        if (motionMaterial == null)
            return;

        float breathUv = profile.BreathUv * breath * intensity;
        float delayedBreathUv =
            profile.BreathUv * delayedBreath * intensity;
        float upperSway = weight * 0.0034f * intensity;
        float headCorrection =
            (delayedWeight - weight) * 0.0034f * intensity;
        float shoulderRoll =
            delayedWeight * profile.BreathUv * 0.28f * intensity;
        float clothSettle =
            (delayedBreath - breath) *
            profile.BreathUv * 0.16f * intensity;

        motionMaterial.SetVector(
            MotionId,
            new Vector4(
                breathUv,
                upperSway,
                delayedWeight * profile.ClothSway * intensity,
                0f));
        motionMaterial.SetVector(
            SecondaryMotionId,
            new Vector4(
                headCorrection,
                delayedBreathUv * 0.34f,
                shoulderRoll,
                clothSettle));
        motionMaterial.SetFloat(FocusId, focus);
    }

    void ResetTransforms()
    {
        if (backgroundRect != null)
        {
            backgroundRect.anchoredPosition = Vector2.zero;
            backgroundRect.localRotation = Quaternion.identity;
            backgroundRect.localScale = Vector3.one * 1.038f;
        }

        if (characterRect != null)
        {
            characterRect.anchoredPosition = Vector2.zero;
            characterRect.localRotation = Quaternion.identity;
            characterRect.localScale = Vector3.one;
        }

        if (glowRect != null)
        {
            glowRect.anchoredPosition = Vector2.zero;
            glowRect.localRotation = Quaternion.identity;
            glowRect.localScale = Vector3.one * 1.002f;
        }

        if (glowImage != null)
        {
            glowImage.color = new Color(
                themeColor.r,
                themeColor.g,
                themeColor.b,
                0f);
        }
    }

    static MotionProfile GetProfile(PlayerCharacterId id)
    {
        return id switch
        {
            PlayerCharacterId.Sorceress =>
                new MotionProfile(2.05f, 1f, 0.011f, 0.34f, 0.006f),
            PlayerCharacterId.Monk =>
                new MotionProfile(4.2f, 0.94f, 0.01f, 0.3f, 0.0055f),
            _ =>
                new MotionProfile(0.3f, 0.88f, 0.0088f, 0.25f, 0.0042f),
        };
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

    static float EvaluateWeight(float time, float phase)
    {
        return
            Mathf.Sin(time * 0.42f + phase * 1.31f) * 0.7f +
            Mathf.Sin(time * 0.18f + phase * 0.67f) * 0.3f;
    }

    static Vector2 ReadPointer()
    {
        if (Pointer.current == null ||
            Screen.width <= 0 ||
            Screen.height <= 0)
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
