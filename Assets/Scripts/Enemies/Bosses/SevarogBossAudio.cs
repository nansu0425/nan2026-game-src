using UnityEngine;

/// <summary>
/// Plays damage feedback audio for the boss. Regular enemies receive the same
/// behavior from <see cref="EnemyAudio"/>, but the boss intentionally owns an
/// independent controller and therefore needs its own health-event adapter.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(EnemyHealth))]
[RequireComponent(typeof(SevarogBossController))]
public sealed class SevarogBossAudio : MonoBehaviour
{
    EnemyHealth health;
    SevarogBossController controller;

    SevarogBossMinionSummoner minionSummoner;
    AudioSource sustainedSource;
    AudioSource summonSource;

    /// <summary>
    /// 보스 발성 전용. 한 번에 하나만 나가므로 새 발성이 이전 발성을 끊는다 —
    /// 카운터 준비 중에 카운터를 맞으면 준비 발성이 잘리고 그로기 발성이 나야
    /// 한다는 규칙이 이 단일 소스로 자연히 성립한다.
    /// </summary>
    AudioSource vocalSource;
    AudioSource[] offsetOneShotSources;
    int nextOffsetSource;
    float summonStopAt = -1f;
    float summonBaseVolume;

    /// <summary>돌진 발성을 예비→발진 전이 프레임에 한 번만 내기 위한 기억.</summary>
    bool wasLongChargePreparing;


    const float SummonFadeSeconds = 0.25f;

    SevarogBossPatternSfxSet PatternSfx =>
        controller != null && controller.Definition != null
            ? controller.Definition.patternSfx
            : null;
    Collider bodyCollider;

    EnemySfxSet Sfx => controller != null && controller.Definition != null
        ? controller.Definition.sfx
        : null;

    Vector3 Origin => bodyCollider != null
        ? bodyCollider.bounds.center
        : transform.position + Vector3.up * 1.6f;

    void Awake()
    {
        health = GetComponent<EnemyHealth>();
        controller = GetComponent<SevarogBossController>();
        bodyCollider = GetComponent<Collider>();
        minionSummoner = GetComponent<SevarogBossMinionSummoner>();
        sustainedSource = CreateLocalSource("Boss Pattern Sustained Audio");
        summonSource = CreateLocalSource("Boss Summon Sustained Audio");
        vocalSource = CreateLocalSource("Boss Vocal Audio");
        offsetOneShotSources = new[]
        {
            CreateLocalSource("Boss Pattern Offset Audio 1"),
            CreateLocalSource("Boss Pattern Offset Audio 2"),
        };
    }

    void OnEnable()
    {
        health.Damaged += OnDamaged;
        health.Died += OnDied;
        controller.PatternStarted += OnPatternStarted;
        controller.PatternImpact += OnPatternImpact;
        controller.StateChanged += OnStateChanged;
        controller.CounterWindowChanged += OnCounterWindowChanged;
        controller.LongChargeSwingStarted += OnLongChargeSwingStarted;
        controller.WeaponSwingStarted += OnWeaponSwingStarted;
        if (minionSummoner != null)
            minionSummoner.MinionEmergenceStarted += OnMinionEmergenceStarted;
    }

    void OnDisable()
    {
        health.Damaged -= OnDamaged;
        health.Died -= OnDied;
        controller.PatternStarted -= OnPatternStarted;
        controller.PatternImpact -= OnPatternImpact;
        controller.StateChanged -= OnStateChanged;
        controller.CounterWindowChanged -= OnCounterWindowChanged;
        controller.LongChargeSwingStarted -= OnLongChargeSwingStarted;
        controller.WeaponSwingStarted -= OnWeaponSwingStarted;
        if (minionSummoner != null)
            minionSummoner.MinionEmergenceStarted -= OnMinionEmergenceStarted;
        StopAllPatternAudio();
    }

    void Update()
    {
        if (controller != null &&
            controller.CurrentPattern ==
                SevarogBossController.Pattern.LongCharge &&
            !controller.IsLongChargePreparing)
        {
            StopSustained();
        }

        UpdateLongChargeVocal();
        UpdateSummonAudio();
    }

    /// <summary>
    /// 인트로 애니메이션 이벤트(망치를 잡는 프레임)가 부른다 —
    /// <see cref="SevarogBossAnimationRelay.SpawnVocal"/>.
    /// </summary>
    public void PlaySpawnVocal()
    {
        PlayVocal(PatternSfx?.spawnVocal);
    }

