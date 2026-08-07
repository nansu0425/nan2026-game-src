using System;
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
[DefaultExecutionOrder(-750)]
public sealed class AugmentRunState : MonoBehaviour
{
    const int OfferCount = 3;

    [SerializeField] AugmentCatalog catalog;
    [SerializeField] CharacterDefinition activeCharacter;
    [SerializeField] PlayerCharacterHost characterHost;
    [SerializeField] GameFlowController flow;

    readonly Dictionary<string, int> stacks = new();
    readonly List<AugmentDefinition> currentOffers = new(OfferCount);
    readonly List<AugmentDefinition> eligibleBuffer = new();
    readonly List<AugmentCategory> categoryBuffer = new();

    public event Action OffersChanged;
    public event Action<AugmentDefinition, int> StackChanged;
    public event Action RunReset;

    public AugmentCatalog Catalog => catalog;
    public CharacterDefinition ActiveCharacter => activeCharacter;
    public IReadOnlyList<AugmentDefinition> CurrentOffers => currentOffers;
    public int OfferGenerationCount { get; private set; }
    public int SelectionCount { get; private set; }

    void Awake()
    {
        ResolveFlow();
        ResolveCharacterHost();
        SyncActiveCharacter();
    }

    void OnEnable()
    {
        ResolveFlow();
        ResolveCharacterHost();
        if (characterHost != null)
            characterHost.CharacterSelected += OnCharacterSelected;
        SyncActiveCharacter();
        if (flow == null)
            return;

        flow.StateChanged += OnStateChanged;
        flow.StageStarted += OnStageStarted;
        if (flow.State == GameState.AugmentPick)
            GenerateOffers();
    }

    void OnDisable()
    {
        if (characterHost != null)
            characterHost.CharacterSelected -= OnCharacterSelected;
        if (flow == null)
            return;

        flow.StateChanged -= OnStateChanged;
        flow.StageStarted -= OnStageStarted;
    }

    public int GetStack(AugmentDefinition definition)
    {
        if (definition == null)
            return 0;

        return stacks.TryGetValue(definition.Id, out int value)
            ? value
            : 0;
    }

    public int GetStack(string augmentId)
    {
        if (string.IsNullOrWhiteSpace(augmentId))
            return 0;

        return stacks.TryGetValue(augmentId, out int value)
            ? value
            : 0;
    }

    public int GetStack(AugmentCategory category)
    {
        if (catalog == null || catalog.Definitions == null)
            return 0;

        int total = 0;
        foreach (AugmentDefinition definition in catalog.Definitions)
        {
            if (definition != null && definition.Category == category)
                total += GetStack(definition);
        }
        return total;
    }

    public bool IsDefinitionAvailable(AugmentDefinition definition)
    {
        if (definition == null ||
            !definition.IsAvailableFor(activeCharacter))
        {
            return false;
        }

        return definition.Scope != AugmentScope.Common ||
               !HasCharacterSpecificDefinition(definition.Category);
    }

    public void GenerateOffers()
    {
        currentOffers.Clear();
        BuildEligibleBuffer();
        BuildCategoryBuffer();

        List<AugmentCategory> skillCategories = new(2);
        if (categoryBuffer.Contains(AugmentCategory.QSkill))
            skillCategories.Add(AugmentCategory.QSkill);
        if (categoryBuffer.Contains(AugmentCategory.ESkill))
            skillCategories.Add(AugmentCategory.ESkill);

        if (skillCategories.Count > 0)
        {
            AugmentCategory requiredSkill =
                skillCategories[UnityEngine.Random.Range(0, skillCategories.Count)];
            AddRandomFromCategory(requiredSkill);
            categoryBuffer.Remove(requiredSkill);
        }

        while (currentOffers.Count < OfferCount && categoryBuffer.Count > 0)
        {
            int categoryIndex =
                UnityEngine.Random.Range(0, categoryBuffer.Count);
            AugmentCategory category = categoryBuffer[categoryIndex];
            categoryBuffer.RemoveAt(categoryIndex);
            AddRandomFromCategory(category);
        }

        OfferGenerationCount++;
        OffersChanged?.Invoke();

        if (currentOffers.Count < OfferCount)
        {
            Debug.LogWarning(
                $"[Augment] Only {currentOffers.Count} eligible offer(s) remain.",
                this);
        }
    }

