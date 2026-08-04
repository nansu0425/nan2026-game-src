using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Retargets the UE4-skeleton attack clips supplied for the monk onto the
/// project's 65-bone Mixamo rig.
///
/// The monk intentionally uses a Generic rig, so Unity's Humanoid avatar
/// retargeter is not involved. Each mapped joint instead carries its world-space
/// change from the UE4 reference pose onto the corresponding Mixamo reference
/// pose. UE4's root and pelvis motion are combined into Mixamo's top-level Hips
/// transform, which preserves authored attack travel without adding a fake root
/// transform to the monk hierarchy.
///
/// <para>Every source shares that one bake, so a new clip is a <see cref="Job"/>
/// entry rather than a copy of this file. What a source must supply is the UE4
/// mannequin bone <i>names</i> in <see cref="BoneMap"/> — proportions may differ,
/// because only rotations cross over and the hip displacement is scaled by the
/// source's own pelvis height.</para>
/// </summary>
public static class MonkUe4AttackRetarget
{
    const string SourceFolder =
        "Assets/Monk/Animations/Default/Source/UE4";
    const string TargetModelPath =
        "Assets/Monk/Models/Default/SKM_Monk.fbx";
    const string SourceReferencePath =
        "Assets/Characters/Manny/Models/Default/SKM_Manny_Simple.fbx";
    const string TargetVisualPath =
        "Assets/Monk/Prefabs/Default/MonkVisual.prefab";
    const string OutputFolder =
        "Assets/Monk/Animations/Default/Generated";
    const string PreviewControllerPath =
        "Assets/Monk/Animations/Default/" +
        "Monk_StaffGripPreview.controller";
    const string PreviewScenePath =
        "Assets/Monk/Scenes/MonkStaffGripPreview.unity";

    /// <summary>One UE4-skeleton FBX and the Mixamo-rig clip it bakes into.</summary>
    sealed class Job
    {
        public readonly string SourcePath;
        public readonly string OutputName;
        public readonly string OutputPath;
        public readonly string ReportPath;
        public readonly string LookPath;

        public Job(string fileName, string outputName, string slug)
        {
            SourcePath = SourceFolder + "/" + fileName;
            OutputName = outputName;
            OutputPath = OutputFolder + "/" + outputName + ".anim";
            ReportPath = "Temp/" + slug + "-retarget-report.txt";
            LookPath = "Temp/" + slug + "-retarget.png";
        }
    }

    static readonly Job Swing = new Job(
        "A_2H_01_Swing_HorizontalHigh.FBX",
        "Monk@SwingHorizontalHigh",
        "monk-swing");
    static readonly Job PrimaryMelee = new Job(
        "Primary_Melee_C_Slow.FBX",
        "Monk@PrimaryMeleeCSlow",
        "monk-primary-melee-c-slow");

    // UE4 mannequin -> Mixamo, in target hierarchy order. Twist and IK bones do
    // not have Mixamo equivalents and are intentionally omitted.
    static readonly string[] BoneMap =
    {
        "pelvis|mixamorig:Hips",
        "spine_01|mixamorig:Spine",
        "spine_02|mixamorig:Spine1",
        "spine_03|mixamorig:Spine2",
        "neck_01|mixamorig:Neck",
        "head|mixamorig:Head",

        "clavicle_l|mixamorig:LeftShoulder",
        "upperarm_l|mixamorig:LeftArm",
        "lowerarm_l|mixamorig:LeftForeArm",
        "hand_l|mixamorig:LeftHand",
        "thumb_01_l|mixamorig:LeftHandThumb1",
        "thumb_02_l|mixamorig:LeftHandThumb2",
        "thumb_03_l|mixamorig:LeftHandThumb3",
        "index_01_l|mixamorig:LeftHandIndex1",
        "index_02_l|mixamorig:LeftHandIndex2",
        "index_03_l|mixamorig:LeftHandIndex3",
        "middle_01_l|mixamorig:LeftHandMiddle1",
        "middle_02_l|mixamorig:LeftHandMiddle2",
        "middle_03_l|mixamorig:LeftHandMiddle3",
        "ring_01_l|mixamorig:LeftHandRing1",
        "ring_02_l|mixamorig:LeftHandRing2",
        "ring_03_l|mixamorig:LeftHandRing3",
        "pinky_01_l|mixamorig:LeftHandPinky1",
        "pinky_02_l|mixamorig:LeftHandPinky2",
        "pinky_03_l|mixamorig:LeftHandPinky3",

        "clavicle_r|mixamorig:RightShoulder",
        "upperarm_r|mixamorig:RightArm",
        "lowerarm_r|mixamorig:RightForeArm",
        "hand_r|mixamorig:RightHand",
        "thumb_01_r|mixamorig:RightHandThumb1",
        "thumb_02_r|mixamorig:RightHandThumb2",
        "thumb_03_r|mixamorig:RightHandThumb3",
        "index_01_r|mixamorig:RightHandIndex1",
        "index_02_r|mixamorig:RightHandIndex2",
        "index_03_r|mixamorig:RightHandIndex3",
        "middle_01_r|mixamorig:RightHandMiddle1",
        "middle_02_r|mixamorig:RightHandMiddle2",
        "middle_03_r|mixamorig:RightHandMiddle3",
        "ring_01_r|mixamorig:RightHandRing1",
        "ring_02_r|mixamorig:RightHandRing2",
        "ring_03_r|mixamorig:RightHandRing3",
        "pinky_01_r|mixamorig:RightHandPinky1",
        "pinky_02_r|mixamorig:RightHandPinky2",
        "pinky_03_r|mixamorig:RightHandPinky3",

        "thigh_l|mixamorig:LeftUpLeg",
        "calf_l|mixamorig:LeftLeg",
        "foot_l|mixamorig:LeftFoot",
        "ball_l|mixamorig:LeftToeBase",
        "thigh_r|mixamorig:RightUpLeg",
        "calf_r|mixamorig:RightLeg",
        "foot_r|mixamorig:RightFoot",
        "ball_r|mixamorig:RightToeBase",
    };

