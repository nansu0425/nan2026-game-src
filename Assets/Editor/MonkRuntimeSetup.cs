using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

/// <summary>
/// Turns the authored Mixamo Monk visual into a selectable playable character.
/// The Sorceress visual supplies only the common locomotion component and
/// Animator controller; class-specific spell components are never copied.
/// </summary>
[InitializeOnLoad]
public static class MonkRuntimeSetup
{
    public const string VisualPrefabPath =
        "Assets/Characters/Monk/Prefabs/Default/MonkVisual.prefab";
    public const float WorldMovementDistanceScale = 0.5f;
    static readonly float[] LocomotionDirectionAngles =
    {
        0f,
        -45f,
        -90f,
        -135f,
        180f,
        135f,
        90f,
        45f,
    };
    static readonly float[] DirectionalMovementDistanceScales =
    {
        0.7f,
        0.7f,
        0.5f,
        0.5f,
        0.5f,
        0.5f,
        0.5f,
        0.7f,
    };

    const string RuntimeTemplatePath =
        "Assets/Characters/Sorceress/Prefabs/Default/SorceressVisual.prefab";
    const string DefinitionPath =
        "Assets/Characters/Definitions/Character_Monk.asset";
    const string GeneratedSwingPath =
        "Assets/Characters/Monk/Animations/Default/Generated/" +
        "Monk@SwingHorizontalHigh.anim";
    const string HeavySwingPath =
        "Assets/Characters/Monk/Animations/Default/" +
        "Monk@HeavyWeaponSwing.fbx";
    const string AdvancePath =
        "Assets/Characters/Monk/Animations/Default/" +
        "Monk@SlashAdvance.fbx";
    const string SmashPath =
        "Assets/Characters/Monk/Animations/Default/Monk@Smash.fbx";
    const string RequestPath = "Library/MonkRuntimeSetup.request";
    const float VisualGroundOffset = -0.96445894f;

    static MonkRuntimeSetup()
    {
        EditorApplication.delayCall += RunRequestedSetup;
    }

