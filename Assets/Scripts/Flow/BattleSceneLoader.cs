using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 타이틀 씬에 살면서, 캐릭터가 확정되면 <b>로딩 화면을 덮고 전투 씬을 그때 로드</b>한 뒤
/// 셰이더까지 데워서 넘긴다.
///
/// <para><b>왜 "미리"가 아니라 "그때"인가</b> — WebGL 은 스레드가 없어서
/// (<c>WEB_BUILD.md</c> "WebGL 은 스레드가 없다") 배경 로드·셰이더 warm-up 이 전부 타이틀과
/// 같은 메인 스레드를 쪼개 쓴다. 실측(2026-08-08, cold)으로 셰이더 warm-up 은 GPU 캐시가
/// 비어 있으면 <b>약 33초</b>짜리 작업이라, 타이틀 뒤에 숨기면 그 시간 내내 타이틀이
/// 얼어붙거나(자동 preload 는 한 덩어리로 돈다) 뚝뚝 끊긴다. 사람이 "기다리는 중"임을 아는
/// 로딩 화면 뒤로 옮기는 것이 이 클래스의 역할이다.</para>
///
/// <para><b>기다리는 것이 둘이다.</b> 씬 로드만 기다리면 안 된다 — 셰이더 warm-up 이 남은
/// 채 전투에 들어가면 스킬을 처음 쓰는 순간 컴파일·링크가 일어나 프레임이 끊긴다. 실측으로
/// 씬 로드(0.9까지)는 ~1초, warm-up 이 나머지 전부다. 진행률은 그 비중대로 섞는다.</para>
///
/// <para><b>컬렉션은 전투 씬이 싣고 온다.</b> <c>BattleShaderVariants</c> 는 Graphics
/// Settings 의 Preloaded Shaders 목록에 <b>없다</b> — 목록에 있으면 Unity 가 첫 씬 언저리에서
/// 한 덩어리(cold 33초)로 데워 버린다. 대신 <see cref="BattleSceneBootstrap"/> 의 직렬화
/// 참조가 SVC 를 빌드에 싣고(variant stripping 방지까지 겸한다, WEB_BUILD.md 실측 ③) 전투
/// 씬 로드와 함께 메모리로 올린다. 이 로더는 씬이 0.9 에서 대기하는 동안 그것을 <b>이름으로</b>
/// 찾아 <see cref="ShaderVariantCollection.WarmUpProgressively"/> 로 나눠 데운 뒤 활성화를
/// 넘긴다 — 활성화 후 bootstrap 이 보는 것은 이미 데워진 같은 오브젝트다(실측 확인).</para>
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-700)]
public sealed class BattleSceneLoader : MonoBehaviour
{
    const int ReferenceWidth = 1920;
    const int ReferenceHeight = 1080;

    /// <summary>
    /// <see cref="AsyncOperation.progress"/> 는 활성화를 막아 두면 여기서 멈춘다.
    /// 0.9 = "에셋은 다 올라왔고 활성화만 남았다".
    /// </summary>
    const float LoadedProgress = 0.9f;

    // 실측(cold): 씬 로드(0.9까지) ~1초, 셰이더 warm-up ~33초. 진행률 비중을 그에 맞춘다.
    const float SceneProgressWeight = 0.15f;

    [Header("Scene")]
    [SerializeField] string battleSceneName = "BattleSceneNanSu";

    [Header("Sources")]
    [SerializeField] CharacterSelectionScreen characterSelection;

    [Header("Load")]
    [Tooltip("로딩 화면이 덮여 있는 동안의 로드 우선순위. 사람이 기다리고 있으므로 높게 간다")]
    [SerializeField] ThreadPriority loadPriority = ThreadPriority.High;

    [Header("Shader warm-up")]
    [Tooltip("셰이더 warm-up 이 끝날 때까지 전투 진입을 미룬다")]
    [SerializeField] bool waitForShaderWarmup = true;
    [Tooltip("전투 씬이 직렬화 참조로 싣고 오는 컬렉션의 이름")]
    [SerializeField] string shaderVariantCollectionName = "BattleShaderVariants";
    [Tooltip("한 프레임에 데울 variant 수. cold 에서는 variant 하나가 수백 ms 씩도 걸리므로 작게 둬야 진행률이 움직인다")]
    [SerializeField, Min(1)] int warmupBatch = 4;
    [Tooltip("씬이 0.9 에 닿은 뒤 컬렉션을 이 시간 안에 못 찾으면 데울 것이 없다고 보고 넘어간다. 실측으로는 0.9 후 0.5초 안에 나타난다")]
    [SerializeField, Min(0.5f)] float shaderLookupGraceSeconds = 5f;
    [Tooltip("warm-up 을 기다리다 이 시간을 넘기면 포기하고 진입한다. cold 실측이 ~33초이므로 정상 경로보다 훨씬 크게 둔다")]
    [SerializeField, Min(1f)] float shaderWarmupTimeoutSeconds = 90f;

