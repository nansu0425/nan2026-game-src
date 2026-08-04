using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 사격형 적(§6-3)의 투사체. <b>직선으로만 난다 — 유도하지 않는다.</b> 발사 순간의
/// 조준선이 전부이므로, 발사 후 옆으로 한 걸음이면 피한다 — 회피(§6-1 대시)가 원거리
/// 공격에도 의미를 갖는 것이 사격형의 존재 이유다.
///
/// <para><b>물리를 쓰지 않는다.</b> 근접 판정(<see cref="EnemyController"/>)과 같은
/// 철학 — 매 프레임 대상과의 거리 검사 하나면 충분하고, 수십 발이 날아도
/// Rigidbody·트리거 비용이 없다.</para>
///
/// <para><b>풀은 프리팹 단위 static 공유다.</b> 사격형 전원이 같은 화살 프리팹을
/// 쓰므로 발사하는 쪽이 풀을 들고 다닐 이유가 없다. §6-6 의 "투사체는 풀 대상"이
/// 여기서 지켜진다.</para>
/// </summary>
public sealed class EnemyProjectile : MonoBehaviour, IPoolable
{
    [Tooltip("대상 중심과 이 거리 안이면 명중")]
    [SerializeField, Min(0.05f)] float hitRadius = 0.6f;

    [Tooltip("이 거리를 다 날아가면 빗나간 것 — 풀로 돌아간다")]
    [SerializeField, Min(1f)] float maxRange = 25f;

    /// <summary>
    /// 화살을 <b>막는</b> 레이어 — <c>Default</c>(0, 벽·환경) 와 <c>Ground</c>(6, 지형·
    /// 성벽 플랫폼). 성벽 뒤나 고지대 너머로 화살이 지나가지 않게 한다.
    ///
    /// <para><b>캐릭터 레이어는 넣지 않는다.</b> <c>Enemy</c>(8) 를 넣으면 발사 지점이
    /// 쏘는 적의 몸 안이라 <b>쏘자마자 자기 자신에 막히고</b>, 뒷줄 사격형(§7-1 고지대
    /// 배치)이 앞줄 아군을 넘겨 쏠 수도 없게 된다. <c>Player</c>(7) 를 넣으면 화살이
    /// <b>플레이어 몸에 막혀 데미지 없이 사라진다</b> — 명중은 레이캐스트가 아니라
    /// <see cref="hitRadius"/> 거리 판정이 처리한다.</para>
    /// </summary>
    [Tooltip("화살을 막는 레이어. 벽(Default)과 지형(Ground)이며, 캐릭터 레이어는 " +
             "넣지 않는다 — 명중 판정은 거리로 하고 있다")]
    [SerializeField] LayerMask blockingLayers = (1 << 0) | (1 << 6);

    /// <summary>
    /// "Enter Play Mode Options" 로 도메인 리로드를 끄면 static 이 이전 플레이의
    /// 파괴된 풀을 물고 있다. 재생 시작마다 비운다 — <see cref="EnemySeparation"/> 의
    /// 같은 장치와 같은 이유.
    /// </summary>
    static readonly Dictionary<EnemyProjectile, ObjectPool<EnemyProjectile>> Pools =
        new();

    static Transform poolParent;

    Vector3 direction;
    float speed;
    float damage;
    float traveled;
    Transform target;
    IDamageable targetDamageable;
    GameObject instigator;
    ObjectPool<EnemyProjectile> owningPool;
    TrailRenderer trail;

