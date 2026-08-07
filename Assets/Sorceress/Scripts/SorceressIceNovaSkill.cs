using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Sorceress Q visual bridge. The common player controller owns the temporary
/// cast animation and raises RoarPerformed at its authored impact frame; this
/// component turns that event into the reconstructed Ice Magic Circle 2 VFX
/// and applies a directional freeze as the visible ground wave reaches each
/// enemy.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(550)]
public sealed class SorceressIceNovaSkill : MonoBehaviour
{
    const int DefaultGroundLayer = 6;
    const int DefaultEnemyLayer = 8;
    const int FreezeTargetBufferCapacity = 128;

    [Header("Cast animation")]
    [SerializeField] AnimationClip castAnimationClip;
    [SerializeField, Min(0.1f)] float castAnimationDuration = 1f;
    [SerializeField, Range(0f, 1f)]
    float castEffectNormalizedTime = 0f;

    [Header("Ground placement")]
    [SerializeField] LayerMask groundLayers = 1 << DefaultGroundLayer;
    [SerializeField, Min(0.1f)] float groundProbeHeight = 1.5f;
    [SerializeField, Min(0.2f)] float groundProbeDistance = 4f;
    [SerializeField, Min(0f)] float groundOffset = 0.025f;

    [Header("Cold-infused ice nova")]
    [SerializeField, Min(0.1f)] float waveTravelDuration = 0.42f;
    [SerializeField, Min(0f)] float waveBandThickness = 0.22f;
    [SerializeField, Min(0.1f)] float freezeDuration = 4f;
    [SerializeField, Min(0f)] float damage = 18f;
    [SerializeField] LayerMask enemyLayers = 1 << DefaultEnemyLayer;

    [Header("Audio")]
    [SerializeField] SorceressSfxSet sfx;

    WebGLTestPlayerController playerController;
    PlayerCharacterHost characterHost;
    PlayerAugmentStats augmentStats;
    BattleStageAreas stageAreas;
    readonly List<FreezeTarget> freezeTargets = new(64);
    readonly HashSet<EnemyHealth> frozenEnemies = new();
    readonly HashSet<EnemyHealth> targetCandidates = new();
    readonly Collider[] freezeTargetBuffer =
        new Collider[FreezeTargetBufferCapacity];
    bool subscribed;
    bool stageSubscribed;
    bool freezeWaveActive;
    float freezeWaveStartedAt;
    float freezeWaveRadius;
    float previousFreezeWaveRadius;
    Vector3 freezeWaveOrigin;
    AudioClip previousCastClip;
    AudioClip previousFreezeClip;

    public int EffectSpawnCount { get; private set; }
    public IceMagicCircle2Vfx LastEffect { get; private set; }
    public Vector3 LastSpawnPosition { get; private set; }
    public int FreezeHitCount { get; private set; }
    public float FreezeDuration => freezeDuration;
    public float BaseEffectRadius => 4.25f;
    public float EffectiveFreezeDuration => freezeDuration *
        (augmentStats != null ? augmentStats.QStunDurationMultiplier : 1f);
    public float Damage => damage;
    public AnimationClip CastAnimationClip => castAnimationClip;
    public bool HasValidCastAnimation => castAnimationClip != null;
    public float CastAnimationDuration =>
        Mathf.Max(0.1f, castAnimationDuration);
    public float EffectiveCastAnimationDuration =>
        ScaleActionDuration(CastAnimationDuration);
    public float CastEffectNormalizedTime =>
        Mathf.Clamp01(castEffectNormalizedTime);

    public void ConfigureCastAnimation(AnimationClip clip)
    {
        castAnimationClip = clip;
        castAnimationDuration = 1f;
        castEffectNormalizedTime = 0f;
    }

    public void ConfigureAudio(SorceressSfxSet sorceressSfx)
    {
        sfx = sorceressSfx;
    }

    public bool TryPlayCastAnimation(
        MannyMarkerSyncedLocomotion locomotion,
        out float duration)
    {
        duration = 0f;
        return
            isActiveAndEnabled &&
            castAnimationClip != null &&
            locomotion != null &&
            locomotion.TryPlayRoarClipForDuration(
                castAnimationClip,
                EffectiveCastAnimationDuration,
                out duration);
    }

    void Awake()
    {
        ResolveOwner();
    }

    void OnEnable()
    {
        ResolveOwner();
        Subscribe();
    }

