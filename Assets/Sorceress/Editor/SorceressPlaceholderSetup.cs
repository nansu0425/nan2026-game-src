using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Creates a temporary Sorceress visual from the Dark Knight mesh while
/// keeping the character definition and future skill implementation separate.
/// The generated prefab deliberately contains no warrior weapon, combat, or
/// skill VFX components.
/// </summary>
public static class SorceressPlaceholderSetup
{
    public const string PlaceholderPrefabPath =
        "Assets/Sorceress/Prefabs/Placeholder/" +
        "SorceressPlaceholderVisual.prefab";

    const string WarriorVisualPath =
        "Assets/Characters/DarkKnight/Prefabs/Default/" +
        "DarkKnightMalePlayerVisual.prefab";
    const string SorceressDefinitionPath =
        "Assets/Characters/Definitions/Character_Sorceress.asset";
    const string MeteorRockPrefabPath =
        "Assets/Environment/MedCastle/Prefabs/SM_Rock9.prefab";
    const string MeteorCastClipPath =
        "Assets/Animations/Attack/Roar_Combo1Hands.anim";
    const string PlaceholderAssetFolder =
        "Assets/Sorceress/Prefabs/Placeholder";
    const string FireBoltAssetFolder =
        "Assets/Sorceress/Resources/VFX/FireBolt/Materials";
    const string FireBoltCoreMaterialPath =
        FireBoltAssetFolder + "/M_SorceressFireBolt_Core.mat";
    const string FireBoltShellMaterialPath =
        FireBoltAssetFolder + "/M_SorceressFireBolt_Shell.mat";
    const string FireBoltTrailMaterialPath =
        FireBoltAssetFolder + "/M_SorceressFireBolt_Trail.mat";
    const string FireBoltProjectileTrailMaterialPath =
        FireBoltAssetFolder + "/M_SorceressFireBolt_ProjectileTrail.mat";
    const string ImportedVefectsRoot =
        "Assets/Sorceress/Resources/VFX/FireBolt/Imported/Vefects";
    const string VefectsFireMaterialPath =
        ImportedVefectsRoot + "/Materials/M_VFX_Fire_01.mat";
    const string VefectsBurningHitPrefabPath =
        ImportedVefectsRoot + "/Particles/" +
        "VFX_Fire_01_Small_Simple.prefab";
    const string GeneratedFireTrailTexturePath =
        "Assets/Sorceress/Resources/VFX/FireBolt/Textures/" +
        "T_FireBoltTrail_Generated.png";
    const string GeneratedFireNoiseTexturePath =
        "Assets/Sorceress/Resources/VFX/FireBolt/Textures/" +
        "T_FireBoltNoise_Generated.png";
    const string VefectsGlowMaterialPath =
        ImportedVefectsRoot + "/Materials/M_VFX_Glow_01.mat";
    const string VefectsEmberMaterialPath =
        ImportedVefectsRoot + "/Materials/M_VFX_Ashes_01.mat";
    const string VefectsSmokeMaterialPath =
        ImportedVefectsRoot + "/Materials/M_VFX_Smoke_01.mat";
    const string FireBoltShaderName =
        "NAN2026/VFX/SorceressFireBolt";
    const string FireBoltTrailShaderName =
        "NAN2026/VFX/SorceressFireBoltTrail";
    const float WarriorVisualGroundOffset = -0.96445894f;

