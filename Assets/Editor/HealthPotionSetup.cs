using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 체력 물약 프리팹과 전투 씬의 배치를 데이터에서 동기화한다. 자동 실행하지 않으며
/// 메뉴 또는 BattleStageGreyboxSetup이 명시적으로 호출할 때만 씬을 수정한다.
/// </summary>
public static class HealthPotionSetup
{
    const string ScenePath = "Assets/Scenes/BattleSceneNanSu.unity";
    const string PrefabFolder = "Assets/Prefabs/Player";
    const string PrefabPath = PrefabFolder + "/HealthPotionPickup.prefab";
    const string CommonSfxPath = "Assets/Data/Player/PlayerSfx_Common.asset";
    const string PotionUseClipPath =
        "Assets/Audio/Pixabay_PotionDrink/Potion_Drink_02.wav";
    const string ModelPath =
        "Assets/Props/HealthPotion/Models/Default/SM_HealthPotion.fbx";

    /// <summary>모델은 높이 1m·원점 바닥 중앙으로 구워져 있어 그대로 쓴다.</summary>
    const float VisualScale = 1f;

    [MenuItem("Tools/NAN2026/Player/Sync Health Potions")]
    public static void SyncFromMenu()
    {
        Scene scene = SceneManager.GetSceneByPath(ScenePath);
        if (!scene.IsValid() || !scene.isLoaded)
            scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        GameObject flowObject = FindRoot(scene, "Game Flow");
        GameObject player = FindRoot(scene, "Basic Character");
        if (flowObject == null || player == null)
            throw new InvalidOperationException("BattleSceneNanSu의 Game Flow 또는 플레이어를 찾지 못했습니다.");

        SyncSceneObjects(
            scene,
            flowObject.GetComponent<GameFlowController>(),
            player);
        AssetDatabase.SaveAssets();
        EditorSceneManager.SaveScene(scene);
        Debug.Log("NAN2026_HEALTH_POTION_SYNC: PASS");
    }

