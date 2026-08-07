using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Monk Q: summons the authored temple bell a fixed distance in the direction
/// the character is facing. Staff hits make the bell emit a radial shockwave;
/// the bell removes itself after the configured lifetime.
/// </summary>
[DisallowMultipleComponent]
public sealed class MonkTempleBellSkill : MonoBehaviour
{
    const int PrewarmBellCount = 2;
    [Header("Summon")]
    [SerializeField] GameObject templeBellPrefab;
    [SerializeField, Min(0f)] float forwardDistance = 2f;
    [SerializeField, Min(0.1f)] float lifetime = 10f;
    [SerializeField, Min(0.05f)] float landingStunDuration = 1.5f;
    [SerializeField, Min(0.1f)] float aggroRadius = 8f;

    [Header("Summon animation")]
    [SerializeField] AnimationClip summonAnimation;
    [SerializeField, Min(0.1f)] float summonPlaybackSpeed = 3f;
    [SerializeField, Min(0)] int summonFrame = 40;

    [Header("Shockwave")]
    [SerializeField, Min(0.01f)] float shockwaveRadius = 3f;
    [SerializeField, Min(0f)] float shockwaveDamage = 14f;
    [SerializeField, Min(0.01f)] float shockwaveExpansionDuration = 0.3f;
    [SerializeField] LayerMask shockwaveTargetLayers = 1 << 8;
    [SerializeField] bool showShockwaveDebug;
    [SerializeField] bool showCollisionDebug;

    [Header("Audio")]
    [Tooltip("몽크 사운드 데이터 에셋. 넣으면 아래 클립·음량을 덮어쓴다.")]
    [SerializeField] MonkSfxSet sfxSet;
    [SerializeField] AudioClip bellStrikeClip;
    [SerializeField, Range(0f, 2f)] float bellStrikeVolume = 0.375f;
    [SerializeField] AudioClip bellLightningStrikeClip;
    [SerializeField] AudioClip bellIceStrikeClip;
    [SerializeField, Range(0f, 1f)]
    float bellElementalStrikeVolume = 0.75f;
    [SerializeField] AudioClip bellDropImpactClip;
    [SerializeField, Range(0f, 1f)] float bellDropImpactVolume = 0.9f;
    [SerializeField, Min(0f)] float bellDropImpactTime = 1.35f;

    [Header("Elemental shockwave control")]
    [SerializeField, Range(0f, 1f)]
    float elementalCrowdControlChance = 0.2f;
    [SerializeField, Min(0.05f)] float lightningStunDuration = 1.5f;
    [SerializeField, Min(0.5f)] float iceFreezeDuration = 2.25f;

    [Header("Ground placement")]
    [SerializeField] LayerMask groundLayers =
        ~((1 << 7) | (1 << 8));
    [SerializeField, Min(0.1f)] float groundProbeHeight = 4f;
    [SerializeField, Min(0.1f)] float groundProbeDistance = 12f;
    [SerializeField, Min(0f)] float groundOffset = 0.01f;

    readonly List<GameObject> activeBells = new();
    readonly Queue<GameObject> availableBells = new();
    readonly HashSet<GameObject> idleBells = new();
    readonly List<GameObject> allBells = new();
    readonly RaycastHit[] groundHitBuffer = new RaycastHit[16];
    Transform bellPoolRoot;
    PlayerAugmentStats augmentStats;

    Vector3 pendingSummonDirection;
    float pendingSummonElapsed;
    float pendingSummonDuration;
    bool summonPending;

