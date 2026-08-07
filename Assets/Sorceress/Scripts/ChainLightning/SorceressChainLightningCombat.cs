using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 소서리스 우클릭 연쇄 번개다. 손에서 던진 번개가 첫 대상에 도착하면 하늘에서
/// 낙뢰가 떨어지고, 이후에는 가까운 적에게 전이한 뒤 다시 낙뢰를 떨어뜨린다.
/// 전이 번개는 다음 대상을 보여주는 연출이며 실제 피해는 낙뢰 순간에만 적용한다.
/// </summary>
[DisallowMultipleComponent]
public sealed class SorceressChainLightningCombat : MonoBehaviour
{
    const string ShaderResourcePath =
        "VFX/ChainLightning/ChainLightningAdditive";
    const string BoltAtlasResourcePath =
        "VFX/ChainLightning/Textures/T_ChainLightningAtlas";
    const string ImpactAtlasResourcePath =
        "VFX/ChainLightning/Textures/T_ChainLightningImpactAtlas";

    const int BoltAtlasRows = 4;
    const int ImpactAtlasColumns = 4;
    const int ImpactAtlasRows = 4;
    const int BoltPoolSize = 32;
    const int ImpactPoolSize = 16;
    const int LightPoolSize = 8;
    const int TargetBufferSize = 64;
    const int BoltPathPointCount = 11;
    const int CompanionCurrentsPerBolt = 3;
    const int CompanionPathPointCount = 7;
    const float BoltNoiseRefreshInterval = 0.042f;
    const float TravelingBoltAfterglow = 0.1f;
    const float CastAnimationDuration = 1f;
    const int CastReleaseFrame = 35;
    const int CastLastFrame = 69;
    const float CastReleaseTime =
        CastAnimationDuration * CastReleaseFrame / CastLastFrame;
    const float HandCastForwardOffset = 0.08f;
    const string MixamoLeftHandBoneName = "mixamorig:LeftHand";
    const string MixamoRightHandBoneName = "mixamorig:RightHand";

    static readonly int MainTextureId = Shader.PropertyToID("_MainTex");
    static readonly int TintId = Shader.PropertyToID("_Tint");
    static readonly int AtlasStId = Shader.PropertyToID("_AtlasST");
    static readonly int OpacityId = Shader.PropertyToID("_Opacity");
    static SorceressChainLightningCombat externalStrikeVisual;

    [Header("Combat")]
    [SerializeField, Min(0f)] float firstHitDamage = 22f;
    [SerializeField, Range(0.1f, 1f)] float chainDamageMultiplier = 0.8f;
    [SerializeField, Range(1, 8)] int maximumTargets = 4;
    [SerializeField, Min(1f)] float castRange = 14f;
    [SerializeField, Min(0.5f)] float chainRadius = 5.5f;
    [SerializeField, Min(0.1f)] float cooldownSeconds = 0.8f;
    [SerializeField, Range(0.01f, 0.3f)] float chainDelaySeconds = 0.04f;

    [Header("Aim assistance")]
    [SerializeField, Min(0.1f)] float aimAssistRadius = 2.4f;
    [SerializeField, Range(1f, 60f)] float aimAssistAngle = 22f;
    [SerializeField] LayerMask targetLayers = 1 << 8;

    [Header("Cast Animation")]
    [SerializeField] AnimationClip castAnimationClip;

    [Header("Audio")]
    [SerializeField] SorceressSfxSet sfx;

    [Header("Visuals")]
    [SerializeField] LayerMask groundLayers = 1 << 6;
    [SerializeField, Min(0.5f)] float firstStrikeHeight = 12f;
    [SerializeField, Min(0.01f)] float boltWidth = 0.72f;
    [SerializeField, Min(1f)] float projectileSpeed = 43.4f;
    [SerializeField, Min(0.1f)] float projectileSegmentLength = 5.2f;
    [SerializeField, Min(0.01f)] float minimumTravelSeconds = 0.08f;
    [SerializeField, Min(0.01f)] float firstBoltLifetime = 0.2f;
    [SerializeField, Min(0.01f)] float chainBoltLifetime = 0.16f;
    [SerializeField, Min(0.01f)] float impactLifetime = 0.24f;
    [SerializeField, Min(0.05f)] float firstImpactSize = 1.35f;
    [SerializeField, Min(0.05f)] float chainImpactSize = 0.95f;
    [SerializeField, Min(0f)] float travelJitter = 0.24f;
    [SerializeField, Range(1, 8)] int sparksPerStrike = 5;
    [SerializeField, Min(0f)] float strikeLightIntensity = 3.8f;
    [SerializeField, Min(0f)] float strikeLightSeconds = 0.13f;
    [SerializeField, ColorUsage(false, true)] Color boltTint =
        new(1.25f, 1.25f, 1.4f, 1f);
    [SerializeField, ColorUsage(false, true)] Color boltGlowTint =
        new(0.14f, 0.48f, 1.35f, 1f);
    [SerializeField, ColorUsage(false, true)] Color boltCoreTint =
        new(2.1f, 2.2f, 2.35f, 1f);
    [SerializeField, ColorUsage(false, true)] Color impactTint =
        new(1.05f, 1.1f, 1.3f, 1f);
    [SerializeField, ColorUsage(false, true)] Color shockFlashColor =
        new(1.1f, 1.5f, 2.45f, 1f);
    [SerializeField, Min(0.01f)] float shockFlashSeconds = 0.15f;

    readonly Collider[] targetBuffer = new Collider[TargetBufferSize];
    readonly HashSet<EnemyHealth> candidateSet = new();
    readonly List<BoltSlot> boltSlots = new(BoltPoolSize);
    readonly List<ImpactSlot> impactSlots = new(ImpactPoolSize);
    readonly List<LightSlot> lightSlots = new(LightPoolSize);

    WebGLTestPlayerController playerController;
    Transform leftCastHand;
    Transform rightCastHand;
    Transform worldEffectRoot;
    SorceressHandChargeVfx leftHandChargeVfx;
    SorceressHandChargeVfx rightHandChargeVfx;
    Material sharedMaterial;
    Mesh sharedQuad;
    Texture2D boltAtlas;
    Texture2D impactAtlas;
    Camera targetCamera;
    float nextCastAt;
    int nextBoltSlot;
    int nextImpactSlot;
    int nextLightSlot;
    int castSequence;
    bool resourcesReady;
    bool nextCastUsesLeftHand;
    AudioClip previousCastClip;
    AudioClip previousBounceClip;

    public AnimationClip CastAnimationClip => castAnimationClip;
    public bool HasValidCastAnimation => castAnimationClip != null;

    public void ConfigureCastAnimation(AnimationClip animationClip)
    {
        castAnimationClip = animationClip;
    }

    public void ConfigureAudio(SorceressSfxSet sorceressSfx)
    {
        sfx = sorceressSfx;
    }

