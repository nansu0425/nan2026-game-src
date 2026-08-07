using UnityEngine;

/// <summary>
/// Plays Monk-specific hurt and death voices from the Monk player SFX set.
/// The pooled SFX source survives the visual's death presentation.
/// </summary>
[DisallowMultipleComponent]
public sealed class MonkDamageVoiceAudio : MonoBehaviour
{
    const float SourceHeight = 1.1f;

    [SerializeField] PlayerSfxSet sfx;

    PlayerHealth health;
    AudioClip previousHurt;
    AudioClip previousDeath;
    bool subscribed;

    public PlayerSfxSet Sfx => sfx;

    public void ConfigureAudio(PlayerSfxSet sfxSet)
    {
        sfx = sfxSet;
    }

    void Awake()
    {
        ResolveHealth();
    }

    void OnEnable()
    {
        Subscribe();
    }

    void Update()
    {
        if (!subscribed)
            Subscribe();
    }

    void OnDisable()
    {
        if (subscribed && health != null)
        {
            health.Damaged -= OnDamaged;
            health.Died -= OnDied;
        }

        subscribed = false;
    }

    void ResolveHealth()
    {
        if (health == null)
            health = GetComponentInParent<PlayerHealth>();
    }

    void Subscribe()
    {
        ResolveHealth();
        if (subscribed || health == null)
            return;

        health.Damaged += OnDamaged;
        health.Died += OnDied;
        subscribed = true;
    }

    void OnDamaged(PlayerHealth _, DamageInfo info)
    {
        if (info.SuppressHitVocal)
            return;

        PlayRandom(
            sfx != null ? sfx.hurtVocal : null,
            ref previousHurt,
            SfxCategory.Vocal,
            interruptOwnVoice: false);
    }

    void OnDied(PlayerHealth _, DamageInfo __)
    {
        int ownerId = gameObject.GetInstanceID();
        SfxPlayer.StopOwner(ownerId);
        PlayRandom(
            sfx != null ? sfx.deathVocal : null,
            ref previousDeath,
            SfxCategory.Signal,
            interruptOwnVoice: true);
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
