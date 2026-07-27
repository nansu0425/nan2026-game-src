using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 적이 대상을 <b>고르게 둘러싸게</b> 하고, 그럼에도 파고든 겹침은 떼어낸다.
/// GAME_DESIGN.md §6-5 가 <c>obstacleAvoidanceType</c> 을 <c>None</c> 으로 내린 대가로
/// 남긴 과제이며, §6-3 의 "추격형은 물량 담당"이 그림으로 성립하려면 필요하다.
///
/// <para><b>두 가지가 역할을 나눈다.</b></para>
/// <list type="table">
/// <item><term>슬롯 배정</term><description>대상 주위를 등간격 자리로 나누고 각자
/// <b>빈 자리 중 가장 가까운 곳</b>을 맡는다. <see cref="IEnemyMover.SetRingAngleOffset"/>
/// 로 <b>가려는 곳 자체를 바꾸므로 추격 중에도 듣는다.</b></description></item>
/// <item><term>겹침 보정</term><description>이미 파고든 것을 그 자리에서 떼어낸다.
/// <see cref="IEnemyMover.Nudge"/> 는 조향이 없는(멈춰 선) 적에게 잘 듣는다.</description></item>
/// </list>
///
/// <para><b>왜 국소 반발로는 안 되는가.</b> "옆에 누가 있으니 반대로"만으로는 <b>빈 자리가
/// 어디인지 아무도 모른다.</b> 밀리다 우연히 채워지길 기다리게 되고, 양쪽에서 균등하게
/// 밀리면 아예 제자리에 선다. 자리를 명시적으로 나누면 늦게 도착한 적이 곧장 빈 곳으로
/// 간다.</para>
///
/// <para><b>물리 충돌로 풀지 않는 이유.</b> 적은 <c>Rigidbody</c> 없이 NavMeshAgent 가
/// transform 을 옮기므로 콜라이더끼리는 애초에 반응하지 않는다. 반면
/// <c>CharacterController</c> 인 플레이어는 파고든 콜라이더를 밀어내려다 <b>튕겨
/// 날아간다.</b> 그래서 물리 충돌은 레이어 매트릭스에서 끄고 여기서 코드로 푼다.</para>
///
/// <para><b>하드 블로킹은 하지 않는다.</b> 완전히 막아 세우면 포위됐을 때 플레이어가
/// 지형이 아니라 버그처럼 낀다 — §7-3 이 낙사를 금지한 이유(<i>"실력이 아니라 짜증으로
/// 읽힌다"</i>)가 그대로 적용된다.</para>
///
/// <para><b>⚠ 실제 적 모델이 들어오면 수치를 다시 잡아야 한다 (2026-07-27 기준 캡슐
/// placeholder 로 맞춘 값이다).</b> 한 겹에 들어가는 수는 고리 둘레가 정한다:</para>
///
/// <code>
/// 고리 반지름 = EnemyDefinition.attackRange × EnemyController.approachDistanceRatio
/// 수용 인원   = 2π × 고리 반지름 ÷ neighborDistance
/// </code>
///
/// <para>현재 값(사거리 1.6 · 비율 0.85 · 폭 1.0)이면 <b>8.5마리</b>인데 테스트
/// 스포너의 동시 생존이 8이라 <b>여유가 거의 없다.</b> 그래서 한번 밀려난 적이 고리로
/// 돌아올 자리를 못 찾고 뒤에 늘어선다 — 배정 로직의 문제가 아니라 자리 부족이다.
/// 모델의 실제 폭에 맞춰 <see cref="neighborDistance"/> 를 정하고, 수용 인원이 동시
/// 생존 수보다 <b>2 이상 많아지도록</b> 비율이나 사거리를 조정할 것.</para>
///
/// <para>그래도 모자라면 <b>2겹 고리</b>(안쪽이 차면 나머지는 바깥 대기 고리, 앞줄이
/// 죽으면 승계)로 확장한다. 슬롯 솔버에 반지름 축을 하나 더 얹는 정도다. §6-5 의 동시
/// 40마리를 감당하려면 결국 필요하다.</para>
/// </summary>
[RequireComponent(typeof(EnemyController))]
public sealed class EnemySeparation : MonoBehaviour
{
    [Header("둘러싸기")]
    [Tooltip("자리 사이의 각도(도). 360 을 이 값으로 나눈 수가 한 겹에 들어가는 " +
             "인원이다 (40 도 → 9마리). 인원이 자리보다 많으면 자리를 그만큼 늘린다")]
    [SerializeField, Range(10f, 120f)] float slotAngle = 40f;

