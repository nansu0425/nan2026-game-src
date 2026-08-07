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
/// <para><b>흐름과의 결합은 양방향 모두 선택이다.</b> <see cref="gameFlow"/> 가
/// 연결되면 <see cref="GameFlowController.StageStarted"/> 를 구독해 스테이지가
/// (재)시작될 때마다 배치를 복원하고(§8-2 — 죽은 적 되살려 원위치·대기 상태로),
/// 연결이 없으면(순수 테스트) <c>Start</c> 에서 한 번만 초기화한다.</para>
///
/// <para><b>스테이지 루트마다 하나씩 둔다</b>(§7-3 — "각 맵 루트가 자기 적 사전 배치
/// 그룹을 포함한다"). 씬 전체에 하나만 두면 <see cref="Awake"/> 의 수집이
/// <c>includeInactive</c> 라 꺼져 있는 다른 구역의 적까지 한 집합이 되고, 그러면
/// 스테이지 1 을 클리어하는 데 갈 수도 없는 구역의 적이 필요해진다.</para>
///
/// <para><b>전리품 드롭</b> — <see cref="lootDropPrefab"/> 이 연결돼 있으면 표시된
/// 적이 죽는 자리에 인스턴스를 놓는다. 프리팹의 실체는 greybox 의
/// <see cref="TempStageTrigger"/>(Loot) 재사용이라, 밟으면
/// <see cref="GameFlowController.PickUpLoot"/> 가 불려 증강 3택으로 이어진다.
/// 실제 전리품 오브(§5-1 파티클)가 생기면 프리팹만 갈아끼운다.</para>
/// </summary>
public sealed class PlacedEnemyManager : MonoBehaviour
{
    [Tooltip("추격 대상 — 플레이어")]
    [SerializeField] Transform target;

    [Tooltip("비워도 된다(테스트 씬). 연결하면 전멸 시 ClearStage 를 부른다")]
    [SerializeField] GameFlowController gameFlow;

    [Tooltip("이 배치에서 전리품을 들 적의 수 — §5-3 기준 스테이지 1·2는 3, 3은 4")]
    [SerializeField, Min(0)] int lootDropCount = 3;

    [Tooltip("표시된 적이 죽는 자리에 놓을 전리품. 비우면 로그로 대신한다")]
    [SerializeField] TempStageTrigger lootDropPrefab;

    [Header("Health Potion")]
    [Tooltip("고정으로 물약을 들 적의 배치 순번. -1이면 이 스테이지에는 물약 운반자가 없다")]
    [SerializeField] int potionCarrierIndex = -1;

    [Tooltip("지정된 적이 죽는 자리에 놓을 체력 물약")]
    [SerializeField] HealthPotionPickup potionDropPrefab;

    [Tooltip("전멸했을 때 열 출구. 비우면 전멸 즉시 ClearStage 를 부른다(테스트 씬)")]
    [SerializeField] TempStageTrigger exitGate;

    [Tooltip("전멸했을 때 무장할 보스 홀 봉쇄. 이 구역에 보스 홀이 없으면 비운다")]
    [SerializeField] BossHallLockdown bossHallLockdown;

    /// <remarks>
    /// 연결돼 있으면 <b>전멸이 출구를 열지 않는다</b> — 보스를 잡아야 열린다
    /// (BOSS_DESIGN §5 — "최종 클리어 트리거는 적 전멸이 아니라 보스 처치"). 조우가 없는
    /// 구역에서는 비어 있고, 그러면 아래 판정이 지금까지와 완전히 같다.
    /// </remarks>
    [Tooltip("이 구역의 보스 조우. 연결하면 전멸 대신 보스 처치가 출구를 연다")]
    [SerializeField] BossHallEncounter bossEncounter;

    readonly List<EnemyController> placed = new();
    readonly HashSet<EnemyController> alive = new();