    /// <summary>
    /// 다른 전투 시스템이 소서리스 RMB의 하늘 낙뢰 연출만 재사용할 때 호출한다.
    /// 피해와 연쇄 판정은 호출자가 소유하며, 이 메서드는 시각 효과만 재생한다.
    /// </summary>
    public static void PrewarmExternalSkyStrike(
        WebGLTestPlayerController owner = null)
    {
        EnsureExternalStrikeVisual(owner);
    }

    public static bool PlayExternalSkyStrike(
        Vector3 hitPoint,
        EnemyHealth struckEnemy = null,
        WebGLTestPlayerController owner = null)
    {
        SorceressChainLightningCombat visual =
            EnsureExternalStrikeVisual(owner);
        if (visual == null || !visual.resourcesReady)
            return false;

        visual.transform.position = hitPoint;
        int sequence = ++visual.castSequence;
        Vector3 strikeStart =
            hitPoint + Vector3.up * Mathf.Max(0.5f, visual.firstStrikeHeight);
        visual.SpawnBolt(
            strikeStart,
            hitPoint,
            visual.boltWidth * 1.18f,
            visual.firstBoltLifetime,
            sequence);
        visual.SpawnStrikeEffects(
            hitPoint,
            visual.firstImpactSize,
            sequence,
            true);
        visual.PlayShockFlash(struckEnemy);
        return true;
    }

    static SorceressChainLightningCombat EnsureExternalStrikeVisual(
        WebGLTestPlayerController owner)
    {
        if (externalStrikeVisual == null)
        {
            GameObject effectRoot = new("ExternalSkyLightningVfx")
            {
                hideFlags = HideFlags.DontSave,
            };
            externalStrikeVisual =
                effectRoot.AddComponent<SorceressChainLightningCombat>();
        }

        if (owner != null)
            externalStrikeVisual.playerController = owner;
        externalStrikeVisual.EnsureResources();
        return externalStrikeVisual;
    }

    sealed class BoltSlot
    {
        public GameObject GameObject;
        public LineRenderer GlowRenderer;
        public LineRenderer Renderer;
        public LineRenderer CoreRenderer;
        public MaterialPropertyBlock GlowProperties;
        public MaterialPropertyBlock Properties;
        public MaterialPropertyBlock CoreProperties;
        public float StartedAt;
        public float ExpiresAt;
        public float BaseWidth;
        public bool IsTraveling;
        public Vector3 Start;
        public Vector3 End;
        public int VariantSeed;
        public int NoiseGeneration;
        public float NextNoiseRefreshAt;
        public readonly Vector3[] Path =
            new Vector3[BoltPathPointCount];
        public readonly List<BoltCompanionSlot> CompanionCurrents =
            new(CompanionCurrentsPerBolt);
    }

    sealed class BoltCompanionSlot
    {
        public GameObject GameObject;
        public LineRenderer GlowRenderer;
        public LineRenderer CoreRenderer;
        public MaterialPropertyBlock GlowProperties;
        public MaterialPropertyBlock CoreProperties;
        public readonly Vector3[] Path =
            new Vector3[CompanionPathPointCount];
    }

    sealed class ImpactSlot
    {
        public GameObject GameObject;
        public Transform Transform;
        public MeshRenderer Renderer;
        public MaterialPropertyBlock Properties;
        public float StartedAt;
        public float ExpiresAt;
        public float BaseSize;
        public float CameraAngle;
        public bool FacesCamera;
    }

    sealed class LightSlot
    {
        public GameObject GameObject;
        public Light Light;
        public float StartedAt;
        public float ExpiresAt;
        public float BaseIntensity;
    }

    void Awake()
    {
        ResolveDependencies();
        EnsureResources();
        EnsureHandChargeVfx();
    }

    void OnEnable()
    {
        nextCastUsesLeftHand = false;
        ResolveDependencies();
        EnsureResources();
        EnsureHandChargeVfx();
    }

    void OnDisable()
    {
        StopAllCoroutines();
        leftHandChargeVfx?.StopImmediately();
        rightHandChargeVfx?.StopImmediately();
        nextCastAt = 0f;
        HideAllEffects();
    }

    void OnDestroy()
    {
        if (externalStrikeVisual == this)
            externalStrikeVisual = null;
        if (worldEffectRoot != null)
            Destroy(worldEffectRoot.gameObject);
        if (sharedMaterial != null)
            Destroy(sharedMaterial);
        if (sharedQuad != null)
            Destroy(sharedQuad);
    }

    void OnValidate()
    {
        maximumTargets = Mathf.Clamp(maximumTargets, 1, 8);
        castRange = Mathf.Max(1f, castRange);
        chainRadius = Mathf.Max(0.5f, chainRadius);
        chainDelaySeconds = Mathf.Clamp(chainDelaySeconds, 0.01f, 0.3f);
        projectileSpeed = Mathf.Max(1f, projectileSpeed);
        projectileSegmentLength = Mathf.Max(0.1f, projectileSegmentLength);
        minimumTravelSeconds = Mathf.Max(0.01f, minimumTravelSeconds);
        travelJitter = Mathf.Max(0f, travelJitter);
        sparksPerStrike = Mathf.Clamp(sparksPerStrike, 1, 8);
        strikeLightIntensity = Mathf.Max(0f, strikeLightIntensity);
        strikeLightSeconds = Mathf.Max(0f, strikeLightSeconds);
        shockFlashSeconds = Mathf.Max(0.01f, shockFlashSeconds);
    }

    void Update()
    {
        UpdateBoltSlots();
        UpdateImpactSlots();
        UpdateLightSlots();
    }

    /// <summary>
    /// 우클릭 입력이 선택한 적을 우선 사용하고, 선택된 적이 없으면 마우스 지점과
    /// 조준 방향에 가까운 첫 대상을 찾는다. 유효한 적이 전혀 없으면 조준 방향으로
    /// 번개를 발사하되 피해와 연쇄는 발생시키지 않는다.
    /// </summary>
    public bool TryCast(
        GameObject instigator,
        EnemyHealth preferredTarget,
        Vector3 aimDirection,
        Vector3 aimWorldPoint,
        out Vector3 castDirection)
    {
        castDirection = Vector3.zero;
        if (!isActiveAndEnabled ||
            !resourcesReady)
        {
            return false;
        }

        ResolveDependencies();
        if ((playerController == null ||
             !playerController.SkillCooldownsDisabled) &&
            Time.time + 0.0001f < nextCastAt)
        {
            return false;
        }
        Transform owner = playerController != null
            ? playerController.transform
            : transform.root;
        castDirection = ResolveCastDirection(
            owner,
            aimDirection,
            aimWorldPoint);
        EnemyHealth firstTarget = FindFirstTarget(
            owner.position,
            preferredTarget,
            castDirection,
            aimWorldPoint);
        if (firstTarget != null)
        {
            Vector3 targetDirection =
                GetTargetPoint(firstTarget) - owner.position;
            targetDirection.y = 0f;
            if (targetDirection.sqrMagnitude > 0.0001f)
                castDirection = targetDirection.normalized;
        }

        EnsureHandChargeVfx();
        bool useLeftHand = nextCastUsesLeftHand;
        Transform castingHand = useLeftHand
            ? leftCastHand
            : rightCastHand;
        SorceressHandChargeVfx chargeVfx = useLeftHand
            ? leftHandChargeVfx
            : rightHandChargeVfx;

        if (castingHand == null)
        {
            useLeftHand = !useLeftHand;
            castingHand = useLeftHand
                ? leftCastHand
                : rightCastHand;
            chargeVfx = useLeftHand
                ? leftHandChargeVfx
                : rightHandChargeVfx;
        }

        if (!PlayUpperBodyAttack(useLeftHand))
            return false;

        chargeVfx?.Play(
            ScaleActionDuration(CastReleaseTime),
            castDirection);
        PlayCastSound(CastOrigin(castDirection, castingHand));
        BeginCooldown();
        nextCastUsesLeftHand = !nextCastUsesLeftHand;
        if (firstTarget == null)
        {
            StartCoroutine(PlayUntargetedCast(
                castDirection,
                castSequence,
                castingHand,
                chargeVfx));
            return true;
        }

        StartCoroutine(PlayCastSequence(
            instigator != null ? instigator : owner.gameObject,
            firstTarget,
            castDirection,
            castSequence,
            castingHand,
            chargeVfx));
        return true;
    }

