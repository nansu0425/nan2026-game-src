using UnityEngine;

/// <summary>
/// 피해 한 건의 부가 정보. 피해량 자체는 <see cref="IDamageable.TakeDamage"/> 의 첫
/// 인자로 따로 받는다 — GAME_DESIGN.md §12-2 가 D1 에 확정한 시그니처
/// (<c>TakeDamage(float amount, DamageInfo info)</c>)를 그대로 따른 것이다.
///
/// <para>지금은 넉백 방향·피격 이펙트 위치를 구할 최소 정보만 담는다. 필드를 늘리는
/// 것은 D1 인터페이스를 넓히는 일이 아니므로(시그니처는 그대로) 필요해지면 여기에
/// 더한다.</para>
/// </summary>
public readonly struct DamageInfo
{
    /// <summary>피해를 만든 주체. 처치 판정(전리품·처치 수 집계)의 근거가 된다.</summary>
    public readonly GameObject Instigator;

    /// <summary>피해가 발생한 위치. 넉백 방향·피격 이펙트가 여기서 나온다.</summary>
    public readonly Vector3 SourcePosition;

    public DamageInfo(GameObject instigator, Vector3 sourcePosition)
    {
        Instigator = instigator;
        SourcePosition = sourcePosition;
    }
}
