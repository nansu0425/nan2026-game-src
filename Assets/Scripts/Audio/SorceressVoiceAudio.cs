using UnityEngine;

/// <summary>
/// Plays Sorceress attack, skill, and hurt vocals from the unified SFX set.
/// Death clips are authored in the set but remain unplayed until the death
/// presentation is implemented.
/// </summary>
[DisallowMultipleComponent]
public sealed class SorceressVoiceAudio : MonoBehaviour
{
    const int LightAttackIndex = 0;
    const int HeavyAttackIndex = 1;
    const int ESkillAttackIndex = 2;
    const float SourceHeight = 1.1f;

    [SerializeField] SorceressSfxSet sfx;

    WebGLTestPlayerController controller;
    PlayerHealth health;
    AudioClip previousAttack;
    AudioClip previousQCast;
    AudioClip previousECast;
    AudioClip previousHurt;
    bool controllerSubscribed;
    bool healthSubscribed;

    public void ConfigureAudio(SorceressSfxSet sfxSet)
    {
        sfx = sfxSet;
    }

    void Awake()
    {
        ResolveDependencies();
    }

    void OnEnable()
    {
        SubscribeDependencies();
    }

    void Update()
    {
        if (!controllerSubscribed || !healthSubscribed)
            SubscribeDependencies();
    }

    void OnDisable()
    {
        if (controllerSubscribed && controller != null)
        {
            controller.AttackStarted -= OnAttackStarted;
            controller.RoarStarted -= OnRoarStarted;
        }

        if (healthSubscribed && health != null)
            health.Damaged -= OnDamaged;

        controllerSubscribed = false;
        healthSubscribed = false;
    }

    void ResolveDependencies()
    {
        if (controller == null)
            controller = GetComponentInParent<WebGLTestPlayerController>();
        if (health == null)
            health = GetComponentInParent<PlayerHealth>();
    }

    void SubscribeDependencies()
    {
        ResolveDependencies();

        if (!controllerSubscribed && controller != null)
        {
            controller.AttackStarted += OnAttackStarted;
            controller.RoarStarted += OnRoarStarted;
            controllerSubscribed = true;
        }

        if (!healthSubscribed && health != null)
        {
            health.Damaged += OnDamaged;
            healthSubscribed = true;
        }
    }

    void OnAttackStarted(int attackIndex)
    {
        if (attackIndex == LightAttackIndex ||
            attackIndex == HeavyAttackIndex)
        {
            if (sfx == null || Random.value > sfx.attackVocalChance)
                return;

            PlayRandom(
                sfx.attackVocal,
                ref previousAttack,
                SfxCategory.Vocal,
                interruptOwnVoice: false);
            return;
        }

        if (attackIndex == ESkillAttackIndex)
        {
            PlayRandom(
                sfx != null ? sfx.eCastVocal : null,
                ref previousECast,
                SfxCategory.Signal,
                interruptOwnVoice: true);
        }
    }

    void OnRoarStarted()
    {
        PlayRandom(
            sfx != null ? sfx.qCastVocal : null,
            ref previousQCast,
            SfxCategory.Signal,
            interruptOwnVoice: true);
    }

    void OnDamaged(PlayerHealth _, DamageInfo __)
    {
        PlayRandom(
            sfx != null ? sfx.hurtVocal : null,
            ref previousHurt,
            SfxCategory.Vocal,
            interruptOwnVoice: false);
    }

    void PlayRandom(
        SorceressSfxSet.Entry entry,
        ref AudioClip previous,
        SfxCategory category,
        bool interruptOwnVoice)
    {
        AudioClip clip = entry?.PickExcluding(previous);
        if (clip == null)
            return;

        previous = clip;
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
