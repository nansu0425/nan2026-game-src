using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;

[RequireComponent(typeof(CharacterController))]
public sealed class WebGLTestPlayerController : MonoBehaviour
{
    const int HoverRaycastBufferSize = 32;
    const int BasicAttackIndex = 0;
    const int ElementSkillAttackIndex = 2;
    const string CooldownFreeSceneName = "SampleSceneChanpago";

    [Header("Movement")]
    [SerializeField] float moveSpeed = 4f;
    [SerializeField] float runSpeed = 6f;
    [SerializeField] float moveAcceleration = 24f;
    [SerializeField] float moveDeceleration = 32f;
    [SerializeField] float gravity = -22f;
    [FormerlySerializedAs("idleAimTurnSpeed")]
    [SerializeField] float aimFacingTurnSpeed = 720f;
    [SerializeField] float movingEnterSpeed = 0.15f;
    [SerializeField] float movingExitSpeed = 0.08f;

    [Header("Roll")]
    [SerializeField] float rollDistance = 4.5f;
    [SerializeField] float rollCooldown = 0f;
    [SerializeField] float rollInputBufferDuration = 0.2f;
    [SerializeField, Range(0f, 1f)]
    float backwardRollDistanceScale = 0.8f;

    [Header("Attack")]
    [SerializeField] float attackInputBufferDuration = 0.2f;
    [SerializeField, Range(0f, 1f)]
    float basicAttackRollCancelStartNormalized = 0.72f;

    [Header("Roar")]
    [SerializeField, Min(0)] int roarEffectFrame = 60;

    [Header("Skill cooldowns")]
    [SerializeField, Min(0f)] float qCooldown = 8f;
    [SerializeField, Min(0f)] float eCooldown = 3f;
    [SerializeField] bool disableSkillCooldowns;

    [Header("Debug")]
    [SerializeField] bool hideDebugHud;

    [Header("Mouse Aim")]
    [SerializeField] float maxUpperBodyAimYaw = 75f;
    [SerializeField] float upperBodyAimBlendSpeed = 8f;

    [Header("Enemy Targeting")]
    [SerializeField] LayerMask enemyTargetLayers = 1 << 8;
    [SerializeField] LayerMask hoverOcclusionLayers =
        Physics.DefaultRaycastLayers;
    [SerializeField, Min(1f)] float enemyHoverMaxDistance = 250f;
    [SerializeField, Min(0f)] float softLockTurnSpeed = 1440f;
    [Tooltip(
        "Per-attack normalized time at which target tracking commits. " +
        "X=LMB, Y=RMB, Z=E.")]
    [SerializeField] Vector3 softLockCommitNormalized =
        new(0.35f, 0.4f, 0.42f);

    [Header("Quarter View Camera")]
    [SerializeField] Transform followCamera;
    [SerializeField] Vector3 cameraOffset = new(8.1f, 16.4f, -8.1f);
    [SerializeField] float cameraFieldOfView = 30f;
    [SerializeField] float cameraSmoothTime = 0.12f;

    /// <summary>
    /// 플레이어가 화면 정중앙에서 <b>위로</b> 얼마나 올라가 있는가. 화면 높이 대비 비율이다
    /// (0.1 = 화면 높이의 10% 만큼 위, 0 = 정중앙, 음수면 아래).
    ///
    /// <para>0 이면 카메라가 겨누는 점이 <c>루트 + 0.8m</c> = <b>머리 높이</b>라, 머리가
    /// 정중앙에 오고 몸이 그 아래로 늘어져 캐릭터 전체는 중앙보다 아래로 보인다. 캐릭터가
    /// 화면에서 차지하는 높이가 대략 0.10 이므로, 이 값을 그만큼 주면 <b>발끝이 정중앙</b>에
    /// 오고 몸 전체가 중앙 위에 선다.</para>
    ///
    /// <para><b>각도·거리를 건드리지 않는다</b> — 카메라를 자기 up 축으로만 밀어 프레임을
    /// 다시 잡는 것이라 pitch·yaw·플레이어까지의 거리가 그대로다. 비율이라서 FOV 나 거리를
    /// 나중에 바꿔도 프레이밍은 유지된다.</para>
    ///
    /// <para><b>앞이 그만큼 덜 보인다</b> — 화면 아래쪽은 카메라 쪽(남동)이므로, 플레이어를
    /// 올리면 북서쪽 지면이 프레임에서 밀려난다. <c>BattleStageLayouts.CameraGroundReach</c>
    /// 가 이 값을 반영해야 한다.</para>
    /// </summary>
    [SerializeField, Range(-0.3f, 0.3f)] float cameraFramingOffset = 0.1f;

    [Header("Animation")]
    [SerializeField] Animator animator;
    [SerializeField] float aimDampTime = 0.1f;

    static readonly int DirectionParameter =
        Animator.StringToHash("Direction");
    static readonly int GroundSpeedParameter =
        Animator.StringToHash("GroundSpeed");
    static readonly int ShouldMoveParameter =
        Animator.StringToHash("ShouldMove");
    static readonly int AimYawParameter = Animator.StringToHash("AimYaw");

    enum BufferedActionType
    {
        None,
        Attack,
        Roll,
    }

    CharacterController characterController;
    MannyMarkerSyncedLocomotion markerSyncedLocomotion;
    DarkKnightRightClickRedLightningVfx darkKnightQDamageAura;
    SorceressChainLightningCombat sorceressChainLightning;
    SorceressIceNovaSkill sorceressIceNova;
    MonkStaffCombat monkStaffCombat;
    MonkTargetRushSkill monkTargetRush;
    MonkIceSpikeSkill monkIceSpike;
    MonkTempleBellSkill monkTempleBell;
    SorceressMeteorSkill sorceressMeteor;
    GameFlowController gameFlow;
    PlayerHealth playerHealth;
    PlayerAugmentStats augmentStats;
    Vector3 smoothedCameraFocusPoint;
    Vector3 cameraVelocity;
    Vector3 aimDirection;
    Vector3 aimWorldPoint;
    Vector3 planarVelocity;
    Vector3 actualPlanarVelocity;
    Vector3 lastMovementDirection;
    Vector3 lastWASDDirection;
    Vector3 rollDirection;
    Vector3 requestedAttackRootMotionTotal;
    Vector3 appliedAttackRootMotionTotal;
    Vector3 bufferedAttackRootMotionDelta;
    Vector3 bufferedAttackAimDirection;
    Vector3 bufferedAttackAimWorldPoint;
    Vector3 pendingMonkElementSkillAimDirection;
    Vector3 pendingMonkElementSkillAimWorldPoint;
    Vector2 localMoveInput;
    float verticalVelocity;
    float smoothedDeltaTime;
    float smoothedUpperBodyAimYaw;
    float upperBodyAimYawVelocity;
    float currentUpperBodyAimWeight;
    float currentLocomotionDirectionAngle;
    float currentGroundSpeed;
    float rollElapsed;
    float activeRollDuration;
    float activeRollDistanceScale = 1f;
    float rollCooldownRemaining;
    float qCooldownRemaining;
    float eCooldownRemaining;
    float moveSpeedMultiplier = 1f;
    float damageMultiplier = 1f;
    float attackSpeedMultiplier = 1f;
    float skillCooldownMultiplier = 1f;
    float bufferedActionExpiresAtUnscaled;
    bool locomotionMoving;
    bool isRolling;
    bool isAttacking;
    bool isRoaring;
    bool externalInputBlocked;
    bool roarEffectPending;
    bool runDirectionAllowed;
    bool running;
    bool attackRootMotionHitSide;
    bool attackFacingCommitted;
    MonoBehaviour scriptedActionOwner;
    float cameraShakeStrength;
    float cameraShakeDuration;
    float cameraShakeRemaining;
    float cameraShakeSeed;
    int activeAttackIndex = -1;
    int bufferedAttackIndex = -1;
    BufferedActionType bufferedActionType;
    Vector3 bufferedRollDirection;
    EnemyHealth hoveredEnemy;
    EnemyHealth bufferedAttackTarget;
    EnemyHealth activeAttackTarget;
    EnemyHealth pendingMonkElementSkillTarget;
    bool monkElementSkillReleasePending;
    readonly RaycastHit[] hoverRaycastHits =
        new RaycastHit[HoverRaycastBufferSize];
    GUIStyle titleStyle;
    GUIStyle labelStyle;

#if UNITY_EDITOR
    Vector2? editorMovementOverride;
    Vector3? editorAimDirectionOverride;
    bool? editorRunningOverride;
    bool editorRollRequested;
    bool editorRoarRequested;
    int editorAttackRequested = -1;
    EnemyHealth editorAttackTargetOverride;
#endif

    /// <summary>따라오는 카메라. 전환 검사가 카메라가 제자리에 있는지 보는 데 쓴다.</summary>
    public Transform FollowCamera => followCamera;

    /// <summary>
    /// 카메라를 보간 없이 플레이어 자리로 즉시 옮긴다.
    /// <b>플레이어를 순간이동시킨 쪽이 반드시 불러야 한다.</b>
    ///
    /// <para>카메라는 <see cref="Vector3.SmoothDamp"/> 로 따라오므로, 스테이지 전환처럼
    /// 수백 m 를 건너뛰면 <b>그 거리를 훑으며 날아간다</b>(구역 루트가 500m 간격이라 실측
    /// 510m). 그러면 플레이어에게는 "다음 방으로 걸어 들어갔다"가 아니라 "어딘가로
    /// 던져졌다"로 읽힌다.</para>
    /// </summary>
    public void SnapCameraToPlayer() => SnapCamera();

    /// <summary>플레이어 기준 카메라 위치. 고정 쿼터뷰라 상수처럼 쓰인다.</summary>
    public Vector3 CameraOffset => cameraOffset;

