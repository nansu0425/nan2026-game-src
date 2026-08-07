using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 3D 원샷 효과음의 <b>유일한 출구</b>. 위치 하나와 클립 하나를 받아 그 자리에서
/// 한 번 울린다.
///
/// <para><b>왜 적마다 <see cref="AudioSource"/> 를 두지 않는가</b> — 동시 40마리
/// (§6-5)가 전제다. 마리당 상주시키면 스폰 비용이 늘고, 무엇보다 <b>죽어서 풀로
/// 돌아가는 순간 재생 중이던 소리가 같이 잘린다</b>(사망음이 사망 연출과 함께
/// 사라진다). 소리를 낸 쪽과 소리의 수명을 끊어 두면 그 문제가 아예 없다.</para>
///
/// <para><b>핵심은 보이스 상한을 <see cref="SfxCategory"/> 별로 따로 두는 것이다.</b>
/// 광역기 한 방에 여덟이 죽는 것이 기본인 게임이라, 들어오는 소리를 전부 내면
/// 발성이 서로 뭉개지고 정작 들려야 할 돌진 경고가 묻힌다. 종류마다 예산을 나눠
/// 주면 <b>물량감은 물리음이 전달하고, 발성은 한둘만 나가고, 신호는 무슨 일이 있어도
/// 나간다.</b></para>
///
/// <para><b>프리팹도 Resources 도 쓰지 않는다</b> — 여기서 만드는 것은
/// <see cref="AudioSource"/> 뿐이라 에디터에서 준비할 것이 없다.</para>
/// </summary>
public static class SfxPlayer
{
    /// <summary>
    /// 보이스 총수. 프로젝트의 <c>Real Voice Count</c> 가 32(Unity 기본)이고 플레이어·
    /// UI·BGM 몫을 남겨야 하므로 적에게는 그 절반을 준다.
    /// </summary>
    const int VoiceCount = 16;

    /// <summary>
    /// 같은 클립이 이 시간 안에 다시 울리지 않는다(초).
    ///
    /// <para><b>카테고리 상한과는 다른 문제를 막는다.</b> 이쪽은 <b>완전히 같은
    /// 파형</b>이 같은 프레임에 겹치는 경우다 — E 스킬로 여덟을 때리면 위상까지 맞아
    /// 진폭이 여덟 배가 되고, 소리가 커지는 것이 아니라 클리핑으로 <b>지직거린다</b>.
    /// 카테고리 상한을 넉넉히 준 <see cref="SfxCategory.Impact"/> 에서도 이건 따로
    /// 막아야 한다.</para>
    /// </summary>
    const float SameClipCooldown = 0.05f;

    /// <summary>
    /// 이 거리까지는 감쇠가 없다(m). 근접 교전(사거리 1.2~1.6m)은 전부 이 안이다.
    ///
    /// <para>⚠ <b><see cref="AudioListenerRig"/> 가 씬에 있다는 전제다.</b> 리스너가
    /// 카메라에 붙어 있는 씬에서는 기준점이 <b>플레이어에서 항상 17.6m 떨어진
    /// 상공</b>이라 모든 소리가 최대 거리 밖으로 밀려난다. 리그를 안 넣은 씬이
    /// 조용해지는 것은 정상이며, 그것이 "리그가 빠졌다"는 신호다.</para>
    /// </summary>
    const float MinDistance = 3f;

    /// <summary>이 거리부터는 안 들린다(m). 어그로 반경이 8m 이므로 교전 중인 적은
    /// 전부 한참 안쪽이고, 이 값은 아직 안 깨어난 먼 구역을 자른다.</summary>
    const float MaxDistance = 35f;

