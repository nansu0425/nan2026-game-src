using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Runtime collision, staff-hit receiver, and radial shockwave source for a
/// summoned Monk temple bell. Physical and attack colliders are separated so
/// the character is blocked without changing the staff target-layer query.
/// </summary>
[DisallowMultipleComponent]
public sealed class MonkTempleBellTarget : MonoBehaviour, IDamageable
{
    const string ReceiverName = "MonkTempleBellHitReceiver";
    const string VisualPivotName = "MonkTempleBellVisualPivot";
    const float WobbleSpring = 150f;
    const float WobbleDamping = 15f;
    const float WobbleImpulse = 72f;
    const float MaximumWobbleAngle = 7f;
    const float FlashDuration = 0.09f;
    const float RadialSmokeLifetime = 2.2f;
    const float RadialSmokeRadius = 6f;
    const int LandingStunHitBufferSize = 64;
    const int AggroHitBufferSize = 96;
    const float AggroScanInterval = 0.2f;
    const string AggroTargetName = "MonkTempleBellAggroTarget";
    const string BodyCollisionDebugName =
        "MonkTempleBellBodyCollisionDebug";
    const string AttackReceiverDebugName =
        "MonkTempleBellAttackReceiverDebug";

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly Color BodyCollisionDebugColor =
        new(1f, 0.12f, 0.06f, 0.95f);
    static readonly Color AttackReceiverDebugColor =
        new(1f, 0.82f, 0.08f, 0.95f);
    static readonly Vector3 BodyColliderScale =
        new(0.65f, 0.9f, 0.65f);
    static readonly Vector3 AttackReceiverColliderScale =
        new(0.75f, 0.95f, 0.75f);

    WebGLTestPlayerController owner;
    LayerMask enemyLayers;
    float groundHeight;
    float shockwaveRadius;
    float shockwaveDamage;
    float shockwaveExpansionDuration;
    float landingStunDuration;
    float aggroRadius;
    bool showShockwaveDebug;
    bool showCollisionDebug;
    bool summoning;
    bool aggroActive;
    float nextAggroScanAt;
    Transform visualPivot;
    Transform aggroTarget;
    Quaternion visualRestLocalRotation = Quaternion.identity;
    Renderer[] bellRenderers;
    readonly Collider[] landingStunHitBuffer =
        new Collider[LandingStunHitBufferSize];
    readonly HashSet<EnemyController> landingStunEnemies = new();
    readonly Collider[] aggroHitBuffer = new Collider[AggroHitBufferSize];
    readonly HashSet<EnemyController> tauntedEnemies = new();
    MaterialPropertyBlock flashProperties;
    Vector2 wobbleAngles;
    Vector2 wobbleVelocity;
    float flashRemaining;
    CombatArcDebugRenderer bodyCollisionDebugRenderer;
    CombatArcDebugRenderer attackReceiverDebugRenderer;

    public int StrikeCount { get; private set; }
    public int ShockwaveCount { get; private set; }
    public float ShockwaveRadius => shockwaveRadius;
    public float ShockwaveDamage => shockwaveDamage;
    public float ShockwaveExpansionDuration => shockwaveExpansionDuration;
    public float LandingStunDuration => landingStunDuration;
    public bool LandingStunTriggered { get; private set; }
    public int LandingStunCount { get; private set; }
    public int EnemyAttackHitCount { get; private set; }
    public bool AggroActive => aggroActive;
    public int AggroTargetCount => tauntedEnemies.Count;
    public float AggroRadius => aggroRadius;
    public bool HasVisualWobblePivot => visualPivot != null;
    public bool IsSummoning => summoning;
    public Transform VisualPivot => visualPivot;
    public bool HasSolidBodyCollider =>
        TryGetComponent(out CapsuleCollider body) && !body.isTrigger;
    public bool HasAttackReceiverCollider
    {
        get
        {
            Transform receiver = transform.Find(ReceiverName);
            return receiver != null &&
                receiver.TryGetComponent(out CapsuleCollider collider) &&
                collider.isTrigger;
        }
    }

