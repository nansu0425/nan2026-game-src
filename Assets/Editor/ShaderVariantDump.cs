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
/// SVC 단위(셰이더·passType·키워드 집합)로 기록하고, 끝에 "전투 씬 warm-up 대상인가"를
/// 분류해 <c>summary.txt</c> 로 집계한다. <c>BattleShaderVariants</c> 를 플레이 관찰이 아니라
/// 빌드에서 자동 생성하기 위한 측정 기반이다 — 런타임이 쓸 수 있는 variant 는 반드시
/// 이 덤프의 부분집합이므로(빌드에 없는 것은 못 쓴다) 여기서 만든 목록은 놓침이 없다.
/// <c>Temp/</c> 가 아니라 <c>Library/</c> 인 이유: 에디터를 껐다 켜도 직전 빌드의 덤프로
/// SVC 를 재생성할 수 있어야 한다.</item>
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

    const string BattleScenePath = "Assets/Scenes/BattleSceneNanSu.unity";
    const string TitleCollectionPath =
        "Assets/Settings/TitleShaderVariants.shadervariants";
    const string BattleCollectionPath =
        "Assets/Settings/BattleShaderVariants.shadervariants";

    const string DumpDirectory = "Library/ShaderVariantBuildDump";
    const string RawOutPath = DumpDirectory + "/variants.txt";
    const string SummaryOutPath = DumpDirectory + "/summary.txt";

    // 실측(2026-08-08, cold): variant 143개 ≈ 33초. warm-up 시간 외삽에 쓴다.
    const float MeasuredWarmupSeconds = 33f;
    const int MeasuredWarmupVariants = 143;

    static readonly Dictionary<string, int> keywordHits = new();
    static int watchedVariants;

    /// <summary>SVC 단위 키("셰이더\tpassType\t정렬된 키워드")로 중복을 접는다 —
    /// vertex/fragment 스니펫이 같은 variant 를 두 번 보고하기 때문이다.</summary>
    static readonly HashSet<string> seenVariantKeys = new();
    static readonly Dictionary<string, int> variantCountByShader = new();

    static readonly HashSet<string> battleSceneShaders = new();
    static readonly HashSet<string> pipelineShaders = new();
    static readonly HashSet<string> titleVariantKeys = new();
    static readonly HashSet<string> battleCollectionKeys = new();
    static int battleCollectionShaderCount;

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

        // 분류 기준을 빌드 시작 시점에 굳힌다. "전투에서 쓸 수 있는 셰이더" =
        // 전투 씬 의존성 ∪ 렌더 파이프라인 의존성(post FX 의 Hidden/ 셰이더는 씬이
        // 아니라 URP 에셋·GlobalSettings 가 참조한다).
        CollectShaderNames(new[] { BattleScenePath }, battleSceneShaders);
        CollectShaderNames(CollectRenderPipelineAssetPaths(), pipelineShaders);
        CollectCollectionVariantKeys(TitleCollectionPath, titleVariantKeys, out _);
        CollectCollectionVariantKeys(
            BattleCollectionPath,
            battleCollectionKeys,
            out battleCollectionShaderCount);

        Directory.CreateDirectory(DumpDirectory);
        File.WriteAllText(
            RawOutPath,
            $"# full shader variant dump — {report.summary.platform} — " +
            $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\n" +
            "# 한 줄 = SVC 단위 variant (셰이더 | passType | 정렬된 키워드)\n\n");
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
            string shaderName = key[..key.IndexOf('\t')];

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
            $"shaders={battleCollectionShaderCount})");
        summary.AppendLine(
            $"battle 로 분류됐지만 현재 SVC 에 없는 variant={missingFromCollection}");
        summary.AppendLine(
            $"현재 SVC 에 있지만 이번 빌드 덤프에 없는 variant={staleCollectionKeys.Length}");
        foreach (string key in staleCollectionKeys)
            summary.AppendLine($"  stale: {FormatKey(key)}");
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
        List<string> fresh = null;

        foreach (ShaderCompilerData entry in data)
        {
            string key = MakeKey(
                shader.name, snippet.passType, SortedKeywords(entry));
            if (!seenVariantKeys.Add(key))
                continue;

            Bump(variantCountByShader, shader.name);
            (fresh ??= new List<string>()).Add(FormatKey(key));
        }

        // 새로 본 variant 만 그때그때 붙인다 — 빌드가 끊겨도 부분 덤프가 남는다.
        if (fresh != null)
            File.AppendAllLines(RawOutPath, fresh);
    }

    static string[] SortedKeywords(ShaderCompilerData entry) =>
        entry.shaderKeywordSet
            .GetShaderKeywords()
            .Select(k => k.name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

    static string MakeKey(
        string shaderName, PassType passType, IEnumerable<string> sortedKeywords) =>
        $"{shaderName}\t{(int)passType}\t{string.Join(" ", sortedKeywords)}";

    static string FormatKey(string key)
    {
        string[] parts = key.Split('\t');
        return $"{parts[0]} | passType={(PassType)int.Parse(parts[1])} | {parts[2]}";
    }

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

    /// <summary>루트 에셋들의 재귀 의존성에서 셰이더 이름을 모은다.</summary>
    static void CollectShaderNames(
        IEnumerable<string> rootPaths, HashSet<string> into)
    {
        foreach (string root in rootPaths)
        {
            foreach (string dep in AssetDatabase.GetDependencies(root, true))
            {
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(dep);
                if (shader != null)
                    into.Add(shader.name);
            }
        }
    }

    /// <summary>
    /// 렌더 파이프라인이 끌고 들어가는 에셋 루트: Graphics/Quality 의 URP 에셋과
    /// URP GlobalSettings(Unity 6 는 Blit·post FX 등 Hidden/ 셰이더 참조가 여기 산다).
    /// </summary>
    static IEnumerable<string> CollectRenderPipelineAssetPaths()
    {
        var paths = new HashSet<string>();

        void Add(UnityEngine.Object asset)
        {
            if (asset == null)
                return;
            string path = AssetDatabase.GetAssetPath(asset);
            if (!string.IsNullOrEmpty(path))
                paths.Add(path);
        }

        Add(GraphicsSettings.defaultRenderPipeline);
        for (int i = 0; i < QualitySettings.names.Length; i++)
            Add(QualitySettings.GetRenderPipelineAssetAt(i));

        foreach (string guid in AssetDatabase.FindAssets(
                     "t:RenderPipelineGlobalSettings"))
            paths.Add(AssetDatabase.GUIDToAssetPath(guid));

        return paths;
    }

    /// <summary>
    /// SVC 에셋을 variant 키 집합으로 읽는다. 열거용 공개 API 가 없어
    /// SerializedObject 로 내부 구조(m_Shaders[].first / second.variants[])를 읽는다.
    /// </summary>
    static void CollectCollectionVariantKeys(
        string assetPath, HashSet<string> into, out int shaderCount)
    {
        shaderCount = 0;

        var collection =
            AssetDatabase.LoadAssetAtPath<ShaderVariantCollection>(assetPath);
        if (collection == null)
            return;

        var serialized = new SerializedObject(collection);
        SerializedProperty shaders = serialized.FindProperty("m_Shaders");
        if (shaders == null)
            return;

        for (int i = 0; i < shaders.arraySize; i++)
        {
            SerializedProperty entry = shaders.GetArrayElementAtIndex(i);
            var shader = entry.FindPropertyRelative("first").objectReferenceValue
                as Shader;
            if (shader == null)
                continue;

            shaderCount++;
            SerializedProperty variants =
                entry.FindPropertyRelative("second.variants");
            for (int v = 0; v < variants.arraySize; v++)
            {
                SerializedProperty variant = variants.GetArrayElementAtIndex(v);
                string[] keywords = variant.FindPropertyRelative("keywords")
                    .stringValue
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .OrderBy(n => n, StringComparer.Ordinal)
                    .ToArray();
                into.Add(MakeKey(
                    shader.name,
                    (PassType)variant.FindPropertyRelative("passType").intValue,
                    keywords));
            }
        }
    }
}
