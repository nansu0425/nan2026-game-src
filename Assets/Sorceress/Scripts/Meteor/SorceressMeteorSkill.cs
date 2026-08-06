using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Sorceress E: snapshot the cursor position, telegraph the area, drop a
/// heavy meteor, then leave a damaging fire field behind.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-100)]
public sealed class SorceressMeteorSkill : MonoBehaviour
{
    enum CastPhase
    {
        Ready,
        Warning,
        Falling,
        Recovery,
    }

    const int HitBufferSize = 96;
    const int ImpactPoolPrewarmCount = 3;
    const int TelegraphPoolPrewarmCount = 1;
    const int MeteorPoolPrewarmCount = 2;
    const int BurningGroundPoolPrewarmCount = 1;

    [Header("Cast")]
    [SerializeField, Min(1f)] float maximumCastRange = 12f;
    [SerializeField, Min(0.05f)] float meteorSpawnDelay = 0.55f;
    [SerializeField, Min(0.05f)] float meteorFallDuration = 0.82f;
    [SerializeField, Min(0.05f)] float minimumRecoveryDuration = 0.18f;
    [SerializeField, Min(0.1f)] float maximumActionDuration = 1.9f;
    [SerializeField, Min(0f)] float cooldown = 0f;
    [SerializeField] LayerMask groundLayers =
        ~((1 << 7) | (1 << 8));

    [Header("Impact")]
    [SerializeField, Min(0.1f)] float impactRadius = 4f;
    [SerializeField, Min(0f)] float impactDamage = 28f;
    [SerializeField] LayerMask enemyLayers = 1 << 8;

    [Header("Burning Ground")]
    [SerializeField, Min(0.1f)] float burningGroundRadius = 3.5f;
    [SerializeField, Min(0.1f)] float burningGroundDuration = 4f;
    [SerializeField, Min(0.05f)] float burningGroundTickInterval = 0.5f;
    [SerializeField, Min(0f)] float burningGroundTickDamage = 3f;

    [Header("Audio")]
    [SerializeField] SorceressSfxSet sfx;

    [Header("Meteor Presentation")]
    [SerializeField, Min(1f)] float fallHeight = 8f;
    [SerializeField, Min(0f)] float cameraViewRightSpawnOffset = 2f;
    [SerializeField, Min(0.1f)] float meteorDiameter = 3.2f;

    [Header("Code-built VFX Assets")]
    [SerializeField] Mesh meteorMesh;
    [SerializeField] Mesh impactLargeRockMesh;
    [SerializeField] Mesh impactFragmentRockMesh;
    [SerializeField] Material meteorRockMaterial;
    [SerializeField] Material impactRockMaterial;
    [SerializeField] Material coreMaterial;
    [SerializeField] Material shellMaterial;
    [SerializeField] Material magicCircleMaterial;

    [Header("Generated Meteor Fall Assets")]
    [SerializeField] Material meteorSmokeMaterial;
    [SerializeField] Material meteorFireMaterial;
    [SerializeField] Material meteorEmberMaterial;

    readonly Collider[] hitBuffer = new Collider[HitBufferSize];
    readonly HashSet<EnemyHealth> damagedEnemies = new();
    readonly Queue<SorceressMeteorImpactEffect> availableImpactEffects =
        new();
    readonly List<SorceressMeteorImpactEffect> allImpactEffects = new();
    readonly List<SorceressMeteorProjectile> activeMeteors = new();
    readonly Queue<SorceressMeteorTelegraph> availableTelegraphs = new();
    readonly List<SorceressMeteorTelegraph> allTelegraphs = new();
    readonly Queue<SorceressMeteorProjectile> availableMeteors = new();
    readonly List<SorceressMeteorProjectile> allMeteors = new();
    readonly Queue<SorceressBurningGround> availableBurningGrounds = new();
    readonly List<SorceressBurningGround> allBurningGrounds = new();

