using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class DarkSlashColorCurveLutGenerator
{
    const int LutWidth = 256;
    const string LutPath =
        "Assets/Resources/VFX/SlashTrail/Dark/Textures/" +
        "CC_DarkSlash_LUT.asset";
    const string LutAssetName = "CC_DarkSlash_LUT";

    static readonly float[] KeyTimes =
    {
        0f,
        0.2406591773033142f,
        0.35910025238990784f,
        0.6557669639587402f,
        0.6850952506065369f,
        0.8655769228935242f,
        1f
    };

    static readonly Color[] KeyColors =
    {
        new(0f, 0f, 0f, 1f),
        new(0.006726980209350586f, 0f, 0.125f, 1f),
        new(
            0.1458333283662796f,
            0f,
            0.009589046239852905f,
            1f),
        new(1f, 0f, 0f, 1f),
        new(1555f, 0f, 0f, 1f),
        new(0f, 0f, 0f, 1f),
        new(0f, 0f, 0f, 1f)
    };

    static DarkSlashColorCurveLutGenerator()
    {
        EditorApplication.delayCall += EnsureLutExists;
    }

    [MenuItem("Tools/NAN2026/Rebuild Dark Slash Color Curve LUT")]
    public static void RebuildLut()
    {
        BuildOrReplaceLut();
    }

    static void EnsureLutExists()
    {
        if (EditorApplication.isCompiling ||
            EditorApplication.isUpdating)
        {
            EditorApplication.delayCall += EnsureLutExists;
            return;
        }

        Texture2D existing =
            AssetDatabase.LoadAssetAtPath<Texture2D>(LutPath);
        if (existing != null &&
            existing.name == LutAssetName &&
            existing.width == LutWidth &&
            existing.height == 1 &&
            existing.format == TextureFormat.RGBAHalf &&
            existing.mipmapCount == 1 &&
            existing.wrapModeU == TextureWrapMode.Clamp &&
            existing.wrapModeV == TextureWrapMode.Clamp &&
            existing.filterMode == FilterMode.Bilinear)
        {
            return;
        }

        BuildOrReplaceLut();
    }

    static void BuildOrReplaceLut()
    {
        Texture2D generated = CreateLut();
        Texture2D existing =
            AssetDatabase.LoadAssetAtPath<Texture2D>(LutPath);
        if (existing == null)
        {
            AssetDatabase.CreateAsset(generated, LutPath);
        }
        else
        {
            EditorUtility.CopySerialized(generated, existing);
            Object.DestroyImmediate(generated);
            EditorUtility.SetDirty(existing);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.ImportAsset(
            LutPath,
            ImportAssetOptions.ForceUpdate);
        Debug.Log(
            "NAN2026_DARK_SLASH_CURVE: generated the original " +
            "UE CC_DarkSlash 256x1 RGBAHalf LUT.");
    }

    static Texture2D CreateLut()
    {
        Texture2D texture =
            new(
                LutWidth,
                1,
                TextureFormat.RGBAHalf,
                false,
                true)
            {
                name = LutAssetName,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                anisoLevel = 0
            };
        Color[] pixels = new Color[LutWidth];
        for (int index = 0; index < pixels.Length; index++)
        {
            float curveTime =
                index / (float)(LutWidth - 1);
            pixels[index] =
                EvaluateLinearColorCurve(curveTime);
        }

        texture.SetPixels(pixels);
        texture.Apply(false, false);
        return texture;
    }

    static Color EvaluateLinearColorCurve(float curveTime)
    {
        curveTime = Mathf.Clamp01(curveTime);
        for (int index = 1; index < KeyTimes.Length; index++)
        {
            if (curveTime > KeyTimes[index])
                continue;

            float interpolation =
                Mathf.InverseLerp(
                    KeyTimes[index - 1],
                    KeyTimes[index],
                    curveTime);
            return Color.LerpUnclamped(
                KeyColors[index - 1],
                KeyColors[index],
                interpolation);
        }

        return KeyColors[^1];
    }
}