    [MenuItem("NAN2026/Characters/Build Sorceress Placeholder")]
    public static void Build()
    {
        GameObject warriorPrefab =
            AssetDatabase.LoadAssetAtPath<GameObject>(WarriorVisualPath);
        CharacterDefinition definition =
            AssetDatabase.LoadAssetAtPath<CharacterDefinition>(
                SorceressDefinitionPath);
        GameObject meteorRockPrefab =
            AssetDatabase.LoadAssetAtPath<GameObject>(MeteorRockPrefabPath);
        AnimationClip meteorCastClip =
            AssetDatabase.LoadAssetAtPath<AnimationClip>(
                MeteorCastClipPath);
        if (warriorPrefab == null)
        {
            throw new InvalidOperationException(
                $"Warrior visual was not found at {WarriorVisualPath}.");
        }

        if (definition == null)
        {
            throw new InvalidOperationException(
                "Character_Sorceress.asset was not found.");
        }
        if (meteorRockPrefab == null || meteorCastClip == null)
        {
            throw new InvalidOperationException(
                "Sorceress Meteor source mesh or cast clip was not found.");
        }

        MeshFilter meteorRockFilter =
            meteorRockPrefab.GetComponentInChildren<MeshFilter>(true);
        MeshRenderer meteorRockRenderer =
            meteorRockPrefab.GetComponentInChildren<MeshRenderer>(true);
        if (meteorRockFilter == null ||
            meteorRockFilter.sharedMesh == null ||
            meteorRockRenderer == null ||
            meteorRockRenderer.sharedMaterial == null)
        {
            throw new InvalidOperationException(
                "SM_Rock9 does not contain a reusable mesh and material.");
        }

        EnsureFolder(PlaceholderAssetFolder);
        EnsureFolder(FireBoltAssetFolder);
        Material coreMaterial = CreateFireBoltCoreMaterial();
        Material shellMaterial = CreateFireBoltShellMaterial();
        Material trailMaterial = CreateFireBoltTrailMaterial();
        Material projectileTrailMaterial =
            CreateFireBoltProjectileTrailMaterial();
        GameObject burningHitPrefab =
            AssetDatabase.LoadAssetAtPath<GameObject>(
                VefectsBurningHitPrefabPath);
        if (burningHitPrefab == null)
        {
            throw new InvalidOperationException(
                "Required Vefects burning hit prefab was not found at " +
                VefectsBurningHitPrefabPath + ".");
        }
        Material flameParticleMaterial = LoadRequiredMaterial(
            VefectsFireMaterialPath);
        Material glowParticleMaterial = LoadRequiredMaterial(
            VefectsGlowMaterialPath);
        Material emberParticleMaterial = LoadRequiredMaterial(
            VefectsEmberMaterialPath);
        Material smokeParticleMaterial = LoadRequiredMaterial(
            VefectsSmokeMaterialPath);

        GameObject instance =
            (GameObject)PrefabUtility.InstantiatePrefab(warriorPrefab);
        try
        {
            PrefabUtility.UnpackPrefabInstance(
                instance,
                PrefabUnpackMode.Completely,
                InteractionMode.AutomatedAction);
            instance.name = "SorceressPlaceholderVisual";
            instance.transform.SetPositionAndRotation(
                Vector3.zero,
                Quaternion.identity);
            instance.transform.localScale = Vector3.one;

            RemoveWeapon(instance.transform);
            int removedWarriorComponents =
                RemoveWarriorSkillComponents(instance);
            ConfigureLocomotionOnly(instance, meteorCastClip);
            ConfigureFireBolt(
                instance,
                coreMaterial,
                shellMaterial,
                projectileTrailMaterial,
                burningHitPrefab,
                flameParticleMaterial,
                glowParticleMaterial,
                emberParticleMaterial,
                smokeParticleMaterial);
            ConfigureMeteor(
                instance,
                meteorRockFilter.sharedMesh,
                meteorRockRenderer.sharedMaterial,
                coreMaterial,
                shellMaterial,
                trailMaterial);
            ConfigureChainLightning(instance);
            ConfigureIceNova(instance);

            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(
                instance,
                PlaceholderPrefabPath);
            if (prefab == null)
            {
                throw new InvalidOperationException(
                    "Failed to save the Sorceress placeholder prefab.");
            }

            ConfigureDefinition(definition, prefab);
            Validate(prefab, definition);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log(
                "[SorceressPlaceholderSetup] PASS — Dark Knight visual " +
                $"isolated for Sorceress; removed " +
                $"{removedWarriorComponents} warrior skill components.");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(instance);
        }
    }

