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
    const string SorceressSfxPath =
        "Assets/Data/Player/SorceressSfx_Default.asset";
    const string MannyLocomotionProfilePath =
        "Assets/Characters/Manny/Animations/Default/Generated/" +
        "FMCBaseLocomotion/MannyLocomotionSyncProfile.asset";
    const string SorceressLocomotionFolder =
        "Assets/Characters/Sorceress/Animations/Default/Generated";
    const string SorceressLocomotionProfilePath =
        SorceressLocomotionFolder +
        "/SorceressLocomotionSyncProfile.asset";
    const string SorceressModelPath =
        "Assets/Characters/Sorceress/Models/Default/SKM_Sorceress.fbx";
    const string MixamoAnimationRoot =
        "Assets/Animations/Mixamo";
    const string SorceressRoarClipPath =
        "Assets/Characters/Sorceress/Animations/Default/" +
        "Sorceress@MagicAreaAttack2H01.fbx";
    const string SorceressIceNovaCastClipPath =
        "Assets/Characters/Sorceress/Animations/Default/" +
        "Sorceress@CastSpell2H01.fbx";
    const string SorceressUpperBodyAttackSourcePath =
        "Assets/Characters/Sorceress/Animations/Default/" +
        "Sorceress@MagicAttack1H01.fbx";
    const string SorceressUpperBodyAttackClipPath =
        SorceressLocomotionFolder +
        "/SorceressMagicAttack1H01_UpperBody.anim";
    const string SorceressLeftHandAttackClipPath =
        SorceressLocomotionFolder +
        "/SorceressMagicAttack1H01_UpperBody_Left.anim";
    const string HipsPath = "mixamorig:Hips";
    const string SpinePath = HipsPath + "/mixamorig:Spine";
    const float SorceressWorldMovementDistanceScale = 0.7f;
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
        EditorApplication.delayCall += EnsureGeneratedUpperBodySetup;
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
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

        // 프리팹 참조는 CharacterDefinition 이 아니라 CharacterVisualLibrary 가
        // 들고 있다 — 정의는 타이틀 씬의 선택 UI 가 참조하므로 프리팹이 붙으면
        // 캐릭터 에셋 전부가 첫 로딩으로 딸려 들어온다.
        CharacterVisualLibrarySetup.SetPrefab(
            PlayerCharacterId.Sorceress,
            visualPrefab);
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
        AnimationClip upperBodyAttackClip =
            CreateOrUpdateUpperBodyAttackClip();
        AnimationClip leftHandAttackClip =
            CreateOrUpdateMirroredUpperBodyAttackClip(
                upperBodyAttackClip);
        SorceressChainLightningCombat chainLightning =
            root.GetComponent<SorceressChainLightningCombat>();
        SorceressFireBoltSkill fireBolt =
            root.GetComponent<SorceressFireBoltSkill>();
        SorceressMeteorSkill meteor =
            root.GetComponent<SorceressMeteorSkill>();
        SorceressIceNovaSkill iceNova =
            root.GetComponent<SorceressIceNovaSkill>();
        PlayerFootstepAudio movementAudio =
            root.GetComponent<PlayerFootstepAudio>();
        if (movementAudio == null)
            movementAudio = root.AddComponent<PlayerFootstepAudio>();
        SorceressVoiceAudio voiceAudio =
            root.GetComponent<SorceressVoiceAudio>();
        if (voiceAudio == null)
            voiceAudio = root.AddComponent<SorceressVoiceAudio>();
        if (locomotion == null ||
            roarClip == null ||
            upperBodyAttackClip == null ||
            leftHandAttackClip == null ||
            chainLightning == null ||
            fireBolt == null ||
            meteor == null ||
            iceNova == null ||
            movementAudio == null ||
            voiceAudio == null)
        {
            throw new MissingReferenceException(
                "Sorceress locomotion or cast animation is missing.");
        }

        locomotion.Configure(
            locomotionProfile,
            rollClips,
            Array.Empty<AnimationClip>(),
            roarClip,
            upperBodyAttackClip);
        locomotion.ConfigureWorldMovementDistanceScale(
            SorceressWorldMovementDistanceScale);
        locomotion.ConfigureDirectionalWorldMovementDistanceScales(
            DirectionalMovementDistanceScales);
        MixamoPlayerDeathSetup.Configure(root);
        locomotion.ConfigureRoarPlayback(
            playbackEndFrame: 64,
            playbackDuration: 1.5f,
            acceleratedEndFrame: 0,
            earlySpeedMultiplier: 1f);
        chainLightning.ConfigureCastAnimation(leftHandAttackClip);
        SorceressSfxSet sorceressSfx =
            AssetDatabase.LoadAssetAtPath<SorceressSfxSet>(
                SorceressSfxPath);
        if (sorceressSfx != null)
        {
            movementAudio.ConfigureAudio(sorceressSfx);
            voiceAudio.ConfigureAudio(sorceressSfx);
            chainLightning.ConfigureAudio(sorceressSfx);
            fireBolt.ConfigureAudio(sorceressSfx);
            meteor.ConfigureAudio(sorceressSfx);
            iceNova.ConfigureAudio(sorceressSfx);
        }
        EditorUtility.SetDirty(locomotion);
        EditorUtility.SetDirty(chainLightning);
        EditorUtility.SetDirty(fireBolt);
        EditorUtility.SetDirty(meteor);
        EditorUtility.SetDirty(iceNova);
        EditorUtility.SetDirty(movementAudio);
        EditorUtility.SetDirty(voiceAudio);
    }

    static AnimationClip CreateOrUpdateUpperBodyAttackClip()
    {
        AnimationClip source =
            LoadAnimationClip(SorceressUpperBodyAttackSourcePath);
        GameObject modelAsset =
            AssetDatabase.LoadAssetAtPath<GameObject>(SorceressModelPath);
        if (source == null || modelAsset == null)
        {
            throw new MissingReferenceException(
                "Sorceress upper-body source animation or model is missing.");
        }

        EnsureFolder(SorceressLocomotionFolder);
        GameObject sampleRig = UnityEngine.Object.Instantiate(modelAsset);
        sampleRig.name = "SorceressUpperBodyBakeRig";
        sampleRig.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            Transform hips = FindDescendant(
                sampleRig.transform,
                "mixamorig:Hips");
            Transform spine = FindDescendant(
                sampleRig.transform,
                "mixamorig:Spine");
            if (hips == null || spine == null || spine.parent != hips)
            {
                throw new InvalidOperationException(
                    "Sorceress Mixamo Hips/Spine hierarchy is invalid.");
            }

            Quaternion bindHipsRotation = hips.localRotation;
            int frameCount = Mathf.Max(
                1,
                Mathf.RoundToInt(source.length * source.frameRate));
            float[] times = new float[frameCount + 1];
            Quaternion[] bakedSpineRotations =
                new Quaternion[frameCount + 1];
            for (int frame = 0; frame <= frameCount; frame++)
            {
                float time = source.length * frame / frameCount;
                times[frame] = time;
                source.SampleAnimation(sampleRig, time);

                Quaternion bakedRotation = NormalizeQuaternion(
                    Quaternion.Inverse(bindHipsRotation) *
                    hips.localRotation *
                    spine.localRotation);
                if (frame > 0 &&
                    Quaternion.Dot(
                        bakedRotation,
                        bakedSpineRotations[frame - 1]) < 0f)
                {
                    bakedRotation = new Quaternion(
                        -bakedRotation.x,
                        -bakedRotation.y,
                        -bakedRotation.z,
                        -bakedRotation.w);
                }
                bakedSpineRotations[frame] = bakedRotation;
            }

            AnimationClip generated = new()
            {
                name = "SorceressMagicAttack1H01_UpperBody",
                frameRate = source.frameRate,
                wrapMode = WrapMode.Once,
            };
            CopyUpperBodyCurves(source, generated);
            SetQuaternionCurves(
                generated,
                SpinePath,
                times,
                bakedSpineRotations);
            AnimationUtility.SetAnimationEvents(
                generated,
                AnimationUtility.GetAnimationEvents(source));

            AnimationClipSettings settings =
                AnimationUtility.GetAnimationClipSettings(source);
            settings.startTime = 0f;
            settings.stopTime = source.length;
            settings.loopTime = false;
            settings.loopBlend = false;
            AnimationUtility.SetAnimationClipSettings(generated, settings);

            AnimationClip existing =
                AssetDatabase.LoadAssetAtPath<AnimationClip>(
                    SorceressUpperBodyAttackClipPath);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(
                    generated,
                    SorceressUpperBodyAttackClipPath);
                existing = generated;
            }
            else
            {
                EditorUtility.CopySerialized(generated, existing);
                EditorUtility.SetDirty(existing);
                UnityEngine.Object.DestroyImmediate(generated);
            }

            ValidateGeneratedUpperBodyClip(existing);
            return existing;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(sampleRig);
        }
    }

    static AnimationClip CreateOrUpdateMirroredUpperBodyAttackClip(
        AnimationClip source)
    {
        if (source == null)
        {
            throw new MissingReferenceException(
                "Sorceress right-hand upper-body clip is missing.");
        }

        EnsureFolder(SorceressLocomotionFolder);
        AnimationClip generated = new()
        {
            name = "SorceressMagicAttack1H01_UpperBody_Left",
            frameRate = source.frameRate,
            wrapMode = WrapMode.Once,
        };
        CopyMirroredUpperBodyCurves(source, generated);
        AnimationUtility.SetAnimationEvents(
            generated,
            AnimationUtility.GetAnimationEvents(source));

        AnimationClipSettings settings =
            AnimationUtility.GetAnimationClipSettings(source);
        settings.startTime = 0f;
        settings.stopTime = source.length;
        settings.loopTime = false;
        settings.loopBlend = false;
        AnimationUtility.SetAnimationClipSettings(generated, settings);

        AnimationClip existing =
            AssetDatabase.LoadAssetAtPath<AnimationClip>(
                SorceressLeftHandAttackClipPath);
        if (existing == null)
        {
            AssetDatabase.CreateAsset(
                generated,
                SorceressLeftHandAttackClipPath);
            existing = generated;
        }
        else
        {
            EditorUtility.CopySerialized(generated, existing);
            EditorUtility.SetDirty(existing);
            UnityEngine.Object.DestroyImmediate(generated);
        }

        ValidateGeneratedUpperBodyClip(existing);
        ValidateMirroredUpperBodyClip(source, existing);
        return existing;
    }

    static void CopyMirroredUpperBodyCurves(
        AnimationClip source,
        AnimationClip destination)
    {
        EditorCurveBinding[] bindings =
            AnimationUtility.GetCurveBindings(source);
        for (int index = 0; index < bindings.Length; index++)
        {
            EditorCurveBinding sourceBinding = bindings[index];
            if (!IsSpineOrDescendant(sourceBinding.path))
                continue;

            AnimationCurve sourceCurve =
                AnimationUtility.GetEditorCurve(source, sourceBinding);
            if (sourceCurve == null)
                continue;

            EditorCurveBinding mirroredBinding = sourceBinding;
            mirroredBinding.path = MirrorMixamoPath(sourceBinding.path);
            AnimationUtility.SetEditorCurve(
                destination,
                mirroredBinding,
                CopyCurve(
                    sourceCurve,
                    ShouldNegateMirroredCurve(sourceBinding)));
        }

        EditorCurveBinding[] objectBindings =
            AnimationUtility.GetObjectReferenceCurveBindings(source);
        for (int index = 0; index < objectBindings.Length; index++)
        {
            EditorCurveBinding sourceBinding = objectBindings[index];
            if (!IsSpineOrDescendant(sourceBinding.path))
                continue;

            EditorCurveBinding mirroredBinding = sourceBinding;
            mirroredBinding.path = MirrorMixamoPath(sourceBinding.path);
            AnimationUtility.SetObjectReferenceCurve(
                destination,
                mirroredBinding,
                AnimationUtility.GetObjectReferenceCurve(
                    source,
                    sourceBinding));
        }
    }

    static AnimationCurve CopyCurve(
        AnimationCurve source,
        bool negate)
    {
        Keyframe[] keys = source.keys;
        if (negate)
        {
            for (int index = 0; index < keys.Length; index++)
            {
                Keyframe key = keys[index];
                key.value = -key.value;
                key.inTangent = -key.inTangent;
                key.outTangent = -key.outTangent;
                keys[index] = key;
            }
        }

        return new AnimationCurve(keys)
        {
            preWrapMode = source.preWrapMode,
            postWrapMode = source.postWrapMode,
        };
    }

    static string MirrorMixamoPath(string path)
    {
        const string marker = "__NAN_MIRROR_LEFT__";
        return path
            .Replace("Left", marker)
            .Replace("Right", "Left")
            .Replace(marker, "Right");
    }

    static bool ShouldNegateMirroredCurve(EditorCurveBinding binding)
    {
        if (binding.type != typeof(Transform))
            return false;

        string property = binding.propertyName;
        if ((property.StartsWith(
                 "m_LocalPosition",
                 StringComparison.Ordinal) ||
             property.StartsWith(
                 "localPosition",
                 StringComparison.Ordinal)) &&
            property.EndsWith(".x", StringComparison.Ordinal))
        {
            return true;
        }

        bool rotationYOrZ =
            property.EndsWith(".y", StringComparison.Ordinal) ||
            property.EndsWith(".z", StringComparison.Ordinal);
        return rotationYOrZ &&
               (property.StartsWith(
                    "m_LocalRotation",
                    StringComparison.Ordinal) ||
                property.StartsWith(
                    "localEulerAngles",
                    StringComparison.Ordinal));
    }

    static void ValidateMirroredUpperBodyClip(
        AnimationClip source,
        AnimationClip mirrored)
    {
        int mirroredSideCurveCount = 0;
        EditorCurveBinding[] bindings =
            AnimationUtility.GetCurveBindings(source);
        for (int index = 0; index < bindings.Length; index++)
        {
            EditorCurveBinding sourceBinding = bindings[index];
            if (!sourceBinding.path.Contains("Left") &&
                !sourceBinding.path.Contains("Right"))
            {
                continue;
            }

            EditorCurveBinding expectedBinding = sourceBinding;
            expectedBinding.path = MirrorMixamoPath(sourceBinding.path);
            AnimationCurve mirroredCurve =
                AnimationUtility.GetEditorCurve(
                    mirrored,
                    expectedBinding);
            if (mirroredCurve == null)
            {
                throw new InvalidOperationException(
                    "Mirrored Sorceress clip is missing a swapped curve: " +
                    $"{expectedBinding.path}/" +
                    expectedBinding.propertyName);
            }

            mirroredSideCurveCount++;
        }

        if (mirroredSideCurveCount < 12)
        {
            throw new InvalidOperationException(
                "Mirrored Sorceress clip has too few left/right curves.");
        }
    }

    static void CopyUpperBodyCurves(
        AnimationClip source,
        AnimationClip destination)
    {
        EditorCurveBinding[] bindings =
            AnimationUtility.GetCurveBindings(source);
        for (int index = 0; index < bindings.Length; index++)
        {
            EditorCurveBinding binding = bindings[index];
            if (!IsSpineOrDescendant(binding.path) ||
                IsSpineRotationCurve(binding))
            {
                continue;
            }

            AnimationCurve sourceCurve =
                AnimationUtility.GetEditorCurve(source, binding);
            if (sourceCurve == null)
                continue;

            AnimationCurve copiedCurve = new(sourceCurve.keys)
            {
                preWrapMode = sourceCurve.preWrapMode,
                postWrapMode = sourceCurve.postWrapMode,
            };
            AnimationUtility.SetEditorCurve(
                destination,
                binding,
                copiedCurve);
        }

        EditorCurveBinding[] objectBindings =
            AnimationUtility.GetObjectReferenceCurveBindings(source);
        for (int index = 0; index < objectBindings.Length; index++)
        {
            EditorCurveBinding binding = objectBindings[index];
            if (!IsSpineOrDescendant(binding.path))
                continue;

            AnimationUtility.SetObjectReferenceCurve(
                destination,
                binding,
                AnimationUtility.GetObjectReferenceCurve(source, binding));
        }
    }

    static bool IsSpineRotationCurve(EditorCurveBinding binding) =>
        binding.type == typeof(Transform) &&
        binding.path == SpinePath &&
        (binding.propertyName.StartsWith(
             "m_LocalRotation",
             StringComparison.Ordinal) ||
         binding.propertyName.StartsWith(
             "localEulerAngles",
             StringComparison.Ordinal));

    static bool IsSpineOrDescendant(string path) =>
        path == SpinePath ||
        path.StartsWith(SpinePath + "/", StringComparison.Ordinal);

    static void SetQuaternionCurves(
        AnimationClip clip,
        string path,
        float[] times,
        Quaternion[] rotations)
    {
        string[] properties =
        {
            "m_LocalRotation.x",
            "m_LocalRotation.y",
            "m_LocalRotation.z",
            "m_LocalRotation.w",
        };
        for (int component = 0; component < properties.Length; component++)
        {
            float[] values = new float[rotations.Length];
            for (int index = 0; index < rotations.Length; index++)
            {
                Quaternion rotation = rotations[index];
                values[index] = component switch
                {
                    0 => rotation.x,
                    1 => rotation.y,
                    2 => rotation.z,
                    _ => rotation.w,
                };
            }

            AnimationUtility.SetEditorCurve(
                clip,
                EditorCurveBinding.FloatCurve(
                    path,
                    typeof(Transform),
                    properties[component]),
                CreateLinearCurve(times, values));
        }
    }

    static AnimationCurve CreateLinearCurve(float[] times, float[] values)
    {
        Keyframe[] keys = new Keyframe[times.Length];
        for (int index = 0; index < keys.Length; index++)
        {
            float inTangent = index > 0
                ? (values[index] - values[index - 1]) /
                  Mathf.Max(times[index] - times[index - 1], 0.000001f)
                : 0f;
            float outTangent = index + 1 < keys.Length
                ? (values[index + 1] - values[index]) /
                  Mathf.Max(times[index + 1] - times[index], 0.000001f)
                : inTangent;
            if (index == 0)
                inTangent = outTangent;
            keys[index] = new Keyframe(
                times[index],
                values[index],
                inTangent,
                outTangent);
        }

        return new AnimationCurve(keys);
    }

    static Quaternion NormalizeQuaternion(Quaternion value)
    {
        float magnitude = Mathf.Sqrt(
            value.x * value.x +
            value.y * value.y +
            value.z * value.z +
            value.w * value.w);
        if (magnitude <= 0.000001f)
            return Quaternion.identity;

        return new Quaternion(
            value.x / magnitude,
            value.y / magnitude,
            value.z / magnitude,
            value.w / magnitude);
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
            FindDescendant(visualPrefab.transform, "mixamorig:Hips") == null ||
            FindDescendant(visualPrefab.transform, "mixamorig:Spine") == null ||
            FindDescendant(visualPrefab.transform, "mixamorig:Spine1") == null ||
            FindDescendant(visualPrefab.transform, "mixamorig:Spine2") == null)
        {
            throw new InvalidOperationException(
                "SorceressVisual does not contain the authored skinned model.");
        }

        if (FindDescendant(
                visualPrefab.transform,
                "mixamorig:Spine") == null)
        {
            throw new InvalidOperationException(
                "SorceressVisual does not contain its upper-body mask root.");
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
        SorceressChainLightningCombat chainLightning =
            visualPrefab.GetComponent<SorceressChainLightningCombat>();
        SorceressIceNovaSkill iceNova =
            visualPrefab.GetComponent<SorceressIceNovaSkill>();
        PlayerFootstepAudio movementAudio =
            visualPrefab.GetComponent<PlayerFootstepAudio>();
        SorceressVoiceAudio voiceAudio =
            visualPrefab.GetComponent<SorceressVoiceAudio>();
        if (locomotion == null ||
            !locomotion.HasValidSyncProfile ||
            !locomotion.HasValidRollClips ||
            locomotion.HasValidAttackClips ||
            !locomotion.HasValidRoarClip ||
            !locomotion.HasValidUpperBodyAttackClip ||
            !Mathf.Approximately(
                locomotion.WorldMovementDistanceScale,
                SorceressWorldMovementDistanceScale) ||
            !locomotion.HasDirectionalWorldMovementDistanceScales ||
            AssetDatabase.GetAssetPath(locomotion.SyncProfile) !=
                SorceressLocomotionProfilePath ||
            AssetDatabase.GetAssetPath(locomotion.RoarClip) !=
                SorceressRoarClipPath ||
            AssetDatabase.GetAssetPath(locomotion.UpperBodyAttackClip) !=
                SorceressUpperBodyAttackClipPath ||
            chainLightning == null ||
            !chainLightning.HasValidCastAnimation ||
            AssetDatabase.GetAssetPath(chainLightning.CastAnimationClip) !=
                SorceressLeftHandAttackClipPath ||
            iceNova == null ||
            !iceNova.HasValidCastAnimation ||
            AssetDatabase.GetAssetPath(iceNova.CastAnimationClip) !=
                SorceressIceNovaCastClipPath ||
            movementAudio == null ||
            voiceAudio == null)
        {
            throw new InvalidOperationException(
                "SorceressVisual does not use its Mixamo locomotion setup.");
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
                    "SorceressVisual has an unexpected directional " +
                    "movement distance scale.");
            }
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
        ValidateUpperBodyClipBindings(
            visualPrefab,
            locomotion.UpperBodyAttackClip);
        ValidateUpperBodyClipBindings(
            visualPrefab,
            chainLightning.CastAnimationClip);
    }

    static void ValidateGeneratedUpperBodyClip(AnimationClip clip)
    {
        if (clip == null)
            throw new MissingReferenceException(
                "Generated Sorceress upper-body clip is missing.");

        EditorCurveBinding[] bindings =
            AnimationUtility.GetCurveBindings(clip);
        bool[] hasSpineRotationComponent = new bool[4];
        for (int index = 0; index < bindings.Length; index++)
        {
            EditorCurveBinding binding = bindings[index];
            if (!IsSpineOrDescendant(binding.path))
            {
                throw new InvalidOperationException(
                    $"Generated upper-body clip retained a lower-body track: " +
                    $"{binding.path}/{binding.propertyName}");
            }

            if (binding.path != SpinePath ||
                binding.type != typeof(Transform))
            {
                continue;
            }

            hasSpineRotationComponent[0] |=
                binding.propertyName == "m_LocalRotation.x";
            hasSpineRotationComponent[1] |=
                binding.propertyName == "m_LocalRotation.y";
            hasSpineRotationComponent[2] |=
                binding.propertyName == "m_LocalRotation.z";
            hasSpineRotationComponent[3] |=
                binding.propertyName == "m_LocalRotation.w";
        }

        for (int index = 0;
             index < hasSpineRotationComponent.Length;
             index++)
        {
            if (!hasSpineRotationComponent[index])
            {
                throw new InvalidOperationException(
                    "Generated upper-body clip has no baked Spine rotation.");
            }
        }
    }

    static void ValidateUpperBodyClipBindings(
        GameObject visualPrefab,
        AnimationClip clip)
    {
        ValidateGeneratedUpperBodyClip(clip);

        HashSet<string> transformPaths = new(StringComparer.Ordinal);
        CollectTransformPaths(
            visualPrefab.transform,
            string.Empty,
            transformPaths);
        EditorCurveBinding[] bindings =
            AnimationUtility.GetCurveBindings(clip);
        int matchingPathCount = 0;
        bool bindsLeftArm = false;
        bool bindsRightArm = false;
        for (int index = 0; index < bindings.Length; index++)
        {
            string path = bindings[index].path;
            if (!transformPaths.Contains(path))
                continue;

            matchingPathCount++;
            bindsLeftArm |= path.EndsWith(
                "/mixamorig:LeftArm",
                StringComparison.Ordinal);
            bindsRightArm |= path.EndsWith(
                "/mixamorig:RightArm",
                StringComparison.Ordinal);
        }

        if (matchingPathCount < 12 ||
            !bindsLeftArm ||
            !bindsRightArm)
        {
            throw new InvalidOperationException(
                "Generated Sorceress upper-body clip does not bind to its rig.");
        }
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

    static void EnsureGeneratedUpperBodySetup()
    {
        if (EditorApplication.isCompiling ||
            EditorApplication.isUpdating)
        {
            EditorApplication.delayCall += EnsureGeneratedUpperBodySetup;
            return;
        }

        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            return;
        }

        try
        {
            AnimationClip generatedClip =
                CreateOrUpdateUpperBodyAttackClip();
            AnimationClip mirroredClip =
                CreateOrUpdateMirroredUpperBodyAttackClip(generatedClip);
            GameObject root =
                PrefabUtility.LoadPrefabContents(VisualPrefabPath);
            if (root == null)
            {
                throw new FileNotFoundException(
                    "Sorceress visual prefab was not found.",
                    VisualPrefabPath);
            }

            try
            {
                MannyMarkerSyncedLocomotion locomotion =
                    root.GetComponent<MannyMarkerSyncedLocomotion>();
                SorceressChainLightningCombat chainLightning =
                    root.GetComponent<SorceressChainLightningCombat>();
                if (locomotion == null || chainLightning == null)
                {
                    throw new MissingComponentException(
                        "SorceressVisual is missing its cast components.");
                }

                bool prefabChanged = false;
                if (locomotion.UpperBodyAttackClip != generatedClip)
                {
                    SerializedObject serializedLocomotion = new(locomotion);
                    SerializedProperty clipProperty =
                        serializedLocomotion.FindProperty(
                            "upperBodyAttackClip");
                    if (clipProperty == null)
                    {
                        throw new MissingFieldException(
                            nameof(MannyMarkerSyncedLocomotion),
                            "upperBodyAttackClip");
                    }

                    clipProperty.objectReferenceValue = generatedClip;
                    serializedLocomotion.ApplyModifiedPropertiesWithoutUndo();
                    prefabChanged = true;
                }

                if (chainLightning.CastAnimationClip != mirroredClip)
                {
                    chainLightning.ConfigureCastAnimation(mirroredClip);
                    EditorUtility.SetDirty(chainLightning);
                    prefabChanged = true;
                }

                if (prefabChanged)
                    PrefabUtility.SaveAsPrefabAsset(root, VisualPrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            AssetDatabase.SaveAssets();
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }

    static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredEditMode)
            EditorApplication.delayCall += EnsureGeneratedUpperBodySetup;
    }
}
