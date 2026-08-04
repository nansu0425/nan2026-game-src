using UnityEngine;

/// <summary>
/// 적 한 종이 내는 소리 묶음. <see cref="EnemyDefinition"/> 이 이것을 가리킨다 —
/// <b>적 종류를 늘리는 일이 코드 수정이 아니라 에셋 하나 만드는 일</b>이라는 같은
/// 철학이다. 스켈레톤과 책머리 괴물이 같은 소리를 낼 이유가 없고, 반대로 추격형과
/// 돌진형이 같은 셋을 공유하고 싶을 수도 있다.
///
/// <para><b>항목마다 클립이 배열인 이유</b> — 같은 소리를 반복해서 들려주면 적을
/// 때리는 것이 아니라 <b>버튼을 누르는 소리</b>로 들린다. 물량이 기본인 게임이라
/// 특히 피격음에서 두드러진다. 2~3개만 넣어도 <see cref="SfxPlayer"/> 의 피치
/// 흔들림과 합쳐져 반복이 거의 안 들린다. 하나만 넣어도 동작한다.</para>
/// </summary>
[CreateAssetMenu(menuName = "NAN2026/Enemy SFX Set", fileName = "EnemySfx_")]
public sealed class EnemySfxSet : ScriptableObject
{
    /// <summary>
    /// 소리 한 항목 — 클립 후보들과 그 항목의 음량.
    ///
    /// <para><b>음량을 항목마다 두는 것이 핵심이다.</b> 조달한 CC0 클립은 팩마다
    /// 녹음 레벨이 제각각이라, 클립을 꽂는 것만으로는 스윙이 사망음보다 크게 나는
    /// 일이 흔하다. 클립 파일을 다시 만들지 않고 여기서 맞춘다.</para>
    /// </summary>
    [System.Serializable]
    public sealed class Entry
    {
        public AudioClip[] clips;

        [Range(0f, 1f)] public float volume = 1f;

        /// <summary>
        /// 이 항목의 기준 피치. <b>1 보다 낮추면 무거워지고 느려진다.</b>
        ///
        /// <para><b>이것이 WebGL 에서 쓸 수 있는 거의 유일한 톤 손잡이다.</b> Web
        /// 플랫폼의 AudioMixer 는 <b>볼륨만</b> 지원하고 Lowpass·Distortion·Reverb 등
        /// DSP 이펙트와 오디오 필터 컴포넌트는 <b>아예 동작하지 않는다</b>(FMOD 가
        /// 스레드를 요구하는데 WebGL 이 못 쓴다 — 에디터에서는 들리다가 빌드에서만
        /// 사라진다). 그래서 진짜 톤은 클립 파일을 굽는 단계에서 만들고, 여기서는
        /// 플레이 모드로 돌려 보며 무게를 맞추는 <b>거친 조절</b>만 한다.</para>
        ///
        /// <para>⚠ 피치는 <b>양수만</b> 유효하다(WebGL 제약). 그리고 재생 길이가 함께
        /// 변하므로 0.7 아래로 내리면 타격음이 늘어져 <b>때린 순간이 한 점으로
        /// 안 읽힌다</b>.</para>
        /// </summary>
        [Range(0.5f, 1.5f)] public float pitch = 1f;

        /// <summary>
        /// 피치를 ±이 비율만큼 무작위로 흔든다. <b>0 이면 반복이 기계음으로 들린다.</b>
        /// 항목마다 두는 이유는 견딜 수 있는 폭이 다르기 때문이다 — 타격음은 넓게
        /// 흔들어도 자연스럽지만, 발성(사망 신음)은 넓히면 다른 개체가 아니라
        /// <b>같은 개체가 고장 난 것처럼</b> 들린다.
        /// </summary>
        [Range(0f, 0.3f)] public float pitchJitter = 0.08f;

        /// <summary>
        /// 이 항목이 실제로 울릴 확률(0~1). 1 이면 항상.
        ///
        /// <para><b>얹는 층</b>을 위한 것이다 — 피격 신음(<see cref="hitVocal"/>)처럼
        /// 매번 나면 시끄럽고 아예 없으면 밋밋한 소리가 있다. 확률을 낮추면 <b>가끔
        /// 신음하는</b> 그림이 되는데, 이것이 개체가 여럿이라는 인상을 만든다.</para>
        ///
        /// <para>⚠ 물리 타격음처럼 <b>매번 나야 하는 소리는 1 로 둘 것.</b> 타격에
        /// 소리가 빠지면 "안 맞았나?"가 된다.</para>
        /// </summary>
        [Range(0f, 1f)] public float chance = 1f;

