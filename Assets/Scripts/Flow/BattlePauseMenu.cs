using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 전투 씬의 ESC 일시정지 메뉴. 전투 재시작은 현재 오브젝트들을 개별
/// 초기화하지 않고 전투 씬 자체를 다시 불러, 선택 캐릭터만 유지한 새 런을 만든다.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-615)]
public sealed class BattlePauseMenu : MonoBehaviour
{
    const int ReferenceWidth = 1920;
    const int ReferenceHeight = 1080;
    const int CanvasSortingOrder = 33000;
    const string DefaultTitleScene = "TitleSceneNanSu";
    const string DefaultBattleScene = "BattleSceneNanSu";
    const string MasterVolumePrefKey = "NAN2026.MasterVolume";
    const string ButtonFrameResource =
        "UI/TitleScreen/title-start-button-frame";

    sealed class ButtonView
    {
        public Button Button;
        public Text Label;
        public Outline Outline;
        public GameObject Marker;
    }

    [SerializeField] GameFlowController flow;
    [SerializeField] string titleSceneName = DefaultTitleScene;
    [SerializeField] string battleSceneName = DefaultBattleScene;

    readonly List<ButtonView> buttonViews = new();

    GameObject screenRoot;
    Font uiFont;
    Sprite panelFrame;
    Sprite buttonFrame;
    Button continueButton;
    Button restartButton;
    Button titleButton;
    Slider volumeSlider;
    Text volumeValueText;
    Text statusText;
    WebGLTestPlayerController playerController;

    bool subscribed;
    bool paused;
    bool changingScene;
    bool ownsTimeScale;
    bool ownsPlayerInput;
    bool cursorStateStored;
    float timeScaleBeforePause = 1f;
    CursorLockMode cursorLockBeforePause;
    bool cursorVisibleBeforePause;
    GameObject lastSelected;

    public bool IsPaused => paused;

    void Awake()
    {
        ResolveDependencies();
        LoadArtwork();
        BuildUi();
        ApplySavedVolume();
        screenRoot.SetActive(false);
    }

    void OnEnable()
    {
        ResolveDependencies();
        Subscribe();
    }

    void OnDisable()
    {
        Unsubscribe();
        RestoreRuntimeState(changingScene ? 1f : timeScaleBeforePause);
        PlayerPrefs.Save();
    }

    void OnDestroy()
    {
        PlayerPrefs.Save();
    }

    void Update()
    {
        if (changingScene)
            return;

        bool escapePressed =
            Keyboard.current != null &&
            Keyboard.current.escapeKey.wasPressedThisFrame;
        if (escapePressed)
        {
            if (paused)
                ResumeGame();
            else if (CanPause())
                PauseGame();
        }

        if (paused)
            RefreshButtonFocus();
    }

    public void Configure(
        GameFlowController flowController,
        string titleScene,
        string battleScene)
    {
        if (subscribed && flow != flowController)
            Unsubscribe();

        flow = flowController;
        if (!string.IsNullOrWhiteSpace(titleScene))
            titleSceneName = titleScene;
        if (!string.IsNullOrWhiteSpace(battleScene))
            battleSceneName = battleScene;

        Subscribe();
    }

    public void PauseGame()
    {
        if (paused || !CanPause())
            return;

        paused = true;
        timeScaleBeforePause = Time.timeScale > 0f
            ? Time.timeScale
            : 1f;
        Time.timeScale = 0f;
        ownsTimeScale = true;

        ResolveDependencies();
        if (playerController != null &&
            !playerController.IsExternalInputBlocked)
        {
            playerController.SetExternalInputBlocked(true);
            ownsPlayerInput = true;
        }

        cursorLockBeforePause = Cursor.lockState;
        cursorVisibleBeforePause = Cursor.visible;
        cursorStateStored = true;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        SetControlsInteractable(true);
        statusText.text = string.Empty;
        screenRoot.SetActive(true);
        EnsureEventSystem();
        EventSystem.current.SetSelectedGameObject(null);
        continueButton.Select();
        lastSelected = null;
        RefreshButtonFocus();
    }

    public void ResumeGame()
    {
        if (!paused || changingScene)
            return;

        screenRoot.SetActive(false);
        RestoreRuntimeState(timeScaleBeforePause);
    }

    void RestartRun()
    {
        if (!paused || changingScene)
            return;

        // 에디터에서 전투 씬을 직접 실행한 경우까지 현재 캐릭터를 보존한다.
        PlayerCharacterHost host =
            FindFirstObjectByType<PlayerCharacterHost>();
        if (host != null && host.ActiveCharacter != null)
            RunSetup.Select(host.ActiveCharacter.Id);

        BeginSceneChange("1스테이지부터 다시 시작하는 중...");
        SceneManager.LoadSceneAsync(
            battleSceneName, LoadSceneMode.Single);
    }

