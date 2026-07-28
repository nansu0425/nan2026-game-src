using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 씬에 <b>미리 배치된</b> 적들을 등록·관리한다 — 웨이브 스폰이 아니라 "사전 배치 +
/// 어그로" 방식(2026-07-28 결정). 자식으로 배치된 <see cref="EnemyController"/> 를
/// 씬 시작 시 일괄 수집해 대상을 주입하고, <b>전부 죽으면 스테이지 클리어</b>다.
///
/// <para><b>재스폰이 없다.</b> 죽은 적은 사망 연출 뒤 비활성화될 뿐 다시 나오지
/// 않는다 — 클리어 판정이 "배치된 적 전멸"이므로 수가 늘면 안 된다. 오브젝트 풀은
/// 그래서 여기 없다(투사체·이펙트용으로는 유지).</para>
///
/// <para><see cref="GameFlowController"/> 는 <b>없어도 동작한다</b> — 테스트 씬에는
/// 흐름이 없다. 연결돼 있으면 전멸 시 <see cref="GameFlowController.ClearStage"/> 를
/// 부르고, 없으면 로그만 남긴다.</para>
///
/// <para><b>전리품 사전 배정(§5-2)도 여기서 한다</b> — 스테이지 시작 시 배치 목록에서
/// <see cref="lootDropCount"/> 마리를 무작위로 골라
/// <see cref="EnemyLootHolder.HasLoot"/> 를 켠다. 확률 드롭이 아니므로 한 판의 획득
/// 수가 항상 같다.</para>
///
/// <para>아직 없는 것: 사망 시 전리품 오브젝트 드롭(§5-1 — 오브/룬 + 획득 시
/// <see cref="GameFlowController.PickUpLoot"/>), 재시작(§8-2) 시 배치 복원. 붙을
/// 자리는 각각 <see cref="OnEnemyDied"/> 와 <see cref="InitializeEnemies"/> 다.</para>
/// </summary>
public sealed class PlacedEnemyManager : MonoBehaviour
{
    [Tooltip("추격 대상 — 플레이어")]
    [SerializeField] Transform target;

    [Tooltip("비워도 된다(테스트 씬). 연결하면 전멸 시 ClearStage 를 부른다")]
    [SerializeField] GameFlowController gameFlow;

    [Tooltip("이 배치에서 전리품을 들 적의 수 — §5-3 기준 스테이지 1·2는 3, 3은 4")]
    [SerializeField, Min(0)] int lootDropCount = 3;

    readonly List<EnemyController> placed = new();
    readonly HashSet<EnemyController> alive = new();

    void Awake()
    {
        if (target == null)
        {
            Debug.LogError("[PlacedEnemyManager] target 을 연결하세요.", this);
            enabled = false;
            return;
        }

        GetComponentsInChildren(includeInactive: true, placed);
        if (placed.Count == 0)
        {
            Debug.LogWarning(
                "[PlacedEnemyManager] 자식에 배치된 적이 없습니다 — 클리어 판정이 " +
                "돌지 않습니다.", this);
        }
    }

    void Start()
    {
        InitializeEnemies();
    }

    void Update()
    {
        // 임시 디버그 — 플레이어 공격(트랙 A)이 붙기 전까지, K 키로 가장 가까운
        // 적을 죽여 사망 → 전멸 → 클리어 판정을 확인한다.
        if (Keyboard.current?.kKey.wasPressedThisFrame == true)
            DebugKillNearest();
    }

    void InitializeEnemies()
    {
        foreach (EnemyController enemy in placed)
        {
            enemy.Died += OnEnemyDied;
            enemy.Despawned += OnEnemyDespawned;
            enemy.Initialize(target);
            alive.Add(enemy);
        }

        AssignLoot();
    }

    /// <summary>
    /// §5-2 사전 배정 — 배치 목록에서 <see cref="lootDropCount"/> 마리를 무작위로
    /// 골라 표시한다. 전부 끄고 다시 뽑으므로 재시작(§8-2) 때 그대로 다시 부르면
    /// 된다 — 판마다 "어떤 몬스터가 들고 있나"만 달라진다.
    ///
    /// <para>§5-2 의 개선 권장(구역별 최소 1개 배분)은 배치가 구역 단위로 나뉘는
    /// 시점(실전 씬)에 붙인다 — 지금은 구역 개념이 없다.</para>
    /// </summary>
    void AssignLoot()
    {
        var holders = new List<EnemyLootHolder>();
        foreach (EnemyController enemy in placed)
        {
            if (!enemy.TryGetComponent(out EnemyLootHolder holder))
            {
                Debug.LogWarning(
                    "[PlacedEnemyManager] EnemyLootHolder 가 없어 전리품 배정에서 " +
                    "제외됩니다.", enemy);
                continue;
            }

            holder.HasLoot = false;
            holders.Add(holder);
        }

        int count = Mathf.Min(lootDropCount, holders.Count);
        if (count < lootDropCount)
        {
            Debug.LogWarning(
                $"[PlacedEnemyManager] 배치 수({holders.Count})가 전리품 수" +
                $"({lootDropCount})보다 적습니다 — {count}개만 배정합니다.", this);
        }

        // 부분 Fisher–Yates — 앞 count 칸에 무작위 표본이 모인다.
        for (int index = 0; index < count; index++)
        {
            int pick = Random.Range(index, holders.Count);
            (holders[index], holders[pick]) = (holders[pick], holders[index]);
            holders[index].HasLoot = true;
        }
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

    /// <summary>
    /// 죽는 순간 — 클리어 판정은 여기서 한다. 사망 연출이 끝나기를 기다리면 마지막
    /// 적을 잡고도 클리어가 1초 늦는다.
    /// </summary>
    void OnEnemyDied(EnemyController enemy)
    {
        enemy.Died -= OnEnemyDied;
        alive.Remove(enemy);

        // 임시 — 전리품 오브젝트(§5-1 오브/룬)가 생기면 이 자리에서 떨군다.
        if (enemy.TryGetComponent(out EnemyLootHolder holder) && holder.HasLoot)
        {
            Debug.Log(
                $"[PlacedEnemyManager] 전리품 드롭 — {enemy.transform.position}",
                enemy);
        }

        if (alive.Count > 0)
            return;

        if (gameFlow != null)
            gameFlow.ClearStage();
        else
            Debug.Log("[PlacedEnemyManager] 전멸 — 스테이지 클리어.", this);
    }

    /// <summary>사망 연출이 끝난 뒤 — 시체를 치운다. 풀이 없으므로 끄기만 한다.</summary>
    void OnEnemyDespawned(EnemyController enemy)
    {
        enemy.Despawned -= OnEnemyDespawned;
        enemy.gameObject.SetActive(false);
    }
}
