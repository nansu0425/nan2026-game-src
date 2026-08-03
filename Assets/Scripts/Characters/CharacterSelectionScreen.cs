using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

/// <summary>
/// Runtime-built character selection screen. It deliberately uses only uGUI
/// primitives so the first implementation has no portrait/font dependencies.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-800)]
public sealed class CharacterSelectionScreen : MonoBehaviour
{
    const int ReferenceWidth = 1920;
    const int ReferenceHeight = 1080;

    [SerializeField] PlayerCharacterHost characterHost;
    [SerializeField] bool showOnStart = true;
    [SerializeField] bool showTitleScreen = true;
    [SerializeField] bool pauseWhileOpen = true;

    readonly List<Button> characterButtons = new();

    Canvas selectionCanvas;
    GameObject selectionRoot;
    Font uiFont;
    float timeScaleBeforeOpen = 1f;
    bool ownsPause;

    public bool IsVisible =>
        selectionRoot != null && selectionRoot.activeSelf;
    public int CardCount => characterButtons.Count;
    public int InteractableCardCount
    {
        get
        {
            int count = 0;
            for (int index = 0; index < characterButtons.Count; index++)
            {
                if (characterButtons[index] != null &&
                    characterButtons[index].interactable)
                {
                    count++;
                }
            }

            return count;
        }
    }

    void Awake()
    {
        if (characterHost == null)
            characterHost = FindFirstObjectByType<PlayerCharacterHost>();

        EnsureEventSystem();
        BuildUi();
        if (showTitleScreen && !TryGetComponent<TitleScreen>(out _))
            gameObject.AddComponent<TitleScreen>();
    }

    void Start()
    {
        TitleScreen titleScreen = GetComponent<TitleScreen>();
        if (showOnStart && (titleScreen == null || !titleScreen.IsVisible))
            Show();
        else
            Hide();
    }

    void OnDisable()
    {
        ReleasePause();
    }

    void OnDestroy()
    {
        ReleasePause();
    }

    public void Show()
    {
        if (selectionRoot == null)
            BuildUi();

        characterHost?.BeginSelection();
        selectionRoot?.SetActive(true);
        AcquirePause();
    }

    public void Hide()
    {
        selectionRoot?.SetActive(false);
        ReleasePause();
    }

    public bool TrySelect(PlayerCharacterId id)
    {
        if (characterHost == null ||
            !characterHost.TrySelect(id))
        {
            return false;
        }

        Hide();
        return true;
    }

    void BuildUi()
    {
        if (selectionRoot != null)
            return;

        uiFont = RuntimeUiFont.Get();

        GameObject canvasObject =
            new(
                "CharacterSelectionCanvas",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(CanvasScaler),
                typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);
        canvasObject.AddComponent<ResponsiveCanvasText>();
        selectionCanvas = canvasObject.GetComponent<Canvas>();
        selectionCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        selectionCanvas.pixelPerfect = true;
        selectionCanvas.sortingOrder = 30000;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution =
            new Vector2(ReferenceWidth, ReferenceHeight);
        scaler.screenMatchMode =
            CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0f;

        selectionRoot = CreatePanel(
            "CharacterSelectionRoot",
            canvasObject.transform,
            new Color(0.012f, 0.018f, 0.028f, 0.96f));
        Stretch(selectionRoot.GetComponent<RectTransform>());

        GameObject content =
            CreatePanel(
                "Content",
                selectionRoot.transform,
                new Color(0.025f, 0.035f, 0.052f, 0.98f));
        RectTransform contentRect = content.GetComponent<RectTransform>();
        contentRect.anchorMin = new Vector2(0.5f, 0.5f);
        contentRect.anchorMax = new Vector2(0.5f, 0.5f);
        contentRect.pivot = new Vector2(0.5f, 0.5f);
        contentRect.sizeDelta = new Vector2(1680f, 720f);

        Outline outline = content.AddComponent<Outline>();
        outline.effectColor = new Color(0.35f, 0.48f, 0.66f, 0.55f);
        outline.effectDistance = new Vector2(2f, -2f);

        CreateText(
            "Title",
            content.transform,
            "캐릭터 선택",
            42,
            FontStyle.Bold,
            TextAnchor.MiddleCenter,
            new Color(0.92f, 0.95f, 1f, 1f),
            new Vector2(40f, -104f),
            new Vector2(-40f, -20f));

        CreateText(
            "Subtitle",
            content.transform,
            "플레이할 캐릭터를 선택하세요.",
            23,
            FontStyle.Normal,
            TextAnchor.MiddleCenter,
            new Color(0.58f, 0.66f, 0.76f, 1f),
            new Vector2(40f, -140f),
            new Vector2(-40f, -98f));

        GameObject cardRow = new("CharacterCards", typeof(RectTransform));
        cardRow.transform.SetParent(content.transform, false);
        RectTransform rowRect = cardRow.GetComponent<RectTransform>();
        rowRect.anchorMin = new Vector2(0f, 0f);
        rowRect.anchorMax = new Vector2(1f, 1f);
        rowRect.offsetMin = new Vector2(54f, 56f);
        rowRect.offsetMax = new Vector2(-54f, -164f);

        HorizontalLayoutGroup layout =
            cardRow.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 26f;
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = true;

        BuildCharacterCards(cardRow.transform);
    }

    void BuildCharacterCards(Transform parent)
    {
        characterButtons.Clear();
        CharacterRoster roster =
            characterHost != null ? characterHost.Roster : null;

        if (roster == null || roster.Count == 0)
        {
            CreateText(
                "MissingRoster",
                parent,
            "캐릭터 목록이 설정되지 않았습니다",
                28,
                FontStyle.Bold,
                TextAnchor.MiddleCenter,
                Color.red,
                Vector2.zero,
                Vector2.zero);
            return;
        }

        for (int index = 0; index < roster.Count; index++)
        {
            CharacterDefinition definition = roster.GetAt(index);
            if (definition != null)
                BuildCharacterCard(parent, definition);
        }
    }