    public void Configure(
        WebGLTestPlayerController skillOwner,
        float bellGroundHeight,
        float radius,
        float damage,
        float expansionDuration,
        float stunDuration,
        float bellAggroRadius,
        LayerMask targetLayers,
        bool showDebug,
        bool showColliderDebug)
    {
        owner = skillOwner;
        groundHeight = bellGroundHeight;
        shockwaveRadius = Mathf.Max(0.01f, radius);
        shockwaveDamage = Mathf.Max(0f, damage);
        shockwaveExpansionDuration = Mathf.Max(0.01f, expansionDuration);
        landingStunDuration = Mathf.Max(0.05f, stunDuration);
        aggroRadius = Mathf.Max(0.1f, bellAggroRadius);
        enemyLayers = targetLayers;
        showShockwaveDebug = showDebug;
        showCollisionDebug = showColliderDebug;
        MonkTempleBellElementImpactVfx.PreloadAssets();
        MonkTempleBellLightningBurstVfx.PreloadAssets();
        MonkTempleBellIceBurstVfx.PreloadAssets();
        MonkTempleBellRadialSmoke.PreloadAssets();
        EnsureColliders();
        EnsureAggroTarget();
        UpdateCollisionDebug();
    }

    public void Strike(Vector3 hitPoint, Vector3 hitDirection)
    {
        if (summoning)
            return;

        StrikeCount++;
        ApplyWobbleImpulse(hitDirection);
        flashRemaining = FlashDuration;
        UpdateBellFlash(0f);
        MonkElement strikeElement = ResolveStrikeElement();
        if (strikeElement == MonkElement.None)
        {
            MonkTempleBellImpactVfx.Play(hitPoint, hitDirection);
        }
        else if (strikeElement == MonkElement.Lightning)
        {
            MonkTempleBellElementImpactVfx.Play(
                hitPoint,
                hitDirection,
                strikeElement);
        }
        PlayLightningElementBurst(strikeElement);

        Vector3 shockwaveOrigin = GetShockwaveOrigin();
        PlayIceElementBurst(strikeElement, shockwaveOrigin);
        PlayRadialSmoke(strikeElement == MonkElement.Ice);

        GameObject waveObject = new("MonkTempleBellShockwave");
        waveObject.transform.SetParent(transform, false);
        waveObject.transform.position = shockwaveOrigin;
        MonkTempleBellShockwave wave =
            waveObject.AddComponent<MonkTempleBellShockwave>();
        wave.Configure(
            owner,
            shockwaveRadius,
            shockwaveDamage,
            shockwaveExpansionDuration,
            enemyLayers,
            showShockwaveDebug);
        ShockwaveCount++;
    }

    public void PlayRadialSmoke()
    {
        PlayRadialSmoke(false);
    }

    void PlayRadialSmoke(bool iceVariant)
    {
        SpawnRadialSmoke(GetShockwaveOrigin(), iceVariant);
    }

    public void ApplyLandingStun()
    {
        if (LandingStunTriggered)
            return;

        LandingStunTriggered = true;
        landingStunEnemies.Clear();
        Vector3 origin = GetShockwaveOrigin();
        int hitCount = Physics.OverlapSphereNonAlloc(
            origin,
            shockwaveRadius + 2f,
            landingStunHitBuffer,
            enemyLayers,
            QueryTriggerInteraction.Ignore);
        float effectiveDuration = ResolveLandingStunDuration();

        for (int index = 0; index < hitCount; index++)
        {
            Collider candidate = landingStunHitBuffer[index];
            landingStunHitBuffer[index] = null;
            if (candidate == null ||
                (owner != null &&
                 candidate.transform.IsChildOf(owner.transform)))
            {
                continue;
            }

            EnemyController enemy =
                candidate.GetComponentInParent<EnemyController>();
            if (enemy == null || landingStunEnemies.Contains(enemy))
                continue;

            Vector3 sampleOrigin = origin;
            sampleOrigin.y = candidate.bounds.center.y;
            Vector3 contact = candidate.ClosestPoint(sampleOrigin);
            Vector3 horizontalOffset = contact - sampleOrigin;
            horizontalOffset.y = 0f;
            if (horizontalOffset.sqrMagnitude >
                shockwaveRadius * shockwaveRadius)
            {
                continue;
            }

            landingStunEnemies.Add(enemy);
            if (!enemy.ApplyCrowdControlStun(effectiveDuration))
                continue;

            EnemyRoarStunVfx stunVfx =
                enemy.GetComponent<EnemyRoarStunVfx>();
            if (stunVfx == null)
                stunVfx = enemy.gameObject.AddComponent<EnemyRoarStunVfx>();
            stunVfx.Play(effectiveDuration, origin);
            LandingStunCount++;
        }

        for (int index = hitCount;
            index < landingStunHitBuffer.Length;
            index++)
        {
            if (landingStunHitBuffer[index] == null)
                break;
            landingStunHitBuffer[index] = null;
        }
        landingStunEnemies.Clear();
    }