    /// <summary>
    /// 예비가 끝나고 실제로 튀어 나가는 그 프레임에 돌진 발성을 낸다. 컨트롤러에
    /// 전이 이벤트가 없으므로 상태를 관찰한다.
    /// </summary>
    void UpdateLongChargeVocal()
    {
        if (controller == null)
            return;

        bool preparing = controller.IsLongChargePreparing;
        if (wasLongChargePreparing && !preparing &&
            controller.IsLongChargeMoving)
        {
            PlayVocal(PatternSfx?.longChargeDashVocal);
        }
        wasLongChargePreparing = preparing;
    }

    public void BeginTripleDonutCharge()
    {
        StartSustained(PatternSfx?.counterGroundCharge);
    }

    public void PlayDonutBurst(int zeroBasedIndex)
    {
        StopSustained();
        Play(
            PatternSfx?.GetDonutBurst(zeroBasedIndex),
            transform.position,
            SfxCategory.Impact);
    }

    public void PlayBlackSmokeFall(Vector3 position)
    {
        Play(PatternSfx?.blackSmokeFall, position, SfxCategory.Action);
    }

    public void PlayBlackSmokeImpact(Vector3 position)
    {
        Play(PatternSfx?.blackSmokeImpact, position, SfxCategory.Impact);
    }

    void OnDamaged(EnemyHealth _, DamageInfo info)
    {
        if (info.SuppressHitAudio)
            return;

        Play(
            GetHitEntry(info),
            info.HasContact ? info.HitPoint : Origin,
            SfxCategory.Impact);
        if (!info.SuppressHitVocal)
            PlayVocalIfIdle(PatternSfx?.hitVocal);
    }

    void OnDied(EnemyHealth _, DamageInfo info)
    {
        StopAllPatternAudio();
        SfxPlayer.StopOwner(gameObject.GetInstanceID());
        if (!info.SuppressHitAudio)
        {
            Play(
                GetHitEntry(info),
                info.HasContact ? info.HitPoint : Origin,
                SfxCategory.Impact);
        }

        Play(Sfx?.death, Origin, SfxCategory.Vocal, true);
    }

    EnemySfxSet.Entry GetHitEntry(DamageInfo info) => info.Type switch
    {
        DamageType.Fire => Sfx?.fireHit,
        DamageType.Lightning => Sfx?.lightningHit,
        _ => Sfx?.hit,
    };

    void Play(
        EnemySfxSet.Entry entry,
        Vector3 position,
        SfxCategory category,
        bool interruptOwnVoice = false)
    {
        if (entry == null ||
            entry.chance < 1f && Random.value > entry.chance)
        {
            return;
        }

        AudioClip clip = entry.Pick();
        if (clip == null)
            return;

        SfxPlayer.Play(
            clip,
            position,
            category,
            entry.volume,
            entry.pitch,
            entry.pitchJitter,
            gameObject.GetInstanceID(),
            interruptOwnVoice);
    }

    AudioSource CreateLocalSource(string sourceName)
    {
        GameObject sourceObject = new(sourceName);
        sourceObject.transform.SetParent(transform, false);
        AudioSource source = sourceObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.minDistance = 3f;
        source.maxDistance = 35f;
        source.dopplerLevel = 0f;
        return source;
    }

    void StartSustained(
        EnemySfxSet.Entry entry,
        float startSeconds = 0f)
    {
        StopSustained();
        if (!TryResolve(entry, out AudioClip clip, out float pitch))
            return;

        sustainedSource.clip = clip;
        sustainedSource.volume = Mathf.Clamp01(entry.volume);
        sustainedSource.pitch = pitch;
        sustainedSource.time = ClampStartSeconds(clip, startSeconds);
        sustainedSource.Play();
    }

    void PlayOffset(EnemySfxSet.Entry entry, float startSeconds)
    {
        if (!TryResolve(entry, out AudioClip clip, out float pitch))
            return;

        AudioSource source = offsetOneShotSources[nextOffsetSource];
        nextOffsetSource = (nextOffsetSource + 1) % offsetOneShotSources.Length;
        source.Stop();
        source.clip = clip;
        source.volume = Mathf.Clamp01(entry.volume);
        source.pitch = pitch;
        source.time = ClampStartSeconds(clip, startSeconds);
        source.Play();
    }

    bool TryResolve(
        EnemySfxSet.Entry entry,
        out AudioClip clip,
        out float resolvedPitch,
        bool ignoreChance = false)
    {
        clip = null;
        resolvedPitch = 1f;
        if (entry == null ||
            !ignoreChance && entry.chance < 1f && Random.value > entry.chance)
        {
            return false;
        }

        clip = entry.Pick();
        if (clip == null)
            return false;

        resolvedPitch = Mathf.Max(
            0.01f,
            entry.pitch + Random.Range(-entry.pitchJitter, entry.pitchJitter));
        return true;
    }

