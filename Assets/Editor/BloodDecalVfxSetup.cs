using UnityEditor;

/// <summary>
/// 작은 얼룩 및 큰 웅덩이 아틀라스를 바닥용 투명 텍스처로 임포트한다.
/// 런타임 데칼은 Resources의 Shader와 Texture를 직접 공유하므로
/// 별도 프리팹이나 머티리얼 에셋은 필요하지 않다.
/// </summary>
public static class BloodDecalVfxSetup
{
    const string SmallAtlasPath =
        "Assets/Resources/VFX/BloodDecal/Textures/" +
        "T_BloodDecalAtlas.png";
    const string LargeAtlasPath =
        "Assets/Resources/VFX/BloodDecal/Textures/" +
        "T_BloodDecalLargeAtlas.png";
    const string SmallImportVersion = "NAN2026_BloodDecalAtlas_v2";
    const string LargeImportVersion =
        "NAN2026_BloodDecalLargeAtlas_v1";

    [InitializeOnLoadMethod]
    static void QueueImportSetup()
    {
        EditorApplication.delayCall += ConfigureAtlases;
    }

    [MenuItem("NAN2026/VFX/Configure Blood Decal Atlases")]
    public static void ConfigureAtlases()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            return;

        ConfigureAtlas(
            SmallAtlasPath,
            SmallImportVersion,
            anisoLevel: 4);
        ConfigureAtlas(
            LargeAtlasPath,
            LargeImportVersion,
            anisoLevel: 8);
    }

    static void ConfigureAtlas(
        string atlasPath,
        string importVersion,
        int anisoLevel)
    {
        TextureImporter importer =
            AssetImporter.GetAtPath(atlasPath) as TextureImporter;
        if (importer == null)
        {
            AssetDatabase.ImportAsset(
                atlasPath,
                ImportAssetOptions.ForceSynchronousImport);
            importer =
                AssetImporter.GetAtPath(atlasPath) as TextureImporter;
        }

        if (importer == null || importer.userData == importVersion)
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
        importer.anisoLevel = anisoLevel;
        importer.maxTextureSize = 2048;
        importer.textureCompression = TextureImporterCompression.CompressedHQ;
        importer.compressionQuality = 100;
        importer.crunchedCompression = false;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.userData = importVersion;
        importer.SaveAndReimport();
    }
}
