using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// 타이틀 씬을 <b>데이터가 아니라 코드로</b> 만든다 — 전투 씬과 같은 이유다(씬 파일
/// merge 충돌 회피 + 재실행 멱등성).
///
/// <para><b>이 씬의 유일한 요건은 "가벼울 것"이다.</b> 브라우저가 링크를 열면 Unity 는
/// 빌드 인덱스 0 번 씬을 올린 뒤에야 첫 화면을 그린다. 그 씬이 무거우면 사람은 그동안
/// 아무것도 못 본다 — 전에는 전투 씬이 0 번이라 다운로드가 끝난 뒤에도 CPU 로만 10초
/// 넘게 걸렸다. 그래서 여기에는 <b>타이틀을 그리는 데 필요한 것 말고는 넣지 않는다.</b>
/// 특히 캐릭터 프리팹·스테이지 프롭·적으로 이어지는 직렬화 참조를 만들지 않는다
/// (<see cref="CharacterVisualLibrary"/> 주석 참조).</para>
///
/// <para>전투 씬은 <see cref="BattleSceneLoader"/> 가 이 씬이 떠 있는 동안 뒤에서
/// 올린다.</para>
/// </summary>
public static class TitleSceneSetup
{
    public const string ScenePath = "Assets/Scenes/TitleSceneNanSu.unity";
    public const string BattleScenePath =
        "Assets/Scenes/BattleSceneNanSu.unity";
    const string BattleSceneName = "BattleSceneNanSu";
    const string TitleSystemName = "Title System";