    public Vector3 CurrentAimDirection => aimDirection;
    public Vector3 CurrentAimWorldPoint => aimWorldPoint;
    public Vector3 CurrentLocomotionDirection => lastMovementDirection;
    public Vector2 CurrentLocalMoveInput => localMoveInput;
    public Vector3 CurrentPlanarVelocity => actualPlanarVelocity;
    public float CurrentPlanarSpeed => actualPlanarVelocity.magnitude;
    public float CurrentLocomotionDirectionAngle =>
        currentLocomotionDirectionAngle;
    public float CurrentGroundSpeed => currentGroundSpeed;
    public float CurrentUpperBodyAimYaw => smoothedUpperBodyAimYaw;
    public float CurrentUpperBodyAimWeight => currentUpperBodyAimWeight;
    public bool IsLocomotionMoving => locomotionMoving;
    public bool CanRunInCurrentDirection => runDirectionAllowed;
    public bool IsRunning => running;
    public bool HasGroundContact =>
        characterController != null &&
        (characterController.isGrounded ||
         (characterController.collisionFlags &
          CollisionFlags.Below) != 0);
    public bool IsRolling => isRolling;
    public bool IsAttacking => isAttacking;
    public bool IsUpperBodyBasicAttackActive =>
        isAttacking &&
        markerSyncedLocomotion != null &&
        markerSyncedLocomotion.UsesUpperBodyBasicAttacks &&
        (activeAttackIndex == BasicAttackIndex ||
         activeAttackIndex ==
            MannyMarkerSyncedLocomotion.BasicAttackFollowUpIndex);
    public bool IsCurrentAttackMovementControllable =>
        IsActiveControllableMonkRush();
    public bool IsRoaring => isRoaring;
    public bool IsPerformingScriptedAction =>
        scriptedActionOwner != null;
    public bool IsExternalInputBlocked => externalInputBlocked;
    public bool IsInvulnerable => isRolling;
    public bool IsBasicAttackRollCancelWindowOpen =>
        isAttacking &&
        activeAttackIndex == 0 &&
        AttackNormalizedTime + 0.0001f >=
        Mathf.Clamp01(
            basicAttackRollCancelStartNormalized);
    public float BasicAttackRollCancelStartNormalized =>
        Mathf.Clamp01(
            basicAttackRollCancelStartNormalized);
    public int CurrentAttackIndex => activeAttackIndex;
    public EnemyHealth HoveredEnemy =>
        EnemyHoverTargetRuntime.IsTargetable(hoveredEnemy)
            ? hoveredEnemy
            : null;
    public EnemyHealth ActiveAttackTarget =>
        EnemyHoverTargetRuntime.IsTargetable(activeAttackTarget)
            ? activeAttackTarget
            : null;
    public float AttackNormalizedTime =>
        isAttacking && markerSyncedLocomotion != null
            ? markerSyncedLocomotion.AttackNormalizedTime
            : 0f;
    public float RoarNormalizedTime =>
        isRoaring && markerSyncedLocomotion != null
            ? markerSyncedLocomotion.RoarNormalizedTime
            : 0f;
    public Vector3 CurrentRollDirection => rollDirection;
    public Vector3 RequestedAttackRootMotionTotal =>
        requestedAttackRootMotionTotal;
    public Vector3 AppliedAttackRootMotionTotal =>
        appliedAttackRootMotionTotal;
    public bool AttackRootMotionHitSide =>
        attackRootMotionHitSide;
    public float RollNormalizedTime =>
        isRolling
            ? Mathf.Clamp01(
                rollElapsed /
                Mathf.Max(activeRollDuration, 0.01f))
            : 0f;
    public float RollDistance => Mathf.Max(0f, rollDistance);
    public bool SkillCooldownsDisabled => disableSkillCooldowns ||
        SceneManager.GetActiveScene().name == CooldownFreeSceneName;
    public float RollCooldownRemaining => SkillCooldownsDisabled
        ? 0f
        : rollCooldownRemaining;
    public float BaseQCooldown => SkillCooldownsDisabled
        ? 0f
        : Mathf.Max(0f, qCooldown);
    public float BaseECooldown => SkillCooldownsDisabled
        ? 0f
        : Mathf.Max(0f, eCooldown);
    public float QCooldownDuration => BaseQCooldown * skillCooldownMultiplier;
    public float ECooldownDuration => BaseECooldown * skillCooldownMultiplier;
    public float QCooldownRemaining => SkillCooldownsDisabled
        ? 0f
        : qCooldownRemaining;
    public float ECooldownRemaining => SkillCooldownsDisabled
        ? 0f
        : eCooldownRemaining;
    public float QCooldownNormalized => QCooldownDuration > 0f
        ? Mathf.Clamp01(qCooldownRemaining / QCooldownDuration)
        : 0f;
    public float ECooldownNormalized => ECooldownDuration > 0f
        ? Mathf.Clamp01(eCooldownRemaining / ECooldownDuration)
        : 0f;
    public bool IsQReady => SkillCooldownsDisabled ||
        qCooldownRemaining <= 0f;
    public bool IsEReady => SkillCooldownsDisabled ||
        eCooldownRemaining <= 0f;
    public float BaseMoveSpeed => Mathf.Max(0f, moveSpeed);
    public float BaseRunSpeed => Mathf.Max(0f, runSpeed);
    public float EffectiveMoveSpeed => BaseMoveSpeed * moveSpeedMultiplier;
    public float EffectiveRunSpeed => BaseRunSpeed * moveSpeedMultiplier;
    public float MoveSpeedMultiplier => moveSpeedMultiplier;
    public float DamageMultiplier =>
        damageMultiplier *
        (darkKnightQDamageAura != null
            ? darkKnightQDamageAura.ActiveOutgoingDamageMultiplier
            : 1f);
    public float AttackSpeedMultiplier => attackSpeedMultiplier;
    public float ActionDurationMultiplier =>
        1f / Mathf.Max(0.1f, attackSpeedMultiplier);
    public float ScaleActionDuration(float baseDuration) =>
        Mathf.Max(0f, baseDuration) * ActionDurationMultiplier;
    public float ScaleOutgoingDamage(float baseDamage) =>
        Mathf.Max(0f, baseDamage) * DamageMultiplier;
    public MannyMarkerSyncedLocomotion MarkerSyncedLocomotion =>
        markerSyncedLocomotion;
    public bool HasBufferedAction =>
        IsBufferedActionValid();
    public int RoarPerformedCount { get; private set; }
    public event Action RollStarted;
    public event Action<int> AttackStarted;
    public event Action RoarStarted;
    public event Action RoarPerformed;

    /// <summary>
    /// Lets a character-specific skill own the common player action slot
    /// without masquerading as one of the Warrior animation attacks.
    /// </summary>
    public bool TryBeginScriptedAction(MonoBehaviour owner)
    {
        if (owner == null ||
            scriptedActionOwner != null ||
            isRolling ||
            isAttacking ||
            isRoaring ||
            !IsGameplayInputAllowed())
        {
            return false;
        }

        scriptedActionOwner = owner;
        ClearBufferedActionInput();
        running = false;
        locomotionMoving = false;
        planarVelocity = Vector3.zero;
        actualPlanarVelocity = Vector3.zero;
        return true;
    }

    public bool OwnsScriptedAction(MonoBehaviour owner)
    {
        return owner != null && scriptedActionOwner == owner;
    }

    public void EndScriptedAction(MonoBehaviour owner)
    {
        if (owner == null || scriptedActionOwner != owner)
            return;

        scriptedActionOwner = null;
        running = false;
        locomotionMoving = false;
        planarVelocity = Vector3.zero;
        actualPlanarVelocity = Vector3.zero;
    }

    public void AddCameraShake(float strength, float duration)
    {
        strength = Mathf.Max(0f, strength);
        duration = Mathf.Max(0f, duration);
        if (strength <= 0f || duration <= 0f)
            return;

        cameraShakeStrength = Mathf.Max(cameraShakeStrength, strength);
        cameraShakeDuration = Mathf.Max(cameraShakeDuration, duration);
        cameraShakeRemaining = Mathf.Max(cameraShakeRemaining, duration);
        cameraShakeSeed = UnityEngine.Random.Range(0f, 1000f);
    }

    public void AssignCamera(Transform cameraTransform)
    {
        followCamera = cameraTransform;
    }

    public void AssignAnimator(Animator targetAnimator)
    {
        markerSyncedLocomotion?.CancelFullBodyAction();
        markerSyncedLocomotion?.ClearProceduralBodyInput();
        animator = targetAnimator;
        CacheMarkerSyncedLocomotion();
        markerSyncedLocomotion?.SetActionSpeedMultiplier(
            attackSpeedMultiplier);
        CacheCharacterCombat();
        markerSyncedLocomotion?.ClearProceduralBodyInput();
    }

    /// <summary>
    /// Death, stun, UI, and other hard state changes use this to prevent a
    /// previously pressed action from firing after control returns.
    /// </summary>
    public void ClearBufferedActionInput()
    {
        ClearBufferedAction();
#if UNITY_EDITOR
        editorRollRequested = false;
        editorRoarRequested = false;
        editorAttackRequested = -1;
#endif
    }

    /// <summary>
    /// Character selection and other modal screens use this independent lock
    /// when no GameFlowController state is present in the scene.
    /// </summary>
    public void SetExternalInputBlocked(bool blocked)
    {
        if (externalInputBlocked == blocked)
            return;

        externalInputBlocked = blocked;
        if (!blocked)
            return;

        scriptedActionOwner = null;
        ClearBufferedActionInput();
        EnemyHoverTargetRuntime.ClearTarget(hoveredEnemy);
        hoveredEnemy = null;
        planarVelocity = Vector3.zero;
        actualPlanarVelocity = Vector3.zero;
    }

#if UNITY_EDITOR
    public void SetEditorMovementOverride(Vector2? movement)
    {
        editorMovementOverride = movement;
    }

    public void SetEditorAimDirectionOverride(Vector3? worldDirection)
    {
        editorAimDirectionOverride = worldDirection;
    }

    public void SetEditorRunningOverride(bool? isRunning)
    {
        editorRunningOverride = isRunning;
    }

