using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Creates the four-character roster and wires the selection flow into
/// gameplay scenes without modifying the warrior visual prefab.
/// </summary>
[InitializeOnLoad]
public static class CharacterSelectionSetup
{
    const string RequestPath =
        "Library/CharacterSelectionSetup.request";
    const string DevelopmentScenePath =
        "Assets/Scenes/SampleSceneChanpago.unity";
    static readonly string[] ScenePaths =
    {
        DevelopmentScenePath,
        "Assets/Scenes/BattleSceneNanSu.unity"
    };
    const string DefinitionFolder =
        "Assets/Characters/Definitions";
    const string RosterPath =
        DefinitionFolder + "/CharacterRoster.asset";
    const string WarriorVisualPath =
        "Assets/Characters/DarkKnight/Prefabs/Default/" +
        "DarkKnightMalePlayerVisual.prefab";
    const string SorceressVisualPath =
        SorceressRuntimeSetup.VisualPrefabPath;
    const string MonkVisualPath =
        MonkRuntimeSetup.VisualPrefabPath;

    static CharacterSelectionSetup()
    {
        EditorApplication.delayCall += RunRequestedSetup;
    }

    [MenuItem("NAN2026/Characters/Setup Character Selection")]
    public static void Setup()
    {
        EnsureFolder("Assets/Characters");
        EnsureFolder(DefinitionFolder);
        EnsureFolder(MonkRuntimeSetup.DefinitionFolder);

        GameObject warriorVisualPrefab =
            AssetDatabase.LoadAssetAtPath<GameObject>(
                WarriorVisualPath);
        if (warriorVisualPrefab == null)
        {
            throw new FileNotFoundException(
                "Warrior visual prefab was not found.",
                WarriorVisualPath);
        }
        GameObject sorceressVisualPrefab =
            AssetDatabase.LoadAssetAtPath<GameObject>(
                SorceressVisualPath);
        if (sorceressVisualPrefab == null)
        {
            throw new FileNotFoundException(
                "Sorceress visual prefab was not found.",
                SorceressVisualPath);
        }
        GameObject monkVisualPrefab =
            AssetDatabase.LoadAssetAtPath<GameObject>(MonkVisualPath);
        if (monkVisualPrefab == null)
        {
            throw new FileNotFoundException(
                "Monk visual prefab was not found.",
                MonkVisualPath);
        }

        CharacterDefinition warrior = CreateOrUpdateDefinition(
            DefinitionFolder + "/Character_Warrior.asset",
            PlayerCharacterId.Warrior,
            "기사",
            "장검",
            "검 공격과 핏빛 힘으로 지면을 뒤흔드는 전사입니다.",
            new Color(0.9f, 0.16f, 0.08f, 1f),
            true,
            warriorVisualPrefab,
            new Vector3(0f, -0.96445894f, 0f));
        CharacterDefinition sorceress = CreateOrUpdateDefinition(
            DefinitionFolder + "/Character_Sorceress.asset",
            PlayerCharacterId.Sorceress,
            "마법사",
            "원소 마법",
            "원거리 원소 마법 주문으로 전장을 장악합니다.",
            new Color(0.48f, 0.38f, 1f, 1f),
            true,
            sorceressVisualPrefab,
            new Vector3(0f, -0.96445894f, 0f));
        CharacterDefinition ranger = CreateOrUpdateDefinition(
            DefinitionFolder + "/Character_Ranger.asset",
            PlayerCharacterId.Ranger,
            "레인저",
            "활",
            "빠른 원거리 공격과 정밀 사격으로 적의 접근을 막습니다.",
            new Color(0.2f, 0.78f, 0.35f, 1f),
            false,
            null,
            Vector3.zero);
        CharacterDefinition monk = CreateOrUpdateDefinition(
            MonkRuntimeSetup.DefinitionPath,
            PlayerCharacterId.Monk,
            "수도승",
            "장봉",
            "빠른 연계 공격과 기동성으로 전장을 휘어잡습니다.",
            new Color(0.18f, 0.78f, 0.94f, 1f),
            true,
            monkVisualPrefab,
            new Vector3(0f, -0.96445894f, 0f));

        CharacterRoster roster =
            AssetDatabase.LoadAssetAtPath<CharacterRoster>(RosterPath);
        if (roster == null)
        {
            roster = ScriptableObject.CreateInstance<CharacterRoster>();
            AssetDatabase.CreateAsset(roster, RosterPath);
        }

        SerializedObject rosterSerialized = new(roster);
        SerializedProperty characters =
            rosterSerialized.FindProperty("characters");
        characters.arraySize = 4;
        characters.GetArrayElementAtIndex(0).objectReferenceValue = warrior;
        characters.GetArrayElementAtIndex(1).objectReferenceValue =
            sorceress;
        characters.GetArrayElementAtIndex(2).objectReferenceValue = ranger;
        characters.GetArrayElementAtIndex(3).objectReferenceValue = monk;
        rosterSerialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(roster);

        for (int index = 0; index < ScenePaths.Length; index++)
            ConfigureScene(ScenePaths[index], roster, warrior);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log(
            "[CharacterSelectionSetup] SampleSceneChanpago and " +
            "BattleSceneNanSu are ready. Four cards are configured; " +
            "Warrior, Sorceress, and Monk are selectable.");
    }