    [MenuItem("NAN2026/Characters/Retarget Monk UE4 Swing")]
    public static void Build() => BuildInternal(Swing, true);

    [MenuItem("NAN2026/Characters/Retarget Monk Paragon Primary Melee")]
    public static void BuildPrimaryMelee() => BuildInternal(PrimaryMelee, true);

    static void BuildInternal(Job job, bool configurePreview)
    {
        EnsureSourceImporter(job);
        EnsureFolder(OutputFolder);

        AnimationClip source = LoadOnlyClip(job.SourcePath);
        AnimationClip written;
        string bakeSummary;
        using (RigPair rigs = RigPair.Create(job.SourcePath))
            written = Bake(rigs, source, job, out bakeSummary);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        written = AssetDatabase.LoadAssetAtPath<AnimationClip>(job.OutputPath);
        if (written == null)
            throw new InvalidOperationException(
                "Retarget output was not saved: " + job.OutputPath);

        if (configurePreview)
            ConfigurePreview(written, job);

        Verification verification;
        using (RigPair rigs = RigPair.Create(job.SourcePath))
            verification = VerifyRetarget(rigs, source, written, job);

        GripVerification grip = VerifyGripAndRender(written, job);
        string report = BuildReport(source, written, bakeSummary, verification, grip, job);
        Directory.CreateDirectory(Path.GetDirectoryName(job.ReportPath));
        File.WriteAllText(job.ReportPath, report, Encoding.UTF8);
        Debug.Log(report);

        if (!verification.Passed)
            throw new InvalidOperationException(
                "Monk UE4 retarget verification failed. See " + job.ReportPath);
    }

    // Entry points used by Unity -executeMethod.
    public static void BuildBatch() => Build();

    public static void BuildPrimaryMeleeBatch() => BuildPrimaryMelee();

    static void EnsureSourceImporter(Job job)
    {
        ModelImporter importer =
            AssetImporter.GetAtPath(job.SourcePath) as ModelImporter;
        if (importer == null)
            throw new FileNotFoundException("UE4 source is missing", job.SourcePath);

        bool changed = importer.animationType != ModelImporterAnimationType.Generic ||
                       !importer.importAnimation ||
                       importer.materialImportMode != ModelImporterMaterialImportMode.None;
        if (!changed)
            return;

        importer.animationType = ModelImporterAnimationType.Generic;
        importer.importAnimation = true;
        importer.importCameras = false;
        importer.importLights = false;
        importer.importConstraints = false;
        importer.materialImportMode = ModelImporterMaterialImportMode.None;
        importer.SaveAndReimport();
    }

    static AnimationClip LoadOnlyClip(string path)
    {
        List<AnimationClip> clips = AssetDatabase.LoadAllAssetsAtPath(path)
            .OfType<AnimationClip>()
            .Where(clip => !clip.name.StartsWith("__preview__", StringComparison.Ordinal))
            .ToList();
        if (clips.Count != 1)
            throw new InvalidOperationException(
                path + " must contain exactly one animation clip; found " + clips.Count);
        return clips[0];
    }

