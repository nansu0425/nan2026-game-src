using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// <see cref="IEnemyMover"/> 의 NavMesh 구현. 수십 마리의 <c>NavMeshAgent</c> 는
/// WebGL 에서 비싸므로, GAME_DESIGN.md §6-5 의 비용 통제 규칙을 이 클래스가 전부
/// 떠안는다 — 컨트롤러·스포너는 이 규칙의 존재를 몰라도 된다.
///
/// <list type="bullet">
/// <item><b>경로 갱신 분산</b>: 매 프레임 <c>SetDestination</c> 금지. 기본 0.3초 간격,
/// 인스턴스마다 시작 시점을 어긋나게 해 재계산이 한 프레임에 몰리지 않게 한다.</item>
/// <item><b>거리별 갱신 티어</b>: 대상과 먼 적은 갱신 주기를 늘린다 — 멀리 있는 적의
/// 경로 정밀도는 체감되지 않는다.</item>
/// <item><b>회피 품질 하향</b>: 기본 None. 적끼리 겹침은 나중에 가벼운 밀어내기
/// (separation)로 별도 처리한다 — NavMesh 회피 연산이 에이전트 비용의 큰 부분이다.</item>
/// </list>
///
/// <para>맵은 에디터에서 사전 베이크한다(§6-5 — 런타임 베이크 없음). 베이크가 없는
/// 씬에서는 에이전트가 NavMesh 에 올라가지 못하므로 경고를 남기고 가만히 있는다.</para>
/// </summary>
[RequireComponent(typeof(NavMeshAgent))]
public sealed class NavMeshEnemyMover : MonoBehaviour, IEnemyMover
{
    [Header("갱신 분산 (§6-5)")]
    [SerializeField, Min(0.05f)] float repathInterval = 0.3f;

    [Tooltip("대상과 이 거리보다 멀면 갱신 주기를 배수만큼 늘린다")]
    [SerializeField, Min(1f)] float farDistance = 15f;
    [SerializeField, Min(1f)] float farIntervalMultiplier = 2.5f;

    [Tooltip("한 번에 고리를 따라 도는 각도 상한(도). 목적지를 반대편에 바로 찍으면 " +
             "최단 경로가 대상을 관통해 지나간다 — NavMesh 는 플레이어의 존재를 모른다. " +
             "끊어 돌면 경로가 고리에 붙어 비껴간다. 60도면 경로가 중심에서 " +
             "반지름×cos30° = 0.87배 만큼 떨어지므로, 고리 1.36m 기준 1.18m 로 " +
             "플레이어 반경 합(1.0m)을 넘긴다")]
    [SerializeField, Range(15f, 180f)] float maxRingStepAngle = 60f;

    [Header("회피 (§6-5)")]
    [Tooltip("겹침을 손으로 밀어내는 대신 에이전트 회피에 맡긴다. Low 는 에이전트당 " +
             "이웃 4마리만 고려하며 네이티브로 돈다 — 같은 일을 C# 전수 비교로 하면 " +
             "40마리에 프레임당 1600회다. 비용은 D6 WebGL 실측으로 확정한다(§14-5)")]
    [SerializeField] ObstacleAvoidanceType obstacleAvoidance =
        ObstacleAvoidanceType.LowQualityObstacleAvoidance;

    static int nextInstanceIndex;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetRuntimeState()
    {
        nextInstanceIndex = 0;
    }

    NavMeshAgent agentField;
    Transform target;
    int instanceIndex;
    float nextRepathAt;
    float desiredDistance;
    float ringAngleOffset;
    bool warnedOffNavMesh;

    /// <summary>
    /// 돌진 중인가. <see cref="moving"/> 과 <b>별개의 축</b>이다 — 돌진은 에이전트의
    /// 조향을 끈 채 우리가 직접 변위를 넣는 이동이라, 조향이 켜진 평소 이동과 같은
    /// 플래그로 다룰 수 없다.
    /// </summary>
    bool charging;
    Vector3 chargeDirection;
    float chargeSpeed;
    Vector3 chargeDestination;
    bool chargeUsesDestination;
    bool chargeDestinationReached;

