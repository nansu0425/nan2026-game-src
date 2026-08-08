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

    [Header("Preview")]
    [SerializeField] bool showWithoutGameFlowForBossTest;

    [Header("Boss health bar reveal")]
    [Tooltip("보스 등장 시 체력바가 떠오르는 시간(초).")]
    [SerializeField, Min(0f)] float bossHealthFadeInSeconds = 0.6f;

    [Tooltip("보스 사망 후 체력바가 걷히는 시간(초).")]
    [SerializeField, Min(0f)] float bossHealthFadeOutSeconds = 1f;

    [Tooltip("보스가 죽은 뒤 이 시간 동안은 체력바를 그대로 둔다 — 0% 가 찍히는 " +
             "순간을 보여 준 다음 사라져야 처치가 읽힌다.")]
    [SerializeField, Min(0f)] float bossHealthDeathHoldSeconds = 0.7f;

    [Header("Boss status line")]
    [Tooltip("카운터 창이 열린 동안 보스 체력바 아래에 띄우는 안내 문구.")]
    [SerializeField]
    string counterHintMessage =
        "보스가 큰 공격을 준비합니다! Q 스킬로 카운터 치세요!";

    [Tooltip("카운터 창이 아닐 때 상시 띄우는 문구. 이것이 있어야 플레이어가 " +
             "Q 를 눌러 놓고 '왜 안 먹히지' 하지 않는다.")]
    [SerializeField]
    string crowdControlImmuneMessage = "군중 제어 면역";

    [SerializeField, Min(0f)] float counterHintFadeInSeconds = 0.2f;
    [SerializeField, Min(0f)] float counterHintFadeOutSeconds = 0.35f;

    /// <summary>지금 눌러야 한다는 신호라 눈에 띄는 금색.</summary>
    static readonly Color CounterHintColor = new(1f, 0.86f, 0.42f);

    /// <summary>상시 상태 정보라 한 단계 물러난 색을 쓴다.</summary>
    static readonly Color ImmuneHintColor = new(0.62f, 0.67f, 0.74f);

    [Tooltip("상태 줄의 세로 위치. 체력바 아래쪽 기준이며 음수가 아래다. " +
             "두 문구가 같은 자리를 쓰므로 전환할 때 줄이 움직이지 않는다.")]
    [SerializeField] float hintYOffset = 25f;

    [Header("Damage trail")]
    [Tooltip("피격 직후 잔상이 그대로 멈춰 있는 시간(초). 이 정지가 있어야 " +
             "'방금 이만큼 깎였다'가 눈에 남는다. 플레이어·보스 공통.")]
    [SerializeField, Min(0f)] float damageTrailHoldSeconds = 0.28f;

    [Tooltip("잔상이 실제 체력을 따라 내려가는 속도(체력 비율/초).")]
    [SerializeField, Min(0.01f)] float damageTrailSpeed = 0.42f;

    [Header("Artwork")]
    [Tooltip("캐릭터별 액션·증강 아이콘. CharacterDefinition 에 두면 타이틀 씬이 " +
             "전투 아이콘까지 첫 로딩에 지고 간다")]
    [SerializeField] CharacterCombatIcons combatIcons;
    [SerializeField] Sprite panelFrame;
    [SerializeField] Sprite vitalityIcon;
    [SerializeField] Sprite damageIcon;
    [SerializeField] Sprite agilityIcon;
    [SerializeField] Sprite cooldownIcon;
    [SerializeField] Sprite qAugmentIcon;
    [SerializeField] Sprite eAugmentIcon;
    [SerializeField] Sprite qSkillIcon;
    [SerializeField] Sprite eSkillIcon;
    [SerializeField] Sprite lightAttackIcon;
    [SerializeField] Sprite heavyAttackIcon;

    GameObject hudRoot;
    PlayerHealth playerHealth;
    PlayerHealthPotionInventory potionInventory;
    WebGLTestPlayerController playerController;
    PlayerCharacterHost characterHost;
    SevarogBossController activeBoss;
    EnemyHealth bossHealth;
    MonkElementSelection monkElementSelection;
    PlacedEnemyManager activeEnemyManager;
    Font uiFont;
    bool subscribed;
    int lastStageCount = -1;
    int lastEnemyCount = -1;
    int lastLootCount = -1;

    RectTransform healthFillRect;
    RectTransform healthLagRect;
    float displayedHealthLag = -1f;
    float healthLagDelay;
    GameObject bossHealthRoot;
    CanvasGroup bossHealthGroup;
    Image bossHealthLag;
    Image bossHealthFill;
    Material bossHealthLagMaterial;
    Text bossHealthPercent;
    float displayedBossHealthLag = -1f;
    float bossHealthLagDelay;

    /// <summary>체력바가 지금 떠 있어야 하는가. 알파는 이 값을 향해 흐른다.</summary>
    bool bossHealthShown;
    float bossHealthAlpha;
    float bossHealthDeathHold;

    GameObject counterHintRoot;
    CanvasGroup counterHintGroup;
    Text counterHintLabel;
    float counterHintAlpha;
    float counterHintAge;

    /// <summary>지금 화면에 떠 있는 문구. 바뀌면 걷어낸 뒤 새 문구로 떠오른다.</summary>
    string shownHintMessage;

    Text healthValue;
    Text potionCount;
    Text potionHealingInfo;
    Text potionHealingAmount;
    readonly List<Image> potionChargePips = new();
    readonly List<Image> potionChargeCores = new();
    readonly List<Image> potionChargeHighlights = new();
    Text stageValue;
    Text enemyValue;
    SkillView qSkill;
    SkillView eSkill;
    SkillView lightAttack;
    SkillView heavyAttack;
    readonly Dictionary<AugmentCategory, StackView> stackViews = new();

    public bool IsVisible => hudRoot != null && hudRoot.activeSelf;
    public float DisplayedBossHealthNormalized { get; private set; }

    public float DisplayedHealthNormalized { get; private set; }
    public int DisplayedPotionCount { get; private set; }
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
        public Image CooldownFill;
        public Image Icon;
        public Text Placeholder;
        public Text Timer;
        public Text Key;
        public float DisplayedCooldown;
        public bool HasState;
        public bool LastReady;
        public int LastTenths = int.MinValue;
    }

    sealed class StackView
    {
        public SegmentedStackGauge Gauge;
        public Image Icon;
        public Text Placeholder;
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
        BuildUi();
        Subscribe();
        RefreshAll();
    }

    void OnDisable()
    {
        Unsubscribe();
    }

    void OnDestroy()
    {
        if (bossHealthLagMaterial != null)
            Destroy(bossHealthLagMaterial);
    }

void Update()
    {
        RemoveStaleRuntimeCanvases();
        ResolveDependencies();

        bool shouldShow = ShouldShowHud();
        if (hudRoot != null && hudRoot.activeSelf != shouldShow)
            hudRoot.SetActive(shouldShow);
        if (!shouldShow)
            return;

        RefreshBossHealthVisibility();
        UpdateBossHealthFade();
        UpdateCounterHint();
        RefreshCooldowns();
        RefreshHealthLag();
        RefreshBossHealthLag();
        RefreshStageAndEnemies();
    }

