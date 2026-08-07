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
    [SerializeField] CharacterVisualLibrary visuals;
    [SerializeField] CharacterDefinition initialCharacter;
    [SerializeField] GameObject initialVisual;

    readonly Dictionary<PlayerCharacterId, GameObject> visualInstances =
        new();

    WebGLTestPlayerController playerController;
    CharacterDefinition activeCharacter;
    GameObject activeVisual;
    bool selectionPending;

    public CharacterRoster Roster => roster;
    public CharacterVisualLibrary Visuals => visuals;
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
        AutoSelectWithoutSelectionScreen();
    }

    /// <summary>
    /// 선택 화면이 <b>없는</b> 씬에서는 기다릴 것이 없으므로 곧바로 확정한다.
    ///
    /// <para>전투 씬이 그런 씬이다 — 캐릭터는 타이틀 씬에서 고르고
    /// <see cref="RunSetup"/> 에 실려 온다. 확정하지 않으면
    /// <see cref="BeginSelection"/> 이 걸어 둔 입력 차단이 풀리지 않아 이동도 공격도
    /// 통째로 무시된다.</para>
    ///
    /// <para>실려 온 값이 없는 경우가 정상적으로 하나 있다 — <b>에디터에서 전투 씬을
    /// 직접 열고 play 를 누른 경우.</b> 그때는 <see cref="initialCharacter"/> 로
    /// 떨어져 그대로 플레이할 수 있게 한다.</para>
    /// </summary>
    void AutoSelectWithoutSelectionScreen()
    {
        CharacterSelectionScreen selectionScreen =
            FindFirstObjectByType<CharacterSelectionScreen>(
                FindObjectsInactive.Include);
        if (selectionScreen != null)
            return;

        if (RunSetup.HasSelection &&
            TrySelect(RunSetup.SelectedCharacter))
        {
            return;
        }

        if (initialCharacter != null && TrySelect(initialCharacter))
            return;

        Debug.LogError(
            "[CharacterHost] 선택 화면도 없고 확정할 캐릭터도 없어 입력이 잠긴 " +
            "채로 남습니다. initialCharacter 와 CharacterVisualLibrary 를 " +
            "확인하세요.",
            this);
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

        if (!TryGetVisualEntry(
                definition.Id,
                out CharacterVisualLibrary.Entry entry))
        {
            return false;
        }

        RegisterInitialVisual();
        GameObject nextVisual = GetOrCreateVisual(definition.Id, entry);
        if (nextVisual == null)
            return false;

        if (activeVisual != null && activeVisual != nextVisual)
            activeVisual.SetActive(false);

        ApplyVisualTransform(nextVisual.transform, entry);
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

    /// <summary>
    /// 프리팹은 <see cref="CharacterVisualLibrary"/> 가 들고 있다 —
    /// <see cref="CharacterDefinition"/> 이 아니다. 그 참조가 정의에 남아 있으면
    /// 캐릭터 선택 UI 를 가진 타이틀 씬이 캐릭터 에셋 전부를 끌고 들어온다.
    /// </summary>
    bool TryGetVisualEntry(
        PlayerCharacterId id,
        out CharacterVisualLibrary.Entry entry)
    {
        if (visuals != null && visuals.TryGet(id, out entry))
            return true;

        entry = default;
        Debug.LogError(
            visuals == null
                ? "[CharacterHost] CharacterVisualLibrary 가 비어 있습니다."
                : $"[CharacterHost] {id} 의 비주얼 프리팹이 " +
                  "CharacterVisualLibrary 에 없습니다.",
            this);
        return false;
    }

    GameObject GetOrCreateVisual(
        PlayerCharacterId id,
        CharacterVisualLibrary.Entry entry)
    {
        if (visualInstances.TryGetValue(id, out GameObject existing) &&
            existing != null)
        {
            return existing;
        }

        GameObject prefab = entry.VisualPrefab;
        if (prefab == null)
            return null;

        GameObject instance = Instantiate(prefab, transform);
        instance.name = prefab.name;
        instance.SetActive(false);
        visualInstances[id] = instance;
        return instance;
    }

    void ApplyVisualTransform(
        Transform visual,
        CharacterVisualLibrary.Entry entry)
    {
        visual.SetParent(transform, false);
        visual.localPosition = entry.LocalPosition;
        visual.localRotation = entry.LocalRotation;
        visual.localScale = entry.LocalScale;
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
