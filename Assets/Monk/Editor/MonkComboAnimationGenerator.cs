using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Authors Monk's second basic attack from the usable part of the first swing.
/// The staff must travel back over the same physical arc to keep the right-hand
/// socket and two-hand spacing intact, but the motion is deliberately not a
/// literal reverse: it has a new anticipation, acceleration, hit stop, recovery,
/// and torso torque profile modelled after a quick quarterstaff backhand.
/// </summary>
[InitializeOnLoad]
public static class MonkComboAnimationGenerator
{
    public const string SourcePath =
        "Assets/Monk/Animations/Default/Generated/" +
        "Monk@SwingHorizontalHigh.anim";
    public const string OutputPath =
        "Assets/Monk/Animations/Default/Generated/" +
        "Monk@SwingHorizontalHigh_Combo2.anim";
    public const int SourceAttackLastFrame = 12;
    public const int OutputLastFrame = 12;

    const string RequestPath =
        "Library/MonkComboAnimationGenerator.request";
    const string ReportPath = "Temp/monk-combo2-report.txt";
    const string PreviewPath = "Temp/monk-combo2-preview.png";
    const string StaffPreviewPath = "Temp/monk-combo2-staff-preview.png";
    const float BoundaryTolerance = 0.0001f;

    // Output frames 0-12 sample only the first attack's authored frames 0-12.
    // Two opening frames settle on combo 1's finish, frames 3-8 accelerate
    // sharply through the return arc, and frames 8-9 provide a short hit stop.
    // The final three frames ease just enough for the runtime blend-out.
    static readonly float[] SourceFrameByOutputFrame =
    {
        12f,
        12f,
        11.7f,
        10.7f,
        8.9f,
        6.4f,
        3.6f,
        1.25f,
        0f,
        0f,
        0.18f,
        0.42f,
        0.7f,
    };

    // A backhand needs a new body impulse even though the weapon path comes
    // from the safe reversed source arc. These values are distributed over the
    // pelvis and three Mixamo spine joints below. Start torque is zero so combo
    // 1 -> combo 2 remains pose-continuous.
    static readonly float[] TorsoYawDegrees =
    {
        0f,
        1.5f,
        4f,
        6f,
        6.5f,
        3f,
        -2f,
        -10f,
        -17f,
        -18f,
        -15f,
        -11f,
        -7f,
    };

    static readonly float[] TorsoLeanDegrees =
    {
        0f,
        -0.5f,
        -1.5f,
        -2f,
        -1f,
        0f,
        1.5f,
        3.5f,
        5.5f,
        5.5f,
        3.5f,
        1.5f,
        0f,
    };

    static readonly Dictionary<string, float> TorsoBoneWeights = new()
    {
        { "mixamorig:Hips", 0.2f },
        { "mixamorig:Spine", 0.3f },
        { "mixamorig:Spine1", 0.3f },
        { "mixamorig:Spine2", 0.2f },
    };

    static MonkComboAnimationGenerator()
    {
        EditorApplication.delayCall += RunRequestedGeneration;
    }

