using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Monk E. A fast ground wave reconstructs NS_Ice_Magic_IceSpike: crystal
/// clusters rise along the cast line and a larger cluster erupts at its end.
/// Damage and freeze are applied when the visible wave reaches each enemy.
/// </summary>
[DisallowMultipleComponent]
public sealed class MonkIceSpikeSkill : MonoBehaviour
{
    public const int ReleaseFrame = 9;
    const int GroundWaveWallHitCapacity = 32;
    const int GroundWaveWallOverlapCapacity = 8;
    const float LightningWallProbeHeight = 0.24f;
    const float LightningWallProbeRadius = 0.09f;
    const float LightningWallStopPadding = 0.08f;
    const float LightningMinimumStoppedDistance = 0.12f;
    const float IceWallProbeHeight = 0.4f;
    const float IceWallStopPadding =
        MonkIceSpikeVfx.EndpointSpikeScatterRadius -
        MonkIceSpikeVfx.PrimarySpikeScatterRadius + 0.08f;
    const float IceMinimumStoppedDistance = 0.12f;
    const float GroundWaveWallNormalUpLimit = 0.65f;
    const float BaseIceVisualSpacing = 0.135f;

    static readonly RaycastHit[] GroundWaveWallHits =
        new RaycastHit[GroundWaveWallHitCapacity];
    static readonly Collider[] GroundWaveWallOverlaps =
        new Collider[GroundWaveWallOverlapCapacity];

    [Header("Cast")]
    [SerializeField, Min(1f)] float maximumRange = 7f;
    [SerializeField, Min(0.5f)] float minimumRange = 7f;
    [SerializeField, Min(0.1f)] float travelDuration = 0.3f;
    [SerializeField, Min(0.04f)] float primarySpikeSpacing = 0.05f;
    [SerializeField, Range(2, 10)] int endpointSpikeCount = 10;

    [Header("Impact")]
    [SerializeField, Min(0.1f)] float lineHitRadius = 0.9f;
    [SerializeField, Min(0.1f)] float endpointHitRadius = 1.65f;
    [SerializeField, Min(0f)] float damage = 28f;
    [SerializeField, Min(0f)] float freezeDuration = 2.25f;

    [Header("Ground placement")]
    [SerializeField] LayerMask groundLayers =
        ~((1 << 7) | (1 << 8));
    [SerializeField, Min(0f)] float groundOffset = 0.025f;

    [Header("Element audio")]
    [SerializeField] AudioClip lightningCastClip;
    [SerializeField] AudioClip iceCastClip;
    [Tooltip("몽크 사운드 데이터 에셋. 넣으면 위 클립·아래 음량을 덮어쓴다.")]
    [SerializeField] MonkSfxSet sfxSet;
    [SerializeField, Range(0f, 1f)] float lightningCastVolume = 0.9f;
    [SerializeField, Range(0f, 1f)] float iceCastVolume = 0.9f;

    [Header("Extracted Ice Magic assets")]
    [SerializeField] GameObject crystalModel;
    [SerializeField] Texture2D noiseTexture;
    [SerializeField] Texture2D normalTexture;
    [SerializeField] Shader crystalShader;
    [SerializeField] Shader groundShader;
    [SerializeField] Shader sparkShader;

    readonly List<ActiveWave> activeWaves = new();
    readonly List<ActiveLightningStrike> activeLightningStrikes = new();
    PlayerCharacterHost characterHost;
    WebGLTestPlayerController playerController;
    MonkElementSelection elementSelection;
    MonkVfxPool vfxPool;
    PlayerAugmentStats augmentStats;

