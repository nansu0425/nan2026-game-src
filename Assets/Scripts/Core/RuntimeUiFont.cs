using UnityEngine;

public static class RuntimeUiFont
{
    const string KoreanFontPath = "Fonts/NotoSansKR-Variable";

    static Font cached;

    public static Font Get()
    {
        if (cached != null)
            return cached;

        cached = Resources.Load<Font>(KoreanFontPath);
        if (cached == null)
        {
            Debug.LogWarning(
                $"[UI] Korean font missing at Resources/{KoreanFontPath}. " +
                "Falling back to LegacyRuntime.ttf.");
            cached = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }
        return cached;
    }
}
