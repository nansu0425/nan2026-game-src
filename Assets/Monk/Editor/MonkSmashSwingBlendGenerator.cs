using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Appends Monk@SwingHorizontalHigh frames 4-11 to the baked 3x Smash clip.
/// Three intermediate frames blend every transform track; quaternion tracks
/// use shortest-path spherical interpolation so rotations cannot flip.
/// </summary>
[InitializeOnLoad]
public static class MonkSmashSwingBlendGenerator
{
    public const string SmashPath =
        "Assets/Monk/Animations/Default/Generated/" +
        "Monk@Smash_0_40_3x.anim";
    public const string SwingPath =
        "Assets/Monk/Animations/Default/Generated/" +
        "Monk@SwingHorizontalHigh.anim";
    public const string OutputPath =
        "Assets/Monk/Animations/Default/Generated/" +
        "Monk@Smash_0_40_3x_Swing4_11_Blend3.anim";
    public const int SwingStartFrame = 4;
    public const int SwingEndFrame = 11;
    public const int BlendFrameCount = 3;
    public const float DurationScale = 1.5f;
    public const int RemovedLeadingFrameCount = 12;

    static readonly string RequestPath = Path.Combine(
        Directory.GetParent(Application.dataPath)!.FullName,
        "Library",
        "MonkSmashSwingBlendGenerator.request");
    const float TimeTolerance = 0.0001f;
    const float ValueTolerance = 0.001f;
    const float RotationToleranceDegrees = 0.1f;

    static MonkSmashSwingBlendGenerator()
    {
        EditorApplication.delayCall += RunRequestedGeneration;
        EditorApplication.update += RunRequestedGeneration;
    }

