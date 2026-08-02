using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
[DefaultExecutionOrder(-650)]
public sealed class CombatHud : MonoBehaviour
{
    const int ReferenceWidth = 1920;
    const int ReferenceHeight = 1080;
    const int CategoryCount = 6;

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
    [SerializeField] Sprite qAugmentIcon;
    [SerializeField] Sprite eAugmentIcon;
    [SerializeField] Sprite qSkillIcon;
    [SerializeField] Sprite eSkillIcon;

    GameObject hudRoot;
    PlayerHealth playerHealth;
    WebGLTestPlayerController playerController;
    PlacedEnemyManager activeEnemyManager;
    Font uiFont;
    bool subscribed;
    int lastStageCount = -1;
    int lastEnemyCount = -1;
    int lastLootCount = -1;

    RectTransform healthFillRect;
    Text healthValue;
    Text stageValue;
    Text enemyValue;
    SkillView qSkill;
    SkillView eSkill;
    readonly Dictionary<AugmentCategory, StackView> stackViews = new();

    public bool IsVisible => hudRoot != null && hudRoot.activeSelf;
    public float DisplayedHealthNormalized { get; private set; }
    public int DisplayedEnemyCount { get; private set; }
    public int DisplayedLootCount { get; private set; }
    public int DisplayedStage { get; private set; }
    public float DisplayedQCooldownNormalized =>
        qSkill != null ? qSkill.DisplayedCooldown : 0f;
    public float DisplayedECooldownNormalized =>
        eSkill != null ? eSkill.DisplayedCooldown : 0f;
    public string DisplayedQCooldownText =>
        qSkill != null ? qSkill.Timer.text : string.Empty;
    public string DisplayedECooldownText =>
        eSkill != null ? eSkill.Timer.text : string.Empty;

    sealed class SkillView
    {
        public RectTransform CooldownFill;
        public Image Icon;
        public Text Timer;
        public Text Key;
        public float DisplayedCooldown;
        public bool HasState;
        public bool LastReady;
        public int LastTenths = int.MinValue;
    }

    sealed class StackView
    {
        public Image Background;
        public Text Value;
        public Color CategoryColor;
    }

    void Awake()
    {
        ResolveDependencies();
        BuildUi();
        RefreshAll();
    }

    void OnEnable()
    {
        ResolveDependencies();
        Subscribe();
        RefreshAll();
    }

    void OnDisable()
    {
        Unsubscribe();
    }

    void Update()
    {
        ResolveDependencies();

        bool shouldShow = flow != null && flow.State == GameState.Battle;
        if (hudRoot != null && hudRoot.activeSelf != shouldShow)
            hudRoot.SetActive(shouldShow);
        if (!shouldShow)
            return;

        RefreshCooldowns();
        RefreshStageAndEnemies();
    }

    void ResolveDependencies()
    {
        if (flow == null)
            flow = FindFirstObjectByType<GameFlowController>();
        if (runState == null)
            runState = GetComponent<AugmentRunState>() ??
                FindFirstObjectByType<AugmentRunState>();
        if (playerController == null)
            playerController = FindFirstObjectByType<WebGLTestPlayerController>();

        PlayerHealth nextHealth = playerController != null
            ? playerController.GetComponent<PlayerHealth>()
            : FindFirstObjectByType<PlayerHealth>();
        if (nextHealth != playerHealth)
        {
            if (subscribed && playerHealth != null)
                playerHealth.HealthChanged -= OnHealthChanged;
            playerHealth = nextHealth;
            if (subscribed && playerHealth != null)
                playerHealth.HealthChanged += OnHealthChanged;
            RefreshHealth();
        }
    }

    void Subscribe()
    {
        if (subscribed)
            return;

        subscribed = true;
        if (flow != null)
        {
            flow.StateChanged += OnFlowStateChanged;
            flow.StageStarted += OnStageStarted;
        }
        if (runState != null)
        {
            runState.StackChanged += OnStackChanged;
            runState.RunReset += RefreshStacks;
        }
        if (playerHealth != null)
            playerHealth.HealthChanged += OnHealthChanged;
    }

