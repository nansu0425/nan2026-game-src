/// <summary>
/// 피해 수신자가 일시적으로 모든 피해를 무시하는지 노출한다.
/// 투사체처럼 "피해가 들어가지 않으면 명중 처리도 하지 않아야 하는" 공격이
/// 수신자의 구체 타입을 몰라도 판정할 수 있게 하는 선택적 계약이다.
/// </summary>
public interface IDamageImmunity
{
    bool IsInvulnerable { get; }
}
