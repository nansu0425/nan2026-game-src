using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Pointer-only feedback for the title start button. Keyboard selection is
/// intentionally separate so a selected button still reacts to mouse hover.
/// </summary>
[DisallowMultipleComponent]
public sealed class TitleStartButtonHover : MonoBehaviour,
    IPointerEnterHandler,
    IPointerExitHandler
{
    const float HoverScale = 1.04f;
    const float GlowScale = 1.055f;
    const float EnterDuration = 0.11f;
    const float ExitDuration = 0.16f;

    static readonly Color HoverLabelColor =
        new(1f, 0.96f, 0.78f, 1f);

    RectTransform root;
    Image frame;
    Image glow;
    Text label;
    Vector3 baseScale = Vector3.one;
    Color baseLabelColor = Color.white;
    bool pointerInside;
    float hoverAmount;

    public void Configure(Image targetFrame, Image hoverGlow, Text targetLabel)
    {
        root = transform as RectTransform;
        frame = targetFrame;
        glow = hoverGlow;
        label = targetLabel;

        if (root != null)
            baseScale = root.localScale;
        if (label != null)
            baseLabelColor = label.color;

        ApplyVisuals(0f);
    }

    void Update()
    {
        float target = pointerInside ? 1f : 0f;
        float duration = pointerInside ? EnterDuration : ExitDuration;
        hoverAmount = Mathf.MoveTowards(
            hoverAmount,
            target,
            Time.unscaledDeltaTime / duration);

        float eased = Mathf.SmoothStep(0f, 1f, hoverAmount);
        ApplyVisuals(eased);
    }

    void OnDisable()
    {
        pointerInside = false;
        hoverAmount = 0f;
        ApplyVisuals(0f);
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        pointerInside = true;
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        pointerInside = false;
    }

    void ApplyVisuals(float amount)
    {
        if (root != null)
        {
            root.localScale = baseScale * Mathf.Lerp(
                1f,
                HoverScale,
                amount);
        }

        if (frame != null)
        {
            frame.color = Color.Lerp(
                Color.white,
                new Color(1f, 0.96f, 0.84f, 1f),
                amount);
        }

        if (glow != null)
        {
            float pulse =
                0.5f + Mathf.Sin(Time.unscaledTime * 4.2f) * 0.5f;
            glow.color = new Color(
                1f,
                0.62f,
                0.18f,
                amount * Mathf.Lerp(0.18f, 0.3f, pulse));
            glow.rectTransform.localScale = Vector3.one * Mathf.Lerp(
                1f,
                GlowScale,
                amount);
        }

        if (label != null)
        {
            label.color = Color.Lerp(
                baseLabelColor,
                HoverLabelColor,
                amount);
        }
    }
}
