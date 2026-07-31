using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Imports the transferable pieces of NS_Ice_Magic_Circle2 and builds a
/// reusable Unity prefab. The original Niagara system is not modified.
/// </summary>
[InitializeOnLoad]
public static class IceMagicCircle2Setup
{
    const string Root =
        "Assets/Sorceress/Resources/VFX/IceMagic/Circle2";
    const string PrefabPath = Root + "/NS_Ice_Magic_Circle2_Unity.prefab";

    const string PlaneModelPath =
        Root + "/Mesh/SM_Ice_Magic_Plane1.FBX";
    const string CircleTexturePath =
        Root + "/Textures/T_Ice_Magic_Circle1.PNG";
    const string IceNoiseTexturePath =
        Root + "/Textures/T_Ice_Magic_Noise_3_height.PNG";
    const string IceNormalTexturePath =
        Root + "/Textures/T_Ice_Magic_Noise_3_normal.PNG";
    const string SmokeTexturePath =
        Root + "/Textures/T_Ice_Magic_Smoke.PNG";

    const string RuneMaterialPath =
        Root + "/M_IceMagic_Circle2_Rune.mat";
    const string FrostMaterialPath =
        Root + "/M_IceMagic_Circle2_Frost.mat";
    const string CrystalMaterialPath =
        Root + "/M_IceMagic_Circle2_Crystal.mat";
    const string MistMaterialPath =
        Root + "/M_IceMagic_Circle2_Mist.mat";

    static IceMagicCircle2Setup()
    {
        EditorApplication.delayCall += AutoBuildIfNeeded;
    }

