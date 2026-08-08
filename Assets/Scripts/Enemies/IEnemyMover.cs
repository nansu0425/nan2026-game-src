using UnityEngine;

/// <summary>
/// 적 이동의 추상화. <see cref="EnemyController"/> 는 이것만 보고, 실제로 NavMesh 를
/// 쓰는지는 모른다.
///
/// <para><b>왜 인터페이스로 한 겹 씌우는가</b> — 맵 높이차의 성격에 따라 NavMesh 가
/// 필요한지가 갈리는데(GAME_DESIGN.md §6-5), 그 판단(§14-2)은 지형 프로토타입이 나와야
/// 내릴 수 있다. 완만한 지형이면 "직진 추적 + 접지 raycast"가 훨씬 싸므로, 그쪽으로
/// 결론 나면 <see cref="NavMeshEnemyMover"/> 대신 직진 구현체를 붙이면 되고
/// 컨트롤러는 바뀌지 않는다. <b>어느 쪽이든 갱신 분산 규칙은 그대로 적용한다</b>(§6-5).</para>
/// </summary>
public interface IEnemyMover
{
    /// <summary>이 대상을 계속 쫓는다. 경로 갱신 주기는 구현체가 알아서 통제한다.</summary>
    void StartChasing(Transform target);

    /// <summary>제자리에 멈춘다(공격 중·사망). 추격 대상 기억은 유지된다.</summary>
    void StopMoving();

    /// <summary>멈춘 상태에서 추격을 재개한다.</summary>
    void ResumeMoving();

    /// <summary>
    /// NavMesh 회피 계산을 포함한 외부 이동이 Transform 에 반영되지 않도록 위치를
    /// 고정한다. 기절·사망처럼 다른 적에게 밀려서도 안 되는 상태에서 사용한다.
    /// </summary>
    void SetPositionLocked(bool locked);

    /// <summary>이동 속도를 설정한다. 스폰 시 <see cref="EnemyDefinition.moveSpeed"/> 를 넣는다.</summary>
    void SetMoveSpeed(float speed);

    /// <summary>
    /// 조향을 끄고 <paramref name="worldDirection"/> 방향으로 <b>직선</b> 돌진한다.
    /// 방향은 여기서 한 번 받은 것이 전부이며 <b>대상을 따라가지 않는다</b>.
    ///
    /// <para><b>왜 목적지가 아니라 방향인가</b> — 목적지를 주면 NavMesh 가 장애물을
    /// 피해 경로를 <b>곡선으로</b> 만든다. 그러면 예비 동작 동안 지면에 그려 준 직선
    /// 텔레그래프와 실제 궤적이 어긋나 <b>옆으로 비키는 것이 정답이 아니게 된다</b>.
    /// 돌진형이 피할 수 있는 공격인 근거가 통째로 무너진다(GAME_DESIGN.md §6-3).</para>
    ///
    /// <para>벽은 구현체가 막는다 — 방향은 고정이되 벽을 통과하지는 않는다.
    /// <paramref name="ignoreAgents"/> 는 벽은 유지하면서 다른 NavMeshAgent 만
    /// 관통해야 하는 돌진에 사용한다.</para>
    /// </summary>
    void StartCharging(
        Vector3 worldDirection, float speed, bool ignoreAgents = false);

    /// <summary>
    /// NavMesh 경로를 따라 목적지까지 전력 돌진한다. <see cref="StartCharging"/> 과
    /// 달리 <b>장애물을 돌아간다</b> — 지면 직선 텔레그래프가 없는 근접 진입기
    /// (대시 스윙류)용이며, 직선 궤적이 약속된 돌진에는 쓰면 안 된다.
    ///
    /// <para><paramref name="arrivalDistance"/> 반경 안에 들어오면 도달로 판정한다.
    /// 경로가 막혀 더 진행하지 못하는 경우에도 짧은 유예 후 도달로 처리한다 —
    /// 호출자의 패턴 진행이 벽에 낀 채 멈추지 않게 하기 위해서다.
    /// <paramref name="ignoreAgents"/> 는 경로상의 다른 NavMeshAgent 회피만 끈다.</para>
    /// </summary>
    void StartChargingTo(
        Vector3 worldDestination, float speed, float arrivalDistance = 0f,
        bool ignoreAgents = false);

