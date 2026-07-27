using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 적이 대상을 <b>고르게 둘러싸게</b> 한다. 대상 주위를 등간격 자리로 나누고 각자
/// <b>빈 자리 중 가장 가까운 곳</b>을 맡는다. §6-3 의 "추격형은 물량 담당"이 그림으로
/// 성립하려면 필요하다.
///
/// <para><b>겹침 자체는 여기서 풀지 않는다 — NavMeshAgent 의 회피에 맡긴다.</b>
/// 처음에는 §6-5 가 회피를 끈다고 해서 밀어내기를 손으로 짰는데, 그 절의 "회피 연산이
/// 비싸다"는 근거에 <b>(추론)</b> 이 붙어 있었고 실측은 §14-5 로 따로 열려 있었다.
/// 재보니 에디터 40마리에서 <c>Low</c> 품질이 문제없었고, 애초에 비교가 <b>네이티브
/// RVO(이웃 4마리) 대 C# 전수 비교(40마리면 프레임당 1600회)</b> 라 손으로 짠 쪽이 더
/// 비쌀 수 있었다. <b>WebGL 실측은 D6 에 남아 있다.</b></para>
///
/// <para><b>회피가 대신해 주지 못하는 것이 이 클래스의 존재 이유다.</b> 회피는
/// "부딪히지 마"이지 <b>"빈 자리로 가"가 아니다.</b> 앞뒤로 줄 선 두 적은 서로 부딪히지
/// 않으므로 회피는 아무 불만이 없지만, 뒤쪽은 영영 앞쪽의 등만 본다. 대상에서 본
/// <b>각도</b>로 자리를 나눠야 이 관계가 잡힌다.</para>
///
/// <para><b>공격 중인 적이 밀려나지 않는 것</b>은 <see cref="EnemyController"/> 가
/// 상태에 따라 <see cref="IEnemyMover.SetAvoidancePriority"/> 를 바꿔서 처리한다 —
/// 질량 역비를 직접 계산하는 것과 같은 개념인데 스티어링 안에 들어 있어 조향과 싸우지
/// 않는다.</para>
///
/// <para><b>⚠ 실제 적 모델이 들어오면 수치를 다시 잡아야 한다 (2026-07-27 기준 캡슐
/// placeholder 로 맞춘 값이다).</b> 한 겹에 들어가는 수는 고리 둘레가 정한다:</para>
///
/// <code>
/// 고리 반지름 = EnemyDefinition.attackRange × EnemyController.approachDistanceRatio
/// 수용 인원   = 2π × 고리 반지름 ÷ NavMeshAgent.radius × 2
/// </code>
///
/// <para>현재 값(사거리 1.6 · 비율 0.85 · 반지름 0.5)이면 <b>8.5마리</b>인데 테스트
/// 스포너의 동시 생존이 8이라 <b>여유가 거의 없다.</b> 한번 밀려난 적이 고리로 돌아올
/// 자리를 못 찾고 뒤에 늘어선다 — 배정 로직의 문제가 아니라 자리 부족이다. 모델의 실제
/// 폭에 맞춰 에이전트 반지름을 정하고, 수용 인원이 동시 생존 수보다 <b>2 이상
/// 많아지도록</b> 비율이나 사거리를 조정할 것.</para>
///
/// <para>그래도 모자라면 <b>2겹 고리</b>(안쪽이 차면 나머지는 바깥 대기 고리, 앞줄이
/// 죽으면 승계)로 확장한다. 슬롯 솔버에 반지름 축을 하나 더 얹는 정도다. §6-5 의 동시
/// 40마리를 감당하려면 결국 필요하다.</para>
/// </summary>
[RequireComponent(typeof(EnemyController))]
public sealed class EnemySeparation : MonoBehaviour
{
    [Tooltip("자리 사이의 각도(도). 360 을 이 값으로 나눈 수가 한 겹에 들어가는 " +
             "인원이다 (40 도 → 9마리). 인원이 자리보다 많으면 자리를 그만큼 늘린다")]
    [SerializeField, Range(10f, 120f)] float slotAngle = 40f;

    [Tooltip("대상과 이 거리 안에 든 적에게만 자리를 배정한다. 멀리서 달려오는 적까지 " +
             "자리를 맞추면 곧장 오지 않고 빙 둘러 오는 것처럼 보여 압박감이 사라진다")]
    [SerializeField, Min(0f)] float engagementDistance = 6f;

    [Tooltip("자리에 도착했다고 볼 각도 오차(도). 이 안에 들어와야 멈춰서 때린다. " +
             "너무 작게 잡으면 자리를 맞추느라 계속 서성이며 공격을 못 한다")]
    [SerializeField, Range(5f, 90f)] float slotArrivalTolerance = 25f;

    /// <summary>
    /// 살아 움직이는 인스턴스 전부. 물리 질의(<c>OverlapSphere</c>)를 쓰지 않는다 —
    /// 자리 배정에 필요한 것은 각도뿐이라 거리 비교로 충분하다.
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
    }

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
        // 생기면 그 적이 정확히 "뒤에서 기다리는 놈"이 된다.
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
}
