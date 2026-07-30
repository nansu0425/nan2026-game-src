using UnityEditor;

public sealed class DarkKnightRoarTextureImporter : AssetPostprocessor
{
    const string TextureFolder =
        "Assets/Resources/VFX/Roar/Dark/Textures/";

    void OnPreprocessTexture()
    {
        if (!assetPath.StartsWith(
                TextureFolder,
                System.StringComparison.Ordinal))
        {
            return;
        }

        TextureImporter importer = (TextureImporter)assetImporter;
        importer.textureType = TextureImporterType.Default;
        importer.sRGBTexture = false;
        importer.alphaSource = TextureImporterAlphaSource.None;
        importer.mipmapEnabled = false;
        importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
        importer.filterMode = UnityEngine.FilterMode.Bilinear;
        importer.maxTextureSize = 512;
        importer.textureCompression =
            TextureImporterCompression.Compressed;
    }
}
