using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// WebGL 첫 로딩 시간을 좌우하는 것은 회선이 아니라 <b>페이로드 크기에 비례하는 클라이언트 CPU 작업</b>이다
/// (실측: 첫 로딩 33.8초 중 다운로드는 6.6초, 나머지 27초가 데이터 적재·역직렬화. 캐시가 더워도 29초).
/// 그리고 그 페이로드의 84.5% 가 Texture2D 다. 그래서 텍스처 예산을 데이터로 고정하고 여기서 일괄 적용한다.
///
/// <para><b>왜 WebGL 플랫폼 override 인가</b> — Default 를 내리면 에디터 작업용 원본 품질까지 같이 내려간다.
/// 웹 배포본만 줄이고 원본은 그대로 두려고 override 를 쓴다.</para>
///
/// <para><b>왜 상한을 POT 로 잡는가</b> — BC(DXT) 압축은 모든 mip 레벨의 변이 4의 배수여야 성립한다.
/// 1254x1254 나 2048x628 처럼 그 조건을 깨는 크기는 <b>Compressed 로 설정해도 Unity 가 조용히
/// RGB24/RGBA32(무압축)로 굽는다</b> — 이 프로젝트에서 그렇게 무압축으로 실린 텍스처가 약 135MB 였다.
/// 상한을 512/1024 같은 POT 로 잡으면 <b>정사각</b> NPOT 원본은 POT 로 축소되면서 압축 경로를 되찾는다.
/// 비정사각 NPOT(예: 1976x774)은 축소해도 POT 이 되지 않아 무압축으로 남지만, 면적이 줄어 비용은 내려간다.
/// aspect 를 맞추려고 npotScale 로 늘리지는 않는다 — UI 가 눈에 띄게 늘어난다.</para>
///
/// 리포트는 Temp/webgl-texture-budget-*.txt 에 남는다.
/// </summary>
public static class WebGLTextureBudget
{
    const string Platform = "WebGL";
    const int DefaultMax = 1024;
    const int DataMapMax = 512;

    /// <summary>경로 접두사 → 상한. 위에서부터 첫 일치가 이긴다(구체적인 규칙을 위에 둔다).</summary>
    static readonly (string Prefix, int Max)[] Rules =
    {
        // UI — 스크린 공간에서 1:1 근처로 그려지므로 상한을 실제 표시 크기에서 잡는다.
        // HUD 아이콘은 CombatHud 에서 46x56 px, 액션 독 전체가 392x112 px 로 배치된다.
        // 1254x1254 원본은 22배 과잉이라 256 으로도 4배 이상 여유가 있다.
        ("Assets/UI/Icons/",                  256),
        // 캐릭터 선택 일러스트는 1080p 전체화면에서 카드 하나가 약 460x490 px 로 그려진다.
        // 512 로 잘랐더니(341x512) 표시 크기보다 작아져 눈에 띄게 뭉갰다 — 1024 로 되돌린다.
        ("Assets/UI/CharacterSelection/",    1024),
        ("Assets/Resources/UI/CombatHud/",    512),
        ("Assets/Resources/UI/TitleScreen/", 1024),   // 전체 화면 배경
        ("Assets/UI/Frames/",                1024),
        ("Assets/UI/",                       1024),
        ("Assets/Resources/UI/",             1024),

        // VFX — 파티클·트레일. 저주파라 해상도를 가장 크게 줄여도 티가 나지 않는다.
        ("Assets/Resources/VFX/",            512),
        ("Assets/Sorceress/Resources/VFX/",  512),

        // 캐릭터 — gameplay 카메라 거리 기준. 근접 렌더에서만 보이는 차이는 기각한다.
        ("Assets/Dark_Knight/",              1024),
        ("Assets/Skeleton_Knight_Modular/",  1024),
        ("Assets/BookHeadMonster/",          1024),
        ("Assets/Characters/",               1024),
        ("Assets/Monk/",                     1024),
        ("Assets/Sorceress/",                1024),

        // 바닥은 예외다 — 아이소메트릭 카메라가 항상 보고 있는 면이고, M_Ground_Stage01~03 의
        // 타일링이 2.3~8.4배뿐이라(거의 stretch) 반복이 해상도를 대신해 주지 못한다.
        // 512 로 자르니 체감 저하가 바로 보였다. 원본(2048)을 유지한다.
        ("Assets/Environment/Materials/",   2048),

        // 나머지 환경 — 프롭·벽재는 타일링이 촘촘해 반복이 해상도를 대신한다.
        ("Assets/Environment/",              512),
        ("Assets/Kevin Iglesias/",           512),
    };