    Transform impactPoolRoot;
    PlayerCharacterHost characterHost;
    WebGLTestPlayerController playerController;
    PlayerAugmentStats augmentStats;
    MannyMarkerSyncedLocomotion locomotion;
    SorceressMeteorTelegraph telegraph;
    SorceressMeteorProjectile activeMeteor;
    CastPhase phase;
    Vector3 targetPoint;
    float castStartedAt;
    float impactOccurredAt;
    float nextReadyTime;
    float activeMeteorSpawnDelay;
    float activeMeteorFallDuration;
    float activeMinimumRecoveryDuration;
    float activeMaximumActionDuration;
    bool distortionWarmupRequested;
    bool secondaryMeteorPending;
    Vector3 secondaryMeteorPoint;
    Vector3 secondaryMeteorScreenRight;
    AudioClip previousMeteorFallClip;
    AudioClip previousMeteorImpactClip;

    public int CastCount { get; private set; }
    public int ImpactCount { get; private set; }
    public int PrimaryImpactCount { get; private set; }
    public int SecondaryImpactCount { get; private set; }
    public Vector3 LastTargetPoint { get; private set; }
    public Vector3 LastImpactPoint { get; private set; }
    public SorceressBurningGround LastBurningGround { get; private set; }
    public bool IsCasting => phase != CastPhase.Ready;
    public float CooldownRemaining =>
        playerController != null &&
        playerController.SkillCooldownsDisabled
            ? 0f
            : Mathf.Max(0f, nextReadyTime - Time.time);
    public float MaximumCastRange => maximumCastRange;
    public float ImpactRadius => impactRadius;
    public float ImpactDamage => impactDamage;
    public float BurningGroundTickDamage => burningGroundTickDamage;
    public float BurningGroundRadius => burningGroundRadius;
    public float BurningGroundDuration => burningGroundDuration;
    public int ImpactPoolSize => allImpactEffects.Count;
    public bool HasValidVisuals =>
        meteorMesh != null &&
        impactLargeRockMesh != null &&
        impactFragmentRockMesh != null &&
        meteorRockMaterial != null &&
        impactRockMaterial != null &&
        coreMaterial != null &&
        shellMaterial != null &&
        magicCircleMaterial != null &&
        meteorSmokeMaterial != null &&
        meteorFireMaterial != null &&
        meteorEmberMaterial != null;

    void Awake()
    {
        ResolveOwner();
        SorceressMeteorExplosionDome.PreloadAssets();
        SorceressMeteorRadialSmoke.PreloadAssets();
        SorceressMeteorLargeSubUvImpact.PreloadAssets();
        SorceressMeteorDistortionUtility.PreloadAssets();
        SorceressVefectsFireGroundVfx.PreloadAssets();
    }

    void Start()
    {
        WarmImpactPool();
        WarmRuntimePools();
        RequestDistortionWarmup();
    }

    void OnEnable()
    {
        ResolveOwner();
        phase = CastPhase.Ready;
    }

    void Update()
    {
        ResolveOwner();
        RequestDistortionWarmup();

        if (phase != CastPhase.Ready)
        {
            UpdateCast();
            return;
        }

    }

    public bool TryCast(Vector3 worldPoint)
    {
        return TryBeginCast(worldPoint, bypassCooldown: false);
    }

    void OnDisable()
    {
        CancelCast();
        foreach (SorceressMeteorImpactEffect impactEffect in
                 allImpactEffects)
        {
            if (impactEffect != null && impactEffect.IsPlaying)
                impactEffect.StopImmediately();
        }
        foreach (SorceressMeteorProjectile meteor in allMeteors)
        {
            if (meteor != null && meteor.gameObject.activeSelf)
                meteor.Cancel();
        }
    }

    void OnDestroy()
    {
        if (impactPoolRoot != null)
            Destroy(impactPoolRoot.gameObject);
    }

