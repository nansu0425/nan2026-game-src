using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.AI;

/// <summary>Builds the editor-owned Sevarog boss data, Animator and prefab skeleton.</summary>
public static class SevarogBossBuilder
{
    const string AnimationRoot =
        "Assets/Characters/Sevarog/Animations/Default";
    const string ControllerPath =
        "Assets/Characters/Sevarog/Controllers/SevarogBoss.controller";
    const string UpperBodyMaskPath =
        "Assets/Characters/Sevarog/Controllers/SevarogUpperBody.mask";
    const string SprintSanitizedPath =
        AnimationRoot + "/Sevarog@Sprint_Fwd_Uphill.anim";
    const string SprintSanitizedClipName = "Sevarog@Sprint_Fwd_Uphill";
    const string SoulSiphonSourcePath =
        AnimationRoot + "/Sevarog@Soul_Siphon.fbx";
    const string SoulSiphonHandPulsePath =
        AnimationRoot + "/Sevarog@Soul_Siphon_HandPulse.anim";
    const string SoulSiphonHandPulseClipName =
        "Sevarog@Soul_Siphon_HandPulse";
    const float SoulSiphonExtendedPoseTime = 0.55f;
    const float SoulSiphonUpperBodyRestTime = 0.33f;
    const float SoulSiphonUpperBodyEffortTime = 0.60f;
    const float SoulSiphonOpenHandTime = 0.20f;
    const float SoulSiphonClosedHandTime = 0.40f;
    const float SoulSiphonHandPulseDuration = 0.90f;
    const string DefinitionPath =
        "Assets/Data/Bosses/Boss_Sevarog.asset";
    const string VisualPath =
        "Assets/Characters/Sevarog/Prefabs/Default/SevarogBossVisualFx.prefab";
    const string PrefabPath =
        "Assets/Characters/Sevarog/Prefabs/Gameplay/SevarogBoss.prefab";
    const string MeleeMinionPrefabPath = "Assets/Prefabs/Enemy_Chaser.prefab";
    const string RangedMinionPrefabPath = "Assets/Prefabs/Enemy_Crossbow.prefab";
    const string ChargerMinionPrefabPath = "Assets/Prefabs/Enemy_Charger.prefab";
    const string CounterSmokePrefabPath =
        "Assets/VFX/Sevarog/Prefabs/FX_Sevarog_SoulFallingStrike.prefab";
    const string CounterSmokeMaterialPath =
        "Assets/Sorceress/Resources/VFX/Meteor/Materials/" +
        "M_SorceressMeteor_Smoke_Wisp.mat";
    const string DonutSmokeMaterialPath =
        "Assets/Sorceress/Resources/VFX/Meteor/Materials/" +
        "M_SorceressMeteor_Smoke_Wisp.mat";
    const string DonutEmberMaterialPath =
        "Assets/VFX/Sevarog/Materials/Cascade/DefaultParticle.mat";

    static readonly (string state, string clip)[] States =
    {
        ("Idle", "Idle"),
        ("WalkForward", "Walk_Fwd"),
        ("JogForward", "Jog_Fwd"),
        ("DashSprint", SprintSanitizedClipName),
        ("LongChargePrep", "Travel_Mode_Start"),
        ("Intro", "LevelStart"),
        ("Melee1", "Swing1_Medium"),
        ("Melee2", "Swing2_Medium"),
        ("Melee3", "Swing3_Medium"),
        ("SoulSiphon", "Soul_Siphon"),
        ("SoulSiphonHandPulse", SoulSiphonHandPulseClipName),
        ("CastRaise", "Cast_Raise"),
        ("CastHold", "Cast_Hold_Loop"),
        ("CastSlam", "Cast_Slam"),
        ("UltimateWindupRaise", "Ultimate_Windup_Raise"),
        ("UltimateWindup", "Ultimate_Windup_Loop"),
        ("UltimateRelease", "Ultimate_Release"),
        ("GroggyStart", "Stun_Start"),
        ("GroggyLoop", "Stun_Loop"),
        ("GroggyEnd", "Stun_End"),
        ("Death", "Death_front"),
    };

