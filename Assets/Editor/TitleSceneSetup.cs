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
/// <para>전투 씬은 캐릭터가 확정된 뒤 <see cref="BattleSceneLoader"/> 가 로딩 화면을
/// 덮고 로드한다(셰이더 warm-up 포함). 이 씬이 떠 있는 동안에는 아무것도 미리 로드하지
/// 않는다 — WebGL 은 스레드가 없어 "뒤에서"가 곧 "타이틀을 끊어 가며"이기 때문이다.</para>
///
/// <para><b>타이틀이 쓰는 셰이더는 첫 로딩(로딩바 안)에서 데운다.</b> 이 씬의 셰이더
/// 사용면은 작다 — uGUI 의 <c>UI/Default</c>(±<c>UNITY_UI_CLIP_RECT</c>)와 타이틀 배경
/// 커스텀 셰이더 3개. <see cref="EnsureTitleShaderVariants"/> 가 그 목록을 코드로 만들어
/// Graphics Settings 의 Preloaded Shaders 에 <b>이것만</b> 넣고, preload 타이밍을
/// <c>-1</c>(첫 씬 앞)로 둔다. 전투 셰이더(<c>BattleShaderVariants</c>)는 이 목록에
/// <b>넣지 않는다</b> — 넣으면 Unity 가 첫 씬 언저리에서 한 덩어리(cold 실측 ~33초)로
/// 데워 버린다. 그 컬렉션은 전투 씬의 <c>BattleSceneBootstrap</c> 직렬화 참조가 싣는다.</para>
/// </summary>
public static class TitleSceneSetup
{
    public const string ScenePath = "Assets/Scenes/TitleSceneNanSu.unity";
    public const string BattleScenePath =
        "Assets/Scenes/BattleSceneNanSu.unity";
    const string BattleSceneName = "BattleSceneNanSu";
    const string TitleSystemName = "Title System";
    const string TitleShaderVariantsPath =
        "Assets/Settings/TitleShaderVariants.shadervariants";

    /// <summary>타이틀 씬이 실제로 그리는 셰이더들. 여기 없는 것을 타이틀에서 새로
    /// 쓰기 시작하면 첫 사용 순간 히칭이 생긴다 — 목록에 함께 올릴 것.</summary>
    static readonly (string shader, string[] keywords)[] TitleShaderVariants =
    {
        ("UI/Default", new string[0]),
        // 캐릭터 선택 카드의 RectMask2D 가 켠다.
        ("UI/Default", new[] { "UNITY_UI_CLIP_RECT" }),
        ("NAN2026/UI/Title Character Motion", new string[0]),
        ("NAN2026/UI/Title Backdrop Atmosphere", new string[0]),
        ("NAN2026/UI/Title Sorceress Lightning", new string[0]),
    };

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
        ConfigureShaderPreload();
        Validate(scene);

        Debug.Log(
            "[TitleSceneSetup] TitleSceneNanSu 를 만들고 빌드 인덱스 0 번으로 " +
            "등록했습니다. 전투 씬은 1 번이고, 개발·테스트 씬은 빌드에서 " +
            "빠졌습니다. Preloaded Shaders 는 TitleShaderVariants 하나이고 " +
            "타이밍은 첫 씬 앞(-1)입니다.");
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

    /// <summary>
    /// 타이틀 셰이더 컬렉션을 데이터에서 만들고 Preloaded Shaders 를 그것 하나로
    /// 맞춘다. 텍스트로 고친 .shadervariants 는 Unity 가 무시하므로 반드시 API
    /// (<see cref="ShaderVariantCollection.Add"/>)로 만든다.
    /// </summary>
    static void EnsureTitleShaderVariants(
        out ShaderVariantCollection collection)
    {
        collection =
            AssetDatabase.LoadAssetAtPath<ShaderVariantCollection>(
                TitleShaderVariantsPath);
        if (collection == null)
        {
            collection = new ShaderVariantCollection();
            AssetDatabase.CreateAsset(collection, TitleShaderVariantsPath);
        }

        collection.Clear();
        foreach ((string shaderName, string[] keywords) in TitleShaderVariants)
        {
            Shader shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogWarning(
                    $"[TitleSceneSetup] 셰이더 '{shaderName}' 을 찾지 못해 " +
                    "타이틀 preload 목록에서 뺐습니다.");
                continue;
            }

            try
            {
                collection.Add(new ShaderVariantCollection.ShaderVariant(
                    shader, PassType.Normal, keywords));
            }
            catch (System.ArgumentException error)
            {
                Debug.LogWarning(
                    $"[TitleSceneSetup] '{shaderName}' variant 등록 실패: " +
                    error.Message);
            }
        }

        EditorUtility.SetDirty(collection);
    }

    static void ConfigureShaderPreload()
    {
        EnsureTitleShaderVariants(
            out ShaderVariantCollection titleVariants);

        Object[] settings =
            AssetDatabase.LoadAllAssetsAtPath(
                "ProjectSettings/GraphicsSettings.asset");
        SerializedObject serialized = new(settings[0]);

        SerializedProperty preloaded =
            serialized.FindProperty("m_PreloadedShaders");
        preloaded.arraySize = 1;
        preloaded.GetArrayElementAtIndex(0).objectReferenceValue =
            titleVariants;

        // -1 = 첫 씬을 보여주기 전에 데운다(로딩바 안). 양수는 "첫 씬 뒤 한 덩어리"라
        // 타이틀이 뜨자마자 멈춘다 — 실측 ①: 이 값은 덩어리를 쪼개지 않는다.
        serialized.FindProperty("m_PreloadShadersBatchTimeLimit").intValue = -1;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.SaveAssets();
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

        // Preloaded Shaders 는 타이틀 컬렉션 하나·타이밍 -1 이어야 한다.
        // BattleShaderVariants 를 여기 되돌리면 첫 로딩이 cold ~33초 덩어리로
        // 돌아간다(stripping 방지는 목록이 아니라 전투 씬의 직렬화 참조가 한다).
        Object[] graphics = AssetDatabase.LoadAllAssetsAtPath(
            "ProjectSettings/GraphicsSettings.asset");
        SerializedObject graphicsSerialized = new(graphics[0]);
        SerializedProperty preloaded =
            graphicsSerialized.FindProperty("m_PreloadedShaders");
        Object preloadedFirst = preloaded.arraySize == 1
            ? preloaded.GetArrayElementAtIndex(0).objectReferenceValue
            : null;
        if (preloadedFirst == null ||
            preloadedFirst.name != "TitleShaderVariants" ||
            graphicsSerialized
                .FindProperty("m_PreloadShadersBatchTimeLimit").intValue != -1)
        {
            throw new System.InvalidOperationException(
                "Preloaded Shaders must contain only TitleShaderVariants " +
                "with preload batch time limit -1.");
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