    /// <summary>
    /// 명중음의 출처. <b>쏜 적을 기억해 두는 것</b>이지 그 적에게서 소리가 나는 것은
    /// 아니다 — 어떤 클립을 쓸지가 적의 정의에 있어서다(석궁 화살과 마법 탄이 같은
    /// 소리를 낼 이유가 없다).
    ///
    /// <para>날아가는 동안 <b>쏜 적이 죽어 풀로 돌아갈 수 있다</b>. 그래도 이
    /// 참조는 살아 있다(풀 반환은 비활성화지 파괴가 아니다) — 그리고
    /// <see cref="EnemyAudio.PlayArrowImpact"/> 는 <see cref="SfxPlayer"/> 에
    /// 넘기기만 하므로 비활성 오브젝트에서도 소리가 난다.</para>
    /// </summary>
    EnemyAudio shooterAudio;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Pools.Clear();
        poolParent = null;
    }

    /// <summary>
    /// 프리팹 공유 풀에서 한 발을 꺼내 발사한다. 조준은 <b>호출 시점의 대상 위치</b>로
    /// 끝난다 — 이후에는 직진뿐이다.
    /// </summary>
    public static void Fire(
        EnemyProjectile prefab,
        Vector3 muzzle,
        Vector3 targetCenter,
        float speed,
        float damage,
        Transform target,
        IDamageable targetDamageable,
        GameObject instigator)
    {
        if (prefab == null)
            return;

        if (!Pools.TryGetValue(prefab, out ObjectPool<EnemyProjectile> pool))
        {
            if (poolParent == null)
                poolParent = new GameObject("EnemyProjectilePool").transform;

            pool = new ObjectPool<EnemyProjectile>(prefab, poolParent);
            Pools.Add(prefab, pool);
        }

        Vector3 direction = targetCenter - muzzle;
        if (direction.sqrMagnitude <= 0.0001f)
            return;
        direction.Normalize();

        EnemyProjectile projectile = pool.Get(
            muzzle, Quaternion.LookRotation(direction, Vector3.up));
        projectile.owningPool = pool;
        projectile.direction = direction;
        projectile.speed = speed;
        projectile.damage = damage;
        projectile.target = target;
        projectile.targetDamageable = targetDamageable;
        projectile.instigator = instigator;
        projectile.shooterAudio = instigator != null
            ? instigator.GetComponent<EnemyAudio>()
            : null;
    }

    void Update()
    {
        float step = speed * Time.deltaTime;
        Vector3 rayOrigin = transform.position;

        // 벽 판정. <b>이번 프레임에 지나갈 선분 전체</b>를 검사한다 — 도착 지점만
        // 보면 얇은 벽을 건너뛴다(속도 16 m/s 면 60fps 에서 한 프레임에 0.27m 를
        // 이동하므로, 그보다 얇은 벽은 앞뒤 지점이 모두 벽 바깥이 된다).
        //
        // 트리거는 무시한다 — 구역 판정용 트리거가 화살을 세우면 안 된다.
        if (Physics.Raycast(
                rayOrigin,
                direction,
                out RaycastHit hit,
                step,
                blockingLayers,
                QueryTriggerInteraction.Ignore))
        {
            IDamageable blockingTarget = hit.collider != null
                ? hit.collider.GetComponentInParent<IDamageable>()
                : null;
            if (targetDamageable != null &&
                object.ReferenceEquals(blockingTarget, targetDamageable) &&
                !IsTargetInvulnerable())
            {
                transform.position = hit.point;
                targetDamageable.TakeDamage(
                    damage,
                    new DamageInfo(
                        instigator,
                        rayOrigin,
                        hit.point,
                        direction));
                PlayImpactSfx(hitTarget: true);
                Despawn();
                return;
            }

            // 벽에 닿은 자리에서 사라진다. 잔상(TrailRenderer)이 벽면에서 끝나야
            // 관통한 것처럼 보이지 않는다.
            transform.position = hit.point;
            PlayImpactSfx(hitTarget: false);
            Despawn();
            return;
        }

        transform.position += direction * step;
        traveled += step;

        // 회피 중인 대상은 거리 안에 들어와도 명중이 아니다. 이 분기 자체를
        // 건너뛰어야 화살이 사라지거나 대상 명중음이 나지 않고 그대로 지나간다.
        if (target != null &&
            !IsTargetInvulnerable() &&
            Vector3.Distance(transform.position, TargetCenter()) <= hitRadius)
        {
            targetDamageable?.TakeDamage(
                damage, new DamageInfo(instigator, transform.position));
            PlayImpactSfx(hitTarget: true);
            Despawn();
            return;
        }

        // 사거리 끝에서 사라질 때는 소리를 내지 않는다 — 아무 데도 닿지 않고 허공에서
        // 힘이 다한 것이라 부딪히는 소리가 날 자리가 없다.
        if (traveled >= maxRange)
            Despawn();
    }

    void PlayImpactSfx(bool hitTarget)
    {
        if (shooterAudio != null)
            shooterAudio.PlayArrowImpact(transform.position, hitTarget);
    }

    /// <summary>
    /// 명중 판정 기준점. 현재 플레이어 루트는 캡슐 중심 근처(테스트 씬 기준 y≈1)라
    /// 그대로 쓴다 — 피벗이 발밑인 대상이 오면 여기에 높이 보정을 더한다.
    /// </summary>
    Vector3 TargetCenter() => target.position;

    bool IsTargetInvulnerable() =>
        targetDamageable is IDamageImmunity immunity &&
        immunity.IsInvulnerable;

    void Despawn()
    {
        owningPool?.Release(this);
    }

    void Awake()
    {
        trail = GetComponent<TrailRenderer>();
    }

    // ---- IPoolable ---------------------------------------------------------

    public void OnTakenFromPool()
    {
        traveled = 0f;

        // 잔상은 <b>월드 좌표에 쌓인 점들</b>이라 위치를 옮겨도 따라오지 않는다.
        // 지우지 않으면 재사용된 화살이 <b>이전에 죽은 자리에서 새 발사 지점까지</b>
        // 줄을 긋는다 — 맵을 가로지르는 선이 번쩍인다.
        trail?.Clear();
    }

    public void OnReturnedToPool()
    {
        target = null;
        targetDamageable = null;
        instigator = null;
    }
}