    AsyncOperation loadOperation;
    ShaderVariantCollection shaderVariants;
    ThreadPriority priorityBeforeLoad;
    float nextShaderLookupAt;
    float shaderLookupDeadline;
    bool shadersWarmedUp;
    bool committed;

    GameObject overlayRoot;
    RectTransform progressFill;
    Text percentText;
    Text statusText;
    Font uiFont;

    /// <summary>전투 씬 에셋이 다 올라왔는가(활성화 전).</summary>
    public bool IsSceneLoaded =>
        loadOperation != null && loadOperation.progress >= LoadedProgress;

    /// <summary>셰이더 warm-up 이 끝났는가. 기다리지 않기로 했으면 항상 true.</summary>
    public bool AreShadersReady => !waitForShaderWarmup || shadersWarmedUp;

    /// <summary>0~1. 씬 로드와 셰이더 warm-up 을 실측 비중으로 섞은 값이다.</summary>
    public float Progress =>
        waitForShaderWarmup
            ? SceneProgressWeight * SceneProgress +
              (1f - SceneProgressWeight) * ShaderProgress
            : SceneProgress;

    float SceneProgress =>
        loadOperation == null
            ? 0f
            : Mathf.Clamp01(loadOperation.progress / LoadedProgress);

    float ShaderProgress
    {
        get
        {
            if (shadersWarmedUp)
                return 1f;
            if (shaderVariants == null || shaderVariants.variantCount <= 0)
                return 0f;
            return Mathf.Clamp01(
                (float)shaderVariants.warmedUpVariantCount /
                shaderVariants.variantCount);
        }
    }

    void Awake()
    {
        uiFont = RuntimeUiFont.Get();
        BuildOverlay();
        HideOverlay();
    }

    void Start()
    {
        if (characterSelection == null)
            characterSelection = FindFirstObjectByType<CharacterSelectionScreen>(
                FindObjectsInactive.Include);

        if (characterSelection != null)
            characterSelection.CharacterChosen += OnCharacterChosen;

        StartCoroutine(TransitionRoutine());
    }

    void OnDestroy()
    {
        if (characterSelection != null)
            characterSelection.CharacterChosen -= OnCharacterChosen;
    }

    /// <summary>
    /// 캐릭터가 정해졌다 — 로딩 화면을 덮고 전투 준비를 시작한다.
    ///
    /// <para>덮개를 <b>여기서 바로</b> 올린다. 카드를 고르는 순간 선택 화면이
    /// <c>Hide()</c> 되고 타이틀은 이미 숨겨져 있어서, 이 씬에는 카메라 clear
    /// color(거의 검정)밖에 남지 않는다 — 한 프레임이라도 늦으면 그 검정이
    /// 화면에 비친다.</para>
    /// </summary>
    public void BeginTransition()
    {
        if (committed)
            return;

        committed = true;
        ShowOverlay();
        UpdateOverlay();
    }

    void OnCharacterChosen(PlayerCharacterId id)
    {
        BeginTransition();
    }