    void StopSustained()
    {
        if (sustainedSource != null)
        {
            sustainedSource.Stop();
            sustainedSource.clip = null;
        }
    }

    void StopOffsetOneShot()
    {
        if (offsetOneShotSources == null)
            return;

        foreach (AudioSource source in offsetOneShotSources)
        {
            if (source == null)
                continue;
            source.Stop();
            source.clip = null;
        }
    }

    void StopAllPatternAudio()
    {
        StopSustained();
        StopOffsetOneShot();
        StopSummonAudio();
        StopVocal();
    }

    /// <summary>
    /// 발성을 시작한다. 이전 발성은 무조건 끊긴다 — 보스는 입이 하나다.
    /// </summary>
    void PlayVocal(EnemySfxSet.Entry entry, bool ignoreChance = false)
    {
        if (vocalSource == null ||
            !TryResolve(entry, out AudioClip clip, out float pitch,
                ignoreChance))
        {
            // 확률에 걸러졌거나 클립이 없다 — 나던 발성을 끊지 않는다.
            return;
        }

        StopVocal();

        vocalSource.clip = clip;
        vocalSource.volume = Mathf.Clamp01(entry.volume);
        vocalSource.pitch = pitch;
        vocalSource.time = 0f;
        vocalSource.Play();
    }

    /// <summary>
    /// 다른 발성이 나고 있지 않을 때만 낸다. 피격 신음이 패턴 예고 발성을 끊으면
    /// 플레이어가 <b>다음 공격의 단서를 잃는다</b> — 신음은 버려도 되는 정보다.
    /// </summary>
    void PlayVocalIfIdle(EnemySfxSet.Entry entry)
    {
        if (vocalSource != null && vocalSource.isPlaying)
            return;
        PlayVocal(entry);
    }

    void StopVocal()
    {
        if (vocalSource == null)
            return;
        vocalSource.Stop();
        vocalSource.clip = null;
    }

    void OnPatternStarted(SevarogBossController.Pattern pattern)
    {
        StopSustained();
        StopOffsetOneShot();

        switch (pattern)
        {
            case SevarogBossController.Pattern.LongCharge:
                StartSustained(
                    PatternSfx?.hammerGrowCharge,
                    PatternSfx != null
                        ? PatternSfx.hammerGrowChargeStartSeconds
                        : 0f);
                PlayVocal(PatternSfx?.longChargePrepVocal);
                break;
            case SevarogBossController.Pattern.SummonMinions:
                StartSummonAudio();
                PlayVocal(PatternSfx?.summonVocal);
                break;
            // 장판 계열은 한 소리로 묶는다 — 바닥을 봐야 한다는 같은 신호다.
            case SevarogBossController.Pattern.TripleDonut:
            case SevarogBossController.Pattern.SoulSiphon:
            case SevarogBossController.Pattern.CounterCast:
                PlayVocal(PatternSfx?.areaSkillVocal);
                break;
        }
    }

    void OnPatternImpact(SevarogBossController.Pattern pattern)
    {
        switch (pattern)
        {
            case SevarogBossController.Pattern.CounterCast:
                StopSustained();
                Play(
                    PatternSfx?.GetDonutBurst(Random.Range(0, 3)),
                    transform.position,
                    SfxCategory.Impact);
                break;
        }
    }

    void OnStateChanged(SevarogBossController.BossState state)
    {
        if (state == SevarogBossController.BossState.CounterWindow)
        {
            EnemySfxSet.Entry charge =
                controller.CurrentPattern ==
                    SevarogBossController.Pattern.CounterCast
                    ? PatternSfx?.counterGroundCharge
                    : PatternSfx?.hammerGrowCharge;
            float startSeconds = controller.CurrentPattern ==
                SevarogBossController.Pattern.CounterDash && PatternSfx != null
                ? PatternSfx.hammerGrowChargeStartSeconds
                : 0f;
            StartSustained(charge, startSeconds);
            // 망치를 키우는 구간이 곧 카운터 근접(F2)의 준비다.
            if (controller.CurrentPattern ==
                SevarogBossController.Pattern.CounterDash)
            {
                PlayVocal(PatternSfx?.counterChargeVocal);
            }
            return;
        }

        // 등장 발성은 여기서 내지 않는다 — 인트로 클립의 애니메이션 이벤트가
        // 망치를 잡는 프레임에 PlaySpawnVocal 을 부른다.
        //
        // 다만 지면이 열리는 소리는 인트로가 시작되는 순간부터 깔린다. 소환진이
        // 열릴 때와 같은 소리를 쓴다 — 같은 "땅이 열린다" 신호이기 때문이다.
        if (state == SevarogBossController.BossState.Intro)
            Play(PatternSfx?.summonPortalOpen, Origin, SfxCategory.Action);

        // 카운터에 맞아 그로기로 들어가는 순간. PlayVocal 이 준비 발성을 끊는다.
        if (state == SevarogBossController.BossState.GroggyStart)
            PlayVocal(PatternSfx?.stunnedVocal);

        if (state == SevarogBossController.BossState.Dead ||
            state == SevarogBossController.BossState.GroggyStart ||
            state == SevarogBossController.BossState.Dormant ||
            state == SevarogBossController.BossState.Recovering)
        {
            StopSustained();
        }

        if (state == SevarogBossController.BossState.Dead ||
            state == SevarogBossController.BossState.Dormant)
        {
            StopVocal();
        }
    }