    void ReturnToTitle()
    {
        if (!paused || changingScene)
            return;

        RunSetup.Clear();
        BeginSceneChange("타이틀로 이동하는 중...");
        SceneManager.LoadSceneAsync(
            titleSceneName, LoadSceneMode.Single);
    }

    void BeginSceneChange(string message)
    {
        changingScene = true;
        SetControlsInteractable(false);
        statusText.text = message;
        PlayerPrefs.Save();

        // 씬 비동기 로드는 일시정지 상태에서도 진행되지만, 다음 씬이 0배속을
        // 물려받지 않도록 로드를 요청하기 전에 전역 배속을 정상화한다.
        Time.timeScale = 1f;
        ownsTimeScale = false;
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(null);
    }

    bool CanPause()
    {
        ResolveDependencies();
        if (changingScene || flow == null ||
            flow.State != GameState.Battle ||
            Time.timeScale <= 0f)
        {
            return false;
        }

        if (!string.Equals(
                SceneManager.GetActiveScene().name,
                battleSceneName,
                System.StringComparison.Ordinal))
        {
            return false;
        }

        return playerController == null ||
            !playerController.IsExternalInputBlocked;
    }

    void ResolveDependencies()
    {
        if (flow == null)
            flow = FindFirstObjectByType<GameFlowController>();
        if (playerController == null)
        {
            playerController =
                FindFirstObjectByType<WebGLTestPlayerController>();
        }
    }

    void Subscribe()
    {
        if (subscribed || flow == null)
            return;

        flow.StateChanged += OnFlowStateChanged;
        subscribed = true;
    }

    void Unsubscribe()
    {
        if (!subscribed || flow == null)
            return;

        flow.StateChanged -= OnFlowStateChanged;
        subscribed = false;
    }

    void OnFlowStateChanged(GameState state)
    {
        if (state != GameState.Battle && paused && !changingScene)
            ResumeGame();
    }

    void RestoreRuntimeState(float restoredTimeScale)
    {
        if (ownsTimeScale)
        {
            Time.timeScale = Mathf.Max(0.0001f, restoredTimeScale);
            ownsTimeScale = false;
        }
        else if (changingScene)
        {
            Time.timeScale = 1f;
        }

        if (ownsPlayerInput)
        {
            if (playerController != null)
            {
                playerController.ClearBufferedActionInput();
                playerController.SetExternalInputBlocked(false);
            }
            ownsPlayerInput = false;
        }

        if (cursorStateStored)
        {
            Cursor.lockState = cursorLockBeforePause;
            Cursor.visible = cursorVisibleBeforePause;
            cursorStateStored = false;
        }

        paused = false;
        lastSelected = null;
    }

    void ApplySavedVolume()
    {
        float volume = Mathf.Clamp01(PlayerPrefs.GetFloat(
            MasterVolumePrefKey, AudioListener.volume));
        AudioListener.volume = volume;
        volumeSlider.SetValueWithoutNotify(volume);
        RefreshVolumeLabel(volume);
    }

    void OnVolumeChanged(float volume)
    {
        volume = Mathf.Clamp01(volume);
        AudioListener.volume = volume;
        PlayerPrefs.SetFloat(MasterVolumePrefKey, volume);
        RefreshVolumeLabel(volume);
    }

    void RefreshVolumeLabel(float volume)
    {
        if (volumeValueText != null)
            volumeValueText.text = $"{Mathf.RoundToInt(volume * 100f)}%";
    }

    void SetControlsInteractable(bool interactable)
    {
        continueButton.interactable = interactable;
        restartButton.interactable = interactable;
        titleButton.interactable = interactable;
        volumeSlider.interactable = interactable;
    }

    void LoadArtwork()
    {
        RunResultScreen resultScreen =
            FindFirstObjectByType<RunResultScreen>(
                FindObjectsInactive.Include);
        panelFrame = resultScreen != null
            ? resultScreen.PanelFrame
            : null;
        buttonFrame = Resources.Load<Sprite>(ButtonFrameResource);
    }

