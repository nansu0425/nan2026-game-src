using System;
using UnityEngine;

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

        CharacterController controller =
            player.GetComponent<CharacterController>();
        bool controllerWasEnabled =
            controller != null && controller.enabled;
        if (controllerWasEnabled)
            controller.enabled = false;

        player.SetPositionAndRotation(
            PlayerGroundPlacement.RootPositionFor(controller, start.position),
            start.rotation);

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
