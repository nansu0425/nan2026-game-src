using System;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 큰 원본을 작은 HUD 요소로 축소할 때 생기는 계단·반짝임을 줄이기 위한 UI 전용
/// importer. Assets/UI 와 Resources/UI 아래의 Sprite 에 동일한 샘플링 규칙을 건다.
/// </summary>
public sealed class UiTextureImporter : AssetPostprocessor
{
    static readonly string[] TextureRoots =
    {
        "Assets/UI/",
        "Assets/Resources/UI/",
    };

    public override uint GetVersion() => 2;

    void OnPreprocessTexture()
    {
        if (!IsUiTexture(assetPath))
            return;

        TextureImporter importer = (TextureImporter)assetImporter;
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.mipmapEnabled = true;
        importer.mipmapFilter = TextureImporterMipFilter.KaiserFilter;
        importer.borderMipmap = true;
        importer.streamingMipmaps = false;
        importer.alphaSource = TextureImporterAlphaSource.FromInput;
        importer.alphaIsTransparency = true;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.filterMode = FilterMode.Trilinear;
        importer.anisoLevel = 1;
    }

    [MenuItem("Tools/NAN2026/Reimport UI Textures With Mipmaps")]
    public static void ReimportAll()
    {
        int importedCount = 0;
        foreach (string root in TextureRoots)
        {
            string[] guids = AssetDatabase.FindAssets(
                "t:Texture2D",
                new[] { root.TrimEnd('/') });
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                AssetDatabase.ImportAsset(
                    path,
                    ImportAssetOptions.ForceUpdate);
                importedCount++;
            }
        }

        AssetDatabase.SaveAssets();
        Debug.Log(
            $"NAN2026_UI_MIPMAPS: PASS - {importedCount} UI textures imported.");
    }

    static bool IsUiTexture(string path)
    {
        foreach (string root in TextureRoots)
        {
            if (path.StartsWith(root, StringComparison.Ordinal))
                return true;
        }

        return false;
    }
}
