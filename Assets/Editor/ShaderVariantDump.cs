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
/// <para>산출물은 <c>Temp/shader-variant-dump.txt</c>. 감시 대상은
/// <see cref="WatchedShaders"/> 로 좁혀 둔다 — 전체를 덤프하면 수만 줄이 나와 읽을 수 없다.</para>
/// </summary>
class ShaderVariantDump : IPreprocessShaders, IPreprocessBuildWithReport
{
    public int callbackOrder => 0;

    /// <summary>이름에 이 조각이 들어가는 셰이더만 덤프한다.</summary>
    static readonly string[] WatchedShaders =
    {
        "NAN2026/Lit Crevasse Stencil",
    };

    /// <summary>존재 여부를 따로 세는 키워드. 없으면 그 연출이 빌드에서 죽는다.</summary>
    static readonly string[] WatchedKeywords =
    {
        "_EMISSION",
    };

    const string OutPath = "Temp/shader-variant-dump.txt";

    static readonly Dictionary<string, int> keywordHits = new();
    static int totalVariants;

    public void OnPreprocessBuild(BuildReport report)
    {
        keywordHits.Clear();
        totalVariants = 0;

        Directory.CreateDirectory("Temp");
        File.WriteAllText(
            OutPath,
            $"# shader variant dump — {report.summary.platform}\n" +
            $"# watched: {string.Join(", ", WatchedShaders)}\n\n");
    }

    public void OnProcessShader(
        Shader shader,
        ShaderSnippetData snippet,
        IList<ShaderCompilerData> data)
    {
        if (!WatchedShaders.Any(w => shader.name == w))
            return;

        using StreamWriter writer = File.AppendText(OutPath);

        foreach (ShaderCompilerData entry in data)
        {
            string[] keywords = entry.shaderKeywordSet
                .GetShaderKeywords()
                .Select(k => k.name)
                .OrderBy(n => n)
                .ToArray();

            totalVariants++;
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
            $"# running total: variants={totalVariants} " +
            string.Join(
                " ",
                WatchedKeywords.Select(
                    k => $"{k}={(keywordHits.TryGetValue(k, out int h) ? h : 0)}")));
    }
}