    [MenuItem("NAN2026/Flow/Setup Title Scene")]
    public static void Setup()
    {
        if (AssetDatabase.LoadAssetAtPath<CharacterRoster>(
                CharacterSelectionSetup.RosterPath) == null)
        {
            throw new FileNotFoundException(
                "CharacterRoster was not found. Run " +
                "NAN2026/Characters/Setup Character Selection first.",
                CharacterSelectionSetup.RosterPath);
        }

        Scene scene = OpenOrCreateScene();

        // 재실행 멱등성: 지난 실행이 만든 것을 지우고 처음부터 세운다.
        GameObject[] roots = scene.GetRootGameObjects();
        for (int index = 0; index < roots.Length; index++)
            Object.DestroyImmediate(roots[index]);

        BuildCamera();
        BuildTitleSystem();
        ApplyRenderSettings();

        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene, ScenePath))
            throw new IOException($"Failed to save {ScenePath}.");

        ConfigureBuildSettings();
        Validate(scene);

        Debug.Log(
            "[TitleSceneSetup] TitleSceneNanSu 를 만들고 빌드 인덱스 0 번으로 " +
            "등록했습니다. 전투 씬은 1 번이고, 개발·테스트 씬은 빌드에서 " +
            "빠졌습니다.");
    }

    static Scene OpenOrCreateScene()
    {
        if (File.Exists(ScenePath))
            return EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        Scene created = EditorSceneManager.NewScene(
            NewSceneSetup.EmptyScene,
            NewSceneMode.Single);
        if (!EditorSceneManager.SaveScene(created, ScenePath))
            throw new IOException($"Failed to create {ScenePath}.");

        return created;
    }

    /// <summary>
    /// UI 는 Screen Space - Overlay 라 카메라가 그리지 않는다. 그래도 카메라를 두는
    /// 이유는 둘이다 — 카메라가 하나도 없으면 Unity 가 경고를 내고, 캔버스 뒤의
    /// 배경색을 정할 것이 없어진다. 그래서 <b>아무것도 렌더하지 않는</b> 카메라를
    /// 둔다(culling mask 0).
    /// </summary>
    static void BuildCamera()
    {
        GameObject cameraObject = new(
            "Main Camera",
            typeof(Camera),
            typeof(AudioListener));
        cameraObject.tag = "MainCamera";
        cameraObject.transform.position = new Vector3(0f, 0f, -10f);

        Camera camera = cameraObject.GetComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.004f, 0.006f, 0.009f, 1f);
        camera.cullingMask = 0;
        camera.orthographic = true;
        camera.orthographicSize = 5f;
        camera.nearClipPlane = 0.1f;
        camera.farClipPlane = 20f;
        camera.allowHDR = false;
        camera.allowMSAA = false;
    }

    static void BuildTitleSystem()
    {
        // 씬을 연 <b>뒤에</b> 로드한다. OpenScene 은 쓰이지 않는 에셋을 내릴 수 있어서,
        // 그 전에 잡아 둔 참조를 대입하면 조용히 null 이 저장된다(실제로 그렇게 됐다).
        CharacterRoster roster =
            AssetDatabase.LoadAssetAtPath<CharacterRoster>(
                CharacterSelectionSetup.RosterPath);

        GameObject titleSystem = new(TitleSystemName);

        // 실행 순서: CharacterSelectionScreen(-800) → TitleScreen(-790) →
        // BattleSceneLoader(-700). 선택 화면이 먼저 자기 UI 를 세우고, 타이틀이
        // 그 위를 덮은 뒤, 로더가 배경 로드를 건다.
        CharacterSelectionScreen selection =
            titleSystem.AddComponent<CharacterSelectionScreen>();
        titleSystem.AddComponent<TitleScreen>();
        BattleSceneLoader loader =
            titleSystem.AddComponent<BattleSceneLoader>();

        SerializedObject selectionSerialized = new(selection);
        // 이 씬에는 스폰할 플레이어가 없다. 고른 값은 RunSetup 을 타고 전투 씬으로
        // 간다.
        selectionSerialized.FindProperty("characterHost").objectReferenceValue =
            null;
        selectionSerialized.FindProperty("roster").objectReferenceValue = roster;
        selectionSerialized.FindProperty("showOnStart").boolValue = true;
        selectionSerialized.FindProperty("showTitleScreen").boolValue = true;
        // 멈출 게임이 없다. 0 으로 두면 배경 로드 중 애니메이션만 얼어붙는다.
        selectionSerialized.FindProperty("pauseWhileOpen").boolValue = false;
        selectionSerialized.ApplyModifiedPropertiesWithoutUndo();

        loader.EditorAssign(selection, BattleSceneName);
        EditorUtility.SetDirty(selection);
        EditorUtility.SetDirty(loader);
    }

    /// <summary>
    /// 스카이박스와 안개를 끈다. 그릴 것이 없는데 기본 절차적 스카이박스를 달아 두면
    /// 첫 씬이 그 셰이더와 머티리얼을 올리는 값을 낸다.
    /// </summary>
    static void ApplyRenderSettings()
    {
        RenderSettings.skybox = null;
        RenderSettings.sun = null;
        RenderSettings.fog = false;
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.08f, 0.08f, 0.1f, 1f);
    }

    /// <summary>
    /// 타이틀 0 번 · 전투 1 번. 그 밖의 씬은 목록에 남기되 <b>끈다</b> — 개발·테스트
    /// 씬은 런타임에 로드되지 않으면서 빌드 크기(= 다운로드 시간)만 키운다.
    /// </summary>
    static void ConfigureBuildSettings()
    {
        List<EditorBuildSettingsScene> ordered = new()
        {
            new EditorBuildSettingsScene(ScenePath, true),
            new EditorBuildSettingsScene(BattleScenePath, true),
        };

        EditorBuildSettingsScene[] existing = EditorBuildSettings.scenes;
        for (int index = 0; index < existing.Length; index++)
        {
            string path = existing[index].path;
            if (path == ScenePath || path == BattleScenePath)
                continue;

            ordered.Add(new EditorBuildSettingsScene(path, false));
        }

        EditorBuildSettings.scenes = ordered.ToArray();
    }

    static void Validate(Scene scene)
    {
        CharacterSelectionScreen selection =
            Object.FindFirstObjectByType<CharacterSelectionScreen>(
                FindObjectsInactive.Include);
        BattleSceneLoader loader =
            Object.FindFirstObjectByType<BattleSceneLoader>(
                FindObjectsInactive.Include);
        TitleScreen title =
            Object.FindFirstObjectByType<TitleScreen>(
                FindObjectsInactive.Include);
        Camera camera = Object.FindFirstObjectByType<Camera>();

        if (!scene.IsValid() ||
            selection == null ||
            loader == null ||
            title == null ||
            camera == null)
        {
            throw new System.InvalidOperationException(
                "Title scene setup validation failed.");
        }

        // 카드를 그릴 목록이 비면 타이틀에 "캐릭터 목록이 설정되지 않았습니다" 만 뜬다.
        // 참조가 조용히 null 로 저장되는 사고가 실제로 있었으므로 여기서 잡는다.
        SerializedObject selectionSerialized = new(selection);
        if (selectionSerialized.FindProperty("roster").objectReferenceValue ==
            null)
        {
            throw new System.InvalidOperationException(
                "Title scene selection screen has no CharacterRoster.");
        }

        EditorBuildSettingsScene[] scenes = EditorBuildSettings.scenes;
        if (scenes.Length < 2 ||
            scenes[0].path != ScenePath ||
            !scenes[0].enabled ||
            scenes[1].path != BattleScenePath ||
            !scenes[1].enabled)
        {
            throw new System.InvalidOperationException(
                "Build settings do not start with the title and battle scenes.");
        }

        // 이 씬이 캐릭터 프리팹을 끌고 들어오면 분리한 의미가 없다. 자동으로 잡는다.
        string[] dependencies = AssetDatabase.GetDependencies(ScenePath, true);
        long bytes = 0;
        for (int index = 0; index < dependencies.Length; index++)
        {
            FileInfo info = new(dependencies[index]);
            if (info.Exists)
                bytes += info.Length;
        }

        Debug.Log(
            $"[TitleSceneSetup] 씬 의존성 {dependencies.Length}개 / " +
            $"{bytes / 1048576} MB. (전에는 로스터 하나가 338개 / 690 MB 였다)");
    }
}
