using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Bakes Monk@Smash source frames 0-40 into a standalone clip whose timeline
/// is compressed to one third of the source duration. The output keeps 41
/// sampled poses but raises the clip frame rate from 30fps to 90fps.
/// </summary>
[InitializeOnLoad]
public static class MonkSmashAnimationGenerator
{
    public const string SourcePath =
        "Assets/Monk/Animations/Default/Monk@Smash.fbx";
    public const string OutputPath =
        "Assets/Monk/Animations/Default/Generated/" +
        "Monk@Smash_0_40_3x.anim";
    public const int SourceStartFrame = 0;
    public const int SourceEndFrame = 40;
    public const float SpeedMultiplier = 3f;

    static readonly string RequestPath = Path.Combine(
        Directory.GetParent(Application.dataPath)!.FullName,
        "Library",
        "MonkSmashAnimationGenerator.request");
    const float TimeTolerance = 0.0001f;
    const float ValueTolerance = 0.001f;

    static MonkSmashAnimationGenerator()
    {
        EditorApplication.delayCall += RunRequestedGeneration;
        EditorApplication.update += RunRequestedGeneration;
    }

    [MenuItem("NAN2026/Characters/Generate Monk Smash 0-40 3x")]
    public static void Generate()
    {
        AnimationClip source = LoadAnimationClip(SourcePath);
        if (source == null)
        {
            throw new FileNotFoundException(
                "Monk@Smash source animation was not found.",
                SourcePath);
        }

        float sourceFrameRate = Mathf.Max(source.frameRate, 1f);
        float sourceEndTime = SourceEndFrame / sourceFrameRate;
        if (source.length + TimeTolerance < sourceEndTime)
        {
            throw new InvalidOperationException(
                "Monk@Smash is shorter than source frame 40.");
        }

        float outputFrameRate = sourceFrameRate * SpeedMultiplier;
        float outputDuration =
            (SourceEndFrame - SourceStartFrame) / outputFrameRate;
        AnimationClip generated = new()
        {
            name = "Monk@Smash_0_40_3x",
            frameRate = outputFrameRate,
            legacy = source.legacy,
            wrapMode = WrapMode.Once,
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
        BakeEvents(source, generated, sourceFrameRate);

        AnimationClipSettings settings =
            AnimationUtility.GetAnimationClipSettings(source);
        settings.startTime = 0f;
        settings.stopTime = outputDuration;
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
        Validate(
            source,
            output,
            sourceFrameRate,
            outputFrameRate,
            outputDuration);

        Debug.Log(
            "[MonkSmashAnimationGenerator] PASS: " +
            $"source frames {SourceStartFrame}-{SourceEndFrame} / " +
            $"{sourceFrameRate:F2}fps -> {outputFrameRate:F2}fps / " +
            $"{outputDuration:F4}s / {OutputPath}");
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
                continue;

            int outputKeyCount =
                SourceEndFrame - SourceStartFrame + 1;
            Keyframe[] keys = new Keyframe[outputKeyCount];
            for (int keyIndex = 0;
                 keyIndex < outputKeyCount;
                 keyIndex++)
            {
                int sourceFrame = SourceStartFrame + keyIndex;
                keys[keyIndex] = new Keyframe(
                    keyIndex / outputFrameRate,
                    sourceCurve.Evaluate(sourceFrame / sourceFrameRate));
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
            if (sourceKeys == null || sourceKeys.Length == 0)
                continue;

            List<ObjectReferenceKeyframe> outputKeys = new();
            UnityEngine.Object previous = null;
            bool hasPrevious = false;
            int outputKeyCount =
                SourceEndFrame - SourceStartFrame + 1;
            for (int keyIndex = 0;
                 keyIndex < outputKeyCount;
                 keyIndex++)
            {
                int sourceFrame = SourceStartFrame + keyIndex;
                UnityEngine.Object value = EvaluateObjectCurve(
                    sourceKeys,
                    sourceFrame / sourceFrameRate);
                if (hasPrevious && value == previous)
                    continue;

                outputKeys.Add(new ObjectReferenceKeyframe
                {
                    time = keyIndex / outputFrameRate,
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

    static void BakeEvents(
        AnimationClip source,
        AnimationClip destination,
        float sourceFrameRate)
    {
        float sourceStartTime = SourceStartFrame / sourceFrameRate;
        float sourceEndTime = SourceEndFrame / sourceFrameRate;
        AnimationEvent[] events = AnimationUtility
            .GetAnimationEvents(source)
            .Where(animationEvent =>
                animationEvent.time + TimeTolerance >= sourceStartTime &&
                animationEvent.time <= sourceEndTime + TimeTolerance)
            .ToArray();
        for (int index = 0; index < events.Length; index++)
        {
            events[index].time =
                (events[index].time - sourceStartTime) /
                SpeedMultiplier;
        }
        AnimationUtility.SetAnimationEvents(destination, events);
    }

    static UnityEngine.Object EvaluateObjectCurve(
        ObjectReferenceKeyframe[] keys,
        float time)
    {
        UnityEngine.Object value = keys[0].value;
        for (int index = 1; index < keys.Length; index++)
        {
            if (keys[index].time > time + TimeTolerance)
                break;
            value = keys[index].value;
        }
        return value;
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

    static void Validate(
        AnimationClip source,
        AnimationClip output,
        float sourceFrameRate,
        float outputFrameRate,
        float outputDuration)
    {
        if (output == null ||
            !Mathf.Approximately(output.frameRate, outputFrameRate) ||
            Mathf.Abs(output.length - outputDuration) > TimeTolerance)
        {
            throw new InvalidOperationException(
                "Generated Monk Smash has incorrect timing metadata.");
        }

        EditorCurveBinding[] sourceBindings =
            AnimationUtility.GetCurveBindings(source);
        EditorCurveBinding[] outputBindings =
            AnimationUtility.GetCurveBindings(output);
        if (sourceBindings.Length == 0 ||
            outputBindings.Length != sourceBindings.Length)
        {
            throw new InvalidOperationException(
                "Generated Monk Smash did not retain every source curve.");
        }

        int[] validationFrames =
        {
            SourceStartFrame,
            (SourceStartFrame + SourceEndFrame) / 2,
            SourceEndFrame,
        };
        float maximumValueError = 0f;
        for (int bindingIndex = 0;
             bindingIndex < sourceBindings.Length;
             bindingIndex++)
        {
            EditorCurveBinding sourceBinding = sourceBindings[bindingIndex];
            EditorCurveBinding outputBinding = outputBindings.FirstOrDefault(
                binding =>
                    binding.path == sourceBinding.path &&
                    binding.propertyName == sourceBinding.propertyName &&
                    binding.type == sourceBinding.type);
            if (string.IsNullOrEmpty(outputBinding.propertyName))
            {
                throw new InvalidOperationException(
                    "Generated Monk Smash is missing a curve binding: " +
                    $"{sourceBinding.path}/{sourceBinding.propertyName}.");
            }

            AnimationCurve sourceCurve =
                AnimationUtility.GetEditorCurve(source, sourceBinding);
            AnimationCurve outputCurve =
                AnimationUtility.GetEditorCurve(output, outputBinding);
            for (int frameIndex = 0;
                 frameIndex < validationFrames.Length;
                 frameIndex++)
            {
                int sourceFrame = validationFrames[frameIndex];
                float sourceValue = sourceCurve.Evaluate(
                    sourceFrame / sourceFrameRate);
                float outputValue = outputCurve.Evaluate(
                    (sourceFrame - SourceStartFrame) /
                    outputFrameRate);
                maximumValueError = Mathf.Max(
                    maximumValueError,
                    Mathf.Abs(sourceValue - outputValue));
            }
        }

        if (maximumValueError > ValueTolerance)
        {
            throw new InvalidOperationException(
                "Generated Monk Smash changed sampled pose values " +
                $"({maximumValueError:F6}).");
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

    static void RunRequestedGeneration()
    {
        if (!File.Exists(RequestPath) ||
            EditorApplication.isPlayingOrWillChangePlaymode ||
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
