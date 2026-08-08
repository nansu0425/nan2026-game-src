using System;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// ⑥ 보스 홀의 <b>조우</b> — 봉쇄가 잠기면 보스를 깨우고, 보스가 죽어야 출구를 연다.
///
/// <para><b>스폰 조건을 새로 만들지 않는다.</b> 등장은 <see cref="BossHallLockdown"/> 이
/// 잠기는 순간에 그대로 얹는다 — 그쪽 조건이 이미 "적 전멸(자격) + 플레이어가 방 안
/// (시점)"이고, 그것이 BOSS_DESIGN §1 이 정한 보스 등장 조건과 <b>같은 문장</b>이기
/// 때문이다. 여기에 조건을 한 벌 더 두면 둘이 갈라질 자리만 생긴다.</para>
///
/// <para><b>보스는 전멸 집계 밖이다</b>(BOSS_DESIGN §5 가 "구현 시 필수"로 짚은 항목).
/// 지키는 장치가 따로 없어도 되는 이유는 구조가 이미 그렇기 때문이다 — 보스 프리팹에는
/// <see cref="EnemyController"/> 가 없고(독립 <see cref="SevarogBossController"/>),
/// 소환 잡몹은 <c>SevarogBossMinionSummoner</c> 가 씬 루트에 만드는 자기 풀에 산다.
/// <see cref="PlacedEnemyManager"/> 는 <b>자기 자식의 <c>EnemyController</c></b> 만 세므로
/// 둘 다 애초에 세어지지 않는다. 이 컨테이너를 <c>PlacedEnemies</c> 밖에 두는 이유가
/// 그것이다.</para>
///
/// <para><b>출구를 여는 주체가 바뀐다.</b> 다른 구역에서는 전멸이 곧 출구지만
/// (<see cref="PlacedEnemyManager"/>), 여기서는 전멸이 <b>보스를 부를 뿐</b>이고 출구는
/// 보스가 죽어야 열린다. 매니저 쪽은 이 컴포넌트가 연결돼 있으면 출구에 손대지 않는다.</para>
///
/// <para><b>막다른 길이 되지 않는다.</b> 포탈은 보스 홀 <b>안</b>에 있으므로(서벽 성문 앞)
/// 플레이어가 출구를 보려면 반드시 방에 들어와야 하고, 들어오는 순간 봉쇄가 잠겨 보스가
/// 나온다. 보스를 부를 수 없는데 출구만 잠기는 상태는 생기지 않는다.</para>
/// </summary>
[DisallowMultipleComponent]
public sealed class BossHallEncounter : MonoBehaviour
{
    public event Action BossDefeated;

    [Header("방아쇠")]
    [Tooltip("이것이 잠기는 순간이 곧 보스 등장 시점이다")]
    [SerializeField] BossHallLockdown lockdown;

    /// <remarks>
    /// 문이 다 올라오는 데 <c>BossHallLockdown.riseSeconds</c>(0.8초)가 걸린다. 같은
    /// 순간에 보스까지 나오면 돌문·불·바닥·보스가 한 프레임에 겹쳐 <b>무엇이 일어났는지</b>
    /// 가 읽히지 않는다. 문이 닫히는 것을 먼저 보여 주고 그 다음에 방의 주인을 낸다.
    /// </remarks>
    [Tooltip("봉쇄가 잠긴 뒤 보스가 나오기까지의 간격(초)")]
    [SerializeField, Min(0f)] float spawnDelaySeconds = 0.8f;

    [Header("보스")]
    [Tooltip("꺼진 채로 씬에 놓여 있는 보스. 봉쇄와 함께 켜진다")]
    [SerializeField] SevarogBossController boss;

    /// <remarks>
    /// <see cref="SevarogBossController.Health"/> 를 쓰지 않는 이유는 그것이
    /// <c>Awake</c> 에서 채워지는데 <b>보스가 꺼진 채로 시작</b>하기 때문이다 — 그때까지는
    /// null 이라 구독할 것이 없다. 생성기가 같은 오브젝트의 컴포넌트를 직접 넣어 준다.
    /// </remarks>
    [Tooltip("보스의 체력. 여기서 죽음을 듣는다")]
    [SerializeField] EnemyHealth bossHealth;

    [Tooltip("보스가 쫓을 대상 — 플레이어")]
    [SerializeField] Transform target;

    [Header("출구")]
    [Tooltip("보스를 잡아야 열리는 출구 포탈")]
    [SerializeField] TempStageTrigger exitGate;

    [Tooltip("출구가 없을 때(테스트) 보스 처치로 곧장 클리어를 부른다")]
    [SerializeField] GameFlowController gameFlow;

    BossDefeatBanner defeatBanner;

