using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

[DisallowMultipleComponent]
[DefaultExecutionOrder(-700)]
public sealed class AugmentSelectionScreen : MonoBehaviour
{
    const int ReferenceWidth = 1920;
    const int ReferenceHeight = 1080;
    const int CardCount = 3;

    [SerializeField] AugmentRunState runState;
    [SerializeField] GameFlowController flow;
    [Header("Artwork")]
    [SerializeField] Sprite panelFrame;
    [SerializeField] Sprite selectionFrame;

    readonly List<AugmentCardView> cards = new(CardCount);

    Canvas selectionCanvas;
    GameObject selectionRoot;
    Text emptyMessage;
    Font uiFont;
    FlowPlaceholderUI placeholderUi;
    WebGLTestPlayerController playerController;
    PlayerAugmentStats augmentStats;
    PlayerHealth playerHealth;
    DarkKnightRoarCombat roarCombat;
    SorceressIceNovaSkill iceNova;
    SorceressMeteorSkill meteor;
    bool restorePlaceholder;
    bool restorePlayerInput;
    int selectedIndex;

    public bool IsVisible =>
        selectionRoot != null && selectionRoot.activeSelf;
    public int VisibleCardCount
    {
        get
        {
            int count = 0;
            foreach (AugmentCardView card in cards)
            {
                if (card != null && card.gameObject.activeSelf)
                    count++;
            }
            return count;
        }
    }
    public int SelectedIndex => selectedIndex;

    void Awake()
    {
        ResolveDependencies();
        EnsureEventSystem();
        BuildUi();
        selectionRoot.SetActive(false);
    }

    void OnEnable()
    {
        ResolveDependencies();
        if (flow != null)
            flow.StateChanged += OnStateChanged;
        if (runState != null)
            runState.OffersChanged += Refresh;

        OnStateChanged(flow != null ? flow.State : GameState.Title);
    }

    void OnDisable()
    {
        if (flow != null)
            flow.StateChanged -= OnStateChanged;
        if (runState != null)
            runState.OffersChanged -= Refresh;

        RestorePlaceholder();
        RestorePlayerInput();
    }

    public void Show()
    {
        if (selectionRoot == null)
            BuildUi();

        selectionRoot.SetActive(true);
        SuppressPlaceholder();
        SuppressPlayerInput();
        Refresh();
    }

    public void Hide()
    {
        selectionRoot?.SetActive(false);
        RestorePlaceholder();
        RestorePlayerInput();
    }

    public bool ChooseSelected()
    {
        if (runState == null ||
            selectedIndex < 0 ||
            selectedIndex >= cards.Count ||
            !cards[selectedIndex].HasDefinition)
        {
            return false;
        }

        return runState.TrySelect(cards[selectedIndex].Definition);
    }

    public void MoveSelection(int direction)
    {
        int visibleCount = VisibleCardCount;
        if (visibleCount <= 0)
            return;

        int next = (selectedIndex + direction) % visibleCount;
        if (next < 0)
            next += visibleCount;
        SelectCard(next);
    }

    void ResolveDependencies()
    {
        if (runState == null)
            runState = GetComponent<AugmentRunState>() ??
                FindFirstObjectByType<AugmentRunState>();
        if (flow == null)
            flow = FindFirstObjectByType<GameFlowController>();
        if (placeholderUi == null)
            placeholderUi = FindFirstObjectByType<FlowPlaceholderUI>();
        if (playerController == null)
            playerController = FindFirstObjectByType<WebGLTestPlayerController>();
        if (augmentStats == null)
            augmentStats = FindFirstObjectByType<PlayerAugmentStats>();
        if (playerHealth == null)
            playerHealth = FindFirstObjectByType<PlayerHealth>();
        if (roarCombat == null)
            roarCombat = FindFirstObjectByType<DarkKnightRoarCombat>();
        if (iceNova == null)
            iceNova = FindFirstObjectByType<SorceressIceNovaSkill>();
        if (meteor == null)
            meteor = FindFirstObjectByType<SorceressMeteorSkill>();
    }

    void OnStateChanged(GameState state)
    {
        if (state == GameState.AugmentPick)
            Show();
        else
            Hide();
    }

    void Refresh()
    {
        ResolveDependencies();
        if (selectionRoot == null || runState == null)
            return;

        IReadOnlyList<AugmentDefinition> offers = runState.CurrentOffers;
        for (int index = 0; index < cards.Count; index++)
        {
            AugmentDefinition definition =
                index < offers.Count ? offers[index] : null;
            cards[index].Bind(
                definition,
                runState.GetStack(definition),
                AugmentValuePreview.Build(
                    definition,
                    augmentStats,
                    playerHealth,
                    playerController,
                    roarCombat,
                    runState.ActiveCharacter,
                    iceNova,
                    meteor),
                OnCardChosen);
        }

        ConfigureNavigation(offers.Count);

        emptyMessage.gameObject.SetActive(offers.Count == 0);
        if (offers.Count > 0)
            SelectCard(Mathf.Clamp(selectedIndex, 0, offers.Count - 1));
    }

