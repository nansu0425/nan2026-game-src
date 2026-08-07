using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// WebGL 빌드 진입점. 로컬(Editor 메뉴 / CLI batchmode)에서 재현 가능한 WebGL 빌드를 만든다.
///
/// <para><b>압축을 끈다.</b> 정적 호스팅(GitHub Pages / itch.io)은 응답에 Content-Encoding
/// 헤더를 붙일 수 없다. 예전에는 Gzip + Decompression Fallback(브라우저가 못 풀면 JS 로 복원)
/// 으로 대응했는데, <b>그 JS 복원이 로딩 시간의 대부분이었다</b> — 배포본 실측에서 첫 로딩
/// 18.1초 중 15.1초가 첫 씬 로드 이전 구간이었고, 압축을 미리 푼 페이로드로 같은 빌드를 띄우면
/// 3.4초였다(`.data` 만 풀어도 6.4초). 241 MB(`.data` 190 + `.wasm` 50)를 단일 스레드 JS
/// inflate 로 푸는 값이다.
///
/// 압축이 없으면 Content-Encoding 헤더가 애초에 필요 없으므로, 헤더를 못 붙이는 제약은
/// 그대로 두고 병목만 사라진다.
///
/// <para><b>다운로드는 늘지 않는다 (배포 후 실측).</b> 산출물이 241.3 MB 로 커지는 건 맞지만
/// <b>디스크 크기일 뿐이다</b> — GitHub Pages 가 `.data`(application/octet-stream)와
/// `.wasm`(application/wasm)에 <b>on-the-fly gzip 을 붙여</b> 준다. 실제 wire 는 182.8 MB 로
/// 종전 179.0 MB 대비 +2.1% 이고, 그 차이의 상당 부분은 그 사이 늘어난 콘텐츠다. 헤더가
/// 붙으므로 브라우저가 <b>네이티브로</b> 푼다 — 우리가 JS 로 풀던 그 일이다.</para>
///
/// CI(GitHub Actions)는 game-ci/unity-builder 의 기본 빌드를 쓰며, 압축 설정은
/// ProjectSettings 에 커밋된 값을 사용한다. 이 스크립트는 로컬 빌드·검증 및 개발 편의용이다.
/// </summary>
public static class WebGLBuilder
{
    // 빌드 산출물 위치. .gitignore 의 Builds/ 규칙에 포함되어 커밋되지 않는다.
    const string DefaultOutputPath = "Builds/WebGL";

    [MenuItem("Build/WebGL Build")]
    public static void BuildFromMenu() => Build();

    /// <summary>
    /// batchmode 진입점:
    ///   Unity.exe -batchmode -quit -projectPath . -executeMethod WebGLBuilder.Build -logFile -
    /// -buildOutput &lt;path&gt; 인자로 출력 경로를 override 할 수 있다.
    /// </summary>
    public static void Build()
    {
        string outputPath = GetArg("-buildOutput") ?? DefaultOutputPath;

        // 정적 호스팅 대응(핵심). 압축을 끄면 Content-Encoding 헤더가 필요 없어져 Pages/itch
        // 에서 그대로 로드된다. 이유는 클래스 주석 참조 — 되돌리면 로딩이 3배 이상 길어진다.
        // ProjectSettings 에 커밋된 값과 같아야 CI(기본 빌드) 와 로컬 빌드가 갈리지 않는다.
        PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
        PlayerSettings.WebGL.decompressionFallback = false;
        // Assets/WebGLTemplates/FullWindow — 캔버스가 브라우저 창을 전부 채운다(여백·푸터
        // 없음). ProjectSettings 에 커밋된 값과 같아야 CI 배포본과 로컬 빌드가 갈리지 않는다.
        PlayerSettings.WebGL.template = "PROJECT:FullWindow";

        // WebGL 이 활성 빌드 타깃이 아니면 전환한다(로컬 편의; CI 는 unity-builder 가 처리).
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.WebGL)
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.WebGL, BuildTarget.WebGL);

        string[] scenes = EditorBuildSettings.scenes
            .Where(s => s.enabled)
            .Select(s => s.path)
            .ToArray();

        if (scenes.Length == 0)
            throw new Exception("빌드에 포함할 씬이 없습니다. Build Settings 의 Scenes In Build 를 확인하세요.");

        var options = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = outputPath,
            target = BuildTarget.WebGL,
            targetGroup = BuildTargetGroup.WebGL,
            options = BuildOptions.None,
        };

        BuildReport report = BuildPipeline.BuildPlayer(options);
        BuildSummary summary = report.summary;

        if (summary.result == BuildResult.Succeeded)
        {
            Debug.Log($"[WebGLBuilder] 빌드 성공: {summary.totalSize} bytes → {outputPath}");
        }
        else
        {
            // batchmode 에서 비정상 종료 코드로 CI 가 실패를 인지하게 한다.
            string msg = $"[WebGLBuilder] 빌드 실패: result={summary.result}, errors={summary.totalErrors}";
            Debug.LogError(msg);
            if (Application.isBatchMode)
                EditorApplication.Exit(1);
            throw new Exception(msg);
        }
    }

    static string GetArg(string name)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == name)
                return args[i + 1];
        return null;
    }
}