    /// <summary>보스가 이미 깨어났는가. 한 판에 한 번뿐이다.</summary>
    bool spawned;

    /// <summary>봉쇄는 잠겼고 <see cref="spawnDelaySeconds"/> 를 기다리는 중인가.</summary>
    bool spawnPending;

    float spawnAt;

    /// <summary>보스가 깨어났는가. 자동 검증이 조우 상태를 확인할 수 있게 열어 둔다.</summary>
    public bool BossSpawned => spawned;

    void Awake()
    {
        defeatBanner = GetComponent<BossDefeatBanner>();
        if (defeatBanner == null)
            defeatBanner = gameObject.AddComponent<BossDefeatBanner>();
    }

    /// <summary>
    /// <b>켜지는 순간이 곧 이 스테이지의 시작이다.</b> 구역 루트는
    /// <see cref="BattleStageAreas"/> 가 껐다 켜므로, 여기서 되감으면 재도전이 저절로
    /// 처리된다 — <see cref="GameFlowController.StageStarted"/> 를 여기서 구독해도 그
    /// 발행은 <b>이미 진행 중</b>이라 받지 못한다(<see cref="PlacedEnemyManager.OnEnable"/>
    /// 의 같은 사정). 그래도 구독은 걸어 둔다: 구역을 껐다 켜지 않는 테스트 씬에서는
    /// 그쪽이 유일한 신호다.
    /// </summary>
    void OnEnable()
    {
        if (lockdown != null)
            lockdown.LockedDown += OnLockedDown;
        if (bossHealth != null)
            bossHealth.Died += OnBossDied;
        if (gameFlow != null)
            gameFlow.StageStarted += OnStageStarted;

        ResetEncounter();
    }

    void OnDisable()
    {
        if (lockdown != null)
            lockdown.LockedDown -= OnLockedDown;
        if (bossHealth != null)
            bossHealth.Died -= OnBossDied;
        if (gameFlow != null)
            gameFlow.StageStarted -= OnStageStarted;
    }

    void OnStageStarted(int stage) => ResetEncounter();

    /// <summary>
    /// 보스를 도로 재우고 방을 열어 둔다. 봉쇄까지 함께 되감는 이유는
    /// <see cref="BossHallLockdown.ResetLockdown"/> 에 적었다.
    /// </summary>
    void ResetEncounter()
    {
        spawned = false;
        spawnPending = false;

        if (defeatBanner != null)
            defeatBanner.HideImmediate();

        if (boss != null)
            boss.gameObject.SetActive(false);

        if (lockdown != null)
            lockdown.ResetLockdown();
    }

    void OnLockedDown()
    {
        if (spawned || spawnPending)
            return;

        spawnPending = true;
        spawnAt = Time.time + spawnDelaySeconds;
    }

    void Update()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (Keyboard.current?.f8Key.wasPressedThisFrame == true)
            DebugKillBoss();
#endif

        if (!spawnPending || Time.time < spawnAt)
            return;

        spawnPending = false;
        Spawn();
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    /// <summary>
    /// <b>F8</b> — 나와 있는 보스를 한 번에 죽인다. 전멸(<c>F9</c>)로 보스를 부른 뒤
    /// <b>보스를 잡아야만 볼 수 있는 것</b>(출구 해제 · 클리어)을 확인할 때, 한 판을 다
    /// 싸우지 않기 위한 것이다. <see cref="PlacedEnemyManager"/> 의 <c>F9</c> 와 짝이다.
    ///
    /// <para><b>끄지 않고 죽인다</b> — 그쪽과 같은 규율이다. 오브젝트를 비활성화하면
    /// <see cref="EnemyHealth.Died"/> 가 돌지 않아 사망 연출도
    /// <see cref="OnBossDied"/> 의 출구 해제도 건너뛰어진다 — 그러면 정작 확인하려던
    /// 것이 일어나지 않는다. 평소와 같은 치명타를 넣어 <b>같은 경로로</b> 죽인다.</para>
    ///
    /// <para><b>깨어나기 전에는 듣지 않는다.</b> 보스는 꺼져 있어도 체력이 차 있어 여기서
    /// 죽일 수는 있지만, 그 죽음은 <see cref="OnBossDied"/> 가 <see cref="spawned"/> 가
    /// 아니라는 이유로 버린다 — 출구는 잠긴 채 보스만 사라져 <b>나갈 수 없는 방</b>이
    /// 된다. 아직이면 아무것도 하지 않고 이유를 남긴다.</para>
    ///
    /// <para><b>구역을 가리지 않아도 된다</b> — 이 컴포넌트는 보스 홀이 있는 구역 루트
    /// 아래에 있고 <c>BattleStageAreas.ActivateStage</c> 가 다른 구역을 꺼 두므로, 그
    /// 구역에 들어가기 전에는 이 <see cref="Update"/> 자체가 돌지 않는다.</para>
    ///
    /// <para>배포 빌드에는 들어가지 않는다(<c>UNITY_EDITOR || DEVELOPMENT_BUILD</c>).</para>
    /// </summary>
    void DebugKillBoss()
    {
        if (!spawned)
        {
            Debug.Log("[BossHallEncounter] F8 — 보스가 아직 나오지 않았습니다.", this);
            return;
        }

        if (bossHealth == null || bossHealth.IsDead)
            return;

        // 어디서 맞았는지는 플레이어 자리로 준다 — 사망 처리는 방향을 쓰지 않지만,
        // 마지막 피해 정보가 평소의 한 방과 같은 모양이어야 구독자가 갈라지지 않는다.
        Vector3 source = target != null ? target.position : transform.position;
        bossHealth.TakeDamage(float.MaxValue, new DamageInfo(gameObject, source));

        Debug.Log("[BossHallEncounter] F8 — 보스를 처치했습니다.", this);
    }
#endif

