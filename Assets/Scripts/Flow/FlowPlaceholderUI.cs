using UnityEngine;

/// <summary>
/// <see cref="GameFlowController"/> 의 흐름을 눈으로 확인하기 위한 <b>임시 UI</b>.
/// 현재 단계를 글자로 보여주고, 다음 단계로 넘어가는 버튼을 아래에 깐다.
///
/// <para><b>버릴 코드다.</b> 실제 UI(타이틀·HUD·증강 카드·결과)는 uGUI 로 따로 만든다
/// (GAME_DESIGN.md §12-1 트랙 C). 이 파일은 그때 통째로 지운다.</para>
///
/// <para><b>왜 uGUI 가 아니라 IMGUI(OnGUI) 인가</b> — 캔버스·EventSystem·프리팹 없이
/// 컴포넌트 하나로 끝나기 때문이다. 씬이나 prefab 파일을 만들지 않으므로 규칙 5(1인
/// 1파일 소유, ASSET_PIPELINE.md §2-3)와 부딪히지 않고, 나중에 지울 때도 이 파일만
/// 지우면 된다. 같은 이유로 <c>WebGLTestPlayerController</c> 의 디버그 HUD 도 OnGUI 를
/// 쓰고 있다.</para>
///
/// <para><b>표시는 영문이다.</b> Unity 내장 GUI 폰트에 한글 글리프가 없어 한글을
/// 그리면 깨진다. 실제 UI 는 uGUI + 한글 폰트로 만들 것이므로 임시 화면에서만
/// 영문을 쓴다.</para>
///
/// <para><b>버튼이 곧 게임플레이 자리다.</b> 지금은 "적을 다 죽였다"·"죽었다"·"전리품을
/// 주웠다"를 판정할 것이 없으므로 버튼이 그 자리를 대신한다. 전투가 붙으면 판정한 쪽이
/// 같은 메서드를 부르면 되고 이 파일은 사라진다.</para>
///
/// <para><b>사용법</b>: 아무 씬에나 빈 GameObject 를 만들고 이 컴포넌트를 붙인다.
/// <see cref="GameFlowController"/> 는 자동으로 함께 추가된다.</para>
/// </summary>
[RequireComponent(typeof(GameFlowController))]
public sealed class FlowPlaceholderUI : MonoBehaviour
{
    const float PanelWidth = 520f;
    const float ButtonHeight = 44f;
    const float ButtonSpacing = 10f;
    const float HeaderHeight = 120f;
    const float PanelPadding = 24f;

    /// <summary>
    /// 전투 중에도 패널을 띄울지. <b>기본값은 켬</b>이라 지형도 전리품도 없는 흐름 전용
    /// 씬에서는 지금까지처럼 버튼으로 진행할 수 있다.
    ///
    /// <para>지형과 캐릭터가 있는 씬에서는 꺼야 한다 — 화면 한가운데 패널이 전투를 계속
    /// 가리고, 무엇보다 그 씬에서는 <b>필드의 전리품을 밟는 것이 곧 증강 선택</b>이라
    /// 버튼이 그 역할을 대신할 필요가 없다(GAME_DESIGN.md §5-1). 전투가 아닌 상태
    /// (타이틀·증강 선택·엔딩·게임 오버)는 원래 화면 중앙 모달이 맞으므로 이 값과 무관하게
    /// 그대로 뜬다.</para>
    /// </summary>
    [SerializeField] bool showBattleButtons = true;

    GameFlowController flow;
    GUIStyle titleStyle;
    GUIStyle captionStyle;
    GUIStyle buttonStyle;
    Rect buttonCursor;

    /// <summary>
    /// 지금 이 프레임에 패널을 그리는가. 자동 검증이 "전투 중에 화면을 가리는가"를
    /// 실제로 그려 보지 않고 확인할 수 있게 열어 둔다.
    /// </summary>
    public bool ShowsPanel
    {
        get
        {
            GameFlowController current = flow != null
                ? flow
                : GetComponent<GameFlowController>();
            TitleScreen titleScreen =
                FindFirstObjectByType<TitleScreen>(FindObjectsInactive.Include);
            if (titleScreen != null && titleScreen.IsVisible)
                return false;
            CharacterSelectionScreen characterSelection =
                FindFirstObjectByType<CharacterSelectionScreen>(
                    FindObjectsInactive.Include);
            if (characterSelection != null && characterSelection.IsVisible)
                return false;
            return showBattleButtons ||
                   current == null ||
                   current.State != GameState.Battle;
        }
    }

    void Awake()
    {
        flow = GetComponent<GameFlowController>();
    }

