using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 보스 처치 순간 전투 화면 위에 잠시 머무는 금빛 격파 문구.
///
/// <para>결과 화면이 아니다. 게임과 입력은 계속 흐르고, 가운데 문구와 옅은 암전만
/// 겹쳐 보스전이 끝났다는 한 박자를 만든다. 시간 정지나 씬 상태에 영향받지 않도록
/// 애니메이션은 전부 unscaled time 으로 진행한다.</para>
/// </summary>
[DisallowMultipleComponent]
public sealed class BossDefeatBanner : MonoBehaviour
{
    const int ReferenceWidth = 1920;
    const int ReferenceHeight = 1080;
    const int CanvasSortingOrder = 32200;

    static readonly Color TextGold = new(0.82f, 0.71f, 0.48f, 1f);
    static readonly Color RuleGold = new(0.78f, 0.62f, 0.31f, 0.82f);

    [Header("문구")]
    [SerializeField] string message = "TYRANT FELLED";

    [Header("타이밍")]
    [Tooltip("사망 모션의 첫 프레임을 먼저 보여 주는 간격(초)")]
    [SerializeField, Min(0f)] float revealDelay = 0.18f;
    [SerializeField, Min(0.01f)] float fadeInSeconds = 0.52f;
    [SerializeField, Min(0f)] float holdSeconds = 1.55f;
    [SerializeField, Min(0.01f)] float fadeOutSeconds = 0.82f;

    Canvas bannerCanvas;
    CanvasGroup bannerGroup;
    CanvasGroup titleGroup;
    RectTransform titleRect;
    RectTransform ruleRoot;
    RectTransform sheenRect;
    Image sheenImage;
    Text titleText;

    Texture2D shadeTexture;
    Sprite shadeSprite;
    Texture2D glowTexture;
    Sprite glowSprite;

    float playedAt;
    bool playing;

    public string Message => message;
    public bool IsPlaying => playing;
    public float TotalDuration =>
        revealDelay + fadeInSeconds + holdSeconds + fadeOutSeconds;

    void Awake()
    {
        BuildUi();
        HideImmediate();
    }

    void OnDisable()
    {
        HideImmediate();
    }

    void OnDestroy()
    {
        DestroyGenerated(shadeSprite);
        DestroyGenerated(shadeTexture);
        DestroyGenerated(glowSprite);
        DestroyGenerated(glowTexture);
    }

    void OnValidate()
    {
        revealDelay = Mathf.Max(0f, revealDelay);
        fadeInSeconds = Mathf.Max(0.01f, fadeInSeconds);
        holdSeconds = Mathf.Max(0f, holdSeconds);
        fadeOutSeconds = Mathf.Max(0.01f, fadeOutSeconds);

        if (titleText != null)
            titleText.text = message;
    }

    void Update()
    {
        if (!playing || bannerCanvas == null || bannerGroup == null)
            return;

        float age = Time.unscaledTime - playedAt;
        if (age < revealDelay)
        {
            ApplyFrame(0f, 0f, 0f);
            return;
        }

        float animationAge = age - revealDelay;
        if (animationAge < fadeInSeconds)
        {
            float entrance = Mathf.Clamp01(animationAge / fadeInSeconds);
            float eased = Mathf.SmoothStep(0f, 1f, entrance);
            ApplyFrame(eased, entrance, 0f);
            return;
        }

        animationAge -= fadeInSeconds;
        if (animationAge < holdSeconds)
        {
            float hold = holdSeconds > 0f
                ? Mathf.Clamp01(animationAge / holdSeconds)
                : 1f;
            ApplyFrame(1f, 1f, hold);
            return;
        }

        animationAge -= holdSeconds;
        if (animationAge < fadeOutSeconds)
        {
            float exit = Mathf.Clamp01(animationAge / fadeOutSeconds);
            float alpha = 1f - Mathf.SmoothStep(0f, 1f, exit);
            ApplyFrame(alpha, 1f, 1f);
            return;
        }

        HideImmediate();
    }

    /// <summary>처음부터 다시 격파 문구를 재생한다.</summary>
    public void Play()
    {
        BuildUi();
        if (bannerCanvas == null || bannerGroup == null)
            return;

        if (titleText != null)
            titleText.text = message;

        playing = true;
        playedAt = Time.unscaledTime;
        bannerCanvas.enabled = true;
        ApplyFrame(0f, 0f, 0f);
    }

    /// <summary>스테이지 재시작·구역 비활성화 때 남은 연출을 즉시 걷는다.</summary>
    public void HideImmediate()
    {
        playing = false;
        if (bannerGroup != null)
            bannerGroup.alpha = 0f;
        if (bannerCanvas != null)
            bannerCanvas.enabled = false;
    }