    static readonly string[] LoopingTakePaths =
    {
        AnimationRoot + "/Sevarog@Idle.fbx",
        AnimationRoot + "/Sevarog@Walk_Fwd.fbx",
        AnimationRoot + "/Sevarog@Jog_Fwd.fbx",
        AnimationRoot + "/Sevarog@Stun_Loop.fbx",
    };

    static readonly (string path, float impact, float trailStart,
        float trailEnd, float trailLifetime)[] ImpactEvents =
    {
        (AnimationRoot + "/Sevarog@Swing1_Medium.fbx",
            10f / 34f, 5f / 34f, 19f / 34f, 0.22f),
        (AnimationRoot + "/Sevarog@Swing2_Medium.fbx",
            9f / 34f, 4f / 34f, 18f / 34f, 0.22f),
        (AnimationRoot + "/Sevarog@Swing3_Medium.fbx",
            8f / 34f, 3f / 34f, 14f / 34f, 0.22f),
        (AnimationRoot + "/Sevarog@Soul_Siphon.fbx",
            8f / 55f, -1f, -1f, 0.22f),
    };

    [MenuItem("Tools/NAN2026/Sevarog/Build Boss Skeleton")]
    public static void Build()
    {
        AssetDatabase.StartAssetEditing();
        try
        {
            EnsureFolder("Assets/Characters/Sevarog/Controllers");
            EnsureFolder("Assets/Characters/Sevarog/Prefabs/Gameplay");
            EnsureFolder("Assets/Data/Bosses");
        }
        finally
        {
            AssetDatabase.StopAssetEditing();
        }

        foreach (string guid in AssetDatabase.FindAssets(
                     "t:Model", new[] { AnimationRoot }))
        {
            AssetDatabase.ImportAsset(
                AssetDatabase.GUIDToAssetPath(guid),
                ImportAssetOptions.ForceUpdate);
        }
        foreach (string path in LoopingTakePaths)
            ConfigureLoopingTake(path);
        foreach ((string path, float impact, float trailStart,
                     float trailEnd, float trailLifetime) in ImpactEvents)
        {
            ConfigureAnimationEvents(
                path, impact, trailStart, trailEnd, trailLifetime);
        }
        BuildSoulSiphonHandPulseClip();

        SevarogBossDefinition definition = BuildDefinition();
        AnimatorController animatorController = BuildAnimator();
        BuildPrefab(definition, animatorController);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log(
            "[Sevarog Boss] Clip splits, Animator, definition and gameplay prefab built.");
    }

    [MenuItem("Tools/NAN2026/Sevarog/Update Charge Upper Body Layer")]
    public static void UpdateChargeUpperBodyLayer()
    {
        AnimatorController controller =
            AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (controller == null)
        {
            Debug.LogError("[Sevarog Boss] Animator controller is missing.");
            return;
        }
        ConfigureChargeUpperBodyLayer(controller, LoadClips());
        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
        Debug.Log("[Sevarog Boss] F8 upper-body charge layer updated.");
    }

    static SevarogBossDefinition BuildDefinition()
    {
        SevarogBossDefinition definition =
            AssetDatabase.LoadAssetAtPath<SevarogBossDefinition>(DefinitionPath);
        if (definition != null)
        {
            if (definition.counterResolveGrace < 0.1f)
                definition.counterResolveGrace = 2.6f;
            ApplyCombatDefaults(definition);
            // Re-serialize newly added tuning fields on existing definition assets.
            EditorUtility.SetDirty(definition);
            return definition;
        }

        definition = ScriptableObject.CreateInstance<SevarogBossDefinition>();
        ApplyCombatDefaults(definition);
        AssetDatabase.CreateAsset(definition, DefinitionPath);
        return definition;
    }