    public void RequestEditorRoll()
    {
        editorRollRequested = true;
    }

    public void RequestEditorRoar()
    {
        editorRoarRequested = true;
    }

    public void RequestEditorAttack(
        int attackIndex,
        EnemyController target = null)
    {
        editorAttackRequested = attackIndex;
        editorAttackTargetOverride = target != null ? target.Health : null;
    }
#endif

    void Awake()
    {
        characterController = GetComponent<CharacterController>();
        // At very high Editor frame rates the accelerated per-frame movement
        // can be shorter than CharacterController.minMoveDistance. Unity then
        // discards every step and the velocity feedback below resets movement
        // to zero forever. Zero is Unity's recommended value and keeps WASD
        // behavior frame-rate independent.
        characterController.minMoveDistance = 0f;
        gameFlow = FindFirstObjectByType<GameFlowController>();
        playerHealth = GetComponent<PlayerHealth>();

        if (followCamera == null && Camera.main != null)
            followCamera = Camera.main.transform;

        if (animator == null)
            animator = GetComponentInChildren<Animator>();

        aimDirection = transform.forward;
        lastMovementDirection = transform.forward;
        aimWorldPoint = transform.position + aimDirection * 10f;
        CacheMarkerSyncedLocomotion();
        CacheCharacterCombat();
        SnapCamera();
        lastWASDDirection = GetDefaultWASDDirection();
    }

    void OnEnable()
    {
        if (gameFlow == null)
            gameFlow = FindFirstObjectByType<GameFlowController>();
        if (gameFlow != null)
        {
            gameFlow.StateChanged += OnGameStateChanged;
            gameFlow.StageStarted += OnStageStarted;
        }

        if (playerHealth == null)
            playerHealth = GetComponent<PlayerHealth>();
        if (playerHealth != null)
            playerHealth.HealthChanged += OnPlayerHealthChanged;

        if (augmentStats == null)
            augmentStats = FindFirstObjectByType<PlayerAugmentStats>();
        if (augmentStats != null)
        {
            augmentStats.Changed += ApplyAugmentStats;
            ApplyAugmentStats();
        }
    }

    void OnDisable()
    {
        if (gameFlow != null)
        {
            gameFlow.StateChanged -= OnGameStateChanged;
            gameFlow.StageStarted -= OnStageStarted;
        }
        if (playerHealth != null)
            playerHealth.HealthChanged -= OnPlayerHealthChanged;
        if (augmentStats != null)
            augmentStats.Changed -= ApplyAugmentStats;

        markerSyncedLocomotion?.CancelFullBodyAction();
        monkTargetRush?.EndRush();
        markerSyncedLocomotion?.ClearProceduralBodyInput();
        isRolling = false;
        isAttacking = false;
        isRoaring = false;
        scriptedActionOwner = null;
        roarEffectPending = false;
        activeAttackIndex = -1;
        activeAttackTarget = null;
        ClearPendingMonkElementSkill();
        attackFacingCommitted = false;
        EnemyHoverTargetRuntime.ClearTarget(hoveredEnemy);
        hoveredEnemy = null;
        ClearBufferedActionInput();
        bufferedAttackRootMotionDelta = Vector3.zero;
        rollElapsed = 0f;
        activeRollDuration = 0f;
        activeRollDistanceScale = 1f;
        planarVelocity = Vector3.zero;
        actualPlanarVelocity = Vector3.zero;
    }

    void Update()
    {
        if (SkillCooldownsDisabled)
        {
            rollCooldownRemaining = 0f;
            qCooldownRemaining = 0f;
            eCooldownRemaining = 0f;
        }
        else
        {
            qCooldownRemaining = Mathf.Max(
                0f,
                qCooldownRemaining - Time.deltaTime);
            eCooldownRemaining = Mathf.Max(
                0f,
                eCooldownRemaining - Time.deltaTime);
        }

        bool gameplayInputAllowed = IsGameplayInputAllowed();
        smoothedDeltaTime = Mathf.Lerp(
            smoothedDeltaTime <= 0f
                ? Time.unscaledDeltaTime
                : smoothedDeltaTime,
            Time.unscaledDeltaTime,
            0.08f);

        UpdateAimDirection();
        UpdateHoveredEnemy(gameplayInputAllowed);
        UpdateSoftLockFacing();
        Vector3 sampledAttackRootMotionDelta =
            markerSyncedLocomotion != null
                ? markerSyncedLocomotion
                    .ConsumeAttackRootMotionDelta()
                : Vector3.zero;
        sampledAttackRootMotionDelta.y = 0f;
        bufferedAttackRootMotionDelta +=
            sampledAttackRootMotionDelta;
        // CharacterController discards motion shorter than minMoveDistance.
        // Accumulating tiny animation deltas keeps travel frame-rate neutral.
        float minimumRootMotionStep =
            characterController != null
                ? Mathf.Max(
                    0f,
                    characterController.minMoveDistance)
                : 0f;
        Vector3 attackRootMotionDelta = Vector3.zero;
        if (bufferedAttackRootMotionDelta.sqrMagnitude >=
            minimumRootMotionStep * minimumRootMotionStep)
        {
            attackRootMotionDelta =
                bufferedAttackRootMotionDelta;
            bufferedAttackRootMotionDelta = Vector3.zero;
        }

        Vector2 input =
            gameplayInputAllowed
                ? ReadMovementInput()
                : Vector2.zero;
        Vector3 desiredMoveDirection =
            GetCameraRelativeDirection(input);
        bool hasMoveInput =
            desiredMoveDirection.sqrMagnitude > 0.001f;
        if (!isRolling &&
            !DoesCurrentAttackLockMovement() &&
            !isRoaring &&
            hasMoveInput)
        {
            lastWASDDirection = desiredMoveDirection.normalized;
        }

        bool runRequested =
            gameplayInputAllowed && ReadRunningInput();
        runDirectionAllowed =
            IsRunDirectionAllowed(desiredMoveDirection);
        running =
            !isRolling &&
            !DoesCurrentAttackLockMovement() &&
            !IsActiveControllableMonkRush() &&
            !isRoaring &&
            hasMoveInput &&
            runRequested &&
            runDirectionAllowed;
        Vector3 movementFacing =
            aimDirection.sqrMagnitude > 0.0001f
                ? aimDirection
                : transform.forward;
        Vector3 distanceScaleDirection =
            hasMoveInput
                ? desiredMoveDirection
                : planarVelocity;
        float requestedMovementDirectionAngle =
            distanceScaleDirection.sqrMagnitude > 0.0001f
                ? Vector3.SignedAngle(
                    movementFacing,
                    distanceScaleDirection,
                    Vector3.up)
                : 0f;
        float locomotionDistanceScale =
            markerSyncedLocomotion != null
                ? markerSyncedLocomotion.GetWorldMovementDistanceScale(
                    requestedMovementDirectionAngle)
                : 1f;
        float targetSpeed =
            (running ? EffectiveRunSpeed : EffectiveMoveSpeed) *
            locomotionDistanceScale;
        Vector3 targetPlanarVelocity =
            desiredMoveDirection * targetSpeed;

        if (isRolling &&
            (markerSyncedLocomotion == null ||
             !markerSyncedLocomotion.IsRolling))
        {
            FinishRoll(Vector3.zero);
        }
        if (isAttacking &&
            (markerSyncedLocomotion == null ||
             !markerSyncedLocomotion.IsAttacking))
        {
            FinishAttack();
        }
        if (isRoaring &&
            (markerSyncedLocomotion == null ||
             !markerSyncedLocomotion.IsRoaring))
        {
            FinishRoar();
        }

        rollCooldownRemaining = Mathf.Max(
            0f,
            rollCooldownRemaining - Time.deltaTime);
        ExpireBufferedAction();

        if (gameplayInputAllowed)
        {
            bool skillInputLocked =
                markerSyncedLocomotion != null &&
                markerSyncedLocomotion.IsUpperBodySkillInputLocked;
            if (skillInputLocked &&
                bufferedActionType == BufferedActionType.Attack)
            {
                ClearBufferedAction();
            }

            if (ReadRoarPressed() && !skillInputLocked)
                TryPerformRoar();

            int requestedAttackIndex = ReadAttackPressed();
            if (requestedAttackIndex >= 0 && !skillInputLocked)
                BufferAttackInput(requestedAttackIndex);

            if (ReadRollPressed())
                BufferRollInput(desiredMoveDirection);

            TryConsumeBufferedAction();
        }
        else
        {
            ClearBufferedActionInput();
        }

        if (isRolling || DoesCurrentAttackLockMovement() || isRoaring)
            running = false;

        float rollDistanceThisFrame = 0f;
        if (isRolling)
        {
            float previousNormalizedTime = RollNormalizedTime;
            rollElapsed = Mathf.Min(
                rollElapsed + Time.deltaTime,
                activeRollDuration);
            float currentNormalizedTime = RollNormalizedTime;
            rollDistanceThisFrame =
                Mathf.Max(0f, rollDistance) *
                activeRollDistanceScale *
                (EvaluateRollTravel(currentNormalizedTime) -
                 EvaluateRollTravel(previousNormalizedTime));
            float rollInverseDeltaTime =
                Time.deltaTime > 0.00001f
                    ? 1f / Time.deltaTime
                    : 0f;
            planarVelocity =
                rollDirection *
                rollDistanceThisFrame *
                rollInverseDeltaTime;
            locomotionMoving = false;
        }
        else if (DoesCurrentAttackLockMovement() || isRoaring)
        {
            planarVelocity = Vector3.zero;
            locomotionMoving = false;
        }
        else
        {
            float velocityChangeRate =
                (hasMoveInput ? moveAcceleration : moveDeceleration) *
                locomotionDistanceScale;
            planarVelocity = Vector3.MoveTowards(
                planarVelocity,
                targetPlanarVelocity,
                Mathf.Max(0f, velocityChangeRate) * Time.deltaTime);
        }

        if (HasGroundContact)
        {
            if (verticalVelocity < 0f)
                verticalVelocity = -2f;
        }

        verticalVelocity += gravity * Time.deltaTime;

        Vector3 previousPosition = transform.position;
        bool hasActiveMonkRush =
            isAttacking &&
            activeAttackIndex == MonkTargetRushSkill.RushAttackIndex &&
            monkTargetRush != null &&
            monkTargetRush.IsRushing;
        Vector3 monkRushDisplacement = hasActiveMonkRush
            ? monkTargetRush.GetPlanarDisplacement(
                transform.position,
                AttackNormalizedTime)
            : Vector3.zero;
        if (hasActiveMonkRush)
        {
            attackRootMotionDelta = Vector3.zero;
            bufferedAttackRootMotionDelta = Vector3.zero;
        }
        Vector3 planarDisplacement =
            isRolling
                ? rollDirection * rollDistanceThisFrame
                : DoesCurrentAttackLockMovement() || isRoaring
                    ? Vector3.zero
                    : planarVelocity * Time.deltaTime;
        planarDisplacement += attackRootMotionDelta;
        planarDisplacement += monkRushDisplacement;
        CollisionFlags collisionFlags = characterController.Move(
            planarDisplacement +
            Vector3.up * verticalVelocity * Time.deltaTime);

        float inverseDeltaTime =
            Time.deltaTime > 0.00001f ? 1f / Time.deltaTime : 0f;
        Vector3 displacement = transform.position - previousPosition;
        if (monkRushDisplacement.sqrMagnitude > 0f)
        {
            monkTargetRush.ReportMovement(
                monkRushDisplacement,
                new Vector3(displacement.x, 0f, displacement.z),
                collisionFlags);
        }
        if (attackRootMotionDelta.sqrMagnitude > 0f)
        {
            Vector3 appliedPlanarDelta =
                new(displacement.x, 0f, displacement.z);
            requestedAttackRootMotionTotal +=
                attackRootMotionDelta;
            appliedAttackRootMotionTotal +=
                appliedPlanarDelta;
            attackRootMotionHitSide |=
                (collisionFlags & CollisionFlags.Sides) != 0;
        }
        actualPlanarVelocity =
            new Vector3(displacement.x, 0f, displacement.z) *
            inverseDeltaTime;

        // Keep CharacterController's side-collision recovery out of the next
        // frame's requested velocity. Feeding that correction back here can
        // turn a small wall overlap into a strong outward launch. The actual
        // velocity still drives locomotion and animation, while the controller
        // remains responsible for its built-in wall sliding.
        // The rush displacement is separate from the player's steering
        // velocity. Feeding the combined result back into planarVelocity
        // would make the automatic rush accelerate itself every frame.
        if ((collisionFlags & CollisionFlags.Sides) == 0 &&
            !hasActiveMonkRush)
            planarVelocity = actualPlanarVelocity;
        if (isRolling)
        {
            lastMovementDirection = rollDirection;
        }
        else if (!DoesCurrentAttackLockMovement() && !isRoaring)
        {
            UpdateLocomotionStateAndFacing(
                actualPlanarVelocity,
                desiredMoveDirection,
                hasMoveInput);
        }

        UpdateAnimation(
            isRolling
                ? targetPlanarVelocity
                : DoesCurrentAttackLockMovement() || isRoaring
                    ? Vector3.zero
                    : actualPlanarVelocity,
            isRolling
                ? hasMoveInput
                : !DoesCurrentAttackLockMovement() &&
                  !isRoaring &&
                  locomotionMoving,
            locomotionDistanceScale);
        TryTriggerMonkElementSkill();
        TryTriggerRoarEffect();

        bool actionFinished = false;
        if (isRolling && rollElapsed >= activeRollDuration)
        {
            FinishRoll(targetPlanarVelocity);
            actionFinished = true;
        }
        if (isAttacking &&
            markerSyncedLocomotion != null &&
            !markerSyncedLocomotion.IsAttacking)
        {
            FinishAttack();
            actionFinished = true;
        }
        if (isRoaring &&
            markerSyncedLocomotion != null &&
            !markerSyncedLocomotion.IsRoaring)
        {
            FinishRoar();
            actionFinished = true;
        }

        if (actionFinished && gameplayInputAllowed)
            TryConsumeBufferedAction();
    }