    static AnimationClip Bake(
        RigPair rigs,
        AnimationClip source,
        Job job,
        out string summary)
    {
        int frames = Mathf.Max(1, Mathf.RoundToInt(source.length * source.frameRate));
        int samples = frames + 1;
        int count = BoneMap.Length;
        float[] times = new float[samples];
        Quaternion[][] rotations = new Quaternion[count][];
        for (int bone = 0; bone < count; bone++)
            rotations[bone] = new Quaternion[samples];
        Vector3[] hipsPositions = new Vector3[samples];

        for (int frame = 0; frame < samples; frame++)
        {
            float time = source.length * frame / frames;
            times[frame] = time;
            rigs.Pose(source, time);
            hipsPositions[frame] = rigs.TargetHips.localPosition;

            for (int bone = 0; bone < count; bone++)
            {
                Quaternion rotation = rigs.TargetBones[bone].localRotation;
                if (frame > 0 && Quaternion.Dot(rotation, rotations[bone][frame - 1]) < 0f)
                {
                    rotation = new Quaternion(
                        -rotation.x, -rotation.y, -rotation.z, -rotation.w);
                }
                rotations[bone][frame] = rotation;
            }
        }

        AnimationClip output = new AnimationClip
        {
            frameRate = source.frameRate,
            name = job.OutputName,
            wrapMode = WrapMode.Once,
        };

        for (int bone = 0; bone < count; bone++)
        {
            string path = PathOf(rigs.Target.transform, rigs.TargetBones[bone]);
            SetCurve(output, path, "m_LocalRotation.x", times,
                rotations[bone].Select(value => value.x).ToArray());
            SetCurve(output, path, "m_LocalRotation.y", times,
                rotations[bone].Select(value => value.y).ToArray());
            SetCurve(output, path, "m_LocalRotation.z", times,
                rotations[bone].Select(value => value.z).ToArray());
            SetCurve(output, path, "m_LocalRotation.w", times,
                rotations[bone].Select(value => value.w).ToArray());
        }

        string hipsPath = PathOf(rigs.Target.transform, rigs.TargetHips);
        SetCurve(output, hipsPath, "m_LocalPosition.x", times,
            hipsPositions.Select(value => value.x).ToArray());
        SetCurve(output, hipsPath, "m_LocalPosition.y", times,
            hipsPositions.Select(value => value.y).ToArray());
        SetCurve(output, hipsPath, "m_LocalPosition.z", times,
            hipsPositions.Select(value => value.z).ToArray());

        AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(source);
        settings.startTime = 0f;
        settings.stopTime = source.length;
        settings.loopTime = false;
        AnimationUtility.SetAnimationClipSettings(output, settings);

        AnimationClip existing =
            AssetDatabase.LoadAssetAtPath<AnimationClip>(job.OutputPath);
        AnimationClip result;
        if (existing == null)
        {
            AssetDatabase.CreateAsset(output, job.OutputPath);
            result = output;
        }
        else
        {
            EditorUtility.CopySerialized(output, existing);
            EditorUtility.SetDirty(existing);
            UnityEngine.Object.DestroyImmediate(output);
            result = existing;
        }

        int keyCount = samples * (count * 4 + 3);
        summary = string.Format(
            CultureInfo.InvariantCulture,
            "{0} frames ({1} samples) @ {2:F2} fps; {3} mapped bones; " +
            "{4} full-resolution keys; hip scale {5:F4}; " +
            "source model/root euler ({6:F1},{7:F1},{8:F1}) / " +
            "({9:F1},{10:F1},{11:F1}); reference {12}",
            frames, samples, source.frameRate, count, keyCount, rigs.HipScale,
            rigs.SourceModelRestEuler.x,
            rigs.SourceModelRestEuler.y,
            rigs.SourceModelRestEuler.z,
            rigs.SourceRootRestLocalEuler.x,
            rigs.SourceRootRestLocalEuler.y,
            rigs.SourceRootRestLocalEuler.z,
            SourceReferencePath);
        return result;
    }

    static void SetCurve(
        AnimationClip clip,
        string path,
        string property,
        float[] times,
        float[] values)
    {
        Keyframe[] keys = new Keyframe[times.Length];
        for (int index = 0; index < keys.Length; index++)
            keys[index] = new Keyframe(times[index], values[index]);

        AnimationCurve curve = new AnimationCurve(keys);
        for (int index = 0; index < curve.length; index++)
        {
            AnimationUtility.SetKeyLeftTangentMode(
                curve, index, AnimationUtility.TangentMode.Linear);
            AnimationUtility.SetKeyRightTangentMode(
                curve, index, AnimationUtility.TangentMode.Linear);
        }
        AnimationUtility.SetEditorCurve(
            clip,
            EditorCurveBinding.FloatCurve(path, typeof(Transform), property),
            curve);
    }

    static void ConfigurePreview(AnimationClip clip, Job job)
    {
        AnimatorController controller =
            AssetDatabase.LoadAssetAtPath<AnimatorController>(PreviewControllerPath);
        if (controller == null || controller.layers.Length == 0)
            throw new InvalidOperationException(
                "Monk staff preview controller is missing: " + PreviewControllerPath);

        AnimatorStateMachine machine = controller.layers[0].stateMachine;
        AnimatorState state = machine.states
            .Select(item => item.state)
            .FirstOrDefault(item => item.name == job.OutputName);
        if (state == null)
            state = machine.AddState(job.OutputName);
        state.motion = clip;
        state.speed = 1f;
        EditorUtility.SetDirty(controller);

        EditorSceneManager.OpenScene(PreviewScenePath, OpenSceneMode.Single);
        TwoHandWeaponGripPreview preview =
            UnityEngine.Object.FindFirstObjectByType<TwoHandWeaponGripPreview>();
        if (preview == null)
            throw new InvalidOperationException(
                "Monk staff grip preview component is missing from " + PreviewScenePath);

        // Show the baked motion unchanged by default. Space in the preview scene
        // can still enable the optional LateUpdate grip solver for comparison.
        TwoHandWeaponGrip sceneGrip =
            UnityEngine.Object.FindFirstObjectByType<TwoHandWeaponGrip>(
                FindObjectsInactive.Include);
        if (sceneGrip != null)
            sceneGrip.enabled = false;

        SerializedObject serialized = new SerializedObject(preview);
        SerializedProperty clips = serialized.FindProperty("clips");
        bool present = false;
        for (int index = 0; index < clips.arraySize; index++)
            present |= clips.GetArrayElementAtIndex(index).objectReferenceValue == clip;
        if (!present)
        {
            int index = clips.arraySize;
            clips.InsertArrayElementAtIndex(index);
            clips.GetArrayElementAtIndex(index).objectReferenceValue = clip;
        }
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorSceneManager.MarkSceneDirty(preview.gameObject.scene);
        EditorSceneManager.SaveScene(preview.gameObject.scene);
        AssetDatabase.SaveAssets();
    }

