using UnityEngine;

/// <summary>
/// 플레이어가 적을 <b>밀치고 지나가지 못하게</b> 막는다. 겹침을 풀 때 <b>적이 아니라
/// 플레이어를 물러나게</b> 하는 것이 이 클래스의 전부다.
///
/// <para><b>왜 반대로 하는가.</b> 적을 밀어내면 자리를 잡고 때리던 적이 플레이어가
/// 걸어 들어오는 것만으로 대열에서 튕겨 나간다 — <see cref="EnemySeparation"/> 이
/// 만들어 둔 포위 대형이 통과 한 번에 무너진다. 플레이어를 물러나게 하면 대형이
/// 유지되고, <b>포위가 비로소 위협이 된다.</b> 지금까지는 8마리에 둘러싸여도 그냥 걸어
/// 나오면 그만이라 포위에 아무 의미가 없었다.</para>
///
/// <para><b>물리 충돌을 쓰지 않는 이유.</b> Player × Enemy 레이어 충돌은 꺼져 있다.
/// 적은 <c>Rigidbody</c> 없이 <c>NavMeshAgent</c> 가 transform 을 옮기므로, 이걸 켜면
/// <c>CharacterController</c> 가 파고든 콜라이더를 밀어내려다 <b>플레이어를 공중으로
/// 튕겨 낸다.</b> 그리고 물리로는 "얼마나 밀고 들어갈 수 있는가"를 수치로 잡을 수
/// 없는데, 그 세기가 곧 게임 감각이다.</para>
///
/// <para><b>완전히 막지 않는다.</b> 하드 블로킹은 포위됐을 때 플레이어가 지형이 아니라
/// 버그처럼 끼게 만든다 — §7-3 이 낙사를 금지한 이유(<i>"실력이 아니라 짜증으로
/// 읽힌다"</i>)가 그대로 적용된다. 저항은 크되 아주 느리게는 비집고 들어가지도록
/// <see cref="maxPushBackSpeed"/> 로 조절한다.</para>
///
/// <para><b>트랙 A 로의 인계 (§12-1 은 플레이어를 트랙 A 소유로 둔다).</b> 이 컴포넌트가
/// 트랙 A 에 요구하는 계약은 <see cref="IgnoreBlocking"/> <b>하나뿐이다.</b> 대시·구르기를
/// 구현할 때 그 창 동안 <c>true</c> 로 켜면 적을 통과한다. §6-1 이 대시에 짧은 무적을
/// 주기로 했으므로 <b>같은 창을 그대로 쓰면 된다</b> — 그러면 대시가 회피기이자
/// 포위 탈출기가 되고, §5-6 이 대시를 스킬 슬롯 밖 기본 이동기로 둔 이유가 살아난다.</para>
///
/// <para>적 쪽 타입을 전혀 참조하지 않는다 — 레이어와 거리만 본다. 트랙 A 가 이 구현을
/// 통째로 갈아치워도 계약은 그대로다.</para>
/// </summary>
public sealed class PlayerEnemyBlocker : MonoBehaviour
{
    [Tooltip("막아설 대상 레이어. Enemy 를 넣는다")]
    [SerializeField] LayerMask blockerLayers;

    [Tooltip("적과 확보하려는 중심 간 거리(m). 플레이어 반경 + 적 반경이 기준이다 " +
             "(플레이어 0.5 + 스켈레톤 기사 에이전트 0.3 → 0.8). 적 회피가 유지하는 " +
             "거리보다 작아야 한다 — 같으면 회피가 넘나들 때마다 플레이어가 밀려 " +
             "\"적이 민다\"로 읽힌다")]
    [SerializeField, Min(0.1f)] float separationDistance = 0.8f;

    [Tooltip("플레이어를 밀어내는 속도 상한(m/s). <b>이 값이 게임 감각을 정한다</b> — " +
             "이동 속도보다 크면 아예 못 들어가고, 작으면 그 차이만큼 느리게 비집는다. " +
             "기본값은 달리기(6)보다 조금 작아 힘겹게 밀고 들어가는 정도다")]
    [SerializeField, Min(0f)] float maxPushBackSpeed = 5.5f;