    bool PlayUpperBodyAttack(bool useLeftHand)
    {
        MannyMarkerSyncedLocomotion locomotion =
            playerController?.MarkerSyncedLocomotion;
        return
            locomotion != null &&
            locomotion.TryPlayUpperBodyAttackClipForDuration(
                useLeftHand && castAnimationClip != null
                    ? castAnimationClip
                    : locomotion.UpperBodyAttackClip,
                ScaleActionDuration(CastAnimationDuration),
                out _);
    }

    void BeginCooldown()
    {
        nextCastAt = Time.time +
            (playerController != null &&
             playerController.SkillCooldownsDisabled
                ? 0f
                : Mathf.Max(
                    0.1f,
                    ScaleActionDuration(cooldownSeconds)));
        castSequence++;
    }

    IEnumerator PlayUntargetedCast(
        Vector3 direction,
        int sequence,
        Transform castingHand,
        SorceressHandChargeVfx chargeVfx)
    {
        yield return WaitForSkillReleaseFrame();

        chargeVfx?.StopImmediately();
        Vector3 start = CastOrigin(direction, castingHand);
        Vector3 end =
            start +
            direction * Mathf.Max(1f, castRange);

        SpawnImpact(start, chainImpactSize * 0.55f, sequence);
        yield return TravelBolt(
            start,
            end,
            null,
            projectileSpeed,
            boltWidth,
            sequence);
    }

    static Vector3 ResolveCastDirection(
        Transform owner,
        Vector3 aimDirection,
        Vector3 aimWorldPoint)
    {
        aimDirection.y = 0f;
        if (aimDirection.sqrMagnitude <= 0.0001f)
        {
            aimDirection = aimWorldPoint - owner.position;
            aimDirection.y = 0f;
        }
        if (aimDirection.sqrMagnitude <= 0.0001f)
            aimDirection = owner.forward;

        return aimDirection.normalized;
    }

    IEnumerator PlayCastSequence(
        GameObject instigator,
        EnemyHealth firstTarget,
        Vector3 castDirection,
        int sequence,
        Transform castingHand,
        SorceressHandChargeVfx chargeVfx)
    {
        yield return WaitForSkillReleaseFrame();
        chargeVfx?.StopImmediately();
        Vector3 transferStart = CastOrigin(castDirection, castingHand);
        if (!IsTargetable(firstTarget))
            yield break;

        HashSet<EnemyHealth> visited = new();
        EnemyHealth current = firstTarget;
        SpawnImpact(transferStart, chainImpactSize * 0.55f, sequence);

        yield return TravelBolt(
            transferStart,
            GetTargetPoint(firstTarget),
            firstTarget,
            projectileSpeed,
            boltWidth,
            sequence);

        int targetLimit = Mathf.Clamp(maximumTargets, 1, 8);
        for (int chainIndex = 0;
             chainIndex < targetLimit && IsTargetable(current);
             chainIndex++)
        {
            visited.Add(current);
            Vector3 hitPoint = GetTargetPoint(current);
            bool first = chainIndex == 0;
            Vector3 strikeStart =
                hitPoint +
                Vector3.up * Mathf.Max(0.5f, firstStrikeHeight);

            SpawnBolt(
                strikeStart,
                hitPoint,
                first ? boltWidth * 1.18f : boltWidth,
                first ? firstBoltLifetime : chainBoltLifetime,
                sequence + chainIndex);
            SpawnStrikeEffects(
                hitPoint,
                first ? firstImpactSize : chainImpactSize,
                sequence * 5 + chainIndex,
                first);

            float damage =
                Mathf.Max(0f, firstHitDamage) *
                Mathf.Pow(
                    Mathf.Clamp(chainDamageMultiplier, 0.1f, 1f),
                    chainIndex);
            if (playerController != null)
                damage = playerController.ScaleOutgoingDamage(damage);
            Vector3 hitDirection = hitPoint - strikeStart;
            current.TakeDamage(
                damage,
                new DamageInfo(
                    instigator,
                    strikeStart,
                    hitPoint,
                    hitDirection,
                    DamageType.Lightning));
            PlayShockFlash(current);

            EnemyHealth next = FindNextTarget(hitPoint, visited);
            if (next == null)
                yield break;

            yield return new WaitForSeconds(
                ScaleActionDuration(
                    Mathf.Clamp(chainDelaySeconds, 0.01f, 0.3f)));

            PlayBounceSound(hitPoint);
            yield return TravelBolt(
                hitPoint,
                GetTargetPoint(next),
                next,
                projectileSpeed * 1.35f,
                boltWidth * 0.82f,
                sequence + chainIndex + 1);

            current = next;
        }
    }

    WaitForSeconds WaitForSkillReleaseFrame()
    {
        return new WaitForSeconds(
            ScaleActionDuration(CastReleaseTime));
    }

    void PlayCastSound(Vector3 position)
    {
        PlaySound(sfx?.rmbCast, ref previousCastClip, position);
    }

    void PlayBounceSound(Vector3 position)
    {
        PlaySound(sfx?.rmbBounce, ref previousBounceClip, position);
    }

    void PlaySound(
        SorceressSfxSet.Entry entry,
        ref AudioClip previous,
        Vector3 position)
    {
        AudioClip clip = entry?.PickExcluding(previous);
        if (clip == null)
            return;

        previous = clip;
        SfxPlayer.Play(
            clip,
            position,
            SfxCategory.Action,
            entry.volume,
            entry.pitch,
            entry.pitchJitter,
            gameObject.GetInstanceID());
    }