    public void ActivateAggro()
    {
        if (summoning || aggroActive)
            return;

        EnsureAggroTarget();
        aggroActive = true;
        nextAggroScanAt = 0f;
        ScanForAggroTargets();
    }

    public void TakeDamage(float amount, DamageInfo info)
    {
        if (summoning)
            return;

        EnemyAttackHitCount++;
        Vector3 hitDirection = info.HasContact
            ? info.HitDirection
            : transform.position - info.SourcePosition;
        hitDirection.y = 0f;
        if (hitDirection.sqrMagnitude <= 0.0001f)
            hitDirection = transform.forward;
        hitDirection.Normalize();

        Vector3 hitPoint = info.HasContact
            ? info.HitPoint
            : aggroTarget != null
                ? aggroTarget.position
                : transform.position;
        ApplyWobbleImpulse(hitDirection);
        flashRemaining = FlashDuration;
        UpdateBellFlash(0f);
        MonkTempleBellImpactVfx.Play(hitPoint, hitDirection);
    }

    float ResolveLandingStunDuration()
    {
        PlayerAugmentStats augmentStats = owner != null
            ? owner.GetComponent<PlayerAugmentStats>()
            : null;
        if (augmentStats == null)
            augmentStats = FindFirstObjectByType<PlayerAugmentStats>();
        return landingStunDuration *
            (augmentStats != null
                ? augmentStats.QStunDurationMultiplier
                : 1f);
    }

    public void SetSummoning(bool value)
    {
        summoning = value;
        CapsuleCollider bodyCollider = GetComponent<CapsuleCollider>();
        if (bodyCollider != null)
            bodyCollider.enabled = !summoning;

        Transform receiverTransform = transform.Find(ReceiverName);
        CapsuleCollider attackReceiver = receiverTransform != null
            ? receiverTransform.GetComponent<CapsuleCollider>()
            : null;
        if (attackReceiver != null)
            attackReceiver.enabled = !summoning;
        UpdateCollisionDebug();
    }

    MonkElement ResolveStrikeElement()
    {
        if (owner == null)
            return MonkElement.None;

        MonkElementSelection elementSelection =
            owner.GetComponentInChildren<MonkElementSelection>(true);
        return elementSelection != null
            ? elementSelection.CurrentElement
            : MonkElement.None;
    }

    void PlayLightningElementBurst(MonkElement strikeElement)
    {
        if (strikeElement != MonkElement.Lightning)
            return;

        Vector3 burstOrigin = transform.position;
        float bellDiameter = 1f;
        if (TryGetRendererBounds(out Bounds bounds))
        {
            burstOrigin = bounds.center;
            bellDiameter = Mathf.Max(bounds.size.x, bounds.size.z);
        }

        Vector3 textureForward = Vector3.ProjectOnPlane(
            transform.forward,
            Vector3.up);
        if (textureForward.sqrMagnitude <= 0.0001f)
            textureForward = Vector3.forward;
        Quaternion burstRotation = Quaternion.LookRotation(
            Vector3.up,
            textureForward.normalized);
        float burstRadius = Mathf.Max(
            bellDiameter * 1.35f,
            shockwaveRadius * 0.68f) * 2f;
        MonkTempleBellLightningBurstVfx.Play(
            burstOrigin,
            burstRotation,
            burstRadius);
    }

    void PlayIceElementBurst(
        MonkElement strikeElement,
        Vector3 burstOrigin)
    {
        if (strikeElement != MonkElement.Ice)
            return;

        float bellDiameter = 1f;
        if (TryGetRendererBounds(out Bounds bounds))
            bellDiameter = Mathf.Max(bounds.size.x, bounds.size.z);
        float lightningBaseRadius = Mathf.Max(
            bellDiameter * 1.35f,
            shockwaveRadius * 0.68f) * 2f;
        float lightningOuterRingRadius =
            lightningBaseRadius * 2.42f * 0.5f;
        MonkTempleBellIceBurstVfx.Play(
            burstOrigin,
            lightningOuterRingRadius,
            shockwaveExpansionDuration);
    }

