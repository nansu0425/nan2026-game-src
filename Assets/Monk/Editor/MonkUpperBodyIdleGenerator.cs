using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Extracts the original Smash poses used by pre-trim combo frames 0-10 for
/// use as Monk's looping upper-body idle override.
/// </summary>
[InitializeOnLoad]
public static class MonkUpperBodyIdleGenerator
{
    public const string SourcePath =
        "Assets/Monk/Animations/Default/Generated/" +
        "Monk@Smash_0_40_3x.anim";
    public const string OutputPath =
        "Assets/Monk/Animations/Default/Generated/" +
        "Monk@Smash_0_10_UpperBodyIdle.anim";
    public const int StartFrame = 0;
    public const int EndFrame = 10;

    static readonly string RequestPath = Path.Combine(
        Directory.GetParent(Application.dataPath)!.FullName,
        "Library",
        "MonkUpperBodyIdleGenerator.request");
    const float TimeTolerance = 0.0001f;
    const float ValueTolerance = 0.001f;

    static MonkUpperBodyIdleGenerator()
    {
        EditorApplication.delayCall += RunRequestedGeneration;
        EditorApplication.update += RunRequestedGeneration;
    }

    [MenuItem("NAN2026/Characters/Generate Monk Upper Body Idle")]
    public static void Generate()
    {
        AnimationClip source = LoadAnimationClip(SourcePath);
        if (source == null)
        {
            throw new FileNotFoundException(
                "The Monk Smash/Swing source clip is missing.",
                SourcePath);
        }

        float sourceFrameRate = Mathf.Max(source.frameRate, 1f);
        float outputFrameRate =
            sourceFrameRate /
            MonkSmashSwingBlendGenerator.DurationScale;
        float sourceEndTime = EndFrame / sourceFrameRate;
        if (source.length + TimeTolerance < sourceEndTime)
        {
            throw new InvalidOperationException(
                $"The source clip does not contain frame {EndFrame}.");
        }

        AnimationClip generated = new()
        {
            name = "Monk@Smash_0_10_UpperBodyIdle",
            frameRate = outputFrameRate,
            legacy = source.legacy,
            wrapMode = WrapMode.Loop,
        };
        BakeFloatCurves(
            source,
            generated,
            sourceFrameRate,
            outputFrameRate);
        BakeObjectCurves(
            source,
            generated,
            sourceFrameRate,
            outputFrameRate);
        AnimationUtility.SetAnimationEvents(
            generated,
            Array.Empty<AnimationEvent>());

        AnimationClipSettings settings =
            AnimationUtility.GetAnimationClipSettings(source);
        settings.startTime = 0f;
        settings.stopTime =
            (EndFrame - StartFrame) / outputFrameRate;
        settings.loopTime = true;
        // Preserve the requested source samples exactly. Unity's Loop Pose
        // bake rewrites the final pose, so only timeline looping is enabled.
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
        ValidateOutput(
            source,
            output,
            sourceFrameRate,
            outputFrameRate);
        MonkRuntimeSetup.Apply();

        Debug.Log(
            "[MonkUpperBodyIdleGenerator] PASS: " +
            $"frames {StartFrame}-{EndFrame} / " +
            $"{outputFrameRate:F2}fps / {output.length:F4}s / looping / " +
            OutputPath);
    }

    static void BakeFloatCurves(
        AnimationClip source,
        AnimationClip destination,
        float sourceFrameRate,
        float outputFrameRate)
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
            {
                throw new InvalidOperationException(
                    "A source animation curve could not be read.");
            }

            Keyframe[] keys = new Keyframe[EndFrame - StartFrame + 1];
            for (int frame = StartFrame; frame <= EndFrame; frame++)
            {
                keys[frame - StartFrame] = new Keyframe(
                    (frame - StartFrame) / outputFrameRate,
                    sourceCurve.Evaluate(frame / sourceFrameRate));
            }

