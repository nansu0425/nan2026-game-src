using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 마우스를 올려 붉은 외곽선이 표시되거나 최근 피격된 적의 렌더러 상단을
/// 따라가며 현재 체력을 표시하는 월드 스페이스 체력 바다.
/// EnemyController가 런타임에 자동으로 붙이므로 프리팹마다 별도 설정이 필요 없다.
/// </summary>
[RequireComponent(typeof(EnemyHealth))]
public sealed class EnemyHealthBar : MonoBehaviour
{
    const float Width = 109.2f;
    const float Height = 15f;
    const float WorldScale = 0.0065f;
    const float HeadOffset = 0.22f;
    const float DamagedVisibilitySeconds = 3f;

    EnemyHealth health;
    EnemyController controller;
    Renderer[] visualRenderers;
    Collider[] bodyColliders;
    Canvas canvas;
    RectTransform fillRect;
    Camera targetCamera;
    float damagedVisibleUntil;

    void Awake()
    {
        health = GetComponent<EnemyHealth>();
        controller = GetComponent<EnemyController>();
        visualRenderers = GetComponentsInChildren<Renderer>(true);
        bodyColliders = GetComponentsInChildren<Collider>(true);
        CreateBar();
    }

    void OnEnable()
    {
        health.HealthChanged += UpdateHealth;
        health.Damaged += OnDamaged;
        damagedVisibleUntil = 0f;
        UpdateHealth(health.Current, health.Max);
    }

    void OnDisable()
    {
        health.HealthChanged -= UpdateHealth;
        health.Damaged -= OnDamaged;
        damagedVisibleUntil = 0f;
        if (canvas != null)
            canvas.enabled = false;
    }

    void LateUpdate()
    {
        if (canvas == null)
            return;

        bool visible =
            controller != null &&
            health.Current > 0f &&
            (EnemyHoverTargetRuntime.Target == controller ||
             Time.time < damagedVisibleUntil);
        canvas.enabled = visible;
        if (!visible)
            return;

        targetCamera = Camera.main;
        if (targetCamera == null)
            return;

        canvas.worldCamera = targetCamera;
        canvas.transform.position = new Vector3(
            transform.position.x,
            GetHeadHeight() + HeadOffset,
            transform.position.z);
        // 모든 체력바를 카메라 화면과 평행하게 둔다. 체력바 위치에서 카메라
        // 위치를 직접 바라보게 하면 화면 가장자리에서 서로 다른 방향으로 회전해
        // 원근 투영상 바가 비스듬하게 보인다.
        canvas.transform.rotation = Quaternion.LookRotation(
            -targetCamera.transform.forward,
            targetCamera.transform.up);
    }

    void CreateBar()
    {
        GameObject canvasObject = new(
            "EnemyHealthBar",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler));
        canvasObject.transform.SetParent(transform, false);

        canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.overrideSorting = true;
        canvas.sortingOrder = 100;

        RectTransform canvasRect = canvasObject.GetComponent<RectTransform>();
        canvasRect.sizeDelta = new Vector2(Width, Height);
        canvasRect.localScale = Vector3.one * WorldScale;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.dynamicPixelsPerUnit = 10f;

        Image background = CreateImage(
            canvasObject.transform,
            "Background",
            new Color(0.06f, 0.06f, 0.06f, 0.9f));
        RectTransform backgroundRect = background.rectTransform;
        backgroundRect.anchorMin = Vector2.zero;
        backgroundRect.anchorMax = Vector2.one;
        backgroundRect.offsetMin = Vector2.zero;
        backgroundRect.offsetMax = Vector2.zero;

        Image fill = CreateImage(
            background.transform,
            "Fill",
            new Color(0.9f, 0.12f, 0.12f, 1f));
        fillRect = fill.rectTransform;
        fillRect.anchorMin = Vector2.zero;
        fillRect.anchorMax = Vector2.one;
        fillRect.offsetMin = new Vector2(2f, 2f);
        fillRect.offsetMax = new Vector2(-2f, -2f);
        canvas.enabled = false;
    }

    void UpdateHealth(float current, float maximum)
    {
        if (canvas == null)
            return;

        if (maximum <= 0f || current <= 0f)
        {
            canvas.enabled = false;
            return;
        }

        float ratio = Mathf.Clamp01(current / maximum);
        fillRect.anchorMax = new Vector2(ratio, 1f);
        fillRect.offsetMax = new Vector2(
            ratio >= 0.999f ? -2f : 0f,
            -2f);
    }

    void OnDamaged(EnemyHealth _, DamageInfo __)
    {
        damagedVisibleUntil = Time.time + DamagedVisibilitySeconds;
    }

    float GetHeadHeight()
    {
        float height = transform.position.y;
        bool foundBounds = false;

        foreach (Renderer renderer in visualRenderers)
        {
            if (renderer == null || !renderer.enabled)
                continue;

            height = Mathf.Max(height, renderer.bounds.max.y);
            foundBounds = true;
        }

        foreach (Collider bodyCollider in bodyColliders)
        {
            if (bodyCollider == null || !bodyCollider.enabled)
                continue;

            height = Mathf.Max(height, bodyCollider.bounds.max.y);
            foundBounds = true;
        }

        return foundBounds ? height : transform.position.y + 1.8f;
    }

    static Image CreateImage(Transform parent, string objectName, Color color)
    {
        GameObject imageObject = new(
            objectName,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image));
        imageObject.transform.SetParent(parent, false);

        Image image = imageObject.GetComponent<Image>();
        image.raycastTarget = false;
        image.color = color;
        return image;
    }
}