    public int CastCount { get; private set; }
    public int EffectSpawnCount { get; private set; }
    public int NoneSmokeCastCount { get; private set; }
    public int LightningCastCount { get; private set; }
    public int LastHitCount { get; private set; }
    public int LastFreezeAppliedCount { get; private set; }
    public int LastFreezeVisualPlayCount { get; private set; }
    public int LastPrimarySpikeCount { get; private set; }
    public int LastEndpointSpikeCount { get; private set; }
    public float LastCastDistance { get; private set; }
    public Vector3 LastCastOrigin { get; private set; }
    public Vector3 LastCastDirection { get; private set; }
    public MonkIceSpikeVfx LastEffect { get; private set; }
    public MonkElementNoneSmokeVfx LastNoneSmokeEffect { get; private set; }
    public MonkLightningTripleSweepVfx LastLightningEffect { get; private set; }
    public float MaximumRange => maximumRange;
    public float EffectiveMaximumRange
    {
        get
        {
            ResolveOwner();
            return Mathf.Max(minimumRange, maximumRange) *
                (augmentStats != null
                    ? augmentStats.MonkERangeMultiplier
                    : 1f);
        }
    }
    public float EffectiveIceVisualSpacing
    {
        get
        {
            ResolveOwner();
            return BaseIceVisualSpacing *
                (augmentStats != null
                    ? augmentStats.MonkERangeMultiplier
                    : 1f);
        }
    }
    public float TravelDuration => travelDuration;
    public float Damage => damage;
    public float FreezeDuration => freezeDuration;
    public bool HasValidElementAudio =>
        lightningCastClip != null && iceCastClip != null;
    public AudioClip LightningCastClip => lightningCastClip;
    public AudioClip IceCastClip => iceCastClip;
    public float LightningCastVolume =>
        Mathf.Clamp01(lightningCastVolume);
    public float IceCastVolume => Mathf.Clamp01(iceCastVolume);
    public MonkElement CurrentElement
    {
        get
        {
            ResolveOwner();
            return elementSelection != null
                ? elementSelection.CurrentElement
                : MonkElement.None;
        }
    }
    public bool IsIceElementSelected
    {
        get => CurrentElement == MonkElement.Ice;
    }
    public bool HasValidAssets =>
        crystalModel != null &&
        noiseTexture != null &&
        normalTexture != null &&
        crystalShader != null &&
        groundShader != null &&
        sparkShader != null;

    void Awake()
    {
        if (sfxSet != null)
        {
            MonkSfxSet.Apply(
                sfxSet.lightningCast,
                ref lightningCastClip,
                ref lightningCastVolume);
            MonkSfxSet.Apply(
                sfxSet.iceCast, ref iceCastClip, ref iceCastVolume);
        }
        ResolveOwner();
        EnsureVfxPool();
    }

    void OnEnable()
    {
        ResolveOwner();
    }

    void Update()
    {
        ResolveOwner();
        UpdateDamageWaves();
        UpdateLightningDamage();
    }

    void OnDisable()
    {
        activeWaves.Clear();
        activeLightningStrikes.Clear();
    }

    void OnValidate()
    {
        lightningCastVolume = Mathf.Clamp01(lightningCastVolume);
        iceCastVolume = Mathf.Clamp01(iceCastVolume);
    }

    public void Configure(
        GameObject extractedCrystalModel,
        Texture2D extractedNoiseTexture,
        Texture2D extractedNormalTexture,
        Shader iceCrystalShader,
        Shader iceGroundShader,
        Shader iceSparkShader,
        float castMaximumRange,
        float castMinimumRange,
        float waveTravelDuration,
        float spikeSpacing,
        int finalClusterCount,
        float lineRadius,
        float finalRadius,
        float impactDamage,
        float impactFreezeDuration)
    {
        crystalModel = extractedCrystalModel;
        noiseTexture = extractedNoiseTexture;
        normalTexture = extractedNormalTexture;
        crystalShader = iceCrystalShader;
        groundShader = iceGroundShader;
        sparkShader = iceSparkShader;
        maximumRange = Mathf.Max(1f, castMaximumRange);
        minimumRange = Mathf.Clamp(
            castMinimumRange,
            0.5f,
            maximumRange);
        travelDuration = Mathf.Max(0.1f, waveTravelDuration);
        primarySpikeSpacing = Mathf.Max(0.04f, spikeSpacing);
        endpointSpikeCount = Mathf.Clamp(finalClusterCount, 2, 10);
        lineHitRadius = Mathf.Max(0.1f, lineRadius);
        endpointHitRadius = Mathf.Max(0.1f, finalRadius);
        damage = Mathf.Max(0f, impactDamage);
        freezeDuration = Mathf.Max(0f, impactFreezeDuration);
        EnsureVfxPool();
    }

