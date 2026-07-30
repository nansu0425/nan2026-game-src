using UnityEngine;

/// <summary>
/// 타격이 <b>닿은 지점</b>에 튀는 스파크. 적이 맞았다는 것을 몸(플래시·모션)이 아니라
/// <b>맞은 자리</b>에서 알리는 표현이다.
///
/// <para><b>왜 필요한가</b> — 지금 피격 표현은 플래시·히트스톱·피격 모션 셋뿐인데,
/// 셋 다 <b>적 전체</b>에 걸리는 반응이라 "어디를 때렸는지"가 화면에 남지 않는다.
/// 쿼터뷰에서 여러 마리가 겹쳐 있으면 누구를 때렸는지조차 흐려진다. 점 하나가
/// 그 자리에서 튀면 그 두 가지가 동시에 해결된다.</para>
///
/// <para><b>Shuriken 만 쓴다</b> — VFX Graph 는 WebGL 에서 쓸 수 없다
/// (GAME_DESIGN.md §9 · ASSET_PIPELINE.md §4-4).</para>
///
/// <para><b>풀링은 선택이 아니다</b>(§6-6) — 타격은 초당 여러 번 일어나므로
/// <c>Instantiate</c> 로 만들면 GC 스파이크가 그대로 프레임 드랍이 된다. 프리팹 단위
/// static 풀을 쓰는 방식은 <see cref="EnemyProjectile"/> 과 같다.</para>
/// </summary>
[RequireComponent(typeof(ParticleSystem))]
public sealed class HitImpactVfx : MonoBehaviour, IPoolable
{
    /// <summary>
    /// 프리팹 위치. <b>참조를 손으로 배선하지 않는 이유</b> — 이 이펙트를 재생하는
    /// <see cref="EnemyHitFeedback"/> 는 런타임에 자동으로 붙는 컴포넌트라 인스펙터가
    /// 없다. 프로젝트의 다른 VFX 도 같은 방식으로 <c>Resources</c> 에서 읽는다.
    /// </summary>
    const string PrefabResourcePath = "VFX/HitImpact/HitImpact";

    /// <summary>
    /// 재생이 끝나기를 기다리는 대신 <b>한 번에 정해 두는</b> 회수 시각의 여유(초).
    /// 파티클 수명 뒤로 이만큼 더 두고 반환한다.
    /// </summary>
    const float ReleaseMargin = 0.1f;

    /// <summary>
    /// 수평 타격에서도 피가 바닥에 바로 묻히지 않고 짧게 솟은 뒤
    /// 중력으로 떨어지게 만드는 위쪽 방향 성분.
    /// </summary>
    const float UpwardSprayBias = 0.22f;
    const float BloodDecalDelay = 0.3f;

    static HitImpactVfx prefabCache;
    static bool prefabMissingLogged;
    static ObjectPool<HitImpactVfx> pool;
    static Transform poolParent;

    ParticleSystem particles;

    /// <summary>
    /// 자식 시스템까지 전부. 이펙트가 플래시·스파크·잔불 <b>여러 레이어</b>로
    /// 구성되므로(2026-07-29 개선), 회수 시각은 그중 가장 오래 사는 것 기준이어야
    /// 한다 — 루트만 보면 잔불이 살아 있는 채로 회수된다.
    /// </summary>
    ParticleSystem[] allSystems;

    float releaseAt;
    float bloodDecalAt;
    bool bloodDecalPending;
    bool largeBloodDecal;
    Vector3 bloodDecalDirection;

    void Awake()
    {
        particles = GetComponent<ParticleSystem>();
        allSystems = GetComponentsInChildren<ParticleSystem>(true);
    }