    static void ApplyCombatDefaults(SevarogBossDefinition definition)
    {
        if (definition.summonWeight <= 0f) definition.summonWeight = 2f;
        if (definition.summonMinimumPlayerRadius <= 0f)
            definition.summonMinimumPlayerRadius = 3.5f;
        if (definition.summonMaximumPlayerRadius <= 0f)
            definition.summonMaximumPlayerRadius = 7f;
        if (definition.summonNavMeshSampleRadius <= 0f)
            definition.summonNavMeshSampleRadius = 1.5f;
        if (definition.summonMinimumSeparation <= 0f)
            definition.summonMinimumSeparation = 1.35f;
        if (definition.summonPositionAttemptsPerMinion <= 0)
            definition.summonPositionAttemptsPerMinion = 24;
        if (definition.minionEmergenceDuration <= 0f)
            definition.minionEmergenceDuration = 2.6f;
        if (definition.minionEmergenceDepth <= 0f)
            definition.minionEmergenceDepth = 2.1f;
        if (definition.meleeDamage <= 0f) definition.meleeDamage = 14f;
        if (definition.dashDamage <= 0f) definition.dashDamage = 22f;
        if (definition.soulSiphonDamage <= 0f) definition.soulSiphonDamage = 16f;
        if (definition.longChargeDamage <= 0f) definition.longChargeDamage = 26f;
        if (definition.tripleDonutDamage <= 0f) definition.tripleDonutDamage = 24f;
        if (definition.counterDashDamage <= 0f) definition.counterDashDamage = 32f;
        if (definition.counterCastDamage <= 0f) definition.counterCastDamage = 38f;
        if (definition.meleeHitRadius <= 0f) definition.meleeHitRadius = 4f;
        if (definition.meleeHitAngle <= 0f) definition.meleeHitAngle = 120f;
        if (definition.meleeFinisherHitRadius <= 0f)
            definition.meleeFinisherHitRadius = 3f;
        if (definition.meleeFinisherHitAngle <= 0f)
            definition.meleeFinisherHitAngle = 55f;
        if (definition.dashHitRadius <= 0f) definition.dashHitRadius = 4.2f;
        if (definition.dashHitAngle <= 0f) definition.dashHitAngle = 140f;
        if (definition.chargeContactRadius <= 0f) definition.chargeContactRadius = 1.6f;
        if (definition.soulSiphonRadius <= 0f) definition.soulSiphonRadius = 2.1f;
        if (definition.donutInnerRadius <= 0f) definition.donutInnerRadius = 3f;
        if (definition.donutMiddleRadius <= 0f) definition.donutMiddleRadius = 6f;
        if (definition.donutOuterRadius <= 0f) definition.donutOuterRadius = 9f;
        if (definition.counterDashHitRadius <= 0f) definition.counterDashHitRadius = 5f;
        if (definition.counterDashHitAngle <= 0f) definition.counterDashHitAngle = 170f;
        if (definition.counterCastHitRadius <= 0f) definition.counterCastHitRadius = 9f;
        if (definition.meleeComboReaimTurnSpeed <= 0f)
            definition.meleeComboReaimTurnSpeed = 100f;
        if (definition.soulSiphonPulseCount <= 0) definition.soulSiphonPulseCount = 3;
        if (definition.soulSiphonWarning < 0.75f) definition.soulSiphonWarning = 0.9f;
        if (definition.soulSiphonPulseInterval < 0f) definition.soulSiphonPulseInterval = 0.16f;
        if (definition.soulSiphonStrikeHeight <= 0f)
            definition.soulSiphonStrikeHeight = 5.5f;
        if (definition.chargeWarning <= 0f) definition.chargeWarning = 1.05f;
        if (definition.donutWarning <= 0f) definition.donutWarning = 0.45f;
        if (definition.donutRingInterval < 0f) definition.donutRingInterval = 0.12f;
    }

    static void ConfigureLoopingTake(string path)
    {
        ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
        if (importer == null)
            return;

        ModelImporterClipAnimation[] source = importer.clipAnimations;
        if (source == null || source.Length == 0)
            source = importer.defaultClipAnimations;
        if (source == null || source.Length == 0)
        {
            Debug.LogError($"[Sevarog Boss] No animation take found: {path}");
            return;
        }

        source[0].loopTime = true;
        source[0].loopPose = true;
        source[0].keepOriginalOrientation = true;
        source[0].keepOriginalPositionY = true;
        source[0].keepOriginalPositionXZ = true;
        source[0].lockRootRotation = true;
        source[0].lockRootHeightY = true;
        source[0].lockRootPositionXZ = true;
        importer.clipAnimations = new[] { source[0] };
        importer.SaveAndReimport();
    }

