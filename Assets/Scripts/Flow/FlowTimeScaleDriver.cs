using UnityEngine;

/// <summary>
/// 증강 선택 동안 게임 시간을 멈춘다. GAME_DESIGN.md §4-4 가 *"게임 시간 정지"* 를
/// 증강 3택 화면의 요건으로 정하고 있다 — 멈추지 않으면 카드를 고르는 사이에도 적이
/// 다가오고 플레이어가 굴러다녀서, 그 선택이 "잠깐 멈춰 서서 하는 판단"이 되지 못한다.
///
/// <para><b>왜 <see cref="GameFlowController"/> 안에 넣지 않는가</b> — 그 클래스는
/// 스스로 *"시간을 재거나 입력을 읽지 않는다"* 를 규약으로 걸어 두고 전이만 담당한다.
/// 시간 정지는 표현 계층의 결정이므로 구독하는 쪽에서 처리하는 편이 그 경계를
/// 지킨다.</para>
///
/// <para><b>꺼질 때 반드시 1 로 되돌린다.</b> <c>Time.timeScale</c> 은 전역 상태라
/// 0 인 채로 남으면 다음 씬·다음 판이 통째로 얼어붙는다.</para>
/// </summary>
public sealed class FlowTimeScaleDriver : MonoBehaviour
{
    [SerializeField] GameFlowController flow;

    void OnEnable()
    {
        if (flow == null)
            flow = GetComponent<GameFlowController>();

        if (flow == null)
            return;

        flow.StateChanged += Apply;
        Apply(flow.State);
    }

    void OnDisable()
    {
        if (flow != null)
            flow.StateChanged -= Apply;

        Time.timeScale = 1f;
    }

    void Apply(GameState state)
    {
        Time.timeScale = state == GameState.AugmentPick ? 0f : 1f;
    }

#if UNITY_EDITOR
    /// <summary>에디터 셋업 스크립트가 참조를 채워 넣는 통로.</summary>
    public void EditorAssign(GameFlowController flowController)
    {
        flow = flowController;
    }
#endif
}