    /// <summary>
    /// 목적지 돌진이 NavMesh 경로를 따라가는가. 켜져 있으면 조향(에이전트가 경로를
    /// 계산해 스스로 이동·회전)을 쓰고, 꺼져 있으면 기존처럼 직선 변위를 넣는다.
    /// </summary>
    bool chargeFollowsPath;
    float chargeArrivalDistance = ChargeArrivalDistance;
    float chargeStuckSince = -1f;
    bool chargeTuningSaved;
    float preChargeSpeed;
    float preChargeAngularSpeed;
    float preChargeAcceleration;
    float preChargeStoppingDistance;
    float preChargeRadius;
    int preChargeAvoidancePriority;
    ObstacleAvoidanceType preChargeObstacleAvoidance;
    const float ChargeArrivalDistance = 0.025f;

    /// <summary>경로가 막혀 이 시간 동안 진행이 없으면 도달로 간주한다.</summary>
    const float ChargeStuckTimeout = 0.4f;

    float chargeNextRepathAt;

    /// <summary>마지막으로 SetDestination 에 실제로 넘긴 지점. 재탐색 필요 판정은
    /// 이것과 비교해야 한다 — 갱신되는 chargeDestination 과 비교하면 프레임당
    /// 이동량(수 cm)만 보게 되어 문턱을 영영 못 넘는다.</summary>
    Vector3 chargeLastPathDestination;

    /// <summary>추적 돌진의 재탐색 간격. 일반 추격(0.3초)보다 짧아야 따라붙는
    /// 맛이 살지만, 매 프레임 SetDestination 은 §6-5 위반이다.</summary>
    const float ChargeRepathInterval = 0.15f;

    /// <summary>목적지가 이만큼도 안 움직였으면 재탐색하지 않는다.</summary>
    const float ChargeRepathMinMove = 0.25f;

    public bool HasReachedChargeDestination =>
        chargeUsesDestination && chargeDestinationReached;

    /// <summary>이만큼(도) 넘게 각도가 바뀌어야 즉시 재탐색한다.</summary>
    const float RepathAngleThreshold = 12f;

    /// <summary>
    /// <b>우리가 의도한</b> 이동 여부. <see cref="NavMeshAgent.isStopped"/> 를 직접 믿지
    /// 않는 이유는 그 플래그가 에이전트 쪽 사정으로 되돌아가기 때문이다 — 경로가 새로
    /// 설정되거나 초기화되면 정지가 풀린다. 그러면 <see cref="EnemyController"/> 는 공격
    /// 상태인데 에이전트만 계속 걸어와 <b>플레이어에게 달라붙는다.</b>
    ///
    /// <para>그래서 이 값을 진실로 두고 <see cref="Update"/> 에서 매 프레임 다시
    /// 강제한다.</para>
    /// </summary>
    bool moving;
    bool positionLocked;

    /// <summary>
    /// 에이전트. <b><see cref="Awake"/> 를 기다리지 않는다</b> —
    /// <see cref="PlacedEnemyManager"/> 는 스테이지 루트가 켜지는 <b>그 프레임</b>에
    /// <see cref="IEnemyMover"/> 를 호출하는데, 매니저는 켜지는 계층의 <b>위쪽</b>에
    /// 있어서 그쪽 <c>OnEnable</c> 이 이 컴포넌트의 <c>Awake</c> 보다 먼저 온다.
    ///
    /// <para>실제로 스테이지 3 의 적 15마리가 이 순서에 걸려
    /// <see cref="SetMoveSpeed"/> 에서 <c>NullReferenceException</c> 을 냈다. 예외가
    /// <c>SetActive</c> 경계를 넘어 <c>BattleStageAreas</c> 로 보고되는 바람에 증상은
    /// "스테이지 3 의 적이 통째로 초기화되지 않는다"로 나타났다(2026-07-29).</para>
    /// </summary>
    NavMeshAgent agent
    {
        get
        {
            if (agentField == null)
                InitializeAgent();

            return agentField;
        }
    }