    sealed class Verification
    {
        public bool Passed;
        public int Bindings;
        public int TargetPaths;
        public int SourcePaths;
        public float MaxRotationErrorDeg;
        public float MaxSourceDeltaErrorDeg;
        public float MaxPositionErrorM;
        public float LeftHandTravelM;
        public float RightHandTravelM;
        public float SourceRootTravelM;
        public float SourceRootTurnDeg;
    }

    static Verification VerifyRetarget(
        RigPair rigs,
        AnimationClip source,
        AnimationClip written,
        Job job)
    {
        Verification result = new Verification();
        EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(written);
        result.Bindings = bindings.Length;

        GameObject sourceAsset =
            AssetDatabase.LoadAssetAtPath<GameObject>(job.SourcePath);
        GameObject targetAsset = AssetDatabase.LoadAssetAtPath<GameObject>(TargetModelPath);
        List<string> paths = bindings.Select(binding => binding.path).Distinct().ToList();
        result.TargetPaths = paths.Count(path => targetAsset.transform.Find(path) != null);
        result.SourcePaths = paths.Count(path => sourceAsset.transform.Find(path) != null);

        GameObject check = UnityEngine.Object.Instantiate(targetAsset);
        check.hideFlags = HideFlags.HideAndDontSave;
        RestPose checkRest = new RestPose(check);
        Dictionary<string, Transform> checkMap = Index(check);

        int frames = Mathf.Max(1, Mathf.RoundToInt(source.length * source.frameRate));
        Vector3 previousLeft = Vector3.zero;
        Vector3 previousRight = Vector3.zero;
        bool havePrevious = false;
        try
        {
            for (int frame = 0; frame <= frames; frame++)
            {
                float time = source.length * frame / frames;
                rigs.Pose(source, time);
                checkRest.Reset();
                written.SampleAnimation(check, time);

                for (int bone = 0; bone < BoneMap.Length; bone++)
                {
                    string targetName = BoneMap[bone].Split('|')[1];
                    Transform other = checkMap[targetName];
                    result.MaxRotationErrorDeg = Mathf.Max(
                        result.MaxRotationErrorDeg,
                        Quaternion.Angle(rigs.TargetBones[bone].rotation, other.rotation));

                    Quaternion sourceDelta =
                        rigs.SourceBones[bone].rotation *
                        Quaternion.Inverse(rigs.SourceRestRotations[bone]);
                    Quaternion targetDelta =
                        rigs.TargetBones[bone].rotation *
                        Quaternion.Inverse(rigs.TargetRestRotations[bone]);
                    result.MaxSourceDeltaErrorDeg = Mathf.Max(
                        result.MaxSourceDeltaErrorDeg,
                        Quaternion.Angle(sourceDelta, targetDelta));
                }

                result.MaxPositionErrorM = Mathf.Max(
                    result.MaxPositionErrorM,
                    Vector3.Distance(
                        rigs.TargetHips.localPosition,
                        checkMap["mixamorig:Hips"].localPosition));

                Vector3 hips = checkMap["mixamorig:Hips"].position;
                Vector3 left = checkMap["mixamorig:LeftHand"].position - hips;
                Vector3 right = checkMap["mixamorig:RightHand"].position - hips;
                if (havePrevious)
                {
                    result.LeftHandTravelM += Vector3.Distance(previousLeft, left);
                    result.RightHandTravelM += Vector3.Distance(previousRight, right);
                }
                previousLeft = left;
                previousRight = right;
                havePrevious = true;

                result.SourceRootTravelM = Mathf.Max(
                    result.SourceRootTravelM,
                    Vector3.Distance(rigs.SourceRoot.position, rigs.SourceRootRestPosition));
                result.SourceRootTurnDeg = Mathf.Max(
                    result.SourceRootTurnDeg,
                    Quaternion.Angle(rigs.SourceRoot.rotation, rigs.SourceRootRestRotation));
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(check);
        }

        result.Passed =
            result.Bindings == BoneMap.Length * 4 + 3 &&
            result.TargetPaths == paths.Count &&
            result.SourcePaths == 0 &&
            result.MaxRotationErrorDeg < 0.1f &&
            result.MaxSourceDeltaErrorDeg < 0.1f &&
            result.MaxPositionErrorM < 0.0001f &&
            result.LeftHandTravelM > 0.1f &&
            result.RightHandTravelM > 0.1f;
        return result;
    }

    sealed class GripVerification
    {
        public bool Passed;
        public int Samples;
        public int ActiveSamples;
        public int FirmGripSamples;
        public float MinWeight = 1f;
        public float AverageWeight;
        public float MaxStretch;
        public float MaxAimDeg;
        public float MaxAxisErrorM;
        public int VisualBoundPaths;
        public bool LookWritten;
    }

    static GripVerification VerifyGripAndRender(AnimationClip clip, Job job)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(TargetVisualPath);
        if (prefab == null)
            throw new InvalidOperationException("Monk visual prefab is missing: " + TargetVisualPath);

        GameObject visual = UnityEngine.Object.Instantiate(prefab);
        visual.hideFlags = HideFlags.HideAndDontSave;
        TwoHandWeaponGrip grip = visual.GetComponentInChildren<TwoHandWeaponGrip>(true);
        if (grip == null)
        {
            UnityEngine.Object.DestroyImmediate(visual);
            throw new InvalidOperationException("Monk visual has no TwoHandWeaponGrip component");
        }

        foreach (SkinnedMeshRenderer renderer in
                 visual.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            renderer.forceMatrixRecalculationPerRender = true;
            renderer.updateWhenOffscreen = true;
        }

        GripVerification result = new GripVerification();
        List<string> paths = AnimationUtility.GetCurveBindings(clip)
            .Select(binding => binding.path)
            .Distinct()
            .ToList();
        result.VisualBoundPaths = paths.Count(path => visual.transform.Find(path) != null);

        const int samples = 21;
        float weightSum = 0f;
        grip.CaptureRest();
        try
        {
            for (int index = 0; index < samples; index++)
            {
                float time = clip.length * index / (samples - 1);
                clip.SampleAnimation(visual, time);
                grip.Apply();

                result.Samples++;
                result.MinWeight = Mathf.Min(result.MinWeight, grip.ActiveWeight);
                weightSum += grip.ActiveWeight;
                result.MaxStretch = Mathf.Max(result.MaxStretch, grip.ActiveStretch);
                result.MaxAimDeg = Mathf.Max(result.MaxAimDeg, grip.ActiveAimDegrees);
                if (grip.ActiveWeight > 0.01f)
                {
                    result.ActiveSamples++;
                    Vector3 fromSocket =
                        grip.FistCentreWorld - grip.WeaponSocket.position;
                    float axisError = Vector3.Cross(
                        fromSocket, grip.WeaponAxisWorld).magnitude;
                    result.MaxAxisErrorM = Mathf.Max(result.MaxAxisErrorM, axisError);
                }
                if (grip.ActiveWeight >= 0.5f)
                    result.FirmGripSamples++;
            }
            result.AverageWeight = weightSum / samples;

            // The look sheet judges the authored retarget. The runtime grip is a
            // separate, optional LateUpdate correction and must not be allowed to
            // masquerade as part of the animation being reviewed.
            grip.enabled = false;
            result.LookWritten =
                RenderComparison(clip, job.SourcePath, job.LookPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(visual);
        }

        result.Passed =
            result.VisualBoundPaths == paths.Count &&
            result.ActiveSamples >= Mathf.CeilToInt(samples * 0.75f) &&
            result.FirmGripSamples >= samples / 3 &&
            result.AverageWeight >= 0.5f &&
            result.MaxAimDeg < 5f &&
            result.LookWritten;
        return result;
    }

    /// <summary>
    /// Sheets a clip that was baked from the horizontal swing — the combo
    /// generator's output included, which is why this stays reachable with the
    /// swing source implied.
    /// </summary>
    internal static bool RenderComparison(AnimationClip clip, string lookPath) =>
        RenderComparison(clip, Swing.SourcePath, lookPath);

    static bool RenderComparison(
        AnimationClip clip,
        string sourcePath,
        string lookPath)
    {
        const int width = 280;
        const int height = 400;
        const int count = 8;
        PreviewRenderUtility preview = null;
        Texture2D sheet = null;
        RigPair rigs = null;
        SourceSkeletonDebug skeleton = null;
        try
        {
            AnimationClip source = LoadOnlyClip(sourcePath);
            rigs = RigPair.Create(sourcePath);
            skeleton = new SourceSkeletonDebug(rigs.SourceBones);

            foreach (SkinnedMeshRenderer renderer in
                     rigs.Target.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                renderer.forceMatrixRecalculationPerRender = true;
                renderer.updateWhenOffscreen = true;
            }

            preview = new PreviewRenderUtility();
            preview.camera.clearFlags = CameraClearFlags.SolidColor;
            preview.camera.backgroundColor = new Color(0.13f, 0.14f, 0.16f, 1f);
            preview.camera.fieldOfView = 32f;
            preview.camera.nearClipPlane = 0.05f;
            preview.camera.farClipPlane = 50f;
            preview.lights[0].intensity = 1.5f;
            preview.lights[0].transform.rotation = Quaternion.Euler(35f, 200f, 0f);
            preview.lights[1].intensity = 0.8f;
            preview.lights[1].transform.rotation = Quaternion.Euler(-20f, 20f, 0f);
            preview.AddSingleGO(rigs.Target);
            preview.AddSingleGO(skeleton.Root);

            // Top row: the animation exactly as sampled on its own UE4 skeleton.
            // Bottom row: the baked Mixamo result on the Monk mesh.
            sheet = new Texture2D(width * count, height * 2, TextureFormat.RGBA32, false);
            Quaternion cameraRotation = Quaternion.Euler(4f, 220f, 0f);
            preview.camera.transform.rotation = cameraRotation;

            for (int index = 0; index < count; index++)
            {
                // The last cell must be the last frame — an attack's recovery
                // pose is exactly where a bad reference pose shows itself.
                float time = clip.length * index / (count - 1);
                rigs.Pose(source, time);

                rigs.Source.transform.position = Vector3.zero;
                rigs.Target.SetActive(false);
                skeleton.Root.SetActive(true);
                skeleton.UpdateSegments();
                // Framing follows the subject. A fixed centre loses any clip
                // whose pelvis travels — a lunging attack leaves the cell empty
                // and the comparison silently shows nothing to compare.
                if (!RenderCell(preview, sheet, index * width, height,
                        width, height, cameraRotation, rigs.SourcePelvis.position))
                    return false;

                rigs.Target.transform.position = Vector3.zero;
                clip.SampleAnimation(rigs.Target, time);
                skeleton.Root.SetActive(false);
                rigs.Target.SetActive(true);
                if (!RenderCell(preview, sheet, index * width, 0,
                        width, height, cameraRotation, rigs.TargetHips.position))
                    return false;
            }

            sheet.Apply();
            Directory.CreateDirectory(Path.GetDirectoryName(lookPath));
            File.WriteAllBytes(lookPath, sheet.EncodeToPNG());
            return File.Exists(lookPath) && new FileInfo(lookPath).Length > 0;
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "Monk retarget look render failed (" + lookPath + "): " + exception);
            return false;
        }
        finally
        {
            if (sheet != null)
                UnityEngine.Object.DestroyImmediate(sheet);
            if (skeleton != null)
                skeleton.Dispose();
            if (preview != null)
                preview.Cleanup();
            if (rigs != null)
                rigs.Dispose();
        }
    }