    void SpawnRadialSmoke(Vector3 origin, bool iceVariant)
    {
        GameObject smokeRoot = new(
            iceVariant
                ? "MonkTempleBellIceRadialSmoke"
                : "MonkTempleBellRadialSmoke")
        {
            hideFlags = HideFlags.DontSave
        };
        smokeRoot.transform.position = origin;

        float bellDiameter = 1f;
        if (TryGetRendererBounds(out Bounds bounds))
            bellDiameter = Mathf.Max(bounds.size.x, bounds.size.z);

        MonkTempleBellRadialSmoke.Spawn(
            smokeRoot.transform,
            RadialSmokeRadius,
            bellDiameter,
            iceVariant);
        Destroy(smokeRoot, RadialSmokeLifetime);
    }

    void Update()
    {
        UpdateAggro();
        UpdateWobble(Time.deltaTime);
        UpdateBellFlash(Time.deltaTime);
        UpdateCollisionDebug();
    }

    void OnDisable()
    {
        ReleaseAggroTargets();
        if (visualPivot != null)
            visualPivot.localRotation = visualRestLocalRotation;
        ClearBellFlash();
        bodyCollisionDebugRenderer?.Hide();
        attackReceiverDebugRenderer?.Hide();
    }

    void UpdateAggro()
    {
        if (!aggroActive || Time.time < nextAggroScanAt)
            return;

        nextAggroScanAt = Time.time + AggroScanInterval;
        ScanForAggroTargets();
    }

    void ScanForAggroTargets()
    {
        if (!aggroActive || aggroTarget == null)
            return;

        Vector3 origin = aggroTarget.position;
        int hitCount = Physics.OverlapSphereNonAlloc(
            origin,
            aggroRadius + 2f,
            aggroHitBuffer,
            enemyLayers,
            QueryTriggerInteraction.Ignore);
        for (int index = 0; index < hitCount; index++)
        {
            Collider candidate = aggroHitBuffer[index];
            aggroHitBuffer[index] = null;
            if (candidate == null)
                continue;

            EnemyController enemy =
                candidate.GetComponentInParent<EnemyController>();
            if (enemy == null || tauntedEnemies.Contains(enemy))
                continue;

            Vector3 sampleOrigin = origin;
            sampleOrigin.y = candidate.bounds.center.y;
            Vector3 contact = candidate.ClosestPoint(sampleOrigin);
            Vector3 horizontalOffset = contact - sampleOrigin;
            horizontalOffset.y = 0f;
            if (horizontalOffset.sqrMagnitude > aggroRadius * aggroRadius)
                continue;

            if (enemy.TrySetTemporaryTarget(this, aggroTarget, this))
                tauntedEnemies.Add(enemy);
        }

        for (int index = hitCount; index < aggroHitBuffer.Length; index++)
        {
            if (aggroHitBuffer[index] == null)
                break;
            aggroHitBuffer[index] = null;
        }
    }

    void ReleaseAggroTargets()
    {
        aggroActive = false;
        foreach (EnemyController enemy in tauntedEnemies)
        {
            if (enemy != null)
                enemy.ClearTemporaryTarget(this);
        }
        tauntedEnemies.Clear();
    }

    void EnsureAggroTarget()
    {
        if (aggroTarget != null)
            return;

        Transform existing = transform.Find(AggroTargetName);
        if (existing != null)
        {
            aggroTarget = existing;
            return;
        }

        GameObject targetObject = new(AggroTargetName);
        aggroTarget = targetObject.transform;
        aggroTarget.SetParent(transform, false);
        if (TryGetRendererBounds(out Bounds bounds))
            aggroTarget.position = bounds.center;
    }

