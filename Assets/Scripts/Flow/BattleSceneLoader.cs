using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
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
///
/// <para><b>다 됐다고 곧바로 넘기지 않는다.</b> 준비가 끝나면 "전투 시작"을 띄우고
/// 사람이 누를 때까지 기다린다(<see cref="waitForPlayerToEnter"/>). 30초를 기다린
/// 사람이 자리를 비웠다가 이미 시작된 전투로 돌아오는 일을 막고, 시작 시점을 사람이
/// 쥐게 한다.</para>
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-700)]
public sealed class BattleSceneLoader : MonoBehaviour
{
    const int ReferenceWidth = 1920;
    const int ReferenceHeight = 1080;

    // 로딩 화면이 빌려 쓰는 타이틀 자산. 전부 타이틀이 이미 올려 둔 것들이라
    // 이름으로 집기만 하면 되고, 직렬화 참조로 들지 않는다(아래 BuildBackdrop 주석).
    const string BackdropTextureResource =
        "UI/TitleScreen/Animated/title-background-clean";
    const string BackdropSpriteResource =
        "UI/TitleScreen/title-background-fallen-citadel";
    const string StartButtonFrameResource =
        "UI/TitleScreen/title-start-button-frame";

    // 배경 일러스트의 원본 비율과 타이틀이 주는 기본 줌. 같은 값이어야 타이틀에서
    // 로딩 화면으로 넘어갈 때 잘려 나가는 범위가 같아 그림이 튀지 않는다.
    const float BackdropWidth = 1672f;
    const float BackdropHeight = 941f;
    const float BackdropZoom = 1.032f;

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

    [Header("Enter battle")]
    [Tooltip("준비가 끝나도 사람이 시작을 누를 때까지 기다린다. 끄면 준비되는 즉시 진입한다")]
    [SerializeField] bool waitForPlayerToEnter = true;

    AsyncOperation loadOperation;
    ShaderVariantCollection shaderVariants;
    ThreadPriority priorityBeforeLoad;
    float nextShaderLookupAt;
    float shaderLookupDeadline;
    bool shadersWarmedUp;
    bool committed;
    bool readyToEnter;
    bool enterRequested;

    GameObject overlayRoot;
    GameObject progressGroup;
    GameObject enterPrompt;
    Button enterButton;
    RectTransform progressFill;
    Text percentText;
    Text statusText;
    Font uiFont;

    /// <summary>전투 씬 에셋이 다 올라왔는가(활성화 전).</summary>
    public bool IsSceneLoaded =>
        loadOperation != null && loadOperation.progress >= LoadedProgress;

    /// <summary>셰이더 warm-up 이 끝났는가. 기다리지 않기로 했으면 항상 true.</summary>
    public bool AreShadersReady => !waitForShaderWarmup || shadersWarmedUp;

    /// <summary>준비를 마치고 사람이 시작을 누르기를 기다리는 중인가.</summary>
    public bool IsWaitingForPlayer => readyToEnter && !enterRequested;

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

        if (waitForPlayerToEnter)
        {
            ShowEnterPrompt();

            // 프롬프트가 한 프레임이라도 그려진 뒤부터 입력을 본다. warm-up 프레임은
            // 수백 ms 씩 걸려서, 기다리다 지쳐 눌린 클릭이 게이트가 열리는 프레임에
            // 몰려 들어오면 "준비 완료"를 보지도 못한 채 전투가 시작된다.
            yield return null;

            while (!enterRequested)
            {
                if (PollEnterInput())
                    enterRequested = true;

                yield return null;
            }
        }