    public void Configure(
        Mesh rockMesh,
        Material rockMaterial,
        Material fragmentRockMaterial,
        Material fireCoreMaterial,
        Material fireShellMaterial,
        Material meteorMagicCircleMaterial,
        Material smokeMaterial,
        Material meteorFlameMaterial,
        Material emberMaterial)
    {
        meteorMesh = rockMesh;
        meteorRockMaterial = rockMaterial;
        impactRockMaterial = fragmentRockMaterial;
        coreMaterial = fireCoreMaterial;
        shellMaterial = fireShellMaterial;
        magicCircleMaterial = meteorMagicCircleMaterial;
        meteorSmokeMaterial = smokeMaterial;
        meteorFireMaterial = meteorFlameMaterial;
        meteorEmberMaterial = emberMaterial;
        if (Application.isPlaying)
        {
            WarmImpactPool();
            WarmRuntimePools();
        }
    }

    public void ConfigureImpactRockMeshes(
        Mesh largeRockMesh,
        Mesh fragmentRockMesh)
    {
        impactLargeRockMesh = largeRockMesh;
        impactFragmentRockMesh = fragmentRockMesh;
        if (Application.isPlaying)
        {
            WarmImpactPool();
            WarmRuntimePools();
        }
    }

    public void ConfigureAudio(SorceressSfxSet sorceressSfx)
    {
        sfx = sorceressSfx;
    }

#if UNITY_EDITOR
    public bool CastForValidation(Vector3 worldPoint)
    {
        ResolveOwner();
        return TryBeginCast(worldPoint, bypassCooldown: true);
    }
#endif

    bool TryBeginCast(Vector3 requestedPoint, bool bypassCooldown)
    {
        if (!CanBeginCast(bypassCooldown) ||
            !playerController.TryBeginScriptedAction(this))
        {
            return false;
        }

        targetPoint = ClampAndGroundTarget(requestedPoint);
        LastTargetPoint = targetPoint;
        castStartedAt = Time.time;
        impactOccurredAt = 0f;
        activeMeteorSpawnDelay = ScaleActionDuration(meteorSpawnDelay);
        activeMeteorFallDuration = ScaleActionDuration(meteorFallDuration);
        activeMinimumRecoveryDuration =
            ScaleActionDuration(minimumRecoveryDuration);
        activeMaximumActionDuration =
            ScaleActionDuration(maximumActionDuration);
        phase = CastPhase.Warning;
        if (!bypassCooldown)
        {
            nextReadyTime = Time.time +
                (playerController != null &&
                 playerController.SkillCooldownsDisabled
                    ? 0f
                    : Mathf.Max(0f, cooldown));
        }

        FaceTarget(targetPoint);
        if (locomotion != null && locomotion.CanPlayRoar)
            locomotion.TryPlayRoar(out _);

        telegraph = AcquireTelegraph();
        if (telegraph == null)
        {
            playerController.EndScriptedAction(this);
            phase = CastPhase.Ready;
            return false;
        }
        GameObject telegraphObject = telegraph.gameObject;
        telegraphObject.transform.position =
            targetPoint + Vector3.up * 0.035f;
        telegraphObject.SetActive(true);
        telegraph.Initialize(
            impactRadius,
            activeMeteorSpawnDelay + activeMeteorFallDuration,
            magicCircleMaterial,
            coreMaterial,
            ReturnTelegraph);

        CastCount++;
        return true;
    }

    void UpdateCast()
    {
        if (playerController == null ||
            !playerController.OwnsScriptedAction(this))
        {
            CancelCast();
            return;
        }

        float elapsed = Mathf.Max(0f, Time.time - castStartedAt);
        if (phase == CastPhase.Warning &&
            elapsed + 0.0001f >= activeMeteorSpawnDelay)
        {
            LaunchMeteor();
            phase = CastPhase.Falling;
        }

        if (phase != CastPhase.Recovery)
            return;

        bool animationFinished =
            locomotion == null || !locomotion.IsRoaring;
        bool minimumRecoveryFinished =
            Time.time - impactOccurredAt >= activeMinimumRecoveryDuration;
        bool timedOut = elapsed >= activeMaximumActionDuration;
        if (minimumRecoveryFinished && (animationFinished || timedOut))
            FinishCast();
    }

