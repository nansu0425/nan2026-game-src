using System;
using UnityEngine;

/// <summary>
/// 플레이어 체력 <b>스텁</b>. 적(트랙 B)이 때릴 대상이 필요해서 만든 최소 구현이며,
/// 본 구현은 트랙 A 의 몫이다 — 이 파일을 대체할 때 지켜야 할 계약은
/// <see cref="IDamageable"/> 하나뿐이다(§12-2).
///
/// <para>사망 시 <see cref="GameFlowController.FailRun"/> 을 부른다(연결돼 있으면).
/// §12-2 의 <c>GameEvents</c> 버스가 생기면 이 직접 참조를 그쪽으로 옮긴다 —
/// <see cref="GameFlowController"/> 의 클래스 주석이 설명하는 그 계획이다.</para>
/// </summary>
public sealed class PlayerHealth : MonoBehaviour, IDamageable, IDamageImmunity
{
    [SerializeField, Min(1f)] float maxHealth = 100f;

    [Tooltip("연결하면 사망 시 FailRun 을 부른다 (없어도 동작)")]
    [SerializeField] GameFlowController flow;

    [Header("Damage immunity")]
    [Tooltip("켜면 공용 회피 구르기가 재생되는 동안 모든 피해를 무시한다.")]
    [SerializeField] bool invulnerableWhileRolling = true;

    PlayerAugmentStats augmentStats;
    WebGLTestPlayerController playerController;
    float maximumHealthMultiplier = 1f;

    /// <summary>(현재 체력, 최대 체력). HUD(트랙 C)가 구독할 자리.</summary>
    public event Action<float, float> HealthChanged;

    /// <summary>피격 후 살아남았을 때 마지막 피해 정보와 함께 발행한다.</summary>
    public event Action<PlayerHealth, DamageInfo> Damaged;

    /// <summary>체력이 0이 되는 순간 마지막 피해 정보와 함께 한 번 발행한다.</summary>
    public event Action<PlayerHealth, DamageInfo> Died;

    public float Current { get; private set; }
    public float BaseMax => maxHealth;
    public float Max => maxHealth * maximumHealthMultiplier;
    public bool IsDead => Current <= 0f;
    public bool IsInvulnerable =>
        invulnerableWhileRolling &&
        playerController != null &&
        playerController.IsRolling;

    void Awake()
    {
        playerController = GetComponent<WebGLTestPlayerController>();
        if (!TryGetComponent<PlayerOverheadHealthBar>(out _))
            gameObject.AddComponent<PlayerOverheadHealthBar>();
        if (!TryGetComponent<PlayerLowHealthVignette>(out _))
            gameObject.AddComponent<PlayerLowHealthVignette>();
        ResetHealth();
    }

    /// <summary>
    /// 새 판이 시작될 때 되살아나기 위해 흐름을 구독한다.
    ///
    /// <para><b>왜 흐름이 부르지 않고 여기서 구독하는가</b> —
    /// <see cref="GameFlowController"/> 는 스스로 <i>"시간을 재거나 입력을 읽지 않고
    /// 전이만 담당한다"</i>를 규약으로 걸어 두었다. 판 초기화는 그 경계 바깥이므로
    /// <see cref="FlowTimeScaleDriver"/> 와 같은 방식으로 <b>구독하는 쪽</b>이 처리한다.</para>
    /// </summary>
    void OnEnable()
    {
        if (playerController == null)
            playerController = GetComponent<WebGLTestPlayerController>();

        if (flow == null)
            flow = FindFirstObjectByType<GameFlowController>();

        if (flow != null)
            flow.StageStarted += OnStageStarted;

        if (augmentStats == null)
            augmentStats = FindFirstObjectByType<PlayerAugmentStats>();
        if (augmentStats != null)
        {
            augmentStats.Changed += ApplyAugmentStats;
            ApplyAugmentStats();
        }
    }

    void OnDisable()
    {
        if (flow != null)
            flow.StageStarted -= OnStageStarted;
        if (augmentStats != null)
            augmentStats.Changed -= ApplyAugmentStats;
    }

    /// <summary>
    /// <b>새 판일 때만</b> 되살린다(§8-2 의 재시작 초기화).
    ///
    /// <para>⚠ <see cref="GameFlowController.StageStarted"/> 는 스테이지 2·3 전환에도
    /// 온다. 거기서도 되살리면 <b>스테이지를 넘길 때마다 풀피</b>가 되어 판 전체의
    /// 자원 관리가 사라진다 — 스테이지 1 은 <c>BeginRun</c> 을 거쳐야만 시작되므로
    /// 그것이 곧 "새 판"의 신호다.</para>
    /// </summary>
    void OnStageStarted(int stage)
    {
        if (stage <= 1)
            ResetHealth();
    }

    /// <summary>
    /// 재시작(§8-2) 시 호출한다 — 씬 재로드 없이 상태만 초기화하는 방식.
    ///
    /// <para><b>이걸 부르지 않으면 조작이 통째로 막힌다.</b>
    /// <c>WebGLTestPlayerController.IsGameplayInputAllowed</c> 가
    /// <c>Battle &amp;&amp; !IsDead</c> 이므로, 죽은 채로 새 판이 시작되면 증상이
    /// <b>"키보드가 안 먹힌다"</b>로 나타난다(2026-07-29 — 실제로 그 버그였다).</para>
    /// </summary>
    public void ResetHealth()
    {
        Current = Max;
        HealthChanged?.Invoke(Current, Max);
    }

    public void TakeDamage(float amount, DamageInfo info) =>
        TakeDamage(amount, info, ignoreDodgeInvulnerability: false);

    /// <summary>
    /// 장판(지면 지속 피해)용 오버로드 — 구르기 무적을 무시한다. 장판은 무적
    /// 타이밍이 아니라 <b>위치 이탈</b>로 피하는 공격이라는 규칙을 지키기 위해서다.
    /// </summary>
    public void TakeDamage(
        float amount, DamageInfo info, bool ignoreDodgeInvulnerability)
    {
        if (IsDead || (IsInvulnerable && !ignoreDodgeInvulnerability))
            return;

        Current = Mathf.Max(0f, Current - Mathf.Max(0f, amount));
        HealthChanged?.Invoke(Current, Max);

        if (IsDead)
        {
            Died?.Invoke(this, info);

            // UnityEngine.Object 는 ?. 가 fake-null 을 통과시키므로 명시적 비교를 쓴다.
            if (flow != null)
                flow.FailRun();
            return;
        }

        Damaged?.Invoke(this, info);
    }

    /// <summary>
    /// 살아 있는 플레이어의 체력을 회복한다. 실제로 회복된 경우에만 true를 반환하므로
    /// 물약처럼 소모 자원을 쓰는 쪽이 풀피에서 수량을 잘못 차감하지 않을 수 있다.
    /// </summary>
    public bool TryHeal(float amount)
    {
        if (IsDead || amount <= 0f || Current >= Max)
            return false;

        float previous = Current;
        Current = Mathf.Min(Max, Current + amount);
        if (Mathf.Approximately(previous, Current))
            return false;

        HealthChanged?.Invoke(Current, Max);
        return true;
    }

    void ApplyAugmentStats()
    {
        float previousMaximum = Max;
        bool wasDead = IsDead;

        maximumHealthMultiplier = augmentStats != null
            ? augmentStats.MaximumHealthMultiplier
            : 1f;
        float maximumDifference = Max - previousMaximum;
        Current = wasDead
            ? 0f
            : Mathf.Clamp(Current + maximumDifference, 0f, Max);
        HealthChanged?.Invoke(Current, Max);
    }
}
