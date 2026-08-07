using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerHealth))]
public sealed class PlayerOverheadHealthBar : MonoBehaviour
{
    const float Width = 145.6f;
    const float Height = 15f;
    const float WorldScale = 0.0065f;
    const float HeadOffset = 0.145f;
    const float ChargePipGap = 3f;
    const float ChargeGaugeHorizontalInset = 2f;

    PlayerHealth health;
    Renderer[] renderers;
    Collider[] colliders;
    Canvas canvas;
    RectTransform fillRect;
    GameObject chargeGauge;
    RectTransform[] chargeFillRects;
    PlayerCharacterHost characterHost;
    GameObject resolvedCharacterVisual;
    MonkTargetRushSkill monkRushSkill;

    void Awake()
    {
        health = GetComponent<PlayerHealth>();
        characterHost = GetComponent<PlayerCharacterHost>();
        renderers = GetComponentsInChildren<Renderer>(true);
        colliders = GetComponentsInChildren<Collider>(true);
        BuildBar();
    }

    void OnEnable()
    {
        health.HealthChanged += Refresh;
        Refresh(health.Current, health.Max);
    }

    void OnDisable()
    {
        health.HealthChanged -= Refresh;
        if (canvas != null)
            canvas.enabled = false;
    }

    void LateUpdate()
    {
        if (canvas == null)
            return;

        Camera targetCamera = Camera.main;
        bool visible = health.Current > 0f && targetCamera != null;
        canvas.enabled = visible;
        if (!visible)
            return;

        canvas.worldCamera = targetCamera;
        canvas.transform.position = new Vector3(
            transform.position.x,
            GetHeadHeight() + HeadOffset,
            transform.position.z);
        canvas.transform.rotation = Quaternion.LookRotation(
            -targetCamera.transform.forward,
            targetCamera.transform.up);
        RefreshChargeGauge();
    }

    void BuildBar()
    {
        GameObject canvasObject = new(
            "PlayerOverheadHealthBar",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler));
        canvasObject.transform.SetParent(transform, false);

        canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.overrideSorting = true;
        canvas.sortingOrder = 110;

        RectTransform canvasRect = canvasObject.GetComponent<RectTransform>();
        canvasRect.sizeDelta = new Vector2(Width, Height);
        canvasRect.localScale = Vector3.one * WorldScale;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.dynamicPixelsPerUnit = 10f;

        Image shadow = CreateImage(
            canvasObject.transform,
            "Shadow",
            new Color(0f, 0f, 0f, 0.82f));
        Stretch(shadow.rectTransform, Vector2.zero, Vector2.zero);

        Image background = CreateImage(
            shadow.transform,
            "Background",
            new Color(0.025f, 0.025f, 0.028f, 0.96f));
        Stretch(background.rectTransform, new Vector2(1f, 1f), new Vector2(-1f, -1f));

        Image fill = CreateImage(
            background.transform,
            "Fill",
            new Color(0.18f, 0.68f, 0.28f, 1f));
        fillRect = fill.rectTransform;
        Stretch(fillRect, new Vector2(2f, 2f), new Vector2(-2f, -2f));

