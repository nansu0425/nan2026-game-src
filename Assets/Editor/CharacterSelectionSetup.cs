using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Creates the four-character roster and wires the selection flow into
/// gameplay scenes without modifying the warrior visual prefab.
///
/// <para><b>The two scenes get different wiring.</b> The battle scene no longer
/// owns the title or the selection screen — those moved to
/// <c>TitleSceneNanSu</c> so the first scene the browser loads stays small — so
/// there it only gets <see cref="BattleSceneBootstrap"/>, which starts the run
/// from whatever the title scene put in <see cref="RunSetup"/>.
/// <c>SampleSceneChanpago</c> keeps the in-place selection screen, which is what
/// makes it useful for character work.</para>
/// </summary>
[InitializeOnLoad]
public static class CharacterSelectionSetup
{
    const string RequestPath =
        "Library/CharacterSelectionSetup.request";
    const string DevelopmentScenePath =
        "Assets/Scenes/SampleSceneChanpago.unity";
    const string TitleSceneName = "TitleSceneNanSu";
    const string BattleShaderVariantsPath =
        "Assets/Settings/BattleShaderVariants.shadervariants";
    static readonly string[] ScenePaths =
    {
        DevelopmentScenePath,
        "Assets/Scenes/BattleSceneNanSu.unity"
    };
    const string DefinitionFolder =
        "Assets/Characters/Definitions";
    public const string RosterPath =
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

        // 아이콘 묶음이 먼저 있어야 씬 배선에서 이어 줄 수 있다.
        CharacterCombatIconsSetup.Setup();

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

        // 카드가 실제로 뜨는 곳은 이제 타이틀 씬이므로 같은 실행에서 함께 맞춘다.
        TitleSceneSetup.Setup();

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log(
            "[CharacterSelectionSetup] TitleSceneNanSu (카드) · " +
            "BattleSceneNanSu (부트스트랩) · SampleSceneChanpago (제자리 교체) " +
            "가 준비됐습니다. 네 장 중 기사·마법사·수도승이 선택 가능합니다.");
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
        hostSerialized.FindProperty("visuals").objectReferenceValue =
            CharacterVisualLibrarySetup.LoadOrCreate();
        hostSerialized.FindProperty("initialCharacter").objectReferenceValue =
            warrior;
        hostSerialized.FindProperty("initialVisual").objectReferenceValue =
            warriorVisualTransform.gameObject;
        hostSerialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(host);

        // 개발 씬만 그 자리에서 캐릭터를 갈아끼운다. 전투 씬의 선택은 타이틀 씬이
        // 한다 — 여기 선택 화면을 두면 로스터를 통해 캐릭터 에셋이 전투 씬에 다시
        // 묶일 뿐 아니라, 타이틀에서 이미 고른 것을 또 고르게 된다.
        CharacterSelectionScreen screen =
            scenePath == DevelopmentScenePath
                ? ConfigureSelectionScreen(scene, host)
                : null;
        if (screen == null)
        {
            RemoveSelectionScreen();
            ConfigureBattleBootstrap();
        }

