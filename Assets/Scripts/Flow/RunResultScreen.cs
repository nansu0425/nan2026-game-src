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
    [Header("Artwork")]
    [SerializeField] Sprite panelFrame;
    [SerializeField] Sprite vitalityIcon;
    [SerializeField] Sprite damageIcon;
    [SerializeField] Sprite agilityIcon;
    [SerializeField] Sprite cooldownIcon;
    [SerializeField] Sprite qIcon;
    [SerializeField] Sprite eIcon;

    readonly Dictionary<AugmentCategory, Text> stackValues = new();
    GameObject screenRoot;
    Text titleText;
    Text resultText;
    Text stageText;
    Text timeText;
    Button restartButton;
    FlowPlaceholderUI placeholderUi;
    Font uiFont;
    bool subscribed;
    bool restorePlaceholder;

    void Awake()
    {
        ResolveDependencies();
        BuildUi();
        Refresh(flow != null ? flow.State : GameState.Title);
    }

    void OnEnable()
    {
        ResolveDependencies();
        Subscribe();
        Refresh(flow != null ? flow.State : GameState.Title);
    }

    void OnDisable()
    {
        Unsubscribe();
        RestorePlaceholder();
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

    void OnStateChanged(GameState state) => Refresh(state);

    void Refresh(GameState state)
    {
        bool visible =
            state == GameState.Ending || state == GameState.GameOver;
        if (screenRoot == null)
            return;

        screenRoot.SetActive(visible);
        if (!visible)
        {
            RestorePlaceholder();
            return;
        }

        SuppressPlaceholder();
        RunSummary summary = flow.Summary;
        bool cleared = state == GameState.Ending && summary.Cleared;
        titleText.text = cleared ? "VICTORY" : "FALLEN";
        titleText.color = cleared
            ? new Color(0.92f, 0.76f, 0.32f)
            : new Color(0.78f, 0.16f, 0.14f);
        resultText.text = cleared
            ? "THE LAST ENEMY HAS FALLEN"
            : "YOUR OATH ENDS HERE";
        stageText.text =
            $"STAGE  {summary.ReachedStage} / {summary.StageCount}";
        timeText.text = $"TIME  {FormatTime(summary.ElapsedSeconds)}";

        foreach (AugmentCategory category in Categories)
        {
            if (stackValues.TryGetValue(category, out Text value))
            {
                int count = runState != null ? runState.GetStack(category) : 0;
                value.text = $"x{count}";
            }
        }

        EnsureEventSystem();
        restartButton.Select();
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

        uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        GameObject canvasObject = new(
            "RunResultCanvas",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);

        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution =
            new Vector2(ReferenceWidth, ReferenceHeight);
        scaler.screenMatchMode =
            CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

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
            "Title", content.transform, "VICTORY", 76,
            FontStyle.Bold, TextAnchor.MiddleCenter, Color.white,
            new Vector2(0f, -68f), new Vector2(900f, 96f),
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
            "Stage", content.transform, "STAGE  1 / 3", 30,
            FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.94f, 0.88f, 0.78f),
            new Vector2(-190f, -222f), new Vector2(330f, 52f),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f));
        timeText = CreateText(
            "Time", content.transform, "TIME  00:00", 30,
            FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.94f, 0.88f, 0.78f),
            new Vector2(190f, -222f), new Vector2(330f, 52f),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f));

        CreateText(
            "BuildLabel", content.transform, "AUGMENT BUILD", 22,
            FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.66f, 0.58f, 0.52f),
            new Vector2(0f, -298f), new Vector2(400f, 38f),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f));
        BuildStacks(content.transform);

        restartButton = BuildButton(
            content.transform, "Restart", "RESTART",
            new Vector2(-185f, 74f), () => flow?.Restart());
        BuildButton(
            content.transform, "Title", "RETURN TO TITLE",
            new Vector2(185f, 74f), () => flow?.ReturnToTitle());

        Navigation restartNavigation = restartButton.navigation;
        restartNavigation.mode = Navigation.Mode.Automatic;
        restartButton.navigation = restartNavigation;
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
        UnityEngine.Events.UnityAction action)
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

        Text text = CreateText(
            "Label", buttonObject.transform, label, 22,
            FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.96f, 0.9f, 0.82f),
            Vector2.zero, Vector2.zero,
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
        Stretch(text.rectTransform);
        return button;
    }

    Sprite GetIcon(AugmentCategory category) => category switch
    {
        AugmentCategory.Vitality => vitalityIcon,
        AugmentCategory.Damage => damageIcon,
        AugmentCategory.Agility => agilityIcon,
        AugmentCategory.SkillCooldown => cooldownIcon,
        AugmentCategory.QSkill => qIcon,
        AugmentCategory.ESkill => eIcon,
        _ => null,
    };

    static string GetLabel(AugmentCategory category) => category switch
    {
        AugmentCategory.Vitality => "VITALITY",
        AugmentCategory.Damage => "DAMAGE",
        AugmentCategory.Agility => "AGILITY",
        AugmentCategory.SkillCooldown => "COOLDOWN",
        AugmentCategory.QSkill => "Q AUGMENT",
        AugmentCategory.ESkill => "E AUGMENT",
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