    public int SpawnCount { get; private set; }
    public GameObject LastSpawnedBell { get; private set; }
    public MonkTempleBellTarget LastSpawnedTarget { get; private set; }
    public Vector3 LastSpawnPosition { get; private set; }
    public Vector3 LastStaffGroundBurstPosition { get; private set; }
    public int StaffGroundBurstCount { get; private set; }
    public bool HasValidBellPrefab => templeBellPrefab != null;
    public bool HasValidSummonAnimation => summonAnimation != null;
    public AnimationClip SummonAnimation => summonAnimation;
    public float SummonPlaybackSpeed =>
        Mathf.Max(0.1f, summonPlaybackSpeed);
    public int SummonFrame => Mathf.Max(0, summonFrame);
    public float SummonNormalizedTime
    {
        get
        {
            if (summonAnimation == null)
                return 0f;
            float lastFrame =
                summonAnimation.length * summonAnimation.frameRate;
            return Mathf.Clamp01(
                SummonFrame / Mathf.Max(lastFrame, 1f));
        }
    }
    public bool IsSummoning => summonPending;
    public float ForwardDistance => Mathf.Max(0f, forwardDistance);
    public float Lifetime => Mathf.Max(0.1f, lifetime);
    public float LandingStunDuration =>
        Mathf.Max(0.05f, landingStunDuration);
    public float AggroRadius => Mathf.Max(0.1f, aggroRadius);
    public float ShockwaveRadius => Mathf.Max(0.01f, shockwaveRadius);
    public float EffectiveShockwaveRadius
    {
        get
        {
            ResolveAugmentStats();
            return ShockwaveRadius *
                (augmentStats != null
                    ? augmentStats.MonkQRangeMultiplier
                    : 1f);
        }
    }
    public float ShockwaveDamage => Mathf.Max(0f, shockwaveDamage);
    public float ShockwaveExpansionDuration =>
        Mathf.Max(0.01f, shockwaveExpansionDuration);
    public float ElementalCrowdControlChance =>
        Mathf.Clamp01(elementalCrowdControlChance);
    public float LightningStunDuration =>
        Mathf.Max(0.05f, lightningStunDuration);
    public float IceFreezeDuration => Mathf.Max(0.5f, iceFreezeDuration);
    public bool HasValidBellStrikeClip => bellStrikeClip != null;
    public AudioClip BellStrikeClip => bellStrikeClip;
    public float BellStrikeVolume => Mathf.Clamp(bellStrikeVolume, 0f, 2f);
    public bool HasValidElementalStrikeClips =>
        bellLightningStrikeClip != null && bellIceStrikeClip != null;
    public AudioClip BellLightningStrikeClip => bellLightningStrikeClip;
    public AudioClip BellIceStrikeClip => bellIceStrikeClip;
    public float BellElementalStrikeVolume =>
        Mathf.Clamp01(bellElementalStrikeVolume);
    public bool HasValidBellDropImpactClip => bellDropImpactClip != null;
    public AudioClip BellDropImpactClip => bellDropImpactClip;
    public float BellDropImpactVolume =>
        Mathf.Clamp01(bellDropImpactVolume);
    public float BellDropImpactTime => Mathf.Max(0f, bellDropImpactTime);
    public int BellPoolSize => allBells.Count;
    public bool HasPrewarmedBellEffects
    {
        get
        {
            if (allBells.Count < 1 || allBells[0] == null)
                return false;
            MonkTempleBellTarget target =
                allBells[0].GetComponent<MonkTempleBellTarget>();
            return target != null && target.ShockwavePoolSize >= 1;
        }
    }

    void Awake()
    {
        ApplySfxSet();
        MonkTempleBellElementImpactVfx.PreloadAssets();
        // (아래 Preload 들은 원래 순서를 유지한다)
        MonkTempleBellImpactVfx.PreloadAssets();
        MonkTempleBellLightningBurstVfx.PreloadAssets();
        MonkTempleBellIceBurstVfx.PreloadAssets();
        MonkTempleBellRadialSmoke.PreloadAssets();
        MonkTempleBellShatterVfx.PreloadAssets();
        MonkTempleBellStaffGroundBurstVfx.PreloadAssets();
        ResolveAugmentStats();
        EnsureBellPool();
    }

    public void Configure(
        GameObject bellPrefab,
        AnimationClip bellSummonAnimation,
        float bellSummonPlaybackSpeed,
        int bellSummonFrame,
        float summonForwardDistance,
        float summonLifetime,
        float summonAggroRadius,
        float summonShockwaveRadius,
        float summonShockwaveDamage,
        float summonShockwaveExpansionDuration,
        float shockwaveCrowdControlChance,
        float shockwaveLightningStunDuration,
        float shockwaveIceFreezeDuration,
        AudioClip strikeClip,
        float strikeVolume,
        AudioClip lightningStrikeClip,
        AudioClip iceStrikeClip,
        float elementalStrikeVolume,
        AudioClip dropImpactClip,
        float dropImpactVolume,
        float dropImpactTime)
    {
        templeBellPrefab = bellPrefab;
        summonAnimation = bellSummonAnimation;
        summonPlaybackSpeed = Mathf.Max(
            0.1f,
            bellSummonPlaybackSpeed);
        summonFrame = Mathf.Max(0, bellSummonFrame);
        forwardDistance = Mathf.Max(0f, summonForwardDistance);
        lifetime = Mathf.Max(0.1f, summonLifetime);
        aggroRadius = Mathf.Max(0.1f, summonAggroRadius);
        shockwaveRadius = Mathf.Max(0.01f, summonShockwaveRadius);
        shockwaveDamage = Mathf.Max(0f, summonShockwaveDamage);
        shockwaveExpansionDuration = Mathf.Max(
            0.01f,
            summonShockwaveExpansionDuration);
        elementalCrowdControlChance = Mathf.Clamp01(
            shockwaveCrowdControlChance);
        lightningStunDuration = Mathf.Max(
            0.05f,
            shockwaveLightningStunDuration);
        iceFreezeDuration = Mathf.Max(
            0.5f,
            shockwaveIceFreezeDuration);
        bellStrikeClip = strikeClip;
        bellStrikeVolume = Mathf.Clamp(strikeVolume, 0f, 2f);
        bellLightningStrikeClip = lightningStrikeClip;
        bellIceStrikeClip = iceStrikeClip;
        bellElementalStrikeVolume = Mathf.Clamp01(
            elementalStrikeVolume);
        bellDropImpactClip = dropImpactClip;
        bellDropImpactVolume = Mathf.Clamp01(dropImpactVolume);
        bellDropImpactTime = Mathf.Max(0f, dropImpactTime);
        EnsureBellPool();
    }

