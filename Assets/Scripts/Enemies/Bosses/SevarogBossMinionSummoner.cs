using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// Owns the boss-only minion pools and validates every emergence point before
/// the summon animation commits. Active corpses still count until despawned.
/// </summary>
public sealed class SevarogBossMinionSummoner : MonoBehaviour
{
    enum MinionKind { Melee, Ranged, Charger }

    readonly struct PlannedSpawn
    {
        public readonly MinionKind Kind;
        public readonly Vector3 Position;

        public PlannedSpawn(MinionKind kind, Vector3 position)
        {
            Kind = kind;
            Position = position;
        }
    }

    [SerializeField] EnemyController meleePrefab;
    [SerializeField] EnemyController rangedPrefab;
    [SerializeField] EnemyController chargerPrefab;

    ObjectPool<EnemyController> meleePool;
    ObjectPool<EnemyController> rangedPool;
    ObjectPool<EnemyController> chargerPool;
    Transform poolRoot;
    Transform preparedTarget;
    readonly List<PlannedSpawn> prepared = new(5);
    readonly HashSet<EnemyController> active = new();
    readonly Dictionary<EnemyController, ObjectPool<EnemyController>> ownerPool =
        new();

    public bool CanSummon
    {
        get
        {
            EnsurePools();
            return meleePool != null && rangedPool != null &&
                chargerPool != null && active.Count == 0 &&
                prepared.Count == 0 && !HasAnyActiveMinion();
        }
    }
    public int ActiveCount => active.Count;

    public event System.Action<int, Vector3> MinionEmergenceStarted;
    public int PreparedCount => prepared.Count;

    /// <summary>예정된 스폰 지점들. 소환진 FX 가 캐스팅 동안 미리 그리는 데 쓴다.</summary>
    public IEnumerable<Vector3> PreparedPositions
    {
        get
        {
            foreach (PlannedSpawn spawn in prepared)
                yield return spawn.Position;
        }
    }

    static bool HasAnyActiveMinion()
    {
        EnemyController[] enemies = FindObjectsByType<EnemyController>(
            FindObjectsInactive.Exclude,
            FindObjectsSortMode.None);
        return enemies.Length > 0;
    }

    void Awake()
    {
        EnsurePools();
    }

    void EnsurePools()
    {
        if (meleePool != null && rangedPool != null && chargerPool != null)
            return;
        if (meleePrefab == null || rangedPrefab == null || chargerPrefab == null)
            return;

        GameObject root = new($"{name}_MinionPool");
        poolRoot = root.transform;
        meleePool = new ObjectPool<EnemyController>(meleePrefab, poolRoot, 5);
        rangedPool = new ObjectPool<EnemyController>(rangedPrefab, poolRoot, 2);
        chargerPool = new ObjectPool<EnemyController>(chargerPrefab, poolRoot, 1);
    }

    public bool TryPrepare(
        Transform player,
        float minimumRadius,
        float maximumRadius,
        float navMeshSampleRadius,
        float minimumSeparation,
        int attemptsPerMinion)
    {
        if (!CanSummon || player == null)
            return false;

        prepared.Clear();
        preparedTarget = player;
        int total = Random.Range(4, 6);
        int chargerCount = total == 5 ? 1 : 0;
        int rangedCount = Random.Range(0, 3);
        int meleeCount = total - chargerCount - rangedCount;

        List<MinionKind> kinds = new(total);
        for (int i = 0; i < meleeCount; i++) kinds.Add(MinionKind.Melee);
        for (int i = 0; i < rangedCount; i++) kinds.Add(MinionKind.Ranged);
        for (int i = 0; i < chargerCount; i++) kinds.Add(MinionKind.Charger);
        for (int i = kinds.Count - 1; i > 0; i--)
        {
            int swap = Random.Range(0, i + 1);
            (kinds[i], kinds[swap]) = (kinds[swap], kinds[i]);
        }

        float minRadius = Mathf.Max(0.5f, minimumRadius);
        float maxRadius = Mathf.Max(minRadius, maximumRadius);
        float separation = Mathf.Max(0.5f, minimumSeparation);
        int attempts = Mathf.Max(1, attemptsPerMinion);
        for (int i = 0; i < kinds.Count; i++)
        {
            if (!TryFindPosition(
                    player.position,
                    minRadius,
                    maxRadius,
                    Mathf.Max(0.1f, navMeshSampleRadius),
                    separation,
                    attempts,
                    out Vector3 position))
            {
                prepared.Clear();
                preparedTarget = null;
                return false;
            }
            prepared.Add(new PlannedSpawn(kinds[i], position));
        }
        return true;
    }