    void LaunchMeteor()
    {
        activeMeteors.RemoveAll(meteor => meteor == null);
        Vector3 screenRight = transform.right;
        Transform cameraTransform =
            playerController != null
                ? playerController.FollowCamera
                : null;
        if (cameraTransform != null)
        {
            screenRight = cameraTransform.right;
            screenRight.y = 0f;
            if (screenRight.sqrMagnitude > 0.0001f)
                screenRight.Normalize();
        }
        if (screenRight.sqrMagnitude <= 0.0001f)
            screenRight = transform.right;

        // Offsetting along the camera-to-target direction only changes depth,
        // so the meteor still projects over the cursor and looks vertical.
        // Camera right creates a real screen-space diagonal from upper-right
        // into the selected ground point.
        LaunchMeteorAt(
            targetPoint,
            screenRight,
            1f,
            createsBurningGround: true);

        int meteorCount = augmentStats != null
            ? augmentStats.SorceressEMeteorCount
            : 1;
        secondaryMeteorPending = meteorCount > 1;
        secondaryMeteorPoint = targetPoint + screenRight * 2.35f;
        secondaryMeteorScreenRight = screenRight;
    }

    void LaunchMeteorAt(
        Vector3 impactPoint,
        Vector3 screenRight,
        float damageMultiplier,
        bool createsBurningGround)
    {
        Camera presentationCamera =
            SorceressMeteorDistortionUtility.ResolveCamera(
                playerController != null
                    ? playerController.FollowCamera
                    : null);
        Vector3 startPoint =
            presentationCamera != null
                ? presentationCamera.transform.position +
                  presentationCamera.transform.right *
                  cameraViewRightSpawnOffset
                : impactPoint + Vector3.up * fallHeight;
        SorceressMeteorProjectile meteor = AcquireMeteor();
        if (meteor == null)
            return;
        GameObject meteorObject = meteor.gameObject;
        meteorObject.name = "SorceressMeteor";
        meteorObject.SetActive(true);
        activeMeteors.Add(meteor);
        if (createsBurningGround)
            activeMeteor = meteor;
        meteor.Initialize(
            startPoint,
            impactPoint + Vector3.up * 0.08f,
            activeMeteorFallDuration,
            meteorDiameter,
            meteorMesh,
            meteorRockMaterial,
            coreMaterial,
            shellMaterial,
            meteorSmokeMaterial,
            meteorFireMaterial,
            meteorEmberMaterial,
            presentationCamera,
            point => OnMeteorImpact(
                point,
                damageMultiplier,
                createsBurningGround),
            ReturnMeteor);
        AudioSource fallAudioSource = SorceressSpatialAudio.PlayAttached(
            meteorObject,
            sfx?.eMeteorFall,
            previousMeteorFallClip,
            loop: false,
            out previousMeteorFallClip);
        if (fallAudioSource != null)
        {
            float fallSpeedMultiplier = meteorFallDuration /
                Mathf.Max(0.05f, activeMeteorFallDuration);
            fallAudioSource.pitch *= Mathf.Max(0.1f, fallSpeedMultiplier);
        }
    }