    IEnumerator TravelBolt(
        Vector3 start,
        Vector3 fallbackEnd,
        EnemyHealth trackedTarget,
        float speed,
        float width,
        int variantSeed)
    {
        float distance = Vector3.Distance(start, fallbackEnd);
        float duration = Mathf.Max(
            minimumTravelSeconds,
            distance / Mathf.Max(1f, speed));
        duration = ScaleActionDuration(duration);
        BoltSlot slot = ActivateBolt(
            start,
            start,
            width,
            duration + 0.1f,
            variantSeed,
            true);
        if (slot == null)
            yield break;

        float elapsed = 0f;
        while (elapsed < duration && slot.IsTraveling)
        {
            elapsed += Time.deltaTime;
            float progress = Mathf.Clamp01(elapsed / duration);
            Vector3 end = IsTargetable(trackedTarget)
                ? GetTargetPoint(trackedTarget)
                : fallbackEnd;
            Vector3 head = Vector3.Lerp(start, end, progress);
            SetBoltPositions(slot, start, head);
            yield return null;
        }

        if (slot.IsTraveling)
        {
            slot.IsTraveling = false;
            slot.StartedAt = Time.time;
            slot.ExpiresAt = Time.time + TravelingBoltAfterglow;
        }
    }

    void SpawnStrikeEffects(
        Vector3 hitPoint,
        float size,
        int variantSeed,
        bool first)
    {
        SpawnImpact(hitPoint, size, variantSeed);
        SpawnImpact(
            hitPoint + Vector3.up * 0.12f,
            size * 0.58f,
            variantSeed + 7);
        SpawnImpact(
            ResolveGroundPoint(hitPoint),
            size * 1.75f,
            variantSeed + 11,
            false);
        SpawnElectricSparks(hitPoint, size, variantSeed);
        SpawnStrikeLight(hitPoint, size);

        if (playerController != null)
        {
            playerController.AddCameraShake(
                first ? 0.045f : 0.025f,
                first ? 0.11f : 0.075f);
        }
    }

    void SpawnElectricSparks(
        Vector3 hitPoint,
        float size,
        int variantSeed)
    {
        int count = Mathf.Clamp(sparksPerStrike, 1, 8);
        float startingAngle = Mathf.Repeat(variantSeed * 47f, 360f);
        for (int index = 0; index < count; index++)
        {
            float angle =
                (startingAngle + index * (360f / count)) *
                Mathf.Deg2Rad;
            float height = 0.16f +
                           0.18f *
                           Mathf.Repeat(variantSeed * 0.37f + index, 1f);
            Vector3 direction = new(
                Mathf.Cos(angle),
                height,
                Mathf.Sin(angle));
            direction.Normalize();

            float length =
                size *
                Mathf.Lerp(
                    0.48f,
                    0.95f,
                    Mathf.Repeat(variantSeed * 0.23f + index * 0.41f, 1f));
            Vector3 start = hitPoint + direction * 0.08f;
            SpawnBolt(
                start,
                start + direction * length,
                boltWidth * 0.11f,
                0.11f,
                variantSeed * 7 + index);
        }
    }

    void SpawnStrikeLight(Vector3 hitPoint, float size)
    {
        if (lightSlots.Count == 0 ||
            strikeLightIntensity <= 0f ||
            strikeLightSeconds <= 0f)
        {
            return;
        }

        LightSlot slot = lightSlots[nextLightSlot];
        nextLightSlot = (nextLightSlot + 1) % lightSlots.Count;
        slot.GameObject.transform.position = hitPoint + Vector3.up * 0.2f;
        slot.StartedAt = Time.time;
        slot.ExpiresAt = Time.time + strikeLightSeconds;
        slot.BaseIntensity = strikeLightIntensity;
        slot.Light.color = new Color(0.48f, 0.72f, 1f, 1f);
        slot.Light.range = Mathf.Max(1.5f, size * 3.4f);
        slot.Light.intensity = slot.BaseIntensity;
        slot.GameObject.SetActive(true);
    }

    void PlayShockFlash(EnemyHealth target)
    {
        if (target == null ||
            target.IsDead ||
            !target.isActiveAndEnabled ||
            !target.gameObject.activeInHierarchy)
        {
            return;
        }

        EnemyHitFeedback feedback =
            target.GetComponent<EnemyHitFeedback>();
        if (feedback != null)
        {
            feedback.PlayColorFlash(
                shockFlashColor,
                shockFlashSeconds);
        }
    }

    Vector3 ResolveGroundPoint(Vector3 hitPoint)
    {
        Vector3 rayOrigin = hitPoint + Vector3.up * 2f;
        if (Physics.Raycast(
                rayOrigin,
                Vector3.down,
                out RaycastHit hit,
                6f,
                groundLayers,
                QueryTriggerInteraction.Ignore))
        {
            return hit.point + Vector3.up * 0.035f;
        }

        float fallbackHeight = playerController != null
            ? playerController.transform.position.y + 0.035f
            : transform.root.position.y + 0.035f;
        return new Vector3(hitPoint.x, fallbackHeight, hitPoint.z);
    }

    EnemyHealth FindFirstTarget(
        Vector3 origin,
        EnemyHealth preferredTarget,
        Vector3 aimDirection,
        Vector3 aimWorldPoint)
    {
        EnemyHealth preferredHealth = preferredTarget;
        if (IsTargetable(preferredHealth) &&
            PlanarDistance(origin, GetTargetPoint(preferredHealth)) <=
            castRange)
        {
            return preferredHealth;
        }

        aimDirection.y = 0f;
        if (aimDirection.sqrMagnitude <= 0.0001f)
            aimDirection = transform.forward;
        aimDirection.Normalize();

        int hitCount = Physics.OverlapSphereNonAlloc(
            origin,
            Mathf.Max(1f, castRange),
            targetBuffer,
            targetLayers,
            QueryTriggerInteraction.Ignore);
        candidateSet.Clear();

        float bestScore = float.MaxValue;
        EnemyHealth best = null;
        float minimumDot = Mathf.Cos(
            Mathf.Clamp(aimAssistAngle, 1f, 60f) * Mathf.Deg2Rad);

        for (int index = 0; index < hitCount; index++)
        {
            Collider candidateCollider = targetBuffer[index];
            targetBuffer[index] = null;
            if (candidateCollider == null)
                continue;

            EnemyHealth candidate =
                candidateCollider.GetComponentInParent<EnemyHealth>();
            if (!IsTargetable(candidate) || !candidateSet.Add(candidate))
                continue;

            Vector3 point = GetTargetPoint(candidate);
            Vector3 toTarget = point - origin;
            toTarget.y = 0f;
            float distance = toTarget.magnitude;
            if (distance <= 0.0001f || distance > castRange)
                continue;

            float dot = Vector3.Dot(toTarget / distance, aimDirection);
            float cursorDistance = PlanarDistance(point, aimWorldPoint);
            float forwardDistance = Vector3.Dot(toTarget, aimDirection);
            float lateralDistance = Mathf.Sqrt(
                Mathf.Max(
                    0f,
                    toTarget.sqrMagnitude -
                    forwardDistance * forwardDistance));
            bool nearCursor = cursorDistance <= aimAssistRadius;
            bool nearAimRay =
                forwardDistance > 0f &&
                dot >= minimumDot &&
                lateralDistance <= aimAssistRadius;
            if (!nearCursor && !nearAimRay)
                continue;

            float score = nearCursor
                ? cursorDistance + distance * 0.015f
                : lateralDistance + distance * 0.03f;
            if (score >= bestScore)
                continue;

            bestScore = score;
            best = candidate;
        }

        return best;
    }