    bool TryStartRoll(Vector3 currentWASDDirection)
    {
        if (isAttacking ||
            isRoaring ||
            rollCooldownRemaining > 0f ||
            !HasGroundContact ||
            markerSyncedLocomotion == null)
        {
            return false;
        }

        if (!TryResolveRollDirection(
                currentWASDDirection,
                out Vector3 requestedDirection))
        {
            return false;
        }

        float localDirectionAngle =
            Vector3.SignedAngle(
                transform.forward,
                requestedDirection,
                Vector3.up);
        if (!markerSyncedLocomotion.TryPlayRoll(
                localDirectionAngle,
                out float duration))
        {
            return false;
        }

        BeginRoll(
            requestedDirection,
            localDirectionAngle,
            duration);
        return true;
    }

    bool TryCancelBasicAttackIntoRoll(
        Vector3 currentWASDDirection)
    {
        if (!IsBasicAttackRollCancelWindowOpen ||
            rollCooldownRemaining > 0f ||
            markerSyncedLocomotion == null ||
            !TryResolveRollDirection(
                currentWASDDirection,
                out Vector3 requestedDirection))
        {
            return false;
        }

        // Attacks can only begin while grounded. CharacterController's
        // grounded flag can flicker during authored planar root motion, so it
        // must not make this already-open cancel window disappear.
        float localDirectionAngle =
            Vector3.SignedAngle(
                transform.forward,
                requestedDirection,
                Vector3.up);
        if (!markerSyncedLocomotion.TryCancelAttackIntoRoll(
                localDirectionAngle,
                out float duration))
        {
            return false;
        }

        isAttacking = false;
        activeAttackIndex = -1;
        activeAttackTarget = null;
        attackFacingCommitted = false;
        bufferedAttackRootMotionDelta = Vector3.zero;
        BeginRoll(
            requestedDirection,
            localDirectionAngle,
            duration);
        return true;
    }

    bool TryResolveRollDirection(
        Vector3 currentWASDDirection,
        out Vector3 requestedDirection)
    {
        requestedDirection =
            currentWASDDirection.sqrMagnitude > 0.001f
                ? currentWASDDirection.normalized
                : lastWASDDirection;
        requestedDirection.y = 0f;
        if (requestedDirection.sqrMagnitude <= 0.0001f)
            return false;

        requestedDirection.Normalize();
        return true;
    }

    void BeginRoll(
        Vector3 requestedDirection,
        float localDirectionAngle,
        float duration)
    {
        rollDirection = requestedDirection;
        lastWASDDirection = requestedDirection;
        lastMovementDirection = requestedDirection;
        rollElapsed = 0f;
        activeRollDuration = Mathf.Max(duration, 0.01f);
        activeRollDistanceScale =
            IsBackwardRollDirection(localDirectionAngle)
                ? Mathf.Clamp(
                    backwardRollDistanceScale,
                    0f,
                    1f)
                : 1f;
        isRolling = true;
        locomotionMoving = false;
        running = false;
        planarVelocity = Vector3.zero;
        RollStarted?.Invoke();
    }

    void FinishRoll(Vector3 exitPlanarVelocity)
    {
        markerSyncedLocomotion?.CancelFullBodyAction();
        isRolling = false;
        rollElapsed = 0f;
        activeRollDuration = 0f;
        activeRollDistanceScale = 1f;
        rollCooldownRemaining = SkillCooldownsDisabled
            ? 0f
            : Mathf.Max(0f, rollCooldown);
        exitPlanarVelocity.y = 0f;
        planarVelocity = exitPlanarVelocity;
        actualPlanarVelocity = Vector3.zero;
    }

