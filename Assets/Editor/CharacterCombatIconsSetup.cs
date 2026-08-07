using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// <see cref="CharacterCombatIcons"/> 에셋을 경로 규약에서 만들어 낸다.
///
/// <para>이 값들은 원래 <see cref="CharacterDefinition"/> 에 손으로 붙어 있었다. 옮긴
/// 이유는 첫 로딩이다 — 정의는 타이틀 씬의 캐릭터 선택 UI 가 참조하므로, 전투에서만
/// 쓰는 아이콘 21장(원본 PNG 합계 43 MB)이 타이틀이 뜨기도 전에 올라왔다.</para>
///
/// <para>파일 배치가 규약을 따르므로(캐릭터 폴더 + 고정 파일명) 표를 코드로 두고
/// 매번 같은 결과를 만든다 — 씬·에셋을 데이터에서 생성하는 저장소 방식 그대로다.</para>
/// </summary>
public static class CharacterCombatIconsSetup
{
    public const string AssetPath =
        "Assets/Characters/Definitions/CharacterCombatIcons.asset";

    const string IconRoot = "Assets/UI/Icons/CombatHud";

    /// <summary>캐릭터별 아이콘 폴더. 기사는 규약이 생기기 전이라 루트에 있다.</summary>
    static readonly (PlayerCharacterId Id, string Folder, bool HasIceE)[]
        Characters =
        {
            (PlayerCharacterId.Warrior, "", false),
            (PlayerCharacterId.Sorceress, "Sorceress/", false),
            (PlayerCharacterId.Monk, "Monk/", true),
        };

    [MenuItem("NAN2026/Characters/Setup Combat Icons")]
    public static void Setup()
    {
        CharacterCombatIcons icons = LoadOrCreate();
        SerializedObject serialized = new(icons);
        SerializedProperty entries = serialized.FindProperty("entries");
        entries.arraySize = Characters.Length;

        for (int index = 0; index < Characters.Length; index++)
        {
            (PlayerCharacterId id, string folder, bool hasIceE) =
                Characters[index];
            SerializedProperty entry = entries.GetArrayElementAtIndex(index);
            entry.FindPropertyRelative("id").enumValueIndex = (int)id;
            Assign(entry, "lightAttack", folder, "attack-light");
            Assign(entry, "heavyAttack", folder, "attack-heavy");
            Assign(entry, "qSkill", folder, "skill-q");
            Assign(entry, "eSkill", folder, "skill-e");
            entry.FindPropertyRelative("iceESkill").objectReferenceValue =
                hasIceE ? Load(folder, "skill-e-ice") : null;
            Assign(entry, "damageAugment", folder, "augment-damage");
            Assign(entry, "agilityAugment", folder, "augment-agility");
        }

        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(icons);
        AssetDatabase.SaveAssets();

        Validate(icons);
        Debug.Log(
            $"[CharacterCombatIconsSetup] {Characters.Length}명의 전투 아이콘을 " +
            "CharacterCombatIcons 로 모았습니다.");
    }

    public static CharacterCombatIcons LoadOrCreate()
    {
        CharacterCombatIcons icons =
            AssetDatabase.LoadAssetAtPath<CharacterCombatIcons>(AssetPath);
        if (icons != null)
            return icons;

        icons = ScriptableObject.CreateInstance<CharacterCombatIcons>();
        AssetDatabase.CreateAsset(icons, AssetPath);
        return icons;
    }

    static void Assign(
        SerializedProperty entry,
        string field,
        string folder,
        string fileStem)
    {
        Sprite sprite = Load(folder, fileStem);
        if (sprite == null)
        {
            throw new FileNotFoundException(
                $"Combat icon is missing: {IconRoot}/{folder}{fileStem}.png");
        }

        entry.FindPropertyRelative(field).objectReferenceValue = sprite;
    }

    static Sprite Load(string folder, string fileStem)
    {
        return AssetDatabase.LoadAssetAtPath<Sprite>(
            $"{IconRoot}/{folder}{fileStem}.png");
    }

    static void Validate(CharacterCombatIcons icons)
    {
        for (int index = 0; index < Characters.Length; index++)
        {
            CharacterCombatIcons.Entry entry = icons.Get(Characters[index].Id);
            if (entry.LightAttack == null ||
                entry.HeavyAttack == null ||
                entry.QSkill == null ||
                entry.ESkill == null ||
                entry.DamageAugment == null ||
                entry.AgilityAugment == null ||
                (Characters[index].HasIceE && entry.IceESkill == null))
            {
                throw new System.InvalidOperationException(
                    $"Combat icons for {Characters[index].Id} are incomplete.");
            }
        }
    }
}
