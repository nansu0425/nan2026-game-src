using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 빌드에 <b>실제로 들어가는</b> 셰이더 variant 를 파일로 덤프하는 진단 도구.
///
/// <para><b>왜 필요한가.</b> <c>shader_feature</c> variant 는 "머티리얼 에셋이 켜 놓은 키워드
/// 조합" 에서만 수집된다. 런타임에만 켜는 키워드(<c>Material.EnableKeyword</c>)는 그 수집을
/// 통째로 빠져나가므로, 에디터에서는 멀쩡한데 빌드에서만 죽는다 — 에디터가 셰이더를
/// on-demand 로 컴파일해 주기 때문이다. 이 차이는 <b>빌드를 해 봐야만</b> 보인다.</para>
///
/// <para>산출물 둘.</para>
/// <list type="bullet">
/// <item><b>감시 덤프</b> <c>Temp/shader-variant-dump.txt</c> — <see cref="WatchedShaders"/> 로
/// 좁힌 기존 진단(특정 키워드의 생존 확인). 전체를 사람이 읽기엔 수만 줄이라 좁혀 둔다.</item>
/// <item><b>전수 덤프</b> <c>Library/ShaderVariantBuildDump/</c> — 빌드 수록 variant 전체를
/// SVC 단위(셰이더·passType·키워드 집합)로 기록하고(사람용 <c>variants.txt</c> +
/// 기계용 <c>variant-keys.txt</c>), 끝에 "전투 씬 warm-up 대상인가"를 분류해
/// <c>summary.txt</c> 로 집계한다. 런타임이 쓸 수 있는 variant 는 반드시 이 덤프의
/// 부분집합이므로(빌드에 없는 것은 못 쓴다) <c>BattleShaderVariants</c> 유지보수의
/// ground truth 다. 빌드가 성공하면 <see cref="BattleShaderVariantsMaintenance"/> 가
/// 이어서 돌아 stale 제거·커버리지 검사까지 마친다.</item>
/// </list>
/// </summary>
class ShaderVariantDump :
    IPreprocessShaders, IPreprocessBuildWithReport, IPostprocessBuildWithReport
{
    public int callbackOrder => 0;

    // ---- 감시 덤프(기존 진단) ------------------------------------------------

    /// <summary>이름에 이 조각이 들어가는 셰이더만 감시 덤프에 적는다.</summary>
    static readonly string[] WatchedShaders =
    {
        "NAN2026/Lit Crevasse Stencil",
    };

    /// <summary>존재 여부를 따로 세는 키워드. 없으면 그 연출이 빌드에서 죽는다.</summary>
    static readonly string[] WatchedKeywords =
    {
        "_EMISSION",
    };

    const string WatchedOutPath = "Temp/shader-variant-dump.txt";

    // ---- 전수 덤프 ----------------------------------------------------------

    const string RawOutPath =
        BattleShaderVariantsScope.DumpDirectory + "/variants.txt";
    const string SummaryOutPath =
        BattleShaderVariantsScope.DumpDirectory + "/summary.txt";

    // 실측(2026-08-08, cold): variant 143개 ≈ 33초. warm-up 시간 외삽에 쓴다.
    const float MeasuredWarmupSeconds = 33f;
    const int MeasuredWarmupVariants = 143;

    static readonly Dictionary<string, int> keywordHits = new();
    static int watchedVariants;

    /// <summary>SVC 단위 키로 중복을 접는다 — vertex/fragment 스니펫이 같은
    /// variant 를 두 번 보고하기 때문이다.</summary>
    static readonly HashSet<string> seenVariantKeys = new();
    static readonly Dictionary<string, int> variantCountByShader = new();

    static readonly HashSet<string> battleSceneShaders = new();
    static readonly HashSet<string> pipelineShaders = new();
    static readonly HashSet<string> titleVariantKeys = new();
    static readonly HashSet<string> battleCollectionKeys = new();
    static readonly HashSet<string> battleCollectionShaders = new();

    public void OnPreprocessBuild(BuildReport report)
    {
        keywordHits.Clear();
        watchedVariants = 0;

        Directory.CreateDirectory("Temp");
        File.WriteAllText(
            WatchedOutPath,
            $"# shader variant dump — {report.summary.platform}\n" +
            $"# watched: {string.Join(", ", WatchedShaders)}\n\n");

        seenVariantKeys.Clear();
        variantCountByShader.Clear();
        battleSceneShaders.Clear();
        pipelineShaders.Clear();
        titleVariantKeys.Clear();
        battleCollectionKeys.Clear();
        battleCollectionShaders.Clear();

        // 분류 기준을 빌드 시작 시점에 굳힌다.
        battleSceneShaders.UnionWith(
            BattleShaderVariantsScope.CollectSceneShaderNames());
        pipelineShaders.UnionWith(
            BattleShaderVariantsScope.CollectPipelineShaderNames());
        BattleShaderVariantsScope.CollectCollectionVariantKeys(
            BattleShaderVariantsScope.TitleCollectionPath, titleVariantKeys, null);
        BattleShaderVariantsScope.CollectCollectionVariantKeys(
            BattleShaderVariantsScope.BattleCollectionPath,
            battleCollectionKeys,
            battleCollectionShaders);

        Directory.CreateDirectory(BattleShaderVariantsScope.DumpDirectory);
        string header =
            $"# full shader variant dump — {report.summary.platform} — " +
            $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\n";
        File.WriteAllText(
            RawOutPath,
            header + "# 한 줄 = SVC 단위 variant (셰이더 | passType | 정렬된 키워드)\n\n");
        File.WriteAllText(BattleShaderVariantsScope.DumpKeysPath, header);
    }

    public void OnProcessShader(
        Shader shader,
        ShaderSnippetData snippet,
        IList<ShaderCompilerData> data)
    {
        DumpWatched(shader, snippet, data);
        RecordAll(shader, snippet, data);
    }

    public void OnPostprocessBuild(BuildReport report)
    {
        // 분류: title(타이틀 SVC 가 이미 데우는 variant) → battle(씬/파이프라인 의존)
        // → other(어느 기준에도 안 걸림 — Shader.Find 전용·AlwaysIncluded 후보.
        // 여기 있는 것이 전투에서 쓰인다면 필터를 넓혀야 하므로 목록으로 남긴다).
        int titleCount = 0;
        var battleKeys = new HashSet<string>();
        var battleCountByShader = new Dictionary<string, int>();
        var otherCountByShader = new Dictionary<string, int>();
        int battleFromScene = 0;
        int battleFromPipeline = 0;

        foreach (string key in seenVariantKeys)
        {
            string shaderName = BattleShaderVariantsScope.ShaderNameOfKey(key);

            if (titleVariantKeys.Contains(key))
            {
                titleCount++;
                continue;
            }

            if (battleSceneShaders.Contains(shaderName))
            {
                battleFromScene++;
                battleKeys.Add(key);
                Bump(battleCountByShader, shaderName);
            }
            else if (pipelineShaders.Contains(shaderName))
            {
                battleFromPipeline++;
                battleKeys.Add(key);
                Bump(battleCountByShader, shaderName);
            }
            else
            {
                Bump(otherCountByShader, shaderName);
            }
        }

        int otherCount = otherCountByShader.Values.Sum();
        int missingFromCollection = battleKeys.Count(
            k => !battleCollectionKeys.Contains(k));
        var staleCollectionKeys = battleCollectionKeys
            .Where(k => !seenVariantKeys.Contains(k))
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToArray();
        float estimatedSeconds =
            battleKeys.Count * MeasuredWarmupSeconds / MeasuredWarmupVariants;

        var summary = new System.Text.StringBuilder();
        summary.AppendLine(
            $"# shader variant build dump summary — {report.summary.platform} — " +
            $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        summary.AppendLine($"# raw: {RawOutPath}");
        summary.AppendLine();
        summary.AppendLine("[빌드 전체]");
        summary.AppendLine(
            $"variants(SVC 단위)={seenVariantKeys.Count} " +
            $"shaders={variantCountByShader.Count}");
        summary.AppendLine();
        summary.AppendLine("[분류]");
        summary.AppendLine(
            $"battle 합계={battleKeys.Count} " +
            $"(씬 의존={battleFromScene}, 파이프라인 의존={battleFromPipeline}) " +
            $"title={titleCount} other={otherCount}");
        summary.AppendLine(
            $"battle 전체 warm-up 외삽 ≈ {estimatedSeconds:F0}초 cold " +
            $"(실측 {MeasuredWarmupVariants}개={MeasuredWarmupSeconds:F0}초 기준)");
        summary.AppendLine();
        summary.AppendLine(
            "[현재 BattleShaderVariants 대비] " +
            $"(현재: variants={battleCollectionKeys.Count} " +
            $"shaders={battleCollectionShaders.Count})");
        summary.AppendLine(
            $"battle 로 분류됐지만 현재 SVC 에 없는 variant={missingFromCollection}");
        summary.AppendLine(
            $"현재 SVC 에 있지만 이번 빌드 덤프에 없는 variant={staleCollectionKeys.Length}");
        foreach (string key in staleCollectionKeys)
            summary.AppendLine(
                $"  stale: {BattleShaderVariantsScope.FormatKey(key)}");
        summary.AppendLine();
        AppendShaderCounts(
            summary, "[battle 셰이더별 variant 수]", battleCountByShader);
        summary.AppendLine();
        AppendShaderCounts(
            summary,
            "[other 로 분류된 셰이더] (전투에서 쓰이는 게 있으면 필터를 넓힌다)",
            otherCountByShader);

        File.WriteAllText(SummaryOutPath, summary.ToString());
        Debug.Log(
            $"[ShaderVariantDump] 빌드 variants={seenVariantKeys.Count}, " +
            $"battle={battleKeys.Count}(외삽 ≈{estimatedSeconds:F0}초), " +
            $"현재 SVC 에 없는 battle variant={missingFromCollection}, " +
            $"stale SVC variant={staleCollectionKeys.Length} → {SummaryOutPath}");

        // 완주한 덤프에서만 유지보수를 돌린다 — 부분 덤프로 SVC 를 깎는 사고 방지.
        if (report.summary.totalErrors == 0 && seenVariantKeys.Count > 0)
        {
            File.AppendAllText(
                SummaryOutPath, "\n" + BattleShaderVariantsMaintenance.Run());
        }
    }

    // ---- 감시 덤프 ----------------------------------------------------------

    static void DumpWatched(
        Shader shader, ShaderSnippetData snippet, IList<ShaderCompilerData> data)
    {
        if (!WatchedShaders.Any(w => shader.name == w))
            return;

        using StreamWriter writer = File.AppendText(WatchedOutPath);

        foreach (ShaderCompilerData entry in data)
        {
            string[] keywords = SortedKeywords(entry);

            watchedVariants++;
            foreach (string watched in WatchedKeywords)
            {
                if (keywords.Contains(watched))
                {
                    keywordHits.TryGetValue(watched, out int hits);
                    keywordHits[watched] = hits + 1;
                }
            }

            writer.WriteLine(
                $"{shader.name} | pass={snippet.passName} type={snippet.shaderType} " +
                $"passType={snippet.passType} | {string.Join(" ", keywords)}");
        }

        // 매 스니펫 끝에 집계를 덧붙인다 — 빌드가 어디서 끊겨도 그때까지의 수가 남는다.
        writer.WriteLine(
            $"# running total: variants={watchedVariants} " +
            string.Join(
                " ",
                WatchedKeywords.Select(
                    k => $"{k}={(keywordHits.TryGetValue(k, out int h) ? h : 0)}")));
    }

    // ---- 전수 덤프 ----------------------------------------------------------

    static void RecordAll(
        Shader shader, ShaderSnippetData snippet, IList<ShaderCompilerData> data)
    {
        List<string> freshKeys = null;

        foreach (ShaderCompilerData entry in data)
        {
            string key = BattleShaderVariantsScope.MakeKey(
                shader.name, snippet.passType, SortedKeywords(entry));
            if (!seenVariantKeys.Add(key))
                continue;

            Bump(variantCountByShader, shader.name);
            (freshKeys ??= new List<string>()).Add(key);
        }

        if (freshKeys == null)
            return;

        // 새로 본 variant 만 그때그때 붙인다 — 빌드가 끊겨도 부분 덤프가 남는다.
        File.AppendAllLines(BattleShaderVariantsScope.DumpKeysPath, freshKeys);
        File.AppendAllLines(
            RawOutPath,
            freshKeys.Select(BattleShaderVariantsScope.FormatKey));
    }

    static string[] SortedKeywords(ShaderCompilerData entry) =>
        entry.shaderKeywordSet
            .GetShaderKeywords()
            .Select(k => k.name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

    static void Bump(Dictionary<string, int> counts, string key)
    {
        counts.TryGetValue(key, out int count);
        counts[key] = count + 1;
    }

    static void AppendShaderCounts(
        System.Text.StringBuilder summary,
        string heading,
        Dictionary<string, int> counts)
    {
        summary.AppendLine($"{heading} 합계 shaders={counts.Count}");
        foreach (KeyValuePair<string, int> pair in counts
                     .OrderByDescending(p => p.Value)
                     .ThenBy(p => p.Key, StringComparer.Ordinal))
        {
            summary.AppendLine($"  {pair.Value,5}  {pair.Key}");
        }
    }
}