        // 활성화(오브젝트 생성 + Awake/OnEnable)는 나눌 수 없는 한 덩어리라
        // (실측 ~1초) 화면이 그동안 마지막 프레임에 붙들린다 — 덮개가 그 프레임이다.
        loadOperation.allowSceneActivation = true;
    }

    /// <summary>
    /// 사람이 시작을 눌렀다. 버튼·키보드·클릭·패드가 모두 여기로 모인다.
    /// </summary>
    public void RequestEnter()
    {
        if (readyToEnter)
            enterRequested = true;
    }

    /// <summary>
    /// 시작 입력을 <b>직접</b> 읽는다.
    ///
    /// <para>버튼 하나로 끝내지 않는 이유는 30초를 기다린 사람이 화면 아무 데나 누를
    /// 것이기 때문이다. 그렇다고 <c>anyKey</c> 로 열면 타이틀이 안내하는 F11(전체
    /// 화면)이 곧바로 전투를 시작시킨다 — 그래서 받는 키를 적어 둔다.</para>
    /// </summary>
    static bool PollEnterInput()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null &&
            (keyboard.enterKey.wasPressedThisFrame ||
             keyboard.numpadEnterKey.wasPressedThisFrame ||
             keyboard.spaceKey.wasPressedThisFrame))
        {
            return true;
        }

        Mouse mouse = Mouse.current;
        if (mouse != null && mouse.leftButton.wasPressedThisFrame)
            return true;

        Touchscreen touchscreen = Touchscreen.current;
        if (touchscreen != null &&
            touchscreen.primaryTouch.press.wasPressedThisFrame)
        {
            return true;
        }

        Gamepad gamepad = Gamepad.current;
        if (gamepad != null &&
            (gamepad.buttonSouth.wasPressedThisFrame ||
             gamepad.startButton.wasPressedThisFrame))
        {
            return true;
        }

        return false;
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

    /// <summary>
    /// 진행바를 걷고 시작 버튼을 내놓는다. 진행률은 이제 알려 줄 것이 없고, 남은 것은
    /// 사람의 결정뿐이라 화면에서도 그것 하나만 남긴다.
    /// </summary>
    void ShowEnterPrompt()
    {
        readyToEnter = true;
        progressGroup?.SetActive(false);
        enterPrompt?.SetActive(true);

        if (enterButton != null && EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(enterButton.gameObject);

        UpdateOverlay();
    }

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

        if (readyToEnter)
            statusText.text = "준비 완료";
        else if (!IsSceneLoaded)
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

        // 배경이 실패해도 뒤가 비치지 않도록 불투명한 바닥을 먼저 깐다. 일러스트와
        // 그늘은 이 위에 얹힌다.
        overlayRoot = CreateImage(
            "LoadingRoot",
            canvasObject.transform,
            new Color(0.004f, 0.006f, 0.009f, 1f)).gameObject;
        Stretch(overlayRoot.GetComponent<RectTransform>());

        BuildBackdrop(overlayRoot.transform);

        Text heading = CreateText(
            "Heading",
            overlayRoot.transform,
            "전장으로 향하는 중",
            44,
            FontStyle.Bold,
            new Color(0.92f, 0.84f, 0.68f),
            new Vector2(0f, 90f),
            new Vector2(900f, 70f));
        AddShadow(heading, new Vector2(2f, -2f));

        statusText = CreateText(
            "Status",
            overlayRoot.transform,
            "전장을 불러오는 중",
            22,
            FontStyle.Normal,
            new Color(0.76f, 0.72f, 0.66f),
            new Vector2(0f, 30f),
            new Vector2(900f, 40f));
        AddShadow(statusText);

        progressGroup = CreateGroup("Progress", overlayRoot.transform);

        GameObject track = CreateImage(
            "ProgressTrack",
            progressGroup.transform,
            new Color(0.09f, 0.08f, 0.07f, 0.92f)).gameObject;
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
            progressGroup.transform,
            "0%",
            20,
            FontStyle.Bold,
            new Color(0.66f, 0.63f, 0.6f),
            new Vector2(0f, -80f),
            new Vector2(300f, 34f));
        AddShadow(percentText);

        enterPrompt = CreateGroup("EnterPrompt", overlayRoot.transform);
        BuildEnterPrompt(enterPrompt.transform);
        enterPrompt.SetActive(false);
    }

    /// <summary>
    /// 타이틀이 이미 올려 둔 배경 일러스트를 그대로 깔고 그 위를 어둡게 덮는다.
    ///
    /// <para><b>새로 로드하는 것이 아니다.</b> <see cref="TitleScreen"/> 이 같은 경로를
    /// <c>Resources.Load</c> 로 이미 올려 뒀으므로 여기서 부르면 캐시된 같은 텍스처가
    /// 돌아온다 — 빌드도 첫 로딩도 늘지 않는다. <b>직렬화 참조로 들면 안 된다</b>:
    /// 그 순간 이 그림이 타이틀 씬의 의존성이 되어 첫 화면까지의 시간에 얹힌다
    /// (<c>WEB_BUILD.md</c> "첫 화면까지의 시간").</para>
    ///
    /// <para>그늘을 덮는 것은 이 화면의 글자가 일러스트의 밝은 부분 위에 놓이기
    /// 때문이다. 그림자만으로는 성벽 하늘 쪽에서 진행바가 묻힌다.</para>
    /// </summary>
    void BuildBackdrop(Transform parent)
    {
        Texture2D texture = Resources.Load<Texture2D>(BackdropTextureResource);
        Sprite sprite = texture != null
            ? null
            : Resources.Load<Sprite>(BackdropSpriteResource);
        if (texture == null && sprite == null)
        {
            Debug.LogWarning(
                "[BattleSceneLoader] 타이틀 배경을 찾지 못해 로딩 화면을 단색으로 " +
                $"둡니다. '{BackdropTextureResource}' 를 확인하세요.",
                this);
            return;
        }

        GameObject backdrop = new(
            "Backdrop",
            typeof(RectTransform),
            typeof(AspectRatioFitter));
        backdrop.transform.SetParent(parent, false);

        RectTransform backdropRect = backdrop.GetComponent<RectTransform>();
        Place(
            backdropRect,
            Vector2.zero,
            new Vector2(BackdropWidth, BackdropHeight));
        backdropRect.localScale =
            new Vector3(BackdropZoom, BackdropZoom, 1f);

        AspectRatioFitter fitter = backdrop.GetComponent<AspectRatioFitter>();
        fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        fitter.aspectRatio = texture != null
            ? BackdropWidth / BackdropHeight
            : 16f / 9f;

        if (texture != null)
        {
            GameObject illustration = new(
                "Illustration",
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(RawImage));
            illustration.transform.SetParent(backdrop.transform, false);

            RawImage rawImage = illustration.GetComponent<RawImage>();
            rawImage.texture = texture;
            rawImage.raycastTarget = false;
            Stretch(rawImage.rectTransform);
        }
        else
        {
            Image image = CreateImage(
                "Illustration", backdrop.transform, Color.white);
            image.sprite = sprite;
            image.preserveAspect = false;
            Stretch(image.rectTransform);
        }

        // 0.45. 0.72 까지 덮어도 글자는 읽히지만 그림이 통째로 죽어 "타이틀 배경을
        // 쓴다"는 말이 무색해진다(play mode A/B). 글자가 놓이는 성문 언저리는 원래
        // 어두워서 이 정도로 충분하다.
        GameObject scrim = CreateImage(
            "Scrim",
            parent,
            new Color(0.006f, 0.008f, 0.012f, 0.45f)).gameObject;
        Stretch(scrim.GetComponent<RectTransform>());
    }

    /// <summary>
    /// 시작 버튼과 안내. 타이틀의 "게임 시작"과 같은 프레임·호버를 쓴다 — 같은 몸짓을
    /// 두 번째로 하는 것이므로 다르게 생길 이유가 없다.
    /// </summary>
    void BuildEnterPrompt(Transform parent)
    {
        Sprite frameSprite = Resources.Load<Sprite>(StartButtonFrameResource);
        Image frame = CreateImage(
            "EnterButton",
            parent,
            frameSprite != null
                ? Color.white
                : new Color(0.16f, 0.13f, 0.09f, 0.96f));
        frame.sprite = frameSprite;
        frame.preserveAspect = false;
        frame.raycastTarget = true;
        Place(
            frame.rectTransform,
            new Vector2(0f, -80f),
            new Vector2(460f, 141f));

        GameObject buttonObject = frame.gameObject;
        enterButton = buttonObject.AddComponent<Button>();
        enterButton.targetGraphic = frame;
        ColorBlock colors = enterButton.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = Color.white;
        colors.selectedColor = Color.white;
        colors.pressedColor = new Color(0.74f, 0.68f, 0.58f, 1f);
        colors.fadeDuration = 0.12f;
        enterButton.colors = colors;
        enterButton.onClick.AddListener(RequestEnter);

        Image hoverGlow = CreateImage(
            "HoverGlow",
            buttonObject.transform,
            new Color(1f, 0.62f, 0.18f, 0f));
        hoverGlow.sprite = frameSprite;
        hoverGlow.preserveAspect = false;
        Stretch(hoverGlow.rectTransform);

        Text label = CreateText(
            "Label",
            buttonObject.transform,
            "전투 시작",
            26,
            FontStyle.Bold,
            new Color(0.94f, 0.87f, 0.72f),
            Vector2.zero,
            Vector2.zero);
        Stretch(label.rectTransform);
        AddShadow(label);

        TitleStartButtonHover hover =
            buttonObject.AddComponent<TitleStartButtonHover>();
        hover.Configure(frame, hoverGlow, label);

        Text hint = CreateText(
            "EnterHint",
            parent,
            "Enter 또는 클릭",
            16,
            FontStyle.Normal,
            new Color(0.62f, 0.6f, 0.58f),
            new Vector2(0f, -178f),
            new Vector2(360f, 30f));
        AddShadow(hint);
    }

    static GameObject CreateGroup(string name, Transform parent)
    {
        GameObject group = new(name, typeof(RectTransform));
        group.transform.SetParent(parent, false);
        Stretch(group.GetComponent<RectTransform>());
        return group;
    }

    static void AddShadow(Graphic graphic, Vector2 distance = default)
    {
        Shadow shadow = graphic.gameObject.AddComponent<Shadow>();
        shadow.effectColor = new Color(0f, 0f, 0f, 0.9f);
        shadow.effectDistance = distance == default
            ? new Vector2(1f, -1f)
            : distance;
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