    void EnsureColliders()
    {
        int defaultLayer = LayerMask.NameToLayer("Default");
        if (defaultLayer >= 0)
            gameObject.layer = defaultLayer;

        RemoveLegacyBoxCollider(gameObject);
        CapsuleCollider bodyCollider = GetComponent<CapsuleCollider>();
        if (bodyCollider == null)
            bodyCollider = gameObject.AddComponent<CapsuleCollider>();

        Vector3 colliderCenter = Vector3.zero;
        Vector3 colliderSize = Vector3.one;
        bool hasRendererBounds = TryGetRendererBounds(out Bounds bounds);
        if (hasRendererBounds)
        {
            colliderCenter = transform.InverseTransformPoint(bounds.center);
            Vector3 scale = transform.lossyScale;
            colliderSize = new Vector3(
                DivideByScale(bounds.size.x, scale.x),
                DivideByScale(bounds.size.y, scale.y),
                DivideByScale(bounds.size.z, scale.z));
        }

        bodyCollider.center = colliderCenter;
        bodyCollider.direction = 1;
        bodyCollider.radius = GetHorizontalRadius(
            colliderSize,
            BodyColliderScale.x);
        bodyCollider.height = Mathf.Max(
            bodyCollider.radius * 2f,
            colliderSize.y * BodyColliderScale.y);
        bodyCollider.isTrigger = false;

        Transform receiverTransform = transform.Find(ReceiverName);
        if (receiverTransform == null)
        {
            GameObject receiverObject = new(ReceiverName);
            receiverTransform = receiverObject.transform;
            receiverTransform.SetParent(transform, false);
        }

        int enemyLayer = LayerMask.NameToLayer("Enemy");
        if (enemyLayer >= 0)
            receiverTransform.gameObject.layer = enemyLayer;

        RemoveLegacyBoxCollider(receiverTransform.gameObject);
        CapsuleCollider attackReceiver =
            receiverTransform.GetComponent<CapsuleCollider>();
        if (attackReceiver == null)
        {
            attackReceiver =
                receiverTransform.gameObject.AddComponent<CapsuleCollider>();
        }

        attackReceiver.center = colliderCenter;
        attackReceiver.direction = 1;
        attackReceiver.radius = GetHorizontalRadius(
            colliderSize,
            AttackReceiverColliderScale.x);
        attackReceiver.height = Mathf.Max(
            attackReceiver.radius * 2f,
            colliderSize.y * AttackReceiverColliderScale.y);
        attackReceiver.isTrigger = true;

        if (hasRendererBounds)
            EnsureVisualPivot(bounds);
    }

    void UpdateCollisionDebug()
    {
#if UNITY_EDITOR
        if (!showCollisionDebug)
        {
            bodyCollisionDebugRenderer?.Hide();
            attackReceiverDebugRenderer?.Hide();
            return;
        }

        CapsuleCollider bodyCollider = GetComponent<CapsuleCollider>();
        ShowColliderDebug(
            bodyCollider,
            ref bodyCollisionDebugRenderer,
            BodyCollisionDebugName,
            BodyCollisionDebugColor,
            0.08f);

        Transform receiverTransform = transform.Find(ReceiverName);
        CapsuleCollider attackReceiver = receiverTransform != null
            ? receiverTransform.GetComponent<CapsuleCollider>()
            : null;
        ShowColliderDebug(
            attackReceiver,
            ref attackReceiverDebugRenderer,
            AttackReceiverDebugName,
            AttackReceiverDebugColor,
            0.035f);
#endif
    }

#if UNITY_EDITOR
    void ShowColliderDebug(
        CapsuleCollider collider,
        ref CombatArcDebugRenderer debugRenderer,
        string debugName,
        Color color,
        float lineWidth)
    {
        if (collider == null || !collider.enabled)
        {
            debugRenderer?.Hide();
            return;
        }

        debugRenderer ??= CombatArcDebugRenderer.Create(
            transform,
            debugName);
        Vector3 scale = collider.transform.lossyScale;
        float horizontalScale = Mathf.Max(
            Mathf.Abs(scale.x),
            Mathf.Abs(scale.z));
        float worldRadius = collider.radius * horizontalScale;
        float worldHeight = Mathf.Max(
            worldRadius * 2f,
            collider.height * Mathf.Abs(scale.y));
        debugRenderer.ShowCapsule(
            collider.transform.TransformPoint(collider.center),
            collider.transform.rotation,
            worldRadius,
            worldHeight,
            color,
            lineWidth);
    }
#endif

    void EnsureVisualPivot(Bounds rendererBounds)
    {
        if (visualPivot != null)
            return;

        Transform existingPivot = transform.Find(VisualPivotName);
        if (existingPivot != null)
        {
            visualPivot = existingPivot;
            visualRestLocalRotation = visualPivot.localRotation;
            bellRenderers = visualPivot.GetComponentsInChildren<Renderer>(true);
            return;
        }

        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
        HashSet<Transform> visualRoots = new();
        for (int index = 0; index < renderers.Length; index++)
        {
            Transform visualRoot = renderers[index].transform;
            if (visualRoot == transform)
                continue;
            while (visualRoot.parent != null &&
                   visualRoot.parent != transform)
            {
                visualRoot = visualRoot.parent;
            }
            if (visualRoot.parent == transform)
                visualRoots.Add(visualRoot);
        }

        if (visualRoots.Count == 0)
        {
            bellRenderers = renderers;
            return;
        }

        GameObject pivotObject = new(VisualPivotName);
        visualPivot = pivotObject.transform;
        visualPivot.SetParent(transform, false);
        visualPivot.position = new Vector3(
            rendererBounds.center.x,
            Mathf.Lerp(rendererBounds.center.y, rendererBounds.max.y, 0.72f),
            rendererBounds.center.z);
        visualPivot.rotation = transform.rotation;
        visualRestLocalRotation = visualPivot.localRotation;

        foreach (Transform visualRoot in visualRoots)
            visualRoot.SetParent(visualPivot, true);
        bellRenderers = visualPivot.GetComponentsInChildren<Renderer>(true);
    }

