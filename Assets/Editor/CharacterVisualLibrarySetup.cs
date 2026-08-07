using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// <see cref="CharacterVisualLibrary"/> 에셋을 만들고 채우는 유일한 통로.
///
/// <para>캐릭터마다 셋업 스크립트가 따로 있고(기사·소서리스·몽크) 셋 다 자기 프리팹을
/// 이 목록에 적어야 한다. 각자 <see cref="SerializedObject"/> 로 배열을 헤집으면
/// 프로퍼티 이름이 세 곳에 흩어지므로, 쓰는 길을 여기 하나로 모은다.</para>
/// </summary>
public static class CharacterVisualLibrarySetup
{
    public const string AssetPath =
        "Assets/Characters/Definitions/CharacterVisualLibrary.asset";

    public static CharacterVisualLibrary LoadOrCreate()
    {
        CharacterVisualLibrary library =
            AssetDatabase.LoadAssetAtPath<CharacterVisualLibrary>(AssetPath);
        if (library != null)
            return library;

        EnsureFolder(Path.GetDirectoryName(AssetPath)?.Replace('\\', '/'));
        library = ScriptableObject.CreateInstance<CharacterVisualLibrary>();
        AssetDatabase.CreateAsset(library, AssetPath);
        return library;
    }

    /// <summary>
    /// <paramref name="id"/> 의 줄을 덮어쓴다. 없으면 뒤에 붙인다.
    /// </summary>
    public static void SetEntry(
        PlayerCharacterId id,
        GameObject visualPrefab,
        Vector3 localPosition,
        Vector3 localEulerAngles,
        Vector3 localScale)
    {
        CharacterVisualLibrary library = LoadOrCreate();
        SerializedObject serialized = new(library);
        SerializedProperty entries = serialized.FindProperty("entries");

        int target = -1;
        for (int index = 0; index < entries.arraySize; index++)
        {
            SerializedProperty candidate = entries.GetArrayElementAtIndex(index);
            if (candidate.FindPropertyRelative("id").enumValueIndex == (int)id)
            {
                target = index;
                break;
            }
        }

        if (target < 0)
        {
            target = entries.arraySize;
            entries.arraySize = target + 1;
        }

        SerializedProperty entry = entries.GetArrayElementAtIndex(target);
        entry.FindPropertyRelative("id").enumValueIndex = (int)id;
        entry.FindPropertyRelative("visualPrefab").objectReferenceValue =
            visualPrefab;
        entry.FindPropertyRelative("localPosition").vector3Value =
            localPosition;
        entry.FindPropertyRelative("localEulerAngles").vector3Value =
            localEulerAngles;
        entry.FindPropertyRelative("localScale").vector3Value = localScale;

        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(library);
    }

    /// <summary>
    /// 지면 접지 오프셋만 다른 흔한 경우를 위한 축약형. 회전 없음, 스케일 1.
    /// </summary>
    public static void SetEntry(
        PlayerCharacterId id,
        GameObject visualPrefab,
        Vector3 localPosition)
    {
        SetEntry(id, visualPrefab, localPosition, Vector3.zero, Vector3.one);
    }

    /// <summary>
    /// 프리팹만 바꾼다. 접지 오프셋 같은 배치 값은 건드리지 않는다 — 프리팹을 다시
    /// 구운 셋업 스크립트가 그 값의 주인은 아니기 때문이다.
    /// </summary>
    public static void SetPrefab(
        PlayerCharacterId id,
        GameObject visualPrefab)
    {
        CharacterVisualLibrary library = LoadOrCreate();
        SerializedObject serialized = new(library);
        SerializedProperty entries = serialized.FindProperty("entries");

        int target = -1;
        for (int index = 0; index < entries.arraySize; index++)
        {
            SerializedProperty candidate = entries.GetArrayElementAtIndex(index);
            if (candidate.FindPropertyRelative("id").enumValueIndex == (int)id)
            {
                target = index;
                break;
            }
        }

        if (target < 0)
        {
            target = entries.arraySize;
            entries.arraySize = target + 1;
            SerializedProperty created =
                entries.GetArrayElementAtIndex(target);
            created.FindPropertyRelative("localPosition").vector3Value =
                Vector3.zero;
            created.FindPropertyRelative("localEulerAngles").vector3Value =
                Vector3.zero;
            created.FindPropertyRelative("localScale").vector3Value =
                Vector3.one;
        }

        SerializedProperty entry = entries.GetArrayElementAtIndex(target);
        entry.FindPropertyRelative("id").enumValueIndex = (int)id;
        entry.FindPropertyRelative("visualPrefab").objectReferenceValue =
            visualPrefab;

        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(library);
    }

    public static GameObject GetPrefab(PlayerCharacterId id)
    {
        CharacterVisualLibrary library =
            AssetDatabase.LoadAssetAtPath<CharacterVisualLibrary>(AssetPath);
        return library != null &&
               library.TryGet(id, out CharacterVisualLibrary.Entry entry)
            ? entry.VisualPrefab
            : null;
    }

    static void EnsureFolder(string folderPath)
    {
        if (string.IsNullOrEmpty(folderPath) ||
            AssetDatabase.IsValidFolder(folderPath))
        {
            return;
        }

        string parent = Path.GetDirectoryName(folderPath)?.Replace('\\', '/');
        string folderName = Path.GetFileName(folderPath);
        if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(folderName))
            return;

        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, folderName);
    }
}
