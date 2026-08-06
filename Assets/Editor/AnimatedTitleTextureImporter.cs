using UnityEditor;
using UnityEngine;

/// <summary>
/// Keeps the full-canvas title layers compact on WebGL. They are loaded as
/// Texture2D by RawImage, so sprite meshes and mip chains are unnecessary.
/// </summary>
public sealed class AnimatedTitleTextureImporter : AssetPostprocessor
{
    const string AnimatedTitleFolder =
        "Assets/Resources/UI/TitleScreen/Animated/";

    // Run after the project's general Resources/UI sprite importer so these
    // full-canvas RawImage layers keep their lean, non-sprite settings.
    public override int GetPostprocessOrder() => 1000;

    public override uint GetVersion() => 1;

    void OnPreprocessTexture()
    {
        if (!assetPath.StartsWith(AnimatedTitleFolder))
            return;

        TextureImporter importer = (TextureImporter)assetImporter;
        importer.textureType = TextureImporterType.Default;
        importer.sRGBTexture = true;
        importer.alphaSource = TextureImporterAlphaSource.FromInput;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = false;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.filterMode = FilterMode.Bilinear;
        importer.textureCompression = TextureImporterCompression.CompressedHQ;
        importer.compressionQuality = 70;
        importer.maxTextureSize = 2048;

        TextureImporterPlatformSettings webGl =
            importer.GetPlatformTextureSettings("WebGL");
        webGl.name = "WebGL";
        webGl.overridden = true;
        webGl.maxTextureSize = 1024;
        webGl.format = TextureImporterFormat.Automatic;
        webGl.textureCompression = TextureImporterCompression.CompressedHQ;
        webGl.compressionQuality = 70;
        importer.SetPlatformTextureSettings(webGl);
    }
}