    public bool TryBeginCast(
        MannyMarkerSyncedLocomotion locomotion,
        Vector3 facingDirection,
        out float duration)
    {
        duration = 0f;
        if (!isActiveAndEnabled ||
            templeBellPrefab == null ||
            summonAnimation == null ||
            summonPending ||
            locomotion == null)
        {
            return false;
        }

        if (!locomotion.TryPlayRoarClipForDuration(
                summonAnimation,
                summonAnimation.length / SummonPlaybackSpeed,
                out duration))
        {
            return false;
        }

        pendingSummonDirection = NormalizeFacing(facingDirection);
        Vector3 predictedOrigin =
            transform.position +
            pendingSummonDirection * ForwardDistance;
        BossCounterUtility.ReserveOpenCounters(
            predictedOrigin,
            EffectiveShockwaveRadius);
        pendingSummonElapsed = 0f;
        pendingSummonDuration = Mathf.Max(duration, 0.01f);
        summonPending = true;
        return true;
    }

    /// <summary>데이터 에셋이 있으면 그 값이 프리팹에 굳은 값을 이긴다.</summary>
    void ApplySfxSet()
    {
        if (sfxSet == null)
            return;

        MonkSfxSet.Apply(
            sfxSet.bellStrike, ref bellStrikeClip, ref bellStrikeVolume);
        MonkSfxSet.Apply(
            sfxSet.bellElementalStrike,
            ref bellLightningStrikeClip,
            ref bellIceStrikeClip,
            ref bellElementalStrikeVolume);
        MonkSfxSet.Apply(
            sfxSet.bellDropImpact,
            ref bellDropImpactClip,
            ref bellDropImpactVolume);
    }

    void Update()
    {
        if (!summonPending)
            return;

        pendingSummonElapsed += Time.deltaTime;
        float normalizedTime = Mathf.Clamp01(
            pendingSummonElapsed /
            Mathf.Max(pendingSummonDuration, 0.01f));
        if (normalizedTime + 0.0001f < SummonNormalizedTime)
            return;

        summonPending = false;
        TryCast(pendingSummonDirection);
    }

    public bool TryCast(Vector3 facingDirection)
    {
        if (!isActiveAndEnabled || templeBellPrefab == null)
            return false;

        facingDirection.y = 0f;
        if (facingDirection.sqrMagnitude <= 0.0001f)
            facingDirection = transform.forward;
        facingDirection.y = 0f;
        if (facingDirection.sqrMagnitude <= 0.0001f)
            facingDirection = Vector3.forward;
        facingDirection.Normalize();

        Vector3 spawnPosition =
            transform.position + facingDirection * ForwardDistance;
        spawnPosition = ResolveGroundPosition(spawnPosition);
        float groundHeight = spawnPosition.y;
        if (MonkTempleBellStaffGroundBurstVfx.Play(
                spawnPosition,
                facingDirection) != null)
        {
            LastStaffGroundBurstPosition = spawnPosition;
            StaffGroundBurstCount++;
        }
        Quaternion spawnRotation = Quaternion.LookRotation(
            facingDirection,
            Vector3.up);
        GameObject bell = AcquireBell();
        if (bell == null)
            return false;
        bell.transform.SetPositionAndRotation(
            spawnPosition,
            spawnRotation);
        AlignBottomToGround(bell, spawnPosition.y);
        spawnPosition = bell.transform.position;
        MonkTempleBellTarget bellTarget =
            bell.GetComponent<MonkTempleBellTarget>();
        bellTarget.Configure(
            GetComponentInParent<WebGLTestPlayerController>(),
            groundHeight,
            EffectiveShockwaveRadius,
            ShockwaveDamage,
            ShockwaveExpansionDuration,
            LandingStunDuration,
            ElementalCrowdControlChance,
            LightningStunDuration,
            IceFreezeDuration,
            AggroRadius,
            shockwaveTargetLayers,
            showShockwaveDebug,
            showCollisionDebug,
            bellStrikeClip,
            BellStrikeVolume,
            bellLightningStrikeClip,
            bellIceStrikeClip,
            BellElementalStrikeVolume);
        MonkTempleBellSummonVfx summonVfx =
            bell.GetComponent<MonkTempleBellSummonVfx>();
        summonVfx.Initialize(
            bellTarget,
            spawnPosition,
            bellDropImpactClip,
            BellDropImpactVolume,
            BellDropImpactTime);
        MonkTempleBellShatterVfx shatterVfx =
            bell.GetComponent<MonkTempleBellShatterVfx>();
        shatterVfx.Initialize(
            Lifetime + MonkTempleBellSummonVfx.DropDuration,
            ReturnBellAfterShatter);

        activeBells.Add(bell);
        LastSpawnedBell = bell;
        LastSpawnedTarget = bellTarget;
        LastSpawnPosition = spawnPosition;
        SpawnCount++;
        return true;
    }