    void OnMeteorImpact(
        Vector3 point,
        float damageMultiplier,
        bool createsBurningGround)
    {
        if (createsBurningGround)
            activeMeteor = null;
        LastImpactPoint = point;
        ImpactCount++;
        if (createsBurningGround)
            PrimaryImpactCount++;
        else
            SecondaryImpactCount++;
        ApplyImpactDamage(point, damageMultiplier);
        PlayMeteorImpactSound(point);

        SorceressMeteorImpactEffect impactEffect =
            AcquireImpactEffect();
        impactEffect?.PlayImpact(
            point,
            SorceressMeteorDistortionUtility.ResolveCamera(
                playerController != null
                    ? playerController.FollowCamera
                    : null),
            playerController != null
                ? playerController.transform.position +
                    Vector3.up * 0.08f
                : point + Vector3.up * 0.08f);

        if (createsBurningGround)
        {
            LastBurningGround = AcquireBurningGround();
            if (LastBurningGround != null)
            {
                GameObject burningGroundObject = LastBurningGround.gameObject;
                burningGroundObject.name = "SorceressMeteorBurningGround";
                burningGroundObject.transform.position = point;
                burningGroundObject.SetActive(true);
                float radiusMultiplier = augmentStats != null
                    ? augmentStats.SorceressEBurningRadiusMultiplier
                    : 1f;
                float durationMultiplier = augmentStats != null
                    ? augmentStats.SorceressEBurningDurationMultiplier
                    : 1f;
                float tickDamage = playerController != null
                    ? playerController.ScaleOutgoingDamage(
                        burningGroundTickDamage)
                    : burningGroundTickDamage;
                LastBurningGround.Initialize(
                    playerController != null
                        ? playerController.gameObject
                        : gameObject,
                    burningGroundRadius * radiusMultiplier,
                    burningGroundDuration * durationMultiplier,
                    burningGroundTickInterval,
                    tickDamage,
                    enemyLayers,
                    sfx?.eEmberLoop,
                    ReturnBurningGround);
            }
        }

        if (createsBurningGround)
        {
            telegraph?.CompleteImpact();
            telegraph = null;
            impactOccurredAt = Time.time;
            phase = CastPhase.Recovery;
            if (secondaryMeteorPending)
                LaunchSecondaryMeteor();
        }
    }

    void PlayMeteorImpactSound(Vector3 point)
    {
        SorceressSfxSet.Entry entry = sfx?.eMeteorImpact;
        AudioClip clip = entry?.PickExcluding(previousMeteorImpactClip);
        if (clip == null)
            return;

        previousMeteorImpactClip = clip;
        SfxPlayer.Play(
            clip,
            point,
            SfxCategory.Impact,
            entry.volume,
            entry.pitch,
            entry.pitchJitter,
            gameObject.GetInstanceID());
    }

    void LaunchSecondaryMeteor()
    {
        if (!secondaryMeteorPending || !isActiveAndEnabled)
            return;

        secondaryMeteorPending = false;
        float damageMultiplier = augmentStats != null
            ? augmentStats.SorceressESecondaryDamageMultiplier
            : 0.5f;
        LaunchMeteorAt(
            secondaryMeteorPoint,
            secondaryMeteorScreenRight,
            damageMultiplier,
            createsBurningGround: false);
    }

    void WarmImpactPool()
    {
        if (meteorMesh == null ||
            impactLargeRockMesh == null ||
            impactFragmentRockMesh == null ||
            impactRockMaterial == null)
            return;

        while (allImpactEffects.Count < ImpactPoolPrewarmCount)
            CreatePooledImpactEffect();
    }

    void WarmRuntimePools()
    {
        if (!HasValidVisuals)
            return;
        SorceressVfxShaderWarmup.WarmMaterials(
            meteorRockMaterial,
            impactRockMaterial,
            coreMaterial,
            shellMaterial,
            magicCircleMaterial,
            meteorSmokeMaterial,
            meteorFireMaterial,
            meteorEmberMaterial);
        while (allTelegraphs.Count < TelegraphPoolPrewarmCount)
            CreatePooledTelegraph();
        while (allMeteors.Count < MeteorPoolPrewarmCount)
            CreatePooledMeteor();
        while (allBurningGrounds.Count < BurningGroundPoolPrewarmCount)
            CreatePooledBurningGround();
    }

    SorceressMeteorTelegraph AcquireTelegraph()
    {
        WarmRuntimePools();
        while (availableTelegraphs.Count > 0)
        {
            SorceressMeteorTelegraph candidate =
                availableTelegraphs.Dequeue();
            if (candidate != null)
                return candidate;
        }
        return CreatePooledTelegraph();
    }