    /// <summary>
    /// 예산 대상이 아닌 경로. 게임에 실리지 않는 파이프라인 참고물이라 줄여봐야 빌드는 그대로고,
    /// 원본만 손상된다. (컨셉 이미지는 어느 씬·프리팹에서도 참조되지 않는 것을 확인했다 —
    /// Meshy 생성 전 승인용 2D 컨셉이다.)
    /// </summary>
    static readonly string[] Excluded =
    {
        "Assets/Generated/Concept/",
    };

    /// <summary>metallic·smoothness·AO·roughness 는 저주파 데이터 맵이라 컬러/노멀보다 더 줄여도 된다.</summary>
    static readonly string[] DataMapMarkers =
    {
        "metallicsmoothness", "_metallic", "occlusionroughnessmetallic", "_orm",
        "_ao", "occlusion", "roughness", "_smoothness", "_height", "_mask",
    };

    [MenuItem("Tools/NAN2026/Web/Report WebGL Texture Budget")]
    public static void Report() => Run(apply: false);

    [MenuItem("Tools/NAN2026/Web/Apply WebGL Texture Budget")]
    public static void Apply() => Run(apply: true);

    static void Run(bool apply)
    {
        string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets" });
        var rows = new List<string>();
        var stragglers = new List<string>();
        int changed = 0, untouched = 0;
        long beforeBytes = 0, afterBytes = 0;

        if (apply) AssetDatabase.StartAssetEditing();
        try
        {
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (Excluded.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase))) { untouched++; continue; }

                var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                if (imp == null) { untouched++; continue; }

                // 라이트맵은 씬 베이크 산출물이다 — 여기서 고쳐도 다음 베이크가 덮어쓴다.
                if (imp.textureType == TextureImporterType.Lightmap) { untouched++; continue; }

                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (tex == null) { untouched++; continue; }

                int budget = Budget(path);

                var ps = imp.GetPlatformTextureSettings(Platform);

                // 반드시 **원본 파일**의 크기를 쓴다. LoadAssetAtPath 가 주는 Texture2D 는 이미 현재
                // 상한이 적용된 결과라, 그 값을 기준으로 삼으면 한 번 줄인 텍스처를 되돌릴 수 없다
                // (상한을 올려도 target = min(budget, 이미줄어든크기) 로 묶여 그대로 남는다).
                imp.GetSourceTextureWidthAndHeight(out int srcW, out int srcH);
                if (srcW <= 0 || srcH <= 0) { srcW = tex.width; srcH = tex.height; }
                int srcMax = Mathf.Max(srcW, srcH);
                // 원본보다 크게 잡지 않는다 — 상한을 올려도 없는 픽셀이 생기지는 않는다.
                int target = Mathf.Min(budget, Mathf.Max(srcMax, 32));

                // 지금 무압축으로 구워지고 있는가 — 이게 "왜 이렇게 큰가"의 절반이다.
                bool uncompressedNow = IsUncompressed(tex.format);
                // 예산이 실제로 원본을 자르는가
                bool budgetBinds = srcMax > budget;
                // 이미 이 툴이 관리 중인가 — 그렇다면 예산을 **낮출 때뿐 아니라 되돌릴 때도** 동기화한다.
                // (품질 피드백으로 상한을 다시 올리는 경우가 실제로 있었다: 바닥 512→2048)
                bool managed = ps.overridden;

                if (!budgetBinds && !uncompressedNow && !managed) { untouched++; continue; }
                // 이미 예산과 정확히 일치하면 건드리지 않는다 — 불필요한 .meta 변경을 만들지 않는다.
                if (managed && ps.maxTextureSize == target && !uncompressedNow
                    && ps.textureCompression == TextureImporterCompression.Compressed
                    && ps.format == TextureImporterFormat.Automatic
                    && !ps.crunchedCompression) { untouched++; continue; }

                (int newW, int newH) = Resized(srcW, srcH, target);
                bool potAfter = IsPot(newW) && IsPot(newH);

                bool mip = imp.mipmapEnabled;
                long before = Estimate(tex.width, tex.height, uncompressedNow, mip, HasAlpha(tex.format));
                bool compressedAfter = potAfter;
                long after = Estimate(newW, newH, !compressedAfter, mip, HasAlpha(tex.format));
                beforeBytes += before;
                afterBytes += after;

                rows.Add(string.Format("{0,7:F2}→{1,6:F2}MB | {2}x{3}→{4}x{5} | {6} | {7} | {8}",
                    before / 1048576.0, after / 1048576.0, tex.width, tex.height, newW, newH,
                    (compressedAfter ? "compressed" : "UNCOMPRESSED"),
                    (mip ? "mip" : "nomip"), path));

                if (!compressedAfter)
                    stragglers.Add(string.Format("{0,6:F2}MB {1}x{2} {3}", after / 1048576.0, newW, newH, path));

                changed++;
                if (!apply) continue;

