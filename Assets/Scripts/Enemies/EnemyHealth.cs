using System;
using UnityEngine;

/// <summary>
/// 적의 체력과 사망 판정. <see cref="IDamageable"/> 의 적 쪽 구현이다 — 트랙 A 의
/// 공격 코드는 이 타입을 몰라도 <see cref="IDamageable"/> 로 때릴 수 있다(§12-2).
///
/// <para>사망 연출·풀 반환·전리품 드롭은 이 클래스의 일이 아니다.
/// <see cref="Died"/> 를 구독한 쪽(컨트롤러·스포너·나중엔 웨이브 매니저)이 처리한다.</para>
/// </summary>
public sealed class EnemyHealth : MonoBehaviour, IDamageable
{
    /// <summary>체력이 0 이 되는 순간 1회 발행된다. 마지막 피해 정보를 함께 넘긴다.</summary>
    public event Action<EnemyHealth, DamageInfo> Died;
    public event Action<float, float> HealthChanged;

    public float Current { get; private set; }
    public float Max { get; private set; }
    public bool IsDead => Current <= 0f;

    /// <summary>
    /// 스폰(풀에서 꺼낼 때)마다 호출한다. 엘리트 배율(§6-3)은 스폰하는 쪽이 곱해서
    /// 넣는다 — 예: <c>ResetHealth(definition.maxHealth * 5f)</c>.
    /// </summary>
    public void ResetHealth(float maxHealth)
    {
        Max = Mathf.Max(1f, maxHealth);
        Current = Max;
        HealthChanged?.Invoke(Current, Max);
    }

    public void TakeDamage(float amount, DamageInfo info)
    {
        if (IsDead)
            return;

        Current = Mathf.Max(0f, Current - Mathf.Max(0f, amount));
        HealthChanged?.Invoke(Current, Max);

        if (Current <= 0f)
            Died?.Invoke(this, info);
    }
}
