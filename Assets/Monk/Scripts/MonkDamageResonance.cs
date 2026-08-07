using UnityEngine;

/// <summary>
/// Resolves the Monk damage augment on direct primary-attack hits. Lightning
/// calls down the Sorceress RMB sky-strike visual and deals flat Lightning
/// damage; Ice applies movement slow without bonus damage.
/// </summary>
[DisallowMultipleComponent]
public sealed class MonkDamageResonance : MonoBehaviour
{
    public const float IceSlowDuration = 5f;
    static readonly Color IceSlowTint =
        new(0.06f, 0.16f, 0.48f, 1f);

    PlayerAugmentStats augmentStats;
    MonkElementSelection elementSelection;
    WebGLTestPlayerController playerController;

    public int AttemptCount { get; private set; }
    public int TriggerCount { get; private set; }
    public int LightningTriggerCount { get; private set; }
    public int IceTriggerCount { get; private set; }

    public int Stage
    {
        get
        {
            ResolveDependencies();
            return augmentStats != null
                ? augmentStats.MonkDamageResonanceStage
                : 0;
        }
    }

    public float TriggerChance
    {
        get
        {
            ResolveDependencies();
            return augmentStats != null
                ? augmentStats.MonkDamageResonanceChance
                : 0f;
        }
    }

    void Awake()
    {
        ResolveDependencies();
    }

    void OnEnable()
    {
        ResolveDependencies();
        if (augmentStats != null)
            augmentStats.Changed += OnAugmentStatsChanged;
        OnAugmentStatsChanged();
    }

    void OnDisable()
    {
        if (augmentStats != null)
            augmentStats.Changed -= OnAugmentStatsChanged;
    }

    /// <summary>
    /// Returns true when this hit consumed the one resonance roll allowed for
    /// its primary-attack hit window, whether or not the roll succeeded.
    /// </summary>
    public bool TryRollOnPrimaryHit(
        EnemyHealth enemy,
        Vector3 hitPoint)
    {
        ResolveDependencies();
        MonkElement element = elementSelection != null
            ? elementSelection.CurrentElement
            : MonkElement.None;
        if (enemy == null ||
            Stage <= 0 ||
            (element != MonkElement.Lightning &&
             element != MonkElement.Ice))
        {
            return false;
        }

        AttemptCount++;
        if (Random.value >= TriggerChance)
            return true;

        TriggerCount++;
        if (element == MonkElement.Lightning)
            ApplyLightning(enemy, hitPoint);
        else
            ApplyIce(enemy);
        return true;
    }

    void ApplyLightning(EnemyHealth enemy, Vector3 hitPoint)
    {
        SorceressChainLightningCombat.PlayExternalSkyStrike(
            hitPoint,
            enemy,
            playerController);

        float damage = augmentStats != null
            ? augmentStats.MonkLightningResonanceDamage
            : 0f;
        if (playerController != null)
            damage = playerController.ScaleOutgoingDamage(damage);
        if (damage > 0f)
        {
            Vector3 source = hitPoint + Vector3.up * 12f;
            enemy.TakeDamage(
                damage,
                new DamageInfo(
                    playerController != null
                        ? playerController.gameObject
                        : gameObject,
                    source,
                    hitPoint,
                    Vector3.down,
                    DamageType.Lightning));
        }

        LightningTriggerCount++;
    }

    void ApplyIce(EnemyHealth enemy)
    {
        EnemyController controller =
            enemy.GetComponentInParent<EnemyController>();
        bool slowApplied = false;
        if (controller != null && augmentStats != null)
        {
            slowApplied = controller.ApplyMovementSlow(
                augmentStats.MonkIceResonanceSlowPercent,
                IceSlowDuration);
            controller.ApplyAttackSpeedSlow(
                augmentStats.MonkIceResonanceSlowPercent,
                IceSlowDuration);
        }

        EnemyHitFeedback feedback =
            enemy.GetComponentInParent<EnemyHitFeedback>();
        if (slowApplied)
        {
            feedback?.PlayStatusTint(
                IceSlowTint,
                IceSlowDuration,
                0.72f);
        }

        IceTriggerCount++;
    }

    void ResolveDependencies()
    {
        playerController ??=
            GetComponentInParent<WebGLTestPlayerController>();
        elementSelection ??=
            GetComponent<MonkElementSelection>() ??
            GetComponentInParent<MonkElementSelection>();
        if (augmentStats == null)
        {
            augmentStats = playerController != null
                ? playerController.GetComponent<PlayerAugmentStats>()
                : null;
            augmentStats ??= FindFirstObjectByType<PlayerAugmentStats>();
        }
    }

    void OnAugmentStatsChanged()
    {
        if (augmentStats != null &&
            augmentStats.MonkDamageResonanceStage > 0)
        {
            SorceressChainLightningCombat.PrewarmExternalSkyStrike(
                playerController);
        }
    }
}