    public void ConfigureAudio(
        AudioClip lightningClip,
        float lightningVolume,
        AudioClip iceClip,
        float iceVolume)
    {
        lightningCastClip = lightningClip;
        lightningCastVolume = Mathf.Clamp01(lightningVolume);
        iceCastClip = iceClip;
        iceCastVolume = Mathf.Clamp01(iceVolume);
    }

    public bool TryCast(
        GameObject instigator,
        EnemyHealth requestedTarget,
        Vector3 requestedAimDirection,
        Vector3 requestedAimWorldPoint,
        out Vector3 castDirection)
    {
        ResolveOwner();
        castDirection = Vector3.zero;
        if (!isActiveAndEnabled ||
            !HasValidAssets ||
            !IsActiveMonk() ||
            !IsIceElementSelected)
        {
            return false;
        }

        ResolveCastGeometry(
            requestedTarget,
            requestedAimDirection,
            requestedAimWorldPoint,
            out castDirection,
            out Vector3 castOrigin,
            out float castDistance);
        castDistance = ResolveIceCastDistance(
            castOrigin,
            castDirection,
            castDistance);

        EnsureVfxPool();
        Quaternion effectRotation = Quaternion.LookRotation(
            castDirection,
            Vector3.up);
        MonkIceSpikeVfx effect = vfxPool != null
            ? vfxPool.AcquireIce(castOrigin, effectRotation)
            : null;
        if (effect == null)
            return false;
        effect.Initialize(
            crystalModel,
            noiseTexture,
            normalTexture,
            crystalShader,
            groundShader,
            sparkShader,
            castDirection,
            castDistance,
            travelDuration,
            EffectiveIceVisualSpacing,
            endpointSpikeCount,
            groundLayers,
            groundOffset);
        if (!effect.IsPlaying)
        {
            if (vfxPool != null)
                vfxPool.Release(effect);
            return false;
        }

        PlayElementCastSound(
            iceCastClip,
            IceCastVolume,
            castOrigin);

        LastEffect = effect;
        LastCastOrigin = castOrigin;
        LastCastDirection = castDirection;
        LastCastDistance = castDistance;
        LastPrimarySpikeCount = effect.PrimarySpikeCount;
        LastEndpointSpikeCount = effect.EndpointSpikeCount;
        LastHitCount = 0;
        LastFreezeAppliedCount = 0;
        LastFreezeVisualPlayCount = 0;
        CastCount++;
        EffectSpawnCount++;

        activeWaves.Add(new ActiveWave(
            instigator != null ? instigator : gameObject,
            castOrigin,
            castDirection,
            castDistance,
            Time.time,
            effect));
        return true;
    }

    public bool TryCastNoneElementSmoke(
        EnemyHealth requestedTarget,
        Vector3 requestedAimDirection,
        Vector3 requestedAimWorldPoint,
        out Vector3 castDirection)
    {
        ResolveOwner();
        castDirection = Vector3.zero;
        if (!isActiveAndEnabled ||
            !IsActiveMonk() ||
            CurrentElement != MonkElement.None)
        {
            return false;
        }

        ResolveCastGeometry(
            requestedTarget,
            requestedAimDirection,
            requestedAimWorldPoint,
            out castDirection,
            out Vector3 castOrigin,
            out float castDistance);

        EnsureVfxPool();
        Quaternion effectRotation = Quaternion.LookRotation(
            castDirection,
            Vector3.up);
        MonkElementNoneSmokeVfx effect = vfxPool != null
            ? vfxPool.AcquireNone(castOrigin, effectRotation)
            : null;
        if (effect == null)
            return false;
        if (!effect.Initialize(
                castDirection,
                castDistance,
                travelDuration,
                primarySpikeSpacing,
                endpointSpikeCount,
                groundLayers,
                groundOffset))
        {
            if (vfxPool != null)
                vfxPool.Release(effect);
            return false;
        }

        LastNoneSmokeEffect = effect;
        NoneSmokeCastCount++;
        return true;
    }