                ps.name = Platform;
                ps.overridden = true;
                ps.maxTextureSize = target;
                ps.format = TextureImporterFormat.Automatic;
                ps.textureCompression = TextureImporterCompression.Compressed;
                ps.crunchedCompression = false;
                ps.compressionQuality = 50;
                imp.SetPlatformTextureSettings(ps);

                EditorUtility.SetDirty(imp);
                AssetDatabase.WriteImportSettingsIfDirty(path);
            }
        }
        finally
        {
            if (apply) AssetDatabase.StopAssetEditing();
        }

        if (apply) AssetDatabase.Refresh();

        var sb = new StringBuilder();
        sb.AppendLine((apply ? "APPLY" : "REPORT") + "   대상 텍스처 " + guids.Length + "장");
        sb.AppendLine("바뀜 " + changed + "장 / 그대로 " + untouched + "장");
        sb.AppendLine(string.Format("추정 텍스처 용량  {0:F1} MB → {1:F1} MB  (Δ {2:F1} MB)",
            beforeBytes / 1048576.0, afterBytes / 1048576.0, (beforeBytes - afterBytes) / 1048576.0));
        sb.AppendLine();
        sb.AppendLine("before→after | 해상도 | 압축 | mip | 경로");
        rows.Sort((a, b) => string.CompareOrdinal(b, a));
        foreach (var r in rows) sb.AppendLine(r);
        sb.AppendLine();
        sb.AppendLine("=== 축소 후에도 POT 이 아니라 무압축으로 남는 것 (" + stragglers.Count + "장) ===");
        sb.AppendLine("원본을 POT 로 다시 뽑으면 추가로 더 줄일 수 있다.");
        foreach (var s in stragglers) sb.AppendLine("  " + s);

        string outPath = Path.Combine(
            Directory.GetParent(Application.dataPath).FullName, "Temp",
            apply ? "webgl-texture-budget-apply.txt" : "webgl-texture-budget-report.txt");
        File.WriteAllText(outPath, sb.ToString());
        Debug.Log(string.Format("[WebGLTextureBudget] {0} 완료 — {1}장 변경, 추정 {2:F1}MB → {3:F1}MB → {4}",
            apply ? "적용" : "리포트", changed, beforeBytes / 1048576.0, afterBytes / 1048576.0, outPath));
    }

    static int Budget(string path)
    {
        foreach (var r in Rules)
        {
            if (!path.StartsWith(r.Prefix, StringComparison.OrdinalIgnoreCase)) continue;
            return IsDataMap(path) ? Mathf.Min(r.Max, DataMapMax) : r.Max;
        }
        return IsDataMap(path) ? Mathf.Min(DefaultMax, DataMapMax) : DefaultMax;
    }

    static bool IsDataMap(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        return DataMapMarkers.Any(name.Contains);
    }

    /// <summary>maxTextureSize 는 긴 변을 상한에 맞추고 aspect 를 유지한다.</summary>
    static (int, int) Resized(int w, int h, int max)
    {
        int longest = Mathf.Max(w, h);
        if (longest <= max) return (w, h);
        double s = (double)max / longest;
        return (Mathf.Max(1, (int)Math.Round(w * s)), Mathf.Max(1, (int)Math.Round(h * s)));
    }

    /// <summary>대략적인 GPU 바이트. 순위와 절감폭을 보기 위한 값이지 정확한 빌드 크기가 아니다.</summary>
    static long Estimate(int w, int h, bool uncompressed, bool mip, bool alpha)
    {
        double bpp = uncompressed ? (alpha ? 4.0 : 3.0) : (alpha ? 1.0 : 0.5); // RGBA32/RGB24 vs DXT5/DXT1
        double bytes = w * (double)h * bpp;
        if (mip) bytes *= 4.0 / 3.0;
        return (long)bytes;
    }

    static bool IsUncompressed(TextureFormat f) =>
        f == TextureFormat.RGBA32 || f == TextureFormat.ARGB32 || f == TextureFormat.RGB24 ||
        f == TextureFormat.BGRA32 || f == TextureFormat.RGBAHalf || f == TextureFormat.RGBAFloat ||
        f == TextureFormat.R8 || f == TextureFormat.R16 || f == TextureFormat.RG16 || f == TextureFormat.RGB565;

    static bool HasAlpha(TextureFormat f) =>
        f == TextureFormat.RGBA32 || f == TextureFormat.ARGB32 || f == TextureFormat.BGRA32 ||
        f == TextureFormat.DXT5 || f == TextureFormat.DXT5Crunched ||
        f == TextureFormat.RGBAHalf || f == TextureFormat.RGBAFloat || f == TextureFormat.BC7;

    static bool IsPot(int v) => v > 0 && (v & (v - 1)) == 0;
}