    /// <summary>
    /// 이번 스테이지의 초기화가 이미 끝났는가. <see cref="OnEnable"/> 과
    /// <see cref="OnStageStarted"/> 두 경로가 있어 이중 초기화를 막는다.
    /// </summary>
    bool initialized;

    /// <summary>이 구역에 배치된 적의 수. 자동 검증이 배치를 확인할 수 있게 열어 둔다.</summary>
    public int PlacedCount => placed.Count;

    /// <summary>
    /// 아직 살아 있는 적의 수. <b>초기화가 돌았는지의 지표이기도 하다</b> — 배치가 있는데
    /// 이 값이 0 이면 <see cref="InitializeEnemies"/> 가 아직 안 돈 것이다.
    /// </summary>
    public int AliveCount => alive.Count;

    /// <summary>
    /// 아직 획득하지 않은 전리품 수. 살아 있는 적에게 배정된 전리품과
    /// 바닥에 떨어진 미획득 전리품을 함께 센다.
    /// </summary>
    public int RemainingLootCount
    {
        get
        {
            int count = 0;
            foreach (EnemyController enemy in placed)
            {
                if (enemy != null &&
                    enemy.TryGetComponent(out EnemyLootHolder holder) &&
                    holder.HasLoot)
                {
                    count++;
                }
            }

            foreach (TempStageTrigger loot in droppedLoot)
            {
                if (loot != null && !loot.Consumed)
                    count++;
            }
            return count;
        }
    }

    /// <summary>배치 복원(§8-2)에 쓰는 원위치. Awake 에서 한 번 찍는다.</summary>
    readonly List<Pose> initialPoses = new();

    /// <summary>이번 스테이지에 떨군 전리품들 — 복원 때 치운다.</summary>
    readonly List<TempStageTrigger> droppedLoot = new();
    readonly List<HealthPotionPickup> droppedPotions = new();
    EnemyController potionCarrier;

    void Awake()
    {
        if (target == null)
        {
            Debug.LogError("[PlacedEnemyManager] target 을 연결하세요.", this);
            enabled = false;
            return;
        }

        CachePlacedEnemies();
    }

    /// <summary>
    /// <b>켜지는 순간이 곧 이 스테이지의 시작일 수 있다.</b> 스테이지 루트는
    /// <see cref="BattleStageAreas"/> 가 <see cref="GameFlowController.StageStarted"/> 를
    /// 받아 켜는데, 그 시점은 <b>그 이벤트가 발행되는 도중</b>이다. 여기서 방금 건
    /// 구독은 <b>진행 중인 그 호출을 받지 못한다</b> — 멀티캐스트 델리게이트는 호출을
    /// 시작할 때의 목록을 순회하기 때문이다. 그래서 구독만 걸고 끝내면 2·3 구역의 적은
    /// <see cref="EnemyController.Initialize"/> 를 영영 못 받아 대상을 모른 채 서 있고,
    /// <see cref="alive"/> 가 비어 클리어 판정도 돌지 않는다.
    ///
    /// <para>그래서 <b>켜질 때 이미 전투 중이면 여기서 직접 시작</b>한다. 타이틀에서
    /// 씬을 열어 둔 동안(<see cref="GameState.Battle"/> 이 아님)에는 아무것도 하지
    /// 않으므로, START 전에 적이 살아나는 일도 없다.</para>
    /// </summary>
    void OnEnable()
    {
        if (placed.Count == 0)
            CachePlacedEnemies();

        if (gameFlow == null)
            return;

        gameFlow.StageStarted += OnStageStarted;

        if (gameFlow.State == GameState.Battle)
            BeginStage();
    }

    void OnDisable()
    {
        if (gameFlow != null)
            gameFlow.StageStarted -= OnStageStarted;

        // 다음에 켜질 때는 새 스테이지다 — 그때 다시 초기화되어야 한다.
        initialized = false;
    }

