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

    /// <summary>
    /// <b>살아남은</b> 피격마다 발행된다 — 치명타에서는 <see cref="Died"/> 만 나가고
    /// 이것은 나가지 않는다. 둘이 함께 나가면 사망 연출 위에 피격 연출이 겹쳐,
    /// 죽는 순간에만 모션이 튄다.
    ///
    /// <para><see cref="HealthChanged"/> 로 대신할 수 없다 — 그쪽은 수치만 넘기므로
    /// 체력바는 그릴 수 있어도 <b>어디서 맞았는지</b>를 모른다. 피격 반응(모션 방향·
    /// 플래시·넉백)은 <see cref="DamageInfo"/> 가 있어야 한다.</para>
    /// </summary>
    public event Action<EnemyHealth, DamageInfo> Damaged;

    public event Action<float, float> HealthChanged;

    public float Current { get; private set; }
    public float Max { get; private set; }
    public bool IsDead => Current <= 0f;
    public bool IsInvulnerable { get; private set; }
    public float DamageTakenMultiplier { get; private set; } = 1f;

    /// <summary>
    /// 스폰(풀에서 꺼낼 때)마다 호출한다. 엘리트 배율(§6-3)은 스폰하는 쪽이 곱해서
    /// 넣는다 — 예: <c>ResetHealth(definition.maxHealth * 5f)</c>.
    /// </summary>
    public void ResetHealth(float maxHealth)
    {
        Max = Mathf.Max(1f, maxHealth);
        Current = Max;
        DamageTakenMultiplier = 1f;
        IsInvulnerable = false;
        HealthChanged?.Invoke(Current, Max);
    }

    /// <summary>
    /// Runtime damage-received modifier. Normal enemies leave this at 1; boss
    /// groggy windows can raise it without teaching every attack about boss types.
    /// </summary>
    public void SetDamageTakenMultiplier(float multiplier) =>
        DamageTakenMultiplier = Mathf.Max(0f, multiplier);

    public void SetInvulnerable(bool invulnerable) =>
        IsInvulnerable = invulnerable;

    public void TakeDamage(float amount, DamageInfo info)
    {
        if (IsDead || IsInvulnerable)
            return;

        float appliedDamage = Mathf.Max(0f, amount) * DamageTakenMultiplier;
        Current = Mathf.Max(0f, Current - appliedDamage);
        HealthChanged?.Invoke(Current, Max);

        if (Current <= 0f)
        {
            Died?.Invoke(this, info);
            return;
        }

        Damaged?.Invoke(this, info);
    }
}
