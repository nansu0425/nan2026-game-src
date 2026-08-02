using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

/// <summary>
/// Wires the authored Sorceress model prefab to the gameplay configuration
/// that originally lived on the Dark Knight based placeholder.
/// </summary>
[InitializeOnLoad]
public static class SorceressRuntimeSetup
{
    public const string VisualPrefabPath =
        "Assets/Characters/Sorceress/Prefabs/Default/SorceressVisual.prefab";

    const string LegacyRuntimeTemplatePath =
        "Assets/Sorceress/Prefabs/Placeholder/" +
        "SorceressPlaceholderVisual.prefab";
    const string DefinitionPath =
        "Assets/Characters/Definitions/Character_Sorceress.asset";
    const string MannyLocomotionProfilePath =
        "Assets/Characters/Manny/Animations/Default/Generated/" +
        "FMCBaseLocomotion/MannyLocomotionSyncProfile.asset";
    const string SorceressLocomotionFolder =
        "Assets/Characters/Sorceress/Animations/Default/Generated";
    const string SorceressLocomotionProfilePath =
        SorceressLocomotionFolder +
        "/SorceressLocomotionSyncProfile.asset";
    const string MixamoAnimationRoot =
        "Assets/Animations/Mixamo";
    const string SorceressRoarClipPath =
        "Assets/Characters/Sorceress/Animations/Default/" +
        "Sorceress@MagicAreaAttack2H01.fbx";
    const string RequestPath =
        "Library/SorceressRuntimeSetup.request";

    static readonly string[] MixamoWalkClipPaths =
    {
        MixamoAnimationRoot + "/Walk/Anim_DKM_Walk_Fwd.anim",
        MixamoAnimationRoot + "/Walk/Anim_DKM_Walk_FwdLeft.anim",
        MixamoAnimationRoot + "/Walk/Anim_DKM_Walk_Left.anim",
        MixamoAnimationRoot + "/Walk/Anim_DKM_Walk_BwdLeft.anim",
        MixamoAnimationRoot + "/Walk/Anim_DKM_Walk_Bwd.anim",
        MixamoAnimationRoot + "/Walk/Anim_DKM_Walk_BwdRight.anim",
        MixamoAnimationRoot + "/Walk/Anim_DKM_Walk_Right.anim",
        MixamoAnimationRoot + "/Walk/Anim_DKM_Walk_FwdRight.anim",
    };

    static readonly string[] MixamoRunClipPaths =
    {
        MixamoAnimationRoot + "/Run/Anim_DKM_Run_Alert_Fwd.anim",
        MixamoAnimationRoot + "/Run/Anim_DKM_Run_Alert_FwdLeft.anim",
        MixamoAnimationRoot + "/Run/Anim_DKM_Run_Alert_FwdRight.anim",
    };

    static readonly string[] MixamoRollClipPaths =
    {
        MixamoAnimationRoot + "/Roll/Roll_Combat_F_0_InPlace.anim",
        MixamoAnimationRoot +
            "/Roll/Roll_Combat_to_Run_F_L_45_InPlace.anim",
        MixamoAnimationRoot +
            "/Roll/Roll_Combat_to_Run_L_InPlace.anim",
        MixamoAnimationRoot + "/Roll/Roll_Combat_B_L_45_InPlace.anim",
        MixamoAnimationRoot + "/Roll/Roll_Combat_B_180_InPlace.anim",
        MixamoAnimationRoot + "/Roll/Roll_Combat_B_R_45_InPlace.anim",
        MixamoAnimationRoot +
            "/Roll/Roll_Combat_to_Run_R_InPlace.anim",
        MixamoAnimationRoot +
            "/Roll/Roll_Combat_to_Run_F_R_45_InPlace.anim",
    };

    static readonly Type[] RuntimeComponentTypes =
    {
        typeof(MannyMarkerSyncedLocomotion),
        typeof(SorceressFireBoltSkill),
        typeof(SorceressMeteorSkill),
        typeof(SorceressChainLightningCombat),
        typeof(SorceressIceNovaSkill),
    };

    static SorceressRuntimeSetup()
    {
        EditorApplication.delayCall += RunRequestedSetup;
    }

    [MenuItem("NAN2026/Characters/Apply Sorceress Runtime Setup")]
    public static void Apply()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(VisualPrefabPath);
        if (root == null)
        {
            throw new FileNotFoundException(
                "Sorceress visual prefab was not found.",
                VisualPrefabPath);
        }

