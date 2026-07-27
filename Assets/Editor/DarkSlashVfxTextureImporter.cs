using System;
using UnityEditor;

public sealed class DarkSlashVfxTextureImporter : AssetPostprocessor
{
    const string TextureFolder =
        "Assets/Resources/VFX/SlashTrail/Dark/Textures/";

    public override uint GetVersion()
    {
        return 4;
    }

    void OnPreprocessTexture()
    {
        if (!assetPath.StartsWith(
                TextureFolder,
                StringComparison.Ordinal))
        {
            return;
        }

        TextureImporter importer =
            (TextureImporter)assetImporter;
        int maximumSize =
            assetPath.EndsWith(
                "T_Spark_M.png",
                StringComparison.Ordinal)
                ? 256
                : 512;
        bool isLinearTexture =
            assetPath.EndsWith(
                "T_tiled_subsD.png",
                StringComparison.Ordinal);
        bool isRibbonTexture =
            assetPath.EndsWith(
                "T_slash_Ribbon.png",
                StringComparison.Ordinal) ||
            assetPath.EndsWith(
                "T_slash_Ribbon_01.png",
                StringComparison.Ordinal);

        importer.textureType = TextureImporterType.Default;
        importer.sRGBTexture = !isLinearTexture;
        importer.alphaSource =
            TextureImporterAlphaSource.FromInput;
        importer.alphaIsTransparency = false;
        importer.mipmapEnabled = false;
        importer.wrapMode =
            UnityEngine.TextureWrapMode.Repeat;
        importer.wrapModeU =
            isRibbonTexture
                ? UnityEngine.TextureWrapMode.Clamp
                : UnityEngine.TextureWrapMode.Repeat;
        importer.wrapModeV =
            isRibbonTexture
                ? UnityEngine.TextureWrapMode.Clamp
                : UnityEngine.TextureWrapMode.Repeat;
        importer.wrapModeW = importer.wrapModeV;
        importer.filterMode =
            UnityEngine.FilterMode.Bilinear;
        importer.textureCompression =
            TextureImporterCompression.CompressedHQ;
        importer.maxTextureSize = maximumSize;

        TextureImporterPlatformSettings webSettings =
            importer.GetPlatformTextureSettings("WebGL");
        webSettings.overridden = true;
        webSettings.maxTextureSize = maximumSize;
        webSettings.format = TextureImporterFormat.Automatic;
        webSettings.textureCompression =
            TextureImporterCompression.Compressed;
        webSettings.compressionQuality = 65;
        importer.SetPlatformTextureSettings(webSettings);
    }

    [MenuItem("Tools/NAN2026/Reimport Dark Slash VFX Textures")]
    public static void ReimportAll()
    {
        string[] guids =
            AssetDatabase.FindAssets(
                "t:Texture2D",
                new[] { TextureFolder.TrimEnd('/') });
        foreach (string guid in guids)
        {
            string path =
                AssetDatabase.GUIDToAssetPath(guid);
            AssetDatabase.ImportAsset(
                path,
                ImportAssetOptions.ForceUpdate);
        }

        AssetDatabase.SaveAssets();
        UnityEngine.Debug.Log(
            "NAN2026_DARK_SLASH_TEXTURES: PASS - " +
            guids.Length +
            " source-color-space WebGL textures imported.");
    }
}
