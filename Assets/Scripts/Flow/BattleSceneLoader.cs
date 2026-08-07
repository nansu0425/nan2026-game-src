using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 타이틀 씬에 살면서 <b>전투 씬을 미리 로드</b>하고, 캐릭터가 정해지면 그리로 넘긴다.
///
/// <para><b>왜 이게 있는가</b> — 예전에는 게임 전체가 전투 씬 하나였고, 브라우저에서
/// 링크를 누른 사람은 지형·프롭·적·캐릭터가 전부 올라올 때까지 아무것도 못 보고
/// 기다렸다(실측: 다운로드 뒤 CPU 구간 약 10~12초). 그 구간을 <b>없앨 수는 없지만</b>
/// 사람이 타이틀을 읽고 캐릭터를 고르는 시간 뒤로 숨길 수는 있다. 이 클래스가 그
/// 겹치기를 담당한다.</para>
///
/// <para><b>기다리는 것이 둘이다.</b> 씬 로드만 기다리면 안 된다 — 셰이더 warm-up 이
/// 남은 채로 전투에 들어가면 스킬을 처음 쓰는 순간 컴파일·링크가 일어나 프레임이 끊긴다.
/// 셰이더도 <b>씬 리소스</b>다.</para>
///
/// <para><b>그래서 warm-up 을 여기서 직접 돌린다.</b> 예전에는 Graphics Settings 의
/// Preloaded Shaders 가 <b>첫 씬을 보여주기 전에</b> variant 143개를 전부 데웠다 — 씬을
/// 아무리 갈라도 그 시간은 첫 로딩에 그대로 남는다. 지금은 <c>Preload time limit per
/// frame</c> 을 켜서 그 자동 warm-up 을 첫 씬 뒤로 미루고, 이 클래스가
/// <see cref="ShaderVariantCollection.WarmUpProgressively"/> 로 프레임당 몇 개씩 데운다.
/// 자동 preload 에 맡기지 않는 이유는 <b>진행을 읽을 수 없기 때문</b>이다 — 언제 끝나는지
/// 모르면 "준비됐으면 바로 전투로" 를 판단할 수 없다.</para>
///
/// <para><b>컬렉션은 Preloaded Shaders 목록에 그대로 둔다.</b> 그 목록에 있는 것이 빌드
/// 시점 stripping 에서 variant 를 지켜 주기 때문이다 — 빼면 데울 대상 자체가 빌드에서
/// 사라진다. 다만 <b>직렬화 참조로 들지는 않는다</b>: 들면 셰이더 89개가 타이틀 씬의
/// 의존성이 되어 방금 뒤로 미룬 비용이 그대로 첫 로딩으로 돌아온다. 대신 이미 메모리에
/// 올라와 있는 것을 <b>이름으로</b> 찾는다.</para>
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

    [Header("Scene")]
    [SerializeField] string battleSceneName = "BattleSceneNanSu";

    [Header("Sources")]
    [SerializeField] CharacterSelectionScreen characterSelection;

    [Header("Background load")]
    [Tooltip("타이틀을 보는 동안의 로드 우선순위. 낮을수록 타이틀이 매끄럽다")]
    [SerializeField] ThreadPriority idlePriority = ThreadPriority.Low;
    [Tooltip("캐릭터를 고른 뒤의 로드 우선순위. 이제 사람이 기다리고 있다")]
    [SerializeField] ThreadPriority committedPriority = ThreadPriority.High;

    [Header("Shader warm-up")]
    [Tooltip("셰이더 warm-up 이 끝날 때까지 전투 진입을 미룬다")]
    [SerializeField] bool waitForShaderWarmup = true;
    [Tooltip("Graphics Settings 의 Preloaded Shaders 에 등록된 컬렉션 이름")]
    [SerializeField] string shaderVariantCollectionName = "BattleShaderVariants";
    [Tooltip("타이틀을 보는 동안 한 프레임에 데울 variant 수")]
    [SerializeField, Min(1)] int idleWarmupBatch = 2;
    [Tooltip("캐릭터를 고른 뒤 한 프레임에 데울 variant 수")]
    [SerializeField, Min(1)] int committedWarmupBatch = 16;
    [Tooltip("컬렉션을 이 시간 안에 못 찾으면 데울 것이 없다고 보고 넘어간다")]
    [SerializeField, Min(0.5f)] float shaderLookupGraceSeconds = 5f;
    [Tooltip("warm-up 을 기다리다 이 시간을 넘기면 포기하고 진입한다. 게임이 멈추는 것보다 낫다")]
    [SerializeField, Min(1f)] float shaderWarmupTimeoutSeconds = 30f;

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

    /// <summary>지금 전투로 넘어가면 로딩 화면 없이 바로 들어가는가.</summary>
    public bool IsReady => IsSceneLoaded && AreShadersReady;

    /// <summary>0~1. 씬 로드와 셰이더 warm-up 을 반씩 섞은 값이다.</summary>
    public float Progress => 0.5f * SceneProgress + 0.5f * ShaderProgress;

    public bool HasCommitted => committed;

    float SceneProgress =>
        loadOperation == null
            ? 0f
            : Mathf.Clamp01(loadOperation.progress / LoadedProgress);

    float ShaderProgress
    {
        get
        {
            if (!waitForShaderWarmup || shadersWarmedUp)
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

        StartCoroutine(LoadRoutine());
    }

    void OnDestroy()
    {
        if (characterSelection != null)
            characterSelection.CharacterChosen -= OnCharacterChosen;
    }

    /// <summary>
    /// 캐릭터가 정해졌다 — 전투로 넘어간다. 준비가 끝나 있으면 기다리지 않고
    /// 곧바로, 아니면 남은 진행을 보여 주며 끝나는 대로.
    ///
    /// <para><b>덮개는 두 경우 모두 올린다.</b> "기다리지 않는다"와 "아무것도 안
    /// 덮는다"는 다르다 — 씬 활성화 자체가 한 프레임을 통째로 잡아먹으므로, 덮지
    /// 않으면 그동안 빈 타이틀 씬(= 검은 화면)이 화면에 남는다.</para>
    /// </summary>
    public void BeginTransition()
    {
        committed = true;
    }

    void OnCharacterChosen(PlayerCharacterId id)
    {
        BeginTransition();
    }

    IEnumerator LoadRoutine()
    {
        priorityBeforeLoad = Application.backgroundLoadingPriority;
        Application.backgroundLoadingPriority = idlePriority;

        loadOperation = SceneManager.LoadSceneAsync(
            battleSceneName,
            LoadSceneMode.Single);
        if (loadOperation == null)
        {
            Debug.LogError(
                $"[BattleSceneLoader] '{battleSceneName}' 을 로드할 수 없습니다. " +
                "Build Settings 의 Scenes In Build 를 확인하세요.",
                this);
            yield break;
        }

        // 여기가 이 클래스의 요점이다. 이 값을 false 로 두는 동안 전투 씬은
        // 0.9 까지 올라온 채 대기하고, 타이틀은 계속 사람 손에 남는다.
        loadOperation.allowSceneActivation = false;

        shaderLookupDeadline =
            Time.realtimeSinceStartup + shaderLookupGraceSeconds;

        while (!committed)
        {
            PumpShaderWarmup(idleWarmupBatch);
            yield return null;
        }

        Application.backgroundLoadingPriority = committedPriority;

        float waitStartedAt = Time.realtimeSinceStartup;
        bool warnedAboutTimeout = false;

        // 준비가 끝나 있어도 덮개를 먼저 올린다.
        //
        // 카드를 고르는 순간 선택 화면이 Hide() 되고 타이틀은 이미 숨겨져 있어서,
        // 이 씬에는 그릴 것이 하나도 남지 않는다 — 카메라의 clear color(거의 검정)
        // 뿐이다. 그런데 씬 활성화는 한 프레임을 통째로 잡아먹으므로(실측 약 1초,
        // 오브젝트 생성 + Awake/OnEnable), 그 검은 프레임이 그동안 화면에 붙들린다.
        // 활성화 비용은 배경 로드로 못 미는 몫이라 없앨 수 없고(progress 가 0.9 에서
        // 멈추는 것이 그 경계다), 그렇다면 최소한 덮여 있어야 한다.
        ShowOverlay();
        UpdateOverlay();

        // 한 프레임을 그냥 흘려보낸다. ShowOverlay 를 부른 프레임이 실제로 그려진
        // 뒤에야 활성화를 넘길 수 있다 — 같은 프레임에 넘기면 덮개가 화면에
        // 나타나기 전에 블로킹이 시작돼 검은 화면이 그대로 남는다.
        yield return null;

        while (true)
        {
            PumpShaderWarmup(committedWarmupBatch);

            bool shadersReady = AreShadersReady;
            if (!shadersReady &&
                Time.realtimeSinceStartup - waitStartedAt >=
                    shaderWarmupTimeoutSeconds)
            {
                if (!warnedAboutTimeout)
                {
                    warnedAboutTimeout = true;
                    Debug.LogWarning(
                        "[BattleSceneLoader] 셰이더 warm-up 을 " +
                        $"{shaderWarmupTimeoutSeconds:F0}초 동안 기다렸지만 " +
                        "끝나지 않아 그대로 진입합니다. 전투 초반에 프레임이 " +
                        "끊길 수 있습니다.",
                        this);
                }

                shadersReady = true;
            }

            if (IsSceneLoaded && shadersReady)
                break;

            UpdateOverlay();
            yield return null;
        }

        UpdateOverlay();
        Application.backgroundLoadingPriority = priorityBeforeLoad;
        loadOperation.allowSceneActivation = true;
    }

    /// <summary>
    /// 셰이더 variant 를 <b>직접</b> 데운다.
    ///
    /// <para>Unity 의 Preloaded Shaders 자동 warm-up 에 맡기지 않는 이유는 그 진행을
    /// 읽을 방법이 없어서다 — 언제 끝나는지 모르면 "준비되면 바로 전투로" 를 판단할
    /// 수 없다. <see cref="ShaderVariantCollection.WarmUpProgressively"/> 로 프레임당
    /// 몇 개씩 데우면 진행도 알고 프레임도 안 잡아먹는다. 이미 데워진 컬렉션에
    /// 불러도 곧바로 true 가 나오므로 자동 preload 와 겹쳐도 헛일이 되지 않는다.</para>
    /// </summary>
    void PumpShaderWarmup(int batch)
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
                    "찾지 못해 셰이더 warm-up 을 건너뜁니다. Graphics Settings 의 " +
                    "Preloaded Shaders 를 확인하세요.",
                    this);
            }

            return;
        }

        if (shaderVariants.isWarmedUp ||
            shaderVariants.WarmUpProgressively(batch))
        {
            shadersWarmedUp = true;
        }
    }

    /// <summary>
    /// Preloaded Shaders 가 올려 둔 컬렉션을 <b>이름으로</b> 찾는다.
    ///
    /// <para>직렬화 참조로 들지 않는 이유는 그 순간 89개 셰이더가 타이틀 씬의
    /// 의존성이 되어 첫 로딩으로 돌아오기 때문이다. 그렇다고 "가장 큰 컬렉션"
    /// 같은 어림으로 고르면 안 된다 — 런타임에는 URP 내부 컬렉션도 함께 올라와
    /// 있어서(실측 3개, 402·175·143 variants) 엉뚱한 것을 잡는다.</para>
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