    void Awake()
    {
        InitializeAgent();
    }

    void InitializeAgent()
    {
        if (agentField != null)
            return;

        agentField = GetComponent<NavMeshAgent>();
        agentField.obstacleAvoidanceType = obstacleAvoidance;

        // 같은 프레임에 스폰된 무리가 같은 프레임에 재계산하지 않도록 시작 시점을
        // 인스턴스마다 어긋나게 한다.
        instanceIndex = nextInstanceIndex++;
        nextRepathAt = Time.time +
            repathInterval * (instanceIndex % 7) / 7f;
    }

    void Update()
    {
        if (positionLocked)
            return;

        // 돌진은 대상과 무관하게 끝까지 간다 — 아래의 target 검사보다 먼저 와야 하고,
        // isStopped 재강제(조향 복구)에 걸려도 안 된다.
        if (charging)
        {
            UpdateCharge();
            return;
        }

        if (target == null)
            return;

        if (!agent.isOnNavMesh)
        {
            WarnOffNavMeshOnce();
            return;
        }

        // 플래그가 되돌아갔을 수 있으므로 의도를 매 프레임 다시 밀어 넣는다.
        agent.isStopped = !moving;

        if (!moving)
            return;

        if (Time.time < nextRepathAt)
            return;

        float distance = Vector3.Distance(
            transform.position, target.position);
        float interval = distance > farDistance
            ? repathInterval * farIntervalMultiplier
            : repathInterval;
        nextRepathAt = Time.time + interval;

        agent.SetDestination(GetRingDestination());
    }

    /// <summary>
    /// 대상 주위 <see cref="desiredDistance"/> 반경 고리 위에서, <b>지금 자기가 서 있는
    /// 방향</b>에 해당하는 지점을 돌려준다.
    ///
    /// <para>목적지를 대상의 한 점으로 두면 모두가 같은 줄에 선다. 고리로 바꾸면 각자
    /// <b>접근해 온 방향</b>의 지점을 노리므로 자연히 흩어지고, 밀어내기
    /// (<see cref="EnemySeparation"/>)가 옆으로 밀 때마다 방향이 갱신돼 <b>고리를 따라
    /// 미끄러지며 빈 자리를 채운다.</b></para>
    ///
    /// <para>대상과 거의 겹쳤을 때는 방향을 정할 수 없으므로 대상 위치를 그대로 쓴다 —
    /// 그 거리면 이미 공격 사거리 안이라 목적지가 무의미하다.</para>
    /// </summary>
    Vector3 GetRingDestination()
    {
        if (desiredDistance <= 0f)
            return target.position;

        Vector3 fromTarget = transform.position - target.position;
        fromTarget.y = 0f;

        if (fromTarget.sqrMagnitude <= 0.0001f)
            return target.position;

        // 목적지를 한 번에 반대편까지 찍지 않는다. 남은 각도가 크면 이번 구간만큼만
        // 돌고, 다음 갱신에서 이어 돈다 — 그래야 경로가 고리를 따라 흐른다.
        float step = Mathf.Clamp(
            ringAngleOffset, -maxRingStepAngle, maxRingStepAngle);

        Vector3 direction = Quaternion.AngleAxis(
            step, Vector3.up) * fromTarget.normalized;

        return target.position + direction * desiredDistance;
    }

    public void StartChasing(Transform chaseTarget)
    {
        target = chaseTarget;
        ResumeMoving();
    }