bool ShouldShowHud()
    {
        if (flow != null && flow.State == GameState.Battle)
            return true;

        return showWithoutGameFlowForBossTest &&
            activeBoss != null &&
            activeBoss.gameObject.activeInHierarchy;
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
        if (characterHost == null && playerController != null)
            characterHost = playerController.GetComponent<PlayerCharacterHost>();
        ResolveMonkElementSelection();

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

        PlayerHealthPotionInventory nextPotionInventory = playerController != null
            ? playerController.GetComponent<PlayerHealthPotionInventory>()
            : FindFirstObjectByType<PlayerHealthPotionInventory>();
        if (nextPotionInventory != potionInventory)
        {
            if (subscribed && potionInventory != null)
                potionInventory.ChargesChanged -= OnPotionChargesChanged;
            potionInventory = nextPotionInventory;
            if (subscribed && potionInventory != null)
                potionInventory.ChargesChanged += OnPotionChargesChanged;
            RefreshPotion();
        }

        SevarogBossController nextBoss =
            FindFirstObjectByType<SevarogBossController>();
        EnemyHealth nextBossHealth = nextBoss != null
            ? nextBoss.Health
            : null;
        if (nextBoss != activeBoss || nextBossHealth != bossHealth)
        {
            if (subscribed && bossHealth != null)
                bossHealth.HealthChanged -= OnBossHealthChanged;
            activeBoss = nextBoss;
            bossHealth = nextBossHealth;
            displayedBossHealthLag = -1f;
            bossHealthLagDelay = 0f;
            if (subscribed && bossHealth != null)
                bossHealth.HealthChanged += OnBossHealthChanged;
            RefreshBossHealth();
        }
    }

    void ResolveMonkElementSelection()
    {
        CharacterDefinition character = characterHost != null
            ? characterHost.ActiveCharacter
            : null;
        MonkElementSelection nextSelection =
            character != null &&
            character.Id == PlayerCharacterId.Monk &&
            characterHost.ActiveVisual != null
                ? characterHost.ActiveVisual.GetComponentInChildren<
                    MonkElementSelection>(true)
                : null;
        if (nextSelection == monkElementSelection)
            return;

        if (subscribed && monkElementSelection != null)
            monkElementSelection.ElementChanged -= OnMonkElementChanged;
        monkElementSelection = nextSelection;
        if (subscribed && monkElementSelection != null)
            monkElementSelection.ElementChanged += OnMonkElementChanged;

        RefreshESkillArtwork();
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
        if (potionInventory != null)
            potionInventory.ChargesChanged += OnPotionChargesChanged;
        if (bossHealth != null)
            bossHealth.HealthChanged += OnBossHealthChanged;
        if (characterHost != null)
            characterHost.CharacterSelected += OnCharacterSelected;
        if (monkElementSelection != null)
            monkElementSelection.ElementChanged += OnMonkElementChanged;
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
        if (potionInventory != null)
            potionInventory.ChargesChanged -= OnPotionChargesChanged;
        if (bossHealth != null)
            bossHealth.HealthChanged -= OnBossHealthChanged;
        if (characterHost != null)
            characterHost.CharacterSelected -= OnCharacterSelected;
        if (monkElementSelection != null)
            monkElementSelection.ElementChanged -= OnMonkElementChanged;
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
        RefreshPotion();
    }