    /// <summary>카테고리 하나의 예산.</summary>
    readonly struct Policy
    {
        /// <summary>동시에 울릴 수 있는 개수.</summary>
        public readonly int Limit;

        /// <summary>이 종류가 다시 울리기까지의 최소 간격(초). 0 이면 제한 없음.</summary>
        public readonly float Cooldown;

        /// <summary>
        /// 상한을 넘었을 때 <b>새 소리를 버릴지</b>(true), <b>가장 오래된 것을
        /// 뺏을지</b>(false).
        ///
        /// <para>발성은 버린다 — 뺏으면 먼저 죽은 적의 신음이 <b>중간에 뚝 끊기고</b>
        /// 그것이 겹치는 것보다 더 티가 난다. 물리음은 뺏는다 — 짧아서 잘려도
        /// 안 들리고, 방금 때린 것이 안 나는 쪽이 훨씬 나쁘다.</para>
        /// </summary>
        public readonly bool DropWhenFull;

        /// <summary>
        /// <see cref="AudioSource.priority"/> 규약 그대로 <b>작을수록 중요</b>.
        /// 보이스가 전부 사용 중일 때 누구를 뺏을 수 있는지도 이 값으로 정한다.
        /// </summary>
        public readonly int Priority;

        public Policy(int limit, float cooldown, bool dropWhenFull, int priority)
        {
            Limit = limit;
            Cooldown = cooldown;
            DropWhenFull = dropWhenFull;
            Priority = priority;
        }
    }

    /// <summary>
    /// 종류별 예산.
    ///
    /// <para><b>합(3+2+6+4=15)이 <see cref="VoiceCount"/>(16)보다 작은 것은 의도한
    /// 것이다.</b> 모든 종류가 동시에 상한까지 차도 보이스가 한 칸 남으므로, 종류끼리
    /// 서로를 굶기는 상황이 <b>구조적으로 일어나지 않는다</b> — 특히
    /// <see cref="SfxCategory.Signal"/> 이 자리를 못 얻는 경우가 없다는 것이 여기서
    /// 보장된다. <see cref="Acquire"/> 의 ③(다른 종류에서 뺏기)은 그래서 평소에는
    /// 안 쓰이며, 이 값들을 나중에 올렸을 때를 위한 안전망이다.</para>
    ///
    /// <para>상한을 올릴 때는 합이 16 을 넘지 않게 하거나, 넘긴다면 ③이 실제로
    /// 동작한다는 것을 알고 넘길 것.</para>
    /// </summary>
    static readonly Dictionary<SfxCategory, Policy> Policies = new()
    {
        // 절대 버리지 않는다(DropWhenFull=false) + 최우선. 상한 3 은 겹침 방지용이지
        // 거르기 위한 것이 아니다 — 넘치면 가장 오래된 포효를 뺏어서라도 낸다.
        [SfxCategory.Signal] = new Policy(3, 0f, false, 0),

        // 250ms 쿨다운이 "같은 프레임에 여덟이 죽어도 발성은 하나"를 만든다.
        // 클립이 0.7~1.1초라 상한 2 와 함께 걸려 최대 둘까지만 겹친다.
        [SfxCategory.Vocal] = new Policy(2, 0.25f, true, 100),

        // ⚠ 물리음에 쿨다운을 주면 안 된다(2026-07-30, 실측으로 확인). 한 프레임
        // 안에서는 Time.unscaledTime 이 흐르지 않으므로, 아무리 작은 값이라도
        // <b>같은 프레임의 두 번째 임팩트부터 전부 막힌다</b> — 여덟이 동시에
        // 죽었는데 "퍽" 이 한 번만 나서 물량감이 통째로 사라진다. 쿨다운은 "시간에
        // 걸친 반복"을 막는 장치지 "동시 발생"을 막는 장치가 아니다.
        //
        // 물리음의 밀도 조절은 ① 상한 6 과 ② SameClipCooldown(같은 파형이 위상까지
        // 맞아 찢어지는 것만 막음)이 맡는다. 서로 다른 클립은 자유롭게 겹친다.
        [SfxCategory.Impact] = new Policy(6, 0f, false, 128),
        [SfxCategory.Action] = new Policy(4, 0f, false, 160),

        // 상한 1 + DropWhenFull — 하나가 울리는 동안 새 발사음은 버린다. 여럿이
        // 동시에 쏴도 트왱은 하나만. 상한 1 이면 "가장 오래된 것을 뺏기"가 아니라
        // "새 것을 버리기"라야 먼저 시작한 소리가 끝까지 난다.
        [SfxCategory.Bow] = new Policy(1, 0f, true, 150),

        // 돌진 팔 소리도 같은 규칙(동시 하나). 발사음과 별도 예산이라 서로 안 막는다.
        [SfxCategory.ChargeMotion] = new Policy(1, 0f, true, 140),
    };