    /// <summary>
    /// 제자리에 세운다. <b><see cref="NavMeshAgent.ResetPath"/> 를 부르지 않는다</b> —
    /// 정지 플래그를 되돌리는 원인이었고, 경로를 버리면 다시 움직일 때 재계산이 끝날
    /// 때까지 한 박자 멈칫한다. 경로는 그대로 두고 진행만 막는다.
    ///
    /// <para>속도를 직접 0으로 만드는 이유는 <b>감속 코스팅</b> 때문이다. 가속도가
    /// 유한하므로 플래그만 세우면 미끄러지며 사거리 안쪽으로 더 파고든다.</para>
    /// </summary>
    public void StopMoving()
    {
        moving = false;

        // 돌진도 함께 끊는다. 사망이 이 경로를 타는데, 여기서 안 끊으면
        // 시체가 초속 12m 로 계속 미끄러진다.
        charging = false;
        chargeSpeed = 0f;
        chargeFollowsPath = false;
        RestoreChargeAgentTuning();

        if (!agent.isOnNavMesh)
            return;

        agent.isStopped = true;
        agent.velocity = Vector3.zero;
    }

    public void ResumeMoving()
    {
        moving = true;

        if (!positionLocked && agent.isOnNavMesh)
            agent.isStopped = false;
    }

    public void SetPositionLocked(bool locked)
    {
        if (positionLocked == locked)
            return;

        positionLocked = locked;
        if (locked)
        {
            StopMoving();

            if (agent.enabled && agent.isOnNavMesh)
            {
                agent.isStopped = true;
                agent.velocity = Vector3.zero;
                agent.nextPosition = transform.position;
            }

            // isStopped 만으로는 주변 NavMeshAgent 의 회피 계산에 의해 Transform 이
            // 밀릴 수 있다. 내부 시뮬레이션은 유지하되 위치 반영만 차단한다.
            if (agent.enabled)
                agent.updatePosition = false;

            return;
        }

        if (!agent.enabled)
            return;

        // 잠긴 동안 내부 nextPosition 이 회피 계산으로 이동했을 수 있으므로 현재
        // Transform 에 다시 맞춘 뒤 위치 동기화를 복구한다.
        if (agent.isOnNavMesh)
            agent.nextPosition = transform.position;

        agent.updatePosition = true;
    }

    public void SetMoveSpeed(float speed)
    {
        agent.speed = speed;
    }

    /// <summary>
    /// 조향을 끄고 직접 변위를 넣는 모드로 들어간다.
    ///
    /// <para><b><see cref="NavMeshAgent.Move"/> 를 쓰는 이유</b> — transform 을 직접
    /// 옮기면 에이전트와 어긋나고, 목적지를 주면 경로가 곡선이 된다. <c>Move</c> 는
    /// 우리가 준 변위를 <b>NavMesh 면으로 투영</b>해 주므로 방향은 우리 것이면서
    /// 벽·낭떠러지는 Unity 가 막아 준다.</para>
    /// </summary>
    public void StartCharging(
        Vector3 worldDirection, float speed, bool ignoreAgents = false)
    {
        Vector3 flat = worldDirection;
        flat.y = 0f;

        if (flat.sqrMagnitude <= 0.0001f)
        {
            Debug.LogWarning(
                "[Enemy] 돌진 방향이 비어 있습니다. 돌진을 시작하지 않습니다.", this);
            return;
        }

        chargeDirection = flat.normalized;
        chargeSpeed = Mathf.Max(0f, speed);
        charging = true;
        chargeUsesDestination = false;
        chargeDestinationReached = false;

        // 조향이 우리 변위와 싸우지 않도록 완전히 끈다. moving 을 내리는 것은
        // Update 최상단 분기가 돌진을 먼저 처리하므로 형식적이지만, 돌진이 끝난 뒤
        // ResumeMoving 을 부르지 않으면 안 움직인다는 사실을 상태로 남겨 둔다.
        moving = false;

        SaveChargeAgentTuning();
        if (ignoreAgents)
        {
            // NavMesh 경계 투영은 유지하고, 다른 적에 대한 로컬 회피만 끈다.
            agent.obstacleAvoidanceType =
                ObstacleAvoidanceType.NoObstacleAvoidance;
            agent.radius = 0f;
            agent.avoidancePriority = 99;
        }

        if (!agent.isOnNavMesh)
            return;

        agent.isStopped = true;
        agent.velocity = Vector3.zero;
    }