    IEnumerator TransitionRoutine()
    {
        while (!committed)
            yield return null;

        // 덮개가 실제로 그려진 뒤에 무거운 일을 시작한다. 같은 프레임에 시작하면
        // 로드 첫 덩어리가 덮개보다 먼저 와 검은 화면이 남는다.
        yield return null;

        priorityBeforeLoad = Application.backgroundLoadingPriority;
        Application.backgroundLoadingPriority = loadPriority;

        loadOperation = SceneManager.LoadSceneAsync(
            battleSceneName,
            LoadSceneMode.Single);
        if (loadOperation == null)
        {
            Debug.LogError(
                $"[BattleSceneLoader] '{battleSceneName}' 을 로드할 수 없습니다. " +
                "Build Settings 의 Scenes In Build 를 확인하세요.",
                this);
            Application.backgroundLoadingPriority = priorityBeforeLoad;
            yield break;
        }

        // 활성화는 셰이더까지 준비된 뒤에 넘긴다. 이 값이 false 인 동안 씬은
        // 0.9 까지 올라온 채 대기하고, 그 대기가 warm-up 의 작업대가 된다.
        loadOperation.allowSceneActivation = false;

        while (!IsSceneLoaded)
        {
            UpdateOverlay();
            yield return null;
        }

        // 씬 에셋이 다 올라왔다 — 직렬화 참조로 실려 온 컬렉션이 이제부터 잡힌다
        // (실측: 0.9 도달 후 0.5초 안). 여기서부터 유예를 센다.
        shaderLookupDeadline =
            Time.realtimeSinceStartup + shaderLookupGraceSeconds;

        float waitStartedAt = Time.realtimeSinceStartup;
        while (waitForShaderWarmup && !shadersWarmedUp)
        {
            PumpShaderWarmup();

            if (!shadersWarmedUp &&
                Time.realtimeSinceStartup - waitStartedAt >=
                    shaderWarmupTimeoutSeconds)
            {
                Debug.LogWarning(
                    "[BattleSceneLoader] 셰이더 warm-up 을 " +
                    $"{shaderWarmupTimeoutSeconds:F0}초 동안 기다렸지만 끝나지 " +
                    "않아 그대로 진입합니다. 남은 variant 는 bootstrap 이 전투 " +
                    "중에 마저 데웁니다.",
                    this);
                break;
            }

            UpdateOverlay();
            yield return null;
        }

        UpdateOverlay();
        Application.backgroundLoadingPriority = priorityBeforeLoad;

        // 활성화(오브젝트 생성 + Awake/OnEnable)는 나눌 수 없는 한 덩어리라
        // (실측 ~1초) 화면이 그동안 마지막 프레임에 붙들린다 — 덮개가 그 프레임이다.
        loadOperation.allowSceneActivation = true;
    }

    /// <summary>
    /// 셰이더 variant 를 <b>직접</b> 데운다. Unity 의 자동 preload 는 진행을 읽을 수
    /// 없고 한 덩어리로 돌아 화면을 세우지만(실측 ①), 이렇게 나눠 부르면 진행률을
    /// 보여 주며 데울 수 있다. 이미 데워진 컬렉션에 불러도 곧바로 true 가 나온다.
    /// </summary>
    void PumpShaderWarmup()
    {
        if (!waitForShaderWarmup || shadersWarmedUp)
            return;

        TryResolveShaderVariants();
        if (shaderVariants == null)
        {
            // 데울 컬렉션을 못 찾았다. 없는 것을 기다려 전투 진입을 막지 않는다.
            if (Time.realtimeSinceStartup >= shaderLookupDeadline)
            {
                shadersWarmedUp = true;
                Debug.LogWarning(
                    $"[BattleSceneLoader] '{shaderVariantCollectionName}' 을 " +
                    "찾지 못해 셰이더 warm-up 을 건너뜁니다. 전투 씬의 " +
                    "BattleSceneBootstrap 참조를 확인하세요.",
                    this);
            }

            return;
        }

        if (shaderVariants.isWarmedUp ||
            shaderVariants.WarmUpProgressively(warmupBatch))
        {
            shadersWarmedUp = true;
        }
    }

    /// <summary>
    /// 전투 씬이 싣고 온 컬렉션을 <b>이름으로</b> 찾는다.
    ///
    /// <para>이 씬에서 직렬화 참조로 들 수 없는 이유는 그 순간 셰이더 89개가 타이틀
    /// 씬의 의존성이 되어 첫 로딩으로 돌아오기 때문이다. 그렇다고 "가장 큰 컬렉션"
    /// 같은 어림으로 고르면 안 된다 — 런타임에는 URP 내부 컬렉션도 함께 올라와
    /// 있어 엉뚱한 것을 잡는다.</para>
    /// </summary>
    void TryResolveShaderVariants()
    {
        if (shaderVariants != null)
            return;
        if (Time.realtimeSinceStartup < nextShaderLookupAt)
            return;

        nextShaderLookupAt = Time.realtimeSinceStartup + 0.25f;

        ShaderVariantCollection[] found =
            Resources.FindObjectsOfTypeAll<ShaderVariantCollection>();
        for (int index = 0; index < found.Length; index++)
        {
            if (found[index] != null &&
                found[index].name == shaderVariantCollectionName)
            {
                shaderVariants = found[index];
                return;
            }
        }
    }