    /// <summary>
    /// <see cref="SfxCategory.Vocal"/> 과 <see cref="SfxCategory.Signal"/> 은 둘 다
    /// <b>생물의 목소리</b>다(신음·비명·포효). 한 마리에는 목이 하나뿐이라, 같은
    /// 개체가 이미 목소리를 내는 중이면 새 목소리는 <b>내보내지 않는다</b> — 발견
    /// 발성이 울리는 동안 돌진 포효가 끼어들지 않고, 먼저 시작한 소리가 끝까지 난다.
    /// 타격·동작음은 목소리가 아니므로 여기 해당하지 않는다(겹쳐도 자연스럽다).
    /// </summary>
    static bool IsVoice(SfxCategory category) =>
        category == SfxCategory.Vocal || category == SfxCategory.Signal;

    sealed class Voice
    {
        public AudioSource Source;
        public SfxCategory Category;

        /// <summary>실제 시간 기준 재생 시작 시각. 누구를 뺏을지 고를 때 쓴다.</summary>
        public float StartedAt;

        /// <summary>
        /// 이 목소리를 낸 개체의 식별자(보통 <see cref="Object.GetInstanceID"/>).
        /// 0 이면 주인 없음(위치만 있는 소리). 같은 주인이 이미 목소리를 내고 있는지
        /// 판별하는 데 쓴다 — <see cref="IsVoice"/> 참조.
        /// </summary>
        public int OwnerId;
    }

    static Voice[] voices;

    /// <summary>클립별 마지막 재생 시각(인스턴스 ID → 시각).</summary>
    static readonly Dictionary<int, float> lastClipAt = new();

    /// <summary>카테고리별 마지막 재생 시각.</summary>
    static readonly Dictionary<SfxCategory, float> lastCategoryAt = new();

    /// <summary>
    /// <paramref name="clip"/> 을 <paramref name="position"/> 에서 한 번 울린다.
    /// 클립이 없거나 예산이 다 찼으면 <b>조용히 아무 일도 하지 않는다</b> — 소리는
    /// 게임을 멈출 이유가 아니다.
    /// </summary>
    /// <param name="category">
    /// 예산을 가르는 기준. <b>기본값을 두지 않았다</b> — 새 소리를 붙이는 사람이
    /// "이건 안 들려도 되는가"를 한 번은 생각하게 하려는 것이다.
    /// </param>
    /// <param name="pitch">
    /// 기준 피치. 1 보다 낮추면 무거워진다. <b>WebGL 에서 쓸 수 있는 거의 유일한
    /// 톤 손잡이다</b> — 그쪽 AudioMixer 는 볼륨 외에 아무것도 지원하지 않는다.
    /// </param>
    /// <param name="pitchJitter">
    /// 피치를 ±이 비율만큼 흔든다. 없으면 반복이 기계음으로 들린다.
    /// </param>
    /// <param name="ownerId">
    /// 이 소리를 낸 개체의 식별자(보통 <c>gameObject.GetInstanceID()</c>). 목소리
    /// 종류(<see cref="IsVoice"/>)에서만 의미가 있다 — <b>같은 개체가 이미 목소리를
    /// 내는 중이면 이 소리는 나가지 않는다</b>(먼저 시작한 목소리가 끝까지 난다).
    /// 0(기본)이면 개체 추적 없음.
    /// </param>
    /// <param name="interruptOwnVoice">
    /// 이 개체가 목소리를 내는 중이라도 그것을 <b>끊고 나갈지</b>. 반드시 들려야
    /// 하는 플레이어 스킬 음성과 사망음은 <c>true</c> 다. 피격음을 비롯한 나머지
    /// 목소리는 <c>false</c> 라, 울리는 중인 목소리를 밀어내지 않고 조용히 양보한다.
    /// </param>
    public static void Play(
        AudioClip clip, Vector3 position, SfxCategory category,
        float volume = 1f, float pitch = 1f, float pitchJitter = 0.08f,
        int ownerId = 0, bool interruptOwnVoice = false)
    {
        if (clip == null || volume <= 0f)
            return;

        EnsureVoices();

        Policy policy = Policies[category];
        float now = Time.unscaledTime;

        // ① 같은 클립이 겹치는 것을 막는다 — 종류에 따라 강도가 다르다.
        if (IsVoice(category))
        {
            // 음성은 <b>끝날 때까지</b> 같은 클립을 다시 내지 않는다. 같은 비명·신음이
            // 겹치면 "여러 마리"가 아니라 "소리가 뭉갠 것"으로 들린다 — 목소리에서
            // 특히 심하다. 서로 다른 개체가 같은 클립을 쓰더라도 하나만 울린다.
            if (IsClipPlaying(clip))
                return;
        }
        else
        {
            // 물리·동작음은 겹쳐야 물량감이 난다. 여기서 막는 것은 <b>같은 프레임에
            // 위상까지 맞아 진폭이 배가되어 찢어지는</b> 경우뿐이다(짧은 쿨다운).
            if (lastClipAt.TryGetValue(clip.GetInstanceID(), out float clipAt) &&
                now - clipAt < SameClipCooldown)
            {
                return;
            }
        }

        float resolvedPitch = Mathf.Max(
            0.01f,
            pitch + Random.Range(-pitchJitter, pitchJitter));

        // ② 같은 개체의 목소리 하나 규칙. 이 개체가 이미 목소리를 내고 있으면 —
        //    발견 발성이 울리는 도중에 돌진 포효가 오는 경우처럼 — <b>새 목소리를
        //    내보내지 않는다</b>. 먼저 시작한 목소리가 끝까지 나는 쪽이 자연스럽다.
        //    예외는 반드시 들려야 하는 플레이어 스킬 음성과 사망음
        //    (interruptOwnVoice)이다. 반대로 이들이 재생 중일 때 피격음은 양보한다.
        if (IsVoice(category) && ownerId != 0)
        {
            Voice mine = FindPlayingVoiceOfOwner(ownerId);
            if (mine != null)
            {
                if (!interruptOwnVoice)
                    return;

                StartVoice(mine, clip, position, category, policy, now, ownerId,
                           Mathf.Min(1f, volume), resolvedPitch);
                return;
            }
        }

        // ③ 종류별 최소 간격. 광역 사망이 하나로 모이는 것이 여기서 일어난다.
        if (policy.Cooldown > 0f &&
            lastCategoryAt.TryGetValue(category, out float catAt) &&
            now - catAt < policy.Cooldown)
        {
            return;
        }

        Voice voice = Acquire(category, policy, now);
        if (voice == null)
            return;

        float layeredVolume = Mathf.Min(2f, volume);
        StartVoice(
            voice,
            clip,
            position,
            category,
            policy,
            now,
            ownerId,
            Mathf.Min(1f, layeredVolume),
            resolvedPitch);

        float remainingVolume = layeredVolume - 1f;
        if (remainingVolume <= 0f || IsVoice(category))
            return;

        Voice layer = Acquire(category, policy, now);
        if (layer == null || layer == voice)
            return;

        StartVoice(
            layer,
            clip,
            position,
            category,
            policy,
            now,
            ownerId,
            remainingVolume,
            resolvedPitch);
    }

