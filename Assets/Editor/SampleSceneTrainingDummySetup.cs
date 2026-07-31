using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

/// <summary>Adds one stationary, non-attacking enemy to SampleSceneChanpago.</summary>
[InitializeOnLoad]
public static class SampleSceneTrainingDummySetup
{
    const string RequestPath =
        "Library/SampleSceneTrainingDummySetup.request";
    const string ScenePath =
        "Assets/Scenes/SampleSceneChanpago.unity";
    const string EnemyPrefabPath =
        "Assets/Prefabs/Enemy_Chaser.prefab";
    const string DummyName = "Stationary Training Dummy";

    static readonly Vector3 DummyPosition = new(0f, 0f, 6f);

    static SampleSceneTrainingDummySetup()
    {
        EditorApplication.delayCall += RunRequestedSetup;
    }

    [MenuItem("NAN2026/Characters/Add Sample Scene Training Dummy")]
    public static void Setup()
    {
        GameObject enemyPrefab =
            AssetDatabase.LoadAssetAtPath<GameObject>(EnemyPrefabPath);
        if (enemyPrefab == null)
        {
            throw new InvalidOperationException(
                $"Enemy prefab was not found at {EnemyPrefabPath}.");
        }

        Scene scene = EditorSceneManager.OpenScene(
            ScenePath,
            OpenSceneMode.Single);
        StationaryEnemyDummy[] existing =
            UnityEngine.Object.FindObjectsByType<StationaryEnemyDummy>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None);

        StationaryEnemyDummy dummy = existing.FirstOrDefault();
        for (int index = 1; index < existing.Length; index++)
        {
            UnityEngine.Object.DestroyImmediate(
                existing[index].gameObject);
        }

        if (dummy == null)
        {
            GameObject instance =
                (GameObject)PrefabUtility.InstantiatePrefab(
                    enemyPrefab,
                    scene);
            instance.name = DummyName;
            dummy = instance.AddComponent<StationaryEnemyDummy>();
        }

        dummy.gameObject.name = DummyName;
        dummy.gameObject.layer = 8;
        dummy.transform.SetPositionAndRotation(
            DummyPosition,
            Quaternion.Euler(0f, 180f, 0f));
        NavMeshEnemyMover mover =
            dummy.GetComponent<NavMeshEnemyMover>();
        NavMeshAgent agent = dummy.GetComponent<NavMeshAgent>();
        EnemySeparation separation =
            dummy.GetComponent<EnemySeparation>();
        if (mover != null)
            mover.enabled = false;
        if (agent != null)
            agent.enabled = false;
        if (separation != null)
            separation.enabled = false;
        EditorUtility.SetDirty(dummy);
        EditorUtility.SetDirty(dummy.transform);
        if (mover != null)
            EditorUtility.SetDirty(mover);
        if (agent != null)
            EditorUtility.SetDirty(agent);
        if (separation != null)
            EditorUtility.SetDirty(separation);

        Validate(dummy);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        Debug.Log(
            "[SampleSceneTrainingDummySetup] PASS: one stationary, " +
            $"non-attacking dummy placed at {DummyPosition}.");
    }

    static void Validate(StationaryEnemyDummy dummy)
    {
        if (dummy == null ||
            dummy.GetComponent<EnemyController>() == null ||
            dummy.GetComponent<EnemyHealth>() == null ||
            dummy.GetComponent<NavMeshEnemyMover>().enabled ||
            dummy.GetComponent<NavMeshAgent>().enabled ||
            dummy.GetComponent<EnemySeparation>().enabled ||
            Vector3.Distance(dummy.transform.position, DummyPosition) >
                0.001f ||
            dummy.gameObject.layer != 8)
        {
            throw new InvalidOperationException(
                "Sample scene training dummy setup is invalid.");
        }
    }

    static void RunRequestedSetup()
    {
        if (!File.Exists(RequestPath))
            return;

        File.Delete(RequestPath);
        Setup();
    }
}