    [Tooltip("대상과 이 거리 안에 든 적에게만 자리를 배정한다. 멀리서 달려오는 적까지 " +
             "자리를 맞추면 곧장 오지 않고 빙 둘러 오는 것처럼 보여 압박감이 사라진다")]
    [SerializeField, Min(0f)] float engagementDistance = 6f;

    [Tooltip("자리에 도착했다고 볼 각도 오차(도). 이 안에 들어와야 멈춰서 때린다. " +
             "너무 작게 잡으면 자리를 맞추느라 계속 서성이며 공격을 못 한다")]
    [SerializeField, Range(5f, 90f)] float slotArrivalTolerance = 25f;

    [Header("겹침 보정")]
    [Tooltip("적 사이에 확보하려는 거리. 캡슐 반경의 2배가 기준이다(반경 0.5 → 1.0)")]
    [SerializeField, Min(0.1f)] float neighborDistance = 1.0f;

    [Tooltip("플레이어와 확보하려는 거리. 공격 사거리보다 확실히 작아야 한다 — " +
             "크면 밀려나다 사거리를 벗어나 추격↔공격이 왔다 갔다 한다")]
    [SerializeField, Min(0f)] float playerDistance = 0.9f;

    [Tooltip("한 프레임에 겹침의 몇 할을 푸는가. 양쪽이 각자 적용하므로 0.5 면 한 " +
             "프레임에 전부 풀린다")]
    [SerializeField, Range(0.05f, 1f)] float correctionRate = 0.5f;

    [Tooltip("위치 보정 속도 상한(m/s). 깊이 겹친 순간 순간이동처럼 튀는 것을 막는다")]
    [SerializeField, Min(0.1f)] float maxCorrectionSpeed = 4f;

    /// <summary>
    /// 살아 움직이는 인스턴스 전부. <b>물리 질의(<c>OverlapSphere</c>)를 쓰지 않는
    /// 이유</b> — 동시 40마리면 매 프레임 40번의 질의가 되는데, 같은 일을 거리 비교로
    /// 할 수 있고 그쪽이 WebGL 에서 훨씬 싸다. 적 수가 세 자리로 늘면 그때 공간
    /// 분할(격자 해시)로 바꾼다.
    /// </summary>
    static readonly List<EnemySeparation> Active = new();

    /// <summary>이번 프레임의 배정 대상 — 교전 거리 안에 든 적만.</summary>
    static readonly List<EnemySeparation> Engaged = new();

    static bool[] slotTaken = new bool[32];
    static int solvedFrame = -1;

    EnemyController controller;
    IEnemyMover mover;
    float currentAngle;
    float assignedAngle;
    float slotError;
    bool hasSlot;

    /// <summary>
    /// 배정된 자리에 (각도 기준으로) 도착했는가. <see cref="EnemyController"/> 가
    /// <b>멈춰서 때려도 되는지</b>를 이걸로 판단한다.
    ///
    /// <para><b>이 판단이 없으면 자리 배정이 무의미해진다.</b> 사거리에 닿자마자 멈추면
    /// 그 순간 경로 갱신이 끊기고(<see cref="IEnemyMover.StopMoving"/>), 자기 자리가
    /// 반대편이어도 영원히 거기 굳는다. 먼저 온 적들이 한쪽에 뭉쳐 굳으면 뒤에 온
    /// 적들도 그 뒤에 서게 된다.</para>
    ///
    /// <para>자리를 못 받았으면(교전 거리 밖) <c>true</c> — 배정 대상이 아닌 적까지
    /// 붙잡아 둘 이유가 없다.</para>
    /// </summary>
    public bool IsAtSlot => !hasSlot || slotError <= slotArrivalTolerance;