    static void ConfigureAnimationEvents(
        string path,
        float impactTime,
        float trailStart,
        float trailEnd,
        float trailLifetime)
    {
        ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
        if (importer == null)
            return;

        ModelImporterClipAnimation[] source = importer.clipAnimations;
        if (source == null || source.Length == 0)
            source = importer.defaultClipAnimations;
        if (source == null || source.Length == 0)
        {
            Debug.LogError($"[Sevarog Boss] No animation take found: {path}");
            return;
        }

        List<AnimationEvent> events = new()
        {
            new AnimationEvent
            {
                functionName = "PatternImpact",
                time = impactTime,
            },
        };
        if (trailStart >= 0f && trailEnd > trailStart)
        {
            events.Add(new AnimationEvent
            {
                functionName = "WeaponTrailOn",
                time = trailStart,
                floatParameter = trailLifetime,
            });
            events.Add(new AnimationEvent
            {
                functionName = "WeaponTrailOff",
                time = trailEnd,
            });
        }
        source[0].events = events.ToArray();
        importer.clipAnimations = new[] { source[0] };
        importer.SaveAndReimport();
    }

    static void BuildSoulSiphonHandPulseClip()
    {
        AnimationClip source = null;
        foreach (UnityEngine.Object asset in
                 AssetDatabase.LoadAllAssetsAtPath(SoulSiphonSourcePath))
        {
            if (asset is AnimationClip clip &&
                !clip.name.StartsWith("__preview__", StringComparison.Ordinal))
            {
                source = clip;
                break;
            }
        }
        if (source == null)
        {
            Debug.LogError(
                $"[Sevarog Boss] Soul siphon clip not found: {SoulSiphonSourcePath}");
            return;
        }

        AnimationClip pulse =
            AssetDatabase.LoadAssetAtPath<AnimationClip>(
                SoulSiphonHandPulsePath);
        if (pulse == null)
        {
            pulse = new AnimationClip();
            AssetDatabase.CreateAsset(pulse, SoulSiphonHandPulsePath);
        }

        pulse.ClearCurves();
        pulse.name = SoulSiphonHandPulseClipName;
        pulse.frameRate = source.frameRate;
        foreach (EditorCurveBinding binding in
                 AnimationUtility.GetCurveBindings(source))
        {
            AnimationCurve sourceCurve =
                AnimationUtility.GetEditorCurve(source, binding);
            if (sourceCurve == null)
                continue;

            bool fingerRotation = IsLeftFingerPath(binding.path) &&
                binding.propertyName.StartsWith(
                    "m_LocalRotation.", StringComparison.Ordinal);
            AnimationCurve curve;
            if (fingerRotation)
            {
                curve = new AnimationCurve(
                    new Keyframe(0f,
                        sourceCurve.Evaluate(SoulSiphonOpenHandTime)),
                    new Keyframe(SoulSiphonHandPulseDuration * 0.5f,
                        sourceCurve.Evaluate(SoulSiphonClosedHandTime)),
                    new Keyframe(SoulSiphonHandPulseDuration,
                        sourceCurve.Evaluate(SoulSiphonOpenHandTime)));
                SmoothCurve(curve);
            }
            else if (IsUpperBodyPath(binding.path))
            {
                float rest = sourceCurve.Evaluate(
                    SoulSiphonUpperBodyRestTime);
                curve = new AnimationCurve(
                    new Keyframe(0f, rest),
                    new Keyframe(SoulSiphonHandPulseDuration * 0.5f,
                        sourceCurve.Evaluate(
                            SoulSiphonUpperBodyEffortTime)),
                    new Keyframe(SoulSiphonHandPulseDuration, rest));
                SmoothCurve(curve);
            }
            else
            {
                float value = sourceCurve.Evaluate(
                    SoulSiphonExtendedPoseTime);
                curve = AnimationCurve.Constant(
                    0f, SoulSiphonHandPulseDuration, value);
            }
            AnimationUtility.SetEditorCurve(pulse, binding, curve);
        }

        AnimationUtility.SetAnimationEvents(
            pulse, Array.Empty<AnimationEvent>());
        pulse.EnsureQuaternionContinuity();
        AnimationClipSettings settings =
            AnimationUtility.GetAnimationClipSettings(pulse);
        settings.loopTime = false;
        settings.loopBlend = false;
        AnimationUtility.SetAnimationClipSettings(pulse, settings);
        EditorUtility.SetDirty(pulse);
    }

