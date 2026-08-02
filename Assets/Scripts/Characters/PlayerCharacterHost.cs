using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Owns the common player root and swaps only its character-specific visual.
/// The existing warrior scene instance is preserved and reused instead of
/// being recreated, so its prefab overrides and runtime setup remain intact.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-900)]
public sealed class PlayerCharacterHost : MonoBehaviour
{
    [SerializeField] CharacterRoster roster;
    [SerializeField] CharacterDefinition initialCharacter;
    [SerializeField] GameObject initialVisual;

    readonly Dictionary<PlayerCharacterId, GameObject> visualInstances =
        new();

    WebGLTestPlayerController playerController;
    CharacterDefinition activeCharacter;
    GameObject activeVisual;
    bool selectionPending;

    public CharacterRoster Roster => roster;
    public CharacterDefinition ActiveCharacter => activeCharacter;
    public GameObject ActiveVisual => activeVisual;
    public bool IsSelectionPending => selectionPending;
    public bool HasActiveVisual =>
        activeVisual != null && activeVisual.activeInHierarchy;

    public event Action<CharacterDefinition> CharacterSelected;

    void Awake()
    {
        playerController = GetComponent<WebGLTestPlayerController>();

        if (initialVisual == null)
            initialVisual = FindInitialVisual();

        RegisterInitialVisual();

        BeginSelection();
    }

    void OnDisable()
    {
        if (playerController != null)
            playerController.SetExternalInputBlocked(false);
    }

    /// <summary>
    /// Clears the active character and locks gameplay until a card is chosen.
    /// </summary>
    public void BeginSelection()
    {
        RegisterInitialVisual();
        selectionPending = true;
        activeCharacter = null;

        // Enter Play Mode/domain reload combinations can clear the runtime
        // dictionary while leaving a previously created visual under this
        // host. Disable every character visual in the hierarchy, not only
        // the entries currently remembered by the dictionary.
        for (int index = 0; index < transform.childCount; index++)
        {
            GameObject child = transform.GetChild(index).gameObject;
            if (child.GetComponentInChildren<Animator>(true) == null)
                continue;

            child.SetActive(false);
            if (initialVisual != null &&
                child != initialVisual &&
                child.name == initialVisual.name)
            {
                Destroy(child);
            }
        }

        foreach (GameObject visual in visualInstances.Values)
        {
            if (visual != null)
                visual.SetActive(false);
        }

        activeVisual = null;
        ResolvePlayerController();
        if (playerController != null)
        {
            playerController.AssignAnimator(null);
            playerController.SetExternalInputBlocked(true);
        }
    }

    public bool TrySelect(PlayerCharacterId id)
    {
        CharacterDefinition definition =
            roster != null ? roster.Find(id) : null;
        return TrySelect(definition);
    }

    public bool TrySelect(CharacterDefinition definition)
    {
        if (definition == null || !definition.IsSelectable)
            return false;

        RegisterInitialVisual();
        GameObject nextVisual = GetOrCreateVisual(definition);
        if (nextVisual == null)
            return false;

        if (activeVisual != null && activeVisual != nextVisual)
            activeVisual.SetActive(false);

        ApplyVisualTransform(nextVisual.transform, definition);
        EnsureCharacterCombat(definition, nextVisual);
        nextVisual.SetActive(true);

        Animator animator =
            nextVisual.GetComponentInChildren<Animator>(true);
        if (animator == null)
        {
            Debug.LogError(
                $"[CharacterHost] {definition.DisplayName} visual has no Animator.",
                nextVisual);
            nextVisual.SetActive(false);
            return false;
        }

        ResolvePlayerController();
        if (playerController == null)
        {
            Debug.LogError(
                "[CharacterHost] WebGLTestPlayerController was not found.",
                this);
            nextVisual.SetActive(false);
            return false;
        }

        activeCharacter = definition;
        activeVisual = nextVisual;
        selectionPending = false;

        playerController.AssignAnimator(animator);
        playerController.ClearBufferedActionInput();
        playerController.SetExternalInputBlocked(false);
        playerController.SnapCameraToPlayer();

        CharacterSelected?.Invoke(definition);
        return true;
    }

    static void EnsureCharacterCombat(
        CharacterDefinition definition,
        GameObject visual)
    {
        if (definition.Id != PlayerCharacterId.Sorceress)
            return;

        if (!visual.TryGetComponent<SorceressChainLightningCombat>(out _))
            visual.AddComponent<SorceressChainLightningCombat>();
        if (!visual.TryGetComponent<SorceressIceNovaSkill>(out _))
            visual.AddComponent<SorceressIceNovaSkill>();
    }

    GameObject GetOrCreateVisual(CharacterDefinition definition)
    {
        if (visualInstances.TryGetValue(
                definition.Id,
                out GameObject existing) &&
            existing != null)
        {
            return existing;
        }

        GameObject prefab = definition.VisualPrefab;
        if (prefab == null)
            return null;

        GameObject instance = Instantiate(prefab, transform);
        instance.name = prefab.name;
        instance.SetActive(false);
        visualInstances[definition.Id] = instance;
        return instance;
    }

    void ApplyVisualTransform(
        Transform visual,
        CharacterDefinition definition)
    {
        visual.SetParent(transform, false);
        visual.localPosition = definition.VisualLocalPosition;
        visual.localRotation = definition.VisualLocalRotation;
        visual.localScale = definition.VisualLocalScale;
    }

    void ResolvePlayerController()
    {
        if (playerController == null)
            playerController = GetComponent<WebGLTestPlayerController>();
    }

    void RegisterInitialVisual()
    {
        if (initialCharacter == null || initialVisual == null)
            return;

        visualInstances[initialCharacter.Id] = initialVisual;
    }

    GameObject FindInitialVisual()
    {
        for (int index = 0; index < transform.childCount; index++)
        {
            Transform child = transform.GetChild(index);
            if (child.GetComponentInChildren<Animator>(true) != null)
                return child.gameObject;
        }

        return null;
    }
}
