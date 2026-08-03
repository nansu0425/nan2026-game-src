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
    const string IceNovaCastClipPath =
        "Assets/Characters/Sorceress/Animations/Default/" +
        "Sorceress@CastSpell2H01.fbx";
    const string MeteorVfxFolder =
        "Assets/Sorceress/Resources/VFX/Meteor";
    const string MeteorMaterialFolder = MeteorVfxFolder + "/Materials";
    const string MeteorTextureFolder = MeteorVfxFolder + "/Textures";
    const string MeteorImportedTextureFolder =
        MeteorVfxFolder + "/Imported/P_Fire_Big/Textures";
    const string MeteorRockTexturePath =
        MeteorTextureFolder + "/T_MeteorRock_Generated.png";
    const string MeteorMagicCircleTexturePath =
        MeteorTextureFolder + "/T_MeteorMagicCircle_Generated.png";
    const string MeteorSmokeTexturePath =
        MeteorImportedTextureFolder + "/T_Smoke_A.png";
    const string MeteorFireTexturePath =
        MeteorImportedTextureFolder + "/T_Fire_F.png";
    const string MeteorEmberTexturePath =
        MeteorImportedTextureFolder + "/T_Flare_A.png";
    const string MeteorSmokeGTexturePath =
        MeteorImportedTextureFolder + "/T_Smoke_G.png";
    const string MeteorSmokeWispTexturePath =
        MeteorImportedTextureFolder + "/T_Smoke_Wisp.png";
    const string MeteorRockMaterialPath =
        MeteorMaterialFolder + "/M_SorceressMeteor_Rock.mat";
    const string MeteorCoreMaterialPath =
        MeteorMaterialFolder + "/M_SorceressMeteor_Core.mat";
    const string MeteorShellMaterialPath =
        MeteorMaterialFolder + "/M_SorceressMeteor_Shell.mat";
    const string MeteorMagicCircleMaterialPath =
        MeteorMaterialFolder + "/M_SorceressMeteor_MagicCircle.mat";
    const string MeteorSmokeMaterialPath =
        MeteorMaterialFolder + "/M_SorceressMeteor_Smoke.mat";
    const string MeteorFireMaterialPath =
        MeteorMaterialFolder + "/M_SorceressMeteor_Fire.mat";
    const string MeteorEmberMaterialPath =
        MeteorMaterialFolder + "/M_SorceressMeteor_Ember.mat";
    const string MeteorSmokeGMaterialPath =
        MeteorMaterialFolder + "/M_SorceressMeteor_Smoke_G.mat";
    const string MeteorSmokeWispMaterialPath =
        MeteorMaterialFolder + "/M_SorceressMeteor_Smoke_Wisp.mat";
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
    const string MeteorRockShaderName =
        "NAN2026/VFX/SorceressMeteorRock";
    const string MeteorSmokeShaderName =
        "NAN2026/VFX/SorceressMeteorSmoke";
    const string MeteorAdditiveShaderName =
        "NAN2026/VFX/SorceressMeteorAdditive";
    const string MeteorMagicCircleShaderName =
        "NAN2026/VFX/SorceressMeteorMagicCircle";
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
        AnimationClip iceNovaCastClip =
            AssetDatabase.LoadAllAssetsAtPath(
                    IceNovaCastClipPath)
                .OfType<AnimationClip>()
                .FirstOrDefault(
                    clip => clip.name == "Sorceress@CastSpell2H01");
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
        if (meteorRockPrefab == null ||
            meteorCastClip == null ||
            iceNovaCastClip == null)
        {
            throw new InvalidOperationException(
                "Sorceress Meteor source mesh or required cast clip was not found.");
        }

        MeshFilter meteorRockFilter =
            meteorRockPrefab.GetComponentInChildren<MeshFilter>(true);
        MeshRenderer meteorRockRenderer =
            meteorRockPrefab.GetComponentInChildren<MeshRenderer>(true);
        Mesh[] meteorRockMeshes = meteorRockPrefab
            .GetComponentsInChildren<MeshFilter>(true)
            .Select(filter => filter.sharedMesh)
            .Where(mesh => mesh != null)
            .Distinct()
            .ToArray();
        Mesh impactLargeRockMesh = meteorRockMeshes.FirstOrDefault(
            mesh => mesh.name.EndsWith(
                "_LOD2",
                StringComparison.OrdinalIgnoreCase));
        Mesh impactFragmentRockMesh = meteorRockMeshes.FirstOrDefault(
            mesh => mesh.name.EndsWith(
                "_LOD3",
                StringComparison.OrdinalIgnoreCase));
        if (meteorRockFilter == null ||
            meteorRockFilter.sharedMesh == null ||
            meteorRockRenderer == null ||
            meteorRockRenderer.sharedMaterial == null ||
            impactLargeRockMesh == null ||
            impactFragmentRockMesh == null)
        {
            throw new InvalidOperationException(
                "SM_Rock9 does not contain a reusable mesh and material.");
        }

        EnsureFolder(PlaceholderAssetFolder);
        EnsureFolder(FireBoltAssetFolder);
        EnsureFolder(MeteorMaterialFolder);
        ConfigureMeteorTextureImporters();
        Material coreMaterial = CreateFireBoltCoreMaterial();
        Material shellMaterial = CreateFireBoltShellMaterial();
        Material projectileTrailMaterial =
            CreateFireBoltProjectileTrailMaterial();
        Material meteorRockMaterial = CreateMeteorRockMaterial();
        Material meteorCoreMaterial = CreateMeteorCoreMaterial();
        Material meteorShellMaterial = CreateMeteorShellMaterial();
        Material meteorMagicCircleMaterial =
            CreateMeteorMagicCircleMaterial();
        Material meteorSmokeMaterial = CreateMeteorSmokeMaterial();
        CreateMeteorSmokeVariantMaterials();
        Material meteorFireMaterial = CreateMeteorFireMaterial();
        Material meteorEmberMaterial = CreateMeteorEmberMaterial();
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
                impactLargeRockMesh,
                impactFragmentRockMesh,
                meteorRockMaterial,
                meteorRockRenderer.sharedMaterial,
                meteorCoreMaterial,
                meteorShellMaterial,
                meteorMagicCircleMaterial,
                meteorSmokeMaterial,
                meteorFireMaterial,
                meteorEmberMaterial);
            ConfigureChainLightning(instance);
            ConfigureIceNova(instance, iceNovaCastClip);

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
        MonoBehaviour[] dependentAudio =
            root.GetComponentsInChildren<MonoBehaviour>(true);
        foreach (MonoBehaviour behaviour in dependentAudio)
        {
            if (behaviour is PlayerAttackAudio or
                PlayerSkillAudio or
                PlayerVoiceAudio)
            {
                UnityEngine.Object.DestroyImmediate(behaviour);
            }
        }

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
        locomotion.ConfigureRoarPlayback(
            playbackEndFrame: 64,
            playbackDuration: 1.5f,
            acceleratedEndFrame: 0,
            earlySpeedMultiplier: 1f);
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
        Mesh impactLargeRockMesh,
        Mesh impactFragmentRockMesh,
        Material meteorRockMaterial,
        Material impactRockMaterial,
        Material coreMaterial,
        Material shellMaterial,
        Material magicCircleMaterial,
        Material smokeMaterial,
        Material meteorFireMaterial,
        Material emberMaterial)
    {
        SorceressMeteorSkill skill =
            root.GetComponent<SorceressMeteorSkill>();
        if (skill == null)
            skill = root.AddComponent<SorceressMeteorSkill>();

        skill.Configure(
            meteorMesh,
            meteorRockMaterial,
            impactRockMaterial,
            coreMaterial,
            shellMaterial,
            magicCircleMaterial,
            smokeMaterial,
            meteorFireMaterial,
            emberMaterial);
        skill.ConfigureImpactRockMeshes(
            impactLargeRockMesh,
            impactFragmentRockMesh);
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

    static void ConfigureIceNova(
        GameObject root,
        AnimationClip castAnimationClip)
    {
        SorceressIceNovaSkill skill =
            root.GetComponent<SorceressIceNovaSkill>();
        if (skill == null)
            skill = root.AddComponent<SorceressIceNovaSkill>();

        skill.ConfigureCastAnimation(castAnimationClip);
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
            !iceNova.HasValidCastAnimation ||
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

    static void ConfigureMeteorTextureImporters()
    {
        ConfigureMeteorTextureImporter(
            MeteorRockTexturePath,
            TextureWrapMode.Repeat,
            anisoLevel: 4,
            useSourceAlpha: false,
            sRgb: true,
            maxTextureSize: 1024,
            webGlMaxTextureSize: 1024,
            compression: TextureImporterCompression.CompressedHQ);
        ConfigureMeteorTextureImporter(
            MeteorMagicCircleTexturePath,
            TextureWrapMode.Clamp,
            anisoLevel: 0,
            useSourceAlpha: true,
            sRgb: false,
            maxTextureSize: 1024,
            webGlMaxTextureSize: 1024,
            compression: TextureImporterCompression.CompressedHQ);
        ConfigureMeteorTextureImporter(
            MeteorSmokeTexturePath,
            TextureWrapMode.Clamp,
            anisoLevel: 0,
            useSourceAlpha: true,
            sRgb: true,
            maxTextureSize: 4096,
            webGlMaxTextureSize: 2048,
            compression: TextureImporterCompression.CompressedHQ);
        ConfigureMeteorTextureImporter(
            MeteorFireTexturePath,
            TextureWrapMode.Clamp,
            anisoLevel: 0,
            useSourceAlpha: false,
            sRgb: true,
            maxTextureSize: 512,
            webGlMaxTextureSize: 512,
            compression: TextureImporterCompression.CompressedHQ);
        ConfigureMeteorTextureImporter(
            MeteorEmberTexturePath,
            TextureWrapMode.Clamp,
            anisoLevel: 0,
            useSourceAlpha: false,
            sRgb: true,
            maxTextureSize: 128,
            webGlMaxTextureSize: 128,
            compression: TextureImporterCompression.CompressedHQ);
        ConfigureMeteorTextureImporter(
            MeteorSmokeGTexturePath,
            TextureWrapMode.Clamp,
            anisoLevel: 0,
            useSourceAlpha: true,
            sRgb: true,
            maxTextureSize: 2048,
            webGlMaxTextureSize: 1024,
            compression: TextureImporterCompression.CompressedHQ);
        ConfigureMeteorTextureImporter(
            MeteorSmokeWispTexturePath,
            TextureWrapMode.Clamp,
            anisoLevel: 0,
            useSourceAlpha: true,
            sRgb: true,
            maxTextureSize: 1024,
            webGlMaxTextureSize: 1024,
            compression: TextureImporterCompression.CompressedHQ);
    }

    static void ConfigureMeteorTextureImporter(
        string assetPath,
        TextureWrapMode wrapMode,
        int anisoLevel,
        bool useSourceAlpha,
        bool sRgb,
        int maxTextureSize,
        int webGlMaxTextureSize,
        TextureImporterCompression compression)
    {
        TextureImporter importer =
            AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (importer == null)
        {
            throw new InvalidOperationException(
                $"Generated Meteor texture was not found at {assetPath}.");
        }

        bool changed = false;
        changed |= SetIfDifferent(
            importer.textureType,
            TextureImporterType.Default,
            value => importer.textureType = value);
        changed |= SetIfDifferent(
            importer.textureShape,
            TextureImporterShape.Texture2D,
            value => importer.textureShape = value);
        changed |= SetIfDifferent(
            importer.wrapMode,
            wrapMode,
            value => importer.wrapMode = value);
        changed |= SetIfDifferent(
            importer.filterMode,
            FilterMode.Trilinear,
            value => importer.filterMode = value);
        changed |= SetIfDifferent(
            importer.alphaSource,
            useSourceAlpha
                ? TextureImporterAlphaSource.FromInput
                : TextureImporterAlphaSource.None,
            value => importer.alphaSource = value);
        changed |= SetIfDifferent(
            importer.alphaIsTransparency,
            false,
            value => importer.alphaIsTransparency = value);
        changed |= SetIfDifferent(
            importer.anisoLevel,
            anisoLevel,
            value => importer.anisoLevel = value);
        if (importer.sRGBTexture != sRgb)
        {
            importer.sRGBTexture = sRgb;
            changed = true;
        }
        if (!importer.mipmapEnabled)
        {
            importer.mipmapEnabled = true;
            changed = true;
        }
        if (importer.isReadable)
        {
            importer.isReadable = false;
            changed = true;
        }
        if (importer.maxTextureSize != maxTextureSize)
        {
            importer.maxTextureSize = maxTextureSize;
            changed = true;
        }
        if (importer.textureCompression != compression)
        {
            importer.textureCompression = compression;
            changed = true;
        }

        TextureImporterPlatformSettings webGlSettings =
            importer.GetPlatformTextureSettings("WebGL");
        bool overrideWebGl = webGlMaxTextureSize < maxTextureSize;
        if (webGlSettings.overridden != overrideWebGl ||
            webGlSettings.maxTextureSize != webGlMaxTextureSize ||
            webGlSettings.textureCompression != compression)
        {
            webGlSettings.overridden = overrideWebGl;
            webGlSettings.maxTextureSize = webGlMaxTextureSize;
            webGlSettings.textureCompression = compression;
            importer.SetPlatformTextureSettings(webGlSettings);
            changed = true;
        }

        if (changed)
            importer.SaveAndReimport();
    }

    static bool SetIfDifferent<T>(
        T current,
        T expected,
        Action<T> setter)
    {
        if (Equals(current, expected))
            return false;
        setter(expected);
        return true;
    }

    static Material CreateMeteorRockMaterial()
    {
        Material material = CreateOrLoadMaterial(
            MeteorRockMaterialPath,
            MeteorRockShaderName);
        material.SetTexture(
            "_BaseMap",
            LoadRequiredTexture(MeteorRockTexturePath));
        material.SetColor(
            "_RockTint",
            new Color(3.8f, 1.65f, 0.22f, 1f));
        material.SetFloat("_SurfaceEmission", 1.35f);
        material.SetColor(
            "_LavaTint",
            new Color(4.2f, 1.05f, 0.045f, 1f));
        material.SetFloat("_EmissionIntensity", 2.4f);
        material.SetFloat("_HeatThreshold", 0.38f);
        material.SetFloat("_FlickerAmount", 0.08f);
        material.SetFloat("_FlickerSpeed", 5.5f);
        material.SetFloat("_RockTiling", 0.72f);
        material.SetFloat("_TriplanarSharpness", 5f);
        material.SetFloat("_AmbientStrength", 0.2f);
        material.SetFloat("_CavityStrength", 0.42f);
        material.SetFloat("_Roughness", 0.78f);
        material.SetFloat("_RimStrength", 0.14f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material CreateMeteorCoreMaterial()
    {
        Material material = CreateOrLoadMaterial(
            MeteorCoreMaterialPath,
            FireBoltShaderName);
        material.SetTexture(
            "_NoiseTex",
            LoadRequiredTexture(GeneratedFireNoiseTexturePath));
        material.SetColor(
            "_CoreColor",
            new Color(6.5f, 4.2f, 0.9f, 1f));
        material.SetColor(
            "_EdgeColor",
            new Color(4.2f, 1.05f, 0.045f, 1f));
        material.SetFloat("_Intensity", 0.82f);
        material.SetFloat("_Opacity", 0.72f);
        material.SetFloat("_NoiseScale", 9f);
        material.SetFloat("_NoiseStrength", 0.28f);
        material.SetFloat("_ScrollSpeed", 2.6f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material CreateMeteorMagicCircleMaterial()
    {
        Material material = CreateOrLoadMaterial(
            MeteorMagicCircleMaterialPath,
            MeteorMagicCircleShaderName);
        material.SetTexture(
            "_BaseMap",
            LoadRequiredTexture(MeteorMagicCircleTexturePath));
        material.SetColor(
            "_Color",
            new Color(1.55f, 0.055f, 0.006f, 1f));
        material.SetFloat("_Intensity", 3.4f);
        material.SetFloat("_Opacity", 1f);
        material.SetFloat("_OuterAngle", 0f);
        material.SetFloat("_InnerAngle", 0f);
        material.SetVector(
            "_OuterBand",
            new Vector4(0.386f, 0.445f, 0.003f, 0f));
        material.SetVector(
            "_InnerBand",
            new Vector4(0.284f, 0.329f, 0.003f, 0f));
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material CreateMeteorShellMaterial()
    {
        Material material = CreateOrLoadMaterial(
            MeteorShellMaterialPath,
            FireBoltShaderName);
        material.SetTexture(
            "_NoiseTex",
            LoadRequiredTexture(GeneratedFireNoiseTexturePath));
        material.SetColor(
            "_CoreColor",
            new Color(4.2f, 1.05f, 0.045f, 1f));
        material.SetColor(
            "_EdgeColor",
            new Color(1.55f, 0.075f, 0.003f, 1f));
        material.SetFloat("_Intensity", 0.65f);
        material.SetFloat("_Opacity", 0.28f);
        material.SetFloat("_NoiseScale", 14f);
        material.SetFloat("_NoiseStrength", 0.5f);
        material.SetFloat("_ScrollSpeed", -3.2f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material CreateMeteorSmokeMaterial()
    {
        Material material = CreateOrLoadMaterial(
            MeteorSmokeMaterialPath,
            MeteorSmokeShaderName);
        material.SetTexture(
            "_BaseMap",
            LoadRequiredTexture(MeteorSmokeTexturePath));
        material.SetColor("_TintColor", Color.white);
        material.SetFloat("_Brightness", 1f);
        material.SetFloat("_Opacity", 1.24f);
        material.SetFloat("_AlphaCutoff", 0.008f);
        material.SetFloat("_Softness", 0.055f);
        material.SetFloat("_MaskFromLuminance", 0f);
        material.SetColor(
            "_HeatColor",
            new Color(2.4f, 0.035f, 0.002f, 1f));
        material.SetFloat("_HeatIntensity", 2.15f);
        material.SetFloat("_HeatThreshold", 0.18f);
        material.SetFloat("_EmbeddedHeat", 0.32f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static void CreateMeteorSmokeVariantMaterials()
    {
        CreateMeteorSmokeVariantMaterial(
            MeteorSmokeGMaterialPath,
            MeteorSmokeGTexturePath,
            brightness: 1.4f,
            opacity: 1.35f,
            alphaCutoff: 0.004f,
            softness: 0.045f,
            heatColor: new Color(2.15f, 0.03f, 0.002f, 1f),
            heatIntensity: 1.85f,
            heatThreshold: 0.18f,
            embeddedHeat: 0.28f,
            maskFromLuminance: false);
        CreateMeteorSmokeVariantMaterial(
            MeteorSmokeWispMaterialPath,
            MeteorSmokeWispTexturePath,
            brightness: 1f,
            opacity: 1.3f,
            alphaCutoff: 0.003f,
            softness: 0.04f,
            heatColor: new Color(2.1f, 0.03f, 0.002f, 1f),
            heatIntensity: 1.95f,
            heatThreshold: 0.18f,
            embeddedHeat: 0.24f,
            maskFromLuminance: false);
    }

    static void CreateMeteorSmokeVariantMaterial(
        string materialPath,
        string texturePath,
        float brightness,
        float opacity,
        float alphaCutoff,
        float softness,
        Color heatColor,
        float heatIntensity,
        float heatThreshold,
        float embeddedHeat,
        bool maskFromLuminance)
    {
        Material material = CreateOrLoadMaterial(
            materialPath,
            MeteorSmokeShaderName);
        material.SetTexture(
            "_BaseMap",
            LoadRequiredTexture(texturePath));
        material.SetColor("_TintColor", Color.white);
        material.SetFloat("_Brightness", brightness);
        material.SetFloat("_Opacity", opacity);
        material.SetFloat("_AlphaCutoff", alphaCutoff);
        material.SetFloat("_Softness", softness);
        material.SetFloat(
            "_MaskFromLuminance",
            maskFromLuminance ? 1f : 0f);
        material.SetColor("_HeatColor", heatColor);
        material.SetFloat("_HeatIntensity", heatIntensity);
        material.SetFloat("_HeatThreshold", heatThreshold);
        material.SetFloat("_EmbeddedHeat", embeddedHeat);
        EditorUtility.SetDirty(material);
    }

    static Material CreateMeteorFireMaterial()
    {
        Material material = CreateOrLoadMaterial(
            MeteorFireMaterialPath,
            MeteorAdditiveShaderName);
        material.SetTexture(
            "_BaseMap",
            LoadRequiredTexture(MeteorFireTexturePath));
        material.SetColor(
            "_TintColor",
            new Color(1.15f, 0.72f, 0.42f, 1f));
        material.SetFloat("_Intensity", 1.65f);
        material.SetFloat("_Opacity", 0.9f);
        material.SetFloat("_BlackCutoff", 0.01f);
        material.SetFloat("_Softness", 0.09f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material CreateMeteorEmberMaterial()
    {
        Material material = CreateOrLoadMaterial(
            MeteorEmberMaterialPath,
            MeteorAdditiveShaderName);
        material.SetTexture(
            "_BaseMap",
            LoadRequiredTexture(MeteorEmberTexturePath));
        material.SetColor(
            "_TintColor",
            new Color(1.55f, 0.26f, 0.018f, 1f));
        material.SetFloat("_Intensity", 2.8f);
        material.SetFloat("_Opacity", 0.82f);
        material.SetFloat("_BlackCutoff", 0.025f);
        material.SetFloat("_Softness", 0.08f);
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
