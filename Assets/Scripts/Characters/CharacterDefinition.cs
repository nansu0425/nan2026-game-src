using UnityEngine;

/// <summary>
/// Data required to <b>present</b> one playable character on the selection
/// screen. Character-specific animation, combat, and VFX stay on the visual
/// prefab, which <see cref="CharacterVisualLibrary"/> owns.
///
/// <para><b>The visual prefab deliberately is not referenced here.</b> The
/// selection screen lives in the title scene, so everything reachable from this
/// asset is loaded before the title can be shown. Holding the prefab here made
/// the roster drag 690 MB of meshes, clips and textures into the first scene —
/// see <see cref="CharacterVisualLibrary"/> for the split and its measurement.
/// Keep this asset limited to presentation data.</para>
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

    [Header("Loading UI")]
    [Tooltip("캐릭터 선택 뒤 로딩 화면의 '캐릭터 소개' 행에 표시할 문구")]
    [SerializeField, TextArea(2, 4)] string loadingDescription;

    [Header("Availability")]
    [SerializeField] bool implemented;

    [Header("Selection UI")]
    [SerializeField] Sprite selectionPortrait;
    [SerializeField, Range(1, 3)] int attackRating = 2;
    [SerializeField, Range(1, 3)] int mobilityRating = 2;
    [SerializeField, Range(1, 3)] int rangeRating = 2;
    [SerializeField, Range(1, 3)] int controlRating = 2;

    // 전투 HUD 아이콘은 CharacterCombatIcons 에 있다 — 여기 두면 타이틀 씬이
    // 전투에서만 쓰는 스프라이트 21장(43 MB)을 첫 로딩에 지고 간다.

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
    public string LoadingDescription => loadingDescription;
    public Color ThemeColor => themeColor;
    public bool IsImplemented => implemented;
    public Sprite SelectionPortrait => selectionPortrait;
    public int AttackRating => Mathf.Clamp(attackRating, 1, 3);
    public int MobilityRating => Mathf.Clamp(mobilityRating, 1, 3);
    public int RangeRating => Mathf.Clamp(rangeRating, 1, 3);
    public int ControlRating => Mathf.Clamp(controlRating, 1, 3);

    /// <summary>
    /// Can the player pick this card. <b>This no longer proves a prefab
    /// exists</b> — that lives in <see cref="CharacterVisualLibrary"/> and is
    /// checked by <see cref="PlayerCharacterHost.TrySelect(CharacterDefinition)"/>,
    /// which is the only place that can see both halves.
    /// </summary>
    public bool IsSelectable => implemented;
}