    EnemyHealth FindNextTarget(
        Vector3 origin,
        HashSet<EnemyHealth> visited)
    {
        int hitCount = Physics.OverlapSphereNonAlloc(
            origin,
            Mathf.Max(0.5f, chainRadius),
            targetBuffer,
            targetLayers,
            QueryTriggerInteraction.Ignore);
        candidateSet.Clear();

        float nearestSqrDistance = float.MaxValue;
        EnemyHealth nearest = null;
        for (int index = 0; index < hitCount; index++)
        {
            Collider candidateCollider = targetBuffer[index];
            targetBuffer[index] = null;
            if (candidateCollider == null)
                continue;

            EnemyHealth candidate =
                candidateCollider.GetComponentInParent<EnemyHealth>();
            if (!IsTargetable(candidate) ||
                visited.Contains(candidate) ||
                !candidateSet.Add(candidate))
            {
                continue;
            }

            float sqrDistance =
                (GetTargetPoint(candidate) - origin).sqrMagnitude;
            if (sqrDistance >= nearestSqrDistance)
                continue;

            nearestSqrDistance = sqrDistance;
            nearest = candidate;
        }

        return nearest;
    }

    void ResolveDependencies()
    {
        if (playerController == null)
        {
            playerController =
                GetComponentInParent<WebGLTestPlayerController>();
        }

        if (leftCastHand == null)
        {
            leftCastHand = FindDescendant(
                transform,
                MixamoLeftHandBoneName);
            if (leftCastHand == null)
                leftCastHand = FindDescendant(transform, "hand_l");
            if (leftCastHand == null)
                leftCastHand = FindDescendant(transform, "ik_hand_l");
        }

        if (rightCastHand == null)
        {
            rightCastHand = FindDescendant(
                transform,
                MixamoRightHandBoneName);
            if (rightCastHand == null)
                rightCastHand = FindDescendant(transform, "hand_r");
            if (rightCastHand == null)
                rightCastHand = FindDescendant(transform, "ik_hand_r");
        }
    }

    float ScaleActionDuration(float duration)
    {
        return playerController != null
            ? playerController.ScaleActionDuration(duration)
            : Mathf.Max(0f, duration);
    }

    void EnsureResources()
    {
        if (resourcesReady)
            return;

        Shader shader = Resources.Load<Shader>(ShaderResourcePath);
        boltAtlas = Resources.Load<Texture2D>(BoltAtlasResourcePath);
        impactAtlas = Resources.Load<Texture2D>(ImpactAtlasResourcePath);
        if (shader == null || boltAtlas == null || impactAtlas == null)
        {
            Debug.LogWarning(
                "[SorceressChainLightning] 셰이더 또는 번개 아틀라스를 " +
                "Resources에서 찾지 못했습니다.",
                this);
            return;
        }

        sharedMaterial = new Material(shader)
        {
            name = "M_ChainLightning_Runtime",
            hideFlags = HideFlags.DontSave,
        };
        SorceressVfxShaderWarmup.WarmShader(shader);
        sharedQuad = CreateQuadMesh();

        for (int index = 0; index < BoltPoolSize; index++)
        {
            BoltSlot slot = CreateBoltSlot(index);
            // Wide traveling/strike bolts use companion currents. Creating
            // them lazily caused the first chain cast to add several
            // GameObjects and LineRenderers in combat.
            EnsureCompanionCurrents(slot);
            boltSlots.Add(slot);
        }
        for (int index = 0; index < ImpactPoolSize; index++)
            impactSlots.Add(CreateImpactSlot(index));
        for (int index = 0; index < LightPoolSize; index++)
            lightSlots.Add(CreateLightSlot(index));

        resourcesReady = true;
    }

    void EnsureHandChargeVfx()
    {
        if (!resourcesReady)
            return;

        ResolveDependencies();
        if (leftHandChargeVfx == null && leftCastHand != null)
        {
            leftHandChargeVfx =
                SorceressHandChargeVfx.CreateLightning(leftCastHand);
        }
        if (rightHandChargeVfx == null && rightCastHand != null)
        {
            rightHandChargeVfx =
                SorceressHandChargeVfx.CreateLightning(rightCastHand);
        }
    }

    void SpawnBolt(
        Vector3 start,
        Vector3 end,
        float width,
        float lifetime,
        int variantSeed)
    {
        ActivateBolt(
            start,
            end,
            width,
            lifetime,
            variantSeed,
            false);
    }

    BoltSlot ActivateBolt(
        Vector3 start,
        Vector3 end,
        float width,
        float lifetime,
        int variantSeed,
        bool isTraveling)
    {
        if (boltSlots.Count == 0)
            return null;

        BoltSlot slot = boltSlots[nextBoltSlot];
        nextBoltSlot = (nextBoltSlot + 1) % boltSlots.Count;

        slot.BaseWidth = Mathf.Max(0.01f, width);
        slot.GlowRenderer.widthMultiplier = slot.BaseWidth * 1.9f;
        slot.Renderer.widthMultiplier = slot.BaseWidth;
        slot.CoreRenderer.widthMultiplier = slot.BaseWidth * 0.34f;
        slot.StartedAt = Time.time;
        slot.ExpiresAt = Time.time + Mathf.Max(0.01f, lifetime);
        slot.IsTraveling = isTraveling;
        slot.VariantSeed = variantSeed;
        slot.NoiseGeneration = 0;
        slot.NextNoiseRefreshAt =
            Time.time + BoltNoiseRefreshInterval;
        if (slot.BaseWidth >= Mathf.Max(0.05f, boltWidth * 0.4f))
            EnsureCompanionCurrents(slot);

        int row = PositiveModulo(variantSeed, BoltAtlasRows);
        ConfigureBoltLayer(
            slot.GlowRenderer,
            slot.GlowProperties,
            boltGlowTint,
            PositiveModulo(row + 1, BoltAtlasRows));
        ConfigureBoltLayer(
            slot.Renderer,
            slot.Properties,
            boltTint,
            row);
        ConfigureBoltLayer(
            slot.CoreRenderer,
            slot.CoreProperties,
            boltCoreTint,
            row);
        for (int currentIndex = 0;
             currentIndex < slot.CompanionCurrents.Count;
             currentIndex++)
        {
            BoltCompanionSlot current =
                slot.CompanionCurrents[currentIndex];
            ConfigureBoltLayer(
                current.GlowRenderer,
                current.GlowProperties,
                boltGlowTint,
                PositiveModulo(row + currentIndex + 2, BoltAtlasRows));
            ConfigureBoltLayer(
                current.CoreRenderer,
                current.CoreProperties,
                boltCoreTint,
                PositiveModulo(row + currentIndex + 1, BoltAtlasRows));
        }
        slot.GameObject.SetActive(true);
        SetBoltPositions(slot, start, end);
        SetBoltOpacity(slot, 1f);
        return slot;
    }