    static bool IsLeftFingerPath(string path)
    {
        if (string.IsNullOrEmpty(path) ||
            path.IndexOf("/hand_l/", StringComparison.Ordinal) < 0)
            return false;
        return path.IndexOf("index_", StringComparison.Ordinal) >= 0 ||
            path.IndexOf("middle_", StringComparison.Ordinal) >= 0 ||
            path.IndexOf("ring_", StringComparison.Ordinal) >= 0 ||
            path.IndexOf("pinky_", StringComparison.Ordinal) >= 0 ||
            path.IndexOf("thumb_", StringComparison.Ordinal) >= 0;
    }

    static bool IsUpperBodyPath(string path)
    {
        if (string.IsNullOrEmpty(path))
            return false;
        return path.StartsWith(
            "root/pelvis/spine_01", StringComparison.Ordinal);
    }

    static void SmoothCurve(AnimationCurve curve)
    {
        for (int i = 0; i < curve.length; i++)
            AnimationUtility.SetKeyLeftTangentMode(
                curve, i, AnimationUtility.TangentMode.Auto);
        for (int i = 0; i < curve.length; i++)
            AnimationUtility.SetKeyRightTangentMode(
                curve, i, AnimationUtility.TangentMode.Auto);
    }

    static AnimatorController BuildAnimator()
    {
        AnimatorController controller =
            AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (controller == null)
        {
            controller =
                AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
        }
        else
        {
            foreach (UnityEngine.Object child in
                     AssetDatabase.LoadAllAssetsAtPath(ControllerPath))
            {
                if (child != null && child != controller)
                    UnityEngine.Object.DestroyImmediate(child, true);
            }
            controller.layers = Array.Empty<AnimatorControllerLayer>();
            controller.parameters = Array.Empty<AnimatorControllerParameter>();
            controller.AddLayer("Base Layer");
        }

        AnimatorStateMachine machine = controller.layers[0].stateMachine;
        Dictionary<string, AnimationClip> clips = LoadClips();
        AnimatorState idle = null;
        for (int index = 0; index < States.Length; index++)
        {
            (string stateName, string clipName) = States[index];
            AnimatorState state = machine.AddState(
                stateName,
                new Vector3((index % 4) * 230f, (index / 4) * 80f));
            if (!clips.TryGetValue(clipName, out AnimationClip clip))
            {
                Debug.LogError(
                    $"[Sevarog Boss] Animation clip not found: {clipName}");
            }
            else
                state.motion = clip;
            if (stateName == "UltimateWindup")
                state.speed = 0f;
            state.writeDefaultValues = true;
            if (stateName == "Idle")
                idle = state;
        }
        machine.defaultState = idle;
        ConfigureChargeUpperBodyLayer(controller, clips);
        EditorUtility.SetDirty(controller);
        return controller;
    }

    static void ConfigureChargeUpperBodyLayer(
        AnimatorController controller,
        Dictionary<string, AnimationClip> clips)
    {
        bool hasUpperSpeedParameter = false;
        foreach (AnimatorControllerParameter parameter in controller.parameters)
        {
            if (parameter.name == "ChargeUpperSpeed")
            {
                hasUpperSpeedParameter = true;
                break;
            }
        }
        if (!hasUpperSpeedParameter)
            controller.AddParameter(
                "ChargeUpperSpeed", AnimatorControllerParameterType.Float);

        for (int index = controller.layers.Length - 1; index >= 0; index--)
        {
            if (controller.layers[index].name == "Charge Upper Body")
                controller.RemoveLayer(index);
        }

        AvatarMask mask = BuildUpperBodyMask();
        controller.AddLayer("Charge Upper Body");
        AnimatorControllerLayer[] configuredLayers = controller.layers;
        int layerIndex = configuredLayers.Length - 1;
        AnimatorControllerLayer layer = configuredLayers[layerIndex];
        layer.avatarMask = mask;
        layer.blendingMode = AnimatorLayerBlendingMode.Override;
        layer.defaultWeight = 0f;
        AnimatorStateMachine machine = layer.stateMachine;
        configuredLayers[layerIndex] = layer;
        controller.layers = configuredLayers;
        AnimatorState swing1 = machine.AddState(
            "ChargeUpperSwing1", new Vector3(80f, 60f));
        AnimatorState swing2 = machine.AddState(
            "ChargeUpperSwing2", new Vector3(320f, 60f));
        if (clips.TryGetValue("Swing1_Medium", out AnimationClip clip1))
            swing1.motion = clip1;
        if (clips.TryGetValue("Swing2_Medium", out AnimationClip clip2))
            swing2.motion = clip2;
        swing1.speedParameterActive = true;
        swing1.speedParameter = "ChargeUpperSpeed";
        swing2.speedParameterActive = true;
        swing2.speedParameter = "ChargeUpperSpeed";
        swing1.writeDefaultValues = true;
        swing2.writeDefaultValues = true;
        machine.defaultState = swing1;
    }

