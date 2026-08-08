using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[DisallowMultipleComponent]
[DefaultExecutionOrder(-790)]
public sealed class TitleScreen : MonoBehaviour
{
    const int ReferenceWidth = 1920;
    const int ReferenceHeight = 1080;
    const string BackgroundResource =
        "UI/TitleScreen/title-background-fallen-citadel";
    const string AnimatedBackgroundResource =
        "UI/TitleScreen/Animated/title-background-clean";
    const string SorceressLayerResource =
        "UI/TitleScreen/Animated/title-mask-sorceress";
    const string KnightLayerResource =
        "UI/TitleScreen/Animated/title-mask-knight";
    const string MonkLayerResource =
        "UI/TitleScreen/Animated/title-mask-monk";
    const string LogoFrameResource =
        "UI/TitleScreen/title-logo-citadel-frame";
    const string StartButtonFrameResource =
        "UI/TitleScreen/title-start-button-frame";
    const float TitleBgmFadeInSeconds = 2f;

    [SerializeField] AudioClip uiHoverClip;
    [SerializeField] AudioClip uiClickClip;
    [SerializeField] AudioClip titleBgmClip;

    [Tooltip("타이틀 BGM 음량. 효과음이 묻히지 않도록 낮게 둔다")]
    [Range(0f, 1f)]
    [SerializeField] float titleBgmVolume = 0.2f;

    GameFlowController flow;
    CharacterSelectionScreen characterSelection;
    GameObject root;
    Button startButton;
    Font uiFont;
    BgmPlayer bgmPlayer;

    public bool IsVisible => root != null && root.activeSelf;

    void Awake()
    {
        UiHoverSfx.Configure(uiHoverClip, uiClickClip);
        EnsureBgmPlayer();
        flow = FindFirstObjectByType<GameFlowController>();
        characterSelection = GetComponent<CharacterSelectionScreen>();
        uiFont = RuntimeUiFont.Get();
        BuildUi();
        Show();
    }

    void EnsureBgmPlayer()
    {
        if (bgmPlayer != null || titleBgmClip == null)
            return;

        bgmPlayer = GetComponent<BgmPlayer>();
        if (bgmPlayer == null)
            bgmPlayer = gameObject.AddComponent<BgmPlayer>();
    }

    void PlayBgm(AudioClip clip, float fadeInSeconds)
    {
        if (clip == null)
            return;

        EnsureBgmPlayer();
        if (bgmPlayer == null || bgmPlayer.CurrentClip == clip)
            return;

        bgmPlayer.Configure(clip, titleBgmVolume, fadeInSeconds);
    }

#if UNITY_EDITOR
    /// <summary>
    /// 인스펙터에서 음량 슬라이더를 끌면 재생 중에도 곧바로 반영한다 — 값을 바꾼 뒤
    /// 재생을 다시 시작해야 들리는 구조면 귀로 맞출 수가 없다. 곡을 다시 대입하지 않고
    /// <see cref="BgmPlayer.SetVolume"/> 만 부르는 이유는 재생 위치를 지키기 위해서다.
    /// </summary>
    void OnValidate()
    {
        titleBgmVolume = Mathf.Clamp01(titleBgmVolume);
        if (bgmPlayer != null)
            bgmPlayer.SetVolume(titleBgmVolume);
    }
#endif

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
        PlayBgm(titleBgmClip, TitleBgmFadeInSeconds);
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

    /// <summary>
    /// 타이틀 씬에는 <see cref="GameFlowController"/> 가 없다 — 판의 상태 기계는 전투
    /// 씬과 함께 올라오고, 그때 <see cref="BattleSceneBootstrap"/> 이 판을 시작시킨다.
    /// 그래서 흐름이 있으면 예전처럼 밀어 주고, 없으면 화면만 넘긴다.
    /// </summary>
    void BeginCharacterSelection()
    {
        if (flow != null)
        {
            if (flow.State != GameState.Title)
                return;

            flow.StartGame();
        }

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
            new Color(0.004f, 0.006f, 0.009f, 1f)).gameObject;
        Stretch(root.GetComponent<RectTransform>());