    [MenuItem("NAN2026/Characters/Generate Monk Combo 2 Swing")]
    public static void Generate()
    {
        ValidateAuthoringProfile();

        AnimationClip source =
            AssetDatabase.LoadAssetAtPath<AnimationClip>(SourcePath);
        if (source == null)
        {
            throw new FileNotFoundException(
                "Monk combo 1 animation was not found.",
                SourcePath);
        }

        float frameRate = Mathf.Max(source.frameRate, 1f);
        float requiredSourceTime = SourceAttackLastFrame / frameRate;
        if (source.length + 0.0001f < requiredSourceTime)
        {
            throw new InvalidOperationException(
                "Monk combo 1 is shorter than the authored 0-12 frame " +
                "attack range.");
        }

        AnimationClip generated = new()
        {
            name = "Monk@SwingHorizontalHigh_Combo2",
            frameRate = frameRate,
            legacy = source.legacy,
            wrapMode = WrapMode.Once,
        };

        BuildRetimedCurves(source, generated, frameRate);
        AddTorsoImpulse(generated, frameRate);
        generated.EnsureQuaternionContinuity();
        AnimationUtility.SetAnimationEvents(generated, Array.Empty<AnimationEvent>());

        AnimationClipSettings settings =
            AnimationUtility.GetAnimationClipSettings(source);
        settings.startTime = 0f;
        settings.stopTime = OutputLastFrame / frameRate;
        settings.loopTime = false;
        settings.loopBlend = false;
        settings.loopBlendOrientation = false;
        settings.loopBlendPositionY = false;
        settings.loopBlendPositionXZ = false;
        AnimationUtility.SetAnimationClipSettings(generated, settings);

        AnimationClip output =
            AssetDatabase.LoadAssetAtPath<AnimationClip>(OutputPath);
        if (output == null)
        {
            AssetDatabase.CreateAsset(generated, OutputPath);
            output = generated;
        }
        else
        {
            EditorUtility.CopySerialized(generated, output);
            EditorUtility.SetDirty(output);
            UnityEngine.Object.DestroyImmediate(generated);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.ImportAsset(
            OutputPath,
            ImportAssetOptions.ForceSynchronousImport);

        output = AssetDatabase.LoadAssetAtPath<AnimationClip>(OutputPath);
        bool previewWritten =
            MonkUe4AttackRetarget.RenderComparison(output, PreviewPath);
        bool staffPreviewWritten =
            RenderStaffPreview(output, StaffPreviewPath);
        string report = Validate(
            source,
            output,
            previewWritten,
            staffPreviewWritten);
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
        File.WriteAllText(ReportPath, report);
        Debug.Log("[MonkComboAnimationGenerator] PASS\n" + report);
    }

    static void ValidateAuthoringProfile()
    {
        int expected = OutputLastFrame + 1;
        if (SourceFrameByOutputFrame.Length != expected ||
            TorsoYawDegrees.Length != expected ||
            TorsoLeanDegrees.Length != expected)
        {
            throw new InvalidOperationException(
                "Monk combo 2 authoring arrays must contain one value for " +
                "every output frame.");
        }

        if (!Mathf.Approximately(
                SourceFrameByOutputFrame[0],
                SourceAttackLastFrame) ||
            !Mathf.Approximately(TorsoYawDegrees[0], 0f) ||
            !Mathf.Approximately(TorsoLeanDegrees[0], 0f))
        {
            throw new InvalidOperationException(
                "Monk combo 2 must start at combo 1's exact final pose.");
        }

        for (int index = 0;
             index < SourceFrameByOutputFrame.Length;
             index++)
        {
            float sourceFrame = SourceFrameByOutputFrame[index];
            if (sourceFrame < 0f || sourceFrame > SourceAttackLastFrame)
            {
                throw new InvalidOperationException(
                    "Monk combo 2 samples outside source frames 0-12.");
            }
        }
    }

    static void BuildRetimedCurves(
        AnimationClip source,
        AnimationClip destination,
        float frameRate)
    {
        EditorCurveBinding[] bindings =
            AnimationUtility.GetCurveBindings(source);
        for (int bindingIndex = 0;
             bindingIndex < bindings.Length;
             bindingIndex++)
        {
            EditorCurveBinding binding = bindings[bindingIndex];
            AnimationCurve sourceCurve =
                AnimationUtility.GetEditorCurve(source, binding);
            if (sourceCurve == null)
                continue;

            Keyframe[] keys =
                new Keyframe[SourceFrameByOutputFrame.Length];
            for (int outputFrame = 0;
                 outputFrame < SourceFrameByOutputFrame.Length;
                 outputFrame++)
            {
                float sourceTime =
                    SourceFrameByOutputFrame[outputFrame] / frameRate;
                keys[outputFrame] = new Keyframe(
                    outputFrame / frameRate,
                    sourceCurve.Evaluate(sourceTime));
            }

            AnimationCurve outputCurve = new(keys)
            {
                preWrapMode = WrapMode.ClampForever,
                postWrapMode = WrapMode.ClampForever,
            };
            SetLinearTangents(outputCurve);
            AnimationUtility.SetEditorCurve(
                destination,
                binding,
                outputCurve);
        }

        RetimeObjectCurves(source, destination, frameRate);
    }

    static void RetimeObjectCurves(
        AnimationClip source,
        AnimationClip destination,
        float frameRate)
    {
        EditorCurveBinding[] bindings =
            AnimationUtility.GetObjectReferenceCurveBindings(source);
        for (int bindingIndex = 0;
             bindingIndex < bindings.Length;
             bindingIndex++)
        {
            EditorCurveBinding binding = bindings[bindingIndex];
            ObjectReferenceKeyframe[] sourceKeys =
                AnimationUtility.GetObjectReferenceCurve(source, binding);
            if (sourceKeys == null || sourceKeys.Length == 0)
                continue;

            List<ObjectReferenceKeyframe> outputKeys = new();
            UnityEngine.Object previous = null;
            bool hasPrevious = false;
            for (int outputFrame = 0;
                 outputFrame < SourceFrameByOutputFrame.Length;
                 outputFrame++)
            {
                float sourceTime =
                    SourceFrameByOutputFrame[outputFrame] / frameRate;
                UnityEngine.Object value =
                    EvaluateObjectCurve(sourceKeys, sourceTime);
                if (hasPrevious && value == previous)
                    continue;

                outputKeys.Add(new ObjectReferenceKeyframe
                {
                    time = outputFrame / frameRate,
                    value = value,
                });
                previous = value;
                hasPrevious = true;
            }

            AnimationUtility.SetObjectReferenceCurve(
                destination,
                binding,
                outputKeys.ToArray());
        }
    }

    static UnityEngine.Object EvaluateObjectCurve(
        ObjectReferenceKeyframe[] keys,
        float time)
    {
        UnityEngine.Object value = keys[0].value;
        for (int index = 1; index < keys.Length; index++)
        {
            if (keys[index].time > time + 0.00001f)
                break;
            value = keys[index].value;
        }
        return value;
    }

    static void AddTorsoImpulse(
        AnimationClip clip,
        float frameRate)
    {
        EditorCurveBinding[] bindings =
            AnimationUtility.GetCurveBindings(clip);
        string[] paths = bindings
            .Where(binding => IsQuaternionProperty(binding.propertyName))
            .Select(binding => binding.path)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        for (int pathIndex = 0; pathIndex < paths.Length; pathIndex++)
        {
            string path = paths[pathIndex];
            string boneName = LastPathSegment(path);
            if (!TorsoBoneWeights.TryGetValue(
                    boneName,
                    out float boneWeight))
            {
                continue;
            }

            EditorCurveBinding xBinding =
                FindBinding(bindings, path, "m_LocalRotation.x");
            EditorCurveBinding yBinding =
                FindBinding(bindings, path, "m_LocalRotation.y");
            EditorCurveBinding zBinding =
                FindBinding(bindings, path, "m_LocalRotation.z");
            EditorCurveBinding wBinding =
                FindBinding(bindings, path, "m_LocalRotation.w");
            AnimationCurve x = AnimationUtility.GetEditorCurve(clip, xBinding);
            AnimationCurve y = AnimationUtility.GetEditorCurve(clip, yBinding);
            AnimationCurve z = AnimationUtility.GetEditorCurve(clip, zBinding);
            AnimationCurve w = AnimationUtility.GetEditorCurve(clip, wBinding);
            if (x == null || y == null || z == null || w == null)
                continue;

            Keyframe[] xKeys = new Keyframe[OutputLastFrame + 1];
            Keyframe[] yKeys = new Keyframe[OutputLastFrame + 1];
            Keyframe[] zKeys = new Keyframe[OutputLastFrame + 1];
            Keyframe[] wKeys = new Keyframe[OutputLastFrame + 1];
            Quaternion previous = Quaternion.identity;
            for (int frame = 0; frame <= OutputLastFrame; frame++)
            {
                float time = frame / frameRate;
                Quaternion sourceRotation = Normalize(new Quaternion(
                    x.Evaluate(time),
                    y.Evaluate(time),
                    z.Evaluate(time),
                    w.Evaluate(time)));
                Quaternion impulse =
                    Quaternion.AngleAxis(
                        TorsoYawDegrees[frame] * boneWeight,
                        Vector3.up) *
                    Quaternion.AngleAxis(
                        TorsoLeanDegrees[frame] * boneWeight,
                        Vector3.right);
                Quaternion result = Normalize(impulse * sourceRotation);
                if (frame > 0 && Quaternion.Dot(previous, result) < 0f)
                    result = Negate(result);
                previous = result;

                xKeys[frame] = new Keyframe(time, result.x);
                yKeys[frame] = new Keyframe(time, result.y);
                zKeys[frame] = new Keyframe(time, result.z);
                wKeys[frame] = new Keyframe(time, result.w);
            }

            SetQuaternionCurve(clip, xBinding, xKeys);
            SetQuaternionCurve(clip, yBinding, yKeys);
            SetQuaternionCurve(clip, zBinding, zKeys);
            SetQuaternionCurve(clip, wBinding, wKeys);
        }
    }

    static void SetQuaternionCurve(
        AnimationClip clip,
        EditorCurveBinding binding,
        Keyframe[] keys)
    {
        AnimationCurve curve = new(keys)
        {
            preWrapMode = WrapMode.ClampForever,
            postWrapMode = WrapMode.ClampForever,
        };
        SetLinearTangents(curve);
        AnimationUtility.SetEditorCurve(clip, binding, curve);
    }

    static void SetLinearTangents(AnimationCurve curve)
    {
        for (int index = 0; index < curve.length; index++)
        {
            AnimationUtility.SetKeyLeftTangentMode(
                curve,
                index,
                AnimationUtility.TangentMode.Linear);
            AnimationUtility.SetKeyRightTangentMode(
                curve,
                index,
                AnimationUtility.TangentMode.Linear);
        }
    }

    static EditorCurveBinding FindBinding(
        EditorCurveBinding[] bindings,
        string path,
        string propertyName)
    {
        for (int index = 0; index < bindings.Length; index++)
        {
            if (bindings[index].path == path &&
                bindings[index].propertyName == propertyName)
            {
                return bindings[index];
            }
        }

        return default;
    }

    static bool IsQuaternionProperty(string propertyName) =>
        propertyName.StartsWith(
            "m_LocalRotation.",
            StringComparison.Ordinal);

    static string LastPathSegment(string path)
    {
        int separator = path.LastIndexOf('/');
        return separator >= 0 ? path[(separator + 1)..] : path;
    }

    static Quaternion Normalize(Quaternion value)
    {
        float magnitude = Mathf.Sqrt(
            value.x * value.x +
            value.y * value.y +
            value.z * value.z +
            value.w * value.w);
        if (magnitude <= 0.000001f)
            return Quaternion.identity;
        float inverse = 1f / magnitude;
        return new Quaternion(
            value.x * inverse,
            value.y * inverse,
            value.z * inverse,
            value.w * inverse);
    }

    static Quaternion Negate(Quaternion value) => new(
        -value.x,
        -value.y,
        -value.z,
        -value.w);

    static bool RenderStaffPreview(
        AnimationClip clip,
        string outputPath)
    {
        const int width = 280;
        const int height = 400;
        const int sampleCount = 7;
        PreviewRenderUtility preview = null;
        Texture2D sheet = null;
        GameObject instance = null;
        try
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                MonkRuntimeSetup.VisualPrefabPath);
            if (prefab == null)
                return false;

            instance = UnityEngine.Object.Instantiate(prefab);
            instance.hideFlags = HideFlags.HideAndDontSave;
            foreach (SkinnedMeshRenderer renderer in
                     instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                renderer.forceMatrixRecalculationPerRender = true;
                renderer.updateWhenOffscreen = true;
            }

            preview = new PreviewRenderUtility();
            preview.camera.clearFlags = CameraClearFlags.SolidColor;
            preview.camera.backgroundColor =
                new Color(0.13f, 0.14f, 0.16f, 1f);
            preview.camera.fieldOfView = 32f;
            preview.camera.nearClipPlane = 0.05f;
            preview.camera.farClipPlane = 50f;
            preview.lights[0].intensity = 1.5f;
            preview.lights[0].transform.rotation =
                Quaternion.Euler(35f, 200f, 0f);
            preview.lights[1].intensity = 0.8f;
            preview.lights[1].transform.rotation =
                Quaternion.Euler(-20f, 20f, 0f);
            preview.AddSingleGO(instance);

            sheet = new Texture2D(
                width * sampleCount,
                height,
                TextureFormat.RGBA32,
                false);
            Quaternion cameraRotation = Quaternion.Euler(5f, 220f, 0f);
            preview.camera.transform.rotation = cameraRotation;
            for (int index = 0; index < sampleCount; index++)
            {
                float time = clip.length * index / (sampleCount - 1);
                clip.SampleAnimation(instance, time);
                if (!RenderPreviewCell(
                        preview,
                        sheet,
                        index * width,
                        width,
                        height,
                        cameraRotation))
                {
                    return false;
                }
            }

            sheet.Apply();
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            File.WriteAllBytes(outputPath, sheet.EncodeToPNG());
            return File.Exists(outputPath) &&
                   new FileInfo(outputPath).Length > 0;
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "Monk combo 2 staff preview failed: " + exception);
            return false;
        }
        finally
        {
            if (sheet != null)
                UnityEngine.Object.DestroyImmediate(sheet);
            if (preview != null)
                preview.Cleanup();
            if (instance != null)
                UnityEngine.Object.DestroyImmediate(instance);
        }
    }

    static bool RenderPreviewCell(
        PreviewRenderUtility preview,
        Texture2D sheet,
        int x,
        int width,
        int height,
        Quaternion cameraRotation)
    {
        Vector3 centre = new(0f, 0.95f, 0f);
        preview.camera.transform.position =
            centre - cameraRotation * Vector3.forward * 3.2f;
        preview.BeginStaticPreview(new Rect(0f, 0f, width, height));
        preview.Render(true);
        Texture2D cell = preview.EndStaticPreview();
        if (cell == null)
            return false;
        sheet.SetPixels(
            x,
            0,
            width,
            height,
            cell.GetPixels(0, 0, width, height));
        UnityEngine.Object.DestroyImmediate(cell);
        return true;
    }

    static string Validate(
        AnimationClip source,
        AnimationClip generated,
        bool previewWritten,
        bool staffPreviewWritten)
    {
        if (generated == null)
        {
            throw new MissingReferenceException(
                "Generated Monk combo 2 animation could not be loaded.");
        }

        EditorCurveBinding[] sourceBindings =
            AnimationUtility.GetCurveBindings(source);
        EditorCurveBinding[] generatedBindings =
            AnimationUtility.GetCurveBindings(generated);
        if (sourceBindings.Length != generatedBindings.Length)
        {
            throw new InvalidOperationException(
                "Monk combo 2 curve count does not match combo 1.");
        }

        float frameRate = Mathf.Max(source.frameRate, 1f);
        float sourceEndTime = SourceAttackLastFrame / frameRate;
        float expectedDuration = OutputLastFrame / frameRate;
        float maxJoinError = 0f;
        float maxRetimedErrorOutsideTorso = 0f;
        int torsoCurveCount = 0;
        int movingUpperBodyCurves = 0;
        for (int index = 0; index < sourceBindings.Length; index++)
        {
            EditorCurveBinding binding = sourceBindings[index];
            AnimationCurve sourceCurve =
                AnimationUtility.GetEditorCurve(source, binding);
            AnimationCurve generatedCurve =
                AnimationUtility.GetEditorCurve(generated, binding);
            if (sourceCurve == null || generatedCurve == null)
            {
                throw new InvalidOperationException(
                    "Monk combo 2 is missing curve " +
                    $"{binding.path}/{binding.propertyName}.");
            }

            maxJoinError = Mathf.Max(
                maxJoinError,
                Mathf.Abs(
                    sourceCurve.Evaluate(sourceEndTime) -
                    generatedCurve.Evaluate(0f)));

            bool torsoCurve =
                TorsoBoneWeights.ContainsKey(
                    LastPathSegment(binding.path)) &&
                IsQuaternionProperty(binding.propertyName);
            if (torsoCurve)
                torsoCurveCount++;

            float minimum = float.PositiveInfinity;
            float maximum = float.NegativeInfinity;
            for (int frame = 0; frame <= OutputLastFrame; frame++)
            {
                float outputTime = frame / frameRate;
                float generatedValue = generatedCurve.Evaluate(outputTime);
                minimum = Mathf.Min(minimum, generatedValue);
                maximum = Mathf.Max(maximum, generatedValue);
                if (torsoCurve)
                    continue;

                float sourceTime =
                    SourceFrameByOutputFrame[frame] / frameRate;
                maxRetimedErrorOutsideTorso = Mathf.Max(
                    maxRetimedErrorOutsideTorso,
                    Mathf.Abs(
                        sourceCurve.Evaluate(sourceTime) -
                        generatedValue));
            }

            if (IsUpperBodyPath(binding.path) &&
                maximum - minimum > 0.002f)
            {
                movingUpperBodyCurves++;
            }
        }

        if (Mathf.Abs(generated.length - expectedDuration) > 0.0001f ||
            maxJoinError > BoundaryTolerance ||
            maxRetimedErrorOutsideTorso > BoundaryTolerance ||
            torsoCurveCount < 16 ||
            movingUpperBodyCurves < 20)
        {
            throw new InvalidOperationException(
                "Monk combo 2 failed authored backhand validation.");
        }

        return
            $"reference: POE2 Ice Strike first two hits @ 01:57.60-01:58.48\n" +
            $"source: {SourcePath} frames 0-{SourceAttackLastFrame}\n" +
            $"output: {OutputPath} frames 0-{OutputLastFrame}\n" +
            $"duration: {generated.length:F6}s\n" +
            $"frame rate: {generated.frameRate:F1}\n" +
            $"float curves: {generatedBindings.Length}\n" +
            $"torso impulse curves: {torsoCurveCount}\n" +
            $"moving upper-body curves: {movingUpperBodyCurves}\n" +
            $"combo1 end -> combo2 start max error: {maxJoinError:E6}\n" +
            $"retimed non-torso max error: " +
            $"{maxRetimedErrorOutsideTorso:E6}\n" +
            $"pose preview: {(previewWritten ? PreviewPath : "FAILED")}\n" +
            $"staff preview: " +
            $"{(staffPreviewWritten ? StaffPreviewPath : "FAILED")}";
    }

    static bool IsUpperBodyPath(string path) =>
        path.IndexOf("Spine", StringComparison.Ordinal) >= 0 ||
        path.IndexOf("Shoulder", StringComparison.Ordinal) >= 0 ||
        path.IndexOf("Arm", StringComparison.Ordinal) >= 0 ||
        path.IndexOf("Hand", StringComparison.Ordinal) >= 0;

    static void RunRequestedGeneration()
    {
        if (!File.Exists(RequestPath))
            return;

        File.Delete(RequestPath);
        try
        {
            Generate();
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }
}
