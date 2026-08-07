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
    }

    void OnEnable()
    {
        health.Damaged += OnDamaged;
        health.Died += OnDied;
    }

    void OnDisable()
    {
        health.Damaged -= OnDamaged;
        health.Died -= OnDied;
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
}