    void Unsubscribe()
    {
        if (!subscribed)
            return;

        if (flow != null)
        {
            flow.StateChanged -= OnFlowStateChanged;
            flow.StageStarted -= OnStageStarted;
        }
        if (runState != null)
        {
            runState.StackChanged -= OnStackChanged;
            runState.RunReset -= RefreshStacks;
        }
        if (playerHealth != null)
            playerHealth.HealthChanged -= OnHealthChanged;
        subscribed = false;
    }

    void OnFlowStateChanged(GameState state)
    {
        if (hudRoot != null)
            hudRoot.SetActive(state == GameState.Battle);
        RefreshAll();
    }

    void OnHealthChanged(float _, float __)
    {
        RefreshHealth();
    }

    void OnStageStarted(int _)
    {
        activeEnemyManager = null;
        lastEnemyCount = -1;
        lastLootCount = -1;
        RefreshStageAndEnemies();
    }

    void OnStackChanged(AugmentDefinition _, int __)
    {
        RefreshStacks();
    }

    void RefreshAll()
    {
        if (hudRoot == null)
            return;

        hudRoot.SetActive(flow != null && flow.State == GameState.Battle);
        RefreshHealth();
        RefreshCooldowns();
        RefreshStageAndEnemies();
        RefreshStacks();
    }

    void RefreshHealth()
    {
        float current = playerHealth != null ? playerHealth.Current : 0f;
        float maximum = playerHealth != null ? playerHealth.Max : 0f;
        DisplayedHealthNormalized = maximum > 0f
            ? Mathf.Clamp01(current / maximum)
            : 0f;

        if (healthFillRect != null)
        {
            healthFillRect.anchorMax =
                new Vector2(DisplayedHealthNormalized, 1f);
        }
        if (healthValue != null)
        {
            healthValue.text =
                $"{Mathf.CeilToInt(current)} / {Mathf.CeilToInt(maximum)}";
        }
    }

    void RefreshCooldowns()
    {
        if (playerController == null)
            return;

        SetSkill(
            qSkill,
            playerController.QCooldownRemaining,
            playerController.QCooldownNormalized,
            playerController.IsQReady);
        SetSkill(
            eSkill,
            playerController.ECooldownRemaining,
            playerController.ECooldownNormalized,
            playerController.IsEReady);
    }

    static void SetSkill(
        SkillView view,
        float remaining,
        float normalized,
        bool ready)
    {
        if (view == null)
            return;

        view.DisplayedCooldown = ready ? 0f : normalized;
        view.CooldownFill.anchorMax =
            new Vector2(1f, view.DisplayedCooldown);
        int tenths = ready
            ? -1
            : Mathf.CeilToInt(Mathf.Max(0f, remaining) * 10f);
        if (tenths != view.LastTenths)
        {
            view.Timer.text = ready
                ? "READY"
                : (tenths / 10f).ToString("0.0");
            view.LastTenths = tenths;
        }

        if (!view.HasState || ready != view.LastReady)
        {
            view.Timer.color = ready
                ? new Color(0.92f, 0.86f, 0.68f)
                : Color.white;
            view.Key.color = ready
                ? Color.white
                : new Color(0.62f, 0.62f, 0.66f);
            view.Icon.color = ready
                ? Color.white
                : new Color(0.48f, 0.48f, 0.52f);
            view.HasState = true;
            view.LastReady = ready;
        }
    }

    void RefreshStageAndEnemies()
    {
        int stage = flow != null ? flow.CurrentStage : 0;
        int stageCount = flow != null ? flow.StageCount : 0;
        if (stageValue != null &&
            (stage != DisplayedStage || stageCount != lastStageCount))
        {
            stageValue.text = $"STAGE {stage} / {stageCount}";
        }
        DisplayedStage = stage;
        lastStageCount = stageCount;

        if (activeEnemyManager == null || !activeEnemyManager.isActiveAndEnabled)
            activeEnemyManager = FindActiveEnemyManager();
        int enemyCount = activeEnemyManager != null
            ? activeEnemyManager.AliveCount
            : 0;
        int lootCount = activeEnemyManager != null
            ? activeEnemyManager.RemainingLootCount
            : 0;
        if (enemyValue != null &&
            (enemyCount != lastEnemyCount || lootCount != lastLootCount))
        {
            enemyValue.text =
                $"ENEMIES  {enemyCount}     LOOT  {lootCount}";
        }
        DisplayedEnemyCount = enemyCount;
        DisplayedLootCount = lootCount;
        lastEnemyCount = enemyCount;
        lastLootCount = lootCount;
    }