    bool TryFindPosition(
        Vector3 center,
        float minRadius,
        float maxRadius,
        float sampleRadius,
        float separation,
        int attempts,
        out Vector3 position)
    {
        float separationSqr = separation * separation;
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            Vector2 circle = Random.insideUnitCircle.normalized;
            if (circle.sqrMagnitude < 0.5f)
                circle = Vector2.right;
            float radius = Random.Range(minRadius, maxRadius);
            Vector3 candidate = center +
                new Vector3(circle.x, 0f, circle.y) * radius;
            if (!NavMesh.SamplePosition(
                    candidate, out NavMeshHit hit, sampleRadius,
                    NavMesh.AllAreas))
                continue;

            bool overlapsPlan = false;
            foreach (PlannedSpawn other in prepared)
            {
                Vector3 offset = hit.position - other.Position;
                offset.y = 0f;
                if (offset.sqrMagnitude < separationSqr)
                {
                    overlapsPlan = true;
                    break;
                }
            }
            if (overlapsPlan)
                continue;

            Vector3 bodyCenter = hit.position + Vector3.up * 0.9f;
            if (Physics.CheckSphere(
                    bodyCenter, 0.42f, ~0, QueryTriggerInteraction.Ignore))
                continue;

            position = hit.position;
            return true;
        }

        position = default;
        return false;
    }

    public bool SpawnPrepared(
        float emergenceDuration,
        float emergenceDepth,
        float emergenceEndDepth)
    {
        EnsurePools();
        if (prepared.Count == 0 || preparedTarget == null)
            return false;

        for (int index = 0; index < prepared.Count; index++)
        {
            PlannedSpawn spawn = prepared[index];
            ObjectPool<EnemyController> pool = PoolFor(spawn.Kind);
            Vector3 forward = preparedTarget.position - spawn.Position;
            forward.y = 0f;
            Quaternion rotation = forward.sqrMagnitude > 0.001f
                ? Quaternion.LookRotation(forward.normalized, Vector3.up)
                : Quaternion.identity;
            EnemyController enemy = pool.Get(spawn.Position, rotation);
            enemy.Despawned -= OnEnemyDespawned;
            enemy.Despawned += OnEnemyDespawned;
            ownerPool[enemy] = pool;
            active.Add(enemy);
            enemy.Initialize(preparedTarget);
            enemy.BeginSpawnEntrance(
                emergenceDuration,
                emergenceDepth,
                emergenceEndDepth);
            MinionEmergenceStarted?.Invoke(index, spawn.Position);
        }

        prepared.Clear();
        preparedTarget = null;
        return true;
    }

    public void CancelPrepared()
    {
        prepared.Clear();
        preparedTarget = null;
    }

    public void ReleaseAll()
    {
        CancelPrepared();
        EnemyController[] snapshot = new EnemyController[active.Count];
        active.CopyTo(snapshot);
        foreach (EnemyController enemy in snapshot)
            Release(enemy);
    }

    void OnEnemyDespawned(EnemyController enemy) => Release(enemy);

    void Release(EnemyController enemy)
    {
        if (enemy == null || !active.Remove(enemy))
            return;
        enemy.Despawned -= OnEnemyDespawned;
        if (ownerPool.Remove(enemy, out ObjectPool<EnemyController> pool))
            pool.Release(enemy);
    }

    ObjectPool<EnemyController> PoolFor(MinionKind kind) => kind switch
    {
        MinionKind.Ranged => rangedPool,
        MinionKind.Charger => chargerPool,
        _ => meleePool,
    };

    void OnDestroy()
    {
        ReleaseAll();
        if (poolRoot != null)
            Destroy(poolRoot.gameObject);
    }
}