    void BuildCharacterCard(
        Transform parent,
        CharacterDefinition definition)
    {
        GameObject card =
            CreatePanel(
                $"Card_{definition.Id}",
                parent,
                GetCardBackground(definition));

        LayoutElement layout = card.AddComponent<LayoutElement>();
        layout.minWidth = 320f;
        layout.preferredWidth = 370f;
        layout.flexibleWidth = 1f;

        Button button = card.AddComponent<Button>();
        button.targetGraphic = card.GetComponent<Image>();
        button.interactable = definition.IsSelectable;

        ColorBlock colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor =
            definition.IsSelectable
                ? new Color(1.14f, 1.14f, 1.14f, 1f)
                : Color.white;
        colors.pressedColor = new Color(0.82f, 0.88f, 0.96f, 1f);
        colors.disabledColor = new Color(0.56f, 0.56f, 0.56f, 0.88f);
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.08f;
        button.colors = colors;

        Outline outline = card.AddComponent<Outline>();
        Color theme = definition.ThemeColor;
        outline.effectColor =
            definition.IsSelectable
                ? new Color(theme.r, theme.g, theme.b, 0.85f)
                : new Color(0.22f, 0.25f, 0.29f, 0.9f);
        outline.effectDistance = new Vector2(2f, -2f);

        CreateText(
            "ClassName",
            card.transform,
            definition.DisplayName.ToUpperInvariant(),
            34,
            FontStyle.Bold,
            TextAnchor.UpperCenter,
            definition.IsSelectable
                ? Color.white
                : new Color(0.5f, 0.53f, 0.58f, 1f),
            new Vector2(22f, -105f),
            new Vector2(-22f, -38f));

        string emblem = definition.Id switch
        {
            PlayerCharacterId.Warrior => "대검",
            PlayerCharacterId.Sorceress => "비전",
            PlayerCharacterId.Ranger => "활",
            PlayerCharacterId.Monk => "폭풍",
            _ => "직업",
        };
        CreateText(
            "Emblem",
            card.transform,
            emblem,
            56,
            FontStyle.Bold,
            TextAnchor.MiddleCenter,
            definition.IsSelectable
                ? definition.ThemeColor
                : new Color(0.27f, 0.29f, 0.33f, 1f),
            new Vector2(24f, -272f),
            new Vector2(-24f, -132f));

        CreateText(
            "Description",
            card.transform,
            definition.Description,
            22,
            FontStyle.Normal,
            TextAnchor.UpperCenter,
            definition.IsSelectable
                ? new Color(0.77f, 0.82f, 0.9f, 1f)
                : new Color(0.42f, 0.44f, 0.48f, 1f),
            new Vector2(26f, -410f),
            new Vector2(-26f, -294f));

        CreateText(
            "Status",
            card.transform,
            definition.IsSelectable ? "선택" : "준비 중",
            24,
            FontStyle.Bold,
            TextAnchor.MiddleCenter,
            definition.IsSelectable
                ? new Color(0.98f, 0.82f, 0.38f, 1f)
                : new Color(0.42f, 0.44f, 0.48f, 1f),
            new Vector2(20f, 20f),
            new Vector2(-20f, 72f),
            anchorFromBottom: true);

        if (definition.IsSelectable)
        {
            button.onClick.AddListener(
                () => TrySelect(definition.Id));
        }

        characterButtons.Add(button);
    }

    GameObject CreatePanel(
        string objectName,
        Transform parent,
        Color color)
    {
        GameObject panel =
            new(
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
        GameObject textObject =
            new(
                objectName,
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(Text));
        textObject.transform.SetParent(parent, false);

        RectTransform rect = textObject.GetComponent<RectTransform>();
        rect.anchorMin =
            anchorFromBottom
                ? new Vector2(0f, 0f)
                : new Vector2(0f, 1f);
        rect.anchorMax =
            anchorFromBottom
                ? new Vector2(1f, 0f)
                : new Vector2(1f, 1f);
        rect.pivot =
            anchorFromBottom
                ? new Vector2(0.5f, 0f)
                : new Vector2(0.5f, 1f);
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

    static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    static Color GetCardBackground(CharacterDefinition definition)
    {
        if (!definition.IsSelectable)
            return new Color(0.055f, 0.06f, 0.072f, 1f);

        Color theme = definition.ThemeColor;
        return Color.Lerp(
            new Color(0.055f, 0.065f, 0.085f, 1f),
            new Color(theme.r, theme.g, theme.b, 1f),
            0.13f);
    }

    void EnsureEventSystem()
    {
        if (EventSystem.current != null)
            return;

        GameObject eventSystemObject =
            new("EventSystem", typeof(EventSystem));
        InputSystemUIInputModule module =
            eventSystemObject.AddComponent<InputSystemUIInputModule>();
        module.AssignDefaultActions();
    }

    void AcquirePause()
    {
        if (!pauseWhileOpen || ownsPause)
            return;

        // A forced Editor shutdown can serialize a paused play session into
        // TimeManager. Never let a stale zero become the value restored after
        // the player picks a character.
        timeScaleBeforeOpen = Time.timeScale > 0f
            ? Time.timeScale
            : 1f;
        Time.timeScale = 0f;
        ownsPause = true;
    }

    void ReleasePause()
    {
        if (!ownsPause)
            return;

        Time.timeScale = timeScaleBeforeOpen;
        ownsPause = false;
    }
}
