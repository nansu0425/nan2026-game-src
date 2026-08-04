using UnityEngine;

public enum DamageType
{
    Physical,
    Fire,
    Lightning,
}

/// <summary>
/// 피해 한 건의 부가 정보. 피해량 자체는 <see cref="IDamageable.TakeDamage"/> 의 첫
/// 인자로 따로 받는다 — GAME_DESIGN.md §12-2 가 D1 에 확정한 시그니처
/// (<c>TakeDamage(float amount, DamageInfo info)</c>)를 그대로 따른 것이다.
///
/// <para>필드를 늘리는 것은 D1 인터페이스를 넓히는 일이 아니므로(시그니처는 그대로)
/// 필요해지면 여기에 더한다 — <see cref="HitPoint"/>·<see cref="HitDirection"/> 이
/// 그렇게 늘어난 것이다(2026-07-29, 타격 이펙트).</para>
/// </summary>
public readonly struct DamageInfo
{
    /// <summary>피해를 만든 주체. 처치 판정(전리품·처치 수 집계)의 근거가 된다.</summary>
    public readonly GameObject Instigator;

    /// <summary>
    /// 피해가 발생한 위치 — <b>공격의 기준점</b>이다(칼끝 · 파동 중심 · 충격파 원점).
    /// "어느 쪽에서 왔는가"만 알면 되는 곳(넉백 방향 등)에 쓴다.
    ///
    /// <para>⚠ <b>맞은 자리가 아니다.</b> 칼끝은 적을 지나쳐 허공에 있을 수 있고,
    /// 광역기는 여러 적에게 <b>같은 한 점</b>을 넘긴다. 타격 지점이 필요하면
    /// <see cref="HitPoint"/> 를 쓸 것.</para>
    /// </summary>
    public readonly Vector3 SourcePosition;

    /// <summary>
    /// <b>실제로 닿은 자리.</b> 때린 쪽이 맞은 콜라이더에서 뽑아 넘긴다 — 타격
    /// 이펙트가 몸에서 튀려면 이 값이 있어야 한다.
    ///
    /// <para>넘기지 않은 경로(적의 공격 등)에서는 <see cref="SourcePosition"/> 과
    /// 같은 값이다. 받는 쪽은 <see cref="HasContact"/> 로 구분한다.</para>
    /// </summary>
    public readonly Vector3 HitPoint;

    /// <summary>
    /// <b>타격이 진행한 방향</b>(정규화). 칼이면 휘두른 궤적의 방향, 파동이면 파동이
    /// 나아간 방향, 충격파면 원점에서 바깥쪽이다.
    ///
    /// <para><b>표면 법선이 아니다.</b> 스파크를 <b>칼이 지나간 쪽으로</b> 튀게 하는
    /// 것이 목적이라, 맞은 면의 법선보다 이쪽이 타격감에 직결된다. 없으면
    /// <see cref="Vector3.zero"/>.</para>
    /// </summary>
    public readonly Vector3 HitDirection;

    /// <summary>적 피격음처럼 피해 속성에 따라 달라지는 피드백의 기준.</summary>
    public readonly DamageType Type;

    /// <summary>지속 피해 틱처럼 별도의 피격음을 내지 않아야 하는 피해인지.</summary>
    public readonly bool SuppressHitAudio;

    /// <summary>피격 효과음은 내되 적의 피격 음성은 생략해야 하는지.</summary>
    public readonly bool SuppressHitVocal;

    /// <summary>지속 피해처럼 적의 피격 경직을 발생시키지 않아야 하는지.</summary>
    public readonly bool SuppressHitReaction;

    /// <summary>때린 쪽이 접촉 정보를 실제로 채웠는가.</summary>
    public bool HasContact => HitDirection.sqrMagnitude > 0.0001f;

    /// <summary>접촉 정보 없이 기준점만 넘기는 경로용.</summary>
    public DamageInfo(GameObject instigator, Vector3 sourcePosition)
        : this(instigator, sourcePosition, sourcePosition, Vector3.zero)
    {
    }

    public DamageInfo(
        GameObject instigator,
        Vector3 sourcePosition,
        Vector3 hitPoint,
        Vector3 hitDirection)
        : this(
            instigator,
            sourcePosition,
            hitPoint,
            hitDirection,
            DamageType.Physical,
            false)
    {
    }

    public DamageInfo(
        GameObject instigator,
        Vector3 sourcePosition,
        Vector3 hitPoint,
        Vector3 hitDirection,
        DamageType type,
        bool suppressHitAudio = false,
        bool suppressHitVocal = false,
        bool suppressHitReaction = false)
    {
        Instigator = instigator;
        SourcePosition = sourcePosition;
        HitPoint = hitPoint;
        HitDirection = hitDirection.sqrMagnitude > 0.0001f
            ? hitDirection.normalized
            : Vector3.zero;
        Type = type;
        SuppressHitAudio = suppressHitAudio;
        SuppressHitVocal = suppressHitVocal;
        SuppressHitReaction = suppressHitReaction;
    }
}
