using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

[DisallowMultipleComponent]
[DefaultExecutionOrder(-620)]
public sealed class RunResultScreen : MonoBehaviour
{
    const int ReferenceWidth = 1920;
    const int ReferenceHeight = 1080;

    static readonly AugmentCategory[] Categories =
    {
        AugmentCategory.Vitality,
        AugmentCategory.Damage,
        AugmentCategory.Agility,
        AugmentCategory.SkillCooldown,
        AugmentCategory.QSkill,
        AugmentCategory.ESkill,
    };

    [SerializeField] GameFlowController flow;
    [SerializeField] AugmentRunState runState;
    [Header("Game Over")]
    [SerializeField, Min(0f)] float gameOverRevealDelay = 3f;
    [Header("Artwork")]
    [Tooltip("캐릭터별 증강·스킬 아이콘. CharacterDefinition 에 두면 타이틀 씬이 " +
             "전투 아이콘까지 첫 로딩에 지고 간다")]
    [SerializeField] CharacterCombatIcons combatIcons;
    [SerializeField] Sprite panelFrame;
    [SerializeField] Sprite vitalityIcon;
    [SerializeField] Sprite damageIcon;
    [SerializeField] Sprite agilityIcon;
    [SerializeField] Sprite cooldownIcon;
    [SerializeField] Sprite qIcon;
    [SerializeField] Sprite eIcon;

    readonly Dictionary<AugmentCategory, Text> stackValues = new();
    readonly Dictionary<AugmentCategory, Image> stackIcons = new();
    GameObject screenRoot;
    Text titleText;
    Text resultText;
    Text stageText;
    Text timeText;
    Button restartButton;
    Button titleButton;
    Text restartButtonLabel;
    Text titleButtonLabel;
    Outline restartButtonOutline;
    Outline titleButtonOutline;
    GameObject restartFocusMarker;
    GameObject titleFocusMarker;
    FlowPlaceholderUI placeholderUi;
    Font uiFont;
    bool subscribed;
    bool restorePlaceholder;
    bool gameOverRevealPending;
    float gameOverRevealAt;
    GameObject lastSelectedButton;

    public float GameOverRevealDelay => gameOverRevealDelay;
    public bool IsGameOverRevealPending => gameOverRevealPending;
    public bool IsVisible => screenRoot != null && screenRoot.activeSelf;
    public Sprite PanelFrame => panelFrame;
    public float GameOverRevealRemaining => gameOverRevealPending
        ? Mathf.Max(0f, gameOverRevealAt - Time.unscaledTime)
        : 0f;

    void Awake()
    {
        ResolveDependencies();
        BuildUi();
        ApplyState(flow != null ? flow.State : GameState.Title);
    }

    void OnEnable()
    {
        ResolveDependencies();
        Subscribe();
        ApplyState(flow != null ? flow.State : GameState.Title);
    }

    void OnDisable()
    {
        Unsubscribe();
        gameOverRevealPending = false;
        RestorePlaceholder();
    }

    void Update()
    {
        UpdateDelayedGameOverReveal();
        if (screenRoot != null && screenRoot.activeSelf)
            RefreshButtonFocus();
    }

    void OnValidate()
    {
        gameOverRevealDelay = Mathf.Max(0f, gameOverRevealDelay);
    }

    void ResolveDependencies()
    {
        if (flow == null)
            flow = FindFirstObjectByType<GameFlowController>();
        if (runState == null)
            runState = GetComponent<AugmentRunState>() ??
                FindFirstObjectByType<AugmentRunState>();
        if (placeholderUi == null)
            placeholderUi = FindFirstObjectByType<FlowPlaceholderUI>();
    }

    void Subscribe()
    {
        if (subscribed || flow == null)
            return;
        flow.StateChanged += OnStateChanged;
        subscribed = true;
    }