        BuildChargeGauge(canvasObject.transform);
    }

    void BuildChargeGauge(Transform parent)
    {
        chargeGauge = new GameObject(
            "MonkRushCharges",
            typeof(RectTransform));
        chargeGauge.transform.SetParent(parent, false);

        RectTransform gaugeRect =
            chargeGauge.GetComponent<RectTransform>();
        gaugeRect.anchorMin = new Vector2(0.5f, 0f);
        gaugeRect.anchorMax = new Vector2(0.5f, 0f);
        gaugeRect.pivot = new Vector2(0.5f, 1f);
        gaugeRect.anchoredPosition = new Vector2(0f, -ChargePipGap);
        float chargeGaugeWidth =
            Width - ChargeGaugeHorizontalInset * 2f;
        gaugeRect.sizeDelta = new Vector2(chargeGaugeWidth, Height);

        float chargePipWidth =
            (chargeGaugeWidth -
             (MonkTargetRushSkill.MaximumCharges - 1) * ChargePipGap) /
            MonkTargetRushSkill.MaximumCharges;

        chargeFillRects = new RectTransform[
            MonkTargetRushSkill.MaximumCharges];
        for (int index = 0; index < chargeFillRects.Length; index++)
        {
            Image shadow = CreateImage(
                chargeGauge.transform,
                $"Charge{index + 1}Shadow",
                new Color(0f, 0f, 0f, 0.82f));
            RectTransform shadowRect = shadow.rectTransform;
            shadowRect.anchorMin = new Vector2(0f, 0f);
            shadowRect.anchorMax = new Vector2(0f, 1f);
            shadowRect.pivot = new Vector2(0f, 0.5f);
            shadowRect.anchoredPosition = new Vector2(
                index * (chargePipWidth + ChargePipGap),
                0f);
            shadowRect.sizeDelta = new Vector2(chargePipWidth, 0f);

            Image background = CreateImage(
                shadow.transform,
                "Background",
                new Color(0.025f, 0.025f, 0.028f, 0.96f));
            Stretch(
                background.rectTransform,
                new Vector2(1f, 1f),
                new Vector2(-1f, -1f));

            Image fill = CreateImage(
                background.transform,
                "Fill",
                new Color(0.07f, 0.28f, 0.72f, 1f));
            chargeFillRects[index] = fill.rectTransform;
            SetHorizontalFill(chargeFillRects[index], 1f);
        }

        chargeGauge.SetActive(false);
    }

    void RefreshChargeGauge()
    {
        ResolveMonkRushSkill();
        bool show = monkRushSkill != null &&
            monkRushSkill.isActiveAndEnabled;
        if (chargeGauge == null)
            return;

        chargeGauge.SetActive(show);
        if (!show)
            return;

        int charges = monkRushSkill.CurrentCharges;
        for (int index = 0; index < chargeFillRects.Length; index++)
        {
            float fill = index < charges
                ? 1f
                : index == charges
                    ? monkRushSkill.RechargeNormalized
                    : 0f;
            SetHorizontalFill(chargeFillRects[index], fill);
        }
    }

    void ResolveMonkRushSkill()
    {
        GameObject activeVisual = characterHost != null
            ? characterHost.ActiveVisual
            : null;
        if (activeVisual == resolvedCharacterVisual)
            return;

        resolvedCharacterVisual = activeVisual;
        monkRushSkill = activeVisual != null
            ? activeVisual.GetComponent<MonkTargetRushSkill>()
            : null;
    }

    static void SetHorizontalFill(RectTransform rect, float amount)
    {
        if (rect == null)
            return;

        float ratio = Mathf.Clamp01(amount);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = new Vector2(ratio, 1f);
        rect.pivot = new Vector2(0f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    void Refresh(float current, float maximum)
    {
        if (fillRect == null)
            return;

        float ratio = maximum > 0f ? Mathf.Clamp01(current / maximum) : 0f;
        fillRect.anchorMin = new Vector2(1f - ratio, 0f);
        fillRect.anchorMax = Vector2.one;
        fillRect.offsetMin = new Vector2(ratio >= 0.999f ? 2f : 0f, 2f);
        fillRect.offsetMax = new Vector2(-2f, -2f);
    }

    float GetHeadHeight()
    {
        CharacterController characterController = GetComponent<CharacterController>();
        if (characterController != null && characterController.enabled)
            return characterController.bounds.max.y - 0.12f;

        float height = transform.position.y + 1.8f;
        foreach (Renderer visual in renderers)
        {
            if (visual != null && visual.enabled)
                height = Mathf.Max(height, visual.bounds.max.y);
        }
        foreach (Collider body in colliders)
        {
            if (body != null && body.enabled)
                height = Mathf.Max(height, body.bounds.max.y);
        }
        return height;
    }

    static Image CreateImage(Transform parent, string name, Color color)
    {
        GameObject imageObject = new(
            name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        imageObject.transform.SetParent(parent, false);
        Image image = imageObject.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    static void Stretch(RectTransform rect, Vector2 min, Vector2 max)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.offsetMin = min;
        rect.offsetMax = max;
    }
}