    void ApplyFrame(float alpha, float entrance, float hold)
    {
        bannerGroup.alpha = Mathf.Clamp01(alpha);

        float ruleScale = 1f - Mathf.Pow(1f - Mathf.Clamp01(entrance), 3f);
        if (ruleRoot != null)
            ruleRoot.localScale = new Vector3(ruleScale, 1f, 1f);

        float titleEntrance = Mathf.InverseLerp(0.12f, 0.72f, entrance);
        if (titleGroup != null)
            titleGroup.alpha = Mathf.SmoothStep(0f, 1f, titleEntrance);
        if (titleRect != null)
        {
            float titleScale = Mathf.Lerp(
                1.055f,
                1f,
                Mathf.SmoothStep(0f, 1f, titleEntrance));
            titleRect.localScale = new Vector3(titleScale, titleScale, 1f);
        }

        if (sheenRect == null || sheenImage == null)
            return;

        float sweep = Mathf.SmoothStep(0f, 1f, entrance);
        sheenRect.anchoredPosition = new Vector2(
            Mathf.Lerp(-570f, 570f, sweep),
            0f);
        Color sheen = sheenImage.color;
        sheen.a = 0.16f * Mathf.Sin(Mathf.Clamp01(entrance) * Mathf.PI) +
                  0.025f * (1f - Mathf.Clamp01(hold));
        sheenImage.color = sheen;
    }

    void BuildUi()
    {
        if (bannerCanvas != null)
            return;

        GameObject canvasObject = new(
            "BossDefeatBannerCanvas",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler));
        canvasObject.hideFlags = HideFlags.DontSave;
        canvasObject.transform.SetParent(transform, false);
        canvasObject.AddComponent<ResponsiveCanvasText>();

        bannerCanvas = canvasObject.GetComponent<Canvas>();
        bannerCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        bannerCanvas.sortingOrder = CanvasSortingOrder;
        bannerCanvas.pixelPerfect = true;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(ReferenceWidth, ReferenceHeight);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0f;

        GameObject root = CreateUiObject(
            "BossDefeatBannerRoot",
            canvasObject.transform,
            typeof(CanvasGroup));
        RectTransform rootRect = root.GetComponent<RectTransform>();
        Stretch(rootRect);
        bannerGroup = root.GetComponent<CanvasGroup>();
        bannerGroup.interactable = false;
        bannerGroup.blocksRaycasts = false;
        bannerGroup.ignoreParentGroups = true;

        shadeTexture = CreateVerticalShadeTexture();
        shadeSprite = CreateSprite(shadeTexture, "BossDefeatShadeSprite");
        GameObject shade = CreateImage(
            "CentralShade",
            root.transform,
            shadeSprite,
            new Color(0f, 0f, 0f, 0.72f));
        Place(
            shade.GetComponent<RectTransform>(),
            Vector2.one * 0.5f,
            Vector2.one * 0.5f,
            Vector2.one * 0.5f,
            Vector2.zero,
            new Vector2(ReferenceWidth + 80f, 340f));

        glowTexture = CreateEllipticalGlowTexture();
        glowSprite = CreateSprite(glowTexture, "BossDefeatGlowSprite");

        GameObject glow = CreateImage(
            "GoldHaze",
            root.transform,
            glowSprite,
            new Color(0.70f, 0.53f, 0.24f, 0.24f));
        Place(
            glow.GetComponent<RectTransform>(),
            Vector2.one * 0.5f,
            Vector2.one * 0.5f,
            Vector2.one * 0.5f,
            Vector2.zero,
            new Vector2(1530f, 54f));

        GameObject rules = CreateUiObject("GoldRules", root.transform);
        ruleRoot = rules.GetComponent<RectTransform>();
        Place(
            ruleRoot,
            Vector2.one * 0.5f,
            Vector2.one * 0.5f,
            Vector2.one * 0.5f,
            Vector2.zero,
            new Vector2(1380f, 30f));

        BuildRule("LeftRule", ruleRoot, -450f);
        BuildRule("RightRule", ruleRoot, 450f);

        GameObject centerGlow = CreateImage(
            "CenterGlow",
            ruleRoot,
            glowSprite,
            new Color(0.91f, 0.72f, 0.36f, 0.28f));
        Place(
            centerGlow.GetComponent<RectTransform>(),
            Vector2.one * 0.5f,
            Vector2.one * 0.5f,
            Vector2.one * 0.5f,
            Vector2.zero,
            new Vector2(410f, 24f));

        GameObject titleObject = CreateUiObject(
            "Message",
            root.transform,
            typeof(CanvasRenderer),
            typeof(Text),
            typeof(CanvasGroup));
        titleRect = titleObject.GetComponent<RectTransform>();
        Place(
            titleRect,
            Vector2.one * 0.5f,
            Vector2.one * 0.5f,
            Vector2.one * 0.5f,
            new Vector2(0f, 2f),
            new Vector2(1180f, 126f));
        titleGroup = titleObject.GetComponent<CanvasGroup>();
        titleGroup.interactable = false;
        titleGroup.blocksRaycasts = false;