    bool TryStartAttack(
        int attackIndex,
        EnemyHealth requestedTarget,
        Vector3 requestedAimDirection,
        Vector3 requestedAimWorldPoint)
    {
        if (attackIndex == 2 && !IsEReady)
            return false;

        if (isRolling ||
            isAttacking ||
            isRoaring ||
            !HasGroundContact)
        {
            return false;
        }

        bool isMonkTargetRush =
            attackIndex == MonkTargetRushSkill.RushAttackIndex &&
            monkTargetRush != null &&
            monkTargetRush.isActiveAndEnabled;
        if (isMonkTargetRush &&
            !monkTargetRush.CanBeginRush(
                requestedTarget,
                transform.position,
                requestedAimDirection))
        {
            return false;
        }

        if (attackIndex == 1 &&
            sorceressChainLightning != null &&
            sorceressChainLightning.isActiveAndEnabled)
        {
            if (!sorceressChainLightning.TryCast(
                    gameObject,
                    requestedTarget,
                    requestedAimDirection,
                    requestedAimWorldPoint,
                    out Vector3 castDirection))
            {
                return false;
            }

            FaceDirection(castDirection);
            AttackStarted?.Invoke(attackIndex);
            return true;
        }

        if (attackIndex == 2 &&
            sorceressMeteor != null &&
            sorceressMeteor.isActiveAndEnabled)
        {
            if (!sorceressMeteor.TryCast(requestedAimWorldPoint))
                return false;

            eCooldownRemaining = ECooldownDuration;
            AttackStarted?.Invoke(attackIndex);
            return true;
        }

        bool isMonkElementSkill =
            attackIndex == ElementSkillAttackIndex &&
            monkIceSpike != null &&
            monkIceSpike.isActiveAndEnabled;

        bool isMonkBasicFollowUp =
            attackIndex ==
                MannyMarkerSyncedLocomotion.BasicAttackFollowUpIndex &&
            monkStaffCombat != null &&
            monkStaffCombat.isActiveAndEnabled;

        if (markerSyncedLocomotion == null ||
            (isMonkBasicFollowUp
                ? !markerSyncedLocomotion
                    .TryPlayBasicAttackFollowUp(out _)
                : !markerSyncedLocomotion.TryPlayAttack(
                    attackIndex,
                    out _)))
        {
            return false;
        }

        if (isMonkTargetRush &&
            !monkTargetRush.TryBeginRush(
                requestedTarget,
                transform.position,
                requestedAimDirection))
        {
            markerSyncedLocomotion.CancelFullBodyAction();
            return false;
        }

        activeAttackTarget =
            EnemyHoverTargetRuntime.IsTargetable(requestedTarget)
                ? requestedTarget
                : null;
        attackFacingCommitted = false;
        if (TryGetTargetDirection(
                activeAttackTarget,
                out Vector3 targetDirection,
                out _))
        {
            FaceDirection(targetDirection);
        }
        else
        {
            requestedAimDirection.y = 0f;
            if (requestedAimDirection.sqrMagnitude <= 0.0001f)
            {
                requestedAimDirection =
                    requestedAimWorldPoint - transform.position;
                requestedAimDirection.y = 0f;
            }
            FaceDirection(requestedAimDirection);
        }
        activeAttackIndex = attackIndex;
        requestedAttackRootMotionTotal = Vector3.zero;
        appliedAttackRootMotionTotal = Vector3.zero;
        bufferedAttackRootMotionDelta = Vector3.zero;
        attackRootMotionHitSide = false;
        isAttacking = true;
        if (isMonkElementSkill)
        {
            monkElementSkillReleasePending = true;
            pendingMonkElementSkillTarget = requestedTarget;
            pendingMonkElementSkillAimDirection = requestedAimDirection;
            pendingMonkElementSkillAimWorldPoint = requestedAimWorldPoint;
        }
        if (!IsUpperBodyBasicAttackActive)
        {
            locomotionMoving = false;
            running = false;
            planarVelocity = Vector3.zero;
            actualPlanarVelocity = Vector3.zero;
        }
        AttackStarted?.Invoke(attackIndex);
        if (attackIndex == 2)
        {
            eCooldownRemaining = ECooldownDuration;
        }
        return true;
    }

    void TryTriggerMonkElementSkill()
    {
        if (!monkElementSkillReleasePending ||
            !isAttacking ||
            activeAttackIndex != ElementSkillAttackIndex ||
            markerSyncedLocomotion == null ||
            monkIceSpike == null)
        {
            return;
        }

        AnimationClip[] attackClips = markerSyncedLocomotion.AttackClips;
        AnimationClip skillClip =
            attackClips != null &&
            ElementSkillAttackIndex < attackClips.Length
                ? attackClips[ElementSkillAttackIndex]
                : null;
        if (skillClip == null)
        {
            ClearPendingMonkElementSkill();
            return;
        }

        float releaseSourceTime =
            MonkIceSpikeSkill.ReleaseFrame /
            Mathf.Max(skillClip.frameRate, 1f);
        if (markerSyncedLocomotion.CurrentAttackSourceTime + 0.0001f <
            releaseSourceTime)
        {
            return;
        }

        EnemyHealth requestedTarget = pendingMonkElementSkillTarget;
        Vector3 requestedAimDirection =
            pendingMonkElementSkillAimDirection;
        Vector3 requestedAimWorldPoint =
            pendingMonkElementSkillAimWorldPoint;
        ClearPendingMonkElementSkill();

        Vector3 castDirection;
        bool effectStarted = monkIceSpike.CurrentElement switch
        {
            MonkElement.None => monkIceSpike.TryCastNoneElementSmoke(
                    requestedTarget,
                    requestedAimDirection,
                    requestedAimWorldPoint,
                    out castDirection),
            MonkElement.Lightning => monkIceSpike.TryCastLightningElement(
                    requestedTarget,
                    requestedAimDirection,
                    requestedAimWorldPoint,
                    out castDirection),
            _ => monkIceSpike.TryCast(
                    gameObject,
                    requestedTarget,
                    requestedAimDirection,
                    requestedAimWorldPoint,
                    out castDirection),
        };
        if (effectStarted)
        {
            FaceDirection(castDirection);
        }
    }

    void ClearPendingMonkElementSkill()
    {
        monkElementSkillReleasePending = false;
        pendingMonkElementSkillTarget = null;
        pendingMonkElementSkillAimDirection = Vector3.zero;
        pendingMonkElementSkillAimWorldPoint = Vector3.zero;
    }

    bool TryPerformRoar()
    {
        if (!IsQReady ||
            isRolling ||
            isAttacking ||
            isRoaring ||
            !HasGroundContact)
        {
            return false;
        }

        if (monkTempleBell != null &&
            monkTempleBell.isActiveAndEnabled)
        {
            if (markerSyncedLocomotion == null)
                return false;

            FaceAttackDirection();
            if (!monkTempleBell.TryBeginCast(
                    markerSyncedLocomotion,
                    transform.forward,
                    out _))
            {
                return false;
            }

            isRoaring = true;
            locomotionMoving = false;
            running = false;
            planarVelocity = Vector3.zero;
            actualPlanarVelocity = Vector3.zero;
            bufferedAttackRootMotionDelta = Vector3.zero;
            roarEffectPending = false;
            RoarStarted?.Invoke();
            qCooldownRemaining = QCooldownDuration;
            return true;
        }

        if (markerSyncedLocomotion == null)
            return false;

        bool animationStarted =
            sorceressIceNova != null &&
            sorceressIceNova.isActiveAndEnabled &&
            sorceressIceNova.HasValidCastAnimation
                ? sorceressIceNova.TryPlayCastAnimation(
                    markerSyncedLocomotion,
                    out _)
                : markerSyncedLocomotion.TryPlayRoar(out _);
        if (!animationStarted)
            return false;

        FaceAttackDirection();
        isRoaring = true;
        locomotionMoving = false;
        running = false;
        planarVelocity = Vector3.zero;
        actualPlanarVelocity = Vector3.zero;
        bufferedAttackRootMotionDelta = Vector3.zero;
        roarEffectPending = true;
        RoarStarted?.Invoke();
        qCooldownRemaining = QCooldownDuration;
        return true;
    }

    void TryTriggerRoarEffect()
    {
        if (!isRoaring ||
            !roarEffectPending ||
            markerSyncedLocomotion == null)
        {
            return;
        }

        float effectNormalizedTime =
            sorceressIceNova != null &&
            sorceressIceNova.isActiveAndEnabled &&
            sorceressIceNova.HasValidCastAnimation
                ? sorceressIceNova.CastEffectNormalizedTime
                : Mathf.Clamp01(
                    Mathf.Max(0, roarEffectFrame) /
                    (float)markerSyncedLocomotion
                        .RoarPlaybackEndFrame);
        if (markerSyncedLocomotion.RoarNormalizedTime + 0.0001f <
            effectNormalizedTime)
        {
            return;
        }

        roarEffectPending = false;
        RoarPerformedCount++;
        RoarPerformed?.Invoke();
    }

    void BufferAttackInput(int attackIndex)
    {
        EnemyHealth requestedTarget = hoveredEnemy;
#if UNITY_EDITOR
        if (editorAttackTargetOverride != null)
        {
            requestedTarget = editorAttackTargetOverride;
            editorAttackTargetOverride = null;
        }
#endif

        if (attackIndex == BasicAttackIndex &&
            monkStaffCombat != null &&
            monkStaffCombat.isActiveAndEnabled &&
            markerSyncedLocomotion != null &&
            markerSyncedLocomotion.HasValidBasicAttackFollowUpClip &&
            isAttacking)
        {
            if (activeAttackIndex ==
                MannyMarkerSyncedLocomotion.BasicAttackFollowUpIndex)
            {
                // The Monk combo deliberately ends after two hits. A fresh
                // click after the follow-up finishes starts hit one again.
                return;
            }

            if (activeAttackIndex == BasicAttackIndex)
            {
                float remainingDuration = Mathf.Max(
                    0f,
                    markerSyncedLocomotion.CurrentAttackDuration *
                    (1f - markerSyncedLocomotion.AttackNormalizedTime));
                TryBufferAction(
                    BufferedActionType.Attack,
                    MannyMarkerSyncedLocomotion
                        .BasicAttackFollowUpIndex,
                    Vector3.zero,
                    requestedTarget,
                    aimDirection,
                    aimWorldPoint,
                    Mathf.Max(
                        attackInputBufferDuration,
                        remainingDuration + 0.15f));
                return;
            }
        }

        TryBufferAction(
            BufferedActionType.Attack,
            attackIndex,
            Vector3.zero,
            requestedTarget,
            aimDirection,
            aimWorldPoint,
            attackInputBufferDuration);
    }

    void BufferRollInput(Vector3 currentWASDDirection)
    {
        if (!TryResolveRollDirection(
                currentWASDDirection,
                out Vector3 requestedDirection))
        {
            return;
        }

        TryBufferAction(
            BufferedActionType.Roll,
            -1,
            requestedDirection,
            null,
            Vector3.zero,
            Vector3.zero,
            rollInputBufferDuration);
    }

    bool TryBufferAction(
        BufferedActionType actionType,
        int attackIndex,
        Vector3 rollInputDirection,
        EnemyHealth attackTarget,
        Vector3 attackAimDirection,
        Vector3 attackAimWorldPoint,
        float duration)
    {
        ExpireBufferedAction();
        int incomingPriority =
            GetBufferedActionPriority(actionType, attackIndex);
        int currentPriority =
            GetBufferedActionPriority(
                bufferedActionType,
                bufferedAttackIndex);
        if (IsBufferedActionValid() &&
            incomingPriority < currentPriority)
        {
            return false;
        }

        bufferedActionType = actionType;
        bufferedAttackIndex = attackIndex;
        bufferedRollDirection = rollInputDirection;
        bufferedAttackTarget =
            actionType == BufferedActionType.Attack &&
            EnemyHoverTargetRuntime.IsTargetable(attackTarget)
                ? attackTarget
                : null;
        bufferedAttackAimDirection =
            actionType == BufferedActionType.Attack
                ? attackAimDirection
                : Vector3.zero;
        bufferedAttackAimWorldPoint =
            actionType == BufferedActionType.Attack
                ? attackAimWorldPoint
                : Vector3.zero;
        bufferedActionExpiresAtUnscaled =
            Time.unscaledTime + Mathf.Max(0.01f, duration);
        return true;
    }

