using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Serialization;

[RequireComponent(typeof(CharacterController))]
public sealed class WebGLTestPlayerController : MonoBehaviour
{
    [Header("Movement")]
    [SerializeField] float moveSpeed = 3f;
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
    [SerializeField] float rollCooldown = 0.35f;

    [Header("Mouse Aim")]
    [SerializeField] float maxUpperBodyAimYaw = 75f;
    [SerializeField] float upperBodyAimBlendSpeed = 8f;

    [Header("Quarter View Camera")]
    [SerializeField] Transform followCamera;
    [SerializeField] Vector3 cameraOffset = new(9f, 12f, -9f);
    [SerializeField] float cameraFieldOfView = 45f;
    [SerializeField] float cameraSmoothTime = 0.12f;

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

    CharacterController characterController;
    MannyMarkerSyncedLocomotion markerSyncedLocomotion;
    Vector3 smoothedCameraFocusPoint;
    Vector3 cameraVelocity;
    Vector3 aimDirection;
    Vector3 aimWorldPoint;
    Vector3 planarVelocity;
    Vector3 actualPlanarVelocity;
    Vector3 lastMovementDirection;
    Vector3 lastWASDDirection;
    Vector3 rollDirection;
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
    float rollCooldownRemaining;
    bool locomotionMoving;
    bool isRolling;
    bool runDirectionAllowed;
    bool running;
    GUIStyle titleStyle;
    GUIStyle labelStyle;

#if UNITY_EDITOR
    Vector2? editorMovementOverride;
    Vector3? editorAimDirectionOverride;
    bool? editorRunningOverride;
    bool editorRollRequested;
#endif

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
    public bool IsRolling => isRolling;
    public bool IsInvulnerable => isRolling;
    public Vector3 CurrentRollDirection => rollDirection;
    public float RollNormalizedTime =>
        isRolling
            ? Mathf.Clamp01(
                rollElapsed /
                Mathf.Max(activeRollDuration, 0.01f))
            : 0f;
    public float RollDistance => Mathf.Max(0f, rollDistance);
    public float RollCooldownRemaining => rollCooldownRemaining;
    public MannyMarkerSyncedLocomotion MarkerSyncedLocomotion =>
        markerSyncedLocomotion;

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
        markerSyncedLocomotion?.ClearProceduralBodyInput();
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
#endif

    void Awake()
    {
        characterController = GetComponent<CharacterController>();

        if (followCamera == null && Camera.main != null)
            followCamera = Camera.main.transform;

        if (animator == null)
            animator = GetComponentInChildren<Animator>();

        aimDirection = transform.forward;
        lastMovementDirection = transform.forward;
        aimWorldPoint = transform.position + aimDirection * 10f;
        CacheMarkerSyncedLocomotion();
        SnapCamera();
        lastWASDDirection = GetDefaultWASDDirection();
    }

    void OnDisable()
    {
        markerSyncedLocomotion?.CancelFullBodyAction();
        markerSyncedLocomotion?.ClearProceduralBodyInput();
        isRolling = false;
        rollElapsed = 0f;
        activeRollDuration = 0f;
        planarVelocity = Vector3.zero;
        actualPlanarVelocity = Vector3.zero;
    }

    void Update()
    {
        smoothedDeltaTime = Mathf.Lerp(
            smoothedDeltaTime <= 0f
                ? Time.unscaledDeltaTime
                : smoothedDeltaTime,
            Time.unscaledDeltaTime,
            0.08f);

        UpdateAimDirection();

        Vector2 input = ReadMovementInput();
        Vector3 desiredMoveDirection =
            GetCameraRelativeDirection(input);
        bool hasMoveInput =
            desiredMoveDirection.sqrMagnitude > 0.001f;
        if (!isRolling && hasMoveInput)
            lastWASDDirection = desiredMoveDirection.normalized;

        bool runRequested = ReadRunningInput();
        runDirectionAllowed =
            IsRunDirectionAllowed(desiredMoveDirection);
        running =
            hasMoveInput &&
            runRequested &&
            runDirectionAllowed;
        float targetSpeed = running ? runSpeed : moveSpeed;
        Vector3 targetPlanarVelocity =
            desiredMoveDirection * targetSpeed;

        if (isRolling &&
            (markerSyncedLocomotion == null ||
             !markerSyncedLocomotion.IsRolling))
        {
            FinishRoll(Vector3.zero);
        }

        rollCooldownRemaining = Mathf.Max(
            0f,
            rollCooldownRemaining - Time.deltaTime);
        if (!isRolling && ReadRollPressed())
            TryStartRoll(desiredMoveDirection);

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
        else
        {
            float velocityChangeRate =
                hasMoveInput ? moveAcceleration : moveDeceleration;
            planarVelocity = Vector3.MoveTowards(
                planarVelocity,
                targetPlanarVelocity,
                Mathf.Max(0f, velocityChangeRate) * Time.deltaTime);
        }

        if (characterController.isGrounded)
        {
            if (verticalVelocity < 0f)
                verticalVelocity = -2f;
        }

        verticalVelocity += gravity * Time.deltaTime;

        Vector3 previousPosition = transform.position;
        Vector3 planarDisplacement =
            isRolling
                ? rollDirection * rollDistanceThisFrame
                : planarVelocity * Time.deltaTime;
        characterController.Move(
            planarDisplacement +
            Vector3.up * verticalVelocity * Time.deltaTime);

        float inverseDeltaTime =
            Time.deltaTime > 0.00001f ? 1f / Time.deltaTime : 0f;
        Vector3 displacement = transform.position - previousPosition;
        actualPlanarVelocity =
            new Vector3(displacement.x, 0f, displacement.z) *
            inverseDeltaTime;

        // Collisions can clip or redirect the requested velocity. Movement,
        // lower-body heading, and animation all use the same result.
        planarVelocity = actualPlanarVelocity;
        if (isRolling)
        {
            lastMovementDirection = rollDirection;
        }
        else
        {
            UpdateLocomotionStateAndFacing(
                actualPlanarVelocity,
                desiredMoveDirection,
                hasMoveInput);
        }

        UpdateAnimation(
            isRolling
                ? targetPlanarVelocity
                : actualPlanarVelocity,
            isRolling
                ? hasMoveInput
                : locomotionMoving);

        if (isRolling && rollElapsed >= activeRollDuration)
            FinishRoll(targetPlanarVelocity);
    }