    public bool TryCastLightningElement(
        EnemyHealth requestedTarget,
        Vector3 requestedAimDirection,
        Vector3 requestedAimWorldPoint,
        out Vector3 castDirection)
    {
        ResolveOwner();
        castDirection = Vector3.zero;
        if (!isActiveAndEnabled ||
            !IsActiveMonk() ||
            CurrentElement != MonkElement.Lightning)
        {
            return false;
        }

        ResolveCastGeometry(
            requestedTarget,
            requestedAimDirection,
            requestedAimWorldPoint,
            out castDirection,
            out Vector3 castOrigin,
            out float castDistance);
        castDistance = ResolveLightningCastDistance(
            castOrigin,
            castDirection,
            castDistance);

        EnsureVfxPool();
        Quaternion effectRotation = Quaternion.LookRotation(
            castDirection,
            Vector3.up);
        MonkLightningTripleSweepVfx effect = vfxPool != null
            ? vfxPool.AcquireLightning(castOrigin, effectRotation)
            : null;
        if (effect == null)
            return false;
        if (!effect.Initialize(
                castDirection,
                castDistance,
                groundLayers,
                groundOffset))
        {
            if (vfxPool != null)
                vfxPool.Release(effect);
            return false;
        }

        PlayElementCastSound(
            lightningCastClip,
            LightningCastVolume,
            castOrigin);

        LastLightningEffect = effect;
        LastCastOrigin = castOrigin;
        LastCastDirection = castDirection;
        LastCastDistance = castDistance;
        LastHitCount = 0;
        activeLightningStrikes.Add(new ActiveLightningStrike(
            playerController != null
                ? playerController.gameObject
                : gameObject,
            effect));
        LightningCastCount++;
        return true;
    }

    void PlayElementCastSound(
        AudioClip clip,
        float volume,
        Vector3 position)
    {
        if (clip == null || volume <= 0f)
            return;

        SfxPlayer.Play(
            clip,
            position,
            SfxCategory.Action,
            volume,
            1f,
            0.01f,
            gameObject.GetInstanceID());
    }

    void ResolveCastGeometry(
        EnemyHealth requestedTarget,
        Vector3 requestedAimDirection,
        Vector3 requestedAimWorldPoint,
        out Vector3 castDirection,
        out Vector3 castOrigin,
        out float castDistance)
    {
        Vector3 ownerPosition = playerController != null
            ? playerController.transform.position
            : transform.position;
        Vector3 desiredPoint = requestedAimWorldPoint;
        if (EnemyHoverTargetRuntime.IsTargetable(requestedTarget))
            desiredPoint = ResolveEnemyCenter(requestedTarget);

        Vector3 offset = desiredPoint - ownerPosition;
        offset.y = 0f;
        requestedAimDirection.y = 0f;
        if (offset.sqrMagnitude > 0.01f)
            castDirection = offset.normalized;
        else if (requestedAimDirection.sqrMagnitude > 0.0001f)
            castDirection = requestedAimDirection.normalized;
        else
            castDirection = transform.forward;

        castDirection.y = 0f;
        if (castDirection.sqrMagnitude <= 0.0001f)
            castDirection = Vector3.forward;
        castDirection.Normalize();

        // Niagara's disabled REF sprite still drives the effect at a fixed
        // 1000 cm/s for one second. Cursor/target input chooses direction;
        // both the Ice chain and the None smoke travel the configured range.
        castDistance = EffectiveMaximumRange;
        castOrigin = ResolveGroundPoint(
            ownerPosition + castDirection * 0.62f);
    }

    float ResolveLightningCastDistance(
        Vector3 castOrigin,
        Vector3 castDirection,
        float requestedDistance)
    {
        return ResolveGroundWaveCastDistance(
            castOrigin,
            castDirection,
            requestedDistance,
            LightningWallProbeHeight,
            LightningWallProbeRadius,
            LightningWallStopPadding,
            LightningMinimumStoppedDistance);
    }

    float ResolveIceCastDistance(
        Vector3 castOrigin,
        Vector3 castDirection,
        float requestedDistance)
    {
        return ResolveGroundWaveCastDistance(
            castOrigin,
            castDirection,
            requestedDistance,
            IceWallProbeHeight,
            MonkIceSpikeVfx.PrimarySpikeScatterRadius,
            IceWallStopPadding,
            IceMinimumStoppedDistance);
    }

