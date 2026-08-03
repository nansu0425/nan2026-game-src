using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[DisallowMultipleComponent]
[DefaultExecutionOrder(-790)]
public sealed class TitleScreen : MonoBehaviour
{
    const int ReferenceWidth = 1920;
    const int ReferenceHeight = 1080;

    GameFlowController flow;
    CharacterSelectionScreen characterSelection;
    GameObject root;
    Button startButton;
    Font uiFont;

    public bool IsVisible => root != null && root.activeSelf;

    void Awake()
    {
        flow = FindFirstObjectByType<GameFlowController>();
        characterSelection = GetComponent<CharacterSelectionScreen>();
        uiFont = RuntimeUiFont.Get();
        BuildUi();
        Show();
    }

    void OnEnable()
    {
        if (flow == null)
            flow = FindFirstObjectByType<GameFlowController>();
        if (flow != null)
            flow.StateChanged += OnStateChanged;
    }

    void OnDisable()
    {
        if (flow != null)
            flow.StateChanged -= OnStateChanged;
    }

    void Update()
    {
        if (IsVisible && startButton != null &&
            EventSystem.current != null &&
            EventSystem.current.currentSelectedGameObject == null)
        {
            EventSystem.current.SetSelectedGameObject(startButton.gameObject);
        }
    }

    public void Show()
    {
        characterSelection?.Hide();
        BindStartButton();
        root?.SetActive(true);
        if (startButton != null && EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(startButton.gameObject);
    }

    public void Hide()
    {
        root?.SetActive(false);
    }

    void BeginCharacterSelection()
    {
        if (flow == null || flow.State != GameState.Title)
            return;

        flow.StartGame();
        Hide();
        characterSelection?.Show();
    }

    void OnStateChanged(GameState state)
    {
        if (state == GameState.Title)
            Show();
        else
            Hide();
    }

    void BuildUi()
    {
        if (root != null)
            return;

        GameObject canvasObject = new(
            "TitleCanvas",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);
        canvasObject.AddComponent<ResponsiveCanvasText>();

        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.pixelPerfect = true;
        canvas.sortingOrder = 32000;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(ReferenceWidth, ReferenceHeight);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0f;

        root = CreateImage(
            "TitleRoot", canvasObject.transform,
            new Color(0.006f, 0.009f, 0.014f, 0.93f)).gameObject;
        Stretch(root.GetComponent<RectTransform>());

        GameObject veil = CreateImage(
            "CenterVeil", root.transform,
            new Color(0.012f, 0.012f, 0.016f, 0.78f)).gameObject;
        Place(veil.GetComponent<RectTransform>(),
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f), new Vector2(0f, 20f),
            new Vector2(760f, 430f));
        Outline veilOutline = veil.AddComponent<Outline>();
        veilOutline.effectColor = new Color(0.34f, 0.27f, 0.2f, 0.8f);
        veilOutline.effectDistance = new Vector2(1f, -1f);

        Text title = CreateText(
            "GameTitle", veil.transform, "NAN 2026",
            86, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.92f, 0.84f, 0.68f),
            new Vector2(0f, 110f), new Vector2(680f, 110f));
        title.resizeTextForBestFit = true;
        title.resizeTextMinSize = 52;
        title.resizeTextMaxSize = 86;

        CreateText(
            "Subtitle", veil.transform, "어둠을 가르고 끝까지 살아남아라",
            24, FontStyle.Normal, TextAnchor.MiddleCenter,
            new Color(0.65f, 0.62f, 0.6f),
            new Vector2(0f, 40f), new Vector2(620f, 42f));

        GameObject rule = CreateImage(
            "Rule", veil.transform,
            new Color(0.58f, 0.38f, 0.17f, 0.88f)).gameObject;
        Place(rule.GetComponent<RectTransform>(),
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f), new Vector2(0f, 0f),
            new Vector2(360f, 2f));

        GameObject buttonObject = CreateImage(
            "StartButton", veil.transform,
            new Color(0.035f, 0.028f, 0.026f, 0.98f)).gameObject;
        Place(buttonObject.GetComponent<RectTransform>(),
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f), new Vector2(0f, -92f),
            new Vector2(330f, 66f));
        Outline buttonOutline = buttonObject.AddComponent<Outline>();
        buttonOutline.effectColor = new Color(0.68f, 0.46f, 0.2f, 0.95f);
        buttonOutline.effectDistance = new Vector2(2f, -2f);

        startButton = buttonObject.AddComponent<Button>();
        startButton.targetGraphic = buttonObject.GetComponent<Image>();
        startButton.targetGraphic.raycastTarget = true;
        ColorBlock colors = startButton.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(1.2f, 1.12f, 0.94f, 1f);
        colors.selectedColor = colors.highlightedColor;
        colors.pressedColor = new Color(0.78f, 0.7f, 0.58f, 1f);
        colors.fadeDuration = 0.08f;
        startButton.colors = colors;
        BindStartButton();

        Text label = CreateText(
            "Label", buttonObject.transform, "게임 시작",
            24, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.94f, 0.87f, 0.72f),
            Vector2.zero, Vector2.zero);
        Stretch(label.rectTransform);

        CreateText(
            "Hint", veil.transform, "Enter 또는 클릭",
            15, FontStyle.Normal, TextAnchor.MiddleCenter,
            new Color(0.46f, 0.45f, 0.46f),
            new Vector2(0f, -154f), new Vector2(300f, 28f));
    }

    void BindStartButton()
    {
        if (startButton == null)
            return;

        // Runtime listeners are not serialized. Rebind whenever the title is
        // shown so Enter Play Mode/domain reload settings cannot leave a
        // visible but inert button behind.
        startButton.onClick.RemoveListener(BeginCharacterSelection);
        startButton.onClick.AddListener(BeginCharacterSelection);
    }

    Image CreateImage(string name, Transform parent, Color color)
    {
        GameObject imageObject = new(
            name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        imageObject.transform.SetParent(parent, false);
        Image image = imageObject.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    Text CreateText(
        string name,
        Transform parent,
        string value,
        int fontSize,
        FontStyle style,
        TextAnchor alignment,
        Color color,
        Vector2 position,
        Vector2 size)
    {
        GameObject textObject = new(
            name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        textObject.transform.SetParent(parent, false);
        Text text = textObject.GetComponent<Text>();
        text.font = uiFont;
        text.text = value;
        text.fontSize = fontSize;
        text.fontStyle = style;
        text.alignment = alignment;
        text.color = color;
        text.raycastTarget = false;
        Place(text.rectTransform,
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f), position, size);
        return text;
    }

    static void Place(
        RectTransform rect,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 pivot,
        Vector2 position,
        Vector2 size)
    {
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = pivot;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = Vector2.zero;
    }
}