    static void RemoveWeapon(Transform root)
    {
        Transform socket = FindDescendant(root, "RightHandSwordSocket");
        if (socket != null)
        {
            UnityEngine.Object.DestroyImmediate(socket.gameObject);
            return;
        }

        Transform sword = FindDescendant(root, "DarkKnightSword");
        if (sword != null)
            UnityEngine.Object.DestroyImmediate(sword.gameObject);
    }

    static int RemoveWarriorSkillComponents(GameObject root)
    {
        MonoBehaviour[] behaviours =
            root.GetComponentsInChildren<MonoBehaviour>(true);
        int removed = 0;
        foreach (MonoBehaviour behaviour in behaviours)
        {
            if (behaviour == null ||
                behaviour is MannyMarkerSyncedLocomotion ||
                behaviour is DarkKnightRollClothController)
            {
                continue;
            }

            if (!behaviour.GetType().Name.StartsWith(
                    "DarkKnight",
                    StringComparison.Ordinal))
            {
                continue;
            }

            UnityEngine.Object.DestroyImmediate(behaviour);
            removed++;
        }

        return removed;
    }

    static void ConfigureLocomotionOnly(
        GameObject root,
        AnimationClip meteorCastClip)
    {
        MannyMarkerSyncedLocomotion locomotion =
            root.GetComponent<MannyMarkerSyncedLocomotion>();
        if (locomotion == null)
        {
            throw new InvalidOperationException(
                "MannyMarkerSyncedLocomotion was not found on the clone.");
        }

        locomotion.Configure(
            locomotion.SyncProfile,
            locomotion.RollClips,
            Array.Empty<AnimationClip>(),
            meteorCastClip);
        EditorUtility.SetDirty(locomotion);
    }

    static void ConfigureFireBolt(
        GameObject root,
        Material coreMaterial,
        Material shellMaterial,
        Material trailMaterial,
        GameObject burningHitPrefab,
        Material flameParticleMaterial,
        Material glowParticleMaterial,
        Material emberParticleMaterial,
        Material smokeParticleMaterial)
    {
        SorceressFireBoltSkill skill =
            root.GetComponent<SorceressFireBoltSkill>();
        if (skill == null)
            skill = root.AddComponent<SorceressFireBoltSkill>();

        skill.Configure(
            coreMaterial,
            shellMaterial,
            trailMaterial,
            burningHitPrefab,
            flameParticleMaterial,
            glowParticleMaterial,
            emberParticleMaterial,
            smokeParticleMaterial);
        EditorUtility.SetDirty(skill);
    }

    static void ConfigureMeteor(
        GameObject root,
        Mesh meteorMesh,
        Material meteorRockMaterial,
        Material coreMaterial,
        Material shellMaterial,
        Material trailMaterial)
    {
        SorceressMeteorSkill skill =
            root.GetComponent<SorceressMeteorSkill>();
        if (skill == null)
            skill = root.AddComponent<SorceressMeteorSkill>();

        skill.Configure(
            meteorMesh,
            meteorRockMaterial,
            coreMaterial,
            shellMaterial,
            trailMaterial);
        EditorUtility.SetDirty(skill);
    }

    static void ConfigureChainLightning(GameObject root)
    {
        SorceressChainLightningCombat skill =
            root.GetComponent<SorceressChainLightningCombat>();
        if (skill == null)
            skill = root.AddComponent<SorceressChainLightningCombat>();

        EditorUtility.SetDirty(skill);
    }

    static void ConfigureIceNova(GameObject root)
    {
        SorceressIceNovaSkill skill =
            root.GetComponent<SorceressIceNovaSkill>();
        if (skill == null)
            skill = root.AddComponent<SorceressIceNovaSkill>();

        EditorUtility.SetDirty(skill);
    }

