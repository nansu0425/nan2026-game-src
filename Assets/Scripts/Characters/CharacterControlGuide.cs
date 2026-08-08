/// <summary>
/// 로딩 화면이 보여 주는 <b>조작법 안내 문구</b>. 공통 조작 한 벌과 캐릭터별 스킬 네 줄이다.
///
/// <para><b>에셋이 아니라 코드로 둔 이유.</b> 이 문구는 타이틀 씬에 사는 로딩 화면이 읽는다.
/// <see cref="CharacterDefinition"/> 에 필드를 늘리면 캐릭터 에셋 네 개가 씬 merge 충돌 면에
/// 올라오고 값을 고칠 때마다 Unity 를 거쳐야 한다. 문자열뿐이라 어느 쪽이든 첫 로딩에 실리는
/// 양은 같으므로, 고치기 쉬운 쪽을 골랐다 — 지형 좌표를 <c>BattleStageLayouts</c> 에 두는
/// 것과 같은 이유다.</para>
///
/// <para><b>스킬 아이콘은 여기 두지 않는다.</b> 아이콘은 <see cref="CharacterCombatIcons"/>
/// 가 가지며 전투 씬만 참조한다. 이 클래스가 아이콘을 들면 43 MB 가 타이틀 첫 로딩으로
/// 돌아온다. 로딩 화면은 전투 씬이 올라온 뒤 그 에셋을 <b>런타임에 찾아</b> 쓴다.</para>
///
/// <para><b>문구는 문서가 아니라 구현을 따른다.</b> <c>CHARACTER_CLASSES.md</c> 는 기획안이라
/// 아직 구현과 갈리는 곳이 있다. 갈리는 지점은 각 항목 주석에 적어 둔다.</para>
/// </summary>
public static class CharacterControlGuide
{
    /// <summary>한 줄 앞에 그릴 그림.</summary>
    public enum Glyph
    {
        /// <summary>정사각 키캡. <see cref="Entry.Keys"/> 의 글자를 얹는다.</summary>
        Key,
        /// <summary>가로로 넓은 키캡. <c>Shift</c>·<c>Space</c> 처럼 글자가 긴 키에 쓴다.</summary>
        WideKey,
        MouseLeft,
        MouseRight,
    }

    /// <summary>
    /// 안내 한 줄. 공통 조작과 스킬이 같은 모양을 쓰는 이유는 두 패널을 같은 코드로 그려
    /// 줄 높이와 아이콘 자리가 저절로 맞기 때문이다.
    /// </summary>
    public readonly struct Entry
    {
        /// <summary>키캡에 얹을 글자들. 마우스 줄이면 비어 있다.</summary>
        public readonly string[] Keys;

        /// <summary>줄 앞에 그릴 그림.</summary>
        public readonly Glyph Icon;

        /// <summary>굵게 그리는 윗줄. 공통 조작은 동작 이름, 스킬은 스킬 이름이다.</summary>
        public readonly string Title;

        /// <summary>흐리게 그리는 아랫줄. 없으면 <c>null</c>.</summary>
        public readonly string Detail;

        public Entry(Glyph icon, string[] keys, string title, string detail)
        {
            Icon = icon;
            Keys = keys;
            Title = title;
            Detail = detail;
        }

        public static Entry Key(string key, string title, string detail = null)
        {
            return new Entry(Glyph.Key, new[] { key }, title, detail);
        }

        public static Entry Keys4(string[] keys, string title, string detail = null)
        {
            return new Entry(Glyph.Key, keys, title, detail);
        }

        public static Entry Wide(string key, string title, string detail = null)
        {
            return new Entry(Glyph.WideKey, new[] { key }, title, detail);
        }

        public static Entry Left(string title, string detail)
        {
            return new Entry(Glyph.MouseLeft, EmptyKeys, title, detail);
        }

        public static Entry Right(string title, string detail)
        {
            return new Entry(Glyph.MouseRight, EmptyKeys, title, detail);
        }
    }

