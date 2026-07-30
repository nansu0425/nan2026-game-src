using UnityEditor;

/// <summary>
/// 생성된 피 데칼 아틀라스를 바닥용 투명 텍스처로 임포트한다.
/// 런타임 데칼은 Resources의 Shader와 Texture를 직접 공유하므로
/// 별도 프리팹이나 머티리얼 에셋은 필요하지 않다.
/// </summary>
public static class BloodDecalVfxSetup
{
    const string AtlasPath =
        "Assets/Resources/VFX/BloodDecal/Textures/" +
        "T_BloodDecalAtlas.png";
    const string ImportVersion = "NAN2026_BloodDecalAtlas_v1";

    [InitializeOnLoadMethod]
    static void QueueImportSetup()
    {
        EditorApplication.delayCall += ConfigureAtlas;
    }

    [MenuItem("NAN2026/VFX/Configure Blood Decal Atlas")]
    public static void ConfigureAtlas()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            return;

        TextureImporter importer =
            AssetImporter.GetAtPath(AtlasPath) as TextureImporter;
        if (importer == null)
        {
            AssetDatabase.ImportAsset(
                AtlasPath,
                ImportAssetOptions.ForceSynchronousImport);
            importer =
                AssetImporter.GetAtPath(AtlasPath) as TextureImporter;
        }

        if (importer == null || importer.userData == ImportVersion)
            return;

        importer.textureType = TextureImporterType.Default;
        importer.textureShape = TextureImporterShape.Texture2D;
        importer.sRGBTexture = true;
        importer.alphaSource = TextureImporterAlphaSource.FromInput;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = true;
        importer.mipMapsPreserveCoverage = true;
        importer.alphaTestReferenceValue = 0.02f;
        importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
        importer.filterMode = UnityEngine.FilterMode.Bilinear;
        importer.anisoLevel = 2;
        importer.maxTextureSize = 2048;
        importer.textureCompression = TextureImporterCompression.CompressedHQ;
        importer.crunchedCompression = false;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.userData = ImportVersion;
        importer.SaveAndReimport();
    }
}