    void ConfigureBoltLayer(
        LineRenderer renderer,
        MaterialPropertyBlock properties,
        Color tint,
        int row)
    {
        float tileHeight = 1f / BoltAtlasRows;
        properties.Clear();
        properties.SetTexture(MainTextureId, boltAtlas);
        properties.SetColor(TintId, tint);
        properties.SetVector(
            AtlasStId,
            new Vector4(
                1f,
                tileHeight,
                0f,
                (BoltAtlasRows - 1 - row) * tileHeight));
        renderer.SetPropertyBlock(properties);
    }

    void SetBoltPositions(
        BoltSlot slot,
        Vector3 start,
        Vector3 end)
    {
        slot.Start = start;
        slot.End = end;
        if (Time.time + 0.0001f >= slot.NextNoiseRefreshAt)
        {
            slot.NoiseGeneration++;
            slot.NextNoiseRefreshAt =
                Time.time + BoltNoiseRefreshInterval;
        }

        BuildStraightBoltPath(slot);
        slot.GlowRenderer.SetPositions(slot.Path);
        slot.Renderer.SetPositions(slot.Path);
        slot.CoreRenderer.SetPositions(slot.Path);
        BuildCompanionCurrents(slot);
    }

    void BuildStraightBoltPath(BoltSlot slot)
    {
        Vector3 delta = slot.End - slot.Start;
        float length = delta.magnitude;
        Vector3 direction = length > 0.0001f
            ? delta / length
            : Vector3.forward;
        Vector3 side = Vector3.Cross(Vector3.up, direction);
        if (side.sqrMagnitude <= 0.0001f)
            side = Vector3.right;
        else
            side.Normalize();
        Vector3 secondary = Vector3.Cross(direction, side);
        if (secondary.sqrMagnitude <= 0.0001f)
            secondary = Vector3.up;
        else
            secondary.Normalize();

        float amplitude = Mathf.Min(
            length * 0.12f,
            Mathf.Lerp(
                Mathf.Max(0.08f, travelJitter),
                Mathf.Max(0.18f, travelJitter * 1.85f),
                Mathf.Clamp01(length / 8f)));
        int noiseSeed = slot.VariantSeed * 48611 +
            slot.NoiseGeneration * 131071;
        for (int index = 0; index < slot.Path.Length; index++)
        {
            float nominalT = index / (slot.Path.Length - 1f);
            float t = index == 0 || index == slot.Path.Length - 1
                ? nominalT
                : Mathf.Clamp01(
                    nominalT +
                    HashSigned(noiseSeed + index * 31337) * 0.032f);
            float envelope = Mathf.Sin(t * Mathf.PI);
            float sideNoise =
                HashSigned(noiseSeed + index * 92821) * 0.9f +
                Mathf.Sin(
                    t * Mathf.PI * 7f +
                    slot.VariantSeed * 0.73f) * 0.1f;
            float secondaryNoise =
                HashSigned(noiseSeed + index * 3571 + 1733) * 0.88f +
                Mathf.Sin(
                    t * Mathf.PI * 11f +
                    slot.VariantSeed * 1.17f) * 0.12f;
            slot.Path[index] =
                Vector3.Lerp(slot.Start, slot.End, t) +
                side * sideNoise * amplitude * envelope +
                secondary * secondaryNoise * amplitude * 0.58f * envelope;
        }

        slot.Path[0] = slot.Start;
        slot.Path[^1] = slot.End;
    }

    void BuildCompanionCurrents(BoltSlot slot)
    {
        if (slot.CompanionCurrents.Count == 0)
            return;

        float length = Vector3.Distance(slot.Start, slot.End);
        bool canShow =
            length >= 1.1f &&
            slot.BaseWidth >= Mathf.Max(0.05f, boltWidth * 0.4f);
        Vector3 direction = length > 0.0001f
            ? (slot.End - slot.Start) / length
            : Vector3.forward;
        Vector3 side = Vector3.Cross(Vector3.up, direction);
        if (side.sqrMagnitude <= 0.0001f)
            side = Vector3.right;
        else
            side.Normalize();
        Vector3 secondary = Vector3.Cross(direction, side);
        if (secondary.sqrMagnitude <= 0.0001f)
            secondary = Vector3.up;
        else
            secondary.Normalize();

        int activitySeed =
            slot.VariantSeed * 48611 +
            slot.NoiseGeneration * 12289;
        int activeCount = 2 +
            (Hash01(activitySeed + 19) > 0.58f ? 1 : 0);
        for (int currentIndex = 0;
             currentIndex < slot.CompanionCurrents.Count;
             currentIndex++)
        {
            BoltCompanionSlot current =
                slot.CompanionCurrents[currentIndex];
            bool active = canShow && currentIndex < activeCount;
            current.GameObject.SetActive(active);
            if (!active)
                continue;

            int seed = activitySeed + currentIndex * 65537;
            float routeStart = Mathf.Lerp(
                0.08f,
                0.46f,
                Hash01(seed + 31));
            float routeLength = Mathf.Lerp(
                0.22f,
                0.48f,
                Hash01(seed + 47));
            float routeEnd = Mathf.Min(0.94f, routeStart + routeLength);
            float currentSign = currentIndex % 2 == 0 ? -1f : 1f;
            float currentAmplitude = Mathf.Min(
                0.34f,
                length * 0.055f) *
                Mathf.Lerp(0.72f, 1.18f, Hash01(seed + 61));

            for (int pointIndex = 0;
                 pointIndex < current.Path.Length;
                 pointIndex++)
            {
                float localT =
                    pointIndex / (current.Path.Length - 1f);
                float routeT = Mathf.Lerp(routeStart, routeEnd, localT);
                float envelope = Mathf.Sin(localT * Mathf.PI);
                Vector3 mainPoint = SampleBoltPath(slot.Path, routeT);
                float sideOffset =
                    currentSign *
                    Mathf.Lerp(0.52f, 1f, Hash01(seed + 73)) +
                    HashSigned(seed + pointIndex * 92821) * 0.34f;
                float secondaryOffset =
                    HashSigned(seed + pointIndex * 3571 + 101) * 0.52f;
                current.Path[pointIndex] =
                    mainPoint +
                    side * sideOffset * currentAmplitude * envelope +
                    secondary *
                    secondaryOffset *
                    currentAmplitude *
                    0.62f *
                    envelope;
            }

            current.Path[0] = SampleBoltPath(slot.Path, routeStart);
            current.Path[^1] = SampleBoltPath(slot.Path, routeEnd);
            current.GlowRenderer.SetPositions(current.Path);
            current.CoreRenderer.SetPositions(current.Path);
            current.GlowRenderer.widthMultiplier = slot.BaseWidth * 0.32f;
            current.CoreRenderer.widthMultiplier = slot.BaseWidth * 0.12f;
        }
    }