    void Start()
    {
        // Character visuals can be enabled before PlayerCharacterHost has
        // finished assigning the active definition. Subscription itself is
        // safe at either point, and the cast handler verifies ownership.
        ResolveOwner();
        Subscribe();
        IceMagicCircle2Vfx.Prewarm(1);
        EnemyDirectionalFreezeVfx.PrewarmAllActiveEnemies(
            EnemyDirectionalFreezeVfx.DefaultConcurrentPoolCapacity);
    }

    void LateUpdate()
    {
        if (!subscribed)
        {
            ResolveOwner();
            Subscribe();
        }

        UpdateFreezeWave();
    }

    void OnDisable()
    {
        Unsubscribe();
        EndFreezeWave();
    }

    void OnDestroy()
    {
        Unsubscribe();
        EndFreezeWave();
    }

    void ResolveOwner()
    {
        if (playerController == null)
        {
            playerController =
                GetComponentInParent<WebGLTestPlayerController>();
        }
        if (characterHost == null)
            characterHost = GetComponentInParent<PlayerCharacterHost>();
        if (augmentStats == null)
            augmentStats = GetComponentInParent<PlayerAugmentStats>() ??
                FindFirstObjectByType<PlayerAugmentStats>();
        if (stageAreas == null)
            stageAreas = FindFirstObjectByType<BattleStageAreas>();
    }

    float ScaleActionDuration(float duration)
    {
        return playerController != null
            ? playerController.ScaleActionDuration(duration)
            : Mathf.Max(0f, duration);
    }

    void Subscribe()
    {
        if (!subscribed && playerController != null)
        {
            playerController.RoarPerformed += SpawnIceCircle;
            playerController.RoarStarted += ReserveOpenCounterWindow;
            subscribed = true;
        }

        if (!stageSubscribed && stageAreas != null)
        {
            stageAreas.StageActivated += OnStageActivated;
            stageSubscribed = true;
        }
    }

    void Unsubscribe()
    {
        if (subscribed && playerController != null)
        {
            playerController.RoarPerformed -= SpawnIceCircle;
            playerController.RoarStarted -= ReserveOpenCounterWindow;
        }
        subscribed = false;

        if (stageSubscribed && stageAreas != null)
            stageAreas.StageActivated -= OnStageActivated;
        stageSubscribed = false;
    }

    void OnStageActivated(int _)
    {
        EnemyDirectionalFreezeVfx.PrewarmAllActiveEnemies(
            EnemyDirectionalFreezeVfx.DefaultConcurrentPoolCapacity);
    }

    void ReserveOpenCounterWindow()
    {
        ResolveOwner();
        if (!IsActiveSorceress() || playerController == null)
            return;

        float radiusMultiplier = augmentStats != null
            ? augmentStats.QStunRadiusMultiplier
            : 1f;
        BossCounterUtility.ReserveOpenCounters(
            playerController.transform.position,
            BaseEffectRadius * radiusMultiplier + waveBandThickness);
    }

    void SpawnIceCircle()
    {
        ResolveOwner();
        if (!IsActiveSorceress() || playerController == null)
            return;

        Transform owner = playerController.transform;
        Vector3 spawnPosition = ResolveGroundPosition(owner.position);
        IceMagicCircle2Vfx effect = IceMagicCircle2Vfx.Spawn(
            spawnPosition,
            owner.forward);
        if (effect == null)
            return;

        LastEffect = effect;
        LastSpawnPosition = spawnPosition;
        EffectSpawnCount++;
        PlaySound(
            sfx?.qCast,
            ref previousCastClip,
            spawnPosition,
            SfxCategory.Action,
            playerController.AttackSpeedMultiplier);
        float radiusMultiplier = augmentStats != null
            ? augmentStats.QStunRadiusMultiplier
            : 1f;
        BeginFreezeWave(spawnPosition, effect.EffectRadius * radiusMultiplier);
    }

    void BeginFreezeWave(Vector3 origin, float radius)
    {
        frozenEnemies.Clear();
        freezeWaveOrigin = origin;
        freezeWaveRadius = Mathf.Max(0.1f, radius);
        CollectFreezeTargets();
        previousFreezeWaveRadius = 0f;
        freezeWaveStartedAt = Time.time;
        freezeWaveActive = true;
    }

    void UpdateFreezeWave()
    {
        if (!freezeWaveActive)
            return;

        float progress = Mathf.Clamp01(
            (Time.time - freezeWaveStartedAt) /
            Mathf.Max(0.01f, ScaleActionDuration(waveTravelDuration)));
        float easedProgress = Mathf.SmoothStep(0f, 1f, progress);
        float currentRadius = Mathf.Max(
            previousFreezeWaveRadius,
            freezeWaveRadius * easedProgress);
        ApplyDirectionalFreeze(currentRadius);
        previousFreezeWaveRadius = currentRadius;

        if (progress >= 1f)
            EndFreezeWave();
    }

