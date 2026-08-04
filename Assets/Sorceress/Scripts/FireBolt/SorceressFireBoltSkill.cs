using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>
/// Sorceress primary spell. Input, animation, and visuals live on the
/// Sorceress visual prefab, so selecting another class cannot fire it.
/// </summary>
[DisallowMultipleComponent]
public sealed class SorceressFireBoltSkill : MonoBehaviour
{
    const float CastAnimationDuration = 1f;
    const float HandMuzzleForwardOffset = 0.08f;
    const string CastingHandBoneName = "mixamorig:RightHand";

    [Header("Cast")]
    [SerializeField, Min(0.05f)] float castInterval = 1f;
    [SerializeField, Min(0.1f)] float projectileSpeed = 16f;
    [SerializeField, Min(0.5f)] float maximumRange = 12f;
    [SerializeField, Min(0f)] float muzzleHeight = 0.8f;
    [SerializeField, Min(0f)] float muzzleForwardOffset = 0.62f;

    [Header("Damage")]
    [SerializeField, Min(0f)] float directDamage = 8f;
    [SerializeField, Min(0f)] float splashDamage = 4f;
    [SerializeField, Min(0f)] float splashRadius = 1.5f;
    [SerializeField, Min(0.01f)] float collisionRadius = 0.14f;
    [SerializeField] LayerMask enemyLayers = 1 << 8;
    [SerializeField] LayerMask collisionLayers = ~(1 << 7);

    [Header("Procedural VFX Materials")]
    [SerializeField] Material coreMaterial;
    [SerializeField] Material shellMaterial;
    [SerializeField] Material trailMaterial;

    [Header("Vefects Fire VFX Materials")]
    [SerializeField] GameObject burningHitPrefab;
    [SerializeField] Material flameParticleMaterial;
    [SerializeField] Material glowParticleMaterial;
    [SerializeField] Material emberParticleMaterial;
    [SerializeField] Material smokeParticleMaterial;

    [Header("Audio")]
    [SerializeField] SorceressSfxSet sfx;

    PlayerCharacterHost characterHost;
    WebGLTestPlayerController playerController;
    Transform castingHand;
    SorceressHandChargeVfx handChargeVfx;
    float nextCastTime;
    AudioClip previousCastClip;

    public int FiredCount { get; private set; }
    public SorceressFireBoltProjectile LastProjectile { get; private set; }
    public float CastInterval => castInterval;
    public float EffectiveCastInterval =>
        ScaleActionDuration(castInterval);
    public float ProjectileSpeed => projectileSpeed;
    public float MaximumRange => maximumRange;
    public float DirectDamage => directDamage;
    public float SplashDamage => splashDamage;
    public float SplashRadius => splashRadius;
    public bool HasValidVisuals =>
        coreMaterial != null &&
        shellMaterial != null &&
        trailMaterial != null &&
        burningHitPrefab != null &&
        flameParticleMaterial != null &&
        glowParticleMaterial != null &&
        emberParticleMaterial != null &&
        smokeParticleMaterial != null;

    void Awake()
    {
        ResolveOwner();
        ResolveCastingHand();
        EnsureHandChargeVfx();
    }

    void OnEnable()
    {
        ResolveOwner();
        ResolveCastingHand();
        EnsureHandChargeVfx();
        // Prevent the mouse release used to select the class card from also
        // becoming the first spell cast.
        nextCastTime = Time.time + 0.1f;
    }

    void OnDisable()
    {
        StopAllCoroutines();
        handChargeVfx?.StopImmediately();
    }

    void Update()
    {
        if (!CanReadPrimaryInput() ||
            Mouse.current?.leftButton.wasPressedThisFrame != true ||
            Time.time + 0.0001f < nextCastTime)
        {
            return;
        }

        if (!BeginCast(GetAimDirection()))
            return;

        nextCastTime = Time.time +
            (playerController != null &&
             playerController.SkillCooldownsDisabled
                ? 0f
                : Mathf.Max(0.05f, EffectiveCastInterval));
    }

    public void Configure(
        Material fireCoreMaterial,
        Material fireShellMaterial,
        Material fireTrailMaterial,
        GameObject fireBurningHitPrefab,
        Material fireFlameParticleMaterial,
        Material fireGlowParticleMaterial,
        Material fireEmberParticleMaterial,
        Material fireSmokeParticleMaterial)
    {
        coreMaterial = fireCoreMaterial;
        shellMaterial = fireShellMaterial;
        trailMaterial = fireTrailMaterial;
        burningHitPrefab = fireBurningHitPrefab;
        flameParticleMaterial = fireFlameParticleMaterial;
        glowParticleMaterial = fireGlowParticleMaterial;
        emberParticleMaterial = fireEmberParticleMaterial;
        smokeParticleMaterial = fireSmokeParticleMaterial;
        if (Application.isPlaying)
            EnsureHandChargeVfx();
    }

    public void ConfigureAudio(SorceressSfxSet sorceressSfx)
    {
        sfx = sorceressSfx;
    }

#if UNITY_EDITOR
    public SorceressFireBoltProjectile FireForValidation(
        Vector3 worldDirection)
    {
        ResolveOwner();
        ResolveCastingHand();
        return SpawnProjectile(
            NormalizeCastDirection(worldDirection),
            GetHoveredTarget());
    }
#endif

    bool BeginCast(Vector3 worldDirection)
    {
        Vector3 castDirection =
            NormalizeCastDirection(worldDirection);
        EnemyController hoveredTarget = GetHoveredTarget();
        MannyMarkerSyncedLocomotion locomotion =
            playerController?.MarkerSyncedLocomotion;
        bool animationStarted =
            locomotion != null &&
            locomotion.TryPlayUpperBodyAttackForDuration(
                ScaleActionDuration(CastAnimationDuration),
                out _);

        if (!animationStarted)
            return false;

        EnsureHandChargeVfx();
        handChargeVfx?.Play(
            ScaleActionDuration(
                MannyMarkerSyncedLocomotion.UpperBodySkillReleaseTime),
            castDirection);
        StartCoroutine(
            ReleaseProjectileAtCastFrame(
                castDirection,
                hoveredTarget));
        return true;
    }

