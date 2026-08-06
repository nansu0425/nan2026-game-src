using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class MixamoPlayerDeathSetup
{
    public const string SourceClipPath =
        "Assets/Characters/SharedAnimations/StandingReactDeathBackward.fbx";
    public const string DeathClipPath =
        "Assets/Characters/SharedAnimations/" +
        "StandingReactDeathBackward_Mixamo.anim";

    const string SorceressVisualPath =
        "Assets/Characters/Sorceress/Prefabs/Default/SorceressVisual.prefab";
    const string MonkVisualPath =
        "Assets/Monk/Prefabs/Default/MonkVisual.prefab";
    const string SourceClipName = "StandingReactDeathBackward";
    const string ClipName = "StandingReactDeathBackward_Mixamo";
    const string ImportMarker = "NAN2026_MIXAMO_PLAYER_DEATH_V1";
    static readonly string RequestPath = Path.Combine(
        Directory.GetParent(Application.dataPath)!.FullName,
        "Library",
        "MixamoPlayerDeathSetup.request");

    static MixamoPlayerDeathSetup()
    {
        EditorApplication.delayCall += RunRequestedSetup;
    }

    [MenuItem("NAN2026/Characters/Apply Sorceress and Monk Death Animation")]
    public static void Apply()
    {
        ConfigureImporter();
        AnimationClip deathClip = CreateOrUpdateRemappedClip();

        ApplyToPrefab(SorceressVisualPath, deathClip);
        ApplyToPrefab(MonkVisualPath, deathClip);
        AssetDatabase.SaveAssets();
        Debug.Log(
            $"[MixamoPlayerDeathSetup] Applied {deathClip.name} " +
            $"({deathClip.length:F2}s) to Sorceress and Monk.");
    }

    public static void Configure(GameObject root)
    {
        if (root == null)
            throw new ArgumentNullException(nameof(root));

        AnimationClip deathClip = LoadDeathClip();
        if (deathClip == null)
        {
            throw new MissingReferenceException(
                "The shared Mixamo player death clip is missing: " +
                DeathClipPath);
        }

        PlayerDeathAnimationPresentation presentation =
            root.GetComponent<PlayerDeathAnimationPresentation>();
        if (presentation == null)
            presentation = root.AddComponent<PlayerDeathAnimationPresentation>();
        presentation.Configure(deathClip);
        EditorUtility.SetDirty(presentation);
    }

    public static AnimationClip LoadDeathClip()
    {
        return AssetDatabase.LoadAssetAtPath<AnimationClip>(DeathClipPath);
    }

    static AnimationClip LoadSourceClip()
    {
        return AssetDatabase.LoadAllAssetsAtPath(SourceClipPath)
            .OfType<AnimationClip>()
            .FirstOrDefault(clip => clip.name == SourceClipName) ??
            AssetDatabase.LoadAllAssetsAtPath(SourceClipPath)
                .OfType<AnimationClip>()
                .FirstOrDefault(clip => !clip.name.StartsWith("__preview__"));
    }

    static AnimationClip CreateOrUpdateRemappedClip()
    {
        AnimationClip source = LoadSourceClip();
        if (source == null)
        {
            throw new MissingReferenceException(
                "The source Mixamo death clip could not be loaded: " +
                SourceClipPath);
        }

        AnimationClip generated = new()
        {
            name = ClipName,
            frameRate = source.frameRate,
            wrapMode = WrapMode.Once,
        };
        int remappedBindingCount = 0;
        foreach (EditorCurveBinding sourceBinding in
                 AnimationUtility.GetCurveBindings(source))
        {
            EditorCurveBinding targetBinding = sourceBinding;
            targetBinding.path = RemapMixamoPath(sourceBinding.path);
            if (targetBinding.path != sourceBinding.path)
                remappedBindingCount++;
            AnimationUtility.SetEditorCurve(
                generated,
                targetBinding,
                AnimationUtility.GetEditorCurve(source, sourceBinding));
        }
        foreach (EditorCurveBinding sourceBinding in
                 AnimationUtility.GetObjectReferenceCurveBindings(source))
        {
            EditorCurveBinding targetBinding = sourceBinding;
            targetBinding.path = RemapMixamoPath(sourceBinding.path);
            if (targetBinding.path != sourceBinding.path)
                remappedBindingCount++;
            AnimationUtility.SetObjectReferenceCurve(
                generated,
                targetBinding,
                AnimationUtility.GetObjectReferenceCurve(
                    source,
                    sourceBinding));
        }
        if (remappedBindingCount == 0)
        {
            UnityEngine.Object.DestroyImmediate(generated);
            throw new InvalidOperationException(
                "The source death clip contained no mixamorig6 bindings.");
        }

        AnimationClipSettings settings =
            AnimationUtility.GetAnimationClipSettings(source);
        settings.loopTime = false;
        settings.loopBlend = false;
        AnimationUtility.SetAnimationClipSettings(generated, settings);
        AnimationUtility.SetAnimationEvents(
            generated,
            AnimationUtility.GetAnimationEvents(source));

        AnimationClip existing =
            AssetDatabase.LoadAssetAtPath<AnimationClip>(DeathClipPath);
        if (existing == null)
        {
            AssetDatabase.CreateAsset(generated, DeathClipPath);
        }
        else
        {
            EditorUtility.CopySerialized(generated, existing);
            EditorUtility.SetDirty(existing);
            UnityEngine.Object.DestroyImmediate(generated);
        }
        AssetDatabase.SaveAssets();
        AssetDatabase.ImportAsset(
            DeathClipPath,
            ImportAssetOptions.ForceSynchronousImport |
            ImportAssetOptions.ForceUpdate);

        AnimationClip result = LoadDeathClip();
        if (result == null)
        {
            throw new InvalidOperationException(
                "The remapped death clip was not saved: " + DeathClipPath);
        }
        return result;
    }

    static string RemapMixamoPath(string path)
    {
        return string.IsNullOrEmpty(path)
            ? path
            : path.Replace("mixamorig6:", "mixamorig:");
    }

    static void ConfigureImporter()
    {
        AssetDatabase.ImportAsset(
            SourceClipPath,
            ImportAssetOptions.ForceSynchronousImport |
            ImportAssetOptions.ForceUpdate);
        ModelImporter importer =
            AssetImporter.GetAtPath(SourceClipPath) as ModelImporter;
        if (importer == null)
        {
            throw new InvalidOperationException(
                "No model importer was found for " + SourceClipPath);
        }

        importer.animationType = ModelImporterAnimationType.Generic;
        importer.importAnimation = true;
        importer.importCameras = false;
        importer.importLights = false;
        importer.importConstraints = false;
        importer.materialImportMode = ModelImporterMaterialImportMode.None;
        importer.animationCompression =
            ModelImporterAnimationCompression.Optimal;
        importer.resampleCurves = true;
        importer.importBlendShapes = false;
        importer.isReadable = false;
        importer.userData = ImportMarker;
        importer.SaveAndReimport();

        ModelImporterClipAnimation[] clips =
            importer.clipAnimations.Length > 0
                ? importer.clipAnimations
                : importer.defaultClipAnimations;
        if (clips.Length == 0)
        {
            throw new InvalidOperationException(
                "No animation take was found in " + SourceClipPath);
        }

        for (int index = 0; index < clips.Length; index++)
        {
            clips[index].name = SourceClipName;
            clips[index].loopTime = false;
            clips[index].loopPose = false;
            clips[index].lockRootRotation = false;
            clips[index].lockRootHeightY = false;
            clips[index].lockRootPositionXZ = false;
        }
        importer.clipAnimations = clips;
        importer.SaveAndReimport();
    }

    static void ApplyToPrefab(string path, AnimationClip clip)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        if (root == null)
            throw new FileNotFoundException("Player visual prefab is missing.", path);

        try
        {
            PlayerDeathAnimationPresentation presentation =
                root.GetComponent<PlayerDeathAnimationPresentation>();
            if (presentation == null)
            {
                presentation =
                    root.AddComponent<PlayerDeathAnimationPresentation>();
            }
            presentation.Configure(clip);
            EditorUtility.SetDirty(presentation);
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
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
