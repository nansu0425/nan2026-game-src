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
    AudioSource[] offsetOneShotSources;
    int nextOffsetSource;
    float summonStopAt = -1f;
    float summonBaseVolume;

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

        UpdateSummonAudio();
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
            Play(Sfx?.hitVocal, Origin, SfxCategory.Vocal);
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
        out float resolvedPitch)
    {
        clip = null;
        resolvedPitch = 1f;
        if (entry == null ||
            entry.chance < 1f && Random.value > entry.chance)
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
                break;
            case SevarogBossController.Pattern.SummonMinions:
                StartSummonAudio();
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
            return;
        }

        if (state == SevarogBossController.BossState.Dead ||
            state == SevarogBossController.BossState.GroggyStart ||
            state == SevarogBossController.BossState.Dormant ||
            state == SevarogBossController.BossState.Recovering)
        {
            StopSustained();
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
                break;
            case SevarogBossController.Pattern.DashSwing:
                PlayOffset(
                    PatternSfx.meleeSwing1,
                    PatternSfx.meleeSwing1StartSeconds);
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