    void ConfigureNavigation(int activeCardCount)
    {
        activeCardCount = Mathf.Clamp(activeCardCount, 0, cards.Count);
        for (int index = 0; index < cards.Count; index++)
        {
            Button button = cards[index].Button;
            Navigation navigation = button.navigation;
            if (index >= activeCardCount || activeCardCount <= 0)
            {
                navigation.mode = Navigation.Mode.None;
            }
            else
            {
                navigation.mode = Navigation.Mode.Explicit;
                navigation.selectOnLeft =
                    cards[(index - 1 + activeCardCount) % activeCardCount]
                        .Button;
                navigation.selectOnRight =
                    cards[(index + 1) % activeCardCount].Button;
                navigation.selectOnUp = null;
                navigation.selectOnDown = null;
            }
            button.navigation = navigation;
        }
    }

    void OnCardChosen(AugmentDefinition definition)
    {
        runState?.TrySelect(definition);
    }

    void OnCardFocused(AugmentCardView card)
    {
        int index = cards.IndexOf(card);
        if (index >= 0)
            SelectCard(index, updateEventSystem: false);
    }

    void SelectCard(int index, bool updateEventSystem = true)
    {
        if (index < 0 || index >= cards.Count || !cards[index].HasDefinition)
            return;

        selectedIndex = index;
        for (int cardIndex = 0; cardIndex < cards.Count; cardIndex++)
            cards[cardIndex].SetSelected(cardIndex == selectedIndex);

        if (updateEventSystem && EventSystem.current != null)
        {
            EventSystem.current.SetSelectedGameObject(
                cards[selectedIndex].Button.gameObject);
        }
    }

    void BuildUi()
    {
        if (selectionRoot != null)
            return;

        uiFont = RuntimeUiFont.Get();

        GameObject canvasObject = new(
            "AugmentSelectionCanvas",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);
        canvasObject.AddComponent<ResponsiveCanvasText>();
        selectionCanvas = canvasObject.GetComponent<Canvas>();
        selectionCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        selectionCanvas.pixelPerfect = true;
        selectionCanvas.sortingOrder = 31000;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution =
            new Vector2(ReferenceWidth, ReferenceHeight);
        scaler.screenMatchMode =
            CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0f;

        selectionRoot = CreatePanel(
            "AugmentSelectionRoot",
            canvasObject.transform,
            new Color(0.008f, 0.006f, 0.008f, 0.94f));
        Stretch(selectionRoot.GetComponent<RectTransform>());

        GameObject content = CreatePanel(
            "Content",
            selectionRoot.transform,
            new Color(0.035f, 0.024f, 0.023f, 0.98f));
        ApplyFrame(content, selectionFrame != null ? selectionFrame : panelFrame);
        RectTransform contentRect = content.GetComponent<RectTransform>();
        contentRect.anchorMin = new Vector2(0.5f, 0.5f);
        contentRect.anchorMax = new Vector2(0.5f, 0.5f);
        contentRect.pivot = new Vector2(0.5f, 0.5f);
        contentRect.sizeDelta = new Vector2(1680f, 820f);

        Outline contentOutline = content.AddComponent<Outline>();
        contentOutline.effectColor = new Color(0.48f, 0.18f, 0.12f, 0.85f);
        contentOutline.effectDistance = new Vector2(3f, -3f);

        CreateText(
            "Title",
            content.transform,
            "증강 선택",
            44,
            FontStyle.Bold,
            TextAnchor.MiddleCenter,
            new Color(0.96f, 0.88f, 0.76f, 1f),
            new Vector2(40f, -110f),
            new Vector2(-40f, -24f));
        CreateText(
            "Subtitle",
            content.transform,
            "전투를 이어갈 힘을 하나 선택하세요.",
            22,
            FontStyle.Normal,
            TextAnchor.MiddleCenter,
            new Color(0.64f, 0.56f, 0.52f, 1f),
            new Vector2(40f, -136f),
            new Vector2(-40f, -94f));

        GameObject cardRow = new("AugmentCards", typeof(RectTransform));
        cardRow.transform.SetParent(content.transform, false);
        RectTransform rowRect = cardRow.GetComponent<RectTransform>();
        rowRect.anchorMin = Vector2.zero;
        rowRect.anchorMax = Vector2.one;
        rowRect.offsetMin = new Vector2(62f, 82f);
        rowRect.offsetMax = new Vector2(-62f, -148f);

        HorizontalLayoutGroup layout =
            cardRow.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 34f;
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = true;

        for (int index = 0; index < CardCount; index++)
            cards.Add(BuildCard(cardRow.transform, index));

        emptyMessage = CreateText(
            "NoOffers",
            content.transform,
            "선택 가능한 증강이 없습니다",
            34,
            FontStyle.Bold,
            TextAnchor.MiddleCenter,
            new Color(0.9f, 0.2f, 0.16f, 1f),
            new Vector2(120f, -460f),
            new Vector2(-120f, -300f));
        emptyMessage.gameObject.SetActive(false);

        CreateText(
            "InputHint",
            content.transform,
            "클릭 또는 방향키로 선택   |   Enter로 확정",
            19,
            FontStyle.Normal,
            TextAnchor.MiddleCenter,
            new Color(0.68f, 0.62f, 0.58f, 1f),
            new Vector2(40f, 49f),
            new Vector2(-40f, 85f),
            anchorFromBottom: true);
    }