void OnBossHealthChanged(float _, float __)
    {
        RefreshBossHealth();
    }


    void OnPotionChargesChanged(int _, int __)
    {
        RefreshPotion();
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

    void OnCharacterSelected(CharacterDefinition _)
    {
        ResolveMonkElementSelection();
        RefreshCharacterArtwork();
        RefreshStacks();
    }

    void OnMonkElementChanged(MonkElement _, MonkElement __)
    {
        RefreshESkillArtwork();
    }

    void RefreshAll()
    {
        if (hudRoot == null)
            return;

        hudRoot.SetActive(ShouldShowHud());
        RefreshHealth();
        RefreshBossHealth();
        RefreshPotion();
        RefreshCharacterArtwork();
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
        if (healthLagRect != null &&
            (displayedHealthLag < 0f ||
             DisplayedHealthNormalized >= displayedHealthLag))
        {
            displayedHealthLag = DisplayedHealthNormalized;
            healthLagRect.anchorMax =
                new Vector2(displayedHealthLag, 1f);
        }
        else if (DisplayedHealthNormalized < displayedHealthLag)
        {
            healthLagDelay = damageTrailHoldSeconds;
        }
        if (healthValue != null)
        {
            healthValue.text =
                $"{Mathf.CeilToInt(current)} / {Mathf.CeilToInt(maximum)}";
        }
    }

void RefreshBossHealth()
    {
        float current = bossHealth != null ? bossHealth.Current : 0f;
        float maximum = bossHealth != null ? bossHealth.Max : 0f;
        DisplayedBossHealthNormalized = maximum > 0f
            ? Mathf.Clamp01(current / maximum)
            : 0f;

        if (bossHealthFill != null)
            bossHealthFill.fillAmount = DisplayedBossHealthNormalized;
        if (bossHealthLag != null &&
            (displayedBossHealthLag < 0f ||
             DisplayedBossHealthNormalized >= displayedBossHealthLag))
        {
            displayedBossHealthLag = DisplayedBossHealthNormalized;
            bossHealthLag.fillAmount = displayedBossHealthLag;
        }
        else if (DisplayedBossHealthNormalized < displayedBossHealthLag)
        {
            bossHealthLagDelay = damageTrailHoldSeconds;
        }
        if (bossHealthPercent != null)
        {
            bossHealthPercent.text =
                $"{Mathf.CeilToInt(DisplayedBossHealthNormalized * 100f)}%";
        }

        RefreshBossHealthVisibility();
    }

    /// <summary>
    /// 표시 여부만 정한다. 실제 알파는 <see cref="UpdateBossHealthFade"/> 가
    /// 프레임당 한 번 흘린다 — 체력 변경 이벤트마다 여기가 불리므로 여기서
    /// 시간을 진행시키면 한 프레임에 여러 번 흐른다.
    /// </summary>
    void RefreshBossHealthVisibility()
    {
        if (bossHealthRoot == null)
            return;

        bool alive = activeBoss != null &&
            activeBoss.gameObject.activeInHierarchy &&
            activeBoss.State != SevarogBossController.BossState.Dead &&
            (bossHealth == null || !bossHealth.IsDead);
        bool appeared = showWithoutGameFlowForBossTest ||
            (activeBoss != null &&
             activeBoss.State != SevarogBossController.BossState.Dormant);

        bossHealthShown = alive && appeared;
        if (bossHealthShown)
        {
            // 살아 있는 동안 계속 재충전해 두면, 죽는 순간의 값이 곧 대기 시간이 된다.
            bossHealthDeathHold = bossHealthDeathHoldSeconds;
        }
        else if (activeBoss == null)
        {
            // 보스가 통째로 사라졌다(씬 전환·풀 반납). 붙잡을 대상이 없으므로
            // 대기 없이 곧바로 걷는다.
            bossHealthDeathHold = 0f;
        }
    }

    void UpdateBossHealthFade()
    {
        if (bossHealthRoot == null || bossHealthGroup == null)
            return;

        // 사망 직후 잠깐 붙잡아 둔다 — 0% 가 찍힌 것을 보여 준 다음 걷는다.
        if (!bossHealthShown && bossHealthDeathHold > 0f &&
            bossHealthAlpha > 0f)
        {
            bossHealthDeathHold -= Time.unscaledDeltaTime;
            if (bossHealthDeathHold > 0f)
                return;
        }

        float duration = bossHealthShown
            ? bossHealthFadeInSeconds
            : bossHealthFadeOutSeconds;
        float target = bossHealthShown ? 1f : 0f;
        bossHealthAlpha = duration > 0f
            ? Mathf.MoveTowards(
                bossHealthAlpha, target, Time.unscaledDeltaTime / duration)
            : target;

        bool active = bossHealthAlpha > 0.001f;
        if (bossHealthRoot.activeSelf != active)
            bossHealthRoot.SetActive(active);
        if (active)
        {
            bossHealthGroup.alpha =
                Mathf.SmoothStep(0f, 1f, bossHealthAlpha);
        }
    }


    void RefreshPotion()
    {
        int current = potionInventory != null ? potionInventory.Charges : 0;
        int maximum = potionInventory != null ? potionInventory.MaximumCharges : 3;
        DisplayedPotionCount = current;

        if (potionCount != null)
            potionCount.text = $"{current} / {maximum}";
        if (potionHealingInfo != null)
        {
            float healingFraction = potionInventory != null
                ? potionInventory.HealingFraction
                : 0.35f;
            potionHealingInfo.text =
                $"최대 생명력 {Mathf.RoundToInt(healingFraction * 100f)}%";
            if (potionHealingAmount != null)
            {
                float maximumHealth = playerHealth != null
                    ? playerHealth.Max
                    : 100f;
                potionHealingAmount.text =
                    $"{Mathf.CeilToInt(maximumHealth * healingFraction)} 회복";
            }
        }

        for (int index = 0; index < potionChargePips.Count; index++)
        {
            bool filled = index < current;
            potionChargePips[index].color = filled
                ? new Color(0.44f, 0.008f, 0.02f, 0.98f)
                : new Color(0.028f, 0.018f, 0.022f, 0.72f);
            potionChargeCores[index].color = filled
                ? new Color(0.94f, 0.025f, 0.055f, 0.78f)
                : Color.clear;
            potionChargeHighlights[index].color = filled
                ? new Color(1f, 0.62f, 0.48f, 0.42f)
                : Color.clear;
        }
    }

    void RefreshHealthLag()
    {
        if (healthLagRect == null || displayedHealthLag < 0f)
            return;
        if (healthLagDelay > 0f)
        {
            healthLagDelay -= Time.unscaledDeltaTime;
            return;
        }

        displayedHealthLag = Mathf.MoveTowards(
            displayedHealthLag,
            DisplayedHealthNormalized,
            Time.unscaledDeltaTime * damageTrailSpeed);
        healthLagRect.anchorMax = new Vector2(displayedHealthLag, 1f);
    }

    void RefreshBossHealthLag()
    {
        if (bossHealthLag == null || displayedBossHealthLag < 0f)
            return;
        if (bossHealthLagDelay > 0f)
        {
            bossHealthLagDelay -= Time.unscaledDeltaTime;
            return;
        }

        displayedBossHealthLag = Mathf.MoveTowards(
            displayedBossHealthLag,
            DisplayedBossHealthNormalized,
            Time.unscaledDeltaTime * damageTrailSpeed);
        bossHealthLag.fillAmount = displayedBossHealthLag;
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
        view.CooldownFill.fillAmount = view.DisplayedCooldown;
        int tenths = ready
            ? -1
            : Mathf.CeilToInt(Mathf.Max(0f, remaining) * 10f);
        if (tenths != view.LastTenths)
        {
            view.Timer.text = ready
                ? string.Empty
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
            if (view.Placeholder != null)
            {
                view.Placeholder.color = ready
                    ? new Color(0.9f, 0.86f, 0.78f)
                    : new Color(0.48f, 0.48f, 0.52f);
            }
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
            stageValue.text = $"스테이지 {stage} / {stageCount}";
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
                $"적  {enemyCount}     |     전리품  {lootCount}";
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
            view.Gauge.SetValue(
                count,
                GetMaximumStack(category),
                view.CategoryColor);
        }
    }

    int GetMaximumStack(AugmentCategory category)
    {
        AugmentDefinition[] definitions = runState != null &&
            runState.Catalog != null
                ? runState.Catalog.Definitions
                : null;
        int maximum = 0;
        if (definitions != null)
        {
            foreach (AugmentDefinition definition in definitions)
            {
                if (definition != null &&
                    definition.Category == category &&
                    runState.IsDefinitionAvailable(definition))
                    maximum += definition.MaxStack;
            }
        }

        if (maximum > 0)
            return maximum;
        return category is AugmentCategory.QSkill or AugmentCategory.ESkill
            ? 3
            : 5;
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

        RemoveStaleRuntimeCanvases();
        uiFont = RuntimeUiFont.Get();
        GameObject canvasObject = new(
            "CombatHudCanvas",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);
        canvasObject.AddComponent<ResponsiveCanvasText>();

        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.pixelPerfect = true;
        canvas.sortingOrder = 20000;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution =
            new Vector2(ReferenceWidth, ReferenceHeight);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0f;

        hudRoot = CreatePanel(
            "CombatHudRoot",
            canvasObject.transform,
            Color.clear);
        Stretch(hudRoot.GetComponent<RectTransform>());
        hudRoot.GetComponent<Image>().raycastTarget = false;

        BuildCompactHealth();
        BuildCompactPotion();
        BuildCompactBossHealth();

        BuildCompactStage();
        BuildCompactStacks();
        BuildCompactActions();
    }

    void RemoveStaleRuntimeCanvases()
    {
        Transform activeCanvas =
            hudRoot != null ? hudRoot.transform.parent : null;
        for (int index = transform.childCount - 1; index >= 0; index--)
        {
            Transform child = transform.GetChild(index);
            if (child.name != "CombatHudCanvas" || child == activeCanvas)
                continue;

            child.gameObject.SetActive(false);
            if (Application.isPlaying)
                Destroy(child.gameObject);
            else
                DestroyImmediate(child.gameObject);
        }
    }

    void BuildCompactHealth()
    {
        GameObject root = CreatePanel(
            "HealthCluster", hudRoot.transform, Color.clear);
        ApplyHudFrame(root, "UI/CombatHud/hud-health-frame");
        Place(root.GetComponent<RectTransform>(),
            Vector2.zero, Vector2.zero, Vector2.zero,
            new Vector2(32f, 28f), new Vector2(430f, 90f));

        CreateText(
            "HealthLabel", root.transform, "생명력",
            24, FontStyle.Normal, TextAnchor.MiddleLeft,
            new Color(0.69f, 0.62f, 0.54f),
            new Vector2(66f, 48f), new Vector2(150f, 28f),
            Vector2.zero, Vector2.zero, Vector2.zero);
        healthValue = CreateText(
            "HealthValue", root.transform, "100 / 100",
            26, FontStyle.Bold, TextAnchor.MiddleRight,
            new Color(0.94f, 0.9f, 0.82f),
            new Vector2(370f, 48f), new Vector2(150f, 30f),
            Vector2.zero, Vector2.zero, new Vector2(1f, 0f));

        GameObject shadow = CreatePanel(
            "HealthShadow", root.transform,
            new Color(0f, 0f, 0f, 0.64f));
        Place(shadow.GetComponent<RectTransform>(),
            Vector2.zero, Vector2.zero, Vector2.zero,
            new Vector2(68f, 12f), new Vector2(330f, 34f));

        GameObject track = CreatePanel(
            "Track", root.transform,
            new Color(0.025f, 0.022f, 0.024f, 0.94f));
        Place(track.GetComponent<RectTransform>(),
            Vector2.zero, Vector2.zero, Vector2.zero,
            new Vector2(72f, 16f), new Vector2(320f, 26f));
        AddOutline(track, new Color(0.42f, 0.35f, 0.28f, 0.92f), 1f);

        GameObject inset = CreatePanel(
            "Inset", track.transform,
            new Color(0.07f, 0.025f, 0.03f, 1f));
        Stretch(inset.GetComponent<RectTransform>());
        inset.GetComponent<RectTransform>().offsetMin = new Vector2(4f, 4f);
        inset.GetComponent<RectTransform>().offsetMax = new Vector2(-4f, -4f);

        GameObject lag = CreatePanel(
            "DamageTrail", inset.transform,
            new Color(0.92f, 0.5f, 0.14f, 0.95f));
        Stretch(lag.GetComponent<RectTransform>());
        healthLagRect = lag.GetComponent<RectTransform>();

        GameObject fill = CreatePanel(
            "Fill", inset.transform,
            new Color(0.66f, 0.025f, 0.045f, 1f));
        Stretch(fill.GetComponent<RectTransform>());
        healthFillRect = fill.GetComponent<RectTransform>();

        GameObject highlight = CreatePanel(
            "Highlight", fill.transform,
            new Color(1f, 0.34f, 0.3f, 0.36f));
        RectTransform highlightRect = highlight.GetComponent<RectTransform>();
        highlightRect.anchorMin = new Vector2(0f, 1f);
        highlightRect.anchorMax = Vector2.one;
        highlightRect.pivot = new Vector2(0.5f, 1f);
        highlightRect.anchoredPosition = Vector2.zero;
        highlightRect.sizeDelta = new Vector2(0f, 4f);

        GameObject cap = CreatePanel(
            "HealthCap", root.transform,
            new Color(0.58f, 0.38f, 0.18f, 1f));
        Place(cap.GetComponent<RectTransform>(),
            Vector2.zero, Vector2.zero, Vector2.zero,
            new Vector2(72f, 16f), new Vector2(4f, 26f));
    }

    void BuildCompactPotion()
    {
        GameObject root = CreatePanel(
            "HealthPotionCluster", hudRoot.transform, Color.clear);
        ApplyHudFrame(root, "UI/CombatHud/hud-potion-frame");
        Place(root.GetComponent<RectTransform>(),
            Vector2.zero, Vector2.zero, Vector2.zero,
            new Vector2(32f, 128f), new Vector2(340f, 108f));

        Sprite potionIcon =
            Resources.Load<Sprite>("UI/CombatHud/health-potion-icon");
        CreateIcon(
            "PotionIcon", root.transform, potionIcon,
            new Vector2(31f, 28f), new Vector2(61f, 55f),
            Vector2.zero, Vector2.zero, Vector2.zero);

        Sprite keyPlateSprite =
            Resources.Load<Sprite>("UI/CombatHud/health-potion-keyplate");
        CreateIcon(
            "KeyPlate", root.transform, keyPlateSprite,
            new Vector2(7f, 5f), new Vector2(50f, 24f),
            Vector2.zero, Vector2.zero, Vector2.zero);

        Text key = CreateText(
            "Key", root.transform, "1",
            17, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.95f, 0.87f, 0.72f),
            new Vector2(7f, 7f), new Vector2(50f, 20f),
            Vector2.zero, Vector2.zero, Vector2.zero);

        CreateText(
            "Label", root.transform, "회복 물약",
            20, FontStyle.Normal, TextAnchor.MiddleLeft,
            new Color(0.82f, 0.75f, 0.68f),
            new Vector2(125f, 58f), new Vector2(115f, 17f),
            Vector2.zero, Vector2.zero, Vector2.zero);
        potionHealingInfo = CreateText(
            "HealingInfo", root.transform, "최대 생명력 35%",
            13, FontStyle.Normal, TextAnchor.MiddleLeft,
            new Color(0.56f, 0.51f, 0.48f),
            new Vector2(125f, 39f), new Vector2(150f, 18f),
            Vector2.zero, Vector2.zero, Vector2.zero);
        potionHealingAmount = CreateText(
            "HealingAmount", root.transform, "35 회복",
            13, FontStyle.Normal, TextAnchor.MiddleRight,
            new Color(0.66f, 0.58f, 0.52f),
            new Vector2(300f, 39f), new Vector2(50f, 18f),
            Vector2.zero, Vector2.zero, new Vector2(1f, 0f));
        potionCount = CreateText(
            "Count", root.transform, "2 / 3",
            20, FontStyle.Bold, TextAnchor.MiddleRight,
            new Color(0.95f, 0.88f, 0.8f),
            new Vector2(300f, 58f), new Vector2(40f, 17f),
            Vector2.zero, Vector2.zero, new Vector2(1f, 0f));

        potionChargePips.Clear();
        potionChargeCores.Clear();
        potionChargeHighlights.Clear();
        Sprite chargeFillSprite =
            Resources.Load<Sprite>("UI/CombatHud/health-potion-charge-fill");
        for (int index = 0; index < 3; index++)
        {
            GameObject pip = CreatePanel(
                $"Charge_{index + 1}", root.transform,
                new Color(0.028f, 0.018f, 0.022f, 0.72f));
            Image pipImage = pip.GetComponent<Image>();
            pipImage.sprite = chargeFillSprite;
            pipImage.type = Image.Type.Simple;
            Place(pip.GetComponent<RectTransform>(),
                Vector2.zero, Vector2.zero, Vector2.zero,
                new Vector2(134f + index * 58f, 26f),
                new Vector2(40f, 9f));

            GameObject core = CreatePanel(
                "Core", pip.transform, Color.clear);
            Image coreImage = core.GetComponent<Image>();
            coreImage.sprite = chargeFillSprite;
            coreImage.type = Image.Type.Simple;
            Place(core.GetComponent<RectTransform>(),
                Vector2.zero, Vector2.zero, Vector2.zero,
                new Vector2(2f, 1f), new Vector2(36f, 7f));

            GameObject highlight = CreatePanel(
                "Highlight", pip.transform, Color.clear);
            Image highlightImage = highlight.GetComponent<Image>();
            highlightImage.sprite = chargeFillSprite;
            highlightImage.type = Image.Type.Simple;
            Place(highlight.GetComponent<RectTransform>(),
                Vector2.zero, Vector2.zero, Vector2.zero,
                new Vector2(4f, 6f), new Vector2(32f, 2f));

            potionChargePips.Add(pipImage);
            potionChargeCores.Add(coreImage);
            potionChargeHighlights.Add(highlightImage);
        }
    }

    void BuildCompactStage()
    {
        GameObject panel = CreatePanel(
            "StagePlaque", hudRoot.transform,
            new Color(0.015f, 0.014f, 0.017f, 0.82f));
        ApplyHudFrame(panel, "UI/CombatHud/hud-stage-frame");
        Place(panel.GetComponent<RectTransform>(),
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(0f, 1f), new Vector2(30f, -24f),
            new Vector2(286f, 80f));

        stageValue = CreateText(
            "Stage", panel.transform, "스테이지 1 / 3",
            28, FontStyle.Bold, TextAnchor.MiddleLeft,
            new Color(0.92f, 0.8f, 0.56f),
            new Vector2(64f, -14f), new Vector2(186f, 28f),
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(0f, 1f));
        enemyValue = CreateText(
            "Enemies", panel.transform, "적  0   |   전리품  0",
            20, FontStyle.Bold, TextAnchor.MiddleLeft,
            new Color(0.7f, 0.67f, 0.63f),
            new Vector2(64f, 12f), new Vector2(186f, 22f),
            Vector2.zero, Vector2.zero, Vector2.zero);
    }