    static bool RenderCell(
        PreviewRenderUtility preview,
        Texture2D sheet,
        int x,
        int y,
        int width,
        int height,
        Quaternion cameraRotation,
        Vector3 centre)
    {
        preview.camera.transform.position =
            centre - cameraRotation * Vector3.forward * 3.2f;
        preview.BeginStaticPreview(new Rect(0f, 0f, width, height));
        preview.Render(true);
        Texture2D cell = preview.EndStaticPreview();
        if (cell == null)
            return false;
        sheet.SetPixels(x, y, width, height, cell.GetPixels(0, 0, width, height));
        UnityEngine.Object.DestroyImmediate(cell);
        return true;
    }

    sealed class SourceSkeletonDebug : IDisposable
    {
        public readonly GameObject Root;

        readonly Transform[] bones;
        readonly Transform[] segments;
        readonly Material material;

        public SourceSkeletonDebug(Transform[] sourceBones)
        {
            bones = sourceBones.Where(IsMajorBone).ToArray();
            Root = new GameObject("UE4 source skeleton debug")
            {
                hideFlags = HideFlags.HideAndDontSave,
            };

            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
                shader = Shader.Find("Unlit/Color");
            material = new Material(shader)
            {
                hideFlags = HideFlags.HideAndDontSave,
                color = new Color(0.05f, 0.9f, 1f, 1f),
            };

            segments = new Transform[bones.Length];
            for (int index = 0; index < bones.Length; index++)
            {
                GameObject segment = GameObject.CreatePrimitive(PrimitiveType.Cube);
                segment.name = bones[index].name;
                segment.hideFlags = HideFlags.HideAndDontSave;
                UnityEngine.Object.DestroyImmediate(segment.GetComponent<Collider>());
                segment.GetComponent<Renderer>().sharedMaterial = material;
                segment.transform.SetParent(Root.transform, false);
                segments[index] = segment.transform;
            }
        }