            AnimationCurve outputCurve = new(keys)
            {
                preWrapMode = WrapMode.Loop,
                postWrapMode = WrapMode.Loop,
            };
            SetLinearTangents(outputCurve);
            AnimationUtility.SetEditorCurve(
                destination,
                binding,
                outputCurve);
        }
    }

    static void BakeObjectCurves(
        AnimationClip source,
        AnimationClip destination,
        float sourceFrameRate,
        float outputFrameRate)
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
            List<ObjectReferenceKeyframe> outputKeys = new();
            UnityEngine.Object previous = null;
            bool hasPrevious = false;
            for (int frame = StartFrame; frame <= EndFrame; frame++)
            {
                UnityEngine.Object value = EvaluateObjectCurve(
                    sourceKeys,
                    frame / sourceFrameRate);
                if (hasPrevious && value == previous)
                    continue;
                outputKeys.Add(new ObjectReferenceKeyframe
                {
                    time = (frame - StartFrame) / outputFrameRate,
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
        if (keys == null || keys.Length == 0)
            return null;

        UnityEngine.Object value = keys[0].value;
        for (int index = 1; index < keys.Length; index++)
        {
            if (keys[index].time > time + TimeTolerance)
                break;
            value = keys[index].value;
        }
        return value;
    }

    static void ValidateOutput(
        AnimationClip source,
        AnimationClip output,
        float sourceFrameRate,
        float outputFrameRate)
    {
        if (output == null ||
            !Mathf.Approximately(output.frameRate, outputFrameRate) ||
            Mathf.Abs(
                output.length -
                (EndFrame - StartFrame) / outputFrameRate) >
                TimeTolerance ||
            !output.isLooping)
        {
            throw new InvalidOperationException(
                "The generated upper-body idle clip settings are invalid.");
        }

        EditorCurveBinding[] sourceBindings =
            AnimationUtility.GetCurveBindings(source);
        EditorCurveBinding[] outputBindings =
            AnimationUtility.GetCurveBindings(output);
        if (sourceBindings.Length != outputBindings.Length)
        {
            throw new InvalidOperationException(
                "The generated upper-body idle lost transform curves.");
        }

        Dictionary<string, AnimationCurve> outputCurves =
            outputBindings.ToDictionary(
                CurveKey,
                binding => AnimationUtility.GetEditorCurve(output, binding));
        foreach (EditorCurveBinding binding in sourceBindings)
        {
            AnimationCurve sourceCurve =
                AnimationUtility.GetEditorCurve(source, binding);
            if (!outputCurves.TryGetValue(
                    CurveKey(binding),
                    out AnimationCurve outputCurve))
            {
                throw new InvalidOperationException(
                    "A generated upper-body idle binding is missing.");
            }

            for (int frame = StartFrame; frame <= EndFrame; frame++)
            {
                float expected =
                    sourceCurve.Evaluate(frame / sourceFrameRate);
                int outputKeyIndex = frame - StartFrame;
                if (outputCurve.length != EndFrame - StartFrame + 1)
                {
                    throw new InvalidOperationException(
                        "A generated upper-body idle curve has an " +
                        "unexpected key count.");
                }
                Keyframe outputKey = outputCurve.keys[outputKeyIndex];
                float expectedTime = outputKeyIndex / outputFrameRate;
                float actual = outputKey.value;
                if (Mathf.Abs(outputKey.time - expectedTime) >
                    TimeTolerance)
                {
                    throw new InvalidOperationException(
                        "A generated upper-body idle key is off-frame.");
                }
                if (Mathf.Abs(expected - actual) > ValueTolerance)
                {
                    throw new InvalidOperationException(
                        "A generated upper-body idle sample does not " +
                        $"match its source: {binding.path} / " +
                        $"{binding.propertyName} / frame {frame} / " +
                        $"expected {expected:R} / actual {actual:R}.");
                }
            }
        }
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

    static string CurveKey(EditorCurveBinding binding) =>
        binding.path + "\n" +
        binding.propertyName + "\n" +
        binding.type.FullName;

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

    static void RunRequestedGeneration()
    {
        if (!File.Exists(RequestPath) ||
            EditorApplication.isCompiling ||
            EditorApplication.isUpdating)
        {
            return;
        }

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