    public void StartChargingTo(
        Vector3 worldDestination, float speed, float arrivalDistance = 0f,
        bool ignoreAgents = false)
    {
        Vector3 flat = worldDestination - transform.position;
        flat.y = 0f;
        chargeDestination = worldDestination;
        chargeDestination.y = transform.position.y;
        chargeUsesDestination = true;
        chargeFollowsPath = true;
        chargeArrivalDistance =
            Mathf.Max(ChargeArrivalDistance, arrivalDistance);
        chargeDestinationReached = flat.sqrMagnitude <=
            chargeArrivalDistance * chargeArrivalDistance;
        chargeStuckSince = -1f;

        if (chargeDestinationReached)
        {
            charging = true;
            chargeSpeed = 0f;
            moving = false;
            if (agent.isOnNavMesh)
            {
                agent.isStopped = true;
                agent.velocity = Vector3.zero;
            }
            return;
        }

        chargeDirection = flat.normalized;
        chargeSpeed = Mathf.Max(0f, speed);
        charging = true;
        moving = false;
        if (!agent.isOnNavMesh)
            return;

        // 돌진답게 붙도록 조향 수치를 끌어올린다. 원래 값은 돌진이 끝날 때 복구한다.
        SaveChargeAgentTuning();
        if (ignoreAgents)
        {
            // 정적 장애물 경로 탐색은 유지하고, 다른 적에 대한 로컬 회피만 끈다.
            agent.obstacleAvoidanceType =
                ObstacleAvoidanceType.NoObstacleAvoidance;
            agent.radius = 0f;
            agent.avoidancePriority = 99;
        }
        agent.speed = chargeSpeed;
        agent.angularSpeed = Mathf.Max(agent.angularSpeed, 720f);
        agent.acceleration = Mathf.Max(agent.acceleration, chargeSpeed * 10f);
        agent.stoppingDistance = 0f;
        agent.isStopped = false;
        agent.SetDestination(chargeDestination);
        chargeLastPathDestination = chargeDestination;
        chargeNextRepathAt = Time.time + ChargeRepathInterval;
    }

    public void UpdateChargeDestination(Vector3 worldDestination)
    {
        if (!charging || !chargeFollowsPath || chargeDestinationReached)
            return;

        worldDestination.y = transform.position.y;
        chargeDestination = worldDestination;

        Vector3 moved = worldDestination - chargeLastPathDestination;
        moved.y = 0f;
        if (Time.time < chargeNextRepathAt ||
            moved.sqrMagnitude < ChargeRepathMinMove * ChargeRepathMinMove)
            return;

        if (!agent.isOnNavMesh)
            return;

        chargeNextRepathAt = Time.time + ChargeRepathInterval;
        chargeLastPathDestination = chargeDestination;
        agent.SetDestination(chargeDestination);
    }

    void UpdateCharge()
    {
        if (!agent.isOnNavMesh)
        {
            WarnOffNavMeshOnce();
            return;
        }

        if (chargeUsesDestination)
        {
            if (chargeFollowsPath)
            {
                UpdateNavCharge();
                return;
            }

            Vector3 remaining = chargeDestination - transform.position;
            remaining.y = 0f;
            float distance = remaining.magnitude;
            if (distance <= ChargeArrivalDistance)
            {
                chargeDestinationReached = true;
                chargeSpeed = 0f;
                agent.velocity = Vector3.zero;
                return;
            }

            float step = Mathf.Min(chargeSpeed * Time.deltaTime, distance);
            agent.Move(remaining.normalized * step);
            return;
        }

        agent.Move(chargeDirection * (chargeSpeed * Time.deltaTime));
    }

