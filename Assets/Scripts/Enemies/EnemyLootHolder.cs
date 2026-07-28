using UnityEngine;

/// <summary>
/// "이 적이 전리품을 들고 있는가" 플래그. GAME_DESIGN.md §5-2 의 사전 배정 규칙 —
/// 전리품은 확률 드롭이 아니라 <b>스테이지 시작 시 스폰 목록에서 dropCount 마리를
/// 골라 표시</b>하는 방식이고, 이 컴포넌트가 그 표시가 붙는 자리다.
///
/// <para>배정하는 쪽(<see cref="PlacedEnemyManager"/>)이 스테이지 시작 시 <see cref="HasLoot"/> 를 켜고,
/// 사망 처리하는 쪽이 켜져 있으면 전리품을 떨군다. 이 컴포넌트 자체는 아무 로직도
/// 갖지 않는다 — 컨트롤러와 분리해 둔 것은 배정 로직이 적의 행동 코드를 건드리지
/// 않게 하기 위해서다.</para>
/// </summary>
public sealed class EnemyLootHolder : MonoBehaviour
{
    public bool HasLoot { get; set; }
}
