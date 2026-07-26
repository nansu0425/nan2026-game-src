using System;

/// <summary>
/// 한 판(run)의 결과 요약. 결과 화면(<see cref="GameState.Ending"/> ·
/// <see cref="GameState.GameOver"/>)이 기록으로 표시할 값들이다(GAME_DESIGN.md §4-5).
///
/// <para><b>§4-5 가 요구하는 것을 이 구조체가 다 담지는 않는다.</b> 그 절의 기록은
/// 도달 스테이지 · 생존 시간 · <b>처치 수</b>이고 거기에 <b>빌드 요약</b>(획득 증강을
/// 스킬별로 묶어 나열 — 심사 영상에서 이 게임의 특징을 한 컷으로 보여주는 화면)이
/// 붙는다. 그 둘은 여기 없다.</para>
///
/// <para><b>일부러 비워 뒀다.</b> 처치 수는 웨이브·스폰 쪽(트랙 B)이 세고 증강 목록은
/// 증강 적용 파이프라인(트랙 A)이 들고 있다. 흐름 상태 머신은 둘 다 모르므로, 지금
/// 빈 필드를 만들어 두면 <b>아무도 채우지 않는 필드가 결과 화면에 0 으로 표시된다.</b>
/// 결과 화면이 각 소유자에게서 직접 읽고, 이 구조체는 흐름이 실제로 아는 것만
/// 담는다.</para>
/// </summary>
[Serializable]
public readonly struct RunSummary
{
    /// <summary>마지막 스테이지까지 클리어했는가. false 면 도중에 사망한 것이다.</summary>
    public readonly bool Cleared;

    /// <summary>도달한 스테이지 번호(1부터).</summary>
    public readonly int ReachedStage;

    /// <summary>그 판의 전체 스테이지 수.</summary>
    public readonly int StageCount;

    /// <summary>
    /// 판 시작부터 종료까지의 초 — §4-5 의 "생존 시간". 정지된 시간은 빠진다.
    ///
    /// <para>증강 선택은 게임 시간을 정지시키므로(§4-4) 카드를 고민한 시간은 여기
    /// 들어가지 않는다. 한 판 7분이라는 §1-3 의 값과 비교할 때 이 차이를 염두에
    /// 둔다 — 12회 선택에 약 1.5분이 걸린다고 본 것이 §5-3 의 추정이다.</para>
    /// </summary>
    public readonly float ElapsedSeconds;

    public RunSummary(
        bool cleared,
        int reachedStage,
        int stageCount,
        float elapsedSeconds)
    {
        Cleared = cleared;
        ReachedStage = reachedStage;
        StageCount = stageCount;
        ElapsedSeconds = elapsedSeconds;
    }
}