    void ApplyDirectionalFreeze(float toRadius)
    {
        float outerRadius = toRadius + waveBandThickness;

        foreach (FreezeTarget target in freezeTargets)
        {
            EnemyHealth health = target.Health;
            if (health == null || frozenEnemies.Contains(health))
                continue;

            ResolveTargetSurface(
                health,
                target.Enemy,
                target.BodyCollider,
                out Vector3 hitOrigin,
                out Vector3 targetCenter);
            Vector3 planarOffset = hitOrigin - freezeWaveOrigin;
            planarOffset.y = 0f;
            float distance = planarOffset.magnitude;
            if (distance > outerRadius)
                continue;

            Vector3 freezeDirection =
                targetCenter - freezeWaveOrigin;
            freezeDirection.y = 0f;
            if (freezeDirection.sqrMagnitude <= 0.0001f)
                freezeDirection = playerController.transform.forward;
            freezeDirection.Normalize();

            frozenEnemies.Add(health);
            bool stunApplied =
                target.CrowdControl != null &&
                target.CrowdControl.ApplyCrowdControlStun(
                    EffectiveFreezeDuration,
                    EnemyCrowdControlMode.Freeze);

            bool bossHit =
                target.CrowdControl is SevarogBossController;
            if (stunApplied || bossHit)
            {
                PlaySound(
                    sfx?.qFreezeImpact,
                    ref previousFreezeClip,
                    hitOrigin,
                    SfxCategory.Impact);
            }

            bool freezeVisualPlayed = false;
            if (stunApplied && target.Enemy != null)
            {
                EnemyDirectionalFreezeVfx feedback =
                    target.Enemy.GetComponent<EnemyDirectionalFreezeVfx>();
                if (feedback == null)
                {
                    feedback = target.Enemy.gameObject.AddComponent<
                        EnemyDirectionalFreezeVfx>();
                }
                freezeVisualPlayed = feedback.Play(
                    EffectiveFreezeDuration,
                    hitOrigin,
                    freezeDirection);
            }

            if (health != null && !health.IsDead && damage > 0f)
            {
                float outgoingDamage = playerController != null
                    ? playerController.ScaleOutgoingDamage(damage)
                    : damage;
                health.TakeDamage(
                    outgoingDamage,
                    new DamageInfo(
                        playerController != null
                            ? playerController.gameObject
                            : gameObject,
                        freezeWaveOrigin,
                        hitOrigin,
                        freezeDirection,
                        DamageType.Physical,
                        suppressHitAudio: true));
            }

            if (freezeVisualPlayed)
                FreezeHitCount++;
        }
    }

    void PlaySound(
        SorceressSfxSet.Entry entry,
        ref AudioClip previous,
        Vector3 position,
        SfxCategory category,
        float pitchMultiplier = 1f)
    {
        AudioClip clip = entry?.PickExcluding(previous);
        if (clip == null)
            return;

        previous = clip;
        SfxPlayer.Play(
            clip,
            position,
            category,
            entry.volume,
            entry.pitch * Mathf.Max(0.1f, pitchMultiplier),
            entry.pitchJitter,
            gameObject.GetInstanceID());
    }

    void CollectFreezeTargets()
    {
        freezeTargets.Clear();
        targetCandidates.Clear();
        float maximumRadius = freezeWaveRadius + waveBandThickness;
        int hitCount = Physics.OverlapSphereNonAlloc(
            freezeWaveOrigin,
            maximumRadius,
            freezeTargetBuffer,
            enemyLayers,
            QueryTriggerInteraction.Ignore);

        for (int index = 0; index < hitCount; index++)
        {
            Collider overlap = freezeTargetBuffer[index];
            EnemyHealth health = overlap != null
                ? overlap.GetComponentInParent<EnemyHealth>()
                : null;
            if (health == null ||
                !targetCandidates.Add(health) ||
                !health.gameObject.activeInHierarchy ||
                health.IsDead)
            {
                continue;
            }

            EnemyController enemy = health.GetComponent<EnemyController>();
            Collider bodyCollider = ResolveBodyCollider(
                health,
                enemy,
                overlap);
            ResolveTargetSurface(
                health,
                enemy,
                bodyCollider,
                out Vector3 hitOrigin,
                out _);
            Vector3 planarOffset = hitOrigin - freezeWaveOrigin;
            planarOffset.y = 0f;
            if (planarOffset.magnitude > maximumRadius)
                continue;

            freezeTargets.Add(new FreezeTarget(
                health,
                enemy,
                health.GetComponent<ICrowdControlReceiver>(),
                bodyCollider));
        }

        System.Array.Clear(
            freezeTargetBuffer,
            0,
            freezeTargetBuffer.Length);
        targetCandidates.Clear();
    }

