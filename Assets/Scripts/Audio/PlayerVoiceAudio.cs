using UnityEngine;

/// <summary>
/// 플레이어의 공격 기합, 스킬 함성, 피격 및 사망 음성을 재생한다.
/// 입력 자체가 아니라 실제 액션이 시작된 이벤트를 구독하므로 버퍼된 입력이나
/// 실패한 입력에서는 목소리가 나지 않는다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(DarkKnightESkillCombat))]
public sealed class PlayerVoiceAudio : MonoBehaviour
{
    const int HeavyAttackIndex = 1;
    const int ESkillAttackIndex = 2;
    const float SourceHeight = 1.1f;

    [Header("플레이어 음성 설정")]
    [SerializeField] PlayerSfxSet sfx;

    WebGLTestPlayerController controller;
    DarkKnightESkillCombat eSkillCombat;
    PlayerHealth health;
    AudioClip previousHeavyAttack;
    AudioClip previousQSkill;
    AudioClip previousHurt;
    AudioClip previousDeath;
    int previousEVariant = -1;
    int activeEVariant = -1;
    bool qVoicePending;

    void Awake()
    {
        ResolveDependencies();
    }

    void OnEnable()
    {
        ResolveDependencies();

        if (controller != null)
        {
            controller.AttackStarted += OnAttackStarted;
            controller.RoarStarted += OnRoarStarted;
        }

        if (eSkillCombat != null)
            eSkillCombat.ImpactTriggered += OnESkillImpact;

        if (health != null)
        {
            health.Damaged += OnDamaged;
            health.Died += OnDied;
        }
    }

    void OnDisable()
    {
        qVoicePending = false;
        activeEVariant = -1;

        if (controller != null)
        {
            controller.AttackStarted -= OnAttackStarted;
            controller.RoarStarted -= OnRoarStarted;
        }

        if (eSkillCombat != null)
            eSkillCombat.ImpactTriggered -= OnESkillImpact;

        if (health != null)
        {
            health.Damaged -= OnDamaged;
            health.Died -= OnDied;
        }
    }

    void ResolveDependencies()
    {
        if (controller == null)
            controller = GetComponentInParent<WebGLTestPlayerController>();
        if (eSkillCombat == null)
            eSkillCombat = GetComponent<DarkKnightESkillCombat>();
        if (health == null)
            health = GetComponentInParent<PlayerHealth>();
    }

    void OnAttackStarted(int attackIndex)
    {
        if (attackIndex == HeavyAttackIndex)
        {
            PlayRandom(
                sfx != null ? sfx.heavyAttackVocal : null,
                ref previousHeavyAttack,
                SfxCategory.Vocal,
                false);
            return;
        }

        if (attackIndex == ESkillAttackIndex)
            StartEVoiceSet();
    }

    void OnRoarStarted()
    {
        qVoicePending = true;
    }

    void Update()
    {
        if (!qVoicePending)
            return;

        if (controller == null || !controller.IsRoaring)
        {
            qVoicePending = false;
            return;
        }

        MannyMarkerSyncedLocomotion locomotion =
            controller.MarkerSyncedLocomotion;
        if (locomotion == null)
            return;

        float triggerNormalized = Mathf.Clamp01(
            Mathf.Max(0, sfx != null ? sfx.qSkillVocalFrame : 0) /
            (float)locomotion.RoarPlaybackEndFrame);
        if (controller.RoarNormalizedTime + 0.0001f < triggerNormalized)
            return;

        qVoicePending = false;
        PlayRandom(
            sfx != null ? sfx.qSkillVocal : null,
            ref previousQSkill,
            SfxCategory.Signal,
            true);
    }

    void OnESkillImpact()
    {
        PlayerSfxSet.Entry entry = sfx != null ? sfx.eSlamVocal : null;
        AudioClip clip = GetClipAt(entry, activeEVariant);
        activeEVariant = -1;
        PlayClip(entry, clip, SfxCategory.Signal, true);
    }

    void OnDamaged(PlayerHealth _, DamageInfo __)
    {
        PlayRandom(
            sfx != null ? sfx.hurtVocal : null,
            ref previousHurt,
            SfxCategory.Vocal,
            false);
    }

    void OnDied(PlayerHealth _, DamageInfo __)
    {
        int ownerId = gameObject.GetInstanceID();
        SfxPlayer.StopOwner(ownerId);
        PlayRandom(
            sfx != null ? sfx.deathVocal : null,
            ref previousDeath,
            SfxCategory.Signal,
            true);
    }

    void StartEVoiceSet()
    {
        PlayerSfxSet.Entry tumble = sfx != null ? sfx.eTumbleVocal : null;
        PlayerSfxSet.Entry slam = sfx != null ? sfx.eSlamVocal : null;
        int tumbleCount = tumble?.clips != null ? tumble.clips.Length : 0;
        int slamCount = slam?.clips != null ? slam.clips.Length : 0;
        int variantCount = Mathf.Min(tumbleCount, slamCount);
        if (variantCount <= 0)
        {
            activeEVariant = -1;
            return;
        }

        int variant = Random.Range(0, variantCount);
        if (variantCount > 1 && variant == previousEVariant)
        {
            variant =
                (variant + Random.Range(1, variantCount)) % variantCount;
        }

        previousEVariant = variant;
        activeEVariant = variant;
        PlayClip(
            tumble,
            GetClipAt(tumble, variant),
            SfxCategory.Signal,
            true);
    }

    static AudioClip GetClipAt(PlayerSfxSet.Entry entry, int index)
    {
        if (entry?.clips == null ||
            index < 0 ||
            index >= entry.clips.Length)
        {
            return null;
        }

        return entry.clips[index];
    }

    void PlayRandom(
        PlayerSfxSet.Entry entry,
        ref AudioClip previous,
        SfxCategory category,
        bool interruptOwnVoice)
    {
        if (entry == null ||
            entry.chance <= 0f ||
            Random.value > entry.chance)
        {
            return;
        }

        AudioClip clip = entry.PickExcluding(previous);
        if (clip == null)
            return;

        previous = clip;
        PlayClip(entry, clip, category, interruptOwnVoice);
    }

    void PlayClip(
        PlayerSfxSet.Entry entry,
        AudioClip clip,
        SfxCategory category,
        bool interruptOwnVoice)
    {
        if (entry == null || clip == null)
            return;

        SfxPlayer.Play(
            clip,
            transform.position + Vector3.up * SourceHeight,
            category,
            entry.volume,
            entry.pitch,
            entry.pitchJitter,
            gameObject.GetInstanceID(),
            interruptOwnVoice);
    }
}
