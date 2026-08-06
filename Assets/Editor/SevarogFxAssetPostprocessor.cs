using System;
using UnityEditor;
using UnityEngine;

/// <summary>Import rules for engine-neutral Sevarog FX sources exported from UE.</summary>
public sealed class SevarogFxAssetPostprocessor : AssetPostprocessor
{
    const string Root = "Assets/VFX/Sevarog/";
    const int MaxTextureSize = 512;

    void OnPreprocessModel()
    {
        if (!assetPath.StartsWith(Root + "Models/", StringComparison.Ordinal))
            return;

        ModelImporter importer = (ModelImporter)assetImporter;
        importer.importAnimation = false;
        importer.importCameras = false;
        importer.importLights = false;
        importer.importConstraints = false;
        importer.materialImportMode = ModelImporterMaterialImportMode.None;
        importer.isReadable = false;
        // These are unskinned effect meshes. Baking UE's Z-up basis here is safe
        // and avoids making Blender a dependency of the FX intake pipeline.
        importer.bakeAxisConversion = true;
    }

    void OnPreprocessTexture()
    {
        if (!assetPath.StartsWith(Root + "Textures/", StringComparison.Ordinal))
            return;

        TextureImporter importer = (TextureImporter)assetImporter;
        importer.textureType = TextureImporterType.Default;
        importer.maxTextureSize = MaxTextureSize;
        importer.mipmapEnabled = true;
        importer.filterMode = FilterMode.Trilinear;
        importer.anisoLevel = 2;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.alphaSource = TextureImporterAlphaSource.FromInput;
        importer.alphaIsTransparency = true;

        string name = System.IO.Path.GetFileNameWithoutExtension(assetPath);
        bool data = name.EndsWith("_N", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith("_M", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Mask", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Noise", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Packed", StringComparison.OrdinalIgnoreCase);
        importer.sRGBTexture = !data;

        importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings
        {
            name = "WebGL",
            overridden = true,
            maxTextureSize = MaxTextureSize,
            format = TextureImporterFormat.Automatic,
            textureCompression = TextureImporterCompression.Compressed,
        });
    }
}
