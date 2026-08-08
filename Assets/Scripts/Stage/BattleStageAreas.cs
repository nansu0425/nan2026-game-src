using System;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 한 씬 안에 나란히 놓인 스테이지 구역을 켜고 끄며, 플레이어를 그 구역의 시작점으로
/// 옮긴다. 스테이지가 넘어갈 때 <b>씬을 다시 로드하지 않는다</b>는 GAME_DESIGN.md §8-2 의
/// 요구를 지형 쪽에서 구현한 것이다 — 구역 3개가 처음부터 같은 씬에 있고, 전환은
/// <see cref="GameObject.SetActive"/> 와 텔레포트뿐이라 로딩이 없다.
///
/// <para><b>비활성 구역은 그리지도 갱신하지도 않는다.</b> 구역을 통째로 끄므로 draw
/// call 은 활성 구역 것만 든다. 다만 <b>NavMeshSurface 를 구역 안에 두면 안 된다</b> —
/// 구역을 끄는 순간 그 컴포넌트의 <c>OnDisable</c> 이 NavMesh 데이터를 통째로 내려
/// 버린다. 그래서 surface 는 씬 루트에 따로 두고 세 구역을 한 번에 굽는다.</para>
///
/// <para><b>흐름을 몰라도 동작한다.</b> <see cref="flow"/> 는 선택 참조다. 비어 있으면
/// 이 컴포넌트는 <see cref="ActivateStage"/> 를 직접 불러 주는 쪽(Inspector 의 context
/// menu 등)에만 반응하고, 채워져 있으면 <see cref="GameFlowController.StageStarted"/> 에
/// 붙는다. 맵이 게임 흐름을 알아야 할 이유가 없으므로 의존 방향을 한쪽으로만 둔다.</para>
///
/// <para><b>왜 하필 <c>StageStarted</c> 인가</b> — 증강 선택에 들어오는 경로가 둘인데
/// 나가는 곳이 다르기 때문이다(§5-3). 전리품을 주워서 들어왔으면 <b>같은 스테이지</b>로
/// 돌아가고(스테이지당 3~4회, 한 판에 10회), 스테이지 클리어 보상으로 들어왔으면
/// <b>다음 스테이지</b>로 간다(한 판에 2회). <see cref="GameFlowController"/> 는 후자에서만
/// 이 이벤트를 발행하므로, 이것만 구독하면 <b>전리품을 아무리 주워도 플레이어가 시작점으로
/// 튕기지 않는다.</b></para>
/// </summary>
public sealed class BattleStageAreas : MonoBehaviour
{
    [Header("Stage Areas")]
    [SerializeField] Transform[] stageRoots;
    [SerializeField] Transform[] playerStarts;

    [Header("Player")]
    [SerializeField] Transform player;

    [Header("Flow (optional)")]
    [Tooltip("비워 두면 맵이 단독으로 동작한다. 채우면 StageStarted 에 붙는다.")]
    [SerializeField] GameFlowController flow;

    /// <summary>지금 켜져 있는 구역 번호(1부터). 아직 아무것도 안 켰으면 0.</summary>
    public int ActiveStage { get; private set; }

    /// <summary>
    /// 구역이 실제로 <b>켜진 직후</b> 그 번호로 발행된다.
    ///
    /// <para><b><see cref="GameFlowController.StageStarted"/> 와 갈린다.</b> 저쪽은 "판이
    /// 몇 번째 스테이지를 시작했는가"이고 이쪽은 "지금 화면에 어느 구역이 떠 있는가"다.
    /// 둘은 대개 같지만 <see cref="ActivateStage"/> 를 직접 부르는 경로(Inspector 의 context
    /// menu, 디버그 이동)에서는 흐름이 그대로인 채 구역만 바뀌므로 갈라진다 — 실제로 그
    /// 상태에서 <b>구역은 3인데 흐름은 1</b>인 화면이 나왔고, 흐름 이벤트에 붙어 있던
    /// 분위기 전환(<see cref="BattleStageAtmosphere"/>)이 따라오지 못했다.</para>
    ///
    /// <para>그래서 <b>보이는 것에 딸린 것은 이 이벤트를 쓴다.</b> 안개·배경처럼 "지금 어느
    /// 구역을 보고 있는가"로 정해지는 값이 그렇다.</para>
    /// </summary>
    public event Action<int> StageActivated;

