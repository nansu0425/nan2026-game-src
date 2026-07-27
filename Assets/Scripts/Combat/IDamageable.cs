/// <summary>
/// 피해를 받을 수 있는 모든 것. <b>GAME_DESIGN.md §12-2 가 D1 에 확정한
/// 인터페이스</b>이며, 트랙 A(플레이어)·B(적)가 서로의 구현을 몰라도 이 이름으로
/// 때릴 수 있게 하는 것이 목적이다.
///
/// <para>멤버를 늘리지 않는다 — <see cref="GameState"/> 와 같은 이유로, D1 인터페이스를
/// 넓히는 것은 팀 결정이 필요하다. 체력 조회·사망 이벤트 같은 부가 기능은 각 구현체
/// (<see cref="EnemyHealth"/>, <see cref="PlayerHealth"/>)가 자기 타입으로 노출한다.</para>
/// </summary>
public interface IDamageable
{
    void TakeDamage(float amount, DamageInfo info);
}