    public static HealthPotionPickup LoadOrCreatePrefab()
    {
        EnsureFolder(PrefabFolder);

        // 글로우 머티리얼이 먼저 있어야 BuildGlow 가 렌더러를 배선할 수 있다.
        HealthPotionVfxSetup.EnsureAssets();

        HealthPotionPickup existing =
            AssetDatabase.LoadAssetAtPath<HealthPotionPickup>(PrefabPath);
        if (existing != null)
        {
            ConfigurePrefabContents();
            return AssetDatabase.LoadAssetAtPath<HealthPotionPickup>(PrefabPath);
        }

        GameObject root = new("HealthPotionPickup");
        try
        {
            CapsuleCollider trigger = root.AddComponent<CapsuleCollider>();
            trigger.isTrigger = true;
            trigger.center = new Vector3(0f, 1.1f, 0f);
            trigger.radius = 1.15f;
            trigger.height = 2.6f;

            GameObject visual = BuildVisual(root.transform);
            GameObject glow = HealthPotionVfxSetup.BuildGlow(root.transform);
            HealthPotionPickup pickup = root.AddComponent<HealthPotionPickup>();
            pickup.EditorAssign(null, visual, glow);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            return prefab.GetComponent<HealthPotionPickup>();
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    /// <summary>
    /// Visual과 Glow를 통째로 다시 짓는다. 프리미티브 조립에서 생성 메시로 바뀌었을
    /// 때처럼 자식 구성 자체가 달라져도 재실행 한 번으로 수렴하게 하려는 것이다.
    ///
    /// <para>글로우가 <b>Visual의 자식이 아니라 형제</b>인 이유는
    /// <see cref="HealthPotionVfxSetup.BuildGlow"/> 주석 참조 — Visual이 회전·상하
    /// 운동을 하므로 그 아래 두면 바닥 번짐이 지면에 파묻힌다.</para>
    /// </summary>
    static void ConfigurePrefabContents()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            DestroyChild(root.transform, "Visual");
            DestroyChild(root.transform, HealthPotionVfxSetup.GlowObjectName);

            GameObject visual = BuildVisual(root.transform);
            GameObject glow = HealthPotionVfxSetup.BuildGlow(root.transform);
            if (root.TryGetComponent(out HealthPotionPickup pickup))
                pickup.EditorAssign(null, visual, glow);
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    static void DestroyChild(Transform parent, string name)
    {
        Transform stale = parent.Find(name);
        if (stale != null)
            UnityEngine.Object.DestroyImmediate(stale.gameObject);
    }

    static GameObject BuildVisual(Transform parent)
    {
        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (model == null)
            throw new InvalidOperationException($"{ModelPath}를 찾지 못했습니다.");

        GameObject visual = new("Visual");
        visual.transform.SetParent(parent, false);
        visual.transform.localScale = Vector3.one * VisualScale;

        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(
            model, visual.transform);
        instance.name = "Model";
        instance.transform.localPosition = Vector3.zero;
        instance.transform.localRotation = Quaternion.identity;
        instance.transform.localScale = Vector3.one;

        // 점광은 여기 있지 않다 — 글로우 계층으로 옮겼다
        // (<see cref="HealthPotionVfxSetup.BuildGlow"/>). Visual은 초당 42° 돌고
        // ±8cm로 흔들리므로 빛도 같이 흔들려 물약이 깜빡이는 것처럼 보였다.
        return visual;
    }

    public static void SyncSceneObjects(
        Scene scene,
        GameFlowController flow,
        GameObject player)
    {
        PlayerCommonSfxSet commonSfx = EnsureCommonSfx();
        PlayerHealthPotionInventory inventory = null;
        if (player != null && !player.TryGetComponent(out inventory))
        {
            inventory = Undo.AddComponent<PlayerHealthPotionInventory>(player);
            EditorUtility.SetDirty(player);
        }
        if (inventory != null)
        {
            inventory.EditorAssign(flow, commonSfx);
            EditorUtility.SetDirty(inventory);
        }

        HealthPotionPickup prefab = LoadOrCreatePrefab();
        GameObject stageAreas = FindRoot(scene, "Stage Areas");
        if (stageAreas == null)
            throw new InvalidOperationException("Stage Areas를 찾지 못했습니다.");

        foreach (BattleStageLayouts.Layout layout in BattleStageLayouts.All)
        {
            Transform stageRoot = stageAreas.transform.Find($"Stage_{layout.Index:00}");
            if (stageRoot == null)
                continue;

            Transform interactions = stageRoot.Find("Interactions");
            if (interactions == null)
                continue;

            HashSet<string> expected = new();
            for (int index = 0; index < layout.HealthPotionPickups.Length; index++)
            {
                string name = $"HealthPotion_{index + 1:00}";
                expected.Add(name);
                EnsurePickup(
                    interactions,
                    name,
                    layout.HealthPotionPickups[index],
                    flow,
                    prefab);
            }

            for (int index = interactions.childCount - 1; index >= 0; index--)
            {
                Transform child = interactions.GetChild(index);
                if (child.name.StartsWith("HealthPotion_", StringComparison.Ordinal) &&
                    !expected.Contains(child.name))
                {
                    Undo.DestroyObjectImmediate(child.gameObject);
                }
            }

            Transform enemies = stageRoot.Find("PlacedEnemies");
            PlacedEnemyManager manager =
                enemies != null ? enemies.GetComponent<PlacedEnemyManager>() : null;
            if (manager != null)
            {
                manager.EditorAssignPotion(layout.PotionCarrierIndex, prefab);
                EditorUtility.SetDirty(manager);
            }
        }

        EditorSceneManager.MarkSceneDirty(scene);
    }

    static PlayerCommonSfxSet EnsureCommonSfx()
    {
        PlayerCommonSfxSet set =
            AssetDatabase.LoadAssetAtPath<PlayerCommonSfxSet>(CommonSfxPath);
        if (set == null)
        {
            set = ScriptableObject.CreateInstance<PlayerCommonSfxSet>();
            AssetDatabase.CreateAsset(set, CommonSfxPath);
            set.potionUse.volume = 0.55f;
            set.potionUse.pitch = 1f;
            set.potionUse.pitchJitter = 0.015f;
            set.potionUse.chance = 1f;
        }

        AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(PotionUseClipPath);
        if (clip != null &&
            (set.potionUse.clips == null || set.potionUse.clips.Length == 0))
        {
            set.potionUse.clips = new[] { clip };
            EditorUtility.SetDirty(set);
        }

        return set;
    }

    static void EnsurePickup(
        Transform parent,
        string name,
        Vector3 localPosition,
        GameFlowController flow,
        HealthPotionPickup prefab)
    {
        Transform existing = parent.Find(name);
        HealthPotionPickup pickup = existing != null
            ? existing.GetComponent<HealthPotionPickup>()
            : null;
        if (pickup == null || PrefabUtility.GetCorrespondingObjectFromSource(pickup) != prefab)
        {
            if (existing != null)
                Undo.DestroyObjectImmediate(existing.gameObject);
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(
                prefab.gameObject, parent);
            instance.name = name;
            pickup = instance.GetComponent<HealthPotionPickup>();
        }

        pickup.transform.localPosition = localPosition;
        pickup.transform.localRotation = Quaternion.identity;
        pickup.transform.localScale = Vector3.one;
        Transform visual = pickup.transform.Find("Visual");
        Transform glow = pickup.transform.Find(HealthPotionVfxSetup.GlowObjectName);
        pickup.EditorAssign(
            flow,
            visual != null ? visual.gameObject : null,
            glow != null ? glow.gameObject : null);
        EditorUtility.SetDirty(pickup);
    }

    static void EnsureFolder(string path)
    {
        string[] parts = path.Split('/');
        string current = parts[0];
        for (int index = 1; index < parts.Length; index++)
        {
            string next = current + "/" + parts[index];
            if (!AssetDatabase.IsValidFolder(next))
                AssetDatabase.CreateFolder(current, parts[index]);
            current = next;
        }
    }

    static GameObject FindRoot(Scene scene, string name)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == name)
                return root;
        }
        return null;
    }
}
