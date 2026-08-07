using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class SevarogBossTestSceneSetup
{
    const string ScenePath = "Assets/Scenes/EnemyTestSceneTesh.unity";
    const string BossPrefabPath =
        "Assets/Characters/Sevarog/Prefabs/Gameplay/SevarogBoss.prefab";
    const string TestRootName = "SevarogBossTest";

    [MenuItem("Tools/NAN2026/Sevarog/Setup Enemy Test Scene")]
    public static void Setup()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (scene.path != ScenePath)
        {
            scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        GameObject root = GameObject.Find(TestRootName);
        if (root == null)
            root = new GameObject(TestRootName);

        SevarogBossController boss =
            root.GetComponentInChildren<SevarogBossController>(true);
        if (boss == null)
        {
            GameObject prefab =
                AssetDatabase.LoadAssetAtPath<GameObject>(BossPrefabPath);
            if (prefab == null)
            {
                Debug.LogError($"[Sevarog Test] Boss prefab missing: {BossPrefabPath}");
                return;
            }
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(
                prefab, root.transform);
            instance.name = "SevarogBoss_TestInstance";
            instance.transform.SetLocalPositionAndRotation(
                new Vector3(0f, 0.073f, 8f),
                Quaternion.Euler(0f, 180f, 0f));
            boss = instance.GetComponent<SevarogBossController>();
        }

        Transform player = GameObject.Find("Player")?.transform;
        GameObject enemies = GameObject.Find("PlacedEnemies");
        GameObject flow = GameObject.Find("Game Flow");
        SevarogBossTestHarness harness =
            root.GetComponent<SevarogBossTestHarness>() ??
            root.AddComponent<SevarogBossTestHarness>();
        SerializedObject serialized = new(harness);
        serialized.FindProperty("boss").objectReferenceValue = boss;
        serialized.FindProperty("playerTarget").objectReferenceValue = player;
        serialized.FindProperty("regularEnemiesRoot").objectReferenceValue = enemies;
        serialized.FindProperty("gameFlowRoot").objectReferenceValue = flow;
        serialized.FindProperty("isolateBoss").boolValue = true;
        serialized.FindProperty("autoActivate").boolValue = true;
        serialized.ApplyModifiedPropertiesWithoutUndo();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Selection.activeGameObject = root;
        Debug.Log(
            "[Sevarog Test] EnemyTestSceneTesh configured. " +
            "F1 reset, F2 CounterDash, F3 CounterCast, F4 phase two, F10 summon.");
    }
}