    [MenuItem("NAN2026/Characters/Generate Monk Smash to Swing Blend")]
    public static void Generate()
    {
        AnimationClip smash = LoadAnimationClip(SmashPath);
        AnimationClip swing = LoadAnimationClip(SwingPath);
        if (smash == null || swing == null)
        {
            throw new FileNotFoundException(
                "The baked Smash or horizontal swing source is missing.");
        }

        float samplingFrameRate = Mathf.Max(smash.frameRate, 1f);
        float outputFrameRate = samplingFrameRate / DurationScale;
        float swingFrameRate = Mathf.Max(swing.frameRate, 1f);
        int smashLastFrame = Mathf.RoundToInt(
            smash.length * samplingFrameRate);
        int expectedSmashLastFrame =
            MonkSmashAnimationGenerator.SourceEndFrame -
            MonkSmashAnimationGenerator.SourceStartFrame;
        if (smashLastFrame != expectedSmashLastFrame ||
            swing.length + TimeTolerance <
                SwingEndFrame / swingFrameRate)
        {
            throw new InvalidOperationException(
                "The source clips do not contain the requested frame ranges.");
        }

        int swingStartOutputFrame =
            smashLastFrame + BlendFrameCount + 1;
        int swingDurationOutputFrames = Mathf.RoundToInt(
            (SwingEndFrame - SwingStartFrame) /
            swingFrameRate * samplingFrameRate);
        int outputLastFrame =
            swingStartOutputFrame + swingDurationOutputFrames;
        if (RemovedLeadingFrameCount >= outputLastFrame)
        {
            throw new InvalidOperationException(
                "The requested leading-frame trim removes the entire clip.");
        }
        float outputDuration =
            (outputLastFrame - RemovedLeadingFrameCount) /
            outputFrameRate;

        EditorCurveBinding[] smashBindings =
            AnimationUtility.GetCurveBindings(smash);
        EditorCurveBinding[] swingBindings =
            AnimationUtility.GetCurveBindings(swing);
        ValidateCompatibleSourceBindings(
            smash,
            smashBindings,
            swingBindings);
        Dictionary<string, AnimationCurve> smashCurves =
            BuildCurveMap(smash, smashBindings);
        Dictionary<string, AnimationCurve> swingCurves =
            BuildCurveMap(swing, swingBindings);
        Dictionary<string, bool> swingQuaternionFlips =
            BuildSwingQuaternionFlipMap(
                smashBindings,
                smashCurves,
                swingCurves,
                smash.length,
                SwingStartFrame / swingFrameRate);

        AnimationClip generated = new()
        {
            name = "Monk@Smash_0_40_3x_Swing4_11_Blend3",
            frameRate = outputFrameRate,
            legacy = smash.legacy,
            wrapMode = WrapMode.Once,
        };
        BakeFloatCurves(
            generated,
            smashBindings,
            smashCurves,
            swingCurves,
            swingQuaternionFlips,
            smash.length,
            swingFrameRate,
            samplingFrameRate,
            outputFrameRate,
            smashLastFrame,
            swingStartOutputFrame,
            outputLastFrame,
            RemovedLeadingFrameCount);
        BakeObjectCurves(
            smash,
            swing,
            generated,
            swingFrameRate,
            samplingFrameRate,
            outputFrameRate,
            smashLastFrame,
            swingStartOutputFrame,
            outputLastFrame,
            RemovedLeadingFrameCount);
        BakeEvents(
            smash,
            swing,
            generated,
            swingFrameRate,
            samplingFrameRate,
            outputFrameRate,
            swingStartOutputFrame,
            RemovedLeadingFrameCount);

        AnimationClipSettings settings =
            AnimationUtility.GetAnimationClipSettings(smash);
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
        ValidateOutput(
            smash,
            swing,
            output,
            swingFrameRate,
            samplingFrameRate,
            outputFrameRate,
            smashLastFrame,
            swingStartOutputFrame,
            outputLastFrame,
            outputDuration,
            RemovedLeadingFrameCount);

        MonkRuntimeSetup.Apply();
        Debug.Log(
            "[MonkSmashSwingBlendGenerator] PASS: " +
            $"removed original frames 0-{RemovedLeadingFrameCount - 1} / " +
            $"Smash frames {RemovedLeadingFrameCount}-{smashLastFrame} / " +
            $"blend {BlendFrameCount} frames / " +
            $"Swing frames {SwingStartFrame}-{SwingEndFrame} / " +
            $"duration x{DurationScale:F1} / " +
            $"{outputFrameRate:F2}fps / {outputDuration:F4}s / " +
            OutputPath);
    }