    public bool TrySelect(int offerIndex)
    {
        if (offerIndex < 0 || offerIndex >= currentOffers.Count)
            return false;

        return TrySelect(currentOffers[offerIndex]);
    }

    public bool TrySelect(AugmentDefinition definition)
    {
        if (definition == null ||
            flow == null ||
            flow.State != GameState.AugmentPick ||
            !currentOffers.Contains(definition))
        {
            return false;
        }

        int current = GetStack(definition);
        if (current >= definition.MaxStack)
            return false;

        int next = current + 1;
        stacks[definition.Id] = next;
        SelectionCount++;
        currentOffers.Clear();
        StackChanged?.Invoke(definition, next);
        OffersChanged?.Invoke();
        flow.ConfirmAugment();
        return true;
    }

    public void ResetRun()
    {
        stacks.Clear();
        currentOffers.Clear();
        SelectionCount = 0;
        RunReset?.Invoke();
        OffersChanged?.Invoke();
    }

    void ResolveFlow()
    {
        if (flow == null)
            flow = FindFirstObjectByType<GameFlowController>();
    }

    void ResolveCharacterHost()
    {
        if (characterHost == null)
            characterHost = FindFirstObjectByType<PlayerCharacterHost>();
    }

    void SyncActiveCharacter()
    {
        if (characterHost != null && characterHost.ActiveCharacter != null)
            activeCharacter = characterHost.ActiveCharacter;
    }

    void OnCharacterSelected(CharacterDefinition definition)
    {
        activeCharacter = definition;
        currentOffers.Clear();
        OffersChanged?.Invoke();
    }

    void OnStateChanged(GameState state)
    {
        if (state == GameState.AugmentPick)
            GenerateOffers();
    }

    void OnStageStarted(int stage)
    {
        if (stage <= 1)
            ResetRun();
    }

    void BuildEligibleBuffer()
    {
        eligibleBuffer.Clear();
        if (catalog == null || catalog.Definitions == null)
            return;

        foreach (AugmentDefinition definition in catalog.Definitions)
        {
            if (definition == null ||
                !IsDefinitionAvailable(definition) ||
                GetStack(definition) >= definition.MaxStack)
            {
                continue;
            }

            eligibleBuffer.Add(definition);
        }
    }

    bool HasCharacterSpecificDefinition(AugmentCategory category)
    {
        if (activeCharacter == null ||
            catalog == null ||
            catalog.Definitions == null)
        {
            return false;
        }

        foreach (AugmentDefinition definition in catalog.Definitions)
        {
            if (definition != null &&
                definition.Scope == AugmentScope.Character &&
                definition.OwnerCharacter == activeCharacter &&
                definition.Category == category)
            {
                return true;
            }
        }

        return false;
    }

    void BuildCategoryBuffer()
    {
        categoryBuffer.Clear();
        foreach (AugmentDefinition definition in eligibleBuffer)
        {
            if (!categoryBuffer.Contains(definition.Category))
                categoryBuffer.Add(definition.Category);
        }
    }

    void AddRandomFromCategory(AugmentCategory category)
    {
        List<AugmentDefinition> matching = new();
        foreach (AugmentDefinition definition in eligibleBuffer)
        {
            if (definition.Category == category)
                matching.Add(definition);
        }

        if (matching.Count == 0)
            return;

        currentOffers.Add(
            matching[UnityEngine.Random.Range(0, matching.Count)]);
    }
}