    static Collider ResolveBodyCollider(
        EnemyHealth health,
        EnemyController enemy,
        Collider overlap)
    {
        if (enemy != null)
            return enemy.GetActiveBodyCollider();

        Collider rootCollider = health.GetComponent<Collider>();
        if (IsActiveBodyCollider(rootCollider))
            return rootCollider;
        return IsActiveBodyCollider(overlap) ? overlap : null;
    }

    static bool IsActiveBodyCollider(Collider candidate)
    {
        return
            candidate != null &&
            candidate.enabled &&
            !candidate.isTrigger &&
            candidate.gameObject.activeInHierarchy;
    }

    void ResolveTargetSurface(
        EnemyHealth health,
        EnemyController enemy,
        Collider bodyCollider,
        out Vector3 hitOrigin,
        out Vector3 targetCenter)
    {
        if (bodyCollider != null &&
            bodyCollider.enabled &&
            bodyCollider.gameObject.activeInHierarchy)
        {
            targetCenter = bodyCollider.bounds.center;
            Vector3 sampleOrigin = freezeWaveOrigin;
            sampleOrigin.y = targetCenter.y;
            hitOrigin = bodyCollider.ClosestPoint(sampleOrigin);
            return;
        }

        Renderer[] renderers = enemy != null
            ? enemy.CachedRenderers
            : health.GetComponentsInChildren<Renderer>(false);
        bool hasBounds = false;
        Bounds combinedBounds = new(
            health.transform.position + Vector3.up * 0.9f,
            new Vector3(0.6f, 1.8f, 0.6f));
        foreach (Renderer renderer in renderers)
        {
            if (renderer == null ||
                !renderer.enabled ||
                !renderer.gameObject.activeInHierarchy)
                continue;
            if (!hasBounds)
            {
                combinedBounds = renderer.bounds;
                hasBounds = true;
            }
            else
            {
                combinedBounds.Encapsulate(renderer.bounds);
            }
        }

        targetCenter = combinedBounds.center;
        Vector3 boundsSample = freezeWaveOrigin;
        boundsSample.y = targetCenter.y;
        hitOrigin = combinedBounds.ClosestPoint(boundsSample);
    }

    void EndFreezeWave()
    {
        freezeWaveActive = false;
        frozenEnemies.Clear();
        freezeTargets.Clear();
    }

    bool IsActiveSorceress()
    {
        // A missing host is allowed for isolated prefab/VFX testing. During
        // gameplay, both the active class and exact visual instance must
        // match so a disabled or cached class cannot react to Q.
        if (characterHost == null)
            return true;

        return
            characterHost.ActiveCharacter != null &&
            characterHost.ActiveCharacter.Id == PlayerCharacterId.Sorceress &&
            characterHost.ActiveVisual == gameObject;
    }

    Vector3 ResolveGroundPosition(Vector3 ownerPosition)
    {
        Vector3 probeOrigin =
            ownerPosition + Vector3.up * groundProbeHeight;
        float probeDistance =
            Mathf.Max(
                groundProbeDistance,
                groundProbeHeight + 0.2f);
        if (Physics.Raycast(
                probeOrigin,
                Vector3.down,
                out RaycastHit hit,
                probeDistance,
                groundLayers,
                QueryTriggerInteraction.Ignore))
        {
            return hit.point + hit.normal * groundOffset;
        }

        return ownerPosition + Vector3.up * groundOffset;
    }

    readonly struct FreezeTarget
    {
        public FreezeTarget(
            EnemyHealth health,
            EnemyController enemy,
            ICrowdControlReceiver crowdControl,
            Collider bodyCollider)
        {
            Health = health;
            Enemy = enemy;
            CrowdControl = crowdControl;
            BodyCollider = bodyCollider;
        }

        public EnemyHealth Health { get; }
        public EnemyController Enemy { get; }
        public ICrowdControlReceiver CrowdControl { get; }
        public Collider BodyCollider { get; }
    }
}