        if (!TryBuildAnimatedBackground(root.transform))
            BuildStaticBackground(root.transform);

        GameObject shade = CreateImage(
            "BackgroundShade", root.transform,
            new Color(0.005f, 0.007f, 0.011f, 0.2f)).gameObject;
        Stretch(shade.GetComponent<RectTransform>());

        GameObject veil = CreateImage(
            "CenterVeil", root.transform,
            Color.clear).gameObject;
        Place(veil.GetComponent<RectTransform>(),
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f), Vector2.zero,
            new Vector2(1120f, 900f));

        Image logoFrame = CreateImage(
            "LogoFrame", veil.transform, Color.white);
        logoFrame.sprite = Resources.Load<Sprite>(LogoFrameResource);
        logoFrame.preserveAspect = true;
        Place(logoFrame.rectTransform,
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f), new Vector2(0f, 350f),
            new Vector2(1040f, 347f));

        Text title = CreateText(
            "GameTitle", veil.transform, "무너진 성채",
            65, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.92f, 0.84f, 0.68f),
            new Vector2(0f, 357f), new Vector2(760f, 96f));
        title.resizeTextForBestFit = true;
        title.resizeTextMinSize = 44;
        title.resizeTextMaxSize = 65;
        Shadow titleShadow = title.gameObject.AddComponent<Shadow>();
        titleShadow.effectColor = new Color(0f, 0f, 0f, 0.9f);
        titleShadow.effectDistance = new Vector2(2f, -2f);

        CreateText(
            "EnglishTitle", veil.transform, "THE FALLEN CITADEL",
            25, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.78f, 0.67f, 0.5f),
            new Vector2(0f, 307f), new Vector2(700f, 52f));

        Text subtitle = CreateText(
            "Subtitle", veil.transform, "어둠을 가르고 함락당한 성을 되찾아라",
            22, FontStyle.Normal, TextAnchor.MiddleCenter,
            new Color(0.76f, 0.72f, 0.68f),
            new Vector2(0f, 160f), new Vector2(620f, 44f));
        Shadow subtitleShadow = subtitle.gameObject.AddComponent<Shadow>();
        subtitleShadow.effectColor = new Color(0f, 0f, 0f, 0.9f);
        subtitleShadow.effectDistance = new Vector2(1f, -1f);


        Image buttonImage = CreateImage(
            "StartButton", veil.transform, Color.white);
        buttonImage.sprite = Resources.Load<Sprite>(StartButtonFrameResource);
        buttonImage.preserveAspect = false;
        GameObject buttonObject = buttonImage.gameObject;
        Place(buttonObject.GetComponent<RectTransform>(),
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f), new Vector2(0f, -300f),
            new Vector2(620f, 190f));

        startButton = buttonObject.AddComponent<Button>();
        startButton.targetGraphic = buttonObject.GetComponent<Image>();
        startButton.targetGraphic.raycastTarget = true;
        ColorBlock colors = startButton.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = Color.white;
        colors.selectedColor = Color.white;
        colors.pressedColor = new Color(0.74f, 0.68f, 0.58f, 1f);
        colors.fadeDuration = 0.12f;
        startButton.colors = colors;
        BindStartButton();
        UiHoverSfx.Attach(startButton);

        Image hoverGlow = CreateImage(
            "HoverGlow",
            buttonObject.transform,
            new Color(1f, 0.62f, 0.18f, 0f));
        hoverGlow.sprite = buttonImage.sprite;
        hoverGlow.preserveAspect = false;
        Stretch(hoverGlow.rectTransform);

        Text label = CreateText(
            "Label", buttonObject.transform, "게임 시작",
            28, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.94f, 0.87f, 0.72f),
            Vector2.zero, Vector2.zero);
        Stretch(label.rectTransform);
        Shadow labelShadow = label.gameObject.AddComponent<Shadow>();
        labelShadow.effectColor = new Color(0f, 0f, 0f, 0.9f);
        labelShadow.effectDistance = new Vector2(1f, -1f);

        TitleStartButtonHover hover =
            buttonObject.AddComponent<TitleStartButtonHover>();
        hover.Configure(buttonImage, hoverGlow, label);

        CreateText(
            "Hint", veil.transform, "Enter 또는 클릭",
            16, FontStyle.Normal, TextAnchor.MiddleCenter,
            new Color(0.58f, 0.56f, 0.55f),
            new Vector2(0f, -370f), new Vector2(300f, 30f));

        // 브라우저는 페이지가 열리자마자 전체 화면으로 들어가는 것을 막는다
        // (Fullscreen API 는 사용자 제스처 안에서만 허용). 자동으로 넣을 수 없으니
        // 여기서 방법을 알려 준다 — 조작 안내보다 한 단계 흐리게 둔다.
        CreateText(
            "FullscreenHint", veil.transform, "전체 화면으로 즐기려면 F11",
            16, FontStyle.Normal, TextAnchor.MiddleCenter,
            new Color(0.5f, 0.48f, 0.47f),
            new Vector2(0f, -402f), new Vector2(360f, 26f));
    }

    bool TryBuildAnimatedBackground(Transform parent)
    {
        Texture2D cleanBackground =
            Resources.Load<Texture2D>(AnimatedBackgroundResource);
        Texture2D sorceress =
            Resources.Load<Texture2D>(SorceressLayerResource);
        Texture2D knight = Resources.Load<Texture2D>(KnightLayerResource);
        Texture2D monk = Resources.Load<Texture2D>(MonkLayerResource);
        if (cleanBackground == null || sorceress == null ||
            knight == null || monk == null)
        {
            return false;
        }

        GameObject backdropObject = new(
            "AnimatedBackdrop",
            typeof(RectTransform),
            typeof(AspectRatioFitter));
        backdropObject.transform.SetParent(parent, false);
        RectTransform backdropRect =
            backdropObject.GetComponent<RectTransform>();
        Place(
            backdropRect,
            new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f),
            Vector2.zero,
            new Vector2(1672f, 941f));

        AspectRatioFitter fitter =
            backdropObject.GetComponent<AspectRatioFitter>();
        fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        fitter.aspectRatio = 1672f / 941f;

        RawImage background = CreateRawImage(
            "CleanBackground", backdropObject.transform,
            cleanBackground, Color.white);
        RawImage sorceressLayer = CreateRawImage(
            "SorceressLayer", backdropObject.transform,
            sorceress, Color.white);
        RawImage monkLayer = CreateRawImage(
            "MonkLayer", backdropObject.transform,
            monk, Color.white);
        RawImage knightLayer = CreateRawImage(
            "KnightLayer", backdropObject.transform,
            knight, Color.white);
        RawImage atmosphere = CreateRawImage(
            "Atmosphere", backdropObject.transform,
            Texture2D.whiteTexture, Color.white);

        TitleBackdropAnimator animator =
            backdropObject.AddComponent<TitleBackdropAnimator>();
        animator.Configure(
            background.rectTransform,
            sorceressLayer,
            knightLayer,
            monkLayer,
            atmosphere);
        return true;
    }

    void BuildStaticBackground(Transform parent)
    {
        Image background = CreateImage(
            "Background", parent, Color.white);
        background.sprite = Resources.Load<Sprite>(BackgroundResource);
        background.preserveAspect = true;
        Stretch(background.rectTransform);
        AspectRatioFitter backgroundFitter =
            background.gameObject.AddComponent<AspectRatioFitter>();
        backgroundFitter.aspectMode =
            AspectRatioFitter.AspectMode.EnvelopeParent;
        backgroundFitter.aspectRatio = 16f / 9f;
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

    RawImage CreateRawImage(
        string name,
        Transform parent,
        Texture texture,
        Color color)
    {
        GameObject imageObject = new(
            name,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(RawImage));
        imageObject.transform.SetParent(parent, false);
        RawImage image = imageObject.GetComponent<RawImage>();
        image.texture = texture;
        image.color = color;
        image.raycastTarget = false;
        Stretch(image.rectTransform);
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