    /// <summary>
    /// <paramref name="ownerId"/> 가 <b>지금 재생 중인</b> 목소리를 하나 찾는다. 없으면
    /// <c>null</c>. 타격·동작음은 목소리가 아니므로 건너뛴다.
    /// </summary>
    /// <summary>
    /// <paramref name="ownerId"/> 가 <b>지금 내고 있는 모든 소리를 즉시 끊는다</b>.
    /// 적이 죽는 순간 부른다 — 돌진 중 죽으면 돌진 팔 소리가, 발견 직후 죽으면 포효가
    /// 시체 없이 계속 나면 안 된다.
    ///
    /// <para>죽는 소리·죽는 타격음은 이 호출 <b>뒤에</b> 재생되므로 끊기지 않는다
    /// (<see cref="EnemyAudio"/>). <paramref name="ownerId"/> 0(주인 없는 소리)은
    /// 건드리지 않는다 — 벽에 박힌 화살 소리처럼 적의 몸과 무관한 것은 살려 둔다.</para>
    /// </summary>
    public static void StopOwner(int ownerId)
    {
        if (voices == null || ownerId == 0)
            return;

        foreach (Voice voice in voices)
        {
            if (voice.OwnerId == ownerId && voice.Source.isPlaying)
                voice.Source.Stop();
        }
    }

    /// <summary>
    /// 이 클립이 <b>지금 어느 보이스에서든 재생 중</b>인가. 음성이 끝나기 전에 같은
    /// 클립이 다시 나가는 것을 막는 데 쓴다.
    /// </summary>
    static bool IsClipPlaying(AudioClip clip)
    {
        foreach (Voice voice in voices)
        {
            if (voice.Source.clip == clip && voice.Source.isPlaying)
                return true;
        }
        return false;
    }