    void OnDisable()
    {
        summonPending = false;
        pendingSummonElapsed = 0f;
        pendingSummonDuration = 0f;
        while (activeBells.Count > 0)
            ReturnBell(activeBells[activeBells.Count - 1]);
        LastSpawnedBell = null;
        LastSpawnedTarget = null;
    }

    void OnDestroy()
    {
        for (int index = 0; index < allBells.Count; index++)
        {
            if (allBells[index] != null)
                Destroy(allBells[index]);
        }
        activeBells.Clear();
        availableBells.Clear();
        idleBells.Clear();
        allBells.Clear();
    }

    void EnsureBellPool()
    {
        if (templeBellPrefab == null)
            return;
        while (allBells.Count < PrewarmBellCount)
        {
            GameObject bell = CreatePooledBell();
            if (bell == null)
                break;
            ReturnBell(bell);
        }
    }

    GameObject AcquireBell()
    {
        while (availableBells.Count > 0)
        {
            GameObject bell = availableBells.Dequeue();
            if (bell == null)
                continue;
            idleBells.Remove(bell);
            bell.transform.SetParent(null, true);
            bell.SetActive(true);
            return bell;
        }

        GameObject created = CreatePooledBell();
        if (created != null)
            created.SetActive(true);
        return created;
    }

    GameObject CreatePooledBell()
    {
        if (templeBellPrefab == null)
            return null;

        GameObject bell = new("MonkTempleBell_Pooled")
        {
            hideFlags = HideFlags.DontSave,
        };
        bell.transform.SetPositionAndRotation(
            transform.position,
            transform.rotation);
        GameObject bellVisual = Instantiate(
            templeBellPrefab,
            bell.transform,
            false);
        bellVisual.name = "SM_TempleBell_Visual";

        MonkTempleBellTarget bellTarget =
            bell.AddComponent<MonkTempleBellTarget>();
        bellTarget.Configure(
            GetComponentInParent<WebGLTestPlayerController>(),
            transform.position.y,
            EffectiveShockwaveRadius,
            ShockwaveDamage,
            ShockwaveExpansionDuration,
            LandingStunDuration,
            ElementalCrowdControlChance,
            LightningStunDuration,
            IceFreezeDuration,
            AggroRadius,
            shockwaveTargetLayers,
            showShockwaveDebug,
            showCollisionDebug,
            bellStrikeClip,
            BellStrikeVolume,
            bellLightningStrikeClip,
            bellIceStrikeClip,
            BellElementalStrikeVolume);
        MonkTempleBellSummonVfx summonVfx =
            bell.AddComponent<MonkTempleBellSummonVfx>();
        summonVfx.Prepare(bellTarget);
        bell.AddComponent<MonkTempleBellShatterVfx>();
        allBells.Add(bell);
        return bell;
    }

    void ReturnBellAfterShatter(MonkTempleBellShatterVfx shatterVfx)
    {
        if (shatterVfx != null)
            ReturnBell(shatterVfx.gameObject);
    }