    void Unsubscribe()
    {
        if (!subscribed || flow == null)
            return;
        flow.StateChanged -= OnStateChanged;
        subscribed = false;
    }

    void OnStateChanged(GameState state) => ApplyState(state);

    void ApplyState(GameState state)
    {
        if (state == GameState.GameOver && gameOverRevealDelay > 0f)
        {
            if (!gameOverRevealPending)
            {
                gameOverRevealPending = true;
                gameOverRevealAt =
                    Time.unscaledTime + gameOverRevealDelay;
            }
            HideForDelayedGameOver();
            return;
        }

        gameOverRevealPending = false;
        Refresh(state);
    }

    void UpdateDelayedGameOverReveal()
    {
        if (!gameOverRevealPending)
            return;

        if (flow == null || flow.State != GameState.GameOver)
        {
            gameOverRevealPending = false;
            Refresh(flow != null ? flow.State : GameState.Title);
            return;
        }
        if (Time.unscaledTime + 0.0001f < gameOverRevealAt)
            return;

        gameOverRevealPending = false;
        Refresh(GameState.GameOver);
    }

    void HideForDelayedGameOver()
    {
        if (screenRoot != null)
            screenRoot.SetActive(false);
        lastSelectedButton = null;
        SuppressPlaceholder();
    }

    void Refresh(GameState state)
    {
        bool visible =
            state == GameState.Ending || state == GameState.GameOver;
        if (screenRoot == null)
            return;

        screenRoot.SetActive(visible);
        if (!visible)
        {
            lastSelectedButton = null;
            RestorePlaceholder();
            return;
        }

        SuppressPlaceholder();
        RunSummary summary = flow.Summary;
        bool cleared = state == GameState.Ending && summary.Cleared;
        titleText.text = cleared ? "승리" : "죽음";
        titleText.color = cleared
            ? new Color(0.92f, 0.76f, 0.32f)
            : new Color(0.78f, 0.16f, 0.14f);
        resultText.text = cleared
            ? "모든 몬스터를 해치웠습니다"
            : "여정이 여기서 끝났습니다";
        stageText.text =
            $"스테이지  {summary.ReachedStage} / {summary.StageCount}";
        timeText.text = $"시간  {FormatTime(summary.ElapsedSeconds)}";

        foreach (AugmentCategory category in Categories)
        {
            if (stackIcons.TryGetValue(category, out Image icon))
                icon.sprite = GetIcon(category);
            if (stackValues.TryGetValue(category, out Text value))
            {
                int count = runState != null ? runState.GetStack(category) : 0;
                value.text = $"x{count}";
            }
        }

        EnsureEventSystem();
        restartButton.Select();
        RefreshButtonFocus();
    }

