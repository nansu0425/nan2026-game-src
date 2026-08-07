/// <summary>
/// 타이틀 씬에서 고른 캐릭터를 <b>전투 씬으로 나르는</b> 한 칸짜리 보관소.
///
/// <para><b>왜 static 인가</b> — 캐릭터 선택 화면은 타이틀 씬에 있고, 전투 씬으로
/// 넘어갈 때 <see cref="UnityEngine.SceneManagement.LoadSceneMode.Single"/> 로
/// 갈아끼우므로 선택 화면 오브젝트는 그 순간 파괴된다. 값 하나를 넘기려고
/// <c>DontDestroyOnLoad</c> 오브젝트를 만들면 그 오브젝트가 씬 밖에 살아남아
/// 씬 기준 검증과 git 양쪽에서 빠져나간다(전에 play mode 임시 오브젝트로 같은 일을
/// 겪었다). 값 하나면 static 이 그 문제를 아예 만들지 않는다.</para>
///
/// <para><b>판이 끝나면 지운다.</b> 결과 화면에서 타이틀로 돌아갈 때
/// <see cref="Clear"/> 를 부르므로, 다음 판은 반드시 선택 화면을 거친다.</para>
/// </summary>
public static class RunSetup
{
    /// <summary>타이틀에서 캐릭터를 고른 상태인가. 전투 씬을 에디터에서 직접 열면 false 다.</summary>
    public static bool HasSelection { get; private set; }

    /// <summary>고른 캐릭터. <see cref="HasSelection"/> 이 false 면 의미가 없다.</summary>
    public static PlayerCharacterId SelectedCharacter { get; private set; }

    public static void Select(PlayerCharacterId id)
    {
        SelectedCharacter = id;
        HasSelection = true;
    }

    public static void Clear()
    {
        SelectedCharacter = default;
        HasSelection = false;
    }
}