    void Start()
    {
        // 흐름이 있으면 StageStarted 나 OnEnable 이 초기화 시점이다 — 타이틀에서
        // START 를 누르기 전에는 적이 살아 있으면 안 된다. 흐름이 없을 때만 즉시
        // 시작한다.
        if (gameFlow == null)
            InitializeEnemies();
    }

    void CachePlacedEnemies()
    {
        placed.Clear();
        initialPoses.Clear();
        GetComponentsInChildren(includeInactive: true, placed);
        if (placed.Count == 0)
        {
            Debug.LogWarning(
                "[PlacedEnemyManager] 자식에 배치된 적이 없습니다 — 클리어 판정이 " +
                "돌지 않습니다.", this);
            return;
        }

        foreach (EnemyController enemy in placed)
        {
            initialPoses.Add(new Pose(
                enemy.transform.position, enemy.transform.rotation));
        }
    }

    /// <summary>
    /// <b>명시적인 새 스테이지 신호는 언제나 재초기화한다.</b> 켜진 채로 다음 스테이지가
    /// 시작되는 씬이 있기 때문이다 — 구역을 껐다 켜는 <see cref="BattleStageAreas"/> 가
    /// 없는 테스트 씬에서는 <see cref="OnDisable"/> 이 영영 오지 않아
    /// <see cref="initialized"/> 가 true 로 굳고, 그러면 스테이지가 넘어가도 적이
    /// 부활하지 않아 <b>더 잡을 적도 떨어질 전리품도 없어진다.</b>
    /// </summary>
    void OnStageStarted(int stage)
    {
        initialized = false;
        BeginStage();
    }

    /// <summary>
    /// 스테이지 (재)시작 — §8-2 의 "씬 재로드 없는 초기화"가 적 쪽에서 하는 일.
    /// 죽어 꺼진 적을 되살려 원위치·대기 상태로 돌리고, 남은 전리품을 치우고,
    /// 배정을 다시 뽑는다.
    /// </summary>
    void BeginStage()
    {
        // OnEnable 과 OnStageStarted 두 경로가 <b>같은 스테이지 시작</b>에 대해 겹치는
        // 것만 막는다. 새 스테이지가 오면 OnStageStarted 가 이 플래그를 먼저 내린다.
        if (initialized)
            return;

        initialized = true;

        foreach (TempStageTrigger loot in droppedLoot)
        {
            if (loot != null)
                Destroy(loot.gameObject);
        }
        droppedLoot.Clear();

        foreach (HealthPotionPickup potion in droppedPotions)
        {
            if (potion != null)
                Destroy(potion.gameObject);
        }
        droppedPotions.Clear();
        potionCarrier = null;

        for (int index = 0; index < placed.Count; index++)
        {
            EnemyController enemy = placed[index];
            Pose pose = initialPoses[index];

            // 죽는 중이던(연출 진행) 적도 있으므로 구독을 먼저 정리한다 — 아래
            // InitializeEnemies 가 다시 붙일 때 이중 구독이 되지 않게.
            enemy.Died -= OnEnemyDied;
            enemy.Despawned -= OnEnemyDespawned;

            enemy.transform.SetPositionAndRotation(pose.position, pose.rotation);
            enemy.gameObject.SetActive(true);

            // 풀에 있던 것처럼 취급한다 — 죽으며 꺼 둔 콜라이더·시체 포즈를 되살리는
            // 절차가 정확히 같다.
            ((IPoolable)enemy).OnTakenFromPool();
        }

        alive.Clear();
        InitializeEnemies();
    }

    void Update()
    {
        // 임시 디버그 — 플레이어 공격(트랙 A)이 붙기 전까지, K 키로 가장 가까운
        // 적을 죽여 사망 → 전멸 → 클리어 판정을 확인한다.
        if (Keyboard.current?.kKey.wasPressedThisFrame == true)
            DebugKillNearest();

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (Keyboard.current?.f9Key.wasPressedThisFrame == true)
            DebugKillAll();
#endif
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

        AssignPotionCarrier();
        AssignLoot();
    }

