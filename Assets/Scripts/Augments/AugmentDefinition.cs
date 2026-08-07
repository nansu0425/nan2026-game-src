using System;
using UnityEngine;

public enum AugmentCategory
{
    Vitality,
    Damage,
    Agility,
    SkillCooldown,
    QSkill,
    ESkill,
}

public enum AugmentScope
{
    Common,
    Character,
}

public enum AugmentTargetSkill
{
    None,
    Q,
    E,
}

public enum AugmentEffectType
{
    MaximumHealthPercent,
    DamagePercent,
    AttackSpeedPercent,
    MoveSpeedPercent,
    SkillCooldownPercent,
    QStunRadiusPercent,
    QStunDurationPercent,
    EWaveStage,
    MonkDamageResonanceStage,
    MonkRushRechargeStage,
    MonkQRangeStage,
    MonkERangeStage,
}

public enum AugmentOperation
{
    AddBasePercent,
    AddInteger,
}

[Serializable]
public sealed class AugmentEffect
{
    [SerializeField] AugmentEffectType effectType;
    [SerializeField] AugmentOperation operation;
    [SerializeField] float value;

    public AugmentEffectType EffectType => effectType;
    public AugmentOperation Operation => operation;
    public float Value => value;
}

[CreateAssetMenu(
    menuName = "NAN2026/Augments/Augment Definition",
    fileName = "Augment_")]
public sealed class AugmentDefinition : ScriptableObject
{
    [Header("Identity")]
    [SerializeField] string id;
    [SerializeField] string displayName = "Augment";
    [SerializeField, TextArea(2, 4)] string description;
    [SerializeField] Sprite icon;

    [Header("Pool")]
    [SerializeField] AugmentCategory category;
    [SerializeField] AugmentScope scope;
    [SerializeField] CharacterDefinition ownerCharacter;
    [SerializeField] AugmentTargetSkill targetSkill;
    [SerializeField, Min(1)] int maxStack = 5;

    [Header("Effects per stack")]
    [SerializeField] AugmentEffect[] effects = Array.Empty<AugmentEffect>();

    public string Id => string.IsNullOrWhiteSpace(id) ? name : id;
    public string DisplayName =>
        string.IsNullOrWhiteSpace(displayName) ? name : displayName;
    public string Description => description;
    public Sprite Icon => icon;
    public AugmentCategory Category => category;
    public AugmentScope Scope => scope;
    public CharacterDefinition OwnerCharacter => ownerCharacter;
    public AugmentTargetSkill TargetSkill => targetSkill;
    public int MaxStack => Mathf.Max(1, maxStack);
    public AugmentEffect[] Effects => effects;

    public bool IsAvailableFor(CharacterDefinition character)
    {
        return scope == AugmentScope.Common ||
               (character != null && ownerCharacter == character);
    }

    public Color CategoryColor => category switch
    {
        AugmentCategory.Vitality => new Color(0.24f, 0.72f, 0.38f, 1f),
        AugmentCategory.Damage => new Color(0.86f, 0.18f, 0.16f, 1f),
        AugmentCategory.Agility => new Color(0.92f, 0.72f, 0.18f, 1f),
        AugmentCategory.SkillCooldown => new Color(0.20f, 0.50f, 0.92f, 1f),
        AugmentCategory.QSkill => new Color(0.62f, 0.28f, 0.86f, 1f),
        AugmentCategory.ESkill => new Color(0.95f, 0.62f, 0.12f, 1f),
        _ => Color.white,
    };

    public string CategoryLabel => category switch
    {
        AugmentCategory.Vitality => "체력",
        AugmentCategory.Damage => "피해",
        AugmentCategory.Agility => "민첩",
        AugmentCategory.SkillCooldown => "재사용 대기시간",
        AugmentCategory.QSkill => "Q 스킬 강화",
        AugmentCategory.ESkill => "E 스킬 강화",
        _ => category.ToString().ToUpperInvariant(),
    };

    public string Emblem => category switch
    {
        AugmentCategory.Vitality => "HP",
        AugmentCategory.Damage => "DMG",
        AugmentCategory.Agility => "AGI",
        AugmentCategory.SkillCooldown => "CDR",
        AugmentCategory.QSkill => "Q",
        AugmentCategory.ESkill => "E",
        _ => "+",
    };
}