    IEnumerator ReleaseProjectileAtCastFrame(
        Vector3 castDirection,
        EnemyController hoveredTarget)
    {
        yield return new WaitForSeconds(
            ScaleActionDuration(
                MannyMarkerSyncedLocomotion.UpperBodySkillReleaseTime));

        handChargeVfx?.StopImmediately();
        SpawnProjectile(castDirection, hoveredTarget);
    }

    SorceressFireBoltProjectile SpawnProjectile(
        Vector3 worldDirection,
        EnemyController hoveredTarget)
    {
        ResolveCastingHand();

        Transform owner =
            playerController != null
                ? playerController.transform
                : transform;
        Vector3 origin = GetProjectileOrigin(owner, worldDirection);
        if (EnemyHoverTargetRuntime.IsTargetable(hoveredTarget))
        {
            Collider targetCollider =
                hoveredTarget.GetComponentInChildren<Collider>();
            Vector3 targetPoint =
                targetCollider != null
                    ? targetCollider.bounds.center
                    : hoveredTarget.transform.position + Vector3.up;
            Vector3 targetDirection = targetPoint - origin;
            if (targetDirection.sqrMagnitude > 0.0001f)
                worldDirection = targetDirection.normalized;
        }

        GameObject projectileObject = new("SorceressFireBolt");
        projectileObject.transform.SetPositionAndRotation(
            origin,
            Quaternion.LookRotation(worldDirection, Vector3.up));
        SorceressFireBoltProjectile projectile =
            projectileObject.AddComponent<SorceressFireBoltProjectile>();
        float scaledDirectDamage = playerController != null
            ? playerController.ScaleOutgoingDamage(directDamage)
            : directDamage;
        float scaledSplashDamage = playerController != null
            ? playerController.ScaleOutgoingDamage(splashDamage)
            : splashDamage;
        projectile.Initialize(
            owner.gameObject,
            worldDirection,
            projectileSpeed,
            maximumRange,
            collisionRadius,
            scaledDirectDamage,
            scaledSplashDamage,
            splashRadius,
            collisionLayers,
            enemyLayers,
            coreMaterial,
            shellMaterial,
            trailMaterial,
            burningHitPrefab,
            flameParticleMaterial,
            glowParticleMaterial,
            emberParticleMaterial,
            smokeParticleMaterial,
            sfx);

        PlayCastSound(origin);

        FiredCount++;
        LastProjectile = projectile;
        return projectile;
    }

    void PlayCastSound(Vector3 position)
    {
        SorceressSfxSet.Entry entry = sfx?.lmbCast;
        AudioClip clip = entry?.PickExcluding(previousCastClip);
        if (clip == null)
            return;

        previousCastClip = clip;
        SfxPlayer.Play(
            clip,
            position,
            SfxCategory.Action,
            entry.volume,
            entry.pitch,
            entry.pitchJitter,
            gameObject.GetInstanceID());
    }

    Vector3 GetProjectileOrigin(
        Transform owner,
        Vector3 worldDirection)
    {
        if (castingHand != null)
        {
            return
                castingHand.position +
                worldDirection * HandMuzzleForwardOffset;
        }

        return
            owner.position +
            Vector3.up * muzzleHeight +
            worldDirection * muzzleForwardOffset;
    }

    Vector3 NormalizeCastDirection(Vector3 worldDirection)
    {
        worldDirection = Vector3.ProjectOnPlane(
            worldDirection,
            Vector3.up);
        if (worldDirection.sqrMagnitude <= 0.0001f)
            worldDirection = transform.forward;
        return worldDirection.normalized;
    }

    EnemyController GetHoveredTarget()
    {
        return
            playerController != null
                ? playerController.HoveredEnemy
                : null;
    }

    Vector3 GetAimDirection()
    {
        if (playerController != null &&
            playerController.CurrentAimDirection.sqrMagnitude > 0.0001f)
        {
            return playerController.CurrentAimDirection;
        }

        return transform.forward;
    }

    bool CanReadPrimaryInput()
    {
        ResolveOwner();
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
            Time.timeScale <= 0f)
        {
            return false;
        }

        return EventSystem.current == null ||
               !EventSystem.current.IsPointerOverGameObject();
    }

    void ResolveOwner()
    {
        if (characterHost == null)
            characterHost = GetComponentInParent<PlayerCharacterHost>();
        if (playerController == null)
            playerController =
                GetComponentInParent<WebGLTestPlayerController>();
    }

    float ScaleActionDuration(float duration)
    {
        return playerController != null
            ? playerController.ScaleActionDuration(duration)
            : Mathf.Max(0f, duration);
    }

    void ResolveCastingHand()
    {
        if (castingHand != null)
            return;

        Transform[] transforms =
            GetComponentsInChildren<Transform>(true);
        foreach (Transform candidate in transforms)
        {
            if (candidate.name != CastingHandBoneName)
                continue;

            castingHand = candidate;
            return;
        }
    }

    void EnsureHandChargeVfx()
    {
        if (handChargeVfx != null)
            return;

        ResolveCastingHand();
        if (castingHand == null)
            return;

        handChargeVfx = SorceressHandChargeVfx.CreateFire(
            castingHand,
            coreMaterial,
            shellMaterial,
            trailMaterial,
            flameParticleMaterial,
            glowParticleMaterial,
            emberParticleMaterial);
    }
}
