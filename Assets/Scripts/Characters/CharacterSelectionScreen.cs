using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

/// <summary>
/// Runtime-built character selection screen. Character identity and portrait
/// assets come from <see cref="CharacterDefinition"/> so adding a character
/// does not require another hard-coded UI branch.
///
/// <para><b>Runs in two shapes.</b> In the title scene there is no player to
/// swap, so <see cref="characterHost"/> is empty, <see cref="roster"/> is set
/// directly, and picking a card only records the choice in
/// <see cref="RunSetup"/> for the battle scene to consume. In
/// <c>SampleSceneChanpago</c> the host is present and the card swaps the visual
/// in place, as before. <see cref="CharacterChosen"/> fires in both.</para>
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-800)]
public sealed class CharacterSelectionScreen : MonoBehaviour
{
    const int ReferenceWidth = 1920;
    const int ReferenceHeight = 1080;
    const float CharacterSelectSfxVolume = 0.6f;

    [SerializeField] PlayerCharacterHost characterHost;
    [Tooltip("호스트가 없는 씬(타이틀)에서 카드를 그릴 목록")]
    [SerializeField] CharacterRoster roster;
    [SerializeField] bool showOnStart = true;
    [SerializeField] bool showTitleScreen = true;
    [SerializeField] bool pauseWhileOpen = true;
    [SerializeField] AudioClip characterSelectClip;

    readonly List<Button> characterButtons = new();

