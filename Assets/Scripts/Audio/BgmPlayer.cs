using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 배경 음악 하나를 <b>2D 로 무한 루프</b>시킨다. 씬에 한 개만 둔다.
///
/// <para><b>왜 <see cref="SfxPlayer"/> 에 얹지 않는가</b> — 그쪽은 "위치 하나와 클립
/// 하나를 받아 그 자리에서 한 번 울리는" 3D 원샷 전용이고, 보이스를 카테고리 예산으로
/// 돌려쓴다. 음악은 <b>끝나지 않고 위치도 없으며 절대 뺏기면 안 되는</b> 소리라 그
/// 구조에 들어갈 자리가 없다. <see cref="SfxPlayer"/> 가 보이스 상한을 16 으로 잡아
/// 32 중 절반을 남긴 것이 이 몫이다(그 파일 주석 참조).</para>
///
/// <para><b>WebGL 의 autoplay 차단이 이 클래스의 설계를 정한다.</b> 브라우저는 사용자가
/// 클릭·터치·키 입력을 하기 전에는 소리를 내주지 않는다. 그래서 웹 빌드에서는
/// <b>첫 입력을 기다렸다가</b> 재생을 시작한다 — 시작 시점에 그냥 <c>Play()</c> 해 두면
/// 브라우저가 언제 오디오를 풀어 주느냐에 따라 곡의 어디부터 들릴지가 달라진다.
/// 에디터·스탠드얼론에는 그 제약이 없으므로 곧바로 시작한다.</para>
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(AudioSource))]
public sealed class BgmPlayer : MonoBehaviour
{
#if UNITY_WEBGL && !UNITY_EDITOR
    static bool webAudioUnlocked;
#endif

    [Tooltip("무한 루프시킬 곡")]
    [SerializeField] AudioClip clip;

    [Tooltip("최종 음량. 효과음이 묻히지 않도록 낮게 둔다")]
    [Range(0f, 1f)]
    [SerializeField] float volume = 0.25f;

    [Tooltip("무음에서 최종 음량까지 올리는 시간(초). 0 이면 즉시 최대 음량으로 시작한다")]
    [SerializeField] float fadeInSeconds = 2f;

    AudioSource source;

    public AudioClip CurrentClip => clip;

    /// <summary>
    /// 아직 재생을 시작하지 않았다면 <c>true</c>. WebGL 에서 첫 입력을 기다리는 동안의
    /// 상태다.
    /// </summary>
    bool waitingForFirstInput;

    void Awake()
    {
        EnsureSource();
        ApplySourceSettings();
    }

    /// <summary>
    /// 씬 YAML에 별도 BGM 오브젝트를 만들지 않고 런타임 UI가 곡을 지정할 때 사용한다.
    /// 이미 활성화된 뒤 호출되어도 곧바로 같은 WebGL 재생 규칙으로 시작한다.
    /// </summary>
    public void Configure(
        AudioClip musicClip,
        float targetVolume,
        float fadeSeconds)
    {
        clip = musicClip;
        volume = Mathf.Clamp01(targetVolume);
        fadeInSeconds = Mathf.Max(0f, fadeSeconds);

        EnsureSource();
        ApplySourceSettings();
        if (isActiveAndEnabled)
            BeginPlayback();
    }

    void EnsureSource()
    {
        if (source == null)
            source = GetComponent<AudioSource>();
    }

    void ApplySourceSettings()
    {
        if (source == null)
            return;

        source.clip = clip;
        source.loop = true;
        source.playOnAwake = false;

        // 완전한 2D. 음악에 거리 감쇠나 좌우 정위가 붙으면 카메라·플레이어가 움직일
        // 때마다 곡이 흔들린다.
        source.spatialBlend = 0f;

        // 작을수록 중요(Unity 규약). 0 이면 보이스가 전부 차도 음악이 밀려나지 않는다 —
        // 광역기 한 방에 효과음이 쏟아져도 곡이 끊기면 안 된다.
        source.priority = 0;

        source.volume = fadeInSeconds > 0f ? 0f : volume;
    }

    void OnEnable()
    {
        EnsureSource();
        ApplySourceSettings();
        BeginPlayback();
    }

    void BeginPlayback()
    {
        waitingForFirstInput = false;
        if (source == null)
            return;

        source.Stop();
        if (clip == null)
            return;

#if UNITY_WEBGL && !UNITY_EDITOR
        // 브라우저가 오디오를 풀어 주기 전에는 시작하지 않는다(위 주석).
        if (webAudioUnlocked)
            source.Play();
        else
            waitingForFirstInput = true;
#else
        source.Play();
#endif
    }

    void OnDisable()
    {
        waitingForFirstInput = false;

        if (source != null)
            source.Stop();
    }

    void Update()
    {
        if (waitingForFirstInput)
        {
            if (!HasUserInteracted())
                return;

#if UNITY_WEBGL && !UNITY_EDITOR
            webAudioUnlocked = true;
#endif
            waitingForFirstInput = false;
            source.Play();
        }

        if (!source.isPlaying || fadeInSeconds <= 0f)
            return;

        if (source.volume < volume)
        {
            source.volume = Mathf.MoveTowards(
                source.volume, volume, volume / fadeInSeconds * Time.unscaledDeltaTime);
        }
    }

    /// <summary>
    /// 브라우저가 오디오를 허용하기 시작하는 조건 — 클릭·터치·키 입력 중 하나.
    /// 마우스 <b>이동</b>은 조작으로 쳐주지 않으므로 여기서도 세지 않는다.
    ///
    /// <para>⚠ <b>레거시 <c>UnityEngine.Input</c> 을 쓰면 안 된다.</b> 이 프로젝트는
    /// <c>activeInputHandler</c> 가 Input System 전용이라 <c>Input.anyKeyDown</c> 은
    /// 값을 돌려주는 대신 <c>InvalidOperationException</c> 을 <b>던진다</b>. 그러면
    /// <see cref="Update"/> 가 매 프레임 여기서 끊겨 <c>Play()</c> 에 영영 닿지 못하고
    /// 웹 빌드가 통째로 무음이 된다(2026-08-03, 배포본 콘솔에서 확인).</para>
    ///
    /// <para><b>이 메서드는 에디터에서 실행되지 않는다</b> — 유일한 호출부가
    /// <c>#if UNITY_WEBGL &amp;&amp; !UNITY_EDITOR</c> 안이다. play mode 가 아무리
    /// 멀쩡해도 이 코드는 검증된 것이 아니므로, 여기를 고치면 <b>WebGL 빌드로</b>
    /// 확인한다. 위 사고가 정확히 그 틈에서 났다.</para>
    /// </summary>
    static bool HasUserInteracted() =>
        Keyboard.current?.anyKey.wasPressedThisFrame == true ||
        Mouse.current?.leftButton.wasPressedThisFrame == true ||
        Mouse.current?.rightButton.wasPressedThisFrame == true ||
        Touchscreen.current?.primaryTouch.press.wasPressedThisFrame == true;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        webAudioUnlocked = false;
#endif
    }
}