    static Vector3 SampleBoltPath(Vector3[] path, float normalizedPosition)
    {
        if (path == null || path.Length == 0)
            return Vector3.zero;
        if (path.Length == 1)
            return path[0];

        float scaled =
            Mathf.Clamp01(normalizedPosition) * (path.Length - 1);
        int left = Mathf.Min(Mathf.FloorToInt(scaled), path.Length - 2);
        return Vector3.Lerp(path[left], path[left + 1], scaled - left);
    }

    static void SetBoltOpacity(BoltSlot slot, float opacity)
    {
        slot.GlowProperties.SetFloat(OpacityId, opacity * 0.14f);
        slot.Properties.SetFloat(OpacityId, opacity * 0.72f);
        slot.CoreProperties.SetFloat(OpacityId, opacity * 0.85f);
        slot.GlowRenderer.SetPropertyBlock(slot.GlowProperties);
        slot.Renderer.SetPropertyBlock(slot.Properties);
        slot.CoreRenderer.SetPropertyBlock(slot.CoreProperties);
        foreach (BoltCompanionSlot current in slot.CompanionCurrents)
        {
            current.GlowProperties.SetFloat(OpacityId, opacity * 0.18f);
            current.CoreProperties.SetFloat(OpacityId, opacity * 0.68f);
            current.GlowRenderer.SetPropertyBlock(current.GlowProperties);
            current.CoreRenderer.SetPropertyBlock(current.CoreProperties);
        }
    }

    void SpawnImpact(
        Vector3 position,
        float size,
        int variantSeed,
        bool facesCamera = true)
    {
        if (impactSlots.Count == 0)
            return;

        ImpactSlot slot = impactSlots[nextImpactSlot];
        nextImpactSlot = (nextImpactSlot + 1) % impactSlots.Count;

        slot.Transform.position = position;
        slot.BaseSize = Mathf.Max(0.05f, size);
        slot.Transform.localScale = Vector3.one * slot.BaseSize;
        slot.CameraAngle = Mathf.Repeat(variantSeed * 73f + 19f, 360f);
        slot.FacesCamera = facesCamera;
        slot.StartedAt = Time.time;
        slot.ExpiresAt = Time.time + Mathf.Max(0.01f, impactLifetime);

        int variant = PositiveModulo(
            variantSeed,
            ImpactAtlasColumns * ImpactAtlasRows);
        int column = variant % ImpactAtlasColumns;
        int row = variant / ImpactAtlasColumns;
        float tileWidth = 1f / ImpactAtlasColumns;
        float tileHeight = 1f / ImpactAtlasRows;

        slot.Properties.Clear();
        slot.Properties.SetTexture(MainTextureId, impactAtlas);
        slot.Properties.SetColor(TintId, impactTint);
        slot.Properties.SetVector(
            AtlasStId,
            new Vector4(
                tileWidth,
                tileHeight,
                column * tileWidth,
                (ImpactAtlasRows - 1 - row) * tileHeight));
        slot.Properties.SetFloat(OpacityId, 1f);
        slot.Renderer.SetPropertyBlock(slot.Properties);
        slot.GameObject.SetActive(true);
        if (slot.FacesCamera)
        {
            FaceImpactToCamera(slot);
        }
        else
        {
            slot.Transform.rotation =
                Quaternion.FromToRotation(Vector3.forward, Vector3.up) *
                Quaternion.AngleAxis(slot.CameraAngle, Vector3.forward);
        }
    }

    void UpdateBoltSlots()
    {
        float now = Time.time;
        foreach (BoltSlot slot in boltSlots)
        {
            if (!slot.GameObject.activeSelf)
                continue;

            if (slot.IsTraveling)
                continue;

            if (now >= slot.ExpiresAt)
            {
                slot.GameObject.SetActive(false);
                continue;
            }

            if (now + 0.0001f >= slot.NextNoiseRefreshAt)
                SetBoltPositions(slot, slot.Start, slot.End);

            float progress = Mathf.InverseLerp(
                slot.StartedAt,
                slot.ExpiresAt,
                now);
            float opacity = 1f - Mathf.SmoothStep(0f, 1f, progress);
            float widthScale = Mathf.Lerp(1f, 0.72f, progress);
            slot.GlowRenderer.widthMultiplier =
                slot.BaseWidth * 1.9f * widthScale;
            slot.Renderer.widthMultiplier =
                slot.BaseWidth * widthScale;
            slot.CoreRenderer.widthMultiplier =
                slot.BaseWidth * 0.34f * widthScale;
            foreach (BoltCompanionSlot current in slot.CompanionCurrents)
            {
                current.GlowRenderer.widthMultiplier =
                    slot.BaseWidth * 0.32f * widthScale;
                current.CoreRenderer.widthMultiplier =
                    slot.BaseWidth * 0.12f * widthScale;
            }
            SetBoltOpacity(slot, opacity);
        }
    }

    void UpdateImpactSlots()
    {
        targetCamera = Camera.main;
        float now = Time.time;
        foreach (ImpactSlot slot in impactSlots)
        {
            if (!slot.GameObject.activeSelf)
                continue;

            if (now >= slot.ExpiresAt)
            {
                slot.GameObject.SetActive(false);
                continue;
            }

            float progress = Mathf.InverseLerp(
                slot.StartedAt,
                slot.ExpiresAt,
                now);
            float pulse = Mathf.Sin(progress * Mathf.PI);
            slot.Transform.localScale =
                Vector3.one *
                slot.BaseSize *
                Mathf.Lerp(0.72f, 1.18f, pulse);
            if (slot.FacesCamera)
                FaceImpactToCamera(slot);

            float opacity = 1f - Mathf.SmoothStep(0.15f, 1f, progress);
            slot.Properties.SetFloat(OpacityId, opacity);
            slot.Renderer.SetPropertyBlock(slot.Properties);
        }
    }

    void UpdateLightSlots()
    {
        float now = Time.time;
        foreach (LightSlot slot in lightSlots)
        {
            if (!slot.GameObject.activeSelf)
                continue;

            if (now >= slot.ExpiresAt)
            {
                slot.GameObject.SetActive(false);
                continue;
            }

            float progress = Mathf.InverseLerp(
                slot.StartedAt,
                slot.ExpiresAt,
                now);
            slot.Light.intensity =
                slot.BaseIntensity * (1f - progress) * (1f - progress);
        }
    }

    void FaceImpactToCamera(ImpactSlot slot)
    {
        if (targetCamera == null)
            targetCamera = Camera.main;
        if (targetCamera == null)
            return;

        slot.Transform.rotation =
            Quaternion.LookRotation(
                -targetCamera.transform.forward,
                targetCamera.transform.up) *
            Quaternion.AngleAxis(slot.CameraAngle, Vector3.forward);
    }

    Vector3 CastOrigin(
        Vector3 castDirection,
        Transform castingHand)
    {
        if (castingHand != null)
        {
            return
                castingHand.position +
                castDirection * HandCastForwardOffset;
        }
        if (playerController != null)
            return playerController.transform.position + Vector3.up * 1.2f;
        return transform.position + Vector3.up * 1.2f;
    }