    static PlacedEnemyManager FindActiveEnemyManager()
    {
        PlacedEnemyManager[] managers =
            FindObjectsByType<PlacedEnemyManager>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
        foreach (PlacedEnemyManager manager in managers)
        {
            if (manager != null && manager.isActiveAndEnabled)
                return manager;
        }
        return null;
    }

    void RefreshStacks()
    {
        foreach (AugmentCategory category in Categories)
        {
            if (!stackViews.TryGetValue(category, out StackView view))
                continue;

            int count = runState != null ? runState.GetStack(category) : 0;
            view.Value.text = $"{GetStackLabel(category)}  x{count}";
            view.Value.color = count > 0
                ? Color.white
                : new Color(0.48f, 0.48f, 0.5f);
            view.Background.color = count > 0
                ? Color.Lerp(new Color(0.035f, 0.03f, 0.035f, 0.94f),
                    view.CategoryColor, 0.18f)
                : new Color(0.025f, 0.022f, 0.026f, 0.8f);
        }
    }

    static string GetStackLabel(AugmentCategory category)
    {
        return category switch
        {
            AugmentCategory.Vitality => "HP",
            AugmentCategory.Damage => "DMG",
            AugmentCategory.Agility => "AGI",
            AugmentCategory.SkillCooldown => "CDR",
            AugmentCategory.QSkill => "Q",
            AugmentCategory.ESkill => "E",
            _ => "+",
        };
    }

    void BuildUi()
    {
        if (hudRoot != null)
            return;

        uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        GameObject canvasObject = new(
            "CombatHudCanvas",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);

        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 20000;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution =
            new Vector2(ReferenceWidth, ReferenceHeight);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        hudRoot = CreatePanel(
            "CombatHudRoot",
            canvasObject.transform,
            Color.clear);
        Stretch(hudRoot.GetComponent<RectTransform>());
        hudRoot.GetComponent<Image>().raycastTarget = false;

        BuildHealth();
        BuildStage();
        BuildStacks();
        BuildSkills();
    }

    void BuildHealth()
    {
        GameObject panel = CreateFramedPanel(
            "HealthPanel",
            hudRoot.transform,
            new Color(0.025f, 0.02f, 0.025f, 0.9f));
        Place(panel.GetComponent<RectTransform>(),
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(0f, 1f), new Vector2(36f, -32f),
            new Vector2(500f, 90f));
        AddOutline(panel, new Color(0.38f, 0.28f, 0.24f, 0.9f), 2f);

        CreateText(
            "Label", panel.transform, "VITALITY",
            18, FontStyle.Bold, TextAnchor.MiddleLeft,
            new Color(0.78f, 0.68f, 0.58f),
            new Vector2(22f, -10f), new Vector2(260f, 26f),
            new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
        healthValue = CreateText(
            "Value", panel.transform, "100 / 100",
            18, FontStyle.Bold, TextAnchor.MiddleRight,
            Color.white,
            new Vector2(-22f, -10f), new Vector2(210f, 26f),
            new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f));

        GameObject track = CreatePanel(
            "Track", panel.transform,
            new Color(0.08f, 0.045f, 0.05f, 1f));
        Place(track.GetComponent<RectTransform>(),
            new Vector2(0f, 0f), new Vector2(1f, 0f),
            new Vector2(0.5f, 0f), new Vector2(0f, 14f),
            new Vector2(-44f, 26f));

        GameObject fill = CreatePanel(
            "Fill", track.transform,
            new Color(0.64f, 0.12f, 0.12f, 1f));
        Stretch(fill.GetComponent<RectTransform>());
        healthFillRect = fill.GetComponent<RectTransform>();
    }