    static readonly string[] EmptyKeys = new string[0];

    /// <summary>
    /// 직업과 무관한 조작. 키는 전부 구현에서 확인한 값이다 —
    /// 이동·달리기·구르기는 <c>WebGLTestPlayerController</c>, 획득은
    /// <c>TempStageTrigger</c>·<c>HealthPotionPickup</c> 의 <c>interactKey</c>,
    /// 물약은 <c>PlayerHealthPotionInventory</c> 의 <c>useKey</c> 다.
    /// </summary>
    public static readonly Entry[] Common =
    {
        Entry.Keys4(new[] { "W", "A", "S", "D" }, "이동"),
        Entry.Wide("Shift", "달리기"),
        Entry.Wide("Space", "구르기", "무적으로 굴러 공격을 피한다"),
        Entry.Key("F", "획득", "전리품과 회복 물약을 줍는다"),
        Entry.Key("1", "회복 물약", "가진 물약을 마신다"),
    };

    /// <summary>
    /// 캐릭터의 스킬 네 줄. 등록되지 않은 캐릭터면 <c>null</c> 을 돌려주고, 그리는 쪽이
    /// 스킬 패널을 비운다 — 고를 수 없는 캐릭터(레인저)까지 문구를 지어내지 않는다.
    /// </summary>
    public static Entry[] For(PlayerCharacterId id)
    {
        switch (id)
        {
            case PlayerCharacterId.Warrior: return Warrior;
            case PlayerCharacterId.Sorceress: return Sorceress;
            case PlayerCharacterId.Monk: return Monk;
            default: return null;
        }
    }

    // 기사. Q 는 문서상 "10초 자기 강화 + 기절" 이지만 구현(DarkKnightRoarCombat)은
    // 짧은 기절만 준다 — 강화 수치가 아직 정해지지 않았다. 문구는 구현을 따른다.
    static readonly Entry[] Warrior =
    {
        Entry.Left("연속 베기", "검을 두 번 휘둘러 앞을 벤다"),
        Entry.Right("혈검 참격", "붉은 검기를 모아 넓게 벤다"),
        Entry.Key("Q", "핏빛 포효", "포효로 주변 적을 짧게 기절시키고 붉은 번개의 기운을 두른다 붉은 번개는 데미지를 증가시킨다"),
        Entry.Key("E", "대지 분쇄", "지면을 내려찍어 충격파를 퍼뜨린다"),
    };

    static readonly Entry[] Sorceress =
    {
        Entry.Left("파이어볼", "마우스 방향으로 파이어볼을 쏜다. 피격당한 적은 피해를 입고 화상상태가 된다"),
        Entry.Right("체인 라이트닝", "번개를 발사하여 적에게 피해를 입히고 주변 적에게 옮겨 피해를 준다"),
        Entry.Key("Q", "프로스트 노바", "주변에 냉기를 퍼트려 적에게 피해를 입히고 얼린다"),
        Entry.Key("E", "메테오", "지정한 자리에 운석을 떨어뜨려 피해를 입히고 불바다로 만든다"),
    };

    // 수도승. 우클릭 순보가 원소를 번개↔얼음으로 번갈아 바꾸고(MonkElementSelection),
    // Q 와 E 가 현재 원소에 따라 추가 효과를 낸다.
    static readonly Entry[] Monk =
    {
        Entry.Left("연환봉", "봉으로 빠르게 2타 공격한다"),
        Entry.Right("순보", "지정한 곳으로 빠르게 이동하고 번개 혹은 얼음 속성을 두른다"),
        Entry.Key("Q", "폭풍의 종", "종을 소환하고 수도승이 종을 때려 공격할 수 있다\n수도승의 공격 속성에 따라 추가 타격 효과를 준다"),
        Entry.Key("E", "참격파", "수도승의 공격 속성에 따라 참격파를 발산한다"),
    };
}