    static void ConfigureDefinition(
        CharacterDefinition definition,
        GameObject prefab)
    {
        SerializedObject serialized = new(definition);
        serialized.FindProperty("implemented").boolValue = true;
        serialized.FindProperty("visualPrefab").objectReferenceValue = prefab;
        serialized.FindProperty("visualLocalPosition").vector3Value =
            new Vector3(0f, WarriorVisualGroundOffset, 0f);
        serialized.FindProperty("visualLocalEulerAngles").vector3Value =
            Vector3.zero;
        serialized.FindProperty("visualLocalScale").vector3Value =
            Vector3.one;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(definition);
    }

    static void Validate(
        GameObject prefab,
        CharacterDefinition definition)
    {
        Animator animator = prefab.GetComponent<Animator>();
        MannyMarkerSyncedLocomotion locomotion =
            prefab.GetComponent<MannyMarkerSyncedLocomotion>();
        SorceressFireBoltSkill fireBolt =
            prefab.GetComponent<SorceressFireBoltSkill>();
        SorceressMeteorSkill meteor =
            prefab.GetComponent<SorceressMeteorSkill>();
        SorceressChainLightningCombat chainLightning =
            prefab.GetComponent<SorceressChainLightningCombat>();
        SorceressIceNovaSkill iceNova =
            prefab.GetComponent<SorceressIceNovaSkill>();
        Renderer[] renderers =
            prefab.GetComponentsInChildren<Renderer>(true);
        bool hasForbiddenWarriorComponent =
            prefab.GetComponentsInChildren<MonoBehaviour>(true).Any(
                behaviour =>
                    behaviour != null &&
                    behaviour is not DarkKnightRollClothController &&
                    behaviour.GetType().Name.StartsWith(
                        "DarkKnight",
                        StringComparison.Ordinal));

        if (animator == null ||
            locomotion == null ||
            !locomotion.SyncProfile.IsValid ||
            !locomotion.HasValidRollClips ||
            locomotion.HasValidAttackClips ||
            !locomotion.HasValidRoarClip ||
            fireBolt == null ||
            !fireBolt.HasValidVisuals ||
            meteor == null ||
            !meteor.HasValidVisuals ||
            chainLightning == null ||
            iceNova == null ||
            renderers.Length == 0 ||
            hasForbiddenWarriorComponent ||
            FindDescendant(prefab.transform, "DarkKnightSword") != null ||
            FindDescendant(prefab.transform, "RightHandSwordSocket") != null ||
            !definition.IsSelectable ||
            definition.VisualPrefab != prefab)
        {
            throw new InvalidOperationException(
                "The generated Sorceress placeholder is not isolated from " +
                "the Warrior skill setup.");
        }
    }