    static void ConfigureScene(
        string scenePath,
        CharacterRoster roster,
        CharacterDefinition warrior)
    {
        Scene scene = EditorSceneManager.OpenScene(
            scenePath,
            OpenSceneMode.Single);
        GameObject player = GameObject.Find("Basic Character");
        if (player == null)
        {
            throw new MissingReferenceException(
                $"Basic Character was not found in {scenePath}.");
        }

        Transform warriorVisualTransform =
            FindDescendantByName(
                player.transform,
                "DarkKnightMalePlayerVisual");
        if (warriorVisualTransform == null)
        {
            throw new MissingReferenceException(
                "DarkKnightMalePlayerVisual was not found under " +
                "Basic Character.");
        }

        PlayerCharacterHost host =
            player.GetComponent<PlayerCharacterHost>();
        if (host == null)
            host = Undo.AddComponent<PlayerCharacterHost>(player);

        SerializedObject hostSerialized = new(host);
        hostSerialized.FindProperty("roster").objectReferenceValue = roster;
        hostSerialized.FindProperty("initialCharacter").objectReferenceValue =
            warrior;
        hostSerialized.FindProperty("initialVisual").objectReferenceValue =
            warriorVisualTransform.gameObject;
        hostSerialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(host);

        GameObject selectionObject =
            GameObject.Find("CharacterSelectionSystem");
        if (selectionObject == null)
        {
            selectionObject = new GameObject(
                "CharacterSelectionSystem");
            Undo.RegisterCreatedObjectUndo(
                selectionObject,
                "Create Character Selection System");
            SceneManager.MoveGameObjectToScene(selectionObject, scene);
        }

        CharacterSelectionScreen screen =
            selectionObject.GetComponent<CharacterSelectionScreen>();
        if (screen == null)
        {
            screen =
                Undo.AddComponent<CharacterSelectionScreen>(
                    selectionObject);
        }

        SerializedObject screenSerialized = new(screen);
        screenSerialized.FindProperty("characterHost").objectReferenceValue =
            host;
        screenSerialized.FindProperty("showOnStart").boolValue = true;
        screenSerialized.FindProperty("showTitleScreen").boolValue =
            scenePath != DevelopmentScenePath;
        screenSerialized.FindProperty("pauseWhileOpen").boolValue = true;
        screenSerialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(screen);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        ValidateSetup(scene, roster, host, screen);
    }

    static CharacterDefinition CreateOrUpdateDefinition(
        string path,
        PlayerCharacterId id,
        string displayName,
        string archetypeLabel,
        string description,
        Color themeColor,
        bool implemented,
        GameObject visualPrefab,
        Vector3 visualLocalPosition)
    {
        CharacterDefinition definition =
            AssetDatabase.LoadAssetAtPath<CharacterDefinition>(path);
        if (definition == null)
        {
            definition =
                ScriptableObject.CreateInstance<CharacterDefinition>();
            AssetDatabase.CreateAsset(definition, path);
        }

        SerializedObject serialized = new(definition);
        serialized.FindProperty("id").enumValueIndex = (int)id;
        serialized.FindProperty("displayName").stringValue = displayName;
        serialized.FindProperty("archetypeLabel").stringValue =
            archetypeLabel;
        serialized.FindProperty("description").stringValue = description;
        serialized.FindProperty("themeColor").colorValue = themeColor;
        serialized.FindProperty("implemented").boolValue = implemented;
        serialized.FindProperty("visualPrefab").objectReferenceValue =
            visualPrefab;
        serialized.FindProperty("visualLocalPosition").vector3Value =
            visualLocalPosition;
        serialized.FindProperty("visualLocalEulerAngles").vector3Value =
            Vector3.zero;
        serialized.FindProperty("visualLocalScale").vector3Value =
            Vector3.one;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(definition);
        return definition;
    }

    static void ValidateSetup(
        Scene scene,
        CharacterRoster roster,
        PlayerCharacterHost host,
        CharacterSelectionScreen screen)
    {
        if (!scene.IsValid() ||
            roster == null ||
            roster.Count != 4 ||
            roster.Find(PlayerCharacterId.Warrior) == null ||
            !roster.Find(PlayerCharacterId.Warrior).IsSelectable ||
            roster.Find(PlayerCharacterId.Sorceress) == null ||
            !roster.Find(PlayerCharacterId.Sorceress).IsSelectable ||
            roster.Find(PlayerCharacterId.Ranger) == null ||
            roster.Find(PlayerCharacterId.Ranger).IsSelectable ||
            roster.Find(PlayerCharacterId.Monk) == null ||
            !roster.Find(PlayerCharacterId.Monk).IsSelectable ||
            host == null ||
            screen == null)
        {
            throw new System.InvalidOperationException(
                "Character selection setup validation failed.");
        }
    }

    static Transform FindDescendantByName(
        Transform root,
        string objectName)
    {
        if (root.name == objectName)
            return root;

        for (int index = 0; index < root.childCount; index++)
        {
            Transform found =
                FindDescendantByName(root.GetChild(index), objectName);
            if (found != null)
                return found;
        }

        return null;
    }

    static void EnsureFolder(string folderPath)
    {
        if (AssetDatabase.IsValidFolder(folderPath))
            return;

        string parent = Path.GetDirectoryName(folderPath)
            ?.Replace('\\', '/');
        string folderName = Path.GetFileName(folderPath);
        if (string.IsNullOrEmpty(parent) ||
            string.IsNullOrEmpty(folderName))
        {
            return;
        }

        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, folderName);
    }

    static void RunRequestedSetup()
    {
        if (!File.Exists(RequestPath))
            return;

        File.Delete(RequestPath);
        try
        {
            Setup();
        }
        catch (System.Exception exception)
        {
            Debug.LogException(exception);
        }
    }
}