    static void BakeFloatCurves(
        AnimationClip destination,
        EditorCurveBinding[] bindings,
        Dictionary<string, AnimationCurve> smashCurves,
        Dictionary<string, AnimationCurve> swingCurves,
        Dictionary<string, bool> swingQuaternionFlips,
        float smashEndTime,
        float swingFrameRate,
        float samplingFrameRate,
        float outputFrameRate,
        int smashLastFrame,
        int swingStartOutputFrame,
        int outputLastFrame,
        int firstOutputFrame)
    {
        float swingStartTime = SwingStartFrame / swingFrameRate;
        for (int bindingIndex = 0;
             bindingIndex < bindings.Length;
             bindingIndex++)
        {
            EditorCurveBinding binding = bindings[bindingIndex];
            AnimationCurve smashCurve = smashCurves[CurveKey(binding)];
            bool hasSwingCurve = swingCurves.TryGetValue(
                CurveKey(binding),
                out AnimationCurve swingCurve);
            bool quaternion = IsQuaternionProperty(binding.propertyName);
            string quaternionKey = QuaternionKey(binding.path, binding.type);
            bool flipSwing = quaternion &&
                swingQuaternionFlips[quaternionKey];
            Keyframe[] keys = new Keyframe[
                outputLastFrame - firstOutputFrame + 1];
            for (int outputFrame = firstOutputFrame;
                 outputFrame <= outputLastFrame;
                 outputFrame++)
            {
                float value;
                if (outputFrame <= smashLastFrame)
                {
                    value = smashCurve.Evaluate(
                        outputFrame / samplingFrameRate);
                }
                else if (outputFrame < swingStartOutputFrame)
                {
                    float blend =
                        (outputFrame - smashLastFrame) /
                        (float)(BlendFrameCount + 1);
                    if (!hasSwingCurve)
                    {
                        value = smashCurve.Evaluate(smashEndTime);
                    }
                    else if (quaternion)
                    {
                        Quaternion from = EvaluateQuaternion(
                            smashCurves,
                            binding.path,
                            binding.type,
                            smashEndTime,
                            false);
                        Quaternion to = EvaluateQuaternion(
                            swingCurves,
                            binding.path,
                            binding.type,
                            swingStartTime,
                            flipSwing);
                        value = QuaternionComponent(
                            Quaternion.Slerp(from, to, blend),
                            binding.propertyName);
                    }
                    else
                    {
                        value = Mathf.LerpUnclamped(
                            smashCurve.Evaluate(smashEndTime),
                            swingCurve.Evaluate(swingStartTime),
                            blend);
                    }
                }
                else
                {
                    float swingTime =
                        swingStartTime +
                        (outputFrame - swingStartOutputFrame) /
                        samplingFrameRate;
                    if (!hasSwingCurve)
                    {
                        value = smashCurve.Evaluate(smashEndTime);
                    }
                    else if (quaternion)
                    {
                        Quaternion pose = EvaluateQuaternion(
                            swingCurves,
                            binding.path,
                            binding.type,
                            swingTime,
                            flipSwing);
                        value = QuaternionComponent(
                            pose,
                            binding.propertyName);
                    }
                    else
                    {
                        value = swingCurve.Evaluate(swingTime);
                    }
                }

                keys[outputFrame - firstOutputFrame] = new Keyframe(
                    (outputFrame - firstOutputFrame) / outputFrameRate,
                    value);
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
        AnimationClip smash,
        AnimationClip swing,
        AnimationClip destination,
        float swingFrameRate,
        float samplingFrameRate,
        float outputFrameRate,
        int smashLastFrame,
        int swingStartOutputFrame,
        int outputLastFrame,
        int firstOutputFrame)
    {
        EditorCurveBinding[] smashBindings =
            AnimationUtility.GetObjectReferenceCurveBindings(smash);
        EditorCurveBinding[] swingBindings =
            AnimationUtility.GetObjectReferenceCurveBindings(swing);
        ValidateMatchingBindings(smashBindings, swingBindings);
        Dictionary<string, ObjectReferenceKeyframe[]> smashCurves =
            BuildObjectCurveMap(smash, smashBindings);
        Dictionary<string, ObjectReferenceKeyframe[]> swingCurves =
            BuildObjectCurveMap(swing, swingBindings);
        float swingStartTime = SwingStartFrame / swingFrameRate;

        for (int bindingIndex = 0;
             bindingIndex < smashBindings.Length;
             bindingIndex++)
        {
            EditorCurveBinding binding = smashBindings[bindingIndex];
            ObjectReferenceKeyframe[] smashKeys =
                smashCurves[CurveKey(binding)];
            ObjectReferenceKeyframe[] swingKeys =
                swingCurves[CurveKey(binding)];
            List<ObjectReferenceKeyframe> outputKeys = new();
            UnityEngine.Object previous = null;
            bool hasPrevious = false;
            for (int outputFrame = firstOutputFrame;
                 outputFrame <= outputLastFrame;
                 outputFrame++)
            {
                UnityEngine.Object value;
                if (outputFrame <= smashLastFrame ||
                    outputFrame < swingStartOutputFrame)
                {
                    value = EvaluateObjectCurve(
                        smashKeys,
                        Mathf.Min(
                            outputFrame / samplingFrameRate,
                            smash.length));
                }
                else
                {
                    value = EvaluateObjectCurve(
                        swingKeys,
                        swingStartTime +
                        (outputFrame - swingStartOutputFrame) /
                        samplingFrameRate);
                }

                if (hasPrevious && value == previous)
                    continue;
                outputKeys.Add(new ObjectReferenceKeyframe
                {
                    time =
                        (outputFrame - firstOutputFrame) /
                        outputFrameRate,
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
        AnimationClip smash,
        AnimationClip swing,
        AnimationClip destination,
        float swingFrameRate,
        float samplingFrameRate,
        float outputFrameRate,
        int swingStartOutputFrame,
        int firstOutputFrame)
    {
        AnimationEvent[] smashEvents = AnimationUtility
            .GetAnimationEvents(smash)
            .Where(animationEvent =>
                animationEvent.time <= smash.length + TimeTolerance)
            .ToArray();
        float timelineScale = samplingFrameRate / outputFrameRate;
        for (int index = 0; index < smashEvents.Length; index++)
            smashEvents[index].time *= timelineScale;
        List<AnimationEvent> events = smashEvents.ToList();
        float swingStartTime = SwingStartFrame / swingFrameRate;
        float swingEndTime = SwingEndFrame / swingFrameRate;
        AnimationEvent[] swingEvents = AnimationUtility
            .GetAnimationEvents(swing)
            .Where(animationEvent =>
                animationEvent.time + TimeTolerance >= swingStartTime &&
                animationEvent.time <= swingEndTime + TimeTolerance)
            .ToArray();
        for (int index = 0; index < swingEvents.Length; index++)
        {
            swingEvents[index].time =
                swingStartOutputFrame / outputFrameRate +
                (swingEvents[index].time - swingStartTime) *
                timelineScale;
            events.Add(swingEvents[index]);
        }
        float trimTime = firstOutputFrame / outputFrameRate;
        AnimationEvent[] trimmedEvents = events
            .Where(animationEvent =>
                animationEvent.time + TimeTolerance >= trimTime)
            .OrderBy(animationEvent => animationEvent.time)
            .ToArray();
        for (int index = 0; index < trimmedEvents.Length; index++)
            trimmedEvents[index].time -= trimTime;
        AnimationUtility.SetAnimationEvents(destination, trimmedEvents);
    }

    static Dictionary<string, AnimationCurve> BuildCurveMap(
        AnimationClip clip,
        EditorCurveBinding[] bindings)
    {
        Dictionary<string, AnimationCurve> curves = new();
        for (int index = 0; index < bindings.Length; index++)
        {
            AnimationCurve curve =
                AnimationUtility.GetEditorCurve(clip, bindings[index]);
            if (curve == null)
            {
                throw new InvalidOperationException(
                    "An animation curve could not be read.");
            }
            curves.Add(CurveKey(bindings[index]), curve);
        }
        return curves;
    }

    static Dictionary<string, ObjectReferenceKeyframe[]> BuildObjectCurveMap(
        AnimationClip clip,
        EditorCurveBinding[] bindings)
    {
        Dictionary<string, ObjectReferenceKeyframe[]> curves = new();
        for (int index = 0; index < bindings.Length; index++)
        {
            curves.Add(
                CurveKey(bindings[index]),
                AnimationUtility.GetObjectReferenceCurve(
                    clip,
                    bindings[index]));
        }
        return curves;
    }

    static Dictionary<string, bool> BuildSwingQuaternionFlipMap(
        EditorCurveBinding[] bindings,
        Dictionary<string, AnimationCurve> smashCurves,
        Dictionary<string, AnimationCurve> swingCurves,
        float smashEndTime,
        float swingStartTime)
    {
        Dictionary<string, bool> flips = new();
        foreach (EditorCurveBinding binding in bindings.Where(binding =>
                     IsQuaternionProperty(binding.propertyName)))
        {
            string key = QuaternionKey(binding.path, binding.type);
            if (flips.ContainsKey(key))
                continue;
            Quaternion from = EvaluateQuaternion(
                smashCurves,
                binding.path,
                binding.type,
                smashEndTime,
                false);
            Quaternion to = EvaluateQuaternion(
                swingCurves,
                binding.path,
                binding.type,
                swingStartTime,
                false);
            flips.Add(key, Quaternion.Dot(from, to) < 0f);
        }
        return flips;
    }

    static Quaternion EvaluateQuaternion(
        Dictionary<string, AnimationCurve> curves,
        string path,
        Type type,
        float time,
        bool flip)
    {
        Quaternion value = new(
            GetCurve(curves, path, "m_LocalRotation.x", type).Evaluate(time),
            GetCurve(curves, path, "m_LocalRotation.y", type).Evaluate(time),
            GetCurve(curves, path, "m_LocalRotation.z", type).Evaluate(time),
            GetCurve(curves, path, "m_LocalRotation.w", type).Evaluate(time));
        float magnitude = Mathf.Sqrt(
            value.x * value.x +
            value.y * value.y +
            value.z * value.z +
            value.w * value.w);
        if (magnitude <= 0.000001f)
            return Quaternion.identity;
        float sign = flip ? -1f : 1f;
        return new Quaternion(
            value.x / magnitude * sign,
            value.y / magnitude * sign,
            value.z / magnitude * sign,
            value.w / magnitude * sign);
    }

    static AnimationCurve GetCurve(
        Dictionary<string, AnimationCurve> curves,
        string path,
        string propertyName,
        Type type)
    {
        string key = CurveKey(path, propertyName, type);
        if (!curves.TryGetValue(key, out AnimationCurve curve))
        {
            throw new InvalidOperationException(
                $"Quaternion track is incomplete: {path}/{propertyName}.");
        }
        return curve;
    }

    static float QuaternionComponent(
        Quaternion value,
        string propertyName)
    {
        return propertyName[^1] switch
        {
            'x' => value.x,
            'y' => value.y,
            'z' => value.z,
            'w' => value.w,
            _ => throw new InvalidOperationException(
                "Unknown quaternion component."),
        };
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

    static void ValidateMatchingBindings(
        EditorCurveBinding[] first,
        EditorCurveBinding[] second)
    {
        HashSet<string> firstKeys =
            first.Select(CurveKey).ToHashSet(StringComparer.Ordinal);
        HashSet<string> secondKeys =
            second.Select(CurveKey).ToHashSet(StringComparer.Ordinal);
        if (!firstKeys.SetEquals(secondKeys))
        {
            string missingFromSwing = firstKeys.Except(secondKeys).FirstOrDefault();
            string missingFromSmash = secondKeys.Except(firstKeys).FirstOrDefault();
            throw new InvalidOperationException(
                "Smash and Swing do not animate the same track set. " +
                $"Missing from Swing: {missingFromSwing ?? "none"}; " +
                $"missing from Smash: {missingFromSmash ?? "none"}.");
        }
    }

    static void ValidateCompatibleSourceBindings(
        AnimationClip smash,
        EditorCurveBinding[] smashBindings,
        EditorCurveBinding[] swingBindings)
    {
        HashSet<string> smashKeys = smashBindings
            .Select(CurveKey)
            .ToHashSet(StringComparer.Ordinal);
        HashSet<string> swingKeys = swingBindings
            .Select(CurveKey)
            .ToHashSet(StringComparer.Ordinal);
        string unexpectedSwingTrack = swingKeys
            .Except(smashKeys)
            .FirstOrDefault();
        if (unexpectedSwingTrack != null)
        {
            throw new InvalidOperationException(
                "Swing contains a track that Smash does not: " +
                unexpectedSwingTrack + ".");
        }

        foreach (EditorCurveBinding binding in smashBindings)
        {
            if (swingKeys.Contains(CurveKey(binding)))
                continue;
            if (!binding.propertyName.StartsWith(
                    "m_LocalScale.",
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Swing is missing a non-scale track: " +
                    $"{binding.path}/{binding.propertyName}.");
            }

            AnimationCurve curve =
                AnimationUtility.GetEditorCurve(smash, binding);
            if (curve == null || curve.length == 0)
            {
                throw new InvalidOperationException(
                    "A missing Swing scale track could not be read.");
            }
            float firstValue = curve.keys[0].value;
            for (int index = 1; index < curve.length; index++)
            {
                if (Mathf.Abs(curve.keys[index].value - firstValue) >
                    ValueTolerance)
                {
                    throw new InvalidOperationException(
                        "Swing is missing a non-constant Smash scale track: " +
                        $"{binding.path}/{binding.propertyName}.");
                }
            }
        }
    }

    static void ValidateOutput(
        AnimationClip smash,
        AnimationClip swing,
        AnimationClip output,
        float swingFrameRate,
        float samplingFrameRate,
        float outputFrameRate,
        int smashLastFrame,
        int swingStartOutputFrame,
        int outputLastFrame,
        float outputDuration,
        int firstOutputFrame)
    {
        if (output == null ||
            !Mathf.Approximately(output.frameRate, outputFrameRate) ||
            !Mathf.Approximately(
                samplingFrameRate / outputFrameRate,
                DurationScale) ||
            Mathf.Abs(output.length - outputDuration) > TimeTolerance)
        {
            throw new InvalidOperationException(
                "The combined Monk animation has incorrect timing metadata.");
        }

        EditorCurveBinding[] outputBindings =
            AnimationUtility.GetCurveBindings(output);
        EditorCurveBinding[] smashBindings =
            AnimationUtility.GetCurveBindings(smash);
        ValidateMatchingBindings(smashBindings, outputBindings);
        Dictionary<string, AnimationCurve> outputCurves =
            BuildCurveMap(output, outputBindings);
        Dictionary<string, AnimationCurve> smashCurves =
            BuildCurveMap(smash, smashBindings);
        EditorCurveBinding[] swingBindings =
            AnimationUtility.GetCurveBindings(swing);
        Dictionary<string, AnimationCurve> swingCurves =
            BuildCurveMap(swing, swingBindings);

        float maximumEndpointError = 0f;
        foreach (EditorCurveBinding binding in outputBindings.Where(binding =>
                     !IsQuaternionProperty(binding.propertyName)))
        {
            string key = CurveKey(binding);
            AnimationCurve outputCurve = outputCurves[key];
            AnimationCurve smashCurve = smashCurves[key];
            bool hasSwingCurve = swingCurves.TryGetValue(
                key,
                out AnimationCurve swingCurve);
            float expectedSwingStart = hasSwingCurve
                ? swingCurve.Evaluate(SwingStartFrame / swingFrameRate)
                : smashCurve.Evaluate(smash.length);
            float expectedSwingEnd = hasSwingCurve
                ? swingCurve.Evaluate(SwingEndFrame / swingFrameRate)
                : smashCurve.Evaluate(smash.length);
            float firstOutputTime =
                firstOutputFrame / samplingFrameRate;
            maximumEndpointError = Mathf.Max(
                maximumEndpointError,
                Mathf.Abs(outputCurve.Evaluate(0f) -
                          smashCurve.Evaluate(firstOutputTime)),
                Mathf.Abs(
                    outputCurve.Evaluate(
                        (smashLastFrame - firstOutputFrame) /
                        outputFrameRate) -
                    smashCurve.Evaluate(smash.length)),
                Mathf.Abs(
                    outputCurve.Evaluate(
                        (swingStartOutputFrame - firstOutputFrame) /
                        outputFrameRate) -
                    expectedSwingStart),
                Mathf.Abs(
                    outputCurve.Evaluate(
                        (outputLastFrame - firstOutputFrame) /
                        outputFrameRate) -
                    expectedSwingEnd));

            float blendFrom = outputCurve.Evaluate(
                (smashLastFrame - firstOutputFrame) / outputFrameRate);
            float blendTo = outputCurve.Evaluate(
                (swingStartOutputFrame - firstOutputFrame) /
                outputFrameRate);
            float maximumAllowedStep =
                Mathf.Abs(blendTo - blendFrom) /
                (BlendFrameCount + 1) + ValueTolerance;
            float previous = blendFrom;
            for (int frame = smashLastFrame + 1;
                 frame <= swingStartOutputFrame;
                 frame++)
            {
                float current = outputCurve.Evaluate(
                    (frame - firstOutputFrame) / outputFrameRate);
                if (Mathf.Abs(current - previous) > maximumAllowedStep)
                {
                    throw new InvalidOperationException(
                        "A scalar track did not blend evenly: " +
                        $"{binding.path}/{binding.propertyName}.");
                }
                previous = current;
            }
        }

        string[] rotationPaths = outputBindings
            .Where(binding => IsQuaternionProperty(binding.propertyName))
            .Select(binding => binding.path)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        foreach (string path in rotationPaths)
        {
            Type type = outputBindings.First(binding =>
                binding.path == path &&
                IsQuaternionProperty(binding.propertyName)).type;
            Quaternion from = EvaluateQuaternion(
                outputCurves,
                path,
                type,
                (smashLastFrame - firstOutputFrame) / outputFrameRate,
                false);
            Quaternion to = EvaluateQuaternion(
                outputCurves,
                path,
                type,
                (swingStartOutputFrame - firstOutputFrame) /
                outputFrameRate,
                false);
            float maximumAllowedAngle =
                Quaternion.Angle(from, to) /
                (BlendFrameCount + 1) + RotationToleranceDegrees;
            Quaternion previous = from;
            for (int frame = smashLastFrame + 1;
                 frame <= swingStartOutputFrame;
                 frame++)
            {
                Quaternion current = EvaluateQuaternion(
                    outputCurves,
                    path,
                    type,
                    (frame - firstOutputFrame) / outputFrameRate,
                    false);
                if (Quaternion.Angle(previous, current) >
                    maximumAllowedAngle)
                {
                    throw new InvalidOperationException(
                        $"A rotation track did not slerp evenly: {path}.");
                }
                previous = current;
            }

            Quaternion expectedSwingStart = EvaluateQuaternion(
                swingCurves,
                path,
                type,
                SwingStartFrame / swingFrameRate,
                false);
            Quaternion expectedSwingEnd = EvaluateQuaternion(
                swingCurves,
                path,
                type,
                SwingEndFrame / swingFrameRate,
                false);
            Quaternion actualSwingEnd = EvaluateQuaternion(
                outputCurves,
                path,
                type,
                (outputLastFrame - firstOutputFrame) / outputFrameRate,
                false);
            if (Quaternion.Angle(to, expectedSwingStart) >
                    RotationToleranceDegrees ||
                Quaternion.Angle(actualSwingEnd, expectedSwingEnd) >
                    RotationToleranceDegrees)
            {
                throw new InvalidOperationException(
                    $"The combined clip changed a Swing endpoint: {path}.");
            }
        }

        if (maximumEndpointError > ValueTolerance)
        {
            throw new InvalidOperationException(
                "The combined clip changed a scalar endpoint " +
                $"({maximumEndpointError:F6}).");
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

    static bool IsQuaternionProperty(string propertyName) =>
        propertyName.StartsWith(
            "m_LocalRotation.",
            StringComparison.Ordinal);

    static string CurveKey(EditorCurveBinding binding) =>
        CurveKey(binding.path, binding.propertyName, binding.type);

    static string CurveKey(
        string path,
        string propertyName,
        Type type) =>
        path + "\n" + propertyName + "\n" + type.FullName;

    static string QuaternionKey(string path, Type type) =>
        path + "\n" + type.FullName;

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