    float ResolveGroundWaveCastDistance(
        Vector3 castOrigin,
        Vector3 castDirection,
        float requestedDistance,
        float probeHeight,
        float probeRadius,
        float stopPadding,
        float minimumStoppedDistance)
    {
        float safeDistance = Mathf.Max(
            minimumStoppedDistance,
            requestedDistance);
        Vector3 probeOrigin = castOrigin +
            Vector3.up * probeHeight;

        int overlapCount = Physics.OverlapSphereNonAlloc(
            probeOrigin,
            probeRadius,
            GroundWaveWallOverlaps,
            groundLayers,
            QueryTriggerInteraction.Ignore);
        if (overlapCount > 0)
            return minimumStoppedDistance;

        int hitCount = Physics.SphereCastNonAlloc(
            probeOrigin,
            probeRadius,
            castDirection,
            GroundWaveWallHits,
            safeDistance,
            groundLayers,
            QueryTriggerInteraction.Ignore);
        float closestWallDistance = safeDistance;
        for (int index = 0; index < hitCount; index++)
        {
            RaycastHit hit = GroundWaveWallHits[index];
            if (hit.collider == null)
                continue;
            if (Mathf.Abs(Vector3.Dot(hit.normal, Vector3.up)) >
                GroundWaveWallNormalUpLimit)
            {
                continue;
            }

            closestWallDistance = Mathf.Min(
                closestWallDistance,
                hit.distance);
        }

        if (closestWallDistance >= safeDistance)
            return safeDistance;
        return Mathf.Max(
            minimumStoppedDistance,
            closestWallDistance - stopPadding);
    }

    void UpdateDamageWaves()
    {
        for (int index = activeWaves.Count - 1; index >= 0; index--)
        {
            ActiveWave wave = activeWaves[index];
            float progress = Mathf.Clamp01(
                (Time.time - wave.StartedAt) /
                Mathf.Max(0.01f, travelDuration));
            float frontDistance = wave.Distance * progress;
            ApplyWaveHits(wave, frontDistance, progress >= 1f);
            if (progress >= 1f)
                activeWaves.RemoveAt(index);
        }
    }

    void UpdateLightningDamage()
    {
        for (int index = activeLightningStrikes.Count - 1;
             index >= 0;
             index--)
        {
            ActiveLightningStrike strike = activeLightningStrikes[index];
            MonkLightningTripleSweepVfx effect = strike.Effect;
            if (effect == null)
            {
                activeLightningStrikes.RemoveAt(index);
                continue;
            }

            ApplyLightningHits(strike);
            if (effect.DamageWindowComplete)
                activeLightningStrikes.RemoveAt(index);
        }
    }

    void ApplyLightningHits(ActiveLightningStrike strike)
    {
        EnemyHealth[] enemies =
            FindObjectsByType<EnemyHealth>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
        foreach (EnemyHealth enemy in enemies)
        {
            if (enemy == null ||
                strike.HitEnemies.Contains(enemy) ||
                enemy.IsDead)
            {
                continue;
            }

            Vector3 targetCenter = ResolveEnemyCenter(enemy);
            if (!strike.Effect.TryGetDamageContact(
                    targetCenter,
                    lineHitRadius,
                    out Vector3 sourcePoint,
                    out Vector3 hitDirection))
            {
                continue;
            }

            strike.HitEnemies.Add(enemy);
            ApplyLightningHit(
                strike.Instigator,
                enemy,
                sourcePoint,
                hitDirection);
        }
    }

    void ApplyLightningHit(
        GameObject instigator,
        EnemyHealth enemy,
        Vector3 sourcePoint,
        Vector3 direction)
    {
        Collider body = FindBodyCollider(enemy);
        Vector3 targetCenter = ResolveEnemyCenter(enemy);
        Vector3 sample = sourcePoint;
        sample.y = targetCenter.y;
        Vector3 hitPoint = body != null
            ? body.ClosestPoint(sample)
            : targetCenter;

        if (damage > 0f && !enemy.IsDead)
        {
            float outgoingDamage = playerController != null
                ? playerController.ScaleOutgoingDamage(damage)
                : damage;
            enemy.TakeDamage(
                outgoingDamage,
                new DamageInfo(
                    instigator,
                    sourcePoint,
                    hitPoint,
                    direction,
                    DamageType.Lightning));
        }
        LastHitCount++;
    }

