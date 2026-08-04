using System;
using UnityEditor;

public sealed class DarkSlashVfxTextureImporter : AssetPostprocessor
{
    static readonly string[] TextureFolders =
    {
        "Assets/Resources/VFX/SlashTrail/Dark/Textures/",
        "Assets/Resources/VFX/SlashTrail/Monk/Textures/"
    };

    public override uint GetVersion()
    {
        return 5;
    }

    void OnPreprocessTexture()
    {
        if (!IsSlashTexture(assetPath))
            return;

        TextureImporter importer =
            (TextureImporter)assetImporter;
        const int maximumSize = 512;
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

    [MenuItem("Tools/NAN2026/Reimport Slash VFX Textures")]
    public static void ReimportAll()
    {
        int textureCount = 0;
        foreach (string textureFolder in TextureFolders)
        {
            string[] guids =
                AssetDatabase.FindAssets(
                    "t:Texture2D",
                    new[] { textureFolder.TrimEnd('/') });
            textureCount += guids.Length;
            foreach (string guid in guids)
            {
                string path =
                    AssetDatabase.GUIDToAssetPath(guid);
                AssetDatabase.ImportAsset(
                    path,
                    ImportAssetOptions.ForceUpdate);
            }
        }

        AssetDatabase.SaveAssets();
        UnityEngine.Debug.Log(
            "NAN2026_SLASH_TEXTURES: PASS - " +
            textureCount +
            " source-color-space WebGL textures imported.");
    }

    static bool IsSlashTexture(string path)
    {
        foreach (string textureFolder in TextureFolders)
        {
            if (path.StartsWith(
                    textureFolder,
                    StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