    static bool IsTargetable(EnemyHealth health)
    {
        return
            health != null &&
            health.isActiveAndEnabled &&
            health.gameObject.activeInHierarchy &&
            !health.IsDead;
    }

    static Vector3 GetTargetPoint(EnemyHealth health)
    {
        Collider body = health.GetComponent<Collider>();
        if (body == null)
            body = health.GetComponentInChildren<Collider>();
        if (body != null && body.enabled)
            return body.bounds.center;

        Renderer visual = health.GetComponentInChildren<Renderer>();
        if (visual != null && visual.enabled)
            return visual.bounds.center;

        return health.transform.position + Vector3.up;
    }

    static float PlanarDistance(Vector3 left, Vector3 right)
    {
        left.y = 0f;
        right.y = 0f;
        return Vector3.Distance(left, right);
    }

    static int PositiveModulo(int value, int modulus)
    {
        int result = value % modulus;
        return result < 0 ? result + modulus : result;
    }

    static float Hash01(int seed)
    {
        unchecked
        {
            uint value = (uint)seed;
            value ^= value >> 16;
            value *= 0x7feb352du;
            value ^= value >> 15;
            value *= 0x846ca68bu;
            value ^= value >> 16;
            return (value & 0x00ffffffu) / 16777215f;
        }
    }

    static float HashSigned(int seed) => Hash01(seed) * 2f - 1f;

    BoltSlot CreateBoltSlot(int index)
    {
        GameObject bolt = new($"ChainLightningBolt_{index:00}");
        bolt.hideFlags = HideFlags.DontSave;
        bolt.transform.SetParent(transform, false);

        LineRenderer glowRenderer = CreateBoltLayer(
            bolt.transform,
            "Glow",
            24,
            BoltPathPointCount);
        LineRenderer renderer = CreateBoltLayer(
            bolt.transform,
            "Main",
            25,
            BoltPathPointCount);
        LineRenderer coreRenderer = CreateBoltLayer(
            bolt.transform,
            "Core",
            26,
            BoltPathPointCount);

        BoltSlot slot = new()
        {
            GameObject = bolt,
            GlowRenderer = glowRenderer,
            Renderer = renderer,
            CoreRenderer = coreRenderer,
            GlowProperties = new MaterialPropertyBlock(),
            Properties = new MaterialPropertyBlock(),
            CoreProperties = new MaterialPropertyBlock(),
        };
        bolt.SetActive(false);
        return slot;
    }

    void EnsureCompanionCurrents(BoltSlot slot)
    {
        if (slot == null)
            return;

        for (int currentIndex = slot.CompanionCurrents.Count;
             currentIndex < CompanionCurrentsPerBolt;
             currentIndex++)
        {
            GameObject currentObject =
                new($"CompanionCurrent_{currentIndex:00}");
            currentObject.hideFlags = HideFlags.DontSave;
            currentObject.transform.SetParent(
                slot.GameObject.transform,
                false);
            LineRenderer currentGlow = CreateBoltLayer(
                currentObject.transform,
                "Glow",
                24,
                CompanionPathPointCount);
            LineRenderer currentCore = CreateBoltLayer(
                currentObject.transform,
                "Core",
                27,
                CompanionPathPointCount);
            slot.CompanionCurrents.Add(new BoltCompanionSlot
            {
                GameObject = currentObject,
                GlowRenderer = currentGlow,
                CoreRenderer = currentCore,
                GlowProperties = new MaterialPropertyBlock(),
                CoreProperties = new MaterialPropertyBlock(),
            });
        }
    }

    LineRenderer CreateBoltLayer(
        Transform root,
        string layerName,
        int sortingOrder,
        int pointCount)
    {
        GameObject layer = new(layerName);
        layer.hideFlags = HideFlags.DontSave;
        layer.transform.SetParent(root, false);

        LineRenderer renderer = layer.AddComponent<LineRenderer>();
        renderer.sharedMaterial = sharedMaterial;
        renderer.useWorldSpace = true;
        renderer.positionCount = Mathf.Max(2, pointCount);
        renderer.alignment = LineAlignment.View;
        renderer.textureMode = LineTextureMode.Stretch;
        renderer.numCapVertices = 0;
        renderer.numCornerVertices = 0;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
        renderer.sortingOrder = sortingOrder;

        return renderer;
    }

    ImpactSlot CreateImpactSlot(int index)
    {
        GameObject impact = new($"ChainLightningImpact_{index:00}");
        impact.hideFlags = HideFlags.DontSave;
        impact.transform.SetParent(EnsureWorldEffectRoot(), false);

        MeshFilter filter = impact.AddComponent<MeshFilter>();
        filter.sharedMesh = sharedQuad;

        MeshRenderer renderer = impact.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = sharedMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
        renderer.sortingOrder = 26;

        impact.SetActive(false);
        return new ImpactSlot
        {
            GameObject = impact,
            Transform = impact.transform,
            Renderer = renderer,
            Properties = new MaterialPropertyBlock(),
        };
    }

    LightSlot CreateLightSlot(int index)
    {
        GameObject lightObject =
            new($"ChainLightningLight_{index:00}");
        lightObject.hideFlags = HideFlags.DontSave;
        lightObject.transform.SetParent(EnsureWorldEffectRoot(), false);

        Light light = lightObject.AddComponent<Light>();
        light.type = LightType.Point;
        light.shadows = LightShadows.None;
        light.renderMode = LightRenderMode.ForcePixel;
        light.bounceIntensity = 0f;

        lightObject.SetActive(false);
        return new LightSlot
        {
            GameObject = lightObject,
            Light = light,
        };
    }

    Transform EnsureWorldEffectRoot()
    {
        if (worldEffectRoot != null)
            return worldEffectRoot;

        GameObject rootObject = new("ChainLightningWorldEffects")
        {
            hideFlags = HideFlags.DontSave,
        };
        worldEffectRoot = rootObject.transform;
        return worldEffectRoot;
    }

    void HideAllEffects()
    {
        leftHandChargeVfx?.StopImmediately();
        rightHandChargeVfx?.StopImmediately();
        foreach (BoltSlot slot in boltSlots)
        {
            slot.IsTraveling = false;
            slot.GameObject.SetActive(false);
        }
        foreach (ImpactSlot slot in impactSlots)
            slot.GameObject.SetActive(false);
        foreach (LightSlot slot in lightSlots)
            slot.GameObject.SetActive(false);
    }

    static Mesh CreateQuadMesh()
    {
        Mesh mesh = new()
        {
            name = "ChainLightningImpactQuad",
            hideFlags = HideFlags.DontSave,
            vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f),
            },
            uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f),
            },
            triangles = new[]
            {
                0, 1, 2,
                0, 2, 3,
            },
        };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    static Transform FindDescendant(Transform root, string objectName)
    {
        if (root.name == objectName)
            return root;

        for (int index = 0; index < root.childCount; index++)
        {
            Transform found = FindDescendant(
                root.GetChild(index),
                objectName);
            if (found != null)
                return found;
        }

        return null;
    }
}
