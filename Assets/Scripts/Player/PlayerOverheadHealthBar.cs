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

    PlayerHealth health;
    Renderer[] renderers;
    Collider[] colliders;
    Canvas canvas;
    RectTransform fillRect;

    void Awake()
    {
        health = GetComponent<PlayerHealth>();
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