    bool TryStartRoll(Vector3 currentWASDDirection)
    {
        if (rollCooldownRemaining > 0f ||
            !characterController.isGrounded ||
            markerSyncedLocomotion == null)
        {
            return false;
        }

        Vector3 requestedDirection =
            currentWASDDirection.sqrMagnitude > 0.001f
                ? currentWASDDirection.normalized
                : lastWASDDirection;
        requestedDirection.y = 0f;
        if (requestedDirection.sqrMagnitude <= 0.0001f)
            return false;

        requestedDirection.Normalize();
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

        rollDirection = requestedDirection;
        lastWASDDirection = requestedDirection;
        lastMovementDirection = requestedDirection;
        rollElapsed = 0f;
        activeRollDuration = Mathf.Max(duration, 0.01f);
        isRolling = true;
        locomotionMoving = false;
        planarVelocity = Vector3.zero;
        return true;
    }

    void FinishRoll(Vector3 exitPlanarVelocity)
    {
        markerSyncedLocomotion?.CancelFullBodyAction();
        isRolling = false;
        rollElapsed = 0f;
        activeRollDuration = 0f;
        rollCooldownRemaining = Mathf.Max(0f, rollCooldown);
        exitPlanarVelocity.y = 0f;
        planarVelocity = exitPlanarVelocity;
        actualPlanarVelocity = Vector3.zero;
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
        bool animationShouldMove)
    {
        if (animator == null)
            return;

        float currentSpeed = worldPlanarVelocity.magnitude;
        float blendMagnitude =
            Mathf.Clamp01(
                currentSpeed / Mathf.Max(runSpeed, 0.001f));
        Vector2 targetLocalMove = Vector2.zero;
        float targetDirection = 0f;
        if (currentSpeed > 0.001f)
        {
            Vector3 movementDirection =
                worldPlanarVelocity / currentSpeed;
            targetLocalMove = new Vector2(
                Vector3.Dot(movementDirection, transform.right),
                Vector3.Dot(movementDirection, transform.forward));
            targetLocalMove =
                Vector2.ClampMagnitude(
                    targetLocalMove,
                    1f) * blendMagnitude;
            targetDirection = Vector3.SignedAngle(
                transform.forward,
                movementDirection,
                Vector3.up);
        }

        localMoveInput = targetLocalMove;
        currentLocomotionDirectionAngle = targetDirection;
        currentGroundSpeed = Mathf.Clamp(
            currentSpeed * 100f,
            0f,
            600f);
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
                smoothedCameraFocusPoint + cameraOffset;
            followCamera.rotation = GetFixedCameraRotation();
        }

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
            smoothedCameraFocusPoint + cameraOffset;
        followCamera.rotation = GetFixedCameraRotation();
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
        EnsureGuiStyles();

        const float panelWidth = 330f;
        const float panelHeight = 128f;
        Rect panel = new(16f, 16f, panelWidth, panelHeight);

        Color previousColor = GUI.color;
        GUI.color =
            new Color(0.03f, 0.05f, 0.08f, 0.88f);
        GUI.Box(panel, GUIContent.none);
        GUI.color = previousColor;

        GUI.Label(
            new Rect(30f, 26f, 290f, 26f),
            "WEBGL QUALITY TEST",
            titleStyle);
        GUI.Label(
            new Rect(30f, 55f, 290f, 24f),
            "Move: WASD / Arrows   Aim: Mouse",
            labelStyle);
        GUI.Label(
            new Rect(30f, 78f, 290f, 24f),
            "Roll: WASD + Space   Run: Shift",
            labelStyle);

        float fps =
            smoothedDeltaTime > 0f
                ? 1f / smoothedDeltaTime
                : 0f;
        string status =
            $"{Screen.width} x {Screen.height}   " +
            $"{fps:0} FPS   Quality: " +
            $"{QualitySettings.names[QualitySettings.GetQualityLevel()]}";
        GUI.Label(
            new Rect(30f, 101f, 290f, 24f),
            status,
            labelStyle);
    }

    void EnsureGuiStyles()
    {
        if (titleStyle != null)
            return;

        titleStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 18,
            fontStyle = FontStyle.Bold
        };
        titleStyle.normal.textColor =
            new Color(0.45f, 0.82f, 1f);

        labelStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 14
        };
        labelStyle.normal.textColor = Color.white;
    }
}
