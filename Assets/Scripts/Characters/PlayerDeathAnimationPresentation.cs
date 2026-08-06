using UnityEngine;

/// <summary>
/// Plays a configured full-body death clip through the player's marker-synced
/// animation graph. The last frame remains held until the visual is disabled
/// or the owning <see cref="PlayerHealth"/> is revived.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(526)]
[AddComponentMenu("NAN2026/Characters/Player Death Animation Presentation")]
public sealed class PlayerDeathAnimationPresentation : MonoBehaviour
{
    [SerializeField] AnimationClip deathClip;
    [SerializeField, Min(0f)] float animationBlendInDuration = 0.08f;

    PlayerHealth playerHealth;
    MannyMarkerSyncedLocomotion locomotion;
    bool subscribed;
    bool deathStarted;
    bool deathAnimationStarted;

    public AnimationClip DeathClip => deathClip;
    public bool HasValidDeathClip => deathClip != null;
    public bool IsDeathStarted => deathStarted;
    public bool IsDeathAnimationPlaying =>
        deathStarted &&
        deathAnimationStarted &&
        locomotion != null &&
        locomotion.IsPlayingDeath;
    public int DeathPlayCount { get; private set; }

    void Awake()
    {
        ResolveReferences();
        ConfigureDeathAnimation();
    }

    void OnEnable()
    {
        ResolveReferences();
        ConfigureDeathAnimation();
        Subscribe();

        if (playerHealth != null && playerHealth.IsDead)
            BeginDeath();
        else
            ResetPresentation();
    }

    void OnDisable()
    {
        Unsubscribe();
        ResetPresentation();
    }

    void OnValidate()
    {
        animationBlendInDuration = Mathf.Max(0f, animationBlendInDuration);
        if (Application.isPlaying)
            ConfigureDeathAnimation();
    }

    public void Configure(AnimationClip clip)
    {
        deathClip = clip;
        ConfigureDeathAnimation();
    }

    void ResolveReferences()
    {
        if (playerHealth == null)
            playerHealth = GetComponentInParent<PlayerHealth>();
        if (locomotion == null)
            locomotion = GetComponent<MannyMarkerSyncedLocomotion>();
    }

    void ConfigureDeathAnimation()
    {
        if (locomotion == null)
            locomotion = GetComponent<MannyMarkerSyncedLocomotion>();
        locomotion?.ConfigureDeathClip(deathClip);
    }

    void Subscribe()
    {
        if (subscribed || playerHealth == null)
            return;

        playerHealth.Died += OnPlayerDied;
        playerHealth.HealthChanged += OnHealthChanged;
        subscribed = true;
    }

    void Unsubscribe()
    {
        if (!subscribed)
            return;

        if (playerHealth != null)
        {
            playerHealth.Died -= OnPlayerDied;
            playerHealth.HealthChanged -= OnHealthChanged;
        }
        subscribed = false;
    }

    void OnPlayerDied(PlayerHealth _, DamageInfo __)
    {
        BeginDeath();
    }

    void OnHealthChanged(float _, float __)
    {
        if (deathStarted && playerHealth != null && !playerHealth.IsDead)
            ResetPresentation();
    }

    void BeginDeath()
    {
        if (deathStarted)
            return;

        ResolveReferences();
        ConfigureDeathAnimation();
        deathStarted = true;
        deathAnimationStarted = locomotion != null &&
            locomotion.TryPlayDeath(animationBlendInDuration, out _);
        if (!deathAnimationStarted)
        {
            Debug.LogWarning(
                "[PlayerDeathAnimationPresentation] Death animation could " +
                "not start.",
                this);
        }
        DeathPlayCount++;
    }

    void ResetPresentation()
    {
        locomotion?.CancelDeath();
        deathStarted = false;
        deathAnimationStarted = false;
    }
}
