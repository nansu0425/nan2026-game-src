using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 모든 런타임 uGUI 선택 항목이 공유하는 호버·버튼 확정 효과음이다.
/// 같은 항목 위에 머무르는 동안에는 한 번만 재생하고, 다른 항목으로 이동하면
/// 기존 소리를 끊고 새 효과음을 재생해 겹침을 막는다.
/// </summary>
[DisallowMultipleComponent]
public sealed class UiHoverSfx : MonoBehaviour,
    IPointerEnterHandler,
    IPointerExitHandler,
    IPointerDownHandler,
    ISubmitHandler
{
    const float HoverVolume = 0.4f;
    const float ClickVolume = 0.5f;

    static AudioClip hoverClip;
    static AudioClip clickClip;
    static AudioSource source;
    static int hoveredSelectableId;

    Selectable selectable;
    bool playClick;

    public static void Configure(AudioClip hover, AudioClip click)
    {
        if (hover != null)
            hoverClip = hover;
        if (click != null)
            clickClip = click;
    }

    public static void PlayOneShot(AudioClip clip, float volume = 1f)
    {
        Play(clip, Mathf.Clamp01(volume));
    }

    public static void Attach(
        Selectable target,
        bool enableClick = true)
    {
        if (target == null)
            return;

        UiHoverSfx feedback = target.GetComponent<UiHoverSfx>();
        if (feedback == null)
            feedback = target.gameObject.AddComponent<UiHoverSfx>();
        feedback.playClick = enableClick && target is Button;
    }

    void Awake()
    {
        selectable = GetComponent<Selectable>();
    }

    void OnDisable()
    {
        ClearHoverIfOwned();
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (selectable == null)
            selectable = GetComponent<Selectable>();
        if (selectable == null || !selectable.IsActive() ||
            !selectable.IsInteractable())
        {
            return;
        }

        int id = selectable.GetInstanceID();
        if (hoveredSelectableId == id)
            return;

        hoveredSelectableId = id;
        Play(hoverClip, HoverVolume);
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        ClearHoverIfOwned();
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left)
            PlayClickIfAllowed();
    }

    public void OnSubmit(BaseEventData eventData)
    {
        PlayClickIfAllowed();
    }

    void PlayClickIfAllowed()
    {
        if (!playClick || selectable == null ||
            !selectable.IsInteractable())
        {
            return;
        }

        Play(clickClip, ClickVolume);
    }

    void ClearHoverIfOwned()
    {
        if (selectable != null &&
            hoveredSelectableId == selectable.GetInstanceID())
        {
            hoveredSelectableId = 0;
        }
    }

    static void Play(AudioClip clip, float volume)
    {
        if (clip == null)
            return;

        EnsureSource();
        source.Stop();
        source.clip = clip;
        source.volume = volume;
        source.pitch = 1f;
        source.Play();
    }

    static void EnsureSource()
    {
        if (source != null)
            return;

        GameObject player = new("UI Interaction SFX");
        Object.DontDestroyOnLoad(player);
        source = player.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 0f;
        source.dopplerLevel = 0f;
        source.priority = 32;
        source.ignoreListenerPause = true;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        hoverClip = null;
        clickClip = null;
        source = null;
        hoveredSelectableId = 0;
    }
}
