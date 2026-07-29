using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// <see cref="PlayerEnemyBlocker"/> 가 <b>이번만은 밀어내지 말아야 할</b> 콜라이더
/// 목록. 밀어내는 쪽과 예외를 요구하는 쪽을 <b>서로 모르게</b> 잇는 것이 전부다.
///
/// <para><b>왜 이렇게까지 하는가</b> — 블로커는 "적 쪽 타입을 전혀 참조하지 않는다,
/// 레이어와 거리만 본다"를 계약으로 못 박아 뒀고(§12-1 에서 플레이어는 트랙 A 소유),
/// 그 계약 덕에 트랙 A 가 구현을 갈아치워도 적 코드가 안 깨진다. 돌진형 하나 때문에
/// 블로커가 <c>EnemyController</c> 를 알게 만들면 그 독립성이 사라진다.</para>
///
/// <para><b>왜 콜라이더를 트리거로 바꾸지 않는가</b> — 블로커의 질의는 트리거를
/// 무시하므로 그 방법이 더 짧다. 그런데 <b>플레이어 공격의 검출도 트리거를 무시한다</b>
/// (<c>DarkKnightPrimaryAttackCombat</c> · <c>DarkKnightESkillCombat</c> 모두
/// <c>QueryTriggerInteraction.Ignore</c>). 그러면 돌진 중인 적을 <b>때릴 수 없게</b>
/// 되어, 돌진을 정면으로 받아치는 선택지가 통째로 사라진다.</para>
///
/// <para>등록·해제는 <b>쌍으로</b> 부른다. 해제를 빠뜨린 콜라이더는 영영 안 밀리므로,
/// 등록한 쪽이 사망·풀 반환 경로에서도 반드시 내려야 한다.</para>
/// </summary>
public static class PlayerBlockerExemptions
{
    static readonly HashSet<Collider> Exempt = new();

    /// <summary>
    /// "Enter Play Mode Options" 로 도메인 리로드를 끄면 static 목록이 이전 플레이의
    /// 파괴된 콜라이더를 물고 있다. 재생 시작마다 비운다
    /// (<see cref="EnemySeparation"/> 과 같은 이유).
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Reset() => Exempt.Clear();

    public static void Set(Collider collider, bool exempt)
    {
        if (collider == null)
            return;

        if (exempt)
            Exempt.Add(collider);
        else
            Exempt.Remove(collider);
    }

    public static bool Contains(Collider collider) =>
        Exempt.Count > 0 && Exempt.Contains(collider);
}