    static Material CreateFireBoltCoreMaterial()
    {
        Material material = CreateOrLoadMaterial(
            FireBoltCoreMaterialPath,
            FireBoltShaderName);
        material.SetTexture(
            "_NoiseTex",
            LoadRequiredTexture(GeneratedFireNoiseTexturePath));
        material.SetColor(
            "_CoreColor",
            new Color(4f, 0.85f, 0.07f, 1f));
        material.SetColor(
            "_EdgeColor",
            new Color(1.35f, 0.018f, 0.002f, 1f));
        material.SetFloat("_Intensity", 1.35f);
        material.SetFloat("_Opacity", 1f);
        material.SetFloat("_NoiseScale", 9f);
        material.SetFloat("_NoiseStrength", 0.22f);
        material.SetFloat("_ScrollSpeed", 2.6f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material CreateFireBoltShellMaterial()
    {
        Material material = CreateOrLoadMaterial(
            FireBoltShellMaterialPath,
            FireBoltShaderName);
        material.SetTexture(
            "_NoiseTex",
            LoadRequiredTexture(GeneratedFireNoiseTexturePath));
        material.SetColor(
            "_CoreColor",
            new Color(2.5f, 0.18f, 0.008f, 1f));
        material.SetColor(
            "_EdgeColor",
            new Color(1.1f, 0.006f, 0.001f, 1f));
        material.SetFloat("_Intensity", 0.8f);
        material.SetFloat("_Opacity", 0.48f);
        material.SetFloat("_NoiseScale", 14f);
        material.SetFloat("_NoiseStrength", 0.5f);
        material.SetFloat("_ScrollSpeed", -3.2f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material CreateFireBoltTrailMaterial()
    {
        Material material = CreateOrLoadMaterial(
            FireBoltTrailMaterialPath,
            FireBoltTrailShaderName);
        material.SetColor(
            "_Color",
            new Color(2.6f, 0.1f, 0.004f, 1f));
        material.SetFloat("_ProjectileStyle", 0f);
        material.SetFloat("_Intensity", 1.45f);
        material.SetFloat("_NoiseScale", 20f);
        material.SetFloat("_ScrollSpeed", 3.5f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material CreateFireBoltProjectileTrailMaterial()
    {
        Material material = CreateOrLoadMaterial(
            FireBoltProjectileTrailMaterialPath,
            FireBoltTrailShaderName);
        material.SetColor(
            "_Color",
            new Color(2.6f, 0.1f, 0.004f, 1f));
        Texture2D fireTrail = AssetDatabase.LoadAssetAtPath<Texture2D>(
            GeneratedFireTrailTexturePath);
        Texture2D fireNoise = AssetDatabase.LoadAssetAtPath<Texture2D>(
            GeneratedFireNoiseTexturePath);
        if (fireTrail == null || fireNoise == null)
        {
            throw new InvalidOperationException(
                "Generated FireBolt trail or noise texture was not found.");
        }
        material.SetTexture("_TrailTex", fireTrail);
        material.SetTexture("_NoiseTex", fireNoise);
        material.SetFloat("_ProjectileStyle", 1f);
        material.SetFloat("_Intensity", 1.45f);
        material.SetFloat("_NoiseScale", 20f);
        material.SetFloat("_ScrollSpeed", 3.5f);
        material.SetFloat("_NoiseTiling", 2.1f);
        material.SetFloat("_NoiseSpeed", 0.85f);
        material.SetFloat("_Distortion", 0.72f);
        material.SetFloat("_Erosion", 0.16f);
        material.SetFloat("_FlowSpeed", 0.8f);
        material.SetFloat("_FlowTiling", 1.65f);
        material.SetFloat("_FlowStrength", 0.85f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material CreateOrLoadMaterial(
        string assetPath,
        string shaderName)
    {
        Shader shader = Shader.Find(shaderName);
        if (shader == null)
        {
            throw new InvalidOperationException(
                $"Shader '{shaderName}' was not found.");
        }

        Material material =
            AssetDatabase.LoadAssetAtPath<Material>(assetPath);
        if (material == null)
        {
            material = new Material(shader)
            {
                name = System.IO.Path.GetFileNameWithoutExtension(assetPath)
            };
            AssetDatabase.CreateAsset(material, assetPath);
        }
        else if (material.shader != shader)
        {
            material.shader = shader;
        }

        return material;
    }

    static Material LoadRequiredMaterial(string assetPath)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
        if (material == null)
        {
            throw new InvalidOperationException(
                $"Required Sorceress VFX material was not found at " +
                $"{assetPath}.");
        }

        return material;
    }

    static Texture2D LoadRequiredTexture(string assetPath)
    {
        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        if (texture == null)
        {
            throw new InvalidOperationException(
                $"Required Sorceress VFX texture was not found at " +
                $"{assetPath}.");
        }

        return texture;
    }

    static Transform FindDescendant(Transform root, string objectName)
    {
        if (root.name == objectName)
            return root;

        for (int index = 0; index < root.childCount; index++)
        {
            Transform found =
                FindDescendant(root.GetChild(index), objectName);
            if (found != null)
                return found;
        }

        return null;
    }

    static void EnsureFolder(string folderPath)
    {
        string[] parts = folderPath.Replace('\\', '/').Split('/');
        string current = parts[0];
        for (int index = 1; index < parts.Length; index++)
        {
            string next = current + "/" + parts[index];
            if (!AssetDatabase.IsValidFolder(next))
                AssetDatabase.CreateFolder(current, parts[index]);
            current = next;
        }
    }
}