    void UpdateNavCharge()
    {
        if (chargeDestinationReached)
            return;

        if (agent.pathPending)
        {
            chargeStuckSince = -1f;
            return;
        }

        Vector3 remaining = chargeDestination - transform.position;
        remaining.y = 0f;

        // 부분 경로(목적지가 도달 불가)면 remainingDistance 는 경로 끝까지의
        // 거리다 — 그 끝에 닿으면 갈 수 있는 만큼 간 것이므로 도달로 본다.
        bool arrived =
            remaining.sqrMagnitude <=
                chargeArrivalDistance * chargeArrivalDistance ||
            (agent.hasPath &&
             agent.remainingDistance <= chargeArrivalDistance);

        if (!arrived)
        {
            Vector3 velocity = agent.velocity;
            velocity.y = 0f;
            if (velocity.sqrMagnitude < 0.01f)
            {
                if (chargeStuckSince < 0f)
                    chargeStuckSince = Time.time;
                else if (Time.time - chargeStuckSince >= ChargeStuckTimeout)
                    arrived = true;
            }
            else
                chargeStuckSince = -1f;
        }

        if (!arrived)
            return;

        chargeDestinationReached = true;
        chargeSpeed = 0f;
        agent.isStopped = true;
        agent.velocity = Vector3.zero;
        RestoreChargeAgentTuning();
    }

    void SaveChargeAgentTuning()
    {
        if (chargeTuningSaved)
            return;

        chargeTuningSaved = true;
        preChargeSpeed = agent.speed;
        preChargeAngularSpeed = agent.angularSpeed;
        preChargeAcceleration = agent.acceleration;
        preChargeStoppingDistance = agent.stoppingDistance;
        preChargeRadius = agent.radius;
        preChargeAvoidancePriority = agent.avoidancePriority;
        preChargeObstacleAvoidance = agent.obstacleAvoidanceType;
    }

    void RestoreChargeAgentTuning()
    {
        if (!chargeTuningSaved)
            return;

        chargeTuningSaved = false;
        agent.speed = preChargeSpeed;
        agent.angularSpeed = preChargeAngularSpeed;
        agent.acceleration = preChargeAcceleration;
        agent.stoppingDistance = preChargeStoppingDistance;
        agent.radius = preChargeRadius;
        agent.avoidancePriority = preChargeAvoidancePriority;
        agent.obstacleAvoidanceType = preChargeObstacleAvoidance;
    }

    public void StopCharging()
    {
        if (!charging)
            return;

        charging = false;
        chargeSpeed = 0f;
        chargeUsesDestination = false;
        chargeDestinationReached = false;
        chargeFollowsPath = false;
        chargeStuckSince = -1f;
        RestoreChargeAgentTuning();

        if (agent.isOnNavMesh)
        {
            agent.isStopped = true;
            agent.velocity = Vector3.zero;
        }

        // 돌진으로 위치가 크게 바뀌었다. 다음 갱신 주기를 기다리면 지나쳐 온 자리를
        // 향해 한 박자 되돌아가는 것처럼 보인다.
        nextRepathAt = 0f;
    }

    /// <summary>
    /// <b>돌진 중에는 <see cref="NavMeshAgent.velocity"/> 를 읽으면 안 된다</b> —
    /// <see cref="NavMeshAgent.Move"/> 는 이 값을 갱신하지 않으므로 0 이 나오고,
    /// 로코모션 블렌드가 0 을 받아 <b>초속 12m 로 날아가는 적이 Idle 포즈</b>가 된다.
    /// </summary>
    public float CurrentPlanarSpeed
    {
        get
        {
            if (positionLocked)
                return 0f;

            if (charging)
            {
                // 경로 추종 돌진은 벽·코너에서 실제 속도가 목표 속도와 다르다.
                if (chargeFollowsPath && agent.isOnNavMesh)
                {
                    Vector3 chargeVelocity = agent.velocity;
                    chargeVelocity.y = 0f;
                    return chargeVelocity.magnitude;
                }
                return chargeSpeed;
            }

            if (!agent.isOnNavMesh)
                return 0f;

            Vector3 velocity = agent.velocity;
            velocity.y = 0f;
            return velocity.magnitude;
        }
    }