    /// <summary>
    /// 맞은 자리에서 <paramref name="direction"/> 쪽으로 스파크를 튀긴다.
    /// 방향이 비어 있으면 위로 튄다 — 정확히 겹친 타격(내부에서 터진 판정)에서
    /// 방향을 정할 수 없는 경우다.
    /// </summary>
    public static void Play(
        Vector3 position,
        Vector3 direction,
        bool largeGroundBlood = false)
    {
        if (!TryGetPool(out ObjectPool<HitImpactVfx> impactPool))
            return;

        Vector3 groundBloodDirection = direction;
        Quaternion rotation;
        if (direction.sqrMagnitude > 0.0001f)
        {
            direction.Normalize();
            direction.y = Mathf.Max(0f, direction.y) + UpwardSprayBias;
            rotation = Quaternion.LookRotation(direction.normalized, Vector3.up);
        }
        else
        {
            rotation = Quaternion.LookRotation(Vector3.up, Vector3.forward);
        }

        HitImpactVfx instance = impactPool.Get(position, rotation);
        instance.bloodDecalDirection = groundBloodDirection;
        instance.largeBloodDecal = largeGroundBlood;
        instance.bloodDecalAt = Time.time + BloodDecalDelay;
        instance.bloodDecalPending = true;
    }

    static bool TryGetPool(out ObjectPool<HitImpactVfx> impactPool)
    {
        if (pool != null)
        {
            impactPool = pool;
            return true;
        }

        if (prefabCache == null)
            prefabCache = Resources.Load<HitImpactVfx>(PrefabResourcePath);

        if (prefabCache == null)
        {
            // 한 번만 알린다 — 타격마다 로그를 뱉으면 콘솔이 덮인다.
            if (!prefabMissingLogged)
            {
                prefabMissingLogged = true;
                Debug.LogWarning(
                    $"[HitImpactVfx] Resources/{PrefabResourcePath} 를 찾지 " +
                    "못했습니다. 메뉴 NAN2026/VFX/타격 이펙트 생성 을 실행하세요.");
            }

            impactPool = null;
            return false;
        }

        poolParent = new GameObject("HitImpactVfxPool").transform;
        Object.DontDestroyOnLoad(poolParent.gameObject);
        pool = new ObjectPool<HitImpactVfx>(prefabCache, poolParent, prewarm: 4);

        impactPool = pool;
        return true;
    }

    /// <summary>
    /// "Enter Play Mode Options" 로 도메인 리로드를 끄면 static 이 이전 플레이의
    /// 파괴된 인스턴스를 물고 있다(<see cref="EnemySeparation"/> 과 같은 이유).
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        prefabCache = null;
        prefabMissingLogged = false;
        pool = null;
        poolParent = null;
    }

    void Update()
    {
        if (bloodDecalPending && Time.time >= bloodDecalAt)
        {
            bloodDecalPending = false;
            BloodDecalVfx.Play(
                transform.position,
                bloodDecalDirection,
                largeBloodDecal);
        }

        // 파티클의 IsAlive 를 매 프레임 묻지 않는다 — 재생 길이는 프리팹이 정해
        // 두므로 시각 하나로 충분하고, 히트스톱으로 timeScale 이 줄면 파티클도
        // 함께 느려지므로 같은 시간축(스케일된 시간)으로 재는 것이 맞다.
        if (Time.time < releaseAt)
            return;

        pool?.Release(this);
    }

    // ---- IPoolable ---------------------------------------------------------

    public void OnTakenFromPool()
    {
        if (particles == null)
        {
            particles = GetComponent<ParticleSystem>();
            allSystems = GetComponentsInChildren<ParticleSystem>(true);
        }

        bloodDecalPending = false;
        bloodDecalAt = 0f;
        largeBloodDecal = false;
        bloodDecalDirection = default;

        // 재사용 인스턴스에 이전 판의 입자가 남아 있으면 새 타격 자리에서 그것들이
        // 함께 튄다(EnemyProjectile 의 trail.Clear() 와 같은 함정).
        particles.Clear(true);
        particles.Play(true);

        // 레이어(플래시·스파크·잔불) 중 가장 오래 사는 것이 회수 시각을 정한다.
        float longest = 0f;
        foreach (ParticleSystem system in allSystems)
        {
            ParticleSystem.MainModule main = system.main;
            longest = Mathf.Max(
                longest, main.duration + main.startLifetime.constantMax);
        }

        releaseAt = Time.time + longest + ReleaseMargin;
    }

    public void OnReturnedToPool()
    {
        bloodDecalPending = false;
        bloodDecalAt = 0f;

        if (particles != null)
            particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
    }
}
