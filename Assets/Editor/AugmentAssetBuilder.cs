using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class AugmentAssetBuilder
{
    const string DataFolder = "Assets/Data/Augments";
    const string PrefabFolder = "Assets/Prefabs/UI";
    const string CatalogPath = DataFolder + "/AugmentCatalog_Default.asset";
    const string PrefabPath = PrefabFolder + "/AugmentSelectionSystem.prefab";
    const string BattleScenePath = "Assets/Scenes/BattleSceneNanSu.unity";
    const string WarriorPath =
        "Assets/Characters/Definitions/Character_Warrior.asset";
    const string HudIconFolder = "Assets/UI/Icons/CombatHud/";
    const string PanelFramePath =
        "Assets/UI/Frames/dark-fantasy-panel-frame-rect-v4.png";
    const string SelectionFramePath =
        "Assets/UI/Frames/dark-fantasy-panel-frame.png";

    readonly struct EffectSpec
    {
        public EffectSpec(
            AugmentEffectType type,
            AugmentOperation operation,
            float value)
        {
            Type = type;
            Operation = operation;
            Value = value;
        }

        public AugmentEffectType Type { get; }
        public AugmentOperation Operation { get; }
        public float Value { get; }
    }

    [MenuItem("NAN2026/Augments/Rebuild Selection Assets")]
    public static void BuildAll()
    {
        EnsureFolder("Assets/Data", "Augments");
        EnsureFolder("Assets/Prefabs", "UI");

        CharacterDefinition warrior =
            AssetDatabase.LoadAssetAtPath<CharacterDefinition>(WarriorPath);
        if (warrior == null)
            throw new InvalidOperationException("Warrior definition is missing.");

        AugmentDefinition[] definitions =
        {
            CreateDefinition(
                "Augment_Vitality",
                "vitality",
                "불굴의 육체",
                "최대 체력이 12% 증가합니다.",
                AugmentCategory.Vitality,
                AugmentScope.Common,
                null,
                AugmentTargetSkill.None,
                5,
                new EffectSpec(
                    AugmentEffectType.MaximumHealthPercent,
                    AugmentOperation.AddBasePercent,
                    0.12f)),
            CreateDefinition(
                "Augment_Damage",
                "damage",
                "피로 벼린 칼날",
                "모든 공격과 스킬 피해가 8% 증가합니다.",
                AugmentCategory.Damage,
                AugmentScope.Common,
                null,
                AugmentTargetSkill.None,
                5,
                new EffectSpec(
                    AugmentEffectType.DamagePercent,
                    AugmentOperation.AddBasePercent,
                    0.08f)),
            CreateDefinition(
                "Augment_Agility",
                "agility",
                "포식자의 박자",
                "공격 속도가 4%, 이동 속도가 3% 증가합니다.",
                AugmentCategory.Agility,
                AugmentScope.Common,
                null,
                AugmentTargetSkill.None,
                5,
                new EffectSpec(
                    AugmentEffectType.AttackSpeedPercent,
                    AugmentOperation.AddBasePercent,
                    0.04f),
                new EffectSpec(
                    AugmentEffectType.MoveSpeedPercent,
                    AugmentOperation.AddBasePercent,
                    0.03f)),
            CreateDefinition(
                "Augment_SkillCooldown",
                "skill-cooldown",
                "멈추지 않는 마력",
                "Q와 E 스킬의 재사용 대기시간이 6% 감소합니다.",
                AugmentCategory.SkillCooldown,
                AugmentScope.Common,
                null,
                AugmentTargetSkill.None,
                5,
                new EffectSpec(
                    AugmentEffectType.SkillCooldownPercent,
                    AugmentOperation.AddBasePercent,
                    -0.06f)),
            CreateDefinition(
                "Augment_QSkill",
                "warrior-q-dominion",
                "지배의 포효",
                "Q 스킬의 기절 반경과 기절 시간이 각각 10% 증가합니다.",
                AugmentCategory.QSkill,
                AugmentScope.Character,
                warrior,
                AugmentTargetSkill.Q,
                3,
                new EffectSpec(
                    AugmentEffectType.QStunRadiusPercent,
                    AugmentOperation.AddBasePercent,
                    0.10f),
                new EffectSpec(
                    AugmentEffectType.QStunDurationPercent,
                    AugmentOperation.AddBasePercent,
                    0.10f)),
            CreateDefinition(
                "Augment_ESkill",
                "warrior-e-shattered-earth",
                "부서진 대지",
                "E 검기가 3갈래, 이후 5갈래로 늘어나며 마지막 중첩에서 측면 검기가 강화됩니다.",
                AugmentCategory.ESkill,
                AugmentScope.Character,
                warrior,
                AugmentTargetSkill.E,
                3,
                new EffectSpec(
                    AugmentEffectType.EWaveStage,
                    AugmentOperation.AddInteger,
                    1f)),
        };

        AugmentCatalog catalog = LoadOrCreate<AugmentCatalog>(CatalogPath);
        SerializedObject catalogObject = new(catalog);
        SerializedProperty catalogDefinitions =
            catalogObject.FindProperty("definitions");
        catalogDefinitions.arraySize = definitions.Length;
        for (int index = 0; index < definitions.Length; index++)
        {
            catalogDefinitions
                .GetArrayElementAtIndex(index)
                .objectReferenceValue = definitions[index];
        }
        catalogObject.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(catalog);

        GameObject prefab = BuildPrefab(catalog, warrior);
        AddPrefabToBattleScene(prefab);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[Augment] Selection assets and BattleScene wiring rebuilt.");
    }

    static AugmentDefinition CreateDefinition(
        string assetName,
        string id,
        string displayName,
        string description,
        AugmentCategory category,
        AugmentScope scope,
        CharacterDefinition owner,
        AugmentTargetSkill targetSkill,
        int maxStack,
        params EffectSpec[] effects)
    {
        string path = $"{DataFolder}/{assetName}.asset";
        AugmentDefinition definition =
            LoadOrCreate<AugmentDefinition>(path);
        SerializedObject serialized = new(definition);
        serialized.FindProperty("id").stringValue = id;
        serialized.FindProperty("displayName").stringValue = displayName;
        serialized.FindProperty("description").stringValue = description;
        serialized.FindProperty("icon").objectReferenceValue =
            LoadCategoryIcon(category);
        serialized.FindProperty("category").enumValueIndex = (int)category;
        serialized.FindProperty("scope").enumValueIndex = (int)scope;
        serialized.FindProperty("ownerCharacter").objectReferenceValue = owner;
        serialized.FindProperty("targetSkill").enumValueIndex = (int)targetSkill;
        serialized.FindProperty("maxStack").intValue = maxStack;

        SerializedProperty effectArray = serialized.FindProperty("effects");
        effectArray.arraySize = effects.Length;
        for (int index = 0; index < effects.Length; index++)
        {
            SerializedProperty effect = effectArray.GetArrayElementAtIndex(index);
            effect.FindPropertyRelative("effectType").enumValueIndex =
                (int)effects[index].Type;
            effect.FindPropertyRelative("operation").enumValueIndex =
                (int)effects[index].Operation;
            effect.FindPropertyRelative("value").floatValue =
                effects[index].Value;
        }

        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(definition);
        return definition;
    }

    static Sprite LoadCategoryIcon(AugmentCategory category)
    {
        string fileName = category switch
        {
            AugmentCategory.Vitality => "augment-vitality.png",
            AugmentCategory.Damage => "augment-damage.png",
            AugmentCategory.Agility => "augment-agility.png",
            AugmentCategory.SkillCooldown => "augment-cooldown.png",
            AugmentCategory.QSkill => "skill-q.png",
            AugmentCategory.ESkill => "skill-e.png",
            _ => throw new ArgumentOutOfRangeException(nameof(category)),
        };
        Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(
            HudIconFolder + fileName);
        if (sprite == null)
        {
            throw new InvalidOperationException(
                $"Augment icon is missing or is not a Sprite: {fileName}");
        }
        return sprite;
    }

    static GameObject BuildPrefab(
        AugmentCatalog catalog,
        CharacterDefinition warrior)
    {
        GameObject root = new("AugmentSelectionSystem");
        AugmentRunState state = root.AddComponent<AugmentRunState>();
        PlayerAugmentStats stats = root.AddComponent<PlayerAugmentStats>();
        AugmentSelectionScreen selection =
            root.AddComponent<AugmentSelectionScreen>();
        CombatHud hud = root.AddComponent<CombatHud>();
        RunResultScreen result = root.AddComponent<RunResultScreen>();

        SerializedObject stateObject = new(state);
        stateObject.FindProperty("catalog").objectReferenceValue = catalog;
        stateObject.FindProperty("activeCharacter").objectReferenceValue =
            warrior;
        stateObject.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject statsObject = new(stats);
        statsObject.FindProperty("runState").objectReferenceValue = state;
        statsObject.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject hudObject = new(hud);
        AssignSprite(hudObject, "panelFrame", PanelFramePath);
        AssignIcon(hudObject, "vitalityIcon", "augment-vitality.png");
        AssignIcon(hudObject, "damageIcon", "augment-damage.png");
        AssignIcon(hudObject, "agilityIcon", "augment-agility.png");
        AssignIcon(hudObject, "cooldownIcon", "augment-cooldown.png");
        AssignIcon(hudObject, "qAugmentIcon", "skill-q.png");
        AssignIcon(hudObject, "eAugmentIcon", "skill-e.png");
        AssignIcon(hudObject, "qSkillIcon", "cooldown-q.png");
        AssignIcon(hudObject, "eSkillIcon", "cooldown-e.png");
        AssignIcon(hudObject, "lightAttackIcon", "attack-light.png");
        AssignIcon(hudObject, "heavyAttackIcon", "attack-heavy.png");
        hudObject.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject selectionObject = new(selection);
        AssignSprite(selectionObject, "panelFrame", SelectionFramePath);
        selectionObject.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject resultObject = new(result);
        resultObject.FindProperty("runState").objectReferenceValue = state;
        resultObject.FindProperty("gameOverRevealDelay").floatValue = 3f;
        AssignSprite(resultObject, "panelFrame", PanelFramePath);
        AssignIcon(resultObject, "vitalityIcon", "augment-vitality.png");
        AssignIcon(resultObject, "damageIcon", "augment-damage.png");
        AssignIcon(resultObject, "agilityIcon", "augment-agility.png");
        AssignIcon(resultObject, "cooldownIcon", "augment-cooldown.png");
        AssignIcon(resultObject, "qIcon", "skill-q.png");
        AssignIcon(resultObject, "eIcon", "skill-e.png");
        resultObject.ApplyModifiedPropertiesWithoutUndo();

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        UnityEngine.Object.DestroyImmediate(root);
        if (prefab == null)
            throw new InvalidOperationException("Failed to save augment prefab.");
        return prefab;
    }

    static void AssignIcon(
        SerializedObject target,
        string propertyName,
        string fileName)
    {
        AssignSprite(target, propertyName, HudIconFolder + fileName);
    }

    static void AssignSprite(
        SerializedObject target,
        string propertyName,
        string assetPath)
    {
        Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
        if (sprite == null)
        {
            throw new InvalidOperationException(
                $"UI artwork is missing or is not a Sprite: {assetPath}");
        }
        target.FindProperty(propertyName).objectReferenceValue = sprite;
    }

    static void AddPrefabToBattleScene(GameObject prefab)
    {
        Scene previousScene = SceneManager.GetActiveScene();
        string previousPath = previousScene.path;
        if (previousScene.isDirty)
        {
            throw new InvalidOperationException(
                "Save or discard the active scene changes before rebuilding augments.");
        }

        Scene battleScene = EditorSceneManager.OpenScene(
            BattleScenePath,
            OpenSceneMode.Single);
        bool sceneChanged = false;
        AugmentRunState existing =
            UnityEngine.Object.FindFirstObjectByType<AugmentRunState>();
        if (existing == null)
        {
            GameObject instance =
                (GameObject)PrefabUtility.InstantiatePrefab(prefab, battleScene);
            instance.name = "AugmentSelectionSystem";
            sceneChanged = true;
        }

        WebGLTestPlayerController player =
            UnityEngine.Object.FindFirstObjectByType<WebGLTestPlayerController>();
        if (player != null && !player.TryGetComponent<PlayerHealth>(out _))
        {
            PlayerHealth health = player.gameObject.AddComponent<PlayerHealth>();
            SerializedObject healthObject = new(health);
            healthObject.FindProperty("flow").objectReferenceValue =
                UnityEngine.Object.FindFirstObjectByType<GameFlowController>();
            healthObject.ApplyModifiedPropertiesWithoutUndo();
            sceneChanged = true;
        }

        if (sceneChanged)
        {
            EditorSceneManager.MarkSceneDirty(battleScene);
            EditorSceneManager.SaveScene(battleScene);
        }

        if (!string.IsNullOrWhiteSpace(previousPath) &&
            previousPath != BattleScenePath)
        {
            EditorSceneManager.OpenScene(previousPath, OpenSceneMode.Single);
        }
    }

    static T LoadOrCreate<T>(string path) where T : ScriptableObject
    {
        T asset = AssetDatabase.LoadAssetAtPath<T>(path);
        if (asset != null)
            return asset;

        asset = ScriptableObject.CreateInstance<T>();
        AssetDatabase.CreateAsset(asset, path);
        return asset;
    }

    static void EnsureFolder(string parent, string child)
    {
        string path = $"{parent}/{child}";
        if (!AssetDatabase.IsValidFolder(path))
            AssetDatabase.CreateFolder(parent, child);
    }
}