        AssignCombatIcons();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        ValidateSetup(scene, roster, host, screen, scenePath);
    }

    static CharacterSelectionScreen ConfigureSelectionScreen(
        Scene scene,
        PlayerCharacterHost host)
    {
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
        screenSerialized.FindProperty("roster").objectReferenceValue = null;
        screenSerialized.FindProperty("showOnStart").boolValue = true;
        screenSerialized.FindProperty("showTitleScreen").boolValue = false;
        screenSerialized.FindProperty("pauseWhileOpen").boolValue = true;
        screenSerialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(screen);
        return screen;
    }

    static void RemoveSelectionScreen()
    {
        GameObject selectionObject =
            GameObject.Find("CharacterSelectionSystem");
        if (selectionObject != null)
            Undo.DestroyObjectImmediate(selectionObject);
    }

    /// <summary>
    /// HUD·결과 화면이 캐릭터별 아이콘을 어디서 읽는지 이어 준다. 그 아이콘은
    /// <see cref="CharacterDefinition"/> 에서 <see cref="CharacterCombatIcons"/> 로
    /// 옮겨졌다 — 정의에 붙어 있으면 타이틀 씬이 전투 아이콘 43 MB 를 첫 로딩에
    /// 지고 가기 때문이다.
    /// </summary>
    static void AssignCombatIcons()
    {
        CharacterCombatIcons icons = CharacterCombatIconsSetup.LoadOrCreate();

        CombatHud[] huds =
            Object.FindObjectsByType<CombatHud>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None);
        for (int index = 0; index < huds.Length; index++)
            AssignCombatIcons(huds[index], icons);

        RunResultScreen[] results =
            Object.FindObjectsByType<RunResultScreen>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None);
        for (int index = 0; index < results.Length; index++)
            AssignCombatIcons(results[index], icons);
    }

    static void AssignCombatIcons(Object target, CharacterCombatIcons icons)
    {
        SerializedObject serialized = new(target);
        SerializedProperty property = serialized.FindProperty("combatIcons");
        if (property == null)
            return;

        property.objectReferenceValue = icons;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(target);
    }

    /// <summary>
    /// 전투 씬이 단독으로 올라왔을 때 판을 시작시키는 부품. 예전에는 이 씬의
    /// 타이틀 화면이 <c>StartGame()</c> 을 불러 주었다.
    ///
    /// <para>전투 셰이더 variant 컬렉션도 여기서 직렬화 참조로 매단다 — Preloaded
    /// Shaders 목록에서 뺀 SVC 는 빌드 런타임에서 다른 어떤 경로로도 잡을 수
    /// 없으므로(WEB_BUILD.md 실측), 이 참조가 SVC 를 빌드에 싣고 전투 씬 로드와
    /// 함께 메모리로 올리는 유일한 통로다.</para>
    /// </summary>
    static void ConfigureBattleBootstrap()
    {
        GameFlowController flow =
            Object.FindFirstObjectByType<GameFlowController>();
        if (flow == null)
        {
            throw new MissingReferenceException(
                "GameFlowController was not found in the battle scene.");
        }

        ShaderVariantCollection battleShaderVariants =
            AssetDatabase.LoadAssetAtPath<ShaderVariantCollection>(
                BattleShaderVariantsPath);
        if (battleShaderVariants == null)
        {
            throw new FileNotFoundException(
                "Battle shader variant collection was not found.",
                BattleShaderVariantsPath);
        }

        BattleSceneBootstrap bootstrap =
            flow.GetComponent<BattleSceneBootstrap>();
        if (bootstrap == null)
            bootstrap = Undo.AddComponent<BattleSceneBootstrap>(flow.gameObject);

        bootstrap.EditorAssign(flow, TitleSceneName, battleShaderVariants);
        EditorUtility.SetDirty(bootstrap);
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
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(definition);

        // 프리팹은 정의가 아니라 CharacterVisualLibrary 쪽이다. 정의는 타이틀 씬의
        // 선택 UI 가 참조하므로, 프리팹이 여기 붙어 있으면 첫 로딩이 캐릭터 에셋
        // 전부를 지고 간다(측정: 로스터 의존성 338개 / 690 MB).
        if (visualPrefab != null)
        {
            CharacterVisualLibrarySetup.SetEntry(
                id,
                visualPrefab,
                visualLocalPosition);
        }

        return definition;
    }

    static void ValidateSetup(
        Scene scene,
        CharacterRoster roster,
        PlayerCharacterHost host,
        CharacterSelectionScreen screen,
        string scenePath)
    {
        CharacterVisualLibrary visuals =
            CharacterVisualLibrarySetup.LoadOrCreate();
        bool expectSelectionScreen = scenePath == DevelopmentScenePath;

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
            !visuals.Has(PlayerCharacterId.Warrior) ||
            !visuals.Has(PlayerCharacterId.Sorceress) ||
            !visuals.Has(PlayerCharacterId.Monk) ||
            visuals.Has(PlayerCharacterId.Ranger) ||
            host == null ||
            host.Visuals != visuals ||
            (screen != null) != expectSelectionScreen)
        {
            throw new System.InvalidOperationException(
                $"Character selection setup validation failed for {scenePath}.");
        }

        // 전투 씬은 선택 화면 대신 부트스트랩이 있어야 한다.
        if (!expectSelectionScreen &&
            Object.FindFirstObjectByType<BattleSceneBootstrap>() == null)
        {
            throw new System.InvalidOperationException(
                $"BattleSceneBootstrap is missing in {scenePath}.");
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