        try
        {
            Configure(root);
            PrefabUtility.SaveAsPrefabAsset(root, VisualPrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        GameObject visualPrefab =
            AssetDatabase.LoadAssetAtPath<GameObject>(VisualPrefabPath);
        CharacterDefinition definition =
            AssetDatabase.LoadAssetAtPath<CharacterDefinition>(
                DefinitionPath);
        if (visualPrefab == null || definition == null)
        {
            throw new MissingReferenceException(
                "Sorceress visual prefab or character definition is missing.");
        }

        ValidateVisualPrefab(visualPrefab);

        SerializedObject serializedDefinition = new(definition);
        serializedDefinition.FindProperty("visualPrefab").objectReferenceValue =
            visualPrefab;
        serializedDefinition.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(definition);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log(
            "[SorceressRuntimeSetup] Character_Sorceress now uses " +
            "Characters/Sorceress/Prefabs/Default/SorceressVisual.");
    }

    /// <summary>
    /// Called by the model/skirt builder before saving so a rebuild does not
    /// strip the playable Sorceress configuration from the visual prefab.
    /// </summary>
    public static void Configure(GameObject root)
    {
        if (root == null)
            throw new ArgumentNullException(nameof(root));

        GameObject template = ResolveRuntimeTemplate();
        if (template == null)
        {
            throw new FileNotFoundException(
                "Sorceress runtime template was not found.",
                LegacyRuntimeTemplatePath);
        }

        Animator targetAnimator = root.GetComponent<Animator>();
        if (targetAnimator == null)
            targetAnimator = root.AddComponent<Animator>();
        Animator templateAnimator = template.GetComponent<Animator>();
        if (templateAnimator == null)
        {
            throw new MissingComponentException(
                "Sorceress runtime template requires an Animator.");
        }

        targetAnimator.runtimeAnimatorController =
            templateAnimator.runtimeAnimatorController;

        for (int index = 0; index < RuntimeComponentTypes.Length; index++)
        {
            CopyComponent(
                template,
                root,
                RuntimeComponentTypes[index]);
        }

        MannyMarkerSyncedLocomotion locomotion =
            root.GetComponent<MannyMarkerSyncedLocomotion>();
        MannyLocomotionSyncProfile locomotionProfile =
            CreateOrUpdateLocomotionProfile();
        AnimationClip[] rollClips = LoadClips(MixamoRollClipPaths);
        AnimationClip roarClip = LoadAnimationClip(SorceressRoarClipPath);
        if (locomotion == null || roarClip == null)
        {
            throw new MissingReferenceException(
                "Sorceress locomotion or class cast animation is missing.");
        }

        locomotion.Configure(
            locomotionProfile,
            rollClips,
            Array.Empty<AnimationClip>(),
            roarClip);
        EditorUtility.SetDirty(locomotion);
    }

    static MannyLocomotionSyncProfile CreateOrUpdateLocomotionProfile()
    {
        MannyLocomotionSyncProfile sourceProfile =
            AssetDatabase.LoadAssetAtPath<MannyLocomotionSyncProfile>(
                MannyLocomotionProfilePath);
        if (sourceProfile == null || !sourceProfile.IsValid)
        {
            throw new InvalidOperationException(
                "The source Manny locomotion sync profile is invalid.");
        }

        EnsureFolder(SorceressLocomotionFolder);
        MannyLocomotionSyncProfile profile =
            AssetDatabase.LoadAssetAtPath<MannyLocomotionSyncProfile>(
                SorceressLocomotionProfilePath);
        if (profile == null)
        {
            profile =
                ScriptableObject.CreateInstance<MannyLocomotionSyncProfile>();
            profile.name = "Sorceress Locomotion Sync Profile";
            AssetDatabase.CreateAsset(
                profile,
                SorceressLocomotionProfilePath);
        }

        profile.Configure(
            LoadAnimationClip(
                MixamoAnimationRoot +
                "/Idle/Manny_Idle_AxisSafe.anim"),
            CreateSyncEntries(
                sourceProfile.WalkClips,
                LoadClips(MixamoWalkClipPaths)),
            CreateSyncEntries(
                sourceProfile.JogClips,
                LoadClips(MixamoRunClipPaths)));
        if (!profile.IsValid)
        {
            throw new InvalidOperationException(
                "Generated Sorceress locomotion sync profile is invalid.");
        }

        EditorUtility.SetDirty(profile);
        return profile;
    }

    static MannyLocomotionSyncClip[] CreateSyncEntries(
        MannyLocomotionSyncClip[] sourceEntries,
        AnimationClip[] targetClips)
    {
        if (sourceEntries == null ||
            targetClips == null ||
            sourceEntries.Length != targetClips.Length)
        {
            throw new InvalidOperationException(
                "Sorceress locomotion clips do not match the sync profile.");
        }

        MannyLocomotionSyncClip[] entries =
            new MannyLocomotionSyncClip[sourceEntries.Length];
        for (int index = 0; index < entries.Length; index++)
        {
            MannyLocomotionSyncClip sourceEntry = sourceEntries[index];
            AnimationClip targetClip = targetClips[index];
            if (sourceEntry == null || targetClip == null)
            {
                throw new MissingReferenceException(
                    $"Sorceress locomotion clip {index} is missing.");
            }

            float sourceDuration =
                Mathf.Max(sourceEntry.Clip.length, 0.01f);
            MannyFootSyncMarker[] sourceMarkers = sourceEntry.Markers;
            MannyFootSyncMarker[] targetMarkers =
                new MannyFootSyncMarker[sourceMarkers.Length];
            for (int markerIndex = 0;
                 markerIndex < targetMarkers.Length;
                 markerIndex++)
            {
                MannyFootSyncMarker marker = sourceMarkers[markerIndex];
                float normalizedTime = marker.Time / sourceDuration;
                targetMarkers[markerIndex] = new MannyFootSyncMarker(
                    marker.Side,
                    normalizedTime * targetClip.length);
            }

            MannyLocomotionSyncClip entry =
                new MannyLocomotionSyncClip();
            entry.Configure(
                targetClip.name,
                targetClip,
                targetMarkers);
            entries[index] = entry;
        }

        return entries;
    }

    static AnimationClip[] LoadClips(string[] paths)
    {
        AnimationClip[] clips = new AnimationClip[paths.Length];
        for (int index = 0; index < paths.Length; index++)
        {
            clips[index] = LoadAnimationClip(paths[index]);
            if (clips[index] == null)
            {
                throw new FileNotFoundException(
                    "Sorceress locomotion clip was not found.",
                    paths[index]);
            }
        }

        return clips;
    }

    static AnimationClip LoadAnimationClip(string path)
    {
        AnimationClip clip =
            AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (clip != null && !clip.name.StartsWith("__preview__"))
            return clip;

        UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(path);
        for (int index = 0; index < assets.Length; index++)
        {
            if (assets[index] is AnimationClip candidate &&
                !candidate.name.StartsWith("__preview__"))
            {
                return candidate;
            }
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
            throw new InvalidOperationException(
                $"Invalid asset folder path: {folderPath}");
        }

        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, folderName);
    }

