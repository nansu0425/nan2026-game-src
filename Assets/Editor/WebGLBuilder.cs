using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// WebGL 빌드 진입점. 로컬(Editor 메뉴 / CLI batchmode)에서 재현 가능한 WebGL 빌드를 만든다.
/// 정적 호스팅(GitHub Pages / itch.io)은 응답에 Content-Encoding 헤더를 붙일 수 없으므로,
/// Gzip 압축으로 용량을 줄이되 Decompression Fallback(브라우저가 못 풀면 JS로 복원)을 켜서
/// 헤더 없이도 로드되게 강제한다.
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

        // 정적 호스팅 대응(핵심). 이 두 설정이 없으면 Pages/itch 에서 로드 실패한다.
        PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;
        PlayerSettings.WebGL.decompressionFallback = true;
        PlayerSettings.WebGL.template = "APPLICATION:Default";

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