    void ApplyWobbleImpulse(Vector3 hitDirection)
    {
        if (visualPivot == null)
            return;

        hitDirection.y = 0f;
        if (hitDirection.sqrMagnitude <= 0.0001f)
            hitDirection = transform.forward;
        Vector3 localDirection =
            transform.InverseTransformDirection(hitDirection.normalized);
        Vector2 angularDirection = new(
            -localDirection.z,
            localDirection.x);
        wobbleAngles += angularDirection * 1.1f;
        wobbleAngles = Vector2.ClampMagnitude(
            wobbleAngles,
            MaximumWobbleAngle);
        wobbleVelocity += angularDirection * WobbleImpulse;
        wobbleVelocity = Vector2.ClampMagnitude(
            wobbleVelocity,
            WobbleImpulse * 1.8f);
        visualPivot.localRotation =
            visualRestLocalRotation *
            Quaternion.Euler(wobbleAngles.x, 0f, wobbleAngles.y);
    }

    void UpdateWobble(float deltaTime)
    {
        if (visualPivot == null || deltaTime <= 0f)
            return;

        wobbleVelocity -= wobbleAngles * (WobbleSpring * deltaTime);
        wobbleVelocity *= Mathf.Exp(-WobbleDamping * deltaTime);
        wobbleAngles += wobbleVelocity * deltaTime;
        wobbleAngles = Vector2.ClampMagnitude(
            wobbleAngles,
            MaximumWobbleAngle);
        visualPivot.localRotation =
            visualRestLocalRotation *
            Quaternion.Euler(wobbleAngles.x, 0f, wobbleAngles.y);
    }

    void UpdateBellFlash(float deltaTime)
    {
        if (flashRemaining <= 0f || bellRenderers == null)
            return;

        flashRemaining = Mathf.Max(0f, flashRemaining - deltaTime);
        if (flashRemaining <= 0f)
        {
            ClearBellFlash();
            return;
        }

        float intensity = flashRemaining / FlashDuration;
        Color flashColor = Color.Lerp(
            Color.white,
            new Color(2.2f, 1.45f, 0.28f, 1f),
            intensity);
        flashProperties ??= new MaterialPropertyBlock();
        flashProperties.Clear();
        flashProperties.SetColor(BaseColorId, flashColor);
        for (int index = 0; index < bellRenderers.Length; index++)
        {
            if (bellRenderers[index] != null)
                bellRenderers[index].SetPropertyBlock(flashProperties);
        }
    }

    void ClearBellFlash()
    {
        flashRemaining = 0f;
        if (bellRenderers == null)
            return;
        for (int index = 0; index < bellRenderers.Length; index++)
        {
            if (bellRenderers[index] != null)
                bellRenderers[index].SetPropertyBlock(null);
        }
    }

    Vector3 GetShockwaveOrigin() => new(
        transform.position.x,
        groundHeight + 0.05f,
        transform.position.z);

    bool TryGetRendererBounds(out Bounds bounds)
    {
        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
        bounds = default;
        bool hasBounds = false;
        for (int index = 0; index < renderers.Length; index++)
        {
            Renderer candidate = renderers[index];
            if (candidate == null ||
                (candidate.hideFlags & HideFlags.DontSave) != 0)
            {
                continue;
            }

            if (!hasBounds)
            {
                bounds = candidate.bounds;
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(candidate.bounds);
            }
        }
        return hasBounds;
    }

    static float DivideByScale(float value, float scale) =>
        value / Mathf.Max(Mathf.Abs(scale), 0.0001f);

    static float GetHorizontalRadius(
        Vector3 colliderSize,
        float diameterScale) =>
        Mathf.Min(colliderSize.x, colliderSize.z) *
        Mathf.Max(0.01f, diameterScale) * 0.5f;

    static void RemoveLegacyBoxCollider(GameObject target)
    {
        if (target == null || !target.TryGetComponent(out BoxCollider legacy))
            return;
        legacy.enabled = false;
        Destroy(legacy);
    }
}