    void OnCounterWindowChanged(bool open)
    {
        if (open)
        {
            Play(
                PatternSfx?.counterStart,
                Origin,
                SfxCategory.Signal);
            return;
        }

        StopSustained();
    }

    void OnLongChargeSwingStarted(int zeroBasedIndex)
    {
        PlayOffset(
            PatternSfx?.GetMeleeSwing(zeroBasedIndex),
            PatternSfx != null
                ? PatternSfx.GetMeleeSwingStartSeconds(zeroBasedIndex)
                : 0f);
    }

    void OnMinionEmergenceStarted(int zeroBasedIndex, Vector3 position)
    {
        if (zeroBasedIndex == 0 && summonSource != null && summonSource.isPlaying)
        {
            float duration = controller != null && controller.Definition != null
                ? controller.Definition.minionEmergenceDuration
                : 0f;
            summonStopAt = Time.time + Mathf.Max(0f, duration);
        }

        EnemySfxSet.Entry[] entries = PatternSfx?.summonGroundEmerges;
        if (entries == null || entries.Length == 0)
            return;

        Play(
            entries[zeroBasedIndex % entries.Length],
            position,
            SfxCategory.Action);
    }

    void OnWeaponSwingStarted()
    {
        if (PatternSfx == null)
            return;

        switch (controller.CurrentPattern)
        {
            case SevarogBossController.Pattern.MeleeCombo:
                int hitIndex = controller.MeleeComboHitIndex;
                PlayOffset(
                    PatternSfx.GetMeleeSwing(hitIndex),
                    PatternSfx.GetMeleeSwingStartSeconds(hitIndex));
                // 1·2·3타 순서대로. 매 타 나면 지치므로 항목의 chance 로 거른다.
                PlayVocal(PatternSfx.GetAttackVocal(hitIndex));
                break;
            case SevarogBossController.Pattern.DashSwing:
                PlayOffset(
                    PatternSfx.meleeSwing1,
                    PatternSfx.meleeSwing1StartSeconds);
                // 단발이라 겹쳐 지칠 일이 없다 — 확률로 거르지 않고 항상 낸다.
                PlayVocal(PatternSfx.attackVocal1, ignoreChance: true);
                break;
            case SevarogBossController.Pattern.CounterDash:
                if (!controller.IsCounterDashReleasing)
                    return;
                StopSustained();
                PlayOffset(
                    PatternSfx.counterSwing,
                    PatternSfx.counterSwingStartSeconds);
                break;
        }
    }

    void StartSummonAudio()
    {
        StopSummonAudio();
        if (!TryResolve(
                PatternSfx?.summonPortalOpen,
                out AudioClip clip,
                out float pitch))
        {
            return;
        }

        summonBaseVolume = Mathf.Clamp01(PatternSfx.summonPortalOpen.volume);
        summonSource.clip = clip;
        summonSource.volume = summonBaseVolume;
        summonSource.pitch = pitch;
        summonSource.time = 0f;
        summonSource.loop = true;
        summonStopAt = float.PositiveInfinity;
        summonSource.Play();
    }

    void UpdateSummonAudio()
    {
        if (summonSource == null || !summonSource.isPlaying ||
            float.IsPositiveInfinity(summonStopAt))
        {
            return;
        }

        float remaining = summonStopAt - Time.time;
        if (remaining <= 0f)
        {
            StopSummonAudio();
            return;
        }

        summonSource.volume = summonBaseVolume *
            Mathf.Clamp01(remaining / SummonFadeSeconds);
    }

    void StopSummonAudio()
    {
        summonStopAt = -1f;
        if (summonSource == null)
            return;
        summonSource.Stop();
        summonSource.clip = null;
        summonSource.loop = false;
    }

    static float ClampStartSeconds(AudioClip clip, float startSeconds) =>
        Mathf.Clamp(startSeconds, 0f, Mathf.Max(0f, clip.length - 0.01f));
}