    public void SetDesiredDistance(float distance)
    {
        desiredDistance = Mathf.Max(0f, distance);
    }

    /// <summary>
    /// 각도가 크게 바뀌면 <b>다음 갱신 주기를 기다리지 않고 바로 다시 길을 찾는다</b> —
    /// 빈 자리가 생겼는데 0.3초를 서 있으면 "안 찾아간다"로 보인다. 작은 변화는 무시해
    /// §6-5 의 갱신 분산이 무너지지 않게 한다.
    /// </summary>
    public void SetRingAngleOffset(float degrees)
    {
        if (Mathf.Abs(degrees - ringAngleOffset) >= RepathAngleThreshold)
            nextRepathAt = 0f;

        ringAngleOffset = degrees;
    }

    public void SetAvoidancePriority(int priority)
    {
        agent.avoidancePriority = Mathf.Clamp(priority, 0, 99);
    }

    /// <summary>
    /// 지정한 자리로 옮긴다.
    ///
    /// <para><b>NavMesh 면으로 먼저 스냅한다.</b> 사전 배치된 적의 좌표는 <b>설계값</b>
    /// (구역 바닥 높이 — 0 · 2.5 · 3.5m)인데, 베이크된 NavMesh 면은 그보다 <b>0.13~0.15m
    /// 위</b>에 생긴다(2026-07-28 실측 — voxel 해상도 때문이며 정상이다). 설계 좌표를
    /// 실측값에 맞춰 흔드는 대신 여기서 흡수한다 — 지형을 다시 구우면 그 오차도 달라지므로
    /// 맞춰 박아 둔 숫자는 곧 틀린다.</para>
    ///
    /// <para><b>실패해도 경고하지 않는다.</b> 활성화된 첫 프레임의 에이전트는 아직
    /// NavMesh 에 배치되지 않아 <see cref="NavMeshAgent.Warp"/> 가 <b>반드시</b> 실패한다
    /// (2026-07-28 실측 — 배치된 적 36마리 전원이 매 실행마다 한 번씩 경고를 냈다).
    /// 그 프레임에는 옮길 것도 없고, 에이전트는 다음 프레임에 자기 자리에서 붙는다.
    /// <b>진짜로 NavMesh 를 벗어난 배치는 <see cref="Update"/> 가 잡는다</b> — 거기서는
    /// 대상이 주어진 뒤에도 <c>isOnNavMesh</c> 가 false 인 것을 보므로 오탐이 없다.</para>
    /// </summary>
    public void Warp(Vector3 position)
    {
        if (NavMesh.SamplePosition(
                position, out NavMeshHit hit, WarpSnapRadius, NavMesh.AllAreas))
        {
            position = hit.position;
        }

        agent.Warp(position);

        // 풀 재사용 직후 이전 판의 돌진·경로·타이밍이 남지 않게 한다.
        charging = false;
        chargeSpeed = 0f;
        chargeFollowsPath = false;
        RestoreChargeAgentTuning();
        nextRepathAt = Time.time +
            repathInterval * (instanceIndex % 7) / 7f;
        warnedOffNavMesh = false;
    }

    /// <summary>
    /// 배치 좌표에서 NavMesh 면을 찾는 반경. 실측 어긋남이 0.15m 라 넉넉하되,
    /// <b>진짜로 갈 수 없는 자리에 놓인 적까지 끌어오지는 않을 만큼</b> 좁게 둔다 —
    /// 그건 경고로 드러나야 하는 배치 실수다.
    /// </summary>
    const float WarpSnapRadius = 1f;

    void WarnOffNavMeshOnce()
    {
        if (warnedOffNavMesh)
            return;

        warnedOffNavMesh = true;
        Debug.LogWarning(
            "[Enemy] NavMesh 위에 있지 않습니다. 씬에 NavMeshSurface 베이크가 " +
            "있는지, 스폰 위치가 NavMesh 위인지 확인하세요.",
            this);
    }
}