    SorceressMeteorTelegraph CreatePooledTelegraph()
    {
        EnsureImpactPoolRoot();
        GameObject telegraphObject = new("SorceressMeteorTelegraph_Pooled");
        telegraphObject.transform.SetParent(impactPoolRoot, false);
        SorceressMeteorTelegraph pooledTelegraph =
            telegraphObject.AddComponent<SorceressMeteorTelegraph>();
        pooledTelegraph.Prepare(
            impactRadius,
            magicCircleMaterial,
            coreMaterial,
            ReturnTelegraph);
        telegraphObject.SetActive(false);
        allTelegraphs.Add(pooledTelegraph);
        availableTelegraphs.Enqueue(pooledTelegraph);
        return pooledTelegraph;
    }

    void ReturnTelegraph(SorceressMeteorTelegraph pooledTelegraph)
    {
        if (pooledTelegraph == null || impactPoolRoot == null)
            return;
        pooledTelegraph.gameObject.SetActive(false);
        pooledTelegraph.transform.SetParent(impactPoolRoot, false);
        availableTelegraphs.Enqueue(pooledTelegraph);
    }

    SorceressMeteorProjectile AcquireMeteor()
    {
        WarmRuntimePools();
        while (availableMeteors.Count > 0)
        {
            SorceressMeteorProjectile candidate = availableMeteors.Dequeue();
            if (candidate != null)
                return candidate;
        }
        return CreatePooledMeteor();
    }

    SorceressMeteorProjectile CreatePooledMeteor()
    {
        EnsureImpactPoolRoot();
        GameObject meteorObject = new("SorceressMeteor_Pooled");
        meteorObject.transform.SetParent(impactPoolRoot, false);
        meteorObject.transform.position = Vector3.down * 1000f;
        SorceressMeteorProjectile meteor =
            meteorObject.AddComponent<SorceressMeteorProjectile>();
        meteor.Prepare(
            meteorDiameter,
            meteorMesh,
            meteorRockMaterial,
            coreMaterial,
            shellMaterial,
            meteorSmokeMaterial,
            meteorFireMaterial,
            meteorEmberMaterial,
            ReturnMeteor);
        meteorObject.SetActive(false);
        allMeteors.Add(meteor);
        availableMeteors.Enqueue(meteor);
        return meteor;
    }

    void ReturnMeteor(SorceressMeteorProjectile meteor)
    {
        if (meteor == null || impactPoolRoot == null)
            return;
        activeMeteors.Remove(meteor);
        foreach (AudioSource source in meteor.GetComponents<AudioSource>())
            source.Stop();
        meteor.gameObject.SetActive(false);
        meteor.transform.SetParent(impactPoolRoot, false);
        availableMeteors.Enqueue(meteor);
    }

    SorceressBurningGround AcquireBurningGround()
    {
        WarmRuntimePools();
        while (availableBurningGrounds.Count > 0)
        {
            SorceressBurningGround candidate =
                availableBurningGrounds.Dequeue();
            if (candidate != null)
                return candidate;
        }
        return CreatePooledBurningGround();
    }

    SorceressBurningGround CreatePooledBurningGround()
    {
        EnsureImpactPoolRoot();
        GameObject groundObject = new("SorceressMeteorBurningGround_Pooled");
        groundObject.transform.SetParent(impactPoolRoot, false);
        groundObject.transform.position = Vector3.down * 1000f;
        SorceressBurningGround ground =
            groundObject.AddComponent<SorceressBurningGround>();
        ground.Prepare(burningGroundRadius, ReturnBurningGround);
        groundObject.SetActive(false);
        allBurningGrounds.Add(ground);
        availableBurningGrounds.Enqueue(ground);
        return ground;
    }