    static AvatarMask BuildUpperBodyMask()
    {
        AvatarMask mask =
            AssetDatabase.LoadAssetAtPath<AvatarMask>(UpperBodyMaskPath);
        if (mask == null)
        {
            mask = new AvatarMask { name = "SevarogUpperBody" };
            AssetDatabase.CreateAsset(mask, UpperBodyMaskPath);
        }

        GameObject visual = AssetDatabase.LoadAssetAtPath<GameObject>(VisualPath);
        if (visual == null)
            return mask;
        mask.RemoveTransformPath(visual.transform, true);
        mask.AddTransformPath(visual.transform, true);
        for (int index = 0; index < mask.transformCount; index++)
        {
            string path = mask.GetTransformPath(index);
            bool active = string.IsNullOrEmpty(path) || path == "root" ||
                path == "root/pelvis" ||
                path.StartsWith("root/pelvis/spine_01", StringComparison.Ordinal) ||
                path.StartsWith("root/ik_hand_root", StringComparison.Ordinal) ||
                path.StartsWith("root/root_weapon_r", StringComparison.Ordinal);
            mask.SetTransformActive(index, active);
        }
        EditorUtility.SetDirty(mask);
        return mask;
    }

    static Dictionary<string, AnimationClip> LoadClips()
    {
        Dictionary<string, AnimationClip> result = new(StringComparer.Ordinal);
        foreach (string guid in AssetDatabase.FindAssets(
                     "t:Model", new[] { AnimationRoot }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            foreach (UnityEngine.Object asset in
                     AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (asset is AnimationClip clip &&
                    !clip.name.StartsWith("__preview__", StringComparison.Ordinal))
                    result[clip.name] = clip;
            }
        }
        AnimationClip sanitizedSprint =
            AssetDatabase.LoadAssetAtPath<AnimationClip>(SprintSanitizedPath);
        if (sanitizedSprint != null)
            result[sanitizedSprint.name] = sanitizedSprint;
        AnimationClip soulSiphonHandPulse =
            AssetDatabase.LoadAssetAtPath<AnimationClip>(
                SoulSiphonHandPulsePath);
        if (soulSiphonHandPulse != null)
            result[soulSiphonHandPulse.name] = soulSiphonHandPulse;
        return result;
    }

    static void BuildPrefab(
        SevarogBossDefinition definition,
        RuntimeAnimatorController animatorController)
    {
        GameObject visualPrefab =
            AssetDatabase.LoadAssetAtPath<GameObject>(VisualPath);
        if (visualPrefab == null)
        {
            Debug.LogError($"[Sevarog Boss] Visual prefab not found: {VisualPath}");
            return;
        }

        GameObject root = new("SevarogBoss");
        try
        {
            int enemyLayer = LayerMask.NameToLayer("Enemy");
            if (enemyLayer >= 0)
                root.layer = enemyLayer;

            CapsuleCollider body = root.AddComponent<CapsuleCollider>();
            body.center = new Vector3(0f, 1.62f, 0f);
            body.height = 3.24f;
            body.radius = 0.72f;

            NavMeshAgent agent = root.AddComponent<NavMeshAgent>();
            agent.radius = 0.72f;
            agent.height = 3.24f;
            agent.baseOffset = 0f;
            agent.angularSpeed = 0f;
            agent.acceleration = 30f;
            // NavMeshEnemyMover already offsets the destination by desiredDistance.
            // A second agent stopping distance would make the boss stop twice as far.
            agent.stoppingDistance = 0f;

            NavMeshEnemyMover mover = root.AddComponent<NavMeshEnemyMover>();
            root.AddComponent<EnemyHealth>();
            SevarogBossController boss =
                root.AddComponent<SevarogBossController>();
            SevarogBossMinionSummoner minionSummoner =
                root.AddComponent<SevarogBossMinionSummoner>();
            root.AddComponent<SevarogBossCombat>();
            SevarogCounterWindowFx counterFx =
                root.AddComponent<SevarogCounterWindowFx>();

            GameObject visual = (GameObject)PrefabUtility.InstantiatePrefab(
                visualPrefab, root.transform);
            visual.name = "Visual";
            visual.transform.SetLocalPositionAndRotation(
                Vector3.zero, Quaternion.identity);
            visual.transform.localScale = Vector3.one;
            SetLayerRecursively(visual, enemyLayer);

            Animator animator = visual.GetComponent<Animator>() ??
                visual.GetComponentInChildren<Animator>(true);
            if (animator == null)
                animator = visual.AddComponent<Animator>();
            animator.runtimeAnimatorController = animatorController;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            if (animator.GetComponent<SevarogBossAnimationRelay>() == null)
                animator.gameObject.AddComponent<SevarogBossAnimationRelay>();
            if (animator.GetComponent<SevarogBossChargeTremor>() == null)
                animator.gameObject.AddComponent<SevarogBossChargeTremor>();
            SevarogBossWeaponGrowth weaponGrowth =
                visual.GetComponentInChildren<SevarogBossWeaponGrowth>(true);
            if (weaponGrowth == null)
                weaponGrowth = visual.AddComponent<SevarogBossWeaponGrowth>();

            SevarogFxController fx =
                visual.GetComponentInChildren<SevarogFxController>(true);
            SerializedObject serializedBoss = new(boss);
            serializedBoss.FindProperty("definition").objectReferenceValue = definition;
            serializedBoss.FindProperty("animator").objectReferenceValue = animator;
            serializedBoss.FindProperty("moverComponent").objectReferenceValue = mover;
            serializedBoss.FindProperty("fx").objectReferenceValue = fx;
            serializedBoss.FindProperty("weaponGrowth").objectReferenceValue =
                weaponGrowth;
            serializedBoss.FindProperty("minionSummoner").objectReferenceValue =
                minionSummoner;
            serializedBoss.ApplyModifiedPropertiesWithoutUndo();

            SerializedObject serializedSummoner = new(minionSummoner);
            serializedSummoner.FindProperty("meleePrefab").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<EnemyController>(
                    MeleeMinionPrefabPath);
            serializedSummoner.FindProperty("rangedPrefab").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<EnemyController>(
                    RangedMinionPrefabPath);
            serializedSummoner.FindProperty("chargerPrefab").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<EnemyController>(
                    ChargerMinionPrefabPath);
            serializedSummoner.ApplyModifiedPropertiesWithoutUndo();

            if (fx != null)
            {
                SerializedObject serializedFx = new(fx);
                serializedFx.FindProperty("donutSmokeMaterial")
                    .objectReferenceValue =
                    AssetDatabase.LoadAssetAtPath<Material>(
                        DonutSmokeMaterialPath);
                serializedFx.FindProperty("donutEmberMaterial")
                    .objectReferenceValue =
                    AssetDatabase.LoadAssetAtPath<Material>(
                        DonutEmberMaterialPath);
                serializedFx.ApplyModifiedPropertiesWithoutUndo();
            }

            SerializedObject serializedCounterFx = new(counterFx);
            serializedCounterFx.FindProperty("openingSmokePrefab")
                .objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<GameObject>(
                    CounterSmokePrefabPath);
            serializedCounterFx.FindProperty("openingSmokeMaterial")
                .objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<Material>(
                    CounterSmokeMaterialPath);
            serializedCounterFx.ApplyModifiedPropertiesWithoutUndo();

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool saved);
            if (!saved)
                Debug.LogError($"[Sevarog Boss] Failed to save prefab: {PrefabPath}");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    static void SetLayerRecursively(GameObject root, int layer)
    {
        if (layer < 0)
            return;
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            child.gameObject.layer = layer;
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path))
            return;
        int slash = path.LastIndexOf('/');
        string parent = path.Substring(0, slash);
        string name = path.Substring(slash + 1);
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, name);
    }
}