    void BuildStage()
    {
        GameObject panel = CreateFramedPanel(
            "StagePanel", hudRoot.transform,
            new Color(0.025f, 0.02f, 0.025f, 0.9f));
        Place(panel.GetComponent<RectTransform>(),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f), new Vector2(0f, -28f),
            new Vector2(360f, 88f));
        AddOutline(panel, new Color(0.42f, 0.34f, 0.22f, 0.9f), 2f);

        stageValue = CreateText(
            "Stage", panel.transform, "STAGE 1 / 3",
            24, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.92f, 0.82f, 0.58f),
            new Vector2(0f, -10f), new Vector2(330f, 34f),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f));
        enemyValue = CreateText(
            "Enemies", panel.transform, "ENEMIES  0     LOOT  0",
            17, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.82f, 0.78f, 0.74f),
            new Vector2(0f, 15f), new Vector2(330f, 28f),
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f));
    }

    void BuildStacks()
    {
        GameObject panel = CreateFramedPanel(
            "AugmentStacks", hudRoot.transform,
            new Color(0.02f, 0.018f, 0.022f, 0.88f));
        Place(panel.GetComponent<RectTransform>(),
            new Vector2(1f, 1f), new Vector2(1f, 1f),
            new Vector2(1f, 1f), new Vector2(-36f, -32f),
            new Vector2(438f, 142f));
        AddOutline(panel, new Color(0.32f, 0.27f, 0.3f, 0.9f), 2f);

        for (int index = 0; index < CategoryCount; index++)
        {
            AugmentCategory category = Categories[index];
            int column = index % 3;
            int row = index / 3;
            GameObject badge = CreatePanel(
                category + "Stack",
                panel.transform,
                new Color(0.03f, 0.026f, 0.032f, 0.92f));
            RectTransform rect = badge.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition =
                new Vector2(14f + column * 138f, -14f - row * 58f);
            rect.sizeDelta = new Vector2(126f, 46f);

            Color categoryColor = GetCategoryColor(category);
            AddOutline(badge, new Color(
                categoryColor.r,
                categoryColor.g,
                categoryColor.b,
                0.75f), 1f);
            Image icon = CreateIcon(
                "Icon", badge.transform, GetAugmentIcon(category),
                new Vector2(8f, 0f), new Vector2(38f, 38f),
                new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(0f, 0.5f));
            Text value = CreateText(
                "Value", badge.transform, GetStackLabel(category) + "  x0",
                15, FontStyle.Bold, TextAnchor.MiddleCenter,
                Color.white,
                new Vector2(23f, 0f), new Vector2(-46f, 0f),
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));

            stackViews[category] = new StackView
            {
                Background = badge.GetComponent<Image>(),
                Value = value,
                CategoryColor = categoryColor,
            };
        }
    }

    void BuildSkills()
    {
        qSkill = BuildSkill(
            "QSkill", "Q", "DOMINION",
            new Color(0.42f, 0.16f, 0.64f, 1f), qSkillIcon, -82f);
        eSkill = BuildSkill(
            "ESkill", "E", "GROUND SLASH",
            new Color(0.78f, 0.42f, 0.08f, 1f), eSkillIcon, 82f);
    }

    SkillView BuildSkill(
        string name,
        string key,
        string caption,
        Color accent,
        Sprite iconSprite,
        float x)
    {
        GameObject panel = CreateFramedPanel(
            name, hudRoot.transform,
            new Color(0.022f, 0.019f, 0.024f, 0.94f));
        Place(panel.GetComponent<RectTransform>(),
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0.5f, 0f), new Vector2(x, 26f),
            new Vector2(156f, 146f));
        AddOutline(panel, accent, 2f);

        Image icon = CreateIcon(
            "Icon", panel.transform, iconSprite,
            new Vector2(0f, -10f), new Vector2(78f, 78f),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f));

        GameObject cooldown = CreatePanel(
            "Cooldown", panel.transform,
            new Color(0.01f, 0.008f, 0.012f, 0.74f));
        RectTransform cooldownRect = cooldown.GetComponent<RectTransform>();
        Stretch(cooldownRect);
        cooldownRect.anchorMax = new Vector2(1f, 0f);

        Text keyText = CreateText(
            "Key", panel.transform, key,
            22, FontStyle.Bold, TextAnchor.MiddleCenter,
            Color.white,
            new Vector2(12f, -10f), new Vector2(30f, 30f),
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(0f, 1f));
        Text timer = CreateText(
            "Timer", panel.transform, "READY",
            16, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.92f, 0.86f, 0.68f),
            new Vector2(0f, 34f), new Vector2(130f, 24f),
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0.5f, 0f));
        CreateText(
            "Caption", panel.transform, caption,
            11, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.72f, 0.68f, 0.66f),
            new Vector2(0f, 10f), new Vector2(136f, 20f),
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0.5f, 0f));

        return new SkillView
        {
            CooldownFill = cooldownRect,
            Icon = icon,
            Timer = timer,
            Key = keyText,
        };
    }

    Sprite GetAugmentIcon(AugmentCategory category)
    {
        return category switch
        {
            AugmentCategory.Vitality => vitalityIcon,
            AugmentCategory.Damage => damageIcon,
            AugmentCategory.Agility => agilityIcon,
            AugmentCategory.SkillCooldown => cooldownIcon,
            AugmentCategory.QSkill => qAugmentIcon,
            AugmentCategory.ESkill => eAugmentIcon,
            _ => null,
        };
    }

    static Color GetCategoryColor(AugmentCategory category)
    {
        return category switch
        {
            AugmentCategory.Vitality => new Color(0.24f, 0.72f, 0.38f, 1f),
            AugmentCategory.Damage => new Color(0.86f, 0.18f, 0.16f, 1f),
            AugmentCategory.Agility => new Color(0.92f, 0.72f, 0.18f, 1f),
            AugmentCategory.SkillCooldown => new Color(0.20f, 0.50f, 0.92f, 1f),
            AugmentCategory.QSkill => new Color(0.62f, 0.28f, 0.86f, 1f),
            AugmentCategory.ESkill => new Color(0.95f, 0.62f, 0.12f, 1f),
            _ => Color.white,
        };
    }

    GameObject CreatePanel(string name, Transform parent, Color color)
    {
        GameObject panel = new(name, typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(parent, false);
        Image image = panel.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return panel;
    }

    GameObject CreateFramedPanel(
        string name,
        Transform parent,
        Color fallbackColor)
    {
        GameObject panel = CreatePanel(
            name,
            parent,
            panelFrame != null ? Color.white : fallbackColor);
        if (panelFrame != null)
        {
            Image image = panel.GetComponent<Image>();
            image.sprite = panelFrame;
            image.type = Image.Type.Sliced;
        }
        return panel;
    }

    Image CreateIcon(
        string name,
        Transform parent,
        Sprite sprite,
        Vector2 anchoredPosition,
        Vector2 size,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 pivot)
    {
        GameObject iconObject =
            new(name, typeof(RectTransform), typeof(Image));
        iconObject.transform.SetParent(parent, false);
        Image icon = iconObject.GetComponent<Image>();
        icon.sprite = sprite;
        icon.preserveAspect = true;
        icon.raycastTarget = false;
        Place(icon.rectTransform, anchorMin, anchorMax, pivot,
            anchoredPosition, size);
        return icon;
    }

    Text CreateText(
        string name,
        Transform parent,
        string value,
        int fontSize,
        FontStyle fontStyle,
        TextAnchor alignment,
        Color color,
        Vector2 anchoredPosition,
        Vector2 size,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 pivot)
    {
        GameObject textObject = new(name, typeof(RectTransform), typeof(Text));
        textObject.transform.SetParent(parent, false);
        Text text = textObject.GetComponent<Text>();
        text.font = uiFont;
        text.text = value;
        text.fontSize = fontSize;
        text.fontStyle = fontStyle;
        text.alignment = alignment;
        text.color = color;
        text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        Place(text.rectTransform, anchorMin, anchorMax, pivot,
            anchoredPosition, size);
        return text;
    }

    static void AddOutline(GameObject target, Color color, float distance)
    {
        Outline outline = target.AddComponent<Outline>();
        outline.effectColor = color;
        outline.effectDistance = new Vector2(distance, -distance);
        outline.useGraphicAlpha = true;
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