    void ReturnBurningGround(SorceressBurningGround ground)
    {
        if (ground == null || impactPoolRoot == null)
            return;
        ground.gameObject.SetActive(false);
        ground.transform.SetParent(impactPoolRoot, false);
        availableBurningGrounds.Enqueue(ground);
    }

    SorceressMeteorImpactEffect AcquireImpactEffect()
    {
        WarmImpactPool();
        while (availableImpactEffects.Count > 0)
        {
            SorceressMeteorImpactEffect candidate =
                availableImpactEffects.Dequeue();
            if (candidate != null)
                return candidate;
        }

        CreatePooledImpactEffect();
        return availableImpactEffects.Count > 0
            ? availableImpactEffects.Dequeue()
            : null;
    }

    SorceressMeteorImpactEffect CreatePooledImpactEffect()
    {
        EnsureImpactPoolRoot();
        GameObject impactObject = new("SorceressMeteorImpact_Pooled");
        impactObject.SetActive(false);
        impactObject.transform.SetParent(impactPoolRoot, false);
        SorceressMeteorImpactEffect impactEffect =
            impactObject.AddComponent<SorceressMeteorImpactEffect>();
        impactEffect.Prepare(
            impactRadius,
            meteorDiameter,
            impactLargeRockMesh,
            impactFragmentRockMesh,
            impactRockMaterial,
            ReturnImpactEffect);
        allImpactEffects.Add(impactEffect);
        availableImpactEffects.Enqueue(impactEffect);
        return impactEffect;
    }

    void EnsureImpactPoolRoot()
    {
        if (impactPoolRoot != null)
            return;

        GameObject poolObject = new("SorceressMeteorImpactPool");
        impactPoolRoot = poolObject.transform;
        impactPoolRoot.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        impactPoolRoot.localScale = Vector3.one;
    }

    void ReturnImpactEffect(SorceressMeteorImpactEffect impactEffect)
    {
        if (impactEffect == null)
            return;

        impactEffect.gameObject.SetActive(false);
        availableImpactEffects.Enqueue(impactEffect);
    }

    void RequestDistortionWarmup()
    {
        if (!SorceressMeteorDistortionUtility.Enabled ||
            distortionWarmupRequested)
            return;

        Camera effectCamera =
            SorceressMeteorDistortionUtility.ResolveCamera(
                playerController != null
                    ? playerController.FollowCamera
                    : null);
        if (effectCamera == null)
            return;

        DarkKnightImpactDistortionRuntime.RequestWarmup(effectCamera);
        distortionWarmupRequested = true;
    }

    void ApplyImpactDamage(Vector3 point, float damageMultiplier)
    {
        damagedEnemies.Clear();
        int hitCount = Physics.OverlapSphereNonAlloc(
            point,
            impactRadius,
            hitBuffer,
            enemyLayers,
            QueryTriggerInteraction.Ignore);
        for (int index = 0; index < hitCount; index++)
        {
            Collider candidate = hitBuffer[index];
            hitBuffer[index] = null;
            if (candidate == null)
                continue;

            EnemyHealth enemy =
                candidate.GetComponentInParent<EnemyHealth>();
            if (enemy == null ||
                enemy.IsDead ||
                !damagedEnemies.Add(enemy))
            {
                continue;
            }

            Vector3 hitPoint = candidate.ClosestPoint(point);
            Vector3 direction = hitPoint - point;
            direction.y = 0f;
            float outgoingDamage = impactDamage *
                Mathf.Max(0f, damageMultiplier);
            if (playerController != null)
                outgoingDamage = playerController.ScaleOutgoingDamage(
                    outgoingDamage);
            enemy.TakeDamage(
                outgoingDamage,
                new DamageInfo(
                    playerController != null
                        ? playerController.gameObject
                        : gameObject,
                    point,
                    hitPoint,
                    direction,
                    DamageType.Fire));
        }
    }