    // ---- 로딩 화면 ---------------------------------------------------------

    void ShowOverlay() => overlayRoot?.SetActive(true);

    void HideOverlay() => overlayRoot?.SetActive(false);

    void UpdateOverlay()
    {
        if (overlayRoot == null || !overlayRoot.activeSelf)
            return;

        float progress = Progress;
        if (progressFill != null)
            progressFill.anchorMax = new Vector2(Mathf.Clamp01(progress), 1f);
        if (percentText != null)
            percentText.text = $"{Mathf.RoundToInt(progress * 100f)}%";
        if (statusText == null)
            return;

        if (!IsSceneLoaded)
            statusText.text = "전장을 불러오는 중";
        else if (!AreShadersReady)
            statusText.text = "셰이더를 준비하는 중";
        else
            statusText.text = "곧 시작합니다";
    }

    void BuildOverlay()
    {
        if (overlayRoot != null)
            return;

        GameObject canvasObject = new(
            "BattleLoadingCanvas",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);
        canvasObject.AddComponent<ResponsiveCanvasText>();

        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.pixelPerfect = true;
        // 타이틀(32000)·캐릭터 선택(30000) 위에 덮는다.
        canvas.sortingOrder = 33000;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution =
            new Vector2(ReferenceWidth, ReferenceHeight);
        scaler.screenMatchMode =
            CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0f;

        overlayRoot = CreateImage(
            "LoadingRoot",
            canvasObject.transform,
            new Color(0.004f, 0.006f, 0.009f, 1f)).gameObject;
        Stretch(overlayRoot.GetComponent<RectTransform>());

        CreateText(
            "Heading",
            overlayRoot.transform,
            "전장으로 향하는 중",
            44,
            FontStyle.Bold,
            new Color(0.92f, 0.84f, 0.68f),
            new Vector2(0f, 90f),
            new Vector2(900f, 70f));

        statusText = CreateText(
            "Status",
            overlayRoot.transform,
            "전장을 불러오는 중",
            22,
            FontStyle.Normal,
            new Color(0.72f, 0.68f, 0.62f),
            new Vector2(0f, 30f),
            new Vector2(900f, 40f));

        GameObject track = CreateImage(
            "ProgressTrack",
            overlayRoot.transform,
            new Color(0.09f, 0.08f, 0.07f, 1f)).gameObject;
        Place(
            track.GetComponent<RectTransform>(),
            new Vector2(0f, -40f),
            new Vector2(720f, 10f));

        Image fill = CreateImage(
            "ProgressFill",
            track.transform,
            new Color(0.72f, 0.45f, 0.16f, 1f));
        progressFill = fill.rectTransform;
        progressFill.anchorMin = Vector2.zero;
        progressFill.anchorMax = new Vector2(0f, 1f);
        progressFill.pivot = new Vector2(0f, 0.5f);
        progressFill.offsetMin = Vector2.zero;
        progressFill.offsetMax = Vector2.zero;

        percentText = CreateText(
            "Percent",
            overlayRoot.transform,
            "0%",
            20,
            FontStyle.Bold,
            new Color(0.58f, 0.56f, 0.55f),
            new Vector2(0f, -80f),
            new Vector2(300f, 34f));
    }

    Image CreateImage(string name, Transform parent, Color color)
    {
        GameObject imageObject = new(
            name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        imageObject.transform.SetParent(parent, false);
        Image image = imageObject.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    Text CreateText(
        string name,
        Transform parent,
        string value,
        int fontSize,
        FontStyle style,
        Color color,
        Vector2 position,
        Vector2 size)
    {
        GameObject textObject = new(
            name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        textObject.transform.SetParent(parent, false);
        Text text = textObject.GetComponent<Text>();
        text.font = uiFont;
        text.text = value;
        text.fontSize = fontSize;
        text.fontStyle = style;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = color;
        text.raycastTarget = false;
        Place(text.rectTransform, position, size);
        return text;
    }

    static void Place(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = Vector2.zero;
    }

#if UNITY_EDITOR
    /// <summary>에디터 셋업 스크립트가 참조를 채워 넣는 통로.</summary>
    public void EditorAssign(
        CharacterSelectionScreen selection,
        string sceneName)
    {
        characterSelection = selection;
        battleSceneName = sceneName;
    }
#endif
}
