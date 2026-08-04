using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Bakes HeavyWeaponSwing frames 43-86 into the standalone Monk bell-summon
/// clip used at runtime.
/// </summary>
[InitializeOnLoad]
public static class MonkBellSummonAnimationGenerator
{
    public const string SourcePath =
        "Assets/Monk/Animations/Default/Monk@HeavyWeaponSwing.fbx";
    public const string OutputPath =
        "Assets/Monk/Animations/Default/Generated/" +
        "Monk@HeavyWeaponSwing_43_86_BellSummon.anim";
    public const int SourceStartFrame = 43;
    public const int SourceEndFrame = 86;

    const float TimeTolerance = 0.0001f;
    const float ValueTolerance = 0.001f;
    static readonly string RequestPath = Path.Combine(
        Directory.GetParent(Application.dataPath)!.FullName,
        "Library",
        "MonkBellSummonAnimationGenerator.request");

    static MonkBellSummonAnimationGenerator()
    {
        EditorApplication.delayCall += RunRequestedGeneration;
        EditorApplication.update -= RunRequestedGeneration;
        EditorApplication.update += RunRequestedGeneration;
    }

    [MenuItem("NAN2026/Characters/Generate Monk Bell Summon 43-86")]
    public static void Generate()
    {
        AnimationClip source = LoadAnimationClip(SourcePath);
        if (source == null)
        {
            throw new FileNotFoundException(
                "Monk@HeavyWeaponSwing source animation was not found.",
                SourcePath);
        }

        float frameRate = Mathf.Max(source.frameRate, 1f);
        float sourceEndTime = SourceEndFrame / frameRate;
        if (source.length + TimeTolerance < sourceEndTime)
        {
            throw new InvalidOperationException(
                "Monk@HeavyWeaponSwing is shorter than source frame 86.");
        }

        float outputDuration =
            (SourceEndFrame - SourceStartFrame) / frameRate;
        AnimationClip generated = new()
        {
            name = "Monk@HeavyWeaponSwing_43_86_BellSummon",
            frameRate = frameRate,
            legacy = source.legacy,
            wrapMode = WrapMode.Once,
        };

        BakeFloatCurves(source, generated, frameRate);
        BakeObjectCurves(source, generated, frameRate);
        AnimationUtility.SetAnimationEvents(
            generated,
            Array.Empty<AnimationEvent>());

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
        Validate(source, output, frameRate, outputDuration);

        Debug.Log(
            "[MonkBellSummonAnimationGenerator] PASS: " +
            $"source frames {SourceStartFrame}-{SourceEndFrame} / " +
            $"{frameRate:F2}fps / {outputDuration:F4}s / {OutputPath}");
    }

    static void BakeFloatCurves(
        AnimationClip source,
        AnimationClip destination,
        float frameRate)
    {
        EditorCurveBinding[] bindings =
            AnimationUtility.GetCurveBindings(source);
        int keyCount = SourceEndFrame - SourceStartFrame + 1;
        for (int bindingIndex = 0;
             bindingIndex < bindings.Length;
             bindingIndex++)
        {
            EditorCurveBinding binding = bindings[bindingIndex];
            AnimationCurve sourceCurve =
                AnimationUtility.GetEditorCurve(source, binding);
            if (sourceCurve == null)
                continue;

            Keyframe[] keys = new Keyframe[keyCount];
            for (int keyIndex = 0; keyIndex < keyCount; keyIndex++)
            {
                int sourceFrame = SourceStartFrame + keyIndex;
                keys[keyIndex] = new Keyframe(
                    keyIndex / frameRate,
                    sourceCurve.Evaluate(sourceFrame / frameRate));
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
            for (int sourceFrame = SourceStartFrame;
                 sourceFrame <= SourceEndFrame;
                 sourceFrame++)
            {
                UnityEngine.Object value = EvaluateObjectCurve(
                    sourceKeys,
                    sourceFrame / frameRate);
                if (hasPrevious && value == previous)
                    continue;

                outputKeys.Add(new ObjectReferenceKeyframe
                {
                    time = (sourceFrame - SourceStartFrame) / frameRate,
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
        float frameRate,
        float outputDuration)
    {
        if (output == null ||
            !Mathf.Approximately(output.frameRate, frameRate) ||
            Mathf.Abs(output.length - outputDuration) > TimeTolerance)
        {
            throw new InvalidOperationException(
                "Generated Monk bell summon clip has invalid timing.");
        }

        EditorCurveBinding[] sourceBindings =
            AnimationUtility.GetCurveBindings(source);
        EditorCurveBinding[] outputBindings =
            AnimationUtility.GetCurveBindings(output);
        if (sourceBindings.Length == 0 ||
            outputBindings.Length != sourceBindings.Length)
        {
            throw new InvalidOperationException(
                "Generated Monk bell summon clip lost source curves.");
        }

        int[] validationFrames =
        {
            SourceStartFrame,
            (SourceStartFrame + SourceEndFrame) / 2,
            SourceEndFrame,
        };
        float maximumError = 0f;
        foreach (EditorCurveBinding sourceBinding in sourceBindings)
        {
            EditorCurveBinding outputBinding =
                outputBindings.FirstOrDefault(binding =>
                    binding.path == sourceBinding.path &&
                    binding.propertyName == sourceBinding.propertyName &&
                    binding.type == sourceBinding.type);
            if (string.IsNullOrEmpty(outputBinding.propertyName))
            {
                throw new InvalidOperationException(
                    "Generated Monk bell summon clip is missing " +
                    $"{sourceBinding.path}/{sourceBinding.propertyName}.");
            }

            AnimationCurve sourceCurve =
                AnimationUtility.GetEditorCurve(source, sourceBinding);
            AnimationCurve outputCurve =
                AnimationUtility.GetEditorCurve(output, outputBinding);
            foreach (int sourceFrame in validationFrames)
            {
                float sourceValue = sourceCurve.Evaluate(
                    sourceFrame / frameRate);
                float outputValue = outputCurve.Evaluate(
                    (sourceFrame - SourceStartFrame) / frameRate);
                maximumError = Mathf.Max(
                    maximumError,
                    Mathf.Abs(sourceValue - outputValue));
            }
        }
        if (maximumError > ValueTolerance)
        {
            throw new InvalidOperationException(
                "Generated Monk bell summon clip changed sampled poses " +
                $"({maximumError:F6}).");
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
                !clip.name.StartsWith(
                    "__preview__",
                    StringComparison.Ordinal));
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