        /// <summary>후보 중 하나. 비어 있으면 <c>null</c> — 부르는 쪽이 그냥 넘어간다.</summary>
        public AudioClip Pick()
        {
            if (clips == null || clips.Length == 0)
                return null;

            return clips[Random.Range(0, clips.Length)];
        }
    }

    [Header("발견")]
    [Tooltip("플레이어를 처음 인식해 추격을 시작할 때의 포효. 이미 쫓는 중에는 " +
             "다시 나지 않는다. Vocal 예산이라 여럿이 동시에 깨어나도 한둘만 운다")]
    public Entry aggro = new();

    [Header("피격 · 사망")]
    [Tooltip("살아남은 피격의 물리음(임팩트·갑옷). 매번 난다 — 타격에 소리가 " +
             "빠지면 '안 맞았나?'가 된다. 치명타에서는 나가지 않는다")]
    public Entry hit = new();

    [Tooltip("화염 속성 공격에 맞았을 때 물리 타격음 대신 재생합니다.")]
    public Entry fireHit = new();

    [Tooltip("번개 속성 공격에 맞았을 때 물리 타격음 대신 재생합니다.")]
    public Entry lightningHit = new();

    /// <summary>
    /// 피격 신음. <b><see cref="hit"/> 을 대신하는 것이 아니라 그 위에 얹힌다.</b>
    ///
    /// <para><b>섞어 놓으면 안 되는 이유</b> — 임팩트와 신음을 한 배열에 넣고 무작위로
    /// 하나 고르면, 신음이 걸린 타격에는 <b>물리음이 아예 없다</b>. 매 타격의 "퍽"이
    /// 사라지는 것이라 손맛이 무너진다. 물리음은 항상 깔고, 발성은 그 위에 확률로
    /// 얹는 것이 맞다.</para>
    ///
    /// <para>예산도 다르다 — 이쪽은 <see cref="SfxCategory.Vocal"/> 이라 동시에 둘까지만
    /// 나가고, 물리음은 <see cref="SfxCategory.Impact"/> 라 여섯까지 겹친다.</para>
    /// </summary>
    [Tooltip("피격 신음. hit 위에 확률로 얹힌다(대체가 아니다). Vocal 예산이라 " +
             "동시에 둘까지만 난다")]
    public Entry hitVocal = new();

    [Tooltip("죽는 타격. 피격음 대신 나간다")]
    public Entry death = new();

    [Header("공격")]
    [Tooltip("근접 휘두르기. 타격이 아니라 <b>모션 시작</b>에 나간다 — 맞기 전에 " +
             "들려야 회피할 시간이 생긴다(추격형·돌진형의 쿨다운 중 공격)")]
    public Entry meleeSwing = new();

    [Tooltip("활 준비(사격형). 공격 모션이 시작될 때 — 시위를 당기는 소리. " +
             "발사(bowRelease)보다 먼저 난다")]
    public Entry bowDraw = new();

    [Tooltip("화살 발사(사격형). 화살이 떠나는 순간")]
    public Entry bowRelease = new();

    [Tooltip("화살이 <b>플레이어(대상)</b>에게 명중한 순간. 살점에 박히는 소리")]
    public Entry arrowImpact = new();

    [Tooltip("화살이 <b>벽·지형</b>에 박히는 순간. 살점 소리를 벽에 내면 어색하므로 " +
             "대상 명중(arrowImpact)과 나눈다")]
    public Entry arrowWallImpact = new();

    [Header("돌진 (돌진형)")]
    [Tooltip("예비 동작 시작. <b>장판과 같은 신호다</b> — 화면 밖이나 등 뒤에서 " +
             "시작한 돌진을 알아챌 수 있는 유일한 단서라 특히 중요하다")]
    public Entry chargeWindup = new();

    [Tooltip("돌진 몸통(팔 네 번 휘젓기). 돌진이 시작될 때 한 번 재생 — 네 번은 " +
             "한 클립에 이어붙여 넣는다(코드로 네 번 트리거하지 않는다). 여러 돌진이 " +
             "겹쳐도 동시에 하나만 난다")]
    public Entry chargeSwing = new();

    [Tooltip("돌진이 플레이어에게 적중한 순간")]
    public Entry chargeImpact = new();
}
