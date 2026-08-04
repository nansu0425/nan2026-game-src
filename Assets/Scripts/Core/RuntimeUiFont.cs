using UnityEngine;

public static class RuntimeUiFont
{
    // Resources/ 안의 것은 참조 여부와 무관하게 통째로 빌드에 실린다. 원본 variable 폰트는
    // 9.9MB 라 그대로 WebGL 페이로드가 됐다 — 한자·기타 문자와 가변 축까지 함께 실려서다.
    // 현대 한글 음절 전체는 유지한 채 잘라 2.4MB 로 줄인 것을 쓴다(Tools/WebFont/subset_korean_font.py).
    const string KoreanFontPath = "Fonts/NotoSansKR-Subset";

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
