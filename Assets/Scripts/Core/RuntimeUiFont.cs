using UnityEngine;

public static class RuntimeUiFont
{
    // Resources/ 안의 폰트는 WebGL 빌드에 포함되므로 원본 전체 대신
    // 영어, 숫자, 현대 한글 음절을 유지한 Medium 서브셋을 사용한다.
    // 생성 도구: Tools/WebFont/subset_korean_font.py
    const string KoreanFontPath = "Fonts/NotoSerifKR-Medium-Subset";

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