    void ApplyWaveHits(
        ActiveWave wave,
        float frontDistance,
        bool includeEndpoint)
    {
        EnemyHealth[] enemies =
            FindObjectsByType<EnemyHealth>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
        foreach (EnemyHealth enemy in enemies)
        {
            if (enemy == null ||
                wave.HitEnemies.Contains(enemy) ||
                enemy.IsDead)
            {
                continue;
            }

            Vector3 targetCenter = ResolveEnemyCenter(enemy);
            Vector3 targetOffset = targetCenter - wave.Origin;
            targetOffset.y = 0f;
            float along = Vector3.Dot(targetOffset, wave.Direction);
            float clampedAlong = Mathf.Clamp(along, 0f, wave.Distance);
            Vector3 closest =
                wave.Origin + wave.Direction * clampedAlong;
            Vector3 lateralOffset = targetCenter - closest;
            lateralOffset.y = 0f;
            bool lineHit =
                along >= -lineHitRadius &&
                along <= frontDistance + lineHitRadius &&
                lateralOffset.magnitude <= lineHitRadius;

            Vector3 endpoint =
                wave.Origin + wave.Direction * wave.Distance;
            Vector3 endpointOffset = targetCenter - endpoint;
            endpointOffset.y = 0f;
            bool endpointHit =
                includeEndpoint &&
                endpointOffset.magnitude <= endpointHitRadius;
            if (!lineHit && !endpointHit)
                continue;

            float contactAlong = Mathf.Min(clampedAlong, frontDistance);
            Vector3 contactPoint =
                wave.Origin + wave.Direction * contactAlong;
            if (IsGroundWaveWallOccluded(contactPoint, targetCenter))
                continue;

            wave.HitEnemies.Add(enemy);
            ApplyHit(wave.Instigator, enemy, closest, wave.Direction);
        }
    }

    bool IsGroundWaveWallOccluded(
        Vector3 sourcePoint,
        Vector3 targetPoint)
    {
        sourcePoint.y += LightningWallProbeHeight;
        targetPoint.y = sourcePoint.y;
        Vector3 toTarget = targetPoint - sourcePoint;
        float distance = toTarget.magnitude;
        if (distance <= 0.0001f)
            return false;

        int hitCount = Physics.RaycastNonAlloc(
            sourcePoint,
            toTarget / distance,
            GroundWaveWallHits,
            distance,
            groundLayers,
            QueryTriggerInteraction.Ignore);
        for (int index = 0; index < hitCount; index++)
        {
            RaycastHit hit = GroundWaveWallHits[index];
            if (hit.collider != null &&
                Mathf.Abs(Vector3.Dot(hit.normal, Vector3.up)) <=
                GroundWaveWallNormalUpLimit)
            {
                return true;
            }
        }

        return false;
    }

    void ApplyHit(
        GameObject instigator,
        EnemyHealth enemy,
        Vector3 sourcePoint,
        Vector3 direction)
    {
        Collider body = FindBodyCollider(enemy);
        Vector3 targetCenter = ResolveEnemyCenter(enemy);
        Vector3 sample = sourcePoint;
        sample.y = targetCenter.y;
        Vector3 hitPoint = body != null
            ? body.ClosestPoint(sample)
            : targetCenter;

        EnemyController enemyController =
            enemy.GetComponent<EnemyController>();
        bool freezeApplied = enemyController != null &&
            enemyController.ApplyCrowdControlStun(
                freezeDuration,
                EnemyCrowdControlMode.Freeze);
        if (freezeApplied)
        {
            EnemyDirectionalFreezeVfx freezeVfx =
                enemy.GetComponent<EnemyDirectionalFreezeVfx>();
            if (freezeVfx == null)
            {
                freezeVfx = enemy.gameObject.AddComponent<
                    EnemyDirectionalFreezeVfx>();
            }

            LastFreezeAppliedCount++;
            if (freezeVfx.Play(freezeDuration, hitPoint, direction))
                LastFreezeVisualPlayCount++;
        }

        if (damage > 0f && !enemy.IsDead)
        {
            float outgoingDamage = playerController != null
                ? playerController.ScaleOutgoingDamage(damage)
                : damage;
            enemy.TakeDamage(
                outgoingDamage,
                new DamageInfo(
                    instigator,
                    sourcePoint,
                    hitPoint,
                    direction));
        }
        LastHitCount++;
    }

