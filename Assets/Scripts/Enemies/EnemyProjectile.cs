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
    }

    void Update()
    {
        float step = speed * Time.deltaTime;
        transform.position += direction * step;
        traveled += step;

        if (target != null &&
            Vector3.Distance(transform.position, TargetCenter()) <= hitRadius)
        {
            targetDamageable?.TakeDamage(
                damage, new DamageInfo(instigator, transform.position));
            Despawn();
            return;
        }

        if (traveled >= maxRange)
            Despawn();
    }

    /// <summary>
    /// 명중 판정 기준점. 현재 플레이어 루트는 캡슐 중심 근처(테스트 씬 기준 y≈1)라
    /// 그대로 쓴다 — 피벗이 발밑인 대상이 오면 여기에 높이 보정을 더한다.
    /// </summary>
    Vector3 TargetCenter() => target.position;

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