    [MenuItem("NAN2026/Characters/Apply Monk Runtime Setup")]
    public static void Apply()
    {
        GameObject template =
            AssetDatabase.LoadAssetAtPath<GameObject>(RuntimeTemplatePath);
        if (template == null)
        {
            throw new FileNotFoundException(
                "Sorceress runtime template was not found.",
                RuntimeTemplatePath);
        }

        MannyMarkerSyncedLocomotion templateLocomotion =
            template.GetComponent<MannyMarkerSyncedLocomotion>();
        Animator templateAnimator = template.GetComponent<Animator>();
        if (templateLocomotion == null ||
            templateAnimator == null ||
            !templateLocomotion.HasValidSyncProfile ||
            !templateLocomotion.HasValidRollClips)
        {
            throw new InvalidOperationException(
                "Sorceress runtime template has no reusable locomotion setup.");
        }

        AnimationClip[] attackClips =
        {
            LoadAnimationClip(GeneratedSwingPath),
            LoadAnimationClip(HeavySwingPath),
            LoadAnimationClip(AdvancePath),
        };
        AnimationClip roarClip = LoadAnimationClip(SmashPath);
        if (attackClips.Any(clip => clip == null) || roarClip == null)
        {
            throw new MissingReferenceException(
                "One or more Monk combat animations are missing.");
        }

        GameObject root = PrefabUtility.LoadPrefabContents(VisualPrefabPath);
        if (root == null)
            throw new FileNotFoundException("Monk visual prefab is missing.", VisualPrefabPath);

        try
        {
            Animator animator = root.GetComponent<Animator>();
            if (animator == null)
                animator = root.AddComponent<Animator>();
            animator.runtimeAnimatorController =
                templateAnimator.runtimeAnimatorController;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            CopyComponent(
                template,
                root,
                typeof(MannyMarkerSyncedLocomotion));
            MannyMarkerSyncedLocomotion locomotion =
                root.GetComponent<MannyMarkerSyncedLocomotion>();
            if (locomotion == null)
            {
                throw new MissingComponentException(
                    "Could not add Monk marker-synced locomotion.");
            }

            locomotion.Configure(
                templateLocomotion.SyncProfile,
                templateLocomotion.RollClips,
                attackClips,
                roarClip,
                optionalUpperBodyAttackClip: null);
            locomotion.ConfigureWorldMovementDistanceScale(
                WorldMovementDistanceScale);
            locomotion.ConfigureDirectionalWorldMovementDistanceScales(
                DirectionalMovementDistanceScales);
            locomotion.ConfigureRoarPlayback(
                playbackEndFrame: Mathf.Max(
                    1,
                    Mathf.RoundToInt(roarClip.length * roarClip.frameRate)),
                playbackDuration: 1.25f,
                acceleratedEndFrame: 0,
                earlySpeedMultiplier: 1f);

            SerializedObject serializedLocomotion = new(locomotion);
            serializedLocomotion.FindProperty(
                "combo3PlaybackEndNormalized").floatValue = 1f;
            serializedLocomotion.FindProperty(
                "combo5PlaybackDuration").floatValue = 1.45f;
            serializedLocomotion.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(locomotion);

            MonkStaffCombat combat = root.GetComponent<MonkStaffCombat>();
            if (combat == null)
                combat = root.AddComponent<MonkStaffCombat>();
            EditorUtility.SetDirty(combat);

            // This optional LateUpdate solver was authored for the existing
            // Mixamo clips and changes the newly retargeted UE swing. The pure
            // animation is the runtime default; the staff remains parented to
            // the right-hand socket either way.
            TwoHandWeaponGrip grip = root.GetComponent<TwoHandWeaponGrip>();
            if (grip != null)
            {
                grip.enabled = false;
                EditorUtility.SetDirty(grip);
            }

            PrefabUtility.SaveAsPrefabAsset(root, VisualPrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        GameObject visualPrefab =
            AssetDatabase.LoadAssetAtPath<GameObject>(VisualPrefabPath);
        CharacterDefinition definition =
            AssetDatabase.LoadAssetAtPath<CharacterDefinition>(DefinitionPath);
        if (visualPrefab == null || definition == null)
        {
            throw new MissingReferenceException(
                "Monk visual prefab or character definition is missing.");
        }

        SerializedObject serializedDefinition = new(definition);
        serializedDefinition.FindProperty("implemented").boolValue = true;
        serializedDefinition.FindProperty("visualPrefab").objectReferenceValue =
            visualPrefab;
        serializedDefinition.FindProperty("visualLocalPosition").vector3Value =
            new Vector3(0f, VisualGroundOffset, 0f);
        serializedDefinition.FindProperty(
            "visualLocalEulerAngles").vector3Value = Vector3.zero;
        serializedDefinition.FindProperty("visualLocalScale").vector3Value =
            Vector3.one;
        serializedDefinition.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(definition);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        ValidateVisualPrefab(visualPrefab);
        if (!definition.IsSelectable ||
            definition.Id != PlayerCharacterId.Monk ||
            definition.VisualPrefab != visualPrefab)
        {
            throw new InvalidOperationException(
                "Character_Monk was not made selectable.");
        }

        Debug.Log(
            "[MonkRuntimeSetup] PASS: selectable Monk / Mixamo locomotion / " +
            "50% stride calibration / 8-way roll / three staff attacks / " +
            "Q smash / staff sweep combat.");
    }

    public static void ApplyBatch() => Apply();

    static void ValidateVisualPrefab(GameObject visualPrefab)
    {
        Animator animator = visualPrefab.GetComponent<Animator>();
        MannyMarkerSyncedLocomotion locomotion =
            visualPrefab.GetComponent<MannyMarkerSyncedLocomotion>();
        MonkStaffCombat combat = visualPrefab.GetComponent<MonkStaffCombat>();
        TwoHandWeaponGrip grip = visualPrefab.GetComponent<TwoHandWeaponGrip>();
        if (animator == null ||
            visualPrefab.GetComponentInChildren<SkinnedMeshRenderer>(true) == null ||
            FindDescendant(visualPrefab.transform, "mixamorig:Hips") == null ||
            FindDescendant(visualPrefab.transform, "mixamorig:Spine") == null ||
            FindDescendant(visualPrefab.transform, "mixamorig:Spine1") == null ||
            FindDescendant(visualPrefab.transform, "mixamorig:Spine2") == null ||
            FindDescendant(visualPrefab.transform, "MonkStaff") == null ||
            locomotion == null ||
            !locomotion.HasValidSyncProfile ||
            !Mathf.Approximately(
                locomotion.WorldMovementDistanceScale,
                WorldMovementDistanceScale) ||
            !locomotion.HasDirectionalWorldMovementDistanceScales ||
            !locomotion.HasValidRollClips ||
            !locomotion.HasValidAttackClips ||
            !locomotion.HasValidRoarClip ||
            locomotion.HasValidUpperBodyAttackClip ||
            combat == null ||
            !combat.HasStaff ||
            grip == null ||
            grip.enabled)
        {
            throw new InvalidOperationException(
                "MonkVisual runtime configuration is invalid.");
        }

        for (int index = 0;
             index < LocomotionDirectionAngles.Length;
             index++)
        {
            float actualScale = locomotion.GetWorldMovementDistanceScale(
                LocomotionDirectionAngles[index]);
            if (!Mathf.Approximately(
                    actualScale,
                    DirectionalMovementDistanceScales[index]))
            {
                throw new InvalidOperationException(
                    "MonkVisual has an unexpected directional movement " +
                    "distance scale.");
            }
        }

        Type[] forbiddenTypes =
        {
            typeof(SorceressFireBoltSkill),
            typeof(SorceressMeteorSkill),
            typeof(SorceressChainLightningCombat),
            typeof(SorceressIceNovaSkill),
        };
        if (forbiddenTypes.Any(type => visualPrefab.GetComponent(type) != null))
        {
            throw new InvalidOperationException(
                "A Sorceress-only skill was copied onto MonkVisual.");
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
        for (int index = 0; index < locomotion.AttackClips.Length; index++)
        {
            ValidateClipBindings(
                visualPrefab,
                locomotion.AttackClips[index],
                $"attack {index}");
        }
        ValidateClipBindings(visualPrefab, locomotion.RoarClip, "Q smash");
    }

    static void ValidateClipBindings(
        GameObject visualPrefab,
        AnimationClip clip,
        string label)
    {
        if (clip == null)
            throw new MissingReferenceException($"Monk {label} clip is missing.");

        HashSet<string> paths = new(StringComparer.Ordinal);
        CollectTransformPaths(visualPrefab.transform, string.Empty, paths);
        EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
        int matching = 0;
        bool hips = false;
        bool leftHand = false;
        bool rightHand = false;
        for (int index = 0; index < bindings.Length; index++)
        {
            string path = bindings[index].path;
            if (!paths.Contains(path))
                continue;

            matching++;
            hips |= path == "mixamorig:Hips";
            leftHand |= path.EndsWith(
                "/mixamorig:LeftHand",
                StringComparison.Ordinal);
            rightHand |= path.EndsWith(
                "/mixamorig:RightHand",
                StringComparison.Ordinal);
        }

        if (matching < 12 || !hips || !leftHand || !rightHand)
        {
            throw new InvalidOperationException(
                $"Monk {label} clip does not bind to the Monk rig.");
        }
    }

    static AnimationClip LoadAnimationClip(string path)
    {
        AnimationClip direct =
            AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (direct != null &&
            !direct.name.StartsWith("__preview__", StringComparison.Ordinal))
        {
            return direct;
        }

        return AssetDatabase.LoadAllAssetsAtPath(path)
            .OfType<AnimationClip>()
            .FirstOrDefault(clip =>
                !clip.name.StartsWith("__preview__", StringComparison.Ordinal));
    }

    static void CopyComponent(
        GameObject source,
        GameObject destination,
        Type componentType)
    {
        Component sourceComponent = source.GetComponent(componentType);
        if (sourceComponent == null ||
            !ComponentUtility.CopyComponent(sourceComponent))
        {
            throw new MissingComponentException(
                $"Runtime template is missing {componentType.Name}.");
        }

        Component destinationComponent = destination.GetComponent(componentType);
        bool pasted = destinationComponent == null
            ? ComponentUtility.PasteComponentAsNew(destination)
            : ComponentUtility.PasteComponentValues(destinationComponent);
        if (!pasted)
        {
            throw new InvalidOperationException(
                $"Could not apply {componentType.Name} to MonkVisual.");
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
            string path = string.IsNullOrEmpty(rootPath)
                ? child.name
                : rootPath + "/" + child.name;
            paths.Add(path);
            CollectTransformPaths(child, path, paths);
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