    void SuppressPlaceholder()
    {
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

    static string FormatTime(float seconds)
    {
        int total = Mathf.Max(0, Mathf.FloorToInt(seconds));
        return $"{total / 60:00}:{total % 60:00}";
    }

    void BuildUi()
    {
        if (screenRoot != null)
            return;

        uiFont = RuntimeUiFont.Get();
        GameObject canvasObject = new(
            "RunResultCanvas",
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
        scaler.referenceResolution =
            new Vector2(ReferenceWidth, ReferenceHeight);
        scaler.screenMatchMode =
            CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0f;

        screenRoot = CreatePanel(
            "RunResultRoot", canvasObject.transform,
            new Color(0f, 0f, 0f, 0.82f));
        screenRoot.GetComponent<Image>().raycastTarget = true;
        Stretch(screenRoot.GetComponent<RectTransform>());

        GameObject content = CreatePanel(
            "ResultFrame", screenRoot.transform, Color.white);
        Image contentImage = content.GetComponent<Image>();
        contentImage.sprite = panelFrame;
        contentImage.type = panelFrame != null
            ? Image.Type.Sliced
            : Image.Type.Simple;
        Place(content.GetComponent<RectTransform>(),
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f), Vector2.zero,
            new Vector2(1160f, 760f));

        titleText = CreateText(
            "Title", content.transform, "승리", 64,
            FontStyle.Bold, TextAnchor.MiddleCenter, Color.white,
            new Vector2(0f, -72f), new Vector2(900f, 116f),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f));
        resultText = CreateText(
            "Result", content.transform, string.Empty, 20,
            FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.62f, 0.58f, 0.55f),
            new Vector2(0f, -158f), new Vector2(760f, 36f),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f));

        stageText = CreateText(
            "Stage", content.transform, "스테이지  1 / 3", 30,
            FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.94f, 0.88f, 0.78f),
            new Vector2(-190f, -222f), new Vector2(330f, 52f),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f));
        timeText = CreateText(
            "Time", content.transform, "시간  00:00", 30,
            FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.94f, 0.88f, 0.78f),
            new Vector2(190f, -222f), new Vector2(330f, 52f),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f));

        CreateText(
            "BuildLabel", content.transform, "증강 구성", 22,
            FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.66f, 0.58f, 0.52f),
            new Vector2(0f, -298f), new Vector2(400f, 38f),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f));
        BuildStacks(content.transform);

        restartButton = BuildButton(
            content.transform, "Restart", "다시 시작",
            new Vector2(-185f, 74f), () => flow?.Restart(),
            out restartButtonLabel,
            out restartButtonOutline,
            out restartFocusMarker);
        titleButton = BuildButton(
            content.transform, "Title", "타이틀로 돌아가기",
            new Vector2(185f, 74f), () => flow?.ReturnToTitle(),
            out titleButtonLabel,
            out titleButtonOutline,
            out titleFocusMarker);

        Navigation restartNavigation = new()
        {
            mode = Navigation.Mode.Explicit,
            selectOnLeft = titleButton,
            selectOnRight = titleButton,
        };
        restartButton.navigation = restartNavigation;
        Navigation titleNavigation = new()
        {
            mode = Navigation.Mode.Explicit,
            selectOnLeft = restartButton,
            selectOnRight = restartButton,
        };
        titleButton.navigation = titleNavigation;
    }

    void BuildStacks(Transform parent)
    {
        for (int index = 0; index < Categories.Length; index++)
        {
            AugmentCategory category = Categories[index];
            int column = index % 3;
            int row = index / 3;
            GameObject badge = CreatePanel(
                category + "Result", parent,
                new Color(0.06f, 0.052f, 0.055f, 0.96f));
            Place(badge.GetComponent<RectTransform>(),
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f),
                new Vector2(-310f + column * 310f, -350f - row * 112f),
                new Vector2(270f, 88f));

            Color color = GetCategoryColor(category);
            Outline outline = badge.AddComponent<Outline>();
            outline.effectColor =
                new Color(color.r, color.g, color.b, 0.78f);
            outline.effectDistance = new Vector2(2f, -2f);

            Image icon = CreateImage(
                "Icon", badge.transform, GetIcon(category),
                new Vector2(12f, 0f), new Vector2(68f, 68f),
                new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(0f, 0.5f));
            icon.color = Color.white;
            stackIcons[category] = icon;
            CreateText(
                "Name", badge.transform, GetLabel(category), 17,
                FontStyle.Bold, TextAnchor.MiddleLeft, color,
                new Vector2(92f, 14f), new Vector2(118f, 30f),
                new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(0f, 0.5f));
            Text count = CreateText(
                "Count", badge.transform, "x0", 24,
                FontStyle.Bold, TextAnchor.MiddleRight, Color.white,
                new Vector2(-14f, -14f), new Vector2(72f, 36f),
                new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(1f, 0.5f));
            stackValues[category] = count;
        }
    }

    Button BuildButton(
        Transform parent,
        string name,
        string label,
        Vector2 position,
        UnityEngine.Events.UnityAction action,
        out Text buttonLabel,
        out Outline focusOutline,
        out GameObject focusMarker)
    {
        GameObject buttonObject = CreatePanel(
            name, parent, new Color(0.16f, 0.13f, 0.13f, 1f));
        Image image = buttonObject.GetComponent<Image>();
        image.sprite = panelFrame;
        image.type = panelFrame != null
            ? Image.Type.Sliced
            : Image.Type.Simple;
        image.raycastTarget = true;
        Place(buttonObject.GetComponent<RectTransform>(),
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0.5f, 0f), position,
            new Vector2(320f, 78f));

        Button button = buttonObject.AddComponent<Button>();
        button.targetGraphic = image;
        ColorBlock colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(1f, 0.78f, 0.58f, 1f);
        colors.pressedColor = new Color(0.72f, 0.58f, 0.48f, 1f);
        colors.selectedColor = new Color(1f, 0.78f, 0.58f, 1f);
        button.colors = colors;
        button.onClick.AddListener(action);
        AddPointerEnterSelection(button);
        UiHoverSfx.Attach(button);

        focusOutline = buttonObject.AddComponent<Outline>();
        focusOutline.effectColor = new Color(0.96f, 0.7f, 0.22f, 0.98f);
        focusOutline.effectDistance = new Vector2(4f, -4f);
        focusOutline.useGraphicAlpha = true;
        focusOutline.enabled = false;

        buttonLabel = CreateText(
            "Label", buttonObject.transform, label, 22,
            FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.96f, 0.9f, 0.82f),
            Vector2.zero, Vector2.zero,
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
        Stretch(buttonLabel.rectTransform);

        focusMarker = CreatePanel(
            "FocusMarker", buttonObject.transform,
            new Color(0.96f, 0.66f, 0.16f, 1f));
        Place(focusMarker.GetComponent<RectTransform>(),
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0.5f, 0f), new Vector2(0f, 10f),
            new Vector2(210f, 4f));
        focusMarker.SetActive(false);
        return button;
    }

    void AddPointerEnterSelection(Selectable selectable)
    {
        EventTrigger trigger =
            selectable.gameObject.AddComponent<EventTrigger>();
        EventTrigger.Entry enter = new()
        {
            eventID = EventTriggerType.PointerEnter,
        };
        enter.callback.AddListener(_ => FocusSelectable(selectable));
        trigger.triggers.Add(enter);
    }

    void FocusSelectable(Selectable selectable)
    {
        if (screenRoot == null || !screenRoot.activeSelf ||
            selectable == null || !selectable.IsInteractable() ||
            EventSystem.current == null)
        {
            return;
        }

        EventSystem.current.SetSelectedGameObject(
            selectable.gameObject);
        lastSelectedButton = null;
        RefreshButtonFocus();
    }

    void RefreshButtonFocus()
    {
        if (EventSystem.current == null)
            return;

        GameObject selected = EventSystem.current.currentSelectedGameObject;
        if (selected == lastSelectedButton)
            return;
        lastSelectedButton = selected;
        ApplyButtonFocus(
            restartButton,
            restartButtonLabel,
            restartButtonOutline,
            restartFocusMarker,
            "다시 시작",
            "다시 시작",
            selected == restartButton?.gameObject);
        ApplyButtonFocus(
            titleButton,
            titleButtonLabel,
            titleButtonOutline,
            titleFocusMarker,
            "타이틀로 돌아가기",
            "타이틀로 돌아가기",
            selected == titleButton?.gameObject);
    }

    static void ApplyButtonFocus(
        Button button,
        Text label,
        Outline outline,
        GameObject marker,
        string baseLabel,
        string focusedLabel,
        bool focused)
    {
        if (button == null || label == null || outline == null || marker == null)
            return;
        outline.enabled = focused;
        marker.SetActive(focused);
        label.text = focused ? focusedLabel : baseLabel;
        label.color = focused
            ? new Color(1f, 0.78f, 0.32f)
            : new Color(0.96f, 0.9f, 0.82f);
    }

    Sprite GetIcon(AugmentCategory category)
    {
        CharacterDefinition character = runState != null
            ? runState.ActiveCharacter
            : null;
        if (character != null && combatIcons != null)
        {
            CharacterCombatIcons.Entry icons = combatIcons.Get(character.Id);
            if (category == AugmentCategory.Damage &&
                icons.DamageAugment != null)
                return icons.DamageAugment;
            if (category == AugmentCategory.Agility &&
                icons.AgilityAugment != null)
                return icons.AgilityAugment;
            if (category == AugmentCategory.QSkill &&
                icons.QSkill != null)
                return icons.QSkill;
            if (category == AugmentCategory.ESkill &&
                icons.ESkill != null)
                return icons.ESkill;
        }

        return category switch
        {
            AugmentCategory.Vitality => vitalityIcon,
            AugmentCategory.Damage => damageIcon,
            AugmentCategory.Agility => agilityIcon,
            AugmentCategory.SkillCooldown => cooldownIcon,
            AugmentCategory.QSkill => qIcon,
            AugmentCategory.ESkill => eIcon,
            _ => null,
        };
    }

    static string GetLabel(AugmentCategory category) => category switch
    {
        AugmentCategory.Vitality => "체력",
        AugmentCategory.Damage => "피해",
        AugmentCategory.Agility => "민첩",
        AugmentCategory.SkillCooldown => "재사용 대기시간",
        AugmentCategory.QSkill => "Q 스킬 강화",
        AugmentCategory.ESkill => "E 스킬 강화",
        _ => string.Empty,
    };

    static Color GetCategoryColor(AugmentCategory category) => category switch
    {
        AugmentCategory.Vitality => new Color(0.24f, 0.72f, 0.38f),
        AugmentCategory.Damage => new Color(0.86f, 0.18f, 0.16f),
        AugmentCategory.Agility => new Color(0.92f, 0.72f, 0.18f),
        AugmentCategory.SkillCooldown => new Color(0.20f, 0.50f, 0.92f),
        AugmentCategory.QSkill => new Color(0.62f, 0.28f, 0.86f),
        AugmentCategory.ESkill => new Color(0.95f, 0.62f, 0.12f),
        _ => Color.white,
    };

    GameObject CreatePanel(string name, Transform parent, Color color)
    {
        GameObject panel =
            new(name, typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(parent, false);
        Image image = panel.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return panel;
    }

    Image CreateImage(
        string name,
        Transform parent,
        Sprite sprite,
        Vector2 position,
        Vector2 size,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 pivot)
    {
        GameObject imageObject =
            new(name, typeof(RectTransform), typeof(Image));
        imageObject.transform.SetParent(parent, false);
        Image image = imageObject.GetComponent<Image>();
        image.sprite = sprite;
        image.preserveAspect = true;
        image.raycastTarget = false;
        Place(image.rectTransform, anchorMin, anchorMax, pivot,
            position, size);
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
        Vector2 size,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 pivot)
    {
        GameObject textObject =
            new(name, typeof(RectTransform), typeof(Text));
        textObject.transform.SetParent(parent, false);
        Text text = textObject.GetComponent<Text>();
        text.font = uiFont;
        text.text = value;
        text.fontSize = fontSize;
        text.fontStyle = style;
        text.alignment = alignment;
        text.color = color;
        text.raycastTarget = false;
        Place(text.rectTransform, anchorMin, anchorMax, pivot,
            position, size);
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

    static void EnsureEventSystem()
    {
        if (EventSystem.current != null)
            return;
        GameObject eventSystemObject =
            new("EventSystem", typeof(EventSystem));
        InputSystemUIInputModule module =
            eventSystemObject.AddComponent<InputSystemUIInputModule>();
        module.AssignDefaultActions();
    }
}