    bool TryConsumeBufferedAction()
    {
        ExpireBufferedAction();
        if (!IsBufferedActionValid() ||
            !IsGameplayInputAllowed())
        {
            return false;
        }

        bool consumed = false;
        switch (bufferedActionType)
        {
            case BufferedActionType.Roll:
                if (isAttacking)
                {
                    consumed =
                        TryCancelBasicAttackIntoRoll(
                            bufferedRollDirection);
                }
                else if (!isRolling && !isRoaring)
                {
                    consumed =
                        TryStartRoll(
                            bufferedRollDirection);
                }
                break;

            case BufferedActionType.Attack:
                if (!isRolling && !isAttacking && !isRoaring)
                {
                    consumed = TryStartAttack(
                        bufferedAttackIndex,
                        bufferedAttackTarget,
                        bufferedAttackAimDirection,
                        bufferedAttackAimWorldPoint);
                }
                break;
        }

        if (consumed)
            ClearBufferedAction();
        return consumed;
    }

    bool IsBufferedActionValid()
    {
        return
            bufferedActionType != BufferedActionType.None &&
            Time.unscaledTime <=
            bufferedActionExpiresAtUnscaled + 0.0001f;
    }

    void ExpireBufferedAction()
    {
        if (bufferedActionType != BufferedActionType.None &&
            !IsBufferedActionValid())
        {
            ClearBufferedAction();
        }
    }

    void ClearBufferedAction()
    {
        bufferedActionType = BufferedActionType.None;
        bufferedAttackIndex = -1;
        bufferedRollDirection = Vector3.zero;
        bufferedAttackTarget = null;
        bufferedAttackAimDirection = Vector3.zero;
        bufferedAttackAimWorldPoint = Vector3.zero;
        bufferedActionExpiresAtUnscaled = 0f;
    }

    static int GetBufferedActionPriority(
        BufferedActionType actionType,
        int attackIndex)
    {
        return actionType switch
        {
            BufferedActionType.Roll => 3,
            BufferedActionType.Attack when attackIndex > 0 => 2,
            BufferedActionType.Attack => 1,
            _ => 0,
        };
    }

    void FinishAttack()
    {
        bool keptLowerBodyLocomotion =
            IsUpperBodyBasicAttackActive ||
            IsActiveControllableMonkRush();
        monkTargetRush?.EndRush();
        markerSyncedLocomotion?.CancelFullBodyAction();
        isAttacking = false;
        activeAttackIndex = -1;
        activeAttackTarget = null;
        ClearPendingMonkElementSkill();
        attackFacingCommitted = false;
        if (!keptLowerBodyLocomotion)
        {
            locomotionMoving = false;
            running = false;
            planarVelocity = Vector3.zero;
            actualPlanarVelocity = Vector3.zero;
        }
        bufferedAttackRootMotionDelta = Vector3.zero;
    }

    bool DoesCurrentAttackLockMovement()
    {
        return
            isAttacking &&
            !IsUpperBodyBasicAttackActive &&
            !IsActiveControllableMonkRush();
    }

    bool IsActiveControllableMonkRush()
    {
        return
            isAttacking &&
            activeAttackIndex == MonkTargetRushSkill.RushAttackIndex &&
            monkTargetRush != null &&
            monkTargetRush.IsRushing;
    }

    void FinishRoar()
    {
        markerSyncedLocomotion?.CancelFullBodyAction();
        isRoaring = false;
        roarEffectPending = false;
        locomotionMoving = false;
        running = false;
        planarVelocity = Vector3.zero;
        actualPlanarVelocity = Vector3.zero;
        bufferedAttackRootMotionDelta = Vector3.zero;
    }

    bool IsGameplayInputAllowed()
    {
        return
            !externalInputBlocked &&
            !IsPerformingScriptedAction &&
            (gameFlow == null ||
             gameFlow.State == GameState.Battle) &&
            (playerHealth == null || !playerHealth.IsDead);
    }

    void OnGameStateChanged(GameState state)
    {
        if (state != GameState.Battle)
        {
            scriptedActionOwner = null;
            ClearBufferedActionInput();
        }
    }

    void OnStageStarted(int _)
    {
        qCooldownRemaining = 0f;
        eCooldownRemaining = 0f;
    }

    void ApplyAugmentStats()
    {
        float previousCooldownMultiplier = skillCooldownMultiplier;
        moveSpeedMultiplier = augmentStats != null
            ? augmentStats.MoveSpeedMultiplier
            : 1f;
        damageMultiplier = augmentStats != null
            ? augmentStats.DamageMultiplier
            : 1f;
        attackSpeedMultiplier = augmentStats != null
            ? augmentStats.AttackSpeedMultiplier
            : 1f;
        skillCooldownMultiplier = augmentStats != null
            ? augmentStats.SkillCooldownMultiplier
            : 1f;

        if (previousCooldownMultiplier > 0f &&
            !Mathf.Approximately(
                previousCooldownMultiplier,
                skillCooldownMultiplier))
        {
            float ratio =
                skillCooldownMultiplier / previousCooldownMultiplier;
            qCooldownRemaining *= ratio;
            eCooldownRemaining *= ratio;
        }

        markerSyncedLocomotion?.SetActionSpeedMultiplier(
            attackSpeedMultiplier);
    }

    void OnPlayerHealthChanged(float current, float _)
    {
        if (current <= 0f)
        {
            scriptedActionOwner = null;
            ClearBufferedActionInput();
        }
    }

    void FaceAttackDirection()
    {
        FaceDirection(aimDirection);
    }

    void FaceDirection(Vector3 direction)
    {
        if (playerHealth != null && playerHealth.IsDead)
            return;

        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.0001f)
            return;