void BuildCompactBossHealth()
    {
        bossHealthRoot = CreatePanel(
            "BossHealth", hudRoot.transform, Color.clear);
        // 등장·소멸을 알파로 흘리기 위한 그룹. 자식 이미지 색을 일일이 만지지
        // 않아도 프레임·게이지·글자가 함께 흐려진다.
        bossHealthGroup = bossHealthRoot.AddComponent<CanvasGroup>();
        bossHealthGroup.alpha = 0f;
        bossHealthGroup.interactable = false;
        bossHealthGroup.blocksRaycasts = false;
        Place(bossHealthRoot.GetComponent<RectTransform>(),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f), new Vector2(0f, -14f),
            new Vector2(760f, 128f));

        Image frame = CreateIcon(
            "Frame", bossHealthRoot.transform,
            Resources.Load<Sprite>("UI/CombatHud/boss-health-frame"),
            Vector2.zero, Vector2.zero,
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
        Stretch(frame.rectTransform);
        frame.preserveAspect = false;

        bossHealthLag = CreateIcon(
            "DamageTrail", bossHealthRoot.transform,
            Resources.Load<Sprite>("UI/CombatHud/boss-health-fill"),
            Vector2.zero, Vector2.zero,
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
        Stretch(bossHealthLag.rectTransform);
        bossHealthLag.preserveAspect = false;
        bossHealthLag.type = Image.Type.Filled;
        bossHealthLag.fillMethod = Image.FillMethod.Horizontal;
        bossHealthLag.fillOrigin = (int)Image.OriginHorizontal.Left;
        bossHealthLag.fillAmount = 1f;
        // Keep the original, proven damage-trail layering and fill behavior.
        // The material only swaps the fill artwork's red paint to gold while
        // preserving its alpha, highlights, dark outline, and rounded caps.
        Shader trailShader =
            Resources.Load<Shader>("UI/BossDamageTrail");
        if (trailShader != null)
        {
            bossHealthLagMaterial = new Material(trailShader)
            {
                name = "Boss Damage Trail (Runtime)",
                hideFlags = HideFlags.HideAndDontSave,
            };
            bossHealthLag.material = bossHealthLagMaterial;
        }
        bossHealthLag.color = new Color(1f, 0.68f, 0.08f, 1f);

        bossHealthFill = CreateIcon(
            "Fill", bossHealthRoot.transform,
            Resources.Load<Sprite>("UI/CombatHud/boss-health-fill"),
            Vector2.zero, Vector2.zero,
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
        Stretch(bossHealthFill.rectTransform);
        bossHealthFill.preserveAspect = false;
        bossHealthFill.type = Image.Type.Filled;
        bossHealthFill.fillMethod = Image.FillMethod.Horizontal;
        bossHealthFill.fillOrigin = (int)Image.OriginHorizontal.Left;
        bossHealthFill.fillAmount = 1f;

        CreateText(
            "BossName", bossHealthRoot.transform, "군림한 지배자",
            24, FontStyle.Normal, TextAnchor.MiddleCenter,
            new Color(0.96f, 0.88f, 0.72f),
            new Vector2(0f, -8f), new Vector2(310f, 22f),
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f));

        bossHealthPercent = CreateText(
            "Percent", bossHealthRoot.transform, "100%",
            22, FontStyle.Normal, TextAnchor.MiddleRight,
            new Color(0.96f, 0.9f, 0.8f),
            new Vector2(256f, -8f), new Vector2(62f, 20f),
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f));

        BuildCounterHint();

        bossHealthRoot.SetActive(false);
        bossHealthShown = false;
        bossHealthAlpha = 0f;
        bossHealthDeathHold = bossHealthDeathHoldSeconds;
    }

    /// <summary>
    /// 보스 상태 줄. 체력바의 자식이므로 보스가 사라지면 함께 걷히고, 자체
    /// <see cref="CanvasGroup"/> 으로 독립적으로 떠오른다.
    ///
    /// <para>바탕은 두지 않는다 — 배경이 이미 어두워 글자만으로 읽히고,
    /// 바탕을 깔면 문구 길이가 바뀔 때마다 검은 띠의 폭도 같이 출렁인다.</para>
    /// </summary>
    void BuildCounterHint()
    {
        counterHintRoot = CreatePanel(
            "CounterHint", bossHealthRoot.transform, Color.clear);
        Place(counterHintRoot.GetComponent<RectTransform>(),
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0.5f, 1f), new Vector2(0f, hintYOffset),
            new Vector2(660f, 38f));

        counterHintGroup = counterHintRoot.AddComponent<CanvasGroup>();
        counterHintGroup.alpha = 0f;
        counterHintGroup.interactable = false;
        counterHintGroup.blocksRaycasts = false;

        counterHintLabel = CreateText(
            "Message", counterHintRoot.transform, crowdControlImmuneMessage,
            22, FontStyle.Normal, TextAnchor.MiddleCenter,
            ImmuneHintColor,
            Vector2.zero, Vector2.zero,
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
        Stretch(counterHintLabel.rectTransform);

        counterHintRoot.SetActive(false);
        shownHintMessage = null;
        counterHintAlpha = 0f;
    }

    /// <summary>
    /// 체력바 아래 한 줄이 지금 무엇을 말해야 하는가. <c>null</c> 이면 아무것도
    /// 띄우지 않는다.
    ///
    /// <para>이 줄의 목적은 <b>"Q 가 지금 통하는가"</b> 하나다. 평소에는 면역이라고
    /// 말해 두어야 플레이어가 Q 를 눌러 놓고 "왜 안 먹히지" 하지 않고, 창이 열리는
    /// 순간 문구가 바뀌는 것 자체가 "지금이다"라는 신호가 된다.</para>
    /// </summary>
    string ResolveBossStatusMessage()
    {
        if (!bossHealthShown || activeBoss == null)
            return null;

        // 그로기는 이미 카운터가 통한 상태다. 면역도 아니고 칠 것도 없으므로
        // 아무 말도 하지 않는다 — 이때는 화면이 보스를 때리라고 말하고 있다.
        SevarogBossController.BossState state = activeBoss.State;
        if (state == SevarogBossController.BossState.GroggyStart ||
            state == SevarogBossController.BossState.GroggyLoop ||
            state == SevarogBossController.BossState.GroggyEnd)
        {
            return null;
        }

        // 카운터 창이 열린 동안에만 카운터 안내를 띄운다. 돌진 구간까지 띄우면
        // 그때 누른 Q 는 예약되지 않아 헛손질이 되고, 안내가 거짓말이 된다.
        return activeBoss.IsCounterWindowOpen
            ? counterHintMessage
            : crowdControlImmuneMessage;
    }

    void UpdateCounterHint()
    {
        if (counterHintRoot == null || counterHintGroup == null)
            return;

        string desired = ResolveBossStatusMessage();

        // 문구가 바뀔 때는 글자만 갈아끼우지 않는다 — 툭 튀어 읽는 눈을 방해한다.
        // 먼저 걷어낸 다음 새 문구로 떠오르게 해서 전환 자체가 신호가 되게 한다.
        bool swapping = desired != shownHintMessage;
        bool show = desired != null && !swapping;

        float duration = show
            ? counterHintFadeInSeconds
            : counterHintFadeOutSeconds;
        float target = show ? 1f : 0f;
        counterHintAlpha = duration > 0f
            ? Mathf.MoveTowards(
                counterHintAlpha, target, Time.unscaledDeltaTime / duration)
            : target;

        if (swapping && counterHintAlpha <= 0.001f)
        {
            shownHintMessage = desired;
            if (counterHintLabel != null && desired != null)
            {
                counterHintLabel.text = desired;
                counterHintLabel.color = desired == counterHintMessage
                    ? CounterHintColor
                    : ImmuneHintColor;
            }
            counterHintAge = 0f;
        }

        bool active = counterHintAlpha > 0.001f;
        if (counterHintRoot.activeSelf != active)
        {
            counterHintRoot.SetActive(active);
            if (active)
                counterHintAge = 0f;
        }
        if (!active)
            return;

        // 맥동은 카운터 안내에만 준다. 면역 표시는 상시 떠 있는 상태 정보라
        // 깜빡이면 시선을 계속 뺏는다.
        counterHintAge += Time.unscaledDeltaTime;
        float pulse = shownHintMessage == counterHintMessage
            ? 0.78f + 0.22f * Mathf.Sin(counterHintAge * 4.2f)
            : 1f;
        counterHintGroup.alpha = counterHintAlpha * pulse;
    }


    void BuildCompactStacks()
    {
        GameObject panel = CreatePanel(
            "AugmentStrip", hudRoot.transform,
            new Color(0.012f, 0.012f, 0.016f, 0.78f));
        ApplyHudFrame(panel, "UI/CombatHud/hud-augment-frame");
        Place(panel.GetComponent<RectTransform>(),
            Vector2.one, Vector2.one, Vector2.one,
            new Vector2(-30f, -24f), new Vector2(460f, 140f));

        CreateText(
            "Header", panel.transform, "증강 현황",
            22, FontStyle.Normal, TextAnchor.MiddleLeft,
            new Color(0.65f, 0.61f, 0.58f),
            new Vector2(40f, -22f), new Vector2(180f, 30f),
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(0f, 1f));

        for (int index = 0; index < CategoryCount; index++)
        {
            AugmentCategory category = Categories[index];
            GameObject badge = CreatePanel(
                category + "Stack", panel.transform,
                Color.clear);
            Place(badge.GetComponent<RectTransform>(),
                new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(0f, 0f),
                new Vector2(45f + index * 61f, 18f),
                new Vector2(62f, 64f));
            GameObject iconWell = CreatePanel(
                "IconWell", badge.transform,
                Color.clear);
            Place(iconWell.GetComponent<RectTransform>(),
                Vector2.zero, Vector2.zero, Vector2.zero,
                new Vector2(4f, 6f), new Vector2(46f, 56f));
            Image augmentIcon = CreateIcon(
                "Icon", iconWell.transform, GetAugmentIcon(category),
                new Vector2(4f, 6f), new Vector2(46f, 56f),
                Vector2.zero, Vector2.zero, Vector2.zero);
            augmentIcon.preserveAspect = false;
            Text placeholder = CreateText(
                "Placeholder", iconWell.transform, GetStackLabel(category),
                14, FontStyle.Bold, TextAnchor.MiddleCenter,
                new Color(0.86f, 0.82f, 0.76f),
                new Vector2(4f, 6f), new Vector2(46f, 56f),
                Vector2.zero, Vector2.zero, Vector2.zero);
            GameObject gaugeObject = new(
                "StackGauge", typeof(RectTransform),
                typeof(SegmentedStackGauge));
            gaugeObject.transform.SetParent(badge.transform, false);
            Place(gaugeObject.GetComponent<RectTransform>(),
                Vector2.zero, Vector2.zero, Vector2.zero,
                new Vector2(57f, 15f), new Vector2(8f, 50f));
            SegmentedStackGauge gauge =
                gaugeObject.GetComponent<SegmentedStackGauge>();
            gauge.Configure(
                SegmentedStackGauge.Direction.Vertical,
                4f);
            gauge.SetValue(
                0, GetMaximumStack(category), GetCategoryColor(category));
            stackViews[category] = new StackView
            {
                Gauge = gauge,
                Icon = augmentIcon,
                Placeholder = placeholder,
                CategoryColor = GetCategoryColor(category),
            };
        }
    }

    void BuildCompactActions()
    {
        GameObject dock = CreatePanel(
            "ActionDock", hudRoot.transform,
            new Color(0.01f, 0.01f, 0.013f, 0.84f));
        ApplyHudFrame(dock, "UI/CombatHud/hud-action-frame");
        Place(dock.GetComponent<RectTransform>(),
            new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(1f, 0f), new Vector2(-30f, 24f),
            new Vector2(392f, 112f));

        lightAttack = BuildCompactActionSlot(dock.transform, "LightAttack", "LMB",
            lightAttackIcon, new Color(0.64f, 0.16f, 0.14f), 32f, false);
        heavyAttack = BuildCompactActionSlot(dock.transform, "HeavyAttack", "RMB",
            heavyAttackIcon, new Color(0.72f, 0.47f, 0.18f), 116f, false);
        qSkill = BuildCompactActionSlot(dock.transform, "QSkill", "Q",
            qSkillIcon, new Color(0.46f, 0.2f, 0.62f), 205f, true, -1f);
        eSkill = BuildCompactActionSlot(dock.transform, "ESkill", "E",
            eSkillIcon, new Color(0.78f, 0.43f, 0.12f), 288f, true);
    }

    SkillView BuildCompactActionSlot(
        Transform parent,
        string name,
        string key,
        Sprite iconSprite,
        Color accent,
        float x,
        bool hasCooldown,
        float iconOffsetX = 0f)
    {
        GameObject slot = CreatePanel(
            name, parent, Color.clear);
        Place(slot.GetComponent<RectTransform>(),
            Vector2.zero, Vector2.zero, Vector2.zero,
            new Vector2(x, 18f), new Vector2(72f, 76f));

        Image icon = CreateIcon(
            "Icon", slot.transform, iconSprite,
            new Vector2(12f + iconOffsetX, 22f),
            new Vector2(48f, 48f),
            Vector2.zero, Vector2.zero, Vector2.zero);

        GameObject keyPlate = CreatePanel(
            "KeyPlate", slot.transform,
            Color.clear);
        Place(keyPlate.GetComponent<RectTransform>(),
            Vector2.zero, Vector2.zero, Vector2.zero,
            new Vector2(12f, 6f), new Vector2(48f, 14f));
        Text keyText = CreateText(
            "Key", keyPlate.transform, key,
            13,
            FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.92f, 0.86f, 0.76f),
            Vector2.zero, Vector2.zero,
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
        Stretch(keyText.rectTransform);

        if (!hasCooldown)
        {
            Text placeholder = CreateText(
                "Placeholder", slot.transform, key,
                key.Length > 1 ? 13 : 20,
                FontStyle.Bold, TextAnchor.MiddleCenter,
                new Color(0.9f, 0.86f, 0.78f),
                new Vector2(12f + iconOffsetX, 22f),
                new Vector2(48f, 48f),
                Vector2.zero, Vector2.zero, Vector2.zero);
            return new SkillView
            {
                Icon = icon,
                Placeholder = placeholder,
                Key = keyText,
            };
        }

        Image cooldown = CreateIcon(
            "Cooldown", slot.transform, iconSprite,
            new Vector2(12f + iconOffsetX, 22f),
            new Vector2(48f, 48f),
            Vector2.zero, Vector2.zero, Vector2.zero);
        cooldown.type = Image.Type.Filled;
        cooldown.fillMethod = Image.FillMethod.Radial360;
        cooldown.fillOrigin = (int)Image.Origin360.Top;
        cooldown.fillClockwise = true;
        cooldown.fillAmount = 0f;
        cooldown.color = new Color(0.005f, 0.005f, 0.008f, 0.82f);

        Text skillPlaceholder = CreateText(
            "Placeholder", slot.transform, key,
            20, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.9f, 0.86f, 0.78f),
            new Vector2(12f + iconOffsetX, 22f),
            new Vector2(48f, 48f),
            Vector2.zero, Vector2.zero, Vector2.zero);

        Text timer = CreateText(
            "Timer", slot.transform, string.Empty,
            11, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.92f, 0.86f, 0.68f),
            new Vector2(36f, 48f), new Vector2(52f, 18f),
            Vector2.zero, Vector2.zero, new Vector2(0.5f, 0.5f));
        return new SkillView
        {
            CooldownFill = cooldown,
            Icon = icon,
            Placeholder = skillPlaceholder,
            Timer = timer,
            Key = keyText,
        };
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
            new Vector2(560f, 112f));
        AddOutline(panel, new Color(0.38f, 0.28f, 0.24f, 0.9f), 2f);

        GameObject crestWell = CreatePanel(
            "VitalityMedallion", panel.transform,
            new Color(0.035f, 0.024f, 0.022f, 0.98f));
        Place(crestWell.GetComponent<RectTransform>(),
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(0f, 1f), new Vector2(96f, -24f),
            new Vector2(48f, 42f));
        AddOutline(crestWell, new Color(0.48f, 0.33f, 0.17f, 0.9f), 2f);
        Image crest = CreateIcon(
            "VitalityCrest", crestWell.transform, vitalityIcon,
            Vector2.zero, new Vector2(34f, 34f),
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f));
        crest.color = new Color(0.9f, 0.74f, 0.62f);

        CreateText(
            "Label", panel.transform, "VITALITY   KNIGHT",
            16, FontStyle.Bold, TextAnchor.MiddleLeft,
            new Color(0.76f, 0.66f, 0.54f),
            new Vector2(154f, -26f), new Vector2(190f, 24f),
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(0f, 1f));
        healthValue = CreateText(
            "Value", panel.transform, "100 / 100",
            20, FontStyle.Bold, TextAnchor.MiddleRight,
            new Color(0.94f, 0.88f, 0.78f),
            new Vector2(-96f, -26f), new Vector2(130f, 26f),
            new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f));

        GameObject track = CreatePanel(
            "Track", panel.transform,
            new Color(0.08f, 0.045f, 0.05f, 1f));
        Place(track.GetComponent<RectTransform>(),
            new Vector2(0f, 0f), new Vector2(1f, 0f),
            new Vector2(0.5f, 0f), new Vector2(0f, 22f),
            new Vector2(-192f, 28f));
        AddOutline(track, new Color(0.28f, 0.18f, 0.12f, 0.92f), 2f);

        GameObject lag = CreatePanel(
            "DamageTrail", track.transform,
            new Color(0.92f, 0.56f, 0.18f, 0.92f));
        Stretch(lag.GetComponent<RectTransform>());
        healthLagRect = lag.GetComponent<RectTransform>();

        GameObject fill = CreatePanel(
            "Fill", track.transform,
            new Color(0.68f, 0.055f, 0.07f, 1f));
        Stretch(fill.GetComponent<RectTransform>());
        healthFillRect = fill.GetComponent<RectTransform>();

        GameObject highlight = CreatePanel(
            "Highlight", fill.transform,
            new Color(1f, 0.42f, 0.34f, 0.44f));
        RectTransform highlightRect = highlight.GetComponent<RectTransform>();
        highlightRect.anchorMin = new Vector2(0f, 1f);
        highlightRect.anchorMax = new Vector2(1f, 1f);
        highlightRect.pivot = new Vector2(0.5f, 1f);
        highlightRect.anchoredPosition = Vector2.zero;
        highlightRect.sizeDelta = new Vector2(0f, 5f);

        for (int index = 1; index < 5; index++)
        {
            GameObject tick = CreatePanel(
                "Tick" + index, track.transform,
                new Color(0f, 0f, 0f, 0.46f));
            Place(tick.GetComponent<RectTransform>(),
                new Vector2(index / 5f, 0f),
                new Vector2(index / 5f, 1f),
                new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(2f, 0f));
        }
    }

    void BuildStage()
    {
        GameObject panel = CreateFramedPanel(
            "StagePanel", hudRoot.transform,
            new Color(0.025f, 0.02f, 0.025f, 0.9f));
        Place(panel.GetComponent<RectTransform>(),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f), new Vector2(0f, -28f),
            new Vector2(360f, 104f));
        AddOutline(panel, new Color(0.42f, 0.34f, 0.22f, 0.9f), 2f);

        stageValue = CreateText(
            "Stage", panel.transform, "STAGE 1 / 3",
            23, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.9f, 0.78f, 0.52f),
            new Vector2(0f, -24f), new Vector2(250f, 30f),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f));

        GameObject rule = CreatePanel(
            "Rule", panel.transform,
            new Color(0.46f, 0.29f, 0.13f, 0.78f));
        Place(rule.GetComponent<RectTransform>(),
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0.5f, 0f), new Vector2(0f, 40f),
            new Vector2(210f, 2f));
        enemyValue = CreateText(
            "Enemies", panel.transform, "ENEMIES  0     |     LOOT  0",
            14, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.8f, 0.74f, 0.67f),
            new Vector2(0f, 16f), new Vector2(250f, 24f),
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
            new Vector2(500f, 178f));
        AddOutline(panel, new Color(0.32f, 0.27f, 0.3f, 0.9f), 2f);

        CreateText(
            "Header", panel.transform, "AUGMENTS",
            14, FontStyle.Bold, TextAnchor.MiddleLeft,
            new Color(0.72f, 0.63f, 0.52f),
            new Vector2(72f, -20f), new Vector2(220f, 20f),
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(0f, 1f));
        GameObject headerRule = CreatePanel(
            "HeaderRule", panel.transform,
            new Color(0.42f, 0.27f, 0.13f, 0.72f));
        Place(headerRule.GetComponent<RectTransform>(),
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(0f, 1f), new Vector2(72f, -43f),
            new Vector2(356f, 2f));

        for (int index = 0; index < CategoryCount; index++)
        {
            AugmentCategory category = Categories[index];
            int column = index / 3;
            int row = index % 3;
            GameObject badge = CreatePanel(
                category + "Stack",
                panel.transform,
                new Color(0.028f, 0.024f, 0.023f, 0.94f));
            RectTransform rect = badge.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition =
                new Vector2(72f + column * 180f, -52f - row * 33f);
            rect.sizeDelta = new Vector2(172f, 28f);

            Color categoryColor = GetCategoryColor(category);
            Color mutedCategory = Color.Lerp(
                new Color(0.68f, 0.58f, 0.47f),
                categoryColor,
                0.24f);
            AddOutline(badge,
                new Color(0.28f, 0.2f, 0.14f, 0.72f), 1f);
            GameObject accent = CreatePanel(
                "Accent", badge.transform,
                new Color(0.5f, 0.3f, 0.13f, 0.92f));
            Place(accent.GetComponent<RectTransform>(),
                new Vector2(0f, 0f), new Vector2(0f, 1f),
                new Vector2(0f, 0.5f), Vector2.zero,
                new Vector2(3f, 0f));
            CreateIcon(
                "Icon", badge.transform, GetAugmentIcon(category),
                new Vector2(10f, 0f), new Vector2(26f, 26f),
                new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(0f, 0.5f));
            CreateText(
                "Label", badge.transform, GetStackLabel(category),
                12, FontStyle.Bold, TextAnchor.MiddleLeft,
                mutedCategory,
                new Vector2(48f, 0f), new Vector2(70f, 20f),
                new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(0f, 0.5f));
            GameObject gaugeObject = new(
                "StackGauge", typeof(RectTransform),
                typeof(SegmentedStackGauge));
            gaugeObject.transform.SetParent(badge.transform, false);
            Place(gaugeObject.GetComponent<RectTransform>(),
                new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(1f, 0.5f), new Vector2(-10f, 0f),
                new Vector2(52f, 18f));
            SegmentedStackGauge gauge =
                gaugeObject.GetComponent<SegmentedStackGauge>();
            gauge.Configure(SegmentedStackGauge.Direction.Horizontal, 3f);
            gauge.SetValue(0, GetMaximumStack(category), categoryColor);

            stackViews[category] = new StackView
            {
                Gauge = gauge,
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
            new Vector2(156f, 150f));
        AddOutline(panel,
            Color.Lerp(new Color(0.42f, 0.3f, 0.18f, 1f), accent, 0.16f),
            2f);

        GameObject iconWell = CreatePanel(
            "IconWell", panel.transform,
            new Color(0.026f, 0.021f, 0.022f, 0.98f));
        Place(iconWell.GetComponent<RectTransform>(),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f), new Vector2(0f, -28f),
            new Vector2(76f, 68f));
        AddOutline(iconWell,
            Color.Lerp(new Color(0.42f, 0.3f, 0.18f, 0.88f), accent, 0.14f),
            2f);

        Image icon = CreateIcon(
            "Icon", iconWell.transform, iconSprite,
            Vector2.zero, new Vector2(56f, 56f),
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f));

        Image cooldown = CreateIcon(
            "Cooldown", iconWell.transform, iconSprite,
            Vector2.zero, new Vector2(56f, 56f),
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f));
        cooldown.type = Image.Type.Filled;
        cooldown.fillMethod = Image.FillMethod.Radial360;
        cooldown.fillOrigin = (int)Image.Origin360.Top;
        cooldown.fillClockwise = true;
        cooldown.fillAmount = 0f;
        cooldown.color = new Color(0.01f, 0.008f, 0.012f, 0.78f);

        GameObject keyBadge = CreatePanel(
            "KeyBadge", panel.transform,
            new Color(0.045f, 0.033f, 0.028f, 1f));
        Place(keyBadge.GetComponent<RectTransform>(),
            new Vector2(0f, 1f), new Vector2(0f, 1f),
            new Vector2(0f, 1f), new Vector2(28f, -26f),
            new Vector2(28f, 28f));
        AddOutline(keyBadge, new Color(0.56f, 0.4f, 0.2f, 0.95f), 2f);
        Text keyText = CreateText(
            "Key", keyBadge.transform, key,
            17, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.94f, 0.85f, 0.68f),
            Vector2.zero, Vector2.zero,
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
        Stretch(keyText.rectTransform);

        GameObject timerPlate = CreatePanel(
            "TimerPlate", panel.transform,
            new Color(0.04f, 0.03f, 0.027f, 0.98f));
        Place(timerPlate.GetComponent<RectTransform>(),
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0.5f, 0f), new Vector2(0f, 32f),
            new Vector2(80f, 22f));
        AddOutline(timerPlate, new Color(0.38f, 0.27f, 0.16f, 0.88f), 1f);
        Text timer = CreateText(
            "Timer", timerPlate.transform, string.Empty,
            12, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.9f, 0.8f, 0.6f),
            Vector2.zero, Vector2.zero,
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
        Stretch(timer.rectTransform);
        CreateText(
            "Caption", panel.transform, caption,
            10, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.64f, 0.59f, 0.55f),
            new Vector2(0f, 10f), new Vector2(104f, 16f),
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0.5f, 0f));

        return new SkillView
        {
            CooldownFill = cooldown,
            Icon = icon,
            Timer = timer,
            Key = keyText,
        };
    }

    Sprite GetAugmentIcon(AugmentCategory category)
    {
        CharacterDefinition character = characterHost != null
            ? characterHost.ActiveCharacter
            : runState != null ? runState.ActiveCharacter : null;
        if (character != null)
        {
            CharacterCombatIcons.Entry icons = IconsFor(character);
            if (category == AugmentCategory.Damage)
                return icons.DamageAugment;
            if (category == AugmentCategory.Agility)
                return icons.AgilityAugment;
            if (category == AugmentCategory.SkillCooldown)
            {
                Sprite characterIcon = GetCharacterAugmentIcon(category, character);
                if (characterIcon != null)
                    return characterIcon;
            }
            if (category == AugmentCategory.QSkill)
                return icons.QSkill;
            if (category == AugmentCategory.ESkill)
                return icons.ESkill;
        }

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

    Sprite GetCharacterAugmentIcon(
        AugmentCategory category,
        CharacterDefinition character)
    {
        AugmentDefinition[] definitions = runState != null &&
            runState.Catalog != null
                ? runState.Catalog.Definitions
                : null;
        if (definitions == null)
            return null;

        foreach (AugmentDefinition definition in definitions)
        {
            if (definition != null &&
                definition.Category == category &&
                definition.Scope == AugmentScope.Character &&
                definition.OwnerCharacter == character &&
                definition.Icon != null)
                return definition.Icon;
        }

        return null;
    }

    void RefreshCharacterArtwork()
    {
        CharacterDefinition character = characterHost != null
            ? characterHost.ActiveCharacter
            : runState != null ? runState.ActiveCharacter : null;
        if (character == null)
            return;

        CharacterCombatIcons.Entry icons = IconsFor(character);
        SetSkillArtwork(lightAttack, icons.LightAttack, "LMB");
        SetSkillArtwork(heavyAttack, icons.HeavyAttack, "RMB");
        SetSkillArtwork(qSkill, icons.QSkill, "Q");
        RefreshESkillArtwork(character);

        foreach (KeyValuePair<AugmentCategory, StackView> pair in stackViews)
        {
            SetArtwork(
                pair.Value.Icon,
                pair.Value.Placeholder,
                GetAugmentIcon(pair.Key),
                GetStackLabel(pair.Key));
        }
    }

    void RefreshESkillArtwork()
    {
        CharacterDefinition character = characterHost != null
            ? characterHost.ActiveCharacter
            : runState != null ? runState.ActiveCharacter : null;
        if (character != null)
            RefreshESkillArtwork(character);
    }

    void RefreshESkillArtwork(CharacterDefinition character)
    {
        CharacterCombatIcons.Entry icons = IconsFor(character);
        Sprite sprite = icons.ESkill;
        if (character.Id == PlayerCharacterId.Monk &&
            monkElementSelection != null &&
            monkElementSelection.CurrentElement == MonkElement.Ice &&
            icons.IceESkill != null)
        {
            sprite = icons.IceESkill;
        }

        SetSkillArtwork(eSkill, sprite, "E");
    }

    /// <summary>
    /// 아이콘은 <see cref="CharacterDefinition"/> 이 아니라
    /// <see cref="CharacterCombatIcons"/> 에 있다. 등록이 없으면 빈 묶음이 오고,
    /// 그리는 쪽이 스프라이트 null 을 자리표시 텍스트로 처리한다.
    /// </summary>
    CharacterCombatIcons.Entry IconsFor(CharacterDefinition character)
    {
        return combatIcons != null && character != null
            ? combatIcons.Get(character.Id)
            : default;
    }

    static void SetSkillArtwork(
        SkillView view,
        Sprite sprite,
        string placeholder)
    {
        if (view == null)
            return;

        SetArtwork(view.Icon, view.Placeholder, sprite, placeholder);
        if (view.CooldownFill != null)
        {
            view.CooldownFill.sprite = sprite;
            view.CooldownFill.enabled = sprite != null;
        }
    }

    static void SetArtwork(
        Image icon,
        Text placeholderText,
        Sprite sprite,
        string placeholder)
    {
        if (icon != null)
        {
            icon.sprite = sprite;
            icon.enabled = sprite != null;
        }

        if (placeholderText != null)
        {
            placeholderText.text = placeholder;
            placeholderText.gameObject.SetActive(sprite == null);
        }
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

    static void ApplyHudFrame(GameObject panel, string resourcePath)
    {
        Sprite frame = Resources.Load<Sprite>(resourcePath);
        if (frame == null)
            return;

        Image image = panel.GetComponent<Image>();
        image.sprite = frame;
        image.type = Image.Type.Simple;
        image.preserveAspect = false;
        image.color = Color.white;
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