    static Voice FindPlayingVoiceOfOwner(int ownerId)
    {
        foreach (Voice voice in voices)
        {
            if (voice.OwnerId == ownerId && IsVoice(voice.Category) &&
                voice.Source.isPlaying)
            {
                return voice;
            }
        }
        return null;
    }

    static void StartVoice(
        Voice voice, AudioClip clip, Vector3 position, SfxCategory category,
        Policy policy, float now, int ownerId,
        float volume, float resolvedPitch)
    {
        lastClipAt[clip.GetInstanceID()] = now;
        lastCategoryAt[category] = now;

        voice.Category = category;
        voice.StartedAt = now;
        voice.OwnerId = ownerId;

        AudioSource source = voice.Source;
        source.Stop();
        source.transform.position = position;
        source.clip = clip;
        source.volume = Mathf.Clamp01(volume);
        source.priority = policy.Priority;

        // ⚠ 0 이하는 WebGL 에서 재생되지 않는다(양수 피치만 지원).
        source.pitch = resolvedPitch;
        source.Play();
    }

    /// <summary>
    /// 이 소리를 낼 보이스를 고른다. 못 고르면 <c>null</c>(= 이번엔 울리지 않는다).
    /// </summary>
    static Voice Acquire(SfxCategory category, Policy policy, float now)
    {
        // ① 이 종류가 이미 상한까지 차 있는가.
        int playing = 0;
        Voice oldestInCategory = null;
        Voice idle = null;

        foreach (Voice voice in voices)
        {
            if (!voice.Source.isPlaying)
            {
                idle ??= voice;
                continue;
            }

            if (voice.Category != category)
                continue;

            playing++;
            if (oldestInCategory == null || voice.StartedAt < oldestInCategory.StartedAt)
                oldestInCategory = voice;
        }

        if (playing >= policy.Limit)
        {
            // 발성은 여기서 버린다. 나머지는 자기 종류 중 가장 오래된 것을 재사용해
            // 예산을 넘기지 않는다.
            return policy.DropWhenFull ? null : oldestInCategory;
        }

        // ② 노는 보이스가 있으면 그것.
        if (idle != null)
            return idle;

        // ③ 전부 사용 중 — <b>나보다 덜 중요하거나 같은 것</b> 중 가장 오래된 것을
        //    뺏는다. 이 규칙 하나로 돌진 경고(Signal, 우선순위 0)는 언제나 자리를
        //    얻고, 반대로 잡몹 스윙(Action)은 경고를 밀어내지 못한다.
        Voice victim = null;
        foreach (Voice voice in voices)
        {
            if (Policies[voice.Category].Priority < policy.Priority)
                continue;

            if (victim == null || voice.StartedAt < victim.StartedAt)
                victim = voice;
        }

        return victim;
    }

    static void EnsureVoices()
    {
        if (voices != null && voices[0].Source != null)
            return;

        GameObject root = new("SfxPlayer");
        Object.DontDestroyOnLoad(root);

        voices = new Voice[VoiceCount];
        for (int index = 0; index < VoiceCount; index++)
        {
            GameObject child = new($"Voice{index}");
            child.transform.SetParent(root.transform, false);

            AudioSource source = child.AddComponent<AudioSource>();
            source.playOnAwake = false;

            // 완전한 3D. 0 이면 화면 반대쪽 적의 소리가 정중앙에서 난다.
            source.spatialBlend = 1f;

            // 선형 감쇠 — 기본값인 로그 감쇠는 minDistance 를 넘는 순간 급격히 죽어서
            // 화면 안에 있는데 안 들리는 적이 생긴다.
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = MinDistance;
            source.maxDistance = MaxDistance;

            // 도플러는 끈다. 초속 12m 로 돌진하는 적의 소리가 음정이 변한 채 지나가면
            // 효과가 아니라 고장으로 들린다.
            source.dopplerLevel = 0f;

            voices[index] = new Voice { Source = source };
        }
    }

    /// <summary>
    /// "Enter Play Mode Options" 로 도메인 리로드를 끄면 static 이 이전 플레이의
    /// 파괴된 인스턴스를 물고 있다(<see cref="HitImpactVfx"/> 와 같은 이유).
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        voices = null;
        lastClipAt.Clear();
        lastCategoryAt.Clear();
    }
}