        direction.Normalize();
        transform.rotation = Quaternion.LookRotation(
            direction,
            Vector3.up);
        lastMovementDirection = direction;
    }

    void UpdateLocomotionStateAndFacing(
        Vector3 worldPlanarVelocity,
        Vector3 desiredMoveDirection,
        bool hasMoveInput)
    {
        float speed = worldPlanarVelocity.magnitude;
        if (locomotionMoving)
        {
            if (!hasMoveInput && speed <= movingExitSpeed)
                locomotionMoving = false;
        }
        else if (hasMoveInput || speed >= movingEnterSpeed)
        {
            locomotionMoving = true;
        }

        Vector3 movementHeading =
            speed > movingExitSpeed
                ? worldPlanarVelocity / speed
                : desiredMoveDirection;
        movementHeading.y = 0f;
        if (movementHeading.sqrMagnitude > 0.0001f)
        {
            lastMovementDirection = movementHeading.normalized;
        }

        // FMC's ABP_FMC_Base keeps world velocity and facing independent:
        // facing follows aim, while the Direction x Speed BlendSpace receives
        // velocity expressed in that facing space.
        RotateRootToward(aimDirection, aimFacingTurnSpeed);
    }

    void RotateRootToward(
        Vector3 worldDirection,
        float degreesPerSecond)
    {
        if (playerHealth != null && playerHealth.IsDead)
            return;

        worldDirection.y = 0f;
        if (worldDirection.sqrMagnitude <= 0.0001f)
            return;

        Quaternion targetRotation = Quaternion.LookRotation(
            worldDirection.normalized,
            Vector3.up);
        transform.rotation = Quaternion.RotateTowards(
            transform.rotation,
            targetRotation,
            Mathf.Max(0f, degreesPerSecond) * Time.deltaTime);
    }

    void UpdateAnimation(
        Vector3 worldPlanarVelocity,
        bool animationShouldMove,
        float locomotionDistanceScale)
    {
        if (animator == null)
            return;

        float currentSpeed = worldPlanarVelocity.magnitude;
        Vector2 targetLocalMove = Vector2.zero;
        float targetDirection = 0f;
        if (currentSpeed > 0.001f)
        {
            Vector3 movementDirection =
                worldPlanarVelocity / currentSpeed;
            targetLocalMove = new Vector2(
                Vector3.Dot(movementDirection, transform.right),
                Vector3.Dot(movementDirection, transform.forward));
            targetDirection = Vector3.SignedAngle(
                transform.forward,
                movementDirection,
                Vector3.up);
        }

        float animationSpeed =
            currentSpeed /
            Mathf.Max(locomotionDistanceScale, 0.01f);
        float blendMagnitude =
            Mathf.Clamp01(
                animationSpeed /
                Mathf.Max(EffectiveRunSpeed, 0.001f));
        targetLocalMove =
            Vector2.ClampMagnitude(
                targetLocalMove,
                1f) * blendMagnitude;

        localMoveInput = targetLocalMove;
        currentLocomotionDirectionAngle = targetDirection;
        currentGroundSpeed = Mathf.Clamp(
            animationSpeed * 100f,
            0f,
            Mathf.Max(EffectiveRunSpeed * 100f, 1f));
        animator.SetFloat(
            DirectionParameter,
            currentLocomotionDirectionAngle);
        animator.SetFloat(
            GroundSpeedParameter,
            currentGroundSpeed);
        animator.SetBool(
            ShouldMoveParameter,
            animationShouldMove);
        if (markerSyncedLocomotion != null)
        {
            markerSyncedLocomotion.SetLocomotion(
                currentLocomotionDirectionAngle,
                currentGroundSpeed,
                animationShouldMove,
                Time.deltaTime);
            markerSyncedLocomotion.UpdateFullBodyAction(
                Time.deltaTime);
        }

        float targetAimWeight = locomotionMoving ? 1f : 0f;
        currentUpperBodyAimWeight = Mathf.MoveTowards(
            currentUpperBodyAimWeight,
            targetAimWeight,
            Mathf.Max(0f, upperBodyAimBlendSpeed) * Time.deltaTime);
        float targetAimYaw =
            locomotionMoving ? GetAimYaw() : 0f;
        smoothedUpperBodyAimYaw = Mathf.SmoothDampAngle(
            smoothedUpperBodyAimYaw,
            targetAimYaw,
            ref upperBodyAimYawVelocity,
            Mathf.Max(aimDampTime, 0.0001f),
            Mathf.Infinity,
            Time.deltaTime);
        animator.SetFloat(
            AimYawParameter,
            smoothedUpperBodyAimYaw);
        markerSyncedLocomotion?.SetUpperBodyAim(
            smoothedUpperBodyAimYaw,
            currentUpperBodyAimWeight);
    }

    void LateUpdate()
    {
        if (followCamera != null)
        {
            Vector3 targetFocusPoint =
                transform.position + Vector3.up * 0.8f;
            smoothedCameraFocusPoint = Vector3.SmoothDamp(
                smoothedCameraFocusPoint,
                targetFocusPoint,
                ref cameraVelocity,
                cameraSmoothTime);
            followCamera.position =
                smoothedCameraFocusPoint +
                cameraOffset +
                GetCameraFramingShift() +
                EvaluateCameraShakeOffset();
            followCamera.rotation = GetFixedCameraRotation();

#if UNITY_EDITOR
            // 에디터에서만 시야각을 매 프레임 다시 댄다. 빌드에서는 SnapCamera 가 한 번
            // 넣는 것으로 충분하지만, 쿼터뷰 각도를 정하는 동안에는 play mode 에서
            // cameraOffset 을 끌면 위치·각도는 바로 따라오는데 FOV 만 안 따라와서
            // 원근의 세기를 눈으로 비교할 수가 없다. 그 한 가지를 없애는 것이다.
            Camera editorCamera = followCamera.GetComponent<Camera>();
            if (editorCamera != null &&
                !Mathf.Approximately(editorCamera.fieldOfView, cameraFieldOfView))
            {
                editorCamera.fieldOfView = cameraFieldOfView;
            }
#endif
        }

    }

    Vector3 EvaluateCameraShakeOffset()
    {
        if (cameraShakeRemaining <= 0f ||
            cameraShakeStrength <= 0f ||
            cameraShakeDuration <= 0f)
        {
            cameraShakeRemaining = 0f;
            return Vector3.zero;
        }

        cameraShakeRemaining = Mathf.Max(
            0f,
            cameraShakeRemaining - Time.unscaledDeltaTime);
        float envelope = Mathf.Clamp01(
            cameraShakeRemaining /
            Mathf.Max(cameraShakeDuration, 0.0001f));
        envelope *= envelope;
        float sampleTime = Time.unscaledTime * 34f + cameraShakeSeed;
        float horizontal =
            Mathf.PerlinNoise(sampleTime, 0.17f) * 2f - 1f;
        float vertical =
            Mathf.PerlinNoise(0.73f, sampleTime) * 2f - 1f;
        return
            (followCamera.right * horizontal +
             followCamera.up * vertical) *
            cameraShakeStrength *
            envelope;
    }

    Vector2 ReadMovementInput()
    {
#if UNITY_EDITOR
        if (editorMovementOverride.HasValue)
        {
            return Vector2.ClampMagnitude(
                editorMovementOverride.Value,
                1f);
        }
#endif

        Keyboard keyboard = Keyboard.current;
        if (keyboard == null)
            return Vector2.zero;

        float horizontal = 0f;
        float vertical = 0f;

        if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed)
            horizontal -= 1f;
        if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed)
            horizontal += 1f;
        if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed)
            vertical -= 1f;
        if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed)
            vertical += 1f;

        return Vector2.ClampMagnitude(
            new Vector2(horizontal, vertical),
            1f);
    }

    bool ReadRunningInput()
    {
#if UNITY_EDITOR
        if (editorRunningOverride.HasValue)
            return editorRunningOverride.Value;
#endif

        return
            Keyboard.current?.leftShiftKey.isPressed == true ||
            Keyboard.current?.rightShiftKey.isPressed == true;
    }

    bool IsRunDirectionAllowed(Vector3 worldMoveDirection)
    {
        worldMoveDirection.y = 0f;
        if (worldMoveDirection.sqrMagnitude <= 0.0001f)
            return false;

        float localDirectionAngle =
            Vector3.SignedAngle(
                transform.forward,
                worldMoveDirection.normalized,
                Vector3.up);
        return IsRunDirectionAllowed(localDirectionAngle);
    }

    public static bool IsRunDirectionAllowed(float localDirectionAngle)
    {
        return MannyMarkerSyncedLocomotion.IsRunDirectionSupported(
            localDirectionAngle);
    }

    int ReadAttackPressed()
    {
#if UNITY_EDITOR
        if (editorAttackRequested >= 0)
        {
            int requestedAttack = editorAttackRequested;
            editorAttackRequested = -1;
            return requestedAttack;
        }
#endif

        if (Keyboard.current?.eKey.wasPressedThisFrame == true)
            return 2;
        if (Mouse.current?.rightButton.wasPressedThisFrame == true)
            return 1;
        if (Mouse.current?.leftButton.wasPressedThisFrame == true)
            return 0;

        return -1;
    }

    bool ReadRoarPressed()
    {
#if UNITY_EDITOR
        if (editorRoarRequested)
        {
            editorRoarRequested = false;
            return true;
        }
#endif

        return
            Keyboard.current?.qKey.wasPressedThisFrame == true;
    }

    bool ReadRollPressed()
    {
#if UNITY_EDITOR
        if (editorRollRequested)
        {
            editorRollRequested = false;
            return true;
        }
#endif

        return
            Keyboard.current?.spaceKey.wasPressedThisFrame == true;
    }

    Vector3 GetCameraRelativeDirection(Vector2 input)
    {
        if (input.sqrMagnitude <= 0f)
            return Vector3.zero;

        Vector3 forward =
            followCamera != null
                ? followCamera.forward
                : Vector3.forward;
        Vector3 right =
            followCamera != null
                ? followCamera.right
                : Vector3.right;
        forward.y = 0f;
        right.y = 0f;
        forward.Normalize();
        right.Normalize();

        Vector3 direction =
            forward * input.y + right * input.x;
        return direction.sqrMagnitude > 0f
            ? direction.normalized * Mathf.Clamp01(input.magnitude)
            : Vector3.zero;
    }

    Vector3 GetDefaultWASDDirection()
    {
        Vector3 direction =
            followCamera != null
                ? followCamera.forward
                : Vector3.forward;
        direction.y = 0f;
        return direction.sqrMagnitude > 0.0001f
            ? direction.normalized
            : Vector3.forward;
    }

    static float EvaluateRollTravel(float normalizedTime)
    {
        float time = Mathf.Clamp01(normalizedTime);
        return time * time * (3f - 2f * time);
    }

    static bool IsBackwardRollDirection(float localDirectionAngle)
    {
        // BL/B/BR use the original full-length animation, but cover a shorter
        // gameplay distance over that same duration.
        return Mathf.Abs(
            Mathf.DeltaAngle(0f, localDirectionAngle)) > 112.5f;
    }

    void UpdateAimDirection()
    {
#if UNITY_EDITOR
        if (editorAimDirectionOverride.HasValue)
        {
            Vector3 overrideDirection =
                editorAimDirectionOverride.Value;
            overrideDirection.y = 0f;
            if (overrideDirection.sqrMagnitude > 0.0001f)
            {
                aimDirection = overrideDirection.normalized;
                aimWorldPoint =
                    transform.position + aimDirection * 10f;
            }
            return;
        }
#endif

        if (TryGetMouseAim(
                out Vector3 direction,
                out Vector3 worldPoint))
        {
            aimDirection = direction;
            aimWorldPoint = worldPoint;
        }
    }

    void UpdateHoveredEnemy(bool gameplayInputAllowed)
    {
        EnemyHealth nextTarget = null;
        if (gameplayInputAllowed)
            TryFindHoveredEnemy(out nextTarget);

        if (hoveredEnemy == nextTarget)
            return;

        hoveredEnemy = nextTarget;
        EnemyHoverTargetRuntime.SetTarget(hoveredEnemy);
    }

    bool TryFindHoveredEnemy(out EnemyHealth enemy)
    {
        enemy = null;

#if UNITY_EDITOR
        // Play-mode validators drive aim explicitly. The real mouse must not
        // make those deterministic tests acquire an unrelated target.
        if (editorAimDirectionOverride.HasValue)
            return false;
#endif

        if (followCamera == null ||
            Mouse.current == null ||
            EventSystem.current != null &&
            EventSystem.current.IsPointerOverGameObject())
        {
            return false;
        }

        Camera camera = followCamera.GetComponent<Camera>();
        if (camera == null)
            return false;

        Vector2 mousePosition =
            Mouse.current.position.ReadValue();
        if (!camera.pixelRect.Contains(mousePosition))
            return false;

        Ray ray = camera.ScreenPointToRay(mousePosition);
        int hitCount = Physics.RaycastNonAlloc(
            ray,
            hoverRaycastHits,
            Mathf.Max(1f, enemyHoverMaxDistance),
            hoverOcclusionLayers,
            QueryTriggerInteraction.Ignore);
        float nearestDistance = float.MaxValue;
        Collider nearestCollider = null;
        for (int index = 0; index < hitCount; index++)
        {
            RaycastHit hit = hoverRaycastHits[index];
            Collider candidate = hit.collider;
            hoverRaycastHits[index] = default;
            if (candidate == null ||
                candidate.transform.IsChildOf(transform) ||
                hit.distance >= nearestDistance)
            {
                continue;
            }

            nearestDistance = hit.distance;
            nearestCollider = candidate;
        }

        if (nearestCollider == null)
            return false;

        EnemyHealth candidateEnemy =
            nearestCollider.GetComponentInParent<EnemyHealth>();
        if (!EnemyHoverTargetRuntime.IsTargetable(candidateEnemy) ||
            (enemyTargetLayers.value &
             (1 << candidateEnemy.gameObject.layer)) == 0)
        {
            return false;
        }

        enemy = candidateEnemy;
        return true;
    }

    void UpdateSoftLockFacing()
    {
        if (!isAttacking ||
            attackFacingCommitted ||
            activeAttackTarget == null)
        {
            return;
        }

        if (!EnemyHoverTargetRuntime.IsTargetable(activeAttackTarget))
        {
            activeAttackTarget = null;
            attackFacingCommitted = true;
            return;
        }

        if (AttackNormalizedTime + 0.0001f >=
            GetSoftLockCommitNormalized(activeAttackIndex))
        {
            attackFacingCommitted = true;
            return;
        }

        if (!TryGetTargetDirection(
                activeAttackTarget,
                out Vector3 direction,
                out _))
        {
            activeAttackTarget = null;
            attackFacingCommitted = true;
            return;
        }

        RotateRootToward(direction, softLockTurnSpeed);
        lastMovementDirection = transform.forward;
    }

    float GetSoftLockCommitNormalized(int attackIndex)
    {
        float commitTime = attackIndex switch
        {
            0 => softLockCommitNormalized.x,
            1 => softLockCommitNormalized.y,
            2 => softLockCommitNormalized.z,
            _ => softLockCommitNormalized.x,
        };
        return Mathf.Clamp01(commitTime);
    }

    bool TryGetTargetDirection(
        EnemyHealth enemy,
        out Vector3 direction,
        out Vector3 targetPoint)
    {
        direction = Vector3.zero;
        targetPoint = Vector3.zero;
        if (!EnemyHoverTargetRuntime.IsTargetable(enemy))
            return false;

        Collider targetCollider = enemy.GetComponent<Collider>();
        targetPoint =
            targetCollider != null
                ? targetCollider.bounds.center
                : enemy.transform.position;
        direction = targetPoint - transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.0001f)
            return false;

        direction.Normalize();
        return true;
    }

    bool TryGetMouseAim(
        out Vector3 direction,
        out Vector3 worldPoint)
    {
        direction = Vector3.zero;
        worldPoint = Vector3.zero;

        if (followCamera == null || Mouse.current == null)
            return false;

        Camera camera = followCamera.GetComponent<Camera>();
        if (camera == null)
            return false;

        Ray ray = camera.ScreenPointToRay(
            Mouse.current.position.ReadValue());
        Plane groundPlane =
            new(Vector3.up, transform.position);
        if (!groundPlane.Raycast(ray, out float distance))
            return false;

        worldPoint = ray.GetPoint(distance);
        direction = worldPoint - transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.0001f)
            return false;

        direction.Normalize();
        return true;
    }

    float GetAimYaw()
    {
        if (aimDirection.sqrMagnitude <= 0.0001f)
            return 0f;

        return Mathf.Clamp(
            Vector3.SignedAngle(
                transform.forward,
                aimDirection,
                Vector3.up),
            -maxUpperBodyAimYaw,
            maxUpperBodyAimYaw);
    }

    void CacheMarkerSyncedLocomotion()
    {
        markerSyncedLocomotion =
            animator != null
                ? animator.GetComponent<MannyMarkerSyncedLocomotion>()
                : null;
    }

    void CacheCharacterCombat()
    {
        darkKnightQDamageAura =
            animator != null
                ? animator.GetComponentInParent<
                    DarkKnightRightClickRedLightningVfx>()
                : null;
        sorceressChainLightning =
            animator != null
                ? animator.GetComponentInParent<
                    SorceressChainLightningCombat>()
                : null;
        sorceressIceNova =
            animator != null
                ? animator.GetComponentInParent<SorceressIceNovaSkill>()
                : null;
        monkStaffCombat =
            animator != null
                ? animator.GetComponentInParent<MonkStaffCombat>()
                : null;
        monkTargetRush =
            animator != null
                ? animator.GetComponentInParent<MonkTargetRushSkill>()
                : null;
        monkIceSpike =
            animator != null
                ? animator.GetComponentInParent<MonkIceSpikeSkill>()
                : null;
        monkTempleBell =
            animator != null
                ? animator.GetComponentInParent<MonkTempleBellSkill>()
                : null;
        sorceressMeteor =
            animator != null
                ? animator.GetComponentInParent<SorceressMeteorSkill>()
                : null;
    }

    void SnapCamera()
    {
        if (followCamera == null)
            return;

        Camera camera = followCamera.GetComponent<Camera>();
        if (camera != null)
            camera.fieldOfView = cameraFieldOfView;

        Vector3 focusPoint =
            transform.position + Vector3.up * 0.8f;
        smoothedCameraFocusPoint = focusPoint;
        cameraVelocity = Vector3.zero;
        followCamera.position =
            smoothedCameraFocusPoint + cameraOffset + GetCameraFramingShift();
        followCamera.rotation = GetFixedCameraRotation();
    }

    /// <summary>
    /// <see cref="cameraFramingOffset"/> 때문에 카메라를 <b>자기 up 축으로</b> 미는 양.
    ///
    /// <para>up 축은 시선에 수직이므로 이 이동은 플레이어까지의 <b>깊이를 바꾸지 않는다</b> —
    /// 각도도 거리도 그대로고 프레임만 미끄러진다. 플레이어를 화면에서 위로 올리려면
    /// 겨누는 점이 플레이어보다 아래여야 하므로 부호가 음수다.</para>
    /// </summary>
    Vector3 GetCameraFramingShift()
    {
        if (Mathf.Approximately(cameraFramingOffset, 0f))
            return Vector3.zero;

        // 초점 깊이에서 화면 세로 절반이 덮는 길이. 카메라가 offset 만큼 떨어져 있고
        // 그 거리가 곧 깊이다.
        float halfHeight =
            cameraOffset.magnitude *
            Mathf.Tan(cameraFieldOfView * 0.5f * Mathf.Deg2Rad);

        return GetFixedCameraRotation() * Vector3.up *
            (-2f * cameraFramingOffset * halfHeight);
    }

    Quaternion GetFixedCameraRotation()
    {
        Vector3 lookDirection = -cameraOffset;
        if (lookDirection.sqrMagnitude <= 0.0001f)
        {
            return followCamera != null
                ? followCamera.rotation
                : Quaternion.identity;
        }

        return Quaternion.LookRotation(
            lookDirection,
            Vector3.up);
    }

    void OnGUI()
    {
        if (hideDebugHud ||
            externalInputBlocked ||
            !IsGameplayInputAllowed())
            return;

        EnsureGuiStyles();

        const float panelWidth = 330f;
        const float panelHeight = 174f;
        float hudScale = Mathf.Max(0.5f, Screen.width / 1920f);
        // 체력 HUD 위의 물약 슬롯까지 비운다. 디버그 패널은 IMGUI라 Canvas보다 나중에
        // 그려지므로 겹치면 물약 UI를 완전히 가려 버린다.
        float bottomClearance = 250f * hudScale;
        float panelY = Mathf.Max(
            16f,
            Screen.height - panelHeight - bottomClearance);
        Rect panel = new(16f, panelY, panelWidth, panelHeight);

        Color previousColor = GUI.color;
        GUI.color =
            new Color(0.03f, 0.05f, 0.08f, 0.88f);
        GUI.Box(panel, GUIContent.none);
        GUI.color = previousColor;

        GUI.Label(
            new Rect(30f, panelY + 10f, 290f, 26f),
            "WEBGL 성능 정보",
            titleStyle);
        GUI.Label(
            new Rect(30f, panelY + 39f, 290f, 24f),
            "이동: WASD / 방향키   조준: 마우스",
            labelStyle);
        GUI.Label(
            new Rect(30f, panelY + 62f, 290f, 24f),
            "회피: WASD + Space   달리기: Shift",
            labelStyle);
        GUI.Label(
            new Rect(30f, panelY + 85f, 290f, 24f),
            "공격: 좌클릭 약공격   우클릭 강공격",
            labelStyle);
        GUI.Label(
            new Rect(30f, panelY + 108f, 290f, 24f),
            "스킬: Q 기절   E 내려찍기",
            labelStyle);

        float fps =
            smoothedDeltaTime > 0f
                ? 1f / smoothedDeltaTime
                : 0f;
        // 렌더 해상도는 창 해상도와 다를 수 있다 — RenderPixelBudget 이 3D 패스만 줄인다.
        // 숲 프레임이 픽셀 수에 거의 정비례하므로, 이 값이 보여야 저하를 읽을 수 있다.
        float renderScale = RenderPixelBudget.CurrentScale;
        string resolution =
            renderScale < 0.999f
                ? $"{Screen.width} x {Screen.height} -> " +
                  $"{Mathf.RoundToInt(Screen.width * renderScale)} x " +
                  $"{Mathf.RoundToInt(Screen.height * renderScale)}"
                : $"{Screen.width} x {Screen.height}";
        string status =
            $"{resolution}   " +
            $"{fps:0} FPS   품질: " +
            $"{QualitySettings.names[QualitySettings.GetQualityLevel()]}";
        GUI.Label(
            new Rect(30f, panelY + 131f, 390f, 24f),
            status,
            labelStyle);
    }

    void EnsureGuiStyles()
    {
        if (titleStyle != null)
            return;

        titleStyle = new GUIStyle(GUI.skin.label)
        {
            font = RuntimeUiFont.Get(),
            fontSize = 18,
            fontStyle = FontStyle.Bold
        };
        titleStyle.normal.textColor =
            new Color(0.45f, 0.82f, 1f);

        labelStyle = new GUIStyle(GUI.skin.label)
        {
            font = RuntimeUiFont.Get(),
            fontSize = 14
        };
        labelStyle.normal.textColor = Color.white;
    }
}