        static bool IsMajorBone(Transform bone)
        {
            string name = bone.name;
            return name == "pelvis" || name.StartsWith("spine_", StringComparison.Ordinal) ||
                   name == "neck_01" || name == "head" ||
                   name.StartsWith("clavicle_", StringComparison.Ordinal) ||
                   name.StartsWith("upperarm_", StringComparison.Ordinal) ||
                   name.StartsWith("lowerarm_", StringComparison.Ordinal) ||
                   name == "hand_l" || name == "hand_r" ||
                   name.StartsWith("thigh_", StringComparison.Ordinal) ||
                   name.StartsWith("calf_", StringComparison.Ordinal) ||
                   name.StartsWith("foot_", StringComparison.Ordinal) ||
                   name.StartsWith("ball_", StringComparison.Ordinal);
        }

        public void UpdateSegments()
        {
            Root.transform.position = Vector3.zero;
            Root.transform.rotation = Quaternion.identity;
            Root.transform.localScale = Vector3.one;
            for (int index = 0; index < bones.Length; index++)
            {
                Transform bone = bones[index];
                Transform parent = bone.parent;
                Vector3 from = parent != null ? parent.position : bone.position;
                Vector3 to = bone.position;
                Vector3 direction = to - from;
                float length = Mathf.Max(direction.magnitude, 0.025f);
                Transform segment = segments[index];
                segment.position = (from + to) * 0.5f;
                segment.rotation = direction.sqrMagnitude > 0.000001f
                    ? Quaternion.FromToRotation(Vector3.up, direction)
                    : Quaternion.identity;
                segment.localScale = new Vector3(0.025f, length, 0.025f);
            }
        }

        public void Dispose()
        {
            if (Root != null)
                UnityEngine.Object.DestroyImmediate(Root);
            if (material != null)
                UnityEngine.Object.DestroyImmediate(material);
        }
    }