    /// <summary>카드가 확정됐다. 타이틀 씬에서는 씬 전환이 여기에 걸려 있다.</summary>
    public event Action<PlayerCharacterId> CharacterChosen;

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
        SelectFirstAvailableCard();
        AcquirePause();
    }

    public void Hide()
    {
        selectionRoot?.SetActive(false);
        ReleasePause();
    }

    public bool TrySelect(PlayerCharacterId id)
    {
        // 호스트가 있는 씬(개발 씬)에서는 그 자리에서 비주얼을 갈아끼운다. 실패하면
        // 화면을 닫지 않는다 — 프리팹이 빠진 카드로 화면만 사라지면 입력이 잠긴 채
        // 아무 캐릭터도 없는 상태가 된다.
        if (characterHost != null && !characterHost.TrySelect(id))
            return false;

        // 호스트가 없는 씬(타이틀)에서는 고를 수 있는 카드인지만 확인한다. 실제
        // 스폰은 전투 씬의 PlayerCharacterHost 가 RunSetup 을 읽어 처리한다.
        if (characterHost == null)
        {
            CharacterDefinition definition = ResolveRoster()?.Find(id);
            if (definition == null || !definition.IsSelectable)
                return false;
        }

        UiHoverSfx.PlayOneShot(
            characterSelectClip,
            CharacterSelectSfxVolume);
        RunSetup.Select(id);
        Hide();
        CharacterChosen?.Invoke(id);
        return true;
    }

    /// <summary>
    /// 고른 캐릭터의 표시 데이터를 준다. 로딩 화면이 캐릭터 이름을 쓰기 위한 통로다 —
    /// 이름을 다른 곳에 옮겨 적으면 <see cref="CharacterDefinition"/> 과 갈리므로
    /// 명부를 이미 들고 있는 이 화면이 대신 찾아 준다.
    /// </summary>
    public CharacterDefinition Resolve(PlayerCharacterId id)
    {
        return ResolveRoster()?.Find(id);
    }

    CharacterRoster ResolveRoster()
    {
        if (roster != null)
            return roster;
        return characterHost != null ? characterHost.Roster : null;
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
            new Color(0.001f, 0.0015f, 0.0025f, 0.975f));
        Stretch(selectionRoot.GetComponent<RectTransform>());

        GameObject content =
            CreatePanel(
                "Content",
                selectionRoot.transform,
                new Color(0.0025f, 0.0028f, 0.0038f, 1f));
        RectTransform contentRect = content.GetComponent<RectTransform>();
        Stretch(contentRect);

        GameObject headerLine = CreatePanel(
            "HeaderAccent",
            content.transform,
            new Color(0.62f, 0.42f, 0.22f, 0.9f));
        RectTransform headerLineRect =
            headerLine.GetComponent<RectTransform>();
        headerLineRect.anchorMin = new Vector2(0.5f, 1f);
        headerLineRect.anchorMax = new Vector2(0.5f, 1f);
        headerLineRect.pivot = new Vector2(0.5f, 1f);
        headerLineRect.anchoredPosition = new Vector2(0f, -102f);
        headerLineRect.sizeDelta = new Vector2(320f, 2f);

        CreateText(
            "Title",
            content.transform,
            "운명을 선택하라",
            44,
            FontStyle.Bold,
            TextAnchor.MiddleCenter,
            new Color(0.92f, 0.95f, 1f, 1f),
            new Vector2(40f, -92f),
            new Vector2(-40f, -18f));

        CreateText(
            "Subtitle",
            content.transform,
            "어둠을 헤쳐 나갈 모험가를 선택하세요",
            21,
            FontStyle.Normal,
            TextAnchor.MiddleCenter,
            new Color(0.63f, 0.6f, 0.56f, 1f),
            new Vector2(40f, -146f),
            new Vector2(-40f, -108f));

        GameObject cardRow = new("CharacterCards", typeof(RectTransform));
        cardRow.transform.SetParent(content.transform, false);
        RectTransform rowRect = cardRow.GetComponent<RectTransform>();
        rowRect.anchorMin = new Vector2(0f, 0f);
        rowRect.anchorMax = new Vector2(1f, 1f);
        rowRect.offsetMin = new Vector2(64f, 44f);
        rowRect.offsetMax = new Vector2(-64f, -164f);

        HorizontalLayoutGroup layout =
            cardRow.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 22f;
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = true;

        BuildCharacterCards(cardRow.transform);
    }

    void BuildCharacterCards(Transform parent)
    {
        characterButtons.Clear();
        CharacterRoster cards = ResolveRoster();

        if (cards == null || cards.Count == 0)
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

        for (int index = 0; index < cards.Count; index++)
        {
            CharacterDefinition definition = cards.GetAt(index);
            if (definition != null && definition.IsImplemented)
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
        layout.minWidth = 520f;
        layout.preferredWidth = 560f;
        layout.flexibleWidth = 0f;

        card.AddComponent<RectMask2D>();

        Graphic portrait = CreatePortrait(card.transform, definition);
        Image cardFrame = card.GetComponent<Image>();
        cardFrame.color = Color.white;
        cardFrame.raycastTarget = true;

        Button button = card.AddComponent<Button>();
        button.targetGraphic = cardFrame;
        button.interactable = definition.IsSelectable;

        ColorBlock colors = button.colors;
        Color theme = definition.ThemeColor;
        colors.normalColor = new Color(0.16f, 0.16f, 0.15f, 1f);
        colors.highlightedColor = colors.normalColor;
        colors.selectedColor =
            definition.IsSelectable
                ? new Color(theme.r, theme.g, theme.b, 1f)
                : colors.normalColor;
        colors.pressedColor = Color.Lerp(theme, Color.white, 0.3f);
        colors.disabledColor = new Color(0.1f, 0.1f, 0.1f, 1f);
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.08f;
        button.colors = colors;
        BindPointerSelection(card, button);
        UiHoverSfx.Attach(button, enableClick: false);

        Outline outline = card.AddComponent<Outline>();
        outline.effectColor = new Color(0.28f, 0.27f, 0.25f, 0.95f);
        outline.effectDistance = new Vector2(2f, -2f);

        GameObject informationPanel = CreatePanel(
            "InformationPanel",
            card.transform,
            new Color(0.012f, 0.012f, 0.016f, 0.9f));
        RectTransform informationRect =
            informationPanel.GetComponent<RectTransform>();
        informationRect.anchorMin = new Vector2(0f, 0f);
        informationRect.anchorMax = new Vector2(1f, 0f);
        informationRect.pivot = new Vector2(0.5f, 0f);
        informationRect.offsetMin = new Vector2(8f, 8f);
        informationRect.offsetMax = new Vector2(-8f, 380f);

        CreateText(
            "ClassName",
            informationPanel.transform,
            definition.DisplayName,
            32,
            FontStyle.Bold,
            TextAnchor.MiddleCenter,
            definition.IsSelectable
                ? Color.white
                : new Color(0.5f, 0.53f, 0.58f, 1f),
            new Vector2(20f, -60f),
            new Vector2(-20f, -10f));

        CreateText(
            "Archetype",
            informationPanel.transform,
            definition.ArchetypeLabel,
            18,
            FontStyle.Bold,
            TextAnchor.MiddleCenter,
            definition.IsSelectable
                ? definition.ThemeColor
                : new Color(0.27f, 0.29f, 0.33f, 1f),
            new Vector2(22f, -91f),
            new Vector2(-22f, -60f));

        CreateText(
            "Description",
            informationPanel.transform,
            definition.Description,
            18,
            FontStyle.Normal,
            TextAnchor.UpperCenter,
            definition.IsSelectable
                ? new Color(0.77f, 0.82f, 0.9f, 1f)
                : new Color(0.42f, 0.44f, 0.48f, 1f),
            new Vector2(24f, -151f),
            new Vector2(-24f, -96f));

        GameObject profilePanel = CreatePanel(
            "CombatProfile",
            informationPanel.transform,
            new Color(0.005f, 0.005f, 0.006f, 0.96f));
        RectTransform profileRect =
            profilePanel.GetComponent<RectTransform>();
        profileRect.anchorMin = new Vector2(0f, 0f);
        profileRect.anchorMax = new Vector2(1f, 0f);
        profileRect.pivot = new Vector2(0.5f, 0f);
        profileRect.offsetMin = new Vector2(24f, 36f);
        profileRect.offsetMax = new Vector2(-24f, 215f);
        profilePanel.GetComponent<Image>().raycastTarget = false;
        Outline profileOutline = profilePanel.AddComponent<Outline>();
        profileOutline.effectColor = new Color(0.16f, 0.16f, 0.16f, 0.9f);
        profileOutline.effectDistance = new Vector2(1f, -1f);

        CreateText(
            "ProfileTitle",
            profilePanel.transform,
            "전투 성향",
            17,
            FontStyle.Bold,
            TextAnchor.MiddleCenter,
            definition.IsSelectable
                ? new Color(0.62f, 0.64f, 0.68f, 1f)
                : new Color(0.32f, 0.33f, 0.36f, 1f),
            new Vector2(18f, -33f),
            new Vector2(-18f, -5f));

        GameObject profileRule = CreatePanel(
            "ProfileRule",
            profilePanel.transform,
            definition.IsSelectable
                ? new Color(theme.r, theme.g, theme.b, 0.38f)
                : new Color(0.18f, 0.19f, 0.21f, 0.8f));
        RectTransform profileRuleRect =
            profileRule.GetComponent<RectTransform>();
        profileRuleRect.anchorMin = new Vector2(0.06f, 1f);
        profileRuleRect.anchorMax = new Vector2(0.94f, 1f);
        profileRuleRect.pivot = new Vector2(0.5f, 1f);
        profileRuleRect.offsetMin = new Vector2(0f, -38f);
        profileRuleRect.offsetMax = new Vector2(0f, -36f);
        profileRule.GetComponent<Image>().raycastTarget = false;

        CreateStatRow(
            profilePanel.transform,
            "공격력",
            definition.AttackRating,
            definition.ThemeColor,
            102f,
            definition.IsSelectable);
        CreateStatRow(
            profilePanel.transform,
            "기동성",
            definition.MobilityRating,
            definition.ThemeColor,
            72f,
            definition.IsSelectable);
        CreateStatRow(
            profilePanel.transform,
            "사거리",
            definition.RangeRating,
            definition.ThemeColor,
            42f,
            definition.IsSelectable);
        CreateStatRow(
            profilePanel.transform,
            "제어력",
            definition.ControlRating,
            definition.ThemeColor,
            12f,
            definition.IsSelectable);

        if (portrait != null)
            portrait.raycastTarget = false;

        if (definition.IsSelectable)
        {
            button.onClick.AddListener(
                () => TrySelect(definition.Id));
        }

        characterButtons.Add(button);
    }

    Graphic CreatePortrait(
        Transform parent,
        CharacterDefinition definition)
    {
        string animatedStem = GetAnimatedPortraitStem(definition.Id);
        if (!string.IsNullOrEmpty(animatedStem))
        {
            Texture2D animatedBackground = Resources.Load<Texture2D>(
                $"UI/CharacterSelection/Animated/{animatedStem}-background");
            Texture2D animatedCharacter = Resources.Load<Texture2D>(
                $"UI/CharacterSelection/Animated/{animatedStem}-character");

            if (animatedBackground != null && animatedCharacter != null)
            {
                GameObject animatedPortrait = new(
                    "AnimatedPortrait",
                    typeof(RectTransform));
                animatedPortrait.transform.SetParent(parent, false);
                RectTransform animatedRect =
                    animatedPortrait.GetComponent<RectTransform>();
                Stretch(animatedRect);
                animatedRect.offsetMin = new Vector2(8f, 8f);
                animatedRect.offsetMax = new Vector2(-8f, -8f);

                RawImage background = CreateRawImage(
                    "Background",
                    animatedPortrait.transform,
                    animatedBackground,
                    Color.white);
                RawImage glow = CreateRawImage(
                    "CharacterGlow",
                    animatedPortrait.transform,
                    animatedCharacter,
                    new Color(
                        definition.ThemeColor.r,
                        definition.ThemeColor.g,
                        definition.ThemeColor.b,
                        0f));
                RawImage character = CreateRawImage(
                    "Character",
                    animatedPortrait.transform,
                    animatedCharacter,
                    Color.white);

                SelectionPortraitAnimator animator =
                    parent.gameObject.AddComponent<
                        SelectionPortraitAnimator>();
                animator.Configure(
                    definition.Id,
                    background,
                    glow,
                    character,
                    definition.ThemeColor);
                return character;
            }
        }

        GameObject portraitObject =
            new(
                "Portrait",
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(Image));
        portraitObject.transform.SetParent(parent, false);
        RectTransform rect =
            portraitObject.GetComponent<RectTransform>();
        Stretch(rect);
        rect.offsetMin = new Vector2(8f, 8f);
        rect.offsetMax = new Vector2(-8f, -8f);

        Image image = portraitObject.GetComponent<Image>();
        image.sprite = definition.SelectionPortrait;
        image.preserveAspect = false;
        image.color = definition.IsSelectable
            ? Color.white
            : new Color(0.18f, 0.18f, 0.2f, 1f);

        if (image.sprite == null)
        {
            image.color = new Color(0.003f, 0.003f, 0.003f, 1f);
            Text locked = CreateText(
                "LockedSilhouette",
                portraitObject.transform,
                "?",
                120,
                FontStyle.Bold,
                TextAnchor.MiddleCenter,
                new Color(0.18f, 0.19f, 0.22f, 1f),
                Vector2.zero,
                Vector2.zero);
            Stretch(locked.rectTransform);
        }

        return image;
    }

    static string GetAnimatedPortraitStem(PlayerCharacterId id)
    {
        return id switch
        {
            PlayerCharacterId.Warrior => "portrait-warrior",
            PlayerCharacterId.Sorceress => "portrait-sorceress",
            PlayerCharacterId.Monk => "portrait-monk",
            _ => null,
        };
    }

    void CreateStatRow(
        Transform parent,
        string label,
        int value,
        Color theme,
        float bottom,
        bool enabled)
    {
        GameObject row = CreatePanel(
            label,
            parent,
            new Color(0.008f, 0.008f, 0.008f, 0.86f));
        RectTransform rowRect = row.GetComponent<RectTransform>();
        rowRect.anchorMin = new Vector2(0f, 0f);
        rowRect.anchorMax = new Vector2(1f, 0f);
        rowRect.pivot = new Vector2(0.5f, 0f);
        rowRect.offsetMin = new Vector2(10f, bottom);
        rowRect.offsetMax = new Vector2(-10f, bottom + 28f);
        row.GetComponent<Image>().raycastTarget = false;

        Text statLabel = CreateText(
            "Label",
            row.transform,
            label,
            19,
            FontStyle.Bold,
            TextAnchor.MiddleRight,
            enabled
                ? new Color(0.78f, 0.8f, 0.84f, 1f)
                : new Color(0.38f, 0.4f, 0.44f, 1f),
            Vector2.zero,
            Vector2.zero);
        statLabel.verticalOverflow = VerticalWrapMode.Overflow;
        RectTransform labelRect = statLabel.rectTransform;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = new Vector2(0.39f, 1f);
        labelRect.pivot = new Vector2(0f, 0.5f);
        labelRect.offsetMin = Vector2.zero;
        labelRect.offsetMax = new Vector2(-8f, 0f);

        GameObject gauge = new("Gauge", typeof(RectTransform));
        gauge.transform.SetParent(row.transform, false);
        RectTransform gaugeRect = gauge.GetComponent<RectTransform>();
        gaugeRect.anchorMin = new Vector2(0.5f, 0.5f);
        gaugeRect.anchorMax = new Vector2(0.5f, 0.5f);
        gaugeRect.pivot = new Vector2(0.5f, 0.5f);
        gaugeRect.anchoredPosition = new Vector2(64f, 0f);
        gaugeRect.sizeDelta = new Vector2(160f, 28f);

        int connectedSegments = enabled
            ? Mathf.Clamp(value - 1, 0, 2)
            : 0;
        for (int segment = 0; segment < connectedSegments; segment++)
        {
            GameObject track = CreatePanel(
                $"Track_{segment + 1}",
                gauge.transform,
                new Color(
                    theme.r * 0.65f,
                    theme.g * 0.65f,
                    theme.b * 0.65f,
                    0.95f));
            RectTransform trackRect = track.GetComponent<RectTransform>();
            trackRect.anchorMin = new Vector2(0.5f, 0.5f);
            trackRect.anchorMax = new Vector2(0.5f, 0.5f);
            trackRect.pivot = new Vector2(0.5f, 0.5f);
            trackRect.anchoredPosition =
                new Vector2(-32f + segment * 64f, 0f);
            trackRect.sizeDelta = new Vector2(64f, 2f);
            track.GetComponent<Image>().raycastTarget = false;
        }

        for (int index = 0; index < 3; index++)
        {
            bool filled = index < value;
            Color cellColor = filled && enabled
                ? new Color(theme.r, theme.g, theme.b, 0.86f)
                : new Color(0.2f, 0.2f, 0.2f, 1f);
            GameObject cell = CreatePanel(
                $"Cell_{index + 1}",
                gauge.transform,
                cellColor);
            RectTransform cellRect = cell.GetComponent<RectTransform>();
            cellRect.anchorMin = new Vector2(0.5f, 0.5f);
            cellRect.anchorMax = new Vector2(0.5f, 0.5f);
            cellRect.pivot = new Vector2(0.5f, 0.5f);
            cellRect.anchoredPosition =
                new Vector2(-64f + index * 64f, 0f);
            cellRect.sizeDelta = new Vector2(20f, 20f);
            cellRect.localRotation = Quaternion.Euler(0f, 0f, 45f);
            cell.GetComponent<Image>().raycastTarget = false;

            GameObject bevel = CreatePanel(
                "Bevel",
                cell.transform,
                new Color(0.025f, 0.025f, 0.028f, 1f));
            RectTransform bevelRect = bevel.GetComponent<RectTransform>();
            Stretch(bevelRect);
            bevelRect.offsetMin = new Vector2(2f, 2f);
            bevelRect.offsetMax = new Vector2(-2f, -2f);
            bevel.GetComponent<Image>().raycastTarget = false;

            if (!filled || !enabled)
                continue;

            GameObject fill = CreatePanel(
                "Fill",
                bevel.transform,
                Color.Lerp(
                    new Color(theme.r, theme.g, theme.b, 0.94f),
                    Color.white,
                    0.1f));
            RectTransform fillRect = fill.GetComponent<RectTransform>();
            Stretch(fillRect);
            fillRect.offsetMin = new Vector2(2f, 2f);
            fillRect.offsetMax = new Vector2(-2f, -2f);
            fill.GetComponent<Image>().raycastTarget = false;

            GameObject highlight = CreatePanel(
                "Highlight",
                fill.transform,
                new Color(1f, 1f, 1f, 0.72f));
            RectTransform highlightRect =
                highlight.GetComponent<RectTransform>();
            highlightRect.anchorMin = new Vector2(0.5f, 0.5f);
            highlightRect.anchorMax = new Vector2(0.5f, 0.5f);
            highlightRect.pivot = new Vector2(0.5f, 0.5f);
            highlightRect.anchoredPosition = new Vector2(-2.5f, 2.5f);
            highlightRect.sizeDelta = new Vector2(4f, 4f);
            highlight.GetComponent<Image>().raycastTarget = false;
        }
    }

    static void BindPointerSelection(GameObject card, Button button)
    {
        EventTrigger trigger = card.AddComponent<EventTrigger>();
        EventTrigger.Entry entry = new()
        {
            eventID = EventTriggerType.PointerEnter,
        };
        entry.callback.AddListener(
            _ =>
            {
                if (button.interactable && EventSystem.current != null)
                    EventSystem.current.SetSelectedGameObject(card);
            });
        trigger.triggers.Add(entry);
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

    static RawImage CreateRawImage(
        string objectName,
        Transform parent,
        Texture texture,
        Color color)
    {
        GameObject imageObject = new(
            objectName,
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
            return new Color(0.006f, 0.006f, 0.006f, 1f);

        Color theme = definition.ThemeColor;
        return Color.Lerp(
            new Color(0.055f, 0.065f, 0.085f, 1f),
            new Color(theme.r, theme.g, theme.b, 1f),
            0.13f);
    }

    void SelectFirstAvailableCard()
    {
        if (EventSystem.current == null)
            return;

        for (int index = 0; index < characterButtons.Count; index++)
        {
            Button button = characterButtons[index];
            if (button == null || !button.interactable)
                continue;

            EventSystem.current.SetSelectedGameObject(button.gameObject);
            return;
        }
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