    void BuildUi()
    {
        if (screenRoot != null)
            return;

        uiFont = RuntimeUiFont.Get();
        GameObject canvasObject = new(
            "BattlePauseCanvas",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);
        canvasObject.AddComponent<ResponsiveCanvasText>();

        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.pixelPerfect = true;
        canvas.sortingOrder = CanvasSortingOrder;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution =
            new Vector2(ReferenceWidth, ReferenceHeight);
        scaler.screenMatchMode =
            CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0f;

        screenRoot = CreatePanel(
            "PauseRoot", canvasObject.transform,
            new Color(0f, 0f, 0f, 0.82f));
        Image rootImage = screenRoot.GetComponent<Image>();
        rootImage.raycastTarget = true;
        Stretch(rootImage.rectTransform);

        GameObject content = CreatePanel(
            "PauseFrame", screenRoot.transform,
            panelFrame != null
                ? Color.white
                : new Color(0.035f, 0.027f, 0.029f, 0.99f));
        Image contentImage = content.GetComponent<Image>();
        contentImage.sprite = panelFrame;
        contentImage.type = panelFrame != null
            ? Image.Type.Sliced
            : Image.Type.Simple;
        Place(contentImage.rectTransform,
            new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f),
            Vector2.zero,
            new Vector2(720f, 820f));
        if (panelFrame == null)
        {
            Outline outline = content.AddComponent<Outline>();
            outline.effectColor = new Color(0.58f, 0.39f, 0.19f, 1f);
            outline.effectDistance = new Vector2(3f, -3f);
        }

