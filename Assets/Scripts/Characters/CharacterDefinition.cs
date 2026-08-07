using UnityEngine;

/// <summary>
/// Data required to present and instantiate one playable character.
/// Character-specific animation, combat, and VFX stay on the visual prefab.
/// </summary>
[CreateAssetMenu(
    menuName = "NAN2026/Characters/Character Definition",
    fileName = "Character_")]
public sealed class CharacterDefinition : ScriptableObject
{
    [Header("Identity")]
    [SerializeField] PlayerCharacterId id;
    [SerializeField] string displayName = "Character";
    [SerializeField] string archetypeLabel = "직업";
    [SerializeField, TextArea(2, 4)] string description;
    [SerializeField] Color themeColor = Color.white;

    [Header("Availability")]
    [SerializeField] bool implemented;

    [Header("Visual")]
    [SerializeField] GameObject visualPrefab;
    [SerializeField] Vector3 visualLocalPosition;
    [SerializeField] Vector3 visualLocalEulerAngles;
    [SerializeField] Vector3 visualLocalScale = Vector3.one;

    [Header("Selection UI")]
    [SerializeField] Sprite selectionPortrait;
    [SerializeField, Range(1, 3)] int attackRating = 2;
    [SerializeField, Range(1, 3)] int mobilityRating = 2;
    [SerializeField, Range(1, 3)] int rangeRating = 2;
    [SerializeField, Range(1, 3)] int controlRating = 2;

    [Header("Combat UI")]
    [SerializeField] Sprite lightAttackIcon;
    [SerializeField] Sprite heavyAttackIcon;
    [SerializeField] Sprite qSkillIcon;
    [SerializeField] Sprite eSkillIcon;
    [SerializeField] Sprite iceESkillIcon;
    [SerializeField] Sprite damageAugmentIcon;
    [SerializeField] Sprite agilityAugmentIcon;

    public PlayerCharacterId Id => id;
    public string DisplayName =>
        string.IsNullOrWhiteSpace(displayName)
            ? id.ToString()
            : displayName;
    public string ArchetypeLabel =>
        string.IsNullOrWhiteSpace(archetypeLabel)
            ? "직업"
            : archetypeLabel;
    public string Description => description;
    public Color ThemeColor => themeColor;
    public bool IsImplemented => implemented;
    public GameObject VisualPrefab => visualPrefab;
    public Vector3 VisualLocalPosition => visualLocalPosition;
    public Quaternion VisualLocalRotation =>
        Quaternion.Euler(visualLocalEulerAngles);
    public Vector3 VisualLocalScale =>
        visualLocalScale.sqrMagnitude > 0.0001f
            ? visualLocalScale
            : Vector3.one;
    public Sprite SelectionPortrait => selectionPortrait;
    public int AttackRating => Mathf.Clamp(attackRating, 1, 3);
    public int MobilityRating => Mathf.Clamp(mobilityRating, 1, 3);
    public int RangeRating => Mathf.Clamp(rangeRating, 1, 3);
    public int ControlRating => Mathf.Clamp(controlRating, 1, 3);
    public Sprite LightAttackIcon => lightAttackIcon;
    public Sprite HeavyAttackIcon => heavyAttackIcon;
    public Sprite QSkillIcon => qSkillIcon;
    public Sprite ESkillIcon => eSkillIcon;
    public Sprite IceESkillIcon => iceESkillIcon;
    public Sprite DamageAugmentIcon => damageAugmentIcon;
    public Sprite AgilityAugmentIcon => agilityAugmentIcon;
    public bool IsSelectable => implemented && visualPrefab != null;
}