    /// <summary>
    /// 보스를 깨운다. <see cref="SevarogBossController.Initialize"/> 로 체력·패턴 상태를
    /// 새로 잡고 <see cref="SevarogBossController.Activate"/> 로 등장 연출에 들어간다 —
    /// 프리팹의 정의가 <c>activateOnEnable</c> 을 꺼 두고 있어(켜도 <c>Dormant</c> 다)
    /// 깨우는 것은 언제나 부르는 쪽의 일이다.
    /// </summary>
    void Spawn()
    {
        if (boss == null)
        {
            // 보스가 없으면 이 방은 <b>나갈 수 없는 방</b>이 된다 — 출구가 보스에 걸려
            // 있기 때문이다. 배선 실수로 판을 못 끝내는 것보다 열어 두고 경고를 남긴다.
            Debug.LogError(
                "[BossHallEncounter] 보스가 연결돼 있지 않아 등장을 건너뛰고 출구를 엽니다.",
                this);
            OpenExit();
            return;
        }

        spawned = true;
        boss.gameObject.SetActive(true);
        boss.Initialize(target);
        boss.Activate(target);
    }

    void OnBossDied(EnemyHealth _, DamageInfo __)
    {
        // 깨우기 전의 죽음 신호는 이 조우의 것이 아니다(에디터에서 보스를 직접 만졌을 때 등).
        if (!spawned)
            return;

        BossDefeated?.Invoke();

        if (defeatBanner == null)
            defeatBanner = GetComponent<BossDefeatBanner>();
        defeatBanner?.Play();

        // 등장을 봉쇄에 얹었듯 소멸도 같은 곳에 얹는다 — 라임이 빠지고 주황 여덟이
        // 도로 켜진다. 문·바닥·방 밖은 그대로다(<see cref="BossHallLockdown.RestoreFires"/>):
        // 출구는 방 <b>안</b>의 포탈이라 봉쇄를 풀 이유가 없다.
        if (lockdown != null)
            lockdown.RestoreFires();

        OpenExit();
    }

    /// <summary>
    /// 출구를 연다. 포탈이 있으면 <b>여는 데까지만</b> 하고 클리어 확정은 플레이어가 그
    /// 포탈을 밟을 때다 — 마지막 적을 잡은 자리에서 화면이 넘어가지 않게 하려는
    /// <see cref="PlacedEnemyManager"/> 의 규약과 같다.
    /// </summary>
    void OpenExit()
    {
        if (exitGate != null)
        {
            exitGate.Unlock();
            return;
        }

        if (gameFlow != null)
            gameFlow.ClearStage();
        else
            Debug.Log("[BossHallEncounter] 보스 처치 — 열 출구가 없습니다.", this);
    }

#if UNITY_EDITOR
    /// <summary>
    /// 에디터 셋업 스크립트가 참조를 채워 넣는 통로. 같은 값을 다시 대입해도 직렬화
    /// 결과가 같으므로 재실행이 diff 를 만들지 않는다(ASSET_PIPELINE.md 규칙 18 ①).
    /// </summary>
    public void EditorAssign(
        BossHallLockdown hallLockdown,
        SevarogBossController hallBoss,
        EnemyHealth hallBossHealth,
        Transform chaseTarget,
        TempStageTrigger gate,
        GameFlowController flowController)
    {
        lockdown = hallLockdown;
        boss = hallBoss;
        bossHealth = hallBossHealth;
        target = chaseTarget;
        exitGate = gate;
        gameFlow = flowController;
    }
#endif
}