    bool CanBeginCast(bool bypassCooldown)
    {
        if (characterHost == null ||
            playerController == null ||
            characterHost.ActiveCharacter == null ||
            characterHost.ActiveCharacter.Id != PlayerCharacterId.Sorceress ||
            characterHost.ActiveVisual != gameObject ||
            playerController.IsExternalInputBlocked ||
            playerController.IsRolling ||
            playerController.IsAttacking ||
            playerController.IsRoaring ||
            playerController.IsPerformingScriptedAction ||
            (locomotion != null &&
             locomotion.IsUpperBodySkillInputLocked) ||
            Time.timeScale <= 0f ||
            (!bypassCooldown &&
             (playerController == null ||
              !playerController.SkillCooldownsDisabled) &&
             Time.time + 0.0001f < nextReadyTime))
        {
            return false;
        }

        return EventSystem.current == null ||
               !EventSystem.current.IsPointerOverGameObject();
    }

    Vector3 GetRequestedTargetPoint()
    {
        if (playerController != null)
            return playerController.CurrentAimWorldPoint;

        return transform.position + transform.forward * maximumCastRange;
    }

    Vector3 ClampAndGroundTarget(Vector3 requestedPoint)
    {
        Vector3 origin =
            playerController != null
                ? playerController.transform.position
                : transform.position;
        Vector3 planarOffset = requestedPoint - origin;
        planarOffset.y = 0f;
        float maximumRange = Mathf.Max(1f, maximumCastRange);
        if (planarOffset.sqrMagnitude > maximumRange * maximumRange)
            planarOffset = planarOffset.normalized * maximumRange;

        Vector3 result = origin + planarOffset;
        Ray groundRay = new(result + Vector3.up * 12f, Vector3.down);
        if (Physics.Raycast(
                groundRay,
                out RaycastHit hit,
                24f,
                groundLayers,
                QueryTriggerInteraction.Ignore))
        {
            result.y = hit.point.y;
        }
        else
        {
            result.y = origin.y;
        }

        return result;
    }

    void FaceTarget(Vector3 point)
    {
        if (playerController == null)
            return;

        Vector3 direction = point - playerController.transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.0001f)
            return;

        playerController.transform.rotation =
            Quaternion.LookRotation(direction.normalized, Vector3.up);
    }

    void FinishCast()
    {
        if (playerController != null &&
            playerController.OwnsScriptedAction(this))
        {
            locomotion?.CancelFullBodyAction();
            playerController.EndScriptedAction(this);
        }

        phase = CastPhase.Ready;
    }

    void CancelCast()
    {
        if (phase == CastPhase.Ready &&
            (playerController == null ||
             !playerController.OwnsScriptedAction(this)))
        {
            return;
        }

        telegraph?.Cancel();
        telegraph = null;
        activeMeteor?.Cancel();
        activeMeteor = null;
        secondaryMeteorPending = false;
        for (int index = activeMeteors.Count - 1; index >= 0; index--)
        {
            SorceressMeteorProjectile meteor = activeMeteors[index];
            if (meteor != null)
                meteor.Cancel();
        }
        activeMeteors.Clear();
        if (playerController != null &&
            playerController.OwnsScriptedAction(this))
        {
            locomotion?.CancelFullBodyAction();
            playerController.EndScriptedAction(this);
        }
        phase = CastPhase.Ready;
    }

    void ResolveOwner()
    {
        if (characterHost == null)
            characterHost = GetComponentInParent<PlayerCharacterHost>();
        if (playerController == null)
            playerController =
                GetComponentInParent<WebGLTestPlayerController>();
        if (augmentStats == null)
            augmentStats = GetComponentInParent<PlayerAugmentStats>() ??
                FindFirstObjectByType<PlayerAugmentStats>();
        if (locomotion == null)
            locomotion = GetComponent<MannyMarkerSyncedLocomotion>();
    }

    float ScaleActionDuration(float duration)
    {
        return playerController != null
            ? playerController.ScaleActionDuration(duration)
            : Mathf.Max(0f, duration);
    }
}