    static string BuildReport(
        AnimationClip source,
        AnimationClip output,
        string bakeSummary,
        Verification verification,
        GripVerification grip,
        Job job)
    {
        StringBuilder text = new StringBuilder();
        text.AppendLine("Monk UE4 attack retarget");
        text.AppendLine("source: " + job.SourcePath + " / " + source.name);
        text.AppendLine("target: " + TargetModelPath);
        text.AppendLine("output: " + job.OutputPath + " / " + output.name);
        text.AppendLine("bake: " + bakeSummary);
        text.AppendLine();
        text.AppendFormat(
            CultureInfo.InvariantCulture,
            "bindings: {0}; target paths {1}; source paths {2}\n",
            verification.Bindings,
            verification.TargetPaths,
            verification.SourcePaths);
        text.AppendFormat(
            CultureInfo.InvariantCulture,
            "round trip: max rotation {0:F5} deg; max hips position {1:F6} m; " +
            "source motion delta {2:F5} deg\n",
            verification.MaxRotationErrorDeg,
            verification.MaxPositionErrorM,
            verification.MaxSourceDeltaErrorDeg);
        text.AppendFormat(
            CultureInfo.InvariantCulture,
            "motion: left hand {0:F3} m; right hand {1:F3} m; " +
            "source root max {2:F3} m / {3:F2} deg\n",
            verification.LeftHandTravelM,
            verification.RightHandTravelM,
            verification.SourceRootTravelM,
            verification.SourceRootTurnDeg);
        text.AppendLine("retarget verdict: " + (verification.Passed ? "PASS" : "FAIL"));
        text.AppendLine();
        text.AppendFormat(
            CultureInfo.InvariantCulture,
            "staff grip: active {0}/{1}; firm {2}/{1}; weight min/avg {3:F3}/{4:F3}; " +
            "max stretch {5:F3}; aim {6:F2} deg; blended axis error {7:F4} m\n",
            grip.ActiveSamples,
            grip.Samples,
            grip.FirmGripSamples,
            grip.MinWeight,
            grip.AverageWeight,
            grip.MaxStretch,
            grip.MaxAimDeg,
            grip.MaxAxisErrorM);
        text.AppendFormat(
            CultureInfo.InvariantCulture,
            "visual paths: {0}; look: {1}\n",
            grip.VisualBoundPaths,
            grip.LookWritten ? job.LookPath : "FAILED");
        text.AppendLine("grip verdict: " + (grip.Passed ? "PASS" : "FAIL"));
        return text.ToString();
    }

    sealed class RigPair : IDisposable
    {
        public GameObject Source;
        public GameObject SourceReference;
        public GameObject Target;
        public Transform[] SourceBones;
        public Transform[] TargetBones;
        public Quaternion[] SourceRestRotations;
        public Quaternion[] TargetRestRotations;
        public Transform SourceRoot;
        public Transform SourcePelvis;
        public Transform TargetHips;
        public Vector3 SourceRootRestPosition;
        public Quaternion SourceRootRestRotation;
        public Vector3 SourcePelvisRestPosition;
        public Vector3 TargetHipsRestPosition;
        public float HipScale;
        public Vector3 SourceModelRestEuler;
        public Vector3 SourceRootRestLocalEuler;

        RestPose sourceRest;
        RestPose targetRest;

        public static RigPair Create(string sourcePath)
        {
            GameObject sourceAsset = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath);
            GameObject sourceReferenceAsset =
                AssetDatabase.LoadAssetAtPath<GameObject>(SourceReferencePath);
            GameObject targetAsset = AssetDatabase.LoadAssetAtPath<GameObject>(TargetModelPath);
            if (sourceAsset == null)
                throw new InvalidOperationException("Source rig is missing: " + sourcePath);
            if (sourceReferenceAsset == null)
                throw new InvalidOperationException(
                    "Source reference rig is missing: " + SourceReferencePath);
            if (targetAsset == null)
                throw new InvalidOperationException("Target rig is missing: " + TargetModelPath);

            RigPair rigs = new RigPair
            {
                Source = UnityEngine.Object.Instantiate(sourceAsset),
                SourceReference = UnityEngine.Object.Instantiate(sourceReferenceAsset),
                Target = UnityEngine.Object.Instantiate(targetAsset),
            };
            rigs.Source.hideFlags = HideFlags.HideAndDontSave;
            rigs.SourceReference.hideFlags = HideFlags.HideAndDontSave;
            rigs.Target.hideFlags = HideFlags.HideAndDontSave;
            rigs.SourceModelRestEuler = rigs.Source.transform.localEulerAngles;
            rigs.Source.transform.localPosition = Vector3.zero;
            rigs.SourceReference.transform.localPosition = Vector3.zero;
            rigs.Target.transform.localPosition = Vector3.zero;

            Dictionary<string, Transform> sourceMap = Index(rigs.Source);
            Dictionary<string, Transform> referenceMap = Index(rigs.SourceReference);
            Dictionary<string, Transform> targetMap = Index(rigs.Target);
            rigs.SourceRoot = Required(sourceMap, "root", "source");
            rigs.SourcePelvis = Required(sourceMap, "pelvis", "source");
            Required(referenceMap, "root", "source reference");
            Required(referenceMap, "pelvis", "source reference");
            rigs.TargetHips = Required(targetMap, "mixamorig:Hips", "target");
            rigs.SourceRootRestLocalEuler = rigs.SourceRoot.localEulerAngles;

