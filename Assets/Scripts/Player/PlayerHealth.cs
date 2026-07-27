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
public sealed class PlayerHealth : MonoBehaviour, IDamageable
{
    [SerializeField, Min(1f)] float maxHealth = 100f;

    [Tooltip("연결하면 사망 시 FailRun 을 부른다 (없어도 동작)")]
    [SerializeField] GameFlowController flow;

    /// <summary>(현재 체력, 최대 체력). HUD(트랙 C)가 구독할 자리.</summary>
    public event Action<float, float> HealthChanged;

    public float Current { get; private set; }
    public float Max => maxHealth;
    public bool IsDead => Current <= 0f;

    void Awake()
    {
        ResetHealth();
    }

    /// <summary>재시작(§8-2) 시 호출한다 — 씬 재로드 없이 상태만 초기화하는 방식.</summary>
    public void ResetHealth()
    {
        Current = maxHealth;
        HealthChanged?.Invoke(Current, maxHealth);
    }

    public void TakeDamage(float amount, DamageInfo info)
    {
        if (IsDead)
            return;

        Current = Mathf.Max(0f, Current - Mathf.Max(0f, amount));
        HealthChanged?.Invoke(Current, maxHealth);

        // UnityEngine.Object 는 ?. 가 fake-null 을 통과시키므로 명시적 비교를 쓴다.
        if (IsDead && flow != null)
            flow.FailRun();
    }
}
