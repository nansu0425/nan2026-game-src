using UnityEngine;

/// <summary>
/// 몽크의 스킬·타격 효과음을 한 에셋에서 조절하기 위한 데이터 묶음.
///
/// <para><b>왜 컴포넌트 필드를 두고 따로 만드는가</b> — 몽크는 소서리스와 달리
/// 소리가 <see cref="MonkStaffCombat"/>·<see cref="MonkTempleBellSkill"/>·
/// <see cref="MonkTargetRushSkill"/>·<see cref="MonkIceSpikeSkill"/> 네 컴포넌트에
/// 흩어져 직렬화돼 있었다. 음량 하나 만지려면 프리팹을 열어 컴포넌트를 찾아다녀야
/// 했고, 그 값이 프리팹에 굳어 있어 <b>어떤 소리가 무슨 값인지 한눈에 비교할 수
/// 없었다</b>.</para>
///
/// <para><b>주입 방식인 이유</b> — 벨 소리는 <see cref="MonkTempleBellTarget"/> 과
/// 소환 VFX 로 <b>클립과 음량이 인자로 전달되는</b> 구조다. 재생 지점을 이 에셋으로
/// 옮기려면 그 하위 배선을 전부 뜯어야 하므로, 대신 각 컴포넌트가 깨어날 때
/// 자기 필드를 이 에셋 값으로 <b>덮어쓰게</b> 했다. 재생 경로는 손대지 않았고
/// 조절 창구만 하나로 모은 것이다.</para>
///
/// <para>⚠ 피치·확률은 아직 없다. 하위 배선이 클립 하나와 음량만 받기 때문이며,
/// 필요해지면 그때 그 경로까지 함께 넓혀야 한다.</para>
/// </summary>
[CreateAssetMenu(menuName = "NAN2026/Monk SFX Set", fileName = "MonkSfx_")]
public sealed class MonkSfxSet : ScriptableObject
{
    /// <summary>클립 하나와 그 항목의 음량. 비어 있으면 컴포넌트 기존 값을 둔다.</summary>
    [System.Serializable]
    public sealed class Entry
    {
        public AudioClip clip;
        [Range(0f, 1f)] public float volume = 1f;

        public bool HasClip => clip != null;
    }

    /// <summary>
    /// 클립 둘이 <b>음량 하나를 공유</b>하는 항목. 컴포넌트가 스윙 음량·타격 음량을
    /// 각각 하나씩만 갖고 있어서, 여기서도 같은 단위로 묶어야 한다 — 항목마다
    /// 음량을 따로 두면 나중 항목이 앞 항목의 값을 조용히 덮어쓴다.
    /// </summary>
    [System.Serializable]
    public sealed class PairEntry
    {
        public AudioClip first;
        public AudioClip second;
        [Range(0f, 1f)] public float volume = 1f;
    }

    [Header("좌클릭 (연타)")]
    [Tooltip("1타·2타 스윙과 공용 음량")]
    public PairEntry primarySwing = new();

    [Tooltip("적중음 A·B 와 공용 음량. 연타는 둘을 번갈아 낸다")]
    public PairEntry primaryImpact = new();

    [Header("우클릭 (돌진)")]
    [Tooltip("돌진 이동음. 적중음은 좌클릭 적중음 둘 중 무작위로 나간다")]
    public Entry rush = new();

    [Header("Q (범종)")]
    public Entry bellStrike = new();

    [Tooltip("번개·얼음 타격음과 공용 음량")]
    public PairEntry bellElementalStrike = new();

    public Entry bellDropImpact = new();

    [Header("E (원소 스킬)")]
    public Entry lightningCast = new();
    public Entry iceCast = new();

    /// <summary>
    /// 항목이 클립을 갖고 있을 때만 대상 클립·음량을 덮어쓴다. 비어 있는 항목은
    /// 컴포넌트에 이미 있던 값을 그대로 둔다 — 에셋을 부분적으로만 채워도 된다.
    /// </summary>
    public static void Apply(Entry entry, ref AudioClip clip, ref float volume)
    {
        if (entry == null || !entry.HasClip)
            return;

        clip = entry.clip;
        volume = Mathf.Clamp01(entry.volume);
    }

    /// <summary>
    /// 두 클립과 공용 음량을 덮어쓴다. 클립이 하나라도 들어 있으면 음량은 함께
    /// 적용된다 — 비어 있는 클립 쪽만 컴포넌트 값을 유지한다.
    /// </summary>
    public static void Apply(
        PairEntry entry,
        ref AudioClip firstClip,
        ref AudioClip secondClip,
        ref float volume)
    {
        if (entry == null)
            return;
        if (entry.first == null && entry.second == null)
            return;

        if (entry.first != null)
            firstClip = entry.first;
        if (entry.second != null)
            secondClip = entry.second;
        volume = Mathf.Clamp01(entry.volume);
    }
}