    /// <summary>
    /// 진행 중인 경로 추종 돌진의 목적지를 갱신한다(추적 돌진용). 매 프레임 불러도
    /// 되며, 재탐색 비용 통제는 구현체가 맡는다. 경로 추종 돌진 중이 아니면
    /// 아무 일도 하지 않는다.
    /// </summary>
    void UpdateChargeDestination(Vector3 worldDestination);

    bool HasReachedChargeDestination { get; }

    /// <summary>
    /// 돌진을 끝낸다. 멈추기만 하며 추격을 재개하지는 않는다 —
    /// 후딜(무방비)이 끝난 뒤 <see cref="ResumeMoving"/> 을 부르는 것은 호출자 몫이다.
    /// </summary>
    void StopCharging();

    /// <summary>
    /// 지금 실제로 움직이는 평면 속도(m/s). <see cref="EnemyAnimator"/> 가 로코모션
    /// 블렌드에 쓴다 — 목표 속도가 아니라 <b>실제 속도</b>여야 벽에 막혔을 때 제자리
    /// 걸음을 하지 않는다.
    /// </summary>
    float CurrentPlanarSpeed { get; }

    /// <summary>
    /// 대상으로부터 <b>얼마나 떨어진 곳까지 갈 것인가</b>. 대상의 발밑이 아니라 이
    /// 거리만큼 떨어진 지점을 목적지로 삼게 한다.
    ///
    /// <para><b>왜 필요한가</b> — 모든 적이 대상의 같은 한 점을 목적지로 잡으면, 앞의
    /// 적이 그 직선을 막았을 때 뒤의 적은 <b>옆이 비어 있어도 돌아가지 않는다.</b>
    /// 자기 목적지 방향이 여전히 앞이기 때문이다. 그 결과 한 줄로 늘어서 뒤통수만
    /// 보고 서 있게 된다.</para>
    /// </summary>
    void SetDesiredDistance(float distance);

    /// <summary>
    /// 목적지를 대상 주위로 이 각도(도)만큼 돌린다. 양수는 반시계.
    ///
    /// <para><b>왜 밀어내기가 아니라 목적지인가</b> — <see cref="Nudge"/> 는 에이전트가
    /// 경로를 따라 스스로 움직이는 중에는 같은 프레임에 상쇄된다. 조향이 이기기
    /// 때문이다. 그래서 <b>멈춰 있는 적</b>(공격 중)에는 듣지만 <b>추격 중인 적</b>에는
    /// 듣지 않는다. 빈 자리를 찾아가는 것은 추격 중에 일어나야 하므로, 미는 대신
    /// <b>가려는 곳을 바꿔</b> 에이전트가 스스로 길을 찾게 한다.</para>
    /// </summary>
    void SetRingAngleOffset(float degrees);

    /// <summary>
    /// 위치를 순간이동으로 재설정한다. 풀에서 꺼낼 때 반드시 이걸 쓴다 — transform 을
    /// 직접 옮기면 에이전트와 어긋난다(§6-5 의 에이전트 재사용 규칙).
    /// </summary>
    void Warp(Vector3 position);

    /// <summary>
    /// 이 적이 <b>얼마나 잘 비켜 주는가</b>. 값이 <b>작을수록 우선순위가 높아</b> 남들이
    /// 피해 간다(0~99).
    ///
    /// <para><b>공격 중인 적이 밀려나면 안 된다.</b> 자리를 잡고 때리는 적은 그 자리의
    /// 주인이고, 늦게 온 적이 빈 자리를 찾아가는 것이
    /// <see cref="EnemySeparation"/> 의 전제다. 그래서 공격 중에는 우선순위를 높이고
    /// 추격 중에는 낮춘다.</para>
    ///
    /// <para><b>손으로 짠 밀어내기를 걷어내고 이걸 쓴다.</b> 질량 역비를 직접 계산하는
    /// 것과 같은 개념인데, 이쪽은 <b>이미 스티어링 안에 들어 있어</b> 조향과 싸우지
    /// 않는다. 별도로 미는 방식은 추격 중인 적에게 상쇄돼 듣지 않았다.</para>
    /// </summary>
    void SetAvoidancePriority(int priority);
}