    /// <summary>
    /// "Enter Play Mode Options" 로 도메인 리로드를 끄면 static 목록이 이전 플레이의
    /// 파괴된 인스턴스를 물고 있다. 재생 시작마다 비운다.
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Active.Clear();
        Engaged.Clear();
        solvedFrame = -1;
    }

    void Awake()
    {
        controller = GetComponent<EnemyController>();
        mover = GetComponent<IEnemyMover>();
    }

    void OnEnable() => Active.Add(this);

    void OnDisable() => Active.Remove(this);

    void Update()
    {
        if (mover == null)
            return;

        SolveSlotsOncePerFrame();
        ApplyRingOffset();
        ApplyDepenetration();
    }

    // ---- 슬롯 배정 --------------------------------------------------------

    /// <summary>
    /// 배정은 <b>프레임당 한 번</b>만 돈다. 적마다 따로 계산하면 서로 다른 답을 내
    /// 자리를 두고 진동한다. 먼저 <see cref="Update"/> 에 들어온 인스턴스가 전원 몫을
    /// 풀고, 나머지는 그 결과를 읽기만 한다.
    /// </summary>
    void SolveSlotsOncePerFrame()
    {
        if (solvedFrame == Time.frameCount)
            return;

        solvedFrame = Time.frameCount;
        SolveSlots();
    }

    static void SolveSlots()
    {
        CollectEngaged();
        if (Engaged.Count == 0)
            return;

        // 인원이 자리보다 많으면 자리를 인원 수로 늘린다 — 자리를 못 받은 적이
        // 생기면 그 적이 정확히 지금 문제인 "뒤에서 기다리는 놈"이 된다.
        int slotCount = Mathf.Max(
            1, Mathf.RoundToInt(360f / Engaged[0].slotAngle));
        slotCount = Mathf.Max(slotCount, Engaged.Count);

        float step = 360f / slotCount;
        EnsureSlotCapacity(slotCount);
        for (int slot = 0; slot < slotCount; slot++)
            slotTaken[slot] = false;

        // 배정 순서를 인스턴스 ID 로 고정한다. 순서가 프레임마다 바뀌면 같은 두 적이
        // 자리를 맞바꾸며 서로를 밀어낸다.
        Engaged.Sort(CompareByInstanceId);

        for (int index = 0; index < Engaged.Count; index++)
            Engaged[index].TakeNearestFreeSlot(slotCount, step);
    }

    static void CollectEngaged()
    {
        Engaged.Clear();

        for (int index = 0; index < Active.Count; index++)
        {
            EnemySeparation enemy = Active[index];
            enemy.hasSlot = false;

            Transform target = enemy.controller.Target;
            if (target == null)
                continue;

            if (!TryGetRingDirection(
                    enemy.transform.position,
                    target.position,
                    out Vector3 direction,
                    out float radius))
            {
                continue;
            }

            if (radius > enemy.engagementDistance)
                continue;

            enemy.currentAngle = AngleOf(direction);
            Engaged.Add(enemy);
        }
    }

    /// <summary>
    /// 비어 있는 자리 중 <b>지금 서 있는 각도에서 가장 가까운</b> 곳을 맡는다. 그래서
    /// 늦게 도착한 적이 굳이 반대편까지 돌지 않고, 그렇다고 앞사람 등 뒤에 서지도
    /// 않는다.
    /// </summary>
    void TakeNearestFreeSlot(int slotCount, float step)
    {
        int bestSlot = -1;
        float bestDistance = float.MaxValue;

        for (int slot = 0; slot < slotCount; slot++)
        {
            if (slotTaken[slot])
                continue;

            float distance = Mathf.Abs(
                Mathf.DeltaAngle(currentAngle, slot * step));
            if (distance >= bestDistance)
                continue;

            bestDistance = distance;
            bestSlot = slot;
        }

        if (bestSlot < 0)
            return;

        slotTaken[bestSlot] = true;
        assignedAngle = bestSlot * step;
        hasSlot = true;
    }

    /// <summary>
    /// 배정된 자리까지 <b>돌아야 할 각도</b>를 이동 쪽에 알린다. 자리가 없으면(교전
    /// 거리 밖) 0 — 곧장 대상을 향해 달려온다.
    /// </summary>
    void ApplyRingOffset()
    {
        if (!hasSlot)
        {
            slotError = 0f;
            mover.SetRingAngleOffset(0f);
            return;
        }

        float offset = Mathf.DeltaAngle(currentAngle, assignedAngle);
        slotError = Mathf.Abs(offset);
        mover.SetRingAngleOffset(offset);
    }

    // ---- 겹침 보정 --------------------------------------------------------

    void ApplyDepenetration()
    {
        float maxStep = maxCorrectionSpeed * Time.deltaTime;
        Vector3 correction = Vector3.ClampMagnitude(
            AccumulateNeighborCorrection() + GetPlayerCorrection(),
            maxStep);

        if (correction.sqrMagnitude <= 0.000001f)
            return;

        mover.Nudge(correction);
    }

    Vector3 AccumulateNeighborCorrection()
    {
        Vector3 total = Vector3.zero;
        Vector3 position = transform.position;

        for (int index = 0; index < Active.Count; index++)
        {
            EnemySeparation other = Active[index];
            if (other == this)
                continue;

            total += GetCorrection(
                position, other.transform.position, neighborDistance);
        }

        return total;
    }

    Vector3 GetPlayerCorrection()
    {
        Transform target = controller.Target;
        if (target == null || playerDistance <= 0f)
            return Vector3.zero;

        return GetCorrection(
            transform.position, target.position, playerDistance);
    }

    /// <summary>
    /// <paramref name="from"/> 과 <paramref name="desiredDistance"/> 를 확보하기 위해
    /// 이번 프레임에 물러설 <b>거리(m)</b>. 떨어져 있으면 <see cref="Vector3.zero"/>.
    ///
    /// <para><b>속도가 아니라 위치를 보정하는 이유</b> — 밀어내기를 속도로 주면, 모든
    /// 적이 대상을 향해 <see cref="EnemyDefinition.moveSpeed"/> 로 밀고 들어오는 압력을
    /// 이길 수 없다. 맞닿은 정도의 얕은 겹침에서는 밀어내는 속도가 추격 속도의 10분의 1도
    /// 안 된다.</para>
    ///
    /// <para><b>정확히 겹친 경우</b>(거리 0)에는 방향을 정할 수 없다. 난수를 쓰면 매
    /// 프레임 방향이 바뀌어 부들거리므로, 인스턴스마다 고정된 각도를 쓴다.</para>
    /// </summary>
    Vector3 GetCorrection(
        Vector3 position, Vector3 from, float desiredDistance)
    {
        Vector3 delta = position - from;
        delta.y = 0f;

        float sqrDistance = delta.sqrMagnitude;
        if (sqrDistance > desiredDistance * desiredDistance)
            return Vector3.zero;

        if (sqrDistance <= 0.0001f)
            return FixedFallbackDirection() *
                (desiredDistance * correctionRate);

        float distance = Mathf.Sqrt(sqrDistance);
        float overlap = desiredDistance - distance;
        return delta / distance * (overlap * correctionRate);
    }

    // ---- 유틸 --------------------------------------------------------------

    /// <summary>
    /// 평면 방향의 각도(도). <c>Quaternion.AngleAxis(a, Vector3.up)</c> 로 돌리면
    /// 결과가 정확히 <c>a</c> 만큼 커지도록 축 순서를 맞춘 것이다 —
    /// <see cref="NavMeshEnemyMover"/> 의 고리 계산과 부호가 어긋나면 적이 빈 자리
    /// <b>반대쪽</b>으로 간다.
    /// </summary>
    static float AngleOf(Vector3 direction) =>
        Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;

    static bool TryGetRingDirection(
        Vector3 position,
        Vector3 center,
        out Vector3 direction,
        out float radius)
    {
        Vector3 delta = position - center;
        delta.y = 0f;

        radius = delta.magnitude;
        if (radius <= 0.01f)
        {
            direction = Vector3.zero;
            return false;
        }

        direction = delta / radius;
        return true;
    }

    static int CompareByInstanceId(EnemySeparation a, EnemySeparation b) =>
        a.GetInstanceID().CompareTo(b.GetInstanceID());

    static void EnsureSlotCapacity(int slotCount)
    {
        if (slotTaken.Length >= slotCount)
            return;

        slotTaken = new bool[Mathf.NextPowerOfTwo(slotCount)];
    }

    Vector3 FixedFallbackDirection()
    {
        float angle = GetInstanceID() * 0.61803399f; // 황금비 — 값이 고르게 흩어진다
        return new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
    }
}