            rigs.SourceBones = new Transform[BoneMap.Length];
            rigs.TargetBones = new Transform[BoneMap.Length];
            rigs.SourceRestRotations = new Quaternion[BoneMap.Length];
            rigs.TargetRestRotations = new Quaternion[BoneMap.Length];
            for (int index = 0; index < BoneMap.Length; index++)
            {
                string[] names = BoneMap[index].Split('|');
                rigs.SourceBones[index] = Required(sourceMap, names[0], "source");
                rigs.TargetBones[index] = Required(targetMap, names[1], "target");
                // The animation-only UE4 FBX imports its first animated frame as
                // the transform hierarchy's apparent rest pose. Using that pose
                // as the retarget baseline cancels the opening wind-up entirely.
                // Manny supplies a real mannequin reference skeleton. UE4's three
                // spine joints correspond to UE5's lower/mid/upper 01/03/05.
                string referenceName = ReferenceBoneName(names[0]);
                rigs.SourceRestRotations[index] = Required(
                    referenceMap, referenceName, "source reference").rotation;
                rigs.TargetRestRotations[index] = rigs.TargetBones[index].rotation;
            }

            // Bone lengths and translation scale come from this UE4 FBX itself;
            // Manny is only the rotational reference pose. Mixing Manny's taller
            // pelvis height into the displacement would bake a body-proportion
            // difference into every frame as a false crouch.
            rigs.SourceRootRestPosition = rigs.SourceRoot.position;
            rigs.SourceRootRestRotation = rigs.SourceRoot.rotation;
            rigs.SourcePelvisRestPosition = rigs.SourcePelvis.position;
            rigs.TargetHipsRestPosition = rigs.TargetHips.position;
            rigs.HipScale = rigs.TargetHipsRestPosition.y /
                            Mathf.Max(rigs.SourcePelvisRestPosition.y, 0.001f);
            rigs.sourceRest = new RestPose(rigs.Source);
            rigs.targetRest = new RestPose(rigs.Target);
            return rigs;
        }

        public void Pose(AnimationClip clip, float time)
        {
            sourceRest.Reset();
            targetRest.Reset();
            clip.SampleAnimation(Source, time);

            // SourcePelvis is below UE4's animated root, so this world-space
            // displacement carries both transforms into Mixamo's one top-level Hips.
            TargetHips.position = TargetHipsRestPosition +
                (SourcePelvis.position - SourcePelvisRestPosition) * HipScale;

            for (int index = 0; index < SourceBones.Length; index++)
            {
                TargetBones[index].rotation =
                    SourceBones[index].rotation *
                    Quaternion.Inverse(SourceRestRotations[index]) *
                    TargetRestRotations[index];
            }
        }

        public void Dispose()
        {
            if (Source != null)
                UnityEngine.Object.DestroyImmediate(Source);
            if (SourceReference != null)
                UnityEngine.Object.DestroyImmediate(SourceReference);
            if (Target != null)
                UnityEngine.Object.DestroyImmediate(Target);
        }
    }

    static string ReferenceBoneName(string sourceName)
    {
        if (sourceName == "spine_02")
            return "spine_03";
        if (sourceName == "spine_03")
            return "spine_05";
        return sourceName;
    }

    sealed class RestPose
    {
        readonly Transform[] transforms;
        readonly Vector3[] positions;
        readonly Quaternion[] rotations;
        readonly Vector3[] scales;

        public RestPose(GameObject root)
        {
            transforms = root.GetComponentsInChildren<Transform>(true);
            positions = new Vector3[transforms.Length];
            rotations = new Quaternion[transforms.Length];
            scales = new Vector3[transforms.Length];
            for (int index = 0; index < transforms.Length; index++)
            {
                positions[index] = transforms[index].localPosition;
                rotations[index] = transforms[index].localRotation;
                scales[index] = transforms[index].localScale;
            }
        }

        public void Reset()
        {
            for (int index = 0; index < transforms.Length; index++)
            {
                transforms[index].localPosition = positions[index];
                transforms[index].localRotation = rotations[index];
                transforms[index].localScale = scales[index];
            }
        }
    }

    static Dictionary<string, Transform> Index(GameObject root)
    {
        Dictionary<string, Transform> result = new Dictionary<string, Transform>();
        foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
            if (!result.ContainsKey(transform.name))
                result.Add(transform.name, transform);
        return result;
    }

    static Transform Required(
        Dictionary<string, Transform> map,
        string name,
        string label)
    {
        Transform transform;
        if (!map.TryGetValue(name, out transform))
            throw new InvalidOperationException(label + " bone is missing: " + name);
        return transform;
    }

    static string PathOf(Transform root, Transform transform)
    {
        List<string> parts = new List<string>();
        while (transform != null && transform != root)
        {
            parts.Add(transform.name);
            transform = transform.parent;
        }
        parts.Reverse();
        return string.Join("/", parts.ToArray());
    }

    static void EnsureFolder(string path)
    {
        string normalized = path.Replace('\\', '/').TrimEnd('/');
        if (AssetDatabase.IsValidFolder(normalized))
            return;

        string parent = Path.GetDirectoryName(normalized).Replace('\\', '/');
        string name = Path.GetFileName(normalized);
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, name);
    }
}