    void OnGUI()
    {
        if (!ShowsPanel)
            return;

        EnsureStyles();

        float panelHeight =
            HeaderHeight +
            GetButtonCount() * (ButtonHeight + ButtonSpacing) +
            PanelPadding;
        Rect panel = new(
            (Screen.width - PanelWidth) * 0.5f,
            (Screen.height - panelHeight) * 0.5f,
            PanelWidth,
            panelHeight);

        Color previousColor = GUI.color;
        GUI.color = new Color(0.03f, 0.05f, 0.08f, 0.9f);
        GUI.Box(panel, GUIContent.none);
        GUI.color = previousColor;

        GUI.Label(
            new Rect(panel.x + PanelPadding, panel.y + 22f, panel.width - 48f, 40f),
            GetHeadline(),
            titleStyle);
        GUI.Label(
            new Rect(panel.x + PanelPadding, panel.y + 66f, panel.width - 48f, 44f),
            GetCaption(),
            captionStyle);

        buttonCursor = new Rect(
            panel.x + PanelPadding,
            panel.y + HeaderHeight,
            panel.width - 48f,
            ButtonHeight);

        DrawButtons();
    }

    void DrawButtons()
    {
        switch (flow.State)
        {
            case GameState.Title:
                if (Button("시작"))
                    flow.StartGame();
                break;

            case GameState.Battle:
                if (Button("전리품 획득"))
                    flow.PickUpLoot();
                if (Button("스테이지 클리어"))
                    flow.ClearStage();
                if (Button("사망  (게임 오버)"))
                    flow.FailRun();
                break;

            case GameState.AugmentPick:
                if (Button("증강 선택"))
                    flow.ConfirmAugment();
                break;

            case GameState.Ending:
            case GameState.GameOver:
                if (Button("다시 시작"))
                    flow.Restart();
                if (Button("타이틀로 돌아가기"))
                    flow.ReturnToTitle();
                break;
        }
    }

    /// <summary>패널 높이를 정하기 위해 이 상태의 버튼 수를 미리 센다.</summary>
    int GetButtonCount()
    {
        return flow.State switch
        {
            GameState.Title => 1,
            GameState.Battle => 3,
            GameState.AugmentPick => 1,
            GameState.Ending or GameState.GameOver => 2,
            _ => 1
        };
    }

    /// <summary>결과 화면의 헤더는 §4-5 가 정한 문구를 그대로 쓴다.</summary>
    string GetHeadline()
    {
        return flow.State switch
        {
            GameState.Title => "타이틀",
            GameState.Battle => $"스테이지 {flow.CurrentStage}",
            GameState.AugmentPick => "증강 선택",
            GameState.Ending => "클리어!",
            GameState.GameOver => "게임 오버",
            _ => flow.State.ToString()
        };
    }

    string GetCaption()
    {
        switch (flow.State)
        {
            case GameState.Battle:
                return $"전체 {flow.StageCount}개 중 {flow.CurrentStage} 스테이지";

            case GameState.AugmentPick:
                return
                    flow.PendingAugmentReason ==
                    GameFlowController.AugmentPickReason.StageClearReward
                        ? $"{flow.CurrentStage} 스테이지 클리어 보상 " +
                          $"- 다음: {flow.CurrentStage + 1} 스테이지"
                        : $"전리품 획득 - {flow.CurrentStage} 스테이지로 복귀";

            case GameState.Ending:
            case GameState.GameOver:
                RunSummary summary = flow.Summary;
                return
                    $"도달 스테이지 {summary.ReachedStage}/{summary.StageCount}   " +
                    $"생존 시간 {summary.ElapsedSeconds:0.0}초";

            default:
                return "게임 흐름 확인용 임시 화면";
        }
    }

    bool Button(string label)
    {
        bool pressed = GUI.Button(buttonCursor, label, buttonStyle);
        buttonCursor.y += ButtonHeight + ButtonSpacing;
        return pressed;
    }

    void EnsureStyles()
    {
        if (titleStyle != null)
            return;

        titleStyle = new GUIStyle(GUI.skin.label)
        {
            font = RuntimeUiFont.Get(),
            fontSize = 26,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter
        };
        titleStyle.normal.textColor = new Color(0.45f, 0.82f, 1f);

        captionStyle = new GUIStyle(GUI.skin.label)
        {
            font = RuntimeUiFont.Get(),
            fontSize = 14,
            alignment = TextAnchor.MiddleCenter
        };
        captionStyle.normal.textColor = new Color(0.8f, 0.85f, 0.9f);

        buttonStyle = new GUIStyle(GUI.skin.button)
        {
            font = RuntimeUiFont.Get(),
            fontSize = 16
        };
    }
}