    void ReturnBell(GameObject bell)
    {
        if (bell == null || idleBells.Contains(bell))
            return;
        activeBells.Remove(bell);
        MonkTempleBellTarget target =
            bell.GetComponent<MonkTempleBellTarget>();
        target?.StopForPool();
        MonkTempleBellSummonVfx summon =
            bell.GetComponent<MonkTempleBellSummonVfx>();
        summon?.StopForPool();
        MonkTempleBellShatterVfx shatter =
            bell.GetComponent<MonkTempleBellShatterVfx>();
        shatter?.StopForPool();
        bell.transform.SetParent(EnsureBellPoolRoot(), false);
        bell.SetActive(false);
        idleBells.Add(bell);
        availableBells.Enqueue(bell);
        if (LastSpawnedBell == bell)
        {
            LastSpawnedBell = null;
            LastSpawnedTarget = null;
        }
    }

    Transform EnsureBellPoolRoot()
    {
        if (bellPoolRoot != null)
            return bellPoolRoot;
        GameObject rootObject = new("MonkTempleBellPool")
        {
            hideFlags = HideFlags.DontSave,
        };
        rootObject.transform.SetParent(transform, false);
        bellPoolRoot = rootObject.transform;
        return bellPoolRoot;
    }

    void OnValidate()
    {
        forwardDistance = Mathf.Max(0f, forwardDistance);
        lifetime = Mathf.Max(0.1f, lifetime);
        landingStunDuration = Mathf.Max(0.05f, landingStunDuration);
        aggroRadius = Mathf.Max(0.1f, aggroRadius);
        shockwaveRadius = Mathf.Max(0.01f, shockwaveRadius);
        shockwaveDamage = Mathf.Max(0f, shockwaveDamage);
        shockwaveExpansionDuration = Mathf.Max(
            0.01f,
            shockwaveExpansionDuration);
        elementalCrowdControlChance = Mathf.Clamp01(
            elementalCrowdControlChance);
        lightningStunDuration = Mathf.Max(0.05f, lightningStunDuration);
        iceFreezeDuration = Mathf.Max(0.5f, iceFreezeDuration);
        bellStrikeVolume = Mathf.Clamp(bellStrikeVolume, 0f, 2f);
        bellElementalStrikeVolume = Mathf.Clamp01(
            bellElementalStrikeVolume);
        bellDropImpactVolume = Mathf.Clamp01(bellDropImpactVolume);
        bellDropImpactTime = Mathf.Max(0f, bellDropImpactTime);
        groundProbeHeight = Mathf.Max(0.1f, groundProbeHeight);
        groundProbeDistance = Mathf.Max(0.1f, groundProbeDistance);
        groundOffset = Mathf.Max(0f, groundOffset);
        summonPlaybackSpeed = Mathf.Max(0.1f, summonPlaybackSpeed);
        summonFrame = Mathf.Max(0, summonFrame);
    }

    void ResolveAugmentStats()
    {
        augmentStats ??= GetComponentInParent<PlayerAugmentStats>();
        augmentStats ??= FindFirstObjectByType<PlayerAugmentStats>();
    }

    static Vector3 NormalizeFacing(Vector3 facingDirection)
    {
        facingDirection.y = 0f;
        if (facingDirection.sqrMagnitude <= 0.0001f)
            facingDirection = Vector3.forward;
        return facingDirection.normalized;
    }

    Vector3 ResolveGroundPosition(Vector3 requestedPosition)
    {
        Vector3 probeOrigin =
            requestedPosition + Vector3.up * groundProbeHeight;
        int hitCount = Physics.RaycastNonAlloc(
            probeOrigin,
            Vector3.down,
            groundHitBuffer,
            groundProbeHeight + groundProbeDistance,
            groundLayers,
            QueryTriggerInteraction.Ignore);
        float closestDistance = float.PositiveInfinity;
        Vector3 closestPoint = default;
        bool foundGround = false;
        for (int index = 0; index < hitCount; index++)
        {
            RaycastHit hit = groundHitBuffer[index];
            if (hit.collider == null ||
                hit.collider.GetComponentInParent<MonkTempleBellTarget>() !=
                null ||
                hit.distance >= closestDistance)
            {
                continue;
            }

            closestDistance = hit.distance;
            closestPoint = hit.point;
            foundGround = true;
        }

        if (foundGround)
            return closestPoint + Vector3.up * groundOffset;

        requestedPosition.y = transform.position.y + groundOffset;
        return requestedPosition;
    }

    static void AlignBottomToGround(GameObject bell, float groundHeight)
    {
        Renderer[] renderers = bell.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return;

        Bounds combinedBounds = renderers[0].bounds;
        for (int index = 1; index < renderers.Length; index++)
            combinedBounds.Encapsulate(renderers[index].bounds);

        Vector3 position = bell.transform.position;
        position.y += groundHeight - combinedBounds.min.y;
        bell.transform.position = position;
    }
}