    static void AutoBuildIfNeeded()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            EditorApplication.delayCall += AutoBuildIfNeeded;
            return;
        }
        GameObject existingPrefab =
            AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        IceMagicCircle2Vfx existingVfx =
            existingPrefab != null
                ? existingPrefab.GetComponent<IceMagicCircle2Vfx>()
                : null;
        if (existingVfx != null && existingVfx.HasValidAssets)
        {
            return;
        }
        if (AssetDatabase.LoadAssetAtPath<GameObject>(
                PlaneModelPath) == null)
            return;

        try
        {
            Build();
        }
        catch (Exception exception)
        {
            Debug.LogError(
                "[IceMagicCircle2Setup] Automatic reconstruction failed. " +
                "Use NAN2026/VFX/Build Ice Magic Circle 2 after imports " +
                "finish.\n" + exception);
        }
    }

    [MenuItem("NAN2026/VFX/Build Ice Magic Circle 2")]
    public static void Build()
    {
        EnsureSourcesExist();
        ConfigureImporters();

        Mesh planeMesh = LoadMesh(PlaneModelPath);
        Texture2D circleTexture = LoadTexture(CircleTexturePath);
        Texture2D iceNoise = LoadTexture(IceNoiseTexturePath);
        Texture2D iceNormal = LoadTexture(IceNormalTexturePath);
        Texture2D smokeTexture = LoadTexture(SmokeTexturePath);

        Material runeMaterial = CreateRuneMaterial(
            circleTexture,
            iceNoise);
        Material frostMaterial = CreateFrostMaterial(iceNoise);
        CreateCrystalMaterial(
            iceNoise,
            iceNormal);
        Material mistMaterial = CreateMistMaterial(smokeTexture);

        GameObject root = new("NS_Ice_Magic_Circle2_Unity");
        try
        {
            IceMagicCircle2Vfx vfx = root.AddComponent<IceMagicCircle2Vfx>();
            vfx.Configure(
                planeMesh,
                runeMaterial,
                frostMaterial,
                mistMaterial);
            EditorUtility.SetDirty(vfx);

            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(
                root,
                PrefabPath);
            if (prefab == null)
            {
                throw new InvalidOperationException(
                    "Failed to save the reconstructed Circle2 prefab.");
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Validate();
        Debug.Log(
            "[IceMagicCircle2Setup] PASS — extracted Unreal meshes and " +
            "textures are wired to the Unity Particle System reconstruction " +
            "at " + PrefabPath + ".");
    }

    static void EnsureSourcesExist()
    {
        string[] requiredPaths =
        {
            PlaneModelPath,
            CircleTexturePath,
            IceNoiseTexturePath,
            IceNormalTexturePath,
            SmokeTexturePath
        };
        string missing = requiredPaths.FirstOrDefault(
            path => AssetDatabase.LoadMainAssetAtPath(path) == null);
        if (!string.IsNullOrEmpty(missing))
        {
            throw new InvalidOperationException(
                "An extracted Ice Magic source asset is missing: " + missing);
        }
    }

    static void ConfigureImporters()
    {
        ConfigureModelImporter(
            PlaneModelPath,
            ModelImporterMeshCompression.Low);

        ConfigureTextureImporter(CircleTexturePath, false, false, true);
        ConfigureTextureImporter(IceNoiseTexturePath, false, true, false);
        ConfigureTextureImporter(IceNormalTexturePath, true, true, false);
        // Keep all sixteen 512px SubUV frames from the 2048px smoke atlas.
        ConfigureTextureImporter(
            SmokeTexturePath,
            false,
            false,
            true,
            2048);
    }

    static void ConfigureModelImporter(
        string assetPath,
        ModelImporterMeshCompression meshCompression)
    {
        ModelImporter importer =
            AssetImporter.GetAtPath(assetPath) as ModelImporter;
        if (importer == null)
            return;

        bool changed = false;
        if (importer.materialImportMode != ModelImporterMaterialImportMode.None)
        {
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            changed = true;
        }
        if (importer.importAnimation)
        {
            importer.importAnimation = false;
            changed = true;
        }
        if (importer.importCameras)
        {
            importer.importCameras = false;
            changed = true;
        }
        if (importer.importLights)
        {
            importer.importLights = false;
            changed = true;
        }
        if (importer.isReadable)
        {
            importer.isReadable = false;
            changed = true;
        }
        if (importer.meshCompression != meshCompression)
        {
            importer.meshCompression = meshCompression;
            changed = true;
        }
        // These FBXs were exported from Unreal as Z-up assets. Circle2 uses
        // the Mesh sub-assets directly in particle renderers, so the axis
        // conversion must be baked into the vertices rather than left on the
        // model prefab's root transform.
        if (!importer.bakeAxisConversion)
        {
            importer.bakeAxisConversion = true;
            changed = true;
        }

        if (changed)
            importer.SaveAndReimport();
    }

    static void ConfigureTextureImporter(
        string assetPath,
        bool normalMap,
        bool repeat,
        bool useSrgb,
        int maxTextureSize = 1024)
    {
        TextureImporter importer =
            AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (importer == null)
            return;

        bool changed = false;
        TextureImporterType textureType =
            normalMap
                ? TextureImporterType.NormalMap
                : TextureImporterType.Default;
        if (importer.textureType != textureType)
        {
            importer.textureType = textureType;
            changed = true;
        }
        if (importer.sRGBTexture != useSrgb)
        {
            importer.sRGBTexture = useSrgb;
            changed = true;
        }
        TextureWrapMode wrapMode =
            repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
        if (importer.wrapMode != wrapMode)
        {
            importer.wrapMode = wrapMode;
            changed = true;
        }
        if (!importer.mipmapEnabled)
        {
            importer.mipmapEnabled = true;
            changed = true;
        }
        if (importer.alphaIsTransparency)
        {
            importer.alphaIsTransparency = false;
            changed = true;
        }
        if (importer.textureCompression != TextureImporterCompression.CompressedHQ)
        {
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            changed = true;
        }
        if (importer.maxTextureSize != maxTextureSize)
        {
            importer.maxTextureSize = maxTextureSize;
            changed = true;
        }

        if (changed)
            importer.SaveAndReimport();
    }

    static Material CreateRuneMaterial(
        Texture2D circleTexture,
        Texture2D noiseTexture)
    {
        Material material = CreateOrLoadMaterial(
            RuneMaterialPath,
            "NAN2026/VFX/Ice Magic Ground");
        material.SetTexture("_BaseMap", circleTexture);
        material.SetTexture("_NoiseMap", noiseTexture);
        material.SetColor(
            "_TintColor",
            new Color(0.360413f, 0.930218f, 1f, 1f));
        material.SetFloat("_Intensity", 3f);
        material.SetFloat("_Opacity", 1f);
        material.SetFloat("_NoiseStrength", 0.14f);
        material.SetFloat("_NoiseScale", 2.4f);
        material.SetFloat("_ScrollSpeed", 0.08f);
        material.SetFloat("_UseBaseMask", 1f);
        material.SetFloat("_UseRadialMask", 0f);
        material.SetFloat("_UseFrostMask", 0f);
        material.SetFloat("_EdgeSoftness", 0.08f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material CreateFrostMaterial(Texture2D noiseTexture)
    {
        Material material = CreateOrLoadMaterial(
            FrostMaterialPath,
            "NAN2026/VFX/Ice Magic Ground");
        material.SetTexture("_BaseMap", noiseTexture);
        material.SetTexture("_NoiseMap", noiseTexture);
        material.SetColor(
            "_TintColor",
            new Color(0.2982846f, 0.9302438f, 1f, 1f));
        material.SetFloat("_Intensity", 1f);
        material.SetFloat("_Opacity", 0.72f);
        material.SetFloat("_NoiseStrength", 0f);
        material.SetFloat("_NoiseScale", 1f);
        material.SetFloat("_ScrollSpeed", 0f);
        material.SetFloat("_UseBaseMask", 0f);
        material.SetFloat("_UseRadialMask", 0f);
        material.SetFloat("_UseFrostMask", 1f);
        material.SetFloat("_EdgeSoftness", 0.17f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material CreateCrystalMaterial(
        Texture2D noiseTexture,
        Texture2D normalTexture)
    {
        Material material = CreateOrLoadMaterial(
            CrystalMaterialPath,
            "NAN2026/VFX/Ice Magic Crystal");
        material.SetTexture("_NoiseMap", noiseTexture);
        material.SetTexture("_NormalMap", normalTexture);
        // Values come from MI_Ice_Magic_Ice2 in the source Unreal project.
        material.SetColor(
            "_SurfaceColor",
            new Color(0.90625f, 0.960063f, 1f, 1f));
        material.SetColor(
            "_DepthColor",
            new Color(0.054937f, 0.178758f, 0.203125f, 1f));
        material.SetColor(
            "_EdgeColor",
            new Color(0.12f, 0.5f, 0.82f, 1f));
        material.SetColor("_EmissionTint", Color.white);
        material.SetFloat("_Opacity", 1f);
        material.SetFloat("_Emission", 0.5f);
        material.SetFloat("_EdgeEmission", 2f);
        material.SetFloat("_NoiseScale", 2f);
        material.SetFloat("_NormalStrength", 0.52f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material CreateMistMaterial(Texture2D smokeTexture)
    {
        Material material = CreateOrLoadMaterial(
            MistMaterialPath,
            "NAN2026/VFX/Ice Magic Sprite");
        material.SetTexture("_BaseMap", smokeTexture);
        material.SetColor(
            "_TintColor",
            Color.white);
        material.SetFloat("_Intensity", 1f);
        material.SetFloat("_Opacity", 1f);
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material CreateOrLoadMaterial(
        string assetPath,
        string shaderName)
    {
        Shader shader = Shader.Find(shaderName);
        if (shader == null)
        {
            throw new InvalidOperationException(
                "Required shader was not found: " + shaderName);
        }

        Material material = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
        if (material == null)
        {
            material = new Material(shader)
            {
                name = System.IO.Path.GetFileNameWithoutExtension(assetPath),
                enableInstancing = true
            };
            AssetDatabase.CreateAsset(material, assetPath);
        }
        else
        {
            material.shader = shader;
            material.enableInstancing = true;
        }
        return material;
    }

    static Mesh LoadMesh(string assetPath)
    {
        Mesh mesh = AssetDatabase.LoadAllAssetsAtPath(assetPath)
            .OfType<Mesh>()
            .FirstOrDefault(candidate => !candidate.name.Contains("Preview"));
        if (mesh == null)
        {
            throw new InvalidOperationException(
                "No mesh was found in extracted FBX: " + assetPath);
        }
        return mesh;
    }

    static Texture2D LoadTexture(string assetPath)
    {
        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        if (texture == null)
        {
            throw new InvalidOperationException(
                "Extracted texture was not found: " + assetPath);
        }
        return texture;
    }

    static void Validate()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        IceMagicCircle2Vfx vfx =
            prefab != null ? prefab.GetComponent<IceMagicCircle2Vfx>() : null;
        if (vfx == null || !vfx.HasValidAssets)
        {
            throw new InvalidOperationException(
                "The reconstructed Circle2 prefab is incomplete.");
        }

        GameObject preview =
            (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        try
        {
            IceMagicCircle2Vfx previewVfx =
                preview.GetComponent<IceMagicCircle2Vfx>();
            previewVfx.Play();

            int meshRendererCount =
                preview.GetComponentsInChildren<MeshRenderer>(true).Length;
            int particleSystemCount =
                preview.GetComponentsInChildren<ParticleSystem>(true).Length;
            int lightCount =
                preview.GetComponentsInChildren<Light>(true).Length;
            if (!previewVfx.IsPlaying ||
                meshRendererCount != 2 ||
                particleSystemCount != 1 ||
                lightCount != 0)
            {
                throw new InvalidOperationException(
                    "Circle2 runtime layers were not constructed correctly.");
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(preview);
        }
    }
}
