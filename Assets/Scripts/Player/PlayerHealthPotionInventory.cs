using System;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 한 판 동안 유지되는 공용 체력 물약 소지량과 사용 입력을 담당한다.
/// 캐릭터 비주얼이 바뀌어도 플레이어 루트는 같으므로 기사·소서리스·수도승이 같은
/// 규칙을 사용한다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerHealth), typeof(WebGLTestPlayerController))]
public sealed class PlayerHealthPotionInventory : MonoBehaviour
{
    [Header("Potion")]
    [SerializeField, Min(1)] int maximumCharges = 3;
    [SerializeField, Min(0)] int startingCharges = 2;
    [SerializeField, Range(0.01f, 1f)] float healingFraction = 0.35f;
    [SerializeField, Min(0f)] float useCooldown = 1f;

    [Header("Input")]
    [SerializeField] Key useKey = Key.Digit1;

    [Header("Flow")]
    [SerializeField] GameFlowController flow;

    [Header("Audio")]
    [SerializeField] PlayerCommonSfxSet sfx;

    PlayerHealth health;
    WebGLTestPlayerController controller;
    float cooldownRemaining;

    public event Action<int, int> ChargesChanged;
    public event Action<float> PotionUsed;

    public int Charges { get; private set; }
    public int MaximumCharges => maximumCharges;
    public float HealingFraction => healingFraction;
    public float CooldownRemaining => cooldownRemaining;
    public bool IsFull => Charges >= maximumCharges;

    void Awake()
    {
        health = GetComponent<PlayerHealth>();
        controller = GetComponent<WebGLTestPlayerController>();
        Charges = Mathf.Clamp(startingCharges, 0, maximumCharges);
    }

    void OnEnable()
    {
        if (health == null)
            health = GetComponent<PlayerHealth>();
        if (controller == null)
            controller = GetComponent<WebGLTestPlayerController>();
        if (flow == null)
            flow = FindFirstObjectByType<GameFlowController>();
        if (flow != null)
            flow.StageStarted += OnStageStarted;
    }

    void OnDisable()
    {
        if (flow != null)
            flow.StageStarted -= OnStageStarted;
    }

    void Update()
    {
        cooldownRemaining = Mathf.Max(0f, cooldownRemaining - Time.deltaTime);

        Keyboard keyboard = Keyboard.current;
        if (keyboard == null)
            return;

        bool pressed = keyboard[useKey].wasPressedThisFrame ||
            keyboard.numpad1Key.wasPressedThisFrame;
        if (pressed)
            TryUsePotion();
    }

    void OnStageStarted(int stage)
    {
        // 스테이지 전환에는 체력과 물약을 유지한다. 스테이지 1은 새 판의 시작 신호다.
        if (stage <= 1)
            ResetForRun();
    }

    public void ResetForRun()
    {
        Charges = Mathf.Clamp(startingCharges, 0, maximumCharges);
        cooldownRemaining = 0f;
        ChargesChanged?.Invoke(Charges, maximumCharges);
    }

    public bool TryUsePotion()
    {
        if (!CanUsePotion())
            return false;

        float previous = health.Current;
        if (!health.TryHeal(health.Max * healingFraction))
            return false;

        Charges--;
        cooldownRemaining = useCooldown;
        ChargesChanged?.Invoke(Charges, maximumCharges);
        PotionUsed?.Invoke(health.Current - previous);
        PlayPotionUseSound();
        return true;
    }

    void PlayPotionUseSound()
    {
        PlayerSfxSet.Entry entry = sfx != null ? sfx.potionUse : null;
        if (entry == null || UnityEngine.Random.value > entry.chance)
            return;

        AudioClip clip = entry.Pick();
        if (clip == null)
            return;

        SfxPlayer.Play(
            clip,
            transform.position + Vector3.up,
            SfxCategory.Action,
            entry.volume,
            entry.pitch,
            entry.pitchJitter,
            gameObject.GetInstanceID());
    }

    public int TryAddPotions(int amount = 1)
    {
        if (amount <= 0 || IsFull)
            return 0;

        int previous = Charges;
        Charges = Mathf.Min(maximumCharges, Charges + amount);
        int added = Charges - previous;
        if (added > 0)
            ChargesChanged?.Invoke(Charges, maximumCharges);
        return added;
    }

    /// <summary>
    /// 물약은 <b>전투 동작 중에도</b> 마실 수 있다. 공격·스킬·구르기 중에 막으면
    /// 위험한 순간에 정확히 못 쓰는 자원이 되고, 플레이어는 "왜 안 먹히지"를
    /// 조작 실수로 오해한다. 회복은 판단의 결과여야지 타이밍 퍼즐이 아니다.
    ///
    /// <para>대신 <b>UI 가 조작을 가져간 구간</b>은 그대로 막는다 — 증강 선택,
    /// 일시정지, 캐릭터 전환은 게임이 멈춰 있는 시간이라 그때의 입력은
    /// 플레이어의 의도가 아니다. 연타 방지는 쿨다운이 맡는다.</para>
    /// </summary>
    bool CanUsePotion()
    {
        if (Charges <= 0 || cooldownRemaining > 0f || health == null || health.IsDead)
            return false;
        if (flow != null && flow.State != GameState.Battle)
            return false;
        if (controller == null)
            return true;

        return !controller.IsPerformingScriptedAction &&
            !controller.IsExternalInputBlocked;
    }

#if UNITY_EDITOR
    public void EditorAssign(
        GameFlowController flowController,
        PlayerCommonSfxSet soundSet)
    {
        flow = flowController;
        sfx = soundSet;
    }
#endif
}