    void AssignPotionCarrier()
    {
        potionCarrier = potionCarrierIndex >= 0 && potionCarrierIndex < placed.Count
            ? placed[potionCarrierIndex]
            : null;

        if (potionCarrierIndex >= placed.Count)
        {
            Debug.LogWarning(
                $"[PlacedEnemyManager] 물약 운반자 순번({potionCarrierIndex})이 " +
                $"배치 수({placed.Count})를 벗어났습니다.", this);
        }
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
            // 체력 물약과 증강 전리품이 같은 자리에서 겹쳐 떨어지면 F 프롬프트와
            // 시각 효과가 포개진다. 지정 물약 운반자는 증강 전리품 후보에서 뺀다.
            if (enemy == potionCarrier)
                continue;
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

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    /// <summary>
    /// <b>F9</b> — 이 구역의 살아 있는 적을 한 번에 전부 죽인다. 보스 홀 봉쇄처럼
    /// <b>전멸한 뒤에만 볼 수 있는 것</b>을 확인할 때, 스물여덟 마리를 손으로 잡지 않기
    /// 위한 것이다.
    ///
    /// <para><b>끄지 않고 죽인다.</b> 오브젝트를 비활성화하면 <see cref="OnEnemyDied"/> 가
    /// 돌지 않아 전멸 판정·전리품·<c>Arm</c> 이 전부 건너뛰어진다 — 그러면 정작 확인하려던
    /// 것이 일어나지 않는다. 평소와 같은 치명타를 넣어 <b>같은 경로로</b> 죽인다.</para>
    ///
    /// <para><b>목록을 복사해서 돈다.</b> 죽는 순간 <see cref="OnEnemyDied"/> 가
    /// <see cref="alive"/> 에서 빼므로, 집합을 그대로 순회하면 첫 죽음에서 예외가 난다.</para>
    ///
    /// <para><b>구역을 가리지 않아도 된다</b> — <c>BattleStageAreas.ActivateStage</c> 가
    /// 다른 구역 루트를 꺼 두므로 그쪽 <see cref="Update"/> 는 아예 돌지 않는다. 언제나
    /// <b>지금 있는 구역</b>만 전멸한다.</para>
    ///
    /// <para>배포 빌드에는 들어가지 않는다(<c>UNITY_EDITOR || DEVELOPMENT_BUILD</c>).</para>
    /// </summary>
    void DebugKillAll()
    {
        EnemyController[] snapshot = alive.ToArray();
        foreach (EnemyController enemy in snapshot)
        {
            enemy.Health.TakeDamage(
                float.MaxValue,
                new DamageInfo(gameObject, target.position));
        }

        Debug.Log($"[PlacedEnemyManager] F9 — {snapshot.Length}마리를 전멸시켰습니다.", this);
    }
#endif

    /// <summary>
    /// 죽는 순간 — 전멸 판정은 여기서 한다. 사망 연출이 끝나기를 기다리면 마지막
    /// 적을 잡고도 판정이 1초 늦는다.
    ///
    /// <para><b>전멸이 곧 클리어는 아니다.</b> <see cref="exitGate"/> 가 연결돼 있으면
    /// 전멸은 <b>출구를 여는</b> 데까지만 하고, 클리어 확정은 플레이어가 그 출구로
    /// 걸어 들어갈 때 게이트가 부른다 — 그래야 스테이지가 "다음 구역으로 이동한다"로
    /// 끝나고, 마지막 적을 잡은 자리에서 화면이 넘어가지 않는다. 게이트가 없으면
    /// (테스트 씬) 전멸 즉시 클리어다.</para>
    /// </summary>
    void OnEnemyDied(EnemyController enemy)
    {
        enemy.Died -= OnEnemyDied;
        alive.Remove(enemy);

        if (enemy.TryGetComponent(out EnemyLootHolder holder) && holder.HasLoot)
        {
            holder.HasLoot = false;
            DropLoot(enemy.transform.position);
        }

        if (enemy == potionCarrier)
        {
            potionCarrier = null;
            DropPotion(enemy.transform.position);
        }

        if (alive.Count > 0)
            return;

        // 보스 홀 봉쇄는 <b>여기서 잠기지 않는다 — 무장만 한다.</b> 플레이어가 아직 통로에
        // 있을 수 있고(원거리로 밖에서 정리한 경우), 그때 문이 닫히면 들어갈 수 없게 된다.
        // 실제 봉쇄는 플레이어가 방에 들어서는 순간 <see cref="BossHallLockdown"/> 이 한다.
        if (bossHallLockdown != null)
            bossHallLockdown.Arm();

        // 보스가 있는 구역에서는 전멸이 <b>보스를 부르는 데까지만</b> 한다 — 출구를 여는
        // 것은 보스 처치이고, 그 일은 <see cref="BossHallEncounter"/> 가 맡는다. 여기서
        // 함께 열면 보스를 지나쳐 나갈 수 있게 된다.
        if (bossEncounter != null)
            return;

        if (exitGate != null)
        {
            exitGate.Unlock();
            return;
        }

        if (gameFlow != null)
            gameFlow.ClearStage();
        else
            Debug.Log("[PlacedEnemyManager] 전멸 — 스테이지 클리어.", this);
    }

    /// <summary>
    /// 죽은 자리에 전리품을 놓는다. 프리팹이 없으면(테스트) 로그로 대신한다 —
    /// 배정·드롭 시점 검증에는 그걸로 충분하다.
    /// </summary>
    void DropLoot(Vector3 position)
    {
        if (lootDropPrefab == null)
        {
            Debug.Log($"[PlacedEnemyManager] 전리품 드롭 — {position}", this);
            return;
        }

        TempStageTrigger loot = Instantiate(
            lootDropPrefab, position, Quaternion.identity);
        loot.RuntimeAssign(gameFlow);
        droppedLoot.Add(loot);
    }

    void DropPotion(Vector3 position)
    {
        if (potionDropPrefab == null)
        {
            Debug.Log($"[PlacedEnemyManager] 체력 물약 드롭 — {position}", this);
            return;
        }

        HealthPotionPickup potion = Instantiate(
            potionDropPrefab, position, Quaternion.identity);
        potion.RuntimeAssign(gameFlow);
        droppedPotions.Add(potion);
    }

    /// <summary>사망 연출이 끝난 뒤 — 시체를 치운다. 풀이 없으므로 끄기만 한다.</summary>
    void OnEnemyDespawned(EnemyController enemy)
    {
        enemy.Despawned -= OnEnemyDespawned;
        enemy.gameObject.SetActive(false);
    }

#if UNITY_EDITOR
    /// <summary>
    /// 에디터 셋업 스크립트가 참조를 채워 넣는 통로. 런타임 코드는 쓰지 않는다.
    /// 같은 값을 다시 대입해도 직렬화 결과가 같으므로 재실행이 diff 를 만들지 않는다
    /// (ASSET_PIPELINE.md 규칙 18 ①).
    /// </summary>
    public void EditorAssign(
        Transform chaseTarget,
        GameFlowController flowController,
        int dropCount,
        TempStageTrigger dropPrefab,
        TempStageTrigger gate,
        BossHallLockdown lockdown,
        BossHallEncounter encounter)
    {
        target = chaseTarget;
        gameFlow = flowController;
        lootDropCount = dropCount;
        lootDropPrefab = dropPrefab;
        exitGate = gate;
        bossHallLockdown = lockdown;
        bossEncounter = encounter;
    }

    public void EditorAssignPotion(
        int carrierIndex,
        HealthPotionPickup dropPrefab)
    {
        potionCarrierIndex = carrierIndex;
        potionDropPrefab = dropPrefab;
    }
#endif
}
