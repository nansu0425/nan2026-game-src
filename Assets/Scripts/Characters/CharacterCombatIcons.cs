using System;
using UnityEngine;

/// <summary>
/// Per-character HUD artwork: the action-bar and augment icons the combat HUD
/// and the run result screen draw.
///
/// <para><b>Split out of <see cref="CharacterDefinition"/> for the same reason
/// as <see cref="CharacterVisualLibrary"/>.</b> The definition is reachable from
/// the title scene through <see cref="CharacterRoster"/>, so every sprite on it
/// is deserialized and uploaded before the title can be drawn. These 21 icons
/// measured 43 MB of source PNGs — more than everything else the title scene
/// touched put together, and not one of them is drawn until a run starts.</para>
///
/// <para>Only battle-side components reference this asset.</para>
/// </summary>
[CreateAssetMenu(
    menuName = "NAN2026/Characters/Character Combat Icons",
    fileName = "CharacterCombatIcons")]
public sealed class CharacterCombatIcons : ScriptableObject
{
    [Serializable]
    public struct Entry
    {
        [SerializeField] PlayerCharacterId id;
        [SerializeField] Sprite lightAttack;
        [SerializeField] Sprite heavyAttack;
        [SerializeField] Sprite qSkill;
        [SerializeField] Sprite eSkill;
        [Tooltip("몽크의 얼음 원소 E. 없으면 eSkill 을 그대로 쓴다")]
        [SerializeField] Sprite iceESkill;
        [SerializeField] Sprite damageAugment;
        [SerializeField] Sprite agilityAugment;

        public PlayerCharacterId Id => id;
        public Sprite LightAttack => lightAttack;
        public Sprite HeavyAttack => heavyAttack;
        public Sprite QSkill => qSkill;
        public Sprite ESkill => eSkill;
        public Sprite IceESkill => iceESkill;
        public Sprite DamageAugment => damageAugment;
        public Sprite AgilityAugment => agilityAugment;
    }

    [SerializeField] Entry[] entries = Array.Empty<Entry>();

    public int Count => entries?.Length ?? 0;

    public Entry GetAt(int index)
    {
        return entries != null && index >= 0 && index < entries.Length
            ? entries[index]
            : default;
    }

    /// <summary>
    /// 등록되지 않은 캐릭터면 빈 묶음을 돌려준다. 그리는 쪽이 스프라이트 null 을
    /// 이미 자리표시 텍스트로 처리하므로 예외로 만들 이유가 없다.
    /// </summary>
    public Entry Get(PlayerCharacterId id)
    {
        if (entries != null)
        {
            for (int index = 0; index < entries.Length; index++)
            {
                if (entries[index].Id == id)
                    return entries[index];
            }
        }

        return default;
    }

    public bool Has(PlayerCharacterId id)
    {
        if (entries == null)
            return false;

        for (int index = 0; index < entries.Length; index++)
        {
            if (entries[index].Id == id)
                return true;
        }

        return false;
    }
}
