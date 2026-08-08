using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 전투 씬이 <b>단독으로 올라왔을 때</b> 판을 시작시키고, 결과 화면에서 타이틀로 돌아갈 때
/// 타이틀 씬을 다시 올린다.
///
/// <para><b>왜 필요해졌나</b> — 전에는 타이틀·캐릭터 선택이 이 씬 안에 있어서
/// <see cref="TitleScreen"/> 의 "게임 시작" 버튼이 <see cref="GameFlowController.StartGame"/>
/// 을 불러 주었다. 그 두 화면이 타이틀 씬으로 빠져나가면서 그 호출을 할 사람이 이 씬에
/// 없어졌다. 흐름을 바꾸는 것이 아니라 <b>없어진 호출자를 대신</b> 하는 것이 이 클래스다 —
/// <see cref="GameFlowController"/> 는 그대로 두고(§12-2 가 D1 로 굳힌 인터페이스다)
/// 밖에서 부른다.</para>
///
/// <para><b>Awake 가 아니라 Start 인 이유</b> — 상태를 <see cref="GameState.Battle"/> 로
/// 옮기는 순간 <see cref="GameFlowController.StateChanged"/> 가 발행되는데, 그것을 구독하는
/// 화면들(<see cref="RunResultScreen"/> 등)은 <c>OnEnable</c> 에서 구독한다. 모든
/// <c>OnEnable</c> 은 어떤 <c>Start</c> 보다 먼저 도므로, Start 에서 시작하면 첫 발행을
/// 놓치는 구독자가 없다.</para>
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-700)]
public sealed class BattleSceneBootstrap : MonoBehaviour
{
    [SerializeField] GameFlowController flow;
    [SerializeField] string titleSceneName = "TitleSceneNanSu";
    [SerializeField] AudioClip uiHoverClip;
    [SerializeField] AudioClip uiClickClip;

    [Header("Shader warm-up")]
    [Tooltip("전투 셰이더 variant 컬렉션. 이 직렬화 참조가 SVC 를 빌드에 싣고" +
        "(stripping 방지) 전투 씬 로드와 함께 메모리로 올린다 — Preloaded Shaders" +
        " 목록에서 뺀 SVC 는 빌드에서 다른 어떤 경로로도 잡을 수 없다(WEB_BUILD.md).")]
    [SerializeField] ShaderVariantCollection battleShaderVariants;

    bool subscribed;
    bool returningToTitle;

    /// <summary>전투 씬과 함께 올라온 셰이더 variant 컬렉션. 없으면 null.</summary>
    public ShaderVariantCollection BattleShaderVariants => battleShaderVariants;

    void Start()
    {
        UiHoverSfx.Configure(uiHoverClip, uiClickClip);
        StartCoroutine(FinishShaderWarmup());

        if (flow == null)
            flow = FindFirstObjectByType<GameFlowController>();

        if (flow == null)
        {
            Debug.LogError(
                "[BattleSceneBootstrap] GameFlowController 를 찾지 못해 판을 " +
                "시작하지 못했습니다.",
                this);
            return;
        }

        BattlePauseMenu pauseMenu = GetComponent<BattlePauseMenu>();
        if (pauseMenu == null)
            pauseMenu = gameObject.AddComponent<BattlePauseMenu>();
        pauseMenu.Configure(flow, titleSceneName, gameObject.scene.name);

        flow.StateChanged += OnStateChanged;
        subscribed = true;

        if (flow.State == GameState.Title)
            flow.StartGame();
    }

    void OnDestroy()
    {
        if (subscribed && flow != null)
            flow.StateChanged -= OnStateChanged;
    }

    /// <summary>
    /// 정상 경로에서는 아무것도 하지 않는다 — <see cref="BattleSceneLoader"/> 가
    /// 활성화 전에 다 데워 두므로 첫 검사에서 곧바로 끝난다. 로더가 타임아웃으로
    /// 조기 진입한 드문 경우에만, 남은 variant 를 전투 중에 한 개씩 마저 데워
    /// 첫 사용 히칭을 줄인다.
    /// </summary>
    IEnumerator FinishShaderWarmup()
    {
        if (battleShaderVariants == null ||
            battleShaderVariants.isWarmedUp)
        {
            yield break;
        }

        while (!battleShaderVariants.WarmUpProgressively(1))
            yield return null;
    }

    void OnStateChanged(GameState state)
    {
        // 결과 화면의 "타이틀로". 재시작(Restart)은 Title 을 거치지 않으므로
        // 여기 걸리지 않는다 — 판 안의 재시작은 씬을 다시 올리지 않는다(§8-2).
        if (state != GameState.Title || returningToTitle)
            return;

        returningToTitle = true;

        // 다음 판은 반드시 선택 화면을 거친다.
        RunSetup.Clear();

        // 증강 선택에서 0 으로 내려간 값이 남은 채 씬을 갈면 타이틀이 얼어붙는다.
        Time.timeScale = 1f;

        SceneManager.LoadSceneAsync(titleSceneName, LoadSceneMode.Single);
    }

#if UNITY_EDITOR
    /// <summary>에디터 셋업 스크립트가 참조를 채워 넣는 통로.</summary>
    public void EditorAssign(
        GameFlowController flowController,
        string titleScene,
        ShaderVariantCollection shaderVariants)
    {
        flow = flowController;
        titleSceneName = titleScene;
        battleShaderVariants = shaderVariants;
    }
#endif
}