    AugmentCardView BuildCard(Transform parent, int index)
    {
        GameObject card = CreatePanel(
            $"AugmentCard_{index + 1}",
            parent,
            new Color(0.05f, 0.035f, 0.032f, 1f));
        LayoutElement layout = card.AddComponent<LayoutElement>();
        layout.minWidth = 420f;
        layout.preferredWidth = 480f;
        layout.flexibleWidth = 1f;

        Image background = card.GetComponent<Image>();
        ApplyFrame(card);
        Button button = card.AddComponent<Button>();
        button.targetGraphic = background;
        ColorBlock colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(1.08f, 1.08f, 1.08f, 1f);
        colors.pressedColor = new Color(0.82f, 0.78f, 0.74f, 1f);
        colors.selectedColor = Color.white;
        colors.fadeDuration = 0.06f;
        button.colors = colors;
        UiHoverSfx.Attach(button);

        Outline outline = card.AddComponent<Outline>();
        outline.effectDistance = new Vector2(2f, -2f);

        Image accent = CreateAccentBar(card.transform);

        Text category = CreateText(
            "Category",
            card.transform,
            "분류",
            19,
            FontStyle.Bold,
            TextAnchor.UpperLeft,
            Color.white,
            new Vector2(28f, -44f),
            new Vector2(-92f, -18f));
        Text badge = CreateText(
            "SkillBadge",
            card.transform,
            string.Empty,
            27,
            FontStyle.Bold,
            TextAnchor.UpperRight,
            Color.white,
            new Vector2(340f, -52f),
            new Vector2(-28f, -14f));
        Image icon = CreateCardIcon(card.transform);
        Text emblem = CreateText(
            "Emblem",
            card.transform,
            "+",
            68,
            FontStyle.Bold,
            TextAnchor.MiddleCenter,
            Color.white,
            new Vector2(32f, -190f),
            new Vector2(-32f, -72f));
        Text title = CreateText(
            "Name",
            card.transform,
            "증강",
            32,
            FontStyle.Bold,
            TextAnchor.MiddleCenter,
            new Color(0.98f, 0.92f, 0.84f, 1f),
            new Vector2(26f, -354f),
            new Vector2(-26f, -292f));
        Text description = CreateText(
            "Description",
            card.transform,
            "효과 설명",
            22,
            FontStyle.Normal,
            TextAnchor.UpperCenter,
            new Color(0.78f, 0.72f, 0.68f, 1f),
            new Vector2(34f, -426f),
            new Vector2(-34f, -348f));
        description.resizeTextForBestFit = true;
        description.resizeTextMinSize = 16;
        description.resizeTextMaxSize = 22;
        Text stack = CreateText(
            "ValuePreview",
            card.transform,
            "효과  100 > 112",
            18,
            FontStyle.Normal,
            TextAnchor.MiddleCenter,
            new Color(0.72f, 0.66f, 0.60f, 1f),
            new Vector2(28f, -510f),
            new Vector2(-28f, -415f));
        stack.lineSpacing = 0.8f;
        GameObject gaugeObject = new(
            "StackGauge",
            typeof(RectTransform),
            typeof(SegmentedStackGauge));
        gaugeObject.transform.SetParent(card.transform, false);
        RectTransform gaugeRect = gaugeObject.GetComponent<RectTransform>();
        gaugeRect.anchorMin = new Vector2(0f, 0f);
        gaugeRect.anchorMax = new Vector2(1f, 0f);
        gaugeRect.pivot = new Vector2(0.5f, 0f);
        gaugeRect.anchoredPosition = new Vector2(0f, 46f);
        gaugeRect.sizeDelta = new Vector2(-204f, 20f);
        SegmentedStackGauge stackGauge =
            gaugeObject.GetComponent<SegmentedStackGauge>();
        stackGauge.Configure(
            SegmentedStackGauge.Direction.Horizontal,
            8f);

        AugmentCardView view = card.AddComponent<AugmentCardView>();
        view.Configure(
            button,
            background,
            accent,
            outline,
            category,
            icon,
            emblem,
            title,
            description,
            stack,
            stackGauge,
            badge);
        view.Focused += OnCardFocused;
        return view;
    }