        titleText = titleObject.GetComponent<Text>();
        titleText.font = RuntimeUiFont.Get();
        titleText.text = message;
        titleText.fontSize = 72;
        titleText.fontStyle = FontStyle.Normal;
        titleText.alignment = TextAnchor.MiddleCenter;
        titleText.color = TextGold;
        titleText.raycastTarget = false;
        titleText.supportRichText = false;
        titleText.horizontalOverflow = HorizontalWrapMode.Overflow;
        titleText.verticalOverflow = VerticalWrapMode.Overflow;

        Shadow textShadow = titleObject.AddComponent<Shadow>();
        textShadow.effectColor = new Color(0f, 0f, 0f, 0.96f);
        textShadow.effectDistance = new Vector2(3f, -3f);
        textShadow.useGraphicAlpha = true;

        GameObject sheen = CreateImage(
            "PassingSheen",
            root.transform,
            glowSprite,
            new Color(1f, 0.84f, 0.48f, 0f));
        sheenRect = sheen.GetComponent<RectTransform>();
        Place(
            sheenRect,
            Vector2.one * 0.5f,
            Vector2.one * 0.5f,
            Vector2.one * 0.5f,
            new Vector2(-570f, 0f),
            new Vector2(330f, 96f));
        sheenImage = sheen.GetComponent<Image>();
    }

    void BuildRule(string name, Transform parent, float x)
    {
        GameObject rule = CreateImage(name, parent, null, RuleGold);
        Place(
            rule.GetComponent<RectTransform>(),
            Vector2.one * 0.5f,
            Vector2.one * 0.5f,
            Vector2.one * 0.5f,
            new Vector2(x, 0f),
            new Vector2(450f, 2f));

        Shadow shadow = rule.AddComponent<Shadow>();
        shadow.effectColor = new Color(0.88f, 0.66f, 0.28f, 0.22f);
        shadow.effectDistance = new Vector2(0f, -3f);
        shadow.useGraphicAlpha = true;
    }

    static GameObject CreateUiObject(
        string name,
        Transform parent,
        params System.Type[] components)
    {
        GameObject child = new(name, typeof(RectTransform));
        child.hideFlags = HideFlags.DontSave;
        child.transform.SetParent(parent, false);
        foreach (System.Type component in components)
            child.AddComponent(component);
        return child;
    }

    static GameObject CreateImage(
        string name,
        Transform parent,
        Sprite sprite,
        Color color)
    {
        GameObject child = CreateUiObject(
            name,
            parent,
            typeof(CanvasRenderer),
            typeof(Image));
        Image image = child.GetComponent<Image>();
        image.sprite = sprite;
        image.type = Image.Type.Simple;
        image.color = color;
        image.raycastTarget = false;
        image.maskable = false;
        return child;
    }

    static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.pivot = Vector2.one * 0.5f;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    static void Place(
        RectTransform rect,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 pivot,
        Vector2 position,
        Vector2 size)
    {
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = pivot;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    static Texture2D CreateVerticalShadeTexture()
    {
        const int width = 4;
        const int height = 128;
        Texture2D texture = NewTexture("BossDefeatShade", width, height);
        Color[] pixels = new Color[width * height];
        for (int y = 0; y < height; y++)
        {
            float vertical = y / (height - 1f);
            float center = 1f - Mathf.Abs(vertical * 2f - 1f);
            float alpha = Mathf.SmoothStep(0f, 1f, center);
            alpha *= alpha;
            for (int x = 0; x < width; x++)
                pixels[y * width + x] = new Color(1f, 1f, 1f, alpha);
        }
        texture.SetPixels(pixels);
        texture.Apply(false, true);
        return texture;
    }

    static Texture2D CreateEllipticalGlowTexture()
    {
        const int width = 128;
        const int height = 24;
        Texture2D texture = NewTexture("BossDefeatGlow", width, height);
        Color[] pixels = new Color[width * height];
        for (int y = 0; y < height; y++)
        {
            float vertical = Mathf.Abs(y / (height - 1f) * 2f - 1f);
            float verticalFade = 1f - Mathf.SmoothStep(0f, 1f, vertical);
            for (int x = 0; x < width; x++)
            {
                float horizontal = Mathf.Abs(x / (width - 1f) * 2f - 1f);
                float horizontalFade =
                    1f - Mathf.SmoothStep(0f, 1f, horizontal);
                float alpha = horizontalFade * horizontalFade * verticalFade;
                pixels[y * width + x] = new Color(1f, 1f, 1f, alpha);
            }
        }
        texture.SetPixels(pixels);
        texture.Apply(false, true);
        return texture;
    }

    static Texture2D NewTexture(string name, int width, int height)
    {
        return new Texture2D(width, height, TextureFormat.RGBA32, false, true)
        {
            name = name,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
        };
    }

    static Sprite CreateSprite(Texture2D texture, string name)
    {
        Sprite sprite = Sprite.Create(
            texture,
            new Rect(0f, 0f, texture.width, texture.height),
            Vector2.one * 0.5f,
            100f);
        sprite.name = name;
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }

    static void DestroyGenerated(Object generated)
    {
        if (generated == null)
            return;

        if (Application.isPlaying)
            Destroy(generated);
        else
            DestroyImmediate(generated);
    }
}
