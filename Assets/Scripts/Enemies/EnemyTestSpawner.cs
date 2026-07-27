using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

/// <summary>
/// <b>임시</b> 스포너 — 추격형 1종과 오브젝트 풀이 끝까지 도는지 확인하는 용도다.
/// 웨이브 매니저(웨이브 구성 · 전리품 사전 배정(§5-2) · 클리어 판정)가 만들어지면
/// 이 파일은 삭제하거나 그 골격으로 흡수한다.
///
/// <para>대상 주위 원둘레의 무작위 지점에 일정 간격으로 스폰하고, 죽으면 풀로
/// 돌려보낸 뒤 수를 채운다. 동시 수 상한(§6-5 — 초과 시 스폰 대기)의 형태만 미리
/// 갖춰 둔다.</para>
/// </summary>
public sealed class EnemyTestSpawner : MonoBehaviour
{
    [SerializeField] EnemyController enemyPrefab;

    [Tooltip("추격 대상 — 플레이어")]
    [SerializeField] Transform target;

    [Header("스폰")]
    [SerializeField, Min(1)] int maxAlive = 8;
    [SerializeField, Min(0.1f)] float spawnInterval = 1.5f;
    [SerializeField, Min(1f)] float spawnRadius = 10f;

    [Tooltip(
        "후보점에서 NavMesh 를 찾아 보는 반경. 대상이 단차 위에 있어 후보점이 " +
        "떠 있을 때 아래 지면으로 끌어내린다")]
    [SerializeField, Min(0.5f)] float navMeshSampleRadius = 4f;

    ObjectPool<EnemyController> pool;
    readonly HashSet<EnemyController> alive = new();
    float nextSpawnAt;

    void Awake()
    {
        if (enemyPrefab == null || target == null)
        {
            Debug.LogError(
                "[EnemyTestSpawner] enemyPrefab 과 target 을 연결하세요.", this);
            enabled = false;
            return;
        }

        pool = new ObjectPool<EnemyController>(
            enemyPrefab, transform, prewarm: maxAlive);
    }

    void Update()
    {
        // 임시 디버그 — 플레이어 공격(트랙 A)이 붙기 전까지, K 키로 가장 가까운
        // 적을 죽여 사망 → 풀 반환 → 재스폰 루프를 확인한다.
        if (Keyboard.current?.kKey.wasPressedThisFrame == true)
            DebugKillNearest();

        if (alive.Count >= maxAlive || Time.time < nextSpawnAt)
            return;

        nextSpawnAt = Time.time + spawnInterval;
        Spawn();
    }

    void DebugKillNearest()
    {
        EnemyController nearest = alive
            .OrderBy(enemy => Vector3.SqrMagnitude(
                enemy.transform.position - target.position))
            .FirstOrDefault();
        nearest?.Health.TakeDamage(
            float.MaxValue,
            new DamageInfo(gameObject, target.position));
    }

    void Spawn()
    {
        if (!TryFindSpawnPosition(out Vector3 position))
            return;

        EnemyController enemy = pool.Get(position, Quaternion.identity);
        enemy.Died += OnEnemyDied;
        enemy.Despawned += OnEnemyDespawned;
        enemy.Initialize(target);
        alive.Add(enemy);
    }

    /// <summary>
    /// 원둘레 후보점을 <see cref="NavMesh"/> 위의 점으로 보정한다.
    ///
    /// <para>후보점은 <b>대상의 높이</b>에 놓이므로, 플레이어가 단차 위에 있으면 그대로는
    /// 허공이 된다. 그 자리에 스폰하면 <c>NavMeshAgent</c> 생성과
    /// <see cref="IEnemyMover.Warp"/> 가 모두 실패하고("not close enough to the NavMesh")
    /// 적이 그 자리에 굳는다.</para>
    ///
    /// <para>보정에 실패한 후보는 <b>버리고 다시 뽑는다</b> — 한 방향이 막혀 있어도
    /// 다른 방향에는 설 자리가 있기 때문이다. 전부 실패하면 이번 턴은 스폰하지 않는다.</para>
    /// </summary>
    bool TryFindSpawnPosition(out Vector3 position)
    {
        const int MaxAttempts = 8;

        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            Vector2 onCircle = Random.insideUnitCircle.normalized * spawnRadius;
            Vector3 candidate = target.position +
                new Vector3(onCircle.x, 0f, onCircle.y);

            if (NavMesh.SamplePosition(
                    candidate,
                    out NavMeshHit hit,
                    navMeshSampleRadius,
                    NavMesh.AllAreas))
            {
                position = hit.position;
                return true;
            }
        }

        position = default;
        return false;
    }

    /// <summary>
    /// 죽는 순간 — 생존 수에서 빼서 <b>사망 연출 중에도 다음 스폰이 진행</b>되게 한다.
    /// 웨이브 매니저(D3)가 생기면 전리품 드롭(§5-2)·처치 카운트도 이 시점에 붙는다.
    /// </summary>
    void OnEnemyDied(EnemyController enemy)
    {
        enemy.Died -= OnEnemyDied;
        alive.Remove(enemy);
    }

    /// <summary>사망 연출이 끝난 뒤 — 풀 반환은 여기서만 한다.</summary>
    void OnEnemyDespawned(EnemyController enemy)
    {
        enemy.Despawned -= OnEnemyDespawned;
        pool.Release(enemy);
    }
}