    static GameObject ResolveRuntimeTemplate()
    {
        // Once configured, the Sorceress prefab is its own source of truth.
        // The old placeholder is only the migration source for a clean clone.
        GameObject currentVisual =
            AssetDatabase.LoadAssetAtPath<GameObject>(VisualPrefabPath);
        if (currentVisual != null &&
            currentVisual.GetComponent<MannyMarkerSyncedLocomotion>() != null)
        {
            return currentVisual;
        }

        return AssetDatabase.LoadAssetAtPath<GameObject>(
            LegacyRuntimeTemplatePath);
    }

    static void ValidateVisualPrefab(GameObject visualPrefab)
    {
        if (visualPrefab.GetComponent<Animator>() == null ||
            visualPrefab.GetComponentInChildren<SkinnedMeshRenderer>(true) ==
                null ||
            FindDescendant(visualPrefab.transform, "mixamorig:Hips") == null)
        {
            throw new InvalidOperationException(
                "SorceressVisual does not contain the authored skinned model.");
        }

        for (int index = 0; index < RuntimeComponentTypes.Length; index++)
        {
            if (visualPrefab.GetComponent(RuntimeComponentTypes[index]) == null)
            {
                throw new MissingComponentException(
                    $"SorceressVisual is missing " +
                    $"{RuntimeComponentTypes[index].Name}.");
            }
        }

        MannyMarkerSyncedLocomotion locomotion =
            visualPrefab.GetComponent<MannyMarkerSyncedLocomotion>();
        if (locomotion == null ||
            !locomotion.HasValidSyncProfile ||
            !locomotion.HasValidRollClips ||
            locomotion.HasValidAttackClips ||
            !locomotion.HasValidRoarClip ||
            AssetDatabase.GetAssetPath(locomotion.SyncProfile) !=
                SorceressLocomotionProfilePath ||
            AssetDatabase.GetAssetPath(locomotion.RoarClip) !=
                SorceressRoarClipPath)
        {
            throw new InvalidOperationException(
                "SorceressVisual does not use its Mixamo locomotion setup.");
        }

        AnimationClip[] rollClips = locomotion.RollClips;
        for (int index = 0; index < rollClips.Length; index++)
        {
            if (!AssetDatabase.GetAssetPath(rollClips[index]).StartsWith(
                    MixamoAnimationRoot + "/Roll/",
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "SorceressVisual contains a non-Mixamo roll clip.");
            }
        }

        ValidateClipBindings(
            visualPrefab,
            locomotion.SyncProfile.IdleClip,
            "idle");
        ValidateClipBindings(
            visualPrefab,
            locomotion.SyncProfile.WalkClips[0].Clip,
            "forward walk");
        ValidateClipBindings(
            visualPrefab,
            locomotion.SyncProfile.JogClips[0].Clip,
            "forward run");
        ValidateClipBindings(
            visualPrefab,
            locomotion.RollClips[0],
            "forward roll");
        ValidateClipBindings(
            visualPrefab,
            locomotion.RoarClip,
            "class cast");
    }