    static Image CreateAccentBar(Transform parent)
    {
        GameObject accentObject = new(
            "CategoryAccent",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image));
        accentObject.transform.SetParent(parent, false);
        RectTransform rect = accentObject.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = new Vector2(0f, -10f);
        rect.sizeDelta = new Vector2(-38f, 7f);
        Image accent = accentObject.GetComponent<Image>();
        accent.raycastTarget = false;
        return accent;
    }

    void ApplyFrame(GameObject target)
    {
        ApplyFrame(target, panelFrame);
    }

    static void ApplyFrame(GameObject target, Sprite frame)
    {
        if (frame == null)
            return;
        Image image = target.GetComponent<Image>();
        image.sprite = frame;
        image.type = Image.Type.Sliced;
        image.color = Color.white;
    }

    static Image CreateCardIcon(Transform parent)
    {
        GameObject iconObject = new(
            "Icon",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image));
        iconObject.transform.SetParent(parent, false);

        RectTransform rect = iconObject.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 1f);
        rect.anchorMax = new Vector2(0.5f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = new Vector2(0f, -76f);
        rect.sizeDelta = new Vector2(208f, 208f);

        Image icon = iconObject.GetComponent<Image>();
        icon.preserveAspect = true;
        icon.raycastTarget = false;
        return icon;
    }

    GameObject CreatePanel(string objectName, Transform parent, Color color)
    {
        GameObject panel = new(
            objectName,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image));
        panel.transform.SetParent(parent, false);
        panel.GetComponent<Image>().color = color;
        return panel;
    }

    Text CreateText(
        string objectName,
        Transform parent,
        string value,
        int fontSize,
        FontStyle fontStyle,
        TextAnchor alignment,
        Color color,
        Vector2 offsetMin,
        Vector2 offsetMax,
        bool anchorFromBottom = false)
    {
        GameObject textObject = new(
            objectName,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Text));
        textObject.transform.SetParent(parent, false);

        RectTransform rect = textObject.GetComponent<RectTransform>();
        rect.anchorMin = anchorFromBottom ? Vector2.zero : new Vector2(0f, 1f);
        rect.anchorMax = anchorFromBottom ? new Vector2(1f, 0f) : Vector2.one;
        rect.pivot = anchorFromBottom ? new Vector2(0.5f, 0f) : new Vector2(0.5f, 1f);
        rect.offsetMin = offsetMin;
        rect.offsetMax = offsetMax;

        Text text = textObject.GetComponent<Text>();
        text.font = uiFont;
        text.text = value;
        text.fontSize = fontSize;
        text.fontStyle = fontStyle;
        text.alignment = alignment;
        text.color = color;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.raycastTarget = false;
        return text;
    }

    void EnsureEventSystem()
    {
        if (EventSystem.current != null)
            return;

        GameObject eventSystemObject = new("EventSystem", typeof(EventSystem));
        InputSystemUIInputModule module =
            eventSystemObject.AddComponent<InputSystemUIInputModule>();
        module.AssignDefaultActions();
    }

    void SuppressPlaceholder()
    {
        ResolveDependencies();
        if (placeholderUi == null || !placeholderUi.enabled)
            return;

        placeholderUi.enabled = false;
        restorePlaceholder = true;
    }

    void RestorePlaceholder()
    {
        if (!restorePlaceholder)
            return;

        if (placeholderUi != null)
            placeholderUi.enabled = true;
        restorePlaceholder = false;
    }

    void SuppressPlayerInput()
    {
        ResolveDependencies();
        if (playerController == null || playerController.IsExternalInputBlocked)
            return;

        playerController.SetExternalInputBlocked(true);
        restorePlayerInput = true;
    }

    void RestorePlayerInput()
    {
        if (!restorePlayerInput)
            return;

        if (playerController != null)
            playerController.SetExternalInputBlocked(false);
        restorePlayerInput = false;
    }

    static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }
}