        CreateText(
            "Title", content.transform, "일시정지", 48,
            FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.95f, 0.83f, 0.58f),
            new Vector2(0f, -72f), new Vector2(560f, 72f),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f));
        CreateText(
            "Subtitle", content.transform, "PAUSED", 15,
            FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.56f, 0.48f, 0.42f),
            new Vector2(0f, -132f), new Vector2(360f, 30f),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f));

        GameObject divider = CreatePanel(
            "Divider", content.transform,
            new Color(0.62f, 0.39f, 0.16f, 0.9f));
        Place(divider.GetComponent<RectTransform>(),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f), new Vector2(0f, -174f),
            new Vector2(440f, 3f));

        continueButton = BuildButton(
            content.transform, "Continue", "계속",
            new Vector2(0f, -238f), ResumeGame);
        restartButton = BuildButton(
            content.transform, "Restart", "재시작",
            new Vector2(0f, -342f), RestartRun);
        titleButton = BuildButton(
            content.transform, "ReturnToTitle", "타이틀로",
            new Vector2(0f, -446f), ReturnToTitle);

        CreateText(
            "VolumeLabel", content.transform, "전체 음량", 21,
            FontStyle.Bold, TextAnchor.MiddleLeft,
            new Color(0.88f, 0.81f, 0.72f),
            new Vector2(-250f, -548f), new Vector2(220f, 38f),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0f, 1f));
        volumeValueText = CreateText(
            "VolumeValue", content.transform, "100%", 21,
            FontStyle.Bold, TextAnchor.MiddleRight,
            new Color(0.96f, 0.72f, 0.31f),
            new Vector2(250f, -548f), new Vector2(110f, 38f),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(1f, 1f));
        volumeSlider = BuildVolumeSlider(
            content.transform, new Vector2(0f, -602f));
        volumeSlider.onValueChanged.AddListener(OnVolumeChanged);
        LinkButtonNavigation();

        CreateText(
            "EscapeHint", content.transform, "ESC 키로 계속", 16,
            FontStyle.Normal, TextAnchor.MiddleCenter,
            new Color(0.54f, 0.5f, 0.48f),
            new Vector2(0f, -674f), new Vector2(420f, 30f),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f));
        statusText = CreateText(
            "Status", content.transform, string.Empty, 17,
            FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.86f, 0.65f, 0.28f),
            new Vector2(0f, -728f), new Vector2(560f, 34f),
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f));
    }

    Button BuildButton(
        Transform parent,
        string name,
        string label,
        Vector2 position,
        UnityEngine.Events.UnityAction action)
    {
        GameObject buttonObject = CreatePanel(
            name, parent, new Color(0.16f, 0.13f, 0.13f, 1f));
        Image image = buttonObject.GetComponent<Image>();
        image.sprite = buttonFrame != null ? buttonFrame : panelFrame;
        image.type = buttonFrame != null
            ? Image.Type.Simple
            : panelFrame != null
                ? Image.Type.Sliced
                : Image.Type.Simple;
        image.raycastTarget = true;
        Place(image.rectTransform,
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f), position,
            new Vector2(540f, 84f));

        Button button = buttonObject.AddComponent<Button>();
        button.targetGraphic = image;
        ColorBlock colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(1f, 0.79f, 0.58f, 1f);
        colors.pressedColor = new Color(0.68f, 0.50f, 0.39f, 1f);
        colors.selectedColor = new Color(1f, 0.79f, 0.58f, 1f);
        colors.disabledColor = new Color(0.40f, 0.40f, 0.40f, 0.72f);
        colors.fadeDuration = 0.08f;
        button.colors = colors;
        button.onClick.AddListener(action);
        AddPointerEnterSelection(button);
        UiHoverSfx.Attach(button);

        Outline focusOutline = buttonObject.AddComponent<Outline>();
        focusOutline.effectColor = new Color(0.95f, 0.68f, 0.22f, 1f);
        focusOutline.effectDistance = new Vector2(3f, -3f);
        focusOutline.enabled = false;

        Text buttonLabel = CreateText(
            "Label", buttonObject.transform, label, 26,
            FontStyle.Bold, TextAnchor.MiddleCenter,
            new Color(0.96f, 0.91f, 0.83f),
            Vector2.zero, Vector2.zero,
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
        Stretch(buttonLabel.rectTransform);

        GameObject marker = CreatePanel(
            "FocusMarker", buttonObject.transform,
            new Color(0.96f, 0.66f, 0.16f, 1f));
        Place(marker.GetComponent<RectTransform>(),
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0.5f, 0f), new Vector2(0f, 9f),
            new Vector2(250f, 4f));
        marker.SetActive(false);

        buttonViews.Add(new ButtonView
        {
            Button = button,
            Label = buttonLabel,
            Outline = focusOutline,
            Marker = marker,
        });
        return button;
    }

    Slider BuildVolumeSlider(Transform parent, Vector2 position)
    {
        GameObject sliderObject = new(
            "MasterVolume",
            typeof(RectTransform),
            typeof(Image),
            typeof(Slider));
        sliderObject.transform.SetParent(parent, false);
        RectTransform sliderRect =
            sliderObject.GetComponent<RectTransform>();
        Place(sliderRect,
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f), position,
            new Vector2(500f, 34f));

        // Slider 자체가 포인터 레이캐스트를 받아야 트랙의 어느 곳을 눌러도
        // 값 변경과 핸들 드래그가 Slider 컴포넌트까지 전달된다.
        Image hitArea = sliderObject.GetComponent<Image>();
        hitArea.color = Color.clear;
        hitArea.raycastTarget = true;

        GameObject background = CreatePanel(
            "Background", sliderObject.transform,
            new Color(0.075f, 0.062f, 0.065f, 1f));
        RectTransform backgroundRect =
            background.GetComponent<RectTransform>();
        Place(backgroundRect,
            new Vector2(0f, 0.5f), new Vector2(1f, 0.5f),
            new Vector2(0.5f, 0.5f), Vector2.zero,
            new Vector2(0f, 14f));
        Outline backgroundOutline = background.AddComponent<Outline>();
        backgroundOutline.effectColor =
            new Color(0.36f, 0.27f, 0.20f, 1f);
        backgroundOutline.effectDistance = new Vector2(2f, -2f);

        GameObject fillArea = new("Fill Area", typeof(RectTransform));
        fillArea.transform.SetParent(sliderObject.transform, false);
        RectTransform fillAreaRect = fillArea.GetComponent<RectTransform>();
        Stretch(fillAreaRect);
        fillAreaRect.offsetMin = new Vector2(0f, 10f);
        fillAreaRect.offsetMax = new Vector2(-8f, -10f);

        GameObject fill = CreatePanel(
            "Fill", fillArea.transform,
            new Color(0.75f, 0.42f, 0.14f, 1f));
        RectTransform fillRect = fill.GetComponent<RectTransform>();
        Stretch(fillRect);

        GameObject handleArea =
            new("Handle Slide Area", typeof(RectTransform));
        handleArea.transform.SetParent(sliderObject.transform, false);
        RectTransform handleAreaRect =
            handleArea.GetComponent<RectTransform>();
        Stretch(handleAreaRect);
        handleAreaRect.offsetMin = new Vector2(8f, 0f);
        handleAreaRect.offsetMax = new Vector2(-8f, 0f);

        GameObject handle = CreatePanel(
            "Handle", handleArea.transform,
            new Color(0.95f, 0.70f, 0.26f, 1f));
        RectTransform handleRect = handle.GetComponent<RectTransform>();
        Place(handleRect,
            new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(0.5f, 0.5f), Vector2.zero,
            new Vector2(12f, 15f));
        Outline handleOutline = handle.AddComponent<Outline>();
        handleOutline.effectColor =
            new Color(0.20f, 0.13f, 0.08f, 1f);
        handleOutline.effectDistance = new Vector2(2f, -2f);

        Slider slider = sliderObject.GetComponent<Slider>();
        slider.minValue = 0f;
        slider.maxValue = 1f;
        slider.wholeNumbers = false;
        slider.direction = Slider.Direction.LeftToRight;
        slider.fillRect = fillRect;
        slider.handleRect = handleRect;
        slider.targetGraphic = handle.GetComponent<Image>();
        AddPointerEnterSelection(slider);
        UiHoverSfx.Attach(slider, enableClick: false);
        return slider;
    }

    void AddPointerEnterSelection(Selectable selectable)
    {
        EventTrigger trigger =
            selectable.gameObject.AddComponent<EventTrigger>();
        EventTrigger.Entry enter = new()
        {
            eventID = EventTriggerType.PointerEnter,
        };
        enter.callback.AddListener(_ => FocusSelectable(selectable));
        trigger.triggers.Add(enter);
    }

    void FocusSelectable(Selectable selectable)
    {
        if (!paused || changingScene || selectable == null ||
            !selectable.IsInteractable() || EventSystem.current == null)
        {
            return;
        }

        EventSystem.current.SetSelectedGameObject(
            selectable.gameObject);
        lastSelected = null;
        RefreshButtonFocus();
    }

    void LinkButtonNavigation()
    {
        SetNavigation(continueButton, volumeSlider, restartButton);
        SetNavigation(restartButton, continueButton, titleButton);
        SetNavigation(titleButton, restartButton, volumeSlider);

        Navigation volumeNavigation = new()
        {
            mode = Navigation.Mode.Explicit,
            selectOnUp = titleButton,
            selectOnDown = continueButton,
        };
        volumeSlider.navigation = volumeNavigation;
    }

    static void SetNavigation(
        Button button,
        Selectable up,
        Selectable down)
    {
        Navigation navigation = new()
        {
            mode = Navigation.Mode.Explicit,
            selectOnUp = up,
            selectOnDown = down,
        };
        button.navigation = navigation;
    }

    void RefreshButtonFocus()
    {
        if (EventSystem.current == null)
            return;

        GameObject selected = EventSystem.current.currentSelectedGameObject;
        if (selected == null && continueButton.interactable)
        {
            continueButton.Select();
            selected = continueButton.gameObject;
        }
        if (selected == lastSelected)
            return;

        lastSelected = selected;
        foreach (ButtonView view in buttonViews)
        {
            bool focused = selected == view.Button.gameObject;
            view.Outline.enabled = focused;
            view.Marker.SetActive(focused);
            view.Label.color = focused
                ? new Color(1f, 0.78f, 0.32f)
                : new Color(0.96f, 0.91f, 0.83f);
        }
    }

    static GameObject CreatePanel(
        string name,
        Transform parent,
        Color color)
    {
        GameObject panel =
            new(name, typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(parent, false);
        Image image = panel.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return panel;
    }

    Text CreateText(
        string name,
        Transform parent,
        string value,
        int fontSize,
        FontStyle style,
        TextAnchor alignment,
        Color color,
        Vector2 position,
        Vector2 size,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 pivot)
    {
        GameObject textObject =
            new(name, typeof(RectTransform), typeof(Text));
        textObject.transform.SetParent(parent, false);
        Text text = textObject.GetComponent<Text>();
        text.font = uiFont;
        text.text = value;
        text.fontSize = fontSize;
        text.fontStyle = style;
        text.alignment = alignment;
        text.color = color;
        text.raycastTarget = false;
        Place(text.rectTransform, anchorMin, anchorMax, pivot,
            position, size);
        return text;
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

    static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = Vector2.zero;
    }

    static void EnsureEventSystem()
    {
        EventSystem eventSystem = EventSystem.current;
        if (eventSystem == null)
        {
            GameObject eventSystemObject =
                new("EventSystem", typeof(EventSystem));
            eventSystem = eventSystemObject.GetComponent<EventSystem>();
        }

        eventSystem.enabled = true;
        eventSystem.sendNavigationEvents = true;

        InputSystemUIInputModule module =
            eventSystem.GetComponent<InputSystemUIInputModule>();
        if (module == null)
        {
            module =
                eventSystem.gameObject.AddComponent<InputSystemUIInputModule>();
            module.AssignDefaultActions();
        }
        else
        {
            module.enabled = true;
            if (module.actionsAsset == null)
                module.AssignDefaultActions();
        }
    }
}