    Vector3 ResolveGroundPoint(Vector3 point)
    {
        Ray ray = new(point + Vector3.up * 8f, Vector3.down);
        if (Physics.Raycast(
                ray,
                out RaycastHit hit,
                16f,
                groundLayers,
                QueryTriggerInteraction.Ignore))
        {
            return hit.point + hit.normal * groundOffset;
        }

        point.y = playerController != null
            ? playerController.transform.position.y
            : transform.position.y;
        return point + Vector3.up * groundOffset;
    }

    static Vector3 ResolveEnemyCenter(EnemyHealth enemy)
    {
        Collider collider = FindBodyCollider(enemy);
        if (collider != null)
            return collider.bounds.center;

        Renderer renderer = enemy != null
            ? enemy.GetComponentInChildren<Renderer>()
            : null;
        return renderer != null
            ? renderer.bounds.center
            : enemy.transform.position + Vector3.up * 0.9f;
    }

    static Collider FindBodyCollider(EnemyHealth enemy)
    {
        if (enemy == null)
            return null;
        Collider[] colliders =
            enemy.GetComponentsInChildren<Collider>(false);
        foreach (Collider candidate in colliders)
        {
            if (candidate != null &&
                candidate.enabled &&
                !candidate.isTrigger &&
                candidate.gameObject.activeInHierarchy)
            {
                return candidate;
            }
        }
        return null;
    }

    void ResolveOwner()
    {
        if (characterHost == null)
            characterHost = GetComponentInParent<PlayerCharacterHost>();
        if (playerController == null)
        {
            playerController =
                GetComponentInParent<WebGLTestPlayerController>();
        }
        if (elementSelection == null)
            elementSelection = GetComponent<MonkElementSelection>();
        augmentStats ??= GetComponentInParent<PlayerAugmentStats>();
        augmentStats ??= FindFirstObjectByType<PlayerAugmentStats>();
    }

    void EnsureVfxPool()
    {
        if (vfxPool == null && !TryGetComponent(out vfxPool))
            vfxPool = gameObject.AddComponent<MonkVfxPool>();
        if (vfxPool == null)
            return;

        vfxPool.Configure(
            crystalModel,
            noiseTexture,
            normalTexture,
            crystalShader,
            groundShader,
            sparkShader,
            maximumRange,
            travelDuration,
            primarySpikeSpacing,
            endpointSpikeCount,
            groundLayers,
            groundOffset);
    }

    bool IsActiveMonk()
    {
        if (characterHost == null)
            return true;
        return
            characterHost.ActiveCharacter != null &&
            characterHost.ActiveCharacter.Id == PlayerCharacterId.Monk &&
            characterHost.ActiveVisual == gameObject;
    }

    sealed class ActiveWave
    {
        public ActiveWave(
            GameObject instigator,
            Vector3 origin,
            Vector3 direction,
            float distance,
            float startedAt,
            MonkIceSpikeVfx effect)
        {
            Instigator = instigator;
            Origin = origin;
            Direction = direction;
            Distance = distance;
            StartedAt = startedAt;
            Effect = effect;
        }

        public GameObject Instigator { get; }
        public Vector3 Origin { get; }
        public Vector3 Direction { get; }
        public float Distance { get; }
        public float StartedAt { get; }
        public MonkIceSpikeVfx Effect { get; }
        public HashSet<EnemyHealth> HitEnemies { get; } = new();
    }

    sealed class ActiveLightningStrike
    {
        public ActiveLightningStrike(
            GameObject instigator,
            MonkLightningTripleSweepVfx effect)
        {
            Instigator = instigator;
            Effect = effect;
        }

        public GameObject Instigator { get; }
        public MonkLightningTripleSweepVfx Effect { get; }
        public HashSet<EnemyHealth> HitEnemies { get; } = new();
    }
}
