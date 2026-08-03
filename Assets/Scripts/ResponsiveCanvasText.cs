using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
[RequireComponent(typeof(Canvas))]
public sealed class ResponsiveCanvasText : MonoBehaviour
{
    const int RefreshFramesAfterResize = 4;

    int lastWidth = -1;
    int lastHeight = -1;
    float lastScaleFactor = -1f;
    int refreshFramesRemaining;
    Canvas targetCanvas;
    CanvasScaler targetScaler;
    Vector2 referenceResolution;
    CanvasScaler.ScreenMatchMode screenMatchMode;
    float matchWidthOrHeight;
    bool scalerSettingsCaptured;

    void Awake()
    {
        targetCanvas = GetComponent<Canvas>();
        if (targetCanvas != null)
            targetCanvas.pixelPerfect = true;
        ScheduleRefresh();
    }

    void OnEnable()
    {
        lastWidth = -1;
        lastHeight = -1;
        lastScaleFactor = -1f;
        ScheduleRefresh();
    }

    void LateUpdate()
    {
        if (targetCanvas == null)
            targetCanvas = GetComponent<Canvas>();
        if (targetScaler == null)
            targetScaler = GetComponent<CanvasScaler>();

        CaptureScalerSettings();

        bool sizeChanged =
            lastWidth != Screen.width || lastHeight != Screen.height;
        if (sizeChanged && scalerSettingsCaptured)
            ApplySupersampledScale();

        float scaleFactor = targetCanvas != null
            ? targetCanvas.scaleFactor
            : 1f;
        if (sizeChanged ||
            !Mathf.Approximately(lastScaleFactor, scaleFactor))
        {
            ScheduleRefresh();
        }

        if (refreshFramesRemaining > 0)
        {
            RefreshTextMeshes();
            refreshFramesRemaining--;
        }
    }

    void ScheduleRefresh()
    {
        refreshFramesRemaining = RefreshFramesAfterResize;
    }

    void CaptureScalerSettings()
    {
        if (scalerSettingsCaptured || targetScaler == null ||
            targetScaler.uiScaleMode !=
                CanvasScaler.ScaleMode.ScaleWithScreenSize)
        {
            return;
        }

        referenceResolution = targetScaler.referenceResolution;
        screenMatchMode = targetScaler.screenMatchMode;
        matchWidthOrHeight = targetScaler.matchWidthOrHeight;
        scalerSettingsCaptured = true;
        ApplySupersampledScale();
    }

    void ApplySupersampledScale()
    {
        if (!scalerSettingsCaptured || targetScaler == null ||
            referenceResolution.x <= 0f || referenceResolution.y <= 0f)
        {
            return;
        }

        float widthScale = Screen.width / referenceResolution.x;
        float heightScale = Screen.height / referenceResolution.y;
        float visualScale = screenMatchMode switch
        {
            CanvasScaler.ScreenMatchMode.Expand =>
                Mathf.Min(widthScale, heightScale),
            CanvasScaler.ScreenMatchMode.Shrink =>
                Mathf.Max(widthScale, heightScale),
            _ => Mathf.Pow(
                2f,
                Mathf.Lerp(
                    Mathf.Log(widthScale, 2f),
                    Mathf.Log(heightScale, 2f),
                    matchWidthOrHeight)),
        };
        visualScale = Mathf.Max(0.01f, visualScale);

        // CanvasScaler normally rasterizes dynamic fonts at the reduced
        // canvas scale (0.5 at 960x600), which makes small Korean strokes
        // visibly jagged. Keep the font raster scale at least 1 and apply
        // the remaining visual scale to the screen root instead.
        float rasterScale = Mathf.Max(1f, visualScale);
        float rootScale = visualScale / rasterScale;
        targetScaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        targetScaler.scaleFactor = rasterScale;

        Vector2 virtualSize = new(
            Screen.width / visualScale,
            Screen.height / visualScale);
        for (int index = 0; index < transform.childCount; index++)
        {
            if (transform.GetChild(index) is not RectTransform root)
                continue;

            root.anchorMin = new Vector2(0.5f, 0.5f);
            root.anchorMax = new Vector2(0.5f, 0.5f);
            root.pivot = new Vector2(0.5f, 0.5f);
            root.anchoredPosition = Vector2.zero;
            root.sizeDelta = virtualSize;
            root.localScale = new Vector3(rootScale, rootScale, 1f);
        }
    }

    void RefreshTextMeshes()
    {
        lastWidth = Screen.width;
        lastHeight = Screen.height;
        lastScaleFactor = targetCanvas != null
            ? targetCanvas.scaleFactor
            : 1f;

        Text[] texts = GetComponentsInChildren<Text>(true);
        foreach (Text text in texts)
        {
            text.cachedTextGenerator.Invalidate();
            text.SetAllDirty();
        }
        Canvas.ForceUpdateCanvases();
    }
}