    [Tooltip("한 번에 살펴볼 적 수. 넘치는 적은 무시된다 — 포위 상황에서도 " +
             "가까운 몇 마리만으로 방향이 정해지므로 충분하다")]
    [SerializeField, Range(4, 32)] int maxConsidered = 12;

    /// <summary>
    /// 켜면 이번 프레임의 막기를 건너뛴다 — <b>적을 통과한다.</b>
    ///
    /// <para><b>트랙 A 가 대시·구르기의 무적 창에 맞춰 켜고 끄면 된다</b>(§6-1). 그것이
    /// 포위를 푸는 유일한 수단이 되는 것이 의도다.</para>
    /// </summary>
    public bool IgnoreBlocking { get; set; }

    CharacterController characterController;
    Collider[] overlapBuffer;

    void Awake()
    {
        characterController = GetComponent<CharacterController>();
        overlapBuffer = new Collider[maxConsidered];

        if (blockerLayers == 0)
        {
            Debug.LogWarning(
                "[PlayerEnemyBlocker] Blocker Layers 가 비어 있어 아무것도 막지 " +
                "않습니다. Enemy 레이어를 지정하세요.",
                this);
        }
    }

    /// <summary>
    /// <b><see cref="LateUpdate"/> 에서 도는 이유</b> — 플레이어 컨트롤러가
    /// <c>Update</c> 에서 이동을 마친 <b>뒤에</b> 보정해야 한다. 먼저 밀어내면 같은
    /// 프레임의 이동이 그 위에 덮여 보정이 사라진다.
    /// </summary>
    void LateUpdate()
    {
        if (IgnoreBlocking)
            return;

        if (!TryGetPushBack(out Vector3 pushBack))
            return;

        Move(pushBack);
    }

    /// <summary>
    /// 파고든 적들로부터 물러날 방향과 거리를 구한다. 겹침이 깊을수록 크게 밀리고,
    /// 여러 마리에 둘러싸이면 <b>합이 상쇄돼</b> 자연히 그 자리에 갇힌다 — 포위가
    /// 위협이 되는 지점이다.
    /// </summary>
    bool TryGetPushBack(out Vector3 pushBack)
    {
        pushBack = Vector3.zero;

        int count = Physics.OverlapSphereNonAlloc(
            transform.position,
            separationDistance,
            overlapBuffer,
            blockerLayers,
            QueryTriggerInteraction.Ignore);

        if (count <= 0)
            return false;

        Vector3 position = transform.position;

        for (int index = 0; index < count; index++)
        {
            Collider blocker = overlapBuffer[index];
            if (blocker == null)
                continue;

            // 예외를 요청한 콜라이더는 이번 프레임에 없는 것으로 친다 — 무엇이 왜
            // 예외인지는 여기서 알지 않는다(PlayerBlockerExemptions 참조).
            if (PlayerBlockerExemptions.Contains(blocker))
                continue;

            Vector3 delta = position - blocker.transform.position;
            delta.y = 0f;

            float sqrDistance = delta.sqrMagnitude;
            if (sqrDistance > separationDistance * separationDistance)
                continue;

            if (sqrDistance <= 0.0001f)
            {
                // 정확히 겹쳤다면 방향을 정할 수 없다. 들어온 쪽으로 되민다.
                pushBack -= transform.forward * separationDistance;
                continue;
            }

            float distance = Mathf.Sqrt(sqrDistance);
            pushBack += delta / distance * (separationDistance - distance);
        }

        if (pushBack.sqrMagnitude <= 0.000001f)
            return false;

        pushBack = Vector3.ClampMagnitude(
            pushBack, maxPushBackSpeed * Time.deltaTime);
        return true;
    }

    /// <summary>
    /// <c>CharacterController</c> 가 있으면 그쪽으로 옮긴다 — transform 을 직접 만지면
    /// 경사·지면 판정이 어긋난다.
    /// </summary>
    void Move(Vector3 offset)
    {
        if (characterController != null && characterController.enabled)
        {
            characterController.Move(offset);
            return;
        }

        transform.position += offset;
    }
}