    /// <summary>씬에 놓인 구역 수. <see cref="GameFlowController.StageCount"/> 와 같아야 한다.</summary>
    public int StageCount => stageRoots != null ? stageRoots.Length : 0;

    void Awake()
    {
        // 씬을 열자마자 1번 구역만 보이는 상태로 맞춘다. 타이틀에서 START 를 누르면
        // 흐름이 StageStarted(1) 을 발행해 같은 결과를 한 번 더 만들지만, 그 전에도
        // 씬이 어정쩡하게 세 구역이 다 켜진 상태로 있지 않게 하려는 것이다.
        ActivateStage(1);
    }

    void OnEnable()
    {
        if (flow != null)
            flow.StageStarted += ActivateStage;
    }

    void OnDisable()
    {
        if (flow != null)
            flow.StageStarted -= ActivateStage;
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    const float DebugBossApproachDistance = 6f;

    /// <remarks>
    /// <see cref="Update"/> 를 통째로 조건부 컴파일 안에 둔다. 배포 빌드에 빈 메서드만
    /// 남겨도 Unity 는 그것을 매 프레임 부른다.
    /// </remarks>
    void Update()
    {
        if (Keyboard.current?.f7Key.wasPressedThisFrame == true)
            DebugTeleportToBoss();

        if (Keyboard.current?.f10Key.wasPressedThisFrame == true)
            DebugClearStage();
    }

    /// <summary>
    /// <b>F7</b> — 마지막 스테이지로 건너뛴 뒤 플레이어를 보스 소환 지점 바로 앞에
    /// 순간이동시킨다. 보스와 겹치지 않도록 정면 6m를 비우고, 플레이어가 보스를 바라보게
    /// 돌린다. 적 처치나 보스 소환 자체는 건드리지 않는다.
    /// </summary>
    void DebugTeleportToBoss()
    {
        if (stageRoots == null || stageRoots.Length == 0)
        {
            Debug.LogWarning(
                "[BattleStageAreas] F7 — 보스 스테이지를 찾을 수 없습니다.",
                this);
            return;
        }

        if (player == null)
        {
            Debug.LogWarning(
                "[BattleStageAreas] F7 — 플레이어가 연결돼 있지 않습니다.",
                this);
            return;
        }

        int bossStage = stageRoots.Length;
        Transform bossStageRoot = stageRoots[bossStage - 1];
        SevarogBossController boss = bossStageRoot != null
            ? bossStageRoot.GetComponentInChildren<SevarogBossController>(true)
            : null;

        if (boss == null)
        {
            Debug.LogWarning(
                "[BattleStageAreas] F7 — 마지막 스테이지에서 보스 소환 위치를 찾지 못했습니다.",
                this);
            return;
        }

        if (flow != null)
        {
            if (flow.StageCount != bossStage)
            {
                Debug.LogWarning(
                    $"[BattleStageAreas] F7 — 흐름의 스테이지 수({flow.StageCount})와 " +
                    $"구역 수({bossStage})가 달라 이동하지 않습니다.",
                    this);
                return;
            }

            if (flow.State != GameState.Battle)
            {
                Debug.Log(
                    $"[BattleStageAreas] F7 — 전투 중이 아니라 이동하지 않습니다(지금: {flow.State}).",
                    this);
                return;
            }

            // 이미 보스 스테이지라면 StageStarted 를 다시 발행하지 않는다. 반복해서 F7을 눌렀을 때
            // 진행 중인 보스전이 초기화되지 않고 위치만 다시 잡혀야 한다.
            if (flow.CurrentStage != bossStage || ActiveStage != bossStage)
                flow.DebugBeginStage(bossStage);
        }
        else if (ActiveStage != bossStage)
        {
            ActivateStage(bossStage);
        }

        Vector3 bossForward = boss.transform.forward;
        bossForward.y = 0f;
        if (bossForward.sqrMagnitude < 0.001f)
            bossForward = Vector3.forward;
        else
            bossForward.Normalize();

        Vector3 groundPosition =
            boss.transform.position + bossForward * DebugBossApproachDistance;
        Vector3 lookDirection = boss.transform.position - groundPosition;
        lookDirection.y = 0f;
        Quaternion rotation = lookDirection.sqrMagnitude > 0.001f
            ? Quaternion.LookRotation(lookDirection, Vector3.up)
            : player.rotation;

        MovePlayer(groundPosition, rotation);
        Debug.Log(
            $"[BattleStageAreas] F7 — 스테이지 {bossStage} 보스 소환 지점 앞으로 이동.",
            this);
    }

    /// <summary>
    /// <b>F10</b> — 지금 스테이지를 <b>정상 클리어</b>한다. 출구 포탈을 밟는 것과 같은
    /// 호출(<see cref="GameFlowController.ClearStage"/>)이라, 다음 스테이지에 도착했을 때의
    /// 상태가 실제로 걸어 나갔을 때와 다르지 않다 — <c>TempStageTrigger</c> 의
    /// <c>StageClear</c> 분기가 하는 일이 이 호출뿐이고 따로 붙은 연출이 없다.
    ///
    /// <para><b>증강 선택을 건너뛰지 않는다.</b> 여기서 <c>ConfirmAugment</c> 까지 이어
    /// 부르면 카드가 골라지지 않은 채 확정돼 <c>AugmentRunState.TrySelect</c> 가 돌지
    /// 않는다 — 증강 하나가 빠진 채 넘어가므로 그것은 "정상 클리어한 상태"가 아니다.
    /// 3택은 평소대로 띄우고, 고르는 것은 사람에게 맡긴다.</para>
    ///
    /// <para><b>마지막 스테이지에서는 엔딩으로 간다</b> — 흐름이 <c>IsFinalStage</c> 를 보고
    /// <c>EndRun(cleared: true)</c> 로 갈라 주므로 여기서 나눌 것이 없다.</para>
    ///
    /// <para><b>구역이 아니라 여기 있는 이유</b>는 F8·F9 와 갈린다. 그 둘은 자기 구역의 것
    /// (보스 · 배치된 적)을 다루므로 구역 컴포넌트에 있지만, 스테이지 클리어는 어느 구역에
    /// 있든 들어야 한다. 이 컴포넌트는 씬에 하나이고 늘 켜져 있다.</para>
    ///
    /// <para>배포 빌드에는 들어가지 않는다(<c>UNITY_EDITOR || DEVELOPMENT_BUILD</c>).</para>
    /// </summary>
    void DebugClearStage()
    {
        if (flow == null)
        {
            Debug.LogWarning(
                "[BattleStageAreas] F10 — 흐름이 연결돼 있지 않아 클리어할 수 없습니다.",
                this);
            return;
        }

        // 전투 중이 아니면(증강 선택 · 결과 화면) 흐름이 경고를 남기며 거절한다. 디버그 키가
        // 그 경고를 만들 이유는 없으므로 미리 걸러 낸다 — TempStageTrigger.CanFire 가 같은
        // 이유로 같은 검사를 한다.
        if (flow.State != GameState.Battle)
        {
            Debug.Log(
                $"[BattleStageAreas] F10 — 전투 중이 아니라 넘어갑니다(지금: {flow.State}).",
                this);
            return;
        }

        Debug.Log(
            $"[BattleStageAreas] F10 — 스테이지 {flow.CurrentStage} 클리어.",
            this);
        flow.ClearStage();
    }
#endif

    /// <summary>
    /// <paramref name="stage"/> 번 구역만 켜고 플레이어를 그 구역의 시작점으로 옮긴다.
    /// 번호는 1부터이며 범위를 벗어나면 잘라서 쓴다 — 흐름이 스테이지 수를 바꿔도
    /// 맵이 예외로 죽지 않는 편이 낫다.
    /// </summary>
    public void ActivateStage(int stage)
    {
        if (stageRoots == null || stageRoots.Length == 0)
        {
            Debug.LogWarning(
                "[BattleStageAreas] 구역 루트가 비어 있어 전환할 것이 없습니다.",
                this);
            return;
        }

        int index = Mathf.Clamp(stage, 1, stageRoots.Length) - 1;

        for (int i = 0; i < stageRoots.Length; i++)
        {
            Transform root = stageRoots[i];
            if (root != null)
                root.gameObject.SetActive(i == index);
        }

        ActiveStage = index + 1;
        MovePlayerToStart(index);
        StageActivated?.Invoke(ActiveStage);
    }

    /// <summary>
    /// 플레이어를 해당 구역의 시작점으로 순간이동시킨다.
    ///
    /// <para><b><see cref="CharacterController"/> 를 잠시 끄는 이유</b> — 이 컴포넌트는
    /// 자기 위치를 내부에 따로 들고 있어서, 켜진 채로 <c>transform</c> 만 옮기면 다음
    /// <c>Move()</c> 에서 원래 자리로 되돌린다. 껐다 켜면 그때 현재 transform 위치를 다시
    /// 읽는다.</para>
    ///
    /// <para><b>마커 좌표를 그대로 쓰지 않는다.</b> 마커는 <b>지면</b> 좌표(y=0)인데 루트는
    /// 캡슐 한가운데라, 그대로 넣으면 캡슐 바닥이 −1m 로 가 모델이 바닥에 파묻힌 채
    /// 시작한다. <see cref="PlayerGroundPlacement"/> 가 그 차이를 흡수한다 — 그쪽 주석에
    /// 왜 컨트롤러가 아니라 배치하는 쪽을 고치는지 적어 두었다.</para>
    /// </summary>
    void MovePlayerToStart(int index)
    {
        if (player == null ||
            playerStarts == null ||
            index < 0 ||
            index >= playerStarts.Length)
        {
            return;
        }

        Transform start = playerStarts[index];
        if (start == null)
            return;

        MovePlayer(start.position, start.rotation);
    }

    /// <summary>
    /// 지면 좌표와 회전을 받아 플레이어 컨트롤러·카메라 상태까지 함께 순간이동시킨다.
    /// </summary>
    void MovePlayer(Vector3 groundPosition, Quaternion rotation)
    {
        if (player == null)
            return;

        CharacterController controller =
            player.GetComponent<CharacterController>();
        bool controllerWasEnabled =
            controller != null && controller.enabled;
        if (controllerWasEnabled)
            controller.enabled = false;

        player.SetPositionAndRotation(
            PlayerGroundPlacement.RootPositionFor(controller, groundPosition),
            rotation);

        if (controllerWasEnabled)
            controller.enabled = true;

        // 카메라도 같이 잡아 준다. 구역 루트가 500m 씩 떨어져 있는데 카메라는 SmoothDamp 로
        // 따라오므로, 놔두면 그 거리를 훑으며 날아가 전환이 "다음 방으로 들어갔다"가 아니라
        // "순간이동됐다"로 읽힌다(실측 510m).
        player.GetComponent<WebGLTestPlayerController>()?.SnapCameraToPlayer();
    }

    [ContextMenu("Activate Stage 1")]
    void ActivateStage1() => ActivateStage(1);

    [ContextMenu("Activate Stage 2")]
    void ActivateStage2() => ActivateStage(2);

    [ContextMenu("Activate Stage 3")]
    void ActivateStage3() => ActivateStage(3);

#if UNITY_EDITOR
    /// <summary>
    /// 에디터 셋업 스크립트가 참조를 채워 넣는 통로. 런타임 코드는 쓰지 않는다.
    /// 같은 값을 다시 대입해도 직렬화 결과가 같으므로 재실행이 diff 를 만들지 않는다
    /// (ASSET_PIPELINE.md 규칙 18 ①).
    /// </summary>
    public void EditorAssign(
        Transform[] roots,
        Transform[] starts,
        Transform playerRoot,
        GameFlowController flowController)
    {
        stageRoots = roots;
        playerStarts = starts;
        player = playerRoot;
        flow = flowController;
    }
#endif
}
