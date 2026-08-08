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
///
/// <para><b>인트로 + 루프 구간</b>(<see cref="ConfigureLooping"/>) — 곡을 처음에는 0 초부터
/// 들려주고, 이후에는 곡 전체가 아니라 <b>지정한 구간만</b> 되풀이한다. 보스곡처럼 인트로가
/// 붙은 곡은 전체를 루프하면 매 바퀴 인트로가 다시 나온다.</para>
///
/// <para><b>왜 소스가 두 개인가</b> — 루프 구간의 이음매를 크로스페이드로 지우려면 두 구간이
/// 잠깐 동시에 울려야 한다. 게다가 재생 위치는 <b>프레임 단위로만</b> 되돌릴 수 있어서
/// (최대 한 프레임, ~16ms 늦게 점프한다) 샘플 정밀도로 이을 수가 없다 — 크로스페이드가
/// 그 오차를 덮는 유일한 수단이다. 웹에서는 AudioMixer 이펙트가 전혀 동작하지 않으므로
/// (<c>webgl-audio</c> 문서) 페이드는 이렇게 <c>volume</c> 만으로 만들어야 한다.</para>
///
/// <para><b>크로스페이드는 equal-gain(선형)이다.</b> equal-power(cos/sin)를 쓰면 안 된다 —
/// 이음매의 두 구간은 서로 닮은(상관 있는) 신호라서 합이 솟는다. 전투곡의 오프라인 루프
/// 가공에서 같은 이유로 equal-power 를 버렸다(<c>asset-ledger.md</c>).</para>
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

    [Tooltip("루프 구간의 시작(초). loopEndSeconds 와 함께 0 이면 곡 전체를 루프한다")]
    [SerializeField, Min(0f)] float loopStartSeconds;

    [Tooltip("루프 구간의 끝(초). 여기에 닿으면 loopStartSeconds 로 돌아간다")]
    [SerializeField, Min(0f)] float loopEndSeconds;

    [Tooltip("루프 이음매를 지우는 크로스페이드 길이(초)")]
    [SerializeField, Min(0f)] float crossfadeSeconds = 0.25f;

    /// <summary>지금 소리를 내고 있는 소스. 크로스페이드가 끝날 때 <see cref="fading"/> 과 교대한다.</summary>
    AudioSource source;

    /// <summary>루프 이음매에서만 쓰는 두 번째 소스. 루프 구간이 없으면 만들지 않는다.</summary>
    AudioSource loopSource;

    public AudioClip CurrentClip => clip;

    /// <summary>
    /// 지금 설정된 목표 음량·페이드 시간. 씬에 손으로(또는 귀로) 맞춰 둔 값을 다른 곡으로
    /// 갈아탄 뒤 되돌리려면 이 값을 먼저 받아 둬야 한다 — 생성기가 음량을 덮어쓰지 않는
    /// 것과 같은 이유다(<c>BattleStageGreyboxSetup.EnsureBgm</c> 주석).
    /// </summary>
    public float CurrentVolume => volume;

    public float CurrentFadeInSeconds => fadeInSeconds;

    /// <summary>
    /// 아직 재생을 시작하지 않았다면 <c>true</c>. WebGL 에서 첫 입력을 기다리는 동안의
    /// 상태다.
    /// </summary>
    bool waitingForFirstInput;

    /// <summary>현재 실제 음량. <see cref="volume"/> 을 향해 램프된다.</summary>
    float master;

    /// <summary>페이드 아웃 후 정지하는 중인가.</summary>
    bool stopping;

    /// <summary>
    /// 페이드 아웃을 시작한 시점의 음량. 램프 속도를 <b>현재</b> 음량에서 뽑으면 지수
    /// 감쇠가 되어 0 에 영원히 닿지 못한다 — 소리는 곧 안 들리지만 정지·곡 교체가
    /// 한참 뒤로 밀린다. 시작 음량을 붙잡아 선형으로 내린다.
    /// </summary>
    float fadeOutFrom;

    /// <summary>페이드 아웃이 끝나면 이 곡으로 갈아탄다. <see cref="SwitchTo"/> 가 채운다.</summary>
    AudioClip pendingClip;
    float pendingVolume;
    float pendingFadeInSeconds;
    float pendingLoopStart;
    float pendingLoopEnd;

    /// <summary>크로스페이드 진행 시간. 음수면 크로스페이드 중이 아니다.</summary>
    float crossfade = -1f;

    bool HasLoopRegion =>
        clip != null &&
        loopEndSeconds > loopStartSeconds + 0.05f &&
        loopEndSeconds <= clip.length + 0.001f;

    void Awake()
    {
        EnsureSource();
        ApplySourceSettings();
    }

    /// <summary>
    /// 재생 중에 목표 음량만 바꾼다. 실제 반영은 <see cref="Update"/> 의 램프가 하므로
    /// 인스펙터 슬라이더를 끌어도 소리가 튀지 않는다. 곡은 그대로 두므로 재생 위치도
    /// 유지된다 — <see cref="Configure"/> 로 음량만 바꾸려 하면 곡이 처음으로 되감긴다.
    /// </summary>
    public void SetVolume(float targetVolume)
    {
        volume = Mathf.Clamp01(targetVolume);
    }

    /// <summary>
    /// 씬 YAML에 별도 BGM 오브젝트를 만들지 않고 런타임 UI가 곡을 지정할 때 사용한다.
    /// 이미 활성화된 뒤 호출되어도 곧바로 같은 WebGL 재생 규칙으로 시작한다.
    ///
    /// <para>곡 전체를 루프한다. 인트로를 한 번만 들려주려면
    /// <see cref="ConfigureLooping"/> 를 쓴다.</para>
    /// </summary>
    public void Configure(
        AudioClip musicClip,
        float targetVolume,
        float fadeSeconds)
    {
        loopStartSeconds = 0f;
        loopEndSeconds = 0f;
        ConfigureLooping(musicClip, targetVolume, fadeSeconds, 0f, 0f);
    }

    /// <summary>
    /// 곡을 <b>0 초부터</b> 시작하되, <paramref name="loopEnd"/> 에 닿으면 그 뒤로는
    /// <paramref name="loopStart"/>~<paramref name="loopEnd"/> 구간만 되풀이한다.
    /// 두 값이 같거나 뒤집혀 있으면 곡 전체를 루프한다.
    /// </summary>
    public void ConfigureLooping(
        AudioClip musicClip,
        float targetVolume,
        float fadeSeconds,
        float loopStart,
        float loopEnd)
    {
        clip = musicClip;
        volume = Mathf.Clamp01(targetVolume);
        fadeInSeconds = Mathf.Max(0f, fadeSeconds);
        loopStartSeconds = Mathf.Max(0f, loopStart);
        loopEndSeconds = Mathf.Max(0f, loopEnd);

        EnsureSource();
        ApplySourceSettings();
        if (isActiveAndEnabled)
            BeginPlayback();
    }

    /// <summary>
    /// 음량을 내린 뒤 멈춘다. 판이 끝나거나 화면을 떠날 때 쓴다 — 곧바로
    /// <c>Stop()</c> 하면 음악이 뚝 잘린다.
    ///
    /// <para>씬을 다시 로드하는 전환에서는 부를 필요가 없다(오브젝트가 파괴되면서 소리도
    /// 사라진다). <b>씬을 다시 로드하지 않는</b> 전환 — 결과 화면의 "다시 시작" 같은 —
    /// 에서 이것을 부르지 않으면 곡이 다음 판으로 그대로 넘어간다.</para>
    /// </summary>
    public void FadeOutAndStop(float fadeOutSeconds)
    {
        if (source == null)
            return;

        pendingClip = null;
        BeginFadeOut(fadeOutSeconds);
    }

    /// <summary>
    /// 지금 곡을 <paramref name="fadeOutSeconds"/> 동안 내린 뒤 다른 곡으로 갈아탄다.
    ///
    /// <para><b>왜 두 곡을 겹치지 않는가</b> — 전투곡과 보스곡은 조성도 템포도 다른 별개의
    /// 곡이라, 겹치면 화성이 부딪혀 탁해진다. 루프 이음매(같은 곡의 두 지점)에서 크로스페이드를
    /// 쓰는 것과는 조건이 다르다. 대신 내려간 뒤 새 곡이 자기 페이드 인으로 올라오면서
    /// 사이에 짧은 숨이 생기는데, 보스 홀 봉쇄처럼 <b>연출이 한 번 끊기는 순간</b>에는
    /// 그 숨이 오히려 맞다.</para>
    /// </summary>
    public void SwitchTo(
        AudioClip musicClip,
        float targetVolume,
        float fadeInSeconds_,
        float fadeOutSeconds,
        float loopStart,
        float loopEnd)
    {
        // 지금 아무 소리도 안 나고 있으면 내릴 것이 없다 — 곧바로 새 곡을 올린다.
        if (source == null || clip == null || !source.isPlaying || master <= 0f)
        {
            ConfigureLooping(musicClip, targetVolume, fadeInSeconds_, loopStart, loopEnd);
            return;
        }

        pendingClip = musicClip;
        pendingVolume = Mathf.Clamp01(targetVolume);
        pendingFadeInSeconds = Mathf.Max(0f, fadeInSeconds_);
        pendingLoopStart = Mathf.Max(0f, loopStart);
        pendingLoopEnd = Mathf.Max(0f, loopEnd);
        BeginFadeOut(fadeOutSeconds);
    }

    void BeginFadeOut(float fadeOutSeconds)
    {
        // 페이드 아웃 시간을 fadeInSeconds 자리에 재사용한다. 램프 한 개가 두 방향을
        // 모두 처리하므로(아래 Update) 별도 필드를 두면 그쪽이 갈라진다.
        fadeInSeconds = Mathf.Max(0f, fadeOutSeconds);
        fadeOutFrom = Mathf.Max(master, 0.0001f);
        volume = 0f;
        stopping = true;
    }

    void EnsureSource()
    {
        if (source == null)
            source = GetComponent<AudioSource>();
    }

    /// <summary>
    /// 루프 이음매용 두 번째 소스를 만든다. 루프 구간을 쓰는 곡에서만 필요하므로
    /// 그때까지 만들지 않는다.
    /// </summary>
    AudioSource EnsureLoopSource()
    {
        if (loopSource == null)
        {
            loopSource = gameObject.AddComponent<AudioSource>();
            ApplyCommonSettings(loopSource);
            loopSource.volume = 0f;
        }

        return loopSource;
    }

    void ApplySourceSettings()
    {
        if (source == null)
            return;

        source.clip = clip;
        ApplyCommonSettings(source);

        if (loopSource != null)
            loopSource.clip = clip;

        master = fadeInSeconds > 0f ? 0f : volume;
        source.volume = master;
    }

    void ApplyCommonSettings(AudioSource target)
    {
        // 루프 구간이 있으면 엔진 루프를 끄고 이 클래스가 되돌린다. 엔진 루프는 곡
        // 전체만 되풀이할 수 있어서 인트로를 건너뛸 방법이 없다.
        target.loop = !HasLoopRegion;
        target.playOnAwake = false;

        // 완전한 2D. 음악에 거리 감쇠나 좌우 정위가 붙으면 카메라·플레이어가 움직일
        // 때마다 곡이 흔들린다.
        target.spatialBlend = 0f;

        // 작을수록 중요(Unity 규약). 0 이면 보이스가 전부 차도 음악이 밀려나지 않는다 —
        // 광역기 한 방에 효과음이 쏟아져도 곡이 끊기면 안 된다.
        target.priority = 0;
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
        stopping = false;
        crossfade = -1f;
        pendingClip = null;

        if (loopSource != null)
        {
            loopSource.Stop();
            loopSource.volume = 0f;
        }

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
        stopping = false;
        crossfade = -1f;
        pendingClip = null;

        if (source != null)
            source.Stop();
        if (loopSource != null)
            loopSource.Stop();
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

        AdvanceVolume();

        if (stopping && master <= 0f)
        {
            source.Stop();
            if (loopSource != null)
                loopSource.Stop();
            stopping = false;
            crossfade = -1f;

            // 내리기만 한 것이 아니라 갈아타는 중이었다면 여기서 새 곡을 올린다.
            if (pendingClip != null)
            {
                AudioClip next = pendingClip;
                pendingClip = null;
                ConfigureLooping(
                    next,
                    pendingVolume,
                    pendingFadeInSeconds,
                    pendingLoopStart,
                    pendingLoopEnd);
            }

            return;
        }

        if (HasLoopRegion)
            AdvanceLoop();

        ApplyVolume();
    }

    /// <summary>
    /// 목표 음량으로 <b>양방향</b> 이동한다. 올릴 때만 따라가면 인스펙터에서 값을
    /// 내려도 소리가 그대로 남아 귀로 맞출 수 없다.
    /// </summary>
    void AdvanceVolume()
    {
        if (volume <= 0f && !stopping)
        {
            // 목표가 0 이면 아래 램프 속도도 0 이 되어 현재 음량에 갇힌다. 즉시 끈다.
            master = 0f;
            return;
        }

        // 정지 중에는 목표가 0 이므로 램프 속도를 현재 음량에서 뽑는다.
        // 내려갈 때의 기준은 시작 음량(fadeOutFrom)이다 — 현재 음량으로 잡으면 지수
        // 감쇠가 되어 0 에 닿지 못한다(그 필드 주석).
        float span = stopping ? fadeOutFrom : volume;
        float step = fadeInSeconds > 0f
            ? span / fadeInSeconds * Time.unscaledDeltaTime
            : 1f;
        master = Mathf.MoveTowards(master, volume, step);
    }

    /// <summary>
    /// 루프 구간의 끝에 닿기 <see cref="crossfadeSeconds"/> 전에 두 번째 소스를
    /// <see cref="loopStartSeconds"/> 에서 띄우고, 둘을 선형으로 교차시킨다.
    /// </summary>
    void AdvanceLoop()
    {
        if (crossfade >= 0f)
        {
            crossfade += Time.unscaledDeltaTime;
            if (crossfade < crossfadeSeconds)
                return;

            // 교대 — 새로 띄운 쪽이 이제 본 소스다.
            crossfade = -1f;
            source.Stop();
            source.volume = 0f;
            (source, loopSource) = (loopSource, source);
            return;
        }

        if (stopping || !source.isPlaying)
        {
            // 프레임이 크게 튀어 루프 지점을 지나쳐 곡이 끝났을 수 있다. 그때는
            // 크로스페이드 없이 루프 시작으로 되돌린다 — 무음으로 남는 것보다 낫다.
            if (!stopping && clip != null && !waitingForFirstInput)
                RestartAtLoopStart();
            return;
        }

        if (source.time < loopEndSeconds - Mathf.Max(crossfadeSeconds, 0.01f))
            return;

        AudioSource next = EnsureLoopSource();
        next.clip = clip;
        next.loop = false;
        next.timeSamples = Mathf.Clamp(
            (int)(loopStartSeconds * clip.frequency), 0, clip.samples - 1);
        next.volume = 0f;
        next.Play();
        crossfade = 0f;
    }

    void RestartAtLoopStart()
    {
        source.timeSamples = Mathf.Clamp(
            (int)(loopStartSeconds * clip.frequency), 0, clip.samples - 1);
        source.Play();
    }

    /// <summary>
    /// 크로스페이드 중에는 <b>equal-gain(선형)</b> 으로 두 소스에 나눠 준다. 위 클래스
    /// 주석의 이유로 equal-power 를 쓰면 이음매가 커진다.
    /// </summary>
    void ApplyVolume()
    {
        if (crossfade >= 0f && crossfadeSeconds > 0f && loopSource != null)
        {
            float t = Mathf.Clamp01(crossfade / crossfadeSeconds);
            source.volume = master * (1f - t);
            loopSource.volume = master * t;
            return;
        }

        source.volume = master;
        if (loopSource != null && !loopSource.isPlaying)
            loopSource.volume = 0f;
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