    static void ValidateClipBindings(
        GameObject visualPrefab,
        AnimationClip clip,
        string label)
    {
        HashSet<string> transformPaths = new(StringComparer.Ordinal);
        CollectTransformPaths(
            visualPrefab.transform,
            string.Empty,
            transformPaths);

        EditorCurveBinding[] bindings =
            AnimationUtility.GetCurveBindings(clip);
        int matchingPathCount = 0;
        bool bindsHips = false;
        bool bindsLeftFoot = false;
        bool bindsRightFoot = false;
        for (int index = 0; index < bindings.Length; index++)
        {
            string path = bindings[index].path;
            if (!transformPaths.Contains(path))
                continue;

            matchingPathCount++;
            bindsHips |= path == "mixamorig:Hips";
            bindsLeftFoot |= path.EndsWith(
                "/mixamorig:LeftFoot",
                StringComparison.Ordinal);
            bindsRightFoot |= path.EndsWith(
                "/mixamorig:RightFoot",
                StringComparison.Ordinal);
        }

        if (matchingPathCount < 12 ||
            !bindsHips ||
            !bindsLeftFoot ||
            !bindsRightFoot)
        {
            throw new InvalidOperationException(
                $"Sorceress {label} clip does not bind to its Mixamo rig.");
        }
    }

    static void CollectTransformPaths(
        Transform root,
        string rootPath,
        HashSet<string> paths)
    {
        for (int index = 0; index < root.childCount; index++)
        {
            Transform child = root.GetChild(index);
            string childPath = string.IsNullOrEmpty(rootPath)
                ? child.name
                : rootPath + "/" + child.name;
            paths.Add(childPath);
            CollectTransformPaths(child, childPath, paths);
        }
    }

    static Transform FindDescendant(Transform root, string objectName)
    {
        if (root.name == objectName)
            return root;

        for (int index = 0; index < root.childCount; index++)
        {
            Transform found = FindDescendant(root.GetChild(index), objectName);
            if (found != null)
                return found;
        }

        return null;
    }

    static void CopyComponent(
        GameObject source,
        GameObject destination,
        Type componentType)
    {
        Component sourceComponent = source.GetComponent(componentType);
        if (sourceComponent == null)
        {
            throw new MissingComponentException(
                $"Sorceress runtime template is missing {componentType.Name}.");
        }

        if (!ComponentUtility.CopyComponent(sourceComponent))
        {
            throw new InvalidOperationException(
                $"Could not copy {componentType.Name} from the runtime template.");
        }

        Component destinationComponent =
            destination.GetComponent(componentType);
        bool pasted = destinationComponent == null
            ? ComponentUtility.PasteComponentAsNew(destination)
            : ComponentUtility.PasteComponentValues(destinationComponent);
        if (!pasted)
        {
            throw new InvalidOperationException(
                $"Could not apply {componentType.Name} to SorceressVisual.");
        }
    }

    static void RunRequestedSetup()
    {
        if (!File.Exists(RequestPath))
            return;

        File.Delete(RequestPath);
        try
        {
            Apply();
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }
}
